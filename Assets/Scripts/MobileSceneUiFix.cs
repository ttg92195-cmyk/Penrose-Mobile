using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>
/// Runtime fix-ups for scene-authored HUD/UI that does not fit modern phone
/// aspect ratios. Nothing in the scenes is modified - everything here is
/// applied at runtime after a scene loads.
///
/// Fix #1 (this commit) - the Game scene "CameraRenderer" UI. That object is
/// a 1097.9 x 1080 camera-viewfinder frame (REC dot, battery icon and corner
/// brackets) authored at the 1920x1080 reference resolution and pre-scaled
/// 1.79x so its visible bracket band spans the whole PC screen. The Image
/// draws its 1920x1080 sprite letterboxed (preserveAspect) inside that
/// rect, so the VISIBLE band is 1097.9 x ~618 canvas units at scale 1 -
/// fitting the raw rect instead of the band is what produced the wrong
/// size before. This script now:
/// 1. measures the actual visible band (rect intersected with the sprite
///    aspect),
/// 2. fits that band uniformly (never stretched) inside Screen.safeArea
///    with comfortable margins, so punch-holes / notches / gesture bars
///    can no longer cut the brackets off, capped at the authored 1.79x
///    PC scale, and
/// 3. recentres the band on the safe area, re-evaluated whenever the
///    canvas size, safe area or canvas scale changes.
///
/// Fix #2 (second commit) - Menu scene text clipping. The menu was authored
/// at 16:9; with CanvasScaler match 0.5 the live canvas is shorter than the
/// 1080-unit design height on 20:9 phones, so long texts (the intro line
/// "Explore the endless staircase ...", the intro warning and the credits)
/// drift off the bottom/top edge and look cut off. Two countermeasures:
/// 1. The canvas that contains the intro text switches to match WIDTH = 0 /
///    match HEIGHT = 1, restoring the authored vertical layout on every
///    landscape phone.
/// 2. The known long texts get their rect grown to the wrapped text height
///    and are shifted back inside the canvas with a small margin, so no
///    line can sit off-screen on any aspect ratio.
/// </summary>
public class MobileSceneUiFix : MonoBehaviour
{
    /// <summary>Portion of the safe-area height the viewfinder band may use.</summary>
    private const float FrameHeightRatio = 0.90f;

    /// <summary>Portion of the safe-area width the viewfinder band may use.</summary>
    private const float FrameWidthRatio = 0.96f;

    /// <summary>Upper bound for the viewfinder scale - the authored PC scale
    /// (the scene pre-scales the frame 1.79x), so mobile never exceeds the
    /// original author's intent.</summary>
    private const float MaxFrameScale = 1.79f;

    /// <summary>Minimum gap between contained texts and the screen edge.</summary>
    private const float TextMargin = 60f;

    /// <summary>Text snippets that identify the long scene texts that must
    /// never sit off-screen (menu intro, Game intro warning, credits).</summary>
    private static readonly string[] ContainedTextSnippets =
    {
        "Explore the endless staircase",
        "ALWAYS BE AWARE",
        "Created By"
    };

    private RectTransform _frameRect;
    private RectTransform _canvasRect;
    private Canvas _canvas;
    private Vector2 _authoredSize = Vector2.zero;

    /// <summary>Size of the VISIBLE sprite band (preserveAspect letterbox
    /// applied) at frame scale 1 - this is what has to fit the safe area.</summary>
    private Vector2 _authoredBandSize = Vector2.zero;

    private float _appliedScale = -1f;
    private Rect _lastSafeArea = new Rect(-1f, -1f, -1f, -1f);
    private float _lastScaleFactor = -1f;
    private float _lastCanvasWidth = -1f;
    private float _lastCanvasHeight = -1f;

    private readonly List<TextMeshProUGUI> _containedTexts =
        new List<TextMeshProUGUI>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        ApplyToActiveScene();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(
        UnityEngine.SceneManagement.Scene scene,
        UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        ApplyToActiveScene();
    }

    private static void ApplyToActiveScene()
    {
        // One fixer per scene is enough; a scene object dies with its scene,
        // so every scene load installs a fresh one for that scene's UI.
        Object[] existing = Object.FindObjectsByType<MobileSceneUiFix>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (existing != null && existing.Length > 0)
            return;

        new GameObject("MobileSceneUiFix").AddComponent<MobileSceneUiFix>();
    }

    private void Start()
    {
        _frameRect = FindHudFrameRect();
        if (_frameRect != null)
        {
            Canvas canvas = _frameRect.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                _canvas = canvas;
                _canvasRect = canvas.GetComponent<RectTransform>();
            }

            // rect.size is the authored (scale-independent) size of the frame.
            _authoredSize = _frameRect.rect.size;
            _authoredBandSize = ComputeVisibleBandSize();
        }

        ApplyMenuCanvasMatch();
        CollectContainedTexts();
        StartCoroutine(FixContainedTextsNextFrame());
    }

    /// <summary>
    /// The viewfinder Image draws its 1920x1080 sprite letterboxed inside
    /// the 1097.9 x 1080 frame rect (Image.preserveAspect), so the visible
    /// bracket band is narrower than the rect: at scale 1 it is 1097.9
    /// units wide and only ~618 units tall. Fitting the raw rect instead
    /// of this band makes the on-screen brackets far too small or too
    /// large depending on the phone. Falls back to the raw rect size when
    /// no sprite information is available.
    /// </summary>
    private Vector2 ComputeVisibleBandSize()
    {
        if (_authoredSize.x <= 0f || _authoredSize.y <= 0f)
            return Vector2.zero;

        Image frameImage = _frameRect.GetComponent<Image>();
        if (frameImage == null || frameImage.sprite == null)
            return _authoredSize;

        Rect spriteRect = frameImage.sprite.rect;
        if (spriteRect.height <= 0f || spriteRect.width <= 0f)
            return _authoredSize;

        float spriteAspect = spriteRect.width / spriteRect.height;
        if (spriteAspect <= 0f)
            return _authoredSize;

        // preserveAspect fit: the sprite is scaled to fit INSIDE the rect
        // while keeping its own aspect ratio.
        float bandWidth = Mathf.Min(_authoredSize.x, _authoredSize.y * spriteAspect);
        float bandHeight = bandWidth / spriteAspect;

        return new Vector2(bandWidth, bandHeight);
    }

    // --------------------------------------------------
    // FIX #2: MENU TEXT CONTAINMENT
    // --------------------------------------------------

    /// <summary>
    /// The menu canvas was designed at 16:9. With CanvasScaler match 0.5 the
    /// live canvas is shorter than the design height on tall (20:9) phones
    /// and long texts drift off-screen. Matching the screen HEIGHT restores
    /// the authored vertical layout on every landscape device.
    /// </summary>
    private void ApplyMenuCanvasMatch()
    {
        TextMeshProUGUI[] all = Object.FindObjectsByType<TextMeshProUGUI>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        bool isMenuCanvas = false;
        Canvas canvas = null;
        foreach (TextMeshProUGUI tmp in all)
        {
            if (tmp != null && tmp.text != null &&
                tmp.text.Contains(ContainedTextSnippets[0]))
            {
                isMenuCanvas = true;
                canvas = tmp.canvas;
                break;
            }
        }

        if (!isMenuCanvas || canvas == null)
            return;

        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler != null &&
            scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
        {
            scaler.matchWidthOrHeight = 1f;   // 1 = match height
        }
    }

    private void CollectContainedTexts()
    {
        TextMeshProUGUI[] all = Object.FindObjectsByType<TextMeshProUGUI>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        foreach (TextMeshProUGUI tmp in all)
        {
            if (tmp == null || tmp.text == null)
                continue;

            foreach (string snippet in ContainedTextSnippets)
            {
                if (tmp.text.Contains(snippet))
                {
                    _containedTexts.Add(tmp);
                    break;
                }
            }
        }
    }

    private System.Collections.IEnumerator FixContainedTextsNextFrame()
    {
        // TMP needs one layout pass before preferredHeight is meaningful.
        yield return null;
        FixContainedTexts();
    }

    private void FixContainedTexts()
    {
        foreach (TextMeshProUGUI tmp in _containedTexts)
        {
            if (tmp == null)
                continue;

            RectTransform rt = tmp.rectTransform;
            RectTransform canvasRT = tmp.canvas != null
                ? tmp.canvas.transform as RectTransform
                : null;
            if (canvasRT == null)
                continue;

            float margin = Mathf.Min(TextMargin, canvasRT.rect.height * 0.08f);

            // 1) Width: shrink the rect if it is wider than the canvas allows.
            float localPerCanvasX = rt.lossyScale.x / canvasRT.lossyScale.x;
            if (localPerCanvasX > 0f)
            {
                float maxHalfWidth = canvasRT.rect.width * 0.5f - margin;
                float halfWidth = rt.rect.width * 0.5f * localPerCanvasX;
                if (halfWidth > maxHalfWidth)
                    rt.sizeDelta = new Vector2(
                        (maxHalfWidth / localPerCanvasX) * 2f, rt.sizeDelta.y);
            }

            // 2) Height: make the rect tall enough for the wrapped text so
            //    the block can be measured and moved as a whole.
            tmp.ForceMeshUpdate(false, false);
            float preferred = tmp.preferredHeight + 8f;
            if (rt.sizeDelta.y < preferred)
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, preferred);

            // 3) Vertical position: keep the whole block inside the canvas.
            float localPerCanvasY = rt.lossyScale.y / canvasRT.lossyScale.y;
            if (localPerCanvasY <= 0f)
                continue;

            float halfHeight = rt.rect.height * 0.5f * localPerCanvasY;
            Vector2 centre = canvasRT.InverseTransformPoint(rt.position);
            float topY = centre.y + halfHeight;
            float botY = centre.y - halfHeight;
            float limit = canvasRT.rect.height * 0.5f - margin;

            float shift = 0f;
            if (topY > limit)
                shift = limit - topY;
            if (botY + shift < -limit)
                shift = -limit - botY;

            if (Mathf.Abs(shift) > 0.5f)
                rt.position += Vector3.up * (shift * canvasRT.lossyScale.y);
        }
    }

    /// <summary>
    /// Finds the "CameraRenderer" UI frame. It must live under a Canvas -
    /// the Game scene also has a world object with the same name, so a plain
    /// GameObject.Find is not safe.
    /// </summary>
    private static RectTransform FindHudFrameRect()
    {
        RectTransform[] all = Object.FindObjectsByType<RectTransform>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (RectTransform rt in all)
        {
            if (rt.name == "CameraRenderer" &&
                rt.GetComponentInParent<Canvas>() != null)
            {
                return rt;
            }
        }

        return null;
    }

    private void LateUpdate()
    {
        if (_frameRect == null || _canvasRect == null || _canvas == null ||
            _authoredBandSize.x <= 0f || _authoredBandSize.y <= 0f)
            return;

        Rect canvasSize = _canvasRect.rect;
        if (canvasSize.x <= 0f || canvasSize.y <= 0f)
            return;

        float scaleFactor = _canvas.scaleFactor;
        if (scaleFactor <= 0f)
            scaleFactor = 1f;

        Rect safe = Screen.safeArea;
        float screenW = Screen.width;
        float screenH = Screen.height;
        if (screenW <= 0f || screenH <= 0f)
            return;

        // Safe area expressed in this canvas' units.
        float left = safe.x / scaleFactor;
        float bottom = safe.y / scaleFactor;
        float right = (screenW - safe.x - safe.width) / scaleFactor;
        float top = (screenH - safe.y - safe.height) / scaleFactor;

        float safeWidth = Mathf.Max(1f, canvasSize.x - left - right);
        float safeHeight = Mathf.Max(1f, canvasSize.y - top - bottom);

        // Uniform scale only - the viewfinder is never stretched. The
        // visible sprite band (not the raw rect) is fitted inside the safe
        // area, capped at the authored PC scale.
        float scale = Mathf.Min(
            safeWidth * FrameWidthRatio / _authoredBandSize.x,
            safeHeight * FrameHeightRatio / _authoredBandSize.y);
        scale = Mathf.Min(scale, MaxFrameScale);

        bool changed =
            !Mathf.Approximately(scale, _appliedScale) ||
            safe != _lastSafeArea ||
            !Mathf.Approximately(scaleFactor, _lastScaleFactor) ||
            !Mathf.Approximately(canvasSize.x, _lastCanvasWidth) ||
            !Mathf.Approximately(canvasSize.y, _lastCanvasHeight);

        if (!changed)
            return;

        _appliedScale = scale;
        _lastSafeArea = safe;
        _lastScaleFactor = scaleFactor;
        _lastCanvasWidth = canvasSize.x;
        _lastCanvasHeight = canvasSize.y;

        _frameRect.localScale = new Vector3(scale, scale, 1f);

        // Centre the frame on the safe area (a punch-hole / notch shifts
        // the safe centre away from the canvas centre).
        _frameRect.anchoredPosition = new Vector2(
            (left - right) * 0.5f,
            (bottom - top) * 0.5f);
    }
}

/// <summary>
/// Mobile HUD relayout for the Game scene's camcorder overlay (playtest
/// round 2026-12-25, fix #3).
///
/// The authored "CameraRenderer" HUD is one 1920x1080 sprite (REC dot top
/// left, battery outline top right, corner brackets) letterboxed into a
/// 16:9 band, plus the live "Battery System" slider child that sits on the
/// baked battery icon. On a 16:9 PC screen the band overflows the screen,
/// so REC and the battery hug the screen corners. On a 20:9 phone the band
/// is scaled by the safe-area HEIGHT instead - the whole HUD shrinks, the
/// REC dot and the green torch bar end up as a small floating line below
/// the notch with large empty side margins, and the debug overlay covered
/// them on top of that. That is the "misaligned top row" seen on phones.
///
/// This pass (mobile, gameplay scenes only) rebuilds that HUD from the
/// SAME authored texture, sliced at runtime with Sprite.Create:
/// - the four corner brackets anchor to the safe-area corners,
/// - the REC cluster anchors top-left,
/// - the battery outline anchors top-right, and
/// - the live Battery System slider is re-parented onto that outline at
///   the author's proportions, so the green torch bar sits in a fixed,
///   readable spot on every aspect ratio.
/// The baked sprite Image on the frame is disabled so nothing draws twice.
/// Every element is raycast-transparent, so look/joystick touches pass
/// through, and all sizes keep the original PC proportions relative to
/// screen height.
/// </summary>
public class MobileHudRelayout : MonoBehaviour
{
    private const string HudTexturePath = "UI/Game Interface/camera_Recording";

    /// <summary>Authored slider rect size from the Game scene.</summary>
    private const float SliderAuthoredHeight = 27.31f;

    /// <summary>Slice rects in the authored 1920x1080 texture (pixel
    /// rectangles of the baked elements; Unity rect y runs from BOTTOM).</summary>
    private static readonly Rect RecSlice = new Rect(60f, 960f, 260f, 82f);
    private static readonly Rect BatterySlice = new Rect(1729f, 968f, 121f, 59f);
    private static readonly Rect BracketTL = new Rect(127f, 757f, 183f, 197f);
    private static readonly Rect BracketTR = new Rect(1597f, 762f, 197f, 192f);
    private static readonly Rect BracketBL = new Rect(127f, 116f, 181f, 199f);
    private static readonly Rect BracketBR = new Rect(1593f, 116f, 201f, 200f);

    private static MobileHudRelayout _instance;

    private GameObject _canvasGo;
    private RectTransform _safeRoot;
    private Sprite _recSprite, _batterySprite;
    private Sprite _tlSprite, _trSprite, _blSprite, _brSprite;
    private float _k = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        ApplyToActiveScene();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyToActiveScene();
    }

    private static void ApplyToActiveScene()
    {
        if (!Application.isMobilePlatform)
            return;

        string scene = SceneManager.GetActiveScene().name;
        string lower = scene != null ? scene.ToLowerInvariant() : "";
        bool gameplay = !string.IsNullOrEmpty(lower) &&
                        lower.StartsWith("game") &&
                        !lower.Contains("menu");

        EnsureInstance();

        _instance._canvasGo.SetActive(gameplay);
        if (gameplay)
            _instance.BindScene();
    }

    private static void EnsureInstance()
    {
        if (_instance != null)
            return;

        GameObject go = new GameObject(
            "PenroseMobileHud", typeof(Canvas), typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        Object.DontDestroyOnLoad(go);
        go.layer = LayerMask.NameToLayer("UI");

        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 85;   // above scene HUD, below buttons/pause

        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        GameObject safe = new GameObject(
            "SafeRoot", typeof(RectTransform),
            typeof(PenroseMobile.MobileSafeAreaFitter));
        safe.transform.SetParent(go.transform, false);
        RectTransform safeRect = (RectTransform)safe.transform;
        safeRect.anchorMin = Vector2.zero;
        safeRect.anchorMax = Vector2.one;
        safeRect.offsetMin = Vector2.zero;
        safeRect.offsetMax = Vector2.zero;

        _instance = go.AddComponent<MobileHudRelayout>();
        _instance._canvasGo = go;
        _instance._safeRoot = safeRect;
        _instance.BuildSprites();
        _instance.BuildStaticElements();
    }

    private void BuildSprites()
    {
        Texture2D tex = Resources.Load<Texture2D>(HudTexturePath);
        if (tex == null)
        {
            Debug.LogWarning("MobileHudRelayout: HUD texture '" +
                             HudTexturePath + "' not found in Resources");
            return;
        }

        _recSprite = MakeSlice(tex, RecSlice, new Vector2(0f, 1f));
        _batterySprite = MakeSlice(tex, BatterySlice, new Vector2(0.5f, 0.5f));
        _tlSprite = MakeSlice(tex, BracketTL, new Vector2(0f, 1f));
        _trSprite = MakeSlice(tex, BracketTR, new Vector2(1f, 1f));
        _blSprite = MakeSlice(tex, BracketBL, new Vector2(0f, 0f));
        _brSprite = MakeSlice(tex, BracketBR, new Vector2(1f, 0f));
    }

    private static Sprite MakeSlice(Texture2D tex, Rect rect, Vector2 pivot)
    {
        return Sprite.Create(tex, rect, pivot, 100f, 0u,
            SpriteMeshType.FullRect);
    }

    private void BuildStaticElements()
    {
        // Canvas units per authored sprite pixel. The CanvasScaler matches
        // width and height 50/50, so the height scale factor is exactly the
        // average of both ratios - the same math without waiting for the
        // first canvas layout.
        float scaleFactor = 0.5f *
            (Screen.width / 1920f + Screen.height / 1080f);
        if (scaleFactor > 0.001f)
        {
            float canvasHeightUnits = Screen.height / scaleFactor;
            _k = canvasHeightUnits / 1080f;
        }

        // REC cluster: top-left corner, inside the brackets like on PC.
        CreateSlice("REC", _recSprite,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(12f, -12f),
            new Vector2(RecSlice.width * _k, RecSlice.height * _k));

        // Corner brackets anchored to the safe-area corners (pivot at the
        // outer corner of each L piece).
        CreateSlice("BracketTL", _tlSprite,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(10f, -10f),
            new Vector2(BracketTL.width * _k, BracketTL.height * _k));
        CreateSlice("BracketTR", _trSprite,
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-10f, -10f),
            new Vector2(BracketTR.width * _k, BracketTR.height * _k));
        CreateSlice("BracketBL", _blSprite,
            new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(10f, 10f),
            new Vector2(BracketBL.width * _k, BracketBL.height * _k));
        CreateSlice("BracketBR", _brSprite,
            new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-10f, 10f),
            new Vector2(BracketBR.width * _k, BracketBR.height * _k));

        // Battery outline: top-right corner.
        float iconW = BatterySlice.width * _k;
        float iconH = BatterySlice.height * _k;
        Vector2 iconPos = new Vector2(-12f - iconW * 0.5f, -12f - iconH * 0.5f);
        CreateSlice("BatteryIcon", _batterySprite,
            new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
            iconPos, new Vector2(iconW, iconH));
    }

    private RectTransform CreateSlice(
        string name,
        Sprite sprite,
        Vector2 anchor,
        Vector2 pivot,
        Vector2 anchoredPos,
        Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_safeRoot, false);
        go.layer = LayerMask.NameToLayer("UI");

        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;

        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;

        return rt;
    }

    /// <summary>
    /// Per gameplay scene: hide the baked viewfinder sprite and move the
    /// live "Battery System" slider onto the rebuilt battery outline. The
    /// slider object dies with its scene, so it is re-bound every load.
    /// </summary>
    private void BindScene()
    {
        // 1) Disable the baked HUD sprite (REC dot, battery icon and
        //    brackets are rebuilt against the safe area instead).
        RectTransform frame = FindHudFrameRect();
        if (frame != null)
        {
            Image frameImage = frame.GetComponent<Image>();
            if (frameImage != null && frameImage.enabled)
            {
                frameImage.enabled = false;
                Debug.Log("MobileHudRelayout: baked viewfinder sprite hidden; " +
                          "safe-area HUD active");
            }
        }

        // 2) Re-parent the live battery slider onto the outline.
        Slider slider = null;
        Slider[] sliders = Object.FindObjectsByType<Slider>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Slider candidate in sliders)
        {
            if (candidate != null && candidate.name == "Battery System")
            {
                slider = candidate;
                break;
            }
        }

        if (slider == null)
            return;

        RectTransform rt = slider.transform as RectTransform;
        if (rt == null)
            return;

        rt.SetParent(_safeRoot, false);
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.localRotation = Quaternion.identity;
        rt.localScale = Vector3.one;

        // Same proportions as the PC original: the slider fills ~81% of the
        // battery outline height.
        float iconH = BatterySlice.height * _k;
        float iconW = BatterySlice.width * _k;
        rt.localScale = Vector3.one * (iconH * 0.81f / SliderAuthoredHeight);
        rt.anchoredPosition = new Vector2(-12f - iconW * 0.5f,
            -12f - iconH * 0.5f);

        // Display-only on mobile: never intercept touches.
        Graphic[] graphics = slider.GetComponentsInChildren<Graphic>(true);
        foreach (Graphic graphic in graphics)
            graphic.raycastTarget = false;

        Debug.Log("MobileHudRelayout: Battery System slider re-anchored to " +
                  "the top-right HUD outline");
    }

    /// <summary>
    /// Finds the "CameraRenderer" UI frame under a Canvas (same rule as
    /// MobileSceneUiFix, which needs the distinction because the Game scene
    /// also has a world object with that name).
    /// </summary>
    private static RectTransform FindHudFrameRect()
    {
        RectTransform[] all = Object.FindObjectsByType<RectTransform>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (RectTransform rt in all)
        {
            if (rt != null && rt.name == "CameraRenderer" &&
                rt.GetComponentInParent<Canvas>() != null)
            {
                return rt;
            }
        }

        return null;
    }
}

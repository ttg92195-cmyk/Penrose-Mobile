using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Runtime fix-ups for scene-authored HUD/UI that does not fit modern phone
/// aspect ratios. Nothing in the scenes is modified - everything here is
/// applied at runtime after a scene loads.
///
/// Fix #1 (this commit) - the Game scene "CameraRenderer" UI. That object is
/// a 1097.9 x 1080 camera-viewfinder frame (REC dot, battery icon and corner
/// brackets) authored at the 1920x1080 reference resolution. On 16:9/20:9
/// phones the CanvasScaler (match 0.5) makes the live canvas SHORTER than
/// 1080 units, so the frame is taller than the screen: its corner brackets
/// and REC/battery icons end up cut off at the screen edges. This script
/// keeps the frame proportionally fitted inside the live canvas with
/// comfortable margins, re-evaluated whenever the canvas size changes.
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
    /// <summary>Portion of the live canvas height the viewfinder may use.</summary>
    private const float FrameHeightRatio = 0.88f;

    /// <summary>Portion of the live canvas width the viewfinder may use.</summary>
    private const float FrameWidthRatio = 0.94f;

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
    private Vector2 _authoredSize = Vector2.zero;
    private float _appliedScale = -1f;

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
                _canvasRect = canvas.GetComponent<RectTransform>();

            // rect.size is the authored (scale-independent) size of the frame.
            _authoredSize = _frameRect.rect.size;
        }

        ApplyMenuCanvasMatch();
        CollectContainedTexts();
        StartCoroutine(FixContainedTextsNextFrame());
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
        if (_frameRect == null || _canvasRect == null || _authoredSize.x <= 0f)
            return;

        Vector2 canvasSize = _canvasRect.rect;
        if (canvasSize.x <= 0f || canvasSize.y <= 0f)
            return;

        // Uniform scale keeps the frame's proportions and the child battery
        // slider aligned with its edges. Never scale up beyond the authored
        // size - only shrink when the screen is too small for it.
        float scale = Mathf.Min(
            canvasSize.y * FrameHeightRatio / Mathf.Max(1f, _authoredSize.y),
            canvasSize.x * FrameWidthRatio / Mathf.Max(1f, _authoredSize.x));
        scale = Mathf.Min(scale, 1f);

        if (Mathf.Abs(scale - _appliedScale) > 0.001f)
        {
            _appliedScale = scale;
            _frameRect.localScale = new Vector3(scale, scale, 1f);
        }
    }
}

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityStandardAssets.Characters.FirstPerson;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Mobile pause system for PENROSE.
/// Creates a floating pause button (top-right) and a pause overlay
/// (Resume / Restart / Quit) for gameplay scenes, only on mobile platforms
/// (always in the Editor for testing).
///
/// Pausing uses Time.timeScale = 0, which freezes the player controller,
/// battery drain, anomaly timers, teleport triggers and all scaled audio
/// without any changes to the existing gameplay scripts.
/// </summary>
public class MobilePauseMenu : MonoBehaviour
{
    private const string RootName = "MobilePauseUI";

    private static bool _bootstrapped;
    private static MobilePauseMenu _current;

    private GameObject _panel;
    private GameObject _pauseButtonRoot;
    private AnomalyManager _anomalyManager;
    private PlayerBehaviour _playerBehaviour;
    private FirstPersonController _playerController;

    private bool _paused;

    /// <summary>True when the pause UI should exist (mobile or editor testing).</summary>
    public static bool ShouldEnable
    {
        get
        {
#if UNITY_EDITOR
            return true; // Always build the UI in the Editor so it can be tested on PC.
#else
            return Application.isMobilePlatform;
#endif
        }
    }

    // --------------------------------------------------
    // BOOTSTRAP
    // --------------------------------------------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (_bootstrapped || !ShouldEnable)
            return;

        _bootstrapped = true;

        // Anti-stutter baseline: cap devices at 60 fps (most phones are 60 Hz
        // panels; avoids high-refresh phones burning battery on unbounded fps).
        if (Application.isMobilePlatform)
            Application.targetFrameRate = 60;

        var router = new GameObject("MobilePauseBootstrap");
        DontDestroyOnLoad(router);
        router.AddComponent<MobilePauseRouter>();
    }

    /// <summary>Persistent helper that spawns the pause UI in gameplay scenes.</summary>
    private class MobilePauseRouter : MonoBehaviour
    {
        private void Awake()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            TrySpawn(SceneManager.GetActiveScene());
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TrySpawn(scene);
        }

        private void TrySpawn(Scene scene)
        {
            if (!ShouldEnable)
                return;

            // Only gameplay scenes. The Menu scene has its own buttons.
            if (!scene.name.ToLower().StartsWith("game"))
                return;

            // A previous instance dies together with the old scene; just make
            // sure we never end up with two copies in one scene.
            if (FindFirstObjectByType<MobilePauseMenu>(FindObjectsInactive.Include) != null)
                return;

            CreatePauseUI();
        }
    }

    // --------------------------------------------------
    // LIFECYCLE
    // --------------------------------------------------

    private void Start()
    {
        _anomalyManager = FindFirstObjectByType<AnomalyManager>(FindObjectsInactive.Include);
        _playerBehaviour = FindFirstObjectByType<PlayerBehaviour>(FindObjectsInactive.Include);
        _playerController = FindFirstObjectByType<FirstPersonController>(FindObjectsInactive.Include);
    }

    private void OnDestroy()
    {
        if (_current == this)
            _current = null;

        // Never leave the game frozen if the UI is torn down mid-pause.
        Time.timeScale = 1f;
    }

    public void TogglePause()
    {
        // Do not interfere with the ending sequences.
        if (_anomalyManager != null && (_anomalyManager.GameOver || _anomalyManager.HasWon))
            return;

        if (_paused)
            Resume();
        else
            Pause();
    }

    private void Pause()
    {
        _paused = true;
        Time.timeScale = 0f;

        if (_panel != null)
            _panel.SetActive(true);

        if (_pauseButtonRoot != null)
            _pauseButtonRoot.SetActive(false);

        // Release any stuck input so the player does not keep moving.
        if (_playerBehaviour != null)
            _playerBehaviour.paused = true;

        if (_playerController != null)
        {
            _playerController.SetMobileMoveInput(Vector2.zero);
            _playerController.SetMobileSprintAmount(0f, false);
        }

        // Needed for mouse clicks on the menu (Editor testing).
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Resume()
    {
        _paused = false;
        Time.timeScale = 1f;

        if (_panel != null)
            _panel.SetActive(false);

        if (_pauseButtonRoot != null)
            _pauseButtonRoot.SetActive(true);

        if (_playerBehaviour != null)
            _playerBehaviour.paused = false;

        // PC-only testing path: re-lock the cursor when the game resumes.
        if (_playerController != null && !_playerController.IsUsingMobileControls())
            _playerController.SetCursorLock(true);
    }

    private void RestartGame()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    private void QuitGame()
    {
#if UNITY_EDITOR
        EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // --------------------------------------------------
    // UI CONSTRUCTION
    // --------------------------------------------------

    private static void CreatePauseUI()
    {
        if (FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include) == null)
        {
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        var root = new GameObject(
            RootName,
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster),
            typeof(MobilePauseMenu));

        root.layer = LayerMask.NameToLayer("UI");

        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100; // Above the HUD canvas.

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        _current = root.GetComponent<MobilePauseMenu>();
        _current.BuildUI();
    }

    private void BuildUI()
    {
        Sprite circle = CreateCircleSprite();
        Sprite button = CreateRoundedRectSprite();

        // --- Floating pause button (top-right corner) ---
        _pauseButtonRoot = CreateChild("PauseButton", transform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-30f, -30f), new Vector2(120f, 120f));

        var btnImage = AddImage(_pauseButtonRoot, circle, new Color(0f, 0f, 0f, 0.55f));
        var btn = _pauseButtonRoot.AddComponent<Button>();
        btn.targetGraphic = btnImage;
        btn.onClick.AddListener(TogglePause);

        var btnLabel = CreateChild("Label", _pauseButtonRoot.transform, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero);
        StretchFull(btnLabel.GetComponent<RectTransform>());
        AddText(btnLabel, "II", 62, new Color(0.94f, 0.94f, 0.94f, 0.95f));

        // --- Full-screen overlay panel (hidden by default) ---
        _panel = CreateChild("PausePanel", transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        StretchFull(_panel.GetComponent<RectTransform>());
        AddImage(_panel, null, new Color(0f, 0f, 0f, 0.88f));

        var title = CreateChild("Title", _panel.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -170f), new Vector2(700f, 130f));
        AddText(title, "PAUSED", 84, Color.white);

        MakeMenuButton("RESUME", 80f, button, Resume);
        MakeMenuButton("RESTART", -70f, button, RestartGame);
        MakeMenuButton("QUIT", -220f, button, QuitGame);

        _panel.SetActive(false);
    }

    private void MakeMenuButton(string label, float y, Sprite sprite, System.Action onClick)
    {
        var go = CreateChild(label + "Button", _panel.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, y), new Vector2(480f, 112f));

        var image = AddImage(go, sprite, new Color(0.17f, 0.17f, 0.19f, 0.98f));
        var btn = go.AddComponent<Button>();
        btn.targetGraphic = image;
        btn.onClick.AddListener(() => onClick());

        var textGo = CreateChild("Text", go.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        StretchFull(textGo.GetComponent<RectTransform>());
        AddText(textGo, label, 46, new Color(0.92f, 0.92f, 0.92f, 1f));
    }

    private static GameObject CreateChild(string name, Transform parent,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        return go;
    }

    private static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static Image AddImage(GameObject go, Sprite sprite, Color color)
    {
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = true;
        return img;
    }

    private static Text AddText(GameObject go, string value, int size, Color color)
    {
        var text = go.AddComponent<Text>();
        text.font = GetDefaultFont();
        text.text = value;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private static Font GetDefaultFont()
    {
        // Unity 6 ships UI Text's default font as LegacyRuntime.ttf;
        // older versions used Arial.ttf.
        try
        {
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f != null)
                return f;
        }
        catch
        {
            // Fall through to Arial.
        }

        try
        {
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }
        catch
        {
            return null;
        }
    }

    // --------------------------------------------------
    // RUNTIME SPRITE GENERATION
    // --------------------------------------------------

    private static Sprite CreateCircleSprite(int size = 128)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float half = size * 0.5f;
        var px = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(half - 1.5f - d);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(px);
        tex.filterMode = FilterMode.Bilinear;
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect);
    }

    private static Sprite CreateRoundedRectSprite(int size = 128, float radiusFraction = 0.25f)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float half = size * 0.5f;
        float halfBox = half - 1.5f;
        float radius = halfBox * radiusFraction;
        var px = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px2 = x + 0.5f - half;
                float py = y + 0.5f - half;
                float qx = Mathf.Abs(px2) - (halfBox - radius);
                float qy = Mathf.Abs(py) - (halfBox - radius);
                float outside = Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) +
                                Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(outside) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                float a = Mathf.Clamp01(1f - d);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(px);
        tex.filterMode = FilterMode.Bilinear;
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect);
    }
}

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
/// (Resume / Restart / Settings / Quit) for gameplay scenes, only on mobile
/// platforms (always in the Editor for testing).
///
/// Pausing uses Time.timeScale = 0, which freezes the player controller,
/// battery drain, anomaly timers, teleport triggers and all scaled audio
/// without any changes to the existing gameplay scripts.
///
/// The SETTINGS entry opens a fully runtime-built overlay (same style as the
/// main menu Settings panel) so the player can change quality, target FPS,
/// look sensitivity, volume and post-processing mid-game. All values go
/// through MobileSettings and persist across sessions.
///
/// The settings stack is wrapped in a vertical ScrollRect inside the
/// Screen.safeArea: rows never leave the screen on tall 20:9 phones, the
/// CLOSE (X) button is pinned to the top-right corner outside the scroll
/// area so it is always visible and easy to tap.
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

    // In-game settings overlay state.
    private GameObject _settingsPanel;
    private ScrollRect _settingsScroll;
    private readonly System.Collections.Generic.List<Button> _qualityButtons =
        new System.Collections.Generic.List<Button>();
    private readonly System.Collections.Generic.List<Button> _fpsButtons =
        new System.Collections.Generic.List<Button>();
    private readonly System.Collections.Generic.List<Button> _renderScaleButtons =
        new System.Collections.Generic.List<Button>();
    private Slider _sensitivitySlider;
    private Slider _volumeSlider;
    private Toggle _postProcessingToggle;
    private Toggle _fpsHudToggle;
    private Button _autoQualityButton;
    private Text _qualityNote;

    private static readonly Color SettingsPanelColor = new Color(0.03f, 0.03f, 0.04f, 0.97f);
    private static readonly Color SettingsButtonColor = new Color(0.14f, 0.14f, 0.16f, 1f);
    private static readonly Color SettingsSelectedColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color SettingsFillColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color SettingsTextColor = new Color(0.92f, 0.90f, 0.86f, 1f);
    private static readonly Color SettingsMutedColor = new Color(0.65f, 0.63f, 0.60f, 1f);
    private static readonly Color SettingsTrackColor = new Color(0.10f, 0.10f, 0.12f, 1f);
    private static readonly Color SettingsHandleColor = new Color(0.95f, 0.93f, 0.88f, 1f);
    private static readonly Color SettingsCloseColor = new Color(0.22f, 0.22f, 0.25f, 0.98f);

    private static Sprite _whiteSprite;

    private static Sprite WhiteSprite
    {
        get
        {
            if (_whiteSprite == null)
            {
                _whiteSprite = Sprite.Create(
                    Texture2D.whiteTexture,
                    new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
            }

            return _whiteSprite;
        }
    }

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

        // Hide the gameplay touch buttons while any pause UI is up.
        PenroseMobile.MobileActionButtons.SetSuppressed(true);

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

        // Bring the gameplay touch buttons back.
        PenroseMobile.MobileActionButtons.SetSuppressed(false);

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
    // IN-GAME SETTINGS OVERLAY
    // --------------------------------------------------

    private void ShowSettings()
    {
        if (_settingsPanel == null)
            BuildSettingsUI();

        if (_settingsPanel == null)
            return;

        _panel.SetActive(false);
        _settingsPanel.SetActive(true);

        // Start at the top of the scroll area on every open.
        if (_settingsScroll != null)
            _settingsScroll.verticalNormalizedPosition = 1f;

        RefreshSettingsValues();
    }

    private void HideSettings()
    {
        if (_settingsPanel != null)
            _settingsPanel.SetActive(false);

        _panel.SetActive(true);
    }

    private void BuildSettingsUI()
    {
        _settingsPanel = CreateChild("SettingsPanel", transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        StretchFull(_settingsPanel.GetComponent<RectTransform>());
        AddImage(_settingsPanel, WhiteSprite, SettingsPanelColor);

        // Everything below lives inside the screen's safe area (notches,
        // punch holes, gesture bars), expressed in this canvas' units.
        var safeRoot = new GameObject(
            "SettingsSafeRoot",
            typeof(RectTransform),
            typeof(PenroseMobile.MobileSafeAreaFitter));
        safeRoot.transform.SetParent(_settingsPanel.transform, false);
        var safeRect = (RectTransform)safeRoot.transform;
        safeRect.anchorMin = Vector2.zero;
        safeRect.anchorMax = Vector2.one;
        safeRect.offsetMin = Vector2.zero;
        safeRect.offsetMax = Vector2.zero;

        // --- Header: title on the left, CLOSE (X) pinned top-right. ---
        const float headerHeight = 120f;
        var header = CreateChild("Header", safeRect,
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, -headerHeight * 0.5f),
            new Vector2(0f, headerHeight));

        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleGo.transform.SetParent(header.transform, false);
        var titleRect = (RectTransform)titleGo.transform;
        titleRect.anchorMin = new Vector2(0f, 0f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.pivot = new Vector2(0.5f, 0.5f);
        titleRect.offsetMin = new Vector2(36f, 0f);
        titleRect.offsetMax = new Vector2(-150f, 0f);
        var titleText = titleGo.GetComponent<Text>();
        titleText.font = GetDefaultFont();
        titleText.text = "SETTINGS";
        titleText.fontSize = 52;
        titleText.fontStyle = FontStyle.Bold;
        titleText.color = SettingsTextColor;
        titleText.alignment = TextAnchor.MiddleLeft;
        titleText.raycastTarget = false;

        var closeButton = CreateChild("CloseButton", safeRect,
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-82f, -82f),
            new Vector2(104f, 104f));
        var closeImage = AddImage(closeButton, CreateCircleSprite(), SettingsCloseColor);
        var closeBtn = closeButton.AddComponent<Button>();
        closeBtn.targetGraphic = closeImage;
        closeBtn.onClick.AddListener(HideSettings);

        var closeLabel = CreateChild("Label", closeButton.transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        StretchFull(closeLabel.GetComponent<RectTransform>());
        AddText(closeLabel, "X", 56, new Color(0.95f, 0.93f, 0.88f, 1f));

        // --- Scroll area: the settings rows live here and can never leave
        // the screen, even on short landscape displays. ---
        var scrollGo = new GameObject(
            "SettingsScroll",
            typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(safeRect, false);
        var scrollRect = (RectTransform)scrollGo.transform;
        scrollRect.anchorMin = Vector2.zero;
        scrollRect.anchorMax = Vector2.one;
        scrollRect.pivot = new Vector2(0.5f, 0.5f);
        scrollRect.offsetMin = new Vector2(24f, 16f);
        scrollRect.offsetMax = new Vector2(-24f, -(headerHeight + 12f));

        var scrollImage = scrollGo.GetComponent<Image>();
        scrollImage.sprite = WhiteSprite;
        scrollImage.color = new Color(1f, 1f, 1f, 0.02f);
        scrollImage.raycastTarget = true; // catches drags on empty space

        _settingsScroll = scrollGo.GetComponent<ScrollRect>();
        _settingsScroll.horizontal = false;
        _settingsScroll.vertical = true;
        _settingsScroll.movementType = ScrollRect.MovementType.Elastic;
        _settingsScroll.elasticity = 0.08f;
        _settingsScroll.inertia = true;
        _settingsScroll.decelerationRate = 0.12f;
        _settingsScroll.scrollSensitivity = 0f; // touch drag only

        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(scrollGo.transform, false);
        var viewportRect = (RectTransform)viewport.transform;
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;

        var content = new GameObject(
            "Content",
            typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        var contentRect = (RectTransform)content.transform;
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;

        var layout = content.GetComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.spacing = 12f;
        layout.padding = new RectOffset(16, 16, 12, 20);
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var fitter = content.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _settingsScroll.viewport = viewportRect;
        _settingsScroll.content = contentRect;

        // --- Rows (tighter spacing and heights for landscape phones).
        // The header already carries the SETTINGS title, so rows start
        // directly with the first section to keep the stack short. ---
        AddLayoutText(content.transform, "GRAPHICS QUALITY", 26, SettingsMutedColor, 34f);
        _qualityNote = AddLayoutText(content.transform, "", 22, SettingsMutedColor, 28f);
        var qualityRow = CreateLayoutRow(content.transform, 84f);

        // AUTO = device-based preset (recommended).
        _autoQualityButton = CreateLayoutButton(qualityRow.transform, "AUTO", 27,
            () =>
            {
                MobileSettings.SetAutoQuality();
                RefreshSettingsValues();
            });

        var qualityNames = QualitySettings.names;
        for (int i = 0; i < qualityNames.Length; i++)
        {
            int level = i;
            _qualityButtons.Add(CreateLayoutButton(
                qualityRow.transform, qualityNames[i].ToUpperInvariant(), 27,
                () =>
                {
                    MobileSettings.SetQualityLevel(level);
                    RefreshSettingsValues();
                }));
        }

        // Target FPS row
        AddLayoutText(content.transform, "TARGET FRAME RATE", 26, SettingsMutedColor, 34f);
        var fpsRow = CreateLayoutRow(content.transform, 84f);
        int[] fpsChoices = { 30, 45, 60 };
        foreach (int fps in fpsChoices)
        {
            int value = fps;
            _fpsButtons.Add(CreateLayoutButton(
                fpsRow.transform, value + " FPS", 27,
                () =>
                {
                    MobileSettings.SetTargetFps(value);
                    RefreshSettingsValues();
                }));
        }

        // Render resolution (native sharpness vs FPS; ScalableBufferManager).
        // 100% renders at the phone's native screen resolution - the old
        // Fixed-DPI 200 setting made everything look like a 240p video.
        AddLayoutText(content.transform, "RENDER RESOLUTION", 26, SettingsMutedColor, 34f);
        var renderRow = CreateLayoutRow(content.transform, 84f);
        float[] renderScales = { 1f, 0.75f, 0.5f };
        string[] renderLabels = { "100% (SHARPEST)", "75%", "50% (FASTEST)" };
        for (int i = 0; i < renderScales.Length; i++)
        {
            float scaleValue = renderScales[i];
            string scaleLabel = renderLabels[i];
            _renderScaleButtons.Add(CreateLayoutButton(
                renderRow.transform, scaleLabel, 24,
                () =>
                {
                    MobileSettings.SetRenderScale(scaleValue);
                    RefreshSettingsValues();
                }));
        }

        // Look sensitivity
        AddLayoutText(content.transform, "LOOK SENSITIVITY", 26, SettingsMutedColor, 34f);
        _sensitivitySlider = CreateLayoutSlider(
            content.transform, 0.3f, 3f,
            value => MobileSettings.SetLookSensitivity(value));

        // Volume
        AddLayoutText(content.transform, "SOUND VOLUME", 26, SettingsMutedColor, 34f);
        _volumeSlider = CreateLayoutSlider(
            content.transform, 0f, 1f,
            value => MobileSettings.SetVolume(value));

        // Post processing
        _postProcessingToggle = CreateLayoutToggle(
            content.transform, "POST PROCESSING (OFF = MORE FPS)",
            value => MobileSettings.SetPostProcessing(value));

        // FPS HUD (small corner counter, off by default)
        _fpsHudToggle = CreateLayoutToggle(
            content.transform, "SHOW FPS COUNTER (SMALL, TOP LEFT)",
            value => MobileSettings.SetShowFpsHud(value));

        // Back (also reachable by the pinned CLOSE button above).
        var backButton = CreateLayoutButton(content.transform, "BACK", 30, HideSettings);
        var backLe = backButton.GetComponent<LayoutElement>();
        if (backLe != null)
            backLe.preferredHeight = 76f;
    }

    private void RefreshSettingsValues()
    {
        SetSettingsButtonSelected(_autoQualityButton, MobileSettings.IsAutoQuality);

        int quality = QualitySettings.GetQualityLevel();
        for (int i = 0; i < _qualityButtons.Count; i++)
            SetSettingsButtonSelected(_qualityButtons[i],
                !MobileSettings.IsAutoQuality && i == quality);

        if (_qualityNote != null)
        {
            _qualityNote.text = "AUTO = " +
                MobileDeviceTier.TierName(MobileSettings.DetectedTier) +
                " TIER -> " + MobileSettings.TierPresetName + " PRESET";
        }

        int[] fpsChoices = { 30, 45, 60 };
        for (int i = 0; i < _fpsButtons.Count; i++)
            SetSettingsButtonSelected(_fpsButtons[i],
                i < fpsChoices.Length && fpsChoices[i] == MobileSettings.TargetFps);

        float[] renderChoices = { 1f, 0.75f, 0.5f };
        for (int i = 0; i < _renderScaleButtons.Count; i++)
            SetSettingsButtonSelected(_renderScaleButtons[i],
                i < renderChoices.Length &&
                Mathf.Approximately(renderChoices[i], MobileSettings.RenderScale));

        if (_sensitivitySlider != null)
            _sensitivitySlider.SetValueWithoutNotify(MobileSettings.LookSensitivity);

        if (_volumeSlider != null)
            _volumeSlider.SetValueWithoutNotify(MobileSettings.Volume);

        if (_postProcessingToggle != null)
            _postProcessingToggle.SetIsOnWithoutNotify(MobileSettings.PostProcessingEnabled);

        if (_fpsHudToggle != null)
            _fpsHudToggle.SetIsOnWithoutNotify(MobileSettings.ShowFpsHud);
    }

    private static void SetSettingsButtonSelected(Button button, bool selected)
    {
        if (button == null)
            return;

        var image = button.GetComponent<Image>();
        if (image != null)
            image.color = selected ? SettingsSelectedColor : SettingsButtonColor;

        var text = button.GetComponentInChildren<Text>(true);
        if (text != null)
            text.color = selected ? Color.white : SettingsTextColor;
    }

    private Text AddLayoutText(Transform parent, string label, int size,
        Color color, float height)
    {
        var go = new GameObject("Text_" + label, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        var text = go.GetComponent<Text>();
        text.font = GetDefaultFont();
        text.text = label;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private GameObject CreateLayoutRow(Transform parent, float height)
    {
        var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(parent, false);

        var le = row.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        var h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 14f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = true;
        h.childForceExpandHeight = true;
        return row;
    }

    private Button CreateLayoutButton(Transform parent, string label, int fontSize,
        System.Action onClick)
    {
        var go = new GameObject("Btn_" + label,
            typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 84f;
        le.minHeight = 84f;

        var image = go.GetComponent<Image>();
        image.sprite = WhiteSprite;
        image.color = SettingsButtonColor;
        image.type = Image.Type.Sliced;

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => onClick());

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var textRect = (RectTransform)textGo.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        var text = textGo.GetComponent<Text>();
        text.font = GetDefaultFont();
        text.text = label;
        text.fontSize = fontSize;
        text.color = SettingsTextColor;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        return button;
    }

    private Slider CreateLayoutSlider(Transform parent, float min, float max,
        System.Action<float> onValue)
    {
        var go = new GameObject("Slider",
            typeof(RectTransform), typeof(Image), typeof(Slider));
        go.transform.SetParent(parent, false);

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 54f;
        le.minHeight = 54f;

        var background = go.GetComponent<Image>();
        background.sprite = WhiteSprite;
        background.color = SettingsTrackColor;
        background.type = Image.Type.Sliced;

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        var fillAreaRect = (RectTransform)fillArea.transform;
        fillAreaRect.anchorMin = new Vector2(0f, 0.25f);
        fillAreaRect.anchorMax = new Vector2(1f, 0.75f);
        fillAreaRect.pivot = new Vector2(0.5f, 0.5f);
        fillAreaRect.offsetMin = new Vector2(10f, 0f);
        fillAreaRect.offsetMax = new Vector2(-10f, 0f);

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        var fillRect = (RectTransform)fill.transform;
        fillRect.anchorMin = new Vector2(0f, 0f);
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.pivot = new Vector2(0f, 0.5f);
        fillRect.sizeDelta = Vector2.zero;
        var fillImage = fill.GetComponent<Image>();
        fillImage.sprite = WhiteSprite;
        fillImage.color = SettingsFillColor;
        fillImage.raycastTarget = false;

        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        var handleAreaRect = (RectTransform)handleArea.transform;
        handleAreaRect.anchorMin = Vector2.zero;
        handleAreaRect.anchorMax = Vector2.one;
        handleAreaRect.pivot = new Vector2(0.5f, 0.5f);
        handleAreaRect.offsetMin = new Vector2(20f, 0f);
        handleAreaRect.offsetMax = new Vector2(-20f, 0f);

        var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        var handleRect = (RectTransform)handle.transform;
        handleRect.anchorMin = new Vector2(0f, 0f);
        handleRect.anchorMax = new Vector2(0f, 1f);
        handleRect.pivot = new Vector2(0.5f, 0.5f);
        handleRect.sizeDelta = new Vector2(28f, 0f);
        var handleImage = handle.GetComponent<Image>();
        handleImage.sprite = WhiteSprite;
        handleImage.color = SettingsHandleColor;

        var slider = go.GetComponent<Slider>();
        slider.fillRect = fillRect;
        slider.handleRect = handleRect;
        slider.targetGraphic = handleImage;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = min;
        slider.onValueChanged.AddListener(v => onValue(v));
        return slider;
    }

    private Toggle CreateLayoutToggle(Transform parent, string label,
        System.Action<bool> onValue)
    {
        var row = new GameObject("ToggleRow", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rowLe = row.AddComponent<LayoutElement>();
        rowLe.preferredHeight = 68f;
        rowLe.minHeight = 68f;

        var toggleGo = new GameObject("Checkbox",
            typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleGo.transform.SetParent(row.transform, false);
        var toggleRect = (RectTransform)toggleGo.transform;
        toggleRect.anchorMin = new Vector2(0f, 0.5f);
        toggleRect.anchorMax = new Vector2(0f, 0.5f);
        toggleRect.pivot = new Vector2(0f, 0.5f);
        toggleRect.anchoredPosition = new Vector2(40f, 0f);
        toggleRect.sizeDelta = new Vector2(58f, 58f);

        var backgroundImage = toggleGo.GetComponent<Image>();
        backgroundImage.sprite = WhiteSprite;
        backgroundImage.color = SettingsButtonColor;
        backgroundImage.type = Image.Type.Sliced;

        var check = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
        check.transform.SetParent(toggleGo.transform, false);
        var checkRect = (RectTransform)check.transform;
        checkRect.anchorMin = new Vector2(0.12f, 0.12f);
        checkRect.anchorMax = new Vector2(0.88f, 0.88f);
        var checkImage = check.GetComponent<Image>();
        checkImage.sprite = WhiteSprite;
        checkImage.color = SettingsFillColor;
        checkImage.raycastTarget = false;

        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(row.transform, false);
        var labelRect = (RectTransform)labelGo.transform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(120f, 0f);
        labelRect.offsetMax = new Vector2(-20f, 0f);
        var labelText = labelGo.GetComponent<Text>();
        labelText.font = GetDefaultFont();
        labelText.text = label;
        labelText.fontSize = 24;
        labelText.color = SettingsMutedColor;
        labelText.alignment = TextAnchor.MiddleLeft;
        labelText.raycastTarget = false;

        var toggle = toggleGo.GetComponent<Toggle>();
        toggle.targetGraphic = backgroundImage;
        toggle.graphic = checkImage;
        toggle.onValueChanged.AddListener(v => onValue(v));
        return toggle;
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
        MakeMenuButton("SETTINGS", -220f, button, ShowSettings);
        MakeMenuButton("QUIT", -370f, button, QuitGame);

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

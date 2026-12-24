using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// PENROSE main menu. Keeps the original PC wiring (PlayGame / OpenSettings /
/// CloseSettings / QuitGame, all referenced by Button OnClick in the Menu
/// scene) and adds a fully runtime-built, mobile-friendly Settings panel.
///
/// The original "settingsScreen" object in the scene ("Image (1)") was an
/// empty Image with no children, so pressing Settings appeared to do nothing.
/// This script now fills that panel with real settings at runtime:
/// quality preset, target FPS, look sensitivity, audio volume, post
/// processing toggle and a Back button. Everything is touch-sized and the
/// values persist via MobileSettings (PlayerPrefs).
/// </summary>
public class HomeMenu : MonoBehaviour
{
    [Header("Scene Settings")]
    [SerializeField] private string gameSceneName = "GameScene";

    [Header("UI GameObjects")]
    [SerializeField] private GameObject gameScreen;
    [SerializeField] private GameObject settingsScreen;
    public GameObject SettingoN;
    public GameObject SetiingMenu;

    private const float DesignWidth = 1000f;

    /// <summary>Vertical design height used to fit the whole settings stack
    /// on short landscape screens. The content has grown over time (quality,
    /// FPS, render resolution, sensitivity, volume, two toggles, back), so
    /// 1500 was no longer enough - at 1500 the bottom rows drifted off the
    /// bottom edge on 20:9 phones.</summary>
    private const float DesignHeight = 1760f;

    private static Font _uiFont;

    private readonly List<Button> _qualityButtons = new List<Button>();
    private readonly List<Button> _fpsButtons = new List<Button>();
    private readonly List<Button> _renderScaleButtons = new List<Button>();
    private Button _autoQualityButton;
    private Text _qualityNote;
    private Slider _sensitivitySlider;
    private Slider _volumeSlider;
    private Toggle _postProcessingToggle;
    private Toggle _fpsHudToggle;
    private GameObject _settingsContent;
    private bool _building;

    // Palette (dark horror menu, amber highlight).
    private static readonly Color PanelColor = new Color(0.03f, 0.03f, 0.04f, 0.97f);
    private static readonly Color ButtonColor = new Color(0.14f, 0.14f, 0.16f, 1f);
    private static readonly Color ButtonSelectedColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color SliderFillColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color TextColor = new Color(0.92f, 0.90f, 0.86f, 1f);
    private static readonly Color MutedColor = new Color(0.65f, 0.63f, 0.60f, 1f);

    // --------------------------------------------------
    // MENU BUTTONS (wired in the Menu scene, unchanged API)
    // --------------------------------------------------

    // Play Button
    public void PlayGame()
    {
        SceneManager.LoadScene(gameSceneName);
    }

    public void CloseSetting()
    {
        CloseSettings();
    }

    // Settings Button
    public void OpenSettings()
    {
        EnsureSettingsPanelBuilt();

        if (gameScreen != null)
            gameScreen.SetActive(false);

        if (settingsScreen != null)
        {
            settingsScreen.SetActive(true);
            RefreshValues();
        }
    }

    // Close Settings Button
    public void CloseSettings()
    {
        if (settingsScreen != null)
            settingsScreen.SetActive(false);

        if (gameScreen != null)
            gameScreen.SetActive(true);
    }

    // Quit Button
    public void QuitGame()
    {
        Debug.Log("Quitting Game...");
        Application.Quit();
    }

    // --------------------------------------------------
    // RUNTIME SETTINGS PANEL
    // --------------------------------------------------

    private static Font UiFont
    {
        get
        {
            if (_uiFont != null)
                return _uiFont;

            try { _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
            catch { _uiFont = null; }

            if (_uiFont == null)
            {
                try { _uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf"); }
                catch { _uiFont = null; }
            }

            return _uiFont;
        }
    }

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

    private static Sprite _whiteSprite;

    private void EnsureSettingsPanelBuilt()
    {
        if (_settingsContent != null || _building)
            return;

        _building = true;

        try
        {
            if (settingsScreen == null)
            {
                Canvas canvas = GetComponentInParent<Canvas>();
                if (canvas == null)
                    canvas = Object.FindFirstObjectByType<Canvas>(FindObjectsInactive.Include);

                if (canvas == null)
                {
                    Debug.LogWarning("HomeMenu: no Canvas found for the settings panel.");
                    return;
                }

                settingsScreen = new GameObject(
                    "SettingsScreen", typeof(RectTransform), typeof(Image));
                settingsScreen.transform.SetParent(canvas.transform, false);
            }

            // Make the panel cover the whole screen and darken it.
            RectTransform panelRect = (RectTransform)settingsScreen.transform;
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            // The scene-authored panel ("Image (1)") is a 100x100 rect that
            // the original author scaled 22.79x to reach fullscreen size.
            // Stretching the anchors WITHOUT resetting that scale kept the
            // panel's layout at canvas size but multiplied every rendered
            // element by 22.79 - the settings content ended up thousands of
            // units above the screen, so the opened panel looked empty.
            panelRect.localScale = Vector3.one;

            Image panelImage = settingsScreen.GetComponent<Image>();
            if (panelImage != null)
            {
                panelImage.sprite = WhiteSprite;
                panelImage.color = PanelColor;
                panelImage.raycastTarget = true;
            }

            // Scale the content so the panel fits both small and wide phones.
            float scale = Mathf.Min(
                panelRect.rect.width / DesignWidth,
                panelRect.rect.height / DesignHeight);
            scale = Mathf.Clamp(scale, 0.18f, 3f);

            _settingsContent = new GameObject("SettingsContent", typeof(RectTransform));
            RectTransform content = (RectTransform)_settingsContent.transform;
            content.SetParent(panelRect, false);
            content.anchorMin = new Vector2(0.5f, 1f);
            content.anchorMax = new Vector2(0.5f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(DesignWidth, 0f);
            content.localScale = new Vector3(scale, scale, 1f);
            content.anchoredPosition = new Vector2(0f, -40f);

            VerticalLayoutGroup layout = _settingsContent.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.spacing = 26f;
            layout.padding = new RectOffset(0, 0, 24, 48);
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = _settingsContent.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            BuildPanelRows(_settingsContent.transform);
            RefreshValues();
        }
        finally
        {
            _building = false;
        }
    }

    private void BuildPanelRows(Transform parent)
    {
        // Title
        CreateText(parent, "SETTINGS", 64, TextColor, 110f);
        CreateText(parent, "Make the game fit your phone", 34, MutedColor, 50f);

        // Graphics quality
        CreateText(parent, "GRAPHICS QUALITY", 38, MutedColor, 56f);
        _qualityNote = CreateText(parent, "", 30, MutedColor, 42f);
        HorizontalLayoutGroup qualityRow = CreateRow(parent, 110f);

        // AUTO = device-based preset (recommended, changes nothing until pressed).
        _autoQualityButton = CreateButton(qualityRow.transform, "AUTO", 40,
            () =>
            {
                MobileSettings.SetAutoQuality();
                RefreshValues();
            });

        string[] qualityNames = QualitySettings.names;
        for (int i = 0; i < qualityNames.Length; i++)
        {
            int level = i;
            string label = qualityNames[i].ToUpperInvariant();
            _qualityButtons.Add(CreateButton(qualityRow.transform, label, 40,
                () =>
                {
                    MobileSettings.SetQualityLevel(level);
                    RefreshValues();
                }));
        }

        // Frame rate
        CreateText(parent, "TARGET FRAME RATE", 38, MutedColor, 56f);
        HorizontalLayoutGroup fpsRow = CreateRow(parent, 110f);
        int[] fpsChoices = { 30, 45, 60 };
        foreach (int fps in fpsChoices)
        {
            int value = fps;
            _fpsButtons.Add(CreateButton(fpsRow.transform, value + " FPS", 40,
                () =>
                {
                    MobileSettings.SetTargetFps(value);
                    RefreshValues();
                }));
        }

        // Render resolution (native sharpness vs FPS; ScalableBufferManager).
        // 100% renders at the phone's native screen resolution - the old
        // Fixed-DPI 200 setting made everything look like a 240p video.
        CreateText(parent, "RENDER RESOLUTION", 38, MutedColor, 56f);
        HorizontalLayoutGroup renderRow = CreateRow(parent, 110f);
        float[] renderScales = { 1f, 0.75f, 0.5f };
        string[] renderLabels = { "100% (SHARPEST)", "75%", "50% (FASTEST)" };
        for (int i = 0; i < renderScales.Length; i++)
        {
            float scaleValue = renderScales[i];
            string scaleLabel = renderLabels[i];
            _renderScaleButtons.Add(CreateButton(renderRow.transform, scaleLabel, 34,
                () =>
                {
                    MobileSettings.SetRenderScale(scaleValue);
                    RefreshValues();
                }));
        }

        // Look sensitivity
        CreateText(parent, "LOOK SENSITIVITY", 38, MutedColor, 56f);
        _sensitivitySlider = CreateSlider(parent, 0.3f, 3f,
            value => MobileSettings.SetLookSensitivity(value));

        // Volume
        CreateText(parent, "SOUND VOLUME", 38, MutedColor, 56f);
        _volumeSlider = CreateSlider(parent, 0f, 1f,
            value => MobileSettings.SetVolume(value));

        // Post processing (expensive full-screen effects)
        _postProcessingToggle = CreateToggle(parent,
            "POST PROCESSING (TURN OFF FOR MORE FPS)",
            value => MobileSettings.SetPostProcessing(value));

        // FPS HUD (small corner counter, off by default)
        _fpsHudToggle = CreateToggle(parent,
            "SHOW FPS COUNTER (SMALL, TOP LEFT)",
            value => MobileSettings.SetShowFpsHud(value));

        // Back
        CreateButton(parent, "BACK", 46, 120f, CloseSettings);
    }

    private void RefreshValues()
    {
        SetSelected(_autoQualityButton, MobileSettings.IsAutoQuality);

        for (int i = 0; i < _qualityButtons.Count; i++)
            SetSelected(_qualityButtons[i],
                !MobileSettings.IsAutoQuality && i == QualitySettings.GetQualityLevel());

        if (_qualityNote != null)
        {
            _qualityNote.text = "AUTO = BEST FOR THIS DEVICE (" +
                MobileDeviceTier.TierName(MobileSettings.DetectedTier) + ")";
        }

        for (int i = 0; i < _fpsButtons.Count; i++)
        {
            int fps = i == 0 ? 30 : (i == 1 ? 45 : 60);
            SetSelected(_fpsButtons[i], fps == MobileSettings.TargetFps);
        }

        float[] renderChoices = { 1f, 0.75f, 0.5f };
        for (int i = 0; i < _renderScaleButtons.Count; i++)
            SetSelected(_renderScaleButtons[i],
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

    private static void SetSelected(Button button, bool selected)
    {
        if (button == null)
            return;

        Image image = button.GetComponent<Image>();
        if (image != null)
            image.color = selected ? ButtonSelectedColor : ButtonColor;

        Text text = button.GetComponentInChildren<Text>(true);
        if (text != null)
            text.color = selected ? Color.white : TextColor;
    }

    // --------------------------------------------------
    // UI BUILD HELPERS
    // --------------------------------------------------

    private static Text CreateText(Transform parent, string label, int size,
        Color color, float height)
    {
        GameObject go = new GameObject("Text_" + label, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);

        LayoutElement le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        Text text = go.GetComponent<Text>();
        text.text = label;
        text.font = UiFont;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        return text;
    }

    private static HorizontalLayoutGroup CreateRow(Transform parent, float height)
    {
        GameObject row = new GameObject("Row",
            typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(parent, false);

        LayoutElement le = row.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 16f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = true;
        h.childForceExpandHeight = true;

        return h;
    }

    private Button CreateButton(Transform parent, string label, int fontSize,
        UnityAction onClick)
    {
        return CreateButton(parent, label, fontSize, 100f, onClick);
    }

    private Button CreateButton(Transform parent, string label, int fontSize,
        float height, UnityAction onClick)
    {
        GameObject go = new GameObject("Btn_" + label,
            typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        LayoutElement le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

        Image image = go.GetComponent<Image>();
        image.sprite = WhiteSprite;
        image.color = ButtonColor;
        image.type = Image.Type.Sliced;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        Text text = CreateText(go.transform, label, fontSize, TextColor, height);
        RectTransform textRect = (RectTransform)text.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        text.alignment = TextAnchor.MiddleCenter;

        return button;
    }

    private static Slider CreateSlider(Transform parent, float min, float max,
        UnityAction<float> onValue)
    {
        GameObject go = new GameObject("Slider",
            typeof(RectTransform), typeof(Image), typeof(Slider));
        go.transform.SetParent(parent, false);

        LayoutElement le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 64f;
        le.minHeight = 64f;

        Image background = go.GetComponent<Image>();
        background.sprite = WhiteSprite;
        background.color = new Color(0.10f, 0.10f, 0.12f, 1f);
        background.type = Image.Type.Sliced;

        // Fill area (LTR fill).
        GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        RectTransform fillAreaRect = (RectTransform)fillArea.transform;
        fillAreaRect.anchorMin = new Vector2(0f, 0.25f);
        fillAreaRect.anchorMax = new Vector2(1f, 0.75f);
        fillAreaRect.pivot = new Vector2(0.5f, 0.5f);
        fillAreaRect.offsetMin = new Vector2(10f, 0f);
        fillAreaRect.offsetMax = new Vector2(-10f, 0f);

        GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        RectTransform fillRect = (RectTransform)fill.transform;
        fillRect.anchorMin = new Vector2(0f, 0f);
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.pivot = new Vector2(0f, 0.5f);
        fillRect.sizeDelta = Vector2.zero;
        Image fillImage = fill.GetComponent<Image>();
        fillImage.sprite = WhiteSprite;
        fillImage.color = SliderFillColor;
        fillImage.raycastTarget = false;

        // Handle slide area.
        GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        RectTransform handleAreaRect = (RectTransform)handleArea.transform;
        handleAreaRect.anchorMin = Vector2.zero;
        handleAreaRect.anchorMax = Vector2.one;
        handleAreaRect.pivot = new Vector2(0.5f, 0.5f);
        handleAreaRect.offsetMin = new Vector2(20f, 0f);
        handleAreaRect.offsetMax = new Vector2(-20f, 0f);

        GameObject handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        RectTransform handleRect = (RectTransform)handle.transform;
        handleRect.anchorMin = new Vector2(0f, 0f);
        handleRect.anchorMax = new Vector2(0f, 1f);
        handleRect.pivot = new Vector2(0.5f, 0.5f);
        handleRect.sizeDelta = new Vector2(30f, 0f);
        Image handleImage = handle.GetComponent<Image>();
        handleImage.sprite = WhiteSprite;
        handleImage.color = new Color(0.95f, 0.93f, 0.88f, 1f);

        Slider slider = go.GetComponent<Slider>();
        slider.fillRect = fillRect;
        slider.handleRect = handleRect;
        slider.targetGraphic = handleImage;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = Mathf.Clamp(min, min, max);
        slider.onValueChanged.AddListener(onValue);

        return slider;
    }

    private static Toggle CreateToggle(Transform parent, string label,
        UnityAction<bool> onValue)
    {
        // Label
        CreateText(parent, label, 36, MutedColor, 56f);

        // Toggle row (checkbox + label)
        GameObject row = new GameObject("ToggleRow", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        LayoutElement rowLe = row.AddComponent<LayoutElement>();
        rowLe.preferredHeight = 90f;
        rowLe.minHeight = 90f;

        GameObject toggleGo = new GameObject("Checkbox",
            typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleGo.transform.SetParent(row.transform, false);
        RectTransform toggleRect = (RectTransform)toggleGo.transform;
        toggleRect.anchorMin = new Vector2(0f, 0.5f);
        toggleRect.anchorMax = new Vector2(0f, 0.5f);
        toggleRect.pivot = new Vector2(0f, 0.5f);
        toggleRect.sizeDelta = new Vector2(90f, 90f);

        Image backgroundImage = toggleGo.GetComponent<Image>();
        backgroundImage.sprite = WhiteSprite;
        backgroundImage.color = ButtonColor;
        backgroundImage.type = Image.Type.Sliced;

        GameObject check = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
        check.transform.SetParent(toggleGo.transform, false);
        RectTransform checkRect = (RectTransform)check.transform;
        checkRect.anchorMin = new Vector2(0.12f, 0.12f);
        checkRect.anchorMax = new Vector2(0.88f, 0.88f);
        Image checkImage = check.GetComponent<Image>();
        checkImage.sprite = WhiteSprite;
        checkImage.color = SliderFillColor;
        checkImage.raycastTarget = false;

        Toggle toggle = toggleGo.GetComponent<Toggle>();
        toggle.targetGraphic = backgroundImage;
        toggle.graphic = checkImage;
        toggle.onValueChanged.AddListener(onValue);

        return toggle;
    }
}

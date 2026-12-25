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
///
/// The rows are wrapped in a vertical ScrollRect inside Screen.safeArea, so
/// tall 20:9 landscape phones can scroll smoothly instead of losing the
/// bottom rows. The CLOSE (X) button is pinned to the panel's top-right
/// corner, outside the scroll area, and is always visible and easy to tap.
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
    private ScrollRect _settingsScroll;
    private bool _building;

    // Palette (dark horror menu, amber highlight).
    private static readonly Color PanelColor = new Color(0.03f, 0.03f, 0.04f, 0.97f);
    private static readonly Color ButtonColor = new Color(0.14f, 0.14f, 0.16f, 1f);
    private static readonly Color ButtonSelectedColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color SliderFillColor = new Color(0.78f, 0.48f, 0.10f, 1f);
    private static readonly Color TextColor = new Color(0.92f, 0.90f, 0.86f, 1f);
    private static readonly Color MutedColor = new Color(0.65f, 0.63f, 0.60f, 1f);
    private static readonly Color CloseColor = new Color(0.22f, 0.22f, 0.25f, 0.98f);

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

            // Start at the top of the scroll area on every open.
            if (_settingsScroll != null)
                _settingsScroll.verticalNormalizedPosition = 1f;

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
    // MIT LICENSE CREDIT (bottom of the main menu)
    // --------------------------------------------------

    /// <summary>Required attribution for the MIT-licensed original PC game.
    /// Built once at scene start so it exists on every launch, pinned to
    /// the bottom-centre of the safe area, and never blocks touches.</summary>
    private void Start()
    {
        BuildMenuCredit();
    }

    private void BuildMenuCredit()
    {
        try
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
                canvas = Object.FindFirstObjectByType<Canvas>(
                    FindObjectsInactive.Exclude);

            if (canvas == null)
                return;

            // Safe-area container so the credit clears notches, punch
            // holes and gesture bars on every phone.
            GameObject safeRoot = new GameObject(
                "MenuCreditSafeRoot",
                typeof(RectTransform),
                typeof(PenroseMobile.MobileSafeAreaFitter));
            safeRoot.transform.SetParent(canvas.transform, false);
            RectTransform safeRect = (RectTransform)safeRoot.transform;
            safeRect.anchorMin = Vector2.zero;
            safeRect.anchorMax = Vector2.one;
            safeRect.offsetMin = Vector2.zero;
            safeRect.offsetMax = Vector2.zero;

            float scale = Mathf.Clamp(
                safeRect.rect.width / 1500f, 0.55f, 1.3f);

            GameObject creditGo = new GameObject(
                "MenuLicenseCredit", typeof(RectTransform), typeof(Text));
            creditGo.transform.SetParent(safeRoot.transform, false);
            RectTransform creditRect = (RectTransform)creditGo.transform;
            creditRect.anchorMin = new Vector2(0f, 0f);
            creditRect.anchorMax = new Vector2(1f, 0f);
            creditRect.pivot = new Vector2(0.5f, 0f);
            creditRect.anchoredPosition = new Vector2(
                0f, Mathf.RoundToInt(10f * scale));
            creditRect.sizeDelta = new Vector2(
                0f, Mathf.RoundToInt(44f * scale));

            Text credit = creditGo.GetComponent<Text>();
            credit.font = UiFont;
            credit.text = "Original PC Game \u00A9 2026 Adhish Gupta " +
                          "(Insanity Protocol) \u2014 MIT License";
            credit.fontSize = Mathf.RoundToInt(26f * scale);
            credit.fontStyle = FontStyle.Italic;
            credit.color = new Color(0.78f, 0.76f, 0.72f, 0.62f);
            credit.alignment = TextAnchor.LowerCenter;
            credit.horizontalOverflow = HorizontalWrapMode.Wrap;
            credit.verticalOverflow = VerticalWrapMode.Overflow;
            credit.raycastTarget = false;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("HomeMenu: license credit failed: " + e.Message);
        }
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

            // Everything below lives inside the screen's safe area (notches,
            // punch holes, gesture bars), expressed in this canvas' units.
            GameObject safeRoot = new GameObject(
                "SettingsSafeRoot",
                typeof(RectTransform),
                typeof(PenroseMobile.MobileSafeAreaFitter));
            safeRoot.transform.SetParent(panelRect, false);
            RectTransform safeRect = (RectTransform)safeRoot.transform;
            safeRect.anchorMin = Vector2.zero;
            safeRect.anchorMax = Vector2.one;
            safeRect.offsetMin = Vector2.zero;
            safeRect.offsetMax = Vector2.zero;

            // Uniform UI size factor: 1.0 on a 1500-unit-wide view, clamped
            // so rows stay touch-friendly on every phone (the menu canvas
            // has no CanvasScaler, so units are pixels).
            float scale = Mathf.Clamp(panelRect.rect.width / 1500f, 0.55f, 1.3f);

            BuildHeader(safeRect, scale);
            BuildScrollArea(safeRect, scale);
            BuildPanelRows(_settingsContent.transform, scale);
            RefreshValues();
        }
        finally
        {
            _building = false;
        }
    }

    private void BuildHeader(RectTransform safeRect, float scale)
    {
        int headerHeight = Mathf.RoundToInt(120f * scale);

        GameObject header = new GameObject("SettingsHeader", typeof(RectTransform));
        header.transform.SetParent(safeRect, false);
        RectTransform headerRect = (RectTransform)header.transform;
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.anchoredPosition = Vector2.zero;
        headerRect.sizeDelta = new Vector2(0f, headerHeight);

        int closeSize = Mathf.RoundToInt(104f * scale);

        // Title (left side; the right side stays clear for the close button).
        GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleGo.transform.SetParent(header.transform, false);
        RectTransform titleRect = (RectTransform)titleGo.transform;
        titleRect.anchorMin = new Vector2(0f, 0f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.pivot = new Vector2(0.5f, 0.5f);
        titleRect.offsetMin = new Vector2(Mathf.RoundToInt(36f * scale), 0f);
        titleRect.offsetMax = new Vector2(-(closeSize + Mathf.RoundToInt(46f * scale)), 0f);
        Text titleText = titleGo.GetComponent<Text>();
        titleText.font = UiFont;
        titleText.text = "SETTINGS";
        titleText.fontSize = Mathf.RoundToInt(54f * scale);
        titleText.fontStyle = FontStyle.Bold;
        titleText.color = TextColor;
        titleText.alignment = TextAnchor.MiddleLeft;
        titleText.raycastTarget = false;

        // CLOSE (X) pinned to the panel's top-right corner - never scrolls.
        GameObject closeGo = new GameObject(
            "CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
        closeGo.transform.SetParent(safeRect, false);
        RectTransform closeRect = (RectTransform)closeGo.transform;
        closeRect.anchorMin = new Vector2(1f, 1f);
        closeRect.anchorMax = new Vector2(1f, 1f);
        closeRect.pivot = new Vector2(0.5f, 0.5f);
        float closeOffset = closeSize * 0.5f + Mathf.RoundToInt(30f * scale);
        closeRect.anchoredPosition = new Vector2(-closeOffset, -closeOffset);
        closeRect.sizeDelta = new Vector2(closeSize, closeSize);

        Image closeImage = closeGo.GetComponent<Image>();
        closeImage.sprite = CreateCircleSprite();
        closeImage.color = CloseColor;
        closeImage.raycastTarget = true;

        Button closeButton = closeGo.GetComponent<Button>();
        closeButton.targetGraphic = closeImage;
        closeButton.onClick.AddListener(CloseSettings);

        GameObject closeLabel = new GameObject("Label", typeof(RectTransform), typeof(Text));
        closeLabel.transform.SetParent(closeGo.transform, false);
        RectTransform closeLabelRect = (RectTransform)closeLabel.transform;
        closeLabelRect.anchorMin = Vector2.zero;
        closeLabelRect.anchorMax = Vector2.one;
        closeLabelRect.offsetMin = Vector2.zero;
        closeLabelRect.offsetMax = Vector2.zero;
        Text closeText = closeLabel.GetComponent<Text>();
        closeText.font = UiFont;
        closeText.text = "X";
        closeText.fontSize = Mathf.RoundToInt(54f * scale);
        closeText.fontStyle = FontStyle.Bold;
        closeText.color = new Color(0.95f, 0.93f, 0.88f, 1f);
        closeText.alignment = TextAnchor.MiddleCenter;
        closeText.raycastTarget = false;
    }

    private void BuildScrollArea(RectTransform safeRect, float scale)
    {
        int headerHeight = Mathf.RoundToInt(120f * scale);
        int sideInset = Mathf.RoundToInt(24f * scale);

        GameObject scrollGo = new GameObject(
            "SettingsScroll",
            typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(safeRect, false);
        RectTransform scrollRect = (RectTransform)scrollGo.transform;
        scrollRect.anchorMin = Vector2.zero;
        scrollRect.anchorMax = Vector2.one;
        scrollRect.pivot = new Vector2(0.5f, 0.5f);
        scrollRect.offsetMin = new Vector2(sideInset, 0f);
        scrollRect.offsetMax = new Vector2(-sideInset, -(headerHeight + Mathf.RoundToInt(12f * scale)));

        Image scrollImage = scrollGo.GetComponent<Image>();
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

        GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(scrollGo.transform, false);
        RectTransform viewportRect = (RectTransform)viewport.transform;
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;

        GameObject content = new GameObject(
            "SettingsContent",
            typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        RectTransform contentRect = (RectTransform)content.transform;
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;

        VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.spacing = Mathf.RoundToInt(16f * scale);
        layout.padding = new RectOffset(
            Mathf.RoundToInt(20f * scale),
            Mathf.RoundToInt(20f * scale),
            Mathf.RoundToInt(12f * scale),
            Mathf.RoundToInt(24f * scale));
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = content.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        _settingsScroll.viewport = viewportRect;
        _settingsScroll.content = contentRect;

        _settingsContent = content;
    }

    private void BuildPanelRows(Transform parent, float scale)
    {
        // Subtitle
        CreateText(parent, "Make the game fit your phone",
            Mathf.RoundToInt(30f * scale), MutedColor, Mathf.RoundToInt(44f * scale));

        // Graphics quality
        CreateText(parent, "GRAPHICS QUALITY",
            Mathf.RoundToInt(32f * scale), MutedColor, Mathf.RoundToInt(48f * scale));
        _qualityNote = CreateText(parent, "",
            Mathf.RoundToInt(26f * scale), MutedColor, Mathf.RoundToInt(36f * scale));
        HorizontalLayoutGroup qualityRow = CreateRow(parent, Mathf.RoundToInt(92f * scale));

        int qualityFontSize = Mathf.RoundToInt(36f * scale);

        // AUTO = device-based preset (recommended, changes nothing until pressed).
        _autoQualityButton = CreateButton(qualityRow.transform, "AUTO", qualityFontSize,
            Mathf.RoundToInt(92f * scale),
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
            _qualityButtons.Add(CreateButton(qualityRow.transform, label, qualityFontSize,
                Mathf.RoundToInt(92f * scale),
                () =>
                {
                    MobileSettings.SetQualityLevel(level);
                    RefreshValues();
                }));
        }

        // Frame rate
        CreateText(parent, "TARGET FRAME RATE",
            Mathf.RoundToInt(32f * scale), MutedColor, Mathf.RoundToInt(48f * scale));
        HorizontalLayoutGroup fpsRow = CreateRow(parent, Mathf.RoundToInt(92f * scale));
        int[] fpsChoices = { 30, 45, 60 };
        foreach (int fps in fpsChoices)
        {
            int value = fps;
            _fpsButtons.Add(CreateButton(fpsRow.transform, value + " FPS", qualityFontSize,
                Mathf.RoundToInt(92f * scale),
                () =>
                {
                    MobileSettings.SetTargetFps(value);
                    RefreshValues();
                }));
        }

        // Render resolution (native sharpness vs FPS; ScalableBufferManager).
        // 100% renders at the phone's native screen resolution - the old
        // Fixed-DPI 200 setting made everything look like a 240p video.
        CreateText(parent, "RENDER RESOLUTION",
            Mathf.RoundToInt(32f * scale), MutedColor, Mathf.RoundToInt(48f * scale));
        HorizontalLayoutGroup renderRow = CreateRow(parent, Mathf.RoundToInt(92f * scale));
        float[] renderScales = { 1f, 0.75f, 0.5f };
        string[] renderLabels = { "100% (SHARPEST)", "75%", "50% (FASTEST)" };
        for (int i = 0; i < renderScales.Length; i++)
        {
            float scaleValue = renderScales[i];
            string scaleLabel = renderLabels[i];
            _renderScaleButtons.Add(CreateButton(renderRow.transform, scaleLabel,
                Mathf.RoundToInt(30f * scale), Mathf.RoundToInt(92f * scale),
                () =>
                {
                    MobileSettings.SetRenderScale(scaleValue);
                    RefreshValues();
                }));
        }

        // Look sensitivity
        CreateText(parent, "LOOK SENSITIVITY",
            Mathf.RoundToInt(32f * scale), MutedColor, Mathf.RoundToInt(48f * scale));
        _sensitivitySlider = CreateSlider(parent, 0.3f, 3f,
            value => MobileSettings.SetLookSensitivity(value),
            Mathf.RoundToInt(58f * scale));

        // Volume
        CreateText(parent, "SOUND VOLUME",
            Mathf.RoundToInt(32f * scale), MutedColor, Mathf.RoundToInt(48f * scale));
        _volumeSlider = CreateSlider(parent, 0f, 1f,
            value => MobileSettings.SetVolume(value),
            Mathf.RoundToInt(58f * scale));

        // Post processing (expensive full-screen effects)
        _postProcessingToggle = CreateToggle(parent,
            "POST PROCESSING (TURN OFF FOR MORE FPS)",
            value => MobileSettings.SetPostProcessing(value), scale);

        // FPS HUD (small corner counter, off by default)
        _fpsHudToggle = CreateToggle(parent,
            "SHOW FPS COUNTER (SMALL, TOP LEFT)",
            value => MobileSettings.SetShowFpsHud(value), scale);

        // Back (also reachable by the pinned CLOSE button above).
        CreateButton(parent, "BACK", Mathf.RoundToInt(40f * scale),
            Mathf.RoundToInt(96f * scale), CloseSettings);
    }

    private void RefreshValues()
    {
        SetSelected(_autoQualityButton, MobileSettings.IsAutoQuality);

        for (int i = 0; i < _qualityButtons.Count; i++)
            SetSelected(_qualityButtons[i],
                !MobileSettings.IsAutoQuality && i == QualitySettings.GetQualityLevel());

        if (_qualityNote != null)
        {
            _qualityNote.text = "AUTO = " +
                MobileDeviceTier.TierName(MobileSettings.DetectedTier) +
                " TIER -> " + MobileSettings.TierPresetName + " PRESET";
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
        UnityAction<float> onValue, float height)
    {
        GameObject go = new GameObject("Slider",
            typeof(RectTransform), typeof(Image), typeof(Slider));
        go.transform.SetParent(parent, false);

        LayoutElement le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;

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
        UnityAction<bool> onValue, float scale)
    {
        int rowHeight = Mathf.RoundToInt(84f * scale);
        int checkboxSize = Mathf.RoundToInt(74f * scale);

        // Toggle row (checkbox + label)
        GameObject row = new GameObject("ToggleRow", typeof(RectTransform));
        row.transform.SetParent(parent, false);
        LayoutElement rowLe = row.AddComponent<LayoutElement>();
        rowLe.preferredHeight = rowHeight;
        rowLe.minHeight = rowHeight;

        GameObject toggleGo = new GameObject("Checkbox",
            typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleGo.transform.SetParent(row.transform, false);
        RectTransform toggleRect = (RectTransform)toggleGo.transform;
        toggleRect.anchorMin = new Vector2(0f, 0.5f);
        toggleRect.anchorMax = new Vector2(0f, 0.5f);
        toggleRect.pivot = new Vector2(0f, 0.5f);
        toggleRect.sizeDelta = new Vector2(checkboxSize, checkboxSize);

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

        GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelGo.transform.SetParent(row.transform, false);
        RectTransform labelRect = (RectTransform)labelGo.transform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(checkboxSize + Mathf.RoundToInt(30f * scale), 0f);
        labelRect.offsetMax = new Vector2(-Mathf.RoundToInt(16f * scale), 0f);
        Text labelText = labelGo.GetComponent<Text>();
        labelText.font = UiFont;
        labelText.text = label;
        labelText.fontSize = Mathf.RoundToInt(30f * scale);
        labelText.color = MutedColor;
        labelText.alignment = TextAnchor.MiddleLeft;
        labelText.raycastTarget = false;

        Toggle toggle = toggleGo.GetComponent<Toggle>();
        toggle.targetGraphic = backgroundImage;
        toggle.graphic = checkImage;
        toggle.onValueChanged.AddListener(onValue);

        return toggle;
    }

    private static Sprite CreateCircleSprite(int size = 128)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float half = size * 0.5f;
        Color32[] px = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(half - 1.5f - distance);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        tex.SetPixels32(px);
        tex.filterMode = FilterMode.Bilinear;
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect);
    }
}

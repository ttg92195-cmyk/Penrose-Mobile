using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// Central store for the mobile-friendly runtime settings:
/// quality preset, target FPS, look sensitivity, audio volume and
/// post-processing. Values are saved with PlayerPrefs and are applied
/// automatically at app start and on every scene load.
///
/// AUTO does NOT guess a per-device graphics bundle any more. It applies
/// the AUTHORED defaults that produced the original PC horror look in
/// Build #4: the Android default quality from QualitySettings.asset, the
/// native render resolution, post-processing ON and a 60 FPS cap. Picking
/// any specific quality/FPS/post-processing option in the Settings panel
/// switches to manual mode; pressing AUTO goes back to the authored
/// defaults. Look sensitivity and volume are always manual.
/// </summary>
public static class MobileSettings
{
    private const string Prefix = "penrose.";
    private const string KeySensitivity = Prefix + "lookSensitivity";
    private const string KeyVolume = Prefix + "volume";
    private const string KeyFps = Prefix + "targetFps";
    private const string KeyQuality = Prefix + "qualityLevel";
    private const string KeyPostProcessing = Prefix + "postProcessing";
    private const string KeyQualityMode = Prefix + "qualityMode";   // 0 = auto, 1 = manual
    private const string KeyShowFps = Prefix + "showFpsHud";
    private const string KeyRenderScale = Prefix + "renderScale";
    private const string KeySettingsVersion = Prefix + "settingsVersion";

    /// <summary>One-time migration bump. v3 = AUTO no longer overrides the
    /// authored graphics pipeline; installs with stored preferences re-run
    /// AUTO once so the defaults take effect. v4 = AUTO now picks the
    /// tier-based quality preset (Very Low / Medium / Ultra) instead of the
    /// Android platform default, so every install re-runs AUTO once.</summary>
    private const int CurrentSettingsVersion = 4;

    /// <summary>Raised after any setting changes (UI can refresh).</summary>
    public static event Action Changed;

    public static float LookSensitivity { get; private set; } = 1f;
    public static float Volume { get; private set; } = 1f;
    public static int TargetFps { get; private set; } = 60;
    public static int QualityLevel { get; private set; } = -1;   // -1 = platform default
    public static bool PostProcessingEnabled { get; private set; } = true;

    /// <summary>True while the graphics bundle follows the authored AUTO
    /// defaults (not a manual player choice).</summary>
    public static bool IsAutoQuality { get; private set; } = true;

    /// <summary>Small FPS corner HUD (FPSCounter) - off by default so normal
    /// play keeps the screen clean; toggle lives in the Settings panel.</summary>
    public static bool ShowFpsHud { get; private set; } = false;

    /// <summary>Dynamic render resolution factor (0.3..1.0). 1.0 renders at
    /// the native screen resolution; lower values trade sharpness for FPS
    /// via ScalableBufferManager. Replaces the old Fixed-DPI 200 project
    /// setting that made every phone render at roughly half resolution
    /// (the "240p" blur reported by playtesters). Stored as 0 while unset;
    /// the first AUTO apply then selects the native resolution (1.0).</summary>
    public static float RenderScale { get; private set; } = 0f;

    /// <summary>Device tier from the last auto detection (for UI display).</summary>
    public static DeviceTier DetectedTier { get; private set; } = DeviceTier.Medium;

    /// <summary>Name of the quality preset the last AUTO apply selected
    /// (for the toast / status overlay).</summary>
    public static string TierPresetName { get; private set; } = "DEFAULT";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadSavedValues()
    {
        LookSensitivity = PlayerPrefs.GetFloat(KeySensitivity, 1f);
        Volume = PlayerPrefs.GetFloat(KeyVolume, 1f);
        ShowFpsHud = PlayerPrefs.GetInt(KeyShowFps, 0) == 1;
        RenderScale = PlayerPrefs.GetFloat(KeyRenderScale, 0f);

        // Fresh install -> AUTO (device-based). A quality choice saved by an
        // older build without a mode key counts as manual.
        if (!PlayerPrefs.HasKey(KeyQualityMode))
            IsAutoQuality = !PlayerPrefs.HasKey(KeyQuality);
        else
            IsAutoQuality = PlayerPrefs.GetInt(KeyQualityMode, 0) == 0;

        // One-time settings migration (see CurrentSettingsVersion). Forces
        // a single AUTO re-apply so the authored-look defaults reach
        // installs that already stored an older graphics bundle. A choice
        // the player makes in Settings afterwards still wins, as always.
        if (PlayerPrefs.GetInt(KeySettingsVersion, 0) < CurrentSettingsVersion)
        {
            IsAutoQuality = true;
            // A render scale saved by an older AUTO preset was the AUTO
            // choice, not the player's - drop it so the v3 AUTO re-pick
            // below selects the native resolution again.
            RenderScale = 0f;
            PlayerPrefs.DeleteKey(KeyRenderScale);
            PlayerPrefs.SetInt(KeySettingsVersion, CurrentSettingsVersion);
            PlayerPrefs.Save();
        }

        if (IsAutoQuality)
        {
            ApplyAutoQuality();
        }
        else
        {
            QualityLevel = PlayerPrefs.GetInt(KeyQuality, -1);
            TargetFps = PlayerPrefs.GetInt(KeyFps, 60);
            // The saved player choice wins; the default is ON so manual
            // installs without a stored key keep the authored look too.
            PostProcessingEnabled = PlayerPrefs.GetInt(KeyPostProcessing, 1) == 1;

            ApplyGlobal();

            // Manual quality with no saved render scale (old install): go
            // native rather than staying unset.
            if (RenderScale <= 0.01f)
                RenderScale = 1f;
        }

        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;

        if (Application.isMobilePlatform)
            ShowTierToast();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyToActiveScene();
    }

    /// <summary>Global settings: FPS cap, volume and quality preset.</summary>
    public static void ApplyGlobal()
    {
        Application.targetFrameRate = TargetFps;
        AudioListener.volume = Volume;

        if (QualityLevel >= 0 &&
            QualityLevel < QualitySettings.names.Length &&
            QualitySettings.GetQualityLevel() != QualityLevel)
        {
            QualitySettings.SetQualityLevel(QualityLevel, true);
        }
    }

    /// <summary>Per-scene settings (post-processing toggle + render scale;
    /// re-applied on every scene load because some Android drivers reset
    /// the scalable buffers when the render surface is recreated).</summary>
    public static void ApplyToActiveScene()
    {
        ApplyPostProcessing();
        ApplyRenderScale();
    }

    private static void ApplyPostProcessing()
    {
        // Post-processing is one of the heaviest full-screen costs on mobile
        // GPUs; the Settings panel lets the player switch it off.
        // PostProcessing Stack v2 exposes the camera-side component as
        // PostProcessLayer (there is no PostProcessBehaviour type).
        try
        {
            var layer = UnityEngine.Object.FindFirstObjectByType<PostProcessLayer>(
                FindObjectsInactive.Include);
            if (layer != null)
                layer.enabled = PostProcessingEnabled;
        }
        catch (Exception e)
        {
            Debug.LogWarning("MobileSettings: post-processing toggle failed: " + e.Message);
        }
    }

    // --------------------------------------------------
    // AUTO GRAPHICS PRESET (AUTHORED DEFAULTS)
    // --------------------------------------------------

    /// <summary>Switches the graphics bundle back to the authored AUTO
    /// defaults (original PC look).</summary>
    public static void SetAutoQuality()
    {
        IsAutoQuality = true;
        ApplyAutoQuality();
        Changed?.Invoke();
    }

    /// <summary>
    /// Applies the AUTHORED default graphics bundle (platform default
    /// quality, native render resolution, post-processing on, 60 FPS cap)
    /// and persists it. Runs on first launch, after a settings-version
    /// migration, and whenever the player presses AUTO in Settings.
    /// </summary>
    private static void ApplyAutoQuality()
    {
        DetectedTier = MobileDeviceTier.Detect();

        // TIER PRESET (playtest round 2026-12-25). AUTO now maps the
        // detected device tier onto the project's three authored quality
        // presets instead of holding the Android platform default for
        // everyone:
        //   LOW          -> Very Low (shadows off, reduced mips, 0.75x render)
        //   MEDIUM       -> Medium  (hard shadows 20 m, mips -1, native)
        //   HIGH / ULTRA -> Ultra   (PC parity: soft shadows 150 m, AA 4x)
        // The player can still pick every preset manually in Settings.
        QualityLevel = TierPresetLevel(DetectedTier);
        TargetFps = 60;
        PostProcessingEnabled = true;

        TierPresetName =
            QualityLevel >= 0 && QualityLevel < QualitySettings.names.Length
                ? QualitySettings.names[QualityLevel].ToUpperInvariant()
                : "DEFAULT";

        // First launch only: LOW-tier devices start at a reduced render
        // resolution for headroom; every other tier renders native.
        // Later launches keep the player's own choice made in Settings.
        if (RenderScale <= 0.01f)
        {
            RenderScale = DetectedTier == DeviceTier.Low ? 0.75f : 1f;
            PlayerPrefs.SetFloat(KeyRenderScale, RenderScale);
        }

        PlayerPrefs.SetInt(KeyQualityMode, 0);
        PlayerPrefs.SetInt(KeyQuality, QualityLevel);
        PlayerPrefs.SetInt(KeyFps, TargetFps);
        PlayerPrefs.SetInt(KeyPostProcessing, PostProcessingEnabled ? 1 : 0);
        PlayerPrefs.Save();

        Debug.Log("MobileSettings: AUTO (tier preset) -> quality '" +
                  TierPresetName + "', fps " + TargetFps +
                  ", renderScale " + RenderScale +
                  " (tier " + MobileDeviceTier.TierName(DetectedTier) + ")");

        ApplyGlobal();
        ApplyToActiveScene();
    }

    // --------------------------------------------------
    // TIER -> QUALITY PRESET MAPPING
    // --------------------------------------------------

    /// <summary>Maps the detected device tier to one of the project's
    /// authored quality presets, matched by NAME so renamed or reordered
    /// presets stay safe. Returns -1 (= keep the platform default) when no
    /// matching preset exists.</summary>
    private static int TierPresetLevel(DeviceTier tier)
    {
        string wanted;
        switch (tier)
        {
            case DeviceTier.Low:
                wanted = "Very Low";
                break;
            case DeviceTier.Ultra:
                wanted = "Ultra";
                break;
            default:
                wanted = "Medium";      // Medium and High tiers
                break;
        }

        string[] names = QualitySettings.names;
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], wanted, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    // --------------------------------------------------
    // SETTERS (called by the Settings panel; persist + apply)
    // --------------------------------------------------

    public static void SetLookSensitivity(float value)
    {
        LookSensitivity = Mathf.Clamp(value, 0.2f, 3f);
        PlayerPrefs.SetFloat(KeySensitivity, LookSensitivity);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void SetVolume(float value)
    {
        Volume = Mathf.Clamp01(value);
        AudioListener.volume = Volume;
        PlayerPrefs.SetFloat(KeyVolume, Volume);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void SetTargetFps(int fps)
    {
        TargetFps = Mathf.Clamp(fps, 15, 120);
        Application.targetFrameRate = TargetFps;
        MarkManual();
        PlayerPrefs.SetInt(KeyFps, TargetFps);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void SetQualityLevel(int level)
    {
        if (level < 0 || level >= QualitySettings.names.Length)
            return;

        QualityLevel = level;
        QualitySettings.SetQualityLevel(level, true);
        MarkManual();
        PlayerPrefs.SetInt(KeyQuality, level);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void SetPostProcessing(bool enabled)
    {
        PostProcessingEnabled = enabled;
        ApplyPostProcessing();
        MarkManual();
        PlayerPrefs.SetInt(KeyPostProcessing, enabled ? 1 : 0);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    /// <summary>Any explicit quality/FPS/post-processing choice leaves AUTO.</summary>
    private static void MarkManual()
    {
        IsAutoQuality = false;
        PlayerPrefs.SetInt(KeyQualityMode, 1);
    }

    public static void SetShowFpsHud(bool enabled)
    {
        ShowFpsHud = enabled;
        PlayerPrefs.SetInt(KeyShowFps, enabled ? 1 : 0);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    /// <summary>Render resolution choice from the Settings panel. Independent
    /// of the AUTO quality bundle: once the player picks a value it persists
    /// across launches exactly like look sensitivity and volume.</summary>
    public static void SetRenderScale(float scale)
    {
        RenderScale = Mathf.Clamp(scale, 0.3f, 1f);
        ApplyRenderScale();
        PlayerPrefs.SetFloat(KeyRenderScale, RenderScale);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    private static void ApplyRenderScale()
    {
        if (RenderScale <= 0.01f)
            return;

        try
        {
            ScalableBufferManager.ResizeBuffers(RenderScale, RenderScale);
        }
        catch (Exception e)
        {
            Debug.LogWarning("MobileSettings: render scale failed: " + e.Message);
        }
    }

    // --------------------------------------------------
    // FIRST-LAUNCH TOAST (shows which tier was detected)
    // --------------------------------------------------

    private static Font LoadUiFont()
    {
        try { return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
        catch { }

        try { return Resources.GetBuiltinResource<Font>("Arial.ttf"); }
        catch { return null; }
    }

    private static void ShowTierToast()
    {
        try
        {
            var canvasGo = new GameObject(
                "MobileSettingsToast", typeof(Canvas), typeof(CanvasScaler));
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);

            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 250;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var root = new GameObject("Toast", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(canvasGo.transform, false);
            var rootRect = (RectTransform)root.transform;
            rootRect.anchorMin = new Vector2(0.5f, 1f);
            rootRect.anchorMax = new Vector2(0.5f, 1f);
            rootRect.pivot = new Vector2(0.5f, 1f);
            rootRect.anchoredPosition = new Vector2(0f, -36f);
            rootRect.sizeDelta = new Vector2(820f, 64f);

            var backgroundImage = root.GetComponent<Image>();
            backgroundImage.color = new Color(0f, 0f, 0f, 0.74f);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(root.transform, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textGo.GetComponent<Text>();
            text.font = LoadUiFont();
            text.text = "GRAPHICS: AUTO (" + MobileDeviceTier.TierName(DetectedTier) +
                        " -> " + TierPresetName + ")";
            text.fontSize = 30;
            text.color = new Color(0.92f, 0.90f, 0.86f, 1f);
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;

            UnityEngine.Object.Destroy(canvasGo, 5f);
        }
        catch (Exception e)
        {
            Debug.LogWarning("MobileSettings: tier toast failed: " + e.Message);
        }
    }
}

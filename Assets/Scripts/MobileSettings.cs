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
/// On first launch (no saved preferences) the graphics bundle - quality
/// level, post-processing and target FPS - is picked automatically from the
/// device tier (MobileDeviceTier), so each phone gets a sensible default.
/// Picking any specific quality/FPS/post-processing option in the Settings
/// panel switches to manual mode; pressing AUTO goes back to device-based
/// presets. Look sensitivity and volume are always manual.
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

    /// <summary>Raised after any setting changes (UI can refresh).</summary>
    public static event Action Changed;

    public static float LookSensitivity { get; private set; } = 1f;
    public static float Volume { get; private set; } = 1f;
    public static int TargetFps { get; private set; } = 60;
    public static int QualityLevel { get; private set; } = -1;   // -1 = platform default
    public static bool PostProcessingEnabled { get; private set; } = true;

    /// <summary>True while the graphics bundle follows the device tier.</summary>
    public static bool IsAutoQuality { get; private set; } = true;

    /// <summary>Small FPS corner HUD (FPSCounter) - off by default so normal
    /// play keeps the screen clean; toggle lives in the Settings panel.</summary>
    public static bool ShowFpsHud { get; private set; } = false;

    /// <summary>Device tier from the last auto detection (for UI display).</summary>
    public static DeviceTier DetectedTier { get; private set; } = DeviceTier.Medium;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadSavedValues()
    {
        LookSensitivity = PlayerPrefs.GetFloat(KeySensitivity, 1f);
        Volume = PlayerPrefs.GetFloat(KeyVolume, 1f);
        ShowFpsHud = PlayerPrefs.GetInt(KeyShowFps, 0) == 1;

        // Fresh install -> AUTO (device-based). A quality choice saved by an
        // older build without a mode key counts as manual.
        if (!PlayerPrefs.HasKey(KeyQualityMode))
            IsAutoQuality = !PlayerPrefs.HasKey(KeyQuality);
        else
            IsAutoQuality = PlayerPrefs.GetInt(KeyQualityMode, 0) == 0;

        if (IsAutoQuality)
        {
            ApplyAutoQuality();
        }
        else
        {
            QualityLevel = PlayerPrefs.GetInt(KeyQuality, -1);
            TargetFps = PlayerPrefs.GetInt(KeyFps, 60);
            // Post-processing is one of the heaviest full-screen costs on
            // mobile GPUs; the saved player choice wins.
            PostProcessingEnabled = PlayerPrefs.GetInt(
                KeyPostProcessing, Application.isMobilePlatform ? 0 : 1) == 1;

            ApplyGlobal();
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

    /// <summary>Per-scene settings (currently: post-processing toggle).</summary>
    public static void ApplyToActiveScene()
    {
        ApplyPostProcessing();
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
    // AUTO DEVICE TIER PRESET
    // --------------------------------------------------

    /// <summary>Switches the graphics bundle back to device-based AUTO.</summary>
    public static void SetAutoQuality()
    {
        IsAutoQuality = true;
        ApplyAutoQuality();
        Changed?.Invoke();
    }

    /// <summary>
    /// Detects the device tier and applies its recommended quality level,
    /// post-processing and target FPS as one bundle, then persists it.
    /// </summary>
    private static void ApplyAutoQuality()
    {
        DetectedTier = MobileDeviceTier.Detect();
        QualityLevel = MobileDeviceTier.QualityLevelFor(DetectedTier);
        TargetFps = MobileDeviceTier.TargetFpsFor(DetectedTier);
        PostProcessingEnabled = MobileDeviceTier.PostProcessingFor(DetectedTier);

        PlayerPrefs.SetInt(KeyQualityMode, 0);
        PlayerPrefs.SetInt(KeyQuality, QualityLevel);
        PlayerPrefs.SetInt(KeyFps, TargetFps);
        PlayerPrefs.SetInt(KeyPostProcessing, PostProcessingEnabled ? 1 : 0);
        PlayerPrefs.Save();

        Debug.Log($"MobileSettings: AUTO quality for tier " +
                  $"{MobileDeviceTier.TierName(DetectedTier)} -> " +
                  $"quality {QualityLevel}, fps {TargetFps}, " +
                  $"postProcessing {PostProcessingEnabled}");

        ApplyGlobal();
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
            text.text = "GRAPHICS: AUTO (" + MobileDeviceTier.TierName(DetectedTier) + ")";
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

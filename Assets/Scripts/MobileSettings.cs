using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// Central store for the mobile-friendly runtime settings:
/// quality preset, target FPS, look sensitivity, audio volume and
/// post-processing. Values are saved with PlayerPrefs and are applied
/// automatically at app start and on every scene load.
///
/// The Settings panel (HomeMenu) writes through this class; gameplay
/// scripts read the current values from here, so changes apply instantly
/// without touching scene objects.
/// </summary>
public static class MobileSettings
{
    private const string Prefix = "penrose.";
    private const string KeySensitivity = Prefix + "lookSensitivity";
    private const string KeyVolume = Prefix + "volume";
    private const string KeyFps = Prefix + "targetFps";
    private const string KeyQuality = Prefix + "qualityLevel";
    private const string KeyPostProcessing = Prefix + "postProcessing";

    /// <summary>Raised after any setting changes (UI can refresh).</summary>
    public static event Action Changed;

    public static float LookSensitivity { get; private set; } = 1f;
    public static float Volume { get; private set; } = 1f;
    public static int TargetFps { get; private set; } = 60;
    public static int QualityLevel { get; private set; } = -1;   // -1 = platform default
    public static bool PostProcessingEnabled { get; private set; } = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadSavedValues()
    {
        LookSensitivity = PlayerPrefs.GetFloat(KeySensitivity, 1f);
        Volume = PlayerPrefs.GetFloat(KeyVolume, 1f);
        TargetFps = PlayerPrefs.GetInt(KeyFps, 60);
        QualityLevel = PlayerPrefs.GetInt(KeyQuality, -1);
        // Post-processing is one of the heaviest full-screen costs on mobile
        // GPUs, so it defaults to OFF on phones/tablets (ON elsewhere). A
        // saved player choice always wins.
        PostProcessingEnabled = PlayerPrefs.GetInt(
            KeyPostProcessing, Application.isMobilePlatform ? 0 : 1) == 1;

        ApplyGlobal();

        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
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
        try
        {
            var behaviour = UnityEngine.Object.FindFirstObjectByType<PostProcessBehaviour>(
                FindObjectsInactive.Include);
            if (behaviour != null)
                behaviour.enabled = PostProcessingEnabled;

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
        PlayerPrefs.SetInt(KeyQuality, level);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void SetPostProcessing(bool enabled)
    {
        PostProcessingEnabled = enabled;
        ApplyPostProcessing();
        PlayerPrefs.SetInt(KeyPostProcessing, enabled ? 1 : 0);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }
}

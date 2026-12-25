using UnityEngine;

/// <summary>
/// Coarse mobile device tier detection from hardware info. Used to pick a
/// sensible default graphics quality on first launch ("AUTO" in Settings).
/// The minimum AUTO quality is Medium: the authored scene has 35 mixed
/// lights that cast realtime shadows, and the "Very Low" preset disables
/// shadow rendering entirely (light floods through every prop - the scene
/// loses its dark pockets) while also halving texture resolution. Weak
/// phones therefore still get Medium for an authentic PC look, and the
/// player can lower it manually in Settings if the frame rate drops.
/// </summary>
public enum DeviceTier
{
    Low = 0,
    Medium = 1,
    High = 2,
    Ultra = 3
}

public static class MobileDeviceTier
{
    /// <summary>Human-readable tier name for UI and logs.</summary>
    public static string TierName(DeviceTier tier)
    {
        switch (tier)
        {
            case DeviceTier.Low:
                return "LOW";
            case DeviceTier.Medium:
                return "MEDIUM";
            case DeviceTier.High:
                return "HIGH";
            default:
                return "ULTRA";
        }
    }

    /// <summary>
    /// Detects a coarse device tier from RAM, VRAM, CPU cores, shader
    /// capability, refresh rate and screen size. Never throws; falls back to
    /// Medium when the hardware reports nothing useful (some Android drivers
    /// report 0 values).
    /// </summary>
    public static DeviceTier Detect()
    {
        try
        {
            int ramMb = SystemInfo.systemMemorySize;            // system RAM, MB
            int vramMb = SystemInfo.graphicsMemorySize;         // video RAM, MB (0 = unknown)
            int cores = SystemInfo.processorCount;
            int shaderLevel = SystemInfo.graphicsShaderLevel;   // 35 = ES3.1, 45+, 50 = Vulkan class
            int refresh = Mathf.RoundToInt(Screen.currentResolution.refreshRate);
            long pixels = (long)Screen.currentResolution.width * Screen.currentResolution.height;

            int score = 0;

            // System RAM: the most reliable signal on Android.
            if (ramMb >= 8000) score += 4;
            else if (ramMb >= 6000) score += 3;
            else if (ramMb >= 4000) score += 2;
            else if (ramMb > 0) score += 1;

            // GPU memory (may be 0/unknown on some drivers - just skip then).
            if (vramMb >= 4096) score += 3;
            else if (vramMb >= 2048) score += 2;
            else if (vramMb >= 1024) score += 1;

            // CPU cores.
            if (cores >= 8) score += 2;
            else if (cores >= 6) score += 1;

            // Shader capability (Vulkan / Metal class GPUs).
            if (shaderLevel >= 45) score += 1;

            // Screen resolution and refresh rate.
            if (pixels >= 2200L * 1300L) score += 1;
            if (refresh >= 90) score += 1;

            // Map the score (roughly 0..11) to a tier.
            if (score >= 9) return DeviceTier.Ultra;
            if (score >= 6) return DeviceTier.High;
            if (score >= 3) return DeviceTier.Medium;
            return DeviceTier.Low;
        }
        catch
        {
            return DeviceTier.Medium;
        }
    }

    /// <summary>QualitySettings level index for a tier (clamped to what
    /// exists). The project ships 3 levels: 0 = "Very Low" (no realtime
    /// shadows, half-resolution textures), 1 = "Medium" (hard realtime
    /// shadows, full-resolution textures), 2 = "Ultra" (soft shadows,
    /// 4x MSAA). LOW-tier devices get Medium, never Very Low, because
    /// disabling realtime shadow rendering washes out the authored horror
    /// lighting; only the player can go lower, from Settings.</summary>
    public static int QualityLevelFor(DeviceTier tier)
    {
        int max = QualitySettings.names.Length - 1;
        if (max < 0)
            return 0;

        switch (tier)
        {
            case DeviceTier.Low:
                // Medium minimum - see class summary. Very Low kills the
                // realtime shadows of the 35 mixed scene lights and halves
                // every texture, which is what broke the original look.
                return Mathf.Clamp(1, 0, max);
            case DeviceTier.Medium:
                return Mathf.Clamp(1, 0, max);
            case DeviceTier.High:
                return Mathf.Clamp(2, 0, max);
            default:
                return max;
        }
    }

    /// <summary>Whether post-processing should be enabled for a tier.</summary>
    public static bool PostProcessingFor(DeviceTier tier)
    {
        return tier >= DeviceTier.High;
    }

    /// <summary>Recommended target FPS for a tier.</summary>
    public static int TargetFpsFor(DeviceTier tier)
    {
        switch (tier)
        {
            case DeviceTier.Low:
                return 45;
            default:
                return 60;
        }
    }

    /// <summary>
    /// Default dynamic render resolution for a tier. Replaces the old
    /// Fixed-DPI 200 project setting: weak phones render at 50%, mid
    /// devices at 75% and strong ones at native resolution. The player
    /// can override this with the RENDER RESOLUTION row in Settings.
    /// </summary>
    public static float RenderScaleFor(DeviceTier tier)
    {
        switch (tier)
        {
            case DeviceTier.Low:
                return 0.5f;
            case DeviceTier.Medium:
                return 0.75f;
            default:
                return 1f;
        }
    }
}

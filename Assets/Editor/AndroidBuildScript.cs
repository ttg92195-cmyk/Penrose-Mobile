#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Penrose
{
    /// <summary>
    /// CI build entry point used by .github/workflows/build-android.yml.
    /// Builds an installable Android APK with the project's existing
    /// Player Settings (IL2CPP, MinSdk 25, landscape only).
    ///
    /// Textures are imported exactly as authored - no build-time size caps.
    /// The caps that used to live here (4K -> 2K/1K) reduced material
    /// sharpness below the original PC presentation and are removed; the
    /// authored QualitySettings mipmap limit already controls texture
    /// memory at runtime without permanently degrading the assets.
    ///
    /// Signing: no custom keystore is configured, so the APK is signed with
    /// Unity's debug keystore - fine for sideload testing. A release keystore
    /// is required later for Google Play.
    /// </summary>
    public static class EditorBuild
    {
        public static void BuildAndroidAPK()
        {
            var enabledScenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene != null && scene.enabled)
                {
                    enabledScenes.Add(scene.path);
                }
            }

            if (enabledScenes.Count == 0)
            {
                Debug.LogError("[PenroseBuild] No enabled scenes in Build Settings - add at least one scene.");
                EditorApplication.Exit(3);
                return;
            }

            Debug.Log("[PenroseBuild] Scenes: " + string.Join(", ", enabledScenes));

            const string outputDir = "build/Android";
            const string outputPath = outputDir + "/Penrose.apk";
            Directory.CreateDirectory(outputDir);

            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = enabledScenes.ToArray(),
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);

            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[PenroseBuild] Build succeeded: {outputPath} ({report.summary.totalSize / (1024 * 1024)} MB)");
                EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError($"[PenroseBuild] Build failed with result {report.summary.result} " +
                               $"({report.summary.totalErrors} errors). See log above.");
                EditorApplication.Exit(2);
            }
        }
    }
}
#endif

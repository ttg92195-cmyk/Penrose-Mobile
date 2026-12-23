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
    /// Before building, mobile texture limits are applied: 4K textures
    /// are capped at 2K (color maps) / 1K (normal, masks, noise) for the
    /// Android platform. This slashes GPU memory bandwidth, which is the
    /// main FPS killer on phones, and shrinks the APK.
    ///
    /// Signing: no custom keystore is configured, so the APK is signed with
    /// Unity's debug keystore - fine for sideload testing. A release keystore
    /// is required later for Google Play.
    /// </summary>
    public static class EditorBuild
    {
        public static void BuildAndroidAPK()
        {
            CapAndroidTextures();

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

        /// <summary>
        /// Caps Android texture sizes for every Texture2D import in the
        /// project. 2048 for color/detail maps, 1024 for data maps (normal,
        /// AO, metallic, roughness, masks, noise, displacement). The Android
        /// platform override is used so desktop previews are untouched.
        /// </summary>
        private static void CapAndroidTextures()
        {
            const int colorCap = 2048;
            const int maskCap = 1024;

            string[] guids = AssetDatabase.FindAssets("t:Texture2D");
            int changed = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/"))
                    continue;

                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null)
                    continue;

                string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                bool isMask =
                    name.Contains("_nor") || name.Contains("normal") ||
                    name.Contains("_ao") || name.Contains("occlusion") ||
                    name.Contains("metallic") || name.Contains("_metal") ||
                    name.Contains("rough") || name.Contains("_m_g") ||
                    name.Contains("mask") || name.Contains("noise") ||
                    name.Contains("disp") || name.Contains("glitch") ||
                    name.Contains("gradient");

                int cap = isMask ? maskCap : colorCap;

                // Skip imports that already respect the cap - avoids
                // pointless reimports on cached builds.
                TextureImporterPlatformSettings ps =
                    importer.GetPlatformTextureSettings("Android");
                if (ps.overridden && ps.maxTextureSize <= cap)
                    continue;
                if (!ps.overridden && importer.maxTextureSize <= cap)
                    continue;

                TextureImporterPlatformSettings androidSettings =
                    new TextureImporterPlatformSettings();
                androidSettings.name = "Android";
                androidSettings.overridden = true;
                androidSettings.maxTextureSize = cap;
                androidSettings.format = TextureImporterFormat.Automatic;
                androidSettings.textureCompression = TextureImporterCompression.Compressed;

                importer.SetPlatformTextureSettings(androidSettings);
                importer.SaveAndReimport();
                changed++;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[PenroseBuild] Android texture caps applied to {changed} texture(s).");
        }
    }
}
#endif

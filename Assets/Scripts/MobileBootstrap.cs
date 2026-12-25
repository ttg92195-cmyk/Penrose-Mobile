using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityStandardAssets.Characters.FirstPerson;

namespace PenroseMobile
{
    /// <summary>
    /// Master bootstrapper for every runtime-installed mobile system in
    /// PENROSE. The project is built purely through GitHub Actions, so
    /// nothing may depend on Inspector assignments: everything mobile is
    /// created and connected in code.
    ///
    /// What this bootstrapper does (one persistent DontDestroyOnLoad root):
    /// 1. MobileDebugOverlay  - small top-right status text that confirms
    ///    the mobile stack is alive (scene, surface resolution, render
    ///    scale, quality level, FPS, patched cameras) and prints runtime
    ///    exceptions on screen so a phone tester can verify without logs.
    /// 2. MobileRenderResolution - enables camera.allowDynamicResolution on
    ///    every camera. Without this flag ScalableBufferManager.ResizeBuffers
    ///    (used by the RENDER RESOLUTION row in Settings) has no effect,
    ///    which is why the render-scale row appeared dead in playtests.
    /// 3. MobilePlatformGuard - guarantees an EventSystem exists (touch UI),
    ///    keeps PC cursor-lock logic from surfacing on mobile and stops the
    ///    screen from dimming mid-game.
    /// 4. MobileActionButtons - gameplay-only TORCH / ABSORB touch buttons
    ///    wired to PlayerBehaviour.ToggleFlashlightMobile() and the
    ///    AnomalyDetector hold-to-absorb mechanic.
    /// 5. MobileLightingFix - per scene pass that (a) keeps the scene's
    ///    AUTHORED full-screen camera effects running exactly like the PC
    ///    original (ColorCorrectionCurves dark grade, VignetteAndChromatic
    ///    Aberration, Antialiasing FXAA, GlitchEffect during anomalies) and
    ///    only disables the legacy Standard Assets effects that are NOT
    ///    part of the Game scene and are known to be fragile on Android
    ///    drivers, plus (b) repairs materials whose shader failed to load
    ///    on the device by swapping them to the Standard shader while
    ///    keeping every texture. Scene lighting (ambient, fog, shadows,
    ///    light intensities) is never overridden - everything stays exactly
    ///    as authored, so the dark pockets and mood of the original PC
    ///    presentation survive untouched.
    ///
    /// 6. PlayerFallGuard - safety net that teleports the player back to
    ///    the last solid ground after a sustained free fall, so a dropped
    ///    frame can never end in falling through the world forever.
    ///
    /// Scripts that already self-initialise are verified, not duplicated:
    /// MobileSettings (BeforeSceneLoad), MobilePauseMenu's router,
    /// MobileSceneUiFix, and the scene-attached MobileJoystick /
    /// MobileLookArea / FPSCounter / HomeMenu. Their presence is reported
    /// in the overlay so a disconnected script is visible on the phone.
    /// </summary>
    public static class MobileBootstrap
    {
        public const string RootName = "PenroseMobileRoot";

        private static bool _booted;

        // Status registry read by MobileDebugOverlay.
        public static bool SettingsLoaded;
        public static bool PauseRouterFound;
        public static bool SceneUiFixFound;
        public static bool JoystickFound;
        public static bool LookAreaFound;
        public static bool HomeMenuFound;
        public static bool EventSystemFound;
        public static int CamerasPatched;
        public static int EffectsDisabled;
        public static int ShadersRepaired;
        public static bool ActionButtonsActive;
        public static bool DynamicResolutionSupported;
        public static string SurfaceResolution = "unknown";
        public static string LastSceneName = "";
        public static int ErrorCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_booted)
                return;
            _booted = true;

            try
            {
                // MobileSettings ran earlier (BeforeSceneLoad) and applied the
                // saved/AUTO graphics bundle; reaching Boot means it succeeded.
                SettingsLoaded = true;
                DynamicResolutionSupported = SystemInfo.supportsDynamicResolution;

                GameObject root = new GameObject(RootName);
                UnityEngine.Object.DontDestroyOnLoad(root);
                root.AddComponent<MobileDebugOverlay>();
                root.AddComponent<MobileRenderResolution>();
                root.AddComponent<MobilePlatformGuard>();
                root.AddComponent<MobileActionButtons>();
                root.AddComponent<PlayerFallGuard>();
                root.AddComponent<MobileFlashlightCookie>();

                SceneManager.sceneLoaded -= OnSceneLoaded;
                SceneManager.sceneLoaded += OnSceneLoaded;

                RunScenePass(SceneManager.GetActiveScene().name);
                MobileDebugOverlay.Announce();
            }
            catch (Exception e)
            {
                MobileDebugOverlay.ReportException("boot: " + e.Message);
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RunScenePass(scene.name);
            MobileDebugOverlay.Announce();
        }

        /// <summary>One maintenance pass over the freshly loaded scene.</summary>
        private static void RunScenePass(string sceneName)
        {
            LastSceneName = sceneName;
            SurfaceResolution = Screen.width + "x" + Screen.height;

            try
            {
                // Touch UI needs an EventSystem with an input module.
                EventSystemFound = MobilePlatformGuard.EnsureEventSystem();

                // PC-only leftovers (cursor lock) must not surface on mobile.
                if (Application.isMobilePlatform)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = false;
                    Screen.sleepTimeout = SleepTimeout.NeverSleep;
                }

                // Verify which mobile components really exist in the scene so
                // a disconnected script shows up on the overlay.
                JoystickFound = FindExists<MobileJoystick>();
                LookAreaFound = FindExists<MobileLookArea>();
                HomeMenuFound = FindExists<HomeMenu>();
                SceneUiFixFound = FindExists<MobileSceneUiFix>();
                PauseRouterFound = GameObject.Find("MobilePauseBootstrap") != null;

                // The RENDER RESOLUTION row only works on cameras whose
                // allowDynamicResolution flag is on; patch them all, then
                // re-apply so ScalableBufferManager runs after the flags.
                if (Application.isMobilePlatform)
                {
                    CamerasPatched = MobileRenderResolution.EnableOnAllCameras();
                    MobileSettings.ApplyToActiveScene();
                    MobileLightingFix.ApplyToScene();
                }
            }
            catch (Exception e)
            {
                MobileDebugOverlay.ReportException("bootstrap: " + e.Message);
            }
        }

        private static bool FindExists<T>() where T : UnityEngine.Object
        {
            T found = UnityEngine.Object.FindFirstObjectByType<T>(
                FindObjectsInactive.Include);
            return found != null;
        }
    }

    /// <summary>
    /// Per-scene mobile rendering repair pass (mobile only):
    /// 1. Keeps the AUTHORED PC visual stack untouched. The Game scene
    ///    camera ships with enabled ColorCorrectionCurves (the dark warm
    ///    desaturated grade that makes the horror mood), VignetteAnd
    ///    ChromaticAberration (dark frame edges) and Antialiasing (FXAA2)
    ///    - all three are part of the original PC look and are left ON.
    ///    The GlitchEffect starts disabled and is enabled by AnomalyManager
    ///    during anomaly moments; because disabled behaviours are never
    ///    touched by this pass, it keeps working exactly like on PC.
    ///    Only the legacy Standard Assets effects that are NOT used by the
    ///    Game scene and are known to be fragile on GLES3/Vulkan drivers
    ///    (Bloom, SunShafts, DepthOfField, Tonemapping...) stay on the
    ///    disable list - if they are ever added to a scene they cannot
    ///    turn the whole frame magenta. The PPv2 PostProcessLayer is NOT
    ///    touched here; it is already gated by
    ///    MobileSettings.PostProcessingEnabled.
    /// 2. Scene lighting is NEVER overridden. The earlier mobile-only
    ///    ambient/fog overrides (flat 0.02 ambient, black fog) were
    ///    REMOVED: the authored Game scene ships with ambient intensity 0
    ///    and exponential grey fog (RGB 0.147), which together with the
    ///    re-enabled colour-correction LUT reproduce the original PC
    ///    darkness exactly. Every RenderSettings value now stays as
    ///    authored.
    /// 3. Scans every visible renderer for materials whose shader is null
    ///    or was swapped to Hidden/InternalErrorShader (the magenta error
    ///    shader). Only those genuinely broken materials are repaired, by
    ///    assigning the Standard shader and re-applying the original
    ///    albedo, bump, occlusion, emission and colour properties so the
    ///    authored look survives intact. Healthy materials are never
    ///    modified.
    /// </summary>
    public static class MobileLightingFix
    {
        /// <summary>Legacy full-screen effect type names that are NOT part
        /// of the authored Game scene look. ColorCorrectionCurves (the dark
        /// horror grade), Antialiasing (FXAA2) and VignetteAndChromatic
        /// Aberration are deliberately NOT listed: they are authored ON and
        /// must keep running exactly like on PC. The list only guards the
        /// fragile Standard Assets effects that the scenes do not use.
        /// Compared against MonoBehaviour.GetType().Name at runtime, so
        /// missing types are simply never matched and nothing breaks.
        /// </summary>
        private static readonly string[] LegacyEffectNames =
        {
            "ColorCorrectionCurvesSimple",
            "ColorCorrectionLookup",
            "ColorCorrectionSelective",
            "GlitchEffect",
            "Bloom",
            "BloomAndFlares",
            "BloomOptimized",
            "NoiseAndGrain",
            "NoiseAndScratches",
            "ScreenOverlay",
            "GlobalFog",
            "SunShafts",
            "DepthOfField",
            "MotionBlur",
            "CameraMotionBlur",
            "EdgeDetection",
            "Fisheye",
            "Twirl",
            "Vortex",
            "SepiaTone",
            "Grayscale",
            "TiltShift",
            "ContrastEnhance",
            "CreaseShading",
            "Tonemapping",
            "ScreenSpaceAmbientObscurance",
            "ScreenSpaceAmbientOcclusion",
            "Vignetting"
        };

        /// <summary>Material texture properties copied to the Standard
        /// shader when repairing a broken material.</summary>
        private static readonly string[] TextureProps =
        {
            "_MainTex", "_BumpMap", "_OcclusionMap", "_EmissionMap"
        };

        private static readonly string[] ColorProps =
        {
            "_Color", "_EmissionColor"
        };

        private static readonly HashSet<string> EffectNameSet =
            new HashSet<string>(LegacyEffectNames);

        /// <summary>Runs once per scene load from the bootstrap pass.</summary>
        public static void ApplyToScene()
        {
            try
            {
                DisableLegacyCameraEffects();
            }
            catch (Exception e)
            {
                Debug.LogWarning("MobileLightingFix: effect pass failed: " + e.Message);
            }

            try
            {
                RepairBrokenMaterials();
            }
            catch (Exception e)
            {
                Debug.LogWarning("MobileLightingFix: material pass failed: " + e.Message);
            }
        }

        /// <summary>
        /// Turns off only the fragile legacy full-screen image effects that
        /// the authored scenes do not use. The authored horror stack
        /// (ColorCorrectionCurves dark grade, vignette, FXAA2 antialiasing)
        /// is deliberately not on the list, so the PC look survives intact;
        /// disabled behaviours (like the GlitchEffect before an anomaly
        /// fires) are skipped and keep working as authored.
        /// </summary>
        private static void DisableLegacyCameraEffects()
        {
            int disabled = 0;
            Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (Camera cam in cameras)
            {
                if (cam == null)
                    continue;

                Behaviour[] behaviours = cam.GetComponents<Behaviour>();
                foreach (Behaviour behaviour in behaviours)
                {
                    if (behaviour == null || !behaviour.enabled)
                        continue;

                    string typeName = behaviour.GetType().Name;
                    if (EffectNameSet.Contains(typeName))
                    {
                        behaviour.enabled = false;
                        disabled++;
                        Debug.Log("MobileLightingFix: disabled legacy effect '" +
                                  typeName + "' on camera '" + cam.name + "'");
                    }
                }
            }

            if (disabled > 0)
                Debug.Log("MobileLightingFix: " + disabled +
                          " legacy camera effect(s) disabled this scene");

            MobileBootstrap.EffectsDisabled += disabled;
        }

        /// <summary>
        /// Replaces only materials whose shader genuinely failed on the
        /// device (null or Hidden/InternalErrorShader). All original texture
        /// references and colour tints are copied into the Standard shader,
        /// so textures and bump maps survive.
        /// </summary>
        private static void RepairBrokenMaterials()
        {
            Shader standard = Shader.Find("Standard");
            if (standard == null)
            {
                Debug.LogWarning("MobileLightingFix: Standard shader not " +
                                 "available for material repair");
                return;
            }

            int repaired = 0;
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            foreach (Renderer renderer in renderers)
            {
                if (renderer == null)
                    continue;

                Material[] materials = renderer.sharedMaterials;
                bool changed = false;

                for (int i = 0; i < materials.Length; i++)
                {
                    Material mat = materials[i];
                    if (mat == null)
                        continue;

                    Shader shader = mat.shader;
                    if (shader != null && shader.name != "Hidden/InternalErrorShader")
                        continue;

                    RepairMaterial(mat, standard);
                    changed = true;
                    repaired++;
                }

                if (changed)
                    renderer.sharedMaterials = materials;
            }

            if (repaired > 0)
                Debug.Log("MobileLightingFix: repaired " + repaired +
                          " broken material(s) with the Standard shader");

            MobileBootstrap.ShadersRepaired += repaired;
        }

        private static void RepairMaterial(Material mat, Shader standard)
        {
            string oldShaderName = mat.shader != null ? mat.shader.name : "null";
            mat.shader = standard;

            // Preserve the authored look: copy every texture / colour slot
            // that the old material carried and Standard also exposes.
            foreach (string prop in TextureProps)
            {
                if (mat.HasProperty(prop))
                {
                    Texture tex = mat.GetTexture(prop);
                    if (tex != null)
                        mat.SetTexture(prop, tex);
                }
            }

            foreach (string prop in ColorProps)
            {
                if (mat.HasProperty(prop))
                    mat.SetColor(prop, mat.GetColor(prop));
            }

            if (mat.HasProperty("_Glossiness"))
                mat.SetFloat("_Glossiness", 0.25f);

            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", 0f);

            Debug.Log("MobileLightingFix: material '" + mat.name +
                      "' shader '" + oldShaderName + "' was unsupported on " +
                      "this device - swapped to Standard (textures kept)");
        }
    }

    /// <summary>
    /// Keeps a RectTransform inside Screen.safeArea (notch / punch-hole /
    /// gesture bars) expressed in the parent canvas' units. Attach to any
    /// stretched container; it re-applies automatically when the safe area
    /// or the canvas scale changes (rotation, foldables).
    /// </summary>
    public class MobileSafeAreaFitter : MonoBehaviour
    {
        private RectTransform _rect;
        private Canvas _canvas;
        private Rect _lastSafeArea;
        private float _lastScale = -1f;

        private void OnEnable()
        {
            Apply();
        }

        private void Update()
        {
            Rect safe = Screen.safeArea;
            float scale = ResolveScale();

            if (safe != _lastSafeArea || !Mathf.Approximately(scale, _lastScale))
                Apply();
        }

        public void Apply()
        {
            if (_rect == null)
                _rect = transform as RectTransform;
            if (_rect == null)
                return;

            float scale = ResolveScale();
            Rect safe = Screen.safeArea;
            float screenW = Screen.width;
            float screenH = Screen.height;

            if (screenW <= 0f || screenH <= 0f || scale <= 0f)
                return;

            float left = safe.x / scale;
            float bottom = safe.y / scale;
            float right = (screenW - safe.x - safe.width) / scale;
            float top = (screenH - safe.y - safe.height) / scale;

            _rect.anchorMin = Vector2.zero;
            _rect.anchorMax = Vector2.one;
            _rect.pivot = new Vector2(0.5f, 0.5f);
            _rect.offsetMin = new Vector2(left, bottom);
            _rect.offsetMax = new Vector2(-right, -top);

            _lastSafeArea = safe;
            _lastScale = scale;
        }

        private float ResolveScale()
        {
            if (_canvas == null)
                _canvas = GetComponentInParent<Canvas>();

            float scale = _canvas != null ? _canvas.scaleFactor : 1f;
            return scale > 0f ? scale : 1f;
        }
    }

    /// <summary>
    /// Keeps every camera DRS-enabled so the render-scale setting can take
    /// effect, including cameras spawned after a scene has loaded.
    /// </summary>
    public class MobileRenderResolution : MonoBehaviour
    {
        private float _nextScan;

        private void Update()
        {
            if (!Application.isMobilePlatform)
                return;

            if (Time.unscaledTime < _nextScan)
                return;
            _nextScan = Time.unscaledTime + 2f;

            MobileRenderResolution.EnableOnAllCameras();
        }

        public static int EnableOnAllCameras()
        {
            int count = 0;
            Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (Camera cam in cameras)
            {
                if (cam == null)
                    continue;

                if (!cam.allowDynamicResolution)
                    cam.allowDynamicResolution = true;

                count++;
            }

            MobileBootstrap.CamerasPatched = count;
            return count;
        }
    }

    /// <summary>
    /// PC-only system overrides that must hold on mobile: an EventSystem for
    /// touch UI, no visible cursor and no screen sleep during play.
    /// </summary>
    public class MobilePlatformGuard : MonoBehaviour
    {
        /// <summary>Makes sure some EventSystem exists; returns whether one
        /// was found or created (false should never happen).</summary>
        public static bool EnsureEventSystem()
        {
            EventSystem existing = UnityEngine.Object.FindFirstObjectByType<EventSystem>(
                FindObjectsInactive.Exclude);
            if (existing != null)
                return true;

            GameObject go = new GameObject("EventSystem (MobileGuard)");
            go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
            return true;
        }
    }

    /// <summary>
    /// Small, unobtrusive status readout in the top-right corner. Shows a
    /// compact READY summary for a few seconds after launch and after every
    /// scene load, plus any runtime exceptions so a phone tester can verify
    /// the mobile stack without adb logs. Pure OnGUI - no canvas assets,
    /// no fonts and no scene dependencies.
    /// </summary>
    public class MobileDebugOverlay : MonoBehaviour
    {
        private const float ShowSeconds = 14f;
        private const int MaxErrors = 3;

        private static float _visibleUntil;
        private static readonly List<string> Errors = new List<string>();
        private static string _lastErrorKey = "";

        private static int _frames;
        private static float _fpsWindow;
        private static float _fps;
        private float _nextStatusRefresh;
        private float _nextPresencePoll;

        private static List<string> _lines = new List<string>();

        public static void Announce()
        {
            _visibleUntil = Time.unscaledTime + ShowSeconds;
        }

        public static void ReportException(string message)
        {
            MobileBootstrap.ErrorCount++;

            if (message == _lastErrorKey)
            {
                _visibleUntil = Time.unscaledTime + ShowSeconds;
                return;
            }

            _lastErrorKey = message;
            if (message.Length > 150)
                message = message.Substring(0, 150);

            Errors.Add(message);
            while (Errors.Count > MaxErrors)
                Errors.RemoveAt(0);

            _visibleUntil = Time.unscaledTime + ShowSeconds;
        }

        private void Awake()
        {
            Application.logMessageReceived += OnLogMessage;
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLogMessage;
        }

        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception ||
                type == LogType.Assert)
            {
                ReportException(condition);
            }
        }

        private void Update()
        {
            _frames++;
            _fpsWindow += Time.unscaledDeltaTime;

            if (_fpsWindow < 0.5f)
                return;

            _fps = _frames / _fpsWindow;
            _frames = 0;
            _fpsWindow = 0f;

            if (Time.unscaledTime >= _visibleUntil)
                return;

            if (Time.unscaledTime >= _nextPresencePoll)
            {
                _nextPresencePoll = Time.unscaledTime + 1f;
                PollPresence();
            }

            if (Time.unscaledTime >= _nextStatusRefresh)
            {
                _nextStatusRefresh = Time.unscaledTime + 0.5f;
                RebuildStatusText();
            }
        }

        private static void PollPresence()
        {
            MobileBootstrap.SceneUiFixFound =
                UnityEngine.Object.FindFirstObjectByType<MobileSceneUiFix>(
                    FindObjectsInactive.Include) != null;
            MobileBootstrap.PauseRouterFound =
                GameObject.Find("MobilePauseBootstrap") != null;
        }

        private static void RebuildStatusText()
        {
            _lines.Clear();

            _lines.Add("PENROSE MOBILE: READY");
            _lines.Add("SCENE " + MobileBootstrap.LastSceneName +
                       "  |  SURFACE " + MobileBootstrap.SurfaceResolution);
            _lines.Add("RENDER SCALE " +
                       Mathf.RoundToInt(MobileSettings.RenderScale * 100f) + "%" +
                       "  |  QUALITY " + CurrentQualityName());
            _lines.Add("FPS " + Mathf.RoundToInt(_fps) + " / TARGET " +
                       MobileSettings.TargetFps +
                       "  |  TIER " + MobileDeviceTier.TierName(MobileSettings.DetectedTier));
            _lines.Add("DRS " + (MobileBootstrap.DynamicResolutionSupported ? "OK" : "N/A") +
                       "  |  CAMS " + MobileBootstrap.CamerasPatched +
                       "  |  EVENTSYS " + (MobileBootstrap.EventSystemFound ? "OK" : "MISSING"));
            _lines.Add("FXOFF " + MobileBootstrap.EffectsDisabled +
                       "  |  SHFIX " + MobileBootstrap.ShadersRepaired +
                       "  |  BTN " + (MobileBootstrap.ActionButtonsActive ? "OK" : "-"));
            _lines.Add("PAUSE " + (MobileBootstrap.PauseRouterFound ? "OK" : "-") +
                       "  |  UIFIX " + (MobileBootstrap.SceneUiFixFound ? "OK" : "-") +
                       "  |  STICK " + (MobileBootstrap.JoystickFound ? "OK" : "-") +
                       "  |  LOOK " + (MobileBootstrap.LookAreaFound ? "OK" : "-") +
                       "  |  MENU " + (MobileBootstrap.HomeMenuFound ? "OK" : "-"));

            for (int i = 0; i < Errors.Count; i++)
                _lines.Add("ERR: " + Errors[i]);
        }

        private static string CurrentQualityName()
        {
            string[] names = QualitySettings.names;
            int level = QualitySettings.GetQualityLevel();
            if (level >= 0 && level < names.Length)
                return names[level].ToUpperInvariant();
            return level.ToString();
        }

        private void OnGUI()
        {
            if (Time.unscaledTime >= _visibleUntil || _lines.Count == 0)
                return;

            int fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 46f), 16, 30);
            EnsureStyles(fontSize);

            float lineHeight = fontSize * 1.5f;
            float width = Mathf.Min(Screen.width * 0.62f, fontSize * 34f);

            float x = Screen.width - width - 14f;
            // Start below the camcorder HUD row (the relayout keeps the REC
            // dot and the battery bar in the top corners), so the status
            // text never covers them while it is visible.
            float y = Mathf.Max(8f, Screen.height * 0.16f);

            for (int i = 0; i < _lines.Count; i++)
            {
                Rect shadowRect = new Rect(x + 1f, y + 1f, width, lineHeight);
                Rect mainRect = new Rect(x, y, width, lineHeight);

                GUIStyle style;
                if (i == 0)
                    style = _titleStyle;
                else if (i > _lines.Count - 1 - Errors.Count)
                    style = _errorStyle;
                else
                    style = _mainStyle;

                GUI.Label(shadowRect, _lines[i], _shadowStyle);
                GUI.Label(mainRect, _lines[i], style);

                y += lineHeight;
            }
        }

        // Styles are cached between OnGUI calls - creating GUIStyles every
        // event would churn GC on mobile.
        private static GUIStyle _mainStyle, _shadowStyle, _titleStyle, _errorStyle;
        private static int _cachedFontSize = -1;

        private static void EnsureStyles(int fontSize)
        {
            if (_mainStyle != null && _cachedFontSize == fontSize)
                return;

            _cachedFontSize = fontSize;

            _mainStyle = new GUIStyle(GUI.skin.label);
            _mainStyle.fontSize = fontSize;
            _mainStyle.fontStyle = FontStyle.Bold;
            _mainStyle.alignment = TextAnchor.UpperLeft;

            _shadowStyle = new GUIStyle(_mainStyle);
            _shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.9f);

            _titleStyle = new GUIStyle(_mainStyle);
            _titleStyle.normal.textColor = new Color(0.45f, 0.95f, 0.5f, 1f);

            _errorStyle = new GUIStyle(_mainStyle);
            _errorStyle.normal.textColor = new Color(1f, 0.45f, 0.4f, 1f);
        }
    }

    /// <summary>
    /// Guarantees the player's flashlight keeps the AUTHORED light cookie
    /// (FlashlightCookie.tif - the soft ring falloff the PC original shines
    /// through the torch). The cookie is already authored on the scene's
    /// "Spotlight" light and on the Player prefab; this pass is a safety
    /// net that re-checks it after scene loads on mobile: if the spotlight
    /// ever lost its cookie (texture pipeline edge cases), it is restored
    /// from the imported texture that now ships in Resources. No-op on PC
    /// and whenever the cookie is intact.
    /// </summary>
    public class MobileFlashlightCookie : MonoBehaviour
    {
        private const string CookieResource = "FlashlightCookie";

        private float _nextCheck;

        private void Update()
        {
            if (!Application.isMobilePlatform)
                return;

            if (Time.unscaledTime < _nextCheck)
                return;
            _nextCheck = Time.unscaledTime + 2f;

            EnsureInScene();
        }

        /// <summary>Re-arms the player's spotlight cookie when missing.
        /// Runs every scene pass; cheap once the cookie is in place.</summary>
        public static void EnsureInScene()
        {
            try
            {
                PlayerBehaviour player = UnityEngine.Object.FindFirstObjectByType<
                    PlayerBehaviour>(FindObjectsInactive.Exclude);
                if (player == null || player.Flashlight == null)
                    return;

                Transform spot = player.Flashlight.transform.Find("Spotlight");
                if (spot == null)
                    return;

                Light spotlight = spot.GetComponent<Light>();
                if (spotlight == null || spotlight.cookie != null)
                    return;

                Texture2D cookie = Resources.Load<Texture2D>(CookieResource);
                if (cookie == null)
                {
                    Debug.LogWarning("MobileFlashlightCookie: cookie texture '" +
                                     CookieResource + "' not found");
                    return;
                }

                spotlight.cookie = cookie;
                Debug.Log("MobileFlashlightCookie: restored the authored " +
                          "flashlight cookie on the player spotlight");
            }
            catch (Exception e)
            {
                Debug.LogWarning("MobileFlashlightCookie: " + e.Message);
            }
        }
    }

    /// <summary>
    /// Mobile-only safety net against the "endless fall" playtest bug.
    /// The first-person controller integrates gravity in Update(), so a
    /// single dropped frame can push the CharacterController through a
    /// thin floor collider; without a kill plane the fall then continues
    /// forever and the run has to be restarted by hand. This component
    /// records the last position where the player stood on solid ground
    /// and, after a sustained (2.5 s) free fall that has dropped more
    /// than six metres below that position, teleports them back onto it
    /// through FirstPersonController.TeleportTo (which zeroes every
    /// velocity and re-initialises the camera). Real movement can never
    /// trigger the rescue: a jump lasts ~0.6 s and walking down the
    /// stairs keeps the controller grounded, so only a true void fall
    /// qualifies.
    /// </summary>
    public class PlayerFallGuard : MonoBehaviour
    {
        private const float MaxAirSeconds = 2.5f;
        private const float MaxFallDepth = 6f;
        private const float RescanInterval = 1.5f;

        private FirstPersonController _player;
        private CharacterController _controller;
        private Vector3 _lastGroundedPosition;
        private bool _hasGroundedPosition;
        private float _airTime;
        private float _nextRescan;

        private void Update()
        {
            if (!Application.isMobilePlatform)
                return;

            if (_player == null)
            {
                // Scene changed or player not spawned yet - rescan at a low
                // frequency instead of every frame.
                if (Time.unscaledTime < _nextRescan)
                    return;
                _nextRescan = Time.unscaledTime + RescanInterval;

                _player = UnityEngine.Object.FindFirstObjectByType<FirstPersonController>();
                _controller = _player != null
                    ? _player.GetComponent<CharacterController>()
                    : null;
                _hasGroundedPosition = false;
                _airTime = 0f;

                if (_player == null)
                    return;
            }

            if (_controller == null)
            {
                _controller = _player.GetComponent<CharacterController>();
                if (_controller == null)
                    return;
            }

            if (_controller.isGrounded)
            {
                _lastGroundedPosition = _player.transform.position;
                _hasGroundedPosition = true;
                _airTime = 0f;
                return;
            }

            _airTime += Time.unscaledDeltaTime;

            if (!_hasGroundedPosition || _airTime < MaxAirSeconds)
                return;

            Vector3 position = _player.transform.position;
            if (position.y > _lastGroundedPosition.y - MaxFallDepth)
                return;

            // Sustained free fall far below the last solid ground = the
            // void behind a floor. Put the player back where they stood.
            _airTime = 0f;
            _hasGroundedPosition = false;
            _player.TeleportTo(_lastGroundedPosition);
            MobileDebugOverlay.ReportException("FallGuard: rescued the player from the void");
        }
    }
}

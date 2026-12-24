using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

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
            float y = 8f;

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
}

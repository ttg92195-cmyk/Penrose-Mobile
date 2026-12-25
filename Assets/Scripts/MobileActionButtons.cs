using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PenroseMobile
{
    /// <summary>
    /// Gameplay-only touch buttons for PENROSE mobile:
    /// - ABSORB (large primary, bottom-right): while a finger holds it down
    ///   the exact anomaly absorption mechanic runs, exactly like holding
    ///   'E' on PC, because AnomalyDetector already folds a mobile hold
    ///   flag into its Input.GetKey(interactKey) check. Releasing stops it.
    /// - TORCH (medium secondary, above ABSORB): tapping toggles the
    ///   flashlight exactly like pressing 'F', via the existing
    ///   PlayerBehaviour.ToggleFlashlightMobile() entry point.
    ///
    /// The buttons live on their own ScreenSpaceOverlay canvas above the
    /// HUD but below the pause menu, so:
    /// - pressing them never reaches MobileLookArea underneath (Unity
    ///   routes each pointer to the topmost raycast target, and the look
    ///   area only tracks its own pointer id), and
    /// - they can be hidden in one place when the pause menu opens.
    ///
    /// Visibility rules: only in gameplay ("Game...") scenes - any scene
    /// whose name contains "menu" is always excluded, so the buttons can
    /// never appear on the main menu even if scenes are renamed. They are
    /// further hidden while Time.timeScale == 0 (pause menu or its Settings
    /// overlay open), while MobilePauseMenu explicitly suppresses them, and
    /// during the ending sequences (game over / won).
    /// </summary>
    public class MobileActionButtons : MonoBehaviour
    {
        private const string RootName = "PenroseMobileActionButtons";

        private static MobileActionButtons _instance;
        private static bool _suppressedByPauseMenu;

        private Canvas _canvas;
        private GameObject _safeRoot;
        private RectTransform _absorbRect;
        private RectTransform _torchRect;
        private Image _absorbCore;
        private Image _absorbRing;
        private Image _torchCore;
        private Text _absorbLabel;
        private Text _torchLabel;

        private bool _absorbHeld;
        private float _glow;
        private bool _torchLit;
        private bool _visible;
        private bool _uiBuilt;

        private AnomalyDetector _detector;
        private PlayerBehaviour _player;
        private AnomalyManager _anomaly;
        private float _nextResolve;
        private float _nextTorchPoll;

        // Cached per scene so the per-frame visibility check does not churn
        // GC with string allocations.
        private bool _cachedIsGameplayScene;

        // Palette (matches the pause / settings styling).
        private static readonly Color CoreColor = new Color(0.08f, 0.08f, 0.10f, 0.85f);
        private static readonly Color RingIdleColor = new Color(0.95f, 0.62f, 0.18f, 0.28f);
        private static readonly Color RingHeldColor = new Color(0.98f, 0.72f, 0.28f, 0.85f);
        private static readonly Color TorchOnColor = new Color(0.98f, 0.72f, 0.30f, 0.95f);
        private static readonly Color TorchOffColor = new Color(0.30f, 0.30f, 0.34f, 0.95f);
        private static readonly Color LabelColor = new Color(0.95f, 0.93f, 0.88f, 1f);

        private static Sprite _circleSprite;
        private static Font _uiFont;

        /// <summary>Called by MobilePauseMenu when the pause overlay (or its
        /// settings page) opens/closes so the buttons hide instantly.</summary>
        public static void SetSuppressed(bool suppressed)
        {
            _suppressedByPauseMenu = suppressed;
            if (_instance != null)
                _instance.RefreshVisibility();
        }

        private void OnEnable()
        {
            _instance = this;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            _instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            StopAbsorb();
        }

        private void Start()
        {
            EnsureUiBuilt();
            CacheSceneState();
            RefreshVisibility();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // Fresh scene: drop stale references, rebuild on demand.
            _detector = null;
            _player = null;
            _anomaly = null;
            _torchLit = false;
            _nextResolve = 0f;

            EnsureUiBuilt();
            CacheSceneState();
            RefreshVisibility();
        }

        /// <summary>Caches whether the active scene is a gameplay scene so
        /// the per-frame visibility logic stays allocation-free.</summary>
        private void CacheSceneState()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            if (string.IsNullOrEmpty(sceneName))
            {
                _cachedIsGameplayScene = false;
                return;
            }

            string lower = sceneName.ToLowerInvariant();

            // Whitelist: only scenes whose name starts with "Game" are
            // gameplay. Anything menu-like (the main menu) is always
            // excluded, so the buttons can never appear outside active
            // play even if scenes are renamed later.
            bool isMenuScene = lower.Contains("menu");
            _cachedIsGameplayScene = !isMenuScene && lower.StartsWith("game");
        }

        // --------------------------------------------------
        // UI CONSTRUCTION
        // --------------------------------------------------

        private void EnsureUiBuilt()
        {
            if (_uiBuilt)
                return;

            try
            {
                GameObject canvasGo = new GameObject(
                    RootName, typeof(Canvas), typeof(CanvasScaler),
                    typeof(GraphicRaycaster));

                UnityEngine.Object.DontDestroyOnLoad(canvasGo);
                canvasGo.layer = LayerMask.NameToLayer("UI");

                _canvas = canvasGo.GetComponent<Canvas>();
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _canvas.sortingOrder = 90; // above HUD (0), below pause menu (100)

                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;

                _safeRoot = new GameObject(
                    "SafeRoot",
                    typeof(RectTransform),
                    typeof(MobileSafeAreaFitter));
                _safeRoot.transform.SetParent(_canvas.transform, false);
                // Start hidden: the root only turns on inside gameplay
                // scenes. (The old code left it visible on the menu, because
                // the first RefreshVisibility call saw "hidden already" and
                // never issued the SetActive(false).)
                _safeRoot.SetActive(false);
                RectTransform safeRect = (RectTransform)_safeRoot.transform;
                safeRect.anchorMin = Vector2.zero;
                safeRect.anchorMax = Vector2.one;
                safeRect.offsetMin = Vector2.zero;
                safeRect.offsetMax = Vector2.zero;

                Sprite circle = CircleSprite;

                // --- ABSORB (primary, bottom-right) ---
                // Centre = margin (32) + radius (118) from the safe-area
                // corner, so the 236-unit circle sits fully on screen.
                _absorbRect = CreateButton(
                    safeRect, "AbsorbButton", "ABSORB", circle,
                    new Vector2(1f, 0f), new Vector2(-150f, 150f), 236f,
                    out _absorbCore, out _absorbRing, out _absorbLabel);

                HoldButton absorbHandler = _absorbRect.gameObject.AddComponent<HoldButton>();
                absorbHandler.onDown = StartAbsorb;
                absorbHandler.onUp = StopAbsorb;

                // --- TORCH (secondary, directly above ABSORB with a 24
                // unit gap; 88 radius -> centre at y = 150 + 118 + 24 + 88) ---
                _torchRect = CreateButton(
                    safeRect, "TorchButton", "TORCH", circle,
                    new Vector2(1f, 0f), new Vector2(-150f, 380f), 176f,
                    out _torchCore, out _, out _torchLabel);

                TapButton torchHandler = _torchRect.gameObject.AddComponent<TapButton>();
                torchHandler.onClick = ToggleTorch;

                _uiBuilt = true;
            }
            catch (System.Exception e)
            {
                MobileDebugOverlay.ReportException("actionButtons: " + e.Message);
            }
        }

        private RectTransform CreateButton(
            RectTransform parent,
            string name,
            string label,
            Sprite circle,
            Vector2 anchor,
            Vector2 position,
            float size,
            out Image core,
            out Image ring,
            out Text labelOut)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.layer = LayerMask.NameToLayer("UI");

            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(size, size);

            // Glow ring (slightly larger, behind the core, animated).
            GameObject ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(go.transform, false);
            ringGo.layer = LayerMask.NameToLayer("UI");
            RectTransform ringRect = (RectTransform)ringGo.transform;
            ringRect.anchorMin = Vector2.zero;
            ringRect.anchorMax = Vector2.one;
            ringRect.pivot = new Vector2(0.5f, 0.5f);
            ringRect.offsetMin = new Vector2(-13f, -13f);
            ringRect.offsetMax = new Vector2(13f, 13f);

            ring = ringGo.GetComponent<Image>();
            ring.sprite = circle;
            ring.type = Image.Type.Simple;
            ring.color = RingIdleColor;
            ring.raycastTarget = false;

            // Core circle - the actual touch target.
            core = go.GetComponent<Image>();
            core.sprite = circle;
            core.type = Image.Type.Simple;
            core.color = CoreColor;
            core.raycastTarget = true;

            // Label.
            GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelGo.transform.SetParent(go.transform, false);
            labelGo.layer = LayerMask.NameToLayer("UI");
            RectTransform labelRect = (RectTransform)labelGo.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(6f, 6f);
            labelRect.offsetMax = new Vector2(-6f, -6f);

            Text text = labelGo.GetComponent<Text>();
            text.font = UiFont;
            text.text = label;
            text.fontSize = Mathf.Clamp(Mathf.RoundToInt(size * 0.17f), 22, 44);
            text.fontStyle = FontStyle.Bold;
            text.color = LabelColor;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;

            labelOut = text;
            return rect;
        }

        // --------------------------------------------------
        // INPUT HANDLERS
        // --------------------------------------------------

        private void StartAbsorb()
        {
            ResolveReferences();
            _absorbHeld = true;

            if (_detector != null)
                _detector.StartMobileAbsorption();
        }

        private void StopAbsorb()
        {
            _absorbHeld = false;

            if (_detector != null)
                _detector.StopMobileAbsorption();
        }

        private void ToggleTorch()
        {
            ResolveReferences();

            if (_player != null)
                _player.ToggleFlashlightMobile();
        }

        /// <summary>
        /// Hold button: fires while the finger stays down (absorb). Only the
        /// pointer that pressed down can end the hold, so a second finger
        /// resting on the button cannot extend or cancel it - exactly the
        /// semantics of a physically held key. Unity routes OnPointerUp to
        /// the object that received OnPointerDown, so a finger sliding
        /// slightly off still releases cleanly; OnPointerExit releases early
        /// as an extra safety net (mouse path only).
        /// </summary>
        private class HoldButton : MonoBehaviour,
            IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
        {
            public System.Action onDown;
            public System.Action onUp;

            private int _heldPointerId = int.MinValue;

            public void OnPointerDown(PointerEventData eventData)
            {
                if (_heldPointerId != int.MinValue)
                    return;

                _heldPointerId = eventData.pointerId;

                if (onDown != null)
                    onDown();
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (_heldPointerId == int.MinValue ||
                    eventData.pointerId != _heldPointerId)
                    return;

                _heldPointerId = int.MinValue;

                if (onUp != null)
                    onUp();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (_heldPointerId == int.MinValue ||
                    eventData.pointerId != _heldPointerId)
                    return;

                _heldPointerId = int.MinValue;

                if (onUp != null)
                    onUp();
            }

            private void OnDisable()
            {
                if (_heldPointerId == int.MinValue)
                    return;

                _heldPointerId = int.MinValue;

                if (onUp != null)
                    onUp();
            }
        }

        /// <summary>Simple tap button (torch toggle).</summary>
        private class TapButton : MonoBehaviour, IPointerClickHandler
        {
            public System.Action onClick;

            public void OnPointerClick(PointerEventData eventData)
            {
                if (onClick != null)
                    onClick();
            }
        }

        // --------------------------------------------------
        // VISIBILITY + VISUAL STATE
        // --------------------------------------------------

        private void Update()
        {
            ResolveReferences();
            RefreshVisibility();
            UpdateGlow();
            UpdateTorchVisual();
        }

        private bool ShouldBeVisible()
        {
            if (!_uiBuilt || _safeRoot == null)
                return false;

            if (!_cachedIsGameplayScene)
                return false;

            if (_suppressedByPauseMenu)
                return false;

            // The pause menu and its settings overlay both run at
            // timeScale 0, so this covers them even without the explicit
            // SetSuppressed call.
            if (Time.timeScale <= 0.001f)
                return false;

            if (_anomaly != null && (_anomaly.GameOver || _anomaly.HasWon))
                return false;

            return true;
        }

        private void RefreshVisibility()
        {
            bool visible = ShouldBeVisible();
            MobileBootstrap.ActionButtonsActive = visible;
            _visible = visible;

            if (_safeRoot == null)
                return;

            // Drive the active state from the computed visibility every
            // time, not only on transitions: returning to the menu from a
            // gameplay scene must hide the buttons even though the cached
            // state already said "hidden".
            if (_safeRoot.activeSelf == visible)
                return;

            if (!visible)
            {
                // Never leave the absorb hold stuck while hidden.
                StopAbsorb();
                _glow = 0f;
            }

            _safeRoot.SetActive(visible);
        }

        private void UpdateGlow()
        {
            if (_absorbRing == null || _absorbCore == null)
                return;

            float target = _absorbHeld ? 1f : 0f;
            _glow = Mathf.MoveTowards(_glow, target, Time.unscaledDeltaTime * 6f);

            _absorbRing.color = Color.Lerp(RingIdleColor, RingHeldColor, _glow);
            _absorbRing.transform.localScale = Vector3.one * (1f + 0.10f * _glow);
            _absorbCore.transform.localScale = Vector3.one * (1f + 0.06f * _glow);
            _absorbCore.color = Color.Lerp(CoreColor, new Color(0.16f, 0.12f, 0.08f, 0.92f), _glow);
        }

        private void UpdateTorchVisual()
        {
            if (_torchCore == null || _torchLabel == null)
                return;

            // Throttle the spotlight lookup; a quarter second delay on the
            // colour swap is imperceptible and avoids a Transform.Find per
            // frame.
            if (Time.unscaledTime < _nextTorchPoll)
                return;
            _nextTorchPoll = Time.unscaledTime + 0.25f;

            bool lit = false;
            if (_player != null && _player.Flashlight != null)
            {
                Transform spotlight = _player.Flashlight.transform.Find("Spotlight");
                if (spotlight != null)
                    lit = spotlight.gameObject.activeSelf;
            }

            if (lit == _torchLit)
                return;

            _torchLit = lit;
            _torchCore.color = lit ? TorchOnColor : CoreColor;
            _torchLabel.color = lit ? new Color(0.08f, 0.07f, 0.05f, 1f) : LabelColor;
        }

        private void ResolveReferences()
        {
            if (Time.unscaledTime < _nextResolve)
                return;
            _nextResolve = Time.unscaledTime + 1f;

            if (_detector == null)
                _detector = UnityEngine.Object.FindFirstObjectByType<AnomalyDetector>(
                    FindObjectsInactive.Include);
            if (_player == null)
                _player = UnityEngine.Object.FindFirstObjectByType<PlayerBehaviour>(
                    FindObjectsInactive.Include);
            if (_anomaly == null)
                _anomaly = UnityEngine.Object.FindFirstObjectByType<AnomalyManager>(
                    FindObjectsInactive.Include);
        }

        // --------------------------------------------------
        // RUNTIME ASSETS
        // --------------------------------------------------

        private static Sprite CircleSprite
        {
            get
            {
                if (_circleSprite != null)
                    return _circleSprite;

                const int size = 160;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                float half = size * 0.5f;
                Color32[] pixels = new Color32[size * size];

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = x + 0.5f - half;
                        float dy = y + 0.5f - half;
                        float distance = Mathf.Sqrt(dx * dx + dy * dy);
                        float alpha = Mathf.Clamp01(half - 1.5f - distance);
                        pixels[y * size + x] =
                            new Color32(255, 255, 255, (byte)(alpha * 255f));
                    }
                }

                tex.SetPixels32(pixels);
                tex.filterMode = FilterMode.Bilinear;
                tex.Apply(false, true);

                _circleSprite = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, size, size),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect);
                return _circleSprite;
            }
        }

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
    }
}

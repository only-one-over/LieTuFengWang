using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RiverMarch.Mobile
{
    /// <summary>
    /// Enforces landscape orientation, awake screen, and reliable Input System UI touch handling
    /// across all scenes on Android / iOS / emulators.
    /// </summary>
    public static class MobileBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;

            if (Application.isMobilePlatform)
            {
                Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
                Screen.fullScreen = true;
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
            }

            if (!EnhancedTouchSupport.enabled)
            {
                EnhancedTouchSupport.Enable();
            }

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isMobilePlatform) return;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp &&
                Mathf.Approximately(urp.renderScale, 1.0f))
            {
                urp.renderScale = 0.99f;
            }

            var cam = Camera.main;
            if (cam != null)
            {
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var urpCam))
                {
                    if (urpCam.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                    {
                        urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                        urpCam.antialiasingQuality = AntialiasingQuality.High;
                    }
                }
            }

            var volumes = Object.FindObjectsByType<Volume>();
            for (int i = 0; i < volumes.Length; i++)
            {
                if (volumes[i] != null && volumes[i].isGlobal && volumes[i].profile != null)
                {
                    if (volumes[i].profile.TryGet<ScreenSpaceReflectionVolumeSettings>(out var ssr))
                    {
                        ssr.mode.Override(ScreenSpaceReflectionVolumeSettings.ReflectionMode.Disabled);
                    }
                }
            }
        }

        /// <summary>
        /// Guarantees a single EventSystem configured with InputSystemUIInputModule and valid default actions.
        /// Removes any legacy StandaloneInputModule when running on New Input System only.
        /// </summary>
        public static EventSystem EnsureInputSystemEventSystem()
        {
            var es = Object.FindAnyObjectByType<EventSystem>();
            GameObject go;
            if (es == null)
            {
                go = new GameObject("EventSystem");
                es = go.AddComponent<EventSystem>();
            }
            else
            {
                go = es.gameObject;
            }

            var legacy = go.GetComponent<StandaloneInputModule>();
            if (legacy != null)
            {
                Object.Destroy(legacy);
            }

            var uiModule = go.GetComponent<InputSystemUIInputModule>();
            if (uiModule == null)
            {
                uiModule = go.AddComponent<InputSystemUIInputModule>();
            }

            if (uiModule.actionsAsset == null)
            {
                uiModule.AssignDefaultActions();
            }

            uiModule.pointerBehavior = UIPointerBehavior.SingleMouseOrPenButMultiTouchAndTrack;
            uiModule.enabled = true;
            es.sendNavigationEvents = true;

            if (InputSystem.settings != null)
            {
                uiModule.enabled = true;
            }

            return es;
        }
    }

    /// <summary>
    /// Dynamically updates a RectTransform to match Screen.safeArea whenever orientation or resolution changes.
    /// Zero allocation in steady state.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private RectTransform _rt;
        private Rect _lastSafeArea;
        private int _lastWidth;
        private int _lastHeight;
        private ScreenOrientation _lastOrientation;

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();
            ApplyIfChanged(force: true);
        }

        private void OnEnable()
        {
            ApplyIfChanged(force: true);
        }

        private void Update()
        {
            ApplyIfChanged(force: false);
        }

        /// <summary>
        /// Computes sanitized normalized [0..1] safe-area anchors.
        /// Guards against stale/transposed OS safe-area rects during portrait-to-landscape transitions
        /// (e.g. HyperOS/MIUI reporting 1200x2670 safeArea after Screen flips to 2670x1200).
        /// </summary>
        public static void ComputeSafeAnchors(int screenWidth, int screenHeight, Rect safeArea, out Vector2 anchorMin, out Vector2 anchorMax)
        {
            if (screenWidth <= 0 || screenHeight <= 0 || safeArea.width <= 0f || safeArea.height <= 0f)
            {
                anchorMin = Vector2.zero;
                anchorMax = Vector2.one;
                return;
            }

            bool exceedsScreen = safeArea.x < -2f || safeArea.y < -2f ||
                                 (safeArea.x + safeArea.width) > screenWidth + 2f ||
                                 (safeArea.y + safeArea.height) > screenHeight + 2f;
            bool implausiblyNarrow = safeArea.width < screenWidth * 0.65f || safeArea.height < screenHeight * 0.65f;

            if (exceedsScreen || implausiblyNarrow)
            {
                anchorMin = Vector2.zero;
                anchorMax = Vector2.one;
                return;
            }

            anchorMin = new Vector2(Mathf.Clamp01(safeArea.x / screenWidth), Mathf.Clamp01(safeArea.y / screenHeight));
            anchorMax = new Vector2(Mathf.Clamp01((safeArea.x + safeArea.width) / screenWidth), Mathf.Clamp01((safeArea.y + safeArea.height) / screenHeight));
        }

        private void ApplyIfChanged(bool force)
        {
            if (_rt == null) return;
            int w = Screen.width;
            int h = Screen.height;
            Rect sa = Screen.safeArea;
            ScreenOrientation ori = Screen.orientation;

            if (!force && w == _lastWidth && h == _lastHeight && sa == _lastSafeArea && ori == _lastOrientation)
                return;

            bool resolutionOrOrientationChanged = w != _lastWidth || h != _lastHeight || ori != _lastOrientation;
            _lastWidth = w;
            _lastHeight = h;
            _lastSafeArea = sa;
            _lastOrientation = ori;

            ComputeSafeAnchors(w, h, sa, out Vector2 min, out Vector2 max);
            _rt.anchorMin = min;
            _rt.anchorMax = max;
            _rt.offsetMin = Vector2.zero;
            _rt.offsetMax = Vector2.zero;

            if (resolutionOrOrientationChanged)
            {
                var cam = Camera.main;
                if (cam != null && cam.rect != new Rect(0f, 0f, 1f, 1f))
                {
                    cam.rect = new Rect(0f, 0f, 1f, 1f);
                }
            }
        }
    }

    /// <summary>
    /// Dynamically adapts CanvasScaler.matchWidthOrHeight to the device aspect ratio:
    /// - Wide phones (aspect >= 16:9, e.g. 20:9 Xiaomi 14 / 21:9): match height (1.0) so vertical layout never overflows.
    /// - Narrower screens (tablets 4:3, foldables, or portrait): match width (0.0) so horizontal panels never clip.
    /// Zero allocation in steady state.
    /// </summary>
    [RequireComponent(typeof(CanvasScaler))]
    public sealed class AdaptiveCanvasScaler : MonoBehaviour
    {
        private CanvasScaler _scaler;
        private int _lastWidth;
        private int _lastHeight;

        public static float ComputeMatchWidthOrHeight(int screenWidth, int screenHeight, Vector2 referenceResolution)
        {
            if (screenWidth <= 0 || screenHeight <= 0 || referenceResolution.x <= 0f || referenceResolution.y <= 0f)
                return 0.5f;

            float refAspect = referenceResolution.x / referenceResolution.y;
            float screenAspect = (float)screenWidth / screenHeight;
            return screenAspect >= refAspect - 0.001f ? 1f : 0f;
        }

        private void Awake()
        {
            _scaler = GetComponent<CanvasScaler>();
            ApplyIfChanged(force: true);
        }

        private void OnEnable()
        {
            ApplyIfChanged(force: true);
        }

        private void Update()
        {
            ApplyIfChanged(force: false);
        }

        private void ApplyIfChanged(bool force)
        {
            if (_scaler == null) return;
            int w = Screen.width;
            int h = Screen.height;
            if (!force && w == _lastWidth && h == _lastHeight) return;

            _lastWidth = w;
            _lastHeight = h;
            _scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            _scaler.matchWidthOrHeight = ComputeMatchWidthOrHeight(w, h, _scaler.referenceResolution);
        }
    }
}

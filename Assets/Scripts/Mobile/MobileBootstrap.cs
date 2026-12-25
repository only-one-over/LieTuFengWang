using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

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

            var cam = Camera.main;
            if (cam != null && cam.TryGetComponent<UniversalAdditionalCameraData>(out var urpCam))
            {
                if (urpCam.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                {
                    urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    urpCam.antialiasingQuality = AntialiasingQuality.High;
                }
            }

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                if (Mathf.Approximately(urp.renderScale, 1.0f))
                {
                    urp.renderScale = 0.99f;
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

        private void ApplyIfChanged(bool force)
        {
            if (_rt == null) return;
            int w = Screen.width;
            int h = Screen.height;
            Rect sa = Screen.safeArea;
            ScreenOrientation ori = Screen.orientation;

            if (!force && w == _lastWidth && h == _lastHeight && sa == _lastSafeArea && ori == _lastOrientation)
                return;

            _lastWidth = w;
            _lastHeight = h;
            _lastSafeArea = sa;
            _lastOrientation = ori;

            if (w > 0 && h > 0 && sa.width > 0 && sa.height > 0)
            {
                Vector2 min = new(Mathf.Clamp01(sa.x / w), Mathf.Clamp01(sa.y / h));
                Vector2 max = new(Mathf.Clamp01((sa.x + sa.width) / w), Mathf.Clamp01((sa.y + sa.height) / h));
                _rt.anchorMin = min;
                _rt.anchorMax = max;
            }
            else
            {
                _rt.anchorMin = Vector2.zero;
                _rt.anchorMax = Vector2.one;
            }

            _rt.offsetMin = Vector2.zero;
            _rt.offsetMax = Vector2.zero;
        }
    }
}

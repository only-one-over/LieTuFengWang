using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace RiverMarch.WorldMap
{
    /// <summary>
    /// Smoothly scrolls the Directional Light's cloud shadow cookie across the WorldMap continent
    /// (zero CustomRenderTexture cold-boot black-frame bugs on URP 17 / Android Vulkan!).
    /// </summary>
    [ExecuteAlways]
    public sealed class WorldMapCloudCookie : MonoBehaviour
    {
        [SerializeField] private Vector2 scrollSpeed = new(1.85f, 0.72f); // world units/sec (~gentle breeze)
        [SerializeField] private Vector2 cookieSize = new(145f, 145f);

        private UniversalAdditionalLightData _lightData;
        private Vector2 _offset;

        private void OnEnable()
        {
            _lightData = GetComponent<UniversalAdditionalLightData>();
            if (_lightData != null)
            {
                _lightData.lightCookieSize = cookieSize;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            if (_lightData == null) _lightData = GetComponent<UniversalAdditionalLightData>();
            if (_lightData == null) return;

            _offset += scrollSpeed * Time.deltaTime;
            _offset.x = Mathf.Repeat(_offset.x, Mathf.Max(1f, cookieSize.x));
            _offset.y = Mathf.Repeat(_offset.y, Mathf.Max(1f, cookieSize.y));
            _lightData.lightCookieOffset = _offset;
        }

        public void Configure(Vector2 size, Vector2 speed)
        {
            cookieSize = size;
            scrollSpeed = speed;
            _lightData = GetComponent<UniversalAdditionalLightData>();
            if (_lightData != null)
            {
                _lightData.lightCookieSize = cookieSize;
                _lightData.lightCookieOffset = Vector2.zero;
            }
        }
    }
}

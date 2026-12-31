using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RiverMarch.City
{
    /// <summary>
    /// Single source of truth for the sunny low-poly URP lighting, cold/warm trilight ambient,
    /// linear atmospheric fog, and ACES post-processing preset shared by CityBuilder and
    /// Modular City Siege in MobileBattleSlice. Zero Realtime GI, zero volumetric fog.
    /// </summary>
    public static class CityLightingPreset
    {
        public const string VolumeProfileResourcePath = "City/CityVolumeProfile";
        public const string VolumeProfileAssetPath = "Assets/Resources/City/CityVolumeProfile.asset";

        public static readonly Color SunColor = new(1f, .95f, .86f, 1f);
        public const float SunIntensity = 1.58f;
        public static readonly Vector3 SunEuler = new(38f, -47f, 0f);

        // 1b. Cold/Warm Trilight Ambient
        public static readonly Color AmbientSky = new(.66f, .78f, .94f, 1f);
        public static readonly Color AmbientEquator = new(.77f, .79f, .82f, 1f);
        public static readonly Color AmbientGround = new(.55f, .49f, .43f, 1f);

        // 3. Global Volume ACES Post-Processing (4 modules only)
        public const float PostExposure = .23f;
        public const float Contrast = 4f;
        public const float Saturation = 1f;
        public const float BloomThreshold = 1.12f;
        public const float BloomIntensity = .13f;
        public const float BloomScatter = 0.6f;
        public const float VignetteIntensity = .085f;
        public const float VignetteSmoothness = 0.4f;

        // 4. Shadow & Atmospheric Fog
        public const float DesktopShadowDistance = 135f;
        public const float MobileShadowDistance = 120f;
        public const float ShadowDepthBias = .48f;
        public const float ShadowNormalBias = .55f;

        public static readonly Color FogColor = new(0.722f, 0.784f, 0.847f, 1f);       // #B8C8D8
        public const float FogStartDistance = 60f;
        public const float FogEndDistance = 335f;

        public static float TargetShadowDistance =>
            Application.isMobilePlatform ? MobileShadowDistance : DesktopShadowDistance;

        /// <summary>
        /// Applies the exact sunny preset to the active scene (sun, trilight ambient, linear fog,
        /// HDR + post-processing on camera and global color grading). QualityManager owns the shadow budget.
        /// Safe to call at runtime AND in Editor setup.
        /// </summary>
        public static void ApplyToActiveScene(Light sunLight = null, Camera targetCam = null, VolumeProfile profileOverride = null, bool createVolumeIfMissing = true)
        {
            if (sunLight == null)
            {
                foreach (var l in Object.FindObjectsByType<Light>())
                {
                    if (l.type == LightType.Directional && l.isActiveAndEnabled)
                    {
                        sunLight = l;
                        break;
                    }
                }
            }
            if (sunLight != null)
            {
                sunLight.color = SunColor;
                sunLight.intensity = SunIntensity;
                sunLight.shadows = LightShadows.Soft;
                sunLight.shadowStrength = .72f;
                sunLight.transform.rotation = Quaternion.Euler(SunEuler);
                RenderSettings.sun = sunLight;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = FogColor;
            RenderSettings.fogStartDistance = FogStartDistance;
            RenderSettings.fogEndDistance = FogEndDistance;

            Camera cam = targetCam != null ? targetCam : Camera.main;
            if (cam != null)
            {
                cam.allowHDR = true;
                if (!cam.TryGetComponent<UniversalAdditionalCameraData>(out var camData))
                    camData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                camData.renderPostProcessing = true;
            }

            VolumeProfile profile = profileOverride != null ? profileOverride : Resources.Load<VolumeProfile>(VolumeProfileResourcePath);
            if (profile != null)
            {
                Volume cityVol = null;
                foreach (var v in Object.FindObjectsByType<Volume>())
                {
                    // Keep the battle volume's live hit feedback. Layer city grading above it.
                    if (v.isGlobal && (v.gameObject.name == "CityGlobalVolume" || v.sharedProfile == profile))
                    {
                        cityVol = v;
                        if (v.gameObject.name == "CityGlobalVolume") break;
                    }
                }
                if (cityVol == null && createVolumeIfMissing)
                {
                    var volGo = new GameObject("CityGlobalVolume");
                    cityVol = volGo.AddComponent<Volume>();
                    cityVol.isGlobal = true;
                    cityVol.priority = 2f;
                }
                if (cityVol != null)
                {
                    cityVol.isGlobal = true;
                    cityVol.sharedProfile = profile;
                    if (cityVol.priority < 2f) cityVol.priority = 2f;
                }
            }
        }
    }
}

using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RiverMarch.Mobile
{
    public enum MobileQualityTier
    {
        Low = 0,
        Medium = 1,
        High = 2,
        Ultra = 3
    }

    public sealed class QualityManager : MonoBehaviour
    {
        private const string PrefKey = "RiverMarch.MobileQualityTier";

        [SerializeField] private MobileQualityTier currentTier = MobileQualityTier.High;

        public MobileQualityTier CurrentTier => currentTier;
        public event Action<MobileQualityTier> OnTierChanged;

        public string TierLabel => currentTier switch
        {
            MobileQualityTier.Low => "低·省电 30FPS",
            MobileQualityTier.Medium => "中·均衡 60FPS",
            MobileQualityTier.High => $"高·精画 {ResolveTargetFps(MobileQualityTier.High)}FPS",
            _ => $"极高·满载 {ResolveTargetFps(MobileQualityTier.Ultra)}FPS"
        };

        public static int ResolveTargetFps(MobileQualityTier tier)
        {
            if (tier == MobileQualityTier.Low) return 30;
            if (tier == MobileQualityTier.Medium) return 60;
            double hz = Screen.currentResolution.refreshRateRatio.value;
            int displayHz = hz >= 55.0 ? Mathf.Clamp(Mathf.RoundToInt((float)hz), 60, 120) : 60;
            return tier == MobileQualityTier.High
                ? Mathf.Clamp(displayHz, 60, 90)
                : displayHz;
        }

        private void Awake()
        {
            if (PlayerPrefs.HasKey(PrefKey))
            {
                currentTier = (MobileQualityTier)Mathf.Clamp(PlayerPrefs.GetInt(PrefKey), 0, 3);
            }
            ApplyTier(currentTier);
        }

        public string CycleTier()
        {
            currentTier = (MobileQualityTier)(((int)currentTier + 1) % 4);
            PlayerPrefs.SetInt(PrefKey, (int)currentTier);
            PlayerPrefs.Save();
            ApplyTier(currentTier);
            return TierLabel;
        }

        public static void ConfigureForgeCamera(Camera camera)
        {
            if (!camera) return;
            // Keep the small equipment thumbnail cameras out of the full-screen AA pass.
            var data = camera.GetUniversalAdditionalCameraData();
            var tier = (MobileQualityTier)PlayerPrefs.GetInt(PrefKey, (int)MobileQualityTier.High);
            data.renderPostProcessing = true;
            data.antialiasing = tier == MobileQualityTier.Low
                ? AntialiasingMode.FastApproximateAntialiasing
                : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            camera.backgroundColor = new Color(.075f, .104f, .119f);
        }

        public void ApplyTier(MobileQualityTier tier)
        {
            currentTier = tier;
            QualitySettings.vSyncCount = 0;

            float renderScale;
            float shadowDist;
            int targetFps;
            int msaa;

            string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            bool isWorldMap = sceneName == "WorldMap";
            bool isCityScene = sceneName == "CityBuilder" ||
                (sceneName == "MobileBattleSlice" && RiverMarch.Battle.BattleTerrainHeight.WallBoxes.Count > 0);
            switch (tier)
            {
                case MobileQualityTier.Low:
                    targetFps = ResolveTargetFps(MobileQualityTier.Low);
                    renderScale = 0.78f;
                    shadowDist = isWorldMap ? 70f : (isCityScene ? 60f : 24f);
                    msaa = 1;
                    break;
                case MobileQualityTier.Medium:
                    targetFps = ResolveTargetFps(MobileQualityTier.Medium);
                    renderScale = 0.88f;
                    shadowDist = isWorldMap ? 120f : (isCityScene ? 95f : 40f);
                    msaa = 1;
                    break;
                case MobileQualityTier.High:
                    targetFps = ResolveTargetFps(MobileQualityTier.High);
                    renderScale = 1.0f;
                    shadowDist = isWorldMap ? 175f : (isCityScene ? 120f : 58f);
                    msaa = 1;
                    break;
                default:
                    targetFps = ResolveTargetFps(MobileQualityTier.Ultra);
                    renderScale = 1.0f;
                    shadowDist = isWorldMap ? 220f : (isCityScene ? 135f : 76f);
                    msaa = 1;
                    break;
            }

            Application.targetFrameRate = targetFps;
            var camera = Camera.main;
            if (camera)
            {
                camera.rect = new Rect(0f, 0f, 1f, 1f);
            }
            if (camera && camera.TryGetComponent<UniversalAdditionalCameraData>(out var data))
            {
                data.renderPostProcessing = true;
                // Tactical cameras can jump or switch projection. Do not carry a stale TAA history across them.
                data.antialiasing = tier switch
                {
                    MobileQualityTier.Low => AntialiasingMode.FastApproximateAntialiasing,
                    MobileQualityTier.Medium => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                    _ => Application.isMobilePlatform || isCityScene || isWorldMap
                        ? AntialiasingMode.SubpixelMorphologicalAntiAliasing
                        : AntialiasingMode.TemporalAntiAliasing
                };
                data.antialiasingQuality = AntialiasingQuality.High;
                if (data.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                {
                    ref var taa = ref data.taaSettings;
                    taa.quality = tier == MobileQualityTier.Ultra ? TemporalAAQuality.VeryHigh : TemporalAAQuality.High;
                    taa.baseBlendFactor = 0.74f;
                    taa.jitterScale = 1.0f;
                    taa.mipBias = 0.0f;
                    taa.varianceClampScale = 0.85f;
                    taa.contrastAdaptiveSharpening = tier == MobileQualityTier.Ultra ? 0.46f : 0.40f;
                }
            }

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = ResolveMobileSafeRenderScale(renderScale, Application.isMobilePlatform);
                urp.shadowDistance = shadowDist;
                urp.shadowDepthBias = RiverMarch.City.CityLightingPreset.ShadowDepthBias;
                urp.shadowNormalBias = RiverMarch.City.CityLightingPreset.ShadowNormalBias;
                urp.msaaSampleCount = msaa;
                urp.shadowCascadeCount = tier switch
                {
                    MobileQualityTier.Low => 1,
                    MobileQualityTier.Medium => 2,
                    MobileQualityTier.High when Application.isMobilePlatform => 2,
                    _ => 4
                };
                urp.supportsCameraDepthTexture = tier >= MobileQualityTier.Medium;
                urp.supportsCameraOpaqueTexture = tier >= MobileQualityTier.High;
                ApplyRendererFeatureQuality(urp, tier);
            }

            ApplyVolumeTierOverrides(tier);

            OnTierChanged?.Invoke(tier);
        }

        /// <summary>
        /// Keeps mobile URP renderScale at 0.99 when 1.0 is requested so Unity 6 RenderGraph
        /// always allocates an intermediate color target and avoids Adreno Vulkan half-screen viewport bugs.
        /// </summary>
        public static float ResolveMobileSafeRenderScale(float requestedScale, bool isMobilePlatform)
        {
            if (isMobilePlatform && Mathf.Approximately(requestedScale, 1.0f))
                return 0.99f;
            return requestedScale;
        }

        private static void ApplyRendererFeatureQuality(UniversalRenderPipelineAsset urp, MobileQualityTier tier)
        {
            // Disable full-screen SSAO on Low/Medium mobile tiers to avoid expensive Depth Prepass + TBDR bandwidth waste.
            bool enableSsao = Application.isMobilePlatform
                ? tier >= MobileQualityTier.High
                : tier >= MobileQualityTier.Medium;
            var dataList = urp.rendererDataList;
            for (int i = 0; i < dataList.Length; i++)
            {
                var data = dataList[i];
                if (data == null || data.rendererFeatures == null) continue;
                var features = data.rendererFeatures;
                for (int f = 0; f < features.Count; f++)
                {
                    var feat = features[f];
                    if (feat == null) continue;
                    if (feat.GetType().Name.IndexOf("ScreenSpaceAmbientOcclusion", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (feat.isActive != enableSsao) feat.SetActive(enableSsao);
                    }
                }
            }
        }

        private static void ApplyVolumeTierOverrides(MobileQualityTier tier)
        {
            var volumes = FindObjectsByType<Volume>();
            for (int i = 0; i < volumes.Length; i++)
            {
                var volume = volumes[i];
                if (volume && volume.isGlobal && volume.sharedProfile)
                    ApplyProfileQuality(volume.profile, tier);
            }
        }

        private static void ApplyProfileQuality(VolumeProfile profile, MobileQualityTier tier)
        {
            if (profile.TryGet<Bloom>(out var bloom))
            {
                bloom.active = tier != MobileQualityTier.Low;
                bloom.highQualityFiltering.Override(tier == MobileQualityTier.Ultra ||
                    (!Application.isMobilePlatform && tier == MobileQualityTier.High));
            }
            if (profile.TryGet<ScreenSpaceLensFlare>(out var flare))
                flare.active = !Application.isMobilePlatform && tier == MobileQualityTier.Ultra;
            if (profile.TryGet<DepthOfField>(out var dof))
            {
                // Keep Depth of Field off for crisp top-down / tactical clarity.
                dof.active = false;
                dof.mode.Override(DepthOfFieldMode.Off);
            }

            if (profile.TryGet<MotionBlur>(out var mb))
            {
                mb.active = false;
            }

            if (profile.TryGet<ScreenSpaceReflectionVolumeSettings>(out var ssr))
            {
                bool enableSsr = tier >= MobileQualityTier.High && !Application.isMobilePlatform;
                ssr.mode.Override(enableSsr
                    ? ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly
                    : ScreenSpaceReflectionVolumeSettings.ReflectionMode.Disabled);
            }

            if (profile.TryGet<FilmGrain>(out var grain))
            {
                grain.active = false;
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                PlayerPrefs.Save();
            }
        }
    }
}

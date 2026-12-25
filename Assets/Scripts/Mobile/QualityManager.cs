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
            MobileQualityTier.High => "高·精画 60FPS",
            _ => "极高·满载 60FPS"
        };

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

        public void ApplyTier(MobileQualityTier tier)
        {
            currentTier = tier;
            QualitySettings.vSyncCount = 0;

            float renderScale;
            float shadowDist;
            int targetFps;
            int msaa;

            bool isWorldMap = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "WorldMap";
            switch (tier)
            {
                case MobileQualityTier.Low:
                    targetFps = 30;
                    renderScale = 0.80f;
                    shadowDist = isWorldMap ? 70f : 24f;
                    msaa = 1;
                    break;
                case MobileQualityTier.Medium:
                    targetFps = 60;
                    renderScale = 0.92f;
                    shadowDist = isWorldMap ? 120f : 40f;
                    msaa = 1;
                    break;
                case MobileQualityTier.High:
                    targetFps = 60;
                    renderScale = Application.isMobilePlatform ? 0.99f : 1.0f;
                    shadowDist = isWorldMap ? 175f : 58f;
                    msaa = 1;
                    break;
                default:
                    targetFps = 60;
                    renderScale = Application.isMobilePlatform ? 0.99f : 1.0f;
                    shadowDist = isWorldMap ? 220f : 76f;
                    msaa = 1;
                    break;
            }

            Application.targetFrameRate = targetFps;
            var camera = Camera.main;
            if (camera && camera.TryGetComponent<UniversalAdditionalCameraData>(out var data))
            {
                data.renderPostProcessing = true;
                // Keep TAA on desktop High/Ultra; use crisp SMAA on mobile to stay sharp & avoid Vulkan TAA artifacts.
                data.antialiasing = tier switch
                {
                    MobileQualityTier.Low => AntialiasingMode.FastApproximateAntialiasing,
                    MobileQualityTier.Medium => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                    _ => Application.isMobilePlatform
                        ? AntialiasingMode.SubpixelMorphologicalAntiAliasing
                        : AntialiasingMode.TemporalAntiAliasing
                };
                data.antialiasingQuality = AntialiasingQuality.High;
                if (data.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                {
                    ref var taa = ref data.taaSettings;
                    taa.quality = tier == MobileQualityTier.Ultra ? TemporalAAQuality.VeryHigh : TemporalAAQuality.High;
                    taa.baseBlendFactor = 0.82f;
                    taa.jitterScale = 1.0f;
                    taa.mipBias = 0.0f;
                    taa.varianceClampScale = 0.85f;
                    taa.contrastAdaptiveSharpening = tier == MobileQualityTier.Ultra ? 0.60f : 0.55f;
                }
            }

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = renderScale;
                urp.shadowDistance = shadowDist;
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
            }

            ApplyVolumeTierOverrides(tier);

            OnTierChanged?.Invoke(tier);
        }

        private static void ApplyVolumeTierOverrides(MobileQualityTier tier)
        {
            var volumes = FindObjectsByType<Volume>();
            Volume globalVol = null;
            for (int i = 0; i < volumes.Length; i++)
            {
                if (volumes[i] != null && volumes[i].isGlobal && volumes[i].profile != null)
                {
                    globalVol = volumes[i];
                    break;
                }
            }
            if (globalVol == null) return;

            var profile = globalVol.profile;
            if (profile.TryGet<DepthOfField>(out var dof))
            {
                // Keep Depth of Field off for crisp top-down / tactical clarity.
                dof.active = false;
                dof.mode.Override(DepthOfFieldMode.Off);
            }

            if (profile.TryGet<MotionBlur>(out var mb))
            {
                mb.active = tier >= MobileQualityTier.High;
                if (tier >= MobileQualityTier.High)
                {
                    mb.quality.Override(tier == MobileQualityTier.Ultra ? MotionBlurQuality.High : MotionBlurQuality.Medium);
                    mb.intensity.Override(0.10f);
                    mb.clamp.Override(0.02f);
                }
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

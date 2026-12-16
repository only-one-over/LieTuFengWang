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

            switch (tier)
            {
                case MobileQualityTier.Low:
                    targetFps = 30;
                    renderScale = 0.80f;
                    shadowDist = 18f;
                    msaa = 1;
                    break;
                case MobileQualityTier.Medium:
                    targetFps = 60;
                    renderScale = 0.92f;
                    shadowDist = 35f;
                    msaa = 2;
                    break;
                case MobileQualityTier.High:
                    targetFps = 60;
                    renderScale = 1.0f;
                    shadowDist = 68f;
                    msaa = 2;
                    break;
                default:
                    targetFps = 60;
                    renderScale = 1.15f;
                    shadowDist = 92f;
                    msaa = 4;
                    break;
            }

            Application.targetFrameRate = targetFps;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = renderScale;
                urp.shadowDistance = shadowDist;
                urp.msaaSampleCount = msaa;
                urp.shadowCascadeCount = tier switch
                {
                    MobileQualityTier.Low => 1,
                    MobileQualityTier.Medium => 2,
                    _ => 4
                };
                urp.supportsCameraDepthTexture = tier >= MobileQualityTier.Medium;
            }

            OnTierChanged?.Invoke(tier);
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

using System.IO;
using System.Linq;
using RiverMarch.City;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Reproducibly configures Unity native URP lighting, SSAO, ACES Global Volume profile,
    /// shadow precision, linear atmospheric fog, and Synty/City material smoothness contrast.
    /// Zero third-party rendering plugins, zero Realtime GI, zero volumetric fog.
    /// </summary>
    public static class CityLightingSetup
    {
        private static readonly string[] RpAssetPaths =
        {
            "Assets/Settings/PC_RPAsset.asset",
            "Assets/Settings/Mobile_RPAsset.asset"
        };

        private static readonly string[] RendererDataPaths =
        {
            "Assets/Settings/PC_Renderer.asset",
            "Assets/Settings/Mobile_Renderer.asset"
        };

        private static readonly string[] MetalMaterialPaths =
        {
            "Assets/Prefabs/CityBuildings/CityIronGate_URP.mat",
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/KingdomWeapons_URP.mat",
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/FantasyRivalsWeapons_URP.mat"
        };

        [MenuItem("RiverMarch/City/Apply City Lighting & URP Quality")]
        public static void ApplyAll()
        {
            ConfigureUrpAssets();
            ConfigureRendererSsao();
            PolishCityAndWeaponMaterials();
            CitySceneSetup.BuildScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CityLightingSetup] Updated shadows, SSAO, city grading and materials.");
        }

        private static void ConfigureUrpAssets()
        {
            foreach (string path in RpAssetPaths)
            {
                var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (rp == null) { Debug.LogWarning($"[CityLightingSetup] Missing RP asset: {path}"); continue; }
                bool isMobile = path.Contains("Mobile");
                var so = new SerializedObject(rp);
                SetFloat(so, "m_ShadowDistance", isMobile ? CityLightingPreset.MobileShadowDistance : CityLightingPreset.DesktopShadowDistance);
                SetInt(so, "m_ShadowCascadeCount", isMobile ? 2 : 4);
                SetFloat(so, "m_ShadowDepthBias", CityLightingPreset.ShadowDepthBias);
                SetFloat(so, "m_ShadowNormalBias", CityLightingPreset.ShadowNormalBias);
                SetBool(so, "m_SoftShadowsSupported", true);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rp);
                Debug.Log($"[CityLightingSetup] RP {rp.name}: dist={rp.shadowDistance}m, cascades={rp.shadowCascadeCount}, depthBias={rp.shadowDepthBias}, normalBias={rp.shadowNormalBias}, soft={rp.supportsSoftShadows}");
            }
        }

        private static void ConfigureRendererSsao()
        {
            foreach (string path in RendererDataPaths)
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (data == null) { Debug.LogWarning($"[CityLightingSetup] Missing renderer data: {path}"); continue; }

                var ssao = data.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
                if (ssao == null)
                {
                    ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                    ssao.name = "ScreenSpaceAmbientOcclusion";
                    AssetDatabase.AddObjectToAsset(ssao, data);
                    data.rendererFeatures.Add(ssao);
                }
                ssao.SetActive(true);
                var so = new SerializedObject(ssao);
                SetFloat(so, "m_Settings.Intensity", 1.0f);
                SetFloat(so, "m_Settings.Radius", 0.45f);
                SetBool(so, "m_Settings.Downsample", true);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(ssao);
                EditorUtility.SetDirty(data);
                Debug.Log($"[CityLightingSetup] SSAO on {data.name}: active=true, intensity=1.0, radius=0.45, downsample=true");
            }
        }

        public static VolumeProfile BuildOrUpdateVolumeProfile()
        {
            string dir = Path.GetDirectoryName(CityLightingPreset.VolumeProfileAssetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(CityLightingPreset.VolumeProfileAssetPath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, CityLightingPreset.VolumeProfileAssetPath);
            }

            T AddPersistent<T>() where T : VolumeComponent
            {
                if (profile.TryGet<T>(out var existing) && existing)
                {
                    EditorUtility.SetDirty(existing);
                    return existing;
                }
                var comp = ScriptableObject.CreateInstance<T>();
                comp.name = typeof(T).Name;
                comp.active = true;
                // Iron law (rivermarch-unity): persist sub-asset to disk so Unity never serializes {fileID: 0}!
                comp.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                AssetDatabase.AddObjectToAsset(comp, profile);
                profile.components.Add(comp);
                return comp;
            }

            var tonemapping = AddPersistent<Tonemapping>();
            tonemapping.mode.Override(TonemappingMode.ACES);

            var colorAdj = AddPersistent<ColorAdjustments>();
            colorAdj.postExposure.Override(CityLightingPreset.PostExposure);
            colorAdj.contrast.Override(CityLightingPreset.Contrast);
            colorAdj.saturation.Override(CityLightingPreset.Saturation);

            var bloom = AddPersistent<Bloom>();
            bloom.threshold.Override(CityLightingPreset.BloomThreshold);
            bloom.intensity.Override(CityLightingPreset.BloomIntensity);
            bloom.scatter.Override(CityLightingPreset.BloomScatter);
            bloom.clamp.Override(6f);

            var vignette = AddPersistent<Vignette>();
            vignette.intensity.Override(CityLightingPreset.VignetteIntensity);
            vignette.smoothness.Override(CityLightingPreset.VignetteSmoothness);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CityLightingSetup] Built {CityLightingPreset.VolumeProfileAssetPath} with validComponents={profile.components.Count}/4");
            return profile;
        }

        private static void PolishCityAndWeaponMaterials()
        {
            int matteUpdated = 0;
            int metalUpdated = 0;

            // Stone, wood, dirt, ground materials under CityBuildings -> Smoothness strictly 0.08 ~ 0.15
            string cityMatDir = "Assets/Prefabs/CityBuildings";
            if (Directory.Exists(cityMatDir))
            {
                foreach (string fullPath in Directory.GetFiles(cityMatDir, "*.mat"))
                {
                    string assetPath = fullPath.Replace('\\', '/');
                    if (MetalMaterialPaths.Contains(assetPath)) continue;
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                    if (mat == null || !mat.HasProperty("_Smoothness")) continue;

                    float target = mat.GetFloat("_Smoothness");
                    if (assetPath.EndsWith("CityWoodDoor_URP.mat")) target = 0.12f;
                    else target = Mathf.Clamp(target, 0.08f, 0.15f);

                    if (Mathf.Abs(mat.GetFloat("_Smoothness") - target) > 0.001f || mat.enableInstancing)
                    {
                        mat.SetFloat("_Smoothness", target);
                        mat.enableInstancing = false;
                        EditorUtility.SetDirty(mat);
                        matteUpdated++;
                    }
                }
            }

            // Metal gate & weapons -> retain crisp 0.40 ~ 0.60 specular highlight
            foreach (string assetPath in MetalMaterialPaths)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (mat == null || !mat.HasProperty("_Smoothness")) continue;
                float cur = mat.GetFloat("_Smoothness");
                float target = assetPath.EndsWith("CityIronGate_URP.mat") ? Mathf.Clamp(cur, 0.40f, 0.60f) : 0.48f;
                if (Mathf.Abs(cur - target) > 0.001f || mat.enableInstancing)
                {
                    mat.SetFloat("_Smoothness", target);
                    mat.enableInstancing = false;
                    EditorUtility.SetDirty(mat);
                    metalUpdated++;
                }
            }

            Debug.Log($"[CityLightingSetup] Materials polished: matteUpdated={matteUpdated}, metalUpdated={metalUpdated}");
        }

        private static void SetFloat(SerializedObject so, string prop, float val)
        {
            var p = so.FindProperty(prop);
            if (p != null) p.floatValue = val;
        }

        private static void SetInt(SerializedObject so, string prop, int val)
        {
            var p = so.FindProperty(prop);
            if (p != null) p.intValue = val;
        }

        private static void SetBool(SerializedObject so, string prop, bool val)
        {
            var p = so.FindProperty(prop);
            if (p != null) p.boolValue = val;
        }
    }
}

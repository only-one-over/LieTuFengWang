using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Upgrades RiverMarch URP pipeline assets, renderers, VolumeProfile, and scene cameras
    /// to an FP16-safe, real-time AAA rendering baseline while preserving gameplay and SRP Batcher compatibility.
    /// </summary>
    public static class RiverMarchAAARenderPipeline
    {
        private const string BattleProfilePath = "Assets/Settings/RiverMarchBattleProfile.asset";
        private const string ValleyProfilePath = "Assets/ThirdParty/Synty/Generated/ValleyLight.asset";
        private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";
        private const string MobileRendererPath = "Assets/Settings/Mobile_Renderer.asset";
        private const string PcRpAssetPath = "Assets/Settings/PC_RPAsset.asset";
        private const string MobileRpAssetPath = "Assets/Settings/Mobile_RPAsset.asset";

        private static readonly string[] TargetScenePaths =
        {
            "Assets/Scenes/RiverMarchTitle.unity",
            "Assets/Scenes/WorldMap.unity",
            "Assets/Scenes/MobileBattleSlice.unity",
        };

        [MenuItem("RiverMarch/Rendering/Upgrade Pipeline to AAA")]
        public static void UpgradeAll()
        {
            ConfigurePipelineAsset(PcRpAssetPath, isPc: true);
            ConfigurePipelineAsset(MobileRpAssetPath, isPc: false);
            ConfigureRenderer(PcRendererPath, isPc: true);
            ConfigureRenderer(MobileRendererPath, isPc: false);

            var profile = CreateOrUpdateAAAProfile(BattleProfilePath);
            EnsureAAVolumeComponents(ValleyProfilePath, preserveExistingLook: true);
            ApplyToAllTargetScenes(profile);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RiverMarchAAA] Render pipeline upgrade complete (PC + Mobile + BattleProfile + ValleyLight + Scenes).");
        }

        [MenuItem("RiverMarch/Rendering/Audit Scene Materials")]
        public static void AuditSceneMaterials()
        {
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            int totalMats = 0;
            int missingNormal = 0;
            int missingRoughOrMetal = 0;

            var seen = new System.Collections.Generic.HashSet<Material>();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    totalMats++;
                    bool hasNormal = m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null;
                    bool hasMetalSmooth = (m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null)
                                          || (m.HasProperty("_SpecGlossMap") && m.GetTexture("_SpecGlossMap") != null)
                                          || (m.HasProperty("_RoughnessMap") && m.GetTexture("_RoughnessMap") != null);
                    if (!hasNormal) missingNormal++;
                    if (!hasMetalSmooth) missingRoughOrMetal++;
                }
            }

            Debug.Log($"[RiverMarchAAA] Material audit: unique={totalMats}, missingNormal={missingNormal}, missingMetalSmooth/Rough={missingRoughOrMetal}");
        }

        public static void ConfigurePipelineAsset(string assetPath, bool isPc)
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (urp == null)
            {
                Debug.LogWarning($"[RiverMarchAAA] Missing URP asset at {assetPath}");
                return;
            }

            urp.supportsCameraDepthTexture = true;
            urp.supportsCameraOpaqueTexture = isPc;
            urp.supportsHDR = true;
            urp.useSRPBatcher = true;
            // Use 0.99 on Mobile to avoid a Unity 6 Android Vulkan landscape half-screen clip bug at exact 1.0.
            urp.renderScale = isPc ? 1.0f : 0.99f;
            urp.shadowDistance = isPc ? 64f : 48f;
            urp.shadowCascadeCount = isPc ? 4 : 2;
            urp.mainLightShadowmapResolution = isPc ? 4096 : 2048;

            var so = new SerializedObject(urp);
            SetBool(so, "m_ReflectionProbeBlending", true);
            SetBool(so, "m_ReflectionProbeBoxProjection", true);
            SetBool(so, "m_ReflectionProbeAtlas", true);
            SetBool(so, "m_SoftShadowsSupported", true);
            SetInt(so, "m_SoftShadowQuality", isPc ? 3 : 2);
            SetBool(so, "m_SupportDataDrivenLensFlare", true);
            SetBool(so, "m_SupportScreenSpaceLensFlare", true);
            SetBool(so, "m_SupportsHDR", true);
            SetBool(so, "m_RequireDepthTexture", true);
            SetBool(so, "m_RequireOpaqueTexture", isPc);
            SetFloat(so, "m_ShadowDepthBias", isPc ? 0.05f : 0.4f);
            SetFloat(so, "m_ShadowNormalBias", isPc ? 0.30f : 0.65f);
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(urp);
            Debug.Log($"[RiverMarchAAA] Configured {assetPath} (isPc={isPc})");
        }

        public static void ConfigureRenderer(string rendererPath, bool isPc)
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (data == null)
            {
                Debug.LogWarning($"[RiverMarchAAA] Missing renderer data at {rendererPath}");
                return;
            }

            // 1. Ensure ScreenSpaceAmbientOcclusion for crisp contact shadows
            var ssao = data.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
            if (ssao == null)
            {
                ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                ssao.name = "ScreenSpaceAmbientOcclusion";
                AssetDatabase.AddObjectToAsset(ssao, data);
                AddFeatureToRenderer(data, ssao);
            }

            var ssaoSo = new SerializedObject(ssao);
            ssaoSo.FindProperty("m_Active").boolValue = true;
            var settings = ssaoSo.FindProperty("m_Settings");
            if (settings != null)
            {
                SetBool(settings, "Downsample", !isPc);
                SetBool(settings, "AfterOpaque", false);
                SetInt(settings, "Source", isPc ? 1 : 0); // DepthNormals on PC, Depth on Mobile for speed
                SetInt(settings, "NormalSamples", isPc ? 1 : 0);
                SetFloat(settings, "Intensity", isPc ? 0.95f : 0.65f);
                SetFloat(settings, "DirectLightingStrength", isPc ? 0.38f : 0.25f);
                SetFloat(settings, "Radius", isPc ? 0.60f : 0.65f);
                SetInt(settings, "Samples", isPc ? 1 : 0); // Medium on PC, Low on Mobile
                SetInt(settings, "BlurQuality", isPc ? 0 : 1);
                SetFloat(settings, "Falloff", 100f);
            }
            ssaoSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(ssao);

            // 2. Keep ScreenSpaceReflectionRendererFeature on PC only (mobile relies on ReflectionProbe for stability & FPS).
            var existingSsr = data.rendererFeatures.OfType<ScreenSpaceReflectionRendererFeature>().FirstOrDefault();
            if (isPc)
            {
                if (existingSsr == null)
                {
                    existingSsr = ScriptableObject.CreateInstance<ScreenSpaceReflectionRendererFeature>();
                    existingSsr.name = "ScreenSpaceReflectionRendererFeature";
                    existingSsr.afterOpaque = false;
                    AssetDatabase.AddObjectToAsset(existingSsr, data);
                    AddFeatureToRenderer(data, existingSsr);
                }

                var ssrSo = new SerializedObject(existingSsr);
                SetBool(ssrSo, "m_Active", true);
                SetBool(ssrSo, "afterOpaque", false);
                ssrSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(existingSsr);
            }
            else if (existingSsr != null)
            {
                RemoveFeatureFromRenderer(data, existingSsr);
                UnityEngine.Object.DestroyImmediate(existingSsr, true);
            }

            // Ensure renderer data has valid map entries
            data.SetDirty();
            EditorUtility.SetDirty(data);
            Debug.Log($"[RiverMarchAAA] Configured renderer {rendererPath} (features={data.rendererFeatures.Count})");
        }

        public static VolumeProfile CreateOrUpdateAAAProfile(string path)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }

            T AddPersistent<T>() where T : VolumeComponent
            {
                if (profile.TryGet<T>(out var existing) && existing)
                {
                    EditorUtility.SetDirty(existing);
                    return existing;
                }
                var comp = profile.Add<T>(true);
                comp.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                // CRITICAL: Persist sub-asset inside the VolumeProfile file so components never serialize as {fileID: 0}!
                AssetDatabase.AddObjectToAsset(comp, profile);
                EditorUtility.SetDirty(comp);
                return comp;
            }

            // 1. Cinematic Tonemapping (ACES)
            var tone = AddPersistent<Tonemapping>();
            tone.mode.Override(TonemappingMode.ACES);

            // 2. Color Grading
            var colorAdj = AddPersistent<ColorAdjustments>();
            colorAdj.postExposure.Override(0.28f);
            colorAdj.contrast.Override(12f);
            colorAdj.saturation.Override(-3f);
            colorAdj.colorFilter.Override(Color.white);

            // 3. Subtle late-autumn golden-hour SplitToning (neutral 0.5 center so shadows never turn indigo-purple)
            var split = AddPersistent<SplitToning>();
            split.shadows.Override(new Color(0.45f, 0.49f, 0.54f, 1f));
            split.highlights.Override(new Color(0.59f, 0.54f, 0.47f, 1f));
            split.balance.Override(-4f);

            var smh = AddPersistent<ShadowsMidtonesHighlights>();
            smh.shadows.Override(new Vector4(0.99f, 0.99f, 1.01f, 0.0f));
            smh.midtones.Override(new Vector4(1.0f, 1.0f, 1.0f, 0.01f));
            smh.highlights.Override(new Vector4(1.03f, 1.01f, 0.98f, 0.02f));

            // 4. Subtle HDR Bloom (FP16 clamped to prevent white flash)
            var bloom = AddPersistent<Bloom>();
            bloom.threshold.Override(0.98f);
            bloom.intensity.Override(0.28f);
            bloom.scatter.Override(0.68f);
            bloom.clamp.Override(6.0f);
            bloom.highQualityFiltering.Override(true);

            // 5. Depth of Field OFF by default for razor-sharp top-down / tactical readability
            var dof = AddPersistent<DepthOfField>();
            dof.active = false;
            dof.mode.Override(DepthOfFieldMode.Off);
            dof.gaussianStart.Override(120f);
            dof.gaussianEnd.Override(300f);
            dof.gaussianMaxRadius.Override(0f);
            dof.highQualitySampling.Override(false);

            // Avoid smearing weapon silhouettes on camera turns.
            var mb = AddPersistent<MotionBlur>();
            mb.active = false;
            mb.mode.Override(MotionBlurMode.CameraAndObjects);
            mb.quality.Override(MotionBlurQuality.Medium);
            mb.intensity.Override(0.10f);
            mb.clamp.Override(0.02f);

            // 7. Physically accurate Screen Space Reflections (clamped & temporally filtered)
            var ssr = AddPersistent<ScreenSpaceReflectionVolumeSettings>();
            ssr.mode.Override(ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly);
            ssr.reflectionStrength.Override(0.85f);
            ssr.clampReflectedColor.Override(true);
            ssr.maxColorValue.Override(6.0f);
            ssr.resolution.Override(ScreenSpaceReflectionVolumeSettings.Resolution.Half);
            ssr.upscalingMethod.Override(ScreenSpaceReflectionVolumeSettings.UpscalingMethod.Bilinear);
            ssr.marchingMethod.Override(ScreenSpaceReflectionVolumeSettings.MarchingMethod.Linear);
            ssr.hitRefinementSteps.Override(5);
            ssr.maxRayLength.Override(30f);
            ssr.maxRaySteps.Override(32);
            ssr.roughnessFilter.Override(ScreenSpaceReflectionVolumeSettings.RoughReflectionsQuality.GaussianBlur);
            ssr.minimumSmoothness.Override(0.18f);
            ssr.smoothnessFadeStart.Override(0.32f);
            ssr.screenEdgeFadeDistance.Override(0.22f);
            ssr.reflectSky.Override(false);
            ssr.temporalFiltering.Override(true);
            ssr.baseBlendFactor.Override(0.90f);

            // 8. Subtle Screen Space Lens Flare
            var flare = AddPersistent<ScreenSpaceLensFlare>();
            flare.intensity.Override(0.08f);
            flare.streaksIntensity.Override(0.15f);
            flare.resolution.Override(UnityEngine.Rendering.Universal.ScreenSpaceLensFlareResolution.Quarter);

            // 9. Film Grain OFF by default for crisp terrain and tactical readability
            var grain = AddPersistent<FilmGrain>();
            grain.active = false;
            grain.type.Override(FilmGrainLookup.Thin1);
            grain.intensity.Override(0f);
            grain.response.Override(0.85f);

            // 10. Vignette framing
            var vig = AddPersistent<Vignette>();
            vig.intensity.Override(0.18f);
            vig.smoothness.Override(0.48f);

            // 11. Transient combat-impact chromatic aberration pulse (0 at rest)
            var ca = AddPersistent<ChromaticAberration>();
            ca.intensity.Override(0f);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Debug.Log($"[RiverMarchAAA] Built persistent AAA VolumeProfile ({profile.components.Count} components) at {path}");
            return profile;
        }

        public static void ConfigureCameraForTAA(Camera cam, TemporalAAQuality quality = TemporalAAQuality.High)
        {
            if (cam == null) return;
            var urpCam = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            urpCam.renderPostProcessing = true;
            urpCam.antialiasing = AntialiasingMode.TemporalAntiAliasing;
            urpCam.antialiasingQuality = AntialiasingQuality.High;
            ref var taa = ref urpCam.taaSettings;
            taa.quality = quality;
            taa.baseBlendFactor = 0.74f;
            taa.jitterScale = 1.0f;
            taa.mipBias = 0.0f;
            taa.varianceClampScale = 0.85f;
            taa.contrastAdaptiveSharpening = 0.40f;
            EditorUtility.SetDirty(urpCam);
        }

        /// <summary>
        /// Safely adds missing AAA VolumeComponents to an existing profile (e.g. ValleyLight.asset)
        /// without overwriting its custom exposure, contrast, or saturation look.
        /// </summary>
        public static void EnsureAAVolumeComponents(string profilePath, bool preserveExistingLook)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile == null)
            {
                Debug.Log($"[RiverMarchAAA] Skipped missing profile at {profilePath}");
                return;
            }

            T GetOrAddPersistent<T>() where T : VolumeComponent
            {
                if (profile.TryGet<T>(out var existing) && existing != null) return existing;
                var comp = profile.Add<T>(true);
                comp.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                AssetDatabase.AddObjectToAsset(comp, profile);
                EditorUtility.SetDirty(comp);
                return comp;
            }

            var bloom = GetOrAddPersistent<Bloom>();
            bloom.highQualityFiltering.Override(true);
            if (!preserveExistingLook)
            {
                bloom.threshold.Override(0.98f);
                bloom.intensity.Override(0.28f);
                bloom.scatter.Override(0.68f);
            }
            else
            {
                bloom.intensity.Override(Mathf.Max(bloom.intensity.value, 0.28f));
            }
            bloom.clamp.Override(6.0f);
            EditorUtility.SetDirty(bloom);

            var dof = GetOrAddPersistent<DepthOfField>();
            dof.active = false;
            dof.mode.Override(DepthOfFieldMode.Off);
            dof.gaussianStart.Override(120f);
            dof.gaussianEnd.Override(300f);
            dof.gaussianMaxRadius.Override(0f);
            dof.highQualitySampling.Override(false);
            EditorUtility.SetDirty(dof);

            var mb = GetOrAddPersistent<MotionBlur>();
            mb.mode.Override(MotionBlurMode.CameraAndObjects);
            mb.quality.Override(MotionBlurQuality.Medium);
            mb.intensity.Override(0.10f);
            mb.clamp.Override(0.02f);
            EditorUtility.SetDirty(mb);

            var ssr = GetOrAddPersistent<ScreenSpaceReflectionVolumeSettings>();
            ssr.mode.Override(ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly);
            ssr.reflectionStrength.Override(0.85f);
            ssr.clampReflectedColor.Override(true);
            ssr.maxColorValue.Override(6.0f);
            ssr.resolution.Override(ScreenSpaceReflectionVolumeSettings.Resolution.Half);
            ssr.upscalingMethod.Override(ScreenSpaceReflectionVolumeSettings.UpscalingMethod.Bilinear);
            ssr.marchingMethod.Override(ScreenSpaceReflectionVolumeSettings.MarchingMethod.Linear);
            ssr.hitRefinementSteps.Override(5);
            ssr.maxRayLength.Override(30f);
            ssr.maxRaySteps.Override(32);
            ssr.roughnessFilter.Override(ScreenSpaceReflectionVolumeSettings.RoughReflectionsQuality.GaussianBlur);
            ssr.minimumSmoothness.Override(0.18f);
            ssr.smoothnessFadeStart.Override(0.32f);
            ssr.screenEdgeFadeDistance.Override(0.22f);
            ssr.reflectSky.Override(false);
            ssr.temporalFiltering.Override(true);
            ssr.baseBlendFactor.Override(0.90f);
            EditorUtility.SetDirty(ssr);

            var flare = GetOrAddPersistent<ScreenSpaceLensFlare>();
            flare.intensity.Override(0.08f);
            flare.streaksIntensity.Override(0.15f);
            flare.resolution.Override(UnityEngine.Rendering.Universal.ScreenSpaceLensFlareResolution.Quarter);
            EditorUtility.SetDirty(flare);

            var grain = GetOrAddPersistent<FilmGrain>();
            grain.active = false;
            grain.type.Override(FilmGrainLookup.Thin1);
            grain.intensity.Override(0f);
            grain.response.Override(0.85f);
            EditorUtility.SetDirty(grain);

            EditorUtility.SetDirty(profile);
            Debug.Log($"[RiverMarchAAA] Ensured AAA components ({profile.components.Count}) on {profilePath}");
        }

        private static void ApplyToAllTargetScenes(VolumeProfile battleProfile)
        {
            var originalScenePath = SceneManager.GetActiveScene().path;
            foreach (var scenePath in TargetScenePaths)
            {
                if (!File.Exists(scenePath)) continue;

                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                bool dirty = false;

                var cam = Camera.main;
                if (cam != null)
                {
                    ConfigureCameraForTAA(cam, TemporalAAQuality.High);
                    dirty = true;
                }

                if (scene.name != "MobileBattleSlice")
                {
                    var vol = UnityEngine.Object.FindAnyObjectByType<Volume>();
                    if (vol != null && vol.isGlobal && battleProfile != null && vol.sharedProfile != battleProfile)
                    {
                        vol.sharedProfile = battleProfile;
                        EditorUtility.SetDirty(vol);
                        dirty = true;
                    }
                }

                if (dirty)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    Debug.Log($"[RiverMarchAAA] Updated scene camera/profile: {scenePath}");
                }
            }

            if (!string.IsNullOrEmpty(originalScenePath) && File.Exists(originalScenePath))
            {
                EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);
            }
        }

        private static void AddFeatureToRenderer(ScriptableRendererData data, ScriptableRendererFeature feature)
        {
            var so = new SerializedObject(data);
            var featuresProp = so.FindProperty("m_RendererFeatures");
            var mapProp = so.FindProperty("m_RendererFeatureMap");
            if (featuresProp == null || mapProp == null) return;

            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId);

            int idx = featuresProp.arraySize;
            featuresProp.InsertArrayElementAtIndex(idx);
            featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;

            mapProp.InsertArrayElementAtIndex(idx);
            mapProp.GetArrayElementAtIndex(idx).longValue = localId;

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RemoveFeatureFromRenderer(ScriptableRendererData data, ScriptableRendererFeature feature)
        {
            var so = new SerializedObject(data);
            var featuresProp = so.FindProperty("m_RendererFeatures");
            var mapProp = so.FindProperty("m_RendererFeatureMap");
            if (featuresProp == null || mapProp == null) return;

            for (int i = featuresProp.arraySize - 1; i >= 0; i--)
            {
                if (featuresProp.GetArrayElementAtIndex(i).objectReferenceValue == feature)
                {
                    featuresProp.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    featuresProp.DeleteArrayElementAtIndex(i);
                    if (i < mapProp.arraySize) mapProp.DeleteArrayElementAtIndex(i);
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetBool(SerializedObject so, string name, bool value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.boolValue = value;
        }

        private static void SetInt(SerializedObject so, string name, int value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.intValue = value;
        }

        private static void SetFloat(SerializedObject so, string name, float value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.floatValue = value;
        }

        private static void SetBool(SerializedProperty parent, string name, bool value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.boolValue = value;
        }

        private static void SetInt(SerializedProperty parent, string name, int value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.intValue = value;
        }

        private static void SetFloat(SerializedProperty parent, string name, float value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.floatValue = value;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using RiverMarch.Battle;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Master Unity 6.7 Setup & GPU Verification Pipeline for RiverMarch (三国行纪) — Milestone 1:
    /// Realistic gritty Three Kingdoms battlefield (Total War: Three Kingdoms / Bannerlord look):
    /// - 2K CC0 HDRI golden-autumn skybox + ReflectionProbe IBL + custom ACES/ColorAdjustments/Bloom VolumeProfile
    /// - 140x140 craggy ridged mountain valley terrain + 4-layer CC0 PBR triplanar/splatmap shader + wet shoreline
    /// - Sparkling animated shallow meandering creek + arched 6.8m-wide aged-timber military bridge
    /// - 9,500 GPU-instanced swaying wild steppe grass tufts
    /// - Realistic alpha-cutout Chinese pine/cypress & dead trees, stratified CC0 cliff boulders,
    ///   Han canvas ridge & round commander tents, upturned-eaves tile-roofed watchtowers,
    ///   cheval-de-frise spiked barricades, sharpened log palisades, glowing fire braziers with particles,
    ///   distant rising campfire smoke, drifting dust motes, and GPU wind-fluttering STKaiti 「汉」「魏」 banners!
    /// - All 3 Hunyuan3D-2 Mini generals + rigged armored Ally/Enemy infantry with real 19-clip AnimatorControllers.
    /// </summary>
    public static class RiverMarchSetup
    {
        private struct ClipDef
        {
            public readonly string Name;
            public readonly int First;
            public readonly int Last;
            public readonly bool Loop;
            public ClipDef(string name, int first, int last, bool loop)
            {
                Name = name; First = first; Last = last; Loop = loop;
            }
        }

        private static string[] GetGeneralNames() => new[] { "HanShuo", "ShenHeng", "LuQingheng" };

        private static ClipDef[] GetClips() => new[]
        {
            new ClipDef("walk", 0, 11, true),
            new ClipDef("idle", 12, 20, true),
            new ClipDef("charge", 21, 30, true),
            new ClipDef("fall", 31, 45, false),
            new ClipDef("right", 46, 60, false),
            new ClipDef("guard_right", 61, 65, false),
            new ClipDef("hit_right", 66, 72, false),
            new ClipDef("left", 73, 87, false),
            new ClipDef("guard_left", 88, 92, false),
            new ClipDef("hit_left", 93, 99, false),
            new ClipDef("up", 100, 116, false),
            new ClipDef("guard_up", 117, 121, false),
            new ClipDef("hit_up", 122, 128, false),
            new ClipDef("down", 129, 143, false),
            new ClipDef("guard_down", 144, 148, false),
            new ClipDef("hit_down", 149, 155, false),
            new ClipDef("rebound", 156, 161, false),
            new ClipDef("break", 162, 171, false),
            new ClipDef("ride_legs", 172, 183, true),
        };

        private static ClipDef[] GetGeneralClips()
        {
            var list = new List<ClipDef>(GetClips())
            {
                new("bow_draw", 184, 195, false),
            };
            return list.ToArray();
        }

        private static ClipDef[] GetSoldierClips()
        {
            var list = new List<ClipDef>(GetClips())
            {
                new("bow_draw", 184, 195, false),
                new("spear_thrust", 196, 207, false),
            };
            return list.ToArray();
        }

        private sealed class SoldierAssets
        {
            public GameObject AllyPrefab;
            public GameObject EnemyPrefab;
            public GameObject EnemyArcherPrefab;
            public Mesh[] BatMeshes;
            public TextAsset BatBytes;
            public TextAsset BatMetaJson;
        }

        private sealed class MaterialBank
        {
            public Material Blade, Gold, Leather, LeatherDark, Wood, Cream, Skin, CharEyeBrown;
            public Texture2D SkinPoreNormal, ForgedSteelNormal, WornLeatherNormal, WovenLinenNormal;
            public Material AllyCloth, AllyArmor, AllyShield;
            public Material EnemyCloth, EnemyArmor, EnemyShield;
            public Material SoldierHan, SoldierWei, SoldierWeiArcher, SoldierBat;
            public Material Terrain, Water, WindGrass, PineBark, PineNeedles;
            public Material CliffRock, TimberWood, RoofTiles, TentCanvas, DarkIron, Ember;
            public Material TentHan, TentWei, TentCurtain, AutumnLeafMat, RiverReedMat;
            public Material BannerAlly, BannerEnemy, BladeTrail, Skybox, SoftParticle, FireAdditive;
            public Dictionary<string, Material> GeneralModMats;
        }

        private sealed class PropBank
        {
            public GameObject PineA, PineB, DeadTree;
            public GameObject BoulderA, BoulderB;
            public GameObject Watchtower, Bridge;
            public GameObject TentRidge, TentRound;
            public GameObject ChevalDeFrise, Brazier;
            public GameObject SupplyCrate, SupplyBarrel, GrainSack, WeaponRack;
            public Mesh GrassClumpMesh;
            public Mesh RiverReedMesh;
            public Mesh BannerClothMesh;
            public Mesh StakeMesh;
        }

        [MenuItem("RiverMarch/1. Auto-Setup Mobile Battle Slice")]
        public static void SetupAll()
        {
            EnsureFolders();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GenerateSplatAndSoldierTextures();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            MobileTextureOptimizeSetup.ApplyAll();

            MaterialBank mats = BuildMaterials();
            PropBank props = ConfigureEnvironmentProps(mats);

            var generalPrefabs = new GameObject[3];
            string[] gens = GetGeneralNames();
            for (int i = 0; i < gens.Length; i++)
            {
                generalPrefabs[i] = ConfigureGeneral(gens[i], mats);
            }
            SoldierAssets soldierAssets = ConfigureSoldiers(mats);

            Mesh terrainMesh = BuildAndSaveTerrainMesh();
            Mesh waterMesh = BuildAndSaveCreekWaterMesh();
            VolumeProfile profile = CreateOrUpdateBattleVolumeProfile();

            CreateMobileBattleScene(mats, props, terrainMesh, waterMesh, profile, generalPrefabs, soldierAssets);
            if (BattleArtBuilder.Available) BattleArtBuilder.Apply();
            RiverMarchCampaignSetup.SetupCampaignAndScenes(generalPrefabs, soldierAssets.AllyPrefab);

            // Auto-setup isolated Low-Poly Dynamic Weather System inside MobileBattleSlice.unity
            var battleScene = EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            EditorApplication.ExecuteMenuItem("Tools/Weather System/Setup In Current Scene");
            EditorSceneManager.SaveScene(battleScene);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[RiverMarchSetup] Realistic Three Kingdoms battlefield rebuild complete!");
        }

        [MenuItem("RiverMarch/2. Setup & Capture GPU Verification Screenshots")]
        public static void SetupAndCapture()
        {
            SetupAll();
            CaptureVerificationScreenshots();
        }

        private static void EnsureFolders()
        {
            string[] dirs =
            {
                "Assets/Art/Materials",
                "Assets/Art/Environment",
                "Assets/Art/Environment/Textures",
                "Assets/Art/Environment/Meshes",
                "Assets/Art/Environment/Props",
                "Assets/Art/Soldiers/Textures",
                "Assets/Art/Soldiers/Modular",
                "Assets/Art/Soldiers/Meshes",
                "Assets/Prefabs/Generals",
                "Assets/Prefabs/Soldiers",
                "Assets/Scenes",
                "Assets/Settings",
            };
            foreach (string d in dirs) Directory.CreateDirectory(d);
        }

        private static Shader FindUrpLit() =>
            Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
            ?? Shader.Find("Standard");

        private static Material CreateOrLoadMat(string path, Shader shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            mat.enableInstancing = false; // SRP Batcher default (grass overrides to true)
            return mat;
        }

        private static Material CreateLitMat(
            string path,
            Color color,
            float metallic,
            float smoothness,
            float bumpScale = 1f,
            Texture2D baseMap = null,
            Texture2D normalMap = null,
            Texture2D metalSmoothMap = null,
            Texture2D aoMap = null,
            bool allowReflections = false,
            bool doubleSided = false)
        {
            var mat = CreateOrLoadMat(path, FindUrpLit());
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_WorkflowMode", 1f);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_EnvironmentReflections", allowReflections ? 1f : 0f);
            mat.SetFloat("_SpecularHighlights", smoothness > 0.08f ? 1f : 0f);
            mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
            if (mat.HasProperty("_ScreenSpaceReflections")) mat.SetFloat("_ScreenSpaceReflections", 0f);
            if (allowReflections) mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            else mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");

            mat.SetTexture("_BaseMap", baseMap);
            if (normalMap != null)
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }

            if (metalSmoothMap != null)
            {
                mat.SetTexture("_MetallicGlossMap", metalSmoothMap);
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
                mat.SetFloat("_Smoothness", 1f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (aoMap != null)
            {
                mat.SetTexture("_OcclusionMap", aoMap);
                mat.SetFloat("_OcclusionStrength", 0.85f);
                mat.EnableKeyword("_OCCLUSIONMAP");
            }
            else
            {
                mat.SetTexture("_OcclusionMap", null);
                mat.DisableKeyword("_OCCLUSIONMAP");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D ConfigTex(string path, bool isNormal, bool isSrgb, int maxSize, bool hasAlpha = false, bool mipCoverage = false, bool clamp = false, bool highQuality = false, float mipBias = 0f, int aniso = 8)
        {
            if (!File.Exists(path)) return null;
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = isSrgb;
                ti.maxTextureSize = maxSize;
                ti.anisoLevel = aniso;
                ti.filterMode = FilterMode.Trilinear;
                ti.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                ti.mipMapBias = mipBias;
                ti.textureCompression = highQuality ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
                ti.alphaSource = hasAlpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                ti.alphaIsTransparency = mipCoverage;
                ti.mipMapsPreserveCoverage = mipCoverage;
                ti.alphaTestReferenceValue = 0.36f;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D LoadCc0(string slot, string suffix, bool isNormal)
        {
            foreach (string ext in new[] { "jpg", "png" })
            {
                string p = $"Assets/Art/CC0/{slot}/{slot}_{suffix}.{ext}";
                if (File.Exists(p)) return ConfigTex(p, isNormal, !isNormal, 1024);
            }
            return null;
        }

        private static MaterialBank BuildMaterials()
        {
            Texture2D dirtD = LoadCc0("dirt_road", "diff", false);
            Texture2D dirtN = LoadCc0("dirt_road", "nor_gl", true);
            Texture2D grassD = LoadCc0("steppe_grass", "diff", false);
            Texture2D grassN = LoadCc0("steppe_grass", "nor_gl", true);
            Texture2D rockD = LoadCc0("cliff_rock", "diff", false);
            Texture2D rockN = LoadCc0("cliff_rock", "nor_gl", true);
            Texture2D pebD = LoadCc0("river_pebbles", "diff", false);
            Texture2D pebN = LoadCc0("river_pebbles", "nor_gl", true);
            Texture2D barkD = LoadCc0("pine_bark", "diff", false);
            Texture2D barkN = LoadCc0("pine_bark", "nor_gl", true);
            Texture2D woodD = LoadCc0("timber_wood", "diff", false);
            Texture2D woodN = LoadCc0("timber_wood", "nor_gl", true);
            Texture2D roofD = LoadCc0("roof_tiles", "diff", false);
            Texture2D roofN = LoadCc0("roof_tiles", "nor_gl", true);
            Texture2D tentN = LoadCc0("tent_canvas", "nor_gl", true);
            // CC0 character PBR textures (Poly Haven: forged_steel=metal_plate_02, worn_leather=brown_leather, woven_linen=fabric_pattern_07)
            Texture2D steelN = LoadCc0("forged_steel", "nor_gl", true);
            Texture2D leathD = LoadCc0("worn_leather", "diff", false);
            Texture2D leathN = LoadCc0("worn_leather", "nor_gl", true);
            Texture2D linenD = LoadCc0("woven_linen", "diff", false);
            Texture2D linenN = LoadCc0("woven_linen", "nor_gl", true);
            Texture2D poreN = ConfigTex("Assets/Art/Generals/SharedTextures/Skin_Pore_Normal.png", true, false, 512, clamp: false, highQuality: true, aniso: 12);
            Texture2D eyeBrownD = ConfigTex("Assets/Art/Generals/SharedTextures/Eye_DarkBrown.png", false, true, 512, clamp: true, highQuality: true, mipBias: -0.45f, aniso: 16);

            Texture2D splatTex = ConfigTex("Assets/Art/Environment/Textures/Battlefield_SplatMap.png", false, false, 1024, hasAlpha: true, clamp: true);
            Texture2D waterNorm = ConfigTex("Assets/Art/Environment/Textures/Water_RippleNormal.png", true, false, 512);
            Texture2D needleTex = ConfigTex("Assets/Art/Environment/Textures/PineNeedles_RGBA.png", false, true, 512, hasAlpha: true, mipCoverage: true, clamp: true);
            Texture2D softDot = ConfigTex("Assets/Art/Environment/Textures/SoftParticle.png", false, true, 128, hasAlpha: true, mipCoverage: true, clamp: true);

            Texture2D faceTex = ConfigTex("Assets/Art/Soldiers/Textures/Soldier_Face.png", false, true, 256);
            Texture2D lamAlb = ConfigTex("Assets/Art/Soldiers/Textures/Armor_Lamellar_Albedo.png", false, true, 256);
            Texture2D lamNrm = ConfigTex("Assets/Art/Soldiers/Textures/Armor_Lamellar_Normal.png", true, false, 256);
            Texture2D clothAlb = ConfigTex("Assets/Art/Soldiers/Textures/Cloth_Weave_Albedo.png", false, true, 256);
            Texture2D banAllyTex = ConfigTex("Assets/Art/Environment/Textures/Banner_Ally.png", false, true, 512, clamp: true);
            Texture2D banEnemyTex = ConfigTex("Assets/Art/Environment/Textures/Banner_Enemy.png", false, true, 512, clamp: true);
            Texture2D tentHanAlb = ConfigTex("Assets/Art/Environment/Textures/Tent_Han_Albedo.png", false, true, 1024, clamp: false);
            Texture2D tentWeiAlb = ConfigTex("Assets/Art/Environment/Textures/Tent_Wei_Albedo.png", false, true, 1024, clamp: false);
            Texture2D tentCmdNrm = ConfigTex("Assets/Art/Environment/Textures/Tent_Commander_Normal.png", true, false, 1024, clamp: false);
            Texture2D emberAlb = ConfigTex("Assets/Art/Environment/Textures/Ember_Cracked_Albedo.png", false, true, 256);
            Texture2D emberEmi = ConfigTex("Assets/Art/Environment/Textures/Ember_Cracked_Emission.png", false, true, 256);
            Texture2D leafTex = ConfigTex("Assets/Art/Environment/Textures/AutumnLeaf_RGBA.png", false, true, 128, hasAlpha: true, mipCoverage: true, clamp: true);

            var b = new MaterialBank
            {
                // Keep forged_steel normal for crisp micro-grain while using bright clean F0 albedo (metal_plate_02 diff is dark ~0.25 which crushed shadowed metallic blades to black!)
                Blade = CreateLitMat("Assets/Art/Materials/Weapon_Blade.mat", new Color(0.86f, 0.90f, 0.95f), 0.78f, 0.80f, 0.42f, null, steelN, allowReflections: true),
                Gold = CreateLitMat("Assets/Art/Materials/Weapon_Gold.mat", new Color(0.98f, 0.78f, 0.32f), 0.78f, 0.72f, 0.36f, null, steelN, allowReflections: true),
                Leather = CreateLitMat("Assets/Art/Materials/Weapon_Leather.mat", new Color(0.68f, 0.48f, 0.34f), 0.04f, 0.34f, 0.85f, leathD, leathN),
                LeatherDark = CreateLitMat("Assets/Art/Materials/Weapon_LeatherDark.mat", new Color(0.32f, 0.22f, 0.17f), 0.04f, 0.36f, 0.85f, leathD, leathN),
                Wood = CreateLitMat("Assets/Art/Materials/Weapon_Wood.mat", new Color(0.62f, 0.46f, 0.32f), 0.02f, 0.32f, 0.85f, woodD, woodN),
                Cream = CreateLitMat("Assets/Art/Materials/Weapon_Cream.mat", new Color(0.88f, 0.82f, 0.70f), 0.0f, 0.22f, 0.35f, linenD, linenN),
                Skin = CreateLitMat("Assets/Art/Materials/Soldier_Skin.mat", Color.white, 0.0f, 0.26f, baseMap: faceTex),
                SkinPoreNormal = poreN,
                ForgedSteelNormal = steelN,
                WornLeatherNormal = leathN,
                WovenLinenNormal = linenN,

                AllyCloth = CreateLitMat("Assets/Art/Materials/Soldier_Ally_Cloth.mat", new Color(0.14f, 0.44f, 0.40f), 0.0f, 0.14f, baseMap: clothAlb),
                AllyArmor = CreateLitMat("Assets/Art/Materials/Soldier_Ally_Armor.mat", new Color(0.84f, 0.72f, 0.56f), 0.52f, 0.56f, 1.0f, lamAlb, lamNrm, allowReflections: true),
                AllyShield = CreateLitMat("Assets/Art/Materials/Soldier_Ally_Shield.mat", new Color(0.34f, 0.56f, 0.48f), 0.06f, 0.24f, 0.9f, woodD, woodN),

                EnemyCloth = CreateLitMat("Assets/Art/Materials/Soldier_Enemy_Cloth.mat", new Color(0.62f, 0.14f, 0.11f), 0.0f, 0.14f, baseMap: clothAlb),
                EnemyArmor = CreateLitMat("Assets/Art/Materials/Soldier_Enemy_Armor.mat", new Color(0.62f, 0.66f, 0.74f), 0.55f, 0.60f, 1.0f, lamAlb, lamNrm, allowReflections: true),
                EnemyShield = CreateLitMat("Assets/Art/Materials/Soldier_Enemy_Shield.mat", new Color(0.58f, 0.22f, 0.17f), 0.08f, 0.24f, 0.9f, woodD, woodN),

                PineBark = CreateLitMat("Assets/Art/Materials/Env_PineBark.mat", new Color(0.76f, 0.68f, 0.60f), 0.0f, 0.12f, 1.2f, barkD, barkN),
                CliffRock = CreateLitMat("Assets/Art/Materials/Env_Rock.mat", new Color(0.70f, 0.69f, 0.68f), 0.02f, 0.18f, 1.25f, rockD, rockN),
                TimberWood = CreateLitMat("Assets/Art/Materials/Env_CampWood.mat", new Color(0.80f, 0.70f, 0.58f), 0.0f, 0.16f, 1.15f, woodD, woodN),
                RoofTiles = CreateLitMat("Assets/Art/Materials/Env_RoofTile.mat", new Color(0.46f, 0.48f, 0.52f), 0.05f, 0.24f, 1.25f, roofD, roofN),
                TentCanvas = CreateLitMat("Assets/Art/Materials/Env_TentCanvas.mat", new Color(0.74f, 0.68f, 0.56f), 0.0f, 0.08f, 1.05f, clothAlb, tentN, doubleSided: true),
                TentHan = CreateLitMat("Assets/Art/Materials/Env_TentHan.mat", Color.white, 0.0f, 0.10f, 1.25f, tentHanAlb, tentCmdNrm, doubleSided: true),
                TentWei = CreateLitMat("Assets/Art/Materials/Env_TentWei.mat", Color.white, 0.0f, 0.10f, 1.25f, tentWeiAlb, tentCmdNrm, doubleSided: true),
                TentCurtain = CreateLitMat("Assets/Art/Materials/Env_TentCurtain.mat", new Color(0.14f, 0.10f, 0.08f), 0.0f, 0.08f, 0.8f, clothAlb, tentN, doubleSided: true),
                DarkIron = CreateLitMat("Assets/Art/Materials/Env_DarkIron.mat", new Color(0.46f, 0.50f, 0.56f), 0.65f, 0.52f, 0.60f, null, steelN, allowReflections: true),
                Ember = CreateLitMat("Assets/Art/Materials/Env_Ember.mat", Color.white, 0.0f, 0.14f, baseMap: emberAlb),
            };
            b.Ember.EnableKeyword("_EMISSION");
            b.Ember.SetTexture("_EmissionMap", emberEmi);
            b.Ember.SetColor("_EmissionColor", new Color(3.4f, 1.35f, 0.32f, 1f));
            b.AllyArmor.SetTextureScale("_BaseMap", new Vector2(5f, 5f));
            b.AllyArmor.SetTextureScale("_BumpMap", new Vector2(5f, 5f));
            b.EnemyArmor.SetTextureScale("_BaseMap", new Vector2(5f, 5f));
            b.EnemyArmor.SetTextureScale("_BumpMap", new Vector2(5f, 5f));
            EditorUtility.SetDirty(b.Ember);
            EditorUtility.SetDirty(b.AllyArmor);
            EditorUtility.SetDirty(b.EnemyArmor);

            // Dedicated 3D eyeball shader material (dual cornea catchlight + upper-eyelid AO + lower iris bounce)
            Shader eyeSh = Shader.Find("RiverMarch/URP_CharacterEye") ?? FindUrpLit();
            b.CharEyeBrown = CreateOrLoadMat("Assets/Art/Materials/Char_Eye_Brown.mat", eyeSh);
            b.CharEyeBrown.enableInstancing = false;
            if (eyeBrownD != null) b.CharEyeBrown.SetTexture("_BaseMap", eyeBrownD);
            b.CharEyeBrown.SetColor("_BaseColor", new Color(1f, 0.98f, 0.96f, 1f));
            if (b.CharEyeBrown.HasProperty("_CorneaSmoothness")) b.CharEyeBrown.SetFloat("_CorneaSmoothness", 0.96f);
            if (b.CharEyeBrown.HasProperty("_CatchlightStrength")) b.CharEyeBrown.SetFloat("_CatchlightStrength", 1.25f);
            if (b.CharEyeBrown.HasProperty("_LidOcclusion")) b.CharEyeBrown.SetFloat("_LidOcclusion", 0.40f);
            if (b.CharEyeBrown.HasProperty("_IrisGlow")) b.CharEyeBrown.SetFloat("_IrisGlow", 0.24f);
            EditorUtility.SetDirty(b.CharEyeBrown);

            // Shared PBR materials for modular rigged general attachments (capes, skirts, tassets, hair, ribbons)
            b.GeneralModMats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            const string shTex = "Assets/Art/Generals/SharedTextures";
            Texture2D modClothN = ConfigTex($"{shTex}/Mod_Cloth_Normal.png", true, false, 512, clamp: true);
            Texture2D modLamN = ConfigTex($"{shTex}/Mod_Lamellar_Normal.png", true, false, 512, clamp: true);
            Texture2D modHairN = ConfigTex($"{shTex}/Mod_Hair_Normal.png", true, false, 512, clamp: true);
            void AddModMat(string key, float met, float smooth, float bump, Texture2D nrm, bool dbl)
            {
                Texture2D alb = ConfigTex($"{shTex}/{key}.png", false, true, 512, clamp: true);
                b.GeneralModMats[key] = CreateLitMat($"Assets/Art/Materials/{key}.mat", Color.white, met, smooth, bump, alb, nrm, allowReflections: met > 0.3f, doubleSided: dbl);
            }
            AddModMat("Mod_Cape_ShenHeng", 0.04f, 0.22f, 1.05f, modClothN, true);
            AddModMat("Mod_Apron_ShenHeng", 0.08f, 0.26f, 1.0f, modClothN, true);
            AddModMat("Mod_Apron_HanShuo", 0.08f, 0.26f, 1.0f, modClothN, true);
            AddModMat("Mod_Skirt_LuQingheng", 0.08f, 0.28f, 1.05f, modClothN, true);
            AddModMat("Mod_Sash_Ochre", 0.06f, 0.26f, 0.9f, modClothN, true);
            AddModMat("Mod_Ribbon_Teal", 0.08f, 0.32f, 0.85f, modClothN, true);
            AddModMat("Mod_Tasset_HanShuo", 0.56f, 0.54f, 1.25f, modLamN, true);
            AddModMat("Mod_Tasset_ShenHeng", 0.54f, 0.52f, 1.25f, modLamN, true);
            AddModMat("Mod_Tasset_LuLeather", 0.14f, 0.38f, 1.15f, modLamN, true);
            AddModMat("Mod_Hair_Raven", 0.04f, 0.46f, 0.95f, modHairN, false);
            AddModMat("Mod_Hair_Crimson", 0.04f, 0.40f, 0.95f, modHairN, false);

            // Unified single-atlas 1024x1024 PBR Soldier materials (HQ compression + crisp mip bias for sharper close-up faces/armor)
            Texture2D sAlb = ConfigTex("Assets/Art/Soldiers/Textures/Soldier_Atlas_Albedo.png", false, true, 1024, clamp: true, highQuality: true, mipBias: -0.35f, aniso: 12);
            Texture2D sNrm = ConfigTex("Assets/Art/Soldiers/Textures/Soldier_Atlas_Normal.png", true, false, 1024, clamp: true, highQuality: true, mipBias: -0.35f, aniso: 12);
            Texture2D sMsao = ConfigTex("Assets/Art/Soldiers/Textures/Soldier_Atlas_MSAO.png", false, false, 1024, hasAlpha: true, clamp: true);
            Texture2D sMask = ConfigTex("Assets/Art/Soldiers/Textures/Soldier_Atlas_Mask.png", false, false, 1024, hasAlpha: true, clamp: true);
            Shader sLitSh = Shader.Find("RiverMarch/URP_SoldierLit") ?? FindUrpLit();
            Shader sBatSh = Shader.Find("RiverMarch/URP_SoldierBAT") ?? sLitSh;

            Material MakeSoldierMat(string path, Color team, Color armor)
            {
                var m = CreateOrLoadMat(path, sLitSh);
                m.enableInstancing = false;
                m.SetTexture("_BaseMap", sAlb);
                m.SetTexture("_BumpMap", sNrm);
                m.SetTexture("_MSAOMap", sMsao);
                m.SetTexture("_MaskMap", sMask);
                m.SetColor("_TeamColor", team);
                m.SetColor("_ArmorColor", armor);
                m.SetColor("_DirtColor", new Color(0.24f, 0.19f, 0.13f, 1f));
                m.SetColor("_RimColor", new Color(0.98f, 0.84f, 0.58f, 0.30f));
                m.SetFloat("_RimPower", 3.1f);
                m.SetFloat("_BumpScale", 1.55f);
                m.SetFloat("_MudHeight", 0.54f);
                m.SetVector("_SoldierData", new Vector4(0f, 1f, 0f, 0.55f));
                EditorUtility.SetDirty(m);
                return m;
            }

            b.SoldierHan = MakeSoldierMat("Assets/Art/Materials/Soldier_Han_Atlas.mat", new Color(0.16f, 0.48f, 0.44f), new Color(0.96f, 0.88f, 0.72f));
            b.SoldierWei = MakeSoldierMat("Assets/Art/Materials/Soldier_Wei_Atlas.mat", new Color(0.64f, 0.16f, 0.13f), new Color(0.58f, 0.60f, 0.64f));
            b.SoldierWeiArcher = MakeSoldierMat("Assets/Art/Materials/Soldier_Wei_Archer_Atlas.mat", new Color(0.80f, 0.38f, 0.14f), new Color(0.82f, 0.72f, 0.58f));

            b.SoldierBat = CreateOrLoadMat("Assets/Art/Materials/Soldier_BAT_Atlas.mat", sBatSh);
            b.SoldierBat.enableInstancing = true;
            b.SoldierBat.SetTexture("_BaseMap", sAlb);
            b.SoldierBat.SetTexture("_BumpMap", sNrm);
            b.SoldierBat.SetTexture("_MSAOMap", sMsao);
            b.SoldierBat.SetTexture("_MaskMap", sMask);
            b.SoldierBat.SetColor("_DirtColor", new Color(0.24f, 0.19f, 0.13f, 1f));
            b.SoldierBat.SetColor("_RimColor", new Color(0.98f, 0.84f, 0.58f, 0.30f));
            b.SoldierBat.SetFloat("_RimPower", 3.1f);
            b.SoldierBat.SetFloat("_BumpScale", 1.25f);
            b.SoldierBat.SetFloat("_MudHeight", 0.54f);
            EditorUtility.SetDirty(b.SoldierBat);

            // 4-Layer Real 2K PBR Triplanar/Splatmap Terrain (prefer newly staged PBR Material Bundle Vol1 textures)
            const string pbrTerrDir = "Assets/ThirdParty/PBRTerrain";
            void EnsureTerrainNormal(string rel)
            {
                var ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                if (ti != null && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.SaveAndReimport();
                }
            }
            EnsureTerrainNormal($"{pbrTerrDir}/Grass_Normal.png");
            EnsureTerrainNormal($"{pbrTerrDir}/Dirt_Normal.png");
            EnsureTerrainNormal($"{pbrTerrDir}/Rock_Normal.png");
            EnsureTerrainNormal($"{pbrTerrDir}/Road_Normal.png");

            Texture2D pGrassD = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Grass_Albedo.png");
            Texture2D pGrassN = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Grass_Normal.png");
            Texture2D pDirtD = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Dirt_Albedo.png");
            Texture2D pDirtN = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Dirt_Normal.png");
            Texture2D pRockD = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Rock_Albedo.png");
            Texture2D pRockN = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Rock_Normal.png");
            Texture2D pRoadD = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Road_Albedo.png");
            Texture2D pRoadN = AssetDatabase.LoadAssetAtPath<Texture2D>($"{pbrTerrDir}/Road_Normal.png");

            Shader terrSh = Shader.Find("RiverMarch/URP_BattlefieldTerrain") ?? FindUrpLit();
            b.Terrain = CreateOrLoadMat("Assets/Art/Materials/Env_BattlefieldTerrain.mat", terrSh);
            b.Terrain.SetTexture("_SplatMap", splatTex);
            b.Terrain.SetFloat("_WorldSize", BattleTerrainHeight.WorldSize);
            b.Terrain.SetFloat("_WaterLevel", BattleTerrainHeight.WaterLevel);
            b.Terrain.SetTexture("_DirtAlbedo", pDirtD != null ? pDirtD : dirtD);
            b.Terrain.SetTexture("_DirtNormal", pDirtN != null ? pDirtN : dirtN);
            b.Terrain.SetColor("_DirtTint", new Color(0.84f, 0.76f, 0.64f));
            b.Terrain.SetFloat("_DirtTile", 0.24f);
            b.Terrain.SetTexture("_GrassAlbedo", pGrassD != null ? pGrassD : grassD);
            b.Terrain.SetTexture("_GrassNormal", pGrassN != null ? pGrassN : grassN);
            b.Terrain.SetColor("_GrassTint", new Color(0.72f, 0.74f, 0.56f));
            b.Terrain.SetFloat("_GrassTile", 0.18f);
            b.Terrain.SetTexture("_RockAlbedo", pRockD != null ? pRockD : rockD);
            b.Terrain.SetTexture("_RockNormal", pRockN != null ? pRockN : rockN);
            b.Terrain.SetColor("_RockTint", new Color(0.78f, 0.74f, 0.68f));
            b.Terrain.SetFloat("_RockTile", 0.095f);
            b.Terrain.SetTexture("_PebbleAlbedo", pRoadD != null ? pRoadD : pebD);
            b.Terrain.SetTexture("_PebbleNormal", pRoadN != null ? pRoadN : pebN);
            b.Terrain.SetColor("_PebbleTint", new Color(0.72f, 0.68f, 0.60f));
            b.Terrain.SetFloat("_PebbleTile", 0.28f);
            b.Terrain.SetFloat("_BumpScale", 1.45f);
            EditorUtility.SetDirty(b.Terrain);

            // Shallow Sparkling Creek Water
            Shader waterSh = Shader.Find("RiverMarch/URP_ShallowWater") ?? FindUrpLit();
            b.Water = CreateOrLoadMat("Assets/Art/Materials/Env_ShallowWater.mat", waterSh);
            b.Water.SetTexture("_NormalMap", waterNorm);
            b.Water.SetColor("_ShallowColor", new Color(.38f, .64f, .56f, .52f));
            b.Water.SetColor("_DeepColor", new Color(.13f, .39f, .43f, .84f));
            b.Water.SetFloat("_WaveSpeed", 0.055f);
            b.Water.SetFloat("_WaveScale", 0.40f);
            b.Water.SetFloat("_BumpStrength", .55f);
            EditorUtility.SetDirty(b.Water);

            // GPU-Instanced Swaying Wild Steppe Grass (grounded olive-moss & dry autumn straw!)
            Shader grassSh = Shader.Find("RiverMarch/URP_WindGrass") ?? FindUrpLit();
            b.WindGrass = CreateOrLoadMat("Assets/Art/Materials/Env_WindGrass.mat", grassSh);
            b.WindGrass.enableInstancing = true;
            b.WindGrass.SetColor("_BaseColor", new Color(0.14f, 0.21f, 0.09f, 1f));
            b.WindGrass.SetColor("_TipColor", new Color(0.28f, 0.36f, 0.16f, 1f));
            b.WindGrass.SetColor("_DryTipColor", new Color(0.48f, 0.43f, 0.24f, 1f));
            b.WindGrass.SetFloat("_FadeStart", 55f);
            b.WindGrass.SetFloat("_FadeEnd", 130f);
            EditorUtility.SetDirty(b.WindGrass);

            b.RiverReedMat = CreateOrLoadMat("Assets/Art/Materials/Env_RiverReeds.mat", grassSh);
            b.RiverReedMat.enableInstancing = true;
            b.RiverReedMat.SetColor("_BaseColor", new Color(.22f, .34f, .20f, 1f));
            b.RiverReedMat.SetColor("_TipColor", new Color(.50f, .57f, .35f, 1f));
            b.RiverReedMat.SetColor("_DryTipColor", new Color(.70f, .61f, .40f, 1f));
            b.RiverReedMat.SetFloat("_WindStrength", 0.32f);
            b.RiverReedMat.SetFloat("_WindSpeed", 1.55f);
            b.RiverReedMat.SetFloat("_FadeStart", 60f);
            b.RiverReedMat.SetFloat("_FadeEnd", 125f);
            EditorUtility.SetDirty(b.RiverReedMat);

            // Alpha-Cutout Subsurface-Lit Chinese Pine Needle Boughs (per-tree ink-pine / autumn bronze variety!)
            Shader pineSh = Shader.Find("RiverMarch/URP_PineFoliage") ?? FindUrpLit();
            b.PineNeedles = CreateOrLoadMat("Assets/Art/Materials/Env_PineNeedles.mat", pineSh);
            b.PineNeedles.SetTexture("_BaseMap", needleTex);
            b.PineNeedles.SetColor("_BaseColor", new Color(0.76f, 0.86f, 0.62f, 1f));
            b.PineNeedles.SetColor("_AutumnColor", new Color(0.98f, 0.72f, 0.34f, 1f));
            b.PineNeedles.SetColor("_SubsurfaceColor", new Color(1.10f, 0.86f, 0.36f, 1f));
            b.PineNeedles.SetFloat("_Cutoff", 0.36f);
            EditorUtility.SetDirty(b.PineNeedles);

            // GPU Wind-Fluttering Calligraphy War Banners
            Shader banSh = Shader.Find("RiverMarch/URP_WindBanner") ?? FindUrpLit();
            b.BannerAlly = CreateOrLoadMat("Assets/Art/Materials/Env_BannerAlly.mat", banSh);
            b.BannerAlly.SetTexture("_BaseMap", banAllyTex);
            b.BannerAlly.SetColor("_BaseColor", Color.white);
            EditorUtility.SetDirty(b.BannerAlly);

            b.BannerEnemy = CreateOrLoadMat("Assets/Art/Materials/Env_BannerEnemy.mat", banSh);
            b.BannerEnemy.SetTexture("_BaseMap", banEnemyTex);
            b.BannerEnemy.SetColor("_BaseColor", Color.white);
            EditorUtility.SetDirty(b.BannerEnemy);

            // Blade trail & soft atmospheric/smoke/fire particle
            Shader partSh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            b.BladeTrail = CreateOrLoadMat("Assets/Art/Materials/FX_BladeTrail.mat", partSh);
            b.BladeTrail.SetColor("_BaseColor", new Color(1f, 0.86f, 0.45f, 0.85f));
            b.BladeTrail.SetFloat("_Surface", 1f);
            b.BladeTrail.SetFloat("_Blend", 0f);
            b.BladeTrail.renderQueue = 3000;
            EditorUtility.SetDirty(b.BladeTrail);

            // Persist VFX_SlashArc material in Resources so RiverMarch/URP_SlashArc is never stripped in mobile builds
            Shader slashSh = Shader.Find("RiverMarch/URP_SlashArc");
            if (slashSh != null)
            {
                if (!Directory.Exists("Assets/Resources")) Directory.CreateDirectory("Assets/Resources");
                Material slashMat = CreateOrLoadMat("Assets/Resources/VFX_SlashArc.mat", slashSh);
                slashMat.enableInstancing = false;
                EditorUtility.SetDirty(slashMat);
            }

            b.SoftParticle = CreateOrLoadMat("Assets/Art/Materials/FX_SoftParticle.mat", partSh);
            b.SoftParticle.SetTexture("_BaseMap", softDot);
            b.SoftParticle.SetColor("_BaseColor", Color.white);
            b.SoftParticle.SetFloat("_Surface", 1f);
            b.SoftParticle.SetFloat("_Blend", 0f);
            b.SoftParticle.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            b.SoftParticle.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            b.SoftParticle.SetFloat("_ZWrite", 0f);
            b.SoftParticle.renderQueue = 3050;
            b.SoftParticle.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(b.SoftParticle);

            // Vivid Additive glowing fire flame material for war braziers
            b.FireAdditive = CreateOrLoadMat("Assets/Art/Materials/FX_FireAdditive.mat", partSh);
            b.FireAdditive.SetTexture("_BaseMap", softDot);
            b.FireAdditive.SetColor("_BaseColor", Color.white);
            b.FireAdditive.SetFloat("_Surface", 1f);
            b.FireAdditive.SetFloat("_Blend", 2f); // Additive
            b.FireAdditive.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            b.FireAdditive.SetFloat("_DstBlend", (float)BlendMode.One);
            b.FireAdditive.SetFloat("_ZWrite", 0f);
            b.FireAdditive.renderQueue = 3060;
            b.FireAdditive.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(b.FireAdditive);

            b.AutumnLeafMat = CreateOrLoadMat("Assets/Art/Materials/FX_AutumnLeaf.mat", partSh);
            b.AutumnLeafMat.SetTexture("_BaseMap", leafTex != null ? leafTex : softDot);
            b.AutumnLeafMat.SetColor("_BaseColor", Color.white);
            b.AutumnLeafMat.SetFloat("_Surface", 1f);
            b.AutumnLeafMat.SetFloat("_Blend", 0f);
            b.AutumnLeafMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            b.AutumnLeafMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            b.AutumnLeafMat.SetFloat("_ZWrite", 0f);
            b.AutumnLeafMat.renderQueue = 3055;
            b.AutumnLeafMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(b.AutumnLeafMat);

            // Safe 2K ACES-tonemapped Panoramic Skybox PNG (FP16-safe, zero 159K HDR sun overflow!)
            const string skyMatPath = "Assets/Art/Environment/ThreeKingdoms_Sky.mat";
            Texture2D skyTex = ConfigTex("Assets/Art/CC0/Sky/BattleSky_2k_Safe.png", false, true, 2048, hasAlpha: false, mipCoverage: false, clamp: false);
            if (skyTex != null)
            {
                var ti = AssetImporter.GetAtPath("Assets/Art/CC0/Sky/BattleSky_2k_Safe.png") as TextureImporter;
                if (ti != null)
                {
                    ti.wrapModeU = TextureWrapMode.Repeat;
                    ti.wrapModeV = TextureWrapMode.Clamp;
                    ti.SaveAndReimport();
                }
            }
            Shader panoSh = Shader.Find("Skybox/Panoramic");
            if (skyTex != null && panoSh != null)
            {
                b.Skybox = CreateOrLoadMat(skyMatPath, panoSh);
                b.Skybox.SetTexture("_MainTex", skyTex);
                b.Skybox.SetFloat("_Mapping", 1f); // Latitude-Longitude
                b.Skybox.EnableKeyword("_MAPPING_LATITUDE_LONGITUDE_LAYOUT");
                b.Skybox.SetFloat("_ImageType", 0f); // 360
                b.Skybox.SetFloat("_Exposure", 1.15f);
                b.Skybox.SetFloat("_Rotation", 195f);
                b.Skybox.SetColor("_Tint", new Color(0.54f, 0.50f, 0.44f, 1f)); // Neutral 0.5x2 = 1.0 with slight golden warmth
                EditorUtility.SetDirty(b.Skybox);
            }
            else
            {
                b.Skybox = CreateOrLoadMat(skyMatPath, Shader.Find("Skybox/Procedural"));
            }

            return b;
        }

        private static PropBank ConfigureEnvironmentProps(MaterialBank mats)
        {
            GameObject ImportProp(string file)
            {
                string path = $"Assets/Art/Environment/Props/{file}";
                if (!File.Exists(path)) return null;
                var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi != null)
                {
                    mi.importAnimation = false;
                    mi.importCameras = false;
                    mi.importLights = false;
                    mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_PineBark"), mats.PineBark);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_PineNeedles"), mats.PineNeedles);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_CliffRock"), mats.CliffRock);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_TimberWood"), mats.TimberWood);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_RoofTiles"), mats.RoofTiles);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_TentCanvas"), mats.TentCanvas);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_CommanderTent"), mats.TentWei);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_TentCurtain"), mats.TentCurtain);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_Gold"), mats.Gold);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_DarkIron"), mats.DarkIron);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_Ember"), mats.Ember);
                    mi.SaveAndReimport();
                }
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            var bank = new PropBank
            {
                PineA = ImportProp("PineTree_A.fbx"),
                PineB = ImportProp("PineTree_B.fbx"),
                DeadTree = ImportProp("DeadTree.fbx"),
                BoulderA = ImportProp("Boulder_A.fbx"),
                BoulderB = ImportProp("Boulder_B.fbx"),
                Watchtower = ImportProp("Watchtower.fbx"),
                Bridge = ImportProp("TimberBridge.fbx"),
                TentRidge = ImportProp("MilitaryTent_Ridge.fbx"),
                TentRound = ImportProp("MilitaryTent_Round.fbx"),
                ChevalDeFrise = ImportProp("ChevalDeFrise.fbx"),
                Brazier = ImportProp("FireBrazier.fbx"),
                SupplyCrate = ImportProp("SupplyCrate.fbx"),
                SupplyBarrel = ImportProp("SupplyBarrel.fbx"),
                GrainSack = ImportProp("GrainSack.fbx"),
                WeaponRack = ImportProp("WeaponRack.fbx"),
                BannerClothMesh = SaveMeshAsset(BuildBannerPlaneMesh(), "Assets/Art/Environment/Meshes/BannerCloth.asset"),
                StakeMesh = SaveMeshAsset(BuildSharpenedStakeMesh(), "Assets/Art/Environment/Meshes/PalisadeStake.asset"),
            };

            GameObject grassGo = ImportProp("GrassClump.fbx");
            if (grassGo != null)
            {
                var mf = grassGo.GetComponentInChildren<MeshFilter>();
                if (mf != null) bank.GrassClumpMesh = mf.sharedMesh;
            }
            GameObject reedGo = ImportProp("RiverReedClump.fbx");
            if (reedGo != null)
            {
                var mf = reedGo.GetComponentInChildren<MeshFilter>();
                if (mf != null) bank.RiverReedMesh = mf.sharedMesh;
            }
            return bank;
        }

        private static VolumeProfile CreateOrUpdateBattleVolumeProfile()
        {
            return RiverMarchAAARenderPipeline.CreateOrUpdateAAAProfile("Assets/Settings/RiverMarchBattleProfile.asset");
        }

        private static void GenerateSplatAndSoldierTextures()
        {
            // 1. 1024x1024 RGBA Terrain SplatMap (R=DirtRoad/Arena, G=SteppeGrass, B=CliffRock, A=RiverPebbles)
            const int sw = 1024;
            float ws = BattleTerrainHeight.WorldSize;
            var splat = new Texture2D(sw, sw, TextureFormat.RGBA32, false);
            var spx = new Color[sw * sw];
            for (int y = 0; y < sw; y++)
            {
                float wz = (y / (float)(sw - 1) - 0.5f) * ws;
                for (int x = 0; x < sw; x++)
                {
                    float wx = (x / (float)(sw - 1) - 0.5f) * ws;
                    float h = BattleTerrainHeight.SampleGroundHeight(wx, wz);
                    Vector3 n = BattleTerrainHeight.SampleNormal(wx, wz);
                    float slope = 1f - n.y;
                    float n1 = Mathf.PerlinNoise(wx * 0.08f + 11.2f, wz * 0.08f + 7.4f);
                    float n2 = Mathf.PerlinNoise(wx * 0.28f + 33.1f, wz * 0.28f + 19.8f);

                    float roadDist = BattleTerrainHeight.SampleRoadDistance(wx, wz);
                    float wDirt = 1f - BattleTerrainHeight.SmoothStep(3.0f, 7.6f, roadDist + (n2 - 0.5f) * 2.4f);
                    // Trampled earth patches at forward camps, rear main camps (z=+-105), and east/west flank outposts (x=+-118)
                    float campS = 1f - BattleTerrainHeight.SmoothStep(8f, 20f, new Vector2(wx * 0.6f, wz + 19f).magnitude + (n1 - 0.5f) * 6f);
                    float campN = 1f - BattleTerrainHeight.SmoothStep(8f, 21f, new Vector2(wx * 0.6f, wz - 17f).magnitude + (n1 - 0.5f) * 6f);
                    float mainS = 1f - BattleTerrainHeight.SmoothStep(24f, 52f, new Vector2(wx * 0.72f, wz + 106f).magnitude + (n1 - 0.5f) * 10f);
                    float mainN = 1f - BattleTerrainHeight.SmoothStep(28f, 58f, new Vector2(wx * 0.72f, wz - 110f).magnitude + (n1 - 0.5f) * 10f);
                    float flankW = 1f - BattleTerrainHeight.SmoothStep(16f, 38f, new Vector2(wx + 118f, wz - 14f).magnitude + (n1 - 0.5f) * 8f);
                    float flankE = 1f - BattleTerrainHeight.SmoothStep(16f, 38f, new Vector2(wx - 120f, wz + 18f).magnitude + (n1 - 0.5f) * 8f);
                    float camps = Mathf.Max(Mathf.Max(campS, campN), Mathf.Max(Mathf.Max(mainS, mainN), Mathf.Max(flankW, flankE)));
                    wDirt = Mathf.Max(wDirt, camps * 0.68f);

                    float creekSd = BattleTerrainHeight.SampleCreekSignedDist(wx, wz);
                    float wPebble = (1f - BattleTerrainHeight.SmoothStep(-0.4f, 2.8f, creekSd + (n2 - 0.5f) * 1.4f)) * (1f - BattleTerrainHeight.SmoothStep(185f, 285f, Mathf.Abs(wx)));

                    float wRock = BattleTerrainHeight.SmoothStep(0.08f, 0.26f, slope + (n1 - 0.5f) * 0.09f + Mathf.Max(0f, h - 10f) * 0.015f);
                    // A road crossing the water should expose the riverbed, not paint a strip over it.
                    wDirt *= (1f - wPebble) * (1f - wRock);
                    wRock *= 1f - wPebble;
                    float wGrass = Mathf.Clamp01(1f - wDirt - wRock - wPebble);

                    float sum = Mathf.Max(0.0001f, wDirt + wGrass + wRock + wPebble);
                    spx[y * sw + x] = new Color(wDirt / sum, wGrass / sum, wRock / sum, wPebble / sum);
                }
            }
            splat.SetPixels(spx);
            splat.Apply();
            File.WriteAllBytes("Assets/Art/Environment/Textures/Battlefield_SplatMap.png", splat.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(splat);

            // 2. 512x512 Seamless Water Ripple Normal Map
            const int nw = 512;
            var wh = new float[nw * nw];
            for (int y = 0; y < nw; y++)
            {
                float v = y / (float)nw;
                for (int x = 0; x < nw; x++)
                {
                    float u = x / (float)nw;
                    wh[y * nw + x] =
                        TileValueNoise(u, v, 6) * 0.45f +
                        TileValueNoise(u, v, 14) * 0.30f +
                        TileValueNoise(u, v, 32) * 0.17f +
                        TileValueNoise(u, v, 64) * 0.08f;
                }
            }
            WriteNormalMapFromHeights(wh, nw, nw, 2.6f, "Assets/Art/Environment/Textures/Water_RippleNormal.png");

            // 3. 128x128 Soft radial particle texture (for flames, smoke, drifting dust motes)
            const int ps = 128;
            var ptex = new Texture2D(ps, ps, TextureFormat.RGBA32, false);
            var ppx = new Color[ps * ps];
            for (int y = 0; y < ps; y++)
            {
                float dy = (y / (float)(ps - 1)) * 2f - 1f;
                for (int x = 0; x < ps; x++)
                {
                    float dx = (x / (float)(ps - 1)) * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    ppx[y * ps + x] = new Color(1f, 1f, 1f, a);
                }
            }
            ptex.SetPixels(ppx);
            ptex.Apply();
            File.WriteAllBytes("Assets/Art/Environment/Textures/SoftParticle.png", ptex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(ptex);
        }

        private static float Hash2D(int x, int y, int period)
        {
            int px = ((x % period) + period) % period;
            int py = ((y % period) + period) % period;
            uint h = (uint)(px * 374761393 + py * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
        }

        private static float TileValueNoise(float u, float v, int period)
        {
            float fx = u * period; float fy = v * period;
            int ix = Mathf.FloorToInt(fx); int iy = Mathf.FloorToInt(fy);
            float tx = fx - ix; float ty = fy - iy;
            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
            return Mathf.Lerp(Mathf.Lerp(Hash2D(ix, iy, period), Hash2D(ix + 1, iy, period), tx),
                              Mathf.Lerp(Hash2D(ix, iy + 1, period), Hash2D(ix + 1, iy + 1, period), tx), ty);
        }

        private static void WriteNormalMapFromHeights(float[] heights, int w, int h, float strength, string path)
        {
            var norm = new Texture2D(w, h, TextureFormat.RGB24, false);
            var npx = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h; int yp = (y + 1) % h;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w; int xp = (x + 1) % w;
                    float dx = (heights[y * w + xp] - heights[y * w + xm]) * strength;
                    float dy = (heights[yp * w + x] - heights[ym * w + x]) * strength;
                    Vector3 v = new Vector3(-dx, -dy, 1f).normalized;
                    npx[y * w + x] = new Color(v.x * 0.5f + 0.5f, v.y * 0.5f + 0.5f, v.z * 0.5f + 0.5f);
                }
            }
            norm.SetPixels(npx); norm.Apply();
            File.WriteAllBytes(path, norm.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(norm);
        }

        internal static Mesh SaveMeshAsset(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Mesh BuildAndSaveTerrainMesh()
        {
            const int res = 220;
            float size = BattleTerrainHeight.WorldSize;
            var verts = new Vector3[(res + 1) * (res + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[res * res * 6];
            int vi = 0;
            for (int z = 0; z <= res; z++)
            {
                float v = z / (float)res;
                float wz = (v - 0.5f) * size;
                for (int x = 0; x <= res; x++)
                {
                    float u = x / (float)res;
                    float wx = (u - 0.5f) * size;
                    verts[vi] = new Vector3(wx, BattleTerrainHeight.SampleGroundHeight(wx, wz), wz);
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }
            int ti = 0, stride = res + 1;
            for (int z = 0; z < res; z++)
            {
                for (int x = 0; x < res; x++)
                {
                    int i0 = z * stride + x;
                    tris[ti++] = i0; tris[ti++] = i0 + stride; tris[ti++] = i0 + 1;
                    tris[ti++] = i0 + 1; tris[ti++] = i0 + stride; tris[ti++] = i0 + stride + 1;
                }
            }
            var m = new Mesh { name = "BattlefieldTerrain", indexFormat = IndexFormat.UInt32, vertices = verts, uv = uvs, triangles = tris };
            m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            return SaveMeshAsset(m, "Assets/Art/Environment/BattlefieldTerrain.asset");
        }

        private static Mesh BuildAndSaveCreekWaterMesh()
        {
            const int nx = 160;
            const int nz = 12;
            const float halfX = 280f;
            var verts = new Vector3[(nx + 1) * (nz + 1)];
            var cols = new Color[verts.Length];
            var uvs = new Vector2[verts.Length];
            var tris = new int[nx * nz * 6];
            int vi = 0;
            for (int iz = 0; iz <= nz; iz++)
            {
                float vz = (iz / (float)nz) * 2f - 1f; // -1..1 across creek width
                for (int ix = 0; ix <= nx; ix++)
                {
                    float ux = ix / (float)nx;
                    float wx = (ux - 0.5f) * halfX * 2f;
                    float cz = BattleTerrainHeight.SampleCreekCenterZ(wx);
                    float hw = BattleTerrainHeight.SampleCreekHalfWidth(wx) + 2.2f;
                    float wz = cz + vz * hw;
                    float bedY = BattleTerrainHeight.SampleGroundHeight(wx, wz);
                    float depth = Mathf.Clamp01((BattleTerrainHeight.WaterLevel - bedY) / 0.34f);
                    verts[vi] = new Vector3(wx, BattleTerrainHeight.WaterLevel, wz);
                    cols[vi] = new Color(depth, depth, depth, 1f);
                    uvs[vi] = new Vector2(ux * 36f, iz / (float)nz);
                    vi++;
                }
            }
            int ti = 0, stride = nx + 1;
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    int i0 = iz * stride + ix;
                    tris[ti++] = i0; tris[ti++] = i0 + stride; tris[ti++] = i0 + 1;
                    tris[ti++] = i0 + 1; tris[ti++] = i0 + stride; tris[ti++] = i0 + stride + 1;
                }
            }
            var m = new Mesh { name = "CreekWater", vertices = verts, colors = cols, uv = uvs, triangles = tris };
            m.RecalculateNormals(); m.RecalculateBounds();
            return SaveMeshAsset(m, "Assets/Art/Environment/Meshes/CreekWater.asset");
        }

        private static Mesh BuildBannerPlaneMesh()
        {
            const int nx = 4, ny = 10;
            var verts = new Vector3[(nx + 1) * (ny + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[nx * ny * 6];
            int vi = 0;
            for (int y = 0; y <= ny; y++)
            {
                float v = y / (float)ny;
                for (int x = 0; x <= nx; x++)
                {
                    float u = x / (float)nx;
                    verts[vi] = new Vector3((u - 0.5f) * 1.18f, (v - 0.5f) * 2.95f, 0f);
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }
            int ti = 0, stride = nx + 1;
            for (int y = 0; y < ny; y++)
            {
                for (int x = 0; x < nx; x++)
                {
                    int i0 = y * stride + x;
                    tris[ti++] = i0; tris[ti++] = i0 + stride; tris[ti++] = i0 + 1;
                    tris[ti++] = i0 + 1; tris[ti++] = i0 + stride; tris[ti++] = i0 + stride + 1;
                }
            }
            var m = new Mesh { name = "BannerCloth", vertices = verts, uv = uvs, triangles = tris };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildSharpenedStakeMesh()
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            const int segs = 6; const float r = 0.16f;
            for (int i = 0; i <= segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r)); uvs.Add(new Vector2(i / (float)segs, 0f));
            }
            for (int i = 0; i <= segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * r * 0.86f, 2.35f, Mathf.Sin(a) * r * 0.86f)); uvs.Add(new Vector2(i / (float)segs, 1.8f));
            }
            int tip = verts.Count; verts.Add(new Vector3(0f, 3.05f, 0f)); uvs.Add(new Vector2(0.5f, 2.4f));
            int stride = segs + 1;
            for (int i = 0; i < segs; i++)
            {
                tris.Add(i); tris.Add(stride + i); tris.Add(i + 1);
                tris.Add(i + 1); tris.Add(stride + i); tris.Add(stride + i + 1);
                tris.Add(stride + i); tris.Add(tip); tris.Add(stride + i + 1);
            }
            var m = new Mesh { name = "PalisadeStake", vertices = verts.ToArray(), uv = uvs.ToArray(), triangles = tris.ToArray() };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        [Serializable]
        private struct ClipManifestEntry
        {
            public string name;
            public int first;
            public int last;
            public bool loop;
            public float speed;
        }

        [Serializable]
        private struct ClipManifestFile
        {
            public string general;
            public int fps;
            public int totalFrames;
            public ClipManifestEntry[] clips;
        }

        private static ClipDef[] TryLoadClipManifest(string fbxPath, out Dictionary<string, float> speedOverrides)
        {
            speedOverrides = null;
            if (string.IsNullOrEmpty(fbxPath)) return null;
            string jsonPath = Path.ChangeExtension(fbxPath, null) + "_clips.json";
            if (!File.Exists(jsonPath)) return null;
            try
            {
                var data = JsonUtility.FromJson<ClipManifestFile>(File.ReadAllText(jsonPath));
                if (data.clips == null || data.clips.Length == 0) return null;
                var defs = new ClipDef[data.clips.Length];
                speedOverrides = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < data.clips.Length; i++)
                {
                    var e = data.clips[i];
                    defs[i] = new ClipDef(e.name, e.first, e.last, e.loop);
                    if (e.speed > 0.05f) speedOverrides[e.name] = e.speed;
                }
                return defs;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Mocap] Failed to parse {jsonPath}: {ex.Message}");
                return null;
            }
        }

        private static void SliceFbxClipsWithRealTakeName(ModelImporter mi, string label, bool includeSoldierClips = false, bool includeGeneralBow = false)
        {
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.optimizeGameObjects = false;
            mi.importAnimation = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;

            ModelImporterClipAnimation[] defaults = mi.defaultClipAnimations;
            string takeName = (defaults != null && defaults.Length > 0 && !string.IsNullOrEmpty(defaults[0].takeName))
                ? defaults[0].takeName
                : (defaults != null && defaults.Length > 0 ? defaults[0].name : "");
            float frameOffset = (defaults != null && defaults.Length > 0) ? defaults[0].firstFrame : 0f;
            float maxFrame = (defaults != null && defaults.Length > 0) ? defaults[0].lastFrame : 210f;

            ClipDef[] manifestDefs = (!includeSoldierClips && includeGeneralBow) ? TryLoadClipManifest(mi.assetPath, out _) : null;
            ClipDef[] defs = manifestDefs ?? (includeSoldierClips ? GetSoldierClips() : (includeGeneralBow && maxFrame >= 190f ? GetGeneralClips() : GetClips()));
            if (manifestDefs != null)
                Debug.Log($"[Mocap] {label}: slicing {defs.Length} curated clips from manifest (maxFrame={maxFrame:F0}, offset={frameOffset:F0})");
            var clips = new ModelImporterClipAnimation[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                clips[i] = new ModelImporterClipAnimation
                {
                    name = defs[i].Name,
                    takeName = takeName,
                    firstFrame = Mathf.Min(maxFrame - 1f, defs[i].First + frameOffset),
                    lastFrame = Mathf.Min(maxFrame, defs[i].Last + frameOffset),
                    loopTime = defs[i].Loop,
                    loopPose = defs[i].Loop,
                    keepOriginalOrientation = true,
                    keepOriginalPositionY = true,
                    keepOriginalPositionXZ = true,
                };
            }
            mi.clipAnimations = clips;
        }

        private static AnimatorController BuildAnimatorController(string fbxPath, string controllerPath, bool includeSoldierClips = false, bool includeGeneralBow = false)
        {
            var clipMap = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    clipMap[clip.name] = clip;
            }
            if (File.Exists(controllerPath)) AssetDatabase.DeleteAsset(controllerPath);
            AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
            AnimatorState idleState = null;
            Dictionary<string, float> speedOverrides = null;
            ClipDef[] manifestDefs = (!includeSoldierClips && includeGeneralBow) ? TryLoadClipManifest(fbxPath, out speedOverrides) : null;
            ClipDef[] defs = manifestDefs ?? (includeSoldierClips ? GetSoldierClips() : (includeGeneralBow ? GetGeneralClips() : GetClips()));
            for (int i = 0; i < defs.Length; i++)
            {
                if (!clipMap.TryGetValue(defs[i].Name, out AnimationClip clip)) continue;
                AnimatorState st = sm.AddState(defs[i].Name, new Vector3(260f * (i % 4), 70f * (i / 4), 0f));
                st.motion = clip;
                if (speedOverrides != null && speedOverrides.TryGetValue(defs[i].Name, out float sp))
                    st.speed = sp;
                else
                    st.speed = (defs[i].Name == "right" || defs[i].Name == "left" || defs[i].Name == "up" || defs[i].Name == "down") ? 1.05f : 1.0f;
                if (defs[i].Name == "idle") idleState = st;
            }
            if (idleState != null) sm.defaultState = idleState;
            EditorUtility.SetDirty(ctrl);
            return ctrl;
        }

        private static Material ResolveSlotMat(string slotName, Material primaryBodyMat, MaterialBank mats, bool isEnemySoldier = false, Material headMat = null)
        {
            string raw = slotName ?? "";
            if (mats.CharEyeBrown != null && (raw.IndexOf("char_eye", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("_eye", StringComparison.OrdinalIgnoreCase) >= 0))
                return mats.CharEyeBrown;
            if (headMat != null && raw.IndexOf("_head", StringComparison.OrdinalIgnoreCase) >= 0)
                return headMat;
            if (mats.GeneralModMats != null)
            {
                foreach (var kv in mats.GeneralModMats)
                {
                    if (raw.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                        return kv.Value;
                }
            }
            string s = raw.ToLowerInvariant();
            if (s.Contains("_pbr") || s.Contains("_urp") || s.Contains("hanshuo") || s.Contains("shenheng") || s.Contains("luqingheng"))
                return primaryBodyMat;
            if (s.Contains("blade")) return mats.Blade;
            if (s.Contains("gold")) return mats.Gold;
            if (s.Contains("leather_dark") || s.Contains("leatherdark")) return mats.LeatherDark;
            if (s.Contains("leather")) return mats.Leather;
            if (s.Contains("cream")) return mats.Cream;
            if (s.Contains("shield") || s.Contains("wood"))
                return isEnemySoldier ? mats.EnemyShield : (primaryBodyMat == mats.AllyCloth ? mats.AllyShield : mats.Wood);
            if (s.Contains("skin")) return mats.Skin;
            if (s.Contains("armor") || s.Contains("iron"))
                return isEnemySoldier ? mats.EnemyArmor : mats.AllyArmor;
            if (s.Contains("cloth") || s.Contains("teal"))
                return isEnemySoldier ? mats.EnemyCloth : mats.AllyCloth;
            return primaryBodyMat;
        }

        private static void ApplyMaterialsToHierarchy(GameObject root, Material primaryBodyMat, MaterialBank mats, bool isEnemySoldier = false, Material headMat = null)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is TrailRenderer) continue;
                Material[] shared = r.sharedMaterials;
                var replaced = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    replaced[i] = ResolveSlotMat(shared[i] != null ? shared[i].name : r.name, primaryBodyMat, mats, isEnemySoldier, headMat);
                }
                r.sharedMaterials = replaced;
                r.shadowCastingMode = ShadowCastingMode.On;
                r.receiveShadows = true;
            }
        }

        private static GameObject ConfigureGeneral(string gen, MaterialBank mats)
        {
            string folder = $"Assets/Art/Generals/{gen}";
            string texDir = $"{folder}/Textures";
            string fbxPath = $"{folder}/{gen}.fbx";
            if (!File.Exists(fbxPath)) return null;

            Texture2D baseTex = ConfigTex($"{texDir}/{gen}_BaseColor_2048.png", false, true, 2048, clamp: true, highQuality: true, mipBias: -0.45f, aniso: 16);
            Texture2D normTex = ConfigTex($"{texDir}/{gen}_Normal_1024.png", true, false, 1024, clamp: true, highQuality: true, mipBias: -0.35f, aniso: 16);
            Texture2D msTex = ConfigTex($"{texDir}/{gen}_MetallicSmoothness_1024.png", false, false, 1024, hasAlpha: true, clamp: true, highQuality: true, aniso: 12);
            Texture2D aoTex = ConfigTex($"{texDir}/{gen}_AO_1024.png", false, false, 1024, clamp: true, aniso: 8);

            Material bodyMat = CreateLitMat($"{folder}/{gen}_URP.mat", Color.white, 0.25f, 0.42f, 1.0f, baseTex, normTex, msTex, aoTex, allowReflections: true);
            if (mats.ForgedSteelNormal != null)
            {
                bodyMat.SetTexture("_DetailNormalMap", mats.ForgedSteelNormal);
                bodyMat.SetTextureScale("_DetailAlbedoMap", new Vector2(12f, 12f));
                bodyMat.SetFloat("_DetailNormalMapScale", 0.20f);
                bodyMat.EnableKeyword("_DETAIL_SCALED");
                EditorUtility.SetDirty(bodyMat);
            }

            // Dedicated independent Head material slot using RiverMarch/URP_CharacterSkin (Wrap SSS + dual-lobe specular + micro pores)
            Material headMat = null;
            string headBasePath = $"{texDir}/{gen}_Head_BaseColor_1024.png";
            if (File.Exists(headBasePath))
            {
                Texture2D hBase = ConfigTex(headBasePath, false, true, 1024, clamp: true, highQuality: true, mipBias: -0.55f, aniso: 16);
                Texture2D hNorm = ConfigTex($"{texDir}/{gen}_Head_Normal_1024.png", true, false, 1024, clamp: true, highQuality: true, mipBias: -0.40f, aniso: 16);
                Texture2D hMs = ConfigTex($"{texDir}/{gen}_Head_MetallicSmoothness_1024.png", false, false, 1024, hasAlpha: true, clamp: true, highQuality: true, aniso: 12);
                Texture2D hAo = ConfigTex($"{texDir}/{gen}_Head_AO_1024.png", false, false, 1024, clamp: true, aniso: 8);
                Texture2D hMask = ConfigTex($"{texDir}/{gen}_Head_SkinMask_1024.png", false, false, 1024, clamp: true, highQuality: true, aniso: 8);
                Shader skinSh = Shader.Find("RiverMarch/URP_CharacterSkin");
                if (skinSh != null)
                {
                    headMat = CreateOrLoadMat($"{folder}/{gen}_Head_URP.mat", skinSh);
                    headMat.enableInstancing = false;
                    headMat.SetTexture("_BaseMap", hBase);
                    headMat.SetColor("_BaseColor", Color.white);
                    if (hNorm != null) headMat.SetTexture("_BumpMap", hNorm);
                    headMat.SetFloat("_BumpScale", 0.72f);
                    if (hMs != null) headMat.SetTexture("_MetallicGlossMap", hMs);
                    headMat.SetFloat("_Metallic", 1.0f);
                    headMat.SetFloat("_Smoothness", 1.0f);
                    if (hAo != null) headMat.SetTexture("_OcclusionMap", hAo);
                    headMat.SetFloat("_OcclusionStrength", 0.80f);
                    if (hMask != null) headMat.SetTexture("_SkinMaskMap", hMask);
                    if (mats.SkinPoreNormal != null) headMat.SetTexture("_DetailNormalMap", mats.SkinPoreNormal);
                    headMat.SetFloat("_DetailTile", 24f);
                    headMat.SetFloat("_DetailBumpScale", 0.20f);
                    headMat.SetColor("_SubsurfaceColor", new Color(0.88f, 0.28f, 0.16f, 1f));
                    headMat.SetFloat("_SubsurfaceWrap", 0.44f);
                    headMat.SetFloat("_SubsurfaceStrength", 0.50f);
                    headMat.SetFloat("_ShadowLift", 0.14f);
                    headMat.SetColor("_RimColor", new Color(1.0f, 0.88f, 0.70f, 0.26f));
                    headMat.SetFloat("_RimPower", 3.8f);
                    headMat.SetFloat("_AlbedoLift", 1.04f);
                    headMat.SetFloat("_Saturation", 1.04f);
                    EditorUtility.SetDirty(headMat);
                }
                else
                {
                    headMat = CreateLitMat($"{folder}/{gen}_Head_URP.mat", Color.white, 0.20f, 0.44f, 0.72f, hBase, hNorm, hMs, hAo, allowReflections: true);
                }
            }

            var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi != null)
            {
                mi.optimizeMeshPolygons = false;
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), $"{gen}_PBR"), bodyMat);
                if (headMat != null)
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), $"{gen}_Head"), headMat);
                if (mats.CharEyeBrown != null)
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Char_Eye_Brown"), mats.CharEyeBrown);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "blade"), mats.Blade);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "gold"), mats.Gold);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "leather"), mats.Leather);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "leather_dark"), mats.LeatherDark);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "wood"), mats.Wood);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "cream"), mats.Cream);
                if (mats.GeneralModMats != null)
                {
                    foreach (var kv in mats.GeneralModMats)
                        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key), kv.Value);
                }
                SliceFbxClipsWithRealTakeName(mi, gen, includeGeneralBow: true);
                mi.SaveAndReimport();
            }

            AnimatorController ctrl = BuildAnimatorController(fbxPath, $"{folder}/{gen}.controller", includeGeneralBow: true);
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            GameObject temp = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            temp.name = gen;
            ApplyMaterialsToHierarchy(temp, bodyMat, mats, false, headMat);
            var anim = temp.GetComponentInChildren<Animator>(true) ?? temp.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            // Default Lu Qingheng to sheathed hip blade when idle (drawn dynamically on melee combos!)
            Transform luHandBlade = FindDeepChild(temp.transform, "Weapon_LuBlade");
            Transform luHipBlade = FindDeepChild(temp.transform, "Weapon_LuBlade_Hip");
            if (luHandBlade != null && luHipBlade != null)
            {
                luHandBlade.gameObject.SetActive(false);
                luHipBlade.gameObject.SetActive(true);
            }

            // Auto-wire real-time Verlet secondary spring-bone chains (hair, ribbons, plume, cape, skirt) + capsule colliders!
            var spring = temp.GetComponent<SecondarySpringBone>() ?? temp.AddComponent<SecondarySpringBone>();
            spring.AutoConfigureFromHierarchy(temp.transform);

            Transform handR = FindDeepChild(temp.transform, "socket_weapon_R")
                ?? FindDeepChild(temp.transform, "RightHand")
                ?? FindDeepChild(temp.transform, "hand_R");
            if (handR != null)
            {
                var trailGo = new GameObject("BladeTrailTip");
                trailGo.transform.SetParent(handR, false);
                trailGo.transform.localPosition = new Vector3(0f, 0.0f, 0.78f);
                var tr = trailGo.AddComponent<TrailRenderer>();
                tr.time = 0.22f; tr.startWidth = 0.26f; tr.endWidth = 0.02f; tr.minVertexDistance = 0.08f;
                tr.sharedMaterial = mats.BladeTrail; tr.shadowCastingMode = ShadowCastingMode.Off; tr.receiveShadows = false; tr.emitting = false;
                var grad = new Gradient();
                Color c0 = gen == "LuQingheng" ? new Color(0.84f, 1f, 0.94f) : new Color(1f, 0.94f, 0.68f);
                Color c1 = gen == "LuQingheng" ? new Color(0.14f, 0.82f, 0.74f) : (gen == "HanShuo" ? new Color(0.98f, 0.34f, 0.08f) : new Color(0.95f, 0.64f, 0.18f));
                grad.SetKeys(
                    new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                    new[] { new GradientAlphaKey(0.88f, 0f), new GradientAlphaKey(0f, 1f) });
                tr.colorGradient = grad;
            }

            int smrCount = temp.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;
            Debug.Log($"[GeneralV2] {gen}: subMeshes={smrCount}, springChains={spring.ChainCount}, hasHeadSlot={headMat != null}");
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, $"Assets/Prefabs/Generals/{gen}.prefab");
            UnityEngine.Object.DestroyImmediate(temp);
            return prefab;
        }

        private static SoldierAssets ConfigureSoldiers(MaterialBank mats)
        {
            var result = new SoldierAssets();
            string fbxPath = "Assets/Art/Soldiers/Soldier.fbx";
            if (!File.Exists(fbxPath)) return result;

            var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi != null)
            {
                mi.isReadable = true;
                mi.optimizeMeshPolygons = false;
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Soldier_Atlas"), mats.SoldierHan);
                SliceFbxClipsWithRealTakeName(mi, "Soldier", includeSoldierClips: true);
                mi.SaveAndReimport();
            }

            string batFbxPath = "Assets/Art/Soldiers/Soldier_BAT_Archetypes.fbx";
            if (File.Exists(batFbxPath))
            {
                var bmi = AssetImporter.GetAtPath(batFbxPath) as ModelImporter;
                if (bmi != null)
                {
                    bmi.animationType = ModelImporterAnimationType.Generic;
                    bmi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    bmi.importAnimation = false;
                    bmi.importCameras = false;
                    bmi.importLights = false;
                    bmi.isReadable = true;
                    bmi.optimizeMeshPolygons = false;
                    bmi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    bmi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Soldier_Atlas"), mats.SoldierBat);
                    bmi.SaveAndReimport();
                }
            }

            AnimatorController ctrl = BuildAnimatorController(fbxPath, "Assets/Art/Soldiers/Soldier.controller", includeSoldierClips: true);
            TroopMotionSetup.Install(ctrl);
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            GameObject batAsset = AssetDatabase.LoadAssetAtPath<GameObject>(batFbxPath);

            GameObject Make(string name, Material mat, bool isLightBody)
            {
                var root = new GameObject(name);
                root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var vis = new GameObject("VisualRoot");
                vis.transform.SetParent(root.transform, false);

                GameObject rigGo = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
                if (PrefabUtility.IsPartOfPrefabInstance(rigGo))
                {
                    PrefabUtility.UnpackPrefabInstance(rigGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                }
                rigGo.name = "RigRoot";
                rigGo.transform.SetParent(vis.transform, false);
                rigGo.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                // Remove any auto-generated FBX importer LODGroup so we never register renderers in two LODGroups!
                foreach (LODGroup oldLod in rigGo.GetComponentsInChildren<LODGroup>(true))
                {
                    UnityEngine.Object.DestroyImmediate(oldLod);
                }

                Transform rigRootBone = FindDeepChild(rigGo.transform, "root") ?? rigGo.transform;
                string keepBodyPrefix = isLightBody ? "Soldier_Body_Light" : "Soldier_Body_Heavy";
                var lod0Rends = new List<Renderer>();
                var lod1Rends = new List<Renderer>();
                var lod2Rends = new List<Renderer>();

                foreach (SkinnedMeshRenderer smr in rigGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    string gname = smr.gameObject.name;
                    bool isBody = gname.StartsWith("Soldier_Body_", StringComparison.OrdinalIgnoreCase);
                    if (isBody)
                    {
                        if (!gname.StartsWith(keepBodyPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            UnityEngine.Object.DestroyImmediate(smr.gameObject);
                            continue;
                        }
                        smr.sharedMaterial = mat;
                        smr.rootBone = rigRootBone;
                        smr.updateWhenOffscreen = false;
                        smr.localBounds = new Bounds(new Vector3(0f, 1.0f, 0f), new Vector3(1.5f, 2.3f, 1.5f));
                        smr.shadowCastingMode = ShadowCastingMode.On;
                        smr.receiveShadows = true;

                        if (gname.EndsWith("LOD0", StringComparison.OrdinalIgnoreCase))
                        {
                            smr.quality = SkinQuality.Bone4;
                            lod0Rends.Add(smr);
                        }
                        else if (gname.EndsWith("LOD1", StringComparison.OrdinalIgnoreCase))
                        {
                            smr.quality = SkinQuality.Bone2;
                            lod1Rends.Add(smr);
                        }
                        else
                        {
                            smr.quality = SkinQuality.Bone1;
                            lod2Rends.Add(smr);
                        }
                        continue;
                    }

                    // Single-bone skinned modular headgear, weapons & gear exported directly inside Soldier.fbx
                    bool isLightGear = gname == "Helmet_Headband" || gname == "Weapon_Bow" || gname == "Gear_Quiver";
                    bool isHeavyGear = gname == "Helmet_Doumou" || gname == "Helmet_Plumed"
                                       || gname == "Weapon_Huanshoudao" || gname == "Weapon_Shield"
                                       || gname == "Weapon_Spear" || gname == "Gear_BackFlag";
                    if ((isLightBody && !isLightGear) || (!isLightBody && !isHeavyGear))
                    {
                        UnityEngine.Object.DestroyImmediate(smr.gameObject);
                        continue;
                    }

                    smr.sharedMaterial = mat;
                    smr.rootBone = rigRootBone;
                    smr.updateWhenOffscreen = false;
                    smr.quality = SkinQuality.Bone1;
                    smr.localBounds = new Bounds(new Vector3(0f, 1.15f, 0f), new Vector3(2.4f, 2.9f, 2.4f));
                    smr.shadowCastingMode = ShadowCastingMode.On;
                    smr.receiveShadows = true;
                    lod0Rends.Add(smr);
                    lod1Rends.Add(smr);
                    lod2Rends.Add(smr);

                    bool defaultOn = isLightBody
                        ? isLightGear
                        : (gname == "Helmet_Doumou" || gname == "Weapon_Huanshoudao" || gname == "Weapon_Shield");
                    smr.gameObject.SetActive(defaultOn);
                }

                var anim = rigGo.GetComponentInChildren<Animator>(true) ?? rigGo.AddComponent<Animator>();
                anim.runtimeAnimatorController = ctrl;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                var lodGroup = vis.AddComponent<LODGroup>();
                lodGroup.fadeMode = LODFadeMode.None;
                lodGroup.SetLODs(new[]
                {
                    new LOD(0.18f, lod0Rends.ToArray()),
                    new LOD(0.09f, lod1Rends.ToArray()),
                    new LOD(0.005f, lod2Rends.ToArray()),
                });
                lodGroup.RecalculateBounds();

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"Assets/Prefabs/Soldiers/{name}.prefab");
                UnityEngine.Object.DestroyImmediate(root);
                return saved;
            }

            result.AllyPrefab = Make("AllySoldier", mats.SoldierHan, isLightBody: false);
            result.EnemyPrefab = Make("EnemySoldier", mats.SoldierWei, isLightBody: false);
            result.EnemyArcherPrefab = Make("EnemyArcher", mats.SoldierWeiArcher, isLightBody: true);

            if (fbxAsset != null && batAsset != null)
            {
                BakeSoldierBatAssets(fbxAsset, batAsset, fbxPath, result);
            }
            return result;
        }

        private static void CollectBoneHierarchy(Transform t, List<Transform> list)
        {
            if (t == null) return;
            list.Add(t);
            for (int i = 0; i < t.childCount; i++)
            {
                CollectBoneHierarchy(t.GetChild(i), list);
            }
        }

        private static void BakeSoldierBatAssets(GameObject soldierFbx, GameObject batArchFbx, string soldierFbxPath, SoldierAssets outAssets)
        {
            GameObject tempAnim = (GameObject)PrefabUtility.InstantiatePrefab(soldierFbx);
            if (PrefabUtility.IsPartOfPrefabInstance(tempAnim))
            {
                PrefabUtility.UnpackPrefabInstance(tempAnim, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            tempAnim.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Transform rootBone = FindDeepChild(tempAnim.transform, "root") ?? tempAnim.transform;
            var bones = new List<Transform>();
            CollectBoneHierarchy(rootBone, bones);
            int numBones = bones.Count;
            var nameToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Matrix4x4 rootL2W = tempAnim.transform.localToWorldMatrix;
            Matrix4x4 rootW2L = tempAnim.transform.worldToLocalMatrix;
            var canonicalBindposes = new Matrix4x4[numBones];
            for (int b = 0; b < numBones; b++)
            {
                nameToIdx[bones[b].name] = b;
                canonicalBindposes[b] = bones[b].worldToLocalMatrix * rootL2W;
            }

            var clipMap = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(soldierFbxPath))
            {
                if (obj is AnimationClip c && !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    clipMap[c.name] = c;
                }
            }

            ClipDef[] defs = GetSoldierClips();
            var clipInfos = new List<BatClipInfo>(defs.Length);
            int totalFrames = 0;
            for (int i = 0; i < defs.Length; i++)
            {
                int cnt = Mathf.Max(1, defs[i].Last - defs[i].First + 1);
                clipInfos.Add(new BatClipInfo { name = defs[i].Name, start = totalFrames, count = cnt, loop = defs[i].Loop });
                totalFrames += cnt;
            }

            int width = numBones * 3;
            byte[] raw = new byte[width * totalFrames * 8]; // RGBAHalf = 4 * 2 bytes
            int rowStride = width * 8;

            static void WriteHalf(byte[] buf, int offset, float v)
            {
                ushort h = Mathf.FloatToHalf(v);
                buf[offset] = (byte)(h & 0xFF);
                buf[offset + 1] = (byte)((h >> 8) & 0xFF);
            }

            for (int ci = 0; ci < clipInfos.Count; ci++)
            {
                BatClipInfo info = clipInfos[ci];
                clipMap.TryGetValue(info.name, out AnimationClip clip);
                for (int f = 0; f < info.count; f++)
                {
                    if (clip != null)
                    {
                        float denom = info.loop ? info.count : Mathf.Max(1, info.count - 1);
                        float t = (f / denom) * clip.length;
                        clip.SampleAnimation(tempAnim, t);
                    }
                    int rowOff = (info.start + f) * rowStride;
                    for (int b = 0; b < numBones; b++)
                    {
                        Matrix4x4 m = rootW2L * bones[b].localToWorldMatrix * canonicalBindposes[b];
                        for (int r = 0; r < 3; r++)
                        {
                            Vector4 rv = m.GetRow(r);
                            int pxOff = rowOff + (b * 3 + r) * 8;
                            WriteHalf(raw, pxOff + 0, rv.x);
                            WriteHalf(raw, pxOff + 2, rv.y);
                            WriteHalf(raw, pxOff + 4, rv.z);
                            WriteHalf(raw, pxOff + 6, rv.w);
                        }
                    }
                }
            }

            string bytesPath = "Assets/Art/Soldiers/Soldier_BAT.bytes";
            string metaPath = "Assets/Art/Soldiers/Soldier_BAT_Meta.json";
            File.WriteAllBytes(bytesPath, raw);
            var meta = new BatMetadata { numBones = numBones, numFrames = totalFrames, fps = 24f, clips = clipInfos.ToArray() };
            File.WriteAllText(metaPath, JsonUtility.ToJson(meta, true));
            UnityEngine.Object.DestroyImmediate(tempAnim);

            // Bake the 4 merged static BAT archetype meshes with canonical bone indices/weights in UV1/UV2
            GameObject tempBat = (GameObject)PrefabUtility.InstantiatePrefab(batArchFbx);
            tempBat.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Matrix4x4 batRootW2L = tempBat.transform.worldToLocalMatrix;
            string[] archNames = { "BAT_SwordShield", "BAT_Spearman", "BAT_Archer", "BAT_Elite" };
            outAssets.BatMeshes = new Mesh[archNames.Length];

            for (int ai = 0; ai < archNames.Length; ai++)
            {
                string aname = archNames[ai];
                Transform tr = FindDeepChild(tempBat.transform, aname);
                var smr = tr != null ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr == null || smr.sharedMesh == null) continue;

                Mesh src = smr.sharedMesh;
                Matrix4x4 toRoot = batRootW2L * smr.transform.localToWorldMatrix;
                Transform[] sBones = smr.bones;
                var remap = new int[sBones.Length];
                for (int j = 0; j < sBones.Length; j++)
                {
                    remap[j] = (sBones[j] != null && nameToIdx.TryGetValue(sBones[j].name, out int idx)) ? idx : 0;
                }

                Vector3[] sv = src.vertices;
                Vector3[] sn = src.normals;
                Vector4[] st = src.tangents;
                BoneWeight[] bws = src.boneWeights;
                int vc = sv.Length;
                var ov = new Vector3[vc];
                var on = new Vector3[vc];
                var ot = new Vector4[vc];
                var uv1 = new Vector4[vc];
                var uv2 = new Vector4[vc];

                for (int v = 0; v < vc; v++)
                {
                    ov[v] = toRoot.MultiplyPoint3x4(sv[v]);
                    on[v] = toRoot.MultiplyVector(sn.Length == vc ? sn[v] : Vector3.up).normalized;
                    if (st.Length == vc)
                    {
                        Vector3 tv = toRoot.MultiplyVector(new Vector3(st[v].x, st[v].y, st[v].z)).normalized;
                        ot[v] = new Vector4(tv.x, tv.y, tv.z, st[v].w);
                    }
                    else
                    {
                        ot[v] = new Vector4(1f, 0f, 0f, 1f);
                    }

                    if (bws.Length == vc)
                    {
                        BoneWeight bw = bws[v];
                        int i0 = bw.boneIndex0 < remap.Length ? remap[bw.boneIndex0] : 0;
                        int i1 = bw.boneIndex1 < remap.Length ? remap[bw.boneIndex1] : 0;
                        int i2 = bw.boneIndex2 < remap.Length ? remap[bw.boneIndex2] : 0;
                        int i3 = bw.boneIndex3 < remap.Length ? remap[bw.boneIndex3] : 0;
                        uv1[v] = new Vector4(i0, i1, i2, i3);
                        uv2[v] = new Vector4(bw.weight0, bw.weight1, bw.weight2, bw.weight3);
                    }
                    else
                    {
                        uv1[v] = Vector4.zero;
                        uv2[v] = new Vector4(1f, 0f, 0f, 0f);
                    }
                }

                var outMesh = new Mesh
                {
                    name = aname,
                    vertices = ov,
                    normals = on,
                    tangents = ot,
                    uv = src.uv,
                    triangles = src.triangles
                };
                outMesh.SetUVs(1, uv1);
                outMesh.SetUVs(2, uv2);
                outMesh.bounds = new Bounds(new Vector3(0f, 1.05f, 0f), new Vector3(2.4f, 2.8f, 2.4f));
                outAssets.BatMeshes[ai] = SaveMeshAsset(outMesh, $"Assets/Art/Soldiers/Meshes/{aname}.asset");
            }
            UnityEngine.Object.DestroyImmediate(tempBat);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            outAssets.BatBytes = AssetDatabase.LoadAssetAtPath<TextAsset>(bytesPath);
            outAssets.BatMetaJson = AssetDatabase.LoadAssetAtPath<TextAsset>(metaPath);
            Debug.Log($"[SoldierBAT] Baked {numBones} bones x {totalFrames} frames ({raw.Length / 1024} KB RGBAHalf) + 4 static archetype meshes.");
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (string.Equals(child.name, targetName, StringComparison.OrdinalIgnoreCase)) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void CreateMobileBattleScene(MaterialBank mats, PropBank props, Mesh terrainMesh, Mesh waterMesh, VolumeProfile profile, GameObject[] generalPrefabs, SoldierAssets soldierAssets)
        {
            GameObject allyPrefab = soldierAssets.AllyPrefab;
            GameObject enemyPrefab = soldierAssets.EnemyPrefab;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // 1. Late-afternoon Golden-Hour Sun + Real 2K HDRI Skybox + Atmospheric Haze + ReflectionProbe
            Light sun = UnityEngine.Object.FindAnyObjectByType<Light>();
            if (sun != null)
            {
                sun.name = "SunLight";
                sun.type = LightType.Directional;
                sun.color = new Color(1.0f, 0.89f, 0.74f);
                sun.intensity = 3.45f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.72f;
                sun.shadowBias = 0.03f;
                sun.shadowNormalBias = 0.28f;
                sun.transform.rotation = Quaternion.Euler(30f, -58f, 0f);
                RenderSettings.sun = sun;
            }

            if (mats.Skybox != null) RenderSettings.skybox = mats.Skybox;
            // Balanced golden-hour Trilight ambient (soft sky, warm golden horizon bounce, warm earth fill)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.57f, 0.67f, 0.80f);
            RenderSettings.ambientEquatorColor = new Color(0.67f, 0.67f, 0.65f);
            RenderSettings.ambientGroundColor = new Color(0.40f, 0.36f, 0.32f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.85f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.58f, 0.60f, 0.64f);
            RenderSettings.fogDensity = 0.0018f;

            // Battlefield-wide ReflectionProbe (LDR-safe so it never injects FP16 INF into Bloom!)
            var probeGo = new GameObject("BattlefieldReflectionProbe");
            probeGo.transform.position = new Vector3(0f, 14f, 0f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.resolution = 512;
            probe.size = new Vector3(900f, 220f, 900f);
            probe.boxProjection = true;
            probe.blendDistance = 4f;
            probe.hdr = false;
            probe.intensity = 0.85f;

            // 2. URP Global Volume (ACES + SplitToning + SMH + Contrast + Bloom + Vignette) + BattlefieldAtmosphere
            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;
            var atmo = volGo.AddComponent<BattlefieldAtmosphere>();
            atmo.Apply();

            // 3. Main Camera framed heroically behind Han Shuo looking down the loess road across the arched wooden bridge & creek!
            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.fieldOfView = 50f;
                cam.nearClipPlane = 0.15f;
                cam.farClipPlane = 950f;
                float hx = BattleTerrainHeight.SampleRoadCenterX(-13.2f);
                cam.transform.position = new Vector3(hx + 1.35f, BattleTerrainHeight.SampleHeight(hx + 1.35f, -19.6f) + 2.85f, -19.6f);
                cam.transform.LookAt(new Vector3(0f, BattleTerrainHeight.SampleHeight(0f, 2.0f) + 1.65f, 2.0f));
                RiverMarchAAARenderPipeline.ConfigureCameraForTAA(cam, TemporalAAQuality.High);
                if (cam.GetComponent<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
            }

            // 4. Terrain + Sparkling Shallow Creek Water + GPU-Instanced Swaying Grass
            var envRoot = new GameObject("Environment");
            var terrainGo = new GameObject("BattlefieldTerrain");
            terrainGo.transform.SetParent(envRoot.transform, false);
            terrainGo.AddComponent<MeshFilter>().sharedMesh = terrainMesh;
            var tmr = terrainGo.AddComponent<MeshRenderer>();
            tmr.sharedMaterial = mats.Terrain;
            tmr.receiveShadows = true;
            tmr.shadowCastingMode = ShadowCastingMode.Off;
            terrainGo.AddComponent<MeshCollider>().sharedMesh = terrainMesh;

            var waterGo = new GameObject("CreekWater");
            waterGo.transform.SetParent(envRoot.transform, false);
            waterGo.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            var wmr = waterGo.AddComponent<MeshRenderer>();
            wmr.sharedMaterial = mats.Water;
            wmr.shadowCastingMode = ShadowCastingMode.Off;
            wmr.receiveShadows = false;

            if (props.GrassClumpMesh != null)
            {
                var grassGo = new GameObject("WildSteppeGrass");
                grassGo.transform.SetParent(envRoot.transform, false);
                var gr = grassGo.AddComponent<BattleGrassRenderer>();
                gr.Configure(props.GrassClumpMesh, mats.WindGrass, 16500, false);
            }
            if (props.RiverReedMesh != null)
            {
                var reedGo = new GameObject("CreeksideReeds");
                reedGo.transform.SetParent(envRoot.transform, false);
                var rr = reedGo.AddComponent<BattleGrassRenderer>();
                rr.Configure(props.RiverReedMesh, mats.RiverReedMat, 2800, true);
            }

            PopulateRealisticProps(envRoot.transform, mats, props);
            AddAtmosphericVfx(envRoot.transform, mats.SoftParticle, mats.AutumnLeafMat);

            // 5. Wire BattleVerticalSlice runtime bootstrapper
            var bootGo = new GameObject("BattleVerticalSlice");
            var slice = bootGo.AddComponent<BattleVerticalSlice>();
            var so = new SerializedObject(slice);
            var genProp = so.FindProperty("generalPrefabs");
            genProp.arraySize = generalPrefabs.Length;
            for (int i = 0; i < generalPrefabs.Length; i++) genProp.GetArrayElementAtIndex(i).objectReferenceValue = generalPrefabs[i];
            so.FindProperty("bossGeneralPrefab").objectReferenceValue = generalPrefabs.Length > 1 ? generalPrefabs[1] : generalPrefabs[0];
            so.FindProperty("allySoldierPrefab").objectReferenceValue = allyPrefab;
            so.FindProperty("enemySoldierPrefab").objectReferenceValue = enemyPrefab;
            so.FindProperty("enemyArcherPrefab").objectReferenceValue = soldierAssets.EnemyArcherPrefab;
            if (soldierAssets.BatMeshes != null)
            {
                var bmProp = so.FindProperty("batArchetypeMeshes");
                bmProp.arraySize = soldierAssets.BatMeshes.Length;
                for (int i = 0; i < soldierAssets.BatMeshes.Length; i++)
                    bmProp.GetArrayElementAtIndex(i).objectReferenceValue = soldierAssets.BatMeshes[i];
            }
            so.FindProperty("batSoldierMaterial").objectReferenceValue = mats.SoldierBat;
            so.FindProperty("batTextureBytes").objectReferenceValue = soldierAssets.BatBytes;
            so.FindProperty("batMetadataJson").objectReferenceValue = soldierAssets.BatMetaJson;
            so.ApplyModifiedPropertiesWithoutUndo();

            // 6. Editor-only PreviewActors
            var previewRoot = new GameObject("PreviewActors");
            if (generalPrefabs[0] != null)
            {
                float hx = BattleTerrainHeight.SampleRoadCenterX(-13.2f);
                var h = SpawnPreview(generalPrefabs[0], previewRoot.transform, new Vector3(hx, 0f, -13.2f), 0f, "Preview_HanShuo");
                PoseActor(h, "idle", 0f);
            }
            if (allyPrefab != null)
            {
                float[] flankXs = { -4.6f, -6.6f, 4.4f, 6.4f };
                for (int i = 0; i < flankXs.Length; i++)
                {
                    var s = SpawnPreview(allyPrefab, previewRoot.transform, new Vector3(flankXs[i], 0f, -13.8f - (i % 2) * 1.3f), 5f - i * 3f, $"Preview_AllyFlank_{i}");
                    PoseActor(s, "idle", 0.22f * i);
                }
            }
            if (enemyPrefab != null)
            {
                for (int i = 0; i < 16; i++)
                {
                    int row = i / 8, col = i % 8;
                    float x = (col - 3.5f) * 2.15f;
                    float z = 8.2f + row * 2.15f;
                    var s = SpawnPreview(enemyPrefab, previewRoot.transform, new Vector3(x, 0f, z), 180f, $"Preview_Enemy_{i}");
                    PoseActor(s, "idle", (i * 0.14f) % 1f);
                }
            }
            if (generalPrefabs.Length > 1 && generalPrefabs[1] != null)
            {
                var bossPrev = SpawnPreview(generalPrefabs[1], previewRoot.transform, new Vector3(0f, 0f, 12.6f), 180f, "Preview_EnemyBoss");
                bossPrev.transform.localScale = Vector3.one * 1.24f;
                PoseActor(bossPrev, "idle", 0.35f);
            }

            DynamicGI.UpdateEnvironment();
            probe.RenderProbe();
            string scenePath = "Assets/Scenes/MobileBattleSlice.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
        }

        private static GameObject PlaceProp(GameObject prefab, Transform parent, float x, float z, float yaw, float scale, float yOffset = 0f, string name = null)
        {
            if (prefab == null) return null;
            float y = BattleTerrainHeight.SampleGroundHeight(x, z) + yOffset;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (!string.IsNullOrEmpty(name)) inst.name = name;
            inst.transform.position = new Vector3(x, y, z);
            inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            inst.transform.localScale = Vector3.one * scale;
            return inst;
        }

        private static void PopulateRealisticProps(Transform root, MaterialBank mats, PropBank props)
        {
            var rng = new System.Random(2026);

            // 1. Arched Timber Military Bridge spanning the shallow creek along the central road!
            if (props.Bridge != null)
            {
                var br = (GameObject)PrefabUtility.InstantiatePrefab(props.Bridge, root);
                br.name = "TimberBridge";
                br.transform.position = new Vector3(BattleTerrainHeight.BridgeCenterX, 0.02f, BattleTerrainHeight.BridgeCenterZ);
                br.transform.rotation = Quaternion.identity;
                // Keep hero safely between the timber bridge railings
                AddBoxCol(br, new Vector3(0.32f, 2.2f, 13.4f), new Vector3(-3.45f, 1.2f, 0f));
                AddBoxCol(br, new Vector3(0.32f, 2.2f, 13.4f), new Vector3(3.45f, 1.2f, 0f));
            }

            // 2. Realistic Chinese Pine / Cypress & Gnarled Dead Trees along valley flanks & mountain foothills
            var treesRoot = new GameObject("Forest");
            treesRoot.transform.SetParent(root, false);
            for (int i = 0; i < 68; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * (14.5f + (float)rng.NextDouble() * 48f);
                float z = -54f + (float)rng.NextDouble() * 116f;
                if (Mathf.Abs(z - BattleTerrainHeight.SampleCreekCenterZ(x)) < 5.2f) continue;
                GameObject pf = (i % 11 == 0) ? props.DeadTree : ((i % 2 == 0) ? props.PineA : props.PineB);
                float sc = 0.85f + (float)rng.NextDouble() * 0.95f;
                float ny = Mathf.Clamp(BattleTerrainHeight.SampleNormal(x, z).y, 0.35f, 1f);
                float tanSlope = Mathf.Sqrt(1f - ny * ny) / ny;
                var tree = PlaceProp(pf, treesRoot.transform, x, z, (float)rng.NextDouble() * 360f, sc, -(0.45f + tanSlope * 1.65f * sc));
                AddCapsuleCol(tree, 0.42f, 5.5f, 2.5f);
            }
            for (int i = 0; i < 26; i++)
            {
                float x = -52f + i * 4.2f + (float)(rng.NextDouble() - 0.5) * 2.5f;
                float z = 29f + (float)rng.NextDouble() * 28f;
                GameObject pf = (i % 7 == 0) ? props.DeadTree : ((i % 2 == 0) ? props.PineA : props.PineB);
                float sc = 1.0f + (float)rng.NextDouble() * 0.85f;
                float ny = Mathf.Clamp(BattleTerrainHeight.SampleNormal(x, z).y, 0.35f, 1f);
                float tanSlope = Mathf.Sqrt(1f - ny * ny) / ny;
                PlaceProp(pf, treesRoot.transform, x, z, (float)rng.NextDouble() * 360f, sc, -(0.45f + tanSlope * 1.65f * sc));
            }

            // 3. Stratified Cliff Boulders along hillsides & peeking out of the creek banks/water
            var rockRoot = new GameObject("Boulders");
            rockRoot.transform.SetParent(root, false);
            for (int i = 0; i < 48; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * (11.5f + (float)rng.NextDouble() * 44f);
                float z = -46f + (float)rng.NextDouble() * 104f;
                float sc = 0.95f + (float)rng.NextDouble() * 1.85f;
                var r = PlaceProp(i % 2 == 0 ? props.BoulderA : props.BoulderB, rockRoot.transform, x, z, (float)rng.NextDouble() * 360f, sc, -0.38f * sc);
                if (r != null)
                {
                    r.transform.localScale = Vector3.Scale(r.transform.localScale, new Vector3(1.1f, 0.78f, 0.95f));
                    AddSphereCol(r, 0.85f);
                }
            }
            for (int i = 0; i < 18; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * (4.8f + (float)rng.NextDouble() * 22f);
                float z = BattleTerrainHeight.SampleCreekCenterZ(x) + ((float)rng.NextDouble() * 2f - 1f) * 4.4f;
                PlaceProp(i % 2 == 0 ? props.BoulderA : props.BoulderB, rockRoot.transform, x, z, (float)rng.NextDouble() * 360f, 0.45f + (float)rng.NextDouble() * 0.85f, -0.15f, "RiverBoulder");
            }

            // 4. Camp Fortifications: Upturned-eaves Watchtowers, Han Canvas Tents, Sharpened Palisades & 鹿角拒马 (all with solid colliders!)
            var campRoot = new GameObject("CampFortifications");
            campRoot.transform.SetParent(root, false);
            AddBoxCol(PlaceProp(props.Watchtower, campRoot.transform, -12.8f, 18.5f, 6f, 1.0f, 0f, "EnemyWatchtower_L"), new Vector3(3.1f, 6.5f, 3.1f), new Vector3(0f, 3.0f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, campRoot.transform, 12.8f, 18.5f, -6f, 1.0f, 0f, "EnemyWatchtower_R"), new Vector3(3.1f, 6.5f, 3.1f), new Vector3(0f, 3.0f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, campRoot.transform, -13.2f, -25.5f, 174f, 1.0f, 0f, "AllyWatchtower_L"), new Vector3(3.1f, 6.5f, 3.1f), new Vector3(0f, 3.0f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, campRoot.transform, 13.2f, -25.5f, -174f, 1.0f, 0f, "AllyWatchtower_R"), new Vector3(3.1f, 6.5f, 3.1f), new Vector3(0f, 3.0f, 0f));

            // Enemy & Ally Han canvas tents & round commander pavilions (spaced cleanly clear of watchtowers)
            AddCapsuleCol(PlaceProp(props.TentRound, campRoot.transform, 0.2f, 24.5f, 0f, 1.15f, 0f, "EnemyCommanderTent"), 3.1f, 4.2f, 2.0f);
            AddBoxCol(PlaceProp(props.TentRidge, campRoot.transform, -7.2f, 23.6f, 168f, 1.0f, 0f), new Vector3(4.2f, 2.8f, 5.4f), new Vector3(0f, 1.3f, 0f));
            AddBoxCol(PlaceProp(props.TentRidge, campRoot.transform, 7.6f, 23.6f, -166f, 1.0f, 0f), new Vector3(4.2f, 2.8f, 5.4f), new Vector3(0f, 1.3f, 0f));
            AddBoxCol(PlaceProp(props.TentRidge, campRoot.transform, -19.2f, 24.8f, 148f, 0.95f, 0f), new Vector3(4.2f, 2.8f, 5.4f), new Vector3(0f, 1.3f, 0f));
            var allyCmdTent = PlaceProp(props.TentRound, campRoot.transform, -1.0f, -29.0f, 180f, 1.1f, 0f, "AllyCommanderTent");
            AddCapsuleCol(allyCmdTent, 3.1f, 4.2f, 2.0f);
            if (allyCmdTent != null && mats.TentHan != null)
            {
                foreach (Renderer r in allyCmdTent.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] sm = r.sharedMaterials;
                    for (int i = 0; i < sm.Length; i++)
                    {
                        if (sm[i] == mats.TentWei) sm[i] = mats.TentHan;
                    }
                    r.sharedMaterials = sm;
                }
            }
            AddBoxCol(PlaceProp(props.TentRidge, campRoot.transform, -7.6f, -28.0f, 15f, 1.0f, 0f), new Vector3(4.2f, 2.8f, 5.4f), new Vector3(0f, 1.3f, 0f));
            AddBoxCol(PlaceProp(props.TentRidge, campRoot.transform, 7.6f, -28.0f, -15f, 1.0f, 0f), new Vector3(4.2f, 2.8f, 5.4f), new Vector3(0f, 1.3f, 0f));

            // 鹿角拒马 spiked barricades guarding the bridge/riverbank flanks
            Vector3[] chevCoords =
            {
                new(-6.2f, 6.2f, 14f), new(-9.8f, 5.4f, 22f),
                new(6.4f, 6.5f, -12f), new(10.0f, 6.0f, -20f),
                new(-6.8f, -8.8f, -15f), new(6.8f, -8.8f, 15f),
            };
            foreach (Vector3 cc in chevCoords)
            {
                AddBoxCol(PlaceProp(props.ChevalDeFrise, campRoot.transform, cc.x, cc.y, cc.z, 0.95f, -0.05f), new Vector3(3.1f, 1.8f, 1.2f), new Vector3(0f, 0.9f, 0f));
            }

            // Sharpened log palisade walls meeting watchtower corners cleanly (terrain-following beams + solid wall collider)
            CreatePalisadeRow(campRoot.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, -26f, -14.0f, 18.2f);
            CreatePalisadeRow(campRoot.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, 14.0f, 26f, 18.2f);
            CreatePalisadeRow(campRoot.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, -26f, -14.4f, -25.2f);
            CreatePalisadeRow(campRoot.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, 14.4f, 26f, -25.2f);

            // 5. Glowing Iron Fire Braziers flanking the bridge & camp gates!
            var brazierRoot = new GameObject("FireBraziers");
            brazierRoot.transform.SetParent(root, false);
            Vector2[] brazierCoords =
            {
                new(-3.9f, -8.8f), new(3.9f, -8.8f),
                new(-3.9f, 4.8f), new(3.9f, 4.8f),
                new(-9.8f, 15.8f), new(9.8f, 15.8f),
            };
            foreach (Vector2 c in brazierCoords)
            {
                var bz = PlaceProp(props.Brazier, brazierRoot.transform, c.x, c.y, (float)rng.NextDouble() * 360f, 1.0f, 0f, "FireBrazier");
                if (bz != null)
                {
                    AddCapsuleCol(bz, 0.52f, 1.4f, 0.7f);
                    AddBrazierFire(bz.transform, mats.FireAdditive, mats.SoftParticle);
                }
            }

            // 6. GPU Wind-Fluttering Calligraphy War Banners (「汉」 & 「魏」)
            var bannerRoot = new GameObject("WarBanners");
            bannerRoot.transform.SetParent(root, false);
            float[] bxs = { -10.8f, -6.5f, 5.2f, 9.5f };
            foreach (float bx in bxs)
            {
                float setback = Mathf.Abs(bx) > 8f ? 2.4f : 0f;
                CreateWarBanner(bannerRoot.transform, mats, props.BannerClothMesh, bx, -21.5f - setback, true);
                CreateWarBanner(bannerRoot.transform, mats, props.BannerClothMesh, bx, 14.2f + setback, false);
            }

            // 7. Grounded Battlefield Storytelling Clutter (framed crates, hooped barrels, grain sacks, spear racks, broken spears)
            AddBattlefieldClutter(root, mats, props, rng);

            // 8. Expanded 800x800m Multi-Zone Three Kingdoms Valley Layout:
            //    South Han Main Camp, North Wei Fortress Camp, West Hilltop Outpost, East Cavalry Staging Depot,
            //    plus sweeping valley forests & flanking cliff boulders!
            PopulateExpandedValleyZones(root, mats, props, rng);
        }

        private static void PopulateExpandedValleyZones(Transform root, MaterialBank mats, PropBank props, System.Random rng)
        {
            var outer = new GameObject("ExpandedValleyZones");
            outer.transform.SetParent(root, false);

            void ApplyHanTentMat(GameObject tent)
            {
                if (tent == null || mats.TentHan == null) return;
                foreach (Renderer r in tent.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] sm = r.sharedMaterials;
                    for (int i = 0; i < sm.Length; i++)
                        if (sm[i] == mats.TentWei) sm[i] = mats.TentHan;
                    r.sharedMaterials = sm;
                }
            }

            // A. South Han Grand Main Camp (z = -84..-132, x = -48..+48)
            var hanMain = new GameObject("HanGrandCamp");
            hanMain.transform.SetParent(outer.transform, false);
            AddBoxCol(PlaceProp(props.Watchtower, hanMain.transform, -22f, -86f, 175f, 1.12f, 0f, "HanMainTower_L"), new Vector3(3.4f, 7f, 3.4f), new Vector3(0f, 3.2f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, hanMain.transform, 22f, -86f, -175f, 1.12f, 0f, "HanMainTower_R"), new Vector3(3.4f, 7f, 3.4f), new Vector3(0f, 3.2f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, hanMain.transform, -44f, -112f, 130f, 1.05f, 0f, "HanRearTower_L"), new Vector3(3.2f, 6.6f, 3.2f), new Vector3(0f, 3f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, hanMain.transform, 44f, -112f, -130f, 1.05f, 0f, "HanRearTower_R"), new Vector3(3.2f, 6.6f, 3.2f), new Vector3(0f, 3f, 0f));
            var hanPav = PlaceProp(props.TentRound, hanMain.transform, 0f, -114f, 180f, 1.45f, 0f, "HanGrandPavilion");
            AddCapsuleCol(hanPav, 3.8f, 5.2f, 2.5f);
            ApplyHanTentMat(hanPav);
            foreach (Vector3 tp in new[] { new Vector3(-16f, -104f, 20f), new Vector3(16f, -104f, -20f), new Vector3(-28f, -116f, 45f), new Vector3(28f, -116f, -45f), new Vector3(-18f, -128f, 10f), new Vector3(18f, -128f, -10f) })
                AddBoxCol(PlaceProp(props.TentRidge, hanMain.transform, tp.x, tp.y, tp.z, 1.08f, 0f), new Vector3(4.5f, 3f, 5.8f), new Vector3(0f, 1.4f, 0f));
            CreatePalisadeRow(hanMain.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, -44f, -24f, -86f);
            CreatePalisadeRow(hanMain.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, 24f, 44f, -86f);
            foreach (float bx in new[] { -15f, -7f, 7f, 15f })
                CreateWarBanner(hanMain.transform, mats, props.BannerClothMesh, bx, -84f, true);
            foreach (Vector2 bp in new[] { new Vector2(-12f, -85f), new Vector2(12f, -85f), new Vector2(-10f, -106f), new Vector2(10f, -106f) })
            {
                var bz = PlaceProp(props.Brazier, hanMain.transform, bp.x, bp.y, 0f, 1.15f, 0f, "HanCampBrazier");
                if (bz != null)
                {
                    AddCapsuleCol(bz, 0.56f, 1.5f, 0.75f);
                    AddBrazierFire(bz.transform, mats.FireAdditive, mats.SoftParticle);
                }
            }

            // B. North Wei Grand Fortress Camp (z = +88..+146, x = -56..+56)
            var weiMain = new GameObject("WeiGrandCamp");
            weiMain.transform.SetParent(outer.transform, false);
            AddBoxCol(PlaceProp(props.Watchtower, weiMain.transform, -24f, 92f, 8f, 1.18f, 0f, "WeiMainTower_L"), new Vector3(3.5f, 7.2f, 3.5f), new Vector3(0f, 3.4f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, weiMain.transform, 24f, 92f, -8f, 1.18f, 0f, "WeiMainTower_R"), new Vector3(3.5f, 7.2f, 3.5f), new Vector3(0f, 3.4f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, weiMain.transform, -50f, 116f, 42f, 1.10f, 0f, "WeiFlankTower_L"), new Vector3(3.3f, 6.8f, 3.3f), new Vector3(0f, 3.2f, 0f));
            AddBoxCol(PlaceProp(props.Watchtower, weiMain.transform, 50f, 116f, -42f, 1.10f, 0f, "WeiFlankTower_R"), new Vector3(3.3f, 6.8f, 3.3f), new Vector3(0f, 3.2f, 0f));
            AddCapsuleCol(PlaceProp(props.TentRound, weiMain.transform, 0f, 120f, 0f, 1.55f, 0f, "WeiGrandPavilion"), 4.0f, 5.4f, 2.6f);
            foreach (Vector3 tp in new[] { new Vector3(-18f, 108f, 160f), new Vector3(18f, 108f, -160f), new Vector3(-34f, 122f, 135f), new Vector3(34f, 122f, -135f), new Vector3(-18f, 136f, 172f), new Vector3(18f, 136f, -172f), new Vector3(-42f, 104f, 120f), new Vector3(42f, 104f, -120f) })
                AddBoxCol(PlaceProp(props.TentRidge, weiMain.transform, tp.x, tp.y, tp.z, 1.10f, 0f), new Vector3(4.5f, 3f, 5.8f), new Vector3(0f, 1.4f, 0f));
            CreatePalisadeRow(weiMain.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, -50f, -26f, 92f);
            CreatePalisadeRow(weiMain.transform, mats.PineBark, mats.TimberWood, props.StakeMesh, 26f, 50f, 92f);
            foreach (float bx in new[] { -16f, -8f, 8f, 16f })
                CreateWarBanner(weiMain.transform, mats, props.BannerClothMesh, bx, 88f, false);
            foreach (Vector2 bp in new[] { new Vector2(-13f, 90f), new Vector2(13f, 90f), new Vector2(-11f, 112f), new Vector2(11f, 112f) })
            {
                var bz = PlaceProp(props.Brazier, weiMain.transform, bp.x, bp.y, 0f, 1.18f, 0f, "WeiCampBrazier");
                if (bz != null)
                {
                    AddCapsuleCol(bz, 0.58f, 1.5f, 0.75f);
                    AddBrazierFire(bz.transform, mats.FireAdditive, mats.SoftParticle);
                }
            }

            // C. West Hilltop Outpost (overlooking western river ford, x = -118, z = +14)
            var westOut = new GameObject("WestFlankOutpost");
            westOut.transform.SetParent(outer.transform, false);
            AddBoxCol(PlaceProp(props.Watchtower, westOut.transform, -116f, 16f, 82f, 1.15f, 0f, "WestOutpostTower"), new Vector3(3.4f, 7f, 3.4f), new Vector3(0f, 3.2f, 0f));
            AddBoxCol(PlaceProp(props.TentRidge, westOut.transform, -126f, 12f, 70f, 1.05f, 0f), new Vector3(4.3f, 2.8f, 5.5f), new Vector3(0f, 1.3f, 0f));
            AddBoxCol(PlaceProp(props.TentRidge, westOut.transform, -124f, 24f, 105f, 1.0f, 0f), new Vector3(4.3f, 2.8f, 5.5f), new Vector3(0f, 1.3f, 0f));
            CreateWarBanner(westOut.transform, mats, props.BannerClothMesh, -108f, 18f, false);
            var wBz = PlaceProp(props.Brazier, westOut.transform, -110f, 12f, 0f, 1.25f, 0f, "WestBeaconBrazier");
            if (wBz != null)
            {
                AddCapsuleCol(wBz, 0.60f, 1.5f, 0.75f);
                AddBrazierFire(wBz.transform, mats.FireAdditive, mats.SoftParticle);
            }
            AddBoxCol(PlaceProp(props.WeaponRack, westOut.transform, -118f, 10f, 45f, 1.05f, -0.02f), new Vector3(1.8f, 1.6f, 0.7f), new Vector3(0f, 0.8f, 0f));
            AddBoxCol(PlaceProp(props.SupplyCrate, westOut.transform, -120f, 20f, 18f, 1.0f, -0.02f), new Vector3(1.1f, 1.1f, 1.1f), new Vector3(0f, 0.55f, 0f));

            // D. East Flank Supply & Cavalry Staging Camp (overlooking eastern river ford, x = +120, z = -18)
            var eastOut = new GameObject("EastFlankDepot");
            eastOut.transform.SetParent(outer.transform, false);
            AddBoxCol(PlaceProp(props.Watchtower, eastOut.transform, 118f, -18f, -78f, 1.15f, 0f, "EastDepotTower"), new Vector3(3.4f, 7f, 3.4f), new Vector3(0f, 3.2f, 0f));
            var eastPav = PlaceProp(props.TentRound, eastOut.transform, 130f, -22f, -90f, 1.05f, 0f, "EastDepotTent");
            AddCapsuleCol(eastPav, 3.0f, 4.2f, 2.0f);
            ApplyHanTentMat(eastPav);
            AddBoxCol(PlaceProp(props.TentRidge, eastOut.transform, 126f, -10f, -62f, 1.02f, 0f), new Vector3(4.3f, 2.8f, 5.5f), new Vector3(0f, 1.3f, 0f));
            CreateWarBanner(eastOut.transform, mats, props.BannerClothMesh, 110f, -16f, true);
            var eBz = PlaceProp(props.Brazier, eastOut.transform, 112f, -22f, 0f, 1.25f, 0f, "EastBeaconBrazier");
            if (eBz != null)
            {
                AddCapsuleCol(eBz, 0.60f, 1.5f, 0.75f);
                AddBrazierFire(eBz.transform, mats.FireAdditive, mats.SoftParticle);
            }
            foreach (Vector2 sp in new[] { new Vector2(118f, -24f), new Vector2(122f, -26f), new Vector2(124f, -15f) })
            {
                AddBoxCol(PlaceProp(props.SupplyCrate, eastOut.transform, sp.x, sp.y, (float)rng.NextDouble() * 360f, 1.0f, -0.02f), new Vector3(1.1f, 1.1f, 1.1f), new Vector3(0f, 0.55f, 0f));
                AddCapsuleCol(PlaceProp(props.SupplyBarrel, eastOut.transform, sp.x + 1.2f, sp.y + 0.5f, 30f, 0.96f, -0.02f), 0.45f, 1.1f, 0.55f);
                PlaceProp(props.GrainSack, eastOut.transform, sp.x - 0.9f, sp.y + 0.7f, 120f, 0.92f, -0.03f);
            }

            // E. Vast Rolling Valley Forests & Cliff Boulders across ±310m (keeping central road, river & camps clear)
            var extTrees = new GameObject("ValleyForests");
            extTrees.transform.SetParent(outer.transform, false);
            for (int i = 0; i < 185; i++)
            {
                float x = ((float)rng.NextDouble() * 2f - 1f) * 320f;
                float z = ((float)rng.NextDouble() * 2f - 1f) * 320f;
                // Keep inner bridgehead (already populated), main camps, outposts, road & riverbed clear
                if (Mathf.Abs(x) < 62f && Mathf.Abs(z) < 62f) continue;
                if (BattleTerrainHeight.SampleRoadDistance(x, z) < 16f && Mathf.Abs(z) < 210f) continue;
                if (Mathf.Abs(z - BattleTerrainHeight.SampleCreekCenterZ(x)) < 7.5f) continue;
                if (new Vector2(x, z + 110f).magnitude < 54f || new Vector2(x, z - 114f).magnitude < 60f) continue;
                if (new Vector2(x + 118f, z - 16f).magnitude < 28f || new Vector2(x - 120f, z + 18f).magnitude < 28f) continue;

                GameObject pf = (i % 10 == 0) ? props.DeadTree : ((i % 2 == 0) ? props.PineA : props.PineB);
                float sc = 1.05f + (float)rng.NextDouble() * 1.45f;
                float ny = Mathf.Clamp(BattleTerrainHeight.SampleNormal(x, z).y, 0.35f, 1f);
                float tanSlope = Mathf.Sqrt(1f - ny * ny) / ny;
                var extTree = PlaceProp(pf, extTrees.transform, x, z, (float)rng.NextDouble() * 360f, sc, -(0.55f + tanSlope * 1.85f * sc));
                AddCapsuleCol(extTree, 0.45f, 5.5f, 2.5f);
            }

            var extRocks = new GameObject("ValleyBoulders");
            extRocks.transform.SetParent(outer.transform, false);
            for (int i = 0; i < 110; i++)
            {
                float x = ((float)rng.NextDouble() * 2f - 1f) * 300f;
                float z = ((float)rng.NextDouble() * 2f - 1f) * 300f;
                if (Mathf.Abs(x) < 58f && Mathf.Abs(z) < 58f) continue;
                if (BattleTerrainHeight.SampleRoadDistance(x, z) < 14f && Mathf.Abs(z) < 210f) continue;
                if (new Vector2(x, z + 110f).magnitude < 50f || new Vector2(x, z - 114f).magnitude < 56f) continue;
                float sc = 1.3f + (float)rng.NextDouble() * 3.0f;
                var r = PlaceProp(i % 2 == 0 ? props.BoulderA : props.BoulderB, extRocks.transform, x, z, (float)rng.NextDouble() * 360f, sc, -0.42f * sc);
                if (r != null)
                {
                    r.transform.localScale = Vector3.Scale(r.transform.localScale, new Vector3(1.15f, 0.76f, 0.96f));
                    AddSphereCol(r, 0.85f);
                }
            }
            for (int i = 0; i < 42; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * (28f + (float)rng.NextDouble() * 220f);
                float z = BattleTerrainHeight.SampleCreekCenterZ(x) + ((float)rng.NextDouble() * 2f - 1f) * 5.2f;
                PlaceProp(i % 2 == 0 ? props.BoulderA : props.BoulderB, extRocks.transform, x, z, (float)rng.NextDouble() * 360f, 0.65f + (float)rng.NextDouble() * 1.35f, -0.18f, "OuterRiverBoulder");
            }
        }

        private static void AddBattlefieldClutter(Transform parent, MaterialBank mats, PropBank props, System.Random rng)
        {
            var clutter = new GameObject("BattlefieldClutter");
            clutter.transform.SetParent(parent, false);

            // Military supply clusters (framed crate + stacked crate/barrel + cinched grain sacks) beside camp gates & tents
            Vector3[] crateSpots =
            {
                new(-10.8f, 0f, -23.8f), new(10.6f, 0f, -24.0f),
                new(-4.8f, 0f, -26.8f), new(4.9f, 0f, -26.5f),
                new(-10.6f, 0f, 17.6f), new(10.9f, 0f, 17.2f),
                new(-4.8f, 0f, 21.8f), new(5.1f, 0f, 21.5f),
            };
            foreach (Vector3 sp in crateSpots)
            {
                float yaw = (float)rng.NextDouble() * 360f;
                float sc = 0.88f + (float)rng.NextDouble() * 0.22f;
                var c1 = PlaceProp(props.SupplyCrate, clutter.transform, sp.x, sp.z, yaw, sc, -0.02f, "SupplyCrate");
                AddBoxCol(c1, new Vector3(0.95f, 0.92f, 0.95f), new Vector3(0f, 0.46f, 0f));

                if (rng.NextDouble() > 0.30)
                {
                    PlaceProp(props.SupplyBarrel, clutter.transform, sp.x + 1.05f, sp.z - 0.35f, yaw + 40f, 0.92f, -0.02f, "SupplyBarrel");
                }
                if (rng.NextDouble() > 0.25)
                {
                    PlaceProp(props.GrainSack, clutter.transform, sp.x - 0.85f, sp.z + 0.42f, yaw + 110f, 0.88f, -0.03f, "GrainSack");
                    PlaceProp(props.GrainSack, clutter.transform, sp.x - 0.42f, sp.z + 0.78f, yaw + 175f, 0.78f, -0.03f, "GrainSack");
                }
            }

            // A-frame military spear racks flanking both commander pavilions & watchtowers
            Vector3[] rackSpots =
            {
                new(-3.9f, 20.6f, 22f), new(4.3f, 20.6f, -22f),
                new(-10.4f, 19.8f, 12f), new(10.4f, 19.8f, -12f),
                new(-4.4f, -25.4f, 160f), new(4.2f, -25.4f, -160f),
            };
            foreach (Vector3 rs in rackSpots)
            {
                PlaceProp(props.WeaponRack, clutter.transform, rs.x, rs.y, rs.z, 1.0f, -0.02f, "WeaponRack");
            }

            // Angled planted broken spears along the bridge approaches & muddy skirmish banks
            Vector2[] spearSpots =
            {
                new(-4.8f, -6.4f), new(5.1f, -5.8f), new(-5.4f, 3.2f), new(5.3f, 2.9f),
                new(-8.2f, -8.2f), new(7.9f, -4.6f), new(-7.6f, 4.3f), new(8.4f, 4.8f),
                new(-4.5f, -10.8f), new(4.7f, -11.2f), new(-4.9f, 7.6f), new(4.6f, 7.9f),
            };
            foreach (Vector2 sp in spearSpots)
            {
                if (BattleTerrainHeight.SampleCreekSignedDist(sp.x, sp.y) < 0.9f) continue;
                float y = BattleTerrainHeight.SampleGroundHeight(sp.x, sp.y);
                float len = 1.45f + (float)rng.NextDouble() * 0.75f;
                var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                shaft.name = "BrokenSpear";
                shaft.transform.SetParent(clutter.transform, false);
                shaft.transform.position = new Vector3(sp.x, y + len * 0.42f, sp.y);
                shaft.transform.rotation = Quaternion.Euler((float)(rng.NextDouble() * 34 - 17), (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() * 34 - 17));
                shaft.transform.localScale = new Vector3(0.045f, len * 0.5f, 0.045f);
                shaft.GetComponent<Renderer>().sharedMaterial = mats.TimberWood;
                UnityEngine.Object.DestroyImmediate(shaft.GetComponent<Collider>());
            }
        }

        private static void AddBoxCol(GameObject go, Vector3 size, Vector3 center)
        {
            if (go == null) return;
            var bc = go.AddComponent<BoxCollider>();
            bc.size = size;
            bc.center = center;
        }

        private static void AddCapsuleCol(GameObject go, float radius, float height, float centerY)
        {
            if (go == null) return;
            var cc = go.AddComponent<CapsuleCollider>();
            cc.radius = radius;
            cc.height = height;
            cc.center = new Vector3(0f, centerY, 0f);
        }

        private static void AddSphereCol(GameObject go, float radius)
        {
            if (go == null) return;
            var sc = go.AddComponent<SphereCollider>();
            sc.radius = radius;
        }

        private static void CreatePalisadeRow(Transform parent, Material barkMat, Material woodMat, Mesh stakeMesh, float xStart, float xEnd, float z)
        {
            for (float x = xStart; x <= xEnd; x += 0.42f)
            {
                var go = new GameObject("Stake");
                go.transform.SetParent(parent, false);
                go.transform.position = new Vector3(x, BattleTerrainHeight.SampleGroundHeight(x, z) - 0.35f, z);
                go.transform.localScale = new Vector3(1f, 0.96f + ((Mathf.Abs(x) * 3.7f) % 0.22f), 1f);
                go.AddComponent<MeshFilter>().sharedMesh = stakeMesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = barkMat; r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
            }
            // Terrain-following segmented cross-beams + solid wall colliders every ~3m
            float totalLen = Mathf.Abs(xEnd - xStart);
            int segs = Mathf.Max(1, Mathf.CeilToInt(totalLen / 3.0f));
            for (int s = 0; s < segs; s++)
            {
                float x0 = Mathf.Lerp(xStart, xEnd, s / (float)segs);
                float x1 = Mathf.Lerp(xStart, xEnd, (s + 1) / (float)segs);
                float y0 = BattleTerrainHeight.SampleGroundHeight(x0, z);
                float y1 = BattleTerrainHeight.SampleGroundHeight(x1, z);
                Vector3 p0 = new Vector3(x0, y0 + 1.55f, z + 0.14f);
                Vector3 p1 = new Vector3(x1, y1 + 1.55f, z + 0.14f);
                Vector3 diff = p1 - p0;

                var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
                beam.name = "PalisadeBeam";
                beam.transform.SetParent(parent, false);
                beam.transform.position = (p0 + p1) * 0.5f;
                beam.transform.rotation = Quaternion.FromToRotation(Vector3.right, diff.normalized);
                beam.transform.localScale = new Vector3(diff.magnitude + 0.25f, 0.19f, 0.14f);
                beam.GetComponent<Renderer>().sharedMaterial = woodMat;
                UnityEngine.Object.DestroyImmediate(beam.GetComponent<Collider>());

                var colGo = new GameObject("PalisadeCollider");
                colGo.transform.SetParent(parent, false);
                colGo.transform.position = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f + 1.5f, z);
                colGo.transform.rotation = Quaternion.FromToRotation(Vector3.right, diff.normalized);
                var bc = colGo.AddComponent<BoxCollider>();
                bc.size = new Vector3(diff.magnitude + 0.2f, 3.4f, 0.55f);
            }
        }

        private static void CreateWarBanner(Transform parent, MaterialBank mats, Mesh clothMesh, float x, float z, bool ally)
        {
            var go = new GameObject(ally ? "Banner_Han" : "Banner_Wei");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(x, BattleTerrainHeight.SampleGroundHeight(x, z), z);

            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.transform.SetParent(go.transform, false);
            pole.transform.localPosition = new Vector3(0f, 3.0f, 0f);
            pole.transform.localScale = new Vector3(0.09f, 3.0f, 0.09f);
            pole.GetComponent<Renderer>().sharedMaterial = mats.TimberWood;
            UnityEngine.Object.DestroyImmediate(pole.GetComponent<Collider>());

            var finial = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            finial.transform.SetParent(go.transform, false);
            finial.transform.localPosition = new Vector3(0f, 6.08f, 0f);
            finial.transform.localScale = Vector3.one * 0.22f;
            finial.GetComponent<Renderer>().sharedMaterial = mats.Gold;
            UnityEngine.Object.DestroyImmediate(finial.GetComponent<Collider>());

            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.transform.SetParent(go.transform, false);
            bar.transform.localPosition = new Vector3(0.64f, 5.62f, 0f);
            bar.transform.localScale = new Vector3(1.32f, 0.07f, 0.07f);
            bar.GetComponent<Renderer>().sharedMaterial = mats.Gold;
            UnityEngine.Object.DestroyImmediate(bar.GetComponent<Collider>());

            var cloth = new GameObject("Cloth");
            cloth.transform.SetParent(go.transform, false);
            cloth.transform.localPosition = new Vector3(0.64f, 4.12f, 0f);
            cloth.AddComponent<MeshFilter>().sharedMesh = clothMesh;
            var r = cloth.AddComponent<MeshRenderer>();
            r.sharedMaterial = ally ? mats.BannerAlly : mats.BannerEnemy;
            r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
        }

        private static void AddBrazierFire(Transform parent, Material fireMat, Material smokeMat)
        {
            var ltGo = new GameObject("FireLight");
            ltGo.transform.SetParent(parent, false);
            ltGo.transform.localPosition = new Vector3(0f, 1.58f, 0f);
            var lt = ltGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.56f, 0.18f);
            lt.intensity = 10.5f;
            lt.range = 10.5f;
            lt.shadows = LightShadows.None;
            ltGo.AddComponent<BrazierFlicker>();

            var fxGo = new GameObject("FlameFX");
            fxGo.transform.SetParent(parent, false);
            fxGo.transform.localPosition = new Vector3(0f, 1.24f, 0f);
            var ps = fxGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.78f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.40f, 0.70f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.88f, 0.42f, 0.95f), new Color(1f, 0.42f, 0.08f, 0.90f));
            main.prewarm = true;
            var em = ps.emission; em.rateOverTime = 46f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 7f; sh.radius = 0.24f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            var sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.06f));
            var col = ps.colorOverLifetime; col.enabled = true;
            var fg = new Gradient();
            fg.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.94f, 0.62f), 0f), new GradientColorKey(new Color(1f, 0.44f, 0.08f), 0.5f), new GradientColorKey(new Color(0.75f, 0.10f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = fg;
            fxGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = fireMat;

            // Rising bright golden ember sparks
            var spGo = new GameObject("EmberSparksFX");
            spGo.transform.SetParent(parent, false);
            spGo.transform.localPosition = new Vector3(0f, 1.32f, 0f);
            var sps = spGo.AddComponent<ParticleSystem>();
            sps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var sm = sps.main;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.8f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 3.6f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.075f);
            sm.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.48f, 1f), new Color(1f, 0.52f, 0.12f, 1f));
            sm.maxParticles = 32;
            sm.prewarm = true;
            var sem = sps.emission; sem.rateOverTime = 14f;
            var ssh = sps.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 16f; ssh.radius = 0.28f;
            ssh.rotation = new Vector3(-90f, 0f, 0f);
            var svel = sps.velocityOverLifetime; svel.enabled = true; svel.x = 0.65f;
            var ssol = sps.sizeOverLifetime; ssol.enabled = true; ssol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
            spGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = fireMat;

            // Subtle wisp of dark-gray woodsmoke rising from each brazier
            var smGo = new GameObject("BrazierSmokeFX");
            smGo.transform.SetParent(parent, false);
            smGo.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            var bps = smGo.AddComponent<ParticleSystem>();
            bps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var bm = bps.main;
            bm.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 2.8f);
            bm.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            bm.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            bm.startColor = new Color(0.28f, 0.26f, 0.24f, 0.22f);
            bm.maxParticles = 20;
            bm.prewarm = true;
            var bem = bps.emission; bem.rateOverTime = 6f;
            var bsh = bps.shape; bsh.shapeType = ParticleSystemShapeType.Cone; bsh.angle = 14f; bsh.radius = 0.22f;
            bsh.rotation = new Vector3(-90f, 0f, 0f);
            var bvel = bps.velocityOverLifetime; bvel.enabled = true; bvel.x = 0.75f;
            var bsol = bps.sizeOverLifetime; bsol.enabled = true; bsol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.1f));
            var bcol = bps.colorOverLifetime; bcol.enabled = true;
            var bg = new Gradient();
            bg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.28f, 0.22f), new GradientAlphaKey(0f, 1f) });
            bcol.color = bg;
            smGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = smokeMat;
        }

        private static void AddAtmosphericVfx(Transform root, Material partMat, Material leafMat)
        {
            // 1. Subtle drifting golden dust motes over the sunlit valley
            var dustGo = new GameObject("BattlefieldDust");
            dustGo.transform.SetParent(root, false);
            dustGo.transform.position = new Vector3(0f, 2.8f, 0f);
            var dps = dustGo.AddComponent<ParticleSystem>();
            dps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var dm = dps.main;
            dm.startLifetime = 8f;
            dm.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.9f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            dm.startColor = new Color(0.96f, 0.86f, 0.64f, 0.32f);
            dm.maxParticles = 180;
            dm.prewarm = true;
            var dem = dps.emission; dem.rateOverTime = 22f;
            var dsh = dps.shape; dsh.shapeType = ParticleSystemShapeType.Box; dsh.scale = new Vector3(36f, 6f, 44f);
            var dvel = dps.velocityOverLifetime; dvel.enabled = true; dvel.x = 0.85f; dvel.y = 0.08f;
            dustGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = partMat;

            // 2. Distant billowing campfire smoke plumes rising behind the Wei fortress
            Vector3[] smokePos = { new(-11f, BattleTerrainHeight.SampleGroundHeight(-11f, 25f) + 1f, 25f), new(12f, BattleTerrainHeight.SampleGroundHeight(12f, 27f) + 1f, 27f) };
            foreach (Vector3 sp in smokePos)
            {
                var sGo = new GameObject("CampSmokePlume");
                sGo.transform.SetParent(root, false);
                sGo.transform.position = sp;
                var sps = sGo.AddComponent<ParticleSystem>();
                sps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var sm = sps.main;
                sm.startLifetime = 9f;
                sm.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
                sm.startSize = new ParticleSystem.MinMaxCurve(1.8f, 3.6f);
                sm.startColor = new Color(0.56f, 0.52f, 0.46f, 0.24f);
                sm.maxParticles = 48;
                sm.prewarm = true;
                var sem = sps.emission; sem.rateOverTime = 5f;
                var ssh = sps.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 12f; ssh.radius = 0.8f;
                ssh.rotation = new Vector3(-90f, 0f, 0f);
                var svel = sps.velocityOverLifetime; svel.enabled = true; svel.x = 1.2f; svel.y = 0.4f;
                var ssol = sps.sizeOverLifetime; ssol.enabled = true; ssol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.4f));
                var scol = sps.colorOverLifetime; scol.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.32f, 0.2f), new GradientAlphaKey(0f, 1f) });
                scol.color = g;
                sGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = partMat;
            }

            // 3. Petalwake swirling pastel sakura & wildflower petals drifting across the sunlit valley
            var leafGo = new GameObject("FallingLeaves");
            leafGo.transform.SetParent(root, false);
            leafGo.transform.position = new Vector3(-6f, 5.8f, -2f);
            var lps = leafGo.AddComponent<ParticleSystem>();
            lps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var lm = lps.main;
            lm.startLifetime = new ParticleSystem.MinMaxCurve(6f, 11f);
            lm.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            lm.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            lm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            lm.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.78f, 0.86f, 0.96f), new Color(1.0f, 0.96f, 0.84f, 0.92f));
            lm.maxParticles = 140;
            lm.prewarm = true;
            var lem = lps.emission; lem.rateOverTime = 18f;
            var lsh = lps.shape; lsh.shapeType = ParticleSystemShapeType.Box; lsh.scale = new Vector3(34f, 5f, 44f);
            var lvel = lps.velocityOverLifetime; lvel.enabled = true; lvel.x = 2.15f; lvel.y = -0.48f; lvel.z = 0.35f;
            var lrot = lps.rotationOverLifetime; lrot.enabled = true; lrot.z = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);
            var lcol = lps.colorOverLifetime; lcol.enabled = true;
            var lg = new Gradient();
            lg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(1f, 0.85f), new GradientAlphaKey(0f, 1f) });
            lcol.color = lg;
            leafGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = leafMat != null ? leafMat : partMat;
        }

        private static GameObject SpawnPreview(GameObject prefab, Transform parent, Vector3 pos, float yaw, string name)
        {
            pos.y = BattleTerrainHeight.SampleHeight(pos.x, pos.z);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            inst.name = name;
            inst.transform.position = pos;
            inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return inst;
        }

        internal static void PoseActor(GameObject actor, string stateName, float normTime)
        {
            if (actor == null) return;
            var anim = actor.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.runtimeAnimatorController != null)
            {
                var prevCull = anim.cullingMode;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.Rebind();
                anim.Play(stateName, 0, normTime);
                anim.Update(0.016f);
                anim.Update(0f);
                anim.cullingMode = prevCull;
            }
            var spring = actor.GetComponentInChildren<SecondarySpringBone>(true);
            if (spring != null) spring.StepPreview(20, 0.02f, 0.5f + normTime);
        }

        [MenuItem("RiverMarch/3. Cold-Boot Verify Capture")]
        public static void CaptureOnly()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/RiverMarchBattleProfile.asset");
            int validComps = 0;
            if (profile != null)
            {
                foreach (var c in profile.components) if (c != null) validComps++;
            }
            Debug.Log($"[ColdBootVerify] VolumeProfile validComponents={validComps}/{(profile != null ? profile.components.Count : 0)}");
            var city = AssetDatabase.LoadAssetAtPath<VolumeProfile>(RiverMarch.City.CityLightingPreset.VolumeProfileAssetPath);
            if (!city || !city.TryGet<Tonemapping>(out _) || !city.TryGet<ColorAdjustments>(out _) ||
                !city.TryGet<Bloom>(out _) || !city.TryGet<Vignette>(out _))
                throw new InvalidOperationException("City grading is missing required volume components.");
            Debug.Log($"[ColdBootVerify] City VolumeProfile validComponents={city.components.FindAll(c => c).Count}/{city.components.Count}");
            CaptureVerificationScreenshots();
            RiverMarchCampaignSetup.CaptureCampaignScreenshots();
            // Also verify pixel brightness of verify_hud_preview.png isn't blown out white!
            if (File.Exists("verify_hud_preview.png"))
            {
                var check = new Texture2D(2, 2);
                check.LoadImage(File.ReadAllBytes("verify_hud_preview.png"));
                Color32[] px = check.GetPixels32();
                int whiteCount = 0;
                double sumR = 0, sumG = 0, sumB = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    sumR += px[i].r; sumG += px[i].g; sumB += px[i].b;
                    if (px[i].r > 250 && px[i].g > 250 && px[i].b > 250) whiteCount++;
                }
                Debug.Log($"[ColdBootVerify] verify_hud_preview meanRGB=({sumR / px.Length:F1},{sumG / px.Length:F1},{sumB / px.Length:F1}) whiteFrac={whiteCount / (double)px.Length:P2}");
                UnityEngine.Object.DestroyImmediate(check);
            }
        }

        internal static void TuneBattleLighting()
        {
            // Keep non-battle scenes on their original volume profile.
            const string profilePath = "Assets/ThirdParty/Synty/Generated/ValleyLight.asset";
            var volume = GameObject.Find("Global Volume").GetComponent<Volume>();
            if (!File.Exists(profilePath) && !AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(volume.sharedProfile),profilePath))
                throw new IOException("Cannot clone battle volume");
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            volume.sharedProfile = profile;
            if (profile.TryGet(out ColorAdjustments color))
            {
                color.postExposure.Override(.14f);
                color.contrast.Override(7f);
                color.saturation.Override(7f);
            }
            if (profile.TryGet(out Bloom bloom))
            {
                bloom.threshold.Override(1.14f);
                bloom.intensity.Override(.15f);
                bloom.clamp.Override(6f);
            }
            if (profile.TryGet(out MotionBlur blur)) blur.active = false;
            if (profile.TryGet(out Vignette vignette)) vignette.intensity.Override(.06f);
            foreach (var component in profile.components) EditorUtility.SetDirty(component);
            var sun = GameObject.Find("SunLight").GetComponent<Light>();
            sun.intensity = 2.48f;
            sun.shadowStrength = .74f;
            sun.shadowNormalBias = .18f;
            sun.color = new Color(1f, .96f, .86f);
            RenderSettings.ambientSkyColor = new Color(.65f, .79f, .96f);
            RenderSettings.ambientEquatorColor = new Color(.78f, .81f, .85f);
            RenderSettings.ambientGroundColor = new Color(.58f, .53f, .44f);
        }

        public static void CaptureBattleArt()
        {
            if (!BattleArt.Load()) throw new InvalidOperationException("Missing local BattleArt catalog");
            CaptureVerificationScreenshots();
        }

        private static void CaptureVerificationScreenshots()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var art = BattleArt.Load();
            DynamicGI.UpdateEnvironment();
            UnityEngine.Object.FindAnyObjectByType<BattlefieldAtmosphere>()?.Apply();
            var probe = UnityEngine.Object.FindAnyObjectByType<ReflectionProbe>();
            if (probe != null) probe.RenderProbe();

            BattleGrassRenderer[] grassFields = UnityEngine.Object.FindObjectsByType<BattleGrassRenderer>();
            for (int i = 0; i < grassFields.Length; i++) grassFields[i]?.RebuildBatches();

            // Pre-simulate brazier flames, campfire smoke & dust motes so GPU captures live roaring fire & plumes!
            foreach (ParticleSystem ps in UnityEngine.Object.FindObjectsByType<ParticleSystem>())
            {
                ps.Simulate(2.2f, true, true);
            }

            var previewRoot = GameObject.Find("PreviewActors");
            if (previewRoot != null)
            {
                int idx = 0;
                foreach (Transform child in previewRoot.transform)
                    PoseActor(child.gameObject, "idle", (idx++ * 0.19f) % 1f);
            }

            Camera mainCam = Camera.main;
            RenderCameraToPng(mainCam, grassFields, "verify_gameplay_view.png", 1920, 1080, warmUp: true);

            // Live Chinese Mobile HUD preview over the real 3D battlefield
            var hudGo = new GameObject("TempVerifyHUD");
            var hud = hudGo.AddComponent<MobileTouchHUD>();
            hud.BuildHudIfNeeded();
            hud.SetHeroInfo("韩朔 · 北地游骑", 0.86f, 0.92f, 7);
            hud.SetArmyCounts(32, 40, ArmyOrder.Hold, 1);
            hud.SetQualityLabel("高·精画 60FPS");
            hud.SetBossBar(true, "李典", 0.78f);
            hud.SetCombo(12);
            var previewDots = new List<Vector4>();
            for (int i = 0; i < 12; i++) previewDots.Add(new Vector4(-8f + i * 1.45f, -16f - (i % 2) * 2.2f, 0f, 0f));
            for (int i = 0; i < 12; i++) previewDots.Add(new Vector4(-8f + i * 1.45f, 9.5f + (i % 2) * 2.0f, i % 4 == 0 ? 2f : 1f, 0f));
            previewDots.Add(new Vector4(0f, 14.5f, 3f, 0f));
            hud.UpdateRadar(new Vector3(0f, 0f, -13.2f), Vector3.forward, previewDots);
            var canvas = hudGo.GetComponentInChildren<Canvas>(true);
            if (canvas != null && mainCam != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = mainCam;
                canvas.planeDistance = 1.0f;
            }
            Canvas.ForceUpdateCanvases();
            RenderCameraToPng(mainCam, grassFields, "verify_hud_preview.png", 1280, 720, warmUp: false);

            // Victory banner verification overlay
            hud.SetBossBar(false, "", 0f);
            hud.SetCombo(0);
            hud.SetArmyCounts(24, 0, ArmyOrder.Hold, 1);
            hud.ShowVictory(1, 17, 24, 14);
            Canvas.ForceUpdateCanvases();
            RenderCameraToPng(mainCam, grassFields, "verify_victory_hud.png", 1280, 720, warmUp: false);

            // Defeat banner verification overlay
            hud.ShowDefeat(1, 9, 11);
            Canvas.ForceUpdateCanvases();
            RenderCameraToPng(mainCam, grassFields, "verify_defeat_hud.png", 1280, 720, warmUp: false);
            UnityEngine.Object.DestroyImmediate(hudGo);

            // Wide scenic establishing shot from elevated hillside showing bridge, creek, pines, watchtowers, tents & mountains!
            var camGo = new GameObject("VerifyShowcaseCam");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 46f;
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = 950f;
            var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
            urpCam.renderPostProcessing = true;
            urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            urpCam.antialiasingQuality = AntialiasingQuality.High;

            cam.transform.position = new Vector3(-12.5f, BattleTerrainHeight.SampleGroundHeight(-12.5f, -13.5f) + 5.8f, -13.5f);
            cam.transform.LookAt(new Vector3(1.5f, 1.4f, 4.0f));
            RenderCameraToPng(cam, grassFields, "verify_bridge_scenic.png", 1280, 720, warmUp: false);

            // Exact close-up of EnemyWatchtower_L + Palisade + Tent + FireBrazier (matches user's screenshot angle!)
            cam.transform.position = new Vector3(-12.8f, BattleTerrainHeight.SampleGroundHeight(-12.8f, 10.5f) + 2.8f, 10.5f);
            cam.transform.LookAt(new Vector3(-12.2f, BattleTerrainHeight.SampleGroundHeight(-12.2f, 19.0f) + 2.1f, 19.0f));
            RenderCameraToPng(cam, grassFields, "verify_camp_closeup.png", 1280, 720, warmUp: false);

            // Dedicated close-up of the upgraded Wei Commander Pavilion, spear racks, supply cluster & banners!
            cam.fieldOfView = 40f;
            cam.transform.position = new Vector3(-2.6f, BattleTerrainHeight.SampleGroundHeight(-2.6f, 13.8f) + 2.8f, 13.8f);
            cam.transform.LookAt(new Vector3(0.2f, BattleTerrainHeight.SampleGroundHeight(0.2f, 24.5f) + 2.2f, 24.5f));
            RenderCameraToPng(cam, grassFields, "verify_tent_closeup.png", 1280, 720, warmUp: false);

            // Dedicated sunlit close-up lineup showcasing all 5 new modular soldier variants & 4 weathered faces!
            var showcaseRoot = new GameObject("TempSoldierShowcase");
            GameObject allyPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Soldiers/AllySoldier.prefab");
            GameObject enemyPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Soldiers/EnemySoldier.prefab");
            GameObject archerPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Soldiers/EnemyArcher.prefab");
            if (art)
            {
                allyPf = art.ally;
                enemyPf = art.enemy;
                archerPf = art.archer;
            }
            if (allyPf != null && enemyPf != null && archerPf != null)
            {
                void SpawnShow(GameObject pf, float x, int faceIdx, bool isSpear, bool isElite, string pose, float tNorm)
                {
                    var g = SpawnPreview(pf, showcaseRoot.transform, new Vector3(x, 0f, -2.0f), 180f, $"Show_{x}");
                    foreach (Transform t in g.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "Helmet_Doumou") t.gameObject.SetActive(!isElite);
                        else if (t.name == "Helmet_Plumed") t.gameObject.SetActive(isElite);
                        else if (t.name == "Weapon_Huanshoudao") t.gameObject.SetActive(!isSpear);
                        else if (t.name == "Weapon_Shield") t.gameObject.SetActive(!isSpear);
                        else if (t.name == "Weapon_Spear") t.gameObject.SetActive(isSpear);
                        else if (t.name == "Gear_BackFlag") t.gameObject.SetActive(isElite);
                    }
                    var mpb = new MaterialPropertyBlock();
                    foreach (Renderer r in g.GetComponentsInChildren<Renderer>(true))
                    {
                        bool isBody = r is SkinnedMeshRenderer && r.gameObject.name.StartsWith("Soldier_Body", StringComparison.OrdinalIgnoreCase);
                        mpb.SetVector("_SoldierData", new Vector4(faceIdx, 1.0f, 0f, isBody ? 0.55f : 0f));
                        r.SetPropertyBlock(mpb);
                    }
                    PoseActor(g, pose, tNorm);
                }

                // Placed atop the sunlit arched bridge facing south toward the low-afternoon sun (clean frontal lighting!)
                SpawnShow(allyPf, -2.1f, 0, false, false, "idle", 0.1f);
                SpawnShow(allyPf, -1.05f, 1, true, true, "idle", 0.35f);
                SpawnShow(enemyPf, 0.0f, 2, false, false, "idle", 0.55f);
                SpawnShow(enemyPf, 1.05f, 3, false, true, "idle", 0.75f);
                SpawnShow(archerPf, 2.1f, 1, false, false, "idle", 0.25f);

                float deckY = BattleTerrainHeight.SampleHeight(0f, -2.0f);
                cam.fieldOfView = 35f;
                cam.transform.position = new Vector3(0.0f, deckY + 1.52f, -7.8f);
                cam.transform.LookAt(new Vector3(0.0f, deckY + 1.18f, -2.0f));
                RenderCameraToPng(cam, grassFields, "verify_soldier_closeup.png", 1280, 720, warmUp: false);

                // Tight head/chest bust shot of the 4 weathered faces, helmets & lamellar cuirass!
                cam.transform.position = new Vector3(-0.35f, deckY + 1.68f, -5.0f);
                cam.transform.LookAt(new Vector3(-0.35f, deckY + 1.52f, -2.0f));
                RenderCameraToPng(cam, grassFields, "verify_soldier_faces.png", 1280, 720, warmUp: false);
            }
            UnityEngine.Object.DestroyImmediate(showcaseRoot);

            // Dedicated 3-general V2 showcase (front idle, back idle, combat action poses + Lu Qingheng close-up!)
            var genRoot = new GameObject("TempGeneralShowcase");
            string[] gNames = GetGeneralNames();
            float gDeckY = BattleTerrainHeight.SampleHeight(0f, -2.0f);
            void BuildGeneralLineup(float yaw, string[] poses, float[] times, bool luDrawBlade = false)
            {
                for (int i = genRoot.transform.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.DestroyImmediate(genRoot.transform.GetChild(i).gameObject);
                float[] xs = { -1.55f, 0.0f, 1.55f };
                for (int i = 0; i < gNames.Length; i++)
                {
                    var pf = art ? art.generals[i] : AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Generals/{gNames[i]}.prefab");
                    if (pf == null) continue;
                    var inst = SpawnPreview(pf, genRoot.transform, new Vector3(xs[i], 0f, -2.0f), yaw, $"ShowGen_{gNames[i]}");
                    if (i == 2)
                    {
                        Transform hb = FindDeepChild(inst.transform, "Weapon_LuBlade");
                        Transform sb = FindDeepChild(inst.transform, "Weapon_LuBlade_Hip");
                        if (hb != null && sb != null)
                        {
                            hb.gameObject.SetActive(luDrawBlade);
                            sb.gameObject.SetActive(!luDrawBlade);
                        }
                    }
                    PoseActor(inst, poses[i], times[i]);
                }
            }
            cam.fieldOfView = 34f;
            cam.transform.position = new Vector3(0.0f, gDeckY + 1.38f, -7.2f);
            cam.transform.LookAt(new Vector3(0.0f, gDeckY + 1.12f, -2.0f));
            BuildGeneralLineup(180f, new[] { "idle", "idle", "idle" }, new[] { 0.1f, 0.35f, 0.6f });
            RenderCameraToPng(cam, grassFields, "verify_generals_front.png", 1280, 720, warmUp: false);

            BuildGeneralLineup(0f, new[] { "idle", "idle", "idle" }, new[] { 0.1f, 0.35f, 0.6f });
            RenderCameraToPng(cam, grassFields, "verify_generals_back.png", 1280, 720, warmUp: false);

            BuildGeneralLineup(162f, new[] { "right", "guard_up", "bow_draw" }, new[] { 0.42f, 0.45f, 0.50f });
            RenderCameraToPng(cam, grassFields, "verify_generals_action.png", 1280, 720, warmUp: false);

            // Ultra-tight sunlit bust close-up of all 3 generals' independent HD Head slots & crisp facial features!
            BuildGeneralLineup(180f, new[] { "idle", "idle", "idle" }, new[] { 0.25f, 0.30f, 0.35f });
            float[] bustXs = { -1.24f, 0.0f, 1.08f };
            float[] bustYaws = { 158f, 162f, 184f };
            for (int i = 0; i < genRoot.transform.childCount && i < bustXs.Length; i++)
            {
                Transform ch = genRoot.transform.GetChild(i);
                ch.position = new Vector3(bustXs[i], gDeckY, -2.0f);
                ch.rotation = Quaternion.Euler(0f, bustYaws[i], 0f);
            }
            cam.fieldOfView = 28f;
            cam.transform.position = new Vector3(-0.02f, gDeckY + 1.54f, -4.95f);
            cam.transform.LookAt(new Vector3(-0.02f, gDeckY + 1.48f, -2.0f));
            RenderCameraToPng(cam, grassFields, "verify_generals_heads_closeup.png", 1280, 720, warmUp: false);

            // Tight close-up of Lu Qingheng (front idle + mid-slash verifying ZERO skirt/hand gluing & drawn blade!)
            for (int i = genRoot.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(genRoot.transform.GetChild(i).gameObject);
            var luPf = art ? art.generals[2] : AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Generals/LuQingheng.prefab");
            if (luPf != null)
            {
                var luA = SpawnPreview(luPf, genRoot.transform, new Vector3(-0.78f, 0f, -2.0f), 168f, "Lu_Idle");
                PoseActor(luA, "idle", 0.25f);
                var luB = SpawnPreview(luPf, genRoot.transform, new Vector3(0.78f, 0f, -2.0f), 192f, "Lu_Slash");
                Transform hb = FindDeepChild(luB.transform, "Weapon_LuBlade");
                Transform sb = FindDeepChild(luB.transform, "Weapon_LuBlade_Hip");
                if (hb != null && sb != null) { hb.gameObject.SetActive(true); sb.gameObject.SetActive(false); }
                PoseActor(luB, "right", 0.48f);
                cam.fieldOfView = 32f;
                cam.transform.position = new Vector3(0.0f, gDeckY + 1.18f, -5.6f);
                cam.transform.LookAt(new Vector3(0.0f, gDeckY + 1.00f, -2.0f));
                RenderCameraToPng(cam, grassFields, "verify_luqingheng_closeup.png", 1280, 720, warmUp: false);
            }
            UnityEngine.Object.DestroyImmediate(genRoot);

            UnityEngine.Object.DestroyImmediate(camGo);
        }

        private static void RenderCameraToPng(Camera cam, BattleGrassRenderer[] grassFields, string fileName, int width, int height, bool warmUp)
        {
            if (cam == null) return;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            if (warmUp)
            {
                if (grassFields != null) for (int i = 0; i < grassFields.Length; i++) grassFields[i]?.RenderAll(cam);
                cam.Render();
            }
            if (grassFields != null) for (int i = 0; i < grassFields.Length; i++) grassFields[i]?.RenderAll(cam);
            cam.Render();
            RenderTexture.active = rt;

            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);

            File.WriteAllBytes(fileName, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"[VerifyCapture] Saved {Path.GetFullPath(fileName)} ({width}x{height})");
        }
    }
}

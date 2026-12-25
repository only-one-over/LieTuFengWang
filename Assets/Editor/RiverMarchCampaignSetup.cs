using System.Collections.Generic;
using System.IO;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Title;
using RiverMarch.Town;
using RiverMarch.WorldMap;
using Unity.AI.Navigation;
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
    /// Companion setup pipeline for the RiverMarch campaign & multi-scene mobile migration:
    /// - Imports & remaps the 6 upgraded architectural FBXs (SiegeGatehouse, SiegePortcullis,
    ///   SiegeRampart, CityFort, CityHouse, CityBeacon) onto mobile CC0 PBR materials
    /// - Configures copied WAV SFX and HD general portraits
    /// - Builds & persists WorldMapRelief / WorldMapSea meshes & URP materials
    /// - Builds Assets/Scenes/RiverMarchTitle.unity and Assets/Scenes/WorldMap.unity
    /// - Registers all 3 scenes in EditorBuildSettings (Title -> WorldMap -> MobileBattleSlice)
    /// - Captures cold-boot GPU verification screenshots (verify_title_screen, verify_world_map, verify_world_map_zoom)
    /// </summary>
    public static class RiverMarchCampaignSetup
    {
        private const string TitleScenePath = "Assets/Scenes/RiverMarchTitle.unity";
        private const string WorldMapScenePath = "Assets/Scenes/WorldMap.unity";
        private const string BattleScenePath = "Assets/Scenes/MobileBattleSlice.unity";
        private const string TownScenePath = "Assets/Scenes/TownStreet.unity";
        private const string ArchPrefabDir = "Assets/Prefabs/Architecture";
        private const string MeshDir = "Assets/Art/Environment/Meshes";
        private const string MatDir = "Assets/Art/Materials";
        private const string ProfilePath = "Assets/Settings/RiverMarchBattleProfile.asset";
        private const string SkyMatPath = "Assets/Art/Environment/ThreeKingdoms_Sky.mat";

        public sealed class ArchitectureBank
        {
            public Material CityStone;
            public Material CityPlaster;
            public Material LacquerRed;
            public Material WorldRoad;
            public Material WorldRelief;
            public Material WorldSea;
            public Material WorldFlag;
            public GameObject Gatehouse;
            public GameObject Portcullis;
            public GameObject Rampart;
            public GameObject CityFort;
            public GameObject CityHouse;
            public GameObject CityBeacon;
            public GameObject WarHorse;
        }

        [MenuItem("RiverMarch/World/Rebuild WorldMap Only")]
        public static void RebuildWorldMapOnly()
        {
            Material Mat(string id) => AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_{id}.mat");
            GameObject Prefab(string id) => AssetDatabase.LoadAssetAtPath<GameObject>($"{ArchPrefabDir}/{id}.prefab");
            var bank = new ArchitectureBank
            {
                WorldRelief = Mat("WorldMapRelief"),
                WorldSea = Mat("WorldMapSea"),
                WorldFlag = Mat("WorldMapFlag"),
                WorldRoad = Mat("WorldMapRoad"),
                CityStone = Mat("CityStone"),
                WarHorse = Prefab("WarHorse"),
                Gatehouse = Prefab("SiegeGatehouse"),
                Rampart = Prefab("SiegeRampart"),
                Portcullis = Prefab("SiegePortcullis"),
                CityFort = Prefab("CityFort"),
                CityHouse = Prefab("CityHouse"),
                CityBeacon = Prefab("CityBeacon")
            };

            GameObject[] generals = null;
            GameObject ally = null;
            var art = BattleArtBuilder.Available ? BattleArt.Load() : null;
            if (art)
            {
                BattleArtBuilder.StyleEnvironment(bank, art);
                generals = art.generals;
                ally = art.ally;
                var house = BattleArtBuilder.Building("SM_Bld_Preset_House_01_A_Optimized", 6.4f);
                if (house) bank.CityHouse = house;
            }
            if (generals == null || generals.Length == 0)
            {
                generals = new[]
                {
                    AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Generals/HanShuo/HanShuo.prefab"),
                    AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Generals/ShenHeng/ShenHeng.prefab"),
                    AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Generals/LuQingheng/LuQingheng.prefab"),
                };
            }

            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>(SkyMatPath);
            BuildWorldMapScene(generals, ally, bank, profile, skyMat);
            AssetDatabase.SaveAssets();
            Debug.Log("[RiverMarchCampaignSetup] Rebuilt WorldMap.unity for expanded 2200x1240 fantasy continent (32 settlements).");
        }

        public static void SetupCampaignAndScenes(GameObject[] generalPrefabs, GameObject allySoldierPrefab)
        {
            EnsureDir(ArchPrefabDir);
            EnsureDir(MeshDir);
            EnsureDir(MatDir);
            EnsureDir("Assets/Resources/Architecture");

            ConfigureAudioAndPortraits();
            ArchitectureBank arch = BuildArchitectureMaterialsAndPrefabs();
            PersistArchitectureResources(arch);
            // Register full Build Settings order: Title -> WorldMap -> MobileBattleSlice -> TownStreet.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(TitleScenePath, true),
                new EditorBuildSettingsScene(WorldMapScenePath, true),
                new EditorBuildSettingsScene(BattleScenePath, true),
                new EditorBuildSettingsScene(TownScenePath, true),
                new EditorBuildSettingsScene("Assets/Scenes/BattleLab.unity", true),
            };

            PopulateScenes(arch, generalPrefabs, allySoldierPrefab);
        }

        internal static void RefreshEnvironment(BattleArt art)
        {
            Material Mat(string id) => AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_{id}.mat");
            GameObject Prefab(string id) => AssetDatabase.LoadAssetAtPath<GameObject>($"{ArchPrefabDir}/{id}.prefab");
            var bank = new ArchitectureBank {
                WorldRelief=Mat("WorldMapRelief"), WorldSea=Mat("WorldMapSea"), WorldFlag=Mat("WorldMapFlag"),
                WorldRoad=Mat("WorldMapRoad"), CityStone=Mat("CityStone"), WarHorse=Prefab("WarHorse"),
                Gatehouse=Prefab("SiegeGatehouse"), Rampart=Prefab("SiegeRampart"), Portcullis=Prefab("SiegePortcullis"),
                CityFort=Prefab("CityFort"), CityHouse=Prefab("CityHouse"), CityBeacon=Prefab("CityBeacon")
            };
            PopulateScenes(bank, art.generals, art.ally);
        }

        private static void PopulateScenes(ArchitectureBank arch, GameObject[] generalPrefabs, GameObject allySoldierPrefab)
        {
            var art = BattleArtBuilder.Available ? BattleArt.Load() : null;
            if (art)
            {
                BattleArtBuilder.StyleEnvironment(arch, art);
                generalPrefabs = art.generals;
                allySoldierPrefab = art.ally;
                var house = BattleArtBuilder.Building("SM_Bld_Preset_House_01_A_Optimized", 6.4f);
                if (house) arch.CityHouse = house;
            }

            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>(SkyMatPath);

            BuildTitleScene(generalPrefabs, arch, profile, skyMat);
            BuildWorldMapScene(generalPrefabs, allySoldierPrefab, arch, profile, skyMat);
            BuildTownStreetScene(generalPrefabs, arch, profile, skyMat);
            CuratedAnimsSetup.BuildController();
            ModularHeroForgeSetup.BuildScene();
            HorseProSetup.BuildPrefab();
            TroopForgeSetup.BuildScene();
            AttachFieldDirectorToBattleScene(arch);

            AssetDatabase.SaveAssets();
            Debug.Log("[RiverMarchCampaignSetup] Architecture prefabs, Title & WorldMap scenes rebuilt.");
        }

        private static void EnsureDir(string path)
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        }

        private static Shader FindUrpLit() =>
            Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        private static Material CreateOrLoadMat(string path, Shader shader)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader && shader != null)
            {
                mat.shader = shader;
            }
            mat.enableInstancing = false;
            return mat;
        }

        private static Texture2D LoadTex(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);

        private static void ConfigureLit(Material m, Color col, float metallic, float smooth, float bump, Texture2D baseMap, Texture2D normMap, Vector2? tile = null)
        {
            m.SetColor("_BaseColor", col);
            m.SetColor("_Color", col);
            m.SetFloat("_WorkflowMode", 1f);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.SetFloat("_SpecularHighlights", smooth > 0.08f ? 1f : 0f);
            m.SetTexture("_BaseMap", baseMap);
            if (normMap != null)
            {
                m.SetTexture("_BumpMap", normMap);
                m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
            }
            else
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }
            if (tile.HasValue) m.SetTextureScale("_BaseMap", tile.Value);
            m.enableInstancing = false;
            EditorUtility.SetDirty(m);
        }

        private static void ConfigureAudioAndPortraits()
        {
            string audioDir = "Assets/Resources/Audio";
            if (Directory.Exists(audioDir))
            {
                foreach (string file in Directory.GetFiles(audioDir, "*.*", SearchOption.AllDirectories))
                {
                    if (!file.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".ogg", System.StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".mp3", System.StringComparison.OrdinalIgnoreCase)) continue;
                    string assetPath = file.Replace('\\', '/');
                    var ai = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                    if (ai == null) continue;
                    bool isBgm = assetPath.IndexOf("/Bgm/", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isAmb = assetPath.IndexOf("/Ambience/", System.StringComparison.OrdinalIgnoreCase) >= 0
                              || Path.GetFileNameWithoutExtension(assetPath).Equals("wind", System.StringComparison.OrdinalIgnoreCase);
                    bool isStereo = isBgm || isAmb;

                    ai.forceToMono = !isStereo;
                    ai.ambisonic = false;
                    ai.loadInBackground = false;
                    AudioImporterSampleSettings ss = ai.defaultSampleSettings;
                    ss.loadType = isBgm
                        ? AudioClipLoadType.Streaming
                        : (isAmb ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad);
                    ss.compressionFormat = AudioCompressionFormat.Vorbis;
                    ss.quality = isBgm ? 0.80f : 0.72f;
                    ss.preloadAudioData = !isBgm;
                    ai.defaultSampleSettings = ss;

                    // Disable Unity's blind mono normalize so ffmpeg-calibrated headroom (-18/-22 LUFS, wind -20 dBFS RMS) is preserved.
                    var aiSo = new SerializedObject(ai);
                    SerializedProperty normProp = aiSo.FindProperty("m_Normalize") ?? aiSo.FindProperty("normalize");
                    if (normProp != null && normProp.boolValue)
                    {
                        normProp.boolValue = false;
                        aiSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                    ai.SaveAndReimport();
                }
            }

            string portDir = "Assets/Resources/Portraits";
            if (Directory.Exists(portDir))
            {
                foreach (string file in Directory.GetFiles(portDir, "*.*"))
                {
                    if (!file.EndsWith(".jpg") && !file.EndsWith(".png")) continue;
                    string assetPath = file.Replace('\\', '/');
                    var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                    if (ti == null) continue;
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.mipmapEnabled = false;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.filterMode = FilterMode.Bilinear;
                    ti.maxTextureSize = 512;
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                    ti.alphaSource = TextureImporterAlphaSource.None;
                    ti.SaveAndReimport();
                }
            }
        }

        private static ArchitectureBank BuildArchitectureMaterialsAndPrefabs()
        {
            Texture2D rockD = LoadTex("Assets/Art/CC0/cliff_rock/cliff_rock_diff.jpg") ?? LoadTex("Assets/Art/CC0/cliff_rock/cliff_rock_diff.png");
            Texture2D rockN = LoadTex("Assets/Art/CC0/cliff_rock/cliff_rock_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/cliff_rock/cliff_rock_nor_gl.png");
            Texture2D dirtD = LoadTex("Assets/Art/CC0/dirt_road/dirt_road_diff.jpg") ?? LoadTex("Assets/Art/CC0/dirt_road/dirt_road_diff.png");
            Texture2D dirtN = LoadTex("Assets/Art/CC0/dirt_road/dirt_road_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/dirt_road/dirt_road_nor_gl.png");
            Texture2D woodD = LoadTex("Assets/Art/CC0/timber_wood/timber_wood_diff.jpg") ?? LoadTex("Assets/Art/CC0/timber_wood/timber_wood_diff.png");
            Texture2D woodN = LoadTex("Assets/Art/CC0/timber_wood/timber_wood_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/timber_wood/timber_wood_nor_gl.png");
            Texture2D grassD = LoadTex("Assets/Art/CC0/steppe_grass/steppe_grass_diff.jpg") ?? LoadTex("Assets/Art/CC0/steppe_grass/steppe_grass_diff.png");
            Texture2D grassN = LoadTex("Assets/Art/CC0/steppe_grass/steppe_grass_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/steppe_grass/steppe_grass_nor_gl.png");
            Texture2D waterN = LoadTex("Assets/Art/Environment/Textures/Water_RippleNormal.png");

            _ = woodD;
            Shader lit = FindUrpLit();
            var bank = new ArchitectureBank
            {
                CityStone = CreateOrLoadMat($"{MatDir}/Env_CityStone.mat", lit),
                CityPlaster = CreateOrLoadMat($"{MatDir}/Env_CityPlaster.mat", lit),
                LacquerRed = CreateOrLoadMat($"{MatDir}/Env_LacquerRed.mat", lit),
                WorldRoad = CreateOrLoadMat($"{MatDir}/Env_WorldMapRoad.mat", lit),
                WorldFlag = CreateOrLoadMat($"{MatDir}/Env_WorldMapFlag.mat", lit),
            };

            // Prefer newly staged real 2K PBR terrain textures (with MeadowPBR fallback) for crisp grass, rock, roads & water
            const string meadowDir = "Assets/ThirdParty/Synty/MeadowPBR";
            const string pbrTerrDir = "Assets/ThirdParty/PBRTerrain";
            void EnsureNormal(string rel)
            {
                var ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                if (ti != null && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.SaveAndReimport();
                }
            }
            EnsureNormal($"{pbrTerrDir}/Grass_Normal.png");
            EnsureNormal($"{pbrTerrDir}/Rock_Normal.png");
            EnsureNormal($"{pbrTerrDir}/Road_Normal.png");
            EnsureNormal($"{pbrTerrDir}/Dirt_Normal.png");
            EnsureNormal($"{meadowDir}/WaterNormals_01.png");

            Texture2D mGrassD = LoadTex($"{pbrTerrDir}/Grass_Albedo.png") ?? LoadTex($"{meadowDir}/Grass_Texture_01.png");
            Texture2D mGrassN = LoadTex($"{pbrTerrDir}/Grass_Normal.png") ?? LoadTex($"{meadowDir}/Ground_Normals_01.png");
            Texture2D mRockD = LoadTex($"{pbrTerrDir}/Rock_Albedo.png") ?? LoadTex($"{meadowDir}/RockWall_Texture_01.png");
            Texture2D mRockN = LoadTex($"{pbrTerrDir}/Rock_Normal.png") ?? LoadTex($"{meadowDir}/RockWall_Normals_01.png");
            Texture2D mDirtD = LoadTex($"{pbrTerrDir}/Road_Albedo.png") ?? LoadTex($"{meadowDir}/Dirt_Cracked_Pebbles_Texture_01.png");
            Texture2D mDirtN = LoadTex($"{pbrTerrDir}/Road_Normal.png") ?? LoadTex($"{meadowDir}/Dirt_Cracked_Pebbles_Normals_01.png");
            Texture2D mWaterN = LoadTex($"{meadowDir}/WaterNormals_01.png");
            if (mGrassD != null) grassD = mGrassD;
            if (mGrassN != null) grassN = mGrassN;
            if (mRockD != null) rockD = mRockD;
            if (mRockN != null) rockN = mRockN;
            if (mDirtD != null) dirtD = mDirtD;
            if (mDirtN != null) dirtN = mDirtN;
            if (mWaterN != null) waterN = mWaterN;

            ConfigureLit(bank.CityStone, new Color(0.86f, 0.82f, 0.74f, 1f), 0.0f, 0.12f, 0.35f, null, rockN, new Vector2(1.4f, 1.4f));
            ConfigureLit(bank.CityPlaster, new Color(0.96f, 0.92f, 0.82f, 1f), 0.0f, 0.10f, 0.25f, null, dirtN);
            ConfigureLit(bank.LacquerRed, new Color(0.76f, 0.24f, 0.22f, 1f), 0.0f, 0.30f, 0.45f, null, woodN);
            ConfigureLit(bank.WorldRoad, new Color(0.68f, 0.58f, 0.46f, 1f), 0.0f, 0.06f, 1.85f, dirtD, dirtN, new Vector2(1.0f, 1.0f));
            ConfigureLit(bank.WorldFlag, new Color(0.62f, 0.16f, 0.14f, 1f), 0.0f, 0.20f, 0.0f, null, null);

            Shader reliefSh = Shader.Find("RiverMarch/URP_WorldMapRelief") ?? lit;
            bank.WorldRelief = CreateOrLoadMat($"{MatDir}/Env_WorldMapRelief.mat", reliefSh);
            grassD = LoadTex($"{meadowDir}/Grass_Texture_01.png") ?? grassD;
            if (grassD != null && bank.WorldRelief.HasProperty("_GrassAlbedo")) bank.WorldRelief.SetTexture("_GrassAlbedo", grassD);
            grassN = LoadTex($"{meadowDir}/Ground_Normals_01.png") ?? grassN;
            if (grassN != null && bank.WorldRelief.HasProperty("_GrassNormal")) bank.WorldRelief.SetTexture("_GrassNormal", grassN);
            rockD = LoadTex($"{meadowDir}/RockWall_Texture_01.png") ?? rockD;
            if (rockD != null && bank.WorldRelief.HasProperty("_RockAlbedo")) bank.WorldRelief.SetTexture("_RockAlbedo", rockD);
            rockN = LoadTex($"{meadowDir}/RockWall_Normals_01.png") ?? rockN;
            if (rockN != null && bank.WorldRelief.HasProperty("_RockNormal")) bank.WorldRelief.SetTexture("_RockNormal", rockN);
            if (bank.WorldRelief.HasProperty("_DetailTile")) bank.WorldRelief.SetFloat("_DetailTile", 0.22f);
            if (bank.WorldRelief.HasProperty("_RockTile")) bank.WorldRelief.SetFloat("_RockTile", 0.18f);
            if (bank.WorldRelief.HasProperty("_BumpScale")) bank.WorldRelief.SetFloat("_BumpScale", .64f);
            if (bank.WorldRelief.HasProperty("_TextureMix")) bank.WorldRelief.SetFloat("_TextureMix", .55f);
            if (bank.WorldRelief.HasProperty("_WaterLevel")) bank.WorldRelief.SetFloat("_WaterLevel", 0.25f);
            if (bank.WorldRelief.HasProperty("_ShadowTint")) bank.WorldRelief.SetColor("_ShadowTint", new Color(0.42f, 0.50f, 0.64f, 1f));
            if (bank.WorldRelief.HasProperty("_FogColor")) bank.WorldRelief.SetColor("_FogColor", new Color(0.76f, 0.71f, 0.63f, 1f));
            if (bank.WorldRelief.HasProperty("_FogStrength")) bank.WorldRelief.SetFloat("_FogStrength", 0.10f);
            EditorUtility.SetDirty(bank.WorldRelief);

            Shader waterSh = Shader.Find("RiverMarch/URP_WorldMapWater") ?? lit;
            bank.WorldSea = CreateOrLoadMat($"{MatDir}/Env_WorldMapSea.mat", waterSh);
            if (waterN != null && bank.WorldSea.HasProperty("_NormalMap")) bank.WorldSea.SetTexture("_NormalMap", waterN);
            if (bank.WorldSea.HasProperty("_ShallowColor")) bank.WorldSea.SetColor("_ShallowColor", new Color(0.14f, 0.43f, 0.395f, 1f));
            if (bank.WorldSea.HasProperty("_DeepColor")) bank.WorldSea.SetColor("_DeepColor", new Color(0.055f, 0.19f, 0.265f, 1f));
            if (bank.WorldSea.HasProperty("_FoamColor")) bank.WorldSea.SetColor("_FoamColor", new Color(0.80f, 0.84f, 0.82f, 1f));
            if (bank.WorldSea.HasProperty("_WaveScale")) bank.WorldSea.SetFloat("_WaveScale", 0.42f);
            if (bank.WorldSea.HasProperty("_WaveSpeed")) bank.WorldSea.SetFloat("_WaveSpeed", 0.040f);
            if (bank.WorldSea.HasProperty("_BumpStrength")) bank.WorldSea.SetFloat("_BumpStrength", 0.34f);
            EditorUtility.SetDirty(bank.WorldSea);

            Material mWood = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_CampWood.mat");
            Texture2D roofN = LoadTex("Assets/Art/CC0/roof_tiles/roof_tiles_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/roof_tiles/roof_tiles_nor_gl.png");
            Material mRoof = CreateOrLoadMat($"{MatDir}/Env_CityRoof.mat", lit);
            ConfigureLit(mRoof, new Color(0.20f, 0.23f, 0.28f, 1f), 0.0f, 0.24f, 0.95f, null, roofN);
            Material mIron = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_DarkIron.mat");
            Material mGold = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Weapon_Gold.mat");
            Material mEmber = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_Ember.mat");

            GameObject ImportArch(string name, bool isGatehouse = false, bool isRampart = false, bool isPortcullis = false)
            {
                string fbxPath = $"Assets/Art/Environment/Props/{name}.fbx";
                if (!File.Exists(fbxPath)) return null;
                var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (mi != null)
                {
                    mi.importAnimation = false;
                    mi.importCameras = false;
                    mi.importLights = false;
                    mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_CityStone"), bank.CityStone);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_CityPlaster"), bank.CityPlaster);
                    mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_LacquerRed"), bank.LacquerRed);
                    if (mWood != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_TimberWood"), mWood);
                    if (mRoof != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_RoofTiles"), mRoof);
                    if (mIron != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_DarkIron"), mIron);
                    if (mGold != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_Gold"), mGold);
                    if (mEmber != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_Ember"), mEmber);
                    mi.SaveAndReimport();
                }

                GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (model == null) return null;
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                try
                {
                    inst.name = name;
                    if (isGatehouse)
                    {
                        foreach (float sx in new[] { -8.2f, 8.2f })
                        {
                            var bc = inst.AddComponent<BoxCollider>();
                            bc.center = new Vector3(sx, 3.5f, 0f);
                            bc.size = new Vector3(4.4f, 8.5f, 4.2f);
                        }
                        var top = inst.AddComponent<BoxCollider>();
                        top.center = new Vector3(0f, 10.6f, 0f);
                        top.size = new Vector3(21.5f, 8.8f, 4.4f);
                    }
                    else if (isRampart)
                    {
                        var bc = inst.AddComponent<BoxCollider>();
                        bc.center = new Vector3(0f, 3.5f, 0f);
                        bc.size = new Vector3(6.02f, 8.2f, 4.2f);
                    }
                    else if (isPortcullis)
                    {
                        var bc = inst.AddComponent<BoxCollider>();
                        bc.center = new Vector3(0f, 2.65f, 0f);
                        bc.size = new Vector3(12f, 7.2f, 0.55f);
                    }
                    else
                    {
                        var bc = inst.AddComponent<BoxCollider>();
                        Bounds b = CalcBounds(inst);
                        bc.center = b.center;
                        bc.size = b.size;
                    }
                    string prefabPath = $"{ArchPrefabDir}/{name}.prefab";
                    return PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
                }
                finally
                {
                    Object.DestroyImmediate(inst);
                }
            }

            bank.Gatehouse = ImportArch("SiegeGatehouse", isGatehouse: true);
            bank.Portcullis = ImportArch("SiegePortcullis", isPortcullis: true);
            bank.Rampart = ImportArch("SiegeRampart", isRampart: true);
            bank.CityFort = ImportArch("CityFort");
            bank.CityHouse = ImportArch("CityHouse");
            bank.CityBeacon = ImportArch("CityBeacon");
            bank.WarHorse = BuildWarHorsePrefab(lit, mIron, mGold);
            return bank;
        }

        private static GameObject BuildWarHorsePrefab(Shader lit, Material mIron, Material mGold)
        {
            const string fbxPath = "Assets/Art/Environment/Props/WarHorse.fbx";
            if (!File.Exists(fbxPath)) return null;

            const string coatNormPath = "Assets/Art/Environment/Textures/Horse_Coat_Normal.png";
            if (File.Exists(coatNormPath))
            {
                var nti = AssetImporter.GetAtPath(coatNormPath) as TextureImporter;
                if (nti != null)
                {
                    nti.textureType = TextureImporterType.NormalMap;
                    nti.sRGBTexture = false;
                    nti.wrapMode = TextureWrapMode.Repeat;
                    nti.maxTextureSize = 512;
                    nti.textureCompression = TextureImporterCompression.CompressedHQ;
                    nti.SaveAndReimport();
                }
            }
            Texture2D coatN = LoadTex(coatNormPath);
            Texture2D clothN = LoadTex("Assets/Art/CC0/tent_canvas/tent_canvas_nor_gl.jpg") ?? LoadTex("Assets/Art/CC0/tent_canvas/tent_canvas_nor_gl.png");

            Material mCoat = CreateOrLoadMat($"{MatDir}/Env_HorseCoat.mat", lit);
            ConfigureLit(mCoat, new Color(0.36f, 0.17f, 0.09f, 1f), 0.0f, 0.36f, 0.85f, null, coatN);
            Material mMane = CreateOrLoadMat($"{MatDir}/Env_HorseMane.mat", lit);
            ConfigureLit(mMane, new Color(0.08f, 0.07f, 0.06f, 1f), 0.0f, 0.22f, 0.50f, null, coatN);
            Material mSaddle = CreateOrLoadMat($"{MatDir}/Env_HorseSaddle.mat", lit);
            ConfigureLit(mSaddle, new Color(0.48f, 0.14f, 0.12f, 1f), 0.0f, 0.24f, 0.72f, null, clothN);

            var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi != null)
            {
                mi.animationType = ModelImporterAnimationType.Generic;
                mi.importAnimation = true;
                mi.importCameras = false;
                mi.importLights = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_HorseCoat"), mCoat);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_HorseMane"), mMane);
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_HorseSaddle"), mSaddle);
                if (mGold != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_Gold"), mGold);
                if (mIron != null) mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Mat_DarkIron"), mIron);

                if (mi.defaultClipAnimations != null && mi.defaultClipAnimations.Length > 0)
                {
                    string take = mi.defaultClipAnimations[0].takeName;
                    float first = mi.defaultClipAnimations[0].firstFrame;
                    ModelImporterClipAnimation MakeClip(string cname, int s, int e, bool loop) => new()
                    {
                        name = cname,
                        takeName = take,
                        firstFrame = first + s,
                        lastFrame = first + e,
                        loopTime = loop,
                        loopPose = loop,
                        keepOriginalPositionY = true,
                        keepOriginalPositionXZ = true,
                        keepOriginalOrientation = true,
                    };
                    mi.clipAnimations = new[]
                    {
                        MakeClip("walk", 0, 11, true),
                        MakeClip("idle", 12, 20, true),
                        MakeClip("charge", 21, 30, true),
                        MakeClip("fall", 31, 45, false),
                    };
                }
                mi.SaveAndReimport();
            }

            const string ctrlPath = "Assets/Art/Environment/Props/WarHorse.controller";
            if (File.Exists(ctrlPath)) AssetDatabase.DeleteAsset(ctrlPath);
            AnimatorController ac = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            AnimatorState idleSt = null;
            foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (sub is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                {
                    AnimatorState st = sm.AddState(clip.name);
                    st.motion = clip;
                    if (clip.name == "idle") idleSt = st;
                }
            }
            if (idleSt != null) sm.defaultState = idleSt;
            EditorUtility.SetDirty(ac);

            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (model == null) return null;
            var wrapper = new GameObject("WarHorse");
            try
            {
                GameObject child = (GameObject)PrefabUtility.InstantiatePrefab(model, wrapper.transform);
                child.transform.localPosition = Vector3.zero;
                child.transform.localRotation = Quaternion.identity;
                // Auto-orient horse model so neck bone faces +Z (Unity forward)
                Transform neck = null, tail = null;
                foreach (Transform t in child.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "neck") neck = t;
                    else if (t.name == "tail") tail = t;
                }
                if (neck != null && tail != null && neck.position.z < tail.position.z)
                {
                    child.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                }
                var anim = child.GetComponentInChildren<Animator>(true);
                if (anim == null) anim = child.AddComponent<Animator>();
                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                return PrefabUtility.SaveAsPrefabAsset(wrapper, $"{ArchPrefabDir}/WarHorse.prefab");
            }
            finally
            {
                Object.DestroyImmediate(wrapper);
            }
        }

        private static void PersistArchitectureResources(ArchitectureBank arch)
        {
            // Light prefabs/references also placed in Resources/Architecture for runtime BattleFieldDirector (Phase 2)
            CopyAssetIfPresent($"{ArchPrefabDir}/SiegeGatehouse.prefab", "Assets/Resources/Architecture/SiegeGatehouse.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/SiegePortcullis.prefab", "Assets/Resources/Architecture/SiegePortcullis.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/SiegeRampart.prefab", "Assets/Resources/Architecture/SiegeRampart.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/CityFort.prefab", "Assets/Resources/Architecture/CityFort.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/CityHouse.prefab", "Assets/Resources/Architecture/CityHouse.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/CityBeacon.prefab", "Assets/Resources/Architecture/CityBeacon.prefab");
            CopyAssetIfPresent($"{ArchPrefabDir}/WarHorse.prefab", "Assets/Resources/Architecture/WarHorse.prefab");
        }

        private static void CopyAssetIfPresent(string src, string dst)
        {
            if (!File.Exists(src)) return;
            if (File.Exists(dst)) AssetDatabase.DeleteAsset(dst);
            AssetDatabase.CopyAsset(src, dst);
        }

        private static Bounds CalcBounds(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(Vector3.up, Vector3.one * 2f);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        private static void ApplyGoldenHourLighting(VolumeProfile profile, Material skyMat, bool enableFog)
        {
            Light sun = Object.FindAnyObjectByType<Light>();
            if (sun != null)
            {
                sun.name = "SunLight";
                sun.type = LightType.Directional;
                sun.color = new Color(1.0f, 0.90f, 0.76f);
                sun.intensity = 3.25f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.68f;
                sun.shadowBias = 0.03f;
                sun.shadowNormalBias = 0.25f;
                sun.transform.rotation = Quaternion.Euler(34f, -46f, 0f);
                RenderSettings.sun = sun;
            }
            if (skyMat != null) RenderSettings.skybox = skyMat;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.68f, 0.80f);
            RenderSettings.ambientEquatorColor = new Color(0.68f, 0.66f, 0.62f);
            RenderSettings.ambientGroundColor = new Color(0.42f, 0.37f, 0.31f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.82f;
            RenderSettings.fog = enableFog;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.58f, 0.60f, 0.64f);
            RenderSettings.fogDensity = 0.0040f;

            var probeGo = new GameObject("SceneReflectionProbe");
            probeGo.transform.position = new Vector3(0f, 8f, 0f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.resolution = 128;
            probe.size = new Vector3(180f, 80f, 180f);
            probe.hdr = false;
            probe.intensity = 0.80f;

            if (profile != null)
            {
                var volGo = new GameObject("Global Volume");
                var vol = volGo.AddComponent<Volume>();
                vol.isGlobal = true;
                vol.sharedProfile = profile;
                volGo.AddComponent<BattlefieldAtmosphere>().Apply();
            }
        }

        private static void ConfigureUrpCamera(Camera cam)
        {
            if (cam == null) return;
            var urp = cam.GetComponent<UniversalAdditionalCameraData>();
            if (urp == null) urp = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            urp.antialiasingQuality = AntialiasingQuality.High;
            if (cam.GetComponent<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
        }

        // -------------------- Title Scene --------------------

        private static void BuildTitleScene(GameObject[] generalPrefabs, ArchitectureBank arch, VolumeProfile profile, Material skyMat)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            ApplyGoldenHourLighting(profile, skyMat, enableFog: false);

            // Clean minimalist title scene backed by painterly ink-wash TitleBg artwork (no 3D generals/props)
            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.055f, 0.050f, 0.044f, 1f);
                cam.cullingMask = (1 << 0) | (1 << 5);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.2f;
                cam.farClipPlane = 60f;
                cam.transform.position = new Vector3(0f, 0f, -10f);
                cam.transform.LookAt(Vector3.zero);
                ConfigureUrpCamera(cam);
            }

            var ctrlGo = new GameObject("TitleScreenController");
            var ctrl = ctrlGo.AddComponent<TitleScreenController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("showcaseCamera").objectReferenceValue = cam;
            var arr = so.FindProperty("showcaseGenerals");
            arr.arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            DynamicGI.UpdateEnvironment();
            EditorSceneManager.SaveScene(scene, TitleScenePath);
        }

        // -------------------- World Map Scene --------------------

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return AssetDatabase.LoadAssetAtPath<Mesh>(path);
        }

        private static Mesh BuildWorldMapReliefMesh(CampaignState c)
        {
            return RiverMarch.Editor.DelaunayTerrain.DelaunayReliefBuilder.BuildReliefMesh(c);
        }

        private static Mesh BuildWorldMapReliefMeshLegacyGrid(CampaignState c)
        {
            const int nx = 512;
            const int ny = 340;
            int vCount = (nx + 1) * (ny + 1);
            var verts = new Vector3[vCount];
            var colors = new Color[vCount];
            var tris = new int[nx * ny * 6];
            var rng = new System.Random(7345);
            float R() => (float)rng.NextDouble();

            for (int j = 0; j <= ny; j++)
            {
                for (int i = 0; i <= nx; i++)
                {
                    float mx = i * ((CampaignConstants.MapWidth + 120f) / nx) - 60f;
                    float my = j * ((CampaignConstants.MapHeight + 160f) / ny) - 80f;
                    float h = CampaignReliefMath.Height(c, mx, my);
                    float grain = 0.5f + 0.23f * Mathf.Sin(0.012f * mx + 0.025f * my)
                                + 0.17f * Mathf.Cos(0.038f * mx - 0.012f * my)
                                + 0.10f * Mathf.Sin(mx * 0.08f + my * 0.055f);
                    // Low-magic 4-biome fantasy continent palette:
                    // North (Frostfang) cool frost-steppe, West (Obsidian) limestone plateau,
                    // SE (Crimson) warm autumn-jade valley, Center (Crown) sunlit emerald plains.
                    float normX = mx / CampaignConstants.MapWidth;
                    float normY = my / CampaignConstants.MapHeight;
                    Color dry = normY < 0.30f ? Hex(0xC9CFD4) : (normX < 0.42f ? Hex(0xD4C7A8) : Hex(0xC6D276));
                    Color lush = normY < 0.32f ? Hex(0x6E8E82) : (normX > 0.60f && normY > 0.56f ? Hex(0x7C9E64) : Hex(0x52B06E));
                    float grove = Mathf.Clamp01(CampaignReliefMath.Woodland(mx, my));
                    Color col = Color.Lerp(dry, lush, Mathf.Clamp01(grain * .78f + .42f * grove));
                    col = Color.Lerp(col, normX > 0.62f && normY > 0.58f ? Hex(0xB46646) : Hex(0x54A876), grove * (normX > 0.62f && normY > 0.58f ? .34f : .48f));
                    float verge = 1f - Mathf.Clamp01(CampaignReliefMath.RoadDistance(c,mx,my) / 16f);
                    col = Color.Lerp(col, Hex(0xEFE1B8), verge * .58f);
                    if (h < 3.8f) col = Color.Lerp(col, Hex(0xF2E2B6), 0.76f);
                    if (h > 12f) col = Color.Lerp(col, Hex(0x64AE68), Mathf.Clamp01((h - 12f) / 12f));
                    if (h > 23f) col = Color.Lerp(col, Hex(0x8899B8), Mathf.Clamp01((h - 23f) / 18f));
                    if (h > 44f) col = Color.Lerp(col, Hex(0xF8FAFF), Mathf.Clamp01((h - 44f + R() * 5f) / 16f));
                    col *= (0.98f + R() * 0.03f);
                    col = col.linear;
                    col.a = 1f;

                    int idx = j * (nx + 1) + i;
                    verts[idx] = new Vector3(CampaignReliefMath.ToWorldX(mx), h * CampaignReliefMath.Unit, CampaignReliefMath.ToWorldZ(my));
                    colors[idx] = col;
                }
            }

            int ti = 0;
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    int k = j * (nx + 1) + i;
                    int l = k + nx + 1;
                    // Since my increases toward -Z, (k, k+1, l) faces +Y upward
                    tris[ti++] = k; tris[ti++] = k + 1; tris[ti++] = l;
                    tris[ti++] = k + 1; tris[ti++] = l + 1; tris[ti++] = l;
                }
            }

            var mesh = new Mesh { name = "WorldMapRelief", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildWorldMapSeaMesh()
        {
            const int nx = 220;
            const int ny = 140;
            const float w = 520f;
            const float d = 440f;
            var verts = new Vector3[(nx + 1) * (ny + 1)];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[nx * ny * 6];
            for (int j = 0; j <= ny; j++)
            {
                for (int i = 0; i <= nx; i++)
                {
                    float u = i / (float)nx;
                    float v = j / (float)ny;
                    float wx = (u - 0.5f) * w;
                    float wz = (v - 0.5f) * d;
                    float depth = -CampaignReliefMath.WaterSdf(CampaignReliefMath.ToMapX(wx), CampaignReliefMath.ToMapY(wz));
                    float mask = Mathf.Clamp01(depth / 34f);
                    int idx = j * (nx + 1) + i;
                    verts[idx] = new Vector3(wx, 0.16f, wz);
                    uvs[idx] = new Vector2(u, v);
                    colors[idx] = new Color(mask, mask, mask, 1f);
                }
            }
            int ti = 0;
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    int k = j * (nx + 1) + i;
                    int l = k + nx + 1;
                    tris[ti++] = k; tris[ti++] = l; tris[ti++] = k + 1;
                    tris[ti++] = k + 1; tris[ti++] = l; tris[ti++] = l + 1;
                }
            }
            var mesh = new Mesh { name = "WorldMapSea", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static VolumeProfile CreateOrUpdateDioramaVolumeProfile()
        {
            const string path = "Assets/Settings/WorldMapDioramaProfile.asset";
            var existing = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (existing != null) AssetDatabase.DeleteAsset(path);

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            T AddPersist<T>() where T : VolumeComponent
            {
                var comp = profile.Add<T>(true);
                comp.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                AssetDatabase.AddObjectToAsset(comp, profile);
                return comp;
            }

            var tm = AddPersist<Tonemapping>();
            tm.mode.Override(TonemappingMode.ACES);

            var ca = AddPersist<ColorAdjustments>();
            ca.postExposure.Override(-0.08f);
            ca.contrast.Override(12f);
            ca.saturation.Override(4f);

            var st = AddPersist<SplitToning>();
            st.shadows.Override(new Color(0.45f, 0.52f, 0.62f, 1f));
            st.highlights.Override(new Color(0.55f, 0.52f, 0.46f, 1f));
            st.balance.Override(-12f);

            var vig = AddPersist<Vignette>();
            vig.intensity.Override(0.14f);
            vig.smoothness.Override(0.38f);

            var bloom = AddPersist<Bloom>();
            bloom.threshold.Override(1.15f);
            bloom.intensity.Override(0.12f);
            bloom.scatter.Override(0.45f);

            var dof = AddPersist<DepthOfField>();
            dof.active = false;
            dof.mode.Override(DepthOfFieldMode.Off);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        private static float SampleTerrainY(CampaignState c, MeshCollider reliefCol, float wx, float wz)
        {
            if (reliefCol != null && reliefCol.Raycast(new Ray(new Vector3(wx, 40f, wz), Vector3.down), out RaycastHit hit, 80f))
                return hit.point.y;
            float mx = CampaignReliefMath.ToMapX(wx);
            float my = CampaignReliefMath.ToMapY(wz);
            return CampaignReliefMath.Height(c, mx, my) * CampaignReliefMath.Unit;
        }

        private static void BuildRoadAndBridgeMeshes(
            CampaignState c, MeshCollider reliefCol,
            out Mesh roadMesh, out List<(Vector3 a, Vector3 b, bool eastern)> bridgeSpans)
        {
            var rVerts = new List<Vector3>();
            var rUvs = new List<Vector2>();
            var rTris = new List<int>();
            bridgeSpans = new List<(Vector3 a, Vector3 b, bool eastern)>();

            int rCount = CampaignCatalog.Roads.GetLength(0);
            const float halfW = 0.28f;
            const float yLift = 0.17f;

            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= c.cities.Count || j >= c.cities.Count) continue;
                CityData a = c.cities[i];
                CityData b = c.cities[j];
                Vector2 p0 = new(a.x, a.y);
                Vector2 p2 = new(b.x, b.y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;

                // Match CampaignReliefMath Bezier control point so roads align with terrain carving/pathing
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;

                // Dense continuous ribbon sampling (zero slope clipping / disconnected gaps!)
                int steps = Mathf.Max(18, Mathf.CeilToInt(dist / 3.5f));
                var pts = new Vector3[steps + 1];
                var wet = new bool[steps + 1];
                var mapPts = new Vector2[steps + 1];

                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    float u = 1f - t;
                    Vector2 mp = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                    mapPts[k] = mp;
                    float wx = CampaignReliefMath.ToWorldX(mp.x);
                    float wz = CampaignReliefMath.ToWorldZ(mp.y);
                    float gy = SampleTerrainY(c, reliefCol, wx, wz);
                    bool isWet = gy < 0.165f; // Strictly follow actual carved Delaunay waterline (sea plane = 0.16)
                    wet[k] = isWet;
                    float y = isWet ? 0.24f + yLift : gy + yLift;
                    pts[k] = new Vector3(wx, y, wz);
                }

                // Emit continuous dry road ribbon segments
                float vAcc = 0f;
                int runStart = -1;
                for (int k = 0; k <= steps; k++)
                {
                    if (!wet[k])
                    {
                        if (runStart < 0) { runStart = k; vAcc = 0f; }
                    }
                    bool endRun = runStart >= 0 && (wet[k] || k == steps);
                    if (endRun)
                    {
                        int runEnd = wet[k] ? k - 1 : k;
                        if (runEnd - runStart >= 1)
                        {
                            int baseIdx = rVerts.Count;
                            for (int s = runStart; s <= runEnd; s++)
                            {
                                Vector3 fwd;
                                if (s == runStart) fwd = pts[s + 1] - pts[s];
                                else if (s == runEnd) fwd = pts[s] - pts[s - 1];
                                else fwd = pts[s + 1] - pts[s - 1];
                                fwd.y = 0f;
                                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
                                fwd.Normalize();
                                Vector3 right = new(fwd.z, 0f, -fwd.x);
                                if (s > runStart) vAcc += Vector3.Distance(pts[s], pts[s - 1]) * 0.45f;
                                rVerts.Add(pts[s] - right * halfW);
                                rVerts.Add(pts[s] + right * halfW);
                                rUvs.Add(new Vector2(0f, vAcc));
                                rUvs.Add(new Vector2(0.45f, vAcc));
                            }
                            for (int s = 0; s < runEnd - runStart; s++)
                            {
                                int vi = baseIdx + s * 2;
                                rTris.Add(vi); rTris.Add(vi + 2); rTris.Add(vi + 1);
                                rTris.Add(vi + 1); rTris.Add(vi + 2); rTris.Add(vi + 3);
                            }
                        }
                        runStart = -1;
                    }
                }

                // Collect contiguous wet stretches as real bank-to-bank bridge spans
                int wStart = -1;
                for (int k = 0; k <= steps; k++)
                {
                    if (wet[k] && wStart < 0) wStart = k;
                    if ((!wet[k] || k == steps) && wStart >= 0)
                    {
                        int wEnd = wet[k] ? k : k - 1;
                        int bA = Mathf.Max(0, wStart - 1);
                        int bB = Mathf.Min(steps, wEnd + 1);
                        Vector3 bankA = pts[bA];
                        Vector3 bankB = pts[bB];
                        Vector3 mid = (bankA + bankB) * 0.5f;
                        float span = Vector2.Distance(new Vector2(bankA.x, bankA.z), new Vector2(bankB.x, bankB.z));
                        if (span >= 0.85f && span <= 9.5f)
                        {
                            bool nearCity = false;
                            Vector2 mm = (mapPts[bA] + mapPts[bB]) * 0.5f;
                            for (int ci = 0; ci < c.cities.Count; ci++)
                            {
                                if (CampaignRules.Distance(mm.x, mm.y, c.cities[ci].x, c.cities[ci].y) < 34f)
                                { nearCity = true; break; }
                            }
                            bool dup = false;
                            for (int e = 0; e < bridgeSpans.Count; e++)
                            {
                                Vector3 em = (bridgeSpans[e].a + bridgeSpans[e].b) * 0.5f;
                                if ((em - mid).sqrMagnitude < 16f) { dup = true; break; }
                            }
                            if (!dup && !nearCity)
                            {
                                bool eastern = mm.x > CampaignConstants.MapWidth * 0.58f && mm.y > CampaignConstants.MapHeight * 0.45f;
                                bridgeSpans.Add((bankA, bankB, eastern));
                            }
                        }
                        wStart = -1;
                    }
                }
            }

            roadMesh = new Mesh { name = "WorldMapRoads", indexFormat = IndexFormat.UInt32 };
            roadMesh.SetVertices(rVerts);
            roadMesh.SetUVs(0, rUvs);
            roadMesh.SetTriangles(rTris, 0);
            roadMesh.RecalculateNormals();
            roadMesh.RecalculateBounds();
        }

        private static void BuildWorldMapScene(
            GameObject[] generalPrefabs, GameObject allySoldierPrefab,
            ArchitectureBank arch, VolumeProfile profile, Material skyMat)
        {
            CampaignState initial = CampaignRules.CreateInitialCampaign(0);
            Mesh reliefMesh = SaveMesh(BuildWorldMapReliefMesh(initial), $"{MeshDir}/WorldMapRelief.asset");
            Mesh seaMesh = SaveMesh(BuildWorldMapSeaMesh(), $"{MeshDir}/WorldMapSea.asset");
            VolumeProfile dioramaProfile = CreateOrUpdateDioramaVolumeProfile();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            ApplyGoldenHourLighting(dioramaProfile != null ? dioramaProfile : profile, skyMat, enableFog: false);

            // Low-angle warm side light + cool blue-gray shadows + Module 2 real-time Cloud Cookie!
            Light sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(34f, -48f, 0f);
                sun.color = new Color(1.0f, 0.94f, 0.85f);
                sun.intensity = 1.24f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.62f;
                sun.shadowBias = 0.025f;
                sun.shadowNormalBias = 0.22f;

                // Module 2: Bake a URP-17-safe repeating 2D Cloud Cookie directly from fgt-realtime-cloud-shadows-urp's
                // cloud_mask_dark.png (guaranteed [0.81..1.00] — NEVER black on cold-boot or Android Vulkan!)
                string srcMaskPath = "Assets/ThirdParty/WorldMapFX/CloudShadows/cloud_mask_dark.png";
                string bakedCookiePath = "Assets/ThirdParty/WorldMapFX/CloudShadows/CloudCookie_Baked.png";
                if (File.Exists(srcMaskPath))
                {
                    var srcTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    srcTex.LoadImage(File.ReadAllBytes(srcMaskPath));
                    const int cw = 256;
                    var dstTex = new Texture2D(cw, cw, TextureFormat.RGBA32, false, true);
                    var dstPx = new Color32[cw * cw];
                    for (int y = 0; y < cw; y++)
                    {
                        float v = y / (float)cw;
                        for (int x = 0; x < cw; x++)
                        {
                            float u = x / (float)cw;
                            float c1 = srcTex.GetPixelBilinear(u, v).r;
                            float c2 = srcTex.GetPixelBilinear(u * 1.6f + 0.37f, v * 1.6f + 0.19f).r;
                            float cloud = Mathf.Clamp01(c1 * 0.68f + c2 * 0.32f);
                            float t = Mathf.Clamp01((cloud - 0.34f) / 0.40f);
                            float mask = t * t * (3f - 2f * t);
                            // Open sky = 1.0 (full sunlight), cloud shadow core = 0.81 (exact 19% darkening!)
                            byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, 206f, mask));
                            dstPx[y * cw + x] = new Color32(b, b, b, b);
                        }
                    }
                    dstTex.SetPixels32(dstPx);
                    dstTex.Apply(false, false);
                    File.WriteAllBytes(Path.GetFullPath(bakedCookiePath), dstTex.EncodeToPNG());
                    Object.DestroyImmediate(srcTex);
                    Object.DestroyImmediate(dstTex);

                    AssetDatabase.ImportAsset(bakedCookiePath, ImportAssetOptions.ForceUpdate);
                    var cti = AssetImporter.GetAtPath(bakedCookiePath) as TextureImporter;
                    if (cti != null)
                    {
                        cti.textureType = TextureImporterType.Cookie;
                        cti.alphaSource = TextureImporterAlphaSource.FromInput;
                        cti.sRGBTexture = false;
                        cti.wrapMode = TextureWrapMode.Repeat;
                        cti.filterMode = FilterMode.Bilinear;
                        cti.mipmapEnabled = false;
                        cti.maxTextureSize = 256;
                        cti.textureCompression = TextureImporterCompression.Uncompressed;
                        cti.SaveAndReimport();
                    }
                }
                Texture2D cloudCookie = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedCookiePath);
                if (cloudCookie != null)
                {
                    sun.cookie = cloudCookie;
                    var uld = sun.GetComponent<UniversalAdditionalLightData>() ?? sun.gameObject.AddComponent<UniversalAdditionalLightData>();
                    uld.lightCookieSize = new Vector2(145f, 145f);
                    uld.lightCookieOffset = Vector2.zero;
                    var driver = sun.GetComponent<WorldMapCloudCookie>() ?? sun.gameObject.AddComponent<WorldMapCloudCookie>();
                    driver.Configure(new Vector2(145f, 145f), new Vector2(1.85f, 0.72f));
                    Debug.Log("[WorldMapFX] Module 2: Bound baked repeating 2D CloudCookie (19% gentle cloud shadows, 145x145, scrolling offset).");
                }
                else
                {
                    Debug.LogWarning("[WorldMapFX] Cloud_CustomRenderTexture.asset not found!");
                }
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = 0.85f;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.66f, 0.84f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.66f, 0.74f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.43f, 0.54f);

            // Module 4: Subtle warm sky-blue Linear Fog (~75% of max overview distance, zero visible sea-plane edge!)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.50f, 0.68f, 0.86f, 1f);
            RenderSettings.fogStartDistance = 205f;
            RenderSettings.fogEndDistance = 420f;

            var mapAtmo = Object.FindAnyObjectByType<BattlefieldAtmosphere>();
            if (mapAtmo != null) mapAtmo.Configure(0.0001f, 0.0f, 0.0f);

            // Module 3: Bake 512x512 2D Distance Mask (R=water, G=road) and bind to terrain material
            Texture2D distMask = WorldMapMaskBaker.BakeDistanceMask(initial);
            if (arch.WorldRelief != null && distMask != null)
            {
                if (arch.WorldRelief.HasProperty("_DistanceMask")) arch.WorldRelief.SetTexture("_DistanceMask", distMask);
                if (arch.WorldRelief.HasProperty("_SandShoreColor")) arch.WorldRelief.SetColor("_SandShoreColor", new Color(0.76f, 0.65f, 0.44f, 1f));
                arch.WorldRelief.enableInstancing = false;
                EditorUtility.SetDirty(arch.WorldRelief);
            }

            // Relief mesh + collider first so roads, bridges, settlements, and vegetation raycast to true surface!
            var reliefGo = new GameObject("WorldMapRelief");
            reliefGo.AddComponent<MeshFilter>().sharedMesh = reliefMesh;
            var rmr = reliefGo.AddComponent<MeshRenderer>();
            rmr.sharedMaterial = arch.WorldRelief;
            rmr.receiveShadows = true;
            rmr.shadowCastingMode = ShadowCastingMode.On;
            var rcol = reliefGo.AddComponent<MeshCollider>();
            rcol.sharedMesh = reliefMesh;
            var relNavMod = reliefGo.AddComponent<NavMeshModifier>();
            relNavMod.overrideArea = true;
            relNavMod.area = 0; // Walkable land!
            Physics.SyncTransforms();

            // Raycast-grounded continuous roads + bank-to-bank real low-poly bridges
            BuildRoadAndBridgeMeshes(initial, rcol, out Mesh roadRaw, out List<(Vector3 a, Vector3 b, bool eastern)> bridgeSpans);
            Mesh roadMesh = SaveMesh(roadRaw, $"{MeshDir}/WorldMapRoads.asset");

            // Module 1+2: Configure single-pass SRP-Batcher-compatible URP_BakedFlowWater (NO _CameraDepthTexture!)
            if (arch.WorldSea != null)
            {
                Shader waterSh = Shader.Find("RiverMarch/URP_BakedFlowWater");
                if (waterSh != null) arch.WorldSea.shader = waterSh;
                void FixNorm(string p)
                {
                    var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                    if (ti != null && (ti.textureType != TextureImporterType.NormalMap || ti.wrapMode != TextureWrapMode.Repeat))
                    {
                        ti.textureType = TextureImporterType.NormalMap;
                        ti.wrapMode = TextureWrapMode.Repeat;
                        ti.SaveAndReimport();
                    }
                }
                void FixRep(string p)
                {
                    var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                    if (ti != null && ti.wrapMode != TextureWrapMode.Repeat)
                    {
                        ti.wrapMode = TextureWrapMode.Repeat;
                        ti.SaveAndReimport();
                    }
                }
                string n1p = "Assets/ThirdParty/WorldMapFX/Water/Normal 1.png";
                string ctp = "Assets/ThirdParty/WorldMapFX/Water/Noise 5.png";
                string fnp = "Assets/ThirdParty/WorldMapFX/Water/Noise 1.png";
                FixNorm(n1p); FixRep(ctp); FixRep(fnp);
                Texture2D n1t = AssetDatabase.LoadAssetAtPath<Texture2D>(n1p);
                Texture2D ctt = AssetDatabase.LoadAssetAtPath<Texture2D>(ctp);
                Texture2D fnt = AssetDatabase.LoadAssetAtPath<Texture2D>(fnp);
                if (n1t != null && arch.WorldSea.HasProperty("_NormalMap")) arch.WorldSea.SetTexture("_NormalMap", n1t);
                if (ctt != null && arch.WorldSea.HasProperty("_CausticsTex")) arch.WorldSea.SetTexture("_CausticsTex", ctt);
                if (fnt != null && arch.WorldSea.HasProperty("_NoiseTex")) arch.WorldSea.SetTexture("_NoiseTex", fnt);
                if (arch.WorldSea.HasProperty("_WaterDataBounds")) arch.WorldSea.SetVector("_WaterDataBounds", WorldWaterDataBaker.DataBounds);
                if (arch.WorldSea.HasProperty("_ShallowColor")) arch.WorldSea.SetColor("_ShallowColor", new Color(0.14f, 0.74f, 0.80f, 1f));
                if (arch.WorldSea.HasProperty("_DeepColor")) arch.WorldSea.SetColor("_DeepColor", new Color(0.05f, 0.34f, 0.64f, 1f));
                if (arch.WorldSea.HasProperty("_FoamColor")) arch.WorldSea.SetColor("_FoamColor", new Color(0.96f, 0.99f, 1.0f, 1f));
                if (arch.WorldSea.HasProperty("_SkyReflColor")) arch.WorldSea.SetColor("_SkyReflColor", new Color(0.38f, 0.72f, 0.94f, 1f));
                if (arch.WorldSea.HasProperty("_FlowSpeed")) arch.WorldSea.SetFloat("_FlowSpeed", 0.42f);
                if (arch.WorldSea.HasProperty("_FlowStrength")) arch.WorldSea.SetFloat("_FlowStrength", 0.55f);
                if (arch.WorldSea.HasProperty("_WaveTile")) arch.WorldSea.SetFloat("_WaveTile", 0.24f);
                if (arch.WorldSea.HasProperty("_WaveFreq")) arch.WorldSea.SetFloat("_WaveFreq", 24.0f);
                if (arch.WorldSea.HasProperty("_WaveSpeed")) arch.WorldSea.SetFloat("_WaveSpeed", 3.2f);
                if (arch.WorldSea.HasProperty("_FoamThreshold")) arch.WorldSea.SetFloat("_FoamThreshold", 0.28f);
                if (arch.WorldSea.HasProperty("_CausticsScale")) arch.WorldSea.SetFloat("_CausticsScale", 0.32f);
                if (arch.WorldSea.HasProperty("_CausticsStrength")) arch.WorldSea.SetFloat("_CausticsStrength", 0.26f);
                if (arch.WorldSea.HasProperty("_LodStartDist")) arch.WorldSea.SetFloat("_LodStartDist", 75.0f);
                if (arch.WorldSea.HasProperty("_LodEndDist")) arch.WorldSea.SetFloat("_LodEndDist", 165.0f);
                arch.WorldSea.enableInstancing = false;
                EditorUtility.SetDirty(arch.WorldSea);
                Debug.Log("[WorldMapFX] Module 1+2: Configured single-pass SRP-Batcher URP_BakedFlowWater on shared Env_WorldMapSea.mat.");
            }
            var seaGo = new GameObject("WorldMapSea");
            seaGo.AddComponent<MeshFilter>().sharedMesh = seaMesh;
            var smr = seaGo.AddComponent<MeshRenderer>();
            smr.sharedMaterial = arch.WorldSea;
            smr.shadowCastingMode = ShadowCastingMode.Off;
            smr.receiveShadows = false;
            var seaCol = seaGo.AddComponent<MeshCollider>();
            seaCol.sharedMesh = seaMesh;
            var seaNavMod = seaGo.AddComponent<NavMeshModifier>();
            seaNavMod.overrideArea = true;
            seaNavMod.area = 1; // Not Walkable!
            seaGo.AddComponent<WorldMapRippleController>();

            // Module 3: Naturalized noise-feathered dirt roads (eliminates plastic tape edges!)
            if (arch.WorldRoad != null)
            {
                Shader roadSh = Shader.Find("RiverMarch/URP_WorldMapRoad");
                if (roadSh != null)
                {
                    Texture oldAlbedo = arch.WorldRoad.HasProperty("_BaseMap") ? arch.WorldRoad.GetTexture("_BaseMap") : null;
                    Texture oldNorm = arch.WorldRoad.HasProperty("_BumpMap") ? arch.WorldRoad.GetTexture("_BumpMap") : null;
                    arch.WorldRoad.shader = roadSh;
                    if (oldAlbedo != null) arch.WorldRoad.SetTexture("_BaseMap", oldAlbedo);
                    if (oldNorm != null) arch.WorldRoad.SetTexture("_BumpMap", oldNorm);
                    arch.WorldRoad.SetColor("_BaseColor", new Color(0.74f, 0.63f, 0.46f, 1f));
                    arch.WorldRoad.SetFloat("_EdgeNoiseScale", 0.65f);
                    arch.WorldRoad.SetFloat("_EdgeFeather", 0.30f);
                }
                arch.WorldRoad.enableInstancing = false;
                EditorUtility.SetDirty(arch.WorldRoad);
                Debug.Log("[WorldMapFX] Module 3: Applied noise-feathered URP_WorldMapRoad shader.");
            }
            // Disable separate floating road ribbon mesh — multi-layer roads are now baked directly inside URP_WorldMapRelief!
            var roadGo = new GameObject("WorldMapRoads");
            roadGo.AddComponent<MeshFilter>().sharedMesh = roadMesh;
            var roadMr = roadGo.AddComponent<MeshRenderer>();
            roadMr.sharedMaterial = arch.WorldRoad;
            roadMr.enabled = false;
            roadGo.SetActive(false);

            // Generate lightweight Road NavMeshModifierVolumes (Area 3 = Road, Cost = 0.45 < Grass 1.0)
            var navRoadRoot = new GameObject("NavMeshRoadVolumes").transform;
            int rCountNav = CampaignCatalog.Roads.GetLength(0);
            int roadVolCount = 0;
            for (int r = 0; r < rCountNav; r++)
            {
                int ia = CampaignCatalog.Roads[r, 0];
                int ib = CampaignCatalog.Roads[r, 1];
                if (ia >= initial.cities.Count || ib >= initial.cities.Count) continue;
                Vector2 p0 = new(initial.cities[ia].x, initial.cities[ia].y);
                Vector2 p2 = new(initial.cities[ib].x, initial.cities[ib].y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + ia * 3 + ib) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;
                int segs = Mathf.Max(6, Mathf.CeilToInt(dist / 60f));
                for (int s = 0; s < segs; s++)
                {
                    float t0 = s / (float)segs;
                    float t1 = (s + 1) / (float)segs;
                    Vector2 mp0 = (1-t0)*(1-t0)*p0 + 2*(1-t0)*t0*p1 + t0*t0*p2;
                    Vector2 mp1 = (1-t1)*(1-t1)*p0 + 2*(1-t1)*t1*p1 + t1*t1*p2;
                    Vector2 mid = (mp0 + mp1) * 0.5f;
                    if (CampaignReliefMath.WaterSdf(mid.x, mid.y) < 3.5f) continue;
                    Vector3 w0 = new(CampaignReliefMath.ToWorldX(mp0.x), 0f, CampaignReliefMath.ToWorldZ(mp0.y));
                    Vector3 w1 = new(CampaignReliefMath.ToWorldX(mp1.x), 0f, CampaignReliefMath.ToWorldZ(mp1.y));
                    Vector3 d = w1 - w0;
                    float len = d.magnitude;
                    if (len < 0.5f) continue;
                    var mvGo = new GameObject("RoadVol_" + roadVolCount++);
                    mvGo.transform.SetParent(navRoadRoot, false);
                    Vector3 wc = (w0 + w1) * 0.5f;
                    wc.y = SampleTerrainY(initial, rcol, wc.x, wc.z);
                    mvGo.transform.position = wc;
                    mvGo.transform.rotation = Quaternion.LookRotation(d / len);
                    var mv = mvGo.AddComponent<NavMeshModifierVolume>();
                    mv.size = new Vector3(1.45f, 3.2f, len + 0.8f);
                    mv.area = 3; // Road (Cost = 0.45)
                }
            }
            Debug.Log($"[WorldMapNav] Placed {roadVolCount} Road NavMeshModifierVolumes (Area 3, Cost=0.45).");

            // Load selectively extracted CC0 assets (preserving 100% original Synty palettes!)
            WorldMapCC0Bank cc0 = WorldMapCC0Bank.Load();

            // Module 4: Create wind-swaying foliage materials (ONLY applied to trees/bushes/bamboo/cacti — rocks stay solid!)
            Shader windSh = Shader.Find("RiverMarch/URP_WorldMapWindFoliage");
            Material MakeWindMat(Material src, string name, float strength)
            {
                if (src == null || windSh == null) return src;
                string p = $"Assets/Art/WorldMap_CC0/Materials/{name}.mat";
                var wm = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (wm == null) { wm = new Material(windSh) { enableInstancing = false }; AssetDatabase.CreateAsset(wm, p); }
                else { wm.shader = windSh; wm.enableInstancing = false; }
                Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : null;
                if (tex != null) wm.SetTexture("_BaseMap", tex);
                wm.SetColor("_BaseColor", Color.white);
                wm.SetFloat("_WindSpeed", 1.65f);
                wm.SetFloat("_WindStrength", strength);
                wm.SetFloat("_WindScale", 0.14f);
                wm.SetFloat("_PinHeight", 0.35f);
                EditorUtility.SetDirty(wm);
                return wm;
            }
            Material matNatureWind  = MakeWindMat(cc0.MatNature,  "WM_Nature_Wind",  0.095f);
            Material matSamuraiWind = MakeWindMat(cc0.MatSamurai, "WM_Samurai_Wind", 0.090f);
            Material matWesternWind = MakeWindMat(cc0.MatWestern, "WM_Western_Wind", 0.055f);

            // Real low-poly bridges aligned cleanly bank-to-bank
            var bridgesRoot = new GameObject("WorldMapBridges").transform;
            int bridgesPlaced = 0;
            for (int bi = 0; bi < bridgeSpans.Count; bi++)
            {
                var sp = bridgeSpans[bi];
                GameObject bp = sp.eastern && cc0.BridgeCurved != null ? cc0.BridgeCurved : cc0.BridgeStoneWood;
                Material bm = (bp == cc0.BridgeCurved) ? cc0.MatSamurai : cc0.MatKingdom;
                GameObject placed = WorldMapCC0Bank.PlaceBridge(bp, bm, bridgesRoot, sp.a, sp.b, 0.72f);
                if (placed != null)
                {
                    placed.name = "Bridge_" + bi;
                    // Exclude decorative bridge handrails from NavMesh baking
                    var visMod = placed.AddComponent<NavMeshModifier>();
                    visMod.ignoreFromBuild = true;
                    // Flat smooth bridge deck extending >= 1.6m into BOTH dry banks (Area 4 = Bridge!)
                    if (WorldMapCC0Bank.TryComputeBounds(placed, out Bounds bb))
                    {
                        var deck = new GameObject("BridgeWalkDeck_" + bi);
                        deck.transform.SetParent(bridgesRoot, false);
                        Vector3 bdir = sp.b - sp.a; bdir.y = 0f;
                        float deckY = Mathf.Max(sp.a.y, sp.b.y) + 0.04f;
                        deck.transform.position = new Vector3(bb.center.x, deckY, bb.center.z);
                        deck.transform.rotation = bdir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(bdir.normalized) : Quaternion.identity;
                        var bc = deck.AddComponent<BoxCollider>();
                        bc.size = new Vector3(1.65f, 0.28f, bdir.magnitude + 3.4f); // +1.7m deep into both banks!
                        var bMod = deck.AddComponent<NavMeshModifier>();
                        bMod.overrideArea = true;
                        bMod.area = 4; // Bridge (Walkable!)
                    }
                    bridgesPlaced++;
                }
            }
            Debug.Log($"[WorldMapCC0] Placed {bridgesPlaced} real bridges across river crossings.");

            // 32 miniature board-game settlements built with 100% original Synty palettes (ZERO whole-building tinting!)
            // + Module 4: subtle rising chimney smoke ParticleSystems over major cities & key fortresses!
            var citiesRoot = new GameObject("WorldMapCities").transform;
            var smokeRoot = new GameObject("WorldMapChimneySmoke").transform;
            Shader smokeSh = Shader.Find("Sprites/Default");
            Material smokeMat = CreateOrLoadMat($"{MatDir}/Env_WorldMapSmoke.mat", smokeSh);
            smokeMat.SetColor("_Color", new Color(0.95f, 0.94f, 0.92f, 0.72f));
            Texture2D smokeTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ThirdParty/LowpolyEnv/ParticleCloudWhite.png");
            if (smokeTex != null) smokeMat.SetTexture("_MainTex", smokeTex);
            smokeMat.enableInstancing = false;
            EditorUtility.SetDirty(smokeMat);

            var smokeCastles = new HashSet<string> { "wolffort", "bridgekeep", "amberwall", "highridge", "redmaple", "mistkeep" };
            int smokesPlaced = 0;
            for (int i = 0; i < initial.cities.Count; i++)
            {
                CityData city = initial.cities[i];
                Transform cRoot = WorldMapCC0Bank.BuildFactionSettlement(cc0, citiesRoot, city, i, arch.CityStone, rcol);
                if (cRoot != null && (city.kind == SettlementKind.City || smokeCastles.Contains(city.id)))
                {
                    var sGo = new GameObject("Smoke_" + city.id);
                    sGo.transform.SetParent(smokeRoot, false);
                    float sy = cRoot.position.y + (city.kind == SettlementKind.City ? 3.8f : 2.9f);
                    sGo.transform.position = new Vector3(cRoot.position.x + 0.55f, sy, cRoot.position.z - 0.25f);
                    var ps = sGo.AddComponent<ParticleSystem>();
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main = ps.main;
                    main.playOnAwake = true;
                    main.loop = true;
                    main.duration = 4.0f;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(3.4f, 4.6f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.72f);
                    main.startColor = new Color(0.96f, 0.95f, 0.92f, 0.78f);
                    main.maxParticles = 10;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    var em = ps.emission;
                    em.rateOverTime = 1.4f;
                    var sh = ps.shape;
                    sh.shapeType = ParticleSystemShapeType.Sphere;
                    sh.radius = 0.22f;
                    var vol = ps.velocityOverLifetime;
                    vol.enabled = true;
                    vol.x = new ParticleSystem.MinMaxCurve(0.28f); // gentle matching breeze drift!
                    vol.y = new ParticleSystem.MinMaxCurve(0.42f);
                    vol.z = new ParticleSystem.MinMaxCurve(0.10f);
                    var szCurve = ps.sizeOverLifetime;
                    szCurve.enabled = true;
                    szCurve.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 0.05f));
                    var pr = sGo.GetComponent<ParticleSystemRenderer>();
                    pr.sharedMaterial = smokeMat;
                    pr.renderMode = ParticleSystemRenderMode.Billboard;
                    pr.shadowCastingMode = ShadowCastingMode.Off;
                    pr.receiveShadows = false;
                    ps.Play();
                    smokesPlaced++;
                }
            }
            Debug.Log($"[WorldMapFX] Module 4: Added chimney smoke to {smokesPlaced} cities/fortresses.");

            Material timberMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_CampWood.mat");
            Texture2D cloudTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ThirdParty/LowpolyEnv/ParticleCloudWhite.png");

            // Perlin-clustered biome vegetation & rocks (grouped groves near foothills & riverbanks, not uniform noise!)
            var decorRoot = new GameObject("WorldMapDecor").transform;
            var rng = new System.Random(202612);
            var vegPts = RiverMarch.Editor.DelaunayTerrain.DelaunayReliefBuilder.GeneratePoissonPoints(
                28f, 28f, CampaignConstants.MapWidth - 56f, CampaignConstants.MapHeight - 56f, 19f, seed: 8821, maxPoints: 5000);
            int treesPlaced = 0, rocksPlaced = 0, propsPlaced = 0;

            bool NearAnySettlement(float mx, float my, float extraPad)
            {
                for (int c = 0; c < initial.cities.Count; c++)
                {
                    float r = initial.cities[c].kind switch
                    {
                        SettlementKind.City => 48f,
                        SettlementKind.Castle => 36f,
                        SettlementKind.Relic => 30f,
                        _ => 28f
                    } + extraPad;
                    if (CampaignRules.Distance(mx, my, initial.cities[c].x, initial.cities[c].y) < r) return true;
                }
                return false;
            }

            for (int pi = 0; pi < vegPts.Count; pi++)
            {
                float mx = vegPts[pi].x;
                float my = vegPts[pi].y;
                float sdf = CampaignReliefMath.WaterSdf(mx, my);
                if (sdf < 5.5f) continue;
                if (CampaignReliefMath.RoadDistance(initial, mx, my) < 14f) continue;
                if (NearAnySettlement(mx, my, 4f)) continue;

                float wx = CampaignReliefMath.ToWorldX(mx);
                float wz = CampaignReliefMath.ToWorldZ(my);
                float gy = SampleTerrainY(initial, rcol, wx, wz);
                float h = gy / CampaignReliefMath.Unit;
                if (h < 3.8f || h > 44f) continue;

                // Cluster factor boosts groves near hills/foothills and riverbanks
                float cl = Mathf.PerlinNoise(mx * 0.0085f + 13.7f, my * 0.0085f + 5.3f);
                float bankBoost = (sdf > 6f && sdf < 22f) ? 0.14f : 0f;
                float hillBoost = (h > 10f && h < 26f) ? 0.12f : 0f;
                float density = cl + bankBoost + hillBoost;

                float nx = mx / CampaignConstants.MapWidth;
                float ny = my / CampaignConstants.MapHeight;
                Vector3 wp = new(wx, gy, wz);
                float yaw = (float)rng.NextDouble() * 360f;

                if (nx < 0.36f && ny >= 0.28f) // West desert / redrock: cacti clusters & layered cliffs
                {
                    if (density > 0.68f && rocksPlaced < 300)
                    {
                        bool cliff = h > 16f && (pi % 2 == 0) && cc0.RockCliff != null;
                        GameObject src = cliff ? (pi % 4 == 0 ? cc0.RockCliffLayers : cc0.RockCliff) : cc0.RockAlt;
                        Material mat = cliff ? cc0.MatAncient : cc0.MatWestern;
                        float sz = cliff ? (2.6f + (float)rng.NextDouble() * 1.9f) : (1.5f + (float)rng.NextDouble() * 1.0f);
                        WorldMapCC0Bank.PlaceGrounded(src, mat, decorRoot, wp, yaw, sz, -0.18f);
                        rocksPlaced++;
                    }
                    else if (density > 0.50f && treesPlaced < 1500)
                    {
                        GameObject src = (pi % 2 == 0) ? cc0.Cactus1 : cc0.Cactus2;
                        float sz = 1.45f + (float)rng.NextDouble() * 0.75f;
                        WorldMapCC0Bank.PlaceGrounded(src, matWesternWind, decorRoot, wp, yaw, sz, -0.06f);
                        treesPlaced++;
                    }
                }
                else if (h > 19f && rocksPlaced < 420) // Steep slopes & alpine ridges: rock clusters
                {
                    if (density > 0.46f)
                    {
                        GameObject src = (cc0.RockCluster != null) ? cc0.RockCluster : cc0.RockCliff;
                        Material mat = (src == cc0.RockCluster) ? cc0.MatNature : cc0.MatAncient;
                        float sz = 1.85f + (float)rng.NextDouble() * 1.45f;
                        WorldMapCC0Bank.PlaceGrounded(src, mat, decorRoot, wp, yaw, sz, -0.14f);
                        rocksPlaced++;
                    }
                }
                else if (density > 0.45f && treesPlaced < 1550) // Lush clustered forest groves
                {
                    GameObject src;
                    Material mat;
                    float sz;
                    if (ny < 0.28f) // North frost-steppe: birch & hardy conifers
                    {
                        src = (pi % 4 == 0 && cc0.Bush1 != null) ? cc0.Bush1 : ((pi % 2 == 0) ? cc0.TreeBirch : cc0.Tree2);
                        mat = matNatureWind;
                        sz = (src == cc0.Bush1) ? 1.25f : (2.25f + (float)rng.NextDouble() * 1.05f);
                    }
                    else if (nx > 0.60f && ny > 0.46f) // East crimson/bamboo valley
                    {
                        int pick = pi % 4;
                        if (pick == 0 || pick == 1) { src = cc0.BambooGroup; mat = matSamuraiWind; sz = 2.55f + (float)rng.NextDouble() * 1.0f; }
                        else if (pick == 2) { src = cc0.Tree1; mat = matNatureWind; sz = 2.35f + (float)rng.NextDouble() * 0.95f; }
                        else { src = cc0.Bush1; mat = matNatureWind; sz = 1.25f + (float)rng.NextDouble() * 0.45f; }
                    }
                    else // Central & South fertile meadows
                    {
                        int pick = pi % 5;
                        src = pick < 2 ? cc0.Tree1 : (pick < 4 ? cc0.Tree2 : cc0.Bush1);
                        mat = matNatureWind;
                        sz = (src == cc0.Bush1) ? (1.20f + (float)rng.NextDouble() * 0.45f) : (2.30f + (float)rng.NextDouble() * 1.15f);
                    }
                    WorldMapCC0Bank.PlaceGrounded(src, mat, decorRoot, wp, yaw, sz, -0.09f);
                    treesPlaced++;
                }
            }

            // Rural micro-props (wheat fields, barns, fences) near villages & Central Kingdom cities
            var propsRoot = new GameObject("WorldMapProps").transform;
            var portIds = new HashSet<string> { "ironhaven", "tidewatch", "saltmarsh", "ferryport" };
            for (int ci = 0; ci < initial.cities.Count; ci++)
            {
                CityData city = initial.cities[ci];
                if (city.kind == SettlementKind.Village || (city.faction == FactionId.Wei && city.kind == SettlementKind.City))
                {
                    int fieldCount = city.kind == SettlementKind.City ? 3 : 2;
                    for (int f = 0; f < fieldCount; f++)
                    {
                        float ang = (ci * 1.37f + f * 2.15f);
                        float rad = (city.kind == SettlementKind.City ? 68f : 44f) + (float)rng.NextDouble() * 14f;
                        float mx = city.x + Mathf.Cos(ang) * rad;
                        float my = city.y + Mathf.Sin(ang) * rad;
                        if (CampaignReliefMath.WaterSdf(mx, my) < 7f || CampaignReliefMath.RoadDistance(initial, mx, my) < 13f) continue;
                        float wx = CampaignReliefMath.ToWorldX(mx);
                        float wz = CampaignReliefMath.ToWorldZ(my);
                        float gy = SampleTerrainY(initial, rcol, wx, wz);
                        if (gy < 0.30f) continue;
                        Vector3 wp = new(wx, gy, wz);
                        WorldMapCC0Bank.PlaceGrounded(cc0.WheatField, cc0.MatFarm, propsRoot, wp, ang * Mathf.Rad2Deg, 4.0f, -0.04f);
                        propsPlaced++;
                        if (f == 0 && cc0.Barn != null)
                        {
                            Vector3 barnPos = new(wx + Mathf.Cos(ang + 0.8f) * 2.15f, SampleTerrainY(initial, rcol, wx + Mathf.Cos(ang + 0.8f) * 2.15f, wz + Mathf.Sin(ang + 0.8f) * 2.15f), wz + Mathf.Sin(ang + 0.8f) * 2.15f);
                            WorldMapCC0Bank.PlaceGrounded(cc0.Barn, cc0.MatFarm, propsRoot, barnPos, ang * Mathf.Rad2Deg + 90f, 2.05f, -0.06f);
                            propsPlaced++;
                        }
                        if (f == 1 && cc0.Fence != null)
                        {
                            WorldMapCC0Bank.PlaceGrounded(cc0.Fence, cc0.MatFarm, propsRoot, wp + new Vector3(1.5f, 0f, 0f), ang * Mathf.Rad2Deg + 90f, 1.75f, -0.05f);
                            propsPlaced++;
                        }
                    }
                }

                // Coastal / port micro-props: dock + rowing boat right on nearest shoreline
                if (portIds.Contains(city.id))
                {
                    Vector2 bestShore = Vector2.zero;
                    float bestDist = float.MaxValue;
                    for (int a = 0; a < 24; a++)
                    {
                        float ang = a * (Mathf.PI * 2f / 24f);
                        for (float d = 32f; d <= 160f; d += 8f)
                        {
                            float mx = city.x + Mathf.Cos(ang) * d;
                            float my = city.y + Mathf.Sin(ang) * d;
                            float sdf = CampaignReliefMath.WaterSdf(mx, my);
                            if (sdf < 1.2f && sdf > -8f)
                            {
                                if (d < bestDist) { bestDist = d; bestShore = new Vector2(mx, my); }
                                break;
                            }
                        }
                    }
                    if (bestDist < 170f)
                    {
                        Vector2 dirOut = (bestShore - new Vector2(city.x, city.y)).normalized;
                        float wx = CampaignReliefMath.ToWorldX(bestShore.x);
                        float wz = CampaignReliefMath.ToWorldZ(bestShore.y);
                        float yaw = Mathf.Atan2(dirOut.x * CampaignReliefMath.Unit, -dirOut.y * CampaignReliefMath.Unit / CampaignReliefMath.Tilt) * Mathf.Rad2Deg;
                        GameObject dockGo = WorldMapCC0Bank.PlaceGrounded(cc0.Dock, cc0.MatPirates, propsRoot, new Vector3(wx, 0.24f, wz), yaw, 2.2f, -0.10f);
                        if (dockGo != null) dockGo.name = "Dock_" + city.id;
                        Vector3 boatPos = new(wx + Mathf.Sin(yaw * Mathf.Deg2Rad) * 1.45f, 0.16f, wz + Mathf.Cos(yaw * Mathf.Deg2Rad) * 1.45f);
                        GameObject boatGo = WorldMapCC0Bank.PlaceGrounded(cc0.RowingBoat, cc0.MatPirates, propsRoot, boatPos, yaw + 32f, 1.35f, -0.06f);
                        if (boatGo != null) boatGo.name = "Boat_" + city.id;
                        propsPlaced += 2;
                    }
                }
            }
            // Module 3: Scatter small natural pebbles at bridgeheads (off road centerline & dry bank)
            for (int bi = 0; bi < bridgeSpans.Count; bi++)
            {
                var sp = bridgeSpans[bi];
                Vector3 dir = (sp.b - sp.a); dir.y = 0f;
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                Vector3 side = new(-dir.z, 0f, dir.x);
                for (int e = 0; e < 2; e++)
                {
                    Vector3 anchor = e == 0 ? sp.a : sp.b;
                    float sSign = ((bi + e) % 2 == 0) ? 1f : -1f;
                    Vector3 pp = anchor + side * (0.78f * sSign);
                    pp.y = SampleTerrainY(initial, rcol, pp.x, pp.z);
                    if (pp.y > 0.22f && cc0.RockCluster != null)
                    {
                        WorldMapCC0Bank.PlaceGrounded(cc0.RockCluster, cc0.MatNature, decorRoot, pp, (float)rng.NextDouble() * 360f, 0.58f + (float)rng.NextDouble() * 0.28f, -0.06f);
                        rocksPlaced++;
                    }
                }
            }
            Debug.Log($"[WorldMapCC0] Scattered {treesPlaced} wind-swaying flora, {rocksPlaced} rocks/cliffs/pebbles, {propsPlaced} rural/port props.");

            // Offline-bake 1024x1024 Linear WorldRoadDataMap (R=RoadSDF, G=Tier, B=Plaza/BridgeApron, A=WaterSDF)
            Texture2D roadDataTex = WorldRoadDataBaker.Bake(initial, bridgeSpans);
            if (arch.WorldRelief != null && roadDataTex != null)
            {
                if (arch.WorldRelief.HasProperty("_RoadDataMap")) arch.WorldRelief.SetTexture("_RoadDataMap", roadDataTex);
                if (arch.WorldRelief.HasProperty("_RoadBounds")) arch.WorldRelief.SetVector("_RoadBounds", WorldRoadDataBaker.DataBounds);
                EditorUtility.SetDirty(arch.WorldRelief);
                Debug.Log("[WorldMapFX] Bound Linear 1024x1024 WorldRoadDataMap to integrated URP_WorldMapRelief terrain shader.");
            }

            // Offline-bake 1024x1024 Linear RGBA32 WorldWaterDataMap AFTER bridges & coastal docks exist so ALL piers bake into A channel!
            Texture2D waterDataTex = WorldWaterDataBaker.Bake(initial, reliefMesh, bridgesRoot, propsRoot);
            if (arch.WorldSea != null && waterDataTex != null && arch.WorldSea.HasProperty("_WaterDataMap"))
            {
                arch.WorldSea.SetTexture("_WaterDataMap", waterDataTex);
                EditorUtility.SetDirty(arch.WorldSea);
                Debug.Log("[WorldMapFX] Bound Linear 1024x1024 WorldWaterDataMap to shared Env_WorldMapSea.mat.");
            }

            // Subtle low-altitude mist wisps (reduced count & opacity so scene stays razor-sharp and non-washed!)
            if (cloudTex != null)
            {
                Shader cloudSh = Shader.Find("Sprites/Default");
                var cloudMat = CreateOrLoadMat($"{MatDir}/Env_WorldMapMist.mat", cloudSh);
                cloudMat.enableInstancing = false;
                cloudMat.SetTexture("_MainTex", cloudTex);
                cloudMat.SetColor("_Color", new Color(0.95f, 0.92f, 0.86f, 0.07f));
                cloudMat.renderQueue = 3000;
                EditorUtility.SetDirty(cloudMat);

                var mistRoot = new GameObject("WorldMapMist").transform;
                for (int i = 0; i < 18; i++)
                {
                    float mx = 120f + (float)rng.NextDouble() * (CampaignConstants.MapWidth - 240f);
                    float my = 100f + (float)rng.NextDouble() * (CampaignConstants.MapHeight - 200f);
                    float h = CampaignReliefMath.Height(initial, mx, my);
                    if (h < 12f) continue;
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    q.name = "Mist_" + i;
                    Object.DestroyImmediate(q.GetComponent<Collider>());
                    q.transform.SetParent(mistRoot, false);
                    q.transform.position = new Vector3(CampaignReliefMath.ToWorldX(mx), Mathf.Max(1.8f, h * CampaignReliefMath.Unit + 1.2f), CampaignReliefMath.ToWorldZ(my));
                    q.transform.rotation = Quaternion.Euler(90f, (float)rng.NextDouble() * 360f, 0f);
                    float w = 10f + (float)rng.NextDouble() * 12f;
                    q.transform.localScale = new Vector3(w, w * 0.65f, 1f);
                    var mr = q.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = cloudMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }

            // Editor-only preview player piece so cold-boot scene looks populated before Play Mode
            var prevRoot = new GameObject("WorldMapPreviewActors").transform;
            if (generalPrefabs != null && generalPrefabs.Length > 0 && generalPrefabs[0] != null)
            {
                GameObject pg = (GameObject)PrefabUtility.InstantiatePrefab(generalPrefabs[0], prevRoot);
                pg.transform.position = CampaignReliefMath.ToWorldPos(initial, initial.player.x, initial.player.y, 0.05f);
                pg.transform.localScale = Vector3.one * 0.95f;
                var anim = pg.GetComponentInChildren<Animator>(true);
                if (anim != null) { anim.Play("idle", 0, 0f); anim.Update(0f); }
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.backgroundColor = new Color(0.10f, 0.24f, 0.34f, 1f);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.orthographic = false;
                cam.fieldOfView = 34f;
                var rotation = Quaternion.Euler(52f, 0f, 0f);
                cam.transform.SetPositionAndRotation(new Vector3(0f, 1.0f, -8f) - rotation * Vector3.forward * 145f, rotation);
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 560f;
                ConfigureUrpCamera(cam);
            }

            GameObject tent = BattleArtBuilder.Scenery("MilitaryTent_Ridge");
            var host = new GameObject("WorldMapHost");
            var view = host.AddComponent<WorldMapView>();
            var vso = new SerializedObject(view);
            vso.FindProperty("mapCamera").objectReferenceValue = cam;
            vso.FindProperty("reliefCollider").objectReferenceValue = rcol;
            if (generalPrefabs != null)
            {
                var gp = vso.FindProperty("generalPrefabs");
                gp.arraySize = generalPrefabs.Length;
                for (int i = 0; i < generalPrefabs.Length; i++) gp.GetArrayElementAtIndex(i).objectReferenceValue = generalPrefabs[i];
            }
            vso.FindProperty("soldierMarkerPrefab").objectReferenceValue = allySoldierPrefab;
            vso.FindProperty("cityFortPrefab").objectReferenceValue = arch.CityFort;
            vso.FindProperty("cityHousePrefab").objectReferenceValue = arch.CityHouse;
            vso.FindProperty("gatehousePrefab").objectReferenceValue = arch.Gatehouse;
            vso.FindProperty("tentPrefab").objectReferenceValue = tent;
            vso.FindProperty("timberMat").objectReferenceValue = timberMat;
            vso.FindProperty("cityStoneMat").objectReferenceValue = arch.CityStone;
            vso.FindProperty("flagMatTemplate").objectReferenceValue = arch.WorldFlag;
            vso.ApplyModifiedPropertiesWithoutUndo();

            view.ResetView();

            var ctrl = host.AddComponent<WorldMapController>();
            var cso = new SerializedObject(ctrl);
            cso.FindProperty("mapView").objectReferenceValue = view;
            cso.ApplyModifiedPropertiesWithoutUndo();

            // Bake precision WorldMap NavMeshSurface (Voxel 0.22, Road Cost=0.45, Bridge Walkable, Water Not Walkable!)
            Physics.SyncTransforms();
            var navSurface = reliefGo.AddComponent<NavMeshSurface>();
            navSurface.collectObjects = CollectObjects.All;
            navSurface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            navSurface.overrideVoxelSize = true;
            navSurface.voxelSize = 0.22f;
            navSurface.overrideTileSize = true;
            navSurface.tileSize = 256;
            navSurface.defaultArea = 0;
            navSurface.BuildNavMesh();
            Debug.Log($"[WorldMapNav] Baked precision NavMeshSurface (voxel=0.22, data={(navSurface.navMeshData != null ? navSurface.navMeshData.sourceBounds.ToString() : "null")}).");

            // Automated self-test: confirm cross-river paths succeed & detour strictly across bridges!
            void VerifyCrossing(string label, float x0, float y0, float x1, float y1)
            {
                Vector3 a = new(CampaignReliefMath.ToWorldX(x0), 0.6f, CampaignReliefMath.ToWorldZ(y0));
                Vector3 b = new(CampaignReliefMath.ToWorldX(x1), 0.6f, CampaignReliefMath.ToWorldZ(y1));
                UnityEngine.AI.NavMesh.SamplePosition(a, out var ha, 8f, UnityEngine.AI.NavMesh.AllAreas);
                UnityEngine.AI.NavMesh.SamplePosition(b, out var hb, 8f, UnityEngine.AI.NavMesh.AllAreas);
                var path = new UnityEngine.AI.NavMeshPath();
                bool ok = UnityEngine.AI.NavMesh.CalculatePath(ha.position, hb.position, UnityEngine.AI.NavMesh.AllAreas, path);
                float len = 0f;
                for (int k = 1; k < path.corners.Length; k++) len += Vector3.Distance(path.corners[k - 1], path.corners[k]);
                float straight = Vector3.Distance(ha.position, hb.position);
                Debug.Log($"[WorldMapNavTest] {label}: ok={ok} status={path.status} corners={path.corners.Length} straight={straight:F1}m routed={len:F1}m ratio={(len/Mathf.Max(0.1f,straight)):F2}x");
            }
            VerifyCrossing("NorthRiverCrossing", 1060f, 515f, 1120f, 300f);
            VerifyCrossing("SouthRiverCrossing", 1280f, 640f, 1200f, 786f);
            VerifyCrossing("MidOffRoadBridgeDetour", 980f, 620f, 980f, 840f);

            DynamicGI.UpdateEnvironment();
            EditorSceneManager.SaveScene(scene, WorldMapScenePath);
        }

        private static void AttachFieldDirectorToBattleScene(ArchitectureBank arch)
        {
            if (!File.Exists(BattleScenePath)) return;
            Scene scene = EditorSceneManager.OpenScene(BattleScenePath, OpenSceneMode.Single);
            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            if (slice == null) return;
            var dir = slice.GetComponent<BattleFieldDirector>();
            if (dir == null) dir = slice.gameObject.AddComponent<BattleFieldDirector>();
            var so = new SerializedObject(dir);
            so.FindProperty("gatehousePrefab").objectReferenceValue = arch.Gatehouse;
            so.FindProperty("portcullisPrefab").objectReferenceValue = arch.Portcullis;
            so.FindProperty("rampartPrefab").objectReferenceValue = arch.Rampart;
            so.FindProperty("cityFortPrefab").objectReferenceValue = arch.CityFort;
            so.FindProperty("cityHousePrefab").objectReferenceValue = arch.CityHouse;
            so.FindProperty("cityBeaconPrefab").objectReferenceValue = arch.CityBeacon;
            so.FindProperty("pineAPrefab").objectReferenceValue = BattleArtBuilder.Scenery("PineTree_A");
            so.FindProperty("pineBPrefab").objectReferenceValue = BattleArtBuilder.Scenery("PineTree_B");
            so.FindProperty("boulderAPrefab").objectReferenceValue = BattleArtBuilder.Scenery("Boulder_A");
            so.FindProperty("boulderBPrefab").objectReferenceValue = BattleArtBuilder.Scenery("Boulder_B");
            so.FindProperty("tentRoundPrefab").objectReferenceValue = BattleArtBuilder.Scenery("MilitaryTent_Round");
            so.FindProperty("brazierPrefab").objectReferenceValue = BattleArtBuilder.Scenery("FireBrazier");
            so.FindProperty("weaponRackPrefab").objectReferenceValue = BattleArtBuilder.Scenery("WeaponRack");
            so.FindProperty("grainSackPrefab").objectReferenceValue = BattleArtBuilder.Scenery("GrainSack");
            so.FindProperty("cratePrefab").objectReferenceValue = BattleArtBuilder.Scenery("SupplyCrate");
            so.FindProperty("terrainMaterial").objectReferenceValue = BattleArtBuilder.FieldGround();
            so.FindProperty("cityStoneMaterial").objectReferenceValue = arch.CityStone;
            so.ApplyModifiedPropertiesWithoutUndo();

            var sliceSo = new SerializedObject(slice);
            SerializedProperty horseProp = sliceSo.FindProperty("warHorsePrefab");
            if (horseProp != null) horseProp.objectReferenceValue = arch.WarHorse;
            sliceSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, BattleScenePath);
        }

        private static void BuildTownStreetScene(GameObject[] generalPrefabs, ArchitectureBank arch, VolumeProfile profile, Material skyMat)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            ApplyGoldenHourLighting(profile, skyMat, enableFog: true);

            var env = new GameObject("TownStreetEnv").transform;

            // Stone-paved main street & earthen plaza
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "StreetPaving";
            ground.transform.SetParent(env, false);
            ground.transform.position = new Vector3(0f, -0.5f, 4f);
            ground.transform.localScale = new Vector3(90f, 1f, 110f);
            Material roadMat = arch.WorldRoad;
            ground.GetComponent<Renderer>().sharedMaterial = roadMat != null ? roadMat : arch.CityStone;

            GameObject runner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            runner.name = "StoneAvenue";
            runner.transform.SetParent(env, false);
            runner.transform.position = new Vector3(0f, -0.46f, 2f);
            runner.transform.localScale = new Vector3(8.5f, 1f, 46f);
            runner.GetComponent<Renderer>().sharedMaterial = arch.CityStone;

            void Place(GameObject prefab, Vector3 pos, float yaw, float scale = 1f)
            {
                if (prefab == null) return;
                GameObject g = (GameObject)PrefabUtility.InstantiatePrefab(prefab, env);
                g.transform.position = pos;
                g.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                g.transform.localScale = Vector3.one * scale;
            }

            // South gatehouse, north prefectural hall, flanking walls & street-side shops
            Place(arch.Gatehouse, new Vector3(0f, 0f, -26.5f), 0f, 0.95f);
            Place(arch.CityFort, new Vector3(0f, 0f, 25f), 180f, 1.35f);
            for (float z = -18f; z <= 30f; z += 6f)
            {
                Place(arch.Rampart, new Vector3(-20f, 0f, z), 90f, 1.0f);
                Place(arch.Rampart, new Vector3(20f, 0f, z), -90f, 1.0f);
            }
            for (float x = -18f; x <= 18f; x += 6f)
            {
                Place(arch.Rampart, new Vector3(x, 0f, 30.5f), 180f, 1.0f);
            }
            foreach (float z in new[] { -12f, -4f, 4f, 12f, 19f })
            {
                Place(arch.CityHouse, new Vector3(-11.2f, 0f, z), 90f, 1.05f);
                Place(arch.CityHouse, new Vector3(11.2f, 0f, z), -90f, 1.05f);
            }

            GameObject brazier = BattleArtBuilder.Scenery("FireBrazier");
            if (BattleArtBuilder.Available)
            {
                Place(BattleArtBuilder.Building("SM_Prop_Market_Stall_01",3.6f), new Vector3(-6f,0,5f),90f,1f);
                Place(BattleArtBuilder.Building("SM_Prop_Market_Stall_03",3.6f), new Vector3(6f,0,5f),-90f,1f);
            }
            GameObject sack = BattleArtBuilder.Scenery("GrainSack");
            GameObject crate = BattleArtBuilder.Scenery("SupplyCrate");
            GameObject rack = BattleArtBuilder.Scenery("WeaponRack");
            GameObject pine = BattleArtBuilder.Scenery("PineTree_A");
            foreach (float z in new[] { -10f, 0f, 10f, 18f })
            {
                Place(brazier, new Vector3(-5.2f, 0f, z), 0f, 1.0f);
                Place(brazier, new Vector3(5.2f, 0f, z), 0f, 1.0f);
            }
            Place(sack, new Vector3(-6.8f, 0f, -7.2f), 20f, 1.25f);
            Place(crate, new Vector3(-6.8f, 0f, -5.0f), -12f, 1.20f);
            Place(rack, new Vector3(6.8f, 0f, -6.0f), -90f, 1.25f);
            Place(pine, new Vector3(-15f, 0f, 24f), 30f, 1.15f);
            Place(pine, new Vector3(15f, 0f, 24f), 140f, 1.20f);

            // Faction banners lining the avenue
            var banners = new List<Renderer>();
            Material timberMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_CampWood.mat");
            foreach (float z in new[] { -6f, 6f, 16f })
            {
                foreach (float sx in new[] { -5.4f, 5.4f })
                {
                    var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    pole.transform.SetParent(env, false);
                    pole.transform.position = new Vector3(sx, 2.4f, z);
                    pole.transform.localScale = new Vector3(0.10f, 2.4f, 0.10f);
                    if (timberMat != null) pole.GetComponent<Renderer>().sharedMaterial = timberMat;
                    var cloth = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cloth.transform.SetParent(env, false);
                    cloth.transform.position = new Vector3(sx + (sx < 0 ? 0.55f : -0.55f), 3.9f, z);
                    cloth.transform.localScale = new Vector3(0.95f, 1.15f, 0.06f);
                    cloth.GetComponent<Renderer>().sharedMaterial = arch.WorldFlag;
                    banners.Add(cloth.GetComponent<Renderer>());
                }
            }

            // Festival lantern orbs (toggled on when city.festival > 0)
            var festRoot = new GameObject("FestivalLanterns");
            festRoot.transform.SetParent(env, false);
            Material emberMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Env_Ember.mat");
            for (float z = -10f; z <= 16f; z += 6.5f)
            {
                for (float x = -4.2f; x <= 4.2f; x += 2.8f)
                {
                    var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.DestroyImmediate(orb.GetComponent<Collider>());
                    orb.transform.SetParent(festRoot.transform, false);
                    orb.transform.position = new Vector3(x, 4.6f - Mathf.Abs(x) * 0.08f, z);
                    orb.transform.localScale = Vector3.one * 0.42f;
                    if (emberMat != null) orb.GetComponent<Renderer>().sharedMaterial = emberMat;
                }
            }
            festRoot.SetActive(false);

            var districtRoot = new GameObject("DistrictWard").transform;
            districtRoot.SetParent(env, false);

            // Preview hero for editor cold-boot capture
            if (generalPrefabs != null && generalPrefabs.Length > 0 && generalPrefabs[0] != null)
            {
                GameObject ph = (GameObject)PrefabUtility.InstantiatePrefab(generalPrefabs[0]);
                ph.name = "TownPreviewHero";
                ph.transform.position = new Vector3(0f, 0f, -12f);
                var anim = ph.GetComponentInChildren<Animator>(true);
                if (anim != null) { anim.Play("idle", 0, 0f); anim.Update(0f); }
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.fieldOfView = 46f;
                cam.transform.position = new Vector3(0.4f, 4.1f, -19.2f);
                cam.transform.LookAt(new Vector3(0f, 1.9f, -4f));
                ConfigureUrpCamera(cam);
            }

            var ctrlGo = new GameObject("TownStreetController");
            var ctrl = ctrlGo.AddComponent<TownStreetController>();
            var tso = new SerializedObject(ctrl);
            tso.FindProperty("streetCamera").objectReferenceValue = cam;
            if (generalPrefabs != null)
            {
                var gp = tso.FindProperty("generalPrefabs");
                gp.arraySize = generalPrefabs.Length;
                for (int i = 0; i < generalPrefabs.Length; i++) gp.GetArrayElementAtIndex(i).objectReferenceValue = generalPrefabs[i];
            }
            tso.FindProperty("festivalLanternRoot").objectReferenceValue = festRoot;
            var brp = tso.FindProperty("factionBannerRenderers");
            brp.arraySize = banners.Count;
            for (int i = 0; i < banners.Count; i++) brp.GetArrayElementAtIndex(i).objectReferenceValue = banners[i];
            tso.FindProperty("districtPreviewRoot").objectReferenceValue = districtRoot;
            tso.FindProperty("housePrefab").objectReferenceValue = arch.CityHouse;
            tso.FindProperty("beaconPrefab").objectReferenceValue = arch.CityBeacon;
            tso.ApplyModifiedPropertiesWithoutUndo();

            DynamicGI.UpdateEnvironment();
            EditorSceneManager.SaveScene(scene, TownScenePath);
        }

        private static Color Hex(int rgb) =>
            new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

        // -------------------- Cold-Boot GPU Captures --------------------

        public static void CaptureCampaignScreenshots()
        {
            if (File.Exists(TitleScenePath))
            {
                EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Single);
                DynamicGI.UpdateEnvironment();
                Object.FindAnyObjectByType<BattlefieldAtmosphere>()?.Apply();
                var probe = Object.FindAnyObjectByType<ReflectionProbe>();
                if (probe != null) probe.RenderProbe();
                var ctrl = Object.FindAnyObjectByType<TitleScreenController>();
                ctrl?.BuildUiForPreview();
                RenderSceneWithCanvas(Camera.main, ctrl != null ? ctrl.TitleCanvas : null, "verify_title_screen.png");
                if (ctrl != null && ctrl.TitleCanvas != null) Object.DestroyImmediate(ctrl.TitleCanvas.gameObject);
            }

            if (File.Exists(WorldMapScenePath))
            {
                EditorSceneManager.OpenScene(WorldMapScenePath, OpenSceneMode.Single);
                DynamicGI.UpdateEnvironment();
                Object.FindAnyObjectByType<BattlefieldAtmosphere>()?.Apply();
                var probe = Object.FindAnyObjectByType<ReflectionProbe>();
                if (probe != null) probe.RenderProbe();
                var view = Object.FindAnyObjectByType<WorldMapView>();
                var ctrl = Object.FindAnyObjectByType<WorldMapController>();
                CampaignState preview = CampaignRules.CreateInitialCampaign(0);
                if (view != null)
                {
                    view.SetPreviewState(preview);
                    view.ResetView();
                    RenderSceneWithCanvas(Camera.main, null, "verify_world_map.png");
                    if (ctrl != null)
                    {
                        view.Initialize(preview);
                        view.FocusOn(new Vector2(1260f, 600f), 1.65f);
                        ctrl.BuildPreviewUi(preview);
                        Canvas c = ctrl.WorldCanvas;
                        RenderSceneWithCanvas(Camera.main, c, "verify_world_map_ui.png", () => ctrl.RefreshNameplates());
                        if (c != null) Object.DestroyImmediate(c.gameObject);
                    }
                    view.FocusOn(new Vector2(1180f, 540f), 2.8f); // Close-up of Crownhold + mounted pawns + flowing river bridge
                    RenderSceneWithCanvas(Camera.main, null, "verify_world_map_zoom.png");
                }
            }

            if (File.Exists(TownScenePath))
            {
                EditorSceneManager.OpenScene(TownScenePath, OpenSceneMode.Single);
                DynamicGI.UpdateEnvironment();
                Object.FindAnyObjectByType<BattlefieldAtmosphere>()?.Apply();
                var probe = Object.FindAnyObjectByType<ReflectionProbe>();
                if (probe != null) probe.RenderProbe();
                RenderSceneWithCanvas(Camera.main, null, "verify_town_street.png");
            }
        }

        private static void RenderSceneWithCanvas(Camera cam, Canvas canvas, string fileName, System.Action beforeRender = null)
        {
            if (cam == null) return;
            RenderMode prevMode = canvas != null ? canvas.renderMode : RenderMode.ScreenSpaceOverlay;
            Camera prevCam = canvas != null ? canvas.worldCamera : null;
            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 2.0f;
                Canvas.ForceUpdateCanvases();
            }

            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.aspect = 1280f / 720f;
            beforeRender?.Invoke();
            if (canvas != null) Canvas.ForceUpdateCanvases();
            cam.Render();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            cam.ResetAspect();
            rt.Release();
            Object.DestroyImmediate(rt);

            string outPath = Path.GetFullPath(fileName);
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            if (canvas != null)
            {
                canvas.renderMode = prevMode;
                canvas.worldCamera = prevCam;
            }
            Debug.Log($"[ColdBootVerify] Saved {fileName}");
        }
    }
}

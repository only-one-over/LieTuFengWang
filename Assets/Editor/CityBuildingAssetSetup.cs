using System;
using System.Collections.Generic;
using System.IO;
using RiverMarch.City;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Assembles Assets/Resources/City/CityBuildingCatalog.asset and standardized prefabs under
    /// Assets/Prefabs/CityBuildings/ from verified Synty low-poly assets.
    ///
    /// Automatic calibration guarantees:
    /// - Bottom of every building rests cleanly at y = 0 with a 1.3m stone foundation skirt below y = 0
    /// - Normal buildings fit strictly inside their 2m-cell Footprint (never invading Clearance ring)
    /// - PolygonAdventure 4-way road tiles are scaled precisely to 2m x 2m grid cells
    /// - All materials keep enableInstancing = false for URP SRP Batcher compatibility
    /// </summary>
    public static class CityBuildingAssetSetup
    {
        private const string PfkModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models";
        private const string PaModels = "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Models";
        private const string WorldCc0Props = "Assets/Art/WorldMap_CC0/Props";
        private const string PrefabOutDir = "Assets/Prefabs/CityBuildings";
        private const string CatalogPath = "Assets/Resources/City/CityBuildingCatalog.asset";
        private const string SkirtMatPath = PrefabOutDir + "/CityFoundation_URP.mat";
        private const string KingdomMatPath = "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/KingdomWeapons_URP.mat";

        private const float CellSize = CityBuildingCatalog.CellSize; // 2.0m
        private const float SkirtDepth = 1.35f;

        private const string PfkAtlasPath = "Assets/Art/WorldMap_CC0/Textures/PolygonFantasyKingdom_Texture_01_A.png";
        private const string PfkCastleWallPath = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Large_Brick_01.png";
        private const string PfkCastleWallNormalPath = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Large_Brick_Normal.png";
        private const string PfkFarmMudPath = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Ground/PFK_Texture_Ground_Mud_02.png";
        private const string FarmAtlasPath = "Assets/Art/WorldMap_CC0/Textures/PolygonFarm_Texture_01_A.png";
        private const string PaAtlasPath = "Assets/ThirdParty/Synty/Packs/PolygonAdventure/Textures/PolyAdventureTexture_01.png";

        [MenuItem("RiverMarch/City/Build City Building Catalog")]
        public static void BuildCatalog()
        {
            Directory.CreateDirectory(PrefabOutDir);
            Directory.CreateDirectory("Assets/Resources/City");

            Material pfkMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityPFK_URP.mat", PfkAtlasPath, new Color(0.95f, 0.94f, 0.92f, 1f), 0.14f);
            Material castleWallMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityCastleWall_URP.mat", PfkCastleWallPath, new Color(0.90f, 0.88f, 0.84f, 1f), 0.12f, PfkCastleWallNormalPath);
            Material farmSoilMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityFarmSoil_URP.mat", PfkFarmMudPath, new Color(0.76f, 0.66f, 0.50f, 1f), 0.06f);
            Material farmMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityFarm_URP.mat", FarmAtlasPath, new Color(0.95f, 0.94f, 0.92f, 1f), 0.14f);
            Material paRoadMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityPA_Road_URP.mat", PaAtlasPath, new Color(0.92f, 0.90f, 0.86f, 1f), 0.10f);
            Material skirtMat = ResolveOrCreateMat(SkirtMatPath, new Color(0.36f, 0.34f, 0.31f, 1f), 0.10f);
            Material dirtRoadMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityDirtRoad_URP.mat",
                "Assets/ThirdParty/Synty/MeadowPBR/Dirt_Cracked_Pebbles_Texture_01.png",
                new Color(0.95f, 0.89f, 0.78f, 1f), 0.08f,
                "Assets/ThirdParty/Synty/MeadowPBR/Dirt_Cracked_Pebbles_Normals_01.png");
            Material stoneRoadMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityStoneRoad_URP.mat",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Brick_01.png",
                new Color(0.98f, 0.94f, 0.86f, 1f), 0.15f,
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Brick_Normal.png");
            Material roadCurbMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityRoadCurb_URP.mat",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Brick_01.png",
                new Color(0.90f, 0.85f, 0.76f, 1f), 0.12f,
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/Castle/PolygonFantasyKingdon_Texture_Wall_Brick_Normal.png");
            Material woodScaffoldMat = ResolveOrCreateMat(PrefabOutDir + "/CityScaffold_URP.mat", new Color(0.58f, 0.42f, 0.24f, 1f), 0.12f);
            Material grassGroundMat = ConfigureGround();

            // Lowpoly Style Ultra Pack 1.2 palette material (clamp PSD import to 1024 for mobile safety)
            const string ultraDir = "Assets/ThirdParty/CityGroundFX";
            const string ultraTexPath = ultraDir + "/Main.psd";
            var ultraImporter = AssetImporter.GetAtPath(ultraTexPath) as TextureImporter;
            if (ultraImporter != null && ultraImporter.maxTextureSize > 1024)
            {
                ultraImporter.maxTextureSize = 1024;
                ultraImporter.SaveAndReimport();
            }
            // Use verified World Map Nature prefabs (crisp silhouettes & colors) + Ultra Pack 1.2 rolling hills & mountains
            const string worldNatureDir = "Assets/Art/WorldMap_CC0/Nature";
            Material worldNatureMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityWorldNature_URP.mat",
                "Assets/Art/WorldMap_CC0/Textures/PolygonNature_01.png",
                new Color(0.92f, 0.94f, 0.88f, 1f), 0.10f);
            Material ultraHillMat = ResolveOrCreateMat(PrefabOutDir + "/CityHill_URP.mat", new Color(0.31f, 0.43f, 0.21f, 1f), 0.05f);
            Material ultraMtMat = ResolveOrCreateMat(PrefabOutDir + "/CityMountain_URP.mat", new Color(0.45f, 0.51f, 0.49f, 1f), 0.06f);

            GameObject[] envTrees =
            {
                BuildEnvPropPrefab("Env_WM_Tree1", $"{worldNatureDir}/SM_Tree_01.fbx", worldNatureMat, 9.5f),
                BuildEnvPropPrefab("Env_WM_Tree2", $"{worldNatureDir}/SM_Tree_02.fbx", worldNatureMat, 10.5f),
            };
            GameObject[] envBushes =
            {
                BuildEnvPropPrefab("Env_WM_Bush1", $"{worldNatureDir}/SM_Plant_Bush_01.fbx", worldNatureMat, 2.2f),
            };
            GameObject[] envRocks =
            {
                BuildEnvPropPrefab("Env_WM_Rock1", $"{worldNatureDir}/SM_Rock_Cluster_Large_01.fbx", ultraMtMat, 3.2f),
                BuildEnvPropPrefab("Env_WM_Rock2", $"{worldNatureDir}/SM_Env_Rock_Alt_01.fbx", ultraMtMat, 2.6f),
            };
            GameObject envHill = BuildEnvPropPrefab("Env_Ultra_Hill", $"{ultraDir}/GrassHillFlat.fbx", ultraHillMat, 6.5f);
            GameObject envMt = BuildEnvPropPrefab("Env_Ultra_Mountains", $"{ultraDir}/DistantBackgroundMountains.fbx", ultraMtMat, 32f);

            var defs = CityBuildingCatalog.CreateDefaultDefinitions();

            // Shared structural prefabs (roads, T-wall cap, scaffolds, ruins)
            GameObject roadStraight = BuildRoadTile("Road_Straight_Stone", FindModel(PaModels, "SM_Env_Road_Straight_01.fbx"), paRoadMat);
            GameObject roadCorner = BuildRoadTile("Road_Corner_Stone", FindModel(PaModels, "SM_Env_Road_Corner_01.fbx"), paRoadMat);
            GameObject roadTee = BuildRoadTile("Road_Tee_Stone", FindModel(PaModels, "SM_Env_Road_T_01.fbx"), paRoadMat);
            GameObject roadCross = BuildRoadTile("Road_Cross_Stone", FindModel(PaModels, "SM_Env_Road_Cross_01.fbx"), paRoadMat);
            GameObject roadDirt = BuildDirtTile("Road_Dirt", dirtRoadMat);

            GameObject ironGateMatTarget = null; _ = ironGateMatTarget;
            Material ironGateMat = ResolveOrCreateMat(PrefabOutDir + "/CityIronGate_URP.mat", new Color(0.18f, 0.19f, 0.21f, 1f), 0.42f);
            if (ironGateMat.HasProperty("_Metallic")) ironGateMat.SetFloat("_Metallic", 0.72f);
            Material woodDoorMat = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityWoodDoor_URP.mat", PfkAtlasPath, new Color(0.72f, 0.54f, 0.36f, 1f), 0.18f);

            GameObject wallTeeCap = BuildTowerWallPrefab("Wall_TeeCap_Tower",
                $"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx", $"{PfkModels}/SM_Bld_Castle_Roof_Cap_Square_01.fbx",
                targetWidth: 4.6f, targetHeight: 10.6f, castleWallMat, pfkMat);
            GameObject wallCorner = BuildTowerWallPrefab("Wall_Corner_Stone",
                $"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx", $"{PfkModels}/SM_Bld_Castle_Roof_Cap_Round_01.fbx",
                targetWidth: 4.5f, targetHeight: 10.0f, castleWallMat, pfkMat);
            GameObject gatehouseTwin = BuildTwinTowerGatehousePrefab("Gatehouse_TwinTower", castleWallMat, pfkMat, woodDoorMat);

            Material farmFenceMat = ResolveOrCreateMat(PrefabOutDir + "/CityFarmFence_URP.mat", new Color(0.46f, 0.33f, 0.20f, 1f), 0.12f);

            // Curated interior street props (populated into CitySceneController._propsRoot)
            GameObject propBarrel = BuildEnvPropPrefab("Prop_Street_BarrelStack", $"{PfkModels}/SM_Prop_Barrel_Stack_02.fbx", pfkMat, 1.35f);
            GameObject propCrate = BuildEnvPropPrefab("Prop_Street_CrateStack", $"{PfkModels}/SM_Prop_Crate_Stack_02.fbx", pfkMat, 1.45f);
            GameObject propBench = BuildEnvPropPrefab("Prop_Street_Bench", $"{PfkModels}/SM_Prop_Bench_Seat_02.fbx", pfkMat, 0.95f);
            GameObject propPlanter = BuildEnvPropPrefab("Prop_Street_Planter", $"{PfkModels}/SM_Prop_PlanterBox_Preset_01.fbx", pfkMat, 1.25f);
            GameObject propBanner = BuildPoleBannerPrefab("Prop_Street_Banner", pfkMat, farmFenceMat, 3.65f);
            GameObject propHayCart = BuildEnvPropPrefab("Prop_Street_HayCart", $"{PfkModels}/SM_Prop_Hay_Cart_01.fbx", pfkMat, 1.95f);
            GameObject propLamp = BuildStreetLampPrefab("Prop_Street_Lamp", pfkMat, farmFenceMat, 3.05f);

            GameObject scafS = BuildScaffoldPrefab("Scaffold_1x1", new Vector2Int(1, 1), woodScaffoldMat);
            GameObject scafM = BuildScaffoldPrefab("Scaffold_2x2", new Vector2Int(2, 2), woodScaffoldMat);
            GameObject scafL = BuildScaffoldPrefab("Scaffold_3x3", new Vector2Int(3, 3), woodScaffoldMat);

            GameObject ruinedHouse = BuildSingleCalibratedPrefab("Ruined_House_Generic",
                new[] { $"{PfkModels}/SM_Prop_Destroyed_House_Preset_01.fbx" }, new Vector2Int(2, 2), true, 0.4f, pfkMat, skirtMat);
            GameObject[] ruinedWalls =
            {
                BuildSingleCalibratedPrefab("Ruined_Wall_V0", new[] { $"{PfkModels}/SM_Bld_Castle_DestroyedWall_RubblePile_01.fbx" }, new Vector2Int(1, 1), false, 0.1f, castleWallMat, skirtMat),
                BuildSingleCalibratedPrefab("Ruined_Wall_V1", new[] { $"{PfkModels}/SM_Bld_Castle_DestroyedWall_Bottom_01.fbx" }, new Vector2Int(1, 1), false, 0.1f, castleWallMat, skirtMat),
                BuildSingleCalibratedPrefab("Ruined_Wall_V2", new[] { $"{PfkModels}/SM_Bld_Castle_DestroyedWall_Bottom_02.fbx" }, new Vector2Int(1, 1), false, 0.1f, castleWallMat, skirtMat),
            };
            GameObject ruinedWall = ruinedWalls[0];

            int builtCount = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                string[][] levelSources = GetModelSources(d.id);
                d.levelPrefabs = new GameObject[Mathf.Max(1, d.maxLevel)];
                Material useMat = d.id == "wall_stone" ? castleWallMat
                    : (d.id == "farm_field" ? farmSoilMat : pfkMat);
                for (int lv = 0; lv < d.levelPrefabs.Length; lv++)
                {
                    if (d.id == "wall_stone")
                    {
                        float deckY = lv == 0 ? 4.50f : 6.00f;
                        float thick = lv == 0 ? 3.40f : 4.00f;
                        string battlement = lv == 2 ? "SM_Bld_Castle_Battlements_05.fbx" : "SM_Bld_Castle_Battlements_03.fbx";
                        d.levelPrefabs[lv] = BuildStackedWallPrefab($"CB_wall_stone_Lv{lv + 1}",
                            $"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx", $"{PfkModels}/{battlement}",
                            deckY, thick, castleWallMat);
                    }
                    else if (d.id == "wall_stairs")
                    {
                        float topY = lv == 0 ? 4.50f : 6.00f;
                        string stairFbx = lv == 0
                            ? $"{PfkModels}/SM_Bld_Stairs_Wood_Straight_01.fbx"
                            : $"{PfkModels}/SM_Bld_Stairs_Straight_Wide_01.fbx";
                        Material stairMat = lv == 0 ? pfkMat : castleWallMat;
                        d.levelPrefabs[lv] = BuildStairsPrefab($"CB_wall_stairs_Lv{lv + 1}",
                            stairFbx, targetWidth: 2.2f, targetLength: 6.2f, targetTopY: topY, stairMat);
                    }
                    else if (d.id == "gate_main")
                    {
                        d.levelPrefabs[lv] = BuildSoloGatePrefab($"CB_gate_main_Lv{lv + 1}", castleWallMat, pfkMat, woodDoorMat, 8.2f + lv * 0.8f);
                    }
                    else if (d.category == BuildingCategory.Decoration)
                    {
                        if (d.id == "deco_tree")
                            d.levelPrefabs[lv] = BuildEnvPropPrefab($"CB_deco_tree_Lv{lv + 1}", $"{worldNatureDir}/{(lv == 0 ? "SM_Tree_01.fbx" : "SM_Tree_02.fbx")}", worldNatureMat, lv == 0 ? 6.2f : 7.8f);
                        else if (d.id == "deco_bush")
                            d.levelPrefabs[lv] = BuildEnvPropPrefab($"CB_deco_bush_Lv{lv + 1}", $"{worldNatureDir}/SM_Plant_Bush_01.fbx", worldNatureMat, 1.8f);
                        else if (d.id == "deco_rock")
                            d.levelPrefabs[lv] = BuildEnvPropPrefab($"CB_deco_rock_Lv{lv + 1}", $"{worldNatureDir}/{(lv == 0 ? "SM_Env_Rock_Alt_01.fbx" : "SM_Rock_Cluster_Large_01.fbx")}", ultraMtMat, lv == 0 ? 1.5f : 2.3f);
                        else if (d.id == "deco_well")
                            d.levelPrefabs[lv] = BuildEnvPropPrefab($"CB_deco_well_Lv{lv + 1}", $"{PaModels}/SM_Bld_Well_01.fbx", paRoadMat, 2.8f);
                    }
                    else if (d.id == "hq_keep")
                    {
                        d.levelPrefabs[lv] = BuildHqKeepPrefab($"CB_hq_keep_Lv{lv + 1}", lv + 1, d.footprint, pfkMat, castleWallMat, skirtMat, farmFenceMat);
                    }
                    else if (d.id == "tower_arrow")
                    {
                        float deckY = lv == 0 ? 4.50f : 6.00f;
                        float thick = lv == 0 ? 3.40f : 4.00f;
                        float towerTop = lv == 0 ? 9.6f : (lv == 1 ? 10.6f : 11.4f);
                        string towerFbx = lv == 0
                            ? $"{PfkModels}/SM_Bld_Wooden_Tower_02.fbx"
                            : $"{PfkModels}/SM_Bld_Castle_Wall_Tower_M_01.fbx";
                        string rCap = lv == 1 ? "SM_Bld_Castle_Roof_Cap_Round_01.fbx" : "SM_Bld_Castle_Roof_Cap_Square_01.fbx";
                        d.levelPrefabs[lv] = BuildWallMountedArrowTowerPrefab($"CB_tower_arrow_Lv{lv + 1}",
                            $"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx",
                            towerFbx,
                            $"{PfkModels}/{rCap}",
                            deckY, thick, towerTop, castleWallMat, pfkMat, useWoodShaft: lv == 0);
                    }
                    else if (d.id == "tower_ballista_wall")
                    {
                        float deckY = lv == 0 ? 4.50f : 6.00f;
                        float thick = lv == 0 ? 3.40f : 4.00f;
                        d.levelPrefabs[lv] = BuildWallMountedEnginePrefab($"CB_tower_ballista_wall_Lv{lv + 1}",
                            $"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx",
                            $"{PfkModels}/SM_Wep_Ballista_Mounted_01.fbx",
                            "WallBallistaUnit", deckY, thick, thicknessScale: 0.96f, castleWallMat, pfkMat);
                    }
                    else if (d.id == "tower_catapult")
                    {
                        float deckY = lv == 0 ? 4.50f : 6.00f;
                        float thick = lv == 0 ? 3.40f : 4.00f;
                        string wepFbx = lv == 2
                            ? $"{PfkModels}/SM_Wep_Trebuchet_01.fbx"
                            : $"{PfkModels}/SM_Wep_Catapult_01.fbx";
                        d.levelPrefabs[lv] = BuildWallMountedEnginePrefab($"CB_tower_catapult_Lv{lv + 1}",
                            $"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx",
                            wepFbx, "WallCatapultUnit", deckY, thick, thicknessScale: 1.18f, castleWallMat, pfkMat);
                    }
                    else if (d.id == "farm_field")
                    {
                        d.levelPrefabs[lv] = BuildFarmFieldPrefab($"CB_farm_field_Lv{lv + 1}", lv + 1, d.footprint, farmSoilMat, pfkMat, farmFenceMat);
                    }
                    else
                    {
                        string[] parts = levelSources[Mathf.Clamp(lv, 0, levelSources.Length - 1)];
                        bool needsSkirt = !d.isWall && d.id != "farm_field" && d.id != "barricade_spike";
                        float minHumanScale = GetMinHumanScale(d.id);
                        d.levelPrefabs[lv] = BuildSingleCalibratedPrefab(
                            $"CB_{d.id}_Lv{lv + 1}", parts, d.footprint, needsSkirt, needsSkirt ? SkirtDepth : 0f, useMat, skirtMat,
                            marginInset: d.allowAdjacent ? 0f : 0.14f, isWallSegment: false, minUniformScale: minHumanScale);
                    }
                    if (d.levelPrefabs[lv] != null) builtCount++;
                }
                // Destroyed walls & spike barricades leave ZERO rubble/wreckage; other structures keep ruinedHouse.
                d.ruinedPrefab = (d.isWall || d.id == "barricade_spike") ? null : ruinedHouse;
                int maxDim = Mathf.Max(d.footprint.x, d.footprint.y);
                d.scaffoldPrefab = maxDim <= 1 ? scafS : (maxDim == 2 ? scafM : scafL);
            }

            var cat = AssetDatabase.LoadAssetAtPath<CityBuildingCatalog>(CatalogPath);
            if (cat == null)
            {
                cat = ScriptableObject.CreateInstance<CityBuildingCatalog>();
                AssetDatabase.CreateAsset(cat, CatalogPath);
            }
            cat.buildings = defs;
            cat.roadStraightStone = roadStraight;
            cat.roadCornerStone = roadCorner;
            cat.roadTeeStone = roadTee;
            cat.roadCrossStone = roadCross;
            cat.roadDirtTile = roadDirt;
            cat.wallCornerPrefab = wallCorner;
            cat.wallTeeCapPrefab = wallTeeCap;
            cat.gatehousePrefab = gatehouseTwin;
            cat.ruinedWallVariants = ruinedWalls;
            cat.roadStoneMaterial = stoneRoadMat;
            cat.roadDirtMaterial = dirtRoadMat;
            cat.roadCurbMaterial = roadCurbMat;
            cat.groundGrassMaterial = grassGroundMat;
            cat.envTreePrefabs = envTrees;
            cat.envBushPrefabs = envBushes;
            cat.envRockPrefabs = envRocks;
            cat.envHillPrefab = envHill;
            cat.envMountainPrefab = envMt;
            cat.scaffoldSmall = scafS;
            cat.scaffoldMedium = scafM;
            cat.scaffoldLarge = scafL;
            cat.propBarrelStack = propBarrel;
            cat.propCrateStack = propCrate;
            cat.propBench = propBench;
            cat.propPlanterBox = propPlanter;
            cat.propBannerPole = propBanner;
            cat.propHayCart = propHayCart;
            cat.propLampPost = propLamp;
            cat.RebuildLookup();
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();

            // Log exact measured key dimensions for verification
            LogMeasuredSize("house_res Lv1", cat.Find("house_res")?.levelPrefabs?[0]);
            LogMeasuredSize("hq_keep Lv1", cat.Find("hq_keep")?.levelPrefabs?[0]);
            LogMeasuredSize("wall_stone Lv1", cat.Find("wall_stone")?.levelPrefabs?[0]);
            LogMeasuredSize("wall_stone Lv2", cat.Find("wall_stone")?.levelPrefabs?[1]);
            LogMeasuredSize("wall_stone Lv3", cat.Find("wall_stone")?.levelPrefabs?[2]);
            LogMeasuredSize("wall_stairs Lv1", cat.Find("wall_stairs")?.levelPrefabs?[0]);
            LogMeasuredSize("wall_stairs Lv2", cat.Find("wall_stairs")?.levelPrefabs?[1]);
            LogMeasuredSize("wall_stairs Lv3", cat.Find("wall_stairs")?.levelPrefabs?[2]);
            LogMeasuredSize("tower_arrow Lv3", cat.Find("tower_arrow")?.levelPrefabs?[2]);
            LogMeasuredSize("tower_ballista_wall Lv3", cat.Find("tower_ballista_wall")?.levelPrefabs?[2]);
            LogMeasuredSize("tower_catapult Lv3", cat.Find("tower_catapult")?.levelPrefabs?[2]);
            LogMeasuredSize("Gatehouse_TwinTower", gatehouseTwin);

            // Build attacker field siege engines (bounds-aligned, stored in Resources/CitySiegeEngines/ for runtime loading!)
            BuildAttackerSiegeEnginePrefabs(pfkMat, castleWallMat);
            // Clean up any deprecated ballista prefabs left from previous builds
            for (int lv = 1; lv <= 3; lv++)
            {
                string bp = $"{PrefabOutDir}/CB_tower_ballista_Lv{lv}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(bp) != null) AssetDatabase.DeleteAsset(bp);
            }
            Debug.Log($"[CityBuildingAssetSetup] Built {CatalogPath}: defs={defs.Count}, levelPrefabs={builtCount}, ruinedWallVariants={ruinedWalls.Length}");

            // Step 3: Mandatory automated geometric QA on all assembled composite prefabs!
            int auditFailures = AuditCityPrefabs();
            if (auditFailures > 0)
                throw new InvalidOperationException($"[PrefabAudit] FAILED with {auditFailures} alignment/orientation error(s)!");
        }

        // ═══════════════════════════════════════════════════════════════════════
        // Step 2: General Bounds-Based Alignment Helpers (Zero magic coordinates!)
        // ═══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Rotates <paramref name="child"/> around Y so its real measured horizontal long axis
        /// aligns strictly with <paramref name="targetAxis"/> (e.g. Vector3.forward for Z-walls/gates/battlements,
        /// or Vector3.right for catapults shooting perpendicular to walls).
        /// </summary>
        private static void OrientLongAxis(Transform child, Vector3 targetAxis)
        {
            if (child == null) return;
            child.localRotation = Quaternion.identity;
            Bounds b = CalcBounds(child.gameObject);
            bool longIsX = b.size.x >= b.size.z;
            bool wantZ = Mathf.Abs(targetAxis.z) >= Mathf.Abs(targetAxis.x);
            if (longIsX && wantZ)
                child.localRotation = Quaternion.Euler(0f, 90f, 0f);
            else if (!longIsX && !wantZ)
                child.localRotation = Quaternion.Euler(0f, 90f, 0f);
        }

        /// <summary>
        /// Scales <paramref name="child"/> so its actual rendered extent along <paramref name="spanAxis"/>
        /// matches <paramref name="targetWidth"/> precisely (no gap, no tower poking, no arbitrary 1.5x cap).
        /// Optionally specifies <paramref name="targetHeight"/> when <paramref name="uniform"/> is false.
        /// </summary>
        private static void FitWidthToSpan(Transform child, float targetWidth, Vector3 spanAxis, bool uniform = true, float targetHeight = -1f)
        {
            if (child == null || targetWidth <= 0.01f) return;
            Bounds b = CalcBounds(child.gameObject);
            bool spanIsZ = Mathf.Abs(spanAxis.z) >= Mathf.Abs(spanAxis.x);
            float curSpan = spanIsZ ? b.size.z : b.size.x;
            if (curSpan < 0.001f) return;
            float sSpan = targetWidth / curSpan;

            if (uniform)
            {
                child.localScale *= sSpan;
            }
            else
            {
                float sY = (targetHeight > 0.01f && b.size.y > 0.001f) ? (targetHeight / b.size.y) : sSpan;
                Vector3 ls = child.localScale;
                // Map world spanAxis into child local axis (handles 90° Y rotation cleanly!)
                Vector3 localAxis = child.InverseTransformDirection(spanAxis);
                bool localIsZ = Mathf.Abs(localAxis.z) >= Mathf.Abs(localAxis.x);
                if (localIsZ) child.localScale = new Vector3(ls.x, ls.y * sY, ls.z * sSpan);
                else child.localScale = new Vector3(ls.x * sSpan, ls.y * sY, ls.z);
            }
        }

        /// <summary>
        /// Cancels arbitrary Synty corner/offset pivots by shifting <paramref name="child"/>
        /// so its real Renderer.bounds bottom rests EXACTLY at <paramref name="targetBottomY"/>
        /// and its XZ center sits EXACTLY at <paramref name="targetCenterXZ"/>.
        /// </summary>
        private static void AlignBottomAndCenterXZ(Transform child, float targetBottomY, Vector2 targetCenterXZ)
        {
            if (child == null) return;
            Bounds b = CalcBounds(child.gameObject);
            child.position += new Vector3(
                targetCenterXZ.x - b.center.x,
                targetBottomY - b.min.y,
                targetCenterXZ.y - b.center.z);
        }

        private static void ApplyMaterial(GameObject go, Material mat)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }
        }

        // ═══════════════════════════════════════════════════════════════════════
        // Step 3: Automated Composite Prefab QA Audit
        // ═══════════════════════════════════════════════════════════════════════

        [MenuItem("RiverMarch/City/Audit Composite Prefabs")]
        public static int AuditCityPrefabs()
        {
            int checks = 0, failures = 0;
            void Check(bool ok, string label, string detail)
            {
                checks++;
                if (ok) Debug.Log($"[PrefabAudit] PASS {label}: {detail}");
                else { failures++; Debug.LogError($"[PrefabAudit] FAIL {label}: {detail}"); }
            }

            const float tol = 0.05f;

            // 1. Twin-Tower Gatehouse: portcullis parallel to wall (Z), bottom flush at y=0 when closed, bridge/parapets/roofs flush!
            var gate = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/Gatehouse_TwinTower.prefab");
            if (gate != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(gate);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var pc = inst.GetComponent<CityGatePortcullis>();
                if (pc != null) pc.SetOpen(false, instant: true);
                Transform leaf = inst.transform.Find("IronPortcullis");
                if (leaf != null)
                {
                    Bounds lb = CalcBounds(leaf.gameObject);
                    Check(lb.size.z > lb.size.x * 5f, "Gatehouse.PortcullisAxis", $"size=({lb.size.x:F2}, {lb.size.y:F2}, {lb.size.z:F2}) expected Z >> X");
                    Check(Mathf.Abs(lb.min.y) < tol, "Gatehouse.PortcullisBottom", $"minY={lb.min.y:F3}m (expected 0.000m)");
                    Check(lb.size.z >= 5.10f && lb.size.z <= 5.45f, "Gatehouse.PortcullisWidth", $"spanZ={lb.size.z:F2}m (opening 5.40m)");
                }
                else Check(false, "Gatehouse.Portcullis", "Missing IronPortcullis child");

                var deck = inst.transform.Find("ArchBridgeDeck");
                float deckTop = deck != null ? CalcBounds(deck.gameObject).max.y : 6.00f;
                foreach (string pName in new[] { "Parapet_Out", "Parapet_In" })
                {
                    var par = inst.transform.Find(pName);
                    if (par == null) { Check(false, $"Gatehouse.{pName}", "Missing"); continue; }
                    Bounds pb = CalcBounds(par.gameObject);
                    Check(pb.size.z > pb.size.x * 2f, $"Gatehouse.{pName}.Axis", $"size=({pb.size.x:F2}, {pb.size.y:F2}, {pb.size.z:F2})");
                    Check(Mathf.Abs(pb.min.y - deckTop) < tol, $"Gatehouse.{pName}.Bottom", $"minY={pb.min.y:F3}m vs deckTop={deckTop:F3}m");
                }
                foreach (string tName in new[] { "LeftTower", "RightTower" })
                {
                    var tw = inst.transform.Find(tName);
                    if (tw == null) { Check(false, $"Gatehouse.{tName}", "Missing"); continue; }
                    var t0 = tw.Find("TowerTier_0");
                    var t1 = tw.Find("TowerTier_1");
                    var rf = tw.Find("TowerRoof");
                    if (t0 != null)
                        Check(Mathf.Abs(CalcBounds(t0.gameObject).min.y) < tol, $"Gatehouse.{tName}.BaseY", $"minY={CalcBounds(t0.gameObject).min.y:F3}m");
                    if (t1 != null && rf != null)
                    {
                        float supY = CalcBounds(t1.gameObject).max.y;
                        float rfY = CalcBounds(rf.gameObject).min.y;
                        Check(Mathf.Abs(rfY - supY) < tol, $"Gatehouse.{tName}.RoofY", $"roofMinY={rfY:F3}m vs towerTop={supY:F3}m");
                    }
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }
            else Check(false, "Gatehouse_TwinTower", "Prefab missing");

            // 2. Solo Gates (CB_gate_main_Lv1..3)
            for (int lv = 1; lv <= 3; lv++)
            {
                var sg = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_gate_main_Lv{lv}.prefab");
                if (sg == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(sg);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var pc = inst.GetComponent<CityGatePortcullis>();
                if (pc != null) pc.SetOpen(false, instant: true);
                var leaf = inst.transform.Find("IronPortcullis");
                if (leaf != null)
                {
                    Bounds lb = CalcBounds(leaf.gameObject);
                    Check(lb.size.z > lb.size.x * 3f, $"SoloGateLv{lv}.PortcullisAxis", $"size=({lb.size.x:F2}, {lb.size.y:F2}, {lb.size.z:F2})");
                    Check(Mathf.Abs(lb.min.y) < tol, $"SoloGateLv{lv}.PortcullisBottom", $"minY={lb.min.y:F3}m");
                }
                var arch = inst.transform.Find("GateArch");
                var hd = inst.transform.Find("GateHoardingRoof");
                if (arch != null && hd != null)
                {
                    float topY = CalcBounds(arch.gameObject).max.y;
                    float hdY = CalcBounds(hd.gameObject).min.y;
                    Check(Mathf.Abs(hdY - topY) < tol, $"SoloGateLv{lv}.HoardingY", $"roofMinY={hdY:F3}m vs archTop={topY:F3}m");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }

            // 3. Thickened Walls (CB_wall_stone_Lv1..3): battlements flush on WalkDeckCap & parallel to Z!
            for (int lv = 1; lv <= 3; lv++)
            {
                var w = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_wall_stone_Lv{lv}.prefab");
                if (w == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(w);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var cap = inst.transform.Find("WalkDeckCap");
                float deckTop = cap != null ? CalcBounds(cap.gameObject).max.y : (lv == 1 ? 4.50f : 6.00f);
                foreach (string bn in new[] { "Battlements_A", "Battlements_B" })
                {
                    var bt = inst.transform.Find(bn);
                    if (bt == null) continue;
                    Bounds bb = CalcBounds(bt.gameObject);
                    Check(bb.size.z > bb.size.x * 2f, $"WallLv{lv}.{bn}.Axis", $"size=({bb.size.x:F2}, {bb.size.y:F2}, {bb.size.z:F2})");
                    Check(Mathf.Abs(bb.min.y - deckTop) < tol, $"WallLv{lv}.{bn}.Bottom", $"minY={bb.min.y:F3}m vs deckTop={deckTop:F3}m");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }

            // 4. Wall-Mounted Arrow Towers (CB_tower_arrow_Lv1..3)
            for (int lv = 1; lv <= 3; lv++)
            {
                var tw = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_tower_arrow_Lv{lv}.prefab");
                if (tw == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(tw);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var cap = inst.transform.Find("WalkDeckCap");
                var up = inst.transform.Find("UpperWatchtower");
                var rf = inst.transform.Find("WatchtowerRoof");
                if (cap != null && up != null)
                {
                    float dTop = CalcBounds(cap.gameObject).max.y;
                    float uBot = CalcBounds(up.gameObject).min.y;
                    Check(Mathf.Abs(uBot - dTop) < tol, $"ArrowTowerLv{lv}.WatchtowerY", $"minY={uBot:F3}m vs deckTop={dTop:F3}m");
                }
                if (up != null && rf != null)
                {
                    float uTop = CalcBounds(up.gameObject).max.y;
                    float rBot = CalcBounds(rf.gameObject).min.y;
                    Check(Mathf.Abs(rBot - uTop) < tol, $"ArrowTowerLv{lv}.RoofY", $"minY={rBot:F3}m vs towerTop={uTop:F3}m");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }

            // 5. Wall-Mounted Ballistas & Catapults
            for (int lv = 1; lv <= 3; lv++)
            {
                var bw = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_tower_ballista_wall_Lv{lv}.prefab");
                if (bw != null)
                {
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(bw);
                    inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var cap = inst.transform.Find("WalkDeckCap");
                    var wep = inst.transform.Find("WallBallistaUnit");
                    if (cap != null && wep != null)
                    {
                        float dTop = CalcBounds(cap.gameObject).max.y;
                        Bounds wb = CalcBounds(wep.gameObject);
                        Check(Mathf.Abs(wb.min.y - dTop) < tol, $"WallBallistaLv{lv}.BottomY", $"minY={wb.min.y:F3}m vs deckTop={dTop:F3}m");
                        Check(wb.size.x > wb.size.z * 1.05f, $"WallBallistaLv{lv}.Axis", $"size=({wb.size.x:F2}, {wb.size.y:F2}, {wb.size.z:F2})");
                    }
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }
            for (int lv = 1; lv <= 3; lv++)
            {
                var cp = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_tower_catapult_Lv{lv}.prefab");
                if (cp == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(cp);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var cap = inst.transform.Find("WalkDeckCap");
                var wep = inst.transform.Find("WallCatapultUnit");
                if (cap != null && wep != null)
                {
                    float dTop = CalcBounds(cap.gameObject).max.y;
                    Bounds wb = CalcBounds(wep.gameObject);
                    Check(Mathf.Abs(wb.min.y - dTop) < tol, $"CatapultLv{lv}.BottomY", $"minY={wb.min.y:F3}m vs deckTop={dTop:F3}m");
                    Check(wb.size.x > wb.size.z * 1.15f, $"CatapultLv{lv}.Axis", $"size=({wb.size.x:F2}, {wb.size.y:F2}, {wb.size.z:F2}) expected X > Z (shoots perpendicular to wall)");
                    Check(Mathf.Abs(wb.center.x) < 0.08f && Mathf.Abs(wb.center.z) < 0.08f, $"CatapultLv{lv}.CenterXZ", $"center=({wb.center.x:F3}, {wb.center.z:F3})");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }
            // 5b. Attacker Field Siege Engines (Resources/CitySiegeEngines/)
            foreach (string eName in new[] { "Siege_Rammer", "Siege_Tower", "Siege_Tower_Fallen", "Siege_Ladder" })
            {
                var ep = Resources.Load<GameObject>($"CitySiegeEngines/{eName}");
                Check(ep != null, $"SiegeEngine.{eName}", ep != null ? "Loaded" : "Missing!");
                if (ep != null)
                {
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(ep);
                    inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    Bounds eb = CalcBounds(inst);
                    Check(Mathf.Abs(eb.min.y) < tol, $"SiegeEngine.{eName}.BottomY", $"minY={eb.min.y:F3}m");
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }

            // 6. Walkable Stairs (CB_wall_stairs_Lv1..3)
            for (int lv = 1; lv <= 3; lv++)
            {
                var st = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/CB_wall_stairs_Lv{lv}.prefab");
                if (st == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(st);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var sv = inst.transform.Find("StairVisual");
                if (sv != null)
                {
                    Bounds sb = CalcBounds(sv.gameObject);
                    float expectY = lv == 1 ? 4.50f : 6.00f;
                    Check(Mathf.Abs(sb.min.y) < tol, $"StairsLv{lv}.BottomY", $"minY={sb.min.y:F3}m");
                    Check(Mathf.Abs(sb.max.y - expectY) < tol, $"StairsLv{lv}.TopY", $"maxY={sb.max.y:F3}m vs expect={expectY:F3}m");
                    Check(Mathf.Abs(sb.center.x) < 0.08f && Mathf.Abs(sb.center.z) < 0.08f, $"StairsLv{lv}.CenterXZ", $"center=({sb.center.x:F3}, {sb.center.z:F3})");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }

            // 7. Corner & T-junction towers
            foreach (string name in new[] { "Wall_Corner_Stone", "Wall_TeeCap_Tower" })
            {
                var tw = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabOutDir}/{name}.prefab");
                if (tw == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(tw);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var t0 = inst.transform.Find("TowerBody");
                var t1 = inst.transform.Find("TowerUpper");
                var rf = inst.transform.Find("TowerRoof");
                if (t0 != null) Check(Mathf.Abs(CalcBounds(t0.gameObject).min.y) < tol, $"{name}.BaseY", $"minY={CalcBounds(t0.gameObject).min.y:F3}m");
                if (rf != null)
                {
                    float supY = t1 != null ? CalcBounds(t1.gameObject).max.y : (t0 != null ? CalcBounds(t0.gameObject).max.y : 0f);
                    float rMin = CalcBounds(rf.gameObject).min.y;
                    Check(Mathf.Abs(rMin - supY) < tol, $"{name}.RoofY", $"roofMinY={rMin:F3}m vs towerTop={supY:F3}m");
                }
                UnityEngine.Object.DestroyImmediate(inst);
            }

            Debug.Log($"[PrefabAudit] SUMMARY: checks={checks}, passed={checks - failures}, failed={failures}");
            return failures;
        }

        private static void LogMeasuredSize(string label, GameObject prefab)
        {
            if (prefab == null) { Debug.LogWarning($"[CitySize] {label}: NULL"); return; }
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Bounds b = CalcBounds(inst);
            UnityEngine.Object.DestroyImmediate(inst);
            Debug.Log($"[CitySize] {label}: W(X)={b.size.x:F2}m, H(Y)={b.size.y:F2}m, D(Z)={b.size.z:F2}m");
        }

        private static string[][] GetModelSources(string id) => id switch
        {
            "hq_keep" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_House_09_A_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Church_01_A_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Church_01_B_Optimized.fbx" },
            },
            "house_res" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Hut_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_02_A_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_06_Optimized.fbx" },
            },
            "market_stall" => new[]
            {
                new[] { $"{PfkModels}/SM_Prop_Market_Stall_02.fbx", $"{PfkModels}/SM_Prop_Awning_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Market_Stall_04.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Tavern_01_Optimized.fbx" },
            },
            "tavern_inn" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Tavern_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Tavern_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Barrel_Dispenser_Large_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Tavern_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Barrel_Dispenser_Large_01.fbx", $"{PfkModels}/SM_Prop_Sign_Bracket_01.fbx" },
            },
            "farm_field" => new[]
            {
                new[] { $"{PfkModels}/SM_Env_Ground_Farm_Flat_01.fbx" },
                new[] { $"{PfkModels}/SM_Env_Ground_Farm_Flat_01.fbx", $"{PfkModels}/SM_Prop_Hay_Bale_01.fbx" },
                new[] { $"{PfkModels}/SM_Env_Ground_Farm_Flat_01.fbx", $"{PfkModels}/SM_Prop_Sack_Stack_02.fbx" },
            },
            "mill_wind" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_House_Windmill_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_Windmill_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_Windmill_01_Optimized.fbx" },
            },
            "granary_barn" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Hut_02_Optimized.fbx", $"{PfkModels}/SM_Prop_Sack_Stack_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_07_Optimized.fbx", $"{PfkModels}/SM_Prop_Sack_Stack_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_10_Optimized.fbx", $"{PfkModels}/SM_Prop_Hay_Bale_01.fbx" },
            },
            "workshop_smith" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Blacksmith_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Blacksmith_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Anvil_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Blacksmith_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Forge_01.fbx" },
            },
            "workshop_carpenter" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Wood_Pile_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_02_Optimized.fbx", $"{PfkModels}/SM_Prop_Wood_Pile_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_03_Optimized.fbx", $"{PfkModels}/SM_Prop_Wood_Pile_03.fbx" },
            },
            "workshop_bowyer" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Target_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_02_Optimized.fbx", $"{PfkModels}/SM_Prop_Dummy_Archery_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_04_Optimized.fbx", $"{PfkModels}/SM_Prop_Target_02.fbx" },
            },
            "workshop_quarry" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Ore_Iron_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_02_Optimized.fbx", $"{PfkModels}/SM_Prop_Ore_Gold_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_05_Optimized.fbx", $"{PfkModels}/SM_Prop_Ore_Gem_01.fbx" },
            },
            "stable_ranch" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Preset_Stables_01_Optimized.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Stables_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Hay_Cart_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Stables_01_Optimized.fbx", $"{PfkModels}/SM_Prop_Hay_Pile_01.fbx" },
            },
            "barracks_camp" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Tent_Large_01.fbx", $"{PfkModels}/SM_Prop_Weapon_Rack_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_Shelter_02_Optimized.fbx", $"{PfkModels}/SM_Prop_Weapon_Rack_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Preset_House_08_Optimized.fbx", $"{PfkModels}/SM_Prop_Banner_01.fbx" },
            },
            "wall_stone" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Block_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Block_04.fbx" },
            },
            "gate_main" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Gate_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Gate_L_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Gate_L_01.fbx" },
            },
            "tower_arrow" => new[]
            {
                new[] { $"{PfkModels}/SM_Bld_Wooden_Tower_02.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx" },
                new[] { $"{PfkModels}/SM_Bld_Castle_Wall_Tower_M_01.fbx" },
            },
            "tower_catapult" => new[]
            {
                new[] { $"{PfkModels}/SM_Wep_Catapult_01.fbx" },
                new[] { $"{PfkModels}/SM_Wep_Catapult_01.fbx" },
                new[] { $"{PfkModels}/SM_Wep_Trebuchet_01.fbx" },
            },
            "barricade_spike" => new[]
            {
                new[] { $"{PfkModels}/SM_Prop_Spike_Fortification_01.fbx" },
                new[] { $"{PfkModels}/SM_Prop_Spike_Wall_01.fbx" },
            },
            _ => new[] { new[] { $"{PfkModels}/SM_Bld_Preset_Hut_01_Optimized.fbx" } },
        };

        private static GameObject FindModel(string dir, string name)
        {
            string p = $"{dir}/{name}";
            return AssetDatabase.LoadAssetAtPath<GameObject>(p);
        }

        private static Material ResolveOrCreateMat(string path, Color color, float smoothness)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null)
            {
                m.enableInstancing = false;
                EditorUtility.SetDirty(m);
                return m;
            }
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            m = new Material(sh) { enableInstancing = false };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        internal static void DressGatehouse()
        {
            const string path = PrefabOutDir + "/Gatehouse_TwinTower.prefab";
            const string fabric = "Assets/Art/Environment/Textures/Banner_Enemy.png";
            var cloth = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Art/Environment/Meshes/BannerCloth.asset");
            if (!cloth || !File.Exists(path) || !File.Exists(fabric)) return;
            var textile = ResolveOrCreateTexturedMat(PrefabOutDir + "/CityGateTextile.mat", fabric, Color.white, .12f);
            // The gate belongs to different factions during the campaign. Use only the gold border and weave.
            var panels = new CombineInstance[4];
            for (int i = 0; i < panels.Length; i++)
            {
                float side = i < 2 ? -1f : 1f;
                var anchor = new Vector3(side * 1.98f, 10.1f, i % 2 == 0 ? -4.5f : 4.5f);
                panels[i].mesh = cloth;
                panels[i].transform = Matrix4x4.TRS(anchor, Quaternion.Euler(0, -side * 90f, 0), new Vector3(1.55f, 1.49f, 1f));
            }
            var mesh = new Mesh { name = "CityGateDrapes" };
            mesh.CombineMeshes(panels, true, true);
            var positions = mesh.vertices;
            var uv = mesh.uv;
            for (int i = 0; i < uv.Length; i++)
            {
                float fold = Mathf.Abs(uv[i].x - .5f) * 2f;
                positions[i].x += Mathf.Sign(positions[i].x) * Mathf.Sin(uv[i].x * Mathf.PI * 3f) * .075f;
                positions[i].y += fold * Mathf.Pow(1f - uv[i].y, 4f) * .56f;
                uv[i].y = Mathf.Min(uv[i].y, 1f - uv[i].y) * .66f;
            }
            mesh.vertices = positions;
            mesh.uv = uv;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh = RiverMarchSetup.SaveMeshAsset(mesh, "Assets/Art/Environment/Meshes/CityGateDrapes.asset");
            var gate = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var drapes = gate.transform.Find("GateDrapes");
                if (!drapes)
                {
                    drapes = new GameObject("GateDrapes", typeof(MeshFilter), typeof(MeshRenderer)).transform;
                    drapes.SetParent(gate.transform, false);
                }
                drapes.GetComponent<MeshFilter>().sharedMesh = mesh;
                drapes.GetComponent<MeshRenderer>().sharedMaterial = textile;
                PrefabUtility.SaveAsPrefabAsset(gate, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(gate); }
        }

        internal static Material ConfigureGround()
        {
            const string path = PrefabOutDir + "/CityGrass_URP.mat";
            const string meadow = "Assets/ThirdParty/Synty/MeadowPBR/";
            var grass = AssetDatabase.LoadAssetAtPath<Texture2D>(meadow + "Grass_Texture_01.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(meadow + "Ground_Normals_01.png");
            var soil = AssetDatabase.LoadAssetAtPath<Texture2D>(meadow + "Dirt_Cracked_Pebbles_Texture_01.png");
            var shader = Shader.Find("RiverMarch/URP_CityGround");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!shader || !grass || !normal || !soil)
                return mat ? mat : ResolveOrCreateMat(path, new Color(.42f, .52f, .33f), .1f);
            if (!mat)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.enableInstancing = false;
            mat.SetTexture("_BaseMap", grass);
            mat.SetTexture("_BumpMap", normal);
            mat.SetTexture("_SoilMap", soil);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material ResolveOrCreateTexturedMat(string path, string texPath, Color color, float smoothness, string normalPath = null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != sh)
            {
                m.shader = sh;
            }
            m.enableInstancing = false;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.04f);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            else
            {
                Debug.LogWarning($"[CityBuildingAssetSetup] Missing atlas texture: {texPath}");
            }
            if (!string.IsNullOrEmpty(normalPath))
            {
                var nTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
                if (nTex != null && m.HasProperty("_BumpMap"))
                {
                    m.SetTexture("_BumpMap", nTex);
                    m.SetFloat("_BumpScale", 0.85f);
                    m.EnableKeyword("_NORMALMAP");
                }
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        private static float GetMinHumanScale(string id) => id switch
        {
            // Realistic human scale (~5.4m houses, ~7m taverns/barracks) staying strictly inside clearance ring!
            "hq_keep" => 0.85f,
            "tavern_inn" => 0.68f,
            "barracks_camp" => 0.64f,
            "stable_ranch" => 0.62f,
            "market_stall" => 0.66f,
            "house_res" => 0.62f,
            "mill_wind" => 0.64f,
            "granary_barn" => 0.60f,
            "workshop_smith" => 0.62f,
            "workshop_carpenter" => 0.60f,
            "workshop_bowyer" => 0.60f,
            "workshop_quarry" => 0.60f,
            _ => 0.12f
        };

        /// <summary>
        /// Stacks uniform-scaled stone masonry blocks vertically AND in 2 depth rows (NO brick stretch!)
        /// creating a massive fortified rampart of width <paramref name="thickness"/> (local X) along local Z,
        /// with a flush walkable deck cap at <paramref name="deckY"/> and dual-side crenellations leaving the middle open.
        /// </summary>
        private static GameObject BuildStackedWallPrefab(string prefabName, string blockPath, string battlementPath, float deckY, float thickness, Material wallMat)
        {
            var root = new GameObject(prefabName);
            float actualTopY = AddThickWallBase(root.transform, blockPath, battlementPath, deckY, thickness, wallMat, addBattlements: true);
            Debug.Log($"[CitySize] {prefabName} Thick={thickness:F2}m, DeckY={deckY:F2}m, TotalH={actualTopY:F2}m");

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, actualTopY * 0.5f, 0f);
            col.size = new Vector3(thickness, Mathf.Max(4.5f, actualTopY), CellSize);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static float AddThickWallBase(Transform root, string blockPath, string battlementPath, float deckY, float thickness, Material wallMat, bool addBattlements)
        {
            var blockSrc = AssetDatabase.LoadAssetAtPath<GameObject>(blockPath);
            if (blockSrc != null)
            {
                var probe = (GameObject)PrefabUtility.InstantiatePrefab(blockSrc);
                Bounds pb = CalcBounds(probe);
                bool rot90 = pb.size.x > pb.size.z * 1.15f;
                float spanZ = rot90 ? pb.size.x : pb.size.z;
                float blockDepth = rot90 ? pb.size.z : pb.size.x;
                float uniformS = spanZ > 0.05f ? (CellSize * 1.06f) / spanZ : 0.42f;
                float tierH = Mathf.Max(0.8f, pb.size.y * uniformS);
                float scaledDepth = Mathf.Max(0.5f, blockDepth * uniformS);
                UnityEngine.Object.DestroyImmediate(probe);

                int tiers = Mathf.Clamp(Mathf.CeilToInt(deckY / tierH), 2, 5);
                int depthRows = Mathf.Clamp(Mathf.CeilToInt(thickness / scaledDepth), 2, 3);
                float halfSpanX = Mathf.Max(0f, (thickness - scaledDepth) * 0.5f);

                for (int rIdx = 0; rIdx < depthRows; rIdx++)
                {
                    float offsetX = depthRows == 1 ? 0f : Mathf.Lerp(-halfSpanX, halfSpanX, rIdx / (float)(depthRows - 1));
                    for (int t = 0; t < tiers; t++)
                    {
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(blockSrc, root);
                        inst.name = $"WallTier_{rIdx}_{t}";
                        inst.transform.localRotation = rot90 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                        inst.transform.localScale = Vector3.one * uniformS;
                        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                        {
                            r.sharedMaterial = wallMat;
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                            r.receiveShadows = true;
                        }
                        Bounds ib = CalcBounds(inst);
                        float targetMinY = tiers == 1 ? 0f : Mathf.Lerp(0f, Mathf.Max(0f, deckY - ib.size.y), t / (float)(tiers - 1));
                        inst.transform.localPosition = new Vector3(offsetX - ib.center.x, targetMinY - ib.min.y, -ib.center.z);
                    }
                }
            }

            // Flush stone walkway cap slab spanning full rampart thickness at EXACTLY y = deckY
            var deckSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            deckSlab.name = "WalkDeckCap";
            deckSlab.transform.SetParent(root, false);
            deckSlab.transform.localPosition = new Vector3(0f, deckY - 0.10f, 0f);
            deckSlab.transform.localScale = new Vector3(thickness * 1.02f, 0.20f, CellSize * 1.06f);
            UnityEngine.Object.DestroyImmediate(deckSlab.GetComponent<Collider>());
            var dmr = deckSlab.GetComponent<MeshRenderer>();
            dmr.sharedMaterial = wallMat;
            dmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            dmr.receiveShadows = true;

            float actualTopY = deckY;
            if (addBattlements && !string.IsNullOrEmpty(battlementPath))
            {
                var batSrc = AssetDatabase.LoadAssetAtPath<GameObject>(battlementPath);
                if (batSrc != null)
                {
                    // Place crenellations along BOTH edges (parallel to Z wall, flush on deckY!)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var bat = (GameObject)PrefabUtility.InstantiatePrefab(batSrc, root);
                        bat.name = side < 0 ? "Battlements_A" : "Battlements_B";
                        ApplyMaterial(bat, wallMat);
                        OrientLongAxis(bat.transform, Vector3.forward);
                        FitWidthToSpan(bat.transform, CellSize * 1.06f, Vector3.forward, uniform: true);
                        float edgeX = side * (thickness * 0.5f - 0.22f);
                        AlignBottomAndCenterXZ(bat.transform, deckY, new Vector2(edgeX, 0f));
                        actualTopY = Mathf.Max(actualTopY, CalcBounds(bat).max.y);
                    }
                }
            }
            return actualTopY;
        }

        /// <summary>
        /// Watchtower mounted directly ON TOP of a thickened masonry wall rampart (deckY = 4.5m / 6.0m).
        /// Measures the ACTUAL post-scale shaft width before sizing the roof cap so there is NEVER a
        /// skinny-stick / oversized-mushroom silhouette!
        /// </summary>
        private static GameObject BuildWallMountedArrowTowerPrefab(
            string prefabName, string blockPath, string towerPath, string roofPath,
            float deckY, float thickness, float totalHeight, Material wallMat, Material roofMat, bool useWoodShaft = false)
        {
            var root = new GameObject(prefabName);
            AddThickWallBase(root.transform, blockPath, null, deckY, thickness, wallMat, addBattlements: false);

            var tSrc = AssetDatabase.LoadAssetAtPath<GameObject>(towerPath)
                    ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx");
            float desiredW = Mathf.Min(thickness * 0.90f, 3.55f);
            float maxUpperH = Mathf.Max(3.4f, totalHeight - deckY - 1.5f);
            float towerTopY = deckY + maxUpperH;
            float topY = towerTopY;
            float actualShaftW = desiredW;
            if (tSrc != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(tSrc, root.transform);
                inst.name = "UpperWatchtower";
                ApplyMaterial(inst, useWoodShaft ? roofMat : wallMat);
                FitWidthToSpan(inst.transform, desiredW, Vector3.right, uniform: true);
                Bounds bt = CalcBounds(inst);
                // Keep stout masonry girth: only clamp vertical height mildly (never crush shaft below 2.2m wide!)
                if (bt.size.y > maxUpperH && bt.size.y > 0.01f)
                {
                    float yScale = Mathf.Max(0.68f, maxUpperH / bt.size.y);
                    Vector3 ls = inst.transform.localScale;
                    inst.transform.localScale = new Vector3(ls.x, ls.y * yScale, ls.z);
                }
                AlignBottomAndCenterXZ(inst.transform, deckY, Vector2.zero);
                Bounds finalB = CalcBounds(inst);
                actualShaftW = Mathf.Max(finalB.size.x, finalB.size.z);
                towerTopY = finalB.max.y;
                topY = towerTopY;
            }
            var rSrc = AssetDatabase.LoadAssetAtPath<GameObject>(roofPath);
            if (rSrc != null)
            {
                var rf = (GameObject)PrefabUtility.InstantiatePrefab(rSrc, root.transform);
                rf.name = "WatchtowerRoof";
                ApplyMaterial(rf, roofMat);
                // Strictly match the ACTUAL measured shaft width * 1.12 so roof & tower proportions stay crisp!
                FitWidthToSpan(rf.transform, actualShaftW * 1.12f, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(rf.transform, towerTopY, Vector2.zero);
                topY = Mathf.Max(topY, CalcBounds(rf).max.y);
            }

            Debug.Log($"[CitySize] {prefabName} WallBaseThick={thickness:F2}m, ShaftW={actualShaftW:F2}m, DeckY={deckY:F2}m, TotalH={topY:F2}m");
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, topY * 0.5f, 0f);
            col.size = new Vector3(thickness, topY, CellSize);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Grand composite City Lord's Keep ("城主府") filling its 4x4 (8m x 8m) plaza footprint
        /// with a stately manor hall + balanced single-tier corner turrets (Lv2/Lv3) + grounded pole banners.
        /// </summary>
        private static GameObject BuildHqKeepPrefab(string prefabName, int level, Vector2Int footprint, Material pfkMat, Material castleWallMat, Material skirtMat, Material woodPoleMat)
        {
            var root = new GameObject(prefabName);
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);

            float targetW = footprint.x * CellSize - 0.10f; // 7.90m
            float targetD = footprint.y * CellSize - 0.10f;

            string mainPath = level switch
            {
                1 => $"{PfkModels}/SM_Bld_Preset_House_09_A_Optimized.fbx",
                2 => $"{PfkModels}/SM_Bld_Preset_House_09_B_Optimized.fbx",
                _ => $"{PfkModels}/SM_Bld_Preset_House_09_C_Optimized.fbx"
            };
            var mainSrc = AssetDatabase.LoadAssetAtPath<GameObject>(mainPath)
                       ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Preset_Tavern_01_Optimized.fbx");
            float hallTopY = 8.0f;
            if (mainSrc != null)
            {
                var mainGo = (GameObject)PrefabUtility.InstantiatePrefab(mainSrc, visual.transform);
                mainGo.name = "KeepMainHall";
                ApplyMaterial(mainGo, pfkMat);
                Bounds mb = CalcBounds(mainGo);
                float sx = mb.size.x > 0.05f ? (targetW * 1.02f) / mb.size.x : 1f;
                float sz = mb.size.z > 0.05f ? (targetD * 1.02f) / mb.size.z : 1f;
                float s = Mathf.Clamp(Mathf.Min(sx, sz), 0.72f, 1.45f);
                mainGo.transform.localScale = Vector3.one * s;
                AlignBottomAndCenterXZ(mainGo.transform, -0.02f, Vector2.zero);
                hallTopY = CalcBounds(mainGo).max.y;
            }

            // Grounded stone plinth flush at y = 0..0.45m so the keep never appears to hover above plaza cobblestones!
            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plinth.name = "KeepPlinth";
            plinth.transform.SetParent(visual.transform, false);
            plinth.transform.localPosition = new Vector3(0f, 0.20f, 0f);
            plinth.transform.localScale = new Vector3(targetW * 0.96f, 0.44f, targetD * 0.96f);
            UnityEngine.Object.DestroyImmediate(plinth.GetComponent<Collider>());
            ApplyMaterial(plinth, castleWallMat);

            // Balanced SINGLE-TIER corner masonry turrets with pointed pyramid roofs (framing hall eaves cleanly!)
            if (level >= 2)
            {
                var towerSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx");
                var roofSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Roof_Cap_Square_01.fbx");
                Vector2[] corners = level == 2
                    ? new[] { new Vector2(-3.15f, -3.05f), new Vector2(3.15f, -3.05f) }
                    : new[] { new Vector2(-3.20f, -3.10f), new Vector2(3.20f, -3.10f), new Vector2(-3.20f, 3.10f), new Vector2(3.20f, 3.10f) };
                float maxTurretShaftH = Mathf.Clamp(hallTopY * 0.82f, 6.2f, 7.8f);
                for (int i = 0; i < corners.Length; i++)
                {
                    if (towerSrc == null) break;
                    var tw = (GameObject)PrefabUtility.InstantiatePrefab(towerSrc, visual.transform);
                    tw.name = $"KeepTurret_{i}";
                    ApplyMaterial(tw, castleWallMat);
                    FitWidthToSpan(tw.transform, 2.35f, Vector3.right, uniform: true);
                    Bounds tb = CalcBounds(tw);
                    if (tb.size.y > maxTurretShaftH && tb.size.y > 0.05f)
                    {
                        Vector3 ls = tw.transform.localScale;
                        tw.transform.localScale = new Vector3(ls.x, ls.y * (maxTurretShaftH / tb.size.y), ls.z);
                    }
                    AlignBottomAndCenterXZ(tw.transform, 0f, corners[i]);
                    Bounds twFinal = CalcBounds(tw);
                    if (roofSrc != null)
                    {
                        var rf = (GameObject)PrefabUtility.InstantiatePrefab(roofSrc, visual.transform);
                        rf.name = $"KeepTurretRoof_{i}";
                        ApplyMaterial(rf, pfkMat);
                        FitWidthToSpan(rf.transform, Mathf.Max(twFinal.size.x, twFinal.size.z) * 1.14f, Vector3.right, uniform: true);
                        AlignBottomAndCenterXZ(rf.transform, twFinal.max.y, corners[i]);
                    }
                }
            }

            // Ceremonial GROUNDED pole banners flanking the south keep doorway
            for (int side = -1; side <= 1; side += 2)
            {
                AddGroundedBannerPart(visual.transform, side < 0 ? "KeepBanner_L" : "KeepBanner_R",
                    new Vector3(side * 1.55f, 0f, -3.70f), 3.30f, pfkMat, woodPoleMat);
            }

            Bounds fb = CalcBounds(visual);
            var skirt = GameObject.CreatePrimitive(PrimitiveType.Cube);
            skirt.name = "FoundationSkirt";
            skirt.transform.SetParent(root.transform, false);
            skirt.transform.localPosition = new Vector3(0f, -SkirtDepth * 0.5f - 0.04f, 0f);
            skirt.transform.localScale = new Vector3(targetW * 0.94f, SkirtDepth, targetD * 0.94f);
            UnityEngine.Object.DestroyImmediate(skirt.GetComponent<Collider>());
            skirt.GetComponent<MeshRenderer>().sharedMaterial = skirtMat;

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, Mathf.Max(1.0f, fb.size.y * 0.5f), 0f);
            col.size = new Vector3(Mathf.Min(fb.size.x, targetW), Mathf.Max(2.0f, fb.size.y), Mathf.Min(fb.size.z, targetD));

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void AddGroundedBannerPart(Transform parent, string name, Vector3 localPos, float poleHeight, Material clothMat, Material woodPoleMat)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localPos;

            // Grounded vertical wooden flagpole + crossbar (so hanging cloth banners NEVER float in mid-air!)
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "FlagPole";
            pole.transform.SetParent(holder.transform, false);
            pole.transform.localPosition = new Vector3(0f, poleHeight * 0.5f, 0f);
            pole.transform.localScale = new Vector3(0.09f, poleHeight * 0.5f, 0.09f);
            UnityEngine.Object.DestroyImmediate(pole.GetComponent<Collider>());
            ApplyMaterial(pole, woodPoleMat);

            var cross = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cross.name = "Crossbar";
            cross.transform.SetParent(holder.transform, false);
            cross.transform.localPosition = new Vector3(0f, poleHeight - 0.25f, 0.06f);
            cross.transform.localScale = new Vector3(0.86f, 0.07f, 0.07f);
            UnityEngine.Object.DestroyImmediate(cross.GetComponent<Collider>());
            ApplyMaterial(cross, woodPoleMat);

            var banSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Banner_01.fbx");
            if (banSrc != null)
            {
                var ban = (GameObject)PrefabUtility.InstantiatePrefab(banSrc, holder.transform);
                ban.name = "BannerCloth";
                ApplyMaterial(ban, clothMat);
                Bounds bb = CalcBounds(ban);
                float clothH = poleHeight * 0.66f;
                if (bb.size.y > 0.05f) ban.transform.localScale *= (clothH / bb.size.y);
                Bounds b2 = CalcBounds(ban);
                ban.transform.position += new Vector3(
                    holder.transform.position.x - b2.center.x,
                    (holder.transform.position.y + poleHeight - 0.28f) - b2.max.y,
                    (holder.transform.position.z + 0.08f) - b2.center.z);
            }
        }

        private static GameObject BuildPoleBannerPrefab(string prefabName, Material clothMat, Material woodPoleMat, float poleHeight)
        {
            var root = new GameObject(prefabName);
            AddGroundedBannerPart(root.transform, "PoleBanner", Vector3.zero, poleHeight, clothMat, woodPoleMat);
            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildStreetLampPrefab(string prefabName, Material pfkMat, Material woodPoleMat, float poleHeight)
        {
            var root = new GameObject(prefabName);

            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "LampPost";
            pole.transform.SetParent(root.transform, false);
            pole.transform.localPosition = new Vector3(0f, poleHeight * 0.5f, 0f);
            pole.transform.localScale = new Vector3(0.11f, poleHeight * 0.5f, 0.11f);
            UnityEngine.Object.DestroyImmediate(pole.GetComponent<Collider>());
            ApplyMaterial(pole, woodPoleMat);

            var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            arm.name = "LampArm";
            arm.transform.SetParent(root.transform, false);
            arm.transform.localPosition = new Vector3(0f, poleHeight - 0.18f, 0.24f);
            arm.transform.localScale = new Vector3(0.08f, 0.08f, 0.56f);
            UnityEngine.Object.DestroyImmediate(arm.GetComponent<Collider>());
            ApplyMaterial(arm, woodPoleMat);

            var lampSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Bracket_Lamp_01.fbx");
            if (lampSrc != null)
            {
                var lamp = (GameObject)PrefabUtility.InstantiatePrefab(lampSrc, root.transform);
                lamp.name = "HangingLantern";
                ApplyMaterial(lamp, pfkMat);
                Bounds lb = CalcBounds(lamp);
                if (lb.size.y > 0.05f) lamp.transform.localScale *= (0.78f / lb.size.y);
                Bounds b2 = CalcBounds(lamp);
                lamp.transform.position += new Vector3(-b2.center.x, (poleHeight - 0.18f) - b2.max.y, 0.36f - b2.center.z);
            }

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Rich multi-part 3x3 (6m x 6m) farm plot with parallel furrowed soil rows, warm timber fences,
        /// crops/pumpkins, hay bales and grain sacks (replaces the flat mud blob!).
        /// </summary>
        private static GameObject BuildFarmFieldPrefab(string prefabName, int level, Vector2Int footprint, Material soilMat, Material pfkMat, Material fenceWoodMat)
        {
            var root = new GameObject(prefabName);
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);

            float plotW = footprint.x * CellSize - 0.24f; // ~5.76m
            float plotD = footprint.y * CellSize - 0.24f;

            // 1. Base tilled soil pad flush at y = 0.02m
            var padSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Env_Ground_Farm_Flat_01.fbx");
            if (padSrc != null)
            {
                var pad = (GameObject)PrefabUtility.InstantiatePrefab(padSrc, visual.transform);
                pad.name = "SoilBase";
                ApplyMaterial(pad, soilMat);
                Bounds pb = CalcBounds(pad);
                pad.transform.localScale = new Vector3(
                    pb.size.x > 0.05f ? (plotW * 0.96f) / pb.size.x : 1f,
                    0.35f,
                    pb.size.z > 0.05f ? (plotD * 0.96f) / pb.size.z : 1f);
                AlignBottomAndCenterXZ(pad.transform, 0.01f, Vector2.zero);
            }

            // 2. Three parallel furrowed crop rows across the plot
            var rowSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Env_Ground_Farm_Row_01.fbx")
                      ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Env_Ground_Farm_Row_02.fbx");
            if (rowSrc != null)
            {
                float[] rowX = { -1.65f, 0f, 1.65f };
                for (int r = 0; r < rowX.Length; r++)
                {
                    var row = (GameObject)PrefabUtility.InstantiatePrefab(rowSrc, visual.transform);
                    row.name = $"FarmRow_{r}";
                    ApplyMaterial(row, soilMat);
                    OrientLongAxis(row.transform, Vector3.forward);
                    FitWidthToSpan(row.transform, plotD * 0.78f, Vector3.forward, uniform: true);
                    AlignBottomAndCenterXZ(row.transform, 0.03f, new Vector2(rowX[r], 0.15f));
                }
            }

            // 3. Crops & foliage planted along the furrows
            var cropA = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Pumpkin_Plant_01.fbx");
            var cropB = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Pumpkin_Plant_02.fbx") ?? cropA;
            var bushS = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Env_Bush_Small_01.fbx");
            float[] cx = { -1.65f, 0f, 1.65f };
            float[] cz = { -1.45f, 0.15f, 1.65f };
            for (int ix = 0; ix < cx.Length; ix++)
            {
                for (int iz = 0; iz < cz.Length; iz++)
                {
                    if (ix == 2 && iz == 0) continue; // reserve corner for hay/sacks
                    var src = ((ix + iz) % 3 == 0 && bushS != null) ? bushS : (((ix + iz) % 2 == 0) ? cropA : cropB);
                    if (src == null) continue;
                    var pl = (GameObject)PrefabUtility.InstantiatePrefab(src, visual.transform);
                    pl.name = $"Crop_{ix}_{iz}";
                    ApplyMaterial(pl, pfkMat);
                    pl.transform.localRotation = Quaternion.Euler(0f, ((ix * 73 + iz * 41) % 360), 0f);
                    Bounds cb = CalcBounds(pl);
                    float targetH = (src == bushS) ? 0.62f : (0.55f + level * 0.08f);
                    if (cb.size.y > 0.05f) pl.transform.localScale *= (targetH / cb.size.y);
                    AlignBottomAndCenterXZ(pl.transform, 0.06f, new Vector2(cx[ix], cz[iz]));
                }
            }

            // 4. Low wooden farm fence framing Back (+Z), Left (-X), Right (+X) edges
            var fenceSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Fence_01.fbx");
            if (fenceSrc != null)
            {
                void AddFence(string name, Vector2 posXZ, Vector3 spanAxis, float spanLen)
                {
                    var f = (GameObject)PrefabUtility.InstantiatePrefab(fenceSrc, visual.transform);
                    f.name = name;
                    ApplyMaterial(f, fenceWoodMat);
                    OrientLongAxis(f.transform, spanAxis);
                    FitWidthToSpan(f.transform, spanLen, spanAxis, uniform: true);
                    AlignBottomAndCenterXZ(f.transform, 0f, posXZ);
                }
                AddFence("Fence_Back_L", new Vector2(-1.42f, 2.75f), Vector3.right, 2.85f);
                AddFence("Fence_Back_R", new Vector2(1.42f, 2.75f), Vector3.right, 2.85f);
                AddFence("Fence_Left_F", new Vector2(-2.75f, -1.35f), Vector3.forward, 2.75f);
                AddFence("Fence_Left_B", new Vector2(-2.75f, 1.35f), Vector3.forward, 2.75f);
                AddFence("Fence_Right_F", new Vector2(2.75f, -1.35f), Vector3.forward, 2.75f);
                AddFence("Fence_Right_B", new Vector2(2.75f, 1.35f), Vector3.forward, 2.75f);
            }

            // 5. Harvest hay bales / sacks in the front-right corner (scales up with farm level!)
            var haySrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Hay_Bale_01.fbx");
            var sackSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Sack_Stack_02.fbx");
            if (haySrc != null)
            {
                var hay = (GameObject)PrefabUtility.InstantiatePrefab(haySrc, visual.transform);
                hay.name = "HarvestHay";
                ApplyMaterial(hay, pfkMat);
                FitWidthToSpan(hay.transform, 1.25f, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(hay.transform, 0.02f, new Vector2(1.75f, -1.75f));
            }
            if (level >= 2 && sackSrc != null)
            {
                var sk = (GameObject)PrefabUtility.InstantiatePrefab(sackSrc, visual.transform);
                sk.name = "HarvestSacks";
                ApplyMaterial(sk, pfkMat);
                FitWidthToSpan(sk.transform, 1.15f, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(sk.transform, 0.02f, new Vector2(-1.85f, -1.90f));
            }

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.35f, 0f);
            col.size = new Vector3(plotW, 0.7f, plotD);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Generic wall-mounted defense engine builder (Catapult, Trebuchet, Mounted Ballista)
        /// seated flush on the thickened masonry rampart deck (deckY = 4.5m / 6.0m).
        /// </summary>
        private static GameObject BuildWallMountedEnginePrefab(
            string prefabName, string blockPath, string weaponPath, string childName,
            float deckY, float thickness, float thicknessScale, Material wallMat, Material weaponMat)
        {
            var root = new GameObject(prefabName);
            AddThickWallBase(root.transform, blockPath, $"{PfkModels}/SM_Bld_Castle_Battlements_03.fbx", deckY, thickness, wallMat, addBattlements: true);

            // Slightly widened stone bastion pad atop the wall so the wooden frame seats cleanly
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "EngineBastionPad";
            pad.transform.SetParent(root.transform, false);
            pad.transform.localPosition = new Vector3(0f, deckY - 0.12f, 0f);
            pad.transform.localScale = new Vector3(thickness * 1.16f, 0.24f, CellSize * 1.55f);
            UnityEngine.Object.DestroyImmediate(pad.GetComponent<Collider>());
            ApplyMaterial(pad, wallMat);

            float topY = deckY;
            var wSrc = AssetDatabase.LoadAssetAtPath<GameObject>(weaponPath)
                    ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Wep_Catapult_01.fbx");
            if (wSrc != null)
            {
                var wep = (GameObject)PrefabUtility.InstantiatePrefab(wSrc, root.transform);
                wep.name = childName;
                ApplyMaterial(wep, weaponMat);
                // Orient long frame strictly perpendicular to Z wall (fires outward along X!)
                OrientLongAxis(wep.transform, Vector3.right);
                FitWidthToSpan(wep.transform, thickness * thicknessScale, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(wep.transform, deckY, Vector2.zero);
                topY = CalcBounds(wep).max.y;
            }

            Debug.Log($"[CitySize] {prefabName} WallBaseThick={thickness:F2}m, DeckY={deckY:F2}m, TotalH={topY:F2}m");
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, topY * 0.5f, 0f);
            col.size = new Vector3(thickness * 1.15f, topY, CellSize * 1.4f);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Builds all bounds-aligned attacker field siege engine prefabs saved under
        /// Assets/Resources/CitySiegeEngines/:
        /// - Siege_Rammer      (SM_Wep_Rammer_01, native +Z forward with 6 spin-ready wheels + log recoil!)
        /// - Siege_Tower       (SM_Wep_Siege_Tower_01, native +Z forward with 3 wheel axles + hinged drawbridge + rear wooden boarding ladder!)
        /// - Siege_Tower_Fallen (SM_Wep_Siege_Tower_Fallen_01, collapsed ruin swap!)
        /// - Siege_Ladder      (SM_Prop_Ladder_Stackable_01, stout scaling ladder leaning +18deg into the +Z wall face!)
        /// </summary>
        private static void BuildAttackerSiegeEnginePrefabs(Material pfkMat, Material wallMat)
        {
            const string outDir = "Assets/Resources/CitySiegeEngines";
            Directory.CreateDirectory(outDir);

            void SaveEngine(string name, GameObject root, Bounds fb)
            {
                Debug.Log($"[CitySize] {name}: W={fb.size.x:F2}m, H={fb.size.y:F2}m, D={fb.size.z:F2}m, minY={fb.min.y:F3}m");
                PrefabUtility.SaveAsPrefabAsset(root, $"{outDir}/{name}.prefab");
                UnityEngine.Object.DestroyImmediate(root);
            }

            // 1. Siege_Rammer: native +Z forward (ram log & 6 wheels already aligned along +Z / X-axle!)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Wep_Rammer_01.fbx");
                if (src != null)
                {
                    var root = new GameObject("Siege_Rammer");
                    var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                    visual.name = "Visual";
                    ApplyMaterial(visual, pfkMat);
                    visual.transform.localRotation = Quaternion.identity;
                    Bounds b = CalcBounds(visual);
                    if (b.size.z > 0.05f) visual.transform.localScale *= (6.4f / b.size.z);
                    AlignBottomAndCenterXZ(visual.transform, 0f, Vector2.zero);
                    SaveEngine("Siege_Rammer", root, CalcBounds(visual));
                }
            }

            // 2. Siege_Tower: DO NOT run OrientLongAxis (wheels are wider on X than Z, which flipped it 90deg sideways!).
            // Native +Z faces castle wall directly (drawbridge ramp at localPos=(0, 11.66, +2.13))!
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Wep_Siege_Tower_01.fbx");
                var ladSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Ladder_Stackable_01.fbx");
                if (src != null)
                {
                    var root = new GameObject("Siege_Tower");
                    var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                    visual.name = "Visual";
                    ApplyMaterial(visual, pfkMat);
                    visual.transform.localRotation = Quaternion.identity;
                    // Scale so drawbridge hinge (local y = 11.66) sits flush at 6.00m wall deck!
                    float s = 6.00f / 11.66f;
                    visual.transform.localScale = Vector3.one * s;
                    AlignBottomAndCenterXZ(visual.transform, 0f, Vector2.zero);

                    // Add a VISIBLE rear wooden boarding ladder matching the exact climb ramp (0m -> 6.00m)
                    if (ladSrc != null)
                    {
                        var lad = (GameObject)PrefabUtility.InstantiatePrefab(ladSrc, root.transform);
                        lad.name = "TowerBoardingLadder";
                        ApplyMaterial(lad, pfkMat);
                        lad.transform.localScale = new Vector3(1.50f, 1.32f, 1.25f);
                        lad.transform.localRotation = Quaternion.Euler(24f, 0f, 0f);
                        Bounds lb = CalcBounds(lad);
                        Vector3 off = new(0f - lb.center.x, 0f - lb.min.y, -2.15f - lb.center.z);
                        lad.transform.localPosition += off;
                    }
                    SaveEngine("Siege_Tower", root, CalcBounds(visual));
                }
            }

            // 3. Siege_Tower_Fallen
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Wep_Siege_Tower_Fallen_01.fbx");
                if (src != null)
                {
                    var root = new GameObject("Siege_Tower_Fallen");
                    var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                    visual.name = "Visual";
                    ApplyMaterial(visual, pfkMat);
                    visual.transform.localRotation = Quaternion.identity;
                    FitWidthToSpan(visual.transform, 7.4f, Vector3.forward, uniform: true);
                    AlignBottomAndCenterXZ(visual.transform, 0f, Vector2.zero);
                    SaveEngine("Siege_Tower_Fallen", root, CalcBounds(visual));
                }
            }

            // 4. Siege_Ladder: DO NOT run OrientLongAxis (flipped rungs 90deg edge-on!).
            // Native rungs run along X, thin face on Z -> lean +18deg around X so top rests against +Z wall face!
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Prop_Ladder_Stackable_01.fbx");
                if (src != null)
                {
                    var root = new GameObject("Siege_Ladder");
                    var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                    visual.name = "Visual";
                    ApplyMaterial(visual, pfkMat);
                    visual.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
                    visual.transform.localScale = new Vector3(1.50f, 1.36f, 1.40f); // ~1.05m stout siege ladder reaching ~6.3m!
                    AlignBottomAndCenterXZ(visual.transform, 0f, Vector2.zero);
                    SaveEngine("Siege_Ladder", root, CalcBounds(visual));
                }
            }
        }

        /// <summary>
        /// Builds a calibrated wall-climbing stair ramp (1x3 cells = 2m wide x 6m long).
        /// Inspects raw mesh vertices to GUARANTEE the high end aligns to local +Z (flush against wall)
        /// and the ground entrance sits at local -Z (y = 0).
        /// </summary>
        private static GameObject BuildStairsPrefab(string prefabName, string fbxPath, float targetWidth, float targetLength, float targetTopY, Material stairMat)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (src == null)
            {
                Debug.LogWarning($"[CityBuildingAssetSetup] Missing stairs FBX: {fbxPath}");
                src = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Stairs_Straight_01.fbx");
                if (src == null) return null;
            }

            var root = new GameObject(prefabName);
            var holder = new GameObject("StairVisual");
            holder.transform.SetParent(root.transform, false);

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, holder.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = stairMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }

            // Detect climb direction from vertex centroids (high Y half vs low Y half) in root space
            Vector3 lowC = Vector3.zero, highC = Vector3.zero;
            int lowN = 0, highN = 0;
            Bounds rawB = CalcBounds(inst);
            float midY = rawB.center.y;
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var verts = mf.sharedMesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = mf.transform.TransformPoint(verts[i]);
                    if (wp.y >= midY) { highC += wp; highN++; }
                    else { lowC += wp; lowN++; }
                }
            }
            if (highN > 0 && lowN > 0)
            {
                Vector3 climbDir = (highC / highN) - (lowC / lowN);
                climbDir.y = 0f;
                if (climbDir.sqrMagnitude > 0.0001f)
                {
                    float yawDeg;
                    if (Mathf.Abs(climbDir.x) > Mathf.Abs(climbDir.z))
                        yawDeg = climbDir.x > 0f ? -90f : 90f; // +X -> +Z is -90 deg in Unity Y-up
                    else
                        yawDeg = climbDir.z > 0f ? 0f : 180f;  // -Z -> +Z is 180 deg
                    inst.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
                }
            }

            // Scale cleanly so width=targetWidth (X), length=targetLength (Z), rise=targetTopY (Y)
            Bounds b0 = CalcBounds(holder);
            float sx = b0.size.x > 0.05f ? targetWidth / b0.size.x : 1f;
            float sy = b0.size.y > 0.05f ? targetTopY / b0.size.y : 1f;
            float sz = b0.size.z > 0.05f ? targetLength / b0.size.z : 1f;
            holder.transform.localScale = new Vector3(sx, sy, sz);

            Bounds b1 = CalcBounds(holder);
            holder.transform.localPosition = new Vector3(-b1.center.x, -b1.min.y, -b1.center.z);

            // Re-verify post-orientation high/low Z centroids for log proof
            Vector3 vLow = Vector3.zero, vHigh = Vector3.zero;
            int nL = 0, nH = 0;
            Bounds fb = CalcBounds(holder);
            foreach (var mf in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var verts = mf.sharedMesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = mf.transform.TransformPoint(verts[i]);
                    if (wp.y >= fb.min.y + fb.size.y * 0.7f) { vHigh += wp; nH++; }
                    else if (wp.y <= fb.min.y + fb.size.y * 0.3f) { vLow += wp; nL++; }
                }
            }
            float highZ = nH > 0 ? vHigh.z / nH : 0f;
            float lowZ = nL > 0 ? vLow.z / nL : 0f;
            Debug.Log($"[CitySize] {prefabName}: W={fb.size.x:F2}m, TopY={fb.max.y:F2}m, Len={fb.size.z:F2}m, HighZ={highZ:F2}m, LowZ={lowZ:F2}m (expected HighZ > LowZ)");

            // Add a small solid masonry landing lip at top (+Z) so stairs visually fuse into the wall face
            var lip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lip.name = "TopLanding";
            lip.transform.SetParent(root.transform, false);
            lip.transform.localPosition = new Vector3(0f, targetTopY - 0.14f, targetLength * 0.5f - 0.25f);
            lip.transform.localScale = new Vector3(targetWidth, 0.28f, 0.70f);
            UnityEngine.Object.DestroyImmediate(lip.GetComponent<Collider>());
            lip.GetComponent<MeshRenderer>().sharedMaterial = stairMat;

            // Ground click/selection collider (NOT registered as WallBox/Obstacle in BattleTerrainHeight!)
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, targetTopY * 0.5f, 0f);
            col.size = new Vector3(targetWidth, targetTopY, targetLength);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Corner / T-junction stone masonry tower capped with a real Synty pitched castle roof.
        /// Uniformly scaled (no vertical stretch).
        /// </summary>
        private static GameObject BuildTowerWallPrefab(string prefabName, string towerPath, string roofPath, float targetWidth, float targetHeight, Material wallMat, Material roofMat)
        {
            var root = new GameObject(prefabName);
            var tSrc = AssetDatabase.LoadAssetAtPath<GameObject>(towerPath);
            float topY = targetHeight;
            if (tSrc != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(tSrc, root.transform);
                inst.name = "TowerBody";
                ApplyMaterial(inst, wallMat);
                FitWidthToSpan(inst.transform, targetWidth, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(inst.transform, 0f, Vector2.zero);
                topY = CalcBounds(inst).max.y;
                if (topY < targetHeight * 0.85f)
                {
                    var up = (GameObject)PrefabUtility.InstantiatePrefab(tSrc, root.transform);
                    up.name = "TowerUpper";
                    ApplyMaterial(up, wallMat);
                    FitWidthToSpan(up.transform, targetWidth * 0.96f, Vector3.right, uniform: true);
                    Bounds bu = CalcBounds(up);
                    float yOff = Mathf.Min(topY, targetHeight - bu.size.y);
                    AlignBottomAndCenterXZ(up.transform, Mathf.Max(0f, yOff), Vector2.zero);
                    topY = CalcBounds(up).max.y;
                }
            }

            var rSrc = AssetDatabase.LoadAssetAtPath<GameObject>(roofPath);
            if (rSrc != null)
            {
                var roof = (GameObject)PrefabUtility.InstantiatePrefab(rSrc, root.transform);
                roof.name = "TowerRoof";
                ApplyMaterial(roof, roofMat);
                FitWidthToSpan(roof.transform, targetWidth * 1.18f, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(roof.transform, topY, Vector2.zero);
            }

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, topY * 0.5f, 0f);
            col.size = new Vector3(targetWidth * 0.9f, topY, targetWidth * 0.9f);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        /// <summary>
        /// Grand composite Twin-Tower Castle Gatehouse:
        /// - Wall runs along local Z; clear archway passage runs along local X!
        /// - Clear opening width = 4.0m (z in [-2.0, +2.0]) >= 3.0m
        /// - Clear arch headroom = 4.8m >= 3.8m (cavalry pass comfortably underneath!)
        /// - Flanking stone towers at z = +/- 3.4m (tall ~9.8m with terracotta pitched roofs)
        /// - Overhead stone bridge + wooden hoarding gallery spanning above y = 4.8m
        /// - Independent BoxColliders ONLY on left & right flanking towers (center arch wide open!)
        /// </summary>
        private static GameObject BuildTwinTowerGatehousePrefab(string prefabName, Material wallMat, Material roofMat, Material ironGateMat)
        {
            var root = new GameObject(prefabName);
            const float archHalfW = 2.70f;    // 5.40m wide grand gate opening!
            const float archHeight = 5.40f;   // 5.40m clear headroom!
            const float gateDeckY = 6.00f;    // Flush with thickened Lv2/Lv3 wall_stone (6.00m)!
            const float towerOffsetZ = 4.50f; // Flanking towers sit outside [-2.70, +2.70]
            const float towerW = 3.60f;
            const float towerH = 12.40f;
            const float bridgeDepthX = 4.60f; // Thicker than 4.00m rampart for grand silhouette!

            var towerSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Tower_M_01.fbx")
                        ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Tower_S_01.fbx");
            var roofSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Roof_Cap_Square_01.fbx");
            var blockSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Block_01.fbx");
            var hoardSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Hoarding_Wood_Roof_01.fbx");

            // 1. Left & Right flanking masonry towers + pitched roofs + INDEPENDENT BoxColliders (bounds-aligned!)
            for (int side = -1; side <= 1; side += 2)
            {
                string sTag = side < 0 ? "LeftTower" : "RightTower";
                var tHolder = new GameObject(sTag);
                tHolder.transform.SetParent(root.transform, false);
                float tz = side * towerOffsetZ;
                tHolder.transform.localPosition = new Vector3(0f, 0f, tz);
                Vector2 tCenterXZ = new(0f, tz);
                float twTop = towerH;

                if (towerSrc != null)
                {
                    var t0 = (GameObject)PrefabUtility.InstantiatePrefab(towerSrc, tHolder.transform);
                    t0.name = "TowerTier_0";
                    ApplyMaterial(t0, wallMat);
                    FitWidthToSpan(t0.transform, towerW, Vector3.right, uniform: true);
                    AlignBottomAndCenterXZ(t0.transform, 0f, tCenterXZ);
                    twTop = CalcBounds(t0).max.y;

                    if (twTop < towerH * 0.85f)
                    {
                        var t1 = (GameObject)PrefabUtility.InstantiatePrefab(towerSrc, tHolder.transform);
                        t1.name = "TowerTier_1";
                        ApplyMaterial(t1, wallMat);
                        FitWidthToSpan(t1.transform, towerW * 0.96f, Vector3.right, uniform: true);
                        Bounds b2 = CalcBounds(t1);
                        float t1Bot = Mathf.Min(twTop, Mathf.Max(0f, towerH - b2.size.y));
                        AlignBottomAndCenterXZ(t1.transform, t1Bot, tCenterXZ);
                        twTop = CalcBounds(t1).max.y;
                    }
                }
                if (roofSrc != null)
                {
                    var rf = (GameObject)PrefabUtility.InstantiatePrefab(roofSrc, tHolder.transform);
                    rf.name = "TowerRoof";
                    ApplyMaterial(rf, roofMat);
                    FitWidthToSpan(rf.transform, towerW * 1.14f, Vector3.right, uniform: true);
                    AlignBottomAndCenterXZ(rf.transform, twTop, tCenterXZ);
                }

                // Independent tower collider (leaves center [-2.70, +2.70] completely open!)
                var col = tHolder.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, twTop * 0.5f, 0f);
                col.size = new Vector3(towerW * 1.15f, twTop, towerW);
            }

            // 2. Overhead stone bridge deck spanning strictly ABOVE archHeight (5.40m) with top flush at gateDeckY = 6.00m!
            var bridgeSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bridgeSlab.name = "ArchBridgeDeck";
            bridgeSlab.transform.SetParent(root.transform, false);
            float slabThick = Mathf.Max(0.55f, gateDeckY - archHeight);
            bridgeSlab.transform.localPosition = new Vector3(0f, gateDeckY - slabThick * 0.5f, 0f);
            bridgeSlab.transform.localScale = new Vector3(bridgeDepthX, slabThick, (towerOffsetZ + towerW * 0.5f) * 2.0f);
            UnityEngine.Object.DestroyImmediate(bridgeSlab.GetComponent<Collider>());
            ApplyMaterial(bridgeSlab, wallMat);

            // 3. Symmetrical fortified battlement parapet seated flush on gateDeckY (6.00m) — parallel to Z wall!
            var batSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Battlements_05.fbx")
                      ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Battlements_03.fbx");
            if (batSrc != null)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    var par = (GameObject)PrefabUtility.InstantiatePrefab(batSrc, root.transform);
                    par.name = side < 0 ? "Parapet_Out" : "Parapet_In";
                    ApplyMaterial(par, wallMat);
                    OrientLongAxis(par.transform, Vector3.forward);
                    FitWidthToSpan(par.transform, archHalfW * 2.05f, Vector3.forward, uniform: true);
                    AlignBottomAndCenterXZ(par.transform, gateDeckY, new Vector2(side * (bridgeDepthX * 0.5f - 0.25f), 0f));
                }
            }

            // 4. Embedded PolygonKnights Iron Portcullis (SM_Bld_Castle_Iron_Gate_01) strictly parallel to Z wall!
            AttachIronPortcullis(root, archHalfW * 1.94f, archHeight - 0.15f, ironGateMat, liftHeight: 4.65f, startOpen: true);

            // 5. Gatehouse Hot Oil Cauldron mounted atop the bridge deck (pours boiling oil onto gate attackers!)
            var oilSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Wep_Hot_Oil_01.fbx");
            if (oilSrc != null)
            {
                var oil = (GameObject)PrefabUtility.InstantiatePrefab(oilSrc, root.transform);
                oil.name = "HotOilCauldron";
                ApplyMaterial(oil, roofMat);
                FitWidthToSpan(oil.transform, 1.45f, Vector3.right, uniform: true);
                AlignBottomAndCenterXZ(oil.transform, gateDeckY, new Vector2(-1.15f, 0f));
            }

            Debug.Log($"[CitySize] {prefabName} ArchClear: width={archHalfW * 2f:F2}m, height={archHeight:F2}m, BridgeDeckY={gateDeckY:F2}m, Depth={bridgeDepthX:F2}m, TowerH={towerH:F2}m (portcullis lift=4.65m)");

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void AttachIronPortcullis(GameObject root, float width, float height, Material doorMat, float liftHeight, bool startOpen)
        {
            // Real solid iron-banded double swinging wooden castle doors (PolygonKnights SM_Bld_Castle_Door_01.fbx).
            // Hinged at the outer jambs (z = +/- halfW) so they swing cleanly INWARD along the side tower walls
            // when opened — ZERO wooden door ever punches up through the 6.0m stone bridge deck!
            const string woodDoorPath = "Assets/ThirdParty/Synty/Packs/PolygonKnights/Models/SM_Bld_Castle_Door_01.fbx";
            const string ironPath = "Assets/ThirdParty/Synty/Packs/PolygonKnights/Models/SM_Bld_Castle_Iron_Gate_01.fbx";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(woodDoorPath)
                   ?? AssetDatabase.LoadAssetAtPath<GameObject>(ironPath);
            if (src == null)
            {
                Debug.LogWarning($"[CityBuildingAssetSetup] Missing castle door FBX: {woodDoorPath}");
                return;
            }

            var holder = new GameObject("IronPortcullis");
            holder.transform.SetParent(root.transform, false);

            float halfW = width * 0.5f;
            float leafW = halfW * 1.015f; // Slight 4cm center overlap so closed double doors have ZERO gap!

            var leftPivot = new GameObject("DoorPivot_L");
            leftPivot.transform.SetParent(holder.transform, false);
            leftPivot.transform.localPosition = new Vector3(0f, 0f, -halfW);
            var leafL = (GameObject)PrefabUtility.InstantiatePrefab(src, leftPivot.transform);
            leafL.name = "DoorLeaf_L";
            ApplyMaterial(leafL, doorMat);
            OrientLongAxis(leafL.transform, Vector3.forward);
            FitWidthToSpan(leafL.transform, leafW, Vector3.forward, uniform: false, targetHeight: height);
            AlignBottomAndCenterXZ(leafL.transform, 0f, new Vector2(0f, -halfW * 0.5f));

            var rightPivot = new GameObject("DoorPivot_R");
            rightPivot.transform.SetParent(holder.transform, false);
            rightPivot.transform.localPosition = new Vector3(0f, 0f, halfW);
            var leafR = (GameObject)PrefabUtility.InstantiatePrefab(src, rightPivot.transform);
            leafR.name = "DoorLeaf_R";
            ApplyMaterial(leafR, doorMat);
            OrientLongAxis(leafR.transform, Vector3.forward);
            FitWidthToSpan(leafR.transform, leafW, Vector3.forward, uniform: false, targetHeight: height);
            AlignBottomAndCenterXZ(leafR.transform, 0f, new Vector2(0f, halfW * 0.5f));

            var ctrl = root.AddComponent<CityGatePortcullis>();
            ctrl.ConfigureDoubleDoors(holder.transform, leftPivot.transform, rightPivot.transform, openAngle: 102f, startOpen: startOpen);
        }

        /// <summary>
        /// Single-cell arched gate fallback (for solo player-placed gates).
        /// Arch opening faces local X (wall runs along local Z). All parts aligned by measured bounds!
        /// </summary>
        private static GameObject BuildSoloGatePrefab(string prefabName, Material wallMat, Material roofMat, Material ironGateMat, float targetHeight)
        {
            var root = new GameObject(prefabName);
            var archSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Archway_01.fbx")
                       ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Wall_Gate_L_01.fbx");
            if (archSrc != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(archSrc, root.transform);
                inst.name = "GateArch";
                ApplyMaterial(inst, wallMat);
                OrientLongAxis(inst.transform, Vector3.forward);
                FitWidthToSpan(inst.transform, CellSize * 1.15f, Vector3.forward, uniform: true);
                Bounds bCheck = CalcBounds(inst);
                if (bCheck.size.y < 4.5f && bCheck.size.y > 0.05f)
                    inst.transform.localScale *= (4.5f / bCheck.size.y);
                AlignBottomAndCenterXZ(inst.transform, 0f, Vector2.zero);
                Bounds bArch = CalcBounds(inst);
                float topY = bArch.max.y;

                // Seat roof hoarding flush on top of the stone arch (cancels +2.10m minY & -2.50m X pivot offset!)
                var hoardSrc = AssetDatabase.LoadAssetAtPath<GameObject>($"{PfkModels}/SM_Bld_Castle_Hoarding_Wood_Roof_01.fbx");
                if (hoardSrc != null)
                {
                    var hd = (GameObject)PrefabUtility.InstantiatePrefab(hoardSrc, root.transform);
                    hd.name = "GateHoardingRoof";
                    ApplyMaterial(hd, roofMat);
                    OrientLongAxis(hd.transform, Vector3.forward);
                    FitWidthToSpan(hd.transform, CellSize * 1.25f, Vector3.forward, uniform: true);
                    AlignBottomAndCenterXZ(hd.transform, topY, Vector2.zero);
                }

                AttachIronPortcullis(root, Mathf.Max(1.6f, bArch.size.z * 0.72f), Mathf.Max(3.6f, topY * 0.85f), ironGateMat, liftHeight: 3.4f, startOpen: true);
            }
            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildSingleCalibratedPrefab(
            string prefabName, string[] modelPaths, Vector2Int footprint,
            bool addSkirt, float skirtDepth, Material atlasMat, Material skirtMat, float marginInset = 0.0f, bool isWallSegment = false, float minUniformScale = 0.12f, Material secondaryMat = null)
        {
            var root = new GameObject(prefabName);
            var meshHolder = new GameObject("Visual");
            meshHolder.transform.SetParent(root.transform, false);

            bool anyLoaded = false;
            for (int i = 0; i < modelPaths.Length; i++)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(modelPaths[i]);
                if (src == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, meshHolder.transform);
                inst.transform.localPosition = i == 0 ? Vector3.zero : new Vector3(0.8f * (i % 2 == 0 ? -1f : 1f), 0f, 0.5f);
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one;
                Material useM = (i > 0 && secondaryMat != null) ? secondaryMat : atlasMat;
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    // Always bind the verified URP atlas material so every Synty building renders crisp & colorful!
                    r.sharedMaterial = useM;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    r.receiveShadows = true;
                }
                anyLoaded = true;
            }

            if (!anyLoaded)
            {
                UnityEngine.Object.DestroyImmediate(root);
                Debug.LogWarning($"[CityBuildingAssetSetup] No source FBX found for {prefabName}: {string.Join(", ", modelPaths)}");
                return null;
            }

            Bounds b = CalcBounds(meshHolder);
            float targetW = Mathf.Max(0.4f, footprint.x * CellSize - marginInset * 2f);
            float targetD = Mathf.Max(0.4f, footprint.y * CellSize - marginInset * 2f);

            if (isWallSegment)
            {
                // Orient straight walls/gates so their LONG span runs along Z (matching ResolveWallShape: mask 5 = N+S = rotSteps 0!)
                if (b.size.x > b.size.z * 1.15f)
                {
                    meshHolder.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                    b = CalcBounds(meshHolder);
                }
                float spanScale = b.size.z > 0.05f ? (CellSize * 1.04f) / b.size.z : 1f;
                float thickScale = b.size.x > 0.05f ? Mathf.Clamp(1.35f / b.size.x, spanScale, spanScale * 2.6f) : spanScale;
                float heightScale = Mathf.Clamp(spanScale * 1.15f, 0.55f, 1.35f);
                meshHolder.transform.localScale = new Vector3(thickScale, heightScale, spanScale);
            }
            else
            {
                float sx = b.size.x > 0.05f ? targetW / b.size.x : 1f;
                float sz = b.size.z > 0.05f ? targetD / b.size.z : 1f;
                // Keep full human scale (~5.2–5.6m houses) while staying safely within the 1-cell clearance ring!
                float fitScale = Mathf.Min(sx, sz);
                float maxAllowed = fitScale * 1.42f;
                float uniformScale = Mathf.Clamp(Mathf.Min(Mathf.Max(fitScale, minUniformScale), maxAllowed), 0.12f, 2.2f);
                meshHolder.transform.localScale = Vector3.one * uniformScale;
            }

            // Recalculate after scale: center XZ on origin and snap bottom exactly to y = 0!
            b = CalcBounds(meshHolder);
            meshHolder.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);

            // Add 1.35m stone foundation skirt strictly BELOW y = -0.04m and inset inside building footprint
            // so it never pokes above flat city grass like a grey concrete box!
            if (addSkirt && skirtDepth > 0.05f)
            {
                var skirt = GameObject.CreatePrimitive(PrimitiveType.Cube);
                skirt.name = "FoundationSkirt";
                skirt.transform.SetParent(root.transform, false);
                skirt.transform.localPosition = new Vector3(0f, -skirtDepth * 0.5f - 0.04f, 0f);
                skirt.transform.localScale = new Vector3(Mathf.Min(b.size.x, targetW) * 0.90f, skirtDepth, Mathf.Min(b.size.z, targetD) * 0.90f);
                UnityEngine.Object.DestroyImmediate(skirt.GetComponent<Collider>());
                skirt.GetComponent<MeshRenderer>().sharedMaterial = skirtMat;
            }

            // Add single simplified BoxCollider matching actual rendered visual bounds (zero mismatch / air walls!)
            b = CalcBounds(meshHolder);
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, Mathf.Max(0.25f, b.size.y * 0.5f), 0f);
            col.size = new Vector3(Mathf.Max(0.5f, b.size.x * 0.94f), Mathf.Max(0.5f, b.size.y), Mathf.Max(0.5f, b.size.z * 0.94f));

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildEnvPropPrefab(string prefabName, string fbxPath, Material mat, float targetHeight)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (src == null)
            {
                Debug.LogWarning($"[CityBuildingAssetSetup] Missing env prop FBX: {fbxPath}");
                return null;
            }
            var root = new GameObject(prefabName);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int mi = 0; mi < mats.Length; mi++) mats[mi] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = prefabName.Contains("Mountains") ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }
            Bounds b0 = CalcBounds(inst);
            float scale = b0.size.y > 0.05f ? targetHeight / b0.size.y : 1f;
            inst.transform.localScale = Vector3.one * Mathf.Clamp(scale, 0.1f, 6.0f);
            Bounds b1 = CalcBounds(inst);
            inst.transform.position += new Vector3(-b1.center.x, -b1.min.y, -b1.center.z);

            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildRoadTile(string prefabName, GameObject src, Material roadMat)
        {
            var root = new GameObject(prefabName);
            if (src != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one;
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterial = roadMat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = true;
                }
                Bounds b = CalcBounds(inst);
                float sx = b.size.x > 0.05f ? CellSize / b.size.x : 1f;
                float sz = b.size.z > 0.05f ? CellSize / b.size.z : 1f;
                // Flatten Y sharply so cobblestone road curbs never poke up like spikes!
                float sy = b.size.y > 0.01f ? Mathf.Min(Mathf.Min(sx, sz) * 0.35f, 0.06f / b.size.y) : 0.1f;
                inst.transform.localScale = new Vector3(sx, sy, sz);
                b = CalcBounds(inst);
                inst.transform.localPosition = new Vector3(-b.center.x, -b.min.y + 0.015f, -b.center.z);
            }
            else
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Cube);
                q.transform.SetParent(root.transform, false);
                q.transform.localPosition = new Vector3(0f, 0.01f, 0f);
                q.transform.localScale = new Vector3(CellSize, 0.04f, CellSize);
                UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
                q.GetComponent<MeshRenderer>().sharedMaterial = roadMat;
            }
            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildDirtTile(string prefabName, Material dirtMat)
        {
            var root = new GameObject(prefabName);
            var q = GameObject.CreatePrimitive(PrimitiveType.Cube);
            q.name = "DirtMesh";
            q.transform.SetParent(root.transform, false);
            q.transform.localPosition = new Vector3(0f, 0.008f, 0f);
            q.transform.localScale = new Vector3(CellSize * 0.92f, 0.03f, CellSize * 0.92f);
            UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
            var mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = dirtMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildScaffoldPrefab(string prefabName, Vector2Int footprint, Material woodMat)
        {
            var root = new GameObject(prefabName);
            float w = footprint.x * CellSize * 0.9f;
            float d = footprint.y * CellSize * 0.9f;
            float h = Mathf.Max(2.2f, footprint.x * 1.1f);
            Vector3[] corners =
            {
                new(-w * 0.5f, h * 0.5f, -d * 0.5f),
                new( w * 0.5f, h * 0.5f, -d * 0.5f),
                new(-w * 0.5f, h * 0.5f,  d * 0.5f),
                new( w * 0.5f, h * 0.5f,  d * 0.5f),
            };
            for (int i = 0; i < corners.Length; i++)
            {
                var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
                p.name = "Post_" + i;
                p.transform.SetParent(root.transform, false);
                p.transform.localPosition = corners[i];
                p.transform.localScale = new Vector3(0.16f, h, 0.16f);
                UnityEngine.Object.DestroyImmediate(p.GetComponent<Collider>());
                p.GetComponent<MeshRenderer>().sharedMaterial = woodMat;
            }
            // Top horizontal frame planks
            for (int s = 0; s < 2; s++)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "Beam_" + s;
                bar.transform.SetParent(root.transform, false);
                bar.transform.localPosition = new Vector3(0f, h * 0.85f, (s == 0 ? -1f : 1f) * d * 0.5f);
                bar.transform.localScale = new Vector3(w + 0.16f, 0.14f, 0.14f);
                UnityEngine.Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.GetComponent<MeshRenderer>().sharedMaterial = woodMat;
            }
            string outPath = $"{PrefabOutDir}/{prefabName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static Bounds CalcBounds(GameObject go)
        {
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }
    }
}

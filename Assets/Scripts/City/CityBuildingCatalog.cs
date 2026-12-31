using System;
using System.Collections.Generic;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.City
{
    /// <summary>
    /// Centralized ScriptableObject holding all modular city building definitions, road tiles,
    /// wall T-junction cap towers, and construction scaffolds.
    /// Must live in its own CityBuildingCatalog.cs so Unity resolves m_Script properly!
    /// Saved at Assets/Resources/City/CityBuildingCatalog.asset.
    /// </summary>
    public sealed class CityBuildingCatalog : ScriptableObject
    {
        public const float CellSize = 2.0f;
        public const int ChunkCells = 20;      // 20 x 20 cells = 40m x 40m
        public const float ChunkMeters = CellSize * ChunkCells;

        public List<CityBuildingDef> buildings = new();

        // Standard 2m x 2m road tiles (PolygonAdventure calibrated)
        public GameObject roadStraightStone;
        public GameObject roadCornerStone;
        public GameObject roadTeeStone;
        public GameObject roadCrossStone;
        public GameObject roadDirtTile;

        // Shared structural fallbacks (4-bit wall T-junction cap, twin-tower gatehouse, ruined wall variants, construction scaffold)
        public GameObject wallCornerPrefab;
        public GameObject wallTeeCapPrefab;
        public GameObject gatehousePrefab;
        public GameObject[] ruinedWallVariants;
        // Shared seamless road materials (world-UV stone avenues, packed pebble dirt lanes, cut-stone curbs)
        public Material roadStoneMaterial;
        public Material roadDirtMaterial;
        public Material roadCurbMaterial;
        public Material groundGrassMaterial;
        public GameObject[] envTreePrefabs;
        public GameObject[] envBushPrefabs;
        public GameObject[] envRockPrefabs;
        public GameObject envHillPrefab;
        public GameObject envMountainPrefab;
        public GameObject scaffoldSmall;
        public GameObject scaffoldMedium;
        public GameObject scaffoldLarge;

        // Curated interior street dressing props (populated into StreetProps root)
        public GameObject propBarrelStack;
        public GameObject propCrateStack;
        public GameObject propBench;
        public GameObject propPlanterBox;
        public GameObject propBannerPole;
        public GameObject propHayCart;
        public GameObject propLampPost;

        private Dictionary<string, CityBuildingDef> _lookup;

        public CityBuildingDef Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_lookup == null || _lookup.Count != buildings.Count)
            {
                _lookup = new Dictionary<string, CityBuildingDef>(buildings.Count, StringComparer.Ordinal);
                for (int i = 0; i < buildings.Count; i++)
                    if (buildings[i] != null && !string.IsNullOrEmpty(buildings[i].id))
                        _lookup[buildings[i].id] = buildings[i];
            }
            return _lookup.TryGetValue(id, out var def) ? def : null;
        }

        public void RebuildLookup() => _lookup = null;

        public static CityBuildingCatalog Load() => ResourceCache.Load<CityBuildingCatalog>("City/CityBuildingCatalog");

        /// <summary>
        /// Dresses the meadow around any city perimeter with clustered Lowpoly Style Ultra Pack 1.2
        /// trees, bushes, rocks, gentle hills, and distant mountains — keeping the south gate approach clear!
        /// </summary>
        public void PopulateSurroundingLandscape(Transform parent, float wallHalfExtent)
        {
            if (parent == null) return;
            var rng = new System.Random(20261225);
            float innerR = wallHalfExtent + 12f;
            float outerR = wallHalfExtent + 68f;

            // 1. Clustered low-poly tree groves + flanking bushes & rocks outside walls
            bool hasTrees = envTreePrefabs != null && envTreePrefabs.Length > 0;
            bool hasBushes = envBushPrefabs != null && envBushPrefabs.Length > 0;
            bool hasRocks = envRockPrefabs != null && envRockPrefabs.Length > 0;
            if (hasTrees || hasBushes || hasRocks)
            {
                const int clusters = 18;
                for (int c = 0; c < clusters; c++)
                {
                    float ang = (c / (float)clusters) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.28 - 0.14);
                    float dist = innerR + (float)rng.NextDouble() * (outerR - innerR);
                    float cx = Mathf.Cos(ang) * dist;
                    float cz = Mathf.Sin(ang) * dist;
                    // Keep south gatehouse approach & army deployment lane completely unobstructed!
                    if (cz < -wallHalfExtent + 4f && Mathf.Abs(cx) < 24f) continue;

                    int count = 3 + rng.Next(4);
                    for (int i = 0; i < count; i++)
                    {
                        float ox = cx + (float)(rng.NextDouble() * 14.0 - 7.0);
                        float oz = cz + (float)(rng.NextDouble() * 14.0 - 7.0);
                        if (Mathf.Abs(ox) < wallHalfExtent + 6f && Mathf.Abs(oz) < wallHalfExtent + 6f) continue;
                        if (oz < -wallHalfExtent + 4f && Mathf.Abs(ox) < 22f) continue;

                        GameObject pf = null;
                        float sc = 1f;
                        int pick = rng.Next(10);
                        bool isTree = false;
                        if (pick < 5 && hasTrees) { pf = envTreePrefabs[rng.Next(envTreePrefabs.Length)]; sc = 1.15f + (float)rng.NextDouble() * 0.55f; isTree = true; }
                        else if (pick < 8 && hasBushes) { pf = envBushPrefabs[rng.Next(envBushPrefabs.Length)]; sc = 0.95f + (float)rng.NextDouble() * 0.55f; }
                        else if (hasRocks) { pf = envRockPrefabs[rng.Next(envRockPrefabs.Length)]; sc = 0.9f + (float)rng.NextDouble() * 0.85f; }
                        if (pf == null) continue;

                        var go = UnityEngine.Object.Instantiate(pf, parent);
                        go.transform.position = new Vector3(ox, -0.05f, oz);
                        go.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                        go.transform.localScale = Vector3.one * sc;
                        // Prune distant/small landscape shadow casters (bushes, rocks, far trees) to slash shadow-cascade draw calls
                        bool castShadow = isTree && (ox * ox + oz * oz) < (wallHalfExtent + 34f) * (wallHalfExtent + 34f);
                        ApplyLandscapeShadowFlags(go, castShadow, receiveShadows: true);
                    }
                }
            }

            // 2. Gentle rolling meadow hills framing the outer valley
            if (envHillPrefab != null)
            {
                for (int i = 0; i < 6; i++)
                {
                    float ang = (i / 6f) * Mathf.PI * 2f + 0.38f;
                    if (Mathf.Sin(ang) < -0.75f) continue; // keep south camera view wide open
                    float dist = wallHalfExtent + 78f;
                    var hill = UnityEngine.Object.Instantiate(envHillPrefab, parent);
                    hill.transform.position = new Vector3(Mathf.Cos(ang) * dist, -0.35f, Mathf.Sin(ang) * dist);
                    hill.transform.rotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg + 90f, 0f);
                    hill.transform.localScale = Vector3.one * (2.6f + (float)rng.NextDouble() * 1.1f);
                    ApplyLandscapeShadowFlags(hill, castShadows: false, receiveShadows: true);
                }
            }

            // 3. Distant low-poly mountain skyline ring
            if (envMountainPrefab != null)
            {
                const int ridges = 10;
                for (int i = 0; i < ridges; i++)
                {
                    float ang = (i / (float)ridges) * Mathf.PI * 2f + .17f;
                    float dist = wallHalfExtent + 112f + (i % 3) * 12f;
                    var mt = UnityEngine.Object.Instantiate(envMountainPrefab, parent);
                    mt.transform.position = new Vector3(Mathf.Cos(ang) * dist, -1.2f, Mathf.Sin(ang) * dist);
                    mt.transform.rotation = Quaternion.Euler(0f, -ang * Mathf.Rad2Deg + 90f, 0f);
                    mt.transform.localScale = new Vector3(3.8f, 1.55f + (i % 4) * .28f, 2.2f);
                    ApplyLandscapeShadowFlags(mt, castShadows: false, receiveShadows: false);
                }
            }
        }

        private static void ApplyLandscapeShadowFlags(GameObject go, bool castShadows, bool receiveShadows)
        {
            if (go == null) return;
            var mode = castShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            var mrs = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                if (mrs[i] == null) continue;
                mrs[i].shadowCastingMode = mode;
                mrs[i].receiveShadows = receiveShadows;
            }
        }

        /// <summary>
        /// Pure C# default catalog definitions usable in EditMode tests and runtime fallbacks
        /// even without loading Unity prefab assets.
        /// </summary>
        public static List<CityBuildingDef> CreateDefaultDefinitions() => new()
        {
            // Core
            new() { id = "hq_keep", displayName = "城主府", category = BuildingCategory.Core, footprint = new(4,4), clearanceCells = 1, allowAdjacent = false, isHQ = true, isSpawnPoint = true, minCityTier = 1, maxLevel = 3, laborRequired = 2, housingCapacity = 10, foodYield = 4, populationYield = 4, productionYield = 6, loyaltyYield = 14, buildCost = 0, buildWork = 0, maxHp = 4500f, doorLocalCell = new(1,-1) },
            // Civic & Food
            new() { id = "house_res", displayName = "居民楼", category = BuildingCategory.Civic, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 0, housingCapacity = 12, populationYield = 10, loyaltyYield = 4, buildCost = 35, buildWork = 14f, maxHp = 180f, doorLocalCell = new(0,-1) },
            new() { id = "market_stall", displayName = "集市摊位", category = BuildingCategory.Civic, footprint = new(3,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 3, loyaltyYield = 6, specialtyYield = 4, buildCost = 55, buildWork = 20f, maxHp = 210f, doorLocalCell = new(1,-1) },
            new() { id = "tavern_inn", displayName = "酒馆", category = BuildingCategory.Civic, footprint = new(3,3), clearanceCells = 1, allowAdjacent = false, minCityTier = 3, maxLevel = 3, laborRequired = 3, loyaltyYield = 8, specialtyYield = 6, buildCost = 140, buildWork = 36f, maxHp = 1100f, doorLocalCell = new(1,-1) },
            new() { id = "farm_field", displayName = "农田", category = BuildingCategory.Food, footprint = new(3,3), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 4, foodYield = 14, buildCost = 40, buildWork = 16f, maxHp = 140f, doorLocalCell = new(1,-1) },
            new() { id = "mill_wind", displayName = "磨坊", category = BuildingCategory.Food, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 2, foodYield = 9, productionYield = 4, buildCost = 65, buildWork = 22f, maxHp = 220f, doorLocalCell = new(0,-1) },
            new() { id = "granary_barn", displayName = "粮仓", category = BuildingCategory.Food, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 2, foodYield = 10, loyaltyYield = 3, buildCost = 60, buildWork = 20f, maxHp = 260f, doorLocalCell = new(0,-1) },
            // Workshops & Specialty
            new() { id = "workshop_smith", displayName = "铁匠铺", category = BuildingCategory.Workshop, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 4, productionYield = 14, specialtyYield = 4, buildCost = 85, buildWork = 28f, maxHp = 280f, doorLocalCell = new(0,-1) },
            new() { id = "workshop_carpenter", displayName = "木工坊", category = BuildingCategory.Workshop, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 1, maxLevel = 3, laborRequired = 3, productionYield = 11, buildCost = 65, buildWork = 22f, maxHp = 240f, doorLocalCell = new(0,-1) },
            new() { id = "workshop_bowyer", displayName = "弓坊", category = BuildingCategory.Workshop, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 2, maxLevel = 3, laborRequired = 3, productionYield = 8, specialtyYield = 8, buildCost = 90, buildWork = 28f, maxHp = 220f, doorLocalCell = new(0,-1) },
            new() { id = "workshop_quarry", displayName = "采石矿坊", category = BuildingCategory.Workshop, footprint = new(2,2), clearanceCells = 1, allowAdjacent = false, minCityTier = 2, maxLevel = 3, laborRequired = 4, productionYield = 16, specialtyYield = 6, buildCost = 95, buildWork = 30f, maxHp = 320f, doorLocalCell = new(0,-1) },
            new() { id = "stable_ranch", displayName = "马场马厩", category = BuildingCategory.Workshop, footprint = new(3,2), clearanceCells = 1, allowAdjacent = false, isSpawnPoint = true, minCityTier = 2, maxLevel = 3, laborRequired = 3, populationYield = 4, specialtyYield = 12, buildCost = 110, buildWork = 32f, maxHp = 1200f, doorLocalCell = new(1,-1) },
            // Military
            new() { id = "barracks_camp", displayName = "驻防兵营", category = BuildingCategory.Military, footprint = new(3,3), clearanceCells = 1, allowAdjacent = false, isSpawnPoint = true, minCityTier = 1, maxLevel = 3, laborRequired = 3, populationYield = 12, loyaltyYield = 5, buildCost = 95, buildWork = 30f, maxHp = 1600f, doorLocalCell = new(1,-1) },
            // Defense (allowAdjacent = true!)
            new() { id = "wall_stone", displayName = "石城墙", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, isWall = true, minCityTier = 1, maxLevel = 3, laborRequired = 0, buildCost = 12, buildWork = 4f, maxHp = 2200f, wallMaintenance = 1, doorLocalCell = new(0,0) },
            new() { id = "gate_main", displayName = "城门楼", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, isWall = true, isGate = true, minCityTier = 1, maxLevel = 3, laborRequired = 1, buildCost = 45, buildWork = 14f, maxHp = 2800f, wallMaintenance = 2, doorLocalCell = new(0,-1) },
            new() { id = "wall_stairs", displayName = "登城石梯", category = BuildingCategory.Defense, footprint = new(1,3), clearanceCells = 0, allowAdjacent = true, isStairs = true, minCityTier = 1, maxLevel = 3, laborRequired = 0, buildCost = 22, buildWork = 6f, maxHp = 1200f, doorLocalCell = new(0,-1) },
            new() { id = "tower_arrow", displayName = "箭塔", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, isWall = true, isDefenseTower = true, minCityTier = 1, maxLevel = 3, laborRequired = 2, loyaltyYield = 2, buildCost = 65, buildWork = 18f, maxHp = 1600f, attackRange = 24f, blindRadius = 3f, attackDamage = 18f, attackInterval = 1.4f, wallMaintenance = 2, doorLocalCell = new(0,-1) },
            new() { id = "tower_ballista_wall", displayName = "墙顶床弩", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, isWall = true, isDefenseTower = true, minCityTier = 2, maxLevel = 3, laborRequired = 3, buildCost = 115, buildWork = 28f, maxHp = 1600f, attackRange = 36f, blindRadius = 5f, attackDamage = 44f, attackInterval = 3.2f, wallMaintenance = 2, doorLocalCell = new(0,-1) },
            new() { id = "tower_catapult", displayName = "投石机", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, isWall = true, isDefenseTower = true, minCityTier = 2, maxLevel = 3, laborRequired = 4, buildCost = 180, buildWork = 40f, maxHp = 1600f, attackRange = 46f, blindRadius = 10f, attackDamage = 1000f, attackInterval = 31.5f, wallMaintenance = 3, doorLocalCell = new(0,-1) },
            new() { id = "barricade_spike", displayName = "拒马路障", category = BuildingCategory.Defense, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, minCityTier = 1, maxLevel = 2, laborRequired = 0, buildCost = 10, buildWork = 3f, maxHp = 420f, doorLocalCell = new(0,0) },
            // Decorations (allowAdjacent = true, no labor required, boost minor loyalty!)
            new() { id = "deco_tree", displayName = "古树林荫", category = BuildingCategory.Decoration, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, minCityTier = 1, maxLevel = 2, laborRequired = 0, loyaltyYield = 1f, buildCost = 6, buildWork = 1f, maxHp = 80f, doorLocalCell = new(0,0) },
            new() { id = "deco_bush", displayName = "灌木绿篱", category = BuildingCategory.Decoration, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, minCityTier = 1, maxLevel = 1, laborRequired = 0, loyaltyYield = 0.5f, buildCost = 4, buildWork = 1f, maxHp = 40f, doorLocalCell = new(0,0) },
            new() { id = "deco_rock", displayName = "景石造景", category = BuildingCategory.Decoration, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, minCityTier = 1, maxLevel = 2, laborRequired = 0, loyaltyYield = 0.5f, buildCost = 5, buildWork = 1f, maxHp = 160f, doorLocalCell = new(0,0) },
            new() { id = "deco_well", displayName = "街心水井", category = BuildingCategory.Decoration, footprint = new(1,1), clearanceCells = 0, allowAdjacent = true, minCityTier = 1, maxLevel = 1, laborRequired = 0, loyaltyYield = 2f, buildCost = 18, buildWork = 4f, maxHp = 140f, doorLocalCell = new(0,0) },
        };
    }
}

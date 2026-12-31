using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.City
{
    public enum BuildingCategory
    {
        Core = 0,       // HQ / Inner Keep
        Civic = 1,      // Residential, Market
        Food = 2,       // Farm, Mill, Granary
        Workshop = 3,   // Blacksmith, Carpenter, Bowyer, Quarry, Stable
        Military = 4,   // Barracks
        Defense = 5,    // Wall, Gate, WallStairs, ArrowTower, WallCatapult, Barricade
        Decoration = 6  // Buildable landscape decorations: Trees, Bushes, Rocks, Well
    }

    public enum BuildingState
    {
        Constructing = 0,
        Intact = 1,
        Damaged = 2,
        Ruined = 3
    }

    public enum AutoBuildPolicy
    {
        None = 0,
        Defense = 1,
        Civic = 2,
        CommerceSpecialty = 3,
        Balanced = 4
    }

    public enum CityAttributeKind
    {
        Food = 0,       // 产粮
        Population = 1, // 产人
        Production = 2, // 生产力
        Loyalty = 3,    // 忠诚度
        Specialty = 4   // 区域特产
    }

    public enum MarketQualityTier
    {
        Common = 0,     // 普通
        Fine = 1,       // 精良 (>=30)
        Masterwork = 2, // 名匠 (>=60)
        Exquisite = 3   // 极品 (>=90)
    }

    public enum WallShape
    {
        Isolated = 0,
        End = 1,
        Straight = 2,
        Corner = 3,
        Tee = 4,
        Cross = 5
    }

    [Serializable]
    public sealed class CityBuildingDef
    {
        public string id = "";
        public string displayName = "";
        public BuildingCategory category = BuildingCategory.Civic;
        public Vector2Int footprint = new(2, 2); // In 2m x 2m grid cells
        public int clearanceCells = 1;           // Extra 1-cell ring around normal buildings
        public bool allowAdjacent;               // True for Wall/Gate/ArrowTower/Barricade
        public bool isWall;
        public bool isGate;
        public bool isStairs;
        public bool isDefenseTower;
        public bool isHQ;
        public bool isSpawnPoint;                // Barracks / Stable / HQ for siege reinforcement
        public int minCityTier = 1;
        public int maxLevel = 3;

        // Economy & labor
        public int laborRequired = 2;
        public int housingCapacity;
        public float foodYield;
        public float populationYield;
        public float productionYield;
        public float loyaltyYield;
        public float specialtyYield;
        public int buildCost = 40;
        public float buildWork = 20f;
        public float maxHp = 200f;
        public int wallMaintenance;

        // Defense tower metrics (world meters)
        public float attackRange;
        public float blindRadius;
        public float attackDamage;
        public float attackInterval = 2.0f;

        // Relative cell anchors (in local unrotated grid coords)
        public Vector2Int doorLocalCell = new(0, -1);
        public Vector2 workLocalOffset = new(0f, -1.5f);

        // Prefabs for levels (0=Lv1, 1=Lv2, 2=Lv3), plus ruined variant & construction scaffold
        public GameObject[] levelPrefabs;
        public GameObject ruinedPrefab;
        public GameObject scaffoldPrefab;

        public Vector2Int GetRotatedFootprint(int rotSteps)
        {
            int r = ((rotSteps % 4) + 4) % 4;
            return (r == 1 || r == 3) ? new Vector2Int(footprint.y, footprint.x) : footprint;
        }

        public Vector2Int GetRotatedDoorCell(int gridX, int gridZ, int rotSteps)
        {
            Vector2Int fp = footprint;
            int r = ((rotSteps % 4) + 4) % 4;
            Vector2Int local = doorLocalCell;
            switch (r)
            {
                case 0: return new Vector2Int(gridX + local.x, gridZ + local.y);
                case 1: return new Vector2Int(gridX + local.y, gridZ + (fp.x - 1 - local.x));
                case 2: return new Vector2Int(gridX + (fp.x - 1 - local.x), gridZ + (fp.y - 1 - local.y));
                default: return new Vector2Int(gridX + (fp.y - 1 - local.y), gridZ + local.x);
            }
        }

        public float GetLevelScale(int level) => 1f + Mathf.Max(0, level - 1) * 0.45f;
        public float GetMaxHp(int level) => maxHp * GetLevelScale(level);

        public GameObject ResolvePrefab(int level, BuildingState state)
        {
            if (state == BuildingState.Constructing && scaffoldPrefab != null)
                return scaffoldPrefab;
            if (state == BuildingState.Ruined && ruinedPrefab != null)
                return ruinedPrefab;
            if (levelPrefabs != null && levelPrefabs.Length > 0)
            {
                int idx = Mathf.Clamp(level - 1, 0, levelPrefabs.Length - 1);
                if (levelPrefabs[idx] != null) return levelPrefabs[idx];
                for (int i = 0; i < levelPrefabs.Length; i++)
                    if (levelPrefabs[i] != null) return levelPrefabs[i];
            }
            return null;
        }
    }
}

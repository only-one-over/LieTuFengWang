using System;
using System.Collections.Generic;
using NUnit.Framework;
using RiverMarch.Campaign;
using RiverMarch.City;
using UnityEngine;

namespace RiverMarch.Tests.EditMode
{
    public sealed class CitySystemEditModeTests
    {
        private Dictionary<string, CityBuildingDef> _defs;
        private CityBuildingDef Resolve(string id) => id != null && _defs.TryGetValue(id, out var d) ? d : null;

        [SetUp]
        public void Setup()
        {
            _defs = new Dictionary<string, CityBuildingDef>(StringComparer.Ordinal);
            foreach (var d in CityBuildingCatalog.CreateDefaultDefinitions())
                _defs[d.id] = d;
        }

        private CityLayoutState NewLayout(int tier = 1)
        {
            var s = new CitySummaryData { cityId = "test_city", cityTier = tier, garrisonPool = 40 };
            return new CityLayoutState(s, new List<CityChunkData>());
        }

        [Test]
        public void DualLayerSpacing_NormalRequiresClearance_SpecialAllowsAdjacent()
        {
            var layout = NewLayout(tier: 1);
            var house = Resolve("house_res"); // 2x2, clearance=1, allowAdjacent=false
            var wall = Resolve("wall_stone"); // 1x1, clearance=0, allowAdjacent=true

            Assert.IsNotNull(layout.Place(house, 0, 0, 0, Resolve));
            // Directly overlapping entity
            Assert.AreEqual(PlacementRejectReason.OverlapsEntity, layout.CanPlace(house, 1, 1, 0, Resolve));
            // Adjacent (0-cell gap) violates 1-cell clearance
            Assert.AreEqual(PlacementRejectReason.ViolatesClearance, layout.CanPlace(house, 2, 0, 0, Resolve));
            // Leaving 1-cell alley (x=3 -> gap at x=2) succeeds
            Assert.AreEqual(PlacementRejectReason.None, layout.CanPlace(house, 3, 0, 0, Resolve));

            // Special buildings (Wall) ignore clearance and snap tightly next to houses & other walls
            Assert.AreEqual(PlacementRejectReason.None, layout.CanPlace(wall, 2, 0, 0, Resolve));
            Assert.IsNotNull(layout.Place(wall, 2, 0, 0, Resolve));
            Assert.AreEqual(PlacementRejectReason.None, layout.CanPlace(wall, 2, 1, 0, Resolve));
        }

        [Test]
        public void ProgressiveExpansion_Tier2ReservesOuterWallBand_Tier3ZeroMigration()
        {
            var layout = NewLayout(tier: 1);
            var house = Resolve("house_res");
            var placed = layout.Place(house, -2, -2, 0, Resolve);
            Assert.IsNotNull(placed);

            // Outside Tier 1 bounds [-20..19]
            Assert.AreEqual(PlacementRejectReason.OutOfBounds, layout.CanPlace(house, 25, 0, 0, Resolve));

            // Upgrade to Tier 2 ([-40..39])
            layout.UpgradeCityTier(2, Resolve);
            Assert.AreEqual(2, layout.Summary.cityTier);
            Assert.AreSame(placed, layout.FindByUid(placed.uid));
            Assert.AreEqual(-2, placed.gridX);
            // Outer-wall protection band at x=-40 / x=39 / z=-40 / z=39 rejects permanent buildings
            Assert.AreEqual(PlacementRejectReason.ReservedOuterWallBand, layout.CanPlace(house, -40, 0, 0, Resolve));
            Assert.AreEqual(PlacementRejectReason.ReservedOuterWallBand, layout.CanPlace(house, 38, 0, 0, Resolve));
            // Just inside the reserved band succeeds
            Assert.AreEqual(PlacementRejectReason.None, layout.CanPlace(house, -39, 0, 0, Resolve));

            // Upgrade to Tier 3: builds outer wall on reserved ring & expands bounds to [-60..59]
            layout.UpgradeCityTier(3, Resolve);
            Assert.AreEqual(3, layout.Summary.cityTier);
            Assert.IsNotNull(layout.FindAtCell(-40, 10, Resolve)); // Outer wall exists!
            Assert.AreEqual(PlacementRejectReason.None, layout.CanPlace(house, 45, 0, 0, Resolve));
        }

        [Test]
        public void WallAutoTiling_4BitShapes_And_InPlaceGateUpgrade()
        {
            var layout = NewLayout(tier: 1);
            var wall = Resolve("wall_stone");

            var wLeft = layout.Place(wall, 0, 0, 0, Resolve);
            var wMid = layout.Place(wall, 1, 0, 0, Resolve);
            var wRight = layout.Place(wall, 2, 0, 0, Resolve);
            layout.Place(wall, 1, 1, 0, Resolve); // Adds North branch -> T-junction at (1,0)

            int maskMid = layout.GetWallBitmask(1, 0, Resolve);
            var (shapeMid, _) = CityLayoutState.ResolveWallShape(maskMid);
            Assert.AreEqual(WallShape.Tee, shapeMid);

            // Gate upgrade disallowed on T-junction, allowed on straight wall
            Assert.IsFalse(layout.UpgradeWallInPlace(wMid.uid, "gate_main", Resolve));
            layout.Place(wall, -1, 0, 0, Resolve); // Make (0,0) straight E-W
            Assert.AreEqual(WallShape.Straight, CityLayoutState.ResolveWallShape(layout.GetWallBitmask(0, 0, Resolve)).shape);
            Assert.IsTrue(layout.UpgradeWallInPlace(wLeft.uid, "gate_main", Resolve));
            Assert.AreEqual("gate_main", layout.FindByUid(wLeft.uid).buildingDefId);
            // Arrow tower allowed on T-junction
            Assert.IsTrue(layout.UpgradeWallInPlace(wMid.uid, "tower_arrow", Resolve));
        }

        [Test]
        public void AutoRoadPlanner_ReusesMainTrunk_And_SiegePrefersGateOverWall()
        {
            var layout = NewLayout(tier: 1);
            layout.EnsureDefaultStarterLayout(Resolve);
            layout.Place(Resolve("house_res"), -10, -8, 0, Resolve);
            layout.Place(Resolve("market_stall"), -10, -14, 0, Resolve);

            var planner = new CityAutoRoadPlanner();
            planner.RebuildRoads(layout, Resolve);

            // Count shared main stone road cells vs single dirt cells
            int stone = 0, dirt = 0;
            for (int z = -20; z < 20; z++)
                for (int x = -20; x < 20; x++)
                {
                    var t = planner.GetRoadTier(x, z);
                    if (t == RoadCellTier.StoneMainRoad) stone++;
                    else if (t == RoadCellTier.DirtPath) dirt++;
                }
            Assert.Greater(stone, 0, "Expected shared StoneMainRoad spine cells.");
            Assert.Greater(dirt, 0, "Expected DirtPath spur cells.");

            // Siege path from outside South gate (0,-19) into HQ should pass through Gate (cost 18) instead of smashing Wall (cost 45)
            var path = new List<Vector2Int>();
            int len = planner.PredictSiegePath(0, -19, 0, -4, layout.Summary.cityTier, path, out int cost, out bool hitsWall);
            Assert.Greater(len, 0);
            Assert.IsFalse(hitsWall, "Attacker should route through Gate (18) instead of Wall (45).");
            Assert.Less(cost, 45 * 2);

            // Change-detection guard avoids redundant recomputes during drag hover
            Assert.IsTrue(planner.ShouldRecomputePreview("house_res", 4, 4, 0));
            Assert.IsFalse(planner.ShouldRecomputePreview("house_res", 4, 4, 0));
            Assert.IsTrue(planner.ShouldRecomputePreview("house_res", 4, 5, 0));

            // Sealed wall box around goal: siege mode MUST still find a path by breaching Wall (cost 45) instead of deadlocking!
            var seal = NewLayout(tier: 1);
            var wall = Resolve("wall_stone");
            for (int x = -1; x <= 1; x++)
            {
                seal.Place(wall, x, 1, 0, Resolve, checkRules: false);
                seal.Place(wall, x, -1, 0, Resolve, checkRules: false);
            }
            seal.Place(wall, -1, 0, 0, Resolve, checkRules: false);
            seal.Place(wall, 1, 0, 0, Resolve, checkRules: false);
            planner.RebuildRoads(seal, Resolve);
            int breachLen = planner.PredictSiegePath(0, -5, 0, 0, 1, path, out int breachCost, out bool breachHitsWall);
            Assert.Greater(breachLen, 0, "Siege AI must not deadlock when walled shut.");
            Assert.IsTrue(breachHitsWall, "Attacker must breach through wall when no gate exists.");
            Assert.GreaterOrEqual(breachCost, CityAutoRoadPlanner.CostWall);
        }

        [Test]
        public void Economy_LaborPriority_MarketQualityThresholds_And_RuinsRepair()
        {
            var layout = NewLayout(tier: 2);
            layout.EnsureDefaultStarterLayout(Resolve);
            layout.Place(Resolve("house_res"), -10, -8, 0, Resolve);
            layout.Place(Resolve("farm_field"), 8, -8, 0, Resolve);
            var smith = layout.Place(Resolve("workshop_smith"), -10, 8, 0, Resolve);

            CityEconomySystem.Recalculate(layout, Resolve);
            Assert.Greater(layout.Summary.laborCap, 0);
            Assert.Greater(layout.Summary.attributes.food, 0f);
            Assert.Greater(layout.Summary.attributes.production, 0f);

            // Market quality thresholds 30 / 60 / 90
            Assert.AreEqual(MarketQualityTier.Common, CityEconomySystem.EvaluateMarketShelf(15f, 50f).HighestUnlocked);
            Assert.AreEqual(MarketQualityTier.Fine, CityEconomySystem.EvaluateMarketShelf(35f, 50f).HighestUnlocked);
            Assert.AreEqual(MarketQualityTier.Masterwork, CityEconomySystem.EvaluateMarketShelf(65f, 50f).HighestUnlocked);
            Assert.AreEqual(MarketQualityTier.Exquisite, CityEconomySystem.EvaluateMarketShelf(95f, 55f).HighestUnlocked);

            // Ruin keeps slot & RepairAll restores via production ticks
            smith.state = BuildingState.Ruined;
            smith.hp = 0f;
            int queued = CityEconomySystem.RepairAll(layout, Resolve);
            Assert.AreEqual(1, queued);
            Assert.AreEqual(BuildingState.Constructing, smith.state);

            int done = CityEconomySystem.AdvanceProductionTick(layout, Resolve, days: 10f);
            Assert.GreaterOrEqual(done, 1);
            Assert.AreEqual(BuildingState.Intact, smith.state);

            // Governor auto-build places a new building when idle labor & production exist
            layout.Summary.autoBuildPolicy = AutoBuildPolicy.Civic;
            var autoPlaced = CityEconomySystem.TryGovernorAutoBuild(layout, Resolve, out _);
            Assert.IsNotNull(autoPlaced);
        }

        [Test]
        public void LegacyCityData_MigratesCleanly_WithoutLosingTierOrBuildings()
        {
            var legacy = new CityData
            {
                id = "legacy_capital",
                name = "旧都",
                kind = SettlementKind.City,
                garrison = 64,
                cityLayoutMigrated = false
            };
            legacy.buildingLevels[0] = 2; // Farm Lv2
            legacy.buildingLevels[3] = 1; // Market Lv1
            legacy.Ensure();

            Assert.IsTrue(legacy.cityLayoutMigrated);
            Assert.AreEqual(2, legacy.citySummary.cityTier);
            Assert.AreEqual(64, legacy.citySummary.garrisonPool);
            Assert.Greater(legacy.cityChunks.Count, 0);

            var layout = new CityLayoutState(legacy.citySummary, legacy.cityChunks);
            bool hasHq = false, hasFarm = false;
            foreach (var r in layout.EnumerateAll())
            {
                if (r.buildingDefId == "hq_keep") hasHq = true;
                if (r.buildingDefId == "farm_field" && r.level == 2) hasFarm = true;
            }
            Assert.IsTrue(hasHq, "Migrated city must contain HQ keep.");
            Assert.IsTrue(hasFarm, "Migrated city must preserve legacy Farm Lv2.");
        }
    }
}

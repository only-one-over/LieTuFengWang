using System;
using System.Collections.Generic;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.City;
using UnityEngine;

namespace RiverMarch.Tests.EditMode
{
    public sealed class CitySiegeMilestone3Tests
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

        private (CityLayoutState layout, CitySiegeRuntime siege, PlacedBuildingRecord hq, PlacedBuildingRecord barracks, PlacedBuildingRecord tower) MakeTestSiege()
        {
            var s = new CitySummaryData { cityId = "siege_city", cityTier = 2, garrisonPool = 5 };
            s.attributes.loyalty = 65f;
            var layout = new CityLayoutState(s, new List<CityChunkData>());
            layout.EnsureDefaultStarterLayout(Resolve);
            var hq = layout.FindAtCell(0, 0, Resolve);
            var barracks = layout.Place(Resolve("barracks_camp"), -10, -8, 0, Resolve);
            var wallSeg = layout.FindAtCell(8, -20, Resolve);
            Assert.IsTrue(layout.UpgradeWallInPlace(wallSeg.uid, "tower_catapult", Resolve), "Catapult must install directly onto city walls!");
            var tower = wallSeg;
            CityEconomySystem.Recalculate(layout, Resolve);
            var siege = new CitySiegeRuntime(layout, Resolve)
            {
                MaxActiveDefenders = 3,
                ReinforcementInterval = 1.0f
            };
            return (layout, siege, hq, barracks, tower);
        }

        [Test]
        public void DirectCapture_DestroyingHQ_RuinsStructure_And_DropsLoyalty()
        {
            var (layout, siege, hq, _, _) = MakeTestSiege();
            float beforeLoyalty = layout.Summary.attributes.loyalty;
            CityCaptureOutcome captured = CityCaptureOutcome.None;
            siege.OnCityCaptured += o => captured = o;

            siege.DamageBuilding(hq.uid, hq.hp + 100f, FactionId.Shu);

            Assert.AreEqual(CityCaptureOutcome.DirectAssault, captured);
            Assert.AreEqual(BuildingState.Ruined, hq.state);
            Assert.Less(layout.Summary.attributes.loyalty, beforeLoyalty - 25f);

            // Post-battle one-click repair restores the ruined HQ!
            Assert.AreEqual(1, CityEconomySystem.RepairAll(layout, Resolve));
            Assert.GreaterOrEqual(CityEconomySystem.AdvanceProductionTick(layout, Resolve, 10f), 1);
            Assert.AreEqual(BuildingState.Intact, hq.state);
        }

        [Test]
        public void DirectCapture_DrainingGarrisonPool_TriggersVictory()
        {
            var (layout, siege, _, _, _) = MakeTestSiege();
            siege.ReportDefenderCasualties(5, FactionId.Wei);
            Assert.AreEqual(0, layout.Summary.garrisonPool);
            Assert.AreEqual(CityCaptureOutcome.DirectAssault, siege.Outcome);
        }

        [Test]
        public void SurrenderCapture_StarvationOrLowLoyalty_PreservesAllBuildingsIntact()
        {
            var (layout, siege, hq, barracks, tower) = MakeTestSiege();
            bool surrendered = siege.EvaluateSurrenderCondition(starveDaysAdded: 5, moralePressure: 0f, FactionId.Wu);

            Assert.IsTrue(surrendered);
            Assert.AreEqual(CityCaptureOutcome.Surrender, siege.Outcome);
            Assert.AreEqual(BuildingState.Intact, hq.state);
            Assert.AreEqual(BuildingState.Intact, barracks.state);
            Assert.AreEqual(BuildingState.Intact, tower.state);
            Assert.GreaterOrEqual(layout.Summary.attributes.loyalty, 35f);
        }

        [Test]
        public void Reinforcements_RespectScreenCap_And_DestroyedBarracksStopsSpawning()
        {
            var (layout, siege, hq, barracks, _) = MakeTestSiege();
            Assert.AreEqual(2, siege.IntactSpawnerCount); // HQ + Barracks

            // At cap (3 >= 3) -> MUST NOT spawn!
            Assert.IsFalse(siege.TrySpawnReinforcement(5f, activeDefenderCount: 3, out _));

            // Below cap (1 < 3) -> spawns cleanly & decrements garrisonPool
            int beforePool = layout.Summary.garrisonPool;
            Assert.IsTrue(siege.TrySpawnReinforcement(1.2f, activeDefenderCount: 1, out var evt));
            Assert.AreEqual(beforePool - 1, layout.Summary.garrisonPool);
            Assert.IsNotEmpty(evt.SpawnerDefId);

            // Destroy barracks -> immediately removed from intact spawn pool!
            siege.DamageBuilding(barracks.uid, barracks.hp + 100f, FactionId.Wei);
            Assert.AreEqual(BuildingState.Ruined, barracks.state);
            Assert.AreEqual(1, siege.IntactSpawnerCount);

            // Next spawns can ONLY come from HQ
            Assert.IsTrue(siege.TrySpawnReinforcement(1.2f, activeDefenderCount: 1, out var evt2));
            Assert.AreEqual("hq_keep", evt2.SpawnerDefId);
        }

        [Test]
        public void DefenseTower_EnforcesAttackRange_And_IgnoresInnerBlindZone()
        {
            var (_, siege, _, _, tower) = MakeTestSiege();
            // Wall-mounted catapult is at grid (8, -20), footprint 1x1 -> world center (17, 0, -39), range=46, blind=10, reload=31.5s!
            Vector3 towerCenter = new(17f, 0f, -39f);
            var shots = new List<TowerShotEvent>();

            // Inside blind zone (dist 5m < 10m) -> MUST NOT fire
            Assert.AreEqual(0, siege.TickDefenseTowers(1f, new[] { towerCenter + new Vector3(0f, 0f, -5f) }, shots));
            // Outside max range (dist 55m > 46m) -> MUST NOT fire
            Assert.AreEqual(0, siege.TickDefenseTowers(1f, new[] { towerCenter + new Vector3(0f, 0f, -55f) }, shots));
            // Inside valid ring (dist 25m in [10, 46]) -> MUST fire!
            Assert.AreEqual(1, siege.TickDefenseTowers(1f, new[] { towerCenter + new Vector3(0f, 0f, -25f) }, shots));
            Assert.AreEqual(tower.uid, shots[0].TowerUid);
            Assert.Greater(shots[0].Damage, 0f);
            // Respects 2.5x longer reload cooldown (31.5s) immediately after firing!
            Assert.AreEqual(0, siege.TickDefenseTowers(20.0f, new[] { towerCenter + new Vector3(0f, 0f, -25f) }, shots));
            Assert.AreEqual(1, siege.TickDefenseTowers(12.0f, new[] { towerCenter + new Vector3(0f, 0f, -25f) }, shots));
        }

        [Test]
        public void OnlyWallMountedEnginesRemain_And_CatapultReloadIs7_5x()
        {
            Assert.IsNull(Resolve("tower_ballista"), "Non-wall tower_ballista must be completely removed.");
            Assert.IsTrue(Resolve("tower_ballista_wall").isWall, "tower_ballista_wall must be wall-mounted.");
            Assert.AreEqual(31.5f, Resolve("tower_catapult").attackInterval, 0.01f, "Catapult reload must be 31.5s (12.6 * 2.5).");
            Assert.AreEqual(1000f, Resolve("tower_catapult").attackDamage, 0.01f, "Catapult direct hit damage must be 1000.");
            Assert.IsTrue(Resolve("tower_catapult").isWall, "tower_catapult must be wall-mounted.");
            Assert.IsTrue(Resolve("tower_arrow").isWall, "tower_arrow must be wall-mounted.");
            foreach (var kv in _defs)
            {
                if (kv.Value.isDefenseTower)
                    Assert.IsTrue(kv.Value.isWall, $"Non-wall defense engine {kv.Key} must be removed!");
            }
        }

        [Test]
        public void ScalingLadder_SingleFileOnly_OneClimberAtATime()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            // Scaling ladder facing north (+Z) from z=-85 (ground) to z=-79 (wall top at 6.00m)
            BattleTerrainHeight.WallRamps.Add(WallRamp.Create(77, -14f, -82f, 0.9f, 3.0f, 0f, 0f, 6.00f, isSingleFile: true));
            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(78, -14f, -79f, 4.0f, 1.2f, 0f, 6.00f));

            bool aWall = false, aRamp = false;
            Vector3 a = new(-14f, 0f, -84.6f);
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref a, 0.55f, false, ref aWall, ref aRamp, entityId: 101));
            Assert.IsTrue(aRamp);
            Assert.AreEqual(101, BattleTerrainHeight.WallRamps[0].ActiveOccupantId);

            // Second climber MUST be held back outside the bottom entrance while climber 101 occupies the single-file ladder!
            bool bWall = false, bRamp = false;
            Vector3 b = new(-14f, 0f, -84.6f);
            Assert.IsFalse(BattleTerrainHeight.TryStepWallNavigation(ref b, 0.55f, false, ref bWall, ref bRamp, entityId: 202));
            Assert.IsFalse(bRamp);
            Assert.Less(b.z, -85.0f, "Waiting climber must be pushed cleanly outside the ladder entrance.");
            Assert.AreEqual(101, BattleTerrainHeight.WallRamps[0].ActiveOccupantId);

            // Climber 101 reaches wall deck -> clears ladder occupancy!
            a.z = -79f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref a, 0.55f, false, ref aWall, ref aRamp, entityId: 101));
            Assert.IsTrue(aWall);
            Assert.IsFalse(aRamp);
            Assert.AreEqual(0, BattleTerrainHeight.WallRamps[0].ActiveOccupantId);

            // Now climber 202 steps back up to the entrance and claims the ladder!
            b.z = -84.6f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref b, 0.55f, false, ref bWall, ref bRamp, entityId: 202));
            Assert.IsTrue(bRamp);
            Assert.AreEqual(202, BattleTerrainHeight.WallRamps[0].ActiveOccupantId);

            // Releasing on death also frees the ladder!
            BattleTerrainHeight.ReleaseSingleFileRamp(202);
            Assert.AreEqual(0, BattleTerrainHeight.WallRamps[0].ActiveOccupantId);

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        [Test]
        public void BuildingBoxes_BlockRectangularCorners_And_LadderClimbSpeedOverrides()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            // 4x4 HQ keep (8m x 8m) -> halfX=3.6, halfZ=3.6 at (0, 0)
            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(42, 0f, 0f, 3.6f, 3.6f, 0f));

            // Corner (3.2, 0, 3.2) used to slip right through a 2.88m circular obstacle!
            Vector3 corner = new(3.2f, 0f, 3.2f);
            BattleTerrainHeight.ConstrainObstacles(ref corner, 0.55f, isAttacker: true, onWallOrRamp: false);
            Assert.GreaterOrEqual(Mathf.Max(Mathf.Abs(corner.x), Mathf.Abs(corner.z)), 4.10f, "Rectangular BuildingBox must block corner clipping!");

            // Destroying the building removes its BuildingBox cleanly!
            BattleTerrainHeight.RemoveWallOwner(42);
            Vector3 cleared = new(3.2f, 0f, 3.2f);
            BattleTerrainHeight.ConstrainObstacles(ref cleared, 0.55f, isAttacker: true, onWallOrRamp: false);
            Assert.AreEqual(3.2f, cleared.x, 0.01f);

            // Steep scaling ladder reports slow climb speed & IsLadderOccupiedByOther accurately
            BattleTerrainHeight.WallRamps.Add(WallRamp.Create(-903, -20f, -80.6f, 0.50f, 1.60f, 0f, 0f, 6.00f, isSingleFile: true, climbSpeed: 1.15f));
            float spd = BattleTerrainHeight.GetRampClimbSpeed(new Vector3(-20f, 0f, -81.8f), out bool isLad, out Vector3 fwd);
            Assert.IsTrue(isLad);
            Assert.AreEqual(1.15f, spd, 0.01f);
            Assert.Greater(fwd.z, 0.9f);

            // ClosestPoint surface distance stops units at HQ outer face instead of center!
            var hqBox = WallBox.Create(100, 0f, 0f, 4.3f, 4.3f, 0f);
            Assert.AreEqual(1.2f, BattleTerrainHeight.DistanceToBoxXZ(hqBox, new Vector3(0f, 0f, -5.5f)), 0.01f);
            Assert.AreEqual(0f, BattleTerrainHeight.DistanceToBoxXZ(hqBox, new Vector3(0f, 0f, -2.0f)), 0.01f);

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        [Test]
        public void DockedLadder_ReplacesClimberAndReleasesQueueWhenDestroyed()
        {
            var allocator = new SiegeRoleAllocator();
            var units = new List<SiegeRoleAllocator.UnitSnapshot>();
            for (int i = 0; i < 8; i++)
                units.Add(new() { UnitId = i, Alive = true, Position = new Vector3(0, 0, -84 - i) });
            var ladder = new SiegeRoleAllocator.EngineSlotState
            {
                Kind = "ladder", EngineId = -903, Docked = true, HasRamp = true,
                RampBase = new Vector3(0, 0, -82)
            };
            var engines = new[] { ladder };
            allocator.Tick(units, engines, -79, false, false, true);
            Assert.AreEqual(SiegeRole.ClimbQueue, allocator.Assignments[0].Role);
            Assert.Greater(allocator.Assignments[0].TargetWorldPos.z, -82);
            Assert.Less(allocator.Assignments[1].TargetWorldPos.z, -82);
            var leader = units[0];
            leader.IsOnWall = true;
            units[0] = leader;
            allocator.Tick(units, engines, -79, false, false, true);
            Assert.IsFalse(allocator.Assignments.ContainsKey(0));
            Assert.AreEqual(0, allocator.Assignments[1].SlotIndex);
            Assert.AreEqual(3, allocator.ReserveCount);
            engines[0].Destroyed = true;
            allocator.Tick(units, engines, -79, false, false, false);
            Assert.AreEqual(7, allocator.ReserveCount);
        }

        [Test]
        public void ArcherSupport_WaitsForFootholdThenClearsTheGateLane()
        {
            var allocator = new SiegeRoleAllocator();
            var units = new List<SiegeRoleAllocator.UnitSnapshot>();
            Vector3 gate = new(0, 0, -79);
            for (int i = 0; i < 5; i++)
                units.Add(new() { UnitId = i, Alive = true, Position = gate - Vector3.forward * 20, IsArcher = i == 4 });
            var openings = new[] { new SiegeRoleAllocator.BreachPoint { BreachId = 2, WorldPos = gate, IsGate = true } };
            void Step() => allocator.Tick(units, Array.Empty<SiegeRoleAllocator.EngineSlotState>(), -79, true, false, false, breaches: openings);
            Step();
            Assert.Less(allocator.Assignments[4].TargetWorldPos.z, gate.z);
            for (int i = 0; i < 4; i++)
                units[i] = new() { UnitId = i, Alive = true, Position = gate + Vector3.forward * 10 };
            Step();
            Assert.Greater(allocator.Assignments[4].TargetWorldPos.z, gate.z);
            units[4] = new() { UnitId = 4, Alive = true, IsArcher = true, Position = gate + Vector3.forward * 4 };
            Step();
            Assert.GreaterOrEqual(Mathf.Abs(allocator.Assignments[4].TargetWorldPos.x), 5f);
            allocator.Reset();
            Step();
            Assert.Less(allocator.Assignments[4].TargetWorldPos.z, gate.z);
        }

        [Test]
        public void ArcherSupport_CrossesInnerGateOnlyAfterSecondFoothold()
        {
            var alloc = new SiegeRoleAllocator();
            Vector3 outer = new(0, 0, -79), inner = new(0, 0, -39);
            var units = new SiegeRoleAllocator.UnitSnapshot[5];
            for (int i = 0; i < units.Length; i++)
                units[i] = new() { UnitId = i, Alive = true, Position = outer - Vector3.forward * 6, IsArcher = i == 4 };
            var breaches = new[] { new SiegeRoleAllocator.BreachPoint { BreachId = 11, WorldPos = outer, IsGate = true } };
            void Tick(bool open) => alloc.Tick(units, Array.Empty<SiegeRoleAllocator.EngineSlotState>(),
                outer.z, true, false, false, breaches: breaches, innerGate: inner, innerOpen: open);
            Tick(false);
            for (int i = 0; i < units.Length; i++) units[i].Position = inner - Vector3.forward * 18;
            Tick(false);
            Assert.Less(alloc.Assignments[4].TargetWorldPos.z, inner.z);
            Tick(true);
            Assert.Less(alloc.Assignments[4].TargetWorldPos.z, inner.z);
            for (int i = 0; i < 4; i++) units[i].Position = inner + Vector3.forward * 7;
            Tick(true);
            Assert.Greater(alloc.Assignments[4].TargetWorldPos.z, inner.z);
            units[0].Alive = false;
            Tick(true);
            Assert.Greater(alloc.Assignments[4].TargetWorldPos.z, inner.z);
        }

        [Test]
        public void Rammer_RecoversOperatorsFromInsideAssaultAfterOuterBreach()
        {
            var alloc = new SiegeRoleAllocator();
            Vector3 gate = new(0, 0, -79);
            var units = new SiegeRoleAllocator.UnitSnapshot[10];
            for (int i = 0; i < units.Length; i++)
                units[i] = new() { UnitId = i, Alive = true, Position = gate - Vector3.forward * 5 };
            var openings = new[] { new SiegeRoleAllocator.BreachPoint { BreachId = 12, WorldPos = gate, IsGate = true } };
            void Tick(params SiegeRoleAllocator.EngineSlotState[] engines) =>
                alloc.Tick(units, engines, gate.z, true, false, false, breaches: openings);
            Tick();
            for (int i = 0; i < units.Length; i++) units[i].Position = gate + Vector3.forward * 12;
            Tick();
            Assert.AreEqual(10, alloc.InsideAssaultCount);
            var ram = new SiegeRoleAllocator.EngineSlotState { EngineId = -901, Kind = "rammer",
                WorldPos = units[0].Position, Rotation = Quaternion.identity };
            Tick(ram);
            Assert.AreEqual(4, alloc.InsideAssaultCount);
            Assert.AreEqual(6, new HashSet<int>(alloc.RammerInner).Count);
            int dead = alloc.RammerInner[0];
            units[dead].Alive = false;
            Tick(ram);
            Assert.AreEqual(3, alloc.InsideAssaultCount);
            Assert.IsFalse(alloc.Assignments.ContainsKey(dead));
            Assert.AreEqual(9, alloc.Assignments.Count);
        }

        [Test]
        public void DismountedAssault_HandsOffToBreachWithoutEngines()
        {
            var allocator = new SiegeRoleAllocator();
            var units = new List<SiegeRoleAllocator.UnitSnapshot>();
            for (int i = 0; i < 20; i++)
                units.Add(new() { UnitId = i, Alive = true, Position = new Vector3(0, 0, -90 - i) });
            var engines = Array.Empty<SiegeRoleAllocator.EngineSlotState>();
            Vector3 gate = new(0, 0, -79);
            allocator.Tick(units, engines, -79, false, false, false, footAssaultPoint: gate);
            Assert.AreEqual(8, allocator.ReserveCount);
            Assert.AreEqual(SiegeRole.GateAssault, allocator.Assignments[0].Role);
            var opening = new SiegeRoleAllocator.BreachPoint { BreachId = 1, WorldPos = gate, IsGate = true };
            allocator.Tick(units, engines, -79, true, false, false, breaches: new[] { opening });
            Assert.AreEqual(20, allocator.ActiveStormerCount);
            Assert.AreNotEqual(allocator.Assignments[0].TargetWorldPos.x, allocator.Assignments[1].TargetWorldPos.x);
        }

        [Test]
        public void SiegeRoleAllocator_DualRing12_AutoReplace_And_ReserveRelease()
        {
            var alloc = new SiegeRoleAllocator();
            var engines = new List<SiegeRoleAllocator.EngineSlotState>
            {
                new() { EngineId = -901, Kind = "rammer", WorldPos = new Vector3(0f, 0f, -92f), Rotation = Quaternion.identity },
                new() { EngineId = -902, Kind = "siege_tower", WorldPos = new Vector3(20f, 0f, -92f), Rotation = Quaternion.identity },
                new() { EngineId = -903, Kind = "ladder", WorldPos = new Vector3(-20f, 0f, -90f), Rotation = Quaternion.identity }
            };

            // 32 allied infantry + 6 archers
            var allies = new List<SiegeRoleAllocator.UnitSnapshot>();
            for (int i = 0; i < 32; i++)
                allies.Add(new SiegeRoleAllocator.UnitSnapshot { UnitId = i, Position = new Vector3((i % 6 - 2.5f) * 1.4f, 0f, -92f - (i / 6) * 1.4f), Alive = true });
            for (int i = 32; i < 38; i++)
                allies.Add(new SiegeRoleAllocator.UnitSnapshot { UnitId = i, Position = new Vector3((i - 35) * 4f, 0f, -108f), Alive = true, IsArcher = true });

            alloc.Tick(allies, engines, -79f, false, false, false);

            // Tier 1: Dual-ring 6 inner + 6 outer
            int innerCount = 0, outerCount = 0;
            for (int i = 0; i < 6; i++) if (alloc.RammerInner[i] != -1) innerCount++;
            for (int i = 0; i < 6; i++) if (alloc.RammerOuter[i] != -1) outerCount++;
            Assert.AreEqual(6, innerCount, "Rammer must fill all 6 inner operator slots.");
            Assert.AreEqual(6, outerCount, "Rammer must fill all 6 outer escort slots.");

            // Linear N=0..6 scaling
            Assert.AreEqual(0f, SiegeRoleAllocator.ComputeRammerSpeedFactor(0), 0.001f);
            Assert.AreEqual(0.5f, SiegeRoleAllocator.ComputeRammerSpeedFactor(3), 0.001f);
            Assert.AreEqual(1.0f, SiegeRoleAllocator.ComputeRammerSpeedFactor(6), 0.001f);
            Assert.AreEqual(0f, SiegeRoleAllocator.ComputeRammerSlamDamage(0), 0.001f);
            Assert.AreEqual(SiegeRoleAllocator.MaxRammerSlamDamage, SiegeRoleAllocator.ComputeRammerSlamDamage(6), 0.01f);

            // Tier 3: Archers NEVER push engines
            for (int i = 32; i < 38; i++)
                Assert.AreEqual(SiegeRole.ArcherSupport, alloc.Assignments[i].Role);
            // Tier 4: Remaining infantry wait in ReserveBlock (32 - 12 rammer - 6 tower - 4 ladder = 10)
            Assert.AreEqual(10, alloc.ReserveCount);
            Assert.IsFalse(alloc.ReserveReleased);

            // Kill inner operator #0 -> auto-replaced from outer ring!
            int fallenId = alloc.RammerInner[0];
            var uDead = allies[fallenId]; uDead.Alive = false; allies[fallenId] = uDead;
            var prevOuter = new HashSet<int>(alloc.RammerOuter);
            alloc.Tick(allies, engines, -79f, false, false, false);
            Assert.AreNotEqual(-1, alloc.RammerInner[0], "Vacant inner slot must auto-promote an outer escort.");
            Assert.IsTrue(prevOuter.Contains(alloc.RammerInner[0]), "Replacement MUST come from outer escort ring!");

            // Docking a tower or ladder releases ReserveBlock!
            alloc.Tick(allies, engines, -79f, false, false, anyTowerOrLadderDocked: true);
            Assert.IsTrue(alloc.ReserveReleased, "ReserveBlock MUST release once a tower/ladder docks!");

            // Verify Band 2 (Archers: 20~28m) and Band 3 (ReserveBlock: 32~48m) strictly separated from wall (-79f)!
            for (int i = 32; i < 38; i++)
            {
                float dWall = -79f - alloc.Assignments[i].TargetWorldPos.z;
                Assert.IsTrue(dWall >= 20f && dWall <= 28f, $"Archer must stand in Band 2 (20~28m), got {dWall:F1}m");
            }
            // Add 180 more infantry and verify wave-gated breach funneling caps at 50 stormers/breach!
            for (int i = 38; i < 218; i++)
                allies.Add(new SiegeRoleAllocator.UnitSnapshot { UnitId = i, Position = new Vector3((i % 14 - 6.5f) * 1.5f, 0f, -116f - (i / 14) * 1.2f), Alive = true });
            var breaches = new List<SiegeRoleAllocator.BreachPoint>
            {
                new() { BreachId = 500, WorldPos = new Vector3(0f, 0f, -79f), IsGate = true }
            };
            alloc.Tick(allies, engines, -79f, true, false, false, false, breaches);
            Assert.AreEqual(SiegeRoleAllocator.MaxStormersPerBreach, alloc.ActiveStormerCount, "Only 50 stormers may rush a single breach at once!");
            Assert.Greater(alloc.ReserveCount, 100, "Remaining infantry must wait cleanly in Band 3 ReserveBlocks!");
            foreach (var kv in alloc.Assignments)
            {
                if (kv.Value.Role == SiegeRole.ReserveBlock)
                {
                    float dWall = -79f - kv.Value.TargetWorldPos.z;
                    Assert.IsTrue(dWall >= 32f && dWall <= 48f, $"Reserve infantry must wait in Band 3 (32~48m), got {dWall:F1}m");
                }
            }
            // Move 10 active stormers >= 8m past breach (-70f) -> promoted to InsideAssault & 10 replacements pulled from Reserve!
            int moved = 0;
            foreach (var kv in new List<KeyValuePair<int, SiegeRoleAllocator.Assignment>>(alloc.Assignments))
            {
                if (kv.Value.Role == SiegeRole.BreachStormer && moved < 10)
                {
                    var snap = allies[kv.Key]; snap.Position = new Vector3(0f, 0f, -70f); allies[kv.Key] = snap;
                    moved++;
                }
            }
            alloc.Tick(allies, engines, -79f, true, false, false, false, breaches);
            Assert.AreEqual(10, alloc.InsideAssaultCount, "Stormers clearing >= 8m past breach must promote to InsideAssault.");
            Assert.AreEqual(SiegeRoleAllocator.MaxStormersPerBreach, alloc.ActiveStormerCount, "Quota must immediately refill to 50 stormers!");
        }

        [Test]
        public void WallObb_BlocksWalls_LeavesGateArchOpen_Slides_And_GuidesThroughGate()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            // South E-W wall at z=-40 with a 4.0m twin-tower gate opening at x in (-2, +2)
            float yaw90 = 90f * Mathf.Deg2Rad;
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(1, -10f, -40f, 1.04f, 5.2f, yaw90)); // left wall x in [-15.2, -4.8]
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(2, -3.4f, -40f, 1.6f, 1.4f, yaw90)); // left gate tower x in [-4.8, -2.0]
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(3,  3.4f, -40f, 1.6f, 1.4f, yaw90)); // right gate tower x in [+2.0, +4.8]
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(4,  10f, -40f, 1.04f, 5.2f, yaw90)); // right wall
            BattleTerrainHeight.GateCenters.Add(new Vector3(0f, 0f, -40f));

            // 1. Solid wall pushes unit outside cleanly (cannot penetrate!)
            Vector3 pWall = new(-10f, 0f, -40.2f);
            BattleTerrainHeight.ResolveWallBoxes(ref pWall, 0.55f);
            Assert.LessOrEqual(pWall.z, -41.04f - 0.50f, "Unit must be pushed south out of solid wall.");

            // 2. Left gate tower independently blocks unit approaching from South (and slides outside!)
            Vector3 pTower = new(-3.4f, 0f, -41.4f);
            BattleTerrainHeight.ResolveWallBoxes(ref pTower, 0.55f);
            Assert.LessOrEqual(pTower.z, -40f - 1.6f - 0.50f, "Flanking gate tower must independently block units approaching from outside.");

            // 3. Center 4.0m archway is wide open for cavalry & infantry!
            Vector3 pArch = new(0f, 0f, -40f);
            BattleTerrainHeight.ResolveWallBoxes(ref pArch, 0.55f);
            Assert.AreEqual(0f, pArch.x, 0.001f);
            Assert.AreEqual(-40f, pArch.z, 0.001f);

            // 4. Cross-wall targeting guides unit toward nearest gate_main instead of headbutting wall!
            Vector3 guided = BattleTerrainHeight.GuideAroundCityWalls(new Vector3(-10f, 0f, -50f), new Vector3(-10f, 0f, 0f));
            Assert.AreEqual(0f, guided.x, 0.05f);
            Assert.AreEqual(-40f, guided.z, 0.05f);

            // 5. Closed iron portcullis blocks attackers only; defenders pass cleanly!
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(-2, 0f, -40f, 0.45f, 2.0f, yaw90, blocksOnlyAttacker: true));
            Vector3 attacker = new(0f, 0f, -40.2f);
            BattleTerrainHeight.ResolveWallBoxes(ref attacker, 0.55f, isAttacker: true);
            Assert.LessOrEqual(attacker.z, -40.45f - 0.50f, "Closed portcullis must block attackers.");
            Vector3 defender = new(0f, 0f, -40.2f);
            BattleTerrainHeight.ResolveWallBoxes(ref defender, 0.55f, isAttacker: false);
            Assert.AreEqual(-40.2f, defender.z, 0.001f, "Closed portcullis must let defenders pass.");

            // 6. Destroyed wall gap registered into GateCenters routes cross-wall targeting through the closer breach!
            BattleTerrainHeight.GateCenters.Add(new Vector3(-10f, 0f, -40f));
            Vector3 breachGuided = BattleTerrainHeight.GuideAroundCityWalls(new Vector3(-10f, 0f, -50f), new Vector3(-10f, 0f, 0f));
            Assert.AreEqual(-10f, breachGuided.x, 0.05f);
            Assert.AreEqual(-40f, breachGuided.z, 0.05f);

            // 7. Arbitrary 37-deg rotated 2D OBB pushes outward accurately
            BattleTerrainHeight.WallBoxes.Clear();
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(9, 0f, 0f, 1.0f, 4.0f, 37f * Mathf.Deg2Rad));
            Vector3 pRot = new(0.2f, 0f, 0.1f);
            BattleTerrainHeight.ResolveWallBoxes(ref pRot, 0.55f);
            Assert.Greater(new Vector2(pRot.x, pRot.z).magnitude, 1.0f, "Rotated 2D OBB must push embedded unit outside.");
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        [Test]
        public void HardenedCityHp_And_CavalryDisablesBlindChargeInsideWalls()
        {
            Assert.GreaterOrEqual(Resolve("wall_stone").maxHp, 1800f);
            Assert.GreaterOrEqual(Resolve("gate_main").maxHp, 2200f);
            Assert.GreaterOrEqual(Resolve("hq_keep").maxHp, 4500f);
            Assert.GreaterOrEqual(Resolve("tower_arrow").maxHp, 1400f);
            Assert.GreaterOrEqual(Resolve("barracks_camp").maxHp, 1600f);

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(10, 0f, -40f, 1f, 4f, 90f * Mathf.Deg2Rad));
            var mount = new MountKinematics();
            Vector3 pos = new(0f, 0f, -50f);
            bool usedOpenCharge = mount.RunAiCharge(ref pos, new Vector3(0f, 0f, 0f), true, 6f, Vector2.zero, 0f, 1f, 0.02f, 1f, out _);
            Assert.IsFalse(usedOpenCharge, "Cavalry MUST drop out of open-field cycle-charge when city WallBoxes exist.");
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        [Test]
        public void WalkableWalls_StairsClimbDescend_And_CavalryForbidden()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            float yaw90 = 90f * Mathf.Deg2Rad;
            float yaw180 = 180f * Mathf.Deg2Rad;
            // South wall at z=-79 (spans [-80, -78]), deck at 5.25m
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(1, -27f, -79f, 1.04f, 5.2f, yaw90));
            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(1, -27f, -79f, 5.2f, 1.12f, 0f, 5.25f));
            // Stone stair rotated 180 deg: center z=-75, bottom z=-72 (courtyard), top z=-78 (wall face!)
            BattleTerrainHeight.WallRamps.Add(WallRamp.Create(2, -27f, -75f, 1.0f, 3.0f, yaw180, 0f, 5.25f));

            // 1. Cavalry STRICTLY forbidden from stairs & wall decks
            Vector3 cav = new(-27f, 0f, -75f);
            bool cWall = false, cRamp = false;
            Assert.IsFalse(BattleTerrainHeight.TryStepWallNavigation(ref cav, 0.55f, isMounted: true, ref cWall, ref cRamp));
            Assert.IsFalse(cWall);
            Assert.IsFalse(cRamp);

            // 2. Bare y >= 1.2m on ground unit MUST NOT bypass ground WallBox!
            Vector3 airborne = new(-27f, 2.5f, -79.2f);
            bool aWall = false, aRamp = false;
            Assert.IsFalse(BattleTerrainHeight.TryStepWallNavigation(ref airborne, 0.55f, isMounted: false, ref aWall, ref aRamp));
            BattleTerrainHeight.ConstrainObstacles(ref airborne, 0.55f, isAttacker: true, onWallOrRamp: aWall || aRamp);
            Assert.LessOrEqual(airborne.z, -80f, "Airborne ground unit MUST still be blocked by WallBox (no bare y >= 1.2m bypass!).");

            // 3. Infantry walks UP ramp from courtyard (-72) -> mid (-75) -> top (-77.8) -> onto WallDeck (-79)
            bool onWall = false, onRamp = false;
            Vector3 u = new(-27f, 0f, -72.2f);
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp));
            Assert.IsTrue(onRamp);

            u.z = -75f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp));
            Assert.AreEqual(2.625f, u.y, 0.08f, "Halfway up 5.25m stairs should be ~2.625m.");

            u.z = -77.8f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp));
            Assert.IsTrue(onWall);

            u.z = -79f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp));
            Assert.IsTrue(onWall);
            Assert.IsFalse(onRamp);
            Assert.AreEqual(5.25f, u.y, 0.01f);

            // 4. Infantry walks DOWN ramp (-77 -> -72 -> -71) -> clears flags & resumes ground WallBox blocking!
            u.z = -77f; BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp);
            u.z = -72.1f; BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp);
            u.z = -71.0f;
            Assert.IsFalse(BattleTerrainHeight.TryStepWallNavigation(ref u, 0.55f, false, ref onWall, ref onRamp));
            Assert.IsFalse(onWall);
            Assert.IsFalse(onRamp);

            // 5. Nearest stair bottom routing check (Constraint #4)
            Assert.IsTrue(BattleTerrainHeight.FindNearestWallRampBottom(new Vector3(-20f, 0f, -65f), out Vector3 bot));
            Assert.AreEqual(-27f, bot.x, 0.05f);
            Assert.AreEqual(-72f, bot.z, 0.05f);

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        [Test]
        public void WalkableWalls_GateBridgeContinuous_KnockbackClamped_And_RuinDrops()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            float yaw90 = 90f * Mathf.Deg2Rad;
            // Left wall + continuous twin-tower gatehouse bridge + right wall, ALL flush at 5.25m!
            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(1, -10f, -79f, 5.2f, 1.12f, 0f, 5.25f));
            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(2, 0f, -79f, 1.25f, 5.05f, yaw90, 5.25f));
            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(3, 10f, -79f, 5.2f, 1.12f, 0f, 5.25f));

            bool onWall = true, onRamp = false;
            foreach (float tx in new[] { -12f, -6f, -4.5f, 0f, 4.5f, 6f, 12f })
            {
                Vector3 p = new(tx, 5.25f, -79f);
                Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref p, 0.55f, false, ref onWall, ref onRamp), $"Gap found on wall/gate deck at x={tx}!");
                Assert.AreEqual(5.25f, p.y, 0.01f);
            }

            // Knockback outside south parapet edge (-79 -> -80.9) MUST clamp strictly inside WallDeck edge!
            Vector3 knocked = new(-10f, 5.25f, -80.9f);
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref knocked, 0.55f, false, ref onWall, ref onRamp));
            Assert.GreaterOrEqual(knocked.z, -80.12f, "Knockback must clamp strictly inside WallDeck bounds!");
            Assert.IsTrue(onWall);

            // Destroy left wall (uid=1) -> unit standing far on ruined left wall loses support & drops safely!
            BattleTerrainHeight.RemoveWallOwner(1);
            Vector3 dropPos = new(-12f, 5.25f, -79f);
            Assert.IsFalse(BattleTerrainHeight.IsPointSupportedByWall(dropPos));
            Assert.IsFalse(BattleTerrainHeight.TryStepWallNavigation(ref dropPos, 0.55f, false, ref onWall, ref onRamp));
            Assert.IsFalse(onWall);

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }
    }
}

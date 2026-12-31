using FlowFieldAI;
using Nebukam.ORCA;
using NUnit.Framework;
using RiverMarch.Battle;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace RiverMarch.Tests.EditMode
{
    public sealed class NavigationOrcaFlowFieldTests
    {
        [SetUp]
        public void SetUp()
        {
            BattleTerrainHeight.SetActiveField(Campaign.BattleFieldKind.Court, true);
        }

        [TearDown]
        public void TearDown()
        {
            BattleTerrainHeight.SetActiveField(Campaign.BattleFieldKind.Bridge, false);
        }

        [Test]
        public void OrcaSimulation_UsesXZPlane_AndAvoidsHeadOnOverlap()
        {
            using var sim = new ORCASimulation(AxisPair.XZ, 8);
            Assert.AreEqual(AxisPair.XZ, sim.plane);

            AgentSettings st = new()
            {
                radius = 0.56f,
                radiusObst = 0.52f,
                height = 1.8f,
                maxSpeed = 5.0f,
                maxNeighbors = 10,
                neighborDist = 6.0f,
                timeHorizon = 1.5f,
                timeHorizonObst = 0.8f,
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                layerIgnore = SoldierCrowdManager.LayerWallTop,
                navigationEnabled = true,
                collisionEnabled = true
            };

            AgentId a = sim.AddAgent(new float3(-6f, 0f, 0.05f), st);
            AgentId b = sim.AddAgent(new float3(6f, 0f, -0.05f), st);
            sim.SetPrefVelocity(a, new float3(3.5f, 0f, 0f));
            sim.SetPrefVelocity(b, new float3(-3.5f, 0f, 0f));

            float minDist = float.MaxValue;
            for (int f = 0; f < 220; f++)
            {
                sim.Run(1f / 60f);
                float3 pa = sim.GetPosition(a);
                float3 pb = sim.GetPosition(b);
                Assert.AreEqual(0f, pa.y, 0.001f, "XZ plane must never modify Y elevation.");
                float d = math.length(pa - pb);
                if (d < minDist) minDist = d;
            }

            Assert.Greater(minDist, 0.95f, $"Agents overlapped during head-on pass: minDist={minDist:F3}");
            Assert.Greater(sim.GetPosition(a).x, 2f, "Agent A failed to pass past center.");
            Assert.Less(sim.GetPosition(b).x, -2f, "Agent B failed to pass past center.");
        }

        [Test]
        public void OrcaLayerIsolation_WallTopAndGround_DoNotRepel()
        {
            using var sim = new ORCASimulation(AxisPair.XZ, 4);
            AgentSettings ground = new()
            {
                radius = 0.6f,
                radiusObst = 0.5f,
                height = 1.8f,
                maxSpeed = 5f,
                maxNeighbors = 10,
                neighborDist = 6f,
                timeHorizon = 1.5f,
                timeHorizonObst = 0.8f,
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                layerIgnore = SoldierCrowdManager.LayerWallTop,
                navigationEnabled = true,
                collisionEnabled = true
            };
            AgentSettings wallTop = ground;
            wallTop.layerOccupation = SoldierCrowdManager.LayerWallTop;
            wallTop.layerIgnore = SoldierCrowdManager.LayerGroundAlly | SoldierCrowdManager.LayerGroundEnemy;

            AgentId g = sim.AddAgent(new float3(0f, 0f, 0f), ground);
            AgentId w = sim.AddAgent(new float3(0f, 6f, 0f), wallTop);
            sim.SetPrefVelocity(g, new float3(2.5f, 0f, 0f));
            sim.SetPrefVelocity(w, new float3(-2.5f, 0f, 0f));

            sim.Run(1f / 60f);
            Assert.AreEqual(0f, sim.GetVelocity(g).z, 0.001f, "Ground unit must not veer for WallTop unit.");
            Assert.AreEqual(0f, sim.GetVelocity(w).z, 0.001f, "WallTop unit must not veer for Ground unit.");
        }

        [Test]
        public void OrcaStaticObstacle_CcwWinding_KeepsAgentOutsideWall()
        {
            using var sim = new ORCASimulation(AxisPair.XZ, 4);
            WallBox wall = WallBox.Create(101, 0f, 0f, 6.0f, 2.0f, yawRad: 0f);
            var quad = new float3[4];
            SoldierCrowdManager.FillObbCcwXZ(in wall, quad);

            ObstacleSettings obst = new()
            {
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                collisionEnabled = true,
                thickness = 0f,
                baseline = -0.5f,
                height = 3.5f,
                edge = false
            };
            sim.AddObstacle(quad, obst, isDynamic: false);

            AgentSettings st = new()
            {
                radius = 0.56f,
                radiusObst = 0.54f,
                height = 1.8f,
                maxSpeed = 5f,
                maxNeighbors = 10,
                neighborDist = 6f,
                timeHorizon = 1.2f,
                timeHorizonObst = 0.8f,
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                layerIgnore = ORCALayer.NONE,
                navigationEnabled = true,
                collisionEnabled = true
            };
            AgentId a = sim.AddAgent(new float3(0.5f, 0f, -6.0f), st);
            sim.SetPrefVelocity(a, new float3(0f, 0f, 3.5f));

            for (int f = 0; f < 180; f++)
            {
                sim.Run(1f / 60f);
                float3 p = sim.GetPosition(a);
                bool insideSolid = math.abs(p.x) < wall.HalfX - 0.05f && math.abs(p.z) < wall.HalfZ - 0.05f;
                Assert.IsFalse(insideSolid, $"Agent entered CCW solid wall at frame {f}: {p}");
            }
        }

        [Test]
        public void OrcaRammerAgent_PartsAlliedInfantry_WhileIgnoringWallTop()
        {
            using var sim = new ORCASimulation(AxisPair.XZ, 8);
            AgentSettings ramSt = new()
            {
                radius = 3.25f,
                radiusObst = 3.25f,
                height = 2.8f,
                maxSpeed = 6f,
                maxNeighbors = 0,
                neighborDist = 0f,
                timeHorizon = 0.8f,
                timeHorizonObst = 0.8f,
                layerOccupation = SoldierCrowdManager.LayerRammerHull,
                layerIgnore = SoldierCrowdManager.LayerWallTop | SoldierCrowdManager.LayerRammerCrew,
                navigationEnabled = false,
                collisionEnabled = true
            };
            AgentId ram = sim.AddAgent(new float3(0f, 0f, -5f), ramSt);
            sim.SetVelocity(ram, new float3(0f, 0f, 2.5f));

            AgentSettings allySt = new()
            {
                radius = 0.56f,
                radiusObst = 0.52f,
                height = 1.8f,
                maxSpeed = 5f,
                maxNeighbors = 10,
                neighborDist = 6f,
                timeHorizon = 1.5f,
                timeHorizonObst = 0.8f,
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                layerIgnore = SoldierCrowdManager.LayerWallTop,
                navigationEnabled = true,
                collisionEnabled = true
            };
            AgentId ally = sim.AddAgent(new float3(0.4f, 0f, 0.5f), allySt);
            sim.SetPrefVelocity(ally, new float3(0f, 0f, 0f));

            for (int f = 0; f < 100; f++)
            {
                float3 rp = sim.GetPosition(ram);
                sim.SetPosition(ram, rp + new float3(0f, 0f, 2.5f / 60f));
                sim.SetVelocity(ram, new float3(0f, 0f, 2.5f));
                sim.Run(1f / 60f);
            }

            float3 ap = sim.GetPosition(ally);
            Assert.Greater(math.abs(ap.x), 1.0f, $"Allied soldier should have parted sideways for Rammer hull, got x={ap.x:F2}");
        }

        [Test]
        public void BattleFlowField_RasterizeLeavesTwinTowerGateOpen_AndMarksHqPerimeter()
        {
            // Simulate twin-tower gatehouse along south wall (z = -24m, 5.40m open archway between x=-2.7 and x=+2.7)
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(1, -4.50f, -24f, 1.80f, 2.00f, 0f));
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(2,  4.50f, -24f, 1.80f, 2.00f, 0f));
            // HQ keep box at origin (8.32 x 10.97)
            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(99, 0f, 0f, 4.16f, 5.49f, 0f));

            using var costs = new NativeArray<float>(BattleFlowField.CellCount, Allocator.Temp);
            BattleFlowField.RasterizeField(costs, Vector3.zero, 4.16f, 5.49f, isAttacker: true);

            // Check open archway center at (0, -24) is walkable FreeCell!
            Assert.IsTrue(BattleFlowField.WorldToCell(0f, -24f, out int gx, out int gz));
            Assert.AreEqual(NativeFlowField.FreeCell, costs[BattleFlowField.Flatten(gx, gz)], "Gate archway center must stay free.");

            // Check HQ interior (0, 0) & (3, 0) are blocked ObstacleCell, while immediate outer collar (5.0, 0) is target 1.0f!
            Assert.IsTrue(BattleFlowField.WorldToCell(0f, 0f, out int hx, out int hz));
            Assert.AreEqual(NativeFlowField.ObstacleCell, costs[BattleFlowField.Flatten(hx, hz)], "HQ interior must be blocked.");
            Assert.IsTrue(BattleFlowField.WorldToCell(5.0f, 0f, out int tx, out int tz));
            Assert.AreEqual(1.0f, costs[BattleFlowField.Flatten(tx, tz)], 0.001f, "HQ perimeter collar must be target cost 1.0f.");
        }

        [Test]
        public void SiegeRoleAllocator_PersistentCorpsSlots_FrontRowDrafting_AndDedicatedCrew()
        {
            var alloc = new SiegeRoleAllocator();
            var allies = new System.Collections.Generic.List<SiegeRoleAllocator.UnitSnapshot>();
            for (int i = 0; i < 300; i++)
            {
                allies.Add(new SiegeRoleAllocator.UnitSnapshot
                {
                    UnitId = i,
                    Position = new Vector3((i % 20 - 10) * 1.5f, 0f, -120f - (i / 20) * 1.5f),
                    Alive = true,
                    IsArcher = i >= 260,
                    DedicatedEngineId = i < 3 ? -901 : (i < 6 ? -902 : 0)
                });
            }
            var engines = new System.Collections.Generic.List<SiegeRoleAllocator.EngineSlotState>
            {
                new() { EngineId = -901, Kind = "rammer", WorldPos = new Vector3(0f, 0f, -93f), Rotation = Quaternion.identity },
                new() { EngineId = -902, Kind = "siege_tower", WorldPos = new Vector3(20f, 0f, -93f), Rotation = Quaternion.identity }
            };

            alloc.Tick(allies, engines, -79f, false, false, false);
            Assert.GreaterOrEqual(alloc.ReserveCorpsCount, 3, "Large reserve must organize into >= 3 distinct battalions.");

            // Rammer (-901) must NOT steal Siege Tower (-902)'s dedicated crew (3,4,5)
            for (int s = 0; s < SiegeRoleAllocator.RammerInnerSlots; s++)
            {
                int uid = alloc.RammerInner[s];
                Assert.IsFalse(uid is 3 or 4 or 5, $"Rammer stole Siege Tower dedicated operator uid={uid}");
            }

            // Capture an anchor soldier in ReserveBlock (rear rank)
            int anchorUid = -1;
            Vector3 anchorPos = Vector3.zero;
            int killedUid = -1;
            foreach (var kv in alloc.Assignments)
            {
                if (kv.Value.Role != SiegeRole.ReserveBlock) continue;
                int row = kv.Value.SlotIndex / SiegeRoleAllocator.CorpsCols;
                if (killedUid == -1 && row == 0) killedUid = kv.Key;
                if (anchorUid == -1 && row >= 3) { anchorUid = kv.Key; anchorPos = kv.Value.TargetWorldPos; }
            }
            Assert.GreaterOrEqual(anchorUid, 0);
            Assert.GreaterOrEqual(killedUid, 0);

            // Kill a front-row soldier -> anchor soldier's slot must NOT shift at all!
            for (int i = 0; i < allies.Count; i++)
                if (allies[i].UnitId == killedUid) { var tmp = allies[i]; tmp.Alive = false; allies[i] = tmp; }

            alloc.Tick(allies, engines, -79f, false, false, false);
            Assert.AreEqual(anchorPos, alloc.Assignments[anchorUid].TargetWorldPos,
                "Rear-rank battalion soldier shifted slot when a front-row ally died!");

            // Breach release drafts front rows first -> rear-rank anchor stays peacefully in its battalion!
            var breaches = new System.Collections.Generic.List<SiegeRoleAllocator.BreachPoint>
            {
                new() { BreachId = 50, WorldPos = new Vector3(0f, 0f, -79f), IsGate = true }
            };
            alloc.Tick(allies, engines, -79f, true, false, false, false, breaches);
            Assert.AreEqual(SiegeRole.ReserveBlock, alloc.Assignments[anchorUid].Role,
                "Rear-rank battalion soldier should remain in formation while front rows deploy first!");
            Assert.AreEqual(anchorPos, alloc.Assignments[anchorUid].TargetWorldPos,
                "Undrafted battalion soldier must stay motionless at its exact slot!");
        }
    }
}

using System;
using System.Collections;
using System.Diagnostics;
using Nebukam.ORCA;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace RiverMarch.Tests
{
    /// <summary>
    /// Validates the 1,000-unit NativeFlowField (GPU 2m grid) + N:ORCA (Burst Jobs, AxisPair.XZ)
    /// battlefield navigation performance budget: &lt; 2.0 ms/frame main-thread overhead and 0 B/frame GC Alloc.
    /// </summary>
    public sealed class OrcaThousandUnitBenchmarkTests
    {
        [UnityTest]
        public IEnumerator ThousandUnit_OrcaAndFlowField_MeetsBudgetAndZeroGc()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);

            // Representative walled city layout: south wall with 5.40m twin-tower gatehouse + HQ keep + side houses
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(1, -20f, -24f, 15.5f, 2.0f, 0f));
            BattleTerrainHeight.WallBoxes.Add(WallBox.Create(2,  20f, -24f, 15.5f, 2.0f, 0f));
            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(99, 0f, 0f, 4.16f, 5.49f, 0f));
            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(10, -14f, -6f, 3.2f, 2.6f, 0f));
            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(11,  14f, -6f, 3.2f, 2.6f, 0f));

            using var flow = new BattleFlowField();
            flow.MarkDirty();
            bool dispatched = flow.BakeIfDirty(Vector3.zero, 4.16f, 5.49f, isAttacker: true);
            Debug.Log($"[Bench1000] FlowField GPU dispatched={dispatched}, dispatchMs={flow.LastBakeDispatchMs:F3}ms, supportsCompute={SystemInfo.supportsComputeShaders}");

            // Allow AsyncGPUReadback a few frames to complete (never blocking!)
            for (int w = 0; w < 12 && !flow.HasValidField; w++)
                yield return null;

            using var sim = new ORCASimulation(AxisPair.XZ, 1024);
            Assert.AreEqual(AxisPair.XZ, sim.plane);

            var quad = new float3[4];
            ObstacleSettings obstSettings = new()
            {
                layerOccupation = SoldierCrowdManager.LayerGroundAlly | SoldierCrowdManager.LayerGroundEnemy | SoldierCrowdManager.LayerFriendlyCavalry,
                collisionEnabled = true,
                thickness = 0f,
                baseline = -0.5f,
                height = 3.5f,
                edge = false
            };
            for (int i = 0; i < BattleTerrainHeight.WallBoxes.Count; i++)
            {
                var wb = BattleTerrainHeight.WallBoxes[i];
                SoldierCrowdManager.FillObbCcwXZ(in wb, quad);
                sim.AddObstacle(quad, obstSettings, isDynamic: false);
            }
            for (int i = 0; i < BattleTerrainHeight.BuildingBoxes.Count; i++)
            {
                var bb = BattleTerrainHeight.BuildingBoxes[i];
                SoldierCrowdManager.FillObbCcwXZ(in bb, quad);
                sim.AddObstacle(quad, obstSettings, isDynamic: false);
            }

            const int totalUnits = 1000;
            const int wallTopCount = 100;
            var ids = new AgentId[totalUnits];
            var isWallTop = new bool[totalUnits];
            var rng = new System.Random(42);

            AgentSettings groundAlly = new()
            {
                radius = 0.56f,
                radiusObst = 0.52f,
                height = 1.8f,
                maxSpeed = 5.2f,
                maxNeighbors = 10,
                neighborDist = 4.2f,
                timeHorizon = 1.05f,
                timeHorizonObst = 0.65f,
                layerOccupation = SoldierCrowdManager.LayerGroundAlly,
                layerIgnore = SoldierCrowdManager.LayerWallTop,
                navigationEnabled = true,
                collisionEnabled = true
            };
            AgentSettings wallTopSt = groundAlly;
            wallTopSt.layerOccupation = SoldierCrowdManager.LayerWallTop;
            wallTopSt.layerIgnore = SoldierCrowdManager.LayerGroundAlly | SoldierCrowdManager.LayerGroundEnemy;

            for (int i = 0; i < totalUnits; i++)
            {
                bool onWall = i >= totalUnits - wallTopCount;
                isWallTop[i] = onWall;
                if (onWall)
                {
                    float wx = (i - (totalUnits - wallTopCount) - 50) * 0.65f;
                    ids[i] = sim.AddAgent(new float3(wx, 6.0f, -24.0f), wallTopSt);
                }
                else
                {
                    int col = i % 36;
                    int row = i / 36;
                    float x = (col - 17.5f) * 1.45f + (float)(rng.NextDouble() * 0.1 - 0.05);
                    float z = -34f - row * 1.35f;
                    ids[i] = sim.AddAgent(new float3(x, 0f, z), groundAlly);
                }
            }

            // Warmup 20 frames (allocations, Burst compilation, first AsyncGPUReadback settle)
            for (int f = 0; f < 20; f++)
            {
                var posArr = sim.positions;
                var prefArr = sim.prefVelocities;
                for (int i = 0; i < totalUnits; i++)
                {
                    int idx = ids[i].index;
                    if (isWallTop[i]) { prefArr[idx] = float3.zero; continue; }
                    float3 p = posArr[idx];
                    if (flow.TrySampleDirection(new Vector3(p.x, 0f, p.z), out Vector3 d))
                        prefArr[idx] = new float3(d.x * 3.8f, 0f, d.z * 3.8f);
                    else
                        prefArr[idx] = new float3(0f, 0f, 3.2f);
                }
                sim.Run(1f / 60f);
                yield return null;
            }

            // Measured steady-state benchmark: 90 frames of full FlowField sampling + Burst ORCA step!
            var sw = new Stopwatch();
            double totalMs = 0.0;
            double maxMs = 0.0;
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            const int measuredFrames = 90;

            for (int f = 0; f < measuredFrames; f++)
            {
                sw.Restart();
                var posArr = sim.positions;
                var prefArr = sim.prefVelocities;
                for (int i = 0; i < totalUnits; i++)
                {
                    int idx = ids[i].index;
                    if (isWallTop[i]) { prefArr[idx] = float3.zero; continue; }
                    float3 p = posArr[idx];
                    if (flow.TrySampleDirection(new Vector3(p.x, 0f, p.z), out Vector3 d))
                        prefArr[idx] = new float3(d.x * 3.8f, 0f, d.z * 3.8f);
                    else
                        prefArr[idx] = new float3(0f, 0f, 3.2f);
                }
                sim.Run(1f / 60f);
                sw.Stop();
                double ms = sw.Elapsed.TotalMilliseconds;
                totalMs += ms;
                if (ms > maxMs) maxMs = ms;
            }
            long gcAfter = GC.GetAllocatedBytesForCurrentThread();
            long gcBytesPerFrame = (gcAfter - gcBefore) / measuredFrames;
            double avgMs = totalMs / measuredFrames;

            // Validate zero wall/HQ penetration & WallTop elevation isolation
            int insideWall = 0;
            int wallTopShiftedY = 0;
            var finalPos = sim.positions;
            for (int i = 0; i < totalUnits; i++)
            {
                float3 p = finalPos[ids[i].index];
                if (isWallTop[i])
                {
                    if (Mathf.Abs(p.y - 6.0f) > 0.001f) wallTopShiftedY++;
                    continue;
                }
                for (int w = 0; w < BattleTerrainHeight.WallBoxes.Count; w++)
                {
                    var wb = BattleTerrainHeight.WallBoxes[w];
                    if (math.abs(p.x - wb.Cx) < wb.HalfX - 0.1f && math.abs(p.z - wb.Cz) < wb.HalfZ - 0.1f)
                        insideWall++;
                }
            }

            Debug.Log($"[Bench1000] 1000-unit ORCA(XZ)+FlowField: flowValid={flow.HasValidField}, avg={avgMs:F3} ms/frame, max={maxMs:F3} ms/frame, gc={gcBytesPerFrame} B/frame, insideWall={insideWall}, wallTopShiftedY={wallTopShiftedY}");

            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);

            Assert.AreEqual(0, wallTopShiftedY, "WallTop agents must never drift vertically on AxisPair.XZ.");
            Assert.AreEqual(0, insideWall, $"Ground units penetrated solid city wall: count={insideWall}");
            Assert.AreEqual(0, gcBytesPerFrame, $"Steady-state nav+avoidance allocated {gcBytesPerFrame} B/frame (must be 0 B).");
            Assert.Less(avgMs, 2.0, $"1000-unit ORCA+FlowField exceeded 2.0 ms budget: avg={avgMs:F3} ms/frame");
        }
    }
}

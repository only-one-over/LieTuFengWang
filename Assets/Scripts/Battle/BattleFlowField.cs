using System;
using System.Diagnostics;
using FlowFieldAI;
using Unity.Collections;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Event-driven GPU macro flow field wrapper built on FlowFieldAI.NativeFlowField (2m grid).
    /// Covers [-128m, +128m] x [-128m, +128m] (128x128 = 16,384 cells).
    /// - Re-bakes ONLY when dirty (battle init, gate open/close/break, wall collapse, building ruin, tower dock).
    /// - Uses AsyncGPUReadback: never blocks main thread; retains previous valid field until readback finishes.
    /// - Zero-GC O(1) sampling in hot loops.
    /// </summary>
    public sealed class BattleFlowField : IDisposable
    {
        public const float CellSize = 2.0f;
        public const float InvCellSize = 1f / CellSize;
        public const int GridWidth = 128;
        public const int GridHeight = 128;
        public const float OriginX = -GridWidth * CellSize * 0.5f; // -128m
        public const float OriginZ = -GridHeight * CellSize * 0.5f; // -128m
        public const int CellCount = GridWidth * GridHeight;

        private NativeFlowField _flowField;
        private NativeArray<float> _inputCosts;
        private bool _initialized;
        private bool _dirty;
        private bool _disposed;
        private int _bakeCount;
        private readonly Stopwatch _sw = new();

        private Vector3 _lastTargetPos;
        private float _lastTargetHalfX;
        private float _lastTargetHalfZ;
        private bool _lastIsAttacker = true;

        public bool HasValidField => _flowField != null && _flowField.HasValidData;
        public bool IsDirty => _dirty;
        public int BakeCount => _bakeCount;
        public float LastBakeDispatchMs { get; private set; }
        public float LastBakeFrameLatency => _flowField != null ? _flowField.BakeFrameLatency : 0f;

        public BattleFlowField()
        {
            _inputCosts = new NativeArray<float>(CellCount, Allocator.Persistent);
            for (int i = 0; i < CellCount; i++)
                _inputCosts[i] = NativeFlowField.FreeCell;

            if (SystemInfo.supportsComputeShaders)
            {
                try
                {
                    _flowField = new NativeFlowField(GridWidth, GridHeight, generateHeatMap: false, minBuffers: 2, maxBuffers: 5);
                    _initialized = true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BattleFlowField] GPU NativeFlowField init failed (fallback to analytical routing): {ex.Message}");
                    _flowField = null;
                    _initialized = false;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _flowField?.Dispose();
            _flowField = null;
            if (_inputCosts.IsCreated) _inputCosts.Dispose();
        }

        public void MarkDirty()
        {
            _dirty = true;
        }

        public static bool WorldToCell(float x, float z, out int cx, out int cz)
        {
            cx = Mathf.FloorToInt((x - OriginX) * InvCellSize);
            cz = Mathf.FloorToInt((z - OriginZ) * InvCellSize);
            return (uint)cx < GridWidth && (uint)cz < GridHeight;
        }

        public static Vector3 CellToWorldCenter(int cx, int cz)
        {
            return new Vector3(OriginX + (cx + 0.5f) * CellSize, 0f, OriginZ + (cz + 0.5f) * CellSize);
        }

        public static int Flatten(int cx, int cz) => cx + cz * GridWidth;

        /// <summary>
        /// Pure CPU rasterization of BattleTerrainHeight obstacles &amp; target ring into `costs` (testable in EditMode).
        /// Uses NativeFlowField.ObstacleCell / FreeCell and 1.0f for target perimeter cells.
        /// </summary>
        public static void RasterizeField(
            NativeArray<float> costs,
            Vector3 targetWorldPos,
            float targetBoxHalfX,
            float targetBoxHalfZ,
            bool isAttacker)
        {
            for (int i = 0; i < CellCount; i++)
                costs[i] = NativeFlowField.FreeCell;

            // 1. Walls & gatehouse side towers (+ closed attacker-only portcullis)
            var walls = BattleTerrainHeight.WallBoxes;
            for (int i = 0; i < walls.Count; i++)
            {
                WallBox wb = walls[i];
                if (wb.BlocksOnlyAttacker && !isAttacker) continue;
                RasterizeBox(costs, wb, pad: 0.14f);
            }

            // 2. Interior solid buildings (including HQ keep interior)
            var buildings = BattleTerrainHeight.BuildingBoxes;
            for (int i = 0; i < buildings.Count; i++)
            {
                RasterizeBox(costs, buildings[i], pad: 0.10f);
            }

            // 3. Large field obstacles & barricades
            var obs = BattleTerrainHeight.Obstacles;
            for (int i = 0; i < obs.Count; i++)
            {
                FieldObstacle o = obs[i];
                if (o.Radius < 0.65f) continue;
                RasterizeCircle(costs, o.X, o.Z, o.Radius + 0.15f);
            }

            // 4. Target zone: 1-cell walkable perimeter ring around HQ box (or nearest free cell for point goal)
            if (targetBoxHalfX > 0.1f && targetBoxHalfZ > 0.1f)
            {
                int minX = Mathf.Clamp(Mathf.FloorToInt((targetWorldPos.x - targetBoxHalfX - CellSize - OriginX) * InvCellSize), 0, GridWidth - 1);
                int maxX = Mathf.Clamp(Mathf.FloorToInt((targetWorldPos.x + targetBoxHalfX + CellSize - OriginX) * InvCellSize), 0, GridWidth - 1);
                int minZ = Mathf.Clamp(Mathf.FloorToInt((targetWorldPos.z - targetBoxHalfZ - CellSize - OriginZ) * InvCellSize), 0, GridHeight - 1);
                int maxZ = Mathf.Clamp(Mathf.FloorToInt((targetWorldPos.z + targetBoxHalfZ + CellSize - OriginZ) * InvCellSize), 0, GridHeight - 1);
                int marked = 0;
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        int idx = Flatten(cx, cz);
                        if (costs[idx] < NativeFlowField.ObstacleCell)
                        {
                            // Mark only the outer walkable collar hugging the building box
                            Vector3 wp = CellToWorldCenter(cx, cz);
                            float dx = Mathf.Max(0f, Mathf.Abs(wp.x - targetWorldPos.x) - targetBoxHalfX);
                            float dz = Mathf.Max(0f, Mathf.Abs(wp.z - targetWorldPos.z) - targetBoxHalfZ);
                            if (dx <= CellSize * 1.15f && dz <= CellSize * 1.15f)
                            {
                                costs[idx] = 1.0f;
                                marked++;
                            }
                        }
                    }
                }
                if (marked == 0 && WorldToCell(targetWorldPos.x, targetWorldPos.z, out int fx, out int fz))
                {
                    MarkNearestFreeCell(costs, fx, fz);
                }
            }
            else if (WorldToCell(targetWorldPos.x, targetWorldPos.z, out int tcx, out int tcz))
            {
                MarkNearestFreeCell(costs, tcx, tcz);
            }
        }

        private static void MarkNearestFreeCell(NativeArray<float> costs, int tcx, int tcz)
        {
            int centerIdx = Flatten(tcx, tcz);
            if (costs[centerIdx] < NativeFlowField.ObstacleCell)
            {
                costs[centerIdx] = 1.0f;
                return;
            }
            for (int r = 1; r <= 6; r++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dz) != r) continue;
                        int nx = tcx + dx;
                        int nz = tcz + dz;
                        if ((uint)nx >= GridWidth || (uint)nz >= GridHeight) continue;
                        int idx = Flatten(nx, nz);
                        if (costs[idx] < NativeFlowField.ObstacleCell)
                        {
                            costs[idx] = 1.0f;
                            return;
                        }
                    }
                }
            }
        }

        private static void RasterizeBox(NativeArray<float> costs, in WallBox wb, float pad)
        {
            float extX = Mathf.Abs(wb.CosY) * (wb.HalfX + pad) + Mathf.Abs(wb.SinY) * (wb.HalfZ + pad);
            float extZ = Mathf.Abs(wb.SinY) * (wb.HalfX + pad) + Mathf.Abs(wb.CosY) * (wb.HalfZ + pad);
            int minX = Mathf.Clamp(Mathf.FloorToInt((wb.Cx - extX - OriginX) * InvCellSize), 0, GridWidth - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((wb.Cx + extX - OriginX) * InvCellSize), 0, GridWidth - 1);
            int minZ = Mathf.Clamp(Mathf.FloorToInt((wb.Cz - extZ - OriginZ) * InvCellSize), 0, GridHeight - 1);
            int maxZ = Mathf.Clamp(Mathf.FloorToInt((wb.Cz + extZ - OriginZ) * InvCellSize), 0, GridHeight - 1);
            float hx = wb.HalfX + pad;
            float hz = wb.HalfZ + pad;

            for (int cz = minZ; cz <= maxZ; cz++)
            {
                float wz = OriginZ + (cz + 0.5f) * CellSize;
                float dz = wz - wb.Cz;
                for (int cx = minX; cx <= maxX; cx++)
                {
                    float wx = OriginX + (cx + 0.5f) * CellSize;
                    float dx = wx - wb.Cx;
                    // Transform into OBB local space
                    float lx = dx * wb.CosY - dz * wb.SinY;
                    float lz = dx * wb.SinY + dz * wb.CosY;
                    if (Mathf.Abs(lx) <= hx && Mathf.Abs(lz) <= hz)
                    {
                        costs[Flatten(cx, cz)] = NativeFlowField.ObstacleCell;
                    }
                }
            }
        }

        private static void RasterizeCircle(NativeArray<float> costs, float x, float z, float radius)
        {
            int minX = Mathf.Clamp(Mathf.FloorToInt((x - radius - OriginX) * InvCellSize), 0, GridWidth - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((x + radius - OriginX) * InvCellSize), 0, GridWidth - 1);
            int minZ = Mathf.Clamp(Mathf.FloorToInt((z - radius - OriginZ) * InvCellSize), 0, GridHeight - 1);
            int maxZ = Mathf.Clamp(Mathf.FloorToInt((z + radius - OriginZ) * InvCellSize), 0, GridHeight - 1);
            float r2 = radius * radius;
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                float wz = OriginZ + (cz + 0.5f) * CellSize;
                float dz = wz - z;
                for (int cx = minX; cx <= maxX; cx++)
                {
                    float wx = OriginX + (cx + 0.5f) * CellSize;
                    float dx = wx - x;
                    if (dx * dx + dz * dz <= r2)
                        costs[Flatten(cx, cz)] = NativeFlowField.ObstacleCell;
                }
            }
        }

        /// <summary>
        /// Triggers an asynchronous GPU bake ONLY if marked dirty or if the target moved significantly.
        /// Never blocks the main thread; returns true if a bake was dispatched this frame.
        /// </summary>
        public bool BakeIfDirty(Vector3 targetWorldPos, float targetBoxHalfX = 0f, float targetBoxHalfZ = 0f, bool isAttacker = true)
        {
            if (!_initialized || _disposed || _flowField == null) return false;
            bool targetMoved = (targetWorldPos - _lastTargetPos).sqrMagnitude > 4.0f
                || Mathf.Abs(targetBoxHalfX - _lastTargetHalfX) > 0.5f
                || Mathf.Abs(targetBoxHalfZ - _lastTargetHalfZ) > 0.5f
                || isAttacker != _lastIsAttacker;
            if (!_dirty && !targetMoved) return false;

            // Avoid overflowing the async readback pool if multiple ruins trigger in the same frame burst
            if (_flowField.BuffersActive >= _flowField.BuffersCapacity)
                return false;

            _sw.Restart();
            _lastTargetPos = targetWorldPos;
            _lastTargetHalfX = targetBoxHalfX;
            _lastTargetHalfZ = targetBoxHalfZ;
            _lastIsAttacker = isAttacker;
            _dirty = false;

            RasterizeField(_inputCosts, targetWorldPos, targetBoxHalfX, targetBoxHalfZ, isAttacker);

            var options = new BakeOptions
            {
                Iterations = 128,
                IterationsPerFrame = 0,
                DiagonalMovement = true,
                ComputeQueueType = UnityEngine.Rendering.ComputeQueueType.Background
            };
            _flowField.Bake(_inputCosts, options);
            _bakeCount++;
            _sw.Stop();
            LastBakeDispatchMs = (float)_sw.Elapsed.TotalMilliseconds;
            return true;
        }

        /// <summary>
        /// Zero-GC O(1) lookup of macro flow direction on the XZ plane.
        /// Returns false if field isn't ready yet, position is out of bounds, or cell is at goal/unreachable.
        /// </summary>
        public bool TrySampleDirection(Vector3 worldPos, out Vector3 dirXZ)
        {
            dirXZ = Vector3.zero;
            if (!_initialized || _disposed || _flowField == null || !_flowField.HasValidData)
                return false;
            if (!WorldToCell(worldPos.x, worldPos.z, out int cx, out int cz))
                return false;

            int selfIdx = Flatten(cx, cz);
            NativeArray<int> nextIndices = _flowField.NextIndices;
            if ((uint)selfIdx >= (uint)nextIndices.Length)
                return false;

            int nextIdx = nextIndices[selfIdx];
            if (nextIdx == selfIdx || (uint)nextIdx >= CellCount)
                return false;

            int nx = nextIdx % GridWidth;
            int nz = nextIdx / GridWidth;
            float dx = (nx - cx) * CellSize;
            float dz = (nz - cz) * CellSize;
            float lenSq = dx * dx + dz * dz;
            if (lenSq < 0.001f) return false;

            float inv = 1f / Mathf.Sqrt(lenSq);
            dirXZ = new Vector3(dx * inv, 0f, dz * inv);
            return true;
        }
    }
}

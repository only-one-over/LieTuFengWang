using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.City
{
    public enum RoadCellTier : byte
    {
        None = 0,
        DirtPath = 1,       // Single-building spur
        StoneMainRoad = 2   // Shared trunk road (shareCount >= 2)
    }

    /// <summary>
    /// Zero-GC weighted A* road planner & siege flow path predictor operating on 2m x 2m cells.
    /// Uses pre-allocated flat arrays + reusable binary min-heap + versionStamp so drag previews
    /// allocate ZERO heap memory after construction.
    ///
    /// Civil auto-road costs:  Grass = 10, Existing road = 2, Gate = 2, Building/Wall = blocked.
    /// Siege attack costs:     Road = 2, Grass = 10, Gate = 18, Wall = 45, Regular building = blocked.
    /// </summary>
    public sealed class CityAutoRoadPlanner
    {
        public const int Dim = CityLayoutState.MaxGridDim;     // 120
        public const int Half = CityLayoutState.MaxHalfCells;  // 60
        public const int TotalCells = Dim * Dim;               // 14400

        private const byte CellGrass = 0;
        private const byte CellBuilding = 1;
        private const byte CellWall = 2;
        private const byte CellGate = 3;

        public const int CostRoad = 2;
        public const int CostGrass = 10;
        public const int CostGate = 18;
        public const int CostWall = 45;

        // Pre-allocated flat scratch buffers (ZERO GC per search!)
        private readonly byte[] _cellType = new byte[TotalCells];
        private readonly byte[] _roadShare = new byte[TotalCells];
        private readonly byte[] _roadTier = new byte[TotalCells];
        private readonly int[] _gScore = new int[TotalCells];
        private readonly int[] _cameFrom = new int[TotalCells];
        private readonly int[] _stamp = new int[TotalCells];
        private readonly int[] _heapNode = new int[TotalCells];
        private readonly int[] _heapPrio = new int[TotalCells];
        private readonly int[] _heapPos = new int[TotalCells];
        private readonly int[] _pathScratch = new int[TotalCells];
        private int _currentStamp = 1;
        private int _heapSize;

        // Change-detection key for drag previews (only recompute when coord/rotation/id changes)
        private int _lastPreviewHash;
        private bool _hasLastPreview;

        public int LastComputeCount { get; private set; }

        public static int ToIndex(int gridX, int gridZ) => (gridZ + Half) * Dim + (gridX + Half);
        public static int IndexToX(int idx) => (idx % Dim) - Half;
        public static int IndexToZ(int idx) => (idx / Dim) - Half;

        public bool InBounds(int x, int z) => x >= -Half && x < Half && z >= -Half && z < Half;

        public RoadCellTier GetRoadTier(int gridX, int gridZ)
        {
            if (!InBounds(gridX, gridZ)) return RoadCellTier.None;
            return (RoadCellTier)_roadTier[ToIndex(gridX, gridZ)];
        }

        public byte GetRoadShare(int gridX, int gridZ)
        {
            if (!InBounds(gridX, gridZ)) return 0;
            return _roadShare[ToIndex(gridX, gridZ)];
        }

        public bool ShouldRecomputePreview(string defId, int gridX, int gridZ, int rotSteps)
        {
            int h = 17;
            h = h * 31 + (defId != null ? defId.GetHashCode() : 0);
            h = h * 31 + gridX;
            h = h * 31 + gridZ;
            h = h * 31 + (((rotSteps % 4) + 4) % 4);
            if (_hasLastPreview && h == _lastPreviewHash) return false;
            _hasLastPreview = true;
            _lastPreviewHash = h;
            return true;
        }

        public void ResetPreviewKey() => _hasLastPreview = false;

        /// <summary>
        /// Rasterizes current building footprints into flat grid buffers without heap allocation.
        /// </summary>
        public void RebuildOccupancy(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef)
        {
            Array.Clear(_cellType, 0, TotalCells);
            Array.Clear(_roadShare, 0, TotalCells);
            Array.Clear(_roadTier, 0, TotalCells);

            for (int c = 0; c < layout.Chunks.Count; c++)
            {
                var ch = layout.Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    var rec = ch.buildings[i];
                    var def = resolveDef(rec.buildingDefId);
                    if (def == null) continue;
                    byte type = def.isGate ? CellGate : (def.isWall ? CellWall : CellBuilding);
                    Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                    for (int dz = 0; dz < fp.y; dz++)
                    {
                        int z = rec.gridZ + dz;
                        if (z < -Half || z >= Half) continue;
                        for (int dx = 0; dx < fp.x; dx++)
                        {
                            int x = rec.gridX + dx;
                            if (x < -Half || x >= Half) continue;
                            _cellType[ToIndex(x, z)] = type;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Connects every non-wall building's DoorPoint into the HQ & gate main trunk network
        /// using weighted A* that strongly prefers reusing existing road cells (cost 2 vs grass 10).
        /// </summary>
        public void RebuildRoads(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef)
        {
            RebuildOccupancy(layout, resolveDef);
            LastComputeCount++;

            // Find HQ anchor cell (prefer HQ door, fallback to center origin)
            Vector2Int hqAnchor = new(0, -3);
            for (int c = 0; c < layout.Chunks.Count; c++)
            {
                var ch = layout.Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    var rec = ch.buildings[i];
                    var d = resolveDef(rec.buildingDefId);
                    if (d != null && d.isHQ)
                    {
                        hqAnchor = d.GetRotatedDoorCell(rec.gridX, rec.gridZ, rec.rotSteps);
                        break;
                    }
                }
            }
            if (!InBounds(hqAnchor.x, hqAnchor.y)) hqAnchor = Vector2Int.zero;

            // Step 1: Connect all Gates -> HQ first to establish shared main spines
            for (int c = 0; c < layout.Chunks.Count; c++)
            {
                var ch = layout.Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    var rec = ch.buildings[i];
                    var d = resolveDef(rec.buildingDefId);
                    if (d == null || !d.isGate) continue;
                    ConnectAndStamp(new Vector2Int(rec.gridX, rec.gridZ), hqAnchor, layout.Summary.cityTier);
                }
            }

            // Step 2: Connect every regular building door -> HQ (reuses main spines automatically!)
            for (int c = 0; c < layout.Chunks.Count; c++)
            {
                var ch = layout.Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    var rec = ch.buildings[i];
                    var d = resolveDef(rec.buildingDefId);
                    if (d == null || d.isWall || d.isHQ || d.allowAdjacent) continue;
                    Vector2Int door = d.GetRotatedDoorCell(rec.gridX, rec.gridZ, rec.rotSteps);
                    ConnectAndStamp(door, hqAnchor, layout.Summary.cityTier);
                }
            }

            // Step 3: Classify road tiers by share count
            for (int i = 0; i < TotalCells; i++)
            {
                byte s = _roadShare[i];
                _roadTier[i] = s >= 2 ? (byte)RoadCellTier.StoneMainRoad : (s == 1 ? (byte)RoadCellTier.DirtPath : (byte)RoadCellTier.None);
            }
        }

        private void ConnectAndStamp(Vector2Int start, Vector2Int goal, int cityTier)
        {
            int len = RunAStar(start.x, start.y, goal.x, goal.y, cityTier, siegeMode: false, out _);
            for (int i = 0; i < len; i++)
            {
                int idx = _pathScratch[i];
                if (_cellType[idx] == CellGrass || _cellType[idx] == CellGate)
                {
                    if (_roadShare[idx] < 255) _roadShare[idx]++;
                }
            }
        }

        /// <summary>
        /// Zero-GC siege path prediction from an attacker spawn cell to target (usually HQ).
        /// Gate costs 18, Wall costs 45, Road costs 2, Grass costs 10. Never deadlocks on sealed walls.
        /// </summary>
        public int PredictSiegePath(
            int startX, int startZ, int goalX, int goalZ, int cityTier,
            List<Vector2Int> outPath, out int totalCost, out bool hitsWall)
        {
            hitsWall = false;
            int len = RunAStar(startX, startZ, goalX, goalZ, cityTier, siegeMode: true, out totalCost);
            if (outPath != null)
            {
                outPath.Clear();
                for (int i = 0; i < len; i++)
                {
                    int idx = _pathScratch[i];
                    if (_cellType[idx] == CellWall) hitsWall = true;
                    outPath.Add(new Vector2Int(IndexToX(idx), IndexToZ(idx)));
                }
            }
            else
            {
                for (int i = 0; i < len; i++)
                    if (_cellType[_pathScratch[i]] == CellWall) { hitsWall = true; break; }
            }
            return len;
        }

        private int RunAStar(int sx, int sz, int gx, int gz, int cityTier, bool siegeMode, out int totalCost)
        {
            totalCost = int.MaxValue;
            int half = CityLayoutState.TierHalfCells(cityTier);
            if (sx < -half || sx >= half || sz < -half || sz >= half) return 0;
            if (gx < -half || gx >= half || gz < -half || gz >= half) return 0;

            int startIdx = ToIndex(sx, sz);
            int goalIdx = ToIndex(gx, gz);
            if (startIdx == goalIdx)
            {
                _pathScratch[0] = startIdx;
                totalCost = 0;
                return 1;
            }

            _currentStamp++;
            if (_currentStamp <= 0)
            {
                Array.Clear(_stamp, 0, TotalCells);
                _currentStamp = 1;
            }
            int st = _currentStamp;
            _heapSize = 0;

            _stamp[startIdx] = st;
            _gScore[startIdx] = 0;
            _cameFrom[startIdx] = -1;
            HeapPush(startIdx, Heuristic(sx, sz, gx, gz));

            bool found = false;
            while (_heapSize > 0)
            {
                int cur = HeapPop();
                if (cur == goalIdx) { found = true; break; }

                int cx = IndexToX(cur);
                int cz = IndexToZ(cur);
                int curG = _gScore[cur];

                // 4-connected cardinal steps (zero array allocations)
                TryNeighbor(cx, cz + 1, cur, curG, gx, gz, half, goalIdx, siegeMode, st);
                TryNeighbor(cx + 1, cz, cur, curG, gx, gz, half, goalIdx, siegeMode, st);
                TryNeighbor(cx, cz - 1, cur, curG, gx, gz, half, goalIdx, siegeMode, st);
                TryNeighbor(cx - 1, cz, cur, curG, gx, gz, half, goalIdx, siegeMode, st);
            }

            if (!found) return 0;
            totalCost = _gScore[goalIdx];

            int count = 0;
            int trace = goalIdx;
            while (trace != -1 && count < TotalCells)
            {
                _pathScratch[count++] = trace;
                trace = _cameFrom[trace];
            }
            // Reverse in-place so index 0 is start
            for (int i = 0, j = count - 1; i < j; i++, j--)
            {
                int tmp = _pathScratch[i];
                _pathScratch[i] = _pathScratch[j];
                _pathScratch[j] = tmp;
            }
            return count;
        }

        private void TryNeighbor(int nx, int nz, int cur, int curG, int gx, int gz, int half, int goalIdx, bool siegeMode, int st)
        {
            if (nx < -half || nx >= half || nz < -half || nz >= half) return;
            int nIdx = ToIndex(nx, nz);
            int stepCost = GetStepCost(nIdx, goalIdx, siegeMode);
            if (stepCost < 0) return;

            int ng = curG + stepCost;
            if (_stamp[nIdx] != st)
            {
                _stamp[nIdx] = st;
                _gScore[nIdx] = ng;
                _cameFrom[nIdx] = cur;
                _heapPos[nIdx] = -1;
                HeapPush(nIdx, ng + Heuristic(nx, nz, gx, gz));
            }
            else if (ng < _gScore[nIdx])
            {
                _gScore[nIdx] = ng;
                _cameFrom[nIdx] = cur;
                int f = ng + Heuristic(nx, nz, gx, gz);
                if (_heapPos[nIdx] >= 0) HeapDecreaseKey(_heapPos[nIdx], f);
                else HeapPush(nIdx, f);
            }
        }

        private int GetStepCost(int idx, int goalIdx, bool siegeMode)
        {
            if (idx == goalIdx) return CostRoad;
            byte ct = _cellType[idx];
            if (ct == CellBuilding) return -1;
            if (ct == CellWall) return siegeMode ? CostWall : -1;
            if (ct == CellGate) return siegeMode ? CostGate : CostRoad;
            return _roadShare[idx] > 0 ? CostRoad : CostGrass;
        }

        private static int Heuristic(int ax, int az, int bx, int bz) => (Math.Abs(ax - bx) + Math.Abs(az - bz)) * CostRoad;

        private void HeapPush(int node, int prio)
        {
            int i = _heapSize++;
            _heapNode[i] = node;
            _heapPrio[i] = prio;
            _heapPos[node] = i;
            SiftUp(i);
        }

        private int HeapPop()
        {
            int top = _heapNode[0];
            _heapPos[top] = -1;
            _heapSize--;
            if (_heapSize > 0)
            {
                int last = _heapNode[_heapSize];
                _heapNode[0] = last;
                _heapPrio[0] = _heapPrio[_heapSize];
                _heapPos[last] = 0;
                SiftDown(0);
            }
            return top;
        }

        private void HeapDecreaseKey(int idx, int newPrio)
        {
            if (newPrio >= _heapPrio[idx]) return;
            _heapPrio[idx] = newPrio;
            SiftUp(idx);
        }

        private void SiftUp(int i)
        {
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_heapPrio[i] >= _heapPrio[p]) break;
                Swap(i, p);
                i = p;
            }
        }

        private void SiftDown(int i)
        {
            while (true)
            {
                int l = (i << 1) + 1;
                int r = l + 1;
                int s = i;
                if (l < _heapSize && _heapPrio[l] < _heapPrio[s]) s = l;
                if (r < _heapSize && _heapPrio[r] < _heapPrio[s]) s = r;
                if (s == i) break;
                Swap(i, s);
                i = s;
            }
        }

        private void Swap(int a, int b)
        {
            int na = _heapNode[a], nb = _heapNode[b];
            int pa = _heapPrio[a], pb = _heapPrio[b];
            _heapNode[a] = nb; _heapPrio[a] = pb; _heapPos[nb] = a;
            _heapNode[b] = na; _heapPrio[b] = pa; _heapPos[na] = b;
        }
    }
}

using System;
using System.Collections.Generic;
using MemoryPack;
using UnityEngine;

namespace RiverMarch.City
{
    [Serializable]
    [MemoryPackable]
    public sealed partial class CityAttributes
    {
        public float food;       // 产粮
        public float population; // 产人
        public float production; // 生产力
        public float loyalty;    // 忠诚度 (0..100)
        public float specialty;  // 区域特产

        public float Get(CityAttributeKind kind) => kind switch
        {
            CityAttributeKind.Food => food,
            CityAttributeKind.Population => population,
            CityAttributeKind.Production => production,
            CityAttributeKind.Loyalty => loyalty,
            _ => specialty
        };
    }

    /// <summary>
    /// Lightweight city summary kept resident on the WorldMap.
    /// Zero chunk/building lists or road arrays live here.
    /// </summary>
    [Serializable]
    [MemoryPackable]
    public sealed partial class CitySummaryData
    {
        public string cityId = "";
        public int cityTier = 1; // 1 / 2 / 3
        public int innerWallLevel = 1;
        public int outerWallLevel;
        public CityAttributes attributes = new();
        public int populationCount = 24;
        public int laborCap = 18;
        public int laborUsed;
        public int garrisonPool = 40;
        public int siegeStarveDays;
        public int wallQuotaBonus;
        public AutoBuildPolicy autoBuildPolicy = AutoBuildPolicy.None;
        public string specialtyTag = "粮铁";
        public string templateId = "";

        public void Ensure()
        {
            cityTier = Mathf.Clamp(cityTier <= 0 ? 1 : cityTier, 1, 3);
            if (attributes == null) attributes = new CityAttributes { loyalty = 65f };
            attributes.loyalty = Mathf.Clamp(attributes.loyalty, 0f, 100f);
            garrisonPool = Math.Max(0, garrisonPool);
            laborCap = Math.Max(0, laborCap);
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class PlacedBuildingRecord
    {
        public int uid;
        public string buildingDefId = "";
        public int gridX;
        public int gridZ;
        public int rotSteps; // 0, 1, 2, 3 (90 deg clockwise steps)
        public int level = 1;
        public float hp;
        public float buildProgress; // 0..1 when Constructing or repairing
        public int assignedLabor;
        public BuildingState state = BuildingState.Intact;
    }

    /// <summary>
    /// Sparse chunk data (40m x 40m = 20 x 20 cells of 2m).
    /// Only unlocked non-empty chunks are persisted. Roads are NEVER stored on disk.
    /// </summary>
    [Serializable]
    [MemoryPackable]
    public sealed partial class CityChunkData
    {
        public int chunkX;
        public int chunkZ;
        public int ringIndex; // 0 = Tier1 core, 1 = Tier2 outer, 2 = Tier3 expanded
        public List<PlacedBuildingRecord> buildings = new();

        [NonSerialized]
        [MemoryPackIgnore]
        public bool isDirty = true;

        public void MarkDirty() => isDirty = true;
    }

    public enum PlacementRejectReason
    {
        None = 0,
        InvalidDef = 1,
        LockedTier = 2,
        OutOfBounds = 3,
        ReservedOuterWallBand = 4,
        OverlapsEntity = 5,
        ViolatesClearance = 6,
        WallQuotaExceeded = 7
    }

    /// <summary>
    /// Runtime helper managing a city's progressive chunk bounds, dual-layer placement validation,
    /// sparse chunk storage, 4-bit wall auto-tiling, and in-place wall -> gate/tower upgrades.
    /// Grid coordinates are centered around world origin (0, 0) using 2m x 2m cells.
    /// </summary>
    public sealed class CityLayoutState
    {
        public const int ChunkCells = CityBuildingCatalog.ChunkCells; // 20
        public const int MaxHalfCells = 60; // Tier 3 spans [-60..59] = 120x120 cells = 240x240m
        public const int MaxGridDim = MaxHalfCells * 2; // 120

        public CitySummaryData Summary;
        public List<CityChunkData> Chunks;
        private int _nextUid = 1;

        public CityLayoutState(CitySummaryData summary, List<CityChunkData> chunks)
        {
            Summary = summary ?? new CitySummaryData();
            Summary.Ensure();
            Chunks = chunks ?? new List<CityChunkData>();
            RefreshNextUid();
        }

        private void RefreshNextUid()
        {
            int max = 0;
            for (int c = 0; c < Chunks.Count; c++)
            {
                var ch = Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                    if (ch.buildings[i].uid > max) max = ch.buildings[i].uid;
            }
            _nextUid = max + 1;
        }

        public static int TierHalfCells(int cityTier) => cityTier switch
        {
            <= 1 => 20, // 2x2 chunks = 40x40 cells = 80x80m
            2 => 40,    // 4x4 chunks = 80x80 cells = 160x160m
            _ => 60     // 6x6 chunks = 120x120 cells = 240x240m
        };

        public static int GetChunkCoord(int gridCoord) =>
            gridCoord >= 0 ? gridCoord / ChunkCells : ((gridCoord + 1) / ChunkCells) - 1;

        public static int GetRingIndex(int chunkX, int chunkZ)
        {
            int distX = chunkX < 0 ? -chunkX - 1 : chunkX;
            int distZ = chunkZ < 0 ? -chunkZ - 1 : chunkZ;
            return Math.Max(distX, distZ); // 0 = inner 2x2, 1 = mid 4x4 ring, 2 = outer 6x6 ring
        }

        public static Vector3 CellToWorldCenter(int gridX, int gridZ) =>
            new((gridX + 0.5f) * CityBuildingCatalog.CellSize, 0f, (gridZ + 0.5f) * CityBuildingCatalog.CellSize);

        public static Vector2Int WorldToCell(Vector3 worldPos) =>
            new(Mathf.FloorToInt(worldPos.x / CityBuildingCatalog.CellSize),
                Mathf.FloorToInt(worldPos.z / CityBuildingCatalog.CellSize));

        public bool IsCellUnlocked(int x, int z)
        {
            int half = TierHalfCells(Summary.cityTier);
            return x >= -half && x < half && z >= -half && z < half;
        }

        /// <summary>
        /// In Tier 2, the outermost 1-cell border (x=-40/39 or z=-40/39) is reserved as the
        /// Tier 3 outer-wall protection band so upgrading to Tier 3 never collides with buildings.
        /// </summary>
        public bool IsInTier2ReservedOuterWallBand(int x, int z)
        {
            if (Summary.cityTier != 2) return false;
            int half = TierHalfCells(2); // 40
            return x == -half || x == half - 1 || z == -half || z == half - 1;
        }

        public bool IsWallSegmentCell(int x, int z) => IsWallOnRing(x, z, 20) || (Summary.cityTier >= 3 && IsWallOnRing(x, z, 40));

        private static bool IsWallOnRing(int x, int z, int half) =>
            (x == -half || x == half - 1) && z >= -half && z < half ||
            (z == -half || z == half - 1) && x >= -half && x < half;

        public int MaxWallQuota() => Summary.cityTier switch
        {
            <= 1 => 200,
            2 => 340,
            _ => 560
        } + Summary.wallQuotaBonus;

        public int CountWalls(Func<string, CityBuildingDef> resolveDef)
        {
            int n = 0;
            foreach (var rec in EnumerateAll())
            {
                var d = resolveDef(rec.buildingDefId);
                if (d != null && d.isWall) n++;
            }
            return n;
        }

        public IEnumerable<PlacedBuildingRecord> EnumerateAll()
        {
            for (int c = 0; c < Chunks.Count; c++)
            {
                var ch = Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                    yield return ch.buildings[i];
            }
        }

        public void CollectAll(List<PlacedBuildingRecord> dst)
        {
            dst.Clear();
            for (int c = 0; c < Chunks.Count; c++)
            {
                var ch = Chunks[c];
                if (ch?.buildings == null) continue;
                var list = ch.buildings;
                for (int i = 0; i < list.Count; i++)
                    dst.Add(list[i]);
            }
        }

        public CityChunkData GetOrCreateChunk(int cx, int cz)
        {
            for (int i = 0; i < Chunks.Count; i++)
                if (Chunks[i].chunkX == cx && Chunks[i].chunkZ == cz) return Chunks[i];
            var created = new CityChunkData
            {
                chunkX = cx,
                chunkZ = cz,
                ringIndex = GetRingIndex(cx, cz),
                isDirty = true
            };
            Chunks.Add(created);
            return created;
        }

        public void PruneEmptyChunks()
        {
            for (int i = Chunks.Count - 1; i >= 0; i--)
                if (Chunks[i].buildings == null || Chunks[i].buildings.Count == 0)
                    Chunks.RemoveAt(i);
        }

        public PlacedBuildingRecord FindByUid(int uid)
        {
            for (int c = 0; c < Chunks.Count; c++)
            {
                var ch = Chunks[c];
                if (ch?.buildings == null) continue;
                for (int i = 0; i < ch.buildings.Count; i++)
                    if (ch.buildings[i].uid == uid) return ch.buildings[i];
            }
            return null;
        }

        public PlacedBuildingRecord FindAtCell(int x, int z, Func<string, CityBuildingDef> resolveDef)
        {
            foreach (var rec in EnumerateAll())
            {
                var d = resolveDef(rec.buildingDefId);
                if (d == null) continue;
                Vector2Int fp = d.GetRotatedFootprint(rec.rotSteps);
                if (x >= rec.gridX && x < rec.gridX + fp.x && z >= rec.gridZ && z < rec.gridZ + fp.y)
                    return rec;
            }
            return null;
        }

        private static bool RectsOverlap(int ax0, int az0, int aw, int ad, int bx0, int bz0, int bw, int bd) =>
            ax0 < bx0 + bw && ax0 + aw > bx0 && az0 < bz0 + bd && az0 + ad > bz0;

        /// <summary>
        /// Dual-layer spacing validation:
        /// - Entity Footprint can NEVER overlap another building's Footprint.
        /// - Normal buildings (allowAdjacent=false) cannot enter another normal building's 1-cell Clearance ring.
        /// - Special buildings (Wall, Gate, ArrowTower, Barricade, allowAdjacent=true) ignore Clearance.
        /// - Tier 2 outer-wall reservation band rejects permanent (!allowAdjacent) buildings.
        /// </summary>
        public PlacementRejectReason CanPlace(
            CityBuildingDef def, int gridX, int gridZ, int rotSteps,
            Func<string, CityBuildingDef> resolveDef, int ignoreUid = -1)
        {
            if (def == null) return PlacementRejectReason.InvalidDef;
            if (def.minCityTier > Summary.cityTier) return PlacementRejectReason.LockedTier;

            Vector2Int fp = def.GetRotatedFootprint(rotSteps);
            for (int dz = 0; dz < fp.y; dz++)
            {
                for (int dx = 0; dx < fp.x; dx++)
                {
                    int x = gridX + dx;
                    int z = gridZ + dz;
                    if (!IsCellUnlocked(x, z)) return PlacementRejectReason.OutOfBounds;
                    if (!def.allowAdjacent && IsInTier2ReservedOuterWallBand(x, z))
                        return PlacementRejectReason.ReservedOuterWallBand;
                }
            }

            if (def.isWall && ignoreUid < 0 && CountWalls(resolveDef) >= MaxWallQuota())
                return PlacementRejectReason.WallQuotaExceeded;

            foreach (var other in EnumerateAll())
            {
                if (other.uid == ignoreUid) continue;
                var oDef = resolveDef(other.buildingDefId);
                if (oDef == null) continue;
                Vector2Int oFp = oDef.GetRotatedFootprint(other.rotSteps);

                if (RectsOverlap(gridX, gridZ, fp.x, fp.y, other.gridX, other.gridZ, oFp.x, oFp.y))
                    return PlacementRejectReason.OverlapsEntity;

                if (!def.allowAdjacent && !oDef.allowAdjacent)
                {
                    int pad = Math.Max(def.clearanceCells, oDef.clearanceCells);
                    if (pad > 0 && RectsOverlap(
                            gridX - pad, gridZ - pad, fp.x + pad * 2, fp.y + pad * 2,
                            other.gridX, other.gridZ, oFp.x, oFp.y))
                        return PlacementRejectReason.ViolatesClearance;
                }
            }
            return PlacementRejectReason.None;
        }

        public PlacedBuildingRecord Place(
            CityBuildingDef def, int gridX, int gridZ, int rotSteps,
            Func<string, CityBuildingDef> resolveDef, BuildingState initialState = BuildingState.Intact,
            int level = 1, bool checkRules = true)
        {
            if (checkRules && CanPlace(def, gridX, gridZ, rotSteps, resolveDef) != PlacementRejectReason.None)
                return null;
            int cx = GetChunkCoord(gridX);
            int cz = GetChunkCoord(gridZ);
            var chunk = GetOrCreateChunk(cx, cz);
            var rec = new PlacedBuildingRecord
            {
                uid = _nextUid++,
                buildingDefId = def.id,
                gridX = gridX,
                gridZ = gridZ,
                rotSteps = ((rotSteps % 4) + 4) % 4,
                level = Mathf.Clamp(level, 1, def.maxLevel),
                hp = def.GetMaxHp(level),
                buildProgress = initialState == BuildingState.Constructing ? 0f : 1f,
                state = initialState
            };
            chunk.buildings.Add(rec);
            chunk.MarkDirty();
            return rec;
        }

        public bool Remove(int uid)
        {
            for (int c = 0; c < Chunks.Count; c++)
            {
                var ch = Chunks[c];
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    if (ch.buildings[i].uid != uid) continue;
                    ch.buildings.RemoveAt(i);
                    ch.MarkDirty();
                    PruneEmptyChunks();
                    return true;
                }
            }
            return false;
        }

        public bool Move(int uid, int newX, int newZ, int newRotSteps, Func<string, CityBuildingDef> resolveDef)
        {
            var rec = FindByUid(uid);
            if (rec == null) return false;
            var def = resolveDef(rec.buildingDefId);
            if (CanPlace(def, newX, newZ, newRotSteps, resolveDef, ignoreUid: uid) != PlacementRejectReason.None)
                return false;

            int oldCx = GetChunkCoord(rec.gridX);
            int oldCz = GetChunkCoord(rec.gridZ);
            int newCx = GetChunkCoord(newX);
            int newCz = GetChunkCoord(newZ);

            var oldChunk = GetOrCreateChunk(oldCx, oldCz);
            oldChunk.MarkDirty();
            if (oldCx != newCx || oldCz != newCz)
            {
                oldChunk.buildings.Remove(rec);
                var newChunk = GetOrCreateChunk(newCx, newCz);
                newChunk.buildings.Add(rec);
                newChunk.MarkDirty();
                PruneEmptyChunks();
            }
            rec.gridX = newX;
            rec.gridZ = newZ;
            rec.rotSteps = ((newRotSteps % 4) + 4) % 4;
            return true;
        }

        /// <summary>
        /// Upgrades city tier in place with ZERO coordinate migration.
        /// Tier 1 -> Tier 2 unlocks outer chunks [-40..39] while preserving inner wall & reserving outer band.
        /// Tier 2 -> Tier 3 unlocks [-60..59] and builds outer wall along the reserved [-40..39] ring.
        /// </summary>
        public void UpgradeCityTier(int targetTier, Func<string, CityBuildingDef> resolveDef)
        {
            targetTier = Mathf.Clamp(targetTier, 1, 3);
            if (targetTier <= Summary.cityTier) return;

            while (Summary.cityTier < targetTier)
            {
                Summary.cityTier++;
                if (Summary.cityTier == 3)
                {
                    Summary.outerWallLevel = Math.Max(1, Summary.outerWallLevel);
                    BuildPerimeterWall(40, "wall_stone", "gate_main", resolveDef);
                }
            }
        }

        public void EnsureDefaultStarterLayout(Func<string, CityBuildingDef> resolveDef)
        {
            bool hasHq = false;
            foreach (var r in EnumerateAll())
            {
                var d = resolveDef(r.buildingDefId);
                if (d != null && d.isHQ) { hasHq = true; break; }
            }
            if (!hasHq)
            {
                var hqDef = resolveDef("hq_keep");
                if (hqDef != null) Place(hqDef, -2, -2, 0, resolveDef, BuildingState.Intact, Summary.cityTier, checkRules: false);
            }
            // Inner wall ring at Tier 1 perimeter ([-20..19]) if none exists yet
            if (CountWalls(resolveDef) == 0)
            {
                Summary.innerWallLevel = Math.Max(1, Summary.innerWallLevel);
                BuildPerimeterWall(20, "wall_stone", "gate_main", resolveDef);
            }
        }

        private void BuildPerimeterWall(int half, string wallId, string gateId, Func<string, CityBuildingDef> resolveDef)
        {
            var wallDef = resolveDef(wallId);
            var gateDef = resolveDef(gateId);
            if (wallDef == null) return;

            // Leave 1 cell on each side of every 2-cell central gate (-2 and +1) free of wall_stone
            // so the 5.4m-wide Twin-Tower Gatehouse sits flush with cells -3 and +2 without masonry blocking the arch!
            for (int i = -half; i < half; i++)
            {
                if (i == -2 || i == 1) continue;
                TryPlaceWallCell(i, -half, i == 0 || i == -1 ? gateDef : wallDef, resolveDef);
                TryPlaceWallCell(i, half - 1, i == 0 || i == -1 ? gateDef : wallDef, resolveDef);
            }
            for (int j = -half + 1; j < half - 1; j++)
            {
                if (j == -2 || j == 1) continue;
                TryPlaceWallCell(-half, j, j == 0 || j == -1 ? gateDef : wallDef, resolveDef);
                TryPlaceWallCell(half - 1, j, j == 0 || j == -1 ? gateDef : wallDef, resolveDef);
            }
        }

        /// <summary>
        /// Cleans up legacy saves where wall_stone cells (-2 / +1) were placed immediately flanking
        /// a paired Twin-Tower Gatehouse on the inner/outer perimeter rings, clipping into the archway.
        /// Preserves all player-built interior structures and defense towers.
        /// </summary>
        public int SanitizeGatehouseClearances(Func<string, CityBuildingDef> resolveDef)
        {
            if (resolveDef == null) return 0;
            var toRemove = new List<int>(16);
            int[] rings = Summary.cityTier >= 3 ? new[] { 20, 40 } : new[] { 20 };
            for (int r = 0; r < rings.Length; r++)
            {
                int half = rings[r];
                void CheckClear(int gx, int gz, int gateAx, int gateAz, int gateBx, int gateBz)
                {
                    var ga = FindAtCell(gateAx, gateAz, resolveDef);
                    var gb = FindAtCell(gateBx, gateBz, resolveDef);
                    if (ga == null || gb == null) return;
                    if (resolveDef(ga.buildingDefId)?.isGate != true || resolveDef(gb.buildingDefId)?.isGate != true) return;
                    var stray = FindAtCell(gx, gz, resolveDef);
                    if (stray != null && stray.buildingDefId == "wall_stone" && !toRemove.Contains(stray.uid))
                        toRemove.Add(stray.uid);
                }

                // South & North paired gates at x = -1, 0 -> clear x = -2, 1
                foreach (int rz in new[] { -half, half - 1 })
                {
                    CheckClear(-2, rz, -1, rz, 0, rz);
                    CheckClear(1, rz, -1, rz, 0, rz);
                }
                // West & East paired gates at z = -1, 0 -> clear z = -2, 1
                foreach (int rx in new[] { -half, half - 1 })
                {
                    CheckClear(rx, -2, rx, -1, rx, 0);
                    CheckClear(rx, 1, rx, -1, rx, 0);
                }
            }
            for (int i = 0; i < toRemove.Count; i++) Remove(toRemove[i]);
            return toRemove.Count;
        }

        private void TryPlaceWallCell(int x, int z, CityBuildingDef def, Func<string, CityBuildingDef> resolveDef)
        {
            if (def == null) return;
            if (FindAtCell(x, z, resolveDef) != null) return;
            Place(def, x, z, 0, resolveDef, BuildingState.Intact, Math.Max(1, Summary.innerWallLevel), checkRules: false);
        }

        /// <summary>
        /// 4-Bit neighbor mask for modular wall auto-tiling: N(+Z)=1, E(+X)=2, S(-Z)=4, W(-X)=8.
        /// </summary>
        public int GetWallBitmask(int x, int z, Func<string, CityBuildingDef> resolveDef)
        {
            bool IsWallAt(int nx, int nz)
            {
                var r = FindAtCell(nx, nz, resolveDef);
                if (r == null) return false;
                var d = resolveDef(r.buildingDefId);
                return d != null && d.isWall;
            }
            int mask = 0;
            if (IsWallAt(x, z + 1)) mask |= 1;
            if (IsWallAt(x + 1, z)) mask |= 2;
            if (IsWallAt(x, z - 1)) mask |= 4;
            if (IsWallAt(x - 1, z)) mask |= 8;
            return mask;
        }

        public static (WallShape shape, int rotSteps) ResolveWallShape(int mask)
        {
            int count = ((mask & 1) != 0 ? 1 : 0) + ((mask & 2) != 0 ? 1 : 0) + ((mask & 4) != 0 ? 1 : 0) + ((mask & 8) != 0 ? 1 : 0);
            return count switch
            {
                0 => (WallShape.Isolated, 0),
                1 => (WallShape.End, (mask & 1) != 0 ? 0 : (mask & 2) != 0 ? 1 : (mask & 4) != 0 ? 2 : 3),
                2 => mask == 5 ? (WallShape.Straight, 0)
                   : mask == 10 ? (WallShape.Straight, 1)
                   : mask == 3 ? (WallShape.Corner, 0)
                   : mask == 6 ? (WallShape.Corner, 1)
                   : mask == 12 ? (WallShape.Corner, 2)
                   : (WallShape.Corner, 3),
                3 => (WallShape.Tee, (mask & 8) == 0 ? 0 : (mask & 1) == 0 ? 1 : (mask & 2) == 0 ? 2 : 3),
                _ => (WallShape.Cross, 0)
            };
        }

        /// <summary>
        /// Upgrades an existing straight wall cell in place into a Gate or ArrowTower.
        /// </summary>
        public bool UpgradeWallInPlace(int uid, string targetDefId, Func<string, CityBuildingDef> resolveDef)
        {
            var rec = FindByUid(uid);
            if (rec == null) return false;
            var cur = resolveDef(rec.buildingDefId);
            var target = resolveDef(targetDefId);
            if (cur == null || target == null || !cur.isWall || cur.isGate || cur.isDefenseTower) return false;
            if (!target.isGate && !target.isDefenseTower) return false;
            if (target.minCityTier > Summary.cityTier) return false;

            int mask = GetWallBitmask(rec.gridX, rec.gridZ, resolveDef);
            var (shape, rot) = ResolveWallShape(mask);
            // Gates require straight walls; arrow towers may sit on straight/corner/tee/cross walls
            if (target.isGate && shape != WallShape.Straight) return false;

            rec.buildingDefId = target.id;
            rec.rotSteps = rot;
            rec.hp = target.GetMaxHp(rec.level);
            var chunk = GetOrCreateChunk(GetChunkCoord(rec.gridX), GetChunkCoord(rec.gridZ));
            chunk.MarkDirty();
            return true;
        }
    }
}

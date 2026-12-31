using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    public struct FieldObstacle
    {
        public string Kind;
        public float X;
        public float Z;
        public float Radius;
        public float Size;
    }

    /// <summary>
    /// Oriented 2D bounding box in XZ plane for solid castle walls and gatehouse flanking towers.
    /// Supports both 90-degree walls and arbitrary yaw rotations with smooth sliding push-out.
    /// </summary>
    public struct WallBox
    {
        public int OwnerUid;
        public float Cx;
        public float Cz;
        public float HalfX;
        public float HalfZ;
        public float CosY;
        public float SinY;
        public bool BlocksOnlyAttacker; // true = closed defender portcullis (defenders pass, attackers blocked!)

        public static WallBox Create(int ownerUid, float cx, float cz, float halfX, float halfZ, float yawRad = 0f, bool blocksOnlyAttacker = false)
        {
            return new WallBox
            {
                OwnerUid = ownerUid,
                Cx = cx,
                Cz = cz,
                HalfX = halfX,
                HalfZ = halfZ,
                CosY = Mathf.Cos(yawRad),
                SinY = Mathf.Sin(yawRad),
                BlocksOnlyAttacker = blocksOnlyAttacker
            };
        }
    }

    /// <summary>
    /// Elevated walkable masonry walkway atop an intact wall_stone, tower_arrow, or gate_main bridge.
    /// Adjacent tiles overlap slightly (0.12m) so infantry and heroes cross seamlessly between walls and gates.
    /// </summary>
    public struct WallDeck
    {
        public int OwnerUid;
        public float Cx;
        public float Cz;
        public float HalfX;
        public float HalfZ;
        public float CosY;
        public float SinY;
        public float DeckY;

        public static WallDeck Create(int ownerUid, float cx, float cz, float halfX, float halfZ, float yawRad, float deckY)
        {
            return new WallDeck
            {
                OwnerUid = ownerUid,
                Cx = cx,
                Cz = cz,
                HalfX = halfX,
                HalfZ = halfZ,
                CosY = Mathf.Cos(yawRad),
                SinY = Mathf.Sin(yawRad),
                DeckY = deckY
            };
        }
    }

    /// <summary>
    /// Walkable inclined stair ramp (wall_stairs). Local -Z is BottomY (ground courtyard),
    /// local +Z is TopY (flush with adjacent WallDeck). Cavalry (isMounted) are strictly forbidden.
    /// </summary>
    public struct WallRamp
    {
        public int OwnerUid;
        public float Cx;
        public float Cz;
        public float HalfW;
        public float HalfLen;
        public float CosY;
        public float SinY;
        public float BottomY;
        public float TopY;
        public bool IsSingleFile;       // true = ladder (strictly 1 climber at a time!)
        public float ClimbSpeed;        // > 0 overrides unit speed while climbing (e.g. 1.15m/s scaling ladder)
        public int ActiveOccupantId;    // 0 = free, else instance ID of current climber

        public static WallRamp Create(int ownerUid, float cx, float cz, float halfW, float halfLen, float yawRad, float bottomY, float topY, bool isSingleFile = false, float climbSpeed = 0f)
        {
            return new WallRamp
            {
                OwnerUid = ownerUid,
                Cx = cx,
                Cz = cz,
                HalfW = halfW,
                HalfLen = halfLen,
                CosY = Mathf.Cos(yawRad),
                SinY = Mathf.Sin(yawRad),
                BottomY = bottomY,
                TopY = topY,
                IsSingleFile = isSingleFile,
                ClimbSpeed = climbSpeed,
                ActiveOccupantId = 0
            };
        }

        public Vector3 GetBottomWorld() => new(Cx + (-HalfLen) * SinY, BottomY, Cz + (-HalfLen) * CosY);
        public Vector3 GetTopWorld() => new(Cx + HalfLen * SinY, TopY, Cz + HalfLen * CosY);
    }

    /// <summary>
    /// Deterministic analytical battlefield topography for LieTuFengWang.
    /// Expanded 16x-area (4x linear) scale:
    ///   - Bridge (default MobileBattleSlice): 800x800m (640,000 m^2)
    ///   - Campaign Open / Siege fields      : 1280x1280m (1,638,400 m^2)
    ///   - Court (Grand Palace Courtyard)    : 240x240m (57,600 m^2)
    /// Preserves exact central bridgehead & CombatPlayModeTests grounding.
    /// </summary>
    public static class BattleTerrainHeight
    {
        public const float WorldSize = 800f;
        public const float WaterLevel = -0.18f;
        public const float BridgeCenterX = 0f;
        public const float BridgeCenterZ = -2.0f;
        public const float BridgeHalfWidth = 3.25f;
        public const float BridgeHalfLength = 6.7f;
        public const float BridgeArchHeight = 0.88f;

        public static BattleFieldKind ActiveField { get; private set; } = BattleFieldKind.Bridge;
        public static bool ExpandedField { get; private set; }
        public static float ActiveHalfExtent => ActiveField == BattleFieldKind.Court ? 120f : (ActiveField == BattleFieldKind.Bridge && !ExpandedField ? 400f : 640f);
        public static float ActiveWorldSize => ActiveHalfExtent * 2f;
        public static bool HasRiverAndBridge => ActiveField == BattleFieldKind.Bridge;
        public static readonly List<FieldObstacle> Obstacles = new();
        public static readonly List<WallBox> WallBoxes = new();
        public static readonly List<WallBox> BuildingBoxes = new();
        public static readonly List<WallDeck> WallDecks = new();
        public static readonly List<WallRamp> WallRamps = new();
        public static readonly List<Vector3> GateCenters = new();

        // Zero-GC 2D spatial hash grid for fast O(1) WallBoxes collision & segment lookup (replaces 464x linear scans!)
        private const float WallGridCell = 8.0f;
        private const float InvWallGridCell = 1f / WallGridCell;
        private static readonly Dictionary<int, int> _wallGridHeads = new(256);
        private static int[] _wallGridNext = new int[2048];
        private static int[] _wallGridBoxIdx = new int[2048];
        private static int _wallGridEntryCount;
        private static int[] _wallVisitedStamp = new int[512];
        private static int _wallQueryStamp = 1;
        private static bool _wallGridDirty = true;
        private static int _wallGridLastCount = -1;
        private static float _wallMinX, _wallMaxX, _wallMinZ, _wallMaxZ;

        // O(1) OwnerUid -> WallBox lookup cache for TryGetBuildingBox
        private static readonly Dictionary<int, WallBox> _boxByOwner = new(512);
        private static bool _boxByOwnerDirty = true;
        private static int _boxOwnerLastBldg = -1;
        private static int _boxOwnerLastWall = -1;

        // Zero-GC 2D spatial hash grid for fast O(1) WallDecks lookup (replaces 448x linear scans!)
        private static readonly Dictionary<int, int> _deckGridHeads = new(256);
        private static int[] _deckGridNext = new int[2048];
        private static int[] _deckGridIdx = new int[2048];
        private static int _deckGridEntryCount;
        private static int[] _deckVisitedStamp = new int[512];
        private static int _deckQueryStamp = 1;
        private static bool _deckGridDirty = true;
        private static int _deckGridLastCount = -1;
        private static float _deckMinX, _deckMaxX, _deckMinZ, _deckMaxZ;

        public static void MarkWallGridDirty()
        {
            _wallGridDirty = true;
            _deckGridDirty = true;
            _boxByOwnerDirty = true;
        }

        private static int WallCellKey(int cx, int cz) => (cx << 16) | (cz & 0xffff);

        private static void EnsureWallGrid()
        {
            int count = WallBoxes.Count;
            if (!_wallGridDirty && count == _wallGridLastCount) return;
            _wallGridDirty = false;
            _wallGridLastCount = count;
            _wallGridHeads.Clear();
            _wallGridEntryCount = 0;
            _wallMinX = float.PositiveInfinity; _wallMaxX = float.NegativeInfinity;
            _wallMinZ = float.PositiveInfinity; _wallMaxZ = float.NegativeInfinity;
            if (count > _wallVisitedStamp.Length)
                _wallVisitedStamp = new int[Mathf.NextPowerOfTwo(count)];

            for (int i = 0; i < count; i++)
            {
                WallBox w = WallBoxes[i];
                float extX = Mathf.Abs(w.CosY) * w.HalfX + Mathf.Abs(w.SinY) * w.HalfZ + 1.2f;
                float extZ = Mathf.Abs(w.SinY) * w.HalfX + Mathf.Abs(w.CosY) * w.HalfZ + 1.2f;
                float bMinX = w.Cx - extX, bMaxX = w.Cx + extX;
                float bMinZ = w.Cz - extZ, bMaxZ = w.Cz + extZ;
                if (bMinX < _wallMinX) _wallMinX = bMinX;
                if (bMaxX > _wallMaxX) _wallMaxX = bMaxX;
                if (bMinZ < _wallMinZ) _wallMinZ = bMinZ;
                if (bMaxZ > _wallMaxZ) _wallMaxZ = bMaxZ;
                int minX = Mathf.FloorToInt(bMinX * InvWallGridCell);
                int maxX = Mathf.FloorToInt(bMaxX * InvWallGridCell);
                int minZ = Mathf.FloorToInt(bMinZ * InvWallGridCell);
                int maxZ = Mathf.FloorToInt(bMaxZ * InvWallGridCell);
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        if (_wallGridEntryCount >= _wallGridNext.Length)
                        {
                            int newCap = _wallGridNext.Length * 2;
                            System.Array.Resize(ref _wallGridNext, newCap);
                            System.Array.Resize(ref _wallGridBoxIdx, newCap);
                        }
                        int key = WallCellKey(cx, cz);
                        _wallGridHeads.TryGetValue(key, out int prevHeadPlusOne);
                        int e = _wallGridEntryCount++;
                        _wallGridNext[e] = prevHeadPlusOne - 1;
                        _wallGridBoxIdx[e] = i;
                        _wallGridHeads[key] = e + 1;
                    }
                }
            }
        }

        private static void EnsureDeckGrid()
        {
            int count = WallDecks.Count;
            if (!_deckGridDirty && count == _deckGridLastCount) return;
            _deckGridDirty = false;
            _deckGridLastCount = count;
            _deckGridHeads.Clear();
            _deckGridEntryCount = 0;
            _deckMinX = float.PositiveInfinity; _deckMaxX = float.NegativeInfinity;
            _deckMinZ = float.PositiveInfinity; _deckMaxZ = float.NegativeInfinity;
            if (count > _deckVisitedStamp.Length)
                _deckVisitedStamp = new int[Mathf.NextPowerOfTwo(count)];

            for (int i = 0; i < count; i++)
            {
                WallDeck d = WallDecks[i];
                float extX = Mathf.Abs(d.CosY) * d.HalfX + Mathf.Abs(d.SinY) * d.HalfZ + 1.6f;
                float extZ = Mathf.Abs(d.SinY) * d.HalfX + Mathf.Abs(d.CosY) * d.HalfZ + 1.6f;
                float bMinX = d.Cx - extX, bMaxX = d.Cx + extX;
                float bMinZ = d.Cz - extZ, bMaxZ = d.Cz + extZ;
                if (bMinX < _deckMinX) _deckMinX = bMinX;
                if (bMaxX > _deckMaxX) _deckMaxX = bMaxX;
                if (bMinZ < _deckMinZ) _deckMinZ = bMinZ;
                if (bMaxZ > _deckMaxZ) _deckMaxZ = bMaxZ;
                int minX = Mathf.FloorToInt(bMinX * InvWallGridCell);
                int maxX = Mathf.FloorToInt(bMaxX * InvWallGridCell);
                int minZ = Mathf.FloorToInt(bMinZ * InvWallGridCell);
                int maxZ = Mathf.FloorToInt(bMaxZ * InvWallGridCell);
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        if (_deckGridEntryCount >= _deckGridNext.Length)
                        {
                            int newCap = _deckGridNext.Length * 2;
                            System.Array.Resize(ref _deckGridNext, newCap);
                            System.Array.Resize(ref _deckGridIdx, newCap);
                        }
                        int key = WallCellKey(cx, cz);
                        _deckGridHeads.TryGetValue(key, out int prevHeadPlusOne);
                        int e = _deckGridEntryCount++;
                        _deckGridNext[e] = prevHeadPlusOne - 1;
                        _deckGridIdx[e] = i;
                        _deckGridHeads[key] = e + 1;
                    }
                }
            }
        }

        private static void EnsureBoxOwnerCache()
        {
            int bCount = BuildingBoxes.Count;
            int wCount = WallBoxes.Count;
            if (!_boxByOwnerDirty && bCount == _boxOwnerLastBldg && wCount == _boxOwnerLastWall) return;
            _boxByOwnerDirty = false;
            _boxOwnerLastBldg = bCount;
            _boxOwnerLastWall = wCount;
            _boxByOwner.Clear();
            // WallBoxes first, then BuildingBoxes overwrite so BuildingBoxes retain priority matching original lookup order.
            for (int i = wCount - 1; i >= 0; i--)
                _boxByOwner[WallBoxes[i].OwnerUid] = WallBoxes[i];
            for (int i = bCount - 1; i >= 0; i--)
                _boxByOwner[BuildingBoxes[i].OwnerUid] = BuildingBoxes[i];
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticField()
        {
            SetActiveField(BattleFieldKind.Bridge, false);
        }

        public static void SetActiveField(BattleFieldKind field, bool expanded = false)
        {
            ActiveField = field;
            ExpandedField = expanded;
            Obstacles.Clear();
            WallBoxes.Clear();
            BuildingBoxes.Clear();
            WallDecks.Clear();
            WallRamps.Clear();
            GateCenters.Clear();
            _wallGridDirty = true;
            _wallGridLastCount = -1;
            _deckGridDirty = true;
            _deckGridLastCount = -1;
            _boxByOwnerDirty = true;
            _boxOwnerLastBldg = -1;
            _boxOwnerLastWall = -1;
            if (field == BattleFieldKind.Bridge)
            {
                AddBridgeCampObstacles();
                return;
            }
            if (field == BattleFieldKind.Siege || field == BattleFieldKind.Court) return;

            for (int si = -1; si <= 1; si += 2)
            {
                float s = si;
                // Outer 1280x1280 battlefield landmarks & cover clusters
                for (int i = -6; i <= 6; i++)
                {
                    float x = s * (165f + 52f * Mathf.Cos(i * 2.1f) + (Mathf.Abs(i) % 2) * 95f);
                    float z = i * 74f;
                    if (field == BattleFieldKind.Village) Obstacles.Add(new FieldObstacle { Kind = "house", X = x, Z = z, Radius = 4.4f, Size = 1.12f });
                    if (field == BattleFieldKind.Ridge || field == BattleFieldKind.Plain) Obstacles.Add(new FieldObstacle { Kind = "rock", X = x, Z = z, Radius = 3.4f, Size = 4.4f });
                    if (field == BattleFieldKind.Grove)
                    {
                        for (int j = 0; j < 4; j++)
                            Obstacles.Add(new FieldObstacle { Kind = "pine", X = x + s * j * 22f, Z = z + 14f * Mathf.Sin(j + i), Radius = 1.1f, Size = 1.75f });
                    }
                }
                if (field == BattleFieldKind.Village)
                {
                    foreach (float z in new[] { -140f, -84f, -32f, 0f, 32f, 84f, 140f })
                    {
                        foreach (float x in new[] { Mathf.Approximately(Mathf.Abs(z), 32f) ? 46f : 28f, 82f, 148f })
                            Obstacles.Add(new FieldObstacle { Kind = "house", X = x * s, Z = z, Radius = 4.2f, Size = 1.10f });
                    }
                }
                if (field == BattleFieldKind.Ridge)
                {
                    for (int i = -7; i <= 7; i++)
                    {
                        Obstacles.Add(new FieldObstacle { Kind = "rock", X = (44f - 18f * Mathf.Cos(i * 1.3f)) * s, Z = i * 32f, Radius = 3.8f, Size = 4.8f });
                        Obstacles.Add(new FieldObstacle { Kind = "rock", X = (128f + 34f * Mathf.Sin(i * 1.7f)) * s, Z = i * 48f, Radius = 4.4f, Size = 5.6f });
                    }
                }
                if (field == BattleFieldKind.Grove)
                {
                    for (int i = -7; i <= 7; i++)
                    {
                        for (int j = 0; j < 4; j++)
                        {
                            float x = 22f + j * 38f + 9f * Mathf.Cos(i * 3.2f + j);
                            if (x < 42f && i != 0 && Mathf.Abs(i) < 5) continue;
                            Obstacles.Add(new FieldObstacle { Kind = "pine", X = x * s, Z = i * 34f + 8f * Mathf.Sin(j * 3.5f + i), Radius = 1.05f, Size = 1.55f + 0.40f * Mathf.Cos(j - i) });
                        }
                    }
                }
            }
        }

        private static void AddBridgeCampObstacles()
        {
            void Add(string kind, float x, float z, float radius)
            {
                Obstacles.Add(new FieldObstacle { Kind = kind, X = x, Z = z, Radius = radius, Size = 1f });
            }

            void AddPalisade(float xStart, float xEnd, float z)
            {
                int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(xEnd - xStart) / 2.2f));
                for (int i = 0; i <= steps; i++)
                {
                    Add("palisade", Mathf.Lerp(xStart, xEnd, i / (float)steps), z, 1.15f);
                }
            }

            // Forward watchtowers
            Add("tower", -12.8f, 18.5f, 2.0f);
            Add("tower", 12.8f, 18.5f, 2.0f);
            Add("tower", -13.2f, -25.5f, 2.0f);
            Add("tower", 13.2f, -25.5f, 2.0f);

            // Forward commander pavilions & ridge tents
            Add("tent", 0.2f, 24.5f, 3.2f);
            Add("tent", -7.2f, 23.6f, 2.7f);
            Add("tent", 7.6f, 23.6f, 2.7f);
            Add("tent", -19.2f, 24.8f, 2.6f);
            Add("tent", -1.0f, -29.0f, 3.1f);
            Add("tent", -7.6f, -28.0f, 2.7f);
            Add("tent", 7.6f, -28.0f, 2.7f);

            // Forward cheval-de-frise & palisades
            Add("barricade", -6.2f, 6.2f, 1.45f);
            Add("barricade", -9.8f, 5.4f, 1.45f);
            Add("barricade", 6.4f, 6.5f, 1.45f);
            Add("barricade", 10.0f, 6.0f, 1.45f);
            Add("barricade", -6.8f, -8.8f, 1.45f);
            Add("barricade", 6.8f, -8.8f, 1.45f);
            AddPalisade(-26f, -14.0f, 18.2f);
            AddPalisade(14.0f, 26f, 18.2f);
            AddPalisade(-26f, -14.4f, -25.2f);
            AddPalisade(14.4f, 26f, -25.2f);

            // Expanded South Han Grand Camp
            Add("tower", -22f, -86f, 2.2f);
            Add("tower", 22f, -86f, 2.2f);
            Add("tower", -44f, -112f, 2.1f);
            Add("tower", 44f, -112f, 2.1f);
            Add("tent", 0f, -114f, 4.0f);
            Add("tent", -16f, -104f, 2.9f);
            Add("tent", 16f, -104f, 2.9f);
            Add("tent", -28f, -116f, 2.9f);
            Add("tent", 28f, -116f, 2.9f);
            Add("tent", -18f, -128f, 2.9f);
            Add("tent", 18f, -128f, 2.9f);
            AddPalisade(-44f, -24f, -86f);
            AddPalisade(24f, 44f, -86f);

            // Expanded North Wei Grand Fortress Camp
            Add("tower", -24f, 92f, 2.3f);
            Add("tower", 24f, 92f, 2.3f);
            Add("tower", -50f, 116f, 2.2f);
            Add("tower", 50f, 116f, 2.2f);
            Add("tent", 0f, 120f, 4.2f);
            Add("tent", -18f, 108f, 2.9f);
            Add("tent", 18f, 108f, 2.9f);
            Add("tent", -34f, 122f, 2.9f);
            Add("tent", 34f, 122f, 2.9f);
            Add("tent", -18f, 136f, 2.9f);
            Add("tent", 18f, 136f, 2.9f);
            Add("tent", -42f, 104f, 2.9f);
            Add("tent", 42f, 104f, 2.9f);
            AddPalisade(-50f, -26f, 92f);
            AddPalisade(26f, 50f, 92f);

            // West & East Flank Outposts
            Add("tower", -116f, 16f, 2.2f);
            Add("tent", -126f, 12f, 2.8f);
            Add("tent", -124f, 24f, 2.8f);
            Add("tower", 118f, -18f, 2.2f);
            Add("tent", 130f, -22f, 3.2f);
            Add("tent", 126f, -10f, 2.8f);
        }

        // Footfalls, hoofbeats and projectiles must agree on the bridge deck above the stream.
        internal static string SurfaceAt(Vector3 point)
        {
            if (HasRiverAndBridge)
            {
                if (Mathf.Abs(point.x - BridgeCenterX) <= BridgeHalfWidth + .2f &&
                    Mathf.Abs(point.z - BridgeCenterZ) <= BridgeHalfLength + .2f) return "planks";
                if (point.y < .08f && SampleGroundHeight(point.x, point.z) < WaterLevel + .05f) return "water";
                return SampleRoadDistance(point.x, point.z) <= 2.6f ? "earth" : "grass";
            }
            if (ActiveField == BattleFieldKind.Court || (ActiveField == BattleFieldKind.Siege && point.z > -4f)) return "stone";
            if (ActiveField is BattleFieldKind.Village or BattleFieldKind.Ridge) return "earth";
            return Mathf.Abs(point.x) < 10f ? "earth" : "grass";
        }

        public static bool IsWaterBlocked(float x, float z)
        {
            if (!HasRiverAndBridge) return false;
            float dist = SampleCreekSignedDist(x, z);
            if (dist > 0.2f) return false;
            bool onBridge = Mathf.Abs(x - BridgeCenterX) <= BridgeHalfWidth && Mathf.Abs(z - BridgeCenterZ) <= BridgeHalfLength;
            return !onBridge;
        }

        public static void ConstrainObstacles(ref Vector3 pos, float radius, bool isAttacker = true, bool onWallOrRamp = false)
        {
            float half = ActiveHalfExtent - 2.5f;
            pos.x = Mathf.Clamp(pos.x, -half, half);
            pos.z = Mathf.Clamp(pos.z, -half, half);
            if (!onWallOrRamp)
            {
                for (int i = 0; i < Obstacles.Count; i++)
                {
                    FieldObstacle b = Obstacles[i];
                    float dx = pos.x - b.X;
                    float dz = pos.z - b.Z;
                    float limit = b.Radius + radius;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= limit * limit) continue;
                    float d = Mathf.Sqrt(d2);
                    pos.x = b.X + (d > 0.0001f ? dx / d : 1f) * limit;
                    pos.z = b.Z + (d > 0.0001f ? dz / d : 0f) * limit;
                }
                ResolveBoxList(BuildingBoxes, ref pos, radius, isAttacker);
                ResolveWallBoxes(ref pos, radius, isAttacker);
            }
        }

        public static Vector3 WaypointAroundObstacles(Vector3 pos, Vector3 goal, float radius)
        {
            if (Obstacles.Count == 0) return goal;
            float dx = goal.x - pos.x;
            float dz = goal.z - pos.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < 0.3f) return goal;
            float nearest = Mathf.Min(11f, d);
            Vector3 result = goal;
            for (int i = 0; i < Obstacles.Count; i++)
            {
                FieldObstacle b = Obstacles[i];
                float x = b.X - pos.x;
                float z = b.Z - pos.z;
                float forward = (dx * x + dz * z) / d;
                float side = (dx * z - dz * x) / d;
                float gap = b.Radius + radius + 0.42f;
                if (forward <= 0f || forward > nearest || Mathf.Abs(side) > gap) continue;
                nearest = forward;
                float detour = (side > 0f ? -1f : 1f) * (gap + 0.78f);
                result = new Vector3(b.X - dz / d * detour, goal.y, b.Z + dx / d * detour);
            }
            return result;
        }

        public static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.0001f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float RidgedFbm(float x, float z)
        {
            float sum = 0f;
            float amp = 0.56f;
            float freq = 0.028f;
            for (int i = 0; i < 4; i++)
            {
                float n = Mathf.PerlinNoise(x * freq + 17.3f + i * 31.1f, z * freq + 9.7f + i * 47.2f);
                float r = 1f - Mathf.Abs(n * 2f - 1f);
                sum += r * r * amp;
                freq *= 2.08f;
                amp *= 0.48f;
            }
            return sum;
        }

        public static float SampleRoadCenterX(float z)
        {
            return Mathf.Sin((z - BridgeCenterZ) * 0.042f) * 3.8f;
        }

        public static float SampleRoadDistance(float x, float z)
        {
            return Mathf.Abs(x - SampleRoadCenterX(z));
        }

        public static float SampleCreekCenterZ(float x)
        {
            return BridgeCenterZ + Mathf.Sin(x * 0.075f) * 2.2f + x * 0.08f;
        }

        public static float SampleCreekHalfWidth(float x)
        {
            // Slightly narrower right beneath the arched wooden bridge so both stone abutments anchor firmly into dry dirt banks
            float bridgePinch = Mathf.Exp(-(x * x) / 36f) * 0.65f;
            return 3.05f - bridgePinch + 0.75f * Mathf.Sin(x * 0.13f + 0.8f);
        }

        public static float SampleCreekSignedDist(float x, float z)
        {
            return Mathf.Abs(z - SampleCreekCenterZ(x)) - SampleCreekHalfWidth(x);
        }

        public static float SampleGroundHeight(float x, float z)
        {
            if (ActiveField != BattleFieldKind.Bridge)
            {
                return SampleAlternateFieldHeight(ActiveField, x, z);
            }
            float absX = Mathf.Abs(x);
            float absZ = Mathf.Abs(z);

            // Vast 800x800m river-valley battlefield plain:
            //   - Central bridgehead & forward staging (|x| < 32, |z| < 40) stays clean and flat for infantry & bridge crossing
            //   - Broad cavalry flanking plains & terraced loess foothills (|x| = 36..240m)
            //   - Towering distant mountain ranges around the 400m perimeter (|x|,|z| = 210..400m)
            float valleyT = SmoothStep(36f, 185f, absX);
            float ridgeNoise = RidgedFbm(x * 0.45f, z * 0.45f);
            float broadNoise = Mathf.PerlinNoise(x * 0.0065f + 5.4f, z * 0.0065f + 13.7f) * 0.65f
                             + Mathf.PerlinNoise(x * 0.016f + 21.1f, z * 0.016f + 3.2f) * 0.35f;
            float ridge = valleyT * (14.5f * broadNoise + 10.5f * ridgeNoise + 2.8f);

            // Scenic grand mountain ring framing the 800m valley horizon
            float outerX = SmoothStep(195f, 395f, absX);
            float outerZ = SmoothStep(190f, 395f, absZ);
            float perimeter = Mathf.Max(outerX, outerZ);
            float peaks = perimeter * perimeter * (38.0f * broadNoise + 24.0f * ridgeNoise + 10.0f);

            // Commanding terraced plateaus for North Wei & South Han rear main camps (z = +-65..185m)
            float northRise = SmoothStep(46f, 155f, z);
            float southRise = SmoothStep(58f, 175f, -z);
            float campTerrace = northRise * (4.8f + 3.6f * ridgeNoise) + southRise * (3.2f + 2.4f * ridgeNoise);

            // Gentle organic steppe roll across the vast valley floor
            float nLow = Mathf.PerlinNoise(x * 0.018f + 4.1f, z * 0.018f + 12.6f) - 0.5f;
            float nMid = Mathf.PerlinNoise(x * 0.065f + 29.4f, z * 0.065f + 6.8f) - 0.5f;
            float roll = nLow * (1.6f + valleyT * 5.2f) + nMid * (0.45f + valleyT * 1.6f);

            // Flatten along the central loess highway across the bridge & rear camps
            float roadDist = SampleRoadDistance(x, z);
            float roadFlat = SmoothStep(4.0f, 18.0f, roadDist);
            float nearMask = 1f - SmoothStep(135f, 235f, absZ);
            float h = (ridge + campTerrace + peaks + roll) * Mathf.Lerp(1f, 0.14f + 0.86f * roadFlat, nearMask);

            // Continuous distant northern/southern mountain passes beyond the rear camps
            float farPass = SmoothStep(210f, 395f, absZ);
            h += farPass * farPass * (18.0f * ridgeNoise + 6.0f);

            // Carve shallow, fordable pebble river meandering across ±270m of the valley
            float creekDist = Mathf.Abs(z - SampleCreekCenterZ(x));
            float creekHalf = SampleCreekHalfWidth(x);
            float bankMask = 1f - SmoothStep(creekHalf * 0.35f, creekHalf + 2.6f, creekDist);
            float valleyMask = 1f - SmoothStep(175f, 285f, absX);
            float bedTarget = WaterLevel - 0.36f + nMid * 0.07f;
            h = Mathf.Lerp(h, bedTarget, bankMask * valleyMask);

            return h;
        }

        private static float SampleAlternateFieldHeight(BattleFieldKind field, float x, float z)
        {
            if (field == BattleFieldKind.Court) return 0f;
            float baseElev = 1.35f * Mathf.Sin(x * 0.022f) * Mathf.Cos(z * 0.019f)
                           + 0.65f * Mathf.Sin(z * 0.048f + x * 0.018f)
                           + 0.25f * Mathf.Cos(x * 0.095f - z * 0.085f);
            float maxAbs = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
            if (field == BattleFieldKind.Siege)
            {
                float gateFlat = 1f - SmoothStep(95f, 240f, maxAbs);
                float wallRim = maxAbs > 240f ? SmoothStep(240f, 625f, maxAbs) : 0f;
                float rimTerm = wallRim > 0.0001f ? wallRim * wallRim * (42f * RidgedFbm(x * 0.35f, z * 0.35f) + 14f) : 0f;
                return (baseElev * 0.42f + rimTerm) * (1f - gateFlat * 0.94f);
            }
            float outer = maxAbs > 360f ? SmoothStep(360f, 632f, maxAbs) : 0f;
            float rim = outer > 0.0001f ? outer * outer * (36.0f * RidgedFbm(x * 0.35f, z * 0.35f) + 14.0f) : 0f;
            switch (field)
            {
                case BattleFieldKind.Ridge:
                    float gorge = Mathf.Pow(Mathf.Max(0f, Mathf.Abs(x) - 24f), 1.08f) * 0.065f * (0.85f + 0.25f * Mathf.Sin(z * 0.028f));
                    return baseElev + gorge + 2.4f * Mathf.Cos(z * 0.022f) * Mathf.Cos(x * 0.018f) + rim * 1.2f;
                case BattleFieldKind.Grove:
                    return baseElev + 1.85f * Mathf.Sin(x * 0.028f) * Mathf.Cos(z * 0.022f) + rim * 0.85f;
                case BattleFieldKind.Village:
                    return baseElev * 0.40f + rim * 0.65f;
                default: // Plain
                    return baseElev * 1.05f + rim * 0.72f;
            }
        }

        /// <summary>Walkable surface height for heroes and soldiers (smoothly rides over the arched wooden bridge deck).</summary>
        public static float SampleHeight(float x, float z)
        {
            float ground = SampleGroundHeight(x, z);
            if (!HasRiverAndBridge) return ground;
            float dx = Mathf.Abs(x - BridgeCenterX);
            float dz = z - BridgeCenterZ;
            if (dx <= BridgeHalfWidth && Mathf.Abs(dz) <= BridgeHalfLength)
            {
                float t = dz / BridgeHalfLength;
                float deck = Mathf.Max(0f, 1f - t * t) * BridgeArchHeight + 0.18f;
                if (deck > ground) return deck;
            }
            return ground;
        }

        // Aim for the near ramp first. Direct paths to the bridge centre catch the outside of the rails.
        public static Vector3 BridgeWaypoint(Vector3 position, Vector3 goal, float lane)
        {
            float z = position.z - BridgeCenterZ;
            float end = goal.z - BridgeCenterZ;
            bool onSpan = Mathf.Abs(z) <= BridgeHalfLength;
            bool onDeck = onSpan && Mathf.Abs(position.x) <= BridgeHalfWidth;
            bool goalOnDeck = Mathf.Abs(end) <= BridgeHalfLength && Mathf.Abs(goal.x) <= BridgeHalfWidth;
            if (onDeck)
            {
                if (goalOnDeck) return goal;
                float exit = Mathf.Abs(end) > BridgeHalfLength ? Mathf.Sign(end) : Mathf.Sign(z);
                goal.x = Mathf.Lerp(lane, Mathf.Clamp(goal.x, -2.5f, 2.5f), 0.25f);
                goal.z = BridgeCenterZ + exit * (BridgeHalfLength + 1.4f);
            }
            else if (onSpan)
            {
                // A soldier in the shallow ford must get clear of the railing before moving inwards.
                if (!goalOnDeck && position.x * goal.x > 0f && Mathf.Abs(goal.x) > BridgeHalfWidth) return goal;
                goal.x = Mathf.Sign(position.x) * 4.7f;
                goal.z = BridgeCenterZ + Mathf.Sign(goalOnDeck ? z : end) * (BridgeHalfLength + 1.6f);
            }
            else if (goalOnDeck || (z * end < 0f && Mathf.Abs(position.x) < 9f))
            {
                float side = Mathf.Sign(z);
                goal.x = lane;
                goal.z = BridgeCenterZ + side * (Mathf.Abs(position.x) > 2.8f
                    ? BridgeHalfLength + 1.2f : BridgeHalfLength - 2.2f);
            }
            return goal;
        }

        public static bool IsSegmentBlockedByWall(Vector3 a, Vector3 b, bool isAttacker = true)
        {
            int count = WallBoxes.Count;
            if (count == 0) return false;
            if (count <= 24)
            {
                for (int i = 0; i < count; i++)
                {
                    if (WallBoxes[i].BlocksOnlyAttacker && !isAttacker) continue;
                    if (SegmentIntersectsWallBox(a.x, a.z, b.x, b.z, WallBoxes[i])) return true;
                }
                return false;
            }

            EnsureWallGrid();
            float segMinX = a.x < b.x ? a.x : b.x;
            float segMaxX = a.x > b.x ? a.x : b.x;
            float segMinZ = a.z < b.z ? a.z : b.z;
            float segMaxZ = a.z > b.z ? a.z : b.z;
            // O(1) global city-wall AABB reject (eliminates 100% of outside-city checks!)
            if (segMaxX < _wallMinX || segMinX > _wallMaxX || segMaxZ < _wallMinZ || segMinZ > _wallMaxZ)
                return false;

            if (++_wallQueryStamp >= int.MaxValue - 16)
            {
                System.Array.Clear(_wallVisitedStamp, 0, _wallVisitedStamp.Length);
                _wallQueryStamp = 1;
            }
            int stamp = _wallQueryStamp;

            float cMinX = segMinX > _wallMinX ? segMinX : _wallMinX;
            float cMaxX = segMaxX < _wallMaxX ? segMaxX : _wallMaxX;
            float cMinZ = segMinZ > _wallMinZ ? segMinZ : _wallMinZ;
            float cMaxZ = segMaxZ < _wallMaxZ ? segMaxZ : _wallMaxZ;
            int minCx = Mathf.FloorToInt(cMinX * InvWallGridCell);
            int maxCx = Mathf.FloorToInt(cMaxX * InvWallGridCell);
            int minCz = Mathf.FloorToInt(cMinZ * InvWallGridCell);
            int maxCz = Mathf.FloorToInt(cMaxZ * InvWallGridCell);

            if ((maxCx - minCx + 1) * (maxCz - minCz + 1) <= 16)
            {
                for (int cz = minCz; cz <= maxCz; cz++)
                {
                    for (int cx = minCx; cx <= maxCx; cx++)
                    {
                        if (SegmentHitsWallCell(cx, cz, a.x, a.z, b.x, b.z, isAttacker, stamp))
                            return true;
                    }
                }
                return false;
            }

            // 2D Amanatides & Woo grid DDA traversal along segment a -> b
            float ax = a.x, az = a.z, bx = b.x, bz = b.z;
            int curCx = Mathf.FloorToInt(ax * InvWallGridCell);
            int curCz = Mathf.FloorToInt(az * InvWallGridCell);
            int endCx = Mathf.FloorToInt(bx * InvWallGridCell);
            int endCz = Mathf.FloorToInt(bz * InvWallGridCell);
            float dx = bx - ax, dz = bz - az;
            int stepX = dx >= 0f ? 1 : -1;
            int stepZ = dz >= 0f ? 1 : -1;
            float tDeltaX = Mathf.Abs(dx) > 0.00001f ? WallGridCell / Mathf.Abs(dx) : float.PositiveInfinity;
            float tDeltaZ = Mathf.Abs(dz) > 0.00001f ? WallGridCell / Mathf.Abs(dz) : float.PositiveInfinity;
            float nextBoundaryX = (curCx + (stepX > 0 ? 1 : 0)) * WallGridCell;
            float nextBoundaryZ = (curCz + (stepZ > 0 ? 1 : 0)) * WallGridCell;
            float tMaxX = Mathf.Abs(dx) > 0.00001f ? (nextBoundaryX - ax) / dx : float.PositiveInfinity;
            float tMaxZ = Mathf.Abs(dz) > 0.00001f ? (nextBoundaryZ - az) / dz : float.PositiveInfinity;

            int maxSteps = Mathf.Abs(endCx - curCx) + Mathf.Abs(endCz - curCz) + 2;
            for (int step = 0; step <= maxSteps; step++)
            {
                if (curCx >= minCx && curCx <= maxCx && curCz >= minCz && curCz <= maxCz)
                {
                    if (SegmentHitsWallCell(curCx, curCz, ax, az, bx, bz, isAttacker, stamp))
                        return true;
                }
                if (curCx == endCx && curCz == endCz) break;
                if (tMaxX < tMaxZ)
                {
                    curCx += stepX;
                    tMaxX += tDeltaX;
                }
                else
                {
                    curCz += stepZ;
                    tMaxZ += tDeltaZ;
                }
            }
            return false;
        }

        private static bool SegmentHitsWallCell(int cx, int cz, float ax, float az, float bx, float bz, bool isAttacker, int stamp)
        {
            if (!_wallGridHeads.TryGetValue(WallCellKey(cx, cz), out int headPlusOne)) return false;
            int cur = headPlusOne - 1;
            while (cur >= 0)
            {
                int idx = _wallGridBoxIdx[cur];
                cur = _wallGridNext[cur];
                if (_wallVisitedStamp[idx] == stamp) continue;
                _wallVisitedStamp[idx] = stamp;
                WallBox w = WallBoxes[idx];
                if (w.BlocksOnlyAttacker && !isAttacker) continue;
                if (SegmentIntersectsWallBox(ax, az, bx, bz, in w)) return true;
            }
            return false;
        }

        private static bool SegmentIntersectsWallBox(float ax, float az, float bx, float bz, in WallBox w)
        {
            // Transform segment endpoints into WallBox local space (inverse Y rotation)
            float dax = ax - w.Cx, daz = az - w.Cz;
            float dbx = bx - w.Cx, dbz = bz - w.Cz;
            float lax = dax * w.CosY - daz * w.SinY;
            float laz = dax * w.SinY + daz * w.CosY;
            float lbx = dbx * w.CosY - dbz * w.SinY;
            float lbz = dbx * w.SinY + dbz * w.CosY;

            float dx = lbx - lax, dz = lbz - laz;
            float tMin = 0f, tMax = 1f;
            if (!SlabCheck(lax, dx, w.HalfX, ref tMin, ref tMax)) return false;
            if (!SlabCheck(laz, dz, w.HalfZ, ref tMin, ref tMax)) return false;
            return tMax >= tMin;
        }

        private static bool SlabCheck(float start, float delta, float half, ref float tMin, ref float tMax)
        {
            if (Mathf.Abs(delta) < 0.00001f)
                return start >= -half && start <= half;
            float inv = 1f / delta;
            float t1 = (-half - start) * inv;
            float t2 = (half - start) * inv;
            if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            return tMin <= tMax;
        }

        /// <summary>
        /// If a unit's straight line to its target crosses an intact city wall, guide it
        /// toward the nearest gate_main archway center first so armies never headbutt walls.
        /// </summary>
        public static Vector3 GuideAroundCityWalls(Vector3 from, Vector3 goal, bool isAttacker = true)
        {
            if (WallBoxes.Count == 0 || GateCenters.Count == 0) return goal;
            if (!IsSegmentBlockedByWall(from, goal, isAttacker)) return goal;

            int bestIdx = -1;
            float bestCost = float.MaxValue;
            for (int i = 0; i < GateCenters.Count; i++)
            {
                Vector3 g = GateCenters[i];
                float d1 = Mathf.Sqrt((g.x - from.x) * (g.x - from.x) + (g.z - from.z) * (g.z - from.z));
                float d2 = Mathf.Sqrt((goal.x - g.x) * (goal.x - g.x) + (goal.z - g.z) * (goal.z - g.z));
                float c = d1 + d2;
                if (c < bestCost) { bestCost = c; bestIdx = i; }
            }
            if (bestIdx < 0) return goal;
            Vector3 gate = GateCenters[bestIdx];
            float distSq = (gate.x - from.x) * (gate.x - from.x) + (gate.z - from.z) * (gate.z - from.z);
            return distSq <= 2.2f * 2.2f ? goal : new Vector3(gate.x, goal.y, gate.z);
        }

        public static Vector2 ClosestPointOnBoxXZ(in WallBox w, Vector3 pos)
        {
            float wx = pos.x - w.Cx;
            float wz = pos.z - w.Cz;
            float lx = wx * w.CosY - wz * w.SinY;
            float lz = wx * w.SinY + wz * w.CosY;
            float clx = Mathf.Clamp(lx, -w.HalfX, w.HalfX);
            float clz = Mathf.Clamp(lz, -w.HalfZ, w.HalfZ);
            return new Vector2(
                w.Cx + clx * w.CosY + clz * w.SinY,
                w.Cz - clx * w.SinY + clz * w.CosY);
        }

        public static float DistanceToBoxXZ(in WallBox w, Vector3 pos)
        {
            Vector2 cp = ClosestPointOnBoxXZ(in w, pos);
            float dx = pos.x - cp.x;
            float dz = pos.z - cp.y;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static bool TryGetBuildingBox(int ownerUid, out WallBox box)
        {
            EnsureBoxOwnerCache();
            return _boxByOwner.TryGetValue(ownerUid, out box);
        }

        /// <summary>
        /// Computes a tight 2D AABB/OBB from actual Renderer.bounds (excluding VFX/lines/rings)
        /// padded outward by margin (default 0.30m) so soldiers & hero NEVER clip into buildings.
        /// </summary>
        public static bool TryComputeBuildingBoundsXZ(GameObject go, float margin, out Vector3 worldCenter, out Vector2 halfExtents)
        {
            worldCenter = go.transform.position;
            halfExtents = Vector2.zero;
            bool hasAny = false;
            Bounds total = default;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                string n = r.gameObject.name;
                if (n.Contains("Ring") || n.Contains("Debug") || n.Contains("Shadow")) continue;
                if (!hasAny) { total = r.bounds; hasAny = true; }
                else total.Encapsulate(r.bounds);
            }
            if (!hasAny) return false;
            worldCenter = new Vector3(total.center.x, 0f, total.center.z);
            halfExtents = new Vector2(Mathf.Max(0.4f, total.extents.x + margin), Mathf.Max(0.4f, total.extents.z + margin));
            return true;
        }

        public static void ResolveWallBoxes(ref Vector3 pos, float radius, bool isAttacker = true)
        {
            int count = WallBoxes.Count;
            if (count == 0) return;
            if (count <= 24)
            {
                ResolveBoxList(WallBoxes, ref pos, radius, isAttacker);
                return;
            }

            EnsureWallGrid();
            for (int pass = 0; pass < 2; pass++)
            {
                if (++_wallQueryStamp >= int.MaxValue - 16)
                {
                    System.Array.Clear(_wallVisitedStamp, 0, _wallVisitedStamp.Length);
                    _wallQueryStamp = 1;
                }
                int stamp = _wallQueryStamp;
                int minX = Mathf.FloorToInt((pos.x - radius - 0.5f) * InvWallGridCell);
                int maxX = Mathf.FloorToInt((pos.x + radius + 0.5f) * InvWallGridCell);
                int minZ = Mathf.FloorToInt((pos.z - radius - 0.5f) * InvWallGridCell);
                int maxZ = Mathf.FloorToInt((pos.z + radius + 0.5f) * InvWallGridCell);
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        if (!_wallGridHeads.TryGetValue(WallCellKey(cx, cz), out int headPlusOne)) continue;
                        int cur = headPlusOne - 1;
                        while (cur >= 0)
                        {
                            int idx = _wallGridBoxIdx[cur];
                            cur = _wallGridNext[cur];
                            if (_wallVisitedStamp[idx] == stamp) continue;
                            _wallVisitedStamp[idx] = stamp;
                            WallBox w = WallBoxes[idx];
                            if (w.BlocksOnlyAttacker && !isAttacker) continue;
                            PushOutOneBox(in w, ref pos, radius);
                        }
                    }
                }
            }
        }

        private static void PushOutOneBox(in WallBox w, ref Vector3 pos, float radius)
        {
            float wx = pos.x - w.Cx;
            float wz = pos.z - w.Cz;
            float lx = wx * w.CosY - wz * w.SinY;
            float lz = wx * w.SinY + wz * w.CosY;
            float ex = w.HalfX + radius;
            float ez = w.HalfZ + radius;
            if (Mathf.Abs(lx) >= ex || Mathf.Abs(lz) >= ez) return;
            float penX = ex - Mathf.Abs(lx);
            float penZ = ez - Mathf.Abs(lz);
            if (penX < penZ)
                lx = lx >= 0f ? ex : -ex;
            else
                lz = lz >= 0f ? ez : -ez;
            pos.x = w.Cx + lx * w.CosY + lz * w.SinY;
            pos.z = w.Cz - lx * w.SinY + lz * w.CosY;
        }

        private static void ResolveBoxList(List<WallBox> boxes, ref Vector3 pos, float radius, bool isAttacker)
        {
            if (boxes.Count == 0) return;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < boxes.Count; i++)
                {
                    WallBox w = boxes[i];
                    if (w.BlocksOnlyAttacker && !isAttacker) continue;
                    float wx = pos.x - w.Cx;
                    float wz = pos.z - w.Cz;
                    // World -> local (rotate by -yaw)
                    float lx = wx * w.CosY - wz * w.SinY;
                    float lz = wx * w.SinY + wz * w.CosY;

                    float clx = Mathf.Clamp(lx, -w.HalfX, w.HalfX);
                    float clz = Mathf.Clamp(lz, -w.HalfZ, w.HalfZ);
                    float dx = lx - clx;
                    float dz = lz - clz;
                    float d2 = dx * dx + dz * dz;

                    if (d2 >= radius * radius) continue;

                    float pushLx = 0f, pushLz = 0f;
                    if (d2 > 0.000001f)
                    {
                        float d = Mathf.Sqrt(d2);
                        float pen = radius - d;
                        pushLx = (dx / d) * pen;
                        pushLz = (dz / d) * pen;
                    }
                    else
                    {
                        // Inside the box: push out along minimum penetration axis (smooth slide!)
                        float px = w.HalfX - Mathf.Abs(lx) + radius;
                        float pz = w.HalfZ - Mathf.Abs(lz) + radius;
                        if (px < pz) pushLx = lx >= 0f ? px : -px;
                        else pushLz = lz >= 0f ? pz : -pz;
                    }
                    // Local -> world (rotate by +yaw)
                    pos.x += pushLx * w.CosY + pushLz * w.SinY;
                    pos.z += -pushLx * w.SinY + pushLz * w.CosY;
                }
            }
        }

        /// <summary>
        /// State-driven walkable wall & stair ramp solver:
        /// - Cavalry (isMounted == true) are STRICTLY forbidden from ramps and walls.
        /// - Ground WallBox bypass ONLY occurs when unit is explicitly inside a WallRamp or flagged isOnWall (never bare y >= 1.2m!).
        /// - Knockback while on a WallDeck is clamped strictly inside the deck edges so units never drop into a WallBox.
        /// - When a supporting WallDeck is destroyed/removed, returns false and clears flags so the unit drops safely to ground y = 0.
        /// </summary>
        public static bool TryStepWallNavigation(ref Vector3 pos, float radius, bool isMounted, ref bool isOnWall, ref bool isOnRamp, int entityId = 0)
        {
            if (isMounted || (WallDecks.Count == 0 && WallRamps.Count == 0))
            {
                if (entityId != 0) ReleaseSingleFileRamp(entityId);
                isOnWall = false;
                isOnRamp = false;
                return false;
            }

            bool wasOnRamp = isOnRamp;

            // Phase 1: check inclined stair ramps first (smooth ground <-> wall transition)
            for (int i = 0; i < WallRamps.Count; i++)
            {
                WallRamp r = WallRamps[i];
                float wx = pos.x - r.Cx;
                float wz = pos.z - r.Cz;
                float lx = wx * r.CosY - wz * r.SinY;
                float lz = wx * r.SinY + wz * r.CosY;

                // Allow gentle entry at bottom (-HalfLen - 0.35) and top lip (+HalfLen + 0.55)
                if (Mathf.Abs(lx) > r.HalfW + 0.35f) continue;
                if (lz < -r.HalfLen - 0.35f || lz > r.HalfLen + 0.55f) continue;

                // If unit is already walking squarely on a WallDeck behind the ramp lip, let them stay on the deck seamlessly
                if (isOnWall && !wasOnRamp && lz > r.HalfLen + 0.15f)
                    continue;

                // Enforce strict single-file climbing on scaling ladders!
                if (r.IsSingleFile && entityId != 0)
                {
                    // Once the climber crests the top lip onto an intact WallDeck, release the ladder immediately
                    // so fighting near the parapet never deadlocks the soldiers waiting below!
                    if (lz >= r.HalfLen - 0.12f && (wasOnRamp || r.ActiveOccupantId == entityId) && IsPointInsideAnyDeckXZ(pos))
                    {
                        if (r.ActiveOccupantId == entityId)
                        {
                            r.ActiveOccupantId = 0;
                            WallRamps[i] = r;
                        }
                        continue;
                    }
                    if (r.ActiveOccupantId != 0 && r.ActiveOccupantId != entityId)
                    {
                        // Hold waiting soldier cleanly at the ladder entrance until the climber clears the top!
                        float holdLz = lz < 0f ? -r.HalfLen - 0.45f : r.HalfLen + 0.65f;
                        pos.x = r.Cx + lx * r.CosY + holdLz * r.SinY;
                        pos.z = r.Cz - lx * r.SinY + holdLz * r.CosY;
                        return false;
                    }
                    r.ActiveOccupantId = entityId;
                    WallRamps[i] = r;
                }

                float t = Mathf.Clamp01((lz + r.HalfLen) / Mathf.Max(0.01f, r.HalfLen * 2f));
                pos.y = Mathf.Lerp(r.BottomY, r.TopY, t);

                // Clamp laterally inside stair width (tightly centered on single-file ladders so climbers hug the wooden rungs!)
                float maxLx = r.IsSingleFile
                    ? 0.12f
                    : Mathf.Max(0.25f, r.HalfW - Mathf.Min(radius * 0.45f, 0.32f));
                if (Mathf.Abs(lx) > maxLx)
                {
                    lx = Mathf.Sign(lx) * maxLx;
                    pos.x = r.Cx + lx * r.CosY + lz * r.SinY;
                    pos.z = r.Cz - lx * r.SinY + lz * r.CosY;
                }

                if (t >= 0.85f) { isOnWall = true; isOnRamp = true; }
                else if (t <= 0.12f) { isOnWall = false; isOnRamp = true; }
                else { isOnRamp = true; }
                return true;
            }

            // Left all ramps -> release any single-file scaling ladder held by this unit!
            if (entityId != 0 && wasOnRamp) ReleaseSingleFileRamp(entityId);

            // Phase 2: outside ramps — resolve walkable WallDeck containment & edge-clamp via O(1) DeckGrid!
            if (isOnWall || wasOnRamp)
            {
                int deckCount = WallDecks.Count;
                if (deckCount > 0)
                {
                    EnsureDeckGrid();
                    if (pos.x >= _deckMinX && pos.x <= _deckMaxX && pos.z >= _deckMinZ && pos.z <= _deckMaxZ)
                    {
                        if (++_deckQueryStamp >= int.MaxValue - 16)
                        {
                            System.Array.Clear(_deckVisitedStamp, 0, _deckVisitedStamp.Length);
                            _deckQueryStamp = 1;
                        }
                        int stamp = _deckQueryStamp;
                        int cx0 = Mathf.FloorToInt((pos.x - 1.5f) * InvWallGridCell);
                        int cx1 = Mathf.FloorToInt((pos.x + 1.5f) * InvWallGridCell);
                        int cz0 = Mathf.FloorToInt((pos.z - 1.5f) * InvWallGridCell);
                        int cz1 = Mathf.FloorToInt((pos.z + 1.5f) * InvWallGridCell);

                        int bestIdx = -1;
                        float bestEdgeDistSq = 1.45f * 1.45f;
                        float bestClx = 0f, bestClz = 0f;

                        for (int cz = cz0; cz <= cz1; cz++)
                        {
                            for (int cx = cx0; cx <= cx1; cx++)
                            {
                                if (!_deckGridHeads.TryGetValue(WallCellKey(cx, cz), out int headPlusOne)) continue;
                                int cur = headPlusOne - 1;
                                while (cur >= 0)
                                {
                                    int idx = _deckGridIdx[cur];
                                    cur = _deckGridNext[cur];
                                    if (_deckVisitedStamp[idx] == stamp) continue;
                                    _deckVisitedStamp[idx] = stamp;

                                    WallDeck d = WallDecks[idx];
                                    float wx = pos.x - d.Cx;
                                    float wz = pos.z - d.Cz;
                                    float lx = wx * d.CosY - wz * d.SinY;
                                    float lz = wx * d.SinY + wz * d.CosY;
                                    if (Mathf.Abs(lx) <= d.HalfX + 0.04f && Mathf.Abs(lz) <= d.HalfZ + 0.04f)
                                    {
                                        pos.y = d.DeckY;
                                        isOnWall = true;
                                        isOnRamp = false;
                                        return true;
                                    }

                                    float clx = Mathf.Clamp(lx, -d.HalfX, d.HalfX);
                                    float clz = Mathf.Clamp(lz, -d.HalfZ, d.HalfZ);
                                    float dx = lx - clx;
                                    float dz = lz - clz;
                                    float eSq = dx * dx + dz * dz;
                                    if (eSq < bestEdgeDistSq)
                                    {
                                        bestEdgeDistSq = eSq;
                                        bestIdx = idx;
                                        bestClx = clx;
                                        bestClz = clz;
                                    }
                                }
                            }
                        }

                        // Only clamp back onto the wall if we were truly on the wall (or stepped off ramp TOP, not ramp bottom!)
                        if (bestIdx >= 0 && (isOnWall || pos.y >= 1.5f))
                        {
                            WallDeck bd = WallDecks[bestIdx];
                            float inset = Mathf.Min(radius * 0.4f, 0.25f);
                            float maxHx = Mathf.Max(0.25f, bd.HalfX - inset);
                            float maxHz = Mathf.Max(0.25f, bd.HalfZ - inset);
                            float cxL = Mathf.Clamp(bestClx, -maxHx, maxHx);
                            float czL = Mathf.Clamp(bestClz, -maxHz, maxHz);
                            pos.x = bd.Cx + cxL * bd.CosY + czL * bd.SinY;
                            pos.z = bd.Cz - cxL * bd.SinY + czL * bd.CosY;
                            pos.y = bd.DeckY;
                            isOnWall = true;
                            isOnRamp = false;
                            return true;
                        }
                    }
                }

                // Exited bottom of ramp OR supporting wall was destroyed -> drop cleanly back to ground y = 0!
                isOnWall = false;
                isOnRamp = false;
                return false;
            }

            return false;
        }

        public static bool IsPointSupportedByWall(Vector3 pos, float maxEdgeDist = 1.45f)
        {
            float maxSq = maxEdgeDist * maxEdgeDist;
            if (WallDecks.Count > 0)
            {
                EnsureDeckGrid();
                if (pos.x >= _deckMinX - maxEdgeDist && pos.x <= _deckMaxX + maxEdgeDist &&
                    pos.z >= _deckMinZ - maxEdgeDist && pos.z <= _deckMaxZ + maxEdgeDist)
                {
                    if (++_deckQueryStamp >= int.MaxValue - 16)
                    {
                        System.Array.Clear(_deckVisitedStamp, 0, _deckVisitedStamp.Length);
                        _deckQueryStamp = 1;
                    }
                    int stamp = _deckQueryStamp;
                    int cx0 = Mathf.FloorToInt((pos.x - maxEdgeDist) * InvWallGridCell);
                    int cx1 = Mathf.FloorToInt((pos.x + maxEdgeDist) * InvWallGridCell);
                    int cz0 = Mathf.FloorToInt((pos.z - maxEdgeDist) * InvWallGridCell);
                    int cz1 = Mathf.FloorToInt((pos.z + maxEdgeDist) * InvWallGridCell);
                    for (int cz = cz0; cz <= cz1; cz++)
                    {
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            if (!_deckGridHeads.TryGetValue(WallCellKey(cx, cz), out int headPlusOne)) continue;
                            int cur = headPlusOne - 1;
                            while (cur >= 0)
                            {
                                int idx = _deckGridIdx[cur];
                                cur = _deckGridNext[cur];
                                if (_deckVisitedStamp[idx] == stamp) continue;
                                _deckVisitedStamp[idx] = stamp;
                                WallDeck d = WallDecks[idx];
                                float wx = pos.x - d.Cx;
                                float wz = pos.z - d.Cz;
                                float lx = wx * d.CosY - wz * d.SinY;
                                float lz = wx * d.SinY + wz * d.CosY;
                                float clx = Mathf.Clamp(lx, -d.HalfX, d.HalfX);
                                float clz = Mathf.Clamp(lz, -d.HalfZ, d.HalfZ);
                                float dx = lx - clx;
                                float dz = lz - clz;
                                if (dx * dx + dz * dz <= maxSq) return true;
                            }
                        }
                    }
                }
            }
            for (int i = 0; i < WallRamps.Count; i++)
            {
                WallRamp r = WallRamps[i];
                float wx = pos.x - r.Cx;
                float wz = pos.z - r.Cz;
                float lx = wx * r.CosY - wz * r.SinY;
                float lz = wx * r.SinY + wz * r.CosY;
                if (Mathf.Abs(lx) <= r.HalfW + 0.4f && Mathf.Abs(lz) <= r.HalfLen + 0.6f) return true;
            }
            return false;
        }

        private static bool IsPointInsideAnyDeckXZ(Vector3 pos)
        {
            if (WallDecks.Count == 0) return false;
            EnsureDeckGrid();
            if (pos.x < _deckMinX || pos.x > _deckMaxX || pos.z < _deckMinZ || pos.z > _deckMaxZ) return false;
            int cx = Mathf.FloorToInt(pos.x * InvWallGridCell);
            int cz = Mathf.FloorToInt(pos.z * InvWallGridCell);
            if (!_deckGridHeads.TryGetValue(WallCellKey(cx, cz), out int headPlusOne)) return false;
            int cur = headPlusOne - 1;
            while (cur >= 0)
            {
                WallDeck d = WallDecks[_deckGridIdx[cur]];
                cur = _deckGridNext[cur];
                float wx = pos.x - d.Cx;
                float wz = pos.z - d.Cz;
                float lx = wx * d.CosY - wz * d.SinY;
                float lz = wx * d.SinY + wz * d.CosY;
                if (Mathf.Abs(lx) <= d.HalfX + 0.08f && Mathf.Abs(lz) <= d.HalfZ + 0.08f)
                    return true;
            }
            return false;
        }

        public static void ReleaseSingleFileRamp(int entityId)
        {
            if (entityId == 0) return;
            for (int i = 0; i < WallRamps.Count; i++)
            {
                if (WallRamps[i].ActiveOccupantId == entityId)
                {
                    var r = WallRamps[i];
                    r.ActiveOccupantId = 0;
                    WallRamps[i] = r;
                }
            }
        }

        public static float GetRampClimbSpeed(Vector3 pos, out bool isLadder, out Vector3 ladderForward)
        {
            isLadder = false;
            ladderForward = Vector3.forward;
            for (int i = 0; i < WallRamps.Count; i++)
            {
                WallRamp r = WallRamps[i];
                float wx = pos.x - r.Cx;
                float wz = pos.z - r.Cz;
                float lx = wx * r.CosY - wz * r.SinY;
                float lz = wx * r.SinY + wz * r.CosY;
                if (Mathf.Abs(lx) <= r.HalfW + 0.40f && lz >= -r.HalfLen - 0.40f && lz <= r.HalfLen + 0.45f)
                {
                    isLadder = r.IsSingleFile || r.ClimbSpeed > 0.01f;
                    ladderForward = new Vector3(r.SinY, 0f, r.CosY);
                    return r.ClimbSpeed;
                }
            }
            return 0f;
        }

        public static bool IsLadderOccupiedByOther(Vector3 pos, int entityId)
        {
            if (entityId == 0) return false;
            for (int i = 0; i < WallRamps.Count; i++)
            {
                WallRamp r = WallRamps[i];
                if (!r.IsSingleFile || r.ActiveOccupantId == 0 || r.ActiveOccupantId == entityId) continue;
                float wx = pos.x - r.Cx;
                float wz = pos.z - r.Cz;
                float lx = wx * r.CosY - wz * r.SinY;
                float lz = wx * r.SinY + wz * r.CosY;
                if (Mathf.Abs(lx) <= r.HalfW + 0.9f && lz >= -r.HalfLen - 1.2f && lz <= r.HalfLen + 0.6f)
                    return true;
            }
            return false;
        }

        public static void RemoveWallOwner(int ownerUid)
        {
            for (int i = WallBoxes.Count - 1; i >= 0; i--)
                if (WallBoxes[i].OwnerUid == ownerUid || WallBoxes[i].OwnerUid == -ownerUid)
                    WallBoxes.RemoveAt(i);
            for (int i = BuildingBoxes.Count - 1; i >= 0; i--)
                if (BuildingBoxes[i].OwnerUid == ownerUid || BuildingBoxes[i].OwnerUid == -ownerUid)
                    BuildingBoxes.RemoveAt(i);
            for (int i = WallDecks.Count - 1; i >= 0; i--)
                if (WallDecks[i].OwnerUid == ownerUid)
                    WallDecks.RemoveAt(i);
            for (int i = WallRamps.Count - 1; i >= 0; i--)
                if (WallRamps[i].OwnerUid == ownerUid)
                    WallRamps.RemoveAt(i);
            MarkWallGridDirty();
        }

        public static bool FindNearestWallRampBottom(Vector3 from, out Vector3 bottomWorld)
        {
            bottomWorld = from;
            if (WallRamps.Count == 0) return false;
            float bestSq = float.MaxValue;
            bool found = false;
            for (int i = 0; i < WallRamps.Count; i++)
            {
                Vector3 b = WallRamps[i].GetBottomWorld();
                float dx = b.x - from.x;
                float dz = b.z - from.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bottomWorld = b; found = true; }
            }
            return found;
        }

        public static bool FindNearestWallRampTop(Vector3 from, out Vector3 topWorld)
        {
            topWorld = from;
            if (WallRamps.Count == 0) return false;
            float bestSq = float.MaxValue;
            bool found = false;
            for (int i = 0; i < WallRamps.Count; i++)
            {
                Vector3 t = WallRamps[i].GetTopWorld();
                float dx = t.x - from.x;
                float dz = t.z - from.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; topWorld = t; found = true; }
            }
            return found;
        }

        public static Vector3 SampleNormal(float x, float z)
        {
            const float eps = 0.55f;
            float hL = SampleGroundHeight(x - eps, z);
            float hR = SampleGroundHeight(x + eps, z);
            float hD = SampleGroundHeight(x, z - eps);
            float hU = SampleGroundHeight(x, z + eps);
            return new Vector3(hL - hR, 2f * eps, hD - hU).normalized;
        }
    }
}

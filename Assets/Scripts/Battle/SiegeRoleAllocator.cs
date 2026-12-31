using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Battle
{
    public enum SiegeRole
    {
        None = 0,
        RammerInnerOperator = 1, // 6 inner slots (3 left / 3 right): immune to crowd push, linearly drive N/6
        RammerOuterEscort = 2,   // 6 outer escort/shield/reserve slots: auto-replace fallen inner operators
        OtherEngineOperator = 3, // Siege tower / scaling ladder operators + limited reserve
        ArcherSupport = 4,       // Band 2 (20~28m from outer wall); wall defenders > gate > ground
        ReserveBlock = 5,        // Band 3 (32~48m from outer wall): 2-3 clean phalanxes waiting for wave release
        BreachStormer = 6,       // Active wave-gated stormers funneling through a specific breach (max 50/breach)
        InsideAssault = 7,
        ClimbQueue = 8,
        GateAssault = 9
    }

    /// <summary>
    /// Unified 4-tier siege AI role allocator tuned for 492-unit battles:
    /// - Band 1 (0~15m): Siege engine crews ONLY (Rammer 12-man dual-ring + Tower max 6 + Ladder max 4).
    /// - Band 2 (20~28m): Attacking archers firing line (prioritize IsOnWall defenders).
    /// - Band 3 (32~48m): 2-3 tidy Reserve infantry phalanxes (NEVER crowding behind the rammer!).
    /// - Wave-Gated Breach Funneling: max 50 active stormers per gate/wall breach at once;
    ///   units clearing >= 8m past the breach transition to InsideAssault and free quota for the next batch.
    /// Zero-GC per tick; testable directly in EditMode.
    /// </summary>
    public sealed class SiegeRoleAllocator
    {
        public const int RammerInnerSlots = 6;
        public const int RammerOuterSlots = 6;
        public const int RammerTotalSlots = RammerInnerSlots + RammerOuterSlots; // 12
        public const int TowerMaxAssigned = 6;
        public const int LadderMaxAssigned = 4;
        public const int MaxStormersPerBreach = 50; // wave-gated funnel quota per gate/wall breach (45~60)
        public const float BreachClearDepth = 8.0f; // meters inside city past breach to release quota slot
        public const float MaxRammerSlamDamage = 710f;
        public const float SlotReadyRadius = 2.8f;

        // Rammer half-width is ~2.44m -> inner slots at +-3.15m hug the hull tightly WITHOUT clipping!
        public static readonly Vector3[] RammerInnerLocalOffsets =
        {
            new(-3.15f, 0f,  1.80f),
            new(-3.15f, 0f,  0.00f),
            new(-3.15f, 0f, -1.80f),
            new( 3.15f, 0f,  1.80f),
            new( 3.15f, 0f,  0.00f),
            new( 3.15f, 0f, -1.80f),
        };

        // Outer escort/shield/reserve ring sits 1.8m outside the inner ring!
        public static readonly Vector3[] RammerOuterLocalOffsets =
        {
            new(-4.95f, 0f,  2.10f),
            new(-4.95f, 0f,  0.00f),
            new(-4.95f, 0f, -2.10f),
            new( 4.95f, 0f,  2.10f),
            new( 4.95f, 0f,  0.00f),
            new( 4.95f, 0f, -2.10f),
        };

        public static readonly Vector3[] TowerLocalOffsets =
        {
            new(-2.25f, 0f,  1.10f),
            new(-2.25f, 0f, -1.10f),
            new( 2.25f, 0f,  1.10f),
            new( 2.25f, 0f, -1.10f),
            new(-1.35f, 0f, -3.10f),
            new( 1.35f, 0f, -3.10f),
        };

        public static readonly Vector3[] LadderLocalOffsets =
        {
            new(-1.10f, 0f,  1.65f),
            new( 1.10f, 0f, -1.65f),
            new(-1.90f, 0f, -2.40f),
            new( 1.90f, 0f, -2.40f),
        };

        public struct UnitSnapshot
        {
            public int UnitId;
            public Vector3 Position;
            public bool Alive;
            public bool IsArcher;
            public bool IsMounted;
            public bool IsOnWall;
            public int DedicatedEngineId; // 0 = general pool, else locked to specific siege engine (e.g. -901 rammer, -902 tower)
        }

        public struct EngineSlotState
        {
            public int EngineId;
            public string Kind; // "rammer" | "siege_tower" | "ladder"
            public Vector3 WorldPos;
            public Quaternion Rotation;
            public bool Docked;
            public bool HasRamp;
            public Vector3 RampBase;
            public bool Destroyed;
        }

        public struct BreachPoint
        {
            public int BreachId;
            public Vector3 WorldPos;
            public bool IsGate;
        }

        public struct Assignment
        {
            public SiegeRole Role;
            public int EngineId;
            public int SlotIndex;
            public Vector3 TargetWorldPos;
        }

        public readonly int[] RammerInner = new int[RammerInnerSlots];
        public readonly int[] RammerOuter = new int[RammerOuterSlots];
        public readonly Dictionary<int, int[]> EngineSlots = new();
        public readonly Dictionary<int, Assignment> Assignments = new();

        // Persistent Corps / Battalion slot tables (ZERO fidgeting when allies die or deploy!)
        public const int CorpsCols = 10;
        public const float CorpsColSpacing = 1.55f;
        public const float CorpsRowSpacing = 1.48f;
        public const float CorpsCenterPitch = 22.0f; // 13.95m wide block -> ~8.05m crisp visual alley between corps!
        public const int ArcherLineCols = 26;
        private readonly Dictionary<int, (int corpsId, int slotIdx)> _unitReserveSlot = new();
        private readonly Dictionary<int, int> _unitArcherSlot = new();
        private int _corpsCount;
        public int ReserveCorpsCount => _corpsCount;
        public readonly int[] ReserveCorpsAlive = new int[6];

        private readonly Dictionary<int, List<int>> _breachStormers = new();
        private readonly HashSet<int> _insideAssaultUnits = new();
        private readonly HashSet<int> _onParapet = new();
        private readonly Dictionary<int, UnitSnapshot> _byId = new();
        private readonly List<int> _availableInfantry = new();
        private readonly List<int> _archers = new();
        private readonly HashSet<int> _claimed = new();
        private readonly List<int> _staleSlotKeys = new(128);

        public bool ReserveReleased { get; private set; }
        public int ActiveRammerInnerReady { get; private set; }
        public int ActiveRammerOuterAlive { get; private set; }
        public int ReserveCount { get; private set; }
        public int ArcherCount { get; private set; }
        public int ActiveStormerCount { get; private set; }
        public int InsideAssaultCount { get; private set; }
        private Vector3? _supportGate;
        private bool _advanceSupport;
        private readonly List<int> _relief = new(32);

        public SiegeRoleAllocator()
        {
            Reset();
        }

        public void Reset()
        {
            for (int i = 0; i < RammerInnerSlots; i++) RammerInner[i] = -1;
            for (int i = 0; i < RammerOuterSlots; i++) RammerOuter[i] = -1;
            EngineSlots.Clear();
            Assignments.Clear();
            _breachStormers.Clear();
            _insideAssaultUnits.Clear();
            _onParapet.Clear();
            _supportGate = null;
            _advanceSupport = false;
            _unitReserveSlot.Clear();
            _unitArcherSlot.Clear();
            _corpsCount = 0;
            for (int i = 0; i < ReserveCorpsAlive.Length; i++) ReserveCorpsAlive[i] = 0;
            ReserveReleased = false;
            ActiveRammerInnerReady = 0;
            ActiveRammerOuterAlive = 0;
            ReserveCount = 0;
            ArcherCount = 0;
            ActiveStormerCount = 0;
            InsideAssaultCount = 0;
        }

        public static float ComputeRammerSpeedFactor(int readyInnerCrew) =>
            Mathf.Clamp(readyInnerCrew, 0, RammerInnerSlots) / (float)RammerInnerSlots;

        public static float ComputeRammerSlamDamage(int readyInnerCrew) =>
            MaxRammerSlamDamage * ComputeRammerSpeedFactor(readyInnerCrew);

        public static float ComputeRammerInterval(int readyInnerCrew) =>
            readyInnerCrew <= 0 ? 999f : Mathf.Lerp(3.2f, 1.35f, (Mathf.Clamp(readyInnerCrew, 1, RammerInnerSlots) - 1) / 5f);

        public static bool ShouldReleaseReserve(bool anyGateBroken, bool anyWallBreached, bool anyTowerOrLadderDocked) =>
            anyGateBroken || anyWallBreached || anyTowerOrLadderDocked;

        public void Tick(
            IReadOnlyList<UnitSnapshot> allies,
            IReadOnlyList<EngineSlotState> engines,
            float southWallWorldZ,
            bool anyGateBroken,
            bool anyWallBreached,
            bool anyTowerOrLadderDocked,
            bool heroOperatingRammer = false,
            IReadOnlyList<BreachPoint> breaches = null,
            Vector3? footAssaultPoint = null, Vector3? innerGate = null, bool innerOpen = false)
        {
            if (ShouldReleaseReserve(anyGateBroken, anyWallBreached, anyTowerOrLadderDocked))
                ReserveReleased = true;

            _byId.Clear();
            _availableInfantry.Clear();
            _archers.Clear();
            _claimed.Clear();
            Assignments.Clear();

            for (int i = 0; i < allies.Count; i++)
            {
                var u = allies[i];
                if (!u.Alive) continue;
                _byId[u.UnitId] = u;
                if (u.IsOnWall) _onParapet.Add(u.UnitId);
            }

            EngineSlotState rammer = default;
            bool hasRammer = false;
            for (int i = 0; i < engines.Count; i++)
            {
                if (!engines[i].Destroyed && engines[i].Kind == "rammer")
                {
                    rammer = engines[i];
                    hasRammer = true;
                    break;
                }
            }

            bool ValidInfantry(int uid) => uid >= 0 && _byId.TryGetValue(uid, out var snap) && snap.Alive && !snap.IsArcher && !snap.IsMounted && !snap.IsOnWall;

            bool roadOpen = false;
            if (breaches != null)
                for (int i = 0; i < breaches.Count; i++)
                    if (breaches[i].IsGate && Mathf.Abs(breaches[i].WorldPos.z - southWallWorldZ) <= 2.5f)
                        roadOpen = true;

            // Keep alive inside-assault veterans out of gate queues!
            _insideAssaultUnits.RemoveWhere(uid => !ValidInfantry(uid));
            foreach (int uid in _insideAssaultUnits)
            {
                _claimed.Add(uid);
                Assignments[uid] = new Assignment
                {
                    Role = SiegeRole.InsideAssault,
                    EngineId = 0,
                    SlotIndex = 0,
                    TargetWorldPos = Vector3.zero
                };
            }
            InsideAssaultCount = _insideAssaultUnits.Count;

            for (int s = 0; s < RammerInnerSlots; s++)
            {
                if (!hasRammer || !ValidInfantry(RammerInner[s]) || _claimed.Contains(RammerInner[s])) RammerInner[s] = -1;
                else _claimed.Add(RammerInner[s]);
            }
            for (int s = 0; s < RammerOuterSlots; s++)
            {
                if (!hasRammer || !ValidInfantry(RammerOuter[s]) || _claimed.Contains(RammerOuter[s])) RammerOuter[s] = -1;
                else _claimed.Add(RammerOuter[s]);
            }

            for (int i = 0; i < engines.Count; i++)
            {
                var eng = engines[i];
                if (eng.Kind == "rammer") continue;
                int cap = eng.Kind == "siege_tower" ? TowerMaxAssigned : LadderMaxAssigned;
                if (!EngineSlots.TryGetValue(eng.EngineId, out var slots) || slots.Length != cap)
                {
                    slots = new int[cap];
                    for (int k = 0; k < cap; k++) slots[k] = -1;
                    EngineSlots[eng.EngineId] = slots;
                }
                for (int k = 0; k < slots.Length; k++)
                {
                    if (eng.Destroyed || (eng.Docked && (!eng.HasRamp || roadOpen)) || !ValidInfantry(slots[k]) || _claimed.Contains(slots[k])) slots[k] = -1;
                    else _claimed.Add(slots[k]);
                }
            }

            // Reconcile existing wave-gated breach stormers: promote cleared (>= 8m past breach) to InsideAssault!
            ActiveStormerCount = 0;
            if (breaches != null && breaches.Count > 0)
            {
                for (int b = 0; b < breaches.Count; b++)
                {
                    var bp = breaches[b];
                    if (!_breachStormers.TryGetValue(bp.BreachId, out var list))
                    {
                        list = new List<int>(MaxStormersPerBreach);
                        _breachStormers[bp.BreachId] = list;
                    }
                    for (int k = list.Count - 1; k >= 0; k--)
                    {
                        int uid = list[k];
                        if (!ValidInfantry(uid) || _claimed.Contains(uid))
                        {
                            list.RemoveAt(k);
                            continue;
                        }
                        var snap = _byId[uid];
                        // Cleared >= 8m inside the city past this breach -> release gate quota slot!
                        if (snap.Position.z >= bp.WorldPos.z + BreachClearDepth)
                        {
                            list.RemoveAt(k);
                            _insideAssaultUnits.Add(uid);
                            _claimed.Add(uid);
                            Assignments[uid] = new Assignment
                            {
                                Role = SiegeRole.InsideAssault,
                                EngineId = 0,
                                SlotIndex = 0,
                                TargetWorldPos = Vector3.zero
                            };
                            continue;
                        }
                        _claimed.Add(uid);
                        Assignments[uid] = new Assignment
                        {
                            Role = SiegeRole.BreachStormer,
                            EngineId = bp.BreachId,
                            SlotIndex = k,
                            TargetWorldPos = BreachWaypoint(bp, snap.Position, uid)
                        };
                    }
                    ActiveStormerCount += list.Count;
                }
                InsideAssaultCount = _insideAssaultUnits.Count;
            }

            // Partition remaining unclaimed units into Archers (Band 2) vs infantry pool
            for (int i = 0; i < allies.Count; i++)
            {
                var u = allies[i];
                if (!u.Alive) continue;
                if (u.IsArcher)
                {
                    _archers.Add(u.UnitId);
                    continue;
                }
                if (u.IsMounted || u.IsOnWall || _claimed.Contains(u.UnitId)) continue;
                // Infantry descending the inside stairs should never march back outside to queue.
                if (_onParapet.Remove(u.UnitId) && u.Position.z >= southWallWorldZ + 5f)
                {
                    _insideAssaultUnits.Add(u.UnitId);
                    Assignments[u.UnitId] = new Assignment { Role = SiegeRole.InsideAssault };
                    InsideAssaultCount = _insideAssaultUnits.Count;
                    continue;
                }
                _availableInfantry.Add(u.UnitId);
            }

            // --- BAND 1 (0~15m): Rammer Dual-Ring 12-Man Squad + Other Engines ---
            ActiveRammerInnerReady = 0;
            ActiveRammerOuterAlive = 0;
            if (hasRammer)
            {
                // Auto-replace fallen inner operators from closest alive outer escort!
                for (int innerIdx = 0; innerIdx < RammerInnerSlots; innerIdx++)
                {
                    if (RammerInner[innerIdx] != -1) continue;
                    Vector3 innerWorld = rammer.WorldPos + rammer.Rotation * RammerInnerLocalOffsets[innerIdx];
                    int bestOuter = -1;
                    float bestSq = float.MaxValue;
                    for (int outerIdx = 0; outerIdx < RammerOuterSlots; outerIdx++)
                    {
                        int candidate = RammerOuter[outerIdx];
                        if (candidate == -1 || !_byId.TryGetValue(candidate, out var snap)) continue;
                        float sq = (snap.Position - innerWorld).sqrMagnitude;
                        if (sq < bestSq) { bestSq = sq; bestOuter = outerIdx; }
                    }
                    if (bestOuter >= 0)
                    {
                        RammerInner[innerIdx] = RammerOuter[bestOuter];
                        RammerOuter[bestOuter] = -1;
                    }
                }
                // Recruit from troops already through the gate before calling up distant reserves.
                if (rammer.WorldPos.z > southWallWorldZ && _insideAssaultUnits.Count > 0)
                {
                    _relief.Clear();
                    foreach (int id in _insideAssaultUnits)
                        if ((_byId[id].Position - rammer.WorldPos).sqrMagnitude < 16f * 16f) _relief.Add(id);
                    for (int k = 0; k < RammerInnerSlots && _relief.Count > 0; k++)
                    {
                        Vector3 slot = rammer.WorldPos + rammer.Rotation * RammerInnerLocalOffsets[k];
                        int old = RammerInner[k];
                        if (old >= 0 && (_byId[old].Position - slot).sqrMagnitude < 10f * 10f) continue;
                        int replacement = PopClosest(_relief, slot);
                        if (replacement < 0) break;
                        if (old >= 0)
                        {
                            _insideAssaultUnits.Add(old);
                            Assignments[old] = new Assignment { Role = SiegeRole.InsideAssault };
                        }
                        _insideAssaultUnits.Remove(replacement);
                        RammerInner[k] = replacement;
                    }
                    InsideAssaultCount = _insideAssaultUnits.Count;
                }
                for (int innerIdx = 0; innerIdx < RammerInnerSlots; innerIdx++)
                {
                    if (RammerInner[innerIdx] != -1) continue;
                    int pick = PopClosest(_availableInfantry, rammer.WorldPos + rammer.Rotation * RammerInnerLocalOffsets[innerIdx], rammer.EngineId);
                    if (pick != -1) RammerInner[innerIdx] = pick;
                }
                for (int outerIdx = 0; outerIdx < RammerOuterSlots; outerIdx++)
                {
                    if (RammerOuter[outerIdx] != -1) continue;
                    int pick = PopClosest(_availableInfantry, rammer.WorldPos + rammer.Rotation * RammerOuterLocalOffsets[outerIdx], rammer.EngineId);
                    if (pick != -1) RammerOuter[outerIdx] = pick;
                }

                int ready = heroOperatingRammer ? 1 : 0;
                float readyR2 = SlotReadyRadius * SlotReadyRadius;
                for (int s = 0; s < RammerInnerSlots; s++)
                {
                    int uid = RammerInner[s];
                    if (uid == -1) continue;
                    Vector3 offset = RammerInnerLocalOffsets[s];
                    // Move behind the ram through the arch rather than targeting the stone jambs.
                    if (PassingGate(rammer.WorldPos, breaches))
                        offset = new Vector3(Mathf.Sign(offset.x) * 1.15f, 0f, -3.6f - (s % 3) * 1.55f);
                    Vector3 wp = rammer.WorldPos + rammer.Rotation * offset;
                    Assignments[uid] = new Assignment
                    {
                        Role = SiegeRole.RammerInnerOperator,
                        EngineId = rammer.EngineId,
                        SlotIndex = s,
                        TargetWorldPos = wp
                    };
                    if (_byId.TryGetValue(uid, out var snap))
                    {
                        float dx = snap.Position.x - wp.x;
                        float dz = snap.Position.z - wp.z;
                        if (dx * dx + dz * dz <= readyR2) ready++;
                    }
                }
                ActiveRammerInnerReady = Mathf.Clamp(ready, 0, RammerInnerSlots);

                for (int s = 0; s < RammerOuterSlots; s++)
                {
                    int uid = RammerOuter[s];
                    if (uid == -1) continue;
                    Assignments[uid] = new Assignment
                    {
                        Role = SiegeRole.RammerOuterEscort,
                        EngineId = rammer.EngineId,
                        SlotIndex = s,
                        TargetWorldPos = rammer.WorldPos + rammer.Rotation * RammerOuterLocalOffsets[s]
                    };
                    ActiveRammerOuterAlive++;
                }
            }

            // Tier 2: Other engines (Siege Tower -> Ladder), strictly capped
            for (int i = 0; i < engines.Count; i++)
            {
                var eng = engines[i];
                if (eng.Destroyed || (eng.Docked && (!eng.HasRamp || roadOpen)) || eng.Kind == "rammer") continue;
                Vector3[] localOffsets = eng.Kind == "siege_tower" ? TowerLocalOffsets : LadderLocalOffsets;
                var slots = EngineSlots[eng.EngineId];
                if (eng.Docked)
                {
                    // Keep the queue stable when its leader starts climbing or dies.
                    int tail = 0;
                    for (int k = 0; k < slots.Length; k++)
                        if (slots[k] >= 0) slots[tail++] = slots[k];
                    while (tail < slots.Length) slots[tail++] = -1;
                    // A replacement carrier may still be back in camp. Don't make those at the foot wait.
                    for (int k = 1; k < slots.Length && slots[k] >= 0; k++)
                    {
                        float front = (_byId[slots[0]].Position - eng.RampBase).sqrMagnitude;
                        float next = (_byId[slots[k]].Position - eng.RampBase).sqrMagnitude;
                        if (front > 9f && next < front * .64f)
                            (slots[0], slots[k]) = (slots[k], slots[0]);
                    }
                }
                for (int s = 0; s < slots.Length; s++)
                {
                    Vector3 wp = eng.Docked
                        ? eng.RampBase + Vector3.forward * (s == 0 ? .55f : -1.55f * s)
                        : eng.WorldPos + eng.Rotation * localOffsets[s];
                    if (slots[s] == -1)
                    {
                        int pick = PopClosest(_availableInfantry, wp, eng.EngineId);
                        if (pick != -1) slots[s] = pick;
                    }
                    if (slots[s] != -1)
                    {
                        Assignments[slots[s]] = new Assignment
                        {
                            Role = eng.Docked ? SiegeRole.ClimbQueue : SiegeRole.OtherEngineOperator,
                            EngineId = eng.EngineId,
                            SlotIndex = s,
                            TargetWorldPos = wp
                        };
                    }
                }
            }

            // --- Wave-Gated Breach Release (draft COHESIVE front rows from nearest battalion, max 50/breach!) ---
            if (ReserveReleased && breaches != null && breaches.Count > 0)
            {
                ActiveStormerCount = 0;
                for (int b = 0; b < breaches.Count; b++)
                {
                    var bp = breaches[b];
                    var list = _breachStormers[bp.BreachId];
                    while (list.Count < MaxStormersPerBreach && _availableInfantry.Count > 0)
                    {
                        int pick = PopFromCorpsFrontRow(_availableInfantry, bp.WorldPos);
                        if (pick == -1) break;
                        list.Add(pick);
                        _unitReserveSlot.Remove(pick);
                        Assignments[pick] = new Assignment
                        {
                            Role = SiegeRole.BreachStormer,
                            EngineId = bp.BreachId,
                            SlotIndex = list.Count - 1,
                            TargetWorldPos = BreachWaypoint(bp, _byId[pick].Position, pick)
                        };
                    }
                    ActiveStormerCount += list.Count;
                }
            }

            // Without engines, send a small front rank to damage the gate by proximity.
            if (footAssaultPoint.HasValue && (breaches == null || breaches.Count == 0))
            {
                Vector3 point = footAssaultPoint.Value;
                int count = Mathf.Min(12, _availableInfantry.Count);
                for (int i = 0; i < count; i++)
                {
                    int id = PopClosest(_availableInfantry, point);
                    if (id < 0) break;
                    Assignments[id] = new Assignment
                    {
                        Role = SiegeRole.GateAssault,
                        SlotIndex = i,
                        TargetWorldPos = point + new Vector3((id % 3 - 1) * .8f, 0f, -1.5f)
                    };
                }
            }

            // --- BAND 2 (20~28m from outer wall): Split Left/Right Archer Wings leaving a 10m OPEN center road! ---
            // Wait for a foothold and a clear passage. Do not reverse the line on every casualty.
            if (!_supportGate.HasValue && InsideAssaultCount >= 4 &&
                (ActiveStormerCount <= 24 || InsideAssaultCount >= 16) && breaches != null)
            {
                for (int i = 0; i < breaches.Count; i++)
                {
                    var point = breaches[i];
                    if (!point.IsGate || Mathf.Abs(point.WorldPos.z - southWallWorldZ) > 2.5f) continue;
                    _supportGate = point.WorldPos;
                    break;
                }
            }
            if (innerOpen && innerGate.HasValue && !_advanceSupport)
            {
                int through = 0;
                foreach (int id in _insideAssaultUnits)
                {
                    if (_byId[id].Position.z <= innerGate.Value.z + 5f) continue;
                    if (++through < 4) continue;
                    _advanceSupport = true;
                    break;
                }
            }
            ArcherCount = _archers.Count;
            PruneDeadMapKeys(_unitArcherSlot, isArcher: true);
            int nextFreeArcherSlot = 0;
            const int wingCols = 14; // 14 left + 14 right = 28 archers per rank, 10m wide open gate corridor!
            const float centerRoadHalfW = 5.0f;
            const float archerSpacingX = 1.95f;
            for (int i = 0; i < ArcherCount; i++)
            {
                int uid = _archers[i];
                if (!_unitArcherSlot.TryGetValue(uid, out int slotIdx))
                {
                    while (IsArcherSlotUsed(nextFreeArcherSlot)) nextFreeArcherSlot++;
                    slotIdx = nextFreeArcherSlot++;
                    _unitArcherSlot[uid] = slotIdx;
                }
                int perRank = wingCols * 2;
                int row = slotIdx / perRank;
                int idxInRank = slotIdx % perRank;
                bool isLeftWing = (idxInRank % 2) == 0;
                int wingCol = idxInRank / 2;
                float x = isLeftWing
                    ? -(centerRoadHalfW + wingCol * archerSpacingX)
                    : (centerRoadHalfW + wingCol * archerSpacingX);
                float z = southWallWorldZ - Mathf.Clamp(21.5f + row * 1.95f, 20.0f, 28.0f);
                if (_supportGate.HasValue)
                {
                    Vector3 gate = _supportGate.Value;
                    float side = isLeftWing ? -1f : 1f;
                    Vector3 archerPos = _byId[uid].Position;
                    if (_advanceSupport && innerOpen && innerGate.HasValue && archerPos.z > gate.z + 6f)
                        gate = innerGate.Value;
                    float depth = archerPos.z - gate.z;
                    if (depth < 3f)
                    {
                        x = gate.x + side * .85f;
                        z = gate.z + (depth < -4f && Mathf.Abs(_byId[uid].Position.x - gate.x) > 2f ? -3f : 4f);
                    }
                    else
                    {
                        x += gate.x;
                        float line = gate.z + 13f;
                        if (innerGate.HasValue && gate.z < innerGate.Value.z)
                        {
                            float rear = gate.z + 6f;
                            float front = Mathf.Max(rear, innerGate.Value.z - 17f);
                            line = hasRammer ? Mathf.Clamp(rammer.WorldPos.z - 12f, rear, front) : front;
                        }
                        z = Mathf.Max(gate.z + 4f, line - row * archerSpacingX);
                    }
                }
                Assignments[uid] = new Assignment
                {
                    Role = SiegeRole.ArcherSupport,
                    EngineId = isLeftWing ? 0 : 1,
                    SlotIndex = slotIdx,
                    TargetWorldPos = new Vector3(x, 0f, z)
                };
            }

            // --- BAND 3 (32~48m from outer wall): Persistent Organized Reserve Battalions (ZERO reshuffle/fidget!) ---
            ReserveCount = _availableInfantry.Count;
            PruneDeadReserveSlots();
            for (int i = 0; i < ReserveCorpsAlive.Length; i++) ReserveCorpsAlive[i] = 0;

            // Lock battalion count monotonically on initial staging so corps never re-center mid-battle
            if (_corpsCount == 0 && ReserveCount > 0)
            {
                _corpsCount = ReserveCount >= 260 ? 4 : (ReserveCount >= 140 ? 3 : (ReserveCount >= 40 ? 2 : 1));
            }
            int activeCorps = Mathf.Max(1, Mathf.Min(_corpsCount, ReserveCorpsAlive.Length));

            // First count existing anchored soldiers per battalion so newcomers balance evenly
            for (int i = 0; i < ReserveCount; i++)
            {
                if (_unitReserveSlot.TryGetValue(_availableInfantry[i], out var existing))
                    ReserveCorpsAlive[Mathf.Clamp(existing.corpsId, 0, activeCorps - 1)]++;
            }

            // Assign persistent (corpsId, slotIdx) ONLY to units without one yet
            for (int i = 0; i < ReserveCount; i++)
            {
                int uid = _availableInfantry[i];
                if (_unitReserveSlot.ContainsKey(uid)) continue;
                int bestCorps = 0;
                int minCnt = int.MaxValue;
                for (int c = 0; c < activeCorps; c++)
                {
                    if (ReserveCorpsAlive[c] < minCnt) { minCnt = ReserveCorpsAlive[c]; bestCorps = c; }
                }
                int slotIdx = FindFirstFreeReserveSlot(bestCorps);
                _unitReserveSlot[uid] = (bestCorps, slotIdx);
                ReserveCorpsAlive[bestCorps]++;
            }

            for (int i = 0; i < ReserveCount; i++)
            {
                int uid = _availableInfantry[i];
                var (cId, sIdx) = _unitReserveSlot[uid];
                int row = sIdx / CorpsCols;
                int col = sIdx % CorpsCols;
                float blockCenterX = (cId - (activeCorps - 1) * 0.5f) * CorpsCenterPitch;
                float x = blockCenterX + (col - (CorpsCols - 1) * 0.5f) * CorpsColSpacing;
                // Strictly pinned inside [southWallWorldZ - 48f, southWallWorldZ - 32.5f] with crisp 8m alleys between corps!
                float z = southWallWorldZ - Mathf.Clamp(33.0f + row * CorpsRowSpacing, 32.5f, 48.0f);
                Assignments[uid] = new Assignment
                {
                    Role = SiegeRole.ReserveBlock,
                    EngineId = cId, // corps ID (0..activeCorps-1)
                    SlotIndex = sIdx,
                    TargetWorldPos = new Vector3(x, 0f, z)
                };
            }
        }

        private static bool PassingGate(Vector3 ram, IReadOnlyList<BreachPoint> openings)
        {
            if (openings == null) return false;
            for (int i = 0; i < openings.Count; i++)
            {
                var b = openings[i];
                if (b.IsGate && Mathf.Abs(ram.x - b.WorldPos.x) < 4f &&
                    ram.z >= b.WorldPos.z - 5f && ram.z < b.WorldPos.z + 6f) return true;
            }
            return false;
        }

        private static Vector3 BreachWaypoint(BreachPoint breach, Vector3 position, int id)
        {
            Vector3 center = breach.WorldPos;
            float depth = position.z - center.z;
            // Approach squarely, then fan out only after clearing the jambs.
            float lane = (id % 3 - 1) * (breach.IsGate ? .65f : .3f);
            if (depth < -3f && Mathf.Abs(position.x - center.x) > 2f)
                return center + new Vector3(lane, 0f, -2.4f);
            return center + new Vector3(depth > 2f ? lane * 4f : lane, 0f, BreachClearDepth + 1f);
        }

        private bool IsArcherSlotUsed(int slotIdx)
        {
            foreach (var kv in _unitArcherSlot)
                if (kv.Value == slotIdx) return true;
            return false;
        }

        private int FindFirstFreeReserveSlot(int corpsId)
        {
            for (int candidate = 0; candidate < 512; candidate++)
            {
                bool taken = false;
                foreach (var kv in _unitReserveSlot)
                {
                    if (kv.Value.corpsId == corpsId && kv.Value.slotIdx == candidate)
                    {
                        taken = true;
                        break;
                    }
                }
                if (!taken) return candidate;
            }
            return 0;
        }

        private void PruneDeadMapKeys(Dictionary<int, int> map, bool isArcher)
        {
            _staleSlotKeys.Clear();
            foreach (var kv in map)
            {
                if (!_byId.TryGetValue(kv.Key, out var s) || !s.Alive || s.IsArcher != isArcher)
                    _staleSlotKeys.Add(kv.Key);
            }
            for (int i = 0; i < _staleSlotKeys.Count; i++) map.Remove(_staleSlotKeys[i]);
        }

        private void PruneDeadReserveSlots()
        {
            _staleSlotKeys.Clear();
            foreach (var kv in _unitReserveSlot)
            {
                if (!_byId.TryGetValue(kv.Key, out var s) || !s.Alive || s.IsArcher || s.IsMounted || s.IsOnWall || _claimed.Contains(kv.Key))
                    _staleSlotKeys.Add(kv.Key);
            }
            for (int i = 0; i < _staleSlotKeys.Count; i++) _unitReserveSlot.Remove(_staleSlotKeys[i]);
        }

        /// <summary>
        /// Cohesive battalion drafting: pulls front-row soldiers (lowest row index) from the nearest
        /// battalion facing `breachWorldPos`, keeping all rear ranks &amp; other battalions completely still!
        /// </summary>
        private int PopFromCorpsFrontRow(List<int> pool, Vector3 breachWorldPos)
        {
            if (pool.Count == 0) return -1;
            int bestIdx = -1;
            int bestRow = int.MaxValue;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < pool.Count; i++)
            {
                int uid = pool[i];
                if (!_byId.TryGetValue(uid, out var snap)) continue;
                int row = _unitReserveSlot.TryGetValue(uid, out var rs) ? (rs.slotIdx / CorpsCols) : 999;
                float dx = snap.Position.x - breachWorldPos.x;
                float dz = snap.Position.z - breachWorldPos.z;
                float distSq = dx * dx + dz * dz;
                // Prioritize frontmost row first; break ties by closest battalion/soldier to the breach
                if (row < bestRow || (row == bestRow && distSq < bestDistSq))
                {
                    bestRow = row;
                    bestDistSq = distSq;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) bestIdx = 0;
            int picked = pool[bestIdx];
            pool.RemoveAt(bestIdx);
            return picked;
        }

        private int PopClosest(List<int> pool, Vector3 target, int preferredEngineId = 0)
        {
            if (pool.Count == 0) return -1;
            int bestIdx = -1;
            float bestSq = float.MaxValue;
            // First pass: prefer dedicated crew for this engine (and skip crew dedicated to OTHER engines!)
            for (int i = 0; i < pool.Count; i++)
            {
                if (!_byId.TryGetValue(pool[i], out var snap)) continue;
                if (preferredEngineId != 0 && snap.DedicatedEngineId != 0 && snap.DedicatedEngineId != preferredEngineId)
                    continue;
                float dx = snap.Position.x - target.x;
                float dz = snap.Position.z - target.z;
                float sq = dx * dx + dz * dz;
                if (preferredEngineId != 0 && snap.DedicatedEngineId == preferredEngineId)
                    sq *= 0.01f; // Strongly bind own starting crew!
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }
            if (bestIdx < 0)
            {
                bestSq = float.MaxValue;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (!_byId.TryGetValue(pool[i], out var snap)) continue;
                    float dx = snap.Position.x - target.x;
                    float dz = snap.Position.z - target.z;
                    float sq = dx * dx + dz * dz;
                    if (sq < bestSq) { bestSq = sq; bestIdx = i; }
                }
            }
            if (bestIdx < 0) return -1;
            int picked = pool[bestIdx];
            pool.RemoveAt(bestIdx);
            _unitReserveSlot.Remove(picked);
            return picked;
        }
    }
}

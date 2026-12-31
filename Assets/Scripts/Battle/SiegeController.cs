using System;
using System.Collections.Generic;
using RiverMarch.City;
using RiverMarch.Combat;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Two-camp gatehouse breach & inner-keep flag capture siege controller
    /// ported from E:\game\src\battle\siege.ts.
    /// Allies attack NORTH (+Z) across outer West/East camps (-18/-13, +18/-13),
    /// through the gatehouse at z=0 (opening |x| < 6), to seize the inner keep at (0, +24).
    /// </summary>
    public sealed class SiegeController
    {
        public const float PassageHalfWidth = 6.0f;
        public const float WallHalfDepth = 2.2f;
        public const float WallZ = 0f;

        public sealed class CaptureStandard
        {
            public readonly string Name;
            public readonly Vector3 Position;
            public readonly float Radius;
            public readonly float Seconds;
            public float Progress;
            public int Friendly;
            public int Guards;
            public Renderer RingRenderer;
            public Material RingMat;

            public CaptureStandard(string name, float x, float z, float radius, float seconds)
            {
                Name = name;
                Position = new Vector3(x, BattleTerrainHeight.SampleHeight(x, z), z);
                Radius = radius;
                Seconds = seconds;
            }

            public void Update(List<BattleSoldier> live, HeroCombatController hero, float dt)
            {
                Friendly = 0;
                Guards = 0;
                float r2 = Radius * Radius;
                if (hero != null && hero.IsAlive)
                {
                    float dx = hero.transform.position.x - Position.x;
                    float dz = hero.transform.position.z - Position.z;
                    if (dx * dx + dz * dz <= r2) Friendly += 3;
                }
                for (int i = 0; i < live.Count; i++)
                {
                    BattleSoldier u = live[i];
                    if (u == null || !u.IsAlive) continue;
                    float dx = u.transform.position.x - Position.x;
                    float dz = u.transform.position.z - Position.z;
                    if (dx * dx + dz * dz > r2) continue;
                    if (u.IsAlly)
                    {
                        Friendly++;
                        if (Position.z < 0f)
                            Friendly += u.SourceTroopKind switch {
                                RiverMarch.Campaign.TroopKind.Ram => 3,
                                RiverMarch.Campaign.TroopKind.Ladder => 2,
                                _ => 0
                            };
                    }
                    else Guards++;
                }
                int lead = Friendly - Guards;
                float rate = lead > 0 ? Mathf.Min(1.65f, 0.85f + lead * 0.15f) : (lead < 0 ? -0.55f : 0f);
                Progress = Mathf.Clamp01(Progress + rate * dt / Seconds);
            }
        }

        public readonly CaptureStandard[] Camps;
        public readonly CaptureStandard Keep;
        public CaptureStandard BreachedCamp { get; private set; }
        public float Lift { get; private set; }
        public int FocusIndex { get; private set; }
        public bool IsBreached => BreachedCamp != null;
        public bool IsOpen => Lift >= 1f;
        public bool IsWon => Keep.Progress >= 1f;
        public CaptureStandard ActiveObjective => IsBreached ? Keep : Camps[FocusIndex];

        public event Action<string> OnGateBreached;
        public event Action OnKeepCaptured;
        public event Action<CityCaptureOutcome> OnCityCaptured;

        public CitySiegeRuntime CitySiege { get; private set; }

        private readonly Transform _portcullis;
        private readonly Vector3 _portcullisClosedPos;
        private readonly List<Material> _ownedMats = new();
        private readonly List<Vector3> _attackerPosScratch = new(64);
        private readonly List<int> _attackerIndexScratch = new(64);
        private bool _breachNotified;
        private bool _wonNotified;
        private Action<CityCaptureOutcome> _cityCapturedRelay;

        public SiegeController(Transform envRoot, Transform portcullis, int wallBonus = 0)
        {
            _portcullis = portcullis;
            _portcullisClosedPos = portcullis != null ? portcullis.position : Vector3.zero;
            float captureTime = 6f * (1f + wallBonus / 100f);
            Camps = new[]
            {
                new CaptureStandard("西营", -18f, -13f, 6f, captureTime),
                new CaptureStandard("东营",  18f, -13f, 6f, captureTime),
            };
            Keep = new CaptureStandard("府旗", 0f, 24f, 8f, 10f);

            BuildRingVisual(envRoot, Camps[0]);
            BuildRingVisual(envRoot, Camps[1]);
            BuildRingVisual(envRoot, Keep);
        }

        public void AttachCitySiege(CitySiegeRuntime runtime)
        {
            if (CitySiege != null && _cityCapturedRelay != null)
                CitySiege.OnCityCaptured -= _cityCapturedRelay;
            CitySiege = runtime;
            if (CitySiege != null)
            {
                _cityCapturedRelay ??= outcome => OnCityCaptured?.Invoke(outcome);
                CitySiege.OnCityCaptured += _cityCapturedRelay;
            }
        }

        public void Dispose()
        {
            if (CitySiege != null && _cityCapturedRelay != null)
                CitySiege.OnCityCaptured -= _cityCapturedRelay;
            for (int i = 0; i < _ownedMats.Count; i++)
            {
                if (_ownedMats[i] != null) UnityEngine.Object.Destroy(_ownedMats[i]);
            }
            _ownedMats.Clear();
        }

        public void ToggleFocus()
        {
            if (IsBreached) return;
            FocusIndex = 1 - FocusIndex;
            RefreshRings();
        }

        public void DeployDefenders(List<BattleSoldier> defenders)
        {
            var slots = new int[3];
            for (int i = 0; i < defenders.Count; i++)
            {
                BattleSoldier u = defenders[i];
                if (u == null || !u.IsAlive || u.IsAlly || u.IsBoss) continue;
                int zone = (i % 5) < 2 ? (i % 5) : 2;
                CaptureStandard site = zone < 2 ? Camps[zone] : Keep;
                int slot = slots[zone]++;
                int cols = zone == 2 ? 11 : 6;
                float x = (slot % cols - (cols - 1) * 0.5f) * 1.85f;
                float z = site.Position.z - 2.6f + 1.95f * (slot / cols);
                if (zone == 2) z = Mathf.Max(z, WallHalfDepth + 2.4f);
                else z = Mathf.Min(z, -WallHalfDepth - 2.4f);
                Vector3 pos = new Vector3(site.Position.x + x, BattleTerrainHeight.SampleHeight(site.Position.x + x, z), z);
                u.transform.position = pos;
                u.SetCustomFormation(Vector3.zero, pos, true, Quaternion.Euler(0f, 180f, 0f));
                u.SetOrder(RiverMarch.Mobile.ArmyOrder.Hold);
            }
        }

        public void Step(List<BattleSoldier> live, HeroCombatController hero, float dt)
        {
            if (!IsBreached)
            {
                Camps[0].Update(live, hero, dt);
                Camps[1].Update(live, hero, dt);
                if (Camps[0].Progress >= 1f) BreachedCamp = Camps[0];
                else if (Camps[1].Progress >= 1f) BreachedCamp = Camps[1];
                if (IsBreached && !_breachNotified)
                {
                    _breachNotified = true;
                    OnGateBreached?.Invoke(BreachedCamp.Name);
                }
            }
            else if (!IsOpen)
            {
                Lift = Mathf.Min(1f, Lift + dt / 1.8f);
                if (_portcullis != null)
                {
                    _portcullis.position = _portcullisClosedPos + Vector3.up * (Lift * 6.8f);
                }
            }
            else
            {
                Keep.Update(live, hero, dt);
                if (IsWon && !_wonNotified)
                {
                    _wonNotified = true;
                    OnKeepCaptured?.Invoke();
                }
            }
            RefreshRings();
        }

        public bool CanDeployAt(Vector3 worldPos) => IsOpen || worldPos.z < WallZ - WallHalfDepth - 1.0f;

        public bool IsSegmentClear(Vector3 a, Vector3 b, float margin = 0f)
        {
            float pad = WallHalfDepth + margin;
            if (Mathf.Min(a.z, b.z) > pad || Mathf.Max(a.z, b.z) < -pad) return true;
            if (!IsOpen) return false;
            float width = PassageHalfWidth - margin;
            if (Mathf.Abs(b.z) <= pad && Mathf.Abs(b.x) > width) return false;
            float dz = b.z - a.z;
            if (Mathf.Abs(dz) < 0.0001f) return Mathf.Abs(a.x) <= width && Mathf.Abs(b.x) <= width;
            float xPos = a.x + (b.x - a.x) * Mathf.Clamp01((pad - a.z) / dz);
            float xNeg = a.x + (b.x - a.x) * Mathf.Clamp01((-pad - a.z) / dz);
            return Mathf.Abs(xPos) <= width && Mathf.Abs(xNeg) <= width;
        }

        public void ConstrainPosition(ref Vector3 pos, float radius)
        {
            float limit = WallHalfDepth + radius + 0.05f;
            if (Mathf.Abs(pos.z) >= limit) return;
            if (IsOpen && Mathf.Abs(pos.x) < PassageHalfWidth)
            {
                pos.x = Mathf.Clamp(pos.x, -PassageHalfWidth + radius, PassageHalfWidth - radius);
            }
            else
            {
                pos.z = pos.z >= 0f ? limit : -limit;
            }
        }

        public Vector3 GetWaypoint(Vector3 pos, Vector3 goal, float lane, float radius)
        {
            if (IsSegmentClear(pos, goal, radius)) return goal;
            float side = pos.z < 0f ? -1f : 1f;
            float clampedLane = Mathf.Clamp(lane, -4.4f, 4.4f);
            if (!IsOpen)
            {
                return new Vector3(goal.x, goal.y, side * (WallHalfDepth + 2.2f));
            }
            if (Mathf.Abs(pos.x) > PassageHalfWidth - radius)
            {
                return new Vector3(clampedLane, goal.y, side * (WallHalfDepth + 2.2f));
            }
            if (side * goal.z > 0f) return new Vector3(clampedLane, goal.y, side * (WallHalfDepth + 2.4f));
            return new Vector3(clampedLane, goal.y, -side * (WallHalfDepth + 2.4f));
        }

        public Vector3 GetObjectiveFor(BattleSoldier unit, Vector3 anchor, float lane)
        {
            if (unit.IsAlly) return ActiveObjective.Position;
            if (!IsBreached) return anchor;
            if (unit.transform.position.z < 0f) return Keep.Position;
            float clamped = Mathf.Clamp(lane, -4.6f, 4.6f);
            if (Keep.Friendly > 0 || unit.Role == SoldierRole.Archer) return new Vector3(clamped, Keep.Position.y, Keep.Position.z);
            return new Vector3(clamped, 0f, 7.5f);
        }

        /// <summary>
        /// Zero-GC city siege tick: drives screen-capped defender reinforcements from intact
        /// Barracks/Stable/HQ anchors and defense tower targeting (enforcing blindRadius & attackRange).
        /// Callers receive target soldier indices in outTargets so they can apply damage cleanly.
        /// </summary>
        public int TickCitySiege(
            List<BattleSoldier> live,
            float dt,
            List<TowerShotEvent> outShots,
            List<BattleSoldier> outShotTargets,
            out ReinforcementSpawnEvent spawnEvt,
            out bool hasSpawn)
        {
            spawnEvt = default;
            hasSpawn = false;
            outShots?.Clear();
            outShotTargets?.Clear();
            if (CitySiege == null || CitySiege.Outcome != CityCaptureOutcome.None) return 0;

            _attackerPosScratch.Clear();
            _attackerIndexScratch.Clear();
            int aliveDefenders = 0;
            for (int i = 0; i < live.Count; i++)
            {
                BattleSoldier s = live[i];
                if (s == null || !s.IsAlive) continue;
                if (s.IsAlly)
                {
                    _attackerPosScratch.Add(s.transform.position);
                    _attackerIndexScratch.Add(i);
                }
                else
                {
                    aliveDefenders++;
                }
            }

            hasSpawn = CitySiege.TrySpawnReinforcement(dt, aliveDefenders, out spawnEvt);

            int fired = CitySiege.TickDefenseTowers(dt, _attackerPosScratch, outShots);
            if (outShots != null && outShotTargets != null)
            {
                for (int i = 0; i < outShots.Count; i++)
                {
                    int localIdx = outShots[i].TargetIndex;
                    int soldierIdx = (localIdx >= 0 && localIdx < _attackerIndexScratch.Count) ? _attackerIndexScratch[localIdx] : -1;
                    outShotTargets.Add(soldierIdx >= 0 && soldierIdx < live.Count ? live[soldierIdx] : null);
                }
            }
            return fired;
        }

        public string BuildStatusText()
        {
            if (CitySiege != null)
            {
                if (CitySiege.Outcome == CityCaptureOutcome.Surrender)
                    return "夺城 · 守军开城纳降（城建100%完好）";
                if (CitySiege.Outcome == CityCaptureOutcome.DirectAssault)
                    return "夺城 · 强攻破城（废墟待修）";
                string suffix = $"  |  守军池 {CitySiege.Layout.Summary.garrisonPool} · 兵营 {CitySiege.IntactSpawnerCount} · 塔防 {CitySiege.ActiveTowerCount}";
                if (!IsBreached)
                {
                    CaptureStandard obj = ActiveObjective;
                    return $"攻城 · 先取【{obj.Name}】 {Mathf.RoundToInt(obj.Progress * 100f)}%{suffix}";
                }
                if (!IsOpen)
                    return $"攻城 · {BreachedCamp.Name}已克！吊闸升起 {Mathf.RoundToInt(Lift * 100f)}%{suffix}";
                return $"攻城 · 夺取【府旗】 {Mathf.RoundToInt(Keep.Progress * 100f)}% (我 {Keep.Friendly}:{Keep.Guards}){suffix}";
            }
            if (!IsBreached)
            {
                CaptureStandard obj = ActiveObjective;
                return $"夺关 · 先取【{obj.Name}】 {Mathf.RoundToInt(obj.Progress * 100f)}%  (西 {Mathf.RoundToInt(Camps[0].Progress * 100f)}% / 东 {Mathf.RoundToInt(Camps[1].Progress * 100f)}%)";
            }
            if (!IsOpen)
            {
                return $"夺关 · {BreachedCamp.Name}已克！吊闸升起中 {Mathf.RoundToInt(Lift * 100f)}%";
            }
            return $"夺关 · 攻占内城【府旗】 {Mathf.RoundToInt(Keep.Progress * 100f)}%  (我 {Keep.Friendly} : 敌 {Keep.Guards})";
        }

        private void BuildRingVisual(Transform parent, CaptureStandard std)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh) { enableInstancing = false };
            mat.SetColor("_BaseColor", new Color(0.95f, 0.42f, 0.20f, 0.9f));
            _ownedMats.Add(mat);

            const int segs = 40;
            float inner = std.Radius - 0.36f;
            float outer = std.Radius + 0.08f;
            var verts = new Vector3[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[i * 2] = new Vector3(ca * inner, 0.14f, sa * inner);
                verts[i * 2 + 1] = new Vector3(ca * outer, 0.14f, sa * outer);
                int n = (i + 1) % segs;
                int t = i * 6;
                tris[t] = i * 2; tris[t + 1] = n * 2 + 1; tris[t + 2] = i * 2 + 1;
                tris[t + 3] = i * 2; tris[t + 4] = n * 2; tris[t + 5] = n * 2 + 1;
            }
            var mesh = new Mesh { name = "SiegeRing_" + std.Name };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();

            var go = new GameObject("SiegeRing_" + std.Name);
            go.transform.SetParent(parent, false);
            go.transform.position = std.Position;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            std.RingRenderer = mr;
            std.RingMat = mat;
        }

        private void RefreshRings()
        {
            Color enemyCol = new(0.92f, 0.30f, 0.22f, 0.92f);
            Color focusCol = new(1.00f, 0.80f, 0.26f, 0.96f);
            Color capturedCol = new(0.20f, 0.88f, 0.64f, 0.96f);
            for (int i = 0; i < 2; i++)
            {
                if (Camps[i].RingMat == null) continue;
                bool active = !IsBreached && i == FocusIndex;
                Color baseC = active ? focusCol : enemyCol;
                Color c = Color.Lerp(baseC, capturedCol, Camps[i].Progress);
                if (IsBreached && BreachedCamp != Camps[i]) c = new Color(0.45f, 0.45f, 0.45f, 0.5f);
                Camps[i].RingMat.SetColor("_BaseColor", c);
            }
            if (Keep.RingMat != null)
            {
                Color baseC = IsBreached ? focusCol : new Color(0.58f, 0.24f, 0.20f, 0.65f);
                Keep.RingMat.SetColor("_BaseColor", Color.Lerp(baseC, capturedCol, Keep.Progress));
            }
        }
    }
}

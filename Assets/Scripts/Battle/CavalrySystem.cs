using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Battle
{
    public enum CavalryManeuver
    {
        Accel = 0,
        Charge = 1,
        Pass = 2,
        Turn = 3,
        Regroup = 4
    }

    public struct ChargeImpactResult
    {
        public bool Hit;
        public float Damage;
        public bool Stopped;
        public bool Unseat;
    }

    /// <summary>
    /// Warhorse kinematics & cycle-charge AI ported from E:\game\src\battle\cavalry.ts & charge.ts.
    /// Forward is +Z (sin(yaw), cos(yaw)). Always moves along actual heading (zero sideways slide),
    /// clamps turn rate by lateral acceleration, tracks stamina & stability, and falls back smoothly
    /// to standard waypoint navigation across bridges & siege gates while preserving current speed.
    /// </summary>
    public sealed class MountKinematics
    {
        public const float Accel = 8.2f;
        public const float Brake = 9.5f;
        public const float TopSpeed = 16.5f;
        public const float MaxTurn = 2.65f;
        public const float SideLimit = 13.2f;

        public float Yaw;
        public float Speed;
        public float TargetSpeed;
        public float Acceleration;
        public float TurnRate;
        public float Bank;
        public float Lean;
        public float Energy = 100f;
        public float Endurance = 1f;
        public float Impact = 1f;
        public float Stability = 100f;
        public bool Tired;
        public float BlockedTimer;
        public float ChargeCooldown;
        public CavalryManeuver Maneuver = CavalryManeuver.Accel;
        public bool HasFormationSlot;
        public Vector3 FormationSlot;
        public bool Launch = true;

        private float _phaseTime;
        private Vector3 _endPoint;
        private Vector2 _chargeDir = Vector2.up;
        private bool _attackedInPass;

        public float CurrentMaxTurn => Mathf.Min(MaxTurn, SideLimit / Mathf.Max(1f, Mathf.Abs(Speed)));
        public Vector3 Forward => new(Mathf.Sin(Yaw), 0f, Mathf.Cos(Yaw));
        public Vector3 Velocity => Forward * Speed;

        public static float WrapAngleRad(float a) => Mathf.Atan2(Mathf.Sin(a), Mathf.Cos(a));

        public void Reset(bool stop = false)
        {
            Maneuver = CavalryManeuver.Accel;
            _phaseTime = 0f;
            _attackedInPass = false;
            if (stop)
            {
                Speed = 0f;
                TurnRate = 0f;
                TargetSpeed = 0f;
            }
        }

        public void Tick(float dt, float slope)
        {
            if (BlockedTimer > 0f) BlockedTimer = Mathf.Max(0f, BlockedTimer - dt);
            if (ChargeCooldown > 0f) ChargeCooldown = Mathf.Max(0f, ChargeCooldown - dt);
            Stability = Mathf.Min(100f, Stability + dt * 9.5f);
            float drain = (Speed > 10f ? -11f : 7.5f) - Mathf.Max(0f, slope * Speed) * 4f;
            Energy = Mathf.Clamp(Energy + (drain < 0f ? drain / Endurance : drain) * dt, 0f, 100f);
            Tired = Energy < (Tired ? 38f : 5f);
        }

        public void Move(ref Vector3 pos, float desiredSpeed, float steering, float slope, float dt, float speedMult = 1f)
        {
            float uphill = Mathf.Clamp(slope * Mathf.Sign(desiredSpeed), -0.08f, 0.49f);
            float cap = (Tired ? 7.6f : TopSpeed) * Mathf.Clamp(speedMult, 0.7f, 1.45f);
            TargetSpeed = BlockedTimer > 0f ? 0f : Mathf.Clamp(desiredSpeed * (1f - uphill * 1.25f), -3.2f, cap);
            bool braking = TargetSpeed * Speed < 0f || Mathf.Abs(TargetSpeed) < Mathf.Abs(Speed);
            float prev = Speed;
            float maxDelta = (braking ? Brake : Accel) * dt;
            Speed += Mathf.Clamp(TargetSpeed - prev, -maxDelta, maxDelta);
            Acceleration = dt > 0.0001f ? (Speed - prev) / dt : 0f;

            float smooth = 1f - Mathf.Exp(-8f * dt);
            float maxT = CurrentMaxTurn;
            TurnRate = Mathf.Clamp(TurnRate + (Mathf.Clamp(steering, -1f, 1f) * maxT - TurnRate) * smooth, -maxT, maxT);
            Yaw = WrapAngleRad(Yaw + TurnRate * dt);
            Bank += (Mathf.Clamp(-Speed * TurnRate * 0.024f, -0.26f, 0.26f) - Bank) * smooth;
            Lean += (Mathf.Clamp(-Acceleration * 0.016f, -0.20f, 0.20f) - Lean) * smooth;

            float step = Speed * dt;
            pos.x += Mathf.Sin(Yaw) * step;
            pos.z += Mathf.Cos(Yaw) * step;
        }

        public void Drive(ref Vector3 pos, float dx, float dz, float pace, Vector2 avoid, float slope, float dt, float speedMult = 1f)
        {
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float inf = Mathf.Min(1f, d * 0.22f);
            float heading = Mathf.Atan2(dx + avoid.x * inf, dz + avoid.y * inf);
            float delta = WrapAngleRad(heading - Yaw);
            float desired = d < 0.35f ? 0f : Mathf.Min(pace, Mathf.Sqrt(21f * d)) * Mathf.Max(0f, Mathf.Cos(delta));
            Move(ref pos, desired, d > 0.25f ? delta * 2.0f : 0f, slope, dt, speedMult);
        }

        /// <summary>
        /// Seek-style sustained breakthrough steering (inspired by unity-movement-ai SteeringBasics).
        /// Keeps minimum forward gallop thrust even while curving, preventing sudden Cos(delta) braking stalls!
        /// </summary>
        public void DriveCharge(ref Vector3 pos, float dx, float dz, float pace, Vector2 avoid, float slope, float dt, float speedMult = 1f)
        {
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float heading = Mathf.Atan2(dx + avoid.x, dz + avoid.y);
            float delta = WrapAngleRad(heading - Yaw);
            float turnFactor = Mathf.Lerp(0.68f, 1.0f, Mathf.Clamp01(Mathf.Cos(delta) * 0.5f + 0.5f));
            float desired = pace * turnFactor;
            Move(ref pos, desired, delta * 2.15f, slope, dt, speedMult);
        }

        public void CommitChargeCooldown(float seconds = 0.12f)
        {
            ChargeCooldown = Mathf.Max(ChargeCooldown, seconds);
        }

        // Mounted melee and steering must agree on where the pass-through manoeuvre is possible.
        public static bool CanChargeAt(Vector3 pos, Vector3 goal)
        {
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Siege || BattleTerrainHeight.WallBoxes.Count > 0) return false;
            return !BattleTerrainHeight.HasRiverAndBridge || (Mathf.Abs(pos.z) >= 22f
                && (pos.z * goal.z > 0f || Mathf.Abs(pos.z) >= 34f));
        }

        public bool RunAiCharge(
            ref Vector3 pos,
            Vector3 goal,
            bool hasLiveTarget,
            float pace,
            Vector2 avoid,
            float slope,
            float seedSign,
            float dt,
            float speedMult,
            out bool shouldSwing, float weaponReach = 2.6f, float windup = .24f)
        {
            shouldSwing = false;
            float edge = BattleTerrainHeight.ActiveHalfExtent - 4f;

            if (!CanChargeAt(pos, goal)) return false;

            if (BlockedTimer > 0f)
            {
                Move(ref pos, 0f, 0f, slope, dt, speedMult);
                return true;
            }

            _phaseTime += dt;
            float d = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(goal.x, goal.z));

            if (Maneuver == CavalryManeuver.Regroup)
            {
                // Keep trotting smoothly on a wide arc instead of dead-stopping in place!
                Vector3 wp = BattleTerrainHeight.WaypointAroundObstacles(pos, goal, 0.9f);
                DriveCharge(ref pos, wp.x - pos.x, wp.z - pos.z, pace * 1.15f, avoid * 0.35f, slope, dt, speedMult);
                if (_phaseTime > 0.35f) Reset(false);
                return true;
            }

            if (Maneuver == CavalryManeuver.Accel)
            {
                if (HasFormationSlot && (!Launch || d > 8.5f))
                {
                    Vector3 wp = BattleTerrainHeight.WaypointAroundObstacles(pos, FormationSlot, 0.9f);
                    DriveCharge(ref pos, wp.x - pos.x, wp.z - pos.z, pace * (Launch ? 1.82f : 1.0f), avoid * 0.45f, slope, dt, speedMult);
                    return true;
                }
                Vector3 next = BattleTerrainHeight.WaypointAroundObstacles(pos, goal, 0.9f);
                float dx = next.x - pos.x;
                float dz = next.z - pos.z;
                float nd = Mathf.Max(0.001f, Mathf.Sqrt(dx * dx + dz * dz));
                bool aligned = (dx * Mathf.Sin(Yaw) + dz * Mathf.Cos(Yaw)) > 0.72f * nd;
                if ((next - goal).sqrMagnitude < 0.01f && aligned && d < 18f && Speed > 3.5f)
                {
                    _chargeDir = new Vector2((goal.x - pos.x) / Mathf.Max(0.1f, d), (goal.z - pos.z) / Mathf.Max(0.1f, d));
                    _endPoint = new Vector3(
                        Mathf.Clamp(goal.x + _chargeDir.x * 28f, -edge, edge),
                        0f,
                        Mathf.Clamp(goal.z + _chargeDir.y * 28f, -edge, edge));
                    Maneuver = CavalryManeuver.Charge;
                    _phaseTime = 0f;
                    _attackedInPass = false;
                }
                else
                {
                    // Never drop back into stationary infantry melee while ordered to Charge!
                    DriveCharge(ref pos, dx, dz, pace * 1.88f, avoid * 0.40f, slope, dt, speedMult);
                    return true;
                }
            }

            if (Maneuver == CavalryManeuver.Charge || Maneuver == CavalryManeuver.Pass)
            {
                Vector3 next = BattleTerrainHeight.WaypointAroundObstacles(pos, _endPoint, 0.9f);
                float left = (_endPoint.x - pos.x) * _chargeDir.x + (_endPoint.z - pos.z) * _chargeDir.y;
                if (left < 18f) Maneuver = CavalryManeuver.Pass;
                if (hasLiveTarget && !_attackedInPass && d < weaponReach + Speed * windup
                    && ((goal.x - pos.x) * _chargeDir.x + (goal.z - pos.z) * _chargeDir.y) > 0f)
                {
                    shouldSwing = true;
                    _attackedInPass = true;
                }
                if (left > 2f && _phaseTime < 4.2f && (next - _endPoint).sqrMagnitude < 0.01f)
                {
                    // Use ONLY predictive friendly-cavalry wedge avoidance (passed in `avoid`) — never avoid enemy infantry!
                    DriveCharge(ref pos, next.x - pos.x, next.z - pos.z, pace * 1.98f, avoid * 0.85f, slope, dt, speedMult);
                    return true;
                }
                _endPoint = new Vector3(
                    Mathf.Clamp(pos.x - _chargeDir.y * seedSign * 11f, -edge, edge),
                    0f,
                    Mathf.Clamp(pos.z + _chargeDir.x * seedSign * 11f, -edge, edge));
                Maneuver = CavalryManeuver.Turn;
                _phaseTime = 0f;
            }

            Vector3 turnNext = BattleTerrainHeight.WaypointAroundObstacles(pos, _endPoint, 0.9f);
            Drive(ref pos, turnNext.x - pos.x, turnNext.z - pos.z, pace * 0.88f, avoid, slope, dt, speedMult);
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(_endPoint.x, _endPoint.z)) < 2.2f || _phaseTime > 2.5f)
            {
                Maneuver = CavalryManeuver.Regroup;
                _phaseTime = 0f;
            }
            return true;
        }

        public static ChargeImpactResult ResolveChargeContact(
            MountKinematics mount,
            bool riderHeavy,
            bool targetMounted,
            bool targetHeavy,
            bool targetBraced,
            int targetNeighbors,
            Vector3 rPos,
            Vector3 rVel,
            Vector3 tPos,
            Vector3 tVel,
            Vector3 tFwd,
            ArmorTier tArmor,
            bool applyCooldown = true)
        {
            var res = new ChargeImpactResult();
            if (mount == null || mount.BlockedTimer > 0f || mount.ChargeCooldown > 0f) return res;
            float dx = tPos.x - rPos.x;
            float dz = tPos.z - rPos.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < 0.001f || d > 2.15f) return res;

            float alignment = (dx * Mathf.Sin(mount.Yaw) + dz * Mathf.Cos(mount.Yaw)) / d;
            float closing = ((rVel.x - tVel.x) * dx + (rVel.z - tVel.z) * dz) / d;
            if (alignment < 0.56f || closing < 5.0f) return res;

            bool front = (-(dx * tFwd.x + dz * tFwd.z) / d) > 0.44f;
            bool wall = front && (targetHeavy || targetNeighbors >= 3) && targetNeighbors >= 2;
            float mass = CampaignCatalog.Armors[(int)tArmor].Mass;
            float resistance = mass * (targetMounted ? 1.75f : 1f) * (wall ? 1.55f : 1f) * (targetBraced && front ? 1.95f : 1f) * (front ? 1f : 0.72f);
            float momentum = mount.Impact * Mathf.Min(20f, closing) * alignment * (riderHeavy ? 1.24f : 1f) * (0.68f + 0.32f * mount.Energy / 100f);
            float shock = resistance * (7f + momentum) * (0.9f + Mathf.Min(4, targetNeighbors) * 0.1f);

            // Mass-momentum breakthrough physics (inspired by RBM linear momentum model: horse mass >> footman mass)
            float horseMass = riderHeavy ? 650f : 450f;
            float targetMass = (targetMounted ? 420f : (targetHeavy ? 115f : 80f)) * mass * (targetBraced && front ? 2.4f : 1f);
            float dragFrac = Mathf.Clamp(targetMass / (horseMass + targetMass) * 0.55f, 0.03f, 0.34f);
            mount.Speed *= (1f - dragFrac);
            mount.Energy = Mathf.Max(0f, mount.Energy - shock * (targetBraced && front ? 0.18f : 0.06f));
            mount.Stability = Mathf.Max(0f, mount.Stability - shock * (targetBraced && front ? 0.85f : 0.22f));
            if (applyCooldown) mount.CommitChargeCooldown();

            // RBM rule: a fast warhorse (> 5m/s) only stops/unseats against frontal braced polearms or a dense shield/heavy wall
            bool stopped = ((targetBraced && front && mount.Stability < 22f) || (wall && mount.Stability < 15f) || mount.Speed < 3.2f);
            if (stopped)
            {
                mount.Reset(false);
                mount.BlockedTimer = 0.24f;
                mount.Maneuver = CavalryManeuver.Turn;
            }
            res.Hit = true;
            res.Stopped = stopped;
            res.Unseat = (targetBraced && front && mount.Stability <= 0f) || (mount.Speed < 5.0f && mount.Stability <= 0f);
            res.Damage = Mathf.Max(20f, momentum * 3.25f / Mathf.Max(0.75f, resistance));
            return res;
        }
    }

    /// <summary>
    /// Shared per-side cavalry squadron cycle-charge coordinator (ported from horseFormation.ts).
    /// Assigns cohesive flanking approach & pass slots without per-rider full-army scans.
    /// </summary>
    public sealed class CavalrySquadronDirector
    {
        private enum Stage { Gather, Approach, Pass, Regroup }

        private Stage _stage = Stage.Gather;
        private float _elapsed;
        private BattleSoldier _target;
        private Vector3 _center;
        private float _side = 1f;
        private float _yaw;
        private int _width = 4;
        private bool _flank;
        private readonly List<BattleSoldier> _riders = new(64);
        private readonly List<BattleSoldier> _opponents = new(64);

        public void Update(List<BattleSoldier> all, bool isAlly, float dt)
        {
            _riders.Clear();
            _opponents.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                BattleSoldier s = all[i];
                if (s == null || !s.IsAlive) continue;
                if (s.IsAlly == isAlly)
                {
                    if (s.IsMounted && s.CurrentOrder == ArmyOrder.Charge) _riders.Add(s);
                }
                else
                {
                    _opponents.Add(s);
                }
            }
            if (_riders.Count == 0 || _opponents.Count == 0)
            {
                _stage = Stage.Gather;
                _elapsed = 0f;
                _target = null;
                return;
            }

            _elapsed += dt;
            Vector3 avg = Vector3.zero;
            for (int i = 0; i < _riders.Count; i++) avg += _riders[i].transform.position;
            avg /= _riders.Count;

            if ((_target == null || !_target.IsAlive) && _stage != Stage.Regroup)
            {
                float best = float.MaxValue;
                for (int i = 0; i < _opponents.Count; i++)
                {
                    BattleSoldier o = _opponents[i];
                    float score = Vector2.Distance(new Vector2(o.transform.position.x, o.transform.position.z), new Vector2(avg.x, avg.z))
                                + (o.Role == SoldierRole.Archer ? -14f : (o.IsMounted ? 9f : 0f));
                    if (score < best) { best = score; _target = o; }
                }
                Vector3 tp = _target.transform.position;
                _yaw = Mathf.Atan2(tp.x - avg.x, tp.z - avg.z);
                _width = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(_riders.Count * 3.0f)), 4, 24);
                _center = avg;
                _flank = Vector2.Distance(new Vector2(tp.x, tp.z), new Vector2(avg.x, avg.z)) > 48f && _riders.Count >= 4 && _riders.Count <= 36;
            }

            if (_target == null) return;
            Vector3 targetPos = _target.transform.position;
            float gap = Vector2.Distance(new Vector2(targetPos.x, targetPos.z), new Vector2(avg.x, avg.z));
            if ((_stage == Stage.Gather || _stage == Stage.Approach) && gap > 10f)
            {
                float wantYaw = Mathf.Atan2(targetPos.x - avg.x, targetPos.z - avg.z);
                _yaw = MountKinematics.WrapAngleRad(_yaw + MountKinematics.WrapAngleRad(wantYaw - _yaw) * Mathf.Min(1f, dt * 2.4f));
            }
            float sin = Mathf.Sin(_yaw), cos = Mathf.Cos(_yaw);
            float edge = BattleTerrainHeight.ActiveHalfExtent - 6f;

            if (_stage == Stage.Gather && (_elapsed > 1.2f || gap < 26f)) { _stage = Stage.Approach; _elapsed = 0f; }
            else if (_stage == Stage.Approach && (gap < 6.0f || _elapsed > 12f)) { _stage = Stage.Pass; _elapsed = 0f; }
            else if (_stage == Stage.Pass && _elapsed > 4.2f)
            {
                _stage = Stage.Regroup; _elapsed = 0f;
                _side *= -1f;
                _center = new Vector3(
                    Mathf.Clamp(targetPos.x + sin * 22f + cos * _side * 14f, -edge, edge),
                    0f,
                    Mathf.Clamp(targetPos.z + cos * 22f - sin * _side * 14f, -edge, edge));
            }
            else if (_stage == Stage.Regroup && _elapsed > 3.2f)
            {
                _stage = Stage.Gather; _elapsed = 0f;
                _target = null;
                for (int i = 0; i < _riders.Count; i++) _riders[i].SetCavalrySlot(false, Vector3.zero, true);
                return;
            }

            bool group = _stage == Stage.Gather || _stage == Stage.Regroup;
            Vector3 baseP = group ? _center : targetPos;
            float flankOff = _stage == Stage.Approach && _flank ? _side * Mathf.Min(16f, Mathf.Max(0f, gap - 22f) * 0.45f) : 0f;
            float rankSpacing = group ? 3.1f : 2.75f;
            for (int i = 0; i < _riders.Count; i++)
            {
                int row = i / _width;
                int cols = Mathf.Min(_width, _riders.Count - row * _width);
                float lateral = ((i % _width) - (cols - 1) * 0.5f) * 2.55f + flankOff;
                float back = row * rankSpacing;
                Vector3 slot = new(
                    Mathf.Clamp(baseP.x + cos * lateral - sin * back, -edge, edge),
                    0f,
                    Mathf.Clamp(baseP.z - sin * lateral - cos * back, -edge, edge));
                _riders[i].SetCavalrySlot(_stage != Stage.Pass, slot, !group);
            }
        }
    }

    /// <summary>
    /// A single skinned contact point on the Horse Pro saddle, evaluated after the gait.
    /// </summary>
    public sealed class HorseProSeat
    {
        readonly Transform pelvis, spine, middle, front;

        // Horse_PolyArt.fbx / Saddle PA. Average the nine central seat vertices
        // in each bone's bind space. FBX centimetres -> Unity metres, X mirrored.
        public Vector3 Position =>
            middle.TransformPoint(new Vector3(-.09664f, -.25718f, .00045f)) * .604129f +
            spine.TransformPoint(new Vector3(-.37387f, -.27085f, .00045f)) * .325516f +
            front.TransformPoint(new Vector3(.21585f, -.25621f, .00045f)) * .038081f +
            pelvis.TransformPoint(new Vector3(-.15629f, .45012f, .00045f)) * .032274f;

        public Transform Anchor => middle;

        private HorseProSeat(Transform center)
        {
            middle = center;
            spine = center.parent;
            pelvis = spine.parent;
            front = center.Find("Spine2");
        }

        public static HorseProSeat Bind(Transform horse)
        {
            foreach (var bone in horse.GetComponentsInChildren<Transform>(true))
            {
                if (bone.name != "Spine1" || !bone.parent || bone.parent.name != "Spine" ||
                    !bone.parent.parent || bone.parent.parent.name != "Pelvis" || !bone.Find("Spine2")) continue;
                return new HorseProSeat(bone);
            }
            return null;
        }
    }

    [DefaultExecutionOrder(100)]
    public sealed class WarHorseVisual : MonoBehaviour
    {
        public Transform SaddleSocket { get; private set; }
        public Transform TiltPivot { get; private set; }
        private Animator _anim;
        private Transform _boundRider;
        private Transform _boundHips;
        private string _state = "";
        private bool _fullGaits;
        private float _lastRate = -1f;
        private Quaternion _tiltRest;
        private HorseProSeat _seat;
        public bool IsSyntyHorse { get; private set; }
        public string ActiveMountId { get; private set; }
        public int ActiveHorseArmorTier { get; private set; }
        private Transform _hornSocket;
        private Transform _wingsSocket;
        private Renderer _horseBodyRenderer;
        private Renderer _armourRenderer;
        private Renderer _saddleRenderer;
        private Renderer _reinsRenderer;
        private Material _defaultBodyMat;
        private Material _defaultArmourMat;

        /// <summary>
        /// Optionally binds a rider so WarHorseVisual aligns them deterministically in LateUpdate (order 100)
        /// right after horse Animator bone evaluation, eliminating 1-frame vertical riding jitter.
        /// </summary>
        public void BindRider(Transform rider, Transform hips)
        {
            _boundRider = rider;
            _boundHips = hips;
        }

        public void ClearRider()
        {
            _boundRider = null;
            _boundHips = null;
        }

        private void LateUpdate()
        {
            if (_boundRider != null && _boundHips != null && gameObject.activeInHierarchy)
                AlignRider(_boundRider, _boundHips);
        }

        public static string RiderGait(float speed)
        {
            float pace = Mathf.Abs(speed);
            return pace > 13.5f ? "ride_sprint" : pace > 9.5f ? "ride_gallop" :
                pace > 3.2f ? "ride_trot" : pace > .35f ? "ride_walk" : "ride_idle";
        }

        public static Transform FindRiderHips(Animator animator)
        {
            if (!animator) return null;
            if (animator.isHuman && animator.avatar && animator.avatar.isValid)
            {
                Transform h = animator.GetBoneTransform(HumanBodyBones.Hips);
                // Guard against mis-mapped Synty avatars where HumanBodyBones.Hips points to Root (feet)
                if (h != null && h.name != "Root") return h;
            }
            foreach (var bone in animator.GetComponentsInChildren<Transform>(true))
                if (bone.name is "Hips" or "pelvis" or "R_Pelvis") return bone;
            return null;
        }

        // After animation evaluation, translate the visual only. The gait owns all limb rotations.
        public void AlignRider(Transform rider, Transform hips)
        {
            if (!rider || !hips || !rider.parent) return;
            // The old prefab socket is behind the seat. Follow the rendered saddle instead.
            Vector3 surface;
            if (_seat != null)
            {
                surface = _seat.Position;
                if (SaddleSocket) SaddleSocket.position = surface;
            }
            else
            {
                var seat = SaddleSocket ? transform.InverseTransformPoint(SaddleSocket.position) : Vector3.zero;
                if (seat.y < .8f || seat.y > 2.35f || Mathf.Abs(seat.x) > .65f || Mathf.Abs(seat.z) > .95f)
                    seat = _fullGaits ? new Vector3(0,1.49f,.05f) : new Vector3(0,1.62f,-.05f);
                surface = transform.TransformPoint(seat);
            }
            var up = SaddleSocket && Vector3.Dot(SaddleSocket.up, transform.up) > .65f
                ? SaddleSocket.up : transform.up;
            Vector3 target = surface + up * rider.TransformVector(Vector3.up * .11f).magnitude;
            rider.position += target - hips.position;
        }

        public void Init(Color? saddleColor = null, bool crowdMount = false)
        {
            _anim = GetComponentInChildren<Animator>(true);
            if (_anim != null)
            {
                _anim.applyRootMotion = false;
                if (crowdMount) _anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                _fullGaits = _anim.runtimeAnimatorController && _anim.HasState(0, Animator.StringToHash("trot"));
            }
            TiltPivot = transform.childCount > 0 ? transform.GetChild(0) : transform;
            _tiltRest = TiltPivot.localRotation;
            _seat = !crowdMount || _fullGaits ? HorseProSeat.Bind(transform) : null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "saddleSocket") SaddleSocket = t;
                else if (t.name == "MountHornSocket") _hornSocket = t;
                else if (t.name == "MountWingsSocket") _wingsSocket = t;
            }
            IsSyntyHorse = name.Contains("Synty") || transform.Find("SyntyHorseMesh") != null;
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if ((_hornSocket != null && smr.transform.IsChildOf(_hornSocket)) ||
                    (_wingsSocket != null && smr.transform.IsChildOf(_wingsSocket))) continue;
                string rn = smr.name;
                if (rn.IndexOf("Armour", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _armourRenderer = smr;
                    _defaultArmourMat = smr.sharedMaterial;
                }
                else if (rn.IndexOf("Saddle", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    _saddleRenderer = smr;
                else if (rn.IndexOf("Reins", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    _reinsRenderer = smr;
                else if (rn.IndexOf("Body", System.StringComparison.OrdinalIgnoreCase) >= 0 || rn == "Horse")
                {
                    _horseBodyRenderer = smr;
                    _defaultBodyMat = smr.sharedMaterial;
                }
            }
            if (_horseBodyRenderer == null)
            {
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if ((_hornSocket != null && r.transform.IsChildOf(_hornSocket)) ||
                        (_wingsSocket != null && r.transform.IsChildOf(_wingsSocket)) ||
                        r == _armourRenderer || r == _saddleRenderer || r == _reinsRenderer) continue;
                    _horseBodyRenderer = r;
                    _defaultBodyMat = r.sharedMaterial;
                    break;
                }
            }
            if (saddleColor.HasValue)
            {
                foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                {
                    Material[] mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] != null && mats[i].name.Contains("HorseSaddle"))
                        {
                            var props = new MaterialPropertyBlock();
                            r.GetPropertyBlock(props,i);
                            props.SetColor("_BaseColor", saddleColor.Value);
                            r.SetPropertyBlock(props,i);
                        }
                    }
                }
            }
        }

        public void UpdatePose(float speed, float bankRad, float leanRad, bool dead)
        {
            float abs = Mathf.Abs(speed);
            string want = "idle";
            if (dead) want = "fall";
            else if (_fullGaits)
            {
                // Full 5-gait Horse Animset Pro transitions
                want = abs > 13.5f ? "sprint"
                     : abs > 9.5f ? "gallop"
                     : abs > 6.5f ? "canter"
                     : abs > 3.2f ? "trot"
                     : abs > 0.35f ? "walk"
                     : "idle";
            }
            else
            {
                want = abs > 6.8f ? "charge" : (abs > 0.35f ? "walk" : "idle");
            }
            if (_anim != null && _state != want)
            {
                _state = want;
                _anim.CrossFadeInFixedTime(want, 0.14f, 0);
            }
            float rate = want switch
            {
                "walk" => Mathf.Clamp(abs / 3.4f, .7f, 1.5f),
                "trot" or "canter" => Mathf.Clamp(abs / 6.5f, .8f, 1.35f),
                "gallop" or "sprint" or "charge" => Mathf.Clamp(abs / 11.5f, .88f, 1.45f),
                _ => 1f
            };
            if (_anim && Mathf.Abs(_lastRate - rate) > .015f)
            {
                _anim.speed = rate;
                _lastRate = rate;
            }

            if (TiltPivot != null)
            {
                TiltPivot.localRotation = Quaternion.Euler(leanRad * Mathf.Rad2Deg, 0, bankRad * Mathf.Rad2Deg) * _tiltRest;
            }
        }

        /// <summary>
        /// Applies tiered mount visuals (coat material, unicorn horn, pegasus wings, horse armor sheen/tint).
        /// Uses MaterialPropertyBlock for per-instance coat/barding tint to preserve SRP Batcher compatibility.
        /// </summary>
        public void ApplyMountAppearance(EquipMountDef mount, int horseArmorTier, Color? factionTint = null)
        {
            ActiveMountId = mount != null ? mount.Id : null;
            ActiveHorseArmorTier = horseArmorTier;
            if (_hornSocket == null || _wingsSocket == null)
            {
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "MountHornSocket") _hornSocket = t;
                    else if (t.name == "MountWingsSocket") _wingsSocket = t;
                }
            }
            bool hasHorn = mount != null && mount.HasHorn;
            bool hasWings = mount != null && mount.HasWings;
            if (_hornSocket != null) _hornSocket.gameObject.SetActive(hasHorn);
            if (_wingsSocket != null) _wingsSocket.gameObject.SetActive(hasWings);

            var armor = EquipmentCatalog.FindHorseArmor(horseArmorTier);
            bool showArmour = armor.TierIndex >= 2;
            if (_armourRenderer != null) _armourRenderer.gameObject.SetActive(showArmour);
            if (_saddleRenderer != null) _saddleRenderer.gameObject.SetActive(true);
            if (_reinsRenderer != null) _reinsRenderer.gameObject.SetActive(true);

            var cat = MountVisualCatalog.Load();
            Color coatColor = mount != null ? mount.CoatTint : Color.white;
            // Keep team colors on tack and barding, away from the hair and hooves.

            // Horse body coat:
            //  - SyntyHorse uses 10 crisp 1024x1024 hand-painted coats (keep _BaseColor pure white so art shines!)
            //  - PolyArt reuses the mesh with a separate coat palette.
            if (_horseBodyRenderer != null)
            {
                if (IsSyntyHorse && cat != null && cat.syntyCoatMaterials != null && cat.syntyCoatMaterials.Length > 0)
                {
                    Material syntyMat = cat.ResolveCoatMaterial(mount, true);
                    _horseBodyRenderer.sharedMaterial = syntyMat != null ? syntyMat : _defaultBodyMat;
                    if (_saddleRenderer != null && syntyMat != null) _saddleRenderer.sharedMaterial = syntyMat;
                    if (_reinsRenderer != null && syntyMat != null) _reinsRenderer.sharedMaterial = syntyMat;

                    Color syntyTint = Color.Lerp(Color.white, armor.BardingTint, 0.06f * Mathf.Clamp(armor.TierIndex, 0, 2));
                    if (factionTint.HasValue) syntyTint = Color.Lerp(syntyTint, factionTint.Value, 0.10f);
                    ApplyMpb(_horseBodyRenderer, syntyTint, 0.04f, 0.18f);
                    ApplyMpb(_saddleRenderer, Color.Lerp(Color.white, armor.BardingTint, 0.28f), armor.Metallic * 0.5f, 0.24f);
                    ApplyMpb(_reinsRenderer, Color.Lerp(Color.white, armor.BardingTint, 0.28f), armor.Metallic * 0.5f, 0.24f);
                    return;
                }

                _horseBodyRenderer.sharedMaterial = _defaultBodyMat;
                var bodyBlock = new MaterialPropertyBlock();
                _horseBodyRenderer.GetPropertyBlock(bodyBlock);
                if (cat && !IsSyntyHorse) bodyBlock.SetTexture("_BaseMap", cat.FieldPalette(false));
                bodyBlock.SetColor("_BaseColor", coatColor);
                bodyBlock.SetFloat("_Metallic", 0f);
                bodyBlock.SetFloat("_Smoothness", .17f);
                _horseBodyRenderer.SetPropertyBlock(bodyBlock);
            }

            // Reserve warm metal for trim so the rider remains the focal point.
            if (_armourRenderer != null && showArmour)
            {
                bool royalGold = armor.TierIndex >= 5 || (mount != null && mount.CoatIndex == 2 && !mount.UseSyntyModel);
                _armourRenderer.sharedMaterial = _defaultArmourMat;

                Color armTint = armor.BardingTint;
                if (factionTint.HasValue) armTint = Color.Lerp(armTint, factionTint.Value, 0.25f);
                if (mount != null && mount.Id == "mount_sp") armTint = new Color(1.0f, 0.72f, 0.62f, 1f);
                if (mount != null && mount.Id == "mount_sp2") armTint = new Color(1.0f, 0.96f, 0.84f, 1f);

                var mpb = new MaterialPropertyBlock();
                _armourRenderer.GetPropertyBlock(mpb);
                if (cat && !IsSyntyHorse) mpb.SetTexture("_BaseMap", cat.FieldPalette(true));
                if (royalGold) armTint = Color.Lerp(armTint, new Color(1f, .81f, .54f), .46f);
                mpb.SetColor("_BaseColor", armTint);
                if (_armourRenderer.sharedMaterial != null)
                {
                    if (_armourRenderer.sharedMaterial.HasProperty("_Metallic")) mpb.SetFloat("_Metallic", armor.Metallic);
                    if (_armourRenderer.sharedMaterial.HasProperty("_Smoothness")) mpb.SetFloat("_Smoothness", armor.Smoothness);
                }
                _armourRenderer.SetPropertyBlock(mpb);
            }

            // Saddle & reins: blend lightly with faction/barding tone
            Color tackTint = Color.Lerp(new Color(0.95f, 0.88f, 0.80f, 1f), armor.BardingTint, 0.30f);
            if (factionTint.HasValue) tackTint = Color.Lerp(tackTint, factionTint.Value, 0.35f);
            if (_saddleRenderer != null)
            {
                var mpb = new MaterialPropertyBlock();
                _saddleRenderer.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", tackTint);
                _saddleRenderer.SetPropertyBlock(mpb);
            }
            if (_reinsRenderer != null)
            {
                var mpb = new MaterialPropertyBlock();
                _reinsRenderer.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", tackTint);
                _reinsRenderer.SetPropertyBlock(mpb);
            }
        }

        private static void ApplyMpb(Renderer r, Color color, float metallic, float smoothness)
        {
            if (r == null) return;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", color);
            if (r.sharedMaterial != null)
            {
                if (r.sharedMaterial.HasProperty("_Metallic")) mpb.SetFloat("_Metallic", metallic);
                if (r.sharedMaterial.HasProperty("_Smoothness")) mpb.SetFloat("_Smoothness", smoothness);
            }
            r.SetPropertyBlock(mpb);
        }
    }
}

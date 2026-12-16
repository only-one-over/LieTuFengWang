using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Combat
{
    public enum SoldierRole
    {
        Infantry,
        Spearman,
        Archer,
        Boss
    }

    /// <summary>
    /// 3rd-person Three Kingdoms hero combat controller driving real Animator skeletal clips
    /// (idle / walk / charge / 4-hit combo right-left-up-down / guard_up / hit_right / fall):
    /// - Distinct stats & feel for Han Shuo (heavy cleave), Shen Heng (precision & wide parry),
    ///   and Lu Qingheng (agile skirmisher whose heavy attack fires a 3-arrow piercing volley)
    /// - 0.18s unscaled input buffering for attack & dash through hit-stop
    /// - Perfect Parry window (staggers attacker, refunds stamina, golden shockwave + hit-stop)
    /// - Trauma-based summed-sine camera shake & dynamic FOV kick (decayed in unscaled time)
    /// - Combo counter with 4th-hit finisher, soft lock-on ring, footstep dust & creek water splashes
    /// - Real defeat state at 0 HP with gentle out-of-combat regeneration.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class HeroCombatController : MonoBehaviour
    {
        private struct GeneralStats
        {
            public float MaxHp;
            public float LightDmg;
            public float HeavyDmg;
            public float Range;
            public float AttackSpeed;
            public float MoveSpeed;
            public float DashCost;
            public float ParryWindow;
            public bool HeavyIsVolley;
        }

        [SerializeField] private float moveSpeed = 6.6f;
        [SerializeField] private float dashSpeed = 14.8f;
        [SerializeField] private float turnSpeed = 14f;
        [SerializeField] private float cameraDistance = 5.4f;
        [SerializeField] private float cameraHeight = 2.05f;
        [SerializeField] private float attackRange = 3.2f;

        private const float BaseCameraFov = 50f;
        private const float InputBufferWindow = 0.18f;
        private const float ComboDecayDuration = 3.2f;

        private static string GetComboState(int index) => (index % 4) switch
        {
            0 => "right",
            1 => "left",
            2 => "up",
            _ => "down"
        };

        private static GeneralStats GetGeneralStats(int index) => (index % 3) switch
        {
            0 => new GeneralStats // 韩朔 · 北地游骑 (重刀宽斩)
            {
                MaxHp = 170f, LightDmg = 36f, HeavyDmg = 68f, Range = 3.25f,
                AttackSpeed = 0.94f, MoveSpeed = 6.3f, DashCost = 20f, ParryWindow = 0.26f, HeavyIsVolley = false
            },
            1 => new GeneralStats // 沈衡 · 中原义勇 (攻守兼备·强弹反)
            {
                MaxHp = 150f, LightDmg = 38f, HeavyDmg = 74f, Range = 3.25f,
                AttackSpeed = 1.10f, MoveSpeed = 6.75f, DashCost = 17f, ParryWindow = 0.38f, HeavyIsVolley = false
            },
            _ => new GeneralStats // 陆青蘅 · 荆楚弓营 (疾步连斩·蓄力三矢穿云)
            {
                MaxHp = 135f, LightDmg = 32f, HeavyDmg = 56f, Range = 2.95f,
                AttackSpeed = 1.24f, MoveSpeed = 7.45f, DashCost = 14f, ParryWindow = 0.28f, HeavyIsVolley = true
            }
        };

        private CharacterController _cc;
        private MobileTouchHUD _hud;
        private Camera _cam;
        private BattleVerticalSlice _battle;
        private Transform[] _generalModels;
        private Animator[] _animators;
        private Dictionary<string, float>[] _clipLengths;
        private TrailRenderer[] _trails;
        private SecondarySpringBone[] _springBones;
        private GameObject[] _handBlades;
        private GameObject[] _hipBlades;
        private float _bladeDrawHoldTimer;

        private int _activeGeneral;
        private GeneralStats _stats;
        private float _yaw;
        private float _pitch = 14f;
        private float _hp = 170f;
        private float _maxHp = 170f;
        private float _stamina = 100f;
        private float _maxStamina = 100f;
        private float _timeSinceHurt = 10f;
        private int _kills;
        private int _comboHits;
        private int _maxComboHits;
        private float _comboDecayTimer;

        private float _attackTimer;
        private float _attackDuration;
        private bool _attackHitApplied;
        private bool _currentHeavy;
        private bool _isFinisherSwing;
        private bool _currentIsVolley;
        private string _currentAttackClip = "right";
        private bool _slashArcSpawned;
        private bool _swingSwooshPlayed;
        private bool _swingShockwaveSpawned;
        private int _swingHitStopTier;
        private readonly HashSet<BattleSoldier> _swingHitSet = new();
        private Vector3 _swingForward = Vector3.forward;
        private Vector3 _swingRight = Vector3.right;
        private bool _chargeReadySignaled;
        private int _comboIndex;
        private float _comboResetTimer;
        private float _bufferedAttackTimer;
        private float _bufferedAttackCharge;
        private float _bufferedDashTimer;
        private float _dashTimer;
        private Vector3 _dashDir;
        private float _staggerTimer;
        private bool _wasGuarding;
        private float _guardStartTime = -10f;
        private float _trauma;
        private float _fovKick;
        private Vector3 _camKick;
        private float _camRoll;
        private float _stepTimer = 0.25f;
        private string _currentAnimState = "";

        public float Hp01 => _maxHp > 0f ? _hp / _maxHp : 0f;
        public float Stamina01 => _stamina / _maxStamina;
        public int Kills => _kills;
        public bool IsAlive => _hp > 0f;
        public int ComboCount => _comboHits;
        public int MaxCombo => _maxComboHits;
        public int ActiveGeneralIndex => _activeGeneral;
        public bool LastHitWasPerfectParry { get; private set; }

        public string ActiveGeneralName => _activeGeneral switch
        {
            0 => "韩朔 · 北地游骑",
            1 => "沈衡 · 中原义勇",
            _ => "陆青蘅 · 荆楚弓营"
        };

        public void AddTrauma(float amount)
        {
            _trauma = Mathf.Clamp01(_trauma + amount);
        }

        public void Bind(MobileTouchHUD hud, Camera cam, BattleVerticalSlice battle, Transform[] generalModels)
        {
            _hud = hud;
            _cam = cam;
            _battle = battle;
            _generalModels = generalModels;
            _animators = new Animator[generalModels.Length];
            _clipLengths = new Dictionary<string, float>[generalModels.Length];
            _trails = new TrailRenderer[generalModels.Length];
            _springBones = new SecondarySpringBone[generalModels.Length];
            _handBlades = new GameObject[generalModels.Length];
            _hipBlades = new GameObject[generalModels.Length];

            for (int i = 0; i < generalModels.Length; i++)
            {
                _animators[i] = generalModels[i].GetComponentInChildren<Animator>(true);
                _clipLengths[i] = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
                if (_animators[i] != null)
                {
                    _animators[i].applyRootMotion = false;
                    var rac = _animators[i].runtimeAnimatorController;
                    if (rac != null)
                    {
                        AnimationClip[] clips = rac.animationClips;
                        for (int c = 0; c < clips.Length; c++)
                        {
                            if (clips[c] != null && clips[c].length > 0.01f)
                                _clipLengths[i][clips[c].name] = clips[c].length;
                        }
                    }
                }
                _trails[i] = generalModels[i].GetComponentInChildren<TrailRenderer>(true);
                if (_trails[i] != null)
                {
                    _trails[i].emitting = false;
                }
                _springBones[i] = generalModels[i].GetComponentInChildren<SecondarySpringBone>(true);
                foreach (Transform t in generalModels[i].GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Weapon_LuBlade") _handBlades[i] = t.gameObject;
                    else if (t.name == "Weapon_LuBlade_Hip") _hipBlades[i] = t.gameObject;
                }
            }

            _stats = GetGeneralStats(0);
            _maxHp = _stats.MaxHp;
            _hp = _maxHp;
            SetGeneral(0, silent: true);
            SnapCameraImmediate();

            _hud.OnAttackReleased += HandleAttack;
            _hud.OnDashPressed += HandleDash;
            _hud.OnSwitchGeneral += CycleGeneral;
        }

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _cc.height = 1.9f;
            _cc.radius = 0.42f;
            _cc.center = new Vector3(0f, 0.95f, 0f);
            _stats = GetGeneralStats(0);
            _maxHp = _stats.MaxHp;
            _hp = _maxHp;
        }

        private void OnDestroy()
        {
            if (_hud != null)
            {
                _hud.OnAttackReleased -= HandleAttack;
                _hud.OnDashPressed -= HandleDash;
                _hud.OnSwitchGeneral -= CycleGeneral;
            }
            if (_cam != null)
            {
                _cam.fieldOfView = BaseCameraFov;
            }
        }

        public void CycleGeneral()
        {
            if (!IsAlive || _generalModels == null || _generalModels.Length == 0) return;
            SetGeneral((_activeGeneral + 1) % _generalModels.Length, silent: false);
        }

        public void SetGeneral(int index, bool silent = false)
        {
            if (_generalModels == null || _generalModels.Length == 0) return;
            int clamped = ((index % _generalModels.Length) + _generalModels.Length) % _generalModels.Length;
            float hpRatio = _maxHp > 0f ? Mathf.Clamp01(_hp / _maxHp) : 1f;

            _activeGeneral = clamped;
            _stats = GetGeneralStats(clamped);
            _maxHp = _stats.MaxHp;
            _hp = IsAlive ? Mathf.Max(1f, _maxHp * hpRatio) : 0f;
            moveSpeed = _stats.MoveSpeed;
            attackRange = _stats.Range;

            for (int i = 0; i < _generalModels.Length; i++)
            {
                _generalModels[i].gameObject.SetActive(i == clamped);
                if (_trails[i] != null) _trails[i].emitting = false;
                if (_animators[i] != null) _animators[i].speed = 1f;
                if (i == clamped && _springBones != null && _springBones[i] != null) _springBones[i].ResetPose();
            }
            _bladeDrawHoldTimer = 0f;
            SetDualBladeState(clamped, drawn: false);

            _attackTimer = 0f;
            _currentAnimState = "";
            PlayAnim(IsAlive ? "idle" : "fall", 0.05f, true);
            _hud?.SetAttackSubtitle(_stats.HeavyIsVolley ? "蓄力齐射" : "蓄力重劈");

            if (!silent)
            {
                _battle?.Audio?.PlayHeroSwitch();
                _battle?.EmitSparks(transform.position + Vector3.up * 1.1f, new Color(1f, 0.88f, 0.52f), 14);
                _battle?.Feedback?.SpawnShockwave(transform.position, 0.3f, 2.0f, 0.28f, new Color(0.98f, 0.84f, 0.44f, 0.82f));
            }
        }

        public void HealFull()
        {
            _hp = _maxHp;
            _stamina = _maxStamina;
            _timeSinceHurt = 10f;
            if (_currentAnimState == "fall")
            {
                PlayAnim("idle", 0.08f, true);
            }
        }

        public void ResetForBattle(Vector3 worldPos, bool resetKills)
        {
            _hp = _maxHp;
            _stamina = _maxStamina;
            _timeSinceHurt = 10f;
            if (resetKills)
            {
                _kills = 0;
                _maxComboHits = 0;
            }
            _comboHits = 0;
            _comboDecayTimer = 0f;
            _comboIndex = 0;
            _comboResetTimer = 0f;
            _attackTimer = 0f;
            _bufferedAttackTimer = 0f;
            _bufferedDashTimer = 0f;
            _dashTimer = 0f;
            _staggerTimer = 0f;
            _trauma = 0f;
            _fovKick = 0f;
            _camKick = Vector3.zero;
            _camRoll = 0f;
            _chargeReadySignaled = false;
            _swingHitSet.Clear();
            _wasGuarding = false;
            LastHitWasPerfectParry = false;
            _yaw = 0f;
            _pitch = 14f;
            SetTrailEmitting(false);
            SetActiveAnimSpeed(1f);
            if (_cc != null) _cc.enabled = false;
            transform.SetPositionAndRotation(worldPos, Quaternion.identity);
            if (_cc != null) _cc.enabled = true;
            PlayAnim("idle", 0.05f, true);
            _bladeDrawHoldTimer = 0f;
            SetDualBladeState(_activeGeneral, drawn: false);
            if (_springBones != null && _activeGeneral >= 0 && _activeGeneral < _springBones.Length && _springBones[_activeGeneral] != null)
                _springBones[_activeGeneral].ResetPose();
            _hud?.SetCombo(0);
            SnapCameraImmediate();
        }

        public void TakeDamage(Vector3 attackerPos, float dmg, bool isProjectile = false, BattleSoldier attacker = null)
        {
            LastHitWasPerfectParry = false;
            if (!IsAlive || _dashTimer > 0f) return;

            Vector3 toAttacker = attackerPos - transform.position;
            toAttacker.y = 0f;
            bool facingAttacker = toAttacker.sqrMagnitude < 0.01f || Vector3.Dot(transform.forward, toAttacker.normalized) > 0.05f;

            if (_hud != null && _hud.IsGuarding && facingAttacker)
            {
                bool perfect = (Time.unscaledTime - _guardStartTime) <= _stats.ParryWindow;
                if (perfect)
                {
                    LastHitWasPerfectParry = true;
                    _stamina = Mathf.Min(_maxStamina, _stamina + 18f);
                    AddTrauma(0.52f);
                    _fovKick = -4.6f;
                    _camKick += -transform.forward * 0.24f + Vector3.up * 0.06f;
                    _camRoll = Mathf.Clamp(_camRoll + 1.8f, -2.2f, 2.2f);
                    Vector3 parryPt = transform.position + transform.forward * 0.72f + Vector3.up * 1.28f;
                    _battle?.Feedback?.TriggerHitStop(0.112f, 0.03f);
                    _battle?.Feedback?.TriggerChromaticPulse(0.32f, 0.22f);
                    _battle?.Feedback?.SpawnImpactFlash(parryPt, new Color(1f, 0.96f, 0.68f, 1f), 1.75f, 0.14f);
                    _battle?.Feedback?.SpawnShockwave(transform.position + transform.forward * 0.6f, 0.35f, 3.6f, 0.34f, new Color(1f, 0.88f, 0.38f, 0.96f));
                    _battle?.Feedback?.EmitDirectionalSparks(parryPt, -transform.right * 0.6f + transform.forward * 0.8f + Vector3.up * 0.4f, new Color(1f, 0.95f, 0.58f), 28, 1.25f);
                    _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.15f, "弹反!", new Color(1f, 0.90f, 0.34f), 1.44f);
                    _battle?.Audio?.PlayParry(true);
                    if (!isProjectile && attacker != null && attacker.IsAlive)
                    {
                        Vector3 push = attacker.transform.position - transform.position;
                        push.y = 0f;
                        attacker.ApplyParryStagger(push.sqrMagnitude > 0.001f ? push.normalized : transform.forward, attacker.IsBoss ? 1.4f : 1.95f);
                    }
                    IncrementCombo();
                    return;
                }

                if (_stamina >= 10f)
                {
                    _stamina = Mathf.Max(0f, _stamina - 12f);
                    AddTrauma(0.24f);
                    _battle?.EmitSparks(transform.position + transform.forward * 0.7f + Vector3.up * 1.25f, new Color(0.86f, 0.94f, 1f), 14);
                    _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.0f, "格挡", new Color(0.76f, 0.92f, 1f), 0.94f);
                    _battle?.Audio?.PlayParry(false);
                    return;
                }
            }

            _hp = Mathf.Max(0f, _hp - dmg);
            _timeSinceHurt = 0f;
            AddTrauma(isProjectile ? 0.32f : 0.42f);
            _hud?.TriggerHurtFlash(Mathf.Clamp01(dmg / 26f) * 0.28f);
            _battle?.EmitSparks(transform.position + Vector3.up * 1.2f, new Color(0.95f, 0.30f, 0.20f), 12);
            _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.0f, $"-{Mathf.RoundToInt(dmg)}", new Color(1f, 0.36f, 0.28f), 1.0f);
            _battle?.Audio?.PlayHit(dmg >= 18f, _hp <= 0f);

            if (_hp <= 0f)
            {
                _attackTimer = 0f;
                _dashTimer = 0f;
                _bufferedAttackTimer = 0f;
                _bufferedDashTimer = 0f;
                SetTrailEmitting(false);
                SetActiveAnimSpeed(1f);
                PlayAnim("fall", 0.08f, true);
                _battle?.Feedback?.UpdateLockOnRing(null, false);
                _battle?.NotifyHeroDefeated();
                return;
            }

            // Hyper armor (霸体) during charged melee heavy & 4th-hit finisher so light pokes never interrupt heroic cleaves
            bool hasHyperArmor = _attackTimer > 0f && (_currentHeavy || _isFinisherSwing) && !_currentIsVolley;
            if (!isProjectile && !hasHyperArmor)
            {
                _staggerTimer = 0.20f;
                _attackTimer = 0f;
                SetTrailEmitting(false);
                SetActiveAnimSpeed(1f);
                PlayAnim("hit_right", 0.06f, true);
            }
        }

        public void RegisterExternalHit(BattleSoldier target, float dmg, bool killed, bool isHeavy)
        {
            if (killed) _kills++;
            IncrementCombo();
            if (target != null)
            {
                Vector3 hitPos = target.transform.position + Vector3.up * (target.IsBoss ? 2.25f : 1.85f);
                Color col = killed ? new Color(1f, 0.62f, 0.22f) : (isHeavy ? new Color(1f, 0.88f, 0.36f) : Color.white);
                _battle?.Feedback?.SpawnDamageNumber(hitPos, $"{Mathf.RoundToInt(dmg)}{(isHeavy ? "!" : "")}", col, killed ? 1.28f : 1.08f);
                _battle?.EmitSparks(target.transform.position + Vector3.up * 1.15f, new Color(1f, 0.84f, 0.38f), killed ? 18 : 10);
            }
            _battle?.Audio?.PlayHit(isHeavy, killed);
            if (killed)
            {
                _battle?.Feedback?.TriggerHitStop(0.045f, 0.08f);
                AddTrauma(0.24f);
            }
        }

        private void IncrementCombo()
        {
            _comboHits++;
            if (_comboHits > _maxComboHits) _maxComboHits = _comboHits;
            _comboDecayTimer = ComboDecayDuration;
            _hud?.SetCombo(_comboHits);
        }

        private bool CanCancelAttack()
        {
            if (_attackTimer <= 0f) return true;
            float norm = 1f - (_attackTimer / Mathf.Max(0.01f, _attackDuration));
            return norm <= 0.14f || norm >= 0.45f;
        }

        private float GetClipLength(string stateName, float fallback)
        {
            if (_clipLengths != null && _activeGeneral >= 0 && _activeGeneral < _clipLengths.Length &&
                _clipLengths[_activeGeneral] != null &&
                _clipLengths[_activeGeneral].TryGetValue(stateName, out float len))
            {
                return len;
            }
            return fallback;
        }

        private bool HasClip(string stateName)
        {
            return _clipLengths != null && _activeGeneral >= 0 && _activeGeneral < _clipLengths.Length &&
                   _clipLengths[_activeGeneral] != null && _clipLengths[_activeGeneral].ContainsKey(stateName);
        }

        private void HandleDash()
        {
            if (!IsAlive) return;
            if (_dashTimer > 0f || _staggerTimer > 0f || !CanCancelAttack())
            {
                _bufferedDashTimer = InputBufferWindow;
                return;
            }
            TryStartDash();
        }

        private void TryStartDash()
        {
            if (!IsAlive || _dashTimer > 0f || _stamina < _stats.DashCost) return;
            bool hasRoll = HasClip("dash");
            _stamina -= _stats.DashCost;
            _dashTimer = hasRoll ? 0.28f : 0.22f;
            _attackTimer = 0f;
            _bufferedDashTimer = 0f;
            _fovKick = 3.6f;
            SetTrailEmitting(false);

            Vector2 move = _hud != null ? _hud.MoveVector : Vector2.zero;
            if (move.sqrMagnitude > 0.05f)
            {
                Vector3 fwd = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
                _dashDir = (fwd * move.y + right * move.x).normalized;
                transform.rotation = Quaternion.LookRotation(_dashDir, Vector3.up);
            }
            else
            {
                _dashDir = transform.forward;
            }

            if (hasRoll)
            {
                float clipLen = GetClipLength("dash", 0.70f);
                SetActiveAnimSpeed(Mathf.Clamp(clipLen / (_dashTimer * 1.08f), 1.4f, 3.2f));
                PlayAnim("dash", 0.04f, true);
            }
            else
            {
                SetActiveAnimSpeed(1f);
                PlayAnim("charge", 0.05f, true);
            }
            _battle?.Audio?.PlayDash();
            EmitGroundStepFx(7, 1.25f);
        }

        private void HandleAttack(float charge01)
        {
            if (!IsAlive) return;
            bool inRecoveryCancel = _attackTimer <= 0f || (1f - (_attackTimer / Mathf.Max(0.01f, _attackDuration))) >= 0.62f;
            if (!inRecoveryCancel || _staggerTimer > 0f || _dashTimer > 0f)
            {
                _bufferedAttackTimer = InputBufferWindow;
                _bufferedAttackCharge = charge01;
                return;
            }
            StartAttack(charge01);
        }

        private void StartAttack(float charge01)
        {
            if (!IsAlive) return;
            _bufferedAttackTimer = 0f;
            _currentHeavy = charge01 > 0.45f;
            _currentIsVolley = _currentHeavy && _stats.HeavyIsVolley;
            _isFinisherSwing = !_currentHeavy && _comboIndex == 3;
            float baseDur = _currentIsVolley ? 0.56f : (_currentHeavy ? 0.70f : (_isFinisherSwing ? 0.56f : 0.48f));
            _attackDuration = baseDur / Mathf.Max(0.75f, _stats.AttackSpeed);
            _attackTimer = _attackDuration;
            _attackHitApplied = false;
            _slashArcSpawned = false;
            _swingSwooshPlayed = false;
            _swingShockwaveSpawned = false;
            _swingHitStopTier = 0;
            _swingHitSet.Clear();
            _comboResetTimer = 1.40f;

            // Soft target magnet: gently face nearest enemy in range
            float magnetRange = _currentIsVolley ? 18f : 6.2f;
            BattleSoldier target = _battle != null ? _battle.FindNearestSoldier(transform.position, false, magnetRange) : null;
            if (target != null)
            {
                Vector3 toTarget = target.transform.position - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.05f)
                {
                    transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                }
            }
            _swingForward = transform.forward;
            _swingRight = transform.right;

            string clip;
            if (_currentIsVolley) clip = "bow_draw";
            else if (_currentHeavy && HasClip("heavy")) clip = "heavy";
            else if (_currentHeavy) clip = "up";
            else clip = GetComboState(_comboIndex);
            _currentAttackClip = clip;
            _comboIndex = (_comboIndex + 1) % 4;

            // Play the full mocap clip inside _attackDuration (modulated each frame by our speed-ramp curve!)
            float clipLen = GetClipLength(clip, 0.80f);
            SetActiveAnimSpeed(Mathf.Clamp((clipLen / _attackDuration) * EvaluateSpeedRamp(0f), 0.45f, 3.6f));
            PlayAnim(clip, 0.045f, true);
            if (_currentIsVolley)
            {
                _bladeDrawHoldTimer = 0f;
                SetDualBladeState(_activeGeneral, drawn: false);
            }
            else
            {
                _bladeDrawHoldTimer = _attackDuration + 0.38f;
                SetDualBladeState(_activeGeneral, drawn: true);
            }
        }

        private float EvaluateSpeedRamp(float norm)
        {
            // Per-general anticipation -> snappy hit-frame whip -> weighted recovery settle
            // (area integrates close to ~1.0 so total animation finishes right on _attackDuration)
            if (_activeGeneral == 0) // Han Shuo: heavy deliberate wind-up, violent snap cleave
            {
                if (norm < 0.28f) return Mathf.Lerp(0.62f, 0.72f, norm / 0.28f);
                if (norm < 0.48f) return Mathf.Lerp(1.88f, 1.55f, (norm - 0.28f) / 0.20f);
                return Mathf.Lerp(0.92f, 0.78f, (norm - 0.48f) / 0.52f);
            }
            if (_activeGeneral == 1) // Shen Heng: crisp balanced martial rhythm
            {
                if (norm < 0.25f) return Mathf.Lerp(0.76f, 0.86f, norm / 0.25f);
                if (norm < 0.45f) return Mathf.Lerp(1.72f, 1.44f, (norm - 0.25f) / 0.20f);
                return Mathf.Lerp(0.96f, 0.84f, (norm - 0.45f) / 0.55f);
            }
            // Lu Qingheng: razor-fast agile wind-up & nimble recovery
            if (norm < 0.22f) return Mathf.Lerp(0.90f, 1.02f, norm / 0.22f);
            if (norm < 0.42f) return Mathf.Lerp(1.76f, 1.48f, (norm - 0.22f) / 0.20f);
            return Mathf.Lerp(1.02f, 0.90f, (norm - 0.42f) / 0.58f);
        }

        private void Update()
        {
            if (_hud == null) return;
            float dt = Time.deltaTime;
            float udt = Time.unscaledDeltaTime;

            // Camera orbit input works smoothly even during hit-stop
            Vector2 look = _hud.LookDelta;
            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, 4f, 44f);

            if (!IsAlive)
            {
                _hud.SetHeroInfo(ActiveGeneralName, 0f, Stamina01, _kills);
                return;
            }

            // Track guard start timestamp & instant recovery/startup guard cancel for snappy Perfect Parries
            bool guardingNow = _hud.IsGuarding;
            if (guardingNow && !_wasGuarding)
            {
                _guardStartTime = Time.unscaledTime;
                if (_attackTimer > 0f && CanCancelAttack())
                {
                    _attackTimer = 0f;
                    SetTrailEmitting(false);
                    SetActiveAnimSpeed(1f);
                    PlayAnim("guard_up", 0.04f, true);
                }
            }
            _wasGuarding = guardingNow;

            // Charge-ready weapon glint & chime when hold-attack passes the heavy threshold (0.45)
            if (_hud.IsChargingAttack)
            {
                if (!_chargeReadySignaled && _hud.AttackCharge01 >= 0.46f)
                {
                    _chargeReadySignaled = true;
                    Vector3 glintPos = transform.position + Vector3.up * 1.48f + transform.right * 0.42f + transform.forward * 0.25f;
                    _battle?.Feedback?.SpawnTelegraphGlint(glintPos, _stats.HeavyIsVolley ? new Color(0.55f, 1f, 0.90f, 1f) : new Color(1f, 0.88f, 0.36f, 1f), 0.28f, 1.05f);
                    _battle?.Audio?.PlayChargeReady();
                }
            }
            else
            {
                _chargeReadySignaled = false;
            }

            // Unscaled input buffer timers so presses queued during hit-stop trigger cleanly
            if (_bufferedDashTimer > 0f)
            {
                _bufferedDashTimer -= udt;
                if (_dashTimer <= 0f && _staggerTimer <= 0f && CanCancelAttack()) TryStartDash();
            }
            if (_bufferedAttackTimer > 0f)
            {
                _bufferedAttackTimer -= udt;
                bool canChain = _attackTimer <= 0f || (1f - (_attackTimer / Mathf.Max(0.01f, _attackDuration))) >= 0.62f;
                if (canChain && _staggerTimer <= 0f && _dashTimer <= 0f) StartAttack(_bufferedAttackCharge);
            }

            // Stamina recovery & gentle out-of-combat HP regeneration
            _stamina = Mathf.Min(_maxStamina, _stamina + (guardingNow ? 6f : 20f) * dt);
            _timeSinceHurt += dt;
            if (_timeSinceHurt >= 4.0f && _hp < _maxHp)
            {
                _hp = Mathf.Min(_maxHp, _hp + 5.0f * dt);
            }

            if (_comboResetTimer > 0f)
            {
                _comboResetTimer -= dt;
                if (_comboResetTimer <= 0f) _comboIndex = 0;
            }
            if (_comboDecayTimer > 0f)
            {
                _comboDecayTimer -= dt;
                if (_comboDecayTimer <= 0f && _comboHits > 0)
                {
                    _comboHits = 0;
                    _hud.SetCombo(0);
                }
            }

            // Continuous soft lock-on ground ring
            if (_battle != null && _battle.Feedback != null)
            {
                BattleSoldier lockTarget = _battle.FindNearestSoldier(transform.position, false, 7.2f);
                _battle.Feedback.UpdateLockOnRing(lockTarget != null ? lockTarget.transform : null, lockTarget != null && lockTarget.IsBoss);
            }

            if (_staggerTimer > 0f) _staggerTimer -= dt;
            if (_bladeDrawHoldTimer > 0f)
            {
                _bladeDrawHoldTimer -= dt;
                if (_bladeDrawHoldTimer <= 0f) SetDualBladeState(_activeGeneral, drawn: false);
            }

            Vector3 planarVel = Vector3.zero;
            if (_dashTimer > 0f)
            {
                _dashTimer -= dt;
                planarVel = _dashDir * dashSpeed;
            }
            else if (_attackTimer > 0f)
            {
                _attackTimer -= dt;
                float elapsed = _attackDuration - _attackTimer;
                float norm = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, _attackDuration));

                // Drive mocap playback via dynamic hit-frame speed ramp (full clip finishes inside _attackDuration)
                float clipLen = GetClipLength(_currentAttackClip, 0.80f);
                float ramp = _currentIsVolley ? 1.0f : EvaluateSpeedRamp(norm);
                SetActiveAnimSpeed(Mathf.Clamp((clipLen / _attackDuration) * ramp, 0.42f, 3.8f));

                bool activeTrail = norm >= 0.22f && norm <= 0.60f && !_currentIsVolley;
                SetTrailEmitting(activeTrail);

                // Explosive curved burst lunge (replaces uniform floaty skating!)
                if (!_currentIsVolley && norm >= 0.18f && norm <= 0.46f)
                {
                    float lt = (norm - 0.18f) / 0.28f;
                    float bell = Mathf.Sin(lt * Mathf.PI);
                    float peakLunge = _currentHeavy ? 7.8f : (_isFinisherSwing ? 6.4f : 5.2f);
                    planarVel = _swingForward * (peakLunge * bell * bell);
                }

                if (_currentIsVolley)
                {
                    if (!_attackHitApplied && norm >= 0.44f)
                    {
                        _attackHitApplied = true;
                        FireLuVolley();
                    }
                }
                else
                {
                    if (!_swingSwooshPlayed && norm >= 0.20f)
                    {
                        _swingSwooshPlayed = true;
                        _battle?.Audio?.PlaySwing(_currentHeavy || _isFinisherSwing);
                    }
                    if (!_slashArcSpawned && norm >= 0.24f)
                    {
                        _slashArcSpawned = true;
                        SpawnHeroSlashArc();
                    }
                    if (norm >= 0.26f && norm <= 0.58f)
                    {
                        float sweepT = Mathf.Clamp01((norm - 0.26f) / 0.32f);
                        StepMeleeSweep(sweepT);
                    }
                }

                if (_attackTimer <= 0f)
                {
                    SetTrailEmitting(false);
                    SetActiveAnimSpeed(1f);
                }
            }
            else if (_staggerTimer <= 0f)
            {
                SetTrailEmitting(false);
                SetActiveAnimSpeed(1f);
                Vector2 move = _hud.MoveVector;
                float mag = move.magnitude;
                float speedFactor = guardingNow ? 0.42f : 1f;

                Vector3 fwd = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
                Vector3 dir = fwd * move.y + right * move.x;

                if (dir.sqrMagnitude > 0.004f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * dt);
                    planarVel = dir.normalized * (moveSpeed * Mathf.Clamp01(mag) * speedFactor);
                }

                if (guardingNow)
                {
                    PlayAnim("guard_up", 0.08f, false);
                }
                else if (mag > 0.72f)
                {
                    PlayAnim("charge", 0.12f, false);
                }
                else if (mag > 0.08f)
                {
                    PlayAnim("walk", 0.12f, false);
                }
                else
                {
                    PlayAnim("idle", 0.14f, false);
                }

                if (mag > 0.15f && !guardingNow)
                {
                    _stepTimer -= dt * (mag > 0.72f ? 1.55f : 1.0f);
                    if (_stepTimer <= 0f)
                    {
                        _stepTimer = 0.44f;
                        bool inWater = EmitGroundStepFx(mag > 0.72f ? 4 : 2, 0.72f);
                        _battle?.Audio?.PlayFootstep(inWater);
                    }
                }
            }

            // Move & plant solidly onto analytical terrain height
            Vector3 nextPos = transform.position + planarVel * dt;
            nextPos.x = Mathf.Clamp(nextPos.x, -72f, 72f);
            nextPos.z = Mathf.Clamp(nextPos.z, -72f, 72f);
            float groundY = BattleTerrainHeight.SampleHeight(nextPos.x, nextPos.z);
            Vector3 delta = new Vector3(nextPos.x - transform.position.x, groundY - transform.position.y, nextPos.z - transform.position.z);
            _cc.Move(delta);

            _hud.SetHeroInfo(ActiveGeneralName, Hp01, Stamina01, _kills);
        }

        private void SetDualBladeState(int index, bool drawn)
        {
            if (_handBlades == null || _hipBlades == null || index < 0 || index >= _handBlades.Length) return;
            if (_handBlades[index] != null && _hipBlades[index] != null)
            {
                _handBlades[index].SetActive(drawn);
                _hipBlades[index].SetActive(!drawn);
            }
        }

        private bool EmitGroundStepFx(int count, float sizeScale)
        {
            Vector3 p = transform.position;
            bool inWater = BattleTerrainHeight.SampleGroundHeight(p.x, p.z) < BattleTerrainHeight.WaterLevel + 0.05f && p.y < 0.08f;
            if (inWater) _battle?.Feedback?.EmitWaterSplash(p, count + 2);
            else _battle?.Feedback?.EmitDust(p, count, sizeScale);
            return inWater;
        }

        private void FireLuVolley()
        {
            if (_battle == null) return;
            Vector3 origin = transform.position + Vector3.up * 1.38f + transform.forward * 0.65f;
            float[] angles = { -8f, 0f, 8f };
            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, angles[i], 0f) * transform.forward;
                Vector3 targetPos = origin + dir * 18.5f;
                targetPos.y = BattleTerrainHeight.SampleHeight(targetPos.x, targetPos.z) + 1.05f;
                _battle.FireArrow(origin, targetPos, 0.54f, _stats.HeavyDmg, fromAlly: true, new Color(0.58f, 1f, 0.88f), pierceCount: 2);
            }
            _battle.Audio?.PlayArrowTwang();
            _battle.Feedback?.SpawnImpactFlash(origin, new Color(0.68f, 1f, 0.90f, 1f), 1.35f, 0.14f);
            _battle.Feedback?.SpawnShockwave(transform.position + transform.forward * 0.5f, 0.25f, 2.4f, 0.26f, new Color(0.55f, 1f, 0.86f, 0.88f));
            _camKick += -transform.forward * 0.18f;
            _fovKick = -2.2f;
            AddTrauma(0.28f);
        }

        private void SpawnHeroSlashArc()
        {
            var fb = _battle?.Feedback;
            if (fb == null) return;
            Color core, edge;
            float baseRadius;
            if (_activeGeneral == 0) // Han Shuo: fiery molten bronze-crimson heavy cleave
            {
                core = new Color(1.0f, 0.94f, 0.72f, 1f);
                edge = _currentHeavy ? new Color(1.0f, 0.26f, 0.06f, 1f) : new Color(1.0f, 0.44f, 0.10f, 1f);
                baseRadius = attackRange * (_currentHeavy ? 1.12f : 0.96f);
            }
            else if (_activeGeneral == 1) // Shen Heng: noble imperial ivory-gold sword light
            {
                core = new Color(1.0f, 0.98f, 0.88f, 1f);
                edge = _currentHeavy ? new Color(1.0f, 0.62f, 0.14f, 1f) : new Color(0.95f, 0.78f, 0.28f, 1f);
                baseRadius = attackRange * (_currentHeavy ? 1.08f : 0.92f);
            }
            else // Lu Qingheng: crisp jade-teal wind slash
            {
                core = new Color(0.88f, 1.0f, 0.96f, 1f);
                edge = new Color(0.14f, 0.86f, 0.78f, 1f);
                baseRadius = attackRange * 0.90f;
            }

            Vector3 origin = transform.position + Vector3.up * 1.18f + _swingForward * 0.22f;
            float dur = _currentHeavy ? 0.28f : (_isFinisherSwing ? 0.24f : 0.20f);
            float hdr = _currentHeavy ? 2.65f : (_isFinisherSwing ? 2.35f : 2.05f);

            if (_currentAttackClip == "heavy")
            {
                // Dramatic twin cross-cleave arc (vertical slam + wide ground-skimming shock crescent)
                fb.SpawnSlashArc(origin + Vector3.up * 0.25f, _swingForward, 0f, 14f, 76f, baseRadius * 1.04f, dur, core, edge, true, hdr, 0.62f);
                fb.SpawnSlashArc(origin - Vector3.up * 0.18f, _swingForward, 0f, 4f, -10f, baseRadius * 0.98f, dur * 1.08f, core, edge, true, hdr * 0.85f, 0.66f);
            }
            else if (_currentAttackClip == "left")
            {
                fb.SpawnSlashArc(origin, _swingForward, 0f, 6f, 22f, baseRadius, dur, core, edge, false, hdr, 0.56f);
            }
            else if (_currentAttackClip == "up")
            {
                fb.SpawnSlashArc(origin + Vector3.up * 0.10f, _swingForward, 0f, 10f, -52f, baseRadius, dur, core, edge, true, hdr, 0.54f);
            }
            else if (_currentAttackClip == "down")
            {
                fb.SpawnSlashArc(origin + Vector3.up * 0.22f, _swingForward, 0f, 12f, 78f, baseRadius * 1.05f, dur, core, edge, true, hdr, 0.60f);
            }
            else
            {
                fb.SpawnSlashArc(origin, _swingForward, 0f, 5f, -14f, baseRadius, dur, core, edge, true, hdr, 0.58f);
            }
        }

        private void StepMeleeSweep(float sweepT)
        {
            if (_battle == null) return;
            bool isBig = _currentHeavy || _isFinisherSwing;
            float dmg = _currentHeavy ? _stats.HeavyDmg : (_isFinisherSwing ? _stats.LightDmg * 1.38f : _stats.LightDmg);
            float range = _currentHeavy ? attackRange * 1.30f : attackRange;
            float halfArcDeg = _activeGeneral == 0 ? 104f : 96f;
            float halfArcRad = halfArcDeg * Mathf.Deg2Rad;

            string hitAnim = _currentAttackClip switch
            {
                "left" => "hit_right",
                "up" => "hit_up",
                "down" => "hit_down",
                "heavy" => "hit_down",
                _ => "hit_left"
            };
            Vector3 tangentDir = _currentAttackClip switch
            {
                "left" => (_swingRight * 0.85f + _swingForward * 0.52f).normalized,
                "up" => (-_swingRight * 0.45f + _swingForward * 0.68f + Vector3.up * 0.56f).normalized,
                "down" or "heavy" => (_swingForward * 0.78f - Vector3.up * 0.35f).normalized,
                _ => (-_swingRight * 0.85f + _swingForward * 0.52f).normalized
            };
            float rollSign = _currentAttackClip == "left" ? 1f : -1f;

            // Ground shockwave & dust slam at mid-swing for heavy/finisher
            if (isBig && !_swingShockwaveSpawned && sweepT >= 0.42f)
            {
                _swingShockwaveSpawned = true;
                Vector3 slamPt = transform.position + _swingForward * 1.25f;
                Color swCol = _activeGeneral == 2 ? new Color(0.28f, 0.94f, 0.84f, 0.86f) : new Color(1f, 0.68f, 0.22f, 0.88f);
                _battle.Feedback?.SpawnShockwave(slamPt, 0.35f, range * 0.96f, 0.30f, swCol);
                _battle.Feedback?.EmitDust(slamPt, _currentHeavy ? 14 : 9, _currentHeavy ? 1.40f : 1.15f);
            }

            // Virtual blade sweeps sequentially across the arc for crisp "slice-through-the-line" hit order
            float easedSweep = Mathf.SmoothStep(0f, 1f, sweepT);
            int newHits = 0;
            bool newKill = false;

            List<BattleSoldier> soldiers = _battle.AllSoldiers;
            for (int i = 0; i < soldiers.Count; i++)
            {
                BattleSoldier s = soldiers[i];
                if (s == null || s.IsAlly || !s.IsAlive || _swingHitSet.Contains(s)) continue;

                Vector3 toEnemy = s.transform.position - transform.position;
                toEnemy.y = 0f;
                float dist = toEnemy.magnitude;
                if (dist > range + (s.IsBoss ? 0.55f : 0f)) continue;

                Vector3 dirN = dist > 0.05f ? (toEnemy / dist) : _swingForward;
                float fwdDot = Vector3.Dot(_swingForward, dirN);
                float rightDot = Vector3.Dot(_swingRight, dirN);
                float ang = Mathf.Atan2(rightDot, fwdDot); // + = right, - = left
                if (Mathf.Abs(ang) > halfArcRad && dist > 0.85f) continue;

                bool crossed;
                if (dist <= 0.85f || sweepT >= 0.96f)
                {
                    crossed = true;
                }
                else if (_currentAttackClip == "right")
                {
                    float bladeAng = Mathf.Lerp(halfArcRad, -halfArcRad, easedSweep);
                    crossed = ang >= bladeAng;
                }
                else if (_currentAttackClip == "left")
                {
                    float bladeAng = Mathf.Lerp(-halfArcRad, halfArcRad, easedSweep);
                    crossed = ang <= bladeAng;
                }
                else
                {
                    crossed = Mathf.Abs(ang) <= halfArcRad * Mathf.Max(0.42f, easedSweep * 1.18f);
                }
                if (!crossed) continue;

                _swingHitSet.Add(s);
                float variance = Random.Range(0.94f, 1.06f);
                float finalDmg = dmg * variance;
                float knockMult = _currentHeavy ? 1.95f : (_isFinisherSwing ? 1.55f : 0.95f);
                float jitterAmt = _currentHeavy ? 0.12f : (_isFinisherSwing ? 0.095f : 0.062f);
                Vector3 knockDir = (dirN * 0.72f + new Vector3(tangentDir.x, 0f, tangentDir.z) * 0.28f).normalized;
                bool killed = s.TakeHit(knockDir, finalDmg, fromHero: true, knockMult: knockMult, hitAnim: hitAnim, jitterAmt: jitterAmt);
                if (killed)
                {
                    _kills++;
                    newKill = true;
                    _battle.Feedback?.EmitDust(s.transform.position, 8, 1.15f);
                }
                newHits++;
                IncrementCombo();

                Vector3 hitPt = Vector3.Lerp(transform.position + Vector3.up * 1.18f, s.transform.position + Vector3.up * (s.IsBoss ? 1.45f : 1.18f), 0.78f);
                Color sparkCol = _activeGeneral == 2
                    ? new Color(0.48f, 1f, 0.90f)
                    : (isBig ? new Color(1f, 0.64f, 0.18f) : new Color(1f, 0.86f, 0.42f));
                _battle.Feedback?.EmitDirectionalSparks(hitPt, tangentDir, sparkCol, killed ? 24 : (isBig ? 20 : 13), isBig ? 1.25f : 1.0f);
                _battle.Feedback?.SpawnImpactFlash(hitPt, killed ? new Color(1f, 0.82f, 0.40f, 1f) : new Color(1f, 0.96f, 0.80f, 1f), killed ? 1.55f : (isBig ? 1.32f : 0.96f), 0.11f);

                Vector3 numPos = s.transform.position + Vector3.up * (s.IsBoss ? 2.35f : 1.95f);
                Color numCol = killed ? new Color(1f, 0.48f, 0.20f) : (isBig ? new Color(1f, 0.88f, 0.28f) : new Color(1f, 0.96f, 0.86f));
                _battle.Feedback?.SpawnDamageNumber(numPos, $"{Mathf.RoundToInt(finalDmg)}{(isBig ? "!" : "")}", numCol, killed ? 1.36f : (isBig ? 1.26f : 1.0f));
            }

            if (newHits > 0)
            {
                _battle.Audio?.PlayHit(isBig, newKill);
                AddTrauma(newKill ? 0.50f : (isBig ? 0.40f : 0.24f));
                Vector3 flatTan = new Vector3(tangentDir.x, 0f, tangentDir.z);
                _camKick = Vector3.ClampMagnitude(_camKick + flatTan * (isBig ? 0.18f : 0.09f) + _swingForward * (isBig ? 0.10f : 0.04f), 0.34f);
                _camRoll = Mathf.Clamp(_camRoll + rollSign * (isBig ? 1.45f : 0.65f), -2.2f, 2.2f);
                if (isBig || newKill) _fovKick = Mathf.Min(_fovKick, newKill ? -3.4f : -2.6f);

                int tier = newKill ? 3 : (isBig ? 2 : 1);
                if (tier > _swingHitStopTier)
                {
                    _swingHitStopTier = tier;
                    if (tier == 3)
                    {
                        _battle.Feedback?.TriggerHitStop(0.105f, 0.03f);
                        _battle.Feedback?.TriggerChromaticPulse(0.28f, 0.20f);
                    }
                    else if (tier == 2)
                    {
                        _battle.Feedback?.TriggerHitStop(0.082f, 0.035f);
                        _battle.Feedback?.TriggerChromaticPulse(0.18f, 0.16f);
                    }
                    else
                    {
                        _battle.Feedback?.TriggerHitStop(0.038f, 0.05f);
                    }
                }
            }
        }

        private void SetActiveAnimSpeed(float spd)
        {
            if (_animators == null || _activeGeneral >= _animators.Length) return;
            if (_animators[_activeGeneral] != null) _animators[_activeGeneral].speed = spd;
        }

        private void PlayAnim(string stateName, float fadeTime, bool forceRestart)
        {
            if (_animators == null || _activeGeneral >= _animators.Length) return;
            Animator anim = _animators[_activeGeneral];
            if (anim == null || anim.runtimeAnimatorController == null) return;
            if (!forceRestart && _currentAnimState == stateName) return;

            _currentAnimState = stateName;
            anim.CrossFadeInFixedTime(stateName, fadeTime, 0, 0f);
        }

        private void SetTrailEmitting(bool emitting)
        {
            if (_trails == null || _activeGeneral >= _trails.Length) return;
            if (_trails[_activeGeneral] != null)
            {
                _trails[_activeGeneral].emitting = emitting;
            }
        }

        private void SnapCameraImmediate()
        {
            if (_cam == null) return;
            Quaternion camRot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 pivot = transform.position + Vector3.up * cameraHeight;
            Vector3 targetPos = pivot - camRot * Vector3.forward * cameraDistance + camRot * Vector3.right * 0.55f;
            float minCamY = BattleTerrainHeight.SampleHeight(targetPos.x, targetPos.z) + 0.85f;
            if (targetPos.y < minCamY) targetPos.y = minCamY;
            _cam.transform.position = targetPos;
            _cam.transform.LookAt(pivot + camRot * Vector3.forward * 4.5f);
            _cam.fieldOfView = BaseCameraFov;
        }

        private void LateUpdate()
        {
            if (_cam == null) return;
            float udt = Time.unscaledDeltaTime;

            Quaternion camRot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 pivot = transform.position + Vector3.up * cameraHeight;
            Vector3 desiredPos = pivot - camRot * Vector3.forward * cameraDistance + camRot * Vector3.right * 0.55f;

            Vector3 toCam = desiredPos - pivot;
            float dist = toCam.magnitude;
            Vector3 targetPos = desiredPos;
            if (dist > 0.3f && Physics.SphereCast(pivot, 0.28f, toCam / dist, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform != transform && !hit.transform.IsChildOf(transform))
                {
                    targetPos = pivot + (toCam / dist) * Mathf.Max(1.35f, hit.distance - 0.18f);
                }
            }

            float minCamY = BattleTerrainHeight.SampleHeight(targetPos.x, targetPos.z) + 0.85f;
            if (targetPos.y < minCamY) targetPos.y = minCamY;

            // Trauma-based summed-sine camera shake (decayed in unscaled time)
            Vector3 shakeOffset = Vector3.zero;
            if (_trauma > 0.001f)
            {
                _trauma = Mathf.Max(0f, _trauma - udt * 1.95f);
                float sq = _trauma * _trauma;
                float t = Time.unscaledTime;
                float sx = Mathf.Sin(t * 17.3f) * 0.55f + Mathf.Sin(t * 29.7f) * 0.30f + Mathf.Sin(t * 43.1f) * 0.15f;
                float sy = Mathf.Sin(t * 21.1f + 1.3f) * 0.55f + Mathf.Sin(t * 34.9f + 0.7f) * 0.30f + Mathf.Sin(t * 47.3f) * 0.15f;
                shakeOffset = (camRot * new Vector3(sx, sy, 0f)) * (sq * 0.30f);
            }

            // Decay directional slash camera kick & subtle Dutch roll in unscaled time
            if (_camKick.sqrMagnitude > 0.00001f)
                _camKick = Vector3.Lerp(_camKick, Vector3.zero, 1f - Mathf.Exp(-18f * udt));
            else
                _camKick = Vector3.zero;
            if (Mathf.Abs(_camRoll) > 0.01f)
                _camRoll = Mathf.Lerp(_camRoll, 0f, 1f - Mathf.Exp(-14f * udt));
            else
                _camRoll = 0f;

            float followT = 1f - Mathf.Exp(-14f * udt);
            _cam.transform.position = Vector3.Lerp(_cam.transform.position, targetPos, followT) + shakeOffset + _camKick;
            _cam.transform.LookAt(pivot + camRot * Vector3.forward * 4.5f + shakeOffset * 0.45f + _camKick * 0.65f);
            if (Mathf.Abs(_camRoll) > 0.01f)
                _cam.transform.rotation *= Quaternion.Euler(0f, 0f, _camRoll);

            if (Mathf.Abs(_fovKick) > 0.01f)
            {
                _fovKick = Mathf.Lerp(_fovKick, 0f, 1f - Mathf.Exp(-10f * udt));
                _cam.fieldOfView = BaseCameraFov + _fovKick;
            }
            else if (Mathf.Abs(_cam.fieldOfView - BaseCameraFov) > 0.05f)
            {
                _cam.fieldOfView = BaseCameraFov;
            }
        }
    }

    /// <summary>
    /// Animated Three Kingdoms soldier AI supporting Infantry (sword-shield), Spearman (long pike),
    /// Archer (recurve bow + quiver), and Boss roles:
    /// - Single-atlas URP_SoldierLit shader with 2x2 weathered face index, tint jitter, mud grime, smooth hit-flash
    /// - Modular headgear & weapon toggles (Doumou / Plumed / Headband, Sword+Shield / Spear / Bow+Quiver / BackFlag)
    /// - Seamless SkinnedMeshRenderer <-> GPU-instanced BAT handoff via SoldierCrowdManager
    /// - O(N) spatial-hash neighbor separation, arched-bridge funneling & static fortification pushout.
    /// </summary>
    public sealed class BattleSoldier : MonoBehaviour
    {
        private static readonly int IdSoldierData = Shader.PropertyToID("_SoldierData");

        public bool IsAlly;
        public bool IsAlive = true;
        public float Hp = 105f;

        public float MaxHp { get; private set; } = 105f;
        public SoldierRole Role { get; private set; } = SoldierRole.Infantry;
        public bool IsElite { get; private set; }
        public bool IsBoss => Role == SoldierRole.Boss;
        public string DisplayName { get; private set; } = "";
        public float Hp01 => MaxHp > 0f ? Mathf.Clamp01(Hp / MaxHp) : 0f;

        public bool IsUsingBat { get; private set; }
        public SoldierBatArchetype BatArchetype { get; private set; } = SoldierBatArchetype.SwordShield;
        public string CurrentAnimState => _currentState;
        public float AnimStateTime { get; private set; }
        public float AnimSpeed { get; private set; } = 1f;
        public int FaceIndex { get; private set; }
        public float TintVariation { get; private set; } = 1f;
        public float HitFlash01 => _flashing ? Mathf.Clamp01(_flashTimer / 0.11f) : 0f;
        public Color TeamColor { get; private set; } = new(0.13f, 0.42f, 0.39f, 1f);
        public Color ArmorColor { get; private set; } = new(0.80f, 0.72f, 0.58f, 1f);

        private BattleVerticalSlice _battle;
        private HeroCombatController _hero;
        private GameObject _visualRoot;
        private Animator _anim;
        private Renderer[] _renderers;
        private bool[] _isBodyRenderer;
        private Color[][] _origColors;
        private bool _usesSoldierShader;
        private bool _castingShadow = true;
        private MaterialPropertyBlock _mpb;
        private TrailRenderer _bossTrail;

        private ArmyOrder _order = ArmyOrder.Hold;
        private Vector3 _homePos;
        private Vector3 _knockVel;
        private float _attackCooldown;
        private float _actionLockTimer;
        private float _deathTimer;
        private float _flashTimer;
        private bool _flashing;
        private float _jitterTimer;
        private float _jitterAmp;
        private Vector3 _jitterDir;
        private Vector3 _visualBaseLocalPos;
        private float _dirtAmt = 0.5f;
        private string _currentState = "idle";
        private int _seed;
        private int _wave = 1;
        private int _bossAttackCount;

        // Pending telegraphed attack / volley
        private bool _pendingAttack;
        private bool _pendingIsSlam;
        private bool _pendingArrow;
        private float _pendingWindup;
        private bool _pendingTargetHero;
        private BattleSoldier _pendingTargetSoldier;
        private Vector3 _pendingArrowPos;

        public void Init(
            bool isAlly,
            BattleVerticalSlice battle,
            HeroCombatController hero,
            Vector3 homePos,
            int index,
            SoldierRole role = SoldierRole.Infantry,
            string displayName = "",
            float hpOverride = 0f,
            int wave = 1,
            bool isElite = false)
        {
            IsAlly = isAlly;
            IsAlive = true;
            Role = role;
            IsElite = isElite && role != SoldierRole.Archer && role != SoldierRole.Boss;
            DisplayName = displayName ?? "";
            _wave = Mathf.Max(1, wave);
            float baseHp = role switch
            {
                SoldierRole.Archer => 68f + (_wave - 1) * 10f,
                SoldierRole.Spearman => (isAlly ? 112f : 104f) + (_wave - 1) * 12f,
                _ => (isAlly ? 120f : 108f) + (_wave - 1) * 12f
            };
            if (IsElite) baseHp += 26f;
            MaxHp = hpOverride > 0f ? hpOverride : baseHp;
            Hp = MaxHp;
            _battle = battle;
            _hero = hero;
            _homePos = homePos;
            _seed = index;
            _mpb = new MaterialPropertyBlock();

            // Individual visual & cadence variation
            FaceIndex = ((index * 7) + (isAlly ? 0 : 1) + (int)role) & 3;
            TintVariation = Random.Range(0.88f, 1.12f);
            _dirtAmt = Random.Range(0.35f, 0.78f);
            AnimSpeed = IsBoss ? 1.0f : Random.Range(0.93f, 1.07f);

            if (isAlly)
            {
                TeamColor = new Color(0.16f, 0.48f, 0.44f, 1f);
                ArmorColor = new Color(0.96f, 0.88f, 0.72f, 1f);
            }
            else if (role == SoldierRole.Archer)
            {
                TeamColor = new Color(0.80f, 0.38f, 0.14f, 1f);
                ArmorColor = new Color(0.82f, 0.72f, 0.58f, 1f);
            }
            else
            {
                TeamColor = new Color(0.64f, 0.16f, 0.13f, 1f);
                ArmorColor = new Color(0.58f, 0.60f, 0.64f, 1f);
            }

            BatArchetype = role switch
            {
                SoldierRole.Archer => SoldierBatArchetype.Archer,
                SoldierRole.Spearman => SoldierBatArchetype.Spearman,
                _ => IsElite ? SoldierBatArchetype.Elite : SoldierBatArchetype.SwordShield
            };

            if (!IsBoss)
            {
                float hScale = Random.Range(0.94f, 1.06f) * (IsElite ? 1.05f : (role == SoldierRole.Archer ? 0.96f : 1.0f));
                float wScale = Random.Range(0.96f, 1.05f) * (IsElite ? 1.04f : (role == SoldierRole.Archer ? 0.95f : 1.0f));
                transform.localScale = new Vector3(wScale, hScale, wScale);
            }

            Transform vr = transform.Find("VisualRoot");
            _visualRoot = vr != null ? vr.gameObject : null;
            _visualBaseLocalPos = _visualRoot != null ? _visualRoot.transform.localPosition : Vector3.zero;

            ConfigureModularAttachments();

            _renderers = GetComponentsInChildren<Renderer>(true);
            _isBodyRenderer = new bool[_renderers.Length];
            _origColors = new Color[_renderers.Length][];
            _usesSoldierShader = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r is TrailRenderer tr)
                {
                    if (IsBoss)
                    {
                        _bossTrail = tr;
                        var g = new Gradient();
                        g.SetKeys(
                            new[] { new GradientColorKey(new Color(1f, 0.34f, 0.16f), 0f), new GradientColorKey(new Color(0.82f, 0.10f, 0.08f), 1f) },
                            new[] { new GradientAlphaKey(0.92f, 0f), new GradientAlphaKey(0f, 1f) });
                        tr.colorGradient = g;
                        tr.emitting = false;
                    }
                    continue;
                }
                _isBodyRenderer[i] = r is SkinnedMeshRenderer && r.gameObject.name.StartsWith("Soldier_Body", System.StringComparison.OrdinalIgnoreCase);
                Material[] sms = r.sharedMaterials;
                _origColors[i] = new Color[sms.Length];
                for (int m = 0; m < sms.Length; m++)
                {
                    Material sm = sms[m];
                    if (sm != null && sm.HasProperty(IdSoldierData)) _usesSoldierShader = true;
                    _origColors[i][m] = (sm != null && sm.HasProperty("_BaseColor")) ? sm.GetColor("_BaseColor") : Color.white;
                }
            }
            ApplyShaderProperties(0f);

            _anim = GetComponentInChildren<Animator>(true);
            if (_anim != null)
            {
                _anim.applyRootMotion = false;
                _anim.speed = AnimSpeed;
                if (!IsBoss) _anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }
            _attackCooldown = role == SoldierRole.Archer ? Random.Range(1.2f, 2.6f) : Random.Range(0.25f, 1.15f);
            float startPhase = Random.value;
            _currentState = "idle";
            AnimStateTime = startPhase * 2.0f;
            if (_anim != null && _anim.runtimeAnimatorController != null)
            {
                _anim.Play("idle", 0, startPhase);
            }
        }

        private void ConfigureModularAttachments()
        {
            if (IsBoss) return;
            bool isArcher = Role == SoldierRole.Archer;
            bool isSpear = Role == SoldierRole.Spearman;
            bool isSword = Role == SoldierRole.Infantry;

            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n == "Helmet_Doumou") all[i].gameObject.SetActive(!isArcher && !IsElite);
                else if (n == "Helmet_Plumed") all[i].gameObject.SetActive(!isArcher && IsElite);
                else if (n == "Helmet_Headband") all[i].gameObject.SetActive(isArcher);
                else if (n == "Weapon_Huanshoudao") all[i].gameObject.SetActive(isSword);
                else if (n == "Weapon_Shield") all[i].gameObject.SetActive(isSword);
                else if (n == "Weapon_Spear") all[i].gameObject.SetActive(isSpear);
                else if (n == "Weapon_Bow") all[i].gameObject.SetActive(isArcher);
                else if (n == "Gear_Quiver") all[i].gameObject.SetActive(isArcher);
                else if (n == "Gear_BackFlag") all[i].gameObject.SetActive(IsElite);
            }
        }

        public void SetUseBat(bool useBat)
        {
            if (IsBoss || _visualRoot == null || IsUsingBat == useBat) return;
            IsUsingBat = useBat;
            _visualRoot.SetActive(!useBat);
            if (!useBat)
            {
                ApplyShaderProperties(HitFlash01);
                if (_anim != null && _anim.runtimeAnimatorController != null)
                {
                    _anim.speed = AnimSpeed;
                    _anim.Play(_currentState, 0, Mathf.Repeat(AnimStateTime * AnimSpeed * 0.5f, 1f));
                }
            }
        }

        public void SetCastRealtimeShadow(bool cast)
        {
            if (_castingShadow == cast || _renderers == null) return;
            _castingShadow = cast;
            var mode = cast ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null && !(_renderers[i] is TrailRenderer))
                {
                    _renderers[i].shadowCastingMode = mode;
                }
            }
        }

        public void SetOrder(ArmyOrder order) => _order = order;

        public bool TakeHit(Vector3 dir, float dmg, bool fromHero = false, float knockMult = 1f, string hitAnim = "hit_right", float jitterAmt = 0.06f)
        {
            if (!IsAlive) return false;
            Hp -= dmg;
            bool lethal = Hp <= 0f;
            Vector3 flatDir = new Vector3(dir.x, 0f, dir.z);
            float knockScale = (IsBoss ? 0.22f : 1.0f) * knockMult * (lethal ? 1.25f : 1.0f);
            if (flatDir.sqrMagnitude > 0.0001f)
            {
                _knockVel = flatDir.normalized * (5.2f * knockScale);
            }
            TriggerHitFlash();
            if (!IsUsingBat && _visualRoot != null && jitterAmt > 0.005f)
            {
                _jitterTimer = 0.11f;
                _jitterAmp = jitterAmt * (IsBoss ? 0.65f : 1.0f) * (lethal ? 1.2f : 1.0f);
                _jitterDir = flatDir.sqrMagnitude > 0.001f ? Vector3.Cross(Vector3.up, flatDir.normalized) : transform.right;
            }

            if (lethal)
            {
                IsAlive = false;
                _pendingAttack = false;
                _pendingArrow = false;
                if (_bossTrail != null) _bossTrail.emitting = false;
                _deathTimer = IsBoss ? 9f : 7f;
                PlayState("fall", 0.06f, true);
                if (IsBoss) _battle?.NotifyBossDefeated(this);
                return true;
            }

            if (!IsBoss)
            {
                if (fromHero)
                {
                    _pendingAttack = false;
                    _pendingArrow = false;
                }
                _actionLockTimer = Mathf.Max(_actionLockTimer, fromHero ? (0.28f * Mathf.Clamp(knockMult, 0.9f, 1.45f)) : 0.18f);
                PlayState(string.IsNullOrEmpty(hitAnim) ? "hit_right" : hitAnim, 0.05f, true);
            }
            return false;
        }

        public void ApplyParryStagger(Vector3 pushDir, float duration = 1.6f)
        {
            if (!IsAlive) return;
            _pendingAttack = false;
            _pendingArrow = false;
            if (_bossTrail != null) _bossTrail.emitting = false;
            _knockVel = pushDir.normalized * (IsBoss ? 4.2f : 7.0f);
            _actionLockTimer = duration;
            _attackCooldown = Mathf.Max(_attackCooldown, duration + 0.4f);
            TriggerHitFlash();
            PlayState("hit_right", 0.05f, true);
            if (IsBoss)
            {
                _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.5f, "破防!", new Color(1f, 0.78f, 0.26f), 1.32f);
            }
        }

        private void TriggerHitFlash()
        {
            _flashTimer = 0.11f;
            _flashing = true;
            if (!IsUsingBat) ApplyShaderProperties(1f);
        }

        private void ApplyShaderProperties(float flash01)
        {
            if (_renderers == null || _mpb == null) return;
            if (_usesSoldierShader)
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    Renderer r = _renderers[i];
                    if (r == null || r is TrailRenderer) continue;
                    _mpb.Clear();
                    _mpb.SetVector(IdSoldierData, new Vector4(FaceIndex, TintVariation, flash01, _isBodyRenderer[i] ? _dirtAmt : 0f));
                    r.SetPropertyBlock(_mpb);
                }
                return;
            }

            // Fallback for multi-material URP/Lit boss general prefabs
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null || r is TrailRenderer || _origColors[i] == null) continue;
                for (int m = 0; m < _origColors[i].Length; m++)
                {
                    if (flash01 > 0.01f)
                    {
                        _mpb.Clear();
                        Color bright = Color.Lerp(_origColors[i][m], new Color(1.65f, 1.50f, 1.25f, 1f), flash01 * 0.78f);
                        _mpb.SetColor("_BaseColor", bright);
                        r.SetPropertyBlock(_mpb, m);
                    }
                    else
                    {
                        r.SetPropertyBlock(null, m);
                    }
                }
            }
        }

        private void Update()
        {
            if (_flashing)
            {
                _flashTimer -= Time.unscaledDeltaTime;
                if (_flashTimer <= 0f)
                {
                    _flashing = false;
                    if (!IsUsingBat) ApplyShaderProperties(0f);
                }
                else if (!IsUsingBat && _usesSoldierShader)
                {
                    ApplyShaderProperties(HitFlash01);
                }
            }

            // High-frequency unscaled-time hit jitter so struck enemies visibly rattle during hit-stop!
            if (_jitterTimer > 0f && _visualRoot != null)
            {
                _jitterTimer -= Time.unscaledDeltaTime;
                if (_jitterTimer <= 0f || IsUsingBat)
                {
                    _jitterTimer = 0f;
                    _visualRoot.transform.localPosition = _visualBaseLocalPos;
                }
                else
                {
                    float fade = _jitterTimer / 0.11f;
                    float wave = Mathf.Sin(Time.unscaledTime * 115f + _seed * 2.1f);
                    Vector3 worldOff = _jitterDir * (wave * _jitterAmp * fade);
                    _visualRoot.transform.localPosition = _visualBaseLocalPos + transform.InverseTransformVector(worldOff);
                }
            }

            float dt = Time.deltaTime;
            AnimStateTime += dt;
            if (!IsAlive)
            {
                _deathTimer -= dt;
                if (_knockVel.sqrMagnitude > 0.05f)
                {
                    MoveAndGround(transform.position + _knockVel * dt);
                    _knockVel = Vector3.Lerp(_knockVel, Vector3.zero, 7f * dt);
                }
                if (_deathTimer <= 0f)
                {
                    gameObject.SetActive(false);
                }
                return;
            }

            if (_knockVel.sqrMagnitude > 0.05f)
            {
                MoveAndGround(transform.position + _knockVel * dt);
                _knockVel = Vector3.Lerp(_knockVel, Vector3.zero, 9f * dt);
            }

            if (_pendingAttack)
            {
                _pendingWindup -= dt;
                if (_pendingWindup <= 0f)
                {
                    _pendingAttack = false;
                    ResolvePendingMelee();
                }
            }
            if (_pendingArrow)
            {
                _pendingWindup -= dt;
                if (_pendingWindup <= 0f)
                {
                    _pendingArrow = false;
                    ResolvePendingArrow();
                }
            }

            if (_attackCooldown > 0f) _attackCooldown -= dt;
            if (_actionLockTimer > 0f)
            {
                _actionLockTimer -= dt;
                if (_actionLockTimer <= 0f && _bossTrail != null) _bossTrail.emitting = false;
                return;
            }

            float searchRange = Role == SoldierRole.Archer ? 28f : (IsBoss ? 34f : 24f);
            BattleSoldier enemy = _battle != null ? _battle.FindNearestSoldier(transform.position, !IsAlly, searchRange) : null;
            Transform combatTarget = enemy != null ? enemy.transform : null;
            bool targetingHero = false;

            if (!IsAlly && _hero != null && _hero.IsAlive)
            {
                float heroDistSq = (_hero.transform.position - transform.position).sqrMagnitude;
                float enemyDistSq = enemy != null ? (enemy.transform.position - transform.position).sqrMagnitude : float.MaxValue;
                float heroAggro = Role == SoldierRole.Archer ? 26f : (IsBoss ? 28f : 18f);
                if (heroDistSq < enemyDistSq && heroDistSq < heroAggro * heroAggro)
                {
                    combatTarget = _hero.transform;
                    targetingHero = true;
                }
            }

            // Archer skirmisher logic
            if (Role == SoldierRole.Archer && combatTarget != null)
            {
                Vector3 toTarget = combatTarget.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                if (dist >= 6.5f && dist <= 22.5f && _attackCooldown <= 0f)
                {
                    if (dist > 0.05f) transform.rotation = Quaternion.LookRotation(toTarget / dist);
                    _pendingArrow = true;
                    _pendingWindup = 0.95f;
                    _pendingArrowPos = combatTarget.position + Vector3.up * 0.1f;
                    _actionLockTimer = 1.15f;
                    _attackCooldown = Random.Range(2.9f, 4.1f);
                    PlayState("bow_draw", 0.08f, true);
                    _battle?.Feedback?.SpawnTelegraphRing(_pendingArrowPos, 1.65f, 0.95f, new Color(1f, 0.28f, 0.14f, 0.92f));
                    return;
                }
                if (dist < 7.0f)
                {
                    Vector3 away = dist > 0.05f ? -toTarget / dist : Vector3.forward;
                    Vector3 sep = ComputeSeparation();
                    Vector3 moveDir = (away + sep * 0.5f).normalized;
                    MoveAndGround(transform.position + moveDir * (3.6f * dt));
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 8f * dt);
                    PlayState("charge", 0.12f, false);
                    return;
                }
                if (dist <= 20.5f)
                {
                    if (dist > 0.05f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 8f * dt);
                    PlayState("guard_up", 0.14f, false);
                    return;
                }
            }

            Vector3 desiredPos = _homePos;
            bool sprinting = false;

            if (IsAlly)
            {
                if (_order == ArmyOrder.Charge && combatTarget != null)
                {
                    desiredPos = combatTarget.position;
                    sprinting = true;
                }
                else if (_order == ArmyOrder.Follow && _hero != null && _hero.IsAlive)
                {
                    if (combatTarget != null && (combatTarget.position - transform.position).sqrMagnitude < 6.5f * 6.5f)
                    {
                        desiredPos = combatTarget.position;
                        sprinting = true;
                    }
                    else
                    {
                        float angle = (_seed % 12 - 5.5f) * 0.28f;
                        int rank = _seed / 12;
                        Vector3 offset = _hero.transform.rotation * new Vector3(Mathf.Sin(angle) * 5.2f, 0f, -2.6f - rank * 2.1f);
                        desiredPos = _hero.transform.position + offset;
                    }
                }
                else
                {
                    if (combatTarget != null && (combatTarget.position - transform.position).sqrMagnitude < 10.5f * 10.5f)
                    {
                        desiredPos = combatTarget.position;
                        sprinting = true;
                    }
                    else
                    {
                        desiredPos = _homePos;
                    }
                }
            }
            else
            {
                if (combatTarget != null)
                {
                    desiredPos = combatTarget.position;
                    sprinting = Role != SoldierRole.Archer;
                }
                else if (_hero != null && _hero.IsAlive)
                {
                    desiredPos = _hero.transform.position;
                    sprinting = true;
                }
            }

            // Check melee attack range (with readable windup for Perfect Parry)
            if (Role != SoldierRole.Archer && combatTarget != null)
            {
                Vector3 toTarget = combatTarget.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                float meleeRange = IsBoss ? 2.65f : (Role == SoldierRole.Spearman ? 2.85f : 2.15f);
                if (dist <= meleeRange)
                {
                    if (dist > 0.05f)
                    {
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 11f * dt);
                    }
                    if (_attackCooldown <= 0f)
                    {
                        bool doSlam = IsBoss && (_bossAttackCount % 3 == 2);
                        _bossAttackCount++;
                        _pendingAttack = true;
                        _pendingIsSlam = doSlam;
                        _pendingTargetHero = targetingHero;
                        _pendingTargetSoldier = enemy;

                        if (doSlam)
                        {
                            _pendingWindup = 0.65f;
                            _actionLockTimer = 1.08f;
                            _attackCooldown = 2.0f;
                            PlayState("up", 0.08f, true);
                            if (_bossTrail != null) _bossTrail.emitting = true;
                            _battle?.Feedback?.SpawnTelegraphRing(transform.position, 3.8f, 0.65f, new Color(0.98f, 0.16f, 0.12f, 0.96f));
                            _battle?.Feedback?.SpawnTelegraphGlint(transform.position + Vector3.up * 2.15f + transform.right * 0.55f, new Color(1f, 0.24f, 0.14f, 1f), 0.52f, 1.55f);
                            _battle?.Audio?.PlayBossTelegraph();
                        }
                        else
                        {
                            _pendingWindup = IsBoss ? 0.34f : (Role == SoldierRole.Spearman ? 0.32f : 0.30f);
                            _actionLockTimer = IsBoss ? 0.66f : 0.58f;
                            _attackCooldown = IsBoss ? Random.Range(1.05f, 1.45f) : Random.Range(1.15f, 1.85f);
                            string swing = Role == SoldierRole.Spearman
                                ? "spear_thrust"
                                : (((_seed + _bossAttackCount) % 3) switch { 0 => "right", 1 => "left", _ => "up" });
                            PlayState(swing, 0.08f, true);
                            if (_bossTrail != null) _bossTrail.emitting = true;
                            // Crisp weapon-tip parry glint when attacking the hero!
                            if (!IsAlly && targetingHero)
                            {
                                Vector3 glintPos = transform.position + Vector3.up * (IsBoss ? 1.85f : 1.52f) + transform.right * 0.38f + transform.forward * 0.32f;
                                _battle?.Feedback?.SpawnTelegraphGlint(glintPos, IsBoss ? new Color(1f, 0.52f, 0.20f, 1f) : new Color(1f, 0.90f, 0.44f, 1f), _pendingWindup, IsBoss ? 1.15f : 0.85f);
                            }
                        }
                    }
                    else
                    {
                        PlayState("guard_up", 0.14f, false);
                    }
                    return;
                }
            }

            // Funnel onto the arched bridge when crossing the creek near center
            float bz = BattleTerrainHeight.BridgeCenterZ;
            bool crossingCreek = (transform.position.z - bz) * (desiredPos.z - bz) < 0f;
            if (crossingCreek && Mathf.Abs(transform.position.x) < 6.8f && Mathf.Abs(transform.position.z - bz) > 2.2f)
            {
                desiredPos = new Vector3(Mathf.Clamp(transform.position.x * 0.42f, -2.1f, 2.1f), 0f, bz);
            }

            Vector3 toDest = desiredPos - transform.position;
            toDest.y = 0f;
            float destDist = toDest.magnitude;
            if (destDist > 1.35f)
            {
                Vector3 dir = toDest / destDist;
                Vector3 sep = ComputeSeparation();
                Vector3 moveDir = dir + sep * 0.65f;
                moveDir.y = 0f;
                if (moveDir.sqrMagnitude > 0.01f) moveDir.Normalize();

                float speed = sprinting ? (IsBoss ? 4.85f : 4.35f) : 3.05f;
                MoveAndGround(transform.position + moveDir * (speed * dt));
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 8f * dt);
                PlayState(sprinting ? "charge" : "walk", 0.12f, false);
            }
            else
            {
                Vector3 lookDir = IsAlly ? Vector3.forward : Vector3.back;
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(lookDir), 5f * dt);
                PlayState("idle", 0.16f, false);
            }
        }

        private void ResolvePendingMelee()
        {
            if (!IsAlive || _battle == null) return;
            if (_pendingIsSlam)
            {
                float slamR = 3.8f;
                float slamDmg = 22f + _wave * 3f;
                Vector3 pos = transform.position;
                _battle.Feedback?.SpawnShockwave(pos, 0.5f, slamR, 0.36f, new Color(1f, 0.24f, 0.12f, 0.95f));
                _battle.Feedback?.EmitDust(pos, 16, 1.45f);
                _battle.Audio?.PlayBossSlam();
                if (_hero != null && _hero.IsAlive)
                {
                    float hd = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(_hero.transform.position.x, _hero.transform.position.z));
                    if (hd <= slamR)
                    {
                        _hero.TakeDamage(pos, slamDmg, isProjectile: false, attacker: this);
                    }
                    else if (hd <= 14f)
                    {
                        _hero.AddTrauma(0.32f * (1f - hd / 14f));
                    }
                }
                List<BattleSoldier> all = _battle.AllSoldiers;
                for (int i = 0; i < all.Count; i++)
                {
                    BattleSoldier s = all[i];
                    if (s == null || !s.IsAlive || s.IsAlly == IsAlly) continue;
                    Vector3 d = s.transform.position - pos;
                    d.y = 0f;
                    if (d.sqrMagnitude <= slamR * slamR)
                    {
                        s.TakeHit(d.sqrMagnitude > 0.01f ? d.normalized : transform.forward, slamDmg * 1.15f);
                    }
                }
                return;
            }

            float reach = IsBoss ? 2.95f : (Role == SoldierRole.Spearman ? 3.15f : 2.45f);
            if (_pendingTargetHero && _hero != null && _hero.IsAlive)
            {
                Vector3 d = _hero.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude <= reach * reach)
                {
                    float dmg = IsBoss ? (13f + _wave * 1.5f) : (7.0f + (_wave - 1) * 0.8f);
                    _hero.TakeDamage(transform.position, dmg, isProjectile: false, attacker: this);
                }
            }
            else if (_pendingTargetSoldier != null && _pendingTargetSoldier.IsAlive)
            {
                Vector3 d = _pendingTargetSoldier.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude <= reach * reach)
                {
                    float dmg = IsBoss ? Random.Range(28f, 38f) : Random.Range(14f, 22f);
                    _pendingTargetSoldier.TakeHit(transform.forward, dmg);
                    _battle.EmitSparks((transform.position + _pendingTargetSoldier.transform.position) * 0.5f + Vector3.up * 1.15f, new Color(1f, 0.85f, 0.45f), 6);
                    _battle.Audio?.PlayBackgroundClash();
                }
            }
        }

        private void ResolvePendingArrow()
        {
            if (!IsAlive || _battle == null) return;
            Vector3 start = transform.position + Vector3.up * 1.42f + transform.forward * 0.35f;
            int count = _wave >= 3 ? 2 : 1;
            float dist = Vector3.Distance(start, _pendingArrowPos);
            float flight = Mathf.Clamp(dist / 15.5f, 0.55f, 1.15f);
            float dmg = 9.5f + _wave * 1.5f;
            for (int i = 0; i < count; i++)
            {
                Vector3 scatter = i == 0 ? Vector3.zero : new Vector3(Random.Range(-1.1f, 1.1f), 0f, Random.Range(-1.1f, 1.1f));
                _battle.FireArrow(start, _pendingArrowPos + scatter, flight, dmg, IsAlly, new Color(1f, 0.42f, 0.18f));
            }
            _battle.Audio?.PlayArrowTwang();
        }

        private Vector3 ComputeSeparation()
        {
            if (_battle == null) return Vector3.zero;
            float minSep = IsBoss ? 2.0f : 1.50f;
            if (_battle.Crowd != null)
            {
                return _battle.Crowd.ComputeSeparation(this, minSep);
            }
            return Vector3.zero;
        }

        private void MoveAndGround(Vector3 pos)
        {
            pos.x = Mathf.Clamp(pos.x, -72f, 72f);
            pos.z = Mathf.Clamp(pos.z, -72f, 72f);
            ResolveStaticObstacles(ref pos);
            pos.y = BattleTerrainHeight.SampleHeight(pos.x, pos.z);
            transform.position = pos;
        }

        private static void ResolveStaticObstacles(ref Vector3 pos)
        {
            // Bridge timber side railings
            if (Mathf.Abs(pos.z - BattleTerrainHeight.BridgeCenterZ) <= BattleTerrainHeight.BridgeHalfLength)
            {
                float ax = Mathf.Abs(pos.x - BattleTerrainHeight.BridgeCenterX);
                if (ax > 2.85f && ax < 4.15f)
                {
                    float sign = pos.x >= BattleTerrainHeight.BridgeCenterX ? 1f : -1f;
                    pos.x = BattleTerrainHeight.BridgeCenterX + sign * (ax < 3.45f ? 2.85f : 4.15f);
                }
            }

            // Watchtowers
            PushOutCircle(ref pos, -12.8f, 18.5f, 1.95f);
            PushOutCircle(ref pos, 12.8f, 18.5f, 1.95f);
            PushOutCircle(ref pos, -13.2f, -25.5f, 1.95f);
            PushOutCircle(ref pos, 13.2f, -25.5f, 1.95f);

            // Round commander pavilions
            PushOutCircle(ref pos, 0.2f, 24.5f, 3.65f);
            PushOutCircle(ref pos, -1.0f, -29.0f, 3.55f);

            // Ridge canvas tents
            PushOutCircle(ref pos, -7.2f, 23.6f, 2.65f);
            PushOutCircle(ref pos, 7.6f, 23.6f, 2.65f);
            PushOutCircle(ref pos, -19.2f, 24.8f, 2.65f);
            PushOutCircle(ref pos, -7.6f, -28.0f, 2.65f);
            PushOutCircle(ref pos, 7.6f, -28.0f, 2.65f);
        }

        private static void PushOutCircle(ref Vector3 pos, float cx, float cz, float radius)
        {
            float dx = pos.x - cx;
            float dz = pos.z - cz;
            float sqr = dx * dx + dz * dz;
            if (sqr < radius * radius)
            {
                if (sqr < 0.0001f)
                {
                    pos.x = cx + radius;
                }
                else
                {
                    float inv = radius / Mathf.Sqrt(sqr);
                    pos.x = cx + dx * inv;
                    pos.z = cz + dz * inv;
                }
            }
        }

        private void PlayState(string stateName, float fade, bool force)
        {
            if (!force && _currentState == stateName) return;
            _currentState = stateName;
            AnimStateTime = 0f;
            if (IsUsingBat || _anim == null || !_anim.isActiveAndEnabled || _anim.runtimeAnimatorController == null) return;
            _anim.CrossFadeInFixedTime(stateName, fade, 0, 0f);
        }
    }
}

using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Combat
{
    public enum BlockResult
    {
        None = 0,
        Blocked = 1,
        GuardBreak = 2
    }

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
        private ModularHeroAppearance[] _appearances;
        private ModularHeroAppearance ActiveAppearance => _appearances != null && _activeGeneral >= 0 &&
            _activeGeneral < _appearances.Length ? _appearances[_activeGeneral] : null;
        private float _attackClipSeconds;
        private float _riderAttackSpeed = 1f;
        private Dictionary<string, float>[] _clipLengths;
        private TrailRenderer[] _trails;
        private SecondarySpringBone[] _springBones;
        private GameObject[] _handBlades;
        private GameObject[] _hipBlades;
        private float _bladeDrawHoldTimer;

        private int _activeGeneral;
        private GeneralStats _stats;
        private Outfit _outfit = new();
        private float _outfitHpBonus;
        private float _outfitMoveMult = 1f;
        private float _outfitStaminaRegenBonus;
        private float _outfitHorseMult = 1f;
        private ArmorTier _heroArmor = ArmorTier.Hide;
        private float _posture = 96f;
        private float _maxPosture = 96f;
        private readonly MountKinematics _mount = new();
        private WarHorseVisual _horseVisual;
        private bool _isMounted;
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
        private bool _swingHitSoundPlayed;
        private int _swingHitStopTier;
        private float _localHitStopTimer;
        private float _savedLocalAnimSpeed = 1f;
        private bool _hasAttackSnapTarget;
        private Quaternion _attackSnapTargetRot = Quaternion.identity;
        private const int MaxConcurrentAttackers = 3;
        private readonly BattleSoldier[] _attackerSlots = new BattleSoldier[MaxConcurrentAttackers];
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
        private Vector3 _followPosition;
        private float _crowdFraming;
        private float _camRoll;
        private float _stepTimer = 0.25f;
        private float _gallop, _chargeRecovery;
        private Transform _rider, _hips;

        private void SeatRider()
        {
            if (!_isMounted || !_horseVisual || _generalModels == null || _activeGeneral < 0 ||
                _activeGeneral >= _generalModels.Length || !_generalModels[_activeGeneral])
            {
                _horseVisual?.ClearRider();
                return;
            }
            var model = _generalModels[_activeGeneral];
            if (_rider != model)
            {
                _rider = model;
                _hips = WarHorseVisual.FindRiderHips(_animators[_activeGeneral]);
            }
            _horseVisual.BindRider(model, _hips);
            _horseVisual.AlignRider(model, _hips);
        }

        private float _hoofTimer = 0.22f;
        private string _currentAnimState = "";

        public float Hp01 => _maxHp > 0f ? _hp / _maxHp : 0f;
        public float Stamina01 => _stamina / _maxStamina;
        public int Kills => _kills;
        public bool IsAlive => _hp > 0f;
        public bool IsAttacking => _attackTimer > 0f;
        public int ComboCount => _comboHits;
        public int MaxCombo => _maxComboHits;
        public int ActiveGeneralIndex => _activeGeneral;
        public bool LastHitWasPerfectParry { get; private set; }
        public bool ExternalCameraOverride { get; set; }
        public bool IsMounted => _isMounted;
        public float HorseEnergy01 => _mount.Energy / 100f;
        public float MountSpeed => _isMounted ? _mount.Speed : 0f;

        public void SetMountVisual(WarHorseVisual visual)
        {
            _horseVisual = visual;
            if (_horseVisual != null) _horseVisual.gameObject.SetActive(_isMounted);
        }

        public bool ToggleMount(bool silent = false)
        {
            if (!IsAlive || _horseVisual == null || _attackTimer > 0f || _staggerTimer > 0f) return false;
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Court) return false;
            if (_isMounted && Mathf.Abs(_mount.Speed) > 6.5f)
            {
                if (!silent) _hud?.ShowBanner("减速后再下马", 1.1f);
                return false;
            }
            SetMounted(!_isMounted, silent);
            return true;
        }

        public void SetMounted(bool mounted, bool silent = false)
        {
            if (_horseVisual == null) mounted = false;
            _isMounted = mounted;
            _currentAnimState = "";
            ActiveAppearance?.SetRider(mounted);
            _chargeRecovery = 0f;
            _mount.Yaw = transform.eulerAngles.y * Mathf.Deg2Rad;
            _mount.Reset(stop: true);
            if (_horseVisual != null)
            {
                _horseVisual.gameObject.SetActive(mounted);
                _horseVisual.transform.localPosition = Vector3.zero;
                _horseVisual.transform.localRotation = Quaternion.identity;
                if (!mounted) _horseVisual.ClearRider();
            }
            SyncActiveGeneralSeat();
            if (IsAlive && ActiveAppearance)
            {
                SetActiveAnimSpeed(1f);
                PlayAnim(mounted ? MountedGait() : "idle", .08f, true);
            }
            if (!silent)
            {
                _battle?.Feedback?.EmitDust(transform.position, 10, 1.0f);
                if (mounted) _battle?.Audio?.PlayHorseMount();
                else _battle?.Audio?.PlayDash();
            }
        }

        private void SyncActiveGeneralSeat()
        {
            if (_generalModels == null) return;
            for (int i = 0; i < _generalModels.Length; i++)
            {
                if (_generalModels[i] == null) continue;
                _generalModels[i].localPosition = _isMounted ? new Vector3(0f, 1.02f, -0.05f) : Vector3.zero;
            }
        }
        public float HorseSpeedMult => _outfitHorseMult;
        public ArmorTier HeroArmor => _heroArmor;
        public float Posture01 => _maxPosture > 0f ? Mathf.Clamp01(_posture / _maxPosture) : 1f;
        public Outfit ActiveOutfit => _outfit;

        public void ApplyMountStats(CampaignState state)
        {
            _outfitHorseMult = (_outfit.saddle == GearId.Saddle ? 1.15f : 1f) * Stable.Speed(state);
            _mount.Endurance = Stable.Stamina(state);
            _mount.Impact = Stable.Impact(state);
        }

        public void ApplyOutfit(Outfit outfit)
        {
            if (outfit == null) return;
            _outfit = outfit;
            _outfitHpBonus = (outfit.armor == GearId.Coat ? 24f : 0f) + (outfit.token == GearId.Jade ? 16f : 0f);
            _outfitMoveMult = (outfit.boots == GearId.Boots ? 1.15f : 1f) * (outfit.armor == GearId.Scale ? 0.88f : 1f);
            _outfitStaminaRegenBonus = outfit.boots == GearId.Wraps ? 6f : 0f;
            _outfitHorseMult = outfit.saddle == GearId.Saddle ? 1.15f : 1f;
            _heroArmor = CampaignCatalog.ArmorForGear(outfit.armor);
            ArmorDef ad = CampaignCatalog.Armors[(int)_heroArmor];
            _maxPosture = ad.PostureCapacity;
            _posture = _maxPosture;
            _maxHp = _stats.MaxHp + _outfitHpBonus;
            _hp = _maxHp;
            moveSpeed = _stats.MoveSpeed * _outfitMoveMult;

            // Link equipped Armor & Boots directly to 3D modular hero appearance!
            if (_generalModels != null && _activeGeneral >= 0 && _activeGeneral < _generalModels.Length && _generalModels[_activeGeneral] != null)
            {
                var appear = _generalModels[_activeGeneral].GetComponent<ModularHeroAppearance>();
                if (appear != null)
                {
                    var recipe = ModularHeroRecipe.Load();
                    switch (outfit.armor)
                    {
                        case GearId.Tunic: recipe.torsoIndex = 0; recipe.shoulderIndex = 0; break;
                        case GearId.Coat: recipe.torsoIndex = 2; recipe.shoulderIndex = 1; break;
                        case GearId.Scale: recipe.torsoIndex = 5; recipe.shoulderIndex = 3; break;
                    }
                    switch (outfit.boots)
                    {
                        case GearId.Shoes: recipe.legIndex = 0; break;
                        case GearId.Wraps: recipe.legIndex = 2; break;
                        case GearId.Boots: recipe.legIndex = 4; break;
                    }
                    appear.Apply(recipe);
                    _currentAnimState = "";
                    PlayAnim(_isMounted ? MountedGait() : "idle", .08f, true);
                }
            }
        }

        public void ApplyWorkshop(HeroWorkshopData data)
        {
            if (data == null) return;
            data.Clamp();
            _maxHp = Mathf.Max(60f, _maxHp + data.hpBonus);
            _hp = _maxHp;
            moveSpeed *= data.speedMult;
            if (_generalModels != null && _activeGeneral >= 0 && _activeGeneral < _generalModels.Length && _generalModels[_activeGeneral] != null)
            {
                Transform m = _generalModels[_activeGeneral];
                // Modular characters already carry the proportions of the active forge preset.
                if (!ActiveAppearance) m.localScale = new Vector3(data.widthScale, data.heightScale, data.widthScale);
                if (data.colorIndex > 0)
                {
                    var mpb = new MaterialPropertyBlock();
                    Color tint = data.Tint;
                    foreach (Renderer r in m.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r is TrailRenderer) continue;
                        r.GetPropertyBlock(mpb);
                        mpb.SetColor("_BaseColor", tint);
                        mpb.SetColor("_Color", tint);
                        r.SetPropertyBlock(mpb);
                    }
                }
            }
        }

        public string ActiveGeneralName => _activeGeneral switch
        {
            0 => string.IsNullOrEmpty(RiverMarch.Battle.ModularHeroRecipe.Load().heroName)
                ? "无名先锋"
                : RiverMarch.Battle.ModularHeroRecipe.Load().heroName,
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
            _appearances = new ModularHeroAppearance[generalModels.Length];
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
                    _appearances[i] = _animators[i].GetComponentInParent<ModularHeroAppearance>(true);
                    if (_appearances[i]) _appearances[i].OnBattlefield = true;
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
            _maxHp = _stats.MaxHp + _outfitHpBonus;
            _hp = IsAlive ? Mathf.Max(1f, _maxHp * hpRatio) : 0f;
            moveSpeed = _stats.MoveSpeed * _outfitMoveMult;
            attackRange = _stats.Range;

            for (int i = 0; i < _generalModels.Length; i++)
            {
                _generalModels[i].gameObject.SetActive(i == clamped);
                if (_trails[i] != null) _trails[i].emitting = false;
                if (_animators[i] != null) _animators[i].speed = 1f;
                if (i == clamped && _springBones != null && _springBones[i] != null) _springBones[i].ResetPose();
            }
            SyncActiveGeneralSeat();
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

        public bool TryClaimAttackSlot(BattleSoldier requester)
        {
            if (requester == null || !requester.IsAlive) return false;
            Vector3 heroPos = transform.position;
            int freeSlot = -1;
            for (int i = 0; i < _attackerSlots.Length; i++)
            {
                BattleSoldier cur = _attackerSlots[i];
                if (cur == requester) return true;
                if (cur == null || !cur.IsAlive || !cur.gameObject.activeInHierarchy ||
                    (cur.transform.position - heroPos).sqrMagnitude > 5.2f * 5.2f)
                {
                    _attackerSlots[i] = null;
                    if (freeSlot < 0) freeSlot = i;
                }
            }
            if (freeSlot < 0) return false;
            _attackerSlots[freeSlot] = requester;
            return true;
        }

        public void ReleaseAttackSlot(BattleSoldier requester)
        {
            if (requester == null) return;
            for (int i = 0; i < _attackerSlots.Length; i++)
            {
                if (_attackerSlots[i] == requester) _attackerSlots[i] = null;
            }
        }

        public void TriggerLocalHitStop(float duration)
        {
            float clamped = Mathf.Clamp(duration, 0.04f, 0.055f);
            if (_localHitStopTimer <= 0f)
            {
                if (_animators != null && _activeGeneral >= 0 && _activeGeneral < _animators.Length && _animators[_activeGeneral] != null)
                {
                    _savedLocalAnimSpeed = Mathf.Max(0.2f, _animators[_activeGeneral].speed);
                    _animators[_activeGeneral].speed = 0.02f;
                }
            }
            _localHitStopTimer = Mathf.Max(_localHitStopTimer, clamped);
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
                    TriggerLocalHitStop(0.055f);
                    if (attacker != null && attacker.IsAlive) attacker.TriggerLocalHitStop(0.055f);
                    _battle?.Feedback?.TriggerChromaticPulse(0.26f, 0.18f);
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

                if (_stamina >= 10f && _posture > 8f)
                {
                    ArmorDef ad = CampaignCatalog.Armors[(int)_heroArmor];
                    float postLoss = (isProjectile ? 8f : 16f) / Mathf.Max(0.8f, ad.Mass);
                    _posture = Mathf.Max(0f, _posture - postLoss);
                    _stamina = Mathf.Max(0f, _stamina - 12f);
                    AddTrauma(0.24f);
                    _battle?.EmitSparks(transform.position + transform.forward * 0.7f + Vector3.up * 1.25f, new Color(0.86f, 0.94f, 1f), 14);
                    _battle?.Audio?.PlayParry(false);
                    _battle?.Audio?.PlayMaterialHit(_heroArmor, true, _outfit.armor == GearId.Scale);
                    if (_posture <= 0.1f && !isProjectile)
                    {
                        _posture = _maxPosture * 0.45f;
                        _staggerTimer = 0.55f;
                        PlayAnim("break", 0.05f, true);
                        _battle?.Audio?.PlayFracture();
                        _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.1f, "破防!", new Color(1f, 0.48f, 0.24f), 1.18f);
                    }
                    else
                    {
                        _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.0f, "格挡", new Color(0.76f, 0.92f, 1f), 0.94f);
                    }
                    return;
                }
            }

            // Apply subtle PC armor mitigation when an outfit is equipped (always lethal for >= 500 damage like test kills)
            if (dmg < 500f)
            {
                ArmorDef ad = CampaignCatalog.Armors[(int)_heroArmor];
                float resist = (isProjectile ? ad.RangedResist : ad.SlashResist) * 0.55f;
                dmg = Mathf.Max(1f, dmg * (1f - resist));
                _posture = Mathf.Max(0f, _posture - dmg * 0.45f / Mathf.Max(0.8f, ad.Mass));
            }
            _hp = Mathf.Max(0f, _hp - dmg);
            _timeSinceHurt = 0f;
            AddTrauma(isProjectile ? 0.32f : 0.42f);
            _hud?.TriggerHurtFlash(Mathf.Clamp01(dmg / 26f) * 0.28f);
            _battle?.EmitSparks(transform.position + Vector3.up * 1.2f, new Color(0.95f, 0.30f, 0.20f), 12);
            _battle?.Feedback?.SpawnDamageNumber(transform.position + Vector3.up * 2.0f, $"-{Mathf.RoundToInt(dmg)}", new Color(1f, 0.36f, 0.28f), 1.0f);
            _battle?.Audio?.PlayHit(dmg >= 18f, _hp <= 0f);
            _battle?.Audio?.PlayMaterialHit(_heroArmor, false, false);

            if (_hp <= 0f)
            {
                if (_isMounted) SetMounted(false, true);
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
                TriggerLocalHitStop(0.052f);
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
            // Unified weapon-driven pacing from WeaponMovesetDef (single source of truth)
            var customAppear = ActiveAppearance;
            var activeMs = customAppear != null ? customAppear.ActiveMoveset : null;
            if (customAppear != null && !_currentIsVolley)
            {
                baseDur *= activeMs != null
                    ? Mathf.Clamp(activeMs.attackDurationScale, 0.65f, 1.45f)
                    : 1f;
            }
            _attackDuration = baseDur / Mathf.Max(0.75f, _stats.AttackSpeed);
            _attackTimer = _attackDuration;
            _attackHitApplied = false;
            _slashArcSpawned = false;
            _swingSwooshPlayed = false;
            _swingShockwaveSpawned = false;
            _swingHitSoundPlayed = false;
            _swingHitStopTier = 0;
            _swingHitSet.Clear();
            _comboResetTimer = 1.40f;

            _hasAttackSnapTarget = false;
            BattleSoldier target = SelectAttackTarget(_currentIsVolley ? 18f : 6.4f);
            if (target != null)
            {
                Vector3 toTarget = target.transform.position - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.05f)
                {
                    _attackSnapTargetRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                    _hasAttackSnapTarget = true;
                    // Blend slightly toward the target right away so _swingForward tracks the fan smoothly
                    transform.rotation = Quaternion.Slerp(transform.rotation, _attackSnapTargetRot, 0.45f);
                }
            }
            _swingForward = transform.forward;
            _swingRight = transform.right;

            string clip;
            if (_currentIsVolley) clip = "bow_draw";
            else if (_currentHeavy && (customAppear || HasClip("heavy"))) clip = "heavy";
            else if (_currentHeavy) clip = "up";
            else clip = GetComboState(_comboIndex);
            _currentAttackClip = clip;
            _comboIndex = (_comboIndex + 1) % 4;

            string source = customAppear
                ? HeroMotion.Source(customAppear.ResolveMotion(_animators[_activeGeneral], clip))
                : clip;
            _attackClipSeconds = GetClipLength(source, .80f);
            float rate = Mathf.Clamp(_attackClipSeconds / _attackDuration, .45f, 3.6f);
            _riderAttackSpeed = rate;
            SetActiveAnimSpeed(customAppear ? (_isMounted ? 1f : rate) : Mathf.Clamp(rate * EvaluateSpeedRamp(0f), .45f, 3.6f));
            PlayAnim(clip, 0.045f, true);
            if (_currentIsVolley)
            {
                _bladeDrawHoldTimer = 0f;
                SetDualBladeState(_activeGeneral, drawn: false);
            }
            else
            {
                _bladeDrawHoldTimer = _attackDuration;
                SetDualBladeState(_activeGeneral, drawn: true);
            }
        }

        private BattleSoldier SelectAttackTarget(float range)
        {
            if (_battle == null) return null;
            Vector3 origin = transform.position;
            Vector2 move = _hud.MoveVector;
            Vector3 aim = move.sqrMagnitude > 0.1f
                ? Quaternion.Euler(0f, _yaw, 0f) * new Vector3(move.x, 0f, move.y).normalized
                : transform.forward;
            float bestScore = float.MaxValue;
            BattleSoldier best = null;
            foreach (BattleSoldier unit in _battle.AllSoldiers)
            {
                if (unit == null || unit.IsAlly || !unit.IsAlive) continue;
                Vector3 offset = unit.transform.position - origin;
                offset.y = 0f;
                if (offset.sqrMagnitude > range * range) continue;
                // Strongly prefer enemies inside the forward fan (130 deg cone) while still catching point-blank threats
                float dot = Vector3.Dot(aim, offset.normalized);
                float dist = offset.magnitude;
                if (dot < 0.25f && dist > 2.35f) continue;
                float score = dist + (1f - dot) * 1.85f;
                if (score >= bestScore) continue;
                bestScore = score;
                best = unit;
            }
            return best;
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

            // Camera orbit input works smoothly even during local hit-stop
            Vector2 look = _hud.LookDelta;
            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, 4f, 44f);

            if (!IsAlive)
            {
                _localHitStopTimer = 0f;
                _hud.SetHeroInfo(ActiveGeneralName, 0f, Stamina01, _kills);
                return;
            }
            if (ExternalCameraOverride)
            {
                _localHitStopTimer = 0f;
                PlayAnim("idle", 0.12f, false);
                _hud.SetHeroInfo(ActiveGeneralName, Hp01, Stamina01, _kills);
                return;
            }

            // Local Animator.speed hit-stop (never modifies global Time.timeScale)
            if (_localHitStopTimer > 0f)
            {
                _localHitStopTimer -= udt;
                if (_localHitStopTimer <= 0f)
                {
                    _localHitStopTimer = 0f;
                    SetActiveAnimSpeed(_savedLocalAnimSpeed);
                }
                else
                {
                    if (_animators != null && _activeGeneral >= 0 && _activeGeneral < _animators.Length && _animators[_activeGeneral] != null)
                        _animators[_activeGeneral].speed = 0.02f;
                    dt = 0f;
                }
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
            float regen = (guardingNow ? 6f : 20f + _outfitStaminaRegenBonus);
            _stamina = Mathf.Min(_maxStamina, _stamina + regen * dt);
            if (!guardingNow && _staggerTimer <= 0f)
            {
                _posture = Mathf.Min(_maxPosture, _posture + CampaignCatalog.Armors[(int)_heroArmor].PostureRegen * dt);
            }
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
                BattleSoldier lockTarget = SelectAttackTarget(6.2f);
                _battle.Feedback.UpdateLockOnRing(lockTarget != null ? lockTarget.transform : null, lockTarget != null && lockTarget.IsBoss);
            }

            if (_staggerTimer > 0f) _staggerTimer -= dt;
            if (_bladeDrawHoldTimer > 0f)
            {
                _bladeDrawHoldTimer -= dt;
                if (_bladeDrawHoldTimer <= 0f) SetDualBladeState(_activeGeneral, drawn: false);
            }

            Vector3 planarVel = Vector3.zero;
            if (_isMounted)
            {
                if (_dashTimer > 0f)
                {
                    _dashTimer -= dt;
                    _mount.Speed = Mathf.Max(_mount.Speed, MountKinematics.TopSpeed * 0.96f * _outfitHorseMult);
                }
                Vector3 fwd = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
                Vector2 move = _hud.MoveVector;
                Vector3 wish = fwd * move.y + right * move.x;
                float hNow = BattleTerrainHeight.SampleGroundHeight(transform.position.x, transform.position.z);
                Vector3 mf = _mount.Forward;
                float hAhead = BattleTerrainHeight.SampleGroundHeight(transform.position.x + mf.x * 1.5f, transform.position.z + mf.z * 1.5f);
                float slope = (hAhead - hNow) / 1.5f;
                _mount.Tick(dt, slope);

                Vector3 mPos = transform.position;
                if (wish.sqrMagnitude > 0.01f && !guardingNow)
                {
                    float pace = Mathf.Lerp(5.5f, MountKinematics.TopSpeed, Mathf.Clamp01(wish.magnitude));
                    _mount.Drive(ref mPos, wish.x * 12f, wish.z * 12f, pace, Vector2.zero, slope, dt, _outfitHorseMult);
                }
                else
                {
                    _mount.Move(ref mPos, 0f, 0f, slope, dt, _outfitHorseMult);
                }
                planarVel = dt > 0.0001f ? (mPos - transform.position) / dt : Vector3.zero;
                transform.rotation = Quaternion.Euler(0f, _mount.Yaw * Mathf.Rad2Deg, 0f);
                if (_horseVisual != null)
                {
                    _horseVisual.UpdatePose(_mount.Speed, _mount.Bank, _mount.Lean, !IsAlive);
                    _chargeRecovery = Mathf.Max(0f, _chargeRecovery - dt);
                }
                float horseAbsSpeed = Mathf.Abs(_mount.Speed);
                _battle?.Audio?.UpdateWindRush(horseAbsSpeed);
                if (horseAbsSpeed > 1.2f)
                {
                    float cadence = Mathf.Lerp(0.90f, 2.40f, Mathf.InverseLerp(1.2f, MountKinematics.TopSpeed, horseAbsSpeed));
                    _hoofTimer -= dt * cadence;
                    if (_hoofTimer <= 0f)
                    {
                        _hoofTimer = 0.42f;
                        if (horseAbsSpeed > 7f)
                            _battle?.Feedback?.EmitDust(transform.position - transform.forward * .85f, 3, .55f);
                        _battle?.Audio?.PlayHoofbeat(horseAbsSpeed > 8.2f, DetectSurface(transform.position));
                    }
                }

                // Mounted charge trampling contact
                if (_mount.Speed >= 6.5f && _chargeRecovery <= 0f && _battle != null)
                {
                    BattleSoldier foe = _battle.FindNearestSoldier(transform.position, false, 2.2f);
                    if (foe != null && foe.IsAlive)
                    {
                        bool braced = foe.Role == SoldierRole.Spearman && foe.CurrentOrder == ArmyOrder.Hold;
                        ChargeImpactResult cr = MountKinematics.ResolveChargeContact(
                            _mount, _outfit.armor == GearId.Scale, foe.IsMounted, foe.IsElite, braced, 1,
                            transform.position, _mount.Velocity, foe.transform.position, Vector3.zero, foe.transform.forward, foe.Armor);
                        if (cr.Hit)
                        {
                            _chargeRecovery = .16f;
                            bool killed = foe.TakeHit(mf, cr.Damage, true, 1.45f, "hit_down", 0.10f);
                            RegisterExternalHit(foe, cr.Damage, killed, true);
                            _battle.Audio?.PlayMaterialHit(foe.Armor, false, false);
                            _battle.Feedback?.EmitDust(foe.transform.position, 10, 1.15f);
                            AddTrauma(0.32f);
                            if (cr.Unseat)
                            {
                                SetMounted(false, false);
                                _battle.Audio?.PlayHorseFall();
                                _hud.ShowBanner("被步阵阻截落马！", 1.8f);
                            }
                        }
                    }
                }

                // Still drive melee sweep / volley timers while riding so mounted combat feels crisp!
                if (_attackTimer > 0f)
                {
                    _attackTimer -= dt;
                    float elapsed = _attackDuration - _attackTimer;
                    float norm = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, _attackDuration));
                    if (_currentIsVolley && !_attackHitApplied && norm >= 0.42f) { _attackHitApplied = true; FireLuVolley(); }
                    else if (!_currentIsVolley && norm >= 0.30f && norm <= 0.68f)
                    {
                        if (!_slashArcSpawned) { _slashArcSpawned = true; SpawnHeroSlashArc(); }
                        StepMeleeSweep(Mathf.InverseLerp(0.30f, 0.68f, norm));
                    }
                    if (_attackTimer <= 0f) { SetTrailEmitting(false); SetActiveAnimSpeed(1f); }
                }
                else if (guardingNow) PlayAnim("guard_up", 0.08f, false);
                else
                {
                    string rideState = MountedGait();
                    PlayAnim(rideState, 0.14f, false);
                }
            }
            else if (_dashTimer > 0f)
            {
                _dashTimer -= dt;
                planarVel = _dashDir * dashSpeed;
            }
            else if (_attackTimer > 0f)
            {
                _attackTimer -= dt;
                float elapsed = _attackDuration - _attackTimer;
                float norm = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, _attackDuration));

                // Smooth target turn during early wind-up so hero locks onto nearest enemy in forward fan
                if (_hasAttackSnapTarget && norm <= 0.30f)
                {
                    transform.rotation = Quaternion.Slerp(transform.rotation, _attackSnapTargetRot, 24f * dt);
                    _swingForward = transform.forward;
                    _swingRight = transform.right;
                }

                // Drive mocap playback via dynamic hit-frame speed ramp (full clip finishes inside _attackDuration)
                float clipLen = _attackClipSeconds;
                float ramp = _currentIsVolley || ActiveAppearance ? 1.0f : EvaluateSpeedRamp(norm);
                if (_localHitStopTimer <= 0f)
                    SetActiveAnimSpeed(Mathf.Clamp((clipLen / _attackDuration) * ramp, 0.42f, 3.8f));

                // Contact window & forward step-lunge read directly from active WeaponMovesetDef
                var msNow = ActiveAppearance != null ? ActiveAppearance.ActiveMoveset : null;
                float msStart = msNow != null ? msNow.contactStart : 0.26f;
                float contactStart = _currentHeavy
                    ? Mathf.Clamp(msStart + 0.08f, 0.30f, 0.46f)
                    : (_isFinisherSwing ? Mathf.Clamp(msStart + 0.05f, 0.28f, 0.42f) : msStart);
                float contactEnd = msNow != null ? Mathf.Max(contactStart + 0.14f, msNow.contactEnd) : 0.58f;
                bool activeTrail = norm >= contactStart - 0.06f && norm <= contactEnd + 0.02f && !_currentIsVolley;
                SetTrailEmitting(activeTrail);

                // Crisp forward step-lunge impulse during active swing frames (eliminates stationary stick swinging)
                if (!_currentIsVolley && norm >= 0.12f && norm <= 0.48f)
                {
                    float lt = (norm - 0.12f) / 0.36f;
                    float bell = Mathf.Sin(lt * Mathf.PI);
                    float baseLunge = msNow != null ? msNow.lungePeakSpeed : 6.6f;
                    float peakLunge = baseLunge * (_currentHeavy ? 1.32f : (_isFinisherSwing ? 1.15f : 1.0f));
                    planarVel = _swingForward * (peakLunge * bell * Mathf.Lerp(0.75f, 1.0f, bell));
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
                    if (!_swingSwooshPlayed && norm >= contactStart - 0.08f)
                    {
                        _swingSwooshPlayed = true;
                        _battle?.Audio?.PlaySwing(_currentHeavy || _isFinisherSwing);
                    }
                    if (!_slashArcSpawned && norm >= contactStart - 0.04f)
                    {
                        _slashArcSpawned = true;
                        SpawnHeroSlashArc();
                    }
                    // Include the trailing edge even when a long frame jumps past the active window.
                    if (norm >= contactStart && elapsed - dt < _attackDuration * contactEnd)
                    {
                        float sweepT = Mathf.InverseLerp(contactStart, contactEnd, norm);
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
                        EmitGroundStepFx(mag > 0.72f ? 4 : 2, 0.72f);
                        _battle?.Audio?.PlaySurfaceStep(DetectSurface(transform.position));
                    }
                }
            }

            // Move & plant solidly onto analytical terrain height
            Vector3 nextPos = transform.position + planarVel * dt;
            float bound = BattleTerrainHeight.ActiveHalfExtent - 3f;
            nextPos.x = Mathf.Clamp(nextPos.x, -bound, bound);
            nextPos.z = Mathf.Clamp(nextPos.z, -bound, bound);
            BattleTerrainHeight.ConstrainObstacles(ref nextPos, 0.55f);
            _battle?.ActiveSiege?.ConstrainPosition(ref nextPos, 0.55f);
            float groundY = BattleTerrainHeight.SampleHeight(nextPos.x, nextPos.z);
            Vector3 delta = new Vector3(nextPos.x - transform.position.x, groundY - transform.position.y, nextPos.z - transform.position.z);
            _cc.Move(delta);

            // Broadcast Petalwake-style hero/horse wake position & velocity for interactive grass parting
            float wakeRadius = _isMounted ? 3.6f : 2.15f;
            float wakeSpd01 = Mathf.Clamp01(planarVel.magnitude / (_isMounted ? 11.5f : 6.5f));
            Vector3 pNow = transform.position;
            Shader.SetGlobalVector("_HeroWakePos", new Vector4(pNow.x, pNow.y, pNow.z, wakeRadius));
            Shader.SetGlobalVector("_HeroWakeVel", new Vector4(planarVel.x, 0f, planarVel.z, wakeSpd01));

            _hud.SetHeroInfo(ActiveGeneralName, Hp01, Stamina01, _kills);
            _hud.SetMountedState(_isMounted, _horseVisual != null && BattleTerrainHeight.ActiveField != BattleFieldKind.Court, HorseEnergy01);
            if (!_isMounted) _battle?.Audio?.UpdateWindRush(0f);
        }

        private void SetDualBladeState(int index, bool drawn)
        {
            if (_handBlades == null || _hipBlades == null || index < 0 || index >= _handBlades.Length) return;
            if (_handBlades[index] != null) _handBlades[index].SetActive(drawn);
            if (_hipBlades[index] != null) _hipBlades[index].SetActive(!drawn);
        }

        private static string DetectSurface(Vector3 p)
        {
            if (BattleTerrainHeight.HasRiverAndBridge)
            {
                bool onBridge = Mathf.Abs(p.x - BattleTerrainHeight.BridgeCenterX) <= BattleTerrainHeight.BridgeHalfWidth + 0.2f
                             && Mathf.Abs(p.z - BattleTerrainHeight.BridgeCenterZ) <= BattleTerrainHeight.BridgeHalfLength + 0.2f;
                if (onBridge) return "planks";
                if (BattleTerrainHeight.SampleGroundHeight(p.x, p.z) < BattleTerrainHeight.WaterLevel + 0.05f && p.y < 0.08f) return "water";
                if (BattleTerrainHeight.SampleRoadDistance(p.x, p.z) <= 2.6f) return "earth";
                return "grass";
            }
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Siege && p.z > -4f) return "stone";
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Court) return "stone";
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Village || BattleTerrainHeight.ActiveField == BattleFieldKind.Ridge) return "earth";
            return Mathf.Abs(p.x) < 10f ? "earth" : "grass";
        }

        private bool EmitGroundStepFx(int count, float sizeScale)
        {
            Vector3 p = transform.position;
            bool inWater = BattleTerrainHeight.HasRiverAndBridge && BattleTerrainHeight.SampleGroundHeight(p.x, p.z) < BattleTerrainHeight.WaterLevel + 0.05f && p.y < 0.08f;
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

            var appear = ActiveAppearance;
            var ms = appear != null ? appear.ActiveMoveset : null;
            int wIdx = appear != null && appear.Current != null ? appear.Current.weaponIndex : 1;
            var wCls = appear != null ? appear.GetWeaponClass() : ModularHeroAppearance.WeaponClass.OneHandSword;
            bool isSpecialWep = wIdx is 26 or 27 or 28;
            bool isBlunt = wIdx is 6 or 25;
            bool isFastBlade = wIdx is 30 or 31;
            bool isPolearm = wCls == ModularHeroAppearance.WeaponClass.Polearm;
            bool isUnarmed = wCls == ModularHeroAppearance.WeaponClass.Unarmed;
            bool isBow = wCls == ModularHeroAppearance.WeaponClass.Bow;
            bool isHeavyWep = wCls == ModularHeroAppearance.WeaponClass.TwoHandHeavy;
            Color msCore = ms != null ? ms.slashCoreColor : new Color(1.0f, 0.98f, 0.90f, 1f);
            Color msEdge = ms != null ? ms.slashEdgeColor : new Color(0.95f, 0.65f, 0.20f, 1f);
            float msArcW = ms != null ? ms.slashArcWidth : 0.48f;

            Vector3 origin = transform.position + Vector3.up * 1.18f + _swingForward * 0.22f;

            // 1. Unarmed: luminous golden-ivory crescent & punch burst read from active WeaponMovesetDef
            if (isUnarmed)
            {
                Vector3 fistPos = transform.position + Vector3.up * 1.28f + _swingForward * 0.95f;
                fb.SpawnImpactFlash(fistPos, Color.Lerp(msEdge, Color.white, 0.35f), _currentHeavy ? 1.15f : 0.80f, 0.11f);
                fb.SpawnSlashArc(origin + Vector3.up * 0.06f, _swingForward, 0f, 10f, _currentHeavy ? 28f : -16f, attackRange * (_currentHeavy ? 0.94f : 0.78f), _currentHeavy ? 0.22f : 0.17f, msCore, msEdge, true, 2.15f, _currentHeavy ? msArcW * 1.15f : msArcW, 0.88f);
                fb.EmitDust(fistPos - Vector3.up * 0.45f, _currentHeavy ? 5 : 2, 0.62f, priority: true);
                return;
            }

            // 2. Bow / Crossbow: subtle release glint
            if (isBow)
            {
                Vector3 releasePos = transform.position + Vector3.up * 1.36f + _swingForward * 0.75f;
                fb.SpawnImpactFlash(releasePos, new Color(0.72f, 1.0f, 0.90f, 0.85f), 0.78f, 0.10f);
                return;
            }

            // 3. Mace / Warhammer: heavy 3D crescent slam arc + dust + sparks (no flat ground ring)
            if (isBlunt)
            {
                Vector3 slamPos = transform.position + _swingForward * (_currentHeavy ? 1.85f : 1.45f);
                Color bluntCol = isSpecialWep ? new Color(1.0f, 0.36f, 0.16f, 0.95f) : new Color(1.0f, 0.76f, 0.30f, 0.92f);
                fb.SpawnSlashArc(origin + Vector3.up * 0.18f, _swingForward, 0f, 18f, 70f, attackRange * (_currentHeavy ? 1.15f : 0.98f), _currentHeavy ? 0.28f : 0.21f, new Color(1f, 0.96f, 0.82f), bluntCol, true, 2.5f, 0.66f);
                fb.SpawnImpactFlash(slamPos + Vector3.up * 0.45f, bluntCol, _currentHeavy ? 1.48f : 1.06f, 0.14f);
                fb.EmitDirectionalSparks(slamPos + Vector3.up * 0.55f, _swingForward + Vector3.up * 0.38f, bluntCol, _currentHeavy ? 18 : 11, _currentHeavy ? 1.25f : 0.95f);
                fb.EmitDust(slamPos, _currentHeavy ? 8 : 4, _currentHeavy ? 1.25f : 0.92f, priority: true);
                return;
            }

            // 4. Polearm (spear / lance / halberd / naginata-yari / staff): bright narrow forward arc + piercing flash
            if (isPolearm)
            {
                Color thrustCol = isSpecialWep
                    ? new Color(1.0f, 0.32f, 0.18f, 1.0f)
                    : (wIdx == 29 ? new Color(0.95f, 0.88f, 0.70f, 0.90f) : new Color(0.76f, 0.95f, 1.0f, 0.98f));
                float reach = _currentHeavy ? attackRange * 1.18f : attackRange * 0.96f;
                Vector3 midPt = transform.position + Vector3.up * 1.24f + _swingForward * (reach * 0.52f);
                Vector3 tipPt = transform.position + Vector3.up * 1.24f + _swingForward * (reach * 0.92f);
                fb.SpawnSlashArc(origin, _swingForward, 0f, 8f, -20f, reach * 0.92f, _currentHeavy ? 0.22f : 0.18f, Color.white, thrustCol, true, 2.25f, 0.38f);
                fb.SpawnImpactFlash(midPt, thrustCol, _currentHeavy ? 1.12f : 0.78f, 0.10f);
                fb.SpawnImpactFlash(tipPt, Color.Lerp(thrustCol, Color.white, 0.55f), _currentHeavy ? 1.42f : 1.02f, 0.13f);
                fb.EmitDirectionalSparks(midPt, _swingForward, thrustCol, _currentHeavy ? 18 : 12, _currentHeavy ? 1.38f : 1.15f);
                return;
            }

            // 5. Bladed weapons (reads base colors & arcWidth from active WeaponMovesetDef)
            Color core = msCore;
            Color edge = msEdge;
            float baseRadius;
            float arcWidth = msArcW;
            float dur;
            float hdr;

            if (isSpecialWep)
            {
                core = new Color(1.0f, 0.92f, 0.74f, 1f);
                edge = new Color(0.98f, 0.16f, 0.10f, 1f);
                baseRadius = attackRange * (_currentHeavy ? 1.24f : 1.08f);
                arcWidth = isHeavyWep ? Mathf.Max(msArcW, 0.72f) : Mathf.Max(msArcW, 0.52f);
                dur = _currentHeavy ? 0.30f : 0.24f;
                hdr = 2.85f;
            }
            else if (isFastBlade)
            {
                core = new Color(0.92f, 1.0f, 1.0f, 1f);
                edge = new Color(0.28f, 0.86f, 0.94f, 1f);
                baseRadius = attackRange * 0.78f;
                arcWidth = msArcW * 0.72f;
                dur = _currentHeavy ? 0.18f : 0.14f;
                hdr = 2.25f;
            }
            else if (isHeavyWep)
            {
                if (_currentHeavy) edge = new Color(1.0f, 0.24f, 0.06f, 1f);
                baseRadius = attackRange * (_currentHeavy ? 1.22f : 1.08f);
                dur = _currentHeavy ? 0.30f : (_isFinisherSwing ? 0.26f : 0.22f);
                hdr = _currentHeavy ? 2.75f : 2.25f;
                if (_currentHeavy)
                {
                    Vector3 slamPt = transform.position + _swingForward * 1.9f;
                    fb.EmitDust(slamPt, 7, 1.18f, priority: true);
                }
            }
            else
            {
                baseRadius = attackRange * (_currentHeavy ? 1.04f : 0.88f);
                dur = _currentHeavy ? 0.24f : (_isFinisherSwing ? 0.21f : 0.18f);
                hdr = _currentHeavy ? 2.40f : 1.95f;
            }

            if (_currentAttackClip == "heavy")
            {
                fb.SpawnSlashArc(origin + Vector3.up * 0.25f, _swingForward, 0f, 14f, 76f, baseRadius * 1.04f, dur, core, edge, true, hdr, arcWidth * 1.04f);
                fb.SpawnSlashArc(origin - Vector3.up * 0.18f, _swingForward, 0f, 4f, -10f, baseRadius * 0.98f, dur * 1.08f, core, edge, true, hdr * 0.85f, arcWidth * 1.08f);
            }
            else if (_currentAttackClip == "left")
            {
                fb.SpawnSlashArc(origin, _swingForward, 0f, 6f, 22f, baseRadius, dur, core, edge, false, hdr, arcWidth);
            }
            else if (_currentAttackClip == "up")
            {
                fb.SpawnSlashArc(origin + Vector3.up * 0.10f, _swingForward, 0f, 10f, -52f, baseRadius, dur, core, edge, true, hdr, arcWidth * 0.96f);
            }
            else if (_currentAttackClip == "down")
            {
                fb.SpawnSlashArc(origin + Vector3.up * 0.22f, _swingForward, 0f, 12f, 78f, baseRadius * 1.05f, dur, core, edge, true, hdr, arcWidth * 1.04f);
            }
            else
            {
                fb.SpawnSlashArc(origin, _swingForward, 0f, 5f, -14f, baseRadius, dur, core, edge, true, hdr, arcWidth);
            }
        }

        private void StepMeleeSweep(float sweepT)
        {
            if (_battle == null) return;
            bool isBig = _currentHeavy || _isFinisherSwing;
            float dmg = _currentHeavy ? _stats.HeavyDmg : (_isFinisherSwing ? _stats.LightDmg * 1.38f : _stats.LightDmg);
            float mountRange = _isMounted ? 0.72f : 0f;
            float range = (_currentHeavy ? attackRange * 1.30f : attackRange) + mountRange;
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

            // Heavy/finisher impact dust slam (3D crescent arc replaces flat ground white ring)
            if (isBig && !_swingShockwaveSpawned && sweepT >= 0.42f)
            {
                _swingShockwaveSpawned = true;
                Vector3 slamPt = transform.position + _swingForward * 1.25f;
                _battle.Feedback?.EmitDust(slamPt, _currentHeavy ? 14 : 9, _currentHeavy ? 1.40f : 1.15f);
            }

            // Virtual blade sweeps sequentially across the arc for crisp "slice-through-the-line" hit order
            float easedSweep = Mathf.SmoothStep(0f, 1f, sweepT);
            int newHits = 0;
            bool newKill = false;
            bool newBlocked = false;
            bool newGuardBreak = false;
            bool newShieldBlock = false;
            ArmorTier lastHitArmor = ArmorTier.Armor;
            var sweepAppear = ActiveAppearance;
            int sweepWepIdx = sweepAppear != null && sweepAppear.Current != null ? sweepAppear.Current.weaponIndex : 1;
            ItemTier heroWepTier = ModularGearCatalog.GetWeapon(sweepWepIdx).Tier;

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
                float momentum = _isMounted ? Mathf.InverseLerp(5f, MountKinematics.TopSpeed, _mount.Speed)
                    * Mathf.Clamp01(.45f + Vector3.Dot(transform.forward, dirN)) : 0f;
                float finalDmg = dmg * variance * (1f + .32f * momentum);
                float knockMult = _currentHeavy ? 1.95f : (_isFinisherSwing ? 1.55f : 0.95f);
                knockMult *= 1f + .5f * momentum;
                float jitterAmt = _currentHeavy ? 0.12f : (_isFinisherSwing ? 0.095f : 0.062f);
                Vector3 knockDir = (dirN * 0.72f + new Vector3(tangentDir.x, 0f, tangentDir.z) * 0.28f).normalized;
                bool killed = s.TakeHit(knockDir, finalDmg, fromHero: true, knockMult: knockMult, hitAnim: hitAnim, jitterAmt: jitterAmt, attackerWeaponTier: heroWepTier, isHeavy: _currentHeavy);
                BlockResult blk = s.LastBlockResult;
                float enemyStop = killed ? 0.055f : (blk == BlockResult.GuardBreak ? 0.055f : (blk == BlockResult.Blocked ? 0.036f : (isBig ? 0.048f : 0.040f)));
                s.TriggerLocalHitStop(enemyStop);
                if (killed)
                {
                    _kills++;
                    newKill = true;
                    _battle.Feedback?.EmitDust(s.transform.position, 8, 1.15f);
                }
                if (blk == BlockResult.GuardBreak) newGuardBreak = true;
                else if (blk == BlockResult.Blocked)
                {
                    newBlocked = true;
                    if (s.ShieldTier > 0) newShieldBlock = true;
                }
                newHits++;
                lastHitArmor = s.Armor;
                if (blk != BlockResult.Blocked) IncrementCombo();

                Vector3 hitPt = Vector3.Lerp(transform.position + Vector3.up * 1.18f, s.transform.position + Vector3.up * (s.IsBoss ? 1.45f : 1.18f), 0.78f);
                var hitAppear = ActiveAppearance;
                int hitW = hitAppear != null && hitAppear.Current != null ? hitAppear.Current.weaponIndex : 1;
                var hitCls = hitAppear != null ? hitAppear.GetWeaponClass() : ModularHeroAppearance.WeaponClass.OneHandSword;
                Color sparkCol = blk == BlockResult.GuardBreak
                    ? new Color(1.0f, 0.36f, 0.12f)
                    : (blk == BlockResult.Blocked
                        ? new Color(1.0f, 0.94f, 0.68f)
                        : (hitW is 26 or 27 or 28
                            ? new Color(1.0f, 0.28f, 0.14f)
                            : (hitCls == ModularHeroAppearance.WeaponClass.Polearm || hitW is 30 or 31
                                ? new Color(0.62f, 0.94f, 1.0f)
                                : (hitCls == ModularHeroAppearance.WeaponClass.Unarmed
                                    ? new Color(0.92f, 0.94f, 0.98f)
                                    : (isBig ? new Color(1f, 0.64f, 0.18f) : new Color(1f, 0.86f, 0.42f))))));
                if (hitCls == ModularHeroAppearance.WeaponClass.Unarmed && blk == BlockResult.None)
                {
                    _battle.Feedback?.EmitDust(hitPt - Vector3.up * 0.25f, killed ? 6 : 3, 0.72f, priority: true);
                }
                else
                {
                    int sparkCount = blk == BlockResult.GuardBreak ? 26 : (blk == BlockResult.Blocked ? 18 : (killed ? 22 : (isBig ? 18 : 12)));
                    _battle.Feedback?.EmitDirectionalSparks(hitPt, hitCls == ModularHeroAppearance.WeaponClass.Polearm ? _swingForward : tangentDir, sparkCol, sparkCount, (isBig || blk == BlockResult.GuardBreak) ? 1.28f : 1.0f);
                }
                if (_swingHitSet.Count <= 3 || s.IsBoss || blk == BlockResult.GuardBreak)
                    _battle.Feedback?.SpawnImpactFlash(hitPt, new Color(sparkCol.r, sparkCol.g, sparkCol.b, blk == BlockResult.Blocked ? 0.72f : 0.90f), blk == BlockResult.GuardBreak ? 1.15f : (killed ? 0.98f : (isBig ? 0.84f : 0.62f)), 0.12f);

                // The combo counter still counts every hit, even in a crowd.
                if (_swingHitSet.Count > 5 && !s.IsBoss) continue;
                Vector3 numPos = s.transform.position + Vector3.up * (s.IsBoss ? 2.35f : 1.95f);
                float shownDmg = blk == BlockResult.Blocked ? finalDmg * (s.ShieldTier > 0 ? 0.25f : 0.45f) : (blk == BlockResult.GuardBreak ? finalDmg * 0.85f : finalDmg);
                string numTxt = blk == BlockResult.GuardBreak
                    ? $"{Mathf.RoundToInt(shownDmg)} 破!"
                    : (blk == BlockResult.Blocked ? $"{Mathf.RoundToInt(shownDmg)} 挡" : $"{Mathf.RoundToInt(finalDmg)}{(isBig ? "!" : "")}");
                Color numCol = blk == BlockResult.GuardBreak
                    ? new Color(1f, 0.44f, 0.16f)
                    : (blk == BlockResult.Blocked ? new Color(0.76f, 0.88f, 1.0f) : (killed ? new Color(1f, 0.48f, 0.20f) : (isBig ? new Color(1f, 0.88f, 0.28f) : new Color(1f, 0.96f, 0.86f))));
                _battle.Feedback?.SpawnDamageNumber(numPos, numTxt, numCol, (killed || blk == BlockResult.GuardBreak) ? 1.25f : (isBig ? 1.14f : 1.0f));
            }

            if (newHits > 0)
            {
                // Strictly ONE compound hit sound per hero swing regardless of how many enemies are struck
                if (!_swingHitSoundPlayed)
                {
                    _swingHitSoundPlayed = true;
                    if (newGuardBreak)
                    {
                        _battle.Audio?.PlayFracture();
                        _battle.Audio?.PlayMaterialHit(lastHitArmor, true, true);
                    }
                    else if (newBlocked && !newKill && newHits == 1)
                    {
                        _battle.Audio?.PlayMaterialHit(lastHitArmor, true, newShieldBlock);
                    }
                    else
                    {
                        _battle.Audio?.PlayHit(isBig || newHits >= 2, newKill);
                        _battle.Audio?.PlayMaterialHit(lastHitArmor, false, false);
                    }
                }
                AddTrauma((newKill || newGuardBreak) ? 0.42f : (isBig ? 0.34f : (newBlocked ? 0.18f : 0.22f)));
                Vector3 flatTan = new Vector3(tangentDir.x, 0f, tangentDir.z);
                _camKick = Vector3.ClampMagnitude(_camKick + flatTan * (isBig ? 0.16f : 0.08f) + _swingForward * (isBig ? 0.09f : 0.04f), 0.28f);
                _camRoll = Mathf.Clamp(_camRoll + rollSign * (isBig ? 1.25f : 0.55f), -2.0f, 2.0f);
                if (isBig || newKill || newGuardBreak) _fovKick = Mathf.Min(_fovKick, (newKill || newGuardBreak) ? -2.8f : -2.1f);

                int tier = (newKill || newGuardBreak) ? 3 : (isBig ? 2 : 1);
                if (tier > _swingHitStopTier)
                {
                    _swingHitStopTier = tier;
                    // Strictly local Animator.speed hit-stop (0.040s..0.055s) — NEVER modifies global Time.timeScale
                    float stopDur = tier == 3 ? 0.055f : (tier == 2 ? 0.048f : 0.040f);
                    TriggerLocalHitStop(stopDur);
                    if (tier >= 2)
                        _battle.Feedback?.TriggerChromaticPulse(tier == 3 ? 0.20f : 0.14f, 0.14f);
                }
            }
        }

        private void SetActiveAnimSpeed(float spd)
        {
            if (_animators == null || _activeGeneral >= _animators.Length) return;
            if (_animators[_activeGeneral] != null) _animators[_activeGeneral].speed = spd;
        }

        private string MountedGait()
        {
            float speed = Mathf.Abs(_mount.Speed);
            if (ActiveAppearance) return WarHorseVisual.RiderGait(speed);
            return "ride_legs";
        }

        private void PlayAnim(string stateName, float fadeTime, bool forceRestart)
        {
            if (_animators == null || _activeGeneral >= _animators.Length) return;
            Animator anim = _animators[_activeGeneral];
            if (anim == null || anim.runtimeAnimatorController == null) return;

            var appearance = ActiveAppearance;
            if (!appearance && _isMounted && stateName.StartsWith("ride_") && !anim.HasState(0, Animator.StringToHash(stateName)))
                stateName = "ride_legs";
            if (appearance)
            {
                appearance.SetRider(_isMounted);
                string request = stateName;
                stateName = appearance.ResolveMotion(anim, stateName);
                if (_isMounted && stateName != "fall" && anim.GetLayerIndex(HeroMotion.RiderLayer) >= 0)
                {
                    bool attack = HeroMotion.OneShot(stateName);
                    bool guard = request == "guard_up";
                    appearance.RiderArms(attack || guard ? stateName : null,
                        attack && _attackTimer > 0 ? _riderAttackSpeed : 1f, forceRestart);
                    stateName = MountedGait();
                    forceRestart = false;
                    fadeTime = .14f;
                }
            }

            int hash = appearance ? ModularHeroAppearance.MotionHash(anim, 0, stateName) : Animator.StringToHash(stateName);
            if (!anim.HasState(0, hash))
            {
                if (anim.HasState(0, Animator.StringToHash("idle"))) { stateName = "idle"; hash = Animator.StringToHash("idle"); }
                else return;
            }
            if (!forceRestart && _currentAnimState == stateName) return;

            _currentAnimState = stateName;
            anim.CrossFadeInFixedTime(hash, fadeTime, 0, 0f);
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
            _crowdFraming = 0f;
            _followPosition = targetPos;
            _cam.transform.position = targetPos;
            _cam.transform.LookAt(pivot + camRot * Vector3.forward * 4.5f);
            _cam.fieldOfView = BaseCameraFov;
        }

        private void LateUpdate()
        {
            _gallop = Mathf.Lerp(_gallop, Mathf.InverseLerp(4f, MountKinematics.TopSpeed, MountSpeed),
                1f - Mathf.Exp(-6f * Time.deltaTime));
            SeatRider();
            if (_cam == null || ExternalCameraOverride) return;
            float udt = Time.unscaledDeltaTime;

            float pressure = _battle != null && _battle.Crowd != null ? _battle.Crowd.CombatPressure : 0f;
            float response = pressure > _crowdFraming ? 4.5f : 1.8f;
            _crowdFraming = Mathf.Lerp(_crowdFraming, pressure, 1f - Mathf.Exp(-response * udt));
            float lift = _crowdFraming * Mathf.Clamp01((44f - _pitch) / 18f);
            Quaternion camRot = Quaternion.Euler(_pitch + 6.5f * lift, _yaw, 0f);
            float mountH = _isMounted ? 0.80f : 0f;
            float mountD = (_isMounted ? 1.65f : 0f) + .48f * _gallop;
            Vector3 pivot = transform.position + Vector3.up * (cameraHeight + mountH + 0.14f * lift);
            Vector3 desiredPos = pivot - camRot * Vector3.forward * (cameraDistance + mountD + 0.85f * _crowdFraming)
                               + camRot * Vector3.right * (0.55f - 0.32f * _crowdFraming);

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
            // Never feed a previous frame's shake into the follow integrator.
            _followPosition = Vector3.Lerp(_followPosition, targetPos, followT);
            _cam.transform.position = _followPosition + shakeOffset + _camKick;
            _cam.transform.LookAt(pivot + camRot * Vector3.forward * 4.5f + shakeOffset * 0.45f + _camKick * 0.65f);
            if (Mathf.Abs(_camRoll) > 0.01f)
                _cam.transform.rotation *= Quaternion.Euler(0f, 0f, _camRoll);

            if (_isMounted) _cam.transform.rotation *= Quaternion.Euler(0f, 0f, Mathf.Clamp(_mount.Bank * 7f, -2f, 2f) * _gallop);
            float travelFov = BaseCameraFov + 5f * _gallop;
            if (Mathf.Abs(_fovKick) > 0.01f)
            {
                _fovKick = Mathf.Lerp(_fovKick, 0f, 1f - Mathf.Exp(-10f * udt));
                _cam.fieldOfView = travelFov + _fovKick;
            }
            else if (Mathf.Abs(_cam.fieldOfView - travelFov) > 0.05f)
            {
                _cam.fieldOfView = travelFov;
            }
            if (_battle != null && _battle.Feedback != null)
                _battle.Feedback.UpdateUnitBars(_battle.AllSoldiers, transform);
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
    public sealed partial class BattleSoldier : MonoBehaviour
    {
        private static readonly int IdSoldierData = Shader.PropertyToID("_SoldierData");

        public bool IsAlly;
        public bool IsAlive = true;
        public float Hp = 105f;

        public float MaxHp { get; private set; } = 105f;
        public SoldierRole Role { get; private set; } = SoldierRole.Infantry;
        public TroopKind SourceTroopKind { get; set; } = TroopKind.Infantry;
        public Branch TroopBranch => CampaignCatalog.Units[(int)SourceTroopKind].Branch;
        public ArmorTier Armor { get; private set; } = ArmorTier.Hide;
        public bool IsRepresentativeBoss { get; set; }
        public bool IsElite { get; private set; }
        public ArmyOrder CurrentOrder => _order;
        private float _unitSpeedMult = 1f;
        private float _unitRangeMult = 1f;
        private float _customDamage;
        private float _customRange;
        private int Loadout => TroopKit.Kit(SourceTroopKind);
        private UnitDef Profile => CampaignCatalog.Units[(int)SourceTroopKind];
        private float BowRange => (_customRange > 1f ? _customRange : (Profile.Reach >= 6f ? Profile.Reach : 22.5f)) * _unitRangeMult;
        private Quaternion _formationHoldFacing = Quaternion.identity;
        private bool _hasCustomFormation;
        private MountKinematics _aiMount;
        private WarHorseVisual _aiHorse;
        private Transform _mountedPelvis;
        private bool _aiHorseVisible;
        public bool IsMounted => _aiMount != null && _aiHorse != null && _aiHorseVisible;

        public void AttachMount(GameObject horsePrefab, Color? saddleColor = null, EquipMountDef mountDef = null, int horseArmorTier = 0)
        {
            if (horsePrefab == null || _aiHorse != null) return;
            GameObject h = Instantiate(horsePrefab, transform);
            h.name = horsePrefab.name.Contains("Synty") ? "SoldierHorse_Synty" : "SoldierHorse";
            h.transform.localPosition = Vector3.zero;
            h.transform.localRotation = Quaternion.identity;
            MarchHorse.Apply(h, TroopKit.Horse(SourceTroopKind), TroopKit.Armor(SourceTroopKind));
            _aiHorse = h.AddComponent<WarHorseVisual>();
            _aiHorse.Init(saddleColor, crowdMount: true);
            if (mountDef != null)
                _aiHorse.ApplyMountAppearance(mountDef, horseArmorTier, saddleColor);
            _mountedPelvis = WarHorseVisual.FindRiderHips(_anim);
            if (!_visualRoot || !_mountedPelvis || !_mountedPelvis.IsChildOf(_visualRoot.transform))
                _mountedPelvis = null;
            float impact = 1f;
            if (mountDef != null)
            {
                var ha = EquipmentCatalog.FindHorseArmor(horseArmorTier);
                impact = Mathf.Clamp((mountDef.ChargeMass + ha.ChargeMass) * 0.62f, 0.8f, 2.6f);
            }
            _aiMount = new MountKinematics { Yaw = transform.eulerAngles.y * Mathf.Deg2Rad, Impact = impact };
            _aiHorseVisible = true;
            if (_visualRoot != null && _mountedPelvis != null)
                _aiHorse.BindRider(_visualRoot.transform, _mountedPelvis);
            PlayState("ride_legs", .1f, true);
            if (_visualRoot != null) _visualRoot.transform.localPosition = _visualBaseLocalPos + Vector3.up * 0.96f;
        }

        public void AlignMountedVisual()
        {
            if (IsUsingBat || !_mountedPelvis || !IsMounted || !IsAlive) return;
            _aiHorse.AlignRider(_visualRoot.transform, _mountedPelvis);
        }

        public void Dismount()
        {
            _aiHorseVisible = false;
            _mountedPelvis = null;
            if (IsAlive) PlayState("idle", .12f, true);
            if (_aiHorse != null)
            {
                _aiHorse.ClearRider();
                _aiHorse.gameObject.SetActive(false);
            }
            if (_aiMount != null) _aiMount.Reset(true);
            if (_visualRoot != null) _visualRoot.transform.localPosition = _visualBaseLocalPos;
        }

        public void SetCavalrySlot(bool hasSlot, Vector3 slot, bool launch)
        {
            if (_aiMount == null) return;
            _aiMount.HasFormationSlot = hasSlot;
            _aiMount.FormationSlot = slot;
            _aiMount.Launch = launch;
        }

        public void SetCustomFormation(Vector3 followOffset, Vector3 worldAnchor, bool useWorldAnchor, Quaternion facing)
        {
            _hasCustomFormation = true;
            _formationHoldFacing = facing;
            if (useWorldAnchor)
            {
                _homePos = worldAnchor;
            }
            else
            {
                _followOffset = followOffset;
            }
        }

        public ItemTier WeaponTier { get; private set; } = ItemTier.T2;
        public ItemTier ShieldTier { get; private set; }
        public BlockResult LastBlockResult { get; private set; }
        private float _guardPoise = 100f;
        private float _guardRegenDelay;
        private float _guardBrokenTimer;
        private float _guardHitAnimTimer;
        private int _knockdownPhase; // 0=none, 1=fall, 2=ground, 3=standup
        private float _knockdownTimer;

        public void ApplyUnitProfile(TroopKind kind, float hpBonus, float rangeMult, float speedMult, Color? factionColor = null)
        {
            SourceTroopKind = kind;
            _motionKit = TroopKit.Kit(kind);
            UnitDef def = CampaignCatalog.Units[(int)kind];
            if (!IsBoss) DisplayName = def.Name;
            Armor = def.Armor;
            var rec = EquipmentCatalog.GetOfficialRecipe(kind);
            WeaponTier = EquipmentCatalog.FindWeapon(rec.WeaponId).Tier;
            ShieldTier = rec.ShieldId != "none" ? EquipmentCatalog.FindShield(rec.ShieldId).Tier : (ItemTier)0;
            float basePace = def.Branch == Branch.Cavalry ? 224f : 115f;
            _unitSpeedMult = Mathf.Clamp(speedMult * def.Speed / basePace, .5f, 1.85f);
            _unitRangeMult = Mathf.Clamp(rangeMult, 0.7f, 1.6f);
            if (!IsBoss)
            {
                float scaledHp = Mathf.Max(48f, def.Hp * 2.15f + hpBonus);
                MaxHp = scaledHp;
                Hp = scaledHp;
                IsElite = def.Heavy || kind == TroopKind.Vanguard || kind == TroopKind.Ranger || kind == TroopKind.Scout || kind == TroopKind.Tiger || kind == TroopKind.Sentinel;
            }
            if (factionColor.HasValue) TeamColor = factionColor.Value;
            ConfigureModularAttachments();
            if (!IsBoss) RestoreTroopMotion();
        }

        private float _customDefense;

        public void ApplyCustomTroop(CustomTroopDef def)
        {
            if (def == null) return;
            def.EnsureEquipDefaults();
            var b = def.SyncFromEquipment(updateLook: false);
            def.Clamp();
            DisplayName = def.name;
            MaxHp = b.FinalHp;
            Hp = b.FinalHp;
            _unitSpeedMult = b.FinalSpeedMult;
            _customDamage = b.FinalDamage;
            _customDefense = b.FinalDefense;
            Armor = b.ArmorTier;
            WeaponTier = ModularGearCatalog.GetWeapon(def.weaponIndex).Tier;
            ShieldTier = ModularHeroAppearance.CanPairShield(def.weaponIndex) && def.shieldIndex > 0
                ? ModularGearCatalog.GetShield(def.shieldIndex).Tier
                : (ItemTier)0;
            if (b.Branch == Branch.Archer || b.Role == TacticalRole.SkirmishCavalry) _customRange = b.FinalRange;
            IsElite = b.Heavy;
            if (def.colorIndex > 0)
            {
                TeamColor = def.Tint;
                ArmorColor = def.Tint;
            }
            ConfigureModularAttachments();
        }
        public bool IsBoss => Role == SoldierRole.Boss;
        public string DisplayName { get; private set; } = "";
        public float Hp01 => MaxHp > 0f ? Mathf.Clamp01(Hp / MaxHp) : 0f;

        public bool IsUsingBat { get; private set; }
        public SoldierBatArchetype BatArchetype { get; private set; } = SoldierBatArchetype.SwordShield;
        public string CurrentAnimState => IsMounted && IsAlive ? "ride_legs" : _currentState;
        public float AnimStateTime { get; private set; }
        public float AnimSpeed { get; private set; } = 1f;
        public int FaceIndex { get; private set; }
        public float TintVariation { get; private set; } = 1f;
        public float HitFlash01 => _flashing ? Mathf.Clamp01(_flashTimer / 0.07f) : 0f;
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
        private Vector3 _followOffset;
        private float _bridgeLane;
        private float _senseTimer;
        private BattleSoldier _enemy;
        private Vector3 _knockVel;
        private Vector3 _lastVelocity;
        private float _hoofDustTimer;
        private float _wedgeSteerTimer;
        private Vector2 _cachedWedgeSteer;
        private static readonly List<BattleSoldier> s_chargeCandidates = new(24);
        public Vector3 Velocity => IsMounted && _aiMount != null ? _aiMount.Velocity : _lastVelocity;
        private float _attackCooldown;
        private float _actionLockTimer;
        private float _deathTimer;
        private bool _launchingDeath;
        private float _deathVelY;
        private float _deathAirY;
        private float _deathTumbleSpeed;
        private float _deathTumbleAngle;
        private Vector3 _deathTumbleAxis = Vector3.right;
        private float _deathFadeTimer;
        private bool _deathFading;
        private float _localHitStopTimer;
        private float _savedAnimSpeed = 1f;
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
        private bool _pendingArrowTargetHero;
        private BattleSoldier _pendingArrowTargetSoldier;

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
            _motionKit = role == SoldierRole.Archer ? 2 : role == SoldierRole.Spearman ? 1 : 0;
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
            _naturalPace = AnimSpeed;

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
            AnimStateTime = startPhase * (8f / 24f) / AnimSpeed;
            if (_anim != null && _anim.runtimeAnimatorController != null)
            {
                RestoreTroopMotion();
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
            if (useBat && _anim != null && _anim.isHuman) return; // Humanoid soldiers never swap to Generic BAT mesh
            IsUsingBat = useBat;
            _visualRoot.SetActive(!useBat);
            if (_aiHorse != null && _aiMount != null && IsAlive)
            {
                _aiHorse.gameObject.SetActive(_aiHorseVisible);
                if (_aiHorse.TryGetComponent<MarchHorse>(out var kit) && kit.barding)
                    kit.barding.enabled = !useBat;
            }
            if (!useBat)
            {
                ApplyShaderProperties(HitFlash01);
                if (_anim != null && _anim.runtimeAnimatorController != null)
                {
                    RestoreTroopMotion();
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

        public void SetFormationSlot(int slot)
        {
            int column = slot % 8;
            _followOffset = new Vector3((column - 3.5f) * 1.55f, 0f, -3.2f - (slot / 8) * 1.7f);
            _bridgeLane = Mathf.Clamp((column - 3.5f) * 0.8f, -2.48f, 2.48f);
        }

        public void SetOrder(ArmyOrder order)
        {
            _order = order;
            if (order == ArmyOrder.Hold && !_hasCustomFormation) _homePos = transform.position;
            if (order != ArmyOrder.Hold) _hasCustomFormation = false;
            _senseTimer = (_seed * 7 % 13) * 0.01f;
            _enemy = null;
        }

        private BattleSoldier SenseEnemy(float dt)
        {
            _senseTimer -= dt;
            if (_senseTimer > 0f && (_enemy == null || _enemy.IsAlive)) return _enemy;

            // Stagger long-range scans (scale interval when crowds grow very large for smooth mobile FPS).
            int totalUnits = _battle != null ? _battle.AllSoldiers.Count : 0;
            float crowdScale = totalUnits > 220 ? Mathf.Clamp(totalUnits / 200f, 1f, 3.2f) : 1f;
            _senseTimer = (0.115f + (_seed % 7) * 0.011f) * crowdScale;
            float range = (Role == SoldierRole.Archer ? Mathf.Max(28f, BowRange) : (IsBoss ? 34f : 24f));
            if (IsAlly && _order == ArmyOrder.Charge) range = BattleTerrainHeight.ActiveWorldSize * 1.5f;
            _enemy = _battle?.Crowd?.FindOpponent(transform.position, IsAlly, range);
            return _enemy;
        }

        public void TriggerLocalHitStop(float duration)
        {
            if (IsBoss && duration < 0.04f) return;
            float clamped = Mathf.Clamp(duration, 0.04f, 0.055f);
            if (_localHitStopTimer <= 0f)
            {
                _savedAnimSpeed = Mathf.Max(0.25f, AnimSpeed);
                if (_anim != null && !IsUsingBat) _anim.speed = 0.02f;
            }
            _localHitStopTimer = Mathf.Max(_localHitStopTimer, clamped);
        }

        public bool TakeHit(Vector3 dir, float dmg, bool fromHero = false, float knockMult = 1f, string hitAnim = "hit_right", float jitterAmt = 0.06f, ItemTier attackerWeaponTier = ItemTier.T2, bool isHeavy = false)
        {
            LastBlockResult = BlockResult.None;
            if (!IsAlive) return false;
            Vector3 flatDir = new Vector3(dir.x, 0f, dir.z);
            Vector3 knockDirN = flatDir.sqrMagnitude > 0.0001f ? flatDir.normalized : -transform.forward;

            // --- Frontal Block, Shield Poise & Weapon-vs-Shield Tier Guard Break ---
            if (!IsMounted && _guardBrokenTimer <= 0f && _knockdownPhase == 0 && !_pendingAttack && !_pendingArrow)
            {
                bool canShieldBlock = _movesetKind == WeaponMovesetKind.OneHandShield && _currentState is "idle" or "walk" or "charge" or "guard_up" or "guard_hit";
                bool canParry = _movesetKind is WeaponMovesetKind.TwoHandHeavy or WeaponMovesetKind.Polearm && _currentState is "idle" or "guard_up" or "guard_hit";
                bool frontal = Vector3.Dot(transform.forward, -knockDirN) >= 0.35f;
                if (frontal && (canShieldBlock || canParry))
                {
                    int defTier = canShieldBlock ? Mathf.Max(1, (int)ShieldTier) : Mathf.Max(1, (int)WeaponTier);
                    int tierDelta = (int)attackerWeaponTier - defTier;
                    float poiseCost;
                    if (tierDelta >= 2 || (isHeavy && tierDelta >= 1))
                        poiseCost = 999f; // Instant guard break from high-tier dominance or heavy+tier advantage!
                    else if (isHeavy)
                        poiseCost = tierDelta < 0 ? 45f : 65f;
                    else if (tierDelta >= 1)
                        poiseCost = 42f;
                    else if (tierDelta == 0)
                        poiseCost = 22f;
                    else
                        poiseCost = 12f;

                    _guardPoise -= poiseCost;
                    _guardRegenDelay = 2.2f;

                    if (_guardPoise <= 0f)
                    {
                        LastBlockResult = BlockResult.GuardBreak;
                        _guardPoise = 0f;
                        _guardBrokenTimer = 1.25f;
                        _guardHitAnimTimer = 0f;
                        dmg *= 0.85f;
                        knockMult *= 1.15f;
                    }
                    else
                    {
                        LastBlockResult = BlockResult.Blocked;
                        dmg *= canShieldBlock ? 0.25f : 0.45f;
                        if (_customDefense > 0f) dmg *= 100f / (100f + _customDefense);
                        Hp -= dmg;
                        if (Hp > 0f)
                        {
                            _knockVel = knockDirN * (7.4f * (IsBoss ? 0.20f : 0.45f) * knockMult);
                            _guardHitAnimTimer = 0.22f;
                            _actionLockTimer = Mathf.Max(_actionLockTimer, 0.16f);
                            if (fromHero) _hero?.ReleaseAttackSlot(this);
                            PlayState("guard_hit", 0.04f, true);
                            return false;
                        }
                    }
                }
            }

            if (_customDefense > 0f) dmg *= 100f / (100f + _customDefense);
            Hp -= dmg;
            bool lethal = Hp <= 0f;
            float knockScale = (IsBoss ? 0.24f : 1.0f) * knockMult * (lethal ? 1.35f : 1.0f);
            _knockVel = knockDirN * (7.4f * knockScale);
            TriggerHitFlash();
            if (!IsUsingBat && _visualRoot != null && jitterAmt > 0.005f)
            {
                _jitterTimer = 0.09f;
                _jitterAmp = jitterAmt * (IsBoss ? 0.65f : 1.0f) * (lethal ? 1.2f : 1.0f);
                _jitterDir = Vector3.Cross(Vector3.up, knockDirN);
            }

            if (lethal)
            {
                IsAlive = false;
                _pendingAttack = false;
                _pendingArrow = false;
                _knockdownPhase = 0;
                _hero?.ReleaseAttackSlot(this);
                if (_bossTrail != null) _bossTrail.emitting = false;
                if (IsBoss)
                {
                    _deathTimer = 3.6f;
                    PlayState("fall", 0.06f, true);
                    _battle?.NotifyBossDefeated(this);
                }
                else if (isHeavy || knockMult >= 1.45f)
                {
                    // Heavy/finisher/mounted-charge kills keep the punchy parabolic launch + tumble
                    _launchingDeath = true;
                    _deathFading = false;
                    _deathAirY = 0.04f;
                    _deathVelY = Random.Range(4.8f, 6.6f) * Mathf.Clamp(knockMult, 0.85f, 1.35f);
                    _knockVel = knockDirN * (Random.Range(6.8f, 9.6f) * Mathf.Clamp(knockMult, 0.85f, 1.40f));
                    _deathTumbleAxis = transform.InverseTransformDirection(Vector3.Cross(Vector3.up, knockDirN)).normalized;
                    if (_deathTumbleAxis.sqrMagnitude < 0.01f) _deathTumbleAxis = Vector3.right;
                    _deathTumbleSpeed = Random.Range(440f, 620f);
                    _deathTumbleAngle = 0f;
                    _deathFadeTimer = 0.72f;
                    _deathTimer = 2.6f;
                    PlayState("hit_down", 0.03f, true);
                }
                else
                {
                    // Standard kills diversify across all 6 Kevin Iglesias CombatDeath01~06 animations!
                    string[] deaths = { "fall", "fall_2", "fall_3", "fall_4", "fall_5", "fall_6" };
                    string chosen = deaths[Mathf.Abs(_seed + Mathf.RoundToInt(Time.time * 13f)) % deaths.Length];
                    _launchingDeath = false;
                    _deathFading = false;
                    _knockVel = knockDirN * Random.Range(2.4f, 4.0f);
                    _deathTimer = 2.6f;
                    PlayState(chosen, 0.06f, true);
                }
                Dismount();
                return true;
            }

            if (!IsBoss)
            {
                if (fromHero)
                {
                    _pendingAttack = false;
                    _pendingArrow = false;
                    _hero?.ReleaseAttackSlot(this);
                }
                // Guard-break by heavy attack or unblocked heavy strike triggers 3-stage Knockdown01 recovery!
                bool shouldKnockdown = !IsMounted && _knockdownPhase == 0
                    && ((LastBlockResult == BlockResult.GuardBreak && isHeavy)
                        || (LastBlockResult == BlockResult.None && isHeavy && fromHero));
                if (shouldKnockdown)
                {
                    _knockdownPhase = 1;
                    _knockdownTimer = 0.65f;
                    _actionLockTimer = 2.4f;
                    PlayState("knockdown_fall", 0.05f, true);
                }
                else if (LastBlockResult == BlockResult.GuardBreak)
                {
                    _actionLockTimer = Mathf.Max(_actionLockTimer, 1.25f);
                    PlayState("stun", 0.05f, true);
                }
                else
                {
                    _actionLockTimer = Mathf.Max(_actionLockTimer, fromHero ? (0.30f * Mathf.Clamp(knockMult, 0.9f, 1.45f)) : 0.18f);
                    PlayState(string.IsNullOrEmpty(hitAnim) ? "hit_right" : hitAnim, 0.05f, true);
                }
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
            _flashTimer = 0.07f;
            _flashing = true;
            if (!IsUsingBat) ApplyShaderProperties(1f);
        }

        private WeaponMovesetKind _movesetKind = WeaponMovesetKind.OneHandBlade;

        public void ApplyWeaponMoveset(WeaponMovesetKind kind)
        {
            _movesetKind = kind;
            if (kind == WeaponMovesetKind.OneHandShield && ShieldTier == 0) ShieldTier = ItemTier.T2;
            if (_anim == null || !_anim.isHuman) return;
            var lib = WeaponMovesetLibrary.Load();
            var def = lib != null ? lib.Get(kind) : null;
            if (def != null && def.overrideController != null)
            {
                AnimatorHotSwap.Swap(_anim, def.overrideController);
            }
            SyncUpperBodyAdvanceLayer(_currentState, 0f);
        }

        public void ApplyFactionTint(bool isAlly)
        {
            if (_usesSoldierShader || _renderers == null || _mpb == null) return;
            Color tint = isAlly ? new Color(0.76f, 0.98f, 0.94f, 1f) : new Color(1.0f, 0.72f, 0.68f, 1f);
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_origColors[i] == null) continue;
                for (int m = 0; m < _origColors[i].Length; m++)
                    _origColors[i][m] = Color.Lerp(_origColors[i][m], tint, 0.48f);
            }
            ApplyShaderProperties(HitFlash01);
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

            // Fallback for multi-material URP/Lit boss/specialist prefabs: pure-white emission flash
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null || r is TrailRenderer || _origColors[i] == null) continue;
                for (int m = 0; m < _origColors[i].Length; m++)
                {
                    if (flash01 > 0.01f)
                    {
                        _mpb.Clear();
                        Color bright = Color.Lerp(_origColors[i][m], Color.white, flash01 * 0.85f);
                        _mpb.SetColor("_BaseColor", bright);
                        _mpb.SetColor("_EmissionColor", Color.white * (flash01 * 2.4f));
                        r.SetPropertyBlock(_mpb, m);
                    }
                    else
                    {
                        _mpb.Clear();
                        _mpb.SetColor("_BaseColor", _origColors[i][m]);
                        r.SetPropertyBlock(_mpb, m);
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
                    _flashTimer = 0f;
                    _flashing = false;
                    if (!IsUsingBat) ApplyShaderProperties(0f);
                }
                else if (!IsUsingBat)
                {
                    ApplyShaderProperties(HitFlash01);
                }
            }

            // Local Animator.speed hit-stop (decayed in unscaled time, independent of global Time.timeScale)
            float dt = Time.deltaTime;
            bool frozenByHitStop = false;
            if (_localHitStopTimer > 0f)
            {
                _localHitStopTimer -= Time.unscaledDeltaTime;
                if (_localHitStopTimer <= 0f)
                {
                    _localHitStopTimer = 0f;
                    if (_anim != null && !IsUsingBat) _anim.speed = _savedAnimSpeed;
                }
                else
                {
                    frozenByHitStop = true;
                    if (_anim != null && !IsUsingBat) _anim.speed = 0.02f;
                }
            }

            // High-frequency unscaled-time hit jitter so struck enemies visibly rattle during hit-stop!
            if (_jitterTimer > 0f && _visualRoot != null && !_launchingDeath && !_deathFading)
            {
                _jitterTimer -= Time.unscaledDeltaTime;
                if (_jitterTimer <= 0f || IsUsingBat)
                {
                    _jitterTimer = 0f;
                    _visualRoot.transform.localPosition = _visualBaseLocalPos + (IsMounted ? Vector3.up * .96f : Vector3.zero);
                }
                else
                {
                    float fade = _jitterTimer / 0.09f;
                    float wave = Mathf.Sin(Time.unscaledTime * 120f + _seed * 2.1f);
                    Vector3 worldOff = _jitterDir * (wave * _jitterAmp * fade);
                    _visualRoot.transform.localPosition = _visualBaseLocalPos + (IsMounted ? Vector3.up * .96f : Vector3.zero) + transform.InverseTransformVector(worldOff);
                }
            }

            if (!frozenByHitStop) AnimStateTime += dt;
            if (_riderSwingTime > 0) _riderSwingTime -= dt;
            if (!IsAlive)
            {
                if (_launchingDeath)
                {
                    _deathVelY -= 18.5f * dt;
                    _deathAirY += _deathVelY * dt;
                    _deathTumbleAngle += _deathTumbleSpeed * dt;
                    if (_knockVel.sqrMagnitude > 0.02f)
                    {
                        MoveAndGround(transform.position + _knockVel * dt);
                        _knockVel *= Mathf.Exp(-1.6f * dt);
                    }
                    if (_visualRoot != null)
                    {
                        _visualRoot.transform.localPosition = _visualBaseLocalPos + Vector3.up * Mathf.Max(0f, _deathAirY);
                        _visualRoot.transform.localRotation = Quaternion.AngleAxis(_deathTumbleAngle, _deathTumbleAxis);
                    }
                    if (_deathAirY <= 0f)
                    {
                        _deathAirY = 0f;
                        _launchingDeath = false;
                        _deathFading = true;
                        _knockVel *= 0.30f;
                    }
                    return;
                }

                if (_deathFading)
                {
                    _deathFadeTimer -= dt;
                    if (_knockVel.sqrMagnitude > 0.02f)
                    {
                        MoveAndGround(transform.position + _knockVel * dt);
                        _knockVel *= Mathf.Exp(-10.5f * dt);
                    }
                    float sink01 = 1f - Mathf.Clamp01(_deathFadeTimer / 0.72f);
                    if (_visualRoot != null)
                    {
                        _visualRoot.transform.localPosition = _visualBaseLocalPos + Vector3.down * (sink01 * 0.95f);
                        float sc = Mathf.Lerp(1f, 0.72f, sink01);
                        _visualRoot.transform.localScale = Vector3.one * sc;
                    }
                    if (_deathFadeTimer <= 0f)
                    {
                        gameObject.SetActive(false);
                    }
                    return;
                }

                _deathTimer -= dt;
                if (_knockVel.sqrMagnitude > 0.05f)
                {
                    MoveAndGround(transform.position + _knockVel * dt);
                    _knockVel *= Mathf.Exp(-8.5f * dt);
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
                _knockVel *= Mathf.Exp(-10.5f * dt);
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

            if (_guardRegenDelay > 0f) _guardRegenDelay -= dt;
            else if (_guardPoise < 100f && _guardBrokenTimer <= 0f)
                _guardPoise = Mathf.Min(100f, _guardPoise + 24f * dt);

            if (_guardBrokenTimer > 0f)
            {
                _guardBrokenTimer -= dt;
                if (_guardBrokenTimer <= 0f && _guardPoise <= 0f) _guardPoise = 60f;
            }
            if (_guardHitAnimTimer > 0f) _guardHitAnimTimer -= dt;

            // 3-stage Knockdown01 recovery: Fall -> Ground -> StandUp
            if (_knockdownPhase > 0)
            {
                _knockdownTimer -= dt;
                if (_knockdownTimer <= 0f)
                {
                    if (_knockdownPhase == 1)
                    {
                        _knockdownPhase = 2;
                        _knockdownTimer = 0.72f;
                        PlayState("knockdown_ground", 0.08f, true);
                    }
                    else if (_knockdownPhase == 2)
                    {
                        _knockdownPhase = 3;
                        _knockdownTimer = 0.95f;
                        PlayState("knockdown_standup", 0.08f, true);
                    }
                    else
                    {
                        _knockdownPhase = 0;
                        _actionLockTimer = 0f;
                        PlayState("idle", 0.14f, true);
                    }
                }
                return;
            }

            if (_attackCooldown > 0f) _attackCooldown -= dt;
            if (_actionLockTimer > 0f)
            {
                _actionLockTimer -= dt;
                if (_actionLockTimer <= 0f && _bossTrail != null) _bossTrail.emitting = false;
                return;
            }

            BattleSoldier enemy = SenseEnemy(dt);
            Transform combatTarget = enemy != null ? enemy.transform : null;
            bool targetingHero = false;

            if (!IsAlly && _hero != null && _hero.IsAlive)
            {
                float heroDistSq = (_hero.transform.position - transform.position).sqrMagnitude;
                float enemyDistSq = enemy != null ? (enemy.transform.position - transform.position).sqrMagnitude : float.MaxValue;
                float heroAggro = Role == SoldierRole.Archer ? BowRange : (IsBoss ? 28f : 18f);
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
                int kit = Loadout;
                bool mobile = kit == 6 && IsMounted;
                float minimum = kit == 7 ? 9f : mobile ? 3f : 6.5f;
                if (mobile && dist > .05f && dist < BowRange && _order == ArmyOrder.Charge)
                {
                    Vector3 forward = toTarget.normalized;
                    Vector3 flank = Vector3.Cross(Vector3.up,forward) * ((_seed & 1) == 0 ? 1 : -1);
                    Vector3 path = (flank + forward * Mathf.Clamp((dist - BowRange * .7f) / 5f,-2f,1f)).normalized;
                    MoveAndGround(transform.position + path * (6.4f * dt));
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(path), 7f * dt);
                    _aiHorse.UpdatePose(6.4f,0,0,false);
                    if (_attackCooldown > 0f || dist < minimum) { PlayState("charge",.12f,false); return; }
                }
                if (dist >= minimum && dist <= BowRange && _attackCooldown <= 0f)
                {
                    if (dist > 0.05f) transform.rotation = Quaternion.LookRotation(toTarget / dist);
                    _pendingArrow = true;
                    _pendingWindup = kit == 7 ? 1.65f : kit == 3 ? .62f : mobile ? .42f : .72f;
                    _pendingArrowPos = combatTarget.position + Vector3.up * 0.1f;
                    _pendingArrowTargetHero = targetingHero;
                    _pendingArrowTargetSoldier = enemy;
                    _actionLockTimer = _pendingWindup + .2f;
                    _attackCooldown = Profile.Reach >= 6f ? Profile.Interval * 1.65f : Random.Range(1.9f, 2.7f);
                    if (IsMounted) _aiHorse.UpdatePose(0,0,0,false);
                    PlayState("bow_draw", 0.08f, true);
                    if (SourceTroopKind == TroopKind.Catapult || kit == 7)
                        _battle?.Feedback?.SpawnTelegraphRing(_pendingArrowPos, SourceTroopKind == TroopKind.Catapult ? 3.6f : 2.4f, _pendingWindup + (SourceTroopKind == TroopKind.Catapult ? 1.85f : 0f), new Color(1f, 0.28f, 0.14f, 0.92f));
                    return;
                }
                if (kit == 7 && dist <= BowRange) { PlayState("idle",.12f,false); return; }
                if (dist < 7.0f)
                {
                    Vector3 away = dist > 0.05f ? -toTarget / dist : Vector3.forward;
                    Vector3 sep = ComputeSeparation();
                    Vector3 moveDir = (away + sep * 0.5f).normalized;
                    MoveAndGround(transform.position + moveDir * (3.6f * dt));
                    if (IsMounted) _aiHorse.UpdatePose(3.6f,0,0,false);
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 8f * dt);
                    PlayState("charge", 0.12f, false);
                    return;
                }
                if (dist <= BowRange * .93f)
                {
                    if (IsMounted) _aiHorse.UpdatePose(0,0,0,false);
                    if (dist > 0.05f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 8f * dt);
                    PlayState("guard_up", 0.14f, false);
                    return;
                }
            }

            Vector3 desiredPos = _homePos;
            bool sprinting = false;

            SiegeController siege = _battle != null ? _battle.ActiveSiege : null;
            if (IsAlly || (_order == ArmyOrder.Hold && _battle?.Tactical?.IsLabBattle == true))
            {
                if (_order == ArmyOrder.Charge)
                {
                    if (siege != null && (combatTarget == null || (combatTarget.position - transform.position).sqrMagnitude > 11f * 11f))
                    {
                        desiredPos = siege.GetObjectiveFor(this, _homePos, _bridgeLane);
                        sprinting = true;
                    }
                    else if (combatTarget != null)
                    {
                        desiredPos = combatTarget.position;
                        sprinting = true;
                    }
                }
                else if (_order == ArmyOrder.Follow && _hero != null && _hero.IsAlive)
                {
                    Vector3 slot = _hero.transform.position + _battle.FormationFacing * _followOffset;
                    if (Mathf.Abs(_hero.transform.position.x) < BattleTerrainHeight.BridgeHalfWidth &&
                        Mathf.Abs(slot.z - BattleTerrainHeight.BridgeCenterZ) < BattleTerrainHeight.BridgeHalfLength)
                        slot.x = _bridgeLane;
                    if (combatTarget != null && (combatTarget.position - slot).sqrMagnitude < 6.5f * 6.5f)
                    {
                        desiredPos = combatTarget.position;
                        sprinting = true;
                    }
                    else
                    {
                        desiredPos = slot;
                    }
                }
                else
                {
                    if (combatTarget != null && (combatTarget.position - _homePos).sqrMagnitude < 4.5f * 4.5f)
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
                if (siege != null)
                {
                    Vector3 obj = siege.GetObjectiveFor(this, _homePos, _bridgeLane);
                    if (combatTarget != null && (combatTarget.position - obj).sqrMagnitude < 10.5f * 10.5f && siege.IsSegmentClear(transform.position, combatTarget.position, 0.5f))
                    {
                        desiredPos = combatTarget.position;
                        sprinting = Role != SoldierRole.Archer;
                    }
                    else
                    {
                        desiredPos = obj;
                        sprinting = (obj - transform.position).sqrMagnitude > 6f * 6f;
                    }
                }
                else if (combatTarget != null)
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

            // TotalWarSimulator-inspired ESCAPING/Breakthrough rule:
            // Charging cavalry NEVER stop dead at 3.1m melee range to duel — they MUST execute RunAiCharge pass-through!
            bool cavalryBreakthrough = IsMounted && _order == ArmyOrder.Charge && _aiMount != null;
            if (!cavalryBreakthrough && Role != SoldierRole.Archer && combatTarget != null && (!IsAlly || sprinting))
            {
                Vector3 toTarget = combatTarget.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                float meleeRange = Loadout == 4 ? Profile.Reach : SourceTroopKind == TroopKind.Lancer ? 3.1f : IsBoss ? 2.65f : (Role == SoldierRole.Spearman ? 2.85f : 2.15f);
                if (!targetingHero || IsBoss) _hero?.ReleaseAttackSlot(this);
                if (dist <= meleeRange)
                {
                    if (dist > 0.05f)
                    {
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 11f * dt);
                    }
                    // Cap simultaneous enemy attackers targeting the hero to 3 so the player isn't dogpiled
                    bool canClaimHero = !targetingHero || IsBoss || _hero == null || _hero.TryClaimAttackSlot(this);
                    if (!canClaimHero)
                    {
                        // Circle patiently along outer perimeter ring around hero
                        Vector3 radial = dist > 0.05f ? (-toTarget / dist) : -transform.forward;
                        Vector3 tangent = Vector3.Cross(Vector3.up, radial) * ((_seed & 1) == 0 ? 1f : -1f);
                        float ringPush = dist < 2.65f ? 1.0f : -0.4f;
                        Vector3 orbitDir = (tangent * 0.8f + radial * ringPush + ComputeSeparation() * 0.5f).normalized;
                        MoveAndGround(transform.position + orbitDir * (2.6f * dt));
                        PlayState("walk", 0.14f, false);
                        return;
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
                            string swing = MeleeMotion();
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

            // Open-field AI cavalry cycle-charge kinematics (drops cleanly to waypoint logic on bridges/siege)
            if (IsMounted && _aiMount != null)
            {
                float hNow = BattleTerrainHeight.SampleGroundHeight(transform.position.x, transform.position.z);
                Vector3 mf = _aiMount.Forward;
                float hAhead = BattleTerrainHeight.SampleGroundHeight(transform.position.x + mf.x * 1.4f, transform.position.z + mf.z * 1.4f);
                _aiMount.Tick(dt, (hAhead - hNow) / 1.4f);
                // Predictive timeToCollision lateral wedge steering ONLY against friendly cavalry ahead
                // (ported from unity-movement-ai CollisionAvoidance.cs so rear ranks fan out instead of spinning/piling up!)
                Vector2 wedgeSteer = ComputeFriendlyCavalryWedgeSteer(mf, dt);
                Vector3 cPos = transform.position;
                bool wantSwing = false;
                bool handled = _order == ArmyOrder.Charge && _aiMount.RunAiCharge(
                    ref cPos, desiredPos, combatTarget != null, 5.2f * _unitSpeedMult,
                    wedgeSteer, (hAhead - hNow) / 1.4f, (_seed % 2 == 0) ? 1f : -1f,
                    dt, _unitSpeedMult, out wantSwing);
                if (handled)
                {
                    MoveAndGround(cPos);
                    transform.rotation = Quaternion.Euler(0f, _aiMount.Yaw * Mathf.Rad2Deg, 0f);
                    _aiHorse.UpdatePose(_aiMount.Speed, _aiMount.Bank, _aiMount.Lean, false);
                    PlayState("ride_legs", 0.14f, false);

                    // Throttled & distance-culled hoof dust trail during high-speed cavalry charge
                    if (_aiMount.Speed > 8.5f && _battle?.Feedback != null)
                    {
                        _hoofDustTimer -= dt;
                        if (_hoofDustTimer <= 0f)
                        {
                            _hoofDustTimer = 0.48f + (_seed % 5) * 0.06f;
                            if (_battle.Feedback.IsNearCamera(transform.position, 42f))
                                _battle.Feedback.EmitDust(transform.position - mf * 0.9f, 1, 0.78f);
                        }
                    }

                    // Multi-target sweeping cavalry pass-through impact: query 3x3 spatial grid (d <= 2.15m < CellSize 2.2m)
                    if (_aiMount.Speed > 5.5f && _aiMount.ChargeCooldown <= 0f && _battle != null)
                    {
                        Vector3 rVel = _aiMount.Velocity;
                        bool anyChargeHit = false;
                        if (!IsAlly && _hero != null && _hero.IsAlive && (_hero.transform.position - transform.position).sqrMagnitude <= 2.45f * 2.45f)
                        {
                            ChargeImpactResult hcr = MountKinematics.ResolveChargeContact(
                                _aiMount, IsElite, _hero.IsMounted, false, false, 1,
                                transform.position, rVel, _hero.transform.position, Vector3.zero, _hero.transform.forward, _hero.HeroArmor,
                                applyCooldown: false);
                            if (hcr.Hit)
                            {
                                anyChargeHit = true;
                                _hero.TakeDamage(transform.position, Mathf.Min(hcr.Damage, 26f), isProjectile: false, attacker: this);
                                _battle.Feedback?.EmitDust(_hero.transform.position, 6, 1.20f, priority: true);
                                _battle.Audio?.PlayBackgroundClashAt(_hero.transform.position);
                            }
                        }
                        List<BattleSoldier> candidates;
                        if (_battle.Crowd != null)
                        {
                            _battle.Crowd.CollectNearbyEnemies(transform.position, IsAlly, 2.2f, s_chargeCandidates);
                            candidates = s_chargeCandidates;
                        }
                        else
                        {
                            candidates = _battle.AllSoldiers;
                        }
                        int neighborCount = Mathf.Max(1, Mathf.Min(6, candidates.Count));
                        int hitCount = 0;
                        for (int si = 0; si < candidates.Count && hitCount < 3; si++)
                        {
                            BattleSoldier s = candidates[si];
                            if (s == null || !s.IsAlive || s.IsAlly == IsAlly) continue;
                            if ((s.transform.position - transform.position).sqrMagnitude > 2.2f * 2.2f) continue;
                            bool braced = s.Role == SoldierRole.Spearman && s.CurrentOrder == ArmyOrder.Hold;
                            ChargeImpactResult cr = MountKinematics.ResolveChargeContact(
                                _aiMount, IsElite, s.IsMounted, s.IsElite, braced, neighborCount,
                                transform.position, rVel, s.transform.position, s.Velocity, s.transform.forward, s.Armor,
                                applyCooldown: false);
                            if (cr.Hit)
                            {
                                anyChargeHit = true;
                                hitCount++;
                                float hitDmg = cr.Damage * (Loadout is 4 or 5 ? 1.30f : 1.05f);
                                float kMult = s.IsMounted ? 1.45f : 2.85f;
                                // V-shaped bow-wave knockback: part infantry left & right like a ship cutting water!
                                Vector3 mRight = new(mf.z, 0f, -mf.x);
                                float sideSign = Vector3.Dot(s.transform.position - transform.position, mRight) >= 0f ? 1f : -1f;
                                Vector3 plowDir = (mf * 0.72f + mRight * (sideSign * 0.69f)).normalized;
                                s.TakeHit(plowDir, hitDmg, false, kMult, "hit_down", 0.14f, attackerWeaponTier: WeaponTier, isHeavy: true);
                                if (_battle.Feedback != null && _battle.Feedback.IsNearCamera(s.transform.position, 55f))
                                {
                                    _battle.Feedback.EmitDust(s.transform.position, 3, 1.15f);
                                    _battle.Feedback.EmitSparks((transform.position + s.transform.position) * 0.5f + Vector3.up * 1.1f, new Color(1f, 0.85f, 0.45f), 3);
                                }
                                _battle.Audio?.PlayMaterialHitAt(s.Armor, false, false, s.transform.position);
                                if (cr.Unseat && !IsBoss && IsMounted)
                                {
                                    Dismount();
                                    break;
                                }
                            }
                        }
                        if (anyChargeHit) _aiMount.CommitChargeCooldown(0.12f);
                    }

                    if (IsMounted && wantSwing && _attackCooldown <= 0f && combatTarget != null)
                    {
                        _attackCooldown = 1.0f;
                        _pendingAttack = true;
                        _pendingWindup = 0.22f;
                        _pendingTargetHero = targetingHero;
                        _pendingTargetSoldier = enemy;
                        _bossAttackCount++;
                        _riderSwingTime = .46f;
                        PlayState(MeleeMotion(), 0.06f, true);
                    }
                    return;
                }
            }

            if (BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField)
            {
                desiredPos = BattleTerrainHeight.BridgeWaypoint(transform.position, desiredPos, _bridgeLane);
            }
            else
            {
                if (BattleTerrainHeight.HasRiverAndBridge)
                    desiredPos = BattleTerrainHeight.BridgeWaypoint(transform.position, desiredPos, _bridgeLane);
                if (siege != null)
                    desiredPos = siege.GetWaypoint(transform.position, desiredPos, _bridgeLane, 0.55f);
                desiredPos = BattleTerrainHeight.WaypointAroundObstacles(transform.position, desiredPos, 0.55f);
            }
            Vector3 toDest = desiredPos - transform.position;
            toDest.y = 0f;
            float destDist = toDest.magnitude;
            float arrival = _currentState == "idle" ? 0.62f : 0.26f;
            if (destDist > arrival)
            {
                Vector3 dir = toDest / destDist;
                Vector3 sep = ComputeSeparation();
                Vector3 moveDir = Vector3.ClampMagnitude(dir * Mathf.Min(1f, destDist) + sep * 0.95f, 1f);
                if (moveDir.sqrMagnitude < 0.035f)
                {
                    if (IsMounted) _aiHorse.UpdatePose(0,0,0,false);
                    PlayState("idle", 0.14f, false);
                    return;
                }
                float speed = (sprinting ? (IsBoss ? 4.85f : 4.35f) : 3.05f) * _unitSpeedMult;
                MoveAndGround(transform.position + moveDir * Mathf.Min(speed * dt, destDist));
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 8f * dt);
                if (IsMounted) _aiHorse.UpdatePose(speed * moveDir.magnitude, 0, 0, false);
                PlayState(sprinting && moveDir.sqrMagnitude > 0.5f ? "charge" : "walk", 0.12f, false);
            }
            else
            {
                if (IsMounted) _aiHorse.UpdatePose(0, 0, 0, false);
                Quaternion targetRot = _hasCustomFormation ? _formationHoldFacing : Quaternion.LookRotation(IsAlly ? Vector3.forward : Vector3.back);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 5f * dt);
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

            float reach = SourceTroopKind == TroopKind.Lancer ? 3.5f : IsBoss ? 2.95f : (Role == SoldierRole.Spearman ? 3.15f : 2.45f);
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
                    float dmg = _customDamage > 0f ? _customDamage : (IsBoss ? Random.Range(28f, 38f) : Random.Range(14f, 22f));
                    if (_customDamage <= 0f && Loadout is 4 or 5) dmg *= Profile.Damage / 13f;
                    if (IsMounted && (SourceTroopKind == TroopKind.Lancer || TroopKit.Armor(SourceTroopKind) == 2))
                        dmg *= 1f + .55f * Mathf.Clamp01(_aiMount.Speed / MountKinematics.TopSpeed);
                    _pendingTargetSoldier.TakeHit(transform.forward, dmg, attackerWeaponTier: WeaponTier, isHeavy: _pendingIsSlam);
                    _battle.EmitSparks((transform.position + _pendingTargetSoldier.transform.position) * 0.5f + Vector3.up * 1.15f, new Color(1f, 0.85f, 0.45f), 6);
                    _battle.Audio?.PlayBackgroundClashAt(transform.position);
                }
            }
        }

        private void ResolvePendingArrow()
        {
            if (!IsAlive || _battle == null) return;
            Vector3 start = transform.position + Vector3.up * 1.42f + transform.forward * 0.35f;
            bool stone = SourceTroopKind == TroopKind.Catapult;
            bool isCrossbow = Loadout is 3 or 7;
            bool isMountedArcher = Loadout == 6 && IsMounted;

            Vector3 aimPos = _pendingArrowPos;
            Vector3 targetVel = Vector3.zero;
            if (_pendingArrowTargetHero && _hero != null && _hero.IsAlive)
            {
                aimPos = _hero.transform.position + Vector3.up * 0.9f;
                if (_hero.IsMounted) targetVel = _hero.transform.forward * _hero.MountSpeed;
            }
            else if (_pendingArrowTargetSoldier != null && _pendingArrowTargetSoldier.IsAlive)
            {
                aimPos = _pendingArrowTargetSoldier.transform.position + Vector3.up * 0.9f;
                targetVel = _pendingArrowTargetSoldier.Velocity;
            }
            _pendingArrowTargetHero = false;
            _pendingArrowTargetSoldier = null;

            float baseDist = Vector3.Distance(start, aimPos);
            bool flatShot = !stone && (baseDist <= 28f || isCrossbow || isMountedArcher);
            float speed = stone ? 20f : (isCrossbow ? 48f : (flatShot ? 40f : 28f));
            float gravity = stone ? 19.5f : (flatShot ? 8.5f : 19.5f);
            float flight = stone ? 1.85f : Mathf.Clamp(baseDist / speed, 0.18f, 1.35f);

            // Lead moving targets at release time (clamped so distant cavalry don't send arrows off-map)
            Vector3 lead = Vector3.ClampMagnitude(new Vector3(targetVel.x, 0f, targetVel.z) * flight, 14f);
            Vector3 predicted = aimPos + lead;
            if (baseDist > 1f)
            {
                Vector3 toAim = predicted - start;
                toAim.y = 0f;
                if (toAim.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toAim.normalized);
            }

            int count = _wave >= 3 ? 2 : 1;
            float dmg = _customDamage > 0f ? _customDamage : (Profile.Reach >= 6f ? Profile.Damage * (isCrossbow ? 1.5f : 1.25f) : 11f + _wave * 1.5f);
            float spread = flatShot ? 0.45f : 1.05f;
            for (int i = 0; i < count; i++)
            {
                Vector3 scatter = i == 0 && !stone
                    ? new Vector3(Random.Range(-spread * 0.5f, spread * 0.5f), 0f, Random.Range(-spread * 0.5f, spread * 0.5f))
                    : new Vector3(Random.Range(-spread, spread), 0f, Random.Range(-spread, spread));
                _battle.FireArrow(start, predicted + scatter, flight, dmg, IsAlly, new Color(1f, 0.42f, 0.18f), Loadout == 7 ? 2 : Loadout == 3 ? 1 : 0, stone, gravity);
            }
            _battle.Audio?.PlayArrowTwangAt(start);
        }

        /// <summary>
        /// Predictive timeToCollision lateral wedge steering against friendly mounted riders ahead
        /// (adapted from unity-movement-ai CollisionAvoidance.cs). Never avoids enemy infantry so
        /// charging cavalry plow cleanly straight through while rear ranks fan out into a wedge!
        /// </summary>
        private Vector2 ComputeFriendlyCavalryWedgeSteer(Vector3 fwd, float dt)
        {
            if (_battle == null || _aiMount == null || _battle.Crowd == null) return Vector2.zero;
            _wedgeSteerTimer -= dt;
            if (_wedgeSteerTimer <= 0f)
            {
                _wedgeSteerTimer = 0.08f + (_seed % 4) * 0.012f;
                _cachedWedgeSteer = _battle.Crowd.ComputeFriendlyCavalryWedgeSteer(this, transform.position, _aiMount.Velocity, fwd, _seed);
            }
            return _cachedWedgeSteer;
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
            float bound = BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField ? 72f : BattleTerrainHeight.ActiveHalfExtent - 3f;
            pos.x = Mathf.Clamp(pos.x, -bound, bound);
            pos.z = Mathf.Clamp(pos.z, -bound, bound);
            if (BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField)
            {
                ResolveStaticObstacles(ref pos);
            }
            else
            {
                BattleTerrainHeight.ConstrainObstacles(ref pos, 0.55f);
                _battle?.ActiveSiege?.ConstrainPosition(ref pos, 0.55f);
            }
            // Enforce soft anti-burial floor around living hero so enemies never stack on top of the player model
            if (IsAlive && !IsAlly && _hero != null && _hero.IsAlive)
            {
                Vector3 hp = _hero.transform.position;
                float dx = pos.x - hp.x;
                float dz = pos.z - hp.z;
                float minHeroR = IsBoss ? 1.55f : 1.32f;
                float sq = dx * dx + dz * dz;
                if (sq < minHeroR * minHeroR)
                {
                    if (sq < 0.0001f) { pos.x = hp.x + minHeroR; }
                    else
                    {
                        float inv = minHeroR / Mathf.Sqrt(sq);
                        pos.x = hp.x + dx * inv;
                        pos.z = hp.z + dz * inv;
                    }
                }
            }
            pos.y = BattleTerrainHeight.SampleHeight(pos.x, pos.z);
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
            {
                Vector3 v = (pos - transform.position) / dt;
                v.y = 0f;
                _lastVelocity = Vector3.ClampMagnitude(v, 22f);
            }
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
            if (!force && (_currentState == stateName || (_riderSwingTime > 0 && IsMounted))) return;
            if (force && stateName is "fall" or "hit_right" or "hit_left" or "hit_up" or "hit_down") _riderSwingTime = 0;
            _currentState = stateName;
            AnimStateTime = 0f;
            AnimSpeed = MotionRate(stateName);
            if (IsUsingBat || !_anim || !_anim.isActiveAndEnabled || !_anim.runtimeAnimatorController) return;
            _anim.speed = AnimSpeed;
            _anim.CrossFadeInFixedTime(TroopMotionHash(), fade, 0, 0f);
            SyncUpperBodyAdvanceLayer(stateName, fade);
        }
    }
}

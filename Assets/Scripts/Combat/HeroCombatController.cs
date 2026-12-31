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
        private float _progHpBonus;
        private float _progMeleeMult = 1f;
        private float _progBowMult = 1f;
        private float _progFootMult = 1f;
        private float _progHorseMult = 1f;
        private float _progChargeMult = 1f;
        private float _progStaminaRegenMult = 1f;
        private float _progDamageReduce;
        private float _armoryDamageMult = 1f;
        private float _armoryDamageReduce;
        private ArmorTier _heroArmor = ArmorTier.Hide;
        private float _posture = 96f;
        private float _maxPosture = 96f;
        private readonly MountKinematics _mount = new();
        private WarHorseVisual _horseVisual;
        private bool _isMounted;
        private bool _heroIsOnWall;
        private bool _heroIsOnRamp;
        private float _mountedStairTipCooldown;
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
        private bool _firingBolt;
        private BattleSoldier _aimedSoldier;
        private ModularWeaponStat _attackWeapon;
        private int EquippedWeapon => ActiveAppearance?.Current?.weaponIndex ?? 1;
        private bool VolleyEquipped => ActiveAppearance ? EquippedWeapon is 19 or 20 : _stats.HeavyIsVolley;
        private bool Thrust => _currentAttackClip == "spear_thrust";
        private float ReleasePoint => _firingBolt ? .36f : .56f;
        private bool CanChain => _attackTimer <= 0f ||
            _attackTimer <= _attackDuration * (_currentIsVolley ? (_firingBolt ? .12f : .23f) : _currentHeavy ? .26f : .38f);

        private void UpdateAttackHint()
        {
            _hud?.SetAttackSubtitle(VolleyEquipped ? (EquippedWeapon == 20 ? "蓄力穿甲" : "蓄力齐射")
                : ActiveAppearance && ActiveAppearance.GetWeaponClass() == ModularHeroAppearance.WeaponClass.Polearm
                    ? "蓄力破阵" : "蓄力重劈");
        }
        private string _currentAttackClip = "right";
        private bool _slashArcSpawned;
        internal float SlashPhase { get; private set; }
        private bool _swingSwooshPlayed;
        private StrikeKind _swingKind;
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

        internal Vector3 ChestPoint => _isMounted && _hips
            ? _hips.position + Vector3.up * .31f
            : transform.position + Vector3.up * (_isMounted ? 1.95f : 1.18f);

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
        public bool AiControlled { get; private set; }
        public bool IsMounted => _isMounted;
        public bool IsOnWall => _heroIsOnWall;
        public bool IsOnRamp => _heroIsOnRamp;
        public float HorseEnergy01 => _mount.Energy / 100f;
        public float MountSpeed => _isMounted ? _mount.Speed : 0f;

        private BattleSoldier _aiTarget;
        private float _aiSenseTimer;
        private float _aiAttackCooldown;
        private float _aiGuardTimer;

        public void SetAiControl(bool active)
        {
            if (AiControlled == active) return;
            AiControlled = active;
            _aiTarget = null;
            _aiSenseTimer = 0f;
            _aiAttackCooldown = 0f;
            _aiGuardTimer = 0f;
        }

        public void SetMountVisual(WarHorseVisual visual)
        {
            _horseVisual = visual;
            if (_horseVisual != null) _horseVisual.gameObject.SetActive(_isMounted);
        }

        public bool ToggleMount(bool silent = false)
        {
            if (!IsAlive || _horseVisual == null || _attackTimer > 0f || _staggerTimer > 0f) return false;
            if (BattleTerrainHeight.ActiveField == BattleFieldKind.Court) return false;
            if (!_isMounted && (_heroIsOnWall || _heroIsOnRamp))
            {
                if (!silent) _hud?.ShowBanner("城墙上无法上马", 1.1f);
                return false;
            }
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

        public void ApplyProgression(CampaignState state)
        {
            var b = HeroProgressionSystem.ComputeBonuses(state);
            _progHpBonus = b.MaxHpBonus;
            _progMeleeMult = b.MeleeDamageMult;
            _progBowMult = b.BowDamageMult;
            _progFootMult = b.FootSpeedMult;
            _progHorseMult = b.HorseSpeedMult;
            _progChargeMult = b.ChargeDamageMult;
            _progStaminaRegenMult = b.StaminaRegenMult;
            _progDamageReduce = b.DamageReduction;

            _maxHp = _stats.MaxHp + _outfitHpBonus + _progHpBonus;
            _hp = _maxHp;
            moveSpeed = _stats.MoveSpeed * _outfitMoveMult * _progFootMult;
            _outfitHorseMult = (_outfit.saddle == GearId.Saddle ? 1.15f : 1f) * Stable.Speed(state) * _progHorseMult;
            _mount.Impact = Stable.Impact(state) * _progChargeMult;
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
            _armoryDamageMult = 1f;
            _armoryDamageReduce = 0f;

            // Apply equipped Campaign 3D Weapon / Shield / Armor combat stats
            if (!string.IsNullOrEmpty(outfit.weaponId))
            {
                var wDef = EquipmentCatalog.FindWeapon(outfit.weaponId);
                _armoryDamageMult = Mathf.Clamp(0.92f + (wDef.Damage - 9f) * 0.022f, 0.90f, 1.75f);
            }
            if (!string.IsNullOrEmpty(outfit.shieldId) && outfit.shieldId != "none")
            {
                bool twoHand = !string.IsNullOrEmpty(outfit.weaponId) && EquipmentCatalog.FindWeapon(outfit.weaponId).TwoHanded;
                if (!twoHand)
                {
                    var sDef = EquipmentCatalog.FindShield(outfit.shieldId);
                    _outfitHpBonus += sDef.HpBonus * 0.65f;
                    _armoryDamageReduce += Mathf.Clamp(sDef.Defense * 0.004f, 0f, 0.14f);
                }
            }
            if (!string.IsNullOrEmpty(outfit.armorId))
            {
                var aDef = EquipmentCatalog.FindArmor(outfit.armorId);
                _outfitHpBonus += aDef.HpBonus * 0.70f;
                _armoryDamageReduce += Mathf.Clamp(aDef.Defense * 0.0045f, 0f, 0.24f);
                if (aDef.MaterialTier > _heroArmor) _heroArmor = aDef.MaterialTier;
                if (aDef.Heavy && outfit.armor != GearId.Scale) _outfitMoveMult *= 0.94f;
            }
            _armoryDamageReduce = Mathf.Clamp(_armoryDamageReduce, 0f, 0.34f);

            ArmorDef ad = CampaignCatalog.Armors[(int)_heroArmor];
            _maxPosture = ad.PostureCapacity;
            _posture = _maxPosture;
            _maxHp = _stats.MaxHp + _outfitHpBonus + _progHpBonus;
            _hp = _maxHp;
            moveSpeed = _stats.MoveSpeed * _outfitMoveMult * _progFootMult;

            // Link equipped Armor & Boots directly to 3D modular hero appearance!
            if (_generalModels != null && _activeGeneral >= 0 && _activeGeneral < _generalModels.Length && _generalModels[_activeGeneral] != null)
            {
                var appear = _generalModels[_activeGeneral].GetComponent<ModularHeroAppearance>();
                if (appear != null)
                {
                    var recipe = ModularHeroRecipe.Load();
                    LabGearVisualMap.ApplyCombatKitToRecipe(recipe, outfit);
                    appear.Apply(recipe);
                    UpdateAttackHint();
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
                if (!ActiveAppearance && data.colorIndex > 0)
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
            _maxHp = _stats.MaxHp + _outfitHpBonus + _progHpBonus;
            _hp = IsAlive ? Mathf.Max(1f, _maxHp * hpRatio) : 0f;
            moveSpeed = _stats.MoveSpeed * _outfitMoveMult * _progFootMult;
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
            UpdateAttackHint();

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
            _heroIsOnWall = false;
            _heroIsOnRamp = false;
            LastHitWasPerfectParry = false;
            AiControlled = false;
            _aiTarget = null;
            _aiSenseTimer = 0f;
            _aiAttackCooldown = 0f;
            _aiGuardTimer = 0f;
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
            => TakeImpact(attackerPos, dmg, isProjectile ? StrikeKind.Arrow : StrikeKind.Blade, attacker);

        internal void TakeImpact(Vector3 attackerPos, float dmg, StrikeKind kind, BattleSoldier attacker = null)
        {
            LastHitWasPerfectParry = false;
            if (!IsAlive || _dashTimer > 0f) return;
            float totalReduce = Mathf.Clamp(_progDamageReduce + _armoryDamageReduce, 0f, 0.55f);
            if (totalReduce > 0f) dmg *= (1f - totalReduce);

            bool isProjectile = kind is StrikeKind.Arrow or StrikeKind.Bolt or StrikeKind.Boulder;
            Vector3 toAttacker = attackerPos - transform.position;
            toAttacker.y = 0f;
            Vector3 direction = toAttacker.sqrMagnitude > .001f ? toAttacker.normalized : transform.forward;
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
                    Vector3 parryPt = ChestPoint + direction * .65f + Vector3.up * .10f;
                    TriggerLocalHitStop(0.055f);
                    if (attacker != null && attacker.IsAlive) attacker.TriggerLocalHitStop(0.055f);
                    _battle?.Feedback?.TriggerChromaticPulse(0.26f, 0.18f);
                    _battle?.Feedback?.SpawnImpactFlash(parryPt, new Color(1f, 0.96f, 0.68f, 1f), 1.75f, 0.14f);
                    _battle?.Feedback?.SpawnShockwave(transform.position + transform.forward * 0.6f, 0.35f, 3.6f, 0.34f, new Color(1f, 0.88f, 0.38f, 0.96f));
                    _battle?.Feedback?.EmitDirectionalSparks(parryPt, -transform.right * 0.6f + transform.forward * 0.8f + Vector3.up * 0.4f, new Color(1f, 0.95f, 0.58f), 28, 1.25f);
                    _battle?.Feedback?.SpawnDamageNumber(ChestPoint + Vector3.up * .97f, "弹反!", new Color(1f, 0.90f, 0.34f), 1.44f);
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
                    bool broken = _posture <= 0.1f && !isProjectile;
                    var gear = ActiveAppearance?.Current;
                    bool shield = gear != null && gear.shieldIndex > 0 && ModularHeroAppearance.CanPairShield(gear.weaponIndex);
                    var guard = new CombatContact(kind, _heroArmor, broken ? BlockResult.GuardBreak : BlockResult.Blocked, shield, false, false);
                    _battle?.Feedback?.EmitContact(ChestPoint + direction * .55f, direction, guard, true);
                    _battle?.Audio?.PlayContact(guard);
                    if (broken)
                    {
                        _posture = _maxPosture * 0.45f;
                        _staggerTimer = 0.55f;
                        PlayAnim("break", 0.05f, true);
                        _battle?.Feedback?.SpawnDamageNumber(ChestPoint + Vector3.up * .92f, "破防!", new Color(1f, 0.48f, 0.24f), 1.18f);
                    }
                    else
                    {
                        _battle?.Feedback?.SpawnDamageNumber(ChestPoint + Vector3.up * .82f, "格挡", new Color(0.76f, 0.92f, 1f), 0.94f);
                    }
                    return;
                }
            }

            // Apply subtle PC armor mitigation when an outfit is equipped (always lethal for >= 500 damage like test kills)
            if (dmg < 500f)
            {
                ArmorDef ad = CampaignCatalog.Armors[(int)_heroArmor];
                float resist = TroopLoadout.Resistance(ad, kind) * .55f;
                dmg = Mathf.Max(1f, dmg * (1f - resist));
                _posture = Mathf.Max(0f, _posture - dmg * 0.45f / Mathf.Max(0.8f, ad.Mass));
            }
            _hp = Mathf.Max(0f, _hp - dmg);
            _timeSinceHurt = 0f;
            AddTrauma(isProjectile ? 0.32f : 0.42f);
            if (!ExternalCameraOverride) _hud?.TriggerHurtFlash(Mathf.Clamp01(dmg / 26f) * 0.28f);
            var contact = new CombatContact(kind, _heroArmor, BlockResult.None, false, dmg >= 18f, _hp <= 0f);
            _battle?.Feedback?.EmitContact(ChestPoint + direction * .22f, -direction, contact, true);
            if (!ExternalCameraOverride) _battle?.Feedback?.SpawnDamageNumber(ChestPoint + Vector3.up * .82f, $"-{Mathf.RoundToInt(dmg)}", new Color(1f, 0.36f, 0.28f), 1.0f);
            _battle?.Audio?.PlayContact(contact);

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

        /// <summary>
        /// Immediately kills the hero when the wall segment directly beneath them collapses.
        /// Bypasses guard/parry/dash invulnerability and releases any occupied single-file ladder.
        /// </summary>
        public void KillByWallCollapse()
        {
            if (!IsAlive) return;
            _hp = 0f;
            _heroIsOnWall = false;
            _heroIsOnRamp = false;
            BattleTerrainHeight.ReleaseSingleFileRamp(GetEntityId().GetHashCode());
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
        }

        public void RegisterExternalHit(BattleSoldier target, float dmg, bool killed, bool isHeavy)
        {
            if (killed) _kills++;
            IncrementCombo();
            if (target != null)
            {
                Vector3 hitPos = target.ChestPoint + Vector3.up * .75f;
                Color col = killed ? new Color(1f, 0.62f, 0.22f) : (isHeavy ? new Color(1f, 0.88f, 0.36f) : Color.white);
                _battle?.Feedback?.SpawnDamageNumber(hitPos, $"{Mathf.RoundToInt(dmg)}{(isHeavy ? "!" : "")}", col, killed ? 1.28f : 1.08f);
            }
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
            if (!CanChain || _staggerTimer > 0f || _dashTimer > 0f)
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
            var customAppear = ActiveAppearance;
            var activeMs = customAppear ? customAppear.ActiveMoveset : null;
            _attackWeapon = ModularGearCatalog.GetWeapon(EquippedWeapon);
            _currentIsVolley = customAppear ? VolleyEquipped : _currentHeavy && _stats.HeavyIsVolley;
            _firingBolt = _currentIsVolley && _attackWeapon.Archetype == WeaponArchetype.Crossbow;
            _isFinisherSwing = !_currentIsVolley && !_currentHeavy && _comboIndex == 3;
            float baseDur = _currentHeavy ? .70f : _isFinisherSwing ? .56f : .48f;
            if (_currentIsVolley)
                baseDur = _firingBolt ? 1.04f : _currentHeavy ? .87f : .70f;
            else if (activeMs)
            {
                float handling = _attackWeapon.VisualIndex is 30 or 31 ? .89f :
                    _attackWeapon.Archetype == WeaponArchetype.Axe ? 1.07f : 1f;
                baseDur *= Mathf.Clamp(activeMs.attackDurationScale * handling, .65f, 1.45f);
            }
            _attackDuration = baseDur / Mathf.Max(0.75f, _stats.AttackSpeed);
            _attackTimer = _attackDuration;
            _attackHitApplied = false;
            _slashArcSpawned = false;
            SlashPhase = -1f;
            _battle?.Feedback?.ReleaseOwnerSlashArcs(this, hideImmediately: _isMounted);
            ClearActiveTrail();
            _swingSwooshPlayed = false;
            _swingKind = customAppear ? TroopLoadout.StrikeFor(_attackWeapon.VisualIndex) : StrikeKind.Blade;
            _swingHitSoundPlayed = false;
            _swingHitStopTier = 0;
            _swingHitSet.Clear();
            _comboResetTimer = 1.40f;

            _hasAttackSnapTarget = false;
            float aimRange = _currentIsVolley ? (customAppear ? _attackWeapon.Range : 18.5f) : 6.4f;
            BattleSoldier target = SelectAttackTarget(aimRange);
            _aimedSoldier = _currentIsVolley ? target : null;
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
            if (customAppear) customAppear.DrawProgress = 0f;
            if (_currentIsVolley) clip = _firingBolt ? "bow_aim" : "bow_draw";
            else if (_currentHeavy && (customAppear || HasClip("heavy"))) clip = "heavy";
            else if (_currentHeavy) clip = "up";
            else if (_swingKind == StrikeKind.Polearm && !TroopLoadout.IsGlaive(_attackWeapon.VisualIndex))
                clip = _isMounted || _comboIndex % 2 == 0 ? "spear_thrust" : _comboIndex == 1 ? "up" : "down";
            else if (_swingKind == StrikeKind.Hammer) clip = _comboIndex % 2 == 0 ? "up" : "down";
            else if (_attackWeapon.VisualIndex is 30 or 31) clip = _comboIndex % 2 == 0 ? "right" : "left";
            else clip = GetComboState(_comboIndex);
            _currentAttackClip = clip;
            _comboIndex = _currentIsVolley ? 0 : (_comboIndex + 1) % 4;

            _attackClipSeconds = activeMs ? activeMs.ClipSeconds(clip, .8f) : GetClipLength(clip, .8f);
            if (_currentIsVolley) _attackClipSeconds = _firingBolt ? _attackDuration : _attackClipSeconds / ReleasePoint;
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
            if (AiControlled && _aiTarget != null && _aiTarget.IsAlive)
            {
                Vector3 dAi = _aiTarget.transform.position - transform.position;
                dAi.y = 0f;
                if (dAi.sqrMagnitude <= range * range) return _aiTarget;
            }
            Vector3 origin = transform.position;
            Vector2 move = (!AiControlled && _hud != null) ? _hud.MoveVector : Vector2.zero;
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
                if (_currentIsVolley && dot < (_isMounted ? .6f : .44f)) continue;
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
                BattleTerrainHeight.ReleaseSingleFileRamp(GetEntityId().GetHashCode());
                _localHitStopTimer = 0f;
                _hud.SetHeroInfo(ActiveGeneralName, 0f, Stamina01, _kills);
                return;
            }
            if (ExternalCameraOverride && !AiControlled)
            {
                _localHitStopTimer = 0f;
                if (_isMounted)
                {
                    _mount.Speed = Mathf.MoveTowards(_mount.Speed, 0f, 18f * dt);
                    if (_horseVisual != null) _horseVisual.UpdatePose(_mount.Speed, 0f, 0f, false);
                    PlayAnim(MountedGait(), 0.12f, false);
                }
                else
                {
                    PlayAnim("idle", 0.12f, false);
                }
                _hud.SetHeroInfo(ActiveGeneralName, Hp01, Stamina01, _kills);
                return;
            }

            bool aiDriven = ExternalCameraOverride && AiControlled;
            Vector3 aiWishWorld = Vector3.zero;
            bool aiGuard = false;
            if (aiDriven)
            {
                UpdateHeroAiDecision(dt, out aiWishWorld, out aiGuard);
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
            bool guardingNow = aiDriven ? aiGuard : _hud.IsGuarding;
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
            if (!aiDriven && _hud.IsChargingAttack)
            {
                if (!_chargeReadySignaled && _hud.AttackCharge01 >= 0.46f)
                {
                    _chargeReadySignaled = true;
                    Vector3 glintPos = ChestPoint + Vector3.up * .30f + transform.right * .42f + transform.forward * .25f;
                    _battle?.Feedback?.SpawnTelegraphGlint(glintPos, VolleyEquipped ? new Color(0.55f, 1f, 0.90f, 1f) : new Color(1f, 0.88f, 0.36f, 1f), .28f, .90f, transform);
                    _battle?.Audio?.PlayChargeReady(VolleyEquipped);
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
                if (CanChain && _staggerTimer <= 0f && _dashTimer <= 0f) StartAttack(_bufferedAttackCharge);
            }

            // Stamina recovery & gentle out-of-combat HP regeneration
            float regen = (guardingNow ? 6f : 20f + _outfitStaminaRegenBonus) * _progStaminaRegenMult;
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
                Vector3 wish;
                if (aiDriven)
                {
                    wish = aiWishWorld;
                }
                else
                {
                    Vector3 fwd = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                    Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
                    Vector2 move = _hud.MoveVector;
                    wish = fwd * move.y + right * move.x;
                }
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
                        _battle?.Audio?.PlayHoofbeat(horseAbsSpeed > 8.2f, BattleTerrainHeight.SurfaceAt(transform.position));
                    }
                }

                // Mounted charge trampling contact
                if (_mount.Speed >= 6.5f && _chargeRecovery <= 0f && _battle != null)
                {
                    BattleSoldier foe = _battle.FindNearestSoldier(transform.position, false, 2.2f);
                    if (foe != null && foe.IsAlive)
                    {
                        bool braced = foe.CanBrace;
                        ChargeImpactResult cr = MountKinematics.ResolveChargeContact(
                            _mount, _outfit.armor == GearId.Scale, foe.IsMounted, foe.IsElite, braced, 1,
                            transform.position, _mount.Velocity, foe.transform.position, Vector3.zero, foe.transform.forward, foe.Armor);
                        if (cr.Hit)
                        {
                            _chargeRecovery = .16f;
                            float hpBefore = foe.Hp;
                            bool killed = foe.TakeHit(mf, cr.Damage, true, 1.45f, "hit_down", 0.10f, isHeavy: true, strike: StrikeKind.Charge);
                            RegisterExternalHit(foe, hpBefore - foe.Hp, killed, true);
                            foe.PresentContact(StrikeKind.Charge, mf, true, killed, true);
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
                // Window [.24, .58] finishes before light CanChain (.62) so mounted combos never stack VFX!
                if (_attackTimer > 0f)
                {
                    _attackTimer -= dt;
                    float elapsed = _attackDuration - _attackTimer;
                    float norm = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, _attackDuration));
                    AdvanceStrike(norm, elapsed - dt, .24f, .58f);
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

                // Crisp forward step-lunge impulse during active swing frames (eliminates stationary stick swinging)
                if (!_currentIsVolley && norm >= 0.12f && norm <= 0.48f)
                {
                    float lt = (norm - 0.12f) / 0.36f;
                    float bell = Mathf.Sin(lt * Mathf.PI);
                    float baseLunge = msNow != null ? msNow.lungePeakSpeed : 6.6f;
                    float peakLunge = baseLunge * (_currentHeavy ? 1.32f : (_isFinisherSwing ? 1.15f : 1.0f));
                    planarVel = _swingForward * (peakLunge * bell * Mathf.Lerp(0.75f, 1.0f, bell));
                }

                AdvanceStrike(norm, elapsed - dt, contactStart, contactEnd);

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
                Vector3 dir;
                float mag;
                if (aiDriven)
                {
                    dir = aiWishWorld;
                    mag = Mathf.Clamp01(dir.magnitude);
                }
                else
                {
                    Vector2 move = _hud.MoveVector;
                    mag = move.magnitude;
                    Vector3 fwd = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                    Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
                    dir = fwd * move.y + right * move.x;
                }
                float speedFactor = guardingNow ? 0.42f : 1f;

                bool heroOnLadder = false;
                float heroClimbSpd = 0f;
                Vector3 heroLadFwd = Vector3.forward;
                if (_heroIsOnRamp && !_isMounted)
                    heroClimbSpd = BattleTerrainHeight.GetRampClimbSpeed(transform.position, out heroOnLadder, out heroLadFwd);

                if (heroOnLadder)
                {
                    float cMax = heroClimbSpd > 0.01f ? heroClimbSpd : 1.25f;
                    float moveDot = dir.sqrMagnitude > 0.004f ? Vector3.Dot(dir.normalized, heroLadFwd) : 0f;
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(heroLadFwd, Vector3.up), 10f * dt);
                    planarVel = dir.sqrMagnitude > 0.004f ? dir.normalized * Mathf.Min(cMax, cMax * Mathf.Clamp01(mag)) : Vector3.zero;
                    string climbAnim = mag <= 0.08f ? "climb_idle" : (moveDot < -0.15f ? "climb_down" : "climb_up");
                    PlayAnim(climbAnim, 0.12f, false);
                }
                else
                {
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
                }

                if (mag > 0.15f && !guardingNow)
                {
                    _stepTimer -= dt * (mag > 0.72f ? 1.55f : 1.0f);
                    if (_stepTimer <= 0f)
                    {
                        _stepTimer = 0.44f;
                        EmitGroundStepFx(mag > 0.72f ? 4 : 2, 0.72f);
                        _battle?.Audio?.PlaySurfaceStep(BattleTerrainHeight.SurfaceAt(transform.position));
                    }
                }
            }

            if (_heroIsOnWall && !_heroIsOnRamp && !BattleTerrainHeight.IsPointSupportedByWall(transform.position))
            {
                _heroIsOnWall = false;
            }
            // Move & plant solidly onto walkable wall deck, stair ramp, or analytical terrain height
            Vector3 nextPos = transform.position + planarVel * dt;
            float bound = BattleTerrainHeight.ActiveHalfExtent - 3f;
            nextPos.x = Mathf.Clamp(nextPos.x, -bound, bound);
            nextPos.z = Mathf.Clamp(nextPos.z, -bound, bound);
            if (_mountedStairTipCooldown > 0f) _mountedStairTipCooldown -= dt;
            if (_isMounted && _mountedStairTipCooldown <= 0f && BattleTerrainHeight.WallRamps.Count > 0 && BattleTerrainHeight.FindNearestWallRampBottom(nextPos, out Vector3 rampBotTip))
            {
                if ((rampBotTip - nextPos).sqrMagnitude <= 2.4f * 2.4f)
                {
                    _hud?.ShowBanner("骑马无法登梯，请先下马", 1.5f);
                    _mountedStairTipCooldown = 3.5f;
                }
            }
            // State-driven wall/ramp check FIRST so entering a stair bottom enables ramp bypass (never bare y >= 1.2m!)
            int heroRampId = GetEntityId().GetHashCode();
            bool onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref nextPos, 0.55f, _isMounted, ref _heroIsOnWall, ref _heroIsOnRamp, entityId: heroRampId);
            BattleTerrainHeight.ConstrainObstacles(ref nextPos, 0.55f, isAttacker: true, onWallOrRamp: onWallOrRamp);
            _battle?.ActiveSiege?.ConstrainPosition(ref nextPos, 0.55f);
            if (onWallOrRamp)
            {
                onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref nextPos, 0.55f, _isMounted, ref _heroIsOnWall, ref _heroIsOnRamp, entityId: heroRampId);
            }
            float groundY = onWallOrRamp ? nextPos.y : BattleTerrainHeight.SampleHeight(nextPos.x, nextPos.z);
            Vector3 delta = new Vector3(nextPos.x - transform.position.x, groundY - transform.position.y, nextPos.z - transform.position.z);
            _cc.Move(delta);

            // Broadcast Petalwake-style hero/horse wake position & velocity for interactive grass parting
            float wakeRadius = _isMounted ? 3.6f : 2.15f;
            float wakeSpd01 = Mathf.Clamp01(planarVel.magnitude / (_isMounted ? 11.5f : 6.5f));
            Vector3 pNow = transform.position;
            Shader.SetGlobalVector("_HeroWakePos", new Vector4(pNow.x, pNow.y, pNow.z, wakeRadius));
            Shader.SetGlobalVector("_HeroWakeVel", new Vector4(planarVel.x, 0f, planarVel.z, wakeSpd01));

            _hud.SetHeroInfo(ActiveGeneralName, Hp01, Stamina01, _kills);
            if (!ExternalCameraOverride)
                _hud.SetMountedState(_isMounted, _horseVisual != null && BattleTerrainHeight.ActiveField != BattleFieldKind.Court, HorseEnergy01);
            if (!_isMounted) _battle?.Audio?.UpdateWindRush(0f);
        }

        private void UpdateHeroAiDecision(float dt, out Vector3 wishWorld, out bool wantGuard)
        {
            wishWorld = Vector3.zero;
            wantGuard = false;
            if (_battle == null) return;

            if (_aiAttackCooldown > 0f) _aiAttackCooldown -= dt;
            if (_aiGuardTimer > 0f) _aiGuardTimer -= dt;
            _aiSenseTimer -= dt;

            if (_aiSenseTimer <= 0f || _aiTarget == null || !_aiTarget.IsAlive)
            {
                _aiSenseTimer = 0.25f;
                _aiTarget = _battle.FindNearestSoldier(transform.position, false, 160f);
                if (_aiTarget == null)
                {
                    float bestSqr = float.MaxValue;
                    var all = _battle.AllSoldiers;
                    for (int i = 0; i < all.Count; i++)
                    {
                        var s = all[i];
                        if (s == null || s.IsAlly || !s.IsAlive) continue;
                        Vector3 d = s.transform.position - transform.position;
                        d.y = 0f;
                        if (d.sqrMagnitude < bestSqr) { bestSqr = d.sqrMagnitude; _aiTarget = s; }
                    }
                }
            }

            Vector3 myPos = transform.position;
            Vector3 goalPos = myPos;
            bool hasTarget = _aiTarget != null && _aiTarget.IsAlive;
            if (hasTarget) goalPos = _aiTarget.transform.position;

            // Classic siege waypoint routing when enemy is behind a closed gate
            var siege = _battle.ActiveSiege;
            if (siege != null)
            {
                bool targetNearAndClear = hasTarget
                    && (goalPos - myPos).sqrMagnitude <= 14f * 14f
                    && siege.IsSegmentClear(myPos, goalPos, 0.55f);
                if (!targetNearAndClear)
                    goalPos = siege.GetWaypoint(myPos, siege.ActiveObjective.Position, 0f, 0.55f);
            }
            else if (_battle.ActiveCitySiege != null)
            {
                if (!hasTarget && _battle.SiegeKeep.HasValue)
                {
                    goalPos = _battle.SiegeKeep.Value;
                }
                else if (hasTarget && BattleTerrainHeight.IsSegmentBlockedByWall(myPos, goalPos))
                {
                    if (!_isMounted && BattleTerrainHeight.FindNearestWallRampBottom(myPos, out Vector3 rampBot))
                    {
                        goalPos = rampBot;
                    }
                    else if (BattleTerrainHeight.GateCenters.Count > 0)
                    {
                        float bestGate = float.MaxValue;
                        for (int gi = 0; gi < BattleTerrainHeight.GateCenters.Count; gi++)
                        {
                            Vector3 gc = BattleTerrainHeight.GateCenters[gi];
                            float d2 = (gc - myPos).sqrMagnitude;
                            if (d2 < bestGate) { bestGate = d2; goalPos = gc; }
                        }
                    }
                }
            }

            Vector3 toGoal = goalPos - myPos;
            toGoal.y = 0f;
            float distGoal = toGoal.magnitude;
            Vector3 dirToGoal = distGoal > 0.05f ? (toGoal / distGoal) : transform.forward;

            // Ranged hero AI (Bow / Crossbow): fire within range and kite if enemies get too close
            if (VolleyEquipped && hasTarget)
            {
                Vector3 toT = _aiTarget.transform.position - myPos;
                toT.y = 0f;
                float dT = toT.magnitude;
                Vector3 dirT = dT > 0.05f ? (toT / dT) : transform.forward;
                float maxRange = ActiveAppearance != null ? Mathf.Max(14f, ModularGearCatalog.GetWeapon(EquippedWeapon).Range * 0.92f) : 19f;

                if (dT <= maxRange)
                {
                    if (_attackTimer <= 0f)
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dirT, Vector3.up), 12f * dt);

                    if (dT < 6.2f) wishWorld = -dirT * 0.85f;
                    else if (dT > maxRange * 0.82f) wishWorld = dirT * 0.85f;

                    if (CanChain && _staggerTimer <= 0f && _dashTimer <= 0f && _aiAttackCooldown <= 0f)
                    {
                        transform.rotation = Quaternion.LookRotation(dirT, Vector3.up);
                        StartAttack(UnityEngine.Random.value < 0.35f ? 0.85f : 0.20f);
                        _aiAttackCooldown = 0.20f;
                    }
                    return;
                }
                wishWorld = dirToGoal;
                return;
            }

            // Melee (Foot or Mounted) AI
            float meleeReach = Mathf.Max(2.75f, ActiveAppearance != null ? ModularGearCatalog.GetWeapon(EquippedWeapon).Range : _stats.Range);
            if (_isMounted) meleeReach += 0.95f;

            if (hasTarget)
            {
                Vector3 toT = _aiTarget.transform.position - myPos;
                float dy = Mathf.Abs(toT.y);
                toT.y = 0f;
                float dT = toT.magnitude;
                Vector3 dirT = dT > 0.05f ? (toT / dT) : transform.forward;

                if (dT <= meleeReach && dy < 2.2f)
                {
                    if (_isMounted)
                    {
                        // Keep riding past/through target while slashing
                        wishWorld = dirT;
                    }
                    else if (_aiGuardTimer > 0f)
                    {
                        wantGuard = true;
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dirT, Vector3.up), 12f * dt);
                        return;
                    }
                    else if (Hp01 < 0.42f && _posture > _maxPosture * 0.35f && _attackTimer <= 0f && UnityEngine.Random.value < 0.08f)
                    {
                        _aiGuardTimer = 0.38f;
                        wantGuard = true;
                        return;
                    }

                    if (CanChain && _staggerTimer <= 0f && _dashTimer <= 0f && _aiAttackCooldown <= 0f)
                    {
                        if (!_isMounted) transform.rotation = Quaternion.LookRotation(dirT, Vector3.up);
                        float charge = (!_isMounted && UnityEngine.Random.value < 0.24f) ? 0.85f : 0.16f;
                        StartAttack(charge);
                        _aiAttackCooldown = 0.14f;
                    }
                    return;
                }
            }

            if (distGoal > 1.2f)
            {
                wishWorld = dirToGoal;
            }
        }

        private void SetDualBladeState(int index, bool drawn)
        {
            if (_handBlades == null || _hipBlades == null || index < 0 || index >= _handBlades.Length) return;
            if (_handBlades[index] != null) _handBlades[index].SetActive(drawn);
            if (_hipBlades[index] != null) _hipBlades[index].SetActive(!drawn);
        }

        private bool EmitGroundStepFx(int count, float sizeScale)
        {
            Vector3 p = transform.position;
            bool inWater = BattleTerrainHeight.HasRiverAndBridge && BattleTerrainHeight.SampleGroundHeight(p.x, p.z) < BattleTerrainHeight.WaterLevel + 0.05f && p.y < 0.08f;
            if (inWater) _battle?.Feedback?.EmitWaterSplash(p, count + 2);
            else _battle?.Feedback?.EmitDust(p, count, sizeScale);
            return inWater;
        }

        private void ReleaseProjectile()
        {
            if (!_battle) return;
            var ms = ActiveAppearance ? ActiveAppearance.ActiveMoveset : null;
            if (ms)
            {
                _attackClipSeconds = ms.ClipSeconds("bow_fire", .34f) / (1f - ReleasePoint);
                _riderAttackSpeed = Mathf.Clamp(_attackClipSeconds / _attackDuration, .45f, 3.6f);
                if (!_isMounted) SetActiveAnimSpeed(_riderAttackSpeed);
                PlayAnim("bow_fire", .04f, true);
            }
            if (ActiveAppearance) ActiveAppearance.DrawingArrow = false;
            Vector3 origin = ChestPoint + Vector3.up * .18f + transform.forward * .54f;
            float range = ActiveAppearance ? _attackWeapon.Range : 18.5f;
            float speed = _firingBolt ? 52f : 40f;
            Vector3 aim = origin + transform.forward * range;
            aim.y = BattleTerrainHeight.SampleHeight(aim.x, aim.z) + 1.15f;
            if (_aimedSoldier && _aimedSoldier.IsAlive)
            {
                Vector3 delta = _aimedSoldier.ChestPoint - origin;
                if (Vector3.Dot(delta.normalized, transform.forward) > .56f && delta.sqrMagnitude < (range + 1f) * (range + 1f))
                {
                    Vector3 lead = Vector3.ClampMagnitude(_aimedSoldier.Velocity * (delta.magnitude / speed), 5f);
                    aim = _aimedSoldier.ChestPoint + lead;
                }
            }
            _aimedSoldier = null;
            float flight = Mathf.Clamp(Vector3.Distance(origin, aim) / speed, .10f, 1.1f);
            int fan = _currentHeavy && !_firingBolt ? 1 : 0;
            int pierce = _firingBolt ? (_currentHeavy ? 2 : 1) : 0;
            float damage = (_firingBolt ? (_currentHeavy ? _stats.HeavyDmg * 1.28f : _stats.LightDmg * 1.45f)
                : _currentHeavy ? _stats.HeavyDmg * .76f : _stats.LightDmg * .90f) * _progBowMult * _armoryDamageMult;
            for (int i = -fan; i <= fan; i++)
            {
                Vector3 target = origin + Quaternion.AngleAxis(i * 6f, Vector3.up) * (aim - origin);
                _battle.FireArrow(origin, target, flight, damage, true, new Color(.62f, .94f, .85f),
                    pierce, gravity: _firingBolt ? 6.4f : 12f, fromHero: true, bolt: _firingBolt, weaponTier: _attackWeapon.Tier);
            }
            _battle.Audio?.PlayArrowTwang(_firingBolt);
            _battle.Feedback?.SpawnImpactFlash(origin, new Color(.68f, 1f, .90f), .35f, .06f);
            _camKick -= transform.forward * (_firingBolt ? .14f : .065f);
            _fovKick = _currentHeavy ? -1.7f : -.8f;
            AddTrauma(_firingBolt ? .21f : .13f);
        }

        private void AdvanceStrike(float norm, float previousTime, float start, float end)
        {
            if (_currentIsVolley)
            {
                SetTrailEmitting(false);
                if (ActiveAppearance) ActiveAppearance.DrawProgress = Mathf.Clamp01(norm / ReleasePoint);
                if (!_attackHitApplied && norm >= ReleasePoint)
                {
                    _attackHitApplied = true;
                    ReleaseProjectile();
                }
                return;
            }

            bool strong = _currentHeavy || _isFinisherSwing;
            // The rush peaks 50-100 ms into the recording, independent of animation playback rate.
            float lead = strong || _swingKind is StrikeKind.GreatBlade or StrikeKind.Hammer ? .095f : .055f;
            if (!_swingSwooshPlayed && norm * _attackDuration >= start * _attackDuration - lead)
            {
                _swingSwooshPlayed = true;
                _battle?.Audio?.PlaySwing(_swingKind, strong);
            }
            SlashPhase = Mathf.InverseLerp(start, end, norm);
            SetTrailEmitting(_swingKind != StrikeKind.Fist && norm >= start - .055f && norm <= end + .02f);
            if (!_slashArcSpawned && norm >= start - .035f)
            {
                _slashArcSpawned = true;
                SpawnHeroSlashArc((end - start) * _attackDuration);
            }
            // Include the trailing edge on a long frame, also while mounted.
            if (norm >= start && previousTime < _attackDuration * end)
                StepMeleeSweep(SlashPhase);
        }

        private void SpawnHeroSlashArc(float contactSeconds)
        {
            var fb = _battle?.Feedback;
            if (fb == null || _swingKind == StrikeKind.Fist || Thrust) return;
            var appearance = ActiveAppearance;
            var moveset = appearance ? appearance.ActiveMoveset : null;
            int weapon = appearance?.Current?.weaponIndex ?? 1;
            bool pole = _swingKind == StrikeKind.Polearm;
            bool hammer = _swingKind == StrikeKind.Hammer;
            bool strong = _currentHeavy || _isFinisherSwing;
            bool quick = weapon is 30 or 31;
            Color core = moveset ? moveset.slashCoreColor : new Color(1f, .98f, .90f);
            Color edge = moveset ? moveset.slashEdgeColor : new Color(.95f, .65f, .20f);
            if (weapon is 26 or 27 or 28) edge = new Color(.98f, .26f, .12f);
            else if (quick) edge = new Color(.34f, .85f, .92f);
            else if (pole) edge = new Color(.72f, .9f, .98f);
            float roll = _currentAttackClip switch
            {
                "left" => 22f,
                "up" => -52f,
                "down" or "heavy" => 74f,
                _ => -14f
            };
            if (hammer) roll = 68f;
            if (pole) roll = -16f;
            float radius = SwingReach * (_currentHeavy ? 1.06f : .89f);
            float width = moveset ? moveset.slashArcWidth : .48f;
            if (quick || hammer) radius *= .86f;
            if (pole || quick) width *= .72f;
            float duration = Mathf.Clamp(contactSeconds * (_isMounted ? 1.15f : 1.36f), .16f, _isMounted ? .24f : .30f);
            float sideOff = _isMounted ? (_currentAttackClip == "left" ? -0.34f : 0.34f) : 0f;
            Vector3 origin = ChestPoint + _swingForward * (_isMounted ? .32f : .22f) + _swingRight * sideOff;
            fb.SpawnSlashArc(origin, _swingForward, 0f, _isMounted ? 14f : 7f, roll,
                radius, duration, core, edge, _currentAttackClip != "left", strong ? 1.95f : 1.60f,
                width, strong ? .82f : .64f, this);
        }

        private float SwingReach => ActiveAppearance ? _attackWeapon.Reach + .58f : attackRange;

        private void StepMeleeSweep(float sweepT)
        {
            if (_battle == null) return;
            bool isBig = _currentHeavy || _isFinisherSwing;
            float dmg = _currentHeavy ? _stats.HeavyDmg : (_isFinisherSwing ? _stats.LightDmg * 1.38f : _stats.LightDmg);
            float mountRange = _isMounted ? 0.72f : 0f;
            float range = SwingReach * (_currentHeavy ? 1.16f : 1f) + mountRange;
            float halfArcDeg = Thrust ? 24f : _swingKind == StrikeKind.Fist ? 43f
                : _swingKind == StrikeKind.Hammer ? 57f : _currentAttackClip is "up" or "down" or "heavy" ? 66f : 92f;
            if (ActiveAppearance)
                dmg *= _swingKind == StrikeKind.Fist ? .54f : Mathf.Clamp(.78f + _attackWeapon.Damage * .014f, .87f, 1.26f);
            dmg *= _progMeleeMult * _armoryDamageMult;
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

            float easedSweep = Mathf.SmoothStep(0f, 1f, sweepT);
            int newHits = 0;
            CombatContact focus = default;
            ItemTier heroWepTier = _attackWeapon.Tier;
            if (Thrust) tangentDir = _swingForward;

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
                float hpBefore = s.Hp;
                bool killed = s.TakeHit(knockDir, finalDmg, fromHero: true, knockMult: knockMult, hitAnim: hitAnim, jitterAmt: jitterAmt, attackerWeaponTier: heroWepTier, isHeavy: _currentHeavy, strike: _swingKind);
                var contact = new CombatContact(_swingKind, s, isBig, killed);
                BlockResult blk = contact.Guard;
                float enemyStop = killed || blk == BlockResult.GuardBreak ? .055f
                    : blk == BlockResult.Blocked ? .036f : isBig ? .048f : .040f;
                s.TriggerLocalHitStop(enemyStop);
                if (killed) _kills++;
                if (blk != BlockResult.Blocked) IncrementCombo();
                if (newHits == 0 || contact.Priority > focus.Priority) focus = contact;
                newHits++;

                bool featured = _swingHitSet.Count <= 3 || s.IsBoss || blk == BlockResult.GuardBreak;
                Vector3 hitPt = s.ChestPoint - dirN * (blk == BlockResult.Blocked ? .38f : .20f);
                Vector3 spray = _swingKind == StrikeKind.Polearm ? _swingForward : tangentDir;
                _battle.Feedback?.EmitContact(hitPt, spray, contact, featured);
                if (killed || (isBig && _swingHitSet.Count == 1 && blk != BlockResult.Blocked))
                    _battle.Feedback?.EmitDust(s.transform.position, killed ? 7 : 5, killed ? 1.05f : .86f, featured);

                if (_swingHitSet.Count > 5 && !s.IsBoss) continue;
                Vector3 numPos = s.ChestPoint + Vector3.up * (s.IsBoss ? .90f : .77f);
                float shownDmg = hpBefore - s.Hp;
                string numTxt = blk == BlockResult.GuardBreak
                    ? $"{Mathf.RoundToInt(shownDmg)} 破!"
                    : (blk == BlockResult.Blocked ? $"{Mathf.RoundToInt(shownDmg)} 挡" : $"{Mathf.RoundToInt(shownDmg)}{(isBig ? "!" : "")}");
                Color numCol = blk == BlockResult.GuardBreak
                    ? new Color(1f, 0.44f, 0.16f)
                    : (blk == BlockResult.Blocked ? new Color(0.76f, 0.88f, 1.0f) : (killed ? new Color(1f, 0.48f, 0.20f) : (isBig ? new Color(1f, 0.88f, 0.28f) : new Color(1f, 0.96f, 0.86f))));
                _battle.Feedback?.SpawnDamageNumber(numPos, numTxt, numCol, (killed || blk == BlockResult.GuardBreak) ? 1.25f : (isBig ? 1.14f : 1.0f));
            }

            if (newHits == 0) return;

            bool firstContact = !_swingHitSoundPlayed;
            if (firstContact)
            {
                _swingHitSoundPlayed = true;
                _battle.Audio?.PlayContact(focus);
            }
            else if (focus.Guard == BlockResult.GuardBreak && _swingHitStopTier < 3)
            {
                _battle.Audio?.PlayFracture();
            }

            // Crossing a whole formation must not kick the camera again on every frame.
            int tier = focus.Lethal || focus.Guard == BlockResult.GuardBreak ? 3 : isBig ? 2 : 1;
            if (tier <= _swingHitStopTier) return;
            _swingHitStopTier = tier;
            bool deflected = focus.Guard == BlockResult.Blocked;
            float force = deflected ? .55f : isBig ? 1f : .66f;
            if (!firstContact) force *= .48f;
            AddTrauma((tier == 3 ? .40f : .32f) * force);
            Vector3 kick = deflected ? -_swingForward : new Vector3(tangentDir.x, 0f, tangentDir.z);
            _camKick = Vector3.ClampMagnitude(_camKick + kick * (.16f * force), .24f);
            _camRoll = Mathf.Clamp(_camRoll + rollSign * force * (deflected ? -.65f : .95f), -1.6f, 1.6f);
            if (tier >= 2) _fovKick = Mathf.Min(_fovKick, tier == 3 ? -2.4f : -1.6f);
            TriggerLocalHitStop(tier == 3 ? .055f : tier == 2 ? .048f : .040f);
            if (tier >= 2) _battle.Feedback?.TriggerChromaticPulse(tier == 3 ? .18f : .11f, .13f);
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
                appearance.DrawingArrow = _currentIsVolley && !_attackHitApplied && _attackTimer > 0f
                    && request is "bow_draw" or "bow_aim";
                stateName = appearance.ResolveMotion(anim, stateName);
                if (_isMounted && stateName != "fall" && anim.GetLayerIndex(HeroMotion.RiderLayer) >= 0)
                {
                    bool attack = HeroMotion.OneShot(stateName) || request == "bow_aim";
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

        private void ClearActiveTrail()
        {
            if (_trails == null || _activeGeneral >= _trails.Length) return;
            if (_trails[_activeGeneral] != null)
            {
                _trails[_activeGeneral].emitting = false;
                _trails[_activeGeneral].Clear();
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
        public SquadDivision AssignedDivision = SquadDivision.Center;
        public FormationShape ActiveFormation { get; private set; } = FormationShape.Line;
        public void SetActiveFormation(FormationShape shape) => ActiveFormation = shape;

        public float MaxHp { get; private set; } = 105f;
        public SoldierRole Role { get; private set; } = SoldierRole.Infantry;
        public TroopKind SourceTroopKind { get; set; } = TroopKind.Infantry;
        public Branch TroopBranch => !HasLoadout ? Profile.Branch :
            _loadout.Mounted ? Branch.Cavalry : _loadout.Ranged ? Branch.Archer : Branch.Infantry;
        public ArmorTier Armor { get; private set; } = ArmorTier.Hide;
        public bool IsRepresentativeBoss { get; set; }
        public bool IsElite { get; private set; }
        public ArmyOrder CurrentOrder => _order;
        private float _unitSpeedMult = 1f;
        private float _unitRangeMult = 1f;
        private TroopLoadout _loadout;
        private bool HasLoadout => _loadout.Damage > 0f;
        private int Loadout => _motionKit;
        private float MeleeReach => HasLoadout && !_loadout.Ranged ? _loadout.Reach : IsBoss ? 2.65f : Role == SoldierRole.Spearman ? 2.85f : 2.15f;
        private UnitDef Profile => CampaignCatalog.Units[(int)SourceTroopKind];
        private float BowRange => (HasLoadout ? _loadout.Reach : 22.5f) * _unitRangeMult * (IsOnWall ? 1.15f : 1f);
        public bool IsOnWall;
        public bool IsOnRamp;
        public SiegeRole AssignedSiegeRole;
        public int DedicatedSiegeEngineId;
        public Vector3 AssignedSiegeSlotPos;
        public bool SiegeReserveReleased;

        public void SetOnWall(bool onWall, float deckY)
        {
            if (IsMounted && onWall) return;
            IsOnWall = onWall;
            IsOnRamp = false;
            Vector3 p = transform.position;
            p.y = onWall ? deckY : BattleTerrainHeight.SampleHeight(p.x, p.z);
            transform.position = p;
        }

        public void PlaceOnWall(Vector3 deckWorldPos, Quaternion facing)
        {
            if (IsMounted) return;
            IsOnWall = true;
            IsOnRamp = false;
            _homePos = deckWorldPos;
            transform.position = deckWorldPos;
            transform.rotation = facing;
        }

        public void TriggerCrewOperate()
        {
            if (!IsAlive || IsUsingBat) return;
            PlayState("up", 0.08f, true);
        }
        private Quaternion _formationHoldFacing = Quaternion.identity;
        private bool _hasCustomFormation;
        private MountKinematics _aiMount;
        private WarHorseVisual _aiHorse;
        private Transform _mountedPelvis;
        private bool _aiHorseVisible;
        public bool IsMounted => _aiMount != null && _aiHorse != null && _aiHorseVisible;

        internal Vector3 ChestPoint => IsMounted && !IsUsingBat && _mountedPelvis
            ? _mountedPelvis.position + Vector3.up * .31f
            : transform.position + Vector3.up * (IsMounted ? 1.95f : IsBoss ? 1.45f : 1.18f);

        internal void PresentContact(StrikeKind kind, Vector3 direction, bool heavy, bool killed, bool foreground = false)
        {
            if (!_battle) return;
            Vector3 point = ChestPoint;
            var fx = _battle.Feedback;
            if (!foreground && fx && !fx.IsNearCamera(point, 26f)) return;
            var contact = new CombatContact(kind, this, heavy, killed);
            fx?.EmitContact(point - direction.normalized * .18f, direction, contact, foreground);
            _battle.Audio?.PlayContact(contact, foreground ? (Vector3?)null : point);
        }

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
            if (_anim) _anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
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
        private float GuardCapacity => HasLoadout ? CampaignCatalog.Armors[(int)Armor].PostureCapacity : 100f;
        private float _guardPoise = 100f;
        private float _guardRegenDelay;
        private float _guardBrokenTimer;
        private float _guardHitAnimTimer;
        private int _knockdownPhase; // 0=none, 1=fall, 2=ground, 3=standup
        private float _knockdownTimer;
        internal bool IsKnockedDown => _knockdownPhase > 0;
        private bool _rampReleasedOnDeath;
        private int _entityHash;
        private int _animLodInterval = 1;
        private float _animLodAccum;
        private bool _animPoseDirty;

        private bool IsAnimReady => _anim != null && _anim.runtimeAnimatorController != null && _anim.gameObject.activeInHierarchy && (_anim.isActiveAndEnabled || _animLodInterval > 1);

        internal void ApplyAnimatorLod(float camDistSq, int crowdCount)
        {
            if (_anim == null || !UsesHumanoid || IsBoss || IsUsingBat) return;
            bool forceFull = !IsAlive || _flashing || _localHitStopTimer > 0f || _knockdownPhase > 0 || crowdCount <= 120;
            int targetInterval;
            if (forceFull || camDistSq <= 22f * 22f)
                targetInterval = 1;
            else if (camDistSq <= 38f * 38f)
                targetInterval = 2;
            else
                targetInterval = (AssignedSiegeRole == SiegeRole.ReserveBlock && _currentState is "idle" or "guard_up") ? 6 : 4;

            if (targetInterval == _animLodInterval) return;
            _animLodInterval = targetInterval;
            if (targetInterval <= 1)
            {
                if (_animLodAccum > 0.0001f && _anim.gameObject.activeInHierarchy)
                {
                    _anim.Update(_animLodAccum);
                }
                _animLodAccum = 0f;
                _animPoseDirty = false;
                if (!_anim.enabled) _anim.enabled = true;
            }
            else
            {
                if (_anim.enabled) _anim.enabled = false;
            }
        }

        private void RestoreFullRateAnimator()
        {
            if (_animLodInterval <= 1) return;
            _animLodInterval = 1;
            if (_anim != null)
            {
                if (_animLodAccum > 0.0001f && _anim.gameObject.activeInHierarchy)
                    _anim.Update(_animLodAccum);
                _animLodAccum = 0f;
                _animPoseDirty = false;
                if (!_anim.enabled) _anim.enabled = true;
            }
        }

        public void ApplyUnitProfile(TroopKind kind, float hpBonus, float rangeMult, float speedMult, Color? factionColor = null)
        {
            ApplyUnitProfile(kind, TroopLoadout.Official(kind), hpBonus, rangeMult, speedMult, factionColor);
        }

        internal void ApplyUnitProfile(TroopKind kind, in TroopLoadout loadout, float hpBonus, float rangeMult, float speedMult, Color? factionColor, float? fixedHp = null)
        {
            SourceTroopKind = kind;
            UnitDef def = CampaignCatalog.Units[(int)kind];
            if (!IsBoss && !fixedHp.HasValue) DisplayName = def.Name;
            Armor = def.Armor;
            _customDefense = 0f;
            float basePace = def.Branch == Branch.Cavalry ? 224f : 115f;
            _unitSpeedMult = Mathf.Clamp(speedMult * def.Speed / basePace, .5f, 1.85f);
            _unitRangeMult = Mathf.Clamp(rangeMult, 0.7f, 1.6f);
            if (!IsBoss)
            {
                float scaledHp = fixedHp ?? Mathf.Max(48f, def.BattleHp + hpBonus);
                MaxHp = scaledHp;
                Hp = scaledHp;
                IsElite = def.Heavy || kind == TroopKind.Vanguard || kind == TroopKind.Ranger || kind == TroopKind.Scout || kind == TroopKind.Tiger || kind == TroopKind.Sentinel;
            }
            if (factionColor.HasValue) TeamColor = factionColor.Value;
            BindLoadout(loadout);
        }

        private void BindLoadout(in TroopLoadout loadout)
        {
            if (IsBoss) return;
            _loadout = loadout;
            _motionKit = loadout.Kit;
            Role = loadout.Role;
            WeaponTier = loadout.WeaponTier;
            ShieldTier = loadout.ShieldTier;
            _guardPoise = GuardCapacity;
            if (_anim == null || !_anim.isHuman) ConfigureModularAttachments();
            ApplyWeaponMoveset(loadout.Moveset);
            RestoreTroopMotion();
        }

        private float _customDefense;

        public void ApplyCustomTroop(CustomTroopDef def)
        {
            if (def == null) return;
            def.EnsureEquipDefaults();
            def.Clamp();
            var b = def.SyncFromEquipment(updateLook: false);
            ApplyCustomTroop(def, b, TroopLoadout.Custom(def, b), null);
        }

        internal void ApplyCustomTroop(CustomTroopDef def, in UnitStatBreakdown b, in TroopLoadout loadout, Color? factionColor)
        {
            SourceTroopKind = def.templateKind;
            DisplayName = def.name;
            MaxHp = b.FinalHp;
            Hp = b.FinalHp;
            _unitSpeedMult = b.FinalSpeedMult;
            _unitRangeMult = 1f;
            _customDefense = b.FinalDefense;
            Armor = b.ArmorTier;
            IsElite = b.Heavy;
            if (factionColor.HasValue) TeamColor = factionColor.Value;
            if (def.colorIndex > 0)
            {
                TeamColor = def.Tint;
                ArmorColor = def.Tint;
            }
            BindLoadout(loadout);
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
        internal bool UsesHumanoid { get; private set; }
        private Renderer[] _renderers;
        private bool[] _isBodyRenderer;
        private Color[][] _origColors;
        private Material[][] _baseSharedMats;
        private bool _hasFlashMpb;
        private bool _usesSoldierShader;
        private bool _castingShadow = true;
        private Vector3 _groundSample, _mountNormal;
        internal Vector3 MountGroundNormal(Vector3 p)
        {
            if (_mountNormal.y <= 0 || (_groundSample - p).sqrMagnitude > 1f)
            {
                _groundSample = p;
                _mountNormal = BattleTerrainHeight.SampleNormal(p.x, p.z);
            }
            return _mountNormal;
        }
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
        private int _lastMoveFrame;
        private float _hoofDustTimer;
        private float _wedgeSteerTimer;
        private Vector2 _cachedWedgeSteer;
        private static readonly List<BattleSoldier> s_chargeCandidates = new(24);
        public Vector3 Velocity => Time.frameCount - _lastMoveFrame <= 1 ? _lastVelocity : Vector3.zero;
        private bool HoldPike => !IsMounted && _order == ArmyOrder.Hold && Loadout == 1;
        internal bool CanBrace => HoldPike && _guardBrokenTimer <= 0f && _knockdownPhase == 0 && Velocity.sqrMagnitude < 2.25f;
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
        private bool _movingShot;
        private Vector3 _shotBearing;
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
            _rampReleasedOnDeath = false;
            _entityHash = GetEntityId().GetHashCode();
            _animLodInterval = 1;
            _animLodAccum = 0f;
            _animPoseDirty = false;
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

            if (!_anim) _anim = GetComponentInChildren<Animator>(true);
            if (_anim == null || !_anim.isHuman) ConfigureModularAttachments();
            UsesHumanoid = _anim && _anim.isHuman;
            _renderers = GetComponentsInChildren<Renderer>(!UsesHumanoid);
            _isBodyRenderer = new bool[_renderers.Length];
            _origColors = new Color[_renderers.Length][];
            _baseSharedMats = new Material[_renderers.Length][];
            _hasFlashMpb = false;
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
                _isBodyRenderer[i] = r is SkinnedMeshRenderer && (_troopPalette || r.gameObject.name.StartsWith("Soldier_Body", System.StringComparison.OrdinalIgnoreCase));
                Material[] sms = r.sharedMaterials;
                _baseSharedMats[i] = sms;
                _origColors[i] = new Color[sms.Length];
                for (int m = 0; m < sms.Length; m++)
                {
                    Material sm = sms[m];
                    if (sm != null && sm.HasProperty(IdSoldierData)) _usesSoldierShader = true;
                    _origColors[i][m] = (sm != null && sm.HasProperty("_BaseColor")) ? sm.GetColor("_BaseColor") : Color.white;
                }
            }
            if (!_usesSoldierShader) SyncSharedBaseMaterials();
            ApplyShaderProperties(0f);

            if (_anim != null)
            {
                _anim.applyRootMotion = false;
                _anim.speed = AnimSpeed;
                if (!IsBoss) _anim.cullingMode = AnimatorCullingMode.CullCompletely;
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
            if (IsBoss || IsUsingBat == useBat) return;
            if (_visualRoot == null && (_renderers == null || _renderers.Length == 0)) return;
            IsUsingBat = useBat;
            if (_visualRoot != null)
            {
                _visualRoot.SetActive(!useBat);
            }
            else
            {
                if (_renderers != null)
                {
                    for (int i = 0; i < _renderers.Length; i++)
                        if (_renderers[i] != null) _renderers[i].enabled = !useBat;
                }
                if (_anim != null) _anim.enabled = !useBat;
            }
            if (_aiHorse != null && _aiMount != null && IsAlive)
            {
                _aiHorse.gameObject.SetActive(_aiHorseVisible);
                if (_aiHorse.TryGetComponent<MarchHorse>(out var kit) && kit.barding)
                    kit.barding.enabled = !useBat;
            }
            if (!useBat)
            {
                RestoreFullRateAnimator();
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
            // Dedicated siege engine crew IGNORE global Charge/Follow/Hold orders so engines never stall!
            if (AssignedSiegeRole is SiegeRole.RammerInnerOperator or SiegeRole.RammerOuterEscort or SiegeRole.OtherEngineOperator)
                return;
            _order = order;
            if (order == ArmyOrder.Hold && !_hasCustomFormation) _homePos = transform.position;
            if (order != ArmyOrder.Hold) _hasCustomFormation = false;
            _senseTimer = (_seed * 7 % 13) * 0.01f;
            _enemy = null;
        }

        private BattleSoldier SenseEnemy(float dt)
        {
            // Stagger rear-guard ReserveBlock AI sensing heavily (every 5 frames) so 400 idle troops cost near-zero CPU!
            if (AssignedSiegeRole == SiegeRole.ReserveBlock && !SiegeReserveReleased && (Time.frameCount % 5) != (_seed % 5))
                return _enemy;
            _senseTimer -= dt;
            if (_senseTimer > 0f && (_enemy == null || _enemy.IsAlive)) return _enemy;

            // Stagger long-range scans (scale interval when crowds grow very large for smooth mobile FPS).
            int totalUnits = _battle != null ? _battle.AllSoldiers.Count : 0;
            float crowdScale = totalUnits > 220 ? Mathf.Clamp(totalUnits / 200f, 1f, 3.2f) : 1f;
            _senseTimer = (0.115f + (_seed % 7) * 0.011f) * crowdScale;
            float range = (Role == SoldierRole.Archer ? Mathf.Max(28f, BowRange) : (IsBoss ? 34f : 24f));
            if (IsAlly && _order == ArmyOrder.Charge) range = BattleTerrainHeight.ActiveWorldSize * 1.5f;
            // Strict Attacking Archer Target Priority in City Siege: Wall Defenders > Near-Gate > Ground!
            if (IsAlly && Role == SoldierRole.Archer && BattleTerrainHeight.WallBoxes.Count > 0 && _battle != null)
            {
                float r2 = Mathf.Max(28f, BowRange) * Mathf.Max(28f, BowRange);
                BattleSoldier bestWall = null; float bestWallSq = float.MaxValue;
                BattleSoldier bestGate = null; float bestGateSq = float.MaxValue;
                BattleSoldier bestAny = null; float bestAnySq = float.MaxValue;
                Vector3 myP = transform.position;
                var crowd = _battle.Crowd;
                var gates = BattleTerrainHeight.GateCenters;
                int gateCount = gates.Count;
                if (crowd != null && crowd.HasSpatialGrid)
                {
                    int ec = crowd.AliveEnemyCount;
                    for (int i = 0; i < ec; i++)
                    {
                        var e = crowd.GetAliveEnemy(i);
                        if (e == null || !e.IsAlive) continue;
                        Vector3 ep = crowd.GetAliveEnemyPosition(i);
                        float dx = ep.x - myP.x;
                        float dz = ep.z - myP.z;
                        float sq = dx * dx + dz * dz;
                        if (sq > r2) continue;
                        if (e.IsOnWall)
                        {
                            if (sq < bestWallSq) { bestWallSq = sq; bestWall = e; }
                        }
                        else
                        {
                            bool nearGate = false;
                            for (int g = 0; g < gateCount; g++)
                            {
                                Vector3 gp = gates[g];
                                float gx = ep.x - gp.x;
                                float gz = ep.z - gp.z;
                                if (gx * gx + gz * gz <= 10f * 10f) { nearGate = true; break; }
                            }
                            if (nearGate && sq < bestGateSq) { bestGateSq = sq; bestGate = e; }
                            if (sq < bestAnySq) { bestAnySq = sq; bestAny = e; }
                        }
                    }
                }
                else
                {
                    var all = _battle.AllSoldiers;
                    for (int i = 0; i < all.Count; i++)
                    {
                        var e = all[i];
                        if (e == null || !e.IsAlive || e.IsAlly) continue;
                        Vector3 ep = e.transform.position;
                        float dx = ep.x - myP.x;
                        float dz = ep.z - myP.z;
                        float sq = dx * dx + dz * dz;
                        if (sq > r2) continue;
                        if (e.IsOnWall)
                        {
                            if (sq < bestWallSq) { bestWallSq = sq; bestWall = e; }
                        }
                        else
                        {
                            bool nearGate = false;
                            for (int g = 0; g < gateCount; g++)
                            {
                                Vector3 gp = gates[g];
                                float gx = ep.x - gp.x;
                                float gz = ep.z - gp.z;
                                if (gx * gx + gz * gz <= 10f * 10f) { nearGate = true; break; }
                            }
                            if (nearGate && sq < bestGateSq) { bestGateSq = sq; bestGate = e; }
                            if (sq < bestAnySq) { bestAnySq = sq; bestAny = e; }
                        }
                    }
                }
                _enemy = bestWall ?? bestGate ?? bestAny;
                return _enemy;
            }
            _enemy = _battle?.Crowd?.FindOpponent(transform.position, IsAlly, range);
            return _enemy;
        }

        public void TriggerLocalHitStop(float duration)
        {
            if (IsBoss && duration < 0.04f) return;
            RestoreFullRateAnimator();
            float clamped = Mathf.Clamp(duration, 0.04f, 0.055f);
            if (_localHitStopTimer <= 0f)
            {
                _savedAnimSpeed = Mathf.Max(.25f, _anim && !IsUsingBat ? _anim.speed : AnimSpeed);
                if (_anim != null && !IsUsingBat) _anim.speed = 0.02f;
            }
            _localHitStopTimer = Mathf.Max(_localHitStopTimer, clamped);
        }

        public bool TakeHit(Vector3 dir, float dmg, bool fromHero = false, float knockMult = 1f, string hitAnim = "hit_right", float jitterAmt = 0.06f, ItemTier attackerWeaponTier = ItemTier.T2, bool isHeavy = false, StrikeKind? strike = null)
        {
            LastBlockResult = BlockResult.None;
            if (!IsAlive) return false;
            var formBonus = CampaignCatalog.GetFormationBonus(ActiveFormation);
            bool isProjStrike = strike is StrikeKind.Arrow or StrikeKind.Bolt;
            dmg *= isProjStrike ? formBonus.ProjectileTakenMult : formBonus.DefenseTakenMult;
            RestoreFullRateAnimator();
            Vector3 flatDir = new Vector3(dir.x, 0f, dir.z);
            Vector3 knockDirN = flatDir.sqrMagnitude > 0.0001f ? flatDir.normalized : -transform.forward;

            // --- Frontal Block, Shield Poise & Weapon-vs-Shield Tier Guard Break ---
            if (!IsMounted && _guardBrokenTimer <= 0f && _knockdownPhase == 0 && !_pendingAttack && !_pendingArrow)
            {
                bool canShieldBlock = _movesetKind == WeaponMovesetKind.OneHandShield && _currentState is "idle" or "walk" or "charge" or "guard_up" or "guard_hit";
                bool canParry = _movesetKind is WeaponMovesetKind.TwoHandHeavy or WeaponMovesetKind.Polearm && _currentState is "idle" or "guard_up" or "guard_hit";
                if (strike is StrikeKind.Arrow or StrikeKind.Bolt) canParry = false;
                bool frontal = Vector3.Dot(transform.forward, -knockDirN) >= 0.35f;
                if (frontal && (canShieldBlock || canParry))
                {
                    int defTier = canShieldBlock ? Mathf.Max(1, (int)ShieldTier) : Mathf.Max(1, (int)WeaponTier);
                    int tierDelta = (int)attackerWeaponTier - defTier;
                    float poiseCost = Mathf.Clamp(23f + 10f * tierDelta, 13f, 56f);
                    if (isHeavy) poiseCost *= 1.85f;
                    if (strike is StrikeKind.Axe or StrikeKind.Hammer) poiseCost *= 1.58f;
                    if (strike == StrikeKind.Arrow) poiseCost *= .55f;
                    if (strike == StrikeKind.Bolt) poiseCost *= 1.20f;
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
                    }
                }
            }

            // Keep scripted collisions and siege splash on their own damage curves.
            if (strike.HasValue && HasLoadout)
            {
                float resistance = TroopLoadout.Resistance(CampaignCatalog.Armors[(int)Armor], strike.Value);
                // Custom gear already contributes flat defense through its individual armor pieces.
                dmg *= 1f - resistance * (_customDefense > 0f ? .25f : .60f);
            }
            if (_customDefense > 0f) dmg *= 100f / (100f + _customDefense);
            Hp -= dmg;
            bool lethal = Hp <= 0f;
            // A lethal chip hit falls through to death without applying defense and damage twice.
            if (!lethal && LastBlockResult == BlockResult.Blocked)
            {
                _knockVel = knockDirN * (7.4f * (IsBoss ? .20f : .45f) * knockMult);
                _guardHitAnimTimer = .22f;
                _actionLockTimer = Mathf.Max(_actionLockTimer, .16f);
                if (fromHero) _hero?.ReleaseAttackSlot(this);
                PlayState("guard_hit", .04f, true);
                return false;
            }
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
                if (IsRepresentativeBoss && !IsAlly)
                    _battle?.NotifyBossDefeated(this);
                if (IsBoss)
                {
                    _deathTimer = 3.6f;
                    PlayState("fall", 0.06f, true);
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

        private WeaponMovesetDef _troopMoveset;
        private WeaponMovesetKind _movesetKind = WeaponMovesetKind.OneHandBlade;
        private StrikeKind MeleeStrike => HasLoadout ? _loadout.Strike : _movesetKind switch
        {
            WeaponMovesetKind.Polearm => StrikeKind.Polearm,
            WeaponMovesetKind.TwoHandHeavy => StrikeKind.GreatBlade,
            WeaponMovesetKind.Unarmed => StrikeKind.Fist,
            _ => Role == SoldierRole.Spearman ? StrikeKind.Polearm : StrikeKind.Blade
        };

        public void ApplyWeaponMoveset(WeaponMovesetKind kind)
        {
            _movesetKind = kind;
            if (kind == WeaponMovesetKind.OneHandShield && ShieldTier == 0) ShieldTier = ItemTier.T2;
            if (_anim == null || !_anim.isHuman) return;
            var lib = _battle ? _battle.Movesets : WeaponMovesetLibrary.Load();
            _troopMoveset = lib != null ? lib.Get(kind) : null;
            if (_troopMoveset != null && _troopMoveset.overrideController != null)
            {
                AnimatorHotSwap.Swap(_anim, _troopMoveset.overrideController);
            }
            SyncUpperBodyAdvanceLayer(_currentState, 0f);
        }

        public void ApplyFactionTint(bool isAlly)
        {
            if (_usesSoldierShader || _renderers == null || _mpb == null) return;
            Color team = Color.Lerp(TeamColor, isAlly ? new Color(.24f, .80f, .74f) : new Color(.94f, .36f, .27f), .28f);
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_origColors[i] == null || _renderers[i] is not SkinnedMeshRenderer) continue;
                // Single-mesh soldiers get a light team cast. On modular rigs only dye textiles.
                string part = _renderers[i].name;
                bool trim = part.Contains("Chr_BackAttachment_") || part.Contains("Chr_ShoulderAttach");
                bool tunic = part.Contains("Chr_Torso") || part.Contains("Chr_Hips");
                if (_troopPalette && !trim && !tunic && part != "UniformBody") continue;
                Color dye = trim ? TeamColor : team;
                float strength = trim ? .84f : part == "UniformBody" ? .14f : .23f;
                for (int m = 0; m < _origColors[i].Length; m++)
                    _origColors[i][m] = Color.Lerp(_origColors[i][m], dye, strength);
            }
            SyncSharedBaseMaterials();
            ApplyShaderProperties(HitFlash01);
        }

        private void SyncSharedBaseMaterials()
        {
            if (_usesSoldierShader || _renderers == null || _baseSharedMats == null || _origColors == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                Material[] baseMats = _baseSharedMats[i];
                Color[] colors = _origColors[i];
                if (r == null || r is TrailRenderer || baseMats == null || colors == null) continue;
                Texture pal = (_troopPalette && (_isBodyRenderer[i] || r == _paletteShield)) ? _troopPalette : null;
                Material[] current = r.sharedMaterials;
                bool changed = false;
                for (int m = 0; m < baseMats.Length && m < colors.Length && m < current.Length; m++)
                {
                    Material resolved = SoldierMaterialCache.GetOrCreate(baseMats[m], pal, colors[m]);
                    if (current[m] != resolved)
                    {
                        current[m] = resolved;
                        changed = true;
                    }
                }
                if (changed) r.sharedMaterials = current;
            }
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

            // Keep idle soldiers 100% MPB-free so ALL 1,688+ renderers stay on URP SRP Batcher!
            // Only attach a temporary MPB during the brief 0.12s hit-flash, then clear back to null.
            if (flash01 <= 0.001f)
            {
                if (!_hasFlashMpb) return;
                _hasFlashMpb = false;
                for (int i = 0; i < _renderers.Length; i++)
                {
                    Renderer r = _renderers[i];
                    if (r == null || r is TrailRenderer) continue;
                    r.SetPropertyBlock(null);
                }
                return;
            }

            _hasFlashMpb = true;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null || r is TrailRenderer || _origColors[i] == null) continue;
                for (int m = 0; m < _origColors[i].Length; m++)
                {
                    _mpb.Clear();
                    _mpb.SetColor("_BaseColor", Color.Lerp(_origColors[i][m], Color.white, flash01 * .85f));
                    if (flash01 > .01f) _mpb.SetColor("_EmissionColor", Color.white * (flash01 * 2.4f));
                    r.SetPropertyBlock(_mpb, m);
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

            if (!frozenByHitStop)
            {
                AnimStateTime += dt;
                UpdateMotionBlend(dt);
                if (_animLodInterval > 1 && _anim != null && !_anim.enabled && !IsUsingBat)
                {
                    _animLodAccum += dt;
                    if (_animPoseDirty || ((Time.frameCount + _seed) % _animLodInterval) == 0)
                    {
                        _anim.Update(_animLodAccum);
                        _animLodAccum = 0f;
                        _animPoseDirty = false;
                    }
                }
            }
            if (_riderSwingTime > 0) _riderSwingTime -= dt;
            if (!IsAlive)
            {
                RestoreFullRateAnimator();
                if (!_rampReleasedOnDeath)
                {
                    _rampReleasedOnDeath = true;
                    BattleTerrainHeight.ReleaseSingleFileRamp(_entityHash != 0 ? _entityHash : (_entityHash = GetEntityId().GetHashCode()));
                }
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
            else if (IsOnWall && !IsOnRamp && !BattleTerrainHeight.IsPointSupportedByWall(transform.position))
            {
                // Supporting wall destroyed underneath stationary soldier -> drop safely to ground y = 0!
                IsOnWall = false;
                Vector3 dp = transform.position;
                dp.y = BattleTerrainHeight.SampleHeight(dp.x, dp.z);
                transform.position = dp;
            }

            if (_pendingAttack)
            {
                if (_pendingTargetHero && !IsAlly && !_pendingIsSlam && _hero && _hero.IsAlive &&
                    _pendingWindup > .105f && _pendingWindup - dt <= .105f)
                    _battle?.Audio?.PlayIncomingSwing(MeleeStrike, ChestPoint, _hero.ChestPoint);
                _pendingWindup -= dt;
                if (_pendingWindup <= 0f)
                {
                    _pendingAttack = false;
                    ResolvePendingMelee();
                }
            }
            if (_movingShot)
            {
                if (IsMounted && _order == ArmyOrder.Charge && (_pendingArrow || _currentState == "bow_fire") &&
                    _actionLockTimer > 0f && MountKinematics.CanChargeAt(transform.position, _pendingArrowPos))
                {
                    if (_pendingArrowTargetHero && _hero) _pendingArrowPos = _hero.transform.position;
                    else if (_pendingArrowTargetSoldier) _pendingArrowPos = _pendingArrowTargetSoldier.transform.position;
                    RidePastTarget(_pendingArrowPos, dt);
                }
                else _movingShot = false;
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
            else if (_guardPoise < GuardCapacity && _guardBrokenTimer <= 0f)
            {
                float regen = HasLoadout ? CampaignCatalog.Armors[(int)Armor].PostureRegen : 24f;
                _guardPoise = Mathf.Min(GuardCapacity, _guardPoise + regen * dt);
            }

            if (_guardBrokenTimer > 0f)
            {
                _guardBrokenTimer -= dt;
                if (_guardBrokenTimer <= 0f && _guardPoise <= 0f) _guardPoise = GuardCapacity * .6f;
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
                float minimum = IsOnWall ? 0.5f : (kit == 7 ? 9f : mobile ? 3f : 6.5f);
                bool ridingPast = mobile && _order == ArmyOrder.Charge && dist <= BowRange && dist > .05f
                    && MountKinematics.CanChargeAt(transform.position, combatTarget.position);
                if (ridingPast)
                {
                    RidePastTarget(combatTarget.position, dt);
                    if (_attackCooldown > 0f || dist < minimum || Vector3.Dot(transform.forward, _shotBearing) < -.49f)
                    {
                        PlayState("charge", .12f, false);
                        return;
                    }
                }
                if (dist >= minimum && dist <= BowRange && _attackCooldown <= 0f)
                {
                    _movingShot = ridingPast;
                    if (!ridingPast && dist > .05f) transform.rotation = Quaternion.LookRotation(toTarget / dist);
                    _pendingArrow = true;
                    _pendingWindup = HasLoadout ? _loadout.Windup : .72f;
                    _pendingArrowPos = combatTarget.position + Vector3.up * 0.1f;
                    _pendingArrowTargetHero = targetingHero;
                    _pendingArrowTargetSoldier = enemy;
                    _actionLockTimer = _pendingWindup + (_loadout.Bolt ? .36f : .29f);
                    _attackCooldown = (HasLoadout ? _loadout.Cooldown : Random.Range(1.9f, 2.7f))
                        * CampaignCatalog.GetFormationBonus(ActiveFormation).RangedCooldownMult;
                    if (IsMounted && !ridingPast) _aiHorse.UpdatePose(0,0,0,false);
                    PlayState(_loadout.Bolt ? "bow_aim" : "bow_draw", 0.08f, true);
                    if (kit == 7)
                        _battle?.Feedback?.SpawnTelegraphRing(_pendingArrowPos, 2.4f, _pendingWindup, new Color(1f, 0.28f, 0.14f, 0.92f));
                    return;
                }
                if (kit == 7 && dist <= BowRange) { PlayState("idle",.12f,false); return; }
                // Wall-garrisoned archers hold their parapet firmly instead of backing off into stairs!
                if (IsOnWall)
                {
                    if (dist > 0.05f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 8f * dt);
                    _battle?.Crowd?.SetAgentPrefVelocity(this, Vector3.zero, 3.5f, false, false);
                    PlayState("guard_up", 0.14f, false);
                    return;
                }
                if (dist < 7.0f)
                {
                    Vector3 away = dist > 0.05f ? -toTarget / dist : Vector3.forward;
                    Vector3 prefAway = away * 3.6f;
                    Vector3 moveVel = prefAway;
                    if (_battle?.Crowd != null && _battle.Crowd.IsOrcaReady)
                    {
                        _battle.Crowd.SetAgentPrefVelocity(this, prefAway, 4.4f, IsInChokePoint(), false);
                        if (_battle.Crowd.TryGetSolvedVelocity(this, out Vector3 ov)) moveVel = ov;
                    }
                    else
                    {
                        moveVel = (away + ComputeSeparation() * 0.5f).normalized * 3.6f;
                    }
                    Vector3 moveDir = moveVel; moveDir.y = 0f;
                    if (moveDir.sqrMagnitude > 0.01f)
                    {
                        moveDir.Normalize();
                        MoveAndGround(transform.position + moveVel * dt);
                        if (IsMounted) _aiHorse.UpdatePose(moveVel.magnitude, 0, 0, false);
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 8f * dt);
                    }
                    PlayState("charge", 0.12f, false);
                    return;
                }
                if (dist <= BowRange * .93f)
                {
                    if (IsMounted) _aiHorse.UpdatePose(0,0,0,false);
                    _battle?.Crowd?.SetAgentPrefVelocity(this, Vector3.zero, 3.5f, false, false);
                    if (dist > 0.05f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toTarget / dist), 8f * dt);
                    PlayState("guard_up", 0.14f, false);
                    return;
                }
            }

            Vector3 desiredPos = _homePos;
            bool sprinting = false;

            SiegeController siege = _battle != null ? _battle.ActiveSiege : null;
            if (AssignedSiegeRole != SiegeRole.None && IsAlly && !IsOnWall && !IsOnRamp)
            {
                bool combatClose = combatTarget != null && (combatTarget.position - transform.position).sqrMagnitude <= (AssignedSiegeRole == SiegeRole.RammerOuterEscort ? 4.2f * 4.2f : 3.2f * 3.2f);
                if (AssignedSiegeRole is SiegeRole.RammerInnerOperator or SiegeRole.RammerOuterEscort or SiegeRole.OtherEngineOperator)
                {
                    if (combatClose && AssignedSiegeRole != SiegeRole.RammerInnerOperator)
                    {
                        desiredPos = combatTarget.position;
                        sprinting = true;
                    }
                    else
                    {
                        desiredPos = AssignedSiegeSlotPos;
                        sprinting = (desiredPos - transform.position).sqrMagnitude > 4.5f * 4.5f;
                    }
                }
                else if (AssignedSiegeRole == SiegeRole.ArcherSupport)
                {
                    // The allocator advances the firing line once infantry secure the gate.
                    desiredPos = AssignedSiegeSlotPos;
                    sprinting = (desiredPos - transform.position).sqrMagnitude > 4.0f * 4.0f;
                }
                else if (AssignedSiegeRole == SiegeRole.ReserveBlock)
                {
                    // Band 3 (32~48m from outer wall): stand motionless in crisp battalion ranks until drafted!
                    desiredPos = AssignedSiegeSlotPos;
                    sprinting = (desiredPos - transform.position).sqrMagnitude > 6.0f * 6.0f;
                    if ((desiredPos - transform.position).sqrMagnitude <= 0.48f * 0.48f)
                    {
                        _battle?.Crowd?.SetAgentPrefVelocity(this, Vector3.zero, 3.2f, false, false);
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(Vector3.forward), 8f * dt);
                        PlayState("guard_up", 0.16f, false);
                        return;
                    }
                }
                else if (AssignedSiegeRole is SiegeRole.ClimbQueue or SiegeRole.GateAssault)
                {
                    desiredPos = AssignedSiegeSlotPos;
                    sprinting = true;
                }
                else if (AssignedSiegeRole == SiegeRole.BreachStormer)
                {
                    // Wave-gated breach stormer (max 50/gate): rush straight through assigned gate/breach!
                    desiredPos = AssignedSiegeSlotPos;
                    sprinting = true;
                }
                else if (AssignedSiegeRole == SiegeRole.InsideAssault)
                {
                    // Engage local defenders, otherwise press on to the keep instead of returning to spawn.
                    Vector3 current = transform.position;
                    bool nearby = combatTarget && (combatTarget.position - current).sqrMagnitude <= 10f * 10f &&
                        Mathf.Abs(current.y - combatTarget.position.y) < 2.2f &&
                        !BattleTerrainHeight.IsSegmentBlockedByWall(current, combatTarget.position);
                    desiredPos = _battle.SiegeKeep ?? current;
                    if (_battle.InnerGate is Vector3 gate && current.z < gate.z + 5f)
                    {
                        float lane = (_seed % 5 - 2) * .65f;
                        if (!_battle.InnerOpen)
                        {
                            float flank = (_seed % 2 == 0 ? -1f : 1f) * (4f + _seed % 4 * 1.45f);
                            desiredPos = gate + (_seed % 4 == 0 ? new Vector3(lane, 0f, -1.6f)
                                : new Vector3(flank, 0f, -4f - _seed % 5 * 1.6f));
                        }
                        else
                        {
                            bool approach = current.z < gate.z - 3f && Mathf.Abs(current.x - gate.x) > 2f;
                            desiredPos = gate + new Vector3(lane, 0f, approach ? -2.4f : 6f);
                        }
                    }
                    if (nearby) desiredPos = combatTarget.position;
                    sprinting = Role != SoldierRole.Archer;
                }
                else if (combatTarget != null)
                {
                    desiredPos = combatTarget.position;
                    sprinting = Role != SoldierRole.Archer;
                }
            }
            else if (IsAlly || (_order == ArmyOrder.Hold && _battle?.Tactical?.IsLabBattle == true))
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
                    if (!HoldPike && combatTarget != null && (combatTarget.position - _homePos).sqrMagnitude < 4.5f * 4.5f)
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
            // Open-field charging cavalry execute RunAiCharge pass-through; inside walled cities (WallBoxes.Count > 0),
            // cavalry funnel through gates/breaches and fight defenders in melee instead of slamming stone walls!
            bool cavalryBreakthrough = IsMounted && _order == ArmyOrder.Charge && _aiMount != null
                && MountKinematics.CanChargeAt(transform.position, desiredPos);
            bool targetOnWall = combatTarget != null && (targetingHero ? (_hero != null && _hero.IsOnWall) : (enemy != null && enemy.IsOnWall));
            bool verticalMismatch = combatTarget != null && Mathf.Abs(combatTarget.position.y - transform.position.y) > 2.2f;
            bool onLadderNow = IsOnRamp && !IsMounted && BattleTerrainHeight.GetRampClimbSpeed(transform.position, out bool isLadChk, out _) >= 0f && isLadChk;
            if (!cavalryBreakthrough && !onLadderNow && Role != SoldierRole.Archer && combatTarget != null && !verticalMismatch && (!IsAlly || sprinting || _order == ArmyOrder.Hold))
            {
                Vector3 toTarget = combatTarget.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                float meleeRange = MeleeReach;
                if (!targetingHero || IsBoss) _hero?.ReleaseAttackSlot(this);
                if (dist <= meleeRange && CanReachMelee(combatTarget.position))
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
                        float sideDot = Vector3.Dot(transform.right, orbitDir);
                        float fwdDot = Vector3.Dot(transform.forward, orbitDir);
                        string orbitAnim = Mathf.Abs(sideDot) > Mathf.Abs(fwdDot)
                            ? (sideDot > 0f ? "strafe_right" : "strafe_left")
                            : "walk";
                        PlayState(orbitAnim, 0.14f, false);
                        return;
                    }
                    if (_attackCooldown <= 0f)
                    {
                        bool doSlam = false;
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
                            _battle?.Feedback?.SpawnTelegraphGlint(ChestPoint + Vector3.up * .70f + transform.right * .55f, new Color(1f, .24f, .14f, 1f), .52f, 1.55f, transform);
                            _battle?.Audio?.PlayBossTelegraph();
                        }
                        else
                        {
                            _pendingWindup = HasLoadout ? _loadout.Windup : IsBoss ? .34f : .30f;
                            _actionLockTimer = HasLoadout ? Mathf.Min(_loadout.Cooldown - .05f, _pendingWindup + .32f) : IsBoss ? .66f : .58f;
                            _attackCooldown = HasLoadout ? _loadout.Cooldown : IsBoss ? Random.Range(1.05f, 1.45f) : Random.Range(1.15f, 1.85f);
                            string swing = MeleeMotion();
                            PlayState(swing, 0.08f, true);
                            if (_bossTrail != null) _bossTrail.emitting = true;
                            // Crisp weapon-tip parry glint when attacking the hero!
                            if (!IsAlly && targetingHero)
                            {
                                Vector3 glintPos = ChestPoint + Vector3.up * .34f + transform.right * .38f + transform.forward * .32f;
                                _battle?.Feedback?.SpawnTelegraphGlint(glintPos, IsBoss ? new Color(1f, 0.52f, 0.20f, 1f) : new Color(1f, 0.90f, 0.44f, 1f), _pendingWindup, IsBoss ? 1.15f : 0.85f, transform);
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

            // Open-field AI cavalry cycle-charge kinematics (drops cleanly to waypoint logic on bridges/siege/walled cities)
            if (IsMounted && _aiMount != null && BattleTerrainHeight.WallBoxes.Count == 0 && BattleTerrainHeight.ActiveField != BattleFieldKind.Siege)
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
                    ref cPos, desiredPos, combatTarget != null && Role != SoldierRole.Archer && !verticalMismatch, 5.2f * _unitSpeedMult,
                    wedgeSteer, (hAhead - hNow) / 1.4f, (_seed % 2 == 0) ? 1f : -1f,
                    dt, _unitSpeedMult, out wantSwing, MeleeReach, HasLoadout ? _loadout.Windup : .22f);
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
                                _hero.TakeImpact(transform.position, Mathf.Min(hcr.Damage, 26f), StrikeKind.Charge, this);
                                _battle.Feedback?.EmitDust(_hero.transform.position, 6, 1.20f, priority: true);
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
                            bool braced = s.CanBrace;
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
                                bool killed = s.TakeHit(plowDir, hitDmg, false, kMult, "hit_down", 0.14f, attackerWeaponTier: WeaponTier, isHeavy: true, strike: StrikeKind.Charge);
                                if (_battle.Feedback != null && _battle.Feedback.IsNearCamera(s.transform.position, 55f))
                                {
                                    _battle.Feedback.EmitDust(s.transform.position, 3, 1.15f);
                                }
                                s.PresentContact(StrikeKind.Charge, plowDir, true, killed);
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
                        _attackCooldown = HasLoadout ? _loadout.Cooldown : 1f;
                        _pendingAttack = true;
                        _pendingIsSlam = false;
                        _pendingWindup = HasLoadout ? _loadout.Windup : .22f;
                        _pendingTargetHero = targetingHero;
                        _pendingTargetSoldier = enemy;
                        _bossAttackCount++;
                        _riderSwingTime = _pendingWindup + .26f;
                        PlayState(MeleeMotion(), 0.06f, true);
                        if (!IsAlly && targetingHero)
                            _battle?.Feedback?.SpawnTelegraphGlint(ChestPoint + transform.right * .45f + transform.forward * .45f,
                                new Color(1f, .88f, .42f), _pendingWindup, .78f, transform);
                    }
                    return;
                }
            }

            bool routingOnWallStairs = AssignedSiegeRole == SiegeRole.ClimbQueue;
            bool isCrewHolder = IsOnWall && _order == ArmyOrder.Hold && DisplayName == "器械手";
            if (isCrewHolder)
            {
                // Siege crew operators hold position right behind their engine; only fight in melee if boarded!
                PlayState("guard_up", 0.14f, false);
                return;
            }
            bool isSiegeLockedRole = IsAlly && (AssignedSiegeRole == SiegeRole.RammerInnerOperator
                || AssignedSiegeRole == SiegeRole.RammerOuterEscort
                || AssignedSiegeRole == SiegeRole.OtherEngineOperator
                || AssignedSiegeRole == SiegeRole.ReserveBlock
                || AssignedSiegeRole is SiegeRole.ClimbQueue or SiegeRole.GateAssault
                || AssignedSiegeRole == SiegeRole.InsideAssault
                || AssignedSiegeRole == SiegeRole.BreachStormer);
            if (IsAlly && (IsOnWall || IsOnRamp) && !onLadderNow && Role != SoldierRole.Archer &&
                _battle?.ActiveCitySiege != null && (IsOnRamp || !targetOnWall ||
                (combatTarget.position - transform.position).sqrMagnitude > 12f * 12f) &&
                TryDescendCityWall(out Vector3 stairExit))
            {
                desiredPos = stairExit;
                routingOnWallStairs = true;
                sprinting = true;
            }
            else if (!isSiegeLockedRole && !IsMounted && Role != SoldierRole.Archer && combatTarget != null && BattleTerrainHeight.WallRamps.Count > 0)
            {
                bool blockedByClosedWall = IsAlly && !IsOnWall && !IsOnRamp
                    && BattleTerrainHeight.IsSegmentBlockedByWall(transform.position, combatTarget.position, isAttacker: true);
                if (!IsOnWall && !IsOnRamp && (targetOnWall || blockedByClosedWall))
                {
                    // Attacker infantry climbs nearest reachable Siege Tower / Ladder / wall_stairs ramp!
                    if (BattleTerrainHeight.FindNearestWallRampBottom(transform.position, out Vector3 rampBot))
                    {
                        bool clearToRamp = !BattleTerrainHeight.IsSegmentBlockedByWall(transform.position, rampBot, isAttacker: IsAlly);
                        if (clearToRamp)
                        {
                            desiredPos = rampBot;
                            sprinting = true;
                            routingOnWallStairs = clearToRamp;
                        }
                    }
                }
                else if (IsOnWall && !IsOnRamp && !targetOnWall && _order != ArmyOrder.Hold)
                {
                    if (BattleTerrainHeight.FindNearestWallRampTop(transform.position, out Vector3 rampTop))
                    {
                        desiredPos = rampTop;
                        routingOnWallStairs = true;
                    }
                }
            }
            // Optimized Siege AI: Ground defenders hold inside the walls instead of suiciding past closed portcullises!
            if (!IsAlly && Role != SoldierRole.Archer && !IsOnWall && BattleTerrainHeight.WallBoxes.Count > 0 && combatTarget != null)
            {
                if (_battle?.ActiveCitySiege != null && !IsOnRamp && !routingOnWallStairs &&
                    combatTarget.position.z < _battle.SiegeFrontZ && transform.position.z >= _battle.SiegeFrontZ)
                {
                    // Defenders can cross a friendly gate, but should not pursue enemies outside it.
                    desiredPos = _homePos;
                    float best = 18f * 18f;
                    foreach (var gate in BattleTerrainHeight.GateCenters)
                    {
                        if (Mathf.Abs(gate.z - _battle.SiegeFrontZ) > 2.5f) continue;
                        float distance = (transform.position - gate).sqrMagnitude;
                        if (distance >= best) continue;
                        best = distance;
                        desiredPos = gate + new Vector3((_seed % 5 - 2) * 1.2f, 0f, 2.2f + _seed % 3 * 1.3f);
                    }
                    sprinting = false;
                }
                else if (!routingOnWallStairs && BattleTerrainHeight.IsSegmentBlockedByWall(transform.position, combatTarget.position, isAttacker: false))
                {
                    // Rally smartly just inside the nearest gate/breach waiting to intercept!
                    desiredPos = _homePos;
                    sprinting = false;
                }
            }

            // Once the outer road falls, keep a second line behind the closed inner gate.
            if (!IsAlly && !IsBoss && !IsOnWall && !IsOnRamp && !IsMounted &&
                _order == ArmyOrder.Charge && Role != SoldierRole.Archer && _seed % 3 == 0 &&
                _battle != null && _battle.OuterGateOpen && !_battle.InnerOpen &&
                _battle.InnerGate is Vector3 inner && transform.position.z > inner.z &&
                (!combatTarget || combatTarget.position.z < inner.z))
            {
                desiredPos = inner + new Vector3(((_seed / 3) % 7 - 3) * 1.65f, 0f, 3.5f + (_seed / 21 % 3) * 1.8f);
                sprinting = (desiredPos - transform.position).sqrMagnitude > 36f;
                routingOnWallStairs = false;
            }

            bool usedMacroFlow = false;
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
                // Ground attacking units in walled cities use GPU NativeFlowField macro guidance when far from goal!
                bool eligibleForFlow = IsAlly && !IsOnWall && !IsOnRamp && !routingOnWallStairs
                    && BattleTerrainHeight.WallBoxes.Count > 0
                    && (AssignedSiegeRole == SiegeRole.None ||
                        (AssignedSiegeRole == SiegeRole.InsideAssault && !_battle.InnerGate.HasValue && (desiredPos - transform.position).sqrMagnitude > 14f * 14f))
                    && _battle?.Crowd != null
                    && (desiredPos - transform.position).sqrMagnitude > 6.5f * 6.5f;
                if (eligibleForFlow && _battle.Crowd.TrySampleFlowDirection(transform.position, out Vector3 flowDir))
                {
                    desiredPos = transform.position + flowDir * 6.0f;
                    usedMacroFlow = true;
                }
                // Fallback analytical detour when flow field hasn't completed readback yet
                if (!usedMacroFlow && !IsOnWall && !IsOnRamp && !routingOnWallStairs && AssignedSiegeRole != SiegeRole.GateAssault)
                    desiredPos = BattleTerrainHeight.GuideAroundCityWalls(transform.position, desiredPos, isAttacker: IsAlly);
                if (!usedMacroFlow && !routingOnWallStairs)
                    desiredPos = BattleTerrainHeight.WaypointAroundObstacles(transform.position, desiredPos, 0.55f);
            }
            if (IsOnRamp && !IsMounted)
            {
                // Hands on the rungs: climbers cannot swing weapons while scaling a ladder!
                float rampSpd = BattleTerrainHeight.GetRampClimbSpeed(transform.position, out bool climbingNow, out Vector3 ladFwd);
                if (climbingNow)
                {
                    // Never steer sideways off a ladder when the enemy target changes.
                    Vector3 cd = IsAlly || Vector3.Dot(desiredPos - transform.position, ladFwd) >= 0f
                        ? ladFwd : -ladFwd;
                    cd.y = 0f;
                    float cDist = cd.magnitude;
                    float cSpd = rampSpd > 0.01f ? rampSpd : 1.20f;
                    if (cDist > 0.08f)
                    {
                        Vector3 dirC = cd / cDist;
                        MoveAndGround(transform.position + dirC * Mathf.Min(cSpd * dt, cDist));
                        float dotUp = Vector3.Dot(dirC, ladFwd);
                        PlayState(dotUp < -0.15f ? "climb_down" : "climb_up", 0.12f, false);
                    }
                    else
                    {
                        PlayState("climb_idle", 0.14f, false);
                    }
                    // Face straight into the wooden ladder rungs using real HumanM@ClimbLadder01_75 mocap (always upright!).
                    ladFwd.y = 0f;
                    if (ladFwd.sqrMagnitude > 0.0001f)
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(ladFwd.normalized, Vector3.up), 10f * dt);
                    return;
                }
            }

            Vector3 toDest = desiredPos - transform.position;
            toDest.y = 0f;
            float destDist = toDest.magnitude;
            float arrival = _currentState == "idle" ? 0.62f : 0.26f;
            // Calm base queue when a single-file siege ladder ahead is already occupied!
            int myRampId = _entityHash != 0 ? _entityHash : (_entityHash = GetEntityId().GetHashCode());
            if (!IsOnWall && !IsOnRamp && routingOnWallStairs && BattleTerrainHeight.IsLadderOccupiedByOther(desiredPos, myRampId) && destDist <= 2.4f)
            {
                Vector3 qFace = toDest.sqrMagnitude > 0.01f ? toDest.normalized : Vector3.forward;
                qFace.y = 0f;
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(qFace), 6f * dt);
                _battle?.Crowd?.SetAgentPrefVelocity(this, Vector3.zero, 3.5f, true, false);
                PlayState("idle", 0.16f, false);
                return;
            }
            if (destDist > arrival)
            {
                Vector3 dir = toDest / destDist;
                float speed = (sprinting ? (IsBoss ? 4.85f : 4.35f) : 3.05f) * _unitSpeedMult * CampaignCatalog.GetFormationBonus(ActiveFormation).MoveSpeedMult;
                float maxSpd = speed * 1.18f;
                Vector3 moveVel;
                bool useOrca = _battle?.Crowd != null && _battle.Crowd.IsOrcaReady;
                if (useOrca)
                {
                    Vector3 prefVel = dir * Mathf.Min(speed, destDist / Mathf.Max(0.05f, dt));
                    bool inChoke = IsInChokePoint();
                    _battle.Crowd.SetAgentPrefVelocity(this, prefVel, maxSpd, inChoke, cavalryBreakthrough);
                    // Inner 6 rammer operators follow their hull slot directly so crowds NEVER knock them off!
                    if (AssignedSiegeRole == SiegeRole.RammerInnerOperator)
                    {
                        moveVel = prefVel;
                    }
                    else if (_battle.Crowd.TryGetSolvedVelocity(this, out Vector3 orcaVel))
                    {
                        moveVel = orcaVel;
                        // Subtle deterministic lateral tie-breaker if nearly head-on deadlocked
                        if (moveVel.sqrMagnitude < 0.06f && destDist > arrival + 0.4f)
                        {
                            float side = (_seed & 1) == 0 ? 1f : -1f;
                            moveVel = (dir + new Vector3(dir.z * side, 0f, -dir.x * side) * 0.35f).normalized * (speed * 0.35f);
                        }
                    }
                    else
                    {
                        moveVel = prefVel;
                    }
                }
                else
                {
                    Vector3 sep = routingOnWallStairs ? ComputeSeparation() * 0.35f : ComputeSeparation() * 0.95f;
                    Vector3 moveDirFallback = Vector3.ClampMagnitude(dir * Mathf.Min(1f, destDist) + sep, 1f);
                    moveVel = moveDirFallback * speed;
                }
                moveVel.y = 0f;
                if (moveVel.sqrMagnitude < 0.025f)
                {
                    if (IsMounted) _aiHorse.UpdatePose(0, 0, 0, false);
                    PlayState("idle", 0.14f, false);
                    return;
                }
                MoveAndGround(transform.position + Vector3.ClampMagnitude(moveVel * dt, destDist + 0.25f));
                Vector3 lookDir = moveVel;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(lookDir.normalized, Vector3.up), 8f * dt);
                if (IsMounted) _aiHorse.UpdatePose(moveVel.magnitude, 0, 0, false);
                PlayState(sprinting && moveVel.sqrMagnitude > 2.2f ? "charge" : "walk", 0.12f, false);
            }
            else
            {
                if (IsMounted) _aiHorse.UpdatePose(0, 0, 0, false);
                _battle?.Crowd?.SetAgentPrefVelocity(this, Vector3.zero, 3.5f, IsInChokePoint(), false);
                Quaternion targetRot = _hasCustomFormation ? _formationHoldFacing : Quaternion.LookRotation(IsAlly ? Vector3.forward : Vector3.back);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 5f * dt);
                PlayState("idle", 0.16f, false);
            }
        }

        private bool TryDescendCityWall(out Vector3 waypoint)
        {
            waypoint = default;
            Vector3 p = transform.position;
            float best = float.PositiveInfinity;
            foreach (var ramp in BattleTerrainHeight.WallRamps)
            {
                if (ramp.IsSingleFile || ramp.ClimbSpeed > 0f) continue;
                Vector3 top = ramp.GetTopWorld();
                Vector3 bottom = ramp.GetBottomWorld();
                if (bottom.z <= top.z || Mathf.Abs(top.z - p.z) > 8f) continue;
                float distance = (p - top).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                waypoint = IsOnRamp || Mathf.Abs(p.x - top.x) < .6f
                    ? bottom + (bottom - top).normalized * 1.5f : top;
            }
            return best < float.PositiveInfinity;
        }

        private bool CanReachMelee(Vector3 target)
        {
            if (BattleTerrainHeight.WallBoxes.Count == 0) return true;
            Vector3 from = transform.position;
            return Mathf.Abs(from.y - target.y) <= 2.2f &&
                (IsOnWall || IsOnRamp || !BattleTerrainHeight.IsSegmentBlockedByWall(from, target));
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
                    if (hd <= slamR && CanReachMelee(_hero.transform.position))
                    {
                        _hero.TakeImpact(pos, slamDmg, StrikeKind.Hammer, this);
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
                    if (d.sqrMagnitude <= slamR * slamR && CanReachMelee(s.transform.position))
                    {
                        s.TakeHit(d.sqrMagnitude > 0.01f ? d.normalized : transform.forward, slamDmg * 1.15f);
                    }
                }
                return;
            }

            float reach = MeleeReach + (IsMounted ? .45f : .27f);
            float speed = IsMounted ? _aiMount.Speed : 0f;
            if (_pendingTargetHero && _hero != null && _hero.IsAlive)
            {
                Vector3 d = _hero.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude <= reach * reach && CanReachMelee(_hero.transform.position))
                {
                    float dmg = (HasLoadout ? _loadout.ContactDamage(_hero.IsMounted, d.magnitude, speed, !IsMounted) * .55f
                        : IsBoss ? 13f + _wave * 1.5f : 7f + (_wave - 1) * .8f) * CampaignCatalog.GetFormationBonus(ActiveFormation).AttackMult;
                    _hero.TakeImpact(transform.position, dmg, MeleeStrike, this);
                }
            }
            else if (_pendingTargetSoldier != null && _pendingTargetSoldier.IsAlive)
            {
                Vector3 d = _pendingTargetSoldier.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude <= reach * reach && CanReachMelee(_pendingTargetSoldier.transform.position))
                {
                    float dmg = (HasLoadout ? _loadout.ContactDamage(_pendingTargetSoldier.IsMounted, d.magnitude, speed, !IsMounted)
                        : IsBoss ? Random.Range(28f, 38f) : Random.Range(14f, 22f)) * CampaignCatalog.GetFormationBonus(ActiveFormation).AttackMult;
                    bool heavy = _pendingIsSlam || Loadout == 5 || speed > MountKinematics.TopSpeed * .72f;
                    bool killed = _pendingTargetSoldier.TakeHit(d, dmg, attackerWeaponTier: WeaponTier, isHeavy: heavy, strike: MeleeStrike);
                    _pendingTargetSoldier.PresentContact(MeleeStrike, d, heavy, killed);
                }
            }
        }

        private void RidePastTarget(Vector3 target, float dt)
        {
            Vector3 pos = transform.position;
            Vector3 toTarget = target - pos;
            toTarget.y = 0f;
            float distance = toTarget.magnitude;
            _shotBearing = distance > .05f ? toTarget / distance : transform.forward;
            // A left-hand bow clears the horse's neck on its left side. Stagger the lanes.
            float lane = BowRange * (.64f + (_seed & 3) * .04f);
            Vector3 tangent = Vector3.Cross(Vector3.up, _shotBearing);
            Vector3 path = tangent + _shotBearing * Mathf.Clamp((distance - lane) / 5f, -.50f, 1.4f);
            _aiMount.Tick(dt, 0f);
            _aiMount.DriveCharge(ref pos, path.x, path.z, 6.4f * _unitSpeedMult, Vector2.zero, 0f, dt);
            MoveAndGround(pos);
            transform.rotation = Quaternion.Euler(0f, _aiMount.Yaw * Mathf.Rad2Deg, 0f);
            _aiHorse.UpdatePose(_aiMount.Speed, _aiMount.Bank, _aiMount.Lean, false);
        }

        private void ResolvePendingArrow()
        {
            if (!IsAlive || _battle == null) return;
            Vector3 start = ChestPoint + Vector3.up * .24f + (_movingShot ? _shotBearing : transform.forward) * .35f;
            bool stone = false; // Catapults are now wall-mounted engines operated by crew, not walking archer units
            bool isCrossbow = _loadout.Bolt;
            PlayState("bow_fire", .045f, true);
            bool isMountedArcher = Loadout == 6 && IsMounted;

            Vector3 aimPos = _pendingArrowPos;
            Vector3 targetVel = Vector3.zero;
            if (_pendingArrowTargetHero && _hero != null && _hero.IsAlive)
            {
                aimPos = _hero.ChestPoint;
                if (_hero.IsMounted) targetVel = _hero.transform.forward * _hero.MountSpeed;
            }
            else if (_pendingArrowTargetSoldier != null && _pendingArrowTargetSoldier.IsAlive)
            {
                aimPos = _pendingArrowTargetSoldier.ChestPoint;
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
            if (!_movingShot && baseDist > 1f)
            {
                Vector3 toAim = predicted - start;
                toAim.y = 0f;
                if (toAim.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toAim.normalized);
            }

            int count = !HasLoadout && _wave >= 3 ? 2 : 1;
            float dmg = HasLoadout ? _loadout.Damage : 11f + _wave * 1.5f;
            int pierce = Loadout == 7 ? 2 : isCrossbow && WeaponTier >= ItemTier.T4 ? 1 : 0;
            float spread = (isCrossbow ? .30f : flatShot ? .52f : .94f) * (isMountedArcher ? 1.35f : 1f);
            for (int i = 0; i < count; i++)
            {
                Vector3 scatter = i == 0 && !stone
                    ? new Vector3(Random.Range(-spread * 0.5f, spread * 0.5f), 0f, Random.Range(-spread * 0.5f, spread * 0.5f))
                    : new Vector3(Random.Range(-spread, spread), 0f, Random.Range(-spread, spread));
                _battle.FireArrow(start, predicted + scatter, flight, dmg, IsAlly, new Color(1f, 0.42f, 0.18f), pierce, stone, gravity, bolt: isCrossbow, weaponTier: WeaponTier);
            }
            _battle.Audio?.PlayArrowTwangAt(start, isCrossbow);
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
            // Inner 6 Rammer operators are IMMUNE to ordinary allied pushout so crowds NEVER knock them off the hull!
            if (AssignedSiegeRole == SiegeRole.RammerInnerOperator) return Vector3.zero;
            float minSep = IsBoss ? 2.0f : 1.50f;
            // Compress separation inside gatehouses & stair/ladder chokes to maximize throughput!
            if (!IsBoss && IsInChokePoint()) minSep = 0.95f;
            if (_battle.Crowd != null)
            {
                return _battle.Crowd.ComputeSeparation(this, minSep);
            }
            return Vector3.zero;
        }

        private bool IsInChokePoint()
        {
            if (IsOnRamp) return true;
            Vector3 p = transform.position;
            var gates = BattleTerrainHeight.GateCenters;
            for (int i = 0; i < gates.Count; i++)
            {
                float dx = p.x - gates[i].x;
                float dz = p.z - gates[i].z;
                if (dx * dx + dz * dz <= 4.0f * 4.0f) return true;
            }
            return false;
        }

        private void MoveAndGround(Vector3 pos)
        {
            float bound = BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField ? 72f : BattleTerrainHeight.ActiveHalfExtent - 3f;
            pos.x = Mathf.Clamp(pos.x, -bound, bound);
            pos.z = Mathf.Clamp(pos.z, -bound, bound);
            bool onWallOrRamp = false;
            if (BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField)
            {
                ResolveStaticObstacles(ref pos);
            }
            // Enforce soft anti-burial floor around living hero (same elevation plane only) BEFORE final WallBox/BuildingBox pushout!
            if (IsAlive && !IsAlly && _hero != null && _hero.IsAlive && Mathf.Abs(_hero.transform.position.y - pos.y) < 2.0f)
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
            // STRICT FINAL ORDER: AI move/lunge -> separation/anti-burial -> WallBox/BuildingBox min-penetration pushout!
            if (!(BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField))
            {
                int myId = _entityHash != 0 ? _entityHash : (_entityHash = GetEntityId().GetHashCode());
                onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref pos, 0.55f, IsMounted, ref IsOnWall, ref IsOnRamp, entityId: myId);
                BattleTerrainHeight.ConstrainObstacles(ref pos, 0.55f, isAttacker: IsAlly, onWallOrRamp: onWallOrRamp);
                _battle?.ActiveSiege?.ConstrainPosition(ref pos, 0.55f);
                if (onWallOrRamp)
                {
                    onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref pos, 0.55f, IsMounted, ref IsOnWall, ref IsOnRamp, entityId: myId);
                }
            }
            pos.y = onWallOrRamp ? pos.y : BattleTerrainHeight.SampleHeight(pos.x, pos.z);
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
            {
                Vector3 v = (pos - transform.position) / dt;
                v.y = 0f;
                _lastVelocity = Vector3.ClampMagnitude(v, 22f);
                _lastMoveFrame = Time.frameCount;
            }
            transform.position = pos;
            _battle?.Crowd?.SyncAgentPosition(this, pos);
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
            if (IsUsingBat || !IsAnimReady) return;
            bool useGait = IsMounted && IsAlive && _anim.isHuman && stateName != "fall";
            _anim.speed = useGait ? 1f : AnimSpeed;
            int hash = TroopMotionHash();
            if (!useGait || _gaitHash != hash)
            {
                _anim.CrossFadeInFixedTime(hash, fade, 0, 0f);
                _gaitHash = useGait ? hash : 0;
            }
            SyncUpperBodyAdvanceLayer(stateName, fade);
            if (_animLodInterval > 1) _animPoseDirty = true;
        }
    }
}

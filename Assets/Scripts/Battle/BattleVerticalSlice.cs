using System.Collections.Generic;
using System.Diagnostics;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.City;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Mobile Vertical Slice Battle Coordinator:
    /// - Removes static Editor PreviewActors at Play start
    /// - Spawns 3 switchable Hunyuan3D-2 Mini generals with real AnimatorControllers & blade trails
    /// - Spawns opposing formations of real animated Three Kingdoms armored warriors (ZERO capsules!)
    /// - Manages hit spark VFX pool, army orders, and live HUD sync.
    /// </summary>
    public sealed class BattleVerticalSlice : MonoBehaviour
    {
        [SerializeField] private GameObject[] generalPrefabs;
        [SerializeField] private GameObject bossGeneralPrefab;
        [SerializeField] private GameObject allySoldierPrefab;
        [SerializeField] private GameObject enemySoldierPrefab;
        [SerializeField] private GameObject enemyArcherPrefab;
        [SerializeField] private GameObject warHorsePrefab;
        [SerializeField] private Mesh[] batArchetypeMeshes;
        [SerializeField] private Material batSoldierMaterial;
        [SerializeField] private TextAsset batTextureBytes;
        [SerializeField] private TextAsset batMetadataJson;
        [SerializeField] private int alliesCount = 32;
        [SerializeField] private int enemiesCount = 40;

        private QualityManager _quality;
        private MobileTouchHUD _hud;
        private BattleFeedback _feedback;
        private BattleAudio _audio;
        private AudioSettingsPanel _audioPanel;
        private SoldierCrowdManager _crowd;
        private HeroCombatController _hero;
        private ModularHeroAppearance _armory;
        private readonly List<BattleSoldier> _soldiers = new();
        private readonly List<TowerShotEvent> _towerShotScratch = new(16);
        private readonly List<BattleSoldier> _towerTargetScratch = new(16);
        private readonly List<Vector3> _attackerPosScratch = new(64);
        private readonly List<int> _attackerIndexScratch = new(64);
        private readonly List<TowerProjectile> _towerProjectiles = new(24);
        private Material _towerArrowMat;
        private Material _towerBoltMat;
        private Material _towerBoulderMat;
        private float _barricadeTickTimer;
        private float _siegeDmgFxTimer;
        private readonly List<PlacedBuildingRecord> _siegeBuildingScratch = new(64);
        private readonly List<PlacedBuildingRecord> _siegeEnumScratch = new(64);
        private readonly List<BattleSoldier> _nearBuildingAttackers = new(32);
        private readonly List<BattleArrow> _arrowPool = new();
        private Transform _arrowRoot;
        private GameObject _arrowPrefab;
        internal WeaponMovesetLibrary Movesets { get; private set; }

        public int TowerShotsFired { get; private set; }
        public int ActiveTowerProjectileCount => _towerProjectiles.Count;
        public int TowerCrewCount => _towerCrew.Count;
        public int ActiveSiegeEngineCount => _fieldEngines.Count;
        public int DockedSiegeRampCount { get; private set; }
        private readonly Dictionary<int, BattleSoldier> _towerCrew = new();
        private readonly List<FieldSiegeEngine> _fieldEngines = new(4);
        private readonly SiegeRoleAllocator _roleAllocator = new();
        private readonly List<SiegeRoleAllocator.UnitSnapshot> _roleUnitsScratch = new(512);
        private readonly List<SiegeRoleAllocator.EngineSlotState> _roleEnginesScratch = new(8);
        private readonly List<SiegeRoleAllocator.BreachPoint> _roleBreachScratch = new(16);
        public SiegeRoleAllocator RoleAllocator => _roleAllocator;
        private float _gateOilTimer;
        private float _siegeStatusTimer;
        internal bool OuterGateOpen { get; private set; }

        public const int MaxSiegeEngineCrew = 6;
        public const float SiegeCrewRadius = 5.0f;
        private float _crewBannerCooldown;

        private sealed class FieldSiegeEngine
        {
            public int OwnerUid;
            public string Kind; // "rammer" | "siege_tower" | "ladder"
            public GameObject Go;
            public GameObject CrewRing;
            public readonly List<Transform> Wheels = new(6);
            public float WheelRadius = 0.48f;
            public Transform RamLog;
            public Vector3 RamLogRestPos;
            public float LogRecoilTimer;
            public Transform TowerBridge;
            public Quaternion TowerBridgeRestRot;
            public float BridgeDrop01;
            public readonly List<BattleSoldier> Pushers = new(6);
            public readonly List<Vector3> PusherOffsets = new(6);
            public Vector3 TargetPos;
            public float Speed;
            public float Hp;
            public float MaxHp;
            public int CrewCount;
            public bool Docked;
            public bool Destroyed;
            public float SlamTimer;
            public float RampHalfW;
            public float RampHalfLen;
            public Vector3 InitialStart;
            public Vector3 InitialTarget;
        }

        public static float ComputeSiegeCrewSpeedMult(int crew) =>
            SiegeRoleAllocator.ComputeRammerSpeedFactor(crew);

        public static float ComputeRammerSlamDamage(int crew) =>
            SiegeRoleAllocator.ComputeRammerSlamDamage(crew);

        public static float ComputeRammerInterval(int crew) =>
            SiegeRoleAllocator.ComputeRammerInterval(crew);

        public int GetSiegeEngineCrewCount(string kind)
        {
            for (int i = 0; i < _fieldEngines.Count; i++)
                if (_fieldEngines[i].Kind == kind && !_fieldEngines[i].Destroyed) return _fieldEngines[i].CrewCount;
            return 0;
        }

        public GameObject GetSiegeEngineObject(string kind)
        {
            for (int i = 0; i < _fieldEngines.Count; i++)
                if (_fieldEngines[i].Kind == kind && !_fieldEngines[i].Destroyed) return _fieldEngines[i].Go;
            return null;
        }

        private struct TowerProjectile
        {
            public GameObject Go;
            public string DefId;
            public Vector3 Start;
            public Vector3 End;
            public float Elapsed;
            public float Duration;
            public float ArcHeight;
            public float Damage;
            public float SplashRadius;
            public bool IsHeavy;
            public int TargetSoldierIdx; // -1 = hero
        }
        private readonly List<Vector4> _radarDots = new();
        private Material _arrowShaftMat;
        private Material _arrowTrailMat;
        private int _arrowCursor;
        private ArmyOrder _currentOrder = ArmyOrder.Hold;
        private Quaternion _formationFacing = Quaternion.identity;
        public Quaternion FormationFacing => _formationFacing;
        private float _hudSyncTimer;
        private float _radarSyncTimer;
        private int _wave = 1;
        private bool _victoryShown;
        private bool _defeatShown;
        private CampaignRuntime _runtime;
        private Arsenal _arsenal;
        private BattleLaunchRequest _request;
        private BattleResultKind _pendingResult = BattleResultKind.Victory;
        private Roster _pendingSurvivingAllies;
        private Roster _pendingSurvivingFoes;
        private readonly float[] _allyKindScale = new float[CampaignConstants.TroopKindCount];
        private readonly float[] _enemyKindScale = new float[CampaignConstants.TroopKindCount];
        private bool _campaignSettled;
        private BattleFieldDirector _fieldDirector;
        private TacticalCommandController _tactical;
        private readonly CavalrySquadronDirector _allyCavalry = new();
        private readonly CavalrySquadronDirector _enemyCavalry = new();
        private int _mountedAiCount;

        public SiegeController ActiveSiege => _fieldDirector != null ? _fieldDirector.ActiveSiege : null;
        public CitySiegeRuntime ActiveCitySiege => _fieldDirector != null ? _fieldDirector.ActiveCitySiege : null;
        public TacticalCommandController Tactical => _tactical;

        public List<BattleSoldier> AllSoldiers => _soldiers;
        public BattleFeedback Feedback => _feedback;
        public BattleAudio Audio => _audio;
        public SoldierCrowdManager Crowd => _crowd;
        public HeroCombatController Hero => _hero;
        public MobileTouchHUD Hud => _hud;
        public BattleSoldier ActiveBoss { get; private set; }
        public int CurrentWave => _wave;
        public bool IsVictoryShown => _victoryShown;
        public bool IsDefeatShown => _defeatShown;
        public bool IsHeroFallenSpectating { get; private set; }
        public ArmyOrder CurrentOrder => _currentOrder;

        private void Start()
        {
            var startSw = Stopwatch.StartNew();
            // Clear static Editor-only preview actors so there are no duplicates in Play Mode
            GameObject previewRoot = GameObject.Find("PreviewActors");
            if (previewRoot != null)
            {
                Destroy(previewRoot);
            }

            _quality = gameObject.AddComponent<QualityManager>();
            _hud = gameObject.AddComponent<MobileTouchHUD>();
            _hud.BuildHudIfNeeded();
            _audio = gameObject.AddComponent<BattleAudio>();
            _feedback = gameObject.AddComponent<BattleFeedback>();

            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                mainCam = camGo.AddComponent<Camera>();
            }
            if (mainCam.GetComponent<AudioListener>() == null)
            {
                mainCam.gameObject.AddComponent<AudioListener>();
            }
            _feedback.Init(mainCam, _hud.HudCanvas, _hud.WorldOverlayLayer, _hud.UiFont, _hud.WhiteSprite);
            Movesets = WeaponMovesetLibrary.Load();
            BuildArrowPool();

            BattleGrassRenderer[] grassFields = FindObjectsByType<BattleGrassRenderer>();
            if (grassFields != null && grassFields.Length > 0)
            {
                void SyncGrass(MobileQualityTier tier)
                {
                    float sc = tier switch
                    {
                        MobileQualityTier.Low => 0.25f,
                        MobileQualityTier.Medium => 0.55f,
                        MobileQualityTier.High => 0.85f,
                        _ => 1.0f
                    };
                    for (int i = 0; i < grassFields.Length; i++)
                    {
                        if (grassFields[i] != null) grassFields[i].SetDensityScale(sc);
                    }
                }
                SyncGrass(_quality.CurrentTier);
                _quality.OnTierChanged += SyncGrass;
            }
            FindAnyObjectByType<BattlefieldAtmosphere>()?.Apply();

            _runtime = CampaignRuntime.FindExisting();
            _request = _runtime != null ? _runtime.PendingBattle : null;
            _arsenal = ResourceCache.Load<Arsenal>("RiverMarch/Arsenal");
            if (_arsenal && _arsenal.horse) warHorsePrefab = _arsenal.horse;
            _fieldDirector = gameObject.GetComponent<BattleFieldDirector>();
            if (_fieldDirector == null) _fieldDirector = gameObject.AddComponent<BattleFieldDirector>();
            if (_request != null)
            {
                bool useModularCity = TryBuildModularCitySiege();
                if (!useModularCity)
                {
                    bool expanded = _request.Mode == BattleModeKind.Muster1000 || _request.Field != BattleFieldKind.Bridge;
                    int wallBonus = _request.Mode == BattleModeKind.CampaignSiege
                        ? CampaignRules.WallBonus(_request.EnemySource?.cityId) : 0;
                    _fieldDirector.ConfigureField(_request.Field, expanded, wallBonus);
                    if (ActiveSiege != null)
                    {
                        ActiveSiege.OnGateBreached += camp =>
                        {
                            _audio?.PlayBreach();
                            _hud?.ShowBanner($"{camp}已克！城门洞开，直取府旗！", 3.0f);
                        };
                        ActiveSiege.OnKeepCaptured += () =>
                        {
                            if (_victoryShown || _defeatShown) return;
                            _victoryShown = true;
                            _tactical?.RestoreTimeScale();
                            _feedback?.RestoreTimeScaleImmediate();
                            _audio?.SetCombatActive(false);
                            _audio?.PlayVictory();
                            FinishCampaignBattle(BattleResultKind.Victory, "攻 城 拔 寨", true);
                        };
                    }
                }
            }
            else
            {
                BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
            }

            // Only dynamically created campaign terrain needs dressing at runtime.
            if (BattleTerrainHeight.ExpandedField) BattleArt.Load()?.DressField();

            // Spawn Hero container on the south loess road facing the arched wooden bridge & enemy army
            var heroGo = new GameObject("PlayerHero");
            float heroZ = _request != null
                ? (ActiveCitySiege != null
                    ? ActiveCitySiege.GetSouthWallWorldZ() - 30f
                    : (_request.Mode == BattleModeKind.CourtSpar ? -7.5f : (_request.IsSiege ? -28f : (_request.Mode == BattleModeKind.Muster1000 ? -42f : -13.2f))))
                : -13.2f;
            float heroX = BattleTerrainHeight.HasRiverAndBridge ? BattleTerrainHeight.SampleRoadCenterX(heroZ) : 0f;
            if (_request?.Lab != null && !_request.IsSiege)
            {
                heroZ = -_request.Lab.distance*.5f + 4;
                heroX = BattleTerrainHeight.HasRiverAndBridge ? BattleTerrainHeight.SampleRoadCenterX(heroZ) : 0f;
            }
            heroGo.transform.position = new Vector3(heroX, BattleTerrainHeight.SampleHeight(heroX, heroZ), heroZ);
            _hero = heroGo.AddComponent<HeroCombatController>();

            var models = new List<Transform>();
            GameObject customHeroPrefab = ResourceCache.Load<GameObject>("ModularHero/CustomHero");
            if (customHeroPrefab != null)
            {
                _armory = customHeroPrefab.GetComponent<ModularHeroAppearance>();
                GameObject inst = Instantiate(customHeroPrefab, heroGo.transform);
                inst.name = "PlayerCustomHero";
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                var appear = inst.GetComponent<ModularHeroAppearance>();
                if (appear != null)
                {
                    var look = ModularHeroRecipe.Load();
                    if (_request?.PlayerOutfit == null) LabGearVisualMap.FillMissingClothing(look);
                    appear.Apply(look);
                    appear.EnsureIdlePose();
                }
                models.Add(inst.transform);
            }
            else if (generalPrefabs != null)
            {
                foreach (GameObject prefab in generalPrefabs)
                {
                    if (prefab == null) continue;
                    GameObject inst = Instantiate(prefab, heroGo.transform);
                    inst.transform.localPosition = Vector3.zero;
                    inst.transform.localRotation = Quaternion.identity;
                    models.Add(inst.transform);
                }
            }

            _hero.Bind(_hud, mainCam, this, models.ToArray());

            _crowd = gameObject.AddComponent<SoldierCrowdManager>();
            _crowd.Configure(mainCam, _soldiers, _hero.transform, batArchetypeMeshes, batSoldierMaterial, batTextureBytes, batMetadataJson);
            _crowd.ApplyQualityTier(_quality.CurrentTier);
            _quality.OnTierChanged += _crowd.ApplyQualityTier;
            if (_fieldDirector != null)
                _fieldDirector.OnNavObstaclesChanged += () => _crowd?.MarkNavObstaclesDirty();

            _tactical = gameObject.AddComponent<TacticalCommandController>();
            _tactical.Init(this, mainCam, _hero);

            // Attach hero WarHorse visual (prefer upgraded Horse Animset Pro Poly Art mount!)
            GameObject horseSrc = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse")
                ?? (warHorsePrefab != null ? warHorsePrefab : ResourceCache.Load<GameObject>("Architecture/WarHorse"));
            if (horseSrc != null)
            {
                GameObject hh = Instantiate(horseSrc, heroGo.transform);
                hh.name = "HeroWarHorse";
                var campaign = _request == null ? null : _request.Lab?.HorseState ?? _runtime?.State;
                MarchHorse.Apply(hh, Stable.Breed(campaign), Stable.Armor(campaign),
                    campaign?.player?.stirrups ?? 0, campaign?.player?.bridle ?? 0);
                var hv = hh.AddComponent<WarHorseVisual>();
                hv.Init(new Color(0.14f, 0.44f, 0.40f, 1f));
                // ProWarHorse uses WarHorseVisual (no MarchHorse component): apply Lab/Campaign breed & barding directly!
                string mountId = LabGearVisualMap.MountIdForBreed(Stable.Breed(campaign));
                int horseArmorTier = LabGearVisualMap.HorseArmorTierForLab(Stable.Armor(campaign));
                hv.ApplyMountAppearance(EquipmentCatalog.FindMount(mountId), horseArmorTier, new Color(0.14f, 0.44f, 0.40f, 1f));
                _hero.SetMountVisual(hv);
            }
            _hud.RebuildRadarBackground();

            if (_request != null)
            {
                _hud.SetCampaignMode(true, CampaignCatalog.FieldName(_request.Field));
                _hero.SetGeneral(_request.PreferredGeneralIndex, silent: true);
                _hero.ApplyOutfit(_request.PlayerOutfit);
                _hero.ApplyMountStats(_request.Lab?.HorseState ?? _runtime?.State);
                if (_request.Lab == null && _runtime?.State != null)
                    _hero.ApplyProgression(_runtime.State);
                if (_request.Lab != null)
                {
                    _hero.SetMounted(_request.Lab.mounted, true);
                    _hero.ApplyWorkshop(HeroWorkshopData.Load());
                }
                SpawnCampaignBattle(_request);
            }
            else
            {
                SpawnAllyFormation(-16.2f, alliesCount, 1);
                SpawnWaveEnemies(1);
                AnnounceWave(1);
            }

            _tactical.AutoAssignDivisions();

            _hud.SetQualityLabel(_quality.TierLabel);
            _hud.SetMuteLabel(_audio.IsMuted);
            SyncArmyHud();
            SyncRadar();

            _hud.OnCycleQuality += () => _hud.SetQualityLabel(_quality.CycleTier());
            _hud.OnToggleMute += () =>
            {
                bool muted = _audio.ToggleMute();
                _hud.SetMuteLabel(muted);
                _audioPanel?.Refresh();
            };
            _hud.OnOpenAudioSettings += () =>
            {
                if (_audioPanel == null && _hud.SafeArea != null)
                {
                    _audioPanel = new AudioSettingsPanel(null, _hud.SafeArea, () => _hud.SetMuteLabel(_audio.IsMuted));
                }
                _audioPanel?.Toggle();
                if (_audioPanel != null) _hud.ExternalOverlayOpen = _audioPanel.IsOpen;
            };
            _hud.OnNextWave += StartNextWave;
            _hud.OnRestartBattle += RestartBattle;
            _hud.OnRetreatPressed += HandleRetreat;
            _hud.OnReturnToCampaign += HandleReturnToCampaign;
            _hud.OnToggleOverview += () => { _tactical?.ToggleOverview(); _hud.SetOverviewActive(_tactical != null && _tactical.IsOverviewActive); };
            _hud.OnCycleAutoMode += () => _tactical?.CycleOverviewCombatMode();
            _hud.OnCycleBattleSpeed += () => _tactical?.CycleOverviewSpeed();
            _hud.OnZoomOverview += f => _tactical?.ZoomOverview(f);
            _hud.OnFocusOverview += () => _tactical?.FocusOverviewOnSelectionOrHero();
            _hud.OnToggleDrawMode += () => _tactical?.ToggleOverviewDrawMode();
            _hud.OnSelectDivision += d => _tactical?.SelectDivision(d);
            _hud.OnSelectFormation += s => _tactical?.SetFormation(s);
            _hud.OnReassignBranchToDivision += (b, d) => _tactical?.ReassignBranchToDivision(b, d);
            _hud.OnAutoAssignDivisions += () => _tactical?.AutoAssignDivisions();
            _hud.OnCycleGroup += () => _tactical?.CycleDivision();
            _hud.OnCycleFormation += () => _hud.ToggleFormationPicker();
            _hud.OnRallyPressed += () => _tactical?.RallyBehindHero();
            _hud.OnToggleMount += () => _hero?.ToggleMount(false);
            _hud.OnToggleSiegeFocus += () =>
            {
                if (ActiveSiege == null || ActiveSiege.IsBreached) return;
                ActiveSiege.ToggleFocus();
                _hud.ShowBanner($"主攻目标：【{ActiveSiege.ActiveObjective.Name}】", 1.3f);
            };
            _hud.OnOrderIssued += order =>
            {
                _currentOrder = order;
                if (_tactical != null)
                {
                    _tactical.IssueOrderToSelected(order);
                }
                else
                {
                    int slot = 0;
                    for (int i = 0; i < _soldiers.Count; i++)
                    {
                        if (_soldiers[i] != null && _soldiers[i].IsAlly && _soldiers[i].IsAlive)
                        {
                            _soldiers[i].SetFormationSlot(slot++);
                            _soldiers[i].SetOrder(order);
                        }
                    }
                    _audio?.PlayOrder(order);
                }
                SyncArmyHud();
            };
            if (_request?.Lab != null) _tactical.BeginDeployment(_request.Lab);
            Debug.Log($"[LoadTiming] BattleSlice.Start total={startSw.ElapsedMilliseconds}ms (soldiers={_soldiers.Count})");
        }

        private void OnDestroy()
        {
            if (_fieldDirector != null) _fieldDirector.OnWallCollapsed -= HandleWallCollapsed;
            _audioPanel?.Dispose();
            if (_arrowShaftMat != null) Destroy(_arrowShaftMat);
            if (_arrowTrailMat != null) Destroy(_arrowTrailMat);
            if (_towerArrowMat != null) Destroy(_towerArrowMat);
            if (_towerBoltMat != null) Destroy(_towerBoltMat);
            if (_towerBoulderMat != null) Destroy(_towerBoulderMat);
        }

        private void Update()
        {
            if (_tactical != null && _tactical.Deploying) return;
            if (_audioPanel != null)
            {
                var kb = Keyboard.current;
                if (_audioPanel.IsOpen && kb != null && kb.escapeKey.wasPressedThisFrame) _audioPanel.Close();
                if (_hud != null) _hud.ExternalOverlayOpen = _audioPanel.IsOpen;
            }
            // Turning to strike must not swing the entire formation around the player.
            if (_hero != null && _hero.IsAlive && !_hero.ExternalCameraOverride && _hud.MoveVector.sqrMagnitude > 0.04f && !_hero.IsAttacking)
                _formationFacing = Quaternion.RotateTowards(_formationFacing, _hero.transform.rotation, 125f * Time.deltaTime);

            _hudSyncTimer += Time.deltaTime;
            if (_hudSyncTimer >= 0.22f)
            {
                _hudSyncTimer = 0f;
                SyncArmyHud();
            }

            _radarSyncTimer += Time.unscaledDeltaTime;
            if (_radarSyncTimer >= 0.08f)
            {
                _radarSyncTimer = 0f;
                SyncRadar();
            }

            if (!_victoryShown && !_defeatShown)
            {
                _allyCavalry.Update(_soldiers, true, Time.deltaTime);
                _enemyCavalry.Update(_soldiers, false, Time.deltaTime);
            }

            if (ActiveCitySiege != null && !_victoryShown && !_defeatShown)
            {
                TickModularCitySiege(Time.deltaTime);
                _siegeStatusTimer -= Time.unscaledDeltaTime;
                if (_siegeStatusTimer <= 0f || _victoryShown)
                {
                    _siegeStatusTimer = .25f;
                    _hud?.SetSiegeStatus(true, ActiveCitySiege.BuildStatusText(SiegeObjective()), false);
                }
            }
            else if (ActiveSiege != null && !_victoryShown && !_defeatShown)
            {
                ActiveSiege.Step(_soldiers, _hero, Time.deltaTime);
                _hud?.SetSiegeStatus(true, ActiveSiege.BuildStatusText(), !ActiveSiege.IsBreached);
            }
            else
            {
                _hud?.SetSiegeStatus(false, "", false);
            }

            if (_feedback != null)
            {
                // Boss UI bar and Boss aura ring disabled: enemy generals fight as authentic battlefield commanders.
                _feedback.UpdateBossAuraRing(null);
                _hud?.SetBossBar(false, "", 0f);
            }
        }

        public BattleSoldier FindNearestSoldier(Vector3 fromPos, bool wantAlly, float maxRange)
        {
            if (_crowd != null)
            {
                BattleSoldier fast = _crowd.FindOpponent(fromPos, !wantAlly, maxRange);
                if (fast != null) return fast;
            }
            BattleSoldier best = null;
            float bestSqr = maxRange * maxRange;
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive || s.IsAlly != wantAlly) continue;
                Vector3 d = s.transform.position - fromPos;
                d.y = 0f;
                float sqr = d.sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = s;
                }
            }
            return best;
        }

        public void EmitSparks(Vector3 worldPos, Color color, int count)
        {
            _feedback?.EmitSparks(worldPos, color, count);
        }

        public void FireArrow(Vector3 startPos, Vector3 targetPos, float flightTime, float damage, bool fromAlly, Color trailColor, int pierceCount = 0, bool stone = false, float gravity = 19.5f, bool fromHero = false, bool bolt = false, ItemTier weaponTier = ItemTier.T2)
        {
            if (_arrowPool.Count == 0) return;
            BattleArrow chosen = null;
            int landed = -1;
            for (int i = 0; i < _arrowPool.Count; i++)
            {
                int idx = (_arrowCursor + i) % _arrowPool.Count;
                if (landed < 0 && _arrowPool[idx].Landed) landed = idx;
                if (_arrowPool[idx].IsAvailable)
                {
                    chosen = _arrowPool[idx];
                    _arrowCursor = (idx + 1) % _arrowPool.Count;
                    break;
                }
            }
            if (chosen == null && landed >= 0)
            {
                chosen = _arrowPool[landed];
                _arrowCursor = (landed + 1) % _arrowPool.Count;
                chosen.Recycle();
            }
            // Don't delete an arrow in flight during a large volley. Budget trails separately.
            if (chosen == null) chosen = AddArrow();
            chosen.Launch(startPos, targetPos, flightTime, damage, fromAlly, this, _hero, trailColor, pierceCount, stone, gravity, fromHero, bolt, weaponTier);
            if (stone) _audio?.PlayCatapult(startPos, false);
        }

        public void NotifyBossDefeated(BattleSoldier boss)
        {
            if (boss == null) return;
            _hud?.ShowBanner($"敌将「{boss.DisplayName}」已阵亡", 2.0f);
            if (ActiveBoss == boss) ActiveBoss = null;
        }

        public int CountAliveAllies()
        {
            int allies = 0;
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s != null && s.IsAlive && s.IsAlly) allies++;
            }
            return allies;
        }

        public void NotifyHeroDefeated()
        {
            if (_defeatShown || _victoryShown) return;

            // Mount & Blade style: in field & siege battles, if allied troops are still alive,
            // battle continues while camera shifts to overview spectator mode!
            int aliveAllies = CountAliveAllies();
            if (aliveAllies > 0)
            {
                IsHeroFallenSpectating = true;
                _hud?.SetRetreatVisible(true);
                _hud?.ShowBanner($"主将重伤倒地！剩余 {aliveAllies} 名将士继续死战 · 已切入俯瞰观战", 3.0f);
                _audio?.PlayWarDrum(1.20f);
                _tactical?.EnterHeroFallenOverview();
                return;
            }

            TriggerBattleDefeat("败 阵 退 场");
        }

        private void TriggerBattleDefeat(string campaignTitle)
        {
            if (_defeatShown || _victoryShown) return;
            _defeatShown = true;
            _tactical?.RestoreTimeScale();
            _feedback?.RestoreTimeScaleImmediate();
            _audio?.SetCombatActive(false);
            _audio?.PlayDefeat();
            if (_request != null)
            {
                FinishCampaignBattle(BattleResultKind.Defeat, campaignTitle, false);
                return;
            }
            _hud?.ShowDefeat(_wave, _hero != null ? _hero.Kills : 0, _hero != null ? _hero.MaxCombo : 0);
        }

        private void HandleRetreat()
        {
            if (_victoryShown || _defeatShown) return;
            if (_request == null)
            {
                if (IsHeroFallenSpectating) TriggerBattleDefeat("鸣 金 撤 军");
                return;
            }
            _defeatShown = true;
            _tactical?.RestoreTimeScale();
            _feedback?.RestoreTimeScaleImmediate();
            _audio?.SetCombatActive(false);
            _audio?.PlayRetreat();
            FinishCampaignBattle(BattleResultKind.Retreat, "鸣 金 撤 军", false);
        }

        private void FinishCampaignBattle(BattleResultKind result, string title, bool victory)
        {
            if (_campaignSettled) return;
            _campaignSettled = true;
            _tactical?.RestoreTimeScale();
            _pendingResult = result;
            _pendingSurvivingAllies = CollectSurvivingRoster(true);
            _pendingSurvivingFoes = CollectSurvivingRoster(false);
            int kills = _hero != null ? _hero.Kills : 0;
            int allyLeft = _pendingSurvivingAllies.Total;
            int foeLeft = _pendingSurvivingFoes.Total;
            string note = (_request.Mode == BattleModeKind.CampaignField || _request.Mode == BattleModeKind.CampaignSiege)
                ? "点击下方返回大地图结算战果并存档"
                : "演武模式不影响战役兵册与钱粮";
            if (_request.Lab != null) note = "演武结束 · 可返回配兵或按原配置重开";
            _hud?.ShowCampaignOutcome(title, $"{_request.Title}\n主将斩敌 {kills} 人 · 我军余 {allyLeft} 人 · 敌军余 {foeLeft} 人\n{note}", victory, _request.Lab != null);
        }

        private bool TryBuildModularCitySiege()
        {
            if (_request == null) return false;
            bool isSim = _request.CitySiegeSim;
            bool isCampaignSiege = _request.Mode == BattleModeKind.CampaignSiege && _runtime?.State?.cities != null;
            if (!isSim && !isCampaignSiege) return false;

            CityBuildingCatalog catalog = CityBuildingCatalog.Load();
            System.Func<string, CityBuildingDef> resolver;
            if (catalog != null)
            {
                resolver = catalog.Find;
            }
            else
            {
                var map = new Dictionary<string, CityBuildingDef>(System.StringComparer.Ordinal);
                var defs = CityBuildingCatalog.CreateDefaultDefinitions();
                for (int i = 0; i < defs.Count; i++) map[defs[i].id] = defs[i];
                resolver = id => id != null && map.TryGetValue(id, out var d) ? d : null;
            }

            CityLayoutState layout = null;
            if (isCampaignSiege)
            {
                string cityId = _request.EnemySource?.cityId;
                if (!string.IsNullOrEmpty(cityId))
                {
                    CityData city = null;
                    for (int i = 0; i < _runtime.State.cities.Count; i++)
                    {
                        if (_runtime.State.cities[i].id == cityId) { city = _runtime.State.cities[i]; break; }
                    }
                    if (city != null && city.cityLayoutMigrated)
                        layout = new CityLayoutState(city.citySummary, city.cityChunks);
                }
            }
            else if (isSim)
            {
                layout = CitySandboxStorage.LoadOrCreateDefault(resolver);
            }
            if (layout == null) return false;

            var runtime = new CitySiegeRuntime(layout, resolver)
            {
                MaxActiveDefenders = 48,
                ReinforcementInterval = 4.5f
            };
            runtime.OnCityCaptured += outcome =>
            {
                if (_victoryShown || _defeatShown) return;
                _victoryShown = true;
                _tactical?.RestoreTimeScale();
                _feedback?.RestoreTimeScaleImmediate();
                _audio?.SetCombatActive(false);
                _audio?.PlayVictory();
                string title = outcome == CityCaptureOutcome.Surrender ? "开 城 纳 降" : "攻 城 拔 寨";
                FinishCampaignBattle(BattleResultKind.Victory, title, true);
            };
            runtime.OnBuildingRuined += uid =>
            {
                var rec = runtime.Layout.FindByUid(uid);
                var def = rec != null ? runtime.ResolveDef(rec.buildingDefId) : null;
                if (def != null)
                    _hud?.ShowBanner($"{def.displayName}已被摧毁！", 2.0f);
            };
            _fieldDirector.OnWallCollapsed -= HandleWallCollapsed;
            _fieldDirector.OnWallCollapsed += HandleWallCollapsed;
            _fieldDirector.ConfigureModularCityField(runtime, catalog);
            _quality.ApplyTier(_quality.CurrentTier);
            return true;
        }

        private void HandleWallCollapsed(Vector3 pos, float radius)
        {
            float killR = radius + 0.35f;
            float killR2 = killR * killR;
            int killed = 0;

            for (int i = 0; i < _soldiers.Count; i++)
            {
                var s = _soldiers[i];
                if (s == null || !s.IsAlive || !s.IsOnWall) continue;
                float dx = s.transform.position.x - pos.x;
                float dz = s.transform.position.z - pos.z;
                if (dx * dx + dz * dz <= killR2)
                {
                    s.Hp = 0f;
                    s.IsAlive = false;
                    s.IsOnWall = false;
                    BattleTerrainHeight.ReleaseSingleFileRamp(s.GetEntityId().GetHashCode());
                    s.gameObject.SetActive(false);
                    killed++;
                }
            }

            if (_hero != null && _hero.IsAlive && _hero.IsOnWall)
            {
                float hx = _hero.transform.position.x - pos.x;
                float hz = _hero.transform.position.z - pos.z;
                if (hx * hx + hz * hz <= killR2)
                {
                    _hero.KillByWallCollapse();
                    killed++;
                }
            }

            _feedback?.EmitDust(pos + Vector3.up * 3.0f, 18, 2.2f);
            _feedback?.EmitSparks(pos + Vector3.up * 2.5f, new Color(0.95f, 0.78f, 0.55f), 12);
            if (killed > 0)
                _hud?.ShowBanner($"城墙坍塌！墙上 {killed} 名单位坠亡无存！", 2.4f);
        }

        private void TickModularCitySiege(float dt)
        {
            CitySiegeRuntime cs = ActiveCitySiege;
            if (cs == null || cs.Outcome != CityCaptureOutcome.None) return;

            _attackerPosScratch.Clear();
            _attackerIndexScratch.Clear();
            float attMinX = float.PositiveInfinity, attMaxX = float.NegativeInfinity;
            float attMinZ = float.PositiveInfinity, attMaxZ = float.NegativeInfinity;
            int aliveDefenders = 0;
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive) continue;
                if (s.IsAlly)
                {
                    Vector3 sp = s.transform.position;
                    _attackerPosScratch.Add(sp);
                    _attackerIndexScratch.Add(i);
                    if (sp.x < attMinX) attMinX = sp.x;
                    if (sp.x > attMaxX) attMaxX = sp.x;
                    if (sp.z < attMinZ) attMinZ = sp.z;
                    if (sp.z > attMaxZ) attMaxZ = sp.z;
                }
                else
                {
                    aliveDefenders++;
                }
            }
            bool heroAlive = _hero != null && _hero.IsAlive;
            Vector3 heroPos = Vector3.zero;
            if (heroAlive)
            {
                heroPos = _hero.transform.position;
                _attackerPosScratch.Add(heroPos);
                _attackerIndexScratch.Add(-1);
                if (heroPos.x < attMinX) attMinX = heroPos.x;
                if (heroPos.x > attMaxX) attMaxX = heroPos.x;
                if (heroPos.z < attMinZ) attMinZ = heroPos.z;
                if (heroPos.z > attMaxZ) attMaxZ = heroPos.z;
            }

            // Defense towers fire REAL visible arcing projectiles (wall-mounted arrow / wall catapult boulder)!
            int shots = cs.TickDefenseTowers(dt, _attackerPosScratch, _towerShotScratch);
            for (int i = 0; i < shots; i++)
            {
                TowerShotEvent shot = _towerShotScratch[i];
                int idx = (shot.TargetIndex >= 0 && shot.TargetIndex < _attackerIndexScratch.Count) ? _attackerIndexScratch[shot.TargetIndex] : -1;
                SpawnTowerProjectile(shot, idx);
                if (_towerCrew.TryGetValue(shot.TowerUid, out var crewOp) && crewOp != null && crewOp.IsAlive)
                    crewOp.TriggerCrewOperate();
                TowerShotsFired++;
            }

            UpdateTowerProjectiles(dt);
            UpdateFieldSiegeEngines(dt);
            UpdateGateHotOil(dt);

            // Spike barricades deal contact damage to nearby attackers
            _barricadeTickTimer += dt;
            if (_barricadeTickTimer >= 0.5f)
            {
                _barricadeTickTimer = 0f;
                for (int o = 0; o < BattleTerrainHeight.Obstacles.Count; o++)
                {
                    var ob = BattleTerrainHeight.Obstacles[o];
                    if (ob.Kind != "barricade") continue;
                    float hitR2 = (ob.Radius + 1.05f) * (ob.Radius + 1.05f);
                    for (int a = 0; a < _soldiers.Count; a++)
                    {
                        var s = _soldiers[a];
                        if (s == null || !s.IsAlive || !s.IsAlly) continue;
                        float dx = s.transform.position.x - ob.X;
                        float dz = s.transform.position.z - ob.Z;
                        if (dx * dx + dz * dz <= hitR2)
                            s.TakeHit(new Vector3(dx, 0f, dz), 6f, false, 0.2f, "hit_right", 0.03f, ItemTier.T1, false);
                    }
                }
            }

            // Screen-capped defender reinforcements from intact Barracks / Stable / HQ doors
            if (cs.TrySpawnReinforcement(dt, aliveDefenders, out var spawnEvt))
            {
                SpawnCitySiegeReinforcement(spawnEvt);
            }

            // Universal proximity siege damage against ANY intact HQ / Barracks / Stable / Defense Tower / Wall / Gate / Barricade!
            _siegeDmgFxTimer += dt;
            bool emitFx = _siegeDmgFxTimer >= 0.65f;
            if (emitFx) _siegeDmgFxTimer = 0f;

            var hq = cs.FindHq();
            cs.Layout.CollectAll(_siegeBuildingScratch);
            bool hasCrowdGrid = _crowd != null && _crowd.HasSpatialGrid;
            bool hasAnyAttacker = _attackerPosScratch.Count > 0;
            for (int bi = 0; bi < _siegeBuildingScratch.Count; bi++)
            {
                var rec = _siegeBuildingScratch[bi];
                if (rec == null || rec.state == BuildingState.Ruined) continue;
                var def = cs.ResolveDef(rec.buildingDefId);
                if (def == null) continue;
                bool attackable = def.isHQ || def.isSpawnPoint || def.isDefenseTower || def.isWall || def.isGate || def.id == "barricade_spike";
                if (!attackable) continue;

                Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                Vector3 bPos = new((rec.gridX + fp.x * 0.5f) * CityBuildingCatalog.CellSize, 0f, (rec.gridZ + fp.y * 0.5f) * CityBuildingCatalog.CellSize);
                if (def.isHQ) SiegeKeep = bPos;
                if (!hasAnyAttacker) continue;

                bool hasBox = BattleTerrainHeight.TryGetBuildingBox(rec.uid, out WallBox bBox);
                float fallbackR = def.id == "barricade_spike" ? 2.4f : 2.8f;
                float cx = hasBox ? bBox.Cx : bPos.x;
                float cz = hasBox ? bBox.Cz : bPos.z;
                float extX = hasBox ? (Mathf.Abs(bBox.CosY) * bBox.HalfX + Mathf.Abs(bBox.SinY) * bBox.HalfZ + 2.7f) : (fallbackR + 0.1f);
                float extZ = hasBox ? (Mathf.Abs(bBox.SinY) * bBox.HalfX + Mathf.Abs(bBox.CosY) * bBox.HalfZ + 2.7f) : (fallbackR + 0.1f);

                // O(1) attacker-army bounding-box early-out (skips ~98% of city walls/buildings with zero attackers nearby!)
                if (cx + extX < attMinX || cx - extX > attMaxX || cz + extZ < attMinZ || cz - extZ > attMaxZ) continue;

                float wallResist = def.isWall && !def.isGate ? 0.50f : 1.0f;
                float dmg = 0f;

                if (hasCrowdGrid)
                {
                    if (heroAlive)
                    {
                        bool heroHits = hasBox
                            ? BattleTerrainHeight.DistanceToBoxXZ(in bBox, heroPos) <= 2.2f
                            : (heroPos.x - bPos.x) * (heroPos.x - bPos.x) + (heroPos.z - bPos.z) * (heroPos.z - bPos.z) <= fallbackR * fallbackR;
                        if (heroHits) dmg += 18f * wallResist * dt;
                    }

                    float queryR = Mathf.Sqrt(extX * extX + extZ * extZ);
                    _crowd.CollectNearbySide(new Vector3(cx, 0f, cz), wantAlly: true, queryR, _nearBuildingAttackers);
                    for (int i = 0; i < _nearBuildingAttackers.Count; i++)
                    {
                        BattleSoldier s = _nearBuildingAttackers[i];
                        Vector3 ap = s.transform.position;
                        float meleeReach = s.IsMounted ? 2.6f : 2.2f;
                        if (hasBox)
                        {
                            if (BattleTerrainHeight.DistanceToBoxXZ(in bBox, ap) > meleeReach) continue;
                        }
                        else
                        {
                            float dx = ap.x - bPos.x;
                            float dz = ap.z - bPos.z;
                            if (dx * dx + dz * dz > fallbackR * fallbackR) continue;
                        }
                        float baseDps = s.SourceTroopKind is TroopKind.Ram or TroopKind.Catapult ? 22f
                            : (s.Role == SoldierRole.Archer ? 1.5f
                            : (s.IsMounted ? 3.0f : 5.0f));
                        dmg += baseDps * wallResist * dt;
                    }
                }
                else
                {
                    for (int i = 0; i < _attackerPosScratch.Count; i++)
                    {
                        Vector3 ap = _attackerPosScratch[i];
                        int sIdx = _attackerIndexScratch[i];
                        bool isCav = sIdx >= 0 && sIdx < _soldiers.Count && _soldiers[sIdx] != null && _soldiers[sIdx].IsMounted;
                        float meleeReach = isCav ? 2.6f : 2.2f;
                        if (hasBox)
                        {
                            if (BattleTerrainHeight.DistanceToBoxXZ(in bBox, ap) > meleeReach) continue;
                        }
                        else
                        {
                            float dx = ap.x - bPos.x;
                            float dz = ap.z - bPos.z;
                            if (dx * dx + dz * dz > fallbackR * fallbackR) continue;
                        }

                        if (sIdx == -1)
                        {
                            dmg += 18f * wallResist * dt;
                        }
                        else if (sIdx >= 0 && sIdx < _soldiers.Count)
                        {
                            BattleSoldier s = _soldiers[sIdx];
                            if (s == null) continue;
                            float baseDps = s.SourceTroopKind is TroopKind.Ram or TroopKind.Catapult ? 22f
                                : (s.Role == SoldierRole.Archer ? 1.5f
                                : (s.IsMounted ? 3.0f : 5.0f));
                            dmg += baseDps * wallResist * dt;
                        }
                    }
                }
                if (dmg > 0f)
                {
                    cs.DamageBuilding(rec.uid, dmg, FactionId.Shu);
                    if (emitFx) _feedback?.EmitDust(bPos + Vector3.up * 1.2f, 2, 0.72f);
                }
            }

            // If all active defenders and reserve garrisonPool are eliminated -> DirectAssault victory!
            if (aliveDefenders == 0 && cs.Layout.Summary.garrisonPool <= 0 && cs.Outcome == CityCaptureOutcome.None)
            {
                if (hq != null && hq.state != BuildingState.Ruined)
                    cs.DamageBuilding(hq.uid, hq.hp + 10f, FactionId.Shu);
                else
                    cs.ReportDefenderCasualties(0, FactionId.Shu);
            }
        }

        private void EnsureTowerProjectileMaterials()
        {
            if (_towerArrowMat != null) return;
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _towerArrowMat = new Material(unlit) { enableInstancing = false };
            if (_towerArrowMat.HasProperty("_BaseColor")) _towerArrowMat.SetColor("_BaseColor", new Color(1.0f, 0.92f, 0.42f, 1f));
            _towerBoltMat = new Material(unlit) { enableInstancing = false };
            if (_towerBoltMat.HasProperty("_BaseColor")) _towerBoltMat.SetColor("_BaseColor", new Color(1.0f, 0.56f, 0.14f, 1f));
            _towerBoulderMat = new Material(unlit) { enableInstancing = false };
            if (_towerBoulderMat.HasProperty("_BaseColor")) _towerBoulderMat.SetColor("_BaseColor", new Color(1.0f, 0.30f, 0.10f, 1f));
        }

        private void SpawnTowerProjectile(TowerShotEvent shot, int targetSoldierIdx)
        {
            EnsureTowerProjectileMaterials();
            bool isCatapult = shot.TowerDefId == "tower_catapult";
            bool isBallista = shot.TowerDefId == "tower_ballista_wall";

            GameObject go = GameObject.CreatePrimitive(isCatapult ? PrimitiveType.Sphere : PrimitiveType.Cube);
            go.name = "TowerProj_" + shot.TowerDefId;
            Destroy(go.GetComponent<Collider>());
            go.transform.position = shot.Origin;
            go.transform.localScale = isCatapult ? new Vector3(0.85f, 0.85f, 0.85f)
                : (isBallista ? new Vector3(0.20f, 0.20f, 1.85f) : new Vector3(0.11f, 0.11f, 1.10f));
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = isCatapult ? _towerBoulderMat : (isBallista ? _towerBoltMat : _towerArrowMat);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Add visible streaking TrailRenderer to Catapult boulders & wall-mounted Ballista bolts!
            if (isCatapult || isBallista)
            {
                var tr = go.AddComponent<TrailRenderer>();
                tr.time = isCatapult ? 0.42f : 0.22f;
                tr.startWidth = isCatapult ? 0.70f : 0.22f;
                tr.endWidth = 0.04f;
                tr.material = isCatapult ? _towerBoulderMat : _towerBoltMat;
                tr.startColor = isCatapult ? new Color(1f, 0.44f, 0.10f, 0.95f) : new Color(1f, 0.80f, 0.26f, 0.90f);
                tr.endColor = new Color(1f, 0.22f, 0.05f, 0f);
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Muzzle flash burst at tower top so players immediately see WHICH tower fired!
            _feedback?.SpawnShockwave(shot.Origin, 0.2f, isCatapult ? 2.2f : 1.15f, 0.18f, new Color(1f, 0.84f, 0.30f, 0.9f));
            if (isCatapult) _audio?.PlayCatapult(shot.Origin, false);
            else _audio?.PlayArrowTwangAt(shot.Origin, isBallista);

            float dist = Vector3.Distance(shot.Origin, shot.TargetPos);
            float speed = isCatapult ? 16f : (isBallista ? 38f : 28f);
            _towerProjectiles.Add(new TowerProjectile
            {
                Go = go,
                DefId = shot.TowerDefId,
                Start = shot.Origin,
                End = shot.TargetPos + Vector3.up * 0.9f,
                Elapsed = 0f,
                Duration = Mathf.Clamp(dist / speed, 0.18f, isCatapult ? 1.25f : 0.65f),
                ArcHeight = isCatapult ? 10.5f : (isBallista ? 1.2f : 3.2f),
                Damage = shot.Damage,
                SplashRadius = isCatapult ? 4.4f : (isBallista ? 1.6f : 0f),
                IsHeavy = isCatapult || isBallista,
                TargetSoldierIdx = targetSoldierIdx
            });
        }

        private void UpdateTowerProjectiles(float dt)
        {
            for (int i = _towerProjectiles.Count - 1; i >= 0; i--)
            {
                TowerProjectile p = _towerProjectiles[i];
                p.Elapsed += dt;
                float u = Mathf.Clamp01(p.Elapsed / Mathf.Max(0.05f, p.Duration));
                Vector3 pos = Vector3.Lerp(p.Start, p.End, u);
                pos.y += 4f * p.ArcHeight * u * (1f - u);

                if (p.Go != null)
                {
                    Vector3 vel = pos - p.Go.transform.position;
                    p.Go.transform.position = pos;
                    if (vel.sqrMagnitude > 0.0001f) p.Go.transform.rotation = Quaternion.LookRotation(vel);
                }

                if (u >= 1f)
                {
                    ResolveTowerImpact(p);
                    if (p.Go != null) Destroy(p.Go);
                    _towerProjectiles.RemoveAt(i);
                }
                else
                {
                    _towerProjectiles[i] = p;
                }
            }
        }

        private void ResolveTowerImpact(TowerProjectile p)
        {
            Vector3 impact = new(p.End.x, BattleTerrainHeight.SampleHeight(p.End.x, p.End.z), p.End.z);
            Vector3 shotDir = p.End - p.Start;

            if (p.SplashRadius > 0.1f)
            {
                // A moving target can escape the impact core. Resolve by landing distance.
                bool isCatapult = p.DefId == "tower_catapult";
                float directDmg = isCatapult ? 1000f : p.Damage;
                float ImpactDamage(float distanceSq)
                {
                    float distance = Mathf.Sqrt(distanceSq);
                    if (distance <= .85f) return directDmg;
                    return Mathf.Lerp(isCatapult ? 105f : p.Damage * .75f, isCatapult ? 16f : p.Damage * .3f,
                        Mathf.InverseLerp(.85f, p.SplashRadius, distance));
                }
                float r2 = p.SplashRadius * p.SplashRadius;
                for (int i = 0; i < _soldiers.Count; i++)
                {
                    BattleSoldier s = _soldiers[i];
                    if (s == null || !s.IsAlive || !s.IsAlly) continue;
                    float dx = s.transform.position.x - impact.x;
                    float dz = s.transform.position.z - impact.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 <= r2)
                    {
                        float dmg = ImpactDamage(d2);
                        s.TakeHit(new Vector3(dx, 0f, dz) + shotDir * 0.25f, dmg, false, p.IsHeavy ? 1.35f : 0.6f, "hit_right", 0.05f, p.IsHeavy ? ItemTier.T4 : ItemTier.T2, p.IsHeavy);
                    }
                }
                if (_hero != null && _hero.IsAlive)
                {
                    float dx = _hero.transform.position.x - impact.x;
                    float dz = _hero.transform.position.z - impact.z;
                    float hd2 = dx * dx + dz * dz;
                    if (hd2 <= r2)
                    {
                        float hDmg = ImpactDamage(hd2);
                        _hero.TakeImpact(p.Start, isCatapult ? hDmg : hDmg * 0.35f, isCatapult ? StrikeKind.Boulder : StrikeKind.Arrow);
                    }
                }
                _feedback?.SpawnShockwave(impact, 0.35f, p.SplashRadius, 0.38f, isCatapult ? new Color(1f, 0.28f, 0.10f, 0.96f) : new Color(1f, 0.64f, 0.18f, 0.94f));
                _feedback?.EmitDust(impact, isCatapult ? 12 : 6, isCatapult ? 1.35f : 0.85f);
                if (isCatapult) _audio?.PlayCatapult(impact, true);
                else _audio?.PlayArrowHitAt(impact, BattleTerrainHeight.SurfaceAt(impact));
            }
            else
            {
                // Arrow tower precise shot
                if (p.TargetSoldierIdx >= 0 && p.TargetSoldierIdx < _soldiers.Count)
                {
                    BattleSoldier s = _soldiers[p.TargetSoldierIdx];
                    if (s != null && s.IsAlive && (s.transform.position - impact).sqrMagnitude <= 2.4f * 2.4f)
                    {
                        bool killed = s.TakeHit(shotDir, p.Damage, false, 0.45f, "hit_right", 0.04f, ItemTier.T2, false);
                        s.PresentContact(StrikeKind.Arrow, shotDir, false, killed);
                        return;
                    }
                }
                else if (p.TargetSoldierIdx == -1 && _hero != null && _hero.IsAlive &&
                    (_hero.transform.position - impact).sqrMagnitude <= 2.4f * 2.4f)
                {
                    _hero.TakeDamage(p.Start, p.Damage * 0.40f, true, null);
                    return;
                }
                _feedback?.EmitDust(impact, 3, 0.55f);
                _audio?.PlayArrowHitAt(impact, BattleTerrainHeight.SurfaceAt(impact));
            }
        }

        private void SpawnCitySiegeReinforcement(ReinforcementSpawnEvent evt)
        {
            int cityTier = ActiveCitySiege != null ? ActiveCitySiege.Layout.Summary.cityTier : 2;
            bool isCavalry = evt.SpawnerDefId == "stable_ranch";
            bool isHq = evt.SpawnerDefId == "hq_keep";
            string prefabKey = isCavalry ? "Soldiers/Humanoid/T2_Shield"
                : (isHq ? "Soldiers/Humanoid/T3_Heavy"
                : (cityTier >= 3 ? "Soldiers/Humanoid/T3_Heavy" : "Soldiers/Humanoid/T2_Shield"));
            GameObject prefab = ResourceCache.Load<GameObject>(prefabKey)
                ?? (enemySoldierPrefab != null ? enemySoldierPrefab : ResourceCache.Load<GameObject>("Soldiers/Humanoid/T1_Militia"));
            if (prefab == null) return;

            float halfM = ActiveCitySiege != null
                ? CityLayoutState.TierHalfCells(cityTier) * CityBuildingCatalog.CellSize - 2f
                : 34f;
            float sx = Mathf.Clamp(evt.WorldPos.x, -halfM, halfM);
            float sz = Mathf.Clamp(evt.WorldPos.z, -halfM, halfM);
            Vector3 spawnPos = new(sx, BattleTerrainHeight.SampleHeight(sx, sz), sz);
            TroopKind kind = isCavalry ? TroopKind.Cavalry : isHq ? TroopKind.Sentinel : TroopKind.Guard;
            var uniform = ResourceCache.Load<GameObject>(FieldUniforms.Folder + FieldUniforms.Stock(kind));
            GameObject go = Instantiate(uniform ? uniform : prefab, spawnPos, Quaternion.Euler(0f, 180f, 0f));
            go.name = $"CityReinforce_{evt.SpawnerDefId}_{_soldiers.Count}";
            var soldier = go.AddComponent<BattleSoldier>();
            float hp = isHq ? 145f : (isCavalry ? 130f : 115f);
            string label = isCavalry ? "骑兵援军" : (isHq ? "亲卫援军" : "步兵援军");
            var loadout = TroopLoadout.Official(kind);
            soldier.Dress(_armory, loadout.Weapon, loadout.Shield, uniform ? 3 : -1);
            soldier.Init(false, this, _hero, spawnPos, 2000 + _soldiers.Count, loadout.Role, label, hp, 1);
            soldier.ApplyUnitProfile(kind, loadout, 0f, 1f,
                isCavalry ? 1.35f : 1f, CampaignCatalog.FactionColor(_request?.EnemyFaction ?? FactionId.Wei), fixedHp: hp);
            if (isCavalry)
            {
                var mount = EquipmentCatalog.FindMount(EquipmentCatalog.GetOfficialRecipe(kind).MountId);
                var horse = MountVisualCatalog.ResolvePrefab(mount) ?? warHorsePrefab;
                if (horse)
                {
                    soldier.AttachMount(horse, soldier.TeamColor, mount, mount.DefaultHorseArmor);
                    _mountedAiCount++;
                }
            }
            soldier.ApplyFactionTint(false);
            soldier.SetOrder(ArmyOrder.Charge);
            _soldiers.Add(soldier);
        }

        private void HandleReturnToCampaign()
        {
            if (_request?.Lab != null) { LabPlan.Enter(); return; }
            if (_runtime == null) return;
            if (!_campaignSettled)
            {
                _pendingResult = BattleResultKind.Retreat;
                _pendingSurvivingAllies = CollectSurvivingRoster(true);
                _pendingSurvivingFoes = CollectSurvivingRoster(false);
            }
            _runtime.CompleteBattle(_pendingResult, _pendingSurvivingAllies ?? new Roster(), _pendingSurvivingFoes ?? new Roster(), _hero != null ? _hero.Kills : 0);
        }

        private Roster CollectSurvivingRoster(bool ally)
        {
            var r = new Roster();
            var aliveCounts = new int[CampaignConstants.TroopKindCount];
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive || s.IsAlly != ally || s.IsRepresentativeBoss) continue;
                aliveCounts[(int)s.SourceTroopKind]++;
            }
            float[] scales = ally ? _allyKindScale : _enemyKindScale;
            Roster orig = _request != null ? (ally ? _request.AllyRoster : _request.EnemyRoster) : null;
            for (int k = 0; k < CampaignConstants.TroopKindCount; k++)
            {
                float sc = scales[k] > 0f ? scales[k] : 1f;
                int mapped = Mathf.RoundToInt(aliveCounts[k] * sc);
                if (orig != null) mapped = Mathf.Min(mapped, orig.counts[k]);
                r.counts[k] = Mathf.Max(0, mapped);
            }
            return r;
        }

        private int ActiveSideSpawnCap() => _quality != null ? _quality.CurrentTier switch
        {
            MobileQualityTier.Low => 120,
            MobileQualityTier.Medium => 200,
            MobileQualityTier.High => 360,
            _ => 500
        } : 240;

        private void SpawnCampaignBattle(BattleLaunchRequest req)
        {
            int cap = req.Lab != null ? LabPlan.Limit : ActiveSideSpawnCap();
            OfficerDef off = CampaignCatalog.FindOfficer(req.PlayerArmyName);
            float allyZ = ActiveCitySiege != null
                ? ActiveCitySiege.GetSouthWallWorldZ() - 36f
                : (req.IsSiege ? -32f : (req.Mode == BattleModeKind.Muster1000 ? -48f : -16.2f));
            float enemyZ = ActiveCitySiege != null
                ? -6f
                : (req.IsSiege ? 20f : (req.Mode == BattleModeKind.Muster1000 ? 48f : 9.6f));
            if (req.Lab != null && !req.IsSiege)
            {
                enemyZ=req.Lab.distance*.5f;
                allyZ=-enemyZ;
            }
            _mountedAiCount = 0;
            req.Lab?.EnsureCustom();
            var lib = req.Lab != null ? CustomTroopLibrary.Load() : null;
            SpawnRoster(true, allyZ, req.AllyRoster, cap, _allyKindScale, off, null, req.Lab?.customBlue, lib);
            Color foeCol = CampaignCatalog.FactionColor(req.EnemyFaction);
            SpawnRoster(false, enemyZ, req.EnemyRoster, cap, _enemyKindScale, default, foeCol, req.Lab?.customRed, lib);

            int shooters = 0;
            foreach (var soldier in _soldiers)
                if (soldier.Role == SoldierRole.Archer) shooters++;
            int reserve = Mathf.Min(shooters + 6, 160);
            while (_arrowPool.Count < reserve) AddArrow();

            // Spawn hired Tavern Companions alongside the player hero in campaign battles
            if (req.Lab == null && req.Mode != BattleModeKind.CourtSpar && _runtime?.State?.hiredCompanions != null && _runtime.State.hiredCompanions.Count > 0)
            {
                var comps = _runtime.State.hiredCompanions;
                GameObject compHorse = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? warHorsePrefab;
                for (int ci = 0; ci < comps.Count; ci++)
                {
                    if (!ClanSystem.IsCompanionInPlayerParty(_runtime.State, comps[ci])) continue;
                    var def = NobleSystem.FindCompanion(comps[ci]);
                    if (def == null) continue;
                    ModularHeroRecipe cRecipe = NobleAppearanceFactory.BuildCompanionRecipe(def);
                    GameObject cUniform = _armory != null ? BattleSoldier.BuildUniform(_armory, cRecipe) : null;
                    GameObject cSrc = cUniform != null ? cUniform : allySoldierPrefab;
                    if (cSrc == null) continue;
                    float offsetX = ((ci % 2 == 0) ? -1f : 1f) * (2.6f + (ci / 2) * 2.1f);
                    float cz = allyZ + 1.6f;
                    float cx = (BattleTerrainHeight.HasRiverAndBridge ? BattleTerrainHeight.SampleRoadCenterX(cz) : 0f) + offsetX;
                    var cPos = new Vector3(cx, BattleTerrainHeight.SampleHeight(cx, cz), cz);
                    GameObject cGo = Instantiate(cSrc, cPos, Quaternion.identity);
                    cGo.name = $"AllyCompanion_{def.Id}";
                    if (cUniform != null) cGo.SetActive(true);
                    cGo.transform.localScale = Vector3.one * 1.06f;
                    var compUnit = cGo.AddComponent<BattleSoldier>();
                    if (_armory != null)
                        compUnit.Dress(_armory, cRecipe.weaponIndex, cRecipe.shieldIndex, cUniform != null ? cRecipe.paletteIndex : -1);
                    SoldierRole cRole = def.Branch == Branch.Archer ? SoldierRole.Archer : SoldierRole.Infantry;
                    float compHp = 240f + def.Level * 12f;
                    compUnit.Init(true, this, _hero, cPos, 950 + ci, cRole, def.Name, compHp, 1, true);
                    compUnit.ApplyWeaponMoveset(NobleAppearanceFactory.MovesetForRecipe(cRecipe));
                    compUnit.ApplyFactionTint(true);
                    if (def.Branch == Branch.Cavalry && compHorse != null)
                    {
                        var mDef = EquipmentCatalog.FindMount("mount_t3");
                        compUnit.AttachMount(compHorse, compUnit.TeamColor, mDef, 3);
                        _mountedAiCount++;
                    }
                    compUnit.IsRepresentativeBoss = true; // Excluded from regular soldier casualty scaling
                    compUnit.SetOrder(_currentOrder);
                    _soldiers.Add(compUnit);
                    if (cUniform != null) Destroy(cUniform);
                }
            }

            // Spawn representative Boss / Enemy Commander (Named Lords use deterministic ModularHero appearance!)
            LordData namedLord = (req.EnemySource != null && req.EnemySource.IsLord && _runtime?.State?.officers != null)
                ? _runtime.State.officers.Find(o => o.id == req.EnemySource.lordId)
                : null;
            ModularHeroRecipe bossRecipe = namedLord != null ? NobleAppearanceFactory.BuildLordRecipe(namedLord) : null;
            GameObject bossUniform = (bossRecipe != null && _armory != null) ? BattleSoldier.BuildUniform(_armory, bossRecipe) : null;
            GameObject bossPrefab = bossUniform != null
                ? bossUniform
                : (ResourceCache.Load<GameObject>("Soldiers/Humanoid/Boss_Leader")
                    ?? (bossGeneralPrefab != null ? bossGeneralPrefab : (generalPrefabs != null && generalPrefabs.Length > 1 ? generalPrefabs[1] : enemySoldierPrefab)));
            if (bossPrefab != null && (req.Lab == null || req.Lab.commander))
            {
                float bz = ActiveCitySiege != null ? -8f : (req.Mode == BattleModeKind.CourtSpar ? 6.5f : (req.IsSiege ? 24f : (req.Mode == BattleModeKind.Muster1000 ? 52f : 15.5f)));
                if (!req.IsSiege && req.Mode != BattleModeKind.CourtSpar)
                {
                    if (req.Lab != null) bz = enemyZ + 4f;
                    foreach (var unit in _soldiers)
                    {
                        if (!unit.IsAlly)
                            bz = Mathf.Max(bz, unit.transform.position.z + (unit.IsMounted ? 3.1f : 2.2f));
                    }
                }
                float bx = BattleTerrainHeight.HasRiverAndBridge ? BattleTerrainHeight.SampleRoadCenterX(bz) : 0f;
                var bossPos = new Vector3(bx, BattleTerrainHeight.SampleHeight(bx, bz), bz);
                GameObject bossGo = Instantiate(bossPrefab, bossPos, Quaternion.Euler(0f, 180f, 0f));
                if (bossUniform != null) bossGo.SetActive(true);
                bossGo.name = $"EnemyCommander_{req.BossName}";
                bossGo.transform.localScale = Vector3.one;
                var trails = bossGo.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;
                var boss = bossGo.AddComponent<BattleSoldier>();
                if (bossRecipe != null && _armory != null)
                    boss.Dress(_armory, bossRecipe.weaponIndex, bossRecipe.shieldIndex, bossUniform != null ? bossRecipe.paletteIndex : -1);
                SoldierRole cmdRole = (namedLord != null && namedLord.specialty == LordSpecialty.Ranged) ? SoldierRole.Archer : SoldierRole.Infantry;
                float cmdHp = req.Mode == BattleModeKind.CourtSpar
                    ? 180f
                    : (namedLord != null ? (namedLord.rank == LordRank.King ? 210f : (namedLord.rank == LordRank.Vizier ? 190f : 175f)) : 180f);
                boss.Init(false, this, _hero, bossPos, 901, cmdRole, string.IsNullOrEmpty(req.BossName) ? "敌将" : req.BossName, cmdHp, 1, true);
                boss.ApplyWeaponMoveset(bossRecipe != null ? NobleAppearanceFactory.MovesetForRecipe(bossRecipe) : WeaponMovesetKind.TwoHandHeavy);
                boss.ApplyFactionTint(false);
                if (namedLord != null && namedLord.specialty == LordSpecialty.Cavalry && !req.IsSiege)
                {
                    GameObject bHorse = ResourceCache.Load<GameObject>("HorsePro/ProWarHorse") ?? warHorsePrefab;
                    if (bHorse != null)
                    {
                        var mDef = EquipmentCatalog.FindMount("mount_t4");
                        boss.AttachMount(bHorse, CampaignCatalog.FactionColor(namedLord.faction), mDef, 5);
                        _mountedAiCount++;
                    }
                }
                boss.IsRepresentativeBoss = true;
                boss.SetOrder(ArmyOrder.Charge);
                _soldiers.Add(boss);
                ActiveBoss = boss;
            }
            if (bossUniform != null) Destroy(bossUniform);

            if (ActiveSiege != null)
            {
                ActiveSiege.DeployDefenders(_soldiers);
            }
            else if (ActiveCitySiege != null)
            {
                DeployWallArchers();
                DeployTowerCrew();
                SpawnAttackerSiegeEngines();
                SnapInitialSiegeBands();
                // Prime event-driven GPU FlowField targeting HQ perimeter ring (2m grid, AsyncGPUReadback)
                if (_crowd != null)
                {
                    Vector3 hqPos = Vector3.zero;
                    float hqHx = 4.2f, hqHz = 5.5f;
                    foreach (var rec in ActiveCitySiege.Layout.EnumerateAll())
                    {
                        var d = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                        if (d != null && d.isHQ)
                        {
                            if (BattleTerrainHeight.TryGetBuildingBox(rec.uid, out WallBox hb))
                            {
                                hqPos = new Vector3(hb.Cx, 0f, hb.Cz);
                                hqHx = hb.HalfX;
                                hqHz = hb.HalfZ;
                            }
                            else
                            {
                                hqPos = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                            }
                            break;
                        }
                    }
                    _crowd.SetFlowFieldTarget(hqPos, hqHx, hqHz);
                    _crowd.MarkNavObstaclesDirty();
                }
            }

            _hud?.ShowBanner(req.Title, 2.4f);
            BgmCue bgm = req.IsSiege ? BgmCue.BattleSiege : (req.Mode == BattleModeKind.CourtSpar ? BgmCue.BattleBoss : BgmCue.Battle);
            AmbienceCue amb = req.Field == BattleFieldKind.Bridge
                ? AmbienceCue.WindBridge
                : (req.IsSiege || _soldiers.Count >= 120 ? AmbienceCue.BattleCrowd : AmbienceCue.WindPlain);
            _audio?.SetBattleCue(bgm, amb);
            if (req.Lab != null) return;
            _audio?.PlayHorn();
            _audio?.PlayWarDrum();
            _audio?.SetCombatActive(true);
        }

        private void SnapInitialSiegeBands()
        {
            if (ActiveCitySiege == null || _fieldEngines.Count == 0) return;
            float southZ = ActiveCitySiege.GetSouthWallWorldZ();
            _roleAllocator.Reset();
            _roleUnitsScratch.Clear();
            for (int s = 0; s < _soldiers.Count; s++)
            {
                var u = _soldiers[s];
                if (u == null || !u.IsAlive || !u.IsAlly) continue;
                _roleUnitsScratch.Add(new SiegeRoleAllocator.UnitSnapshot
                {
                    UnitId = s,
                    Position = u.transform.position,
                    Alive = true,
                    IsArcher = u.Role == SoldierRole.Archer,
                    IsMounted = u.IsMounted,
                    IsOnWall = u.IsOnWall || u.IsOnRamp,
                    DedicatedEngineId = u.DedicatedSiegeEngineId
                });
            }
            _roleEnginesScratch.Clear();
            for (int i = 0; i < _fieldEngines.Count; i++)
            {
                var fe = _fieldEngines[i];
                if (fe.Go == null) continue;
                _roleEnginesScratch.Add(new SiegeRoleAllocator.EngineSlotState
                {
                    EngineId = fe.OwnerUid,
                    Kind = fe.Kind,
                    WorldPos = new Vector3(fe.Go.transform.position.x, 0f, fe.Go.transform.position.z),
                    Rotation = fe.Kind == "ladder" ? Quaternion.identity : fe.Go.transform.rotation,
                    HasRamp = TryGetBoardingPoint(fe.OwnerUid, out var ladderBase),
                    RampBase = ladderBase,
                    Docked = fe.Docked,
                    Destroyed = fe.Destroyed
                });
            }
            _roleAllocator.Tick(_roleUnitsScratch, _roleEnginesScratch, southZ, false, false, false, false, null);
            foreach (var kv in _roleAllocator.Assignments)
            {
                int s = kv.Key;
                if (s < 0 || s >= _soldiers.Count) continue;
                var u = _soldiers[s];
                if (u == null || !u.IsAlive) continue;
                var asgn = kv.Value;
                u.AssignedSiegeRole = asgn.Role;
                u.AssignedSiegeSlotPos = asgn.TargetWorldPos;
                u.SiegeReserveReleased = false;
                Vector3 wp = asgn.TargetWorldPos;
                wp.y = BattleTerrainHeight.SampleHeight(wp.x, wp.z);
                u.transform.position = wp;
            }
        }

        private void DeployWallArchers()
        {
            if (ActiveCitySiege == null || BattleTerrainHeight.WallDecks.Count == 0) return;
            float southZ = ActiveCitySiege.GetSouthWallWorldZ();

            // Gather open southern wall_stone slots (skip towers/corners/gates so archers stand cleanly on battlements)
            var wallSlots = new List<Vector3>(16);
            foreach (var rec in ActiveCitySiege.Layout.EnumerateAll())
            {
                var def = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                if (def == null || !def.isWall || def.isGate || def.isDefenseTower || rec.state == BuildingState.Ruined) continue;
                Vector3 wc = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                bool onOuterSouth = Mathf.Abs(wc.z - southZ) <= 1.2f && Mathf.Abs(wc.x) >= 6f && Mathf.Abs(wc.x) <= 34f;
                bool onInnerSouth = Mathf.Abs(wc.z - (-39f)) <= 1.5f && Mathf.Abs(wc.x) >= 6f && Mathf.Abs(wc.x) <= 22f;
                if (!onOuterSouth && !onInnerSouth) continue;
                // Skip wall corner towers & exact gate/arrow-tower flanks
                int mask = ActiveCitySiege.Layout.GetWallBitmask(rec.gridX, rec.gridZ, ActiveCitySiege.ResolveDef);
                var (shape, _) = CityLayoutState.ResolveWallShape(mask);
                if (shape != WallShape.Straight) continue;
                float deckY = rec.level <= 1 ? 4.50f : 6.00f;
                wallSlots.Add(new Vector3(wc.x, deckY, wc.z));
            }
            if (wallSlots.Count == 0) return;

            // Prioritize outer south wall first, spread evenly across slots
            wallSlots.Sort((a, b) =>
            {
                int cmp = a.z.CompareTo(b.z);
                return cmp != 0 ? cmp : a.x.CompareTo(b.x);
            });

            int placed = 0;
            int step = Mathf.Max(1, wallSlots.Count / 8);
            int slotCursor = 0;
            for (int i = 0; i < _soldiers.Count && placed < 8; i++)
            {
                var s = _soldiers[i];
                if (s == null || !s.IsAlive || s.IsAlly || s.IsMounted || s.Role != SoldierRole.Archer) continue;
                int idx = Mathf.Min(wallSlots.Count - 1, slotCursor);
                Vector3 wp = wallSlots[idx];
                s.PlaceOnWall(wp, Quaternion.Euler(0f, 180f, 0f));
                s.SetOrder(ArmyOrder.Hold);
                placed++;
                slotCursor = (slotCursor + step) % wallSlots.Count;
            }
            Debug.Log($"[BattleVerticalSlice] Deployed {placed} defending archers atop walkable city walls (slots={wallSlots.Count}, ramps={BattleTerrainHeight.WallRamps.Count})");
        }

        /// <summary>
        /// Spawns a real human Siege Engineer ("器械手") standing behind each intact wall-mounted catapult
        /// on the thickened masonry rampart. If attackers climb wall_stairs and kill the operator,
        /// that catapult immediately stops firing!
        /// </summary>
        private void DeployTowerCrew()
        {
            _towerCrew.Clear();
            if (ActiveCitySiege == null) return;
            GameObject crewPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T1_Militia")
                ?? (enemySoldierPrefab != null ? enemySoldierPrefab : allySoldierPrefab);
            if (crewPrefab == null) return;

            int spawned = 0;
            foreach (var rec in ActiveCitySiege.Layout.EnumerateAll())
            {
                if (rec.state == BuildingState.Ruined) continue;
                var def = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                if (def == null || (def.id != "tower_catapult" && def.id != "tower_ballista_wall")) continue;

                int mask = ActiveCitySiege.Layout.GetWallBitmask(rec.gridX, rec.gridZ, ActiveCitySiege.ResolveDef);
                var (_, wRot) = CityLayoutState.ResolveWallShape(mask);
                float deckY = rec.level <= 1 ? 4.50f : 6.00f;
                Vector3 wc = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                // Place crew operator beside the catapult frame along the wall walkway
                Vector3 along = (wRot % 2 == 1) ? Vector3.right : Vector3.forward;
                Vector3 opPos = new(wc.x + along.x * 1.35f, deckY, wc.z + along.z * 1.35f);

                GameObject go = Instantiate(crewPrefab, opPos, Quaternion.Euler(0f, 180f, 0f));
                go.name = $"SiegeCrew_{rec.uid}_{def.id}";
                ForceImmediateIdlePose(go, spawned * 0.17f);
                var op = go.AddComponent<BattleSoldier>();
                op.Init(false, this, _hero, opPos, 1800 + spawned, SoldierRole.Infantry, "器械手", 85f, 1, false);
                op.ApplyWeaponMoveset(WeaponMovesetKind.OneHandBlade);
                op.ApplyFactionTint(false);
                op.PlaceOnWall(opPos, Quaternion.Euler(0f, 180f, 0f));
                op.SetOrder(ArmyOrder.Hold);
                _soldiers.Add(op);
                _towerCrew[rec.uid] = op;
                spawned++;
            }

            ActiveCitySiege.IsTowerCrewed = uid =>
            {
                // Non-crew-tracked engines (e.g. automated arrow towers) keep firing;
                // catapults with an assigned operator stop immediately when their operator falls!
                if (!_towerCrew.TryGetValue(uid, out var op)) return true;
                return op != null && op.IsAlive;
            };
            Debug.Log($"[BattleVerticalSlice] Deployed {spawned} siege crew operators behind wall-mounted catapults & ballistas.");
        }

        private void SpawnAttackerSiegeEngines()
        {
            _fieldEngines.Clear();
            DockedSiegeRampCount = 0;
            if (ActiveCitySiege == null) return;
            float southZ = ActiveCitySiege.GetSouthWallWorldZ();
            GameObject pusherPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T1_Militia") ?? allySoldierPrefab;

            void SpawnOne(int uid, string kind, string resName, string crewLabel, Vector3 startPos, Vector3 targetPos, float speed, float hp, float halfW, float halfLen, Vector3[] crewOffsets)
            {
                GameObject pf = ResourceCache.Load<GameObject>($"CitySiegeEngines/{resName}");
                if (pf == null) return;
                var go = Instantiate(pf, startPos, Quaternion.identity);
                go.name = $"FieldSiege_{kind}";

                // Ladders are CARRIED horizontally at shoulder height by soldiers until raised at the wall!
                if (kind == "ladder")
                {
                    go.transform.position = startPos + Vector3.up * 1.35f;
                    go.transform.rotation = Quaternion.Euler(78f, 0f, 0f);
                }

                // Visible glowing ground interaction ring showing where players & infantry stand to crew (up to 6!)
                GameObject ring = BuildCrewRingVisual(go.transform.position, SiegeCrewRadius);

                var eng = new FieldSiegeEngine
                {
                    OwnerUid = uid,
                    Kind = kind,
                    Go = go,
                    CrewRing = ring,
                    TargetPos = targetPos,
                    Speed = speed,
                    Hp = hp,
                    MaxHp = hp,
                    CrewCount = crewOffsets.Length,
                    RampHalfW = halfW,
                    RampHalfLen = halfLen,
                    InitialStart = startPos,
                    InitialTarget = targetPos
                };

                // Cache spin-ready wheels, ramming log, and hinged tower drawbridge!
                Transform visualT = go.transform.Find("Visual");
                float vScale = visualT != null ? visualT.localScale.y : 1f;
                eng.WheelRadius = Mathf.Max(0.18f, 0.48f * vScale);
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Contains("Wheel")) eng.Wheels.Add(t);
                    else if (t.name.Contains("Rammer_Log")) { eng.RamLog = t; eng.RamLogRestPos = t.localPosition; }
                    else if (t.name.Contains("Tower_Ramp")) { eng.TowerBridge = t; eng.TowerBridgeRestRot = t.localRotation; }
                }

                if (pusherPrefab != null)
                {
                    for (int c = 0; c < crewOffsets.Length; c++)
                    {
                        Vector3 pPos = startPos + crewOffsets[c];
                        var pGo = Instantiate(pusherPrefab, pPos, Quaternion.identity);
                        pGo.name = $"SiegePusher_{kind}_{c}";
                        ForceImmediateIdlePose(pGo, c * 0.23f);
                        var p = pGo.AddComponent<BattleSoldier>();
                        p.Init(true, this, _hero, pPos, 1900 + _fieldEngines.Count * 10 + c, SoldierRole.Infantry, crewLabel, 115f, 1, false);
                        p.ApplyWeaponMoveset(WeaponMovesetKind.OneHandBlade);
                        p.ApplyFactionTint(true);
                        p.SetOrder(ArmyOrder.Hold);
                        p.DedicatedSiegeEngineId = uid;
                        _soldiers.Add(p);
                        eng.Pushers.Add(p);
                        eng.PusherOffsets.Add(crewOffsets[c]);
                    }
                }
                _fieldEngines.Add(eng);
            }

            // 1. Battering Ram pushed by 3-man team on Imperial South Boulevard (up to 6 total with Hero/escorts!)
            SpawnOne(-901, "rammer", "Siege_Rammer", "冲车手",
                new Vector3(0f, 0f, southZ - 14f), new Vector3(0f, 0f, southZ - 4.2f), speed: 3.4f, hp: 1400f, halfW: 0f, halfLen: 0f,
                new[] { new Vector3(-1.8f, 0f, -2.1f), new Vector3(1.8f, 0f, -2.1f), new Vector3(0f, 0f, -3.4f) });
            // 2. Siege Tower ("云梯/攻城塔") pushed by 3-man team on East outer wall (rear wooden ladder -> flush climb + top drawbridge!)
            SpawnOne(-902, "siege_tower", "Siege_Tower", "云梯手",
                new Vector3(20f, 0f, southZ - 15f), new Vector3(20f, 0f, southZ - 3.6f), speed: 2.4f, hp: 1800f, halfW: 0.45f, halfLen: 1.34f,
                new[] { new Vector3(-1.7f, 0f, -1.6f), new Vector3(1.7f, 0f, -1.6f), new Vector3(0f, 0f, -2.3f) });

            Debug.Log($"[BattleVerticalSlice] Deployed {_fieldEngines.Count} attacker siege engines (rammer + siege_tower, crew max={MaxSiegeEngineCrew}).");
        }

        private static void ForceImmediateIdlePose(GameObject go, float normalizedOffset)
        {
            if (go == null) return;
            var anim = go.GetComponentInChildren<Animator>(true);
            if (anim == null || anim.runtimeAnimatorController == null) return;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (anim.HasState(0, Animator.StringToHash("idle")))
                anim.Play("idle", 0, normalizedOffset % 1f);
            anim.Update(0.05f);
        }

        private GameObject BuildCrewRingVisual(Vector3 center, float radius)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh) { enableInstancing = false };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1.0f, 0.78f, 0.22f, 0.55f));
            const int segs = 32;
            float inner = radius - 0.16f;
            var verts = new Vector3[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[i * 2] = new Vector3(ca * inner, 0.10f, sa * inner);
                verts[i * 2 + 1] = new Vector3(ca * radius, 0.10f, sa * radius);
                int n = (i + 1) % segs;
                int t = i * 6;
                tris[t] = i * 2; tris[t + 1] = n * 2 + 1; tris[t + 2] = i * 2 + 1;
                tris[t + 3] = i * 2; tris[t + 4] = n * 2; tris[t + 5] = n * 2 + 1;
            }
            var mesh = new Mesh { name = "CrewRingMesh" };
            mesh.vertices = verts; mesh.triangles = tris; mesh.RecalculateNormals();
            var go = new GameObject("SiegeCrewRing");
            go.transform.position = new Vector3(center.x, 0f, center.z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private void SyncEngineCrewPositions(FieldSiegeEngine e, Vector3 groundPos, Vector3? moveDir = null)
        {
            if (e.Go != null)
            {
                Vector3 dir = moveDir.HasValue && moveDir.Value.sqrMagnitude > 0.0001f ? moveDir.Value.normalized : Vector3.forward;
                Quaternion heading = Quaternion.LookRotation(dir, Vector3.up);
                if (e.Kind == "ladder" && !e.Docked)
                {
                    e.Go.transform.position = groundPos + Vector3.up * 1.25f;
                    e.Go.transform.rotation = heading * Quaternion.Euler(78f, 0f, 0f);
                }
                else
                {
                    e.Go.transform.position = groundPos;
                    e.Go.transform.rotation = e.Docked ? Quaternion.identity : heading;
                }
            }
            if (e.CrewRing != null) e.CrewRing.transform.position = new Vector3(groundPos.x, 0f, groundPos.z);
            // Only position the original carriers during setup. Live crews follow assigned slots.
            if (moveDir.HasValue || e.Kind == "rammer") return;
            for (int c = 0; c < e.Pushers.Count; c++)
            {
                var p = e.Pushers[c];
                if (p != null && p.IsAlive)
                {
                    p.gameObject.SetActive(true);
                    p.transform.position = groundPos + e.PusherOffsets[c];
                }
            }
        }

        /// <summary>
        /// Pre-battle Deployment API: allows the attacking player to place, reposition, or remove
        /// Siege_Rammer / Siege_Tower across the wide exterior zone outside the south outer wall before battle starts.
        /// </summary>
        public bool PlaceOrMoveSiegeEngine(string kind, Vector3 worldPos, out string message)
        {
            message = "";
            if (ActiveCitySiege == null) { message = "仅城市攻坚支持部署攻城器械"; return false; }
            float southZ = ActiveCitySiege.GetSouthWallWorldZ();
            float wallHalf = Mathf.Max(36f, Mathf.Abs(southZ));
            if (worldPos.z >= southZ - 4.5f)
            {
                message = "请将攻城器械部署在南外城墙外侧空地！";
                return false;
            }
            float maxX = Mathf.Max(40f, wallHalf - 4.0f);
            float x = Mathf.Clamp(worldPos.x, -maxX, maxX);
            float z = Mathf.Clamp(worldPos.z, southZ - 95f, southZ - 5.0f);
            Vector3 startPos = new(x, 0f, z);

            float targetOffsetZ = kind == "rammer" ? -4.2f : -3.6f;
            float targetX = x;
            if (kind == "rammer")
            {
                // Snap rammer approach to nearest south outer gate center when placed near the road
                float nearest = float.PositiveInfinity;
                foreach (var g in BattleTerrainHeight.GateCenters)
                {
                    float dx = Mathf.Abs(g.x - x);
                    if (Mathf.Abs(g.z - southZ) <= 2.5f && dx < nearest)
                    {
                        targetX = g.x;
                        nearest = dx;
                    }
                }
            }
            Vector3 targetPos = new(targetX, 0f, southZ + targetOffsetZ);

            FieldSiegeEngine found = null;
            for (int i = 0; i < _fieldEngines.Count; i++)
                if (_fieldEngines[i].Kind == kind && !_fieldEngines[i].Destroyed) { found = _fieldEngines[i]; break; }

            if (found != null)
            {
                found.Docked = false;
                found.TargetPos = targetPos;
                if (found.Go != null) found.Go.SetActive(true);
                if (found.CrewRing != null) found.CrewRing.SetActive(true);
                SyncEngineCrewPositions(found, startPos);
                string cn = kind == "rammer" ? "攻城车" : "云梯（攻城塔）";
                message = $"已部署【{cn}】至 ({x:F0}, {z:F0})（人力 {found.CrewCount}/{MaxSiegeEngineCrew}）";
                return true;
            }
            message = "未找到对应攻城器械（点击撤销部署可恢复默认 2 台）";
            return false;
        }

        public bool RemoveSiegeEngine(string kind, out string message)
        {
            for (int i = _fieldEngines.Count - 1; i >= 0; i--)
            {
                if (_fieldEngines[i].Kind != kind) continue;
                var e = _fieldEngines[i];
                BattleTerrainHeight.RemoveWallOwner(e.OwnerUid);
                if (e.Go != null) Destroy(e.Go);
                if (e.CrewRing != null) Destroy(e.CrewRing);
                for (int c = 0; c < e.Pushers.Count; c++)
                    if (e.Pushers[c] != null) { e.Pushers[c].IsAlive = false; e.Pushers[c].gameObject.SetActive(false); }
                _fieldEngines.RemoveAt(i);
                string cn = kind == "rammer" ? "攻城车" : "云梯（攻城塔）";
                message = $"已撤除【{cn}】";
                return true;
            }
            message = "当前无该攻城器械可撤除";
            return false;
        }

        public void ResetSiegeEnginePositions()
        {
            for (int i = 0; i < _fieldEngines.Count; i++)
            {
                var e = _fieldEngines[i];
                e.Docked = false;
                e.TargetPos = e.InitialTarget;
                SyncEngineCrewPositions(e, e.InitialStart);
            }
        }

        internal Vector3? SiegeKeep { get; private set; }
        internal float SiegeFrontZ { get; private set; }
        internal Vector3? InnerGate { get; private set; }
        internal bool InnerOpen { get; private set; }
        private readonly HashSet<Vector3> _oilGates = new();

        private static Vector3 PortalCenter(Vector3 cell)
        {
            foreach (var center in BattleTerrainHeight.GateCenters)
                if ((center - cell).sqrMagnitude <= 1.1f * 1.1f) return center;
            return cell;
        }

        private string SiegeObjective()
        {
            if (!OuterGateOpen) return DockedSiegeRampCount > 0 ? "登墙破门" : "进攻外城";
            if (InnerOpen || !InnerGate.HasValue) return "攻占主堡";
            var ram = GetSiegeEngineObject("rammer");
            if (!ram) return "进攻内门";
            if (_roleAllocator.ActiveRammerInnerReady == 0) return "冲车待补员";
            return ram.transform.position.z < InnerGate.Value.z - 5f ? "护送冲车" : "撞击内门";
        }

        private void UpdateInnerObjective(float southZ)
        {
            InnerGate = null;
            InnerOpen = false;
            OuterGateOpen = false;
            if (!SiegeKeep.HasValue) return;
            Vector3 keep = SiegeKeep.Value;
            foreach (var gate in BattleTerrainHeight.GateCenters)
            {
                if (gate.z <= southZ + 6f || gate.z >= keep.z || Mathf.Abs(gate.x - keep.x) > 12f) continue;
                if (!InnerGate.HasValue || (gate - keep).sqrMagnitude < (InnerGate.Value - keep).sqrMagnitude)
                    InnerGate = gate;
            }
            foreach (var breach in _roleBreachScratch)
            {
                if (!breach.IsGate) continue;
                if (Mathf.Abs(breach.WorldPos.z - southZ) <= 2.5f) OuterGateOpen = true;
                if (InnerGate.HasValue && (breach.WorldPos - InnerGate.Value).sqrMagnitude < .1f) InnerOpen = true;
            }

            // The portal may have fallen to infantry while the ram was still approaching.
            foreach (var engine in _fieldEngines)
            {
                if (engine.Destroyed || engine.Kind != "rammer" || !engine.Go) continue;
                foreach (var breach in _roleBreachScratch)
                {
                    if (!breach.IsGate || Mathf.Abs(engine.TargetPos.z + 4.2f - breach.WorldPos.z) > 1.5f ||
                        Mathf.Abs(engine.TargetPos.x - breach.WorldPos.x) > 4f) continue;
                    bool nextGate = InnerGate.HasValue && !InnerOpen && InnerGate.Value.z > breach.WorldPos.z;
                    engine.TargetPos = nextGate ? InnerGate.Value - Vector3.forward * 4.2f : keep;
                    engine.Docked = false;
                    engine.SlamTimer = .25f;
                    _hud?.ShowBanner(nextGate ? "外门已破，护送冲车进攻内门！" : "城门已破，进攻主城！", 2.5f);
                    break;
                }
            }
        }

        private static Vector3 FootAssaultPoint(float southZ)
        {
            float best = float.PositiveInfinity;
            Vector3 point = new(0f, 0f, southZ);
            foreach (var gate in BattleTerrainHeight.GateCenters)
            {
                if (Mathf.Abs(gate.z - southZ) > 2.5f || Mathf.Abs(gate.x) >= best) continue;
                best = Mathf.Abs(gate.x);
                point = gate;
            }
            if (!float.IsPositiveInfinity(best)) return point;
            foreach (var wall in BattleTerrainHeight.WallBoxes)
            {
                if (Mathf.Abs(wall.Cz - southZ) > 2.5f || Mathf.Abs(wall.Cx) >= best) continue;
                best = Mathf.Abs(wall.Cx);
                point = new Vector3(wall.Cx, 0f, wall.Cz);
            }
            return point;
        }

        private static bool TryGetBoardingPoint(int owner, out Vector3 bottom)
        {
            foreach (var ramp in BattleTerrainHeight.WallRamps)
            {
                if (ramp.OwnerUid != owner) continue;
                bottom = ramp.GetBottomWorld();
                return true;
            }
            bottom = default;
            return false;
        }

        private void UpdateFieldSiegeEngines(float dt)
        {
            if (ActiveCitySiege == null) return;
            if (_crewBannerCooldown > 0f) _crewBannerCooldown -= dt;
            float r2 = SiegeCrewRadius * SiegeCrewRadius;
            float southZ = ActiveCitySiege.GetSouthWallWorldZ();

            SiegeFrontZ = southZ;
            // Collect all broken gates & wall breaches for wave-gated funneling (max 50 active stormers/breach!)
            bool anyGateBroken = false;
            bool anyWallBreached = false;
            _roleBreachScratch.Clear();
            ActiveCitySiege.Layout.CollectAll(_siegeEnumScratch);
            for (int ri = 0; ri < _siegeEnumScratch.Count; ri++)
            {
                var rec = _siegeEnumScratch[ri];
                if (rec.state != BuildingState.Ruined) continue;
                var d = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                if (d == null) continue;
                if (d.isGate || d.isWall)
                {
                    if (d.isGate) anyGateBroken = true;
                    else anyWallBreached = true;
                    Vector2Int footprint = d.GetRotatedFootprint(rec.rotSteps);
                    Vector3 opening = new((rec.gridX + footprint.x * .5f) * CityBuildingCatalog.CellSize,
                        0f, (rec.gridZ + footprint.y * .5f) * CityBuildingCatalog.CellSize);
                    if (d.isGate)
                    {
                        // Twin towers occupy two cells but share one portal and one wave budget.
                        opening = PortalCenter(opening);
                        bool duplicate = false;
                        foreach (var prior in _roleBreachScratch)
                        {
                            if (!prior.IsGate || (prior.WorldPos - opening).sqrMagnitude > .01f) continue;
                            duplicate = true;
                            break;
                        }
                        if (duplicate) continue;
                    }
                    _roleBreachScratch.Add(new SiegeRoleAllocator.BreachPoint
                    {
                        BreachId = rec.uid,
                        WorldPos = opening,
                        IsGate = d.isGate
                    });
                }
            }
            UpdateInnerObjective(southZ);
            bool anyDocked = DockedSiegeRampCount > 0;

            // Build zero-GC snapshots for unified 4-tier SiegeRoleAllocator!
            _roleUnitsScratch.Clear();
            for (int s = 0; s < _soldiers.Count; s++)
            {
                var u = _soldiers[s];
                if (u == null || !u.IsAlive || !u.IsAlly) continue;
                _roleUnitsScratch.Add(new SiegeRoleAllocator.UnitSnapshot
                {
                    UnitId = s,
                    Position = u.transform.position,
                    Alive = true,
                    IsArcher = u.Role == SoldierRole.Archer,
                    IsMounted = u.IsMounted,
                    IsOnWall = u.IsOnWall || u.IsOnRamp,
                    DedicatedEngineId = u.DedicatedSiegeEngineId
                });
            }

            bool heroOperatingRammer = false;
            _roleEnginesScratch.Clear();
            for (int i = 0; i < _fieldEngines.Count; i++)
            {
                var fe = _fieldEngines[i];
                if (fe.Go == null) continue;
                if (fe.Kind == "rammer" && !fe.Destroyed && _hero != null && _hero.IsAlive && !_hero.IsMounted && !_hero.IsOnWall)
                {
                    float hx = _hero.transform.position.x - fe.Go.transform.position.x;
                    float hz = _hero.transform.position.z - fe.Go.transform.position.z;
                    if (hx * hx + hz * hz <= r2) heroOperatingRammer = true;
                }
                _roleEnginesScratch.Add(new SiegeRoleAllocator.EngineSlotState
                {
                    EngineId = fe.OwnerUid,
                    Kind = fe.Kind,
                    WorldPos = new Vector3(fe.Go.transform.position.x, 0f, fe.Go.transform.position.z),
                    Rotation = fe.Kind == "ladder" && !fe.Docked ? Quaternion.identity : fe.Go.transform.rotation,
                    HasRamp = TryGetBoardingPoint(fe.OwnerUid, out var ladderBase),
                    RampBase = ladderBase,
                    Docked = fe.Docked,
                    Destroyed = fe.Destroyed
                });
            }

            _roleAllocator.Tick(_roleUnitsScratch, _roleEnginesScratch, southZ, anyGateBroken, anyWallBreached, anyDocked, heroOperatingRammer, _roleBreachScratch,
                _roleEnginesScratch.Count == 0 && _roleBreachScratch.Count == 0 ? FootAssaultPoint(southZ) : null, InnerGate, InnerOpen);

            // Rammer Clearing Corridor: part ALL non-crew allies left/right out of a 6m wide x 5m forward lane!
            for (int i = 0; i < _fieldEngines.Count; i++)
            {
                var fe = _fieldEngines[i];
                if (fe.Kind != "rammer" || fe.Destroyed || fe.Docked || fe.Go == null) continue;
                Vector3 rp = fe.Go.transform.position;
                Vector3 rFwd = fe.Go.transform.forward; rFwd.y = 0f;
                if (rFwd.sqrMagnitude < 0.01f) rFwd = Vector3.forward; else rFwd.Normalize();
                Vector3 rRight = new(rFwd.z, 0f, -rFwd.x);
                for (int s = 0; s < _soldiers.Count; s++)
                {
                    var u = _soldiers[s];
                    if (u == null || !u.IsAlive || !u.IsAlly || u.IsOnWall || u.IsOnRamp) continue;
                    if (_roleAllocator.Assignments.TryGetValue(s, out var aChk) &&
                        (aChk.Role == SiegeRole.RammerInnerOperator || aChk.Role == SiegeRole.RammerOuterEscort))
                        continue;
                    Vector3 rel = u.transform.position - rp;
                    float fwd = rel.x * rFwd.x + rel.z * rFwd.z;
                    float lat = rel.x * rRight.x + rel.z * rRight.z;
                    if (fwd >= -3.6f && fwd <= 8.2f && Mathf.Abs(lat) <= 3.0f)
                    {
                        float side = lat >= 0f ? 1f : -1f;
                        float push = (3.35f - Mathf.Abs(lat)) * dt * 9.5f;
                        u.transform.position += rRight * (side * Mathf.Clamp(push, 0.04f, 0.45f));
                    }
                }
            }

            // Push live 4-tier role assignments back onto every allied BattleSoldier!
            for (int s = 0; s < _soldiers.Count; s++)
            {
                var u = _soldiers[s];
                if (u == null || !u.IsAlive || !u.IsAlly) continue;
                u.SiegeReserveReleased = _roleAllocator.ReserveReleased;
                if (_roleAllocator.Assignments.TryGetValue(s, out var asgn))
                {
                    u.AssignedSiegeRole = asgn.Role;
                    u.AssignedSiegeSlotPos = asgn.TargetWorldPos;
                }
                else
                {
                    u.AssignedSiegeRole = SiegeRole.None;
                }
            }

            for (int i = 0; i < _fieldEngines.Count; i++)
            {
                var e = _fieldEngines[i];
                if (e.Go == null) continue;
                if (e.Destroyed)
                {
                    if (e.Kind == "rammer") _crowd?.UpsertRammerAgent(e.OwnerUid, Vector3.zero, Vector3.zero, 3.25f, false);
                    continue;
                }

                // Rammer strictly uses inner 6 operator count N (0..6) linearly driving speed & slam damage!
                Vector3 engXZ = new(e.Go.transform.position.x, 0f, e.Go.transform.position.z);
                bool heroOperating = false;
                if (e.Kind == "rammer")
                {
                    e.CrewCount = _roleAllocator.ActiveRammerInnerReady;
                    heroOperating = heroOperatingRammer;
                }
                else
                {
                    int crew = 0;
                    if (_hero != null && _hero.IsAlive && !_hero.IsMounted && !_hero.IsOnWall)
                    {
                        float hx = _hero.transform.position.x - engXZ.x;
                        float hz = _hero.transform.position.z - engXZ.z;
                        if (hx * hx + hz * hz <= r2) { crew++; heroOperating = true; }
                    }
                    for (int s = 0; s < _soldiers.Count && crew < MaxSiegeEngineCrew; s++)
                    {
                        var u = _soldiers[s];
                        if (u == null || !u.IsAlive || !u.IsAlly || u.IsMounted || u.IsOnWall || u.Role == SoldierRole.Archer) continue;
                        float dx = u.transform.position.x - engXZ.x;
                        float dz = u.transform.position.z - engXZ.z;
                        if (dx * dx + dz * dz <= r2) crew++;
                    }
                    e.CrewCount = Mathf.Min(crew, MaxSiegeEngineCrew);
                }

                float speedMult = ComputeSiegeCrewSpeedMult(e.CrewCount);
                if (heroOperating && _crewBannerCooldown <= 0f)
                {
                    _crewBannerCooldown = 1.6f;
                    string cn = e.Kind == "rammer" ? "攻城冲车" : (e.Kind == "siege_tower" ? "井阑攻城塔" : "侧翼云梯");
                    string extra = e.Kind == "rammer" ? $" · 破门伤 {ComputeRammerSlamDamage(e.CrewCount):F0}" : "";
                    _hud?.ShowBanner($"正在操控【{cn}】 · 人力 {e.CrewCount}/{MaxSiegeEngineCrew} · 速度×{speedMult:F2}{extra}", 1.5f);
                }

                // Animate battering log punch recoil when slamming gates!
                if (e.RamLog != null && e.LogRecoilTimer > 0f)
                {
                    e.LogRecoilTimer = Mathf.Max(0f, e.LogRecoilTimer - dt);
                    float phase = 1f - (e.LogRecoilTimer / 0.36f);
                    float thrust = phase < 0.25f ? Mathf.Lerp(-0.6f, 1.15f, phase / 0.25f) : Mathf.Lerp(1.15f, 0f, (phase - 0.25f) / 0.75f);
                    e.RamLog.localPosition = e.RamLogRestPos + Vector3.forward * thrust;
                }
                // Animate hinged drawbridge lowering smoothly onto the 6.00m wall deck when Siege Tower docks!
                if (e.TowerBridge != null && e.Docked && e.BridgeDrop01 < 1f)
                {
                    e.BridgeDrop01 = Mathf.Min(1f, e.BridgeDrop01 + dt * 1.45f);
                    e.TowerBridge.localRotation = e.TowerBridgeRestRot * Quaternion.Euler(Mathf.SmoothStep(0f, 82f, e.BridgeDrop01), 0f, 0f);
                }

                // Zero operators -> engine stalls completely!
                if (e.CrewCount <= 0)
                {
                    if (e.Kind == "rammer") _crowd?.UpsertRammerAgent(e.OwnerUid, engXZ, Vector3.zero, 3.25f, true);
                    continue;
                }

                if (!e.Docked)
                {
                    Vector3 deltaMove = e.TargetPos - engXZ;
                    float distStep = Mathf.Min(deltaMove.magnitude, e.Speed * speedMult * dt);
                    Vector3 moveDir = deltaMove.sqrMagnitude > 0.0001f ? deltaMove.normalized : Vector3.forward;
                    Vector3 next = engXZ + moveDir * distStep;
                    // Hard surface stop for Siege_Rammer: NEVER let the 3.2m front ram head penetrate an intact HQ Keep!
                    bool ramHitHqSurface = false;
                    if (e.Kind == "rammer" && ActiveCitySiege != null)
                    {
                        foreach (var rec in ActiveCitySiege.Layout.EnumerateAll())
                        {
                            if (rec.state == BuildingState.Ruined) continue;
                            var d = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                            if (d == null || !d.isHQ) continue;
                            if (BattleTerrainHeight.TryGetBuildingBox(rec.uid, out WallBox hqBox))
                            {
                                float surfDist = BattleTerrainHeight.DistanceToBoxXZ(in hqBox, next);
                                if (surfDist <= 3.85f)
                                {
                                    Vector2 edge = BattleTerrainHeight.ClosestPointOnBoxXZ(in hqBox, next);
                                    Vector3 cp = new(edge.x, 0f, edge.y);
                                    Vector3 away = next - cp; away.y = 0f;
                                    if (away.sqrMagnitude < 0.0001f) away = -moveDir; else away.Normalize();
                                    next = cp + away * 3.85f;
                                    e.TargetPos = next;
                                    ramHitHqSurface = true;
                                    break;
                                }
                            }
                        }
                    }
                    SyncEngineCrewPositions(e, next, moveDir);
                    if (e.Kind == "rammer")
                        _crowd?.UpsertRammerAgent(e.OwnerUid, next, ramHitHqSurface ? Vector3.zero : (dt > 0.0001f ? (moveDir * (distStep / dt)) : Vector3.zero), 3.25f, true);

                    // Spin ALL wheels physically around local X axis proportional to distance rolled!
                    if (!ramHitHqSurface && e.Wheels.Count > 0 && distStep > 0.0001f)
                    {
                        float spinDeg = (distStep / Mathf.Max(0.18f, e.WheelRadius)) * Mathf.Rad2Deg;
                        for (int w = 0; w < e.Wheels.Count; w++)
                        {
                            if (e.Wheels[w] != null)
                                e.Wheels[w].Rotate(spinDeg, 0f, 0f, Space.Self);
                        }
                    }

                    if (ramHitHqSurface || (next - e.TargetPos).sqrMagnitude <= 0.04f)
                    {
                        e.Docked = true;
                        // Snap carried scaling ladder upright leaning cleanly against the 6.00m castle wall!
                        if (e.Kind == "ladder" && e.Go != null)
                        {
                            e.Go.transform.position = new Vector3(e.TargetPos.x, 0f, southZ - 1.95f);
                            e.Go.transform.rotation = Quaternion.identity;
                        }
                        if (e.CrewRing != null) e.CrewRing.SetActive(false);

                        if (e.Kind == "siege_tower")
                        {
                            // Snap tower squarely to TargetPos and measure the ACTUAL TowerBoardingLadder mesh bounds
                            // so climbing soldiers hug every wooden rung from ground (0m) to tower deck (6.00m),
                            // then walk flat across the tower platform & lowered drawbridge onto the castle wall!
                            if (e.Go != null)
                            {
                                e.Go.transform.position = e.TargetPos;
                                e.Go.transform.rotation = Quaternion.identity;
                            }

                            float ladderX = e.TargetPos.x;
                            float ladderBotZ = e.TargetPos.z - 3.49f;
                            float ladderTopZ = e.TargetPos.z - 0.81f;
                            if (e.Go != null)
                            {
                                Transform ladT = e.Go.transform.Find("TowerBoardingLadder");
                                if (ladT != null)
                                {
                                    var ladRenderers = ladT.GetComponentsInChildren<Renderer>(true);
                                    if (ladRenderers.Length > 0)
                                    {
                                        Bounds lb = ladRenderers[0].bounds;
                                        for (int rIdx = 1; rIdx < ladRenderers.Length; rIdx++)
                                            lb.Encapsulate(ladRenderers[rIdx].bounds);
                                        ladderX = lb.center.x;
                                        // Slight rear offset (-0.16m bottom, -0.10m top) so climber's body & hands hug the outer rungs cleanly
                                        ladderBotZ = lb.min.z - 0.16f;
                                        ladderTopZ = lb.max.z - 0.10f;
                                    }
                                }
                            }

                            float rampCenterZ = (ladderBotZ + ladderTopZ) * 0.5f;
                            float rampHalfLen = Mathf.Max(0.85f, (ladderTopZ - ladderBotZ) * 0.5f);
                            BattleTerrainHeight.WallRamps.Add(WallRamp.Create(
                                e.OwnerUid, ladderX, rampCenterZ,
                                halfW: 0.45f, halfLen: rampHalfLen, yawRad: 0f, bottomY: 0f, topY: 6.00f,
                                isSingleFile: true, climbSpeed: 1.45f));

                            // Walkable top platform + lowered drawbridge connecting ladder top seamlessly to castle wall deck!
                            float deckMinZ = ladderTopZ - 0.25f;
                            float deckMaxZ = southZ + 0.90f;
                            float deckCenterZ = (deckMinZ + deckMaxZ) * 0.5f;
                            float deckHalfZ = Mathf.Max(1.0f, (deckMaxZ - deckMinZ) * 0.5f);
                            BattleTerrainHeight.WallDecks.Add(WallDeck.Create(
                                e.OwnerUid, ladderX, deckCenterZ,
                                halfX: 1.35f, halfZ: deckHalfZ, yawRad: 0f, deckY: 6.00f));

                            DockedSiegeRampCount++;
                            _crowd?.MarkNavObstaclesDirty();
                            _feedback?.EmitDust(e.TargetPos, 12, 1.5f);
                            _hud?.ShowBanner($"云梯已靠墙放下吊桥（{e.CrewCount}/{MaxSiegeEngineCrew}人）！步兵紧贴木梯登城！", 2.4f);

                            GameObject vPf = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T2_Shield") ?? allySoldierPrefab;
                            if (vPf != null)
                            {
                                for (int v = 0; v < 3; v++)
                                {
                                    Vector3 vPos = new(e.TargetPos.x + (v - 1) * 0.9f, 6.00f, southZ + 0.1f);
                                    var vGo = Instantiate(vPf, vPos, Quaternion.identity);
                                    vGo.name = $"TowerVanguard_{v}";
                                    var vs = vGo.AddComponent<BattleSoldier>();
                                    vs.Init(true, this, _hero, vPos, 1950 + v, SoldierRole.Infantry, "云梯锐士", 130f, 1, false);
                                    vs.ApplyWeaponMoveset(WeaponMovesetKind.OneHandShield);
                                    vs.ApplyFactionTint(true);
                                    vs.PlaceOnWall(vPos, Quaternion.identity);
                                    vs.SetOrder(ArmyOrder.Charge);
                                    _soldiers.Add(vs);
                                }
                            }
                        }
                    }
                }
                else if (e.Kind == "rammer")
                {
                    _crowd?.UpsertRammerAgent(e.OwnerUid, engXZ, Vector3.zero, 3.25f, true);
                    e.SlamTimer -= dt;
                    if (e.SlamTimer <= 0f)
                    {
                        e.SlamTimer = ComputeRammerInterval(e.CrewCount);
                        PlacedBuildingRecord bestGate = null;
                        PlacedBuildingRecord bestHq = null;
                        float bestGateSq = 11.5f * 11.5f;
                        float bestHqSurf = 6.5f;
                        Vector3 hqHitPt = e.TargetPos + Vector3.forward * 2.2f;
                        foreach (var rec in ActiveCitySiege.Layout.EnumerateAll())
                        {
                            if (rec.state == BuildingState.Ruined) continue;
                            var d = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                            if (d == null) continue;
                            if (d.isGate)
                            {
                                Vector3 gc = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                                float sq = (gc - e.Go.transform.position).sqrMagnitude;
                                if (sq < bestGateSq) { bestGateSq = sq; bestGate = rec; }
                            }
                            else if (d.isHQ)
                            {
                                if (BattleTerrainHeight.TryGetBuildingBox(rec.uid, out WallBox hb))
                                {
                                    float surf = BattleTerrainHeight.DistanceToBoxXZ(in hb, e.Go.transform.position);
                                    if (surf <= bestHqSurf)
                                    {
                                        bestHqSurf = surf;
                                        bestHq = rec;
                                        Vector2 edge = BattleTerrainHeight.ClosestPointOnBoxXZ(in hb, e.Go.transform.position);
                                        hqHitPt = new Vector3(edge.x, 0f, edge.y);
                                    }
                                }
                                else
                                {
                                    Vector3 gc = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                                    float dApprox = Vector3.Distance(gc, e.Go.transform.position);
                                    if (dApprox <= 12.5f) { bestHqSurf = dApprox; bestHq = rec; hqHitPt = gc; }
                                }
                            }
                        }
                        PlacedBuildingRecord slamTarget = bestGate ?? bestHq;
                        if (slamTarget != null)
                        {
                            var targetDef = ActiveCitySiege.ResolveDef(slamTarget.buildingDefId);
                            bool isHq = targetDef != null && targetDef.isHQ;
                            float slamDmg = ComputeRammerSlamDamage(e.CrewCount);
                            float maxHp = targetDef.GetMaxHp(slamTarget.level);
                            ActiveCitySiege.DamageBuilding(slamTarget.uid, slamDmg, FactionId.Shu);
                            e.LogRecoilTimer = 0.36f;
                            Vector3 hitPt = isHq ? hqHitPt : (e.TargetPos + Vector3.forward * 2.2f);
                            _feedback?.SpawnShockwave(hitPt, 0.45f, 5.4f, 0.42f, new Color(1f, 0.65f, 0.22f, 0.96f));
                            _feedback?.EmitDust(hitPt, 14, 1.5f);
                            _feedback?.EmitSparks(hitPt + Vector3.up * 1.4f, new Color(1f, 0.80f, 0.35f), 10);
                            _hero?.AddTrauma(0.28f);
                            _audio?.PlayBossSlam();
                            if (slamTarget.state == BuildingState.Ruined)
                            {
                                if (isHq)
                                {
                                    _hud?.ShowBanner("主城已被攻城锤撞破！城池陷落！", 3.5f);
                                    e.Destroyed = true; // Victory already fired via OnCityCaptured!
                                }
                            }
                            else
                            {
                                int pct = Mathf.Clamp(Mathf.RoundToInt((slamTarget.hp / Mathf.Max(1f, maxHp)) * 100f), 0, 100);
                                _hud?.ShowBanner(isHq
                                    ? $"攻城锤轰击主城（{e.CrewCount}/{MaxSiegeEngineCrew}人 · -{slamDmg:F0}）主城耐久 {pct}%"
                                    : $"冲车撞门（{e.CrewCount}/{MaxSiegeEngineCrew}人 · -{slamDmg:F0}）城门耐久 {pct}%", 1.3f);
                            }
                        }
                    }
                }
            }
        }

        private void UpdateGateHotOil(float dt)
        {
            if (ActiveCitySiege == null) return;
            _gateOilTimer -= dt;
            if (_gateOilTimer > 0f) return;
            _gateOilTimer = 6.5f;
            _oilGates.Clear();

            ActiveCitySiege.Layout.CollectAll(_siegeEnumScratch);
            for (int oi = 0; oi < _siegeEnumScratch.Count; oi++)
            {
                var rec = _siegeEnumScratch[oi];
                if (rec.state == BuildingState.Ruined) continue;
                var d = ActiveCitySiege.ResolveDef(rec.buildingDefId);
                if (d == null || !d.isGate) continue;
                Vector3 gc = PortalCenter(CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ));
                if (!_oilGates.Add(gc)) continue;
                bool hitAny = false;
                for (int i = 0; i < _soldiers.Count; i++)
                {
                    var s = _soldiers[i];
                    if (s == null || !s.IsAlive || !s.IsAlly || s.IsOnWall) continue;
                    float dx = s.transform.position.x - gc.x;
                    float dz = s.transform.position.z - gc.z;
                    if (dx * dx + dz * dz <= 4.8f * 4.8f)
                    {
                        s.TakeHit(Vector3.down, 22f, false, 0.25f, "hit_right", 0.04f, ItemTier.T3, true);
                        hitAny = true;
                    }
                }
                if (hitAny)
                {
                    _feedback?.SpawnShockwave(gc + Vector3.up * 0.2f, 0.4f, 4.8f, 0.45f, new Color(1f, 0.36f, 0.06f, 0.95f));
                    _feedback?.EmitDust(gc + Vector3.up * 0.4f, 12, 1.5f);
                }
            }
        }

        private void SpawnRoster(bool ally, float zBase, Roster roster, int cap, float[] scales, OfficerDef allyOff,
            Color? foeColor, int[] custom, CustomTroopLibrary lib)
        {
            var ranks = new OpeningRanks(ally, zBase);
            int total = roster?.Total ?? 0;
            float ratio = total > cap ? (float)cap / total : 1f;
            var amounts = new int[CampaignConstants.TroopKindCount];
            for (int k = 0; k < amounts.Length; k++)
            {
                scales[k] = 1f;
                int orig = roster?.counts[k] ?? 0;
                if (orig <= 0 || CampaignCatalog.Units[k].Deprecated) continue;
                amounts[k] = Mathf.Max(1, Mathf.RoundToInt(orig * ratio));
                scales[k] = (float)orig / amounts[k];
                ranks.Count(CampaignCatalog.Units[k].Branch, amounts[k]);
            }
            if (custom != null && lib?.slots != null)
            {
                for (int i = 0; i < custom.Length && i < lib.slots.Length; i++)
                {
                    var def = lib.slots[i];
                    if (custom[i] <= 0 || def == null) continue;
                    def.EnsureEquipDefaults();
                    def.Clamp();
                    ranks.Count(def.SyncFromEquipment().Branch, custom[i]);
                }
            }
            ranks.Arrange();
            int slot = 0;
            for (int k = 0; k < amounts.Length; k++)
            {
                int spawn = amounts[k];
                if (spawn == 0) continue;
                TroopKind kind = (TroopKind)k;
                UnitDef def = CampaignCatalog.Units[k];
                var loadout = TroopLoadout.Official(kind);
                SoldierRole role = loadout.Role;
                var uniform = ResourceCache.Load<GameObject>(FieldUniforms.Folder + FieldUniforms.Stock(kind));
                GameObject prefab = uniform ? uniform : ResolveUnifiedSoldierPrefab(loadout, def.Heavy, ally);
                if (!prefab) continue;
                var mount = loadout.Mounted ? EquipmentCatalog.FindMount(EquipmentCatalog.GetOfficialRecipe(kind).MountId) : null;
                var horse = mount != null ? MountVisualCatalog.ResolvePrefab(mount) ?? warHorsePrefab : null;

                float hpBonus = ally && allyOff.Specialty == Branch.Infantry && def.Branch == Branch.Infantry ? 26f : 0f;
                float rangeMult = ally && allyOff.Specialty == Branch.Archer && def.Branch == Branch.Archer ? 1.35f : 1f;
                float speedMult = (ally && allyOff.Specialty == Branch.Cavalry && def.Branch == Branch.Cavalry ? 1.25f : 1f)
                                * (def.Branch == Branch.Cavalry ? 1.35f : 1f);

                for (int i = 0; i < spawn; i++)
                {
                    Vector3 pos = ranks.Next(def.Branch);
                    GameObject go = Instantiate(prefab, pos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                    go.name = $"{(ally ? "Ally" : "Enemy")}_{kind}_{i}";
                    var soldier = go.AddComponent<BattleSoldier>();
                    soldier.Dress(_armory, loadout.Weapon, loadout.Shield, uniform ? (ally ? 9 : 3) : -1);
                    soldier.Init(ally, this, _hero, pos, slot + (ally ? 0 : 1000), role, "", 0f, 1, def.Heavy);
                    soldier.ApplyUnitProfile(kind, loadout, hpBonus, rangeMult, speedMult, foeColor);
                    soldier.ApplyFactionTint(ally);
                    if (horse)
                    {
                        soldier.AttachMount(horse, soldier.TeamColor, mount, mount.DefaultHorseArmor);
                        _mountedAiCount++;
                    }
                    soldier.SetFormationSlot(slot);
                    soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                    _soldiers.Add(soldier);
                    slot++;
                }
            }
            if (custom != null && lib?.slots != null)
                SpawnCustomTroops(ally, ranks, slot, custom, lib, foeColor);
        }

        private void SpawnCustomTroops(bool ally, OpeningRanks ranks, int slot, int[] counts, CustomTroopLibrary lib, Color? foeColor)
        {
            for (int sIdx = 0; sIdx < counts.Length && sIdx < lib.slots.Length; sIdx++)
            {
                int spawn = Mathf.Max(0, counts[sIdx]);
                if (spawn == 0) continue;
                CustomTroopDef def = lib.slots[sIdx];
                if (def == null) continue;
                var stats = def.SyncFromEquipment(updateLook: false);
                var loadout = TroopLoadout.Custom(def, stats);
                SoldierRole role = loadout.Role;
                var baked = ResourceCache.Load<GameObject>(FieldUniforms.Folder + FieldUniforms.BodyKey(def.ToHeroRecipe()));
                GameObject uniform = baked ? null : BattleSoldier.BuildUniform(_armory, def);
                GameObject prefab = baked ? baked : uniform ? uniform : ResolveUnifiedSoldierPrefab(loadout, stats.Heavy, ally);
                if (!prefab) continue;
                var mount = loadout.Mounted ? EquipmentCatalog.FindMount(def.mountId, def.MaxEquipTier) : null;
                var horse = mount != null ? MountVisualCatalog.ResolvePrefab(mount) ?? warHorsePrefab : null;

                for (int i = 0; i < spawn; i++)
                {
                    Vector3 pos = ranks.Next(stats.Branch);
                    GameObject go = Instantiate(prefab, pos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                    go.name = $"{(ally ? "Ally" : "Enemy")}_Custom_{def.name}_{i}";
                    if (uniform) go.SetActive(true);
                    if (baked) go.transform.Find("VisualRoot").localScale = new Vector3(def.widthScale, def.heightScale, def.widthScale);
                    var soldier = go.AddComponent<BattleSoldier>();
                    soldier.Dress(_armory, loadout.Weapon, loadout.Shield, uniform || baked ? def.paletteIndex : -1);
                    soldier.Init(ally, this, _hero, pos, 500 + slot + (ally ? 0 : 1000), role, def.name, stats.FinalHp, 1, stats.Heavy);
                    soldier.ApplyCustomTroop(def, stats, loadout, foeColor);
                    soldier.ApplyFactionTint(ally);
                    if (horse)
                    {
                        Color saddle = def.horseTintIndex > 0 ? CustomTroopDef.ColorValues[def.horseTintIndex] : soldier.TeamColor;
                        soldier.AttachMount(horse, saddle, mount, def.horseArmorTier);
                        _mountedAiCount++;
                    }
                    soldier.SetFormationSlot(slot);
                    soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                    _soldiers.Add(soldier);
                    slot++;
                }
                if (uniform) Destroy(uniform);
            }
        }

        private void AnnounceWave(int wave)
        {
            _hud?.ShowBanner($"桥头阻击战  ·  第 {wave} 波", 1.9f);
            _audio?.SetBattleCue(wave >= 3 ? BgmCue.BattleBoss : BgmCue.Battle, AmbienceCue.WindBridge);
            _audio?.PlayHorn();
            _audio?.PlayWarDrum();
            _audio?.SetCombatActive(true);
        }

        private void SpawnAllyFormation(float zBase, int count, int wave)
        {
            int spearmen = Mathf.Max(0, Mathf.RoundToInt(count * 0.34f));
            int infantry = Mathf.Max(0, count - spearmen);
            if (infantry > 0) SpawnFormation(true, zBase, infantry, SoldierRole.Infantry, wave);
            if (spearmen > 0) SpawnFormation(true, zBase - 4.6f, spearmen, SoldierRole.Spearman, wave);
        }

        private void SpawnWaveEnemies(int wave)
        {
            int total = enemiesCount + (wave - 1) * 8;
            int archers = Mathf.Clamp(Mathf.RoundToInt(total * 0.22f), 6, 16);
            int spearmen = Mathf.Clamp(Mathf.RoundToInt(total * 0.25f), 6, 18);
            int infantry = Mathf.Max(8, total - archers - spearmen - 1);

            SpawnFormation(false, 8.8f, infantry, SoldierRole.Infantry, wave);
            SpawnFormation(false, 13.4f, spearmen, SoldierRole.Spearman, wave);
            SpawnFormation(false, 17.6f, archers, SoldierRole.Archer, wave);

            string bossName = ((wave - 1) % 5) switch
            {
                0 => "李典",
                1 => "曹洪",
                2 => "夏侯渊",
                3 => "张辽",
                _ => "徐晃"
            };
            GameObject bossPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/Boss_Leader")
                ?? (bossGeneralPrefab != null ? bossGeneralPrefab : (generalPrefabs != null && generalPrefabs.Length > 1 ? generalPrefabs[1] : enemySoldierPrefab));
            if (bossPrefab != null)
            {
                float bx = BattleTerrainHeight.SampleRoadCenterX(14.5f);
                float by = BattleTerrainHeight.SampleHeight(bx, 14.5f);
                var bossPos = new Vector3(bx, by, 14.5f);
                GameObject bossGo = Instantiate(bossPrefab, bossPos, Quaternion.Euler(0f, 180f, 0f));
                bossGo.name = $"EnemyCommander_{bossName}";
                bossGo.transform.localScale = Vector3.one;
                var trails = bossGo.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;

                var boss = bossGo.AddComponent<BattleSoldier>();
                boss.Init(false, this, _hero, bossPos, 900 + wave, SoldierRole.Infantry, bossName, 170f + (wave - 1) * 20f, wave, true);
                boss.ApplyWeaponMoveset(WeaponMovesetKind.TwoHandHeavy);
                boss.ApplyFactionTint(false);
                boss.IsRepresentativeBoss = true;
                boss.SetOrder(ArmyOrder.Charge);
                _soldiers.Add(boss);
                ActiveBoss = boss;
            }
        }

        private GameObject ResolveUnifiedSoldierPrefab(in TroopLoadout loadout, bool heavy, bool ally)
        {
            string path = loadout.Ranged ? "Soldiers/Humanoid/T_Archer"
                : heavy ? "Soldiers/Humanoid/T3_Heavy"
                : loadout.Shield > 0 ? "Soldiers/Humanoid/T2_Shield"
                : "Soldiers/Humanoid/T1_Militia";
            var fallback = ally ? allySoldierPrefab : loadout.Ranged && enemyArcherPrefab ? enemyArcherPrefab : enemySoldierPrefab;
            return ResourceCache.Load<GameObject>(path) ?? fallback;
        }

        private static WeaponMovesetKind ResolveSoldierMoveset(SoldierRole role, bool elite, int idx)
        {
            if (role == SoldierRole.Archer) return WeaponMovesetKind.Bow;
            if (role == SoldierRole.Spearman) return WeaponMovesetKind.Polearm;
            if (elite) return WeaponMovesetKind.TwoHandHeavy;
            return (idx % 2 == 0) ? WeaponMovesetKind.OneHandShield : WeaponMovesetKind.OneHandBlade;
        }

        private void SpawnFormation(bool ally, float zBase, int count, SoldierRole role, int wave, bool useBatStressFallback = false)
        {
            GameObject fallbackPrefab = ally
                ? allySoldierPrefab
                : (role == SoldierRole.Archer && enemyArcherPrefab != null ? enemyArcherPrefab : enemySoldierPrefab);
            if (fallbackPrefab == null) return;

            // Unified weapon-driven Humanoid tier prefabs for ALL normal battle roles (Archers/Spearman/Elite/Shield/Militia)
            GameObject t1Human = !useBatStressFallback ? ResourceCache.Load<GameObject>("Soldiers/Humanoid/T1_Militia") : null;
            GameObject t2Human = !useBatStressFallback ? ResourceCache.Load<GameObject>("Soldiers/Humanoid/T2_Shield") : null;
            GameObject t3Human = !useBatStressFallback ? ResourceCache.Load<GameObject>("Soldiers/Humanoid/T3_Heavy") : null;
            GameObject archHuman = !useBatStressFallback ? ResourceCache.Load<GameObject>("Soldiers/Humanoid/T_Archer") : null;
            GameObject pikeHuman = t3Human;
            if (!useBatStressFallback)
            {
                t1Human = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Foot") ?? t1Human;
                t2Human = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Guard") ?? t2Human;
                t3Human = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Vanguard") ?? t3Human;
                pikeHuman = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Pike") ?? pikeHuman;
                archHuman = ResourceCache.Load<GameObject>(FieldUniforms.Folder + "Archer") ?? archHuman;
            }

            int firstSlot = 0;
            foreach (BattleSoldier unit in _soldiers)
                if (unit != null && unit.IsAlly == ally) firstSlot++;
            int cols = 8;
            for (int i = 0; i < count; i++)
            {
                int row = i / cols;
                int col = i % cols;
                float spacingX = role == SoldierRole.Archer ? 2.45f : 2.15f;
                int rowCols = Mathf.Min(cols, count - row * cols);
                float x = (col - (rowCols - 1) * 0.5f) * spacingX + (row % 2 == 0 ? -0.35f : 0.35f);
                float z = zBase + (ally ? -row * 2.05f : row * 2.05f);
                float y = BattleTerrainHeight.SampleHeight(x, z);
                Vector3 spawnPos = new Vector3(x, y, z);

                bool elite = (role == SoldierRole.Infantry || role == SoldierRole.Spearman) && (i % 6 == 3);
                GameObject prefab = fallbackPrefab;
                WeaponMovesetKind msKind = ResolveSoldierMoveset(role, elite, i);
                bool useUnifiedHuman = false;
                if (role == SoldierRole.Archer && archHuman != null)
                {
                    prefab = archHuman;
                    useUnifiedHuman = true;
                }
                else if (role == SoldierRole.Spearman && pikeHuman != null)
                {
                    prefab = pikeHuman;
                    useUnifiedHuman = true;
                }
                else if (role == SoldierRole.Infantry && elite && t3Human != null)
                {
                    prefab = t3Human;
                    useUnifiedHuman = true;
                }
                else if (role == SoldierRole.Infantry && (i % 2 == 0) && t2Human != null)
                {
                    prefab = t2Human;
                    useUnifiedHuman = true;
                }
                else if (role == SoldierRole.Infantry && t1Human != null)
                {
                    prefab = t1Human;
                    useUnifiedHuman = true;
                }

                GameObject go = Instantiate(prefab, spawnPos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                string tag = role switch
                {
                    SoldierRole.Archer => "Archer_",
                    SoldierRole.Spearman => "Spearman_",
                    _ => "Warrior_"
                };
                go.name = (ally ? "Ally" : "Enemy") + tag + i;
                var soldier = go.AddComponent<BattleSoldier>();
                if (useUnifiedHuman)
                {
                    int weapon = role == SoldierRole.Archer ? 19 : role == SoldierRole.Spearman ? 4 : elite ? 2 : 1;
                    // Saved prefabs take the asset name ("Foot", "Guard", ...), not the baker's root name.
                    bool uniform = prefab.transform.Find("VisualRoot/UniformBody") != null;
                    soldier.Dress(_armory, weapon, msKind == WeaponMovesetKind.OneHandShield ? 1 : 0,
                        uniform ? (ally ? 9 : 3) : -1);
                }
                soldier.Init(ally, this, _hero, spawnPos, i + (int)role * 100 + (ally ? 0 : 500), role, "", 0f, wave, elite);
                if (useUnifiedHuman)
                {
                    soldier.ApplyWeaponMoveset(msKind);
                    soldier.ApplyFactionTint(ally);
                }
                soldier.SetFormationSlot(firstSlot + i);
                soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                _soldiers.Add(soldier);
            }
        }

        /// <summary>Spawns additional reinforcement soldiers across the valley (stress test keeps GPU BAT instancing).</summary>
        public void SpawnExtraCrowd(int count)
        {
            int half = count / 2;
            SpawnFormation(true, -22.5f, half, SoldierRole.Infantry, _wave, useBatStressFallback: true);
            SpawnFormation(false, 20.5f, count - half, SoldierRole.Spearman, _wave, useBatStressFallback: true);
        }

        private void StartNextWave()
        {
            _wave++;
            _victoryShown = false;
            _defeatShown = false;
            IsHeroFallenSpectating = false;
            ActiveBoss = null;
            _tactical?.ResetFallenState();
            _tactical?.RestoreTimeScale();
            _feedback?.RestoreTimeScaleImmediate();
            RecycleAllArrows();
            _hud.HideVictory();
            _hud.SetOverviewActive(false);
            _hud.SetRetreatVisible(_request != null);
            _hero.HealFull();

            // Clean out defeated/disabled soldier objects
            int alliesAlive = 0;
            for (int i = _soldiers.Count - 1; i >= 0; i--)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive)
                {
                    if (s != null) Destroy(s.gameObject);
                    _soldiers.RemoveAt(i);
                }
                else if (s.IsAlly)
                {
                    alliesAlive++;
                }
            }

            // Rally reinforcements to restore allied strength + spawn stronger Wei wave
            int slot = 0;
            foreach (BattleSoldier survivor in _soldiers)
                if (survivor.IsAlly) survivor.SetFormationSlot(slot++);
            int needAllies = Mathf.Max(0, alliesCount - alliesAlive);
            if (needAllies > 0) SpawnAllyFormation(-17.2f, needAllies, _wave);
            SpawnWaveEnemies(_wave);
            _tactical?.AutoAssignDivisions();
            SyncArmyHud();
            SyncRadar();
            AnnounceWave(_wave);
        }

        private void RestartBattle()
        {
            _wave = 1;
            _victoryShown = false;
            _defeatShown = false;
            IsHeroFallenSpectating = false;
            ActiveBoss = null;
            _tactical?.ResetFallenState();
            _tactical?.RestoreTimeScale();
            _feedback?.RestoreTimeScaleImmediate();
            RecycleAllArrows();
            _hud.HideVictory();
            _hud.SetOverviewActive(false);
            _hud.SetRetreatVisible(_request != null);
            for (int i = 0; i < _soldiers.Count; i++)
            {
                if (_soldiers[i] != null) Destroy(_soldiers[i].gameObject);
            }
            _soldiers.Clear();

            float heroZ = -13.2f;
            float heroX = BattleTerrainHeight.SampleRoadCenterX(heroZ);
            _hero.ResetForBattle(new Vector3(heroX, BattleTerrainHeight.SampleHeight(heroX, heroZ), heroZ), resetKills: true);
            _formationFacing = Quaternion.identity;
            _currentOrder = ArmyOrder.Hold;

            SpawnAllyFormation(-16.2f, alliesCount, 1);
            SpawnWaveEnemies(1);
            _tactical?.AutoAssignDivisions();
            SyncArmyHud();
            SyncRadar();
            AnnounceWave(1);
        }

        private void SyncRadar()
        {
            if (_hud == null || _hero == null) return;
            _radarDots.Clear();
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 p = s.transform.position;
                float kind = s.IsAlly ? 0f : (s.Role == SoldierRole.Archer ? 2f : 1f);
                _radarDots.Add(new Vector4(p.x, p.z, kind, 0f));
            }
            _hud.UpdateRadar(_hero.transform.position, _hero.transform.forward, _radarDots);
        }

        private void SyncArmyHud()
        {
            int allies = 0;
            int enemies = 0;
            for (int i = 0; i < _soldiers.Count; i++)
            {
                BattleSoldier s = _soldiers[i];
                if (s == null || !s.IsAlive) continue;
                if (s.IsAlly) allies++;
                else enemies++;
            }
            _hud.SetArmyCounts(allies, enemies, _currentOrder, _wave);
            if (_tactical != null)
            {
                _hud.SetTacticalState(_tactical.SelectedGroup, _tactical.SelectedShape, _tactical.CountSelected(), _tactical.ActiveSelectionLabel());
                _hud.SetDivisionCounts(_tactical.GetDivisionCounts(), _tactical.IsUsingDivisionSelection ? _tactical.SelectedDivision : SquadDivision.All);
            }
            if (!_victoryShown && !_defeatShown && _soldiers.Count > 0)
            {
                // Real Defeat triggers only when BOTH the hero and all allied soldiers have fallen.
                if (allies == 0 && (_hero == null || !_hero.IsAlive))
                {
                    TriggerBattleDefeat(IsHeroFallenSpectating ? "全 军 覆 没" : "败 阵 退 场");
                    return;
                }

                // In Siege mode, victory requires capturing the inner keep even if all defenders are eliminated!
                if (ActiveSiege == null && ActiveCitySiege == null && enemies == 0)
                {
                    _victoryShown = true;
                    _tactical?.RestoreTimeScale();
                    _feedback?.RestoreTimeScaleImmediate();
                    _audio?.SetCombatActive(false);
                    _audio?.PlayVictory();
                    if (_request != null)
                    {
                        FinishCampaignBattle(BattleResultKind.Victory, "大 获 全 胜", true);
                        return;
                    }
                    _hud.ShowVictory(_wave, _hero != null ? _hero.Kills : 0, allies, _hero != null ? _hero.MaxCombo : 0);
                }
            }
        }

        private void BuildArrowPool()
        {
            Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            _arrowShaftMat = new Material(litSh);
            _arrowShaftMat.enableInstancing = false;
            _arrowShaftMat.SetColor("_BaseColor", new Color(0.28f, 0.20f, 0.12f, 1f));
            if (_arrowShaftMat.HasProperty("_Smoothness")) _arrowShaftMat.SetFloat("_Smoothness", 0.25f);
            if (_arrowShaftMat.HasProperty("_EnvironmentReflections")) _arrowShaftMat.SetFloat("_EnvironmentReflections", 0f);

            Shader partSh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            _arrowTrailMat = new Material(partSh);
            _arrowTrailMat.enableInstancing = false;
            _arrowTrailMat.SetColor("_BaseColor", Color.white);
            _arrowTrailMat.SetFloat("_Surface", 1f);
            _arrowTrailMat.SetFloat("_Blend", 2f);
            _arrowTrailMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _arrowTrailMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            _arrowTrailMat.SetFloat("_ZWrite", 0f);
            _arrowTrailMat.renderQueue = 3065;
            _arrowTrailMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _arrowTrailMat.EnableKeyword("_BLENDMODE_ADD");
            var trailTex = ResourceCache.Load<Texture2D>("VFX/ArrowTrail_Soft");
            if (trailTex != null && _arrowTrailMat.HasProperty("_BaseMap"))
                _arrowTrailMat.SetTexture("_BaseMap", trailTex);

            _arrowRoot = new GameObject("ArrowPool").transform;
            _arrowRoot.SetParent(transform, false);
            _arrowPrefab = FieldUniforms.LoadArrow();
            for (int i = 0; i < 48; i++) AddArrow();
        }

        private BattleArrow AddArrow()
        {
            var trail = _arrowPool.Count < 96 ? _arrowTrailMat : null;
            var arrow = BattleArrow.Create(_arrowRoot, _arrowShaftMat, trail, _arrowPrefab);
            _arrowPool.Add(arrow);
            return arrow;
        }

        private void RecycleAllArrows()
        {
            for (int i = 0; i < _arrowPool.Count; i++)
            {
                _arrowPool[i]?.Recycle();
            }
        }
    }
}

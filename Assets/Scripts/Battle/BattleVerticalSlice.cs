using System.Collections.Generic;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.InputSystem;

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
        private readonly List<BattleSoldier> _soldiers = new();
        private readonly List<BattleArrow> _arrowPool = new();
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
        public ArmyOrder CurrentOrder => _currentOrder;

        private void Start()
        {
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
            _arsenal = Resources.Load<Arsenal>("RiverMarch/Arsenal");
            if (_arsenal && _arsenal.horse) warHorsePrefab = _arsenal.horse;
            _fieldDirector = gameObject.GetComponent<BattleFieldDirector>();
            if (_fieldDirector == null) _fieldDirector = gameObject.AddComponent<BattleFieldDirector>();
            if (_request != null)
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
            else
            {
                BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
            }

            // Only dynamically created campaign terrain needs dressing at runtime.
            if (BattleTerrainHeight.ExpandedField) BattleArt.Load()?.DressField();

            // Spawn Hero container on the south loess road facing the arched wooden bridge & enemy army
            var heroGo = new GameObject("PlayerHero");
            float heroZ = _request != null
                ? (_request.Mode == BattleModeKind.CourtSpar ? -7.5f : (_request.IsSiege ? -28f : (_request.Mode == BattleModeKind.Muster1000 ? -42f : -13.2f)))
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
            GameObject customHeroPrefab = Resources.Load<GameObject>("ModularHero/CustomHero");
            if (customHeroPrefab != null)
            {
                GameObject inst = Instantiate(customHeroPrefab, heroGo.transform);
                inst.name = "PlayerCustomHero";
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                var appear = inst.GetComponent<ModularHeroAppearance>();
                if (appear != null)
                {
                    appear.Apply(ModularHeroRecipe.Load());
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

            _tactical = gameObject.AddComponent<TacticalCommandController>();
            _tactical.Init(this, mainCam, _hero);

            // Attach hero WarHorse visual (prefer upgraded Horse Animset Pro Poly Art mount!)
            GameObject horseSrc = Resources.Load<GameObject>("HorsePro/ProWarHorse")
                ?? (warHorsePrefab != null ? warHorsePrefab : Resources.Load<GameObject>("Architecture/WarHorse"));
            if (horseSrc != null)
            {
                GameObject hh = Instantiate(horseSrc, heroGo.transform);
                hh.name = "HeroWarHorse";
                var campaign = _request == null ? null : _request.Lab?.HorseState ?? _runtime?.State;
                MarchHorse.Apply(hh, Stable.Breed(campaign), Stable.Armor(campaign),
                    campaign?.player?.stirrups ?? 0, campaign?.player?.bridle ?? 0);
                var hv = hh.AddComponent<WarHorseVisual>();
                hv.Init(new Color(0.14f, 0.44f, 0.40f, 1f));
                _hero.SetMountVisual(hv);
            }
            _hud.RebuildRadarBackground();

            if (_request != null)
            {
                _hud.SetCampaignMode(true, CampaignCatalog.FieldName(_request.Field));
                _hero.SetGeneral(_request.PreferredGeneralIndex, silent: true);
                _hero.ApplyOutfit(_request.PlayerOutfit);
                _hero.ApplyMountStats(_request.Lab?.HorseState ?? _runtime?.State);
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
            _hud.OnCycleGroup += () => { _tactical?.CycleGroup(); _hud.SetTacticalState(_tactical.SelectedGroup, _tactical.SelectedShape, _tactical.CountSelected()); };
            _hud.OnCycleFormation += () =>
            {
                if (_tactical == null) return;
                FormationShape next = (FormationShape)(((int)_tactical.SelectedShape + 1) % 4);
                _tactical.SetFormation(next);
                _hud.SetTacticalState(_tactical.SelectedGroup, _tactical.SelectedShape, _tactical.CountSelected());
            };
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
        }

        private void OnDestroy()
        {
            _audioPanel?.Dispose();
            if (_arrowShaftMat != null) Destroy(_arrowShaftMat);
            if (_arrowTrailMat != null) Destroy(_arrowTrailMat);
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
            if (_hero != null && _hud.MoveVector.sqrMagnitude > 0.04f && !_hero.IsAttacking)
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

            if (ActiveSiege != null && !_victoryShown && !_defeatShown)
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
                bool bossAlive = ActiveBoss != null && ActiveBoss.IsAlive;
                _feedback.UpdateBossAuraRing(bossAlive ? ActiveBoss.transform : null);
                _hud?.SetBossBar(bossAlive, bossAlive ? ActiveBoss.DisplayName : "", bossAlive ? ActiveBoss.Hp01 : 0f);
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

        public void FireArrow(Vector3 startPos, Vector3 targetPos, float flightTime, float damage, bool fromAlly, Color trailColor, int pierceCount = 0, bool stone = false, float gravity = 19.5f)
        {
            if (_arrowPool.Count == 0) return;
            BattleArrow chosen = null;
            for (int i = 0; i < _arrowPool.Count; i++)
            {
                int idx = (_arrowCursor + i) % _arrowPool.Count;
                if (_arrowPool[idx].IsAvailable)
                {
                    chosen = _arrowPool[idx];
                    _arrowCursor = (idx + 1) % _arrowPool.Count;
                    break;
                }
            }
            if (chosen == null)
            {
                chosen = _arrowPool[_arrowCursor % _arrowPool.Count];
                _arrowCursor = (_arrowCursor + 1) % _arrowPool.Count;
                chosen.Recycle();
            }
            chosen.Launch(startPos, targetPos, flightTime, damage, fromAlly, this, _hero, trailColor, pierceCount, stone, gravity);
        }

        public void NotifyBossDefeated(BattleSoldier boss)
        {
            if (boss == null) return;
            _hud?.ShowBanner($"敌将「{boss.DisplayName}」已斩！", 2.6f);
            _feedback?.SpawnShockwave(boss.transform.position, 0.5f, 5.4f, 0.55f, new Color(1f, 0.72f, 0.24f, 0.95f));
            _feedback?.EmitSparks(boss.transform.position + Vector3.up * 1.4f, new Color(1f, 0.78f, 0.30f), 34);
            _audio?.PlayWarDrum(1.25f);
            _hero?.AddTrauma(0.55f);
            if (ActiveBoss == boss) ActiveBoss = null;
        }

        public void NotifyHeroDefeated()
        {
            if (_defeatShown || _victoryShown) return;
            _defeatShown = true;
            _feedback?.RestoreTimeScaleImmediate();
            _audio?.SetCombatActive(false);
            _audio?.PlayDefeat();
            if (_request != null)
            {
                FinishCampaignBattle(BattleResultKind.Defeat, "败 阵 退 场", false);
                return;
            }
            _hud?.ShowDefeat(_wave, _hero != null ? _hero.Kills : 0, _hero != null ? _hero.MaxCombo : 0);
        }

        private void HandleRetreat()
        {
            if (_request == null || _victoryShown || _defeatShown) return;
            _defeatShown = true;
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
            float allyZ = req.IsSiege ? -32f : (req.Mode == BattleModeKind.Muster1000 ? -48f : -16.2f);
            float enemyZ = req.IsSiege ? 20f : (req.Mode == BattleModeKind.Muster1000 ? 48f : 9.6f);
            if (req.Lab != null && !req.IsSiege)
            {
                enemyZ=req.Lab.distance*.5f;
                allyZ=-enemyZ;
            }
            _mountedAiCount = 0;
            SpawnRoster(true, allyZ, req.AllyRoster, cap, _allyKindScale, off, null);
            Color foeCol = CampaignCatalog.FactionColor(req.EnemyFaction);
            SpawnRoster(false, enemyZ, req.EnemyRoster, cap, _enemyKindScale, default, foeCol);

            if (req.Lab != null)
            {
                req.Lab.EnsureCustom();
                var lib = CustomTroopLibrary.Load();
                SpawnCustomTroops(true, allyZ - 4f, req.Lab.customBlue, lib, null);
                SpawnCustomTroops(false, enemyZ + 4f, req.Lab.customRed, lib, foeCol);
            }

            // Spawn representative Boss / Enemy Commander (unified Humanoid Boss_Leader!)
            GameObject bossPrefab = Resources.Load<GameObject>("Soldiers/Humanoid/Boss_Leader")
                ?? (bossGeneralPrefab != null ? bossGeneralPrefab : (generalPrefabs != null && generalPrefabs.Length > 1 ? generalPrefabs[1] : enemySoldierPrefab));
            if (bossPrefab != null && (req.Lab == null || req.Lab.commander))
            {
                float bz = req.Mode == BattleModeKind.CourtSpar ? 6.5f : (req.IsSiege ? 24f : (req.Mode == BattleModeKind.Muster1000 ? 52f : 15.5f));
                if (req.Lab != null && !req.IsSiege) bz=enemyZ+4;
                float bx = BattleTerrainHeight.HasRiverAndBridge ? BattleTerrainHeight.SampleRoadCenterX(bz) : 0f;
                var bossPos = new Vector3(bx, BattleTerrainHeight.SampleHeight(bx, bz), bz);
                GameObject bossGo = Instantiate(bossPrefab, bossPos, Quaternion.Euler(0f, 180f, 0f));
                bossGo.name = $"EnemyBoss_{req.BossName}";
                bossGo.transform.localScale = Vector3.one * (req.Mode == BattleModeKind.CourtSpar ? 1.05f : 1.18f);
                var trails = bossGo.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;
                var boss = bossGo.AddComponent<BattleSoldier>();
                float bossHp = req.Mode == BattleModeKind.CourtSpar ? 320f : (req.IsSiege ? 520f : 420f);
                boss.Init(false, this, _hero, bossPos, 901, SoldierRole.Boss, string.IsNullOrEmpty(req.BossName) ? "敌将" : req.BossName, bossHp, 1);
                boss.ApplyWeaponMoveset(WeaponMovesetKind.TwoHandHeavy);
                boss.ApplyFactionTint(false);
                boss.IsRepresentativeBoss = true;
                boss.SetOrder(ArmyOrder.Charge);
                _soldiers.Add(boss);
                ActiveBoss = boss;
            }

            if (ActiveSiege != null)
            {
                ActiveSiege.DeployDefenders(_soldiers);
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

        private void SpawnRoster(bool ally, float zBase, Roster roster, int cap, float[] scales, OfficerDef allyOff, Color? foeColor)
        {
            for (int k = 0; k < CampaignConstants.TroopKindCount; k++) scales[k] = 1f;
            if (roster == null) return;
            int total = roster.Total;
            if (total <= 0) return;

            var art = BattleArt.Load();
            float ratio = total > cap ? (float)cap / total : 1f;
            int slot = 0;
            int cols = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(Mathf.Min(total, cap) * 3.2f)), 6, 26);

            for (int k = 0; k < CampaignConstants.TroopKindCount; k++)
            {
                int orig = roster.counts[k];
                if (orig <= 0) continue;
                int spawn = Mathf.Max(1, Mathf.RoundToInt(orig * ratio));
                scales[k] = (float)orig / spawn;

                TroopKind kind = (TroopKind)k;
                UnitDef def = CampaignCatalog.Units[k];
                int kit = TroopKit.Kit(kind);
                SoldierRole role = kit is 2 or 3 or 6 or 7 ? SoldierRole.Archer
                                 : kit is 1 or 4 ? SoldierRole.Spearman : SoldierRole.Infantry;
                GameObject prefab = ResolveUnifiedSoldierPrefab(role, def.Heavy, slot,
                    ally ? allySoldierPrefab : (role == SoldierRole.Archer && enemyArcherPrefab != null ? enemyArcherPrefab : enemySoldierPrefab));
                if (prefab == null) continue;

                float hpBonus = ally && allyOff.Specialty == Branch.Infantry && def.Branch == Branch.Infantry ? 26f : 0f;
                float rangeMult = ally && allyOff.Specialty == Branch.Archer && def.Branch == Branch.Archer ? 1.35f : 1f;
                float speedMult = (ally && allyOff.Specialty == Branch.Cavalry && def.Branch == Branch.Cavalry ? 1.25f : 1f)
                                * (def.Branch == Branch.Cavalry ? 1.35f : 1f);

                for (int i = 0; i < spawn; i++)
                {
                    int row = slot / cols;
                    int col = slot % cols;
                    float spacingX = kit == 7 || kind == TroopKind.Ram ? 3.2f : role == SoldierRole.Archer ? 2.35f : 2.05f;
                    float x = (col - (cols - 1) * 0.5f) * spacingX + (row % 2 == 0 ? -0.3f : 0.3f);
                    float z = zBase + (ally ? -row * 2.0f : row * 2.0f);
                    x = Mathf.Clamp(x, -BattleTerrainHeight.WorldSize * 0.42f, BattleTerrainHeight.WorldSize * 0.42f);
                    z = Mathf.Clamp(z, -BattleTerrainHeight.WorldSize * 0.42f, BattleTerrainHeight.WorldSize * 0.42f);
                    Vector3 pos = new(x, BattleTerrainHeight.SampleHeight(x, z), z);
                    GameObject go = Instantiate(prefab, pos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                    go.name = $"{(ally ? "Ally" : "Enemy")}_{kind}_{i}";
                    var soldier = go.AddComponent<BattleSoldier>();
                    soldier.Init(ally, this, _hero, pos, slot + (ally ? 0 : 1000), role, "", 0f, 1, def.Heavy);
                    soldier.ApplyUnitProfile(kind, hpBonus, rangeMult, speedMult, foeColor);
                    soldier.ApplyWeaponMoveset(ResolveSoldierMoveset(role, def.Heavy, slot));
                    soldier.ApplyFactionTint(ally);
                    if (def.Branch == Branch.Cavalry)
                    {
                        var rec = EquipmentCatalog.GetOfficialRecipe(kind);
                        var mtDef = EquipmentCatalog.FindMount(rec.MountId);
                        GameObject horseSrc = MountVisualCatalog.ResolvePrefab(mtDef) ?? warHorsePrefab;
                        if (horseSrc != null)
                        {
                            soldier.AttachMount(horseSrc, ally ? new Color(0.14f, 0.44f, 0.40f, 1f) : foeColor, mtDef, mtDef.DefaultHorseArmor);
                            _mountedAiCount++;
                        }
                    }
                    soldier.SetFormationSlot(slot);
                    soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                    _soldiers.Add(soldier);
                    slot++;
                }
            }
        }

        private void SpawnCustomTroops(bool ally, float zBase, int[] counts, CustomTroopLibrary lib, Color? foeColor)
        {
            if (counts == null || lib?.slots == null) return;
            var art = BattleArt.Load();
            int slot = 0;
            int total = 0;
            for (int i = 0; i < counts.Length; i++) total += Mathf.Max(0, counts[i]);
            if (total <= 0) return;
            int cols = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(total * 3.0f)), 4, 24);
            for (int sIdx = 0; sIdx < counts.Length && sIdx < lib.slots.Length; sIdx++)
            {
                int spawn = Mathf.Max(0, counts[sIdx]);
                if (spawn == 0) continue;
                CustomTroopDef def = lib.slots[sIdx];
                def.Clamp();
                TroopKind kind = def.templateKind;
                int kit = TroopKit.Kit(kind);
                SoldierRole role = def.branch == Branch.Archer || kit is 2 or 3 or 6 or 7
                    ? SoldierRole.Archer : kit is 1 or 4 ? SoldierRole.Spearman : SoldierRole.Infantry;
                GameObject prefab = ResolveUnifiedSoldierPrefab(role, def.heavy, slot,
                    ally ? allySoldierPrefab : (role == SoldierRole.Archer && enemyArcherPrefab != null ? enemyArcherPrefab : enemySoldierPrefab));
                if (prefab == null) continue;

                for (int i = 0; i < spawn; i++)
                {
                    int row = slot / cols;
                    int col = slot % cols;
                    float spacingX = def.branch == Branch.Cavalry ? 2.55f : 2.15f;
                    float x = (col - (cols - 1) * 0.5f) * spacingX + (row % 2 == 0 ? -0.3f : 0.3f);
                    float z = zBase + (ally ? -row * 2.2f : row * 2.2f);
                    x = Mathf.Clamp(x, -BattleTerrainHeight.WorldSize * 0.42f, BattleTerrainHeight.WorldSize * 0.42f);
                    z = Mathf.Clamp(z, -BattleTerrainHeight.WorldSize * 0.42f, BattleTerrainHeight.WorldSize * 0.42f);
                    Vector3 pos = new(x, BattleTerrainHeight.SampleHeight(x, z), z);
                    GameObject go = Instantiate(prefab, pos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                    go.name = $"{(ally ? "Ally" : "Enemy")}_Custom_{def.name}_{i}";
                    var soldier = go.AddComponent<BattleSoldier>();
                    soldier.Init(ally, this, _hero, pos, 500 + slot + (ally ? 0 : 1000), role, def.name, def.hp, 1, def.heavy);
                    soldier.ApplyUnitProfile(kind, 0f, 1f, 1f, foeColor);
                    soldier.ApplyCustomTroop(def);
                    soldier.ApplyWeaponMoveset(ResolveSoldierMoveset(role, def.heavy, slot));
                    soldier.ApplyFactionTint(ally);
                    if (def.branch == Branch.Cavalry)
                    {
                        var mtDef = EquipmentCatalog.FindMount(def.mountId, def.MaxEquipTier);
                        GameObject horseSrc = MountVisualCatalog.ResolvePrefab(mtDef) ?? warHorsePrefab;
                        if (horseSrc != null)
                        {
                            soldier.AttachMount(horseSrc, def.colorIndex > 0 ? def.Tint : (ally ? new Color(0.14f, 0.44f, 0.40f, 1f) : foeColor), mtDef, def.horseArmorTier);
                            _mountedAiCount++;
                        }
                    }
                    soldier.SetFormationSlot(slot);
                    soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                    _soldiers.Add(soldier);
                    slot++;
                }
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
            GameObject bossPrefab = Resources.Load<GameObject>("Soldiers/Humanoid/Boss_Leader")
                ?? (bossGeneralPrefab != null ? bossGeneralPrefab : (generalPrefabs != null && generalPrefabs.Length > 1 ? generalPrefabs[1] : enemySoldierPrefab));
            if (bossPrefab != null)
            {
                float bx = BattleTerrainHeight.SampleRoadCenterX(14.5f);
                float by = BattleTerrainHeight.SampleHeight(bx, 14.5f);
                var bossPos = new Vector3(bx, by, 14.5f);
                GameObject bossGo = Instantiate(bossPrefab, bossPos, Quaternion.Euler(0f, 180f, 0f));
                bossGo.name = $"EnemyBoss_{bossName}";
                bossGo.transform.localScale = Vector3.one * 1.18f;
                var trails = bossGo.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;

                var boss = bossGo.AddComponent<BattleSoldier>();
                boss.Init(false, this, _hero, bossPos, 900 + wave, SoldierRole.Boss, bossName, 380f + wave * 120f, wave);
                boss.ApplyWeaponMoveset(WeaponMovesetKind.TwoHandHeavy);
                boss.ApplyFactionTint(false);
                boss.SetOrder(ArmyOrder.Charge);
                _soldiers.Add(boss);
                ActiveBoss = boss;
            }
        }

        private static GameObject ResolveUnifiedSoldierPrefab(SoldierRole role, bool elite, int idx, GameObject fallback)
        {
            string resPath = role == SoldierRole.Archer
                ? "Soldiers/Humanoid/T_Archer"
                : (role == SoldierRole.Spearman || elite
                    ? "Soldiers/Humanoid/T3_Heavy"
                    : (idx % 2 == 0 ? "Soldiers/Humanoid/T2_Shield" : "Soldiers/Humanoid/T1_Militia"));
            return Resources.Load<GameObject>(resPath) ?? fallback;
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
            GameObject t1Human = !useBatStressFallback ? Resources.Load<GameObject>("Soldiers/Humanoid/T1_Militia") : null;
            GameObject t2Human = !useBatStressFallback ? Resources.Load<GameObject>("Soldiers/Humanoid/T2_Shield") : null;
            GameObject t3Human = !useBatStressFallback ? Resources.Load<GameObject>("Soldiers/Humanoid/T3_Heavy") : null;
            GameObject archHuman = !useBatStressFallback ? Resources.Load<GameObject>("Soldiers/Humanoid/T_Archer") : null;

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
                else if (role == SoldierRole.Spearman && t3Human != null)
                {
                    prefab = t3Human;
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
            ActiveBoss = null;
            _feedback?.RestoreTimeScaleImmediate();
            RecycleAllArrows();
            _hud.HideVictory();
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
            SyncArmyHud();
            SyncRadar();
            AnnounceWave(_wave);
        }

        private void RestartBattle()
        {
            _wave = 1;
            _victoryShown = false;
            _defeatShown = false;
            ActiveBoss = null;
            _feedback?.RestoreTimeScaleImmediate();
            RecycleAllArrows();
            _hud.HideVictory();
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
                float kind = s.IsAlly ? 0f : (s.IsBoss ? 3f : (s.Role == SoldierRole.Archer ? 2f : 1f));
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
                _hud.SetTacticalState(_tactical.SelectedGroup, _tactical.SelectedShape, _tactical.CountSelected());
            }
            // In Siege mode, victory requires capturing the inner keep even if all defenders are eliminated!
            if (ActiveSiege == null && enemies == 0 && !_victoryShown && !_defeatShown && _soldiers.Count > 0)
            {
                _victoryShown = true;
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
            var trailTex = Resources.Load<Texture2D>("VFX/ArrowTrail_Soft");
            if (trailTex != null && _arrowTrailMat.HasProperty("_BaseMap"))
                _arrowTrailMat.SetTexture("_BaseMap", trailTex);

            var root = new GameObject("ArrowPool").transform;
            root.SetParent(transform, false);
            for (int i = 0; i < 48; i++)
            {
                _arrowPool.Add(BattleArrow.Create(root, _arrowShaftMat, _arrowTrailMat));
            }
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

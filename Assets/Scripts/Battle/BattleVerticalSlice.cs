using System.Collections.Generic;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;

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
        private SoldierCrowdManager _crowd;
        private HeroCombatController _hero;
        private readonly List<BattleSoldier> _soldiers = new();
        private readonly List<BattleArrow> _arrowPool = new();
        private readonly List<Vector4> _radarDots = new();
        private Material _arrowShaftMat;
        private Material _arrowTrailMat;
        private int _arrowCursor;
        private ArmyOrder _currentOrder = ArmyOrder.Hold;
        private float _hudSyncTimer;
        private float _radarSyncTimer;
        private int _wave = 1;
        private bool _victoryShown;
        private bool _defeatShown;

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

            // Spawn Hero container on the south loess road facing the arched wooden bridge & enemy army
            var heroGo = new GameObject("PlayerHero");
            float heroZ = -13.2f;
            float heroX = BattleTerrainHeight.SampleRoadCenterX(heroZ);
            heroGo.transform.position = new Vector3(heroX, BattleTerrainHeight.SampleHeight(heroX, heroZ), heroZ);
            _hero = heroGo.AddComponent<HeroCombatController>();

            var models = new List<Transform>();
            if (generalPrefabs != null)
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

            SpawnAllyFormation(-16.2f, alliesCount, 1);
            SpawnWaveEnemies(1);

            _hud.SetQualityLabel(_quality.TierLabel);
            _hud.SetMuteLabel(_audio.IsMuted);
            SyncArmyHud();
            SyncRadar();
            AnnounceWave(1);

            _hud.OnCycleQuality += () => _hud.SetQualityLabel(_quality.CycleTier());
            _hud.OnToggleMute += () => _hud.SetMuteLabel(_audio.ToggleMute());
            _hud.OnNextWave += StartNextWave;
            _hud.OnRestartBattle += RestartBattle;
            _hud.OnOrderIssued += order =>
            {
                _currentOrder = order;
                for (int i = 0; i < _soldiers.Count; i++)
                {
                    if (_soldiers[i] != null && _soldiers[i].IsAlly)
                    {
                        _soldiers[i].SetOrder(order);
                    }
                }
                _audio?.PlayOrder(order);
                string banner = order switch
                {
                    ArmyOrder.Charge => "全军听令 · 冲锋陷阵！",
                    ArmyOrder.Follow => "全军听令 · 紧随主将！",
                    _ => "全军听令 · 结阵坚守！"
                };
                _hud?.ShowBanner(banner, 1.5f);
                SyncArmyHud();
            };
        }

        private void OnDestroy()
        {
            if (_arrowShaftMat != null) Destroy(_arrowShaftMat);
            if (_arrowTrailMat != null) Destroy(_arrowTrailMat);
        }

        private void Update()
        {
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

            if (_feedback != null)
            {
                _feedback.UpdateUnitBars(_soldiers, _hero != null ? _hero.transform : null);
                bool bossAlive = ActiveBoss != null && ActiveBoss.IsAlive;
                _feedback.UpdateBossAuraRing(bossAlive ? ActiveBoss.transform : null);
                _hud?.SetBossBar(bossAlive, bossAlive ? $"【敌将】{ActiveBoss.DisplayName}" : "", bossAlive ? ActiveBoss.Hp01 : 0f);
            }
        }

        public BattleSoldier FindNearestSoldier(Vector3 fromPos, bool wantAlly, float maxRange)
        {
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

        public void FireArrow(Vector3 startPos, Vector3 targetPos, float flightTime, float damage, bool fromAlly, Color trailColor, int pierceCount = 0)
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
            chosen.Launch(startPos, targetPos, flightTime, damage, fromAlly, this, _hero, trailColor, pierceCount);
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
            _hud?.ShowDefeat(_wave, _hero != null ? _hero.Kills : 0, _hero != null ? _hero.MaxCombo : 0);
        }

        private void AnnounceWave(int wave)
        {
            string bossSuffix = ActiveBoss != null ? $" · 敌将「{ActiveBoss.DisplayName}」" : "";
            _hud?.ShowBanner($"第 {wave} 波 · 桥头阻击战{bossSuffix}", 2.5f);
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
            GameObject bossPrefab = bossGeneralPrefab != null
                ? bossGeneralPrefab
                : (generalPrefabs != null && generalPrefabs.Length > 1 ? generalPrefabs[1] : enemySoldierPrefab);
            if (bossPrefab != null)
            {
                float bx = BattleTerrainHeight.SampleRoadCenterX(14.5f);
                float by = BattleTerrainHeight.SampleHeight(bx, 14.5f);
                var bossPos = new Vector3(bx, by, 14.5f);
                GameObject bossGo = Instantiate(bossPrefab, bossPos, Quaternion.Euler(0f, 180f, 0f));
                bossGo.name = $"EnemyBoss_{bossName}";
                bossGo.transform.localScale = Vector3.one * 1.24f;
                var trails = bossGo.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;

                var boss = bossGo.AddComponent<BattleSoldier>();
                boss.Init(false, this, _hero, bossPos, 900 + wave, SoldierRole.Boss, bossName, 380f + wave * 120f, wave);
                boss.SetOrder(ArmyOrder.Charge);
                _soldiers.Add(boss);
                ActiveBoss = boss;
            }
        }

        private void SpawnFormation(bool ally, float zBase, int count, SoldierRole role, int wave)
        {
            GameObject prefab = ally
                ? allySoldierPrefab
                : (role == SoldierRole.Archer && enemyArcherPrefab != null ? enemyArcherPrefab : enemySoldierPrefab);
            if (prefab == null) return;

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

                GameObject go = Instantiate(prefab, spawnPos, ally ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                string tag = role switch
                {
                    SoldierRole.Archer => "Archer_",
                    SoldierRole.Spearman => "Spearman_",
                    _ => "Warrior_"
                };
                bool elite = (role == SoldierRole.Infantry || role == SoldierRole.Spearman) && (i % 6 == 3);
                go.name = (ally ? "Ally" : "Enemy") + tag + i;
                var soldier = go.AddComponent<BattleSoldier>();
                soldier.Init(ally, this, _hero, spawnPos, i + (int)role * 100 + (ally ? 0 : 500), role, "", 0f, wave, elite);
                soldier.SetOrder(ally ? _currentOrder : ArmyOrder.Charge);
                _soldiers.Add(soldier);
            }
        }

        /// <summary>Spawns additional reinforcement soldiers across the valley (used for stress testing and large waves).</summary>
        public void SpawnExtraCrowd(int count)
        {
            int half = count / 2;
            SpawnFormation(true, -22.5f, half, SoldierRole.Infantry, _wave);
            SpawnFormation(false, 20.5f, count - half, SoldierRole.Spearman, _wave);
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
            if (enemies == 0 && !_victoryShown && !_defeatShown && _soldiers.Count > 0)
            {
                _victoryShown = true;
                _feedback?.RestoreTimeScaleImmediate();
                _audio?.SetCombatActive(false);
                _audio?.PlayVictory();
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

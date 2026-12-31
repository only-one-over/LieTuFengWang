using System;
using System.Diagnostics;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace RiverMarch.Campaign
{
    /// <summary>
    /// Persistent DontDestroyOnLoad runtime hub linking Title -> WorldMap -> MobileBattleSlice -> Town.
    /// Intentionally holds ZERO mutable static fields so Unity 6.7 disabled-Domain-Reload stays clean.
    /// </summary>
    public sealed class CampaignRuntime : MonoBehaviour
    {
        public const string TitleSceneName = "RiverMarchTitle";
        public const string WorldMapSceneName = "WorldMap";
        public const string BattleSceneName = "MobileBattleSlice";
        public const string CitySceneName = "CityBuilder";

        public CampaignState State { get; private set; }
        public BattleLaunchRequest PendingBattle { get; private set; }
        public bool PursueOnExit { get; set; }
        public string ActiveTownCityId { get; private set; } = "";
        public Town.TownTab? PendingTownTab { get; private set; }
        public bool IsSceneTransitioning => _sceneTransitioning;
        private bool _sceneTransitioning;

        public void AttachState(CampaignState state)
        {
            State = state;
        }

        public void ClearPendingTownTab() => PendingTownTab = null;

        public void EnterCity(string cityId, Town.TownTab? initialTab = null)
        {
            if (State == null) State = CampaignRules.CreateInitialCampaign(0);
            ActiveTownCityId = string.IsNullOrEmpty(cityId) ? State.cities[0].id : cityId;
            PendingTownTab = initialTab;
            IsInWorldMap = false;
            CampaignSave.SaveAsync(State).Forget();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            RiverMarch.City.CitySceneController.PrepareCampaignEntry(ActiveTownCityId);
            LoadSceneSafe(CitySceneName);
        }
        public bool IsInCampaign => State != null;
        public bool IsInWorldMap { get; set; }
        public string LastToast { get; set; } = "";
        public string PendingOrderRouteCityId { get; set; } = "";
        public int PendingNewGameOrigin { get; set; } = -1;
        public PlayerCulture PendingNewGameCulture { get; set; } = PlayerCulture.Crownhold;
        public bool HasPendingNewGameCulture { get; set; }
        public bool PendingPrologue { get; set; }

        public static CampaignRuntime FindExisting() => FindAnyObjectByType<CampaignRuntime>();

        public static CampaignRuntime Ensure()
        {
            CampaignRuntime existing = FindAnyObjectByType<CampaignRuntime>();
            if (existing != null) return existing;
            var go = new GameObject("CampaignRuntime");
            DontDestroyOnLoad(go);
            return go.AddComponent<CampaignRuntime>();
        }

        private void Awake()
        {
            CampaignRuntime[] all = FindObjectsByType<CampaignRuntime>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != this)
                {
                    Destroy(gameObject);
                    return;
                }
            }
            DontDestroyOnLoad(gameObject);
        }

        public bool HasSave() => CampaignSave.Exists();

        public CampaignState PeekSave(out string error)
        {
            return CampaignSave.Load(out error, out _);
        }

        public void StartNewCampaign(int officerIndex)
        {
            State = CampaignRules.CreateInitialCampaign(officerIndex);
            PendingBattle = null;
            PendingOrderRouteCityId = "";
            LastToast = "";
            CampaignSave.SaveAsync(State).Forget();
            LoadSceneSafe(WorldMapSceneName);
        }

        public void StartNewCampaign(PlayerCulture culture, HeroCreationBuild build = null)
        {
            State = CampaignRules.CreateInitialCampaign(culture, build);
            PendingBattle = null;
            PendingOrderRouteCityId = "";
            PendingPrologue = true;
            LastToast = "";
            CampaignSave.SaveAsync(State).Forget();
            LoadSceneSafe(WorldMapSceneName);
        }

        public bool ContinueCampaign(out string error)
        {
            CampaignState loaded = CampaignSave.Load(out error, out bool usedBackup);
            if (loaded == null) return false;
            State = loaded;
            PendingBattle = null;
            LastToast = usedBackup ? error : "";
            LoadSceneSafe(WorldMapSceneName);
            return true;
        }

        public bool Checkpoint()
        {
            if (State == null || !IsInWorldMap) return false;
            return CampaignSave.Save(State, out _);
        }

        public void LaunchBattle(BattleLaunchRequest request)
        {
            PendingBattle = request;
            IsInWorldMap = false;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            LoadSceneSafe(BattleSceneName);
        }

        public void LaunchStandaloneSkirmish()
        {
            PendingBattle = null;
            IsInWorldMap = false;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            LoadSceneSafe(BattleSceneName);
        }

        public void CompleteBattle(BattleResultKind result, Roster survivingAllies, Roster survivingFoes, int heroKills)
        {
            BattleLaunchRequest req = PendingBattle;
            PendingBattle = null;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;

            if (State != null && req != null)
            {
                if (req.Mode == BattleModeKind.CampaignField || req.Mode == BattleModeKind.CampaignSiege)
                {
                    if (req.EnemySource != null)
                    {
                        CampaignRules.SettleBattle(State, req.EnemySource, result, survivingAllies, survivingFoes, heroKills);
                        CampaignSave.SaveAsync(State).Forget();
                    }
                }
                else
                {
                    int allyLeft = survivingAllies != null ? survivingAllies.Total : 0;
                    int foeLeft = survivingFoes != null ? survivingFoes.Total : 0;
                    State.report = $"{req.Title} · {CampaignCatalog.ResultName(result)}\n"
                                 + $"主将斩敌 {heroKills} 人 · 我军余 {allyLeft} 人 · 敌军余 {foeLeft} 人\n"
                                 + "（演武模式不影响战役兵册与钱粮）";
                }
                LoadSceneSafe(WorldMapSceneName);
                return;
            }

            ReturnToTitle();
        }

        public void ClearPendingBattle() => PendingBattle = null;

        public void ReturnToWorldMap()
        {
            PendingBattle = null;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            if (State != null) LoadSceneSafe(WorldMapSceneName);
            else LoadSceneSafe(TitleSceneName);
        }

        public void ReturnToTitle()
        {
            Checkpoint();
            PendingBattle = null;
            IsInWorldMap = false;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            LoadSceneSafe(TitleSceneName);
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus) Checkpoint();
        }

        private void OnApplicationQuit()
        {
            Checkpoint();
        }

        /// <summary>
        /// Unified entry point for standalone scenes (CharacterForge, TroopForge, BattleLab, CityBuilder).
        /// Uses instant loading curtain + async streaming on mobile/player builds, and synchronous load
        /// in Editor so existing 2-frame PlayMode tests keep passing unchanged.
        /// </summary>
        public static void NavigateTo(string sceneName, string loadingLabel = null)
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            Ensure().LoadSceneSafe(sceneName, loadingLabel);
        }

        public static string DefaultLabelForScene(string sceneName) => sceneName switch
        {
            WorldMapSceneName => "正 在 展 开 诸 境 舆 图",
            CitySceneName => "正 在 进 入 城 池",
            BattleSceneName => "正 在 列 阵 进 场",
            "BattleLab" => "正 在 进 入 演 武 沙 盘",
            "CharacterForge" => "正 在 进 入 主 将 工 坊",
            "TroopForge" => "正 在 进 入 兵 种 工 坊",
            TitleSceneName => "正 在 返 回 主 菜 单",
            _ => "正 在 载 入"
        };

        /// <summary>
        /// Zero-GC UniTask async scene transition with instant loading curtain and re-entrancy protection.
        /// </summary>
        public async UniTask LoadSceneAsync(string sceneName, string loadingLabel = null, CancellationToken cancellationToken = default)
        {
            if (_sceneTransitioning) return;
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogWarning($"[CampaignRuntime] Scene '{sceneName}' is not in Build Settings.");
                return;
            }
            _sceneTransitioning = true;
            var sw = Stopwatch.StartNew();
            SceneTransitionOverlay overlay = SceneTransitionOverlay.Ensure();
            overlay.Show(string.IsNullOrEmpty(loadingLabel) ? DefaultLabelForScene(sceneName) : loadingLabel, "正在载入场景资源…", 0.08f);
            try
            {
                CancellationToken ct = cancellationToken.CanBeCanceled
                    ? cancellationToken
                    : this.GetCancellationTokenOnDestroy();

                // Yield one frame so the loading curtain is presented immediately on tap (zero perceived freeze).
                await UniTask.Yield(PlayerLoopTiming.PostLateUpdate, ct);

                long tBeforeLoad = sw.ElapsedMilliseconds;
                AsyncOperation op = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
                if (op != null)
                {
                    while (!op.isDone)
                    {
                        float p = Mathf.Clamp01(op.progress / 0.9f);
                        overlay.SetProgress(0.10f + p * 0.72f, "正在载入场景资源…");
                        await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    }
                }
                long loadMs = sw.ElapsedMilliseconds - tBeforeLoad;
                overlay.SetProgress(0.92f, "正在初始化场景…");

                // Allow target scene's Start() and first frame to complete under the loading curtain.
                await UniTask.Yield(PlayerLoopTiming.PostLateUpdate, ct);
                overlay.SetProgress(1f, "准备就绪");
                Debug.Log($"[LoadTiming] Transition -> {sceneName}: total={sw.ElapsedMilliseconds}ms (loadAsync={loadMs}ms)");
            }
            catch (OperationCanceledException)
            {
                // Ignored on destroy/cancel
            }
            finally
            {
                overlay?.Hide();
                _sceneTransitioning = false;
            }
        }

        private void LoadSceneSafe(string sceneName, string loadingLabel = null)
        {
            if (_sceneTransitioning) return;
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogWarning($"[CampaignRuntime] Scene '{sceneName}' is not in Build Settings.");
                return;
            }

            if (!Application.isEditor)
            {
                LoadSceneAsync(sceneName, loadingLabel).Forget();
                return;
            }

            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        }
    }
}

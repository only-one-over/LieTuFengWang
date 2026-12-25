using UnityEngine;
using UnityEngine.SceneManagement;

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
        public const string TownSceneName = "TownStreet";

        public CampaignState State { get; private set; }
        public BattleLaunchRequest PendingBattle { get; private set; }
        public bool PursueOnExit { get; set; }
        public string ActiveTownCityId { get; private set; } = "";
        public Town.TownTab PendingTownTab { get; private set; } = Town.TownTab.Market;

        public void AttachState(CampaignState state)
        {
            State = state;
        }

        public void EnterTownStreet(string cityId, Town.TownTab initialTab = Town.TownTab.Market)
        {
            if (State == null) State = CampaignRules.CreateInitialCampaign(0);
            ActiveTownCityId = string.IsNullOrEmpty(cityId) ? State.cities[0].id : cityId;
            PendingTownTab = initialTab;
            IsInWorldMap = false;
            CampaignSave.Save(State, out _);
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            LoadSceneSafe(TownSceneName);
        }
        public bool IsInCampaign => State != null;
        public bool IsInWorldMap { get; set; }
        public string LastToast { get; set; } = "";
        public string PendingOrderRouteCityId { get; set; } = "";
        public int PendingNewGameOrigin { get; set; } = -1;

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
            CampaignSave.Save(State, out _);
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
                        CampaignRules.SettleBattle(State, req.EnemySource, result, survivingAllies, survivingFoes);
                        CampaignSave.Save(State, out _);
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

        private static void LoadSceneSafe(string sceneName)
        {
            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
            else
            {
                Debug.LogWarning($"[CampaignRuntime] Scene '{sceneName}' is not in Build Settings.");
            }
        }
    }
}

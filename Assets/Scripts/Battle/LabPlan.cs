using System;
using RiverMarch.Campaign;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RiverMarch.Battle
{
    [Serializable]
    public sealed class LabPlan
    {
        public const string Scene = "BattleLab";
        public const int Limit = 500;
        public Roster blue = Roster.Create(36,8,16), red = Roster.Create(36,8,16);
        public int[] customBlue = new int[CustomTroopLibrary.SlotCount];
        public int[] customRed = new int[CustomTroopLibrary.SlotCount];
        public BattleFieldKind map;
        public int general, breed = 1, armor, irons, reins;
        public FactionId enemy = FactionId.Wei;
        public Outfit gear = new();
        public bool mounted, commander = true, citySiegeSim;
        public int distance = 64;
        public int slot;
        public int[] opening = { 1, 1, 1, 1, 1, 1 };

        public CampaignState HorseState => new CampaignState {
            player = new PartyState {mountId=breed, barding=armor, stirrups=irons, bridle=reins}
        };

        public void Save(string key = "current")
        {
            PlayerPrefs.SetString("RiverMarch.Lab.1."+key,JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public void EnsureCustom()
        {
            int size = Mathf.Clamp(Mathf.Max(customBlue?.Length ?? 0, customRed?.Length ?? 0),
                CustomTroopLibrary.MinSlotCount, CustomTroopLibrary.MaxSlotCount);
            ResizeCustom(size);
        }

        // Preserve counts when opening a four-slot plan in an expanded workshop.
        public void ResizeCustom(int slotCount)
        {
            int size = Mathf.Clamp(slotCount, CustomTroopLibrary.MinSlotCount, CustomTroopLibrary.MaxSlotCount);
            if (customBlue?.Length != size) Array.Resize(ref customBlue, size);
            if (customRed?.Length != size) Array.Resize(ref customRed, size);
        }

        public int CustomTotal(bool ally)
        {
            EnsureCustom();
            var arr = ally ? customBlue : customRed;
            int sum = 0;
            for (int i = 0; i < arr.Length; i++) sum += Mathf.Max(0, arr[i]);
            return sum;
        }

        public int TotalAllies => blue.Total + CustomTotal(true);
        public int TotalEnemies => red.Total + CustomTotal(false);

        public static LabPlan Load(string key="current")
        {
            string json=PlayerPrefs.GetString("RiverMarch.Lab.1."+key,"");
            if (json.Length==0) return null;
            try
            {
                var plan=JsonUtility.FromJson<LabPlan>(json);
                if (plan == null || plan.opening?.Length!=6 || plan.gear==null ||
                    plan.general<0 || plan.general>=CampaignCatalog.Officers.Length || plan.breed<0 || plan.breed>7) return null;
                plan.blue.Ensure();
                plan.red.Ensure();
                plan.EnsureCustom();
                return plan;
            }
            catch (Exception) { return null; }
        }

        public void Launch()
        {
            Save();
            var off=CampaignCatalog.Officers[general];
            bool useCitySiege = map == BattleFieldKind.Siege;
            citySiegeSim = useCitySiege;
            CampaignRuntime.Ensure().LaunchBattle(new BattleLaunchRequest {
                Lab=this, Field=map, Mode=BattleModeKind.Muster1000,
                CitySiegeSim=useCitySiege,
                Title=useCitySiege ? "演武场 · 城市攻坚（自建城）" : "演武场 · "+CampaignCatalog.FieldName(map),
                PreferredGeneralIndex=off.GeneralPrefabIndex, PlayerArmyName=off.Army,
                PlayerOutfit=gear, EnemyFaction=enemy, BossName="守城主将",
                AllyRoster=blue.Clone(),EnemyRoster=red.Clone()
            });
        }

        public static void Enter()
        {
            var runtime=CampaignRuntime.FindExisting();
            if (runtime) runtime.ClearPendingBattle();
            CampaignRuntime.NavigateTo(Scene);
        }
    }
}

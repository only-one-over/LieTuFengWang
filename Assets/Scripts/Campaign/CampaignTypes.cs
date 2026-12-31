using System;
using System.Collections.Generic;
using MemoryPack;
using RiverMarch.City;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public enum SettlementKind
    {
        City = 0,
        Castle = 1,
        Village = 2,
        Relic = 3
    }

    public enum FactionId
    {
        Wei = 0,     // 圣冠王国 (Kingdom)
        Shu = 1,     // 曜石古帝国 (AncientEmpire)
        Wu = 2,      // 绯岚幕府 (Samurai)
        Bandit = 3   // 霜牙氏族 (Vikings / 北境游荡)
    }

    public enum Branch
    {
        Infantry = 0,
        Cavalry = 1,
        Archer = 2
    }

    public enum TroopKind
    {
        Infantry = 0,
        Cavalry = 1,
        Archer = 2,
        Guard = 3,
        Runner = 4,
        Cataphract = 5,
        Sharpshooter = 6,
        Vanguard = 7,
        Sentinel = 8,
        Tiger = 9,
        Ranger = 10,
        Scout = 11,
        Pikeman = 12,
        Lancer = 13,
        Longbow = 14,
        Crossbow = 15,
        HeavyCrossbow = 16,
        SiegeBow = 17,
        VanguardBow = 18,
        HorseArcher = 19,
        WhiteHorse = 20,
        WolfRider = 21,
        LiangRider = 22,
        Halberd = 23,
        PalaceGuard = 24,
        Axe = 25,
        Danyang = 26,
        Shanyue = 27,
        Rattan = 28,
        Qiang = 29,
        Ram = 30,
        Ladder = 31,
        Catapult = 32,
        YellowGuard = 33,
    }

    public enum GoodKind
    {
        Silk = 0,
        Tea = 1,
        Salt = 2,
        Iron = 3,
        Grain = 4,
        Timber = 5,
        Fur = 6,
        Spice = 7
    }

    public enum FoodKind
    {
        Grain = 0,       // 金麦粮谷（饱腹1，平民基础口粮）
        Bread = 1,       // 麦饼干粮（饱腹1，城镇常备）
        DriedMeat = 2,   // 风干腊肉（饱腹2，北境/牧区廉价）
        Cheese = 3,      // 醇香奶酪（饱腹2，圣冠草原廉价）
        SmokedFish = 4,  // 烟熏河鱼（饱腹1，港口/河畔廉价）
        DriedFruit = 5,  // 甘甜果干（饱腹1，绯岚/西境廉价）
        Honey = 6        // 百花蜂蜜（饱腹2，林地特产，士气极佳）
    }

    public enum GoodCategory
    {
        Trade = 0,
        Food = 1,
        Craft = 2
    }

    public enum TraderKind
    {
        NpcCaravan = 0,
        VillagerConvoy = 1,
        PlayerClanCaravan = 2
    }

    public enum WorkshopKind
    {
        SilkWeaver = 0,
        IronSmithy = 1,
        TeaSaltHouse = 2,
        BreweryMill = 3
    }

    public enum BanditArchetype
    {
        Looters = 0,         // 荒原劫匪（低阶混编，前期刷出）
        ForestBandits = 1,   // 密林游贼（高移速弓手为主）
        MountainBandits = 2, // 山岭悍匪（重甲斧盾，高防耐打）
        SteppeRaiders = 3,   // 霜原马贼（高速骑射，专猎商队）
        Deserters = 4        // 战场逃兵（大战败军转化，正规军精锐）
    }

    public enum BanditAiMode
    {
        Patrol = 0,
        HuntCaravan = 1,
        Flee = 2
    }

    public enum BuildingKind
    {
        Farm = 0,
        Mill = 1,
        Granary = 2,
        Guild = 3,
        Academy = 4,
        Tower = 5
    }

    public enum LocalKind
    {
        None = 0,
        Home = 1,
        Grove = 2,
        Stall = 3
    }

    public enum EquipSlot
    {
        Armor = 0,
        Boots = 1,
        Saddle = 2,
        Token = 3
    }

    public enum GearId
    {
        Tunic = 0,
        Scale = 1,
        Coat = 2,
        Shoes = 3,
        Boots = 4,
        Wraps = 5,
        Plain = 6,
        Saddle = 7,
        Pannier = 8,
        Knot = 9,
        Seal = 10,
        Jade = 11
    }

    public enum SpoilId
    {
        Timber = 0,
        Manual = 1,
        Herbs = 2,
        Ration = 3,
        Bronze = 4,
        Gem = 5
    }

    public enum ArmorTier
    {
        Cloth = 0,
        Hide = 1,
        Plates = 2,
        Armor = 3
    }

    public enum BattleFieldKind
    {
        Plain = 0,
        Bridge = 1,
        Grove = 2,
        Ridge = 3,
        Village = 4,
        Siege = 5,
        Court = 6
    }

    public enum BattleResultKind
    {
        Victory = 0,
        Defeat = 1,
        Retreat = 2
    }

    public enum FormationShape
    {
        Line = 0,       // 横阵：正面均衡
        Wedge = 1,      // 锥形阵：锐锋突击
        Box = 2,        // 方阵：四面拒骑
        Loose = 3,      // 散阵：疏朗抗矢
        Circle = 4,     // 圆阵：环形固守
        Echelon = 5,    // 雁行阵：展翼齐射
        CraneWing = 6,  // 鹤翼阵：两翼包抄
        FishScale = 7   // 鱼鳞阵：层叠压阵
    }

    public readonly struct FormationBonus
    {
        public readonly float AttackMult;
        public readonly float DefenseTakenMult;     // < 1 reduces incoming melee damage
        public readonly float ProjectileTakenMult;  // < 1 reduces incoming arrow/bolt damage
        public readonly float MoveSpeedMult;
        public readonly float RangedCooldownMult;   // < 1 fires faster
        public readonly string ShortTag;

        public FormationBonus(float atk, float defTaken, float projTaken, float spd, float rangedCd, string tag)
        {
            AttackMult = atk;
            DefenseTakenMult = defTaken;
            ProjectileTakenMult = projTaken;
            MoveSpeedMult = spd;
            RangedCooldownMult = rangedCd;
            ShortTag = tag;
        }
    }

    public enum CommandGroup
    {
        All = 0,
        Infantry = 1,
        Cavalry = 2,
        Archer = 3
    }

    /// <summary>
    /// Five-Division battlefield organization (ported & mobile-adapted from Late-Eastern-Han五部编队):
    /// Vanguard (前锋), Center (中军), LeftWing (左翼), RightWing (右翼), Rearguard (后卫).
    /// </summary>
    public enum SquadDivision
    {
        All = 0,
        Vanguard = 1,
        Center = 2,
        LeftWing = 3,
        RightWing = 4,
        Rearguard = 5
    }

    public enum BattleModeKind
    {
        StandaloneWave = 0,
        CampaignField = 1,
        CampaignSiege = 2,
        Muster1000 = 3,
        HulaoSiege = 4,
        CourtSpar = 5
    }

    public static class CampaignConstants
    {
        public const int TroopKindCount = 34;
        public const int GoodCount = 8;
        public const int FoodKindCount = 7;
        public const int BuildingCount = 6;
        public const int PlotCount = 24;
        public const int GearCount = 12;
        public const int SpoilCount = 6;
        public const int BountyGold = 180;
        public const float DaySeconds = 2.5f;
        public const float MapWidth = 2200f;
        public const float MapHeight = 1240f;
        public const float MapCenterX = 1100f;
        public const float MapCenterY = 620f;
        public const float FieldHalfExtent = 160f;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class Roster
    {
        public int[] counts = new int[CampaignConstants.TroopKindCount];

        public int this[TroopKind kind]
        {
            get
            {
                Ensure();
                return counts[(int)kind];
            }
            set
            {
                Ensure();
                counts[(int)kind] = value < 0 ? 0 : value;
            }
        }

        public void Ensure()
        {
            if (counts == null || counts.Length != CampaignConstants.TroopKindCount)
            {
                var next = new int[CampaignConstants.TroopKindCount];
                if (counts != null)
                {
                    Array.Copy(counts, next, Math.Min(counts.Length, next.Length));
                }
                counts = next;
            }
        }

        [MemoryPackIgnore]
        public int Total
        {
            get
            {
                Ensure();
                int sum = 0;
                for (int i = 0; i < counts.Length; i++) sum += counts[i];
                return sum;
            }
        }

        [MemoryPackIgnore]
        public int Horses
        {
            get
            {
                return BranchTotal(Branch.Cavalry);
            }
        }

        public int BranchTotal(Branch branch)
        {
            Ensure();
            int sum = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                if (CampaignCatalog.Units[i].Branch == branch) sum += counts[i];
            }
            return sum;
        }

        public Roster Clone()
        {
            Ensure();
            var copy = new Roster();
            Array.Copy(counts, copy.counts, counts.Length);
            return copy;
        }

        public static Roster Create(int infantry = 0, int cavalry = 0, int archer = 0)
        {
            var r = new Roster();
            r[TroopKind.Infantry] = infantry;
            r[TroopKind.Cavalry] = cavalry;
            r[TroopKind.Archer] = archer;
            return r;
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class CargoInventory
    {
        public int[] counts = new int[CampaignConstants.GoodCount];

        public int this[GoodKind kind]
        {
            get
            {
                Ensure();
                return counts[(int)kind];
            }
            set
            {
                Ensure();
                counts[(int)kind] = value < 0 ? 0 : value;
            }
        }

        public void Ensure()
        {
            if (counts == null || counts.Length != CampaignConstants.GoodCount)
            {
                var next = new int[CampaignConstants.GoodCount];
                if (counts != null) Array.Copy(counts, next, Math.Min(counts.Length, next.Length));
                counts = next;
            }
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class FoodInventory
    {
        public int[] counts = new int[CampaignConstants.FoodKindCount];

        public int this[FoodKind kind]
        {
            get
            {
                Ensure();
                return counts[(int)kind];
            }
            set
            {
                Ensure();
                counts[(int)kind] = value < 0 ? 0 : value;
            }
        }

        public void Ensure()
        {
            if (counts == null || counts.Length != CampaignConstants.FoodKindCount)
            {
                var next = new int[CampaignConstants.FoodKindCount];
                if (counts != null) Array.Copy(counts, next, Math.Min(counts.Length, next.Length));
                counts = next;
            }
        }

        [MemoryPackIgnore]
        public int DistinctTypes
        {
            get
            {
                Ensure();
                int d = 0;
                for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) d++;
                return d;
            }
        }

        [MemoryPackIgnore]
        public int TotalRations
        {
            get
            {
                Ensure();
                int sum = 0;
                for (int i = 0; i < counts.Length; i++)
                    sum += counts[i] * ProvisionSystem.GetDef((FoodKind)i).Nutrition;
                return sum;
            }
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class ItemBag
    {
        public int[] gear = new int[CampaignConstants.GearCount];
        public int[] spoils = new int[CampaignConstants.SpoilCount];
        public List<string> ownedEquipment = new();

        public int GetGear(GearId id) { Ensure(); return gear[(int)id]; }
        public void SetGear(GearId id, int v) { Ensure(); gear[(int)id] = v < 0 ? 0 : v; }
        public void AddGear(GearId id, int d) { Ensure(); gear[(int)id] = Math.Max(0, gear[(int)id] + d); }
        public int GetSpoil(SpoilId id) { Ensure(); return spoils[(int)id]; }
        public void SetSpoil(SpoilId id, int v) { Ensure(); spoils[(int)id] = v < 0 ? 0 : v; }
        public void AddSpoil(SpoilId id, int d) { Ensure(); spoils[(int)id] = Math.Max(0, spoils[(int)id] + d); }

        public int CountEquipment(string equipId)
        {
            Ensure();
            if (string.IsNullOrEmpty(equipId)) return 0;
            int n = 0;
            for (int i = 0; i < ownedEquipment.Count; i++)
                if (ownedEquipment[i] == equipId) n++;
            return n;
        }

        public void AddEquipment(string equipId)
        {
            Ensure();
            if (!string.IsNullOrEmpty(equipId)) ownedEquipment.Add(equipId);
        }

        public bool RemoveEquipment(string equipId)
        {
            Ensure();
            return !string.IsNullOrEmpty(equipId) && ownedEquipment.Remove(equipId);
        }

        public void Ensure()
        {
            if (gear == null || gear.Length != CampaignConstants.GearCount)
            {
                var next = new int[CampaignConstants.GearCount];
                if (gear != null) Array.Copy(gear, next, Math.Min(gear.Length, next.Length));
                gear = next;
            }
            if (spoils == null || spoils.Length != CampaignConstants.SpoilCount)
            {
                var next = new int[CampaignConstants.SpoilCount];
                if (spoils != null) Array.Copy(spoils, next, Math.Min(spoils.Length, next.Length));
                spoils = next;
            }
            ownedEquipment ??= new List<string>();
        }

        public static ItemBag CreateDefault()
        {
            var bag = new ItemBag();
            for (int i = 0; i < CampaignConstants.GearCount; i++)
            {
                bag.gear[i] = CampaignCatalog.Gear[i].Price == 0 ? 1 : 0;
            }
            bag.ownedEquipment.Add("sword_t1");
            bag.ownedEquipment.Add("shield_t1");
            bag.ownedEquipment.Add("armor_t1");
            return bag;
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class Outfit
    {
        public GearId armor = GearId.Tunic;
        public GearId boots = GearId.Shoes;
        public GearId saddle = GearId.Plain;
        public GearId token = GearId.Knot;
        // Campaign 3D Armory Equipment IDs (empty = fallback to legacy GearId / CharacterForge)
        public string weaponId = "";
        public string shieldId = "";
        public string armorId = "";

        public GearId Get(EquipSlot slot) => slot switch
        {
            EquipSlot.Armor => armor,
            EquipSlot.Boots => boots,
            EquipSlot.Saddle => saddle,
            _ => token
        };

        public void Set(EquipSlot slot, GearId id)
        {
            switch (slot)
            {
                case EquipSlot.Armor: armor = id; break;
                case EquipSlot.Boots: boots = id; break;
                case EquipSlot.Saddle: saddle = id; break;
                default: token = id; break;
            }
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class BuildProject
    {
        public bool active;
        public BuildingKind kind;
        public int remaining;
        public int days;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class CityData
    {
        public Roster wounded = new();
        public Roster recovered = new();
        public int medicalDays;
        public string id = "";
        public string name = "";
        public FactionId faction;
        public bool playerOwned;
        public string governorCompanionId = "";
        public float x;
        public float y;
        public int garrison;
        public SettlementKind kind = SettlementKind.City;
        public bool storesInitialized;
        public CargoInventory stores = new();
        public FoodInventory foodStores = new();
        public bool foodStoresInitialized;
        public int armoryStockDay = -99;
        public List<string> armoryStock = new();
        public int[] buildingLevels = new int[CampaignConstants.BuildingCount];
        public int[] buildingPlots = CreateEmptyPlots();
        public int[] localBlocks = new int[CampaignConstants.PlotCount];
        public int families;
        public int nextOrder;
        public int festival;
        public int harvest;
        public int revenue;
        public float prosperity = 50f;
        public int ledgerPaidDay = -99;
        public int raidedDay = -99;
        public BuildProject project = new();

        // Milestone 1: Modular Chunk-based City Layout (backward-compatible; roads are never persisted)
        public bool cityLayoutMigrated;
        public CitySummaryData citySummary = new();
        public List<CityChunkData> cityChunks = new();

        public static int[] CreateEmptyPlots()
        {
            var arr = new int[CampaignConstants.BuildingCount];
            for (int i = 0; i < arr.Length; i++) arr[i] = -1;
            return arr;
        }

        public void Ensure()
        {
            if (stores == null) stores = new CargoInventory();
            stores.Ensure();
            if (foodStores == null) foodStores = new FoodInventory();
            foodStores.Ensure();
            armoryStock ??= new List<string>();
            if (buildingLevels == null || buildingLevels.Length != CampaignConstants.BuildingCount)
                buildingLevels = new int[CampaignConstants.BuildingCount];
            if (buildingPlots == null || buildingPlots.Length != CampaignConstants.BuildingCount)
                buildingPlots = CreateEmptyPlots();
            if (localBlocks == null || localBlocks.Length != CampaignConstants.PlotCount)
                localBlocks = new int[CampaignConstants.PlotCount];
            if (project == null) project = new BuildProject();
            if (citySummary == null) citySummary = new CitySummaryData();
            if (cityChunks == null) cityChunks = new List<CityChunkData>();
            if (prosperity <= 0.1f)
            {
                prosperity = kind switch
                {
                    SettlementKind.City => 56f,
                    SettlementKind.Castle => 48f,
                    SettlementKind.Village => 42f,
                    _ => 40f
                };
            }
            prosperity = Mathf.Clamp(prosperity, 15f, 95f);
            citySummary.cityId = id;
            citySummary.Ensure();
            if (!cityLayoutMigrated)
            {
                MigrateLegacyCityLayout();
            }
        }

        /// <summary>
        /// Migrates legacy 6x4 buildingLevels/buildingPlots into the new 2m-grid chunk layout
        /// without losing any existing city tier, garrison, or constructed buildings.
        /// </summary>
        public void MigrateLegacyCityLayout()
        {
            cityLayoutMigrated = true;
            citySummary ??= new CitySummaryData();
            cityChunks ??= new List<CityChunkData>();
            citySummary.cityId = id;
            citySummary.cityTier = kind == SettlementKind.City ? 2 : 1;
            citySummary.garrisonPool = Math.Max(10, garrison);
            citySummary.Ensure();

            var defs = CityBuildingCatalog.CreateDefaultDefinitions();
            var map = new Dictionary<string, CityBuildingDef>(defs.Count, StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++) map[defs[i].id] = defs[i];
            CityBuildingDef Resolve(string defId) => defId != null && map.TryGetValue(defId, out var d) ? d : null;

            var layout = new CityLayoutState(citySummary, cityChunks);
            layout.EnsureDefaultStarterLayout(Resolve);

            // Auto-assign one of the 3 built-in city templates (Fortress / Granary / Commerce) and build its starter core;
            // remaining template entries are constructed progressively by AI daily ticks or player Governor!
            if (string.IsNullOrEmpty(citySummary.templateId))
                citySummary.templateId = CityTemplateLibrary.PickDefaultTemplateForCity(this);
            var tpl = CityTemplateLibrary.ResolveTemplate(citySummary.templateId);
            if (tpl != null)
            {
                int starterSteps = kind == SettlementKind.City ? 10 : (kind == SettlementKind.Castle ? 8 : 6);
                CityTemplateLibrary.ApplyTemplateToLayout(layout, tpl, Resolve, instantComplete: true, out _, out _, out _, maxEntriesToPlace: starterSteps);
            }
            else
            {
                CityEconomySystem.Recalculate(layout, Resolve);
            }
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class PartyState
    {
        public int stableStock;
        public int mountId = 1;
        public int barding;
        public int stirrups;
        public int bridle;
        public string name = "北境游骑";
        public float x = CampaignConstants.MapCenterX;
        public float y = CampaignConstants.MapCenterY;
        public int gold = 500;
        public int food = 60;
        public int morale = 85;
        public int packHorses;
        public FoodInventory provisions = new();
        public bool provisionsInitialized;
        public Roster troops = Roster.Create(8, 4, 4);
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class EnemyParty
    {
        public string id = "";
        public string name = "";
        public float x;
        public float y;
        public Roster troops = new();
        public string lordId = "";
        public string cityId = "";
        public BanditArchetype banditKind = BanditArchetype.Looters;
        public BanditAiMode aiMode = BanditAiMode.Patrol;
        public string lairId = "";
        public string huntingTraderId = "";
        public float targetX;
        public float targetY;
        public float speed = 13.5f;
        public int lootPurse;
        public CargoInventory lootCargo = new();
        public string raidVillageCityId = "";
        public string assaultLairId = "";
        [MemoryPackIgnore] public bool IsLord => !string.IsNullOrEmpty(lordId);
        [MemoryPackIgnore] public bool IsCity => !string.IsNullOrEmpty(cityId);
        [MemoryPackIgnore] public bool IsVillageRaid => !string.IsNullOrEmpty(raidVillageCityId);
        [MemoryPackIgnore] public bool IsLairAssault => !string.IsNullOrEmpty(assaultLairId);
        [MemoryPackIgnore] public bool HasStolenLoot
        {
            get
            {
                if (lootPurse >= 60) return true;
                if (lootCargo == null) return false;
                lootCargo.Ensure();
                for (int i = 0; i < CampaignConstants.GoodCount; i++)
                    if (lootCargo.counts[i] > 0) return true;
                return false;
            }
        }

        public void Ensure()
        {
            id ??= "";
            name ??= "";
            lordId ??= "";
            cityId ??= "";
            lairId ??= "";
            huntingTraderId ??= "";
            raidVillageCityId ??= "";
            assaultLairId ??= "";
            troops ??= new Roster();
            troops.Ensure();
            lootCargo ??= new CargoInventory();
            lootCargo.Ensure();
            if (speed <= 1f) speed = 13.5f;
            if (lootPurse < 0) lootPurse = 0;
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class BanditLairData
    {
        public string id = "";
        public string name = "";
        public BanditArchetype kind = BanditArchetype.Looters;
        public float x;
        public float y;
        public float strength = 16f;
        public int purse = 240;
        public int createdDay = 1;
        public bool discovered = true;

        public void Ensure()
        {
            id ??= "";
            name ??= "";
            strength = Mathf.Clamp(strength, 8f, 40f);
            purse = Mathf.Clamp(purse, 80, 1400);
        }
    }

    public enum LordPersonality
    {
        Martial = 0,
        Cunning = 1,
        Debauched = 2,
        GoodNatured = 3,
        Quarrelsome = 4
    }

    public enum LordRank
    {
        Lord = 0,
        Vizier = 1,
        King = 2
    }

    public enum LordSpecialty
    {
        Balanced = 0,
        Infantry = 1,
        Cavalry = 2,
        Ranged = 3,
        Siege = 4
    }

    public enum LordAiState
    {
        Patrol = 0,
        Campaign = 1,
        Retreat = 2,
        Recruit = 3,
        Siege = 4,
        Recovery = 5
    }

    public enum CompanionSkill
    {
        Surgery = 0,
        Spotting = 1,
        Pathfinding = 2,
        Trade = 3,
        Looting = 4,
        Trainer = 5,
        PrisonerMgmt = 6
    }

    public enum QuestKind
    {
        MarketCorner = 0,
        EliteReview = 1,
        SupplyConvoy = 2,
        BanditHunt = 3,
        DeliverMissive = 4
    }

    public enum PlayerCulture
    {
        Crownhold = 0,   // 圣冠骑士文化
        Obsidian = 1,    // 曜石军团文化
        Crimsonvale = 2, // 绯岚幕府文化
        Frostfang = 3    // 霜牙氏族文化
    }

    public sealed class HeroCreationBuild
    {
        public PlayerCulture Culture = PlayerCulture.Crownhold;
        public int[] ExtraAttributes = new int[4]; // Allocated during Step 3
        public int[] ExtraFocus = new int[6];      // Allocated during Step 3
        public int UnspentAttributePoints;
        public int UnspentFocusPoints;
    }

    public enum HeroAttributeKind
    {
        Might = 0,      // 武力：生命与近战伤害
        Agility = 1,    // 身法：步战/骑乘移速、弓弩与冲锋
        Command = 2,    // 统御：带兵上限与士气声望
        Intellect = 3   // 智略：医术/商贸/行军效率与全技能学习速度
    }

    public enum HeroSkillKind
    {
        Melee = 0,       // 近战兵器
        Riding = 1,      // 骑术机动
        Leadership = 2,  // 统御治军
        Pathfinding = 3, // 向导行军
        Trade = 4,       // 商贾货殖
        Medicine = 5     // 战地医术
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class HeroSkillEntry
    {
        public int level = 1;
        public int xp;
        public int focus; // 0..5 Bannerlord focus points
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class HeroProgression
    {
        public bool initialized;
        public int level = 1;
        public int xp;
        public int attributePoints = 3;
        public int focusPoints = 2;
        public int[] attributes = { 5, 5, 5, 5 }; // Might, Agility, Command, Intellect
        public HeroSkillEntry[] skills = CreateDefaultSkills();
        public List<string> perks = new();

        public static HeroSkillEntry[] CreateDefaultSkills()
        {
            var arr = new HeroSkillEntry[6];
            for (int i = 0; i < arr.Length; i++) arr[i] = new HeroSkillEntry { level = 1, xp = 0, focus = 0 };
            return arr;
        }

        public void Ensure()
        {
            if (level < 1) level = 1;
            if (xp < 0) xp = 0;
            if (attributePoints < 0) attributePoints = 0;
            if (focusPoints < 0) focusPoints = 0;
            if (attributes == null || attributes.Length != 4)
            {
                var old = attributes;
                attributes = new[] { 5, 5, 5, 5 };
                if (old != null)
                    for (int i = 0; i < Math.Min(old.Length, 4); i++)
                        attributes[i] = Mathf.Clamp(old[i], 1, 20);
            }
            if (skills == null || skills.Length != 6)
            {
                var old = skills;
                skills = CreateDefaultSkills();
                if (old != null)
                    for (int i = 0; i < Math.Min(old.Length, 6); i++)
                        if (old[i] != null) skills[i] = old[i];
            }
            for (int i = 0; i < skills.Length; i++)
            {
                skills[i] ??= new HeroSkillEntry();
                skills[i].level = Mathf.Clamp(skills[i].level, 1, 60);
                skills[i].xp = Math.Max(0, skills[i].xp);
                skills[i].focus = Mathf.Clamp(skills[i].focus, 0, 5);
            }
            perks ??= new List<string>();
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class LordRelationEntry
    {
        public string lordId = "";
        public int value;
        public int lastTalkDay = -99;
        public int lastGiftDay = -99;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class ActiveQuest
    {
        public string id = "";
        public QuestKind kind;
        public string giverLordId = "";
        public string giverName = "";
        public string title = "";
        public string targetCityId = "";
        public string targetCityName = "";
        public GoodKind targetGood;
        public string targetEnemyId = "";
        public int targetCount = 1;
        public int progress;
        public int dueDay;
        public int rewardGold = 500;
        public int rewardRenown = 5;
        public int rewardRelation = 12;
        public bool readyToTurnIn;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class CaptiveLordRecord
    {
        public string lordId = "";
        public string lordName = "";
        public FactionId faction;
        public LordRank rank;
        public int capturedDay;
    }

    public enum ClanPartyStance
    {
        Patrol = 0,
        EscortPlayer = 1
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class PlayerClanData
    {
        public string clanName = "玄羽氏";
        public string motto = "以剑立家，以信聚义";
        public string spouseLordId = "";
        public string spouseName = "";
        public List<string> swornLordIds = new();
        public List<string> recruitedClans = new();
        public int dailyClanIncome;

        public void Ensure()
        {
            if (string.IsNullOrWhiteSpace(clanName)) clanName = "玄羽氏";
            if (string.IsNullOrWhiteSpace(motto)) motto = "以剑立家，以信聚义";
            spouseLordId ??= "";
            spouseName ??= "";
            swornLordIds ??= new List<string>();
            recruitedClans ??= new List<string>();
        }
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class LordData
    {
        public string id = "";
        public string name = "";
        public FactionId faction;
        public LordPersonality personality;
        public LordRank rank;
        public LordSpecialty specialty;
        public LordAiState aiState;
        public string homeCityId = "";
        public int appearanceSeed;
        public bool isFemale;
        public bool capturedByPlayer;
        public bool isPlayerClanParty;
        public string leaderCompanionId = "";
        public ClanPartyStance clanStance;
        public float x;
        public float y;
        public Roster troops = new();
        public string destination = "";
        public int recovery;

        public EnemyParty ToEnemyParty() => new()
        {
            id = id,
            lordId = id,
            name = name + "部",
            x = x,
            y = y,
            troops = troops.Clone()
        };
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class ShipmentContract
    {
        public bool active;
        public string source = "";
        public string dest = "";
        public GoodKind good;
        public int count;
        public int payment;
        public int due;
        public int wood;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class TraderPartyData
    {
        public string id = "";
        public string name = "";
        public TraderKind kind = TraderKind.NpcCaravan;
        public FactionId faction = FactionId.Wei;
        public string leaderCompanionId = "";
        public string homeCityId = "";
        public string fromCityId = "";
        public string destCityId = "";
        public float x;
        public float y;
        public float speed = 15f;
        public Roster troops = new();
        public CargoInventory cargo = new();
        public int purse = 160;
        public int totalProfit;
        public int lastDailyProfit;
        public int recoveryDays;

        public void Ensure()
        {
            id ??= "";
            name ??= "";
            leaderCompanionId ??= "";
            homeCityId ??= "";
            fromCityId ??= "";
            destCityId ??= "";
            troops ??= new Roster();
            troops.Ensure();
            cargo ??= new CargoInventory();
            cargo.Ensure();
            if (speed <= 1f) speed = kind == TraderKind.VillagerConvoy ? 12.5f : 15.5f;
            if (purse < 0) purse = 0;
        }

        public EnemyParty ToEnemyParty() => new()
        {
            id = "trader_" + id,
            name = name,
            x = x,
            y = y,
            troops = troops.Clone()
        };
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class CityWorkshopData
    {
        public string cityId = "";
        public WorkshopKind kind = WorkshopKind.BreweryMill;
        public int purchasedDay = 1;
        public int totalProfit;
        public int lastDailyProfit;
    }

    [Serializable]
    [MemoryPackable]
    public sealed partial class CampaignState
    {
        public int version = 1;
        public int day = 1;
        public bool hasPledge;
        public FactionId pledge;
        public int renown;
        public int deliveries;
        public int invitations;
        public int training = 6;
        public int profit;
        public int victories;
        public int clearedLairs;
        public float elapsed;
        public string report = "";
        public string contractEnemyId = "";
        public bool paused;
        public PartyState player = new();
        public HeroProgression hero = new();
        public PlayerClanData clan = new();
        public CargoInventory cargo = new();
        public CargoInventory basis = new();
        public float[] cargoOriginX = new float[CampaignConstants.GoodCount];
        public float[] cargoOriginY = new float[CampaignConstants.GoodCount];
        public ItemBag bag = ItemBag.CreateDefault();
        public Outfit worn = new();
        public ShipmentContract shipment = new();
        public List<CityData> cities = new();
        public List<EnemyParty> enemies = new();
        public List<LordData> officers = new();
        public List<TraderPartyData> traders = new();
        public List<CityWorkshopData> workshops = new();
        public List<BanditLairData> lairs = new();
        public List<LordRelationEntry> lordRelations = new();
        public List<string> hiredCompanions = new();
        public List<ActiveQuest> activeQuests = new();
        public List<CaptiveLordRecord> captives = new();
        public List<string> news = new();
        public PlayerCulture playerCulture = PlayerCulture.Crownhold;
        public List<string> storyFlags = new();

        public void EnsureCargoOrigins()
        {
            if (cargoOriginX == null || cargoOriginX.Length != CampaignConstants.GoodCount)
            {
                var nx = new float[CampaignConstants.GoodCount];
                if (cargoOriginX != null) Array.Copy(cargoOriginX, nx, Math.Min(cargoOriginX.Length, nx.Length));
                cargoOriginX = nx;
            }
            if (cargoOriginY == null || cargoOriginY.Length != CampaignConstants.GoodCount)
            {
                var ny = new float[CampaignConstants.GoodCount];
                if (cargoOriginY != null) Array.Copy(cargoOriginY, ny, Math.Min(cargoOriginY.Length, ny.Length));
                cargoOriginY = ny;
            }
            traders ??= new List<TraderPartyData>();
            workshops ??= new List<CityWorkshopData>();
            lairs ??= new List<BanditLairData>();
        }

        public bool HasFlag(string flag) =>
            !string.IsNullOrEmpty(flag) && storyFlags != null && storyFlags.Contains(flag);

        public void SetFlag(string flag)
        {
            if (string.IsNullOrEmpty(flag)) return;
            storyFlags ??= new List<string>();
            if (!storyFlags.Contains(flag)) storyFlags.Add(flag);
        }

        public void ClearFlag(string flag)
        {
            if (string.IsNullOrEmpty(flag) || storyFlags == null) return;
            storyFlags.Remove(flag);
        }
    }

    public sealed class BattleLaunchRequest
    {
        public RiverMarch.Battle.LabPlan Lab;
        public BattleModeKind Mode = BattleModeKind.CampaignField;
        public BattleFieldKind Field = BattleFieldKind.Bridge;
        public string Title = "";
        public string BossName = "";
        public FactionId EnemyFaction = FactionId.Bandit;
        public int PreferredGeneralIndex;
        public EnemyParty EnemySource;
        public Roster AllyRoster = new();
        public Roster EnemyRoster = new();
        public Outfit PlayerOutfit = new();
        public int PlayerMorale = 85;
        public string PlayerArmyName = "北地游骑";
        public bool CitySiegeSim;
        public bool IsSiege => Mode == BattleModeKind.CampaignSiege || Mode == BattleModeKind.HulaoSiege || Field == BattleFieldKind.Siege;
    }

    public struct UnitDef
    {
        public TroopKind Kind;
        public Branch Branch;
        public string Name;
        public int Cost;
        public int Wage;
        public float Hp;
        public float BattleHp => Mathf.Max(48f, Hp * 2.15f);
        public float Speed;
        public float Reach;
        public float Damage;
        public float Interval;
        public int Tier;
        public FactionId Origin;
        public bool Heavy;
        public ArmorTier Armor;
        public bool Deprecated; // Kept solely for old-save enum index compatibility; hidden from rosters/UI/promotions
    }

    public struct PromotionPath
    {
        public TroopKind From;
        public TroopKind To;
        public int Points;
        public string Trait;
    }

    public struct WareDef
    {
        public GoodKind Kind;
        public GoodCategory Category;
        public string Name;
        public string IconKey;
        public int Weight;
        public int BasePrice;
        public string[] Sources;
    }

    public struct BuildingDef
    {
        public BuildingKind Kind;
        public string Name;
        public int Cost;
        public int Days;
        public string Detail;
    }

    public struct LocalDef
    {
        public LocalKind Kind;
        public string Name;
        public int Cost;
        public string Detail;
    }

    public struct GearDef
    {
        public GearId Id;
        public string Name;
        public EquipSlot Slot;
        public int Price;
        public string Detail;
    }

    public struct SpoilDef
    {
        public SpoilId Id;
        public string Name;
        public int Price;
        public string Detail;
    }

    public struct ArmorDef
    {
        public float SlashResist;
        public float PierceResist;
        public float BluntResist;
        public float RangedResist;
        public float PostureCapacity;
        public float PostureRegen;
        public float Mass;
    }

    public struct OfficerDef
    {
        public string Army;
        public string Name;
        public string Trait;
        public Branch Specialty;
        public string Bonus;
        public string Bio;
        public int StartInfantry;
        public int StartCavalry;
        public int StartArcher;
        public int GeneralPrefabIndex;
        public string PortraitResource;
    }

    public struct MarketQuote
    {
        public int Stock;
        public int StockBase;
        public int BuyPrice;
        public int SellPrice;
        public int DeltaPct; // Relative % vs regional base price (negative = cheap/green, positive = scarce/red)
        public float FarPremiumPct;
    }

    public struct TradeQuote
    {
        public int Quantity;
        public int TotalGold;
    }

    public struct NeighborhoodStats
    {
        public int Beds;
        public int Families;
        public int Fruit;
        public int Markets;
        public int OpenMarkets;
        public int Tax;
    }

    public struct TravelInfo
    {
        public float Speed;
        public string LandName;
        public float RoadFactor;
        public float CavalryFactor;
        public float SizeFactor;
        public float MoraleFactor;
        public float CargoFactor;
        public float SupplyFactor;
    }

    public static class CampaignCatalog
    {
        public static readonly UnitDef[] Units =
        {
            // T1 — Base levies & militia
            new() { Kind = TroopKind.Infantry,     Branch = Branch.Infantry, Name = "民兵步卒",   Cost = 22, Wage = 1, Hp = 42, Speed = 115, Reach = 2.00f, Damage = 8,  Interval = 0.80f, Tier = 1, Origin = FactionId.Wei,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Cavalry,      Branch = Branch.Cavalry,  Name = "荒原轻骑",   Cost = 48, Wage = 2, Hp = 41, Speed = 224, Reach = 2.55f, Damage = 12, Interval = 0.95f, Tier = 1, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Archer,       Branch = Branch.Archer,   Name = "猎户弓手",   Cost = 34, Wage = 1, Hp = 26, Speed = 108, Reach = 22.0f, Damage = 8,  Interval = 1.50f, Tier = 1, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Cloth },
            // T2 — Professional faction troops
            new() { Kind = TroopKind.Guard,        Branch = Branch.Infantry, Name = "圣冠盾卫",   Cost = 38, Wage = 2, Hp = 64, Speed = 96,  Reach = 2.00f, Damage = 11, Interval = 0.86f, Tier = 2, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Runner,       Branch = Branch.Infantry, Name = "绯岚足轻",   Cost = 36, Wage = 2, Hp = 48, Speed = 148, Reach = 2.05f, Damage = 13, Interval = 0.67f, Tier = 2, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Cataphract,   Branch = Branch.Cavalry,  Name = "圣冠具装骑", Cost = 68, Wage = 4, Hp = 64, Speed = 198, Reach = 2.55f, Damage = 19, Interval = 0.98f, Tier = 3, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Sharpshooter, Branch = Branch.Archer,   Name = "曜石精射",   Cost = 44, Wage = 2, Hp = 34, Speed = 109, Reach = 27.0f, Damage = 11, Interval = 1.30f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            // T3/T4 — Signature elites
            new() { Kind = TroopKind.Vanguard,     Branch = Branch.Infantry, Name = "绯岚旗本",   Cost = 66, Wage = 3, Hp = 62, Speed = 159, Reach = 2.70f, Damage = 20, Interval = 0.91f, Tier = 3, Origin = FactionId.Wu,     Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Sentinel,     Branch = Branch.Infantry, Name = "曜石禁卫",   Cost = 82, Wage = 4, Hp = 88, Speed = 99,  Reach = 2.00f, Damage = 16, Interval = 0.78f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Tiger,        Branch = Branch.Cavalry,  Name = "圣冠狮心骑", Cost = 98, Wage = 6, Hp = 78, Speed = 236, Reach = 2.78f, Damage = 26, Interval = 1.06f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Ranger,       Branch = Branch.Archer,   Name = "绯岚风羽卫", Cost = 72, Wage = 4, Hp = 42, Speed = 120, Reach = 31.0f, Damage = 13, Interval = 1.15f, Tier = 3, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Scout,        Branch = Branch.Cavalry,  Name = "边境斥候骑", Cost = 52, Wage = 3, Hp = 46, Speed = 262, Reach = 2.55f, Damage = 15, Interval = 0.85f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Pikeman,      Branch = Branch.Infantry, Name = "曜石长矛阵", Cost = 54, Wage = 3, Hp = 70, Speed = 102, Reach = 3.05f, Damage = 16, Interval = 0.95f, Tier = 3, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Lancer,       Branch = Branch.Cavalry,  Name = "圣冠枪骑",   Cost = 74, Wage = 4, Hp = 58, Speed = 246, Reach = 3.10f, Damage = 20, Interval = 0.98f, Tier = 3, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Longbow,      Branch = Branch.Archer,   Name = "圣冠长弓手", Cost = 56, Wage = 3, Hp = 38, Speed = 98,  Reach = 35.0f, Damage = 15, Interval = 1.62f, Tier = 3, Origin = FactionId.Wei,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Crossbow,     Branch = Branch.Archer,   Name = "曜石弩手",   Cost = 42, Wage = 2, Hp = 36, Speed = 100, Reach = 25.0f, Damage = 15, Interval = 1.80f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.HeavyCrossbow,Branch = Branch.Archer,   Name = "曜石重弩卫", Cost = 68, Wage = 4, Hp = 52, Speed = 89,  Reach = 30.0f, Damage = 23, Interval = 2.20f, Tier = 3, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.SiegeBow,     Branch = Branch.Archer,   Name = "帝国巨弩手", Cost = 108,Wage = 7, Hp = 64, Speed = 62,  Reach = 42.0f, Damage = 35, Interval = 3.80f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.VanguardBow,  Branch = Branch.Archer,   Name = "绯岚快弩",   Cost = 60, Wage = 3, Hp = 43, Speed = 122, Reach = 24.0f, Damage = 14, Interval = 1.35f, Tier = 3, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.HorseArcher,  Branch = Branch.Cavalry,  Name = "霜原骑射",   Cost = 62, Wage = 4, Hp = 42, Speed = 235, Reach = 23.0f, Damage = 11, Interval = 1.65f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.WhiteHorse,   Branch = Branch.Cavalry,  Name = "绯岚流云骑", Cost = 89, Wage = 5, Hp = 52, Speed = 265, Reach = 29.0f, Damage = 15, Interval = 1.50f, Tier = 4, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.WolfRider,    Branch = Branch.Cavalry,  Name = "霜牙狼骑",   Cost = 88, Wage = 5, Hp = 62, Speed = 241, Reach = 25.0f, Damage = 17, Interval = 1.80f, Tier = 4, Origin = FactionId.Bandit, Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.LiangRider,   Branch = Branch.Cavalry,  Name = "圣冠铁甲骑", Cost = 96, Wage = 6, Hp = 90, Speed = 198, Reach = 3.20f, Damage = 27, Interval = 1.16f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Halberd,      Branch = Branch.Infantry, Name = "帝国戟卫",   Cost = 42, Wage = 2, Hp = 54, Speed = 104, Reach = 2.70f, Damage = 15, Interval = 1.05f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.PalaceGuard,  Branch = Branch.Infantry, Name = "圣冠王城卫", Cost = 84, Wage = 5, Hp = 88, Speed = 94,  Reach = 2.80f, Damage = 22, Interval = 1.08f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Axe,          Branch = Branch.Infantry, Name = "霜牙斧手",   Cost = 38, Wage = 2, Hp = 52, Speed = 119, Reach = 2.10f, Damage = 18, Interval = 1.09f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Danyang,      Branch = Branch.Infantry, Name = "绯岚大太刀", Cost = 66, Wage = 3, Hp = 68, Speed = 125, Reach = 2.55f, Damage = 24, Interval = 1.03f, Tier = 3, Origin = FactionId.Wu,     Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Shanyue,      Branch = Branch.Infantry, Name = "绯岚浪人",   Cost = 48, Wage = 2, Hp = 56, Speed = 150, Reach = 2.10f, Damage = 16, Interval = .84f, Tier = 2, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Rattan,       Branch = Branch.Infantry, Name = "曜石圆盾手", Cost = 46, Wage = 3, Hp = 62, Speed = 127, Reach = 2.00f, Damage = 14, Interval = .85f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Qiang,        Branch = Branch.Cavalry,  Name = "荒原突骑",   Cost = 63, Wage = 4, Hp = 60, Speed = 243, Reach = 2.65f, Damage = 19, Interval = 0.95f, Tier = 3, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Ram,          Branch = Branch.Infantry, Name = "已废除·冲车", Cost = 98, Wage = 6, Hp = 104,Speed = 65,  Reach = 2.80f, Damage = 16, Interval = 1.80f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates, Deprecated = true },
            new() { Kind = TroopKind.Ladder,       Branch = Branch.Infantry, Name = "云梯工兵",   Cost = 52, Wage = 3, Hp = 58, Speed = 92,  Reach = 2.00f, Damage = 10, Interval = 1.00f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Catapult,     Branch = Branch.Archer,   Name = "已废除·投石机", Cost = 155,Wage = 9, Hp = 76, Speed = 58,  Reach = 46.0f, Damage = 42, Interval = 31.50f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates, Deprecated = true },
            new() { Kind = TroopKind.YellowGuard,  Branch = Branch.Infantry, Name = "霜牙狂战士", Cost = 54, Wage = 3, Hp = 64, Speed = 122, Reach = 2.10f, Damage = 22, Interval = 1.05f, Tier = 3, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
        };

        public static readonly PromotionPath[] Promotions =
        {
            new() { From = TroopKind.Infantry,     To = TroopKind.Guard,        Points = 2, Trait = "重甲减伤，适合坚守" },
            new() { From = TroopKind.Infantry,     To = TroopKind.Runner,       Points = 2, Trait = "移动快，出手间隔短" },
            new() { From = TroopKind.Cavalry,      To = TroopKind.Cataphract,   Points = 4, Trait = "重甲骑乘，体力较高" },
            new() { From = TroopKind.Archer,       To = TroopKind.Sharpshooter, Points = 3, Trait = "射程更远，伤害提高" },
            new() { From = TroopKind.Cavalry,      To = TroopKind.Scout,        Points = 3, Trait = "轻装快马，行军加速" },
            new() { From = TroopKind.Guard, To = TroopKind.Pikeman, Points = 4, Trait = "长矛列阵，坚守拒骑" },
            new() { From = TroopKind.Scout, To = TroopKind.Lancer, Points = 5, Trait = "长枪突击，快速接敌" },
            new() { From = TroopKind.Archer, To = TroopKind.Longbow, Points = 4, Trait = "远射重箭，射速较慢" },
            new() { From = TroopKind.Guard,        To = TroopKind.Sentinel,     Points = 5, Trait = "重盾甲卫，坚守前排" },
            new() { From = TroopKind.Runner,       To = TroopKind.Vanguard,     Points = 5, Trait = "疾进挥薙，横扫侧翼" },
            new() { From = TroopKind.Cataphract,   To = TroopKind.Tiger,        Points = 7, Trait = "快马挥薙，侧翼突袭" },
            new() { From = TroopKind.Sharpshooter, To = TroopKind.Ranger,       Points = 6, Trait = "射程 31，间隔更短" },
            new() { From = TroopKind.Archer, To = TroopKind.Crossbow, Points = 2, Trait = "强弩直射，克制重甲" },
            new() { From = TroopKind.Crossbow, To = TroopKind.HeavyCrossbow, Points = 5, Trait = "重甲强弩，可穿一人" },
            new() { From = TroopKind.HeavyCrossbow, To = TroopKind.SiegeBow, Points = 8, Trait = "缓射穿阵，可穿两人" },
            new() { From = TroopKind.Crossbow, To = TroopKind.VanguardBow, Points = 4, Trait = "轻装快弩" },
            new() { From = TroopKind.Scout, To = TroopKind.HorseArcher, Points = 4, Trait = "骑马射击" },
            new() { From = TroopKind.HorseArcher, To = TroopKind.WhiteHorse, Points = 6, Trait = "白马驰射" },
            new() { From = TroopKind.HorseArcher, To = TroopKind.WolfRider, Points = 6, Trait = "披甲骑射" },
            new() { From = TroopKind.Lancer, To = TroopKind.LiangRider, Points = 7, Trait = "重甲长枪，正面冲阵" },
            new() { From = TroopKind.Infantry, To = TroopKind.Halberd, Points = 3, Trait = "长戟迎敌" },
            new() { From = TroopKind.Halberd, To = TroopKind.PalaceGuard, Points = 6, Trait = "重甲持戟" },
            new() { From = TroopKind.Infantry, To = TroopKind.Axe, Points = 2, Trait = "重斧破盾，出手偏慢" },
            new() { From = TroopKind.Axe, To = TroopKind.Danyang, Points = 5, Trait = "大太刀破阵" },
            new() { From = TroopKind.Runner, To = TroopKind.Shanyue, Points = 3, Trait = "轻装持斧" },
            new() { From = TroopKind.Guard, To = TroopKind.Rattan, Points = 3, Trait = "轻盾快步，贴近弓手" },
            new() { From = TroopKind.Runner, To = TroopKind.Ladder, Points = 3, Trait = "外营夺旗人数额外 +2" },
            new() { From = TroopKind.Axe, To = TroopKind.YellowGuard, Points = 3, Trait = "重斧猛攻" },
            new() { From = TroopKind.Cavalry, To = TroopKind.Qiang, Points = 4, Trait = "轻装矛骑" },
        };

        public static readonly WareDef[] Wares =
        {
            new() { Kind = GoodKind.Silk,   Category = GoodCategory.Trade, Name = "绯岚丝绸", IconKey = "good_0",  Weight = 1, BasePrice = 58,  Sources = new[] { "crimsonvale", "tidewatch", "silkmist" } },
            new() { Kind = GoodKind.Tea,    Category = GoodCategory.Trade, Name = "岚谷名茶", IconKey = "good_1",  Weight = 1, BasePrice = 42,  Sources = new[] { "teaslope", "pinehollow", "stonegate" } },
            new() { Kind = GoodKind.Salt,   Category = GoodCategory.Trade, Name = "东海海盐", IconKey = "good_2",  Weight = 2, BasePrice = 74,  Sources = new[] { "saltmarsh", "ironhaven", "tidewatch" } },
            new() { Kind = GoodKind.Iron,   Category = GoodCategory.Craft, Name = "曜石精铁", IconKey = "good_3",  Weight = 3, BasePrice = 105, Sources = new[] { "obsidian", "crownhold", "emberwell" } },
            new() { Kind = GoodKind.Grain,  Category = GoodCategory.Food,  Name = "金麦粮谷", IconKey = "spoil_3", Weight = 1, BasePrice = 24,  Sources = new[] { "wheatvale", "millbrook", "oakrest" } },
            new() { Kind = GoodKind.Timber, Category = GoodCategory.Craft, Name = "苍松良木", IconKey = "spoil_0", Weight = 2, BasePrice = 38,  Sources = new[] { "pinehollow", "oakrest", "redclay" } },
            new() { Kind = GoodKind.Fur,    Category = GoodCategory.Trade, Name = "霜原毛皮", IconKey = "gear_2",  Weight = 2, BasePrice = 86,  Sources = new[] { "frostfang", "ashhearth", "furcamp", "coldspring" } },
            new() { Kind = GoodKind.Spice,  Category = GoodCategory.Trade, Name = "西域珍香", IconKey = "spoil_5", Weight = 1, BasePrice = 132, Sources = new[] { "obsidian", "stonegate", "ironhaven" } },
        };

        public static readonly BuildingDef[] Buildings =
        {
            new() { Kind = BuildingKind.Farm,    Name = "水田",     Cost = 85,  Days = 1, Detail = "每日积存 6 份粮草，可在此领取" },
            new() { Kind = BuildingKind.Mill,    Name = "水车工坊", Cost = 125, Days = 2, Detail = "特产日产 +3，补货目标 +5" },
            new() { Kind = BuildingKind.Granary, Name = "常平仓",   Cost = 105, Days = 1, Detail = "市场货仓每类 +20，粮仓上限 +40" },
            new() { Kind = BuildingKind.Guild,   Name = "商会",     Cost = 155, Days = 2, Detail = "每日积存 10 军资，可在此领取" },
            new() { Kind = BuildingKind.Academy, Name = "讲武堂",   Cost = 140, Days = 2, Detail = "在本城操练每次额外获得 3 历练" },
            new() { Kind = BuildingKind.Tower,   Name = "望楼",     Cost = 110, Days = 2, Detail = "每日守军补充 +2，守军上限 +15" },
        };

        public static readonly LocalDef[] Locals =
        {
            new() { Kind = LocalKind.None,  Name = "空地", Cost = 0,  Detail = "" },
            new() { Kind = LocalKind.Home,  Name = "民居", Cost = 46, Detail = "容纳 4 户，每户日耗粮 1、缴税 2" },
            new() { Kind = LocalKind.Grove, Name = "果园", Cost = 38, Detail = "每日产粮 3，紧靠水车工坊额外 +2" },
            new() { Kind = LocalKind.Stall, Name = "市摊", Cost = 55, Detail = "紧靠民居开业，每 2 户支持 1 座，日入 6" },
        };

        public static readonly GearDef[] Gear =
        {
            new() { Id = GearId.Tunic,   Name = "青布行衣", Slot = EquipSlot.Armor,  Price = 0,   Detail = "轻装，起手较快" },
            new() { Id = GearId.Scale,   Name = "玄鳞重甲", Slot = EquipSlot.Armor,  Price = 0,   Detail = "重甲抗冲击，移动慢 12%" },
            new() { Id = GearId.Coat,    Name = "锦纹战袍", Slot = EquipSlot.Armor,  Price = 175, Detail = "轻装，生命上限 +24" },
            new() { Id = GearId.Shoes,   Name = "麻履",     Slot = EquipSlot.Boots,  Price = 0,   Detail = "普通步行" },
            new() { Id = GearId.Boots,   Name = "踏云靴",   Slot = EquipSlot.Boots,  Price = 82,  Detail = "步战移动 +15%" },
            new() { Id = GearId.Wraps,   Name = "轻捷绑腿", Slot = EquipSlot.Boots,  Price = 108, Detail = "体力回复每秒 +6" },
            new() { Id = GearId.Plain,   Name = "布鞍",     Slot = EquipSlot.Saddle, Price = 0,   Detail = "普通马具" },
            new() { Id = GearId.Saddle,  Name = "锦鞍",     Slot = EquipSlot.Saddle, Price = 128, Detail = "骑乘移动 +15%" },
            new() { Id = GearId.Pannier, Name = "双挂驮袋", Slot = EquipSlot.Saddle, Price = 95,  Detail = "商队载重 +12" },
            new() { Id = GearId.Knot,    Name = "平安结",   Slot = EquipSlot.Token,  Price = 0,   Detail = "结绳纪念" },
            new() { Id = GearId.Seal,    Name = "行商印",   Slot = EquipSlot.Token,  Price = 130, Detail = "大地图行军 +10%" },
            new() { Id = GearId.Jade,    Name = "白玉环",   Slot = EquipSlot.Token,  Price = 155, Detail = "生命上限 +16" },
        };

        public static readonly SpoilDef[] Spoils =
        {
            new() { Id = SpoilId.Timber, Name = "营木",     Price = 14,  Detail = "营建时每份抵 20 军资" },
            new() { Id = SpoilId.Manual, Name = "操练札记", Price = 32,  Detail = "全军历练 +4" },
            new() { Id = SpoilId.Herbs,  Name = "药草包",   Price = 18,  Detail = "士气恢复 8 点" },
            new() { Id = SpoilId.Ration, Name = "干粮袋",   Price = 12,  Detail = "补入粮草 12 份" },
            new() { Id = SpoilId.Bronze, Name = "错金铜器", Price = 75,  Detail = "可在西市换取军资" },
            new() { Id = SpoilId.Gem,    Name = "夜光珠",   Price = 160, Detail = "可在西市换取军资" },
        };

        public static readonly ArmorDef[] Armors =
        {
            new() { SlashResist = 0.04f, PierceResist = 0.02f, BluntResist = 0.02f, RangedResist = 0.03f, PostureCapacity = 82f,  PostureRegen = 24f, Mass = 1.00f },
            new() { SlashResist = 0.19f, PierceResist = 0.12f, BluntResist = 0.09f, RangedResist = 0.14f, PostureCapacity = 96f,  PostureRegen = 21f, Mass = 1.10f },
            new() { SlashResist = 0.36f, PierceResist = 0.26f, BluntResist = 0.17f, RangedResist = 0.31f, PostureCapacity = 113f, PostureRegen = 19f, Mass = 1.26f },
            new() { SlashResist = 0.54f, PierceResist = 0.40f, BluntResist = 0.28f, RangedResist = 0.47f, PostureCapacity = 134f, PostureRegen = 16f, Mass = 1.45f },
        };

        public static readonly OfficerDef[] Officers =
        {
            new() { Army = "霜牙游骑", Name = "自由领主", Trait = "疾风", Specialty = Branch.Cavalry,  Bonus = "轻骑移速 +25%", Bio = "出身北境冰原商道，精于突袭与骑战。",     StartInfantry = 5,  StartCavalry = 8, StartArcher = 3, GeneralPrefabIndex = 0, PortraitResource = "Portraits/HanShuo_Portrait" },
            new() { Army = "圣冠近卫", Name = "自由领主", Trait = "坚壁", Specialty = Branch.Infantry, Bonus = "步卒体力 +12",  Bio = "出身圣冠平原骑士团，擅长重盾固守与攻城。", StartInfantry = 10, StartCavalry = 3, StartArcher = 3, GeneralPrefabIndex = 1, PortraitResource = "Portraits/ShenHeng_Portrait" },
            new() { Army = "绯岚弓众", Name = "自由领主", Trait = "望远", Specialty = Branch.Archer,   Bonus = "弓手射程 +35%", Bio = "出身东南枫谷弓营，擅长远射与机动游击。",   StartInfantry = 6,  StartCavalry = 2, StartArcher = 8, GeneralPrefabIndex = 2, PortraitResource = "Portraits/LuQingheng_Portrait" },
        };

        // Clean planar 32-node road network connecting Cities (0-7), Castles (8-15), Villages (16-27), and Relics (28-31)
        // Minimal crossings so every route reads clearly across the continent.
        public static readonly int[,] Roads =
        {
            // North / Frostfang frontier
            {7, 26}, {26, 25}, {25, 6}, {6, 31},
            {7, 20}, {26, 14}, {25, 14}, {14, 16},
            {7, 15}, {15, 27}, {27, 0}, {15, 14},

            // Central Crown plains
            {0, 16}, {16, 17}, {17, 1}, {17, 28}, {28, 1},
            {0, 8}, {8, 9}, {9, 1}, {8, 17},
            {0, 18}, {18, 19}, {19, 9}, {19, 24}, {24, 1},

            // West / Obsidian Ancient Empire
            {20, 3}, {3, 21}, {21, 10}, {10, 2}, {2, 22}, {22, 11},
            {3, 27}, {10, 18}, {11, 18}, {2, 29}, {29, 22},

            // East / Crimson Shogunate
            {1, 24}, {24, 5}, {5, 12}, {12, 23}, {23, 4},
            {4, 13}, {13, 19}, {11, 13}, {13, 30}, {30, 4}, {23, 30},
            {5, 12}, {9, 24},
        };

        public static readonly BattleFieldKind[] OpenFields =
        {
            BattleFieldKind.Plain, BattleFieldKind.Bridge, BattleFieldKind.Grove, BattleFieldKind.Ridge, BattleFieldKind.Village
        };

        public static string FactionBanner(FactionId f) => f switch
        {
            FactionId.Wei => "圣冠",
            FactionId.Shu => "曜石",
            FactionId.Wu => "绯岚",
            _ => "霜牙"
        };

        public static string SettlementLabel(SettlementKind k) => k switch
        {
            SettlementKind.City => "主城",
            SettlementKind.Castle => "城堡",
            SettlementKind.Village => "村庄",
            SettlementKind.Relic => "遗迹",
            _ => "据点"
        };

        public static Color FactionColor(FactionId f) => f switch
        {
            FactionId.Wei => new Color(0.28f, 0.56f, 0.94f, 1f),
            FactionId.Shu => new Color(0.20f, 0.78f, 0.44f, 1f),
            FactionId.Wu => new Color(0.90f, 0.30f, 0.26f, 1f),
            _ => new Color(0.94f, 0.64f, 0.18f, 1f)
        };

        public static Color FactionLabelColor(FactionId f) => f switch
        {
            FactionId.Wei => new Color(0.72f, 0.86f, 1.00f, 1f),
            FactionId.Shu => new Color(0.68f, 0.92f, 0.70f, 1f),
            FactionId.Wu => new Color(1.00f, 0.74f, 0.62f, 1f),
            _ => new Color(0.96f, 0.80f, 0.52f, 1f)
        };

        public static string FieldName(BattleFieldKind f) => f switch
        {
            BattleFieldKind.Plain => "长风原",
            BattleFieldKind.Bridge => "渡河木桥",
            BattleFieldKind.Grove => "松林古道",
            BattleFieldKind.Ridge => "苍山隘口",
            BattleFieldKind.Village => "田庄村落",
            BattleFieldKind.Siege => "城关",
            BattleFieldKind.Court => "校场",
            _ => "渡河木桥"
        };

        public const int FormationCount = 8;
        public const int DivisionCount = 6; // All + 5 divisions

        public static string FormationName(FormationShape s) => s switch
        {
            FormationShape.Line => "横阵",
            FormationShape.Wedge => "锥形阵",
            FormationShape.Box => "方阵",
            FormationShape.Loose => "散阵",
            FormationShape.Circle => "圆阵",
            FormationShape.Echelon => "雁行阵",
            FormationShape.CraneWing => "鹤翼阵",
            FormationShape.FishScale => "鱼鳞阵",
            _ => "横阵"
        };

        public static FormationBonus GetFormationBonus(FormationShape s) => s switch
        {
            FormationShape.Line      => new FormationBonus(1.02f, 0.95f, 1.00f, 1.00f, 1.00f, "均衡稳阵 · 防+5%"),
            FormationShape.Wedge     => new FormationBonus(1.26f, 1.12f, 1.06f, 1.12f, 1.05f, "锐锋突击 · 攻+26% 速+12%"),
            FormationShape.Box       => new FormationBonus(0.95f, 0.80f, 0.88f, 0.88f, 1.05f, "四面拒骑 · 减伤20%"),
            FormationShape.Loose     => new FormationBonus(0.96f, 1.08f, 0.65f, 1.14f, 0.94f, "疏朗避矢 · 抗箭35% 速+14%"),
            FormationShape.Circle    => new FormationBonus(0.92f, 0.74f, 0.82f, 0.80f, 1.08f, "环形固守 · 减伤26% 抗围"),
            FormationShape.Echelon   => new FormationBonus(1.04f, 1.06f, 0.94f, 1.04f, 0.82f, "展翼齐射 · 射速+22%"),
            FormationShape.CraneWing => new FormationBonus(1.16f, 1.04f, 1.00f, 1.06f, 0.95f, "两翼包抄 · 攻+16% 速+6%"),
            FormationShape.FishScale => new FormationBonus(1.10f, 0.86f, 0.92f, 0.94f, 1.02f, "层叠压阵 · 攻+10% 减伤14%"),
            _                        => new FormationBonus(1.00f, 1.00f, 1.00f, 1.00f, 1.00f, "均衡列阵")
        };

        public static string DivisionName(SquadDivision d) => d switch
        {
            SquadDivision.All => "全军",
            SquadDivision.Vanguard => "前锋",
            SquadDivision.Center => "中军",
            SquadDivision.LeftWing => "左翼",
            SquadDivision.RightWing => "右翼",
            SquadDivision.Rearguard => "后卫",
            _ => "全军"
        };

        public static string CommandGroupName(CommandGroup g) => g switch
        {
            CommandGroup.All => "全军",
            CommandGroup.Infantry => "步兵",
            CommandGroup.Cavalry => "骑兵",
            CommandGroup.Archer => "弓兵",
            _ => "全军"
        };

        public static string SlotName(EquipSlot slot) => slot switch
        {
            EquipSlot.Armor => "衣甲",
            EquipSlot.Boots => "足履",
            EquipSlot.Saddle => "马具",
            _ => "佩饰"
        };

        public static string ResultName(BattleResultKind r) => r switch
        {
            BattleResultKind.Victory => "胜利",
            BattleResultKind.Defeat => "败退",
            _ => "撤军"
        };

        public static ArmorTier ArmorForGear(GearId armor) => armor switch
        {
            GearId.Scale => ArmorTier.Armor,
            GearId.Coat => ArmorTier.Hide,
            _ => ArmorTier.Cloth
        };

        public static Vector2 PlotCoord(int index)
        {
            int col = index % 6;
            int row = index / 6;
            return new Vector2((col - 2.5f) * 6f, -35f + row * 6f);
        }

        public static OfficerDef FindOfficer(string armyName)
        {
            for (int i = 0; i < Officers.Length; i++)
            {
                if (Officers[i].Army == armyName) return Officers[i];
            }
            return Officers[0];
        }
    }
}

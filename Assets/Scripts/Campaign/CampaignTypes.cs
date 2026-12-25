using System;
using System.Collections.Generic;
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
        Iron = 3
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
        Line = 0,
        Wedge = 1,
        Box = 2,
        Loose = 3
    }

    public enum CommandGroup
    {
        All = 0,
        Infantry = 1,
        Cavalry = 2,
        Archer = 3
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
        public const int GoodCount = 4;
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
    public sealed class Roster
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
    public sealed class CargoInventory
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
    public sealed class ItemBag
    {
        public int[] gear = new int[CampaignConstants.GearCount];
        public int[] spoils = new int[CampaignConstants.SpoilCount];

        public int GetGear(GearId id) { Ensure(); return gear[(int)id]; }
        public void SetGear(GearId id, int v) { Ensure(); gear[(int)id] = v < 0 ? 0 : v; }
        public void AddGear(GearId id, int d) { Ensure(); gear[(int)id] = Math.Max(0, gear[(int)id] + d); }
        public int GetSpoil(SpoilId id) { Ensure(); return spoils[(int)id]; }
        public void SetSpoil(SpoilId id, int v) { Ensure(); spoils[(int)id] = v < 0 ? 0 : v; }
        public void AddSpoil(SpoilId id, int d) { Ensure(); spoils[(int)id] = Math.Max(0, spoils[(int)id] + d); }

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
        }

        public static ItemBag CreateDefault()
        {
            var bag = new ItemBag();
            for (int i = 0; i < CampaignConstants.GearCount; i++)
            {
                bag.gear[i] = CampaignCatalog.Gear[i].Price == 0 ? 1 : 0;
            }
            return bag;
        }
    }

    [Serializable]
    public sealed class Outfit
    {
        public GearId armor = GearId.Tunic;
        public GearId boots = GearId.Shoes;
        public GearId saddle = GearId.Plain;
        public GearId token = GearId.Knot;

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
    public sealed class BuildProject
    {
        public bool active;
        public BuildingKind kind;
        public int remaining;
        public int days;
    }

    [Serializable]
    public sealed class CityData
    {
        public Roster wounded = new();
        public Roster recovered = new();
        public int medicalDays;
        public string id = "";
        public string name = "";
        public FactionId faction;
        public float x;
        public float y;
        public int garrison;
        public SettlementKind kind = SettlementKind.City;
        public bool storesInitialized;
        public CargoInventory stores = new();
        public int[] buildingLevels = new int[CampaignConstants.BuildingCount];
        public int[] buildingPlots = CreateEmptyPlots();
        public int[] localBlocks = new int[CampaignConstants.PlotCount];
        public int families;
        public int nextOrder;
        public int festival;
        public int harvest;
        public int revenue;
        public BuildProject project = new();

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
            if (buildingLevels == null || buildingLevels.Length != CampaignConstants.BuildingCount)
                buildingLevels = new int[CampaignConstants.BuildingCount];
            if (buildingPlots == null || buildingPlots.Length != CampaignConstants.BuildingCount)
                buildingPlots = CreateEmptyPlots();
            if (localBlocks == null || localBlocks.Length != CampaignConstants.PlotCount)
                localBlocks = new int[CampaignConstants.PlotCount];
            if (project == null) project = new BuildProject();
        }
    }

    [Serializable]
    public sealed class PartyState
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
        public Roster troops = Roster.Create(8, 4, 4);
    }

    [Serializable]
    public sealed class EnemyParty
    {
        public string id = "";
        public string name = "";
        public float x;
        public float y;
        public Roster troops = new();
        public string lordId = "";
        public string cityId = "";
        public bool IsLord => !string.IsNullOrEmpty(lordId);
        public bool IsCity => !string.IsNullOrEmpty(cityId);
    }

    [Serializable]
    public sealed class LordData
    {
        public string id = "";
        public string name = "";
        public FactionId faction;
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
    public sealed class ShipmentContract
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
    public sealed class CampaignState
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
        public float elapsed;
        public string report = "";
        public string contractEnemyId = "";
        public bool paused;
        public PartyState player = new();
        public CargoInventory cargo = new();
        public CargoInventory basis = new();
        public ItemBag bag = ItemBag.CreateDefault();
        public Outfit worn = new();
        public ShipmentContract shipment = new();
        public List<CityData> cities = new();
        public List<EnemyParty> enemies = new();
        public List<LordData> officers = new();
        public List<string> news = new();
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
        public float Speed;
        public float Reach;
        public float Damage;
        public float Interval;
        public int Tier;
        public FactionId Origin;
        public bool Heavy;
        public ArmorTier Armor;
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
        public string Name;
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
        public int BuyPrice;
        public int SellPrice;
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
            new() { Kind = TroopKind.Cavalry,      Branch = Branch.Cavalry,  Name = "荒原轻骑",   Cost = 48, Wage = 2, Hp = 38, Speed = 224, Reach = 2.55f, Damage = 12, Interval = 0.95f, Tier = 1, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Archer,       Branch = Branch.Archer,   Name = "猎户弓手",   Cost = 34, Wage = 1, Hp = 26, Speed = 108, Reach = 22.0f, Damage = 7,  Interval = 1.50f, Tier = 1, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Cloth },
            // T2 — Professional faction troops
            new() { Kind = TroopKind.Guard,        Branch = Branch.Infantry, Name = "圣冠盾卫",   Cost = 38, Wage = 2, Hp = 62, Speed = 96,  Reach = 2.00f, Damage = 11, Interval = 0.86f, Tier = 2, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Runner,       Branch = Branch.Infantry, Name = "绯岚足轻",   Cost = 36, Wage = 2, Hp = 48, Speed = 148, Reach = 2.00f, Damage = 14, Interval = 0.58f, Tier = 2, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Cataphract,   Branch = Branch.Cavalry,  Name = "圣冠具装骑", Cost = 68, Wage = 4, Hp = 64, Speed = 198, Reach = 2.55f, Damage = 19, Interval = 0.98f, Tier = 3, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Sharpshooter, Branch = Branch.Archer,   Name = "曜石精射",   Cost = 44, Wage = 2, Hp = 34, Speed = 109, Reach = 27.0f, Damage = 11, Interval = 1.30f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            // T3/T4 — Signature elites
            new() { Kind = TroopKind.Vanguard,     Branch = Branch.Infantry, Name = "绯岚旗本",   Cost = 66, Wage = 3, Hp = 62, Speed = 159, Reach = 2.00f, Damage = 18, Interval = 0.54f, Tier = 3, Origin = FactionId.Wu,     Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Sentinel,     Branch = Branch.Infantry, Name = "曜石禁卫",   Cost = 82, Wage = 4, Hp = 88, Speed = 99,  Reach = 2.00f, Damage = 16, Interval = 0.78f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Tiger,        Branch = Branch.Cavalry,  Name = "圣冠狮心骑", Cost = 98, Wage = 6, Hp = 84, Speed = 213, Reach = 2.55f, Damage = 25, Interval = 0.90f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Ranger,       Branch = Branch.Archer,   Name = "绯岚风羽卫", Cost = 72, Wage = 4, Hp = 42, Speed = 120, Reach = 31.0f, Damage = 13, Interval = 1.15f, Tier = 3, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Scout,        Branch = Branch.Cavalry,  Name = "边境斥候骑", Cost = 46, Wage = 3, Hp = 46, Speed = 262, Reach = 2.55f, Damage = 15, Interval = 0.85f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Pikeman,      Branch = Branch.Infantry, Name = "曜石长矛阵", Cost = 54, Wage = 3, Hp = 70, Speed = 102, Reach = 2.85f, Damage = 16, Interval = 0.95f, Tier = 3, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Lancer,       Branch = Branch.Cavalry,  Name = "圣冠枪骑",   Cost = 74, Wage = 4, Hp = 58, Speed = 246, Reach = 3.10f, Damage = 20, Interval = 0.98f, Tier = 3, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Longbow,      Branch = Branch.Archer,   Name = "圣冠长弓手", Cost = 56, Wage = 3, Hp = 38, Speed = 98,  Reach = 35.0f, Damage = 15, Interval = 1.62f, Tier = 3, Origin = FactionId.Wei,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Crossbow,     Branch = Branch.Archer,   Name = "曜石弩手",   Cost = 42, Wage = 2, Hp = 36, Speed = 100, Reach = 25.0f, Damage = 13, Interval = 1.80f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.HeavyCrossbow,Branch = Branch.Archer,   Name = "曜石重弩卫", Cost = 68, Wage = 4, Hp = 52, Speed = 89,  Reach = 30.0f, Damage = 21, Interval = 2.20f, Tier = 3, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.SiegeBow,     Branch = Branch.Archer,   Name = "帝国巨弩手", Cost = 108,Wage = 7, Hp = 64, Speed = 62,  Reach = 42.0f, Damage = 36, Interval = 3.80f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.VanguardBow,  Branch = Branch.Archer,   Name = "绯岚快弩",   Cost = 60, Wage = 3, Hp = 43, Speed = 122, Reach = 24.0f, Damage = 15, Interval = 1.45f, Tier = 3, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.HorseArcher,  Branch = Branch.Cavalry,  Name = "霜原骑射",   Cost = 62, Wage = 4, Hp = 42, Speed = 235, Reach = 23.0f, Damage = 11, Interval = 1.65f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.WhiteHorse,   Branch = Branch.Cavalry,  Name = "绯岚流云骑", Cost = 89, Wage = 5, Hp = 52, Speed = 265, Reach = 29.0f, Damage = 15, Interval = 1.50f, Tier = 4, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.WolfRider,    Branch = Branch.Cavalry,  Name = "霜牙狼骑",   Cost = 88, Wage = 5, Hp = 62, Speed = 241, Reach = 25.0f, Damage = 19, Interval = 1.80f, Tier = 4, Origin = FactionId.Bandit, Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.LiangRider,   Branch = Branch.Cavalry,  Name = "圣冠铁甲骑", Cost = 96, Wage = 6, Hp = 86, Speed = 203, Reach = 3.10f, Damage = 25, Interval = 1.12f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Halberd,      Branch = Branch.Infantry, Name = "帝国戟卫",   Cost = 42, Wage = 2, Hp = 54, Speed = 104, Reach = 2.70f, Damage = 15, Interval = 1.05f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.PalaceGuard,  Branch = Branch.Infantry, Name = "圣冠王城卫", Cost = 84, Wage = 5, Hp = 88, Speed = 94,  Reach = 2.80f, Damage = 22, Interval = 1.08f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Armor },
            new() { Kind = TroopKind.Axe,          Branch = Branch.Infantry, Name = "霜牙斧手",   Cost = 38, Wage = 2, Hp = 52, Speed = 119, Reach = 2.10f, Damage = 18, Interval = 1.09f, Tier = 2, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Danyang,      Branch = Branch.Infantry, Name = "绯岚大太刀", Cost = 66, Wage = 3, Hp = 68, Speed = 125, Reach = 2.20f, Damage = 22, Interval = 0.95f, Tier = 3, Origin = FactionId.Wu,     Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Shanyue,      Branch = Branch.Infantry, Name = "绯岚浪人",   Cost = 48, Wage = 2, Hp = 56, Speed = 150, Reach = 2.10f, Damage = 17, Interval = 0.82f, Tier = 2, Origin = FactionId.Wu,     Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Rattan,       Branch = Branch.Infantry, Name = "曜石圆盾手", Cost = 46, Wage = 3, Hp = 72, Speed = 118, Reach = 2.00f, Damage = 14, Interval = 0.83f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Qiang,        Branch = Branch.Cavalry,  Name = "荒原突骑",   Cost = 63, Wage = 4, Hp = 60, Speed = 243, Reach = 2.65f, Damage = 19, Interval = 0.95f, Tier = 3, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Ram,          Branch = Branch.Infantry, Name = "攻城冲车",   Cost = 98, Wage = 6, Hp = 104,Speed = 65,  Reach = 2.80f, Damage = 16, Interval = 1.80f, Tier = 4, Origin = FactionId.Wei,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.Ladder,       Branch = Branch.Infantry, Name = "云梯工兵",   Cost = 52, Wage = 3, Hp = 58, Speed = 92,  Reach = 2.00f, Damage = 10, Interval = 1.00f, Tier = 2, Origin = FactionId.Shu,    Heavy = false, Armor = ArmorTier.Hide },
            new() { Kind = TroopKind.Catapult,     Branch = Branch.Archer,   Name = "帝国投石机", Cost = 155,Wage = 9, Hp = 76, Speed = 58,  Reach = 46.0f, Damage = 42, Interval = 4.20f, Tier = 4, Origin = FactionId.Shu,    Heavy = true,  Armor = ArmorTier.Plates },
            new() { Kind = TroopKind.YellowGuard,  Branch = Branch.Infantry, Name = "霜牙狂战士", Cost = 54, Wage = 3, Hp = 68, Speed = 122, Reach = 2.10f, Damage = 23, Interval = 1.05f, Tier = 3, Origin = FactionId.Bandit, Heavy = false, Armor = ArmorTier.Hide },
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
            new() { From = TroopKind.Guard,        To = TroopKind.Sentinel,     Points = 5, Trait = "精锐重甲，生命 86" },
            new() { From = TroopKind.Runner,       To = TroopKind.Vanguard,     Points = 5, Trait = "疾行，连续出手" },
            new() { From = TroopKind.Cataphract,   To = TroopKind.Tiger,        Points = 7, Trait = "重装精骑，生命 80" },
            new() { From = TroopKind.Sharpshooter, To = TroopKind.Ranger,       Points = 6, Trait = "射程 31，间隔更短" },
            new() { From = TroopKind.Archer, To = TroopKind.Crossbow, Points = 2, Trait = "弩矢直射" },
            new() { From = TroopKind.Crossbow, To = TroopKind.HeavyCrossbow, Points = 5, Trait = "重甲强弩" },
            new() { From = TroopKind.HeavyCrossbow, To = TroopKind.SiegeBow, Points = 8, Trait = "远射攻坚" },
            new() { From = TroopKind.Crossbow, To = TroopKind.VanguardBow, Points = 4, Trait = "轻装快弩" },
            new() { From = TroopKind.Scout, To = TroopKind.HorseArcher, Points = 4, Trait = "骑马射击" },
            new() { From = TroopKind.HorseArcher, To = TroopKind.WhiteHorse, Points = 6, Trait = "白马驰射" },
            new() { From = TroopKind.HorseArcher, To = TroopKind.WolfRider, Points = 6, Trait = "披甲骑射" },
            new() { From = TroopKind.Lancer, To = TroopKind.LiangRider, Points = 7, Trait = "重甲长枪" },
            new() { From = TroopKind.Infantry, To = TroopKind.Halberd, Points = 3, Trait = "长戟迎敌" },
            new() { From = TroopKind.Halberd, To = TroopKind.PalaceGuard, Points = 6, Trait = "重甲持戟" },
            new() { From = TroopKind.Infantry, To = TroopKind.Axe, Points = 2, Trait = "近身斧击" },
            new() { From = TroopKind.Axe, To = TroopKind.Danyang, Points = 5, Trait = "披甲战斧" },
            new() { From = TroopKind.Runner, To = TroopKind.Shanyue, Points = 3, Trait = "轻装持斧" },
            new() { From = TroopKind.Guard, To = TroopKind.Rattan, Points = 3, Trait = "持盾近战" },
            new() { From = TroopKind.Guard, To = TroopKind.Ram, Points = 6, Trait = "外营夺旗人数额外 +3" },
            new() { From = TroopKind.Runner, To = TroopKind.Ladder, Points = 3, Trait = "外营夺旗人数额外 +2" },
            new() { From = TroopKind.SiegeBow, To = TroopKind.Catapult, Points = 8, Trait = "抛射石弹，范围伤害" },
            new() { From = TroopKind.Axe, To = TroopKind.YellowGuard, Points = 3, Trait = "重斧猛攻" },
            new() { From = TroopKind.Cavalry, To = TroopKind.Qiang, Points = 4, Trait = "轻装矛骑" },
        };

        public static readonly WareDef[] Wares =
        {
            new() { Kind = GoodKind.Silk, Name = "绯岚丝绸", Weight = 1, BasePrice = 58,  Sources = new[] { "crimsonvale", "tidewatch", "silkmist" } },
            new() { Kind = GoodKind.Tea,  Name = "岚谷名茶", Weight = 1, BasePrice = 42,  Sources = new[] { "teaslope", "pinehollow", "stonegate" } },
            new() { Kind = GoodKind.Salt, Name = "东海海盐", Weight = 2, BasePrice = 74,  Sources = new[] { "saltmarsh", "ironhaven", "tidewatch" } },
            new() { Kind = GoodKind.Iron, Name = "曜石精铁", Weight = 3, BasePrice = 105, Sources = new[] { "obsidian", "crownhold", "emberwell" } },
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

        public static string FormationName(FormationShape s) => s switch
        {
            FormationShape.Line => "横阵",
            FormationShape.Wedge => "锥阵",
            FormationShape.Box => "方阵",
            FormationShape.Loose => "散阵",
            _ => "横阵"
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

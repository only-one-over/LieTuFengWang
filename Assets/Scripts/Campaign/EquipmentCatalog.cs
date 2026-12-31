using System;
using UnityEngine;

namespace RiverMarch.Campaign
{
    /// <summary>
    /// Shared tier enum for weapons, shields, armors, mounts, and future consumable/crafting items.
    /// Troops may only equip T1..T5 according to their PersonTier; Special is reserved for heroes/named generals.
    /// </summary>
    public enum ItemTier
    {
        T1 = 1,
        T2 = 2,
        T3 = 3,
        T4 = 4,
        T5 = 5,
        Special = 6
    }

    /// <summary>
    /// Person quality tier. P1..P3 are regular/custom troops; Special is the player & future unique generals.
    /// </summary>
    public enum PersonTier
    {
        P1 = 1,
        P2 = 2,
        P3 = 3,
        Special = 4
    }

    /// <summary>
    /// Auto-derived tactical class from equipped weapon + shield + mount.
    /// </summary>
    public enum TacticalRole
    {
        Frontline = 0,       // 盾步
        AntiCavalry = 1,     // 长杆
        ShockInfantry = 2,   // 突击步
        ShockCavalry = 3,    // 冲阵骑
        SkirmishCavalry = 4, // 游击骑射
        Ranged = 5,          // 远程
        Siege = 6            // 攻城
    }

    public enum WeaponArchetype
    {
        Unarmed = 0,
        Sword = 1,
        Greatsword = 2,
        Dagger = 3,
        Spear = 4,
        Axe = 5,
        Bow = 6,
        Crossbow = 7,
        Siege = 8
    }

    public sealed class PersonTierDef
    {
        public PersonTier Tier;
        public string Name;
        public ItemTier MaxEquipTier;
        public float BaseHp;
        public float BaseDamage;
        public float BaseDefense;
        public float BaseSpeedMult;
        public float CarryCapacity;
        public int BaseCost;
        public int BaseWage;
    }

    public sealed class EquipWeaponDef
    {
        public string Id;
        public string Name;
        public ItemTier Tier;
        public WeaponArchetype Archetype;
        public float Damage;
        public float Reach;
        public float Range;
        public float Interval;
        public float Weight;
        public int Cost;
        public int Wage;
        public int VisualWeaponIndex; // maps to ModularHeroAppearance.weapons (0..6)
        public bool TwoHanded;
    }

    public sealed class EquipShieldDef
    {
        public string Id;
        public string Name;
        public ItemTier Tier;
        public float HpBonus;
        public float Defense;
        public float Weight;
        public int Cost;
        public int Wage;
        public int VisualShieldIndex; // 0 = none, 1..2 = ModularHeroAppearance.shields
    }

    public sealed class EquipArmorDef
    {
        public string Id;
        public string Name;
        public ItemTier Tier;
        public ArmorTier MaterialTier;
        public float HpBonus;
        public float Defense;
        public float Weight;
        public bool Heavy;
        public int Cost;
        public int Wage;
        public int HelmetVisual;
        public int TorsoVisual;
        public int ShoulderVisual;
        public int LegVisual;
    }

    public sealed class EquipMountDef
    {
        public string Id;
        public string Name;
        public ItemTier Tier;
        public float HpBonus;
        public float SpeedMult;
        public float ChargeMass;
        public float Defense;
        public float Weight;
        public int Cost;
        public int Wage;
        public bool IsMounted;

        // Visual metadata (all default safely for backward compatibility)
        public bool UseSyntyModel;
        public int CoatIndex;          // Synty: 0..9 (Horse_01..10); PolyArt: 0=Tex1, 1=Tex2, 2=Chitu
        public bool HasHorn;           // Unicorn horn socket
        public bool HasWings;          // Pegasus wings socket
        public int DefaultHorseArmor;  // 0..5 index into EquipmentCatalog.HorseArmors
        public Color CoatTint = Color.white;
    }

    public sealed class HorseArmorDef
    {
        public int TierIndex;          // 0..5
        public string Id;
        public string Name;
        public ItemTier Tier;
        public float HpBonus;
        public float Defense;
        public float SpeedMult;
        public float ChargeMass;
        public int Cost;
        public int Wage;
        public float Metallic;
        public float Smoothness;
        public Color BardingTint = Color.white;
    }

    public readonly struct OfficialUnitRecipe
    {
        public readonly PersonTier Tier;
        public readonly string WeaponId;
        public readonly string ShieldId;
        public readonly string ArmorId;
        public readonly string MountId;

        public OfficialUnitRecipe(PersonTier tier, string weaponId, string shieldId, string armorId, string mountId)
        {
            Tier = tier;
            WeaponId = weaponId;
            ShieldId = shieldId;
            ArmorId = armorId;
            MountId = mountId;
        }
    }

    public struct UnitStatBreakdown
    {
        public PersonTier PersonTier;
        public TacticalRole Role;
        public Branch Branch;
        public ArmorTier ArmorTier;
        public bool Heavy;
        public bool Mounted;

        // Person vs Equipment breakdown for transparent UI display
        public float PersonHp;
        public float EquipHp;
        public float FinalHp;

        public float PersonDamage;
        public float EquipDamage;
        public float FinalDamage;

        public float PersonDefense;
        public float EquipDefense;
        public float FinalDefense;

        public float TotalWeight;
        public float CarryCapacity;
        public float SpeedPenaltyPct; // 0..28%
        public float FinalSpeedMult;
        public float FinalRange;
        public float Reach;
        public float ChargeMass;

        public int Cost;
        public int Wage;
    }

    public static class EquipmentCatalog
    {
        public static ItemTier MaxEquipTierFor(PersonTier tier) => tier switch
        {
            PersonTier.P1 => ItemTier.T3,
            PersonTier.P2 => ItemTier.T4,
            PersonTier.P3 => ItemTier.T5,
            _ => ItemTier.Special
        };

        public static string TierLabel(ItemTier tier) => tier switch
        {
            ItemTier.T1 => "一阶",
            ItemTier.T2 => "二阶",
            ItemTier.T3 => "三阶",
            ItemTier.T4 => "四阶",
            ItemTier.T5 => "五阶",
            _ => "特阶"
        };

        public static string TierHex(ItemTier tier) => tier switch
        {
            ItemTier.T1 => "#C8C2B8",
            ItemTier.T2 => "#7AC88B",
            ItemTier.T3 => "#66A8E8",
            ItemTier.T4 => "#C996E8",
            ItemTier.T5 => "#F5C256",
            _ => "#F0604A"
        };

        public static string PersonTierLabel(PersonTier tier) => tier switch
        {
            PersonTier.P1 => "一阶兵 · 可穿1-3阶",
            PersonTier.P2 => "二阶兵 · 可穿1-4阶",
            PersonTier.P3 => "三阶兵 · 可穿1-5阶",
            _ => "特阶 · 玩家/名将"
        };

        public static string PersonTierShort(PersonTier tier) => tier switch
        {
            PersonTier.P1 => "一阶兵",
            PersonTier.P2 => "二阶兵",
            PersonTier.P3 => "三阶兵",
            _ => "特阶"
        };

        public static string RoleLabel(TacticalRole role) => role switch
        {
            TacticalRole.Frontline => "盾步",
            TacticalRole.AntiCavalry => "长杆·反骑",
            TacticalRole.ShockInfantry => "突击步",
            TacticalRole.ShockCavalry => "冲阵骑",
            TacticalRole.SkirmishCavalry => "游击骑射",
            TacticalRole.Ranged => "远程",
            _ => "攻城"
        };

        public static readonly PersonTierDef[] PersonTiers =
        {
            new() { Tier = PersonTier.P1, Name = "一阶兵", MaxEquipTier = ItemTier.T3, BaseHp = 58f, BaseDamage = 7f,  BaseDefense = 4f,  BaseSpeedMult = 0.98f, CarryCapacity = 16f, BaseCost = 20, BaseWage = 1 },
            new() { Tier = PersonTier.P2, Name = "二阶兵", MaxEquipTier = ItemTier.T4, BaseHp = 80f, BaseDamage = 11f, BaseDefense = 8f,  BaseSpeedMult = 1.03f, CarryCapacity = 22f, BaseCost = 36, BaseWage = 2 },
            new() { Tier = PersonTier.P3, Name = "三阶兵", MaxEquipTier = ItemTier.T5, BaseHp = 104f, BaseDamage = 16f, BaseDefense = 13f, BaseSpeedMult = 1.08f, CarryCapacity = 28f, BaseCost = 58, BaseWage = 3 },
            new() { Tier = PersonTier.Special, Name = "特阶·主将", MaxEquipTier = ItemTier.Special, BaseHp = 155f, BaseDamage = 24f, BaseDefense = 20f, BaseSpeedMult = 1.14f, CarryCapacity = 38f, BaseCost = 0, BaseWage = 0 },
        };

        public static readonly EquipWeaponDef[] Weapons =
        {
            // Multi-civ swords (1H, shield compatible)
            new() { Id = "sword_t1", Name = "王国铁剑",     Tier = ItemTier.T1, Archetype = WeaponArchetype.Sword, Damage = 9f,  Reach = 2.0f, Range = 2.2f, Interval = 0.85f, Weight = 2.5f, Cost = 10, Wage = 0, VisualWeaponIndex = 1 },
            new() { Id = "sword_t2", Name = "帝国短剑",     Tier = ItemTier.T2, Archetype = WeaponArchetype.Sword, Damage = 13f, Reach = 2.1f, Range = 2.2f, Interval = 0.82f, Weight = 2.8f, Cost = 22, Wage = 1, VisualWeaponIndex = 21 },
            new() { Id = "sword_t3", Name = "百炼阔剑",     Tier = ItemTier.T3, Archetype = WeaponArchetype.Sword, Damage = 17f, Reach = 2.15f, Range = 2.3f, Interval = 0.78f, Weight = 3.0f, Cost = 38, Wage = 1, VisualWeaponIndex = 8 },
            new() { Id = "sword_t4", Name = "王国骑士剑",   Tier = ItemTier.T4, Archetype = WeaponArchetype.Sword, Damage = 22f, Reach = 2.2f, Range = 2.4f, Interval = 0.76f, Weight = 3.2f, Cost = 60, Wage = 2, VisualWeaponIndex = 9 },
            new() { Id = "sword_t5", Name = "古王圣剑",     Tier = ItemTier.T5, Archetype = WeaponArchetype.Sword, Damage = 27f, Reach = 2.25f, Range = 2.4f, Interval = 0.72f, Weight = 3.4f, Cost = 92, Wage = 2, VisualWeaponIndex = 10 },
            new() { Id = "sword_sp", Name = "古战神刃",     Tier = ItemTier.Special, Archetype = WeaponArchetype.Sword, Damage = 36f, Reach = 2.35f, Range = 2.5f, Interval = 0.68f, Weight = 2.6f, Cost = 260, Wage = 4, VisualWeaponIndex = 26 },

            // Greatswords / Eastern blades / Special boss blades
            new() { Id = "blade_t1", Name = "铁刃重剑",     Tier = ItemTier.T1, Archetype = WeaponArchetype.Greatsword, Damage = 12f, Reach = 2.35f, Range = 2.4f, Interval = 1.05f, Weight = 4.5f, Cost = 14, Wage = 0, VisualWeaponIndex = 2, TwoHanded = true },
            new() { Id = "blade_t2", Name = "破阵大剑",     Tier = ItemTier.T2, Archetype = WeaponArchetype.Greatsword, Damage = 17f, Reach = 2.45f, Range = 2.5f, Interval = 1.02f, Weight = 5.0f, Cost = 28, Wage = 1, VisualWeaponIndex = 2, TwoHanded = true },
            new() { Id = "blade_t3", Name = "东境野太刀",   Tier = ItemTier.T3, Archetype = WeaponArchetype.Greatsword, Damage = 22f, Reach = 2.55f, Range = 2.6f, Interval = 0.98f, Weight = 5.5f, Cost = 46, Wage = 1, VisualWeaponIndex = 11, TwoHanded = true },
            new() { Id = "blade_t4", Name = "朱漆大薙刀",   Tier = ItemTier.T4, Archetype = WeaponArchetype.Spear     , Damage = 28f, Reach = 2.60f, Range = 2.7f, Interval = 0.95f, Weight = 6.0f, Cost = 72, Wage = 2, VisualWeaponIndex = 13, TwoHanded = true },
            new() { Id = "blade_t5", Name = "青龙薙刀",     Tier = ItemTier.T5, Archetype = WeaponArchetype.Spear     , Damage = 34f, Reach = 2.65f, Range = 2.8f, Interval = 0.92f, Weight = 6.4f, Cost = 110, Wage = 3, VisualWeaponIndex = 12, TwoHanded = true },
            new() { Id = "blade_sp", Name = "弑神巨刃",     Tier = ItemTier.Special, Archetype = WeaponArchetype.Greatsword, Damage = 44f, Reach = 2.85f, Range = 2.9f, Interval = 0.88f, Weight = 5.8f, Cost = 320, Wage = 5, VisualWeaponIndex = 27, TwoHanded = true },

            // Spears / Halberds / Ancient Empire & Eastern polearms
            new() { Id = "spear_t1", Name = "木杆铁矛",     Tier = ItemTier.T1, Archetype = WeaponArchetype.Spear, Damage = 10f, Reach = 2.85f, Range = 2.8f, Interval = 0.98f, Weight = 3.6f, Cost = 11, Wage = 0, VisualWeaponIndex = 4, TwoHanded = true },
            new() { Id = "spear_t2", Name = "帝国长矛",     Tier = ItemTier.T2, Archetype = WeaponArchetype.Spear, Damage = 14f, Reach = 2.95f, Range = 2.9f, Interval = 0.95f, Weight = 4.0f, Cost = 24, Wage = 1, VisualWeaponIndex = 22, TwoHanded = true },
            new() { Id = "spear_t3", Name = "玄铁长枪",     Tier = ItemTier.T3, Archetype = WeaponArchetype.Spear, Damage = 19f, Reach = 3.05f, Range = 3.0f, Interval = 0.92f, Weight = 4.6f, Cost = 42, Wage = 1, VisualWeaponIndex = 15, TwoHanded = true },
            new() { Id = "spear_t4", Name = "十文字画戟",   Tier = ItemTier.T4, Archetype = WeaponArchetype.Spear, Damage = 25f, Reach = 3.15f, Range = 3.1f, Interval = 0.90f, Weight = 5.2f, Cost = 68, Wage = 2, VisualWeaponIndex = 14, TwoHanded = true },
            new() { Id = "spear_t5", Name = "龙胆重矛",     Tier = ItemTier.T5, Archetype = WeaponArchetype.Spear, Damage = 31f, Reach = 3.25f, Range = 3.2f, Interval = 0.86f, Weight = 5.4f, Cost = 105, Wage = 3, VisualWeaponIndex = 16, TwoHanded = true },
            new() { Id = "spear_sp", Name = "魔神重戟",     Tier = ItemTier.Special, Archetype = WeaponArchetype.Spear, Damage = 41f, Reach = 3.40f, Range = 3.4f, Interval = 0.84f, Weight = 5.0f, Cost = 340, Wage = 5, VisualWeaponIndex = 28, TwoHanded = true },

            // Axes & Nordic hammers
            new() { Id = "axe_t1", Name = "单手战斧",       Tier = ItemTier.T1, Archetype = WeaponArchetype.Axe, Damage = 11f, Reach = 2.0f, Range = 2.2f, Interval = 0.98f, Weight = 3.2f, Cost = 10, Wage = 0, VisualWeaponIndex = 23 },
            new() { Id = "axe_t2", Name = "长柄战斧",       Tier = ItemTier.T2, Archetype = WeaponArchetype.Axe, Damage = 15f, Reach = 2.1f, Range = 2.2f, Interval = 0.95f, Weight = 3.6f, Cost = 24, Wage = 1, VisualWeaponIndex = 5, TwoHanded = true },
            new() { Id = "axe_t3", Name = "开山重斧",       Tier = ItemTier.T3, Archetype = WeaponArchetype.Axe, Damage = 20f, Reach = 2.15f, Range = 2.3f, Interval = 0.92f, Weight = 4.2f, Cost = 42, Wage = 1, VisualWeaponIndex = 17, TwoHanded = true },
            new() { Id = "axe_t4", Name = "维京狂战巨斧",   Tier = ItemTier.T4, Archetype = WeaponArchetype.Axe, Damage = 26f, Reach = 2.2f, Range = 2.3f, Interval = 0.90f, Weight = 4.8f, Cost = 66, Wage = 2, VisualWeaponIndex = 24, TwoHanded = true },
            new() { Id = "axe_t5", Name = "北境碎甲战锤",   Tier = ItemTier.T5, Archetype = WeaponArchetype.Axe, Damage = 32f, Reach = 2.25f, Range = 2.4f, Interval = 0.88f, Weight = 5.2f, Cost = 98, Wage = 2, VisualWeaponIndex = 25, TwoHanded = true },

            // Real Bows & Crossbows (PolygonFantasyKingdom)
            new() { Id = "bow_t1",  Name = "桑木短弓",    Tier = ItemTier.T1, Archetype = WeaponArchetype.Bow, Damage = 8f,  Reach = 24f, Range = 24f, Interval = 1.55f, Weight = 1.6f, Cost = 12, Wage = 0, VisualWeaponIndex = 19, TwoHanded = true },
            new() { Id = "bow_t2",  Name = "筋角战弓",    Tier = ItemTier.T2, Archetype = WeaponArchetype.Bow, Damage = 12f, Reach = 28f, Range = 28f, Interval = 1.48f, Weight = 1.9f, Cost = 26, Wage = 1, VisualWeaponIndex = 19, TwoHanded = true },
            new() { Id = "bow_t3",  Name = "白马长弓",    Tier = ItemTier.T3, Archetype = WeaponArchetype.Bow, Damage = 16f, Reach = 33f, Range = 33f, Interval = 1.40f, Weight = 2.2f, Cost = 44, Wage = 1, VisualWeaponIndex = 19, TwoHanded = true },
            new() { Id = "xbow_t3", Name = "精铁强弩",    Tier = ItemTier.T3, Archetype = WeaponArchetype.Crossbow, Damage = 20f, Reach = 30f, Range = 30f, Interval = 1.95f, Weight = 4.2f, Cost = 48, Wage = 2, VisualWeaponIndex = 20, TwoHanded = true },
            new() { Id = "bow_t4",  Name = "彤弓神射",    Tier = ItemTier.T4, Archetype = WeaponArchetype.Bow, Damage = 21f, Reach = 36f, Range = 36f, Interval = 1.32f, Weight = 2.5f, Cost = 70, Wage = 2, VisualWeaponIndex = 19, TwoHanded = true },
            new() { Id = "xbow_t5", Name = "元戎连弩",    Tier = ItemTier.T5, Archetype = WeaponArchetype.Crossbow, Damage = 28f, Reach = 38f, Range = 38f, Interval = 1.55f, Weight = 4.8f, Cost = 108, Wage = 3, VisualWeaponIndex = 20, TwoHanded = true },
            new() { Id = "bow_sp",  Name = "李广落日弓",  Tier = ItemTier.Special, Archetype = WeaponArchetype.Bow, Damage = 34f, Reach = 42f, Range = 42f, Interval = 1.18f, Weight = 2.0f, Cost = 300, Wage = 4, VisualWeaponIndex = 19, TwoHanded = true },
        };

        public static readonly EquipShieldDef[] Shields =
        {
            new() { Id = "none",      Name = "无盾",       Tier = ItemTier.T1, HpBonus = 0f,  Defense = 0f,  Weight = 0f,  Cost = 0,  Wage = 0, VisualShieldIndex = 0 },
            new() { Id = "shield_t1", Name = "北境圆木盾", Tier = ItemTier.T1, HpBonus = 10f, Defense = 5f,  Weight = 2.2f, Cost = 8,  Wage = 0, VisualShieldIndex = 8 },
            new() { Id = "shield_t2", Name = "王国鸢盾",   Tier = ItemTier.T2, HpBonus = 18f, Defense = 10f, Weight = 3.2f, Cost = 18, Wage = 0, VisualShieldIndex = 1 },
            new() { Id = "shield_t3", Name = "帝国圆盾",   Tier = ItemTier.T3, HpBonus = 28f, Defense = 16f, Weight = 4.5f, Cost = 32, Wage = 1, VisualShieldIndex = 7 },
            new() { Id = "shield_t4", Name = "铁缘长盾",   Tier = ItemTier.T4, HpBonus = 40f, Defense = 22f, Weight = 5.6f, Cost = 54, Wage = 1, VisualShieldIndex = 2 },
            new() { Id = "shield_t5", Name = "玄铁御盾",   Tier = ItemTier.T5, HpBonus = 54f, Defense = 30f, Weight = 6.8f, Cost = 82, Wage = 2, VisualShieldIndex = 5 },
            new() { Id = "shield_sp", Name = "盘龙金盾",   Tier = ItemTier.Special, HpBonus = 72f, Defense = 38f, Weight = 4.8f, Cost = 240, Wage = 3, VisualShieldIndex = 6 },
        };

        public static readonly EquipArmorDef[] Armors =
        {
            new() { Id = "armor_t1", Name = "粗麻布甲",   Tier = ItemTier.T1, MaterialTier = ArmorTier.Cloth,  HpBonus = 8f,  Defense = 4f,  Weight = 2.5f, Heavy = false, Cost = 8,  Wage = 0, HelmetVisual = 0, TorsoVisual = 0, ShoulderVisual = 0, LegVisual = 0 },
            new() { Id = "armor_t2", Name = "鞣皮轻铠",   Tier = ItemTier.T2, MaterialTier = ArmorTier.Hide,   HpBonus = 22f, Defense = 12f, Weight = 5.5f, Heavy = false, Cost = 20, Wage = 0, HelmetVisual = 1, TorsoVisual = 2, ShoulderVisual = 0, LegVisual = 0 },
            new() { Id = "armor_t3", Name = "玄铁札甲",   Tier = ItemTier.T3, MaterialTier = ArmorTier.Plates, HpBonus = 40f, Defense = 22f, Weight = 10.0f, Heavy = true,  Cost = 40, Wage = 1, HelmetVisual = 1, TorsoVisual = 2, ShoulderVisual = 1, LegVisual = 1 },
            new() { Id = "armor_t4", Name = "明光鳞甲",   Tier = ItemTier.T4, MaterialTier = ArmorTier.Plates, HpBonus = 62f, Defense = 34f, Weight = 13.8f, Heavy = true,  Cost = 68, Wage = 2, HelmetVisual = 2, TorsoVisual = 3, ShoulderVisual = 2, LegVisual = 1 },
            new() { Id = "armor_t5", Name = "御制重铠",   Tier = ItemTier.T5, MaterialTier = ArmorTier.Armor,  HpBonus = 88f, Defense = 48f, Weight = 17.5f, Heavy = true,  Cost = 108, Wage = 3, HelmetVisual = 3, TorsoVisual = 4, ShoulderVisual = 3, LegVisual = 2 },
            new() { Id = "armor_sp", Name = "龙鳞宝甲",   Tier = ItemTier.Special, MaterialTier = ArmorTier.Armor, HpBonus = 120f, Defense = 62f, Weight = 11.5f, Heavy = true, Cost = 340, Wage = 5, HelmetVisual = 4, TorsoVisual = 5, ShoulderVisual = 4, LegVisual = 2 },
        };

        public static readonly HorseArmorDef[] HorseArmors =
        {
            new() { TierIndex = 0, Id = "barding_0", Name = "无马甲",   Tier = ItemTier.T1, HpBonus = 0f,  Defense = 0f,  SpeedMult = 1.00f, ChargeMass = 0.00f, Cost = 0,   Wage = 0, Metallic = 0.00f, Smoothness = 0.14f, BardingTint = Color.white },
            new() { TierIndex = 1, Id = "barding_1", Name = "皮革鞍具", Tier = ItemTier.T1, HpBonus = 10f, Defense = 4f,  SpeedMult = 0.99f, ChargeMass = 0.15f, Cost = 12,  Wage = 0, Metallic = 0.05f, Smoothness = 0.18f, BardingTint = new Color(0.95f, 0.85f, 0.72f, 1f) },
            new() { TierIndex = 2, Id = "barding_2", Name = "铁片半甲", Tier = ItemTier.T2, HpBonus = 22f, Defense = 10f, SpeedMult = 0.97f, ChargeMass = 0.35f, Cost = 28,  Wage = 1, Metallic = 0.22f, Smoothness = 0.28f, BardingTint = new Color(0.84f, 0.88f, 0.94f, 1f) },
            new() { TierIndex = 3, Id = "barding_3", Name = "锁链战甲", Tier = ItemTier.T3, HpBonus = 36f, Defense = 18f, SpeedMult = 0.95f, ChargeMass = 0.55f, Cost = 50,  Wage = 1, Metallic = 0.34f, Smoothness = 0.34f, BardingTint = new Color(0.76f, 0.81f, 0.90f, 1f) },
            new() { TierIndex = 4, Id = "barding_4", Name = "明光具装", Tier = ItemTier.T4, HpBonus = 52f, Defense = 26f, SpeedMult = 0.92f, ChargeMass = 0.80f, Cost = 82,  Wage = 2, Metallic = 0.48f, Smoothness = 0.42f, BardingTint = new Color(0.90f, 0.93f, 0.98f, 1f) },
            new() { TierIndex = 5, Id = "barding_5", Name = "王室金甲", Tier = ItemTier.T5, HpBonus = 70f, Defense = 36f, SpeedMult = 0.90f, ChargeMass = 1.05f, Cost = 128, Wage = 3, Metallic = 0.58f, Smoothness = 0.48f, BardingTint = new Color(1.00f, 0.91f, 0.68f, 1f) },
        };

        // 16 entries (none + 15 style-matched low-poly mounts). Existing IDs none / mount_t1..t5 / mount_sp preserved.
        public static readonly EquipMountDef[] Mounts =
        {
            new() { Id = "none",      Name = "步战（无坐骑）", Tier = ItemTier.T1,      HpBonus = 0f,  SpeedMult = 1.00f, ChargeMass = 1.00f, Defense = 0f,  Weight = 0f, Cost = 0,   Wage = 0, IsMounted = false, UseSyntyModel = false, CoatIndex = 0, DefaultHorseArmor = 0, CoatTint = Color.white },
            // T1 (2) — SyntyHorse low-poly bare mounts
            new() { Id = "mount_t1",  Name = "驽马（黄骠）",   Tier = ItemTier.T1,      HpBonus = 12f, SpeedMult = 1.18f, ChargeMass = 1.30f, Defense = 2f,  Weight = 0f, Cost = 24,  Wage = 1, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 0, DefaultHorseArmor = 0, CoatTint = Color.white },
            new() { Id = "mount_t1b", Name = "挽马（栗褐）",   Tier = ItemTier.T1,      HpBonus = 18f, SpeedMult = 1.14f, ChargeMass = 1.40f, Defense = 4f,  Weight = 0f, Cost = 28,  Wage = 1, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 1, DefaultHorseArmor = 1, CoatTint = Color.white },
            // T2 (2)
            new() { Id = "mount_t2",  Name = "军马（深骝）",   Tier = ItemTier.T2,      HpBonus = 24f, SpeedMult = 1.26f, ChargeMass = 1.60f, Defense = 5f,  Weight = 0f, Cost = 44,  Wage = 1, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 2, DefaultHorseArmor = 1, CoatTint = Color.white },
            new() { Id = "mount_t2b", Name = "部族战驹",       Tier = ItemTier.T2,      HpBonus = 26f, SpeedMult = 1.29f, ChargeMass = 1.65f, Defense = 6f,  Weight = 0f, Cost = 48,  Wage = 1, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 6, DefaultHorseArmor = 1, CoatTint = Color.white },
            // T3 (3)
            new() { Id = "mount_t3",  Name = "北地骏马（灰）", Tier = ItemTier.T3,      HpBonus = 38f, SpeedMult = 1.34f, ChargeMass = 1.90f, Defense = 10f, Weight = 0f, Cost = 68,  Wage = 2, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 4, DefaultHorseArmor = 2, CoatTint = Color.white },
            new() { Id = "mount_t3b", Name = "乌骓轻甲马",     Tier = ItemTier.T3,      HpBonus = 44f, SpeedMult = 1.32f, ChargeMass = 2.05f, Defense = 13f, Weight = 0f, Cost = 76,  Wage = 2, IsMounted = true,  UseSyntyModel = false, CoatIndex = 1, DefaultHorseArmor = 3, CoatTint = new Color(0.28f, 0.30f, 0.36f, 1f) },
            new() { Id = "mount_t3c", Name = "荒原斑驳驹",     Tier = ItemTier.T3,      HpBonus = 34f, SpeedMult = 1.38f, ChargeMass = 1.85f, Defense = 8f,  Weight = 0f, Cost = 72,  Wage = 2, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 8, DefaultHorseArmor = 2, CoatTint = Color.white },
            // T4 (3)
            new() { Id = "mount_t4",  Name = "西凉披甲战马",   Tier = ItemTier.T4,      HpBonus = 54f, SpeedMult = 1.38f, ChargeMass = 2.30f, Defense = 16f, Weight = 0f, Cost = 98,  Wage = 3, IsMounted = true,  UseSyntyModel = false, CoatIndex = 0, DefaultHorseArmor = 4, CoatTint = new Color(0.70f, 0.50f, 0.34f, 1f) },
            new() { Id = "mount_t4b", Name = "圣冠白马",       Tier = ItemTier.T4,      HpBonus = 50f, SpeedMult = 1.44f, ChargeMass = 2.15f, Defense = 14f, Weight = 0f, Cost = 104, Wage = 3, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 3, DefaultHorseArmor = 2, CoatTint = Color.white },
            new() { Id = "mount_t4c", Name = "霜牙雪骢",       Tier = ItemTier.T4,      HpBonus = 58f, SpeedMult = 1.36f, ChargeMass = 2.40f, Defense = 18f, Weight = 0f, Cost = 108, Wage = 3, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 9, DefaultHorseArmor = 3, CoatTint = Color.white },
            // T5 (2)
            new() { Id = "mount_t5",  Name = "大宛具装名马",   Tier = ItemTier.T5,      HpBonus = 72f, SpeedMult = 1.46f, ChargeMass = 2.70f, Defense = 22f, Weight = 0f, Cost = 140, Wage = 4, IsMounted = true,  UseSyntyModel = false, CoatIndex = 1, DefaultHorseArmor = 5, CoatTint = new Color(0.94f, 0.78f, 0.44f, 1f) },
            new() { Id = "mount_t5b", Name = "暗夜铁蹄",       Tier = ItemTier.T5,      HpBonus = 78f, SpeedMult = 1.43f, ChargeMass = 2.85f, Defense = 25f, Weight = 0f, Cost = 148, Wage = 4, IsMounted = true,  UseSyntyModel = true,  CoatIndex = 5, DefaultHorseArmor = 4, CoatTint = Color.white },
            // Special (3) — fantasy low-poly mounts with sleek unicorn horn / pegasus wings!
            new() { Id = "mount_sp",  Name = "赤兔绝影",       Tier = ItemTier.Special, HpBonus = 96f,  SpeedMult = 1.62f, ChargeMass = 3.20f, Defense = 28f, Weight = 0f, Cost = 380, Wage = 6, IsMounted = true, UseSyntyModel = false, CoatIndex = 2, HasHorn = true,  HasWings = false, DefaultHorseArmor = 5, CoatTint = new Color(0.88f, 0.24f, 0.18f, 1f) },
            new() { Id = "mount_sp2", Name = "圣冠天马",       Tier = ItemTier.Special, HpBonus = 88f,  SpeedMult = 1.70f, ChargeMass = 2.95f, Defense = 24f, Weight = 0f, Cost = 420, Wage = 6, IsMounted = true, UseSyntyModel = false, CoatIndex = 0, HasHorn = false, HasWings = true,  DefaultHorseArmor = 5, CoatTint = new Color(0.98f, 0.97f, 0.94f, 1f) },
            new() { Id = "mount_sp3", Name = "独角圣兽",       Tier = ItemTier.Special, HpBonus = 104f, SpeedMult = 1.58f, ChargeMass = 3.35f, Defense = 32f, Weight = 0f, Cost = 440, Wage = 7, IsMounted = true, UseSyntyModel = true,  CoatIndex = 7, HasHorn = true,  HasWings = false, DefaultHorseArmor = 5, CoatTint = Color.white },
        };

        public static PersonTierDef GetPersonTier(PersonTier tier)
        {
            for (int i = 0; i < PersonTiers.Length; i++)
                if (PersonTiers[i].Tier == tier) return PersonTiers[i];
            return PersonTiers[0];
        }

        public static EquipWeaponDef FindWeapon(string id, ItemTier maxTier = ItemTier.Special)
        {
            EquipWeaponDef best = Weapons[0];
            for (int i = 0; i < Weapons.Length; i++)
            {
                if (Weapons[i].Id == id && Weapons[i].Tier <= maxTier) return Weapons[i];
                if (Weapons[i].Tier <= maxTier && Weapons[i].Id == id) return Weapons[i];
            }
            for (int i = 0; i < Weapons.Length; i++)
            {
                if (Weapons[i].Id == id)
                {
                    // Fallback to highest allowed weapon of the same archetype
                    for (int j = Weapons.Length - 1; j >= 0; j--)
                        if (Weapons[j].Archetype == Weapons[i].Archetype && Weapons[j].Tier <= maxTier) return Weapons[j];
                }
            }
            return best;
        }

        public static EquipShieldDef FindShield(string id, ItemTier maxTier = ItemTier.Special)
        {
            for (int i = 0; i < Shields.Length; i++)
                if (Shields[i].Id == id && Shields[i].Tier <= maxTier) return Shields[i];
            for (int i = Shields.Length - 1; i >= 0; i--)
                if (Shields[i].Tier <= maxTier) return Shields[i];
            return Shields[0];
        }

        public static EquipArmorDef FindArmor(string id, ItemTier maxTier = ItemTier.Special)
        {
            for (int i = 0; i < Armors.Length; i++)
                if (Armors[i].Id == id && Armors[i].Tier <= maxTier) return Armors[i];
            for (int i = Armors.Length - 1; i >= 0; i--)
                if (Armors[i].Tier <= maxTier) return Armors[i];
            return Armors[0];
        }

        public static EquipMountDef FindMount(string id, ItemTier maxTier = ItemTier.Special)
        {
            for (int i = 0; i < Mounts.Length; i++)
                if (Mounts[i].Id == id && Mounts[i].Tier <= maxTier) return Mounts[i];
            for (int i = Mounts.Length - 1; i >= 0; i--)
                if (Mounts[i].Tier <= maxTier) return Mounts[i];
            return Mounts[0];
        }

        public static HorseArmorDef FindHorseArmor(int tierIndex, ItemTier maxTier = ItemTier.Special)
        {
            int idx = Mathf.Clamp(tierIndex, 0, HorseArmors.Length - 1);
            if (HorseArmors[idx].Tier <= maxTier) return HorseArmors[idx];
            for (int i = HorseArmors.Length - 1; i >= 0; i--)
                if (HorseArmors[i].Tier <= maxTier) return HorseArmors[i];
            return HorseArmors[0];
        }

        public static OfficialUnitRecipe GetOfficialRecipe(TroopKind kind) => kind switch
        {
            TroopKind.Infantry      => new(PersonTier.P1, "sword_t1", "shield_t1", "armor_t1", "none"),
            TroopKind.Cavalry       => new(PersonTier.P1, "sword_t2", "none",      "armor_t2", "mount_t1"),
            TroopKind.Archer        => new(PersonTier.P1, "bow_t1",   "none",      "armor_t1", "none"),
            TroopKind.Guard         => new(PersonTier.P2, "sword_t2", "shield_t3", "armor_t3", "none"),
            TroopKind.Runner        => new(PersonTier.P2, "sword_t2", "none",      "armor_t2", "none"),
            TroopKind.Cataphract    => new(PersonTier.P2, "blade_t3", "none",      "armor_t3", "mount_t3"),
            TroopKind.Sharpshooter  => new(PersonTier.P2, "bow_t2",   "none",      "armor_t2", "none"),
            TroopKind.Vanguard      => new(PersonTier.P3, "blade_t4", "none",      "armor_t4", "none"),
            TroopKind.Sentinel      => new(PersonTier.P3, "sword_t4", "shield_t4", "armor_t5", "none"),
            TroopKind.Tiger         => new(PersonTier.P3, "blade_t5", "none",      "armor_t5", "mount_t5"),
            TroopKind.Ranger        => new(PersonTier.P3, "bow_t4",   "none",      "armor_t2", "none"),
            TroopKind.Scout         => new(PersonTier.P2, "sword_t2", "none",      "armor_t2", "mount_t3"),
            TroopKind.Pikeman       => new(PersonTier.P2, "spear_t3", "none",      "armor_t3", "none"),
            TroopKind.Lancer        => new(PersonTier.P2, "spear_t3", "none",      "armor_t3", "mount_t2"),
            TroopKind.Longbow       => new(PersonTier.P2, "bow_t3",   "none",      "armor_t2", "none"),
            TroopKind.Crossbow      => new(PersonTier.P2, "xbow_t3",  "none",      "armor_t2", "none"),
            TroopKind.HeavyCrossbow => new(PersonTier.P3, "xbow_t5",  "none",      "armor_t4", "none"),
            TroopKind.SiegeBow      => new(PersonTier.P3, "xbow_t5",  "none",      "armor_t3", "none"),
            TroopKind.VanguardBow   => new(PersonTier.P2, "xbow_t3",  "none",      "armor_t2", "none"),
            TroopKind.HorseArcher   => new(PersonTier.P2, "bow_t2",   "none",      "armor_t2", "mount_t2"),
            TroopKind.WhiteHorse    => new(PersonTier.P3, "bow_t4",   "none",      "armor_t2", "mount_t5"),
            TroopKind.WolfRider     => new(PersonTier.P3, "bow_t3",   "none",      "armor_t4", "mount_t4"),
            TroopKind.LiangRider    => new(PersonTier.P3, "spear_t5", "none",      "armor_t5", "mount_t4"),
            TroopKind.Halberd       => new(PersonTier.P2, "spear_t4", "none",      "armor_t2", "none"),
            TroopKind.PalaceGuard   => new(PersonTier.P3, "spear_t4", "none",      "armor_t5", "none"),
            TroopKind.Axe           => new(PersonTier.P1, "axe_t2",   "none",      "armor_t2", "none"),
            TroopKind.Danyang       => new(PersonTier.P3, "blade_t3", "none",      "armor_t4", "none"),
            TroopKind.Shanyue       => new(PersonTier.P2, "axe_t3",   "none",      "armor_t2", "none"),
            TroopKind.Rattan        => new(PersonTier.P2, "sword_t2", "shield_t3", "armor_t2", "none"),
            TroopKind.Qiang         => new(PersonTier.P2, "spear_t3", "none",      "armor_t2", "mount_t3"),
            TroopKind.Ram           => new(PersonTier.P2, "axe_t3",   "shield_t4", "armor_t4", "none"),
            TroopKind.Ladder        => new(PersonTier.P1, "sword_t1", "shield_t2", "armor_t2", "none"),
            TroopKind.Catapult      => new(PersonTier.P3, "xbow_t5",  "none",      "armor_t4", "none"),
            TroopKind.YellowGuard   => new(PersonTier.P2, "axe_t3",   "none",      "armor_t2", "none"),
            _                       => new(PersonTier.P1, "sword_t1", "shield_t1", "armor_t1", "none"),
        };

        public static UnitStatBreakdown Compute(PersonTier pTier, string weaponId, string shieldId, string armorId, string mountId, int horseArmorTier = 0)
        {
            PersonTierDef p = GetPersonTier(pTier);
            ItemTier maxT = p.MaxEquipTier;
            EquipWeaponDef w = FindWeapon(weaponId, maxT);
            EquipShieldDef sh = w.TwoHanded ? Shields[0] : FindShield(shieldId, maxT);
            EquipArmorDef ar = FindArmor(armorId, maxT);
            EquipMountDef mt = FindMount(mountId, maxT);
            HorseArmorDef ha = mt.IsMounted ? FindHorseArmor(horseArmorTier, maxT) : HorseArmors[0];

            bool isRanged = w.Archetype is WeaponArchetype.Bow or WeaponArchetype.Crossbow;
            bool hasShield = !w.TwoHanded && sh.VisualShieldIndex > 0;
            bool mounted = mt.IsMounted;

            // Auto-derive tactical role from loadout
            TacticalRole role;
            if (w.Archetype == WeaponArchetype.Siege) role = TacticalRole.Siege;
            else if (mounted && isRanged) role = TacticalRole.SkirmishCavalry;
            else if (mounted) role = TacticalRole.ShockCavalry;
            else if (isRanged) role = TacticalRole.Ranged;
            else if (w.Archetype == WeaponArchetype.Spear) role = TacticalRole.AntiCavalry;
            else if (hasShield) role = TacticalRole.Frontline;
            else role = TacticalRole.ShockInfantry;

            Branch branch = mounted ? Branch.Cavalry : (isRanged ? Branch.Archer : Branch.Infantry);

            float totalWeight = w.Weight + sh.Weight + ar.Weight;
            float overload = Mathf.Max(0f, totalWeight - p.CarryCapacity * 0.55f);
            float maxPenalty = mounted ? 0.18f : 0.28f;
            float penaltyFrac = Mathf.Clamp(overload / Mathf.Max(8f, p.CarryCapacity) * 0.36f, 0f, maxPenalty);

            float equipHp = sh.HpBonus + ar.HpBonus + mt.HpBonus + ha.HpBonus;
            float equipDef = sh.Defense + ar.Defense + mt.Defense + ha.Defense;
            float speed = p.BaseSpeedMult * mt.SpeedMult * ha.SpeedMult * (1f - penaltyFrac);

            var total = new UnitStatBreakdown
            {
                PersonTier = pTier,
                Role = role,
                Branch = branch,
                ArmorTier = ar.MaterialTier,
                Heavy = ar.Heavy || totalWeight >= p.CarryCapacity * 0.80f,
                Mounted = mounted,

                PersonHp = p.BaseHp,
                EquipHp = equipHp,
                FinalHp = Mathf.Round(p.BaseHp + equipHp),

                PersonDamage = p.BaseDamage,
                EquipDamage = w.Damage,
                FinalDamage = Mathf.Round(p.BaseDamage + w.Damage),

                PersonDefense = p.BaseDefense,
                EquipDefense = equipDef,
                FinalDefense = Mathf.Round(p.BaseDefense + equipDef),

                TotalWeight = totalWeight,
                CarryCapacity = p.CarryCapacity,
                SpeedPenaltyPct = Mathf.Round(penaltyFrac * 100f),
                FinalSpeedMult = Mathf.Clamp(speed, 0.70f, 1.80f),
                FinalRange = w.Range,
                Reach = w.Reach,
                ChargeMass = mt.ChargeMass + ha.ChargeMass + totalWeight * 0.03f,

                Cost = p.BaseCost + w.Cost + sh.Cost + ar.Cost + mt.Cost + ha.Cost,
                Wage = p.BaseWage + w.Wage + sh.Wage + ar.Wage + mt.Wage + ha.Wage,
            };
            ApplyTroopBudget(ref total, w.Archetype, w.TwoHanded, mt, ha);
            return total;
        }

        // Equipment scores are also used for the hero. Convert only troop builds to
        // the same units as the authored roster. Mount mass already drives charge impact.
        internal const float BodyHealthShare = .72f;
        internal const float HorseHealthShare = .22f;
        internal const float ArmorDefenseShare = .42f;
        internal const float HorseDefenseShare = .10f;

        internal static float WeaponContribution(WeaponArchetype kind, float rating, bool twoHanded)
        {
            float factor = kind switch
            {
                WeaponArchetype.Bow => .54f,
                WeaponArchetype.Crossbow => .64f,
                WeaponArchetype.Spear => .60f,
                WeaponArchetype.Unarmed => .34f,
                _ => twoHanded ? .68f : .56f
            };
            return Mathf.Round(rating * factor);
        }

        internal static void ApplyTroopBudget(ref UnitStatBreakdown b, WeaponArchetype kind, bool twoHanded,
            EquipMountDef mount, HorseArmorDef barding)
        {
            if (b.PersonTier == PersonTier.Special) return;
            var person = GetPersonTier(b.PersonTier);
            float horseHp = mount.HpBonus + barding.HpBonus;
            float horseDef = mount.Defense + barding.Defense;
            if (kind is WeaponArchetype.Bow or WeaponArchetype.Crossbow)
                b.PersonHp = Mathf.Round(b.PersonHp * .80f);
            b.EquipHp = Mathf.Round((b.EquipHp - horseHp) * BodyHealthShare + horseHp * HorseHealthShare);
            b.FinalHp = b.PersonHp + b.EquipHp;
            b.PersonDamage = Mathf.Round(b.PersonDamage * .46f);
            b.EquipDamage = WeaponContribution(kind, b.EquipDamage, twoHanded);
            b.FinalDamage = b.PersonDamage + b.EquipDamage;
            b.PersonDefense = Mathf.Round(b.PersonDefense * .50f);
            b.EquipDefense = Mathf.Round((b.EquipDefense - horseDef) * ArmorDefenseShare + horseDef * HorseDefenseShare);
            b.FinalDefense = b.PersonDefense + b.EquipDefense;

            // Mounted movement already uses cavalry speed and acceleration in the field.
            if (b.Mounted)
                b.FinalSpeedMult = Mathf.Clamp(b.FinalSpeedMult / mount.SpeedMult *
                    Mathf.Lerp(1f, mount.SpeedMult, .50f), .7f, 1.34f);
            b.Cost = person.BaseCost + Mathf.RoundToInt((b.Cost - person.BaseCost) * .23f);
            b.Wage = person.BaseWage + Mathf.RoundToInt((b.Wage - person.BaseWage) * .35f);
        }
    }
}

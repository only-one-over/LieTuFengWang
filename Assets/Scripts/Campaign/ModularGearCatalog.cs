using System;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public enum GearSlot
    {
        Helmet = 0,
        ExtraHelm = 1,
        Torso = 2,
        Shoulder = 3,
        ArmUpper = 4,
        ArmLower = 5,
        Hand = 6,
        Hips = 7,
        Leg = 8,
        Back = 9,
        ExtraBack = 10,
    }

    public readonly struct ModularArmorStat
    {
        public readonly GearSlot Slot;
        public readonly int Index;
        public readonly ItemTier Tier;
        public readonly float Hp;
        public readonly float Defense;
        public readonly float Weight;
        public readonly bool Heavy;
        public readonly int Cost;
        public readonly int Wage;
        public readonly bool IsEmpty;

        public ModularArmorStat(GearSlot slot, int index, ItemTier tier, float hp, float def, float weight, bool heavy, int cost, int wage, bool isEmpty)
        {
            Slot = slot;
            Index = index;
            Tier = tier;
            Hp = hp;
            Defense = def;
            Weight = weight;
            Heavy = heavy;
            Cost = cost;
            Wage = wage;
            IsEmpty = isEmpty;
        }
    }

    public readonly struct ModularWeaponStat
    {
        public readonly int VisualIndex;
        public readonly string Name;
        public readonly ItemTier Tier;
        public readonly WeaponArchetype Archetype;
        public readonly float Damage;
        public readonly float Reach;
        public readonly float Range;
        public readonly float Weight;
        public readonly int Cost;
        public readonly int Wage;
        public readonly bool TwoHanded;

        // From the start of one attack to the next, including recovery or reloading.
        public float AttackInterval => Archetype switch
        {
            WeaponArchetype.Unarmed => .64f,
            WeaponArchetype.Crossbow => 2.12f,
            WeaponArchetype.Bow => 1.46f,
            WeaponArchetype.Spear => .75f + Weight * .052f,
            WeaponArchetype.Greatsword => .78f + Weight * .055f,
            WeaponArchetype.Axe when !TwoHanded => .68f + Weight * .061f,
            WeaponArchetype.Axe => .77f + Weight * .068f,
            _ => .56f + Weight * .094f
        };

        public ModularWeaponStat(int visualIndex, string name, ItemTier tier, WeaponArchetype arch, float dmg, float reach, float range, float weight, int cost, int wage, bool twoHanded)
        {
            VisualIndex = visualIndex;
            Name = name;
            Tier = tier;
            Archetype = arch;
            Damage = dmg;
            Reach = reach;
            Range = range;
            Weight = weight;
            Cost = cost;
            Wage = wage;
            TwoHanded = twoHanded;
        }
    }

    public readonly struct ModularShieldStat
    {
        public readonly int VisualIndex;
        public readonly string Name;
        public readonly ItemTier Tier;
        public readonly float HpBonus;
        public readonly float Defense;
        public readonly float Weight;
        public readonly int Cost;
        public readonly int Wage;

        public ModularShieldStat(int visualIndex, string name, ItemTier tier, float hp, float def, float weight, int cost, int wage)
        {
            VisualIndex = visualIndex;
            Name = name;
            Tier = tier;
            HpBonus = hp;
            Defense = def;
            Weight = weight;
            Cost = cost;
            Wage = wage;
        }
    }

    public struct ModularBreakdown
    {
        public UnitStatBreakdown Total;
        public float ArmorHp;
        public float ArmorDefense;
        public float ArmorWeight;
        public float ArmorCost;
        public float ArmorWage;
        public float WeaponDamage;
        public float WeaponWeight;
        public float ShieldHp;
        public float ShieldDefense;
        public float ShieldWeight;
        public float MountHp;
        public float MountDefense;
        public float MountArmorHp;
        public float MountArmorDefense;
        public int EquippedArmorCount;
        public bool FreeMode;
    }

    /// <summary>
    /// Rule-driven stat derivation for every wearable modular part (11 armor/accessory slots,
    /// all 32 visual weapons, all 10 visual shields) without maintaining 200+ hand-tuned rows.
    /// Tiers follow a unified baseline curve scaled by each slot's structural weight share.
    /// </summary>
    public static class ModularGearCatalog
    {
        // Core 8 armor slots sum to exactly 1.00; 3 accessory slots add lightweight bonus flavor.
        public static float SlotShare(GearSlot slot) => slot switch
        {
            GearSlot.Torso     => 0.32f,
            GearSlot.Helmet    => 0.16f,
            GearSlot.Leg       => 0.14f,
            GearSlot.Shoulder  => 0.10f,
            GearSlot.Hips      => 0.08f,
            GearSlot.ArmUpper  => 0.07f,
            GearSlot.ArmLower  => 0.07f,
            GearSlot.Hand      => 0.06f,
            GearSlot.Back      => 0.06f,
            GearSlot.ExtraHelm => 0.08f,
            GearSlot.ExtraBack => 0.03f,
            _ => 0.05f
        };

        public static bool IsOptionalSlot(GearSlot slot) => slot is
            GearSlot.Helmet or GearSlot.ExtraHelm or GearSlot.Shoulder or GearSlot.Back or GearSlot.ExtraBack;

        // Tier full-armor budgets (roughly aligned with legacy EquipmentCatalog.Armors).
        private static void TierBudget(ItemTier tier, out float hp, out float def, out float weight, out float cost, out float wage)
        {
            switch (tier)
            {
                case ItemTier.T1:      hp = 12f;  def = 6f;  weight = 3.2f;  cost = 10f;  wage = 0.4f; break;
                case ItemTier.T2:      hp = 26f;  def = 14f; weight = 6.2f;  cost = 22f;  wage = 0.9f; break;
                case ItemTier.T3:      hp = 44f;  def = 24f; weight = 10.2f; cost = 42f;  wage = 1.5f; break;
                case ItemTier.T4:      hp = 66f;  def = 36f; weight = 14.0f; cost = 70f;  wage = 2.4f; break;
                case ItemTier.T5:      hp = 92f;  def = 50f; weight = 17.8f; cost = 110f; wage = 3.4f; break;
                default:               hp = 124f; def = 66f; weight = 12.2f; cost = 320f; wage = 5.4f; break;
            }
        }

        public static ItemTier ClassifyArmorTier(GearSlot slot, int index, int totalCount)
        {
            if (IsOptionalSlot(slot) && index <= 0) return ItemTier.T1;

            if (slot == GearSlot.ExtraHelm)
            {
                return index switch
                {
                    1 or 2 => ItemTier.T2,
                    3 or 4 => ItemTier.T3,
                    5 or 6 or 7 => ItemTier.T4,
                    8 => ItemTier.T5,
                    _ => ItemTier.Special // 9..11 crowns
                };
            }
            if (slot == GearSlot.ExtraBack)
                return index == 1 ? ItemTier.T1 : ItemTier.T3;

            int effectiveIdx = IsOptionalSlot(slot) ? index - 1 : index;
            int effectiveMax = Mathf.Max(1, IsOptionalSlot(slot) ? totalCount - 2 : totalCount - 1);
            float t = Mathf.Clamp01(effectiveIdx / (float)effectiveMax);

            // Distribute smoothly across T1..T5 with top ~5% reserved for Special
            if (t < 0.22f) return ItemTier.T1;
            if (t < 0.45f) return ItemTier.T2;
            if (t < 0.68f) return ItemTier.T3;
            if (t < 0.86f) return ItemTier.T4;
            if (t < 0.96f) return ItemTier.T5;
            return ItemTier.Special;
        }

        public static ModularArmorStat GetArmorStat(GearSlot slot, int index, int totalCount)
        {
            if (index < 0) index = 0;
            if (IsOptionalSlot(slot) && index == 0)
                return new ModularArmorStat(slot, 0, ItemTier.T1, 0f, 0f, 0f, false, 0, 0, true);

            ItemTier tier = ClassifyArmorTier(slot, index, Mathf.Max(index + 1, totalCount));
            TierBudget(tier, out float bHp, out float bDef, out float bW, out float bC, out float bWg);
            float share = SlotShare(slot);

            // Subtle deterministic per-piece variety (+-10%) so neighboring pieces feel distinct
            float hash = ((index * 37 + (int)slot * 17) % 11) / 10f; // 0..1
            float mod = Mathf.Lerp(0.92f, 1.08f, hash);
            float hp = Mathf.Max(1f, Mathf.Round(bHp * share * mod));
            float def = Mathf.Max(1f, Mathf.Round(bDef * share * (2f - mod)));
            float weight = Mathf.Round(bW * share * (slot is GearSlot.Back or GearSlot.ExtraHelm or GearSlot.ExtraBack ? 0.55f : 1f) * 10f) * 0.1f;
            int cost = Mathf.Max(1, Mathf.RoundToInt(bC * share * mod));
            int wage = (bWg * share) >= 0.45f ? Mathf.RoundToInt(bWg * share) : 0;
            bool heavy = tier >= ItemTier.T3 && slot is GearSlot.Torso or GearSlot.Helmet or GearSlot.Shoulder or GearSlot.Leg;
            return new ModularArmorStat(slot, index, tier, hp, def, weight, heavy, cost, wage, false);
        }

        // All 32 visual weapons (index 0 = unarmed) mapped deterministically to EquipmentCatalog curve.
        public static readonly ModularWeaponStat[] Weapons =
        {
            new(0,  "空手",       ItemTier.T1,      WeaponArchetype.Unarmed,    3f,  1.5f, 1.8f, 0.0f, 0,   0, false),
            new(1,  "王国长剑",   ItemTier.T1,      WeaponArchetype.Sword,      9f,  2.0f, 2.2f, 2.5f, 10,  0, false),
            new(2,  "重刃大剑",   ItemTier.T2,      WeaponArchetype.Greatsword, 17f, 2.45f,2.5f, 5.0f, 28,  1, true),
            new(3,  "骑士骑枪",   ItemTier.T3,      WeaponArchetype.Spear,      21f, 3.20f,3.2f, 4.4f, 44,  1, true),
            new(4,  "制式长矛",   ItemTier.T1,      WeaponArchetype.Spear,      10f, 2.85f,2.8f, 3.6f, 11,  0, true),
            new(5,  "长柄战斧",   ItemTier.T2,      WeaponArchetype.Axe,        15f, 2.1f, 2.2f, 3.6f, 24,  1, true),
            new(6,  "单手战锤",   ItemTier.T2,      WeaponArchetype.Axe,        14f, 2.0f, 2.2f, 3.3f, 22,  1, false),
            new(7,  "环首战刀",   ItemTier.T2,      WeaponArchetype.Sword,      14f, 2.1f, 2.2f, 2.7f, 23,  1, false),
            new(8,  "精钢阔剑",   ItemTier.T3,      WeaponArchetype.Sword,      17f, 2.15f,2.3f, 3.0f, 38,  1, false),
            new(9,  "禁军玄剑",   ItemTier.T4,      WeaponArchetype.Sword,      22f, 2.2f, 2.4f, 3.2f, 60,  2, false),
            new(10, "古王圣剑",   ItemTier.T5,      WeaponArchetype.Sword,      27f, 2.25f,2.4f, 3.4f, 92,  2, false),
            new(11, "东境野太刀", ItemTier.T3,      WeaponArchetype.Greatsword, 22f, 2.55f,2.6f, 5.5f, 46,  1, true),
            new(12, "青龙薙刀",   ItemTier.T5,      WeaponArchetype.Spear,      34f, 2.65f,2.8f, 6.4f, 110, 3, true),
            new(13, "朱漆薙刀",   ItemTier.T4,      WeaponArchetype.Spear,      28f, 2.60f,2.7f, 6.0f, 72,  2, true),
            new(14, "十文字画戟", ItemTier.T4,      WeaponArchetype.Spear,      25f, 3.15f,3.1f, 5.2f, 68,  2, true),
            new(15, "玄铁长枪",   ItemTier.T3,      WeaponArchetype.Spear,      19f, 3.05f,3.0f, 4.6f, 42,  1, true),
            new(16, "龙胆重矛",   ItemTier.T5,      WeaponArchetype.Spear,      31f, 3.25f,3.2f, 5.4f, 105, 3, true),
            new(17, "开山战斧",   ItemTier.T3,      WeaponArchetype.Axe,        20f, 2.15f,2.3f, 4.2f, 42,  1, true),
            new(18, "玄铁巨斧",   ItemTier.T4,      WeaponArchetype.Axe,        27f, 2.25f,2.4f, 5.4f, 68,  2, true),
            new(19, "桑木长弓",   ItemTier.T2,      WeaponArchetype.Bow,        13f, 28f,  30f,  1.9f, 26,  1, true),
            new(20, "精铁强弩",   ItemTier.T4,      WeaponArchetype.Crossbow,   24f, 34f,  36f,  4.5f, 78,  2, true),
            new(21, "帝国短剑",   ItemTier.T2,      WeaponArchetype.Sword,      13f, 2.1f, 2.2f, 2.8f, 22,  1, false),
            new(22, "帝国长矛",   ItemTier.T2,      WeaponArchetype.Spear,      14f, 2.95f,2.9f, 4.0f, 24,  1, true),
            new(23, "帝国战斧",   ItemTier.T1,      WeaponArchetype.Axe,        11f, 2.0f, 2.2f, 3.2f, 10,  0, false),
            new(24, "维京巨斧",   ItemTier.T4,      WeaponArchetype.Axe,        26f, 2.2f, 2.3f, 4.8f, 66,  2, true),
            new(25, "北境战锤",   ItemTier.T5,      WeaponArchetype.Axe,        32f, 2.25f,2.4f, 5.2f, 98,  2, true),
            new(26, "古战神刃",   ItemTier.Special, WeaponArchetype.Sword,      36f, 2.35f,2.5f, 2.6f, 260, 4, false),
            new(27, "弑神巨刃",   ItemTier.Special, WeaponArchetype.Greatsword, 44f, 2.85f,2.9f, 5.8f, 320, 5, true),
            new(28, "魔神重戟",   ItemTier.Special, WeaponArchetype.Spear,      41f, 3.40f,3.4f, 5.0f, 340, 5, true),
            new(29, "东境长棍",   ItemTier.T1,      WeaponArchetype.Spear,      9f,  2.75f,2.6f, 2.4f, 8,   0, true),
            new(30, "东境忍刀",   ItemTier.T3,      WeaponArchetype.Sword,      18f, 2.05f,2.2f, 2.0f, 40,  1, false),
            new(31, "东境短刀",   ItemTier.T1,      WeaponArchetype.Sword,      8f,  1.85f,2.0f, 1.4f, 8,   0, false),
            new(32, "维京战号",   ItemTier.T3,      WeaponArchetype.Sword,      10f, 1.95f,2.1f, 1.6f, 36,  1, false),
        };

        // All 10 visual shields (index 0 = none).
        public static readonly ModularShieldStat[] Shields =
        {
            new(0,  "无盾",       ItemTier.T1,      0f,  0f,  0.0f, 0,   0),
            new(1,  "王国鸢盾",   ItemTier.T2,      18f, 10f, 3.2f, 18,  0),
            new(2,  "长鸢铁盾",   ItemTier.T4,      40f, 22f, 5.6f, 54,  1),
            new(3,  "圆木盾",     ItemTier.T1,      9f,  5f,  2.0f, 7,   0),
            new(4,  "铁缘方盾",   ItemTier.T3,      30f, 17f, 4.9f, 34,  1),
            new(5,  "玄铁重盾",   ItemTier.T5,      54f, 30f, 6.8f, 82,  2),
            new(6,  "盘龙金盾",   ItemTier.Special, 72f, 38f, 4.8f, 240, 3),
            new(7,  "帝国圆盾",   ItemTier.T3,      28f, 16f, 4.5f, 32,  1),
            new(8,  "北境圆盾",   ItemTier.T1,      10f, 5f,  2.2f, 8,   0),
            new(9,  "北境彩绘盾", ItemTier.T2,      20f, 11f, 3.3f, 20,  0),
            new(10, "北境战纹盾", ItemTier.T4,      42f, 23f, 5.5f, 56,  1),
        };

        public static ModularWeaponStat GetWeapon(int visualIndex)
        {
            if (visualIndex >= 0 && visualIndex < Weapons.Length) return Weapons[visualIndex];
            return Weapons[0];
        }

        public static ModularShieldStat GetShield(int visualIndex)
        {
            if (visualIndex >= 0 && visualIndex < Shields.Length) return Shields[visualIndex];
            return Shields[0];
        }

        public static ArmorTier ArmorTierFromDefense(float armorDef)
        {
            if (armorDef >= 42f) return ArmorTier.Armor;
            if (armorDef >= 22f) return ArmorTier.Plates;
            if (armorDef >= 10f) return ArmorTier.Hide;
            return ArmorTier.Cloth;
        }

        public static string SlotLabel(GearSlot slot) => slot switch
        {
            GearSlot.Helmet => "头盔",
            GearSlot.ExtraHelm => "头饰",
            GearSlot.Torso => "胸甲",
            GearSlot.Shoulder => "肩甲",
            GearSlot.ArmUpper => "上臂",
            GearSlot.ArmLower => "护腕",
            GearSlot.Hand => "手套",
            GearSlot.Hips => "腰甲",
            GearSlot.Leg => "护腿",
            GearSlot.Back => "披风",
            GearSlot.ExtraBack => "箭袋",
            _ => "装备"
        };

        public static ModularBreakdown Compute(
            PersonTier pTier,
            bool freeMode,
            int weaponIndex,
            int shieldIndex,
            string mountId,
            int helmetIndex, int helmetCount,
            int extraHelmIndex, int extraHelmCount,
            int torsoIndex, int torsoCount,
            int shoulderIndex, int shoulderCount,
            int armUpperIndex, int armUpperCount,
            int armLowerIndex, int armLowerCount,
            int handIndex, int handCount,
            int hipsIndex, int hipsCount,
            int legIndex, int legCount,
            int backIndex, int backCount,
            int extraBackIndex, int extraBackCount,
            int horseArmorTier = 0)
        {
            PersonTierDef p = EquipmentCatalog.GetPersonTier(pTier);
            ItemTier maxT = freeMode ? ItemTier.Special : p.MaxEquipTier;

            ModularWeaponStat w = GetWeapon(weaponIndex);
            // Enforce two-handed rule: shields are forbidden unless weapon supports pairing
            bool allowShield = !w.TwoHanded && w.VisualIndex > 0 && w.Archetype is WeaponArchetype.Sword or WeaponArchetype.Axe;
            ModularShieldStat sh = allowShield ? GetShield(shieldIndex) : Shields[0];
            EquipMountDef mt = EquipmentCatalog.FindMount(mountId, maxT);
            HorseArmorDef ha = mt.IsMounted ? EquipmentCatalog.FindHorseArmor(horseArmorTier, maxT) : EquipmentCatalog.HorseArmors[0];

            ModularArmorStat[] worn =
            {
                GetArmorStat(GearSlot.Helmet,    helmetIndex,    helmetCount),
                GetArmorStat(GearSlot.ExtraHelm, extraHelmIndex, extraHelmCount),
                GetArmorStat(GearSlot.Torso,     torsoIndex,     torsoCount),
                GetArmorStat(GearSlot.Shoulder,  shoulderIndex,  shoulderCount),
                GetArmorStat(GearSlot.ArmUpper,  armUpperIndex,  armUpperCount),
                GetArmorStat(GearSlot.ArmLower,  armLowerIndex,  armLowerCount),
                GetArmorStat(GearSlot.Hand,      handIndex,      handCount),
                GetArmorStat(GearSlot.Hips,      hipsIndex,      hipsCount),
                GetArmorStat(GearSlot.Leg,       legIndex,       legCount),
                GetArmorStat(GearSlot.Back,      backIndex,      backCount),
                GetArmorStat(GearSlot.ExtraBack, extraBackIndex, extraBackCount),
            };

            float aHp = 0f, aDef = 0f, aW = 0f;
            int aCost = 0, aWage = 0, count = 0;
            bool anyHeavy = false;
            for (int i = 0; i < worn.Length; i++)
            {
                if (worn[i].IsEmpty) continue;
                count++;
                aHp += worn[i].Hp;
                aDef += worn[i].Defense;
                aW += worn[i].Weight;
                aCost += worn[i].Cost;
                aWage += worn[i].Wage;
                if (worn[i].Heavy) anyHeavy = true;
            }

            bool isRanged = w.Archetype is WeaponArchetype.Bow or WeaponArchetype.Crossbow;
            bool hasShield = allowShield && sh.VisualIndex > 0;
            bool mounted = mt.IsMounted;

            TacticalRole role;
            if (w.Archetype == WeaponArchetype.Siege) role = TacticalRole.Siege;
            else if (mounted && isRanged) role = TacticalRole.SkirmishCavalry;
            else if (mounted) role = TacticalRole.ShockCavalry;
            else if (isRanged) role = TacticalRole.Ranged;
            else if (w.Archetype == WeaponArchetype.Spear) role = TacticalRole.AntiCavalry;
            else if (hasShield) role = TacticalRole.Frontline;
            else role = TacticalRole.ShockInfantry;

            Branch branch = mounted ? Branch.Cavalry : (isRanged ? Branch.Archer : Branch.Infantry);

            float totalWeight = w.Weight + sh.Weight + aW;
            float overload = Mathf.Max(0f, totalWeight - p.CarryCapacity * 0.55f);
            float maxPenalty = mounted ? 0.18f : 0.28f;
            float penaltyFrac = Mathf.Clamp(overload / Mathf.Max(8f, p.CarryCapacity) * 0.36f, 0f, maxPenalty);

            float equipHp = sh.HpBonus + aHp + mt.HpBonus + ha.HpBonus;
            float equipDef = sh.Defense + aDef + mt.Defense + ha.Defense;
            float speed = p.BaseSpeedMult * mt.SpeedMult * ha.SpeedMult * (1f - penaltyFrac);

            var total = new UnitStatBreakdown
            {
                PersonTier = pTier,
                Role = role,
                Branch = branch,
                ArmorTier = ArmorTierFromDefense(aDef),
                Heavy = anyHeavy || totalWeight >= p.CarryCapacity * 0.80f,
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

                Cost = p.BaseCost + w.Cost + sh.Cost + aCost + mt.Cost + ha.Cost,
                Wage = p.BaseWage + w.Wage + sh.Wage + aWage + mt.Wage + ha.Wage,
            };

            EquipmentCatalog.ApplyTroopBudget(ref total, w.Archetype, w.TwoHanded, mt, ha);
            bool regular = pTier != PersonTier.Special;
            float armorHealth = regular ? EquipmentCatalog.BodyHealthShare : 1f;
            float armorDefense = regular ? EquipmentCatalog.ArmorDefenseShare : 1f;
            float mountHealth = regular ? EquipmentCatalog.HorseHealthShare : 1f;
            float mountDefense = regular ? EquipmentCatalog.HorseDefenseShare : 1f;
            return new ModularBreakdown
            {
                Total = total,
                ArmorHp = aHp * armorHealth,
                ArmorDefense = aDef * armorDefense,
                ArmorWeight = aW,
                ArmorCost = aCost,
                ArmorWage = aWage,
                WeaponDamage = total.EquipDamage,
                WeaponWeight = w.Weight,
                ShieldHp = sh.HpBonus * armorHealth,
                ShieldDefense = sh.Defense * armorDefense,
                ShieldWeight = sh.Weight,
                MountHp = mt.HpBonus * mountHealth,
                MountDefense = mt.Defense * mountDefense,
                MountArmorHp = ha.HpBonus * mountHealth,
                MountArmorDefense = ha.Defense * mountDefense,
                EquippedArmorCount = count,
                FreeMode = freeMode
            };
        }
    }
}

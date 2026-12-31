using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Combat
{
    // Resolve once per formation, before choosing its body, equipment or controller.
    internal readonly struct TroopLoadout
    {
        public readonly int Weapon, Shield, Kit;
        public readonly ItemTier WeaponTier, ShieldTier;
        public readonly float Damage, Reach, Interval;
        public readonly WeaponMovesetKind Moveset;
        public readonly StrikeKind Strike;
        public readonly bool Mounted;
        public bool Ranged => Strike is StrikeKind.Arrow or StrikeKind.Bolt;
        public bool Bolt => Strike == StrikeKind.Bolt;
        public SoldierRole Role => Ranged ? SoldierRole.Archer :
            Strike == StrikeKind.Polearm ? SoldierRole.Spearman : SoldierRole.Infantry;

        private TroopLoadout(int weapon, int shield, ItemTier weaponTier, ItemTier shieldTier,
            bool mounted, float damage, float reach, float interval, bool siegeBow = false)
        {
            Weapon = weapon;
            Shield = ModularHeroAppearance.CanPairShield(weapon) ? shield : 0;
            WeaponTier = weaponTier;
            ShieldTier = Shield > 0 ? shieldTier : (ItemTier)0;
            Mounted = mounted;
            Damage = damage;
            Reach = reach;
            Interval = interval;
            Moveset = WeaponMovesetLibrary.ResolveKind(ModularHeroAppearance.ClassFor(weapon), Shield);
            Strike = StrikeFor(weapon);
            Kit = Strike switch
            {
                StrikeKind.Bolt when siegeBow => 7,
                StrikeKind.Bolt or StrikeKind.Arrow when mounted => 6,
                StrikeKind.Bolt => 3,
                StrikeKind.Arrow => 2,
                StrikeKind.Polearm => IsGlaive(weapon) ? 4 : 1,
                StrikeKind.Axe or StrikeKind.Hammer or StrikeKind.GreatBlade => 5,
                _ => 0
            };
        }

        public static TroopLoadout Official(TroopKind kind)
        {
            var unit = CampaignCatalog.Units[(int)kind];
            var recipe = EquipmentCatalog.GetOfficialRecipe(kind);
            var weapon = EquipmentCatalog.FindWeapon(recipe.WeaponId);
            var shield = EquipmentCatalog.FindShield(recipe.ShieldId);
            return new TroopLoadout(weapon.VisualWeaponIndex, shield.VisualShieldIndex, weapon.Tier, shield.Tier,
                unit.Branch == Branch.Cavalry, unit.Damage, unit.Reach, unit.Interval, kind == TroopKind.SiegeBow);
        }

        public static TroopLoadout Custom(CustomTroopDef def, in UnitStatBreakdown stats)
        {
            var weapon = ModularGearCatalog.GetWeapon(def.weaponIndex);
            var shield = ModularGearCatalog.GetShield(def.shieldIndex);
            bool ranged = weapon.Archetype is WeaponArchetype.Bow or WeaponArchetype.Crossbow;
            return new TroopLoadout(weapon.VisualIndex, shield.VisualIndex, weapon.Tier, shield.Tier,
                stats.Mounted, stats.FinalDamage, ranged ? stats.FinalRange : stats.Reach, weapon.AttackInterval);
        }

        public static bool IsGlaive(int index) => index is 12 or 13 or 14 or 28;

        public static StrikeKind StrikeFor(int index)
        {
            if (index is 6 or 25) return StrikeKind.Hammer;
            if (index == 20) return StrikeKind.Bolt;
            return ModularGearCatalog.GetWeapon(index).Archetype switch
            {
                WeaponArchetype.Unarmed => StrikeKind.Fist,
                WeaponArchetype.Bow => StrikeKind.Arrow,
                WeaponArchetype.Spear => StrikeKind.Polearm,
                WeaponArchetype.Greatsword => StrikeKind.GreatBlade,
                WeaponArchetype.Axe => StrikeKind.Axe,
                _ => StrikeKind.Blade
            };
        }

        public string Specialty => Kit switch
        {
            7 => "巨弩穿阵",
            6 => "骑射游击",
            3 => "劲弩破甲",
            2 => "弓箭压制",
            4 => Mounted ? "骑戟横扫" : "长戟横扫",
            1 => Mounted ? "挺枪冲锋" : "架枪拒骑",
            5 when Mounted => "重骑突击",
            5 => Strike == StrikeKind.GreatBlade ? "重刃突击" : "斧锤破盾",
            _ => Mounted ? "骑刀突袭" : Shield > 0 ? "举盾迎敌" : "近身快攻"
        };

        // A weapon's wind-up must fit both the authored contact frame and the next attack.
        public float Windup => Kit switch
        {
            7 => 1.42f,
            6 => Bolt ? .56f : .41f,
            3 => Mathf.Clamp(Interval * .34f, .44f, .82f),
            2 => Mathf.Clamp(Interval * .39f, .40f, .70f),
            _ when Mounted => Strike == StrikeKind.Polearm ? .19f : .23f,
            4 or 5 => Mathf.Clamp(Interval * .39f, .29f, .47f),
            1 => .31f,
            _ => Mathf.Clamp(Interval * .33f, .19f, .32f)
        };

        public float Cooldown => Mathf.Max(Interval, Windup + (Ranged ? .30f : .25f));

        public static float Resistance(ArmorDef armor, StrikeKind strike) => strike switch
        {
            StrikeKind.Hammer or StrikeKind.Charge => armor.BluntResist,
            StrikeKind.Bolt => armor.RangedResist * .46f,
            StrikeKind.Arrow or StrikeKind.Boulder => armor.RangedResist,
            StrikeKind.Polearm => armor.PierceResist,
            StrikeKind.Axe => (armor.SlashResist + armor.BluntResist) * .5f,
            _ => armor.SlashResist
        };

        public float ContactDamage(bool targetMounted, float distance, float speed, bool dismounted = false)
        {
            bool riding = Mounted && !dismounted;
            float value = Damage;
            if (Strike == StrikeKind.Polearm)
            {
                if (!riding && targetMounted) value *= Kit == 1 ? 1.35f : 1.15f;
                if (!riding && Kit == 1 && distance < 1.25f) value *= .76f;
            }
            if (riding) value *= 1f + (Kit == 1 ? .40f : .22f) * Mathf.InverseLerp(4f, MountKinematics.TopSpeed, speed);
            return value;
        }
    }
}

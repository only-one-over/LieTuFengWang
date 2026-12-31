using System;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    [Serializable]
    public sealed class HeroWorkshopData
    {
        private const string PrefKey = "RiverMarch.Workshop.Hero.1";

        public static readonly string[] PresetNames =
        {
            "自由领主", "圣冠骑士", "曜石执政", "绯岚剑豪", "霜牙酋长", "荒原游骑", "星陨护卫", "北境狼王"
        };

        public static readonly string[] ColorNames = { "默认原色", "绯岚赤", "曜石翠", "圣冠蓝", "霜牙金" };

        public static readonly Color[] ColorValues =
        {
            Color.white,
            new(0.86f, 0.28f, 0.22f, 1f),
            new(0.22f, 0.62f, 0.54f, 1f),
            new(0.28f, 0.46f, 0.78f, 1f),
            new(0.92f, 0.74f, 0.34f, 1f),
        };

        public int generalIndex;
        public string heroName = "自由领主";
        public float heightScale = 1.0f;
        public float widthScale = 1.0f;
        public int colorIndex;
        public bool mounted;
        public float hpBonus;
        public float damageMult = 1.0f;
        public float speedMult = 1.0f;

        public void Clamp()
        {
            generalIndex = Mathf.Clamp(generalIndex, 0, CampaignCatalog.Officers.Length - 1);
            if (string.IsNullOrEmpty(heroName)) heroName = CampaignCatalog.Officers[generalIndex].Name;
            heightScale = Mathf.Clamp(heightScale, 0.88f, 1.18f);
            widthScale = Mathf.Clamp(widthScale, 0.88f, 1.20f);
            colorIndex = Mathf.Clamp(colorIndex, 0, ColorNames.Length - 1);
            hpBonus = Mathf.Clamp(hpBonus, -40f, 140f);
            damageMult = Mathf.Clamp(damageMult, 0.75f, 1.65f);
            speedMult = Mathf.Clamp(speedMult, 0.80f, 1.40f);
        }

        public CustomTroopDef Clone() => (CustomTroopDef)MemberwiseClone();

        public Color Tint => ColorValues[Mathf.Clamp(colorIndex, 0, ColorValues.Length - 1)];

        public void Save()
        {
            Clamp();
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public static HeroWorkshopData Load()
        {
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (json.Length == 0) return new HeroWorkshopData();
            try
            {
                var d = JsonUtility.FromJson<HeroWorkshopData>(json) ?? new HeroWorkshopData();
                d.Clamp();
                return d;
            }
            catch (Exception)
            {
                return new HeroWorkshopData();
            }
        }
    }

    [Serializable]
    public sealed class CustomTroopDef
    {
        public static readonly string[] PresetNames =
        {
            "圣冠重盾卫", "圣冠狮心骑", "曜石重弩卫", "绯岚流云骑", "绯岚大太刀", "曜石长矛阵", "霜牙狂战士", "霜牙狼骑"
        };

        public static readonly string[] ColorNames = { "阵营原色", "绯岚赤", "曜石翠", "圣冠蓝", "霜牙金", "霜银白" };

        public static readonly Color[] ColorValues =
        {
            Color.white,
            new(0.84f, 0.24f, 0.20f, 1f),
            new(0.20f, 0.58f, 0.50f, 1f),
            new(0.24f, 0.44f, 0.78f, 1f),
            new(0.90f, 0.72f, 0.30f, 1f),
            new(0.88f, 0.90f, 0.92f, 1f),
        };

        public string name = "圣冠重盾卫";
        public Branch branch = Branch.Infantry;
        public TroopKind templateKind = TroopKind.Guard;
        public float hp = 120f;
        public float damage = 20f;
        public float defense = 18f;
        public float speedMult = 1.0f;
        public float range = 2.6f;
        public bool heavy = true;
        public int colorIndex = 1;

        // PersonTier + Equipment-driven build (P1..P3 enforce tier cap unless freeMode is ON)
        public bool hasEquipBuild;
        public bool hasModularGear;
        public bool freeMode;
        public int personTier = 2; // 1=一阶, 2=二阶, 3=三阶
        public string weaponId = "sword_t2";
        public string shieldId = "shield_t3";
        public string armorId = "armor_t3";
        public string mountId = "none";
        public int horseArmorTier; // 0..5 index into EquipmentCatalog.HorseArmors

        // 3D Troop Forge modular wearable slots (all 11 slots contribute real combat stats!)
        public bool hasCustomLook;
        public int helmetIndex;
        public int torsoIndex = 1;
        public int shoulderIndex;
        public int armUpperIndex;
        public int armLowerIndex;
        public int handIndex;
        public int hipsIndex;
        public int legIndex;
        public int backIndex;
        public int extraHelmIndex;
        public int extraBackIndex;
        public int weaponIndex = 1;
        public int shieldIndex;

        // Pure cosmetic appearance (no combat stats)
        public int gender; // 0=男, 1=女
        public int headIndex;
        public int hairIndex = 1;
        public int beardIndex;
        public int paletteIndex;
        public float heightScale = 1.0f;
        public float widthScale = 1.0f;
        public int horseTintIndex;

        // Canonical slot counts matching CustomHero.prefab (used when computing outside TroopForge)
        public const int DefaultHelmetCount = 29;
        public const int DefaultExtraHelmCount = 12;
        public const int DefaultTorsoCount = 29;
        public const int DefaultShoulderCount = 22;
        public const int DefaultArmUpperCount = 21;
        public const int DefaultArmLowerCount = 19;
        public const int DefaultHandCount = 18;
        public const int DefaultHipsCount = 29;
        public const int DefaultLegCount = 20;
        public const int DefaultBackCount = 16;
        public const int DefaultExtraBackCount = 3;

        public CustomTroopDef Clone() => (CustomTroopDef)MemberwiseClone();

        public Color Tint => ColorValues[Mathf.Clamp(colorIndex, 0, ColorValues.Length - 1)];

        public PersonTier SafePersonTier => (PersonTier)Mathf.Clamp(personTier, 1, 3);
        public ItemTier MaxEquipTier => freeMode ? ItemTier.Special : EquipmentCatalog.MaxEquipTierFor(SafePersonTier);

        public void EnsureEquipDefaults()
        {
            if (hasEquipBuild)
            {
                ClampEquipToTier();
                return;
            }
            hasEquipBuild = true;
            var rec = EquipmentCatalog.GetOfficialRecipe(templateKind);
            personTier = Mathf.Clamp((int)rec.Tier, 1, 3);
            weaponId = rec.WeaponId;
            shieldId = rec.ShieldId;
            armorId = rec.ArmorId;
            mountId = branch == Branch.Cavalry && rec.MountId == "none" ? "mount_t2" : rec.MountId;
            var mtDef = EquipmentCatalog.FindMount(mountId, MaxEquipTier);
            horseArmorTier = mtDef.IsMounted ? EquipmentCatalog.FindHorseArmor(mtDef.DefaultHorseArmor, MaxEquipTier).TierIndex : 0;
            SyncFromEquipment(updateLook: true);
        }

        public bool ClampEquipToTier()
        {
            personTier = Mathf.Clamp(personTier, 1, 3);
            ItemTier maxT = MaxEquipTier;
            bool changed = false;

            var mt = EquipmentCatalog.FindMount(mountId, maxT);
            if (mt.Id != mountId) { mountId = mt.Id; changed = true; }
            if (!mt.IsMounted)
            {
                if (horseArmorTier != 0) { horseArmorTier = 0; changed = true; }
            }
            else
            {
                var ha = EquipmentCatalog.FindHorseArmor(horseArmorTier, maxT);
                if (ha.TierIndex != horseArmorTier) { horseArmorTier = ha.TierIndex; changed = true; }
            }

            if (!hasModularGear)
            {
                var w = EquipmentCatalog.FindWeapon(weaponId, maxT);
                if (w.Id != weaponId) { weaponId = w.Id; changed = true; }

                var sh = w.TwoHanded ? EquipmentCatalog.Shields[0] : EquipmentCatalog.FindShield(shieldId, maxT);
                if (sh.Id != shieldId) { shieldId = sh.Id; changed = true; }

                var ar = EquipmentCatalog.FindArmor(armorId, maxT);
                if (ar.Id != armorId) { armorId = ar.Id; changed = true; }
                return changed;
            }

            if (!freeMode)
            {
                var mw = ModularGearCatalog.GetWeapon(weaponIndex);
                if (mw.Tier > maxT)
                {
                    weaponIndex = PickHighestAllowedWeapon(mw.Archetype, maxT);
                    changed = true;
                }
                if (!ModularHeroAppearance.CanPairShield(weaponIndex))
                {
                    if (shieldIndex != 0) { shieldIndex = 0; changed = true; }
                }
                else
                {
                    var ms = ModularGearCatalog.GetShield(shieldIndex);
                    if (ms.Tier > maxT)
                    {
                        shieldIndex = PickHighestAllowedShield(maxT);
                        changed = true;
                    }
                }
                if (ClampArmorSlot(GearSlot.Helmet, ref helmetIndex, DefaultHelmetCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.ExtraHelm, ref extraHelmIndex, DefaultExtraHelmCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Torso, ref torsoIndex, DefaultTorsoCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Shoulder, ref shoulderIndex, DefaultShoulderCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.ArmUpper, ref armUpperIndex, DefaultArmUpperCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.ArmLower, ref armLowerIndex, DefaultArmLowerCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Hand, ref handIndex, DefaultHandCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Hips, ref hipsIndex, DefaultHipsCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Leg, ref legIndex, DefaultLegCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.Back, ref backIndex, DefaultBackCount, maxT)) changed = true;
                if (ClampArmorSlot(GearSlot.ExtraBack, ref extraBackIndex, DefaultExtraBackCount, maxT)) changed = true;
            }
            else if (!ModularHeroAppearance.CanPairShield(weaponIndex) && shieldIndex != 0)
            {
                shieldIndex = 0;
                changed = true;
            }

            return changed;
        }

        private static bool ClampArmorSlot(GearSlot slot, ref int idx, int count, ItemTier maxT)
        {
            idx = Mathf.Clamp(idx, 0, Mathf.Max(0, count - 1));
            if (ModularGearCatalog.IsOptionalSlot(slot) && idx == 0) return false;
            var tier = ModularGearCatalog.ClassifyArmorTier(slot, idx, count);
            if (tier <= maxT) return false;
            // Downgrade to highest allowed index in this slot
            for (int i = count - 1; i >= 0; i--)
            {
                if (ModularGearCatalog.IsOptionalSlot(slot) && i == 0) { idx = 0; return true; }
                if (ModularGearCatalog.ClassifyArmorTier(slot, i, count) <= maxT) { idx = i; return true; }
            }
            idx = 0;
            return true;
        }

        private static int PickHighestAllowedWeapon(WeaponArchetype arch, ItemTier maxT)
        {
            int best = arch == WeaponArchetype.Crossbow && maxT >= ItemTier.T2 ? 19 : 1;
            ItemTier bestT = ItemTier.T1;
            for (int i = 1; i < ModularGearCatalog.Weapons.Length; i++)
            {
                var w = ModularGearCatalog.Weapons[i];
                if (w.Archetype == arch && w.Tier <= maxT && w.Tier >= bestT) { best = i; bestT = w.Tier; }
            }
            return best;
        }

        private static int PickHighestAllowedShield(ItemTier maxT)
        {
            int best = 0;
            ItemTier bestT = ItemTier.T1;
            for (int i = 1; i < ModularGearCatalog.Shields.Length; i++)
            {
                var s = ModularGearCatalog.Shields[i];
                if (s.Tier <= maxT && s.Tier >= bestT) { best = i; bestT = s.Tier; }
            }
            return best;
        }

        public ModularBreakdown ComputeModularBreakdown()
        {
            EnsureModularGearMigrated();
            ClampEquipToTier();
            return ModularGearCatalog.Compute(
                SafePersonTier, freeMode, weaponIndex, shieldIndex, mountId,
                helmetIndex, DefaultHelmetCount,
                extraHelmIndex, DefaultExtraHelmCount,
                torsoIndex, DefaultTorsoCount,
                shoulderIndex, DefaultShoulderCount,
                armUpperIndex, DefaultArmUpperCount,
                armLowerIndex, DefaultArmLowerCount,
                handIndex, DefaultHandCount,
                hipsIndex, DefaultHipsCount,
                legIndex, DefaultLegCount,
                backIndex, DefaultBackCount,
                extraBackIndex, DefaultExtraBackCount,
                horseArmorTier);
        }

        private static int PickArmorIndexForTier(GearSlot slot, ItemTier targetTier, int count)
        {
            int best = ModularGearCatalog.IsOptionalSlot(slot) ? 1 : 0;
            for (int i = best; i < count; i++)
            {
                if (ModularGearCatalog.ClassifyArmorTier(slot, i, count) == targetTier) return i;
            }
            // Fallback: highest index <= targetTier
            for (int i = count - 1; i >= best; i--)
            {
                if (ModularGearCatalog.ClassifyArmorTier(slot, i, count) <= targetTier) return i;
            }
            return best;
        }

        private void ApplyArmorVisualsFromTier(EquipArmorDef ar)
        {
            ItemTier t = ar.Tier;
            helmetIndex   = t <= ItemTier.T1 ? 0 : PickArmorIndexForTier(GearSlot.Helmet, t, DefaultHelmetCount);
            torsoIndex    = PickArmorIndexForTier(GearSlot.Torso, t, DefaultTorsoCount);
            shoulderIndex = t <= ItemTier.T2 ? 0 : PickArmorIndexForTier(GearSlot.Shoulder, t, DefaultShoulderCount);
            armUpperIndex = PickArmorIndexForTier(GearSlot.ArmUpper, t, DefaultArmUpperCount);
            armLowerIndex = PickArmorIndexForTier(GearSlot.ArmLower, t, DefaultArmLowerCount);
            handIndex     = PickArmorIndexForTier(GearSlot.Hand, t, DefaultHandCount);
            hipsIndex     = PickArmorIndexForTier(GearSlot.Hips, t, DefaultHipsCount);
            legIndex      = PickArmorIndexForTier(GearSlot.Leg, t, DefaultLegCount);
        }

        public void EnsureModularGearMigrated()
        {
            if (hasModularGear) return;
            EnsureEquipDefaults();
            ItemTier maxT = EquipmentCatalog.MaxEquipTierFor(SafePersonTier);
            var w = EquipmentCatalog.FindWeapon(weaponId, maxT);
            var sh = w.TwoHanded ? EquipmentCatalog.Shields[0] : EquipmentCatalog.FindShield(shieldId, maxT);
            var ar = EquipmentCatalog.FindArmor(armorId, maxT);
            weaponIndex = w.VisualWeaponIndex;
            shieldIndex = ModularHeroAppearance.CanPairShield(weaponIndex) ? sh.VisualShieldIndex : 0;
            if (!hasCustomLook)
            {
                ApplyArmorVisualsFromTier(ar);
                backIndex = branch == Branch.Cavalry ? 1 : 0;
                heightScale = ar.Heavy ? 1.04f : 0.99f;
                widthScale = ar.Heavy ? 1.06f : 0.98f;
                hasCustomLook = true;
            }
            hasModularGear = true;
        }

        public UnitStatBreakdown SyncFromEquipment(bool updateLook = false)
        {
            if (updateLook)
            {
                // Explicit official recipe reset: populate all slots from EquipmentCatalog matching its real tier
                ClampEquipToTier();
                ItemTier maxT = MaxEquipTier;
                var w = EquipmentCatalog.FindWeapon(weaponId, maxT);
                var sh = w.TwoHanded ? EquipmentCatalog.Shields[0] : EquipmentCatalog.FindShield(shieldId, maxT);
                var ar = EquipmentCatalog.FindArmor(armorId, maxT);
                weaponIndex = w.VisualWeaponIndex;
                shieldIndex = ModularHeroAppearance.CanPairShield(weaponIndex) ? sh.VisualShieldIndex : 0;
                ApplyArmorVisualsFromTier(ar);
                backIndex = branch == Branch.Cavalry ? 1 : 0;
                heightScale = ar.Heavy ? 1.04f : 0.99f;
                widthScale = ar.Heavy ? 1.06f : 0.98f;
                hasCustomLook = true;
                hasModularGear = true;
            }
            else
            {
                EnsureModularGearMigrated();
            }

            // NEVER overwrite customized modular appearance slots when updateLook == false!
            var mb = ComputeModularBreakdown();
            var b = mb.Total;
            hp = b.FinalHp;
            damage = b.FinalDamage;
            defense = b.FinalDefense;
            speedMult = b.FinalSpeedMult;
            range = b.FinalRange;
            branch = b.Branch;
            heavy = b.Heavy;
            return b;
        }

        public void EnsureLookDefaults()
        {
            EnsureEquipDefaults();
            if (hasCustomLook) return;
            hasCustomLook = true;
            helmetIndex = heavy ? 1 : 0;
            torsoIndex = heavy ? 2 : 1;
            shoulderIndex = heavy ? 1 : 0;
            legIndex = heavy ? 1 : 0;
            backIndex = branch == Branch.Cavalry ? 1 : 0;
            paletteIndex = colorIndex % 6;
            heightScale = heavy ? 1.04f : 0.99f;
            widthScale = heavy ? 1.06f : 0.98f;
            horseTintIndex = colorIndex;
        }

        public ModularHeroRecipe ToHeroRecipe()
        {
            EnsureLookDefaults();
            var r = new ModularHeroRecipe
            {
                heroName = name,
                gender = Mathf.Clamp(gender, 0, 1),
                headIndex = headIndex,
                hairIndex = hairIndex,
                beardIndex = beardIndex,
                helmetIndex = helmetIndex,
                torsoIndex = torsoIndex,
                shoulderIndex = shoulderIndex,
                armUpperIndex = armUpperIndex,
                armLowerIndex = armLowerIndex,
                handIndex = handIndex,
                hipsIndex = hipsIndex,
                legIndex = legIndex,
                backIndex = backIndex,
                extraHelmIndex = extraHelmIndex,
                extraBackIndex = extraBackIndex,
                weaponIndex = weaponIndex,
                shieldIndex = shieldIndex,
                paletteIndex = paletteIndex,
                tintIndex = 0, // Keep skin/face/metal highlights natural; dye applies strongly to cape & shoulders
                capeTintIndex = colorIndex > 0 ? Mathf.Clamp(colorIndex, 0, HeroWorkshopData.ColorValues.Length - 1) : 0,
                weaponTintIndex = 0,
                heightScale = heightScale,
                widthScale = widthScale
            };
            r.Clamp();
            return r;
        }

        public void Clamp()
        {
            if (string.IsNullOrEmpty(name)) name = "自定义兵";
            personTier = Mathf.Clamp(personTier <= 0 ? 1 : personTier, 1, 3);
            hp = Mathf.Clamp(hp, 45f, 360f);
            damage = Mathf.Clamp(damage, 8f, 70f);
            defense = Mathf.Clamp(defense, 0f, 120f);
            speedMult = Mathf.Clamp(speedMult, 0.70f, 1.75f);
            range = Mathf.Clamp(range, 2.2f, 48f);
            colorIndex = Mathf.Clamp(colorIndex, 0, ColorNames.Length - 1);
            horseTintIndex = Mathf.Clamp(horseTintIndex, 0, ColorNames.Length - 1);
            horseArmorTier = Mathf.Clamp(horseArmorTier, 0, EquipmentCatalog.HorseArmors.Length - 1);
            heightScale = Mathf.Clamp(heightScale <= 0.1f ? 1f : heightScale, 0.88f, 1.18f);
            widthScale = Mathf.Clamp(widthScale <= 0.1f ? 1f : widthScale, 0.88f, 1.22f);
            weaponIndex = Mathf.Clamp(weaponIndex, 0, 32);
            shieldIndex = ModularHeroAppearance.CanPairShield(weaponIndex) ? Mathf.Clamp(shieldIndex, 0, 10) : 0;
            gender = Mathf.Clamp(gender, 0, 1);
            headIndex = Mathf.Max(0, headIndex);
            hairIndex = Mathf.Max(0, hairIndex);
            beardIndex = Mathf.Max(0, beardIndex);
            armUpperIndex = Mathf.Max(0, armUpperIndex);
            armLowerIndex = Mathf.Max(0, armLowerIndex);
            handIndex = Mathf.Max(0, handIndex);
            hipsIndex = Mathf.Max(0, hipsIndex);
            extraHelmIndex = Mathf.Clamp(extraHelmIndex, 0, 11);
            extraBackIndex = Mathf.Clamp(extraBackIndex, 0, 2);
            paletteIndex = Mathf.Max(0, paletteIndex);
            if ((int)templateKind < 0 || (int)templateKind >= CampaignConstants.TroopKindCount)
                templateKind = DefaultTemplateFor(branch);
        }

        public static TroopKind DefaultTemplateFor(Branch b) => b switch
        {
            Branch.Cavalry => TroopKind.Lancer,
            Branch.Archer => TroopKind.Archer,
            _ => TroopKind.Guard
        };
    }

    [Serializable]
    public sealed class CustomTroopLibrary
    {
        private const string PrefKey = "RiverMarch.Workshop.Troops.2";
        public const int SlotCount = 4;      // Default & Lab deploy slot count
        public const int MinSlotCount = 1;
        public const int MaxSlotCount = 16;

        public CustomTroopDef[] slots = CreateDefaults();

        public void Ensure()
        {
            if (slots == null || slots.Length == 0)
            {
                slots = CreateDefaults();
                return;
            }
            if (slots.Length > MaxSlotCount)
            {
                Array.Resize(ref slots, MaxSlotCount);
            }
            var defaults = CreateDefaults();
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null) slots[i] = defaults[i % defaults.Length];
                slots[i].Clamp();
            }
        }

        public int AddTroop(string troopName = null, Branch branch = Branch.Infantry, int personTier = 1)
        {
            Ensure();
            if (slots.Length >= MaxSlotCount) return -1;
            var d = new CustomTroopDef
            {
                name = string.IsNullOrWhiteSpace(troopName) ? $"新兵种{slots.Length + 1}" : troopName.Trim(),
                branch = branch,
                templateKind = CustomTroopDef.DefaultTemplateFor(branch),
                colorIndex = (slots.Length + 1) % CustomTroopDef.ColorNames.Length,
                horseTintIndex = (slots.Length + 1) % CustomTroopDef.ColorNames.Length,
                personTier = Mathf.Clamp(personTier, 1, 3)
            };
            d.EnsureEquipDefaults();
            // Applying a template seeds its default tier. Honour the tier chosen for this new slot.
            d.personTier = Mathf.Clamp(personTier, 1, 3);
            d.EnsureLookDefaults();
            d.SyncFromEquipment(updateLook: true);
            Array.Resize(ref slots, slots.Length + 1);
            slots[slots.Length - 1] = d;
            return slots.Length - 1;
        }

        public int DuplicateTroop(int index)
        {
            Ensure();
            if (slots.Length >= MaxSlotCount || index < 0 || index >= slots.Length) return -1;
            var copy = slots[index] != null ? slots[index].Clone() : null;
            if (copy == null) return -1;
            copy.name = string.IsNullOrWhiteSpace(copy.name) ? $"兵种{slots.Length + 1}" : copy.name + "·改";
            copy.Clamp();
            Array.Resize(ref slots, slots.Length + 1);
            slots[slots.Length - 1] = copy;
            return slots.Length - 1;
        }

        public bool DeleteTroop(int index)
        {
            Ensure();
            if (slots.Length <= MinSlotCount || index < 0 || index >= slots.Length) return false;
            var list = new System.Collections.Generic.List<CustomTroopDef>(slots);
            list.RemoveAt(index);
            slots = list.ToArray();
            return true;
        }

        public void ResetDefaults()
        {
            slots = CreateDefaults();
        }

        public void Save()
        {
            Ensure();
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public static CustomTroopLibrary Load()
        {
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (json.Length == 0) return new CustomTroopLibrary();
            try
            {
                var lib = JsonUtility.FromJson<CustomTroopLibrary>(json) ?? new CustomTroopLibrary();
                lib.Ensure();
                return lib;
            }
            catch (Exception)
            {
                return new CustomTroopLibrary();
            }
        }

        private static CustomTroopDef[] CreateDefaults()
        {
            var arr = new[]
            {
                new CustomTroopDef { name = "圣冠重盾卫", branch = Branch.Infantry, templateKind = TroopKind.Guard,         colorIndex = 3, horseTintIndex = 3, personTier = 2 },
                new CustomTroopDef { name = "圣冠狮心骑", branch = Branch.Cavalry,  templateKind = TroopKind.Tiger,    colorIndex = 4, horseTintIndex = 4, personTier = 3 },
                new CustomTroopDef { name = "曜石重弩卫", branch = Branch.Archer,   templateKind = TroopKind.HeavyCrossbow, colorIndex = 2, horseTintIndex = 2, personTier = 2 },
                new CustomTroopDef { name = "绯岚流云骑", branch = Branch.Cavalry,  templateKind = TroopKind.WhiteHorse,    colorIndex = 1, horseTintIndex = 1, personTier = 3 },
            };
            for (int i = 0; i < arr.Length; i++)
            {
                arr[i].EnsureEquipDefaults();
                arr[i].SyncFromEquipment(updateLook: true);
            }
            return arr;
        }
    }
}

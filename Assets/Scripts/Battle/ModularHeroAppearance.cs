using System;
using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    [Serializable]
    public sealed class ModularHeroRecipe
    {
        private const string PrefKey = "RiverMarch.Forge.Recipe.1";

        public int gender;          // 0 = Male, 1 = Female
        public string heroName = "自由领主";
        public int headIndex;
        public int hairIndex = 1;
        public int beardIndex;
        public int eyebrowIndex;
        public int helmetIndex;     // 0 = None (show hair), >=1 = Helmet (hide hair)
        public int torsoIndex;      // 0 = Base unarmored tunic for 捏脸; >=1 = Equipped armor
        public int shoulderIndex;   // 0 = None (unarmored)
        public int armUpperIndex;
        public int armLowerIndex;
        public int handIndex;
        public int hipsIndex;
        public int legIndex;
        public int backIndex;       // Cape / back attachment (0 = None)
        public int weaponIndex;     // 0 = Unarmed (empty hands)
        public int shieldIndex;     // 0 = None
        public int paletteIndex;    // 0..11 (Synty 01_A..04_C textures)
        public int tintIndex;       // 0 = None, 1..4 Armor/body mineral tint
        public int capeTintIndex;   // 0 = None, 1..4 Cape & shoulder pad tint
        public int weaponTintIndex; // 0 = None, 1..4 Weapon & shield tint
        public int extraHelmIndex;  // 0 = None, 1..11 = MultiCiv helmets/crowns (Ancient Empire / Kingdom)
        public int extraBackIndex;  // 0 = None, 1..2  = Quivers (Kingdom)
        public int[] gripMillimeters = new int[33];
        public bool disablePoseIK;
        public float heightScale = 1.0f;
        public float widthScale = 1.0f;

        public ModularHeroRecipe Clone()
        {
            var copy = (ModularHeroRecipe)MemberwiseClone();
            if (gripMillimeters != null)
            {
                copy.gripMillimeters = new int[gripMillimeters.Length];
                Array.Copy(gripMillimeters, copy.gripMillimeters, gripMillimeters.Length);
            }
            else
            {
                copy.gripMillimeters = new int[33];
            }
            return copy;
        }

        public void Clamp()
        {
            if (gripMillimeters == null || gripMillimeters.Length != 33) Array.Resize(ref gripMillimeters, 33);
            for (int i = 0; i < gripMillimeters.Length; i++)
                gripMillimeters[i] = Mathf.Clamp(gripMillimeters[i], -40, 40);
            weaponIndex = Mathf.Clamp(weaponIndex, 0, 32);
            shieldIndex = ModularHeroAppearance.CanPairShield(weaponIndex) ? Mathf.Clamp(shieldIndex, 0, 10) : 0;
            extraHelmIndex = Mathf.Clamp(extraHelmIndex, 0, 11);
            extraBackIndex = Mathf.Clamp(extraBackIndex, 0, 2);
            gender = Mathf.Clamp(gender, 0, 1);
            if (string.IsNullOrEmpty(heroName)) heroName = "自由领主";
            heightScale = Mathf.Clamp(heightScale, 0.88f, 1.18f);
            widthScale = Mathf.Clamp(widthScale, 0.88f, 1.22f);
            paletteIndex = Mathf.Max(0, paletteIndex);
            tintIndex = Mathf.Clamp(tintIndex, 0, HeroWorkshopData.ColorValues.Length - 1);
            capeTintIndex = Mathf.Clamp(capeTintIndex, 0, HeroWorkshopData.ColorValues.Length - 1);
            weaponTintIndex = Mathf.Clamp(weaponTintIndex, 0, HeroWorkshopData.ColorValues.Length - 1);
        }

        public void Save()
        {
            Clamp();
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public static ModularHeroRecipe Load()
        {
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (json.Length == 0) return new ModularHeroRecipe();
            try
            {
                var r = JsonUtility.FromJson<ModularHeroRecipe>(json) ?? new ModularHeroRecipe();
                r.Clamp();
                return r;
            }
            catch (Exception)
            {
                return new ModularHeroRecipe();
            }
        }
    }

    /// <summary>
    /// Single source of truth mapping Lab/Campaign gear selections to exact ModularHero meshes
    /// and WarHorseVisual mount/barding tiers. Shared by ItemIconBakerSetup, LabMenu, HeroPortraitService,
    /// HeroCombatController, and BattleVerticalSlice so 3D previews match in-battle hero gear 1:1.
    /// </summary>
    public static class LabGearVisualMap
    {
        public static readonly int[] ArmorTorsoIndices = { 4, 25, 9 };    // Tunic(青布行衣), Scale(玄鳞重甲), Coat(锦纹战袍)
        public static readonly int[] ArmorShoulderIndices = { 0, 11, 5 };
        public static readonly int[] BootLegIndices = { 2, 6, 12 };      // Shoes(麻履), Boots(踏云靴), Wraps(轻捷绑腿)
        public static readonly string[] BreedMountIds =
        {
            "mount_t1b", "mount_t1", "mount_t3", "mount_t4",
            "mount_t3c", "mount_t4b", "mount_sp3", "mount_sp"
        };

        public static int TorsoForGear(RiverMarch.Campaign.GearId armor) => armor switch
        {
            RiverMarch.Campaign.GearId.Scale => ArmorTorsoIndices[1],
            RiverMarch.Campaign.GearId.Coat  => ArmorTorsoIndices[2],
            _                                => ArmorTorsoIndices[0]
        };

        public static int ShoulderForGear(RiverMarch.Campaign.GearId armor) => armor switch
        {
            RiverMarch.Campaign.GearId.Scale => ArmorShoulderIndices[1],
            RiverMarch.Campaign.GearId.Coat  => ArmorShoulderIndices[2],
            _                                => ArmorShoulderIndices[0]
        };

        public static int LegForGear(RiverMarch.Campaign.GearId boots) => boots switch
        {
            RiverMarch.Campaign.GearId.Boots => BootLegIndices[1],
            RiverMarch.Campaign.GearId.Wraps => BootLegIndices[2],
            _                                => BootLegIndices[0]
        };

        public static string MountIdForBreed(int breed) =>
            BreedMountIds[Mathf.Clamp(breed, 0, BreedMountIds.Length - 1)];

        public static int HorseArmorTierForLab(int armorIndex) => armorIndex switch
        {
            0 => 1, // 轻鞍布
            1 => 3, // 皮革马甲
            _ => 5  // 铁鳞马甲
        };

        public static void ApplyToRecipe(ModularHeroRecipe recipe, RiverMarch.Campaign.Outfit outfit)
        {
            if (recipe == null || outfit == null) return;
            recipe.torsoIndex = TorsoForGear(outfit.armor);
            recipe.shoulderIndex = ShoulderForGear(outfit.armor);
            recipe.legIndex = LegForGear(outfit.boots);
        }

        // The creator's base body uses slot zero. Only dress empty slots on the in-scene copy.
        public static void FillMissingClothing(ModularHeroRecipe recipe, Outfit outfit = null)
        {
            if (recipe.torsoIndex == 0) recipe.torsoIndex = TorsoForGear(outfit?.armor ?? GearId.Tunic);
            if (recipe.legIndex == 0) recipe.legIndex = LegForGear(outfit?.boots ?? GearId.Shoes);
            if (recipe.hipsIndex == 0) recipe.hipsIndex = recipe.torsoIndex;
            if (recipe.armUpperIndex == 0) recipe.armUpperIndex = 2;
            if (recipe.armLowerIndex == 0) recipe.armLowerIndex = 2;
        }

        /// <summary>
        /// Ensures a hero entering custom battle / Lab preview wears a FULL armored combat kit
        /// (helmet, vambraces, gauntlets, tassets/hips, cape, weapon & shield) instead of bare skin,
        /// while preserving any custom slot the player already picked in CharacterForge (&gt; 0).
        /// Does NOT mutate saved CharacterForge PlayerPrefs on disk.
        /// </summary>
        public static void ApplyCombatKitToRecipe(ModularHeroRecipe recipe, RiverMarch.Campaign.Outfit outfit)
        {
            if (recipe == null || outfit == null) return;
            ApplyToRecipe(recipe, outfit);
            bool heavy = outfit.armor == RiverMarch.Campaign.GearId.Scale;
            bool coat = outfit.armor == RiverMarch.Campaign.GearId.Coat;

            if (recipe.helmetIndex == 0 && recipe.extraHelmIndex == 0)
                recipe.helmetIndex = heavy ? 17 : (coat ? 3 : 16);
            if (recipe.armUpperIndex == 0)
                recipe.armUpperIndex = heavy ? 8 : (coat ? 5 : 2);
            if (recipe.armLowerIndex == 0)
                recipe.armLowerIndex = heavy ? 7 : (coat ? 4 : 2);
            if (recipe.handIndex == 0)
                recipe.handIndex = heavy ? 5 : (coat ? 3 : 2);
            if (recipe.hipsIndex == 0)
                recipe.hipsIndex = heavy ? 25 : (coat ? 9 : 4);
            if (recipe.backIndex == 0 && (heavy || coat))
                recipe.backIndex = heavy ? 3 : 2;
            if (recipe.weaponIndex == 0)
            {
                recipe.weaponIndex = heavy ? 9 : (coat ? 8 : 1);
                recipe.shieldIndex = heavy ? 3 : (coat ? 2 : 1);
            }

            // Override with equipped Campaign 3D Armory weapon / shield / armor when explicitly set!
            if (!string.IsNullOrEmpty(outfit.weaponId))
            {
                var wDef = RiverMarch.Campaign.EquipmentCatalog.FindWeapon(outfit.weaponId);
                if (wDef.VisualWeaponIndex > 0) recipe.weaponIndex = wDef.VisualWeaponIndex;
                if (wDef.TwoHanded) recipe.shieldIndex = 0;
            }
            if (!string.IsNullOrEmpty(outfit.shieldId))
            {
                if (outfit.shieldId == "none")
                {
                    recipe.shieldIndex = 0;
                }
                else
                {
                    var sDef = RiverMarch.Campaign.EquipmentCatalog.FindShield(outfit.shieldId);
                    bool twoHand = !string.IsNullOrEmpty(outfit.weaponId)
                        && RiverMarch.Campaign.EquipmentCatalog.FindWeapon(outfit.weaponId).TwoHanded;
                    recipe.shieldIndex = twoHand ? 0 : sDef.VisualShieldIndex;
                }
            }
            if (!string.IsNullOrEmpty(outfit.armorId))
            {
                var aDef = RiverMarch.Campaign.EquipmentCatalog.FindArmor(outfit.armorId);
                int tier = (int)aDef.Tier;
                recipe.torsoIndex = tier switch { 1 => 3, 2 => 8, 3 => 15, 4 => 21, 5 => 25, _ => 28 };
                recipe.shoulderIndex = tier switch { 1 => 0, 2 => 3, 3 => 8, 4 => 14, 5 => 18, _ => 20 };
                recipe.helmetIndex = tier switch { 1 => 0, 2 => 4, 3 => 10, 4 => 16, 5 => 17, _ => 18 };
                recipe.legIndex = tier switch { 1 => 2, 2 => 5, 3 => 10, 4 => 14, 5 => 17, _ => 19 };
                if (tier >= 4) recipe.backIndex = Math.Max(recipe.backIndex, tier >= 6 ? 12 : 4);
            }
            recipe.Clamp();
        }
    }

    [Serializable]
    public sealed class ModularHeroPresetLibrary
    {
        private const string PresetsKey = "RiverMarch.Forge.Presets.1";
        private const string ActiveSlotKey = "RiverMarch.Forge.ActiveSlot.1";
        public const int SlotCount = 4;

        public ModularHeroRecipe[] slots = CreateDefaults();

        public static ModularHeroRecipe[] CreateDefaults()
        {
            var arr = new ModularHeroRecipe[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                arr[i] = new ModularHeroRecipe { heroName = i == 0 ? "自由领主" : $"自定义 {i + 1}" };
            return arr;
        }

        public void Ensure()
        {
            if (slots == null || slots.Length != SlotCount)
            {
                var old = slots;
                slots = CreateDefaults();
                if (old != null)
                    for (int i = 0; i < Mathf.Min(old.Length, SlotCount); i++)
                        if (old[i] != null) slots[i] = old[i];
            }
            for (int i = 0; i < SlotCount; i++)
            {
                if (slots[i] == null) slots[i] = new ModularHeroRecipe { heroName = $"自定义 {i + 1}" };
                slots[i].Clamp();
            }
        }

        public static int GetActiveSlot() => Mathf.Clamp(PlayerPrefs.GetInt(ActiveSlotKey, 0), 0, SlotCount - 1);

        public static void SetActiveSlot(int slot)
        {
            PlayerPrefs.SetInt(ActiveSlotKey, Mathf.Clamp(slot, 0, SlotCount - 1));
            PlayerPrefs.Save();
        }

        public void SaveSlot(int slot, ModularHeroRecipe recipe)
        {
            Ensure();
            slot = Mathf.Clamp(slot, 0, SlotCount - 1);
            var copy = recipe != null ? recipe.Clone() : new ModularHeroRecipe();
            copy.Clamp();
            slots[slot] = copy;
            SetActiveSlot(slot);
            copy.Save();
            PlayerPrefs.SetString(PresetsKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public ModularHeroRecipe LoadSlot(int slot)
        {
            Ensure();
            slot = Mathf.Clamp(slot, 0, SlotCount - 1);
            SetActiveSlot(slot);
            var r = slots[slot] != null ? slots[slot].Clone() : new ModularHeroRecipe();
            r.Clamp();
            r.Save();
            return r;
        }

        public static ModularHeroPresetLibrary Load()
        {
            string json = PlayerPrefs.GetString(PresetsKey, "");
            if (json.Length == 0)
            {
                var lib = new ModularHeroPresetLibrary();
                lib.slots[0] = ModularHeroRecipe.Load();
                return lib;
            }
            try
            {
                var lib = JsonUtility.FromJson<ModularHeroPresetLibrary>(json) ?? new ModularHeroPresetLibrary();
                lib.Ensure();
                return lib;
            }
            catch (Exception)
            {
                return new ModularHeroPresetLibrary();
            }
        }
    }

    /// <summary>
    /// Modular character assembler for POLYGON Modular Fantasy Hero Characters (v1.23).
    /// Toggles SkinnedMeshRenderer slots by gender & index, hides hair under closed helmets,
    /// swaps weapons/shields on hand bones, and applies palette textures + MaterialPropertyBlock tints.
    /// </summary>
    public sealed partial class ModularHeroAppearance : MonoBehaviour
    {
        public Texture2D[] palettes;
        public GameObject[] weapons;
        public GameObject[] shields;
        public Material[] weaponMaterials;
        public Material[] shieldMaterials;
        public string[] weaponNames;
        public string[] shieldNames;
        public GameObject[] extraHelms;
        public Material[] extraHelmMaterials;
        public string[] extraHelmNames;
        public GameObject[] extraBacks;
        public Material[] extraBackMaterials;
        public string[] extraBackNames;

        public int CountExtraHelms => (extraHelms?.Length ?? 0) + 1;
        public int CountExtraBacks => (extraBacks?.Length ?? 0) + 1;

        public static bool CanPairShield(int weaponIndex) =>
            weaponIndex is 1 or 6 or 7 or 8 or 9 or 10 or 21 or 23 or 26 or 30 or 31 or 32;

        public Material GetWeaponMaterial(int oneBasedIdx) =>
            weaponMaterials != null && oneBasedIdx > 0 && oneBasedIdx - 1 < weaponMaterials.Length
                ? weaponMaterials[oneBasedIdx - 1]
                : null;

        public Material GetShieldMaterial(int oneBasedIdx) =>
            shieldMaterials != null && oneBasedIdx > 0 && oneBasedIdx - 1 < shieldMaterials.Length
                ? shieldMaterials[oneBasedIdx - 1]
                : null;

        private readonly List<SkinnedMeshRenderer> _maleHeads = new();
        private readonly List<SkinnedMeshRenderer> _femaleHeads = new();
        private readonly List<SkinnedMeshRenderer> _hair = new();
        private readonly List<SkinnedMeshRenderer> _beards = new();
        private readonly List<SkinnedMeshRenderer> _maleEyebrows = new();
        private readonly List<SkinnedMeshRenderer> _femaleEyebrows = new();
        private readonly List<SkinnedMeshRenderer> _helmets = new();
        private readonly List<SkinnedMeshRenderer> _maleTorso = new();
        private readonly List<SkinnedMeshRenderer> _femaleTorso = new();
        private readonly List<SkinnedMeshRenderer> _shoulderL = new();
        private readonly List<SkinnedMeshRenderer> _shoulderR = new();
        private readonly List<SkinnedMeshRenderer> _maleArmUL = new();
        private readonly List<SkinnedMeshRenderer> _maleArmUR = new();
        private readonly List<SkinnedMeshRenderer> _femaleArmUL = new();
        private readonly List<SkinnedMeshRenderer> _femaleArmUR = new();
        private readonly List<SkinnedMeshRenderer> _maleArmLL = new();
        private readonly List<SkinnedMeshRenderer> _maleArmLR = new();
        private readonly List<SkinnedMeshRenderer> _femaleArmLL = new();
        private readonly List<SkinnedMeshRenderer> _femaleArmLR = new();
        private readonly List<SkinnedMeshRenderer> _maleHandL = new();
        private readonly List<SkinnedMeshRenderer> _maleHandR = new();
        private readonly List<SkinnedMeshRenderer> _femaleHandL = new();
        private readonly List<SkinnedMeshRenderer> _femaleHandR = new();
        private readonly List<SkinnedMeshRenderer> _maleHips = new();
        private readonly List<SkinnedMeshRenderer> _femaleHips = new();
        private readonly List<SkinnedMeshRenderer> _maleLegL = new();
        private readonly List<SkinnedMeshRenderer> _maleLegR = new();
        private readonly List<SkinnedMeshRenderer> _femaleLegL = new();
        private readonly List<SkinnedMeshRenderer> _femaleLegR = new();
        private readonly List<SkinnedMeshRenderer> _backAttach = new();
        private readonly List<SkinnedMeshRenderer> _kneePlates = new();
        private readonly List<SkinnedMeshRenderer> _elbowPlates = new();

        private readonly List<SkinnedMeshRenderer> _allParts = new();
        private Transform _handR;
        private Transform _handL;
        private Transform _headBone;
        private Transform _spineBone;
        private Transform _quiverSocket;
        private GameObject _activeWeapon;
        private RangedGrip _rangeGrip;
        internal float DrawProgress { get; set; }
        internal bool DrawingArrow { get; set; }
        private GameObject _activeShield;
        private GameObject _activeExtraHelm;
        private GameObject _activeExtraBack;
        private bool _indexed;
        private MaterialPropertyBlock _mpb;

        public ModularHeroRecipe Current { get; private set; } = new();

        // Counts exposed for UI display
        public int CountHeads(int g) => g == 0 ? _maleHeads.Count : _femaleHeads.Count;
        public int CountHair => _hair.Count + 1;
        public int CountBeards => _beards.Count + 1;
        public int CountEyebrows(int g) => Mathf.Max(1, g == 0 ? _maleEyebrows.Count : _femaleEyebrows.Count);
        public int CountHelmets => _helmets.Count + 1;
        public int CountTorso(int g) => g == 0 ? _maleTorso.Count : _femaleTorso.Count;
        public int CountShoulders => Mathf.Max(1, Mathf.Min(_shoulderL.Count, _shoulderR.Count) + 1);
        public int CountArmUpper(int g) => g == 0 ? Mathf.Min(_maleArmUL.Count, _maleArmUR.Count) : Mathf.Min(_femaleArmUL.Count, _femaleArmUR.Count);
        public int CountArmLower(int g) => g == 0 ? Mathf.Min(_maleArmLL.Count, _maleArmLR.Count) : Mathf.Min(_femaleArmLL.Count, _femaleArmLR.Count);
        public int CountHands(int g) => g == 0 ? Mathf.Min(_maleHandL.Count, _maleHandR.Count) : Mathf.Min(_femaleHandL.Count, _femaleHandR.Count);
        public int CountHips(int g) => g == 0 ? _maleHips.Count : _femaleHips.Count;
        public int CountLegs(int g) => g == 0 ? Mathf.Min(_maleLegL.Count, _maleLegR.Count) : Mathf.Min(_femaleLegL.Count, _femaleLegR.Count);
        public int CountBack => _backAttach.Count + 1;
        public int CountWeapons => (weapons?.Length ?? 0) + 1;
        public int CountShields => (shields?.Length ?? 0) + 1;
        public int CountPalettes => Mathf.Max(1, palettes?.Length ?? 0);

        public void EnsureIndexed()
        {
            if (_indexed) return;
            _indexed = true;
            // The source also includes a loose, unskinned hair sample outside the selectable set.
            foreach (var loose in GetComponentsInChildren<MeshRenderer>(true))
                if (loose.name == "Chr_Hair_29") loose.gameObject.SetActive(false);
            if (weaponNames != null && weaponNames.Length >= 6) weaponNames[5] = "单手锤";
            _mpb = new MaterialPropertyBlock();

            var smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Array.Sort(smrs, (a, b) => string.CompareOrdinal(a.name, b.name));
            for (int i = 0; i < smrs.Length; i++)
            {
                var r = smrs[i];
                string n = r.name;
                _allParts.Add(r);
                r.gameObject.SetActive(false);

                if (n.Contains("Chr_Head_Male")) _maleHeads.Add(r);
                else if (n.Contains("Chr_Head_Female")) _femaleHeads.Add(r);
                else if (n.Contains("Chr_Hair_")) _hair.Add(r);
                else if (n.Contains("Chr_FacialHair_")) _beards.Add(r);
                else if (n.Contains("Chr_Eyebrow_Male")) _maleEyebrows.Add(r);
                else if (n.Contains("Chr_Eyebrow_Female")) _femaleEyebrows.Add(r);
                else if (n.Contains("Chr_Helmet_") || n.Contains("Chr_HeadCoverings_")) _helmets.Add(r);
                else if (n.Contains("Chr_Torso_Male")) _maleTorso.Add(r);
                else if (n.Contains("Chr_Torso_Female")) _femaleTorso.Add(r);
                else if (n.Contains("Chr_ShoulderAttachLeft_")) _shoulderL.Add(r);
                else if (n.Contains("Chr_ShoulderAttachRight_")) _shoulderR.Add(r);
                else if (n.Contains("Chr_ArmUpperLeft_Male")) _maleArmUL.Add(r);
                else if (n.Contains("Chr_ArmUpperRight_Male")) _maleArmUR.Add(r);
                else if (n.Contains("Chr_ArmUpperLeft_Female")) _femaleArmUL.Add(r);
                else if (n.Contains("Chr_ArmUpperRight_Female")) _femaleArmUR.Add(r);
                else if (n.Contains("Chr_ArmLowerLeft_Male")) _maleArmLL.Add(r);
                else if (n.Contains("Chr_ArmLowerRight_Male")) _maleArmLR.Add(r);
                else if (n.Contains("Chr_ArmLowerLeft_Female")) _femaleArmLL.Add(r);
                else if (n.Contains("Chr_ArmLowerRight_Female")) _femaleArmLR.Add(r);
                else if (n.Contains("Chr_HandLeft_Male")) _maleHandL.Add(r);
                else if (n.Contains("Chr_HandRight_Male")) _maleHandR.Add(r);
                else if (n.Contains("Chr_HandLeft_Female")) _femaleHandL.Add(r);
                else if (n.Contains("Chr_HandRight_Female")) _femaleHandR.Add(r);
                else if (n.Contains("Chr_Hips_Male")) _maleHips.Add(r);
                else if (n.Contains("Chr_Hips_Female")) _femaleHips.Add(r);
                else if (n.Contains("Chr_LegLeft_Male")) _maleLegL.Add(r);
                else if (n.Contains("Chr_LegRight_Male")) _maleLegR.Add(r);
                else if (n.Contains("Chr_LegLeft_Female")) _femaleLegL.Add(r);
                else if (n.Contains("Chr_LegRight_Female")) _femaleLegR.Add(r);
                else if (n.Contains("Chr_BackAttachment_")) _backAttach.Add(r);
                else if (n == "Chr_KneeAttachLeft_08" || n == "Chr_KneeAttachRight_08") _kneePlates.Add(r);
                else if (n == "Chr_ElbowAttachLeft_02" || n == "Chr_ElbowAttachRight_02") _elbowPlates.Add(r);
            }

            // Resolve hand bones reliably by transform name (Synty Generic rig uses Hand_R / Hand_L)
            // with Humanoid API fallback.
            var anim = GetComponentInChildren<Animator>(true);
            if (anim != null && anim.avatar != null && anim.isHuman)
            {
                _handR = anim.GetBoneTransform(HumanBodyBones.RightHand);
                _handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                _headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                _spineBone = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine);
            }
            if (_handR == null || _handL == null || _headBone == null || _spineBone == null)
            {
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name;
                    if (_handR == null && (n == "Hand_R" || n == "RightHand" || n == "hand_r" || n == "mixamorig:RightHand"))
                        _handR = t;
                    else if (_handL == null && (n == "Hand_L" || n == "LeftHand" || n == "hand_l" || n == "mixamorig:LeftHand"))
                        _handL = t;
                    else if (_headBone == null && (n == "Head" || n == "head" || n == "mixamorig:Head"))
                        _headBone = t;
                    else if (_spineBone == null && (n == "Spine_03" || n == "Spine_02" || n == "Chest" || n == "mixamorig:Spine2"))
                        _spineBone = t;
                }
            }
        }

        // Remove source props once, before either hand receives new gear. A bow uses the shield hand.
        private static void ClearBakedProps(Transform socket)
        {
            if (!socket) return;
            for (int i = socket.childCount - 1; i >= 0; i--)
            {
                var child = socket.GetChild(i);
                string n = child.name;
                if (!(n.StartsWith("NW_", StringComparison.Ordinal) || n.StartsWith("SM_Wep_", StringComparison.Ordinal)
                    || n.StartsWith("SM_Prop_", StringComparison.Ordinal) || n.StartsWith("AE_", StringComparison.Ordinal)
                    || n.StartsWith("VK_", StringComparison.Ordinal))) continue;
                child.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
        }

        public void EnsureIdlePose()
        {
            var anim = GetComponentInChildren<Animator>(true);
            if (anim == null || anim.runtimeAnimatorController == null) return;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _previewAttack = 0;
            anim.speed = PreviewPaused ? 0f : PreviewRate;
            DrawingArrow = false;
            DrawProgress = 0f;
            SetRider(false);
            string idleState = ResolveMotion(anim, "idle");
            if (!anim.HasState(0, Animator.StringToHash(idleState))) idleState = "idle";
            anim.Play(idleState, 0, 0f);
            anim.Update(0.05f);
        }

        public enum WeaponClass
        {
            Unarmed = 0,
            OneHandSword = 1,
            TwoHandHeavy = 2,
            Polearm = 3,
            Bow = 4
        }

        public WeaponClass GetWeaponClass() => ClassFor(Current?.weaponIndex ?? 1);

        public static WeaponClass ClassFor(int index)
        {
            var weapon = ModularGearCatalog.GetWeapon(index);
            return weapon.Archetype switch
            {
                WeaponArchetype.Unarmed => WeaponClass.Unarmed,
                WeaponArchetype.Spear => WeaponClass.Polearm,
                WeaponArchetype.Bow or WeaponArchetype.Crossbow => WeaponClass.Bow,
                _ => weapon.TwoHanded ? WeaponClass.TwoHandHeavy : WeaponClass.OneHandSword
            };
        }

        public string GetIdleState() => GetWeaponClass() switch
        {
            WeaponClass.Unarmed => "unarmed_idle",
            WeaponClass.OneHandSword => Current.shieldIndex > 0 ? "shield_ready" : "solo_idle",
            WeaponClass.TwoHandHeavy => Current.weaponIndex is 2 or 11 or 12 or 26 or 27 ? "blade_idle" : "heavy_idle",
            WeaponClass.Polearm => "lance_idle",
            WeaponClass.Bow => "bow_aim",
            _ => "idle"
        };

        public string GetWalkState() => GetWeaponClass() switch
        {
            WeaponClass.Unarmed => "unarmed_walk",
            WeaponClass.OneHandSword => "sword_walk",
            WeaponClass.TwoHandHeavy => Current.weaponIndex is 2 or 11 or 12 or 26 or 27 ? "blade_walk" : "heavy_walk",
            WeaponClass.Polearm => "lance_walk",
            WeaponClass.Bow => "bow_aim",
            _ => "walk"
        };

        public string GetRunState() => GetWeaponClass() switch
        {
            WeaponClass.Unarmed => "unarmed_run",
            WeaponClass.OneHandSword => "sword_run",
            WeaponClass.TwoHandHeavy => Current.weaponIndex is 2 or 11 or 12 or 26 or 27 ? "blade_run" : "heavy_run",
            WeaponClass.Polearm => "lance_run",
            WeaponClass.Bow => "bow_aim",
            _ => "charge"
        };

        public string GetAttackState(string requested) => GetWeaponClass() switch
        {
            WeaponClass.Unarmed => requested is "left" or "heavy" or "down" ? "cross" : "jab",
            WeaponClass.OneHandSword when Current.shieldIndex == 0 && requested == "right" => "solo_cut",
            WeaponClass.OneHandSword when Current.shieldIndex > 0 && requested == "right" => "shield_cut",
            WeaponClass.OneHandSword when Current.shieldIndex > 0 && requested == "left" => "shield_strike",
            WeaponClass.OneHandSword => requested switch
            {
                "left" => "sword_slash_2",
                "up" => "sword_slash_3",
                "down" => "sword_slash_4",
                "heavy" => "sword_heavy",
                _ => "sword_slash"
            },
            WeaponClass.TwoHandHeavy when Current.weaponIndex is 2 or 11 or 12 => "blade_slash",
            WeaponClass.TwoHandHeavy => requested switch
            {
                "left" => "heavy_left",
                "up" or "heavy" => "heavy_up",
                "down" => "heavy_down",
                _ => "heavy_right"
            },
            WeaponClass.Polearm => "spear_stab",
            WeaponClass.Bow => "bow_fire",
            _ => requested
        };

        private int _posedWeapon = -1;
        private int _posedShield = -1;
        private Animator _preview;
        private int _previewAttack;
        private HandGrip _rightGrip, _leftGrip;

        // These three Synty finger chains aren't mapped by the Humanoid avatar.
        // Cache the open hand once so closing the fingers never accumulates rotation.
        internal sealed class HandGrip
        {
            public readonly Transform wrist;
            public readonly Vector3 center, shaft, knuckles, palm;
            private readonly Transform[] joints = new Transform[8];
            private readonly Quaternion[] open = new Quaternion[8], closed = new Quaternion[8];

            internal Vector3 Center => wrist.TransformPoint(center);

            internal void Reach(Vector3 goal, Vector3 elbowHint, float weight)
            {
                Transform elbow = wrist.parent;
                Transform shoulder = elbow.parent;
                Vector3 start = shoulder.position, upper = elbow.position - start;
                Vector3 palm = Center;
                float arm = upper.magnitude, forearm = (palm - elbow.position).magnitude;
                Vector3 delta = Vector3.Lerp(palm, goal, weight) - start;
                if (arm < .01f || forearm < .01f || delta.sqrMagnitude < .0001f) return;
                float span = Mathf.Clamp(delta.magnitude, Mathf.Abs(arm - forearm) + .002f, arm + forearm - .002f);
                Vector3 axis = delta.normalized;
                Vector3 bend = Vector3.ProjectOnPlane(Vector3.Lerp(upper.normalized, elbowHint, weight), axis).normalized;
                if (bend.sqrMagnitude < .5f) return;
                float along = (arm * arm - forearm * forearm + span * span) / (2f * span);
                Vector3 next = axis * along + bend * Mathf.Sqrt(Mathf.Max(0f, arm * arm - along * along));
                shoulder.rotation = Quaternion.FromToRotation(upper, next) * shoulder.rotation;
                elbow.rotation = Quaternion.FromToRotation(Center - elbow.position,
                    start + axis * span - elbow.position) * elbow.rotation;
            }

            public HandGrip(Transform hand, bool right)
            {
                wrist = hand;
                var index = FindChain(hand, "IndexFinger_01");
                var fingers = FindChain(hand, "Finger_01");
                var thumb = FindChain(hand, "Thumb_01");
                Vector3 mid = index && fingers ? (index.localPosition + fingers.localPosition) * .5f
                    : (right ? Vector3.right : Vector3.left) * (.1f / Mathf.Max(.001f, Mathf.Abs(hand.lossyScale.x)));
                knuckles = mid.normalized;
                Vector3 across = index && fingers ? index.localPosition - fingers.localPosition
                    : (right ? Vector3.back : Vector3.forward);
                shaft = Vector3.ProjectOnPlane(across, knuckles).normalized;
                palm = Vector3.Cross(knuckles, shaft) * (right ? 1 : -1);
                center = mid * .86f + palm * (mid.magnitude * .41f);
                Curl(index, 0, palm, 56, 77, 50);
                Curl(fingers, 3, palm, 62, 80, 54);
                Curl(thumb, 6, palm - shaft * .85f, 36, 38, 0);
            }

            private static Transform FindChain(Transform hand, string name)
            {
                // FBX import may suffix duplicate left/right bone names.
                for (int i = 0; i < hand.childCount; i++)
                {
                    var child = hand.GetChild(i);
                    if (child.name.StartsWith(name, StringComparison.Ordinal)) return child;
                }
                return null;
            }

            private void Curl(Transform joint, int offset, Vector3 toward, float a, float b, float c)
            {
                for (int i = 0; i < 3 && joint && joint.childCount > 0 && offset+i < joints.Length; i++)
                {
                    Transform next = joint.GetChild(0);
                    var axis = Vector3.Cross(next.localPosition, joint.InverseTransformDirection(wrist.TransformDirection(toward)));
                    int k = offset + i;
                    joints[k] = joint;
                    Quaternion rest = joint.localRotation;
                    // RawAssets 4011 CharacterPose bends each non-thumb phalanx 26.058 degrees.
                    open[k] = k < 6 ? rest * Quaternion.AngleAxis(26.058f, axis.normalized) : rest;
                    closed[k] = rest * Quaternion.AngleAxis(i == 0 ? a : i == 1 ? b : c, axis.normalized);
                    joint = next;
                }
            }

            public void SetClosed(bool grasp)
            {
                if (!Application.isPlaying) return;
                for (int i = 0; i < joints.Length; i++)
                    if (joints[i]) joints[i].localRotation = grasp ? closed[i] : open[i];
            }
        }

        private void LateUpdate()
        {
            UpdateMotionPreview();
            BlendRiderArms();
            AlignEquipment();
        }

        private void AlignEquipment()
        {
            if (Current == null) return;
            int w = Current.weaponIndex;
            var category = GetWeaponClass();
            bool twoHands = category is WeaponClass.TwoHandHeavy or WeaponClass.Polearm;
            _rightGrip?.SetClosed(_activeWeapon != null && w != 19);
            _leftGrip?.SetClosed(_activeShield != null || twoHands || w is 19 or 20);
            if (_activeWeapon)
            {
                bool normalized = _activeWeapon.name.StartsWith("NW_", StringComparison.Ordinal);
                float offset = normalized ? GripOffset(w) : GripHeight(w);
                _rangeGrip?.AdjustHands(transform, DrawingArrow, DrawProgress);
                bool polearm = category == WeaponClass.Polearm && !Current.disablePoseIK &&
                    PolearmGrip.Apply(transform, _activeWeapon.transform, _rightGrip, _leftGrip, MotionAnimator,
                        _riding, Combat.TroopLoadout.IsGlaive(w), offset);
                if (!polearm) PoseWeapon(transform, _activeWeapon.transform, w, _rightGrip, _leftGrip, twoHands, offset);
                _rangeGrip?.ShowRound(DrawingArrow);
            }
            if (_activeShield && _leftGrip != null)
                PoseShield(transform, _activeShield.transform, _leftGrip, GuardWeight());
        }

        // Both the forge and the lightweight battlefield rigs use the same grip frame.
        internal static void PoseWeapon(Transform body, Transform weapon, int index, HandGrip right,
            HandGrip left, bool twoHands, float offset = 0f, Vector3 shotAxis = default)
        {
            if (index is 19 or 20 && shotAxis.sqrMagnitude < .01f) shotAxis = body.forward;
            if (index == 19 && left != null)
            {
                Vector3 up = left.wrist.TransformDirection(left.shaft);
                if (Vector3.Dot(up, body.up) < 0f) up = -up;
                Vector3 bowUp = Vector3.RotateTowards(body.up, up, .33f, 0f);
                weapon.rotation = Quaternion.LookRotation(shotAxis, bowUp);
                weapon.localPosition = left.center - left.wrist.InverseTransformDirection(
                    weapon.up * offset + weapon.forward * .061f) * weapon.localScale.y;
                return;
            }
            if (right == null) return;
            Vector3 axis = right.shaft;
            if (index == 20 && left != null)
            {
                Vector3 barrel = left.wrist.TransformPoint(left.center) - right.wrist.TransformPoint(right.center);
                Vector3 direction = barrel.sqrMagnitude > .025f && Vector3.Dot(shotAxis, barrel) > 0f
                    ? Vector3.RotateTowards(shotAxis, barrel.normalized, .52f, 0f) : shotAxis;
                // The normalized crossbow child is pitched down 90 degrees.
                weapon.rotation = Quaternion.LookRotation(direction, body.up) * Quaternion.Euler(-90f, 0f, 0f);
                weapon.localPosition = right.center - right.wrist.InverseTransformDirection(direction) * (offset * weapon.localScale.z);
                return;
            }
            if (twoHands && left != null)
            {
                Vector3 line = right.wrist.InverseTransformPoint(left.wrist.TransformPoint(left.center)) - right.center;
                if (line.sqrMagnitude > right.center.sqrMagnitude * .25f)
                {
                    // Let the wrist lead when a clip releases the support hand.
                    float agreement = Vector3.Dot(line.normalized, axis);
                    float weight = Mathf.SmoothStep(0f, 1f, Mathf.Abs(agreement) * 3f);
                    axis = Vector3.RotateTowards(axis, (agreement < 0 ? -line : line).normalized, 1.25f * weight, 0f);
                }
            }
            Vector3 edge = Vector3.ProjectOnPlane(right.knuckles, axis);
            if (edge.sqrMagnitude < .001f) edge = Vector3.ProjectOnPlane(right.palm, axis);
            if (edge.sqrMagnitude > .001f && axis.sqrMagnitude > .001f)
                weapon.localRotation = Quaternion.LookRotation(edge, axis);
            weapon.localPosition = right.center - axis * (offset * weapon.localScale.y);
        }

        internal static void PoseShield(Transform body, Transform shield, HandGrip grip, float guard)
        {
            var natural = Quaternion.LookRotation(-grip.palm, grip.shaft);
            var raised = Quaternion.Inverse(grip.wrist.rotation) * body.rotation;
            shield.localRotation = Quaternion.Slerp(natural, raised, guard);
            shield.localPosition = grip.center;
        }

        public static void PoseWeaponForBaker(Transform body, Transform weapon, int index, Transform rightHand, Transform leftHand)
        {
            var right = rightHand != null ? new HandGrip(rightHand, true) : null;
            var left = leftHand != null ? new HandGrip(leftHand, false) : null;
            bool twoHands = ClassFor(index) is WeaponClass.Polearm or WeaponClass.TwoHandHeavy;
            PoseWeapon(body, weapon, index, right, left, twoHands);
        }

        public static void PoseShieldForBaker(Transform body, Transform shield, Transform leftHand, float guard = 0.35f)
        {
            if (leftHand == null) return;
            PoseShield(body, shield, new HandGrip(leftHand, false), guard);
        }

        public void Apply(ModularHeroRecipe recipe)
        {
            if (recipe == null) recipe = new ModularHeroRecipe();
            recipe.Clamp();
            EnsureIndexed();
            Current = recipe;

            for (int i = 0; i < _allParts.Count; i++)
                if (_allParts[i] != null) _allParts[i].gameObject.SetActive(false);

            bool male = recipe.gender == 0;
            bool wearingHelmet = (recipe.helmetIndex > 0 && _helmets.Count > 0) || (recipe.extraHelmIndex > 0 && extraHelms != null && extraHelms.Length > 0);

            ActivateOne(male ? _maleHeads : _femaleHeads, recipe.headIndex);
            ActivateOne(male ? _maleEyebrows : _femaleEyebrows, recipe.eyebrowIndex);

            if (recipe.extraHelmIndex <= 0 && recipe.helmetIndex > 0 && _helmets.Count > 0)
            {
                int selected = Mod(recipe.helmetIndex - 1, _helmets.Count);
                ActivateOne(_helmets, selected);
                // A lower-face mask leaves the scalp exposed.
                if (recipe.hairIndex > 0 && _helmets[selected].name.Contains("HeadCoverings_No_FacialHair_"))
                    ActivateOne(_hair, recipe.hairIndex - 1);
            }
            else if (!wearingHelmet && recipe.hairIndex > 0)
            {
                ActivateOne(_hair, recipe.hairIndex - 1);
            }

            if (male && !wearingHelmet && recipe.beardIndex > 0)
            {
                ActivateOne(_beards, recipe.beardIndex - 1);
            }

            ActivateOne(male ? _maleTorso : _femaleTorso, recipe.torsoIndex);
            ActivateOne(male ? _maleArmUL : _femaleArmUL, recipe.armUpperIndex);
            ActivateOne(male ? _maleArmUR : _femaleArmUR, recipe.armUpperIndex);
            ActivateOne(male ? _maleArmLL : _femaleArmLL, recipe.armLowerIndex);
            ActivateOne(male ? _maleArmLR : _femaleArmLR, recipe.armLowerIndex);
            ActivateOne(male ? _maleHandL : _femaleHandL, recipe.handIndex);
            ActivateOne(male ? _maleHandR : _femaleHandR, recipe.handIndex);
            ActivateOne(male ? _maleHips : _femaleHips, recipe.hipsIndex);
            ActivateOne(male ? _maleLegL : _femaleLegL, recipe.legIndex);
            ActivateOne(male ? _maleLegR : _femaleLegR, recipe.legIndex);

            // Match the overlap on armored sleeves and greaves. Keep bare limbs clear.
            if (recipe.legIndex >= 6)
                foreach (var plate in _kneePlates) plate.gameObject.SetActive(true);
            if (recipe.armLowerIndex >= 6 && recipe.armUpperIndex >= 4)
                foreach (var plate in _elbowPlates) plate.gameObject.SetActive(true);

            if (recipe.shoulderIndex > 0)
            {
                ActivateOne(_shoulderL, recipe.shoulderIndex - 1);
                ActivateOne(_shoulderR, recipe.shoulderIndex - 1);
            }
            if (recipe.backIndex > 0)
            {
                ActivateOne(_backAttach, recipe.backIndex - 1);
            }

            // Scale proportions
            transform.localScale = new Vector3(recipe.widthScale, recipe.heightScale, recipe.widthScale);

            // Independent palette + 3-zone mineral tinting (Armor/Body, Cape/Shoulders, Weapon/Shield)
            Texture2D tex = (palettes != null && palettes.Length > 0)
                ? palettes[Mod(recipe.paletteIndex, palettes.Length)]
                : null;
            Color bodyTint = recipe.tintIndex > 0 ? HeroWorkshopData.ColorValues[recipe.tintIndex] : Color.white;
            Color capeTint = recipe.capeTintIndex > 0 ? HeroWorkshopData.ColorValues[recipe.capeTintIndex] : bodyTint;

            for (int i = 0; i < _allParts.Count; i++)
            {
                var r = _allParts[i];
                if (r == null || !r.gameObject.activeSelf) continue;
                bool isCapeOrShoulder = r.name.Contains("Chr_BackAttachment_") || r.name.Contains("Chr_ShoulderAttach");
                _mpb.Clear();
                if (tex != null) _mpb.SetTexture("_BaseMap", tex);
                _mpb.SetColor("_BaseColor", isCapeOrShoulder ? capeTint : bodyTint);
                r.SetPropertyBlock(_mpb);
            }

            _quiverSocket = _spineBone != null ? _spineBone.Find("QuiverSocket") : null;
            if (_quiverSocket == null)
            {
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "QuiverSocket") { _quiverSocket = t; break; }
                }
            }
            if (_rightGrip == null && _leftGrip == null)
            {
                ClearBakedProps(_handR);
                ClearBakedProps(_handL);
            }
            if (_rightGrip == null && _handR) _rightGrip = new HandGrip(_handR, true);
            if (_leftGrip == null && _handL) _leftGrip = new HandGrip(_handL, false);
            Transform weaponHand = recipe.weaponIndex == 19 && _handL != null ? _handL : _handR;
            _rangeGrip = null;
            DrawProgress = 0f;
            DrawingArrow = false;
            SwapProp(ref _activeWeapon, weaponHand, weapons, weaponMaterials, recipe.weaponIndex);
            if (_activeWeapon && recipe.weaponIndex is 19 or 20 && _rightGrip != null && _leftGrip != null)
                _rangeGrip = new RangedGrip(_activeWeapon.transform, recipe.weaponIndex, _rightGrip, _leftGrip);
            int shield = CanPairShield(recipe.weaponIndex) || recipe.weaponIndex == 0 ? recipe.shieldIndex : 0;
            SwapProp(ref _activeShield, _handL, shields, shieldMaterials, shield);
            SwapAttach(ref _activeExtraHelm, _headBone, extraHelms, extraHelmMaterials, recipe.extraHelmIndex, new Vector3(0f, 0.03f, 0f));
            SwapAttach(ref _activeExtraBack, _quiverSocket != null ? _quiverSocket : _spineBone, extraBacks, extraBackMaterials, recipe.extraBackIndex, Vector3.zero);
            if (_posedWeapon != recipe.weaponIndex || _posedShield != shield)
            {
                _posedWeapon = recipe.weaponIndex;
                _posedShield = shield;
                ApplyWeaponMoveset(shield);
                EnsureIdlePose();
            }
            AlignEquipment();
        }

        private WeaponMovesetDef _activeMoveset;
        public WeaponMovesetDef ActiveMoveset => _activeMoveset;

        public void ApplyWeaponMoveset(int shieldIndex)
        {
            var anim = MotionAnimator;
            if (anim == null) return;
            var lib = WeaponMovesetLibrary.Load();
            if (lib == null) return;
            WeaponMovesetKind kind = WeaponMovesetLibrary.ResolveKind(GetWeaponClass(), shieldIndex);
            WeaponMovesetDef def = lib.Get(kind);
            if (def == null || def.overrideController == null) return;
            _activeMoveset = def;
            if (AnimatorHotSwap.Swap(anim, def.overrideController, PreviewPaused ? 0f : PreviewRate))
            {
                anim.speed = PreviewPaused ? 0f : PreviewRate;
                _arms = -1;
                _riderPose = null;
            }
        }

        private void SwapAttach(ref GameObject current, Transform socket, GameObject[] pool, Material[] matOverrides, int index, Vector3 localOffsetMeters)
        {
            if (current != null)
            {
                current.SetActive(false);
                if (Application.isPlaying) Destroy(current);
                else DestroyImmediate(current);
                current = null;
            }
            if (socket == null || pool == null || pool.Length == 0 || index <= 0) return;
            int slotIdx = Mod(index - 1, pool.Length);
            GameObject prefab = pool[slotIdx];
            if (prefab == null) return;
            bool isNormalized = prefab.name.StartsWith("NW_", StringComparison.Ordinal);
            current = Instantiate(prefab, socket, false);
            if (socket == _quiverSocket && isNormalized)
            {
                // QuiverSocket already bakes Spine_03 orientation & scale compensation!
                current.transform.localPosition = Vector3.zero;
                current.transform.localRotation = Quaternion.identity;
                current.transform.localScale = Vector3.one;
            }
            else
            {
                float scale = transform.InverseTransformVector(socket.TransformVector(Vector3.right)).magnitude;
                float inv = 1f / Mathf.Max(.0005f, scale);
                current.transform.localScale = prefab.transform.localScale * inv;
                current.transform.localPosition = localOffsetMeters * inv;
                current.transform.localRotation = Quaternion.identity;
            }

            Material overrideMat = (matOverrides != null && slotIdx < matOverrides.Length) ? matOverrides[slotIdx] : null;
            foreach (Renderer rr in current.GetComponentsInChildren<Renderer>(true))
            {
                if (!isNormalized && overrideMat != null) rr.sharedMaterial = overrideMat;
                rr.gameObject.SetActive(true);
                rr.enabled = true;
            }
        }

        private void SwapProp(ref GameObject current, Transform socket, GameObject[] pool, Material[] matOverrides, int index)
        {
            if (current != null)
            {
                current.SetActive(false);
                if (Application.isPlaying) Destroy(current);
                else DestroyImmediate(current);
                current = null;
            }
            if (socket == null || pool == null || pool.Length == 0 || index <= 0) return;
            int slotIdx = Mod(index - 1, pool.Length);
            GameObject prefab = pool[slotIdx];
            if (prefab == null) return;
            current = Instantiate(prefab, socket, false);
            // Synty ModularCharacters.fbx stores its bone hierarchy in cm (lossyScale ~= 0.01 relative to root).
            // Compensate so instantiated meter-scale weapon/shield meshes appear at true 1:1 human size in hand.
            float scale = transform.InverseTransformVector(socket.TransformVector(Vector3.right)).magnitude;
            current.transform.localScale = prefab.transform.localScale / Mathf.Max(.0005f, scale);

            bool isNormalized = prefab.name.StartsWith("NW_", StringComparison.Ordinal);
            Material overrideMat = (matOverrides != null && slotIdx < matOverrides.Length) ? matOverrides[slotIdx] : null;
            Material sharedHeroMat = null;
            if (!isNormalized && overrideMat == null)
            {
                for (int i = 0; i < _allParts.Count; i++)
                {
                    if (_allParts[i] != null && _allParts[i].sharedMaterial != null)
                    {
                        sharedHeroMat = _allParts[i].sharedMaterial;
                        break;
                    }
                }
            }
            Texture2D tex = !isNormalized && overrideMat == null && palettes != null && palettes.Length > 0
                ? palettes[Mod(Current.paletteIndex, palettes.Length)]
                : null;
            Color tint = Current.weaponTintIndex > 0 ? HeroWorkshopData.ColorValues[Current.weaponTintIndex] : Color.white;
            foreach (Renderer rr in current.GetComponentsInChildren<Renderer>(true))
            {
                if (!isNormalized)
                {
                    if (overrideMat != null) rr.sharedMaterial = overrideMat;
                    else if (sharedHeroMat != null) rr.sharedMaterial = sharedHeroMat;
                }
                rr.gameObject.SetActive(true);
                rr.enabled = true;
                _mpb.Clear();
                if (tex != null) _mpb.SetTexture("_BaseMap", tex);
                _mpb.SetColor("_BaseColor", tint);
                rr.SetPropertyBlock(_mpb);
            }
        }

        public Material GetSharedHeroMaterial()
        {
            EnsureIndexed();
            for (int i = 0; i < _allParts.Count; i++)
                if (_allParts[i] != null && _allParts[i].sharedMaterial != null)
                    return _allParts[i].sharedMaterial;
            return null;
        }

        public Texture2D GetActivePalette() =>
            (palettes != null && palettes.Length > 0) ? palettes[Mod(Current.paletteIndex, palettes.Length)] : null;

        private static void ActivateOne(List<SkinnedMeshRenderer> list, int idx)
        {
            if (list == null || list.Count == 0) return;
            int safe = Mod(idx, list.Count);
            if (list[safe] != null) list[safe].gameObject.SetActive(true);
        }

        private static int Mod(int x, int m) => m <= 0 ? 0 : ((x % m) + m) % m;
    }
}

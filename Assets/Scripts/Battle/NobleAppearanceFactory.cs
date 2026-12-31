using System;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Deterministically builds unique Synty ModularHeroRecipe appearances for all 20 named Lords
    /// and 7 Tavern Companions based on faction, rank, specialty, gender, and appearanceSeed.
    /// </summary>
    public static class NobleAppearanceFactory
    {
        public static ModularHeroRecipe BuildLordRecipe(LordData lord)
        {
            if (lord == null) return new ModularHeroRecipe();
            int seed = lord.appearanceSeed != 0 ? lord.appearanceSeed : Math.Abs(lord.id.GetHashCode());
            int h = Math.Abs(seed * 7919 + 13);

            int paletteBase = lord.faction switch
            {
                FactionId.Wei => 0,     // 圣冠王国：蓝金圣骑士系
                FactionId.Shu => 3,     // 曜石古帝国：玄黑暗红系
                FactionId.Wu => 6,      // 绯岚幕府：绯红金纹系
                _ => 9                  // 霜牙氏族：霜灰皮毛铁甲系
            };

            int tint = lord.faction switch
            {
                FactionId.Wei => 1,
                FactionId.Shu => 2,
                FactionId.Wu => 3,
                _ => 4
            };

            var r = new ModularHeroRecipe
            {
                heroName = lord.name,
                gender = lord.isFemale ? 1 : 0,
                headIndex = h % 12,
                hairIndex = 1 + ((h / 3) % 14),
                beardIndex = lord.isFemale ? 0 : (lord.rank == LordRank.King ? 1 + (h % 6) : ((h % 3 == 0) ? 0 : 1 + (h % 8))),
                eyebrowIndex = h % 6,
                paletteIndex = paletteBase + (h % 3),
                tintIndex = tint,
                capeTintIndex = tint,
                weaponTintIndex = lord.rank == LordRank.King ? 1 : 0,
                torsoIndex = lord.rank == LordRank.King ? 25 : (lord.specialty == LordSpecialty.Ranged ? 9 : 14 + (h % 12)),
                shoulderIndex = lord.rank == LordRank.King ? 11 : (lord.rank == LordRank.Vizier ? 5 + (h % 7) : 2 + (h % 9)),
                armUpperIndex = lord.rank == LordRank.King ? 8 : 3 + (h % 8),
                armLowerIndex = lord.rank == LordRank.King ? 7 : 2 + (h % 8),
                handIndex = lord.rank == LordRank.King ? 5 : 2 + (h % 6),
                hipsIndex = lord.rank == LordRank.King ? 25 : 8 + (h % 14),
                legIndex = lord.rank == LordRank.King ? 12 : 4 + (h % 9),
                backIndex = lord.rank == LordRank.King ? 3 : (lord.rank == LordRank.Vizier ? 2 : (h % 2 == 0 ? 1 : 0)),
                heightScale = lord.isFemale ? 0.96f : (lord.rank == LordRank.King ? 1.07f : 1.0f + ((h % 5) - 2) * 0.02f),
                widthScale = lord.isFemale ? 0.94f : (lord.specialty == LordSpecialty.Siege ? 1.08f : 1.01f)
            };

            // Rank & faction headwear (Kings wear regal crowns / ornate helms; female heroes often show hair or light circlet)
            if (lord.rank == LordRank.King)
            {
                r.extraHelmIndex = lord.faction switch
                {
                    FactionId.Wei => 1,
                    FactionId.Shu => 3,
                    FactionId.Wu => 5,
                    _ => 7
                };
                r.helmetIndex = 0;
            }
            else if (lord.isFemale)
            {
                r.helmetIndex = 0;
                r.extraHelmIndex = lord.rank == LordRank.Vizier ? 2 : 0;
            }
            else if (lord.rank == LordRank.Vizier)
            {
                r.helmetIndex = 12 + (h % 8);
                r.extraHelmIndex = 0;
            }
            else
            {
                r.helmetIndex = 3 + (h % 15);
                r.extraHelmIndex = 0;
            }

            // Weapon & shield matched to specialty
            switch (lord.specialty)
            {
                case LordSpecialty.Cavalry:
                    r.weaponIndex = lord.faction == FactionId.Wei ? 9 : 8;
                    r.shieldIndex = 1 + (h % 5);
                    break;
                case LordSpecialty.Ranged:
                    r.weaponIndex = lord.faction == FactionId.Shu ? 20 : 19;
                    r.shieldIndex = 0;
                    r.extraBackIndex = 1;
                    break;
                case LordSpecialty.Siege:
                    r.weaponIndex = 11;
                    r.shieldIndex = 0;
                    break;
                case LordSpecialty.Infantry:
                    r.weaponIndex = lord.rank == LordRank.King ? 12 : (h % 2 == 0 ? 2 : 7);
                    r.shieldIndex = ModularHeroAppearance.CanPairShield(r.weaponIndex) ? 2 + (h % 4) : 0;
                    break;
                default:
                    r.weaponIndex = 1;
                    r.shieldIndex = 3;
                    break;
            }

            r.Clamp();
            return r;
        }

        public static ModularHeroRecipe BuildCompanionRecipe(CompanionDef comp)
        {
            if (comp == null) return new ModularHeroRecipe();
            int h = Math.Abs(comp.AppearanceSeed * 6133 + 29);

            var r = new ModularHeroRecipe
            {
                heroName = comp.Name,
                gender = comp.IsFemale ? 1 : 0,
                headIndex = h % 12,
                hairIndex = 2 + (h % 12),
                beardIndex = comp.IsFemale ? 0 : ((h % 2 == 0) ? 1 + (h % 6) : 0),
                eyebrowIndex = h % 5,
                helmetIndex = comp.Skill == CompanionSkill.Looting || comp.Skill == CompanionSkill.PrisonerMgmt ? 6 + (h % 8) : 0,
                extraHelmIndex = 0,
                torsoIndex = comp.Branch == Branch.Archer ? 9 : (comp.Branch == Branch.Cavalry ? 16 : 12 + (h % 6)),
                shoulderIndex = comp.Branch == Branch.Archer ? 2 : 5 + (h % 5),
                armUpperIndex = 4 + (h % 5),
                armLowerIndex = 3 + (h % 5),
                handIndex = 2 + (h % 4),
                hipsIndex = 9 + (h % 8),
                legIndex = 4 + (h % 6),
                backIndex = comp.Skill == CompanionSkill.Spotting || comp.Skill == CompanionSkill.Pathfinding ? 2 : 1,
                paletteIndex = h % 9,
                tintIndex = 1 + (h % 4),
                capeTintIndex = 1,
                heightScale = comp.IsFemale ? 0.96f : 1.02f,
                widthScale = comp.IsFemale ? 0.94f : 1.0f
            };

            if (comp.Branch == Branch.Archer)
            {
                r.weaponIndex = 19;
                r.shieldIndex = 0;
                r.extraBackIndex = 1;
            }
            else if (comp.Branch == Branch.Cavalry)
            {
                r.weaponIndex = 8;
                r.shieldIndex = 2;
            }
            else
            {
                r.weaponIndex = comp.Skill == CompanionSkill.Looting ? 11 : 7;
                r.shieldIndex = ModularHeroAppearance.CanPairShield(r.weaponIndex) ? 2 : 0;
            }

            r.Clamp();
            return r;
        }

        public static WeaponMovesetKind MovesetForRecipe(ModularHeroRecipe recipe)
        {
            if (recipe == null) return WeaponMovesetKind.OneHandShield;
            var cls = ModularHeroAppearance.ClassFor(recipe.weaponIndex);
            return cls switch
            {
                ModularHeroAppearance.WeaponClass.Polearm => WeaponMovesetKind.Polearm,
                ModularHeroAppearance.WeaponClass.TwoHandHeavy => WeaponMovesetKind.TwoHandHeavy,
                ModularHeroAppearance.WeaponClass.Bow => WeaponMovesetKind.Bow,
                _ => recipe.shieldIndex > 0 ? WeaponMovesetKind.OneHandShield : WeaponMovesetKind.OneHandBlade
            };
        }
    }
}

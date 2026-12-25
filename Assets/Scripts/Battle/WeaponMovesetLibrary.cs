using System;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Lookup registry stored at Resources/Movesets/WeaponMovesetLibrary.asset.
    /// Kept in its own file matching class name so Unity serializes m_Script cleanly.
    /// </summary>
    [CreateAssetMenu(menuName = "RiverMarch/Combat/Weapon Moveset Library", fileName = "WeaponMovesetLibrary")]
    public sealed class WeaponMovesetLibrary : ScriptableObject
    {
        public const string ResourcesPath = "Movesets/WeaponMovesetLibrary";

        public WeaponMovesetDef[] movesets = Array.Empty<WeaponMovesetDef>();

        public static WeaponMovesetLibrary Load() => Resources.Load<WeaponMovesetLibrary>(ResourcesPath);

        public WeaponMovesetDef Get(WeaponMovesetKind kind)
        {
            if (movesets == null) return null;
            for (int i = 0; i < movesets.Length; i++)
            {
                if (movesets[i] != null && movesets[i].kind == kind) return movesets[i];
            }
            return movesets.Length > 0 ? movesets[0] : null;
        }

        public static WeaponMovesetKind ResolveKind(ModularHeroAppearance.WeaponClass cls, int shieldIndex)
        {
            return cls switch
            {
                ModularHeroAppearance.WeaponClass.Unarmed => WeaponMovesetKind.Unarmed,
                ModularHeroAppearance.WeaponClass.OneHandSword => shieldIndex > 0 ? WeaponMovesetKind.OneHandShield : WeaponMovesetKind.OneHandBlade,
                ModularHeroAppearance.WeaponClass.TwoHandHeavy => WeaponMovesetKind.TwoHandHeavy,
                ModularHeroAppearance.WeaponClass.Polearm => WeaponMovesetKind.Polearm,
                ModularHeroAppearance.WeaponClass.Bow => WeaponMovesetKind.Bow,
                _ => WeaponMovesetKind.OneHandBlade
            };
        }
    }
}

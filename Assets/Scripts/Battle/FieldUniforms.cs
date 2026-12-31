using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    public static class FieldUniforms
    {
        public const string Folder = "Soldiers/Uniforms/";

        internal static GameObject LoadArrow() => Resources.Load<GameObject>(Folder + "FieldArrow");

        public static string Stock(TroopKind kind) => kind switch
        {
            TroopKind.Guard or TroopKind.Rattan or TroopKind.Sentinel => "Guard",
            TroopKind.Pikeman or TroopKind.PalaceGuard or TroopKind.Halberd => "Pike",
            TroopKind.Axe or TroopKind.Shanyue or TroopKind.YellowGuard => "Raider",
            TroopKind.Vanguard or TroopKind.Danyang => "Vanguard",
            TroopKind.HeavyCrossbow or TroopKind.SiegeBow => "Marksman",
            TroopKind.Archer or TroopKind.Ranger or TroopKind.Sharpshooter or TroopKind.Longbow
                or TroopKind.Crossbow or TroopKind.VanguardBow => "Archer",
            TroopKind.Tiger or TroopKind.LiangRider or TroopKind.Cataphract => "Knight",
            TroopKind.WhiteHorse or TroopKind.WolfRider or TroopKind.HorseArcher => "HorseArcher",
            TroopKind.Scout or TroopKind.Lancer or TroopKind.Cavalry or TroopKind.Qiang => "Rider",
            _ => "Foot"
        };

        // Weapon, dye, palette and proportions are still applied on the instance.
        public static string BodyKey(ModularHeroRecipe r) =>
            $"Custom_{r.gender}_{r.headIndex}_{r.eyebrowIndex}_{r.hairIndex}_{r.beardIndex}_{r.helmetIndex}_{r.extraHelmIndex}_" +
            $"{r.torsoIndex}_{r.armUpperIndex}_{r.armLowerIndex}_{r.handIndex}_{r.hipsIndex}_{r.legIndex}_{r.shoulderIndex}_{r.backIndex}_{r.extraBackIndex}";
    }
}

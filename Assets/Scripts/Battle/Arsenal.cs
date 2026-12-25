using UnityEngine;
using RiverMarch.Campaign;

namespace RiverMarch.Battle
{
    public sealed class Arsenal : ScriptableObject
    {
        public GameObject horse;
        public GameObject[] troops;
        public Mesh[] far;
        public Texture kingdom, knights;

        public static int Variant(TroopKind kind) => kind switch
        {
            TroopKind.Ram => 14,
            TroopKind.Ladder => 15,
            TroopKind.Catapult => 16,
            TroopKind.YellowGuard => 11,
            TroopKind.Rattan => 8,
            TroopKind.HeavyCrossbow or TroopKind.VanguardBow => 9,
            TroopKind.PalaceGuard => 10,
            TroopKind.Danyang => 11,
            TroopKind.WolfRider or TroopKind.WhiteHorse => 12,
            TroopKind.LiangRider or TroopKind.Qiang => 13,
            _ => TroopKit.Kit(kind)
        };

        public GameObject Prefab(TroopKind kind, bool ally)
        {
            int slot = Variant(kind)*2 + (ally ? 0 : 1);
            return troops != null && slot < troops.Length ? troops[slot] : null;
        }
    }
}

namespace RiverMarch.Campaign
{
    public static class TroopKit
    {
        public static int Kit(TroopKind kind) => kind switch
        {
            TroopKind.Pikeman or TroopKind.Lancer or TroopKind.LiangRider or TroopKind.Qiang
                or TroopKind.Sentinel or TroopKind.Vanguard => 1,
            TroopKind.Archer or TroopKind.Sharpshooter or TroopKind.Ranger or TroopKind.Longbow => 2,
            TroopKind.Crossbow or TroopKind.HeavyCrossbow or TroopKind.VanguardBow => 3,
            TroopKind.Halberd or TroopKind.PalaceGuard => 4,
            TroopKind.YellowGuard or TroopKind.Axe or TroopKind.Danyang or TroopKind.Shanyue => 5,
            TroopKind.HorseArcher or TroopKind.WhiteHorse or TroopKind.WolfRider => 6,
            TroopKind.SiegeBow or TroopKind.Catapult => 7,
            _ => 0
        };

        public static int Horse(TroopKind kind) => kind switch
        {
            TroopKind.WhiteHorse => 5,
            TroopKind.HorseArcher or TroopKind.Scout or TroopKind.WolfRider => 4,
            TroopKind.LiangRider or TroopKind.Cataphract or TroopKind.Tiger => 3,
            TroopKind.Lancer or TroopKind.Qiang => 2,
            _ => 1
        };

        public static int Armor(TroopKind kind) => kind switch
        {
            TroopKind.LiangRider or TroopKind.Cataphract or TroopKind.Tiger => 2,
            TroopKind.WolfRider or TroopKind.Lancer or TroopKind.WhiteHorse => 1,
            _ => 0
        };

        // Shift recruits only. Do not reroll veterans when a battle resumes.
        public static void Reinforce(Roster r, FactionId faction, bool siege)
        {
            if (r == null) return;
            void Shift(TroopKind source, TroopKind target, int amount)
            {
                int count = System.Math.Min(r[source], amount);
                r[source] -= count;
                r[target] += count;
            }
            int foot = r[TroopKind.Infantry];
            int horse = r[TroopKind.Cavalry];
            int bow = r[TroopKind.Archer];
            if (siege)
            {
                Shift(TroopKind.Archer,TroopKind.Catapult,System.Math.Min(1,bow/24));
                Shift(TroopKind.Archer,TroopKind.SiegeBow,System.Math.Min(3,bow/9));
            }
            if (faction == FactionId.Bandit) Shift(TroopKind.Infantry,TroopKind.YellowGuard,foot/8);
            Shift(TroopKind.Archer, siege ? TroopKind.HeavyCrossbow : TroopKind.Crossbow, bow / 4);
            Shift(TroopKind.Infantry, siege ? TroopKind.Halberd : TroopKind.Axe, foot / 6);
            switch (faction)
            {
                case FactionId.Wei:
                    Shift(TroopKind.Cavalry, siege ? TroopKind.LiangRider : TroopKind.WolfRider, horse / 3);
                    Shift(TroopKind.Infantry, TroopKind.PalaceGuard, foot / 8);
                    break;
                case FactionId.Shu:
                    Shift(TroopKind.Cavalry, TroopKind.Qiang, horse / 3);
                    Shift(TroopKind.Infantry, TroopKind.Rattan, foot / 5);
                    break;
                case FactionId.Wu:
                    Shift(TroopKind.Infantry, siege ? TroopKind.Danyang : TroopKind.Shanyue, foot / 5);
                    Shift(TroopKind.Archer, TroopKind.VanguardBow, bow / 5);
                    break;
                default:
                    Shift(TroopKind.Cavalry, TroopKind.HorseArcher, horse / 3);
                    break;
            }
        }
    }
}

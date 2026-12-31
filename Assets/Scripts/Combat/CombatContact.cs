using RiverMarch.Campaign;

namespace RiverMarch.Combat
{
    public enum StrikeKind { Blade, GreatBlade, Polearm, Hammer, Fist, Arrow, Charge, Boulder, Axe, Bolt }

    /// <summary>Snapshot taken after damage resolution so audio and particles agree on the result.</summary>
    internal readonly struct CombatContact
    {
        public readonly StrikeKind Kind;
        public bool IsProjectile => Kind is StrikeKind.Arrow or StrikeKind.Bolt;
        public readonly ArmorTier Armor;
        public readonly BlockResult Guard;
        public readonly bool Shield;
        public readonly bool Heavy;
        public readonly bool Lethal;

        public CombatContact(StrikeKind kind, ArmorTier armor, BlockResult guard, bool shield, bool heavy, bool lethal)
        {
            Kind = kind;
            Armor = armor;
            Guard = guard;
            Shield = shield;
            Heavy = heavy;
            Lethal = lethal;
        }

        public CombatContact(StrikeKind kind, BattleSoldier target, bool heavy, bool lethal)
            : this(kind, target.Armor, target.LastBlockResult, target.ShieldTier > 0, heavy, lethal) { }

        public bool HardSurface => Guard != BlockResult.None || Armor is ArmorTier.Plates or ArmorTier.Armor;
        public bool Strong => Heavy || Lethal || Guard == BlockResult.GuardBreak;

        // Several enemies can be crossed in one frame. Don't let their list order choose the sound.
        public int Priority => Guard == BlockResult.GuardBreak ? 5 : Lethal ? 4
            : Guard == BlockResult.Blocked ? 1 : HardSurface ? 3 : 2;
    }
}

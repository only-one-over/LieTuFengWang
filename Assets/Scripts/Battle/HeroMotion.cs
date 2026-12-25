namespace RiverMarch.Battle
{
    // Keep combat direction (hit logic) independent of the Animator state and source clip.
    public static class HeroMotion
    {
        public const string RiderLayer = "Mounted Arms";
        public const string RiderSpeed = "MountedArmSpeed";

        public static readonly (string state, string source, bool loop)[] Library =
        {
            ("solo_idle", "Sword_Idle", true),
            ("solo_cut", "Sword_Attack", false),
            ("jab", "Punch_Jab", false),
            ("cross", "Punch_Cross", false),
            ("chest_hit", "Hit_Chest", false),
            ("head_hit", "Hit_Head", false),
            ("blade_idle", "great_sword_idle", true),
            ("blade_walk", "great_sword_walk", true),
            ("blade_run", "great_sword_run", true),
            ("blade_slash", "great_sword_slash", false),
            ("lance_idle", "great_sword_idle", true),
            ("lance_walk", "great_sword_walk", true),
            ("lance_run", "great_sword_run", true),
            ("pike_drill", "pike_walk", true),
            ("shield_ready", "sword_and_shield_idle", true),
            ("shield_cut", "sword_and_shield_slash", false),
            ("shield_strike", "sword_and_shield_attack", false),
            ("shield_guard", "sword_and_shield_block_idle", true),
            ("sword_slash", "pro_sw_slash_1", false),
            ("sword_slash_2", "pro_sw_slash_2", false),
            ("sword_slash_3", "pro_sw_slash_3", false),
            ("sword_slash_4", "pro_sw_slash_4", false),
            ("sword_heavy", "pro_sw_heavy", false),
            ("heavy_right", "pro_axe_right", false),
            ("heavy_left", "pro_axe_left", false),
            ("heavy_up", "pro_axe_up", false),
            ("heavy_down", "pro_axe_down", false),
            ("spear_stab", "bayonet_stab", false),
            ("unarmed_attack", "boxing", false),
            ("bow_draw", "pro_bow_draw", false),
            ("bow_fire", "pro_bow_fire", false),
            ("bow_aim", "pro_bow_aim", true),
            ("hit_right", "pro_sw_impact", false),
            ("ride_weapon_sword", "ride_weapon_sword", true),
            ("ride_weapon_spear", "ride_weapon_spear", true),
            ("heavy_block", "pro_axe_block", true),
            ("guard_up", "pro_sw_block_idle", true)
        };

        public static string Source(string state)
        {
            foreach (var entry in Library)
                if (entry.state == state) return entry.source;
            return state;
        }

        public static bool OneShot(string state)
        {
            switch (state)
            {
                case "right":
                case "left":
                case "up":
                case "down":
                case "heavy":
                case "spear_thrust":
                case "guard_hit":
                case "dash":
                case "hit_right":
                case "hit_left":
                case "hit_up":
                case "hit_down":
                case "fall":
                case "knockdown_fall":
                case "knockdown_standup":
                case "unsheathe":
                case "sheathe":
                case "bow_draw":
                case "bow_fire":
                    return true;
            }
            foreach (var entry in Library)
                if (entry.state == state) return !entry.loop;
            return false;
        }
    }
}

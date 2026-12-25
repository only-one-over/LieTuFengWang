using System;
using System.Collections.Generic;

namespace RiverMarch.Campaign
{
    public static class Stable
    {
        // IDs are persistent bit positions in PartyState.stableStock. Append only.
        public static readonly (string name, int price, int speed, int stamina, int impact, string note)[] Catalog =
        {
            ("驮马", 65, 45, 85, 30, "载重 +10"),
            ("普通战马", 0, 65, 65, 55, "初始坐骑"),
            ("北地马", 140, 70, 80, 65, "耐久远行"),
            ("西凉马", 260, 75, 85, 85, "重装冲锋"),
            ("乌桓马", 205, 85, 70, 50, "快速迂回"),
            ("白马", 290, 88, 75, 60, "轻骑突袭"),
            ("的卢", -1, 92, 90, 75, "胜敌将歼敌≥20"),
            ("赤兔", -1, 100, 95, 95, "攻城胜歼敌≥40"),
            ("轻鞍布", 0, 0, 0, 0, "轻装"),
            ("皮革马甲", 105, -3, 0, 12, "中装"),
            ("铁鳞马甲", 225, -7, -5, 28, "重装"),
            ("布镫", 0, 0, 0, 0, "基础"),
            ("木芯镫", 55, 0, 6, 0, "省力"),
            ("精铁镫", 130, 0, 10, 5, "稳固"),
            ("麻缰", 0, 0, 0, 0, "基础"),
            ("皮缰", 65, 3, 0, 0, "灵活"),
            ("铜饰缰", 145, 5, 4, 0, "轻捷")
        };

        private const int Defaults = (1 << 1) | (1 << 8) | (1 << 11) | (1 << 14);
        public static bool Owns(PartyState p, int id) => ((p.stableStock | Defaults) & (1 << id)) != 0;
        public static int Breed(CampaignState c) => c?.player == null ? 1 : c.player.mountId;
        public static int Armor(CampaignState c) => c?.player?.barding ?? 0;

        public static void Restore(PartyState p)
        {
            if (p.stableStock == 0) p.mountId = 1;
            p.stableStock = (p.stableStock & ((1 << Catalog.Length)-1)) | Defaults;
            if (p.mountId < 0 || p.mountId > 7 || !Owns(p,p.mountId)) p.mountId = 1;
            int Level(int tier, int start) => tier >= 0 && tier <= 2 && Owns(p,start+tier) ? tier : 0;
            p.barding = Level(p.barding,8);
            p.stirrups = Level(p.stirrups,11);
            p.bridle = Level(p.bridle,14);
        }

        private static (int speed, int stamina, int impact) Rating(CampaignState c)
        {
            var horse = Catalog[Breed(c)];
            var armor = Catalog[8+Armor(c)];
            var feet = Catalog[11+(c?.player?.stirrups ?? 0)];
            var reins = Catalog[14+(c?.player?.bridle ?? 0)];
            return (horse.speed+armor.speed+reins.speed,horse.stamina+armor.stamina+feet.stamina+reins.stamina,
                horse.impact+armor.impact+feet.impact);
        }
        public static float Speed(CampaignState c) => 1f + (Rating(c).speed-65)*.006f;
        public static float Stamina(CampaignState c) => 1f + (Rating(c).stamina-65)*.008f;
        public static float Impact(CampaignState c) => 1f + (Rating(c).impact-55)*.007f;

        public static bool Worn(PartyState p,int id) => id == p.mountId || id == 8+p.barding ||
            id == 11+p.stirrups || id == 14+p.bridle;

        public static string Trade(CampaignState c,int id,bool sell=false)
        {
            if (id < 0 || id >= Catalog.Length) return "无此商品。";
            var p = c.player;
            var item = Catalog[id];
            if (sell)
            {
                if (item.price <= 0 || !Owns(p,id) || Worn(p,id)) return "无法出售。";
                p.stableStock &= ~(1 << id);
                p.gold += item.price/2;
                return $"出售{item.name}，收回 {item.price/2} 军资。";
            }
            if (id < 8 && id != 0 && p.mountId == 0 &&
                CampaignRules.CargoLoad(c) > CampaignRules.CargoHoldCapacity(c)-10)
                return "请先卸下超额货物，再换下驮马。";
            if (!Owns(p,id))
            {
                if (item.price < 0) return "名马仅能由战斗缴获。";
                if (p.gold < item.price) return "军资不足。";
                p.gold -= item.price;
                p.stableStock |= 1 << id;
            }
            if (id < 8) p.mountId = id;
            else if (id < 11) p.barding = id-8;
            else if (id < 14) p.stirrups = id-11;
            else p.bridle = id-14;
            return $"已换用{item.name}。";
        }

        public static void Award(CampaignState c,EnemyParty enemy,int kills,List<string> drops)
        {
            int id = enemy.IsCity && kills >= 40 ? 7 : enemy.IsLord && kills >= 20 ? 6 : -1;
            if (id < 0 || Owns(c.player,id)) return;
            c.player.stableStock |= 1 << id;
            drops.Add("名马·"+Catalog[id].name+"（城中马厩换骑）");
        }
    }
}

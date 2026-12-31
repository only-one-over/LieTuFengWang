using System;
using System.Collections.Generic;
using RiverMarch.City;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public enum ArmoryItemCategory
    {
        Weapon = 0,
        Shield = 1,
        Armor = 2
    }

    public struct ArmoryItemInfo
    {
        public bool Valid;
        public string Id;
        public string Name;
        public ArmoryItemCategory Category;
        public ItemTier Tier;
        public string IconKey;
        public int BasePrice;
        public string StatSummary;
        public string OriginHint;
    }

    /// <summary>
    /// Regional & Tiered Campaign 3D Armory System:
    /// - NOT every city sells every weapon/shield/armor!
    /// - Each settlement generates a limited rotating stock every 3 days gated by:
    ///   (1) Faction culture affinity (Wei swords/heavy plate, Shu spears/crossbows, Wu blades/bows, Frostfang axes/hammers)
    ///   (2) Settlement kind & City Tier + Prosperity + Market Shelf quality (Village=T1 only, Castle=T1..T3, City=T1..T5)
    ///   (3) ItemTier.Special legendaries are NEVER sold in shops — exclusively dropped by Lords, Deserters, Lairs & Sieges!
    /// - Equipped weapon/shield/armor directly drive 3D ModularHeroAppearance & HeroCombatController battle stats.
    /// </summary>
    public static class ArmorySystem
    {
        public const int StockRefreshDays = 3;
        public const float SellBackRatio = 0.55f;

        [Flags]
        private enum CultureMask
        {
            None = 0,
            Wei = 1 << 0,
            Shu = 1 << 1,
            Wu = 1 << 2,
            Bandit = 1 << 3,
            All = Wei | Shu | Wu | Bandit
        }

        private static CultureMask ToMask(FactionId f) => f switch
        {
            FactionId.Wei => CultureMask.Wei,
            FactionId.Shu => CultureMask.Shu,
            FactionId.Wu => CultureMask.Wu,
            _ => CultureMask.Bandit
        };

        private static CultureMask CultureAffinityOf(string equipId) => equipId switch
        {
            // Swords: Wei knights + Shu legionaries + Wu light swords
            "sword_t1" => CultureMask.Wei | CultureMask.Shu | CultureMask.Wu,
            "sword_t2" => CultureMask.Shu | CultureMask.Wei,
            "sword_t3" => CultureMask.Wei | CultureMask.Shu,
            "sword_t4" => CultureMask.Wei,
            "sword_t5" => CultureMask.Wei,

            // Greatswords & Eastern Blades: Wei greatswords (t1-t2), Wu nodachi/naginata (t3-t5)
            "blade_t1" => CultureMask.Wei | CultureMask.Bandit,
            "blade_t2" => CultureMask.Wei,
            "blade_t3" => CultureMask.Wu,
            "blade_t4" => CultureMask.Wu,
            "blade_t5" => CultureMask.Wu,

            // Spears & Halberds: Shu empire specialty + Wei lances
            "spear_t1" => CultureMask.All,
            "spear_t2" => CultureMask.Shu | CultureMask.Wei,
            "spear_t3" => CultureMask.Shu | CultureMask.Wei,
            "spear_t4" => CultureMask.Shu | CultureMask.Wu,
            "spear_t5" => CultureMask.Shu,

            // Axes & Warhammers: Frostfang northern clans specialty
            "axe_t1" => CultureMask.Bandit | CultureMask.Wei,
            "axe_t2" => CultureMask.Bandit | CultureMask.Wu,
            "axe_t3" => CultureMask.Bandit,
            "axe_t4" => CultureMask.Bandit,
            "axe_t5" => CultureMask.Bandit,

            // Bows & Crossbows: Wu bows, Shu crossbows, Frostfang hunting bows
            "bow_t1" => CultureMask.All,
            "bow_t2" => CultureMask.Wu | CultureMask.Bandit,
            "bow_t3" => CultureMask.Wu | CultureMask.Bandit,
            "bow_t4" => CultureMask.Wu,
            "xbow_t3" => CultureMask.Shu | CultureMask.Wei,
            "xbow_t5" => CultureMask.Shu,

            // Shields
            "shield_t1" => CultureMask.Bandit | CultureMask.All,
            "shield_t2" => CultureMask.Wei | CultureMask.Wu,
            "shield_t3" => CultureMask.Shu | CultureMask.Wu,
            "shield_t4" => CultureMask.Wei | CultureMask.Bandit,
            "shield_t5" => CultureMask.Wei | CultureMask.Shu,

            // Armors
            "armor_t1" => CultureMask.All,
            "armor_t2" => CultureMask.All,
            "armor_t3" => CultureMask.Wei | CultureMask.Shu | CultureMask.Wu,
            "armor_t4" => CultureMask.Wei | CultureMask.Shu | CultureMask.Bandit,
            "armor_t5" => CultureMask.Wei | CultureMask.Shu,

            // Special / Legendary: NEVER in normal faction shop pools
            _ => CultureMask.None
        };

        public static string GetOriginHint(string equipId, ItemTier tier)
        {
            if (tier == ItemTier.Special) return "名将 / 逃兵 / 匪巢 / 攻城掉落";
            CultureMask mask = CultureAffinityOf(equipId);
            if (mask == CultureMask.All) return "四境铁匠铺有售";
            var names = new List<string>(4);
            if ((mask & CultureMask.Wei) != 0) names.Add("圣冠");
            if ((mask & CultureMask.Shu) != 0) names.Add("曜石");
            if ((mask & CultureMask.Wu) != 0) names.Add("绯岚");
            if ((mask & CultureMask.Bandit) != 0) names.Add("霜牙");
            string tierReq = tier >= ItemTier.T5 ? "繁荣大城" : (tier >= ItemTier.T4 ? "主城" : "城池");
            return $"{string.Join("/", names)}{tierReq}有售";
        }

        public static int TierShopBasePrice(ItemTier tier, ArmoryItemCategory cat, int catalogCost)
        {
            int mult = tier switch
            {
                ItemTier.T1 => 9,
                ItemTier.T2 => 11,
                ItemTier.T3 => 12,
                ItemTier.T4 => 13,
                ItemTier.T5 => 14,
                _ => 10
            };
            int floor = tier switch
            {
                ItemTier.T1 => 85,
                ItemTier.T2 => 220,
                ItemTier.T3 => 420,
                ItemTier.T4 => 760,
                ItemTier.T5 => 1320,
                _ => 2400
            };
            int catAdj = cat == ArmoryItemCategory.Armor ? 40 : (cat == ArmoryItemCategory.Shield ? -15 : 0);
            return Math.Max(floor, catalogCost * mult + catAdj);
        }

        public static ArmoryItemInfo ResolveItem(string equipId)
        {
            if (string.IsNullOrEmpty(equipId) || equipId == "none") return default;

            for (int i = 0; i < EquipmentCatalog.Weapons.Length; i++)
            {
                var w = EquipmentCatalog.Weapons[i];
                if (w.Id != equipId) continue;
                string hand = w.TwoHanded ? "双手" : "单手";
                string rangeTag = w.Range > 5f ? $"射程 {w.Range:F0}" : $"距离 {w.Reach:F1}";
                return new ArmoryItemInfo
                {
                    Valid = true,
                    Id = w.Id,
                    Name = w.Name,
                    Category = ArmoryItemCategory.Weapon,
                    Tier = w.Tier,
                    IconKey = $"wep_{w.VisualWeaponIndex}",
                    BasePrice = TierShopBasePrice(w.Tier, ArmoryItemCategory.Weapon, w.Cost),
                    StatSummary = $"{hand} · 攻+{w.Damage:F0} · {rangeTag} · 重{w.Weight:F1}",
                    OriginHint = GetOriginHint(w.Id, w.Tier)
                };
            }
            for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
            {
                var s = EquipmentCatalog.Shields[i];
                if (s.Id != equipId) continue;
                return new ArmoryItemInfo
                {
                    Valid = true,
                    Id = s.Id,
                    Name = s.Name,
                    Category = ArmoryItemCategory.Shield,
                    Tier = s.Tier,
                    IconKey = $"shd_{s.VisualShieldIndex}",
                    BasePrice = TierShopBasePrice(s.Tier, ArmoryItemCategory.Shield, s.Cost),
                    StatSummary = $"盾牌 · 血+{s.HpBonus:F0} · 防+{s.Defense:F0} · 重{s.Weight:F1}",
                    OriginHint = GetOriginHint(s.Id, s.Tier)
                };
            }
            for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
            {
                var a = EquipmentCatalog.Armors[i];
                if (a.Id != equipId) continue;
                return new ArmoryItemInfo
                {
                    Valid = true,
                    Id = a.Id,
                    Name = a.Name,
                    Category = ArmoryItemCategory.Armor,
                    Tier = a.Tier,
                    IconKey = a.Id, // armor_t1..t5 / armor_sp
                    BasePrice = TierShopBasePrice(a.Tier, ArmoryItemCategory.Armor, a.Cost),
                    StatSummary = $"{(a.Heavy ? "重甲" : "轻甲")} · 血+{a.HpBonus:F0} · 防+{a.Defense:F0} · 重{a.Weight:F1}",
                    OriginHint = GetOriginHint(a.Id, a.Tier)
                };
            }
            return default;
        }

        // -------------------- City-Limited Stock Generation --------------------

        public static ItemTier MaxShopTierForCity(CityData city)
        {
            if (city == null) return ItemTier.T1;
            city.Ensure();
            if (city.kind == SettlementKind.Village || city.kind == SettlementKind.Relic)
                return ItemTier.T1;
            if (city.kind == SettlementKind.Castle)
                return city.prosperity >= 55f ? ItemTier.T3 : ItemTier.T2;

            // Major City: gated by City Tier, Prosperity & 3D City Shelf Quality
            int tier = city.citySummary != null ? city.citySummary.cityTier : 1;
            var attrs = city.citySummary?.attributes;
            var shelf = CityEconomySystem.EvaluateMarketShelf(
                (attrs != null ? attrs.specialty + attrs.production * 0.5f : 15f),
                attrs != null ? attrs.loyalty : 60f);

            if (tier >= 3 && (city.prosperity >= 58f || shelf.HighestUnlocked >= MarketQualityTier.Masterwork))
                return ItemTier.T5;
            if (tier >= 2 && (city.prosperity >= 46f || shelf.HighestUnlocked >= MarketQualityTier.Fine))
                return ItemTier.T4;
            return ItemTier.T3;
        }

        public static int DaysUntilRefresh(CampaignState c, CityData city)
        {
            if (c == null || city == null) return StockRefreshDays;
            int age = Math.Max(0, c.day - city.armoryStockDay);
            return Math.Max(1, StockRefreshDays - age);
        }

        public static List<string> EnsureCityArmoryStock(CampaignState c, CityData city)
        {
            if (city == null) return new List<string>();
            city.Ensure();
            int day = c != null ? c.day : 1;
            if (city.armoryStockDay > 0 && day - city.armoryStockDay < StockRefreshDays && city.armoryStock != null)
                return city.armoryStock;

            city.armoryStockDay = day;
            city.armoryStock = GenerateCityStock(city, day);
            return city.armoryStock;
        }

        private static List<string> GenerateCityStock(CityData city, int day)
        {
            var stock = new List<string>();
            if (city == null || city.kind == SettlementKind.Relic) return stock;

            ItemTier maxTier = MaxShopTierForCity(city);
            CultureMask facMask = ToMask(city.faction);
            int targetCount = city.kind switch
            {
                SettlementKind.Village => 2,
                SettlementKind.Castle => 4,
                _ => (city.citySummary != null && city.citySummary.cityTier >= 3) ? 7 : 6
            };

            // Build culture-filtered candidate pools (NEVER includes ItemTier.Special!)
            var weapons = new List<string>();
            var shields = new List<string>();
            var armors = new List<string>();

            for (int i = 0; i < EquipmentCatalog.Weapons.Length; i++)
            {
                var w = EquipmentCatalog.Weapons[i];
                if (w.Tier == ItemTier.Special || w.Tier > maxTier) continue;
                if ((CultureAffinityOf(w.Id) & facMask) != 0) weapons.Add(w.Id);
            }
            for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
            {
                var s = EquipmentCatalog.Shields[i];
                if (s.Tier == ItemTier.Special || s.Tier > maxTier) continue;
                if ((CultureAffinityOf(s.Id) & facMask) != 0) shields.Add(s.Id);
            }
            for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
            {
                var a = EquipmentCatalog.Armors[i];
                if (a.Tier == ItemTier.Special || a.Tier > maxTier) continue;
                if ((CultureAffinityOf(a.Id) & facMask) != 0) armors.Add(a.Id);
            }

            // Deterministic per-(city, 3-day-cycle) hash so each city stocks a distinct rotating subset
            int cycle = Math.Max(0, (day - 1) / StockRefreshDays);
            uint seed = 2166136261u;
            string key = city.id ?? "city";
            for (int i = 0; i < key.Length; i++) seed = (seed ^ key[i]) * 16777619u;
            seed ^= (uint)(cycle * 2654435761u);
            int NextInt() { seed = seed * 1664525u + 1013904223u; return (int)(seed & 0x7FFFFFFF); }

            void PickUnique(List<string> pool, int want)
            {
                if (pool.Count == 0) return;
                int tries = 0;
                int added = 0;
                while (added < want && tries++ < pool.Count * 3 && stock.Count < targetCount)
                {
                    string pick = pool[NextInt() % pool.Count];
                    if (stock.Contains(pick)) continue;
                    stock.Add(pick);
                    added++;
                }
            }

            if (city.kind == SettlementKind.Village)
            {
                PickUnique(weapons, 1);
                PickUnique(armors.Count > 0 ? armors : shields, 1);
            }
            else if (city.kind == SettlementKind.Castle)
            {
                PickUnique(weapons, 2);
                PickUnique(shields, 1);
                PickUnique(armors, 1);
            }
            else
            {
                PickUnique(weapons, targetCount - 3);
                PickUnique(shields, 1);
                PickUnique(armors, 2);
            }

            return stock;
        }

        public static int QuoteBuyPrice(CampaignState c, CityData city, string equipId)
        {
            var info = ResolveItem(equipId);
            if (!info.Valid) return 0;
            float edge = EconomySystem.ComputePlayerTradeEdge(c);
            float prosp = city != null ? (1.10f - Mathf.Clamp(city.prosperity, 15f, 95f) / 450f) : 1f;
            return Math.Max(15, Mathf.RoundToInt(info.BasePrice * prosp * (1f - EconomySystem.TradeEdgeK * edge)));
        }

        public static int QuoteSellPrice(CampaignState c, CityData city, string equipId)
        {
            var info = ResolveItem(equipId);
            if (!info.Valid) return 0;
            float edge = EconomySystem.ComputePlayerTradeEdge(c);
            float ratio = Mathf.Min(0.70f, SellBackRatio + EconomySystem.TradeEdgeK * edge * 0.5f);
            return Math.Max(5, Mathf.RoundToInt(info.BasePrice * ratio));
        }

        public static string BuyFromCity(CampaignState c, CityData city, string equipId, bool autoEquip = false)
        {
            if (c == null || city == null) return "城池无效。";
            var stock = EnsureCityArmoryStock(c, city);
            if (!stock.Contains(equipId)) return $"{city.name}铁匠铺当前没有此件装备。";
            var info = ResolveItem(equipId);
            if (!info.Valid) return "无效装备。";
            int price = QuoteBuyPrice(c, city, equipId);
            if (c.player.gold < price) return $"军资不足，购入【{info.Name}】需 {price} 军资。";

            c.player.gold -= price;
            stock.Remove(equipId);
            c.bag.AddEquipment(equipId);
            if (autoEquip) EquipItem(c, equipId);
            return autoEquip
                ? $"购入并装备【{info.Name}】（-{price} 资）。"
                : $"购入【{info.Name}】存入行囊（-{price} 资）。";
        }

        public static string SellToCity(CampaignState c, CityData city, string equipId)
        {
            if (c == null || city == null) return "请在城内变卖装备。";
            int owned = c.bag.CountEquipment(equipId);
            if (owned <= 0) return "行囊中未拥有该装备。";
            if (owned == 1 && IsEquipped(c, equipId))
                return "该装备正在穿戴中，请先更换其他装备再出售。";
            var info = ResolveItem(equipId);
            if (!info.Valid) return "无效装备。";
            int pay = QuoteSellPrice(c, city, equipId);
            c.bag.RemoveEquipment(equipId);
            c.player.gold += pay;
            EnsureCityArmoryStock(c, city).Add(equipId);
            return $"售出【{info.Name}】，获得军资 +{pay}。";
        }

        public static bool IsEquipped(CampaignState c, string equipId)
        {
            if (c?.worn == null || string.IsNullOrEmpty(equipId)) return false;
            return c.worn.weaponId == equipId || c.worn.shieldId == equipId || c.worn.armorId == equipId;
        }

        public static string EquipItem(CampaignState c, string equipId)
        {
            if (c == null || string.IsNullOrEmpty(equipId)) return "无效装备。";
            if (c.bag.CountEquipment(equipId) <= 0) return "尚未拥有该装备。";
            var info = ResolveItem(equipId);
            if (!info.Valid) return "无效装备。";

            switch (info.Category)
            {
                case ArmoryItemCategory.Weapon:
                    c.worn.weaponId = equipId;
                    var wDef = EquipmentCatalog.FindWeapon(equipId);
                    if (wDef.TwoHanded) c.worn.shieldId = "none";
                    return $"已装备兵器【{info.Name}】" + (wDef.TwoHanded ? "（双手兵器，已卸下盾牌）。" : "。");
                case ArmoryItemCategory.Shield:
                    if (!string.IsNullOrEmpty(c.worn.weaponId) && EquipmentCatalog.FindWeapon(c.worn.weaponId).TwoHanded)
                        return "当前手持双手兵器，请先切换单手兵器再装备盾牌。";
                    c.worn.shieldId = equipId;
                    return $"已装备盾牌【{info.Name}】。";
                default:
                    c.worn.armorId = equipId;
                    return $"已穿戴护甲【{info.Name}】。";
            }
        }

        public static string UnequipShield(CampaignState c)
        {
            if (c?.worn == null) return "";
            c.worn.shieldId = "none";
            return "已卸下盾牌。";
        }

        // -------------------- Battle Loot Drops --------------------

        public static string RollBattleEquipmentDrop(CampaignState c, EnemyParty enemy, int kills)
        {
            if (c == null || enemy == null) return "";
            int seed = Math.Abs(c.day * 131 + kills * 37 + (enemy.id != null ? enemy.id.GetHashCode() : 17));
            ItemTier minTier;
            ItemTier maxTier;
            bool canDropSpecial = false;

            if (enemy.IsCity || enemy.IsLord)
            {
                minTier = ItemTier.T3;
                maxTier = ItemTier.T5;
                canDropSpecial = (seed % 100) < 30;
            }
            else if (enemy.IsLairAssault || enemy.banditKind == BanditArchetype.Deserters)
            {
                minTier = ItemTier.T3;
                maxTier = ItemTier.T4;
                canDropSpecial = (seed % 100) < 16;
            }
            else if (enemy.banditKind == BanditArchetype.MountainBandits || enemy.banditKind == BanditArchetype.SteppeRaiders)
            {
                minTier = ItemTier.T2;
                maxTier = ItemTier.T3;
            }
            else
            {
                // Regular looters / forest bandits / village raids: 55% chance to drop a T1-T2 piece
                if (seed % 100 >= 55) return "";
                minTier = ItemTier.T1;
                maxTier = ItemTier.T2;
            }

            var pool = new List<string>();
            if (canDropSpecial)
            {
                for (int i = 0; i < EquipmentCatalog.Weapons.Length; i++)
                    if (EquipmentCatalog.Weapons[i].Tier == ItemTier.Special) pool.Add(EquipmentCatalog.Weapons[i].Id);
                for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
                    if (EquipmentCatalog.Shields[i].Tier == ItemTier.Special) pool.Add(EquipmentCatalog.Shields[i].Id);
                for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
                    if (EquipmentCatalog.Armors[i].Tier == ItemTier.Special) pool.Add(EquipmentCatalog.Armors[i].Id);
            }
            else
            {
                for (int i = 0; i < EquipmentCatalog.Weapons.Length; i++)
                    if (EquipmentCatalog.Weapons[i].Tier >= minTier && EquipmentCatalog.Weapons[i].Tier <= maxTier)
                        pool.Add(EquipmentCatalog.Weapons[i].Id);
                for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
                    if (EquipmentCatalog.Shields[i].Tier >= minTier && EquipmentCatalog.Shields[i].Tier <= maxTier)
                        pool.Add(EquipmentCatalog.Shields[i].Id);
                for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
                    if (EquipmentCatalog.Armors[i].Tier >= minTier && EquipmentCatalog.Armors[i].Tier <= maxTier)
                        pool.Add(EquipmentCatalog.Armors[i].Id);
            }
            if (pool.Count == 0) return "";
            string dropId = pool[(seed / 7) % pool.Count];
            c.bag.AddEquipment(dropId);
            var info = ResolveItem(dropId);
            return info.Valid ? $"{info.Name}（{EquipmentCatalog.TierLabel(info.Tier)}）" : "";
        }

        public static void Sanitize(CampaignState c)
        {
            if (c == null) return;
            c.bag.Ensure();
            if (c.bag.ownedEquipment.Count == 0)
            {
                c.bag.ownedEquipment.Add("sword_t1");
                c.bag.ownedEquipment.Add("shield_t1");
                c.bag.ownedEquipment.Add("armor_t1");
            }
            if (c.worn != null)
            {
                if (!string.IsNullOrEmpty(c.worn.weaponId) && c.bag.CountEquipment(c.worn.weaponId) <= 0)
                    c.worn.weaponId = "";
                if (!string.IsNullOrEmpty(c.worn.shieldId) && c.worn.shieldId != "none" && c.bag.CountEquipment(c.worn.shieldId) <= 0)
                    c.worn.shieldId = "";
                if (!string.IsNullOrEmpty(c.worn.armorId) && c.bag.CountEquipment(c.worn.armorId) <= 0)
                    c.worn.armorId = "";
            }
            if (c.cities != null)
            {
                for (int i = 0; i < c.cities.Count; i++)
                    EnsureCityArmoryStock(c, c.cities[i]);
            }
        }
    }
}

using System;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public struct FoodDef
    {
        public FoodKind Kind;
        public string Name;
        public string IconKey;
        public int Nutrition; // Rations provided per unit
        public int BasePrice;
        public string Note;
    }

    /// <summary>
    /// Mount & Blade Multi-Variety Food Supplies + Food Variety Morale Bonus + Herd Pack Horses:
    /// - 7 regional food items carried in PartyState.provisions (synced seamlessly with PartyState.food)
    /// - Carrying multiple distinct food varieties grants +1..+4 daily morale bonus
    /// - Balanced round-robin daily consumption preserves dietary variety as long as possible
    /// - Spare Pack Horses add +12 cargo capacity each & +1.5% infantry march speed (up to +18%).
    /// </summary>
    public static class ProvisionSystem
    {
        public const int PackHorsePrice = 90;
        public const int PackHorseCargoBonus = 12;
        public const int MaxPackHorses = 16;

        public static readonly FoodDef[] Foods =
        {
            new() { Kind = FoodKind.Grain,      Name = "金麦粮谷", IconKey = "spoil_3", Nutrition = 1, BasePrice = 14, Note = "平民基础口粮，平原村庄低价充足" },
            new() { Kind = FoodKind.Bread,      Name = "麦饼干粮", IconKey = "spoil_3", Nutrition = 1, BasePrice = 18, Note = "行军常备干粮，各大城池均有供应" },
            new() { Kind = FoodKind.DriedMeat,  Name = "风干腊肉", IconKey = "spoil_2", Nutrition = 2, BasePrice = 34, Note = "1份抵2份口粮，霜牙北境与牧区价廉" },
            new() { Kind = FoodKind.Cheese,     Name = "醇香奶酪", IconKey = "good_2",  Nutrition = 2, BasePrice = 30, Note = "1份抵2份口粮，耐放提神，圣冠特产" },
            new() { Kind = FoodKind.SmokedFish, Name = "烟熏河鱼", IconKey = "good_1",  Nutrition = 1, BasePrice = 22, Note = "沿海与河畔渡口廉价易得" },
            new() { Kind = FoodKind.DriedFruit, Name = "甘甜果干", IconKey = "good_0",  Nutrition = 1, BasePrice = 22, Note = "耐放解乏，绯岚与曜石果园丰产" },
            new() { Kind = FoodKind.Honey,      Name = "百花蜂蜜", IconKey = "spoil_5", Nutrition = 2, BasePrice = 44, Note = "1份抵2份口粮，林地珍品极耐储存" },
        };

        public static FoodDef GetDef(FoodKind kind) =>
            Foods[Mathf.Clamp((int)kind, 0, Foods.Length - 1)];

        public static void EnsurePlayerProvisions(CampaignState c)
        {
            if (c?.player == null) return;
            c.player.provisions ??= new FoodInventory();
            c.player.provisions.Ensure();
            if (!c.player.provisionsInitialized)
            {
                c.player.provisionsInitialized = true;
                int target = Math.Max(0, c.player.food);
                if (target >= 50)
                {
                    // Starter multi-variety pack matching initial food (e.g. 80 -> Grain 20 + Bread 30 + DriedMeat 15*2)
                    int meat = Math.Min(15, target / 5);
                    int grain = Math.Min(20, (target - meat * 2) / 2);
                    int bread = Math.Max(0, target - meat * 2 - grain);
                    c.player.provisions[FoodKind.Grain] = grain;
                    c.player.provisions[FoodKind.Bread] = bread;
                    c.player.provisions[FoodKind.DriedMeat] = meat;
                }
                else
                {
                    c.player.provisions[FoodKind.Bread] = target;
                }
            }
            SyncExternalFoodDelta(c);
        }

        /// <summary>
        /// Keeps PartyState.provisions and PartyState.food 100% synchronized even when external systems
        /// (battle loot, city granary claims, old tests) directly add or subtract PartyState.food.
        /// </summary>
        public static void SyncExternalFoodDelta(CampaignState c)
        {
            if (c?.player == null) return;
            c.player.provisions ??= new FoodInventory();
            c.player.provisions.Ensure();
            int curRations = c.player.provisions.TotalRations;
            int diff = c.player.food - curRations;
            if (diff > 0)
            {
                c.player.provisions[FoodKind.Bread] += diff;
            }
            else if (diff < 0)
            {
                ConsumeRationsInternal(c.player.provisions, -diff);
            }
            c.player.food = c.player.provisions.TotalRations;
        }

        public static int DistinctFoodTypes(CampaignState c)
        {
            EnsurePlayerProvisions(c);
            return c.player.provisions.DistinctTypes;
        }

        /// <summary>
        /// Classic Mount & Blade food variety morale bonus:
        /// 0-1 kinds: +0 | 2 kinds: +1 | 3 kinds: +2 | 4-5 kinds: +3 | 6-7 kinds: +4 daily morale!
        /// </summary>
        public static int DailyVarietyMoraleBonus(CampaignState c)
        {
            int d = DistinctFoodTypes(c);
            return d switch
            {
                >= 6 => 4,
                >= 4 => 3,
                3 => 2,
                2 => 1,
                _ => 0
            };
        }

        public static string VarietyLabel(CampaignState c)
        {
            int d = DistinctFoodTypes(c);
            int b = DailyVarietyMoraleBonus(c);
            string quality = d >= 6 ? "御膳丰盛" : (d >= 4 ? "膳食多样" : (d >= 2 ? "粗细搭配" : (d == 1 ? "口粮单一" : "断粮")));
            return $"{quality} · {d}/{CampaignConstants.FoodKindCount}种 · 士气+{b}";
        }

        public static (bool shortage, int varietyBonus) ConsumeDailyRations(CampaignState c, int rationCost)
        {
            EnsurePlayerProvisions(c);
            int varietyBonus = DailyVarietyMoraleBonus(c);
            bool shortage = c.player.provisions.TotalRations < rationCost;
            ConsumeRationsInternal(c.player.provisions, rationCost);
            c.player.food = c.player.provisions.TotalRations;
            return (shortage, shortage ? 0 : varietyBonus);
        }

        private static void ConsumeRationsInternal(FoodInventory inv, int rationsNeeded)
        {
            if (inv == null || rationsNeeded <= 0) return;
            inv.Ensure();
            int remaining = rationsNeeded;
            int safety = 0;
            // Round-robin consumption across carried varieties so variety lasts evenly!
            while (remaining > 0 && safety++ < 200)
            {
                bool consumedAny = false;
                for (int i = 0; i < CampaignConstants.FoodKindCount && remaining > 0; i++)
                {
                    if (inv.counts[i] <= 0) continue;
                    int nut = Foods[i].Nutrition;
                    inv.counts[i]--;
                    remaining -= nut;
                    consumedAny = true;
                }
                if (!consumedAny) break;
            }
        }

        // -------------------- City Food Stores & Regional Pricing --------------------

        public static FoodInventory EnsureCityFoodStores(CityData city)
        {
            if (city == null) return new FoodInventory();
            city.Ensure();
            if (!city.foodStoresInitialized)
            {
                city.foodStoresInitialized = true;
                RefreshCityFoodStores(city, fullReset: true);
            }
            return city.foodStores;
        }

        public static void RefreshCityFoodStores(CityData city, bool fullReset = false)
        {
            if (city == null) return;
            city.Ensure();
            for (int i = 0; i < CampaignConstants.FoodKindCount; i++)
            {
                FoodKind fk = (FoodKind)i;
                int target = TargetCityFoodStock(city, fk);
                if (fullReset)
                {
                    city.foodStores[fk] = target;
                }
                else
                {
                    int cur = city.foodStores[fk];
                    int diff = target - cur;
                    if (diff != 0)
                    {
                        int step = Mathf.RoundToInt(diff * 0.25f);
                        if (step == 0) step = diff > 0 ? 1 : -1;
                        city.foodStores[fk] = Math.Max(0, cur + step);
                    }
                }
            }
        }

        private static bool IsCoastalOrRiver(CityData city) =>
            city != null && (city.id == "ironhaven" || city.id == "tidewatch" || city.id == "saltmarsh"
                          || city.id == "ferryport" || city.id == "riverfort" || city.id == "millbrook");

        public static float RegionalFoodMult(CityData city, FoodKind kind)
        {
            if (city == null) return 1f;
            float m = kind switch
            {
                FoodKind.Grain => city.faction == FactionId.Wei ? 0.78f : (city.faction == FactionId.Bandit ? 1.24f : 0.96f),
                FoodKind.Bread => city.kind == SettlementKind.City ? 0.88f : 1.05f,
                FoodKind.DriedMeat => city.faction == FactionId.Bandit ? 0.72f : (city.faction == FactionId.Wu ? 1.18f : 0.96f),
                FoodKind.Cheese => city.faction == FactionId.Wei ? 0.76f : (city.faction == FactionId.Shu ? 1.14f : 1.02f),
                FoodKind.SmokedFish => IsCoastalOrRiver(city) ? 0.70f : 1.22f,
                FoodKind.DriedFruit => (city.faction == FactionId.Wu || city.faction == FactionId.Shu) ? 0.76f : 1.18f,
                FoodKind.Honey => (city.id == "pinehollow" || city.id == "oakrest" || city.faction == FactionId.Wu) ? 0.74f : 1.15f,
                _ => 1f
            };
            if (city.kind == SettlementKind.Village) m *= 0.86f;
            if (city.citySummary != null && city.citySummary.siegeStarveDays > 0) m *= 1.40f;
            return m;
        }

        private static int TargetCityFoodStock(CityData city, FoodKind kind)
        {
            float baseCnt = city.kind == SettlementKind.City ? 14f : (city.kind == SettlementKind.Village ? 10f : 8f);
            float mult = RegionalFoodMult(city, kind);
            return Mathf.Clamp(Mathf.RoundToInt(baseCnt / mult), 3, 28);
        }

        public static int QuoteFoodUnitPrice(CampaignState c, CityData city, FoodKind kind)
        {
            FoodDef def = GetDef(kind);
            float mult = RegionalFoodMult(city, kind);
            float edge = EconomySystem.ComputePlayerTradeEdge(c);
            return Math.Max(4, Mathf.RoundToInt(def.BasePrice * mult * (1f - EconomySystem.TradeEdgeK * edge)));
        }

        public static string BuyFood(CampaignState c, CityData city, FoodKind kind, int count)
        {
            if (c == null || city == null || count <= 0) return "购买参数无效。";
            EnsurePlayerProvisions(c);
            var stores = EnsureCityFoodStores(city);
            int unit = QuoteFoodUnitPrice(c, city, kind);
            int qty = Math.Min(count, Math.Min(stores[kind], c.player.gold / unit));
            if (qty <= 0) return stores[kind] <= 0 ? "本城该食材已售罄。" : "军资不足。";

            int total = qty * unit;
            c.player.gold -= total;
            stores[kind] -= qty;
            c.player.provisions[kind] += qty;
            c.player.food = c.player.provisions.TotalRations;
            FoodDef def = GetDef(kind);
            return $"购入【{def.Name}】×{qty}（+{qty * def.Nutrition} 口粮，-{total} 资）· 当前膳食 {c.player.provisions.DistinctTypes} 种。";
        }

        // -------------------- Herd Pack Horses --------------------

        public static int HerdCargoBonus(CampaignState c) =>
            c?.player != null ? Math.Max(0, c.player.packHorses) * PackHorseCargoBonus : 0;

        /// <summary>
        /// Mount & Blade "footmen on horses" map speed bonus from spare pack/herd horses (up to +18%).
        /// </summary>
        public static float HerdSpeedMult(CampaignState c)
        {
            if (c?.player == null || c.player.packHorses <= 0) return 1f;
            int footmen = Math.Max(0, c.player.troops.Total - c.player.troops.Horses);
            int effective = Math.Min(c.player.packHorses, Math.Max(4, footmen));
            return 1f + Mathf.Min(0.18f, effective * 0.015f);
        }

        public static string BuyPackHorse(CampaignState c)
        {
            if (c?.player == null) return "";
            if (c.player.packHorses >= MaxPackHorses) return $"随军驮马已达上限（{MaxPackHorses} 匹）。";
            if (c.player.gold < PackHorsePrice) return $"军资不足，购置随军驮马需 {PackHorsePrice} 军资。";
            c.player.gold -= PackHorsePrice;
            c.player.packHorses++;
            return $"购入随军驮马 ×1（-{PackHorsePrice} 资），货舱上限 +{PackHorseCargoBonus}，步卒行速提升！";
        }

        public static string SellPackHorse(CampaignState c)
        {
            if (c?.player == null || c.player.packHorses <= 0) return "暂无可出售的随军驮马。";
            c.player.packHorses--;
            int pay = PackHorsePrice / 2;
            c.player.gold += pay;
            return $"售出随军驮马 ×1，收回 {pay} 军资。";
        }
    }
}

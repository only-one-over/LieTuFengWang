using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public struct ArbitrageHint
    {
        public bool Valid;
        public GoodKind Good;
        public string BuyCityId;
        public string BuyCityName;
        public string SellCityId;
        public string SellCityName;
        public int BuyPrice;
        public int SellPrice;
        public int NetProfit;
        public float Distance;
    }

    public struct WorkshopDef
    {
        public WorkshopKind Kind;
        public string Name;
        public string Desc;
        public GoodKind PrimaryInput;
        public GoodKind SecondaryInput;
        public bool UsesTwoInputs;
    }

    /// <summary>
    /// Webband-inspired Mount & Blade economy engine:
    /// - Regional origin price matrix + smooth 2D geographical price waves + settlement type + prosperity + wartime scarcity
    /// - Nonlinear supply-demand curve (1/sqrt(stock/stockBase), clamped 0.55..2.0) with daily baseline drift
    /// - Anti-exploit asymmetric trade spread (buy 1 - k*edge, sell 0.72 + k*edge + farPremium; same-city flip never profits)
    /// - Quantity-weighted origin coordinate tracking for long-haul trade premium (+16% across half the continent)
    /// - Guildmaster daily 5-city price ledger (50 gold/day/city) & live arbitrage rumor finder
    /// - City Workshops / Enterprises with dynamic daily passive income driven by local input prices & prosperity
    /// - Living WorldMap NPC Caravans, Villager Convoys, Bandit Caravan Raids, Roadside Trading, and Player Clan Caravans.
    /// </summary>
    public static class EconomySystem
    {
        public const float PriceNoiseAmp = 0.06f;
        public const float PriceWave1 = 480f;
        public const float PriceWave2 = 290f;
        public const float TradeEdgeK = 0.30f;
        public const float MaxTradeEdge = 0.40f;
        public const float BaseSellSpread = 0.72f;
        public const float FarPremiumMax = 0.16f;
        public const float FarSpan = 1100f;

        public const int GuildLedgerFee = 50;
        public const int WorkshopCost = 750;
        public const int NpcCaravanTarget = 6;
        public const int VillagerConvoyTarget = 6;
        public const int DispatchCaravanCost = 600;

        public static readonly WorkshopDef[] Workshops =
        {
            new()
            {
                Kind = WorkshopKind.SilkWeaver,
                Name = "锦绣织造坊",
                Desc = "收本地生丝织锦",
                PrimaryInput = GoodKind.Silk,
                SecondaryInput = GoodKind.Silk,
                UsesTwoInputs = false
            },
            new()
            {
                Kind = WorkshopKind.IronSmithy,
                Name = "百炼铁匠工坊",
                Desc = "冶铁锻造军械农具",
                PrimaryInput = GoodKind.Iron,
                SecondaryInput = GoodKind.Timber,
                UsesTwoInputs = true
            },
            new()
            {
                Kind = WorkshopKind.TeaSaltHouse,
                Name = "茶盐货栈",
                Desc = "精制茶饼与官盐",
                PrimaryInput = GoodKind.Tea,
                SecondaryInput = GoodKind.Salt,
                UsesTwoInputs = true
            },
            new()
            {
                Kind = WorkshopKind.BreweryMill,
                Name = "酿酒磨坊",
                Desc = "平价粮谷酿酒磨面",
                PrimaryInput = GoodKind.Grain,
                SecondaryInput = GoodKind.Grain,
                UsesTwoInputs = false
            },
        };

        // -------------------- Geographical & Supply-Demand Pricing --------------------

        public static float GoodOriginMult(FactionId faction, GoodKind good)
        {
            return faction switch
            {
                // 圣冠平原：产粮与锻铁，缺东南丝绸与北境毛皮
                FactionId.Wei => good switch
                {
                    GoodKind.Grain => 0.78f,
                    GoodKind.Iron => 0.88f,
                    GoodKind.Timber => 0.94f,
                    GoodKind.Tea => 1.04f,
                    GoodKind.Salt => 1.06f,
                    GoodKind.Spice => 1.14f,
                    GoodKind.Fur => 1.18f,
                    GoodKind.Silk => 1.24f,
                    _ => 1f
                },
                // 曜石西境：盛产精铁、香料与名茶，内陆缺海盐
                FactionId.Shu => good switch
                {
                    GoodKind.Iron => 0.74f,
                    GoodKind.Spice => 0.78f,
                    GoodKind.Tea => 0.86f,
                    GoodKind.Timber => 0.90f,
                    GoodKind.Grain => 0.96f,
                    GoodKind.Fur => 1.08f,
                    GoodKind.Silk => 1.14f,
                    GoodKind.Salt => 1.28f,
                    _ => 1f
                },
                // 绯岚东海：盛产丝绸、名茶、海盐，缺精铁与毛皮
                FactionId.Wu => good switch
                {
                    GoodKind.Silk => 0.72f,
                    GoodKind.Tea => 0.76f,
                    GoodKind.Salt => 0.80f,
                    GoodKind.Grain => 0.94f,
                    GoodKind.Spice => 1.06f,
                    GoodKind.Timber => 1.08f,
                    GoodKind.Iron => 1.24f,
                    GoodKind.Fur => 1.28f,
                    _ => 1f
                },
                // 霜牙北境：盛产毛皮与松木，缺丝绸、香料与粮谷
                _ => good switch
                {
                    GoodKind.Fur => 0.68f,
                    GoodKind.Timber => 0.82f,
                    GoodKind.Iron => 0.96f,
                    GoodKind.Salt => 1.10f,
                    GoodKind.Grain => 1.22f,
                    GoodKind.Tea => 1.24f,
                    GoodKind.Spice => 1.28f,
                    GoodKind.Silk => 1.32f,
                    _ => 1f
                }
            };
        }

        public static bool IsLocalSource(CityData city, GoodKind good)
        {
            if (city == null) return false;
            string[] src = CampaignCatalog.Wares[(int)good].Sources;
            if (src == null) return false;
            for (int i = 0; i < src.Length; i++)
                if (src[i] == city.id) return true;
            return false;
        }

        /// <summary>
        /// Smooth 2D spatial wave (Webband #77) so neighboring towns share readable regional pricing
        /// while distant regions diverge cleanly for each commodity.
        /// </summary>
        public static float PriceNoise(float x, float y, GoodKind good)
        {
            string key = good.ToString();
            uint h = 0;
            for (int i = 0; i < key.Length; i++)
                h = h * 31u + key[i];
            float a1 = (h % 628u) / 100f;
            float a2 = ((h >> 7) % 628u) / 100f;
            float p1 = ((h >> 3) % 628u) / 100f;
            float p2 = ((h >> 11) % 628u) / 100f;
            return 0.6f * Mathf.Sin((x * Mathf.Cos(a1) + y * Mathf.Sin(a1)) / PriceWave1 + p1)
                 + 0.4f * Mathf.Sin((x * Mathf.Cos(a2) + y * Mathf.Sin(a2)) / PriceWave2 + p2);
        }

        public static float BasePriceMult(CityData city, GoodKind good, CampaignState state = null)
        {
            if (city == null) return 1f;
            city.Ensure();
            WareDef w = CampaignCatalog.Wares[(int)good];
            float m = GoodOriginMult(city.faction, good);
            if (IsLocalSource(city, good)) m *= 0.90f;
            m *= 1f + PriceNoiseAmp * PriceNoise(city.x, city.y, good);

            // Webband village rule: villages sell food cheap (0.80x) and trade goods pricey (1.15x)
            if (city.kind == SettlementKind.Village)
                m *= w.Category == GoodCategory.Food ? 0.80f : 1.15f;

            // Higher prosperity slightly lowers consumer baseline prices
            m *= 1.15f - Mathf.Clamp(city.prosperity, 15f, 95f) / 400f;

            // Wartime / siege scarcity premium ("发战争财")
            bool besieged = city.citySummary != null && city.citySummary.siegeStarveDays > 0;
            if (besieged)
            {
                m *= w.Category == GoodCategory.Food ? 1.38f : (w.Category == GoodCategory.Craft ? 1.24f : 1.12f);
            }
            else if (state != null && IsNearActiveFront(state, city))
            {
                if (w.Category == GoodCategory.Food || good == GoodKind.Iron) m *= 1.14f;
            }
            return Mathf.Clamp(m, 0.50f, 1.85f);
        }

        private static bool IsNearActiveFront(CampaignState state, CityData city)
        {
            if (state?.officers == null || city == null) return false;
            for (int i = 0; i < state.officers.Count; i++)
            {
                LordData l = state.officers[i];
                if (l.recovery > 0 || l.capturedByPlayer || l.isPlayerClanParty) continue;
                if (l.faction != city.faction && CampaignRules.Distance(l.x, l.y, city.x, city.y) <= 95f)
                    return true;
            }
            return false;
        }

        public static int StockBase(CityData city, GoodKind good)
        {
            if (city == null) return 12;
            city.Ensure();
            WareDef w = CampaignCatalog.Wares[(int)good];
            float scale = city.kind switch
            {
                SettlementKind.City => 280f,
                SettlementKind.Castle => 150f,
                SettlementKind.Village => 115f,
                _ => 90f
            };
            float orig = GoodOriginMult(city.faction, good) * (IsLocalSource(city, good) ? 0.85f : 1f);
            float raw = scale * (0.55f + city.prosperity / 110f) / (orig * Mathf.Sqrt(Mathf.Max(10f, w.BasePrice)));
            int mill = CampaignRules.BuildingLevel(city, BuildingKind.Mill);
            int bonus = IsLocalSource(city, good) ? mill * 5 : 0;
            int cap = Math.Max(12, CampaignRules.WarehouseCapacity(city) - 4);
            return Mathf.Clamp(Mathf.RoundToInt(raw) + bonus, 6, cap);
        }

        /// <summary>
        /// Webband nonlinear supply curve: 1 / sqrt(stock / stockBase), clamped [0.55, 2.0].
        /// Buying half the stock pushes price to 1.41x; flooding 2x stock lowers price to 0.71x.
        /// </summary>
        public static float SupplyMult(CityData city, GoodKind good, int stock)
        {
            int sBase = Math.Max(1, StockBase(city, good));
            float ratio = Mathf.Max(0.05f, stock / (float)sBase);
            return Mathf.Clamp(Mathf.Pow(ratio, -0.5f), 0.55f, 2.0f);
        }

        public static float PriceMult(CityData city, GoodKind good, int overrideStock = -1, CampaignState state = null)
        {
            int stock = overrideStock >= 0 ? overrideStock : CampaignRules.EnsureStores(city)[good];
            return BasePriceMult(city, good, state) * SupplyMult(city, good, stock);
        }

        public static void NoteCargoOrigin(CampaignState c, GoodKind good, float x, float y, int addedQty)
        {
            if (c == null || addedQty <= 0) return;
            c.EnsureCargoOrigins();
            int idx = (int)good;
            int had = Math.Max(0, c.cargo[good]);
            if (had == 0 || (c.cargoOriginX[idx] <= 0.1f && c.cargoOriginY[idx] <= 0.1f))
            {
                c.cargoOriginX[idx] = x;
                c.cargoOriginY[idx] = y;
            }
            else
            {
                float denom = had + addedQty;
                c.cargoOriginX[idx] = (c.cargoOriginX[idx] * had + x * addedQty) / denom;
                c.cargoOriginY[idx] = (c.cargoOriginY[idx] * had + y * addedQty) / denom;
            }
        }

        public static float FarPremium(CampaignState c, CityData city, GoodKind good)
        {
            if (c == null || city == null) return 0f;
            c.EnsureCargoOrigins();
            int idx = (int)good;
            if (c.cargo[good] <= 0) return 0f;
            float ox = c.cargoOriginX[idx];
            float oy = c.cargoOriginY[idx];
            if (ox <= 0.1f && oy <= 0.1f) return 0f;
            float dist = CampaignRules.Distance(ox, oy, city.x, city.y);
            return FarPremiumMax * Mathf.Clamp01(dist / FarSpan);
        }

        public static float ComputePlayerTradeEdge(CampaignState c)
        {
            if (c == null) return 0f;
            float edge = (NobleSystem.HasCompanionSkill(c, CompanionSkill.Trade) ? 0.10f : 0f)
                       + HeroProgressionSystem.ComputeBonuses(c).TradeEdgePct;
            return Mathf.Clamp(edge, 0f, MaxTradeEdge);
        }

        public static int ComputeUnitTradePrice(CampaignState c, CityData city, GoodKind good, bool buy, int stock, float edge)
        {
            int baseP = CampaignCatalog.Wares[(int)good].BasePrice;
            float pm = PriceMult(city, good, stock, c);
            float far = buy ? 0f : FarPremium(c, city, good);
            float mult = pm * (buy ? (1f - TradeEdgeK * edge) : (BaseSellSpread + TradeEdgeK * edge + far));
            return Math.Max(1, Mathf.RoundToInt(baseP * mult));
        }

        public static MarketQuote BuildMarketQuote(CityData city, GoodKind good, int overrideStock = -1, CampaignState state = null)
        {
            int stock = overrideStock >= 0 ? overrideStock : CampaignRules.EnsureStores(city)[good];
            int sBase = StockBase(city, good);
            float pm = PriceMult(city, good, stock, state);
            float edge = state != null ? ComputePlayerTradeEdge(state) : 0f;
            float far = state != null ? FarPremium(state, city, good) : 0f;
            int baseP = CampaignCatalog.Wares[(int)good].BasePrice;
            int buy = Math.Max(1, Mathf.RoundToInt(baseP * pm * (1f - TradeEdgeK * edge)));
            int sell = Math.Max(1, Mathf.RoundToInt(baseP * pm * (BaseSellSpread + TradeEdgeK * edge + far)));
            int deltaPct = Mathf.RoundToInt((pm - 1f) * 100f);
            return new MarketQuote
            {
                Stock = stock,
                StockBase = sBase,
                BuyPrice = buy,
                SellPrice = sell,
                DeltaPct = deltaPct,
                FarPremiumPct = far * 100f
            };
        }

        public static string FormatPriceDeltaRich(int deltaPct)
        {
            string sign = deltaPct > 0 ? "+" : "";
            string col = deltaPct <= -10 ? "#52E088" : (deltaPct >= 10 ? "#F26E5B" : "#A59B8A");
            string arrow = deltaPct <= -10 ? "▼" : (deltaPct >= 10 ? "▲" : "");
            return $"<color={col}>{arrow}{sign}{deltaPct}%</color>";
        }

        public static void InitializeCityStores(CityData city)
        {
            city.Ensure();
            city.storesInitialized = true;
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                city.stores[g] = StockBase(city, g);
            }
        }

        public static void TickCityStockAndProsperity(CityData city)
        {
            if (city == null) return;
            city.Ensure();
            CargoInventory stock = CampaignRules.EnsureStores(city);
            int cap = CampaignRules.WarehouseCapacity(city);
            int mill = CampaignRules.BuildingLevel(city, BuildingKind.Mill);
            float driftRate = 0.12f + city.prosperity / 700f;

            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int target = StockBase(city, g);
                int cur = stock[g];
                int diff = target - cur;
                int step = 0;
                if (diff != 0)
                {
                    step = Mathf.RoundToInt(diff * driftRate);
                    if (step == 0) step = diff > 0 ? 1 : -1;
                }
                if (IsLocalSource(city, g) && mill > 0 && cur < target + mill * 4)
                    step += Math.Min(mill, 2);
                stock[g] = Mathf.Clamp(cur + step, 0, cap);
            }

            // Gentle prosperity drift (festivals lift prosperity, siege starvation erodes it)
            if (city.festival > 0) city.prosperity = Mathf.Min(95f, city.prosperity + 0.8f);
            if (city.citySummary != null && city.citySummary.siegeStarveDays > 0)
                city.prosperity = Mathf.Max(15f, city.prosperity - 1.5f);
            else if (city.prosperity < 45f)
                city.prosperity = Mathf.Min(45f, city.prosperity + 0.25f);
        }

        // -------------------- Guildmaster Price Ledger & Arbitrage Hints --------------------

        public static bool IsLedgerUnlockedToday(CampaignState c, CityData city) =>
            c != null && city != null && city.ledgerPaidDay == c.day;

        public static string UnlockGuildLedger(CampaignState c, CityData city)
        {
            if (c == null || city == null) return "城池无效。";
            if (IsLedgerUnlockedToday(c, city)) return "今日商会价格账本已查阅，本日免费翻看。";
            if (c.player.gold < GuildLedgerFee) return $"商会掌柜合上账册：「查阅五城行情账本需 {GuildLedgerFee} 军资，概不赊账。」";
            c.player.gold -= GuildLedgerFee;
            city.ledgerPaidDay = c.day;
            return $"已付 {GuildLedgerFee} 军资，翻开【{city.name}商会价格账本】（今日免费复查）。";
        }

        public static List<CityData> GetNearestCitiesForLedger(CampaignState c, CityData here, int maxCount = 5)
        {
            var result = new List<CityData>();
            if (c?.cities == null || here == null) return result;
            result.Add(here);

            var candidates = new List<CityData>();
            for (int i = 0; i < c.cities.Count; i++)
            {
                CityData t = c.cities[i];
                if (t == null || t == here || t.kind == SettlementKind.Relic) continue;
                if (t.kind == SettlementKind.City) candidates.Add(t);
            }
            candidates.Sort((a, b) => CampaignRules.Distance(a.x, a.y, here.x, here.y).CompareTo(CampaignRules.Distance(b.x, b.y, here.x, here.y)));
            for (int i = 0; i < candidates.Count && result.Count < maxCount; i++)
                result.Add(candidates[i]);
            return result;
        }

        public static ArbitrageHint FindBestArbitrageFrom(CampaignState c, CityData origin)
        {
            var best = new ArbitrageHint { Valid = false, NetProfit = int.MinValue };
            if (c?.cities == null || origin == null) return best;
            float edge = ComputePlayerTradeEdge(c);

            for (int gIdx = 0; gIdx < CampaignConstants.GoodCount; gIdx++)
            {
                GoodKind g = (GoodKind)gIdx;
                int stock = CampaignRules.EnsureStores(origin)[g];
                if (stock <= 0) continue;
                int buyPrice = ComputeUnitTradePrice(c, origin, g, true, stock, edge);
                int baseP = CampaignCatalog.Wares[gIdx].BasePrice;

                for (int ci = 0; ci < c.cities.Count; ci++)
                {
                    CityData dest = c.cities[ci];
                    if (dest == null || dest == origin || dest.kind == SettlementKind.Relic) continue;
                    if (!CampaignRules.IsCityAvailable(c, dest)) continue;

                    float dist = CampaignRules.Distance(origin.x, origin.y, dest.x, dest.y);
                    float far = FarPremiumMax * Mathf.Clamp01(dist / FarSpan);
                    float destPm = PriceMult(dest, g, -1, c);
                    int sellPrice = Math.Max(1, Mathf.RoundToInt(baseP * destPm * (BaseSellSpread + TradeEdgeK * edge + far)));
                    int profit = sellPrice - buyPrice;
                    if (profit > best.NetProfit)
                    {
                        best = new ArbitrageHint
                        {
                            Valid = profit > 0,
                            Good = g,
                            BuyCityId = origin.id,
                            BuyCityName = origin.name,
                            SellCityId = dest.id,
                            SellCityName = dest.name,
                            BuyPrice = buyPrice,
                            SellPrice = sellPrice,
                            NetProfit = profit,
                            Distance = dist
                        };
                    }
                }
            }
            return best;
        }

        // -------------------- City Workshops / Enterprises --------------------

        public static int MaxWorkshops(CampaignState c) => 1 + ClanSystem.GetTier(c);

        public static CityWorkshopData FindWorkshopInCity(CampaignState c, string cityId)
        {
            if (c?.workshops == null || string.IsNullOrEmpty(cityId)) return null;
            for (int i = 0; i < c.workshops.Count; i++)
                if (c.workshops[i].cityId == cityId) return c.workshops[i];
            return null;
        }

        public static int EstimateWorkshopDailyProfit(CampaignState c, CityData city, WorkshopKind kind)
        {
            if (city == null) return 0;
            if (c != null && CampaignRules.IsHostile(c, city)) return 0;
            city.Ensure();
            WorkshopDef def = Workshops[(int)kind];
            float p1 = BasePriceMult(city, def.PrimaryInput, c);
            float avgInput = def.UsesTwoInputs ? (p1 + BasePriceMult(city, def.SecondaryInput, c)) * 0.5f : p1;
            float cheapness = 1f / Mathf.Clamp(avgInput, 0.55f, 1.55f);
            float prospScale = 0.72f + city.prosperity / 105f;
            float govBonus = ClanSystem.HasGovernor(city) ? 1.18f : 1f;
            int raw = Mathf.RoundToInt(38f * cheapness * prospScale * govBonus);
            return Mathf.Clamp(raw, 14, 120);
        }

        public static string BuyWorkshop(CampaignState c, CityData city, WorkshopKind kind)
        {
            if (c == null || city == null) return "城池无效。";
            c.EnsureCargoOrigins();
            if (city.kind != SettlementKind.City) return "仅主城允许置办商铺工坊。";
            if (!CampaignRules.IsCityAvailable(c, city)) return "敌对城池无法开设商铺。";
            if (FindWorkshopInCity(c, city.id) != null) return $"你在{city.name}已有一座工坊，请先出售再改建。";
            int maxW = MaxWorkshops(c);
            if (c.workshops.Count >= maxW)
                return $"当前家族阶位最多持有 {maxW} 座工坊（提升声望升阶可解锁更多）。";
            if (c.player.gold < WorkshopCost)
                return $"军资不足，开设【{Workshops[(int)kind].Name}】需 {WorkshopCost} 军资。";

            c.player.gold -= WorkshopCost;
            int est = EstimateWorkshopDailyProfit(c, city, kind);
            c.workshops.Add(new CityWorkshopData
            {
                cityId = city.id,
                kind = kind,
                purchasedDay = c.day,
                lastDailyProfit = est
            });
            CampaignRules.AddNews(c, $"{c.player.name}在{city.name}出资置办【{Workshops[(int)kind].Name}】。");
            return $"已在{city.name}开设【{Workshops[(int)kind].Name}】（-{WorkshopCost} 资），预估日收益约 +{est} 军资！";
        }

        public static string SellWorkshop(CampaignState c, string cityId)
        {
            if (c?.workshops == null) return "暂无工坊。";
            int idx = c.workshops.FindIndex(w => w.cityId == cityId);
            if (idx < 0) return "本城未持有工坊。";
            CityWorkshopData ws = c.workshops[idx];
            c.workshops.RemoveAt(idx);
            int refund = WorkshopCost / 2;
            c.player.gold += refund;
            return $"已转让【{Workshops[(int)ws.kind].Name}】，收回 {refund} 军资。";
        }

        public static int TickWorkshopsDaily(CampaignState c)
        {
            if (c?.workshops == null || c.workshops.Count == 0) return 0;
            int sum = 0;
            for (int i = 0; i < c.workshops.Count; i++)
            {
                CityWorkshopData ws = c.workshops[i];
                CityData city = c.cities.Find(t => t.id == ws.cityId);
                if (city == null) continue;
                int daily = EstimateWorkshopDailyProfit(c, city, ws.kind);
                ws.lastDailyProfit = daily;
                if (daily > 0)
                {
                    ws.totalProfit += daily;
                    c.player.gold += daily;
                    c.profit += daily;
                    sum += daily;
                }
            }
            return sum;
        }

        // -------------------- Living WorldMap Caravans, Villagers & Player Clan Caravans --------------------

        public static void Sanitize(CampaignState c)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();
            for (int i = c.traders.Count - 1; i >= 0; i--)
            {
                TraderPartyData t = c.traders[i];
                if (t == null || string.IsNullOrEmpty(t.id) || float.IsNaN(t.x) || float.IsNaN(t.y))
                {
                    c.traders.RemoveAt(i);
                    continue;
                }
                t.Ensure();
                if (t.kind == TraderKind.PlayerClanCaravan &&
                    (string.IsNullOrEmpty(t.leaderCompanionId) || c.hiredCompanions == null || !c.hiredCompanions.Contains(t.leaderCompanionId)))
                {
                    c.traders.RemoveAt(i);
                    continue;
                }
                if (t.troops.Total <= 0 && t.recoveryDays <= 0)
                {
                    if (t.kind == TraderKind.PlayerClanCaravan) t.recoveryDays = 3;
                    else c.traders.RemoveAt(i);
                }
            }
            for (int i = c.workshops.Count - 1; i >= 0; i--)
            {
                if (c.workshops[i] == null || c.cities.Find(t => t.id == c.workshops[i].cityId) == null)
                    c.workshops.RemoveAt(i);
            }
            EnsureTraders(c);
        }

        public static void EnsureTraders(CampaignState c)
        {
            if (c?.cities == null || c.cities.Count == 0) return;
            c.EnsureCargoOrigins();
            int caravans = 0, villagers = 0;
            for (int i = 0; i < c.traders.Count; i++)
            {
                if (c.traders[i].kind == TraderKind.NpcCaravan) caravans++;
                else if (c.traders[i].kind == TraderKind.VillagerConvoy) villagers++;
            }
            for (int i = caravans; i < NpcCaravanTarget; i++)
                SpawnNpcTrader(c, TraderKind.NpcCaravan, i + c.day * 7);
            for (int i = villagers; i < VillagerConvoyTarget; i++)
                SpawnNpcTrader(c, TraderKind.VillagerConvoy, i + c.day * 13);
        }

        private static TraderPartyData SpawnNpcTrader(CampaignState c, TraderKind kind, int seed)
        {
            var pool = new List<CityData>();
            SettlementKind targetKind = kind == TraderKind.NpcCaravan ? SettlementKind.City : SettlementKind.Village;
            for (int i = 0; i < c.cities.Count; i++)
                if (c.cities[i].kind == targetKind) pool.Add(c.cities[i]);
            if (pool.Count == 0) return null;

            CityData home = pool[Math.Abs(seed) % pool.Count];
            int guardCount = kind == TraderKind.NpcCaravan ? 10 + (Math.Abs(seed * 3) % 7) : 6 + (Math.Abs(seed * 5) % 5);
            float mid = kind == TraderKind.NpcCaravan ? 13f : 8f;
            float w = guardCount / mid;

            var t = new TraderPartyData
            {
                id = $"{(kind == TraderKind.NpcCaravan ? "caravan" : "villager")}_{home.id}_{Math.Abs(seed)}_{c.traders.Count}",
                name = kind == TraderKind.NpcCaravan
                    ? $"{CampaignCatalog.FactionBanner(home.faction)}商队"
                    : $"{home.name}运粮队",
                kind = kind,
                faction = home.faction,
                homeCityId = home.id,
                fromCityId = home.id,
                destCityId = home.id,
                x = home.x,
                y = home.y,
                speed = (kind == TraderKind.NpcCaravan ? 15.8f : 12.6f) * (0.90f + (Math.Abs(seed * 17) % 21) * 0.01f),
                troops = BuildTraderGuards(guardCount, kind == TraderKind.NpcCaravan),
                cargo = new CargoInventory(),
                purse = Mathf.RoundToInt((kind == TraderKind.NpcCaravan ? 210f : 55f) * w)
            };
            FillTraderCargo(t, home, w, seed);

            float sx = home.x + 18f, sy = home.y + 12f;
            CampaignRules.SnapToSafeLand(c, ref sx, ref sy, 8f, 20f);
            t.x = sx;
            t.y = sy;
            PickNextTraderDest(c, t, seed);
            c.traders.Add(t);
            return t;
        }

        private static Roster BuildTraderGuards(int count, bool caravan)
        {
            if (caravan)
            {
                int cav = Math.Max(2, count / 3);
                int arc = Math.Max(2, count / 4);
                int inf = Math.Max(2, count - cav - arc);
                var r = Roster.Create(inf, cav, arc);
                r[TroopKind.Guard] = Math.Max(1, inf / 3);
                r[TroopKind.Infantry] = Math.Max(1, r[TroopKind.Infantry] - r[TroopKind.Guard]);
                return r;
            }
            return Roster.Create(Math.Max(3, count - 2), 0, Math.Min(2, count / 3));
        }

        private static void FillTraderCargo(TraderPartyData t, CityData city, float weightScale, int seed)
        {
            t.cargo = new CargoInventory();
            if (t.kind == TraderKind.VillagerConvoy)
            {
                t.cargo[GoodKind.Grain] = Math.Max(4, Mathf.RoundToInt(10f * weightScale));
                GoodKind spec = CampaignRules.Specialty(city);
                t.cargo[spec] = Math.Max(2, Mathf.RoundToInt(4f * weightScale));
                return;
            }
            // Pick 2 cheap goods at origin city balanced by value (like Webband)
            GoodKind best1 = CampaignRules.Specialty(city);
            GoodKind best2 = (GoodKind)((Math.Abs(seed) + 1) % CampaignConstants.GoodCount);
            if (best2 == best1) best2 = (GoodKind)(((int)best1 + 2) % CampaignConstants.GoodCount);
            int q1 = Math.Max(2, Mathf.RoundToInt(4.5f * weightScale * 70f / CampaignCatalog.Wares[(int)best1].BasePrice));
            int q2 = Math.Max(1, Mathf.RoundToInt(3.0f * weightScale * 70f / CampaignCatalog.Wares[(int)best2].BasePrice));
            t.cargo[best1] = Mathf.Clamp(q1, 2, 16);
            t.cargo[best2] = Mathf.Clamp(q2, 1, 12);
        }

        public static void PickNextTraderDest(CampaignState c, TraderPartyData t, int seed = 0)
        {
            if (c?.cities == null || t == null) return;
            if (t.kind == TraderKind.VillagerConvoy)
            {
                if (t.destCityId != t.homeCityId)
                {
                    t.fromCityId = t.destCityId;
                    t.destCityId = t.homeCityId;
                    return;
                }
                CityData home = c.cities.Find(x => x.id == t.homeCityId);
                CityData nearestCity = null;
                float bestD = float.MaxValue;
                for (int i = 0; i < c.cities.Count; i++)
                {
                    CityData ct = c.cities[i];
                    if (ct.kind != SettlementKind.City) continue;
                    float d = home != null ? CampaignRules.Distance(home.x, home.y, ct.x, ct.y) : 9999f;
                    if (d < bestD) { bestD = d; nearestCity = ct; }
                }
                t.fromCityId = t.homeCityId;
                t.destCityId = nearestCity != null ? nearestCity.id : t.homeCityId;
                return;
            }

            if (t.kind == TraderKind.PlayerClanCaravan)
            {
                CityData cur = c.cities.Find(x => x.id == t.destCityId) ?? c.cities.Find(x => x.id == t.homeCityId);
                ArbitrageHint hint = cur != null ? FindBestArbitrageFrom(c, cur) : default;
                if (hint.Valid && !string.IsNullOrEmpty(hint.SellCityId) && hint.SellCityId != t.destCityId)
                {
                    t.fromCityId = t.destCityId;
                    t.destCityId = hint.SellCityId;
                    return;
                }
            }

            // NPC Caravan (or fallback Clan Caravan): pick another non-hostile major city
            var cities = new List<CityData>();
            for (int i = 0; i < c.cities.Count; i++)
            {
                CityData ct = c.cities[i];
                if (ct.kind != SettlementKind.City || ct.id == t.destCityId) continue;
                if (t.kind == TraderKind.PlayerClanCaravan && !CampaignRules.IsCityAvailable(c, ct)) continue;
                cities.Add(ct);
            }
            if (cities.Count == 0) return;
            int pick = Math.Abs(seed + c.day * 11 + t.id.GetHashCode()) % cities.Count;
            t.fromCityId = t.destCityId;
            t.destCityId = cities[pick].id;
        }

        public static void MoveTraders(CampaignState c, float dtSeconds)
        {
            if (c?.traders == null || dtSeconds <= 0f) return;
            for (int i = 0; i < c.traders.Count; i++)
            {
                TraderPartyData t = c.traders[i];
                if (t == null || t.recoveryDays > 0) continue;
                CityData dest = c.cities.Find(x => x.id == t.destCityId);
                if (dest == null) { PickNextTraderDest(c, t, i); continue; }
                float tx = t.x, ty = t.y;
                float spd = t.speed * CampaignRules.TerrainAt(c, tx, ty).factor;
                bool arrived = CampaignRules.MoveTowards(ref tx, ref ty, dest.x, dest.y, spd * dtSeconds);
                t.x = tx;
                t.y = ty;
                if (arrived || CampaignRules.Distance(t.x, t.y, dest.x, dest.y) <= 18f)
                    OnTraderArrive(c, t, dest);
            }
        }

        public static void OnTraderArrive(CampaignState c, TraderPartyData t, CityData dest)
        {
            if (c == null || t == null || dest == null) return;
            dest.Ensure();
            t.Ensure();

            // 1. Boost destination prosperity & unload carried stock into real city stores
            dest.prosperity = Mathf.Min(95f, dest.prosperity + (t.kind == TraderKind.VillagerConvoy ? 0.25f : 0.65f));
            CargoInventory stores = CampaignRules.EnsureStores(dest);
            int cap = CampaignRules.WarehouseCapacity(dest);

            int soldValue = 0;
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int qty = t.cargo[g];
                if (qty <= 0) continue;
                int unitSell = ComputeUnitTradePrice(c, dest, g, false, stores[g], t.kind == TraderKind.PlayerClanCaravan ? 0.20f : 0.05f);
                soldValue += qty * unitSell;
                stores[g] = Mathf.Clamp(stores[g] + Math.Min(qty, 6), 0, cap);
                t.cargo[g] = 0;
            }

            // 2. Player Clan Caravan books real trade profit & levels Trade XP!
            if (t.kind == TraderKind.PlayerClanCaravan)
            {
                CompanionDef comp = NobleSystem.FindCompanion(t.leaderCompanionId);
                bool hasTradeSkill = comp != null && comp.Skill == CompanionSkill.Trade;
                int legProfit = Mathf.Clamp(Mathf.RoundToInt(soldValue * (hasTradeSkill ? 0.34f : 0.24f)), 48, 165);
                t.lastDailyProfit = legProfit;
                t.totalProfit += legProfit;
                c.player.gold += legProfit;
                c.profit += legProfit;
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Trade, 8);
            }

            // 3. Reload cheap local goods for the next leg and depart
            FillTraderCargo(t, dest, t.kind == TraderKind.PlayerClanCaravan ? 1.25f : 1.0f, c.day + dest.id.GetHashCode());
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int loaded = t.cargo[g];
                if (loaded > 0) stores[g] = Math.Max(1, stores[g] - Math.Min(loaded / 2, 4));
            }
            PickNextTraderDest(c, t, c.day);
        }

        public static (int caravanIncome, string notice) TickTradersDaily(CampaignState c)
        {
            if (c == null) return (0, "");
            EnsureTraders(c);
            int caravanIncome = 0;
            var notices = new List<string>();

            // Advance traders slightly if player waited in place & recover downed clan caravans
            for (int i = 0; i < c.traders.Count; i++)
            {
                TraderPartyData t = c.traders[i];
                if (t == null) continue;
                t.Ensure();
                if (t.recoveryDays > 0)
                {
                    t.recoveryDays--;
                    if (t.recoveryDays == 0)
                    {
                        CityData home = c.cities.Find(x => x.id == t.homeCityId) ?? c.cities[0];
                        t.x = home.x;
                        t.y = home.y;
                        t.troops = BuildTraderGuards(16, true);
                        PickNextTraderDest(c, t, c.day);
                        notices.Add($"家族商队【{t.name}】已整编完毕，重新启程跑商！");
                    }
                    continue;
                }
                if (t.kind == TraderKind.PlayerClanCaravan)
                {
                    // Steady daily brokerage dividend on top of arrival windfalls
                    CompanionDef comp = NobleSystem.FindCompanion(t.leaderCompanionId);
                    int baseDiv = comp != null && comp.Skill == CompanionSkill.Trade ? 42 : 28;
                    c.player.gold += baseDiv;
                    c.profit += baseDiv;
                    t.totalProfit += baseDiv;
                    t.lastDailyProfit = Math.Max(t.lastDailyProfit, baseDiv);
                    caravanIncome += baseDiv;
                }
            }

            // Webband #24: Nearby bandits may ambush passing NPC caravans/villagers
            if (c.enemies != null && c.enemies.Count > 0)
            {
                for (int ti = c.traders.Count - 1; ti >= 0; ti--)
                {
                    TraderPartyData t = c.traders[ti];
                    if (t == null || t.recoveryDays > 0) continue;
                    EnemyParty raider = null;
                    for (int ei = 0; ei < c.enemies.Count; ei++)
                    {
                        if (CampaignRules.Distance(c.enemies[ei].x, c.enemies[ei].y, t.x, t.y) <= 58f)
                        {
                            raider = c.enemies[ei];
                            break;
                        }
                    }
                    if (raider == null) continue;
                    string raidAlert = BanditEcologySystem.ResolveCaravanAmbush(c, raider, t);
                    if (!string.IsNullOrEmpty(raidAlert)) notices.Add(raidAlert);
                }
            }

            EnsureTraders(c);
            return (caravanIncome, notices.Count > 0 ? string.Join(" ", notices) : "");
        }

        // -------------------- Player Clan Caravans (Companion Assignment) --------------------

        public static TraderPartyData FindClanCaravanByCompanion(CampaignState c, string compId)
        {
            if (c?.traders == null || string.IsNullOrEmpty(compId)) return null;
            for (int i = 0; i < c.traders.Count; i++)
                if (c.traders[i].kind == TraderKind.PlayerClanCaravan && c.traders[i].leaderCompanionId == compId)
                    return c.traders[i];
            return null;
        }

        public static int CountActiveClanCaravans(CampaignState c)
        {
            if (c?.traders == null) return 0;
            int cnt = 0;
            for (int i = 0; i < c.traders.Count; i++)
                if (c.traders[i].kind == TraderKind.PlayerClanCaravan) cnt++;
            return cnt;
        }

        public static int MaxClanCaravans(CampaignState c) => Math.Min(3, 1 + ClanSystem.GetTier(c) / 2);

        public static string DispatchClanCaravan(CampaignState c, string compId, CityData startCity = null)
        {
            if (c == null || string.IsNullOrEmpty(compId)) return "";
            ClanSystem.Ensure(c);
            c.EnsureCargoOrigins();
            CompanionDef def = NobleSystem.FindCompanion(compId);
            if (def == null || c.hiredCompanions == null || !c.hiredCompanions.Contains(compId))
                return "该成员尚未加入家族。";
            var role = ClanSystem.GetCompanionAssignment(c, compId);
            if (role != CompanionAssignmentKind.InPlayerParty)
                return $"{def.Name}当前正在执行其他家族职务，请先召回。";
            int maxCaravans = MaxClanCaravans(c);
            if (CountActiveClanCaravans(c) >= maxCaravans)
                return $"当前家族阶位最多派出 {maxCaravans} 支家族商队（提升声望升阶可解锁更多）。";
            if (c.player.gold < DispatchCaravanCost)
                return $"军资不足，组建家族商队需 {DispatchCaravanCost} 军资（含 16 名护卫与启动货本）。";

            c.player.gold -= DispatchCaravanCost;
            CityData origin = startCity;
            if (origin == null)
            {
                float bestD = float.MaxValue;
                for (int i = 0; i < c.cities.Count; i++)
                {
                    if (c.cities[i].kind != SettlementKind.City || !CampaignRules.IsCityAvailable(c, c.cities[i])) continue;
                    float d = CampaignRules.Distance(c.player.x, c.player.y, c.cities[i].x, c.cities[i].y);
                    if (d < bestD) { bestD = d; origin = c.cities[i]; }
                }
                origin ??= c.cities[0];
            }

            float sx = origin.x + 16f, sy = origin.y + 14f;
            CampaignRules.SnapToSafeLand(c, ref sx, ref sy, 8f, 18f);
            var caravan = new TraderPartyData
            {
                id = "clan_caravan_" + compId,
                name = $"{c.clan.clanName}商队·{def.Name}",
                kind = TraderKind.PlayerClanCaravan,
                faction = c.hasPledge ? c.pledge : FactionId.Shu,
                leaderCompanionId = compId,
                homeCityId = origin.id,
                fromCityId = origin.id,
                destCityId = origin.id,
                x = sx,
                y = sy,
                speed = 17.5f,
                troops = BuildTraderGuards(16, true),
                cargo = new CargoInventory(),
                purse = 320
            };
            FillTraderCargo(caravan, origin, 1.25f, c.day + compId.GetHashCode());
            PickNextTraderDest(c, caravan, c.day);
            c.traders.Add(caravan);

            CampaignRules.AddNews(c, $"{c.clan.clanName}委派{def.Name}率领家族商队从{origin.name}启程跑商！");
            return $"已组建家族商队【{caravan.name}】（-{DispatchCaravanCost} 资）！将自动寻找高差价城池低买高卖并按日上缴利润。";
        }

        public static string RecallClanCaravan(CampaignState c, string compId)
        {
            if (c?.traders == null || string.IsNullOrEmpty(compId)) return "";
            TraderPartyData car = FindClanCaravanByCompanion(c, compId);
            if (car == null) return "未找到该成员统领的家族商队。";
            int refund = DispatchCaravanCost / 2;
            c.player.gold += refund;
            c.traders.Remove(car);
            CompanionDef def = NobleSystem.FindCompanion(compId);
            return $"已召回家族商队【{def?.Name ?? compId}】归队，变卖余货收回 {refund} 军资！";
        }

        // -------------------- Roadside Caravan Trading & Robbery --------------------

        public static int RoadTradeUnitPrice(CampaignState c, TraderPartyData t, GoodKind good, bool playerBuys)
        {
            int baseP = CampaignCatalog.Wares[(int)good].BasePrice;
            float edge = ComputePlayerTradeEdge(c);
            float mult = playerBuys ? (0.94f - TradeEdgeK * edge * 0.5f) : (0.76f + TradeEdgeK * edge * 0.5f);
            return Math.Max(1, Mathf.RoundToInt(baseP * mult));
        }

        public static string ExecuteRoadTrade(CampaignState c, TraderPartyData t, GoodKind good, bool playerBuys, int count)
        {
            if (c == null || t == null || count <= 0) return "交易参数无效。";
            t.Ensure();
            c.EnsureCargoOrigins();
            int weight = CampaignCatalog.Wares[(int)good].Weight;
            int unit = RoadTradeUnitPrice(c, t, good, playerBuys);

            if (playerBuys)
            {
                int avail = t.cargo[good];
                int space = Math.Max(0, (CampaignRules.CargoHoldCapacity(c) - CampaignRules.CargoLoad(c)) / weight);
                int afford = c.player.gold / unit;
                int qty = Math.Min(count, Math.Min(avail, Math.Min(space, afford)));
                if (qty <= 0) return "商队库存、军资或剩余载重不足。";
                int total = qty * unit;
                NoteCargoOrigin(c, good, t.x, t.y, qty);
                c.basis[good] += total;
                c.cargo[good] += qty;
                t.cargo[good] -= qty;
                c.player.gold -= total;
                t.purse += total;
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Trade, Math.Max(3, qty * 4));
                return $"向{t.name}购入{CampaignCatalog.Wares[(int)good].Name} ×{qty}（-{total} 资）。";
            }
            else
            {
                int have = c.cargo[good];
                int purseCap = t.purse / unit;
                int qty = Math.Min(count, Math.Min(have, purseCap));
                if (qty <= 0) return have <= 0 ? "货舱无此商品。" : "商队随行银钱不足。";
                int total = qty * unit;
                int cost = Mathf.RoundToInt((float)c.basis[good] * qty / Math.Max(1, c.cargo[good]));
                c.basis[good] -= cost;
                c.cargo[good] -= qty;
                t.cargo[good] += qty;
                c.player.gold += total;
                t.purse -= total;
                c.profit += total - cost;
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Trade, Math.Max(3, qty * 4));
                return $"向{t.name}售出{CampaignCatalog.Wares[(int)good].Name} ×{qty}（+{total} 资，盈亏 {total - cost}）。";
            }
        }

        public static string ApplyRobberyPenaltyIfPeace(CampaignState c, TraderPartyData t)
        {
            if (c == null || t == null) return "";
            bool atWar = c.hasPledge && c.pledge != t.faction;
            if (atWar) return $"与{CampaignCatalog.FactionBanner(t.faction)}军正处交战，截击其商队属正当军掠！";

            c.renown = Math.Max(0, c.renown - 5);
            if (c.officers != null)
            {
                for (int i = 0; i < c.officers.Count; i++)
                {
                    if (!c.officers[i].isPlayerClanParty && c.officers[i].faction == t.faction)
                        NobleSystem.AddRelation(c, c.officers[i].id, -4, rippleClan: false);
                }
            }
            CampaignRules.AddNews(c, $"{c.player.name}悍然劫掠{t.name}，声望受损！");
            return $"劫掠和平势力商队！声望 -5，{CampaignCatalog.FactionBanner(t.faction)}诸领主好感 -4。";
        }

        public static string CollectTraderBattleLoot(CampaignState c, string enemyId)
        {
            if (c?.traders == null || string.IsNullOrEmpty(enemyId) || !enemyId.StartsWith("trader_", StringComparison.Ordinal))
                return "";
            string tid = enemyId.Substring("trader_".Length);
            int idx = c.traders.FindIndex(x => x.id == tid);
            if (idx < 0) return "";
            TraderPartyData t = c.traders[idx];
            c.traders.RemoveAt(idx);

            int purse = Math.Max(40, t.purse);
            c.player.gold += purse;
            var looted = new List<string> { $"商队钱匣 +{purse} 资" };
            int freeLoad = Math.Max(0, CampaignRules.CargoHoldCapacity(c) - CampaignRules.CargoLoad(c));
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int cnt = t.cargo[g];
                if (cnt <= 0) continue;
                int w = CampaignCatalog.Wares[i].Weight;
                int take = Math.Min(cnt, freeLoad / w);
                if (take > 0)
                {
                    NoteCargoOrigin(c, g, t.x, t.y, take);
                    c.cargo[g] += take;
                    freeLoad -= take * w;
                    looted.Add($"{CampaignCatalog.Wares[i].Name} ×{take}");
                }
            }
            return "商队缴获：" + string.Join("、", looted);
        }
    }
}

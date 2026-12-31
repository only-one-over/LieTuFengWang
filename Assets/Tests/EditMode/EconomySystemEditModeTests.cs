using System;
using System.IO;
using NUnit.Framework;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class EconomySystemEditModeTests
    {
        [Test]
        public void NonlinearSupplyCurve_And_AntiExploitSpread_NeverPrintsMoneyInSameCity()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 10000;
            // Max out trade skill + hire trade companion to test worst-case spread compression
            c.hero.skills[(int)HeroSkillKind.Trade].level = 60;
            NobleSystem.HireCompanion(c, "comp_mervan");

            CityData city = c.cities[0];
            MarketQuote before = CampaignRules.GetMarket(city, GoodKind.Silk, -1, c);
            int goldBefore = c.player.gold;

            // Buy 6 units -> stock drops, next unit buy price rises
            string buyMsg = CampaignRules.ExecuteTrade(c, city, GoodKind.Silk, true, 6);
            Assert.IsTrue(buyMsg.Contains("买入"), buyMsg);
            MarketQuote afterBuy = CampaignRules.GetMarket(city, GoodKind.Silk, -1, c);
            Assert.Less(afterBuy.Stock, before.Stock);
            Assert.Greater(afterBuy.BuyPrice, before.BuyPrice, "Depleting stock must push unit buy price up.");

            // Sell all 6 units immediately in the exact same city -> MUST NOT print money!
            string sellMsg = CampaignRules.ExecuteTrade(c, city, GoodKind.Silk, false, 6);
            Assert.IsTrue(sellMsg.Contains("卖出"), sellMsg);
            Assert.AreEqual(0, c.cargo[GoodKind.Silk]);
            Assert.Less(c.player.gold, goldBefore, "Same-city buy-then-sell must never profit even at max Trade edge.");
        }

        [Test]
        public void LongHaulOriginPremium_And_RegionalArbitrage_PaysProfit()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 5000;

            CityData wuSilkCity = c.cities.Find(t => t.id == "crimsonvale");
            CityData northFrostCity = c.cities.Find(t => t.id == "frostfang");
            Assert.IsNotNull(wuSilkCity);
            Assert.IsNotNull(northFrostCity);

            // Buy cheap Silk in Wu origin
            int goldStart = c.player.gold;
            string buyMsg = CampaignRules.ExecuteTrade(c, wuSilkCity, GoodKind.Silk, true, 5);
            Assert.IsTrue(buyMsg.Contains("买入"), buyMsg);
            Assert.AreEqual(5, c.cargo[GoodKind.Silk]);

            // Origin tracked -> long-haul premium at distant Frostfang must be significant (> 10%)
            float farHere = EconomySystem.FarPremium(c, wuSilkCity, GoodKind.Silk);
            float farNorth = EconomySystem.FarPremium(c, northFrostCity, GoodKind.Silk);
            Assert.AreEqual(0f, farHere, 0.001f);
            Assert.Greater(farNorth, 0.10f, "Hauling Silk from south-east Wu to northern Frostfang must grant long-haul premium.");

            // Selling in scarce Frostfang must yield real arbitrage profit
            string sellMsg = CampaignRules.ExecuteTrade(c, northFrostCity, GoodKind.Silk, false, 5);
            Assert.IsTrue(sellMsg.Contains("远途溢价"), sellMsg);
            Assert.Greater(c.player.gold, goldStart, "Long-haul Silk arbitrage from Wu to Frostfang should be profitable.");
        }

        [Test]
        public void GuildLedger_ChargesOncePerDay_And_FindsRealArbitrageHint()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 500;
            CityData city = c.cities.Find(t => t.id == "crimsonvale");
            Assert.IsFalse(EconomySystem.IsLedgerUnlockedToday(c, city));

            // First open charges 50 gold
            string m1 = EconomySystem.UnlockGuildLedger(c, city);
            Assert.IsTrue(m1.Contains("账本"), m1);
            Assert.IsTrue(EconomySystem.IsLedgerUnlockedToday(c, city));
            Assert.AreEqual(450, c.player.gold);

            // Re-opening same day is free
            EconomySystem.UnlockGuildLedger(c, city);
            Assert.AreEqual(450, c.player.gold);

            var towns = EconomySystem.GetNearestCitiesForLedger(c, city, 5);
            Assert.AreEqual(5, towns.Count);
            Assert.AreEqual(city, towns[0]);

            ArbitrageHint hint = EconomySystem.FindBestArbitrageFrom(c, city);
            Assert.IsTrue(hint.Valid, "Expected at least one positive arbitrage route from crimsonvale.");
            Assert.Greater(hint.NetProfit, 0);
        }

        [Test]
        public void Workshops_DynamicProfitByLocalInput_BuyTickAndSell()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;
            CityData wu = c.cities.Find(t => t.id == "crimsonvale");
            CityData north = c.cities.Find(t => t.id == "frostfang");

            int silkInWu = EconomySystem.EstimateWorkshopDailyProfit(c, wu, WorkshopKind.SilkWeaver);
            int silkInNorth = EconomySystem.EstimateWorkshopDailyProfit(c, north, WorkshopKind.SilkWeaver);
            Assert.Greater(silkInWu, silkInNorth, "Silk Weaver must be more profitable in Silk-producing Wu than Silk-scarce Frostfang.");

            string buyRes = EconomySystem.BuyWorkshop(c, wu, WorkshopKind.SilkWeaver);
            Assert.IsTrue(buyRes.Contains("开设"), buyRes);
            Assert.AreEqual(3000 - EconomySystem.WorkshopCost, c.player.gold);

            int goldBeforeTick = c.player.gold;
            int earned = EconomySystem.TickWorkshopsDaily(c);
            Assert.Greater(earned, 20);
            Assert.AreEqual(goldBeforeTick + earned, c.player.gold);

            string sellRes = EconomySystem.SellWorkshop(c, wu.id);
            Assert.IsTrue(sellRes.Contains("转让"), sellRes);
            Assert.IsNull(EconomySystem.FindWorkshopInCity(c, wu.id));
        }

        [Test]
        public void LivingCaravans_RoadTrade_ClanCaravan_And_BinarySaveRoundTrip()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_econ_{Guid.NewGuid():N}.sav");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(0);
                c.player.gold = 5000;

                // Initial campaign must spawn 6 NPC caravans + 6 villager convoys
                Assert.AreEqual(EconomySystem.NpcCaravanTarget + EconomySystem.VillagerConvoyTarget, c.traders.Count);

                // Caravan arrival lifts destination prosperity
                TraderPartyData npcCar = c.traders.Find(t => t.kind == TraderKind.NpcCaravan);
                Assert.IsNotNull(npcCar);
                CityData dest = c.cities.Find(t => t.id == npcCar.destCityId);
                float prospBefore = dest.prosperity;
                EconomySystem.OnTraderArrive(c, npcCar, dest);
                Assert.Greater(dest.prosperity, prospBefore);

                // Roadside trading buys stock from caravan
                GoodKind carried = GoodKind.Silk;
                for (int i = 0; i < CampaignConstants.GoodCount; i++)
                {
                    if (npcCar.cargo[(GoodKind)i] > 0) { carried = (GoodKind)i; break; }
                }
                int carStockBefore = npcCar.cargo[carried];
                string roadMsg = EconomySystem.ExecuteRoadTrade(c, npcCar, carried, true, 1);
                Assert.IsTrue(roadMsg.Contains("购入"), roadMsg);
                Assert.AreEqual(carStockBefore - 1, npcCar.cargo[carried]);
                Assert.AreEqual(1, c.cargo[carried]);

                // Dispatch hired companion as autonomous Player Clan Caravan
                NobleSystem.HireCompanion(c, "comp_mervan");
                string disp = EconomySystem.DispatchClanCaravan(c, "comp_mervan");
                Assert.IsTrue(disp.Contains("已组建家族商队"), disp);
                Assert.AreEqual(CompanionAssignmentKind.LeadingCaravan, ClanSystem.GetCompanionAssignment(c, "comp_mervan"));

                TraderPartyData clanCar = EconomySystem.FindClanCaravanByCompanion(c, "comp_mervan");
                Assert.IsNotNull(clanCar);
                int goldBeforeDay = c.player.gold;
                var (carInc, _) = EconomySystem.TickTradersDaily(c);
                Assert.Greater(carInc, 0);
                Assert.Greater(c.player.gold, goldBeforeDay);

                // Open workshop & unlock ledger, then verify MemoryPack binary round-trip preserves all new fields
                CityData wu = c.cities.Find(t => t.id == "crimsonvale");
                EconomySystem.UnlockGuildLedger(c, wu);
                EconomySystem.BuyWorkshop(c, wu, WorkshopKind.SilkWeaver);

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string lerr, out _, tempPath);
                Assert.IsNotNull(loaded, lerr);
                Assert.IsNotNull(EconomySystem.FindClanCaravanByCompanion(loaded, "comp_mervan"));
                Assert.IsNotNull(EconomySystem.FindWorkshopInCity(loaded, wu.id));
                Assert.IsTrue(EconomySystem.IsLedgerUnlockedToday(loaded, loaded.cities.Find(t => t.id == "crimsonvale")));
                Assert.AreEqual(1, loaded.cargo[carried]);
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

using System;
using System.IO;
using NUnit.Framework;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class ArmoryAndProvisionEditModeTests
    {
        [Test]
        public void CityArmory_IsRegionalLimited_NeverStocksSpecials_And_RespectsTier()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);

            CityData village = c.cities.Find(t => t.kind == SettlementKind.Village);
            CityData wuCity = c.cities.Find(t => t.id == "crimsonvale");
            CityData northCity = c.cities.Find(t => t.id == "frostfang");
            Assert.IsNotNull(village);
            Assert.IsNotNull(wuCity);
            Assert.IsNotNull(northCity);

            var vilStock = ArmorySystem.EnsureCityArmoryStock(c, village);
            Assert.LessOrEqual(vilStock.Count, 2, "Village must only carry 1-2 rustic items.");
            for (int i = 0; i < vilStock.Count; i++)
                Assert.AreEqual(ItemTier.T1, ArmorySystem.ResolveItem(vilStock[i]).Tier, "Village must never sell T2+ gear.");

            var wuStock = ArmorySystem.EnsureCityArmoryStock(c, wuCity);
            var northStock = ArmorySystem.EnsureCityArmoryStock(c, northCity);
            Assert.LessOrEqual(wuStock.Count, 7, "City armory must carry only a limited rotating subset.");
            Assert.GreaterOrEqual(wuStock.Count, 4);

            // Different factions must not have identical armory stocks
            bool identical = wuStock.Count == northStock.Count;
            if (identical)
            {
                for (int i = 0; i < wuStock.Count; i++)
                    if (!northStock.Contains(wuStock[i])) { identical = false; break; }
            }
            Assert.IsFalse(identical, "Wu and Frostfang cities must stock distinct regional equipment.");

            // No settlement anywhere may stock ItemTier.Special legendaries
            for (int ci = 0; ci < c.cities.Count; ci++)
            {
                var st = ArmorySystem.EnsureCityArmoryStock(c, c.cities[ci]);
                for (int si = 0; si < st.Count; si++)
                    Assert.AreNotEqual(ItemTier.Special, ArmorySystem.ResolveItem(st[si]).Tier,
                        $"City {c.cities[ci].name} must never sell Special legendary {st[si]}.");
            }

            // Cannot buy an item that is NOT currently in this city's stock
            string unstockedRes = ArmorySystem.BuyFromCity(c, village, "sword_sp");
            Assert.IsTrue(unstockedRes.Contains("没有此件装备"), unstockedRes);
        }

        [Test]
        public void Armory_BuyEquipTwoHandedClearsShield_And_SellWorksCleanly()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 5000;
            CityData city = c.cities.Find(t => t.id == "crimsonvale");
            var stock = ArmorySystem.EnsureCityArmoryStock(c, city);
            Assert.Greater(stock.Count, 0);

            string itemToBuy = stock[0];
            int countBefore = stock.Count;
            string buyMsg = ArmorySystem.BuyFromCity(c, city, itemToBuy, autoEquip: true);
            Assert.IsTrue(buyMsg.Contains("购入"), buyMsg);
            Assert.AreEqual(countBefore - 1, stock.Count, "Buying removes item from city armory stock.");
            Assert.IsTrue(ArmorySystem.IsEquipped(c, itemToBuy));

            // Equipping a two-handed weapon automatically unequips shield
            c.bag.AddEquipment("blade_t3");
            c.worn.shieldId = "shield_t1";
            string eq2h = ArmorySystem.EquipItem(c, "blade_t3");
            Assert.IsTrue(eq2h.Contains("双手"), eq2h);
            Assert.AreEqual("blade_t3", c.worn.weaponId);
            Assert.AreEqual("none", c.worn.shieldId);

            // Selling a spare unequipped item pays gold and puts it into city stock
            c.bag.AddEquipment("sword_t2");
            int goldBefore = c.player.gold;
            string sellMsg = ArmorySystem.SellToCity(c, city, "sword_t2");
            Assert.IsTrue(sellMsg.Contains("售出"), sellMsg);
            Assert.Greater(c.player.gold, goldBefore);
            Assert.IsTrue(city.armoryStock.Contains("sword_t2"));
        }

        [Test]
        public void Provisions_MultiVarietyMoraleBonus_BalancedConsumption_And_PackHorses()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;
            CityData city = c.cities.Find(t => t.id == "ironhaven");

            // Buy all 7 varieties -> morale bonus reaches +4/day!
            for (int i = 0; i < CampaignConstants.FoodKindCount; i++)
                ProvisionSystem.BuyFood(c, city, (FoodKind)i, 2);
            Assert.AreEqual(CampaignConstants.FoodKindCount, ProvisionSystem.DistinctFoodTypes(c));
            Assert.AreEqual(4, ProvisionSystem.DailyVarietyMoraleBonus(c));

            // Advancing a day with diverse food increases morale by more than +1
            c.player.morale = 70;
            int rationsBefore = c.player.food;
            CampaignRules.AdvanceDay(c, marching: false);
            Assert.Less(c.player.food, rationsBefore);
            Assert.AreEqual(c.player.provisions.TotalRations, c.player.food, "player.food must stay synced with provisions.TotalRations.");
            Assert.GreaterOrEqual(c.player.morale, 74, "Diverse food should grant strong daily morale recovery.");

            // Herd Pack Horses boost cargo capacity (+12 each) and foot march speed
            int capBefore = CampaignRules.CargoHoldCapacity(c);
            float spdBefore = CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed;
            Assert.IsTrue(ProvisionSystem.BuyPackHorse(c).Contains("购入随军驮马"));
            Assert.IsTrue(ProvisionSystem.BuyPackHorse(c).Contains("购入随军驮马"));
            Assert.AreEqual(capBefore + ProvisionSystem.PackHorseCargoBonus * 2, CampaignRules.CargoHoldCapacity(c));
            Assert.Greater(CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed, spdBefore);
        }

        [Test]
        public void ArmoryAndProvisions_PersistThroughMemoryPackBinarySave()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_armory_{Guid.NewGuid():N}.sav");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(0);
                c.player.gold = 4000;
                c.bag.AddEquipment("blade_t4");
                c.bag.AddEquipment("armor_t4");
                ArmorySystem.EquipItem(c, "blade_t4");
                ArmorySystem.EquipItem(c, "armor_t4");
                ProvisionSystem.BuyPackHorse(c);
                ProvisionSystem.BuyFood(c, c.cities[0], FoodKind.Honey, 3);

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string lerr, out _, tempPath);
                Assert.IsNotNull(loaded, lerr);

                Assert.AreEqual("blade_t4", loaded.worn.weaponId);
                Assert.AreEqual("armor_t4", loaded.worn.armorId);
                Assert.AreEqual(1, loaded.bag.CountEquipment("blade_t4"));
                Assert.AreEqual(1, loaded.player.packHorses);
                Assert.AreEqual(3, loaded.player.provisions[FoodKind.Honey]);
                Assert.AreEqual(loaded.player.provisions.TotalRations, loaded.player.food);
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

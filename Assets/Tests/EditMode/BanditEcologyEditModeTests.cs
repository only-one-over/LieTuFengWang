using System;
using System.IO;
using NUnit.Framework;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class BanditEcologyEditModeTests
    {
        [Test]
        public void InitialCampaign_SpawnsLairsAndTieredRaiders_And_FleeOrHuntAiWorks()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            Assert.AreEqual(BanditEcologySystem.TargetLairCount, c.lairs.Count, "Expected 4 regional bandit lairs.");
            Assert.GreaterOrEqual(c.enemies.Count, BanditEcologySystem.TargetBanditCount, "Expected active roaming raider bands.");

            // Test Flee AI: strong player near weak bandit causes BanditAiMode.Flee
            EnemyParty weak = c.enemies[0];
            c.player.troops = CampaignRules.BuildMilitia(40);
            c.player.x = weak.x + 30f;
            c.player.y = weak.y;
            BanditEcologySystem.DecideBanditBehavior(c, weak, 0);
            Assert.AreEqual(BanditAiMode.Flee, weak.aiMode, "Weak bandit near stronger player army must flee.");

            // Test HuntCaravan AI: move player away & put a weaker villager convoy nearby
            c.player.x = 100f;
            c.player.y = 100f;
            TraderPartyData prey = c.traders.Find(t => t.kind == TraderKind.VillagerConvoy);
            Assert.IsNotNull(prey);
            weak.troops = BanditEcologySystem.BuildBanditRoster(BanditArchetype.SteppeRaiders, 16);
            prey.troops = Roster.Create(5, 0, 1);
            prey.x = weak.x + 50f;
            prey.y = weak.y;
            BanditEcologySystem.DecideBanditBehavior(c, weak, 0);
            Assert.AreEqual(BanditAiMode.HuntCaravan, weak.aiMode, "Stronger bandit near weaker villager convoy should hunt it.");
            Assert.AreEqual(prey.id, weak.huntingTraderId);
        }

        [Test]
        public void CaravanAmbush_TransfersStolenLootOntoBandit_And_PlayerReclaimsOnVictory()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            EnemyParty raider = c.enemies[0];
            raider.troops = BanditEcologySystem.BuildBanditRoster(BanditArchetype.MountainBandits, 20);
            raider.lootPurse = 0;
            raider.lootCargo = new CargoInventory();

            TraderPartyData victim = c.traders.Find(t => t.kind == TraderKind.NpcCaravan);
            Assert.IsNotNull(victim);
            victim.troops = Roster.Create(4, 0, 0);
            victim.purse = 220;
            victim.cargo = new CargoInventory();
            victim.cargo[GoodKind.Silk] = 4;

            // Bandit ambushes and defeats weak caravan -> stolen purse & Silk attach to bandit!
            BanditEcologySystem.ResolveCaravanAmbush(c, raider, victim);
            Assert.IsTrue(raider.HasStolenLoot, "Bandit must carry stolen caravan loot.");
            Assert.GreaterOrEqual(raider.lootPurse, 220);
            Assert.AreEqual(4, raider.lootCargo[GoodKind.Silk]);

            // Player defeats the loaded bandit -> reclaims stolen gold & Silk into player cargo!
            int goldBefore = c.player.gold;
            int silkBefore = c.cargo[GoodKind.Silk];
            CampaignRules.SettleBattle(c, raider, BattleResultKind.Victory, c.player.troops.Clone(), new Roster());
            Assert.GreaterOrEqual(c.player.gold, goldBefore + 220);
            Assert.AreEqual(silkBefore + 4, c.cargo[GoodKind.Silk]);
            Assert.IsTrue(c.report.Contains("追缴商队赃物"), c.report);
        }

        [Test]
        public void LairTick_DrainsProsperity_And_ClearingLairRestoresProsperityAndAwardsTreasury()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            BanditLairData lair = c.lairs[0];
            CityData nearCity = c.cities.Find(t => t.kind != SettlementKind.Relic &&
                CampaignRules.Distance(t.x, t.y, lair.x, lair.y) <= BanditEcologySystem.LairInfluenceRange);
            Assert.IsNotNull(nearCity, "At least one settlement should lie within lair influence range.");

            float pBefore = nearCity.prosperity;
            int purseBefore = lair.purse;
            BanditEcologySystem.TickDaily(c);
            Assert.Less(nearCity.prosperity, pBefore, "Active lair must drain nearby settlement prosperity daily.");
            Assert.Greater(lair.purse, purseBefore, "Active lair must accumulate treasury daily.");

            // Assault & win lair battle -> clears lair, awards treasury, boosts nearby prosperity +6
            int goldBefore = c.player.gold;
            float pBeforeClear = nearCity.prosperity;
            int lairsBefore = c.lairs.Count;
            EnemyParty lairEnemy = BanditEcologySystem.BuildLairAssaultEnemy(lair);
            CampaignRules.SettleBattle(c, lairEnemy, BattleResultKind.Victory, c.player.troops.Clone(), new Roster());

            Assert.AreEqual(lairsBefore - 1, c.lairs.Count);
            Assert.AreEqual(1, c.clearedLairs);
            Assert.Greater(c.player.gold, goldBefore + lair.purse);
            Assert.GreaterOrEqual(nearCity.prosperity, pBeforeClear + 5.5f);
            Assert.IsTrue(c.report.Contains("端掉匪巢"), c.report);
        }

        [Test]
        public void VillageRaid_PlundersGoodsSetsCooldownAndSavesCleanly()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_bandit_{Guid.NewGuid():N}.sav");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(0);
                c.renown = 20;
                CityData village = c.cities.Find(t => t.kind == SettlementKind.Village);
                Assert.IsNotNull(village);
                Assert.AreEqual(0, BanditEcologySystem.VillageRaidCooldownLeft(c, village));

                // Peaceful raid applies renown/relation penalty
                string pen = BanditEcologySystem.ApplyVillageRaidPenalty(c, village);
                Assert.IsTrue(pen.Contains("声望 -6"), pen);
                Assert.AreEqual(14, c.renown);

                // Winning village militia battle awards plunder & sets 7-day cooldown
                int foodBefore = c.player.food;
                float prospBefore = village.prosperity;
                EnemyParty militia = BanditEcologySystem.BuildVillageMilitiaEnemy(village);
                CampaignRules.SettleBattle(c, militia, BattleResultKind.Victory, c.player.troops.Clone(), new Roster());
                Assert.Greater(c.player.food, foodBefore + 20);
                Assert.Less(village.prosperity, prospBefore - 15f);
                Assert.AreEqual(BanditEcologySystem.VillageRaidCooldownDays, BanditEcologySystem.VillageRaidCooldownLeft(c, village));

                // Spawn deserters & verify MemoryPack binary save round-trip preserves lairs, deserters & raidedDay!
                LordData defeated = c.officers[0];
                EnemyParty deserter = BanditEcologySystem.TrySpawnDesertersFromDefeat(c, defeated);
                Assert.IsNotNull(deserter);
                Assert.AreEqual(BanditArchetype.Deserters, deserter.banditKind);

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string lerr, out _, tempPath);
                Assert.IsNotNull(loaded, lerr);
                Assert.AreEqual(c.lairs.Count, loaded.lairs.Count);
                Assert.IsNotNull(loaded.enemies.Find(e => e.banditKind == BanditArchetype.Deserters));
                CityData loadedVil = loaded.cities.Find(t => t.id == village.id);
                Assert.AreEqual(BanditEcologySystem.VillageRaidCooldownDays, BanditEcologySystem.VillageRaidCooldownLeft(loaded, loadedVil));
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

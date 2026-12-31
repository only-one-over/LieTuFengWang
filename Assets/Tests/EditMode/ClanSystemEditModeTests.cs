using System.IO;
using NUnit.Framework;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class ClanSystemEditModeTests
    {
        [Test]
        public void ClanTier_ScalesWithRenown_AndBoostsCapacityAndLimits()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            Assert.AreEqual(0, ClanSystem.GetTier(c));
            int cap0 = CampaignRules.TroopCapacity(c);
            Assert.AreEqual(1, ClanSystem.MaxClanParties(c));
            Assert.AreEqual(5, ClanSystem.MaxCompanions(c));

            c.renown = 45; // Tier 2 (+30 clan cap + 45*4 renown cap)
            Assert.AreEqual(2, ClanSystem.GetTier(c));
            Assert.AreEqual(2, ClanSystem.MaxClanParties(c));
            Assert.AreEqual(7, ClanSystem.MaxCompanions(c));
            Assert.Greater(CampaignRules.TroopCapacity(c), cap0 + 180);

            c.renown = 220; // Tier 5
            Assert.AreEqual(5, ClanSystem.GetTier(c));
            Assert.AreEqual(3, ClanSystem.MaxClanParties(c));
        }

        [Test]
        public void ClanParty_DispatchToggleBanditHuntAndRecall()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;
            c.renown = 20;
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_bahadir").Contains("已招募"));
            Assert.IsTrue(NobleSystem.HasCompanionSkill(c, CompanionSkill.Pathfinding));

            // Dispatch companion as autonomous Clan Party
            int countBefore = c.officers.Count;
            string disp = ClanSystem.DispatchClanParty(c, "comp_bahadir");
            Assert.IsTrue(disp.Contains("已委派"), disp);
            Assert.AreEqual(countBefore + 1, c.officers.Count);
            Assert.AreEqual(CompanionAssignmentKind.LeadingClanParty, ClanSystem.GetCompanionAssignment(c, "comp_bahadir"));
            // While leading a Clan Party, companion no longer provides personal party Pathfinding perk
            Assert.IsFalse(NobleSystem.HasCompanionSkill(c, CompanionSkill.Pathfinding));

            LordData party = ClanSystem.FindClanPartyByCompanion(c, "comp_bahadir");
            Assert.IsNotNull(party);
            Assert.IsTrue(party.isPlayerClanParty);

            // Place a weak bandit right next to the patrolling Clan Party -> daily tick clears it & awards player gold!
            EnemyParty bandit = c.enemies[0];
            bandit.x = party.x + 10f;
            bandit.y = party.y;
            int goldBefore = c.player.gold;
            string tickMsg = ClanSystem.TickDaily(c);
            Assert.IsTrue(tickMsg.Contains("清剿"), tickMsg);
            Assert.Greater(c.player.gold, goldBefore + 100);

            // Toggle stance & recall party -> surviving troops merge into player army and companion rejoins party
            Assert.IsTrue(ClanSystem.ToggleClanPartyStance(c, "comp_bahadir").Contains("随军护卫"));
            Assert.AreEqual(ClanPartyStance.EscortPlayer, party.clanStance);

            int troopsBefore = c.player.troops.Total;
            string rec = ClanSystem.RecallClanParty(c, "comp_bahadir");
            Assert.IsTrue(rec.Contains("已召回"), rec);
            Assert.Greater(c.player.troops.Total, troopsBefore);
            Assert.IsTrue(NobleSystem.HasCompanionSkill(c, CompanionSkill.Pathfinding));
        }

        [Test]
        public void CityGovernor_RequiresPlayerOwnership_AndBoostsEconomyAndTaxAutoCollect()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;
            NobleSystem.HireCompanion(c, "comp_mervan");
            CityData city = c.cities[0];

            // Non-owned city must refuse governor appointment
            city.playerOwned = false;
            Assert.IsTrue(ClanSystem.AssignGovernor(c, "comp_mervan", city.id).Contains("只能在主角拥有的领地"));

            // Owned city accepts governor and receives +4 food & +35% income
            city.playerOwned = true;
            int foodBefore = CampaignRules.FoodDaily(city);
            int incBefore = CampaignRules.IncomeDaily(city);
            Assert.IsTrue(ClanSystem.AssignGovernor(c, "comp_mervan", city.id).Contains("已任命"));
            Assert.AreEqual(foodBefore + 4, CampaignRules.FoodDaily(city));
            Assert.GreaterOrEqual(CampaignRules.IncomeDaily(city), incBefore);

            // Daily tick auto-collects city revenue into player gold
            city.revenue = 100;
            int goldBefore = c.player.gold;
            ClanSystem.TickDaily(c);
            Assert.AreEqual(0, city.revenue);
            Assert.AreEqual(goldBefore + 100, c.player.gold);

            Assert.IsTrue(ClanSystem.RecallGovernor(c, city.id).Contains("已免去"));
            Assert.IsFalse(ClanSystem.HasGovernor(city));
        }

        [Test]
        public void NpcClans_KinshipRipple_MarriageBond_AndWholeClanRecruitment()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 4000;
            c.renown = 50; // Clan Tier 2
            c.hasPledge = true;
            c.pledge = FactionId.Shu;

            Assert.AreEqual(16, ClanSystem.GetAllNpcClans().Count, "Expected 16 distinct NPC noble clans across 36 lords.");

            // Pick a non-royal clan with multiple members (铁卫公爵家: lord_gareth, lord_eleanor, lord_cedric)
            LordData gareth = c.officers.Find(o => o.id == "lord_gareth");
            LordData eleanor = c.officers.Find(o => o.id == "lord_eleanor");
            Assert.IsNotNull(gareth);
            Assert.IsNotNull(eleanor);

            // Adding +20 relation to Gareth ripples +6 to Eleanor (30%)
            NobleSystem.AddRelation(c, gareth.id, 20);
            Assert.AreEqual(20, NobleSystem.GetRelation(c, gareth.id));
            Assert.AreEqual(6, NobleSystem.GetRelation(c, eleanor.id));

            // Raise relation to 35 and form Marriage bond -> +18 to entire clan + permanent +15 troop cap
            NobleSystem.AddRelation(c, gareth.id, 15);
            int capBefore = CampaignRules.TroopCapacity(c);
            string bond = ClanSystem.FormClanBond(c, gareth, asMarriage: true);
            Assert.IsTrue(bond.Contains("联姻成婚成功"), bond);
            Assert.AreEqual(gareth.id, c.clan.spouseLordId);
            Assert.Greater(CampaignRules.TroopCapacity(c), capBefore + 14);

            // Whole-clan recruitment flips all members of 铁卫公爵家 to player's faction (Shu)
            string rec = ClanSystem.RecruitNpcClan(c, gareth);
            Assert.IsTrue(rec.Contains("招安成功"), rec);
            Assert.AreEqual(FactionId.Shu, gareth.faction);
            Assert.AreEqual(FactionId.Shu, eleanor.faction);

            // Royal house (圣冠王室 with King Arthurian) refuses recruitment
            LordData sebastian = c.officers.Find(o => o.id == "lord_sebastian");
            NobleSystem.AddRelation(c, sebastian.id, 80);
            Assert.IsTrue(ClanSystem.RecruitNpcClan(c, sebastian).Contains("王室宗亲"));
        }

        [Test]
        public void CampaignSave_RoundTrip_PreservesClanPartiesGovernorsAndBonds()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_clan_{System.Guid.NewGuid():N}.json");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(0);
                c.player.gold = 5000;
                c.cities[0].playerOwned = true;
                ClanSystem.CycleClanName(c);
                NobleSystem.HireCompanion(c, "comp_bahadir");
                NobleSystem.HireCompanion(c, "comp_mervan");
                ClanSystem.DispatchClanParty(c, "comp_bahadir");
                ClanSystem.AssignGovernor(c, "comp_mervan", c.cities[0].id);

                LordData gareth = c.officers.Find(o => o.id == "lord_gareth");
                NobleSystem.AddRelation(c, gareth.id, 40);
                ClanSystem.FormClanBond(c, gareth, asMarriage: true);

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string lerr, out _, tempPath);
                Assert.IsNotNull(loaded, lerr);

                Assert.AreEqual(c.clan.clanName, loaded.clan.clanName);
                Assert.AreEqual(gareth.id, loaded.clan.spouseLordId);
                Assert.AreEqual("comp_mervan", loaded.cities[0].governorCompanionId);
                Assert.IsNotNull(ClanSystem.FindClanPartyByCompanion(loaded, "comp_bahadir"));
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

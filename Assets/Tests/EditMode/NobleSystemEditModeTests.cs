using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class NobleSystemEditModeTests
    {
        [Test]
        public void InitialCampaign_Spawns36LordsAcross4Factions_WithValidAppearances()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            Assert.AreEqual(36, c.officers.Count, "Expected 36 named lords across 4 factions.");

            var seenIds = new HashSet<string>();
            int wei = 0, shu = 0, wu = 0, bandit = 0;
            for (int i = 0; i < c.officers.Count; i++)
            {
                LordData l = c.officers[i];
                Assert.IsTrue(seenIds.Add(l.id), $"Duplicate lord id: {l.id}");
                Assert.Greater(l.troops.Total, 0, $"Lord {l.name} should start with troops.");
                switch (l.faction)
                {
                    case FactionId.Wei: wei++; break;
                    case FactionId.Shu: shu++; break;
                    case FactionId.Wu: wu++; break;
                    case FactionId.Bandit: bandit++; break;
                }

                ModularHeroRecipe rec = NobleAppearanceFactory.BuildLordRecipe(l);
                Assert.IsNotNull(rec);
                Assert.AreEqual(l.isFemale ? 1 : 0, rec.gender);
                Assert.Greater(rec.weaponIndex, 0);
            }

            Assert.AreEqual(9, wei);
            Assert.AreEqual(9, shu);
            Assert.AreEqual(9, wu);
            Assert.AreEqual(9, bandit);

            for (int i = 0; i < NobleSystem.Companions.Length; i++)
            {
                ModularHeroRecipe cr = NobleAppearanceFactory.BuildCompanionRecipe(NobleSystem.Companions[i]);
                Assert.IsNotNull(cr);
                Assert.Greater(cr.weaponIndex, 0);
            }
        }

        [Test]
        public void Relations_TalkAndGift_UpdateCorrectlyWithCooldown()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            LordData lord = c.officers[0];

            Assert.AreEqual(0, NobleSystem.GetRelation(c, lord.id));
            string talk1 = NobleSystem.TalkToLord(c, lord);
            Assert.IsTrue(talk1.Contains("好感 +"), talk1);
            int afterTalk = NobleSystem.GetRelation(c, lord.id);
            Assert.Greater(afterTalk, 0);

            // Second talk same day hits cooldown
            string talk2 = NobleSystem.TalkToLord(c, lord);
            Assert.IsTrue(talk2.Contains("今日已叙过旧"), talk2);
            Assert.AreEqual(afterTalk, NobleSystem.GetRelation(c, lord.id));

            // Gift favorite good gives larger boost
            GoodKind fav = NobleSystem.PreferredGiftGood(lord.personality);
            c.cargo[fav] = 1;
            string gift = NobleSystem.GiveGiftToLord(c, lord);
            Assert.IsTrue(gift.Contains("偏爱"), gift);
            Assert.AreEqual(0, c.cargo[fav]);
            Assert.Greater(NobleSystem.GetRelation(c, lord.id), afterTalk);
        }

        [Test]
        public void Companions_HireAndPassivePerks_ApplyAcrossRules()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 10000;

            int baseCap = CampaignRules.TroopCapacity(c);
            float baseSpeed = CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed;
            CityData city = c.cities[0];
            TradeQuote baseBuy = CampaignRules.QuoteTrade(c, city, GoodKind.Silk, true, 1);

            // Hire Pathfinding, Trade, Trainer, PrisonerMgmt, Surgery
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_bahadir").Contains("已招募"));
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_mervan").Contains("已招募"));
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_lale").Contains("已招募"));
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_harun").Contains("已招募"));
            Assert.IsTrue(NobleSystem.HireCompanion(c, "comp_ferhat").Contains("已招募"));

            // TroopCapacity: +12 from PrisonerMgmt + 5*2 = +22
            Assert.AreEqual(baseCap + 22, CampaignRules.TroopCapacity(c));

            // Pathfinding boosts march speed
            float boostedSpeed = CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed;
            Assert.Greater(boostedSpeed, baseSpeed * 1.10f);

            // Trade discounts buy price
            TradeQuote traderBuy = CampaignRules.QuoteTrade(c, city, GoodKind.Silk, true, 1);
            Assert.Less(traderBuy.TotalGold, baseBuy.TotalGold);

            // Trainer adds +3 training daily
            int trainBefore = c.training;
            CampaignRules.AdvanceDay(c, false);
            Assert.AreEqual(trainBefore + 3, c.training);

            // Surgery reduces battlefield death ratio (25% vs 40%)
            c.player.troops = Roster.Create(20, 0, 0);
            var survivors = Roster.Create(0, 0, 0);
            var report = new List<string>();
            FieldHospital.Admit(c, survivors, report);
            Assert.IsTrue(report[0].Contains("阵亡 5 人"), report[0]);
            Assert.IsTrue(report[0].Contains("军医救治生效"), report[0]);
        }

        [Test]
        public void NobleQuests_AcceptProgressAndComplete()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;
            LordData lord = c.officers[0];

            // Test DeliverMissive auto-completion on city visit
            CityData dest = c.cities[1];
            var q = new ActiveQuest
            {
                id = "q_test_missive",
                kind = QuestKind.DeliverMissive,
                giverLordId = lord.id,
                giverName = lord.name,
                title = "军情急报",
                targetCityId = dest.id,
                targetCityName = dest.name,
                dueDay = c.day + 5,
                rewardGold = 460,
                rewardRenown = 4,
                rewardRelation = 12
            };
            c.activeQuests.Add(q);

            int goldBefore = c.player.gold;
            string done = NobleSystem.OnCityVisited(c, dest);
            Assert.IsTrue(done.Contains("完成"), done);
            Assert.AreEqual(0, c.activeQuests.Count);
            Assert.AreEqual(goldBefore + 460, c.player.gold);
            Assert.AreEqual(12, NobleSystem.GetRelation(c, lord.id));

            // Test AcceptQuest + AbandonQuest penalty
            string acc = NobleSystem.AcceptQuest(c, lord);
            Assert.IsTrue(acc.Contains("已接取"), acc);
            Assert.AreEqual(1, c.activeQuests.Count);
            string abn = NobleSystem.AbandonQuest(c, c.activeQuests[0].id);
            Assert.IsTrue(abn.Contains("已放弃"), abn);
            Assert.AreEqual(0, c.activeQuests.Count);
            Assert.AreEqual(6, NobleSystem.GetRelation(c, lord.id));
        }

        [Test]
        public void CaptiveLords_CaptureReleaseRansomAndPersuade()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 5000;
            // Hire PrisonerMgmt so capture is guaranteed 100% and ransom +30%
            NobleSystem.HireCompanion(c, "comp_harun");

            LordData king = c.officers.Find(o => o.rank == LordRank.King);
            LordData normalLord = c.officers.Find(o => o.rank == LordRank.Lord);
            Assert.IsNotNull(king);
            Assert.IsNotNull(normalLord);

            var lines = new List<string>();
            Assert.IsTrue(NobleSystem.TryCaptureDefeatedLord(c, king, lines));
            Assert.IsTrue(king.capturedByPlayer);
            Assert.AreEqual(1, c.captives.Count);

            // King refuses persuasion
            string kingPersuade = NobleSystem.PersuadeCaptive(c, king.id);
            Assert.IsTrue(kingPersuade.Contains("宁死不降"), kingPersuade);

            // Ransom king with +30% bonus (900 * 1.3 = 1170)
            int gBefore = c.player.gold;
            string ransomMsg = NobleSystem.RansomCaptive(c, king.id);
            Assert.IsTrue(ransomMsg.Contains("1170"), ransomMsg);
            Assert.AreEqual(gBefore + 1170, c.player.gold);
            Assert.IsFalse(king.capturedByPlayer);

            // Capture and persuade non-king lord with renown >= 25
            c.renown = 30;
            c.hasPledge = true;
            c.pledge = FactionId.Shu;
            Assert.IsTrue(NobleSystem.TryCaptureDefeatedLord(c, normalLord, lines));
            string okPersuade = NobleSystem.PersuadeCaptive(c, normalLord.id);
            Assert.IsTrue(okPersuade.Contains("劝降成功"), okPersuade);
            Assert.AreEqual(FactionId.Shu, normalLord.faction);
            Assert.IsFalse(normalLord.capturedByPlayer);
        }

        [Test]
        public void SmartLordAI_RetreatsFromStrongerHostileAndRecruitsWhenLow()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            LordData lord = c.officers.Find(o => o.faction == FactionId.Wei);
            CityData home = c.cities.Find(t => t.faction == FactionId.Wei);
            Assert.IsNotNull(lord);
            Assert.IsNotNull(home);

            // 1. Low troops -> Recruit at nearest home
            lord.troops = Roster.Create(20, 0, 0);
            NobleSystem.DecideLordBehavior(c, lord, home);
            Assert.AreEqual(LordAiState.Recruit, lord.aiState);
            Assert.AreEqual(home.id, lord.destination);

            // 2. Nearby much stronger hostile player -> Retreat to nearest home
            lord.troops = Roster.Create(50, 0, 0);
            c.hasPledge = true;
            c.pledge = FactionId.Shu;
            c.player.troops = Roster.Create(120, 20, 20);
            c.player.x = lord.x + 25f;
            c.player.y = lord.y;
            NobleSystem.DecideLordBehavior(c, lord, home);
            Assert.AreEqual(LordAiState.Retreat, lord.aiState);
            Assert.AreEqual(home.id, lord.destination);
        }

        [Test]
        public void CampaignSave_PreservesNoblesCompanionsQuestsCaptivesAndOwnership()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_noble_{System.Guid.NewGuid():N}.json");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(0);
                c.player.gold = 5000;
                c.cities[0].playerOwned = true;
                NobleSystem.AddRelation(c, c.officers[0].id, 33);
                NobleSystem.HireCompanion(c, "comp_harun");
                NobleSystem.AcceptQuest(c, c.officers[0]);
                NobleSystem.TryCaptureDefeatedLord(c, c.officers[1], null);

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string loadErr, out _, tempPath);
                Assert.IsNotNull(loaded, loadErr);

                Assert.IsTrue(loaded.cities[0].playerOwned);
                Assert.AreEqual(36, loaded.officers.Count);
                Assert.AreEqual(33, NobleSystem.GetRelation(loaded, loaded.officers[0].id));
                Assert.Contains("comp_harun", loaded.hiredCompanions);
                Assert.AreEqual(1, loaded.activeQuests.Count);
                Assert.AreEqual(1, loaded.captives.Count);
                Assert.IsTrue(loaded.officers[1].capturedByPlayer);
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

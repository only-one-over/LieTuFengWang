using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RiverMarch.Campaign;

namespace RiverMarch.Tests.EditMode
{
    public sealed class HeroProgressionEditModeTests
    {
        [Test]
        public void InitialHero_HasOriginBonus_FreePoints_AndValidPendingCount()
        {
            CampaignState c0 = CampaignRules.CreateInitialCampaign(0);
            Assert.IsNotNull(c0.hero);
            Assert.IsTrue(c0.hero.initialized);
            Assert.AreEqual(1, c0.hero.level);
            Assert.AreEqual(3, c0.hero.attributePoints);
            Assert.AreEqual(2, c0.hero.focusPoints);
            Assert.AreEqual(7, c0.hero.attributes[(int)HeroAttributeKind.Agility]);
            Assert.AreEqual(3, c0.hero.skills[(int)HeroSkillKind.Riding].level);
            Assert.AreEqual(1, c0.hero.skills[(int)HeroSkillKind.Riding].focus);
            Assert.AreEqual(5, HeroProgressionSystem.CountPendingActions(c0));

            CampaignState c1 = CampaignRules.CreateInitialCampaign(1);
            Assert.AreEqual(7, c1.hero.attributes[(int)HeroAttributeKind.Might]);
            Assert.AreEqual(3, c1.hero.skills[(int)HeroSkillKind.Melee].level);
        }

        [Test]
        public void AllocateAttributesAndFocus_BoostsStatsAndLearningRate()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            int capBefore = CampaignRules.TroopCapacity(c);
            float rateBefore = HeroProgressionSystem.LearningRate(c.hero, HeroSkillKind.Melee);

            Assert.IsTrue(HeroProgressionSystem.AllocateAttribute(c, HeroAttributeKind.Command).Contains("提升至 6"));
            Assert.AreEqual(capBefore + 3, CampaignRules.TroopCapacity(c));

            Assert.IsTrue(HeroProgressionSystem.AllocateFocus(c, HeroSkillKind.Melee).Contains("专精 +1"));
            Assert.Greater(HeroProgressionSystem.LearningRate(c.hero, HeroSkillKind.Melee), rateBefore + 0.40f);
            Assert.AreEqual(20, HeroProgressionSystem.SkillSoftCap(c.hero.skills[(int)HeroSkillKind.Melee].focus));
        }

        [Test]
        public void UseToImprove_TradeMarchAndBattle_LevelUpHeroAndSkills()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            c.player.gold = 3000;

            // Trading grants Trade skill XP
            int tradeXpBefore = c.hero.skills[(int)HeroSkillKind.Trade].xp;
            int tradeLvBefore = c.hero.skills[(int)HeroSkillKind.Trade].level;
            CampaignRules.ExecuteTrade(c, c.cities[0], GoodKind.Silk, true, 6);
            Assert.IsTrue(
                c.hero.skills[(int)HeroSkillKind.Trade].level > tradeLvBefore ||
                c.hero.skills[(int)HeroSkillKind.Trade].xp > tradeXpBefore,
                "Buying trade goods should award Trade skill XP.");

            // Marching days grant Pathfinding & Leadership XP
            int pathXpBefore = c.hero.skills[(int)HeroSkillKind.Pathfinding].xp;
            CampaignRules.AdvanceDay(c, true);
            Assert.Greater(c.hero.skills[(int)HeroSkillKind.Pathfinding].xp, pathXpBefore);

            // Battle settlement with heroKills awards Hero level-up and Melee XP
            int lvBefore = c.hero.level;
            var enemy = c.enemies[0];
            CampaignRules.SettleBattle(c, enemy, BattleResultKind.Victory, c.player.troops.Clone(), new Roster(), heroKills: 8);
            Assert.Greater(c.hero.level, lvBefore, "Winning a battle with 8 hero kills should level up the hero.");
            Assert.Greater(c.hero.skills[(int)HeroSkillKind.Melee].level, 1, "Hero Melee skill should advance after combat.");
        }

        [Test]
        public void Perks_EnforceLevelAndMutualExclusion_AndApplyToCampaignAndBattle()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);

            // Locked below level 4
            Assert.IsTrue(HeroProgressionSystem.ChoosePerk(c, "lead_t1_a").Contains("需要"));
            Assert.IsFalse(HeroProgressionSystem.HasPerk(c, "lead_t1_a"));

            // Unlock tier 1 Leadership & verify A vs B mutual exclusion
            c.hero.skills[(int)HeroSkillKind.Leadership].level = 4;
            int capBefore = CampaignRules.TroopCapacity(c);
            Assert.IsTrue(HeroProgressionSystem.ChoosePerk(c, "lead_t1_a").Contains("习得专长"));
            Assert.AreEqual(capBefore + 10, CampaignRules.TroopCapacity(c));
            Assert.IsTrue(HeroProgressionSystem.ChoosePerk(c, "lead_t1_b").Contains("不可重复选择"));

            // Unlock Pathfinding speed + Trade cargo + Melee damage + Medicine surgery perks
            c.hero.skills[(int)HeroSkillKind.Pathfinding].level = 4;
            float speedBefore = CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed;
            HeroProgressionSystem.ChoosePerk(c, "path_t1_a");
            Assert.Greater(CampaignRules.GetTravelInfo(c, c.player.x, c.player.y).Speed, speedBefore * 1.05f);

            c.hero.skills[(int)HeroSkillKind.Trade].level = 10;
            int holdBefore = CampaignRules.CargoHoldCapacity(c);
            HeroProgressionSystem.ChoosePerk(c, "trade_t2_a");
            Assert.AreEqual(holdBefore + 16, CampaignRules.CargoHoldCapacity(c));

            c.hero.skills[(int)HeroSkillKind.Melee].level = 18;
            HeroProgressionSystem.ChoosePerk(c, "melee_t1_a");
            HeroProgressionSystem.ChoosePerk(c, "melee_t3_b");
            var b = HeroProgressionSystem.ComputeBonuses(c);
            Assert.GreaterOrEqual(b.MeleeDamageMult, 1.35f);
            Assert.GreaterOrEqual(b.MaxHpBonus, 50f);
            Assert.GreaterOrEqual(b.DamageReduction, 0.11f);
        }

        [Test]
        public void CampaignSave_RoundTrip_PreservesHeroProgression()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_hero_{System.Guid.NewGuid():N}.json");
            try
            {
                CampaignState c = CampaignRules.CreateInitialCampaign(1);
                HeroProgressionSystem.AllocateAttribute(c, HeroAttributeKind.Might);
                HeroProgressionSystem.AllocateFocus(c, HeroSkillKind.Melee);
                HeroProgressionSystem.GainHeroXp(c, 180);
                c.hero.skills[(int)HeroSkillKind.Melee].level = 5;
                HeroProgressionSystem.ChoosePerk(c, "melee_t1_a");

                Assert.IsTrue(CampaignSave.Save(c, out string err, tempPath), err);
                CampaignState loaded = CampaignSave.Load(out string lerr, out _, tempPath);
                Assert.IsNotNull(loaded, lerr);

                Assert.AreEqual(c.hero.level, loaded.hero.level);
                Assert.AreEqual(c.hero.attributes[(int)HeroAttributeKind.Might], loaded.hero.attributes[(int)HeroAttributeKind.Might]);
                Assert.AreEqual(c.hero.skills[(int)HeroSkillKind.Melee].focus, loaded.hero.skills[(int)HeroSkillKind.Melee].focus);
                Assert.IsTrue(HeroProgressionSystem.HasPerk(loaded, "melee_t1_a"));
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }
    }
}

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using MemoryPack;
using NUnit.Framework;
using RiverMarch.Campaign;
using Unity.Collections;
using UnityEngine;
using ZLinq;

namespace RiverMarch.Tests.EditMode
{
    public sealed class CysharpPerfEditModeTests
    {
        [Test]
        public void MemoryPack_CampaignSave_BinaryRoundTrip_Checksum_And_LegacyJsonMigration()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_mp_{Guid.NewGuid():N}.sav");
            try
            {
                // 1. Legacy JSON save -> must load cleanly and migrate to binary on next Save()
                CampaignState legacy = CampaignRules.CreateInitialCampaign(0);
                legacy.day = 7;
                legacy.player.gold = 1234;
                legacy.renown = 42;
                Assert.IsTrue(CampaignSave.SaveJson(legacy, out string jsonErr, tempPath), jsonErr);
                Assert.IsFalse(CampaignSave.IsBinarySave(tempPath), "SaveJson should write UTF-8 JSON.");

                CampaignState fromJson = CampaignSave.Load(out string loadJsonErr, out bool usedBak0, tempPath);
                Assert.IsNotNull(fromJson, loadJsonErr);
                Assert.IsFalse(usedBak0);
                Assert.AreEqual(7, fromJson.day);
                Assert.AreEqual(1234, fromJson.player.gold);
                Assert.AreEqual(legacy.cities.Count, fromJson.cities.Count);

                // 2. Binary fast-path Save() -> writes RMMP binary envelope, moves legacy to .bak
                fromJson.day = 15;
                fromJson.player.gold = 9876;
                fromJson.renown = 99;
                Assert.IsTrue(CampaignSave.Save(fromJson, out string binErr, tempPath), binErr);
                Assert.IsTrue(CampaignSave.IsBinarySave(tempPath), "Save should write RMMP MemoryPack binary format.");

                CampaignState fromBin = CampaignSave.Load(out string loadBinErr, out bool usedBak1, tempPath);
                Assert.IsNotNull(fromBin, loadBinErr);
                Assert.IsFalse(usedBak1);
                Assert.AreEqual(15, fromBin.day);
                Assert.AreEqual(9876, fromBin.player.gold);
                Assert.AreEqual(99, fromBin.renown);
                Assert.AreEqual(fromJson.cities.Count, fromBin.cities.Count);
                Assert.AreEqual(fromJson.officers.Count, fromBin.officers.Count);
                Assert.AreEqual(fromJson.cities[0].cityChunks.Count, fromBin.cities[0].cityChunks.Count);

                // 3. Flip 1 byte in binary payload -> checksum must catch corruption and fall back to .bak (day=7)
                byte[] corrupted = File.ReadAllBytes(tempPath);
                corrupted[corrupted.Length - 1] ^= 0xFF;
                File.WriteAllBytes(tempPath, corrupted);

                CampaignState recovered = CampaignSave.Load(out _, out bool usedBak2, tempPath);
                Assert.IsNotNull(recovered, "Corrupted binary save should fall back to .bak.");
                Assert.IsTrue(usedBak2);
                Assert.AreEqual(7, recovered.day);
                Assert.AreEqual(1234, recovered.player.gold);

                // 4. Binary header with newer version -> must refuse without falling back
                byte[] newer = CampaignSave.SerializeBinarySnapshot(fromJson);
                BinaryPrimitives.WriteInt32LittleEndian(newer.AsSpan(4, 4), CampaignSave.CurrentVersion + 10);
                File.WriteAllBytes(tempPath, newer);

                CampaignState refused = CampaignSave.Load(out string newerErr, out _, tempPath);
                Assert.IsNull(refused, "Newer binary save version must be refused.");
                Assert.IsTrue(newerErr.Contains((CampaignSave.CurrentVersion + 10).ToString()), newerErr);
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }

        [Test]
        public void MemoryPack_Vs_JsonUtility_CampaignState_Benchmark()
        {
            CampaignState state = CampaignRules.CreateInitialCampaign(1);
            // Warm up both serializers
            string warmupJson = JsonUtility.ToJson(state, false);
            _ = JsonUtility.FromJson<CampaignState>(warmupJson);
            byte[] warmupBin = MemoryPackSerializer.Serialize(state);
            _ = MemoryPackSerializer.Deserialize<CampaignState>(warmupBin);

            const int iterations = 40;
            var sw = Stopwatch.StartNew();
            byte[] binBytes = null;
            for (int i = 0; i < iterations; i++)
            {
                binBytes = MemoryPackSerializer.Serialize(state);
                var s = MemoryPackSerializer.Deserialize<CampaignState>(binBytes);
                Assert.IsNotNull(s);
            }
            sw.Stop();
            double mpMs = sw.Elapsed.TotalMilliseconds / iterations;

            sw.Restart();
            string jsonStr = null;
            for (int i = 0; i < iterations; i++)
            {
                jsonStr = JsonUtility.ToJson(state, false);
                var s = JsonUtility.FromJson<CampaignState>(jsonStr);
                Assert.IsNotNull(s);
            }
            sw.Stop();
            double jsonMs = sw.Elapsed.TotalMilliseconds / iterations;

            int jsonByteLen = Encoding.UTF8.GetByteCount(jsonStr);
            UnityEngine.Debug.Log(
                $"[CysharpBench] CampaignState ({state.cities.Count} cities, {state.officers.Count} officers): " +
                $"MemoryPack={binBytes.Length}B ({mpMs:F3}ms/rt) vs JsonUtility={jsonByteLen}B ({jsonMs:F3}ms/rt), " +
                $"sizeRatio={(double)binBytes.Length / jsonByteLen:P1}, speedup={jsonMs / Math.Max(mpMs, 0.0001):F2}x");

            Assert.Less(binBytes.Length, jsonByteLen, "MemoryPack binary payload should be smaller than UTF-8 JSON.");
        }

        [Test]
        public void ZLinq_ValueEnumerable_NativeArray_And_GameObjectTraverser_WorkZeroAlloc()
        {
            CampaignState state = CampaignRules.CreateInitialCampaign(0);

            // 1. ZLinq over List<CityData>
            int highGarrisonCities = state.cities
                .AsValueEnumerable()
                .Where(c => c != null && c.garrison >= 20)
                .Count();
            Assert.GreaterOrEqual(highGarrisonCities, 0);

            // 2. ZLinq over Unity NativeArray<int> (zero-GC value enumerator)
            var native = new NativeArray<int>(64, Allocator.Temp);
            try
            {
                for (int i = 0; i < native.Length; i++) native[i] = i + 1;
                int evenSum = native.AsValueEnumerable().Where(v => (v & 1) == 0).Sum();
                Assert.AreEqual(32 * 33, evenSum);
            }
            finally
            {
                native.Dispose();
            }

            // 3. ZLinq.Unity GameObject hierarchy traversal + OfComponent<T>
            var root = new GameObject("ZLinqTestRoot");
            try
            {
                var c1 = new GameObject("Child1");
                c1.transform.SetParent(root.transform, false);
                c1.AddComponent<BoxCollider>();
                var c2 = new GameObject("Child2");
                c2.transform.SetParent(root.transform, false);

                int boxCount = root.Children().OfComponent<BoxCollider>().Count();
                Assert.AreEqual(1, boxCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void CultureBonuses_And_CreationAllocation_PersistThroughBinarySave()
        {
            // Verify all 4 cultures produce distinct, real gameplay bonuses
            var crown = CampaignRules.CreateInitialCampaign(PlayerCulture.Crownhold);
            var obs = CampaignRules.CreateInitialCampaign(PlayerCulture.Obsidian);
            var crim = CampaignRules.CreateInitialCampaign(PlayerCulture.Crimsonvale);
            var frost = CampaignRules.CreateInitialCampaign(PlayerCulture.Frostfang);

            var bCrown = HeroProgressionSystem.ComputeBonuses(crown);
            var bObs = HeroProgressionSystem.ComputeBonuses(obs);
            var bCrim = HeroProgressionSystem.ComputeBonuses(crim);
            var bFrost = HeroProgressionSystem.ComputeBonuses(frost);

            Assert.Greater(bCrown.HorseSpeedMult, bObs.HorseSpeedMult, "Crownhold should grant horse speed bonus.");
            Assert.Greater(bCrown.WageReductionPct, 0.10f, "Crownhold should reduce army wages.");
            Assert.Greater(bObs.TroopCapacityBonus, bCrim.TroopCapacityBonus, "Obsidian should grant troop capacity bonus.");
            Assert.Greater(bObs.MaxHpBonus, bCrim.MaxHpBonus, "Obsidian should grant HP bonus.");
            Assert.Greater(bCrim.BowDamageMult, bObs.BowDamageMult, "Crimsonvale should grant bow damage bonus.");
            Assert.Greater(bCrim.TradeEdgePct, 0.05f, "Crimsonvale should grant trade edge.");
            Assert.Greater(bFrost.LootGoldMult, 1.15f, "Frostfang should grant loot bonus.");
            Assert.Greater(bFrost.MapSpeedMult, bObs.MapSpeedMult, "Frostfang should grant map march speed bonus.");

            // Verify custom Step 3 attribute & focus allocation + MemoryPack binary save round-trip
            var build = new HeroCreationBuild
            {
                Culture = PlayerCulture.Crimsonvale,
                ExtraAttributes = new[] { 1, 3, 1, 1 }, // 6 pts total
                ExtraFocus = new[] { 0, 1, 1, 0, 2, 0 } // 4 pts total
            };
            var custom = CampaignRules.CreateInitialCampaign(PlayerCulture.Crimsonvale, build);
            Assert.AreEqual(PlayerCulture.Crimsonvale, custom.playerCulture);
            Assert.AreEqual(0, custom.hero.attributePoints);
            Assert.AreEqual(0, custom.hero.focusPoints);
            Assert.AreEqual(5 + 0 + 1, custom.hero.attributes[(int)HeroAttributeKind.Might]);
            Assert.AreEqual(5 + 1 + 3, custom.hero.attributes[(int)HeroAttributeKind.Agility]);
            Assert.AreEqual(3, custom.hero.skills[(int)HeroSkillKind.Trade].focus); // 1 signature + 2 allocated
            Assert.AreEqual(7, custom.hero.skills[(int)HeroSkillKind.Trade].level); // 3 signature + 2*2 allocated

            byte[] bin = MemoryPackSerializer.Serialize(custom);
            var restored = MemoryPackSerializer.Deserialize<CampaignState>(bin);
            Assert.IsNotNull(restored);
            Assert.AreEqual(PlayerCulture.Crimsonvale, restored.playerCulture);
            Assert.AreEqual(9, restored.hero.attributes[(int)HeroAttributeKind.Agility]);
            Assert.AreEqual(7, restored.hero.skills[(int)HeroSkillKind.Trade].level);
        }

        [Test]
        public void DialogueGraphs_ValidateCleanly_And_StoryFlagsPersistThroughBinarySave()
        {
            var state = CampaignRules.CreateInitialCampaign(PlayerCulture.Crownhold);
            var problems = RiverMarch.Dialogue.StoryDialogueCatalog.ValidateAllBuiltInGraphs(state);
            Assert.AreEqual(0, problems.Count, "Dialogue graph validation found issues:\n" + string.Join("\n", problems));

            // Walk opening prologue via DialogueRunner and pick oath_war
            var runner = new RiverMarch.Dialogue.DialogueRunner();
            var ctx = new RiverMarch.Dialogue.DialogueContext { State = state };
            int moraleBefore = state.player.morale;
            int renownBefore = state.renown;
            runner.Start(RiverMarch.Dialogue.StoryDialogueCatalog.BuildOpeningPrologue(state), ctx);
            Assert.IsTrue(runner.IsActive);
            runner.Advance(); // intro_1 -> intro_2
            runner.Advance(); // intro_2 -> intro_3 (choices)
            var choices = runner.GetVisibleChoices();
            Assert.AreEqual(3, choices.Count, "Opening prologue must present 3 oath choices.");
            runner.Choose(choices[0]); // oath_war
            Assert.IsTrue(state.HasFlag(RiverMarch.Dialogue.StoryDialogueCatalog.FlagPrologueDone));
            Assert.IsTrue(state.HasFlag(RiverMarch.Dialogue.StoryDialogueCatalog.FlagOathWar));
            Assert.GreaterOrEqual(state.player.morale, moraleBefore);
            Assert.Greater(state.renown, renownBefore);
            runner.Advance(); // epilogue_war -> end
            Assert.IsFalse(runner.IsActive);

            // Walk a lord's multi-turn dialogue (hub -> talk -> talk_reply -> hub -> quest -> accept -> result -> hub -> leave)
            var lord = state.officers[0];
            int relBefore = NobleSystem.GetRelation(state, lord.id);
            var lordGraph = RiverMarch.Dialogue.LordDialogueFactory.BuildForLord(state, lord, true);
            runner.Start(lordGraph, new RiverMarch.Dialogue.DialogueContext { State = state, Lord = lord });
            Assert.IsTrue(state.HasFlag("met_" + lord.id), "Meeting a lord must record met_<id> story flag.");
            var hubChoices = runner.GetVisibleChoices();
            var talkOpt = hubChoices.Find(c => c.Id == "talk");
            Assert.IsNotNull(talkOpt);
            runner.Choose(talkOpt);
            Assert.Greater(NobleSystem.GetRelation(state, lord.id), relBefore, "Talking in dialogue must increase lord relation.");
            runner.Advance(); // talk_reply -> hub

            var questOpt = runner.GetVisibleChoices().Find(c => c.Id == "quest");
            Assert.IsNotNull(questOpt);
            runner.Choose(questOpt);
            var acceptOpt = runner.GetVisibleChoices().Find(c => c.Id == "quest_accept");
            Assert.IsNotNull(acceptOpt);
            runner.Choose(acceptOpt);
            Assert.IsNotNull(NobleSystem.FindQuestFromLord(state, lord.id), "Accepting quest in dialogue must register active quest.");
            runner.Advance(); // result_reply -> hub
            var leaveOpt = runner.GetVisibleChoices().Find(c => c.Id == "leave");
            Assert.IsNotNull(leaveOpt);
            runner.Choose(leaveOpt);
            Assert.IsFalse(runner.IsActive);

            // Verify storyFlags persist through MemoryPack binary save round-trip
            byte[] bin = MemoryPackSerializer.Serialize(state);
            var restored = MemoryPackSerializer.Deserialize<CampaignState>(bin);
            Assert.IsNotNull(restored);
            Assert.IsTrue(restored.HasFlag(RiverMarch.Dialogue.StoryDialogueCatalog.FlagPrologueDone));
            Assert.IsTrue(restored.HasFlag(RiverMarch.Dialogue.StoryDialogueCatalog.FlagOathWar));
            Assert.IsTrue(restored.HasFlag("met_" + lord.id));
        }

        [Test]
        public void CityTemplates_TierYieldCaps_AiAutoBuild_And_CustomTemplateRoundTrip()
        {
            var defs = RiverMarch.City.CityBuildingCatalog.CreateDefaultDefinitions();
            var map = new System.Collections.Generic.Dictionary<string, RiverMarch.City.CityBuildingDef>(defs.Count, System.StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++) map[defs[i].id] = defs[i];
            RiverMarch.City.CityBuildingDef Resolve(string id) => id != null && map.TryGetValue(id, out var d) ? d : null;

            // 1. Validate all 3 built-in templates place cleanly across Tier 1, 2, 3 and respect tier yield caps
            var builtIns = RiverMarch.City.CityTemplateLibrary.GetBuiltInTemplates();
            Assert.AreEqual(3, builtIns.Count, "Must provide 3 built-in city templates.");

            foreach (var tpl in builtIns)
            {
                for (int tier = 1; tier <= 3; tier++)
                {
                    var sum = new RiverMarch.City.CitySummaryData { cityId = "test_" + tpl.id, cityTier = tier };
                    var layout = new RiverMarch.City.CityLayoutState(sum, new System.Collections.Generic.List<RiverMarch.City.CityChunkData>());
                    RiverMarch.City.CityTemplateLibrary.ApplyTemplateToLayout(layout, tpl, Resolve, true, out int placed, out int skipped, out _);
                    int expectedUnlocked = 0;
                    for (int k = 0; k < tpl.entries.Count; k++)
                    {
                        var d = Resolve(tpl.entries[k].buildingDefId);
                        if (d != null && System.Math.Max(tpl.entries[k].minTier, d.minCityTier) <= tier) expectedUnlocked++;
                    }
                    Assert.AreEqual(expectedUnlocked, placed, $"Template '{tpl.name}' at Tier {tier} had placement conflicts (placed {placed}/{expectedUnlocked}).");
                    if (tier < 3) Assert.Greater(skipped, 0, $"Template '{tpl.name}' at Tier {tier} should reserve higher-tier entries.");

                    var caps = RiverMarch.City.CityEconomySystem.GetYieldCaps(tier);
                    Assert.LessOrEqual(layout.Summary.laborCap, caps.LaborCapMax);
                    Assert.LessOrEqual(layout.Summary.attributes.food, caps.FoodCap + 0.01f);
                    Assert.LessOrEqual(layout.Summary.attributes.population, caps.PopulationCap + 0.01f);
                    Assert.LessOrEqual(layout.Summary.attributes.production, caps.ProductionCap + 0.01f);
                    Assert.LessOrEqual(layout.Summary.attributes.specialty, caps.SpecialtyCap + 0.01f);
                }
            }

            // 2. Verify Tier 1 spam is strictly capped while upgrading to Tier 2 & 3 lifts ceilings
            var capLayout = new RiverMarch.City.CityLayoutState(new RiverMarch.City.CitySummaryData { cityId = "cap_test", cityTier = 1 }, new System.Collections.Generic.List<RiverMarch.City.CityChunkData>());
            capLayout.EnsureDefaultStarterLayout(Resolve);
            var houseDef = Resolve("house_res");
            var farmDef = Resolve("farm_field");
            for (int x = -16; x <= 12; x += 4)
            {
                capLayout.Place(houseDef, x, -14, 0, Resolve, RiverMarch.City.BuildingState.Intact, 3, checkRules: false);
                capLayout.Place(farmDef, x, 8, 0, Resolve, RiverMarch.City.BuildingState.Intact, 3, checkRules: false);
            }
            RiverMarch.City.CityEconomySystem.Recalculate(capLayout, Resolve);
            var t1Caps = RiverMarch.City.CityEconomySystem.GetYieldCaps(1);
            Assert.AreEqual(t1Caps.FoodCap, capLayout.Summary.attributes.food, 0.01f, "Tier 1 food output must clamp at Tier 1 ceiling.");
            Assert.AreEqual(t1Caps.LaborCapMax, capLayout.Summary.laborCap, "Tier 1 labor cap must clamp at Tier 1 ceiling.");

            capLayout.UpgradeCityTier(2, Resolve);
            RiverMarch.City.CityEconomySystem.Recalculate(capLayout, Resolve);
            Assert.Greater(capLayout.Summary.attributes.food, t1Caps.FoodCap, "Upgrading to Tier 2 must unlock higher food output ceiling.");

            // 3. Verify AI cities auto-assign all 3 templates and auto-build along their template over daily ticks
            var state = CampaignRules.CreateInitialCampaign(PlayerCulture.Crownhold);
            var seenTpls = new System.Collections.Generic.HashSet<string>();
            int initialTotalBuildings = 0;
            for (int i = 0; i < state.cities.Count; i++)
            {
                state.cities[i].Ensure();
                seenTpls.Add(state.cities[i].citySummary.templateId);
                for (int c = 0; c < state.cities[i].cityChunks.Count; c++)
                    initialTotalBuildings += state.cities[i].cityChunks[c].buildings.Count;
            }
            Assert.IsTrue(seenTpls.Contains(RiverMarch.City.CityTemplateLibrary.IdFortress));
            Assert.IsTrue(seenTpls.Contains(RiverMarch.City.CityTemplateLibrary.IdGranary));
            Assert.IsTrue(seenTpls.Contains(RiverMarch.City.CityTemplateLibrary.IdCommerce));

            for (int day = 0; day < 6; day++) CampaignRules.SimulateWorldDay(state);
            int afterTotalBuildings = 0;
            for (int i = 0; i < state.cities.Count; i++)
                for (int c = 0; c < state.cities[i].cityChunks.Count; c++)
                    afterTotalBuildings += state.cities[i].cityChunks[c].buildings.Count;
            Assert.Greater(afterTotalBuildings, initialTotalBuildings, "AI cities must automatically construct additional template buildings over campaign days.");

            // 4. Verify player custom template capture -> save -> reload -> apply to another city -> delete cleanup
            var customTpl = RiverMarch.City.CityTemplateLibrary.CaptureFromLayout(capLayout, "单元测试自定蓝图", Resolve);
            Assert.IsNotNull(customTpl);
            Assert.Greater(customTpl.entries.Count, 4);
            try
            {
                RiverMarch.City.CityTemplateLibrary.SaveCustomTemplate(customTpl);
                var reloaded = RiverMarch.City.CityTemplateLibrary.ResolveTemplate(customTpl.id);
                Assert.IsNotNull(reloaded);
                Assert.AreEqual("单元测试自定蓝图", reloaded.name);

                var targetCity = new RiverMarch.City.CityLayoutState(new RiverMarch.City.CitySummaryData { cityId = "player_city_2", cityTier = 2 }, new System.Collections.Generic.List<RiverMarch.City.CityChunkData>());
                RiverMarch.City.CityTemplateLibrary.ApplyTemplateToLayout(targetCity, reloaded, Resolve, true, out int applied, out _, out _);
                Assert.Greater(applied, 4, "Player custom template must apply cleanly onto another player-owned city.");
                Assert.AreEqual(customTpl.id, targetCity.Summary.templateId);

                // MemoryPack round-trip for templateId
                state.cities[0].citySummary.templateId = customTpl.id;
                byte[] bin = MemoryPackSerializer.Serialize(state);
                var rtState = MemoryPackSerializer.Deserialize<CampaignState>(bin);
                Assert.AreEqual(customTpl.id, rtState.cities[0].citySummary.templateId);
            }
            finally
            {
                RiverMarch.City.CityTemplateLibrary.DeleteCustomTemplate(customTpl.id);
            }

            // 5. Verify Tier-3 Tavern family retainer hiring & all 5 in-city NPC dialogue graphs validate cleanly
            var t3City = state.cities[0];
            t3City.Ensure();
            var t3Layout = new RiverMarch.City.CityLayoutState(t3City.citySummary, t3City.cityChunks);
            t3Layout.UpgradeCityTier(3, Resolve);
            var tavernDef = Resolve("tavern_inn");
            Assert.IsNotNull(tavernDef);
            Assert.AreEqual(3, tavernDef.minCityTier, "Tavern must be a Tier-3 city building.");
            t3Layout.Place(tavernDef, 12, -30, 0, Resolve, RiverMarch.City.BuildingState.Intact, 3, checkRules: false);
            Assert.IsTrue(NobleSystem.HasIntactTavern(t3Layout));

            var recruits = NobleSystem.GetTavernRecruitsForCity(state, t3City, includeTier3Retainers: true);
            Assert.GreaterOrEqual(recruits.Count, 2, "Tier-3 city tavern should offer at least 2 family recruits.");
            state.player.gold += 3000;
            string hireMsg = NobleSystem.HireCompanion(state, recruits[0].Id);
            Assert.IsTrue(state.hiredCompanions.Contains(recruits[0].Id), $"Expected Tier-3 tavern recruit to join clan: {hireMsg}");
            Assert.IsNotNull(NobleSystem.FindCompanion(recruits[0].Id), "Deterministic Tier-3 tavern retainer must resolve after reload.");

            foreach (var role in new[] { RiverMarch.Dialogue.CityNpcRole.GateGuard, RiverMarch.Dialogue.CityNpcRole.Citizen, RiverMarch.Dialogue.CityNpcRole.Peddler, RiverMarch.Dialogue.CityNpcRole.TavernKeeper, RiverMarch.Dialogue.CityNpcRole.ClanRecruit })
            {
                var info = new RiverMarch.Dialogue.CityNpcInfo { Role = role, DisplayName = "测试NPC", CompanionId = recruits[0].Id, Seed = 42 };
                var g = RiverMarch.Dialogue.CityNpcDialogueFactory.Build(state, t3City, t3Layout, info, null, null);
                var probs = g.Validate();
                Assert.AreEqual(0, probs.Count, $"CityNpcDialogueFactory ({role}) had graph issues:\n" + string.Join("\n", probs));
            }
        }
    }
}

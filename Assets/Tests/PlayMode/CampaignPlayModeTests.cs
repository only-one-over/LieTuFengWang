using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RiverMarch.Audio;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using RiverMarch.Title;
using RiverMarch.Town;
using RiverMarch.WorldMap;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RiverMarch.Tests
{
    public sealed class CampaignPlayModeTests
    {
        private readonly List<string> _errors = new();

        [SetUp]
        public void SetUp()
        {
            _errors.Clear();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            CampaignRuntime rt = CampaignRuntime.FindExisting();
            if (rt != null)
            {
                rt.ClearPendingBattle();
                Object.DestroyImmediate(rt.gameObject);
            }
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                _errors.Add($"[{type}] {condition}\n{stackTrace}");
        }

        [Test]
        public void CampaignSave_RoundTrip_BackupFallback_And_NewerVersionRefused()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"rivermarch_test_{System.Guid.NewGuid():N}.json");
            try
            {
                CampaignState first = CampaignRules.CreateInitialCampaign(0);
                first.day = 4;
                first.player.gold = 777;
                first.renown = 9;
                Assert.IsTrue(CampaignSave.Save(first, out string err1, tempPath), err1);

                CampaignState second = CampaignRules.CreateInitialCampaign(1);
                second.day = 12;
                second.player.gold = 1234;
                Assert.IsTrue(CampaignSave.Save(second, out string err2, tempPath), err2);

                CampaignState loaded = CampaignSave.Load(out _, out bool usedBak, tempPath);
                Assert.IsNotNull(loaded);
                Assert.IsFalse(usedBak);
                Assert.AreEqual(12, loaded.day);
                Assert.AreEqual(1234, loaded.player.gold);

                // Truncate primary save to simulate crash mid-write -> must fall back to .bak (first save)
                File.WriteAllText(tempPath, "{\"version\": 1, \"day\":");
                CampaignState recovered = CampaignSave.Load(out _, out bool usedBak2, tempPath);
                Assert.IsNotNull(recovered, "Corrupted primary save should fall back to .bak.");
                Assert.IsTrue(usedBak2);
                Assert.AreEqual(4, recovered.day);
                Assert.AreEqual(777, recovered.player.gold);

                // Newer version save -> must refuse rather than half-load
                File.WriteAllText(tempPath, "{\"version\": 999, \"day\": 50}");
                CampaignState refused = CampaignSave.Load(out string newerErr, out _, tempPath);
                Assert.IsNull(refused, "Newer save version must be refused.");
                Assert.IsTrue(newerErr.Contains("999"));
            }
            finally
            {
                CampaignSave.Delete(tempPath);
            }
        }

        [Test]
        public void CampaignRules_Trade_Shipments_Building_And_Promotion()
        {
            CampaignState c = CampaignRules.CreateInitialCampaign(0);
            Assert.AreEqual(12, c.cities.Count);
            Assert.AreEqual(6, c.officers.Count);
            Assert.AreEqual(3, c.enemies.Count);

            CityData jiangling = c.cities.Find(t => t.id == "jiangling");
            CityData xuchang = c.cities.Find(t => t.id == "xuchang");
            Assert.IsNotNull(jiangling);
            Assert.IsNotNull(xuchang);

            // Trade tea low at Jiangling, sell higher at Xuchang
            int goldBefore = c.player.gold;
            string buyMsg = CampaignRules.ExecuteTrade(c, jiangling, GoodKind.Tea, true, 5);
            Assert.IsTrue(buyMsg.Contains("买入"), buyMsg);
            Assert.AreEqual(5, c.cargo[GoodKind.Tea]);
            string sellMsg = CampaignRules.ExecuteTrade(c, xuchang, GoodKind.Tea, false, 5);
            Assert.IsTrue(sellMsg.Contains("卖出"), sellMsg);
            Assert.AreEqual(0, c.cargo[GoodKind.Tea]);
            Assert.Greater(c.player.gold, goldBefore - 100);

            // Build Farm + adjacent Mill + neighborhood & verify adjacency bonus
            c.player.gold = 2000;
            Assert.IsTrue(CampaignRules.StartBuild(c, jiangling, BuildingKind.Farm, 0).Contains("开工"));
            CampaignRules.AdvanceDay(c, false);
            Assert.AreEqual(1, CampaignRules.BuildingLevel(jiangling, BuildingKind.Farm));
            Assert.IsTrue(CampaignRules.StartBuild(c, jiangling, BuildingKind.Mill, 1).Contains("开工"));
            CampaignRules.AdvanceDay(c, false);
            CampaignRules.AdvanceDay(c, false);
            Assert.AreEqual(1, CampaignRules.BuildingLevel(jiangling, BuildingKind.Mill));
            Assert.IsTrue(CampaignRules.AreBuildingsAdjacent(jiangling, BuildingKind.Farm, BuildingKind.Mill));
            Assert.AreEqual(9, CampaignRules.FoodDaily(jiangling), "Lv1 Farm (6) + adjacent Mill (+3) = 9.");

            // Promotion
            int infBefore = c.player.troops[TroopKind.Infantry];
            c.training = 10;
            string promoMsg = CampaignRules.Promote(c, CampaignCatalog.Promotions[0]);
            Assert.IsTrue(promoMsg.Contains("晋升"), promoMsg);
            Assert.AreEqual(infBefore - 1, c.player.troops[TroopKind.Infantry]);
            Assert.AreEqual(1, c.player.troops[TroopKind.Guard]);

            // Battle settlement
            EnemyParty yellow = c.enemies[0];
            int renownBefore = c.renown;
            CampaignRules.SettleBattle(c, yellow, BattleResultKind.Victory, c.player.troops.Clone(), new Roster());
            Assert.AreEqual(1, c.victories);
            Assert.AreEqual(renownBefore + 3, c.renown);
            Assert.AreEqual(2, c.enemies.Count);
        }

        [UnityTest]
        public IEnumerator CampaignFlow_Title_WorldMap_Battle_And_Return()
        {
            // Backup any pre-existing user save temporarily
            string savePath = CampaignSave.DefaultPath;
            byte[] backupBytes = File.Exists(savePath) ? File.ReadAllBytes(savePath) : null;
            byte[] backupBak = File.Exists(savePath + ".bak") ? File.ReadAllBytes(savePath + ".bak") : null;
            try
            {
                AsyncOperation tLoad = SceneManager.LoadSceneAsync(CampaignRuntime.TitleSceneName, LoadSceneMode.Single);
                Assert.IsNotNull(tLoad, "RiverMarchTitle must be in Build Settings.");
                while (!tLoad.isDone) yield return null;
                yield return null;

                var title = Object.FindAnyObjectByType<TitleScreenController>();
                Assert.IsNotNull(title, "TitleScreenController missing.");
                Assert.IsNotNull(title.TitleCanvas, "TitleCanvas should be built on Start.");

                CampaignRuntime rt = CampaignRuntime.Ensure();
                rt.StartNewCampaign(1); // Shen Heng: 10 inf, 3 cav, 3 arc = 16 total
                yield return null;
                yield return null;

                var wm = Object.FindAnyObjectByType<WorldMapController>();
                Assert.IsNotNull(wm, "WorldMapController missing after StartNewCampaign.");
                Assert.AreEqual(12, wm.State.cities.Count);
                Assert.AreEqual(16, wm.State.player.troops.Total);

                // Launch a campaign battle against yellow turbans
                EnemyParty yellow = wm.State.enemies[0];
                BattleLaunchRequest req = CampaignRules.BuildBattleRequest(wm.State, yellow, BattleModeKind.CampaignField, BattleFieldKind.Bridge, FactionId.Bandit);
                rt.LaunchBattle(req);
                yield return null;
                yield return null;

                var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
                Assert.IsNotNull(slice, "BattleVerticalSlice missing during campaign battle.");
                Assert.AreEqual(1, slice.Hero.ActiveGeneralIndex, "Shen Heng (index 1) should be active.");

                int allyCount = 0;
                for (int i = 0; i < slice.AllSoldiers.Count; i++)
                    if (slice.AllSoldiers[i] != null && slice.AllSoldiers[i].IsAlly) allyCount++;
                Assert.AreEqual(16, allyCount, "Campaign battle must spawn exact 16 allied soldiers.");

                // Settle victory & return to WorldMap
                rt.CompleteBattle(BattleResultKind.Victory, rt.State.player.troops.Clone(), new Roster(), 4);
                yield return null;
                yield return null;

                var wmAfter = Object.FindAnyObjectByType<WorldMapController>();
                Assert.IsNotNull(wmAfter, "Should return to WorldMap after CompleteBattle.");
                Assert.AreEqual(1, rt.State.victories, "Victory count should increment.");
                Assert.IsTrue(wmAfter.IsModalOpen, "Battle report modal should open automatically on return.");

                Assert.IsEmpty(_errors, "Errors during campaign flow:\n" + string.Join("\n---\n", _errors));
            }
            finally
            {
                CampaignSave.Delete(savePath);
                if (backupBytes != null) File.WriteAllBytes(savePath, backupBytes);
                if (backupBak != null) File.WriteAllBytes(savePath + ".bak", backupBak);
            }
        }

        [Test]
        public void FormationMath_DragLeftRightFacesNorth_And_ReversingFlips()
        {
            FormationPlacement lr = FormationMath.FromDrag(new Vector3(-10f, 0f, 0f), new Vector3(10f, 0f, 0f), Quaternion.identity);
            Assert.IsTrue(lr.HasCustomFacing);
            Assert.AreEqual(20f, lr.Width, 0.01f);
            Assert.Greater((lr.Facing * Vector3.forward).z, 0.99f, "Left-to-right drag should face +Z (north).");

            FormationPlacement rl = FormationMath.FromDrag(new Vector3(10f, 0f, 0f), new Vector3(-10f, 0f, 0f), Quaternion.identity);
            Assert.Less((rl.Facing * Vector3.forward).z, -0.99f, "Right-to-left drag should flip facing to -Z.");

            var local = new List<Vector2>();
            FormationMath.ComputeLocalOffsets(25, FormationShape.Wedge, 0f, local);
            Assert.AreEqual(25, local.Count);
            Assert.AreEqual(0f, local[0].x, 0.01f, "Wedge apex should be centered.");
        }

        [UnityTest]
        public IEnumerator Phase2_Siege_Overview_And_OpenField_Verify()
        {
            CampaignRuntime rt = CampaignRuntime.Ensure();
            CampaignState st = CampaignRules.CreateInitialCampaign(0);
            BattleLaunchRequest hulao = CampaignRules.BuildHulaoRequest(st);
            rt.LaunchBattle(hulao);
            yield return null;
            yield return null;

            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            Assert.IsNotNull(slice.ActiveSiege, "SiegeController should be active in Hulao Pass.");
            Assert.IsFalse(slice.ActiveSiege.IsBreached);
            Assert.IsFalse(slice.ActiveSiege.CanDeployAt(new Vector3(0f, 0f, 18f)), "Locked inner keep cannot be deployed into before breach.");
            Assert.IsTrue(slice.ActiveSiege.CanDeployAt(new Vector3(0f, 0f, -18f)), "Outer approach should allow deployment.");

            // Capture siege front view approaching the upgraded gatehouse & outer camps
            yield return null;
            SaveCamShot(Camera.main, slice.Hud.HudCanvas, "verify_playmode_siege.png");

            // Test tactical overview slow-motion & capture overview screenshot
            slice.Tactical.ToggleOverview();
            Assert.IsTrue(slice.Tactical.IsOverviewActive);
            Assert.AreEqual(0.30f, Time.timeScale, 0.02f, "Overview must slow combat to 30%.");
            yield return null;
            SaveCamShot(Camera.main, slice.Hud.HudCanvas, "verify_playmode_overview.png");
            slice.Tactical.ToggleOverview();
            Assert.AreEqual(1.0f, Time.timeScale, 0.02f, "Exiting overview must restore normal Time.timeScale.");

            // Test branch-scoped formation command
            slice.Tactical.SelectGroup(CommandGroup.Infantry);
            slice.Tactical.SetFormation(FormationShape.Wedge);
            Assert.AreEqual(FormationShape.Wedge, slice.Tactical.SelectedShape);

            // Simulate hero standing in West camp alone to verify capture -> breach -> gate lift
            var dummyEmpty = new List<RiverMarch.Combat.BattleSoldier>();
            slice.Hero.ResetForBattle(new Vector3(-18f, 0f, -13f), resetKills: false);
            for (int i = 0; i < 45 && !slice.ActiveSiege.IsOpen; i++)
            {
                slice.ActiveSiege.Step(dummyEmpty, slice.Hero, 0.25f);
            }
            Assert.IsTrue(slice.ActiveSiege.IsBreached, "West camp should breach after sustained hero capture.");
            Assert.IsTrue(slice.ActiveSiege.IsOpen, "Portcullis should lift open after breach.");
            Assert.IsTrue(slice.ActiveSiege.CanDeployAt(new Vector3(0f, 0f, 18f)), "Inner keep should allow deployment once open.");

            // Switch to Plain (长风原) 1280x1280 large muster (verify 400+ crowd + GPU BAT)
            BattleLaunchRequest muster = CampaignRules.BuildMusterRequest(st, BattleFieldKind.Plain, 240);
            rt.LaunchBattle(muster);
            yield return null;
            yield return null;

            var plainSlice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.AreEqual(BattleFieldKind.Plain, BattleTerrainHeight.ActiveField);
            Assert.AreEqual(1280f, BattleTerrainHeight.ActiveWorldSize, 0.1f);
            plainSlice.Crowd.PrepareBatches();
            Assert.GreaterOrEqual(plainSlice.AllSoldiers.Count, 240, "Large muster should spawn scaled large crowd.");
            Assert.Greater(plainSlice.Crowd.BatCount, 120, "Majority of large muster should render via GPU BAT.");
            Debug.Log($"[PlayModeVerify] Plain muster: total={plainSlice.AllSoldiers.Count}, skinned={plainSlice.Crowd.SkinnedCount}, bat={plainSlice.Crowd.BatCount}");
            SaveCamShot(Camera.main, plainSlice.Hud.HudCanvas, "verify_playmode_plain.png");

            Assert.IsEmpty(_errors, "Errors during Phase 2 test:\n" + string.Join("\n---\n", _errors));
        }

        [Test]
        public void MountKinematics_ChargeContact_And_BracedCounter()
        {
            var m = new MountKinematics { Yaw = 0f, Speed = 13.5f, Energy = 100f, Stability = 100f };
            // Flanking charge against unbraced archer
            ChargeImpactResult hit = MountKinematics.ResolveChargeContact(
                m, false, false, false, false, 0,
                Vector3.zero, m.Velocity, new Vector3(0f, 0f, 1.5f), Vector3.zero, Vector3.right, ArmorTier.Cloth);
            Assert.IsTrue(hit.Hit);
            Assert.Greater(hit.Damage, 15f);

            // Frontal charge against braced heavy spear wall stops the horse
            m.Speed = 14f; m.ChargeCooldown = 0f; m.BlockedTimer = 0f;
            ChargeImpactResult braced = MountKinematics.ResolveChargeContact(
                m, false, false, true, true, 3,
                Vector3.zero, m.Velocity, new Vector3(0f, 0f, 1.5f), Vector3.zero, Vector3.back, ArmorTier.Armor);
            Assert.IsTrue(braced.Hit);
            Assert.IsTrue(braced.Stopped, "Frontal charge into braced spear wall should halt cavalry.");
        }

        [UnityTest]
        public IEnumerator Phase3_Cavalry_And_Phase4_TownStreet_Verify()
        {
            CampaignRuntime rt = CampaignRuntime.Ensure();
            string savePath = CampaignSave.DefaultPath;
            byte[] backupBytes = File.Exists(savePath) ? File.ReadAllBytes(savePath) : null;
            byte[] backupBak = File.Exists(savePath + ".bak") ? File.ReadAllBytes(savePath + ".bak") : null;
            try
            {
            CampaignState st = CampaignRules.CreateInitialCampaign(0); // Han Shuo: 8 cavalry
            rt.AttachState(st);
            BattleLaunchRequest req = CampaignRules.BuildBattleRequest(st, st.enemies[1], BattleModeKind.CampaignField, BattleFieldKind.Plain, FactionId.Bandit);
            rt.LaunchBattle(req);
            yield return null;
            yield return null;

            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            int mountedAi = 0;
            for (int i = 0; i < slice.AllSoldiers.Count; i++)
                if (slice.AllSoldiers[i] != null && slice.AllSoldiers[i].IsMounted) mountedAi++;
            Assert.GreaterOrEqual(mountedAi, 6, "Cavalry units should spawn mounted on WarHorse prefabs.");

            // Hero mounts up & dismounts cleanly
            Assert.IsFalse(slice.Hero.IsMounted);
            Assert.IsTrue(slice.Hero.ToggleMount(true), "Hero should mount cleanly on open plain.");
            Assert.IsTrue(slice.Hero.IsMounted);
            yield return null;
            yield return null;
            SaveCamShot(Camera.main, slice.Hud.HudCanvas, "verify_playmode_cavalry.png");

            Assert.IsTrue(slice.Hero.ToggleMount(true), "Stationary hero should dismount cleanly.");
            Assert.IsFalse(slice.Hero.IsMounted);

            // Phase 4: Enter 3D TownStreet scene & exercise festival lanterns + TownPanelController tabs
            CityData luoyang = rt.State.cities.Find(t => t.id == "luoyang");
            luoyang.festival = 2;
            rt.EnterTownStreet("luoyang", TownTab.Market);
            yield return null;
            yield return null;

            var town = Object.FindAnyObjectByType<TownStreetController>();
            Assert.IsNotNull(town, "TownStreetController missing in TownStreet scene.");
            Assert.AreEqual("luoyang", town.ActiveCity.id);
            GameObject lanterns = GameObject.Find("FestivalLanterns");
            Assert.IsNotNull(lanterns);
            Assert.IsTrue(lanterns.activeSelf, "Festival lanterns should glow when city.festival > 0.");

            town.OpenTab(TownTab.Market);
            yield return null;
            SaveCamShot(Camera.main, town.TownCanvas, "verify_playmode_market_ui.png");

            town.OpenTab(TownTab.Build);
            yield return null;
            Assert.IsTrue(town.Panel.IsOpen);
            SaveCamShot(Camera.main, town.TownCanvas, "verify_playmode_town_ui.png");

            town.OpenTab(TownTab.Pack);
            yield return null;
            SaveCamShot(Camera.main, town.TownCanvas, "verify_playmode_pack_ui.png");

            ClickUiButton(town.TownCanvas.gameObject, "兵库");
            yield return null;
            SaveCamShot(Camera.main, town.TownCanvas, "verify_playmode_pack_armory_ui.png");

            town.Panel.Close();
            Assert.IsFalse(town.Panel.IsOpen);
            Assert.IsEmpty(_errors, "Errors during Phase 3/4 test:\n" + string.Join("\n---\n", _errors));
            }
            finally
            {
                CampaignSave.Delete(savePath);
                if (backupBytes != null) File.WriteAllBytes(savePath, backupBytes);
                if (backupBak != null) File.WriteAllBytes(savePath + ".bak", backupBak);
            }
        }

        [UnityTest]
        public IEnumerator AudioSystem_Buses_Persistence_Throttling_And_FourScenes()
        {
            string[] keys = { "RM_Audio_Master", "RM_Audio_Music", "RM_Audio_Ambience", "RM_Audio_Sfx", "RM_Audio_Ui" };
            bool[] hadFloat = new bool[keys.Length];
            float[] oldFloat = new float[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                hadFloat[i] = PlayerPrefs.HasKey(keys[i]);
                oldFloat[i] = PlayerPrefs.GetFloat(keys[i], 0.8f);
            }
            bool hadMuted = PlayerPrefs.HasKey("RM_Audio_Muted");
            int oldMuted = PlayerPrefs.GetInt("RM_Audio_Muted", 0);
            string savePath = CampaignSave.DefaultPath;
            byte[] backupBytes = File.Exists(savePath) ? File.ReadAllBytes(savePath) : null;
            byte[] backupBak = File.Exists(savePath + ".bak") ? File.ReadAllBytes(savePath + ".bak") : null;

            AudioSettingsPanel testPanel = null;
            try
            {
                // 1. Squared slider-to-dB curve sanity
                Assert.AreEqual(0f, GameAudioManager.SliderToLinear(0f), 1e-5f);
                Assert.AreEqual(0.25f, GameAudioManager.SliderToLinear(0.5f), 1e-4f);
                Assert.AreEqual(1f, GameAudioManager.SliderToLinear(1f), 1e-5f);
                Assert.AreEqual(-80f, GameAudioManager.LinearToDb(0f), 1e-4f);
                Assert.AreEqual(0f, GameAudioManager.LinearToDb(1f), 1e-4f);

                // 2. Title scene boots GameAudioManager with all 21 cleaned legacy WAVs & single AudioListener + limiter
                yield return SceneManager.LoadSceneAsync(CampaignRuntime.TitleSceneName, LoadSceneMode.Single);
                yield return null;

                GameAudioManager mgr = GameAudioManager.FindExisting();
                Assert.IsNotNull(mgr, "GameAudioManager should initialize on Title scene.");
                Assert.AreEqual(21, mgr.LegacyClipCount, "All 21 legacy WAVs should be loaded and wired.");
                Assert.AreEqual(BgmCue.Title, mgr.ActiveBgmCue);
                Assert.AreEqual(AmbienceCue.WindPlain, mgr.ActiveAmbienceCue);
                AssertSingleListenerWithLimiter("RiverMarchTitle");

                // 3. Persistence & mute silence
                mgr.ResetDefaults();
                mgr.SetVolume(AudioBus.Music, 0.50f, deferSave: false);
                mgr.SetVolume(AudioBus.Sfx, 0.70f, deferSave: false);
                Assert.AreEqual(0.50f, PlayerPrefs.GetFloat("RM_Audio_Music"), 1e-3f);
                Assert.AreEqual(0.70f, PlayerPrefs.GetFloat("RM_Audio_Sfx"), 1e-3f);
                Assert.IsTrue(mgr.ToggleMute());
                Assert.AreEqual(0f, AudioListener.volume, 1e-4f);
                Assert.IsFalse(mgr.ToggleMute());
                Assert.Greater(AudioListener.volume, 0.5f);

                // 4. Open AudioSettingsPanel on Title and capture screenshot for visual inspection
                var titleCtrl = Object.FindAnyObjectByType<TitleScreenController>();
                Assert.IsNotNull(titleCtrl);
                var safe = titleCtrl.TitleCanvas.transform.Find("SafeArea") as RectTransform;
                testPanel = new AudioSettingsPanel(null, safe);
                testPanel.Open();
                Assert.IsTrue(testPanel.IsOpen);
                yield return null;
                SaveCamShot(Camera.main, titleCtrl.TitleCanvas, "verify_playmode_audio_ui.png");
                testPanel.Close();
                Assert.IsFalse(testPanel.IsOpen);
                testPanel.Dispose();
                testPanel = null;

                // 5. Cooldown throttling & voice pool ceiling under 60-arrow AI burst
                int beforeThr = mgr.ThrottledPlayCount;
                Vector3 nearPos = Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 12f : Vector3.zero;
                for (int i = 0; i < 60; i++) mgr.PlayArrowTwang(nearPos);
                Assert.GreaterOrEqual(mgr.ThrottledPlayCount - beforeThr, 50, "AI arrow burst should be cooldown-throttled.");
                Assert.LessOrEqual(mgr.ActiveSfxVoices, 18, "Active SFX voices must stay within pool cap.");
                mgr.PlayHoofbeat(true, "stone");
                mgr.PlaySurfaceStep("planks");
                mgr.PlayMaterialHit(ArmorTier.Plates, false, false);
                mgr.PlayUi(UiSoundKind.Coin);

                // 6. Verify remaining 3 scenes switch cues cleanly & keep single AudioListener + limiter
                CampaignRuntime rt = CampaignRuntime.Ensure();
                rt.StartNewCampaign(0);
                yield return null;
                yield return null;
                Assert.AreEqual(BgmCue.WorldMap, mgr.ActiveBgmCue);
                Assert.AreEqual(AmbienceCue.MapBreeze, mgr.ActiveAmbienceCue);
                AssertSingleListenerWithLimiter("WorldMap");

                rt.State.cities[0].festival = 2;
                rt.EnterTownStreet(rt.State.cities[0].id, TownTab.Market);
                yield return null;
                yield return null;
                Assert.AreEqual(BgmCue.TownFestival, mgr.ActiveBgmCue);
                Assert.AreEqual(AmbienceCue.TownFestival, mgr.ActiveAmbienceCue);
                AssertSingleListenerWithLimiter("TownStreet");

                BattleLaunchRequest siege = CampaignRules.BuildHulaoRequest(rt.State);
                rt.LaunchBattle(siege);
                yield return null;
                yield return null;
                Assert.AreEqual(BgmCue.BattleSiege, mgr.ActiveBgmCue);
                Assert.AreEqual(AmbienceCue.BattleCrowd, mgr.ActiveAmbienceCue);
                AssertSingleListenerWithLimiter("MobileBattleSlice");

                Debug.Log($"[PlayModeVerify] Audio: legacy={mgr.LegacyClipCount}/21 custom={mgr.CustomClipCount} throttled={mgr.ThrottledPlayCount - beforeThr}/60");
                Assert.IsEmpty(_errors, "Errors during AudioSystem test:\n" + string.Join("\n---\n", _errors));
            }
            finally
            {
                testPanel?.Dispose();
                for (int i = 0; i < keys.Length; i++)
                {
                    if (hadFloat[i]) PlayerPrefs.SetFloat(keys[i], oldFloat[i]);
                    else PlayerPrefs.DeleteKey(keys[i]);
                }
                if (hadMuted) PlayerPrefs.SetInt("RM_Audio_Muted", oldMuted);
                else PlayerPrefs.DeleteKey("RM_Audio_Muted");
                PlayerPrefs.Save();
                GameAudioManager mgr = GameAudioManager.FindExisting();
                if (mgr != null) mgr.SetMuted(false);
                CampaignSave.Delete(savePath);
                if (backupBytes != null) File.WriteAllBytes(savePath, backupBytes);
                if (backupBak != null) File.WriteAllBytes(savePath + ".bak", backupBak);
            }
        }

        [UnityTest]
        public IEnumerator BattleLab_Setup_Deployment_And_Launch()
        {
            const string prefKey = "RiverMarch.Lab.1.current";
            bool hadPrev = PlayerPrefs.HasKey(prefKey);
            string prevJson = hadPrev ? PlayerPrefs.GetString(prefKey, "") : null;
            try
            {
                AsyncOperation loadLab = SceneManager.LoadSceneAsync(LabPlan.Scene, LoadSceneMode.Single);
                Assert.IsNotNull(loadLab, "BattleLab scene must be registered in Build Settings.");
                while (!loadLab.isDone) yield return null;
                yield return null;

                var lab = Object.FindAnyObjectByType<BattleLab>();
                Assert.IsNotNull(lab, "BattleLab component missing in BattleLab scene.");
                Canvas labCanvas = Object.FindAnyObjectByType<Canvas>();
                Assert.IsNotNull(labCanvas, "BattleLab UI Canvas should be created on Start.");
                SaveCamShot(Camera.main, labCanvas, "verify_playmode_lab_menu.png");

                var plan = new LabPlan
                {
                    map = BattleFieldKind.Plain,
                    general = 1,
                    breed = 2,
                    mounted = true,
                    commander = true,
                    distance = 64,
                    enemy = FactionId.Wei,
                    blue = Roster.Create(12, 20, 10),
                    red = Roster.Create(12, 20, 10),
                };
                plan.gear.Set(EquipSlot.Armor, GearId.Scale);
                plan.gear.Set(EquipSlot.Saddle, GearId.Saddle);
                plan.Launch();
                yield return null;
                yield return null;

                var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
                Assert.IsNotNull(slice, "BattleVerticalSlice missing after LabPlan.Launch.");
                Assert.IsNotNull(slice.Tactical, "TacticalCommandController missing.");
                Assert.IsTrue(slice.Tactical.Deploying, "BattleLab battle must enter pre-battle deployment mode.");
                Assert.AreEqual(0f, Time.timeScale, 0.001f, "Deployment mode must pause simulation (timeScale=0).");
                Assert.IsFalse(slice.Hero.enabled, "Hero control should be disabled during deployment.");
                Assert.IsFalse(slice.Hud.HudCanvas.gameObject.activeSelf, "Combat HUD should be hidden during deployment.");
                Assert.IsTrue(slice.Hero.IsMounted, "Lab mounted flag should mount the hero.");
                int mountedCavalry = 0;
                for (int i = 0; i < slice.AllSoldiers.Count; i++)
                {
                    var s = slice.AllSoldiers[i];
                    if (s != null && !s.IsBoss && s.TroopBranch == Branch.Cavalry)
                    {
                        Assert.IsTrue(s.IsMounted, $"Cavalry soldier {s.name} must be mounted with mount cap removed.");
                        mountedCavalry++;
                    }
                }
                Assert.AreEqual(40, mountedCavalry, "All 40 cavalry (20 ally + 20 enemy, > old 28 cap) must be mounted.");

                // Switch to enemy side, change formation to Wedge, verify SelectedShape reads enemy side
                ClickUiButton(GameObject.Find("BattleLabUI"), "敌军");
                ClickUiButton(GameObject.Find("BattleLabUI"), CampaignCatalog.FormationName(FormationShape.Wedge));
                Assert.AreEqual(FormationShape.Wedge, slice.Tactical.SelectedShape, "Enemy side SelectedShape must reflect enemy formation.");

                // Switch back to ally side, ensure ally shape stays Line
                ClickUiButton(GameObject.Find("BattleLabUI"), "我军");
                Assert.AreEqual(FormationShape.Line, slice.Tactical.SelectedShape, "Ally side shape should remain independent of enemy shape.");

                Canvas deployCanvas = GameObject.Find("BattleLabUI")?.GetComponent<Canvas>();
                SaveCamShot(Camera.main, deployCanvas, "verify_playmode_lab_deploy.png");

                // Start fighting
                ClickUiButton(GameObject.Find("BattleLabUI"), "开战");
                yield return null;
                yield return null;

                Assert.IsFalse(slice.Tactical.Deploying, "Deploying flag must clear after clicking 开战.");
                Assert.AreEqual(1f, Time.timeScale, 0.02f, "Time.timeScale must restore to 1 after starting battle.");
                Assert.IsTrue(slice.Hero.enabled, "Hero control should be enabled once battle starts.");
                Assert.IsTrue(slice.Hud.HudCanvas.gameObject.activeSelf, "Combat HUD should re-enable once battle starts.");
                SaveCamShot(Camera.main, slice.Hud.HudCanvas, "verify_playmode_lab_fight.png");

                Assert.IsEmpty(_errors, "Errors during BattleLab flow:\n" + string.Join("\n---\n", _errors));
            }
            finally
            {
                if (hadPrev) PlayerPrefs.SetString(prefKey, prevJson);
                else PlayerPrefs.DeleteKey(prefKey);
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator CharacterForge_Loads_SwapsParts_And_Captures()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync(CharacterForgeController.SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "CharacterForge scene must be registered in Build Settings.");
            while (!load.isDone) yield return null;
            yield return null;
            yield return null;

            var forge = Object.FindAnyObjectByType<CharacterForgeController>();
            Assert.IsNotNull(forge, "CharacterForgeController missing.");
            Assert.IsNotNull(forge.Hero, "ModularHeroAppearance missing.");
            Assert.Greater(forge.Hero.CountHeads(0), 1, "Modular hero should expose multiple male heads.");
            Assert.Greater(forge.Hero.CountHelmets, 2, "Modular hero should expose multiple helmets.");
            Assert.Greater(forge.Hero.CountTorso(0), 2, "Modular hero should expose multiple torso armors.");
            Assert.Greater(forge.Hero.CountShoulders, 2, "Modular hero should expose multiple shoulder pads.");
            Assert.Greater(forge.Hero.CountBack, 2, "Modular hero should expose multiple capes/back attachments.");

            // Capture 4 dedicated pose verification shots (Unarmed, 1H Sword+Shield, 2H Greatsword, Polearm/Spear)
            var baseRecipe = new ModularHeroRecipe
            {
                gender = 0,
                helmetIndex = 2,
                torsoIndex = 3,
                shoulderIndex = 3,
                backIndex = 2,
                paletteIndex = 0,
            };
            var poses = new (string file, int wep, int shield)[]
            {
                ("verify_forge_pose_unarmed.png", 0, 0),
                ("verify_forge_pose_sword.png", 1, 1),
                ("verify_forge_pose_greatsword.png", 2, 0),
                ("verify_forge_pose_spear.png", 4, 0),
                ("verify_forge_pose_naginata.png", 12, 0),
                ("verify_forge_pose_odachi.png", 11, 0),
            };
            foreach (var (file, wep, sh) in poses)
            {
                baseRecipe.weaponIndex = wep;
                baseRecipe.shieldIndex = sh;
                forge.Hero.Apply(baseRecipe);
                yield return null;
                yield return null;
                SaveCamShot(Camera.main, forge.ForgeCanvas, file);
            }

            // Leave hero on Sword+Shield for the 兵器 tab UI screenshot
            baseRecipe.weaponIndex = 1;
            baseRecipe.shieldIndex = 1;
            forge.Hero.Apply(baseRecipe);
            yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_forge.png");

            // Capture raised shield guard pose (block_idle) to verify shield moves WITH the left hand instead of floating!
            forge.Hero.PlayPreview("block_idle");
            yield return new WaitForSecondsRealtime(0.28f);
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_forge_pose_block.png");
            forge.Hero.EnsureIdlePose();
            yield return null;

            // Switch to 甲胄 tab to verify visual armor/helmet/torso/leg icon grids + live custom hero portrait badge
            ClickUiButton(forge.ForgeCanvas.gameObject, "甲胄");
            yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_forge_armor.png");

            // Switch to 兵器 tab to verify real mini 3D weapon & shield thumbnail cards
            ClickUiButton(forge.ForgeCanvas.gameObject, "兵器");
            yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_forge_weapons.png");

            // Also verify 2D Strategic Parchment Map toggle on WorldMap
            CampaignRuntime rt = CampaignRuntime.Ensure();
            rt.StartNewCampaign(0);
            yield return null;
            yield return null;
            var wm = Object.FindAnyObjectByType<WorldMapController>();
            Assert.IsNotNull(wm, "WorldMapController missing.");
            ClickUiButton(GameObject.Find("WorldMapCanvas"), "舆图简图");
            for (int i = 0; i < 15; i++) yield return null;
            SaveCamShot(Camera.main, wm.WorldCanvas, "verify_playmode_worldmap_2d.png");

            Assert.IsEmpty(_errors, "Errors during CharacterForge test:\n" + string.Join("\n---\n", _errors));
        }

        [UnityTest]
        public IEnumerator TroopForge_Loads_SwitchesBranch_And_Captures()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync(TroopForgeController.SceneName, LoadSceneMode.Single);
            Assert.IsNotNull(load, "TroopForge scene must be registered in Build Settings.");
            while (!load.isDone) yield return null;
            yield return null;
            yield return null;

            var forge = Object.FindAnyObjectByType<TroopForgeController>();
            Assert.IsNotNull(forge, "TroopForgeController missing.");
            Assert.IsNotNull(forge.ForgeCanvas, "TroopForgeCanvas missing.");

            var heroUnit = Object.FindAnyObjectByType<ModularHeroAppearance>();
            Assert.IsNotNull(heroUnit, "ModularHeroAppearance missing.");
            Assert.AreEqual(33, heroUnit.CountWeapons, "Expected 32 weapons + unarmed.");
            Assert.AreEqual(11, heroUnit.CountShields, "Expected 10 shields + none.");
            Assert.AreEqual(12, heroUnit.CountExtraHelms, "Expected 11 MultiCiv helms/crowns + none.");
            Assert.AreEqual(3, heroUnit.CountExtraBacks, "Expected 2 quivers + none.");

            // Verify PersonTier -> Equipment tier gate rule (P1<=T3, P2<=T4, P3<=T5, Special excluded!)
            Assert.AreEqual(ItemTier.T3, EquipmentCatalog.MaxEquipTierFor(PersonTier.P1));
            Assert.AreEqual(ItemTier.T4, EquipmentCatalog.MaxEquipTierFor(PersonTier.P2));
            Assert.AreEqual(ItemTier.T5, EquipmentCatalog.MaxEquipTierFor(PersonTier.P3));
            var gateDef = new CustomTroopDef { personTier = 1, hasEquipBuild = true, weaponId = "spear_sp", shieldId = "shield_sp", armorId = "armor_sp", mountId = "mount_sp" };
            Assert.IsTrue(gateDef.ClampEquipToTier(), "P1 troop must clamp Special equipment down to <= T3.");
            Assert.LessOrEqual((int)EquipmentCatalog.FindWeapon(gateDef.weaponId).Tier, 3);
            Assert.LessOrEqual((int)EquipmentCatalog.FindArmor(gateDef.armorId).Tier, 3);
            Assert.LessOrEqual((int)EquipmentCatalog.FindMount(gateDef.mountId).Tier, 3);

            // Slot 0: infantry ("陷阵死士") on 配装 tab
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_troop_forge.png");

            // Switch to 外观 tab to verify 3D weapon thumbnail grid & cosmetic tuning
            ClickUiButton(forge.ForgeCanvas.gameObject, "外观");
            yield return null;
            yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_troop_forge_gear.png");

            // Switch to slot 1: mounted cavalry ("飞熊重骑") and let camera settle
            ClickUiButton(forge.ForgeCanvas.gameObject, "飞熊重骑");
            for (int i = 0; i < 40; i++) yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_troop_forge_cav.png");

            // Switch to slot 2: ranged crossbow/bow unit ("无当飞军") to verify real Kingdom crossbow model & true-color atlas
            ClickUiButton(forge.ForgeCanvas.gameObject, "无当飞军");
            for (int i = 0; i < 30; i++) yield return null;
            SaveCamShot(Camera.main, forge.ForgeCanvas, "verify_playmode_troop_forge_bow.png");

            Assert.IsEmpty(_errors, "Errors during TroopForge test:\n" + string.Join("\n---\n", _errors));
        }

        private static void ClickUiButton(GameObject root, string label)
        {
            Assert.IsNotNull(root, $"UI root missing while searching for button '{label}'.");
            var buttons = root.GetComponentsInChildren<UnityEngine.UI.Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                var txt = buttons[i].GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (txt != null && txt.text == label)
                {
                    buttons[i].onClick.Invoke();
                    return;
                }
            }
            Assert.Fail($"UI button '{label}' not found under {root.name}.");
        }

        private static void AssertSingleListenerWithLimiter(string sceneLabel)
        {
            AudioListener[] all = Object.FindObjectsByType<AudioListener>();
            int enabled = 0;
            bool hasLimiter = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].enabled && all[i].gameObject.activeInHierarchy)
                {
                    enabled++;
                    if (all[i].GetComponent<AudioMasterLimiter>() != null) hasLimiter = true;
                }
            }
            Assert.AreEqual(1, enabled, $"{sceneLabel} should have exactly 1 active AudioListener.");
            Assert.IsTrue(hasLimiter, $"{sceneLabel} active AudioListener should have AudioMasterLimiter.");
        }

        private static void SaveCamShot(Camera cam, Canvas canvas, string fileName)
        {
            if (cam == null) return;
            RenderMode pm = canvas != null ? canvas.renderMode : RenderMode.ScreenSpaceOverlay;
            Camera pc = canvas != null ? canvas.worldCamera : null;
            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = Mathf.Max(2.0f, cam.nearClipPlane + 0.5f);
                Canvas.ForceUpdateCanvases();
            }
            var grass = Object.FindObjectsByType<BattleGrassRenderer>();
            var crowd = Object.FindAnyObjectByType<SoldierCrowdManager>();
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture pt = cam.targetTexture;
            RenderTexture pa = RenderTexture.active;
            cam.targetTexture = rt;
            for (int i = 0; i < grass.Length; i++) grass[i]?.RenderAll(cam);
            crowd?.RenderAll(cam);
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            cam.targetTexture = pt;
            RenderTexture.active = pa;
            rt.Release();
            Object.Destroy(rt);
            File.WriteAllBytes(Path.GetFullPath(Path.Combine(Application.dataPath, "..", fileName)), tex.EncodeToPNG());
            Object.Destroy(tex);
            if (canvas != null) { canvas.renderMode = pm; canvas.worldCamera = pc; Canvas.ForceUpdateCanvases(); }
            Debug.Log($"[PlayModeVerify] Saved {fileName}");
        }
    }
}

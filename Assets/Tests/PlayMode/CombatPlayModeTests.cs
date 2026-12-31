using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RiverMarch.Audio;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RiverMarch.Tests
{
    public sealed class CombatPlayModeTests
    {
        private readonly List<string> _errors = new();
        private GameAudioManager _audio;
        private bool _wasMuted;

        [SetUp]
        public void SetUp()
        {
            _errors.Clear();
            Time.timeScale = 1f;
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            if (_audio != null) _audio.SetMuted(_wasMuted);
            Application.logMessageReceived -= OnLog;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
        }

        private void PrepareAudio(GameAudioManager manager)
        {
            // Muted playback returns before the voice-limit counter is updated.
            _audio = manager;
            _wasMuted = manager.IsMuted;
            manager.SetMuted(false);
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                _errors.Add($"[{type}] {condition}\n{stackTrace}");
            }
        }

        [TestCase(-1f)]
        [TestCase(1f)]
        public void BridgeApproach_UsesSeparateLanesAndExitsPastTheRails(float side)
        {
            float middle = BattleTerrainHeight.BridgeCenterZ;
            var approach = new Vector3(6f, 0f, middle + side * 12f);
            var goal = new Vector3(0f, 0f, middle - side * 14f);
            var left = BattleTerrainHeight.BridgeWaypoint(approach, goal, -2f);
            var right = BattleTerrainHeight.BridgeWaypoint(approach, goal, 2f);
            Assert.Greater((left.z - middle) * side, BattleTerrainHeight.BridgeHalfLength);
            Assert.Less(left.x, right.x);
            var exit = BattleTerrainHeight.BridgeWaypoint(new Vector3(0f, 0f, middle), goal, 2f);
            Assert.Less((exit.z - middle) * side, -BattleTerrainHeight.BridgeHalfLength);
            Assert.Less(Mathf.Abs(exit.x), BattleTerrainHeight.BridgeHalfWidth);
        }

        [UnityTest]
        public IEnumerator BattleScene_CombatLoop_Parry_Volley_Boss_And_Defeat()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("MobileBattleSlice", LoadSceneMode.Single);
            Assert.IsNotNull(load, "MobileBattleSlice must be registered in Build Settings.");
            while (!load.isDone) yield return null;

            // Let Start() and first frame settle
            yield return null;
            yield return null;

            BattleVerticalSlice slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice, "BattleVerticalSlice missing.");
            Assert.IsNotNull(slice.Feedback, "BattleFeedback missing.");
            Assert.IsNotNull(slice.Audio, "BattleAudio missing.");
            Assert.IsNotNull(slice.Crowd, "SoldierCrowdManager missing.");
            Assert.IsTrue(slice.Crowd.IsBatReady, "GPU BAT texture & archetype meshes should load cleanly.");
            Assert.IsNotNull(slice.Hud, "MobileTouchHUD missing.");
            Assert.IsNotNull(slice.Hero, "HeroCombatController missing.");

            HeroCombatController hero = slice.Hero;
            MobileTouchHUD hud = slice.Hud;
            var custom = hero.GetComponentInChildren<ModularHeroAppearance>();
            if (custom)
            {
                Assert.Greater(custom.Current.torsoIndex, 0);
                Assert.Greater(custom.Current.legIndex, 0);
                var melee = custom.Current;
                melee.weaponIndex = 1;
                melee.shieldIndex = 1;
                custom.Apply(melee);
                Assert.AreEqual(ModularHeroAppearance.WeaponClass.OneHandSword, custom.GetWeaponClass());
            }

            int allies = 0, archers = 0, spearmen = 0, infantry = 0, elites = 0;
            BattleSoldier sampleEnemy = null;
            for (int i = 0; i < slice.AllSoldiers.Count; i++)
            {
                BattleSoldier s = slice.AllSoldiers[i];
                if (s == null || !s.IsAlive) continue;
                if (s.IsElite) elites++;
                if (s.IsAlly) allies++;
                else if (s.Role == SoldierRole.Archer) archers++;
                else if (s.Role == SoldierRole.Spearman) spearmen++;
                else if (s.Role == SoldierRole.Infantry)
                {
                    infantry++;
                    // The first infantryman carries a shield. A successful block does not increment combo.
                    if (sampleEnemy == null && !s.IsElite && s.ShieldTier == 0) sampleEnemy = s;
                }
            }

            Assert.AreEqual(32, allies, "Expected 32 allied soldiers on wave 1.");
            Assert.GreaterOrEqual(archers, 6, "Expected at least 6 Wei archers on wave 1.");
            Assert.GreaterOrEqual(spearmen, 6, "Expected at least 6 Wei spearmen on wave 1.");
            Assert.GreaterOrEqual(infantry, 14, "Expected at least 14 Wei infantry on wave 1.");
            Assert.GreaterOrEqual(elites, 4, "Expected elite plumed/bannered squad leaders.");
            Assert.IsNotNull(slice.ActiveBoss, "Expected named enemy commander on wave 1.");
            Assert.IsTrue(slice.ActiveBoss.IsAlive, "Enemy commander should spawn alive.");
            Assert.AreEqual("李典", slice.ActiveBoss.DisplayName, "Wave 1 commander should be 李典.");
            Assert.IsFalse(slice.ActiveBoss.IsBoss, "Enemy commander must NOT use arcade Boss role.");
            Assert.IsFalse(hud.IsBossBarVisible, "Top-screen Boss HP bar must stay hidden.");
            Assert.LessOrEqual(slice.ActiveBoss.MaxHp, 260f, "Commander HP should be realistic hero-tier, not Boss sponge.");
            Assert.AreEqual(1.0f, slice.ActiveBoss.transform.localScale.x, 0.08f, "Commander must use normal human scale.");

            // The default wave can be entirely Humanoid. Use the dedicated generic reinforcements
            // to test actual BAT switching alongside the original close-up skinned soldiers.
            slice.SpawnExtraCrowd(4);
            slice.Crowd.SetBatSwitchDistance(14f);
            yield return null;
            yield return null;
            slice.Crowd.PrepareBatches();
            Assert.Greater(slice.Crowd.SkinnedCount, 0, "Expected close-up soldiers rendered as SkinnedMeshRenderer.");
            Assert.Greater(slice.Crowd.BatCount, 0, "Expected distant soldiers rendered via GPU-instanced BAT.");
            Assert.Greater(slice.Crowd.ShadowCount, 50, "Expected instanced Blob Shadows under all living warriors.");
            Debug.Log($"[PlayModeVerify] Crowd wave1: skinned={slice.Crowd.SkinnedCount}, bat={slice.Crowd.BatCount}, shadows={slice.Crowd.ShadowCount}");

            // 1. Verify hero grounding on the arched wooden bridge apex (0, -2)
            float apexY = BattleTerrainHeight.SampleHeight(0f, -2f);
            hero.ResetForBattle(new Vector3(0f, apexY, -2f), resetKills: true);
            yield return null;
            Assert.Greater(hero.transform.position.y, 0.85f, "Hero must stand atop the arched bridge deck at (0, -2).");

            // 2. Verify army order propagation
            hud.TriggerSimulatedOrder(ArmyOrder.Charge);
            yield return null;
            Assert.AreEqual(ArmyOrder.Charge, slice.CurrentOrder, "Army order should update to Charge.");

            // 3. Move hero right in front of an enemy infantry and test melee combo + hit-stop recovery
            Assert.IsNotNull(sampleEnemy, "Expected an unshielded swordsman for the combo test.");
            Vector3 strikePos = sampleEnemy.transform.position + Vector3.back * 1.95f;
            strikePos.y = BattleTerrainHeight.SampleHeight(strikePos.x, strikePos.z);
            hero.ResetForBattle(strikePos, resetKills: true);
            yield return null;

            float enemyHpBefore = sampleEnemy.Hp;
            hud.TriggerSimulatedAttack(0.15f);
            float hitDeadline = Time.realtimeSinceStartup + 2.5f;
            // With angle-ordered sweep detection, a flanking enemy to the right may be struck before the center sampleEnemy;
            // wait until both ComboCount increments and the sweep reaches sampleEnemy (or deadline).
            while (Time.realtimeSinceStartup < hitDeadline && (hero.ComboCount == 0 || (sampleEnemy.IsAlive && sampleEnemy.Hp >= enemyHpBefore)))
            {
                yield return null;
            }
            Assert.GreaterOrEqual(hero.ComboCount, 1, "Hero melee strike should land and increment combo.");
            Assert.IsTrue(!sampleEnemy.IsAlive || sampleEnemy.Hp < enemyHpBefore, "Enemy should take damage from melee strike.");

            // Trigger one heavy cleave for visual combat impact capture (3D twin slash arc + stretched sparks + impact flash + floating damage)
            yield return WaitScaledSeconds(0.45f, 2.5f);
            BattleSoldier secondTarget = slice.FindNearestSoldier(hero.transform.position, false, 16f);
            if (secondTarget != null)
            {
                Vector3 p2 = secondTarget.transform.position + Vector3.back * 2.35f;
                p2.y = BattleTerrainHeight.SampleHeight(p2.x, p2.z);
                hero.ResetForBattle(p2, resetKills: false);
                hud.SetCombo(4);
                yield return null;
                hud.TriggerSimulatedAttack(1.0f);
                // Capture right inside the blazing active twin-crescent slash arc & sweep hit-stop
                yield return WaitScaledSeconds(0.34f, 2.5f);
            }
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_combat.png");

            // Ensure hit-stop restores Time.timeScale & Time.fixedDeltaTime back cleanly
            yield return WaitRealtimeFrames(0.30f);
            Assert.AreEqual(1f, Time.timeScale, 0.01f, "Hit-stop must cleanly restore Time.timeScale to 1.");
            Assert.AreEqual(0.02f, Time.fixedDeltaTime, 0.002f, "Hit-stop must cleanly restore Time.fixedDeltaTime to 0.02.");

            // The modular loadout binds a single hero. The legacy scene binds three generals.
            string nameBefore = hero.ActiveGeneralName;
            hero.CycleGeneral();
            if (custom)
            {
                Assert.AreSame(custom, hero.GetComponentInChildren<ModularHeroAppearance>());
                Assert.AreEqual(0, hero.ActiveGeneralIndex);
            }
            else Assert.AreNotEqual(nameBefore, hero.ActiveGeneralName, "CycleGeneral should switch active general.");
            yield return null; // ensure clean frame after screenshot

            float hpBeforeParry = hero.Hp01;
            hud.SetSimulatedInput(true, Vector2.zero, true);
            yield return null;
            BattleSoldier parryAttacker = slice.FindNearestSoldier(hero.transform.position, false, 60f);
            hero.TakeDamage(hero.transform.position + hero.transform.forward * 1.4f, 16f, isProjectile: false, attacker: parryAttacker);
            Assert.IsTrue(hero.LastHitWasPerfectParry, "Guarding immediately before impact should trigger Perfect Parry.");
            Assert.AreEqual(hpBeforeParry, hero.Hp01, 0.001f, "Perfect Parry must negate all damage.");
            hud.SetSimulatedInput(false, Vector2.zero, false);
            yield return WaitRealtimeFrames(0.25f);
            Assert.AreEqual(1f, Time.timeScale, 0.01f, "Time.timeScale must restore after parry hit-stop.");

            // Equip the bow in the same live preview, or switch to the legacy archer.
            if (custom)
            {
                var ranged = custom.Current;
                ranged.weaponIndex = 19;
                ranged.shieldIndex = 0;
                custom.Apply(ranged);
                Assert.AreEqual(ModularHeroAppearance.WeaponClass.Bow, custom.GetWeaponClass());
            }
            else
            {
                hero.SetGeneral(2, silent: true);
                Assert.AreEqual(2, hero.ActiveGeneralIndex);
            }
            if (slice.ActiveBoss != null && slice.ActiveBoss.IsAlive)
            {
                Vector3 bp = slice.ActiveBoss.transform.position;
                Vector3 volleyPos = new Vector3(0.4f, 0f, Mathf.Min(bp.z - 6.5f, 3.2f));
                volleyPos.y = BattleTerrainHeight.SampleHeight(volleyPos.x, volleyPos.z);
                hero.ResetForBattle(volleyPos, resetKills: false);
                hud.SetCombo(7);
                slice.Feedback.SpawnTelegraphRing(volleyPos + Vector3.forward * 4.2f, 2.6f, 1.0f, new Color(1.0f, 0.20f, 0.12f, 0.96f));
                yield return null;
                hud.TriggerSimulatedAttack(1.0f);
                yield return WaitScaledSeconds(0.24f, 2.5f);
                CaptureLiveFrame(Camera.main, hud, "verify_playmode_boss.png");
                yield return WaitScaledSeconds(0.55f, 3.0f);
            }

            // 6. Test Audio mute toggle
            PrepareAudio(slice.Audio.Manager);
            Assert.IsTrue(slice.Audio.ToggleMute(), "First ToggleMute should mute.");
            Assert.IsFalse(slice.Audio.ToggleMute(), "Second ToggleMute should unmute.");

            // 6B. 180-soldier crowd stress test (verifies O(N) spatial hash + BAT GPU Instancing at massive scale)
            int needed = Mathf.Max(0, 180 - slice.AllSoldiers.Count);
            if (needed > 0) slice.SpawnExtraCrowd(needed);
            slice.Crowd.SetBatSwitchDistance(15f);
            yield return null;
            yield return null;
            slice.Crowd.PrepareBatches();
            Assert.GreaterOrEqual(slice.Crowd.SkinnedCount + slice.Crowd.BatCount, 170, "Expected ~180 active soldiers in stress test.");
            Assert.Greater(slice.Crowd.BatCount, 100, "Majority of 180-soldier crowd should run on GPU-instanced BAT.");
            Debug.Log($"[PlayModeVerify] Stress 180: total={slice.AllSoldiers.Count}, skinned={slice.Crowd.SkinnedCount}, bat={slice.Crowd.BatCount}, shadows={slice.Crowd.ShadowCount}");

            // Capture elevated wide shot of 180-soldier clash using Camera.main so full URP post-processing & SSAO apply
            Camera mainCam = Camera.main;
            Vector3 savedPos = mainCam.transform.position;
            Quaternion savedRot = mainCam.transform.rotation;
            float savedFov = mainCam.fieldOfView;
            mainCam.fieldOfView = 46f;
            mainCam.transform.position = new Vector3(-11.5f, BattleTerrainHeight.SampleGroundHeight(-11.5f, -12.0f) + 6.2f, -12.0f);
            mainCam.transform.LookAt(new Vector3(0.5f, 1.4f, 6.0f));
            CaptureLiveFrame(mainCam, null, "verify_playmode_crowd180.png");
            // Dedicated close-up verification of URP_SlashArc 3D crescents, stretched sparks, impact flash & telegraph glint!
            Vector3 vfxCenter = new Vector3(0f, BattleTerrainHeight.SampleHeight(0f, -1.5f) + 1.15f, -1.5f);
            slice.Feedback.SpawnSlashArc(vfxCenter + Vector3.left * 1.45f, Vector3.back, 0f, 8f, -16f, 2.0f, 0.35f, new Color(1f, 0.94f, 0.72f), new Color(1f, 0.30f, 0.06f), true, 2.5f, 0.62f);
            slice.Feedback.SpawnSlashArc(vfxCenter, Vector3.back, 0f, 10f, 22f, 2.0f, 0.35f, new Color(1f, 0.98f, 0.88f), new Color(0.96f, 0.74f, 0.24f), false, 2.4f, 0.58f);
            slice.Feedback.SpawnSlashArc(vfxCenter + Vector3.right * 1.45f, Vector3.back, 0f, 6f, -38f, 1.85f, 0.35f, new Color(0.88f, 1f, 0.96f), new Color(0.14f, 0.86f, 0.78f), true, 2.3f, 0.58f);
            slice.Feedback.EmitDirectionalSparks(vfxCenter + Vector3.back * 1.6f, Vector3.left + Vector3.up * 0.35f, new Color(1f, 0.86f, 0.38f), 28, 1.25f);
            slice.Feedback.SpawnImpactFlash(vfxCenter + Vector3.left * 1.1f + Vector3.back * 1.55f, new Color(1f, 0.95f, 0.72f, 1f), 1.45f, 0.25f);
            slice.Feedback.SpawnTelegraphGlint(vfxCenter + Vector3.right * 1.1f + Vector3.back * 1.45f + Vector3.up * 0.45f, new Color(1f, 0.26f, 0.14f, 1f), 0.38f, 1.35f);
            yield return WaitRealtimeFrames(0.11f);
            mainCam.fieldOfView = 42f;
            mainCam.transform.position = new Vector3(0f, vfxCenter.y + 1.35f, -7.8f);
            mainCam.transform.LookAt(vfxCenter + Vector3.back * 0.6f);
            CaptureLiveFrame(mainCam, null, "verify_playmode_slash_vfx.png");
            mainCam.fieldOfView = savedFov;
            mainCam.transform.SetPositionAndRotation(savedPos, savedRot);

            // Give both ranks time to reach the bridge. The spawn-frame stress shot cannot show congestion.
            hero.ResetForBattle(new Vector3(0f, BattleTerrainHeight.SampleHeight(0f, -6f), -6f), resetKills: false);
            hud.SetSimulatedInput(true, Vector2.zero, true);
            yield return WaitScaledSeconds(3.2f, 6f);
            CaptureLiveFrame(mainCam, hud, "verify_playmode_bridge_clash.png");

            // 7. Mount & Blade style hero-fallen continuation:
            // When hero falls while allied troops remain alive, battle continues in overview spectator mode.
            // Real Defeat triggers only after all remaining allied troops are also eliminated.
            hud.SetSimulatedInput(false, Vector2.zero, false);
            yield return null;
            int alliesBeforeHeroFall = slice.CountAliveAllies();
            Assert.Greater(alliesBeforeHeroFall, 0, "Allied troops should still be alive before testing hero-fallen continuation.");

            hero.TakeDamage(hero.transform.position + hero.transform.forward * 1.2f, 999f);
            yield return null;
            Assert.IsFalse(hero.IsAlive, "Hero should die when HP drops to 0.");
            Assert.IsFalse(slice.IsDefeatShown, "Battle must CONTINUE when hero falls with allied troops still alive.");
            Assert.IsTrue(slice.IsHeroFallenSpectating, "Hero-fallen spectator mode should activate.");
            Assert.IsTrue(slice.Tactical.IsOverviewActive, "Hero death should automatically switch camera to tactical overview.");
            Assert.AreEqual(OverviewCombatMode.FullAuto, slice.Tactical.CombatMode, "Surviving troops should automatically switch to AI combat on hero fall.");
            Assert.AreEqual(1.0f, Time.timeScale, 0.02f, "Hero-fallen spectator overview should default to 1x normal speed.");
            CaptureLiveFrame(mainCam, hud, "verify_playmode_fallen_spectate.png");

            // Eliminate all remaining allies -> real Defeat must now trigger cleanly
            foreach (BattleSoldier unit in slice.AllSoldiers)
            {
                if (unit != null && unit.IsAlly && unit.IsAlive)
                {
                    unit.TakeHit(Vector3.back, 9999f, false, 0f, "fall", 0f);
                }
            }
            yield return WaitScaledSeconds(0.35f, 3.0f);
            Assert.IsTrue(slice.IsDefeatShown, "BattleVerticalSlice should flag defeat once hero and all allies are eliminated.");
            Assert.IsTrue(hud.IsOverlayOpen, "Defeat overlay should be visible.");

            Assert.AreEqual(1f, Time.timeScale, 0.01f, "Time.timeScale must be 1 on defeat.");
            Assert.IsEmpty(_errors, "Console errors/exceptions occurred during Play Mode test:\n" + string.Join("\n---\n", _errors));
        }

        [UnityTest]
        public IEnumerator Overview_AutoBattleThreeStates_And_SpeedMultiplier_WorkCleanly()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("MobileBattleSlice", LoadSceneMode.Single);
            Assert.IsNotNull(load);
            while (!load.isDone) yield return null;
            yield return null;

            BattleVerticalSlice slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            HeroCombatController hero = slice.Hero;
            MobileTouchHUD hud = slice.Hud;
            TacticalCommandController tactical = slice.Tactical;
            Assert.IsNotNull(hero);
            Assert.IsNotNull(hud);
            Assert.IsNotNull(tactical);
            if (hero.IsMounted) hero.SetMounted(false, true);

            // Start with all allies Holding so we can verify Manual vs HeroDelegate vs FullAuto transitions clearly
            tactical.SelectGroup(RiverMarch.Campaign.CommandGroup.All);
            tactical.IssueOrderToSelected(ArmyOrder.Hold);
            yield return null;

            // Enter Overview -> State 1: Manual (hero stays stationary, 0.3x tactical slow-motion)
            tactical.ToggleOverview();
            Assert.IsTrue(tactical.IsOverviewActive, "Overview must be active.");
            Assert.AreEqual(OverviewCombatMode.Manual, tactical.CombatMode, "Overview must start in Manual mode.");
            Assert.AreEqual(0.30f, Time.timeScale, 0.02f, "Manual overview defaults to 0.3x slow-motion.");
            Assert.IsFalse(hero.AiControlled, "Hero must NOT be AI controlled in Manual mode.");

            Vector3 heroPosManual0 = hero.transform.position;
            yield return WaitRealtimeFrames(0.25f);
            float manualDrift = Vector3.Distance(heroPosManual0, hero.transform.position);
            Assert.Less(manualDrift, 0.15f, $"Hero must stand still in Manual overview mode (drifted {manualDrift:F2}m).");

            // Cycle to State 2: HeroDelegate (Hero AI moves/fights, soldiers remain under player's Hold order, speed bumps to 1x)
            tactical.CycleOverviewCombatMode();
            Assert.AreEqual(OverviewCombatMode.HeroDelegate, tactical.CombatMode, "Cycle 1 must enter HeroDelegate.");
            Assert.IsTrue(hero.AiControlled, "Hero must be AI controlled in HeroDelegate.");
            Assert.AreEqual(1.0f, Time.timeScale, 0.02f, "Switching to HeroDelegate from 0.3x should bump speed to 1x.");
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_overview_delegate.png");

            Vector3 heroPosDel0 = hero.transform.position;
            yield return WaitScaledSeconds(0.55f, 3.0f);
            float delegateMove = Vector3.Distance(heroPosDel0, hero.transform.position);
            Assert.Greater(delegateMove, 0.35f, $"Hero AI must move toward combat in HeroDelegate mode (moved {delegateMove:F2}m).");
            int alliesStillHolding = 0;
            foreach (BattleSoldier s in slice.AllSoldiers)
            {
                if (s != null && s.IsAlly && s.IsAlive && s.CurrentOrder == ArmyOrder.Hold) alliesStillHolding++;
            }
            Assert.Greater(alliesStillHolding, 0, "Soldiers must still follow player's Hold order in HeroDelegate mode.");

            // Cycle to State 3: FullAuto (Hero AI + Allied soldiers AI)
            tactical.CycleOverviewCombatMode();
            Assert.AreEqual(OverviewCombatMode.FullAuto, tactical.CombatMode, "Cycle 2 must enter FullAuto.");
            Assert.IsTrue(hero.AiControlled, "Hero must stay AI controlled in FullAuto.");
            yield return null;
            int alliesCharging = 0;
            foreach (BattleSoldier s in slice.AllSoldiers)
            {
                if (s != null && s.IsAlly && s.IsAlive && s.CurrentOrder == ArmyOrder.Charge) alliesCharging++;
            }
            Assert.Greater(alliesCharging, 0, "Allied soldiers must be taken over by tactical AI in FullAuto mode.");

            // Test Speed Multiplier cycle: 1x -> 2x -> 3x -> 0.3x
            tactical.CycleOverviewSpeed();
            Assert.AreEqual(2.0f, Time.timeScale, 0.02f, "Speed button must advance to 2x.");
            Assert.LessOrEqual(Time.fixedDeltaTime, 0.0205f, "fixedDeltaTime must stay <= 0.02s at 2x to prevent tunneling.");
            tactical.CycleOverviewSpeed();
            Assert.AreEqual(3.0f, Time.timeScale, 0.02f, "Speed button must advance to 3x.");
            Assert.LessOrEqual(Time.fixedDeltaTime, 0.0205f, "fixedDeltaTime must stay <= 0.02s at 3x to prevent tunneling.");
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_overview_fullauto_3x.png");
            tactical.CycleOverviewSpeed();
            Assert.AreEqual(0.30f, Time.timeScale, 0.02f, "Speed button must wrap back to 0.3x.");

            // Cycle Auto-Battle back to Manual (3 -> 1)
            tactical.CycleOverviewCombatMode();
            Assert.AreEqual(OverviewCombatMode.Manual, tactical.CombatMode, "Cycle 3 must wrap back to Manual.");
            Assert.IsFalse(hero.AiControlled, "Hero AI must turn off when returning to Manual.");

            // Exit Overview -> clean restoration
            tactical.ToggleOverview();
            Assert.IsFalse(tactical.IsOverviewActive);
            Assert.AreEqual(1.0f, Time.timeScale, 0.01f, "Exiting overview must restore Time.timeScale to 1.");
            Assert.AreEqual(0.02f, Time.fixedDeltaTime, 0.001f, "Exiting overview must restore fixedDeltaTime to 0.02s.");
            Assert.IsFalse(hero.AiControlled, "Exiting overview must disable hero AI.");
            Assert.IsEmpty(_errors, "Console errors/exceptions occurred during Overview Auto/Speed test:\n" + string.Join("\n---\n", _errors));
        }

        [UnityTest]
        public IEnumerator AudioThrottle_And_LocalHitStop_KeepGlobalTimeScaleUntouched()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("MobileBattleSlice", LoadSceneMode.Single);
            Assert.IsNotNull(load);
            while (!load.isDone) yield return null;
            yield return null;

            BattleVerticalSlice slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            var mgr = slice.Audio.Manager;
            PrepareAudio(mgr);
            Assert.AreEqual(3, mgr.MaxAiConcurrentVoices, "AI SFX concurrency cap must be 3.");
            Assert.AreEqual(10f, mgr.AiMaxHearingDistance, 0.01f, "AI SFX max hearing radius must be 10m.");
            Assert.AreEqual(0.08f, mgr.AiMinIntervalSeconds, 0.001f, "AI SFX min trigger interval must be 0.08s.");

            // Flood 30 simultaneous AI clashes near camera; hard cap must stay <= 3 and throttle most
            Vector3 nearCam = Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 3f : Vector3.zero;
            int throttledBefore = mgr.ThrottledPlayCount;
            for (int i = 0; i < 30; i++)
            {
                slice.Audio.PlayBackgroundClashAt(nearCam);
            }
            Assert.LessOrEqual(mgr.ActiveAiVoices, 3, "At most 3 AI SFX voices may play concurrently.");
            Assert.GreaterOrEqual(mgr.ThrottledPlayCount - throttledBefore, 25, "Flood of 30 AI SFX in one frame must be throttled.");

            // Local hit-stop must NOT alter global Time.timeScale
            slice.Hero.TriggerLocalHitStop(0.055f);
            Assert.AreEqual(1f, Time.timeScale, 0.001f, "Local hit-stop must never modify global Time.timeScale.");
            Assert.IsEmpty(_errors, "Console errors/exceptions occurred:\n" + string.Join("\n---\n", _errors));
        }

        [UnityTest]
        public IEnumerator Overview_Fixes_And_EightFormations_FiveDivisions_Verify()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("MobileBattleSlice", LoadSceneMode.Single);
            Assert.IsNotNull(load);
            while (!load.isDone) yield return null;
            yield return null;

            BattleVerticalSlice slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            HeroCombatController hero = slice.Hero;
            MobileTouchHUD hud = slice.Hud;
            TacticalCommandController tactical = slice.Tactical;
            BattleFeedback feedback = slice.Feedback;
            Assert.IsNotNull(hero);
            Assert.IsNotNull(hud);
            Assert.IsNotNull(tactical);
            Assert.IsNotNull(feedback);

            // 1. Bug 1 check: Hero takes damage right before entering Overview -> entering Overview MUST clear lingering damage text & red hurt vignette!
            hero.TakeDamage(hero.transform.position + Vector3.forward * 2f, 24f, false, null);
            yield return null;
            Assert.Greater(hud.HurtFlashAlpha, 0.01f, "Hurt flash should trigger in normal close-up view.");

            tactical.ToggleOverview();
            hud.SetOverviewActive(tactical.IsOverviewActive);
            yield return null;
            Assert.IsTrue(tactical.IsOverviewActive, "Must enter tactical overview.");
            Assert.AreEqual(0, feedback.ActiveFloatingLabelCount, "Entering overview must clear close-up floating damage numbers.");
            Assert.AreEqual(0f, hud.HurtFlashAlpha, 0.001f, "Entering overview must clear red hurt vignette.");

            // Hero taking damage WHILE in Overview must NOT spawn stuck hero damage text or red vignette!
            hero.TakeDamage(hero.transform.position + Vector3.forward * 2f, 28f, false, null);
            yield return null;
            Assert.AreEqual(0, feedback.ActiveFloatingLabelCount, "Hero damage during overview must not stick floating damage text on overview screen.");
            Assert.AreEqual(0f, hud.HurtFlashAlpha, 0.001f, "Hero damage during overview must not flash red vignette.");

            // Even if a unit spawns a floating damage number during overview, BattleFeedback.LateUpdate must expire it cleanly in unscaled time!
            feedback.SpawnDamageNumber(hero.transform.position + Vector3.up * 2f, "-15", Color.red, 1.0f);
            yield return null;
            Assert.AreEqual(1, feedback.ActiveFloatingLabelCount, "Test floating label should initially be active.");
            yield return WaitRealtimeFrames(0.95f);
            Assert.AreEqual(0, feedback.ActiveFloatingLabelCount, "Floating damage label must expire in unscaled time during overview instead of freezing forever!");

            // 2. Bug 2 & 3 check: LookZone must be disabled in Overview, and zoom / pan / draw-mode toggle must work!
            Assert.IsFalse(hud.IsLookZoneActive, "LookZone must be inactive during Overview so mobile touch pan/pinch is never blocked!");
            Assert.IsFalse(tactical.OverviewDrawMode, "In-battle overview must default to Pan mode (移镜).");

            float hStart = tactical.OverviewHeight;
            tactical.ZoomOverview(0.62f);
            Assert.Less(tactical.OverviewHeight, hStart - 10f, "ZoomOverview(<1) must zoom camera closer.");
            float hCloser = tactical.OverviewHeight;
            tactical.ZoomOverview(1.85f);
            Assert.Greater(tactical.OverviewHeight, hCloser + 15f, "ZoomOverview(>1) must zoom camera higher.");

            Vector3 focusStart = tactical.OverviewFocus;
            Vector3 camStart = Camera.main.transform.position;
            tactical.PanOverviewByWorldDelta(16f, -12f);
            Assert.Greater(Vector3.Distance(focusStart, tactical.OverviewFocus), 18f, "PanOverviewByWorldDelta must shift overview focus.");
            Assert.Greater(Vector3.Distance(camStart, Camera.main.transform.position), 15f, "Panning must visibly move overview camera.");

            tactical.FocusOverviewOnSelectionOrHero();
            tactical.ZoomOverview(0.76f);
            tactical.ToggleOverviewDrawMode();
            Assert.IsTrue(tactical.OverviewDrawMode, "ToggleOverviewDrawMode must switch to Draw mode (画阵).");
            tactical.ToggleOverviewDrawMode();
            Assert.IsFalse(tactical.OverviewDrawMode, "Second toggle must return to Pan mode (移镜).");

            // 3. Feature 4 check: Five-Division Squads & 8 Classical Formations
            int[] divCounts = tactical.GetDivisionCounts();
            Assert.Greater(divCounts[0], 0, "All division count must be > 0.");
            int populatedDivs = 0;
            for (int d = 1; d < CampaignCatalog.DivisionCount; d++)
                if (divCounts[d] > 0) populatedDivs++;
            Assert.GreaterOrEqual(populatedDivs, 2, "AutoAssignDivisions must populate at least 2 divisions.");

            // Apply CraneWing macro formation to All and capture clean Overview HUD screenshot
            tactical.SelectDivision(SquadDivision.All);
            tactical.SetFormation(FormationShape.CraneWing);
            yield return WaitRealtimeFrames(0.18f);
            int craneUnits = 0;
            for (int i = 0; i < slice.AllSoldiers.Count; i++)
            {
                BattleSoldier s = slice.AllSoldiers[i];
                if (s != null && s.IsAlive && s.IsAlly && (s.ActiveFormation == FormationShape.CraneWing || s.ActiveFormation == FormationShape.Wedge || s.ActiveFormation == FormationShape.Echelon))
                    craneUnits++;
            }
            Assert.Greater(craneUnits, 0, "CraneWing formation must assign active formations to allied units.");
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_overview_tactical_hud.png");

            // Select Vanguard specifically & set Circle formation; verify 2x4 Formation Picker UI opens cleanly
            tactical.SelectDivision(SquadDivision.Vanguard);
            tactical.SetFormation(FormationShape.Circle);
            hud.ToggleFormationPicker();
            yield return null;
            Assert.IsTrue(hud.IsFormationPickerOpen, "8-formation picker popup must open.");
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_overview_8formations_picker.png");

            // Open Five-Division Editor popup & reassign Infantry to LeftWing
            hud.ToggleDivisionEditor();
            yield return null;
            Assert.IsFalse(hud.IsFormationPickerOpen, "Opening division editor must close formation picker.");
            Assert.IsTrue(hud.IsDivisionEditorOpen, "Division editor popup must open.");
            tactical.ReassignBranchToDivision(Branch.Infantry, SquadDivision.LeftWing);
            divCounts = tactical.GetDivisionCounts();
            Assert.Greater(divCounts[(int)SquadDivision.LeftWing], 0, "Reassigning Infantry to LeftWing must populate LeftWing.");
            CaptureLiveFrame(Camera.main, hud, "verify_playmode_overview_division_editor.png");

            // Restore auto divisions & exit overview cleanly
            tactical.AutoAssignDivisions();
            tactical.ToggleOverview();
            hud.SetOverviewActive(tactical.IsOverviewActive);
            yield return null;
            Assert.IsFalse(tactical.IsOverviewActive);
            Assert.IsFalse(hud.IsFormationPickerOpen, "Exiting overview must close tactical popups.");
            Assert.IsFalse(hud.IsDivisionEditorOpen, "Exiting overview must close division editor.");
            Assert.IsTrue(hud.IsLookZoneActive, "Exiting overview must re-enable LookZone for combat.");
            Assert.IsEmpty(_errors, "Console errors/exceptions occurred during Overview 8-Formation test:\n" + string.Join("\n---\n", _errors));
        }

        [UnityTest]
        public IEnumerator MountedAttack_RapidCombo_NeverStacksSlashArcs_Verify()
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("MobileBattleSlice", LoadSceneMode.Single);
            Assert.IsNotNull(load);
            while (!load.isDone) yield return null;
            yield return null;

            BattleVerticalSlice slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            HeroCombatController hero = slice.Hero;
            MobileTouchHUD hud = slice.Hud;
            BattleFeedback fb = slice.Feedback;
            Assert.IsNotNull(hero);
            Assert.IsNotNull(hud);
            Assert.IsNotNull(fb);

            var custom = hero.GetComponentInChildren<ModularHeroAppearance>();
            if (custom)
            {
                var melee = custom.Current;
                melee.weaponIndex = 1;
                melee.shieldIndex = 1;
                custom.Apply(melee);
            }

            hero.SetMounted(true, silent: true);
            Assert.IsTrue(hero.IsMounted, "Hero must be mounted for horseback slash test.");
            hud.SetSimulatedInput(true, new Vector2(0f, 1f), false);

            int maxOwnerArcs = 0;
            int maxTotalArcs = 0;
            int slashFrames = 0;
            bool capturedSlash = false;
            float elapsed = 0f;
            float nextTap = 0.05f;
            float deadline = Time.realtimeSinceStartup + 6f;
            while (elapsed < 1.8f && Time.realtimeSinceStartup < deadline)
            {
                if (elapsed >= nextTap)
                {
                    hud.TriggerSimulatedAttack(nextTap > 1.1f ? 0.85f : 0.12f);
                    nextTap += 0.16f;
                }
                yield return null;
                elapsed += Time.deltaTime;

                int ownerArcs = fb.GetActiveSlashArcCountForOwner(hero);
                int totalArcs = fb.ActiveSlashArcCount;
                if (ownerArcs > maxOwnerArcs) maxOwnerArcs = ownerArcs;
                if (totalArcs > maxTotalArcs) maxTotalArcs = totalArcs;
                if (ownerArcs == 1) slashFrames++;

                Assert.LessOrEqual(ownerArcs, 1, $"Mounted combo must never attach >1 active slash arc to hero at t={elapsed:F2}s!");
                Assert.LessOrEqual(totalArcs, 1, $"Mounted combo must never stack overlapping slash arcs on horseback at t={elapsed:F2}s!");

                if (!capturedSlash && ownerArcs == 1 && elapsed > 0.45f)
                {
                    CaptureLiveFrame(Camera.main, hud, "verify_playmode_mounted_slash.png");
                    capturedSlash = true;
                }
            }

            hud.SetSimulatedInput(false, Vector2.zero, false);
            Assert.Greater(slashFrames, 0, "Mounted melee swings must visibly spawn slash arcs.");
            Assert.AreEqual(1, maxOwnerArcs, "At least one mounted slash arc must actually spawn during horseback combo.");
            Assert.AreEqual(1, maxTotalArcs, "Mounted rapid combo must never stack multiple slash arcs simultaneously.");
            Assert.IsEmpty(_errors, "Console errors occurred during mounted slash test:\n" + string.Join("\n---\n", _errors));
        }

        private static IEnumerator WaitScaledSeconds(float scaledDuration, float maxRealtime)
        {
            float accum = 0f;
            float deadline = Time.realtimeSinceStartup + maxRealtime;
            while (accum < scaledDuration && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                accum += Time.deltaTime;
            }
        }

        private static IEnumerator WaitRealtimeFrames(float realtimeSeconds)
        {
            float deadline = Time.realtimeSinceStartup + realtimeSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            yield return null;
        }

        private static void CaptureLiveFrame(Camera cam, MobileTouchHUD hud, string fileName)
        {
            if (cam == null) return;
            Canvas canvas = hud != null ? hud.HudCanvas : null;
            RenderMode prevMode = canvas != null ? canvas.renderMode : RenderMode.ScreenSpaceOverlay;
            Camera prevWorldCam = canvas != null ? canvas.worldCamera : null;

            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1.0f;
                Canvas.ForceUpdateCanvases();
            }

            BattleGrassRenderer[] grassFields = Object.FindObjectsByType<BattleGrassRenderer>();
            var crowd = Object.FindAnyObjectByType<SoldierCrowdManager>();
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            for (int i = 0; i < grassFields.Length; i++) grassFields[i]?.RenderAll(cam);
            if (crowd != null) crowd.RenderAll(cam);
            cam.Render();
            RenderTexture.active = rt;

            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.Destroy(rt);

            string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", fileName));
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);

            if (canvas != null)
            {
                canvas.renderMode = prevMode;
                canvas.worldCamera = prevWorldCam;
                Canvas.ForceUpdateCanvases();
            }
            Debug.Log($"[PlayModeVerify] Saved {outPath}");
        }
    }
}

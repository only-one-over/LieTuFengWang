using System.Collections;
using System.IO;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.City;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RiverMarch.Tests
{
    public sealed class CityScenePlayModeTests
    {
        private const string LabKey = "RiverMarch.Lab.1.current";
        private string _savedLab;
        private string _savedLayout;

        [SetUp]
        public void SaveCityLayout()
        {
            _savedLab = PlayerPrefs.HasKey(LabKey) ? PlayerPrefs.GetString(LabKey) : null;
            _savedLayout = PlayerPrefs.HasKey(CitySandboxStorage.PrefKey)
                ? PlayerPrefs.GetString(CitySandboxStorage.PrefKey) : null;
        }

        [TearDown]
        public void RestoreCityLayout()
        {
            var runtime = CampaignRuntime.FindExisting();
            if (runtime && runtime.PendingBattle?.Lab != null) runtime.ClearPendingBattle();
            if (_savedLab == null) PlayerPrefs.DeleteKey(LabKey);
            else PlayerPrefs.SetString(LabKey, _savedLab);
            if (_savedLayout == null) CitySandboxStorage.Clear();
            else PlayerPrefs.SetString(CitySandboxStorage.PrefKey, _savedLayout);
            PlayerPrefs.Save();
        }

        private static void CheckCityRendering()
        {
            var quality = Object.FindAnyObjectByType<QualityManager>();
            Assert.IsNotNull(quality);
            var original = quality.CurrentTier;
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var data = Camera.main.GetComponent<UniversalAdditionalCameraData>();
            var distances = new[] { 60f, 95f, 120f, 135f };
            try
            {
                for (int i = 0; i < distances.Length; i++)
                {
                    quality.ApplyTier((MobileQualityTier)i);
                    Assert.AreEqual(distances[i], pipeline.shadowDistance, .1f);
                    Assert.AreEqual(i == 0 ? AntialiasingMode.FastApproximateAntialiasing :
                        AntialiasingMode.SubpixelMorphologicalAntiAliasing, data.antialiasing);
                }
            }
            finally { quality.ApplyTier(original); }

            var wear = Object.FindAnyObjectByType<CityGroundWear>();
            Assert.IsNotNull(wear);
            var props = new MaterialPropertyBlock();
            wear.GetComponent<MeshRenderer>().GetPropertyBlock(props);
            var map = (Texture2D)props.GetTexture("_WearMap");
            Assert.IsNotNull(map);
            var pixels = map.GetPixels32();
            Assert.IsTrue(System.Array.Exists(pixels, p => p.r > 0), "No road wear");
            Assert.IsTrue(System.Array.Exists(pixels, p => p.g > 0), "No foundations");
            Assert.AreEqual(0, pixels[0].r + pixels[0].g);
        }

        [UnityTest]
        public IEnumerator CityBuilder_TopDown_ReversibleBatch_And_WalkIn3D_Capture()
        {
            SceneManager.LoadScene(CitySceneController.SceneName);
            yield return null;
            yield return null;

            var ctrl = Object.FindAnyObjectByType<CitySceneController>();
            Assert.IsNotNull(ctrl, "CitySceneController missing in CityBuilder scene.");
            Assert.AreEqual(CityViewMode.BuildTopDown, ctrl.Mode);
            CheckCityRendering();

            // Show a ballista range ring on top-down shot so green range + red blind zone are visually verified!
            ctrl.ShowRangeRing(new Vector3(22f, 0f, 0f), 34f, 6f);
            ctrl.UpdateSiegePrediction();
            yield return null;
            CaptureCamera(Camera.main, "verify_city_builder_topdown.png");

            // Capture original shadowDistance
            float origShadow = (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset)?.shadowDistance ?? -1f;

            // Enter 3D walk-in (reversible chunk batching!)
            ctrl.EnterWalkIn3D(instant: true);
            yield return null;
            int firstRebuilt = ctrl.LastBatchRebuildCount;
            Assert.Greater(firstRebuilt, 0, "Expected dirty chunks batched on first 3D entry.");
            Assert.Greater(ctrl.ActiveBatchMeshCount, 0, "Expected combined batch meshes.");
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpIn)
                Assert.LessOrEqual(urpIn.shadowDistance, CitySceneController.WalkInShadowDistance + 0.1f, "Mobile shadow distance should tighten to 45m in 3D view.");
            CaptureCamera(Camera.main, "verify_city_walkin_3d.png");

            // Additional multi-angle real GPU walk-in captures to visually inspect open double doors,
            // flanking gate guards, grand HQ keep + street props, and multi-part fenced farm fields!
            Camera wCam = Camera.main;
            Vector3 savedWPos = wCam.transform.position;
            Quaternion savedWRot = wCam.transform.rotation;
            // 1. Looking back at the open South Outer Gatehouse & sunlit flanking Gate Guards (verify zero door poking above bridge!)
            wCam.transform.position = new Vector3(-2.5f, 3.8f, -63.5f);
            wCam.transform.LookAt(new Vector3(0f, 3.2f, -79.5f));
            CaptureCamera(wCam, "verify_city_walkin_southgate_lookback.png");
            // 2. Central Plaza eye-level view of the Grand HQ Keep + banners/benches/planters + inner avenue
            wCam.transform.position = new Vector3(-8.5f, 5.5f, -20.5f);
            wCam.transform.LookAt(new Vector3(0f, 4.2f, 0f));
            CaptureCamera(wCam, "verify_city_walkin_plaza_hq.png");
            // 3. West Farming District view of the multi-part furrowed fenced farm fields + windmills
            wCam.transform.position = new Vector3(-45f, 12.5f, -24f);
            wCam.transform.LookAt(new Vector3(-60f, 1.2f, -12f));
            CaptureCamera(wCam, "verify_city_walkin_farms.png");
            wCam.transform.SetPositionAndRotation(savedWPos, savedWRot);

            // Return to Top-Down Build -> re-enter 3D WITHOUT edits: MUST rebuild 0 chunks (reversible cache hit!)
            ctrl.EnterTopDownBuild(instant: true);
            yield return null;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpOut && origShadow > 0f)
                Assert.AreEqual(origShadow, urpOut.shadowDistance, 0.1f, "Shadow distance should restore when returning to build mode.");
            ctrl.EnterWalkIn3D(instant: true);
            yield return null;
            Assert.AreEqual(0, ctrl.LastBatchRebuildCount, "Unmodified chunks must NOT rebuild on repeat 3D entry.");

            // Mark exactly 1 chunk dirty -> MUST rebuild ONLY that 1 chunk!
            ctrl.Layout.Chunks[0].MarkDirty();
            ctrl.EnterTopDownBuild(instant: true);
            ctrl.EnterWalkIn3D(instant: true);
            yield return null;
            Assert.AreEqual(1, ctrl.LastBatchRebuildCount, "Expected ONLY the 1 dirty chunk to rebuild.");

            // Verify peaceful open gates + 2 stationary guards per gate + citizens + peddlers + Tier-3 tavern recruits!
            Assert.Greater(ctrl.OpenGateCount, 0, "Peaceful city visit must automatically open all gate portcullises.");
            Assert.AreEqual(ctrl.OpenGateCount * 2, ctrl.GateGuardCount, "Each open city gate must spawn exactly 2 stationary guards.");
            Assert.Greater(ctrl.CitizenCount, 0, "City should contain interactive citizens.");
            Assert.Greater(ctrl.PeddlerCount, 0, "City with market stalls should contain interactive peddlers.");
            Assert.Greater(ctrl.TavernRecruitCount, 0, "Tier-3 city with intact tavern must spawn recruitable family members.");

            // Verify dialogues open & close cleanly for GateGuard, Citizen, Peddler, and Tier-3 ClanRecruit
            foreach (var role in new[] { RiverMarch.Dialogue.CityNpcRole.GateGuard, RiverMarch.Dialogue.CityNpcRole.Citizen, RiverMarch.Dialogue.CityNpcRole.Peddler, RiverMarch.Dialogue.CityNpcRole.ClanRecruit })
            {
                Assert.IsTrue(ctrl.InteractWithNpcRole(role), $"Expected interactive NPC for role {role}.");
                Assert.IsTrue(ctrl.Dialogue != null && ctrl.Dialogue.IsOpen, $"Dialogue theater must open for {role}.");
                ctrl.Dialogue.Close();
                yield return null;
                Assert.IsFalse(ctrl.Dialogue.IsOpen);
            }

            Debug.Log($"[CityScenePlayModeTests] PASS: firstRebuilt={firstRebuilt}, batchMeshes={ctrl.ActiveBatchMeshCount}, awakeNpcs={ctrl.ActiveNpcCount}");
        }

        [UnityTest]
        public IEnumerator ModularCitySiege_ReplacesLegacyGatehouse_And_Captures()
        {
            CitySandboxStorage.Clear();
            var plan = new LabPlan
            {
                map = BattleFieldKind.Siege,
                citySiegeSim = true,
                blue = Roster.Create(18, 4, 8),
                red = Roster.Create(20, 2, 8)
            };
            plan.Launch();
            yield return null;
            yield return null;
            yield return null;

            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice, "BattleVerticalSlice missing in MobileBattleSlice.");
            Assert.IsNotNull(slice.ActiveCitySiege, "ActiveCitySiege MUST be active in modular city siege sim.");
            Assert.IsNull(slice.ActiveSiege, "Legacy SiegeController gatehouse MUST be completely removed in modular city siege sim!");
            Assert.IsNull(GameObject.Find("SiegePortcullis_Active"), "Legacy portcullis MUST NOT exist.");
            Assert.IsNotNull(GameObject.Find("ModularCitySiegeEnv"), "ModularCitySiegeEnv root must be present.");
            CheckCityRendering();

            // Frame the Tier-3 Double-Walled Capital City from 3 distinct showcase angles!
            Camera cam = Camera.main;
            Vector3 oldPos = cam.transform.position;
            Quaternion oldRot = cam.transform.rotation;

            // 1. Full Tier-3 double-wall overview (inner + outer rings, 8 twin-tower gates, all districts, trees & mountains!)
            cam.transform.position = new Vector3(-86f, 118f, -138f);
            cam.transform.LookAt(new Vector3(0f, 4f, -8f));
            CaptureCamera(cam, "verify_city_siege_battle.png");
            CaptureCamera(cam, "verify_tier3_overview.png");

            // 2. South Outer Twin-Tower Gatehouse + barricades + boulevard trees + catapults!
            cam.transform.position = new Vector3(-18f, 14f, -104f);
            cam.transform.LookAt(new Vector3(0f, 4.5f, -76f));
            CaptureCamera(cam, "verify_city_gatehouse_closeup.png");
            CaptureCamera(cam, "verify_tier3_outer_gate.png");

            // 3. Inner Citadel closeup (HQ keep Lv3, plaza well/trees, market, barracks, smithy, ballistas!)
            cam.transform.position = new Vector3(-24f, 22f, -28f);
            cam.transform.LookAt(new Vector3(0f, 4f, 0f));
            CaptureCamera(cam, "verify_tier3_inner_citadel.png");

            // 4. Courtyard view of thickened South Outer Wall: wide stone wall_stairs + wall-mounted catapult + arrow tower + archers!
            cam.transform.position = new Vector3(-16f, 15f, -52f);
            cam.transform.LookAt(new Vector3(-23f, 5.2f, -79f));
            CaptureCamera(cam, "verify_tier3_wall_archers.png");

            // 5. Dramatic South Field Siege Engines view: Battering Ram + Siege Tower + Scaling Ladder + Wall Ballistas + Hot Oil Gate!
            cam.transform.position = new Vector3(-34f, 18f, -112f);
            cam.transform.LookAt(new Vector3(2f, 4.5f, -84f));
            CaptureCamera(cam, "verify_tier3_siege_engines.png");

            cam.transform.SetPositionAndRotation(oldPos, oldRot);

            Assert.AreEqual(3, slice.ActiveCitySiege.Layout.Summary.cityTier, "Default v6 sandbox city must be Tier 3!");
            Assert.GreaterOrEqual(slice.ActiveCitySiege.ActiveTowerCount, 10, "Tier-3 capital must have wall-mounted Arrow + Catapult towers!");
            Assert.AreEqual(31.5f, slice.ActiveCitySiege.ResolveDef("tower_catapult").attackInterval, 0.01f, "Catapult reload must be 31.5s in built CityBuildingCatalog.asset!");
            Assert.GreaterOrEqual(BattleTerrainHeight.GateCenters.Count, 8, "Tier-3 double-walled capital must have 8 gates (4 inner + 4 outer)!");
            Assert.AreEqual(4, BattleTerrainHeight.WallRamps.Count, "Tier-3 capital must register 4 walkable stone stairs (2 outer + 2 inner)!");
            Assert.GreaterOrEqual(BattleTerrainHeight.WallDecks.Count, 100, "Tier-3 capital must register continuous WallDecks across walls & gate bridges!");

            // Assert ZERO enabled PhysX Colliders on CityBuildings (otherwise Hero CharacterController slams into invisible wall_stairs box!)
            GameObject cityBuildings = GameObject.Find("CityBuildings");
            Assert.IsNotNull(cityBuildings);
            int enabledCols = 0;
            foreach (var c in cityBuildings.GetComponentsInChildren<Collider>(true))
                if (c.enabled) enabledCols++;
            Assert.AreEqual(0, enabledCols, "CityBuildings must disable editor-selection BoxColliders in siege so CharacterController climbs wall_stairs smoothly!");

            // Simulate hero walking straight up the inner-west wall_stairs (-11, -31.9 -> -38.1 -> -39) onto the 6.00m wall deck!
            bool simWall = false, simRamp = false;
            Vector3 climbPos = new(-11f, 0f, -32.2f);
            bool onStair = BattleTerrainHeight.TryStepWallNavigation(ref climbPos, 0.55f, isMounted: false, ref simWall, ref simRamp);
            Assert.IsTrue(onStair && simRamp, "Hero must enter inner south stair bottom smoothly.");
            climbPos.z = -35.0f;
            BattleTerrainHeight.TryStepWallNavigation(ref climbPos, 0.55f, isMounted: false, ref simWall, ref simRamp);
            Assert.AreEqual(3.0f, climbPos.y, 0.15f, "Mid-stair elevation should be ~3.0m.");
            climbPos.z = -39.0f;
            Assert.IsTrue(BattleTerrainHeight.TryStepWallNavigation(ref climbPos, 0.55f, isMounted: false, ref simWall, ref simRamp));
            Assert.IsTrue(simWall, "Hero stepping off stair top must stand atop WallDeck!");
            Assert.AreEqual(6.00f, climbPos.y, 0.05f, "Wall deck top must be flush at 6.00m!");

            int wallArchers = 0;
            for (int i = 0; i < slice.AllSoldiers.Count; i++)
                if (slice.AllSoldiers[i] != null && slice.AllSoldiers[i].IsOnWall && slice.AllSoldiers[i].transform.position.y >= 5.5f)
                    wallArchers++;
            Assert.GreaterOrEqual(wallArchers, 4, "Defending archers MUST be deployed atop thickened 6.00m south walls!");

            // Start fighting (exit Deployment pause!) and confirm outer defense towers/catapults ACTUALLY fire!
            slice.Tactical?.StartFighting();
            Time.timeScale = 1f;
            float waited = 0f;
            while (waited < 1.5f && slice.TowerShotsFired == 0)
            {
                yield return null;
                waited += Time.deltaTime;
            }
            Assert.Greater(slice.TowerShotsFired, 0, "Tier-3 defense towers MUST actively fire at attackers outside south outer gate!");

            // Verify destroying a wall section kills everything standing atop it AND leaves ZERO CityRuin_* rubble!
            var anyOuterWall = slice.ActiveCitySiege.Layout.FindAtCell(-10, -40, slice.ActiveCitySiege.ResolveDef);
            int beforeGates = BattleTerrainHeight.GateCenters.Count;
            if (anyOuterWall != null)
            {
                Vector3 wallTopPos = CityLayoutState.CellToWorldCenter(anyOuterWall.gridX, anyOuterWall.gridZ);
                wallTopPos.y = 6.00f;
                BattleSoldier victim = null;
                for (int i = 0; i < slice.AllSoldiers.Count; i++)
                {
                    var s = slice.AllSoldiers[i];
                    if (s != null && s.IsAlive && s.IsOnWall) { victim = s; break; }
                }
                if (victim != null)
                    victim.PlaceOnWall(wallTopPos, Quaternion.identity);

                slice.ActiveCitySiege.DamageBuilding(anyOuterWall.uid, anyOuterWall.hp + 100f, FactionId.Shu);
                Assert.AreEqual(BuildingState.Ruined, anyOuterWall.state);
                Assert.AreEqual(beforeGates + 1, BattleTerrainHeight.GateCenters.Count, "Ruined outer wall must register a breach waypoint!");
                Assert.IsNull(GameObject.Find($"CityRuin_{anyOuterWall.uid}_{anyOuterWall.buildingDefId}"), "Collapsed wall MUST leave ZERO rubble!");
                if (victim != null)
                    Assert.IsFalse(victim.IsAlive, "Soldier standing atop collapsed wall MUST die immediately!");
            }

            // Verify standalone Catapult/Ram troops are deprecated & removed from promotions,
            // and wall-mounted catapults are operated by killable human Siege Crew ("器械手")!
            Assert.IsTrue(CampaignCatalog.Units[(int)TroopKind.Catapult].Deprecated, "TroopKind.Catapult must be deprecated.");
            Assert.IsTrue(CampaignCatalog.Units[(int)TroopKind.Ram].Deprecated, "TroopKind.Ram must be deprecated.");
            foreach (var pr in CampaignCatalog.Promotions)
                Assert.IsTrue(pr.To != TroopKind.Catapult && pr.To != TroopKind.Ram, "Deprecated siege troops must not appear in Promotions.");
            Assert.GreaterOrEqual(slice.TowerCrewCount, 6, "All Tier-3 wall catapults & ballistas must have human Siege Crew operators!");
            Assert.AreEqual(2, slice.ActiveSiegeEngineCount, "Siege battle must deploy Rammer + Siege Tower (no standalone simple ladder)!");
            Assert.Greater(BattleTerrainHeight.BuildingBoxes.Count, 5, "Solid city buildings must register rectangular 2D OBB BuildingBoxes!");

            // Verify Siege_Rammer & Siege_Tower face +Z cleanly (NO 90deg sideways bug!) and expose spin-ready wheels + wooden boarding ladder!
            GameObject ramGo = slice.GetSiegeEngineObject("rammer");
            GameObject towerGo = slice.GetSiegeEngineObject("siege_tower");
            GameObject ladderGo = slice.GetSiegeEngineObject("ladder");
            Assert.IsNotNull(ramGo);
            Assert.IsNotNull(towerGo);
            Assert.IsNull(ladderGo, "Standalone simple scaling ladder must not spawn.");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, towerGo.transform.Find("Visual").localEulerAngles.y), 1f, "Siege_Tower must face +Z (not 90deg sideways!).");
            Assert.IsNotNull(towerGo.transform.Find("TowerBoardingLadder"), "Siege_Tower must include a visible wooden boarding ladder!");
            int ramWheels = 0, towerWheels = 0;
            foreach (var t in ramGo.GetComponentsInChildren<Transform>(true)) if (t.name.Contains("Wheel")) ramWheels++;
            foreach (var t in towerGo.GetComponentsInChildren<Transform>(true)) if (t.name.Contains("Wheel")) towerWheels++;
            Assert.AreEqual(6, ramWheels, "Siege_Rammer must expose all 6 spin-ready wheels.");
            Assert.AreEqual(3, towerWheels, "Siege_Tower must expose all 3 spin-ready wheel axles.");

            // Verify crew scaling curves strictly increase from 1..6 and cap at 6!
            Assert.AreEqual(0f, BattleVerticalSlice.ComputeSiegeCrewSpeedMult(0), 0.001f);
            Assert.Greater(BattleVerticalSlice.ComputeSiegeCrewSpeedMult(6), BattleVerticalSlice.ComputeSiegeCrewSpeedMult(1));
            Assert.AreEqual(BattleVerticalSlice.ComputeSiegeCrewSpeedMult(6), BattleVerticalSlice.ComputeSiegeCrewSpeedMult(12), 0.001f);
            Assert.Greater(BattleVerticalSlice.ComputeRammerSlamDamage(6), BattleVerticalSlice.ComputeRammerSlamDamage(1));
            Assert.AreEqual(BattleVerticalSlice.ComputeRammerSlamDamage(6), BattleVerticalSlice.ComputeRammerSlamDamage(12), 0.001f);
            Assert.Less(BattleVerticalSlice.ComputeRammerInterval(6), BattleVerticalSlice.ComputeRammerInterval(1));

            // Verify pre-battle siege engine repositioning API works across expanded wide zone & rejects placement inside city walls!
            Assert.IsFalse(slice.PlaceOrMoveSiegeEngine("rammer", new Vector3(0f, 0f, -10f), out _), "Must reject deploying siege engines inside city walls.");
            Assert.IsTrue(slice.PlaceOrMoveSiegeEngine("siege_tower", new Vector3(-52f, 0f, -120f), out _), "Must allow repositioning siege tower across expanded wide exterior zone.");
            slice.ResetSiegeEnginePositions();

            // Verify broken south outer gate destroys wooden door cleanly with ZERO vertical rubble pillar left behind!
            var southGate = slice.ActiveCitySiege.Layout.FindAtCell(0, -40, slice.ActiveCitySiege.ResolveDef);
            if (southGate != null)
            {
                slice.ActiveCitySiege.DamageBuilding(southGate.uid, southGate.hp + 500f, FactionId.Shu);
                Assert.AreEqual(BuildingState.Ruined, southGate.state);
                Assert.IsNull(GameObject.Find($"CityRuin_{southGate.uid}_gate_main"), "Broken gate MUST NOT spawn a vertical rubble pillar blocking the road!");
                Vector3 testPass = new(0f, 0f, -79f);
                BattleTerrainHeight.ResolveWallBoxes(ref testPass, 0.55f, isAttacker: true);
                Assert.AreEqual(0f, testPass.x, 0.01f, "Broken gate archway must be completely open for rams and cavalry!");
                Assert.AreEqual(-79f, testPass.z, 0.01f, "Broken gate archway must be completely open for rams and cavalry!");
                cam.transform.position = new Vector3(-12f, 12f, -104f);
                cam.transform.LookAt(new Vector3(0f, 3.5f, -79f));
                CaptureCamera(cam, "verify_tier3_gate_broken.png");
                cam.transform.SetPositionAndRotation(oldPos, oldRot);
            }

            // Verify destroyed spike barricade vanishes cleanly with ZERO rubble pile spawned!
            var anyBarricade = slice.ActiveCitySiege.Layout.FindAtCell(-2, -42, slice.ActiveCitySiege.ResolveDef);
            if (anyBarricade != null)
            {
                slice.ActiveCitySiege.DamageBuilding(anyBarricade.uid, anyBarricade.hp + 100f, FactionId.Shu);
                Assert.AreEqual(BuildingState.Ruined, anyBarricade.state);
                Assert.IsNull(GameObject.Find($"CityB_{anyBarricade.uid}_barricade_spike"), "Destroyed barricade must disappear immediately.");
                Assert.IsNull(GameObject.Find($"CityRuin_{anyBarricade.uid}_barricade_spike"), "Destroyed barricade must NOT spawn a rubble pile.");
            }

            Debug.Log($"[CityScenePlayModeTests] TIER3 SIEGE PASS: tier={slice.ActiveCitySiege.Layout.Summary.cityTier}, spawners={slice.ActiveCitySiege.IntactSpawnerCount}, towers={slice.ActiveCitySiege.ActiveTowerCount}, towerShots={slice.TowerShotsFired}, wallBoxes={BattleTerrainHeight.WallBoxes.Count}, wallDecks={BattleTerrainHeight.WallDecks.Count}, wallRamps={BattleTerrainHeight.WallRamps.Count}, wallArchers={wallArchers}, gates={BattleTerrainHeight.GateCenters.Count}, garrison={slice.ActiveCitySiege.Layout.Summary.garrisonPool}");
        }

        private static void CaptureCamera(Camera cam, string fileName)
        {
            if (cam == null) return;
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var prevRt = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            cam.targetTexture = prevRt;
            RenderTexture.active = prevActive;
            string outPath = Path.Combine(Directory.GetCurrentDirectory(), fileName);
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Object.Destroy(rt);
        }
    }
}

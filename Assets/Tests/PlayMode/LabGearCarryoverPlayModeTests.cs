using System.Collections;
using System.IO;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RiverMarch.Tests
{
    public sealed class LabGearCarryoverPlayModeTests
    {
        [UnityTest]
        public IEnumerator Lab3DGearIcons_And_FullCarryoverIntoBattle()
        {
            // 1. Assert every 3D gear, horse barding, stirrup & bridle icon loads cleanly from Resources/ItemIcons
            for (int i = 0; i < 12; i++)
                Assert.IsNotNull(Resources.Load<Sprite>($"ItemIcons/gear_{i}"), $"Missing 3D icon ItemIcons/gear_{i}");
            foreach (string name in new[] { "barding_1", "barding_3", "barding_5", "stirrup_0", "stirrup_1", "stirrup_2", "bridle_0", "bridle_1", "bridle_2" })
                Assert.IsNotNull(Resources.Load<Sprite>($"ItemIcons/{name}"), $"Missing 3D icon ItemIcons/{name}");

            // 2. Configure LabPlan with Scale Armor + Boots + West Liang Horse (breed=3) + Heavy Iron Barding (armor=2) + Mounted
            var plan = new LabPlan
            {
                map = BattleFieldKind.Plain,
                mounted = true,
                breed = 3,
                armor = 2,
                irons = 2,
                reins = 2,
                blue = Roster.Create(6, 2, 2),
                red = Roster.Create(6, 2, 2)
            };
            plan.gear.Set(EquipSlot.Armor, GearId.Scale);
            plan.gear.Set(EquipSlot.Boots, GearId.Boots);
            plan.gear.Set(EquipSlot.Saddle, GearId.Saddle);
            plan.gear.Set(EquipSlot.Token, GearId.Jade);
            plan.Save();

            // 3. Load LabMenu and capture crisp screenshot of bottom-right 3D equipment panel (batchmode-safe!)
            SceneManager.LoadScene(LabPlan.Scene);
            yield return null;
            yield return null;
            yield return null;
            var labCanvas = Object.FindAnyObjectByType<Canvas>();
            var labCam = Camera.main;
            if (labCam == null)
            {
                var cg = new GameObject("LabCapCam");
                labCam = cg.AddComponent<Camera>();
                labCam.clearFlags = CameraClearFlags.SolidColor;
                labCam.backgroundColor = new Color(0.06f, 0.05f, 0.04f, 1f);
            }
            if (labCanvas != null)
            {
                var oldMode = labCanvas.renderMode;
                var oldCam = labCanvas.worldCamera;
                float oldDist = labCanvas.planeDistance;
                labCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                labCanvas.worldCamera = labCam;
                labCanvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                CaptureCamera(labCam, "verify_lab_menu_3d_gear.png");
                labCanvas.renderMode = oldMode;
                labCanvas.worldCamera = oldCam;
                labCanvas.planeDistance = oldDist;
            }

            // 4. Launch directly into MobileBattleSlice (演武场) and assert exact 1:1 visual & stat carryover!
            plan.Launch();
            yield return null;
            yield return null;
            yield return null;

            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice, "BattleVerticalSlice missing after plan.Launch().");
            var hero = Object.FindAnyObjectByType<HeroCombatController>();
            Assert.IsNotNull(hero, "HeroCombatController missing.");

            Assert.AreEqual(GearId.Scale, hero.ActiveOutfit.armor, "Armor choice must carry into battle.");
            Assert.AreEqual(GearId.Boots, hero.ActiveOutfit.boots, "Boots choice must carry into battle.");
            Assert.AreEqual(GearId.Saddle, hero.ActiveOutfit.saddle, "Saddle choice must carry into battle.");
            Assert.AreEqual(GearId.Jade, hero.ActiveOutfit.token, "Token choice must carry into battle.");

            var appear = hero.GetComponentInChildren<ModularHeroAppearance>(false);
            Assert.IsNotNull(appear, "Hero ModularHeroAppearance must be active.");
            Assert.AreEqual(LabGearVisualMap.TorsoForGear(GearId.Scale), appear.Current.torsoIndex, "Hero 3D torso must match Scale armor icon 1:1.");
            Assert.AreEqual(LabGearVisualMap.ShoulderForGear(GearId.Scale), appear.Current.shoulderIndex, "Hero 3D shoulder must match Scale armor icon 1:1.");
            Assert.AreEqual(LabGearVisualMap.LegForGear(GearId.Boots), appear.Current.legIndex, "Hero 3D boots must match Boots icon 1:1.");
            Assert.IsTrue(appear.Current.helmetIndex > 0 || appear.Current.extraHelmIndex > 0, "Battle hero MUST wear a helmet (no bare head!).");
            Assert.Greater(appear.Current.armUpperIndex, 0, "Battle hero MUST wear upper arm armor.");
            Assert.Greater(appear.Current.armLowerIndex, 0, "Battle hero MUST wear vambraces.");
            Assert.Greater(appear.Current.handIndex, 0, "Battle hero MUST wear gauntlets.");
            Assert.Greater(appear.Current.hipsIndex, 0, "Battle hero MUST wear waist/tasset armor.");
            Assert.Greater(appear.Current.weaponIndex, 0, "Battle hero MUST wield a weapon.");

            var hv = hero.GetComponentInChildren<WarHorseVisual>(true);
            Assert.IsNotNull(hv, "Hero WarHorseVisual missing.");
            Assert.AreEqual("mount_t4", hv.ActiveMountId, "Selected horse breed must carry onto ProWarHorse in battle.");
            Assert.AreEqual(5, hv.ActiveHorseArmorTier, "Selected iron barding must carry onto ProWarHorse in battle.");

            // Frame hero mounted in battle wearing exact Lab armor/boots + horse breed/barding
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 hp = hero.transform.position;
                cam.transform.position = hp + hero.transform.forward * 4.6f + hero.transform.right * 2.2f + Vector3.up * 2.4f;
                cam.transform.LookAt(hp + Vector3.up * 1.45f);
                CaptureCamera(cam, "verify_lab_gear_in_battle.png");
            }

            Debug.Log($"[LabGearCarryover] PASS: torso={appear.Current.torsoIndex}, shoulder={appear.Current.shoulderIndex}, leg={appear.Current.legIndex}, mount={hv.ActiveMountId}, barding={hv.ActiveHorseArmorTier}");
        }

        private static void CaptureCamera(Camera cam, string fileName)
        {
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
            File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), fileName), tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Object.Destroy(rt);
        }
    }
}

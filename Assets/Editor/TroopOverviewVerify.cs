using System.IO;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RiverMarch.Editor
{
    public static class TroopOverviewVerify
    {
        private static void SaveShot(Canvas canvas, Camera cam, string fileName)
        {
            var prevMode = canvas.renderMode;
            var prevCam = canvas.worldCamera;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1.0f;
            Canvas.ForceUpdateCanvases();

            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            canvas.renderMode = prevMode;
            canvas.worldCamera = prevCam;
            Object.DestroyImmediate(rt);

            string outPng = Path.Combine(Directory.GetCurrentDirectory(), fileName);
            File.WriteAllBytes(outPng, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log("[TroopOverviewVerify] Saved " + outPng);
        }

        public static void CaptureOverview()
        {
            // Logic verification of modular gear rules
            var t = new CustomTroopDef { name = "校验兵", personTier = 1, freeMode = false, hasModularGear = true };
            t.weaponIndex = 28; // Special halberd (should downgrade under standard P1!)
            t.shieldIndex = 5;  // Shield with 2H weapon (should clear!)
            bool clampedStd = t.ClampEquipToTier();
            Debug.Log($"[ModularGearCheck] Std P1 SpecialHalberd+Shield -> clamped={clampedStd}, wep={t.weaponIndex}, shd={t.shieldIndex}");

            t.freeMode = true;
            t.weaponIndex = 28; // Special halberd (allowed in free mode!)
            t.shieldIndex = 5;  // Shield MUST STILL clear on 2H!
            t.helmetIndex = 7;
            t.armUpperIndex = 5;
            t.handIndex = 4;
            t.ClampEquipToTier();
            var bFree = t.SyncFromEquipment(updateLook: false);
            Debug.Log($"[ModularGearCheck] Free P1 SpecialHalberd+Shield -> wep={t.weaponIndex}, shd={t.shieldIndex}, helm={t.helmetIndex}, armU={t.armUpperIndex}, hand={t.handIndex}, hp={bFree.FinalHp}, atk={bFree.FinalDamage}, def={bFree.FinalDefense}, w={bFree.TotalWeight:F1}");

            EditorSceneManager.OpenScene("Assets/Scenes/TroopForge.unity", OpenSceneMode.Single);
            var ctrl = Object.FindAnyObjectByType<TroopForgeController>();
            if (ctrl == null)
            {
                Debug.LogError("[TroopOverviewVerify] TroopForgeController not found in TroopForge scene.");
                return;
            }
            ctrl.BuildUiForPreview();
            SaveShot(ctrl.ForgeCanvas, Camera.main, "verify_troop_editor_armed.png");
            var selectTab = typeof(TroopForgeController).GetMethod("SelectTab", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            selectTab?.Invoke(ctrl, new object[] { 1 });
            SaveShot(ctrl.ForgeCanvas, Camera.main, "verify_troop_editor_head.png");
            selectTab?.Invoke(ctrl, new object[] { 2 });
            SaveShot(ctrl.ForgeCanvas, Camera.main, "verify_troop_editor_arms.png");
            ctrl.OpenOverview();
            SaveShot(ctrl.ForgeCanvas, Camera.main, "verify_troop_overview.png");
        }
    }
}

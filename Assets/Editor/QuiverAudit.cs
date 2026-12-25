using System.IO;
using System.Reflection;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RiverMarch.Editor
{
    public static class QuiverAudit
    {
        public static void InspectAndCapture()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/TroopForge.unity", OpenSceneMode.Single);
            var hero = Object.FindAnyObjectByType<ModularHeroAppearance>();
            if (hero == null)
            {
                Debug.LogError("[QuiverAudit] ModularHeroAppearance not found.");
                return;
            }
            hero.EnsureIndexed();
            var r = new ModularHeroRecipe { torsoIndex = 1, helmetIndex = 0, backIndex = 0, extraBackIndex = 1, weaponIndex = 19, shieldIndex = 0 };
            hero.Apply(r);
            hero.EnsureIdlePose();

            var fSpine = typeof(ModularHeroAppearance).GetField("_spineBone", BindingFlags.NonPublic | BindingFlags.Instance);
            var fBack = typeof(ModularHeroAppearance).GetField("_activeExtraBack", BindingFlags.NonPublic | BindingFlags.Instance);
            Transform spine = fSpine?.GetValue(hero) as Transform;
            GameObject backObj = fBack?.GetValue(hero) as GameObject;

            Debug.Log($"[QuiverAudit] hero.fwd={hero.transform.forward}, right={hero.transform.right}, up={hero.transform.up}");
            if (spine != null)
            {
                Debug.Log($"[QuiverAudit] spine={spine.name} pos={spine.position:F3} localPosToHero={hero.transform.InverseTransformPoint(spine.position):F3}");
                Debug.Log($"[QuiverAudit] spine.axes in hero space: R={hero.transform.InverseTransformDirection(spine.right):F3}, U={hero.transform.InverseTransformDirection(spine.up):F3}, F={hero.transform.InverseTransformDirection(spine.forward):F3}");
            }
            if (backObj != null)
            {
                var mr = backObj.GetComponentInChildren<Renderer>();
                Debug.Log($"[QuiverAudit] activeExtraBack posInHero={hero.transform.InverseTransformPoint(backObj.transform.position):F3}, boundsCenterInHero={(mr != null ? hero.transform.InverseTransformPoint(mr.bounds.center).ToString("F3") : "none")}");
            }

            if (hero.extraBacks != null)
            {
                for (int i = 0; i < hero.extraBacks.Length; i++)
                {
                    var pf = hero.extraBacks[i];
                    if (pf == null) continue;
                    var mf = pf.GetComponentInChildren<MeshFilter>(true);
                    if (mf != null && mf.sharedMesh != null)
                    {
                        var b = mf.sharedMesh.bounds;
                        Debug.Log($"[QuiverAudit] Quiver[{i}]={pf.name} localScale={pf.transform.localScale:F3} meshCenter={b.center:F3} meshSize={b.size:F3} min={b.min:F3} max={b.max:F3}");
                    }
                }
            }

            // Capture 2x2 verification sheet: top = Quiver 1 (rear, side), bottom = Quiver 2 (rear, side)
            CaptureSheet(hero, Path.Combine(Directory.GetCurrentDirectory(), "verify_quiver_audit.png"));
        }

        private static void CaptureSheet(ModularHeroAppearance hero, string outPath)
        {
            const int w = 512, h = 512;
            var camGo = new GameObject("__QuiverCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 30f;

            Vector3 center = hero.transform.position + Vector3.up * 1.22f;
            Vector3 fwd = hero.transform.forward;
            Vector3 right = hero.transform.right;

            var texOut = new Texture2D(w * 2, h * 2, TextureFormat.RGB24, false);
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            cam.targetTexture = rt;

            for (int q = 1; q <= 2; q++)
            {
                hero.Apply(new ModularHeroRecipe { torsoIndex = 1, helmetIndex = 0, backIndex = 0, extraBackIndex = q, weaponIndex = 19, shieldIndex = 0 });
                hero.EnsureIdlePose();
                int rowY = q == 1 ? h : 0; // ReadPixels y=0 is bottom

                cam.transform.position = center - fwd * 2.25f + Vector3.up * 0.08f;
                cam.transform.LookAt(center);
                cam.Render();
                RenderTexture.active = rt;
                texOut.ReadPixels(new Rect(0, 0, w, h), 0, rowY);

                cam.transform.position = center + right * 2.25f + Vector3.up * 0.08f;
                cam.transform.LookAt(center);
                cam.Render();
                RenderTexture.active = rt;
                texOut.ReadPixels(new Rect(0, 0, w, h), w, rowY);
            }

            texOut.Apply();
            cam.targetTexture = null;
            RenderTexture.active = prev;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);

            File.WriteAllBytes(outPath, texOut.EncodeToPNG());
            Object.DestroyImmediate(texOut);
            Debug.Log("[QuiverAudit] Saved " + outPath);
        }
    }
}

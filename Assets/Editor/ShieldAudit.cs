using System.IO;
using RiverMarch.Battle;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    public static class ShieldAudit
    {
        public static void RebuildAndInspect()
        {
            KevinIglesiasCombatSetup.SetupAll();
            UnifiedMovesetSetup.SetupAll();
            Inspect();
        }

        public static void Inspect()
        {
            // 1. Measure SM_Wep_Shield_01.asset used by T2_Shield
            var smMesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/ThirdParty/Synty/Generated/SM_Wep_Shield_01.asset");
            if (smMesh != null)
            {
                var b = smMesh.bounds;
                Debug.Log($"[ShieldAudit] T2 SM_Wep_Shield_01.asset: center={b.center:F3} size={b.size:F3} min={b.min:F3} max={b.max:F3}");
            }

            // 2. Measure ALL 10 shields in CustomHero.prefab
            var heroPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/ModularHero/CustomHero.prefab");
            var app = heroPf != null ? heroPf.GetComponent<ModularHeroAppearance>() : null;
            if (app != null && app.shields != null)
            {
                for (int i = 0; i < app.shields.Length; i++)
                {
                    var spf = app.shields[i];
                    if (spf == null) continue;
                    var mf = spf.GetComponentInChildren<MeshFilter>(true);
                    if (mf != null && mf.sharedMesh != null)
                    {
                        var b = mf.sharedMesh.bounds;
                        string lbl = app.shieldNames != null && i < app.shieldNames.Length ? app.shieldNames[i] : "?";
                        Debug.Log($"[ShieldAudit] HeroShield[{i + 1}] {lbl}: center={b.center:F3} size={b.size:F3} min={b.min:F3} max={b.max:F3}");
                    }
                }
            }

            // 3. Measure T2_Shield bones in guard_up
            var t2Pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab");
            var t2 = (GameObject)PrefabUtility.InstantiatePrefab(t2Pf);
            t2.transform.position = new Vector3(400, 200, 400);
            var anim = t2.GetComponentInChildren<Animator>(true);
            anim.Rebind();
            anim.Play("guard_up", 0, 0.25f);
            anim.Update(0f); anim.Update(0.02f);
            foreach (var smr in t2.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.forceMatrixRecalculationPerRender = true;

            var handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            var armL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var torso = anim.GetBoneTransform(HumanBodyBones.Chest);
            var shd = t2.GetComponentInChildren<MeshRenderer>(true);
            Transform shdT = null;
            foreach (var mr in t2.GetComponentsInChildren<MeshRenderer>(true))
                if (mr.name == "Weapon_Shield") shdT = mr.transform;

            Vector3 O = t2.transform.position;
            Debug.Log($"[ShieldAudit] T2 guard_up (hero space): handL={(handL.position - O):F3}, armL={(armL.position - O):F3}, chest={(torso.position - O):F3}");
            Debug.Log($"[ShieldAudit] T2 handL axes in hero: R={t2.transform.InverseTransformDirection(handL.right):F2} U={t2.transform.InverseTransformDirection(handL.up):F2} F={t2.transform.InverseTransformDirection(handL.forward):F2}");
            Debug.Log($"[ShieldAudit] T2 armL  axes in hero: R={t2.transform.InverseTransformDirection(armL.right):F2} U={t2.transform.InverseTransformDirection(armL.up):F2} F={t2.transform.InverseTransformDirection(armL.forward):F2}");
            if (shdT != null)
            {
                var mr = shdT.GetComponent<MeshRenderer>();
                Debug.Log($"[ShieldAudit] T2 Weapon_Shield boundsCenter={(mr.bounds.center - O):F3}, boundsSize={mr.bounds.size:F3}");
                Debug.Log($"[ShieldAudit] T2 Weapon_Shield axes in hero: R={t2.transform.InverseTransformDirection(shdT.right):F2} U={t2.transform.InverseTransformDirection(shdT.up):F2} F={t2.transform.InverseTransformDirection(shdT.forward):F2}");
                Debug.Log($"[ShieldAudit] T2 gap (shieldCenter - handL)={((mr.bounds.center - handL.position)):F3}");
            }

            // Capture 2x2 diagnostic sheet
            const int W = 440, H = 440;
            var sheet = new Texture2D(W * 2, H * 2, TextureFormat.RGB24, false);
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var lightGo = new GameObject("__ShdKey");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(1f, 0.94f, 0.85f);
            l.intensity = 1.6f;
            lightGo.transform.rotation = Quaternion.Euler(28f, -150f, 0f);
            var camGo = new GameObject("__ShdCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 32f;
            cam.targetTexture = rt;
            var prev = RenderTexture.active;

            // Top-left: T2 guard_up Front
            Vector3 c = O + Vector3.up * 1.05f;
            cam.transform.position = c + new Vector3(0.15f, 0.12f, 2.75f);
            cam.transform.LookAt(c);
            cam.Render(); RenderTexture.active = rt; sheet.ReadPixels(new Rect(0, 0, W, H), 0, H);

            // Top-right: T2 guard_up Left-Side (shield arm close-up!)
            cam.transform.position = c + new Vector3(2.25f, 0.18f, 0.75f);
            cam.transform.LookAt(c + new Vector3(0.15f, 0.08f, 0.25f));
            cam.Render(); RenderTexture.active = rt; sheet.ReadPixels(new Rect(0, 0, W, H), W, H);

            // Bottom-left: T2 walk + Layer 1 guard_up (what battle soldiers actually look like!)
            anim.Rebind();
            anim.Play("charge", 0, 0.30f);
            anim.SetLayerWeight(1, 0.90f);
            anim.Play("guard_up", 1, 0f);
            anim.Update(0f); anim.Update(0.02f);
            cam.transform.position = c + new Vector3(0.55f, 0.22f, 2.75f);
            cam.transform.LookAt(c);
            cam.Render(); RenderTexture.active = rt; sheet.ReadPixels(new Rect(0, 0, W, H), 0, 0);

            Object.DestroyImmediate(t2);

            // Bottom-right: CustomHero with Round Shield (#8) in guard_up/idle
            var hero = (GameObject)PrefabUtility.InstantiatePrefab(heroPf);
            hero.transform.position = O;
            var hap = hero.GetComponent<ModularHeroAppearance>();
            hap.Apply(new ModularHeroRecipe { torsoIndex = 3, helmetIndex = 1, weaponIndex = 1, shieldIndex = 8 });
            hap.EnsureIdlePose();
            var hAnim = hero.GetComponentInChildren<Animator>(true);
            hAnim.Play("idle", 0, 0.1f); hAnim.Update(0f); hAnim.Update(0.02f);
            foreach (var smr in hero.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.forceMatrixRecalculationPerRender = true;
            // Re-run LateUpdate alignment
            typeof(ModularHeroAppearance).GetMethod("AlignEquipment", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(hap, null);
            cam.transform.position = c + new Vector3(0.85f, 0.20f, 2.45f);
            cam.transform.LookAt(c);
            cam.Render(); RenderTexture.active = rt; sheet.ReadPixels(new Rect(0, 0, W, H), W, 0);
            Object.DestroyImmediate(hero);

            sheet.Apply();
            cam.targetTexture = null;
            RenderTexture.active = prev;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
            string outPath = Path.Combine(Directory.GetCurrentDirectory(), "verify_shield_audit.png");
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Debug.Log("[ShieldAudit] Saved " + outPath);
        }
    }
}

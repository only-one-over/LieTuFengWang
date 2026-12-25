using System.Collections.Generic;
using System.IO;
using RiverMarch.Battle;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    public static class DeepTroopAudit
    {
        public static void VerifyCavalryFixes()
        {
            // 1. Functional test: multi-target charge pass-through (hit 3 footmen in 1 tick, THEN cooldown blocks #4!)
            var mount = new MountKinematics { Yaw = 0f, Speed = 14.5f, Energy = 100f, Stability = 100f, Impact = 1.1f };
            Vector3 rPos = Vector3.zero;
            Vector3 rVel = mount.Velocity;
            int hits = 0;
            for (int i = 0; i < 3; i++)
            {
                var cr = MountKinematics.ResolveChargeContact(
                    mount, true, false, false, false, 3,
                    rPos, rVel, new Vector3((i - 1) * 0.45f, 0f, 1.5f), Vector3.zero, Vector3.back,
                    RiverMarch.Campaign.ArmorTier.Hide, applyCooldown: false);
                if (cr.Hit) hits++;
            }
            mount.CommitChargeCooldown(0.12f);
            var blocked4 = MountKinematics.ResolveChargeContact(
                mount, true, false, false, false, 3,
                rPos, rVel, new Vector3(0f, 0f, 1.5f), Vector3.zero, Vector3.back,
                RiverMarch.Campaign.ArmorTier.Hide, applyCooldown: false);
            Debug.Log($"[CavalryTest] MultiTargetHits={hits}/3, CooldownBlocked4th={!blocked4.Hit}, PostSpeed={mount.Speed:F2}");

            // 2. Functional test: RBM fast-horse vs braced frontal spearman wall vs unbraced footman
            var mFast = new MountKinematics { Yaw = 0f, Speed = 14.0f, Energy = 100f, Stability = 20f, Impact = 1.0f };
            var unbraced = MountKinematics.ResolveChargeContact(
                mFast, false, false, false, false, 1,
                Vector3.zero, mFast.Velocity, new Vector3(0f, 0f, 1.5f), Vector3.zero, Vector3.back,
                RiverMarch.Campaign.ArmorTier.Cloth, applyCooldown: false);
            var mBrace = new MountKinematics { Yaw = 0f, Speed = 14.0f, Energy = 100f, Stability = 20f, Impact = 1.0f };
            var braced = MountKinematics.ResolveChargeContact(
                mBrace, false, false, true, true, 4,
                Vector3.zero, mBrace.Velocity, new Vector3(0f, 0f, 1.5f), Vector3.zero, Vector3.back,
                RiverMarch.Campaign.ArmorTier.Plates, applyCooldown: false);
            Debug.Log($"[CavalryTest] FastHorse(stab=20) unbracedStopped={unbraced.Stopped} unseat={unbraced.Unseat} | bracedWall4Stopped={braced.Stopped} unseat={braced.Unseat}");

            // 3. Visual showcase: Mounted Humanoid T2_Shield with Layer 0 gait + Layer 1 sword swing & guard!
            var horsePf = Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse");
            var riderPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab");
            if (horsePf == null || riderPf == null)
            {
                Debug.LogError("[CavalryTest] Missing ProWarHorse or T2_Shield prefab!");
                return;
            }

            const int cw = 360, ch = 360;
            var sheet = new Texture2D(cw * 3, ch, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cw, ch, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var lightGo = new GameObject("__CavKey");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional; l.color = new Color(1f, 0.94f, 0.85f); l.intensity = 1.6f;
            lightGo.transform.rotation = Quaternion.Euler(28f, -145f, 0f);
            var camGo = new GameObject("__CavCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 36f; cam.targetTexture = rt;
            var prev = RenderTexture.active;

            Vector3 O = new Vector3(400f, 200f, 400f);
            var root = new GameObject("__CavStage");
            root.transform.position = O;
            var horseGo = (GameObject)PrefabUtility.InstantiatePrefab(horsePf, root.transform);
            horseGo.transform.localPosition = Vector3.zero;
            var hv = horseGo.AddComponent<WarHorseVisual>();
            hv.Init(new Color(0.24f, 0.44f, 0.78f, 1f), crowdMount: false);

            var riderGo = (GameObject)PrefabUtility.InstantiatePrefab(riderPf, root.transform);
            riderGo.transform.localPosition = Vector3.zero;
            var rAnim = riderGo.GetComponentInChildren<Animator>(true);
            rAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            rAnim.applyRootMotion = false;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.forceMatrixRecalculationPerRender = true;

            Transform hips = WarHorseVisual.FindRiderHips(rAnim);
            string[] upperStates = { "", "right", "guard_up" };
            float[] upperTimes = { 0f, 0.42f, 0.25f };
            Vector3 center = O + Vector3.up * 1.35f;
            cam.transform.position = O + new Vector3(3.6f, 2.0f, 3.2f);
            cam.transform.LookAt(center);

            for (int c = 0; c < 3; c++)
            {
                hv.UpdatePose(11.5f, 0f, 0f, false);
                var hAnim = horseGo.GetComponentInChildren<Animator>(true);
                if (hAnim != null && hAnim.runtimeAnimatorController != null) { hAnim.Play("gallop", 0, 0.35f); hAnim.Update(0f); hAnim.Update(0.02f); }
                rAnim.Rebind();
                rAnim.Play("ride_gallop", 0, 0.35f);
                if (!string.IsNullOrEmpty(upperStates[c]) && rAnim.layerCount > 1)
                {
                    rAnim.SetLayerWeight(1, 1f);
                    rAnim.Play(upperStates[c], 1, upperTimes[c]);
                }
                else if (rAnim.layerCount > 1)
                {
                    rAnim.SetLayerWeight(1, 0f);
                }
                rAnim.Update(0f); rAnim.Update(0.02f);
                hv.AlignRider(riderGo.transform, hips);
                Debug.Log($"[CavalryTest] Panel[{c}] upper={(string.IsNullOrEmpty(upperStates[c]) ? "ride_only" : upperStates[c])} hipsY={(hips.position.y - O.y):F3}");
                cam.Render(); RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, cw, ch), c * cw, 0);
            }

            Object.DestroyImmediate(root);
            sheet.Apply();
            cam.targetTexture = null; RenderTexture.active = prev;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(camGo); Object.DestroyImmediate(lightGo);
            string outPath = Path.Combine(Directory.GetCurrentDirectory(), "verify_cavalry_audit.png");
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Debug.Log("[CavalryTest] Saved " + outPath);
            RigSanityValidator.ValidateAll(throwOnError: false);
        }

        public static void VerifyCombatBlockAndVariety()
        {
            UnifiedMovesetSetup.SetupAll();

            // Capture T2_Shield new combat feedback states (2x5 sheet)
            var t2Pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab");
            if (t2Pf == null) { Debug.LogError("[CombatVerify] Missing T2_Shield.prefab"); return; }

            const int cw = 260, ch = 280;
            const int cols = 5, rows = 2;
            var sheet = new Texture2D(cw * cols, ch * rows, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cw, ch, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

            var lightGo = new GameObject("__CvKey");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional; l.color = new Color(1f, 0.94f, 0.85f); l.intensity = 1.6f;
            lightGo.transform.rotation = Quaternion.Euler(28f, -150f, 0f);

            var camGo = new GameObject("__CvCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 35f; cam.targetTexture = rt;
            var prev = RenderTexture.active;

            Vector3 O = new Vector3(400f, 200f, 400f);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(t2Pf);
            inst.transform.position = O;
            var anim = inst.GetComponentInChildren<Animator>(true);
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.applyRootMotion = false;
            foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.forceMatrixRecalculationPerRender = true;

            string[] topStates = { "guard_up", "guard_hit", "stun", "knockdown_fall", "knockdown_standup" };
            float[] topTimes   = { 0.25f,      0.40f,       0.30f,  0.75f,            0.45f };
            string[] botStates = { "fall", "fall_2", "fall_3", "fall_4", "fall_5" };
            float[] botTimes   = { 0.85f,  0.85f,    0.85f,    0.85f,    0.85f };

            Vector3 center = O + Vector3.up * 0.85f;
            cam.transform.position = O + new Vector3(1.15f, 1.45f, 3.35f);
            cam.transform.LookAt(center);

            for (int c = 0; c < cols; c++)
            {
                anim.Rebind();
                anim.Play(topStates[c], 0, topTimes[c]);
                anim.Update(0f); anim.Update(0.02f);
                bool active = anim.GetCurrentAnimatorStateInfo(0).IsName(topStates[c]);
                Debug.Log($"[CombatVerify] Top[{c}] {topStates[c]} active={active}");
                cam.Render(); RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, cw, ch), c * cw, ch);

                anim.Rebind();
                anim.Play(botStates[c], 0, botTimes[c]);
                anim.Update(0f); anim.Update(0.02f);
                bool activeB = anim.GetCurrentAnimatorStateInfo(0).IsName(botStates[c]);
                Debug.Log($"[CombatVerify] Bot[{c}] {botStates[c]} active={activeB}");
                cam.Render(); RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, cw, ch), c * cw, 0);
            }

            Object.DestroyImmediate(inst);
            sheet.Apply();
            cam.targetTexture = null; RenderTexture.active = prev;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(camGo); Object.DestroyImmediate(lightGo);
            string outPath = Path.Combine(Directory.GetCurrentDirectory(), "verify_block_knockdown_deaths.png");
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Debug.Log("[CombatVerify] Saved " + outPath);

            // Functional unit test of TakeHit block / backstab / cross-tier break / heavy break!
            var unitGo = (GameObject)PrefabUtility.InstantiatePrefab(t2Pf);
            var soldier = unitGo.AddComponent<RiverMarch.Combat.BattleSoldier>();
            soldier.Init(false, null, null, O, 1, RiverMarch.Combat.SoldierRole.Infantry, "盾卫测试", 500f, 1, false);
            soldier.ApplyWeaponMoveset(WeaponMovesetKind.OneHandShield);
            // Set ShieldTier = T2 via ApplyUnitProfile(Guard -> T2/T3)
            soldier.ApplyUnitProfile(RiverMarch.Campaign.TroopKind.Infantry, 0f, 1f, 1f);
            unitGo.transform.forward = Vector3.forward;

            // 1. Frontal same-tier light hit (T1 weapon vs T1 shield) -> Blocked!
            float hp0 = soldier.Hp;
            soldier.TakeHit(Vector3.back, 40f, fromHero: true, attackerWeaponTier: RiverMarch.Campaign.ItemTier.T1, isHeavy: false);
            Debug.Log($"[BlockLogic] Frontal T1vsT1 light -> result={soldier.LastBlockResult}, dmgTaken={hp0 - soldier.Hp:F1}");

            // 2. Backstab -> bypasses shield!
            float hp1 = soldier.Hp;
            soldier.TakeHit(Vector3.forward, 40f, fromHero: true, attackerWeaponTier: RiverMarch.Campaign.ItemTier.T1, isHeavy: false);
            Debug.Log($"[BlockLogic] Backstab T1vsT1 -> result={soldier.LastBlockResult}, dmgTaken={hp1 - soldier.Hp:F1}");

            // 3. Cross-tier +2 light hit (T3 vs T1 shield) -> instant GuardBreak!
            var unit2 = (GameObject)PrefabUtility.InstantiatePrefab(t2Pf);
            var s2 = unit2.AddComponent<RiverMarch.Combat.BattleSoldier>();
            s2.Init(false, null, null, O, 2, RiverMarch.Combat.SoldierRole.Infantry, "破盾测试", 500f, 1, false);
            s2.ApplyWeaponMoveset(WeaponMovesetKind.OneHandShield);
            s2.ApplyUnitProfile(RiverMarch.Campaign.TroopKind.Infantry, 0f, 1f, 1f);
            unit2.transform.forward = Vector3.forward;
            float hp2 = s2.Hp;
            s2.TakeHit(Vector3.back, 40f, fromHero: true, attackerWeaponTier: RiverMarch.Campaign.ItemTier.T3, isHeavy: false);
            Debug.Log($"[BlockLogic] Frontal T3vsT1(+2) light -> result={s2.LastBlockResult}, dmgTaken={hp2 - s2.Hp:F1}");

            // 4. Cross-tier +1 heavy hit (T2 heavy vs T1 shield) -> instant GuardBreak + Knockdown!
            var unit3 = (GameObject)PrefabUtility.InstantiatePrefab(t2Pf);
            var s3 = unit3.AddComponent<RiverMarch.Combat.BattleSoldier>();
            s3.Init(false, null, null, O, 3, RiverMarch.Combat.SoldierRole.Infantry, "重击破盾测试", 500f, 1, false);
            s3.ApplyWeaponMoveset(WeaponMovesetKind.OneHandShield);
            s3.ApplyUnitProfile(RiverMarch.Campaign.TroopKind.Infantry, 0f, 1f, 1f);
            unit3.transform.forward = Vector3.forward;
            float hp3 = s3.Hp;
            s3.TakeHit(Vector3.back, 40f, fromHero: true, attackerWeaponTier: RiverMarch.Campaign.ItemTier.T2, isHeavy: true);
            Debug.Log($"[BlockLogic] Frontal T2vsT1(+1) heavy -> result={s3.LastBlockResult}, dmgTaken={hp3 - s3.Hp:F1}, state={s3.CurrentAnimState}");

            Object.DestroyImmediate(unitGo);
            Object.DestroyImmediate(unit2);
            Object.DestroyImmediate(unit3);
        }

        public static void RunFullRefactorPipeline()
        {
            WeaponNormalizer.NormalizeAll();
            ModularHeroForgeSetup.BindNormalizedToCustomHeroPrefab();
            KevinIglesiasCombatSetup.SetupAll();
            UnifiedMovesetSetup.SetupAll();
            Run();
            ShieldAudit.Inspect();
            QuiverAudit.InspectAndCapture();
        }

        public static void RebuildAllAndVerify()
        {
            KevinIglesiasCombatSetup.SetupAll();
            UnifiedMovesetSetup.SetupAll();
            Run();
        }

        public static void Run()
        {
            Debug.Log("==================== DEEP TROOP & WEAPON AUDIT ====================");
            // 1. Audit ALL 32 modular weapon prefabs in CustomHero.prefab for stray character meshes or crazy bounds!
            var heroPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/ModularHero/CustomHero.prefab");
            var app = heroPf != null ? heroPf.GetComponent<ModularHeroAppearance>() : null;
            if (app != null && app.weapons != null)
            {
                for (int i = 0; i < app.weapons.Length; i++)
                {
                    var w = app.weapons[i];
                    string label = app.weaponNames != null && i < app.weaponNames.Length ? app.weaponNames[i] : "?";
                    if (w == null) { Debug.LogError($"[WepAudit] #{i + 1} {label}: NULL PREFAB!"); continue; }
                    var path = AssetDatabase.GetAssetPath(w);
                    var mfs = w.GetComponentsInChildren<MeshFilter>(true);
                    var smrs = w.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    int verts = 0;
                    string meshNames = "";
                    Bounds b = new Bounds();
                    bool hasB = false;
                    foreach (var mf in mfs)
                    {
                        if (mf.sharedMesh == null) continue;
                        verts += mf.sharedMesh.vertexCount;
                        meshNames += mf.sharedMesh.name + " ";
                        if (!hasB) { b = mf.sharedMesh.bounds; hasB = true; } else b.Encapsulate(mf.sharedMesh.bounds);
                    }
                    foreach (var smr in smrs)
                    {
                        if (smr.sharedMesh == null) continue;
                        verts += smr.sharedMesh.vertexCount;
                        meshNames += "[SKN]" + smr.sharedMesh.name + " ";
                    }
                    if (smrs.Length > 0 || b.size.magnitude > 4.0f || verts > 5000)
                        Debug.LogWarning($"[WepAudit] SUSPECT #{i + 1} {label} ({path}) verts={verts} smr={smrs.Length} size={b.size:F2} meshes={meshNames}");
                    else
                        Debug.Log($"[WepAudit] OK #{i + 1} {label} ({path}) verts={verts} size={b.size:F2}");
                }
            }

            // 2. Audit EVERY soldier prefab hierarchy + meshes + sockets + controllers!
            string[] soldierPaths =
            {
                "Assets/Resources/Soldiers/Humanoid/T1_Militia.prefab",
                "Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab",
                "Assets/Resources/Soldiers/Humanoid/T3_Heavy.prefab",
                "Assets/Resources/Soldiers/Humanoid/T_Archer.prefab",
                "Assets/Resources/Soldiers/Humanoid/Boss_Leader.prefab"
            };
            foreach (var sp in soldierPaths)
            {
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(sp);
                if (pf == null) { Debug.LogError($"[SoldierAudit] MISSING: {sp}"); continue; }
                Debug.Log($"--- [SoldierAudit] {Path.GetFileNameWithoutExtension(sp)} ---");
                var anim = pf.GetComponentInChildren<Animator>(true);
                Debug.Log($"  Animator: ctrl={(anim?.runtimeAnimatorController ? anim.runtimeAnimatorController.name : "NULL")} avatar={(anim?.avatar ? anim.avatar.name : "NULL")} human={anim?.isHuman}");
                foreach (var r in pf.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name.Contains("Weapon") || r.name.Contains("Shield") || r.name.Contains("Socket") || r.name.Contains("Gear") || r is MeshRenderer)
                    {
                        Mesh m = r is MeshRenderer mr ? mr.GetComponent<MeshFilter>()?.sharedMesh : (r as SkinnedMeshRenderer)?.sharedMesh;
                        string matName = r.sharedMaterial ? r.sharedMaterial.name : "NULL";
                        string shName = r.sharedMaterial?.shader ? r.sharedMaterial.shader.name : "NULL";
                        Debug.Log($"  [Ren] {r.name} parent={(r.transform.parent ? r.transform.parent.name : "none")} active={r.gameObject.activeSelf} mesh={(m ? m.name : "NULL")} verts={(m ? m.vertexCount : 0)} size={(m ? m.bounds.size.ToString("F2") : "-")} localPos={r.transform.localPosition:F2} localEuler={r.transform.localEulerAngles:F1} localScale={r.transform.localScale:F2} mat={matName} ({shName})");
                    }
                }
            }

            // 3. Render 4x5 pose contact sheet for T1, T2, T3, T_Archer + 1 row for Boss_Leader!
            RenderContactSheet(soldierPaths, Path.Combine(Directory.GetCurrentDirectory(), "verify_deep_troop_audit.png"));
        }

        private static void RenderContactSheet(string[] soldierPaths, string outPath)
        {
            const int cellW = 280, cellH = 300;
            const int cols = 5;
            int rows = soldierPaths.Length;
            var sheet = new Texture2D(cellW * cols, cellH * rows, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cellW, cellH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

            var lightGo = new GameObject("__AuditKey");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.94f, 0.85f);
            light.intensity = 1.6f;
            lightGo.transform.rotation = Quaternion.Euler(28f, -150f, 0f);

            var camGo = new GameObject("__AuditCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 34f;
            cam.targetTexture = rt;

            var prev = RenderTexture.active;
            Vector3 stageOrigin = new Vector3(400f, 200f, 400f);

            for (int r = 0; r < rows; r++)
            {
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(soldierPaths[r]);
                if (pf == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                inst.transform.position = stageOrigin;
                inst.transform.rotation = Quaternion.identity;
                var anim = inst.GetComponentInChildren<Animator>(true);
                string unitName = Path.GetFileNameWithoutExtension(soldierPaths[r]);

                string[] states = unitName == "T_Archer"
                    ? new[] { "idle", "walk", "bow_aim", "bow_draw", "bow_fire" }
                    : new[] { "idle", "walk", "charge", "guard_up", "right" };
                float[] sampleTimes = unitName == "T_Archer"
                    ? new[] { 0.1f, 0.35f, 0.25f, 0.5f, 0.35f }
                    : new[] { 0.1f, 0.30f, 0.35f, 0.25f, 0.42f };

                // Position camera at heroic front-right 3/4 view
                Vector3 center = stageOrigin + Vector3.up * 0.95f;
                cam.transform.position = stageOrigin + new Vector3(1.15f, 1.35f, 3.05f);
                cam.transform.LookAt(center);

                int py = (rows - 1 - r) * cellH; // top row first
                for (int c = 0; c < cols; c++)
                {
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.enabled = true;
                        anim.applyRootMotion = false;
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Rebind();
                        anim.Play(states[c], 0, sampleTimes[c]);
                        // Mirror runtime TroopMotion.SyncUpperBodyAdvanceLayer on walk/charge!
                        if (anim.layerCount > 1 && (states[c] == "walk" || states[c] == "charge"))
                        {
                            if (unitName == "T2_Shield") { anim.SetLayerWeight(1, 0.90f); anim.Play("guard_up", 1, 0f); }
                            else if (unitName == "T3_Heavy" || unitName == "Boss_Leader") { anim.SetLayerWeight(1, 0.85f); anim.Play("upper_hold", 1, 0f); }
                            else if (unitName == "T_Archer") { anim.SetLayerWeight(1, 0.72f); anim.Play("upper_hold", 1, 0f); }
                            else anim.SetLayerWeight(1, 0f);
                        }
                        else if (anim.layerCount > 1)
                        {
                            anim.SetLayerWeight(1, 0f);
                        }
                        anim.Update(0.0f);
                        anim.Update(0.02f);
                        // Force SkinnedMeshRenderer vertex update in EditMode!
                        foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            smr.forceMatrixRecalculationPerRender = true;
                        var hBone = anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                        var rhBone = anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                        Debug.Log($"[PoseCheck] {unitName} state={states[c]} active={anim.GetCurrentAnimatorStateInfo(0).IsName(states[c])} headY={(hBone ? hBone.position.y - stageOrigin.y : -1):F2} rh={(rhBone ? (rhBone.position - stageOrigin).ToString("F2") : "-")}");
                    }
                    cam.Render();
                    RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, cellW, cellH), c * cellW, py);
                }

                Object.DestroyImmediate(inst);
            }

            sheet.Apply();
            cam.targetTexture = null;
            RenderTexture.active = prev;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Debug.Log("[DeepTroopAudit] Saved " + outPath);
        }
    }
}

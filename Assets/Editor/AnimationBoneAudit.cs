using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Exhaustive bone-by-bone, clip-by-clip & socket orientation audit for ALL Humanoid prefabs
    /// and ALL WeaponMoveset AOCs. Flags any frozen clip (bone delta < 1 deg), invalid avatar,
    /// missing bone mapping, or backward bow/weapon/shield socket.
    /// </summary>
    public static class AnimationBoneAudit
    {
        private static readonly HumanBodyBones[] SampleBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.Head,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftUpperLeg
        };

        private static readonly string[] CoreStates =
        {
            "idle", "walk", "run", "charge", "sprint",
            "strafe_left", "strafe_right", "turn_left", "turn_right",
            "right", "left", "up", "down", "heavy", "spear_thrust",
            "guard_up", "guard_hit", "dash", "stun",
            "hit_right", "hit_left", "fall",
            "knockdown_fall", "knockdown_ground", "knockdown_standup",
            "unsheathe", "sheathe", "upper_hold",
            "bow_aim", "bow_draw", "bow_fire",
            "ride_idle", "ride_walk", "ride_trot", "ride_gallop", "ride_sprint"
        };

        public static void RunFullAudit()
        {
            Debug.Log("==================== ANIMATION & BONE AUDIT START ====================");
            var prefabs = new[]
            {
                "Assets/Resources/ModularHero/CustomHero.prefab",
                "Assets/Resources/Soldiers/Humanoid/T1_Militia.prefab",
                "Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab",
                "Assets/Resources/Soldiers/Humanoid/T3_Heavy.prefab",
                "Assets/Resources/Soldiers/Humanoid/T_Archer.prefab",
                "Assets/Resources/Soldiers/Humanoid/Boss_Leader.prefab"
            };

            foreach (string path in prefabs)
            {
                AuditPrefab(path);
            }

            // Audit every single state in every single WeaponMoveset on CustomHero!
            var heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/ModularHero/CustomHero.prefab");
            var lib = AssetDatabase.LoadAssetAtPath<WeaponMovesetLibrary>("Assets/Resources/Movesets/WeaponMovesetLibrary.asset");
            if (heroPrefab != null && lib != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab);
                try
                {
                    var anim = inst.GetComponentInChildren<Animator>(true);
                    var ap = inst.GetComponent<ModularHeroAppearance>();
                    if (ap != null)
                    {
                        ap.Apply(new ModularHeroRecipe { gender = 0, weaponIndex = 0, shieldIndex = 0, torsoIndex = 3, helmetIndex = 1 });
                    }
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.enabled = true;
                    anim.applyRootMotion = false;

                    foreach (var ms in lib.movesets)
                    {
                        if (ms == null || ms.overrideController == null) continue;
                        AuditMovesetOnAnimator(anim, ms);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }

            // Audit T_Archer bow geometry orientation directly in world space during bow_aim!
            AuditArcherBowOrientation();

            Debug.Log("==================== ANIMATION & BONE AUDIT END ====================");
        }

        private static void AuditPrefab(string path)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (pf == null) { Debug.LogError($"[AuditPrefab] MISSING: {path}"); return; }
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
            try
            {
                var anim = inst.GetComponentInChildren<Animator>(true);
                if (anim == null) { Debug.LogError($"[AuditPrefab] NO ANIMATOR: {path}"); return; }
                bool avValid = anim.avatar != null && anim.avatar.isValid;
                bool avHuman = anim.avatar != null && anim.avatar.isHuman;
                int mappedBones = 0;
                foreach (var b in SampleBones)
                {
                    if (anim.GetBoneTransform(b) != null) mappedBones++;
                }
                string ctrlName = anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "NULL";
                Debug.Log($"[AuditPrefab] {Path.GetFileNameWithoutExtension(path)}: enabled={anim.enabled}, isHuman={anim.isHuman}, avatar={(anim.avatar ? anim.avatar.name : "NULL")} (valid={avValid}, human={avHuman}), bones={mappedBones}/{SampleBones.Length}, ctrl={ctrlName}, layers={anim.layerCount}, rootMotion={anim.applyRootMotion}, cull={anim.cullingMode}");

                // Check weapons / shields / sockets
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Contains("Socket") || t.name.StartsWith("Weapon_"))
                    {
                        Debug.Log($"  [Socket] {t.name} parent={(t.parent ? t.parent.name : "none")} localPos={t.localPosition} localEuler={t.localEulerAngles} scale={t.localScale}");
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static void AuditMovesetOnAnimator(Animator anim, WeaponMovesetDef ms)
        {
            anim.runtimeAnimatorController = ms.overrideController;
            anim.Rebind();
            anim.Update(0f);

            var boneTs = SampleBones.Select(b => anim.GetBoneTransform(b)).ToArray();
            int frozen = 0, missing = 0, ok = 0;
            var frozenList = new List<string>();
            var missingList = new List<string>();

            var aoc = ms.overrideController;
            var clipPairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            aoc.GetOverrides(clipPairs);
            var overrideMap = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in clipPairs)
            {
                if (kv.Key != null && kv.Key.name.StartsWith("_slot_", StringComparison.Ordinal))
                {
                    overrideMap[kv.Key.name.Substring(6)] = kv.Value;
                }
            }

            foreach (var st in CoreStates)
            {
                int hash = Animator.StringToHash(st);
                if (!anim.HasState(0, hash))
                {
                    missing++;
                    missingList.Add(st);
                    continue;
                }

                overrideMap.TryGetValue(st, out var boundClip);
                Quaternion[] q0 = new Quaternion[boneTs.Length];
                float maxDeltaDeg = 0f;
                float[] times = { 0f, 0.25f, 0.50f, 0.75f };
                for (int ti = 0; ti < times.Length; ti++)
                {
                    anim.Play(hash, 0, times[ti]);
                    anim.Update(0.01f);
                    for (int bi = 0; bi < boneTs.Length; bi++)
                    {
                        if (boneTs[bi] == null) continue;
                        if (ti == 0) q0[bi] = boneTs[bi].localRotation;
                        else
                        {
                            float d = Quaternion.Angle(q0[bi], boneTs[bi].localRotation);
                            if (d > maxDeltaDeg) maxDeltaDeg = d;
                        }
                    }
                }
                // Static poses (upper_hold, knockdown_ground, idle can still breathe!) — flag anything < 0.8 deg on dynamic states
                bool expectDynamic = st != "upper_hold" && st != "knockdown_ground";
                if (expectDynamic && maxDeltaDeg < 0.8f)
                {
                    frozen++;
                    frozenList.Add($"{st}(clip={(boundClip ? boundClip.name : "NULL")}, d={maxDeltaDeg:F2}deg, human={(boundClip ? boundClip.humanMotion.ToString() : "?")})");
                }
                else
                {
                    ok++;
                }
            }

            // Also verify Hero combat state clip assignment directly
            string clipInfo = $"idle={(overrideMap.GetValueOrDefault("idle")?.name)}, atk1={(overrideMap.GetValueOrDefault("right")?.name)}, walk={(overrideMap.GetValueOrDefault("walk")?.name)}, run={(overrideMap.GetValueOrDefault("charge")?.name)}, guard={(overrideMap.GetValueOrDefault("guard_up")?.name)}";
            Debug.Log($"[AuditMS] {ms.name}: ok={ok}, missing={missing}, frozen={frozen} | {clipInfo}");
            if (missingList.Count > 0) Debug.LogError($"  [MISSING] {ms.name}: {string.Join(", ", missingList)}");
            if (frozenList.Count > 0) Debug.LogWarning($"  [FROZEN] {ms.name}: {string.Join(" | ", frozenList)}");
        }

        private static void AuditArcherBowOrientation()
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Soldiers/Humanoid/T_Archer.prefab");
            if (pf == null) return;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
            try
            {
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;
                var anim = inst.GetComponentInChildren<Animator>(true);
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.Play("bow_aim", 0, 0.5f);
                anim.Update(0.01f);

                Transform bow = null;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.StartsWith("Weapon_T_Archer")) { bow = t; break; }
                }
                if (bow == null) { Debug.LogError("[BowAudit] Weapon_T_Archer not found!"); return; }
                var mf = bow.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    var verts = mf.sharedMesh.vertices;
                    Vector3 minW = Vector3.positiveInfinity, maxW = Vector3.negativeInfinity;
                    Vector3 sum = Vector3.zero;
                    foreach (var v in verts)
                    {
                        Vector3 w = mf.transform.TransformPoint(v);
                        minW = Vector3.Min(minW, w);
                        maxW = Vector3.Max(maxW, w);
                        sum += w;
                    }
                    Vector3 center = sum / Mathf.Max(1, verts.Length);
                    Vector3 handPos = bow.parent.parent.position;
                    Vector3 bowLocalFwd = bow.forward;
                    Vector3 bowLocalUp = bow.up;
                    Vector3 bowLocalRight = bow.right;
                    Debug.Log($"[BowAudit] bowPos={bow.position} handL={handPos} center={center} offsetFromHand={(center - handPos)} bowFwd={bowLocalFwd} bowUp={bowLocalUp} bowRight={bowLocalRight} worldBoundsSize={(maxW - minW)}");
                    Debug.Log($"[BowAudit] bowSocket localPos={bow.parent.localPosition} localEuler={bow.parent.localEulerAngles}");
                    // Also check char forward vs (center - handPos)
                    float dotFwd = Vector3.Dot((center - handPos).normalized, inst.transform.forward);
                    Debug.Log($"[BowAudit] Bow curve offset dot char.forward = {dotFwd:F3} (+ means belly faces forward, - means BACKWARD!)");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        /// <summary>
        /// Renders crisp close-up inspection views of every soldier prefab's weapons/sockets & bow direction.
        /// </summary>
        public static void CaptureSocketCloseups()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var stage = new GameObject("SocketAuditStage");
            try
            {
                var oldPreview = GameObject.Find("PreviewActors");
                if (oldPreview != null) oldPreview.SetActive(false);

                float z = -13.0f;
                float gy = BattleTerrainHeight.SampleHeight(0f, z);
                // Place T_Archer front + side + T2_Shield + T1_Militia + T3_Heavy
                void Spawn(string path, string name, float x, float yaw, string state, float t)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (pf == null) return;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, stage.transform);
                    go.name = name;
                    go.transform.position = new Vector3(x, gy, z);
                    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    var anim = go.GetComponentInChildren<Animator>(true);
                    if (anim != null)
                    {
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Play(state, 0, t);
                        anim.Update(0.01f);
                    }
                }

                Spawn("Assets/Resources/Soldiers/Humanoid/T_Archer.prefab", "Archer_Side", -2.8f, 90f, "bow_aim", 0.5f);
                Spawn("Assets/Resources/Soldiers/Humanoid/T_Archer.prefab", "Archer_3Q", -1.2f, 155f, "bow_aim", 0.5f);
                // Also inspect Hero Bow orientation side-by-side!
                var heroPf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/ModularHero/CustomHero.prefab");
                if (heroPf != null)
                {
                    var hgo = (GameObject)PrefabUtility.InstantiatePrefab(heroPf, stage.transform);
                    hgo.name = "Hero_Bow_Side";
                    hgo.transform.position = new Vector3(0.6f, gy, z);
                    hgo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                    var ap = hgo.GetComponent<ModularHeroAppearance>();
                    if (ap != null) ap.Apply(new ModularHeroRecipe { gender = 0, weaponIndex = 19, shieldIndex = 0, torsoIndex = 3, helmetIndex = 1 });
                    var ha = hgo.GetComponentInChildren<Animator>(true);
                    if (ha != null) { ha.cullingMode = AnimatorCullingMode.AlwaysAnimate; ha.Play("bow_aim", 0, 0.5f); ha.Update(0.01f); }
                    if (ap != null) hgo.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                }
                Spawn("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab", "Shield_Guard", 2.2f, 165f, "guard_up", 0.35f);
                Spawn("Assets/Resources/Soldiers/Humanoid/T3_Heavy.prefab", "Heavy_Idle", 3.6f, 165f, "idle", 0.25f);

                Camera cam = Camera.main;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.fieldOfView = 34f;
                Vector3 center = new Vector3(0.4f, gy + 1.05f, z);
                cam.transform.position = center + new Vector3(0f, 0.7f, -7.2f);
                cam.transform.LookAt(center);
                cam.Render();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                string outPng = Path.Combine(Directory.GetCurrentDirectory(), "verify_socket_audit.png");
                File.WriteAllBytes(outPng, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log("[SocketAudit] Saved " + outPng);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }

        public static void CaptureMountedAudit()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var stage = new GameObject("MountedAuditStage");
            try
            {
                var oldPreview = GameObject.Find("PreviewActors");
                if (oldPreview != null) oldPreview.SetActive(false);

                var horsePf = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/HorsePro/ProWarHorse.prefab")
                           ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Architecture/WarHorse.prefab");
                float z = -13.0f;
                float gy = BattleTerrainHeight.SampleHeight(0f, z);

                void SpawnMounted(string pfPath, string label, float x, string state, float t, bool align)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(pfPath);
                    if (pf == null || horsePf == null) { Debug.LogError($"[MountedAudit] Missing {pfPath} or horse"); return; }
                    var root = new GameObject(label);
                    root.transform.SetParent(stage.transform, false);
                    root.transform.position = new Vector3(x, gy, z);
                    root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

                    var h = (GameObject)PrefabUtility.InstantiatePrefab(horsePf, root.transform);
                    h.transform.localPosition = Vector3.zero;
                    h.transform.localRotation = Quaternion.identity;
                    var wh = h.AddComponent<RiverMarch.Battle.WarHorseVisual>();
                    wh.Init(new Color(0.16f, 0.45f, 0.40f, 1f), crowdMount: true);

                    var r = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    var vr = r.transform.Find("VisualRoot") ?? r.transform;
                    r.transform.localPosition = Vector3.zero;
                    r.transform.localRotation = Quaternion.identity;
                    vr.localPosition = new Vector3(0f, 0.96f, 0f);
                    var anim = vr.GetComponentInChildren<Animator>(true);
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.Play(state, 0, t);
                    anim.Update(0.05f);
                    var hips = RiverMarch.Battle.WarHorseVisual.FindRiderHips(anim);
                    if (align && hips != null) wh.AlignRider(vr, hips);
                    var lLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    var rLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    var lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                    var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                    var smr = vr.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    float meshMinY = smr != null ? smr.bounds.min.y - gy : -99f;
                    float meshMaxY = smr != null ? smr.bounds.max.y - gy : -99f;
                    float seatY = wh.SaddleSocket != null ? wh.SaddleSocket.position.y - gy : -99f;
                    Debug.Log($"[MountedAudit] {label}: state={state} vrY={vr.position.y-gy:F3} seatY={seatY:F3} hipsY={(hips?hips.position.y-gy:-9):F3} spineY={(spine?spine.position.y-gy:-9):F3} lFootY={(lFoot?lFoot.position.y-gy:-9):F3} rFootY={(rFoot?rFoot.position.y-gy:-9):F3} meshY=[{meshMinY:F3}..{meshMaxY:F3}] lLeg={(lLeg?lLeg.localEulerAngles:Vector3.zero)} rLeg={(rLeg?rLeg.localEulerAngles:Vector3.zero)}");
                }

                SpawnMounted("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab", "T2_ride_idle", -2.2f, "ride_idle", 0.2f, true);
                SpawnMounted("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab", "T2_ride_gallop", 0.0f, "ride_gallop", 0.2f, true);
                SpawnMounted("Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab", "T2_idle_BUG", 2.2f, "idle", 0.2f, true);

                Camera cam = Camera.main;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.fieldOfView = 36f;
                Vector3 center = new Vector3(0f, gy + 1.45f, z);
                cam.transform.position = center + new Vector3(0f, 0.4f, -6.8f);
                cam.transform.LookAt(center);
                cam.Render();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                string outPng = Path.Combine(Directory.GetCurrentDirectory(), "verify_mounted_audit.png");
                File.WriteAllBytes(outPng, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log("[MountedAudit] Saved " + outPng);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }
    }
}

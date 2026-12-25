using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    public struct RigIssue
    {
        public string PrefabPath;
        public string NodePath;
        public bool IsError;
        public string Message;
    }

    /// <summary>
    /// Automated fool-proofing validator executed at the end of rig/moveset builds.
    /// Blocks silent catastrophic regressions such as:
    ///   - Hips mis-mapped to Root (feet) on Humanoid avatars (causes riders standing on horse backs)
    ///   - SkinnedMeshRenderer (whole character body!) accidentally attached under Weapon/Shield/Bow/Quiver sockets
    ///   - Missing or broken materials/shaders on socketed gear
    ///   - Abnormal weapon bounding box dimensions (> 3.2m or huge volume)
    /// </summary>
    public static class RigSanityValidator
    {
        private static readonly string[] SocketNames = { "WeaponSocket", "ShieldSocket", "BowSocket", "QuiverSocket" };

        private static readonly string[] DefaultPrefabs =
        {
            "Assets/Resources/ModularHero/CustomHero.prefab",
            "Assets/Resources/Soldiers/Humanoid/T1_Militia.prefab",
            "Assets/Resources/Soldiers/Humanoid/T2_Shield.prefab",
            "Assets/Resources/Soldiers/Humanoid/T3_Heavy.prefab",
            "Assets/Resources/Soldiers/Humanoid/T_Archer.prefab",
            "Assets/Resources/Soldiers/Humanoid/Boss_Leader.prefab"
        };

        [MenuItem("RiverMarch/Animations/Validate Rig Sanity")]
        public static void ValidateMenu()
        {
            ValidateAll(throwOnError: false);
        }

        public static List<RigIssue> ValidateAll(bool throwOnError = false)
        {
            var issues = new List<RigIssue>();
            foreach (string path in DefaultPrefabs)
                ValidatePrefab(path, issues);

            int errors = 0, warnings = 0;
            foreach (var iss in issues)
            {
                string tag = $"[RigSanityValidator] {iss.PrefabPath} :: {iss.NodePath} -> {iss.Message}";
                if (iss.IsError)
                {
                    errors++;
                    var pf = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(iss.PrefabPath);
                    Debug.LogError(tag, pf);
                }
                else
                {
                    warnings++;
                    var pf = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(iss.PrefabPath);
                    Debug.LogWarning(tag, pf);
                }
            }

            Debug.Log($"[RigSanityValidator] Checked {DefaultPrefabs.Length} prefabs -> errors={errors}, warnings={warnings}");
            if (throwOnError && errors > 0)
                throw new InvalidOperationException($"RigSanityValidator failed with {errors} error(s). Check Console for exact prefabs.");
            return issues;
        }

        public static void ValidatePrefab(string prefabPath, List<RigIssue> issues)
        {
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (pf == null)
            {
                issues.Add(new RigIssue { PrefabPath = prefabPath, NodePath = "(root)", IsError = true, Message = "Prefab missing." });
                return;
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
            try
            {
                var anim = inst.GetComponentInChildren<Animator>(true);
                if (anim == null)
                {
                    issues.Add(new RigIssue { PrefabPath = prefabPath, NodePath = inst.name, IsError = true, Message = "No Animator component found." });
                    return;
                }

                // 1. Humanoid Hips height sanity check (catches Root->Hips mis-mapping instantly!)
                if (anim.isHuman && anim.avatar != null && anim.avatar.isValid)
                {
                    Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                    if (hips == null)
                    {
                        issues.Add(new RigIssue { PrefabPath = prefabPath, NodePath = anim.name, IsError = true, Message = "HumanBodyBones.Hips is NOT mapped!" });
                    }
                    else
                    {
                        float localY = inst.transform.InverseTransformPoint(hips.position).y;
                        if (localY < 0.5f || hips.name.Equals("Root", StringComparison.OrdinalIgnoreCase))
                        {
                            issues.Add(new RigIssue
                            {
                                PrefabPath = prefabPath,
                                NodePath = hips.name,
                                IsError = true,
                                Message = $"Invalid Hips mapping! localY={localY:F3}m (< 0.50m) or mapped to '{hips.name}'. Will cause riders to stand on horse backs!"
                            });
                        }
                    }
                }

                // 2. Socket mesh & material sanity checks
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    bool isSocket = false;
                    for (int i = 0; i < SocketNames.Length; i++)
                    {
                        if (t.name == SocketNames[i]) { isSocket = true; break; }
                    }
                    if (!isSocket) continue;

                    // Check SkinnedMeshRenderer under any gear socket (forbidden!)
                    foreach (var smr in t.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        issues.Add(new RigIssue
                        {
                            PrefabPath = prefabPath,
                            NodePath = AnimationUtility.CalculateTransformPath(smr.transform, inst.transform),
                            IsError = true,
                            Message = $"Forbidden SkinnedMeshRenderer '{smr.name}' found inside socket '{t.name}'!"
                        });
                    }

                    // Check MeshFilter bounds & renderer materials
                    foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null) continue;
                        Vector3 ws = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
                        Vector3 abs = new Vector3(Mathf.Abs(ws.x), Mathf.Abs(ws.y), Mathf.Abs(ws.z));
                        float maxDim = Mathf.Max(abs.x, Mathf.Max(abs.y, abs.z));
                        float volume = abs.x * abs.y * abs.z;
                        if (maxDim > 3.2f || volume > 2.5f)
                        {
                            issues.Add(new RigIssue
                            {
                                PrefabPath = prefabPath,
                                NodePath = AnimationUtility.CalculateTransformPath(mf.transform, inst.transform),
                                IsError = false,
                                Message = $"Abnormal socketed mesh '{mf.sharedMesh.name}': maxDim={maxDim:F2}m, size={abs:F2}, vol={volume:F2}m³."
                            });
                        }
                    }

                    foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int m = 0; m < mats.Length; m++)
                        {
                            if (mats[m] == null || mats[m].shader == null || mats[m].shader.name == "Hidden/InternalErrorShader")
                            {
                                issues.Add(new RigIssue
                                {
                                    PrefabPath = prefabPath,
                                    NodePath = AnimationUtility.CalculateTransformPath(r.transform, inst.transform),
                                    IsError = true,
                                    Message = $"Missing or broken shader on socketed renderer '{r.name}' (slot {m})."
                                });
                            }
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }
    }
}

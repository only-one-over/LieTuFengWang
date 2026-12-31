using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Combat;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Bakes a 1:1 ModularHero GPU BAT crowd pipeline (animation matrix texture + 10 stock
    /// FieldUniforms meshes with weapons/shields) so distant GPU-instanced soldiers match
    /// close-up skinned ModularHero soldiers seamlessly in silhouette, posture, and palette.
    /// </summary>
    public static class ModularHeroBatBaker
    {
        private const string OutputDir = "Assets/Resources/Soldiers/ModularBat";
        private const string BytesPath = OutputDir + "/ModularHero_BAT.bytes";
        private const string MetaPath = OutputDir + "/ModularHero_BAT_Meta.json";
        private const string MatPath = OutputDir + "/ModularHero_BAT.mat";
        private const string CatalogPath = OutputDir + "/ModularHeroBatCatalog.asset";
        private const float BakeFps = 24f;

        private readonly struct ClipSpec
        {
            public readonly string BatName;
            public readonly string StateName;
            public readonly string ControllerResource;
            public readonly bool Loop;
            public readonly int FallbackFrames;

            public ClipSpec(string batName, string stateName, string controllerResource, bool loop, int fallbackFrames)
            {
                BatName = batName;
                StateName = stateName;
                ControllerResource = controllerResource;
                Loop = loop;
                FallbackFrames = fallbackFrames;
            }
        }

        // Exact clips queried by SoldierCrowdManager.SampleBatFrame()
        private static readonly ClipSpec[] Specs =
        {
            new("walk",        "walk",        "Movesets/AOC_MS_1H_Shield", true,  18),
            new("idle",        "idle",        "Movesets/AOC_MS_1H_Shield", true,  18),
            new("charge",      "charge",      "Movesets/AOC_MS_1H_Shield", true,  14),
            new("fall",        "fall",        "Movesets/AOC_MS_1H_Shield", false, 20),
            new("right",       "right",       "Movesets/AOC_MS_1H_Shield", false, 16),
            new("left",        "left",        "Movesets/AOC_MS_1H_Shield", false, 16),
            new("up",          "up",          "Movesets/AOC_MS_1H_Shield", false, 18),
            new("down",        "down",        "Movesets/AOC_MS_1H_Shield", false, 16),
            new("guard_up",    "guard_up",    "Movesets/AOC_MS_1H_Shield", true,  10),
            new("guard_right", "guard_up",    "Movesets/AOC_MS_1H_Shield", true,  10),
            new("guard_left",  "guard_up",    "Movesets/AOC_MS_1H_Shield", true,  10),
            new("guard_down",  "guard_up",    "Movesets/AOC_MS_1H_Shield", true,  10),
            new("hit_right",   "hit_right",   "Movesets/AOC_MS_1H_Shield", false, 10),
            new("hit_left",    "hit_left",    "Movesets/AOC_MS_1H_Shield", false, 10),
            new("hit_up",      "hit_up",      "Movesets/AOC_MS_1H_Shield", false, 10),
            new("hit_down",    "hit_down",    "Movesets/AOC_MS_1H_Shield", false, 10),
            new("rebound",     "hit_up",      "Movesets/AOC_MS_1H_Shield", false, 10),
            new("break",       "hit_down",    "Movesets/AOC_MS_1H_Shield", false, 12),
            new("ride_legs",   "ride_idle",   "Movesets/AOC_MS_1H_Shield", true,  14),
            new("bow_draw",    "bow_draw",    "Movesets/AOC_MS_Bow",       true,  16),
        };

        // Stock loadout (weapon, shield) matching FieldUniforms.Stock visual silhouette in battle
        private static readonly (string Name, int Weapon, int Shield)[] StockVisuals =
        {
            ("Foot",        1,  1), // Infantry sword + shield
            ("Guard",       1,  2), // Heavy shield guard
            ("Pike",        4,  0), // Polearm spear
            ("Raider",      7,  1), // Battle axe + shield
            ("Vanguard",    2,  0), // Heavy greatsword
            ("Rider",       1,  1), // Cavalry blade + shield
            ("Knight",      9,  3), // Heavy knight lance/sword + kite shield
            ("Archer",      19, 0), // Longbow
            ("HorseArcher", 19, 0), // Mounted bow
            ("Marksman",    20, 0), // Crossbow
        };

        [MenuItem("RiverMarch/Art/Bake ModularHero BAT Crowd")]
        public static void Bake()
        {
            Directory.CreateDirectory(OutputDir);

            GameObject customHeroPrefab = Resources.Load<GameObject>("ModularHero/CustomHero");
            if (customHeroPrefab == null)
                throw new FileNotFoundException("Missing Resources/ModularHero/CustomHero.prefab");
            var armory = customHeroPrefab.GetComponent<ModularHeroAppearance>();
            if (armory == null)
                throw new InvalidOperationException("CustomHero.prefab missing ModularHeroAppearance");

            GameObject footPrefab = Resources.Load<GameObject>(FieldUniforms.Folder + "Foot");
            if (footPrefab == null)
                throw new FileNotFoundException("Missing Resources/Soldiers/Uniforms/Foot.prefab");

            // 1. Build canonical bone list from the ModularHero Humanoid rig (all core body bones; fingers collapse to Hand_L/R)
            GameObject rigHost = Object.Instantiate(footPrefab);
            rigHost.name = "__ModularBatRigHost";
            rigHost.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            rigHost.transform.localScale = Vector3.one;

            var canonicalBoneNames = new List<string>(32);
            var boneNameToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Matrix4x4[] canonicalBindposes = null;
            Texture2D detectedKingdomTex = null;
            Texture2D detectedKnightsTex = null;
            BatMetadata meta;

            try
            {
                Transform visualRoot = rigHost.transform.Find("VisualRoot") ?? rigHost.transform;
                var smr = visualRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr == null || smr.sharedMesh == null)
                    throw new InvalidOperationException("Foot.prefab missing UniformBody SkinnedMeshRenderer");

                var rigAnim = visualRoot.GetComponentInChildren<Animator>(true);
                if (rigAnim == null || !rigAnim.isHuman)
                    throw new InvalidOperationException("Foot.prefab missing Humanoid Animator");

                // Collect canonical bones from the ModularHero skeleton (skipping finger leaf bones so texture stays tiny & fast)
                Transform rootBone = FindDeepChild(visualRoot, "Root") ?? FindDeepChild(visualRoot, "Hips") ?? visualRoot;
                var canonicalBones = new List<Transform>(32);
                CollectCoreBones(rootBone, canonicalBones);
                if (canonicalBones.Count == 0)
                    throw new InvalidOperationException("Failed to collect core ModularHero bones");

                // Ensure Hand_R / Hand_L / Head are explicitly present for weapon/shield/helm rigid attachment
                Transform handR = rigAnim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform handL = rigAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform headB = rigAnim.GetBoneTransform(HumanBodyBones.Head);
                if (handR != null && !canonicalBones.Contains(handR)) canonicalBones.Add(handR);
                if (handL != null && !canonicalBones.Contains(handL)) canonicalBones.Add(handL);
                if (headB != null && !canonicalBones.Contains(headB)) canonicalBones.Add(headB);

                for (int b = 0; b < canonicalBones.Count; b++)
                {
                    canonicalBoneNames.Add(canonicalBones[b].name);
                    boneNameToIdx[canonicalBones[b].name] = b;
                }

                // Pull the EXACT mesh bindposes from UniformBody (which matches ModularCharacters.fbx T-pose!).
                // Any bone not referenced by Foot's UniformBody falls back to prefab rest-pose bindpose.
                Matrix4x4 smrToRoot = visualRoot.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                Matrix4x4 rootToSmr = smrToRoot.inverse;
                var meshBindByName = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
                Matrix4x4[] smrBinds = smr.sharedMesh.bindposes;
                for (int j = 0; j < smr.bones.Length && j < smrBinds.Length; j++)
                {
                    if (smr.bones[j] != null)
                        meshBindByName[smr.bones[j].name] = smrBinds[j] * rootToSmr;
                }

                // Also grab bindposes from Guard/Knight/Vanguard in case a bone (e.g. shoulder/cape) isn't on Foot
                foreach (string extraName in new[] { "Guard", "Knight", "Vanguard" })
                {
                    var extraPf = Resources.Load<GameObject>(FieldUniforms.Folder + extraName);
                    if (extraPf == null) continue;
                    var extraSmr = extraPf.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (extraSmr == null || extraSmr.sharedMesh == null) continue;
                    var extraBinds = extraSmr.sharedMesh.bindposes;
                    for (int j = 0; j < extraSmr.bones.Length && j < extraBinds.Length; j++)
                    {
                        if (extraSmr.bones[j] != null && !meshBindByName.ContainsKey(extraSmr.bones[j].name))
                            meshBindByName[extraSmr.bones[j].name] = extraBinds[j];
                    }
                }

                Matrix4x4 rootL2W = visualRoot.localToWorldMatrix;
                int numBones = canonicalBones.Count;
                canonicalBindposes = new Matrix4x4[numBones];
                int fromMeshCount = 0;
                for (int b = 0; b < numBones; b++)
                {
                    if (meshBindByName.TryGetValue(canonicalBones[b].name, out Matrix4x4 bp))
                    {
                        canonicalBindposes[b] = bp;
                        fromMeshCount++;
                    }
                    else
                    {
                        canonicalBindposes[b] = canonicalBones[b].worldToLocalMatrix * rootL2W;
                    }
                }
                Debug.Log($"[ModularHeroBAT] Canonical core bones={numBones}, matched exact mesh bindposes={fromMeshCount}/{numBones}");

                // 2. Sample all animation clips through Unity's Humanoid Animator into RGBAHalf matrix texture
                rigAnim.applyRootMotion = false;
                rigAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var controllerCache = new Dictionary<string, RuntimeAnimatorController>(StringComparer.Ordinal);
                var clipInfos = new List<BatClipInfo>(Specs.Length);
                var sampledRows = new List<Matrix4x4[]>(256);

                for (int si = 0; si < Specs.Length; si++)
                {
                    ClipSpec spec = Specs[si];
                    if (!controllerCache.TryGetValue(spec.ControllerResource, out var ctrl))
                    {
                        ctrl = Resources.Load<RuntimeAnimatorController>(spec.ControllerResource);
                        controllerCache[spec.ControllerResource] = ctrl;
                    }
                    if (ctrl == null)
                    {
                        Debug.LogWarning($"[ModularHeroBAT] Missing controller '{spec.ControllerResource}' for '{spec.BatName}', skipping.");
                        continue;
                    }

                    rigAnim.runtimeAnimatorController = ctrl;
                    rigAnim.Rebind();
                    rigAnim.Update(0f);

                    int stateHash = Animator.StringToHash(spec.StateName);
                    if (!rigAnim.HasState(0, stateHash))
                    {
                        stateHash = Animator.StringToHash("idle");
                        Debug.LogWarning($"[ModularHeroBAT] State '{spec.StateName}' missing in '{spec.ControllerResource}', falling back to 'idle'.");
                    }

                    // Determine clip duration by probing state length after entering state
                    rigAnim.Play(stateHash, 0, 0f);
                    rigAnim.Update(0f);
                    var stInfo = rigAnim.GetCurrentAnimatorStateInfo(0);
                    float lengthSec = stInfo.length > 0.05f && stInfo.length < 10f
                        ? stInfo.length
                        : (spec.FallbackFrames / BakeFps);
                    int frameCount = Mathf.Clamp(Mathf.RoundToInt(lengthSec * BakeFps), 6, 36);

                    int startFrame = sampledRows.Count;
                    float maxDisp = 0f;
                    for (int f = 0; f < frameCount; f++)
                    {
                        float normT = frameCount > 1 ? (spec.Loop ? (f / (float)frameCount) : (f / (float)(frameCount - 1))) : 0f;
                        rigHost.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        visualRoot.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                        rigAnim.Play(stateHash, 0, normT);
                        rigAnim.Update(0f);

                        var row = new Matrix4x4[numBones];
                        Matrix4x4 curRootW2L = visualRoot.worldToLocalMatrix;
                        for (int b = 0; b < numBones; b++)
                        {
                            Matrix4x4 m = curRootW2L * canonicalBones[b].localToWorldMatrix * canonicalBindposes[b];
                            row[b] = m;
                            Vector3 d = new Vector3(m.m03, m.m13, m.m23);
                            if (d.magnitude > maxDisp) maxDisp = d.magnitude;
                        }
                        sampledRows.Add(row);
                    }

                    clipInfos.Add(new BatClipInfo
                    {
                        name = spec.BatName,
                        start = startFrame,
                        count = frameCount,
                        loop = spec.Loop
                    });
                    if (si < 4 || spec.BatName == "ride_legs" || spec.BatName == "bow_draw")
                    {
                        Debug.Log($"[ModularHeroBAT] Sampled '{spec.BatName}' ({spec.StateName}): {frameCount} frames ({lengthSec:F2}s), maxDisp={maxDisp:F3}m");
                    }
                }

                int totalFrames = sampledRows.Count;
                int width = numBones * 3;
                byte[] raw = new byte[width * totalFrames * 8]; // RGBAHalf = 4 * 2 bytes
                int rowStride = width * 8;

                static void WriteHalf(byte[] buf, int offset, float v)
                {
                    ushort h = Mathf.FloatToHalf(v);
                    buf[offset] = (byte)(h & 0xFF);
                    buf[offset + 1] = (byte)((h >> 8) & 0xFF);
                }

                for (int f = 0; f < totalFrames; f++)
                {
                    int rowOff = f * rowStride;
                    Matrix4x4[] row = sampledRows[f];
                    for (int b = 0; b < numBones; b++)
                    {
                        Matrix4x4 m = row[b];
                        for (int r = 0; r < 3; r++)
                        {
                            Vector4 rv = m.GetRow(r);
                            int pxOff = rowOff + (b * 3 + r) * 8;
                            WriteHalf(raw, pxOff + 0, rv.x);
                            WriteHalf(raw, pxOff + 2, rv.y);
                            WriteHalf(raw, pxOff + 4, rv.z);
                            WriteHalf(raw, pxOff + 6, rv.w);
                        }
                    }
                }

                File.WriteAllBytes(BytesPath, raw);
                meta = new BatMetadata
                {
                    numBones = numBones,
                    numFrames = totalFrames,
                    fps = BakeFps,
                    clips = clipInfos.ToArray()
                };
                File.WriteAllText(MetaPath, JsonUtility.ToJson(meta, true));
                Debug.Log($"[ModularHeroBAT] Wrote BAT texture: {numBones} bones x {totalFrames} frames ({raw.Length / 1024} KB RGBAHalf)");
            }
            finally
            {
                Object.DestroyImmediate(rigHost);
            }

            // 3. Bake all 10 stock ModularHero Uniforms (+ stock weapon & shield) into BAT meshes
            var bakedMeshes = new Mesh[ModularHeroBatCatalog.StockCount];
            for (int i = 0; i < StockVisuals.Length; i++)
            {
                var (stockName, weaponIdx, shieldIdx) = StockVisuals[i];
                Mesh m = BakeStockMesh(
                    stockName, weaponIdx, shieldIdx, armory, boneNameToIdx, canonicalBindposes,
                    ref detectedKingdomTex, ref detectedKnightsTex);
                string meshPath = $"{OutputDir}/BAT_{stockName}.asset";
                bakedMeshes[i] = SaveOrUpdateMesh(m, meshPath);
                Debug.Log($"[ModularHeroBAT] Baked {stockName}: {bakedMeshes[i].vertexCount} verts, {bakedMeshes[i].triangles.Length / 3} tris");
            }

            // 4. Create/update ModularHero BAT material with exact PolygonFantasyHero ally/enemy palettes
            Texture2D allyPal = (armory.palettes != null && armory.palettes.Length > 9)
                ? armory.palettes[9]
                : (armory.palettes != null && armory.palettes.Length > 0 ? armory.palettes[0] : null);
            Texture2D enemyPal = (armory.palettes != null && armory.palettes.Length > 3)
                ? armory.palettes[3]
                : allyPal;

            var arsenal = Resources.Load<Arsenal>("RiverMarch/Arsenal");
            if (detectedKingdomTex == null && arsenal != null) detectedKingdomTex = arsenal.kingdom as Texture2D;
            if (detectedKnightsTex == null && arsenal != null) detectedKnightsTex = arsenal.knights as Texture2D;
            if (detectedKingdomTex == null) detectedKingdomTex = allyPal;
            if (detectedKnightsTex == null) detectedKnightsTex = detectedKingdomTex;

            Shader batShader = Shader.Find("RiverMarch/URP_SoldierBAT");
            if (batShader == null)
                throw new InvalidOperationException("Shader 'RiverMarch/URP_SoldierBAT' not found");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(batShader);
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else
            {
                mat.shader = batShader;
            }
            mat.enableInstancing = true;
            if (allyPal != null) mat.SetTexture("_AllyOutfit", allyPal);
            if (enemyPal != null) mat.SetTexture("_EnemyOutfit", enemyPal);
            if (detectedKingdomTex != null) mat.SetTexture("_KitKingdom", detectedKingdomTex);
            if (detectedKnightsTex != null) mat.SetTexture("_KitKnights", detectedKnightsTex);
            mat.SetFloat("_BumpScale", 0.0f);
            mat.SetFloat("_MudHeight", 0.35f);
            EditorUtility.SetDirty(mat);

            AssetDatabase.ImportAsset(BytesPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(MetaPath, ImportAssetOptions.ForceUpdate);

            // 5. Save ModularHeroBatCatalog ScriptableObject
            ModularHeroBatCatalog catalog = AssetDatabase.LoadAssetAtPath<ModularHeroBatCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ModularHeroBatCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.stockMeshes = bakedMeshes;
            catalog.batMaterial = mat;
            catalog.batBytes = AssetDatabase.LoadAssetAtPath<TextAsset>(BytesPath);
            catalog.batMetaJson = AssetDatabase.LoadAssetAtPath<TextAsset>(MetaPath);
            catalog.allyPalette = allyPal;
            catalog.enemyPalette = enemyPal;
            catalog.kitKingdom = detectedKingdomTex;
            catalog.kitKnights = detectedKnightsTex;
            EditorUtility.SetDirty(catalog);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ModularHeroBAT] SUCCEEDED: Baked {bakedMeshes.Length} ModularHero BAT archetypes + {meta.numBones}x{meta.numFrames} BAT texture -> {CatalogPath}");
        }

        private static Mesh BakeStockMesh(
            string stockName,
            int weaponIdx,
            int shieldIdx,
            ModularHeroAppearance armory,
            Dictionary<string, int> boneNameToIdx,
            Matrix4x4[] canonicalBindposes,
            ref Texture2D detectedKingdomTex,
            ref Texture2D detectedKnightsTex)
        {
            GameObject prefab = Resources.Load<GameObject>(FieldUniforms.Folder + stockName);
            if (prefab == null)
                throw new FileNotFoundException($"Missing Resources/{FieldUniforms.Folder}{stockName}.prefab");

            GameObject inst = Object.Instantiate(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            try
            {
                Transform visualRoot = inst.transform.Find("VisualRoot") ?? inst.transform;
                var smr = visualRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr == null || smr.sharedMesh == null)
                    throw new InvalidOperationException($"{stockName} missing UniformBody");

                var anim = visualRoot.GetComponentInChildren<Animator>(true);
                Transform handR = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : FindDeepChild(visualRoot, "Hand_R");
                Transform handL = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : FindDeepChild(visualRoot, "Hand_L");
                int handRIdx = ResolveCanonicalBoneIndex(handR, boneNameToIdx);
                int handLIdx = ResolveCanonicalBoneIndex(handL, boneNameToIdx);

                var vertices = new List<Vector3>(2048);
                var normals = new List<Vector3>(2048);
                var tangents = new List<Vector4>(2048);
                var uvs = new List<Vector2>(2048);
                var boneIndices = new List<Vector4>(2048);
                var boneWeights = new List<Vector4>(2048);
                var triangles = new List<int>(4096);

                // 1. Add skinned UniformBody (reduced to crisp LOD1 ~50% tris, UV0 + (3,0) -> ModularHero _AllyOutfit / _EnemyOutfit)
                Mesh bodyMesh = BattleMeshLevels.Reduce(smr.sharedMesh, 1);
                Matrix4x4 toRoot = visualRoot.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                Matrix4x4 normalMat = toRoot.inverse.transpose;

                Transform[] srcBones = smr.bones;
                var remap = new int[srcBones.Length];
                for (int i = 0; i < srcBones.Length; i++)
                {
                    remap[i] = ResolveCanonicalBoneIndex(srcBones[i], boneNameToIdx);
                }

                Vector3[] sv = bodyMesh.vertices;
                Vector3[] sn = bodyMesh.normals;
                Vector2[] suv = bodyMesh.uv;
                BoneWeight[] sbw = bodyMesh.boneWeights;
                int[] stri = bodyMesh.triangles;

                int baseVert = vertices.Count;
                for (int i = 0; i < sv.Length; i++)
                {
                    vertices.Add(toRoot.MultiplyPoint3x4(sv[i]));
                    Vector3 n = (sn != null && i < sn.Length) ? normalMat.MultiplyVector(sn[i]).normalized : Vector3.up;
                    normals.Add(n);
                    Vector3 tan = Vector3.Cross(Mathf.Abs(n.y) > 0.95f ? Vector3.right : Vector3.up, n).normalized;
                    tangents.Add(new Vector4(tan.x, tan.y, tan.z, 1f));
                    Vector2 uv = (suv != null && i < suv.Length) ? suv[i] : Vector2.zero;
                    // UV.x in [3, 4] selects _AllyOutfit / _EnemyOutfit in URP_SoldierBAT.shader
                    uvs.Add(new Vector2(Mathf.Repeat(uv.x, 1f) + 3f, Mathf.Repeat(uv.y, 1f)));

                    BoneWeight bw = (sbw != null && i < sbw.Length) ? sbw[i] : default;
                    int b0 = bw.boneIndex0 >= 0 && bw.boneIndex0 < remap.Length ? remap[bw.boneIndex0] : 0;
                    int b1 = bw.boneIndex1 >= 0 && bw.boneIndex1 < remap.Length ? remap[bw.boneIndex1] : 0;
                    int b2 = bw.boneIndex2 >= 0 && bw.boneIndex2 < remap.Length ? remap[bw.boneIndex2] : 0;
                    int b3 = bw.boneIndex3 >= 0 && bw.boneIndex3 < remap.Length ? remap[bw.boneIndex3] : 0;
                    boneIndices.Add(new Vector4(b0, b1, b2, b3));
                    boneWeights.Add(new Vector4(bw.weight0, bw.weight1, bw.weight2, bw.weight3));
                }
                for (int i = 0; i < stri.Length; i++) triangles.Add(stri[i] + baseVert);
                Object.DestroyImmediate(bodyMesh);

                // 2. Mount & rigidly bake stock weapon & shield onto Hand_R / Hand_L in canonical bindpose space
                if (weaponIdx > 0 && armory.weapons != null && weaponIdx <= armory.weapons.Length && armory.weapons[weaponIdx - 1] != null)
                {
                    Transform socket = weaponIdx == 19 ? handL : handR;
                    int socketBoneIdx = weaponIdx == 19 ? handLIdx : handRIdx;
                    if (socket != null)
                    {
                        GameObject wepPrefab = armory.weapons[weaponIdx - 1];
                        GameObject wep = Object.Instantiate(wepPrefab, socket, false);
                        float scale = inst.transform.InverseTransformVector(socket.TransformVector(Vector3.right)).magnitude;
                        wep.transform.localScale = wepPrefab.transform.localScale / Mathf.Max(0.0005f, scale);
                        ModularHeroAppearance.PoseWeaponForBaker(inst.transform, wep.transform, weaponIdx, handR, handL);

                        Material wepMatOverride = armory.GetWeaponMaterial(weaponIdx);
                        AppendRigidProp(
                            wep, socket, socketBoneIdx, canonicalBindposes[socketBoneIdx].inverse, wepMatOverride,
                            vertices, normals, tangents, uvs, boneIndices, boneWeights, triangles,
                            ref detectedKingdomTex, ref detectedKnightsTex);
                        Object.DestroyImmediate(wep);
                    }
                }

                if (shieldIdx > 0 && armory.shields != null && shieldIdx <= armory.shields.Length && armory.shields[shieldIdx - 1] != null && handL != null)
                {
                    GameObject shPrefab = armory.shields[shieldIdx - 1];
                    GameObject sh = Object.Instantiate(shPrefab, handL, false);
                    float scale = inst.transform.InverseTransformVector(handL.TransformVector(Vector3.right)).magnitude;
                    sh.transform.localScale = shPrefab.transform.localScale / Mathf.Max(0.0005f, scale);
                    ModularHeroAppearance.PoseShieldForBaker(inst.transform, sh.transform, handL, 0.35f);

                    Material shMatOverride = armory.GetShieldMaterial(shieldIdx);
                    AppendRigidProp(
                        sh, handL, handLIdx, canonicalBindposes[handLIdx].inverse, shMatOverride,
                        vertices, normals, tangents, uvs, boneIndices, boneWeights, triangles,
                        ref detectedKingdomTex, ref detectedKnightsTex);
                    Object.DestroyImmediate(sh);
                }

                var result = new Mesh { name = $"BAT_{stockName}" };
                if (vertices.Count > 65000) result.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                result.SetVertices(vertices);
                result.SetNormals(normals);
                result.SetTangents(tangents);
                result.SetUVs(0, uvs);
                result.SetUVs(1, boneIndices);
                result.SetUVs(2, boneWeights);
                result.SetTriangles(triangles, 0);
                result.bounds = new Bounds(new Vector3(0f, 1.0f, 0f), new Vector3(3.2f, 3.2f, 4.0f));
                return result;
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static void AppendRigidProp(
            GameObject propRoot,
            Transform socketBone,
            int boneIdx,
            Matrix4x4 invCanonicalBindpose,
            Material overrideMat,
            List<Vector3> vertices,
            List<Vector3> normals,
            List<Vector4> tangents,
            List<Vector2> uvs,
            List<Vector4> boneIndices,
            List<Vector4> boneWeights,
            List<int> triangles,
            ref Texture2D detectedKingdomTex,
            ref Texture2D detectedKnightsTex)
        {
            foreach (var mf in propRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                Material mat = overrideMat != null ? overrideMat : (mr != null ? mr.sharedMaterial : null);
                Texture2D tex = null;
                if (mat != null)
                {
                    if (mat.HasProperty("_BaseMap")) tex = mat.GetTexture("_BaseMap") as Texture2D;
                    if (tex == null) tex = mat.mainTexture as Texture2D;
                }

                float atlasOffset = ResolvePropAtlasOffset(tex, ref detectedKingdomTex, ref detectedKnightsTex);
                // Express prop vertex in socketBone local space, then map by invCanonicalBindpose so
                // (boneAnim.L2W * canonicalBindpose) * v_bind == boneAnim.L2W * p_socketLocal identically!
                Matrix4x4 toBindSpace = invCanonicalBindpose * socketBone.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                Matrix4x4 normalMat = toBindSpace.inverse.transpose;

                Vector3[] pv = mesh.vertices;
                Vector3[] pn = mesh.normals;
                Vector2[] puv = mesh.uv;
                int[] ptri = mesh.triangles;
                int baseVert = vertices.Count;

                for (int i = 0; i < pv.Length; i++)
                {
                    vertices.Add(toBindSpace.MultiplyPoint3x4(pv[i]));
                    Vector3 n = (pn != null && i < pn.Length) ? normalMat.MultiplyVector(pn[i]).normalized : Vector3.up;
                    normals.Add(n);
                    Vector3 tan = Vector3.Cross(Mathf.Abs(n.y) > 0.95f ? Vector3.right : Vector3.up, n).normalized;
                    tangents.Add(new Vector4(tan.x, tan.y, tan.z, 1f));
                    Vector2 uv = (puv != null && i < puv.Length) ? puv[i] : Vector2.zero;
                    uvs.Add(new Vector2(Mathf.Repeat(uv.x, 1f) + atlasOffset, Mathf.Repeat(uv.y, 1f)));
                    boneIndices.Add(new Vector4(boneIdx, 0, 0, 0));
                    boneWeights.Add(new Vector4(1f, 0f, 0f, 0f));
                }
                for (int i = 0; i < ptri.Length; i++) triangles.Add(ptri[i] + baseVert);
            }
        }

        private static float ResolvePropAtlasOffset(Texture2D tex, ref Texture2D detectedKingdomTex, ref Texture2D detectedKnightsTex)
        {
            if (tex == null) return 3f; // Default to ModularHero palette
            string name = tex.name ?? "";
            if (name.IndexOf("FantasyHero", StringComparison.OrdinalIgnoreCase) >= 0)
                return 3f;
            if (name.IndexOf("Kingdom", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (detectedKingdomTex == null) detectedKingdomTex = tex;
                return 6f;
            }
            if (detectedKingdomTex == null || detectedKingdomTex == tex)
            {
                detectedKingdomTex = tex;
                return 6f;
            }
            if (detectedKnightsTex == null || detectedKnightsTex == tex)
            {
                detectedKnightsTex = tex;
                return 9f;
            }
            return 6f;
        }

        private static void CollectCoreBones(Transform node, List<Transform> list)
        {
            if (node == null) return;
            string n = node.name;
            // Skip finger leaf bones & attachment sockets so the bone palette stays compact (~26 core body bones)
            if (n.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Socket", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Attachment", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Elf_Ear", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }
            list.Add(node);
            for (int i = 0; i < node.childCount; i++)
            {
                CollectCoreBones(node.GetChild(i), list);
            }
        }

        private static int ResolveCanonicalBoneIndex(Transform bone, Dictionary<string, int> map)
        {
            Transform cur = bone;
            while (cur != null)
            {
                if (map.TryGetValue(cur.name, out int idx)) return idx;
                cur = cur.parent;
            }
            return 0;
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase)) return c;
                Transform found = FindDeepChild(c, name);
                if (found != null) return found;
            }
            return null;
        }

        private static Mesh SaveOrUpdateMesh(Mesh mesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, assetPath);
            return mesh;
        }
    }
}

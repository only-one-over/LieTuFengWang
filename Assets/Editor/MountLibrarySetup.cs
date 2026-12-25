using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Imports low-poly Horse Animset Pro PolyArt attachments (horn, wings, manes),
    /// creates 10 Synty coat URP/Lit materials + 3 PolyArt armor/coat materials,
    /// checks SyntyHorse.FBX bone compatibility against ProWarHorse.controller,
    /// attaches MountHornSocket / MountWingsSocket onto horse prefabs, saves MountVisualCatalog.asset,
    /// and renders a 2x4 verification sheet (verify_mounts_showcase.png).
    /// </summary>
    public static class MountLibrarySetup
    {
        private const string HorseProDir = "Assets/ThirdParty/HorsePro";
        private const string MatDir = HorseProDir + "/Materials";
        private const string SyntyDir = "Assets/ThirdParty/Synty/Packs/POLYGONHorse";
        private const string SyntyFbx = SyntyDir + "/Model/SyntyHorse.FBX";
        private const string ProPrefabPath = "Assets/Resources/HorsePro/ProWarHorse.prefab";
        private const string SyntyPrefabPath = "Assets/Resources/HorsePro/SyntyWarHorse.prefab";
        private const string CatalogPath = "Assets/Resources/HorsePro/MountVisualCatalog.asset";
        private const string ProCtrlPath = HorseProDir + "/ProWarHorse.controller";
        private const string HornFbx = HorseProDir + "/Horse_Horns_PA.fbx";
        private const string WingsFbx = HorseProDir + "/Horse_Wings_PA.fbx";

        [MenuItem("RiverMarch/Horse Pro/Inspect Horse FBXs")]
        public static void InspectHorseFbxs()
        {
            string[] fbxs =
            {
                HorseProDir + "/Horse_PolyArt.fbx",
                SyntyFbx,
                HornFbx,
                WingsFbx,
            };
            foreach (var p in fbxs)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) { Debug.Log("[Inspect] MISSING " + p); continue; }
                var renderers = go.GetComponentsInChildren<Renderer>(true)
                    .Select(r => $"{r.name}({r.GetType().Name},size={r.bounds.size:F2},center={r.bounds.center:F2})")
                    .ToList();
                Debug.Log($"[Inspect] {p} renderers({renderers.Count}): {string.Join(" | ", renderers)}");
                var bones = go.GetComponentsInChildren<Transform>(true).Select(t => GetRelPath(go.transform, t)).ToList();
                if (p == SyntyFbx || p.EndsWith("Horse_PolyArt.fbx"))
                    Debug.Log($"[Inspect] {Path.GetFileName(p)} bones({bones.Count}): {string.Join(", ", bones.Take(45))}");
            }
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ProCtrlPath);
            if (ctrl != null)
            {
                var idle = ctrl.layers[0].stateMachine.states.FirstOrDefault(s => s.state.name == "idle").state.motion as AnimationClip;
                if (idle != null)
                {
                    var paths = AnimationUtility.GetCurveBindings(idle).Where(b => b.type == typeof(Transform)).Select(b => b.path).Distinct().ToList();
                    Debug.Log($"[Inspect] idleClip paths({paths.Count}): {string.Join(", ", paths)}");
                }
            }
        }

        private static string GetRelPath(Transform root, Transform t)
        {
            if (t == root) return "";
            var stack = new Stack<string>();
            while (t != null && t != root) { stack.Push(t.name); t = t.parent; }
            return string.Join("/", stack);
        }

        [MenuItem("RiverMarch/Horse Pro/Build Mount Library & Catalog")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(MatDir);
            Directory.CreateDirectory("Assets/Resources/HorsePro");

            ConfigureAttachmentImports();

            Shader horseSh = Shader.Find("RiverMarch/URP_ForgeHero") ?? Shader.Find("Universal Render Pipeline/Lit");
            if (horseSh == null)
            {
                Debug.LogError("[MountLibrarySetup] Could not find URP horse shader.");
                return;
            }

            // 1. 10 Synty low-poly coat materials (Horse_01..10.png, enableInstancing = false, smoothness = 0.16)
            var syntyCoats = new Material[10];
            for (int i = 0; i < 10; i++)
            {
                string idx = (i + 1).ToString("D2");
                string texPath = $"{SyntyDir}/Textures/Horse_{idx}.png";
                string matPath = $"{MatDir}/Coat_Horse_{idx}.mat";
                syntyCoats[i] = CreateOrUpdateHorseMat(matPath, horseSh, texPath, Color.white, 0.16f, 0.04f, 0.24f);
            }

            // 2. 3 PolyArt horse armor/coat materials (Tex1 gold armor, Tex2 clean neutral/steel, Chitu red)
            var polyCoats = new[]
            {
                CreateOrUpdateHorseMat($"{MatDir}/PolyArt_Armour_1.mat", horseSh, $"{HorseProDir}/Horse_PolyArt_Tex1.png", Color.white, 0.22f, 0.14f, 0.26f),
                CreateOrUpdateHorseMat($"{MatDir}/PolyArt_Armour_2.mat", horseSh, $"{HorseProDir}/Horse_PolyArt_Tex2.png", Color.white, 0.18f, 0.04f, 0.24f),
                CreateOrUpdateHorseMat($"{MatDir}/PolyArt_Armour_Chitu.mat", horseSh, $"{HorseProDir}/Horse_PolyArt_Tex2.png", new Color(0.92f, 0.24f, 0.18f, 1f), 0.22f, 0.08f, 0.34f),
            };

            // 3. Fantasy attachment materials (ivory-gold horn, pearl-white wings)
            Material hornMat = CreateOrUpdateHorseMat($"{MatDir}/Horn_IvoryGold.mat", horseSh, null, new Color(0.96f, 0.87f, 0.56f, 1f), 0.32f, 0.28f, 0.42f);
            Material wingsMat = CreateOrUpdateHorseMat($"{MatDir}/Wings_Pegasus.mat", horseSh, null, new Color(0.95f, 0.94f, 0.90f, 1f), 0.18f, 0.06f, 0.38f);

            GameObject hornAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HornFbx);
            GameObject wingsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(WingsFbx);

            // 4. Attach calibrated MountHornSocket & MountWingsSocket to ProWarHorse.prefab
            GameObject proPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProPrefabPath);
            if (proPrefab != null)
            {
                AttachSocketsToPrefab(ProPrefabPath, hornAsset, wingsAsset, hornMat, wingsMat, isSynty: false);
                proPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProPrefabPath);
            }
            else
            {
                Debug.LogError("[MountLibrarySetup] Missing " + ProPrefabPath);
            }

            // 5. Retarget ProWarHorse.controller clips onto SyntyHorse.FBX using world-space bind-pose delta retargeting!
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ProCtrlPath);
            var syntySrc = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyFbx);
            bool syntyOk = false;
            GameObject syntyPrefab = null;
            if (syntySrc != null && ctrl != null)
            {
                GameObject polySrc = AssetDatabase.LoadAssetAtPath<GameObject>(HorseProDir + "/Horse_PolyArt.fbx");
                AnimatorController syntyCtrl = BuildSyntyRetargetedController(polySrc, syntySrc, ctrl, out string report);
                Debug.Log($"[MountLibrarySetup] SyntyHorse retarget={syntyCtrl != null}: {report}");
                if (syntyCtrl != null)
                {
                    syntyOk = true;
                    syntyPrefab = BuildSyntyPrefab(syntySrc, syntyCtrl, syntyCoats[0], hornAsset, wingsAsset, hornMat, wingsMat);
                }
            }
            else
            {
                Debug.LogWarning($"[MountLibrarySetup] SyntyHorse or ProWarHorse.controller missing (synty={syntySrc != null}, ctrl={ctrl != null}).");
            }

            // 6. Save MountVisualCatalog.asset
            var cat = AssetDatabase.LoadAssetAtPath<MountVisualCatalog>(CatalogPath);
            if (cat == null)
            {
                cat = ScriptableObject.CreateInstance<MountVisualCatalog>();
                AssetDatabase.CreateAsset(cat, CatalogPath);
            }
            cat.proWarHorsePrefab = proPrefab;
            cat.syntyWarHorsePrefab = syntyPrefab;
            cat.hornPrefab = hornAsset;
            cat.wingsPrefab = wingsAsset;
            cat.syntyCoatMaterials = syntyCoats;
            cat.polyArtCoatMaterials = polyCoats;
            cat.hornMaterial = hornMat;
            cat.wingsMaterial = wingsMat;
            cat.syntySkeletonCompatible = syntyOk;
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            MountVisualCatalog.ClearCache();

            Debug.Log($"[MountLibrarySetup] Saved {CatalogPath}: syntyCoats={syntyCoats.Length}, polyCoats={polyCoats.Length}, syntyCompatible={syntyOk}, totalCatalogMounts={EquipmentCatalog.Mounts.Length}, horseArmors={EquipmentCatalog.HorseArmors.Length}");
        }

        private static void ConfigureAttachmentImports()
        {
            string[] paths = { HornFbx, WingsFbx };
            var all = new List<string>(paths);
            if (Directory.Exists(HorseProDir + "/Manes"))
            {
                all.AddRange(Directory.GetFiles(HorseProDir + "/Manes", "*.fbx")
                    .Select(p => p.Replace('\\', '/')));
            }
            foreach (string path in all)
            {
                if (!File.Exists(path)) continue;
                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp == null) continue;
                bool dirty = false;
                if (imp.materialImportMode != ModelImporterMaterialImportMode.None)
                {
                    imp.materialImportMode = ModelImporterMaterialImportMode.None;
                    dirty = true;
                }
                if (imp.animationType != ModelImporterAnimationType.None)
                {
                    imp.animationType = ModelImporterAnimationType.None;
                    dirty = true;
                }
                if (dirty) imp.SaveAndReimport();
            }
            AssetDatabase.Refresh();
        }

        private static Material CreateOrUpdateHorseMat(string path, Shader sh, string texPath, Color baseColor, float smoothness, float metallic, float rim)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }
            mat.enableInstancing = false;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", rim);
            if (!string.IsNullOrEmpty(texPath))
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex != null)
                {
                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                    if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                }
                else
                {
                    Debug.LogWarning("[MountLibrarySetup] Missing texture: " + texPath);
                }
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private const string SyntyClipsDir = HorseProDir + "/SyntyClips";
        private const string SyntyCtrlPath = HorseProDir + "/SyntyWarHorse.controller";

        // Explicit topological parent-before-child bone map from Horse_PolyArt -> SyntyHorse (Horsi_*)
        private static readonly (string src, string dst)[] SyntyBoneMap =
        {
            ("CG", "Horsi_CG"),
            ("Pelvis", "Horsi_ Pelvis"),
            ("Spine", "Horsi_ Spine"),
            ("Spine1", "Horsi_ Spine1"),
            ("Spine2", "Horsi_ Spine2"),
            ("Neck", "Horsi_ Neck"),
            ("Neck1", "Horsi_ Neck1"),
            ("Head", "Horsi_ Head"),
            ("Ear L", "Horsi_Ear L"),
            ("Ear R", "Horsi_Ear R"),
            ("Jaw", "Horsi_Jaw"),
            ("L Clavicle", "Horsi_ L Clavicle"),
            ("L UpperArm", "Horsi_ L UpperArm"),
            ("L Forearm", "Horsi_ L Forearm"),
            ("L Hand", "Horsi_ L Hand"),
            ("R Clavicle", "Horsi_ R Clavicle"),
            ("R UpperArm", "Horsi_ R UpperArm"),
            ("R Forearm", "Horsi_ R Forearm"),
            ("R Hand", "Horsi_ R Hand"),
            ("L Thigh", "Horsi_ L Thigh"),
            ("L Calf", "Horsi_ L Calf"),
            ("L HorseLink", "Horsi_ L HorseLink"),
            ("L Foot", "Horsi_ L Foot"),
            ("R Thigh", "Horsi_ R Thigh"),
            ("R Calf", "Horsi_ R Calf"),
            ("R HorseLink", "Horsi_ R HorseLink"),
            ("R Foot", "Horsi_ R Foot"),
            ("Tail01", "Horsi_ Tail"),
            ("Tail02", "Horsi_ Tail1"),
            ("Tail03", "Horsi_ Tail2"),
            ("Tail04", "Horsi_ Tail3"),
        };

        private static AnimatorController BuildSyntyRetargetedController(
            GameObject polySrc, GameObject syntySrc, AnimatorController srcCtrl, out string report)
        {
            if (polySrc == null || syntySrc == null || srcCtrl == null)
            {
                report = "missing source prefab or controller";
                return null;
            }

            Directory.CreateDirectory(SyntyClipsDir);

            // Ensure SyntyHorse.FBX is imported as Generic
            var sImp = AssetImporter.GetAtPath(SyntyFbx) as ModelImporter;
            if (sImp != null && sImp.animationType != ModelImporterAnimationType.Generic)
            {
                sImp.animationType = ModelImporterAnimationType.Generic;
                sImp.SaveAndReimport();
            }

            var srcGo = UnityEngine.Object.Instantiate(polySrc);
            var dstGo = UnityEngine.Object.Instantiate(syntySrc);
            srcGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            dstGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Disable animators while sampling explicitly
            foreach (var a in srcGo.GetComponentsInChildren<Animator>(true)) a.enabled = false;
            foreach (var a in dstGo.GetComponentsInChildren<Animator>(true)) a.enabled = false;

            try
            {
                var pairs = new List<(Transform src, Transform dst, string dstPath, Quaternion srcRestWorld, Quaternion dstRestWorld)>();
                var srcLookup = srcGo.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var dstLookup = dstGo.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());

                foreach (var (sName, dName) in SyntyBoneMap)
                {
                    if (!srcLookup.TryGetValue(sName, out var sT) || !dstLookup.TryGetValue(dName, out var dT)) continue;
                    string dstPath = GetRelPath(dstGo.transform, dT);
                    pairs.Add((sT, dT, dstPath, sT.rotation, dT.rotation));
                }

                // Sort topologically by depth in dstGo so parents always evaluate before children!
                pairs.Sort((a, b) => a.dstPath.Count(c => c == '/').CompareTo(b.dstPath.Count(c => c == '/')));
                if (pairs.Count < 20)
                {
                    report = $"only mapped {pairs.Count} bones";
                    return null;
                }

                Transform srcRootBone = pairs[0].src;
                Transform dstRootBone = pairs[0].dst;
                Vector3 srcRestRootPos = srcRootBone.position;
                Vector3 dstRestRootPos = dstRootBone.position;
                float heightRatio = Mathf.Clamp(dstRestRootPos.y / Mathf.Max(0.1f, srcRestRootPos.y), 0.7f, 1.3f);

                // Collect unique source clips from ProWarHorse.controller
                var uniqueClips = new Dictionary<AnimationClip, AnimationClip>();
                var stateMap = new List<(string stateName, AnimationClip srcClip, bool isDefault)>();
                var sm = srcCtrl.layers[0].stateMachine;
                foreach (var cs in sm.states)
                {
                    if (cs.state.motion is not AnimationClip sc) continue;
                    stateMap.Add((cs.state.name, sc, cs.state == sm.defaultState));
                    if (!uniqueClips.ContainsKey(sc)) uniqueClips[sc] = null;
                }

                const float fps = 30f;
                int builtCount = 0;
                foreach (var sc in uniqueClips.Keys.ToList())
                {
                    float len = Mathf.Max(0.1f, sc.length);
                    bool loop = sc.isLooping || !sc.name.Contains("death");
                    int frames = Mathf.Max(2, Mathf.CeilToInt(len * fps) + 1);

                    // Save rest local transforms on dstGo before sampling this clip
                    var dstRestLocalRot = pairs.Select(p => p.dst.localRotation).ToArray();
                    var dstRestLocalPos = pairs.Select(p => p.dst.localPosition).ToArray();

                    // Prepare curve arrays
                    var rotX = new Keyframe[pairs.Count][];
                    var rotY = new Keyframe[pairs.Count][];
                    var rotZ = new Keyframe[pairs.Count][];
                    var rotW = new Keyframe[pairs.Count][];
                    for (int bi = 0; bi < pairs.Count; bi++)
                    {
                        rotX[bi] = new Keyframe[frames];
                        rotY[bi] = new Keyframe[frames];
                        rotZ[bi] = new Keyframe[frames];
                        rotW[bi] = new Keyframe[frames];
                    }
                    var posX = new Keyframe[frames];
                    var posY = new Keyframe[frames];
                    var posZ = new Keyframe[frames];
                    var prevQ = new Quaternion[pairs.Count];

                    for (int f = 0; f < frames; f++)
                    {
                        float t = Mathf.Min(len, f / fps);
                        // Sample source horse at time t
                        sc.SampleAnimation(srcGo, t);

                        // Reset dst pose to rest first so root transform stays clean
                        for (int bi = 0; bi < pairs.Count; bi++)
                        {
                            pairs[bi].dst.localRotation = dstRestLocalRot[bi];
                            pairs[bi].dst.localPosition = dstRestLocalPos[bi];
                        }

                        // Apply root world position delta scaled by CG height ratio
                        Vector3 dRootWorld = (srcRootBone.position - srcRestRootPos) * heightRatio;
                        dstRootBone.position = dstRestRootPos + dRootWorld;
                        Vector3 lp = dstRootBone.localPosition;
                        posX[f] = new Keyframe(t, lp.x);
                        posY[f] = new Keyframe(t, lp.y);
                        posZ[f] = new Keyframe(t, lp.z);

                        // Apply world-space rotation delta top-down (parent before child!)
                        for (int bi = 0; bi < pairs.Count; bi++)
                        {
                            var p = pairs[bi];
                            Quaternion deltaWorld = p.src.rotation * Quaternion.Inverse(p.srcRestWorld);
                            p.dst.rotation = deltaWorld * p.dstRestWorld;
                            Quaternion q = p.dst.localRotation;
                            if (f > 0 && Quaternion.Dot(prevQ[bi], q) < 0f)
                                q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                            prevQ[bi] = q;
                            rotX[bi][f] = new Keyframe(t, q.x);
                            rotY[bi][f] = new Keyframe(t, q.y);
                            rotZ[bi][f] = new Keyframe(t, q.z);
                            rotW[bi][f] = new Keyframe(t, q.w);
                        }
                    }

                    string cleanName = "syn_" + sc.name.Replace("_HorseMesh", "").Replace(" ", "_");
                    string clipPath = $"{SyntyClipsDir}/{cleanName}.anim";
                    AnimationClip dstClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                    if (dstClip == null)
                    {
                        dstClip = new AnimationClip { name = cleanName };
                        AssetDatabase.CreateAsset(dstClip, clipPath);
                    }
                    else
                    {
                        dstClip.ClearCurves();
                    }
                    dstClip.frameRate = fps;

                    var rootPath = pairs[0].dstPath;
                    dstClip.SetCurve(rootPath, typeof(Transform), "m_LocalPosition.x", new AnimationCurve(posX));
                    dstClip.SetCurve(rootPath, typeof(Transform), "m_LocalPosition.y", new AnimationCurve(posY));
                    dstClip.SetCurve(rootPath, typeof(Transform), "m_LocalPosition.z", new AnimationCurve(posZ));

                    for (int bi = 0; bi < pairs.Count; bi++)
                    {
                        string bp = pairs[bi].dstPath;
                        dstClip.SetCurve(bp, typeof(Transform), "m_LocalRotation.x", new AnimationCurve(rotX[bi]));
                        dstClip.SetCurve(bp, typeof(Transform), "m_LocalRotation.y", new AnimationCurve(rotY[bi]));
                        dstClip.SetCurve(bp, typeof(Transform), "m_LocalRotation.z", new AnimationCurve(rotZ[bi]));
                        dstClip.SetCurve(bp, typeof(Transform), "m_LocalRotation.w", new AnimationCurve(rotW[bi]));
                    }
                    dstClip.EnsureQuaternionContinuity();

                    var settings = AnimationUtility.GetAnimationClipSettings(dstClip);
                    settings.loopTime = loop;
                    settings.loopBlend = loop;
                    AnimationUtility.SetAnimationClipSettings(dstClip, settings);
                    EditorUtility.SetDirty(dstClip);

                    uniqueClips[sc] = dstClip;
                    builtCount++;
                }

                // Create/overwrite SyntyWarHorse.controller
                if (File.Exists(SyntyCtrlPath)) AssetDatabase.DeleteAsset(SyntyCtrlPath);
                var dstCtrl = AnimatorController.CreateAnimatorControllerAtPath(SyntyCtrlPath);
                var dstSm = dstCtrl.layers[0].stateMachine;
                foreach (var (stateName, sc, isDef) in stateMap)
                {
                    var st = dstSm.AddState(stateName);
                    st.motion = uniqueClips[sc];
                    if (isDef || stateName == "idle") dstSm.defaultState = st;
                }
                EditorUtility.SetDirty(dstCtrl);
                AssetDatabase.SaveAssets();

                report = $"mapped {pairs.Count}/{SyntyBoneMap.Length} bones, built {builtCount} clips, heightRatio={heightRatio:F3}";
                return dstCtrl;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(srcGo);
                UnityEngine.Object.DestroyImmediate(dstGo);
            }
        }

        private static GameObject BuildSyntyPrefab(
            GameObject syntySrc, AnimatorController ctrl, Material defaultCoat,
            GameObject hornAsset, GameObject wingsAsset, Material hornMat, Material wingsMat)
        {
            var mImp = AssetImporter.GetAtPath(SyntyFbx) as ModelImporter;
            if (mImp != null && mImp.animationType != ModelImporterAnimationType.Generic)
            {
                mImp.animationType = ModelImporterAnimationType.Generic;
                mImp.SaveAndReimport();
            }

            var root = new GameObject("SyntyWarHorse");
            var meshInst = (GameObject)PrefabUtility.InstantiatePrefab(syntySrc, root.transform);
            meshInst.name = "SyntyHorseMesh";
            meshInst.transform.localPosition = Vector3.zero;
            meshInst.transform.localRotation = Quaternion.identity;
            meshInst.transform.localScale = Vector3.one;

            foreach (var r in meshInst.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterial = defaultCoat;

            var anim = meshInst.GetComponent<Animator>();
            if (anim == null) anim = meshInst.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            AddHornAndWings(root.transform, meshInst.transform, hornAsset, wingsAsset, hornMat, wingsMat, isSynty: true);

            // Add calibrated saddleSocket on SyntyHorse RiderParent / Horsi_ Spine1
            Transform riderAnchor = FindBone(meshInst.transform, "RiderParent", "Horsi_ Spine1");
            var saddleSock = new GameObject("saddleSocket");
            saddleSock.transform.SetParent(riderAnchor != null ? riderAnchor : root.transform, false);
            saddleSock.transform.position = root.transform.TransformPoint(new Vector3(0f, 1.46f, 0.08f));
            saddleSock.transform.rotation = root.transform.rotation;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, SyntyPrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void AttachSocketsToPrefab(
            string prefabPath, GameObject hornAsset, GameObject wingsAsset, Material hornMat, Material wingsMat, bool isSynty)
        {
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Transform meshRoot = contents.transform.childCount > 0 ? contents.transform.GetChild(0) : contents.transform;
                AddHornAndWings(contents.transform, meshRoot, hornAsset, wingsAsset, hornMat, wingsMat, isSynty);
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static Transform FindBone(Transform root, params string[] names)
        {
            foreach (var n in names)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name.Equals(n, StringComparison.OrdinalIgnoreCase)) return t;
            }
            foreach (var n in names)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return t;
            }
            return null;
        }

        private static void RemoveExistingSocket(Transform root, string socketName)
        {
            var old = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == socketName).ToList();
            foreach (var o in old)
                if (o != null) UnityEngine.Object.DestroyImmediate(o.gameObject);
        }

        private static void AddHornAndWings(
            Transform prefabRoot, Transform meshRoot, GameObject hornAsset, GameObject wingsAsset,
            Material hornMat, Material wingsMat, bool isSynty)
        {
            RemoveExistingSocket(prefabRoot, "MountHornSocket");
            RemoveExistingSocket(prefabRoot, "MountWingsSocket");

            // Compute horse-space bounds so horn & wings sit naturally regardless of internal bone axes!
            Bounds horseBounds = new Bounds(prefabRoot.position + Vector3.up * 1.0f, Vector3.one);
            bool hasB = false;
            foreach (var r in meshRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!hasB) { horseBounds = r.bounds; hasB = true; }
                else horseBounds.Encapsulate(r.bounds);
            }

            // Horn socket on Head bone: use ONLY sleek spiral unicorn horn (Horn2), hide forked Horn1!
            Transform headBone = FindBone(meshRoot, "Head", "Horse_Head", "head");
            if (hornAsset != null)
            {
                var sock = new GameObject("MountHornSocket");
                sock.transform.SetParent(headBone != null ? headBone : meshRoot, false);
                var hornGo = (GameObject)PrefabUtility.InstantiatePrefab(hornAsset, sock.transform);
                hornGo.name = "UnicornHornMesh";
                hornGo.transform.localPosition = Vector3.zero;
                hornGo.transform.localRotation = Quaternion.identity;
                hornGo.transform.localScale = Vector3.one;
                foreach (var r in hornGo.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name.Equals("Horn1", StringComparison.OrdinalIgnoreCase))
                    {
                        r.gameObject.SetActive(false);
                        continue;
                    }
                    r.sharedMaterial = hornMat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                if (headBone != null)
                {
                    // Seat sleek spiral horn flush into forehead/browplate (calibrate per model silhouette)
                    Vector3 hornPos = isSynty ? new Vector3(0f, 1.78f, 1.02f) : new Vector3(0f, 1.84f, 1.44f);
                    float hornPitch = isSynty ? 30f : 34f;
                    sock.transform.position = prefabRoot.TransformPoint(hornPos);
                    sock.transform.rotation = prefabRoot.rotation * Quaternion.Euler(hornPitch, 0f, 0f);
                    hornGo.transform.localScale = Vector3.one * (isSynty ? 0.62f : 0.68f);
                    Bounds hb = CalcBounds(hornGo);
                    Debug.Log($"[MountLibrarySetup] Horn2 attached to {headBone.name} (isSynty={isSynty}), hornBounds={hb.size}, center={hb.center}");
                }
                sock.SetActive(false);
            }

            // Wings socket on Spine2 (withers): Feathers_Poly Art mesh center is baked at y=+1.29 with 5.80m span!
            Transform spineBone = FindBone(meshRoot, "Spine2", "Spine1", "Spine");
            if (wingsAsset != null)
            {
                var sock = new GameObject("MountWingsSocket");
                sock.transform.SetParent(spineBone != null ? spineBone : meshRoot, false);
                // Place socket on the horse withers/shoulders so wings arch proudly above the saddle
                sock.transform.position = prefabRoot.TransformPoint(new Vector3(0f, 1.54f, 0.50f));
                sock.transform.rotation = prefabRoot.rotation * Quaternion.Euler(-32f, 0f, 0f);

                var wingsGo = (GameObject)PrefabUtility.InstantiatePrefab(wingsAsset, sock.transform);
                wingsGo.name = "PegasusWingsMesh";
                wingsGo.transform.localScale = Vector3.one * 0.58f; // 5.80 * 0.58 = 3.36m heroic wingspan
                wingsGo.transform.localRotation = Quaternion.identity;
                // Offset down so baked mesh center (y=1.29 * 0.58 = 0.748) rests directly on the withers socket
                wingsGo.transform.localPosition = new Vector3(0f, -1.29f * 0.58f, -0.02f);

                foreach (var r in wingsGo.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterial = wingsMat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                Bounds wb = CalcBounds(wingsGo);
                Debug.Log($"[MountLibrarySetup] Wings attached to {(spineBone != null ? spineBone.name : "meshRoot")} (isSynty={isSynty}), wingsBounds={wb.size}, center={wb.center}");
                sock.SetActive(false);
            }
        }

        private static Bounds CalcBounds(GameObject go)
        {
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        [MenuItem("RiverMarch/Horse Pro/Render Mounts Showcase (2x4)")]
        public static void RenderMountShowcase()
        {
            var cat = MountVisualCatalog.Load();
            if (cat == null)
            {
                Debug.LogError("[MountLibrarySetup] MountVisualCatalog missing. Run BuildAll first.");
                return;
            }

            string[] ids =
            {
                "mount_t1", "mount_t3", "mount_t3c", "mount_t4b",
                "mount_t5b", "mount_sp3", "mount_sp", "mount_sp2"
            };

            const int tileW = 384;
            const int tileH = 300;
            const int cols = 4;
            const int rows = 2;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var atlas = new Texture2D(tileW * cols, tileH * rows, TextureFormat.RGBA32, false);

            var stageRoot = new GameObject("__MountShowcaseStage");
            var camGo = new GameObject("__MountShowcaseCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.13f, 0.12f, 1f);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 30f;
            cam.allowHDR = false;

            var lightGo = new GameObject("__MountShowcaseLight");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            light.color = new Color(1.0f, 0.96f, 0.90f);
            lightGo.transform.rotation = Quaternion.Euler(34f, -36f, 0f);

            var fillGo = new GameObject("__MountShowcaseFill");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.75f, 0.86f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(20f, 145f, 0f);

            RenderTexture prevRt = RenderTexture.active;
            try
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    var mt = EquipmentCatalog.FindMount(ids[i]);
                    GameObject prefab = cat.ResolveHorsePrefab(mt);
                    if (prefab == null) continue;

                    GameObject inst = (GameObject)UnityEngine.Object.Instantiate(prefab, stageRoot.transform);
                    inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 130f, 0f));
                    var hv = inst.GetComponent<WarHorseVisual>() ?? inst.AddComponent<WarHorseVisual>();
                    hv.Init(null, crowdMount: false);
                    hv.ApplyMountAppearance(mt, mt.DefaultHorseArmor, null);

                    var anim = inst.GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.Play("idle", 0, 0f);
                        anim.Update(0.05f);
                    }

                    Bounds b = CalcBounds(inst);
                    float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z, 1.8f);
                    float dist = maxDim * (mt.HasWings ? 1.62f : mt.HasHorn ? 1.60f : 1.48f);
                    Vector3 center = b.center + Vector3.up * (mt.HasHorn ? 0.14f : 0.08f);
                    cam.transform.position = center + new Vector3(0.35f, maxDim * 0.18f, -dist);
                    cam.transform.LookAt(center);

                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;

                    int col = i % cols;
                    int row = (rows - 1) - (i / cols);
                    atlas.ReadPixels(new Rect(0, 0, tileW, tileH), col * tileW, row * tileH);

                    UnityEngine.Object.DestroyImmediate(inst);
                }
                atlas.Apply();
                string outPath = Path.Combine(Directory.GetCurrentDirectory(), "verify_mounts_showcase.png");
                File.WriteAllBytes(outPath, atlas.EncodeToPNG());
                Debug.Log($"[MountLibrarySetup] Wrote {outPath} ({atlas.width}x{atlas.height})");

                // Also render a 1x4 SyntyHorse gait sheet (idle / walk / trot / gallop) to verify retargeted clips!
                if (cat.syntySkeletonCompatible && cat.syntyWarHorsePrefab != null)
                {
                    string[] gaits = { "idle", "walk", "trot", "gallop" };
                    var gAtlas = new Texture2D(tileW * 4, tileH, TextureFormat.RGBA32, false);
                    var mt = EquipmentCatalog.FindMount("mount_t4b");
                    for (int g = 0; g < gaits.Length; g++)
                    {
                        GameObject inst = UnityEngine.Object.Instantiate(cat.syntyWarHorsePrefab, stageRoot.transform);
                        inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 118f, 0f));
                        var hv = inst.GetComponent<WarHorseVisual>() ?? inst.AddComponent<WarHorseVisual>();
                        hv.Init(null, crowdMount: false);
                        hv.ApplyMountAppearance(mt, 0, null);
                        var anim = inst.GetComponentInChildren<Animator>(true);
                        if (anim != null && anim.runtimeAnimatorController != null)
                        {
                            anim.Play(gaits[g], 0, 0.35f);
                            anim.Update(0.05f);
                        }
                        Bounds b = CalcBounds(inst);
                        float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z, 1.8f);
                        Vector3 center = b.center + Vector3.up * 0.06f;
                        cam.transform.position = center + new Vector3(0.3f, maxDim * 0.14f, -maxDim * 1.50f);
                        cam.transform.LookAt(center);
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture.active = rt;
                        gAtlas.ReadPixels(new Rect(0, 0, tileW, tileH), g * tileW, 0);
                        UnityEngine.Object.DestroyImmediate(inst);
                    }
                    gAtlas.Apply();
                    string gOut = Path.Combine(Directory.GetCurrentDirectory(), "verify_synty_gaits.png");
                    File.WriteAllBytes(gOut, gAtlas.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(gAtlas);
                    Debug.Log($"[MountLibrarySetup] Wrote {gOut}");
                }
            }
            finally
            {
                RenderTexture.active = prevRt;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(stageRoot);
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(atlas);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            // Run RigSanityValidator
            RigSanityValidator.ValidateAll();
        }
    }
}

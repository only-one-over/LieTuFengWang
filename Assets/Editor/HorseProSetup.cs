using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Builds the upgraded Horse Animset Pro Poly Art warhorse prefab (Assets/Resources/HorsePro/ProWarHorse.prefab)
    /// and its 7-clip AnimatorController (idle / walk / trot / canter / gallop / sprint / fall)
    /// using only extracted FBX/PNG assets with clean URP/Lit materials (enableInstancing = false).
    /// </summary>
    public static class HorseProSetup
    {
        private const string BaseDir = "Assets/ThirdParty/HorsePro";
        private const string ModelFbx = BaseDir + "/Horse_PolyArt.fbx";
        private const string TexPath = BaseDir + "/Horse_PolyArt_Tex1.png";
        private const string MatPath = BaseDir + "/ProWarHorse_URP.mat";
        private const string CtrlPath = BaseDir + "/ProWarHorse.controller";
        private const string PrefabPath = "Assets/Resources/HorsePro/ProWarHorse.prefab";

        [InitializeOnLoadMethod]
        private static void ScheduleHorseBinding()
        {
            EditorApplication.delayCall += SyncHorseBinding;
        }

        [MenuItem("RiverMarch/Horse Pro/Sync gait bindings")]
        private static void SyncHorseBinding()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            BindGaits(AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath),
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelFbx));
        }

        private static void BindGaits(AnimatorController controller, GameObject horse)
        {
            if (!controller || !horse) return;
            var root = horse.transform;
            var replacements = new Dictionary<AnimationClip, AnimationClip>();
            foreach (var entry in controller.layers[0].stateMachine.states)
            {
                var source = entry.state.motion as AnimationClip;
                if (!source || source.humanMotion || AssetDatabase.GetAssetPath(source) == CtrlPath) continue;
                if (!replacements.TryGetValue(source, out var clip))
                {
                    clip = null;
                    foreach (var binding in AnimationUtility.GetCurveBindings(source))
                    {
                        // Some FBX import settings preserve the animation-only Root above CG.
                        if (binding.type != typeof(Transform) || !binding.path.StartsWith("Root/CG", System.StringComparison.Ordinal)
                            || root.Find(binding.path)) continue;
                        var target = binding;
                        target.path = binding.path.Substring("Root/".Length);
                        if (!root.Find(target.path) || AnimationUtility.GetEditorCurve(source, target) != null) continue;
                        var curve = AnimationUtility.GetEditorCurve(source, binding);
                        if (curve == null) continue;
                        if (!clip) clip = Object.Instantiate(source);
                        AnimationUtility.SetEditorCurve(clip, binding, null);
                        AnimationUtility.SetEditorCurve(clip, target, curve);
                    }
                    replacements[source] = clip;
                    if (clip)
                    {
                        clip.name = source.name + "_HorseMesh";
                        AssetDatabase.AddObjectToAsset(clip, controller);
                    }
                }
                if (!clip) continue;
                entry.state.motion = clip;
                EditorUtility.SetDirty(entry.state);
            }
            if (!replacements.Values.Any(c => c != null)) return;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }

        private static readonly (string file, string clipName, string[] states, bool loop)[] Specs =
        {
            ("h_idle.fbx", "h_idle", new[] { "idle" }, true),
            ("h_walk.fbx", "h_walk", new[] { "walk" }, true),
            ("h_trot.fbx", "h_trot", new[] { "trot" }, true),
            ("h_canter.fbx", "h_canter", new[] { "canter" }, true),
            ("h_gallop.fbx", "h_gallop", new[] { "gallop", "charge" }, true),
            ("h_sprint.fbx", "h_sprint", new[] { "sprint" }, true),
            ("h_death.fbx", "h_death", new[] { "fall" }, false),
        };

        [MenuItem("RiverMarch/Horse Pro/Build ProWarHorse Prefab")]
        public static GameObject BuildPrefab()
        {
            if (!File.Exists(ModelFbx))
            {
                Debug.LogWarning("[HorseProSetup] Missing " + ModelFbx + " — run Tools/Studio/stage_horse_model.py first.");
                return null;
            }

            // Ensure base model is Generic rig (Malbers horse skeleton)
            var mImp = AssetImporter.GetAtPath(ModelFbx) as ModelImporter;
            if (mImp != null && mImp.animationType != ModelImporterAnimationType.Generic)
            {
                mImp.animationType = ModelImporterAnimationType.Generic;
                mImp.SaveAndReimport();
            }

            // Configure clips & build controller
            var loaded = new List<(string[] states, AnimationClip clip)>();
            foreach (var (file, clipName, states, loop) in Specs)
            {
                string path = BaseDir + "/" + file;
                if (!File.Exists(path)) continue;
                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp != null)
                {
                    bool dirty = false;
                    if (imp.animationType != ModelImporterAnimationType.Generic)
                    {
                        imp.animationType = ModelImporterAnimationType.Generic;
                        dirty = true;
                    }
                    var clips = imp.defaultClipAnimations;
                    if (clips != null && clips.Length > 0)
                    {
                        var c = clips[0];
                        c.name = clipName;
                        c.loopTime = loop;
                        c.loopPose = loop;
                        clips[0] = c;
                        imp.clipAnimations = clips;
                        dirty = true;
                    }
                    if (dirty) imp.SaveAndReimport();
                }
                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                    .OfType<AnimationClip>()
                    .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
                if (clip != null) loaded.Add((states, clip));
            }

            if (loaded.Count == 0)
            {
                Debug.LogWarning("[HorseProSetup] No horse clips loaded.");
                return null;
            }

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);
            var sm = ctrl.layers[0].stateMachine;
            AnimatorState defaultState = null;
            foreach (var (states, clip) in loaded)
            {
                foreach (string state in states)
                {
                    var st = sm.AddState(state);
                    st.motion = clip;
                    if (state == "idle") defaultState = st;
                }
            }
            if (defaultState != null) sm.defaultState = defaultState;

            // Create/upgrade clean mobile-friendly URP_ForgeHero material (golden rim + metallic glint, zero multi-light overhead!)
            Shader horseSh = Shader.Find("RiverMarch/URP_ForgeHero") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(horseSh);
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else if (mat.shader != horseSh)
            {
                mat.shader = horseSh;
            }
            mat.enableInstancing = false;
            mat.SetFloat("_Smoothness", 0.32f);
            mat.SetFloat("_Metallic", 0.14f);
            if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", 0.30f);
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            EditorUtility.SetDirty(mat);

            // Assemble reusable prefab with calibrated saddleSocket
            GameObject modelSrc = AssetDatabase.LoadAssetAtPath<GameObject>(ModelFbx);
            BindGaits(ctrl, modelSrc);
            var root = new GameObject("ProWarHorse");
            var horseInst = (GameObject)PrefabUtility.InstantiatePrefab(modelSrc, root.transform);
            horseInst.name = "HorseMesh";
            horseInst.transform.localPosition = Vector3.zero;
            horseInst.transform.localRotation = Quaternion.identity;
            horseInst.transform.localScale = Vector3.one;

            foreach (var r in horseInst.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterial = mat;

            var anim = horseInst.GetComponent<Animator>();
            if (anim == null) anim = horseInst.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var seat = HorseProSeat.Bind(horseInst.transform);
            Transform saddleParent = seat?.Anchor ?? horseInst.transform;
            var saddleGo = new GameObject("saddleSocket");
            saddleGo.transform.SetParent(saddleParent, false);
            saddleGo.transform.position = seat?.Position ?? root.transform.TransformPoint(new Vector3(0f, 1.49f, .05f));
            saddleGo.transform.rotation = root.transform.rotation;

            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath)!);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HorseProSetup] Built {PrefabPath} with {loaded.Count} gait clips.");
            return prefab;
        }
    }
}

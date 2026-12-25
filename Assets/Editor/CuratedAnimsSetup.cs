using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Builds WeaponMoves.controller exclusively from cohesive same-source Pro mocap packs:
    /// - Pro_Sword_And_Shield_Pack (1H sword & shield: idle/walk/run/block/4-hit slash combo/heavy/impact/death)
    /// - Pro_Melee_Axe_Pack (2H heavy sword/axe/guandao + unarmed locomotion: idle/walk/run/block/4-hit cleave combo)
    /// - Pro_Longbow_Pack (bow draw/aim/recoil)
    /// - Horse Animset Pro (7 mounted rider clips: ride_idle/walk/trot/gallop/sprint/weapon_sword/weapon_spear)
    /// All on-foot clips bake root transform in-place so idle <-> walk <-> run <-> attack stay rock-solid.
    /// </summary>
    public static class CuratedAnimsSetup
    {
        private const string AnimDir = "Assets/ThirdParty/CuratedAnims";
        public const string CtrlPath = AnimDir + "/WeaponMoves.controller";

        private static readonly (string file, string clipName, string[] states, bool loop)[] Specs =
        {
            // 1. Pro_Sword_And_Shield_Pack (default cohesive 1H sword & shield moveset)
            ("pro_sw_idle.fbx",       "pro_sw_idle",       new[] { "idle", "sword_idle" }, true),
            ("pro_sw_walk.fbx",       "pro_sw_walk",       new[] { "walk", "sword_walk" }, true),
            ("pro_sw_run.fbx",        "pro_sw_run",        new[] { "charge", "dash", "sword_run" }, true),
            ("pro_sw_block_idle.fbx", "pro_sw_block_idle", new[] { "block_idle", "guard_up", "guard_left", "guard_right", "guard_down" }, true),
            ("pro_sw_slash_1.fbx",    "pro_sw_slash_1",    new[] { "sword_slash", "right" }, false),
            ("pro_sw_slash_2.fbx",    "pro_sw_slash_2",    new[] { "sword_slash_2", "sword_attack", "left" }, false),
            ("pro_sw_slash_3.fbx",    "pro_sw_slash_3",    new[] { "sword_slash_3", "up" }, false),
            ("pro_sw_slash_4.fbx",    "pro_sw_slash_4",    new[] { "sword_slash_4", "down" }, false),
            ("pro_sw_heavy.fbx",      "pro_sw_heavy",      new[] { "sword_heavy" }, false),
            ("pro_sw_impact.fbx",     "pro_sw_impact",     new[] { "hit_right", "hit_left", "hit_up", "hit_down" }, false),
            ("pro_sw_death.fbx",      "pro_sw_death",      new[] { "fall", "fall_back" }, false),

            // 2. Pro_Melee_Axe_Pack (cohesive 2H greatsword / poleaxe / guandao moveset)
            ("pro_axe_idle.fbx",      "pro_axe_idle",      new[] { "heavy_idle", "greatsword_idle", "polearm_idle" }, true),
            ("pro_axe_walk.fbx",      "pro_axe_walk",      new[] { "heavy_walk", "greatsword_walk", "polearm_walk" }, true),
            ("pro_axe_run.fbx",       "pro_axe_run",       new[] { "heavy_run", "greatsword_run", "polearm_run" }, true),
            ("pro_axe_block.fbx",     "pro_axe_block",     new[] { "heavy_block" }, true),
            ("pro_axe_right.fbx",     "pro_axe_right",     new[] { "heavy_right", "greatsword_slash" }, false),
            ("pro_axe_left.fbx",      "pro_axe_left",      new[] { "heavy_left" }, false),
            ("pro_axe_up.fbx",        "pro_axe_up",        new[] { "heavy_up", "heavy" }, false),
            ("pro_axe_down.fbx",      "pro_axe_down",      new[] { "heavy_down" }, false),

            // Unarmed locomotion (from Pro_Melee_Axe_Pack) + quick punch
            ("pro_unarmed_idle.fbx",  "pro_unarmed_idle",  new[] { "unarmed_idle", "breathing_idle" }, true),
            ("pro_unarmed_walk.fbx",  "pro_unarmed_walk",  new[] { "unarmed_walk" }, true),
            ("pro_unarmed_run.fbx",   "pro_unarmed_run",   new[] { "unarmed_run" }, true),
            ("boxing.fbx",            "boxing",            new[] { "unarmed_attack" }, false),

            // Polearm forward thrust
            ("bayonet_stab.fbx",      "bayonet_stab",      new[] { "spear_stab" }, false),

            // 3. Pro_Longbow_Pack
            ("pro_bow_draw.fbx",      "pro_bow_draw",      new[] { "bow_draw" }, false),
            ("pro_bow_aim.fbx",       "pro_bow_aim",       new[] { "bow_aim" }, true),
            ("pro_bow_fire.fbx",      "pro_bow_fire",      new[] { "bow_fire" }, false),

            // 4. Horse Animset Pro mounted rider clips
            ("ride_idle.fbx",         "ride_idle",         new[] { "ride_idle", "ride_legs" }, true),
            ("ride_walk.fbx",         "ride_walk",         new[] { "ride_walk" }, true),
            ("ride_trot.fbx",         "ride_trot",         new[] { "ride_trot" }, true),
            ("ride_gallop.fbx",       "ride_gallop",       new[] { "ride_gallop" }, true),
            ("ride_sprint.fbx",       "ride_sprint",       new[] { "ride_sprint" }, true),
            ("ride_weapon_sword.fbx", "ride_weapon_sword", new[] { "ride_weapon_sword" }, true),
            ("ride_weapon_spear.fbx", "ride_weapon_spear", new[] { "ride_weapon_spear" }, true),
        };

        [MenuItem("RiverMarch/Animations/Build Curated Weapon Controller")]
        public static RuntimeAnimatorController BuildController()
        {
            if (!Directory.Exists(AnimDir))
            {
                Debug.LogWarning("[CuratedAnimsSetup] Missing " + AnimDir);
                return null;
            }

            var loaded = new List<(string[] states, AnimationClip clip, bool loop)>();
            foreach (var (file, clipName, states, loop) in Specs)
            {
                string path = AnimDir + "/" + file;
                if (!File.Exists(path)) continue;

                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp != null)
                {
                    bool dirty = false;
                    if (imp.animationType != ModelImporterAnimationType.Human)
                    {
                        imp.animationType = ModelImporterAnimationType.Human;
                        imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                        dirty = true;
                    }
                    var clips = imp.defaultClipAnimations;
                    if (clips != null && clips.Length > 0)
                    {
                        var c = clips[0];
                        c.name = clipName;
                        c.loopTime = loop;
                        c.loopPose = loop;
                        c.lockRootRotation = true;
                        c.lockRootHeightY = true;
                        c.lockRootPositionXZ = true;
                        c.keepOriginalOrientation = true;
                        c.keepOriginalPositionY = true;
                        c.keepOriginalPositionXZ = false;
                        clips[0] = c;
                        imp.clipAnimations = clips;
                        dirty = true;
                    }
                    if (dirty) imp.SaveAndReimport();
                }

                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                    .OfType<AnimationClip>()
                    .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
                if (clip != null) loaded.Add((states, clip, loop));
            }

            if (loaded.Count == 0)
            {
                Debug.LogWarning("[CuratedAnimsSetup] No animation clips loaded from " + AnimDir);
                return null;
            }

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);
            var sm = ctrl.layers[0].stateMachine;
            AnimatorState defaultState = null;

            var stateMap = new Dictionary<string, AnimatorState>();
            foreach (var (states, clip, _) in loaded)
            {
                foreach (string state in states)
                {
                    if (stateMap.ContainsKey(state)) continue;
                    var st = sm.AddState(state);
                    st.motion = clip;
                    if (state == "polearm_run") st.speed = 1.15f;
                    stateMap[state] = st;
                    if (state == "idle") defaultState = st;
                }
            }

            if (defaultState != null)
            {
                sm.defaultState = defaultState;
                foreach (var (states, _, loop) in loaded)
                {
                    if (loop) continue;
                    foreach (string state in states)
                    {
                        if (state == "fall" || state == "fall_back") continue;
                        if (!stateMap.TryGetValue(state, out var st)) continue;
                        var tr = st.AddTransition(defaultState);
                        tr.hasExitTime = true;
                        tr.exitTime = 0.88f;
                        tr.duration = 0.14f;
                    }
                }
            }

            HeroMotionSetup.Sync(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CuratedAnimsSetup] Built {CtrlPath} with {stateMap.Count} Humanoid states from {loaded.Count} cohesive Pro/HorsePro clips.");
            return ctrl;
        }
    }
}

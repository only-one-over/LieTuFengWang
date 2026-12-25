using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RiverMarch.Editor
{
    // Bake the Generic rig once. Runtime riders don't need an AvatarMask or a second Animator layer.
    internal static class TroopMotionSetup
    {
        const string Path = "Assets/Art/Soldiers/Soldier.controller";

        [InitializeOnLoadMethod]
        static void Schedule() => EditorApplication.delayCall += Sync;

        [MenuItem("RiverMarch/Animations/Sync troop motions")]
        static void Sync()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                Install(AssetDatabase.LoadAssetAtPath<AnimatorController>(Path));
        }

        internal static void Install(AnimatorController controller)
        {
            if (!controller) return;
            var machine = controller.layers[0].stateMachine;
            var states = machine.states.ToDictionary(c => c.state.name, c => c.state);
            bool changed = false;
            void Bake(string id, string legs, string torso, bool loop, float hold = -1)
            {
                if (states.ContainsKey(id) || !states.TryGetValue(legs, out var lower) ||
                    !states.TryGetValue(torso, out var upper) ||
                    !(lower.motion is AnimationClip seat) || !(upper.motion is AnimationClip action)) return;
                float duration = loop ? seat.length : action.length;
                if (duration <= 0) return;
                var bindings = new List<EditorCurveBinding>();
                var curves = new List<AnimationCurve>();
                int frames = Mathf.Max(2, Mathf.RoundToInt(duration * 24));
                void Sample(AnimationClip source, bool top)
                {
                    foreach (var b in AnimationUtility.GetCurveBindings(source))
                    {
                        if (b.type != typeof(Transform)) continue;
                        bool upperBone = b.path.Split('/').Contains("spine");
                        if (upperBone != top) continue;
                        var original = AnimationUtility.GetEditorCurve(source, b);
                        if (original == null) continue;
                        var keys = new Keyframe[frames + 1];
                        for (int i = 0; i <= frames; i++)
                        {
                            float phase = (float)i / frames;
                            float t = top && hold >= 0 ? hold : phase;
                            keys[i] = new Keyframe(duration * phase, original.Evaluate(source.length * t));
                        }
                        var curve = new AnimationCurve(keys);
                        for (int i = 1; i < frames; i++) curve.SmoothTangents(i, 0);
                        bindings.Add(b);
                        curves.Add(curve);
                    }
                }
                Sample(seat, false);
                int lowerCount = curves.Count;
                Sample(action, true);
                if (lowerCount == 0 || curves.Count == lowerCount) return;
                var clip = new AnimationClip { name = id, frameRate = 24 };
                AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
                clip.EnsureQuaternionContinuity();
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = loop;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                AssetDatabase.AddObjectToAsset(clip, controller);
                machine.AddState(id).motion = clip;
                changed = true;
            }

            Bake("seat_sword", "ride_legs", "idle", true);
            Bake("seat_lance", "ride_legs", "spear_thrust", true, .18f);
            Bake("seat_bow", "ride_legs", "bow_draw", true, .24f);
            Bake("seat_guard", "ride_legs", "guard_up", true, .85f);
            foreach (var move in new[] { "right", "left", "up", "down", "spear_thrust", "bow_draw",
                                         "hit_right", "hit_left", "hit_up", "hit_down" })
                Bake("seat_" + move, "ride_legs", move, false);
            foreach (var move in new[] { "idle", "walk", "charge" })
            {
                Bake("pike_" + move, move, "spear_thrust", true, .18f);
                Bake("bow_" + move, move, "bow_draw", true, .23f);
                Bake("crossbow_" + move, move, "bow_draw", true, .39f);
                Bake("axe_" + move, move, "guard_right", true, .5f);
            }
            if (!changed) return;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }
    }
}

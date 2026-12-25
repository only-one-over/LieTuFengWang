using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RiverMarch.Editor
{
    internal static class HeroMotionSetup
    {
        [InitializeOnLoadMethod]
        static void OnLoad() => EditorApplication.delayCall += Install;

        [MenuItem("RiverMarch/Animations/Sync hero motions")]
        static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CuratedAnimsSetup.CtrlPath);
            if (ctrl) Sync(ctrl);
        }

        internal static void Sync(AnimatorController ctrl)
        {
            var layers = ctrl.layers;
            var body = layers[0].stateMachine;
            bool changed = !layers[0].iKPass;
            layers[0].iKPass = true;
            var arms = layers.FirstOrDefault(l => l.name == HeroMotion.RiderLayer);
            if (arms == null)
            {
                var mask = new AvatarMask { name = "RiderUpperBody" };
                for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                {
                    var part = (AvatarMaskBodyPart)i;
                    mask.SetHumanoidBodyPartActive(part, part == AvatarMaskBodyPart.Body || part == AvatarMaskBodyPart.Head ||
                        part == AvatarMaskBodyPart.LeftArm || part == AvatarMaskBodyPart.RightArm);
                }
                AssetDatabase.AddObjectToAsset(mask, ctrl);
                ctrl.layers = layers;
                ctrl.AddLayer(HeroMotion.RiderLayer);
                layers = ctrl.layers;
                arms = layers[layers.Length - 1];
                arms.avatarMask = mask;
                arms.defaultWeight = 0;
                changed = true;
            }
            if (!ctrl.parameters.Any(p => p.name == HeroMotion.RiderSpeed))
            {
                ctrl.AddParameter(new AnimatorControllerParameter { name = HeroMotion.RiderSpeed,
                    type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
                changed = true;
            }

            var baseStates = body.states.ToDictionary(c => c.state.name, c => c.state);
            var riderStates = arms.stateMachine.states.ToDictionary(c => c.state.name, c => c.state);
            foreach (var entry in HeroMotion.Library)
            {
                string key = entry.loop ? entry.state : "hero_" + entry.state;
                bool upper = !entry.loop || entry.state.StartsWith("ride_weapon_") ||
                    entry.state == "guard_up" || entry.state == "heavy_block" || entry.state == "shield_guard" || entry.state == "bow_aim";
                if (baseStates.ContainsKey(key) && (!upper || riderStates.ContainsKey(key))) continue;
                var path = char.IsUpper(entry.source[0]) ? HeroLibraryImporter.Path :
                    "Assets/ThirdParty/CuratedAnims/" + entry.source + ".fbx";
                var clip = AssetDatabase.LoadAllAssetsAtPath(path)
                    .OfType<AnimationClip>().FirstOrDefault(c => c.name == entry.source && c.humanMotion);
                if (!clip) continue;
                // Separate one-shots have no automatic exit to the generic sword idle.
                if (!baseStates.ContainsKey(key)) body.AddState(key).motion = clip;
                if (upper && !riderStates.ContainsKey(key))
                {
                    var st = arms.stateMachine.AddState(key);
                    st.motion = clip;
                    st.speedParameter = HeroMotion.RiderSpeed;
                    st.speedParameterActive = true;
                }
                changed = true;
            }
            if (!changed) return;
            ctrl.layers = layers;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssetIfDirty(ctrl);
        }
    }
}

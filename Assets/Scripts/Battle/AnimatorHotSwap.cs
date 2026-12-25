using System;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Seamless runtime AnimatorOverrideController hot-swap utility.
    /// Snapshots every layer's active state/normalizedTime/weight and all Float/Int/Bool parameters
    /// before Rebind(), then restores them cleanly and evaluates Update(0f) so swapping weapons
    /// mid-run or mid-ride never causes foot sliding or a 1-frame T-pose flash.
    /// </summary>
    public static class AnimatorHotSwap
    {
        public struct LayerSnapshot
        {
            public int FullPathHash;
            public int ShortNameHash;
            public float NormalizedTime;
            public float Weight;
            public bool Valid;
        }

        private struct ParamSnapshot
        {
            public int NameHash;
            public AnimatorControllerParameterType Type;
            public float FloatVal;
            public int IntVal;
            public bool BoolVal;
        }

        public static bool Swap(Animator anim, RuntimeAnimatorController nextController, float fallbackSpeed = 1f)
        {
            if (anim == null || nextController == null) return false;
            if (anim.runtimeAnimatorController == nextController) return false;

            int layerCount = anim.layerCount;
            var layers = new LayerSnapshot[layerCount];
            for (int i = 0; i < layerCount; i++)
            {
                AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(i);
                layers[i] = new LayerSnapshot
                {
                    FullPathHash = st.fullPathHash,
                    ShortNameHash = st.shortNameHash,
                    NormalizedTime = st.normalizedTime,
                    Weight = anim.GetLayerWeight(i),
                    Valid = st.fullPathHash != 0 || st.shortNameHash != 0
                };
            }

            var origParams = anim.parameters;
            var paramSnaps = new ParamSnapshot[origParams != null ? origParams.Length : 0];
            for (int i = 0; i < paramSnaps.Length; i++)
            {
                var p = origParams[i];
                var snap = new ParamSnapshot { NameHash = p.nameHash, Type = p.type };
                switch (p.type)
                {
                    case AnimatorControllerParameterType.Float: snap.FloatVal = anim.GetFloat(p.nameHash); break;
                    case AnimatorControllerParameterType.Int: snap.IntVal = anim.GetInteger(p.nameHash); break;
                    case AnimatorControllerParameterType.Bool: snap.BoolVal = anim.GetBool(p.nameHash); break;
                }
                paramSnaps[i] = snap;
            }

            float prevSpeed = anim.speed;
            bool prevRootMotion = anim.applyRootMotion;

            anim.runtimeAnimatorController = nextController;
            anim.applyRootMotion = false;
            anim.Rebind();

            // Restore parameters present on the target controller
            var nextParams = anim.parameters;
            for (int i = 0; i < paramSnaps.Length; i++)
            {
                var snap = paramSnaps[i];
                bool exists = false;
                if (nextParams != null)
                {
                    for (int j = 0; j < nextParams.Length; j++)
                    {
                        if (nextParams[j].nameHash == snap.NameHash && nextParams[j].type == snap.Type)
                        {
                            exists = true;
                            break;
                        }
                    }
                }
                if (!exists) continue;
                switch (snap.Type)
                {
                    case AnimatorControllerParameterType.Float: anim.SetFloat(snap.NameHash, snap.FloatVal); break;
                    case AnimatorControllerParameterType.Int: anim.SetInteger(snap.NameHash, snap.IntVal); break;
                    case AnimatorControllerParameterType.Bool: anim.SetBool(snap.NameHash, snap.BoolVal); break;
                }
            }

            // Restore each layer's weight & playback phase cleanly
            int newLayerCount = anim.layerCount;
            for (int i = 0; i < Math.Min(layerCount, newLayerCount); i++)
            {
                var ls = layers[i];
                anim.SetLayerWeight(i, ls.Weight);
                if (!ls.Valid) continue;
                if (anim.HasState(i, ls.FullPathHash))
                    anim.Play(ls.FullPathHash, i, ls.NormalizedTime);
                else if (anim.HasState(i, ls.ShortNameHash))
                    anim.Play(ls.ShortNameHash, i, ls.NormalizedTime);
            }

            anim.speed = prevSpeed > 0.001f ? prevSpeed : fallbackSpeed;
            anim.applyRootMotion = prevRootMotion;
            anim.Update(0f);
            return true;
        }
    }
}

using UnityEngine;
using Hand = RiverMarch.Battle.ModularHeroAppearance.HandGrip;

namespace RiverMarch.Battle
{
    // The retargeted polearm takes cross their wrists at contact. Guide both grips
    // along one shaft in the actor's frame, without moving the feet or the spine.
    internal static class PolearmGrip
    {
        private static readonly int Thrust = Animator.StringToHash("spear_thrust");
        private static readonly int Left = Animator.StringToHash("left");
        private static readonly int Right = Animator.StringToHash("right");
        private static readonly int Up = Animator.StringToHash("up");
        private static readonly int Down = Animator.StringToHash("down");
        private static readonly int Heavy = Animator.StringToHash("heavy");
        private static readonly int Charge = Animator.StringToHash("charge");
        private static readonly int Guard = Animator.StringToHash("guard_up");

        // x = yaw, y = elevation, z = extension. Match the middle of the attack window.
        private static Vector3 Motion(AnimatorStateInfo state, bool mounted)
        {
            int id = state.shortNameHash;
            Vector3 rest = mounted ? new Vector3(5f, 34f, 0f) : new Vector3(-18f, 39f, 0f);
            if (id == Charge || id == Guard) return new Vector3(-10f, 10f, .04f);
            if (id != Thrust && id != Left && id != Right && id != Up && id != Down && id != Heavy) return rest;
            float phase = state.normalizedTime;
            float enter = Mathf.SmoothStep(0f, 1f, phase / .22f);
            float exit = Mathf.SmoothStep(0f, 1f, (phase - .59f) / .32f);
            float drive = Mathf.SmoothStep(0f, 1f, (phase - .19f) / .24f);
            float follow = Mathf.SmoothStep(0f, 1f, (phase - .43f) / .23f);
            Vector3 pose;
            if (id == Thrust)
                pose = new Vector3(mounted ? 1f : -7f, mounted ? -14f : 1f, -.10f + drive * .44f - follow * .22f);
            else if (id == Left || id == Right)
            {
                float sweep = (drive + follow - 1f) * (id == Left ? 60f : -60f);
                pose = new Vector3(sweep, 19f - drive * (mounted ? 29f : 17f), .10f + (drive - follow) * .14f);
            }
            else
                pose = new Vector3(-12f, 72f - drive * 71f - follow * 13f, .05f + drive * .19f);
            return Vector3.Lerp(rest, pose, enter * (1f - exit));
        }

        internal static bool Apply(Transform body, Transform weapon, Hand right, Hand left, Animator anim,
            bool mounted, bool glaive, float offset)
        {
            if (!anim || !anim.isHuman || !anim.isActiveAndEnabled || !anim.runtimeAnimatorController ||
                right == null || left == null) return false;
            int layer = mounted && anim.layerCount > 1 ? 1 : 0;
            var state = anim.GetCurrentAnimatorStateInfo(layer);
            Vector3 pose = Motion(state, mounted);
            if (anim.IsInTransition(layer))
                pose = Vector3.Lerp(pose, Motion(anim.GetNextAnimatorStateInfo(layer), mounted),
                    anim.GetAnimatorTransitionInfo(layer).normalizedTime);
            if (layer > 0) pose = Vector3.Lerp(new Vector3(5f, 34f, 0f), pose, anim.GetLayerWeight(layer));

            // Some source takes are finishing blows to a prone target. Limit the
            // lean to keep an upright opponent in sight and the shaft below the chin.
            if (!mounted && state.normalizedTime < 1.05f &&
                (state.shortNameHash == Thrust || state.shortNameHash == Up || state.shortNameHash == Left ||
                 state.shortNameHash == Right || state.shortNameHash == Down || state.shortNameHash == Heavy))
            {
                var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                if (spine)
                {
                    Vector3 axisUp = (right.wrist.parent.parent.position + left.wrist.parent.parent.position) * .5f - spine.position;
                    if (axisUp.sqrMagnitude > .001f && Vector3.Dot(axisUp.normalized, body.up) < .86f)
                    {
                        var limited = Vector3.RotateTowards(body.up, axisUp.normalized, .54f, 0f);
                        spine.rotation = Quaternion.FromToRotation(axisUp, limited) * spine.rotation;
                    }
                }
            }

            Vector3 axis = Quaternion.Euler(-pose.y, pose.x, 0f) * Vector3.forward;
            Vector3 shoulders = body.InverseTransformPoint(
                (right.wrist.parent.parent.position + left.wrist.parent.parent.position) * .5f);
            bool couched = mounted && !glaive;
            float height = Mathf.Clamp(shoulders.y - .25f, .94f, 1.22f);
            Vector3 pivot = new Vector3(couched ? .42f : .20f, height,
                Mathf.Clamp(shoulders.z, -.12f, .26f) + .14f + pose.z);
            Vector3 grip = couched ? pivot : pivot - axis * .16f;
            Vector3 support = couched ? new Vector3(-.12f, height - .06f, .40f) : pivot + axis * .21f;
            left.Reach(body.TransformPoint(support), -body.right - body.up * .86f, 1f);
            Vector3 shaft = body.TransformDirection(axis);
            Vector3 rear = couched ? body.TransformPoint(grip) : left.Center - body.TransformVector(axis * .37f);
            right.Reach(rear, body.right - body.up * .74f, 1f);

            if (!couched)
            {
                Vector3 line = left.Center - right.Center;
                if (Vector3.Dot(line, shaft) > .10f)
                    shaft = Vector3.RotateTowards(shaft, line.normalized, .25f, 0f);
            }
            Vector3 edge = Vector3.ProjectOnPlane(-body.up, shaft);
            weapon.rotation = Quaternion.LookRotation(edge, shaft);
            weapon.localPosition = right.center - right.wrist.InverseTransformDirection(shaft) * (offset * weapon.localScale.y);
            return true;
        }
    }
}

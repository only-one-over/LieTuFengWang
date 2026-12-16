using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Combat
{
    /// <summary>
    /// Lightweight, zero-GC mobile Verlet spring-bone solver with capsule collision push-out.
    /// Drives modular secondary chains (hair ponytails, silk ribbons, helmet plumes, capes,
    /// and articulated skirt/tasset panels) cleanly in LateUpdate after Animator evaluation.
    /// </summary>
    [DefaultExecutionOrder(120)]
    public sealed class SecondarySpringBone : MonoBehaviour
    {
        [Serializable]
        public sealed class CapsuleColliderDef
        {
            public Transform boneA;
            public Vector3 localOffsetA;
            public Transform boneB;
            public Vector3 localOffsetB;
            public float radius = 0.11f;
        }

        [Serializable]
        public sealed class SpringNode
        {
            public Transform bone;
            public Quaternion restLocalRotation = Quaternion.identity;
            public Vector3 localAimAxis = Vector3.up;
            public float boneLength = 0.22f;
        }

        [Serializable]
        public sealed class SpringChain
        {
            public string name;
            public List<SpringNode> nodes = new();
            [Range(0.5f, 40f)] public float stiffness = 12f;
            [Range(0.05f, 0.95f)] public float drag = 0.28f;
            public float gravity = 8.5f;
            public float windStrength = 1.4f;
            public float nodeRadius = 0.03f;
            [Range(5f, 85f)] public float maxAngleDeg = 48f;
            public float windPhaseOffset;
            public bool collideWithLegs = true;
            public bool collideWithTorso = true;
        }

        [SerializeField] private List<SpringChain> chains = new();
        [SerializeField] private List<CapsuleColliderDef> torsoColliders = new();
        [SerializeField] private List<CapsuleColliderDef> legColliders = new();
        [SerializeField] private Vector3 baseWindDirection = new(-0.55f, 0.08f, -0.82f);
        [SerializeField] private float teleportResetDistance = 1.6f;

        private struct NodeState
        {
            public Vector3 currTip;
            public Vector3 prevTip;
        }

        private NodeState[][] _states;
        private Vector3 _lastRootPos;
        private bool _initialized;

        public int ChainCount => chains != null ? chains.Count : 0;

        private void OnEnable()
        {
            ResetPose();
        }

        public void ResetPose()
        {
            EnsureStateBuffers();
            _lastRootPos = transform.position;
            if (chains == null || _states == null) return;

            for (int c = 0; c < chains.Count; c++)
            {
                SpringChain chain = chains[c];
                NodeState[] st = _states[c];
                for (int i = 0; i < chain.nodes.Count; i++)
                {
                    SpringNode n = chain.nodes[i];
                    if (n.bone == null) continue;
                    n.bone.localRotation = n.restLocalRotation;
                    Vector3 tip = n.bone.position + n.bone.rotation * (n.localAimAxis * n.boneLength);
                    st[i].currTip = tip;
                    st[i].prevTip = tip;
                }
            }
            _initialized = true;
        }

        public void StepPreview(int iterations = 18, float dt = 0.02f, float simTime = 0.6f)
        {
            ResetPose();
            for (int i = 0; i < iterations; i++)
            {
                Simulate(dt, simTime + i * dt);
            }
        }

        private void LateUpdate()
        {
            if (!_initialized)
            {
                ResetPose();
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0.0001f) return;

            if ((transform.position - _lastRootPos).sqrMagnitude > teleportResetDistance * teleportResetDistance)
            {
                ResetPose();
                return;
            }
            _lastRootPos = transform.position;

            Simulate(Mathf.Min(dt, 0.033f), Time.time);
        }

        private void Simulate(float dt, float time)
        {
            if (chains == null || _states == null) return;

            float dtSq = dt * dt;
            Vector3 windDir = baseWindDirection.sqrMagnitude > 0.0001f ? baseWindDirection.normalized : Vector3.back;
            float scale = Mathf.Max(0.01f, transform.lossyScale.y);

            for (int c = 0; c < chains.Count; c++)
            {
                SpringChain chain = chains[c];
                NodeState[] st = _states[c];
                if (chain.nodes == null || st == null) continue;

                float damp = 1f - Mathf.Clamp01(chain.drag);
                float gust = 0.65f + 0.35f * Mathf.Sin(time * 2.15f + chain.windPhaseOffset)
                             + 0.20f * Mathf.Sin(time * 4.7f + chain.windPhaseOffset * 1.7f);
                Vector3 extForce = Vector3.down * chain.gravity + windDir * (chain.windStrength * gust);

                for (int i = 0; i < chain.nodes.Count; i++)
                {
                    SpringNode n = chain.nodes[i];
                    if (n.bone == null || n.bone.parent == null) continue;

                    Vector3 origin = n.bone.position;
                    Quaternion baseWorldRot = n.bone.parent.rotation * n.restLocalRotation;
                    Vector3 restDir = (baseWorldRot * n.localAimAxis).normalized;
                    float worldLen = Mathf.Max(0.01f, n.boneLength * scale);
                    float nodeRad = chain.nodeRadius * scale;

                    Vector3 curr = st[i].currTip;
                    Vector3 prev = st[i].prevTip;
                    Vector3 vel = (curr - prev) * damp;
                    Vector3 restTip = origin + restDir * worldLen;

                    // Verlet integration: inertia + spring return toward rest + gravity/wind
                    Vector3 next = curr + vel + ((restTip - curr) * (chain.stiffness * 10f) + extForce) * dtSq;

                    // Enforce exact segment length
                    Vector3 toNext = next - origin;
                    float len = toNext.magnitude;
                    next = len > 0.0001f ? origin + toNext * (worldLen / len) : restTip;

                    // Push smoothly outside torso and thigh capsule colliders (2 passes prevents corner pokes)
                    for (int pass = 0; pass < 2; pass++)
                    {
                        if (chain.collideWithTorso) ResolveCapsules(ref next, nodeRad, scale, torsoColliders);
                        if (chain.collideWithLegs) ResolveCapsules(ref next, nodeRad, scale, legColliders);
                    }

                    // Re-normalize length & clamp max cone angle relative to animated parent rest direction
                    Vector3 finalDir = next - origin;
                    finalDir = finalDir.sqrMagnitude > 0.00001f ? finalDir.normalized : restDir;
                    float angle = Vector3.Angle(restDir, finalDir);
                    if (angle > chain.maxAngleDeg && angle > 0.001f)
                    {
                        finalDir = Vector3.Slerp(restDir, finalDir, chain.maxAngleDeg / angle).normalized;
                    }

                    st[i].prevTip = curr;
                    st[i].currTip = origin + finalDir * worldLen;
                    n.bone.rotation = Quaternion.FromToRotation(restDir, finalDir) * baseWorldRot;
                }
            }
        }

        private static void ResolveCapsules(ref Vector3 p, float nodeRadius, float scale, List<CapsuleColliderDef> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                CapsuleColliderDef cap = list[i];
                if (cap == null || cap.boneA == null) continue;
                Vector3 a = cap.boneA.TransformPoint(cap.localOffsetA);
                Vector3 b = cap.boneB != null ? cap.boneB.TransformPoint(cap.localOffsetB) : a;
                Vector3 ab = b - a;
                float abSq = ab.sqrMagnitude;
                float t = abSq > 0.00001f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / abSq) : 0f;
                Vector3 closest = a + ab * t;
                Vector3 diff = p - closest;
                float minDist = cap.radius * scale + nodeRadius;
                float distSq = diff.sqrMagnitude;
                if (distSq < minDist * minDist)
                {
                    float dist = Mathf.Sqrt(Mathf.Max(distSq, 1e-8f));
                    Vector3 pushDir = dist > 0.0001f ? diff / dist : Vector3.forward;
                    p = closest + pushDir * minDist;
                }
            }
        }

        private void EnsureStateBuffers()
        {
            if (chains == null) return;
            if (_states == null || _states.Length != chains.Count)
            {
                _states = new NodeState[chains.Count][];
            }
            for (int c = 0; c < chains.Count; c++)
            {
                int count = chains[c]?.nodes?.Count ?? 0;
                if (_states[c] == null || _states[c].Length != count)
                {
                    _states[c] = new NodeState[count];
                }
            }
        }

        /// <summary>
        /// Auto-discovers named modular secondary chains and body capsule colliders on a T-Pose general prefab.
        /// Call from Editor setup so all references serialize cleanly into the saved prefab.
        /// </summary>
        public void AutoConfigureFromHierarchy(Transform root)
        {
            chains.Clear();
            torsoColliders.Clear();
            legColliders.Clear();
            if (root == null) return;

            var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!byName.ContainsKey(t.name)) byName[t.name] = t;
            }

            void AddCap(List<CapsuleColliderDef> list, string aName, string bName, float radius, Vector3 offA = default, Vector3 offB = default)
            {
                if (!byName.TryGetValue(aName, out Transform a)) return;
                byName.TryGetValue(bName, out Transform b);
                list.Add(new CapsuleColliderDef { boneA = a, localOffsetA = offA, boneB = b, localOffsetB = offB, radius = radius });
            }

            // Torso & head colliders (keep capes, ponytails & ribbons outside chest/back/head)
            AddCap(torsoColliders, "Hips", "Spine", 0.145f);
            AddCap(torsoColliders, "Spine", "Chest", 0.155f);
            AddCap(torsoColliders, "Chest", "Neck", 0.135f);
            AddCap(torsoColliders, "Head", "Head", 0.115f);

            // Thigh & knee colliders (part skirt flaps & capes smoothly around running legs!)
            AddCap(legColliders, "LeftUpperLeg", "LeftLowerLeg", 0.105f);
            AddCap(legColliders, "RightUpperLeg", "RightLowerLeg", 0.105f);
            AddCap(legColliders, "LeftLowerLeg", "LeftFoot", 0.080f);
            AddCap(legColliders, "RightLowerLeg", "RightFoot", 0.080f);

            void TryChain(string prefix, float stiffness, float drag, float gravity, float wind, float maxAngle, float radius, float phase, bool legs, bool torso, Vector3 fallbackWorldDir)
            {
                var chain = new SpringChain
                {
                    name = prefix,
                    stiffness = stiffness,
                    drag = drag,
                    gravity = gravity,
                    windStrength = wind,
                    maxAngleDeg = maxAngle,
                    nodeRadius = radius,
                    windPhaseOffset = phase,
                    collideWithLegs = legs,
                    collideWithTorso = torso,
                };

                for (int i = 0; i < 6; i++)
                {
                    if (!byName.TryGetValue($"{prefix}_{i}", out Transform b)) break;
                    Transform child = byName.TryGetValue($"{prefix}_{i + 1}", out Transform nextB)
                        ? nextB
                        : (byName.TryGetValue($"{prefix}_Tip", out Transform tipB) ? tipB : (b.childCount > 0 ? b.GetChild(0) : null));

                    Vector3 worldDelta = child != null ? (child.position - b.position) : fallbackWorldDir * 0.18f;
                    float len = Mathf.Max(0.08f, worldDelta.magnitude);
                    Vector3 worldDir = worldDelta.sqrMagnitude > 1e-6f ? worldDelta.normalized : fallbackWorldDir.normalized;
                    Vector3 localAxis = Quaternion.Inverse(b.rotation) * worldDir;
                    if (localAxis.sqrMagnitude < 1e-6f) localAxis = Vector3.up;

                    chain.nodes.Add(new SpringNode
                    {
                        bone = b,
                        restLocalRotation = b.localRotation,
                        localAimAxis = localAxis.normalized,
                        boneLength = len,
                    });
                }

                if (chain.nodes.Count > 0) chains.Add(chain);
            }

            // Ponytail & twin silk ribbons (light, snappy, breezy)
            TryChain("Hair", 9.5f, 0.24f, 9.2f, 2.2f, 52f, 0.032f, 0.3f, false, true, new Vector3(0f, -0.8f, -0.6f));
            TryChain("Ribbon_L", 6.5f, 0.20f, 7.2f, 3.4f, 64f, 0.018f, 1.1f, false, true, new Vector3(-0.15f, -0.75f, -0.65f));
            TryChain("Ribbon_R", 6.5f, 0.20f, 7.2f, 3.4f, 64f, 0.018f, 2.0f, false, true, new Vector3(0.15f, -0.75f, -0.65f));

            // Helmet horsehair plume (springy crest)
            TryChain("Plume", 14.0f, 0.28f, 6.4f, 2.6f, 44f, 0.035f, 0.7f, false, false, new Vector3(0f, -0.35f, -0.92f));

            // 3-column commander cape (weighty linen drape, billows dramatically behind hero)
            TryChain("Cape_L", 7.8f, 0.28f, 10.5f, 2.8f, 58f, 0.036f, 0.4f, true, true, new Vector3(-0.08f, -0.96f, -0.25f));
            TryChain("Cape_C", 8.2f, 0.30f, 10.8f, 2.5f, 56f, 0.036f, 1.2f, true, true, new Vector3(0f, -0.96f, -0.25f));
            TryChain("Cape_R", 7.8f, 0.28f, 10.5f, 2.8f, 58f, 0.036f, 2.1f, true, true, new Vector3(0.08f, -0.96f, -0.25f));

            // 4 independent articulated waist skirt / lamellar tasset panels (push cleanly outside thighs!)
            TryChain("Skirt_F", 15.5f, 0.34f, 9.5f, 0.95f, 42f, 0.030f, 0.2f, true, false, new Vector3(0f, -0.98f, 0.16f));
            TryChain("Skirt_B", 14.5f, 0.34f, 9.8f, 1.35f, 46f, 0.030f, 1.5f, true, false, new Vector3(0f, -0.98f, -0.18f));
            TryChain("Skirt_L", 16.5f, 0.36f, 9.5f, 1.15f, 44f, 0.030f, 0.8f, true, false, new Vector3(-0.22f, -0.97f, 0f));
            TryChain("Skirt_R", 16.5f, 0.36f, 9.5f, 1.15f, 44f, 0.030f, 2.4f, true, false, new Vector3(0.22f, -0.97f, 0f));

            ResetPose();
        }
    }
}

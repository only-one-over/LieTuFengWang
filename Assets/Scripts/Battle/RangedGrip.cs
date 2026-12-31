using UnityEngine;
using Hand = RiverMarch.Battle.ModularHeroAppearance.HandGrip;

namespace RiverMarch.Battle
{
    // Our imported archery clips aim to the actor's left. Match their hands to the
    // forward shot line, keeping the recorded spine, gait and original limb lengths.
    internal sealed class RangedGrip
    {
        private static readonly int Nock = Shader.PropertyToID("_BowNock");
        private readonly Transform _weapon;
        private readonly bool _bolt;
        private readonly Hand _right, _left;
        private readonly MeshRenderer _bow;
        private MaterialPropertyBlock _block;
        private Transform _arrow;
        private float _aim, _draw, _bearing;
        internal Vector3 AimForward { get; private set; }
        private bool _pulled, _missingRound;

        internal RangedGrip(Transform weapon, int index, Hand right, Hand left)
        {
            _weapon = weapon;
            _bolt = index == 20;
            _right = right;
            _left = left;
            if (!_bolt && weapon.name.StartsWith("NW_SM_Prop_Bow_01", System.StringComparison.Ordinal))
                _bow = weapon.GetComponentInChildren<MeshRenderer>();
        }

        internal void AdjustHands(Transform body, bool drawing, float progress, Vector3 shotDirection = default)
        {
            float dt = Time.deltaTime;
            _aim = Mathf.MoveTowards(_aim, drawing ? 1f : 0f, dt * (drawing ? 9f : 4.6f));
            _draw = drawing ? Mathf.SmoothStep(0f, 1f, progress) : Mathf.MoveTowards(_draw, 0f, dt * 5f);
            Vector3 up = body.up, f = body.forward;
            float target = drawing && shotDirection.sqrMagnitude > .001f
                ? Mathf.Clamp(Vector3.SignedAngle(f, shotDirection, up), -119f, 80f) : 0f;
            _bearing = Mathf.MoveTowards(_bearing, target, dt * (drawing ? 455f : 345f));
            AimForward = Mathf.Abs(_bearing) < .01f ? f : Quaternion.AngleAxis(_bearing, up) * f;
            if (!_bolt && _aim <= 0) return;
            f = AimForward;
            Vector3 r = Vector3.Cross(up, f);
            Vector3 origin = (_right.wrist.parent.parent.position + _left.wrist.parent.parent.position) * .5f;
            float size = body.TransformVector(Vector3.up).magnitude;
            if (_bolt)
            {
                Vector3 trigger = origin + size * (r * .105f + f * .205f + up * Mathf.Lerp(-.35f, .052f, _aim));
                Vector3 rest = trigger + size * (f * .322f - r * .036f - up * .025f);
                _right.Reach(trigger, r * .74f - up * .53f - f * .35f, 1f);
                _left.Reach(rest, -r * .53f - up * .86f, 1f);
            }
            else
            {
                Vector3 handle = origin + size * (f * .65f + up * .073f - r * .018f);
                Vector3 stringHand = origin + size * (r * .114f + up * .125f + f * Mathf.Lerp(.37f, .105f, _draw));
                _left.Reach(handle, -r * .84f - up * .26f, _aim);
                _right.Reach(stringHand, r - f * .195f - up * .17f, _aim);
            }
        }

        internal void ShowRound(bool drawn)
        {
            if (!drawn)
            {
                if (_arrow && _arrow.gameObject.activeSelf) _arrow.gameObject.SetActive(false);
                if (_pulled) PullString(Vector3.zero, false);
                return;
            }
            if (!_arrow)
            {
                if (_missingRound) return;
                var round = FieldUniforms.LoadArrow();
                if (!round) { _missingRound = true; return; }
                _arrow = Object.Instantiate(round, _weapon, false).transform;
            }
            if (!_arrow.gameObject.activeSelf) _arrow.gameObject.SetActive(true);
            if (_bolt)
            {
                _arrow.localRotation = Quaternion.Euler(90f, 0f, 0f);
                _arrow.localScale = Vector3.one * .65f;
                _arrow.localPosition = new Vector3(0f, -.345f, .059f);
                return;
            }
            var shelf = _left.Center + _weapon.TransformVector(new Vector3(.031f, .044f, 0));
            var nock = _right.Center;
            var shaft = shelf - nock;
            if (shaft.sqrMagnitude < .0001f) return;
            var axis = shaft.normalized;
            float length = _weapon.TransformVector(Vector3.forward).magnitude;
            nock = shelf - axis * Mathf.Clamp(shaft.magnitude, .13f * length, .83f * length);
            _arrow.localScale = Vector3.one * .94f;
            _arrow.SetPositionAndRotation(nock + axis * (.564f * length), Quaternion.LookRotation(axis, _weapon.up));
            if (_bow) PullString(_bow.transform.InverseTransformPoint(nock), true);
        }

        private void PullString(Vector3 local, bool active)
        {
            _pulled = active;
            _block ??= new MaterialPropertyBlock();
            _bow.GetPropertyBlock(_block);
            _block.SetVector(Nock, new Vector4(local.x, local.y, local.z, active ? 1f : 0f));
            _bow.SetPropertyBlock(_block);
        }
    }
}

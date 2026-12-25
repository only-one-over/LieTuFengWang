using System.Collections.Generic;
using RiverMarch.Battle;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Combat
{
    /// <summary>
    /// Lightweight ballistic arcing 3D arrow used by Wei Archers and Lu Qingheng's charged volley.
    /// Flies along a gravity arc, supports Guard/Parry vs the hero, sticks briefly on ground/bridge, then returns to pool.
    /// </summary>
    public sealed class BattleArrow : MonoBehaviour
    {
        private const float Gravity = 19.5f;

        private bool _active;
        private bool _stuck;
        private bool _fromAlly;
        private int _pierceLeft;
        private BattleSoldier _lastHit1;
        private BattleSoldier _lastHit2;
        private float _damage;
        private float _life;
        private Vector3 _vel;
        private BattleVerticalSlice _battle;
        private HeroCombatController _hero;
        private TrailRenderer _trail;
        private GameObject _shaft, _stone;
        private float _gravity = Gravity;
        private Vector3 _landing;
        private float _untilImpact;

        public bool IsAvailable => !_active;

        public static BattleArrow Create(Transform parent, Material shaftMat, Material trailMat)
        {
            var go = new GameObject("BattleArrow");
            go.transform.SetParent(parent, false);

            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shaft.transform.SetParent(go.transform, false);
            shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shaft.transform.localScale = new Vector3(0.055f, 0.58f, 0.055f);
            shaft.GetComponent<Renderer>().sharedMaterial = shaftMat;
            shaft.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Destroy(shaft.GetComponent<Collider>());

            var tr = go.AddComponent<TrailRenderer>();
            tr.time = 0.36f;
            tr.startWidth = 0.18f;
            tr.endWidth = 0.02f;
            tr.minVertexDistance = 0.06f;
            tr.sharedMaterial = trailMat;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.emitting = false;

            var arrow = go.AddComponent<BattleArrow>();
            arrow._shaft = shaft;
            arrow._trail = tr;
            go.SetActive(false);
            return arrow;
        }

        public void Launch(Vector3 startPos, Vector3 targetPos, float flightTime, float damage, bool fromAlly, BattleVerticalSlice battle, HeroCombatController hero, Color trailColor, int pierceCount = 0, bool stone = false, float gravity = Gravity)
        {
            if (stone && !_stone)
            {
                _stone = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(_stone.GetComponent<Collider>());
                _stone.transform.SetParent(transform,false);
                _stone.transform.localScale = Vector3.one * .56f;
                _stone.GetComponent<Renderer>().sharedMaterial = _shaft.GetComponent<Renderer>().sharedMaterial;
            }
            _shaft.SetActive(!stone);
            if (_stone) _stone.SetActive(stone);
            _gravity = Mathf.Max(1.0f, gravity);
            _landing = targetPos;
            _untilImpact = stone ? flightTime : 0f;
            _active = true;
            _stuck = false;
            _fromAlly = fromAlly;
            _pierceLeft = pierceCount;
            _lastHit1 = null;
            _lastHit2 = null;
            _damage = damage;
            _battle = battle;
            _hero = hero;
            _life = 4.5f;

            float t = Mathf.Max(0.18f, flightTime);
            Vector3 diff = targetPos - startPos;
            _vel = new Vector3(diff.x / t, (diff.y + 0.5f * _gravity * t * t) / t, diff.z / t);

            transform.position = startPos;
            if (_vel.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(_vel.normalized);
            gameObject.SetActive(true);

            if (_trail != null)
            {
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(trailColor, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) });
                _trail.colorGradient = grad;
                _trail.Clear();
                _trail.emitting = true;
            }
        }

        public void Recycle()
        {
            _active = false;
            _stuck = false;
            _lastHit1 = null;
            _lastHit2 = null;
            if (_trail != null) _trail.emitting = false;
            gameObject.SetActive(false);
        }

        private void Update()
        {
            if (!_active) return;
            float dt = Time.deltaTime;
            _life -= dt;
            if (_life <= 0f)
            {
                Recycle();
                return;
            }

            if (_stuck) return;

            Vector3 prev = transform.position;
            _vel.y -= _gravity * dt;
            Vector3 next = prev + _vel * dt;
            transform.position = next;
            if (_untilImpact > 0)
            {
                _untilImpact -= dt;
                if (_untilImpact > 0) return;
                const float radius = 3.6f;
                foreach (var unit in _battle.AllSoldiers)
                {
                    if (!unit || !unit.IsAlive || unit.IsAlly == _fromAlly) continue;
                    var delta = unit.transform.position - _landing;
                    if (delta.sqrMagnitude > radius * radius) continue;
                    unit.TakeHit(delta.normalized, _damage * (1f - .5f * delta.magnitude / radius), false, 1.3f);
                }
                if (!_fromAlly && _hero && _hero.IsAlive && (_hero.transform.position-_landing).sqrMagnitude < radius * radius)
                    _hero.TakeDamage(_landing,_damage,true);
                _battle.Feedback?.EmitDust(_landing,18,2f);
                Recycle();
                return;
            }
            if (_vel.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(_vel.normalized);

            // Check hit against opposing combatants using swept segment distance so fast flat arrows never tunnel
            if (!_fromAlly && _hero != null && _hero.IsAlive)
            {
                Vector3 hp = _hero.transform.position + Vector3.up * 1.15f;
                if (SegmentPointDistSq(prev, next, hp) < 0.72f * 0.72f)
                {
                    _hero.TakeDamage(prev, _damage, isProjectile: true);
                    _battle?.Feedback?.EmitSparks(next, new Color(1f, 0.85f, 0.45f), 8);
                    Recycle();
                    return;
                }
            }

            if (_battle != null)
            {
                List<BattleSoldier> all = _battle.AllSoldiers;
                for (int i = 0; i < all.Count; i++)
                {
                    BattleSoldier s = all[i];
                    if (s == null || !s.IsAlive || s.IsAlly == _fromAlly) continue;
                    if (s == _lastHit1 || s == _lastHit2) continue;
                    Vector3 sp = s.transform.position + Vector3.up * 1.1f;
                    float hitR = s.IsBoss ? 0.95f : (s.IsMounted ? 0.92f : 0.72f);
                    if (SegmentPointDistSq(prev, next, sp) < hitR * hitR)
                    {
                        bool killed = s.TakeHit(_vel.normalized, _damage, _fromAlly, knockMult: 1.05f);
                        if (_fromAlly && _hero != null) _hero.RegisterExternalHit(s, _damage, killed, isHeavy: true);
                        else _battle.Feedback?.EmitSparks(next, new Color(1f, 0.78f, 0.40f), 6);
                        _lastHit2 = _lastHit1;
                        _lastHit1 = s;
                        if (_pierceLeft > 0)
                        {
                            _pierceLeft--;
                            _damage *= 0.85f;
                            continue;
                        }
                        Recycle();
                        return;
                    }
                }
            }

            // Stick into ground or arched bridge deck
            float groundY = BattleTerrainHeight.SampleHeight(next.x, next.z);
            if (next.y <= groundY + 0.05f)
            {
                transform.position = new Vector3(next.x, groundY + 0.04f, next.z);
                _stuck = true;
                _life = 7.5f;
                if (_trail != null) _trail.emitting = false;
                if (BattleTerrainHeight.SampleGroundHeight(next.x, next.z) < BattleTerrainHeight.WaterLevel + 0.04f && next.y < 0.1f)
                {
                    _battle?.Feedback?.EmitWaterSplash(transform.position, 6);
                }
                else
                {
                    _battle?.Feedback?.EmitDust(transform.position, 3, 0.55f);
                }
                _battle?.Audio?.PlayArrowHitAt(transform.position);
            }
        }

        private static float SegmentPointDistSq(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.00001f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            Vector3 closest = a + ab * t;
            return (p - closest).sqrMagnitude;
        }
    }
}

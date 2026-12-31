using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;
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
        private bool _fromHero;
        private StrikeKind _strike;
        private ItemTier _weaponTier;
        private bool _passedHero;
        private int _pierceLeft;
        private bool _siegeBolt;
        private readonly List<BattleSoldier> _candidates = new(16);
        private BattleSoldier _lastHit1;
        private BattleSoldier _lastHit2;
        private float _damage;
        private float _life;
        private Vector3 _vel;
        private BattleVerticalSlice _battle;
        private HeroCombatController _hero;
        private TrailRenderer _trail;
        private GameObject _shaft, _stone;
        private Material _stoneMaterial;
        private Vector3 _shaftSize;
        private float _gravity = Gravity;
        private Vector3 _landing;
        private float _untilImpact;

        public bool IsAvailable => !_active;
        internal bool Landed => _stuck;

        public static BattleArrow Create(Transform parent, Material shaftMat, Material trailMat)
            => Create(parent, shaftMat, trailMat, FieldUniforms.LoadArrow());

        internal static BattleArrow Create(Transform parent, Material shaftMat, Material trailMat, GameObject arrowPrefab)
        {
            var go = new GameObject("BattleArrow");
            go.transform.SetParent(parent, false);

            GameObject shaft;
            if (arrowPrefab)
                shaft = Instantiate(arrowPrefab, go.transform, false);
            else
            {
                shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                shaft.transform.SetParent(go.transform, false);
                shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                shaft.transform.localScale = new Vector3(.032f, .48f, .032f);
                shaft.GetComponent<Renderer>().sharedMaterial = shaftMat;
                shaft.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                Destroy(shaft.GetComponent<Collider>());
            }

            TrailRenderer tr = null;
            if (trailMat)
            {
                tr = go.AddComponent<TrailRenderer>();
                tr.endWidth = .008f;
                tr.minVertexDistance = 0.06f;
                tr.sharedMaterial = trailMat;
                tr.shadowCastingMode = ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.emitting = false;
            }

            var arrow = go.AddComponent<BattleArrow>();
            arrow._shaft = shaft;
            arrow._shaftSize = shaft.transform.localScale;
            arrow._stoneMaterial = shaftMat;
            arrow._trail = tr;
            go.SetActive(false);
            return arrow;
        }

        public void Launch(Vector3 startPos, Vector3 targetPos, float flightTime, float damage, bool fromAlly, BattleVerticalSlice battle, HeroCombatController hero, Color trailColor, int pierceCount = 0, bool stone = false, float gravity = Gravity, bool fromHero = false, bool bolt = false, ItemTier weaponTier = ItemTier.T2)
        {
            if (stone && !_stone)
            {
                _stone = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(_stone.GetComponent<Collider>());
                _stone.transform.SetParent(transform,false);
                _stone.transform.localScale = Vector3.one * .56f;
                _stone.GetComponent<Renderer>().sharedMaterial = _stoneMaterial;
            }
            _shaft.transform.localScale = _shaftSize * (bolt ? .65f : .94f);
            _shaft.SetActive(!stone);
            if (_stone) _stone.SetActive(stone);
            _gravity = Mathf.Max(1.0f, gravity);
            _landing = targetPos;
            _untilImpact = stone ? flightTime : 0f;
            _active = true;
            _stuck = false;
            _fromAlly = fromAlly;
            _fromHero = fromAlly && fromHero;
            _strike = bolt ? StrikeKind.Bolt : StrikeKind.Arrow;
            _weaponTier = weaponTier;
            _passedHero = false;
            _pierceLeft = Mathf.Clamp(pierceCount, 0, 2);
            _siegeBolt = bolt && _pierceLeft == 2;
            _lastHit1 = null;
            _lastHit2 = null;
            _damage = damage;
            _battle = battle;
            _hero = hero;
            _life = 4.5f;

            float t = Mathf.Max(.10f, flightTime);
            Vector3 diff = targetPos - startPos;
            _vel = new Vector3(diff.x / t, (diff.y + 0.5f * _gravity * t * t) / t, diff.z / t);

            transform.position = startPos;
            if (_vel.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(_vel.normalized);
            gameObject.SetActive(true);

            if (_trail != null)
            {
                // Keep a short, legible streak at both bow and crossbow speeds.
                _trail.time = stone ? .30f : Mathf.Clamp((_fromHero ? 5.2f : 3.4f) / Mathf.Max(1f, _vel.magnitude), .075f, .20f);
                _trail.startWidth = stone ? .35f : _fromHero ? .115f : .065f;
                trailColor.a = _fromHero ? .88f : .68f;
                _trail.startColor = trailColor;
                _trail.endColor = new Color(trailColor.r, trailColor.g, trailColor.b, 0f);
                _trail.Clear();
                _trail.emitting = true;
            }
        }

        public void Recycle()
        {
            _active = false;
            _candidates.Clear();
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
            Vector3 next = prev + _vel * dt - Vector3.up * (.5f * _gravity * dt * dt);
            _vel.y -= _gravity * dt;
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
                    _hero.TakeImpact(_landing, _damage, StrikeKind.Boulder);
                _battle.Feedback?.EmitDust(_landing,18,2f);
                _battle.Audio?.PlayCatapult(_landing, true);
                Recycle();
                return;
            }
            if (_vel.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(_vel.normalized);

            if (_battle && HitAlongPath(prev, next, dt)) return;

            // Stick into ground or arched bridge deck
            float groundY = BattleTerrainHeight.SampleHeight(next.x, next.z);
            if (BattleTerrainHeight.HasRiverAndBridge) groundY = Mathf.Max(groundY, BattleTerrainHeight.WaterLevel);
            if (next.y <= groundY + 0.05f)
            {
                transform.position = new Vector3(next.x, groundY + 0.04f, next.z);
                _stuck = true;
                _life = 7.5f;
                if (_trail != null) _trail.emitting = false;
                string surface = BattleTerrainHeight.SurfaceAt(transform.position);
                if (surface == "water")
                {
                    Vector3 water = new Vector3(next.x, BattleTerrainHeight.WaterLevel, next.z);
                    _battle?.Feedback?.EmitWaterSplash(water, 6);
                    _battle?.Audio?.PlayArrowHitAt(water, surface);
                    Recycle();
                    return;
                }
                if (surface == "stone") _battle?.Feedback?.EmitSparks(transform.position, new Color(1f, .78f, .44f), 3);
                else _battle?.Feedback?.EmitDust(transform.position, 3, surface == "planks" ? .30f : .50f);
                _battle?.Audio?.PlayArrowHitAt(transform.position, surface);
            }
        }

        // Resolve front-to-back even if a single frame crosses multiple ranks.
        private bool HitAlongPath(Vector3 prev, Vector3 next, float dt)
        {
            Vector3 step = next - prev;
            float length = step.magnitude;
            if (length < .0001f) return false;
            Vector3 direction = step / length;
            bool checkHero = !_fromAlly && _hero && _hero.IsAlive;
            Vector3 heroPos = checkHero ? _hero.ChestPoint : Vector3.zero;
            float heroDistance = checkHero ? EntryDistance(prev, direction, heroPos, .72f) : float.PositiveInfinity;
            List<BattleSoldier> pool = _battle.AllSoldiers;
            var crowd = _battle.Crowd;
            if (pool.Count >= 40 && crowd && crowd.HasSpatialGrid && dt < .10f)
            {
                // Grid positions are captured before movement, so cover a frame of cavalry motion.
                crowd.CollectNearbyEnemies((prev + next) * .5f, _fromAlly, length * .5f + 1.1f + 22f * dt, _candidates);
                pool = _candidates;
            }

            while (true)
            {
                float nearest = heroDistance;
                BattleSoldier hit = null;
                for (int i = 0; i < pool.Count; i++)
                {
                    var s = pool[i];
                    if (!s || !s.IsAlive || s.IsAlly == _fromAlly || s == _lastHit1 || s == _lastHit2) continue;
                    float radius = s.IsBoss ? .95f : s.IsMounted ? .92f : .72f;
                    float entry = EntryDistance(prev, direction, s.ChestPoint, radius);
                    if (entry >= nearest || entry > length) continue;
                    nearest = entry;
                    hit = s;
                }
                if (!hit)
                {
                    if (heroDistance > length) break;
                    _hero.TakeImpact(prev, _damage, _strike);
                    Recycle();
                    return true;
                }
                float hpBefore = hit.Hp;
                bool killed = hit.TakeHit(direction, _damage, _fromHero, knockMult: 1.05f, attackerWeaponTier: _weaponTier, strike: _strike);
                hit.PresentContact(_strike, direction, _fromHero, killed, _fromHero);
                if (_fromHero && _hero) _hero.RegisterExternalHit(hit, hpBefore - hit.Hp, killed, isHeavy: true);
                if (_pierceLeft <= 0 || (!_siegeBolt && hit.LastBlockResult == BlockResult.Blocked))
                {
                    Recycle();
                    return true;
                }
                _lastHit2 = _lastHit1;
                _lastHit1 = hit;
                _pierceLeft--;
                _damage *= .85f;
            }

            if (checkHero && !_passedHero && Vector3.Dot(heroPos - prev, direction) >= 0f
                && Vector3.Dot(heroPos - next, direction) < 0f && SegmentPointDistSq(prev, next, heroPos) < 2.35f * 2.35f)
            {
                _passedHero = true;
                _battle.Audio?.PlayArrowPass(prev + Vector3.Project(heroPos - prev, direction), heroPos);
            }
            return false;
        }

        private static float EntryDistance(Vector3 origin, Vector3 direction, Vector3 center, float radius)
        {
            Vector3 delta = center - origin;
            float along = Vector3.Dot(delta, direction);
            float outside = delta.sqrMagnitude - radius * radius;
            if (outside <= 0f) return 0f;
            float chordSq = along * along - outside;
            return along <= 0f || chordSq < 0f ? float.PositiveInfinity : along - Mathf.Sqrt(chordSq);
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

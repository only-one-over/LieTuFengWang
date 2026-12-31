using System;
using System.Collections.Generic;
using RiverMarch.Battle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace RiverMarch.Combat
{
    /// <summary>
    /// Single-owner combat feel & battlefield readability controller:
    /// - Overlapping-safe hit-stop (always restores Time.timeScale on completion or OnDisable)
    /// - Pooled spark, footstep dust, and creek water splash particle bursts
    /// - Ground rings: rotating soft lock-on indicator, boss aura, expanding shockwaves,
    ///   and incoming-attack telegraph warning rings (archer volleys & boss slams)
    /// - Zero-GC pooled floating damage numbers / parry callouts & damaged-unit micro HP bars
    /// </summary>
    public sealed class BattleFeedback : MonoBehaviour
    {
        private struct FloatingLabel
        {
            public bool Active;
            public Vector3 WorldPos;
            public float Lift;
            public float Width;
            public float Age;
            public float Duration;
            public float BaseScale;
            public Color Color;
            public Text Text;
            public RectTransform Rect;
        }

        private struct MicroBar
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Fill;
        }

        private struct ActiveRing
        {
            public bool Active;
            public bool IsTelegraph;
            public Vector3 Pos;
            public float Age;
            public float Duration;
            public float StartRadius;
            public float EndRadius;
            public Color Color;
            public GameObject OuterGo;
            public Renderer OuterRend;
            public GameObject InnerGo;
            public Renderer InnerRend;
        }

        private struct ActiveSlashArc
        {
            public bool Active;
            public float Age;
            public float Duration;
            public float ArcWidth;
            public float FlipDir;
            public float Alpha;
            public Color CoreColor;
            public Color EdgeColor;
            public float HdrBoost;
            public HeroCombatController Owner;
            public bool FollowOwner;
            public Vector3 Offset;
            public GameObject Go;
            public Renderer Rend;
        }

        private struct ActiveGlint
        {
            public bool Active;
            public bool IsTelegraph;
            public Transform Follow;
            public Vector3 LocalPoint;
            public Vector3 Pos;
            public float Age;
            public float Duration;
            public float MaxScale;
            public float BaseRoll;
            public Color Color;
            public GameObject Go;
            public Renderer Rend;
        }

        private const float DefaultFixedDelta = 0.02f;
        private static readonly int IdCoreColor = Shader.PropertyToID("_CoreColor");
        private static readonly int IdEdgeColor = Shader.PropertyToID("_EdgeColor");
        private static readonly int IdProgress = Shader.PropertyToID("_Progress");
        private static readonly int IdArcWidth = Shader.PropertyToID("_ArcWidth");
        private static readonly int IdAlpha = Shader.PropertyToID("_Alpha");
        private static readonly int IdFlipDir = Shader.PropertyToID("_FlipDir");

        private ParticleSystem _sparks;
        private ParticleSystem _dust;
        private ParticleSystem _splashes;

        private Mesh _ringQuadMesh;
        private Mesh _slashArcMesh;
        private Texture2D _ringTex;
        private Texture2D _lockRingTex;
        private Texture2D _softFillTex;
        private Texture2D _starGlintTex;
        private Material _ringAdditiveMat;
        private Material _lockRingMat;
        private Material _ringAlphaMat;
        private Material _slashArcMat;
        private Material _glintMat;
        private MaterialPropertyBlock _mpb;

        private GameObject _lockRing;
        private Renderer _lockRingRend;
        private GameObject _bossAuraRing;
        private Renderer _bossAuraRend;
        private ActiveRing[] _ringPool;
        private ActiveSlashArc[] _slashPool;
        private ActiveGlint[] _glintPool;

        private ChromaticAberration _chromatic;
        private float _caTimer;
        private float _caDuration;
        private float _caPeak;

        private RectTransform _uiLayer;
        private Canvas _hudCanvas;
        private FloatingLabel[] _labels;
        private MicroBar[] _bars;
        private readonly Rect[] _occupied = new Rect[36];
        private int _occupiedCount;
        private Camera _cam;

        public void Init(Camera cam, Canvas hudCanvas, RectTransform uiLayer, Font cjkFont, Sprite whiteSprite)
        {
            _cam = cam;
            _hudCanvas = hudCanvas;
            _uiLayer = uiLayer;
            _mpb = new MaterialPropertyBlock();

            BuildParticlePools();
            BuildRingResources();
            BuildSlashAndGlintPools();
            BuildUiPools(cjkFont, whiteSprite);
            BindPostProcessVolume();
        }

        private void BindPostProcessVolume()
        {
            Volume vol = FindAnyObjectByType<Volume>();
            if (vol != null && vol.profile != null)
            {
                vol.profile.TryGet(out _chromatic);
                if (_chromatic != null) _chromatic.intensity.Override(0f);
            }
        }

        private void OnDisable()
        {
            RestoreTimeScaleImmediate();
            if (_chromatic != null) _chromatic.intensity.Override(0f);
        }

        public void RestoreTimeScaleImmediate()
        {
            if (Mathf.Abs(Time.timeScale - 1f) < 0.01f && Mathf.Abs(Time.fixedDeltaTime - DefaultFixedDelta) > 0.0001f)
            {
                Time.fixedDeltaTime = DefaultFixedDelta;
            }
        }

        /// <summary>
        /// Kept for API compatibility. Hit-stop is now strictly local (Animator.speed on hero & struck soldiers)
        /// and never mutates global Time.timeScale.
        /// </summary>
        public void TriggerHitStop(float duration, float slowScale = 0.05f)
        {
            // Intentionally no-op: global Time.timeScale must remain untouched during melee combat.
        }

        public void TriggerChromaticPulse(float intensity, float duration = 0.16f)
        {
            if (_chromatic == null || duration <= 0.01f) return;
            _caPeak = Mathf.Max(_caPeak * (_caDuration > 0f ? Mathf.Clamp01(_caTimer / _caDuration) : 0f), Mathf.Clamp(intensity, 0f, 0.48f));
            _caDuration = Mathf.Max(0.05f, duration);
            _caTimer = _caDuration;
        }

        private void Update()
        {
            float udt = Mathf.Min(Time.unscaledDeltaTime, 0.06f);
            float dt = Time.deltaTime;
            UpdateRings(dt, udt);
            UpdateChromatic(udt);
        }

        private void LateUpdate()
        {
            float udt = Mathf.Min(Time.unscaledDeltaTime, 0.06f);
            UpdateSlashArcs(Time.deltaTime);
            UpdateGlints(udt);
            // Always tick floating damage numbers in unscaled time — even during Overview when
            // HeroCombatController.LateUpdate returns early due to ExternalCameraOverride!
            _occupiedCount = 0;
            UpdateLabels(udt);
        }

        /// <summary>
        /// Immediately hides all active floating damage numbers and micro health bars
        /// (called when entering tactical overview so close-up hero damage never lingers on screen).
        /// </summary>
        public void ClearUiOverlays()
        {
            if (_labels != null)
            {
                for (int i = 0; i < _labels.Length; i++)
                {
                    _labels[i].Active = false;
                    if (_labels[i].Text != null) _labels[i].Text.gameObject.SetActive(false);
                }
            }
            if (_bars != null)
            {
                for (int i = 0; i < _bars.Length; i++)
                {
                    if (_bars[i].Root != null) _bars[i].Root.SetActive(false);
                }
            }
        }

        private void UpdateChromatic(float udt)
        {
            if (_chromatic == null) return;
            if (_caTimer > 0f)
            {
                _caTimer = Mathf.Max(0f, _caTimer - udt);
                float t = _caDuration > 0f ? (_caTimer / _caDuration) : 0f;
                _chromatic.intensity.Override(_caPeak * t * t);
            }
            else if (_chromatic.intensity.value > 0.001f)
            {
                _chromatic.intensity.Override(0f);
            }
        }

        private int _budgetFrame = -1;
        private int _dustEmittedFrame;
        private int _sparksEmittedFrame;
        private const int MaxDustPerFrame = 28;
        private const int MaxSparksPerFrame = 44;
        // Leave room for the player's contact even when many soldiers tick first.
        private const int ReservedDust = 8;
        private const int ReservedSparks = 16;

        private void ResetFrameBudgetsIfNeeded()
        {
            int frame = Time.frameCount;
            if (frame == _budgetFrame) return;
            _budgetFrame = frame;
            _dustEmittedFrame = 0;
            _sparksEmittedFrame = 0;
        }

        public bool IsNearCamera(Vector3 pos, float maxDist)
        {
            if (_cam == null) return true;
            return (_cam.transform.position - pos).sqrMagnitude <= maxDist * maxDist;
        }

        internal void EmitContact(Vector3 point, Vector3 direction, in CombatContact hit, bool foreground)
        {
            if (!foreground && !IsNearCamera(point, 26f)) return;
            bool broken = hit.Guard == BlockResult.GuardBreak;
            bool blocked = hit.Guard == BlockResult.Blocked;
            bool projectile = hit.IsProjectile;
            bool sparks = hit.HardSurface && hit.Kind != StrikeKind.Fist;
            Color tint = broken ? new Color(1f, .42f, .12f) : blocked ? new Color(.75f, .90f, 1f)
                : sparks ? new Color(1f, .76f, .34f) : new Color(1f, .85f, .66f);
            if (sparks)
            {
                int count = !foreground ? 3 : broken ? 18 : blocked ? 12 : projectile ? 5 : hit.Strong ? 11 : 7;
                Vector3 spray = projectile ? (-direction + Vector3.up * .45f) : direction;
                EmitDirectionalSparks(point, spray, tint, count, broken ? 1.05f : projectile ? .54f : .78f, foreground);
            }
            else
            {
                // A short puff moving with the blow reads as cloth, not ground dust or hot metal.
                EmitFabricPuff(point, direction, foreground ? (hit.Strong ? 5 : 3) : 2, foreground);
            }
            if (foreground && (sparks || hit.Strong))
                SpawnImpactFlash(point, tint, broken ? .98f : hit.Strong ? .65f : .40f, broken ? .12f : .075f);
        }

        private void EmitFabricPuff(Vector3 point, Vector3 direction, int count, bool foreground)
        {
            if (_dust == null) return;
            count = TakeDustBudget(count, foreground);
            Vector3 impulse = direction.normalized * 1.25f;
            for (int i = 0; i < count; i++)
            {
                var puff = new ParticleSystem.EmitParams
                {
                    position = point + UnityEngine.Random.insideUnitSphere * .09f,
                    velocity = impulse + UnityEngine.Random.insideUnitSphere * 1.55f,
                    startColor = new Color(.82f, .72f, .56f, .48f),
                    startSize = UnityEngine.Random.Range(.15f, .32f),
                    startLifetime = UnityEngine.Random.Range(.12f, .24f)
                };
                _dust.Emit(puff, 1);
            }
        }

        private int TakeDustBudget(int count, bool priority)
        {
            ResetFrameBudgetsIfNeeded();
            int limit = priority ? MaxDustPerFrame : MaxDustPerFrame - ReservedDust;
            int accepted = Mathf.Max(0, Mathf.Min(count, limit - _dustEmittedFrame));
            _dustEmittedFrame += accepted;
            return accepted;
        }

        private int TakeSparkBudget(int count, bool priority)
        {
            ResetFrameBudgetsIfNeeded();
            int limit = priority ? MaxSparksPerFrame : MaxSparksPerFrame - ReservedSparks;
            int accepted = Mathf.Max(0, Mathf.Min(count, limit - _sparksEmittedFrame));
            _sparksEmittedFrame += accepted;
            return accepted;
        }

        public void EmitSparks(Vector3 pos, Color color, int count, bool priority = false)
        {
            if (_sparks == null || count <= 0) return;
            count = TakeSparkBudget(count, priority);
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = UnityEngine.Random.onUnitSphere;
                dir.y = Mathf.Abs(dir.y) * 0.85f + 0.12f;
                var ep = new ParticleSystem.EmitParams
                {
                    position = pos + UnityEngine.Random.insideUnitSphere * 0.10f,
                    velocity = dir.normalized * UnityEngine.Random.Range(4.8f, 11.2f),
                    startColor = Color.Lerp(color, Color.white, UnityEngine.Random.value * 0.35f),
                    startSize = UnityEngine.Random.Range(0.045f, 0.095f),
                    startLifetime = UnityEngine.Random.Range(0.14f, 0.30f),
                };
                _sparks.Emit(ep, 1);
            }
        }

        public void EmitDirectionalSparks(Vector3 pos, Vector3 swingDir, Color color, int count, float speedScale = 1f, bool priority = true)
        {
            if (_sparks == null || count <= 0) return;
            count = TakeSparkBudget(count, priority);
            Vector3 fwd = swingDir.sqrMagnitude > 0.001f ? swingDir.normalized : Vector3.forward;
            for (int i = 0; i < count; i++)
            {
                bool ricochet = (i % 5 == 0);
                Vector3 baseDir = ricochet ? (-fwd * 0.55f + Vector3.up * 0.75f) : (fwd + Vector3.up * UnityEngine.Random.Range(-0.18f, 0.42f));
                Vector3 spread = UnityEngine.Random.insideUnitSphere * (ricochet ? 0.55f : 0.36f);
                Vector3 vel = (baseDir + spread).normalized * (UnityEngine.Random.Range(7.5f, 16.5f) * speedScale * (ricochet ? 0.65f : 1f));
                var ep = new ParticleSystem.EmitParams
                {
                    position = pos + UnityEngine.Random.insideUnitSphere * 0.08f,
                    velocity = vel,
                    startColor = Color.Lerp(color, new Color(1f, 0.98f, 0.88f, 1f), UnityEngine.Random.value * 0.48f),
                    startSize = UnityEngine.Random.Range(0.040f, 0.085f) * Mathf.Clamp(speedScale, 0.85f, 1.35f),
                    startLifetime = UnityEngine.Random.Range(0.12f, 0.28f),
                };
                _sparks.Emit(ep, 1);
            }
        }

        public int ActiveSlashArcCount
        {
            get
            {
                if (_slashPool == null) return 0;
                int count = 0;
                for (int i = 0; i < _slashPool.Length; i++)
                    if (_slashPool[i].Active) count++;
                return count;
            }
        }

        public int GetActiveSlashArcCountForOwner(HeroCombatController owner)
        {
            if (_slashPool == null || owner == null) return 0;
            int count = 0;
            for (int i = 0; i < _slashPool.Length; i++)
                if (_slashPool[i].Active && _slashPool[i].Owner == owner && _slashPool[i].FollowOwner) count++;
            return count;
        }

        /// <summary>
        /// Detaches any previous slash arcs owned by <paramref name="owner"/> so chained swings
        /// (especially on horseback) never drag old arcs forward or rewind their phase onto the new swing.
        /// </summary>
        public void ReleaseOwnerSlashArcs(HeroCombatController owner, bool hideImmediately = false)
        {
            if (_slashPool == null || owner == null) return;
            for (int i = 0; i < _slashPool.Length; i++)
            {
                ref ActiveSlashArc existing = ref _slashPool[i];
                if (!existing.Active || existing.Owner != owner) continue;
                existing.FollowOwner = false;
                if (hideImmediately)
                {
                    existing.Active = false;
                    existing.Owner = null;
                    existing.Go.SetActive(false);
                }
                else
                {
                    // Push into the final rapid fade tail at its world position so it dissolves cleanly behind the rider.
                    existing.Age = Mathf.Max(existing.Age, existing.Duration * 0.84f);
                    ApplySlashMpb(in existing, Mathf.Clamp01(existing.Age / existing.Duration));
                }
            }
        }

        public void SpawnSlashArc(
            Vector3 origin,
            Vector3 forward,
            float yawOffsetDeg,
            float pitchDeg,
            float rollDeg,
            float radius,
            float duration,
            Color coreColor,
            Color edgeColor,
            bool flipRightToLeft,
            float hdrBoost = 2.1f,
            float arcWidth = 0.58f,
            float alpha = 0.96f,
            HeroCombatController owner = null)
        {
            if (_slashPool == null) return;
            if (owner != null) ReleaseOwnerSlashArcs(owner, hideImmediately: false);
            int slot = -1;
            float oldest = -1f;
            for (int i = 0; i < _slashPool.Length; i++)
            {
                if (!_slashPool[i].Active) { slot = i; break; }
                if (_slashPool[i].Age > oldest) { oldest = _slashPool[i].Age; slot = i; }
            }
            if (slot < 0) return;

            Vector3 flatFwd = new Vector3(forward.x, 0f, forward.z);
            if (flatFwd.sqrMagnitude < 0.0001f) flatFwd = Vector3.forward;
            Quaternion baseRot = Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
            Quaternion tilt = Quaternion.Euler(pitchDeg, yawOffsetDeg, rollDeg);

            ref ActiveSlashArc a = ref _slashPool[slot];
            a.Active = true;
            a.Age = 0f;
            a.Duration = Mathf.Max(0.08f, duration);
            a.ArcWidth = arcWidth;
            a.FlipDir = flipRightToLeft ? 1f : 0f;
            a.Alpha = alpha;
            a.CoreColor = coreColor;
            a.EdgeColor = edgeColor;
            a.HdrBoost = hdrBoost;
            a.Owner = owner;
            a.FollowOwner = owner != null;
            a.Offset = owner ? origin - owner.transform.position : Vector3.zero;
            a.Go.transform.SetPositionAndRotation(origin, baseRot * tilt);
            a.Go.transform.localScale = new Vector3(radius, radius, radius);
            a.Go.SetActive(true);
            ApplySlashMpb(in a, 0.02f);
        }

        public void SpawnImpactFlash(Vector3 pos, Color color, float maxScale = 1.05f, float duration = 0.11f)
        {
            SpawnGlintInternal(pos, color, maxScale, duration, isTelegraph: false);
        }

        public void SpawnTelegraphGlint(Vector3 pos, Color color, float duration = 0.30f, float maxScale = 0.92f, Transform follow = null)
        {
            SpawnGlintInternal(pos, color, maxScale, duration, isTelegraph: true, follow);
        }

        private void SpawnGlintInternal(Vector3 pos, Color color, float maxScale, float duration, bool isTelegraph, Transform follow = null)
        {
            if (_glintPool == null) return;
            int slot = -1;
            float oldest = -1f;
            for (int i = 0; i < _glintPool.Length; i++)
            {
                if (!_glintPool[i].Active) { slot = i; break; }
                if (_glintPool[i].Age > oldest) { oldest = _glintPool[i].Age; slot = i; }
            }
            if (slot < 0) return;

            ref ActiveGlint g = ref _glintPool[slot];
            g.Active = true;
            g.IsTelegraph = isTelegraph;
            g.Follow = follow;
            g.LocalPoint = follow ? follow.InverseTransformPoint(pos) : Vector3.zero;
            g.Pos = pos;
            g.Age = 0f;
            g.Duration = Mathf.Max(0.05f, duration);
            g.MaxScale = maxScale;
            g.BaseRoll = isTelegraph ? 0f : UnityEngine.Random.Range(0f, 90f);
            g.Color = color;
            g.Go.transform.SetPositionAndRotation(pos, _cam != null ? _cam.transform.rotation : Quaternion.identity);
            ApplyRingColor(g.Rend, color);
            g.Go.SetActive(true);
            g.Go.transform.localScale = Vector3.one * (maxScale * (isTelegraph ? 0.25f : 0.75f));
        }

        public void EmitDust(Vector3 pos, int count, float sizeScale = 1f, bool priority = false)
        {
            if (_dust == null || count <= 0) return;
            count = TakeDustBudget(count, priority);
            Vector3 origin = pos + Vector3.up * 0.08f;
            float szMin = 0.28f * sizeScale;
            float szMax = 0.62f * sizeScale;
            for (int i = 0; i < count; i++)
            {
                Vector2 rand = UnityEngine.Random.insideUnitCircle * 0.22f;
                var ep = new ParticleSystem.EmitParams
                {
                    position = new Vector3(origin.x + rand.x, origin.y, origin.z + rand.y),
                    velocity = new Vector3(rand.x * 4.5f, UnityEngine.Random.Range(0.6f, 2.2f), rand.y * 4.5f),
                    startSize = UnityEngine.Random.Range(szMin, szMax),
                    startLifetime = UnityEngine.Random.Range(0.42f, 0.82f),
                };
                _dust.Emit(ep, 1);
            }
        }

        public void EmitWaterSplash(Vector3 pos, int count)
        {
            if (_splashes == null) return;
            _splashes.transform.position = pos + Vector3.up * 0.08f;
            _splashes.Emit(count);
        }

        public void UpdateLockOnRing(Transform target, bool isBoss)
        {
            if (_lockRing == null) return;
            if (target == null)
            {
                _lockRing.SetActive(false);
                return;
            }
            _lockRing.SetActive(true);
            float pulse = 1f + Mathf.Sin(Time.unscaledTime * 6.5f) * 0.08f;
            float radius = (isBoss ? 1.08f : 0.76f) * pulse;
            _lockRing.transform.position = new Vector3(target.position.x, BattleTerrainHeight.SampleHeight(target.position.x, target.position.z) + 0.16f, target.position.z);
            _lockRing.transform.rotation = Quaternion.Euler(90f, Time.unscaledTime * 65f, 0f);
            _lockRing.transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);
            Color c = isBoss ? new Color(1f, 0.36f, 0.22f, 0.92f) : new Color(0.98f, 0.82f, 0.36f, 0.88f);
            ApplyRingColor(_lockRingRend, c);
        }

        public void UpdateBossAuraRing(Transform boss)
        {
            if (_bossAuraRing == null) return;
            if (boss == null)
            {
                _bossAuraRing.SetActive(false);
                return;
            }
            _bossAuraRing.SetActive(true);
            float pulse = 1f + Mathf.Sin(Time.time * 4.2f) * 0.06f;
            _bossAuraRing.transform.position = new Vector3(boss.position.x, BattleTerrainHeight.SampleHeight(boss.position.x, boss.position.z) + 0.13f, boss.position.z);
            _bossAuraRing.transform.rotation = Quaternion.Euler(90f, -Time.time * 38f, 0f);
            _bossAuraRing.transform.localScale = new Vector3(3.5f * pulse, 3.5f * pulse, 1f);
            ApplyRingColor(_bossAuraRend, new Color(1.0f, 0.20f, 0.12f, 0.54f));
        }

        public void SpawnShockwave(Vector3 pos, float startR, float endR, float duration, Color color)
        {
            SpawnRingInternal(pos, startR, endR, duration, color, false);
        }

        public void SpawnTelegraphRing(Vector3 pos, float radius, float duration, Color color)
        {
            SpawnRingInternal(pos, 0.15f, radius, duration, color, true);
        }

        private void SpawnRingInternal(Vector3 pos, float startR, float endR, float duration, Color color, bool isTelegraph)
        {
            if (_ringPool == null) return;
            int slot = -1;
            float oldest = -1f;
            for (int i = 0; i < _ringPool.Length; i++)
            {
                ref ActiveRing existing = ref _ringPool[i];
                if (!existing.Active)
                {
                    if (slot < 0 || _ringPool[slot].Active) slot = i;
                    continue;
                }
                if (isTelegraph && existing.IsTelegraph && existing.Age < 0.12f &&
                    Mathf.Abs(existing.EndRadius - endR) < 0.05f && (existing.Pos - pos).sqrMagnitude < 0.25f)
                    return;
                if (slot >= 0 && !_ringPool[slot].Active) continue;
                if (_ringPool[i].Age > oldest) { oldest = _ringPool[i].Age; slot = i; }
            }
            if (slot < 0) return;

            ref ActiveRing r = ref _ringPool[slot];
            r.Active = true;
            r.IsTelegraph = isTelegraph;
            r.Pos = new Vector3(pos.x, BattleTerrainHeight.SampleHeight(pos.x, pos.z) + 0.16f, pos.z);
            r.Age = 0f;
            r.Duration = Mathf.Max(0.08f, duration);
            r.StartRadius = startR;
            r.EndRadius = endR;
            r.Color = color;
            // A pooled ring may be rendered before the next Update. Do not flash at its old position.
            r.OuterGo.transform.position = r.Pos;
            r.InnerGo.transform.position = r.Pos;
            r.OuterGo.transform.localScale = Vector3.zero;
            r.InnerGo.transform.localScale = Vector3.zero;
            r.OuterGo.SetActive(true);
            r.InnerGo.SetActive(isTelegraph);
        }

        public int ActiveFloatingLabelCount
        {
            get
            {
                if (_labels == null) return 0;
                int count = 0;
                for (int i = 0; i < _labels.Length; i++)
                    if (_labels[i].Active) count++;
                return count;
            }
        }

        public void SpawnDamageNumber(Vector3 worldPos, string text, Color color, float scale = 1f)
        {
            if (_labels == null) return;
            int slot = -1;
            float oldest = -1f;
            for (int i = 0; i < _labels.Length; i++)
            {
                if (!_labels[i].Active) { slot = i; break; }
                if (_labels[i].Age > oldest) { oldest = _labels[i].Age; slot = i; }
            }
            if (slot < 0) return;

            ref FloatingLabel lb = ref _labels[slot];
            lb.Active = true;
            lb.WorldPos = worldPos;
            lb.Lift = 0f;
            lb.Width = Mathf.Max(42f, text.Length * 14f) * scale;
            lb.Age = 0f;
            lb.Duration = 0.68f;
            lb.BaseScale = scale;
            lb.Color = color;
            lb.Text.text = text;
            lb.Text.color = color;
            lb.Text.gameObject.SetActive(true);
        }

        private bool ReserveSpace(Vector2 center, float width, float height)
        {
            if (_occupiedCount >= _occupied.Length) return false;
            var area = new Rect(center.x - width * 0.5f, center.y - height * 0.5f, width, height);
            Rect bounds = _uiLayer.rect;
            if (area.yMax > bounds.yMax - 98f || area.yMin < bounds.yMin + 48f ||
                area.xMin < bounds.xMin + 12f || area.xMax > bounds.xMax - 12f) return false;
            for (int i = 0; i < _occupiedCount; i++)
                if (_occupied[i].Overlaps(area)) return false;
            _occupied[_occupiedCount++] = area;
            return true;
        }

        // Project once after the final camera pose. Callouts take priority over distant health bars.
        public void UpdateUnitBars(List<BattleSoldier> soldiers, Transform hero)
        {
            if (_bars == null || _cam == null || _hudCanvas == null) return;
            int used = 0;
            Vector3 center = hero != null ? hero.position : _cam.transform.position;

            for (int i = 0; i < soldiers.Count && used < _bars.Length; i++)
            {
                BattleSoldier s = soldiers[i];
                if (s == null || !s.IsAlive || s.IsBoss) continue;
                float hp01 = s.Hp01;
                if (hp01 >= 0.99f && !s.IsAlly) continue;
                if (s.IsAlly && hp01 >= 0.40f) continue;

                Vector3 worldTop = s.transform.position + Vector3.up * (s.Role == SoldierRole.Archer ? 2.15f : 2.18f);
                if ((worldTop - center).sqrMagnitude > 13f * 13f) continue;

                if (WorldToCanvasPoint(worldTop, out Vector2 anchored) && ReserveSpace(anchored, 46f, 11f))
                {
                    ref MicroBar bar = ref _bars[used++];
                    if (!bar.Root.activeSelf) bar.Root.SetActive(true);
                    bar.Rect.anchoredPosition = anchored;
                    bar.Fill.fillAmount = Mathf.Clamp01(hp01);
                    bar.Fill.color = s.IsAlly
                        ? new Color(0.24f, 0.82f, 0.70f, 0.95f)
                        : (s.Role == SoldierRole.Archer ? new Color(0.95f, 0.54f, 0.18f, 0.96f) : new Color(0.88f, 0.24f, 0.18f, 0.96f));
                }
            }

            for (int i = used; i < _bars.Length; i++)
            {
                if (_bars[i].Root.activeSelf) _bars[i].Root.SetActive(false);
            }
        }

        private void UpdateSlashArcs(float dt)
        {
            if (_slashPool == null) return;
            for (int i = 0; i < _slashPool.Length; i++)
            {
                ref ActiveSlashArc a = ref _slashPool[i];
                if (!a.Active) continue;
                // URP_SlashArc reaches the tip at progress .65. Drive that portion from the
                // actual melee sweep (including hit-stop), then let only the tail fade on its own.
                if (a.FollowOwner && a.Owner)
                {
                    float phase = a.Owner.SlashPhase;
                    float end = .65f * a.Duration;
                    if (a.Owner.IsAttacking && phase >= 0f && phase < 1f && a.Age < end)
                    {
                        float targetAge = Mathf.SmoothStep(.035f, .65f, phase) * a.Duration;
                        // Strictly monotonic so a phase reset can never rewind an older slash arc!
                        a.Age = Mathf.Max(a.Age, targetAge);
                    }
                    else
                    {
                        a.Age = Mathf.Max(a.Age, end) + dt;
                        a.FollowOwner = false; // Detach once main sweep ends so tail stays in world space instead of dragging onto next swing!
                    }
                    if (a.FollowOwner) a.Go.transform.position = a.Owner.transform.position + a.Offset;
                }
                else a.Age += dt;
                float t = a.Age / a.Duration;
                if (t >= 1f)
                {
                    a.Active = false;
                    a.Owner = null;
                    a.Go.SetActive(false);
                    continue;
                }
                ApplySlashMpb(in a, t);
            }
        }

        private void ApplySlashMpb(in ActiveSlashArc a, float progress)
        {
            _mpb.Clear();
            Color cLin = a.CoreColor.linear * a.HdrBoost;
            Color eLin = a.EdgeColor.linear * (a.HdrBoost * 0.78f);
            _mpb.SetVector(IdCoreColor, new Vector4(cLin.r, cLin.g, cLin.b, 1f));
            _mpb.SetVector(IdEdgeColor, new Vector4(eLin.r, eLin.g, eLin.b, 1f));
            _mpb.SetFloat(IdProgress, progress);
            _mpb.SetFloat(IdArcWidth, a.ArcWidth);
            _mpb.SetFloat(IdAlpha, a.Alpha);
            _mpb.SetFloat(IdFlipDir, a.FlipDir);
            a.Rend.SetPropertyBlock(_mpb);
        }

        private void UpdateGlints(float udt)
        {
            if (_glintPool == null) return;
            Quaternion camRot = _cam != null ? _cam.transform.rotation : Quaternion.identity;
            for (int i = 0; i < _glintPool.Length; i++)
            {
                ref ActiveGlint g = ref _glintPool[i];
                if (!g.Active) continue;
                g.Age += g.IsTelegraph ? Time.deltaTime : udt;
                float t = g.Age / g.Duration;
                if (t >= 1f)
                {
                    g.Active = false;
                    g.Follow = null;
                    g.Go.SetActive(false);
                    continue;
                }
                float sc, alpha, roll;
                if (g.IsTelegraph)
                {
                    // Builds cleanly to a blazing glint around t=0.58 then snaps sharply at strike
                    float env = t < 0.58f ? Mathf.SmoothStep(0f, 1f, t / 0.58f) : (1f - (t - 0.58f) / 0.42f);
                    sc = g.MaxScale * (0.28f + 0.92f * env);
                    alpha = Mathf.Clamp01(env * 1.25f);
                    roll = g.BaseRoll + t * 55f;
                }
                else
                {
                    // Explosive 1-2 frame impact cross-star punch
                    sc = t < 0.24f ? Mathf.Lerp(0.55f, 1.25f, t / 0.24f) : Mathf.Lerp(1.25f, 0.25f, (t - 0.24f) / 0.76f);
                    sc *= g.MaxScale;
                    alpha = 1f - t * t;
                    roll = g.BaseRoll + t * 28f;
                }
                g.Go.transform.position = g.Follow ? g.Follow.TransformPoint(g.LocalPoint) : g.Pos;
                g.Go.transform.rotation = camRot * Quaternion.Euler(0f, 0f, roll);
                g.Go.transform.localScale = new Vector3(sc, sc, 1f);
                Color c = g.Color;
                c.a *= alpha;
                ApplyRingColor(g.Rend, c);
            }
        }

        private void UpdateRings(float dt, float udt)
        {
            if (_ringPool == null) return;
            for (int i = 0; i < _ringPool.Length; i++)
            {
                ref ActiveRing r = ref _ringPool[i];
                if (!r.Active) continue;
                r.Age += r.IsTelegraph ? dt : udt;
                float t = Mathf.Clamp01(r.Age / r.Duration);
                if (t >= 1f)
                {
                    r.Active = false;
                    r.OuterGo.SetActive(false);
                    r.InnerGo.SetActive(false);
                    continue;
                }

                if (r.IsTelegraph)
                {
                    float fullD = r.EndRadius * 2f;
                    r.OuterGo.transform.position = r.Pos;
                    r.OuterGo.transform.localScale = new Vector3(fullD, fullD, 1f);
                    float pulse = 0.65f + 0.35f * Mathf.Sin(t * 24f);
                    Color oc = r.Color;
                    oc.a = Mathf.Lerp(0.45f, 0.96f, t) * (t > 0.72f ? pulse : 1f);
                    ApplyRingColor(r.OuterRend, oc);

                    float fillD = Mathf.Lerp(0.25f, fullD, t);
                    r.InnerGo.transform.position = r.Pos - Vector3.up * 0.01f;
                    r.InnerGo.transform.localScale = new Vector3(fillD, fillD, 1f);
                    Color ic = r.Color;
                    ic.a = Mathf.Lerp(0.05f, 0.22f, t * t);
                    ApplyRingColor(r.InnerRend, ic);
                }
                else
                {
                    float ease = 1f - (1f - t) * (1f - t);
                    float d = Mathf.Lerp(r.StartRadius, r.EndRadius, ease) * 2f;
                    r.OuterGo.transform.position = r.Pos;
                    r.OuterGo.transform.localScale = new Vector3(d, d, 1f);
                    Color c = r.Color;
                    c.a *= (1f - t);
                    ApplyRingColor(r.OuterRend, c);
                }
            }
        }

        private void UpdateLabels(float udt)
        {
            if (_labels == null || _cam == null || _hudCanvas == null) return;
            for (int i = 0; i < _labels.Length; i++)
            {
                ref FloatingLabel lb = ref _labels[i];
                if (!lb.Active) continue;
                lb.Age += udt;
                float t = lb.Age / lb.Duration;
                if (t >= 1f)
                {
                    lb.Active = false;
                    lb.Text.gameObject.SetActive(false);
                    continue;
                }

                if (!WorldToCanvasPoint(lb.WorldPos, out Vector2 anchored))
                {
                    lb.Text.enabled = false;
                    continue;
                }
                float height = 25f * lb.BaseScale;
                anchored.y += 18f + 52f * t * (2f - t);
                // Keep any displacement for this label's lifetime so it never jumps back down.
                while (lb.Lift <= height * 3f && !ReserveSpace(anchored + Vector2.up * lb.Lift, lb.Width, height))
                    lb.Lift += height;
                if (lb.Lift > height * 3f)
                {
                    lb.Active = false;
                    lb.Text.gameObject.SetActive(false);
                    continue;
                }
                lb.Text.enabled = true;
                lb.Rect.anchoredPosition = anchored + Vector2.up * lb.Lift;

                // Snappy pop-in then gentle settle
                float pop = t < 0.14f ? Mathf.Lerp(0.68f, 1.14f, t / 0.14f) : Mathf.Lerp(1.14f, 0.94f, Mathf.Clamp01((t - 0.14f) / 0.25f));
                float sc = lb.BaseScale * pop;
                lb.Rect.localScale = new Vector3(sc, sc, 1f);

                Color c = lb.Color;
                c.a = t > 0.62f ? 1f - (t - 0.62f) / 0.38f : 1f;
                lb.Text.color = c;
            }
        }

        private bool WorldToCanvasPoint(Vector3 worldPos, out Vector2 anchoredPos)
        {
            Vector3 sp = _cam.WorldToViewportPoint(worldPos);
            if (sp.z <= 0.1f || sp.x < 0f || sp.x > 1f || sp.y < 0f || sp.y > 1f)
            {
                anchoredPos = Vector2.zero;
                return false;
            }
            anchoredPos = Rect.NormalizedToPoint(_uiLayer.rect, new Vector2(sp.x, sp.y));
            return true;
        }

        private void ApplyRingColor(Renderer r, Color c)
        {
            if (r == null) return;
            _mpb.Clear();
            _mpb.SetColor("_BaseColor", c);
            _mpb.SetColor("_Color", c);
            r.SetPropertyBlock(_mpb);
        }

        private void BuildUiPools(Font cjkFont, Sprite whiteSprite)
        {
            if (_uiLayer == null) return;
            _bars = new MicroBar[12];
            for (int i = 0; i < _bars.Length; i++)
            {
                var bgGo = new GameObject("UnitHp_" + i);
                bgGo.transform.SetParent(_uiLayer, false);
                var rt = bgGo.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(42f, 6f);
                var bg = bgGo.AddComponent<Image>();
                bg.sprite = whiteSprite;
                bg.color = new Color(0.04f, 0.04f, 0.05f, 0.90f);
                bg.raycastTarget = false;

                var fGo = new GameObject("Fill");
                fGo.transform.SetParent(bgGo.transform, false);
                var frt = fGo.AddComponent<RectTransform>();
                frt.anchorMin = Vector2.zero;
                frt.anchorMax = Vector2.one;
                frt.offsetMin = new Vector2(1f, 1f);
                frt.offsetMax = new Vector2(-1f, -1f);
                var fill = fGo.AddComponent<Image>();
                fill.sprite = whiteSprite;
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Horizontal;
                fill.raycastTarget = false;

                bgGo.SetActive(false);
                _bars[i] = new MicroBar { Root = bgGo, Rect = rt, Fill = fill };
            }

            _labels = new FloatingLabel[24];
            for (int i = 0; i < _labels.Length; i++)
            {
                var go = new GameObject("DmgNum_" + i);
                go.transform.SetParent(_uiLayer, false);
                var rt = go.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(140f, 36f);
                var txt = go.AddComponent<Text>();
                txt.font = cjkFont;
                txt.fontSize = 18;
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                txt.verticalOverflow = VerticalWrapMode.Overflow;
                txt.raycastTarget = false;
                var sh = go.AddComponent<Shadow>();
                sh.effectColor = new Color(0f, 0f, 0f, 0.88f);
                sh.effectDistance = new Vector2(1.5f, -1.5f);
                go.SetActive(false);
                _labels[i] = new FloatingLabel { Text = txt, Rect = rt };
            }
        }

        private void BuildRingResources()
        {
            _ringQuadMesh = new Mesh
            {
                name = "RingQuad",
                vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(-0.5f, 0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f)
                },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                triangles = new[] { 0, 2, 1, 2, 3, 1 }
            };
            _ringQuadMesh.RecalculateNormals();

            _ringTex = MakeRingTexture(128, 0.90f, 0.97f, dashed: false);
            _lockRingTex = MakeRingTexture(128, 0.84f, 0.97f, dashed: true);
            _softFillTex = MakeRingTexture(128, 0.0f, 0.94f, dashed: false);

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            _ringAdditiveMat = MakeTransparentMat(sh, _ringTex, additive: true);
            _lockRingMat = MakeTransparentMat(sh, _lockRingTex, additive: true);
            _ringAlphaMat = MakeTransparentMat(sh, _softFillTex, additive: false);

            _lockRing = CreateQuad("LockOnRing", _lockRingMat, out _lockRingRend);
            _lockRing.SetActive(false);
            _bossAuraRing = CreateQuad("BossAuraRing", _ringAdditiveMat, out _bossAuraRend);
            _bossAuraRing.SetActive(false);

            _ringPool = new ActiveRing[18];
            for (int i = 0; i < _ringPool.Length; i++)
            {
                var outer = CreateQuad("RingOuter_" + i, _ringAdditiveMat, out Renderer or);
                var inner = CreateQuad("RingInner_" + i, _ringAlphaMat, out Renderer ir);
                outer.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                inner.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                outer.SetActive(false);
                inner.SetActive(false);
                _ringPool[i] = new ActiveRing { OuterGo = outer, OuterRend = or, InnerGo = inner, InnerRend = ir };
            }
        }

        private GameObject CreateQuad(string name, Material mat, out Renderer rend)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _ringQuadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            rend = mr;
            return go;
        }

        private static Material MakeTransparentMat(Shader sh, Texture2D tex, bool additive)
        {
            var m = new Material(sh);
            m.enableInstancing = false;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", 0f);
            m.renderQueue = additive ? 3070 : 3040;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) m.EnableKeyword("_BLENDMODE_ADD");
            return m;
        }

        private static Texture2D MakeRingTexture(int size, float innerR, float outerR, bool dashed)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float aOut = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(outerR - 0.035f, outerR + 0.02f, r));
                    float aIn = innerR <= 0.001f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(innerR - 0.035f, innerR + 0.02f, r));
                    float a = aOut * aIn;
                    if (dashed)
                    {
                        float ang = Mathf.Atan2(dy, dx);
                        if (Mathf.Sin(ang * 8f) < -0.2f) a *= 0.25f;
                    }
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    px[y * size + x] = new Color32(255, 255, 255, ab);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D MakeSoftDot()
        {
            const int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
            {
                float dy = (y / (float)(s - 1)) * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float dx = (x / (float)(s - 1)) * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private void BuildSlashAndGlintPools()
        {
            // Curved 3D tapered crescent ribbon mesh in local XZ plane (facing +Z, 178-deg sweep)
            const int segs = 22;
            const float halfAngle = 89f * Mathf.Deg2Rad;
            var verts = new Vector3[(segs + 1) * 2];
            var uvs = new Vector2[(segs + 1) * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i <= segs; i++)
            {
                float u = i / (float)segs;
                float ang = Mathf.Lerp(-halfAngle, halfAngle, u);
                float env = Mathf.Max(0f, Mathf.Sin(u * Mathf.PI));
                float rOuter = 1.04f;
                float rInner = Mathf.Lerp(0.94f, 0.28f, Mathf.Pow(env, 0.62f));
                float sa = Mathf.Sin(ang);
                float ca = Mathf.Cos(ang);
                // Pronounced 3D crescent dish so blade arc reads crisply from both 3rd-person & elevated views
                float dishY = (1f - env) * -0.07f;
                verts[i * 2] = new Vector3(sa * rInner, dishY - 0.055f * env, ca * rInner);
                verts[i * 2 + 1] = new Vector3(sa * rOuter, dishY + 0.055f * env, ca * rOuter);
                uvs[i * 2] = new Vector2(u, 0f);
                uvs[i * 2 + 1] = new Vector2(u, 1f);
                if (i < segs)
                {
                    int b = i * 6;
                    int v = i * 2;
                    tris[b] = v; tris[b + 1] = v + 1; tris[b + 2] = v + 2;
                    tris[b + 3] = v + 1; tris[b + 4] = v + 3; tris[b + 5] = v + 2;
                }
            }
            _slashArcMesh = new Mesh { name = "SlashCrescent", vertices = verts, uv = uvs, triangles = tris };
            _slashArcMesh.RecalculateNormals();
            _slashArcMesh.RecalculateBounds();

            Material resMat = Resources.Load<Material>("VFX_SlashArc");
            if (resMat != null)
            {
                _slashArcMat = new Material(resMat);
            }
            else
            {
                Shader slashSh = Shader.Find("RiverMarch/URP_SlashArc")
                    ?? Shader.Find("Universal Render Pipeline/Unlit");
                _slashArcMat = new Material(slashSh);
            }
            _slashArcMat.enableInstancing = false;

            _slashPool = new ActiveSlashArc[8];
            for (int i = 0; i < _slashPool.Length; i++)
            {
                var go = new GameObject("SlashArc_" + i);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _slashArcMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _slashArcMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _slashPool[i] = new ActiveSlashArc { Go = go, Rend = mr };
            }

            _starGlintTex = MakeStarGlintTexture(128);
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            _glintMat = MakeTransparentMat(unlit, _starGlintTex, additive: true);
            _glintMat.renderQueue = 3120;

            _glintPool = new ActiveGlint[14];
            for (int i = 0; i < _glintPool.Length; i++)
            {
                GameObject go = CreateQuad("Glint_" + i, _glintMat, out Renderer r);
                go.SetActive(false);
                _glintPool[i] = new ActiveGlint { Go = go, Rend = r };
            }
        }

        private static Texture2D MakeStarGlintTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float ax = Mathf.Abs(dx);
                    float ay = Mathf.Abs(dy);
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // Razor 4-point cross flare + blazing circular core + subtle diagonal spikes
                    float horiz = Mathf.Exp(-ay * 18f) * Mathf.Clamp01(1f - ax);
                    float vert = Mathf.Exp(-ax * 18f) * Mathf.Clamp01(1f - ay * 1.15f);
                    float d1 = Mathf.Abs(dx + dy) * 0.7071f;
                    float d2 = Mathf.Abs(dx - dy) * 0.7071f;
                    float diag = (Mathf.Exp(-d1 * 24f) + Mathf.Exp(-d2 * 24f)) * 0.35f * Mathf.Clamp01(1f - r * 1.35f);
                    float core = Mathf.Exp(-r * r * 14f);
                    float a = Mathf.Clamp01(core + horiz * 1.05f + vert * 0.95f + diag);
                    a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.64f, 1f, r));
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    px[y * size + x] = new Color32(255, 255, 255, ab);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private void BuildParticlePools()
        {
            Texture2D dot = MakeSoftDot();
            Texture2D sparkTex = Resources.Load<Texture2D>("VFX/Spark_Flare") ?? dot;
            Texture2D dustTex = Resources.Load<Texture2D>("VFX/Smoke_Wisp") ?? dot;
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material addMat = MakeTransparentMat(sh, sparkTex, true);
            Material dustMat = MakeTransparentMat(sh, dustTex, false);
            Material alphaMat = MakeTransparentMat(sh, dot, false);

            _sparks = CreateBurstPs("FX_Sparks", addMat, 0.14f, 0.30f, 5.2f, 13.5f, 0.05f, 0.10f, 1.65f, 360, new Color(1f, 0.88f, 0.42f, 1f), unscaled: true);
            var sparkRend = _sparks.GetComponent<ParticleSystemRenderer>();
            sparkRend.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRend.cameraVelocityScale = 0f;
            sparkRend.velocityScale = 0.048f;
            sparkRend.lengthScale = 1.9f;

            _dust = CreateBurstPs("FX_Dust", dustMat, 0.42f, 0.82f, 0.6f, 2.4f, 0.32f, 0.72f, -0.15f, 180, new Color(0.70f, 0.60f, 0.44f, 0.52f), unscaled: true);
            _splashes = CreateBurstPs("FX_WaterSplashes", alphaMat, 0.26f, 0.52f, 2.2f, 5.2f, 0.12f, 0.26f, 1.8f, 160, new Color(0.84f, 0.94f, 0.98f, 0.72f), unscaled: false);
        }

        private ParticleSystem CreateBurstPs(string name, Material mat, float lifeMin, float lifeMax, float spdMin, float spdMax, float szMin, float szMax, float grav, int maxP, Color col, bool unscaled)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 1f;
            main.useUnscaledTime = unscaled;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(spdMin, spdMax);
            main.startSize = new ParticleSystem.MinMaxCurve(szMin, szMax);
            main.startColor = col;
            main.gravityModifier = grav;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxP;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = 0.22f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var sol = ps.sizeOverLifetime; sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.08f));
            var colLife = ps.colorOverLifetime; colLife.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            colLife.color = g;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            go.SetActive(true);
            return ps;
        }
    }
}

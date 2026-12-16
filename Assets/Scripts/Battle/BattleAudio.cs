using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Procedural Three Kingdoms battle audio engine (zero external audio files, zero APK bloat):
    /// - Synthesizes crisp blade whooshes, steel impacts, parry clangs, arrow twangs, dashes,
    ///   footsteps/water splashes, booming war drums, rally horns, and victory/defeat stingers.
    /// - Uses pooled AudioSources, pitch/volume variation, cooldown throttling, squared bus gains,
    ///   and an adaptive low war-drum pulse during active combat.
    /// </summary>
    public sealed class BattleAudio : MonoBehaviour
    {
        private const int SampleRate = 44100;
        private const int PoolSize = 12;

        [Range(0f, 1f)] [SerializeField] private float sfxSlider = 0.82f;
        [Range(0f, 1f)] [SerializeField] private float drumSlider = 0.58f;

        public bool IsMuted { get; private set; }

        private AudioSource[] _pool;
        private AudioSource _drumSource;
        private int _poolIdx;

        private AudioClip[] _swingLights;
        private AudioClip _swingHeavy;
        private AudioClip[] _hitLights;
        private AudioClip _hitHeavy, _hitKill;
        private AudioClip _block, _parryPerfect, _chargeReady;
        private AudioClip _arrowTwang, _arrowHit;
        private AudioClip _dash, _stepDirt, _stepWater;
        private AudioClip _warDrum, _horn, _bossTelegraph, _bossSlam;
        private AudioClip _victory, _defeat;

        private float _lastBackgroundHitTime;
        private float _drumTimer;
        private int _drumBeat;
        private bool _combatActive;

        private float SfxGain => IsMuted ? 0f : sfxSlider * sfxSlider;
        private float DrumGain => IsMuted ? 0f : drumSlider * drumSlider;

        private void Awake()
        {
            _pool = new AudioSource[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                _pool[i] = src;
            }
            _drumSource = gameObject.AddComponent<AudioSource>();
            _drumSource.playOnAwake = false;
            _drumSource.spatialBlend = 0f;

            SynthesizeAllClips();
        }

        public void SetCombatActive(bool active) => _combatActive = active;

        public bool ToggleMute()
        {
            IsMuted = !IsMuted;
            if (IsMuted)
            {
                for (int i = 0; i < _pool.Length; i++) _pool[i].Stop();
                _drumSource.Stop();
            }
            return IsMuted;
        }

        private void Update()
        {
            if (!_combatActive || IsMuted || _warDrum == null) return;
            _drumTimer -= Time.unscaledDeltaTime;
            if (_drumTimer <= 0f)
            {
                // Classic Three Kingdoms taiko-style battle march pattern: DUM . . dum | DUM . dum .
                bool strong = (_drumBeat % 4 == 0);
                _drumTimer = (_drumBeat % 4 == 1) ? 0.58f : ((_drumBeat % 4 == 3) ? 0.42f : 0.36f);
                _drumBeat++;
                _drumSource.pitch = strong ? Random.Range(0.86f, 0.92f) : Random.Range(1.02f, 1.10f);
                _drumSource.PlayOneShot(_warDrum, (strong ? 0.36f : 0.20f) * DrumGain);
            }
        }

        public void PlaySwing(bool heavy)
        {
            if (heavy) { Play(_swingHeavy, 0.62f, 0.88f, 0.08f); return; }
            AudioClip c = (_swingLights != null && _swingLights.Length > 0) ? _swingLights[Random.Range(0, _swingLights.Length)] : null;
            Play(c, 0.40f, 1.0f, 0.10f);
        }

        public void PlayHit(bool heavy, bool kill)
        {
            if (kill) { Play(_hitKill, 0.80f, 0.98f, 0.06f); return; }
            if (heavy) { Play(_hitHeavy, 0.70f, 0.98f, 0.08f); return; }
            AudioClip c = (_hitLights != null && _hitLights.Length > 0) ? _hitLights[Random.Range(0, _hitLights.Length)] : null;
            Play(c, 0.52f, 1.02f, 0.11f);
        }

        public void PlayChargeReady() => Play(_chargeReady, 0.46f, 1.0f, 0.02f);

        public void PlayBackgroundClash()
        {
            if (Time.unscaledTime - _lastBackgroundHitTime < 0.09f) return;
            _lastBackgroundHitTime = Time.unscaledTime;
            AudioClip c = (_hitLights != null && _hitLights.Length > 0) ? _hitLights[Random.Range(0, _hitLights.Length)] : null;
            Play(c, 0.13f, 0.96f, 0.16f);
        }
        public void PlayParry(bool perfect) => Play(perfect ? _parryPerfect : _block, perfect ? 0.78f : 0.52f, perfect ? 1.04f : 0.94f, 0.06f);
        public void PlayArrowTwang() => Play(_arrowTwang, 0.34f, 1.0f, 0.12f);
        public void PlayArrowHit() => Play(_arrowHit, 0.28f, 1.0f, 0.12f);
        public void PlayDash() => Play(_dash, 0.40f, 1.0f, 0.08f);
        public void PlayFootstep(bool inWater) => Play(inWater ? _stepWater : _stepDirt, inWater ? 0.26f : 0.14f, 1.0f, 0.14f);
        public void PlayWarDrum(float accent = 1f) => Play(_warDrum, 0.68f * accent, 0.92f, 0.05f);
        public void PlayHorn() => Play(_horn, 0.52f, 1.0f, 0.03f);
        public void PlayHeroSwitch() => Play(_block, 0.32f, 1.25f, 0.05f);
        public void PlayBossTelegraph() => Play(_bossTelegraph, 0.68f, 0.95f, 0.03f);
        public void PlayBossSlam() => Play(_bossSlam, 0.82f, 0.90f, 0.05f);
        public void PlayVictory() { Play(_victory, 0.72f, 1.0f, 0f); Play(_warDrum, 0.62f, 0.85f, 0f); }
        public void PlayDefeat() => Play(_defeat, 0.68f, 1.0f, 0f);

        public void PlayOrder(ArmyOrder order)
        {
            if (order == ArmyOrder.Charge) { PlayHorn(); PlayWarDrum(1.1f); }
            else if (order == ArmyOrder.Follow) PlayWarDrum(0.95f);
            else Play(_block, 0.45f, 0.80f, 0.04f);
        }

        private void Play(AudioClip clip, float vol, float pitch, float pitchJitter)
        {
            if (clip == null || IsMuted || _pool == null) return;
            float g = vol * SfxGain;
            if (g <= 0.002f) return;
            AudioSource src = _pool[_poolIdx];
            _poolIdx = (_poolIdx + 1) % _pool.Length;
            src.pitch = pitch + (pitchJitter > 0f ? Random.Range(-pitchJitter, pitchJitter) : 0f);
            src.PlayOneShot(clip, Mathf.Clamp01(g));
        }

        private void SynthesizeAllClips()
        {
            _swingLights = new[]
            {
                MakeWhoosh("SwingLight_A", 0.19f, 540f, 2150f, 0.88f, 11),
                MakeWhoosh("SwingLight_B", 0.17f, 640f, 2450f, 0.84f, 17),
                MakeWhoosh("SwingLight_C", 0.21f, 460f, 1920f, 0.90f, 19),
            };
            _swingHeavy = MakeWhoosh("SwingHeavy", 0.34f, 220f, 1280f, 1.0f, 23);
            _dash = MakeWhoosh("Dash", 0.18f, 340f, 1550f, 0.82f, 37);
            _hitLights = new[]
            {
                MakeImpact("HitLight_A", 0.15f, 165f, 2150f, 0.86f, 41, subPunch: 0.0f),
                MakeImpact("HitLight_B", 0.14f, 185f, 2480f, 0.84f, 43, subPunch: 0.0f),
                MakeImpact("HitLight_C", 0.16f, 148f, 1920f, 0.88f, 47, subPunch: 0.0f),
            };
            _hitHeavy = MakeImpact("HitHeavy", 0.30f, 102f, 1580f, 1.0f, 53, subPunch: 0.65f);
            _hitKill = MakeImpact("HitKill", 0.38f, 84f, 1340f, 1.0f, 67, subPunch: 0.92f);
            _block = MakeClang("Block", 0.24f, new[] { 980f, 1620f, 2540f, 3680f }, 0.82f);
            _parryPerfect = MakeClang("ParryPerfect", 0.60f, new[] { 1240f, 1980f, 3120f, 4480f }, 1.0f);
            _chargeReady = MakeClang("ChargeReady", 0.28f, new[] { 1046.5f, 1568.0f, 2093.0f }, 0.72f);
            _arrowTwang = MakePluck("ArrowTwang", 0.16f, 240f, 480f);
            _arrowHit = MakeImpact("ArrowHit", 0.10f, 190f, 2200f, 0.65f, 71);
            _stepDirt = MakeWhoosh("StepDirt", 0.08f, 180f, 420f, 0.48f, 83);
            _stepWater = MakeWhoosh("StepWater", 0.19f, 900f, 2800f, 0.72f, 97);
            _warDrum = MakeDrum("WarDrum", 0.48f, 118f, 52f);
            _horn = MakeHorn("Horn", 0.92f, 146.8f, 220.0f);
            _bossTelegraph = MakeHorn("BossTelegraph", 0.58f, 110.0f, 103.8f);
            _bossSlam = MakeDrum("BossSlam", 0.62f, 96f, 36f);
            _victory = MakeFanfare("Victory", new[] { 293.66f, 369.99f, 440.0f, 587.33f }, 0.16f);
            _defeat = MakeFanfare("Defeat", new[] { 293.66f, 261.63f, 220.0f, 174.61f }, 0.24f);
        }

        private static AudioClip MakeClip(string name, float[] data)
        {
            float peak = 0.001f;
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float norm = Mathf.Min(1f, 0.89f / peak); // Leave -1 dBTP headroom
            for (int i = 0; i < data.Length; i++) data[i] *= norm;
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeWhoosh(string name, float dur, float f0, float f1, float gain, int seed)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            var rng = new System.Random(seed);
            float lp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float env = Mathf.Sin(t * Mathf.PI) * (1f - t * 0.3f);
                float freq = Mathf.Lerp(f0, f1, Mathf.Sin(t * Mathf.PI));
                float alpha = Mathf.Clamp01(freq / (SampleRate * 0.35f));
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += alpha * (white - lp);
                float bp = lp - prev * 0.65f;
                prev = lp;
                d[i] = bp * env * gain;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeImpact(string name, float dur, float bassHz, float ringHz, float gain, int seed, float subPunch = 0f)
        {
            // 3-layer impact synthesis at 44.1 kHz:
            // (1) razor metallic/edge transient, (2) band-shaped armor/leather body crunch, (3) optional sub-bass chest punch
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            var rng = new System.Random(seed);
            float phase = 0f, subPhase = 0f, lp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float sec = i / (float)SampleRate;
                float t = i / (float)n;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Layer 1: crisp metallic transient click + inharmonic blade shimmer
                float envSnap = Mathf.Exp(-t * 42f);
                float envRing = Mathf.Exp(-t * 16f);
                float ring = (Mathf.Sin(2f * Mathf.PI * ringHz * sec) * 0.65f + Mathf.Sin(2f * Mathf.PI * (ringHz * 1.47f) * sec) * 0.35f) * envRing * 0.32f;
                float transient = white * envSnap * 0.62f + Mathf.Sin(2f * Mathf.PI * 3650f * sec) * envSnap * 0.28f;

                // Layer 2: warm mid-range body thud + band-passed armor crunch
                float envBody = Mathf.Exp(-t * 13f);
                float f = Mathf.Lerp(bassHz * 1.55f, bassHz * 0.52f, t);
                phase += (2f * Mathf.PI * f) / SampleRate;
                float thud = Mathf.Sin(phase) * envBody * 0.66f;
                lp += 0.14f * (white - lp);
                float bp = lp - prev * 0.78f;
                prev = lp;
                float crunch = bp * Mathf.Exp(-t * 20f) * 1.35f;

                // Layer 3: dedicated sub-bass punch (heavy / finisher / kill only)
                float sub = 0f;
                if (subPunch > 0.01f)
                {
                    float fs = Mathf.Lerp(108f, 52f, 1f - Mathf.Exp(-t * 12f));
                    subPhase += (2f * Mathf.PI * fs) / SampleRate;
                    sub = Mathf.Sin(subPhase) * Mathf.Exp(-t * 9.5f) * subPunch * 0.78f;
                }

                float mix = (transient + ring + thud + crunch + sub) * gain;
                d[i] = (float)System.Math.Tanh(mix * 1.15f); // Soft analog saturation for meatier perceived punch
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeClang(string name, float dur, float[] freqs, float gain)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sec = i / (float)SampleRate;
                float t = i / (float)n;
                float s = 0f;
                for (int k = 0; k < freqs.Length; k++)
                {
                    float decay = Mathf.Exp(-t * (6.5f + k * 2.8f));
                    s += Mathf.Sin(2f * Mathf.PI * freqs[k] * sec) * decay / (1f + k * 0.35f);
                }
                float click = Mathf.Exp(-t * 48f) * Mathf.Sin(2f * Mathf.PI * 3400f * sec);
                d[i] = (s + click * 0.5f) * gain;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakePluck(string name, float dur, float f0, float f1)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = Mathf.Lerp(f0, f1, Mathf.Exp(-t * 16f));
                ph += 2f * Mathf.PI * f / SampleRate;
                float env = Mathf.Exp(-t * 12f);
                d[i] = (Mathf.Sin(ph) + 0.35f * Mathf.Sin(ph * 2.0f)) * env;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeDrum(string name, float dur, float fStart, float fEnd)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = Mathf.Lerp(fStart, fEnd, 1f - Mathf.Exp(-t * 10f));
                ph += 2f * Mathf.PI * f / SampleRate;
                float env = Mathf.Exp(-t * 6.8f);
                float body = Mathf.Sin(ph) + 0.25f * Mathf.Sin(ph * 1.58f);
                d[i] = body * env;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeHorn(string name, float dur, float f0, float f1)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float attack = Mathf.Clamp01(t / 0.14f);
                float rel = 1f - Mathf.Clamp01((t - 0.68f) / 0.32f);
                float f = Mathf.Lerp(f0, f1, Mathf.Clamp01(t / 0.22f));
                ph += 2f * Mathf.PI * f / SampleRate;
                float brass = Mathf.Sin(ph) * 0.55f + Mathf.Sin(ph * 2f) * 0.30f + Mathf.Sin(ph * 3f) * 0.16f + Mathf.Sin(ph * 4f) * 0.08f;
                d[i] = brass * attack * rel;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeFanfare(string name, float[] notes, float stepDur)
        {
            float dur = notes.Length * stepDur + 0.45f;
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            for (int k = 0; k < notes.Length; k++)
            {
                int start = Mathf.FloorToInt(k * stepDur * SampleRate);
                int len = Mathf.FloorToInt((stepDur + 0.35f) * SampleRate);
                float f = notes[k];
                for (int i = 0; i < len && start + i < n; i++)
                {
                    float t = i / (float)len;
                    float sec = i / (float)SampleRate;
                    float env = Mathf.Clamp01(t / 0.08f) * Mathf.Exp(-t * 3.8f);
                    d[start + i] += (Mathf.Sin(2f * Mathf.PI * f * sec) * 0.6f + Mathf.Sin(2f * Mathf.PI * f * 2f * sec) * 0.25f) * env;
                }
            }
            return MakeClip(name, d);
        }
    }
}

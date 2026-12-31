using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace RiverMarch.Audio
{
    public enum AudioBus
    {
        Master = 0,
        Music = 1,
        Ambience = 2,
        Sfx = 3,
        Ui = 4
    }

    public enum UiSoundKind
    {
        Click,
        Tab,
        Cancel,
        Coin,
        Build,
        Recruit,
        Equip,
        Festival,
        March,
        Toast
    }

    public enum BgmCue
    {
        None,
        Title,
        WorldMap,
        Town,
        TownFestival,
        Battle,
        BattleSiege,
        BattleBoss
    }

    public enum AmbienceCue
    {
        None,
        WindPlain,
        WindBridge,
        MapBreeze,
        TownDay,
        TownFestival,
        BattleCrowd
    }

    /// <summary>
    /// Lightweight C1-continuous soft-knee master limiter mounted on the active AudioListener.
    /// Keeps all summed voices strictly below -1 dBTP (0.89125) without coloring normal-level audio.
    /// </summary>
    public sealed class AudioMasterLimiter : MonoBehaviour
    {
        private const float Knee = 0.65f;
        private const float Ceiling = 0.89125f; // -1.0 dBTP
        private const float Headroom = Ceiling - Knee;

        private volatile float _lastPeak;
        public float LastPeak => _lastPeak;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0) return;
            float pk = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float x = data[i];
                float ax = x >= 0f ? x : -x;
                if (ax > Knee)
                {
                    float over = (ax - Knee) / Headroom;
                    float shaped = Knee + Headroom * (over / (1f + over));
                    x = x >= 0f ? shaped : -shaped;
                    ax = shaped;
                }
                data[i] = x;
                if (ax > pk) pk = ax;
            }
            _lastPeak = pk;
        }
    }

    /// <summary>
    /// Persistent cross-scene audio hub for RiverMarch (Unity 6.7 Mobile).
    /// - Zero mutable static fields (disabled-Domain-Reload safe via FindAnyObjectByType).
    /// - 5 logical buses (Master/Music/Ambience/SFX/UI) with squared slider-to-dB gain curve,
    ///   PlayerPrefs persistence, optional Unity AudioMixer binding (Resources/Audio/RiverMarchMixer),
    ///   ducking under big stingers / tactical overview, and a -1 dBTP soft-knee master limiter.
    /// - Dedicated-clip voice pool (never calls PlayOneShot after mutating pitch on a busy source,
    ///   eliminating mid-tail pitch warping), priority-aware voice stealing, cooldown throttling,
    ///   and zero-allocation camera-relative distance attenuation + stereo panning.
    /// - 3-tier automatic clip lookup:
    ///     1. Custom multi-variant folders (Resources/Audio/{Combat,Footstep,Horse,Siege,Ambience,Bgm,UI}/)
    ///     2. Cleaned legacy WAVs (Resources/Audio/*.wav)
    ///     3. Refined procedural fallbacks (tracked & destroyed cleanly in OnDestroy)
    /// </summary>
    public sealed class GameAudioManager : MonoBehaviour
    {
        private const int SampleRate = 44100;
        private const int SfxPoolSize = 16;
        private const int AiPoolSize = 3;
        private const float AiMinTriggerInterval = 0.08f;
        private const float AiMinDistance = 1.2f;
        private const float AiMaxDistance = 10.0f;
        private const float HeroPitchMin = 0.94f;
        private const float HeroPitchMax = 1.08f;
        private const float HornPeakVolume = 0.28f;
        private const float HornFadeInSeconds = 0.22f;
        private const float HornFadeOutSeconds = 0.42f;
        private const int UiPoolSize = 4;

        private const string PrefPrefix = "RM_Audio_";
        private const string PrefMuted = "RM_Audio_Muted";

        private static readonly string[] Categories =
        {
            "Combat", "Footstep", "Horse", "Siege", "Ambience", "Bgm", "UI"
        };

        // Sorted longest-first inside BuildPrefixLookup so e.g. "battle_siege_01" beats "battle".
        private static readonly string[] KnownPrefixes =
        {
            "swing_light", "swing_heavy", "hit_light", "hit_heavy", "hit_kill",
            "hit_cloth", "hit_hide", "hit_armor", "hit_iron", "hit_plates", "hit_shield",
            "block", "parry", "fracture", "charge_ready", "arrow_twang", "arrow_hit", "dash",
            "blade_pass", "greatblade_pass", "pole_pass", "hammer_pass", "fist_pass", "body_thud", "charge_crash",
            "bow_draw", "bow_snap", "bolt_snap", "arrow_pass", "arrow_strike", "arrow_soil", "arrow_splash", "arrow_stone",
            "catapult_release", "boulder_land",
            "step_grass", "step_earth", "step_planks", "step_stone", "step_water",
            "hoof_walk", "hoof_gallop", "horse_neigh", "horse_fall",
            "drum", "horn", "breach", "command", "retreat", "boss_telegraph", "boss_slam", "victory", "defeat",
            "wind_plain", "wind_bridge", "wind_rush", "map_breeze", "town_day", "town_festival", "battle_crowd",
            "title", "worldmap", "town", "battle_siege", "battle_boss", "battle",
            "ui_click", "ui_tab", "ui_cancel", "ui_coin", "ui_build", "ui_recruit",
            "ui_equip", "ui_festival", "ui_march", "ui_toast"
        };

        private sealed class ClipPool
        {
            public readonly List<AudioClip> Clips = new();
            public int LastIndex = -1;

            public AudioClip Pick()
            {
                int n = Clips.Count;
                if (n == 0) return null;
                if (n == 1) { LastIndex = 0; return Clips[0]; }
                int idx = UnityEngine.Random.Range(0, n);
                if (idx == LastIndex) idx = (idx + 1 + UnityEngine.Random.Range(0, n - 1)) % n;
                LastIndex = idx;
                return Clips[idx];
            }
        }

        private sealed class VoiceSlot
        {
            public AudioSource Src;
            public int Priority = 256;
            public float StartTime;
            public float BaseVol;
            public float Pitch = 1f;
            public string CueKey = "";
        }

        private sealed class CrossfadeDeck
        {
            public AudioSource A;
            public AudioSource B;
            public bool UsingA = true;
            public float WeightA;
            public float WeightB;
            public float TargetA;
            public float TargetB;
            public float FadeSpeed = 1f;
            public float BaseGain = 1f;
            public AudioClip CurrentClip;

            public void Play(AudioClip clip, float baseGain, float fadeSeconds)
            {
                BaseGain = baseGain;
                FadeSpeed = 1f / Mathf.Max(0.05f, fadeSeconds);
                if (clip == CurrentClip && (Active.isPlaying || clip == null)) return;
                CurrentClip = clip;
                UsingA = !UsingA;
                AudioSource next = Active;
                TargetA = UsingA ? 1f : 0f;
                TargetB = UsingA ? 0f : 1f;
                if (clip != null)
                {
                    if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType != AudioClipLoadType.Streaming)
                    {
                        clip.LoadAudioData();
                    }
                    next.clip = clip;
                    next.volume = 0f;
                    if (UsingA) WeightA = 0f; else WeightB = 0f;
                    next.Play();
                }
                else
                {
                    TargetA = 0f;
                    TargetB = 0f;
                }
            }

            public AudioSource Active => UsingA ? A : B;
            public bool HasPlayingAudio => (A != null && A.isPlaying && WeightA > 0.01f) || (B != null && B.isPlaying && WeightB > 0.01f);

            public void Tick(float udt, float busGain, bool muted)
            {
                WeightA = Mathf.MoveTowards(WeightA, TargetA, udt * FadeSpeed);
                WeightB = Mathf.MoveTowards(WeightB, TargetB, udt * FadeSpeed);
                if (A != null)
                {
                    A.volume = muted ? 0f : WeightA * BaseGain * busGain;
                    if (!muted && WeightA <= 0.0005f && TargetA <= 0f && A.isPlaying) A.Stop();
                }
                if (B != null)
                {
                    B.volume = muted ? 0f : WeightB * BaseGain * busGain;
                    if (!muted && WeightB <= 0.0005f && TargetB <= 0f && B.isPlaying) B.Stop();
                }
            }

            public void SetPaused(bool paused)
            {
                if (paused)
                {
                    if (A != null && A.isPlaying) A.Pause();
                    if (B != null && B.isPlaying) B.Pause();
                }
                else
                {
                    if (A != null && A.clip != null && (TargetA > 0f || WeightA > 0.01f)) A.UnPause();
                    if (B != null && B.clip != null && (TargetB > 0f || WeightB > 0.01f)) B.UnPause();
                }
            }
        }

        private static readonly float[] DefaultSliders = { 0.90f, 0.72f, 0.65f, 0.85f, 0.75f };
        private static readonly string[] PrefSuffixes = { "Master", "Music", "Ambience", "Sfx", "Ui" };

        private readonly float[] _sliders = new float[5];
        private bool _muted;
        private bool _prefsDirty;
        private float _prefsSaveTimer;
        private bool _initialized;

        private AudioMixer _mixer;
        private VoiceSlot[] _sfxPool;
        private VoiceSlot[] _aiPool;
        private VoiceSlot[] _uiPool;
        private AudioSource _heroSwingSrc;
        private AudioSource _heroHitSrc;
        private AudioSource _hornSrc;
        private float _heroSwingBaseVol;
        private float _heroHitBaseVol;
        private float _hornElapsed;
        private float _hornDuration;
        private bool _hornPlaying;
        private float _lastAiSfxTime = -10f;
        private CrossfadeDeck _bgm;
        private CrossfadeDeck _amb;
        private AudioSource _windSrc;
        private float _windCurrentVol;
        private float _windTargetVol;
        private AudioSource[] _drumSources;
        private int _drumSrcIdx;

        private readonly Dictionary<string, ClipPool> _customPools = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AudioClip> _legacyClips = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ClipPool> _procPools = new(StringComparer.Ordinal);
        private readonly List<AudioClip> _ownedProcedural = new();
        private readonly Dictionary<string, float> _lastCueTime = new(StringComparer.Ordinal);
        private string[] _sortedPrefixes;

        private BgmCue _activeBgmCue = BgmCue.None;
        private AmbienceCue _activeAmbCue = AmbienceCue.None;
        private bool _combatActive;
        private bool _overviewDuck;
        private float _stingerDuckTimer;
        private float _musicDuckGain = 1f;
        private double _nextDrumDsp;
        private int _drumBeat;
        private int _lastSpecialUiFrame = -1;

        public bool IsMuted => _muted;
        public int CustomClipCount { get; private set; }
        public int CustomSlotCount => _customPools.Count;
        public int LegacyClipCount => _legacyClips.Count;
        public BgmCue ActiveBgmCue => _activeBgmCue;
        public AmbienceCue ActiveAmbienceCue => _activeAmbCue;
        public int ThrottledPlayCount { get; private set; }
        public int VoiceStealCount { get; private set; }

        public int MaxAiConcurrentVoices => AiPoolSize;
        public float AiMaxHearingDistance => AiMaxDistance;
        public float AiMinIntervalSeconds => AiMinTriggerInterval;

        public int ActiveAiVoices
        {
            get
            {
                if (_aiPool == null) return 0;
                int c = 0;
                for (int i = 0; i < _aiPool.Length; i++)
                {
                    if (_aiPool[i].Src != null && _aiPool[i].Src.isPlaying) c++;
                }
                return c;
            }
        }

        public int ActiveSfxVoices
        {
            get
            {
                int c = ActiveAiVoices;
                if (_heroSwingSrc != null && _heroSwingSrc.isPlaying) c++;
                if (_heroHitSrc != null && _heroHitSrc.isPlaying) c++;
                if (_hornSrc != null && _hornSrc.isPlaying) c++;
                if (_sfxPool == null) return c;
                for (int i = 0; i < _sfxPool.Length; i++)
                {
                    if (_sfxPool[i].Src != null && _sfxPool[i].Src.isPlaying) c++;
                }
                return c;
            }
        }

        public event Action OnSettingsChanged;

        public static GameAudioManager FindExisting() => FindAnyObjectByType<GameAudioManager>();

        public static GameAudioManager Ensure()
        {
            GameAudioManager existing = FindAnyObjectByType<GameAudioManager>();
            if (existing != null)
            {
                existing.InitializeIfNeeded();
                return existing;
            }
            var go = new GameObject("GameAudioManager");
            DontDestroyOnLoad(go);
            GameAudioManager mgr = go.AddComponent<GameAudioManager>();
            mgr.InitializeIfNeeded();
            return mgr;
        }

        public static float SliderToLinear(float slider01)
        {
            float v = Mathf.Clamp01(slider01);
            return v <= 0.0001f ? 0f : v * v;
        }

        public static float LinearToDb(float linear)
        {
            return linear <= 0.0001f ? -80f : 20f * Mathf.Log10(linear);
        }

        private float MasterGain => _muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Master]);
        private float MusicGain => _muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Music]) * _musicDuckGain;
        private float AmbienceGain => _muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Ambience]) * (_overviewDuck ? 0.70f : 1f);
        private float SfxGain => _muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Sfx]);
        private float UiGain => _muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Ui]);

        private void Awake()
        {
            GameAudioManager[] all = FindObjectsByType<GameAudioManager>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != this)
                {
                    Destroy(gameObject);
                    return;
                }
            }
            DontDestroyOnLoad(gameObject);
            InitializeIfNeeded();
        }

        private void InitializeIfNeeded()
        {
            if (_initialized) return;
            _initialized = true;

            _sortedPrefixes = new string[KnownPrefixes.Length];
            Array.Copy(KnownPrefixes, _sortedPrefixes, KnownPrefixes.Length);
            Array.Sort(_sortedPrefixes, (a, b) => b.Length.CompareTo(a.Length));

            LoadPreferences();
            BuildAudioSources();
            SynthesizeProceduralFallbacks();
            ReloadLibrary();
            ApplyBusVolumes(immediate: true);
            EnsureListenerLimiter();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            FlushPreferences();
            for (int i = 0; i < _ownedProcedural.Count; i++)
            {
                if (_ownedProcedural[i] != null) Destroy(_ownedProcedural[i]);
            }
            _ownedProcedural.Clear();
            // Reset AudioListener.volume cleanly if this manager was the active one
            if (_initialized) AudioListener.volume = 1f;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) FlushPreferences();
        }

        private void OnApplicationQuit()
        {
            FlushPreferences();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureListenerLimiter();
            _overviewDuck = false;
            _windTargetVol = 0f;
            if (!string.Equals(scene.name, CampaignRuntime.BattleSceneName, StringComparison.Ordinal))
            {
                _combatActive = false;
            }
        }

        public void EnsureListenerLimiter()
        {
            AudioListener[] listeners = FindObjectsByType<AudioListener>();
            for (int i = 0; i < listeners.Length; i++)
            {
                AudioListener l = listeners[i];
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy) continue;
                var lim = l.GetComponent<AudioMasterLimiter>();
                if (lim == null) l.gameObject.AddComponent<AudioMasterLimiter>();
                break;
            }
        }

        private AudioSource CreateSource(string label, int priority, bool loop, AudioMixerGroup group)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.dopplerLevel = 0f;
            src.priority = priority;
            src.outputAudioMixerGroup = group;
            return src;
        }

        private AudioMixerGroup FindGroup(string name)
        {
            if (_mixer == null) return null;
            AudioMixerGroup[] groups = _mixer.FindMatchingGroups(name);
            return groups != null && groups.Length > 0 ? groups[0] : null;
        }

        private void BuildAudioSources()
        {
            _mixer = Resources.Load<AudioMixer>("Audio/RiverMarchMixer");
            AudioMixerGroup gMusic = FindGroup("Music");
            AudioMixerGroup gAmb = FindGroup("Ambience");
            AudioMixerGroup gSfx = FindGroup("SFX");
            AudioMixerGroup gUi = FindGroup("UI");

            _sfxPool = new VoiceSlot[SfxPoolSize];
            for (int i = 0; i < SfxPoolSize; i++)
            {
                _sfxPool[i] = new VoiceSlot { Src = CreateSource($"Sfx_{i}", 128, false, gSfx) };
            }

            // Dedicated Hero high-priority 2D channels (never stolen by AI crowd clutter)
            _heroSwingSrc = CreateSource("HeroSwing", 32, false, gSfx);
            _heroHitSrc = CreateSource("HeroHit", 24, false, gSfx);
            _hornSrc = CreateSource("BattleHorn", 48, false, gSfx);

            // Strict 3-voice 3D spatialized AI pool (10m fast falloff, 0.08s global min interval)
            AnimationCurve aiRolloff = new AnimationCurve(
                new Keyframe(0f, 1.0f, 0f, -0.4f),
                new Keyframe(0.15f, 0.92f, -1.6f, -1.6f),
                new Keyframe(0.50f, 0.28f, -1.1f, -0.8f),
                new Keyframe(1.0f, 0.0f, -0.35f, 0f));
            _aiPool = new VoiceSlot[AiPoolSize];
            for (int i = 0; i < AiPoolSize; i++)
            {
                var child = new GameObject($"AiSfx_{i}");
                child.transform.SetParent(transform, false);
                var src = child.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 1.0f;
                src.dopplerLevel = 0f;
                src.priority = 180;
                src.minDistance = AiMinDistance;
                src.maxDistance = AiMaxDistance;
                src.rolloffMode = AudioRolloffMode.Custom;
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, aiRolloff);
                src.outputAudioMixerGroup = gSfx;
                _aiPool[i] = new VoiceSlot { Src = src };
            }

            _uiPool = new VoiceSlot[UiPoolSize];
            for (int i = 0; i < UiPoolSize; i++)
            {
                _uiPool[i] = new VoiceSlot { Src = CreateSource($"Ui_{i}", 64, false, gUi) };
            }

            _bgm = new CrossfadeDeck
            {
                A = CreateSource("BgmA", 32, true, gMusic),
                B = CreateSource("BgmB", 32, true, gMusic)
            };

            _amb = new CrossfadeDeck
            {
                A = CreateSource("AmbA", 128, true, gAmb),
                B = CreateSource("AmbB", 128, true, gAmb)
            };

            _windSrc = CreateSource("WindRush", 140, true, gAmb);

            _drumSources = new[]
            {
                CreateSource("DrumA", 48, false, gMusic),
                CreateSource("DrumB", 48, false, gMusic)
            };
        }

        // -------------------- Settings & Persistence --------------------

        public float GetVolume(AudioBus bus) => _sliders[(int)bus];

        public void SetVolume(AudioBus bus, float slider01, bool deferSave = false)
        {
            int idx = (int)bus;
            float clamped = Mathf.Clamp01(slider01);
            if (Mathf.Approximately(_sliders[idx], clamped)) return;
            _sliders[idx] = clamped;
            if (deferSave)
            {
                _prefsDirty = true;
                _prefsSaveTimer = 0.35f;
            }
            else
            {
                SavePreferences();
            }
            ApplyBusVolumes(immediate: false);
            OnSettingsChanged?.Invoke();
        }

        public bool ToggleMute()
        {
            SetMuted(!_muted);
            return _muted;
        }

        public void SetMuted(bool muted)
        {
            if (_muted == muted) return;
            _muted = muted;
            PlayerPrefs.SetInt(PrefMuted, _muted ? 1 : 0);
            _prefsDirty = true;
            _prefsSaveTimer = 0.1f;

            if (_muted)
            {
                StopPool(_sfxPool);
                StopPool(_aiPool);
                StopPool(_uiPool);
                if (_heroSwingSrc != null && _heroSwingSrc.isPlaying) _heroSwingSrc.Stop();
                if (_heroHitSrc != null && _heroHitSrc.isPlaying) _heroHitSrc.Stop();
                if (_hornSrc != null && _hornSrc.isPlaying) _hornSrc.Stop();
                _hornPlaying = false;
                if (_drumSources != null)
                {
                    for (int i = 0; i < _drumSources.Length; i++) _drumSources[i]?.Stop();
                }
                if (_windSrc != null && _windSrc.isPlaying) _windSrc.Stop();
                _windCurrentVol = 0f;
            }
            _bgm?.SetPaused(_muted);
            _amb?.SetPaused(_muted);
            ApplyBusVolumes(immediate: true);
            OnSettingsChanged?.Invoke();
        }

        public void ResetDefaults()
        {
            for (int i = 0; i < DefaultSliders.Length; i++) _sliders[i] = DefaultSliders[i];
            _muted = false;
            _bgm?.SetPaused(false);
            _amb?.SetPaused(false);
            SavePreferences();
            ApplyBusVolumes(immediate: true);
            OnSettingsChanged?.Invoke();
        }

        private void LoadPreferences()
        {
            for (int i = 0; i < DefaultSliders.Length; i++)
            {
                _sliders[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + PrefSuffixes[i], DefaultSliders[i]));
            }
            _muted = PlayerPrefs.GetInt(PrefMuted, 0) != 0;
        }

        private void SavePreferences()
        {
            for (int i = 0; i < DefaultSliders.Length; i++)
            {
                PlayerPrefs.SetFloat(PrefPrefix + PrefSuffixes[i], _sliders[i]);
            }
            PlayerPrefs.SetInt(PrefMuted, _muted ? 1 : 0);
            PlayerPrefs.Save();
            _prefsDirty = false;
        }

        private void FlushPreferences()
        {
            if (_prefsDirty) SavePreferences();
        }

        private void ApplyBusVolumes(bool immediate)
        {
            AudioListener.volume = _muted ? 0f : (_mixer != null ? 1f : MasterGain);

            if (_mixer != null)
            {
                _mixer.SetFloat("MasterVolume", LinearToDb(MasterGain));
                _mixer.SetFloat("MusicVolume", LinearToDb(_muted ? 0f : SliderToLinear(_sliders[(int)AudioBus.Music])));
                _mixer.SetFloat("MusicDuckVolume", LinearToDb(_musicDuckGain));
                _mixer.SetFloat("AmbienceVolume", LinearToDb(AmbienceGain));
                _mixer.SetFloat("SfxVolume", LinearToDb(SfxGain));
                _mixer.SetFloat("UiVolume", LinearToDb(UiGain));
            }

            float sfxG = _mixer != null ? 1f : SfxGain;
            float uiG = _mixer != null ? 1f : UiGain;
            if (_heroSwingSrc != null && _heroSwingSrc.isPlaying)
                _heroSwingSrc.volume = _muted ? 0f : Mathf.Clamp01(_heroSwingBaseVol * sfxG);
            if (_heroHitSrc != null && _heroHitSrc.isPlaying)
                _heroHitSrc.volume = _muted ? 0f : Mathf.Clamp01(_heroHitBaseVol * sfxG);
            if (_aiPool != null)
            {
                for (int i = 0; i < _aiPool.Length; i++)
                {
                    if (_aiPool[i].Src != null && _aiPool[i].Src.isPlaying)
                    {
                        _aiPool[i].Src.volume = _muted ? 0f : Mathf.Clamp01(_aiPool[i].BaseVol * sfxG);
                    }
                }
            }
            if (_sfxPool != null)
            {
                for (int i = 0; i < _sfxPool.Length; i++)
                {
                    if (_sfxPool[i].Src != null && _sfxPool[i].Src.isPlaying)
                    {
                        _sfxPool[i].Src.volume = _muted ? 0f : Mathf.Clamp01(_sfxPool[i].BaseVol * sfxG);
                    }
                }
            }
            if (_uiPool != null)
            {
                for (int i = 0; i < _uiPool.Length; i++)
                {
                    if (_uiPool[i].Src != null && _uiPool[i].Src.isPlaying)
                    {
                        _uiPool[i].Src.volume = _muted ? 0f : Mathf.Clamp01(_uiPool[i].BaseVol * uiG);
                    }
                }
            }
            if (immediate)
            {
                _bgm?.Tick(0f, _mixer != null ? 1f : MusicGain, _muted);
                _amb?.Tick(0f, _mixer != null ? 1f : AmbienceGain, _muted);
            }
        }

        private static void StopPool(VoiceSlot[] pool)
        {
            if (pool == null) return;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i].Src != null && pool[i].Src.isPlaying) pool[i].Src.Stop();
            }
        }

        // -------------------- Library Loading --------------------

        public void ReloadLibrary()
        {
            _customPools.Clear();
            _legacyClips.Clear();
            CustomClipCount = 0;

            for (int c = 0; c < Categories.Length; c++)
            {
                string cat = Categories[c];
                bool isBgmOrAmb = cat == "Bgm" || cat == "Ambience";
                AudioClip[] loaded = Resources.LoadAll<AudioClip>("Audio/" + cat);
                if (loaded == null) continue;
                for (int i = 0; i < loaded.Length; i++)
                {
                    AudioClip clip = loaded[i];
                    if (clip == null) continue;
                    string stem = clip.name.Trim().ToLowerInvariant();
                    string prefix = MatchPrefix(stem, isBgm: cat == "Bgm");
                    string key = cat == "Bgm" ? "bgm:" + prefix : prefix;
                    if (!_customPools.TryGetValue(key, out ClipPool pool))
                    {
                        pool = new ClipPool();
                        _customPools[key] = pool;
                    }
                    pool.Clips.Add(clip);
                    CustomClipCount++;
                    if (!isBgmOrAmb) PreloadClip(clip);
                }
            }

            string[] legacyNames =
            {
                "armor", "breach", "clang", "cloth", "command", "earth", "fracture",
                "grass", "hide", "impact", "iron", "parry", "planks", "plates",
                "return", "shield", "stone", "swish", "victory", "water", "wind"
            };
            for (int i = 0; i < legacyNames.Length; i++)
            {
                string n = legacyNames[i];
                AudioClip clip = Resources.Load<AudioClip>("Audio/" + n);
                if (clip == null) continue;
                _legacyClips[n] = clip;
                PreloadClip(clip);
            }

            // Re-apply active scene BGM/ambience if a newly loaded clip now fills that slot
            if (_activeBgmCue != BgmCue.None)
            {
                BgmCue cur = _activeBgmCue;
                _activeBgmCue = BgmCue.None;
                SetBgm(cur, 0.45f);
            }
            if (_activeAmbCue != AmbienceCue.None)
            {
                AmbienceCue cur = _activeAmbCue;
                _activeAmbCue = AmbienceCue.None;
                SetAmbience(cur, 0.45f);
            }
            OnSettingsChanged?.Invoke();
        }

        private string MatchPrefix(string stem, bool isBgm)
        {
            for (int i = 0; i < _sortedPrefixes.Length; i++)
            {
                string p = _sortedPrefixes[i];
                if (stem == p || stem.StartsWith(p + "_", StringComparison.Ordinal)) return p;
                if (stem.StartsWith(p, StringComparison.Ordinal) && stem.Length > p.Length && char.IsDigit(stem[p.Length])) return p;
            }
            // Also strip trailing _01 / 01 if user named a clip slightly outside the table
            string stripped = Regex.Replace(stem, @"[_-]?\d+$", "");
            return string.IsNullOrEmpty(stripped) ? stem : stripped;
        }

        private static void PreloadClip(AudioClip clip)
        {
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded && clip.loadType != AudioClipLoadType.Streaming)
            {
                clip.LoadAudioData();
            }
        }

        private bool TryPickCustom(string key, out AudioClip clip)
        {
            if (_customPools.TryGetValue(key, out ClipPool pool) && pool.Clips.Count > 0)
            {
                clip = pool.Pick();
                return clip != null;
            }
            clip = null;
            return false;
        }

        private AudioClip GetLegacy(string name)
        {
            return _legacyClips.TryGetValue(name, out AudioClip c) ? c : null;
        }

        private AudioClip PickProcedural(string key)
        {
            return _procPools.TryGetValue(key, out ClipPool pool) ? pool.Pick() : null;
        }

        private void AddProcedural(string key, AudioClip clip)
        {
            if (clip == null) return;
            _ownedProcedural.Add(clip);
            if (!_procPools.TryGetValue(key, out ClipPool pool))
            {
                pool = new ClipPool();
                _procPools[key] = pool;
            }
            pool.Clips.Add(clip);
        }

        // -------------------- Update Loop (Fades, Ducking, DSP War Drum) --------------------

        private void Update()
        {
            float udt = Mathf.Min(0.1f, Time.unscaledDeltaTime);

            if (_prefsDirty)
            {
                _prefsSaveTimer -= udt;
                if (_prefsSaveTimer <= 0f) FlushPreferences();
            }

            if (_stingerDuckTimer > 0f) _stingerDuckTimer = Mathf.Max(0f, _stingerDuckTimer - udt);
            float targetDuck = 1f;
            if (_stingerDuckTimer > 0f) targetDuck = Mathf.Min(targetDuck, 0.32f); // ~ -10 dB
            if (_overviewDuck) targetDuck = Mathf.Min(targetDuck, 0.50f);          // ~ -6 dB
            float duckRate = targetDuck < _musicDuckGain ? 12f : 2.8f;             // Fast attack, smooth release (no pumping)
            _musicDuckGain = Mathf.Lerp(_musicDuckGain, targetDuck, 1f - Mathf.Exp(-duckRate * udt));

            if (_mixer != null)
            {
                _mixer.SetFloat("MusicDuckVolume", LinearToDb(_musicDuckGain));
                _mixer.SetFloat("AmbienceVolume", LinearToDb(AmbienceGain));
            }

            _bgm?.Tick(udt, _mixer != null ? 1f : MusicGain, _muted);
            _amb?.Tick(udt, _mixer != null ? 1f : AmbienceGain, _muted);

            // Smooth horn fade-in / fade-out envelope so battle start never jars
            if (_hornPlaying && _hornSrc != null)
            {
                _hornElapsed += udt;
                if (!_hornSrc.isPlaying || _hornElapsed >= _hornDuration)
                {
                    _hornSrc.Stop();
                    _hornPlaying = false;
                }
                else
                {
                    float fadeIn = Mathf.Clamp01(_hornElapsed / Mathf.Max(0.05f, HornFadeInSeconds));
                    float remain = _hornDuration - _hornElapsed;
                    float fadeOut = Mathf.Clamp01(remain / Mathf.Max(0.08f, HornFadeOutSeconds));
                    float env = Mathf.SmoothStep(0f, 1f, fadeIn) * Mathf.SmoothStep(0f, 1f, fadeOut);
                    float sfxG = _mixer != null ? 1f : SfxGain;
                    _hornSrc.volume = _muted ? 0f : Mathf.Clamp01(HornPeakVolume * env * sfxG);
                }
            }

            // Smooth wind-rush fade (no abrupt Stop cutoff when horse slows below 7.5 m/s)
            if (_windSrc != null)
            {
                float rate = _windTargetVol > _windCurrentVol ? 4.5f : 5.5f;
                _windCurrentVol = Mathf.Lerp(_windCurrentVol, _muted ? 0f : _windTargetVol, 1f - Mathf.Exp(-rate * udt));
                float ambG = _mixer != null ? 1f : AmbienceGain;
                _windSrc.volume = _windCurrentVol * ambG;
                if (!_muted && _windCurrentVol > 0.004f)
                {
                    if (_windSrc.clip == null)
                    {
                        _windSrc.clip = TryPickCustom("wind_rush", out AudioClip wr) ? wr : GetLegacy("wind");
                    }
                    if (_windSrc.clip != null && !_windSrc.isPlaying) _windSrc.Play();
                }
                else if (_windSrc.isPlaying && _windCurrentVol <= 0.003f)
                {
                    _windSrc.Stop();
                    _windCurrentVol = 0f;
                }
            }

            // Adaptive low war-drum pulse when fighting WITHOUT a custom battle BGM track
            TickAdaptiveWarDrum();
        }

        private void TickAdaptiveWarDrum()
        {
            bool hasRealBattleBgm = _bgm != null && _bgm.HasPlayingAudio &&
                                    (_activeBgmCue == BgmCue.Battle || _activeBgmCue == BgmCue.BattleSiege || _activeBgmCue == BgmCue.BattleBoss);
            if (!_combatActive || _muted || hasRealBattleBgm || _drumSources == null)
            {
                _nextDrumDsp = 0d;
                return;
            }

            double now = AudioSettings.dspTime;
            if (_nextDrumDsp <= 0d || _nextDrumDsp < now - 0.5d)
            {
                _nextDrumDsp = now + 0.08d;
            }

            if (now + 0.09d >= _nextDrumDsp)
            {
                AudioClip drum = TryPickCustom("drum", out AudioClip cd) ? cd : PickProcedural("drum");
                if (drum != null)
                {
                    bool strong = (_drumBeat % 4 == 0);
                    AudioSource src = _drumSources[_drumSrcIdx];
                    _drumSrcIdx = 1 - _drumSrcIdx;
                    src.clip = drum;
                    src.pitch = strong ? UnityEngine.Random.Range(0.87f, 0.93f) : UnityEngine.Random.Range(1.01f, 1.09f);
                    float musG = _mixer != null ? 1f : MusicGain;
                    src.volume = Mathf.Clamp01((strong ? 0.34f : 0.18f) * musG);
                    src.PlayScheduled(_nextDrumDsp);
                }
                double step = (_drumBeat % 4 == 1) ? 0.58d : ((_drumBeat % 4 == 3) ? 0.42d : 0.36d);
                _nextDrumDsp += step;
                _drumBeat++;
            }
        }

        // -------------------- Scene Music & Ambience --------------------

        public void SetSceneAudio(BgmCue bgm, AmbienceCue ambience, float fadeSeconds = 1.0f)
        {
            SetBgm(bgm, fadeSeconds);
            SetAmbience(ambience, fadeSeconds);
        }

        public void SetBgm(BgmCue cue, float fadeSeconds = 1.1f)
        {
            if (_activeBgmCue == cue && _bgm != null) return;
            _activeBgmCue = cue;
            if (_bgm == null) return;

            AudioClip clip = null;
            if (cue != BgmCue.None)
            {
                string key = cue switch
                {
                    BgmCue.Title => "bgm:title",
                    BgmCue.WorldMap => "bgm:worldmap",
                    BgmCue.Town => "bgm:town",
                    BgmCue.TownFestival => "bgm:town_festival",
                    BgmCue.BattleSiege => "bgm:battle_siege",
                    BgmCue.BattleBoss => "bgm:battle_boss",
                    _ => "bgm:battle"
                };
                if (!TryPickCustom(key, out clip))
                {
                    // Graceful hierarchy for specialized sub-cues (no cheesy procedural BGM fallback)
                    if (cue == BgmCue.TownFestival) TryPickCustom("bgm:town", out clip);
                    else if (cue == BgmCue.BattleSiege || cue == BgmCue.BattleBoss) TryPickCustom("bgm:battle", out clip);
                }
            }
            _bgm.Play(clip, 0.56f, fadeSeconds);
            if (_muted) _bgm.SetPaused(true);
        }

        public void SetAmbience(AmbienceCue cue, float fadeSeconds = 1.0f)
        {
            if (_activeAmbCue == cue && _amb != null) return;
            _activeAmbCue = cue;
            if (_amb == null) return;

            AudioClip clip = null;
            float baseGain = 0.24f;
            switch (cue)
            {
                case AmbienceCue.WindPlain:
                    if (!TryPickCustom("wind_plain", out clip)) clip = GetLegacy("wind");
                    baseGain = 0.20f;
                    break;
                case AmbienceCue.WindBridge:
                    if (!TryPickCustom("wind_bridge", out clip) && !TryPickCustom("wind_plain", out clip)) clip = GetLegacy("wind");
                    baseGain = 0.22f;
                    break;
                case AmbienceCue.MapBreeze:
                    if (!TryPickCustom("map_breeze", out clip) && !TryPickCustom("wind_plain", out clip)) clip = GetLegacy("wind");
                    baseGain = 0.14f;
                    break;
                case AmbienceCue.TownDay:
                    if (!TryPickCustom("town_day", out clip)) { clip = GetLegacy("wind"); baseGain = 0.10f; }
                    else baseGain = 0.28f;
                    break;
                case AmbienceCue.TownFestival:
                    if (!TryPickCustom("town_festival", out clip) && !TryPickCustom("town_day", out clip)) { clip = GetLegacy("wind"); baseGain = 0.12f; }
                    else baseGain = 0.32f;
                    break;
                case AmbienceCue.BattleCrowd:
                    if (!TryPickCustom("battle_crowd", out clip) && !TryPickCustom("wind_plain", out clip)) { clip = GetLegacy("wind"); baseGain = 0.18f; }
                    else baseGain = 0.30f;
                    break;
            }
            _amb.Play(clip, baseGain, fadeSeconds);
            if (_muted) _amb.SetPaused(true);
        }

        public void SetCombatActive(bool active)
        {
            _combatActive = active;
            if (!active) _nextDrumDsp = 0d;
        }

        public void SetOverviewDuck(bool active) => _overviewDuck = active;
        public void TriggerStingerDuck(float seconds = 1.1f) => _stingerDuckTimer = Mathf.Max(_stingerDuckTimer, seconds);

        public void UpdateWindRush(float speed)
        {
            _windTargetVol = speed < 6.5f ? 0f : Mathf.Clamp((speed - 6.5f) * 0.032f, 0f, 0.36f);
        }

        // -------------------- Core Playback (Pitch-Safe Pool) --------------------

        private bool CheckCooldown(string key, float cooldown)
        {
            if (cooldown <= 0f) return true;
            float now = Time.unscaledTime;
            if (_lastCueTime.TryGetValue(key, out float prev) && now - prev < cooldown)
            {
                ThrottledPlayCount++;
                return false;
            }
            _lastCueTime[key] = now;
            return true;
        }

        private static bool TryComputeSpatial(Vector3? worldPos, float minDist, float maxDist, out float atten, out float pan)
        {
            if (!worldPos.HasValue)
            {
                atten = 1f;
                pan = 0f;
                return true;
            }
            Camera cam = Camera.main;
            if (cam == null)
            {
                atten = 1f;
                pan = 0f;
                return true;
            }
            Vector3 d = worldPos.Value - cam.transform.position;
            float dist = d.magnitude;
            if (dist >= maxDist)
            {
                atten = 0f;
                pan = 0f;
                return false;
            }
            float t = Mathf.Clamp01((dist - minDist) / Mathf.Max(0.1f, maxDist - minDist));
            atten = (1f - t) * (1f - t);
            float rightDot = Vector3.Dot(d / Mathf.Max(0.01f, dist), cam.transform.right);
            pan = Mathf.Clamp(rightDot * 0.65f, -0.65f, 0.65f);
            return atten > 0.015f;
        }

        private VoiceSlot AcquireVoice(VoiceSlot[] pool, int priority)
        {
            VoiceSlot bestSteal = null;
            for (int i = 0; i < pool.Length; i++)
            {
                VoiceSlot s = pool[i];
                if (s.Src == null) continue;
                if (!s.Src.isPlaying) return s;
                if (s.Priority >= priority)
                {
                    if (bestSteal == null || s.Priority > bestSteal.Priority ||
                        (s.Priority == bestSteal.Priority && s.StartTime < bestSteal.StartTime))
                    {
                        bestSteal = s;
                    }
                }
            }
            if (bestSteal != null) VoiceStealCount++;
            return bestSteal;
        }

        private void PlayOnPool(
            VoiceSlot[] pool,
            bool isUi,
            AudioClip clip,
            float vol,
            float pitch,
            float pitchJitter,
            float volJitter,
            int priority,
            string cueKey,
            Vector3? worldPos = null,
            float minDist = 10f,
            float maxDist = 46f)
        {
            if (clip == null || _muted || pool == null) return;
            if (!TryComputeSpatial(worldPos, minDist, maxDist, out float atten, out float pan)) return;

            float vj = volJitter > 0f ? UnityEngine.Random.Range(1f - volJitter, 1f + volJitter) : 1f;
            float baseVol = Mathf.Clamp01(vol * atten * vj);
            float busG = _mixer != null ? 1f : (isUi ? UiGain : SfxGain);
            if (baseVol * busG <= 0.002f) return;

            VoiceSlot slot = AcquireVoice(pool, priority);
            if (slot == null) return;

            if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType != AudioClipLoadType.Streaming)
            {
                clip.LoadAudioData();
            }

            float p = Mathf.Clamp(pitch + (pitchJitter > 0f ? UnityEngine.Random.Range(-pitchJitter, pitchJitter) : 0f), 0.55f, 1.85f);
            slot.Src.Stop();
            slot.Src.clip = clip;
            slot.Src.pitch = p;
            slot.Src.panStereo = pan;
            slot.Src.priority = priority;
            slot.Src.volume = Mathf.Clamp01(baseVol * busG);
            slot.Priority = priority;
            slot.StartTime = Time.unscaledTime;
            slot.BaseVol = baseVol;
            slot.Pitch = p;
            slot.CueKey = cueKey;
            slot.Src.Play();
        }

        private void PlaySfx(AudioClip clip, float vol, float pitch = 1f, float pitchJitter = 0.06f, int priority = 100, string key = "", Vector3? pos = null, float minDist = 10f, float maxDist = 46f)
        {
            PlayOnPool(_sfxPool, false, clip, vol, pitch, pitchJitter, 0.07f, priority, key, pos, minDist, maxDist);
        }

        private void PlayHeroChannel(AudioSource src, AudioClip clip, float vol, ref float baseVolOut, float pitch = 1f)
        {
            if (src == null || clip == null || _muted) return;
            float sfxG = _mixer != null ? 1f : SfxGain;
            float finalVol = Mathf.Clamp01(vol * sfxG);
            if (finalVol <= 0.002f) return;
            if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType != AudioClipLoadType.Streaming)
            {
                clip.LoadAudioData();
            }
            src.Stop();
            src.clip = clip;
            src.spatialBlend = 0f;
            src.panStereo = 0f;
            src.pitch = pitch * UnityEngine.Random.Range(HeroPitchMin, HeroPitchMax);
            baseVolOut = Mathf.Clamp01(vol);
            src.volume = finalVol;
            src.Play();
        }

        private void PlayAiSfx(AudioClip clip, float vol, float pitch, float pitchJitter, string key, Vector3? worldPos)
        {
            if (clip == null || _muted || _aiPool == null) return;
            float now = Time.unscaledTime;
            if (now - _lastAiSfxTime < AiMinTriggerInterval)
            {
                ThrottledPlayCount++;
                return;
            }

            Vector3 pos = worldPos ?? Vector3.zero;
            if (worldPos.HasValue)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Vector3 d = pos - cam.transform.position;
                    if (d.sqrMagnitude >= AiMaxDistance * AiMaxDistance)
                    {
                        ThrottledPlayCount++;
                        return;
                    }
                }
            }

            VoiceSlot free = null;
            for (int i = 0; i < _aiPool.Length; i++)
            {
                if (_aiPool[i].Src != null && !_aiPool[i].Src.isPlaying)
                {
                    free = _aiPool[i];
                    break;
                }
            }
            if (free == null)
            {
                // Hard cap of 3 concurrent AI sounds — drop cleanly instead of clipping/stealing
                ThrottledPlayCount++;
                return;
            }

            if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType != AudioClipLoadType.Streaming)
            {
                clip.LoadAudioData();
            }

            _lastAiSfxTime = now;
            float sfxG = _mixer != null ? 1f : SfxGain;
            float baseVol = Mathf.Clamp01(vol * UnityEngine.Random.Range(0.90f, 1.06f));
            free.Src.transform.position = worldPos.HasValue ? pos : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
            free.Src.spatialBlend = 1.0f;
            free.Src.minDistance = AiMinDistance;
            free.Src.maxDistance = AiMaxDistance;
            free.Src.clip = clip;
            free.Src.pitch = Mathf.Clamp(pitch + UnityEngine.Random.Range(-pitchJitter, pitchJitter), 0.72f, 1.38f);
            free.BaseVol = baseVol;
            free.StartTime = now;
            free.CueKey = key;
            free.Src.volume = Mathf.Clamp01(baseVol * sfxG);
            free.Src.Play();
        }

        // -------------------- Combat, Horse & Siege Cues --------------------

        private AudioClip PickCue(string key, string fallback)
        {
            if (TryPickCustom(key, out var clip)) return clip;
            return TryPickCustom(fallback, out clip) ? clip : PickProcedural(fallback);
        }

        public void PlaySwing(bool heavy) => PlaySwing(StrikeKind.Blade, heavy);

        private static string SwingCue(StrikeKind kind, bool heavy)
        {
            return kind switch
            {
                StrikeKind.Fist => "fist_pass",
                StrikeKind.Hammer => "hammer_pass",
                StrikeKind.Polearm => "pole_pass",
                StrikeKind.GreatBlade or StrikeKind.Axe => "greatblade_pass",
                _ => heavy ? "greatblade_pass" : "blade_pass"
            };
        }

        internal void PlaySwing(StrikeKind kind, bool heavy)
        {
            string key = SwingCue(kind, heavy);
            var clip = PickCue(key, heavy ? "swing_heavy" : "swing_light") ?? GetLegacy("swish");
            float volume = kind == StrikeKind.Fist ? 0.32f : heavy ? 0.53f : 0.42f;
            PlayHeroChannel(_heroSwingSrc, clip, volume, ref _heroSwingBaseVol, heavy ? 0.91f : 1f);
        }

        // For a threat at arm's reach, pan around the player rather than the chase camera.
        private static Vector3 NearPlayer(Vector3 source, Vector3 player)
        {
            var cam = Camera.main;
            return cam ? cam.transform.position + (source - player) : source;
        }

        internal void PlayIncomingSwing(StrikeKind kind, Vector3 source, Vector3 player)
        {
            if (_overviewDuck || (source - player).sqrMagnitude > 25f) return;
            string key = SwingCue(kind, false);
            PlayAiSfx(PickCue(key, "swing_light"), .29f, 1.04f, .06f, key, NearPlayer(source, player));
        }

        /// <summary>Hero high-priority compound impact channel (single voice per swing, pitch 0.94..1.08).</summary>
        public void PlayHit(bool heavy, bool kill)
        {
            AudioClip clip;
            float vol;
            if (kill)
            {
                clip = TryPickCustom("hit_kill", out AudioClip ck) ? ck : (PickProcedural("hit_kill") ?? GetLegacy("impact"));
                vol = 0.72f;
            }
            else if (heavy)
            {
                clip = TryPickCustom("hit_heavy", out AudioClip ch) ? ch : (PickProcedural("hit_heavy") ?? GetLegacy("impact"));
                vol = 0.64f;
            }
            else
            {
                clip = TryPickCustom("hit_light", out AudioClip cl) ? cl : (PickProcedural("hit_light") ?? GetLegacy("impact"));
                vol = 0.50f;
            }
            PlayHeroChannel(_heroHitSrc, clip, vol, ref _heroHitBaseVol);
        }

        private AudioClip PickMaterial(ArmorTier armor, bool blocked, bool shield, out string customKey)
        {
            string legacyKey;
            if (blocked)
            {
                customKey = shield ? "hit_shield" : "block";
                legacyKey = shield ? "shield" : "clang";
            }
            else
            {
                switch (armor)
                {
                    case ArmorTier.Cloth: customKey = "hit_cloth"; legacyKey = "cloth"; break;
                    case ArmorTier.Hide: customKey = "hit_hide"; legacyKey = "hide"; break;
                    case ArmorTier.Plates:
                        bool iron = UnityEngine.Random.value < .35f;
                        customKey = iron && _customPools.ContainsKey("hit_iron") ? "hit_iron" : "hit_plates";
                        legacyKey = iron ? "iron" : "plates";
                        break;
                    default: customKey = "hit_armor"; legacyKey = "armor"; break;
                }
            }
            return TryPickCustom(customKey, out AudioClip cc) ? cc : GetLegacy(legacyKey);
        }

        public void PlayMaterialHit(ArmorTier armor, bool blocked, bool shield, Vector3? worldPos = null)
        {
            AudioClip clip = PickMaterial(armor, blocked, shield, out string customKey);
            if (clip == null) return;
            if (worldPos.HasValue)
            {
                PlayAiSfx(clip, blocked ? 0.24f : 0.18f, 1.0f, 0.08f, customKey, worldPos);
                return;
            }
            if (!CheckCooldown("mat_hit", 0.06f)) return;
            PlaySfx(clip, blocked ? 0.34f : 0.24f, 1.0f, 0.07f, 92, customKey);
        }

        internal void PlayContact(in CombatContact hit, Vector3? backgroundPos = null)
        {
            bool defended = hit.Guard != BlockResult.None;
            bool arrow = hit.IsProjectile;
            bool charge = hit.Kind == StrikeKind.Charge;
            if (backgroundPos.HasValue)
            {
                // AI gets just one spatial voice, never the player's hit channel.
                if (!defended && (charge || (arrow && !hit.HardSurface)))
                {
                    string key = charge ? "charge_crash" : "arrow_strike";
                    PlayAiSfx(PickCue(key, charge ? "hit_heavy" : "arrow_hit"), charge ? .31f : .24f,
                        1f, .07f, key, backgroundPos);
                }
                else PlayMaterialHit(hit.Armor, defended, hit.Shield, backgroundPos);
                return;
            }

            // Piercing volleys and a mounted sweep can land simultaneous hits.
            // Give them a short pooled transient without interrupting the hero's melee or parry.
            if (arrow || charge)
            {
                string key = charge ? "charge_crash" : "arrow_strike";
                if (!CheckCooldown(key, charge ? .13f : .085f)) return;
                var clip = PickCue(key, charge ? "hit_heavy" : "arrow_hit");
                PlaySfx(clip, charge ? .63f : .52f, charge ? .89f : 1f, .045f, 65, key);
                if (hit.HardSurface) PlayMaterialHit(hit.Armor, defended, hit.Shield);
            }
            else if (defended)
            {
                var guard = PickMaterial(hit.Armor, true, hit.Shield, out _) ?? PickProcedural("block");
                PlayHeroChannel(_heroHitSrc, guard, hit.Shield ? .40f : .51f, ref _heroHitBaseVol);
            }
            else
            {
                bool blunt = hit.Kind is StrikeKind.Fist or StrikeKind.Hammer;
                if (blunt || hit.HardSurface || (hit.Heavy && !hit.Lethal))
                {
                    var body = PickCue("body_thud", hit.Strong ? "hit_heavy" : "hit_light");
                    PlayHeroChannel(_heroHitSrc, body, hit.Strong ? .64f : .46f, ref _heroHitBaseVol,
                        hit.Strong ? .82f : 1f);
                }
                else PlayHit(hit.Heavy, hit.Lethal);

                if (hit.HardSurface || !blunt) PlayMaterialHit(hit.Armor, false, false);
            }
            if (hit.Guard == BlockResult.GuardBreak) PlayFracture();
        }

        public void PlayParry(bool perfect)
        {
            if (perfect)
            {
                AudioClip c = TryPickCustom("parry", out AudioClip cp) ? cp : (GetLegacy("parry") ?? PickProcedural("parry"));
                PlayHeroChannel(_heroHitSrc, c, 0.68f, ref _heroHitBaseVol);
                return;
            }
            AudioClip b = TryPickCustom("block", out AudioClip cb) ? cb : (GetLegacy("clang") ?? PickProcedural("block"));
            PlayHeroChannel(_heroHitSrc, b, 0.48f, ref _heroHitBaseVol);
        }

        public void PlayChargeReady(bool bow = false)
        {
            string key = bow ? "bow_draw" : "charge_ready";
            PlaySfx(PickCue(key, "charge_ready"), bow ? .34f : .40f, 1f, .02f, 84, key);
        }

        public void PlayBackgroundClash(Vector3? worldPos = null)
        {
            AudioClip c = TryPickCustom("hit_light", out AudioClip cc)
                ? cc
                : (GetLegacy("clang") != null && UnityEngine.Random.value < 0.35f ? GetLegacy("clang") : PickProcedural("hit_light"));
            PlayAiSfx(c, 0.22f, 0.98f, 0.10f, "bg_clash", worldPos);
        }

        public void PlayArrowTwang(Vector3? worldPos = null, bool crossbow = false)
        {
            string key = crossbow ? "bolt_snap" : "bow_snap";
            AudioClip c = PickCue(key, "arrow_twang");
            if (worldPos.HasValue)
            {
                PlayAiSfx(c, crossbow ? .31f : .26f, crossbow ? .92f : 1f, .06f, key, worldPos);
                return;
            }
            PlaySfx(c, .49f, 1f, .05f, 80, key);
        }

        public void PlayArrowHit(Vector3? worldPos = null, string surface = null)
        {
            string key = surface switch
            {
                "water" => "arrow_splash",
                "grass" or "earth" => "arrow_soil",
                "stone" => "arrow_stone",
                _ => "arrow_hit" // Wood, including bridges.
            };
            AudioClip clip = PickCue(key, "arrow_hit");
            PlayAiSfx(clip, .24f, surface == "water" ? 1.15f : 1f, .08f, key, worldPos);
        }

        internal void PlayArrowPass(Vector3 position, Vector3 player)
        {
            if (_overviewDuck || !CheckCooldown("arrow_pass", .22f)) return;
            PlaySfx(PickCue("arrow_pass", "swing_light"), .35f, 1.05f, .075f, 78, "arrow_pass", NearPlayer(position, player));
        }

        internal void PlayCatapult(Vector3 position, bool impact)
        {
            string key = impact ? "boulder_land" : "catapult_release";
            if (!TryComputeSpatial(position, 8f, 42f, out _, out _) || !CheckCooldown(key, .24f)) return;
            PlaySfx(PickCue(key, impact ? "boss_slam" : "swing_heavy"), impact ? .69f : .44f,
                impact ? .88f : 1f, .045f, 85, key, position, 8f, 42f);
        }

        public void PlayDash()
        {
            AudioClip c = TryPickCustom("dash", out AudioClip cc) ? cc : PickProcedural("dash");
            PlaySfx(c, 0.44f, 1.0f, 0.08f, 88, "dash");
        }

        public void PlaySurfaceStep(string surface)
        {
            if (!CheckCooldown("step", 0.12f)) return;
            string s = string.IsNullOrEmpty(surface) ? "earth" : surface;
            string customKey = "step_" + s;
            AudioClip c = TryPickCustom(customKey, out AudioClip cc)
                ? cc
                : (GetLegacy(s) ?? PickProcedural(s == "water" ? "step_water" : "step_earth"));
            PlaySfx(c, s == "water" ? 0.34f : 0.22f, 1.0f, 0.12f, 130, customKey);
        }

        public void PlayHoofbeat(bool gallop, string surface)
        {
            if (!CheckCooldown("hoof", gallop ? 0.10f : 0.16f)) return;
            string key = gallop ? "hoof_gallop" : "hoof_walk";
            AudioClip c = TryPickCustom(key, out AudioClip cc) ? cc : PickProcedural(key);
            float pitch = surface == "stone" || surface == "planks" ? 1.14f : (surface == "grass" ? 0.90f : 1.0f);
            PlaySfx(c, gallop ? 0.36f : 0.24f, pitch, 0.10f, 118, key);
            if (surface == "water") PlaySurfaceStep("water");
        }

        public void PlayHorseMount()
        {
            AudioClip c = TryPickCustom("horse_neigh", out AudioClip cc) ? cc : PickProcedural("horse_neigh");
            PlaySfx(c, 0.46f, 1.0f, 0.06f, 92, "horse_neigh");
        }

        public void PlayHorseFall()
        {
            AudioClip c = TryPickCustom("horse_fall", out AudioClip cc) ? cc : (GetLegacy("fracture") ?? PickProcedural("hit_heavy"));
            PlaySfx(c, 0.72f, 0.86f, 0.05f, 70, "horse_fall");
        }

        public void PlayWarDrum(float accent = 1f)
        {
            AudioClip c = TryPickCustom("drum", out AudioClip cc) ? cc : PickProcedural("drum");
            PlaySfx(c, Mathf.Clamp01(0.68f * accent), 0.92f, 0.05f, 62, "drum");
        }

        public void PlayHorn()
        {
            if (_muted || _hornSrc == null) return;
            AudioClip c = TryPickCustom("horn", out AudioClip cc) ? cc : PickProcedural("horn");
            if (c == null) return;
            if (c.loadState == AudioDataLoadState.Unloaded && c.loadType != AudioClipLoadType.Streaming)
            {
                c.LoadAudioData();
            }
            _hornSrc.Stop();
            _hornSrc.clip = c;
            _hornSrc.spatialBlend = 0f;
            _hornSrc.pitch = 1.0f;
            _hornSrc.volume = 0f;
            _hornElapsed = 0f;
            _hornDuration = Mathf.Max(0.4f, c.length);
            _hornPlaying = true;
            _hornSrc.Play();
        }

        public void PlayHeroSwitch() => PlayUi(UiSoundKind.Equip);

        public void PlayBossTelegraph()
        {
            TriggerStingerDuck(0.8f);
            AudioClip c = TryPickCustom("boss_telegraph", out AudioClip cc) ? cc : PickProcedural("boss_telegraph");
            PlaySfx(c, 0.72f, 0.95f, 0.03f, 56, "boss_telegraph");
        }

        public void PlayBossSlam()
        {
            AudioClip c = TryPickCustom("boss_slam", out AudioClip cc) ? cc : PickProcedural("boss_slam");
            PlaySfx(c, 0.84f, 0.90f, 0.05f, 54, "boss_slam");
        }

        public void PlayVictory()
        {
            TriggerStingerDuck(2.0f);
            if (TryPickCustom("victory", out AudioClip cv)) { PlaySfx(cv, 0.82f, 1.0f, 0f, 40, "victory"); return; }
            AudioClip leg = GetLegacy("victory");
            PlaySfx(leg != null ? leg : PickProcedural("victory"), 0.72f, 1.0f, 0f, 40, "victory");
            PlayWarDrum(0.85f);
        }

        public void PlayDefeat()
        {
            TriggerStingerDuck(1.8f);
            AudioClip c = TryPickCustom("defeat", out AudioClip cd) ? cd : PickProcedural("defeat");
            PlaySfx(c, 0.72f, 1.0f, 0f, 40, "defeat");
        }

        public void PlayBreach()
        {
            TriggerStingerDuck(1.6f);
            AudioClip c = TryPickCustom("breach", out AudioClip cb) ? cb : (GetLegacy("breach") ?? PickProcedural("horn"));
            PlaySfx(c, 0.80f, 0.96f, 0.02f, 44, "breach");
            PlayWarDrum(1.15f);
        }

        public void PlayFracture()
        {
            AudioClip c = TryPickCustom("fracture", out AudioClip cf) ? cf : (GetLegacy("fracture") ?? PickProcedural("block"));
            PlaySfx(c, 0.72f, 0.96f, 0.05f, 70, "fracture");
        }

        public void PlayRetreat()
        {
            TriggerStingerDuck(1.4f);
            AudioClip c = TryPickCustom("retreat", out AudioClip cr) ? cr : (GetLegacy("return") ?? PickProcedural("defeat"));
            PlaySfx(c, 0.64f, 1.0f, 0f, 44, "retreat");
        }

        public void PlayCommandSignal()
        {
            AudioClip c = TryPickCustom("command", out AudioClip cc) ? cc : (GetLegacy("command") ?? PickProcedural("horn"));
            PlaySfx(c, 0.52f, 1.02f, 0.04f, 66, "command");
        }

        public void PlayOrder(ArmyOrder order)
        {
            AudioClip cmd = TryPickCustom("command", out AudioClip cc) ? cc : GetLegacy("command");
            if (cmd != null) PlaySfx(cmd, 0.38f, 1.0f, 0.04f, 68, "command");
            if (order == ArmyOrder.Charge) { PlayHorn(); PlayWarDrum(1.05f); }
            else if (order == ArmyOrder.Follow) PlayWarDrum(0.90f);
            else PlaySfx(TryPickCustom("block", out AudioClip cb) ? cb : (GetLegacy("clang") ?? PickProcedural("block")), 0.44f, 0.80f, 0.04f, 72, "order_hold");
        }

        // -------------------- UI Cues (All 4 Scenes) --------------------

        public void PlayUiClickIfIdle()
        {
            if (Time.frameCount == _lastSpecialUiFrame) return;
            PlayUi(UiSoundKind.Click);
        }

        public void PlayUi(UiSoundKind kind)
        {
            if (kind != UiSoundKind.Click) _lastSpecialUiFrame = Time.frameCount;
            string key = kind switch
            {
                UiSoundKind.Tab => "ui_tab",
                UiSoundKind.Cancel => "ui_cancel",
                UiSoundKind.Coin => "ui_coin",
                UiSoundKind.Build => "ui_build",
                UiSoundKind.Recruit => "ui_recruit",
                UiSoundKind.Equip => "ui_equip",
                UiSoundKind.Festival => "ui_festival",
                UiSoundKind.March => "ui_march",
                UiSoundKind.Toast => "ui_toast",
                _ => "ui_click"
            };
            float cd = kind == UiSoundKind.Click ? 0.04f : 0.06f;
            if (!CheckCooldown(key, cd)) return;

            AudioClip c = TryPickCustom(key, out AudioClip cc) ? cc : PickProcedural(key);
            float vol = kind == UiSoundKind.Click || kind == UiSoundKind.Tab ? 0.34f : 0.48f;
            PlayOnPool(_uiPool, true, c, vol, 1.0f, 0.04f, 0.04f, 60, key);
        }

        public void PlayTestPreview()
        {
            PlayUi(UiSoundKind.Coin);
            PlaySwing(false);
            PlayHit(false, false);
        }

        // -------------------- Procedural Fallback Synthesis --------------------

        private void SynthesizeProceduralFallbacks()
        {
            AddProcedural("swing_light", MakeWhoosh("Proc_SwingLight_A", 0.18f, 540f, 2150f, 0.86f, 11));
            AddProcedural("swing_light", MakeWhoosh("Proc_SwingLight_B", 0.16f, 640f, 2450f, 0.82f, 17));
            AddProcedural("swing_light", MakeWhoosh("Proc_SwingLight_C", 0.20f, 460f, 1920f, 0.88f, 19));
            AddProcedural("swing_heavy", MakeWhoosh("Proc_SwingHeavy", 0.32f, 220f, 1280f, 1.0f, 23));
            AddProcedural("dash", MakeWhoosh("Proc_Dash", 0.18f, 340f, 1550f, 0.82f, 37));

            AddProcedural("hit_light", MakeImpact("Proc_HitLight_A", 0.15f, 165f, 2150f, 0.86f, 41, 0f));
            AddProcedural("hit_light", MakeImpact("Proc_HitLight_B", 0.14f, 185f, 2480f, 0.84f, 43, 0f));
            AddProcedural("hit_light", MakeImpact("Proc_HitLight_C", 0.16f, 148f, 1920f, 0.88f, 47, 0f));
            AddProcedural("hit_heavy", MakeImpact("Proc_HitHeavy", 0.29f, 102f, 1580f, 1.0f, 53, 0.65f));
            AddProcedural("hit_kill", MakeImpact("Proc_HitKill", 0.36f, 84f, 1340f, 1.0f, 67, 0.92f));

            AddProcedural("block", MakeClang("Proc_Block", 0.24f, new[] { 980f, 1620f, 2540f, 3680f }, 0.82f));
            AddProcedural("parry", MakeClang("Proc_Parry", 0.56f, new[] { 1240f, 1980f, 3120f, 4480f }, 1.0f));
            AddProcedural("charge_ready", MakeClang("Proc_ChargeReady", 0.28f, new[] { 1046.5f, 1568.0f, 2093.0f }, 0.72f));
            AddProcedural("arrow_twang", MakePluck("Proc_ArrowTwang", 0.15f, 240f, 480f));
            AddProcedural("arrow_hit", MakeImpact("Proc_ArrowHit", 0.10f, 190f, 2200f, 0.65f, 71, 0f));
            AddProcedural("step_earth", MakeWhoosh("Proc_StepEarth", 0.08f, 180f, 420f, 0.48f, 83));
            AddProcedural("step_water", MakeWhoosh("Proc_StepWater", 0.18f, 900f, 2800f, 0.72f, 97));

            // Dual-knock wooden hoofbeats + gentle snort/neigh cue
            AddProcedural("hoof_walk", MakeHoof("Proc_HoofWalk_A", false, 101));
            AddProcedural("hoof_walk", MakeHoof("Proc_HoofWalk_B", false, 107));
            AddProcedural("hoof_gallop", MakeHoof("Proc_HoofGallop_A", true, 113));
            AddProcedural("hoof_gallop", MakeHoof("Proc_HoofGallop_B", true, 127));
            AddProcedural("horse_neigh", MakeWhoosh("Proc_HorseSnort", 0.28f, 280f, 920f, 0.75f, 131));

            AddProcedural("drum", MakeDrum("Proc_WarDrum", 0.48f, 118f, 52f));
            AddProcedural("horn", MakeHorn("Proc_Horn", 0.88f, 146.8f, 220.0f));
            AddProcedural("boss_telegraph", MakeHorn("Proc_BossTelegraph", 0.56f, 110.0f, 103.8f));
            AddProcedural("boss_slam", MakeDrum("Proc_BossSlam", 0.60f, 96f, 36f));
            AddProcedural("victory", MakeFanfare("Proc_Victory", new[] { 293.66f, 369.99f, 440.0f, 587.33f }, 0.16f));
            AddProcedural("defeat", MakeFanfare("Proc_Defeat", new[] { 293.66f, 261.63f, 220.0f, 174.61f }, 0.24f));

            // Tactile Three Kingdoms wood/jade/coin UI fallbacks
            AddProcedural("ui_click", MakeWoodTick("Proc_UiClick", 620f, 0.048f));
            AddProcedural("ui_tab", MakeWoodTick("Proc_UiTab", 780f, 0.055f));
            AddProcedural("ui_cancel", MakeWoodTick("Proc_UiCancel", 410f, 0.068f));
            AddProcedural("ui_coin", MakeClang("Proc_UiCoin", 0.22f, new[] { 2637f, 3520f, 5274f }, 0.68f));
            AddProcedural("ui_build", MakeImpact("Proc_UiBuild", 0.16f, 140f, 820f, 0.75f, 149, 0.2f));
            AddProcedural("ui_recruit", MakeDrum("Proc_UiRecruit", 0.24f, 150f, 78f));
            AddProcedural("ui_equip", MakeWhoosh("Proc_UiEquip", 0.14f, 420f, 1350f, 0.62f, 157));
            AddProcedural("ui_festival", MakeFanfare("Proc_UiFestival", new[] { 587.33f, 659.25f, 880.0f }, 0.09f));
            AddProcedural("ui_march", MakeDrum("Proc_UiMarch", 0.20f, 132f, 68f));
            AddProcedural("ui_toast", MakeClang("Proc_UiToast", 0.30f, new[] { 880f, 1318.5f }, 0.56f));
        }

        private static AudioClip MakeClip(string name, float[] data)
        {
            float peak = 0.001f;
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float norm = Mathf.Min(1f, 0.84f / peak); // -1.5 dBFS ceiling
            for (int i = 0; i < data.Length; i++) data[i] *= norm;
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeWoodTick(string name, float freq, float dur)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sec = i / (float)SampleRate;
                float t = i / (float)n;
                float env = Mathf.Exp(-t * 28f);
                d[i] = (Mathf.Sin(2f * Mathf.PI * freq * sec) * 0.72f + Mathf.Sin(2f * Mathf.PI * freq * 2.42f * sec) * 0.28f) * env;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeHoof(string name, bool gallop, int seed)
        {
            float dur = gallop ? 0.16f : 0.12f;
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            var rng = new System.Random(seed);
            float[] offsets = gallop ? new[] { 0f, 0.055f } : new[] { 0f };
            float lp = 0f;
            for (int k = 0; k < offsets.Length; k++)
            {
                int start = Mathf.RoundToInt(offsets[k] * SampleRate);
                int len = Mathf.Min(n - start, Mathf.RoundToInt(0.085f * SampleRate));
                float fBase = (gallop ? 210f : 175f) + k * 42f;
                for (int i = 0; i < len; i++)
                {
                    float sec = i / (float)SampleRate;
                    float t = i / (float)len;
                    float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.18f * (white - lp);
                    float env = Mathf.Exp(-t * 24f);
                    float knock = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(fBase * 1.4f, fBase * 0.75f, t) * sec) * 0.65f;
                    d[start + i] += (knock + lp * 0.9f) * env * (k == 0 ? 1f : 0.72f);
                }
            }
            return MakeClip(name, d);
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

        private static AudioClip MakeImpact(string name, float dur, float bassHz, float ringHz, float gain, int seed, float subPunch)
        {
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            var rng = new System.Random(seed);
            float phase = 0f, subPhase = 0f, lp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float sec = i / (float)SampleRate;
                float t = i / (float)n;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                float envSnap = Mathf.Exp(-t * 42f);
                float envRing = Mathf.Exp(-t * 16f);
                float ring = (Mathf.Sin(2f * Mathf.PI * ringHz * sec) * 0.65f + Mathf.Sin(2f * Mathf.PI * (ringHz * 1.47f) * sec) * 0.35f) * envRing * 0.30f;
                float transient = white * envSnap * 0.62f + Mathf.Sin(2f * Mathf.PI * 3650f * sec) * envSnap * 0.26f;

                float envBody = Mathf.Exp(-t * 13f);
                float f = Mathf.Lerp(bassHz * 1.55f, bassHz * 0.52f, t);
                phase += (2f * Mathf.PI * f) / SampleRate;
                float thud = Mathf.Sin(phase) * envBody * 0.66f;
                lp += 0.14f * (white - lp);
                float bp = lp - prev * 0.78f;
                prev = lp;
                float crunch = bp * Mathf.Exp(-t * 20f) * 1.35f;

                float sub = 0f;
                if (subPunch > 0.01f)
                {
                    float fs = Mathf.Lerp(108f, 52f, 1f - Mathf.Exp(-t * 12f));
                    subPhase += (2f * Mathf.PI * fs) / SampleRate;
                    sub = Mathf.Sin(subPhase) * Mathf.Exp(-t * 9.5f) * subPunch * 0.78f;
                }

                float mix = (transient + ring + thud + crunch + sub) * gain;
                d[i] = (float)Math.Tanh(mix * 1.15f);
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
                d[i] = (s + click * 0.45f) * gain;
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
                d[i] = (Mathf.Sin(ph) + 0.25f * Mathf.Sin(ph * 1.58f)) * env;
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
                float attack = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.22f));
                float rel = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.60f) / 0.40f));
                float f = Mathf.Lerp(f0, f1, Mathf.Clamp01(t / 0.24f));
                ph += 2f * Mathf.PI * f / SampleRate;
                float brass = Mathf.Sin(ph) * 0.58f + Mathf.Sin(ph * 2f) * 0.28f + Mathf.Sin(ph * 3f) * 0.14f + Mathf.Sin(ph * 4f) * 0.06f;
                d[i] = brass * attack * rel;
            }
            return MakeClip(name, d);
        }

        private static AudioClip MakeFanfare(string name, float[] notes, float stepDur)
        {
            float dur = notes.Length * stepDur + 0.42f;
            int n = Mathf.CeilToInt(SampleRate * dur);
            var d = new float[n];
            for (int k = 0; k < notes.Length; k++)
            {
                int start = Mathf.FloorToInt(k * stepDur * SampleRate);
                int len = Mathf.FloorToInt((stepDur + 0.32f) * SampleRate);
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

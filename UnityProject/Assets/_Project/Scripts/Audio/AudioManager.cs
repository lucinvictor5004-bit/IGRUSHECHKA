using System;
using UnityEngine;

namespace ZaoLastCatch.Audio
{
    /// <summary>
    /// Zero-allocation audio manager for ZAO Last Catch (Unity 6 LTS).
    /// Features:
    /// - Preallocated 3D AudioSource pool (no runtime GameObject/GC allocations)
    /// - Master / SFX / Ambience / Voice volume channels persisted in PlayerPrefs
    /// - Pitch & volume randomization with sensible SfxLibrarySO defaults
    /// - Smooth equal-power crossfade between day and night swamp ambience loops
    /// - 3D looping sound handles (e.g., Veterok boat motor) and Transform follow support
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        private const string PrefKeyMaster = "ZAO_Audio_Master";
        private const string PrefKeySfx = "ZAO_Audio_SFX";
        private const string PrefKeyAmbience = "ZAO_Audio_Ambience";
        private const string PrefKeyVoice = "ZAO_Audio_Voice";

        public static AudioManager Instance { get; private set; }

        [Header("Library")]
        [SerializeField] private SfxLibrarySO sfxLibrary;

        [Header("3D SFX Pool")]
        [SerializeField, Min(4)] private int sfxPoolSize = 24;
        [SerializeField] private float defaultMinDistance = 1.5f;
        [SerializeField] private float defaultMaxDistance = 42f;
        [SerializeField] private float defaultDopplerLevel = 0.25f;

        [Header("Ambience")]
        [SerializeField] private bool playDayAmbienceOnStart = true;
        [SerializeField, Min(0.05f)] private float defaultAmbienceFadeDuration = 2.5f;

        [Header("Lifecycle")]
        [SerializeField] private bool dontDestroyOnLoad = true;

        public event Action OnVolumeSettingsChanged;

        public SfxLibrarySO Library => sfxLibrary;

        public float MasterVolume { get; private set; } = 1.0f;
        public float SfxVolume { get; private set; } = 0.85f;
        public float AmbienceVolume { get; private set; } = 0.70f;
        public float VoiceVolume { get; private set; } = 1.0f;

        public float EffectiveSfxVolume => MasterVolume * SfxVolume;
        public float EffectiveAmbienceVolume => MasterVolume * AmbienceVolume;
        public float EffectiveVoiceVolume => MasterVolume * VoiceVolume;

        // Zero-allocation 3D SFX pool
        private AudioSource[] _sfxPool;
        private Transform[] _sfxPoolTransforms;
        private Transform[] _sfxFollowTargets;
        private float[] _sfxBaseVolumes;
        private bool[] _sfxIsLooping;
        private int _poolCursor;

        // Dual-deck seamless ambience crossfader (A = Day/Active, B = Night/Incoming)
        private AudioSource _ambienceA;
        private AudioSource _ambienceB;
        private bool _usingDeckA = true;
        private float _ambienceFadeElapsed;
        private float _ambienceFadeDuration;
        private bool _isCrossfading;
        private float _ambienceMasterMultiplier = 1f;
        private bool _isStoppingAmbience;
        private AmbienceId _currentAmbienceId = AmbienceId.SwampDay;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (dontDestroyOnLoad && transform.parent == null)
            {
                DontDestroyOnLoad(gameObject);
            }

            LoadVolumeSettings();
            InitializeSfxPool();
            InitializeAmbienceDecks();
        }

        private void Start()
        {
            if (playDayAmbienceOnStart && sfxLibrary != null && sfxLibrary.SwampDayLoop != null)
            {
                PlayAmbience(AmbienceId.SwampDay, 0.5f);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Update()
        {
            UpdateAmbienceCrossfade();
        }

        private void LateUpdate()
        {
            // Keep attached 3D sources synced to their moving targets without allocations
            for (int i = 0; i < _sfxPool.Length; i++)
            {
                Transform target = _sfxFollowTargets[i];
                if (target == null) continue;

                if (!_sfxPool[i].isPlaying)
                {
                    _sfxFollowTargets[i] = null;
                    _sfxIsLooping[i] = false;
                    continue;
                }

                _sfxPoolTransforms[i].position = target.position;
            }
        }

        // =====================================================================
        // INITIALIZATION
        // =====================================================================

        private void InitializeSfxPool()
        {
            int count = Mathf.Max(4, sfxPoolSize);
            _sfxPool = new AudioSource[count];
            _sfxPoolTransforms = new Transform[count];
            _sfxFollowTargets = new Transform[count];
            _sfxBaseVolumes = new float[count];
            _sfxIsLooping = new bool[count];

            for (int i = 0; i < count; i++)
            {
                GameObject go = new GameObject($"SFX_Pool_{i:D2}");
                go.transform.SetParent(transform, false);

                AudioSource src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = defaultMinDistance;
                src.maxDistance = defaultMaxDistance;
                src.dopplerLevel = defaultDopplerLevel;

                _sfxPool[i] = src;
                _sfxPoolTransforms[i] = go.transform;
            }
        }

        private void InitializeAmbienceDecks()
        {
            _ambienceA = CreateAmbienceSource("Ambience_Deck_A");
            _ambienceB = CreateAmbienceSource("Ambience_Deck_B");
        }

        private AudioSource CreateAmbienceSource(string sourceName)
        {
            GameObject go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);

            AudioSource src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 0f;
            src.priority = 64;
            return src;
        }

        // =====================================================================
        // VOLUME CHANNELS & PLAYERPREFS PERSISTENCE
        // =====================================================================

        public void SetMasterVolume(float volume, bool save = true)
        {
            MasterVolume = Mathf.Clamp01(volume);
            ApplyAllVolumes();
            if (save) SaveVolumeSettings();
        }

        public void SetSfxVolume(float volume, bool save = true)
        {
            SfxVolume = Mathf.Clamp01(volume);
            ApplyAllVolumes();
            if (save) SaveVolumeSettings();
        }

        public void SetAmbienceVolume(float volume, bool save = true)
        {
            AmbienceVolume = Mathf.Clamp01(volume);
            ApplyAllVolumes();
            if (save) SaveVolumeSettings();
        }

        public void SetVoiceVolume(float volume, bool save = true)
        {
            VoiceVolume = Mathf.Clamp01(volume);
            OnVolumeSettingsChanged?.Invoke();
            if (save) SaveVolumeSettings();
        }

        public void LoadVolumeSettings()
        {
            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefKeyMaster, 1.0f));
            SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefKeySfx, 0.85f));
            AmbienceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefKeyAmbience, 0.70f));
            VoiceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefKeyVoice, 1.0f));
        }

        public void SaveVolumeSettings()
        {
            PlayerPrefs.SetFloat(PrefKeyMaster, MasterVolume);
            PlayerPrefs.SetFloat(PrefKeySfx, SfxVolume);
            PlayerPrefs.SetFloat(PrefKeyAmbience, AmbienceVolume);
            PlayerPrefs.SetFloat(PrefKeyVoice, VoiceVolume);
            PlayerPrefs.Save();
        }

        private void ApplyAllVolumes()
        {
            float effSfx = EffectiveSfxVolume;
            if (_sfxPool != null)
            {
                for (int i = 0; i < _sfxPool.Length; i++)
                {
                    if (_sfxPool[i].isPlaying)
                    {
                        _sfxPool[i].volume = _sfxBaseVolumes[i] * effSfx;
                    }
                }
            }

            if (!_isCrossfading && !_isStoppingAmbience)
            {
                AudioSource active = _usingDeckA ? _ambienceA : _ambienceB;
                if (active != null && active.isPlaying)
                {
                    active.volume = EffectiveAmbienceVolume * _ambienceMasterMultiplier;
                }
            }

            OnVolumeSettingsChanged?.Invoke();
        }

        // =====================================================================
        // 3D & 2D ONE-SHOT SFX PLAYBACK (ZERO ALLOCATION)
        // =====================================================================

        /// <summary>
        /// Plays a 3D SFX from the library at worldPosition with optional pitch/volume jitter.
        /// </summary>
        public int PlaySfx(
            SfxId id,
            Vector3 worldPosition,
            float volumeScale = 1f,
            float pitchMin = -1f,
            float pitchMax = -1f,
            float volumeJitter = 0.05f,
            float maxDistance = -1f)
        {
            if (sfxLibrary == null) return -1;
            AudioClip clip = sfxLibrary.GetSfxClip(id);
            if (clip == null) return -1;

            float baseVol = sfxLibrary.GetDefaultVolume(id) * volumeScale;
            if (pitchMin < 0f || pitchMax < 0f)
            {
                float variance = sfxLibrary.GetDefaultPitchVariance(id);
                pitchMin = 1f - variance;
                pitchMax = 1f + variance;
            }

            return PlayClipInternal(clip, worldPosition, null, baseVol, pitchMin, pitchMax, volumeJitter, 1f, false, maxDistance);
        }

        /// <summary>
        /// Plays a 3D SFX attached to a moving Transform (e.g., player, fish, rod tip).
        /// </summary>
        public int PlaySfxAttached(
            SfxId id,
            Transform followTarget,
            float volumeScale = 1f,
            float pitchMin = -1f,
            float pitchMax = -1f,
            float volumeJitter = 0.05f,
            float maxDistance = -1f)
        {
            if (sfxLibrary == null || followTarget == null) return -1;
            AudioClip clip = sfxLibrary.GetSfxClip(id);
            if (clip == null) return -1;

            float baseVol = sfxLibrary.GetDefaultVolume(id) * volumeScale;
            if (pitchMin < 0f || pitchMax < 0f)
            {
                float variance = sfxLibrary.GetDefaultPitchVariance(id);
                pitchMin = 1f - variance;
                pitchMax = 1f + variance;
            }

            return PlayClipInternal(clip, followTarget.position, followTarget, baseVol, pitchMin, pitchMax, volumeJitter, 1f, false, maxDistance);
        }

        /// <summary>
        /// Plays a 2D non-spatial SFX (UI click, catch fanfare, global shift siren).
        /// </summary>
        public int PlaySfx2D(
            SfxId id,
            float volumeScale = 1f,
            float pitchMin = -1f,
            float pitchMax = -1f,
            float volumeJitter = 0.03f)
        {
            if (sfxLibrary == null) return -1;
            AudioClip clip = sfxLibrary.GetSfxClip(id);
            if (clip == null) return -1;

            float baseVol = sfxLibrary.GetDefaultVolume(id) * volumeScale;
            if (pitchMin < 0f || pitchMax < 0f)
            {
                float variance = sfxLibrary.GetDefaultPitchVariance(id);
                pitchMin = 1f - variance;
                pitchMax = 1f + variance;
            }

            return PlayClipInternal(clip, Vector3.zero, null, baseVol, pitchMin, pitchMax, volumeJitter, 0f, false, defaultMaxDistance);
        }

        /// <summary>
        /// Plays an arbitrary AudioClip at a 3D world position using the preallocated pool.
        /// </summary>
        public int PlayClipAtPoint(
            AudioClip clip,
            Vector3 worldPosition,
            float volume = 1f,
            float pitchMin = 0.95f,
            float pitchMax = 1.05f,
            float volumeJitter = 0.05f,
            float spatialBlend = 1f,
            float maxDistance = -1f)
        {
            if (clip == null) return -1;
            return PlayClipInternal(clip, worldPosition, null, volume, pitchMin, pitchMax, volumeJitter, spatialBlend, false, maxDistance);
        }

        // =====================================================================
        // 3D LOOPING SFX (E.G., VETEROK BOAT MOTOR)
        // =====================================================================

        /// <summary>
        /// Starts a looping 3D SFX from the pool and returns a handle to update or stop it.
        /// </summary>
        public int PlayLoop3D(SfxId id, Transform followTarget, float volumeScale = 1f, float pitch = 1f, float maxDistance = 55f)
        {
            if (sfxLibrary == null) return -1;
            AudioClip clip = sfxLibrary.GetSfxClip(id);
            if (clip == null) return -1;

            Vector3 pos = followTarget != null ? followTarget.position : Vector3.zero;
            float baseVol = sfxLibrary.GetDefaultVolume(id) * volumeScale;
            return PlayClipInternal(clip, pos, followTarget, baseVol, pitch, pitch, 0f, 1f, true, maxDistance);
        }

        /// <summary>
        /// Dynamically modulates pitch & volume of a playing loop handle (e.g., boat throttle RPM).
        /// </summary>
        public void UpdateLoop(int handle, float volumeScale, float pitch)
        {
            if (!IsValidHandle(handle)) return;
            AudioSource src = _sfxPool[handle];
            if (!src.isPlaying) return;

            _sfxBaseVolumes[handle] = Mathf.Clamp01(volumeScale);
            src.volume = _sfxBaseVolumes[handle] * EffectiveSfxVolume;
            src.pitch = Mathf.Clamp(pitch, 0.25f, 3.0f);
        }

        /// <summary>
        /// Stops a pooled sound or loop by handle.
        /// </summary>
        public void StopSfx(int handle)
        {
            if (!IsValidHandle(handle)) return;
            _sfxPool[handle].Stop();
            _sfxPool[handle].loop = false;
            _sfxFollowTargets[handle] = null;
            _sfxIsLooping[handle] = false;
        }

        private bool IsValidHandle(int handle)
        {
            return _sfxPool != null && handle >= 0 && handle < _sfxPool.Length;
        }

        private int PlayClipInternal(
            AudioClip clip,
            Vector3 position,
            Transform followTarget,
            float baseVolume,
            float pitchMin,
            float pitchMax,
            float volumeJitter,
            float spatialBlend,
            bool loop,
            float maxDistance)
        {
            int idx = AcquirePoolSlot();
            if (idx < 0) return -1;

            AudioSource src = _sfxPool[idx];
            _sfxPoolTransforms[idx].position = position;
            _sfxFollowTargets[idx] = followTarget;
            _sfxIsLooping[idx] = loop;

            float jitteredVol = baseVolume;
            if (volumeJitter > 0f)
            {
                jitteredVol *= UnityEngine.Random.Range(1f - volumeJitter, 1f + volumeJitter);
            }
            jitteredVol = Mathf.Clamp01(jitteredVol);
            _sfxBaseVolumes[idx] = jitteredVol;

            src.clip = clip;
            src.loop = loop;
            src.spatialBlend = spatialBlend;
            src.minDistance = defaultMinDistance;
            src.maxDistance = maxDistance > 0f ? maxDistance : defaultMaxDistance;
            src.pitch = Mathf.Approximately(pitchMin, pitchMax)
                ? pitchMin
                : UnityEngine.Random.Range(pitchMin, pitchMax);
            src.volume = jitteredVol * EffectiveSfxVolume;
            src.Play();

            return idx;
        }

        private int AcquirePoolSlot()
        {
            int len = _sfxPool.Length;
            // Pass 1: find an idle AudioSource
            for (int i = 0; i < len; i++)
            {
                int idx = (_poolCursor + i) % len;
                if (!_sfxPool[idx].isPlaying)
                {
                    _poolCursor = (idx + 1) % len;
                    return idx;
                }
            }

            // Pass 2: steal oldest non-looping AudioSource so loops (like boat motor) are protected
            for (int i = 0; i < len; i++)
            {
                int idx = (_poolCursor + i) % len;
                if (!_sfxIsLooping[idx])
                {
                    _poolCursor = (idx + 1) % len;
                    return idx;
                }
            }

            // Fallback: steal current cursor
            int fallback = _poolCursor;
            _poolCursor = (_poolCursor + 1) % len;
            return fallback;
        }

        // =====================================================================
        // DAY / NIGHT AMBIENCE EQUAL-POWER CROSSFADE
        // =====================================================================

        /// <summary>
        /// Smoothly crossfades to the requested day or night ambience loop.
        /// </summary>
        public void PlayAmbience(AmbienceId id, float fadeDuration = -1f)
        {
            if (sfxLibrary == null) return;
            AudioClip nextClip = sfxLibrary.GetAmbienceClip(id);
            if (nextClip == null) return;

            AudioSource currentActive = _usingDeckA ? _ambienceA : _ambienceB;
            if (currentActive.isPlaying && currentActive.clip == nextClip && !_isStoppingAmbience)
            {
                return;
            }

            _currentAmbienceId = id;
            _isStoppingAmbience = false;
            _ambienceMasterMultiplier = 1f;

            AudioSource incoming = _usingDeckA ? _ambienceB : _ambienceA;
            incoming.clip = nextClip;
            incoming.volume = 0f;
            incoming.Play();

            _usingDeckA = !_usingDeckA;
            _ambienceFadeElapsed = 0f;
            _ambienceFadeDuration = Mathf.Max(0.05f, fadeDuration > 0f ? fadeDuration : defaultAmbienceFadeDuration);
            _isCrossfading = true;
        }

        /// <summary>
        /// Convenience helper for DayNightAtmosphereController: switches between Day and Night ambience.
        /// </summary>
        public void SetNightAmbience(bool isNight, float fadeDuration = -1f)
        {
            PlayAmbience(isNight ? AmbienceId.SwampNight : AmbienceId.SwampDay, fadeDuration);
        }

        /// <summary>
        /// Smoothly fades out active ambience.
        /// </summary>
        public void StopAmbience(float fadeDuration = 1.5f)
        {
            _isCrossfading = false;
            _isStoppingAmbience = true;
            _ambienceFadeElapsed = 0f;
            _ambienceFadeDuration = Mathf.Max(0.05f, fadeDuration);
        }

        private void UpdateAmbienceCrossfade()
        {
            if (_isCrossfading)
            {
                _ambienceFadeElapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_ambienceFadeElapsed / _ambienceFadeDuration);
                float angle = t * Mathf.PI * 0.5f;
                float targetVol = EffectiveAmbienceVolume * _ambienceMasterMultiplier;

                AudioSource incoming = _usingDeckA ? _ambienceA : _ambienceB;
                AudioSource outgoing = _usingDeckA ? _ambienceB : _ambienceA;

                incoming.volume = Mathf.Sin(angle) * targetVol;
                if (outgoing.isPlaying)
                {
                    outgoing.volume = Mathf.Cos(angle) * targetVol;
                }

                if (t >= 1f)
                {
                    _isCrossfading = false;
                    incoming.volume = targetVol;
                    if (outgoing.isPlaying)
                    {
                        outgoing.Stop();
                        outgoing.volume = 0f;
                    }
                }
            }
            else if (_isStoppingAmbience)
            {
                _ambienceFadeElapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_ambienceFadeElapsed / _ambienceFadeDuration);
                float mult = 1f - t;
                float targetVol = EffectiveAmbienceVolume * mult;

                if (_ambienceA.isPlaying) _ambienceA.volume = targetVol;
                if (_ambienceB.isPlaying) _ambienceB.volume = targetVol;

                if (t >= 1f)
                {
                    _isStoppingAmbience = false;
                    _ambienceA.Stop();
                    _ambienceB.Stop();
                }
            }
        }
    }
}

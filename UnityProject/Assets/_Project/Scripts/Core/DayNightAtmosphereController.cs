using System;
using UnityEngine;
using UnityEngine.Rendering;
using ZaoLastCatch.Boat;

namespace ZaoLastCatch.Core
{
    public enum ShiftPhase
    {
        Day = 0,
        Dusk = 1,
        NightAvral = 2
    }

    /// <summary>
    /// Smoothly transitions shift atmosphere:
    /// Day (0-6 min) -> Dusk (6-10 min) -> Night / Avral (10-13 min).
    /// Controls Directional Light (Sun/Moon), Trilight Ambient, ExponentialSquared Fog,
    /// and synchronizes StormIntensity with WaveHeightProvider and water shaders.
    /// Palette strictly follows Docs/STYLEGUIDE.md.
    /// </summary>
    public class DayNightAtmosphereController : MonoBehaviour
    {
        [Serializable]
        public struct AtmospherePreset
        {
            public Color lightColor;
            public float lightIntensity;
            public Vector3 lightEulerAngles;

            public Color ambientSkyColor;
            public Color ambientEquatorColor;
            public Color ambientGroundColor;

            public Color fogColor;
            public float fogDensity;

            [Range(0f, 1f)]
            public float stormIntensity;
        }

        private static readonly int GlobalStormIntensityId = Shader.PropertyToID("_ZaoStormIntensity");

        [Header("Scene References")]
        [SerializeField] private Light directionalLight;
        [SerializeField] private WaveHeightProvider waveHeightProvider;

        [Header("Shift Timeline (Seconds)")]
        [Tooltip("End of Day phase (default: 6 min = 360s).")]
        [SerializeField] private float dayEndSeconds = 360f;

        [Tooltip("End of Dusk phase (default: 10 min = 600s).")]
        [SerializeField] private float duskEndSeconds = 600f;

        [Tooltip("Total shift duration including Night/Avral (default: 13 min = 780s).")]
        [SerializeField] private float shiftDurationSeconds = 780f;

        [Header("Playback")]
        [SerializeField] private bool autoAdvanceTime = true;
        [SerializeField] private float timeScale = 1f;
        [SerializeField] private float elapsedSeconds = 0f;

        [Header("Atmosphere Presets (Docs/STYLEGUIDE.md Palette)")]
        [SerializeField] private AtmospherePreset dayPreset = new AtmospherePreset
        {
            lightColor = new Color(1.000f, 0.945f, 0.816f, 1f),        // #FFF1D0
            lightIntensity = 1.35f,
            lightEulerAngles = new Vector3(48f, 35f, 0f),
            ambientSkyColor = new Color(0.420f, 0.573f, 0.690f, 1f),   // #6B92B0
            ambientEquatorColor = new Color(0.784f, 0.839f, 0.835f, 1f), // #C8D6D5
            ambientGroundColor = new Color(0.290f, 0.365f, 0.451f, 1f), // #4A5D73
            fogColor = new Color(0.784f, 0.839f, 0.835f, 1f),          // #C8D6D5
            fogDensity = 0.0045f,
            stormIntensity = 0.15f
        };

        [SerializeField] private AtmospherePreset duskPreset = new AtmospherePreset
        {
            lightColor = new Color(1.000f, 0.620f, 0.392f, 1f),        // #FF9E64
            lightIntensity = 0.95f,
            lightEulerAngles = new Vector3(14f, 115f, 0f),
            ambientSkyColor = new Color(0.239f, 0.231f, 0.420f, 1f),   // #3D3B6B
            ambientEquatorColor = new Color(0.788f, 0.431f, 0.357f, 1f), // #C96E5B
            ambientGroundColor = new Color(0.165f, 0.141f, 0.259f, 1f), // #2A2442
            fogColor = new Color(0.788f, 0.431f, 0.357f, 1f),          // #C96E5B
            fogDensity = 0.0115f,
            stormIntensity = 0.45f
        };

        [SerializeField] private AtmospherePreset nightAvralPreset = new AtmospherePreset
        {
            lightColor = new Color(0.431f, 0.584f, 0.710f, 1f),        // #6E95B5
            lightIntensity = 0.42f,
            lightEulerAngles = new Vector3(28f, 210f, 0f),
            ambientSkyColor = new Color(0.055f, 0.078f, 0.141f, 1f),   // #0E1424
            ambientEquatorColor = new Color(0.106f, 0.169f, 0.220f, 1f), // #1B2B38
            ambientGroundColor = new Color(0.035f, 0.051f, 0.086f, 1f), // #090D16
            fogColor = new Color(0.106f, 0.169f, 0.220f, 1f),          // #1B2B38
            fogDensity = 0.026f,
            stormIntensity = 0.95f
        };

        private ShiftPhase _currentPhase = ShiftPhase.Day;
        private float? _stormOverride;

        public event Action<ShiftPhase> OnPhaseChanged;

        public ShiftPhase CurrentPhase => _currentPhase;
        public float ElapsedSeconds => elapsedSeconds;
        public float ShiftDurationSeconds => shiftDurationSeconds;
        public float NormalizedTime => shiftDurationSeconds > 0f ? Mathf.Clamp01(elapsedSeconds / shiftDurationSeconds) : 0f;
        public float CurrentStormIntensity { get; private set; }

        private void Awake()
        {
            if (waveHeightProvider == null)
            {
                waveHeightProvider = WaveHeightProvider.Instance;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;

            ApplyAtmosphere(elapsedSeconds, notifyPhaseChange: false);
        }

        private void Update()
        {
            if (autoAdvanceTime)
            {
                elapsedSeconds = Mathf.Min(elapsedSeconds + Time.deltaTime * timeScale, shiftDurationSeconds);
            }

            ApplyAtmosphere(elapsedSeconds, notifyPhaseChange: true);
        }

        private void OnValidate()
        {
            dayEndSeconds = Mathf.Max(1f, dayEndSeconds);
            duskEndSeconds = Mathf.Max(dayEndSeconds + 1f, duskEndSeconds);
            shiftDurationSeconds = Mathf.Max(duskEndSeconds + 1f, shiftDurationSeconds);
            elapsedSeconds = Mathf.Clamp(elapsedSeconds, 0f, shiftDurationSeconds);

            if (isActiveAndEnabled)
            {
                ApplyAtmosphere(elapsedSeconds, notifyPhaseChange: false);
            }
        }

        /// <summary>
        /// Sets the current shift time in seconds (e.g. from Host network sync).
        /// </summary>
        public void SetElapsedShiftTime(float seconds)
        {
            elapsedSeconds = Mathf.Clamp(seconds, 0f, shiftDurationSeconds);
            ApplyAtmosphere(elapsedSeconds, notifyPhaseChange: true);
        }

        /// <summary>
        /// Overrides automatic storm intensity (pass null to return to timeline-driven storm curve).
        /// </summary>
        public void SetStormIntensityOverride(float? overrideValue)
        {
            _stormOverride = overrideValue.HasValue ? Mathf.Clamp01(overrideValue.Value) : null;
            ApplyAtmosphere(elapsedSeconds, notifyPhaseChange: false);
        }

        private void ApplyAtmosphere(float seconds, bool notifyPhaseChange)
        {
            ShiftPhase newPhase = EvaluatePhase(seconds);
            if (newPhase != _currentPhase)
            {
                _currentPhase = newPhase;
                if (notifyPhaseChange)
                {
                    OnPhaseChanged?.Invoke(_currentPhase);
                }
            }

            // Smooth interpolation across the 3 phases:
            // 0 .. dayEnd -> Day gradually warming toward Dusk in the last 35% of Day
            // dayEnd .. duskEnd -> Dusk transitioning smoothly into Night/Avral
            // duskEnd .. shiftDuration -> Night/Avral intensifying storm & fog
            AtmospherePreset a;
            AtmospherePreset b;
            float t;

            if (seconds < dayEndSeconds)
            {
                float dayProgress = seconds / Mathf.Max(dayEndSeconds, 0.001f);
                // Hold crisp daytime for first 60%, then smoothly ease into Dusk
                t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 1.0f, dayProgress));
                a = dayPreset;
                b = duskPreset;
            }
            else if (seconds < duskEndSeconds)
            {
                float duskProgress = (seconds - dayEndSeconds) / Mathf.Max(duskEndSeconds - dayEndSeconds, 0.001f);
                t = Mathf.SmoothStep(0f, 1f, duskProgress);
                a = duskPreset;
                b = nightAvralPreset;
            }
            else
            {
                // Night / Avral: deepen fog and storm ramp to peak tension
                float nightProgress = (seconds - duskEndSeconds) / Mathf.Max(shiftDurationSeconds - duskEndSeconds, 0.001f);
                t = Mathf.SmoothStep(0f, 1f, nightProgress);
                a = nightAvralPreset;
                b = nightAvralPreset;
                b.fogDensity = nightAvralPreset.fogDensity * 1.25f;
                b.stormIntensity = 1.0f;
            }

            if (directionalLight != null)
            {
                directionalLight.color = Color.Lerp(a.lightColor, b.lightColor, t);
                directionalLight.intensity = Mathf.Lerp(a.lightIntensity, b.lightIntensity, t);
                Quaternion rotA = Quaternion.Euler(a.lightEulerAngles);
                Quaternion rotB = Quaternion.Euler(b.lightEulerAngles);
                directionalLight.transform.rotation = Quaternion.Slerp(rotA, rotB, t);
            }

            RenderSettings.ambientSkyColor = Color.Lerp(a.ambientSkyColor, b.ambientSkyColor, t);
            RenderSettings.ambientEquatorColor = Color.Lerp(a.ambientEquatorColor, b.ambientEquatorColor, t);
            RenderSettings.ambientGroundColor = Color.Lerp(a.ambientGroundColor, b.ambientGroundColor, t);

            RenderSettings.fogColor = Color.Lerp(a.fogColor, b.fogColor, t);
            RenderSettings.fogDensity = Mathf.Lerp(a.fogDensity, b.fogDensity, t);

            float storm = _stormOverride ?? Mathf.Lerp(a.stormIntensity, b.stormIntensity, t);
            CurrentStormIntensity = Mathf.Clamp01(storm);

            if (waveHeightProvider != null)
            {
                waveHeightProvider.StormIntensity = CurrentStormIntensity;
            }
            else
            {
                Shader.SetGlobalFloat(GlobalStormIntensityId, CurrentStormIntensity);
            }
        }

        private ShiftPhase EvaluatePhase(float seconds)
        {
            if (seconds < dayEndSeconds)
            {
                return ShiftPhase.Day;
            }

            if (seconds < duskEndSeconds)
            {
                return ShiftPhase.Dusk;
            }

            return ShiftPhase.NightAvral;
        }
    }
}

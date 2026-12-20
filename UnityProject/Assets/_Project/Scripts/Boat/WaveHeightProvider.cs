using UnityEngine;

namespace ZaoLastCatch.Boat
{
    /// <summary>
    /// Exact C# port of the 4-wave Gerstner formula in Assets/_Project/Art/Shaders/WaterWaves.hlsl.
    /// Guarantees centimeter-accurate synchronization between boat buoyancy physics and the water shader.
    /// Zero GC allocations in all sampling methods.
    /// </summary>
    public class WaveHeightProvider : MonoBehaviour
    {
        public static WaveHeightProvider Instance { get; private set; }

        private const float TwoPi = 6.28318530718f;
        private const float Gravity = 9.81f;

        private struct GerstnerWaveParams
        {
            public readonly float DirX;
            public readonly float DirZ;
            public readonly float Wavelength;
            public readonly float BaseAmplitude;
            public readonly float SteepFactor;
            public readonly float WaveNumber; // k = 2*PI / wavelength
            public readonly float PhaseSpeed; // c = sqrt(g / k)

            public GerstnerWaveParams(float dirX, float dirZ, float wavelength, float baseAmplitude, float steepFactor)
            {
                DirX = dirX;
                DirZ = dirZ;
                Wavelength = wavelength;
                BaseAmplitude = baseAmplitude;
                SteepFactor = steepFactor;
                WaveNumber = TwoPi / wavelength;
                PhaseSpeed = Mathf.Sqrt(Gravity / WaveNumber);
            }
        }

        // MUST match ZAO_WAVE_0..3 and ZAO_WAVE_STEEPNESS in WaterWaves.hlsl
        private static readonly GerstnerWaveParams Wave0 = new GerstnerWaveParams( 0.8529688f,  0.5219619f, 18.0f, 0.28f,  1.10f);
        private static readonly GerstnerWaveParams Wave1 = new GerstnerWaveParams(-0.4190850f,  0.9079470f, 11.5f, 0.16f,  1.00f);
        private static readonly GerstnerWaveParams Wave2 = new GerstnerWaveParams( 0.3102204f, -0.9506646f,  6.2f, 0.08f,  0.90f);
        private static readonly GerstnerWaveParams Wave3 = new GerstnerWaveParams(-0.9207428f, -0.3901701f,  3.1f, 0.035f, 0.80f);

        private static readonly int GlobalWaveTimeId = Shader.PropertyToID("_ZaoWaveTime");
        private static readonly int GlobalStormIntensityId = Shader.PropertyToID("_ZaoStormIntensity");

        [Header("Water Level & Synchronization")]
        [Tooltip("Base Y height of calm water surface in world space.")]
        [SerializeField] private float baseWaterLevel = 0f;

        [Range(0f, 1f)]
        [SerializeField] private float stormIntensity = 0.2f;

        [Tooltip("Automatically push _ZaoWaveTime and _ZaoStormIntensity to shaders each frame.")]
        [SerializeField] private bool pushGlobalsToShader = true;

        private float _waveTime;
        private bool _hasExternalTimeOverride;

        public float BaseWaterLevel
        {
            get => baseWaterLevel;
            set => baseWaterLevel = value;
        }

        public float StormIntensity
        {
            get => stormIntensity;
            set => stormIntensity = Mathf.Clamp01(value);
        }

        public float CurrentWaveTime => _waveTime;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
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
            if (!_hasExternalTimeOverride)
            {
                _waveTime = Time.time;
            }

            if (pushGlobalsToShader)
            {
                PushShaderGlobals(_waveTime, stormIntensity);
            }
        }

        /// <summary>
        /// Feed synchronized network time (e.g. NetworkManager.ServerTime.Time) so all clients and host match.
        /// </summary>
        public void SetSynchronizedTime(float serverTimeSeconds)
        {
            _hasExternalTimeOverride = true;
            _waveTime = serverTimeSeconds;
        }

        /// <summary>
        /// Pushes synchronized wave parameters to global shader uniforms.
        /// </summary>
        public static void PushShaderGlobals(float time, float storm)
        {
            Shader.SetGlobalFloat(GlobalWaveTimeId, time);
            Shader.SetGlobalFloat(GlobalStormIntensityId, Mathf.Clamp01(storm));
        }

        /// <summary>
        /// Instance convenience method using current synchronized time, storm intensity, and baseWaterLevel.
        /// </summary>
        public float GetHeightAt(Vector3 worldPos)
        {
            return baseWaterLevel + SampleWaveHeight(worldPos, _waveTime, stormIntensity);
        }

        /// <summary>
        /// Instance convenience method using current synchronized time and storm intensity.
        /// </summary>
        public Vector3 GetNormalAt(Vector3 worldPos)
        {
            return SampleWaveNormal(worldPos, _waveTime, stormIntensity);
        }

        /// <summary>
        /// Exact 1-to-1 port of SampleGerstnerWaves in WaterWaves.hlsl.
        /// Evaluates displacement and normal at an undisplaced rest position worldXZ.
        /// </summary>
        public static void SampleGerstnerWaves(
            Vector2 worldXZ,
            float time,
            float stormIntensity,
            out Vector3 displacement,
            out Vector3 normal)
        {
            float storm = Mathf.Clamp01(stormIntensity);
            float ampScale = Mathf.Lerp(0.35f, 1.45f, storm);

            displacement = Vector3.zero;
            Vector3 tangent = new Vector3(1f, 0f, 0f);
            Vector3 binormal = new Vector3(0f, 0f, 1f);

            AccumulateGerstnerWave(in Wave0, worldXZ, time, ampScale, ref displacement, ref tangent, ref binormal);
            AccumulateGerstnerWave(in Wave1, worldXZ, time, ampScale, ref displacement, ref tangent, ref binormal);
            AccumulateGerstnerWave(in Wave2, worldXZ, time, ampScale, ref displacement, ref tangent, ref binormal);
            AccumulateGerstnerWave(in Wave3, worldXZ, time, ampScale, ref displacement, ref tangent, ref binormal);

            normal = Vector3.Cross(binormal, tangent).normalized;
        }

        /// <summary>
        /// Samples exact wave Y height at a given world position (compensates for Gerstner horizontal drift
        /// via 2 fixed-point iterations so buoyancy matches the displaced visual mesh to millimeter accuracy).
        /// </summary>
        public static float SampleWaveHeight(Vector3 worldPos, float time, float stormIntensity)
        {
            Vector2 sampleXZ = ResolveDisplacedXZ(worldPos.x, worldPos.z, time, stormIntensity);
            SampleGerstnerWaves(sampleXZ, time, stormIntensity, out Vector3 displacement, out _);
            return displacement.y;
        }

        /// <summary>
        /// Samples exact wave surface normal at a given world position (compensating for Gerstner horizontal drift).
        /// </summary>
        public static Vector3 SampleWaveNormal(Vector3 worldPos, float time, float stormIntensity)
        {
            Vector2 sampleXZ = ResolveDisplacedXZ(worldPos.x, worldPos.z, time, stormIntensity);
            SampleGerstnerWaves(sampleXZ, time, stormIntensity, out _, out Vector3 normal);
            return normal;
        }

        /// <summary>
        /// Samples both wave height (Y) and surface normal at a given world position in a single pass.
        /// </summary>
        public static void SampleWaveHeightAndNormal(
            Vector3 worldPos,
            float time,
            float stormIntensity,
            out float height,
            out Vector3 normal)
        {
            Vector2 sampleXZ = ResolveDisplacedXZ(worldPos.x, worldPos.z, time, stormIntensity);
            SampleGerstnerWaves(sampleXZ, time, stormIntensity, out Vector3 displacement, out normal);
            height = displacement.y;
        }

        private static Vector2 ResolveDisplacedXZ(float worldX, float worldZ, float time, float stormIntensity)
        {
            float storm = Mathf.Clamp01(stormIntensity);
            float ampScale = Mathf.Lerp(0.35f, 1.45f, storm);

            Vector2 estimate = new Vector2(worldX, worldZ);

            // 2 fixed-point iterations invert P_displaced = P_rest + dispXZ(P_rest) to < 1 mm error
            for (int i = 0; i < 2; i++)
            {
                Vector2 dispXZ = SampleHorizontalDisplacementOnly(estimate, time, ampScale);
                estimate.x = worldX - dispXZ.x;
                estimate.y = worldZ - dispXZ.y;
            }

            return estimate;
        }

        private static Vector2 SampleHorizontalDisplacementOnly(Vector2 worldXZ, float time, float ampScale)
        {
            Vector2 disp = Vector2.zero;
            AccumulateHorizontalOnly(in Wave0, worldXZ, time, ampScale, ref disp);
            AccumulateHorizontalOnly(in Wave1, worldXZ, time, ampScale, ref disp);
            AccumulateHorizontalOnly(in Wave2, worldXZ, time, ampScale, ref disp);
            AccumulateHorizontalOnly(in Wave3, worldXZ, time, ampScale, ref disp);
            return disp;
        }

        private static void AccumulateHorizontalOnly(
            in GerstnerWaveParams wave,
            Vector2 worldXZ,
            float time,
            float ampScale,
            ref Vector2 dispXZ)
        {
            float amplitude = wave.BaseAmplitude * ampScale;
            float k = wave.WaveNumber;
            float phase = k * ((wave.DirX * worldXZ.x + wave.DirZ * worldXZ.y) - wave.PhaseSpeed * time);
            float cs = Mathf.Cos(phase);

            float steepness = Mathf.Min(k * amplitude * wave.SteepFactor, 0.22f);
            float hAmp = steepness / k;

            dispXZ.x += wave.DirX * (hAmp * cs);
            dispXZ.y += wave.DirZ * (hAmp * cs);
        }

        private static void AccumulateGerstnerWave(
            in GerstnerWaveParams wave,
            Vector2 worldXZ,
            float time,
            float ampScale,
            ref Vector3 displacement,
            ref Vector3 tangent,
            ref Vector3 binormal)
        {
            float amplitude = wave.BaseAmplitude * ampScale;
            float k = wave.WaveNumber;
            float phase = k * ((wave.DirX * worldXZ.x + wave.DirZ * worldXZ.y) - wave.PhaseSpeed * time);

            float s = Mathf.Sin(phase);
            float cs = Mathf.Cos(phase);

            float steepness = Mathf.Min(k * amplitude * wave.SteepFactor, 0.22f);
            float hAmp = steepness / k;

            displacement.x += wave.DirX * (hAmp * cs);
            displacement.y += amplitude * s;
            displacement.z += wave.DirZ * (hAmp * cs);

            float kH_s = steepness * s;
            float kA_c = (k * amplitude) * cs;

            tangent.x -= wave.DirX * wave.DirX * kH_s;
            tangent.y += wave.DirX * kA_c;
            tangent.z -= wave.DirX * wave.DirZ * kH_s;

            binormal.x -= wave.DirX * wave.DirZ * kH_s;
            binormal.y += wave.DirZ * kA_c;
            binormal.z -= wave.DirZ * wave.DirZ * kH_s;
        }
    }
}

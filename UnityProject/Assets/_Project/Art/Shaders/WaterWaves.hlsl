#ifndef ZAO_WATER_WAVES_INCLUDED
#define ZAO_WATER_WAVES_INCLUDED

// ============================================================================
// ЗАО ПОСЛЕДНИЙ УЛОВ — Deterministic 4-Wave Gerstner Ocean/Swamp Math
// MUST stay 1-to-1 synchronized with:
//   Assets/_Project/Scripts/Boat/WaveHeightProvider.cs
// ============================================================================

#define ZAO_TWO_PI 6.28318530718
#define ZAO_GRAVITY 9.81

// Wave parameters: (dirX, dirZ, wavelength, baseAmplitude)
// Directions are pre-normalized unit vectors to guarantee bitwise-close parity with C#.
static const float4 ZAO_WAVE_0 = float4( 0.8529688,  0.5219619, 18.0, 0.28);
static const float4 ZAO_WAVE_1 = float4(-0.4190850,  0.9079470, 11.5, 0.16);
static const float4 ZAO_WAVE_2 = float4( 0.3102204, -0.9506646,  6.2, 0.08);
static const float4 ZAO_WAVE_3 = float4(-0.9207428, -0.3901701,  3.1, 0.035);

// Steepness factors per wave (clamped so total k*H < 0.88 to prevent wave folding)
static const float4 ZAO_WAVE_STEEPNESS = float4(1.10, 1.00, 0.90, 0.80);

// Global parameters optionally driven by WaveHeightProvider / DayNightAtmosphereController
float _ZaoWaveTime;
float _ZaoStormIntensity;

inline void AccumulateGerstnerWave(
    float4 wave,
    float steepFactor,
    float2 worldXZ,
    float time,
    float ampScale,
    inout float3 displacement,
    inout float3 tangent,
    inout float3 binormal)
{
    float2 dir = wave.xy;
    float wavelength = wave.z;
    float amplitude = wave.w * ampScale;

    float k = ZAO_TWO_PI / wavelength;
    float c = sqrt(ZAO_GRAVITY / k);
    float phase = k * (dot(dir, worldXZ) - c * time);

    float s = sin(phase);
    float cs = cos(phase);

    // Clamp horizontal steepness per wave to <= 0.22 so sum across 4 waves <= 0.88 (< 1.0)
    float steepness = min(k * amplitude * steepFactor, 0.22);
    float hAmp = steepness / k;

    displacement.x += dir.x * (hAmp * cs);
    displacement.y += amplitude * s;
    displacement.z += dir.y * (hAmp * cs);

    float kH_s = steepness * s;
    float kA_c = (k * amplitude) * cs;

    tangent.x -= dir.x * dir.x * kH_s;
    tangent.y += dir.x * kA_c;
    tangent.z -= dir.x * dir.y * kH_s;

    binormal.x -= dir.x * dir.y * kH_s;
    binormal.y += dir.y * kA_c;
    binormal.z -= dir.y * dir.y * kH_s;
}

/// Samples 4 deterministic Gerstner waves at worldXZ for given time and stormIntensity [0..1].
/// Outputs world-space vertex displacement and analytical surface normal.
void SampleGerstnerWaves(
    float2 worldXZ,
    float time,
    float stormIntensity,
    out float3 displacement,
    out float3 normal)
{
    float storm = saturate(stormIntensity);
    float ampScale = lerp(0.35, 1.45, storm);

    displacement = float3(0.0, 0.0, 0.0);
    float3 tangent = float3(1.0, 0.0, 0.0);
    float3 binormal = float3(0.0, 0.0, 1.0);

    AccumulateGerstnerWave(ZAO_WAVE_0, ZAO_WAVE_STEEPNESS.x, worldXZ, time, ampScale, displacement, tangent, binormal);
    AccumulateGerstnerWave(ZAO_WAVE_1, ZAO_WAVE_STEEPNESS.y, worldXZ, time, ampScale, displacement, tangent, binormal);
    AccumulateGerstnerWave(ZAO_WAVE_2, ZAO_WAVE_STEEPNESS.z, worldXZ, time, ampScale, displacement, tangent, binormal);
    AccumulateGerstnerWave(ZAO_WAVE_3, ZAO_WAVE_STEEPNESS.w, worldXZ, time, ampScale, displacement, tangent, binormal);

    normal = normalize(cross(binormal, tangent));
}

// Shader Graph Custom Function node compatible entry point
void SampleGerstnerWaves_float(
    float2 WorldXZ,
    float Time,
    float StormIntensity,
    out float3 Displacement,
    out float3 Normal)
{
    SampleGerstnerWaves(WorldXZ, Time, StormIntensity, Displacement, Normal);
}

#endif // ZAO_WATER_WAVES_INCLUDED

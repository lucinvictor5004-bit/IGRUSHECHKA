using UnityEngine;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Smoothly rotates a landmark beacon beam (e.g. Swamp Lighthouse) and/or pulses/blinks
    /// an aviation warning light (e.g. Power Line Tower red strobe).
    /// Uses MaterialPropertyBlock for emissive blinking without leaking material instances.
    /// </summary>
    public class RotatingBeaconLight : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Rotation (Lighthouse Beam)")]
        [SerializeField] private bool enableRotation = true;
        [SerializeField] private Transform rotationPivot;
        [SerializeField] private Vector3 rotationAxis = Vector3.up;
        [SerializeField] private float rotationSpeedDegreesPerSecond = 40f;

        [Header("Blinking (Power Tower Aviation Lamp)")]
        [SerializeField] private bool enableBlink;
        [SerializeField] private Light targetLight;
        [SerializeField] private Renderer emissiveRenderer;
        [SerializeField] private Color blinkEmissionColor = new Color(1.0f, 0.14f, 0.10f, 1f);
        [SerializeField] private float blinkPeriodSeconds = 1.6f;
        [SerializeField, Range(0.05f, 0.95f)] private float blinkDutyCycle = 0.42f;
        [SerializeField] private bool smoothPulse;
        [SerializeField] private float minLightIntensity = 0.15f;
        [SerializeField] private float maxLightIntensity = 8f;
        [SerializeField] private float maxEmissionMultiplier = 4.0f;
        [SerializeField] private float phaseOffsetSeconds;

        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            if (rotationPivot == null)
            {
                rotationPivot = transform;
            }

            if (enableBlink && emissiveRenderer != null)
            {
                _mpb = new MaterialPropertyBlock();
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (enableRotation && rotationPivot != null && rotationAxis.sqrMagnitude > 0.0001f)
            {
                rotationPivot.Rotate(rotationAxis.normalized, rotationSpeedDegreesPerSecond * dt, Space.Self);
            }

            if (enableBlink)
            {
                UpdateBlinkState();
            }
        }

        /// <summary>
        /// Configures this beacon for continuous lighthouse beam rotation.
        /// </summary>
        public void ConfigureRotation(Transform pivot, float speedDegPerSec, Vector3 axis)
        {
            enableRotation = true;
            rotationPivot = pivot != null ? pivot : transform;
            rotationSpeedDegreesPerSecond = speedDegPerSec;
            rotationAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.up;
        }

        /// <summary>
        /// Configures this beacon for blinking/pulsing aviation warning light behavior.
        /// </summary>
        public void ConfigureBlink(
            Light lightSource,
            Renderer lampRenderer,
            Color emissionColor,
            float periodSeconds = 1.6f,
            float dutyCycle = 0.42f,
            float minIntensity = 0.15f,
            float maxIntensity = 8f,
            bool useSmoothPulse = false)
        {
            enableBlink = true;
            targetLight = lightSource;
            emissiveRenderer = lampRenderer;
            blinkEmissionColor = emissionColor;
            blinkPeriodSeconds = Mathf.Max(0.15f, periodSeconds);
            blinkDutyCycle = Mathf.Clamp(dutyCycle, 0.05f, 0.95f);
            minLightIntensity = Mathf.Max(0f, minIntensity);
            maxLightIntensity = Mathf.Max(minLightIntensity, maxIntensity);
            smoothPulse = useSmoothPulse;

            if (emissiveRenderer != null && _mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }
        }

        private void UpdateBlinkState()
        {
            float period = Mathf.Max(0.15f, blinkPeriodSeconds);
            float t = Mathf.Repeat(Time.time + phaseOffsetSeconds, period) / period;

            float factor;
            if (smoothPulse)
            {
                factor = 0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f);
            }
            else
            {
                // Sharp aviation strobe with brief smooth ramp on edges
                factor = t <= blinkDutyCycle ? 1f : 0f;
            }

            if (targetLight != null)
            {
                targetLight.intensity = Mathf.Lerp(minLightIntensity, maxLightIntensity, factor);
            }

            if (emissiveRenderer != null)
            {
                if (_mpb == null)
                {
                    _mpb = new MaterialPropertyBlock();
                }

                emissiveRenderer.GetPropertyBlock(_mpb);
                Color litColor = blinkEmissionColor * Mathf.Lerp(0.18f, maxEmissionMultiplier, factor);
                _mpb.SetColor(EmissionColorId, litColor);
                _mpb.SetColor(BaseColorId, Color.Lerp(blinkEmissionColor * 0.25f, blinkEmissionColor, factor));
                emissiveRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}

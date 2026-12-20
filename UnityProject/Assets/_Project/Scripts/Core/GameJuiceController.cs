using System.Collections;
using UnityEngine;
using ZaoLastCatch.Audio;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Centralized camera shake, micro-hitstop, and procedural water splash particle juice.
    /// Zero-setup singleton that safely attaches to the active local camera when triggered.
    /// </summary>
    public class GameJuiceController : MonoBehaviour
    {
        public static GameJuiceController Instance { get; private set; }

        [Header("Camera Shake Defaults")]
        [SerializeField] private float maxShakeOffset = 0.22f;
        [SerializeField] private float maxShakeRollDegrees = 4.5f;
        [SerializeField] private float shakeFrequency = 28f;
        [SerializeField] private float shakeDecayRate = 2.6f;

        [Header("Splash VFX")]
        [SerializeField] private ParticleSystem waterSplashPrefab;

        private float _trauma;
        private Vector3 _lastAppliedOffset;
        private float _lastAppliedRoll;
        private Camera _cachedCamera;
        private Coroutine _hitstopCoroutine;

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

        private void LateUpdate()
        {
            if (_trauma <= 0.0001f)
            {
                if (_cachedCamera != null && (_lastAppliedOffset.sqrMagnitude > 0f || Mathf.Abs(_lastAppliedRoll) > 0f))
                {
                    RevertCameraShake(_cachedCamera.transform);
                }
                return;
            }

            Camera cam = ResolveActiveCamera();
            if (cam == null)
            {
                _trauma = 0f;
                return;
            }

            Transform camT = cam.transform;
            RevertCameraShake(camT);

            float shake = _trauma * _trauma;
            float t = Time.unscaledTime * shakeFrequency;

            Vector3 offset = new Vector3(
                (Mathf.PerlinNoise(t, 0.37f) * 2f - 1f) * maxShakeOffset * shake,
                (Mathf.PerlinNoise(0.73f, t) * 2f - 1f) * maxShakeOffset * shake,
                0f);

            float roll = (Mathf.PerlinNoise(t + 11.1f, t + 3.7f) * 2f - 1f) * maxShakeRollDegrees * shake;

            camT.localPosition += offset;
            camT.localRotation *= Quaternion.Euler(0f, 0f, roll);

            _lastAppliedOffset = offset;
            _lastAppliedRoll = roll;
            _trauma = Mathf.Max(0f, _trauma - shakeDecayRate * Time.unscaledDeltaTime);
        }

        public void AddCameraShake(float traumaAmount)
        {
            _trauma = Mathf.Clamp01(_trauma + Mathf.Clamp01(traumaAmount));
        }

        public void TriggerBiteJuice(Vector3 worldPos)
        {
            AddCameraShake(0.32f);
            TriggerHitstop(0.045f, 0.25f);
            SpawnWaterSplash(worldPos, heavy: false);

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.BiteAlert, worldPos);
            }
        }

        public void TriggerCatchJuice(Vector3 worldPos, bool heavyFish)
        {
            AddCameraShake(heavyFish ? 0.65f : 0.35f);
            TriggerHitstop(heavyFish ? 0.075f : 0.04f, 0.15f);
            SpawnWaterSplash(worldPos, heavyFish);

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx2D(SfxId.CatchFanfare);
            }
        }

        public void TriggerLineSnapJuice(Vector3 worldPos)
        {
            AddCameraShake(0.85f);
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.LineSnap, worldPos);
            }
        }

        public void TriggerElectricShockJuice(Vector3 worldPos)
        {
            AddCameraShake(0.75f);
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.EelShock, worldPos);
            }
        }

        public void TriggerRagdollBonkJuice(Vector3 worldPos)
        {
            AddCameraShake(0.7f);
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.RagdollBonk, worldPos);
            }
        }

        public void TriggerHitstop(float durationRealtimeSeconds, float slowedTimeScale = 0.2f)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            if (_hitstopCoroutine != null)
            {
                StopCoroutine(_hitstopCoroutine);
                Time.timeScale = 1f;
            }

            _hitstopCoroutine = StartCoroutine(HitstopRoutine(
                Mathf.Clamp(durationRealtimeSeconds, 0.01f, 0.15f),
                Mathf.Clamp(slowedTimeScale, 0.05f, 0.9f)));
        }

        public void SpawnWaterSplash(Vector3 worldPos, bool heavy)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(heavy ? SfxId.WaterSplashHeavy : SfxId.WaterSplashSmall, worldPos);
            }

            if (waterSplashPrefab != null)
            {
                ParticleSystem ps = Instantiate(waterSplashPrefab, worldPos, Quaternion.identity);
                ps.transform.localScale = Vector3.one * (heavy ? 1.8f : 1.0f);
                Destroy(ps.gameObject, 3f);
                return;
            }

            // Lightweight procedural splash burst fallback if no prefab is assigned.
            GameObject burstObj = new GameObject("ProceduralWaterSplash");
            burstObj.transform.position = worldPos;
            ParticleSystem fallbackPs = burstObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psRend = burstObj.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                psRend.sharedMaterial = GetOrCreateSplashMaterial();
            }

            ParticleSystem.MainModule main = fallbackPs.main;
            main.duration = 0.45f;
            main.loop = false;
            main.startLifetime = heavy ? 0.75f : 0.45f;
            main.startSpeed = heavy ? 5.5f : 3.2f;
            main.startSize = heavy ? 0.35f : 0.18f;
            main.gravityModifier = 1.3f;
            main.startColor = new Color(0.78f, 0.88f, 0.85f, 0.85f);

            ParticleSystem.EmissionModule emission = fallbackPs.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, heavy ? (short)28 : (short)14) });

            ParticleSystem.ShapeModule shape = fallbackPs.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = heavy ? 0.6f : 0.25f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            fallbackPs.Play();
            Destroy(burstObj, 1.5f);
        }

        private static Material _cachedSplashMat;

        private static Material GetOrCreateSplashMaterial()
        {
            if (_cachedSplashMat != null)
            {
                return _cachedSplashMat;
            }

            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Sprites/Default");
            _cachedSplashMat = new Material(s);
            if (_cachedSplashMat.HasProperty("_BaseColor"))
            {
                _cachedSplashMat.SetColor("_BaseColor", new Color(0.85f, 0.94f, 0.91f, 0.85f));
            }
            if (_cachedSplashMat.HasProperty("_Color"))
            {
                _cachedSplashMat.SetColor("_Color", new Color(0.85f, 0.94f, 0.91f, 0.85f));
            }
            return _cachedSplashMat;
        }

        private IEnumerator HitstopRoutine(float duration, float scale)
        {
            Time.timeScale = scale;
            yield return new WaitForSecondsRealtime(duration);
            Time.timeScale = 1f;
            _hitstopCoroutine = null;
        }

        private Camera ResolveActiveCamera()
        {
            if (_cachedCamera != null && _cachedCamera.isActiveAndEnabled)
            {
                return _cachedCamera;
            }

            _cachedCamera = Camera.main;
            return _cachedCamera;
        }

        private void RevertCameraShake(Transform camT)
        {
            camT.localPosition -= _lastAppliedOffset;
            camT.localRotation *= Quaternion.Euler(0f, 0f, -_lastAppliedRoll);
            _lastAppliedOffset = Vector3.zero;
            _lastAppliedRoll = 0f;
        }
    }
}

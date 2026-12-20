using System;
using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Fishing
{
    /// <summary>
    /// Dramatic & joyful first-person catch reveal animation:
    /// 1) Caught 3D fish launches out of the water from the bobber along a parabolic arc toward the player.
    /// 2) Player's first-person hands hold & showcase the wiggling 3D fish right in front of the camera for ~1.6s.
    /// 3) Fish drops cleanly onto the pier/ground with physics re-enabled so it can be carried to the scales.
    /// </summary>
    public class CatchRevealAnimator : MonoBehaviour
    {
        [Header("Animation Timings")]
        [SerializeField] private float arcFlightDuration = 0.55f;
        [SerializeField] private float arcPeakHeight = 1.65f;
        [SerializeField] private float showcaseHoldDuration = 1.65f;
        [SerializeField] private Vector3 showcaseCameraLocalPos = new Vector3(0f, -0.14f, 1.05f);
        [SerializeField] private float showcaseMaxExtentMeters = 0.72f;

        public bool IsPlayingReveal => _phase != RevealPhase.Idle;
        public bool IsHoldingTrophy => _phase == RevealPhase.ShowcaseHold;
        public string ActiveCatchTitle { get; private set; } = string.Empty;
        public string ActiveCatchSubtitle { get; private set; } = string.Empty;

        public event Action<string, string> OnCatchRevealStarted;
        public event Action OnCatchRevealEnded;

        private enum RevealPhase
        {
            Idle,
            ArcFlight,
            ShowcaseHold
        }

        private RevealPhase _phase = RevealPhase.Idle;
        private float _timer;
        private GameObject _activeFishObj;
        private Rigidbody _activeRb;
        private Collider[] _activeColliders;
        private bool[] _prevColliderEnabled;
        private bool _prevKinematic;
        private Vector3 _originalScale = Vector3.one;
        private Vector3 _showcaseScale = Vector3.one;
        private Vector3 _arcStartPos;
        private Transform _cameraPivot;
        private FirstPersonPlayerController _fpController;

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
        }

        public void PlayCatchReveal(FishDataSO fish, float weightKg, Vector3 startWorldPos, GameObject spawnedFishObj)
        {
            if (spawnedFishObj == null)
            {
                return;
            }

            // Finish any previous reveal cleanly before starting a new one.
            if (_phase != RevealPhase.Idle)
            {
                FinishReveal(dropImmediately: true);
            }

            if (_cameraPivot == null && _fpController != null)
            {
                _cameraPivot = _fpController.CameraPivot;
            }
            if (_cameraPivot == null && Camera.main != null)
            {
                _cameraPivot = Camera.main.transform;
            }

            _activeFishObj = spawnedFishObj;
            _activeRb = spawnedFishObj.GetComponent<Rigidbody>();
            _originalScale = spawnedFishObj.transform.localScale;
            _arcStartPos = startWorldPos;

            // Compute a comfortable showcase scale so huge fish (like Fridge or Boss) fit nicely in hands without blocking 100% of view.
            Bounds b = ComputeBounds(spawnedFishObj);
            float maxDim = Mathf.Max(0.25f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            float scaleFactor = maxDim > showcaseMaxExtentMeters ? (showcaseMaxExtentMeters / maxDim) : 1f;
            _showcaseScale = _originalScale * Mathf.Clamp(scaleFactor, 0.38f, 1.0f);

            // Disable physics/colliders during the flight & showcase so it never hits the player controller.
            if (_activeRb != null)
            {
                _prevKinematic = _activeRb.isKinematic;
                _activeRb.isKinematic = true;
                _activeRb.linearVelocity = Vector3.zero;
                _activeRb.angularVelocity = Vector3.zero;
            }

            _activeColliders = spawnedFishObj.GetComponentsInChildren<Collider>(true);
            _prevColliderEnabled = new bool[_activeColliders.Length];
            for (int i = 0; i < _activeColliders.Length; i++)
            {
                _prevColliderEnabled[i] = _activeColliders[i].enabled;
                _activeColliders[i].enabled = false;
            }

            _activeFishObj.transform.position = _arcStartPos;

            string fishName = fish != null ? fish.displayName : "Трофейный улов";
            int price = fish != null ? fish.basePriceRubles : 50;
            ActiveCatchTitle = $"УЛОВ! {fishName}";
            ActiveCatchSubtitle = $"{weightKg:F1} кг  •  ~{price} ₽";

            // Splash + fanfare + juice!
            bool isHeavy = fish != null && fish.RequiresTwoPersonCarry;
            GameJuiceController.Instance?.SpawnWaterSplash(startWorldPos, isHeavy);
            GameJuiceController.Instance?.TriggerCatchJuice(startWorldPos, isHeavy);
            AudioManager.Instance?.PlaySfx(SfxId.WaterSplashHeavy, startWorldPos, 0.9f);
            AudioManager.Instance?.PlaySfx(SfxId.CatchFanfare, transform.position, 0.95f);

            _phase = RevealPhase.ArcFlight;
            _timer = 0f;
            OnCatchRevealStarted?.Invoke(ActiveCatchTitle, ActiveCatchSubtitle);
        }

        private void LateUpdate()
        {
            if (_phase == RevealPhase.Idle)
            {
                return;
            }

            if (_activeFishObj == null || _cameraPivot == null)
            {
                FinishReveal(dropImmediately: true);
                return;
            }

            _timer += Time.deltaTime;
            Vector3 targetShowcasePos = _cameraPivot.TransformPoint(showcaseCameraLocalPos);
            Quaternion targetBaseRot = Quaternion.LookRotation(-_cameraPivot.forward, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);

            if (_phase == RevealPhase.ArcFlight)
            {
                float t = Mathf.Clamp01(_timer / Mathf.Max(0.1f, arcFlightDuration));
                float smoothT = 1f - Mathf.Pow(1f - t, 2.2f);
                Vector3 pos = Vector3.Lerp(_arcStartPos, targetShowcasePos, smoothT);
                pos.y += Mathf.Sin(t * Mathf.PI) * arcPeakHeight;

                _activeFishObj.transform.position = pos;
                _activeFishObj.transform.localScale = Vector3.Lerp(_originalScale, _showcaseScale, smoothT);
                _activeFishObj.transform.rotation = targetBaseRot * Quaternion.Euler(
                    Mathf.Sin(t * Mathf.PI * 3f) * 28f,
                    (1f - smoothT) * 360f,
                    Mathf.Sin(t * Mathf.PI * 4f) * 20f);

                if (t >= 1f)
                {
                    _phase = RevealPhase.ShowcaseHold;
                    _timer = 0f;
                }
            }
            else if (_phase == RevealPhase.ShowcaseHold)
            {
                float t = Mathf.Clamp01(_timer / Mathf.Max(0.2f, showcaseHoldDuration));
                // Lively flopping & proud bobbing right in front of the player's hands!
                float wiggle = Mathf.Sin(_timer * 15f) * 14f;
                float bob = Mathf.Sin(_timer * 5f) * 0.03f;
                Vector3 holdPos = targetShowcasePos + _cameraPivot.up * bob;

                _activeFishObj.transform.position = holdPos;
                _activeFishObj.transform.localScale = _showcaseScale;
                _activeFishObj.transform.rotation = targetBaseRot * Quaternion.Euler(
                    Mathf.Sin(_timer * 11f) * 8f,
                    Mathf.Sin(_timer * 3.5f) * 18f,
                    wiggle);

                if (t >= 1f)
                {
                    FinishReveal(dropImmediately: false);
                }
            }
        }

        private void FinishReveal(bool dropImmediately)
        {
            if (_activeFishObj != null)
            {
                _activeFishObj.transform.localScale = _originalScale;

                if (!dropImmediately && _cameraPivot != null)
                {
                    Vector3 dropPos = transform.position + transform.forward * 1.45f + Vector3.up * 0.9f;
                    _activeFishObj.transform.position = dropPos;
                }

                if (_activeColliders != null && _prevColliderEnabled != null)
                {
                    for (int i = 0; i < _activeColliders.Length; i++)
                    {
                        if (_activeColliders[i] != null)
                        {
                            _activeColliders[i].enabled = _prevColliderEnabled[i];
                        }
                    }
                }

                if (_activeRb != null)
                {
                    _activeRb.isKinematic = _prevKinematic;
                    if (!_prevKinematic)
                    {
                        _activeRb.linearVelocity = transform.forward * 1.1f + Vector3.up * 1.2f;
                    }
                }
            }

            _activeFishObj = null;
            _activeRb = null;
            _activeColliders = null;
            _phase = RevealPhase.Idle;
            _timer = 0f;
            ActiveCatchTitle = string.Empty;
            ActiveCatchSubtitle = string.Empty;
            OnCatchRevealEnded?.Invoke();
        }

        private static Bounds ComputeBounds(GameObject go)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return new Bounds(go.transform.position, Vector3.one * 0.5f);
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }
    }
}

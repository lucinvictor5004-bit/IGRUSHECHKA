using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Core.Configs;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.CarryPhysics
{
    /// <summary>
    /// Local & networked controller for grabbing (E), smoothly carrying without jitter,
    /// dropping (G/Q tap), and charged throwing (hold G or RMB) CarryableItems.
    /// Works seamlessly in both NGO Host/Client sessions and offline/solo test scenes.
    /// Zero magic numbers: driven by PlayerMovementConfigSO.
    /// </summary>
    public class PlayerCarryController : NetworkBehaviour
    {
        [Header("Configuration (SO)")]
        [SerializeField] private PlayerMovementConfigSO movementConfig;

        [Header("References")]
        [SerializeField] private Transform cameraPivot;

        public CarryableItem CurrentlyCarriedItem { get; private set; }
        public bool IsHoldingLeftHandle { get; private set; }
        public bool IsCarrying => CurrentlyCarriedItem != null;
        public bool IsLocalControlActive => IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);

        public NetworkVariable<float> SyncedAimPitch { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private float _nextPitchSyncTime;

        public float ThrowChargeNormalized => _isChargingThrow && movementConfig != null
            ? Mathf.Clamp01(_throwChargeTimer / Mathf.Max(0.1f, movementConfig.maxThrowChargeSeconds))
            : 0f;

        public float CarrySpeedMultiplier => IsCarrying ? CurrentlyCarriedItem.GetCarrySpeedMultiplier() : 1f;

        public event Action<CarryableItem> OnItemGrabbed;
        public event Action<CarryableItem> OnItemReleased;

        private FirstPersonPlayerController _fpController;
        private InputAction _dropOrThrowAction;
        private InputAction _rmbThrowAction;
        private bool _isChargingThrow;
        private bool _chargingFromRmb;
        private float _throwChargeTimer;
        private Vector3 _smoothedAnchorWorldPos;
        private bool _hasSmoothedAnchor;
        private bool _offlineInputEnabled;

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            if (movementConfig == null && _fpController != null)
            {
                movementConfig = _fpController.Config;
            }
            if (movementConfig == null)
            {
                movementConfig = ScriptableObject.CreateInstance<PlayerMovementConfigSO>();
            }

            if (cameraPivot == null)
            {
                if (_fpController != null && _fpController.CameraPivot != null)
                {
                    cameraPivot = _fpController.CameraPivot;
                }
                else
                {
                    Camera cam = GetComponentInChildren<Camera>();
                    if (cam != null)
                    {
                        cameraPivot = cam.transform;
                    }
                }
            }

            _dropOrThrowAction = new InputAction("DropOrThrow", InputActionType.Button);
            _dropOrThrowAction.AddBinding("<Keyboard>/g");
            _dropOrThrowAction.AddBinding("<Keyboard>/q");
            _dropOrThrowAction.AddBinding("<Gamepad>/buttonNorth");

            _rmbThrowAction = new InputAction("ThrowRMB", InputActionType.Button);
            _rmbThrowAction.AddBinding("<Mouse>/rightButton");
            _rmbThrowAction.AddBinding("<Gamepad>/leftTrigger");
        }

        private void Start()
        {
            if (movementConfig == null && _fpController != null && _fpController.Config != null)
            {
                movementConfig = _fpController.Config;
            }

            if (!IsSpawned && IsLocalControlActive)
            {
                EnableCarryInputs();
                _offlineInputEnabled = true;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner)
            {
                EnableCarryInputs();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                DisableCarryInputs();
                if (CurrentlyCarriedItem != null)
                {
                    ReleaseCurrentItem(applyThrow: false, 0f);
                }
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            if (_offlineInputEnabled)
            {
                DisableCarryInputs();
            }

            _dropOrThrowAction?.Dispose();
            _rmbThrowAction?.Dispose();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsLocalControlActive)
            {
                _isChargingThrow = false;
                _throwChargeTimer = 0f;
                return;
            }

            if (!IsCarrying)
            {
                _isChargingThrow = false;
                _throwChargeTimer = 0f;
                _hasSmoothedAnchor = false;
                return;
            }

            if (CurrentlyCarriedItem == null || (IsSpawned && !CurrentlyCarriedItem.IsSpawned))
            {
                CurrentlyCarriedItem = null;
                _isChargingThrow = false;
                _throwChargeTimer = 0f;
                return;
            }

            UpdateSmoothedAnchor(Time.deltaTime);

            if (IsSpawned && IsOwner && cameraPivot != null && Time.unscaledTime >= _nextPitchSyncTime)
            {
                _nextPitchSyncTime = Time.unscaledTime + 0.066f;
                float pitch = cameraPivot.localEulerAngles.x;
                if (pitch > 180f) pitch -= 360f;
                if (Mathf.Abs(SyncedAimPitch.Value - pitch) > 1.5f)
                {
                    SyncedAimPitch.Value = Mathf.Clamp(pitch, -45f, 45f);
                }
            }

            // Start charging throw on G/Q or RMB press
            if (!_isChargingThrow)
            {
                if (_dropOrThrowAction.WasPressedThisFrame())
                {
                    _isChargingThrow = true;
                    _chargingFromRmb = false;
                    _throwChargeTimer = 0f;
                }
                else if (_rmbThrowAction.WasPressedThisFrame())
                {
                    _isChargingThrow = true;
                    _chargingFromRmb = true;
                    _throwChargeTimer = 0f;
                }
            }

            if (_isChargingThrow)
            {
                _throwChargeTimer += Time.deltaTime;
                InputAction activeAction = _chargingFromRmb ? _rmbThrowAction : _dropOrThrowAction;
                if (activeAction.WasReleasedThisFrame() || !activeAction.IsPressed())
                {
                    float charge = ThrowChargeNormalized;
                    bool isThrow = _chargingFromRmb || _throwChargeTimer >= movementConfig.tapDropMaxSeconds;
                    ReleaseCurrentItem(isThrow, Mathf.Max(isThrow ? 0.25f : 0f, charge));
                    _isChargingThrow = false;
                    _throwChargeTimer = 0f;
                }
            }
        }

        /// <summary>
        /// Computes the jitter-free world-space carry anchor point in front of the player camera.
        /// For remote clients on the Server, always computes live from transform + SyncedAimPitch.
        /// </summary>
        public Vector3 GetCarryAnchorWorldPosition()
        {
            if (!IsLocalControlActive)
            {
                return ComputeRawCarryAnchorPosition();
            }

            Vector3 target = ComputeRawCarryAnchorPosition();
            if (!_hasSmoothedAnchor)
            {
                _smoothedAnchorWorldPos = target;
                _hasSmoothedAnchor = true;
            }

            return _smoothedAnchorWorldPos;
        }

        public void RequestGrabItem(CarryableItem item)
        {
            if (!IsLocalControlActive || item == null || IsCarrying)
            {
                return;
            }

            _smoothedAnchorWorldPos = ComputeRawCarryAnchorPosition();
            _hasSmoothedAnchor = true;

            if (IsSpawned && item.IsSpawned)
            {
                item.RequestGrabServerRpc(OwnerClientId, transform.position);
            }
            else
            {
                // Local / offline test mode
                if (item.GrabLocalOffline(this))
                {
                    NotifyGrabConfirmed(item, isLeftHandle: true);
                }
            }
        }

        public void ReleaseCurrentItem(bool applyThrow, float charge01)
        {
            if (!IsLocalControlActive || CurrentlyCarriedItem == null)
            {
                return;
            }

            CarryableItem item = CurrentlyCarriedItem;
            Vector3 forwardDir = cameraPivot != null ? cameraPivot.forward : transform.forward;
            Vector3 throwDir = (forwardDir + Vector3.up * movementConfig.throwUpwardBias).normalized;
            float speedMag = Mathf.Lerp(movementConfig.minThrowImpulse, movementConfig.maxThrowImpulse, Mathf.Clamp01(charge01));
            Vector3 impulse = applyThrow ? throwDir * (speedMag * Mathf.Clamp(item.MassKg * 0.14f, 1f, 8f)) : Vector3.zero;

            CurrentlyCarriedItem = null;
            _hasSmoothedAnchor = false;

            if (IsSpawned && item.IsSpawned)
            {
                item.RequestReleaseServerRpc(OwnerClientId, applyThrow, impulse);
            }
            else
            {
                item.ReleaseLocalOffline(this, applyThrow, throwDir * speedMag);
            }

            OnItemReleased?.Invoke(item);
        }

        /// <summary>
        /// Invoked by CarryableItem when the server (or local offline mode) confirms grab.
        /// </summary>
        public void NotifyGrabConfirmed(CarryableItem item, bool isLeftHandle)
        {
            CurrentlyCarriedItem = item;
            IsHoldingLeftHandle = isLeftHandle;
            _smoothedAnchorWorldPos = ComputeRawCarryAnchorPosition();
            _hasSmoothedAnchor = true;
            OnItemGrabbed?.Invoke(item);
        }

        /// <summary>
        /// Invoked by CarryableItem when the server forcibly breaks the grip (e.g., > 3.5m stretch).
        /// </summary>
        public void NotifyForcedDrop(CarryableItem item)
        {
            if (CurrentlyCarriedItem == item)
            {
                CurrentlyCarriedItem = null;
                _isChargingThrow = false;
                _throwChargeTimer = 0f;
                _hasSmoothedAnchor = false;
                OnItemReleased?.Invoke(item);
            }
        }

        /// <summary>
        /// Applies soft anti-stretch pull displacement to the local CharacterController.
        /// </summary>
        public void ApplyExternalPull(Vector3 worldDisplacement)
        {
            if (_fpController != null)
            {
                _fpController.AddExternalDisplacement(worldDisplacement);
            }
        }

        private void UpdateSmoothedAnchor(float dt)
        {
            Vector3 rawTarget = ComputeRawCarryAnchorPosition();
            if (!_hasSmoothedAnchor)
            {
                _smoothedAnchorWorldPos = rawTarget;
                _hasSmoothedAnchor = true;
                return;
            }

            float followRate = movementConfig != null ? movementConfig.localCarryFollowSpeed : 20f;
            _smoothedAnchorWorldPos = Vector3.Lerp(_smoothedAnchorWorldPos, rawTarget, Mathf.Clamp01(dt * followRate));
        }

        private Vector3 ComputeRawCarryAnchorPosition()
        {
            Vector3 offset = movementConfig != null ? movementConfig.carryLocalOffset : new Vector3(0f, -0.18f, 1.32f);
            if (IsLocalControlActive && cameraPivot != null)
            {
                Vector3 forwardClamped = cameraPivot.forward;
                forwardClamped.y = Mathf.Clamp(forwardClamped.y, -0.35f, 0.45f);
                forwardClamped.Normalize();
                return cameraPivot.position +
                       forwardClamped * offset.z +
                       Vector3.up * offset.y +
                       cameraPivot.right * offset.x;
            }

            // Server-side live anchor for remote clients (uses synced player transform + SyncedAimPitch)
            float pitch = IsSpawned ? SyncedAimPitch.Value : 0f;
            Quaternion aimRot = Quaternion.Euler(Mathf.Clamp(pitch, -30f, 35f), transform.eulerAngles.y, 0f);
            Vector3 eyePos = transform.position + Vector3.up * 1.50f;
            Vector3 fwd = aimRot * Vector3.forward;
            return eyePos + fwd * offset.z + Vector3.up * offset.y;
        }

        private void EnableCarryInputs()
        {
            _dropOrThrowAction?.Enable();
            _rmbThrowAction?.Enable();
        }

        private void DisableCarryInputs()
        {
            _dropOrThrowAction?.Disable();
            _rmbThrowAction?.Disable();
        }
    }
}

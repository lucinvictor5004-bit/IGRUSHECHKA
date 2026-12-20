using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.CarryPhysics
{
    /// <summary>
    /// Local/networked controller for grabbing (E), holding, dropping (G tap), and throwing (G hold) CarryableItems.
    /// Provides hand anchor position for host-side ConfigurableJoints and feeds speed penalties to FirstPersonPlayerController.
    /// </summary>
    public class PlayerCarryController : NetworkBehaviour
    {
        [Header("Anchor & Throw Settings")]
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private Vector3 carryLocalOffset = new Vector3(0f, -0.15f, 1.15f);
        [SerializeField] private float maxThrowChargeSeconds = 0.8f;
        [SerializeField] private float minThrowImpulse = 2.5f;
        [SerializeField] private float maxThrowImpulse = 11f;

        public CarryableItem CurrentlyCarriedItem { get; private set; }
        public bool IsHoldingLeftHandle { get; private set; }
        public bool IsCarrying => CurrentlyCarriedItem != null;
        public float ThrowChargeNormalized => _isChargingThrow
            ? Mathf.Clamp01(_throwChargeTimer / Mathf.Max(0.1f, maxThrowChargeSeconds))
            : 0f;

        public float CarrySpeedMultiplier => IsCarrying ? CurrentlyCarriedItem.GetCarrySpeedMultiplier() : 1f;

        public event Action<CarryableItem> OnItemGrabbed;
        public event Action<CarryableItem> OnItemReleased;

        private FirstPersonPlayerController _fpController;
        private InputAction _dropAction;
        private bool _isChargingThrow;
        private float _throwChargeTimer;

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            if (cameraPivot == null)
            {
                Camera cam = GetComponentInChildren<Camera>();
                if (cam != null)
                {
                    cameraPivot = cam.transform;
                }
            }

            _dropAction = new InputAction("DropOrThrow", InputActionType.Button);
            _dropAction.AddBinding("<Keyboard>/g");
            _dropAction.AddBinding("<Keyboard>/q");
            _dropAction.AddBinding("<Gamepad>/buttonNorth");
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner)
            {
                _dropAction.Enable();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                _dropAction.Disable();
            }

            if (CurrentlyCarriedItem != null && IsOwner)
            {
                ReleaseCurrentItem(applyThrow: false, 0f);
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            _dropAction?.Dispose();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner || !IsCarrying)
            {
                _isChargingThrow = false;
                _throwChargeTimer = 0f;
                return;
            }

            if (CurrentlyCarriedItem == null || !CurrentlyCarriedItem.IsSpawned)
            {
                CurrentlyCarriedItem = null;
                return;
            }

            if (_dropAction.WasPressedThisFrame())
            {
                _isChargingThrow = true;
                _throwChargeTimer = 0f;
            }

            if (_isChargingThrow)
            {
                _throwChargeTimer += Time.deltaTime;
                if (_dropAction.WasReleasedThisFrame())
                {
                    float charge = ThrowChargeNormalized;
                    bool isThrow = _throwChargeTimer >= 0.18f;
                    ReleaseCurrentItem(isThrow, charge);
                    _isChargingThrow = false;
                    _throwChargeTimer = 0f;
                }
            }
        }

        /// <summary>
        /// Computes the world-space target point for the host-side ConfigurableJoint anchor.
        /// </summary>
        public Vector3 GetCarryAnchorWorldPosition()
        {
            if (cameraPivot != null)
            {
                Vector3 forwardFlat = cameraPivot.forward;
                forwardFlat.y = Mathf.Clamp(forwardFlat.y, -0.35f, 0.45f);
                forwardFlat.Normalize();
                return cameraPivot.position +
                       forwardFlat * carryLocalOffset.z +
                       Vector3.up * carryLocalOffset.y +
                       cameraPivot.right * carryLocalOffset.x;
            }

            return transform.position +
                   transform.forward * carryLocalOffset.z +
                   Vector3.up * (1.25f + carryLocalOffset.y);
        }

        public void RequestGrabItem(CarryableItem item)
        {
            if (!IsSpawned || !IsOwner || item == null || IsCarrying)
            {
                return;
            }

            item.RequestGrabServerRpc(OwnerClientId, transform.position);
        }

        public void ReleaseCurrentItem(bool applyThrow, float charge01)
        {
            if (!IsSpawned || !IsOwner || CurrentlyCarriedItem == null)
            {
                return;
            }

            CarryableItem item = CurrentlyCarriedItem;
            Vector3 throwDir = cameraPivot != null ? (cameraPivot.forward + Vector3.up * 0.25f).normalized : transform.forward;
            float impulseMag = Mathf.Lerp(minThrowImpulse, maxThrowImpulse, Mathf.Clamp01(charge01));
            Vector3 impulse = applyThrow ? throwDir * (impulseMag * Mathf.Clamp(item.MassKg * 0.12f, 1f, 6f)) : Vector3.zero;

            CurrentlyCarriedItem = null;
            item.RequestReleaseServerRpc(OwnerClientId, applyThrow, impulse);
            OnItemReleased?.Invoke(item);
        }

        /// <summary>
        /// Invoked by CarryableItem when the server confirms this client grabbed a handle.
        /// </summary>
        public void NotifyGrabConfirmed(CarryableItem item, bool isLeftHandle)
        {
            CurrentlyCarriedItem = item;
            IsHoldingLeftHandle = isLeftHandle;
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
    }
}

using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Boat
{
    /// <summary>
    /// Host-authoritative helm controller for «Казанка-М»:
    /// - Motor mode (W/S throttle, A/D steer) + stall on hard impact (3 starter cord pulls to restart)
    /// - Manual oar rowing mode (LMB left oar / RMB right oar for comedic spin or synchronized rowing)
    /// - Bow spotlight toggle synced across network
    /// </summary>
    public class BoatHelmController : NetworkBehaviour, IInteractable
    {
        public const ulong NoPilotClientId = ulong.MaxValue;

        [Header("Configuration (SO)")]
        [SerializeField] private BoatConfigSO boatConfig;

        [Header("References")]
        [SerializeField] private BoatBuoyancyController buoyancyController;
        [SerializeField] private Transform helmSeatTransform;
        [SerializeField] private Light bowSpotlight;

        [Header("Motor Settings")]
        [SerializeField] private bool startWithMotorUpgrade = true;
        [SerializeField] private float motorForwardForce = 1850f;
        [SerializeField] private float motorReverseForce = 950f;
        [SerializeField] private float motorMaxSpeed = 8.5f;
        [SerializeField] private float rudderTorque = 520f;
        [SerializeField] private float stallImpactSpeed = 5.2f;
        [SerializeField] private int starterPullsRequired = 3;

        [Header("Manual Rowing Settings")]
        [SerializeField] private float oarForwardImpulse = 260f;
        [SerializeField] private float oarYawTorqueImpulse = 135f;
        [SerializeField] private float oarStrokeCooldown = 0.55f;

        public NetworkVariable<ulong> PilotClientId { get; } = new NetworkVariable<ulong>(
            NoPilotClientId,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> HasMotorUpgrade { get; } = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsEngineStalled { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsSpotlightOn { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public bool HasPilot => PilotClientId.Value != NoPilotClientId;
        public bool IsLocalPlayerPiloting =>
            IsSpawned && NetworkManager != null && PilotClientId.Value == NetworkManager.LocalClientId;

        public event Action<bool> OnEngineStallChanged;
        public event Action<bool> OnSpotlightToggled;

        private InputAction _throttleSteerAction;
        private InputAction _leftOarAction;
        private InputAction _rightOarAction;
        private InputAction _spotlightAction;
        private InputAction _exitHelmAction;
        private InputAction _starterPullAction;

        private float _serverThrottle;
        private float _serverSteer;
        private int _serverStarterPulls;
        private float _nextInputSendTime;
        private float _nextLeftOarTime;
        private float _nextRightOarTime;

        private FirstPersonPlayerController _localPilotController;

        private void Awake()
        {
            if (boatConfig != null)
            {
                motorForwardForce = boatConfig.motorForwardForce;
                motorReverseForce = boatConfig.motorReverseForce;
                motorMaxSpeed = boatConfig.motorMaxSpeed;
                rudderTorque = boatConfig.rudderTorque;
                stallImpactSpeed = boatConfig.stallImpactSpeed;
                starterPullsRequired = boatConfig.starterPullsRequired;
                oarForwardImpulse = boatConfig.oarForwardImpulse;
                oarYawTorqueImpulse = boatConfig.oarYawTorqueImpulse;
                oarStrokeCooldown = boatConfig.oarStrokeCooldown;
            }

            if (buoyancyController == null)
            {
                buoyancyController = GetComponentInParent<BoatBuoyancyController>();
            }

            CreateInputActions();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                HasMotorUpgrade.Value = startWithMotorUpgrade;
                IsEngineStalled.Value = false;
                PilotClientId.Value = NoPilotClientId;
            }

            IsSpotlightOn.OnValueChanged += HandleSpotlightChanged;
            IsEngineStalled.OnValueChanged += HandleEngineStallChanged;
            PilotClientId.OnValueChanged += HandlePilotChanged;

            if (bowSpotlight != null)
            {
                bowSpotlight.enabled = IsSpotlightOn.Value;
            }
        }

        public override void OnNetworkDespawn()
        {
            IsSpotlightOn.OnValueChanged -= HandleSpotlightChanged;
            IsEngineStalled.OnValueChanged -= HandleEngineStallChanged;
            PilotClientId.OnValueChanged -= HandlePilotChanged;

            SetLocalPilotInputActive(false);
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            DisposeInputActions();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsSpawned || !IsLocalPlayerPiloting)
            {
                return;
            }

            if (_exitHelmAction.WasPressedThisFrame())
            {
                RequestLeaveHelmServerRpc(NetworkManager.LocalClientId);
                return;
            }

            if (_spotlightAction.WasPressedThisFrame())
            {
                ToggleSpotlightServerRpc();
            }

            if (HasMotorUpgrade.Value && IsEngineStalled.Value)
            {
                if (_starterPullAction.WasPressedThisFrame() || _leftOarAction.WasPressedThisFrame())
                {
                    PullStarterCordServerRpc();
                }
            }

            // Manual oar strokes work both before buying motor and as emergency backup when stalled!
            if (_leftOarAction.WasPressedThisFrame() && Time.time >= _nextLeftOarTime)
            {
                _nextLeftOarTime = Time.time + oarStrokeCooldown;
                RowOarStrokeServerRpc(isLeftOar: true);
            }

            if (_rightOarAction.WasPressedThisFrame() && Time.time >= _nextRightOarTime)
            {
                _nextRightOarTime = Time.time + oarStrokeCooldown;
                RowOarStrokeServerRpc(isLeftOar: false);
            }

            // Send motor throttle/steer at 15 Hz.
            if (Time.unscaledTime >= _nextInputSendTime)
            {
                _nextInputSendTime = Time.unscaledTime + (1f / 15f);
                Vector2 move = _throttleSteerAction.ReadValue<Vector2>();
                SendHelmInputServerRpc(move.y, move.x);
            }

            if (_localPilotController != null && helmSeatTransform != null)
            {
                _localPilotController.transform.position = helmSeatTransform.position;
            }
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || buoyancyController == null)
            {
                return;
            }

            if (buoyancyController.IsCapsized.Value || !HasPilot || !HasMotorUpgrade.Value || IsEngineStalled.Value)
            {
                return;
            }

            if (buoyancyController.SubmergedPointCount <= 0)
            {
                return;
            }

            Rigidbody rb = buoyancyController.HullRigidbody;
            if (rb == null)
            {
                return;
            }

            Vector3 flatForward = transform.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.001f)
            {
                flatForward = Vector3.forward;
            }
            flatForward.Normalize();

            float currentForwardSpeed = Vector3.Dot(rb.linearVelocity, flatForward);
            if (_serverThrottle > 0.01f && currentForwardSpeed < motorMaxSpeed)
            {
                rb.AddForce(flatForward * (_serverThrottle * motorForwardForce), ForceMode.Force);
            }
            else if (_serverThrottle < -0.01f && currentForwardSpeed > -motorMaxSpeed * 0.5f)
            {
                rb.AddForce(flatForward * (_serverThrottle * motorReverseForce), ForceMode.Force);
            }

            if (Mathf.Abs(_serverSteer) > 0.01f)
            {
                float speedSteerFactor = Mathf.Clamp(Mathf.Abs(currentForwardSpeed) / 3f, 0.35f, 1.25f);
                rb.AddTorque(Vector3.up * (_serverSteer * rudderTorque * speedSteerFactor), ForceMode.Force);
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!IsSpawned || !IsServer || !HasMotorUpgrade.Value || IsEngineStalled.Value)
            {
                return;
            }

            if (collision.relativeVelocity.magnitude >= stallImpactSpeed)
            {
                IsEngineStalled.Value = true;
                _serverStarterPulls = 0;
            }
        }

        public void SetMotorUpgradeOnServer(bool enabled)
        {
            if (IsServer)
            {
                HasMotorUpgrade.Value = enabled;
                if (enabled)
                {
                    IsEngineStalled.Value = false;
                }
            }
        }

        public void ForceEjectPilotOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            PilotClientId.Value = NoPilotClientId;
            _serverThrottle = 0f;
            _serverSteer = 0f;
        }

        #region Server RPCs

        [Rpc(SendTo.Server)]
        private void RequestBoardHelmServerRpc(ulong clientId)
        {
            if (!IsServer || HasPilot || (buoyancyController != null && buoyancyController.IsCapsized.Value))
            {
                return;
            }

            PilotClientId.Value = clientId;
            _serverThrottle = 0f;
            _serverSteer = 0f;
        }

        [Rpc(SendTo.Server)]
        private void RequestLeaveHelmServerRpc(ulong clientId)
        {
            if (!IsServer || PilotClientId.Value != clientId)
            {
                return;
            }

            PilotClientId.Value = NoPilotClientId;
            _serverThrottle = 0f;
            _serverSteer = 0f;
        }

        [Rpc(SendTo.Server)]
        private void SendHelmInputServerRpc(float throttle, float steer)
        {
            _serverThrottle = Mathf.Clamp(throttle, -1f, 1f);
            _serverSteer = Mathf.Clamp(steer, -1f, 1f);
        }

        [Rpc(SendTo.Server)]
        private void RowOarStrokeServerRpc(bool isLeftOar)
        {
            if (!IsServer || buoyancyController == null || buoyancyController.IsCapsized.Value || buoyancyController.SubmergedPointCount <= 0)
            {
                return;
            }

            Rigidbody rb = buoyancyController.HullRigidbody;
            if (rb == null)
            {
                return;
            }

            Vector3 flatForward = transform.forward;
            flatForward.y = 0f;
            flatForward.Normalize();

            // Left oar pushes bow right (+yaw), right oar pushes bow left (-yaw).
            float yawSign = isLeftOar ? 1f : -1f;
            rb.AddForce(flatForward * oarForwardImpulse, ForceMode.Impulse);
            rb.AddTorque(Vector3.up * (yawSign * oarYawTorqueImpulse), ForceMode.Impulse);
        }

        [Rpc(SendTo.Server)]
        private void ToggleSpotlightServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            IsSpotlightOn.Value = !IsSpotlightOn.Value;
        }

        [Rpc(SendTo.Server)]
        private void PullStarterCordServerRpc()
        {
            if (!IsServer || !IsEngineStalled.Value)
            {
                return;
            }

            _serverStarterPulls++;
            if (_serverStarterPulls >= starterPullsRequired)
            {
                _serverStarterPulls = 0;
                IsEngineStalled.Value = false;
            }
        }

        #endregion

        #region Callbacks & IInteractable

        private void HandlePilotChanged(ulong previousValue, ulong newValue)
        {
            if (NetworkManager == null)
            {
                return;
            }

            ulong localId = NetworkManager.LocalClientId;
            if (newValue == localId)
            {
                if (NetworkManager.LocalClient != null && NetworkManager.LocalClient.PlayerObject != null)
                {
                    _localPilotController = NetworkManager.LocalClient.PlayerObject.GetComponent<FirstPersonPlayerController>();
                    if (_localPilotController != null)
                    {
                        _localPilotController.SetMovementLocked(true);
                    }
                }

                SetLocalPilotInputActive(true);
            }
            else if (previousValue == localId)
            {
                if (_localPilotController != null)
                {
                    _localPilotController.SetMovementLocked(false);
                    _localPilotController = null;
                }

                SetLocalPilotInputActive(false);
            }
        }

        private void HandleSpotlightChanged(bool previousValue, bool newValue)
        {
            if (bowSpotlight != null)
            {
                bowSpotlight.enabled = newValue;
            }

            OnSpotlightToggled?.Invoke(newValue);
        }

        private void HandleEngineStallChanged(bool previousValue, bool newValue)
        {
            OnEngineStallChanged?.Invoke(newValue);
        }

        public string GetPromptText(GameObject interactor)
        {
            if (buoyancyController != null && buoyancyController.IsCapsized.Value)
            {
                return "Лодка перевёрнута!";
            }

            if (IsLocalPlayerPiloting)
            {
                return IsEngineStalled.Value
                    ? "[R/ЛКМ] Дёрнуть стартер | [E] Покинуть руль"
                    : "[E] Покинуть руль «Казанки-М»";
            }

            if (HasPilot)
            {
                return "Руль занят";
            }

            return HasMotorUpgrade.Value
                ? "[E] Встать за руль «Казанки-М» (Мотор + Вёсла + Прожектор [F])"
                : "[E] Сесть за вёсла «Казанки-М» (ЛКМ/ПКМ — гребля)";
        }

        public bool CanInteract(GameObject interactor)
        {
            if (!IsSpawned || interactor == null)
            {
                return false;
            }

            if (buoyancyController != null && buoyancyController.IsCapsized.Value)
            {
                return false;
            }

            return !HasPilot || IsLocalPlayerPiloting;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            NetworkObject netObj = interactor.GetComponent<NetworkObject>();
            if (netObj == null)
            {
                return;
            }

            if (IsLocalPlayerPiloting)
            {
                RequestLeaveHelmServerRpc(netObj.OwnerClientId);
            }
            else
            {
                RequestBoardHelmServerRpc(netObj.OwnerClientId);
            }
        }

        #endregion

        private void CreateInputActions()
        {
            _throttleSteerAction = new InputAction("BoatThrottleSteer", InputActionType.Value);
            _throttleSteerAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            _throttleSteerAction.AddBinding("<Gamepad>/leftStick");

            _leftOarAction = new InputAction("BoatLeftOar", InputActionType.Button);
            _leftOarAction.AddBinding("<Mouse>/leftButton");
            _leftOarAction.AddBinding("<Gamepad>/leftTrigger");

            _rightOarAction = new InputAction("BoatRightOar", InputActionType.Button);
            _rightOarAction.AddBinding("<Mouse>/rightButton");
            _rightOarAction.AddBinding("<Gamepad>/rightTrigger");

            _spotlightAction = new InputAction("BoatSpotlight", InputActionType.Button);
            _spotlightAction.AddBinding("<Keyboard>/f");
            _spotlightAction.AddBinding("<Gamepad>/dpad/up");

            _exitHelmAction = new InputAction("BoatExitHelm", InputActionType.Button);
            _exitHelmAction.AddBinding("<Keyboard>/e");
            _exitHelmAction.AddBinding("<Gamepad>/buttonWest");

            _starterPullAction = new InputAction("BoatStarterPull", InputActionType.Button);
            _starterPullAction.AddBinding("<Keyboard>/r");
            _starterPullAction.AddBinding("<Gamepad>/buttonNorth");
        }

        private void SetLocalPilotInputActive(bool active)
        {
            if (active)
            {
                _throttleSteerAction?.Enable();
                _leftOarAction?.Enable();
                _rightOarAction?.Enable();
                _spotlightAction?.Enable();
                _exitHelmAction?.Enable();
                _starterPullAction?.Enable();
            }
            else
            {
                _throttleSteerAction?.Disable();
                _leftOarAction?.Disable();
                _rightOarAction?.Disable();
                _spotlightAction?.Disable();
                _exitHelmAction?.Disable();
                _starterPullAction?.Disable();
            }
        }

        private void DisposeInputActions()
        {
            _throttleSteerAction?.Dispose();
            _leftOarAction?.Dispose();
            _rightOarAction?.Dispose();
            _spotlightAction?.Dispose();
            _exitHelmAction?.Dispose();
            _starterPullAction?.Dispose();
        }
    }
}

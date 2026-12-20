using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Networking;

namespace ZaoLastCatch.Player
{
    public enum InventorySlotType
    {
        FishingRod = 0,
        Flashlight = 1,
        ConsumableOrDefib = 2,
        EmptyHands = 3
    }

    /// <summary>
    /// Responsive client-authoritative First-Person Player Controller (Unity 6 + New Input System + NGO 2.2).
    /// Supports WASD/Gamepad movement, sprint with stamina, jump, crouch, headbob, sensitivity/FOV,
    /// 3+1 inventory slots (Rod, Flashlight, Consumable/Defib + Hands), and E-key IInteractable raycast.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonPlayerController : NetworkBehaviour
    {
        [Header("Movement Settings")]
        [SerializeField] private float walkSpeed = 4.5f;
        [SerializeField] private float sprintSpeed = 6.8f;
        [SerializeField] private float crouchSpeed = 2.3f;
        [SerializeField] private float jumpHeight = 1.1f;
        [SerializeField] private float gravity = -22f;
        [SerializeField] private float standingHeight = 1.8f;
        [SerializeField] private float crouchHeight = 1.1f;

        [Header("Stamina Settings")]
        [SerializeField] private float maxStamina = 100f;
        [SerializeField] private float sprintStaminaCostPerSec = 18f;
        [SerializeField] private float jumpStaminaCost = 15f;
        [SerializeField] private float staminaRegenPerSec = 22f;
        [SerializeField] private float staminaRegenDelay = 1.2f;
        [SerializeField] private float exhaustedLockDuration = 2.5f;

        [Header("Camera & Headbob")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private float mouseSensitivity = 0.14f;
        [SerializeField] private float gamepadSensitivity = 135f;
        [SerializeField] private float minPitch = -82f;
        [SerializeField] private float maxPitch = 82f;
        [SerializeField] private bool invertY;
        [SerializeField] private float headbobFrequency = 9.5f;
        [SerializeField] private float headbobAmplitude = 0.045f;
        [SerializeField] private float standingCameraY = 1.62f;
        [SerializeField] private float crouchCameraY = 0.95f;

        [Header("Inventory & Equipment")]
        [SerializeField] private Light flashlightLight;
        [SerializeField] private bool hasDefibrillatorInSlot2;

        [Header("Interaction")]
        [SerializeField] private float interactDistance = 2.4f;
        [SerializeField] private LayerMask interactLayerMask = ~0;

        public NetworkVariable<int> ActiveSlotIndex { get; } = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public NetworkVariable<bool> IsFlashlightOn { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public Camera PlayerCamera => playerCamera;
        public Transform CameraPivot => cameraPivot;
        public float StaminaNormalized => Mathf.Clamp01(_currentStamina / Mathf.Max(1f, maxStamina));
        public bool IsExhausted => _exhaustedTimer > 0f;
        public bool IsCrouching => _isCrouching;
        public bool IsSprinting => _isSprinting;
        public bool IsFishingRodEquipped => ActiveSlotIndex.Value == (int)InventorySlotType.FishingRod;
        public bool HasDefibrillatorEquipped => hasDefibrillatorInSlot2 && ActiveSlotIndex.Value == (int)InventorySlotType.ConsumableOrDefib;
        public IInteractable CurrentInteractable => _currentInteractable;
        public string CurrentPromptText => _currentPromptText;
        public float InteractHoldProgress => _interactHoldDuration > 0.01f
            ? Mathf.Clamp01(_interactHoldTimer / _interactHoldDuration)
            : 0f;

        public bool IsMovementLocked => _movementLocked || (_healthAndRagdoll != null && _healthAndRagdoll.IsIncapacitated);

        public event Action<int> OnSlotChanged;
        public event Action<string> OnInteractPromptChanged;

        private CharacterController _cc;
        private PlayerHealthAndRagdoll _healthAndRagdoll;
        private PlayerCarryController _carryController;
        private DeckRelativeSync _deckRelativeSync;

        private float _pitch;
        private float _verticalVelocity;
        private float _currentStamina;
        private float _staminaRegenDelayTimer;
        private float _exhaustedTimer;
        private float _headbobTimer;
        private bool _isCrouching;
        private bool _isSprinting;
        private bool _movementLocked;
        private Vector3 _pendingExternalDisplacement;

        private IInteractable _currentInteractable;
        private string _currentPromptText = string.Empty;
        private float _interactHoldTimer;
        private float _interactHoldDuration;

        // New Input System actions (self-contained defaults for Keyboard/Mouse + Gamepad).
        private InputAction _moveAction;
        private InputAction _lookMouseAction;
        private InputAction _lookStickAction;
        private InputAction _sprintAction;
        private InputAction _jumpAction;
        private InputAction _crouchAction;
        private InputAction _interactAction;
        private InputAction _flashlightAction;
        private InputAction _slot1Action;
        private InputAction _slot2Action;
        private InputAction _slot3Action;
        private InputAction _slot4Action;
        private InputAction _scrollAction;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();
            _carryController = GetComponent<PlayerCarryController>();
            _deckRelativeSync = GetComponent<DeckRelativeSync>();

            if (playerCamera == null)
            {
                playerCamera = GetComponentInChildren<Camera>();
            }

            if (cameraPivot == null && playerCamera != null)
            {
                cameraPivot = playerCamera.transform;
            }

            _currentStamina = maxStamina;
            CreateInputActions();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            IsFlashlightOn.OnValueChanged += HandleFlashlightChanged;
            ActiveSlotIndex.OnValueChanged += HandleSlotChanged;

            if (flashlightLight != null)
            {
                flashlightLight.enabled = IsFlashlightOn.Value;
            }

            if (IsOwner)
            {
                EnableInputActions();
                SetLocalCameraActive(true);
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                SetLocalCameraActive(false);
            }
        }

        public override void OnNetworkDespawn()
        {
            IsFlashlightOn.OnValueChanged -= HandleFlashlightChanged;
            ActiveSlotIndex.OnValueChanged -= HandleSlotChanged;

            if (IsOwner)
            {
                DisableInputActions();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            DisposeInputActions();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            HandleLookInput();
            HandleSlotInput();
            HandleFlashlightInput();
            HandleMovement();
            HandleHeadbob();
            HandleInteractionRaycast();
        }

        /// <summary>
        /// Adds an external world-space displacement to be applied on the next movement step
        /// (used by Repka chain pull and dual-carry anti-stretch).
        /// </summary>
        public void AddExternalDisplacement(Vector3 worldDisplacement)
        {
            _pendingExternalDisplacement += worldDisplacement;
        }

        public void SetMovementLocked(bool locked)
        {
            _movementLocked = locked;
            if (locked)
            {
                _verticalVelocity = 0f;
            }
        }

        public void SetSensitivity(float mouseSens, float gamepadSens, bool invertVertical)
        {
            mouseSensitivity = Mathf.Max(0.01f, mouseSens);
            gamepadSensitivity = Mathf.Max(10f, gamepadSens);
            invertY = invertVertical;
        }

        public void SetFieldOfView(float fov)
        {
            if (playerCamera != null)
            {
                playerCamera.fieldOfView = Mathf.Clamp(fov, 60f, 105f);
            }
        }

        public void SelectSlot(int slotIndex)
        {
            if (!IsOwner)
            {
                return;
            }

            int clamped = Mathf.Clamp(slotIndex, 0, 3);
            if (ActiveSlotIndex.Value != clamped)
            {
                ActiveSlotIndex.Value = clamped;
            }
        }

        private void HandleLookInput()
        {
            if (Cursor.lockState != CursorLockMode.Locked && !_lookStickAction.IsPressed())
            {
                return;
            }

            Vector2 mouseDelta = _lookMouseAction.ReadValue<Vector2>() * mouseSensitivity;
            Vector2 stickDelta = _lookStickAction.ReadValue<Vector2>() * (gamepadSensitivity * Time.deltaTime);
            Vector2 totalLook = mouseDelta + stickDelta;

            float ySign = invertY ? 1f : -1f;
            _pitch = Mathf.Clamp(_pitch + totalLook.y * ySign, minPitch, maxPitch);

            if (!IsMovementLocked)
            {
                transform.Rotate(0f, totalLook.x, 0f, Space.World);
            }

            if (cameraPivot != null)
            {
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        private void HandleMovement()
        {
            if (!_cc.enabled)
            {
                _pendingExternalDisplacement = Vector3.zero;
                return;
            }

            if (_exhaustedTimer > 0f)
            {
                _exhaustedTimer -= Time.deltaTime;
            }

            if (IsMovementLocked)
            {
                if (_pendingExternalDisplacement.sqrMagnitude > 1e-6f)
                {
                    _cc.Move(_pendingExternalDisplacement);
                    _pendingExternalDisplacement = Vector3.zero;
                }
                return;
            }

            Vector2 moveInput = _moveAction.ReadValue<Vector2>();
            bool hasMoveInput = moveInput.sqrMagnitude > 0.01f;

            _isCrouching = _crouchAction.IsPressed();
            float targetHeight = _isCrouching ? crouchHeight : standingHeight;
            if (!Mathf.Approximately(_cc.height, targetHeight))
            {
                _cc.height = Mathf.Lerp(_cc.height, targetHeight, Time.deltaTime * 12f);
                _cc.center = new Vector3(0f, _cc.height * 0.5f, 0f);
            }

            bool wantsSprint = _sprintAction.IsPressed() && hasMoveInput && !_isCrouching && _exhaustedTimer <= 0f;
            _isSprinting = wantsSprint && _currentStamina > 0.5f;

            if (_isSprinting)
            {
                float drainMult = (_carryController != null && _carryController.IsCarrying) ? 1.5f : 1f;
                ConsumeStamina(sprintStaminaCostPerSec * drainMult * Time.deltaTime);
            }
            else
            {
                RegenerateStamina();
            }

            float speed = _isCrouching ? crouchSpeed : (_isSprinting ? sprintSpeed : walkSpeed);
            if (_carryController != null && _carryController.IsCarrying)
            {
                speed *= _carryController.CarrySpeedMultiplier;
            }

            Vector3 moveDir = (transform.right * moveInput.x + transform.forward * moveInput.y);
            if (moveDir.sqrMagnitude > 1f)
            {
                moveDir.Normalize();
            }

            if (_cc.isGrounded)
            {
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = -2f;
                }

                bool canJump = !_isCrouching && (_carryController == null || !_carryController.IsCarrying);
                if (canJump && _jumpAction.WasPressedThisFrame() && _currentStamina >= jumpStaminaCost)
                {
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                    ConsumeStamina(jumpStaminaCost);
                }
            }

            _verticalVelocity += gravity * Time.deltaTime;

            Vector3 frameDisplacement = (moveDir * speed + Vector3.up * _verticalVelocity) * Time.deltaTime;
            frameDisplacement += _pendingExternalDisplacement;
            _pendingExternalDisplacement = Vector3.zero;

            _cc.Move(frameDisplacement);

            if (_deckRelativeSync != null && _deckRelativeSync.IsOnBoat.Value)
            {
                _deckRelativeSync.CommitOwnerDeckAnchor();
            }
        }

        private void HandleHeadbob()
        {
            if (cameraPivot == null)
            {
                return;
            }

            float targetY = _isCrouching ? crouchCameraY : standingCameraY;
            Vector3 localPos = cameraPivot.localPosition;

            if (!IsMovementLocked && _cc.enabled && _cc.isGrounded && _moveAction.ReadValue<Vector2>().sqrMagnitude > 0.05f)
            {
                float bobSpeed = _isSprinting ? headbobFrequency * 1.35f : (_isCrouching ? headbobFrequency * 0.65f : headbobFrequency);
                _headbobTimer += Time.deltaTime * bobSpeed;
                float bobOffset = Mathf.Sin(_headbobTimer) * headbobAmplitude;
                localPos.y = Mathf.Lerp(localPos.y, targetY + bobOffset, Time.deltaTime * 14f);
            }
            else
            {
                _headbobTimer = 0f;
                localPos.y = Mathf.Lerp(localPos.y, targetY, Time.deltaTime * 10f);
            }

            cameraPivot.localPosition = localPos;
        }

        private void HandleSlotInput()
        {
            if (_slot1Action.WasPressedThisFrame()) SelectSlot(0);
            else if (_slot2Action.WasPressedThisFrame()) SelectSlot(1);
            else if (_slot3Action.WasPressedThisFrame()) SelectSlot(2);
            else if (_slot4Action.WasPressedThisFrame()) SelectSlot(3);

            Vector2 scroll = _scrollAction.ReadValue<Vector2>();
            if (Mathf.Abs(scroll.y) > 0.1f)
            {
                int dir = scroll.y > 0f ? -1 : 1;
                int next = (ActiveSlotIndex.Value + dir + 4) % 4;
                SelectSlot(next);
            }
        }

        private void HandleFlashlightInput()
        {
            if (_flashlightAction.WasPressedThisFrame())
            {
                IsFlashlightOn.Value = !IsFlashlightOn.Value;
            }
        }

        private void HandleInteractionRaycast()
        {
            IInteractable found = null;
            string prompt = string.Empty;

            if (!IsMovementLocked && playerCamera != null)
            {
                Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, interactDistance, interactLayerMask, QueryTriggerInteraction.Collide))
                {
                    IInteractable candidate = hit.collider.GetComponentInParent<IInteractable>();
                    if (candidate != null && candidate.CanInteract(gameObject))
                    {
                        found = candidate;
                        prompt = candidate.GetPromptText(gameObject);
                    }
                }
            }

            if (found != _currentInteractable)
            {
                _currentInteractable = found;
                _interactHoldTimer = 0f;
                _interactHoldDuration = found != null ? found.InteractionHoldDuration : 0f;
            }

            if (_currentPromptText != prompt)
            {
                _currentPromptText = prompt;
                OnInteractPromptChanged?.Invoke(_currentPromptText);
            }

            if (_currentInteractable == null)
            {
                return;
            }

            if (_interactHoldDuration <= 0.01f)
            {
                if (_interactAction.WasPressedThisFrame())
                {
                    _currentInteractable.Interact(gameObject);
                }
            }
            else
            {
                if (_interactAction.IsPressed())
                {
                    _interactHoldTimer += Time.deltaTime;
                    if (_interactHoldTimer >= _interactHoldDuration)
                    {
                        _interactHoldTimer = 0f;
                        _currentInteractable.Interact(gameObject);
                    }
                }
                else
                {
                    _interactHoldTimer = 0f;
                }
            }
        }

        private void ConsumeStamina(float amount)
        {
            _currentStamina = Mathf.Max(0f, _currentStamina - amount);
            _staminaRegenDelayTimer = staminaRegenDelay;

            if (_currentStamina <= 0f)
            {
                _exhaustedTimer = exhaustedLockDuration;
            }
        }

        private void RegenerateStamina()
        {
            if (_staminaRegenDelayTimer > 0f)
            {
                _staminaRegenDelayTimer -= Time.deltaTime;
                return;
            }

            _currentStamina = Mathf.Min(maxStamina, _currentStamina + staminaRegenPerSec * Time.deltaTime);
        }

        private void HandleFlashlightChanged(bool previousValue, bool newValue)
        {
            if (flashlightLight != null)
            {
                flashlightLight.enabled = newValue;
            }
        }

        private void HandleSlotChanged(int previousValue, int newValue)
        {
            OnSlotChanged?.Invoke(newValue);
        }

        private void SetLocalCameraActive(bool active)
        {
            if (playerCamera != null)
            {
                playerCamera.enabled = active;
                AudioListener listener = playerCamera.GetComponent<AudioListener>();
                if (listener != null)
                {
                    listener.enabled = active;
                }
            }

            if (IsOwner)
            {
                GameObject lobbyCam = GameObject.Find("LobbyOverviewCamera");
                if (lobbyCam != null)
                {
                    Camera cam = lobbyCam.GetComponent<Camera>();
                    if (cam != null) cam.enabled = !active;
                    AudioListener lobbyListener = lobbyCam.GetComponent<AudioListener>();
                    if (lobbyListener != null) lobbyListener.enabled = !active;
                }
            }
        }

        private void CreateInputActions()
        {
            _moveAction = new InputAction("Move", InputActionType.Value);
            _moveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            _moveAction.AddBinding("<Gamepad>/leftStick");

            _lookMouseAction = new InputAction("LookMouse", InputActionType.Value, "<Mouse>/delta");
            _lookStickAction = new InputAction("LookStick", InputActionType.Value, "<Gamepad>/rightStick");

            _sprintAction = new InputAction("Sprint", InputActionType.Button);
            _sprintAction.AddBinding("<Keyboard>/leftShift");
            _sprintAction.AddBinding("<Gamepad>/leftStickPress");

            _jumpAction = new InputAction("Jump", InputActionType.Button);
            _jumpAction.AddBinding("<Keyboard>/space");
            _jumpAction.AddBinding("<Gamepad>/buttonSouth");

            _crouchAction = new InputAction("Crouch", InputActionType.Button);
            _crouchAction.AddBinding("<Keyboard>/leftCtrl");
            _crouchAction.AddBinding("<Keyboard>/c");
            _crouchAction.AddBinding("<Gamepad>/buttonEast");

            _interactAction = new InputAction("Interact", InputActionType.Button);
            _interactAction.AddBinding("<Keyboard>/e");
            _interactAction.AddBinding("<Gamepad>/buttonWest");

            _flashlightAction = new InputAction("Flashlight", InputActionType.Button);
            _flashlightAction.AddBinding("<Keyboard>/f");
            _flashlightAction.AddBinding("<Gamepad>/dpad/down");

            _slot1Action = new InputAction("Slot1", InputActionType.Button, "<Keyboard>/1");
            _slot2Action = new InputAction("Slot2", InputActionType.Button, "<Keyboard>/2");
            _slot3Action = new InputAction("Slot3", InputActionType.Button, "<Keyboard>/3");
            _slot4Action = new InputAction("Slot4", InputActionType.Button, "<Keyboard>/4");
            _scrollAction = new InputAction("Scroll", InputActionType.Value, "<Mouse>/scroll");
        }

        private void EnableInputActions()
        {
            _moveAction?.Enable();
            _lookMouseAction?.Enable();
            _lookStickAction?.Enable();
            _sprintAction?.Enable();
            _jumpAction?.Enable();
            _crouchAction?.Enable();
            _interactAction?.Enable();
            _flashlightAction?.Enable();
            _slot1Action?.Enable();
            _slot2Action?.Enable();
            _slot3Action?.Enable();
            _slot4Action?.Enable();
            _scrollAction?.Enable();
        }

        private void DisableInputActions()
        {
            _moveAction?.Disable();
            _lookMouseAction?.Disable();
            _lookStickAction?.Disable();
            _sprintAction?.Disable();
            _jumpAction?.Disable();
            _crouchAction?.Disable();
            _interactAction?.Disable();
            _flashlightAction?.Disable();
            _slot1Action?.Disable();
            _slot2Action?.Disable();
            _slot3Action?.Disable();
            _slot4Action?.Disable();
            _scrollAction?.Disable();
        }

        private void DisposeInputActions()
        {
            _moveAction?.Dispose();
            _lookMouseAction?.Dispose();
            _lookStickAction?.Dispose();
            _sprintAction?.Dispose();
            _jumpAction?.Dispose();
            _crouchAction?.Dispose();
            _interactAction?.Dispose();
            _flashlightAction?.Dispose();
            _slot1Action?.Dispose();
            _slot2Action?.Dispose();
            _slot3Action?.Dispose();
            _slot4Action?.Dispose();
            _scrollAction?.Dispose();
        }
    }
}

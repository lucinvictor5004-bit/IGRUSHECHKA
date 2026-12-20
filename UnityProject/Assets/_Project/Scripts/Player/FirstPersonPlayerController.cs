using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Core.Configs;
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
    /// Step 2 First-Person Player Controller (Unity 6 LTS + CharacterController + New Input System + NGO 2.2).
    /// - Zero magic numbers: driven by PlayerMovementConfigSO.
    /// - Raw mouse delta (no acceleration) + gamepad deadzone (0.15), strict pitch clamp (+/-85 deg).
    /// - Crisp ground acceleration/deceleration (no ice), air control, coyote time, jump input buffer,
    ///   smooth crouch with SphereCast ceiling check, slopes (45 deg), steps (0.4m).
    /// - Dynamic FOV (60..110 deg + sprint boost), toggleable headbob, fall-speed landing recoil dip.
    /// - Hard P0-1 fix: owner body placed on LocalPlayerBody layer + ShadowsOnly; ViewModel rendered via URP Overlay camera.
    /// - Remote players display synced 3rd-person character model from PlayerNetworkRegistry + PlayerCharacterAnimator.
    /// - Works seamlessly in both NGO Host/Client sessions and local offline playground testing.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonPlayerController : NetworkBehaviour
    {
        [Header("Configuration (SO)")]
        [SerializeField] private PlayerMovementConfigSO movementConfig;

        [Header("Camera & ViewModel References")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private FirstPersonViewModelController viewModelController;
        [SerializeField] private InteractableHighlighter interactableHighlighter;
        [SerializeField] private Transform characterVisualsRoot;

        [Header("Equipment & Interaction")]
        [SerializeField] private Light flashlightLight;
        [SerializeField] private bool hasDefibrillatorInSlot2;
        [SerializeField] private LayerMask interactLayerMask = ~0;
        [SerializeField] private LayerMask ceilingCheckMask = ~0;

        [Header("Offline / Solo Test Support")]
        [Tooltip("Allows local control when the player is placed in a scene without an active NetworkManager session.")]
        [SerializeField] private bool allowOfflineControl = true;

        public NetworkVariable<int> ActiveSlotIndex { get; } = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public NetworkVariable<bool> IsFlashlightOn { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public PlayerMovementConfigSO Config => movementConfig;
        public Camera PlayerCamera => playerCamera;
        public Transform CameraPivot => cameraPivot;
        public FirstPersonViewModelController ViewModel => viewModelController;
        public InteractableHighlighter Highlighter => interactableHighlighter;

        public bool IsLocalControlActive => IsSpawned ? IsOwner : allowOfflineControl;
        public int ActiveSlot => IsSpawned ? ActiveSlotIndex.Value : _offlineSlotIndex;
        public bool FlashlightEnabled => IsSpawned ? IsFlashlightOn.Value : _offlineFlashlightOn;

        public float StaminaNormalized => movementConfig != null
            ? Mathf.Clamp01(_currentStamina / Mathf.Max(1f, movementConfig.maxStamina))
            : 1f;
        public bool IsExhausted => _exhaustedTimer > 0f;
        public bool IsCrouching => _isCrouching;
        public bool IsSprinting => _isSprinting;
        public bool IsGrounded => _cc != null && _cc.isGrounded;
        public bool IsSwimming => _isSwimming;
        private bool _isSwimming;
        public float HorizontalSpeed => new Vector2(_horizontalVelocity.x, _horizontalVelocity.z).magnitude;
        public float NormalizedMoveSpeed => movementConfig != null
            ? Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.1f, movementConfig.sprintSpeed))
            : 0f;
        public float VerticalVelocity => _verticalVelocity;
        public float CurrentPitch => _pitch;
        public float CurrentFov => playerCamera != null ? playerCamera.fieldOfView : (movementConfig != null ? movementConfig.baseFov : 80f);
        public Vector2 LastLookDelta => _lastLookDelta;
        public Vector2 LocalMoveInput => _lastMoveInput;
        public bool IsEmoteWaving => _emoteWaveTimer > 0f;
        public bool EnableHeadbob { get; set; } = true;

        public bool IsFishingRodEquipped => ActiveSlot == (int)InventorySlotType.FishingRod;
        public bool HasDefibrillatorEquipped => hasDefibrillatorInSlot2 && ActiveSlot == (int)InventorySlotType.ConsumableOrDefib;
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
        private PlayerCharacterAnimator _characterAnimator;

        private float _mouseSensitivity;
        private float _gamepadSensitivity;
        private bool _invertY;
        private float _baseFov;

        private float _pitch;
        private Vector3 _horizontalVelocity;
        private float _verticalVelocity;
        private float _coyoteTimer;
        private float _jumpBufferTimer;
        private bool _wasGrounded;
        private float _airbornePeakDownSpeed;
        private float _landRecoilOffset;

        private float _currentStamina;
        private float _staminaRegenDelayTimer;
        private float _exhaustedTimer;
        private float _headbobTimer;
        private bool _isCrouching;
        private bool _isSprinting;
        private bool _movementLocked;
        private Vector3 _pendingExternalDisplacement;
        private Vector2 _lastLookDelta;
        private Vector2 _lastMoveInput;
        private float _emoteWaveTimer;

        private int _offlineSlotIndex;
        private bool _offlineFlashlightOn;
        private bool _offlineInitialized;
        private int _activeCharacterModelIndex = -1;
        private bool _subscribedToRoster;

        private IInteractable _currentInteractable;
        private GameObject _currentInteractableRoot;
        private string _currentPromptText = string.Empty;
        private float _interactHoldTimer;
        private float _interactHoldDuration;

        // New Input System actions (Keyboard/Mouse + Gamepad).
        private InputAction _moveAction;
        private InputAction _lookMouseAction;
        private InputAction _lookStickAction;
        private InputAction _sprintAction;
        private InputAction _jumpAction;
        private InputAction _crouchAction;
        private InputAction _interactAction;
        private InputAction _flashlightAction;
        private InputAction _emoteWaveAction;
        private InputAction _slot1Action;
        private InputAction _slot2Action;
        private InputAction _slot3Action;
        private InputAction _slot4Action;
        private InputAction _scrollAction;

        private void Awake()
        {
            EnsureConfig();

            _cc = GetComponent<CharacterController>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();
            _carryController = GetComponent<PlayerCarryController>();
            _deckRelativeSync = GetComponent<DeckRelativeSync>();
            _characterAnimator = GetComponent<PlayerCharacterAnimator>();

            if (playerCamera == null)
            {
                Camera[] cams = GetComponentsInChildren<Camera>(includeInactive: true);
                for (int i = 0; i < cams.Length; i++)
                {
                    if (cams[i] != null && cams[i].name != "FirstPersonArmsCamera")
                    {
                        playerCamera = cams[i];
                        break;
                    }
                }
            }

            if (cameraPivot == null && playerCamera != null)
            {
                cameraPivot = playerCamera.transform;
            }

            if (viewModelController == null)
            {
                viewModelController = GetComponentInChildren<FirstPersonViewModelController>(includeInactive: true);
            }

            if (interactableHighlighter == null)
            {
                interactableHighlighter = GetComponent<InteractableHighlighter>();
                if (interactableHighlighter == null)
                {
                    interactableHighlighter = gameObject.AddComponent<InteractableHighlighter>();
                }
            }

            if (characterVisualsRoot == null)
            {
                Transform found = transform.Find("CharacterVisuals");
                if (found != null)
                {
                    characterVisualsRoot = found;
                }
            }

            ApplyCharacterControllerGeometry();
            LoadSettingsFromSave();

            _currentStamina = movementConfig.maxStamina;
            CreateInputActions();
        }

        private void Start()
        {
            // Offline / playground initialization when not spawned by NetworkManager
            if (!IsSpawned && allowOfflineControl && (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening))
            {
                InitializeLocalOwnerMode(isLocalOwner: true);
                _offlineInitialized = true;
            }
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

            InitializeLocalOwnerMode(IsOwner);
            TrySubscribeCharacterRoster();
            RefreshCharacterModelFromRoster();

            // Client-authoritative spawn placement: guarantee every joining friend starts ON TOP of the pier deck!
            if (IsOwner)
            {
                GameObject sp = GameObject.Find("PlayerSpawnPoint");
                if (sp != null)
                {
                    int slot = (int)(OwnerClientId % 6UL);
                    float offsetX = (slot == 0) ? 0f : ((slot % 2 == 1 ? 1f : -1f) * (1.25f * ((slot + 1) / 2)));
                    float offsetZ = (slot >= 3) ? -1.1f : 0f;
                    TeleportTo(sp.transform.position + new Vector3(offsetX, 0.35f, offsetZ), sp.transform.rotation);
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            IsFlashlightOn.OnValueChanged -= HandleFlashlightChanged;
            ActiveSlotIndex.OnValueChanged -= HandleSlotChanged;
            UnsubscribeCharacterRoster();

            if (IsOwner)
            {
                DisableInputActions();
                interactableHighlighter?.ClearHighlight();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            UnsubscribeCharacterRoster();
            interactableHighlighter?.ClearHighlight();
            DisposeInputActions();
            base.OnDestroy();
        }

        private void Update()
        {
            if (IsSpawned)
            {
                if (!_subscribedToRoster && PlayerNetworkRegistry.Instance != null)
                {
                    TrySubscribeCharacterRoster();
                    RefreshCharacterModelFromRoster();
                }

                if (!IsOwner)
                {
                    return;
                }
            }
            else
            {
                if (!allowOfflineControl || !_offlineInitialized)
                {
                    return;
                }
            }

            if (_emoteWaveTimer > 0f)
            {
                _emoteWaveTimer = Mathf.Max(0f, _emoteWaveTimer - Time.deltaTime);
            }

            if (_emoteWaveAction != null && _emoteWaveAction.WasPressedThisFrame())
            {
                _emoteWaveTimer = 2.0f;
            }

            HandleLookInput();
            HandleSlotInput();
            HandleFlashlightInput();
            HandleMovement();
            HandleCameraEffects();
            HandleInteractionRaycast();
        }

        #region Public API

        /// <summary>
        /// Adds an external world-space displacement applied on the next CharacterController.Move step
        /// (used by Repka chain pull and dual-carry anti-stretch).
        /// </summary>
        public void AddExternalDisplacement(Vector3 worldDisplacement)
        {
            _pendingExternalDisplacement += worldDisplacement;
        }

        /// <summary>
        /// Safely teleports the player by toggling CharacterController around the position update.
        /// </summary>
        public void TeleportTo(Vector3 worldPosition, Quaternion worldRotation)
        {
            bool wasEnabled = _cc != null && _cc.enabled;
            if (_cc != null) _cc.enabled = false;
            transform.SetPositionAndRotation(worldPosition, worldRotation);
            _horizontalVelocity = Vector3.zero;
            _verticalVelocity = 0f;
            if (_cc != null) _cc.enabled = wasEnabled;
        }

        public void SetMovementLocked(bool locked)
        {
            _movementLocked = locked;
            if (locked)
            {
                _horizontalVelocity = Vector3.zero;
                _verticalVelocity = 0f;
            }
        }

        public void SetSensitivity(float mouseSens, float gamepadSens, bool invertVertical)
        {
            _mouseSensitivity = Mathf.Max(0.01f, mouseSens);
            _gamepadSensitivity = Mathf.Max(10f, gamepadSens);
            _invertY = invertVertical;
        }

        public void SetFieldOfView(float fov)
        {
            EnsureConfig();
            _baseFov = Mathf.Clamp(fov, movementConfig.minFov, movementConfig.maxFov);
            if (playerCamera != null)
            {
                playerCamera.fieldOfView = _baseFov;
            }
        }

        public void SetHeadbobEnabled(bool enabled)
        {
            EnableHeadbob = enabled;
        }

        public void SelectSlot(int slotIndex)
        {
            if (!IsLocalControlActive)
            {
                return;
            }

            int clamped = Mathf.Clamp(slotIndex, 0, 3);
            if (IsSpawned)
            {
                if (ActiveSlotIndex.Value != clamped)
                {
                    ActiveSlotIndex.Value = clamped;
                }
            }
            else if (_offlineSlotIndex != clamped)
            {
                _offlineSlotIndex = clamped;
                OnSlotChanged?.Invoke(clamped);
            }
        }

        /// <summary>
        /// Switches the active 3D character mesh inside CharacterVisuals (0..5) and updates
        /// LocalPlayerBody visibility and PlayerCharacterAnimator bindings.
        /// </summary>
        public void ApplyCharacterModelIndex(int characterIndex)
        {
            if (characterVisualsRoot == null)
            {
                return;
            }

            int childCount = characterVisualsRoot.childCount;
            if (childCount == 0)
            {
                return;
            }

            int clamped = Mathf.Clamp(characterIndex, 0, childCount - 1);
            if (_activeCharacterModelIndex == clamped)
            {
                return;
            }

            _activeCharacterModelIndex = clamped;
            Transform activeChild = null;
            for (int i = 0; i < childCount; i++)
            {
                Transform child = characterVisualsRoot.GetChild(i);
                bool active = i == clamped;
                child.gameObject.SetActive(active);
                if (active)
                {
                    activeChild = child;
                }
            }

            ConfigureBodyVisualsVisibility(IsLocalControlActive);
            if (_characterAnimator != null && activeChild != null)
            {
                _characterAnimator.BindActiveModel(activeChild);
            }
        }

        #endregion

        #region Initialization & P0-1 Visibility Separation

        private void InitializeLocalOwnerMode(bool isLocalOwner)
        {
            ConfigureBodyVisualsVisibility(isLocalOwner);

            if (isLocalOwner)
            {
                EnableInputActions();
                SetLocalCameraActive(true);
                if (playerCamera != null)
                {
                    playerCamera.nearClipPlane = movementConfig.nearClipPlane;
                    playerCamera.fieldOfView = _baseFov;
                }

                if (viewModelController != null)
                {
                    viewModelController.SetConfig(movementConfig);
                    viewModelController.SetActiveForLocalOwner(true, playerCamera);
                }

                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                SetLocalCameraActive(false);
                if (viewModelController != null)
                {
                    viewModelController.SetActiveForLocalOwner(false, playerCamera);
                }
            }

            // Ensure default character model 0 is bound if roster hasn't assigned one yet
            if (_activeCharacterModelIndex < 0)
            {
                ApplyCharacterModelIndex(0);
            }
        }

        /// <summary>
        /// HARD FIX FOR P0-1:
        /// For the local owner, moves CharacterVisuals onto LocalPlayerBody layer (excluded from main camera)
        /// AND forces ShadowCastingMode.ShadowsOnly so the player casts their own shadow while skull/eyes
        /// can NEVER block the 1st-person screen.
        /// For remote players, restores Default layer + normal ShadowCastingMode.On so friends are fully visible.
        /// </summary>
        private void ConfigureBodyVisualsVisibility(bool isLocalOwner)
        {
            if (characterVisualsRoot == null)
            {
                return;
            }

            int targetLayer = isLocalOwner ? ZaoLayerNames.LocalPlayerBodyLayer : 0;
            ZaoLayerNames.SetLayerRecursively(characterVisualsRoot.gameObject, targetLayer);

            Renderer[] renderers = characterVisualsRoot.GetComponentsInChildren<Renderer>(includeInactive: true);
            ShadowCastingMode mode = isLocalOwner ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].shadowCastingMode = mode;
                }
            }

            if (playerCamera != null && isLocalOwner)
            {
                playerCamera.cullingMask &= ~(ZaoLayerNames.LocalPlayerBodyMask | ZaoLayerNames.ViewModelMask);
            }
        }

        private void ApplyCharacterControllerGeometry()
        {
            if (_cc == null || movementConfig == null)
            {
                return;
            }

            _cc.stepOffset = movementConfig.stepOffset;
            _cc.slopeLimit = movementConfig.slopeLimit;
            _cc.radius = movementConfig.controllerRadius;
            _cc.skinWidth = movementConfig.skinWidth;
            _cc.height = movementConfig.standingHeight;
            _cc.center = new Vector3(0f, movementConfig.standingHeight * 0.5f, 0f);
        }

        private void LoadSettingsFromSave()
        {
            _mouseSensitivity = movementConfig.defaultMouseSensitivity;
            _gamepadSensitivity = movementConfig.defaultGamepadSensitivity;
            _baseFov = Mathf.Clamp(movementConfig.baseFov, movementConfig.minFov, movementConfig.maxFov);
            _invertY = false;
            EnableHeadbob = true;

            if (SaveProgressManager.Instance != null && SaveProgressManager.Instance.Data?.settings != null)
            {
                PlayerSettingsSave s = SaveProgressManager.Instance.Data.settings;
                _mouseSensitivity = Mathf.Clamp(s.mouseSensitivity * movementConfig.defaultMouseSensitivity, 0.02f, 0.8f);
                _gamepadSensitivity = Mathf.Clamp(s.gamepadSensitivity * movementConfig.defaultGamepadSensitivity, 30f, 360f);
                _baseFov = Mathf.Clamp(s.fieldOfView, movementConfig.minFov, movementConfig.maxFov);
                _invertY = s.invertY;
                EnableHeadbob = s.enableHeadbob;
            }
        }

        private void EnsureConfig()
        {
            if (movementConfig == null)
            {
                movementConfig = ScriptableObject.CreateInstance<PlayerMovementConfigSO>();
            }
        }

        private void TrySubscribeCharacterRoster()
        {
            if (_subscribedToRoster || PlayerNetworkRegistry.Instance == null)
            {
                return;
            }

            PlayerNetworkRegistry.Instance.OnRosterChanged += RefreshCharacterModelFromRoster;
            _subscribedToRoster = true;
        }

        private void UnsubscribeCharacterRoster()
        {
            if (_subscribedToRoster && PlayerNetworkRegistry.Instance != null)
            {
                PlayerNetworkRegistry.Instance.OnRosterChanged -= RefreshCharacterModelFromRoster;
            }

            _subscribedToRoster = false;
        }

        private void RefreshCharacterModelFromRoster()
        {
            if (!IsSpawned || PlayerNetworkRegistry.Instance == null)
            {
                return;
            }

            if (PlayerNetworkRegistry.Instance.TryGetEntry(OwnerClientId, out PlayerRosterEntry entry))
            {
                ApplyCharacterModelIndex(entry.CharacterIndex);
            }
        }

        #endregion

        #region Look, Movement, Crouch & Jump

        private void HandleLookInput()
        {
            Vector2 rawStick = _lookStickAction != null ? _lookStickAction.ReadValue<Vector2>() : Vector2.zero;
            Vector2 filteredStick = ApplyRadialDeadzone(rawStick, movementConfig.gamepadDeadzone);
            bool usingGamepadLook = filteredStick.sqrMagnitude > 0.0001f;

            if (Cursor.lockState != CursorLockMode.Locked && !usingGamepadLook)
            {
                _lastLookDelta = Vector2.zero;
                return;
            }

            // Raw mouse delta without acceleration or OS smoothing
            Vector2 rawMouseDelta = Vector2.zero;
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                rawMouseDelta = Mouse.current != null
                    ? Mouse.current.delta.ReadValue()
                    : (_lookMouseAction != null ? _lookMouseAction.ReadValue<Vector2>() : Vector2.zero);
            }

            Vector2 mouseLook = rawMouseDelta * _mouseSensitivity;
            Vector2 stickLook = filteredStick * (_gamepadSensitivity * Time.deltaTime);
            Vector2 totalLook = mouseLook + stickLook;
            _lastLookDelta = totalLook;

            float ySign = _invertY ? 1f : -1f;
            _pitch = Mathf.Clamp(_pitch + totalLook.y * ySign, movementConfig.minPitch, movementConfig.maxPitch);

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
                _lastMoveInput = Vector2.zero;
                return;
            }

            float dt = Time.deltaTime;
            if (_exhaustedTimer > 0f)
            {
                _exhaustedTimer = Mathf.Max(0f, _exhaustedTimer - dt);
            }

            if (IsMovementLocked)
            {
                _lastMoveInput = Vector2.zero;
                if (_pendingExternalDisplacement.sqrMagnitude > 1e-6f)
                {
                    _cc.Move(_pendingExternalDisplacement);
                    _pendingExternalDisplacement = Vector3.zero;
                }
                return;
            }

            // 1. Move input with gamepad deadzone support
            Vector2 rawMove = _moveAction != null ? _moveAction.ReadValue<Vector2>() : Vector2.zero;
            Vector2 moveInput = ApplyRadialDeadzone(rawMove, movementConfig.gamepadDeadzone);
            _lastMoveInput = moveInput;
            bool hasMoveInput = moveInput.sqrMagnitude > 0.001f;

            // 2. Smooth Crouch with SphereCast ceiling clearance check before standing up
            bool crouchHeld = _crouchAction != null && _crouchAction.IsPressed();
            if (crouchHeld)
            {
                _isCrouching = true;
            }
            else if (_isCrouching)
            {
                if (HasStandingCeilingClearance())
                {
                    _isCrouching = false;
                }
            }

            float targetHeight = _isCrouching ? movementConfig.crouchHeight : movementConfig.standingHeight;
            if (!Mathf.Approximately(_cc.height, targetHeight))
            {
                _cc.height = Mathf.Lerp(_cc.height, targetHeight, Mathf.Clamp01(dt * movementConfig.crouchTransitionSpeed));
                _cc.center = new Vector3(0f, _cc.height * 0.5f, 0f);
            }

            // 3. Sprint & Stamina
            bool wantsSprint = _sprintAction != null && _sprintAction.IsPressed() && hasMoveInput && !_isCrouching && _exhaustedTimer <= 0f;
            _isSprinting = wantsSprint && _currentStamina > movementConfig.minSprintStaminaThreshold;

            if (_isSprinting)
            {
                float drainMult = (_carryController != null && _carryController.IsCarrying)
                    ? movementConfig.carrySprintStaminaMultiplier
                    : 1f;
                ConsumeStamina(movementConfig.sprintStaminaCost * drainMult * dt);
            }
            else
            {
                RegenerateStamina(dt);
            }

            // 4. Target horizontal speed & crisp acceleration / deceleration (no ice!)
            float maxSpeed = _isCrouching
                ? movementConfig.crouchSpeed
                : (_isSprinting ? movementConfig.sprintSpeed : movementConfig.walkSpeed);

            if (_carryController != null && _carryController.IsCarrying)
            {
                maxSpeed *= _carryController.CarrySpeedMultiplier;
            }

            Vector3 wishDir = transform.right * moveInput.x + transform.forward * moveInput.y;
            if (wishDir.sqrMagnitude > 1f)
            {
                wishDir.Normalize();
            }

            Vector3 targetHorizVel = wishDir * maxSpeed;
            bool groundedNow = _cc.isGrounded;

            if (groundedNow)
            {
                float accel = hasMoveInput ? movementConfig.groundAcceleration : movementConfig.groundDeceleration;
                _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHorizVel, accel * dt);
                _coyoteTimer = movementConfig.coyoteTime;

                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = movementConfig.groundedStickForce;
                }
            }
            else
            {
                float airAccel = movementConfig.groundAcceleration * movementConfig.airControl;
                _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHorizVel, airAccel * dt);
                _coyoteTimer = Mathf.Max(0f, _coyoteTimer - dt);
                if (_verticalVelocity < _airbornePeakDownSpeed)
                {
                    _airbornePeakDownSpeed = _verticalVelocity;
                }
            }

            // 5. Jump Buffer + Coyote Time
            if (_jumpAction != null && _jumpAction.WasPressedThisFrame())
            {
                _jumpBufferTimer = movementConfig.jumpBufferTime;
            }
            else
            {
                _jumpBufferTimer = Mathf.Max(0f, _jumpBufferTimer - dt);
            }

            bool canJump = !_isCrouching && (_carryController == null || !_carryController.IsCarrying);
            if (_jumpBufferTimer > 0f && _coyoteTimer > 0f && canJump && _currentStamina >= movementConfig.jumpStaminaCost)
            {
                _verticalVelocity = Mathf.Sqrt(movementConfig.jumpHeight * -2f * movementConfig.gravity);
                ConsumeStamina(movementConfig.jumpStaminaCost);
                _jumpBufferTimer = 0f;
                _coyoteTimer = 0f;
                _airbornePeakDownSpeed = 0f;
            }

            // 5.5 Real Buoyant Swimming in Water (never fall into the abyss!)
            float waterY = ZaoLastCatch.Boat.WaveHeightProvider.Instance != null
                ? ZaoLastCatch.Boat.WaveHeightProvider.Instance.GetHeightAt(transform.position)
                : 0f;
            bool wasSwimming = _isSwimming;
            if (!_isSwimming && transform.position.y < waterY - 0.72f)
            {
                _isSwimming = true;
                _verticalVelocity *= 0.25f;
                ZaoLastCatch.Audio.AudioManager.Instance?.PlaySfx(ZaoLastCatch.Audio.SfxId.WaterSplashHeavy, transform.position, 0.75f);
            }
            else if (_isSwimming && transform.position.y > waterY - 0.25f && _verticalVelocity > 1.5f)
            {
                _isSwimming = false;
            }

            if (_isSwimming)
            {
                float swimSpeed = _isSprinting ? 5.2f : 3.6f;
                Vector3 swimHoriz = wishDir * swimSpeed;
                _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, swimHoriz, 12f * dt);

                float targetSwimY = waterY - 1.02f;
                bool jumpHeld = _jumpAction != null && _jumpAction.IsPressed();
                bool jumpTapped = _jumpAction != null && _jumpAction.WasPressedThisFrame();

                if (jumpTapped && transform.position.y >= waterY - 1.35f)
                {
                    // Hop cleanly up onto pier, bridge, or boat!
                    _verticalVelocity = 7.4f;
                }
                else if (jumpHeld)
                {
                    _verticalVelocity = Mathf.Lerp(_verticalVelocity, 3.2f, Mathf.Clamp01(dt * 8f));
                }
                else if (crouchHeld)
                {
                    _verticalVelocity = Mathf.Lerp(_verticalVelocity, -2.6f, Mathf.Clamp01(dt * 8f));
                }
                else
                {
                    float depthError = targetSwimY - transform.position.y;
                    float desiredVy = Mathf.Clamp(depthError * 5.5f, -3.5f, 4.5f);
                    _verticalVelocity = Mathf.Lerp(_verticalVelocity, desiredVy, Mathf.Clamp01(dt * 7f));
                }

                // Never sink deeper than 2.4m below surface
                if (transform.position.y < waterY - 2.4f && _verticalVelocity < 0f)
                {
                    _verticalVelocity = 2.5f;
                }

                _coyoteTimer = movementConfig.coyoteTime;
                _airbornePeakDownSpeed = 0f;
            }
            else
            {
                // 6. Gravity & Move
                _verticalVelocity += movementConfig.gravity * dt;
            }

            Vector3 frameDisplacement = (_horizontalVelocity + Vector3.up * _verticalVelocity) * dt;
            frameDisplacement += _pendingExternalDisplacement;
            _pendingExternalDisplacement = Vector3.zero;

            CollisionFlags flags = _cc.Move(frameDisplacement);

            // Prevent ceiling stick when bumping head mid-jump
            if ((flags & CollisionFlags.Above) != 0 && _verticalVelocity > 0f)
            {
                _verticalVelocity = 0f;
            }

            // Landing recoil detection
            bool groundedAfterMove = _cc.isGrounded;
            if (!_wasGrounded && groundedAfterMove)
            {
                float fallSpeed = Mathf.Abs(_airbornePeakDownSpeed);
                if (fallSpeed >= movementConfig.landRecoilMinFallSpeed)
                {
                    float impact01 = Mathf.InverseLerp(
                        movementConfig.landRecoilMinFallSpeed,
                        movementConfig.landRecoilMaxFallSpeed,
                        fallSpeed);
                    _landRecoilOffset = -impact01 * movementConfig.landRecoilDip;
                }

                _airbornePeakDownSpeed = 0f;
            }
            _wasGrounded = groundedAfterMove;

            if (_deckRelativeSync != null && _deckRelativeSync.IsSpawned && _deckRelativeSync.IsOnBoat.Value)
            {
                _deckRelativeSync.CommitOwnerDeckAnchor();
            }
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            // Shed horizontal velocity pushing directly into steep walls so the player doesn't "stick" or slide awkwardly
            if (Mathf.Abs(hit.normal.y) < 0.35f)
            {
                Vector3 wallNormalHoriz = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                float intoWall = Vector3.Dot(_horizontalVelocity, wallNormalHoriz);
                if (intoWall < 0f)
                {
                    _horizontalVelocity -= wallNormalHoriz * intoWall;
                }
            }
        }

        private bool HasStandingCeilingClearance()
        {
            if (_cc == null || movementConfig == null)
            {
                return true;
            }

            float radius = Mathf.Max(0.1f, _cc.radius * 0.92f);
            float castDistance = Mathf.Max(0.05f, movementConfig.standingHeight - radius * 2f + movementConfig.ceilingCheckMargin);
            Vector3 origin = transform.position + Vector3.up * (radius + 0.04f);

            int mask = ceilingCheckMask & ~(ZaoLayerNames.LocalPlayerBodyMask | ZaoLayerNames.ViewModelMask);
            bool blocked = Physics.SphereCast(origin, radius, Vector3.up, out RaycastHit hit, castDistance, mask, QueryTriggerInteraction.Ignore);
            if (blocked && hit.collider != null && hit.collider.transform.IsChildOf(transform))
            {
                return true;
            }

            return !blocked;
        }

        private void HandleCameraEffects()
        {
            float dt = Time.deltaTime;

            // 1. Dynamic FOV (base 60..110 + smooth sprint boost)
            if (playerCamera != null)
            {
                bool boostFov = _isSprinting && HorizontalSpeed > movementConfig.walkSpeed * 0.85f && !IsMovementLocked;
                float targetFov = Mathf.Clamp(
                    _baseFov + (boostFov ? movementConfig.sprintFovBoost : 0f),
                    movementConfig.minFov,
                    movementConfig.maxFov + movementConfig.sprintFovBoost);
                playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, targetFov, Mathf.Clamp01(dt * movementConfig.fovLerpSpeed));
            }

            // 2. Landing recoil recovery + Headbob (toggleable)
            _landRecoilOffset = Mathf.Lerp(_landRecoilOffset, 0f, Mathf.Clamp01(dt * movementConfig.landRecoilRecoverySpeed));

            if (cameraPivot == null)
            {
                return;
            }

            float baseY = _isCrouching ? movementConfig.crouchCameraY : movementConfig.standingCameraY;
            float bobOffsetY = 0f;
            float bobOffsetX = 0f;

            if (EnableHeadbob && !IsMovementLocked && _cc.enabled && _cc.isGrounded && HorizontalSpeed > 0.35f)
            {
                float freqMult = _isSprinting
                    ? movementConfig.sprintHeadbobFreqMultiplier
                    : (_isCrouching ? movementConfig.crouchHeadbobFreqMultiplier : 1f);
                float speedScale = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.1f, movementConfig.walkSpeed));
                _headbobTimer += dt * movementConfig.headbobFreq * freqMult;
                bobOffsetY = Mathf.Sin(_headbobTimer) * movementConfig.headbobAmp * speedScale;
                bobOffsetX = Mathf.Cos(_headbobTimer * 0.5f) * movementConfig.headbobHorizontalAmp * speedScale;
            }
            else
            {
                _headbobTimer = 0f;
            }

            Vector3 localPos = cameraPivot.localPosition;
            float targetX = bobOffsetX;
            float targetY = baseY + bobOffsetY + _landRecoilOffset;
            float smooth = Mathf.Clamp01(dt * movementConfig.cameraPosSmoothSpeed);

            localPos.x = Mathf.Lerp(localPos.x, targetX, smooth);
            localPos.y = Mathf.Lerp(localPos.y, targetY, smooth);
            cameraPivot.localPosition = localPos;
        }

        #endregion

        #region Inventory, Flashlight & Interaction Highlighting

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
                int next = (ActiveSlot + dir + 4) % 4;
                SelectSlot(next);
            }
        }

        private void HandleFlashlightInput()
        {
            if (_flashlightAction.WasPressedThisFrame())
            {
                if (IsSpawned)
                {
                    IsFlashlightOn.Value = !IsFlashlightOn.Value;
                }
                else
                {
                    _offlineFlashlightOn = !_offlineFlashlightOn;
                    if (flashlightLight != null)
                    {
                        flashlightLight.enabled = _offlineFlashlightOn;
                    }
                }
            }
        }

        private void HandleInteractionRaycast()
        {
            IInteractable found = null;
            GameObject foundRoot = null;
            string prompt = string.Empty;

            if (!IsMovementLocked && playerCamera != null)
            {
                int rayMask = interactLayerMask & ~(ZaoLayerNames.LocalPlayerBodyMask | ZaoLayerNames.ViewModelMask);
                Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, movementConfig.interactDistance, rayMask, QueryTriggerInteraction.Collide))
                {
                    IInteractable candidate = hit.collider.GetComponentInParent<IInteractable>();
                    if (candidate != null && candidate.CanInteract(gameObject))
                    {
                        found = candidate;
                        prompt = candidate.GetPromptText(gameObject);
                        if (candidate is Component comp)
                        {
                            foundRoot = comp.gameObject;
                        }
                        else
                        {
                            foundRoot = hit.collider.gameObject;
                        }
                    }
                }
            }

            if (interactableHighlighter != null)
            {
                prompt = interactableHighlighter.UpdateHighlight(foundRoot, found, prompt);
            }

            if (found != _currentInteractable || foundRoot != _currentInteractableRoot)
            {
                _currentInteractable = found;
                _currentInteractableRoot = foundRoot;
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

        #endregion

        #region Stamina, Camera Helpers & Input Lifecycle

        private void ConsumeStamina(float amount)
        {
            _currentStamina = Mathf.Max(0f, _currentStamina - amount);
            _staminaRegenDelayTimer = movementConfig.staminaRegenDelay;

            if (_currentStamina <= 0f)
            {
                _exhaustedTimer = movementConfig.exhaustedLockDuration;
            }
        }

        private void RegenerateStamina(float dt)
        {
            if (_staminaRegenDelayTimer > 0f)
            {
                _staminaRegenDelayTimer -= dt;
                return;
            }

            _currentStamina = Mathf.Min(movementConfig.maxStamina, _currentStamina + movementConfig.staminaRegen * dt);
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

            if (active)
            {
                GameObject lobbyCam = GameObject.Find("LobbyOverviewCamera");
                if (lobbyCam != null)
                {
                    Camera cam = lobbyCam.GetComponent<Camera>();
                    if (cam != null) cam.enabled = false;
                    AudioListener lobbyListener = lobbyCam.GetComponent<AudioListener>();
                    if (lobbyListener != null) lobbyListener.enabled = false;
                }
            }
        }

        private static Vector2 ApplyRadialDeadzone(Vector2 input, float deadzone)
        {
            float mag = input.magnitude;
            if (mag <= deadzone)
            {
                return Vector2.zero;
            }

            float rescaled = Mathf.Clamp01((mag - deadzone) / Mathf.Max(0.001f, 1f - deadzone));
            return (input / mag) * rescaled;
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

            _lookMouseAction = new InputAction("LookMouse", InputActionType.Value, "<Pointer>/delta");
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

            _emoteWaveAction = new InputAction("EmoteWave", InputActionType.Button);
            _emoteWaveAction.AddBinding("<Keyboard>/v");
            _emoteWaveAction.AddBinding("<Gamepad>/dpad/up");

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
            _emoteWaveAction?.Enable();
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
            _emoteWaveAction?.Disable();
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
            _emoteWaveAction?.Dispose();
            _slot1Action?.Dispose();
            _slot2Action?.Dispose();
            _slot3Action?.Dispose();
            _slot4Action?.Dispose();
            _scrollAction?.Dispose();
        }

        #endregion
    }
}

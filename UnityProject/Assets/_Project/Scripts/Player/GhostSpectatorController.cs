using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Audio;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Creatures;
using ZaoLastCatch.Economy;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// Ghost Spectator Mode for downed / sold players (HP <= 0):
    /// - Free-fly spectral camera (WASD + Space/Ctrl + Mouse look) around living teammates ([Tab] cycles target).
    /// - [LMB] Spooky whisper/honk played at the ghost's 3D world position to startle or warn living teammates!
    /// - [E] Spectral ping marker at aimed fish/threat/point (visible glowing cyan beacon for 8s on all clients).
    /// - Automatically returns camera to body upon Defibrillator revive or next shift start.
    /// </summary>
    public class GhostSpectatorController : NetworkBehaviour
    {
        [Header("Ghost Flight Settings")]
        [SerializeField] private float flySpeed = 9.5f;
        [SerializeField] private float fastFlyMultiplier = 1.85f;
        [SerializeField] private float mouseSensitivity = 0.16f;
        [SerializeField] private float maxTetherRadiusFromTeammates = 65f;
        [SerializeField] private Vector2 heightBoundsY = new Vector2(0.8f, 32f);

        [Header("Ghost Abilities")]
        [SerializeField] private float spookyHonkCooldownSeconds = 2.5f;
        [SerializeField] private float spectralPingCooldownSeconds = 2.0f;
        [SerializeField] private float spectralPingLifetimeSeconds = 8.0f;
        [SerializeField] private float spectralPingMaxRange = 60f;

        public bool IsGhostActive { get; private set; }
        public Vector3 GhostWorldPosition => _ghostPos;

        public static event Action<bool> OnLocalGhostModeChanged;
        public static event Action<string, Vector3> OnSpectralPingReceived;

        private FirstPersonPlayerController _fpController;
        private PlayerHealthAndRagdoll _healthAndRagdoll;
        private Camera _playerCamera;
        private Transform _originalCamParent;
        private Vector3 _originalCamLocalPos;
        private Quaternion _originalCamLocalRot;

        private Vector3 _ghostPos;
        private float _ghostYaw;
        private float _ghostPitch;
        private int _spectateTargetIndex;
        private float _nextHonkTime;
        private float _nextPingTime;

        private InputAction _moveAction;
        private InputAction _upAction;
        private InputAction _downAction;
        private InputAction _boostAction;
        private InputAction _lookAction;
        private InputAction _honkAction;
        private InputAction _pingAction;
        private InputAction _cycleTargetAction;

        private readonly List<GameObject> _activePingVisuals = new List<GameObject>();

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();
            CreateInputActions();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            SubscribeLifecycleEvents();

            if (IsOwner && _healthAndRagdoll != null && (_healthAndRagdoll.IsDowned.Value || _healthAndRagdoll.IsSoldAsBiomass.Value))
            {
                EnterGhostMode();
            }
        }

        public override void OnNetworkDespawn()
        {
            UnsubscribeLifecycleEvents();
            if (IsGhostActive)
            {
                ExitGhostMode();
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            UnsubscribeLifecycleEvents();
            DisposeInputActions();
            CleanupAllPingVisuals();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsGhostActive)
            {
                return;
            }

            bool isLocal = IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);
            if (!isLocal)
            {
                return;
            }

            // Safety auto-exit if player is no longer downed/sold
            if (_healthAndRagdoll != null && !_healthAndRagdoll.IsDowned.Value && !_healthAndRagdoll.IsSoldAsBiomass.Value)
            {
                ExitGhostMode();
                return;
            }

            UpdateGhostLook();
            UpdateGhostFlight(Time.deltaTime);
            UpdateGhostAbilities();
            ApplyCameraTransform();
        }

        public void EnterGhostMode()
        {
            if (IsGhostActive)
            {
                return;
            }

            bool isLocal = IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);
            if (!isLocal)
            {
                return;
            }

            _playerCamera = _fpController != null ? _fpController.PlayerCamera : GetComponentInChildren<Camera>();
            if (_playerCamera != null)
            {
                _originalCamParent = _playerCamera.transform.parent;
                _originalCamLocalPos = _playerCamera.transform.localPosition;
                _originalCamLocalRot = _playerCamera.transform.localRotation;
                _playerCamera.transform.SetParent(null, worldPositionStays: true);
            }

            _ghostPos = transform.position + Vector3.up * 2.4f - transform.forward * 2.5f;
            _ghostYaw = transform.eulerAngles.y;
            _ghostPitch = 15f;
            IsGhostActive = true;

            EnableInputs();
            ApplyCameraTransform();
            OnLocalGhostModeChanged?.Invoke(true);
            FunnySystemsController.RaiseFunnyNotification(
                "Режим Призрака: [WASD/Space/Ctrl] полёт | [ЛКМ] шёпот | [E] призрачная метка | [Tab] к напарнику");
        }

        public void ExitGhostMode()
        {
            if (!IsGhostActive)
            {
                return;
            }

            IsGhostActive = false;
            DisableInputs();

            if (_playerCamera != null && _originalCamParent != null)
            {
                _playerCamera.transform.SetParent(_originalCamParent, worldPositionStays: false);
                _playerCamera.transform.localPosition = _originalCamLocalPos;
                _playerCamera.transform.localRotation = _originalCamLocalRot;
            }

            OnLocalGhostModeChanged?.Invoke(false);
        }

        #region Flight & Abilities

        private void UpdateGhostLook()
        {
            if (Cursor.lockState != CursorLockMode.Locked && Gamepad.current == null)
            {
                return;
            }

            Vector2 look = _lookAction.ReadValue<Vector2>();
            _ghostYaw += look.x * mouseSensitivity;
            _ghostPitch = Mathf.Clamp(_ghostPitch - look.y * mouseSensitivity, -82f, 82f);
        }

        private void UpdateGhostFlight(float dt)
        {
            Vector2 move = _moveAction.ReadValue<Vector2>();
            float vertical = (_upAction.IsPressed() ? 1f : 0f) - (_downAction.IsPressed() ? 1f : 0f);
            float speed = flySpeed * (_boostAction.IsPressed() ? fastFlyMultiplier : 1f);

            Quaternion rot = Quaternion.Euler(_ghostPitch, _ghostYaw, 0f);
            Vector3 forward = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;
            Vector3 moveDir = forward * move.y + right * move.x + Vector3.up * vertical;
            if (moveDir.sqrMagnitude > 1f)
            {
                moveDir.Normalize();
            }

            _ghostPos += moveDir * (speed * dt);
            _ghostPos.y = Mathf.Clamp(_ghostPos.y, heightBoundsY.x, heightBoundsY.y);

            // Soft tether around living teammates so ghost stays near the action
            Transform anchor = FindNearestLivingTeammateTransform();
            if (anchor != null)
            {
                Vector3 offset = _ghostPos - anchor.position;
                if (offset.magnitude > maxTetherRadiusFromTeammates)
                {
                    _ghostPos = anchor.position + offset.normalized * maxTetherRadiusFromTeammates;
                    _ghostPos.y = Mathf.Clamp(_ghostPos.y, heightBoundsY.x, heightBoundsY.y);
                }
            }
        }

        private void UpdateGhostAbilities()
        {
            if (Cursor.lockState != CursorLockMode.Locked && Gamepad.current == null)
            {
                return;
            }

            if (_cycleTargetAction.WasPressedThisFrame())
            {
                CycleToNextLivingTeammate();
            }

            // [LMB] Spooky whisper/honk at ghost's 3D position
            if (_honkAction.WasPressedThisFrame() && Time.time >= _nextHonkTime)
            {
                _nextHonkTime = Time.time + spookyHonkCooldownSeconds;
                if (IsSpawned)
                {
                    TriggerSpookyHonkServerRpc(_ghostPos);
                }
                else
                {
                    PlaySpookyHonkLocal(_ghostPos);
                }
            }

            // [E] Spectral ping marker at aimed fish/threat/point
            if (_pingAction.WasPressedThisFrame() && Time.time >= _nextPingTime)
            {
                _nextPingTime = Time.time + spectralPingCooldownSeconds;
                TryPlaceSpectralPing();
            }
        }

        private void TryPlaceSpectralPing()
        {
            Quaternion rot = Quaternion.Euler(_ghostPitch, _ghostYaw, 0f);
            Ray ray = new Ray(_ghostPos, rot * Vector3.forward);

            Vector3 pingPos = _ghostPos + ray.direction * 14f;
            string pingLabel = "Призрачная метка";

            if (Physics.Raycast(ray, out RaycastHit hit, spectralPingMaxRange, ~0, QueryTriggerInteraction.Ignore))
            {
                pingPos = hit.point + Vector3.up * 0.45f;

                ThreatBaseAI threat = hit.collider.GetComponentInParent<ThreatBaseAI>();
                CarryableItem carry = hit.collider.GetComponentInParent<CarryableItem>();
                if (threat != null)
                {
                    pingLabel = $"УГРОЗА: {threat.gameObject.name}";
                }
                else if (carry != null)
                {
                    pingLabel = $"УЛОВ: {carry.ItemDisplayName}";
                }
            }

            if (IsSpawned)
            {
                PlaceSpectralPingServerRpc(pingPos, pingLabel);
            }
            else
            {
                SpawnSpectralPingVisualLocal(pingPos, pingLabel);
            }
        }

        private void CycleToNextLivingTeammate()
        {
            List<Transform> living = GetLivingTeammates();
            if (living.Count == 0)
            {
                return;
            }

            _spectateTargetIndex = (_spectateTargetIndex + 1) % living.Count;
            Transform target = living[_spectateTargetIndex];
            _ghostPos = target.position + Vector3.up * 3.0f - target.forward * 4.5f;
            Vector3 lookDir = (target.position + Vector3.up * 1.2f - _ghostPos).normalized;
            Quaternion lookRot = Quaternion.LookRotation(lookDir, Vector3.up);
            _ghostYaw = lookRot.eulerAngles.y;
            _ghostPitch = Mathf.DeltaAngle(0f, lookRot.eulerAngles.x);
        }

        private void ApplyCameraTransform()
        {
            if (_playerCamera == null)
            {
                return;
            }

            _playerCamera.transform.SetPositionAndRotation(_ghostPos, Quaternion.Euler(_ghostPitch, _ghostYaw, 0f));
        }

        #endregion

        #region Network RPCs & Visuals

        [Rpc(SendTo.Server)]
        private void TriggerSpookyHonkServerRpc(Vector3 worldPos)
        {
            if (!IsServer)
            {
                return;
            }

            PlaySpookyHonkClientRpc(worldPos);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void PlaySpookyHonkClientRpc(Vector3 worldPos)
        {
            PlaySpookyHonkLocal(worldPos);
        }

        private static void PlaySpookyHonkLocal(Vector3 worldPos)
        {
            if (AudioManager.Instance != null)
            {
                // Positional spooky creak/whisper so living teammates hear it right behind them!
                AudioManager.Instance.PlaySfx(SfxId.BoatCreak, worldPos, 0.95f);
                AudioManager.Instance.PlaySfx(SfxId.LineTensionCreak, worldPos, 0.65f);
            }
        }

        [Rpc(SendTo.Server)]
        private void PlaceSpectralPingServerRpc(Vector3 worldPos, string label)
        {
            if (!IsServer)
            {
                return;
            }

            SpawnSpectralPingClientRpc(worldPos, label);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void SpawnSpectralPingClientRpc(Vector3 worldPos, string label)
        {
            SpawnSpectralPingVisualLocal(worldPos, label);
        }

        private void SpawnSpectralPingVisualLocal(Vector3 worldPos, string label)
        {
            GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            beacon.name = $"SpectralPing_{label}";
            beacon.transform.position = worldPos;
            beacon.transform.localScale = Vector3.one * 0.55f;

            Collider col = beacon.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            Renderer rend = beacon.GetComponent<Renderer>();
            if (rend != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                if (sh != null)
                {
                    Material mat = new Material(sh);
                    mat.color = new Color(0.22f, 0.95f, 0.88f, 0.85f);
                    rend.material = mat;
                }
            }

            Light glow = beacon.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(0.22f, 0.95f, 0.88f, 1f);
            glow.range = 9f;
            glow.intensity = 3.2f;

            _activePingVisuals.Add(beacon);
            Destroy(beacon, spectralPingLifetimeSeconds);

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.BiteAlert, worldPos, 0.7f);
            }

            OnSpectralPingReceived?.Invoke(label, worldPos);
        }

        private void CleanupAllPingVisuals()
        {
            for (int i = 0; i < _activePingVisuals.Count; i++)
            {
                if (_activePingVisuals[i] != null)
                {
                    Destroy(_activePingVisuals[i]);
                }
            }
            _activePingVisuals.Clear();
        }

        #endregion

        #region Lifecycle Subscriptions & Helpers

        private void SubscribeLifecycleEvents()
        {
            if (_healthAndRagdoll != null)
            {
                _healthAndRagdoll.OnPlayerDowned += HandlePlayerDowned;
                _healthAndRagdoll.OnPlayerRevived += HandlePlayerRevived;
            }

            if (ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.OnCycleStateChanged += HandleShiftStateChanged;
            }
        }

        private void UnsubscribeLifecycleEvents()
        {
            if (_healthAndRagdoll != null)
            {
                _healthAndRagdoll.OnPlayerDowned -= HandlePlayerDowned;
                _healthAndRagdoll.OnPlayerRevived -= HandlePlayerRevived;
            }

            if (ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.OnCycleStateChanged -= HandleShiftStateChanged;
            }
        }

        private void HandlePlayerDowned()
        {
            EnterGhostMode();
        }

        private void HandlePlayerRevived()
        {
            ExitGhostMode();
        }

        private void HandleShiftStateChanged(ShiftCycleState state)
        {
            if (state == ShiftCycleState.Briefing || state == ShiftCycleState.ShopBreak)
            {
                ExitGhostMode();
            }
        }

        private List<Transform> GetLivingTeammates()
        {
            List<Transform> result = new List<Transform>();
            PlayerHealthAndRagdoll[] all = FindObjectsByType<PlayerHealthAndRagdoll>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                PlayerHealthAndRagdoll h = all[i];
                if (h != null && h != _healthAndRagdoll && !h.IsDowned.Value && !h.IsSoldAsBiomass.Value)
                {
                    result.Add(h.transform);
                }
            }
            return result;
        }

        private Transform FindNearestLivingTeammateTransform()
        {
            List<Transform> living = GetLivingTeammates();
            Transform best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < living.Count; i++)
            {
                float sqr = (living[i].position - _ghostPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = living[i];
                }
            }
            return best;
        }

        private void CreateInputActions()
        {
            _moveAction = new InputAction("GhostMove", InputActionType.Value);
            _moveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            _moveAction.AddBinding("<Gamepad>/leftStick");

            _upAction = new InputAction("GhostUp", InputActionType.Button);
            _upAction.AddBinding("<Keyboard>/space");

            _downAction = new InputAction("GhostDown", InputActionType.Button);
            _downAction.AddBinding("<Keyboard>/leftCtrl");
            _downAction.AddBinding("<Keyboard>/c");

            _boostAction = new InputAction("GhostBoost", InputActionType.Button);
            _boostAction.AddBinding("<Keyboard>/leftShift");

            _lookAction = new InputAction("GhostLook", InputActionType.Value);
            _lookAction.AddBinding("<Mouse>/delta");

            _honkAction = new InputAction("GhostHonk", InputActionType.Button);
            _honkAction.AddBinding("<Mouse>/leftButton");

            _pingAction = new InputAction("GhostPing", InputActionType.Button);
            _pingAction.AddBinding("<Keyboard>/e");

            _cycleTargetAction = new InputAction("GhostCycle", InputActionType.Button);
            _cycleTargetAction.AddBinding("<Keyboard>/tab");
        }

        private void EnableInputs()
        {
            _moveAction?.Enable();
            _upAction?.Enable();
            _downAction?.Enable();
            _boostAction?.Enable();
            _lookAction?.Enable();
            _honkAction?.Enable();
            _pingAction?.Enable();
            _cycleTargetAction?.Enable();
        }

        private void DisableInputs()
        {
            _moveAction?.Disable();
            _upAction?.Disable();
            _downAction?.Disable();
            _boostAction?.Disable();
            _lookAction?.Disable();
            _honkAction?.Disable();
            _pingAction?.Disable();
            _cycleTargetAction?.Disable();
        }

        private void DisposeInputActions()
        {
            _moveAction?.Dispose();
            _upAction?.Dispose();
            _downAction?.Dispose();
            _boostAction?.Dispose();
            _lookAction?.Dispose();
            _honkAction?.Dispose();
            _pingAction?.Dispose();
            _cycleTargetAction?.Dispose();
        }

        #endregion
    }
}

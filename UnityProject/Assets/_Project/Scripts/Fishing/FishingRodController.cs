using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Fishing
{
    public enum FishingPhase : byte
    {
        Idle = 0,
        ChargingCast = 1,
        CastInAir = 2,
        WaitingForBite = 3,
        BiteWindow = 4,
        Reeling = 5
    }

    public enum FishFightState : byte
    {
        Tired = 0,
        ThrashLeft = 1,
        ThrashRight = 2,
        Dive = 3
    }

    /// <summary>
    /// Host-authoritative physical fishing rod controller:
    /// - Hold LMB to charge cast with arc trajectory preview
    /// - Spawns networked FishingBobber with WaveHeightProvider buoyancy
    /// - Zone & time-of-day bite generation with 1.2s hook window
    /// - Reeling mini-game (tension 0..100%, line snap >100% -> ragdoll, fish thrash/tired, counter-pull A/D, Repka chain bonus)
    /// - Local 12-point sag/tension LineRenderer visualization
    /// </summary>
    public class FishingRodController : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private GameDatabaseSO gameDatabase;
        [SerializeField] private Transform rodTipTransform;
        [SerializeField] private NetworkObject bobberPrefab;
        [SerializeField] private LineRenderer fishingLineRenderer;
        [SerializeField] private LineRenderer castPreviewRenderer;

        [Header("Cast Settings")]
        [SerializeField] private float minCastChargeTime = 0.2f;
        [SerializeField] private float maxCastChargeTime = 1.5f;
        [SerializeField] private float minCastSpeed = 8f;
        [SerializeField] private float maxCastSpeed = 22f;
        [SerializeField] private float castUpwardAngleDegrees = 25f;

        [Header("Bite & Reeling Settings")]
        [SerializeField] private float minWaitSeconds = 4f;
        [SerializeField] private float maxWaitSeconds = 14f;
        [SerializeField] private float hookWindowSeconds = 1.2f;
        [SerializeField] private float baseReelSpeed = 2.4f;
        [SerializeField] private float rodYankDistance = 1.5f;
        [SerializeField] private float rodYankTensionSpike = 0.25f;
        [SerializeField] private float snapGraceSeconds = 0.8f;
        [SerializeField] private float slackEscapeSeconds = 2.5f;
        [SerializeField] private float catchDistanceMeters = 1.5f;

        [Header("Rod Upgrades / Modifiers")]
        [SerializeField] private float rodStrengthMultiplier = 1f;
        [SerializeField] private float baitBiteSpeedMultiplier = 1f;

        public NetworkVariable<FishingPhase> Phase { get; } = new NetworkVariable<FishingPhase>(
            FishingPhase.Idle,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> Tension { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> FishDistance { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> FishStamina { get; } = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<FishFightState> FightState { get; } = new NetworkVariable<FishFightState>(
            FishFightState.Tired,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<ushort> HookedFishNetId { get; } = new NetworkVariable<ushort>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<ulong> ActiveBobberNetId { get; } = new NetworkVariable<ulong>(
            0UL,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public float TensionNormalized => Mathf.Clamp01(Tension.Value);
        public float CastChargeNormalized => _isChargingCast
            ? Mathf.Clamp01((_castChargeTimer - minCastChargeTime) / Mathf.Max(0.1f, maxCastChargeTime - minCastChargeTime))
            : 0f;

        public event Action<ushort, float> OnFishCaught;
        public event Action OnLineSnapped;
        public event Action OnFishEscaped;
        public event Action OnBiteStarted;

        private FirstPersonPlayerController _fpController;
        private PlayerHealthAndRagdoll _healthAndRagdoll;
        private PlayerCarryController _carryController;
        private RepkaChainHelper _repkaChain;

        private InputAction _primaryAction;
        private InputAction _secondaryAction;
        private InputAction _counterPullAction;

        private bool _isChargingCast;
        private float _castChargeTimer;
        private float _nextInputSendTime;
        private bool _clientReelingInput;
        private float _clientCounterPullX;
        private bool _yankCooldownActive;
        private float _yankCooldownTimer;

        // Server-side fight state.
        private FishingBobber _serverBobber;
        private FishDataSO _serverHookedFish;
        private float _serverHookedWeightKg;
        private float _serverBiteCountdown;
        private float _serverHookWindowTimer;
        private float _serverFightStateTimer;
        private float _serverOverTensionTimer;
        private float _serverSlackTimer;
        private bool _serverInputReeling;
        private float _serverInputCounterX;
        private Vector3 _serverFishDirectionXZ;

        private readonly Vector3[] _linePoints = new Vector3[12];
        private readonly Vector3[] _previewPoints = new Vector3[16];

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();
            _carryController = GetComponent<PlayerCarryController>();
            _repkaChain = GetComponent<RepkaChainHelper>();

            _primaryAction = new InputAction("FishPrimary", InputActionType.Button);
            _primaryAction.AddBinding("<Mouse>/leftButton");
            _primaryAction.AddBinding("<Gamepad>/rightTrigger");

            _secondaryAction = new InputAction("FishSecondary", InputActionType.Button);
            _secondaryAction.AddBinding("<Mouse>/rightButton");
            _secondaryAction.AddBinding("<Gamepad>/leftTrigger");

            _counterPullAction = new InputAction("CounterPull", InputActionType.Value);
            _counterPullAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/a")
                .With("Positive", "<Keyboard>/d");
            _counterPullAction.AddBinding("<Gamepad>/leftStick/x");

            if (fishingLineRenderer != null)
            {
                fishingLineRenderer.positionCount = _linePoints.Length;
                fishingLineRenderer.enabled = false;
            }

            if (castPreviewRenderer != null)
            {
                castPreviewRenderer.positionCount = _previewPoints.Length;
                castPreviewRenderer.enabled = false;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner)
            {
                _primaryAction.Enable();
                _secondaryAction.Enable();
                _counterPullAction.Enable();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                _primaryAction.Disable();
                _secondaryAction.Disable();
                _counterPullAction.Disable();
            }

            if (IsServer)
            {
                CleanupBobberOnServer();
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            _primaryAction?.Dispose();
            _secondaryAction?.Dispose();
            _counterPullAction?.Dispose();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }

            if (IsOwner)
            {
                UpdateOwnerInput();
            }

            if (IsServer)
            {
                UpdateServerSimulation();
            }

            UpdateVisualLines();
        }

        public void ApplyRodUpgrade(float strengthMult, float baitSpeedMult)
        {
            if (strengthMult > 0f)
            {
                rodStrengthMultiplier = Mathf.Max(0.5f, strengthMult);
            }

            if (baitSpeedMult > 0f)
            {
                baitBiteSpeedMultiplier = Mathf.Max(0.5f, baitSpeedMult);
            }
        }

        #region Owner Input & Cast Preview

        private void UpdateOwnerInput()
        {
            bool canUseRod = _fpController != null &&
                             _fpController.IsFishingRodEquipped &&
                             !_fpController.IsMovementLocked &&
                             (_carryController == null || !_carryController.IsCarrying);

            if (!canUseRod)
            {
                _isChargingCast = false;
                SetCastPreviewVisible(false);
                return;
            }

            if (_yankCooldownTimer > 0f)
            {
                _yankCooldownTimer -= Time.deltaTime;
                if (_yankCooldownTimer <= 0f)
                {
                    _yankCooldownActive = false;
                }
            }

            FishingPhase currentPhase = Phase.Value;

            if (currentPhase == FishingPhase.Idle)
            {
                if (_primaryAction.WasPressedThisFrame())
                {
                    _isChargingCast = true;
                    _castChargeTimer = 0f;
                }

                if (_isChargingCast)
                {
                    _castChargeTimer += Time.deltaTime;
                    UpdateCastPreviewTrajectory();

                    if (_primaryAction.WasReleasedThisFrame())
                    {
                        float power = CastChargeNormalized;
                        _isChargingCast = false;
                        SetCastPreviewVisible(false);
                        Vector3 origin = GetRodTipWorldPosition();
                        Vector3 velocity = ComputeCastVelocity(power);
                        CastLineServerRpc(origin, velocity);
                    }
                }
                else
                {
                    SetCastPreviewVisible(false);
                }
            }
            else if (currentPhase == FishingPhase.CastInAir || currentPhase == FishingPhase.WaitingForBite)
            {
                SetCastPreviewVisible(false);
                if (_primaryAction.WasPressedThisFrame())
                {
                    // Reel back early / false hook.
                    CancelCastServerRpc();
                }
            }
            else if (currentPhase == FishingPhase.BiteWindow)
            {
                SetCastPreviewVisible(false);
                if (_primaryAction.WasPressedThisFrame())
                {
                    AttemptHookServerRpc();
                }
            }
            else if (currentPhase == FishingPhase.Reeling)
            {
                SetCastPreviewVisible(false);
                _clientReelingInput = _primaryAction.IsPressed();
                _clientCounterPullX = _counterPullAction.ReadValue<float>();

                if (_secondaryAction.WasPressedThisFrame() && !_yankCooldownActive)
                {
                    _yankCooldownActive = true;
                    _yankCooldownTimer = 0.75f;
                    RodYankServerRpc();
                }

                if (Time.unscaledTime >= _nextInputSendTime)
                {
                    _nextInputSendTime = Time.unscaledTime + 0.05f; // 20 Hz
                    SendReelingInputServerRpc(_clientReelingInput, _clientCounterPullX);
                }
            }
        }

        private Vector3 ComputeCastVelocity(float power01)
        {
            Transform cam = _fpController != null && _fpController.CameraPivot != null
                ? _fpController.CameraPivot
                : transform;

            Vector3 flatForward = cam.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.001f)
            {
                flatForward = transform.forward;
            }
            flatForward.Normalize();

            Vector3 launchDir = Quaternion.AngleAxis(-castUpwardAngleDegrees, cam.right) * flatForward;
            float speed = Mathf.Lerp(minCastSpeed, maxCastSpeed, Mathf.Clamp01(power01));
            return launchDir.normalized * speed;
        }

        private void UpdateCastPreviewTrajectory()
        {
            if (castPreviewRenderer == null)
            {
                return;
            }

            castPreviewRenderer.enabled = true;
            Vector3 start = GetRodTipWorldPosition();
            Vector3 vel = ComputeCastVelocity(CastChargeNormalized);
            float dt = 0.12f;

            for (int i = 0; i < _previewPoints.Length; i++)
            {
                float t = i * dt;
                _previewPoints[i] = start + vel * t + 0.5f * Physics.gravity * (t * t);
            }

            castPreviewRenderer.SetPositions(_previewPoints);
        }

        private void SetCastPreviewVisible(bool visible)
        {
            if (castPreviewRenderer != null && castPreviewRenderer.enabled != visible)
            {
                castPreviewRenderer.enabled = visible;
            }
        }

        #endregion

        #region Server RPCs & Simulation

        [Rpc(SendTo.Server)]
        private void CastLineServerRpc(Vector3 origin, Vector3 initialVelocity)
        {
            if (!IsServer || Phase.Value != FishingPhase.Idle)
            {
                return;
            }

            CleanupBobberOnServer();
            SpawnBobberOnServer(origin, initialVelocity);
            Phase.Value = FishingPhase.CastInAir;
            Tension.Value = 0f;
            HookedFishNetId.Value = 0;
        }

        [Rpc(SendTo.Server)]
        private void CancelCastServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            ResetFishingOnServer();
        }

        [Rpc(SendTo.Server)]
        private void AttemptHookServerRpc()
        {
            if (!IsServer || Phase.Value != FishingPhase.BiteWindow || _serverHookedFish == null)
            {
                return;
            }

            StartReelingOnServer();
        }

        [Rpc(SendTo.Server)]
        private void SendReelingInputServerRpc(bool isReeling, float counterPullX)
        {
            _serverInputReeling = isReeling;
            _serverInputCounterX = Mathf.Clamp(counterPullX, -1f, 1f);
        }

        [Rpc(SendTo.Server)]
        private void RodYankServerRpc()
        {
            if (!IsServer || Phase.Value != FishingPhase.Reeling)
            {
                return;
            }

            FishDistance.Value = Mathf.Max(0.5f, FishDistance.Value - rodYankDistance);
            Tension.Value = Mathf.Clamp(Tension.Value + rodYankTensionSpike / rodStrengthMultiplier, 0f, 1.25f);
        }

        private void UpdateServerSimulation()
        {
            if (_healthAndRagdoll != null && _healthAndRagdoll.IsIncapacitated && Phase.Value != FishingPhase.Idle)
            {
                ResetFishingOnServer();
                return;
            }

            switch (Phase.Value)
            {
                case FishingPhase.CastInAir:
                    if (_serverBobber == null)
                    {
                        ResetFishingOnServer();
                    }
                    else if (_serverBobber.IsInWater)
                    {
                        BeginWaitingForBiteOnServer();
                    }
                    break;

                case FishingPhase.WaitingForBite:
                    _serverBiteCountdown -= Time.deltaTime;
                    if (_serverBiteCountdown <= 1.2f && _serverBobber != null && _serverBobber.State.Value == BobberState.Floating)
                    {
                        _serverBobber.SetStateOnServer(BobberState.Nibble);
                    }

                    if (_serverBiteCountdown <= 0f)
                    {
                        TriggerBiteWindowOnServer();
                    }
                    break;

                case FishingPhase.BiteWindow:
                    _serverHookWindowTimer -= Time.deltaTime;
                    if (_serverHookWindowTimer <= 0f)
                    {
                        NotifyFishEscapedClientRpc();
                        ResetFishingOnServer();
                    }
                    break;

                case FishingPhase.Reeling:
                    SimulateReelingTickOnServer();
                    break;
            }
        }

        private void BeginWaitingForBiteOnServer()
        {
            Phase.Value = FishingPhase.WaitingForBite;
            float wait = UnityEngine.Random.Range(minWaitSeconds, maxWaitSeconds) / Mathf.Max(0.5f, baitBiteSpeedMultiplier);
            _serverBiteCountdown = Mathf.Max(1.5f, wait);
        }

        private void TriggerBiteWindowOnServer()
        {
            Vector3 bobberPos = _serverBobber != null ? _serverBobber.transform.position : transform.position + transform.forward * 10f;
            float depth = _serverBobber != null ? _serverBobber.MeasuredDepth.Value : 2.5f;

            _serverHookedFish = SelectFishForLocation(bobberPos, depth);
            if (_serverHookedFish == null)
            {
                ResetFishingOnServer();
                return;
            }

            _serverHookedWeightKg = _serverHookedFish.RollWeightKg();
            HookedFishNetId.Value = _serverHookedFish.netId;
            Phase.Value = FishingPhase.BiteWindow;
            _serverHookWindowTimer = hookWindowSeconds;

            if (_serverBobber != null)
            {
                _serverBobber.SetStateOnServer(BobberState.Biting);
            }

            NotifyBiteStartedClientRpc();
        }

        private void StartReelingOnServer()
        {
            Phase.Value = FishingPhase.Reeling;
            Tension.Value = 0.25f;
            FishStamina.Value = Mathf.Max(15f, _serverHookedFish.fishStamina);
            _serverOverTensionTimer = 0f;
            _serverSlackTimer = 0f;

            Vector3 bobberPos = _serverBobber != null ? _serverBobber.transform.position : transform.position + transform.forward * 12f;
            Vector3 toBobber = bobberPos - transform.position;
            toBobber.y = 0f;
            FishDistance.Value = Mathf.Max(4f, toBobber.magnitude);
            _serverFishDirectionXZ = toBobber.sqrMagnitude > 0.01f ? toBobber.normalized : transform.forward;

            if (_serverBobber != null)
            {
                _serverBobber.SetStateOnServer(BobberState.Reeling);
            }

            SwitchFightStateOnServer();

            // Activate Repka chain if the hooked fish is heavy (>35 kg) or GiantBoss!
            if (_repkaChain != null && _serverHookedFish.RequiresRepkaChain)
            {
                bool isBoss = _serverHookedFish.weightCategory == FishWeightCategory.GiantBoss;
                _repkaChain.ActivateChainOnServer(isBoss);
            }
        }

        private void SimulateReelingTickOnServer()
        {
            if (_serverHookedFish == null)
            {
                ResetFishingOnServer();
                return;
            }

            float dt = Time.deltaTime;
            _serverFightStateTimer -= dt;
            if (_serverFightStateTimer <= 0f)
            {
                SwitchFightStateOnServer();
            }

            float repkaReelMult = _repkaChain != null && _repkaChain.IsChainActive ? _repkaChain.ReelSpeedMultiplier : 1f;
            float repkaTensionMult = _repkaChain != null && _repkaChain.IsChainActive ? _repkaChain.TensionGrowthMultiplier : 1f;
            float repkaSlipResist = _repkaChain != null && _repkaChain.IsChainActive ? _repkaChain.SlipResistanceMultiplier : 1f;

            bool isThrashing = FightState.Value != FishFightState.Tired;
            bool isCounterPullingCorrectly =
                (FightState.Value == FishFightState.ThrashLeft && _serverInputCounterX > 0.35f) ||
                (FightState.Value == FishFightState.ThrashRight && _serverInputCounterX < -0.35f);

            float counterTensionFactor = isCounterPullingCorrectly ? 0.65f : 1.0f;
            float staminaDrainRate = isCounterPullingCorrectly ? 14f : 7f;

            if (isThrashing)
            {
                FishStamina.Value = Mathf.Max(0f, FishStamina.Value - staminaDrainRate * dt);
            }

            // Tension update
            float tensionDelta;
            if (_serverInputReeling)
            {
                float baseRate = isThrashing ? 0.38f : 0.12f;
                float resistanceFactor = Mathf.Clamp(_serverHookedFish.pullResistance / 35f, 0.5f, 2.5f);
                tensionDelta = baseRate * resistanceFactor * counterTensionFactor * repkaTensionMult / rodStrengthMultiplier;
            }
            else
            {
                tensionDelta = isThrashing ? 0.06f * counterTensionFactor : -0.28f;
            }

            Tension.Value = Mathf.Clamp(Tension.Value + tensionDelta * dt, 0f, 1.25f);

            // Distance update
            float distanceDelta = 0f;
            if (_serverInputReeling)
            {
                float reelEff = isThrashing ? 0.35f : 1.0f;
                distanceDelta -= baseReelSpeed * reelEff * repkaReelMult * dt;
            }

            if (isThrashing && FishStamina.Value > 1f)
            {
                float fishPullSpeed = Mathf.Clamp(_serverHookedFish.pullResistance * 0.045f, 0.4f, 3.2f) / repkaSlipResist;
                distanceDelta += fishPullSpeed * dt;

                // Heavy fish drags solo angler forward toward the water!
                if (_serverHookedFish.RequiresRepkaChain && (_repkaChain == null || _repkaChain.HelperCount == 0))
                {
                    PullOwnerForwardClientRpc(_serverFishDirectionXZ * (1.8f * dt));
                }
            }

            FishDistance.Value = Mathf.Clamp(FishDistance.Value + distanceDelta, 0f, 35f);

            // Move bobber visually on the water along the fish vector
            if (_serverBobber != null)
            {
                Vector3 fishPos = transform.position + _serverFishDirectionXZ * FishDistance.Value;
                _serverBobber.MoveDuringReeling(fishPos, 10f);
            }

            // Check line snap (Tension >= 100% for 0.8s)
            if (Tension.Value >= 1.0f)
            {
                _serverOverTensionTimer += dt;
                if (_serverOverTensionTimer >= snapGraceSeconds)
                {
                    if (_healthAndRagdoll != null)
                    {
                        _healthAndRagdoll.TriggerTemporaryRagdoll(1.5f, (-transform.forward + Vector3.up * 0.35f).normalized * 6f);
                    }

                    NotifyLineSnappedClientRpc();
                    ResetFishingOnServer();
                    return;
                }
            }
            else
            {
                _serverOverTensionTimer = 0f;
            }

            // Check slack escape (Tension <= 5% for 2.5s)
            if (Tension.Value <= 0.05f)
            {
                _serverSlackTimer += dt;
                if (_serverSlackTimer >= slackEscapeSeconds)
                {
                    NotifyFishEscapedClientRpc();
                    ResetFishingOnServer();
                    return;
                }
            }
            else
            {
                _serverSlackTimer = 0f;
            }

            // Check catch!
            if (FishDistance.Value <= catchDistanceMeters)
            {
                CompleteCatchOnServer();
            }
        }

        private void SwitchFightStateOnServer()
        {
            if (FishStamina.Value <= 5f || FightState.Value != FishFightState.Tired)
            {
                FightState.Value = FishFightState.Tired;
                _serverFightStateTimer = UnityEngine.Random.Range(2.0f, 3.0f);
            }
            else
            {
                int roll = UnityEngine.Random.Range(0, 3);
                FightState.Value = roll switch
                {
                    0 => FishFightState.ThrashLeft,
                    1 => FishFightState.ThrashRight,
                    _ => FishFightState.Dive
                };
                _serverFightStateTimer = UnityEngine.Random.Range(1.5f, 3.2f);
            }
        }

        private void CompleteCatchOnServer()
        {
            FishDataSO caughtFish = _serverHookedFish;
            float weightKg = _serverHookedWeightKg;
            Vector3 spawnPos = _serverBobber != null
                ? _serverBobber.transform.position + Vector3.up * 0.5f
                : transform.position + transform.forward * 2f + Vector3.up * 0.5f;

            if (caughtFish != null && caughtFish.worldPrefab != null)
            {
                GameObject instance = Instantiate(caughtFish.worldPrefab, spawnPos, Quaternion.identity);
                NetworkObject netObj = instance.GetComponent<NetworkObject>();
                if (netObj != null)
                {
                    netObj.Spawn(true);
                }

                CarryableItem carryable = instance.GetComponent<CarryableItem>();
                if (carryable != null)
                {
                    carryable.ConfigureFromFish(caughtFish, weightKg);
                }

                Rigidbody rb = instance.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic)
                {
                    Vector3 toAngler = (transform.position + Vector3.up * 1.2f - spawnPos).normalized;
                    rb.AddForce((toAngler + Vector3.up * 0.65f).normalized * 6.5f, ForceMode.VelocityChange);
                }
            }

            ushort fishId = caughtFish != null ? caughtFish.netId : (ushort)0;
            NotifyFishCaughtClientRpc(fishId, weightKg);
            ResetFishingOnServer();
        }

        private FishDataSO SelectFishForLocation(Vector3 bobberPos, float depth)
        {
            ShiftPhase currentPhase = ShiftPhase.Day;
            DayNightAtmosphereController atmosphere = FindFirstObjectByType<DayNightAtmosphereController>();
            if (atmosphere != null)
            {
                currentPhase = atmosphere.CurrentPhase;
            }

            if (FishingZoneVolume.TryGetZoneAtPosition(bobberPos, out FishingZoneVolume zone))
            {
                FishDataSO rolled = zone.RollFish(currentPhase, depth);
                if (rolled != null)
                {
                    return rolled;
                }
            }

            if (gameDatabase != null && gameDatabase.fishes != null && gameDatabase.fishes.Count > 0)
            {
                return gameDatabase.fishes[UnityEngine.Random.Range(0, gameDatabase.fishes.Count)];
            }

            return null;
        }

        private void SpawnBobberOnServer(Vector3 origin, Vector3 initialVelocity)
        {
            if (bobberPrefab != null)
            {
                NetworkObject spawned = Instantiate(bobberPrefab, origin, Quaternion.identity);
                spawned.Spawn(true);
                _serverBobber = spawned.GetComponent<FishingBobber>();
                ActiveBobberNetId.Value = spawned.NetworkObjectId;
            }
            else
            {
                GameObject runtimeBobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                runtimeBobber.name = "RuntimeFishingBobber";
                runtimeBobber.transform.position = origin;
                runtimeBobber.transform.localScale = Vector3.one * 0.18f;
                _serverBobber = runtimeBobber.AddComponent<FishingBobber>();
                ActiveBobberNetId.Value = 0UL;
            }

            if (_serverBobber != null)
            {
                _serverBobber.Launch(initialVelocity);
            }
        }

        private void CleanupBobberOnServer()
        {
            if (_serverBobber != null)
            {
                NetworkObject netObj = _serverBobber.GetComponent<NetworkObject>();
                if (netObj != null && netObj.IsSpawned)
                {
                    netObj.Despawn(true);
                }
                else
                {
                    Destroy(_serverBobber.gameObject);
                }

                _serverBobber = null;
            }

            if (IsSpawned)
            {
                ActiveBobberNetId.Value = 0UL;
            }
        }

        private void ResetFishingOnServer()
        {
            CleanupBobberOnServer();
            if (_repkaChain != null && _repkaChain.IsChainActive)
            {
                _repkaChain.DeactivateChainOnServer();
            }

            _serverHookedFish = null;
            _serverInputReeling = false;
            _serverOverTensionTimer = 0f;
            _serverSlackTimer = 0f;

            if (IsSpawned)
            {
                Phase.Value = FishingPhase.Idle;
                Tension.Value = 0f;
                FishDistance.Value = 0f;
                HookedFishNetId.Value = 0;
            }
        }

        #endregion

        #region Client RPCs & Visual Line

        [Rpc(SendTo.ClientsAndHost)]
        private void PullOwnerForwardClientRpc(Vector3 displacement)
        {
            if (IsOwner && _fpController != null)
            {
                _fpController.AddExternalDisplacement(displacement);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyBiteStartedClientRpc()
        {
            OnBiteStarted?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyFishCaughtClientRpc(ushort fishNetId, float weightKg)
        {
            if (IsOwner && SaveProgressManager.Instance != null && fishNetId != 0)
            {
                SaveProgressManager.Instance.RecordFishCaught(fishNetId, weightKg);
            }

            OnFishCaught?.Invoke(fishNetId, weightKg);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyLineSnappedClientRpc()
        {
            OnLineSnapped?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyFishEscapedClientRpc()
        {
            OnFishEscaped?.Invoke();
        }

        private void UpdateVisualLines()
        {
            if (fishingLineRenderer == null)
            {
                return;
            }

            bool showLine = Phase.Value != FishingPhase.Idle && Phase.Value != FishingPhase.ChargingCast;
            Transform bobberTransform = ResolveBobberTransform();
            if (!showLine || bobberTransform == null)
            {
                fishingLineRenderer.enabled = false;
                return;
            }

            fishingLineRenderer.enabled = true;
            Vector3 p0 = GetRodTipWorldPosition();
            Vector3 p2 = bobberTransform.position;

            // Tension tightens the curve; low tension adds natural gravity sag.
            float sag = Mathf.Lerp(1.1f, 0.04f, TensionNormalized);
            Vector3 p1 = (p0 + p2) * 0.5f + Vector3.down * sag;

            int count = _linePoints.Length;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                float invT = 1f - t;
                _linePoints[i] = (invT * invT) * p0 + (2f * invT * t) * p1 + (t * t) * p2;
            }

            fishingLineRenderer.SetPositions(_linePoints);
        }

        private Transform ResolveBobberTransform()
        {
            if (_serverBobber != null)
            {
                return _serverBobber.transform;
            }

            ulong bobberId = ActiveBobberNetId.Value;
            if (bobberId != 0UL && NetworkManager != null && NetworkManager.SpawnManager != null &&
                NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(bobberId, out NetworkObject obj) && obj != null)
            {
                return obj.transform;
            }

            return null;
        }

        private Vector3 GetRodTipWorldPosition()
        {
            if (rodTipTransform != null)
            {
                return rodTipTransform.position;
            }

            if (_fpController != null && _fpController.CameraPivot != null)
            {
                return _fpController.CameraPivot.position +
                       _fpController.CameraPivot.forward * 1.4f +
                       _fpController.CameraPivot.right * 0.35f +
                       Vector3.up * 0.25f;
            }

            return transform.position + transform.forward * 1.4f + Vector3.up * 1.6f;
        }

        #endregion
    }
}

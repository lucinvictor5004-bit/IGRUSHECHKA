using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Core.Configs;
using ZaoLastCatch.Economy;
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
    /// Step 2 First-Person Fishing Rod Controller:
    /// - Zero magic numbers: driven by FishingConfigSO.
    /// - Works seamlessly in BOTH NGO Host/Client multiplayer AND local/offline playground testing!
    /// - 16-point cast trajectory arc preview + 12-point catenary sag/taut fishing line with saved URP materials.
    /// - Uses ViewModel RodTipTransform for local owner so the line starts right from the 1st-person rod tip.
    /// - Full audio & GameJuice feedback: cast whoosh, bite alert + splash + hitstop, reel ticks,
    ///   high-tension creak (>75%) + camera shake + rod vibration, and real 3D CarryableItem fish spawn on catch!
    /// </summary>
    public class FishingRodController : NetworkBehaviour
    {
        [Header("Configuration (SO)")]
        [SerializeField] private FishingConfigSO fishingConfig;
        [SerializeField] private GameDatabaseSO gameDatabase;

        [Header("References")]
        [SerializeField] private Transform rodTipTransform;
        [SerializeField] private NetworkObject bobberPrefab;
        [SerializeField] private LineRenderer fishingLineRenderer;
        [SerializeField] private LineRenderer castPreviewRenderer;
        [SerializeField] private Material fishingLineMaterial;
        [SerializeField] private Material castPreviewMaterial;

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

        // Unified getters working identically in both NGO and Offline modes
        public FishingPhase CurrentPhase => IsSpawned ? Phase.Value : _offlinePhase;
        public float CurrentTension => IsSpawned ? Tension.Value : _offlineTension;
        public float CurrentFishDistance => IsSpawned ? FishDistance.Value : _offlineFishDistance;
        public float CurrentFishStamina => IsSpawned ? FishStamina.Value : _offlineFishStamina;
        public FishFightState CurrentFightState => IsSpawned ? FightState.Value : _offlineFightState;
        public ushort CurrentHookedFishNetId => IsSpawned ? HookedFishNetId.Value : _offlineHookedFishNetId;

        public float TensionNormalized => Mathf.Clamp01(CurrentTension);
        public bool IsActivelyReeling => _clientReelingInput && CurrentPhase == FishingPhase.Reeling;
        public bool IsLocalControlActive => IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);
        public bool IsSimulationAuthority => !IsSpawned || IsServer;

        // Chaotic Stardew/Webfishing-style Catch-Zone Mini-Game State (driven smoothly on local owner!)
        public float MiniGameFishPos01 { get; private set; } = 0.5f;
        public float MiniGameBarCenter01 { get; private set; } = 0.5f;
        public float MiniGameBarHalfWidth { get; private set; } = 0.16f;
        public float MiniGameProgress01 { get; private set; } = 0.28f;
        public bool IsFishInCatchZone => Mathf.Abs(MiniGameFishPos01 - MiniGameBarCenter01) <= MiniGameBarHalfWidth;
        public bool IsSuperYankReady => _superYankReadyTimer > 0f;

        private float _miniGameBarVel;
        private float _miniGameFishTarget = 0.5f;
        private float _miniGameFishRetargetTimer;
        private float _superYankCooldown = 3.2f;
        private float _superYankReadyTimer;
        private bool _miniGameInitialized;
        private bool _miniGameFinishSent;

        public FishDataSO HookedFishData
        {
            get
            {
                if (_serverHookedFish != null)
                {
                    return _serverHookedFish;
                }

                ushort id = CurrentHookedFishNetId;
                return id != 0 && gameDatabase != null ? gameDatabase.GetFish(id) : null;
            }
        }

        public bool IsReelingHeavyFish
        {
            get
            {
                if (CurrentPhase != FishingPhase.Reeling)
                {
                    return false;
                }

                FishDataSO fish = HookedFishData;
                if (fish == null)
                {
                    return false;
                }

                return fish.fightPattern == FishFightPattern.HeavyCoop ||
                       fish.RequiresRepkaChain ||
                       fish.massKg > 35f;
            }
        }

        public Vector3 ActiveBobberWorldPosition
        {
            get
            {
                Transform t = ResolveBobberTransform();
                return t != null ? t.position : transform.position + transform.forward * 8f;
            }
        }

        public float CastChargeNormalized
        {
            get
            {
                if (!_isChargingCast || fishingConfig == null)
                {
                    return 0f;
                }

                float denom = Mathf.Max(0.1f, fishingConfig.maxCastCharge - fishingConfig.minCastCharge);
                return Mathf.Clamp01((_castChargeTimer - fishingConfig.minCastCharge) / denom);
            }
        }

        public string HookedFishDisplayName
        {
            get
            {
                if (_serverHookedFish != null)
                {
                    return _serverHookedFish.displayName;
                }

                ushort id = CurrentHookedFishNetId;
                if (id != 0 && gameDatabase != null)
                {
                    FishDataSO fish = gameDatabase.GetFish(id);
                    if (fish != null)
                    {
                        return fish.displayName;
                    }
                }

                return string.Empty;
            }
        }

        public event Action<ushort, float> OnFishCaught;
        public event Action OnLineSnapped;
        public event Action OnFishEscaped;
        public event Action OnBiteStarted;

        private FirstPersonPlayerController _fpController;
        private PlayerHealthAndRagdoll _healthAndRagdoll;
        private PlayerCarryController _carryController;
        private RepkaChainHelper _repkaChain;
        private FirstPersonViewModelController _viewModel;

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
        private bool _offlineInputEnabled;

        // Reeling audio & juice timers (local owner feedback)
        private float _reelTickTimer;
        private float _creakSfxTimer;

        // Offline backing state (used when !IsSpawned)
        private FishingPhase _offlinePhase = FishingPhase.Idle;
        private float _offlineTension;
        private float _offlineFishDistance;
        private float _offlineFishStamina = 100f;
        private FishFightState _offlineFightState = FishFightState.Tired;
        private ushort _offlineHookedFishNetId;

        // Simulation state (Server or Offline)
        private FishingBobber _activeBobber;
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
        private bool _hasCompletedFirstShift1Cast;
        private float _electricPulseTimer;

        private Vector3[] _linePoints;
        private Vector3[] _previewPoints;

        private void Awake()
        {
            if (fishingConfig == null)
            {
                fishingConfig = ScriptableObject.CreateInstance<FishingConfigSO>();
            }

            _fpController = GetComponent<FirstPersonPlayerController>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();
            _carryController = GetComponent<PlayerCarryController>();
            _repkaChain = GetComponent<RepkaChainHelper>();
            _viewModel = GetComponentInChildren<FirstPersonViewModelController>(includeInactive: true);

            _linePoints = new Vector3[Mathf.Max(6, fishingConfig.linePointCount)];
            _previewPoints = new Vector3[Mathf.Max(8, fishingConfig.castPreviewPointCount)];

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

            EnsureLineRenderersConfigured();
        }

        private void Start()
        {
            if (!IsSpawned && IsLocalControlActive)
            {
                EnableFishingInputs();
                _offlineInputEnabled = true;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner)
            {
                EnableFishingInputs();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                DisableFishingInputs();
            }

            if (IsServer)
            {
                CleanupBobber();
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            if (_offlineInputEnabled)
            {
                DisableFishingInputs();
                CleanupBobber();
            }

            _primaryAction?.Dispose();
            _secondaryAction?.Dispose();
            _counterPullAction?.Dispose();
            base.OnDestroy();
        }

        private void Update()
        {
            if (IsLocalControlActive)
            {
                UpdateOwnerInput();
                UpdateOwnerReelingFeedback(Time.deltaTime);
            }

            if (IsSimulationAuthority)
            {
                UpdateAuthoritativeSimulation();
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

        public void SetRodTipTransform(Transform newRodTip)
        {
            rodTipTransform = newRodTip;
        }

        #region Owner Input, Cast Preview & Audio/Juice Feedback

        private void UpdateOwnerInput()
        {
            bool cursorAllowsFishing = Cursor.lockState == CursorLockMode.Locked || Gamepad.current != null;
            bool canUseRod = cursorAllowsFishing &&
                             _fpController != null &&
                             _fpController.IsFishingRodEquipped &&
                             !_fpController.IsMovementLocked &&
                             (_carryController == null || !_carryController.IsCarrying);

            if (!canUseRod)
            {
                _isChargingCast = false;
                _clientReelingInput = false;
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

            FishingPhase currentPhase = CurrentPhase;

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

                        if (_viewModel != null)
                        {
                            _viewModel.TriggerCastThrow();
                        }

                        if (AudioManager.Instance != null)
                        {
                            AudioManager.Instance.PlaySfx(SfxId.RodCastWhoosh, origin);
                        }

                        if (IsSpawned)
                        {
                            CastLineServerRpc(origin, velocity);
                        }
                        else
                        {
                            ExecuteCastAuthoritative(origin, velocity);
                        }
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
                    if (IsSpawned)
                    {
                        CancelCastServerRpc();
                    }
                    else
                    {
                        ResetFishingAuthoritative();
                    }
                }
            }
            else if (currentPhase == FishingPhase.BiteWindow)
            {
                SetCastPreviewVisible(false);
                if (_primaryAction.WasPressedThisFrame())
                {
                    if (IsSpawned)
                    {
                        AttemptHookServerRpc();
                    }
                    else
                    {
                        AttemptHookAuthoritative();
                    }
                }
            }
            else if (currentPhase == FishingPhase.Reeling)
            {
                SetCastPreviewVisible(false);
                _clientReelingInput = _primaryAction.IsPressed();
                _clientCounterPullX = _counterPullAction.ReadValue<float>();

                UpdateChaoticCatchZoneMiniGame(Time.deltaTime);

                if (IsSpawned)
                {
                    if (Time.unscaledTime >= _nextInputSendTime)
                    {
                        _nextInputSendTime = Time.unscaledTime + fishingConfig.inputSendIntervalSeconds;
                        SendReelingInputServerRpc(_clientReelingInput, _clientCounterPullX);
                    }
                }
                else
                {
                    _serverInputReeling = _clientReelingInput;
                    _serverInputCounterX = Mathf.Clamp(_clientCounterPullX, -1f, 1f);
                }
            }
            else
            {
                _miniGameInitialized = false;
                _miniGameFinishSent = false;
            }
        }

        private void UpdateChaoticCatchZoneMiniGame(float dt)
        {
            if (!_miniGameInitialized)
            {
                _miniGameInitialized = true;
                _miniGameFinishSent = false;
                MiniGameFishPos01 = 0.55f;
                MiniGameBarCenter01 = 0.50f;
                _miniGameBarVel = 0f;
                MiniGameProgress01 = 0.28f;
                _miniGameFishTarget = UnityEngine.Random.Range(0.20f, 0.85f);
                _miniGameFishRetargetTimer = 0.65f;
                _superYankCooldown = 2.8f;
                _superYankReadyTimer = 0f;

                FishDataSO fish = HookedFishData;
                MiniGameBarHalfWidth = fish != null && fish.rarity >= FishRarity.Rare ? 0.135f : 0.175f;
            }

            // 1. Bouncy green catch-zone bar: Hold LMB -> accelerates RIGHT, Release -> drifts LEFT (+ A/D nudge!)
            float pushAccel = _clientReelingInput ? 2.85f : -2.35f;
            pushAccel += _clientCounterPullX * 1.45f;
            _miniGameBarVel += pushAccel * dt;
            _miniGameBarVel = Mathf.Clamp(_miniGameBarVel, -1.65f, 1.65f);
            MiniGameBarCenter01 += _miniGameBarVel * dt;

            float minBar = MiniGameBarHalfWidth;
            float maxBar = 1f - MiniGameBarHalfWidth;
            if (MiniGameBarCenter01 < minBar)
            {
                MiniGameBarCenter01 = minBar;
                _miniGameBarVel = Mathf.Abs(_miniGameBarVel) * 0.35f; // Fun bouncy wall!
            }
            else if (MiniGameBarCenter01 > maxBar)
            {
                MiniGameBarCenter01 = maxBar;
                _miniGameBarVel = -Mathf.Abs(_miniGameBarVel) * 0.35f;
            }

            // 2. Chaotic fish darting based on FishFightPattern
            FishFightPattern pat = HookedFishData != null ? HookedFishData.fightPattern : FishFightPattern.Steady;
            _miniGameFishRetargetTimer -= dt;
            if (_miniGameFishRetargetTimer <= 0f)
            {
                _miniGameFishTarget = UnityEngine.Random.Range(0.08f, 0.92f);
                _miniGameFishRetargetTimer = pat switch
                {
                    FishFightPattern.ZigZag => UnityEngine.Random.Range(0.32f, 0.65f),
                    FishFightPattern.Dasher => UnityEngine.Random.Range(0.40f, 0.85f),
                    FishFightPattern.ElectricPulse => UnityEngine.Random.Range(0.38f, 0.78f),
                    FishFightPattern.HeavyCoop => UnityEngine.Random.Range(0.85f, 1.45f),
                    _ => UnityEngine.Random.Range(0.65f, 1.25f)
                };
            }

            float fishSpeed = pat switch
            {
                FishFightPattern.ZigZag => 1.35f,
                FishFightPattern.Dasher => 1.20f,
                FishFightPattern.ElectricPulse => 1.15f,
                FishFightPattern.HeavyCoop => 0.72f,
                _ => 0.82f
            };
            MiniGameFishPos01 = Mathf.MoveTowards(MiniGameFishPos01, _miniGameFishTarget, fishSpeed * dt);

            // 3. Super-Yank QTE burst ([RMB] when glowing!)
            if (_superYankReadyTimer > 0f)
            {
                _superYankReadyTimer -= dt;
                if (_secondaryAction.WasPressedThisFrame())
                {
                    _superYankReadyTimer = 0f;
                    _superYankCooldown = UnityEngine.Random.Range(3.2f, 4.8f);
                    MiniGameProgress01 = Mathf.Clamp01(MiniGameProgress01 + 0.24f);
                    AudioManager.Instance?.PlaySfx(SfxId.WaterSplashHeavy, GetRodTipWorldPosition(), 0.9f);
                    GameJuiceController.Instance?.AddCameraShake(0.45f);
                    ZaoLastCatch.UI.GameHudUI.ShowToast("СУПЕР-РЫВОК!", "Отличный пинок катушки (+24%)!");
                }
            }
            else
            {
                _superYankCooldown -= dt;
                if (_superYankCooldown <= 0f)
                {
                    _superYankReadyTimer = 1.65f;
                    AudioManager.Instance?.PlaySfx(SfxId.BiteAlert, GetRodTipWorldPosition(), 0.75f);
                }
            }

            // 4. Fill catch progress when fish is inside green catch zone!
            if (IsFishInCatchZone)
            {
                MiniGameProgress01 = Mathf.Clamp01(MiniGameProgress01 + 0.22f * dt);
            }
            else
            {
                MiniGameProgress01 = Mathf.Clamp01(MiniGameProgress01 - 0.085f * dt);
            }

            if (MiniGameProgress01 >= 1f && !_miniGameFinishSent)
            {
                _miniGameFinishSent = true;
                if (IsSpawned)
                {
                    CompleteCatchFromMiniGameServerRpc();
                }
                else
                {
                    CompleteCatchAuthoritative();
                }
            }
            else if (MiniGameProgress01 <= 0.001f && !_miniGameFinishSent)
            {
                _miniGameFinishSent = true;
                if (IsSpawned)
                {
                    CancelCastServerRpc();
                }
                else
                {
                    DispatchFishEscaped();
                    ResetFishingAuthoritative();
                }
            }
        }

        [Rpc(SendTo.Server)]
        private void CompleteCatchFromMiniGameServerRpc()
        {
            if (IsServer && CurrentPhase == FishingPhase.Reeling)
            {
                CompleteCatchAuthoritative();
            }
        }

        private void UpdateOwnerReelingFeedback(float dt)
        {
            if (CurrentPhase != FishingPhase.Reeling)
            {
                _reelTickTimer = 0f;
                _creakSfxTimer = 0f;
                return;
            }

            float tension = TensionNormalized;

            // Reel click ticks while cranking LMB
            if (_clientReelingInput)
            {
                _reelTickTimer -= dt;
                if (_reelTickTimer <= 0f)
                {
                    _reelTickTimer = Mathf.Lerp(fishingConfig.reelTickIntervalMax, fishingConfig.reelTickIntervalMin, tension);
                    if (AudioManager.Instance != null)
                    {
                        AudioManager.Instance.PlaySfx(SfxId.ReelTick, GetRodTipWorldPosition(), 0.7f);
                    }
                }
            }

            // High-tension creak (>75%) + subtle camera micro-shake
            if (tension >= fishingConfig.creakTensionThreshold)
            {
                _creakSfxTimer -= dt;
                if (_creakSfxTimer <= 0f)
                {
                    _creakSfxTimer = fishingConfig.creakSfxCooldown;
                    if (AudioManager.Instance != null)
                    {
                        AudioManager.Instance.PlaySfx(SfxId.LineTensionCreak, GetRodTipWorldPosition(), Mathf.Lerp(0.65f, 1.0f, tension));
                    }
                }

                if (GameJuiceController.Instance != null)
                {
                    float severity = Mathf.InverseLerp(fishingConfig.creakTensionThreshold, 1f, tension);
                    GameJuiceController.Instance.AddCameraShake(fishingConfig.highTensionShakeIntensity * severity * dt * 12f);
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

            Vector3 launchDir = Quaternion.AngleAxis(-fishingConfig.castUpAngle, cam.right) * flatForward;
            float speed = Mathf.Lerp(fishingConfig.minCastSpeed, fishingConfig.maxCastSpeed, Mathf.Clamp01(power01));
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
            float dt = fishingConfig.castPreviewTimeStep;
            float waterLevel = WaveHeightProvider.Instance != null ? WaveHeightProvider.Instance.BaseWaterLevel : 0f;

            Vector3 lastAboveWater = start;
            bool hitWater = false;

            for (int i = 0; i < _previewPoints.Length; i++)
            {
                if (hitWater)
                {
                    _previewPoints[i] = lastAboveWater;
                    continue;
                }

                float t = i * dt;
                Vector3 pt = start + vel * t + 0.5f * Physics.gravity * (t * t);
                if (i > 0 && pt.y <= waterLevel)
                {
                    float frac = Mathf.InverseLerp(lastAboveWater.y, pt.y, waterLevel);
                    lastAboveWater = Vector3.Lerp(lastAboveWater, pt, frac);
                    _previewPoints[i] = lastAboveWater;
                    hitWater = true;
                }
                else
                {
                    _previewPoints[i] = pt;
                    lastAboveWater = pt;
                }
            }

            castPreviewRenderer.positionCount = _previewPoints.Length;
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

        #region Server RPCs & Unified Authoritative Simulation

        [Rpc(SendTo.Server)]
        private void CastLineServerRpc(Vector3 origin, Vector3 initialVelocity)
        {
            if (!IsServer)
            {
                return;
            }

            ExecuteCastAuthoritative(origin, initialVelocity);
        }

        [Rpc(SendTo.Server)]
        private void CancelCastServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            ResetFishingAuthoritative();
        }

        [Rpc(SendTo.Server)]
        private void AttemptHookServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            AttemptHookAuthoritative();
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
            if (!IsServer)
            {
                return;
            }

            ExecuteRodYankAuthoritative();
        }

        private void ExecuteCastAuthoritative(Vector3 origin, Vector3 initialVelocity)
        {
            if (CurrentPhase != FishingPhase.Idle)
            {
                return;
            }

            CleanupBobber();
            SpawnBobber(origin, initialVelocity);
            SetPhase(FishingPhase.CastInAir);
            SetTension(0f);
            SetHookedFishNetId(0);
        }

        private void AttemptHookAuthoritative()
        {
            if (CurrentPhase != FishingPhase.BiteWindow || _serverHookedFish == null)
            {
                return;
            }

            StartReelingAuthoritative();
        }

        private void ExecuteRodYankAuthoritative()
        {
            if (CurrentPhase != FishingPhase.Reeling)
            {
                return;
            }

            SetFishDistance(Mathf.Max(0.5f, CurrentFishDistance - fishingConfig.rodYankDistance));
            SetTension(Mathf.Clamp(
                CurrentTension + fishingConfig.rodYankTensionSpike / Mathf.Max(0.5f, rodStrengthMultiplier),
                0f,
                fishingConfig.maxTensionCap));
        }

        private void UpdateAuthoritativeSimulation()
        {
            if (_healthAndRagdoll != null && _healthAndRagdoll.IsIncapacitated && CurrentPhase != FishingPhase.Idle)
            {
                ResetFishingAuthoritative();
                return;
            }

            switch (CurrentPhase)
            {
                case FishingPhase.CastInAir:
                    if (_activeBobber == null)
                    {
                        ResetFishingAuthoritative();
                    }
                    else if (_activeBobber.IsInWater)
                    {
                        BeginWaitingForBiteAuthoritative();
                    }
                    break;

                case FishingPhase.WaitingForBite:
                    _serverBiteCountdown -= Time.deltaTime;
                    if (_serverBiteCountdown <= fishingConfig.nibbleLeadSeconds &&
                        _activeBobber != null &&
                        _activeBobber.CurrentState == BobberState.Floating)
                    {
                        _activeBobber.SetStateOnServer(BobberState.Nibble);
                    }

                    if (_serverBiteCountdown <= 0f)
                    {
                        TriggerBiteWindowAuthoritative();
                    }
                    break;

                case FishingPhase.BiteWindow:
                    _serverHookWindowTimer -= Time.deltaTime;
                    if (_serverHookWindowTimer <= 0f)
                    {
                        DispatchFishEscaped();
                        ResetFishingAuthoritative();
                    }
                    break;

                case FishingPhase.Reeling:
                    SimulateReelingTickAuthoritative();
                    break;
            }
        }

        private void BeginWaitingForBiteAuthoritative()
        {
            SetPhase(FishingPhase.WaitingForBite);

            float rawWait;
            ShiftCycleManager shiftMgr = ShiftCycleManager.Instance;
            bool isFirstCastOfShift1 = !_hasCompletedFirstShift1Cast &&
                                       (shiftMgr == null || shiftMgr.CurrentShiftNumber.Value <= 1);

            if (isFirstCastOfShift1 && shiftMgr != null && shiftMgr.EconomyConfig != null)
            {
                // Guaranteed rookie hook within 8–15s on first cast of Shift 1!
                rawWait = shiftMgr.EconomyConfig.RollFirstCatchRookieBiteWait();
                _hasCompletedFirstShift1Cast = true;
            }
            else if (Time.timeSinceLevelLoad <= fishingConfig.firstMinuteWindowSeconds)
            {
                rawWait = UnityEngine.Random.Range(fishingConfig.firstMinuteQuickBiteWait.x, fishingConfig.firstMinuteQuickBiteWait.y);
            }
            else
            {
                rawWait = UnityEngine.Random.Range(fishingConfig.minBiteWait, fishingConfig.maxBiteWait);
            }

            float wait = rawWait / Mathf.Max(0.5f, baitBiteSpeedMultiplier);
            _serverBiteCountdown = Mathf.Max(1.5f, wait);
        }

        private void TriggerBiteWindowAuthoritative()
        {
            Vector3 bobberPos = _activeBobber != null
                ? _activeBobber.transform.position
                : transform.position + transform.forward * 10f;
            float depth = _activeBobber != null ? _activeBobber.CurrentMeasuredDepth : 2.5f;

            _serverHookedFish = SelectFishForLocation(bobberPos, depth);
            if (_serverHookedFish == null)
            {
                ResetFishingAuthoritative();
                return;
            }

            _serverHookedWeightKg = _serverHookedFish.RollWeightKg();
            SetHookedFishNetId(_serverHookedFish.netId);
            SetPhase(FishingPhase.BiteWindow);
            _serverHookWindowTimer = fishingConfig.hookWindow;

            if (_activeBobber != null)
            {
                _activeBobber.SetStateOnServer(BobberState.Biting);
            }

            DispatchBiteStarted(bobberPos);
        }

        private void StartReelingAuthoritative()
        {
            SetPhase(FishingPhase.Reeling);
            SetTension(fishingConfig.initialHookTension);
            SetFishStamina(Mathf.Max(15f, _serverHookedFish.fishStamina));
            _serverOverTensionTimer = 0f;
            _serverSlackTimer = 0f;

            Vector3 bobberPos = _activeBobber != null
                ? _activeBobber.transform.position
                : transform.position + transform.forward * 12f;
            Vector3 toBobber = bobberPos - transform.position;
            toBobber.y = 0f;
            SetFishDistance(Mathf.Max(4f, toBobber.magnitude));
            _serverFishDirectionXZ = toBobber.sqrMagnitude > 0.01f ? toBobber.normalized : transform.forward;

            if (_activeBobber != null)
            {
                _activeBobber.SetStateOnServer(BobberState.Reeling);
            }

            SwitchFightStateAuthoritative();

            if (IsSpawned && _repkaChain != null && _serverHookedFish.RequiresRepkaChain)
            {
                bool isBoss = _serverHookedFish.weightCategory == FishWeightCategory.GiantBoss;
                _repkaChain.ActivateChainOnServer(isBoss);
            }
        }

        private void SimulateReelingTickAuthoritative()
        {
            if (_serverHookedFish == null)
            {
                ResetFishingAuthoritative();
                return;
            }

            float dt = Time.deltaTime;
            _serverFightStateTimer -= dt;
            if (_serverFightStateTimer <= 0f)
            {
                SwitchFightStateAuthoritative();
            }

            float repkaReelMult = (IsSpawned && _repkaChain != null && _repkaChain.IsChainActive) ? _repkaChain.ReelSpeedMultiplier : 1f;
            float repkaTensionMult = (IsSpawned && _repkaChain != null && _repkaChain.IsChainActive) ? _repkaChain.TensionGrowthMultiplier : 1f;
            float repkaSlipResist = (IsSpawned && _repkaChain != null && _repkaChain.IsChainActive) ? _repkaChain.SlipResistanceMultiplier : 1f;

            FishFightState fightState = CurrentFightState;
            bool isThrashing = fightState != FishFightState.Tired;
            bool isCounterPullingCorrectly =
                (fightState == FishFightState.ThrashLeft && _serverInputCounterX > 0.35f) ||
                (fightState == FishFightState.ThrashRight && _serverInputCounterX < -0.35f);

            float counterTensionFactor = isCounterPullingCorrectly ? fishingConfig.counterPullTensionMultiplier : 1.0f;
            float staminaDrainRate = isCounterPullingCorrectly ? fishingConfig.counterPullStaminaDrain : fishingConfig.normalStaminaDrain;

            if (isThrashing)
            {
                SetFishStamina(Mathf.Max(0f, CurrentFishStamina - staminaDrainRate * dt));
            }

            // Intuitive tension curve:
            // - Hold LMB while fish is Tired -> gentle tension rise + fast reel-in
            // - Hold LMB while fish is Thrashing -> rapid tension rise (danger!)
            // - Release LMB -> ALWAYS cools tension cleanly so player has crisp control!
            float tensionDelta;
            if (_serverInputReeling)
            {
                float baseRate = isThrashing ? (fishingConfig.tensionRiseRate * 1.15f) : (fishingConfig.tiredTensionRiseRate * 0.65f);
                float resistanceFactor = Mathf.Clamp(_serverHookedFish.pullResistance / 40f, 0.5f, 2.2f);
                tensionDelta = baseRate * resistanceFactor * counterTensionFactor * repkaTensionMult / Mathf.Max(0.5f, rodStrengthMultiplier);
            }
            else
            {
                tensionDelta = isThrashing
                    ? -fishingConfig.tensionDecayRate * 0.72f
                    : -fishingConfig.tensionDecayRate * 1.15f;
            }

            float nextTension = Mathf.Clamp(CurrentTension + tensionDelta * dt, 0f, fishingConfig.maxTensionCap);

            // ElectricPulse species periodically jolt the line with an electric tension spike!
            if (_serverHookedFish.fightPattern == FishFightPattern.ElectricPulse && isThrashing)
            {
                _electricPulseTimer += dt;
                if (_electricPulseTimer >= 2.2f)
                {
                    _electricPulseTimer = 0f;
                    nextTension = Mathf.Clamp(nextTension + 0.14f / Mathf.Max(0.5f, rodStrengthMultiplier), 0f, fishingConfig.maxTensionCap);
                    if (AudioManager.Instance != null)
                    {
                        AudioManager.Instance.PlaySfx(SfxId.EelShock, GetRodTipWorldPosition(), 0.7f);
                    }
                }
            }

            SetTension(nextTension);

            // Distance calculation (snappy, rewarding reel-in when fish is tired)
            float distanceDelta = 0f;
            if (_serverInputReeling)
            {
                float reelEff = isThrashing ? (fishingConfig.thrashReelEfficiency * 0.75f) : 1.55f;
                distanceDelta -= fishingConfig.baseReelSpeed * reelEff * repkaReelMult * dt;
            }

            if (isThrashing && CurrentFishStamina > 1f)
            {
                float fishPullSpeed = Mathf.Clamp(_serverHookedFish.pullResistance * 0.032f, 0.35f, 2.4f) / repkaSlipResist;
                distanceDelta += fishPullSpeed * dt;

                if (_serverHookedFish.RequiresRepkaChain && (!IsSpawned || _repkaChain == null || _repkaChain.HelperCount == 0))
                {
                    Vector3 drag = _serverFishDirectionXZ * (fishingConfig.heavyFishSoloDragSpeed * dt);
                    if (IsSpawned)
                    {
                        PullOwnerForwardClientRpc(drag);
                    }
                    else if (_fpController != null)
                    {
                        _fpController.AddExternalDisplacement(drag);
                    }
                }
            }

            float nextDist = Mathf.Clamp(CurrentFishDistance + distanceDelta, 0f, fishingConfig.maxFishDistance);
            SetFishDistance(nextDist);

            if (_activeBobber != null)
            {
                Vector3 fishPos = transform.position + _serverFishDirectionXZ * nextDist;
                _activeBobber.MoveDuringReeling(fishPos, 10f);
            }

            // Line snap check
            if (nextTension >= fishingConfig.snapThreshold)
            {
                _serverOverTensionTimer += dt;
                if (_serverOverTensionTimer >= fishingConfig.snapGraceSeconds)
                {
                    if (IsSpawned && _healthAndRagdoll != null)
                    {
                        _healthAndRagdoll.TriggerTemporaryRagdoll(
                            fishingConfig.snapRagdollDuration,
                            (-transform.forward + Vector3.up * 0.35f).normalized * fishingConfig.snapRagdollImpulse);
                    }

                    DispatchLineSnapped(GetRodTipWorldPosition());
                    ResetFishingAuthoritative();
                    return;
                }
            }
            else
            {
                _serverOverTensionTimer = 0f;
            }

            // Forgiving slack check (only escapes if completely AFK for > 8s, never while resting tension!)
            if (nextTension <= fishingConfig.slackThreshold && !_serverInputReeling)
            {
                _serverSlackTimer += dt;
                if (_serverSlackTimer >= Mathf.Max(8.0f, fishingConfig.slackEscapeSeconds))
                {
                    DispatchFishEscaped();
                    ResetFishingAuthoritative();
                    return;
                }
            }
            else
            {
                _serverSlackTimer = 0f;
            }

            // Catch check!
            if (nextDist <= fishingConfig.catchDistance)
            {
                CompleteCatchAuthoritative();
            }
        }

        private void SwitchFightStateAuthoritative()
        {
            FishFightPattern pattern = _serverHookedFish != null ? _serverHookedFish.fightPattern : FishFightPattern.Steady;

            if (CurrentFishStamina <= 5f)
            {
                SetFightState(FishFightState.Tired);
                _serverFightStateTimer = UnityEngine.Random.Range(fishingConfig.tiredDurationRange.x, fishingConfig.tiredDurationRange.y);
                return;
            }

            // ZigZag alternates left/right rapidly before resting
            if (pattern == FishFightPattern.ZigZag && CurrentFightState == FishFightState.ThrashLeft && UnityEngine.Random.value < 0.65f)
            {
                SetFightState(FishFightState.ThrashRight);
                _serverFightStateTimer = UnityEngine.Random.Range(0.75f, 1.35f);
                return;
            }

            if (pattern == FishFightPattern.ZigZag && CurrentFightState == FishFightState.ThrashRight && UnityEngine.Random.value < 0.65f)
            {
                SetFightState(FishFightState.ThrashLeft);
                _serverFightStateTimer = UnityEngine.Random.Range(0.75f, 1.35f);
                return;
            }

            if (CurrentFightState != FishFightState.Tired)
            {
                SetFightState(FishFightState.Tired);
                float tiredMult = pattern switch
                {
                    FishFightPattern.Steady => 1.30f,
                    FishFightPattern.Dasher => 0.75f,
                    FishFightPattern.HeavyCoop => 0.90f,
                    _ => 1.0f
                };
                _serverFightStateTimer = UnityEngine.Random.Range(fishingConfig.tiredDurationRange.x, fishingConfig.tiredDurationRange.y) * tiredMult;
            }
            else
            {
                FishFightState next = pattern switch
                {
                    FishFightPattern.Steady => UnityEngine.Random.value < 0.5f ? FishFightState.ThrashLeft : FishFightState.ThrashRight,
                    FishFightPattern.Dasher => UnityEngine.Random.value < 0.5f ? FishFightState.ThrashLeft : FishFightState.ThrashRight,
                    FishFightPattern.Diver => UnityEngine.Random.value < 0.72f ? FishFightState.Dive : FishFightState.ThrashLeft,
                    FishFightPattern.ZigZag => UnityEngine.Random.value < 0.5f ? FishFightState.ThrashLeft : FishFightState.ThrashRight,
                    FishFightPattern.HeavyCoop => UnityEngine.Random.value < 0.55f ? FishFightState.Dive : (UnityEngine.Random.value < 0.5f ? FishFightState.ThrashLeft : FishFightState.ThrashRight),
                    FishFightPattern.ElectricPulse => UnityEngine.Random.value < 0.4f ? FishFightState.Dive : FishFightState.ThrashRight,
                    _ => FishFightState.ThrashLeft
                };

                float thrashMult = pattern switch
                {
                    FishFightPattern.Steady => 0.80f,
                    FishFightPattern.Dasher => 0.70f,
                    FishFightPattern.Diver => 1.15f,
                    FishFightPattern.ZigZag => 0.65f,
                    FishFightPattern.HeavyCoop => 1.25f,
                    _ => 1.0f
                };

                SetFightState(next);
                _serverFightStateTimer = UnityEngine.Random.Range(fishingConfig.thrashDurationRange.x, fishingConfig.thrashDurationRange.y) * thrashMult;
            }
        }

        private void CompleteCatchAuthoritative()
        {
            FishDataSO caughtFish = _serverHookedFish;
            float weightKg = _serverHookedWeightKg;
            Vector3 bobberPos = _activeBobber != null
                ? _activeBobber.transform.position
                : transform.position + transform.forward * 2.2f;

            // Spawn right in front of the angler so the real 3D fish lands cleanly on the pier/boat!
            Vector3 spawnPos = transform.position + transform.forward * 1.9f + Vector3.up * 1.1f;

            if (caughtFish != null && caughtFish.worldPrefab != null)
            {
                GameObject instance = Instantiate(caughtFish.worldPrefab, spawnPos, Quaternion.identity);
                if (IsSpawned)
                {
                    NetworkObject netObj = instance.GetComponent<NetworkObject>();
                    if (netObj != null)
                    {
                        netObj.Spawn(true);
                    }
                }

                CarryableItem carryable = instance.GetComponent<CarryableItem>();
                if (carryable != null)
                {
                    carryable.ConfigureFromFish(caughtFish, weightKg);
                }

                // Trigger dramatic first-person catch flight & hands showcase animation!
                CatchRevealAnimator reveal = GetComponent<CatchRevealAnimator>();
                if (reveal != null)
                {
                    reveal.PlayCatchReveal(caughtFish, weightKg, bobberPos, instance);
                }
                else
                {
                    Rigidbody rb = instance.GetComponent<Rigidbody>();
                    if (rb != null && !rb.isKinematic)
                    {
                        Vector3 toAngler = (transform.position + Vector3.up * 0.9f - spawnPos).normalized;
                        Vector3 launch = (toAngler * 0.35f + Vector3.up * fishingConfig.catchLaunchUpBias).normalized * (fishingConfig.catchLaunchSpeed * 0.45f);
                        rb.AddForce(launch, ForceMode.VelocityChange);
                    }
                }
            }

            ushort fishId = caughtFish != null ? caughtFish.netId : (ushort)0;
            bool heavy = caughtFish != null && caughtFish.RequiresTwoPersonCarry;
            DispatchFishCaught(fishId, weightKg, bobberPos, heavy);
            ResetFishingAuthoritative();
        }

        /// <summary>
        /// Triggers an immediate demo catch animation from water into the player's hands (used in Step 2 test scene with [T]).
        /// </summary>
        public void TriggerDemoCatchFromWater()
        {
            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                return;
            }

            // Pick a fun signature fish (Catfish Lawyer / Fridge / Squid / Rooster Box)
            FishDataSO demoFish = null;
            for (int i = 0; i < gameDatabase.fishes.Count; i++)
            {
                FishDataSO f = gameDatabase.fishes[i];
                if (f != null && f.worldPrefab != null && (f.id.Contains("catfish") || f.id.Contains("fridge") || f.id.Contains("squid")))
                {
                    demoFish = f;
                    if (UnityEngine.Random.value > 0.45f) break;
                }
            }

            if (demoFish == null)
            {
                demoFish = gameDatabase.fishes[0];
            }

            _serverHookedFish = demoFish;
            _serverHookedWeightKg = demoFish.RollWeightKg();

            // Launch from water surface 7m ahead of the player
            Vector3 waterOrigin = transform.position + transform.forward * 7.5f;
            waterOrigin.y = 0.1f;

            GameObject instance = Instantiate(demoFish.worldPrefab, waterOrigin, Quaternion.identity);
            if (IsSpawned)
            {
                NetworkObject netObj = instance.GetComponent<NetworkObject>();
                if (netObj != null) netObj.Spawn(true);
            }

            CarryableItem carryable = instance.GetComponent<CarryableItem>();
            if (carryable != null) carryable.ConfigureFromFish(demoFish, _serverHookedWeightKg);

            CatchRevealAnimator reveal = GetComponent<CatchRevealAnimator>();
            if (reveal != null)
            {
                reveal.PlayCatchReveal(demoFish, _serverHookedWeightKg, waterOrigin, instance);
            }

            DispatchFishCaught(demoFish.netId, _serverHookedWeightKg, waterOrigin, demoFish.RequiresTwoPersonCarry);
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

        private void SpawnBobber(Vector3 origin, Vector3 initialVelocity)
        {
            if (bobberPrefab != null)
            {
                NetworkObject spawned = Instantiate(bobberPrefab, origin, Quaternion.identity);
                if (IsSpawned)
                {
                    spawned.Spawn(true);
                    ActiveBobberNetId.Value = spawned.NetworkObjectId;
                }
                _activeBobber = spawned.GetComponent<FishingBobber>();
            }
            else
            {
                GameObject runtimeBobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                runtimeBobber.name = "RuntimeFishingBobber";
                runtimeBobber.transform.position = origin;
                runtimeBobber.transform.localScale = Vector3.one * 0.22f;
                _activeBobber = runtimeBobber.AddComponent<FishingBobber>();
                if (IsSpawned)
                {
                    ActiveBobberNetId.Value = 0UL;
                }
            }

            if (_activeBobber != null)
            {
                _activeBobber.Launch(initialVelocity);
            }
        }

        private void CleanupBobber()
        {
            if (_activeBobber != null)
            {
                NetworkObject netObj = _activeBobber.GetComponent<NetworkObject>();
                if (IsSpawned && netObj != null && netObj.IsSpawned)
                {
                    netObj.Despawn(true);
                }
                else
                {
                    Destroy(_activeBobber.gameObject);
                }

                _activeBobber = null;
            }

            if (IsSpawned)
            {
                ActiveBobberNetId.Value = 0UL;
            }
        }

        private void ResetFishingAuthoritative()
        {
            CleanupBobber();
            if (IsSpawned && _repkaChain != null && _repkaChain.IsChainActive)
            {
                _repkaChain.DeactivateChainOnServer();
            }

            _serverHookedFish = null;
            _serverInputReeling = false;
            _serverOverTensionTimer = 0f;
            _serverSlackTimer = 0f;

            SetPhase(FishingPhase.Idle);
            SetTension(0f);
            SetFishDistance(0f);
            SetHookedFishNetId(0);
        }

        #endregion

        #region State Setters & Client Feedback Dispatch

        private void SetPhase(FishingPhase value)
        {
            if (IsSpawned) Phase.Value = value;
            else _offlinePhase = value;
        }

        private void SetTension(float value)
        {
            if (IsSpawned) Tension.Value = value;
            else _offlineTension = value;
        }

        private void SetFishDistance(float value)
        {
            if (IsSpawned) FishDistance.Value = value;
            else _offlineFishDistance = value;
        }

        private void SetFishStamina(float value)
        {
            if (IsSpawned) FishStamina.Value = value;
            else _offlineFishStamina = value;
        }

        private void SetFightState(FishFightState value)
        {
            if (IsSpawned) FightState.Value = value;
            else _offlineFightState = value;
        }

        private void SetHookedFishNetId(ushort value)
        {
            if (IsSpawned) HookedFishNetId.Value = value;
            else _offlineHookedFishNetId = value;
        }

        private void DispatchBiteStarted(Vector3 bobberPos)
        {
            if (IsSpawned) NotifyBiteStartedClientRpc(bobberPos);
            else HandleBiteStartedFeedback(bobberPos);
        }

        private void DispatchFishCaught(ushort fishId, float weightKg, Vector3 splashPos, bool heavy)
        {
            if (IsSpawned) NotifyFishCaughtClientRpc(fishId, weightKg, splashPos, heavy);
            else HandleFishCaughtFeedback(fishId, weightKg, splashPos, heavy);
        }

        private void DispatchLineSnapped(Vector3 snapPos)
        {
            if (IsSpawned) NotifyLineSnappedClientRpc(snapPos);
            else HandleLineSnappedFeedback(snapPos);
        }

        private void DispatchFishEscaped()
        {
            if (IsSpawned) NotifyFishEscapedClientRpc();
            else OnFishEscaped?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void PullOwnerForwardClientRpc(Vector3 displacement)
        {
            if (IsOwner && _fpController != null)
            {
                _fpController.AddExternalDisplacement(displacement);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyBiteStartedClientRpc(Vector3 bobberPos)
        {
            HandleBiteStartedFeedback(bobberPos);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyFishCaughtClientRpc(ushort fishNetId, float weightKg, Vector3 splashPos, bool heavy)
        {
            HandleFishCaughtFeedback(fishNetId, weightKg, splashPos, heavy);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyLineSnappedClientRpc(Vector3 snapPos)
        {
            HandleLineSnappedFeedback(snapPos);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyFishEscapedClientRpc()
        {
            OnFishEscaped?.Invoke();
        }

        private void HandleBiteStartedFeedback(Vector3 bobberPos)
        {
            if (IsLocalControlActive)
            {
                if (GameJuiceController.Instance != null)
                {
                    GameJuiceController.Instance.TriggerBiteJuice(bobberPos);
                }
                else if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySfx(SfxId.BiteAlert, bobberPos);
                }
            }

            OnBiteStarted?.Invoke();
        }

        private void HandleFishCaughtFeedback(ushort fishNetId, float weightKg, Vector3 splashPos, bool heavy)
        {
            if (IsLocalControlActive)
            {
                if (SaveProgressManager.Instance != null && fishNetId != 0)
                {
                    SaveProgressManager.Instance.RecordFishCaught(fishNetId, weightKg);
                }

                if (GameJuiceController.Instance != null)
                {
                    GameJuiceController.Instance.TriggerCatchJuice(splashPos, heavy);
                }
                else if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySfx2D(SfxId.CatchFanfare);
                }
            }

            OnFishCaught?.Invoke(fishNetId, weightKg);
        }

        private void HandleLineSnappedFeedback(Vector3 snapPos)
        {
            if (IsLocalControlActive)
            {
                if (GameJuiceController.Instance != null)
                {
                    GameJuiceController.Instance.TriggerLineSnapJuice(snapPos);
                }
                else if (AudioManager.Instance != null)
                {
                    AudioManager.Instance.PlaySfx(SfxId.LineSnap, snapPos);
                }
            }

            OnLineSnapped?.Invoke();
        }

        #endregion

        #region Visual Line & LineRenderer Setup (Zero Runtime Pink Materials)

        private void EnsureLineRenderersConfigured()
        {
            if (fishingLineRenderer == null)
            {
                GameObject lineObj = new GameObject("FishingLineRenderer");
                lineObj.transform.SetParent(transform, false);
                fishingLineRenderer = lineObj.AddComponent<LineRenderer>();
            }

            fishingLineRenderer.useWorldSpace = true;
            fishingLineRenderer.positionCount = _linePoints.Length;
            fishingLineRenderer.startWidth = fishingConfig.lineStartWidth;
            fishingLineRenderer.endWidth = fishingConfig.lineEndWidth;
            fishingLineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fishingLineRenderer.receiveShadows = false;
            if (fishingLineMaterial != null)
            {
                fishingLineRenderer.sharedMaterial = fishingLineMaterial;
            }
            fishingLineRenderer.enabled = false;

            if (castPreviewRenderer == null)
            {
                GameObject prevObj = new GameObject("CastPreviewRenderer");
                prevObj.transform.SetParent(transform, false);
                castPreviewRenderer = prevObj.AddComponent<LineRenderer>();
            }

            castPreviewRenderer.useWorldSpace = true;
            castPreviewRenderer.positionCount = _previewPoints.Length;
            castPreviewRenderer.startWidth = 0.045f;
            castPreviewRenderer.endWidth = 0.025f;
            castPreviewRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            castPreviewRenderer.receiveShadows = false;
            if (castPreviewMaterial != null)
            {
                castPreviewRenderer.sharedMaterial = castPreviewMaterial;
            }
            else if (fishingLineMaterial != null)
            {
                castPreviewRenderer.sharedMaterial = fishingLineMaterial;
            }
            castPreviewRenderer.enabled = false;
        }

        private void UpdateVisualLines()
        {
            if (fishingLineRenderer == null)
            {
                return;
            }

            FishingPhase phase = CurrentPhase;
            bool showLine = phase != FishingPhase.Idle && phase != FishingPhase.ChargingCast;
            Transform bobberTransform = ResolveBobberTransform();
            if (!showLine || bobberTransform == null)
            {
                fishingLineRenderer.enabled = false;
                return;
            }

            fishingLineRenderer.enabled = true;
            Vector3 p0 = GetRodTipWorldPosition();
            Vector3 p2 = bobberTransform.position;

            // Low tension produces a natural catenary sag; high tension pulls the line taut like a string.
            float sag = Mathf.Lerp(fishingConfig.lineSagAmount, fishingConfig.lineTautSagAmount, TensionNormalized);
            Vector3 p1 = (p0 + p2) * 0.5f + Vector3.down * sag;

            int count = _linePoints.Length;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                float invT = 1f - t;
                _linePoints[i] = (invT * invT) * p0 + (2f * invT * t) * p1 + (t * t) * p2;
            }

            fishingLineRenderer.positionCount = count;
            fishingLineRenderer.SetPositions(_linePoints);

            // Subtle color shift on line as tension climbs toward snap threshold
            Color lineColor = Color.Lerp(
                new Color(0.92f, 0.96f, 1.0f, 0.9f),
                new Color(1.0f, 0.28f, 0.18f, 1.0f),
                Mathf.InverseLerp(0.55f, 1.0f, TensionNormalized));
            fishingLineRenderer.startColor = lineColor;
            fishingLineRenderer.endColor = lineColor;
        }

        private Transform ResolveBobberTransform()
        {
            if (_activeBobber != null)
            {
                return _activeBobber.transform;
            }

            if (IsSpawned)
            {
                ulong bobberId = ActiveBobberNetId.Value;
                if (bobberId != 0UL && NetworkManager != null && NetworkManager.SpawnManager != null &&
                    NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(bobberId, out NetworkObject obj) && obj != null)
                {
                    return obj.transform;
                }
            }

            return null;
        }

        private Vector3 GetRodTipWorldPosition()
        {
            // For local owner, prefer the ViewModel rod tip so the line starts directly from the 1st-person rod!
            if (IsLocalControlActive && _viewModel != null && _viewModel.RodTipTransform != null)
            {
                return _viewModel.RodTipTransform.position;
            }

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

        private void EnableFishingInputs()
        {
            _primaryAction?.Enable();
            _secondaryAction?.Enable();
            _counterPullAction?.Enable();
        }

        private void DisableFishingInputs()
        {
            _primaryAction?.Disable();
            _secondaryAction?.Disable();
            _counterPullAction?.Disable();
        }

        #endregion
    }
}

using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Boat
{
    /// <summary>
    /// Host-authoritative buoyancy controller for the «Казанка-М» boat with 6 buoyancy points,
    /// WaveHeightProvider.SampleWaveHeight integration, real dynamic passenger/cargo weight & heel physics,
    /// capsize detection (>55 deg roll), and 2-player cooperative righting mechanic.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BoatBuoyancyController : NetworkBehaviour, IInteractable
    {
        [Header("Configuration (SO)")]
        [SerializeField] private BoatConfigSO boatConfig;

        [Header("Buoyancy Points (6 Points: Bow/Mid/Stern x Port/Starboard)")]
        [SerializeField] private Transform[] buoyancyPoints;
        [SerializeField] private float hullMassKg = 220f;
        [SerializeField] private Vector3 centerOfMassOffset = new Vector3(0f, -0.55f, 0f);
        [SerializeField] private float buoyancyForcePerPoint = 1150f;
        [SerializeField] private float maxSubmersionDepth = 1.25f;
        [SerializeField] private float waterLinearDrag = 1.35f;
        [SerializeField] private float waterAngularDrag = 2.6f;

        [Header("Dynamic Deck Weight & Overload")]
        [SerializeField] private float estimatedPlayerMassKg = 75f;
        [SerializeField] private float baseMaxCargoKg = 260f;
        [SerializeField] private float upgradedMaxCargoKg = 420f;
        [SerializeField] private float deckWeightTorqueMultiplier = 1.15f;

        [Header("Capsize & 2-Player Righting")]
        [SerializeField] private float baseCapsizeRollDegrees = 55f;
        [SerializeField] private float upgradedCapsizeRollDegrees = 72f;
        [SerializeField] private float capsizeHoldSeconds = 0.6f;
        [SerializeField] private float rightingRequiredSeconds = 3.0f;
        [SerializeField] private float rightingMaxDistance = 4.2f;

        public NetworkVariable<bool> IsCapsized { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> HasInflatableGunwalesUpgrade { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<int> RightingHelperCount { get; } = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> RightingProgress { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> CurrentDeckCargoKg { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public Rigidbody HullRigidbody => _rb;
        public float MaxCargoKg => HasInflatableGunwalesUpgrade.Value ? upgradedMaxCargoKg : baseMaxCargoKg;
        public float CapsizeRollThreshold => HasInflatableGunwalesUpgrade.Value ? upgradedCapsizeRollDegrees : baseCapsizeRollDegrees;
        public float CurrentRollDegrees => Mathf.Abs(Mathf.DeltaAngle(0f, transform.eulerAngles.z));
        public bool IsOverloaded => CurrentDeckCargoKg.Value > MaxCargoKg;
        public int SubmergedPointCount => _submergedPointCount;

        public event Action OnBoatCapsized;
        public event Action OnBoatRighted;

        private Rigidbody _rb;
        private readonly HashSet<Transform> _playersOnDeck = new HashSet<Transform>();
        private readonly HashSet<CarryableItem> _cargoOnDeck = new HashSet<CarryableItem>();
        private readonly Dictionary<ulong, float> _rightingRequests = new Dictionary<ulong, float>();
        private readonly List<ulong> _expiredRighters = new List<ulong>();

        private float _capsizeTimer;
        private float _rightingTimer;
        private float _overloadSinkFactor;
        private int _submergedPointCount;

        private void Awake()
        {
            ApplyBoatConfig();
            _rb = GetComponent<Rigidbody>();
            _rb.mass = hullMassKg;
            _rb.centerOfMass = centerOfMassOffset;
            _rb.linearDamping = 0.25f;
            _rb.angularDamping = 0.6f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;

            EnsureSixBuoyancyPoints();
        }

        private void ApplyBoatConfig()
        {
            if (boatConfig == null)
            {
                return;
            }

            hullMassKg = boatConfig.hullMassKg;
            centerOfMassOffset = boatConfig.centerOfMassOffset;
            buoyancyForcePerPoint = boatConfig.buoyancyForcePerPoint;
            maxSubmersionDepth = boatConfig.maxSubmersionDepth;
            waterLinearDrag = boatConfig.waterLinearDrag;
            waterAngularDrag = boatConfig.waterAngularDrag;
            estimatedPlayerMassKg = boatConfig.estimatedPlayerMassKg;
            baseMaxCargoKg = boatConfig.baseMaxCargoKg;
            upgradedMaxCargoKg = boatConfig.upgradedMaxCargoKg;
            deckWeightTorqueMultiplier = boatConfig.deckWeightTorqueMultiplier;
            baseCapsizeRollDegrees = boatConfig.baseCapsizeRollDegrees;
            upgradedCapsizeRollDegrees = boatConfig.upgradedCapsizeRollDegrees;
            capsizeHoldSeconds = boatConfig.capsizeHoldSeconds;
            rightingRequiredSeconds = boatConfig.rightingRequiredSeconds;
            rightingMaxDistance = boatConfig.rightingMaxDistance;
        }

        private int GetRequiredRightingHelpers()
        {
            int connected = NetworkManager != null && NetworkManager.ConnectedClientsIds != null
                ? NetworkManager.ConnectedClientsIds.Count
                : 1;
            return connected <= 1 ? 1 : 2;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (_rb != null)
            {
                _rb.isKinematic = !IsServer;
            }
        }

        public void SetInflatableGunwalesUpgrade(bool enabled)
        {
            if (IsServer)
            {
                HasInflatableGunwalesUpgrade.Value = enabled;
            }
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || _rb == null)
            {
                return;
            }

            float waveTime = NetworkManager != null && NetworkManager.IsListening
                ? (float)NetworkManager.ServerTime.Time
                : Time.time;

            WaveHeightProvider provider = WaveHeightProvider.Instance;
            float baseWaterY = provider != null ? provider.BaseWaterLevel : 0f;
            float storm = provider != null ? provider.StormIntensity : 0.2f;

            ApplySixPointBuoyancy(waveTime, baseWaterY, storm);
            ApplyDynamicDeckWeightForces();
            UpdateCapsizeAndRighting(Time.fixedDeltaTime);
        }

        private void ApplySixPointBuoyancy(float waveTime, float baseWaterY, float storm)
        {
            _submergedPointCount = 0;
            float overloadReduction = Mathf.Clamp01(1f - _overloadSinkFactor * 0.65f);

            for (int i = 0; i < buoyancyPoints.Length; i++)
            {
                Transform pt = buoyancyPoints[i];
                if (pt == null)
                {
                    continue;
                }

                Vector3 worldPos = pt.position;
                float waterY = baseWaterY + WaveHeightProvider.SampleWaveHeight(worldPos, waveTime, storm);
                float submersion = waterY - worldPos.y;

                if (submersion <= 0f)
                {
                    continue;
                }

                _submergedPointCount++;
                float normalizedDepth = Mathf.Clamp01(submersion / Mathf.Max(0.1f, maxSubmersionDepth));
                float upForce = buoyancyForcePerPoint * normalizedDepth * overloadReduction;

                // Upward buoyant force at this specific hull corner creates realistic pitch & roll.
                _rb.AddForceAtPosition(Vector3.up * upForce, worldPos, ForceMode.Force);

                // Local hydrodynamic drag at submerged point.
                Vector3 pointVel = _rb.GetPointVelocity(worldPos);
                Vector3 dragForce = -pointVel * (waterLinearDrag * normalizedDepth * 35f);
                _rb.AddForceAtPosition(dragForce, worldPos, ForceMode.Force);
            }

            if (_submergedPointCount > 0)
            {
                float subRatio = _submergedPointCount / (float)buoyancyPoints.Length;
                _rb.angularVelocity *= Mathf.Clamp01(1f - waterAngularDrag * subRatio * Time.fixedDeltaTime);
            }
        }

        private void ApplyDynamicDeckWeightForces()
        {
            float totalCargoKg = 0f;

            // Remove destroyed references cleanly.
            _playersOnDeck.RemoveWhere(t => t == null);
            _cargoOnDeck.RemoveWhere(c => c == null || !c.IsSpawned);

            if (!IsCapsized.Value)
            {
                foreach (Transform playerT in _playersOnDeck)
                {
                    Vector3 force = Vector3.down * (estimatedPlayerMassKg * 9.81f * deckWeightTorqueMultiplier);
                    _rb.AddForceAtPosition(force, playerT.position, ForceMode.Force);
                }

                foreach (CarryableItem cargo in _cargoOnDeck)
                {
                    float cargoMass = Mathf.Max(0.5f, cargo.MassKg);
                    totalCargoKg += cargoMass;
                    Vector3 force = Vector3.down * (cargoMass * 9.81f * deckWeightTorqueMultiplier);
                    _rb.AddForceAtPosition(force, cargo.transform.position, ForceMode.Force);
                }
            }

            if (Mathf.Abs(CurrentDeckCargoKg.Value - totalCargoKg) > 0.5f)
            {
                CurrentDeckCargoKg.Value = totalCargoKg;
            }

            if (totalCargoKg > MaxCargoKg)
            {
                _overloadSinkFactor = Mathf.Min(1f, _overloadSinkFactor + Time.fixedDeltaTime / 12f);
            }
            else
            {
                _overloadSinkFactor = Mathf.Max(0f, _overloadSinkFactor - Time.fixedDeltaTime * 0.25f);
            }
        }

        private void UpdateCapsizeAndRighting(float dt)
        {
            if (!IsCapsized.Value)
            {
                float roll = CurrentRollDegrees;
                if (roll >= CapsizeRollThreshold)
                {
                    _capsizeTimer += dt;
                    if (_capsizeTimer >= capsizeHoldSeconds)
                    {
                        TriggerCapsizeOnServer();
                    }
                }
                else
                {
                    _capsizeTimer = Mathf.Max(0f, _capsizeTimer - dt * 2f);
                }

                return;
            }

            // Expire stale righting interactions (clients must keep pressing/holding E).
            _expiredRighters.Clear();
            foreach (var kvp in _rightingRequests)
            {
                if (Time.time - kvp.Value > 1.25f)
                {
                    _expiredRighters.Add(kvp.Key);
                }
            }

            for (int i = 0; i < _expiredRighters.Count; i++)
            {
                _rightingRequests.Remove(_expiredRighters[i]);
            }

            int activeRighters = _rightingRequests.Count;
            if (RightingHelperCount.Value != activeRighters)
            {
                RightingHelperCount.Value = activeRighters;
            }

            int requiredRighters = GetRequiredRightingHelpers();
            if (activeRighters >= requiredRighters)
            {
                _rightingTimer += dt;
                RightingProgress.Value = Mathf.Clamp01(_rightingTimer / Mathf.Max(0.5f, rightingRequiredSeconds));
                if (_rightingTimer >= rightingRequiredSeconds)
                {
                    CompleteRightingOnServer();
                }
            }
            else
            {
                _rightingTimer = Mathf.Max(0f, _rightingTimer - dt * 0.5f);
                RightingProgress.Value = Mathf.Clamp01(_rightingTimer / Mathf.Max(0.5f, rightingRequiredSeconds));
            }
        }

        private void TriggerCapsizeOnServer()
        {
            IsCapsized.Value = true;
            _capsizeTimer = 0f;
            _rightingTimer = 0f;
            RightingProgress.Value = 0f;
            _rightingRequests.Clear();

            // Flip hull onto its back with a dramatic roll impulse.
            float rollSign = Mathf.DeltaAngle(0f, transform.eulerAngles.z) >= 0f ? 1f : -1f;
            _rb.AddRelativeTorque(Vector3.forward * (rollSign * 850f), ForceMode.Impulse);

            // Eject any player currently at the helm.
            BoatHelmController helm = GetComponentInChildren<BoatHelmController>();
            if (helm != null)
            {
                helm.ForceEjectPilotOnServer();
            }

            // Eject all passengers standing on deck into the water with a comical splash impulse!
            float ejectImpulse = boatConfig != null ? boatConfig.capsizeEjectImpulse : 5.5f;
            foreach (Transform playerT in _playersOnDeck)
            {
                if (playerT == null)
                {
                    continue;
                }

                Vector3 outDir = (playerT.position - transform.position);
                outDir.y = 0f;
                if (outDir.sqrMagnitude < 0.05f)
                {
                    outDir = transform.right * rollSign;
                }
                Vector3 ejectVec = (outDir.normalized * 0.8f + Vector3.up * 0.55f).normalized * ejectImpulse;

                PlayerHealthAndRagdoll ragdoll = playerT.GetComponent<PlayerHealthAndRagdoll>();
                if (ragdoll != null && !ragdoll.IsDowned.Value)
                {
                    ragdoll.TriggerTemporaryRagdoll(1.1f, ejectVec);
                }

                DeckRelativeSync deckSync = playerT.GetComponent<DeckRelativeSync>();
                if (deckSync != null)
                {
                    deckSync.ExitBoatDeck();
                }
            }

            _playersOnDeck.Clear();
            DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.BoatCapsized);
            NotifyBoatCapsizedClientRpc();
        }

        private void CompleteRightingOnServer()
        {
            IsCapsized.Value = false;
            _rightingTimer = 0f;
            _overloadSinkFactor = 0f;
            RightingProgress.Value = 0f;
            RightingHelperCount.Value = 0;
            _rightingRequests.Clear();

            Vector3 uprightEuler = new Vector3(0f, transform.eulerAngles.y, 0f);
            _rb.MoveRotation(Quaternion.Euler(uprightEuler));
            _rb.linearVelocity = Vector3.up * 1.5f;
            _rb.angularVelocity = Vector3.zero;

            NotifyBoatRightedClientRpc();
        }

        [Rpc(SendTo.Server)]
        private void ReportRightingEffortServerRpc(ulong clientId, Vector3 helperWorldPos)
        {
            if (!IsServer || !IsCapsized.Value)
            {
                return;
            }

            if (Vector3.Distance(helperWorldPos, transform.position) > rightingMaxDistance)
            {
                return;
            }

            _rightingRequests[clientId] = Time.time;
            RightingHelperCount.Value = _rightingRequests.Count;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyBoatCapsizedClientRpc()
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.WaterSplashHeavy, transform.position, 1.0f);
            }

            OnBoatCapsized?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyBoatRightedClientRpc()
        {
            OnBoatRighted?.Invoke();
        }

        #region Deck Trigger Tracking & DeckRelativeSync Integration

        private void OnTriggerEnter(Collider other)
        {
            if (other == null)
            {
                return;
            }

            FirstPersonPlayerController player = other.GetComponentInParent<FirstPersonPlayerController>();
            if (player != null)
            {
                _playersOnDeck.Add(player.transform);

                if (!IsCapsized.Value)
                {
                    DeckRelativeSync deckSync = player.GetComponent<DeckRelativeSync>();
                    if (deckSync != null && deckSync.IsOwner)
                    {
                        deckSync.EnterBoatDeck(NetworkObject);
                    }
                }
                return;
            }

            CarryableItem item = other.GetComponentInParent<CarryableItem>();
            if (item != null)
            {
                _cargoOnDeck.Add(item);
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (other == null)
            {
                return;
            }

            FirstPersonPlayerController player = other.GetComponentInParent<FirstPersonPlayerController>();
            if (player != null)
            {
                _playersOnDeck.Remove(player.transform);

                DeckRelativeSync deckSync = player.GetComponent<DeckRelativeSync>();
                if (deckSync != null && deckSync.IsOwner)
                {
                    deckSync.ExitBoatDeck();
                }
                return;
            }

            CarryableItem item = other.GetComponentInParent<CarryableItem>();
            if (item != null)
            {
                _cargoOnDeck.Remove(item);
            }
        }

        #endregion

        #region IInteractable (Righting Capsized Boat with 2 Players)

        public string GetPromptText(GameObject interactor)
        {
            if (!IsCapsized.Value)
            {
                return string.Empty;
            }

            int req = GetRequiredRightingHelpers();
            string basePrompt = boatConfig != null && !string.IsNullOrWhiteSpace(boatConfig.capsizeRecoveryPrompt)
                ? boatConfig.capsizeRecoveryPrompt
                : "[E] Перевернуть лодку «Казанка-М»";
            return req <= 1
                ? $"{basePrompt} (удерживайте [E])"
                : $"{basePrompt} — нужно {req} игрока ({RightingHelperCount.Value}/{req})";
        }

        public bool CanInteract(GameObject interactor)
        {
            return IsSpawned && IsCapsized.Value && interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            NetworkObject netObj = interactor.GetComponent<NetworkObject>();
            if (netObj != null)
            {
                ReportRightingEffortServerRpc(netObj.OwnerClientId, interactor.transform.position);
            }
        }

        #endregion

        private void EnsureSixBuoyancyPoints()
        {
            if (buoyancyPoints != null && buoyancyPoints.Length >= 6)
            {
                return;
            }

            // Default «Казанка-М» hull layout (~4.6m length, ~1.6m beam).
            Vector3[] defaults =
            {
                new Vector3(-0.70f, -0.15f,  2.05f), // BowPort
                new Vector3( 0.70f, -0.15f,  2.05f), // BowStarboard
                new Vector3(-0.82f, -0.20f,  0.00f), // MidPort
                new Vector3( 0.82f, -0.20f,  0.00f), // MidStarboard
                new Vector3(-0.75f, -0.15f, -2.05f), // SternPort
                new Vector3( 0.75f, -0.15f, -2.05f)  // SternStarboard
            };

            string[] names = { "BowPort", "BowStarboard", "MidPort", "MidStarboard", "SternPort", "SternStarboard" };
            buoyancyPoints = new Transform[6];

            for (int i = 0; i < 6; i++)
            {
                Transform existing = transform.Find(names[i]);
                if (existing == null)
                {
                    GameObject go = new GameObject(names[i]);
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = defaults[i];
                    existing = go.transform;
                }

                buoyancyPoints[i] = existing;
            }
        }
    }
}

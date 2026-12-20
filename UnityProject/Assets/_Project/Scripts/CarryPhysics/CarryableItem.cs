using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.CarryPhysics
{
    /// <summary>
    /// Host-authoritative & offline-capable physical carryable object (fish, prop, crate, or downed teammate body).
    /// Supports 1-player carry and 2-player dual ConfigurableJoint carry (HandleLeft + HandleRight)
    /// with MaximumForce clamping, soft pull at >2.6m, force drop at >3.5m, impact quality damage, and water buoyancy/sinking.
    /// Also works smoothly in offline/solo test scenes without a running NetworkManager.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class CarryableItem : NetworkBehaviour, IInteractable
    {
        public const ulong NoHolderClientId = ulong.MaxValue;

        [Header("Item Metadata")]
        [SerializeField] private ushort fishNetId;
        [SerializeField] private string itemDisplayName = "Улов";
        [SerializeField] private float massKg = 15f;
        [SerializeField] private int basePriceRubles = 50;
        [SerializeField] private bool isMetalOrHeavySink;
        [SerializeField] private bool requiresTwoPlayers;
        [SerializeField] private bool isPlayerBody;

        [Header("Grab Handles")]
        [Tooltip("Left / Front grab handle transform. Auto-created if unassigned.")]
        [SerializeField] private Transform handleLeft;
        [Tooltip("Right / Back grab handle transform (used for 2-player carry). Auto-created if unassigned.")]
        [SerializeField] private Transform handleRight;

        [Header("Dual ConfigurableJoint Settings")]
        [SerializeField] private float jointPositionSpring = 2100f;
        [SerializeField] private float jointPositionDamper = 150f;
        [SerializeField] private float jointMaximumForce = 4000f;
        [SerializeField] private float softStretchDistance = 2.6f;
        [SerializeField] private float breakStretchDistance = 3.5f;
        [SerializeField] private float breakStretchGraceSeconds = 0.4f;
        [SerializeField] private float softPullStrength = 3.2f;

        [Header("Impact Quality & Water Physics")]
        [SerializeField] private float impactDamageSpeedThreshold = 4.5f;
        [SerializeField] private float impactQualityPenalty = 0.15f;
        [SerializeField] private float minQualityMultiplier = 0.55f;
        [SerializeField] private float organicFloatBuoyancy = 14f;
        [SerializeField] private float metalSinkForce = 28f;

        public NetworkVariable<ulong> HolderLeftClientId { get; } = new NetworkVariable<ulong>(
            NoHolderClientId,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<ulong> HolderRightClientId { get; } = new NetworkVariable<ulong>(
            NoHolderClientId,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> QualityMultiplier { get; } = new NetworkVariable<float>(
            1f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsSubmerged { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public ushort FishNetId => fishNetId;
        public string ItemDisplayName => itemDisplayName;
        public float MassKg => massKg;
        public int BasePriceRubles => basePriceRubles;
        public bool IsMetalOrHeavySink => isMetalOrHeavySink;
        public bool RequiresTwoPlayers => requiresTwoPlayers || massKg > 35f;
        public bool IsPlayerBody => isPlayerBody;
        public Transform HandleLeft => handleLeft;
        public Transform HandleRight => handleRight;

        public int ActiveHolderCount => IsSpawned
            ? (HolderLeftClientId.Value != NoHolderClientId ? 1 : 0) +
              (HolderRightClientId.Value != NoHolderClientId ? 1 : 0)
            : (_offlineHolder != null ? 1 : 0);

        public event Action<float, float> OnQualityDamaged;
        public event Action<ulong> OnHolderForcedDrop;

        private Rigidbody _rb;
        private Rigidbody _leftAnchorRb;
        private Rigidbody _rightAnchorRb;
        private ConfigurableJoint _leftJoint;
        private ConfigurableJoint _rightJoint;
        private PlayerCarryController _leftHolderController;
        private PlayerCarryController _rightHolderController;
        private PlayerCarryController _offlineHolder;
        private float _stretchViolationTimer;
        private float _lastImpactDamageTime;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            EnsureHandlesExist();
            ApplyMassToRigidbody();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (_rb != null)
            {
                // Host-authoritative physics; clients follow interpolated NetworkTransform.
                _rb.isKinematic = !IsServer;
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer)
            {
                ReleaseHandleInternal(isLeft: true, applyThrow: false, Vector3.zero);
                ReleaseHandleInternal(isLeft: false, applyThrow: false, Vector3.zero);
            }

            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Configures this carryable item from a FishDataSO on spawn (server-side or offline).
        /// </summary>
        public void ConfigureFromFish(FishDataSO fish, float rolledWeightKg)
        {
            if (fish == null)
            {
                return;
            }

            fishNetId = fish.netId;
            itemDisplayName = fish.displayName;
            massKg = Mathf.Max(0.5f, rolledWeightKg);
            basePriceRubles = fish.basePriceRubles;
            isMetalOrHeavySink = fish.sinksInWater;
            requiresTwoPlayers = fish.RequiresTwoPersonCarry;
            isPlayerBody = false;

            ApplyMassToRigidbody();
        }

        /// <summary>
        /// Configures this carryable item as a downed teammate body (75 kg, 15 ruble biomass value).
        /// </summary>
        public void ConfigureAsPlayerBody(string playerName)
        {
            fishNetId = 0;
            itemDisplayName = string.IsNullOrEmpty(playerName) ? "Тело товарища" : $"Тело: {playerName}";
            massKg = 75f;
            basePriceRubles = 15;
            isMetalOrHeavySink = false;
            requiresTwoPlayers = true;
            isPlayerBody = true;

            ApplyMassToRigidbody();
        }

        public int GetCurrentSaleValue()
        {
            float qual = IsSpawned ? QualityMultiplier.Value : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(basePriceRubles * qual));
        }

        public bool IsHeldBy(ulong clientId)
        {
            return IsSpawned && (HolderLeftClientId.Value == clientId || HolderRightClientId.Value == clientId);
        }

        public float GetCarrySpeedMultiplier()
        {
            int holders = ActiveHolderCount;
            if (massKg <= 8f)
            {
                return 1f;
            }

            if (massKg <= 35f)
            {
                return 0.80f;
            }

            if (massKg <= 120f)
            {
                return holders >= 2 ? 0.85f : 0.42f;
            }

            return holders >= 2 ? 0.68f : 0.28f;
        }

        #region Local Offline Carry (Solo Playground Support)

        public bool GrabLocalOffline(PlayerCarryController holder)
        {
            if (holder == null || _offlineHolder != null)
            {
                return false;
            }

            _offlineHolder = holder;
            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = false;
                _rb.linearDamping = 6f;
                _rb.angularDamping = 6f;
                _rb.WakeUp();
            }

            return true;
        }

        public void ReleaseLocalOffline(PlayerCarryController holder, bool applyThrow, Vector3 throwVelocity)
        {
            if (_offlineHolder != holder)
            {
                return;
            }

            _offlineHolder = null;
            if (_rb != null)
            {
                _rb.useGravity = true;
                _rb.linearDamping = 0.35f;
                _rb.angularDamping = 0.8f;
                if (applyThrow)
                {
                    _rb.linearVelocity = throwVelocity;
                }
            }
        }

        #endregion

        #region IInteractable

        public string GetPromptText(GameObject interactor)
        {
            int holders = ActiveHolderCount;
            if (RequiresTwoPlayers)
            {
                if (holders == 0)
                {
                    return $"[E] Поднять: {itemDisplayName} ({massKg:F0} кг, лучше вдвоём)";
                }

                if (holders == 1)
                {
                    return $"[E] Помочь нести: {itemDisplayName} (2-я точка хвата)";
                }

                return $"«{itemDisplayName}» уже несут вдвоём";
            }

            return $"[E] Поднять: {itemDisplayName} ({massKg:F1} кг)";
        }

        public bool CanInteract(GameObject interactor)
        {
            if (interactor == null)
            {
                return false;
            }

            PlayerCarryController carry = interactor.GetComponent<PlayerCarryController>();
            if (carry == null || carry.IsCarrying)
            {
                return false;
            }

            if (!IsSpawned)
            {
                return _offlineHolder == null;
            }

            if (!RequiresTwoPlayers && ActiveHolderCount >= 1)
            {
                return false;
            }

            return HolderLeftClientId.Value == NoHolderClientId || HolderRightClientId.Value == NoHolderClientId;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            PlayerCarryController carry = interactor.GetComponent<PlayerCarryController>();
            if (carry != null)
            {
                carry.RequestGrabItem(this);
            }
        }

        #endregion

        #region Server Grab / Release

        [Rpc(SendTo.Server)]
        public void RequestGrabServerRpc(ulong requesterClientId, Vector3 requesterPosition)
        {
            if (!IsServer)
            {
                return;
            }

            if (IsHeldBy(requesterClientId))
            {
                return;
            }

            bool assignLeft;
            if (HolderLeftClientId.Value == NoHolderClientId && HolderRightClientId.Value == NoHolderClientId)
            {
                float distLeft = Vector3.SqrMagnitude(requesterPosition - handleLeft.position);
                float distRight = Vector3.SqrMagnitude(requesterPosition - handleRight.position);
                assignLeft = !RequiresTwoPlayers || distLeft <= distRight;
            }
            else if (HolderLeftClientId.Value == NoHolderClientId)
            {
                assignLeft = true;
            }
            else if (RequiresTwoPlayers && HolderRightClientId.Value == NoHolderClientId)
            {
                assignLeft = false;
            }
            else
            {
                return;
            }

            PlayerCarryController holder = FindPlayerCarryController(requesterClientId);
            if (holder == null)
            {
                return;
            }

            AttachHandleOnServer(assignLeft, requesterClientId, holder);
            ConfirmGrabClientRpc(requesterClientId, assignLeft);
        }

        [Rpc(SendTo.Server)]
        public void RequestReleaseServerRpc(ulong requesterClientId, bool applyThrow, Vector3 throwImpulse)
        {
            if (!IsServer)
            {
                return;
            }

            if (HolderLeftClientId.Value == requesterClientId)
            {
                ReleaseHandleInternal(isLeft: true, applyThrow, throwImpulse);
            }
            else if (HolderRightClientId.Value == requesterClientId)
            {
                ReleaseHandleInternal(isLeft: false, applyThrow, throwImpulse);
            }
        }

        /// <summary>
        /// Server-authoritative playful steal: transfers this item from one teammate's hands to another's.
        /// </summary>
        public bool TransferHolderOnServer(ulong fromClientId, ulong toClientId)
        {
            if (!IsServer || isPlayerBody || fromClientId == toClientId)
            {
                return false;
            }

            bool wasLeft = HolderLeftClientId.Value == fromClientId;
            bool wasRight = HolderRightClientId.Value == fromClientId;
            if (!wasLeft && !wasRight)
            {
                return false;
            }

            PlayerCarryController thief = FindPlayerCarryController(toClientId);
            if (thief == null || thief.IsCarrying)
            {
                return false;
            }

            ReleaseHandleInternal(wasLeft, applyThrow: false, Vector3.zero);
            ForceDropHolderClientRpc(fromClientId);

            AttachHandleOnServer(wasLeft, toClientId, thief);
            ConfirmGrabClientRpc(toClientId, wasLeft);
            return true;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ConfirmGrabClientRpc(ulong targetClientId, bool grabbedLeftHandle)
        {
            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId)
            {
                return;
            }

            PlayerCarryController localCarry = FindPlayerCarryController(targetClientId);
            if (localCarry != null)
            {
                localCarry.NotifyGrabConfirmed(this, grabbedLeftHandle);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ForceDropHolderClientRpc(ulong targetClientId)
        {
            OnHolderForcedDrop?.Invoke(targetClientId);

            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId)
            {
                return;
            }

            PlayerCarryController localCarry = FindPlayerCarryController(targetClientId);
            if (localCarry != null)
            {
                localCarry.NotifyForcedDrop(this);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ApplySoftStretchPullClientRpc(ulong targetClientId, Vector3 pullDisplacement)
        {
            if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId)
            {
                return;
            }

            PlayerCarryController localCarry = FindPlayerCarryController(targetClientId);
            if (localCarry != null)
            {
                localCarry.ApplyExternalPull(pullDisplacement);
            }
        }

        private void AttachHandleOnServer(bool isLeft, ulong clientId, PlayerCarryController holder)
        {
            _rb.isKinematic = false;
            _rb.WakeUp();

            Transform handle = isLeft ? handleLeft : handleRight;
            GameObject anchorObj = new GameObject($"CarryAnchor_{(isLeft ? "L" : "R")}_{clientId}");
            anchorObj.transform.position = holder.GetCarryAnchorWorldPosition();
            anchorObj.transform.rotation = holder.transform.rotation;

            Rigidbody anchorRb = anchorObj.AddComponent<Rigidbody>();
            anchorRb.isKinematic = true;
            anchorRb.interpolation = RigidbodyInterpolation.Interpolate;

            ConfigurableJoint joint = gameObject.AddComponent<ConfigurableJoint>();
            joint.connectedBody = anchorRb;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = transform.InverseTransformPoint(handle.position);
            joint.connectedAnchor = Vector3.zero;
            joint.xMotion = ConfigurableJointMotion.Free;
            joint.yMotion = ConfigurableJointMotion.Free;
            joint.zMotion = ConfigurableJointMotion.Free;
            joint.angularXMotion = ConfigurableJointMotion.Free;
            joint.angularYMotion = ConfigurableJointMotion.Free;
            joint.angularZMotion = ConfigurableJointMotion.Free;

            JointDrive drive = new JointDrive
            {
                positionSpring = jointPositionSpring,
                positionDamper = jointPositionDamper,
                maximumForce = jointMaximumForce
            };

            joint.xDrive = drive;
            joint.yDrive = drive;
            joint.zDrive = drive;
            joint.enableCollision = false;

            if (isLeft)
            {
                ReleaseHandleInternal(isLeft: true, applyThrow: false, Vector3.zero);
                _leftAnchorRb = anchorRb;
                _leftJoint = joint;
                _leftHolderController = holder;
                HolderLeftClientId.Value = clientId;
            }
            else
            {
                ReleaseHandleInternal(isLeft: false, applyThrow: false, Vector3.zero);
                _rightAnchorRb = anchorRb;
                _rightJoint = joint;
                _rightHolderController = holder;
                HolderRightClientId.Value = clientId;
            }
        }

        private void ReleaseHandleInternal(bool isLeft, bool applyThrow, Vector3 throwImpulse)
        {
            if (isLeft)
            {
                if (_leftJoint != null)
                {
                    Destroy(_leftJoint);
                    _leftJoint = null;
                }

                if (_leftAnchorRb != null)
                {
                    Destroy(_leftAnchorRb.gameObject);
                    _leftAnchorRb = null;
                }

                _leftHolderController = null;
                if (IsSpawned)
                {
                    HolderLeftClientId.Value = NoHolderClientId;
                }
            }
            else
            {
                if (_rightJoint != null)
                {
                    Destroy(_rightJoint);
                    _rightJoint = null;
                }

                if (_rightAnchorRb != null)
                {
                    Destroy(_rightAnchorRb.gameObject);
                    _rightAnchorRb = null;
                }

                _rightHolderController = null;
                if (IsSpawned)
                {
                    HolderRightClientId.Value = NoHolderClientId;
                }
            }

            if (applyThrow && _rb != null && !_rb.isKinematic && ActiveHolderCount == 0)
            {
                _rb.AddForce(throwImpulse, ForceMode.Impulse);
            }
        }

        #endregion

        #region Server & Offline Physics Simulation

        private void FixedUpdate()
        {
            if (_rb == null)
            {
                return;
            }

            if (!IsSpawned)
            {
                UpdateOfflineCarryPhysics();
                UpdateWaterPhysics();
                return;
            }

            if (!IsServer)
            {
                return;
            }

            UpdateAnchorTransforms();
            UpdateAntiStretchConstraint();
            UpdateWaterPhysics();
        }

        private void UpdateOfflineCarryPhysics()
        {
            if (_offlineHolder == null)
            {
                return;
            }

            Vector3 targetPos = _offlineHolder.GetCarryAnchorWorldPosition();
            Vector3 toTarget = targetPos - _rb.position;
            if (toTarget.magnitude > breakStretchDistance)
            {
                PlayerCarryController holder = _offlineHolder;
                ReleaseLocalOffline(holder, applyThrow: false, Vector3.zero);
                holder.NotifyForcedDrop(this);
                return;
            }

            // Smooth velocity-driven spring follow (zero jitter, respects pier/wall colliders!)
            _rb.linearVelocity = Vector3.ClampMagnitude(toTarget * 14f, 12f);
            Quaternion targetRot = Quaternion.LookRotation(
                Vector3.ProjectOnPlane(_offlineHolder.transform.forward, Vector3.up).normalized,
                Vector3.up);
            _rb.MoveRotation(Quaternion.Slerp(_rb.rotation, targetRot, Mathf.Clamp01(Time.fixedDeltaTime * 8f)));
        }

        private void UpdateAnchorTransforms()
        {
            if (_leftAnchorRb != null)
            {
                if (_leftHolderController == null)
                {
                    ReleaseHandleInternal(isLeft: true, applyThrow: false, Vector3.zero);
                }
                else
                {
                    _leftAnchorRb.MovePosition(_leftHolderController.GetCarryAnchorWorldPosition());
                    _leftAnchorRb.MoveRotation(_leftHolderController.transform.rotation);
                }
            }

            if (_rightAnchorRb != null)
            {
                if (_rightHolderController == null)
                {
                    ReleaseHandleInternal(isLeft: false, applyThrow: false, Vector3.zero);
                }
                else
                {
                    _rightAnchorRb.MovePosition(_rightHolderController.GetCarryAnchorWorldPosition());
                    _rightAnchorRb.MoveRotation(_rightHolderController.transform.rotation);
                }
            }
        }

        private void UpdateAntiStretchConstraint()
        {
            if (_leftHolderController == null || _rightHolderController == null)
            {
                _stretchViolationTimer = 0f;
                return;
            }

            Vector3 posL = _leftHolderController.transform.position;
            Vector3 posR = _rightHolderController.transform.position;
            float distance = Vector3.Distance(posL, posR);

            if (distance > softStretchDistance)
            {
                Vector3 center = (posL + posR) * 0.5f;
                float excess = distance - softStretchDistance;
                float pullMag = excess * softPullStrength * Time.fixedDeltaTime;

                Vector3 pullL = (center - posL).normalized * pullMag;
                Vector3 pullR = (center - posR).normalized * pullMag;
                pullL.y = 0f;
                pullR.y = 0f;

                ApplySoftStretchPullClientRpc(HolderLeftClientId.Value, pullL);
                ApplySoftStretchPullClientRpc(HolderRightClientId.Value, pullR);
            }

            if (distance > breakStretchDistance)
            {
                _stretchViolationTimer += Time.fixedDeltaTime;
                if (_stretchViolationTimer >= breakStretchGraceSeconds)
                {
                    float distLeftToItem = Vector3.SqrMagnitude(posL - transform.position);
                    float distRightToItem = Vector3.SqrMagnitude(posR - transform.position);
                    bool dropLeft = distLeftToItem >= distRightToItem;
                    ulong droppedClient = dropLeft ? HolderLeftClientId.Value : HolderRightClientId.Value;

                    ReleaseHandleInternal(dropLeft, applyThrow: false, Vector3.zero);
                    ForceDropHolderClientRpc(droppedClient);
                    _stretchViolationTimer = 0f;
                }
            }
            else
            {
                _stretchViolationTimer = 0f;
            }
        }

        private void UpdateWaterPhysics()
        {
            if (_offlineHolder != null)
            {
                return;
            }

            WaveHeightProvider waves = WaveHeightProvider.Instance;
            if (waves == null)
            {
                return;
            }

            float waterY = waves.GetHeightAt(transform.position);
            float submersion = waterY - transform.position.y;
            bool submerged = submersion > 0f;

            if (IsSpawned && IsSubmerged.Value != submerged)
            {
                IsSubmerged.Value = submerged;
            }

            if (!submerged)
            {
                return;
            }

            if (isMetalOrHeavySink)
            {
                _rb.AddForce(Vector3.down * metalSinkForce, ForceMode.Acceleration);
                _rb.linearVelocity *= 0.96f;
            }
            else
            {
                float clampedSub = Mathf.Clamp01(submersion);
                _rb.AddForce(Vector3.up * (organicFloatBuoyancy * clampedSub), ForceMode.Acceleration);
                _rb.linearVelocity *= 0.92f;
                _rb.angularVelocity *= 0.92f;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!IsSpawned || !IsServer || isPlayerBody)
            {
                return;
            }

            if (Time.time - _lastImpactDamageTime < 0.6f)
            {
                return;
            }

            float impactSpeed = collision.relativeVelocity.magnitude;
            if (impactSpeed > impactDamageSpeedThreshold)
            {
                _lastImpactDamageTime = Time.time;
                float oldQuality = QualityMultiplier.Value;
                float newQuality = Mathf.Max(minQualityMultiplier, oldQuality - impactQualityPenalty);

                if (!Mathf.Approximately(oldQuality, newQuality))
                {
                    QualityMultiplier.Value = newQuality;
                    OnQualityDamaged?.Invoke(newQuality, impactSpeed);
                }
            }
        }

        #endregion

        private void EnsureHandlesExist()
        {
            if (handleLeft == null)
            {
                GameObject leftObj = new GameObject("HandleLeft");
                leftObj.transform.SetParent(transform, false);
                leftObj.transform.localPosition = new Vector3(0f, 0f, 0.55f);
                handleLeft = leftObj.transform;
            }

            if (handleRight == null)
            {
                GameObject rightObj = new GameObject("HandleRight");
                rightObj.transform.SetParent(transform, false);
                rightObj.transform.localPosition = new Vector3(0f, 0f, -0.55f);
                handleRight = rightObj.transform;
            }
        }

        private void ApplyMassToRigidbody()
        {
            if (_rb == null)
            {
                return;
            }

            _rb.mass = Mathf.Clamp(massKg, 0.5f, 350f);
            _rb.linearDamping = 0.35f;
            _rb.angularDamping = 0.8f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private PlayerCarryController FindPlayerCarryController(ulong clientId)
        {
            if (NetworkManager == null || NetworkManager.ConnectedClients == null)
            {
                return null;
            }

            if (NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
                client.PlayerObject != null)
            {
                return client.PlayerObject.GetComponent<PlayerCarryController>();
            }

            return null;
        }
    }
}

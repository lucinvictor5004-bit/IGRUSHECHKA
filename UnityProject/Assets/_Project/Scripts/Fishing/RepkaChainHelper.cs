using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Fishing
{
    /// <summary>
    /// Compact network-serializable Repka chain membership (up to 6 participants for Boss shifts, 4 normal).
    /// </summary>
    public struct RepkaChainState : INetworkSerializable, IEquatable<RepkaChainState>
    {
        public bool IsActive;
        public byte MaxHelpers;
        public byte HelperCount;
        public ulong Helper0;
        public ulong Helper1;
        public ulong Helper2;
        public ulong Helper3;
        public ulong Helper4;

        public ulong GetHelper(int index)
        {
            return index switch
            {
                0 => Helper0,
                1 => Helper1,
                2 => Helper2,
                3 => Helper3,
                4 => Helper4,
                _ => ulong.MaxValue
            };
        }

        public void SetHelper(int index, ulong clientId)
        {
            switch (index)
            {
                case 0: Helper0 = clientId; break;
                case 1: Helper1 = clientId; break;
                case 2: Helper2 = clientId; break;
                case 3: Helper3 = clientId; break;
                case 4: Helper4 = clientId; break;
            }
        }

        public bool Contains(ulong clientId)
        {
            for (int i = 0; i < HelperCount; i++)
            {
                if (GetHelper(i) == clientId)
                {
                    return true;
                }
            }

            return false;
        }

        public int IndexOf(ulong clientId)
        {
            for (int i = 0; i < HelperCount; i++)
            {
                if (GetHelper(i) == clientId)
                {
                    return i;
                }
            }

            return -1;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref IsActive);
            serializer.SerializeValue(ref MaxHelpers);
            serializer.SerializeValue(ref HelperCount);
            serializer.SerializeValue(ref Helper0);
            serializer.SerializeValue(ref Helper1);
            serializer.SerializeValue(ref Helper2);
            serializer.SerializeValue(ref Helper3);
            serializer.SerializeValue(ref Helper4);
        }

        public bool Equals(RepkaChainState other)
        {
            return IsActive == other.IsActive &&
                   MaxHelpers == other.MaxHelpers &&
                   HelperCount == other.HelperCount &&
                   Helper0 == other.Helper0 &&
                   Helper1 == other.Helper1 &&
                   Helper2 == other.Helper2 &&
                   Helper3 == other.Helper3 &&
                   Helper4 == other.Helper4;
        }
    }

    /// <summary>
    /// Signature «Репка-цепь» co-op fishing mechanic!
    /// When a HeavyTwoPerson or GiantBoss fish is hooked, teammates press/hold [E] behind the angler to form a chain.
    /// Each helper boosts reel speed (+45%), slip resistance (+35%), and reduces tension growth (-20%).
    /// If anyone lets go or falls at high tension, the whole chain snaps and flies into ragdoll!
    /// </summary>
    public class RepkaChainHelper : NetworkBehaviour, IInteractable
    {
        [Header("Chain Balance (GDD 3.2)")]
        [SerializeField] private float reelSpeedBonusPerHelper = 0.45f;
        [SerializeField] private float slipResistancePerHelper = 0.35f;
        [SerializeField] private float tensionReductionPerHelper = 0.20f;
        [SerializeField] private float maxChainLinkSpacing = 2.4f;
        [SerializeField] private float desiredHelperSpacing = 1.15f;
        [SerializeField] private float criticalBreakTension = 0.55f;
        [SerializeField] private float snapRagdollImpulse = 7.5f;

        public NetworkVariable<RepkaChainState> ChainState { get; } = new NetworkVariable<RepkaChainState>(
            new RepkaChainState
            {
                IsActive = false,
                MaxHelpers = 3,
                HelperCount = 0,
                Helper0 = ulong.MaxValue,
                Helper1 = ulong.MaxValue,
                Helper2 = ulong.MaxValue,
                Helper3 = ulong.MaxValue,
                Helper4 = ulong.MaxValue
            },
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public bool IsChainActive => ChainState.Value.IsActive;
        public int HelperCount => ChainState.Value.HelperCount;
        public int TotalParticipants => ChainState.Value.IsActive ? 1 + ChainState.Value.HelperCount : 0;

        public float ReelSpeedMultiplier => 1f + HelperCount * reelSpeedBonusPerHelper;
        public float SlipResistanceMultiplier => 1f + HelperCount * slipResistancePerHelper;
        public float TensionGrowthMultiplier => Mathf.Max(0.25f, 1f - HelperCount * tensionReductionPerHelper);

        public event Action<int> OnChainCountChanged;
        public event Action OnChainSnapped;

        private FishingRodController _rodController;
        private PlayerHealthAndRagdoll _ownerHealth;
        private InputAction _releaseChainAction;

        private void Awake()
        {
            _rodController = GetComponent<FishingRodController>();
            _ownerHealth = GetComponent<PlayerHealthAndRagdoll>();

            _releaseChainAction = new InputAction("ReleaseRepka", InputActionType.Button);
            _releaseChainAction.AddBinding("<Keyboard>/g");
            _releaseChainAction.AddBinding("<Keyboard>/space");
            _releaseChainAction.AddBinding("<Gamepad>/buttonEast");
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            ChainState.OnValueChanged += HandleChainStateChanged;
            _releaseChainAction.Enable();
        }

        public override void OnNetworkDespawn()
        {
            ChainState.OnValueChanged -= HandleChainStateChanged;
            _releaseChainAction.Disable();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            _releaseChainAction?.Dispose();
            base.OnDestroy();
        }

        /// <summary>
        /// Server-side activation when a heavy or boss fish is hooked.
        /// </summary>
        public void ActivateChainOnServer(bool isBossFish)
        {
            if (!IsServer)
            {
                return;
            }

            ChainState.Value = new RepkaChainState
            {
                IsActive = true,
                MaxHelpers = isBossFish ? (byte)5 : (byte)3,
                HelperCount = 0,
                Helper0 = ulong.MaxValue,
                Helper1 = ulong.MaxValue,
                Helper2 = ulong.MaxValue,
                Helper3 = ulong.MaxValue,
                Helper4 = ulong.MaxValue
            };
        }

        /// <summary>
        /// Server-side clean deactivation when the fish is caught or escapes cleanly.
        /// </summary>
        public void DeactivateChainOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            RepkaChainState cleared = ChainState.Value;
            cleared.IsActive = false;
            cleared.HelperCount = 0;
            cleared.Helper0 = ulong.MaxValue;
            cleared.Helper1 = ulong.MaxValue;
            cleared.Helper2 = ulong.MaxValue;
            cleared.Helper3 = ulong.MaxValue;
            cleared.Helper4 = ulong.MaxValue;
            ChainState.Value = cleared;
        }

        private void Update()
        {
            if (!IsSpawned || !IsChainActive)
            {
                return;
            }

            // Local client check: if THIS local client is a helper in this angler's chain, allow releasing or keep tucked behind.
            if (NetworkManager != null && ChainState.Value.Contains(NetworkManager.LocalClientId))
            {
                UpdateLocalHelperAttachment();
            }

            if (IsServer)
            {
                ValidateChainLinksOnServer();
            }
        }

        private void UpdateLocalHelperAttachment()
        {
            ulong localId = NetworkManager.LocalClientId;
            if (_releaseChainAction.WasPressedThisFrame())
            {
                LeaveChainServerRpc(localId);
                return;
            }

            int idx = ChainState.Value.IndexOf(localId);
            Transform targetAhead = idx == 0
                ? transform
                : GetPlayerTransformByClientId(ChainState.Value.GetHelper(idx - 1));

            Transform localPlayer = GetPlayerTransformByClientId(localId);
            if (targetAhead == null || localPlayer == null)
            {
                return;
            }

            Vector3 desiredPos = targetAhead.position - targetAhead.forward * desiredHelperSpacing;
            Vector3 toDesired = desiredPos - localPlayer.position;
            toDesired.y = 0f;

            FirstPersonPlayerController fp = localPlayer.GetComponent<FirstPersonPlayerController>();
            if (fp != null && toDesired.sqrMagnitude > 0.04f)
            {
                fp.AddExternalDisplacement(toDesired * Mathf.Min(1f, Time.deltaTime * 8f));
            }
        }

        private void ValidateChainLinksOnServer()
        {
            RepkaChainState state = ChainState.Value;
            if (!state.IsActive || state.HelperCount == 0)
            {
                return;
            }

            Transform previous = transform;
            for (int i = 0; i < state.HelperCount; i++)
            {
                ulong helperId = state.GetHelper(i);
                Transform helperTransform = GetPlayerTransformByClientId(helperId);
                PlayerHealthAndRagdoll helperHealth = helperTransform != null
                    ? helperTransform.GetComponent<PlayerHealthAndRagdoll>()
                    : null;

                bool invalid = helperTransform == null ||
                               (helperHealth != null && helperHealth.IsIncapacitated) ||
                               Vector3.Distance(previous.position, helperTransform.position) > maxChainLinkSpacing;

                if (invalid)
                {
                    HandleHelperDroppedOnServer(i);
                    return;
                }

                previous = helperTransform;
            }
        }

        [Rpc(SendTo.Server)]
        public void JoinChainServerRpc(ulong helperClientId)
        {
            if (!IsServer)
            {
                return;
            }

            RepkaChainState state = ChainState.Value;
            if (!state.IsActive || helperClientId == OwnerClientId || state.Contains(helperClientId))
            {
                return;
            }

            if (state.HelperCount >= state.MaxHelpers)
            {
                return;
            }

            state.SetHelper(state.HelperCount, helperClientId);
            state.HelperCount++;
            ChainState.Value = state;
        }

        [Rpc(SendTo.Server)]
        public void LeaveChainServerRpc(ulong helperClientId)
        {
            if (!IsServer)
            {
                return;
            }

            int idx = ChainState.Value.IndexOf(helperClientId);
            if (idx >= 0)
            {
                HandleHelperDroppedOnServer(idx);
            }
        }

        private void HandleHelperDroppedOnServer(int droppedIndex)
        {
            RepkaChainState state = ChainState.Value;
            float currentTension = _rodController != null ? _rodController.TensionNormalized : 0f;
            bool isCriticalSnap = currentTension >= criticalBreakTension;

            if (isCriticalSnap)
            {
                // Whole chain snaps! Helpers behind fly backward; lead angler flies forward toward the water!
                Vector3 backDir = -transform.forward;
                for (int i = droppedIndex; i < state.HelperCount; i++)
                {
                    Transform helperT = GetPlayerTransformByClientId(state.GetHelper(i));
                    PlayerHealthAndRagdoll helperHealth = helperT != null ? helperT.GetComponent<PlayerHealthAndRagdoll>() : null;
                    if (helperHealth != null)
                    {
                        helperHealth.TriggerTemporaryRagdoll(2.0f, (backDir + Vector3.up * 0.45f).normalized * snapRagdollImpulse);
                    }
                }

                if (_ownerHealth != null)
                {
                    _ownerHealth.TriggerTemporaryRagdoll(1.8f, (transform.forward + Vector3.up * 0.35f).normalized * snapRagdollImpulse);
                }

                DeactivateChainOnServer();
                NotifyChainSnappedClientRpc();
                return;
            }

            // Gentle drop: remove the helper and everyone behind them without catastrophic ragdoll.
            for (int i = droppedIndex; i < 5; i++)
            {
                state.SetHelper(i, ulong.MaxValue);
            }

            state.HelperCount = (byte)Mathf.Clamp(droppedIndex, 0, state.MaxHelpers);
            ChainState.Value = state;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyChainSnappedClientRpc()
        {
            OnChainSnapped?.Invoke();
        }

        private void HandleChainStateChanged(RepkaChainState previousValue, RepkaChainState newValue)
        {
            if (previousValue.HelperCount != newValue.HelperCount || previousValue.IsActive != newValue.IsActive)
            {
                OnChainCountChanged?.Invoke(newValue.HelperCount);
            }
        }

        private Transform GetPlayerTransformByClientId(ulong clientId)
        {
            if (NetworkManager == null || NetworkManager.ConnectedClients == null)
            {
                return null;
            }

            if (NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
                client.PlayerObject != null)
            {
                return client.PlayerObject.transform;
            }

            return null;
        }

        #region IInteractable

        public string GetPromptText(GameObject interactor)
        {
            RepkaChainState state = ChainState.Value;
            int total = 1 + state.HelperCount;
            int maxTotal = 1 + state.MaxHelpers;
            return $"[E] Ухватиться за товарища (Репка! {total}/{maxTotal})";
        }

        public bool CanInteract(GameObject interactor)
        {
            if (!IsSpawned || !IsChainActive || interactor == null || interactor == gameObject)
            {
                return false;
            }

            NetworkObject netObj = interactor.GetComponent<NetworkObject>();
            if (netObj == null)
            {
                return false;
            }

            RepkaChainState state = ChainState.Value;
            return !state.Contains(netObj.OwnerClientId) && state.HelperCount < state.MaxHelpers;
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
                JoinChainServerRpc(netObj.OwnerClientId);
            }
        }

        #endregion
    }
}

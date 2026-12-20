using Unity.Netcode;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Система привязки игрока к качающейся сетевой лодке (TECH_DESIGN 3.6).
    /// Когда игрок на палубе, синхронизирует локальную позицию и yaw относительно корня лодки,
    /// полностью устраняя скольжение, проваливание и джиттер на волнах при пинге 80–150 мс.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeckRelativeSync : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private ClientNetworkTransform clientNetworkTransform;
        [SerializeField] private CharacterController characterController;

        [Header("Owner Sync Settings")]
        [Tooltip("Частота отправки локальных координат на палубе (Гц).")]
        [SerializeField] private float syncRateHz = 30f;
        [Tooltip("Минимальное смещение (м) для обновления NetworkVariable.")]
        [SerializeField] private float positionThreshold = 0.005f;
        [Tooltip("Минимальный поворот по Y (градусы) для обновления NetworkVariable.")]
        [SerializeField] private float yawThresholdDegrees = 0.5f;
        [Tooltip("Автоматически переносить локального игрока вслед за движением/вращением лодки каждый кадр.")]
        [SerializeField] private bool autoApplyBoatCarry = true;

        [Header("Remote Interpolation")]
        [SerializeField] private float remotePositionLerpSpeed = 20f;
        [SerializeField] private float remoteRotationLerpSpeed = 20f;
        [Tooltip("Если true, удалённый игрок сохраняет вертикальную ось вверх (как в FPS), поворачиваясь только по yaw.")]
        [SerializeField] private bool keepUprightOnDeck = true;

        /// <summary>
        /// Находится ли игрок в данный момент на палубе лодки.
        /// </summary>
        public NetworkVariable<bool> IsOnBoat { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        /// <summary>
        /// NetworkObjectId лодки, к которой привязан игрок.
        /// </summary>
        public NetworkVariable<ulong> BoatNetworkObjectId { get; } = new NetworkVariable<ulong>(
            0UL,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        /// <summary>
        /// Позиция игрока в локальных координатах корня лодки.
        /// </summary>
        public NetworkVariable<Vector3> LocalDeckPos { get; } = new NetworkVariable<Vector3>(
            Vector3.zero,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        /// <summary>
        /// Локальный угол поворота (yaw, градусы) относительно корня лодки.
        /// </summary>
        public NetworkVariable<float> LocalDeckYaw { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public Transform CurrentBoatTransform => _cachedBoatTransform;

        private Transform _cachedBoatTransform;
        private ulong _cachedBoatId;

        private Vector3 _lastBoatLocalAnchor;
        private Quaternion _lastBoatRotation;
        private bool _hasBoatCarryAnchor;

        private float _nextSyncTime;
        private Vector3 _lastSentLocalPos;
        private float _lastSentLocalYaw;

        private void Awake()
        {
            if (clientNetworkTransform == null)
            {
                clientNetworkTransform = GetComponent<ClientNetworkTransform>();
            }

            if (characterController == null)
            {
                characterController = GetComponent<CharacterController>();
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            IsOnBoat.OnValueChanged += HandleIsOnBoatChanged;
            BoatNetworkObjectId.OnValueChanged += HandleBoatIdChanged;

            if (IsOnBoat.Value)
            {
                ResolveBoatTransform(BoatNetworkObjectId.Value);
                SetWorldTransformSyncEnabled(false);
            }
        }

        public override void OnNetworkDespawn()
        {
            IsOnBoat.OnValueChanged -= HandleIsOnBoatChanged;
            BoatNetworkObjectId.OnValueChanged -= HandleBoatIdChanged;

            SetWorldTransformSyncEnabled(true);
            _cachedBoatTransform = null;
            _cachedBoatId = 0UL;
            _hasBoatCarryAnchor = false;

            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Вызывается на локальном игроке (Owner) при входе в триггер BoatDeckVolume.
        /// </summary>
        public void EnterBoatDeck(NetworkObject boatNetworkObject)
        {
            if (!IsSpawned || !IsOwner || boatNetworkObject == null || !boatNetworkObject.IsSpawned)
            {
                return;
            }

            _cachedBoatTransform = boatNetworkObject.transform;
            _cachedBoatId = boatNetworkObject.NetworkObjectId;

            Vector3 localPos = _cachedBoatTransform.InverseTransformPoint(transform.position);
            float localYaw = ComputeLocalYaw(_cachedBoatTransform, transform.rotation);

            BoatNetworkObjectId.Value = _cachedBoatId;
            LocalDeckPos.Value = localPos;
            LocalDeckYaw.Value = localYaw;
            IsOnBoat.Value = true;

            _lastSentLocalPos = localPos;
            _lastSentLocalYaw = localYaw;
            _lastBoatLocalAnchor = localPos;
            _lastBoatRotation = _cachedBoatTransform.rotation;
            _hasBoatCarryAnchor = true;

            SetWorldTransformSyncEnabled(false);
        }

        /// <summary>
        /// Вызывается на локальном игроке (Owner) при сходе с палубы (прыжок за борт / выход на причал).
        /// </summary>
        public void ExitBoatDeck()
        {
            if (!IsSpawned || !IsOwner || !IsOnBoat.Value)
            {
                return;
            }

            IsOnBoat.Value = false;
            BoatNetworkObjectId.Value = 0UL;

            _cachedBoatTransform = null;
            _cachedBoatId = 0UL;
            _hasBoatCarryAnchor = false;

            SetWorldTransformSyncEnabled(true);

            if (clientNetworkTransform != null)
            {
                clientNetworkTransform.TeleportOwner(transform.position, transform.rotation);
            }
        }

        /// <summary>
        /// Вычисляет смещение и поворот лодки с прошлого кадра для плавного переноса CharacterController.
        /// Можно вызывать вручную из FPCharacterController до CharacterController.Move(), если autoApplyBoatCarry = false.
        /// </summary>
        public bool TryGetBoatCarryDelta(out Vector3 worldPositionDelta, out float yawDeltaDegrees)
        {
            worldPositionDelta = Vector3.zero;
            yawDeltaDegrees = 0f;

            if (!IsOnBoat.Value || _cachedBoatTransform == null)
            {
                _hasBoatCarryAnchor = false;
                return false;
            }

            if (!_hasBoatCarryAnchor)
            {
                _lastBoatLocalAnchor = _cachedBoatTransform.InverseTransformPoint(transform.position);
                _lastBoatRotation = _cachedBoatTransform.rotation;
                _hasBoatCarryAnchor = true;
                return false;
            }

            Vector3 carriedWorldPos = _cachedBoatTransform.TransformPoint(_lastBoatLocalAnchor);
            worldPositionDelta = carriedWorldPos - transform.position;

            Quaternion deltaRot = _cachedBoatTransform.rotation * Quaternion.Inverse(_lastBoatRotation);
            yawDeltaDegrees = Mathf.DeltaAngle(0f, deltaRot.eulerAngles.y);

            _lastBoatRotation = _cachedBoatTransform.rotation;
            return true;
        }

        /// <summary>
        /// Фиксирует текущую локальную точку опоры игрока на палубе после его собственного движения (WASD).
        /// </summary>
        public void CommitOwnerDeckAnchor()
        {
            if (!IsOnBoat.Value || _cachedBoatTransform == null)
            {
                return;
            }

            _lastBoatLocalAnchor = _cachedBoatTransform.InverseTransformPoint(transform.position);
            _lastBoatRotation = _cachedBoatTransform.rotation;
            _hasBoatCarryAnchor = true;
        }

        private void LateUpdate()
        {
            if (!IsSpawned)
            {
                return;
            }

            if (IsOwner)
            {
                UpdateOwnerOnDeck();
            }
            else
            {
                UpdateRemoteOnDeck();
            }
        }

        private void UpdateOwnerOnDeck()
        {
            if (!IsOnBoat.Value)
            {
                return;
            }

            if (_cachedBoatTransform == null)
            {
                if (!ResolveBoatTransform(BoatNetworkObjectId.Value))
                {
                    ExitBoatDeck();
                    return;
                }
            }

            if (autoApplyBoatCarry && TryGetBoatCarryDelta(out Vector3 carryDelta, out float yawDelta))
            {
                if (carryDelta.sqrMagnitude > 1e-8f)
                {
                    if (characterController != null && characterController.enabled)
                    {
                        characterController.Move(carryDelta);
                    }
                    else
                    {
                        transform.position += carryDelta;
                    }
                }

                if (Mathf.Abs(yawDelta) > 0.001f)
                {
                    transform.Rotate(0f, yawDelta, 0f, Space.World);
                }

                CommitOwnerDeckAnchor();
            }

            if (Time.unscaledTime < _nextSyncTime)
            {
                return;
            }

            _nextSyncTime = Time.unscaledTime + (1f / Mathf.Max(5f, syncRateHz));

            Vector3 currentLocalPos = _cachedBoatTransform.InverseTransformPoint(transform.position);
            float currentLocalYaw = ComputeLocalYaw(_cachedBoatTransform, transform.rotation);

            if ((currentLocalPos - _lastSentLocalPos).sqrMagnitude >= positionThreshold * positionThreshold)
            {
                LocalDeckPos.Value = currentLocalPos;
                _lastSentLocalPos = currentLocalPos;
            }

            if (Mathf.Abs(Mathf.DeltaAngle(_lastSentLocalYaw, currentLocalYaw)) >= yawThresholdDegrees)
            {
                LocalDeckYaw.Value = currentLocalYaw;
                _lastSentLocalYaw = currentLocalYaw;
            }
        }

        private void UpdateRemoteOnDeck()
        {
            if (!IsOnBoat.Value)
            {
                return;
            }

            if (_cachedBoatTransform == null || _cachedBoatId != BoatNetworkObjectId.Value)
            {
                if (!ResolveBoatTransform(BoatNetworkObjectId.Value))
                {
                    return;
                }
            }

            Vector3 targetWorldPos = _cachedBoatTransform.TransformPoint(LocalDeckPos.Value);
            Quaternion targetWorldRot = ComputeWorldRotation(_cachedBoatTransform, LocalDeckYaw.Value);

            float posT = 1f - Mathf.Exp(-remotePositionLerpSpeed * Time.deltaTime);
            float rotT = 1f - Mathf.Exp(-remoteRotationLerpSpeed * Time.deltaTime);

            transform.position = Vector3.Lerp(transform.position, targetWorldPos, posT);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetWorldRot, rotT);
        }

        private void HandleIsOnBoatChanged(bool previousValue, bool newValue)
        {
            if (newValue)
            {
                ResolveBoatTransform(BoatNetworkObjectId.Value);
                SetWorldTransformSyncEnabled(false);

                if (!IsOwner && _cachedBoatTransform != null)
                {
                    transform.position = _cachedBoatTransform.TransformPoint(LocalDeckPos.Value);
                    transform.rotation = ComputeWorldRotation(_cachedBoatTransform, LocalDeckYaw.Value);
                }
            }
            else
            {
                _cachedBoatTransform = null;
                _cachedBoatId = 0UL;
                _hasBoatCarryAnchor = false;
                SetWorldTransformSyncEnabled(true);
            }
        }

        private void HandleBoatIdChanged(ulong previousValue, ulong newValue)
        {
            if (IsOnBoat.Value && newValue != 0UL)
            {
                ResolveBoatTransform(newValue);
            }
        }

        private bool ResolveBoatTransform(ulong boatNetObjId)
        {
            if (boatNetObjId == 0UL || NetworkManager == null || NetworkManager.SpawnManager == null)
            {
                return false;
            }

            if (NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(boatNetObjId, out NetworkObject boatObj) && boatObj != null)
            {
                _cachedBoatTransform = boatObj.transform;
                _cachedBoatId = boatNetObjId;
                return true;
            }

            return false;
        }

        private void SetWorldTransformSyncEnabled(bool enabled)
        {
            if (clientNetworkTransform == null)
            {
                return;
            }

            clientNetworkTransform.SyncPositionX = enabled;
            clientNetworkTransform.SyncPositionY = enabled;
            clientNetworkTransform.SyncPositionZ = enabled;
            clientNetworkTransform.SyncRotAngleX = enabled;
            clientNetworkTransform.SyncRotAngleY = enabled;
            clientNetworkTransform.SyncRotAngleZ = enabled;
        }

        private static float ComputeLocalYaw(Transform boatTransform, Quaternion worldRotation)
        {
            Quaternion localRot = Quaternion.Inverse(boatTransform.rotation) * worldRotation;
            return localRot.eulerAngles.y;
        }

        private Quaternion ComputeWorldRotation(Transform boatTransform, float localYaw)
        {
            Quaternion rawWorldRot = boatTransform.rotation * Quaternion.Euler(0f, localYaw, 0f);
            if (!keepUprightOnDeck)
            {
                return rawWorldRot;
            }

            Vector3 flatForward = rawWorldRot * Vector3.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 1e-5f)
            {
                flatForward = Vector3.forward;
            }

            return Quaternion.LookRotation(flatForward.normalized, Vector3.up);
        }
    }
}

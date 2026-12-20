using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Запись об игроке в сетевом ростере бригады (4–6 игроков).
    /// </summary>
    public struct PlayerRosterEntry : INetworkSerializable, IEquatable<PlayerRosterEntry>
    {
        public ulong ClientId;
        public FixedString32Bytes PlayerName;
        public byte CharacterIndex;
        public bool IsReady;
        public bool IsAlive;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ClientId);
            serializer.SerializeValue(ref PlayerName);
            serializer.SerializeValue(ref CharacterIndex);
            serializer.SerializeValue(ref IsReady);
            serializer.SerializeValue(ref IsAlive);
        }

        public bool Equals(PlayerRosterEntry other)
        {
            return ClientId == other.ClientId
                   && PlayerName.Equals(other.PlayerName)
                   && CharacterIndex == other.CharacterIndex
                   && IsReady == other.IsReady
                   && IsAlive == other.IsAlive;
        }

        public override bool Equals(object obj)
        {
            return obj is PlayerRosterEntry other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(ClientId, PlayerName, CharacterIndex, IsReady, IsAlive);
        }
    }

    /// <summary>
    /// Сетевой реестр игроков сессии (ростер бригады, выбор персонажа, готовность, статус жизни).
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerNetworkRegistry : NetworkBehaviour
    {
        /// <summary>
        /// Канонические имена 6 персонажей бригады «ЗАО ПОСЛЕДНИЙ УЛОВ».
        /// </summary>
        public static readonly string[] CharacterNames =
        {
            "Игорь",   // 0
            "Некит",   // 1
            "Наруто",  // 2
            "УНТР",    // 3
            "Эльдар",  // 4
            "Спарта"   // 5
        };

        public static PlayerNetworkRegistry Instance { get; private set; }

        [Header("Character Selection Rules")]
        [Tooltip("Разрешать дублирование персонажей, если игроков больше 6 (числа уникальных персонажей).")]
        [SerializeField] private bool allowDuplicatesAboveRosterSize = true;

        /// <summary>
        /// Вызывается на всех клиентах при любом изменении ростера (вход/выход, смена персонажа, готовность, смерть).
        /// </summary>
        public event Action OnRosterChanged;

        /// <summary>
        /// Детальное событие изменения NetworkList (добавление/удаление/изменение записи).
        /// </summary>
        public event Action<NetworkListEvent<PlayerRosterEntry>> OnRosterListEvent;

        private NetworkList<PlayerRosterEntry> _roster;

        public int PlayerCount => _roster != null ? _roster.Count : 0;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _roster = new NetworkList<PlayerRosterEntry>();
        }

        public override void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            _roster?.Dispose();
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _roster.OnListChanged += HandleRosterListChanged;

            if (IsServer)
            {
                NetworkManager.OnClientConnectedCallback += HandleClientConnectedOnServer;
                NetworkManager.OnClientDisconnectCallback += HandleClientDisconnectedOnServer;

                // Регистрируем всех уже подключённых клиентов (включая Хоста)
                foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
                {
                    AddClientToRosterOnServer(clientId);
                }
            }

            // Отправляем своё локальное имя на сервер
            string localName = NetworkSessionManager.Instance != null
                ? NetworkSessionManager.Instance.LocalPlayerName
                : $"Рыбак_{NetworkManager.LocalClientId}";

            RequestSetPlayerNameServerRpc(SanitizeFixedName(localName));
            OnRosterChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            if (_roster != null)
            {
                _roster.OnListChanged -= HandleRosterListChanged;
            }

            if (NetworkManager != null)
            {
                NetworkManager.OnClientConnectedCallback -= HandleClientConnectedOnServer;
                NetworkManager.OnClientDisconnectCallback -= HandleClientDisconnectedOnServer;
            }

            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Возвращает отображаемое имя персонажа по индексу (0..5).
        /// </summary>
        public static string GetCharacterDisplayName(byte characterIndex)
        {
            return characterIndex < CharacterNames.Length
                ? CharacterNames[characterIndex]
                : $"Персонаж #{characterIndex}";
        }

        /// <summary>
        /// Клиент запрашивает смену персонажа (0=Игорь, 1=Некит, 2=Наруто, 3=УНТР, 4=Эльдар, 5=Спарта).
        /// Защищает от дублирования, пока число игроков &lt;= 6.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RequestSelectCharacterServerRpc(byte characterIndex, RpcParams rpcParams = default)
        {
            if (characterIndex >= CharacterNames.Length)
            {
                return;
            }

            ulong senderId = rpcParams.Receive.SenderClientId;
            int entryIdx = FindEntryIndex(senderId);
            if (entryIdx < 0)
            {
                return;
            }

            bool duplicatesAllowed = allowDuplicatesAboveRosterSize && _roster.Count > CharacterNames.Length;
            if (!duplicatesAllowed && IsCharacterTaken(characterIndex, excludeClientId: senderId))
            {
                Debug.Log($"[PlayerNetworkRegistry] Персонаж {GetCharacterDisplayName(characterIndex)} уже занят.");
                return;
            }

            PlayerRosterEntry entry = _roster[entryIdx];
            if (entry.CharacterIndex == characterIndex)
            {
                return;
            }

            entry.CharacterIndex = characterIndex;
            _roster[entryIdx] = entry;
        }

        /// <summary>
        /// Клиент переключает флаг готовности в лобби.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RequestSetReadyServerRpc(bool isReady, RpcParams rpcParams = default)
        {
            ulong senderId = rpcParams.Receive.SenderClientId;
            int entryIdx = FindEntryIndex(senderId);
            if (entryIdx < 0)
            {
                return;
            }

            PlayerRosterEntry entry = _roster[entryIdx];
            if (entry.IsReady == isReady)
            {
                return;
            }

            entry.IsReady = isReady;
            _roster[entryIdx] = entry;
        }

        /// <summary>
        /// Клиент обновляет своё отображаемое имя в ростере.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RequestSetPlayerNameServerRpc(FixedString32Bytes playerName, RpcParams rpcParams = default)
        {
            ulong senderId = rpcParams.Receive.SenderClientId;
            int entryIdx = FindEntryIndex(senderId);
            if (entryIdx < 0)
            {
                return;
            }

            FixedString32Bytes safeName = playerName.IsEmpty
                ? new FixedString32Bytes($"Рыбак_{senderId}")
                : playerName;

            PlayerRosterEntry entry = _roster[entryIdx];
            if (entry.PlayerName.Equals(safeName))
            {
                return;
            }

            entry.PlayerName = safeName;
            _roster[entryIdx] = entry;
        }

        /// <summary>
        /// Серверный метод: обновляет статус жизни игрока (при смерти/реанимации).
        /// </summary>
        public void SetPlayerAliveOnServer(ulong clientId, bool isAlive)
        {
            if (!IsServer)
            {
                return;
            }

            int entryIdx = FindEntryIndex(clientId);
            if (entryIdx < 0)
            {
                return;
            }

            PlayerRosterEntry entry = _roster[entryIdx];
            if (entry.IsAlive == isAlive)
            {
                return;
            }

            entry.IsAlive = isAlive;
            _roster[entryIdx] = entry;
        }

        /// <summary>
        /// Серверный метод: сбрасывает готовность всех игроков (например, при возврате на причал после смены).
        /// </summary>
        public void ResetAllReadyOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                PlayerRosterEntry entry = _roster[i];
                if (entry.IsReady)
                {
                    entry.IsReady = false;
                    _roster[i] = entry;
                }
            }
        }

        public bool TryGetEntry(ulong clientId, out PlayerRosterEntry entry)
        {
            int idx = FindEntryIndex(clientId);
            if (idx >= 0)
            {
                entry = _roster[idx];
                return true;
            }

            entry = default;
            return false;
        }

        public PlayerRosterEntry GetEntryAt(int index)
        {
            return _roster[index];
        }

        public void CopyEntriesTo(List<PlayerRosterEntry> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            if (_roster == null)
            {
                return;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                destination.Add(_roster[i]);
            }
        }

        public bool IsCharacterTaken(byte characterIndex, ulong excludeClientId = ulong.MaxValue)
        {
            if (_roster == null)
            {
                return false;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                PlayerRosterEntry entry = _roster[i];
                if (entry.ClientId != excludeClientId && entry.CharacterIndex == characterIndex)
                {
                    return true;
                }
            }

            return false;
        }

        public bool AreAllPlayersReady()
        {
            if (_roster == null || _roster.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                if (!_roster[i].IsReady)
                {
                    return false;
                }
            }

            return true;
        }

        public int GetAlivePlayerCount()
        {
            if (_roster == null)
            {
                return 0;
            }

            int alive = 0;
            for (int i = 0; i < _roster.Count; i++)
            {
                if (_roster[i].IsAlive)
                {
                    alive++;
                }
            }

            return alive;
        }

        private void HandleClientConnectedOnServer(ulong clientId)
        {
            AddClientToRosterOnServer(clientId);
        }

        private void HandleClientDisconnectedOnServer(ulong clientId)
        {
            int idx = FindEntryIndex(clientId);
            if (idx >= 0)
            {
                _roster.RemoveAt(idx);
            }
        }

        private void AddClientToRosterOnServer(ulong clientId)
        {
            if (FindEntryIndex(clientId) >= 0)
            {
                return;
            }

            byte assignedCharacter = FindFirstFreeCharacterIndex();
            var entry = new PlayerRosterEntry
            {
                ClientId = clientId,
                PlayerName = new FixedString32Bytes($"Рыбак_{clientId}"),
                CharacterIndex = assignedCharacter,
                IsReady = false,
                IsAlive = true
            };

            _roster.Add(entry);
        }

        private byte FindFirstFreeCharacterIndex()
        {
            for (byte i = 0; i < CharacterNames.Length; i++)
            {
                if (!IsCharacterTaken(i))
                {
                    return i;
                }
            }

            // Если все 6 заняты (игроков > 6) — циклическое назначение
            return (byte)(_roster.Count % CharacterNames.Length);
        }

        private int FindEntryIndex(ulong clientId)
        {
            if (_roster == null)
            {
                return -1;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                if (_roster[i].ClientId == clientId)
                {
                    return i;
                }
            }

            return -1;
        }

        private void HandleRosterListChanged(NetworkListEvent<PlayerRosterEntry> changeEvent)
        {
            OnRosterListEvent?.Invoke(changeEvent);
            OnRosterChanged?.Invoke();
        }

        private static FixedString32Bytes SanitizeFixedName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return new FixedString32Bytes("Рыбак");
            }

            string trimmed = rawName.Trim();
            // FixedString32Bytes хранит до 29 байт UTF-8 (кириллица = 2 байта на символ -> макс ~14 символов)
            while (System.Text.Encoding.UTF8.GetByteCount(trimmed) > 29 && trimmed.Length > 1)
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }

            return new FixedString32Bytes(trimmed);
        }
    }
}

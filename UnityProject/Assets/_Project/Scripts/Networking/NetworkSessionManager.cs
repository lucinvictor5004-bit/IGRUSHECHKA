using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    public enum SessionState
    {
        Offline,
        InitializingServices,
        Connecting,
        HostingOnline,
        ClientOnline,
        HostingLocal,
        ClientLocal,
        Disconnecting,
        Error
    }

    public enum SessionMode
    {
        None,
        OnlineUGS,
        LocalDirectIP
    }

    /// <summary>
    /// Главный менеджер сетевой сессии (4–6 игроков, Host-Client) для «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Поддерживает два режима запуска:
    /// 1) Онлайн через Unity Gaming Services (Authentication -> Relay -> Lobby + Heartbeat -> Vivox 3D).
    /// 2) Локальный / LAN / Direct IP fallback (мгновенный тест в Multiplayer Play Mode или игра по Radmin VPN / LAN).
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkSessionManager : MonoBehaviour
    {
        private const string RelayJoinCodeDataKey = "RelayJoinCode";
        private const int LobbyHeartbeatIntervalMs = 15000;
        private const string DefaultRelayConnectionType = "dtls";

        public static NetworkSessionManager Instance { get; private set; }

        [Header("Session Defaults")]
        [SerializeField, Range(2, 6)] private int defaultMaxPlayers = 6;
        [SerializeField] private ushort defaultLocalPort = 7777;
        [SerializeField] private bool autoConnectVivoxInOnlineMode = true;
        [SerializeField] private bool dontDestroyOnLoad = true;

        /// <summary>
        /// Вызывается при изменении состояния сессии (Offline, Connecting, HostingOnline, HostingLocal и т.д.).
        /// </summary>
        public event Action<SessionState> OnSessionStateChanged;

        /// <summary>
        /// Вызывается, когда готов 6-значный Relay Join Code (или IP:Port в локальном режиме).
        /// </summary>
        public event Action<string> OnJoinCodeReady;

        /// <summary>
        /// Вызывается при ошибке инициализации, создания или подключения к сессии.
        /// </summary>
        public event Action<string> OnError;

        /// <summary>
        /// Вызывается при подключении или отключении игрока в текущей сессии.
        /// </summary>
        public event Action OnPlayerListChanged;

        public SessionState CurrentState { get; private set; } = SessionState.Offline;
        public SessionMode CurrentMode { get; private set; } = SessionMode.None;
        public string CurrentJoinCode { get; private set; } = string.Empty;
        public string CurrentLobbyId { get; private set; } = string.Empty;
        public string LocalPlayerName { get; private set; } = "Рыбак";
        public bool IsServicesInitialized => UnityServices.State == ServicesInitializationState.Initialized
                                             && AuthenticationService.Instance != null
                                             && AuthenticationService.Instance.IsSignedIn;

        public bool IsHost => NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;
        public bool IsClient => NetworkManager.Singleton != null && NetworkManager.Singleton.IsClient;
        public bool IsConnected => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

        public IReadOnlyList<ulong> ConnectedClientIds => _connectedClientIds;

        private readonly List<ulong> _connectedClientIds = new List<ulong>(8);
        private Lobby _currentLobby;
        private CancellationTokenSource _heartbeatCts;
        private bool _isSubscribedToNetworkManager;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (dontDestroyOnLoad && transform.parent == null)
            {
                DontDestroyOnLoad(gameObject);
            }
        }

        private void OnEnable()
        {
            TrySubscribeNetworkManagerCallbacks();
        }

        private void OnDisable()
        {
            UnsubscribeNetworkManagerCallbacks();
        }

        private void OnDestroy()
        {
            CancelLobbyHeartbeat();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnApplicationQuit()
        {
            CancelLobbyHeartbeat();

            if (_currentLobby != null && IsServicesInitialized)
            {
                try
                {
                    if (IsHost)
                    {
                        _ = LobbyService.Instance.DeleteLobbyAsync(_currentLobby.Id);
                    }
                    else
                    {
                        _ = LobbyService.Instance.RemovePlayerAsync(_currentLobby.Id, AuthenticationService.Instance.PlayerId);
                    }
                }
                catch
                {
                    // Игнорируем исключения при завершении приложения
                }
            }
        }

        /// <summary>
        /// Задаёт отображаемое локальное имя игрока (можно вызывать до входа в сессию).
        /// </summary>
        public void SetLocalPlayerName(string playerName)
        {
            if (!string.IsNullOrWhiteSpace(playerName))
            {
                LocalPlayerName = playerName.Trim();
            }
        }

        #region Online Mode (UGS: Authentication -> Relay -> Lobby -> Vivox)

        /// <summary>
        /// Инициализирует Unity Gaming Services и выполняет анонимную авторизацию игрока.
        /// Опционально принимает profileName (удобно для тестирования нескольких клиентов на одном ПК).
        /// </summary>
        public async Task<bool> InitializeServicesAsync(string playerName = null, string profileName = null)
        {
            if (!string.IsNullOrWhiteSpace(playerName))
            {
                LocalPlayerName = playerName.Trim();
            }

            if (IsServicesInitialized)
            {
                return true;
            }

            SetState(SessionState.InitializingServices);

            try
            {
                if (UnityServices.State != ServicesInitializationState.Initialized)
                {
                    var options = new InitializationOptions();
                    if (!string.IsNullOrWhiteSpace(profileName))
                    {
                        options.SetProfile(SanitizeProfileName(profileName));
                    }

                    await UnityServices.InitializeAsync(options);
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                {
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }

                // Обновляем имя в UGS (без пробелов, допускаются ASCII-символы; ошибка не критична)
                try
                {
                    string safeAuthName = SanitizeUgsPlayerName(LocalPlayerName);
                    if (!string.IsNullOrEmpty(safeAuthName))
                    {
                        await AuthenticationService.Instance.UpdatePlayerNameAsync(safeAuthName);
                    }
                }
                catch (Exception nameEx)
                {
                    Debug.Log($"[NetworkSessionManager] UGS PlayerName не обновлён (используем локальное имя): {nameEx.Message}");
                }

                SetState(SessionState.Offline);
                Debug.Log($"[NetworkSessionManager] UGS инициализирован. PlayerId={AuthenticationService.Instance.PlayerId}");
                return true;
            }
            catch (Exception ex)
            {
                ReportError($"Не удалось инициализировать Unity Services: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Создаёт онлайн-сессию (Host): Relay Allocation -> 6-значный Join Code -> Unity Lobby + Heartbeat (15 сек) -> StartHost -> Vivox 3D.
        /// </summary>
        public async Task<string> HostOnlineLobbyAsync(string lobbyName, int maxPlayers = 6, bool isPrivate = false)
        {
            if (IsConnected)
            {
                await DisconnectAsync();
            }

            if (!await InitializeServicesAsync())
            {
                return null;
            }

            if (!TryGetNetworkAndTransport(out NetworkManager nm, out UnityTransport transport))
            {
                return null;
            }

            SetState(SessionState.Connecting);

            int clampedMaxPlayers = Mathf.Clamp(maxPlayers > 0 ? maxPlayers : defaultMaxPlayers, 2, 6);
            int maxRelayConnections = clampedMaxPlayers - 1; // В Relay не учитывается сам Хост

            try
            {
                Allocation allocation = await RelayService.Instance.CreateAllocationAsync(maxRelayConnections);
                string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

                RelayServerData relayServerData = BuildHostRelayServerData(allocation, DefaultRelayConnectionType);
                transport.SetRelayServerData(relayServerData);

                var lobbyOptions = new CreateLobbyOptions
                {
                    IsPrivate = isPrivate,
                    Data = new Dictionary<string, DataObject>
                    {
                        {
                            RelayJoinCodeDataKey,
                            new DataObject(DataObject.VisibilityOptions.Member, joinCode)
                        }
                    }
                };

                string safeLobbyName = string.IsNullOrWhiteSpace(lobbyName) ? "ЗАО Последний Улов" : lobbyName.Trim();
                _currentLobby = await LobbyService.Instance.CreateLobbyAsync(safeLobbyName, clampedMaxPlayers, lobbyOptions);

                TrySubscribeNetworkManagerCallbacks();

                if (!nm.StartHost())
                {
                    await CleanupLobbySafeAsync();
                    ReportError("NetworkManager.StartHost() вернул false.");
                    return null;
                }

                CurrentMode = SessionMode.OnlineUGS;
                CurrentJoinCode = joinCode;
                CurrentLobbyId = _currentLobby.Id;

                StartLobbyHeartbeat(_currentLobby.Id);
                SetState(SessionState.HostingOnline);
                OnJoinCodeReady?.Invoke(CurrentJoinCode);

                if (autoConnectVivoxInOnlineMode && VivoxProximityVoiceManager.Instance != null)
                {
                    _ = VivoxProximityVoiceManager.Instance.JoinPositionalChannelAsync(CurrentJoinCode);
                }

                Debug.Log($"[NetworkSessionManager] Онлайн-хост запущен. JoinCode={CurrentJoinCode}, LobbyId={CurrentLobbyId}");
                return CurrentJoinCode;
            }
            catch (Exception ex)
            {
                await CleanupLobbySafeAsync();
                ReportError($"Ошибка создания онлайн-лобби: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Подключает клиента к онлайн-сессии по 6-значному Relay Join Code.
        /// </summary>
        public async Task<bool> JoinByCodeAsync(string joinCode)
        {
            if (string.IsNullOrWhiteSpace(joinCode))
            {
                ReportError("Введите 6-значный код комнаты.");
                return false;
            }

            if (IsConnected)
            {
                await DisconnectAsync();
            }

            if (!await InitializeServicesAsync())
            {
                return false;
            }

            if (!TryGetNetworkAndTransport(out NetworkManager nm, out UnityTransport transport))
            {
                return false;
            }

            SetState(SessionState.Connecting);
            string normalizedCode = joinCode.Trim().ToUpperInvariant();

            try
            {
                JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(normalizedCode);
                RelayServerData relayServerData = BuildClientRelayServerData(joinAllocation, DefaultRelayConnectionType);
                transport.SetRelayServerData(relayServerData);

                TrySubscribeNetworkManagerCallbacks();

                if (!nm.StartClient())
                {
                    ReportError("NetworkManager.StartClient() вернул false.");
                    return false;
                }

                CurrentMode = SessionMode.OnlineUGS;
                CurrentJoinCode = normalizedCode;
                CurrentLobbyId = normalizedCode;
                SetState(SessionState.ClientOnline);

                if (autoConnectVivoxInOnlineMode && VivoxProximityVoiceManager.Instance != null)
                {
                    _ = VivoxProximityVoiceManager.Instance.JoinPositionalChannelAsync(normalizedCode);
                }

                Debug.Log($"[NetworkSessionManager] Подключение клиента по коду {normalizedCode} запущено.");
                return true;
            }
            catch (Exception ex)
            {
                ReportError($"Не удалось подключиться по коду '{normalizedCode}': {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Local / LAN / Direct IP Fallback Mode

        /// <summary>
        /// Запускает локальный Host по Direct IP / LAN (без Unity Services).
        /// Идеально для Multiplayer Play Mode, локальной сети или Radmin VPN.
        /// </summary>
        public bool StartLocalHost(ushort port = 0, string listenAddress = "0.0.0.0")
        {
            ushort targetPort = port > 0 ? port : defaultLocalPort;

            if (!TryGetNetworkAndTransport(out NetworkManager nm, out UnityTransport transport))
            {
                return false;
            }

            if (nm.IsListening)
            {
                nm.Shutdown();
            }

            CancelLobbyHeartbeat();
            _currentLobby = null;

            SetState(SessionState.Connecting);
            transport.SetConnectionData("127.0.0.1", targetPort, listenAddress);
            TrySubscribeNetworkManagerCallbacks();

            if (!nm.StartHost())
            {
                ReportError($"Не удалось запустить локальный Host на порту {targetPort}.");
                return false;
            }

            CurrentMode = SessionMode.LocalDirectIP;
            CurrentJoinCode = $"127.0.0.1:{targetPort}";
            CurrentLobbyId = $"local_{targetPort}";

            SetState(SessionState.HostingLocal);
            OnJoinCodeReady?.Invoke(CurrentJoinCode);

            Debug.Log($"[NetworkSessionManager] Локальный Host запущен на {listenAddress}:{targetPort}");
            return true;
        }

        /// <summary>
        /// Подключает локального клиента по IP и порту (Direct IP / LAN / Localhost).
        /// </summary>
        public bool JoinLocalClient(string ip = "127.0.0.1", ushort port = 0)
        {
            string targetIp = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
            ushort targetPort = port > 0 ? port : defaultLocalPort;

            if (!TryGetNetworkAndTransport(out NetworkManager nm, out UnityTransport transport))
            {
                return false;
            }

            if (nm.IsListening)
            {
                nm.Shutdown();
            }

            CancelLobbyHeartbeat();
            _currentLobby = null;

            SetState(SessionState.Connecting);
            transport.SetConnectionData(targetIp, targetPort);
            TrySubscribeNetworkManagerCallbacks();

            if (!nm.StartClient())
            {
                ReportError($"Не удалось подключиться к {targetIp}:{targetPort}.");
                return false;
            }

            CurrentMode = SessionMode.LocalDirectIP;
            CurrentJoinCode = $"{targetIp}:{targetPort}";
            CurrentLobbyId = $"local_{targetPort}";

            SetState(SessionState.ClientLocal);
            Debug.Log($"[NetworkSessionManager] Локальный клиент подключается к {targetIp}:{targetPort}");
            return true;
        }

        #endregion

        #region Disconnect & Cleanup

        /// <summary>
        /// Корректно завершает текущую сессию (отключает Vivox, удаляет/покидает Lobby, останавливает NetworkManager).
        /// </summary>
        public async Task DisconnectAsync()
        {
            if (CurrentState == SessionState.Offline || CurrentState == SessionState.Disconnecting)
            {
                return;
            }

            SetState(SessionState.Disconnecting);
            CancelLobbyHeartbeat();

            if (VivoxProximityVoiceManager.Instance != null)
            {
                await VivoxProximityVoiceManager.Instance.LeaveAllChannelsAsync();
            }

            await CleanupLobbySafeAsync();

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                NetworkManager.Singleton.Shutdown();
            }

            _connectedClientIds.Clear();
            CurrentMode = SessionMode.None;
            CurrentJoinCode = string.Empty;
            CurrentLobbyId = string.Empty;

            SetState(SessionState.Offline);
            OnPlayerListChanged?.Invoke();

            Debug.Log("[NetworkSessionManager] Сессия завершена.");
        }

        #endregion

        #region Internal Helpers

        private void StartLobbyHeartbeat(string lobbyId)
        {
            CancelLobbyHeartbeat();
            _heartbeatCts = new CancellationTokenSource();
            _ = RunLobbyHeartbeatLoopAsync(lobbyId, _heartbeatCts.Token);
        }

        private void CancelLobbyHeartbeat()
        {
            if (_heartbeatCts == null)
            {
                return;
            }

            _heartbeatCts.Cancel();
            _heartbeatCts.Dispose();
            _heartbeatCts = null;
        }

        private async Task RunLobbyHeartbeatLoopAsync(string lobbyId, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(LobbyHeartbeatIntervalMs, ct);
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    await LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[NetworkSessionManager] Ошибка heartbeat лобби: {ex.Message}");
                }
            }
        }

        private async Task CleanupLobbySafeAsync()
        {
            if (_currentLobby == null)
            {
                return;
            }

            string lobbyId = _currentLobby.Id;
            _currentLobby = null;

            if (!IsServicesInitialized)
            {
                return;
            }

            try
            {
                if (IsHost)
                {
                    await LobbyService.Instance.DeleteLobbyAsync(lobbyId);
                }
                else
                {
                    await LobbyService.Instance.RemovePlayerAsync(lobbyId, AuthenticationService.Instance.PlayerId);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NetworkSessionManager] Ошибка очистки Lobby '{lobbyId}': {ex.Message}");
            }
        }

        private bool TryGetNetworkAndTransport(out NetworkManager nm, out UnityTransport transport)
        {
            nm = NetworkManager.Singleton;
            transport = null;

            if (nm == null)
            {
                ReportError("В сцене отсутствует NetworkManager (NetworkManager.Singleton == null).");
                return false;
            }

            transport = nm.GetComponent<UnityTransport>();
            if (transport == null)
            {
                ReportError("На NetworkManager отсутствует компонент UnityTransport.");
                return false;
            }

            return true;
        }

        private void TrySubscribeNetworkManagerCallbacks()
        {
            if (_isSubscribedToNetworkManager || NetworkManager.Singleton == null)
            {
                return;
            }

            NetworkManager.Singleton.OnClientConnectedCallback += HandleClientConnected;
            NetworkManager.Singleton.OnClientDisconnectCallback += HandleClientDisconnected;
            NetworkManager.Singleton.OnTransportFailure += HandleTransportFailure;
            _isSubscribedToNetworkManager = true;
        }

        private void UnsubscribeNetworkManagerCallbacks()
        {
            if (!_isSubscribedToNetworkManager || NetworkManager.Singleton == null)
            {
                _isSubscribedToNetworkManager = false;
                return;
            }

            NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
            NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;
            NetworkManager.Singleton.OnTransportFailure -= HandleTransportFailure;
            _isSubscribedToNetworkManager = false;
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (!_connectedClientIds.Contains(clientId))
            {
                _connectedClientIds.Add(clientId);
            }

            OnPlayerListChanged?.Invoke();
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            _connectedClientIds.Remove(clientId);
            OnPlayerListChanged?.Invoke();

            // Если отключился сам локальный клиент (потеря связи с Хостом)
            if (NetworkManager.Singleton != null
                && !NetworkManager.Singleton.IsServer
                && clientId == NetworkManager.Singleton.LocalClientId
                && CurrentState != SessionState.Disconnecting
                && CurrentState != SessionState.Offline)
            {
                string reason = string.IsNullOrEmpty(NetworkManager.Singleton.DisconnectReason)
                    ? "Соединение с хостом потеряно."
                    : NetworkManager.Singleton.DisconnectReason;

                _ = DisconnectAsync();
                OnError?.Invoke(reason);
            }
        }

        private void HandleTransportFailure()
        {
            ReportError("Сетевой транспорт сообщил о критическом сбое (TransportFailure).");
            _ = DisconnectAsync();
        }

        private void SetState(SessionState newState)
        {
            if (CurrentState == newState)
            {
                return;
            }

            CurrentState = newState;
            OnSessionStateChanged?.Invoke(CurrentState);
        }

        private void ReportError(string message)
        {
            Debug.LogError($"[NetworkSessionManager] {message}");
            SetState(SessionState.Error);
            OnError?.Invoke(message);
        }

        private static RelayServerData BuildHostRelayServerData(Allocation allocation, string connectionType)
        {
            RelayServerEndpoint endpoint = SelectRelayEndpoint(allocation.ServerEndpoints, connectionType);
            if (endpoint != null)
            {
                return new RelayServerData(
                    endpoint.Host,
                    (ushort)endpoint.Port,
                    allocation.AllocationIdBytes,
                    allocation.ConnectionData,
                    allocation.ConnectionData,
                    allocation.Key,
                    endpoint.Secure);
            }

            return new RelayServerData(
                allocation.RelayServer.IpV4,
                (ushort)allocation.RelayServer.Port,
                allocation.AllocationIdBytes,
                allocation.ConnectionData,
                allocation.ConnectionData,
                allocation.Key,
                isSecure: false);
        }

        private static RelayServerData BuildClientRelayServerData(JoinAllocation joinAllocation, string connectionType)
        {
            RelayServerEndpoint endpoint = SelectRelayEndpoint(joinAllocation.ServerEndpoints, connectionType);
            if (endpoint != null)
            {
                return new RelayServerData(
                    endpoint.Host,
                    (ushort)endpoint.Port,
                    joinAllocation.AllocationIdBytes,
                    joinAllocation.ConnectionData,
                    joinAllocation.HostConnectionData,
                    joinAllocation.Key,
                    endpoint.Secure);
            }

            return new RelayServerData(
                joinAllocation.RelayServer.IpV4,
                (ushort)joinAllocation.RelayServer.Port,
                joinAllocation.AllocationIdBytes,
                joinAllocation.ConnectionData,
                joinAllocation.HostConnectionData,
                joinAllocation.Key,
                isSecure: false);
        }

        private static RelayServerEndpoint SelectRelayEndpoint(List<RelayServerEndpoint> endpoints, string preferredType)
        {
            if (endpoints == null || endpoints.Count == 0)
            {
                return null;
            }

            for (int i = 0; i < endpoints.Count; i++)
            {
                if (string.Equals(endpoints[i].ConnectionType, preferredType, StringComparison.OrdinalIgnoreCase))
                {
                    return endpoints[i];
                }
            }

            return endpoints[0];
        }

        private static string SanitizeProfileName(string raw)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(30);
            for (int i = 0; i < raw.Length && sb.Length < 30; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 0 ? sb.ToString() : "default";
        }

        private static string SanitizeUgsPlayerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder(32);
            for (int i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }
        #endregion
    }
}

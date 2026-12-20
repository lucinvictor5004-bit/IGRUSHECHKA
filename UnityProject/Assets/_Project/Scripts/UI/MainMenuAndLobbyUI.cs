using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Networking;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Main Menu & Lobby UI for «ЗАО ПОСЛЕДНИЙ УЛОВ»:
    /// - Host Online (UGS Relay + Join Code) / Join by Code / Local Host (LAN/IP) / Join Local IP
    /// - 6-character brigade selector (Игорь, Некит, Наруто, УНТР, Эльдар, Спарта)
    /// - Live «Проверка ора» microphone oscilloscope (from VivoxProximityVoiceManager.CurrentVoiceLoudness)
    /// - Start Shift button (Host) + Settings toggle
    /// Works out-of-the-box with zero external font/prefab dependencies and also exposes public methods for UGUI buttons.
    /// </summary>
    public class MainMenuAndLobbyUI : MonoBehaviour
    {
        [Header("Visibility")]
        [SerializeField] private bool showOnStart = true;
        [SerializeField] private SettingsMenuUI settingsMenu;

        public bool IsMenuVisible { get; private set; }
        public byte SelectedCharacterIndex { get; private set; }

        private string _playerNameInput = "Игорь";
        private string _joinCodeInput = "";
        private string _localIpInput = "127.0.0.1";
        private string _statusMessage = "Добро пожаловать в ЗАО «ПОСЛЕДНИЙ УЛОВ»";
        private readonly float[] _oscilloscopeSamples = new float[32];
        private int _oscCursor;
        private float _nextOscSampleTime;

        private InputAction _toggleMenuAction;
        private bool _subscribedToSession;

        private void Awake()
        {
            IsMenuVisible = showOnStart;
            if (settingsMenu == null)
            {
                settingsMenu = FindFirstObjectByType<SettingsMenuUI>();
            }

            _toggleMenuAction = new InputAction("ToggleLobbyMenu", InputActionType.Button, "<Keyboard>/escape");
            _toggleMenuAction.Enable();
        }

        private void OnEnable()
        {
            TrySubscribeSessionEvents();
        }

        private void OnDisable()
        {
            if (_subscribedToSession && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnJoinCodeReady -= HandleJoinCodeReady;
                NetworkSessionManager.Instance.OnError -= HandleSessionError;
                NetworkSessionManager.Instance.OnSessionStateChanged -= HandleSessionStateChanged;
            }
            _subscribedToSession = false;
        }

        private void TrySubscribeSessionEvents()
        {
            if (!_subscribedToSession && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnJoinCodeReady += HandleJoinCodeReady;
                NetworkSessionManager.Instance.OnError += HandleSessionError;
                NetworkSessionManager.Instance.OnSessionStateChanged += HandleSessionStateChanged;
                _subscribedToSession = true;
            }
        }

        private void OnDestroy()
        {
            _toggleMenuAction?.Disable();
            _toggleMenuAction?.Dispose();
        }

        private void Update()
        {
            TrySubscribeSessionEvents();

            if (_toggleMenuAction.WasPressedThisFrame())
            {
                if (settingsMenu != null && settingsMenu.IsOpen)
                {
                    settingsMenu.SetOpen(false);
                }
                else
                {
                    SetMenuVisible(!IsMenuVisible);
                }
            }

            if (IsMenuVisible && Time.unscaledTime >= _nextOscSampleTime)
            {
                _nextOscSampleTime = Time.unscaledTime + 0.05f;
                float loudness = VivoxProximityVoiceManager.Instance != null
                    ? VivoxProximityVoiceManager.Instance.CurrentVoiceLoudness
                    : 0f;
                _oscilloscopeSamples[_oscCursor] = Mathf.Clamp01(loudness);
                _oscCursor = (_oscCursor + 1) % _oscilloscopeSamples.Length;
            }

            // Auto-hide menu when an active shift begins.
            if (IsMenuVisible && ShiftCycleManager.Instance != null &&
                ShiftCycleManager.Instance.IsSpawned &&
                ShiftCycleManager.Instance.CycleState.Value == ShiftCycleState.ActiveShift)
            {
                SetMenuVisible(false);
            }
        }

        public void SetMenuVisible(bool visible)
        {
            IsMenuVisible = visible;
            Cursor.lockState = visible ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = visible;
        }

        public async void HostOnlineRelay()
        {
            if (NetworkSessionManager.Instance == null)
            {
                _statusMessage = "NetworkSessionManager не найден в сцене.";
                return;
            }

            NetworkSessionManager.Instance.SetLocalPlayerName(_playerNameInput);
            _statusMessage = "Создание онлайн-комнаты (Unity Relay)...";
            string code = await NetworkSessionManager.Instance.HostOnlineLobbyAsync($"Бригада {_playerNameInput}", 6, false);
            if (!string.IsNullOrEmpty(code))
            {
                _statusMessage = $"Комната создана! Код для друзей: {code}";
            }
        }

        public async void JoinOnlineByCode()
        {
            if (NetworkSessionManager.Instance == null)
            {
                return;
            }

            NetworkSessionManager.Instance.SetLocalPlayerName(_playerNameInput);
            _statusMessage = $"Подключение по коду {_joinCodeInput}...";
            bool ok = await NetworkSessionManager.Instance.JoinByCodeAsync(_joinCodeInput);
            if (ok)
            {
                _statusMessage = $"Подключено к комнате {_joinCodeInput}!";
            }
        }

        public void HostLocalLan()
        {
            if (NetworkSessionManager.Instance == null)
            {
                return;
            }

            NetworkSessionManager.Instance.SetLocalPlayerName(_playerNameInput);
            bool ok = NetworkSessionManager.Instance.StartLocalHost(7777);
            _statusMessage = ok ? "Локальный хост запущен (127.0.0.1:7777)" : "Ошибка запуска локального хоста.";
        }

        public void JoinLocalLan()
        {
            if (NetworkSessionManager.Instance == null)
            {
                return;
            }

            NetworkSessionManager.Instance.SetLocalPlayerName(_playerNameInput);
            bool ok = NetworkSessionManager.Instance.JoinLocalClient(_localIpInput, 7777);
            _statusMessage = ok ? $"Подключение к {_localIpInput}:7777..." : "Ошибка локального подключения.";
        }

        public void SelectCharacter(byte index)
        {
            SelectedCharacterIndex = (byte)Mathf.Clamp(index, 0, PlayerNetworkRegistry.CharacterNames.Length - 1);
            if (PlayerNetworkRegistry.Instance != null && PlayerNetworkRegistry.Instance.IsSpawned)
            {
                PlayerNetworkRegistry.Instance.RequestSelectCharacterServerRpc(SelectedCharacterIndex);
            }

            if (SaveProgressManager.Instance != null)
            {
                SaveProgressManager.Instance.Data.settings.selectedCharacterId =
                    $"char_{SelectedCharacterIndex}";
                SaveProgressManager.Instance.Save();
            }
        }

        public void StartShift()
        {
            if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
            {
                ShiftCycleManager.Instance.RequestStartNextShiftServerRpc();
                SetMenuVisible(false);
            }
            else
            {
                _statusMessage = "Сначала создайте комнату (Онлайн или Локальный хост)!";
            }
        }

        private void HandleJoinCodeReady(string code) => _statusMessage = $"Код комнаты готов: {code}";
        private void HandleSessionError(string error) => _statusMessage = $"Ошибка: {error}";
        private void HandleSessionStateChanged(SessionState state) => _statusMessage = $"Статус сети: {state}";

        private void OnGUI()
        {
            if (!IsMenuVisible || (settingsMenu != null && settingsMenu.IsOpen))
            {
                return;
            }

            float panelW = Mathf.Min(740f, Screen.width - 40f);
            float panelH = Mathf.Min(560f, Screen.height - 40f);
            Rect panel = new Rect((Screen.width - panelW) * 0.5f, (Screen.height - panelH) * 0.5f, panelW, panelH);

            GUI.Box(panel, "");
            GUILayout.BeginArea(new Rect(panel.x + 18f, panel.y + 14f, panel.width - 36f, panel.height - 28f));

            GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            GUILayout.Label("ЗАО «ПОСЛЕДНИЙ УЛОВ» — БЫТОВКА / ЛОББИ", titleStyle);
            GUILayout.Label(_statusMessage);
            GUILayout.Space(8f);

            // Player Name
            GUILayout.BeginHorizontal();
            GUILayout.Label("Имя сотрудника:", GUILayout.Width(130f));
            _playerNameInput = GUILayout.TextField(_playerNameInput, 24);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Connection Buttons
            bool isConnected = NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.IsConnected;
            if (!isConnected)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Создать комнату (Онлайн Relay)", GUILayout.Height(34f)))
                {
                    HostOnlineRelay();
                }

                if (GUILayout.Button("Локальный хост (LAN / Тест)", GUILayout.Height(34f)))
                {
                    HostLocalLan();
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("Код комнаты:", GUILayout.Width(100f));
                _joinCodeInput = GUILayout.TextField(_joinCodeInput, 12, GUILayout.Width(130f));
                if (GUILayout.Button("Войти по коду", GUILayout.Height(26f)))
                {
                    JoinOnlineByCode();
                }

                GUILayout.Space(10f);
                GUILayout.Label("IP:", GUILayout.Width(25f));
                _localIpInput = GUILayout.TextField(_localIpInput, 20, GUILayout.Width(120f));
                if (GUILayout.Button("Войти LAN", GUILayout.Height(26f)))
                {
                    JoinLocalLan();
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                string code = NetworkSessionManager.Instance.CurrentJoinCode;
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Активная сессия | Код/Адрес: {code}");
                if (GUILayout.Button("Отключиться", GUILayout.Width(120f)))
                {
                    _ = NetworkSessionManager.Instance.DisconnectAsync();
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(10f);

            // 6 Friends Character Picker
            GUILayout.Label("Выбор сотрудника бригады (6 друзей):");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < PlayerNetworkRegistry.CharacterNames.Length; i++)
            {
                string label = i == SelectedCharacterIndex
                    ? $"[ {PlayerNetworkRegistry.CharacterNames[i]} ]"
                    : PlayerNetworkRegistry.CharacterNames[i];
                if (GUILayout.Button(label, GUILayout.Height(30f)))
                {
                    SelectCharacter((byte)i);
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(10f);

            // Microphone Oscilloscope «Проверка ора»
            float loudness = VivoxProximityVoiceManager.Instance != null
                ? VivoxProximityVoiceManager.Instance.CurrentVoiceLoudness
                : 0f;
            GUILayout.Label($"Осциллограф «Проверка ора» (Vivox): {Mathf.RoundToInt(loudness * 100f)}%");
            Rect oscRect = GUILayoutUtility.GetRect(panel.width - 40f, 54f);
            GUI.Box(oscRect, "");
            float barW = oscRect.width / _oscilloscopeSamples.Length;
            for (int i = 0; i < _oscilloscopeSamples.Length; i++)
            {
                int idx = (_oscCursor + i) % _oscilloscopeSamples.Length;
                float val = _oscilloscopeSamples[idx];
                float h = Mathf.Max(3f, val * (oscRect.height - 8f));
                Color prev = GUI.color;
                GUI.color = val > 0.65f ? Color.red : (val > 0.25f ? Color.yellow : Color.green);
                GUI.DrawTexture(new Rect(oscRect.x + i * barW + 1f, oscRect.yMax - h - 4f, barW - 2f, h), Texture2D.whiteTexture);
                GUI.color = prev;
            }

            GUILayout.Space(12f);

            // Bottom Action Row
            GUILayout.BeginHorizontal();
            bool canStart = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            GUI.enabled = canStart;
            if (GUILayout.Button("ДЁРНУТЬ РУБИЛЬНИК: НАЧАТЬ СМЕНУ", GUILayout.Height(42f)))
            {
                StartShift();
            }
            GUI.enabled = true;

            if (GUILayout.Button("Настройки", GUILayout.Width(130f), GUILayout.Height(42f)))
            {
                if (settingsMenu != null)
                {
                    settingsMenu.SetOpen(true);
                }
            }

            if (isConnected && GUILayout.Button("Вернуться в игру", GUILayout.Width(140f), GUILayout.Height(42f)))
            {
                SetMenuVisible(false);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }
    }
}

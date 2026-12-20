using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Networking;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// 100% Pure Adaptive uGUI Main Menu, Lobby, Pause Menu, Loading Screen, Shift Summary & Credits
    /// (ZERO OnGUI) for «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Leaves the center/right open on the Main Menu to showcase the live 3D Pier & 6 Friends campfire.
    /// </summary>
    public class MainMenuAndLobbyUI : MonoBehaviour
    {
        private enum MenuScreen
        {
            None = 0,
            MainMenu = 1,
            Lobby = 2,
            Pause = 3,
            ShiftSummary = 4,
            Credits = 5
        }

        private static readonly string[] CharacterTaglines =
        {
            "Бригадир • Уверен, что план выполним до обеда",
            "Рулевой Казанки • «Да проскочим, я тут плавал!»",
            "Ниндзя камышей • Бежит за поплавком по воде",
            "Спец по аномалиям • Знает всех мутантов по именам",
            "Мастер Репки • Вытянет даже холодильник в одного",
            "Старший по весам • Ни грамма мимо квоты ЗАО"
        };

        private static readonly Color[] CharacterColors =
        {
            new Color(1.00f, 0.42f, 0.10f, 1f),
            new Color(0.22f, 0.82f, 0.91f, 1f),
            new Color(0.95f, 0.79f, 0.14f, 1f),
            new Color(0.68f, 0.42f, 0.95f, 1f),
            new Color(0.39f, 0.83f, 0.44f, 1f),
            new Color(0.90f, 0.28f, 0.32f, 1f)
        };

        private static readonly string[] LoadingTips =
        {
            "Совет №1: Зинаида Павловна в Будке-1 слышит всё. Даже ваши оправдания про «сорвалась с крючка».",
            "Совет №2: Если поплавок светится зелёным и поёт гимн — подсекайте двумя руками.",
            "Совет №3: В сумерках Камышник-Шептун реагирует на ваш микрофон. Кричите тише — или бегите быстрее!",
            "Совет №4: Не пытайтесь затащить рыбу-холодильник в лодку в одиночку — Казанка этого не простит.",
            "Совет №5: Механика «Репка»: подойдите к товарищу с натянутой удочкой и зажмите [E], чтобы тянуть бригадой!",
            "Совет №6: Упавшего за борт коллегу можно реанимировать дефибриллятором... или сдать на весы за 15 ₽.",
            "Совет №7: Нажимайте [M], чтобы открыть карту «Гнилого Затона» и увидеть всех друзей и открытые точки интереса.",
            "Совет №8: Перегруз Казанки-5М приводит к крену. Распределяйте сомов равномерно по бортам!",
            "Совет №9: Сирена за 60 секунд до конца смены — не учебная. Бункер закроется ровно по расписанию.",
            "Совет №10: Прокачивайте удочку и мотор «Ветерок» в терминале «ЗАО-Снаб» между сменами.",
            "Совет №11: Нажми [G], чтобы бросить улов прямо на весы... или прямо в спину бригадиру.",
            "Совет №12: Во время рывков крупной рыбы тяните в противоположную сторону ([A]/[D]) и отпускайте [ЛКМ]."
        };

        [Header("Visibility")]
        [SerializeField] private bool showOnStart = true;
        [SerializeField] private SettingsMenuUI settingsMenu;

        public bool IsMenuVisible { get; private set; }
        public byte SelectedCharacterIndex { get; private set; }
        public bool IsLanMode => _isLanMode;

        private MenuScreen _activeScreen = MenuScreen.None;
        private bool _isLanMode;
        private bool _localReady;
        private string _statusMessage = "Добро пожаловать в ЗАО «ПОСЛЕДНИЙ УЛОВ»";

        // Input & subscriptions
        private InputAction _escapeAction;
        private bool _subscribedToSession;
        private bool _subscribedToShift;
        private bool _subscribedToRoster;
        private ShopAndEncyclopediaUI _shopUi;
        private InGameMapAndCompassUI _mapUi;

        // Canvases
        private Canvas _menuCanvas;
        private CanvasGroup _menuCanvasGroup;
        private Canvas _loadingCanvas;
        private CanvasGroup _loadingGroup;

        // Screen roots
        private GameObject _mainMenuRoot;
        private GameObject _lobbyRoot;
        private GameObject _pauseRoot;
        private GameObject _summaryRoot;
        private GameObject _creditsRoot;

        // First-selected buttons for gamepad/keyboard navigation
        private Button _mainPlayBtn;
        private Button _lobbyBackBtn;
        private Button _pauseResumeBtn;
        private Button _summaryNextBtn;
        private Button _creditsCloseBtn;

        // Lobby widgets
        private InputField _playerNameField;
        private InputField _joinCodeField;
        private InputField _lanIpField;
        private Text _lobbyStatusText;
        private Text _sessionCodeText;
        private Button _copyCodeBtn;
        private Button _disconnectBtn;
        private Button _startShiftBtn;
        private Button _readyToggleBtn;
        private Text _readyToggleText;
        private GameObject _onlineModePanel;
        private GameObject _lanModePanel;
        private Image _onlineTabAccent;
        private Image _lanTabAccent;

        // 6 Friend character cards
        private readonly Image[] _charCardBorders = new Image[6];
        private readonly Text[] _charCardStatus = new Text[6];
        private readonly GameObject[] _charReadyBadges = new GameObject[6];

        // Live Microphone Level Meter (24 bars)
        private readonly Image[] _micBars = new Image[24];
        private readonly float[] _micSamples = new float[24];
        private Text _micMeterLabel;
        private int _micCursor;
        private float _nextMicSampleTime;
        private AudioClip _fallbackMicClip;
        private string _fallbackMicDevice;
        private readonly float[] _micReadBuffer = new float[128];

        // Loading screen widgets
        private Image _loadingFill;
        private Text _loadingSubtitleText;
        private Text _loadingTipText;
        private float _loadingDuration;
        private float _loadingElapsed;
        private bool _isLoadingVisible;

        // Shift Summary widgets
        private Text _summaryBannerText;
        private Image _summaryBannerBg;
        private Text _summaryStatsText;
        private readonly Text[] _nominationTexts = new Text[4];
        private Text _summaryPrimaryBtnText;
        private bool _lastShiftPassed = true;

        private bool _soloQuickStartPending;
        private float _soloQuickStartTimer;

        private void Awake()
        {
            if (settingsMenu == null)
            {
                settingsMenu = FindFirstObjectByType<SettingsMenuUI>();
            }
            _shopUi = FindFirstObjectByType<ShopAndEncyclopediaUI>();
            _mapUi = FindFirstObjectByType<InGameMapAndCompassUI>();

            _escapeAction = new InputAction("MenuEscape", InputActionType.Button, "<Keyboard>/escape");
            _escapeAction.Enable();

            BuildAllScreens();

            if (showOnStart)
            {
                OpenScreen(MenuScreen.MainMenu);
            }
            else
            {
                OpenScreen(MenuScreen.None);
            }
        }

        private void OnEnable()
        {
            TrySubscribeExternalEvents();
        }

        private void OnDisable()
        {
            UnsubscribeExternalEvents();
            StopFallbackMic();
        }

        private void OnDestroy()
        {
            _escapeAction?.Disable();
            _escapeAction?.Dispose();
            StopFallbackMic();
            Time.timeScale = 1f;
        }

        private void Update()
        {
            TrySubscribeExternalEvents();

            HandleEscapeInput();
            UpdateLoadingScreen();
            UpdateSoloQuickStart();

            if (_activeScreen == MenuScreen.Lobby)
            {
                UpdateLobbyDynamicState();
                UpdateMicLevelMeter();
            }

            // Auto-hide menu when an active shift begins
            if (IsMenuVisible &&
                _activeScreen != MenuScreen.Pause &&
                ShiftCycleManager.Instance != null &&
                ShiftCycleManager.Instance.IsSpawned &&
                ShiftCycleManager.Instance.CycleState.Value == ShiftCycleState.ActiveShift)
            {
                SetMenuVisible(false);
            }
        }

        #region Public API (Preserved + Extended)

        public void SetMenuVisible(bool visible)
        {
            if (visible)
            {
                if (_activeScreen == MenuScreen.None)
                {
                    bool inSession = NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.IsConnected;
                    OpenScreen(inSession ? MenuScreen.Pause : MenuScreen.MainMenu);
                }
            }
            else
            {
                OpenScreen(MenuScreen.None);
            }
        }

        public async void HostOnlineRelay()
        {
            if (NetworkSessionManager.Instance == null)
            {
                SetStatus("NetworkSessionManager не найден в сцене.");
                return;
            }

            SyncLocalPlayerName();
            SetStatus("Создание онлайн-комнаты (Unity Relay)...");
            string code = await NetworkSessionManager.Instance.HostOnlineLobbyAsync($"Бригада {GetPlayerName()}", 6, false);
            if (!string.IsNullOrEmpty(code))
            {
                SetStatus($"Комната создана! Код для друзей: {code}");
                RefreshLobbyConnectionUi();
            }
        }

        public async void JoinOnlineByCode()
        {
            if (NetworkSessionManager.Instance == null) return;

            SyncLocalPlayerName();
            string code = _joinCodeField != null ? _joinCodeField.text.Trim().ToUpperInvariant() : string.Empty;
            SetStatus($"Подключение по коду {code}...");
            bool ok = await NetworkSessionManager.Instance.JoinByCodeAsync(code);
            if (ok)
            {
                SetStatus($"Подключено к комнате {code}!");
                RefreshLobbyConnectionUi();
            }
        }

        public void HostLocalLan()
        {
            if (NetworkSessionManager.Instance == null)
            {
                SetStatus("NetworkSessionManager не найден в сцене.");
                return;
            }

            SyncLocalPlayerName();
            bool ok = NetworkSessionManager.Instance.StartLocalHost(7777);
            SetStatus(ok ? "Локальный хост запущен (127.0.0.1:7777)" : "Ошибка запуска локального хоста.");
            RefreshLobbyConnectionUi();
        }

        public void JoinLocalLan()
        {
            if (NetworkSessionManager.Instance == null) return;

            SyncLocalPlayerName();
            string ip = _lanIpField != null && !string.IsNullOrWhiteSpace(_lanIpField.text) ? _lanIpField.text.Trim() : "127.0.0.1";
            bool ok = NetworkSessionManager.Instance.JoinLocalClient(ip, 7777);
            SetStatus(ok ? $"Подключение к {ip}:7777..." : "Ошибка локального подключения.");
            RefreshLobbyConnectionUi();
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
                SaveProgressManager.Instance.Data.settings.selectedCharacterId = $"char_{SelectedCharacterIndex}";
                SaveProgressManager.Instance.Save();
            }

            RefreshCharacterCards();
        }

        public void StartShift()
        {
            if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
            {
                ShowLoadingScreen("ЗАПУСК СМЕНЫ НА «ГНИЛОМ ЗАТОНЕ»...", 1.5f);
                ShiftCycleManager.Instance.RequestStartNextShiftServerRpc();
                SetMenuVisible(false);
            }
            else
            {
                SetStatus("Сначала создайте комнату (Онлайн, LAN или Быстрый старт)!");
            }
        }

        public void QuickStartSolo()
        {
            ShowLoadingScreen("ПОДГОТОВКА КАЗАНКИ-5М (СОЛО-СМЕНА)...", 1.6f);
            bool alreadyConnected = NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.IsConnected;
            if (!alreadyConnected)
            {
                HostLocalLan();
            }
            _soloQuickStartPending = true;
            _soloQuickStartTimer = 0.35f;
        }

        public void ShowLoadingScreen(string subtitle = null, float duration = 1.6f)
        {
            _isLoadingVisible = true;
            _loadingDuration = Mathf.Max(0.4f, duration);
            _loadingElapsed = 0f;
            _loadingCanvas.enabled = true;
            _loadingGroup.alpha = 1f;
            _loadingFill.fillAmount = 0f;
            _loadingSubtitleText.text = string.IsNullOrEmpty(subtitle) ? "ЗАГРУЗКА «ГНИЛОГО ЗАТОНА»..." : subtitle;
            _loadingTipText.text = LoadingTips[UnityEngine.Random.Range(0, LoadingTips.Length)];
        }

        public void HideLoadingScreen()
        {
            _isLoadingVisible = false;
            _loadingCanvas.enabled = false;
            _loadingGroup.alpha = 0f;
        }

        public void ShowShiftSummary(bool passed, int collected, int quota, int budget, int shiftNumber)
        {
            _lastShiftPassed = passed;
            _summaryBannerText.text = passed
                ? $"СМЕНА {shiftNumber} — КВОТА ВЫПОЛНЕНА!"
                : $"СМЕНА {shiftNumber} — ШТРАФ-ВЫГОВОР ОТ ГЕНДИРА!";
            _summaryBannerBg.color = passed ? new Color(0.14f, 0.42f, 0.20f, 0.96f) : new Color(0.55f, 0.12f, 0.14f, 0.96f);

            _summaryStatsText.text =
                $"Сдано улова за смену:  <color=#F2C924>{collected} ₽</color>  /  Квота:  <color=#EFECE6>{quota} ₽</color>\n" +
                $"Общая касса бригады ЗАО-Снаб:  <color=#63D471>{budget} ₽</color>";

            PopulateNominations();
            _summaryPrimaryBtnText.text = passed ? "СЛЕДУЮЩАЯ СМЕНА" : "ПОВТОРИТЬ СМЕНУ (-30% КАССЫ)";
            OpenScreen(MenuScreen.ShiftSummary);
        }

        public void ReturnToMainMenu()
        {
            if (NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.IsConnected)
            {
                _ = NetworkSessionManager.Instance.DisconnectAsync();
            }
            Time.timeScale = 1f;
            OpenScreen(MenuScreen.MainMenu);
        }

        #endregion

        #region Screen Management & Input

        private void OpenScreen(MenuScreen screen)
        {
            _activeScreen = screen;
            IsMenuVisible = screen != MenuScreen.None;

            _menuCanvas.enabled = IsMenuVisible;
            _menuCanvasGroup.alpha = IsMenuVisible ? 1f : 0f;
            _menuCanvasGroup.blocksRaycasts = IsMenuVisible;
            _menuCanvasGroup.interactable = IsMenuVisible;

            _mainMenuRoot.SetActive(screen == MenuScreen.MainMenu);
            _lobbyRoot.SetActive(screen == MenuScreen.Lobby);
            _pauseRoot.SetActive(screen == MenuScreen.Pause);
            _summaryRoot.SetActive(screen == MenuScreen.ShiftSummary);
            _creditsRoot.SetActive(screen == MenuScreen.Credits);

            // Pause time ONLY when solo / offline (NEVER freeze multiplayer!)
            bool isOnlineMulti = NetworkManager.Singleton != null &&
                                 NetworkManager.Singleton.IsListening &&
                                 NetworkManager.Singleton.ConnectedClientsList.Count > 1;
            Time.timeScale = (screen == MenuScreen.Pause && !isOnlineMulti) ? 0f : 1f;

            // Cursor handling
            bool keepUnlocked = IsMenuVisible ||
                                (settingsMenu != null && settingsMenu.IsOpen) ||
                                (_shopUi != null && _shopUi.IsOpen);
            Cursor.lockState = keepUnlocked ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = keepUnlocked;

            if (screen == MenuScreen.Lobby)
            {
                RefreshLobbyConnectionUi();
                RefreshCharacterCards();
                TryStartFallbackMic();
            }
            else
            {
                StopFallbackMic();
            }

            // Keyboard / Gamepad focus
            Button focusTarget = screen switch
            {
                MenuScreen.MainMenu => _mainPlayBtn,
                MenuScreen.Lobby => _lobbyBackBtn,
                MenuScreen.Pause => _pauseResumeBtn,
                MenuScreen.ShiftSummary => _summaryNextBtn,
                MenuScreen.Credits => _creditsCloseBtn,
                _ => null
            };
            if (focusTarget != null && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(focusTarget.gameObject);
            }
        }

        private void HandleEscapeInput()
        {
            if (!_escapeAction.WasPressedThisFrame())
            {
                return;
            }

            if (settingsMenu != null && settingsMenu.IsOpen)
            {
                settingsMenu.SetOpen(false);
                return;
            }

            if (_shopUi != null && _shopUi.IsOpen)
            {
                // ShopAndEncyclopediaUI handles its own Escape close
                return;
            }

            if (_mapUi != null && _mapUi.IsMapOpen)
            {
                // InGameMapAndCompassUI handles its own Escape close
                return;
            }

            switch (_activeScreen)
            {
                case MenuScreen.None:
                    OpenScreen(MenuScreen.Pause);
                    break;
                case MenuScreen.Pause:
                    OpenScreen(MenuScreen.None);
                    break;
                case MenuScreen.Credits:
                    OpenScreen(MenuScreen.MainMenu);
                    break;
                case MenuScreen.Lobby:
                    OpenScreen(MenuScreen.MainMenu);
                    break;
            }
        }

        private void UpdateLoadingScreen()
        {
            if (!_isLoadingVisible) return;

            _loadingElapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(_loadingElapsed / _loadingDuration);
            _loadingFill.fillAmount = Mathf.SmoothStep(0f, 1f, t);

            if (_loadingElapsed >= _loadingDuration)
            {
                _loadingGroup.alpha = Mathf.MoveTowards(_loadingGroup.alpha, 0f, Time.unscaledDeltaTime * 4f);
                if (_loadingGroup.alpha <= 0.01f)
                {
                    HideLoadingScreen();
                }
            }
        }

        private void UpdateSoloQuickStart()
        {
            if (!_soloQuickStartPending) return;

            _soloQuickStartTimer -= Time.unscaledDeltaTime;
            if (_soloQuickStartTimer <= 0f)
            {
                _soloQuickStartPending = false;
                if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
                {
                    ShiftCycleManager.Instance.RequestStartNextShiftServerRpc();
                }
                SetMenuVisible(false);
            }
        }

        #endregion

        #region External Event Subscriptions

        private void TrySubscribeExternalEvents()
        {
            if (!_subscribedToSession && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnJoinCodeReady += HandleJoinCodeReady;
                NetworkSessionManager.Instance.OnError += HandleSessionError;
                NetworkSessionManager.Instance.OnSessionStateChanged += HandleSessionStateChanged;
                NetworkSessionManager.Instance.OnPlayerListChanged += RefreshLobbyConnectionUi;
                _subscribedToSession = true;
            }

            if (!_subscribedToShift && ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.OnCycleStateChanged += HandleShiftCycleStateChanged;
                _subscribedToShift = true;
            }

            if (!_subscribedToRoster && PlayerNetworkRegistry.Instance != null)
            {
                PlayerNetworkRegistry.Instance.OnRosterChanged += RefreshCharacterCards;
                _subscribedToRoster = true;
            }
        }

        private void UnsubscribeExternalEvents()
        {
            if (_subscribedToSession && NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnJoinCodeReady -= HandleJoinCodeReady;
                NetworkSessionManager.Instance.OnError -= HandleSessionError;
                NetworkSessionManager.Instance.OnSessionStateChanged -= HandleSessionStateChanged;
                NetworkSessionManager.Instance.OnPlayerListChanged -= RefreshLobbyConnectionUi;
            }
            _subscribedToSession = false;

            if (_subscribedToShift && ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.OnCycleStateChanged -= HandleShiftCycleStateChanged;
            }
            _subscribedToShift = false;

            if (_subscribedToRoster && PlayerNetworkRegistry.Instance != null)
            {
                PlayerNetworkRegistry.Instance.OnRosterChanged -= RefreshCharacterCards;
            }
            _subscribedToRoster = false;
        }

        private void HandleJoinCodeReady(string code)
        {
            SetStatus($"Код комнаты готов: {code}");
            RefreshLobbyConnectionUi();
        }

        private void HandleSessionError(string error)
        {
            SetStatus($"Ошибка: {error}");
            RefreshLobbyConnectionUi();
        }

        private void HandleSessionStateChanged(SessionState state)
        {
            SetStatus($"Статус сети: {state}");
            RefreshLobbyConnectionUi();
        }

        private void HandleShiftCycleStateChanged(ShiftCycleState newState)
        {
            ShiftCycleManager shift = ShiftCycleManager.Instance;
            if (shift == null) return;

            if (newState == ShiftCycleState.ShopBreak || newState == ShiftCycleState.BossVictory)
            {
                ShowShiftSummary(
                    passed: true,
                    collected: shift.CollectedShiftRubles.Value,
                    quota: shift.CurrentQuotaRubles.Value,
                    budget: shift.BrigadeBudgetRubles.Value,
                    shiftNumber: Mathf.Max(1, shift.CurrentShiftNumber.Value - (newState == ShiftCycleState.ShopBreak ? 1 : 0)));
            }
            else if (newState == ShiftCycleState.QuotaFailed)
            {
                ShowShiftSummary(
                    passed: false,
                    collected: shift.CollectedShiftRubles.Value,
                    quota: shift.CurrentQuotaRubles.Value,
                    budget: shift.BrigadeBudgetRubles.Value,
                    shiftNumber: shift.CurrentShiftNumber.Value);
            }
        }

        #endregion

        #region Lobby Helpers & Mic Meter

        private string GetPlayerName()
        {
            string raw = _playerNameField != null ? _playerNameField.text.Trim() : string.Empty;
            return string.IsNullOrEmpty(raw) ? PlayerNetworkRegistry.CharacterNames[SelectedCharacterIndex] : raw;
        }

        private void SyncLocalPlayerName()
        {
            if (NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.SetLocalPlayerName(GetPlayerName());
            }
        }

        private void SetStatus(string msg)
        {
            _statusMessage = msg;
            if (_lobbyStatusText != null)
            {
                _lobbyStatusText.text = msg;
            }
        }

        private void SwitchConnectionMode(bool lanMode)
        {
            _isLanMode = lanMode;
            _onlineModePanel.SetActive(!lanMode);
            _lanModePanel.SetActive(lanMode);
            _onlineTabAccent.enabled = !lanMode;
            _lanTabAccent.enabled = lanMode;
        }

        private void UpdateLobbyDynamicState()
        {
            bool isServer = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            if (_startShiftBtn != null)
            {
                _startShiftBtn.interactable = isServer;
            }
        }

        private void RefreshLobbyConnectionUi()
        {
            bool connected = NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.IsConnected;
            string code = NetworkSessionManager.Instance != null ? NetworkSessionManager.Instance.CurrentJoinCode : string.Empty;

            if (_sessionCodeText != null)
            {
                _sessionCodeText.text = connected
                    ? $"АКТИВНАЯ СЕССИЯ  •  КОД/АДРЕС: <color=#F2C924>{code}</color>"
                    : "НЕ ПОДКЛЮЧЕНО  •  Создайте комнату или введите код друга";
            }

            if (_copyCodeBtn != null) _copyCodeBtn.interactable = connected && !string.IsNullOrEmpty(code);
            if (_disconnectBtn != null) _disconnectBtn.interactable = connected;
            if (_startShiftBtn != null) _startShiftBtn.interactable = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        }

        private void RefreshCharacterCards()
        {
            PlayerNetworkRegistry reg = PlayerNetworkRegistry.Instance;
            List<PlayerRosterEntry> entries = new List<PlayerRosterEntry>(6);
            if (reg != null && reg.IsSpawned)
            {
                reg.CopyEntriesTo(entries);
            }

            for (int i = 0; i < 6; i++)
            {
                bool isLocalSelected = i == SelectedCharacterIndex;
                string occupier = string.Empty;
                bool isReady = isLocalSelected && _localReady;

                for (int e = 0; e < entries.Count; e++)
                {
                    if (entries[e].CharacterIndex == i)
                    {
                        occupier = entries[e].PlayerName.ToString();
                        isReady = entries[e].IsReady;
                        break;
                    }
                }

                if (_charCardBorders[i] != null)
                {
                    _charCardBorders[i].color = isLocalSelected ? ZaoPalette.ZaoOrange : CharacterColors[i] * 0.55f;
                }

                if (_charCardStatus[i] != null)
                {
                    if (isLocalSelected)
                    {
                        _charCardStatus[i].text = "★ ВАШ ВЫБОР";
                        _charCardStatus[i].color = ZaoPalette.ZaoOrange;
                    }
                    else if (!string.IsNullOrEmpty(occupier))
                    {
                        _charCardStatus[i].text = $"Занят: {occupier}";
                        _charCardStatus[i].color = ZaoPalette.CyanAccent;
                    }
                    else
                    {
                        _charCardStatus[i].text = "Свободен";
                        _charCardStatus[i].color = ZaoPalette.MutedText;
                    }
                }

                if (_charReadyBadges[i] != null)
                {
                    _charReadyBadges[i].SetActive(isReady);
                }
            }
        }

        private void ToggleReady()
        {
            _localReady = !_localReady;
            if (PlayerNetworkRegistry.Instance != null && PlayerNetworkRegistry.Instance.IsSpawned)
            {
                PlayerNetworkRegistry.Instance.RequestSetReadyServerRpc(_localReady);
            }
            if (_readyToggleText != null)
            {
                _readyToggleText.text = _localReady ? "✓ ГОТОВ К СМЕНЕ" : "ОТМЕТИТЬСЯ «ГОТОВ»";
            }
            RefreshCharacterCards();
        }

        private void TryStartFallbackMic()
        {
            if (_fallbackMicClip != null) return;
            try
            {
                if (Microphone.devices == null || Microphone.devices.Length == 0) return;
                string preferred = PlayerPrefs.GetString("ZAO_MicDevice", "По умолчанию");
                _fallbackMicDevice = (preferred == "По умолчанию" || Array.IndexOf(Microphone.devices, preferred) < 0)
                    ? Microphone.devices[0]
                    : preferred;
                _fallbackMicClip = Microphone.Start(_fallbackMicDevice, true, 1, 16000);
            }
            catch
            {
                _fallbackMicClip = null;
                _fallbackMicDevice = null;
            }
        }

        private void StopFallbackMic()
        {
            if (_fallbackMicClip == null) return;
            try
            {
                if (!string.IsNullOrEmpty(_fallbackMicDevice) && Microphone.IsRecording(_fallbackMicDevice))
                {
                    Microphone.End(_fallbackMicDevice);
                }
            }
            catch
            {
                // Ignore safely
            }
            _fallbackMicClip = null;
            _fallbackMicDevice = null;
        }

        private float ReadCurrentMicLevel()
        {
            if (VivoxProximityVoiceManager.Instance != null && VivoxProximityVoiceManager.Instance.IsLoggedIn)
            {
                return Mathf.Clamp01(VivoxProximityVoiceManager.Instance.CurrentVoiceLoudness);
            }

            if (_fallbackMicClip != null && !string.IsNullOrEmpty(_fallbackMicDevice))
            {
                try
                {
                    int pos = Microphone.GetPosition(_fallbackMicDevice) - _micReadBuffer.Length;
                    if (pos >= 0)
                    {
                        _fallbackMicClip.GetData(_micReadBuffer, pos);
                        float peak = 0f;
                        for (int i = 0; i < _micReadBuffer.Length; i++)
                        {
                            float a = Mathf.Abs(_micReadBuffer[i]);
                            if (a > peak) peak = a;
                        }
                        return Mathf.Clamp01(peak * 2.5f);
                    }
                }
                catch
                {
                    return 0f;
                }
            }

            return 0f;
        }

        private void UpdateMicLevelMeter()
        {
            if (Time.unscaledTime < _nextMicSampleTime) return;
            _nextMicSampleTime = Time.unscaledTime + 0.05f;

            float level = ReadCurrentMicLevel();
            _micSamples[_micCursor] = level;
            _micCursor = (_micCursor + 1) % _micSamples.Length;

            if (_micMeterLabel != null)
            {
                bool hasMic = (VivoxProximityVoiceManager.Instance != null && VivoxProximityVoiceManager.Instance.IsLoggedIn) || _fallbackMicClip != null;
                _micMeterLabel.text = hasMic
                    ? $"ПРОВЕРКА МИКРОФОНА («ПРОВЕРКА ОРА»): {Mathf.RoundToInt(level * 100f)}%"
                    : "МИКРОФОН НЕ ОБНАРУЖЕН (играйте спокойно без микрофона)";
            }

            for (int i = 0; i < _micBars.Length; i++)
            {
                int idx = (_micCursor + i) % _micSamples.Length;
                float val = _micSamples[idx];
                RectTransform rt = _micBars[i].rectTransform;
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, Mathf.Max(4f, val * 36f));
                _micBars[i].color = val > 0.65f ? ZaoPalette.DangerRed : (val > 0.25f ? ZaoPalette.WarningYellow : ZaoPalette.QuotaGreen);
            }
        }

        private void PopulateNominations()
        {
            List<string> names = new List<string>(6);
            if (PlayerNetworkRegistry.Instance != null && PlayerNetworkRegistry.Instance.IsSpawned)
            {
                List<PlayerRosterEntry> roster = new List<PlayerRosterEntry>(6);
                PlayerNetworkRegistry.Instance.CopyEntriesTo(roster);
                for (int i = 0; i < roster.Count; i++)
                {
                    string n = roster[i].PlayerName.ToString();
                    names.Add(string.IsNullOrWhiteSpace(n) ? PlayerNetworkRegistry.GetCharacterDisplayName(roster[i].CharacterIndex) : n);
                }
            }

            if (names.Count == 0)
            {
                names.Add(GetPlayerName());
                for (int i = 0; i < PlayerNetworkRegistry.CharacterNames.Length; i++)
                {
                    if (!names.Contains(PlayerNetworkRegistry.CharacterNames[i]))
                    {
                        names.Add(PlayerNetworkRegistry.CharacterNames[i]);
                    }
                }
            }

            string[] titles =
            {
                "Рыбак смены",
                "Главный утопленник",
                "Любимчик налоговой",
                "Мастер гребли"
            };
            string[] quips =
            {
                "вытащил половину Затона и не сломал удочку",
                "проверил температуру воды лично 3 раза",
                "оставил в кассе больше штрафов, чем рыбы",
                "парковал Казанку-5М боком в камыши"
            };

            for (int i = 0; i < 4; i++)
            {
                string winner = names[i % names.Count];
                _nominationTexts[i].text = $"<color=#FF6B1A>★ {titles[i]}:</color>  <b>{winner}</b> — <color=#9EA9B5>{quips[i]}</color>";
            }
        }

        #endregion

        #region uGUI Hierarchy Builders

        private void BuildAllScreens()
        {
            _menuCanvas = UguiFactory.CreateAdaptiveCanvas("ZAO_MainMenuCanvas", transform, 80, out _);
            _menuCanvasGroup = _menuCanvas.gameObject.AddComponent<CanvasGroup>();

            BuildMainMenuScreen(_menuCanvas.transform);
            BuildLobbyScreen(_menuCanvas.transform);
            BuildPauseScreen(_menuCanvas.transform);
            BuildShiftSummaryScreen(_menuCanvas.transform);
            BuildCreditsScreen(_menuCanvas.transform);

            BuildLoadingScreen();
        }

        private void BuildMainMenuScreen(Transform parent)
        {
            RectTransform root = UguiFactory.CreateRect("MainMenuOverlay", parent);
            UguiFactory.Stretch(root);
            _mainMenuRoot = root.gameObject;

            // Left-only stylized slate panel so center/right 3D Pier & 6 Friends campfire remain completely visible!
            Image leftPanel = UguiFactory.CreatePanel("LeftSidebar", root, new Color(0.08f, 0.10f, 0.13f, 0.88f), ZaoPalette.BorderSubtle, true);
            UguiFactory.SetAnchors(leftPanel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(460f, -80f));
            UguiFactory.CreateAccentStripe(leftPanel.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            // Stamp badge
            Text badge = UguiFactory.CreateText("Badge", leftPanel.transform, "ОТДЕЛ ПРОМЫСЛОВОГО ВЫЛОВА • ГОСРЕЕСТР №1998", 13, TextAnchor.MiddleLeft, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.SetAnchors(badge.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -26f), new Vector2(-56f, 22f));

            // Title
            Text title = UguiFactory.CreateText("GameTitle", leftPanel.transform, "ЗАО\n«ПОСЛЕДНИЙ\nУЛОВ»", 44, TextAnchor.UpperLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -56f), new Vector2(-56f, 170f));

            // Subtitle
            Text sub = UguiFactory.CreateText("Subtitle", leftPanel.transform, "Кооперативная рыбалка на «Гнилом Затоне» (1–6 друзей)", 16, TextAnchor.MiddleLeft, ZaoPalette.MutedText);
            UguiFactory.SetAnchors(sub.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -234f), new Vector2(-56f, 38f));

            // Vertical menu buttons
            RectTransform btnStack = UguiFactory.CreateRect("Buttons", leftPanel.transform);
            UguiFactory.SetAnchors(btnStack, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -120f), new Vector2(-56f, -340f));
            VerticalLayoutGroup vlg = btnStack.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            _mainPlayBtn = UguiFactory.CreateButton("Btn_Play", btnStack, "ИГРАТЬ", () => OpenScreen(MenuScreen.Lobby), isPrimary: true, fontSize: 22);
            _mainPlayBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 60f;

            Button encBtn = UguiFactory.CreateButton("Btn_Encyclopedia", btnStack, "ЭНЦИКЛОПЕДИЯ УЛОВА", () =>
            {
                if (_shopUi == null) _shopUi = FindFirstObjectByType<ShopAndEncyclopediaUI>();
                _shopUi?.OpenEncyclopedia();
            }, false, 19);
            encBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            Button setBtn = UguiFactory.CreateButton("Btn_Settings", btnStack, "НАСТРОЙКИ", () =>
            {
                if (settingsMenu == null) settingsMenu = FindFirstObjectByType<SettingsMenuUI>();
                settingsMenu?.SetOpen(true);
            }, false, 19);
            setBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            Button credBtn = UguiFactory.CreateButton("Btn_Credits", btnStack, "АВТОРЫ", () => OpenScreen(MenuScreen.Credits), false, 19);
            credBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            Button quitBtn = UguiFactory.CreateButton("Btn_Quit", btnStack, "ВЫХОД", () =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }, false, 19, new Color(0.28f, 0.12f, 0.13f, 0.95f));
            quitBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            // Footer version
            Text ver = UguiFactory.CreateText("Version", leftPanel.transform, "v0.9 • Unity 6 LTS • Vivox 3D • NGO 2.2", 13, TextAnchor.LowerLeft, ZaoPalette.MutedText);
            UguiFactory.SetAnchors(ver.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(28f, 18f), new Vector2(-56f, 24f));
        }

        private void BuildLobbyScreen(Transform parent)
        {
            RectTransform root = UguiFactory.CreateRect("LobbyScreen", parent);
            UguiFactory.Stretch(root);
            _lobbyRoot = root.gameObject;

            Image backdrop = UguiFactory.CreatePanel("Backdrop", root, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            Image modal = UguiFactory.CreatePanel("LobbyModal", root, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            UguiFactory.SetAnchors(modal.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240f, 820f));
            UguiFactory.CreateAccentStripe(modal.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            // Header + Status
            Text header = UguiFactory.CreateText("Header", modal.transform, "БЫТОВКА / ЛОББИ БРИГАДЫ", 28, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(header.rectTransform, new Vector2(0f, 1f), new Vector2(0.55f, 1f), new Vector2(0f, 1f), new Vector2(28f, -18f), new Vector2(-28f, 38f));

            _lobbyStatusText = UguiFactory.CreateText("Status", modal.transform, _statusMessage, 15, TextAnchor.MiddleRight, ZaoPalette.WarningYellow);
            UguiFactory.SetAnchors(_lobbyStatusText.rectTransform, new Vector2(0.45f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -20f), new Vector2(-28f, 32f));

            // Player name + Connection Mode Tabs row
            Text nameLbl = UguiFactory.CreateText("NameLbl", modal.transform, "Имя сотрудника:", 17, TextAnchor.MiddleLeft, ZaoPalette.MutedText);
            UguiFactory.SetAnchors(nameLbl.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -68f), new Vector2(150f, 40f));

            _playerNameField = UguiFactory.CreateInputField("NameInput", modal.transform, "Введите имя...", "Игорь", 20);
            UguiFactory.SetAnchors(_playerNameField.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(182f, -68f), new Vector2(240f, 40f));

            Button onlineTab = UguiFactory.CreateButton("Mode_Online", modal.transform, "Онлайн (Unity Relay)", () => SwitchConnectionMode(false), false, 16);
            UguiFactory.SetAnchors(onlineTab.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(444f, -68f), new Vector2(240f, 40f));
            _onlineTabAccent = UguiFactory.CreateAccentStripe(onlineTab.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);

            Button lanTab = UguiFactory.CreateButton("Mode_LAN", modal.transform, "Локальная сеть (LAN / IP)", () => SwitchConnectionMode(true), false, 16);
            UguiFactory.SetAnchors(lanTab.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(694f, -68f), new Vector2(260f, 40f));
            _lanTabAccent = UguiFactory.CreateAccentStripe(lanTab.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);

            Button quickSoloBtn = UguiFactory.CreateButton("Btn_QuickSolo", modal.transform, "БЫСТРЫЙ СТАРТ (СОЛО)", QuickStartSolo, isPrimary: true, fontSize: 15);
            UguiFactory.SetAnchors(quickSoloBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -68f), new Vector2(240f, 40f));

            // Connection bar panel
            Image connBox = UguiFactory.CreatePanel("ConnBox", modal.transform, ZaoPalette.PanelCard, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(connBox.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -120f), new Vector2(-56f, 108f));

            // Online sub-panel
            RectTransform onlineSub = UguiFactory.CreateRect("OnlinePanel", connBox.transform);
            UguiFactory.SetAnchors(onlineSub, new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(-24f, -10f));
            _onlineModePanel = onlineSub.gameObject;

            Button createOnline = UguiFactory.CreateButton("CreateOnline", onlineSub, "СОЗДАТЬ КОМНАТУ (RELAY)", HostOnlineRelay, true, 16);
            UguiFactory.SetAnchors(createOnline.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(280f, 40f));

            _joinCodeField = UguiFactory.CreateInputField("JoinCodeInput", onlineSub, "6-значный код...", "", 8);
            UguiFactory.SetAnchors(_joinCodeField.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(300f, 0f), new Vector2(200f, 40f));

            Button joinOnline = UguiFactory.CreateButton("JoinOnline", onlineSub, "ВОЙТИ ПО КОДУ", JoinOnlineByCode, false, 16);
            UguiFactory.SetAnchors(joinOnline.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(512f, 0f), new Vector2(180f, 40f));

            // LAN sub-panel
            RectTransform lanSub = UguiFactory.CreateRect("LanPanel", connBox.transform);
            UguiFactory.SetAnchors(lanSub, new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(-24f, -10f));
            _lanModePanel = lanSub.gameObject;

            Button createLan = UguiFactory.CreateButton("CreateLan", lanSub, "СОЗДАТЬ LAN ХОСТ (:7777)", HostLocalLan, true, 16);
            UguiFactory.SetAnchors(createLan.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(280f, 40f));

            _lanIpField = UguiFactory.CreateInputField("LanIpInput", lanSub, "IP адрес...", "127.0.0.1", 24);
            UguiFactory.SetAnchors(_lanIpField.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(300f, 0f), new Vector2(200f, 40f));

            Button joinLan = UguiFactory.CreateButton("JoinLan", lanSub, "ВОЙТИ ПО IP", JoinLocalLan, false, 16);
            UguiFactory.SetAnchors(joinLan.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(512f, 0f), new Vector2(180f, 40f));

            // Session code + Copy + Disconnect row
            _sessionCodeText = UguiFactory.CreateText("SessionCode", connBox.transform, "НЕ ПОДКЛЮЧЕНО", 16, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_sessionCodeText.rectTransform, new Vector2(0f, 0f), new Vector2(0.65f, 0.45f), new Vector2(0f, 0.5f), new Vector2(14f, 4f), new Vector2(-14f, 0f));

            _copyCodeBtn = UguiFactory.CreateButton("CopyCodeBtn", connBox.transform, "КОПИРОВАТЬ КОД", () =>
            {
                if (NetworkSessionManager.Instance != null && !string.IsNullOrEmpty(NetworkSessionManager.Instance.CurrentJoinCode))
                {
                    GUIUtility.systemCopyBuffer = NetworkSessionManager.Instance.CurrentJoinCode;
                    SetStatus($"Код «{NetworkSessionManager.Instance.CurrentJoinCode}» скопирован в буфер!");
                }
            }, false, 15);
            UguiFactory.SetAnchors(_copyCodeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-184f, 10f), new Vector2(170f, 34f));

            _disconnectBtn = UguiFactory.CreateButton("DisconnectBtn", connBox.transform, "ОТКЛЮЧИТЬСЯ", () =>
            {
                if (NetworkSessionManager.Instance != null) _ = NetworkSessionManager.Instance.DisconnectAsync();
            }, false, 15, new Color(0.32f, 0.14f, 0.15f, 0.95f));
            UguiFactory.SetAnchors(_disconnectBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-14f, 10f), new Vector2(158f, 34f));

            // 6 Friend Character Cards Grid (3x2)
            Text charTitle = UguiFactory.CreateText("CharTitle", modal.transform, "СОСТАВ БРИГАДЫ (ВЫБЕРИТЕ ПЕРСОНАЖА):", 17, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(charTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -242f), new Vector2(-56f, 26f));

            RectTransform gridRt = UguiFactory.CreateRect("CharacterGrid", modal.transform);
            UguiFactory.SetAnchors(gridRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -274f), new Vector2(-56f, 324f));
            GridLayoutGroup glg = gridRt.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(382f, 152f);
            glg.spacing = new Vector2(18f, 16f);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 3;

            for (int i = 0; i < 6; i++)
            {
                byte charIdx = (byte)i;
                string charName = PlayerNetworkRegistry.CharacterNames[i];

                Image card = UguiFactory.CreatePanel($"CharCard_{charName}", gridRt, ZaoPalette.PanelCard, ZaoPalette.BorderSubtle, true);
                Button cardBtn = card.gameObject.AddComponent<Button>();
                cardBtn.targetGraphic = card;
                cardBtn.onClick.AddListener(() => SelectCharacter(charIdx));
                card.gameObject.AddComponent<ZaoButtonAnimator>();

                _charCardBorders[i] = UguiFactory.CreateAccentStripe(card.transform, CharacterColors[i], 5f, atTop: true);

                // Real 3D Rendered Character Portrait Preview (Resources/Portraits/Char_0..5)
                Image portraitFrame = UguiFactory.CreatePanel("PortraitFrame", card.transform, new Color(0.06f, 0.08f, 0.11f, 0.96f), CharacterColors[i], false);
                UguiFactory.SetAnchors(portraitFrame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, -2f), new Vector2(104f, 128f));

                Texture2D charTex = Resources.Load<Texture2D>($"Portraits/Char_{i}");
                if (charTex != null)
                {
                    GameObject rawObj = new GameObject("PortraitRaw");
                    rawObj.transform.SetParent(portraitFrame.transform, false);
                    RectTransform rawRt = rawObj.AddComponent<RectTransform>();
                    UguiFactory.Stretch(rawRt, 3f, 3f, 3f, 3f);
                    RawImage rawImg = rawObj.AddComponent<RawImage>();
                    rawImg.texture = charTex;
                    rawImg.raycastTarget = false;
                }
                else
                {
                    Text mono = UguiFactory.CreateText("Mono", portraitFrame.transform, charName.Substring(0, 1), 32, TextAnchor.MiddleCenter, CharacterColors[i], FontStyle.Bold, false);
                    UguiFactory.Stretch(mono.rectTransform);
                }

                // Character name
                Text cName = UguiFactory.CreateText("Name", card.transform, charName, 22, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
                UguiFactory.SetAnchors(cName.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(128f, -14f), new Vector2(-216f, 30f));

                // Ready checkmark badge
                Image readyBadge = UguiFactory.CreatePanel("ReadyBadge", card.transform, new Color(0.14f, 0.42f, 0.20f, 0.95f), ZaoPalette.QuotaGreen, false);
                UguiFactory.SetAnchors(readyBadge.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -14f), new Vector2(82f, 26f));
                Text rTxt = UguiFactory.CreateText("RTxt", readyBadge.transform, "✓ ГОТОВ", 13, TextAnchor.MiddleCenter, ZaoPalette.QuotaGreen, FontStyle.Bold);
                UguiFactory.Stretch(rTxt.rectTransform);
                readyBadge.gameObject.SetActive(false);
                _charReadyBadges[i] = readyBadge.gameObject;

                // Role tagline
                Text tagline = UguiFactory.CreateText("Tagline", card.transform, CharacterTaglines[i], 13, TextAnchor.UpperLeft, ZaoPalette.MutedText);
                UguiFactory.SetAnchors(tagline.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(58f, -12f), new Vector2(-144f, -86f));

                // Status text
                _charCardStatus[i] = UguiFactory.CreateText("Status", card.transform, "Свободен", 14, TextAnchor.MiddleLeft, ZaoPalette.MutedText, FontStyle.Bold);
                UguiFactory.SetAnchors(_charCardStatus[i].rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(128f, 12f), new Vector2(-140f, 22f));
            }

            // Live Microphone Level Meter panel
            Image micBox = UguiFactory.CreatePanel("MicMeterPanel", modal.transform, ZaoPalette.PanelDarker, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(micBox.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 92f), new Vector2(-56f, 88f));

            _micMeterLabel = UguiFactory.CreateText("MicLabel", micBox.transform, "ПРОВЕРКА МИКРОФОНА («ПРОВЕРКА ОРА»): 0%", 14, TextAnchor.MiddleLeft, ZaoPalette.MutedText, FontStyle.Bold);
            UguiFactory.SetAnchors(_micMeterLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(16f, -8f), new Vector2(-32f, 22f));

            RectTransform barsRoot = UguiFactory.CreateRect("MicBars", micBox.transform);
            UguiFactory.SetAnchors(barsRoot, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(-32f, 40f));
            HorizontalLayoutGroup barHlg = barsRoot.gameObject.AddComponent<HorizontalLayoutGroup>();
            barHlg.spacing = 6f;
            barHlg.childAlignment = TextAnchor.LowerCenter;
            barHlg.childControlWidth = true;
            barHlg.childControlHeight = false;
            barHlg.childForceExpandWidth = true;
            barHlg.childForceExpandHeight = false;

            for (int i = 0; i < _micBars.Length; i++)
            {
                RectTransform brt = UguiFactory.CreateRect($"Bar_{i}", barsRoot);
                brt.sizeDelta = new Vector2(12f, 4f);
                Image bImg = brt.gameObject.AddComponent<Image>();
                bImg.sprite = UguiFactory.GetWhiteSprite();
                bImg.color = ZaoPalette.QuotaGreen;
                bImg.raycastTarget = false;
                _micBars[i] = bImg;
            }

            // Bottom Action Row
            _lobbyBackBtn = UguiFactory.CreateButton("Btn_Back", modal.transform, "НАЗАД", () => OpenScreen(MenuScreen.MainMenu), false, 18);
            UguiFactory.SetAnchors(_lobbyBackBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 22f), new Vector2(180f, 52f));

            _readyToggleBtn = UguiFactory.CreateButton("Btn_Ready", modal.transform, "ОТМЕТИТЬСЯ «ГОТОВ»", ToggleReady, false, 17);
            UguiFactory.SetAnchors(_readyToggleBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-90f, 22f), new Vector2(260f, 52f));
            _readyToggleText = _readyToggleBtn.GetComponentInChildren<Text>();

            _startShiftBtn = UguiFactory.CreateButton("Btn_StartShift", modal.transform, "НАЧАТЬ СМЕНУ", StartShift, isPrimary: true, fontSize: 20);
            UguiFactory.SetAnchors(_startShiftBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 22f), new Vector2(310f, 52f));

            SwitchConnectionMode(false);
        }

        private void BuildPauseScreen(Transform parent)
        {
            RectTransform root = UguiFactory.CreateRect("PauseScreen", parent);
            UguiFactory.Stretch(root);
            _pauseRoot = root.gameObject;

            Image backdrop = UguiFactory.CreatePanel("Backdrop", root, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            Image modal = UguiFactory.CreatePanel("PauseModal", root, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            UguiFactory.SetAnchors(modal.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(440f, 490f));
            UguiFactory.CreateAccentStripe(modal.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            Text title = UguiFactory.CreateText("Title", modal.transform, "ПАУЗА", 32, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(-40f, 44f));

            RectTransform stack = UguiFactory.CreateRect("Buttons", modal.transform);
            UguiFactory.Stretch(stack, 36f, 32f, 36f, 88f);
            VerticalLayoutGroup vlg = stack.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            _pauseResumeBtn = UguiFactory.CreateButton("Btn_Resume", stack, "ПРОДОЛЖИТЬ", () => OpenScreen(MenuScreen.None), isPrimary: true, fontSize: 20);
            _pauseResumeBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;

            Button setBtn = UguiFactory.CreateButton("Btn_PauseSettings", stack, "НАСТРОЙКИ", () =>
            {
                if (settingsMenu == null) settingsMenu = FindFirstObjectByType<SettingsMenuUI>();
                settingsMenu?.SetOpen(true);
            }, false, 19);
            setBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            Button lobbyBtn = UguiFactory.CreateButton("Btn_ToLobby", stack, "В ЛОББИ", () => OpenScreen(MenuScreen.Lobby), false, 19);
            lobbyBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            Button mainBtn = UguiFactory.CreateButton("Btn_ToMain", stack, "В ГЛАВНОЕ МЕНЮ", ReturnToMainMenu, false, 19, new Color(0.28f, 0.12f, 0.13f, 0.95f));
            mainBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
        }

        private void BuildShiftSummaryScreen(Transform parent)
        {
            RectTransform root = UguiFactory.CreateRect("ShiftSummaryScreen", parent);
            UguiFactory.Stretch(root);
            _summaryRoot = root.gameObject;

            Image backdrop = UguiFactory.CreatePanel("Backdrop", root, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            Image modal = UguiFactory.CreatePanel("SummaryModal", root, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            UguiFactory.SetAnchors(modal.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860f, 600f));

            _summaryBannerBg = UguiFactory.CreatePanel("Banner", modal.transform, new Color(0.14f, 0.42f, 0.20f, 0.96f), null, false);
            UguiFactory.SetAnchors(_summaryBannerBg.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(0f, 84f));

            _summaryBannerText = UguiFactory.CreateText("BannerTitle", _summaryBannerBg.transform, "ИТОГИ СМЕНЫ", 28, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.Stretch(_summaryBannerText.rectTransform, 20f, 8f, 20f, 8f);

            _summaryStatsText = UguiFactory.CreateText("Stats", modal.transform, "", 22, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_summaryStatsText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -104f), new Vector2(-48f, 84f));

            // Nominations box
            Image nomBox = UguiFactory.CreatePanel("NominationsBox", modal.transform, ZaoPalette.PanelCard, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(nomBox.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -206f), new Vector2(-56f, 270f));

            Text nomHeader = UguiFactory.CreateText("NomHeader", nomBox.transform, "ДОСКА ПОЧЁТА (И ПОЗОРА) ЗАО «ПОСЛЕДНИЙ УЛОВ»", 16, TextAnchor.MiddleLeft, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.SetAnchors(nomHeader.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -14f), new Vector2(-40f, 28f));

            for (int i = 0; i < 4; i++)
            {
                _nominationTexts[i] = UguiFactory.CreateText($"Nom_{i}", nomBox.transform, "", 18, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite);
                UguiFactory.SetAnchors(_nominationTexts[i].rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -56f - i * 50f), new Vector2(-40f, 42f));
            }

            // Bottom buttons
            Button toLobbyBtn = UguiFactory.CreateButton("Btn_SummaryLobby", modal.transform, "В ЛОББИ", () => OpenScreen(MenuScreen.Lobby), false, 18);
            UguiFactory.SetAnchors(toLobbyBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 26f), new Vector2(220f, 54f));

            _summaryNextBtn = UguiFactory.CreateButton("Btn_NextShift", modal.transform, "СЛЕДУЮЩАЯ СМЕНА", () =>
            {
                if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
                {
                    if (_lastShiftPassed) ShiftCycleManager.Instance.RequestStartNextShiftServerRpc();
                    else ShiftCycleManager.Instance.RequestRetryFailedShiftServerRpc();
                }
                ShowLoadingScreen("ЗАПУСК СЛЕДУЮЩЕЙ СМЕНЫ...", 1.5f);
                OpenScreen(MenuScreen.None);
            }, isPrimary: true, fontSize: 19);
            UguiFactory.SetAnchors(_summaryNextBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 26f), new Vector2(360f, 54f));
            _summaryPrimaryBtnText = _summaryNextBtn.GetComponentInChildren<Text>();
        }

        private void BuildCreditsScreen(Transform parent)
        {
            RectTransform root = UguiFactory.CreateRect("CreditsScreen", parent);
            UguiFactory.Stretch(root);
            _creditsRoot = root.gameObject;

            Image backdrop = UguiFactory.CreatePanel("Backdrop", root, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            Image modal = UguiFactory.CreatePanel("CreditsModal", root, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            UguiFactory.SetAnchors(modal.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(680f, 480f));
            UguiFactory.CreateAccentStripe(modal.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            Text title = UguiFactory.CreateText("Title", modal.transform, "АВТОРЫ — ЗАО «ПОСЛЕДНИЙ УЛОВ»", 26, TextAnchor.MiddleCenter, ZaoPalette.ZaoOrange, FontStyle.Bold);
            UguiFactory.SetAnchors(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(-40f, 40f));

            Text body = UguiFactory.CreateText("Body", modal.transform,
                "Кооперативная экспедиция в «Гнилой Затон».\n\n" +
                "<color=#F2C924>Бригада первопроходцев:</color>\n" +
                "Игорь • Некит • Наруто • УНТР • Эльдар • Спарта\n\n" +
                "<color=#F2C924>Технологии:</color>\n" +
                "Unity 6 LTS • Universal Render Pipeline • Netcode for GameObjects 2.2\n" +
                "Unity Relay & Lobby • Vivox 3D Positional Voice\n\n" +
                "<color=#9EA9B5>Ни один сом в пиджаке не пострадал (почти).</color>",
                18, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite);
            UguiFactory.Stretch(body.rectTransform, 36f, 96f, 36f, 82f);

            _creditsCloseBtn = UguiFactory.CreateButton("Btn_CreditsClose", modal.transform, "ЗАКРЫТЬ", () => OpenScreen(MenuScreen.MainMenu), true, 18);
            UguiFactory.SetAnchors(_creditsCloseBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(220f, 48f));
        }

        private void BuildLoadingScreen()
        {
            _loadingCanvas = UguiFactory.CreateAdaptiveCanvas("ZAO_LoadingCanvas", transform, 120, out _);
            _loadingCanvas.enabled = false;
            _loadingGroup = _loadingCanvas.gameObject.AddComponent<CanvasGroup>();
            _loadingGroup.alpha = 0f;

            Image bg = UguiFactory.CreatePanel("LoadingBg", _loadingCanvas.transform, ZaoPalette.PanelDarker, null, true);
            UguiFactory.Stretch(bg.rectTransform);
            UguiFactory.CreateAccentStripe(bg.transform, ZaoPalette.ZaoOrange, 6f, atTop: true);

            Text title = UguiFactory.CreateText("Title", bg.transform, "ЗАО «ПОСЛЕДНИЙ УЛОВ»", 44, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(900f, 64f));

            _loadingSubtitleText = UguiFactory.CreateText("Sub", bg.transform, "ЗАГРУЗКА...", 20, TextAnchor.MiddleCenter, ZaoPalette.ZaoOrange, FontStyle.Bold);
            UguiFactory.SetAnchors(_loadingSubtitleText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 44f), new Vector2(900f, 36f));

            _loadingFill = UguiFactory.CreateFilledBar("LoadingBar", bg.transform, ZaoPalette.ZaoOrange, out Image track);
            UguiFactory.SetAnchors(track.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -12f), new Vector2(680f, 22f));
            _loadingFill.fillAmount = 0f;

            Image tipBox = UguiFactory.CreatePanel("TipBox", bg.transform, ZaoPalette.PanelCard, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(tipBox.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(960f, 84f));
            UguiFactory.CreateAccentStripe(tipBox.transform, ZaoPalette.WarningYellow, 5f, atTop: false);

            _loadingTipText = UguiFactory.CreateText("TipText", tipBox.transform, LoadingTips[3], 18, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite);
            UguiFactory.Stretch(_loadingTipText.rectTransform, 24f, 8f, 20f, 8f);
        }

        #endregion
    }
}

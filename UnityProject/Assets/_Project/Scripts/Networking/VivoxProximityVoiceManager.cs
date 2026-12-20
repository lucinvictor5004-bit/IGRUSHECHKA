using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Vivox;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Менеджер 3D позиционного голосового чата (Unity.Services.Vivox 16.5.2):
    /// - 3D proximity-канал с настраиваемым затуханием,
    /// - обновление позиции головы на 10 Hz,
    /// - переключение в режим рации (2D-канал),
    /// - извлечение AudioEnergy с Noise Gate + сглаживание для ИИ (5 Hz) и осциллографа «Проверка ора» в лобби,
    /// - безопасный fallback без крашей в оффлайн/LAN-режиме.
    /// </summary>
    [DisallowMultipleComponent]
    public class VivoxProximityVoiceManager : MonoBehaviour
    {
        public static VivoxProximityVoiceManager Instance { get; private set; }

        [Header("3D Positional Channel Properties")]
        [Tooltip("Дистанция полного затухания голоса (метры).")]
        [SerializeField] private int audibleDistance = 32;
        [Tooltip("Дистанция полной громкости рядом с игроком (метры).")]
        [SerializeField] private int conversationalDistance = 3;
        [Tooltip("Интенсивность затухания по дистанции.")]
        [SerializeField] private float audioFadeIntensityByDistance = 1.0f;
        [SerializeField] private AudioFadeModel audioFadeModel = AudioFadeModel.InverseByDistance;

        [Header("3D Position Update (10 Hz)")]
        [SerializeField] private float positionUpdateHz = 10f;
        [SerializeField] private float minPositionDeltaMeters = 0.15f;
        [SerializeField] private float minRotationDeltaDegrees = 5f;

        [Header("Voice Loudness & Noise Gate (AI + Lobby Oscilloscope)")]
        [Tooltip("Порог отсечения фонового шума микрофона (0..1).")]
        [SerializeField, Range(0f, 0.5f)] private float noiseGateThreshold = 0.08f;
        [Tooltip("Окно сглаживания громкости в секундах (по умолчанию 200 мс).")]
        [SerializeField, Range(0.02f, 0.5f)] private float loudnessSmoothingWindow = 0.2f;
        [Tooltip("Частота отправки громкости на Хост для ИИ угроз (Гц).")]
        [SerializeField] private float aiNoiseReportHz = 5f;

        [Header("Lifecycle")]
        [SerializeField] private bool dontDestroyOnLoad = true;

        /// <summary>
        /// Изменилось ли подключение к голосовому каналу.
        /// </summary>
        public event Action<bool> OnVoiceConnectionChanged;

        /// <summary>
        /// Изменился ли режим рации (true = 2D-рация, false = 3D proximity).
        /// </summary>
        public event Action<bool> OnRadioModeChanged;

        /// <summary>
        /// Обновление локальной сглаженной громкости голоса (0..1) для UI-осциллографа.
        /// </summary>
        public event Action<float> OnLocalLoudnessUpdated;

        public bool IsInitialized { get; private set; }
        public bool IsLoggedIn => IsInitialized && VivoxService.Instance != null && VivoxService.Instance.IsLoggedIn;
        public bool IsInPositionalChannel { get; private set; }
        public bool IsRadioModeActive { get; private set; }
        public bool IsInputMuted { get; private set; }

        public string ActivePositionalChannelName { get; private set; }
        public string ActiveRadioChannelName { get; private set; }

        /// <summary>
        /// Сырое значение AudioEnergy локального микрофона из Vivox (0..1, до Noise Gate).
        /// </summary>
        public float RawAudioEnergy { get; private set; }

        /// <summary>
        /// Сглаженная громкость локального голоса после Noise Gate (0..1).
        /// Используется ИИ угроз и осциллографом «Проверка ора» в лобби.
        /// </summary>
        public float CurrentVoiceLoudness { get; private set; }

        public float NoiseGateThreshold
        {
            get => noiseGateThreshold;
            set => noiseGateThreshold = Mathf.Clamp(value, 0f, 0.5f);
        }

        private Transform _localHeadTransform;
        private PlayerVoiceNoiseEmitter _localNoiseEmitter;
        private string _currentRoomId;

        private float _nextPositionUpdateTime;
        private Vector3 _lastSentHeadPos;
        private Quaternion _lastSentHeadRot;
        private bool _hasSentInitial3DPos;

        private float _nextNoiseReportTime;
        private bool _wasSendingNonZeroNoise;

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

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Update()
        {
            UpdateLocalAudioEnergy();

            if (!IsLoggedIn)
            {
                return;
            }

            Update3DHeadPosition();
            UpdateAiNoiseReporting();
        }

        /// <summary>
        /// Инициализирует Vivox 16.5.2 и выполняет вход.
        /// В оффлайн/LAN-режиме (если UGS/Authentication не инициализированы) безопасно возвращает false без крашей.
        /// </summary>
        public async Task<bool> InitializeAndLoginAsync(string displayName = null)
        {
            if (IsLoggedIn)
            {
                return true;
            }

            if (UnityServices.State != ServicesInitializationState.Initialized
                || AuthenticationService.Instance == null
                || !AuthenticationService.Instance.IsSignedIn)
            {
                Debug.LogWarning("[VivoxProximityVoiceManager] UGS/Authentication не инициализированы — голосовой чат Vivox пропущен (LAN/Offline fallback).");
                return false;
            }

            try
            {
                if (!IsInitialized)
                {
                    await VivoxService.Instance.InitializeAsync();
                    IsInitialized = true;
                }

                if (!VivoxService.Instance.IsLoggedIn)
                {
                    var loginOptions = new LoginOptions
                    {
                        DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Рыбак" : displayName.Trim(),
                        EnableTTS = false,
                        DisableAutomaticChannelTransmissionSwap = true
                    };

                    await VivoxService.Instance.LoginAsync(loginOptions);
                }

                Debug.Log("[VivoxProximityVoiceManager] Vivox инициализирован и выполнен вход.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VivoxProximityVoiceManager] Не удалось инициализировать/войти в Vivox (продолжаем без голоса): {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Подключает локального игрока к позиционному 3D-каналу комнаты.
        /// </summary>
        public async Task<bool> JoinPositionalChannelAsync(string roomId)
        {
            if (string.IsNullOrWhiteSpace(roomId))
            {
                Debug.LogWarning("[VivoxProximityVoiceManager] Пустой roomId для голосового канала.");
                return false;
            }

            if (!IsLoggedIn)
            {
                bool loggedIn = await InitializeAndLoginAsync(
                    NetworkSessionManager.Instance != null ? NetworkSessionManager.Instance.LocalPlayerName : null);
                if (!loggedIn)
                {
                    return false;
                }
            }

            string channelName = $"zao_voice_{SanitizeChannelToken(roomId)}";
            if (IsInPositionalChannel && ActivePositionalChannelName == channelName)
            {
                return true;
            }

            try
            {
                await LeaveAllChannelsAsync();

                int safeAudible = Mathf.Max(2, audibleDistance);
                int safeConversational = Mathf.Clamp(conversationalDistance, 0, safeAudible);
                float safeFade = Mathf.Max(0f, audioFadeIntensityByDistance);

                var props = new Channel3DProperties(
                    safeAudible,
                    safeConversational,
                    safeFade,
                    audioFadeModel);

                await VivoxService.Instance.JoinPositionalChannelAsync(
                    channelName,
                    ChatCapability.AudioOnly,
                    props);

                await VivoxService.Instance.SetChannelTransmissionModeAsync(TransmissionMode.Single, channelName);

                _currentRoomId = SanitizeChannelToken(roomId);
                ActivePositionalChannelName = channelName;
                ActiveRadioChannelName = $"zao_radio_{_currentRoomId}";
                IsInPositionalChannel = true;
                IsRadioModeActive = false;
                _hasSentInitial3DPos = false;

                OnVoiceConnectionChanged?.Invoke(true);
                OnRadioModeChanged?.Invoke(false);

                Debug.Log($"[VivoxProximityVoiceManager] Подключён к 3D-каналу '{channelName}' (audible={safeAudible}m, conv={safeConversational}m).");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка входа в 3D-канал '{channelName}': {ex.Message}");
                IsInPositionalChannel = false;
                return false;
            }
        }

        /// <summary>
        /// Переключает режим рации:
        /// true — подключается к 2D групповому каналу рации и переводит передачу туда (слышно всем на карте);
        /// false — возвращает передачу в 3D позиционный канал.
        /// </summary>
        public async Task<bool> SetRadioModeAsync(bool enabled)
        {
            if (!IsLoggedIn || !IsInPositionalChannel || string.IsNullOrEmpty(ActiveRadioChannelName))
            {
                IsRadioModeActive = false;
                return false;
            }

            if (IsRadioModeActive == enabled)
            {
                return true;
            }

            try
            {
                if (enabled)
                {
                    if (!VivoxService.Instance.ActiveChannels.ContainsKey(ActiveRadioChannelName))
                    {
                        await VivoxService.Instance.JoinGroupChannelAsync(ActiveRadioChannelName, ChatCapability.AudioOnly);
                    }

                    await VivoxService.Instance.SetChannelTransmissionModeAsync(TransmissionMode.Single, ActiveRadioChannelName);
                }
                else
                {
                    await VivoxService.Instance.SetChannelTransmissionModeAsync(TransmissionMode.Single, ActivePositionalChannelName);
                }

                IsRadioModeActive = enabled;
                OnRadioModeChanged?.Invoke(IsRadioModeActive);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка переключения режима рации ({enabled}): {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Отключает/включает локальный микрофон.
        /// </summary>
        public void SetInputMuted(bool muted)
        {
            IsInputMuted = muted;

            if (!IsLoggedIn)
            {
                return;
            }

            try
            {
                if (muted)
                {
                    VivoxService.Instance.MuteInputDevice();
                }
                else
                {
                    VivoxService.Instance.UnmuteInputDevice();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка управления микрофоном: {ex.Message}");
            }
        }

        /// <summary>
        /// Привязывает трансформ головы локального игрока (для 3D-позиционирования) и сетевой эмиттер шума (для ИИ).
        /// </summary>
        public void RegisterLocalHead(Transform headTransform, PlayerVoiceNoiseEmitter noiseEmitter = null)
        {
            _localHeadTransform = headTransform;
            if (noiseEmitter != null)
            {
                _localNoiseEmitter = noiseEmitter;
            }

            _hasSentInitial3DPos = false;
        }

        /// <summary>
        /// Отвязывает трансформ головы локального игрока при деспавне.
        /// </summary>
        public void UnregisterLocalHead(Transform headTransform)
        {
            if (_localHeadTransform == headTransform)
            {
                _localHeadTransform = null;
            }

            if (_localNoiseEmitter != null && headTransform != null && _localNoiseEmitter.transform == headTransform)
            {
                _localNoiseEmitter = null;
            }
        }

        /// <summary>
        /// Покидает все активные голосовые каналы Vivox.
        /// </summary>
        public async Task LeaveAllChannelsAsync()
        {
            bool wasConnected = IsInPositionalChannel;

            IsInPositionalChannel = false;
            IsRadioModeActive = false;
            ActivePositionalChannelName = null;
            ActiveRadioChannelName = null;
            _currentRoomId = null;
            _hasSentInitial3DPos = false;

            if (IsLoggedIn)
            {
                try
                {
                    await VivoxService.Instance.LeaveAllChannelsAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка выхода из каналов Vivox: {ex.Message}");
                }
            }

            if (wasConnected)
            {
                OnVoiceConnectionChanged?.Invoke(false);
                OnRadioModeChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Полный выход из Vivox.
        /// </summary>
        public async Task LogoutAsync()
        {
            await LeaveAllChannelsAsync();

            if (IsLoggedIn)
            {
                try
                {
                    await VivoxService.Instance.LogoutAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка выхода из Vivox: {ex.Message}");
                }
            }
        }

        private void Update3DHeadPosition()
        {
            if (!IsInPositionalChannel || string.IsNullOrEmpty(ActivePositionalChannelName) || _localHeadTransform == null)
            {
                return;
            }

            if (Time.unscaledTime < _nextPositionUpdateTime)
            {
                return;
            }

            _nextPositionUpdateTime = Time.unscaledTime + (1f / Mathf.Max(1f, positionUpdateHz));

            Vector3 pos = _localHeadTransform.position;
            Quaternion rot = _localHeadTransform.rotation;

            bool movedEnough = !_hasSentInitial3DPos
                               || (pos - _lastSentHeadPos).sqrMagnitude >= minPositionDeltaMeters * minPositionDeltaMeters
                               || Quaternion.Angle(rot, _lastSentHeadRot) >= minRotationDeltaDegrees;

            if (!movedEnough)
            {
                return;
            }

            try
            {
                VivoxService.Instance.Set3DPosition(
                    pos,
                    pos,
                    _localHeadTransform.forward,
                    _localHeadTransform.up,
                    ActivePositionalChannelName,
                    allowPanning: true);

                _lastSentHeadPos = pos;
                _lastSentHeadRot = rot;
                _hasSentInitial3DPos = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VivoxProximityVoiceManager] Ошибка Set3DPosition: {ex.Message}");
            }
        }

        private void UpdateLocalAudioEnergy()
        {
            float rawEnergy = 0f;

            if (IsLoggedIn && !IsInputMuted && TryGetLocalParticipant(out VivoxParticipant selfParticipant))
            {
                rawEnergy = Mathf.Clamp01((float)selfParticipant.AudioEnergy);
            }

            RawAudioEnergy = rawEnergy;

            float gated = rawEnergy >= noiseGateThreshold
                ? Mathf.InverseLerp(noiseGateThreshold, 1f, rawEnergy)
                : 0f;

            float smoothFactor = 1f - Mathf.Exp(-Time.unscaledDeltaTime / Mathf.Max(0.01f, loudnessSmoothingWindow));
            CurrentVoiceLoudness = Mathf.Lerp(CurrentVoiceLoudness, gated, smoothFactor);

            if (CurrentVoiceLoudness < 0.002f && gated <= 0f)
            {
                CurrentVoiceLoudness = 0f;
            }

            OnLocalLoudnessUpdated?.Invoke(CurrentVoiceLoudness);
        }

        private void UpdateAiNoiseReporting()
        {
            if (_localNoiseEmitter == null || !_localNoiseEmitter.IsSpawned || !_localNoiseEmitter.IsOwner)
            {
                return;
            }

            if (Time.unscaledTime < _nextNoiseReportTime)
            {
                return;
            }

            _nextNoiseReportTime = Time.unscaledTime + (1f / Mathf.Max(1f, aiNoiseReportHz));

            bool isSpeaking = CurrentVoiceLoudness > 0.01f;
            if (isSpeaking)
            {
                _localNoiseEmitter.ReportLocalLoudness(CurrentVoiceLoudness);
                _wasSendingNonZeroNoise = true;
            }
            else if (_wasSendingNonZeroNoise)
            {
                // Отправляем финальный 0, чтобы на Хосте не залипала последняя громкость
                _localNoiseEmitter.ReportLocalLoudness(0f);
                _wasSendingNonZeroNoise = false;
            }
        }

        private bool TryGetLocalParticipant(out VivoxParticipant selfParticipant)
        {
            selfParticipant = null;

            if (VivoxService.Instance == null || VivoxService.Instance.ActiveChannels == null)
            {
                return false;
            }

            string preferredChannel = IsRadioModeActive && !string.IsNullOrEmpty(ActiveRadioChannelName)
                ? ActiveRadioChannelName
                : ActivePositionalChannelName;

            if (!string.IsNullOrEmpty(preferredChannel)
                && VivoxService.Instance.ActiveChannels.TryGetValue(preferredChannel, out ReadOnlyCollection<VivoxParticipant> participants))
            {
                for (int i = 0; i < participants.Count; i++)
                {
                    if (participants[i].IsSelf)
                    {
                        selfParticipant = participants[i];
                        return true;
                    }
                }
            }

            foreach (var kvp in VivoxService.Instance.ActiveChannels)
            {
                ReadOnlyCollection<VivoxParticipant> list = kvp.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].IsSelf)
                    {
                        selfParticipant = list[i];
                        return true;
                    }
                }
            }

            return false;
        }

        private static string SanitizeChannelToken(string raw)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 0 ? sb.ToString() : "default";
        }
    }
}

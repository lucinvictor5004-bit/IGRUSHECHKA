using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Core;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Economy
{
    public enum ShiftCycleState : byte
    {
        Lobby = 0,
        Briefing = 1,
        ActiveShift = 2,
        SirenAvral = 3,
        BunkerClosedEvaluation = 4,
        ShopBreak = 5,
        BossVictory = 6,
        QuotaFailed = 7
    }

    /// <summary>
    /// Host-authoritative shift lifecycle controller:
    /// Lobby -> Briefing (15s) -> Day/Dusk/Night -> Siren (last 60s) -> Bunker Close & Quota Check -> Shop -> Next Shift / Boss / Victory / Fail.
    /// Synchronizes DayNightAtmosphereController and AudioManager ambience crossfades.
    /// </summary>
    public class ShiftCycleManager : NetworkBehaviour
    {
        public static ShiftCycleManager Instance { get; private set; }

        [Header("References")]
        [SerializeField] private GameDatabaseSO gameDatabase;
        [SerializeField] private EconomyConfigSO economyConfig;
        [SerializeField] private DayNightAtmosphereController atmosphereController;

        [Header("Timing Defaults")]
        [SerializeField] private float briefingDurationSeconds = 15f;
        [SerializeField] private float sirenWarningSeconds = 60f;
        [SerializeField] private float evaluationPauseSeconds = 5f;
        [SerializeField] private int defaultBaseQuota = 250;
        [SerializeField] private float defaultShiftDuration = 780f;

        public NetworkVariable<ShiftCycleState> CycleState { get; } = new NetworkVariable<ShiftCycleState>(
            ShiftCycleState.Lobby,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<int> CurrentShiftNumber { get; } = new NetworkVariable<int>(
            1,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<int> CurrentQuotaRubles { get; } = new NetworkVariable<int>(
            250,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<int> CollectedShiftRubles { get; } = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<int> BrigadeBudgetRubles { get; } = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> ShiftElapsedSeconds { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> ShiftDurationSeconds { get; } = new NetworkVariable<float>(
            780f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsBunkerOpen { get; } = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public EconomyConfigSO EconomyConfig => economyConfig;
        public string LastReprimandTitle { get; private set; } = string.Empty;
        public float RemainingShiftSeconds => Mathf.Max(0f, ShiftDurationSeconds.Value - ShiftElapsedSeconds.Value);
        public ShiftPhase CurrentDayPhase => atmosphereController != null ? atmosphereController.CurrentPhase : ShiftPhase.Day;
        public bool IsBossShift => CurrentShiftNumber.Value >= 5;
        public int ActivePlayerCount => GetCurrentPlayerCount();

        public float GetScaledThreatCountMultiplier()
        {
            return economyConfig != null
                ? economyConfig.GetThreatCountMultiplier(GetCurrentPlayerCount())
                : 1.0f;
        }

        public float GetScaledRewardMultiplier()
        {
            return economyConfig != null
                ? economyConfig.GetRewardMultiplier(GetCurrentPlayerCount())
                : 1.0f;
        }

        public event Action<ShiftCycleState> OnCycleStateChanged;
        public event Action<int, int> OnQuotaProgressChanged;
        public event Action<int> OnBudgetChanged;
        public event Action<string, int> OnQuotaFailedWithReprimand;

        private float _stateTimer;
        private bool _sirenTriggeredThisShift;
        private ShiftPhase _lastSyncedDayPhase = ShiftPhase.Day;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (atmosphereController == null)
            {
                atmosphereController = FindFirstObjectByType<DayNightAtmosphereController>();
            }
        }

        public override void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            CycleState.OnValueChanged += HandleCycleStateChanged;
            CollectedShiftRubles.OnValueChanged += HandleCollectedChanged;
            BrigadeBudgetRubles.OnValueChanged += HandleBudgetChanged;
            ShiftElapsedSeconds.OnValueChanged += HandleElapsedChanged;
        }

        public override void OnNetworkDespawn()
        {
            CycleState.OnValueChanged -= HandleCycleStateChanged;
            CollectedShiftRubles.OnValueChanged -= HandleCollectedChanged;
            BrigadeBudgetRubles.OnValueChanged -= HandleBudgetChanged;
            ShiftElapsedSeconds.OnValueChanged -= HandleElapsedChanged;

            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer)
            {
                return;
            }

            float dt = Time.deltaTime;

            switch (CycleState.Value)
            {
                case ShiftCycleState.Briefing:
                    _stateTimer -= dt;
                    if (_stateTimer <= 0f)
                    {
                        BeginActiveShiftOnServer();
                    }
                    break;

                case ShiftCycleState.ActiveShift:
                case ShiftCycleState.SirenAvral:
                    ShiftElapsedSeconds.Value = Mathf.Min(ShiftDurationSeconds.Value, ShiftElapsedSeconds.Value + dt);
                    float remaining = RemainingShiftSeconds;

                    if (!_sirenTriggeredThisShift && remaining <= sirenWarningSeconds)
                    {
                        _sirenTriggeredThisShift = true;
                        CycleState.Value = ShiftCycleState.SirenAvral;
                        DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.SirenWarning);
                    }

                    if (remaining <= 0f)
                    {
                        CloseBunkerAndEvaluateOnServer();
                    }
                    break;

                case ShiftCycleState.BunkerClosedEvaluation:
                    _stateTimer -= dt;
                    if (_stateTimer <= 0f)
                    {
                        FinalizeQuotaEvaluationOnServer();
                    }
                    break;
            }
        }

        #region Server Controls & RPCs

        [Rpc(SendTo.Server)]
        public void RequestStartNextShiftServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            if (CycleState.Value == ShiftCycleState.Lobby ||
                CycleState.Value == ShiftCycleState.ShopBreak ||
                CycleState.Value == ShiftCycleState.QuotaFailed)
            {
                StartBriefingOnServer(CurrentShiftNumber.Value);
            }
        }

        [Rpc(SendTo.Server)]
        public void RequestRetryFailedShiftServerRpc()
        {
            if (!IsServer || CycleState.Value != ShiftCycleState.QuotaFailed)
            {
                return;
            }

            // Reprimand 25% bonus deduction was already applied during evaluation (never wipes gear/progress!).
            StartBriefingOnServer(CurrentShiftNumber.Value);
        }

        [Rpc(SendTo.Server)]
        public void RequestRestartCampaignServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            CurrentShiftNumber.Value = 1;
            BrigadeBudgetRubles.Value = 0;
            CollectedShiftRubles.Value = 0;
            StartBriefingOnServer(1);
        }

        public void StartBriefingOnServer(int shiftNumber)
        {
            if (!IsServer)
            {
                return;
            }

            CurrentShiftNumber.Value = Mathf.Clamp(shiftNumber, 1, 5);
            ShiftConfigSO cfg = gameDatabase != null ? gameDatabase.GetShift(CurrentShiftNumber.Value) : null;

            int playerCount = GetCurrentPlayerCount();
            if (economyConfig != null)
            {
                CurrentQuotaRubles.Value = economyConfig.GetScaledQuota(CurrentShiftNumber.Value, playerCount);
                ShiftDurationSeconds.Value = economyConfig.shiftDurationSeconds;
                briefingDurationSeconds = economyConfig.briefingDurationSeconds;
                sirenWarningSeconds = economyConfig.sirenWarningSeconds;
                evaluationPauseSeconds = economyConfig.evaluationPauseSeconds;
            }
            else
            {
                CurrentQuotaRubles.Value = cfg != null ? cfg.GetScaledQuota(playerCount) : defaultBaseQuota * CurrentShiftNumber.Value;
                ShiftDurationSeconds.Value = cfg != null ? cfg.durationSeconds : defaultShiftDuration;
            }

            ShiftElapsedSeconds.Value = 0f;
            CollectedShiftRubles.Value = 0;
            IsBunkerOpen.Value = true;
            _sirenTriggeredThisShift = false;
            _stateTimer = briefingDurationSeconds;

            ReviveAllDownedPlayersOnServer();
            CycleState.Value = ShiftCycleState.Briefing;

            string startLine = cfg != null && !string.IsNullOrWhiteSpace(cfg.zinaidaStartLine)
                ? cfg.zinaidaStartLine
                : null;
            DispatcherZinaidaController.Instance?.SpeakPresetOnServer(
                IsBossShift ? ZinaidaLineType.BossSpawned : ZinaidaLineType.ShiftStart,
                startLine);
        }

        private void ReviveAllDownedPlayersOnServer()
        {
            if (!IsServer || NetworkManager == null || NetworkManager.ConnectedClientsList == null)
            {
                return;
            }

            for (int i = 0; i < NetworkManager.ConnectedClientsList.Count; i++)
            {
                NetworkObject playerObj = NetworkManager.ConnectedClientsList[i].PlayerObject;
                if (playerObj == null)
                {
                    continue;
                }

                PlayerHealthAndRagdoll health = playerObj.GetComponent<PlayerHealthAndRagdoll>();
                if (health != null && (health.IsDowned.Value || health.IsSoldAsBiomass.Value))
                {
                    health.ReviveForNewShiftOnServer();
                }
            }
        }

        private void BeginActiveShiftOnServer()
        {
            CycleState.Value = ShiftCycleState.ActiveShift;
            IsBunkerOpen.Value = true;
        }

        /// <summary>
        /// Allows any player at the Pier Scales to finish the shift immediately (quota met or early turn-in).
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RequestFinishShiftServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            if (CycleState.Value == ShiftCycleState.Briefing ||
                CycleState.Value == ShiftCycleState.ActiveShift ||
                CycleState.Value == ShiftCycleState.SirenAvral)
            {
                IsBunkerOpen.Value = false;
                FinalizeQuotaEvaluationOnServer();
            }
        }

        private void CloseBunkerAndEvaluateOnServer()
        {
            IsBunkerOpen.Value = false;
            CycleState.Value = ShiftCycleState.BunkerClosedEvaluation;
            _stateTimer = evaluationPauseSeconds;
        }

        private void FinalizeQuotaEvaluationOnServer()
        {
            ShiftConfigSO cfg = gameDatabase != null ? gameDatabase.GetShift(CurrentShiftNumber.Value) : null;
            int playerCount = GetCurrentPlayerCount();

            if (CollectedShiftRubles.Value >= CurrentQuotaRubles.Value)
            {
                int surplus = CollectedShiftRubles.Value - CurrentQuotaRubles.Value;
                int shiftBonus = economyConfig != null
                    ? economyConfig.GetShiftCompletionBonus(CurrentShiftNumber.Value, playerCount)
                    : 50 + CurrentShiftNumber.Value * 25;
                BrigadeBudgetRubles.Value += surplus + shiftBonus;

                if (CurrentShiftNumber.Value >= 5)
                {
                    CycleState.Value = ShiftCycleState.BossVictory;
                    DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.BossDefeated);
                }
                else
                {
                    CurrentShiftNumber.Value = Mathf.Min(5, CurrentShiftNumber.Value + 1);
                    CycleState.Value = ShiftCycleState.ShopBreak;
                    DispatcherZinaidaController.Instance?.SpeakPresetOnServer(
                        ZinaidaLineType.ShiftSuccess,
                        cfg != null ? cfg.zinaidaSuccessLine : null);
                }
            }
            else
            {
                // Funny reprimand penalty: 25% bonus deduction, NEVER wipes gear or progression!
                int penalty = economyConfig != null
                    ? economyConfig.CalculateFailurePenaltyRubles(BrigadeBudgetRubles.Value)
                    : Mathf.RoundToInt(BrigadeBudgetRubles.Value * 0.25f);
                if (penalty > 0)
                {
                    BrigadeBudgetRubles.Value = Mathf.Max(0, BrigadeBudgetRubles.Value - penalty);
                }

                string reprimand = economyConfig != null
                    ? economyConfig.GetRandomReprimandTitle()
                    : "Штраф-выговор от Гендира (-25% премии)";
                LastReprimandTitle = reprimand;

                CycleState.Value = ShiftCycleState.QuotaFailed;
                NotifyReprimandClientRpc(reprimand, penalty);

                string failLine = $"{reprimand}! Снаряжение и лодка сохранены — закрывайте недостачу на повторной смене!";
                DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.ShiftFail, failLine);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyReprimandClientRpc(string reprimandTitle, int penaltyRubles)
        {
            LastReprimandTitle = reprimandTitle;
            OnQuotaFailedWithReprimand?.Invoke(reprimandTitle, penaltyRubles);
        }

        [Rpc(SendTo.Server)]
        public void DebugAddRublesServerRpc(int amount)
        {
            if (!IsServer)
            {
                return;
            }

            BrigadeBudgetRubles.Value = Mathf.Max(0, BrigadeBudgetRubles.Value + amount);
            CollectedShiftRubles.Value = Mathf.Max(0, CollectedShiftRubles.Value + amount);
        }

        [Rpc(SendTo.Server)]
        public void DebugCompleteQuotaServerRpc()
        {
            if (!IsServer)
            {
                return;
            }

            if (CollectedShiftRubles.Value < CurrentQuotaRubles.Value)
            {
                CollectedShiftRubles.Value = CurrentQuotaRubles.Value;
            }
        }

        public void AddCollectedRublesOnServer(int rubles)
        {
            if (!IsServer || rubles == 0)
            {
                return;
            }

            CollectedShiftRubles.Value = Mathf.Max(0, CollectedShiftRubles.Value + rubles);
        }

        public void ApplyFineOnServer(int fineRubles)
        {
            if (!IsServer || fineRubles <= 0)
            {
                return;
            }

            if (BrigadeBudgetRubles.Value >= fineRubles)
            {
                BrigadeBudgetRubles.Value -= fineRubles;
            }
            else
            {
                int remainingFine = fineRubles - BrigadeBudgetRubles.Value;
                BrigadeBudgetRubles.Value = 0;
                CollectedShiftRubles.Value = Mathf.Max(0, CollectedShiftRubles.Value - remainingFine);
            }
        }

        public bool TrySpendBudgetOnServer(int costRubles)
        {
            if (!IsServer || costRubles < 0 || BrigadeBudgetRubles.Value < costRubles)
            {
                return false;
            }

            BrigadeBudgetRubles.Value -= costRubles;
            return true;
        }

        public void TriggerBossVictoryOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            CycleState.Value = ShiftCycleState.BossVictory;
            DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.BossDefeated);
        }

        #endregion

        #region Callbacks & Atmosphere/Audio Sync

        private void HandleCycleStateChanged(ShiftCycleState previousValue, ShiftCycleState newValue)
        {
            OnCycleStateChanged?.Invoke(newValue);
        }

        private void HandleCollectedChanged(int previousValue, int newValue)
        {
            OnQuotaProgressChanged?.Invoke(newValue, CurrentQuotaRubles.Value);
        }

        private void HandleBudgetChanged(int previousValue, int newValue)
        {
            OnBudgetChanged?.Invoke(newValue);
        }

        private void HandleElapsedChanged(float previousValue, float newValue)
        {
            if (atmosphereController != null)
            {
                atmosphereController.SetElapsedShiftTime(newValue);
                ShiftPhase phase = atmosphereController.CurrentPhase;
                if (phase != _lastSyncedDayPhase)
                {
                    _lastSyncedDayPhase = phase;
                    SyncAmbienceForPhase(phase);
                }
            }
        }

        private static void SyncAmbienceForPhase(ShiftPhase phase)
        {
            if (AudioManager.Instance == null)
            {
                return;
            }

            AmbienceId targetAmbience = phase == ShiftPhase.NightAvral
                ? AmbienceId.SwampNight
                : AmbienceId.SwampDay;
            AudioManager.Instance.PlayAmbience(targetAmbience, 3.0f);
        }

        private int GetCurrentPlayerCount()
        {
            if (PlayerNetworkRegistry.Instance != null && PlayerNetworkRegistry.Instance.PlayerCount > 0)
            {
                return PlayerNetworkRegistry.Instance.PlayerCount;
            }

            if (NetworkManager != null && NetworkManager.ConnectedClientsIds != null)
            {
                return Mathf.Max(1, NetworkManager.ConnectedClientsIds.Count);
            }

            return 1;
        }

        #endregion
    }
}

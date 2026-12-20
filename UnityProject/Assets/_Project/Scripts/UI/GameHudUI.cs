using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// 100% Pure Adaptive uGUI In-Game HUD (ZERO OnGUI) for «ЗАО ПОСЛЕДНИЙ УЛОВ»:
    /// - Dynamic center dot crosshair (expands & turns ZAO orange on interactable + [E] prompt)
    /// - Auto-hiding bottom-left Health & Stamina bars (fades to 0.15 alpha after 3s at 100%)
    /// - Bottom-center 4-slot Hotbar with procedural icons and orange active highlight
    /// - Top-right Shift Quota panel (Rubles progress bar, Shift number, stylized clock 08:15)
    /// - Fishing Gauge (Cast power, Bite alert, Tension + Catch Progress + Co-op «РЕПКА!» banner)
    /// - Animated Top-Left Event Feed (up to 5 lines, auto-fade after 7s) + PushEvent() API
    /// - Animated Toast Notification banner + ShowToast(title, subtitle) API
    /// - Overhead teammate nameplates + voice speaking icon (projected within 22m or aimed)
    /// - Dispatcher Zinaida radio subtitles (respects ZAO_Subtitles & ZAO_HudScale)
    /// </summary>
    public class GameHudUI : MonoBehaviour
    {
        public const string PrefKeyHudScale = "ZAO_HudScale";
        public const string PrefKeySubtitles = "ZAO_Subtitles";

        public static GameHudUI Instance { get; private set; }

        private static readonly string[] SlotTitles =
        {
            "Удочка",
            "Фонарь",
            "Дефиб",
            "Руки"
        };

        private sealed class EventFeedSlot
        {
            public RectTransform root;
            public CanvasGroup group;
            public Image accentBar;
            public Text label;
            public float remainingTime;
            public float slideOffset;
            public bool active;
        }

        private sealed class OverheadNameplate
        {
            public RectTransform root;
            public CanvasGroup group;
            public Text nameText;
            public Image speakerIcon;
        }

        private Canvas _hudCanvas;
        private CanvasScaler _hudScaler;
        private CanvasGroup _hudRootGroup;
        private RectTransform _hudRootRect;

        // Crosshair & prompt
        private Image _crosshairDot;
        private Image _crosshairRing;
        private CanvasGroup _promptGroup;
        private Text _promptText;

        // Vitals (bottom-left, auto-hide)
        private CanvasGroup _vitalsGroup;
        private Image _hpFill;
        private Text _hpText;
        private Image _staminaFill;
        private Text _staminaText;
        private Image _micFill;
        private Image _micIcon;
        private float _vitalsFullTimer = 3.5f;

        // Hotbar (bottom-center)
        private Image[] _slotBg;
        private Image[] _slotBorderAccent;
        private RectTransform[] _slotRects;
        private int _lastActiveSlot = -1;

        // Shift Quota (top-right)
        private Text _shiftHeaderText;
        private Text _shiftClockText;
        private Text _quotaValueText;
        private Image _quotaFill;
        private Text _budgetText;

        // Fishing Gauge
        private CanvasGroup _castPanelGroup;
        private Image _castFill;
        private Text _castLabel;
        private RectTransform _biteBannerRect;
        private CanvasGroup _biteBannerGroup;
        private CanvasGroup _reelPanelGroup;
        private Text _reelHeaderText;
        private Text _reelHintText;
        private Image _tensionFill;
        private Image _catchProgressFill;
        private RectTransform _miniGameTrackRect;
        private RectTransform _miniGameZoneRect;
        private Image _miniGameZoneImage;
        private RectTransform _miniGameFishIconRect;
        private CanvasGroup _repkaGroup;
        private Text _repkaText;
        private float _reelStartDistance = 12f;
        private FishingPhase _lastFishingPhase = FishingPhase.Idle;

        // Event Feed (top-left, 5 lines)
        private readonly EventFeedSlot[] _eventSlots = new EventFeedSlot[5];

        // Toast Notification (top-center)
        private RectTransform _toastRect;
        private CanvasGroup _toastGroup;
        private Text _toastTitleText;
        private Text _toastSubtitleText;
        private float _toastTimer;

        // Dispatcher Zinaida Subtitles
        private CanvasGroup _subtitleGroup;
        private Text _subtitleText;

        // Overhead Teammate Nameplates
        private RectTransform _overheadContainer;
        private readonly List<OverheadNameplate> _overheadPool = new List<OverheadNameplate>(6);

        // Runtime references
        private FirstPersonPlayerController _localPlayer;
        private PlayerHealthAndRagdoll _localHealth;
        private PlayerCarryController _localCarry;
        private FishingRodController _localRod;
        private RepkaChainHelper _localRepka;
        private MainMenuAndLobbyUI _lobbyUi;
        private ShopAndEncyclopediaUI _shopUi;
        private SettingsMenuUI _settingsUi;

        private bool _rodBound;
        private bool _shopBound;
        private float _nextPlayerSearchTime;
        private float _hudScale = 1f;
        private bool _subtitlesEnabled = true;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }

            _lobbyUi = FindFirstObjectByType<MainMenuAndLobbyUI>();
            _shopUi = FindFirstObjectByType<ShopAndEncyclopediaUI>();
            _settingsUi = FindFirstObjectByType<SettingsMenuUI>();

            _hudScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefKeyHudScale, 1f), 0.75f, 1.25f);
            _subtitlesEnabled = PlayerPrefs.GetInt(PrefKeySubtitles, 1) == 1;

            BuildHudHierarchy();
            ApplyHudScale(_hudScale);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            UnbindLocalRodEvents();
            if (_shopBound && ShopTerminalController.Instance != null)
            {
                ShopTerminalController.Instance.OnItemPurchased -= HandleShopItemPurchased;
            }
            _shopBound = false;
        }

        private void Update()
        {
            if (_localPlayer == null && Time.unscaledTime >= _nextPlayerSearchTime)
            {
                _nextPlayerSearchTime = Time.unscaledTime + 0.4f;
                TryResolveLocalPlayer();
            }

            if (!_shopBound && ShopTerminalController.Instance != null)
            {
                ShopTerminalController.Instance.OnItemPurchased += HandleShopItemPurchased;
                _shopBound = true;
            }

            bool blockedByOverlay =
                (_lobbyUi != null && _lobbyUi.IsMenuVisible) ||
                (_shopUi != null && _shopUi.IsOpen) ||
                (_settingsUi != null && _settingsUi.IsOpen);

            float targetAlpha = blockedByOverlay ? 0f : 1f;
            float dt = Time.unscaledDeltaTime;
            _hudRootGroup.alpha = Mathf.MoveTowards(_hudRootGroup.alpha, targetAlpha, dt * 8f);
            bool visible = _hudRootGroup.alpha > 0.01f;
            if (_hudCanvas.enabled != visible)
            {
                _hudCanvas.enabled = visible;
            }

            if (!visible)
            {
                return;
            }

            UpdateCrosshairAndPrompt(dt);
            UpdateVitals(dt);
            UpdateHotbar(dt);
            UpdateShiftQuota();
            UpdateFishingGauge(dt);
            UpdateEventFeed(dt);
            UpdateToast(dt);
            UpdateZinaidaSubtitles(dt);
            UpdateOverheadTeammates();
        }

        #region Public API

        public static void PushEvent(string message, Color? accent = null)
        {
            if (Instance != null)
            {
                Instance.AddEventLine(message, accent);
            }
        }

        public void AddEventLine(string message, Color? accent = null)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            // Shift existing entries down
            for (int i = _eventSlots.Length - 1; i > 0; i--)
            {
                EventFeedSlot dst = _eventSlots[i];
                EventFeedSlot src = _eventSlots[i - 1];
                dst.active = src.active;
                dst.remainingTime = src.remainingTime;
                dst.label.text = src.label.text;
                dst.accentBar.color = src.accentBar.color;
                dst.slideOffset = 0f;
            }

            EventFeedSlot top = _eventSlots[0];
            top.active = true;
            top.remainingTime = 7.0f;
            top.label.text = message;
            top.accentBar.color = accent ?? ZaoPalette.ZaoOrange;
            top.slideOffset = -45f;
            top.root.gameObject.SetActive(true);
            top.group.alpha = 0f;
        }

        public static void ShowToast(string title, string subtitle = "")
        {
            if (Instance != null)
            {
                Instance.DisplayToast(title, subtitle);
            }
        }

        public void DisplayToast(string title, string subtitle = "")
        {
            if (_toastTitleText == null)
            {
                return;
            }

            _toastTitleText.text = title ?? string.Empty;
            _toastSubtitleText.text = subtitle ?? string.Empty;
            _toastSubtitleText.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
            _toastTimer = 3.6f;
            _toastRect.gameObject.SetActive(true);
        }

        public void ApplyHudScale(float scale)
        {
            _hudScale = Mathf.Clamp(scale, 0.75f, 1.25f);
            if (_hudScaler != null)
            {
                // Inverse reference resolution scales the HUD cleanly without breaking edge anchors!
                _hudScaler.referenceResolution = new Vector2(1920f / _hudScale, 1080f / _hudScale);
            }
        }

        public void SetSubtitlesEnabled(bool enabled)
        {
            _subtitlesEnabled = enabled;
            if (!enabled && _subtitleGroup != null)
            {
                _subtitleGroup.alpha = 0f;
                _subtitleGroup.gameObject.SetActive(false);
            }
        }

        #endregion

        #region Local Player & Event Binding

        private void TryResolveLocalPlayer()
        {
            FirstPersonPlayerController candidate = null;
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                candidate = NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<FirstPersonPlayerController>();
            }

            if (candidate == null)
            {
                FirstPersonPlayerController[] all = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].IsLocalControlActive)
                    {
                        candidate = all[i];
                        break;
                    }
                }
            }

            if (candidate == null)
            {
                return;
            }

            UnbindLocalRodEvents();
            _localPlayer = candidate;
            _localHealth = candidate.GetComponent<PlayerHealthAndRagdoll>();
            _localCarry = candidate.GetComponent<PlayerCarryController>();
            _localRod = candidate.GetComponent<FishingRodController>();
            _localRepka = candidate.GetComponent<RepkaChainHelper>();

            if (_localRod != null)
            {
                _localRod.OnFishCaught += HandleFishCaught;
                _localRod.OnLineSnapped += HandleLineSnapped;
                _localRod.OnFishEscaped += HandleFishEscaped;
                _rodBound = true;
            }
        }

        private void UnbindLocalRodEvents()
        {
            if (_rodBound && _localRod != null)
            {
                _localRod.OnFishCaught -= HandleFishCaught;
                _localRod.OnLineSnapped -= HandleLineSnapped;
                _localRod.OnFishEscaped -= HandleFishEscaped;
            }
            _rodBound = false;
        }

        private void HandleFishCaught(ushort fishNetId, float weightKg)
        {
            string playerName = NetworkSessionManager.Instance != null
                ? NetworkSessionManager.Instance.LocalPlayerName
                : "Вы";
            string fishName = _localRod != null && !string.IsNullOrEmpty(_localRod.HookedFishDisplayName)
                ? _localRod.HookedFishDisplayName
                : $"Улов #{fishNetId}";

            AddEventLine($"«{playerName} вытащил: {fishName} ({weightKg:F1} кг)»", ZaoPalette.QuotaGreen);
            DisplayToast("УЛОВ ПОЙМАН!", $"{fishName} — {weightKg:F1} кг. Подберите на [E] и отнесите на весы!");
        }

        private void HandleLineSnapped()
        {
            AddEventLine("Леска лопнула от перенатяжения!", ZaoPalette.DangerRed);
            DisplayToast("ЛЕСКА ЛОПНУЛА!", "Отпускайте [ЛКМ] во время рывков рыбы!");
        }

        private void HandleFishEscaped()
        {
            AddEventLine("Рыба сорвалась с крючка...", ZaoPalette.WarningYellow);
        }

        private void HandleShopItemPurchased(ushort itemNetId, string displayName)
        {
            AddEventLine($"ЗАО-Снаб: куплено «{displayName}»", ZaoPalette.CyanAccent);
            DisplayToast("ПОКУПКА В ЗАО-СНАБ", displayName);
        }

        #endregion

        #region Per-Frame Updates

        private void UpdateCrosshairAndPrompt(float dt)
        {
            bool hasTarget = _localPlayer != null && _localPlayer.CurrentInteractable != null;
            float targetScale = hasTarget ? 1.65f : 1.0f;
            Color targetColor = hasTarget ? ZaoPalette.ZaoOrange : new Color(0.94f, 0.93f, 0.90f, 0.86f);

            float t = 1f - Mathf.Exp(-14f * dt);
            _crosshairDot.rectTransform.localScale = Vector3.Lerp(_crosshairDot.rectTransform.localScale, Vector3.one * targetScale, t);
            _crosshairDot.color = Color.Lerp(_crosshairDot.color, targetColor, t);

            Color ringTarget = hasTarget ? new Color(ZaoPalette.ZaoOrange.r, ZaoPalette.ZaoOrange.g, ZaoPalette.ZaoOrange.b, 0.85f) : new Color(1f, 1f, 1f, 0f);
            _crosshairRing.color = Color.Lerp(_crosshairRing.color, ringTarget, t);
            _crosshairRing.rectTransform.localScale = Vector3.Lerp(_crosshairRing.rectTransform.localScale, Vector3.one * (hasTarget ? 1.15f : 0.7f), t);

            string prompt = _localPlayer != null ? _localPlayer.CurrentPromptText : string.Empty;
            if (string.IsNullOrEmpty(prompt) && _localCarry != null && _localCarry.IsCarrying && _localCarry.CurrentlyCarriedItem != null)
            {
                prompt = $"Несёшь: {_localCarry.CurrentlyCarriedItem.ItemDisplayName}  |  [G] Бросить  |  [ПКМ] Зарядить бросок";
            }

            bool showPrompt = !string.IsNullOrEmpty(prompt);
            if (showPrompt)
            {
                _promptText.text = prompt;
                if (!_promptGroup.gameObject.activeSelf)
                {
                    _promptGroup.gameObject.SetActive(true);
                }
            }

            _promptGroup.alpha = Mathf.MoveTowards(_promptGroup.alpha, showPrompt ? 1f : 0f, dt * 10f);
            if (!showPrompt && _promptGroup.alpha <= 0.01f && _promptGroup.gameObject.activeSelf)
            {
                _promptGroup.gameObject.SetActive(false);
            }
        }

        private void UpdateVitals(float dt)
        {
            float hpNorm = 1f;
            float hpVal = 100f;
            if (_localHealth != null && _localHealth.MaxHp > 0f)
            {
                hpVal = _localHealth.IsSpawned ? _localHealth.CurrentHp.Value : _localHealth.MaxHp;
                hpNorm = Mathf.Clamp01(hpVal / _localHealth.MaxHp);
            }

            float stamNorm = _localPlayer != null ? _localPlayer.StaminaNormalized : 1f;
            float micLoudness = VivoxProximityVoiceManager.Instance != null
                ? VivoxProximityVoiceManager.Instance.CurrentVoiceLoudness
                : 0f;

            _hpFill.fillAmount = Mathf.Lerp(_hpFill.fillAmount, hpNorm, 1f - Mathf.Exp(-12f * dt));
            _hpText.text = $"ЗДОРОВЬЕ  {Mathf.RoundToInt(hpVal)}";

            _staminaFill.fillAmount = Mathf.Lerp(_staminaFill.fillAmount, stamNorm, 1f - Mathf.Exp(-14f * dt));
            _staminaFill.color = (_localPlayer != null && _localPlayer.IsExhausted) ? ZaoPalette.DangerRed : ZaoPalette.CyanAccent;
            _staminaText.text = $"СТАМИНА  {Mathf.RoundToInt(stamNorm * 100f)}%";

            _micFill.fillAmount = Mathf.Lerp(_micFill.fillAmount, micLoudness, 1f - Mathf.Exp(-16f * dt));
            _micFill.color = micLoudness > 0.65f ? ZaoPalette.DangerRed : (micLoudness > 0.25f ? ZaoPalette.WarningYellow : ZaoPalette.QuotaGreen);
            _micIcon.color = micLoudness > 0.05f ? ZaoPalette.QuotaGreen : ZaoPalette.MutedText;

            // Auto-hide vitals after 3s at 100% HP & Stamina
            bool active = hpNorm < 0.995f || stamNorm < 0.995f || micLoudness > 0.06f;
            if (active)
            {
                _vitalsFullTimer = 0f;
            }
            else
            {
                _vitalsFullTimer += dt;
            }

            float targetAlpha = _vitalsFullTimer >= 3.0f ? 0.15f : 1.0f;
            _vitalsGroup.alpha = Mathf.MoveTowards(_vitalsGroup.alpha, targetAlpha, dt * 2.5f);
        }

        private void UpdateHotbar(float dt)
        {
            int activeSlot = _localPlayer != null ? _localPlayer.ActiveSlot : 0;
            activeSlot = Mathf.Clamp(activeSlot, 0, SlotTitles.Length - 1);

            float t = 1f - Mathf.Exp(-14f * dt);
            for (int i = 0; i < _slotRects.Length; i++)
            {
                bool isActive = i == activeSlot;
                Color targetBg = isActive ? new Color(0.18f, 0.21f, 0.24f, 0.96f) : ZaoPalette.PanelDark;
                _slotBg[i].color = Color.Lerp(_slotBg[i].color, targetBg, t);
                _slotBorderAccent[i].color = Color.Lerp(
                    _slotBorderAccent[i].color,
                    isActive ? ZaoPalette.ZaoOrange : new Color(1f, 1f, 1f, 0.08f),
                    t);

                Vector3 targetScale = isActive ? new Vector3(1.07f, 1.07f, 1f) : Vector3.one;
                _slotRects[i].localScale = Vector3.Lerp(_slotRects[i].localScale, targetScale, t);
            }

            if (activeSlot != _lastActiveSlot && _lastActiveSlot != -1)
            {
                UguiFactory.PlayHoverSfx();
            }
            _lastActiveSlot = activeSlot;
        }

        private void UpdateShiftQuota()
        {
            ShiftCycleManager shift = ShiftCycleManager.Instance;
            if (shift == null || !shift.IsSpawned)
            {
                _shiftHeaderText.text = "СМЕНА 1  •  ДЕНЬ";
                _shiftClockText.text = "08:00";
                _quotaValueText.text = "Улов: 0 / 250 ₽";
                _quotaFill.fillAmount = 0f;
                _quotaFill.color = ZaoPalette.ZaoOrange;
                _budgetText.text = "Касса бригады: 0 ₽";
                return;
            }

            int collected = shift.CollectedShiftRubles.Value;
            int quota = Mathf.Max(1, shift.CurrentQuotaRubles.Value);
            int budget = shift.BrigadeBudgetRubles.Value;
            int shiftNum = shift.CurrentShiftNumber.Value;

            string phaseName = shift.CurrentDayPhase switch
            {
                ShiftPhase.Day => "ДЕНЬ",
                ShiftPhase.Dusk => "СУМЕРКИ",
                _ => "НОЧЬ / АВРАЛ"
            };

            // Stylized shift clock: 08:00 to 22:00 across shift duration
            float duration = Mathf.Max(1f, shift.ShiftDurationSeconds.Value);
            float progress = Mathf.Clamp01(shift.ShiftElapsedSeconds.Value / duration);
            float totalMinutes = Mathf.Lerp(8f * 60f, 22f * 60f, progress);
            int clockH = Mathf.FloorToInt(totalMinutes / 60f) % 24;
            int clockM = Mathf.FloorToInt(totalMinutes % 60f);

            int remMin = Mathf.FloorToInt(shift.RemainingShiftSeconds / 60f);
            int remSec = Mathf.FloorToInt(shift.RemainingShiftSeconds % 60f);

            _shiftHeaderText.text = $"СМЕНА {shiftNum}  •  {phaseName}";
            _shiftClockText.text = $"{clockH:00}:{clockM:00}  ({remMin:00}:{remSec:00})";
            _shiftClockText.color = shift.RemainingShiftSeconds <= 60f ? ZaoPalette.DangerRed : ZaoPalette.WarningYellow;

            _quotaValueText.text = $"Улов: {collected} / {quota} ₽";
            float ratio = Mathf.Clamp01(collected / (float)quota);
            _quotaFill.fillAmount = ratio;
            _quotaFill.color = collected >= quota ? ZaoPalette.QuotaGreen : ZaoPalette.ZaoOrange;
            _budgetText.text = $"Касса бригады: {budget} ₽";
        }

        private void UpdateFishingGauge(float dt)
        {
            // 1. Cast / Throw Charge bar
            float castCharge = _localRod != null ? _localRod.CastChargeNormalized : 0f;
            float throwCharge = _localCarry != null ? _localCarry.ThrowChargeNormalized : 0f;
            bool showCast = castCharge > 0.005f;
            bool showThrow = !showCast && throwCharge > 0.005f;
            bool showCharge = showCast || showThrow;

            if (showCharge)
            {
                if (!_castPanelGroup.gameObject.activeSelf) _castPanelGroup.gameObject.SetActive(true);
                float val = showCast ? castCharge : throwCharge;
                _castFill.fillAmount = val;
                _castFill.color = Color.Lerp(ZaoPalette.CyanAccent, ZaoPalette.ZaoOrange, val);
                _castLabel.text = showCast
                    ? $"СИЛА ЗАБРОСА: {Mathf.RoundToInt(val * 100f)}%"
                    : $"СИЛА БРОСКА: {Mathf.RoundToInt(val * 100f)}%";
            }
            _castPanelGroup.alpha = Mathf.MoveTowards(_castPanelGroup.alpha, showCharge ? 1f : 0f, dt * 12f);
            if (!showCharge && _castPanelGroup.alpha <= 0.01f && _castPanelGroup.gameObject.activeSelf)
            {
                _castPanelGroup.gameObject.SetActive(false);
            }

            FishingPhase phase = _localRod != null ? _localRod.CurrentPhase : FishingPhase.Idle;
            if (phase == FishingPhase.Reeling && _lastFishingPhase != FishingPhase.Reeling && _localRod != null)
            {
                _reelStartDistance = Mathf.Max(4f, _localRod.CurrentFishDistance);
            }
            _lastFishingPhase = phase;

            // 2. Bite Alert Banner
            bool isBite = phase == FishingPhase.BiteWindow;
            if (isBite && !_biteBannerRect.gameObject.activeSelf)
            {
                _biteBannerRect.gameObject.SetActive(true);
            }
            _biteBannerGroup.alpha = Mathf.MoveTowards(_biteBannerGroup.alpha, isBite ? 1f : 0f, dt * 14f);
            if (isBite)
            {
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 18f) * 0.06f;
                _biteBannerRect.localScale = Vector3.one * pulse;
            }
            else if (_biteBannerGroup.alpha <= 0.01f && _biteBannerRect.gameObject.activeSelf)
            {
                _biteBannerRect.gameObject.SetActive(false);
            }

            // 3. Reeling Gauge (Tension + Catch Progress + Co-op Repka)
            bool isReeling = phase == FishingPhase.Reeling && _localRod != null;
            if (isReeling && !_reelPanelGroup.gameObject.activeSelf)
            {
                _reelPanelGroup.gameObject.SetActive(true);
            }
            _reelPanelGroup.alpha = Mathf.MoveTowards(_reelPanelGroup.alpha, isReeling ? 1f : 0f, dt * 10f);
            if (!isReeling && _reelPanelGroup.alpha <= 0.01f && _reelPanelGroup.gameObject.activeSelf)
            {
                _reelPanelGroup.gameObject.SetActive(false);
            }

            if (isReeling)
            {
                float fishPos = _localRod.MiniGameFishPos01;
                float barCenter = _localRod.MiniGameBarCenter01;
                float barHalf = _localRod.MiniGameBarHalfWidth;
                float progress = _localRod.MiniGameProgress01;
                bool inZone = _localRod.IsFishInCatchZone;
                bool superYank = _localRod.IsSuperYankReady;

                if (_miniGameZoneRect != null)
                {
                    _miniGameZoneRect.anchorMin = new Vector2(Mathf.Clamp01(barCenter - barHalf), 0f);
                    _miniGameZoneRect.anchorMax = new Vector2(Mathf.Clamp01(barCenter + barHalf), 1f);
                    _miniGameZoneRect.offsetMin = Vector2.zero;
                    _miniGameZoneRect.offsetMax = Vector2.zero;
                }
                if (_miniGameZoneImage != null)
                {
                    _miniGameZoneImage.color = inZone
                        ? new Color(0.28f, 0.88f, 0.42f, 0.85f)
                        : new Color(0.95f, 0.45f, 0.14f, 0.62f);
                }
                if (_miniGameFishIconRect != null)
                {
                    _miniGameFishIconRect.anchorMin = new Vector2(fishPos, 0.5f);
                    _miniGameFishIconRect.anchorMax = new Vector2(fishPos, 0.5f);
                    _miniGameFishIconRect.anchoredPosition = Vector2.zero;
                }

                _catchProgressFill.fillAmount = progress;
                _catchProgressFill.color = inZone ? ZaoPalette.QuotaGreen : ZaoPalette.ZaoOrange;

                string fishName = string.IsNullOrEmpty(_localRod.HookedFishDisplayName) ? "Улов" : _localRod.HookedFishDisplayName;
                _reelHeaderText.text = $"{fishName}  •  ПОИМКА: {Mathf.RoundToInt(progress * 100f)}%";

                if (superYank)
                {
                    _reelHintText.color = ZaoPalette.WarningYellow;
                    _reelHintText.text = ">>> ЖМИ [ПКМ] — СУПЕР-РЫВОК (+24%)!! <<<";
                }
                else
                {
                    _reelHintText.color = inZone ? ZaoPalette.QuotaGreen : ZaoPalette.PaperWhite;
                    _reelHintText.text = inZone
                        ? "ОТЛИЧНО! ДЕРЖИ РЫБУ В ЗЕЛЁНОЙ ЗОНЕ ([ЛКМ] вправо / отпусти влево)"
                        : "ЛОВИ РЫБУ ЗЕЛЁНОЙ ЗОНОЙ! Держи [ЛКМ] — вправо, отпусти — влево";
                }
            }

            bool repkaActive = isReeling && _localRepka != null && _localRepka.IsChainActive;
            if (repkaActive)
            {
                if (!_repkaGroup.gameObject.activeSelf) _repkaGroup.gameObject.SetActive(true);
                _repkaText.text = $"РЕПКА! Бригада тянет ({_localRepka.TotalParticipants} чел.)  •  Тяга x{_localRepka.ReelSpeedMultiplier:F2}";
            }
            _repkaGroup.alpha = Mathf.MoveTowards(_repkaGroup.alpha, repkaActive ? 1f : 0f, dt * 10f);
            if (!repkaActive && _repkaGroup.alpha <= 0.01f && _repkaGroup.gameObject.activeSelf)
            {
                _repkaGroup.gameObject.SetActive(false);
            }
        }

        private void UpdateEventFeed(float dt)
        {
            for (int i = 0; i < _eventSlots.Length; i++)
            {
                EventFeedSlot slot = _eventSlots[i];
                if (!slot.active)
                {
                    if (slot.root.gameObject.activeSelf)
                    {
                        slot.root.gameObject.SetActive(false);
                    }
                    continue;
                }

                slot.remainingTime -= dt;
                if (slot.remainingTime <= 0f)
                {
                    slot.active = false;
                    slot.root.gameObject.SetActive(false);
                    continue;
                }

                if (!slot.root.gameObject.activeSelf)
                {
                    slot.root.gameObject.SetActive(true);
                }

                slot.slideOffset = Mathf.Lerp(slot.slideOffset, 0f, 1f - Mathf.Exp(-14f * dt));
                float yPos = -i * 38f;
                slot.root.anchoredPosition = new Vector2(slot.slideOffset, yPos);

                float alpha = slot.remainingTime < 1.2f
                    ? Mathf.Clamp01(slot.remainingTime / 1.2f)
                    : Mathf.MoveTowards(slot.group.alpha, 1f, dt * 8f);
                slot.group.alpha = alpha;
            }
        }

        private void UpdateToast(float dt)
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= dt;
                float fade = _toastTimer < 0.6f ? Mathf.Clamp01(_toastTimer / 0.6f) : Mathf.MoveTowards(_toastGroup.alpha, 1f, dt * 10f);
                _toastGroup.alpha = fade;
                _toastRect.anchoredPosition = Vector2.Lerp(_toastRect.anchoredPosition, new Vector2(0f, -86f), 1f - Mathf.Exp(-12f * dt));
                if (_toastTimer <= 0f)
                {
                    _toastRect.gameObject.SetActive(false);
                    _toastRect.anchoredPosition = new Vector2(0f, -54f);
                }
            }
        }

        private void UpdateZinaidaSubtitles(float dt)
        {
            DispatcherZinaidaController zina = DispatcherZinaidaController.Instance;
            bool hasSub = _subtitlesEnabled && zina != null && !string.IsNullOrEmpty(zina.ActiveSubtitle);
            if (hasSub)
            {
                if (!_subtitleGroup.gameObject.activeSelf) _subtitleGroup.gameObject.SetActive(true);
                _subtitleText.text = $"<color=#FF6B1A>БУДКА-1 (Зинаида):</color> {zina.ActiveSubtitle}";
            }

            _subtitleGroup.alpha = Mathf.MoveTowards(_subtitleGroup.alpha, hasSub ? 1f : 0f, dt * 8f);
            if (!hasSub && _subtitleGroup.alpha <= 0.01f && _subtitleGroup.gameObject.activeSelf)
            {
                _subtitleGroup.gameObject.SetActive(false);
            }
        }

        private void UpdateOverheadTeammates()
        {
            Camera cam = _localPlayer != null && _localPlayer.PlayerCamera != null
                ? _localPlayer.PlayerCamera
                : Camera.main;

            if (cam == null)
            {
                HideUnusedOverheads(0);
                return;
            }

            FirstPersonPlayerController[] players = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            int used = 0;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            for (int i = 0; i < players.Length; i++)
            {
                FirstPersonPlayerController p = players[i];
                if (p == null || p == _localPlayer || !p.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 worldHead = p.transform.position + Vector3.up * 2.15f;
                Vector3 toTarget = worldHead - camPos;
                float dist = toTarget.magnitude;
                if (dist > 35f || dist < 0.5f)
                {
                    continue;
                }

                float dot = Vector3.Dot(camFwd, toTarget / dist);
                bool aimedAt = dot > 0.96f;
                if (dist > 22f && !aimedAt)
                {
                    continue;
                }

                Vector3 screenPos = cam.WorldToScreenPoint(worldHead);
                if (screenPos.z <= 0.1f)
                {
                    continue;
                }

                OverheadNameplate plate = GetOrCreateOverhead(used);
                plate.root.gameObject.SetActive(true);

                // Convert screen space to canvas local space cleanly
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_overheadContainer, screenPos, null, out Vector2 localPt);
                plate.root.anchoredPosition = localPt;

                string displayName = ResolveTeammateName(p, used);
                plate.nameText.text = $"{displayName} <color=#9EA9B5>({Mathf.RoundToInt(dist)} м)</color>";

                PlayerVoiceNoiseEmitter voice = p.GetComponent<PlayerVoiceNoiseEmitter>();
                bool isSpeaking = voice != null && voice.IsSpawned && voice.CurrentLoudness.Value > 0.06f;
                plate.speakerIcon.gameObject.SetActive(isSpeaking);
                if (isSpeaking)
                {
                    plate.speakerIcon.color = voice.CurrentLoudness.Value > 0.6f ? ZaoPalette.ZaoOrange : ZaoPalette.QuotaGreen;
                }

                plate.group.alpha = aimedAt ? 1f : Mathf.Clamp01(1f - (dist - 16f) / 6f);
                used++;
            }

            HideUnusedOverheads(used);
        }

        private void HideUnusedOverheads(int startIndex)
        {
            for (int i = startIndex; i < _overheadPool.Count; i++)
            {
                if (_overheadPool[i].root.gameObject.activeSelf)
                {
                    _overheadPool[i].root.gameObject.SetActive(false);
                }
            }
        }

        private OverheadNameplate GetOrCreateOverhead(int index)
        {
            while (_overheadPool.Count <= index)
            {
                Image panel = UguiFactory.CreatePanel($"TeammateTag_{_overheadPool.Count}", _overheadContainer, new Color(0.08f, 0.10f, 0.12f, 0.80f), ZaoPalette.BorderSubtle, false);
                panel.rectTransform.sizeDelta = new Vector2(180f, 30f);
                CanvasGroup cg = panel.gameObject.AddComponent<CanvasGroup>();
                cg.blocksRaycasts = false;
                cg.interactable = false;

                RectTransform iconRt = UguiFactory.CreateRect("SpeakerIcon", panel.transform);
                UguiFactory.SetAnchors(iconRt, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(18f, 18f));
                Image spk = iconRt.gameObject.AddComponent<Image>();
                spk.sprite = UguiFactory.GetSpeakerIcon();
                spk.color = ZaoPalette.QuotaGreen;
                spk.raycastTarget = false;
                spk.gameObject.SetActive(false);

                Text txt = UguiFactory.CreateText("Name", panel.transform, "Рыбак", 14, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
                UguiFactory.Stretch(txt.rectTransform, 26f, 2f, 8f, 2f);

                _overheadPool.Add(new OverheadNameplate
                {
                    root = panel.rectTransform,
                    group = cg,
                    nameText = txt,
                    speakerIcon = spk
                });
            }

            return _overheadPool[index];
        }

        private static string ResolveTeammateName(FirstPersonPlayerController player, int fallbackIdx)
        {
            if (player.IsSpawned && PlayerNetworkRegistry.Instance != null &&
                PlayerNetworkRegistry.Instance.TryGetEntry(player.OwnerClientId, out PlayerRosterEntry entry))
            {
                string n = entry.PlayerName.ToString();
                if (!string.IsNullOrWhiteSpace(n)) return n;
                return PlayerNetworkRegistry.GetCharacterDisplayName(entry.CharacterIndex);
            }

            return $"Друг #{fallbackIdx + 1}";
        }

        #endregion

        #region uGUI Hierarchy Builder

        private void BuildHudHierarchy()
        {
            _hudCanvas = UguiFactory.CreateAdaptiveCanvas("ZAO_GameHudCanvas", transform, 15, out _hudScaler);
            _hudRootRect = _hudCanvas.GetComponent<RectTransform>();
            _hudRootGroup = _hudCanvas.gameObject.AddComponent<CanvasGroup>();
            _hudRootGroup.blocksRaycasts = false;
            _hudRootGroup.interactable = false;

            // Overhead nameplates container (behind HUD widgets)
            _overheadContainer = UguiFactory.CreateRect("OverheadTeammates", _hudRootRect);
            UguiFactory.Stretch(_overheadContainer);

            BuildCrosshairAndPrompt();
            BuildVitalsPanel();
            BuildHotbar();
            BuildShiftQuotaPanel();
            BuildFishingGauge();
            BuildEventFeed();
            BuildToastBanner();
            BuildSubtitleBanner();
        }

        private void BuildCrosshairAndPrompt()
        {
            RectTransform ringRt = UguiFactory.CreateRect("CrosshairRing", _hudRootRect);
            UguiFactory.SetAnchors(ringRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22f, 22f));
            _crosshairRing = ringRt.gameObject.AddComponent<Image>();
            _crosshairRing.sprite = UguiFactory.GetCircleSprite();
            _crosshairRing.color = new Color(ZaoPalette.ZaoOrange.r, ZaoPalette.ZaoOrange.g, ZaoPalette.ZaoOrange.b, 0f);
            _crosshairRing.raycastTarget = false;

            RectTransform dotRt = UguiFactory.CreateRect("CrosshairDot", _hudRootRect);
            UguiFactory.SetAnchors(dotRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(7f, 7f));
            _crosshairDot = dotRt.gameObject.AddComponent<Image>();
            _crosshairDot.sprite = UguiFactory.GetCircleSprite();
            _crosshairDot.color = ZaoPalette.PaperWhite;
            _crosshairDot.raycastTarget = false;

            Image promptBg = UguiFactory.CreatePanel("InteractPrompt", _hudRootRect, new Color(0.06f, 0.08f, 0.11f, 0.78f), new Color(1f, 0.42f, 0.10f, 0.45f), false);
            UguiFactory.SetAnchors(promptBg.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 102f), new Vector2(440f, 34f));
            UguiFactory.CreateAccentStripe(promptBg.transform, ZaoPalette.ZaoOrange, 3f, atTop: false);

            _promptGroup = promptBg.gameObject.AddComponent<CanvasGroup>();
            _promptGroup.alpha = 0f;
            _promptText = UguiFactory.CreateText("PromptText", promptBg.transform, "", 15, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.Stretch(_promptText.rectTransform, 12f, 3f, 12f, 3f);
            promptBg.gameObject.SetActive(false);
        }

        private void BuildVitalsPanel()
        {
            Image panel = UguiFactory.CreatePanel("VitalsPanel", _hudRootRect, new Color(0.06f, 0.08f, 0.11f, 0.72f), ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(panel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(22f, 20f), new Vector2(260f, 94f));
            UguiFactory.CreateAccentStripe(panel.transform, ZaoPalette.ZaoOrange, 3f, atTop: true);
            _vitalsGroup = panel.gameObject.AddComponent<CanvasGroup>();
            _vitalsGroup.alpha = 0.15f;

            // HP
            _hpText = UguiFactory.CreateText("HpText", panel.transform, "ЗДОРОВЬЕ  100", 14, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_hpText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(-28f, 20f));

            _hpFill = UguiFactory.CreateFilledBar("HpBar", panel.transform, ZaoPalette.DangerRed, out Image hpTrack);
            UguiFactory.SetAnchors(hpTrack.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -32f), new Vector2(-28f, 13f));

            // Stamina
            _staminaText = UguiFactory.CreateText("StaminaText", panel.transform, "СТАМИНА  100%", 14, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_staminaText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(14f, -50f), new Vector2(-28f, 20f));

            _staminaFill = UguiFactory.CreateFilledBar("StaminaBar", panel.transform, ZaoPalette.CyanAccent, out Image stamTrack);
            UguiFactory.SetAnchors(stamTrack.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -72f), new Vector2(-28f, 11f));

            // Mic indicator row
            RectTransform micRt = UguiFactory.CreateRect("MicIcon", panel.transform);
            UguiFactory.SetAnchors(micRt, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(14f, 6f), new Vector2(16f, 16f));
            _micIcon = micRt.gameObject.AddComponent<Image>();
            _micIcon.sprite = UguiFactory.GetMicIcon();
            _micIcon.color = ZaoPalette.MutedText;
            _micIcon.raycastTarget = false;

            _micFill = UguiFactory.CreateFilledBar("MicBar", panel.transform, ZaoPalette.QuotaGreen, out Image micTrack);
            UguiFactory.SetAnchors(micTrack.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(36f, 10f), new Vector2(-50f, 8f));
            _micFill.fillAmount = 0f;
        }

        private void BuildHotbar()
        {
            RectTransform bar = UguiFactory.CreateRect("Hotbar", _hudRootRect);
            UguiFactory.SetAnchors(bar, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(440f, 70f));

            _slotBg = new Image[SlotTitles.Length];
            _slotBorderAccent = new Image[SlotTitles.Length];
            _slotRects = new RectTransform[SlotTitles.Length];

            const float slotW = 100f;
            const float gap = 10f;
            float totalW = SlotTitles.Length * slotW + (SlotTitles.Length - 1) * gap;
            float startX = -totalW * 0.5f + slotW * 0.5f;

            for (int i = 0; i < SlotTitles.Length; i++)
            {
                Image slotPanel = UguiFactory.CreatePanel($"HotbarSlot_{i + 1}", bar, new Color(0.06f, 0.08f, 0.11f, 0.76f), ZaoPalette.BorderSubtle, false);
                UguiFactory.SetAnchors(slotPanel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(startX + i * (slotW + gap), 0f), new Vector2(slotW, 66f));

                Image topAccent = UguiFactory.CreateAccentStripe(slotPanel.transform, ZaoPalette.BorderSubtle, 4f, atTop: true);

                // Key number badge
                Text keyBadge = UguiFactory.CreateText("KeyNum", slotPanel.transform, $"[{i + 1}]", 13, TextAnchor.UpperLeft, ZaoPalette.WarningYellow, FontStyle.Bold);
                UguiFactory.SetAnchors(keyBadge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -8f), new Vector2(36f, 20f));

                // Procedural 64x64 Icon
                RectTransform iconRt = UguiFactory.CreateRect("Icon", slotPanel.transform);
                UguiFactory.SetAnchors(iconRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(40f, 40f));
                Image iconImg = iconRt.gameObject.AddComponent<Image>();
                iconImg.sprite = UguiFactory.GetHotbarIcon(i);
                iconImg.raycastTarget = false;

                // Title
                Text title = UguiFactory.CreateText("Title", slotPanel.transform, SlotTitles[i], 14, TextAnchor.LowerCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
                UguiFactory.SetAnchors(title.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(-8f, 22f));

                _slotBg[i] = slotPanel;
                _slotBorderAccent[i] = topAccent;
                _slotRects[i] = slotPanel.rectTransform;
            }
        }

        private void BuildShiftQuotaPanel()
        {
            Image panel = UguiFactory.CreatePanel("ShiftQuotaPanel", _hudRootRect, ZaoPalette.PanelDark, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(panel.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -20f), new Vector2(340f, 126f));
            UguiFactory.CreateAccentStripe(panel.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);

            _shiftHeaderText = UguiFactory.CreateText("ShiftHeader", panel.transform, "СМЕНА 1  •  ДЕНЬ", 16, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_shiftHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(14f, -12f), new Vector2(-28f, 24f));

            _shiftClockText = UguiFactory.CreateText("ShiftClock", panel.transform, "08:00", 16, TextAnchor.MiddleRight, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.SetAnchors(_shiftClockText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-14f, -12f), new Vector2(-28f, 24f));

            _quotaValueText = UguiFactory.CreateText("QuotaValue", panel.transform, "Улов: 0 / 250 ₽", 20, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_quotaValueText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(14f, -42f), new Vector2(-28f, 28f));

            _quotaFill = UguiFactory.CreateFilledBar("QuotaBar", panel.transform, ZaoPalette.ZaoOrange, out Image quotaTrack);
            UguiFactory.SetAnchors(quotaTrack.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -74f), new Vector2(-28f, 16f));
            _quotaFill.fillAmount = 0f;

            _budgetText = UguiFactory.CreateText("BudgetText", panel.transform, "Касса бригады: 0 ₽", 14, TextAnchor.MiddleLeft, ZaoPalette.MutedText);
            UguiFactory.SetAnchors(_budgetText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(14f, 10f), new Vector2(-28f, 22f));
        }

        private void BuildFishingGauge()
        {
            // Cast / Throw power bar
            Image castPanel = UguiFactory.CreatePanel("CastPowerPanel", _hudRootRect, ZaoPalette.PanelDark, ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(castPanel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -108f), new Vector2(360f, 52f));
            _castPanelGroup = castPanel.gameObject.AddComponent<CanvasGroup>();
            _castPanelGroup.alpha = 0f;
            _castLabel = UguiFactory.CreateText("CastLabel", castPanel.transform, "СИЛА ЗАБРОСА: 0%", 15, TextAnchor.UpperCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_castLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(-16f, 22f));
            _castFill = UguiFactory.CreateFilledBar("CastFill", castPanel.transform, ZaoPalette.CyanAccent, out Image castTrack);
            UguiFactory.SetAnchors(castTrack.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(-24f, 14f));
            castPanel.gameObject.SetActive(false);

            // Bite Alert Banner
            Image bitePanel = UguiFactory.CreatePanel("BiteAlertBanner", _hudRootRect, new Color(0.80f, 0.16f, 0.10f, 0.94f), ZaoPalette.WarningYellow, false);
            _biteBannerRect = bitePanel.rectTransform;
            UguiFactory.SetAnchors(_biteBannerRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 96f), new Vector2(460f, 56f));
            _biteBannerGroup = bitePanel.gameObject.AddComponent<CanvasGroup>();
            _biteBannerGroup.alpha = 0f;
            Text biteTxt = UguiFactory.CreateText("BiteText", bitePanel.transform, "!!! КЛЮЁТ! ЖМИ [ЛКМ] — ПОДСЕКАЙ !!!", 22, TextAnchor.MiddleCenter, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.Stretch(biteTxt.rectTransform, 10f, 4f, 10f, 4f);
            bitePanel.gameObject.SetActive(false);

            // Chaotic Stardew/Webfishing Catch-Zone River Bar + Catch Progress
            Image reelPanel = UguiFactory.CreatePanel("ReelingPanel", _hudRootRect, new Color(0.06f, 0.08f, 0.11f, 0.86f), ZaoPalette.ZaoOrange, false);
            UguiFactory.SetAnchors(reelPanel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 114f), new Vector2(600f, 126f));
            UguiFactory.CreateAccentStripe(reelPanel.transform, ZaoPalette.WarningYellow, 3f, atTop: true);
            _reelPanelGroup = reelPanel.gameObject.AddComponent<CanvasGroup>();
            _reelPanelGroup.alpha = 0f;

            _reelHeaderText = UguiFactory.CreateText("ReelHeader", reelPanel.transform, "Улов • ПОИМКА: 28%", 18, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_reelHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(-24f, 24f));

            // River Track
            Image riverTrack = UguiFactory.CreatePanel("RiverTrack", reelPanel.transform, new Color(0.08f, 0.22f, 0.28f, 0.95f), ZaoPalette.CyanAccent, false);
            _miniGameTrackRect = riverTrack.rectTransform;
            UguiFactory.SetAnchors(_miniGameTrackRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -38f), new Vector2(-28f, 34f));

            // Movable Green Catch Zone inside River Track
            GameObject zoneObj = new GameObject("CatchZoneBar");
            zoneObj.transform.SetParent(_miniGameTrackRect, false);
            _miniGameZoneRect = zoneObj.AddComponent<RectTransform>();
            _miniGameZoneRect.anchorMin = new Vector2(0.35f, 0f);
            _miniGameZoneRect.anchorMax = new Vector2(0.65f, 1f);
            _miniGameZoneRect.offsetMin = Vector2.zero;
            _miniGameZoneRect.offsetMax = Vector2.zero;
            _miniGameZoneImage = zoneObj.AddComponent<Image>();
            _miniGameZoneImage.color = new Color(0.28f, 0.88f, 0.42f, 0.85f);
            _miniGameZoneImage.raycastTarget = false;

            // Darting Fish Marker inside River Track
            Image fishMarker = UguiFactory.CreatePanel("FishMarker", _miniGameTrackRect, ZaoPalette.WarningYellow, ZaoPalette.PanelDarker, false);
            _miniGameFishIconRect = fishMarker.rectTransform;
            _miniGameFishIconRect.anchorMin = new Vector2(0.5f, 0.5f);
            _miniGameFishIconRect.anchorMax = new Vector2(0.5f, 0.5f);
            _miniGameFishIconRect.sizeDelta = new Vector2(36f, 26f);
            Text fishGlyph = UguiFactory.CreateText("FishGlyph", fishMarker.transform, "><>", 13, TextAnchor.MiddleCenter, ZaoPalette.PanelDarker, FontStyle.Bold, false);
            UguiFactory.Stretch(fishGlyph.rectTransform);

            _tensionFill = UguiFactory.CreateFilledBar("TensionBarHidden", reelPanel.transform, ZaoPalette.QuotaGreen, out Image tensionTrack);
            tensionTrack.gameObject.SetActive(false);

            _catchProgressFill = UguiFactory.CreateFilledBar("CatchProgressBar", reelPanel.transform, ZaoPalette.QuotaGreen, out Image catchTrack);
            UguiFactory.SetAnchors(catchTrack.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(-28f, 14f));

            _reelHintText = UguiFactory.CreateText("ReelHint", reelPanel.transform, "ЛОВИ РЫБУ ЗЕЛЁНОЙ ЗОНОЙ!", 14, TextAnchor.MiddleCenter, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.SetAnchors(_reelHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(-24f, 22f));
            reelPanel.gameObject.SetActive(false);

            // Co-op Repka Banner (above Reeling panel)
            Image repkaPanel = UguiFactory.CreatePanel("RepkaBanner", _hudRootRect, new Color(0.88f, 0.34f, 0.08f, 0.94f), ZaoPalette.WarningYellow, false);
            UguiFactory.SetAnchors(repkaPanel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 232f), new Vector2(460f, 38f));
            _repkaGroup = repkaPanel.gameObject.AddComponent<CanvasGroup>();
            _repkaGroup.alpha = 0f;
            _repkaText = UguiFactory.CreateText("RepkaText", repkaPanel.transform, "РЕПКА!", 17, TextAnchor.MiddleCenter, ZaoPalette.PanelDarker, FontStyle.Bold, false);
            UguiFactory.Stretch(_repkaText.rectTransform, 10f, 2f, 10f, 2f);
            repkaPanel.gameObject.SetActive(false);
        }

        private void BuildEventFeed()
        {
            RectTransform feedRoot = UguiFactory.CreateRect("EventFeed", _hudRootRect);
            UguiFactory.SetAnchors(feedRoot, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(460f, 210f));

            for (int i = 0; i < _eventSlots.Length; i++)
            {
                Image bg = UguiFactory.CreatePanel($"EventLine_{i}", feedRoot, new Color(0.08f, 0.10f, 0.13f, 0.84f), null, false);
                UguiFactory.SetAnchors(bg.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -i * 38f), new Vector2(0f, 34f));
                Image accent = UguiFactory.CreateAccentStripe(bg.transform, ZaoPalette.ZaoOrange, 4f, atTop: false);
                CanvasGroup cg = bg.gameObject.AddComponent<CanvasGroup>();
                cg.alpha = 0f;
                Text txt = UguiFactory.CreateText("Text", bg.transform, "", 15, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite);
                UguiFactory.Stretch(txt.rectTransform, 14f, 2f, 10f, 2f);
                bg.gameObject.SetActive(false);

                _eventSlots[i] = new EventFeedSlot
                {
                    root = bg.rectTransform,
                    group = cg,
                    accentBar = accent,
                    label = txt,
                    active = false
                };
            }
        }

        private void BuildToastBanner()
        {
            Image panel = UguiFactory.CreatePanel("ToastBanner", _hudRootRect, ZaoPalette.PanelDarker, ZaoPalette.ZaoOrange, false);
            _toastRect = panel.rectTransform;
            UguiFactory.SetAnchors(_toastRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -54f), new Vector2(540f, 72f));
            UguiFactory.CreateAccentStripe(panel.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);
            _toastGroup = panel.gameObject.AddComponent<CanvasGroup>();
            _toastGroup.alpha = 0f;

            _toastTitleText = UguiFactory.CreateText("ToastTitle", panel.transform, "", 20, TextAnchor.MiddleCenter, ZaoPalette.ZaoOrange, FontStyle.Bold);
            UguiFactory.SetAnchors(_toastTitleText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -2f), new Vector2(-24f, 0f));

            _toastSubtitleText = UguiFactory.CreateText("ToastSubtitle", panel.transform, "", 16, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite);
            UguiFactory.SetAnchors(_toastSubtitleText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 2f), new Vector2(-24f, 0f));

            panel.gameObject.SetActive(false);
        }

        private void BuildSubtitleBanner()
        {
            Image panel = UguiFactory.CreatePanel("ZinaidaSubtitles", _hudRootRect, new Color(0.06f, 0.08f, 0.10f, 0.88f), ZaoPalette.BorderSubtle, false);
            UguiFactory.SetAnchors(panel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 276f), new Vector2(780f, 54f));
            UguiFactory.CreateAccentStripe(panel.transform, ZaoPalette.ZaoOrange, 4f, atTop: false);
            _subtitleGroup = panel.gameObject.AddComponent<CanvasGroup>();
            _subtitleGroup.alpha = 0f;

            _subtitleText = UguiFactory.CreateText("SubtitleText", panel.transform, "", 18, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite);
            UguiFactory.Stretch(_subtitleText.rectTransform, 18f, 4f, 14f, 4f);
            panel.gameObject.SetActive(false);
        }

        #endregion
    }
}

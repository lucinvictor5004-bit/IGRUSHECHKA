using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// In-game HUD displaying:
    /// - Shift quota (Collected / Quota rubles), budget, timer & Day/Dusk/Night phase
    /// - Fishing line tension bar (green -> yellow -> red) + Repka chain counter
    /// - Context interaction prompt [E]
    /// - Zinaida Pavlovna («БУДКА-1») radio subtitles
    /// - Microphone loudness indicator, HP, Stamina, and 1-4 inventory slots
    /// </summary>
    public class GameHudUI : MonoBehaviour
    {
        private static readonly string[] SlotLabels =
        {
            "[1] Удочка",
            "[2] Фонарь",
            "[3] Расходник/Дефиб",
            "[4] Руки"
        };

        private FirstPersonPlayerController _localPlayer;
        private PlayerHealthAndRagdoll _localHealth;
        private FishingRodController _localRod;
        private RepkaChainHelper _localRepka;
        private MainMenuAndLobbyUI _lobbyUi;
        private ShopAndEncyclopediaUI _shopUi;
        private SettingsMenuUI _settingsUi;

        private void Awake()
        {
            _lobbyUi = FindFirstObjectByType<MainMenuAndLobbyUI>();
            _shopUi = FindFirstObjectByType<ShopAndEncyclopediaUI>();
            _settingsUi = FindFirstObjectByType<SettingsMenuUI>();
        }

        private void Update()
        {
            if (_localPlayer == null)
            {
                TryResolveLocalPlayer();
            }
        }

        private void TryResolveLocalPlayer()
        {
            if (NetworkManager.Singleton == null ||
                NetworkManager.Singleton.LocalClient == null ||
                NetworkManager.Singleton.LocalClient.PlayerObject == null)
            {
                return;
            }

            GameObject playerObj = NetworkManager.Singleton.LocalClient.PlayerObject.gameObject;
            _localPlayer = playerObj.GetComponent<FirstPersonPlayerController>();
            _localHealth = playerObj.GetComponent<PlayerHealthAndRagdoll>();
            _localRod = playerObj.GetComponent<FishingRodController>();
            _localRepka = playerObj.GetComponent<RepkaChainHelper>();
        }

        private void OnGUI()
        {
            if (_lobbyUi != null && _lobbyUi.IsMenuVisible) return;
            if (_shopUi != null && _shopUi.IsOpen) return;
            if (_settingsUi != null && _settingsUi.IsOpen) return;

            DrawTopQuotaAndTimer();
            DrawCrosshairAndPrompt();
            DrawFishingTensionAndRepka();
            DrawZinaidaSubtitles();
            DrawBottomVitalsAndSlots();
        }

        private void DrawTopQuotaAndTimer()
        {
            ShiftCycleManager shift = ShiftCycleManager.Instance;
            if (shift == null || !shift.IsSpawned)
            {
                return;
            }

            Rect box = new Rect(16f, 14f, 320f, 84f);
            GUI.Box(box, "");
            GUILayout.BeginArea(new Rect(box.x + 10f, box.y + 6f, box.width - 20f, box.height - 12f));

            int mins = Mathf.FloorToInt(shift.RemainingShiftSeconds / 60f);
            int secs = Mathf.FloorToInt(shift.RemainingShiftSeconds % 60f);
            string phaseName = shift.CurrentDayPhase switch
            {
                Core.ShiftPhase.Day => "ДЕНЬ",
                Core.ShiftPhase.Dusk => "СУМЕРКИ",
                _ => "НОЧЬ / АВРАЛ"
            };

            GUILayout.Label($"СМЕНА {shift.CurrentShiftNumber.Value} | {phaseName} | {mins:00}:{secs:00}");
            GUILayout.Label($"КВОТА: {shift.CollectedShiftRubles.Value} / {shift.CurrentQuotaRubles.Value} ₽");
            GUILayout.Label($"Касса бригады: {shift.BrigadeBudgetRubles.Value} ₽");
            GUILayout.EndArea();
        }

        private void DrawCrosshairAndPrompt()
        {
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            GUI.DrawTexture(new Rect(cx - 2f, cy - 2f, 4f, 4f), Texture2D.whiteTexture);

            if (_localPlayer != null && !string.IsNullOrEmpty(_localPlayer.CurrentPromptText))
            {
                Rect promptRect = new Rect(cx - 240f, cy + 26f, 480f, 34f);
                GUI.Box(promptRect, _localPlayer.CurrentPromptText);
            }
        }

        private void DrawFishingTensionAndRepka()
        {
            if (_localRod == null || !_localRod.IsSpawned)
            {
                return;
            }

            FishingPhase phase = _localRod.Phase.Value;
            if (phase == FishingPhase.Idle)
            {
                return;
            }

            float w = 340f;
            float x = (Screen.width - w) * 0.5f;
            float y = Screen.height - 165f;

            if (phase == FishingPhase.BiteWindow)
            {
                GUI.Box(new Rect(x, y - 10f, w, 36f), "!!! КЛЮЁТ! ЖМИ [ЛКМ] — ПОДСЕКАЙ !!!");
                return;
            }

            if (phase == FishingPhase.Reeling)
            {
                float t = _localRod.TensionNormalized;
                GUI.Box(new Rect(x, y, w, 58f), "");
                GUI.Label(new Rect(x + 10f, y + 4f, w - 20f, 22f),
                    $"Натяжение: {Mathf.RoundToInt(t * 100f)}% | Дистанция: {_localRod.FishDistance.Value:F1} м");

                Rect barBg = new Rect(x + 10f, y + 28f, w - 20f, 18f);
                GUI.Box(barBg, "");

                Color prev = GUI.color;
                GUI.color = t < 0.55f ? Color.green : (t < 0.85f ? Color.yellow : Color.red);
                GUI.DrawTexture(new Rect(barBg.x + 2f, barBg.y + 2f, (barBg.width - 4f) * t, barBg.height - 4f), Texture2D.whiteTexture);
                GUI.color = prev;

                if (_localRepka != null && _localRepka.IsChainActive)
                {
                    GUI.Box(new Rect(x, y - 36f, w, 30f),
                        $"РЕПКА-ЦЕПЬ АКТИВНА: {_localRepka.TotalParticipants} чел. (Тяга x{_localRepka.ReelSpeedMultiplier:F2})");
                }
            }
        }

        private void DrawZinaidaSubtitles()
        {
            DispatcherZinaidaController zina = DispatcherZinaidaController.Instance;
            if (zina == null || string.IsNullOrEmpty(zina.ActiveSubtitle))
            {
                return;
            }

            float w = Mathf.Min(760f, Screen.width - 80f);
            Rect subRect = new Rect((Screen.width - w) * 0.5f, 108f, w, 46f);
            GUI.Box(subRect, zina.ActiveSubtitle);
        }

        private void DrawBottomVitalsAndSlots()
        {
            // Bottom-left: HP, Stamina, Mic Loudness
            Rect vitalsRect = new Rect(16f, Screen.height - 104f, 260f, 88f);
            GUI.Box(vitalsRect, "");
            GUILayout.BeginArea(new Rect(vitalsRect.x + 10f, vitalsRect.y + 6f, vitalsRect.width - 20f, vitalsRect.height - 12f));

            float hp = _localHealth != null ? _localHealth.CurrentHp.Value : 100f;
            float stam = _localPlayer != null ? _localPlayer.StaminaNormalized * 100f : 100f;
            float mic = VivoxProximityVoiceManager.Instance != null
                ? VivoxProximityVoiceManager.Instance.CurrentVoiceLoudness * 100f
                : 0f;

            GUILayout.Label($"HP: {hp:F0} / 100   |   Стамина: {stam:F0}%");
            GUILayout.Label($"Микрофон (шум ИИ): {mic:F0}%");
            GUILayout.Label("[B] Энциклопедия   |   [ESC] Меню");
            GUILayout.EndArea();

            // Bottom-center: Inventory Slots 1-4
            int activeSlot = _localPlayer != null ? _localPlayer.ActiveSlotIndex.Value : 0;
            float slotsW = 540f;
            Rect slotsRect = new Rect((Screen.width - slotsW) * 0.5f, Screen.height - 54f, slotsW, 40f);
            GUILayout.BeginArea(slotsRect);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < SlotLabels.Length; i++)
            {
                Color prev = GUI.color;
                if (i == activeSlot)
                {
                    GUI.color = Color.yellow;
                }
                GUILayout.Box(SlotLabels[i], GUILayout.Height(34f));
                GUI.color = prev;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}

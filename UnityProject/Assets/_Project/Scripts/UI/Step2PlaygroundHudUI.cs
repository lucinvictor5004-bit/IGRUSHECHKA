using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Clean pure-uGUI diagnostic HUD for Step 2 FPS & Fishing Test Scene (ZERO OnGUI calls!).
    /// Displays:
    /// - Dynamic center crosshair dot (highlights amber when aiming at IInteractable)
    /// - [E] interaction prompt banner
    /// - Cast charge / Throw charge progress bar
    /// - Fishing Bite alert ([ЛКМ] ПОДСЕЧЬ!) + Tension gauge + Fight hint + Catch/Snap toast
    /// - Stamina & HP bars + Inventory slot strip [1-4]
    /// - Live FPS counter and FPS controller telemetry (Speed, Grounded, Crouch, FOV, Headbob)
    /// </summary>
    public class Step2PlaygroundHudUI : MonoBehaviour
    {
        private static readonly string[] SlotNames =
        {
            "[1] Удочка",
            "[2] Фонарь",
            "[3] Дефиб",
            "[4] Руки"
        };

        [Header("Crosshair & Prompt")]
        [SerializeField] private Image crosshairDot;
        [SerializeField] private GameObject promptPanel;
        [SerializeField] private Text promptText;

        [Header("Charge Bar (Cast / Throw)")]
        [SerializeField] private GameObject chargePanel;
        [SerializeField] private Text chargeLabel;
        [SerializeField] private Image chargeFill;

        [Header("Fishing Bite & Tension")]
        [SerializeField] private GameObject biteAlertPanel;
        [SerializeField] private Text biteAlertText;
        [SerializeField] private GameObject tensionPanel;
        [SerializeField] private Text tensionLabel;
        [SerializeField] private Image tensionFill;

        [Header("Event Toast")]
        [SerializeField] private GameObject toastPanel;
        [SerializeField] private Text toastText;

        [Header("Vitals & Hotbar")]
        [SerializeField] private Image hpFill;
        [SerializeField] private Text hpLabel;
        [SerializeField] private Image staminaFill;
        [SerializeField] private Text staminaLabel;
        [SerializeField] private Image[] slotBackgrounds;

        [Header("FPS & Telemetry")]
        [SerializeField] private Text fpsTelemetryText;

        private FirstPersonPlayerController _player;
        private PlayerHealthAndRagdoll _health;
        private PlayerCarryController _carry;
        private FishingRodController _rod;

        private float _fpsAccum;
        private int _fpsFrames;
        private float _displayedFps = 60f;
        private float _toastTimer;
        private bool _rodEventsBound;

        private void Awake()
        {
            if (crosshairDot == null)
            {
                BuildRuntimeUguiHierarchy();
            }
            else
            {
                EnsureFilledBarSprite(chargeFill);
                EnsureFilledBarSprite(tensionFill);
                EnsureFilledBarSprite(hpFill);
                EnsureFilledBarSprite(staminaFill);
            }
        }

        private static void EnsureFilledBarSprite(Image img)
        {
            if (img != null && img.sprite == null)
            {
                img.sprite = GetWhiteSprite();
            }
        }

        private void OnDestroy()
        {
            UnbindRodEvents();
        }

        private void Update()
        {
            if (_player == null)
            {
                TryResolveLocalPlayer();
            }

            UpdateFpsCounter();
            UpdateToastTimer();
            UpdateCrosshairAndPrompt();
            UpdateChargeBar();
            UpdateFishingUi();
            UpdateVitalsAndHotbar();
            UpdateTelemetryText();
        }

        public void ShowToast(string message, float durationSeconds = 2.6f)
        {
            if (toastPanel != null)
            {
                toastPanel.SetActive(true);
            }

            if (toastText != null)
            {
                toastText.text = message;
            }

            _toastTimer = durationSeconds;
        }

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

            UnbindRodEvents();
            _player = candidate;
            _health = candidate.GetComponent<PlayerHealthAndRagdoll>();
            _carry = candidate.GetComponent<PlayerCarryController>();
            _rod = candidate.GetComponent<FishingRodController>();
            BindRodEvents();
        }

        private void BindRodEvents()
        {
            if (_rod == null || _rodEventsBound)
            {
                return;
            }

            _rod.OnFishCaught += HandleFishCaught;
            _rod.OnLineSnapped += HandleLineSnapped;
            _rod.OnFishEscaped += HandleFishEscaped;
            _rodEventsBound = true;
        }

        private void UnbindRodEvents()
        {
            if (_rod != null && _rodEventsBound)
            {
                _rod.OnFishCaught -= HandleFishCaught;
                _rod.OnLineSnapped -= HandleLineSnapped;
                _rod.OnFishEscaped -= HandleFishEscaped;
            }
            _rodEventsBound = false;
        }

        private void HandleFishCaught(ushort fishId, float weightKg)
        {
            ShowToast($"УЛОВ ПОЙМАН! Вес: {weightKg:F1} кг — подбери на [E]!", 3.2f);
        }

        private void HandleLineSnapped()
        {
            ShowToast("ЛЕСКА ЛОПНУЛА! Слишком сильное натяжение!", 2.5f);
        }

        private void HandleFishEscaped()
        {
            ShowToast("Рыба сорвалась...", 2.0f);
        }

        private void UpdateFpsCounter()
        {
            _fpsAccum += Time.unscaledDeltaTime;
            _fpsFrames++;
            if (_fpsAccum >= 0.35f)
            {
                _displayedFps = _fpsFrames / _fpsAccum;
                _fpsAccum = 0f;
                _fpsFrames = 0;
            }
        }

        private void UpdateToastTimer()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f && toastPanel != null)
                {
                    toastPanel.SetActive(false);
                }
            }
        }

        private void UpdateCrosshairAndPrompt()
        {
            string prompt = _player != null ? _player.CurrentPromptText : string.Empty;
            if (string.IsNullOrEmpty(prompt) && _carry != null && _carry.IsCarrying)
            {
                prompt = $"Несёшь: {_carry.CurrentlyCarriedItem.ItemDisplayName} | [G] Бросить / Положить | [ПКМ] Зарядить бросок";
            }

            bool hasInteractTarget = _player != null && _player.CurrentInteractable != null;
            if (crosshairDot != null)
            {
                crosshairDot.color = hasInteractTarget
                    ? new Color(1.0f, 0.85f, 0.25f, 0.98f)
                    : new Color(1.0f, 1.0f, 1.0f, 0.82f);
                float scale = hasInteractTarget ? 1.55f : 1.0f;
                crosshairDot.rectTransform.localScale = Vector3.one * scale;
            }

            bool showPrompt = !string.IsNullOrEmpty(prompt);
            if (promptPanel != null && promptPanel.activeSelf != showPrompt)
            {
                promptPanel.SetActive(showPrompt);
            }

            if (showPrompt && promptText != null)
            {
                promptText.text = prompt;
            }
        }

        private void UpdateChargeBar()
        {
            float castCharge = _rod != null ? _rod.CastChargeNormalized : 0f;
            float throwCharge = _carry != null ? _carry.ThrowChargeNormalized : 0f;
            bool showCast = castCharge > 0.001f;
            bool showThrow = !showCast && throwCharge > 0.001f;
            bool visible = showCast || showThrow;

            if (chargePanel != null && chargePanel.activeSelf != visible)
            {
                chargePanel.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            float value = showCast ? castCharge : throwCharge;
            if (chargeFill != null)
            {
                chargeFill.fillAmount = value;
                chargeFill.color = showCast
                    ? Color.Lerp(new Color(0.25f, 0.85f, 0.95f), new Color(1.0f, 0.82f, 0.20f), value)
                    : Color.Lerp(new Color(0.95f, 0.72f, 0.20f), new Color(1.0f, 0.30f, 0.15f), value);
            }

            if (chargeLabel != null)
            {
                chargeLabel.text = showCast
                    ? $"СИЛА ЗАБРОСА: {Mathf.RoundToInt(value * 100f)}%"
                    : $"СИЛА БРОСКА: {Mathf.RoundToInt(value * 100f)}%";
            }
        }

        private void UpdateFishingUi()
        {
            FishingPhase phase = _rod != null ? _rod.CurrentPhase : FishingPhase.Idle;

            bool isBite = phase == FishingPhase.BiteWindow;
            if (biteAlertPanel != null && biteAlertPanel.activeSelf != isBite)
            {
                biteAlertPanel.SetActive(isBite);
            }

            if (isBite && biteAlertText != null)
            {
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 18f) * 0.07f;
                biteAlertPanel.transform.localScale = Vector3.one * pulse;
                biteAlertText.text = "!!! КЛЮЁТ! [ЛКМ] ПОДСЕЧЬ !!!";
            }

            bool isReeling = phase == FishingPhase.Reeling;
            bool isWaiting = phase == FishingPhase.WaitingForBite || phase == FishingPhase.CastInAir;
            bool showTensionPanel = isReeling || isWaiting;

            if (tensionPanel != null && tensionPanel.activeSelf != showTensionPanel)
            {
                tensionPanel.SetActive(showTensionPanel);
            }

            if (!showTensionPanel || _rod == null)
            {
                return;
            }

            if (isWaiting)
            {
                if (tensionFill != null)
                {
                    tensionFill.fillAmount = 0.06f;
                    tensionFill.color = new Color(0.35f, 0.75f, 0.95f, 0.85f);
                }

                if (tensionLabel != null)
                {
                    tensionLabel.text = phase == FishingPhase.CastInAir
                        ? "Поплавок в полёте..."
                        : "Ждём поклёвку... (ЛКМ — вытащить)";
                }
                return;
            }

            float t = _rod.TensionNormalized;
            if (tensionFill != null)
            {
                tensionFill.fillAmount = t;
                tensionFill.color = t < 0.55f
                    ? new Color(0.24f, 0.85f, 0.36f)
                    : (t < 0.78f ? new Color(0.98f, 0.80f, 0.18f) : new Color(0.95f, 0.22f, 0.18f));
            }

            if (tensionLabel != null)
            {
                string fightHint = _rod.CurrentFightState switch
                {
                    FishFightState.ThrashLeft => "РЫВОК ВЛЕВО -> тяни [D]",
                    FishFightState.ThrashRight => "РЫВОК ВПРАВО -> тяни [A]",
                    FishFightState.Dive => "УХОД НА ГЛУБИНУ (осторожно!)",
                    _ => "УСТАЛА — крути [ЛКМ]!"
                };
                string fishName = string.IsNullOrEmpty(_rod.HookedFishDisplayName) ? "Улов" : _rod.HookedFishDisplayName;
                tensionLabel.text = $"{fishName} | {Mathf.RoundToInt(t * 100f)}% | {_rod.CurrentFishDistance:F1} м | {fightHint}";
            }
        }

        private void UpdateVitalsAndHotbar()
        {
            float hpNorm = _health != null && _health.MaxHp > 0f
                ? Mathf.Clamp01((_health.IsSpawned ? _health.CurrentHp.Value : _health.MaxHp) / _health.MaxHp)
                : 1f;
            float stamNorm = _player != null ? _player.StaminaNormalized : 1f;

            if (hpFill != null) hpFill.fillAmount = hpNorm;
            if (hpLabel != null) hpLabel.text = $"HP {Mathf.RoundToInt(hpNorm * 100f)}";

            if (staminaFill != null)
            {
                staminaFill.fillAmount = stamNorm;
                staminaFill.color = (_player != null && _player.IsExhausted)
                    ? new Color(0.90f, 0.30f, 0.22f)
                    : new Color(0.28f, 0.82f, 0.96f);
            }
            if (staminaLabel != null) staminaLabel.text = $"СТАМИНА {Mathf.RoundToInt(stamNorm * 100f)}%";

            if (slotBackgrounds != null && _player != null)
            {
                int activeSlot = _player.ActiveSlot;
                for (int i = 0; i < slotBackgrounds.Length; i++)
                {
                    if (slotBackgrounds[i] != null)
                    {
                        slotBackgrounds[i].color = i == activeSlot
                            ? new Color(0.92f, 0.72f, 0.18f, 0.88f)
                            : new Color(0.10f, 0.13f, 0.16f, 0.72f);
                    }
                }
            }
        }

        private void UpdateTelemetryText()
        {
            if (fpsTelemetryText == null)
            {
                return;
            }

            if (_player == null)
            {
                fpsTelemetryText.text = $"FPS: {_displayedFps:F0}\nОжидание игрока...";
                return;
            }

            string crouchState = _player.IsCrouching ? "ПРИСЕД" : "СТОЯ";
            string groundState = _player.IsGrounded ? "ЗЕМЛЯ" : "ВОЗДУХ";
            string bobState = _player.EnableHeadbob ? "ВКЛ" : "ВЫКЛ";

            fpsTelemetryText.text =
                $"FPS: {_displayedFps:F0}  |  FOV: {_player.CurrentFov:F0}°\n" +
                $"Скорость: {_player.HorizontalSpeed:F1} м/с  |  {groundState}  |  {crouchState}\n" +
                $"Покачивание [H]: {bobState}  |  Респавн: [R]  |  Волна: [V]  |  Курсор: [ESC]";
        }

        #region Self-Contained uGUI Builder (Zero OnGUI)

        public void BuildRuntimeUguiHierarchy()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
            }
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            CanvasScaler scaler = GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = gameObject.AddComponent<CanvasScaler>();
            }
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            // 1. Center crosshair dot
            GameObject dotObj = CreateUiObject("CrosshairDot", transform);
            crosshairDot = dotObj.AddComponent<Image>();
            crosshairDot.color = new Color(1f, 1f, 1f, 0.85f);
            crosshairDot.raycastTarget = false;
            SetRect(dotObj, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(8f, 8f));

            // 2. Interaction prompt banner
            promptPanel = CreatePanel("InteractPromptPanel", transform, new Color(0.06f, 0.08f, 0.11f, 0.82f));
            SetRect(promptPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -52f), new Vector2(560f, 44f));
            promptText = CreateText("PromptText", promptPanel.transform, font, 20, TextAnchor.MiddleCenter, new Color(1f, 0.94f, 0.72f));
            StretchFull(promptText.gameObject, 12f, 4f);
            promptPanel.SetActive(false);

            // 3. Cast / Throw charge bar
            chargePanel = CreatePanel("ChargeBarPanel", transform, new Color(0.06f, 0.08f, 0.11f, 0.85f));
            SetRect(chargePanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -110f), new Vector2(360f, 48f));
            chargeLabel = CreateText("ChargeLabel", chargePanel.transform, font, 16, TextAnchor.UpperCenter, Color.white);
            SetRect(chargeLabel.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(340f, 22f));
            chargeFill = CreateBar("ChargeFill", chargePanel.transform, new Vector2(0f, -10f), new Vector2(336f, 14f), new Color(0.25f, 0.85f, 0.95f));
            chargePanel.SetActive(false);

            // 4. Bite Alert Banner
            biteAlertPanel = CreatePanel("BiteAlertPanel", transform, new Color(0.75f, 0.14f, 0.08f, 0.92f));
            SetRect(biteAlertPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 95f), new Vector2(460f, 54f));
            biteAlertText = CreateText("BiteAlertText", biteAlertPanel.transform, font, 24, TextAnchor.MiddleCenter, new Color(1f, 0.97f, 0.72f));
            biteAlertText.fontStyle = FontStyle.Bold;
            StretchFull(biteAlertText.gameObject, 10f, 4f);
            biteAlertPanel.SetActive(false);

            // 5. Fishing Tension Panel
            tensionPanel = CreatePanel("FishingTensionPanel", transform, new Color(0.06f, 0.08f, 0.11f, 0.86f));
            SetRect(tensionPanel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 148f), new Vector2(620f, 64f));
            tensionLabel = CreateText("TensionLabel", tensionPanel.transform, font, 18, TextAnchor.UpperCenter, Color.white);
            SetRect(tensionLabel.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(600f, 26f));
            tensionFill = CreateBar("TensionFill", tensionPanel.transform, new Vector2(0f, -14f), new Vector2(588f, 20f), Color.green);
            tensionPanel.SetActive(false);

            // 6. Event Toast
            toastPanel = CreatePanel("ToastPanel", transform, new Color(0.10f, 0.22f, 0.14f, 0.90f));
            SetRect(toastPanel, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -54f), new Vector2(540f, 48f));
            toastText = CreateText("ToastText", toastPanel.transform, font, 20, TextAnchor.MiddleCenter, new Color(0.95f, 1f, 0.85f));
            toastText.fontStyle = FontStyle.Bold;
            StretchFull(toastText.gameObject, 12f, 4f);
            toastPanel.SetActive(false);

            // 7. Vitals Panel (Bottom-Left)
            GameObject vitalsPanel = CreatePanel("VitalsPanel", transform, new Color(0.06f, 0.08f, 0.11f, 0.78f));
            SetRect(vitalsPanel, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(185f, 64f), new Vector2(330f, 88f));
            hpLabel = CreateText("HpLabel", vitalsPanel.transform, font, 15, TextAnchor.MiddleLeft, Color.white);
            SetRect(hpLabel.gameObject, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(70f, -20f), new Vector2(120f, 22f));
            hpFill = CreateBar("HpFill", vitalsPanel.transform, new Vector2(46f, 20f), new Vector2(200f, 14f), new Color(0.84f, 0.24f, 0.22f));

            staminaLabel = CreateText("StaminaLabel", vitalsPanel.transform, font, 15, TextAnchor.MiddleLeft, Color.white);
            SetRect(staminaLabel.gameObject, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(70f, 22f), new Vector2(120f, 22f));
            staminaFill = CreateBar("StaminaFill", vitalsPanel.transform, new Vector2(46f, -18f), new Vector2(200f, 14f), new Color(0.28f, 0.82f, 0.96f));

            // 8. Hotbar (Bottom-Center)
            GameObject hotbar = CreateUiObject("HotbarSlots", transform);
            SetRect(hotbar, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 42f), new Vector2(560f, 46f));
            slotBackgrounds = new Image[SlotNames.Length];
            for (int i = 0; i < SlotNames.Length; i++)
            {
                GameObject slotObj = CreatePanel($"Slot_{i + 1}", hotbar.transform, new Color(0.10f, 0.13f, 0.16f, 0.75f));
                float xPos = -205f + i * 136f;
                SetRect(slotObj, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(xPos, 0f), new Vector2(128f, 42f));
                slotBackgrounds[i] = slotObj.GetComponent<Image>();
                Text slotLbl = CreateText("Label", slotObj.transform, font, 15, TextAnchor.MiddleCenter, Color.white);
                slotLbl.text = SlotNames[i];
                StretchFull(slotLbl.gameObject, 4f, 2f);
            }

            // 9. FPS & Telemetry (Top-Right)
            GameObject telePanel = CreatePanel("TelemetryPanel", transform, new Color(0.05f, 0.07f, 0.10f, 0.76f));
            SetRect(telePanel, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-248f, -54f), new Vector2(464f, 80f));
            fpsTelemetryText = CreateText("TelemetryText", telePanel.transform, font, 15, TextAnchor.MiddleRight, new Color(0.86f, 0.96f, 0.90f));
            StretchFull(fpsTelemetryText.gameObject, 12f, 6f);
        }

        private static GameObject CreateUiObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color)
        {
            GameObject go = CreateUiObject(name, parent);
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return go;
        }

        private static Text CreateText(string name, Transform parent, Font font, int fontSize, TextAnchor align, Color color)
        {
            GameObject go = CreateUiObject(name, parent);
            Text txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = align;
            txt.color = color;
            txt.raycastTarget = false;
            return txt;
        }

        private static Sprite _whiteSprite;

        private static Sprite GetWhiteSprite()
        {
            if (_whiteSprite == null)
            {
                Texture2D tex = Texture2D.whiteTexture;
                _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            return _whiteSprite;
        }

        private static Image CreateBar(string name, Transform parent, Vector2 anchoredPos, Vector2 size, Color fillColor)
        {
            GameObject bg = CreatePanel(name + "_BG", parent, new Color(0.14f, 0.16f, 0.20f, 0.90f));
            SetRect(bg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), anchoredPos, size);

            GameObject fillObj = CreateUiObject(name, bg.transform);
            Image fill = fillObj.AddComponent<Image>();
            fill.sprite = GetWhiteSprite();
            fill.color = fillColor;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;
            fill.raycastTarget = false;
            StretchFull(fillObj, 2f, 2f);
            return fill;
        }

        private static void SetRect(GameObject go, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
        }

        private static void StretchFull(GameObject go, float padX, float padY)
        {
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        #endregion
    }
}

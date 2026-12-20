using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// 100% Pure Adaptive uGUI modal (ZERO OnGUI) for:
    /// 1) «ЗАО-Снаб» Shop Terminal (opened at Booth-1 or via [B])
    /// 2) Fish Encyclopedia (opened from Main Menu or via [J] in-game)
    /// </summary>
    public class ShopAndEncyclopediaUI : MonoBehaviour
    {
        [SerializeField] private GameDatabaseSO gameDatabase;

        public bool IsOpen { get; private set; }
        public bool IsShowingEncyclopedia { get; private set; }

        private InputAction _toggleShopAction;
        private InputAction _toggleEncyclopediaAction;
        private InputAction _closeEscapeAction;

        private Canvas _canvas;
        private CanvasGroup _canvasGroup;
        private RectTransform _modalRect;
        private Button _closeButton;
        private Text _budgetText;
        private Text _progressText;
        private Image _shopTabAccent;
        private Image _encTabAccent;
        private GameObject _shopScrollObj;
        private RectTransform _shopContent;
        private GameObject _encScrollObj;
        private RectTransform _encContent;

        private readonly HashSet<ushort> _sessionOwnedItems = new HashSet<ushort>();
        private bool _subscribedToShopTerminal;
        private float _openBlend;
        private int _lastRenderedBudget = -1;
        private bool _contentDirty = true;

        private void Awake()
        {
            _toggleShopAction = new InputAction("ToggleShop", InputActionType.Button, "<Keyboard>/b");
            _toggleEncyclopediaAction = new InputAction("ToggleEncyclopedia", InputActionType.Button, "<Keyboard>/j");
            _closeEscapeAction = new InputAction("CloseShopEsc", InputActionType.Button, "<Keyboard>/escape");
            _toggleShopAction.Enable();
            _toggleEncyclopediaAction.Enable();
            _closeEscapeAction.Enable();

            BuildUguiHierarchy();
        }

        private void OnEnable()
        {
            TrySubscribeShopTerminal();
        }

        private void OnDisable()
        {
            if (_subscribedToShopTerminal && ShopTerminalController.Instance != null)
            {
                ShopTerminalController.Instance.OnShopTerminalOpened -= OpenShop;
                ShopTerminalController.Instance.OnItemPurchased -= HandleItemPurchased;
            }
            _subscribedToShopTerminal = false;
        }

        private void OnDestroy()
        {
            _toggleShopAction?.Disable();
            _toggleShopAction?.Dispose();
            _toggleEncyclopediaAction?.Disable();
            _toggleEncyclopediaAction?.Dispose();
            _closeEscapeAction?.Disable();
            _closeEscapeAction?.Dispose();
        }

        private void TrySubscribeShopTerminal()
        {
            if (!_subscribedToShopTerminal && ShopTerminalController.Instance != null)
            {
                ShopTerminalController.Instance.OnShopTerminalOpened += OpenShop;
                ShopTerminalController.Instance.OnItemPurchased += HandleItemPurchased;
                _subscribedToShopTerminal = true;
            }
        }

        private void HandleItemPurchased(ushort itemNetId, string displayName)
        {
            _sessionOwnedItems.Add(itemNetId);
            _contentDirty = true;
        }

        private void Update()
        {
            TrySubscribeShopTerminal();

            if (ShopTerminalController.Instance != null && gameDatabase == null)
            {
                gameDatabase = ShopTerminalController.Instance.Database;
                _contentDirty = true;
            }

            bool settingsOpen = SettingsMenuUI.Instance != null && SettingsMenuUI.Instance.IsOpen;
            if (!settingsOpen)
            {
                if (_toggleShopAction.WasPressedThisFrame())
                {
                    if (IsOpen && !IsShowingEncyclopedia) Close();
                    else OpenShop();
                }
                else if (_toggleEncyclopediaAction.WasPressedThisFrame())
                {
                    if (IsOpen && IsShowingEncyclopedia) Close();
                    else OpenEncyclopedia();
                }
                else if (IsOpen && _closeEscapeAction.WasPressedThisFrame())
                {
                    Close();
                }
            }

            float target = IsOpen ? 1f : 0f;
            _openBlend = Mathf.MoveTowards(_openBlend, target, Time.unscaledDeltaTime * 10f);
            bool active = _openBlend > 0.005f;
            if (_canvas.enabled != active)
            {
                _canvas.enabled = active;
            }

            if (!active)
            {
                return;
            }

            _canvasGroup.alpha = _openBlend;
            _canvasGroup.blocksRaycasts = IsOpen;
            _canvasGroup.interactable = IsOpen;
            float sc = Mathf.Lerp(0.94f, 1.0f, _openBlend);
            _modalRect.localScale = new Vector3(sc, sc, 1f);

            int curBudget = GetCurrentBudget();
            if (_contentDirty || curBudget != _lastRenderedBudget)
            {
                _lastRenderedBudget = curBudget;
                _contentDirty = false;
                RebuildActiveTabContent();
            }
        }

        #region Public API

        public void OpenShop()
        {
            IsShowingEncyclopedia = false;
            SetOpen(true);
        }

        public void OpenEncyclopedia()
        {
            IsShowingEncyclopedia = true;
            SetOpen(true);
        }

        public void Close()
        {
            SetOpen(false);
        }

        #endregion

        private void SetOpen(bool open)
        {
            IsOpen = open;
            if (open)
            {
                _contentDirty = true;
                UpdateTabVisuals();
                RebuildActiveTabContent();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                UguiFactory.PlayClickSfx();

                if (EventSystem.current != null && _closeButton != null)
                {
                    EventSystem.current.SetSelectedGameObject(_closeButton.gameObject);
                }
            }
            else
            {
                // Keep cursor unlocked if main menu or settings is still open
                MainMenuAndLobbyUI lobby = FindFirstObjectByType<MainMenuAndLobbyUI>();
                bool keepUnlocked = (lobby != null && lobby.IsMenuVisible) ||
                                    (SettingsMenuUI.Instance != null && SettingsMenuUI.Instance.IsOpen);
                Cursor.lockState = keepUnlocked ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = keepUnlocked;
            }
        }

        private int GetCurrentBudget()
        {
            return ShiftCycleManager.Instance != null ? ShiftCycleManager.Instance.BrigadeBudgetRubles.Value : 0;
        }

        private void SwitchTab(bool showEncyclopedia)
        {
            IsShowingEncyclopedia = showEncyclopedia;
            UpdateTabVisuals();
            RebuildActiveTabContent();
        }

        private void UpdateTabVisuals()
        {
            if (_shopTabAccent != null) _shopTabAccent.enabled = !IsShowingEncyclopedia;
            if (_encTabAccent != null) _encTabAccent.enabled = IsShowingEncyclopedia;
            if (_shopScrollObj != null) _shopScrollObj.SetActive(!IsShowingEncyclopedia);
            if (_encScrollObj != null) _encScrollObj.SetActive(IsShowingEncyclopedia);
        }

        private void RebuildActiveTabContent()
        {
            UpdateTabVisuals();

            int budget = GetCurrentBudget();
            if (_budgetText != null)
            {
                _budgetText.text = $"КАССА БРИГАДЫ: <color=#63D471>{budget} ₽</color>";
            }

            if (IsShowingEncyclopedia)
            {
                RebuildEncyclopediaGrid();
            }
            else
            {
                RebuildShopList(budget);
            }
        }

        private void RebuildShopList(int budget)
        {
            ClearChildren(_shopContent);

            if (gameDatabase == null || gameDatabase.shopItems == null || gameDatabase.shopItems.Count == 0)
            {
                _progressText.text = "Каталог «ЗАО-Снаб» не загружен";
                Text empty = UguiFactory.CreateText("Empty", _shopContent, "Каталог «ЗАО-Снаб» пуст. Назначьте GameDatabaseSO.", 20, TextAnchor.MiddleCenter, ZaoPalette.MutedText);
                empty.gameObject.AddComponent<LayoutElement>().preferredHeight = 80f;
                return;
            }

            _progressText.text = $"Доступно позиций: {gameDatabase.shopItems.Count}  •  [B] Закрыть";
            ulong localClientId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
            bool terminalReady = ShopTerminalController.Instance != null;

            for (int i = 0; i < gameDatabase.shopItems.Count; i++)
            {
                ShopItemSO item = gameDatabase.shopItems[i];
                if (item == null) continue;

                bool isOwned = !item.isConsumable && IsItemOwned(item.netId);
                bool canAfford = budget >= item.priceRubles && terminalReady && !isOwned;

                Color catColor = GetCategoryColor(item.category);
                Image card = UguiFactory.CreatePanel($"ShopCard_{item.netId}", _shopContent,
                    isOwned ? new Color(0.11f, 0.17f, 0.14f, 0.94f) : new Color(0.10f, 0.13f, 0.17f, 0.94f),
                    isOwned ? ZaoPalette.QuotaGreen : (canAfford ? ZaoPalette.ZaoOrange : ZaoPalette.BorderSubtle), false);
                card.gameObject.AddComponent<LayoutElement>().preferredHeight = 128f;
                UguiFactory.CreateAccentStripe(card.transform, catColor, 6f, atTop: false);

                // Stylized Icon Tile on left of card
                Image iconTile = UguiFactory.CreatePanel("IconTile", card.transform, new Color(0.06f, 0.08f, 0.11f, 0.95f), catColor, false);
                UguiFactory.SetAnchors(iconTile.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(78f, 78f));
                RectTransform icRt = UguiFactory.CreateRect("ItemIcon", iconTile.transform);
                UguiFactory.SetAnchors(icRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(52f, 52f));
                Image icImg = icRt.gameObject.AddComponent<Image>();
                icImg.sprite = item.category switch
                {
                    ShopItemCategory.Rod => UguiFactory.GetRodIcon(),
                    ShopItemCategory.BoatUpgrade => UguiFactory.GetFlashlightIcon(),
                    ShopItemCategory.Bait => UguiFactory.GetHandsIcon(),
                    _ => UguiFactory.GetDefibIcon()
                };
                icImg.color = catColor;
                icImg.raycastTarget = false;

                // Category Pill + Name
                string catLabel = GetCategoryDisplayName(item.category);
                Image catPill = UguiFactory.CreatePanel("CatPill", card.transform, new Color(catColor.r * 0.25f, catColor.g * 0.25f, catColor.b * 0.25f, 0.95f), catColor, false);
                UguiFactory.SetAnchors(catPill.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(110f, -12f), new Vector2(110f, 22f));
                Text catTxt = UguiFactory.CreateText("CatTxt", catPill.transform, catLabel, 12, TextAnchor.MiddleCenter, catColor, FontStyle.Bold, false);
                UguiFactory.Stretch(catTxt.rectTransform);

                Text nameTxt = UguiFactory.CreateText("Name", card.transform, item.displayName, 21, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
                UguiFactory.SetAnchors(nameTxt.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, 1f), new Vector2(228f, -10f), new Vector2(-228f, 28f));

                // Effect summary
                string effectStr = BuildEffectSummary(item);
                Text effectTxt = UguiFactory.CreateText("Effect", card.transform, "★ " + effectStr, 14, TextAnchor.MiddleLeft, ZaoPalette.CyanAccent, FontStyle.Bold);
                UguiFactory.SetAnchors(effectTxt.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, 1f), new Vector2(110f, -44f), new Vector2(-110f, 22f));

                // Funny description (anchored cleanly below Effect with zero overlap)
                Text descTxt = UguiFactory.CreateText("Desc", card.transform, item.funnyDescription, 14, TextAnchor.UpperLeft, ZaoPalette.MutedText);
                UguiFactory.SetAnchors(descTxt.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, 1f), new Vector2(110f, -70f), new Vector2(-110f, 48f));

                // Glowing Price Pill + Buy / Owned button
                Image pricePill = UguiFactory.CreatePanel("PricePill", card.transform, new Color(0.06f, 0.08f, 0.10f, 0.95f),
                    budget >= item.priceRubles ? ZaoPalette.WarningYellow : ZaoPalette.DangerRed, false);
                UguiFactory.SetAnchors(pricePill.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -14f), new Vector2(168f, 34f));
                Text priceTxt = UguiFactory.CreateText("Price", pricePill.transform, $"{item.priceRubles} ₽", 20, TextAnchor.MiddleCenter,
                    budget >= item.priceRubles ? ZaoPalette.WarningYellow : ZaoPalette.DangerRed, FontStyle.Bold);
                UguiFactory.Stretch(priceTxt.rectTransform);

                if (isOwned)
                {
                    Image badge = UguiFactory.CreatePanel("OwnedBadge", card.transform, new Color(0.14f, 0.36f, 0.18f, 0.95f), ZaoPalette.QuotaGreen, false);
                    UguiFactory.SetAnchors(badge.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 16f), new Vector2(168f, 42f));
                    Text ownedTxt = UguiFactory.CreateText("OwnedTxt", badge.transform, "✓ КУПЛЕНО", 16, TextAnchor.MiddleCenter, ZaoPalette.QuotaGreen, FontStyle.Bold);
                    UguiFactory.Stretch(ownedTxt.rectTransform);
                }
                else
                {
                    ushort targetId = item.netId;
                    Button buyBtn = UguiFactory.CreateButton("BuyBtn", card.transform, canAfford ? "КУПИТЬ" : "МАЛО ₽", () =>
                    {
                        if (ShopTerminalController.Instance != null)
                        {
                            ShopTerminalController.Instance.RequestPurchaseItemServerRpc(targetId, localClientId);
                        }
                    }, isPrimary: canAfford, fontSize: 17);
                    buyBtn.interactable = canAfford;
                    UguiFactory.SetAnchors(buyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 16f), new Vector2(168f, 42f));
                }
            }
        }

        private void RebuildEncyclopediaGrid()
        {
            ClearChildren(_encContent);

            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                _progressText.text = "Энциклопедия улова пуста";
                Text empty = UguiFactory.CreateText("Empty", _encContent, "Энциклопедия пуста. Назначьте GameDatabaseSO.", 20, TextAnchor.MiddleCenter, ZaoPalette.MutedText);
                empty.rectTransform.sizeDelta = new Vector2(600f, 80f);
                return;
            }

            SaveProgressManager save = SaveProgressManager.Instance;
            int discoveredCount = 0;
            for (int i = 0; i < gameDatabase.fishes.Count; i++)
            {
                FishDataSO f = gameDatabase.fishes[i];
                if (f != null && save != null && save.IsFishDiscovered(f.netId))
                {
                    discoveredCount++;
                }
            }

            _progressText.text = $"Изучено видов: {discoveredCount} / {gameDatabase.fishes.Count}  •  [J] Закрыть";

            for (int i = 0; i < gameDatabase.fishes.Count; i++)
            {
                FishDataSO fish = gameDatabase.fishes[i];
                if (fish == null) continue;

                bool discovered = save != null && save.IsFishDiscovered(fish.netId);
                float maxWeight = GetSavedMaxWeight(save, fish.netId, fish.massKg);
                Color rarityColor = GetRarityColor(fish.rarity);

                Image card = UguiFactory.CreatePanel($"FishCard_{fish.netId}", _encContent,
                    discovered ? ZaoPalette.PanelCard : new Color(0.09f, 0.11f, 0.13f, 0.90f),
                    discovered ? rarityColor : ZaoPalette.BorderSubtle, false);
                UguiFactory.CreateAccentStripe(card.transform, rarityColor, 4f, atTop: true);

                // Rarity badge
                Text rarityTxt = UguiFactory.CreateText("Rarity", card.transform, GetRarityDisplayName(fish.rarity).ToUpperInvariant(), 13, TextAnchor.MiddleRight, rarityColor, FontStyle.Bold);
                UguiFactory.SetAnchors(rarityTxt.rectTransform, new Vector2(0.55f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -10f), new Vector2(-12f, 20f));

                // Fish Name
                string titleStr = discovered ? fish.displayName : $"???  (Образец #{fish.netId:D2})";
                Text nameTxt = UguiFactory.CreateText("Name", card.transform, titleStr, 19, TextAnchor.MiddleLeft,
                    discovered ? ZaoPalette.PaperWhite : ZaoPalette.MutedText, FontStyle.Bold);
                UguiFactory.SetAnchors(nameTxt.rectTransform, new Vector2(0f, 1f), new Vector2(0.75f, 1f), new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(-14f, 28f));

                // Stats row
                string statsStr = discovered
                    ? $"Макс. вес: {maxWeight:F1} кг  •  Цена: {fish.basePriceRubles} ₽  •  {(fish.RequiresRepkaChain ? "Тянуть вдвоём (Репка)" : "Одиночный улов")}"
                    : $"Категория: {GetWeightCategoryLabel(fish.weightCategory)}  •  Не пойман";
                Text statsTxt = UguiFactory.CreateText("Stats", card.transform, statsStr, 14, TextAnchor.MiddleLeft,
                    discovered ? ZaoPalette.WarningYellow : ZaoPalette.MutedText);
                UguiFactory.SetAnchors(statsTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(14f, -42f), new Vector2(-28f, 22f));

                // Description
                string descStr = discovered
                    ? fish.encyclopediaDescription
                    : "Запись засекречена отделом ЗАО-Биоконтроль. Поймайте и сдайте на весы в Будке-1.";
                Text descTxt = UguiFactory.CreateText("Desc", card.transform, descStr, 14, TextAnchor.UpperLeft,
                    discovered ? ZaoPalette.PaperWhite : ZaoPalette.MutedText);
                UguiFactory.SetAnchors(descTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -32f), new Vector2(-28f, -74f));
            }
        }

        private bool IsItemOwned(ushort netId)
        {
            if (_sessionOwnedItems.Contains(netId)) return true;
            if (SaveProgressManager.Instance?.Data?.campaign?.ownedItemNetIds != null)
            {
                return SaveProgressManager.Instance.Data.campaign.ownedItemNetIds.Contains(netId);
            }
            return false;
        }

        private static float GetSavedMaxWeight(SaveProgressManager save, ushort netId, float fallbackMass)
        {
            if (save?.Data?.encyclopedia != null)
            {
                for (int i = 0; i < save.Data.encyclopedia.Count; i++)
                {
                    if (save.Data.encyclopedia[i].fishNetId == netId && save.Data.encyclopedia[i].maxWeightKg > 0.01f)
                    {
                        return save.Data.encyclopedia[i].maxWeightKg;
                    }
                }
            }
            return fallbackMass;
        }

        private static string BuildEffectSummary(ShopItemSO item)
        {
            return item.category switch
            {
                ShopItemCategory.Rod => $"Прочность лески x{Mathf.Max(1f, item.primaryBonusValue):F2}  •  Мин. смена: {item.requiredShift}",
                ShopItemCategory.Bait => $"Скорость поклёвки x{Mathf.Max(1f, item.primaryBonusValue):F2}  •  Привлекает редкий улов",
                ShopItemCategory.BoatUpgrade => $"Апгрейд лодки «Казанка-5М»  •  Постоянный эффект",
                _ => item.isConsumable ? "Расходник бригады  •  Выдаётся на причале" : "Снаряжение бригады  •  Выдаётся на причале"
            };
        }

        private static string GetCategoryDisplayName(ShopItemCategory cat) => cat switch
        {
            ShopItemCategory.Rod => "УДОЧКА",
            ShopItemCategory.Bait => "НАЖИВКА",
            ShopItemCategory.BoatUpgrade => "ЛОДКА",
            _ => "СНАРЯЖЕНИЕ"
        };

        private static Color GetCategoryColor(ShopItemCategory cat) => cat switch
        {
            ShopItemCategory.Rod => ZaoPalette.ZaoOrange,
            ShopItemCategory.Bait => ZaoPalette.QuotaGreen,
            ShopItemCategory.BoatUpgrade => ZaoPalette.CyanAccent,
            _ => ZaoPalette.WarningYellow
        };

        private static string GetRarityDisplayName(FishRarity r) => r switch
        {
            FishRarity.Common => "Обычная",
            FishRarity.Uncommon => "Необычная",
            FishRarity.Rare => "Редкая",
            FishRarity.Anomaly => "Аномалия",
            _ => "Босс ЗАО"
        };

        private static Color GetRarityColor(FishRarity r) => r switch
        {
            FishRarity.Common => ZaoPalette.MutedText,
            FishRarity.Uncommon => ZaoPalette.QuotaGreen,
            FishRarity.Rare => ZaoPalette.CyanAccent,
            FishRarity.Anomaly => ZaoPalette.ZaoOrange,
            _ => ZaoPalette.DangerRed
        };

        private static string GetWeightCategoryLabel(FishWeightCategory w) => w switch
        {
            FishWeightCategory.Light => "Лёгкий",
            FishWeightCategory.Medium => "Средний",
            FishWeightCategory.HeavyTwoPerson => "Тяжёлый (2+ чел.)",
            _ => "Гигантский (Босс)"
        };

        private static void ClearChildren(Transform t)
        {
            if (t == null) return;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                Destroy(t.GetChild(i).gameObject);
            }
        }

        #region uGUI Hierarchy Builder

        private void BuildUguiHierarchy()
        {
            _canvas = UguiFactory.CreateAdaptiveCanvas("ZAO_ShopAndEncyclopediaCanvas", transform, 95, out _);
            _canvas.enabled = false;
            _canvasGroup = _canvas.gameObject.AddComponent<CanvasGroup>();
            _canvasGroup.alpha = 0f;

            Image backdrop = UguiFactory.CreatePanel("Backdrop", _canvas.transform, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            Image modal = UguiFactory.CreatePanel("ShopEncModal", _canvas.transform, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            _modalRect = modal.rectTransform;
            UguiFactory.SetAnchors(_modalRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1160f, 760f));
            UguiFactory.CreateAccentStripe(modal.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            // Top Tab Bar
            Button shopTab = UguiFactory.CreateButton("Tab_Shop", modal.transform, "МАГАЗИН «ЗАО-СНАБ»", () => SwitchTab(false), false, 18);
            UguiFactory.SetAnchors(shopTab.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(310f, 48f));
            _shopTabAccent = UguiFactory.CreateAccentStripe(shopTab.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);

            Button encTab = UguiFactory.CreateButton("Tab_Encyclopedia", modal.transform, "ЭНЦИКЛОПЕДИЯ УЛОВА", () => SwitchTab(true), false, 18);
            UguiFactory.SetAnchors(encTab.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(346f, -20f), new Vector2(310f, 48f));
            _encTabAccent = UguiFactory.CreateAccentStripe(encTab.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);

            _closeButton = UguiFactory.CreateButton("CloseBtn", modal.transform, "ЗАКРЫТЬ [ESC]", Close, false, 16);
            UguiFactory.SetAnchors(_closeButton.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -20f), new Vector2(180f, 48f));

            // Subheader (Budget + Progress)
            _budgetText = UguiFactory.CreateText("Budget", modal.transform, "КАССА БРИГАДЫ: 0 ₽", 20, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(_budgetText.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 1f), new Vector2(28f, -78f), new Vector2(-28f, 30f));

            _progressText = UguiFactory.CreateText("Progress", modal.transform, "", 16, TextAnchor.MiddleRight, ZaoPalette.MutedText);
            UguiFactory.SetAnchors(_progressText.rectTransform, new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -78f), new Vector2(-28f, 30f));

            // Shop ScrollView (vertical list)
            ScrollRect shopScroll = UguiFactory.CreateScrollView("ShopScroll", modal.transform, out _shopContent);
            _shopScrollObj = shopScroll.gameObject;
            UguiFactory.Stretch(shopScroll.GetComponent<RectTransform>(), 24f, 22f, 24f, 118f);

            VerticalLayoutGroup vlg = _shopContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter shopFitter = _shopContent.gameObject.AddComponent<ContentSizeFitter>();
            shopFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Encyclopedia ScrollView (2-column grid)
            ScrollRect encScroll = UguiFactory.CreateScrollView("EncyclopediaScroll", modal.transform, out _encContent);
            _encScrollObj = encScroll.gameObject;
            UguiFactory.Stretch(encScroll.GetComponent<RectTransform>(), 24f, 22f, 24f, 118f);

            GridLayoutGroup glg = _encContent.gameObject.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(530f, 152f);
            glg.spacing = new Vector2(14f, 14f);
            glg.padding = new RectOffset(10, 10, 10, 10);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 2;

            ContentSizeFitter encFitter = _encContent.gameObject.AddComponent<ContentSizeFitter>();
            encFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        #endregion
    }
}

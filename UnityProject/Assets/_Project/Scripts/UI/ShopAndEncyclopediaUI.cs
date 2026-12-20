using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Tabbed UI for the «ЗАО-Снаб» Shop Terminal and the Fish Encyclopedia (unlocked/locked entries from SaveProgressManager).
    /// Opens automatically when interacting with ShopTerminalController or by pressing [B] for Encyclopedia.
    /// </summary>
    public class ShopAndEncyclopediaUI : MonoBehaviour
    {
        [SerializeField] private GameDatabaseSO gameDatabase;

        public bool IsOpen { get; private set; }
        public bool IsShowingEncyclopedia { get; private set; }

        private InputAction _toggleEncyclopediaAction;
        private Vector2 _scrollPos;
        private bool _subscribedToShopTerminal;

        private void Awake()
        {
            _toggleEncyclopediaAction = new InputAction("ToggleEncyclopedia", InputActionType.Button, "<Keyboard>/b");
            _toggleEncyclopediaAction.Enable();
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
            }
            _subscribedToShopTerminal = false;
        }

        private void TrySubscribeShopTerminal()
        {
            if (!_subscribedToShopTerminal && ShopTerminalController.Instance != null)
            {
                ShopTerminalController.Instance.OnShopTerminalOpened += OpenShop;
                _subscribedToShopTerminal = true;
            }
        }

        private void OnDestroy()
        {
            _toggleEncyclopediaAction?.Disable();
            _toggleEncyclopediaAction?.Dispose();
        }

        private void Update()
        {
            TrySubscribeShopTerminal();

            if (ShopTerminalController.Instance != null && gameDatabase == null)
            {
                gameDatabase = ShopTerminalController.Instance.Database;
            }

            if (_toggleEncyclopediaAction.WasPressedThisFrame())
            {
                if (IsOpen && IsShowingEncyclopedia)
                {
                    Close();
                }
                else
                {
                    OpenEncyclopedia();
                }
            }
        }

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

        private void SetOpen(bool open)
        {
            IsOpen = open;
            Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = open;
        }

        private void OnGUI()
        {
            if (!IsOpen)
            {
                return;
            }

            float w = Mathf.Min(760f, Screen.width - 60f);
            float h = Mathf.Min(540f, Screen.height - 60f);
            Rect rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            GUI.Box(rect, "");
            GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 12f, rect.width - 32f, rect.height - 24f));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(IsShowingEncyclopedia ? "Магазин «ЗАО-Снаб»" : "[ Магазин «ЗАО-Снаб» ]", GUILayout.Height(32f)))
            {
                IsShowingEncyclopedia = false;
            }

            if (GUILayout.Button(IsShowingEncyclopedia ? "[ Энциклопедия улова ]" : "Энциклопедия улова", GUILayout.Height(32f)))
            {
                IsShowingEncyclopedia = true;
            }

            if (GUILayout.Button("Закрыть [X]", GUILayout.Width(110f), GUILayout.Height(32f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            if (IsShowingEncyclopedia)
            {
                DrawEncyclopediaContent();
            }
            else
            {
                DrawShopContent();
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawShopContent()
        {
            int budget = ShiftCycleManager.Instance != null ? ShiftCycleManager.Instance.BrigadeBudgetRubles.Value : 0;
            GUILayout.Label($"Общий бюджет бригады ЗАО-Снаб: {budget} ₽");
            GUILayout.Space(6f);

            if (gameDatabase == null || gameDatabase.shopItems == null || gameDatabase.shopItems.Count == 0)
            {
                GUILayout.Label("Каталог «ЗАО-Снаб» пуст. Назначьте GameDatabaseSO.");
                return;
            }

            ulong localClientId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;

            for (int i = 0; i < gameDatabase.shopItems.Count; i++)
            {
                ShopItemSO item = gameDatabase.shopItems[i];
                if (item == null) continue;

                GUILayout.BeginVertical("box");
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>{item.displayName}</b> ({item.category}) — {item.priceRubles} ₽");
                GUI.enabled = budget >= item.priceRubles && ShopTerminalController.Instance != null;
                if (GUILayout.Button("Купить", GUILayout.Width(100f)))
                {
                    ShopTerminalController.Instance.RequestPurchaseItemServerRpc(item.netId, localClientId);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.Label(item.funnyDescription);
                GUILayout.EndVertical();
            }
        }

        private void DrawEncyclopediaContent()
        {
            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                GUILayout.Label("Энциклопедия улова пуста. Назначьте GameDatabaseSO.");
                return;
            }

            SaveProgressManager save = SaveProgressManager.Instance;

            for (int i = 0; i < gameDatabase.fishes.Count; i++)
            {
                FishDataSO fish = gameDatabase.fishes[i];
                if (fish == null) continue;

                bool discovered = save != null && save.IsFishDiscovered(fish.netId);
                GUILayout.BeginVertical("box");
                if (discovered)
                {
                    GUILayout.Label($"{fish.displayName} | {fish.weightCategory} | ~{fish.massKg:F1} кг | {fish.basePriceRubles} ₽");
                    GUILayout.Label(fish.encyclopediaDescription);
                }
                else
                {
                    GUILayout.Label($"??? (Неизученный мутант #{fish.netId}) | {fish.weightCategory}");
                    GUILayout.Label("Поймайте и сдайте на весы, чтобы открыть запись в реестре ЗАО.");
                }
                GUILayout.EndVertical();
            }
        }
    }
}

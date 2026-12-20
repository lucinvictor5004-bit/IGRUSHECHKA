using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Creatures;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Pure uGUI (ZERO OnGUI) F1 Debug & QA Cheat Menu for «ЗАО ПОСЛЕДНИЙ УЛОВ»:
    /// - Spawn Random or Specific Fish (all 20 species from GameDatabaseSO) at player
    /// - Spawn Threat Nearby (all 4 threats + Boss)
    /// - Add +500 ₽ to Brigade Budget & Shift Quota
    /// - Teleport to any of the 6 Zones (Причал, Камышовая Отмель, Затопленные Гаражи, Баржа, Пещера, Глубокая Яма)
    /// - Toggle God Mode (invulnerability)
    /// - Time Scale (1× / 5× / 15×)
    /// - Complete Shift Quota immediately
    /// </summary>
    public class DebugCheatMenuUI : MonoBehaviour
    {
        private struct ZoneTeleportPoint
        {
            public string Label;
            public Vector3 WorldPos;
        }

        private static readonly ZoneTeleportPoint[] SixZones =
        {
            new ZoneTeleportPoint { Label = "Причал", WorldPos = new Vector3(0f, 3.0f, -2f) },
            new ZoneTeleportPoint { Label = "Камышовая Отмель", WorldPos = new Vector3(-60f, 2.5f, 39f) },
            new ZoneTeleportPoint { Label = "Затопленные Гаражи", WorldPos = new Vector3(84f, 2.8f, 54f) },
            new ZoneTeleportPoint { Label = "Баржа Бухгалтерии", WorldPos = new Vector3(-58f, 3.0f, 135f) },
            new ZoneTeleportPoint { Label = "Пещера / Слив-1998", WorldPos = new Vector3(68f, 3.0f, 148f) },
            new ZoneTeleportPoint { Label = "Глубокая Яма", WorldPos = new Vector3(4f, 3.5f, 155f) }
        };

        private static readonly Color BgColor = new Color(0.08f, 0.10f, 0.13f, 0.94f);
        private static readonly Color HeaderColor = new Color(0.14f, 0.17f, 0.21f, 1f);
        private static readonly Color ButtonColor = new Color(0.18f, 0.23f, 0.29f, 1f);
        private static readonly Color AccentColor = new Color(0.95f, 0.45f, 0.12f, 1f);
        private static readonly Color GreenColor = new Color(0.22f, 0.56f, 0.30f, 1f);
        private static readonly Color TextColor = new Color(0.94f, 0.93f, 0.90f, 1f);

        [Header("References")]
        [SerializeField] private GameDatabaseSO gameDatabase;
        [SerializeField] private GameObject[] threatPrefabs;

        public bool IsOpen { get; private set; }

        private InputAction _toggleF1Action;
        private GameObject _panelRoot;
        private Text _selectedFishLabel;
        private Text _godModeButtonLabel;
        private Text _statusLabel;
        private Font _uiFont;

        private int _selectedFishIndex;
        private int _nextThreatIndex;
        private bool _godModeEnabled;

        private void Awake()
        {
            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ResolveDatabaseIfNeeded();

            _toggleF1Action = new InputAction("ToggleDebugF1", InputActionType.Button);
            _toggleF1Action.AddBinding("<Keyboard>/f1");

            BuildUguiPanel();
            SetMenuOpen(false);
        }

        private void OnEnable()
        {
            _toggleF1Action?.Enable();
        }

        private void OnDisable()
        {
            _toggleF1Action?.Disable();
        }

        private void OnDestroy()
        {
            _toggleF1Action?.Dispose();
        }

        private void Update()
        {
            if (_toggleF1Action != null && _toggleF1Action.WasPressedThisFrame())
            {
                SetMenuOpen(!IsOpen);
            }
        }

        public void SetMenuOpen(bool open)
        {
            IsOpen = open;
            if (_panelRoot != null)
            {
                _panelRoot.SetActive(open);
            }

            if (open)
            {
                ResolveDatabaseIfNeeded();
                RefreshSelectedFishLabel();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        #region Debug Actions

        private void SpawnRandomFishAtPlayer()
        {
            ResolveDatabaseIfNeeded();
            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                SetStatus("Нет GameDatabaseSO с рыбами!");
                return;
            }

            int idx = UnityEngine.Random.Range(0, gameDatabase.fishes.Count);
            SpawnFishAtPlayer(gameDatabase.fishes[idx]);
        }

        private void SpawnSelectedFishAtPlayer()
        {
            ResolveDatabaseIfNeeded();
            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                SetStatus("Нет GameDatabaseSO с рыбами!");
                return;
            }

            _selectedFishIndex = Mathf.Clamp(_selectedFishIndex, 0, gameDatabase.fishes.Count - 1);
            SpawnFishAtPlayer(gameDatabase.fishes[_selectedFishIndex]);
        }

        private void SpawnFishAtPlayer(FishDataSO fish)
        {
            FirstPersonPlayerController player = FindLocalPlayer();
            if (fish == null || player == null)
            {
                SetStatus("Игрок или рыба не найдены.");
                return;
            }

            Vector3 spawnPos = player.transform.position + player.transform.forward * 2.4f + Vector3.up * 1.2f;
            float weight = fish.RollWeightKg();

            GameObject instance;
            if (fish.worldPrefab != null)
            {
                instance = Instantiate(fish.worldPrefab, spawnPos, Quaternion.identity);
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                instance.name = $"DebugFish_{fish.id}";
                instance.transform.position = spawnPos;
                instance.transform.localScale = new Vector3(0.45f, 0.7f, 0.45f);
                instance.AddComponent<Rigidbody>();
                instance.AddComponent<CarryableItem>();
            }

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                NetworkObject netObj = instance.GetComponent<NetworkObject>();
                if (netObj != null && !netObj.IsSpawned)
                {
                    netObj.Spawn(true);
                }
            }

            CarryableItem carryable = instance.GetComponent<CarryableItem>();
            if (carryable != null)
            {
                carryable.ConfigureFromFish(fish, weight);
            }

            SetStatus($"Спавн: {fish.displayName} ({weight:F1} кг, {fish.basePriceRubles} ₽)");
        }

        private void SpawnThreatNearby()
        {
            FirstPersonPlayerController player = FindLocalPlayer();
            if (player == null)
            {
                SetStatus("Игрок не найден.");
                return;
            }

            Vector3 spawnPos = player.transform.position + player.transform.forward * 14f + Vector3.up * 0.5f;

            // Prefer serialized threat prefabs, otherwise clone an existing scene threat.
            if (threatPrefabs != null && threatPrefabs.Length > 0)
            {
                GameObject prefab = threatPrefabs[_nextThreatIndex % threatPrefabs.Length];
                _nextThreatIndex++;
                if (prefab != null)
                {
                    GameObject inst = Instantiate(prefab, spawnPos, Quaternion.identity);
                    if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
                    {
                        NetworkObject netObj = inst.GetComponent<NetworkObject>();
                        if (netObj != null) netObj.Spawn(true);
                    }
                    SetStatus($"Спавн угрозы: {prefab.name}");
                    return;
                }
            }

            ThreatBaseAI[] existing = FindObjectsByType<ThreatBaseAI>(FindObjectsSortMode.None);
            if (existing.Length > 0)
            {
                ThreatBaseAI chosen = existing[_nextThreatIndex % existing.Length];
                _nextThreatIndex++;
                chosen.transform.position = spawnPos;
                SetStatus($"Телепорт угрозы рядом: {chosen.gameObject.name}");
            }
            else
            {
                SetStatus("На сцене нет угроз (настройте threatPrefabs).");
            }
        }

        private void AddRubles500()
        {
            if (ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.DebugAddRublesServerRpc(500);
                SetStatus("+500 ₽ добавлено в кассу и квоту!");
            }
            else
            {
                SetStatus("ShiftCycleManager не найден на сцене.");
            }
        }

        private void TeleportToZone(int zoneIndex)
        {
            if (zoneIndex < 0 || zoneIndex >= SixZones.Length)
            {
                return;
            }

            FirstPersonPlayerController player = FindLocalPlayer();
            if (player == null)
            {
                SetStatus("Локальный игрок не найден.");
                return;
            }

            ZoneTeleportPoint zone = SixZones[zoneIndex];
            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            player.transform.position = zone.WorldPos;
            if (cc != null) cc.enabled = true;

            SetStatus($"Телепорт: {zone.Label} ({zone.WorldPos.x:F0}, {zone.WorldPos.z:F0})");
        }

        private void ToggleGodMode()
        {
            _godModeEnabled = !_godModeEnabled;
            FirstPersonPlayerController player = FindLocalPlayer();
            if (player != null)
            {
                PlayerHealthAndRagdoll health = player.GetComponent<PlayerHealthAndRagdoll>();
                if (health != null)
                {
                    health.IsGodMode = _godModeEnabled;
                }
            }

            if (_godModeButtonLabel != null)
            {
                _godModeButtonLabel.text = _godModeEnabled ? "Режим Бога: ВКЛ" : "Режим Бога: ВЫКЛ";
            }

            SetStatus(_godModeEnabled ? "Режим Бога активирован!" : "Режим Бога выключен.");
        }

        private void SetTimeScale(float scale)
        {
            Time.timeScale = Mathf.Clamp(scale, 0.1f, 20f);
            SetStatus($"Скорость времени: {Time.timeScale:F0}×");
        }

        private void CompleteShiftQuota()
        {
            if (ShiftCycleManager.Instance != null)
            {
                ShiftCycleManager.Instance.DebugCompleteQuotaServerRpc();
                SetStatus("Квота смены выполнена!");
            }
            else
            {
                SetStatus("ShiftCycleManager не найден.");
            }
        }

        private void StepSelectedFish(int delta)
        {
            ResolveDatabaseIfNeeded();
            if (gameDatabase == null || gameDatabase.fishes == null || gameDatabase.fishes.Count == 0)
            {
                return;
            }

            int count = gameDatabase.fishes.Count;
            _selectedFishIndex = (_selectedFishIndex + delta + count) % count;
            RefreshSelectedFishLabel();
        }

        private void RefreshSelectedFishLabel()
        {
            if (_selectedFishLabel == null)
            {
                return;
            }

            if (gameDatabase != null && gameDatabase.fishes != null && gameDatabase.fishes.Count > 0)
            {
                _selectedFishIndex = Mathf.Clamp(_selectedFishIndex, 0, gameDatabase.fishes.Count - 1);
                FishDataSO f = gameDatabase.fishes[_selectedFishIndex];
                _selectedFishLabel.text = f != null
                    ? $"[{_selectedFishIndex + 1}/{gameDatabase.fishes.Count}] {f.displayName}"
                    : "Пусто";
            }
            else
            {
                _selectedFishLabel.text = "Нет базы рыб";
            }
        }

        private void SetStatus(string msg)
        {
            if (_statusLabel != null)
            {
                _statusLabel.text = msg;
            }
            Debug.Log($"[DebugCheatMenuUI] {msg}");
        }

        private FirstPersonPlayerController FindLocalPlayer()
        {
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                return NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<FirstPersonPlayerController>();
            }

            return FindFirstObjectByType<FirstPersonPlayerController>();
        }

        private void ResolveDatabaseIfNeeded()
        {
            if (gameDatabase != null)
            {
                return;
            }

            if (ShopTerminalController.Instance != null && ShopTerminalController.Instance.Database != null)
            {
                gameDatabase = ShopTerminalController.Instance.Database;
            }
        }

        #endregion

        #region Pure uGUI Construction (ZERO OnGUI)

        private void BuildUguiPanel()
        {
            Canvas hostCanvas = GetComponentInParent<Canvas>();
            if (hostCanvas == null)
            {
                GameObject canvasObj = new GameObject("Canvas_DebugCheatMenu");
                canvasObj.transform.SetParent(transform, false);
                hostCanvas = canvasObj.AddComponent<Canvas>();
                hostCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                hostCanvas.sortingOrder = 500;
                CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                canvasObj.AddComponent<GraphicRaycaster>();
            }

            if (FindFirstObjectByType<EventSystem>() == null)
            {
                GameObject esObj = new GameObject("EventSystem");
                esObj.AddComponent<EventSystem>();
                esObj.AddComponent<StandaloneInputModule>();
            }

            _panelRoot = new GameObject("DebugCheatPanel");
            _panelRoot.transform.SetParent(hostCanvas.transform, false);

            RectTransform rt = _panelRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-20f, -20f);
            rt.sizeDelta = new Vector2(410f, 760f);

            Image bg = _panelRoot.AddComponent<Image>();
            bg.color = BgColor;

            VerticalLayoutGroup vlg = _panelRoot.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 12, 12);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;

            // Header
            CreateHeader(_panelRoot.transform, "ЗАО QA DEBUG MENU [F1]");

            // Fish Spawning Row
            CreateRow(_panelRoot.transform, out Transform fishRow);
            CreateButton(fishRow, "<", 42f, ButtonColor, () => StepSelectedFish(-1));
            _selectedFishLabel = CreateLabel(fishRow, "Выбор рыбы...", 14, TextAnchor.MiddleCenter);
            CreateButton(fishRow, ">", 42f, ButtonColor, () => StepSelectedFish(1));

            CreateRow(_panelRoot.transform, out Transform fishBtnRow);
            CreateButton(fishBtnRow, "Спавн выбранной", 0f, AccentColor, SpawnSelectedFishAtPlayer);
            CreateButton(fishBtnRow, "Случайная рыба", 0f, ButtonColor, SpawnRandomFishAtPlayer);

            // Threat & Economy Row
            CreateRow(_panelRoot.transform, out Transform ecoRow);
            CreateButton(ecoRow, "Спавн угрозы", 0f, ButtonColor, SpawnThreatNearby);
            CreateButton(ecoRow, "+500 ₽ в кассу", 0f, GreenColor, AddRubles500);

            // Quota & God Mode Row
            CreateRow(_panelRoot.transform, out Transform cheatRow);
            Button godBtn = CreateButton(cheatRow, "Режим Бога: ВЫКЛ", 0f, ButtonColor, ToggleGodMode);
            _godModeButtonLabel = godBtn.GetComponentInChildren<Text>();
            CreateButton(cheatRow, "Закрыть квоту", 0f, GreenColor, CompleteShiftQuota);

            // Time Scale Row
            CreateLabel(_panelRoot.transform, "Скорость времени (Time.timeScale):", 13, TextAnchor.MiddleLeft);
            CreateRow(_panelRoot.transform, out Transform timeRow);
            CreateButton(timeRow, "1×", 0f, ButtonColor, () => SetTimeScale(1f));
            CreateButton(timeRow, "5×", 0f, ButtonColor, () => SetTimeScale(5f));
            CreateButton(timeRow, "15×", 0f, AccentColor, () => SetTimeScale(15f));

            // 6 Zones Teleport Grid (3 rows x 2 buttons)
            CreateLabel(_panelRoot.transform, "Телепорт по 6 зонам «Гнилого Затона»:", 13, TextAnchor.MiddleLeft);
            for (int r = 0; r < 3; r++)
            {
                CreateRow(_panelRoot.transform, out Transform zRow);
                int idxA = r * 2;
                int idxB = r * 2 + 1;
                CreateButton(zRow, SixZones[idxA].Label, 0f, ButtonColor, () => TeleportToZone(idxA));
                CreateButton(zRow, SixZones[idxB].Label, 0f, ButtonColor, () => TeleportToZone(idxB));
            }

            // Status footer
            _statusLabel = CreateLabel(_panelRoot.transform, "Готово. Нажмите [F1] чтобы скрыть.", 13, TextAnchor.MiddleLeft);
            _statusLabel.color = new Color(0.95f, 0.82f, 0.35f, 1f);
        }

        private void CreateHeader(Transform parent, string title)
        {
            GameObject obj = new GameObject("Header");
            obj.transform.SetParent(parent, false);
            LayoutElement le = obj.AddComponent<LayoutElement>();
            le.preferredHeight = 36f;

            Image img = obj.AddComponent<Image>();
            img.color = HeaderColor;

            GameObject txtObj = new GameObject("Title");
            txtObj.transform.SetParent(obj.transform, false);
            RectTransform rt = txtObj.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Text t = txtObj.AddComponent<Text>();
            t.font = _uiFont;
            t.text = title;
            t.fontSize = 16;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = AccentColor;
        }

        private void CreateRow(Transform parent, out Transform rowTransform)
        {
            GameObject row = new GameObject("Row");
            row.transform.SetParent(parent, false);
            LayoutElement le = row.AddComponent<LayoutElement>();
            le.preferredHeight = 36f;

            HorizontalLayoutGroup hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            rowTransform = row.transform;
        }

        private Button CreateButton(Transform parent, string label, float fixedWidth, Color bgColor, Action onClick)
        {
            GameObject btnObj = new GameObject($"Btn_{label}");
            btnObj.transform.SetParent(parent, false);

            LayoutElement le = btnObj.AddComponent<LayoutElement>();
            le.preferredHeight = 34f;
            if (fixedWidth > 0f)
            {
                le.preferredWidth = fixedWidth;
                le.flexibleWidth = 0f;
            }
            else
            {
                le.flexibleWidth = 1f;
            }

            Image img = btnObj.AddComponent<Image>();
            img.color = bgColor;

            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());

            GameObject txtObj = new GameObject("Text");
            txtObj.transform.SetParent(btnObj.transform, false);
            RectTransform rt = txtObj.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4f, 2f);
            rt.offsetMax = new Vector2(-4f, -2f);

            Text t = txtObj.AddComponent<Text>();
            t.font = _uiFont;
            t.text = label;
            t.fontSize = 14;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = TextColor;

            return btn;
        }

        private Text CreateLabel(Transform parent, string text, int fontSize, TextAnchor alignment)
        {
            GameObject obj = new GameObject("Label");
            obj.transform.SetParent(parent, false);
            LayoutElement le = obj.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            le.flexibleWidth = 1f;

            Text t = obj.AddComponent<Text>();
            t.font = _uiFont;
            t.text = text;
            t.fontSize = fontSize;
            t.alignment = alignment;
            t.color = TextColor;
            return t;
        }

        #endregion
    }
}

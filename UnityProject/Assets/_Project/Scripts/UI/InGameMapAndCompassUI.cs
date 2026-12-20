using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    [Serializable]
    public struct MapPoiEntry
    {
        public string id;
        public string displayName;
        public Vector3 worldPosition;
        public bool discoveredByDefault;
        public Color markerColor;
    }

    /// <summary>
    /// Pure uGUI (ZERO OnGUI) navigation HUD for «Гнилой Затон»:
    /// 1) Compact top compass tape (С / СВ / В / ЮВ / Ю / ЮЗ / З / СЗ) with live orange ZAO Pier
    ///    direction marker and distance in meters.
    /// 2) Smooth [M] full stylized map overlay (Map_GniloyZaton.png) with live local player arrow
    ///    (position + look yaw), all networked teammates, ZAO Pier, and discoverable POIs (< 25m).
    /// </summary>
    public class InGameMapAndCompassUI : MonoBehaviour
    {
        private struct CompassTick
        {
            public float angleDeg;
            public string label;
            public bool isMajor;
            public Text text;
            public RectTransform rect;
        }

        private struct PoiRuntimeMarker
        {
            public MapPoiEntry entry;
            public bool discovered;
            public RectTransform root;
            public Image icon;
            public Text label;
        }

        private struct TeammateMarker
        {
            public RectTransform root;
            public Image dot;
            public Text label;
        }

        private static readonly Color PanelBgColor = new Color(0.102f, 0.125f, 0.149f, 0.88f);   // #1A2026
        private static readonly Color PaperWhiteColor = new Color(0.937f, 0.925f, 0.902f, 1f);    // #EFECE6
        private static readonly Color ZaoOrangeColor = new Color(1.0f, 0.42f, 0.102f, 1f);        // #FF6B1A
        private static readonly Color ZaoYellowColor = new Color(0.949f, 0.788f, 0.141f, 1f);     // #F2C924
        private static readonly Color FriendCyanColor = new Color(0.224f, 0.941f, 0.847f, 1f);    // #39F0D8
        private static readonly Color QuotaGreenColor = new Color(0.388f, 0.831f, 0.443f, 1f);    // #63D471

        [Header("Map Texture & World Bounds")]
        [SerializeField] private Texture2D mapTexture;
        [SerializeField] private Vector2 worldBoundsMin = new Vector2(-160f, -40f);
        [SerializeField] private Vector2 worldBoundsMax = new Vector2(160f, 280f);
        [SerializeField] private Transform pierBaseTransform;
        [SerializeField] private Vector3 fallbackPierPosition = new Vector3(0f, 1.5f, -2f);

        [Header("Discovery Settings")]
        [SerializeField] private float poiDiscoveryRadius = 25f;
        [SerializeField] private List<MapPoiEntry> poiEntries = new List<MapPoiEntry>();

        [Header("Animation")]
        [SerializeField] private float mapFadeSpeed = 9f;

        /// <summary>
        /// Invoked whenever a new POI is discovered (id, displayName).
        /// </summary>
        public event Action<string, string> OnPoiDiscovered;

        /// <summary>
        /// True while the [M] stylized map overlay is open.
        /// </summary>
        public bool IsMapOpen => _isMapOpen;

        private InputAction _toggleMapAction;
        private InputAction _closeMapEscapeAction;

        private FirstPersonPlayerController _localPlayer;
        private readonly List<CompassTick> _compassTicks = new List<CompassTick>(8);
        private readonly List<PoiRuntimeMarker> _poiMarkers = new List<PoiRuntimeMarker>(8);
        private readonly List<TeammateMarker> _teammateMarkers = new List<TeammateMarker>(8);
        private readonly HashSet<string> _discoveredPoiIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private RectTransform _compassStripRect;
        private RectTransform _compassPierMarkerRect;
        private Text _compassPierDistanceText;
        private Text _compassHeadingText;

        private CanvasGroup _mapCanvasGroup;
        private RectTransform _mapPanelRect;
        private RectTransform _mapContentRect;
        private RawImage _mapRawImage;
        private RectTransform _playerArrowRect;
        private RectTransform _pierMapMarkerRect;
        private Text _mapCoordsText;

        private GameObject _discoveryBannerObj;
        private Text _discoveryBannerText;
        private float _discoveryBannerTimer;

        private bool _isMapOpen;
        private float _mapOpenBlend;
        private float _nextPlayerSearchTime;

        private Texture2D _arrowTex;
        private Sprite _arrowSprite;
        private Texture2D _dotTex;
        private Sprite _dotSprite;
        private Font _uiFont;

        private void Awake()
        {
            _toggleMapAction = new InputAction("ToggleMap", InputActionType.Button, "<Keyboard>/m");
            _closeMapEscapeAction = new InputAction("CloseMapEscape", InputActionType.Button, "<Keyboard>/escape");

            EnsureDefaultPoisIfEmpty();
            CreateProceduralSprites();
            BuildUguiHierarchy();
        }

        private void OnEnable()
        {
            _toggleMapAction?.Enable();
            _closeMapEscapeAction?.Enable();
        }

        private void OnDisable()
        {
            _toggleMapAction?.Disable();
            _closeMapEscapeAction?.Disable();
        }

        private void OnDestroy()
        {
            _toggleMapAction?.Dispose();
            _closeMapEscapeAction?.Dispose();

            if (_arrowSprite != null) Destroy(_arrowSprite);
            if (_arrowTex != null) Destroy(_arrowTex);
            if (_dotSprite != null) Destroy(_dotSprite);
            if (_dotTex != null) Destroy(_dotTex);
        }

        /// <summary>
        /// Configures the map texture, pier reference, and POI list (used by Step3MapBuilder).
        /// </summary>
        public void ConfigureMapData(
            Texture2D stylizedMapTex,
            Transform pierTransform,
            Vector2 boundsMin,
            Vector2 boundsMax,
            List<MapPoiEntry> pois)
        {
            mapTexture = stylizedMapTex;
            pierBaseTransform = pierTransform;
            worldBoundsMin = boundsMin;
            worldBoundsMax = boundsMax;

            if (pois != null && pois.Count > 0)
            {
                poiEntries = new List<MapPoiEntry>(pois);
            }

            if (_mapRawImage != null && mapTexture != null)
            {
                _mapRawImage.texture = mapTexture;
            }
        }

        /// <summary>
        /// Marks a POI as discovered on the [M] map and shows a discovery banner.
        /// </summary>
        public void DiscoverPoi(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || _discoveredPoiIds.Contains(id))
            {
                return;
            }

            _discoveredPoiIds.Add(id);
            string displayName = id;

            for (int i = 0; i < _poiMarkers.Count; i++)
            {
                PoiRuntimeMarker m = _poiMarkers[i];
                if (string.Equals(m.entry.id, id, StringComparison.OrdinalIgnoreCase))
                {
                    m.discovered = true;
                    displayName = string.IsNullOrEmpty(m.entry.displayName) ? id : m.entry.displayName;
                    if (m.root != null)
                    {
                        m.root.gameObject.SetActive(true);
                    }
                    _poiMarkers[i] = m;
                    break;
                }
            }

            ShowDiscoveryBanner($"ОТКРЫТА ТОЧКА: {displayName}");
            OnPoiDiscovered?.Invoke(id, displayName);
        }

        /// <summary>
        /// Checks whether a POI has been discovered.
        /// </summary>
        public bool IsPoiDiscovered(string id)
        {
            return !string.IsNullOrWhiteSpace(id) && _discoveredPoiIds.Contains(id);
        }

        /// <summary>
        /// Toggles the [M] map overlay open/closed.
        /// </summary>
        public void SetMapOpen(bool open)
        {
            _isMapOpen = open;
        }

        private MainMenuAndLobbyUI _mainMenuRef;

        private void Update()
        {
            if (_mainMenuRef == null)
            {
                _mainMenuRef = FindFirstObjectByType<MainMenuAndLobbyUI>();
            }
            bool menuVisible = _mainMenuRef != null && _mainMenuRef.IsMenuVisible;
            if (_compassStripRect != null && _compassStripRect.parent != null)
            {
                _compassStripRect.parent.gameObject.SetActive(!menuVisible);
            }
            if (menuVisible)
            {
                _isMapOpen = false;
                return;
            }

            HandleInput();
            ResolveLocalPlayer();
            UpdateCompass();
            CheckPoiProximityDiscovery();
            UpdateMapAnimationAndMarkers();
            UpdateDiscoveryBanner();
        }

        private void HandleInput()
        {
            if (_toggleMapAction != null && _toggleMapAction.WasPressedThisFrame())
            {
                _isMapOpen = !_isMapOpen;
            }
            else if (_isMapOpen && _closeMapEscapeAction != null && _closeMapEscapeAction.WasPressedThisFrame())
            {
                _isMapOpen = false;
            }
        }

        private void ResolveLocalPlayer()
        {
            if (_localPlayer != null && _localPlayer.isActiveAndEnabled)
            {
                return;
            }

            if (Time.unscaledTime < _nextPlayerSearchTime)
            {
                return;
            }

            _nextPlayerSearchTime = Time.unscaledTime + 0.5f;

            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                _localPlayer = NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<FirstPersonPlayerController>();
                if (_localPlayer != null)
                {
                    return;
                }
            }

            FirstPersonPlayerController[] players = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsLocalControlActive)
                {
                    _localPlayer = players[i];
                    return;
                }
            }
        }

        private Vector3 GetReferencePosition()
        {
            if (_localPlayer != null)
            {
                return _localPlayer.transform.position;
            }

            if (Camera.main != null)
            {
                return Camera.main.transform.position;
            }

            return Vector3.zero;
        }

        private float GetReferenceYawDegrees()
        {
            if (_localPlayer != null)
            {
                if (_localPlayer.PlayerCamera != null)
                {
                    return _localPlayer.PlayerCamera.transform.eulerAngles.y;
                }
                return _localPlayer.transform.eulerAngles.y;
            }

            if (Camera.main != null)
            {
                return Camera.main.transform.eulerAngles.y;
            }

            return 0f;
        }

        private Vector3 GetPierWorldPosition()
        {
            return pierBaseTransform != null ? pierBaseTransform.position : fallbackPierPosition;
        }

        private void UpdateCompass()
        {
            if (_compassStripRect == null)
            {
                return;
            }

            float yaw = Mathf.Repeat(GetReferenceYawDegrees(), 360f);
            float stripHalfWidth = _compassStripRect.rect.width * 0.5f;
            if (stripHalfWidth <= 1f)
            {
                stripHalfWidth = 220f;
            }

            const float visibleHalfAngleDeg = 95f;

            for (int i = 0; i < _compassTicks.Count; i++)
            {
                CompassTick tick = _compassTicks[i];
                float delta = Mathf.DeltaAngle(yaw, tick.angleDeg);
                bool visible = Mathf.Abs(delta) <= visibleHalfAngleDeg;
                if (tick.text != null)
                {
                    tick.text.enabled = visible;
                    if (visible)
                    {
                        float normX = delta / visibleHalfAngleDeg;
                        tick.rect.anchoredPosition = new Vector2(normX * (stripHalfWidth - 18f), 2f);
                        float edgeAlpha = 1f - Mathf.Clamp01((Mathf.Abs(normX) - 0.72f) / 0.28f);
                        Color c = tick.isMajor ? PaperWhiteColor : new Color(0.75f, 0.78f, 0.80f, 1f);
                        c.a = edgeAlpha;
                        tick.text.color = c;
                    }
                }
            }

            if (_compassHeadingText != null)
            {
                _compassHeadingText.text = $"{Mathf.RoundToInt(yaw):000}°";
            }

            // Orange ZAO Pier marker & distance
            Vector3 refPos = GetReferencePosition();
            Vector3 pierPos = GetPierWorldPosition();
            Vector2 toPier = new Vector2(pierPos.x - refPos.x, pierPos.z - refPos.z);
            float distMeters = toPier.magnitude;

            if (_compassPierDistanceText != null)
            {
                _compassPierDistanceText.text = $"ПРИЧАЛ ЗАО  {Mathf.RoundToInt(distMeters)} м";
            }

            if (_compassPierMarkerRect != null)
            {
                float pierAngleDeg = Mathf.Atan2(toPier.x, toPier.y) * Mathf.Rad2Deg;
                float deltaPier = Mathf.DeltaAngle(yaw, pierAngleDeg);
                float clampedNorm = Mathf.Clamp(deltaPier / visibleHalfAngleDeg, -1f, 1f);
                _compassPierMarkerRect.anchoredPosition = new Vector2(clampedNorm * (stripHalfWidth - 16f), -13f);
            }
        }

        private void CheckPoiProximityDiscovery()
        {
            if (_localPlayer == null)
            {
                return;
            }

            Vector3 p = _localPlayer.transform.position;
            float radiusSq = poiDiscoveryRadius * poiDiscoveryRadius;

            for (int i = 0; i < _poiMarkers.Count; i++)
            {
                PoiRuntimeMarker m = _poiMarkers[i];
                if (m.discovered)
                {
                    continue;
                }

                float dx = p.x - m.entry.worldPosition.x;
                float dz = p.z - m.entry.worldPosition.z;
                if (dx * dx + dz * dz <= radiusSq)
                {
                    DiscoverPoi(m.entry.id);
                }
            }
        }

        private void UpdateMapAnimationAndMarkers()
        {
            if (_mapCanvasGroup == null || _mapPanelRect == null)
            {
                return;
            }

            float target = _isMapOpen ? 1f : 0f;
            _mapOpenBlend = Mathf.MoveTowards(_mapOpenBlend, target, Time.unscaledDeltaTime * mapFadeSpeed);

            bool active = _mapOpenBlend > 0.005f;
            if (_mapPanelRect.gameObject.activeSelf != active)
            {
                _mapPanelRect.gameObject.SetActive(active);
            }

            if (!active)
            {
                return;
            }

            _mapCanvasGroup.alpha = _mapOpenBlend;
            _mapCanvasGroup.blocksRaycasts = _isMapOpen;
            float scale = Mathf.Lerp(0.92f, 1.0f, _mapOpenBlend);
            _mapPanelRect.localScale = new Vector3(scale, scale, 1f);

            // Position ZAO Pier marker
            if (_pierMapMarkerRect != null)
            {
                _pierMapMarkerRect.anchoredPosition = WorldToMapAnchoredPos(GetPierWorldPosition());
            }

            // Position local player arrow (position + look direction)
            Vector3 playerPos = GetReferencePosition();
            float playerYaw = GetReferenceYawDegrees();
            if (_playerArrowRect != null)
            {
                _playerArrowRect.anchoredPosition = WorldToMapAnchoredPos(playerPos);
                _playerArrowRect.localRotation = Quaternion.Euler(0f, 0f, -playerYaw);
            }

            if (_mapCoordsText != null)
            {
                _mapCoordsText.text = $"X: {playerPos.x:F0} м   Z: {playerPos.z:F0} м   |   Открыто POI: {_discoveredPoiIds.Count}/{_poiMarkers.Count}   |   [M] Закрыть";
            }

            // Position all discovered POI markers
            for (int i = 0; i < _poiMarkers.Count; i++)
            {
                PoiRuntimeMarker m = _poiMarkers[i];
                if (m.root != null && m.discovered)
                {
                    m.root.anchoredPosition = WorldToMapAnchoredPos(m.entry.worldPosition);
                }
            }

            UpdateTeammateMarkers();
        }

        private void UpdateTeammateMarkers()
        {
            if (_mapContentRect == null)
            {
                return;
            }

            FirstPersonPlayerController[] allPlayers = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            int usedCount = 0;

            for (int i = 0; i < allPlayers.Length; i++)
            {
                FirstPersonPlayerController p = allPlayers[i];
                if (p == null || p == _localPlayer)
                {
                    continue;
                }

                TeammateMarker marker = GetOrCreateTeammateMarker(usedCount);
                marker.root.gameObject.SetActive(true);
                marker.root.anchoredPosition = WorldToMapAnchoredPos(p.transform.position);

                string label = ResolveTeammateName(p, usedCount);
                if (marker.label != null)
                {
                    marker.label.text = label;
                }

                usedCount++;
            }

            for (int i = usedCount; i < _teammateMarkers.Count; i++)
            {
                if (_teammateMarkers[i].root != null)
                {
                    _teammateMarkers[i].root.gameObject.SetActive(false);
                }
            }
        }

        private static string ResolveTeammateName(FirstPersonPlayerController player, int fallbackIndex)
        {
            if (player.IsSpawned && PlayerNetworkRegistry.Instance != null &&
                PlayerNetworkRegistry.Instance.TryGetEntry(player.OwnerClientId, out PlayerRosterEntry entry))
            {
                string n = entry.PlayerName.ToString();
                if (!string.IsNullOrWhiteSpace(n))
                {
                    return n;
                }

                return PlayerNetworkRegistry.GetCharacterDisplayName(entry.CharacterIndex);
            }

            return $"Друг #{fallbackIndex + 1}";
        }

        private Vector2 WorldToMapAnchoredPos(Vector3 worldPos)
        {
            if (_mapContentRect == null)
            {
                return Vector2.zero;
            }

            float u = Mathf.InverseLerp(worldBoundsMin.x, worldBoundsMax.x, worldPos.x);
            float v = Mathf.InverseLerp(worldBoundsMin.y, worldBoundsMax.y, worldPos.z);
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);

            Rect r = _mapContentRect.rect;
            float x = (u - 0.5f) * r.width;
            float y = (v - 0.5f) * r.height;
            return new Vector2(x, y);
        }

        private void ShowDiscoveryBanner(string message)
        {
            if (_discoveryBannerObj == null || _discoveryBannerText == null)
            {
                return;
            }

            _discoveryBannerText.text = message;
            _discoveryBannerObj.SetActive(true);
            _discoveryBannerTimer = 3.5f;
        }

        private void UpdateDiscoveryBanner()
        {
            if (_discoveryBannerTimer > 0f)
            {
                _discoveryBannerTimer -= Time.unscaledDeltaTime;
                if (_discoveryBannerTimer <= 0f && _discoveryBannerObj != null)
                {
                    _discoveryBannerObj.SetActive(false);
                }
            }
        }

        private void EnsureDefaultPoisIfEmpty()
        {
            if (poiEntries != null && poiEntries.Count > 0)
            {
                return;
            }

            poiEntries = new List<MapPoiEntry>
            {
                new MapPoiEntry
                {
                    id = "poi_kazanka_404",
                    displayName = "Казанка-404 (POI #1)",
                    worldPosition = new Vector3(-75f, 0f, 45f),
                    discoveredByDefault = false,
                    markerColor = ZaoYellowColor
                },
                new MapPoiEntry
                {
                    id = "poi_zao_warehouse",
                    displayName = "Склад ЗАО (POI #2)",
                    worldPosition = new Vector3(88f, 0f, 56f),
                    discoveredByDefault = false,
                    markerColor = ZaoYellowColor
                },
                new MapPoiEntry
                {
                    id = "poi_barge",
                    displayName = "Баржа Бухгалтерии",
                    worldPosition = new Vector3(-58f, 0f, 135f),
                    discoveredByDefault = false,
                    markerColor = new Color(0.95f, 0.55f, 0.25f, 1f)
                },
                new MapPoiEntry
                {
                    id = "poi_swamp_cave",
                    displayName = "Пещера / Слив-1998 (POI #3)",
                    worldPosition = new Vector3(68f, 0f, 148f),
                    discoveredByDefault = false,
                    markerColor = ZaoYellowColor
                },
                new MapPoiEntry
                {
                    id = "poi_deep_pit",
                    displayName = "Глубокая Яма (Омут)",
                    worldPosition = new Vector3(4f, 0f, 155f),
                    discoveredByDefault = false,
                    markerColor = new Color(0.91f, 0.18f, 0.23f, 1f)
                }
            };
        }

        private void CreateProceduralSprites()
        {
            // 1. Directional Player Arrow (32x32 crisp chevron pointing UP = +Z North)
            const int arrowSize = 32;
            _arrowTex = new Texture2D(arrowSize, arrowSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color clear = new Color(0f, 0f, 0f, 0f);
            Color fill = QuotaGreenColor;
            Color outline = new Color(0.08f, 0.10f, 0.12f, 1f);

            for (int y = 0; y < arrowSize; y++)
            {
                float ny = (y + 0.5f) / arrowSize; // 0 bottom .. 1 top
                for (int x = 0; x < arrowSize; x++)
                {
                    float nx = ((x + 0.5f) / arrowSize) * 2f - 1f; // -1 .. +1
                    float halfWidth = Mathf.Lerp(0.72f, 0.0f, (ny - 0.12f) / 0.80f);
                    bool inTriangle = ny >= 0.12f && ny <= 0.92f && Mathf.Abs(nx) <= halfWidth;
                    bool inNotch = ny < 0.30f && Mathf.Abs(nx) < (0.30f - ny) * 1.4f;

                    if (inTriangle && !inNotch)
                    {
                        bool nearEdge = Mathf.Abs(nx) > halfWidth - 0.11f || ny < 0.19f;
                        _arrowTex.SetPixel(x, y, nearEdge ? outline : fill);
                    }
                    else
                    {
                        _arrowTex.SetPixel(x, y, clear);
                    }
                }
            }
            _arrowTex.Apply();
            _arrowSprite = Sprite.Create(_arrowTex, new Rect(0, 0, arrowSize, arrowSize), new Vector2(0.5f, 0.5f), 100f);

            // 2. Circle Marker Dot (24x24)
            const int dotSize = 24;
            _dotTex = new Texture2D(dotSize, dotSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < dotSize; y++)
            {
                float dy = ((y + 0.5f) / dotSize) * 2f - 1f;
                for (int x = 0; x < dotSize; x++)
                {
                    float dx = ((x + 0.5f) / dotSize) * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r <= 0.72f)
                    {
                        _dotTex.SetPixel(x, y, Color.white);
                    }
                    else if (r <= 0.92f)
                    {
                        _dotTex.SetPixel(x, y, new Color(0.1f, 0.12f, 0.14f, 0.95f));
                    }
                    else
                    {
                        _dotTex.SetPixel(x, y, clear);
                    }
                }
            }
            _dotTex.Apply();
            _dotSprite = Sprite.Create(_dotTex, new Rect(0, 0, dotSize, dotSize), new Vector2(0.5f, 0.5f), 100f);
        }

        private void BuildUguiHierarchy()
        {
            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_uiFont == null)
            {
                _uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }

            Transform canvasParent = transform;
            if (GetComponentInParent<Canvas>() == null)
            {
                GameObject canvasObj = new GameObject("MapAndCompassCanvas");
                canvasObj.transform.SetParent(transform, false);
                Canvas c = canvasObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 25;
                CanvasScaler cs = canvasObj.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920f, 1080f);
                canvasObj.AddComponent<GraphicRaycaster>();
                canvasParent = canvasObj.transform;
            }

            BuildTopCompassBar(canvasParent);
            BuildDiscoveryBanner(canvasParent);
            BuildMapOverlay(canvasParent);
        }

        private void BuildTopCompassBar(Transform parent)
        {
            GameObject root = new GameObject("TopCompassBar");
            root.transform.SetParent(parent, false);
            RectTransform rt = root.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -14f);
            rt.sizeDelta = new Vector2(460f, 54f);

            Image bg = root.AddComponent<Image>();
            bg.color = PanelBgColor;
            bg.raycastTarget = false;

            // Top thin ZAO orange accent border
            GameObject accent = new GameObject("AccentLine");
            accent.transform.SetParent(root.transform, false);
            RectTransform art = accent.AddComponent<RectTransform>();
            art.anchorMin = new Vector2(0f, 1f);
            art.anchorMax = new Vector2(1f, 1f);
            art.pivot = new Vector2(0.5f, 1f);
            art.sizeDelta = new Vector2(0f, 3f);
            Image accentImg = accent.AddComponent<Image>();
            accentImg.color = ZaoOrangeColor;
            accentImg.raycastTarget = false;

            // Clipped compass strip
            GameObject stripObj = new GameObject("CompassStrip");
            stripObj.transform.SetParent(root.transform, false);
            _compassStripRect = stripObj.AddComponent<RectTransform>();
            _compassStripRect.anchorMin = new Vector2(0f, 0f);
            _compassStripRect.anchorMax = new Vector2(1f, 1f);
            _compassStripRect.offsetMin = new Vector2(12f, 4f);
            _compassStripRect.offsetMax = new Vector2(-12f, -4f);
            stripObj.AddComponent<RectMask2D>();

            string[] labels = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };
            for (int i = 0; i < labels.Length; i++)
            {
                bool isMajor = (i % 2 == 0);
                GameObject tickObj = new GameObject($"Tick_{labels[i]}");
                tickObj.transform.SetParent(_compassStripRect, false);
                RectTransform trt = tickObj.AddComponent<RectTransform>();
                trt.anchorMin = new Vector2(0.5f, 0.5f);
                trt.anchorMax = new Vector2(0.5f, 0.5f);
                trt.sizeDelta = new Vector2(44f, 24f);

                Text txt = tickObj.AddComponent<Text>();
                txt.font = _uiFont;
                txt.text = labels[i];
                txt.fontSize = isMajor ? 18 : 14;
                txt.fontStyle = isMajor ? FontStyle.Bold : FontStyle.Normal;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.color = PaperWhiteColor;
                txt.raycastTarget = false;

                _compassTicks.Add(new CompassTick
                {
                    angleDeg = i * 45f,
                    label = labels[i],
                    isMajor = isMajor,
                    text = txt,
                    rect = trt
                });
            }

            // Orange ZAO Pier marker on the compass strip
            GameObject pierMarker = new GameObject("CompassPierMarker");
            pierMarker.transform.SetParent(_compassStripRect, false);
            _compassPierMarkerRect = pierMarker.AddComponent<RectTransform>();
            _compassPierMarkerRect.anchorMin = new Vector2(0.5f, 0.5f);
            _compassPierMarkerRect.anchorMax = new Vector2(0.5f, 0.5f);
            _compassPierMarkerRect.sizeDelta = new Vector2(14f, 14f);
            Image pierIcon = pierMarker.AddComponent<Image>();
            pierIcon.sprite = _dotSprite;
            pierIcon.color = ZaoOrangeColor;
            pierIcon.raycastTarget = false;

            // Center lubber needle
            GameObject needle = new GameObject("CenterNeedle");
            needle.transform.SetParent(root.transform, false);
            RectTransform nrt = needle.AddComponent<RectTransform>();
            nrt.anchorMin = new Vector2(0.5f, 1f);
            nrt.anchorMax = new Vector2(0.5f, 1f);
            nrt.pivot = new Vector2(0.5f, 1f);
            nrt.anchoredPosition = new Vector2(0f, -3f);
            nrt.sizeDelta = new Vector2(2f, 12f);
            Image nImg = needle.AddComponent<Image>();
            nImg.color = ZaoYellowColor;
            nImg.raycastTarget = false;

            // Bottom sub-bar: Pier distance + Heading + [M] hint
            GameObject subBar = new GameObject("CompassSubInfo");
            subBar.transform.SetParent(root.transform, false);
            RectTransform srt = subBar.AddComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.5f, 0f);
            srt.anchorMax = new Vector2(0.5f, 0f);
            srt.pivot = new Vector2(0.5f, 1f);
            srt.anchoredPosition = new Vector2(0f, -2f);
            srt.sizeDelta = new Vector2(460f, 24f);

            Image subBg = subBar.AddComponent<Image>();
            subBg.color = new Color(0.08f, 0.10f, 0.12f, 0.78f);
            subBg.raycastTarget = false;

            _compassPierDistanceText = CreateLabel(subBar.transform, "PierDistLabel", "ПРИЧАЛ ЗАО  0 м", 13, ZaoOrangeColor, TextAnchor.MiddleLeft);
            _compassPierDistanceText.fontStyle = FontStyle.Bold;
            RectTransform pdrt = _compassPierDistanceText.rectTransform;
            pdrt.anchorMin = new Vector2(0f, 0f);
            pdrt.anchorMax = new Vector2(0.55f, 1f);
            pdrt.offsetMin = new Vector2(10f, 0f);
            pdrt.offsetMax = Vector2.zero;

            _compassHeadingText = CreateLabel(subBar.transform, "HeadingLabel", "000°", 13, PaperWhiteColor, TextAnchor.MiddleCenter);
            RectTransform hrt = _compassHeadingText.rectTransform;
            hrt.anchorMin = new Vector2(0.45f, 0f);
            hrt.anchorMax = new Vector2(0.65f, 1f);
            hrt.offsetMin = Vector2.zero;
            hrt.offsetMax = Vector2.zero;

            Text mapHint = CreateLabel(subBar.transform, "MapKeyHint", "[M] Карта", 13, ZaoYellowColor, TextAnchor.MiddleRight);
            RectTransform mhrt = mapHint.rectTransform;
            mhrt.anchorMin = new Vector2(0.65f, 0f);
            mhrt.anchorMax = new Vector2(1f, 1f);
            mhrt.offsetMin = Vector2.zero;
            mhrt.offsetMax = new Vector2(-10f, 0f);
        }

        private void BuildDiscoveryBanner(Transform parent)
        {
            _discoveryBannerObj = new GameObject("PoiDiscoveryBanner");
            _discoveryBannerObj.transform.SetParent(parent, false);
            RectTransform rt = _discoveryBannerObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -104f);
            rt.sizeDelta = new Vector2(480f, 40f);

            Image bg = _discoveryBannerObj.AddComponent<Image>();
            bg.color = new Color(0.11f, 0.14f, 0.17f, 0.92f);
            bg.raycastTarget = false;

            _discoveryBannerText = CreateLabel(_discoveryBannerObj.transform, "BannerText", "", 17, ZaoYellowColor, TextAnchor.MiddleCenter);
            _discoveryBannerText.fontStyle = FontStyle.Bold;
            StretchFull(_discoveryBannerText.rectTransform);
            _discoveryBannerObj.SetActive(false);
        }

        private void BuildMapOverlay(Transform parent)
        {
            GameObject panelObj = new GameObject("StylizedMapOverlay");
            panelObj.transform.SetParent(parent, false);
            _mapPanelRect = panelObj.AddComponent<RectTransform>();
            _mapPanelRect.anchorMin = new Vector2(0.5f, 0.5f);
            _mapPanelRect.anchorMax = new Vector2(0.5f, 0.5f);
            _mapPanelRect.pivot = new Vector2(0.5f, 0.5f);
            _mapPanelRect.sizeDelta = new Vector2(780f, 830f);

            _mapCanvasGroup = panelObj.AddComponent<CanvasGroup>();
            _mapCanvasGroup.alpha = 0f;
            _mapCanvasGroup.blocksRaycasts = false;

            Image frameBg = panelObj.AddComponent<Image>();
            frameBg.color = new Color(0.09f, 0.11f, 0.13f, 0.95f);

            // Header bar
            GameObject header = new GameObject("MapHeader");
            header.transform.SetParent(panelObj.transform, false);
            RectTransform hrt = header.AddComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0f, 1f);
            hrt.anchorMax = new Vector2(1f, 1f);
            hrt.pivot = new Vector2(0.5f, 1f);
            hrt.sizeDelta = new Vector2(0f, 44f);
            Image hbg = header.AddComponent<Image>();
            hbg.color = new Color(0.14f, 0.17f, 0.20f, 1f);

            Text title = CreateLabel(header.transform, "MapTitle", "ЗАО «ПОСЛЕДНИЙ УЛОВ» — КАРТА «ГНИЛОЙ ЗАТОН» (320 × 320 м)", 18, PaperWhiteColor, TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            StretchFull(title.rectTransform);

            // Map image container
            GameObject contentObj = new GameObject("MapImageContainer");
            contentObj.transform.SetParent(panelObj.transform, false);
            _mapContentRect = contentObj.AddComponent<RectTransform>();
            _mapContentRect.anchorMin = new Vector2(0.5f, 0.5f);
            _mapContentRect.anchorMax = new Vector2(0.5f, 0.5f);
            _mapContentRect.pivot = new Vector2(0.5f, 0.5f);
            _mapContentRect.anchoredPosition = new Vector2(0f, -2f);
            _mapContentRect.sizeDelta = new Vector2(736f, 736f);

            _mapRawImage = contentObj.AddComponent<RawImage>();
            _mapRawImage.texture = mapTexture;
            _mapRawImage.color = mapTexture != null ? Color.white : new Color(0.18f, 0.28f, 0.26f, 1f);

            // ZAO Pier Base Marker
            _pierMapMarkerRect = CreateMapMarker(_mapContentRect, "Marker_PierBase", "Причал ЗАО", ZaoOrangeColor, 18f);

            // Discoverable POI Markers
            _poiMarkers.Clear();
            for (int i = 0; i < poiEntries.Count; i++)
            {
                MapPoiEntry poi = poiEntries[i];
                Color c = poi.markerColor.a > 0.01f ? poi.markerColor : ZaoYellowColor;
                RectTransform mRect = CreateMapMarker(_mapContentRect, $"Marker_POI_{poi.id}", poi.displayName, c, 15f);
                bool discovered = poi.discoveredByDefault;
                if (discovered)
                {
                    _discoveredPoiIds.Add(poi.id);
                }

                mRect.gameObject.SetActive(discovered);
                _poiMarkers.Add(new PoiRuntimeMarker
                {
                    entry = poi,
                    discovered = discovered,
                    root = mRect,
                    icon = mRect.GetComponent<Image>(),
                    label = mRect.GetComponentInChildren<Text>()
                });
            }

            // Local Player Directional Arrow (rendered on top of POIs)
            GameObject arrowObj = new GameObject("LocalPlayerArrow");
            arrowObj.transform.SetParent(_mapContentRect, false);
            _playerArrowRect = arrowObj.AddComponent<RectTransform>();
            _playerArrowRect.anchorMin = new Vector2(0.5f, 0.5f);
            _playerArrowRect.anchorMax = new Vector2(0.5f, 0.5f);
            _playerArrowRect.sizeDelta = new Vector2(26f, 26f);
            Image arrowImg = arrowObj.AddComponent<Image>();
            arrowImg.sprite = _arrowSprite;
            arrowImg.color = Color.white;
            arrowImg.raycastTarget = false;

            // Footer bar with live coordinates & legend
            GameObject footer = new GameObject("MapFooter");
            footer.transform.SetParent(panelObj.transform, false);
            RectTransform frt = footer.AddComponent<RectTransform>();
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(1f, 0f);
            frt.pivot = new Vector2(0.5f, 0f);
            frt.sizeDelta = new Vector2(0f, 38f);
            Image fbg = footer.AddComponent<Image>();
            fbg.color = new Color(0.12f, 0.15f, 0.18f, 1f);

            _mapCoordsText = CreateLabel(footer.transform, "MapCoordsText", "X: 0 м   Z: 0 м   |   [M] Закрыть", 14, PaperWhiteColor, TextAnchor.MiddleCenter);
            StretchFull(_mapCoordsText.rectTransform);

            panelObj.SetActive(false);
        }

        private RectTransform CreateMapMarker(Transform parent, string objName, string labelText, Color color, float dotSize)
        {
            GameObject markerObj = new GameObject(objName);
            markerObj.transform.SetParent(parent, false);
            RectTransform rt = markerObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(dotSize, dotSize);

            Image dot = markerObj.AddComponent<Image>();
            dot.sprite = _dotSprite;
            dot.color = color;
            dot.raycastTarget = false;

            GameObject lblBg = new GameObject("LabelBg");
            lblBg.transform.SetParent(markerObj.transform, false);
            RectTransform lbrt = lblBg.AddComponent<RectTransform>();
            lbrt.anchorMin = new Vector2(0.5f, 0f);
            lbrt.anchorMax = new Vector2(0.5f, 0f);
            lbrt.pivot = new Vector2(0.5f, 1f);
            lbrt.anchoredPosition = new Vector2(0f, -3f);
            lbrt.sizeDelta = new Vector2(170f, 20f);
            Image bgImg = lblBg.AddComponent<Image>();
            bgImg.color = new Color(0.08f, 0.10f, 0.12f, 0.80f);
            bgImg.raycastTarget = false;

            Text lbl = CreateLabel(lblBg.transform, "Label", labelText, 12, PaperWhiteColor, TextAnchor.MiddleCenter);
            lbl.fontStyle = FontStyle.Bold;
            StretchFull(lbl.rectTransform);

            return rt;
        }

        private TeammateMarker GetOrCreateTeammateMarker(int index)
        {
            while (_teammateMarkers.Count <= index)
            {
                RectTransform rt = CreateMapMarker(_mapContentRect, $"TeammateMarker_{_teammateMarkers.Count}", "Друг", FriendCyanColor, 14f);
                _teammateMarkers.Add(new TeammateMarker
                {
                    root = rt,
                    dot = rt.GetComponent<Image>(),
                    label = rt.GetComponentInChildren<Text>()
                });
            }

            return _teammateMarkers[index];
        }

        private Text CreateLabel(Transform parent, string objName, string text, int fontSize, Color color, TextAnchor alignment)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            Text t = go.AddComponent<Text>();
            t.font = _uiFont;
            t.text = text;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = alignment;
            t.raycastTarget = false;
            return t;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}

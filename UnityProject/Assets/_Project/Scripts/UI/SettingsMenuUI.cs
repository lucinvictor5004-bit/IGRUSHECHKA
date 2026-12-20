using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// 100% Pure Adaptive uGUI Settings Modal (ZERO OnGUI) with 4 tabs:
    /// Графика, Звук, Управление, Интерфейс.
    /// Every setting applies immediately, persists to PlayerPrefs (and SaveProgressManager),
    /// and automatically reloads on startup via ApplySavedSettings().
    /// </summary>
    public class SettingsMenuUI : MonoBehaviour
    {
        public static SettingsMenuUI Instance { get; private set; }

        private const string PrefResW = "ZAO_ResW";
        private const string PrefResH = "ZAO_ResH";
        private const string PrefFullscreen = "ZAO_Fullscreen";
        private const string PrefFpsCap = "ZAO_FpsCap";
        private const string PrefFov = "ZAO_FOV";
        private const string PrefHeadbob = "ZAO_Headbob";
        private const string PrefSens = "ZAO_MouseSens";
        private const string PrefInvertY = "ZAO_InvertY";
        private const string PrefMicDevice = "ZAO_MicDevice";
        private const string PrefPushToTalk = "ZAO_PushToTalk";

        private static readonly int[] FpsCaps = { 30, 60, 120, 144, -1 };
        private static readonly string[] FpsCapLabels = { "30 FPS", "60 FPS", "120 FPS", "144 FPS", "Без лимита" };

        private sealed class KeybindRow
        {
            public string id;
            public string displayName;
            public Key defaultKey;
            public Key currentKey;
            public Text buttonLabel;
            public Button button;
        }

        public bool IsOpen { get; private set; }
        public event Action<bool> OnOpenStateChanged;

        private Canvas _canvas;
        private CanvasGroup _canvasGroup;
        private RectTransform _modalRect;
        private Button _closeButton;
        private float _openBlend;

        // Tabs
        private readonly GameObject[] _tabPages = new GameObject[4];
        private readonly Image[] _tabAccents = new Image[4];
        private readonly Image[] _tabBgs = new Image[4];
        private int _activeTab;

        // Graphics state & widgets
        private readonly List<Vector2Int> _resolutions = new List<Vector2Int>();
        private int _resIndex;
        private bool _fullscreen = true;
        private int _fpsCapIndex = 1; // 60 default
        private float _fov = 82f;
        private bool _headbob = true;
        private Text _resValueText;
        private Text _windowModeText;
        private Text _fpsCapText;
        private Text _fovValueText;
        private Slider _fovSlider;
        private Toggle _vsyncToggle;
        private Toggle _headbobToggle;
        private readonly Button[] _presetButtons = new Button[3];

        // Audio state & widgets
        private Slider _masterSlider;
        private Slider _musicSlider;
        private Slider _sfxSlider;
        private Slider _voiceSlider;
        private Text _masterValText;
        private Text _musicValText;
        private Text _sfxValText;
        private Text _voiceValText;
        private readonly List<string> _micDevices = new List<string>();
        private int _micIndex;
        private Text _micValueText;
        private Toggle _pttToggle;

        // Controls state & widgets
        private float _sensitivity = 1.0f;
        private bool _invertY;
        private Slider _sensSlider;
        private Text _sensValText;
        private Toggle _invertYToggle;
        private readonly List<KeybindRow> _keybindRows = new List<KeybindRow>(6);
        private KeybindRow _capturingRow;

        // Interface state & widgets
        private float _hudScale = 1.0f;
        private bool _subtitles = true;
        private Slider _hudScaleSlider;
        private Text _hudScaleValText;
        private Toggle _subtitlesToggle;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }

            PopulateResolutions();
            PopulateMicDevices();
            BuildKeybindDefinitions();
            BuildUguiHierarchy();
            LoadStateFromPrefs();
            RefreshAllWidgets();
            ApplySavedSettings();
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

            if (IsOpen && _capturingRow != null)
            {
                PollKeyCapture();
            }
        }

        #region Public API

        public void SetOpen(bool open)
        {
            if (IsOpen == open)
            {
                return;
            }

            IsOpen = open;
            _capturingRow = null;

            if (open)
            {
                LoadStateFromPrefs();
                RefreshAllWidgets();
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
                RefreshKeybindLabels();
            }

            OnOpenStateChanged?.Invoke(IsOpen);
        }

        /// <summary>
        /// Reloads all persisted settings from PlayerPrefs and applies them immediately.
        /// Safe to call at startup or after a new player spawns.
        /// </summary>
        public static void ApplySavedSettings()
        {
            // Graphics: VSync & FPS cap
            int fpsCap = PlayerPrefs.GetInt(PrefFpsCap, 60);
            Application.targetFrameRate = fpsCap;

            if (GraphicsPresetManager.Instance != null)
            {
                GraphicsPresetManager.Instance.LoadAndApplySavedSettings();
            }

            // FOV, Headbob, Sensitivity, InvertY -> local player(s)
            float fov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefFov, 82f), 60f, 110f);
            bool headbob = PlayerPrefs.GetInt(PrefHeadbob, 1) == 1;
            float sens = Mathf.Clamp(PlayerPrefs.GetFloat(PrefSens, 1.0f), 0.2f, 3.0f);
            bool invertY = PlayerPrefs.GetInt(PrefInvertY, 0) == 1;

            FirstPersonPlayerController[] players = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsLocalControlActive)
                {
                    players[i].SetSensitivity(sens * 0.14f, 135f * sens, invertY);
                    players[i].SetFieldOfView(fov);
                    players[i].SetHeadbobEnabled(headbob);
                }
            }

            // Audio
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.LoadVolumeSettings();
            }

            // Interface
            float hudScale = Mathf.Clamp(PlayerPrefs.GetFloat(GameHudUI.PrefKeyHudScale, 1.0f), 0.75f, 1.25f);
            bool subs = PlayerPrefs.GetInt(GameHudUI.PrefKeySubtitles, 1) == 1;
            if (GameHudUI.Instance != null)
            {
                GameHudUI.Instance.ApplyHudScale(hudScale);
                GameHudUI.Instance.SetSubtitlesEnabled(subs);
            }
        }

        /// <summary>
        /// Reads a saved keybind from PlayerPrefs (ZAO_Bind_&lt;actionId&gt;).
        /// </summary>
        public static Key GetBoundKey(string actionId, Key fallback)
        {
            string saved = PlayerPrefs.GetString("ZAO_Bind_" + actionId, string.Empty);
            if (!string.IsNullOrEmpty(saved) && Enum.TryParse(saved, out Key parsed))
            {
                return parsed;
            }
            return fallback;
        }

        #endregion

        #region State & Persistence

        private void PopulateResolutions()
        {
            _resolutions.Clear();
            _resolutions.Add(new Vector2Int(1280, 720));
            _resolutions.Add(new Vector2Int(1920, 1080));
            _resolutions.Add(new Vector2Int(2560, 1440));
            _resolutions.Add(new Vector2Int(3440, 1440));

            int natW = Display.main != null ? Display.main.systemWidth : Screen.currentResolution.width;
            int natH = Display.main != null ? Display.main.systemHeight : Screen.currentResolution.height;
            if (natW > 0 && natH > 0)
            {
                Vector2Int native = new Vector2Int(natW, natH);
                if (!_resolutions.Contains(native))
                {
                    _resolutions.Add(native);
                }
            }
        }

        private void PopulateMicDevices()
        {
            _micDevices.Clear();
            _micDevices.Add("По умолчанию");
            try
            {
                string[] devs = Microphone.devices;
                if (devs != null)
                {
                    for (int i = 0; i < devs.Length; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(devs[i]))
                        {
                            _micDevices.Add(devs[i]);
                        }
                    }
                }
            }
            catch
            {
                // Ignore if microphone API is unavailable
            }
        }

        private void BuildKeybindDefinitions()
        {
            _keybindRows.Clear();
            _keybindRows.Add(new KeybindRow { id = "Interact", displayName = "Взаимодействие", defaultKey = Key.E });
            _keybindRows.Add(new KeybindRow { id = "Sprint", displayName = "Рывок (Спринт)", defaultKey = Key.LeftShift });
            _keybindRows.Add(new KeybindRow { id = "Crouch", displayName = "Присед", defaultKey = Key.LeftCtrl });
            _keybindRows.Add(new KeybindRow { id = "Map", displayName = "Карта Затона", defaultKey = Key.M });
            _keybindRows.Add(new KeybindRow { id = "Shove", displayName = "Толкнуть коллегу", defaultKey = Key.Q });
            _keybindRows.Add(new KeybindRow { id = "Emote", displayName = "Эмоция / Помахать", defaultKey = Key.Digit5 });
        }

        private void LoadStateFromPrefs()
        {
            int curW = PlayerPrefs.GetInt(PrefResW, Screen.width);
            int curH = PlayerPrefs.GetInt(PrefResH, Screen.height);
            _resIndex = 1; // 1920x1080 fallback
            for (int i = 0; i < _resolutions.Count; i++)
            {
                if (_resolutions[i].x == curW && _resolutions[i].y == curH)
                {
                    _resIndex = i;
                    break;
                }
            }

            _fullscreen = PlayerPrefs.GetInt(PrefFullscreen, Screen.fullScreen ? 1 : 0) == 1;

            int savedFps = PlayerPrefs.GetInt(PrefFpsCap, 60);
            _fpsCapIndex = 1;
            for (int i = 0; i < FpsCaps.Length; i++)
            {
                if (FpsCaps[i] == savedFps)
                {
                    _fpsCapIndex = i;
                    break;
                }
            }

            _fov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefFov, 82f), 60f, 110f);
            _headbob = PlayerPrefs.GetInt(PrefHeadbob, 1) == 1;
            _sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefSens, 1.0f), 0.2f, 3.0f);
            _invertY = PlayerPrefs.GetInt(PrefInvertY, 0) == 1;

            string savedMic = PlayerPrefs.GetString(PrefMicDevice, "По умолчанию");
            _micIndex = Mathf.Max(0, _micDevices.IndexOf(savedMic));

            _hudScale = Mathf.Clamp(PlayerPrefs.GetFloat(GameHudUI.PrefKeyHudScale, 1.0f), 0.75f, 1.25f);
            _subtitles = PlayerPrefs.GetInt(GameHudUI.PrefKeySubtitles, 1) == 1;

            for (int i = 0; i < _keybindRows.Count; i++)
            {
                _keybindRows[i].currentKey = GetBoundKey(_keybindRows[i].id, _keybindRows[i].defaultKey);
            }
        }

        private void RefreshAllWidgets()
        {
            if (_resValueText != null && _resIndex >= 0 && _resIndex < _resolutions.Count)
            {
                Vector2Int r = _resolutions[_resIndex];
                _resValueText.text = $"{r.x} × {r.y}";
            }

            if (_windowModeText != null)
            {
                _windowModeText.text = _fullscreen ? "Полный экран" : "В окне";
            }

            RefreshPresetButtons();

            if (_vsyncToggle != null)
            {
                bool vs = GraphicsPresetManager.Instance != null ? GraphicsPresetManager.Instance.VSyncEnabled : QualitySettings.vSyncCount > 0;
                _vsyncToggle.SetIsOnWithoutNotify(vs);
            }

            if (_fpsCapText != null)
            {
                _fpsCapText.text = FpsCapLabels[_fpsCapIndex];
            }

            if (_fovSlider != null)
            {
                _fovSlider.SetValueWithoutNotify(_fov);
                _fovValueText.text = $"{Mathf.RoundToInt(_fov)}°";
            }

            if (_headbobToggle != null)
            {
                _headbobToggle.SetIsOnWithoutNotify(_headbob);
            }

            AudioManager am = AudioManager.Instance;
            float master = am != null ? am.MasterVolume : PlayerPrefs.GetFloat("ZAO_Audio_Master", 1f);
            float music = am != null ? am.AmbienceVolume : PlayerPrefs.GetFloat("ZAO_Audio_Ambience", 0.7f);
            float sfx = am != null ? am.SfxVolume : PlayerPrefs.GetFloat("ZAO_Audio_SFX", 0.85f);
            float voice = am != null ? am.VoiceVolume : PlayerPrefs.GetFloat("ZAO_Audio_Voice", 1f);

            if (_masterSlider != null) { _masterSlider.SetValueWithoutNotify(master); _masterValText.text = $"{Mathf.RoundToInt(master * 100f)}%"; }
            if (_musicSlider != null) { _musicSlider.SetValueWithoutNotify(music); _musicValText.text = $"{Mathf.RoundToInt(music * 100f)}%"; }
            if (_sfxSlider != null) { _sfxSlider.SetValueWithoutNotify(sfx); _sfxValText.text = $"{Mathf.RoundToInt(sfx * 100f)}%"; }
            if (_voiceSlider != null) { _voiceSlider.SetValueWithoutNotify(voice); _voiceValText.text = $"{Mathf.RoundToInt(voice * 100f)}%"; }

            if (_micValueText != null)
            {
                _micValueText.text = _micDevices.Count > 0 ? _micDevices[_micIndex] : "Микрофон не найден";
            }

            if (_pttToggle != null)
            {
                _pttToggle.SetIsOnWithoutNotify(PlayerPrefs.GetInt(PrefPushToTalk, 0) == 1);
            }

            if (_sensSlider != null)
            {
                _sensSlider.SetValueWithoutNotify(_sensitivity);
                _sensValText.text = $"{_sensitivity:F2}";
            }

            if (_invertYToggle != null)
            {
                _invertYToggle.SetIsOnWithoutNotify(_invertY);
            }

            RefreshKeybindLabels();

            if (_hudScaleSlider != null)
            {
                _hudScaleSlider.SetValueWithoutNotify(_hudScale);
                _hudScaleValText.text = $"{Mathf.RoundToInt(_hudScale * 100f)}%";
            }

            if (_subtitlesToggle != null)
            {
                _subtitlesToggle.SetIsOnWithoutNotify(_subtitles);
            }
        }

        private void RefreshPresetButtons()
        {
            GraphicsQualityPreset cur = GraphicsPresetManager.Instance != null
                ? GraphicsPresetManager.Instance.CurrentPreset
                : (GraphicsQualityPreset)PlayerPrefs.GetInt("ZAO_GraphicsPreset", 1);

            for (int i = 0; i < _presetButtons.Length; i++)
            {
                if (_presetButtons[i] == null) continue;
                bool selected = (int)cur == i;
                ColorBlock cb = _presetButtons[i].colors;
                cb.normalColor = selected ? ZaoPalette.ZaoOrange : ZaoPalette.PanelCard;
                cb.highlightedColor = selected ? ZaoPalette.ZaoOrangeHover : ZaoPalette.PanelCardHover;
                _presetButtons[i].colors = cb;
                Text lbl = _presetButtons[i].GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.color = selected ? ZaoPalette.PanelDarker : ZaoPalette.PaperWhite;
                }
            }
        }

        private void RefreshKeybindLabels()
        {
            for (int i = 0; i < _keybindRows.Count; i++)
            {
                KeybindRow row = _keybindRows[i];
                if (row.buttonLabel != null)
                {
                    row.buttonLabel.text = row == _capturingRow
                        ? "Нажмите клавишу..."
                        : $"[ {FormatKeyName(row.currentKey)} ]";
                    row.buttonLabel.color = row == _capturingRow ? ZaoPalette.WarningYellow : ZaoPalette.PaperWhite;
                }
            }
        }

        private void PollKeyCapture()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.escapeKey.wasPressedThisFrame)
            {
                _capturingRow = null;
                RefreshKeybindLabels();
                return;
            }

            var keys = kb.allKeys;
            for (int i = 0; i < keys.Count; i++)
            {
                KeyControl kc = keys[i];
                if (kc != null && kc.wasPressedThisFrame)
                {
                    _capturingRow.currentKey = kc.keyCode;
                    PlayerPrefs.SetString("ZAO_Bind_" + _capturingRow.id, kc.keyCode.ToString());
                    PlayerPrefs.Save();
                    UguiFactory.PlayClickSfx();
                    _capturingRow = null;
                    RefreshKeybindLabels();
                    return;
                }
            }
        }

        private static string FormatKeyName(Key k)
        {
            return k switch
            {
                Key.LeftShift => "L-Shift",
                Key.RightShift => "R-Shift",
                Key.LeftCtrl => "L-Ctrl",
                Key.RightCtrl => "R-Ctrl",
                Key.Digit1 => "1",
                Key.Digit2 => "2",
                Key.Digit3 => "3",
                Key.Digit4 => "4",
                Key.Digit5 => "5",
                Key.Digit6 => "6",
                _ => k.ToString()
            };
        }

        private void ApplyResolutionAndWindow()
        {
            Vector2Int res = _resolutions[_resIndex];
            PlayerPrefs.SetInt(PrefResW, res.x);
            PlayerPrefs.SetInt(PrefResH, res.y);
            PlayerPrefs.SetInt(PrefFullscreen, _fullscreen ? 1 : 0);
            PlayerPrefs.Save();

            Screen.SetResolution(res.x, res.y, _fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            RefreshAllWidgets();
        }

        private void ApplyControlsImmediate()
        {
            PlayerPrefs.SetFloat(PrefSens, _sensitivity);
            PlayerPrefs.SetInt(PrefInvertY, _invertY ? 1 : 0);
            PlayerPrefs.SetFloat(PrefFov, _fov);
            PlayerPrefs.SetInt(PrefHeadbob, _headbob ? 1 : 0);
            PlayerPrefs.Save();

            FirstPersonPlayerController[] players = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsLocalControlActive)
                {
                    players[i].SetSensitivity(_sensitivity * 0.14f, 135f * _sensitivity, _invertY);
                    players[i].SetFieldOfView(_fov);
                    players[i].SetHeadbobEnabled(_headbob);
                }
            }

            if (SaveProgressManager.Instance != null && SaveProgressManager.Instance.Data?.settings != null)
            {
                PlayerSettingsSave s = SaveProgressManager.Instance.Data.settings;
                s.mouseSensitivity = _sensitivity;
                s.fieldOfView = _fov;
                s.invertY = _invertY;
                s.enableHeadbob = _headbob;
                SaveProgressManager.Instance.Save();
            }
        }

        private void ResetToDefaults()
        {
            _fullscreen = true;
            _fpsCapIndex = 1;
            _fov = 82f;
            _headbob = true;
            _sensitivity = 1.0f;
            _invertY = false;
            _hudScale = 1.0f;
            _subtitles = true;
            _micIndex = 0;

            GraphicsPresetManager.Instance?.ApplyPreset(GraphicsQualityPreset.Medium);
            GraphicsPresetManager.Instance?.ApplyVSync(true);
            Application.targetFrameRate = 60;
            PlayerPrefs.SetInt(PrefFpsCap, 60);

            AudioManager.Instance?.SetMasterVolume(1.0f);
            AudioManager.Instance?.SetAmbienceVolume(0.70f);
            AudioManager.Instance?.SetSfxVolume(0.85f);
            AudioManager.Instance?.SetVoiceVolume(1.0f);
            PlayerPrefs.SetInt(PrefPushToTalk, 0);
            PlayerPrefs.SetString(PrefMicDevice, "По умолчанию");

            for (int i = 0; i < _keybindRows.Count; i++)
            {
                _keybindRows[i].currentKey = _keybindRows[i].defaultKey;
                PlayerPrefs.SetString("ZAO_Bind_" + _keybindRows[i].id, _keybindRows[i].defaultKey.ToString());
            }

            PlayerPrefs.SetFloat(GameHudUI.PrefKeyHudScale, 1.0f);
            PlayerPrefs.SetInt(GameHudUI.PrefKeySubtitles, 1);
            GameHudUI.Instance?.ApplyHudScale(1.0f);
            GameHudUI.Instance?.SetSubtitlesEnabled(true);

            ApplyControlsImmediate();
            RefreshAllWidgets();
        }

        #endregion

        #region uGUI Hierarchy Builder

        private void BuildUguiHierarchy()
        {
            _canvas = UguiFactory.CreateAdaptiveCanvas("ZAO_SettingsCanvas", transform, 100, out _);
            _canvas.enabled = false;
            _canvasGroup = _canvas.gameObject.AddComponent<CanvasGroup>();
            _canvasGroup.alpha = 0f;

            // Dimmed backdrop
            Image backdrop = UguiFactory.CreatePanel("Backdrop", _canvas.transform, ZaoPalette.Backdrop, null, true);
            UguiFactory.Stretch(backdrop.rectTransform);

            // Main modal window
            Image modal = UguiFactory.CreatePanel("SettingsModal", _canvas.transform, ZaoPalette.PanelDark, ZaoPalette.ZaoOrange, true);
            _modalRect = modal.rectTransform;
            UguiFactory.SetAnchors(_modalRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(960f, 840f));
            UguiFactory.CreateAccentStripe(modal.transform, ZaoPalette.ZaoOrange, 5f, atTop: true);

            // Header
            Text title = UguiFactory.CreateText("Title", modal.transform, "НАСТРОЙКИ — ЗАО «ПОСЛЕДНИЙ УЛОВ»", 26, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(28f, -18f), new Vector2(-180f, 40f));

            // Tab Strip
            string[] tabNames = { "ГРАФИКА", "ЗВУК", "УПРАВЛЕНИЕ", "ИНТЕРФЕЙС" };
            RectTransform tabBar = UguiFactory.CreateRect("TabBar", modal.transform);
            UguiFactory.SetAnchors(tabBar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -68f), new Vector2(-48f, 46f));
            HorizontalLayoutGroup hlg = tabBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                Button tb = UguiFactory.CreateButton($"Tab_{tabNames[i]}", tabBar, tabNames[i], () => SelectTab(idx), false, 17);
                _tabBgs[i] = tb.GetComponent<Image>();
                _tabAccents[i] = UguiFactory.CreateAccentStripe(tb.transform, ZaoPalette.ZaoOrange, 4f, atTop: true);
            }

            // Content container (clipped cleanly inside modal)
            RectTransform contentRoot = UguiFactory.CreateRect("TabContent", modal.transform);
            UguiFactory.Stretch(contentRoot, 28f, 82f, 28f, 126f);
            contentRoot.gameObject.AddComponent<RectMask2D>();

            _tabPages[0] = BuildGraphicsTab(contentRoot);
            _tabPages[1] = BuildAudioTab(contentRoot);
            _tabPages[2] = BuildControlsTab(contentRoot);
            _tabPages[3] = BuildInterfaceTab(contentRoot);

            // Footer buttons
            Button resetBtn = UguiFactory.CreateButton("ResetBtn", modal.transform, "СБРОСИТЬ", ResetToDefaults, false, 17);
            UguiFactory.SetAnchors(resetBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28f, 20f), new Vector2(180f, 46f));

            _closeButton = UguiFactory.CreateButton("DoneBtn", modal.transform, "ГОТОВО", () => SetOpen(false), true, 19);
            UguiFactory.SetAnchors(_closeButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 20f), new Vector2(210f, 46f));

            SelectTab(0);
        }

        private void SelectTab(int index)
        {
            _activeTab = Mathf.Clamp(index, 0, 3);
            _capturingRow = null;
            RefreshKeybindLabels();

            for (int i = 0; i < 4; i++)
            {
                bool active = i == _activeTab;
                if (_tabPages[i] != null) _tabPages[i].SetActive(active);
                if (_tabAccents[i] != null) _tabAccents[i].enabled = active;
                if (_tabBgs[i] != null)
                {
                    _tabBgs[i].color = active ? new Color(1.15f, 1.15f, 1.15f, 1f) : new Color(0.85f, 0.85f, 0.85f, 1f);
                }
            }
        }

        private GameObject BuildGraphicsTab(Transform parent)
        {
            RectTransform page = CreateTabPage("Page_Graphics", parent);

            // 1. Resolution
            CreateSelectorRow(page, "Разрешение экрана", out _resValueText,
                () => { _resIndex = (_resIndex - 1 + _resolutions.Count) % _resolutions.Count; ApplyResolutionAndWindow(); },
                () => { _resIndex = (_resIndex + 1) % _resolutions.Count; ApplyResolutionAndWindow(); });

            // 2. Window Mode
            CreateSelectorRow(page, "Режим окна", out _windowModeText,
                () => { _fullscreen = !_fullscreen; ApplyResolutionAndWindow(); },
                () => { _fullscreen = !_fullscreen; ApplyResolutionAndWindow(); });

            // 3. Quality Presets (Low / Medium / High)
            RectTransform presetRow = CreateRowContainer(page, "Качество графики (URP)");
            RectTransform btnGroup = UguiFactory.CreateRect("PresetBtns", presetRow);
            UguiFactory.SetAnchors(btnGroup, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(400f, 38f));
            HorizontalLayoutGroup h = btnGroup.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 8f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            string[] presetNames = { "Низкие", "Средние", "Высокие" };
            for (int i = 0; i < 3; i++)
            {
                GraphicsQualityPreset preset = (GraphicsQualityPreset)i;
                _presetButtons[i] = UguiFactory.CreateButton($"Preset_{i}", btnGroup, presetNames[i], () =>
                {
                    GraphicsPresetManager.Instance?.ApplyPreset(preset);
                    PlayerPrefs.SetInt("ZAO_GraphicsPreset", (int)preset);
                    PlayerPrefs.Save();
                    RefreshPresetButtons();
                }, false, 16);
            }

            // 4. VSync
            RectTransform vsyncRow = CreateRowContainer(page, "Вертикальная синхронизация (VSync)");
            _vsyncToggle = UguiFactory.CreateToggle("VSyncToggle", vsyncRow, "Включить VSync", true, val =>
            {
                if (GraphicsPresetManager.Instance != null)
                {
                    GraphicsPresetManager.Instance.ApplyVSync(val);
                }
                else
                {
                    QualitySettings.vSyncCount = val ? 1 : 0;
                    PlayerPrefs.SetInt("ZAO_VSync", val ? 1 : 0);
                    PlayerPrefs.Save();
                }
            });
            UguiFactory.SetAnchors(_vsyncToggle.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(240f, 34f));

            // 5. FPS Cap
            CreateSelectorRow(page, "Лимит кадров (FPS)", out _fpsCapText,
                () =>
                {
                    _fpsCapIndex = (_fpsCapIndex - 1 + FpsCaps.Length) % FpsCaps.Length;
                    Application.targetFrameRate = FpsCaps[_fpsCapIndex];
                    PlayerPrefs.SetInt(PrefFpsCap, FpsCaps[_fpsCapIndex]);
                    PlayerPrefs.Save();
                    _fpsCapText.text = FpsCapLabels[_fpsCapIndex];
                },
                () =>
                {
                    _fpsCapIndex = (_fpsCapIndex + 1) % FpsCaps.Length;
                    Application.targetFrameRate = FpsCaps[_fpsCapIndex];
                    PlayerPrefs.SetInt(PrefFpsCap, FpsCaps[_fpsCapIndex]);
                    PlayerPrefs.Save();
                    _fpsCapText.text = FpsCapLabels[_fpsCapIndex];
                });

            // 6. FOV Slider (60..110)
            _fovSlider = CreateSliderRow(page, "Угол обзора (FOV)", 60f, 110f, _fov, out _fovValueText, v =>
            {
                _fov = Mathf.Round(v);
                _fovValueText.text = $"{Mathf.RoundToInt(_fov)}°";
                ApplyControlsImmediate();
            });

            // 7. Camera Headbob
            RectTransform bobRow = CreateRowContainer(page, "Покачивание камеры (Headbob)");
            _headbobToggle = UguiFactory.CreateToggle("HeadbobToggle", bobRow, "Включить покачивание", true, val =>
            {
                _headbob = val;
                ApplyControlsImmediate();
            });
            UguiFactory.SetAnchors(_headbobToggle.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(260f, 34f));

            return page.gameObject;
        }

        private GameObject BuildAudioTab(Transform parent)
        {
            RectTransform page = CreateTabPage("Page_Audio", parent);

            _masterSlider = CreateSliderRow(page, "Общая громкость (Master)", 0f, 1f, 1f, out _masterValText, v =>
            {
                _masterValText.text = $"{Mathf.RoundToInt(v * 100f)}%";
                if (AudioManager.Instance != null) AudioManager.Instance.SetMasterVolume(v);
                else { PlayerPrefs.SetFloat("ZAO_Audio_Master", v); PlayerPrefs.Save(); }
            });

            _musicSlider = CreateSliderRow(page, "Музыка и атмосфера", 0f, 1f, 0.7f, out _musicValText, v =>
            {
                _musicValText.text = $"{Mathf.RoundToInt(v * 100f)}%";
                if (AudioManager.Instance != null) AudioManager.Instance.SetAmbienceVolume(v);
                else { PlayerPrefs.SetFloat("ZAO_Audio_Ambience", v); PlayerPrefs.Save(); }
            });

            _sfxSlider = CreateSliderRow(page, "Эффекты (SFX)", 0f, 1f, 0.85f, out _sfxValText, v =>
            {
                _sfxValText.text = $"{Mathf.RoundToInt(v * 100f)}%";
                if (AudioManager.Instance != null) AudioManager.Instance.SetSfxVolume(v);
                else { PlayerPrefs.SetFloat("ZAO_Audio_SFX", v); PlayerPrefs.Save(); }
            });

            _voiceSlider = CreateSliderRow(page, "Голосовой чат (Vivox)", 0f, 1f, 1f, out _voiceValText, v =>
            {
                _voiceValText.text = $"{Mathf.RoundToInt(v * 100f)}%";
                if (AudioManager.Instance != null) AudioManager.Instance.SetVoiceVolume(v);
                else { PlayerPrefs.SetFloat("ZAO_Audio_Voice", v); PlayerPrefs.Save(); }
            });

            CreateSelectorRow(page, "Устройство микрофона", out _micValueText,
                () =>
                {
                    if (_micDevices.Count == 0) return;
                    _micIndex = (_micIndex - 1 + _micDevices.Count) % _micDevices.Count;
                    PlayerPrefs.SetString(PrefMicDevice, _micDevices[_micIndex]);
                    PlayerPrefs.Save();
                    _micValueText.text = _micDevices[_micIndex];
                },
                () =>
                {
                    if (_micDevices.Count == 0) return;
                    _micIndex = (_micIndex + 1) % _micDevices.Count;
                    PlayerPrefs.SetString(PrefMicDevice, _micDevices[_micIndex]);
                    PlayerPrefs.Save();
                    _micValueText.text = _micDevices[_micIndex];
                });

            RectTransform pttRow = CreateRowContainer(page, "Режим микрофона (Push-to-Talk)");
            _pttToggle = UguiFactory.CreateToggle("PttToggle", pttRow, "Активация по кнопке [V]", false, val =>
            {
                PlayerPrefs.SetInt(PrefPushToTalk, val ? 1 : 0);
                PlayerPrefs.Save();
            });
            UguiFactory.SetAnchors(_pttToggle.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(280f, 34f));

            return page.gameObject;
        }

        private GameObject BuildControlsTab(Transform parent)
        {
            RectTransform page = CreateTabPage("Page_Controls", parent);

            _sensSlider = CreateSliderRow(page, "Чувствительность мыши", 0.2f, 3.0f, _sensitivity, out _sensValText, v =>
            {
                _sensitivity = v;
                _sensValText.text = $"{_sensitivity:F2}";
                ApplyControlsImmediate();
            });

            RectTransform invRow = CreateRowContainer(page, "Инверсия оси Y мыши");
            _invertYToggle = UguiFactory.CreateToggle("InvertYToggle", invRow, "Инвертировать вертикаль", false, val =>
            {
                _invertY = val;
                ApplyControlsImmediate();
            });
            UguiFactory.SetAnchors(_invertYToggle.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(280f, 34f));

            // Key rebinding rows
            for (int i = 0; i < _keybindRows.Count; i++)
            {
                KeybindRow row = _keybindRows[i];
                RectTransform container = CreateRowContainer(page, row.displayName, 44f);
                row.button = UguiFactory.CreateButton($"Bind_{row.id}", container, $"[ {FormatKeyName(row.defaultKey)} ]", () =>
                {
                    _capturingRow = row;
                    RefreshKeybindLabels();
                }, false, 16);
                UguiFactory.SetAnchors(row.button.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(220f, 34f));
                row.buttonLabel = row.button.GetComponentInChildren<Text>();
            }

            return page.gameObject;
        }

        private GameObject BuildInterfaceTab(Transform parent)
        {
            RectTransform page = CreateTabPage("Page_Interface", parent);

            _hudScaleSlider = CreateSliderRow(page, "Масштаб интерфейса (HUD)", 0.75f, 1.25f, _hudScale, out _hudScaleValText, v =>
            {
                _hudScale = Mathf.Round(v * 20f) / 20f; // 5% steps
                _hudScaleValText.text = $"{Mathf.RoundToInt(_hudScale * 100f)}%";
                PlayerPrefs.SetFloat(GameHudUI.PrefKeyHudScale, _hudScale);
                PlayerPrefs.Save();
                GameHudUI.Instance?.ApplyHudScale(_hudScale);
            });

            RectTransform subRow = CreateRowContainer(page, "Субтитры диспетчера (Будка-1)");
            _subtitlesToggle = UguiFactory.CreateToggle("SubtitlesToggle", subRow, "Показывать субтитры", true, val =>
            {
                _subtitles = val;
                PlayerPrefs.SetInt(GameHudUI.PrefKeySubtitles, val ? 1 : 0);
                PlayerPrefs.Save();
                GameHudUI.Instance?.SetSubtitlesEnabled(val);
            });
            UguiFactory.SetAnchors(_subtitlesToggle.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(260f, 34f));

            Text hint = UguiFactory.CreateText("Hint", page,
                "Интерфейс автоматически адаптируется под 1280×720, 1920×1080, 2560×1440 и 3440×1440 (21:9).\nВсе настройки применяются мгновенно и сохраняются автоматически.",
                15, TextAnchor.MiddleLeft, ZaoPalette.MutedText);
            LayoutElement le = hint.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 56f;

            return page.gameObject;
        }

        private static RectTransform CreateTabPage(string name, Transform parent)
        {
            RectTransform page = UguiFactory.CreateRect(name, parent);
            UguiFactory.Stretch(page);
            VerticalLayoutGroup vlg = page.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.padding = new RectOffset(6, 6, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            return page;
        }

        private static RectTransform CreateRowContainer(Transform parent, string labelText, float height = 52f)
        {
            Image bg = UguiFactory.CreatePanel("Row_" + labelText, parent, ZaoPalette.PanelCard, null, false);
            LayoutElement le = bg.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height;

            Text lbl = UguiFactory.CreateText("Label", bg.transform, labelText, 18, TextAnchor.MiddleLeft, ZaoPalette.PaperWhite);
            UguiFactory.SetAnchors(lbl.rectTransform, new Vector2(0f, 0f), new Vector2(0.55f, 1f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(-16f, 0f));
            return bg.rectTransform;
        }

        private static Slider CreateSliderRow(Transform parent, string label, float min, float max, float initial, out Text valueLabel, Action<float> onChanged)
        {
            RectTransform row = CreateRowContainer(parent, label);
            Slider slider = UguiFactory.CreateSlider("Slider_" + label, row, min, max, initial, onChanged);
            UguiFactory.SetAnchors(slider.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-96f, 0f), new Vector2(280f, 28f));

            valueLabel = UguiFactory.CreateText("Val", row, "", 17, TextAnchor.MiddleRight, ZaoPalette.WarningYellow, FontStyle.Bold);
            UguiFactory.SetAnchors(valueLabel.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(72f, 28f));
            return slider;
        }

        private static void CreateSelectorRow(Transform parent, string label, out Text valueLabel, Action onPrev, Action onNext)
        {
            RectTransform row = CreateRowContainer(parent, label);

            Button prevBtn = UguiFactory.CreateButton("Prev", row, "◄", onPrev, false, 16);
            UguiFactory.SetAnchors(prevBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-320f, 0f), new Vector2(44f, 36f));

            valueLabel = UguiFactory.CreateText("Value", row, "", 17, TextAnchor.MiddleCenter, ZaoPalette.PaperWhite, FontStyle.Bold);
            UguiFactory.SetAnchors(valueLabel.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-64f, 0f), new Vector2(248f, 36f));

            Button nextBtn = UguiFactory.CreateButton("Next", row, "►", onNext, false, 16);
            UguiFactory.SetAnchors(nextBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(44f, 36f));
        }

        #endregion
    }
}

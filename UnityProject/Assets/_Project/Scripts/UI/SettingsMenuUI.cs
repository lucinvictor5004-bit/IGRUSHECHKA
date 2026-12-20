using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.UI
{
    /// <summary>
    /// Settings menu controlling Graphics Preset (Low/Medium/High -> GraphicsPresetManager),
    /// Audio Channels (Master/SFX/Ambience/Voice -> AudioManager), Mouse Sensitivity/FOV, and Keybind overview.
    /// </summary>
    public class SettingsMenuUI : MonoBehaviour
    {
        public bool IsOpen { get; private set; }

        private float _mouseSensitivity = 0.14f;
        private float _fov = 82f;
        private bool _invertY;

        public void SetOpen(bool open)
        {
            IsOpen = open;
            if (open)
            {
                LoadFromSave();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void LoadFromSave()
        {
            if (SaveProgressManager.Instance != null && SaveProgressManager.Instance.Data?.settings != null)
            {
                PlayerSettingsSave s = SaveProgressManager.Instance.Data.settings;
                _mouseSensitivity = Mathf.Clamp(s.mouseSensitivity * 0.14f, 0.03f, 0.6f);
                _fov = Mathf.Clamp(s.fieldOfView, 65f, 100f);
                _invertY = s.invertY;
            }
        }

        private void ApplyAndSaveControls()
        {
            FirstPersonPlayerController[] players = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsOwner)
                {
                    players[i].SetSensitivity(_mouseSensitivity, 135f, _invertY);
                    players[i].SetFieldOfView(_fov);
                }
            }

            if (SaveProgressManager.Instance != null)
            {
                SaveProgressManager.Instance.Data.settings.mouseSensitivity = _mouseSensitivity / 0.14f;
                SaveProgressManager.Instance.Data.settings.fieldOfView = _fov;
                SaveProgressManager.Instance.Data.settings.invertY = _invertY;
                SaveProgressManager.Instance.Save();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen)
            {
                return;
            }

            float w = Mathf.Min(560f, Screen.width - 60f);
            float h = Mathf.Min(500f, Screen.height - 60f);
            Rect rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            GUI.Box(rect, "");
            GUILayout.BeginArea(new Rect(rect.x + 18f, rect.y + 14f, rect.width - 36f, rect.height - 28f));

            GUILayout.Label("НАСТРОЙКИ — ЗАО «ПОСЛЕДНИЙ УЛОВ»");
            GUILayout.Space(8f);

            // 1. Graphics Presets
            GUILayout.Label("Качество графики (URP 60 FPS пресеты):");
            GUILayout.BeginHorizontal();
            GraphicsPresetManager gfx = GraphicsPresetManager.Instance;
            GraphicsQualityPreset curPreset = gfx != null ? gfx.CurrentPreset : GraphicsQualityPreset.Medium;
            if (GUILayout.Button(curPreset == GraphicsQualityPreset.Low ? "[ Низкие ]" : "Низкие"))
            {
                gfx?.ApplyPreset(GraphicsQualityPreset.Low);
            }
            if (GUILayout.Button(curPreset == GraphicsQualityPreset.Medium ? "[ Средние ]" : "Средние"))
            {
                gfx?.ApplyPreset(GraphicsQualityPreset.Medium);
            }
            if (GUILayout.Button(curPreset == GraphicsQualityPreset.High ? "[ Высокие ]" : "Высокие"))
            {
                gfx?.ApplyPreset(GraphicsQualityPreset.High);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(10f);

            // 2. Audio Channels
            GUILayout.Label("Громкость звука:");
            AudioManager audio = AudioManager.Instance;
            if (audio != null)
            {
                float master = DrawSliderRow("Общая (Master):", audio.MasterVolume);
                if (!Mathf.Approximately(master, audio.MasterVolume)) audio.SetMasterVolume(master);

                float sfx = DrawSliderRow("Эффекты (SFX):", audio.SfxVolume);
                if (!Mathf.Approximately(sfx, audio.SfxVolume)) audio.SetSfxVolume(sfx);

                float amb = DrawSliderRow("Атмосфера (Болото):", audio.AmbienceVolume);
                if (!Mathf.Approximately(amb, audio.AmbienceVolume)) audio.SetAmbienceVolume(amb);

                float voice = DrawSliderRow("Голос (Vivox):", audio.VoiceVolume);
                if (!Mathf.Approximately(voice, audio.VoiceVolume)) audio.SetVoiceVolume(voice);
            }

            GUILayout.Space(10f);

            // 3. Mouse & Camera
            GUILayout.Label("Управление и камера:");
            float newSens = DrawSliderRow("Чувствительность мыши:", _mouseSensitivity, 0.03f, 0.50f);
            float newFov = DrawSliderRow("Угол обзора (FOV):", _fov, 65f, 100f);
            bool newInvert = GUILayout.Toggle(_invertY, " Инверсия оси Y мыши");

            if (!Mathf.Approximately(newSens, _mouseSensitivity) ||
                !Mathf.Approximately(newFov, _fov) ||
                newInvert != _invertY)
            {
                _mouseSensitivity = newSens;
                _fov = newFov;
                _invertY = newInvert;
                ApplyAndSaveControls();
            }

            GUILayout.Space(10f);
            GUILayout.Label("Горячие клавиши: WASD — ход | Shift — спринт | E — хват/Репка/руль | G — бросок | F — фонарь | B — энциклопедия");

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Готово", GUILayout.Height(36f)))
            {
                ApplyAndSaveControls();
                SetOpen(false);
            }

            GUILayout.EndArea();
        }

        private static float DrawSliderRow(string label, float value, float min = 0f, float max = 1f)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(175f));
            float next = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(max > 1.5f ? $"{next:F0}" : $"{Mathf.RoundToInt(next * 100f)}%", GUILayout.Width(45f));
            GUILayout.EndHorizontal();
            return next;
        }
    }
}

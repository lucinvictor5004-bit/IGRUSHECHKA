using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ZaoLastCatch.Core
{
    [Serializable]
    public class EncyclopediaEntrySave
    {
        public ushort fishNetId;
        public int catchCount;
        public float maxWeightKg;
    }

    [Serializable]
    public class PlayerSettingsSave
    {
        public float mouseSensitivity = 1.0f;
        public float gamepadSensitivity = 1.0f;
        public float fieldOfView = 80f;
        public bool invertY;
        public bool enableHeadbob = true;
        public float masterVolume = 0.85f;
        public float voiceVolume = 1.0f;
        public float micNoiseGate = 0.08f;
        public int graphicsPresetIndex = 1;
        public string selectedCharacterId = "char_igor";
    }

    [Serializable]
    public class CampaignProgressSave
    {
        public int currentShiftNumber = 1;
        public int brigadeBalanceRubles = 0;
        public int completedShiftsCount = 0;
        public List<ushort> unlockedBoatUpgrades = new List<ushort>();
        public List<ushort> ownedItemNetIds = new List<ushort>();
    }

    [Serializable]
    public class ZaoSaveData
    {
        public int schemaVersion = 1;
        public PlayerSettingsSave settings = new PlayerSettingsSave();
        public CampaignProgressSave campaign = new CampaignProgressSave();
        public List<EncyclopediaEntrySave> encyclopedia = new List<EncyclopediaEntrySave>();
    }

    /// <summary>
    /// Atomic JSON save/load manager for profile settings, encyclopedia entries, and campaign progress.
    /// Persists to Application.persistentDataPath/zao_save.json with .tmp/.bak crash protection.
    /// </summary>
    public class SaveProgressManager : MonoBehaviour
    {
        public const string SaveFileName = "zao_save.json";

        public static SaveProgressManager Instance { get; private set; }

        [SerializeField] private bool dontDestroyOnLoad = true;
        [SerializeField] private bool autoLoadOnAwake = true;

        public ZaoSaveData Data { get; private set; } = new ZaoSaveData();
        public string SaveFilePath => Path.Combine(Application.persistentDataPath, SaveFileName);

        public event Action<ZaoSaveData> OnSaveLoaded;
        public event Action<ZaoSaveData> OnSaveWritten;
        public event Action<ushort, float> OnFishDiscovered;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (dontDestroyOnLoad && transform.parent == null)
            {
                DontDestroyOnLoad(gameObject);
            }

            if (autoLoadOnAwake)
            {
                Load();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Loads save data from disk, falling back to .bak if the primary file is corrupted.
        /// </summary>
        public ZaoSaveData Load()
        {
            string primaryPath = SaveFilePath;
            string backupPath = primaryPath + ".bak";

            if (TryReadSaveFile(primaryPath, out ZaoSaveData loaded))
            {
                Data = loaded;
            }
            else if (TryReadSaveFile(backupPath, out ZaoSaveData backupLoaded))
            {
                Debug.LogWarning("[SaveProgressManager] Primary save corrupted or missing; restored from backup.");
                Data = backupLoaded;
            }
            else
            {
                Data = new ZaoSaveData();
            }

            EnsureValidCollections(Data);
            OnSaveLoaded?.Invoke(Data);
            return Data;
        }

        /// <summary>
        /// Atomically writes save data using .tmp and .bak files to avoid corruption on crash.
        /// </summary>
        public bool Save()
        {
            EnsureValidCollections(Data);

            string primaryPath = SaveFilePath;
            string tempPath = primaryPath + ".tmp";
            string backupPath = primaryPath + ".bak";

            try
            {
                string directory = Path.GetDirectoryName(primaryPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonUtility.ToJson(Data, true);
                File.WriteAllText(tempPath, json);

                if (File.Exists(primaryPath))
                {
                    File.Copy(primaryPath, backupPath, overwrite: true);
                }

                if (File.Exists(primaryPath))
                {
                    File.Delete(primaryPath);
                }

                File.Move(tempPath, primaryPath);
                OnSaveWritten?.Invoke(Data);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveProgressManager] Failed to save progress to '{primaryPath}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Records a caught fish in the player's encyclopedia and returns true if this is a brand-new discovery.
        /// </summary>
        public bool RecordFishCaught(ushort fishNetId, float weightKg, bool saveImmediately = true)
        {
            if (fishNetId == 0)
            {
                return false;
            }

            EnsureValidCollections(Data);

            for (int i = 0; i < Data.encyclopedia.Count; i++)
            {
                EncyclopediaEntrySave entry = Data.encyclopedia[i];
                if (entry.fishNetId == fishNetId)
                {
                    entry.catchCount++;
                    if (weightKg > entry.maxWeightKg)
                    {
                        entry.maxWeightKg = weightKg;
                    }

                    if (saveImmediately)
                    {
                        Save();
                    }

                    return false;
                }
            }

            Data.encyclopedia.Add(new EncyclopediaEntrySave
            {
                fishNetId = fishNetId,
                catchCount = 1,
                maxWeightKg = weightKg
            });

            OnFishDiscovered?.Invoke(fishNetId, weightKg);

            if (saveImmediately)
            {
                Save();
            }

            return true;
        }

        public bool IsFishDiscovered(ushort fishNetId)
        {
            if (Data?.encyclopedia == null)
            {
                return false;
            }

            for (int i = 0; i < Data.encyclopedia.Count; i++)
            {
                if (Data.encyclopedia[i].fishNetId == fishNetId)
                {
                    return true;
                }
            }

            return false;
        }

        public void UpdateSettings(PlayerSettingsSave newSettings, bool saveImmediately = true)
        {
            if (newSettings == null)
            {
                return;
            }

            Data.settings = newSettings;
            if (saveImmediately)
            {
                Save();
            }
        }

        public void ResetCampaign(bool saveImmediately = true)
        {
            Data.campaign = new CampaignProgressSave();
            if (saveImmediately)
            {
                Save();
            }
        }

        private static bool TryReadSaveFile(string path, out ZaoSaveData result)
        {
            result = null;
            if (!File.Exists(path))
            {
                return false;
            }

            try
            {
                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return false;
                }

                result = JsonUtility.FromJson<ZaoSaveData>(json);
                return result != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveProgressManager] Could not read '{path}': {ex.Message}");
                return false;
            }
        }

        private static void EnsureValidCollections(ZaoSaveData data)
        {
            if (data == null)
            {
                return;
            }

            data.settings ??= new PlayerSettingsSave();
            data.campaign ??= new CampaignProgressSave();
            data.campaign.unlockedBoatUpgrades ??= new List<ushort>();
            data.campaign.ownedItemNetIds ??= new List<ushort>();
            data.encyclopedia ??= new List<EncyclopediaEntrySave>();
        }
    }
}

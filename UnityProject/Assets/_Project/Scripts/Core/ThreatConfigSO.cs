using System;
using UnityEngine;

namespace ZaoLastCatch.Core
{
    [Serializable]
    public struct ThreatTuningEntry
    {
        public string threatId;
        public string displayName;
        [Min(0.2f)] public float telegraphDuration;
        [Min(2f)] public float detectionRadius;
        [Min(1f)] public float attackRange;
        [Min(0.5f)] public float patrolSpeed;
        [Min(0.5f)] public float chaseSpeed;
        [Min(0f)] public float attackDamage;
        [Min(0.5f)] public float stunCounterplayDuration;
        [Min(1f)] public float respawnCooldownSeconds;
        public Color telegraphGlowColor;
    }

    /// <summary>
    /// Centralized AI tuning for all 4 swamp threats + Boss «Гендир-01».
    /// Zero magic numbers in ThreatBaseAI subclasses.
    /// </summary>
    [CreateAssetMenu(fileName = "ThreatConfig", menuName = "ZAO/Configs/Threat Config")]
    public class ThreatConfigSO : ScriptableObject
    {
        [Header("Global Threat Pacing")]
        [Tooltip("Minimum seconds between major threat encounters in a zone.")]
        [Min(5f)] public float globalEncounterCooldownSeconds = 35f;
        [Tooltip("Telegraph sound volume multiplier.")]
        [Range(0.2f, 1.5f)] public float telegraphAudioVolume = 0.9f;

        [Header("Per-Threat Tuning (4 Swamp Threats + Boss)")]
        public ThreatTuningEntry[] threats =
        {
            new ThreatTuningEntry
            {
                threatId = "fish_inspector",
                displayName = "Рыбнадзор-Фантом",
                telegraphDuration = 1.5f,
                detectionRadius = 22f,
                attackRange = 3.2f,
                patrolSpeed = 3.4f,
                chaseSpeed = 5.6f,
                attackDamage = 25f,
                stunCounterplayDuration = 5.0f,
                respawnCooldownSeconds = 22f,
                telegraphGlowColor = new Color(0.2f, 0.65f, 1f, 1f)
            },
            new ThreatTuningEntry
            {
                threatId = "reed_whisperer",
                displayName = "Камышовый Шептун",
                telegraphDuration = 1.6f,
                detectionRadius = 24f,
                attackRange = 2.8f,
                patrolSpeed = 3.0f,
                chaseSpeed = 6.2f,
                attackDamage = 32f,
                stunCounterplayDuration = 5.5f,
                respawnCooldownSeconds = 26f,
                telegraphGlowColor = new Color(0.55f, 0.95f, 0.35f, 1f)
            },
            new ThreatTuningEntry
            {
                threatId = "accountant_leech",
                displayName = "Пиявка-Бухгалтер",
                telegraphDuration = 1.2f,
                detectionRadius = 18f,
                attackRange = 2.5f,
                patrolSpeed = 2.8f,
                chaseSpeed = 4.9f,
                attackDamage = 18f,
                stunCounterplayDuration = 4.5f,
                respawnCooldownSeconds = 20f,
                telegraphGlowColor = new Color(0.95f, 0.72f, 0.15f, 1f)
            },
            new ThreatTuningEntry
            {
                threatId = "abyss_puller",
                displayName = "Тягун из Ямы",
                telegraphDuration = 1.8f,
                detectionRadius = 26f,
                attackRange = 4.2f,
                patrolSpeed = 3.2f,
                chaseSpeed = 5.8f,
                attackDamage = 38f,
                stunCounterplayDuration = 6.0f,
                respawnCooldownSeconds = 30f,
                telegraphGlowColor = new Color(0.85f, 0.25f, 0.45f, 1f)
            },
            new ThreatTuningEntry
            {
                threatId = "boss_gendir_01",
                displayName = "Мега-Сом «Гендир-01»",
                telegraphDuration = 2.2f,
                detectionRadius = 42f,
                attackRange = 6.5f,
                patrolSpeed = 4.0f,
                chaseSpeed = 7.2f,
                attackDamage = 48f,
                stunCounterplayDuration = 7.0f,
                respawnCooldownSeconds = 45f,
                telegraphGlowColor = new Color(1f, 0.22f, 0.12f, 1f)
            }
        };

        public bool TryGetEntry(string threatId, out ThreatTuningEntry entry)
        {
            if (threats != null && !string.IsNullOrEmpty(threatId))
            {
                for (int i = 0; i < threats.Length; i++)
                {
                    if (string.Equals(threats[i].threatId, threatId, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = threats[i];
                        return true;
                    }
                }
            }

            entry = default;
            return false;
        }
    }
}

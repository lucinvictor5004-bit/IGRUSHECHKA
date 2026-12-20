using UnityEngine;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Centralized economy, quota scaling (1..6 players), shift pacing, failure reprimand,
    /// and first-catch rookie hook configuration for «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Zero magic numbers in ShiftCycleManager or FishingRodController.
    /// </summary>
    [CreateAssetMenu(fileName = "EconomyConfig", menuName = "ZAO/Configs/Economy Config")]
    public class EconomyConfigSO : ScriptableObject
    {
        [Header("Base Quotas Per Shift (Shifts 1–5, Baseline 3–4 Players)")]
        [Tooltip("Index 0 = Shift 1, Index 4 = Shift 5 (Boss).")]
        public int[] baseQuotasPerShift = { 250, 500, 900, 1450, 2200 };

        [Header("Shift Timing & Day/Dusk/Night Ratios")]
        [Min(60f)] public float shiftDurationSeconds = 780f; // 13 minutes
        [Min(1f)] public float briefingDurationSeconds = 15f;
        [Min(10f)] public float sirenWarningSeconds = 60f;
        [Min(1f)] public float evaluationPauseSeconds = 5f;

        [Range(0.1f, 0.8f)] public float dayPhaseRatio = 0.50f;
        [Range(0.05f, 0.5f)] public float duskPhaseRatio = 0.23f;
        [Range(0.05f, 0.5f)] public float nightPhaseRatio = 0.27f;

        [Header("Player-Count Scaling (Index 0 = 1 Player .. Index 5 = 6 Players)")]
        [Tooltip("Quota multiplier per party size (1..6 players).")]
        public float[] quotaMultipliersByPlayers = { 0.60f, 0.80f, 1.00f, 1.00f, 1.15f, 1.30f };

        [Tooltip("Active threat count / aggression multiplier per party size (1..6 players).")]
        public float[] threatCountMultipliersByPlayers = { 0.65f, 0.85f, 1.00f, 1.10f, 1.25f, 1.40f };

        [Tooltip("Shift completion bonus multiplier per party size (1..6 players).")]
        public float[] rewardMultipliersByPlayers = { 1.15f, 1.05f, 1.00f, 1.00f, 1.08f, 1.15f };

        [Header("Shift Completion Bonus")]
        [Min(0)] public int baseShiftCompletionBonus = 60;
        [Min(0)] public int bonusPerShiftStep = 35;

        [Header("Quota Failure Penalty (NEVER wipes gear or progression!)")]
        [Range(0f, 0.5f)]
        [Tooltip("Fraction deducted from corporate bonus/budget on failed quota (default 0.25 = 25%).")]
        public float failureBonusDeductionFraction = 0.25f;

        public string[] funnyReprimandTitles =
        {
            "Штраф-выговор от Гендира (-25% премии)",
            "Выговор с занесением в мокрое дело (-25% премии)",
            "Лишение талонов на кипяток и доширак (-25% премии)",
            "Понижение до младшего черпальщика (-25% премии)",
            "Внеплановая инвентаризация сапог (-25% премии)"
        };

        [Header("First-Catch Rookie Hook Timer")]
        [Tooltip("Guaranteed bite wait range (seconds) on the very first cast of Shift 1 so first catch happens <= 45s.")]
        public Vector2 firstCatchRookieBiteRange = new Vector2(8f, 15f);

        public int GetBaseQuotaForShift(int shiftNumber)
        {
            if (baseQuotasPerShift == null || baseQuotasPerShift.Length == 0)
            {
                return Mathf.Max(100, shiftNumber * 250);
            }

            int idx = Mathf.Clamp(shiftNumber - 1, 0, baseQuotasPerShift.Length - 1);
            return Mathf.Max(50, baseQuotasPerShift[idx]);
        }

        public float GetQuotaMultiplier(int playerCount)
        {
            return SamplePlayerCurve(quotaMultipliersByPlayers, playerCount, 1.0f);
        }

        public float GetThreatCountMultiplier(int playerCount)
        {
            return SamplePlayerCurve(threatCountMultipliersByPlayers, playerCount, 1.0f);
        }

        public float GetRewardMultiplier(int playerCount)
        {
            return SamplePlayerCurve(rewardMultipliersByPlayers, playerCount, 1.0f);
        }

        public int GetScaledQuota(int shiftNumber, int playerCount)
        {
            float raw = GetBaseQuotaForShift(shiftNumber) * GetQuotaMultiplier(playerCount);
            // Round to nearest 10 rubles for clean UI numbers.
            return Mathf.Max(50, Mathf.RoundToInt(raw / 10f) * 10);
        }

        public int GetShiftCompletionBonus(int shiftNumber, int playerCount)
        {
            float baseBonus = baseShiftCompletionBonus + Mathf.Max(1, shiftNumber) * bonusPerShiftStep;
            return Mathf.Max(25, Mathf.RoundToInt(baseBonus * GetRewardMultiplier(playerCount)));
        }

        public int CalculateFailurePenaltyRubles(int currentBudgetRubles)
        {
            if (currentBudgetRubles <= 0)
            {
                return 0;
            }

            return Mathf.Max(0, Mathf.RoundToInt(currentBudgetRubles * Mathf.Clamp01(failureBonusDeductionFraction)));
        }

        public string GetRandomReprimandTitle()
        {
            if (funnyReprimandTitles == null || funnyReprimandTitles.Length == 0)
            {
                return "Штраф-выговор от Гендира (-25% премии)";
            }

            return funnyReprimandTitles[Random.Range(0, funnyReprimandTitles.Length)];
        }

        public float RollFirstCatchRookieBiteWait()
        {
            float min = Mathf.Clamp(Mathf.Min(firstCatchRookieBiteRange.x, firstCatchRookieBiteRange.y), 4f, 20f);
            float max = Mathf.Clamp(Mathf.Max(firstCatchRookieBiteRange.x, firstCatchRookieBiteRange.y), min, 25f);
            return Random.Range(min, max);
        }

        private static float SamplePlayerCurve(float[] table, int playerCount, float fallback)
        {
            if (table == null || table.Length == 0)
            {
                return fallback;
            }

            int idx = Mathf.Clamp(playerCount - 1, 0, table.Length - 1);
            return Mathf.Max(0.25f, table[idx]);
        }
    }
}

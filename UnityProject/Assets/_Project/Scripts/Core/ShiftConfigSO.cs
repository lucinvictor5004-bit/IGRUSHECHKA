using UnityEngine;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Configuration for a single ZAO shift (Shifts 1-4 + Shift 5 Boss).
    /// </summary>
    [CreateAssetMenu(fileName = "Shift_01", menuName = "ZAO/Data/Shift Config")]
    public class ShiftConfigSO : ScriptableObject
    {
        [Header("Shift Identity")]
        [Range(1, 5)]
        public int shiftNumber = 1;
        public string shiftTitle = "Смена 1: Испытательный срок";
        public bool isBossShift;

        [Header("Quota & Timing")]
        [Tooltip("Base quota in rubles for up to 4 players.")]
        public int baseQuotaRubles = 250;
        [Tooltip("Total shift duration in seconds (default 780s = 13 minutes).")]
        public float durationSeconds = 780f;

        [Header("Zinaida Pavlovna Voice / Radio Lines")]
        [TextArea(2, 4)]
        public string zinaidaStartLine = "Бригада, план на смену спущен сверху. Не закроете — пойдёте в отчёт как естественная убыль!";
        [TextArea(2, 4)]
        public string zinaidaSuccessLine = "Квота закрыта. Премия начислена в корпоративный фонд. Можете купить себе нормальные вёсла.";
        [TextArea(2, 4)]
        public string zinaidaFailLine = "Недостача по балансу! Оформляю акт о списании личного состава. Люк открывается через три, два...";

        [Header("Threats & Atmosphere")]
        public string[] activeThreats = { "Рыбнадзор-Фантом" };
        public Vector2 seaRoughnessRange = new Vector2(0.15f, 0.75f);
        public float nightFogDensity = 0.026f;
        public float rareFishChanceMultiplier = 1f;

        /// <summary>
        /// Scales shift quota by party size: 1-4 players = x1.0, 5 players = x1.15, 6+ players = x1.30.
        /// </summary>
        public int GetScaledQuota(int playerCount)
        {
            float multiplier;
            if (playerCount <= 4)
            {
                multiplier = 1.0f;
            }
            else if (playerCount == 5)
            {
                multiplier = 1.15f;
            }
            else
            {
                multiplier = 1.30f;
            }

            return Mathf.Max(1, Mathf.RoundToInt(baseQuotaRubles * multiplier));
        }
    }
}

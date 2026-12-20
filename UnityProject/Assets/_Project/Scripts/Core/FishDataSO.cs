using System;
using UnityEngine;

namespace ZaoLastCatch.Core
{
    public enum FishWeightCategory
    {
        Light = 0,
        Medium = 1,
        HeavyTwoPerson = 2,
        GiantBoss = 3
    }

    public enum FishRarity
    {
        Common = 0,
        Uncommon = 1,
        Rare = 2,
        Anomaly = 3,
        Boss = 4
    }

    public enum FishUniqueEffect
    {
        None = 0,
        ElectricShock = 1,
        TaxDrain = 2,
        AcidHull = 3,
        RoosterEasterEgg = 4
    }

    /// <summary>
    /// Distinct reeling fight behavior pattern so each species feels unique on the line.
    /// </summary>
    public enum FishFightPattern
    {
        Steady = 0,
        Dasher = 1,
        Diver = 2,
        ZigZag = 3,
        HeavyCoop = 4,
        ElectricPulse = 5
    }

    public enum FishingZoneId
    {
        Pier = 0,
        ReedShallows = 1,
        FloodedGarages = 2,
        AccountingBarge = 3,
        DeepPit = 4
    }

    [Flags]
    public enum TimeOfDayFlags
    {
        None = 0,
        Day = 1 << 0,
        Dusk = 1 << 1,
        Night = 1 << 2,
        All = Day | Dusk | Night
    }

    /// <summary>
    /// Immutable fish/catch descriptor indexed by GameDatabaseSO with a deterministic ushort NetId.
    /// </summary>
    [CreateAssetMenu(fileName = "Fish_New", menuName = "ZAO/Data/Fish Data")]
    public class FishDataSO : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Deterministic network ID assigned by GameDatabaseSO (0 = invalid).")]
        public ushort netId;
        public string id = "fish_unknown";
        public string displayName = "Карась-Офисник";
        [TextArea(2, 5)]
        public string encyclopediaDescription = "Грустно вздыхает при вылове. Носит галстук на резинке.";

        [Header("Classification & Economy")]
        public FishWeightCategory weightCategory = FishWeightCategory.Light;
        public FishRarity rarity = FishRarity.Common;
        [Tooltip("Average mass in kilograms.")]
        public float massKg = 1.5f;
        [Tooltip("Random weight variation range (kg) when caught.")]
        public Vector2 weightRangeKg = new Vector2(1.0f, 2.5f);
        [Tooltip("Base price in rubles at 100% quality.")]
        public int basePriceRubles = 15;

        [Header("Fishing Fight Parameters")]
        [Tooltip("Reeling behavior pattern that governs thrash rhythm and counter-pull feel.")]
        public FishFightPattern fightPattern = FishFightPattern.Steady;
        [Tooltip("Pull resistance force during thrashing (higher = harder to reel).")]
        public float pullResistance = 15f;
        [Tooltip("Fish stamina pool (0..100+); depleted faster by counter-pulling.")]
        public float fishStamina = 40f;
        [Tooltip("How frequently the fish switches into aggressive thrash bursts.")]
        public float thrashFrequency = 0.35f;
        [Tooltip("Expected bite wait time range (seconds) for this species (5–20s).")]
        public Vector2 biteTimeRangeSeconds = new Vector2(6f, 14f);
        [Tooltip("Target reeling mini-game duration range (seconds) for this species (5–25s).")]
        public Vector2 targetReelTimeSeconds = new Vector2(6f, 14f);
        public Vector2 preferredDepthRange = new Vector2(1f, 6f);
        [Tooltip("Marks comedic swamp trash catches (boots, printers, passes, kettles).")]
        public bool isFunnyTrash;

        [Header("Habitat & Special Effects")]
        public FishingZoneId[] habitatZones = { FishingZoneId.Pier, FishingZoneId.ReedShallows };
        public TimeOfDayFlags activeTimeMask = TimeOfDayFlags.All;
        public FishUniqueEffect uniqueEffect = FishUniqueEffect.None;
        [Tooltip("Metal/stone catches sink rapidly in water instead of floating.")]
        public bool sinksInWater;

        [Header("Assets")]
        public GameObject worldPrefab;
        public Sprite encyclopediaIcon;

        public bool RequiresTwoPersonCarry =>
            weightCategory == FishWeightCategory.HeavyTwoPerson ||
            weightCategory == FishWeightCategory.GiantBoss ||
            massKg > 35f;

        public bool RequiresRepkaChain =>
            weightCategory == FishWeightCategory.HeavyTwoPerson ||
            weightCategory == FishWeightCategory.GiantBoss ||
            massKg > 35f;

        public float RollWeightKg()
        {
            float min = Mathf.Min(weightRangeKg.x, weightRangeKg.y);
            float max = Mathf.Max(weightRangeKg.x, weightRangeKg.y);
            if (max <= 0.01f)
            {
                return Mathf.Max(0.1f, massKg);
            }

            return Mathf.Round(UnityEngine.Random.Range(min, max) * 10f) * 0.1f;
        }

        public bool IsActiveInPhase(ShiftPhase phase)
        {
            return phase switch
            {
                ShiftPhase.Day => (activeTimeMask & TimeOfDayFlags.Day) != 0,
                ShiftPhase.Dusk => (activeTimeMask & TimeOfDayFlags.Dusk) != 0,
                ShiftPhase.NightAvral => (activeTimeMask & TimeOfDayFlags.Night) != 0,
                _ => true
            };
        }

        public bool InhabitsZone(FishingZoneId zone)
        {
            if (habitatZones == null || habitatZones.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < habitatZones.Length; i++)
            {
                if (habitatZones[i] == zone)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

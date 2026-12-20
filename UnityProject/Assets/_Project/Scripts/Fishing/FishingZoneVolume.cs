using System;
using System.Collections.Generic;
using UnityEngine;
using ZaoLastCatch.Core;

namespace ZaoLastCatch.Fishing
{
    [Serializable]
    public struct FishSpawnWeightEntry
    {
        public FishDataSO fish;
        [Min(0f)] public float baseWeight;
        [Min(0f)] public float duskWeightBonus;
        [Min(0f)] public float nightWeightBonus;
    }

    /// <summary>
    /// Trigger volume representing one of the 5 zones of «Гнилой Затон»
    /// (Pier, ReedShallows, FloodedGarages, AccountingBarge, DeepPit) with weighted fish spawn tables.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class FishingZoneVolume : MonoBehaviour
    {
        private static readonly List<FishingZoneVolume> ActiveZones = new List<FishingZoneVolume>();

        [Header("Zone Identity")]
        [SerializeField] private FishingZoneId zoneId = FishingZoneId.Pier;
        [SerializeField] private string zoneDisplayName = "Причал ЗАО";
        [SerializeField] private float defaultWaterDepth = 2.5f;

        [Header("Fish Spawn Table")]
        [SerializeField] private List<FishSpawnWeightEntry> spawnTable = new List<FishSpawnWeightEntry>();

        public FishingZoneId ZoneId => zoneId;
        public string ZoneDisplayName => zoneDisplayName;
        public float DefaultWaterDepth => defaultWaterDepth;
        public IReadOnlyList<FishSpawnWeightEntry> SpawnTable => spawnTable;

        private Collider _zoneCollider;

        private void Awake()
        {
            _zoneCollider = GetComponent<Collider>();
            if (_zoneCollider != null)
            {
                _zoneCollider.isTrigger = true;
            }
        }

        private void OnEnable()
        {
            if (!ActiveZones.Contains(this))
            {
                ActiveZones.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveZones.Remove(this);
        }

        public void ConfigureZone(FishingZoneId id, string displayName, float depth, List<FishSpawnWeightEntry> entries)
        {
            zoneId = id;
            zoneDisplayName = displayName;
            defaultWaterDepth = depth;
            spawnTable = entries ?? new List<FishSpawnWeightEntry>();
        }

        public bool ContainsPoint(Vector3 worldPosition)
        {
            if (_zoneCollider == null)
            {
                return false;
            }

            Vector3 closest = _zoneCollider.ClosestPoint(worldPosition);
            return (closest - worldPosition).sqrMagnitude < 0.001f;
        }

        /// <summary>
        /// Finds the FishingZoneVolume containing the given world position (or nearest fallback).
        /// </summary>
        public static bool TryGetZoneAtPosition(Vector3 worldPosition, out FishingZoneVolume zone)
        {
            for (int i = 0; i < ActiveZones.Count; i++)
            {
                FishingZoneVolume candidate = ActiveZones[i];
                if (candidate != null && candidate.ContainsPoint(worldPosition))
                {
                    zone = candidate;
                    return true;
                }
            }

            zone = null;
            return false;
        }

        /// <summary>
        /// Rolls a random FishDataSO from this zone's weighted table given the current shift phase and water depth.
        /// </summary>
        public FishDataSO RollFish(ShiftPhase phase, float measuredDepth, float rareMultiplier = 1f)
        {
            if (spawnTable == null || spawnTable.Count == 0)
            {
                return null;
            }

            float totalWeight = 0f;
            float[] weights = new float[spawnTable.Count];

            for (int i = 0; i < spawnTable.Count; i++)
            {
                FishSpawnWeightEntry entry = spawnTable[i];
                if (entry.fish == null || !entry.fish.IsActiveInPhase(phase))
                {
                    weights[i] = 0f;
                    continue;
                }

                float w = entry.baseWeight;
                if (phase == ShiftPhase.Dusk)
                {
                    w += entry.duskWeightBonus;
                }
                else if (phase == ShiftPhase.NightAvral)
                {
                    w += entry.nightWeightBonus;
                }

                if (entry.fish.rarity >= FishRarity.Rare)
                {
                    w *= Mathf.Max(0.1f, rareMultiplier);
                }

                // Soft preference for matching depth without completely zeroing out shallow/deep casts.
                if (measuredDepth > 0.1f)
                {
                    float minD = entry.fish.preferredDepthRange.x;
                    float maxD = entry.fish.preferredDepthRange.y;
                    if (measuredDepth < minD || measuredDepth > maxD)
                    {
                        w *= 0.45f;
                    }
                }

                weights[i] = Mathf.Max(0f, w);
                totalWeight += weights[i];
            }

            if (totalWeight <= 0.0001f)
            {
                return spawnTable[0].fish;
            }

            float roll = UnityEngine.Random.Range(0f, totalWeight);
            float cumulative = 0f;
            for (int i = 0; i < weights.Length; i++)
            {
                cumulative += weights[i];
                if (roll <= cumulative && spawnTable[i].fish != null)
                {
                    return spawnTable[i].fish;
                }
            }

            return spawnTable[spawnTable.Count - 1].fish;
        }
    }
}

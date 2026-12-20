using System.Collections.Generic;
using UnityEngine;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Central read-only registry for all FishDataSO, ShopItemSO, and ShiftConfigSO assets.
    /// Provides O(1) lookup by deterministic ushort NetId for network serialization.
    /// </summary>
    [CreateAssetMenu(fileName = "GameDatabase", menuName = "ZAO/Data/Game Database")]
    public class GameDatabaseSO : ScriptableObject
    {
        [Header("Registered Assets")]
        public List<FishDataSO> fishes = new List<FishDataSO>();
        public List<ShopItemSO> shopItems = new List<ShopItemSO>();
        public List<ShiftConfigSO> shifts = new List<ShiftConfigSO>();

        private readonly Dictionary<ushort, FishDataSO> _fishByNetId = new Dictionary<ushort, FishDataSO>();
        private readonly Dictionary<string, FishDataSO> _fishById = new Dictionary<string, FishDataSO>();
        private readonly Dictionary<ushort, ShopItemSO> _itemByNetId = new Dictionary<ushort, ShopItemSO>();
        private readonly Dictionary<string, ShopItemSO> _itemById = new Dictionary<string, ShopItemSO>();
        private readonly Dictionary<int, ShiftConfigSO> _shiftByNumber = new Dictionary<int, ShiftConfigSO>();

        private bool _isInitialized;

        private void OnEnable()
        {
            RebuildLookupTables();
        }

        /// <summary>
        /// Rebuilds internal dictionaries. Safe to call after Editor auto-generation.
        /// </summary>
        public void RebuildLookupTables()
        {
            _fishByNetId.Clear();
            _fishById.Clear();
            _itemByNetId.Clear();
            _itemById.Clear();
            _shiftByNumber.Clear();

            if (fishes != null)
            {
                for (int i = 0; i < fishes.Count; i++)
                {
                    FishDataSO fish = fishes[i];
                    if (fish == null)
                    {
                        continue;
                    }

                    ushort key = fish.netId != 0 ? fish.netId : (ushort)(i + 1);
                    _fishByNetId[key] = fish;

                    if (!string.IsNullOrEmpty(fish.id))
                    {
                        _fishById[fish.id] = fish;
                    }
                }
            }

            if (shopItems != null)
            {
                for (int i = 0; i < shopItems.Count; i++)
                {
                    ShopItemSO item = shopItems[i];
                    if (item == null)
                    {
                        continue;
                    }

                    ushort key = item.netId != 0 ? item.netId : (ushort)(i + 1);
                    _itemByNetId[key] = item;

                    if (!string.IsNullOrEmpty(item.id))
                    {
                        _itemById[item.id] = item;
                    }
                }
            }

            if (shifts != null)
            {
                for (int i = 0; i < shifts.Count; i++)
                {
                    ShiftConfigSO shift = shifts[i];
                    if (shift == null)
                    {
                        continue;
                    }

                    _shiftByNumber[shift.shiftNumber] = shift;
                }
            }

            _isInitialized = true;
        }

        /// <summary>
        /// Assigns sequential 1-based NetIds to all registered fish and shop items.
        /// Intended for Editor setup scripts.
        /// </summary>
        public void AssignSequentialNetIds()
        {
            if (fishes != null)
            {
                for (int i = 0; i < fishes.Count; i++)
                {
                    if (fishes[i] != null)
                    {
                        fishes[i].netId = (ushort)(i + 1);
                    }
                }
            }

            if (shopItems != null)
            {
                for (int i = 0; i < shopItems.Count; i++)
                {
                    if (shopItems[i] != null)
                    {
                        shopItems[i].netId = (ushort)(i + 1);
                    }
                }
            }

            RebuildLookupTables();
        }

        public bool TryGetFish(ushort netId, out FishDataSO fish)
        {
            EnsureInitialized();
            return _fishByNetId.TryGetValue(netId, out fish);
        }

        public FishDataSO GetFish(ushort netId)
        {
            EnsureInitialized();
            return _fishByNetId.TryGetValue(netId, out FishDataSO fish) ? fish : null;
        }

        public FishDataSO GetFishById(string id)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            return _fishById.TryGetValue(id, out FishDataSO fish) ? fish : null;
        }

        public bool TryGetShopItem(ushort netId, out ShopItemSO item)
        {
            EnsureInitialized();
            return _itemByNetId.TryGetValue(netId, out item);
        }

        public ShopItemSO GetShopItem(ushort netId)
        {
            EnsureInitialized();
            return _itemByNetId.TryGetValue(netId, out ShopItemSO item) ? item : null;
        }

        public ShopItemSO GetShopItemById(string id)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            return _itemById.TryGetValue(id, out ShopItemSO item) ? item : null;
        }

        public ShiftConfigSO GetShift(int shiftNumber)
        {
            EnsureInitialized();
            return _shiftByNumber.TryGetValue(shiftNumber, out ShiftConfigSO shift) ? shift : null;
        }

        private void EnsureInitialized()
        {
            if (!_isInitialized)
            {
                RebuildLookupTables();
            }
        }
    }
}

using UnityEngine;

namespace ZaoLastCatch.Core
{
    public enum ShopItemCategory
    {
        Rod = 0,
        Bait = 1,
        BoatUpgrade = 2,
        Gear = 3
    }

    /// <summary>
    /// Purchasable item or upgrade in the ZAO-Snab terminal.
    /// </summary>
    [CreateAssetMenu(fileName = "Item_New", menuName = "ZAO/Data/Shop Item")]
    public class ShopItemSO : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Deterministic network ID assigned by GameDatabaseSO (0 = invalid).")]
        public ushort netId;
        public string id = "item_unknown";
        public ShopItemCategory category = ShopItemCategory.Gear;
        public string displayName = "Удочка «Стеклопласт-84»";
        [TextArea(2, 4)]
        public string funnyDescription = "Списана с баланса профсоюза в 1989 году. Гнётся в кольцо, но не сдаётся.";

        [Header("Economy & Unlock")]
        public int priceRubles = 50;
        [Range(1, 5)]
        public int requiredShift = 1;
        public bool isConsumable;
        public float weightKg = 1.5f;

        [Header("Bonus Parameters")]
        [Tooltip("Primary numeric bonus (e.g., max line strength, cast range multiplier, cargo kg, heal HP).")]
        public float primaryBonusValue = 1.25f;
        [Tooltip("Secondary numeric bonus (e.g., bite speed bonus, roll angle bonus, battery duration).")]
        public float secondaryBonusValue = 0f;
        [Tooltip("Optional semantic key for the bonus (e.g., 'rod_strength', 'boat_motor', 'boat_gunwales', 'defib').")]
        public string bonusTag = string.Empty;

        [Header("Assets")]
        public GameObject handViewPrefab;
        public GameObject worldPrefab;
        public Sprite icon;
    }
}

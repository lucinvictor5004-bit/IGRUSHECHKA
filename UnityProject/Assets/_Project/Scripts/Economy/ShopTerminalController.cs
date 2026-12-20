using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Economy
{
    /// <summary>
    /// ZAO-Snab shop terminal: purchases ShopItemSO from GameDatabaseSO using the shared brigade budget,
    /// spawns physical items or applies boat/rod upgrades across the session.
    /// </summary>
    public class ShopTerminalController : NetworkBehaviour, IInteractable
    {
        public static ShopTerminalController Instance { get; private set; }

        [Header("References")]
        [SerializeField] private GameDatabaseSO gameDatabase;
        [SerializeField] private Transform deliveryDropPoint;

        public event Action OnShopTerminalOpened;
        public event Action<ushort, string> OnItemPurchased;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        public override void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            base.OnDestroy();
        }

        public GameDatabaseSO Database => gameDatabase;

        [Rpc(SendTo.Server)]
        public void RequestPurchaseItemServerRpc(ushort itemNetId, ulong buyerClientId)
        {
            if (!IsServer || gameDatabase == null)
            {
                return;
            }

            if (!gameDatabase.TryGetShopItem(itemNetId, out ShopItemSO item) || item == null)
            {
                return;
            }

            ShiftCycleManager shiftMgr = ShiftCycleManager.Instance;
            if (shiftMgr == null || !shiftMgr.TrySpendBudgetOnServer(item.priceRubles))
            {
                return;
            }

            ApplyPurchasedItemOnServer(item, buyerClientId);
            NotifyItemPurchasedClientRpc(itemNetId, item.displayName);
        }

        private void ApplyPurchasedItemOnServer(ShopItemSO item, ulong buyerClientId)
        {
            switch (item.category)
            {
                case ShopItemCategory.BoatUpgrade:
                    ApplyBoatUpgradeOnServer(item);
                    break;

                case ShopItemCategory.Rod:
                case ShopItemCategory.Bait:
                    ApplyRodOrBaitUpgradeOnServer(item, buyerClientId);
                    break;

                case ShopItemCategory.Gear:
                    SpawnWorldGearOnServer(item);
                    break;
            }
        }

        private static void ApplyBoatUpgradeOnServer(ShopItemSO item)
        {
            BoatBuoyancyController boat = FindFirstObjectByType<BoatBuoyancyController>();
            BoatHelmController helm = FindFirstObjectByType<BoatHelmController>();

            if (item.bonusTag == "boat_gunwales" && boat != null)
            {
                boat.SetInflatableGunwalesUpgrade(true);
            }
            else if (item.bonusTag == "boat_motor" && helm != null)
            {
                helm.SetMotorUpgradeOnServer(true);
            }
            else if (item.bonusTag == "boat_spotlight" && helm != null)
            {
                helm.IsSpotlightOn.Value = true;
            }
            else if (boat != null)
            {
                boat.SetInflatableGunwalesUpgrade(true);
            }
        }

        private void ApplyRodOrBaitUpgradeOnServer(ShopItemSO item, ulong buyerClientId)
        {
            if (NetworkManager == null || NetworkManager.ConnectedClients == null)
            {
                return;
            }

            if (NetworkManager.ConnectedClients.TryGetValue(buyerClientId, out NetworkClient client) &&
                client.PlayerObject != null)
            {
                FishingRodController rod = client.PlayerObject.GetComponent<FishingRodController>();
                if (rod != null)
                {
                    float strength = item.category == ShopItemCategory.Rod ? Mathf.Max(1f, item.primaryBonusValue) : -1f;
                    float baitSpeed = item.category == ShopItemCategory.Bait ? Mathf.Max(1f, item.primaryBonusValue) : -1f;
                    rod.ApplyRodUpgrade(strength, baitSpeed);
                }
            }
        }

        private void SpawnWorldGearOnServer(ShopItemSO item)
        {
            if (item.worldPrefab == null)
            {
                return;
            }

            Vector3 dropPos = deliveryDropPoint != null
                ? deliveryDropPoint.position + Vector3.up * 4.5f
                : transform.position + transform.forward * 2.5f + Vector3.up * 4.5f;

            GameObject go = Instantiate(item.worldPrefab, dropPos, Quaternion.identity);
            NetworkObject netObj = go.GetComponent<NetworkObject>();
            if (netObj != null)
            {
                netObj.Spawn(true);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyItemPurchasedClientRpc(ushort itemNetId, string displayName)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.UiClick, transform.position);
            }

            OnItemPurchased?.Invoke(itemNetId, displayName);
        }

        #region IInteractable

        public string GetPromptText(GameObject interactor)
        {
            int budget = ShiftCycleManager.Instance != null ? ShiftCycleManager.Instance.BrigadeBudgetRubles.Value : 0;
            return $"[E] Открыть терминал «ЗАО-Снаб» (Бюджет: {budget} ₽)";
        }

        public bool CanInteract(GameObject interactor)
        {
            return IsSpawned && interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            OnShopTerminalOpened?.Invoke();
        }

        #endregion
    }
}

using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Audio;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Economy
{
    /// <summary>
    /// Bunker scales delivery trigger: weighs CarryableItem (fish, Eldar's rooster box,
    /// downed teammate body for 15 rubles, or Boss Gendir-01 carcass), awards rubles,
    /// updates encyclopedia via SaveProgressManager, plays sfx_scale_weigh_ding, and notifies Zinaida.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ScalesDeliveryZone : NetworkBehaviour, IInteractable
    {
        [Header("References")]
        [SerializeField] private GameDatabaseSO gameDatabase;
        [SerializeField] private ushort bossFishNetId = 14;

        public event Action<string, float, int> OnItemWeighed;

        private void Awake()
        {
            Collider col = GetComponent<Collider>();
            if (col != null)
            {
                col.isTrigger = true;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!IsSpawned || !IsServer || other == null)
            {
                return;
            }

            if (ShiftCycleManager.Instance != null && !ShiftCycleManager.Instance.IsBunkerOpen.Value)
            {
                return;
            }

            // 1. Check if a downed teammate body was placed on the scales!
            PlayerHealthAndRagdoll downedPlayer = other.GetComponentInParent<PlayerHealthAndRagdoll>();
            if (downedPlayer != null && downedPlayer.IsDowned.Value && !downedPlayer.IsSoldAsBiomass.Value)
            {
                int biomassRubles = downedPlayer.SellBodyOnScales();
                if (biomassRubles > 0)
                {
                    ShiftCycleManager.Instance?.AddCollectedRublesOnServer(biomassRubles);
                    DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.TeammateSold);
                    NotifyItemWeighedClientRpc("Биомасса штатная (б/у)", 75f, biomassRubles, 0);
                }
                return;
            }

            // 2. Check standard CarryableItem (fish, rooster crate, boss carcass).
            CarryableItem item = other.GetComponentInParent<CarryableItem>();
            if (item == null || !item.IsSpawned || item.IsPlayerBody)
            {
                return;
            }

            WeighCarryableOnServer(item);
        }

        private void WeighCarryableOnServer(CarryableItem item)
        {
            string itemName = item.ItemDisplayName;
            float weightKg = item.MassKg;
            int saleValue = item.GetCurrentSaleValue();
            ushort fishId = item.FishNetId;

            bool isBossCarcass = (bossFishNetId != 0 && fishId == bossFishNetId) || weightKg >= 300f;
            if (!isBossCarcass && gameDatabase != null && gameDatabase.TryGetFish(fishId, out FishDataSO fishData))
            {
                isBossCarcass = fishData.weightCategory == FishWeightCategory.GiantBoss;
            }

            ShiftCycleManager.Instance?.AddCollectedRublesOnServer(saleValue);
            NotifyItemWeighedClientRpc(itemName, weightKg, saleValue, fishId);

            if (isBossCarcass)
            {
                ShiftCycleManager.Instance?.TriggerBossVictoryOnServer();
            }
            else if (gameDatabase != null && gameDatabase.TryGetFish(fishId, out FishDataSO specialFish) &&
                     specialFish.uniqueEffect == FishUniqueEffect.RoosterEasterEgg)
            {
                DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                    $"Принята «{itemName}» ({weightKg:F1} кг) на {saleValue} ₽! Откуда на болоте петухи на племя?!");
            }

            NetworkObject netObj = item.GetComponent<NetworkObject>();
            if (netObj != null && netObj.IsSpawned)
            {
                netObj.Despawn(true);
            }
            else
            {
                Destroy(item.gameObject);
            }
        }

        public string GetPromptText(GameObject interactor)
        {
            if (interactor != null)
            {
                PlayerCarryController carry = interactor.GetComponentInParent<PlayerCarryController>();
                if (carry != null && carry.IsCarrying && carry.CurrentlyCarriedItem != null)
                {
                    CarryableItem it = carry.CurrentlyCarriedItem;
                    return $"[E] Сдать на весы: {it.ItemDisplayName} (+{it.GetCurrentSaleValue()} ₽)";
                }
            }

            if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
            {
                int col = ShiftCycleManager.Instance.CollectedShiftRubles.Value;
                int quota = ShiftCycleManager.Instance.CurrentQuotaRubles.Value;
                return col >= quota
                    ? $"[E] СДАТЬ СМЕНУ И ПОЛУЧИТЬ ПРЕМИЮ! ({col}/{quota} ₽)"
                    : $"[E] Завершить смену досрочно ({col}/{quota} ₽)";
            }

            return "[E] Весы ЗАО (Сдать улов / смену)";
        }

        public bool CanInteract(GameObject interactor) => true;

        public void Interact(GameObject interactor)
        {
            if (interactor == null) return;
            PlayerCarryController carry = interactor.GetComponentInParent<PlayerCarryController>();
            if (carry != null && carry.IsCarrying && carry.CurrentlyCarriedItem != null)
            {
                CarryableItem held = carry.CurrentlyCarriedItem;
                carry.ReleaseCurrentItem(applyThrow: false, 0f);
                if (IsSpawned && held.IsSpawned)
                {
                    SubmitItemByNetIdServerRpc(held.NetworkObjectId);
                }
                else
                {
                    WeighCarryableOnServer(held);
                }
                return;
            }

            if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsSpawned)
            {
                ShiftCycleManager.Instance.RequestFinishShiftServerRpc();
            }
        }

        [Rpc(SendTo.Server)]
        private void SubmitItemByNetIdServerRpc(ulong itemNetObjId)
        {
            if (!IsServer || NetworkManager == null) return;
            if (NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(itemNetObjId, out NetworkObject obj))
            {
                CarryableItem item = obj.GetComponent<CarryableItem>();
                if (item != null)
                {
                    WeighCarryableOnServer(item);
                }
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyItemWeighedClientRpc(string displayName, float weightKg, int rublesAwarded, ushort fishNetId)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.ScaleWeighDing, transform.position);
            }

            if (fishNetId != 0 && SaveProgressManager.Instance != null)
            {
                SaveProgressManager.Instance.RecordFishCaught(fishNetId, weightKg);
            }

            ZaoLastCatch.UI.GameHudUI.PushEvent($"Сдано: {displayName} (+{rublesAwarded} ₽)", new Color(0.39f, 0.83f, 0.44f, 1f));
            OnItemWeighed?.Invoke(displayName, weightKg, rublesAwarded);
        }
    }
}

using UnityEngine;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    /// <summary>
    /// Рыбнадзор-Фантом: patrols on a ghost cutter with flashing beacon light,
    /// demands «талон на карася», distracted by any nearby dropped fish (bribe),
    /// otherwise fines the brigade and knocks the player into a 5-second ragdoll!
    /// </summary>
    public class FishInspectorPhantomAI : ThreatBaseAI
    {
        [Header("Fish Inspector Specifics")]
        [SerializeField] private Light sirenLight;
        [SerializeField] private float bribeDetectRadius = 6.5f;
        [SerializeField] private int fineAmountRubles = 35;
        [SerializeField] private float knockoutSeconds = 5f;
        [SerializeField] private float batonDamage = 18f;

        private readonly Collider[] _overlapBuffer = new Collider[12];
        private float _sirenFlashTimer;

        protected override void Awake()
        {
            isWaterCreature = true;
            base.Awake();
        }

        protected override void Update()
        {
            base.Update();

            // Client & Host visual flashing siren beacon.
            if (sirenLight != null)
            {
                _sirenFlashTimer += Time.deltaTime * 6f;
                sirenLight.color = Mathf.Sin(_sirenFlashTimer) > 0f ? Color.red : Color.blue;
                sirenLight.intensity = CurrentState.Value == ThreatState.Countered ? 0.5f : 4.5f;
            }
        }

        protected override void OnPatrolTick(float dt)
        {
            base.OnPatrolTick(dt);

            PlayerHealthAndRagdoll candidate = FindNearestLivingPlayer(detectionRange);
            if (candidate != null)
            {
                CurrentTarget = candidate.transform;
                DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                    "Рыбнадзор-Фантом требует талон на карася! Бросьте ему карася как взятку или уплывайте!", 4.5f);
                TransitionToState(ThreatState.Telegraph);
            }
        }

        protected override void OnTelegraphTick(float dt)
        {
            if (TryConsumeFishBribeOnServer())
            {
                CounterThreatOnServer(8f);
                return;
            }

            base.OnTelegraphTick(dt);
        }

        protected override void OnAttackTick(float dt)
        {
            if (TryConsumeFishBribeOnServer())
            {
                CounterThreatOnServer(8f);
                return;
            }

            if (CurrentTarget == null)
            {
                TransitionToState(ThreatState.Cooldown);
                return;
            }

            MoveToward(CurrentTarget.position, chaseSpeed, dt);

            if (Vector3.Distance(transform.position, CurrentTarget.position) <= attackRange)
            {
                PlayerHealthAndRagdoll targetHealth = CurrentTarget.GetComponent<PlayerHealthAndRagdoll>();
                if (targetHealth != null)
                {
                    targetHealth.ApplyDamage(batonDamage, DamageSource.ThreatAttack);
                    Vector3 knockDir = (CurrentTarget.position - transform.position).normalized + Vector3.up * 0.4f;
                    targetHealth.TriggerTemporaryRagdoll(knockoutSeconds, knockDir.normalized * 7.5f);
                }

                ShiftCycleManager.Instance?.ApplyFineOnServer(fineAmountRubles);
                DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.InspectorFine);
                TransitionToState(ThreatState.Cooldown);
            }
            else if (Vector3.Distance(transform.position, CurrentTarget.position) > detectionRange * 1.6f)
            {
                TransitionToState(ThreatState.Cooldown);
            }
        }

        private bool TryConsumeFishBribeOnServer()
        {
            int hits = Physics.OverlapSphereNonAlloc(transform.position, bribeDetectRadius, _overlapBuffer);
            for (int i = 0; i < hits; i++)
            {
                CarryableItem item = _overlapBuffer[i].GetComponentInParent<CarryableItem>();
                if (item != null && item.IsSpawned && !item.IsPlayerBody && item.ActiveHolderCount == 0 && item.FishNetId != 0)
                {
                    Unity.Netcode.NetworkObject netObj = item.GetComponent<Unity.Netcode.NetworkObject>();
                    if (netObj != null && netObj.IsSpawned)
                    {
                        netObj.Despawn(true);
                    }
                    else
                    {
                        Destroy(item.gameObject);
                    }

                    DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                        "Рыбнадзор принял карася в качестве «талона» и отстал!", 4f);
                    return true;
                }
            }

            return false;
        }
    }
}

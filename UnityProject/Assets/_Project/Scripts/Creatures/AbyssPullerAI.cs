using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    /// <summary>
    /// Тягун-Омутник: giant Deep Pit tentacle that telegraphs with rumble and water bubbles,
    /// grabs the boat or swimming players, and is countered by the bow spotlight beam or thrown fish.
    /// </summary>
    public class AbyssPullerAI : ThreatBaseAI
    {
        [Header("Abyss Puller Settings")]
        [SerializeField] private float grabBoatForce = 2600f;
        [SerializeField] private float tentacleDamage = 25f;
        [SerializeField] private float spotlightCounterRange = 22f;
        [SerializeField] private float fishOfferRadius = 8f;

        private BoatBuoyancyController _targetBoat;
        private float _attackDurationTimer;
        private readonly Collider[] _offerBuffer = new Collider[10];

        protected override void Awake()
        {
            isWaterCreature = true;
            base.Awake();
        }

        protected override void OnPatrolTick(float dt)
        {
            base.OnPatrolTick(dt);

            BoatBuoyancyController boat = FindFirstObjectByType<BoatBuoyancyController>();
            if (boat != null && Vector3.Distance(transform.position, boat.transform.position) <= detectionRange)
            {
                _targetBoat = boat;
                CurrentTarget = boat.transform;
                GameJuiceController.Instance?.SpawnWaterSplash(transform.position, heavy: true);
                TransitionToState(ThreatState.Telegraph);
                return;
            }

            PlayerHealthAndRagdoll swimmer = FindNearestLivingPlayer(detectionRange * 0.85f);
            if (swimmer != null)
            {
                _targetBoat = null;
                CurrentTarget = swimmer.transform;
                GameJuiceController.Instance?.SpawnWaterSplash(transform.position, heavy: true);
                TransitionToState(ThreatState.Telegraph);
            }
        }

        protected override void OnTelegraphTick(float dt)
        {
            if (IsCounteredBySpotlightOrFish())
            {
                CounterThreatOnServer(7f);
                return;
            }

            base.OnTelegraphTick(dt);
            if (CurrentState.Value == ThreatState.Attack)
            {
                _attackDurationTimer = 3.5f;
            }
        }

        protected override void OnAttackTick(float dt)
        {
            if (IsCounteredBySpotlightOrFish())
            {
                CounterThreatOnServer(7f);
                return;
            }

            _attackDurationTimer -= dt;
            if (_attackDurationTimer <= 0f || CurrentTarget == null)
            {
                TransitionToState(ThreatState.Cooldown);
                return;
            }

            MoveToward(CurrentTarget.position, chaseSpeed, dt);

            if (_targetBoat != null && _targetBoat.HullRigidbody != null &&
                Vector3.Distance(transform.position, _targetBoat.transform.position) <= attackRange * 2f)
            {
                // Yank boat side downward to induce dramatic heel!
                Vector3 pullPoint = _targetBoat.transform.position + _targetBoat.transform.right * 0.8f;
                _targetBoat.HullRigidbody.AddForceAtPosition(Vector3.down * grabBoatForce, pullPoint, ForceMode.Force);
            }
            else if (CurrentTarget != null && Vector3.Distance(transform.position, CurrentTarget.position) <= attackRange)
            {
                PlayerHealthAndRagdoll health = CurrentTarget.GetComponent<PlayerHealthAndRagdoll>();
                if (health != null)
                {
                    health.ApplyDamage(tentacleDamage, DamageSource.ThreatAttack);
                    health.TriggerTemporaryRagdoll(2.5f, Vector3.down * 5f);
                }

                TransitionToState(ThreatState.Cooldown);
            }
        }

        private bool IsCounteredBySpotlightOrFish()
        {
            // 1. Check bow spotlight shining at the Abyss Puller.
            BoatHelmController helm = FindFirstObjectByType<BoatHelmController>();
            if (helm != null && helm.IsSpotlightOn.Value)
            {
                Vector3 toTentacle = transform.position - helm.transform.position;
                if (toTentacle.magnitude <= spotlightCounterRange &&
                    Vector3.Dot(helm.transform.forward.normalized, toTentacle.normalized) > 0.78f)
                {
                    return true;
                }
            }

            // 2. Check thrown fish offering nearby.
            int hits = Physics.OverlapSphereNonAlloc(transform.position, fishOfferRadius, _offerBuffer);
            for (int i = 0; i < hits; i++)
            {
                CarryableItem item = _offerBuffer[i].GetComponentInParent<CarryableItem>();
                if (item != null && item.IsSpawned && !item.IsPlayerBody && item.ActiveHolderCount == 0 && item.FishNetId != 0)
                {
                    Unity.Netcode.NetworkObject netObj = item.GetComponent<Unity.Netcode.NetworkObject>();
                    if (netObj != null && netObj.IsSpawned) netObj.Despawn(true);
                    else Destroy(item.gameObject);
                    return true;
                }
            }

            return false;
        }
    }
}

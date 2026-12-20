using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    public enum ThreatState : byte
    {
        Patrol = 0,
        Telegraph = 1,
        Attack = 2,
        Countered = 3,
        Cooldown = 4
    }

    /// <summary>
    /// Host-authoritative base AI for all «Гнилой Затон» threats.
    /// Supports both NavMeshAgent (land/amphibious) and wave-following water movement.
    /// </summary>
    public abstract class ThreatBaseAI : NetworkBehaviour
    {
        [Header("Configuration (SO)")]
        [SerializeField] protected ThreatConfigSO threatConfig;
        [SerializeField] protected string threatId = "fish_inspector";

        [Header("Base Threat Movement")]
        [SerializeField] protected bool isWaterCreature;
        [SerializeField] protected float patrolSpeed = 3.2f;
        [SerializeField] protected float chaseSpeed = 5.4f;
        [SerializeField] protected float patrolRadius = 18f;
        [SerializeField] protected float detectionRange = 20f;
        [SerializeField] protected float attackRange = 2.8f;

        [Header("State Timings")]
        [SerializeField] protected float telegraphDuration = 1.4f;
        [SerializeField] protected float counteredDuration = 4.5f;
        [SerializeField] protected float cooldownDuration = 3.5f;

        public NetworkVariable<ThreatState> CurrentState { get; } = new NetworkVariable<ThreatState>(
            ThreatState.Patrol,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public event Action<ThreatState> OnThreatStateChanged;

        protected NavMeshAgent Agent;
        protected Vector3 HomePosition;
        protected Vector3 CurrentPatrolTarget;
        protected Transform CurrentTarget;
        protected float StateTimer;

        protected float ConfiguredAttackDamage = 25f;

        protected virtual void Awake()
        {
            ApplyThreatConfig();
            Agent = GetComponent<NavMeshAgent>();
            HomePosition = transform.position;
            PickNewPatrolPoint();
        }

        /// <summary>
        /// Applies centralized ThreatConfigSO parameters when assigned (zero magic numbers).
        /// </summary>
        protected void ApplyThreatConfig()
        {
            if (threatConfig == null || string.IsNullOrEmpty(threatId))
            {
                return;
            }

            if (threatConfig.TryGetEntry(threatId, out ThreatTuningEntry entry))
            {
                telegraphDuration = entry.telegraphDuration;
                detectionRange = entry.detectionRadius;
                attackRange = entry.attackRange;
                patrolSpeed = entry.patrolSpeed;
                chaseSpeed = entry.chaseSpeed;
                counteredDuration = entry.stunCounterplayDuration;
                cooldownDuration = entry.respawnCooldownSeconds;
                ConfiguredAttackDamage = entry.attackDamage;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            HomePosition = transform.position;
            CurrentState.OnValueChanged += HandleStateChanged;

            if (!IsServer && Agent != null)
            {
                Agent.enabled = false;
            }
        }

        public override void OnNetworkDespawn()
        {
            CurrentState.OnValueChanged -= HandleStateChanged;
            base.OnNetworkDespawn();
        }

        protected virtual void Update()
        {
            if (!IsSpawned || !IsServer)
            {
                return;
            }

            TickServerAI(Time.deltaTime);
        }

        protected virtual void TickServerAI(float dt)
        {
            switch (CurrentState.Value)
            {
                case ThreatState.Patrol:
                    OnPatrolTick(dt);
                    break;
                case ThreatState.Telegraph:
                    OnTelegraphTick(dt);
                    break;
                case ThreatState.Attack:
                    OnAttackTick(dt);
                    break;
                case ThreatState.Countered:
                    StateTimer -= dt;
                    if (StateTimer <= 0f)
                    {
                        TransitionToState(ThreatState.Cooldown);
                    }
                    break;
                case ThreatState.Cooldown:
                    StateTimer -= dt;
                    MoveToward(HomePosition, patrolSpeed * 0.75f, dt);
                    if (StateTimer <= 0f)
                    {
                        TransitionToState(ThreatState.Patrol);
                    }
                    break;
            }
        }

        protected virtual void OnPatrolTick(float dt)
        {
            if (Vector3.Distance(transform.position, CurrentPatrolTarget) < 2f)
            {
                PickNewPatrolPoint();
            }

            MoveToward(CurrentPatrolTarget, patrolSpeed, dt);
        }

        protected virtual void OnTelegraphTick(float dt)
        {
            StateTimer -= dt;
            if (CurrentTarget != null)
            {
                LookAtTargetXZ(CurrentTarget.position, dt * 6f);
            }

            if (StateTimer <= 0f)
            {
                TransitionToState(ThreatState.Attack);
            }
        }

        protected abstract void OnAttackTick(float dt);

        public virtual void CounterThreatOnServer(float stunDuration = -1f)
        {
            if (!IsServer)
            {
                return;
            }

            StateTimer = stunDuration > 0f ? stunDuration : counteredDuration;
            CurrentTarget = null;
            CurrentState.Value = ThreatState.Countered;
        }

        protected void TransitionToState(ThreatState next)
        {
            CurrentState.Value = next;
            StateTimer = next switch
            {
                ThreatState.Telegraph => telegraphDuration,
                ThreatState.Countered => counteredDuration,
                ThreatState.Cooldown => cooldownDuration,
                _ => 0f
            };
        }

        protected void MoveToward(Vector3 destination, float speed, float dt)
        {
            if (!isWaterCreature && Agent != null && Agent.enabled && Agent.isOnNavMesh)
            {
                Agent.speed = speed;
                Agent.SetDestination(destination);
                return;
            }

            Vector3 targetPos = destination;
            if (isWaterCreature && WaveHeightProvider.Instance != null)
            {
                targetPos.y = WaveHeightProvider.Instance.GetHeightAt(destination);
            }

            Vector3 delta = targetPos - transform.position;
            Vector3 flatDelta = new Vector3(delta.x, 0f, delta.z);
            if (flatDelta.sqrMagnitude > 0.01f)
            {
                LookAtTargetXZ(targetPos, dt * 5f);
                Vector3 step = flatDelta.normalized * (speed * dt);
                transform.position = new Vector3(
                    transform.position.x + step.x,
                    Mathf.Lerp(transform.position.y, targetPos.y, dt * 4f),
                    transform.position.z + step.z);
            }
        }

        protected void LookAtTargetXZ(Vector3 targetPos, float lerpFactor)
        {
            Vector3 dir = targetPos - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f)
            {
                return;
            }

            Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(lerpFactor));
        }

        protected void PickNewPatrolPoint()
        {
            Vector2 circle = UnityEngine.Random.insideUnitCircle * patrolRadius;
            CurrentPatrolTarget = HomePosition + new Vector3(circle.x, 0f, circle.y);
        }

        protected PlayerHealthAndRagdoll FindNearestLivingPlayer(float maxDistance)
        {
            if (NetworkManager == null || NetworkManager.ConnectedClientsList == null)
            {
                return null;
            }

            PlayerHealthAndRagdoll best = null;
            float bestSqr = maxDistance * maxDistance;

            for (int i = 0; i < NetworkManager.ConnectedClientsList.Count; i++)
            {
                NetworkObject playerObj = NetworkManager.ConnectedClientsList[i].PlayerObject;
                if (playerObj == null)
                {
                    continue;
                }

                PlayerHealthAndRagdoll health = playerObj.GetComponent<PlayerHealthAndRagdoll>();
                if (health == null || health.IsDowned.Value || health.IsSoldAsBiomass.Value)
                {
                    continue;
                }

                float sqr = (playerObj.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = health;
                }
            }

            return best;
        }

        private void HandleStateChanged(ThreatState previousValue, ThreatState newValue)
        {
            if (newValue == ThreatState.Telegraph && AudioManager.Instance != null)
            {
                float vol = threatConfig != null ? threatConfig.telegraphAudioVolume : 0.9f;
                AudioManager.Instance.PlaySfx(SfxId.BoatCreak, transform.position, vol);
            }

            OnThreatStateChanged?.Invoke(newValue);
        }
    }
}

using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    /// <summary>
    /// Пиявка-Бухгалтер: latches onto a player, slows them down and drains rubles + HP («Налоговый вычет»).
    /// Countered by a teammate hitting/interacting [E] to knock it off, or by an electric shock.
    /// </summary>
    public class AccountantLeechAI : ThreatBaseAI, IInteractable
    {
        [Header("Tax Drain Settings")]
        [SerializeField] private float drainTickInterval = 1.5f;
        [SerializeField] private float hpDrainPerTick = 5f;
        [SerializeField] private int rublesDrainPerTick = 8;
        [SerializeField] private float slowDisplacementStrength = 2.0f;

        public NetworkVariable<bool> IsLatched { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private PlayerHealthAndRagdoll _latchedVictim;
        private float _drainTimer;

        protected override void OnPatrolTick(float dt)
        {
            base.OnPatrolTick(dt);

            PlayerHealthAndRagdoll candidate = FindNearestLivingPlayer(detectionRange * 0.7f);
            if (candidate != null)
            {
                CurrentTarget = candidate.transform;
                TransitionToState(ThreatState.Telegraph);
            }
        }

        protected override void OnAttackTick(float dt)
        {
            if (IsLatched.Value)
            {
                UpdateLatchedDrainOnServer(dt);
                return;
            }

            if (CurrentTarget == null)
            {
                TransitionToState(ThreatState.Cooldown);
                return;
            }

            MoveToward(CurrentTarget.position, chaseSpeed, dt);

            if (Vector3.Distance(transform.position, CurrentTarget.position) <= attackRange * 0.75f)
            {
                PlayerHealthAndRagdoll victim = CurrentTarget.GetComponent<PlayerHealthAndRagdoll>();
                if (victim != null && !victim.IsDowned.Value)
                {
                    _latchedVictim = victim;
                    IsLatched.Value = true;
                    _drainTimer = drainTickInterval;
                }
            }
        }

        private void UpdateLatchedDrainOnServer(float dt)
        {
            if (_latchedVictim == null || _latchedVictim.IsDowned.Value)
            {
                DetachOnServer();
                return;
            }

            transform.position = _latchedVictim.transform.position + Vector3.up * 1.0f - _latchedVictim.transform.forward * 0.35f;

            // Gentle drag slowdown while latched.
            FirstPersonPlayerController fp = _latchedVictim.GetComponent<FirstPersonPlayerController>();
            if (fp != null)
            {
                fp.AddExternalDisplacement(-_latchedVictim.transform.forward * (slowDisplacementStrength * dt));
            }

            _drainTimer -= dt;
            if (_drainTimer <= 0f)
            {
                _drainTimer = drainTickInterval;
                _latchedVictim.ApplyDamage(hpDrainPerTick, DamageSource.ThreatAttack);
                ShiftCycleManager.Instance?.ApplyFineOnServer(rublesDrainPerTick);
            }
        }

        public void KnockOffByElectricOrOarOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            DetachOnServer();
            CounterThreatOnServer(6f);
        }

        private void DetachOnServer()
        {
            IsLatched.Value = false;
            _latchedVictim = null;
            TransitionToState(ThreatState.Cooldown);
        }

        [Rpc(SendTo.Server)]
        private void RequestKnockOffServerRpc()
        {
            KnockOffByElectricOrOarOnServer();
        }

        #region IInteractable

        public string GetPromptText(GameObject interactor)
        {
            return "[E] Сбить Пиявку-Бухгалтера веслом!";
        }

        public bool CanInteract(GameObject interactor)
        {
            return IsSpawned && IsLatched.Value && interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            if (CanInteract(interactor))
            {
                RequestKnockOffServerRpc();
            }
        }

        #endregion
    }
}

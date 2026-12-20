using UnityEngine;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    /// <summary>
    /// Камышник-Шептун: blind swamp stalker that polls PlayerVoiceNoiseEmitter.TryGetLoudestNoiseInRange(...),
    /// stalks shouting players, scares and knocks them into ragdoll; countered by silence or a thrown distraction item.
    /// </summary>
    public class ReedWhispererAI : ThreatBaseAI
    {
        [Header("Hearing & Counter")]
        [SerializeField] private float hearingSensitivity = 1.25f;
        [SerializeField] private float noiseMaxAgeSeconds = 2.5f;
        [SerializeField] private float minLoudnessToAggro = 0.22f;
        [SerializeField] private float silenceLoseInterestSeconds = 3.0f;
        [SerializeField] private float scareDamage = 22f;
        [SerializeField] private float distractionRadius = 7.5f;

        private Vector3 _lastHeardNoisePos;
        private float _silenceTimer;
        private readonly Collider[] _distractionBuffer = new Collider[8];

        protected override void OnPatrolTick(float dt)
        {
            base.OnPatrolTick(dt);

            if (PlayerVoiceNoiseEmitter.TryGetLoudestNoiseInRange(
                    transform.position,
                    hearingSensitivity,
                    noiseMaxAgeSeconds,
                    out Vector3 noisePos,
                    out float loudness,
                    out PlayerVoiceNoiseEmitter source) &&
                loudness >= minLoudnessToAggro &&
                source != null)
            {
                _lastHeardNoisePos = noisePos;
                CurrentTarget = source.transform;
                _silenceTimer = 0f;
                TransitionToState(ThreatState.Telegraph);
            }
        }

        protected override void OnTelegraphTick(float dt)
        {
            if (CheckThrownDistractionOnServer())
            {
                CounterThreatOnServer(5.5f);
                return;
            }

            base.OnTelegraphTick(dt);
        }

        protected override void OnAttackTick(float dt)
        {
            if (CheckThrownDistractionOnServer())
            {
                CounterThreatOnServer(5.5f);
                return;
            }

            // Re-poll microphone noise: if the victim stays completely quiet, Whisperer loses track!
            if (PlayerVoiceNoiseEmitter.TryGetLoudestNoiseInRange(
                    transform.position,
                    hearingSensitivity,
                    noiseMaxAgeSeconds,
                    out Vector3 noisePos,
                    out float loudness,
                    out PlayerVoiceNoiseEmitter source) &&
                loudness >= minLoudnessToAggro * 0.7f &&
                source != null)
            {
                _lastHeardNoisePos = noisePos;
                CurrentTarget = source.transform;
                _silenceTimer = 0f;
            }
            else
            {
                _silenceTimer += dt;
                if (_silenceTimer >= silenceLoseInterestSeconds)
                {
                    CounterThreatOnServer(2.5f);
                    return;
                }
            }

            MoveToward(_lastHeardNoisePos, chaseSpeed, dt);

            if (CurrentTarget != null && Vector3.Distance(transform.position, CurrentTarget.position) <= attackRange)
            {
                PlayerHealthAndRagdoll health = CurrentTarget.GetComponent<PlayerHealthAndRagdoll>();
                if (health != null)
                {
                    health.ApplyDamage(scareDamage, DamageSource.ThreatAttack);
                    Vector3 push = (CurrentTarget.position - transform.position).normalized + Vector3.up * 0.35f;
                    health.TriggerTemporaryRagdoll(2.2f, push.normalized * 8f);
                }

                TransitionToState(ThreatState.Cooldown);
            }
        }

        private bool CheckThrownDistractionOnServer()
        {
            int hits = Physics.OverlapSphereNonAlloc(transform.position, distractionRadius, _distractionBuffer);
            for (int i = 0; i < hits; i++)
            {
                CarryableItem item = _distractionBuffer[i].GetComponentInParent<CarryableItem>();
                if (item != null && item.ActiveHolderCount == 0)
                {
                    Rigidbody rb = item.GetComponent<Rigidbody>();
                    if (rb != null && rb.linearVelocity.sqrMagnitude > 4.5f)
                    {
                        CurrentPatrolTarget = item.transform.position;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}

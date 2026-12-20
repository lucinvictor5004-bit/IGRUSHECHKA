using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Creatures
{
    public enum BossGendirPhase : byte
    {
        Dormant = 0,
        Phase1WaveSlams = 1,
        Phase2RepkaTugOfWar = 2,
        Phase3CarcassDelivery = 3
    }

    /// <summary>
    /// Shift 5 Boss: Мега-Сом «Гендир-01» (320 kg).
    /// 3 phases:
    /// - Phase 1: Wave-slam attacks rocking the boat & splashing players
    /// - Phase 2: Repka-chain cooperative tug-of-war (4-6 players damage boss stamina)
    /// - Phase 3: Defeated 320 kg CarryableItem carcass spawns to be hauled onto the Bunker Scales for «ЛИКВИДАЦИЯ ЮРЛИЦА»!
    /// </summary>
    public class BossGendir01AI : ThreatBaseAI
    {
        [Header("Boss Gendir-01 Config")]
        [SerializeField] private float maxBossStamina = 100f;
        [SerializeField] private float waveSlamInterval = 5.5f;
        [SerializeField] private float waveSlamRadius = 14f;
        [SerializeField] private float waveSlamBoatImpulse = 1600f;
        [SerializeField] private FishDataSO bossFishData;
        [SerializeField] private GameObject bossCarcassPrefab;

        public NetworkVariable<BossGendirPhase> BossPhase { get; } = new NetworkVariable<BossGendirPhase>(
            BossGendirPhase.Dormant,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> BossStaminaNormalized { get; } = new NetworkVariable<float>(
            1f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public event Action<BossGendirPhase> OnBossPhaseChanged;

        private float _currentBossStamina;
        private float _slamTimer;

        protected override void Awake()
        {
            isWaterCreature = true;
            base.Awake();
            _currentBossStamina = maxBossStamina;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            BossPhase.OnValueChanged += HandleBossPhaseChanged;
        }

        public override void OnNetworkDespawn()
        {
            BossPhase.OnValueChanged -= HandleBossPhaseChanged;
            base.OnNetworkDespawn();
        }

        public void ActivateBossEncounterOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            _currentBossStamina = maxBossStamina;
            BossStaminaNormalized.Value = 1f;
            _slamTimer = waveSlamInterval;
            BossPhase.Value = BossGendirPhase.Phase1WaveSlams;
            DispatcherZinaidaController.Instance?.SpeakPresetOnServer(ZinaidaLineType.BossSpawned);
        }

        /// <summary>
        /// Called by server fishing / Repka chain ticks when players successfully pull against Gendir-01.
        /// </summary>
        public void ApplyBossStaminaDamageOnServer(float amount)
        {
            if (!IsServer || BossPhase.Value == BossGendirPhase.Phase3CarcassDelivery || BossPhase.Value == BossGendirPhase.Dormant)
            {
                return;
            }

            _currentBossStamina = Mathf.Max(0f, _currentBossStamina - amount);
            BossStaminaNormalized.Value = Mathf.Clamp01(_currentBossStamina / Mathf.Max(1f, maxBossStamina));

            if (BossPhase.Value == BossGendirPhase.Phase1WaveSlams && BossStaminaNormalized.Value <= 0.60f)
            {
                BossPhase.Value = BossGendirPhase.Phase2RepkaTugOfWar;
                DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                    "Гендир-01 выдохся! Фаза 2: вся бригада цепляйтесь Репкой и тяните его к мосткам!", 6f);
            }
            else if (_currentBossStamina <= 0f)
            {
                EnterPhase3CarcassOnServer();
            }
        }

        protected override void TickServerAI(float dt)
        {
            if (BossPhase.Value == BossGendirPhase.Dormant)
            {
                if (ShiftCycleManager.Instance != null && ShiftCycleManager.Instance.IsBossShift &&
                    ShiftCycleManager.Instance.CycleState.Value == ShiftCycleState.ActiveShift)
                {
                    ActivateBossEncounterOnServer();
                }
                return;
            }

            if (BossPhase.Value == BossGendirPhase.Phase3CarcassDelivery)
            {
                return;
            }

            // Circle around Deep Pit / near boat and perform periodic wave slams.
            base.TickServerAI(dt);

            _slamTimer -= dt;
            if (_slamTimer <= 0f)
            {
                _slamTimer = BossPhase.Value == BossGendirPhase.Phase2RepkaTugOfWar
                    ? waveSlamInterval * 0.7f
                    : waveSlamInterval;
                PerformWaveSlamOnServer();
            }
        }

        protected override void OnAttackTick(float dt)
        {
            TransitionToState(ThreatState.Patrol);
        }

        private void PerformWaveSlamOnServer()
        {
            BroadcastWaveSlamJuiceClientRpc(transform.position);

            BoatBuoyancyController boat = FindFirstObjectByType<BoatBuoyancyController>();
            if (boat != null && boat.HullRigidbody != null &&
                Vector3.Distance(transform.position, boat.transform.position) <= waveSlamRadius)
            {
                Vector3 sidePoint = boat.transform.position + boat.transform.right * 0.85f;
                boat.HullRigidbody.AddForceAtPosition(Vector3.up * waveSlamBoatImpulse, sidePoint, ForceMode.Impulse);
            }

            PlayerHealthAndRagdoll nearest = FindNearestLivingPlayer(waveSlamRadius * 0.65f);
            if (nearest != null)
            {
                nearest.ApplyDamage(15f, DamageSource.ThreatAttack);
                Vector3 push = (nearest.transform.position - transform.position).normalized + Vector3.up * 0.4f;
                nearest.TriggerTemporaryRagdoll(1.6f, push.normalized * 6.5f);
            }
        }

        private void EnterPhase3CarcassOnServer()
        {
            BossPhase.Value = BossGendirPhase.Phase3CarcassDelivery;

            DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                "Гендир-01 всплыл кверху брюхом (320 кг)! Тащите тушу на весы бункера для ЛИКВИДАЦИИ ЮРЛИЦА!", 8f);

            GameObject prefab = bossCarcassPrefab != null
                ? bossCarcassPrefab
                : (bossFishData != null ? bossFishData.worldPrefab : null);

            if (prefab != null)
            {
                GameObject carcass = Instantiate(prefab, transform.position + Vector3.up * 1.2f, Quaternion.identity);
                NetworkObject netObj = carcass.GetComponent<NetworkObject>();
                if (netObj != null)
                {
                    netObj.Spawn(true);
                }

                CarryableItem carry = carcass.GetComponent<CarryableItem>();
                if (carry != null && bossFishData != null)
                {
                    carry.ConfigureFromFish(bossFishData, 320f);
                }
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastWaveSlamJuiceClientRpc(Vector3 slamPos)
        {
            GameJuiceController.Instance?.SpawnWaterSplash(slamPos, heavy: true);
            GameJuiceController.Instance?.AddCameraShake(0.65f);
        }

        private void HandleBossPhaseChanged(BossGendirPhase previousValue, BossGendirPhase newValue)
        {
            OnBossPhaseChanged?.Invoke(newValue);
        }
    }
}

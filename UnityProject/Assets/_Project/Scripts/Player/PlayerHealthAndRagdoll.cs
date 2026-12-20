using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;

namespace ZaoLastCatch.Player
{
    public enum DamageSource
    {
        Generic = 0,
        ElectricShock = 1,
        ThreatAttack = 2,
        Drowning = 3,
        FallImpact = 4
    }

    /// <summary>
    /// Host-authoritative health, drowning, temporary ragdoll knockout, full downed state,
    /// teammate body dragging (via CarryableItem), resuscitation, and selling teammate biomass for 15 rubles.
    /// </summary>
    public class PlayerHealthAndRagdoll : NetworkBehaviour, IInteractable
    {
        public const int TeammateBiomassPriceRubles = 15;
        public const string ZinaidaSoldBiomassLine = "Весы зафиксировали 75 кг. Биомасса штатная (б/у) — 15 ₽. Коллеги продали вас за 15 рублей!";
        public const string ZinaidaReviveLine = "Сотрудник возвращён в строй. Больничный не оплачивается.";

        [Header("Health & Oxygen")]
        [SerializeField] private float maxHp = 100f;
        [SerializeField] private float maxOxygenSeconds = 18f;
        [SerializeField] private float drowningDamagePerSecond = 12f;
        [SerializeField] private float headSubmersionOffsetY = 1.45f;

        [Header("Ragdoll & References")]
        [SerializeField] private CharacterController characterController;
        [SerializeField] private Transform headTransform;
        [SerializeField] private Rigidbody pelvisRigidbody;
        [SerializeField] private Rigidbody[] ragdollRigidbodies;
        [SerializeField] private Collider[] ragdollColliders;
        [SerializeField] private CarryableItem bodyCarryable;

        public NetworkVariable<float> CurrentHp { get; } = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsDowned { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsRagdolled { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> IsSoldAsBiomass { get; } = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public float MaxHp => maxHp;
        public float OxygenNormalized => Mathf.Clamp01(_currentOxygen / Mathf.Max(1f, maxOxygenSeconds));
        public bool IsUnderwater { get; private set; }
        public bool IsIncapacitated => IsDowned.Value || IsRagdolled.Value || IsSoldAsBiomass.Value;
        public bool IsGodMode { get; set; }

        public event Action<float, DamageSource> OnDamaged;
        public event Action OnPlayerDowned;
        public event Action OnPlayerRevived;
        public event Action<int, string> OnSoldAsBiomass;

        private float _currentOxygen;
        private float _tempRagdollTimer;
        private float _drownTickTimer;
        private bool _hasDedicatedRagdollRig;

        private void Awake()
        {
            if (characterController == null)
            {
                characterController = GetComponent<CharacterController>();
            }

            if (bodyCarryable == null)
            {
                bodyCarryable = GetComponent<CarryableItem>();
            }

            _currentOxygen = maxOxygenSeconds;
            _hasDedicatedRagdollRig = ragdollRigidbodies != null && ragdollRigidbodies.Length > 0;
            SetRagdollPhysicsActive(false, Vector3.zero);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                CurrentHp.Value = maxHp;
                IsDowned.Value = false;
                IsRagdolled.Value = false;
                IsSoldAsBiomass.Value = false;
            }

            IsRagdolled.OnValueChanged += HandleRagdollStateChanged;
            IsDowned.OnValueChanged += HandleDownedStateChanged;

            if (IsRagdolled.Value || IsDowned.Value)
            {
                SetRagdollPhysicsActive(true, Vector3.zero);
            }
        }

        public override void OnNetworkDespawn()
        {
            IsRagdolled.OnValueChanged -= HandleRagdollStateChanged;
            IsDowned.OnValueChanged -= HandleDownedStateChanged;
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }

            UpdateUnderwaterOxygen();

            if (!IsServer)
            {
                return;
            }

            if (IsRagdolled.Value && !IsDowned.Value && _tempRagdollTimer > 0f)
            {
                _tempRagdollTimer -= Time.deltaTime;
                if (_tempRagdollTimer <= 0f)
                {
                    RecoverFromTemporaryRagdollOnServer();
                }
            }
        }

        private void UpdateUnderwaterOxygen()
        {
            WaveHeightProvider waves = WaveHeightProvider.Instance;
            if (waves == null || IsDowned.Value || IsSoldAsBiomass.Value)
            {
                IsUnderwater = false;
                return;
            }

            Vector3 headPos = headTransform != null
                ? headTransform.position
                : transform.position + Vector3.up * headSubmersionOffsetY;

            float waterY = waves.GetHeightAt(headPos);
            IsUnderwater = headPos.y < waterY - 0.08f;

            if (IsUnderwater)
            {
                _currentOxygen = Mathf.Max(0f, _currentOxygen - Time.deltaTime);
                if (IsServer && _currentOxygen <= 0f)
                {
                    _drownTickTimer += Time.deltaTime;
                    if (_drownTickTimer >= 0.5f)
                    {
                        _drownTickTimer = 0f;
                        ApplyDamage(drowningDamagePerSecond * 0.5f, DamageSource.Drowning);
                    }
                }
            }
            else
            {
                _currentOxygen = Mathf.Min(maxOxygenSeconds, _currentOxygen + Time.deltaTime * 4f);
                _drownTickTimer = 0f;
            }
        }

        /// <summary>
        /// Server-side authoritative damage application.
        /// </summary>
        public void ApplyDamage(float amount, DamageSource source)
        {
            if (!IsServer || amount <= 0f || IsGodMode || IsDowned.Value || IsSoldAsBiomass.Value)
            {
                return;
            }

            float newHp = Mathf.Max(0f, CurrentHp.Value - amount);
            CurrentHp.Value = newHp;
            NotifyDamageClientRpc(amount, source);

            if (source == DamageSource.ElectricShock && newHp > 0f)
            {
                TriggerTemporaryRagdoll(1.8f, Vector3.up * 2.5f - transform.forward * 2.5f);
            }

            if (newHp <= 0f)
            {
                EnterDownedStateOnServer();
            }
        }

        [Rpc(SendTo.Server)]
        public void ApplyDamageServerRpc(float amount, DamageSource source)
        {
            ApplyDamage(amount, source);
        }

        /// <summary>
        /// Knocks the player into a temporary physics ragdoll (e.g., line snap, Repka chain break, eel shock).
        /// </summary>
        public void TriggerTemporaryRagdoll(float durationSeconds, Vector3 worldImpulse)
        {
            if (!IsServer || IsDowned.Value || IsSoldAsBiomass.Value)
            {
                return;
            }

            _tempRagdollTimer = Mathf.Max(_tempRagdollTimer, Mathf.Clamp(durationSeconds, 0.5f, 5f));
            IsRagdolled.Value = true;
            ApplyRagdollImpulseClientRpc(worldImpulse);
        }

        [Rpc(SendTo.Server)]
        public void TriggerTemporaryRagdollServerRpc(float durationSeconds, Vector3 worldImpulse)
        {
            TriggerTemporaryRagdoll(durationSeconds, worldImpulse);
        }

        /// <summary>
        /// Revives a downed player (via Defibrillator or Pier Resuscitation Bed).
        /// </summary>
        public void Revive(float targetHp = 50f)
        {
            if (!IsServer || IsSoldAsBiomass.Value)
            {
                return;
            }

            IsDowned.Value = false;
            IsRagdolled.Value = false;
            _tempRagdollTimer = 0f;
            _currentOxygen = maxOxygenSeconds;
            CurrentHp.Value = Mathf.Clamp(targetHp, 10f, maxHp);

            if (bodyCarryable != null)
            {
                bodyCarryable.enabled = false;
            }

            NotifyRevivedClientRpc();
        }

        /// <summary>
        /// Full revival at the start of a new shift (also restores players sold as biomass!).
        /// </summary>
        public void ReviveForNewShiftOnServer()
        {
            if (!IsServer)
            {
                return;
            }

            IsSoldAsBiomass.Value = false;
            IsDowned.Value = false;
            IsRagdolled.Value = false;
            _tempRagdollTimer = 0f;
            _currentOxygen = maxOxygenSeconds;
            CurrentHp.Value = maxHp;

            if (bodyCarryable != null)
            {
                bodyCarryable.enabled = false;
            }

            NotifyRevivedClientRpc();
        }

        [Rpc(SendTo.Server)]
        public void RequestReviveServerRpc(float targetHp = 50f)
        {
            Revive(targetHp);
        }

        /// <summary>
        /// Sells this downed teammate's body on the ZAO Bunker Scales for 15 rubles!
        /// </summary>
        public int SellBodyOnScales()
        {
            if (!IsServer || !IsDowned.Value || IsSoldAsBiomass.Value)
            {
                return 0;
            }

            IsSoldAsBiomass.Value = true;
            NotifySoldAsBiomassClientRpc(TeammateBiomassPriceRubles, ZinaidaSoldBiomassLine);
            return TeammateBiomassPriceRubles;
        }

        [Rpc(SendTo.Server)]
        public void SellBodyOnScalesServerRpc()
        {
            SellBodyOnScales();
        }

        private void EnterDownedStateOnServer()
        {
            IsDowned.Value = true;
            IsRagdolled.Value = true;

            if (bodyCarryable != null)
            {
                bodyCarryable.enabled = true;
                bodyCarryable.ConfigureAsPlayerBody(gameObject.name);
            }

            NotifyDownedClientRpc();
        }

        private void RecoverFromTemporaryRagdollOnServer()
        {
            IsRagdolled.Value = false;
        }

        private void HandleRagdollStateChanged(bool previousValue, bool newValue)
        {
            SetRagdollPhysicsActive(newValue || IsDowned.Value, Vector3.zero);
        }

        private void HandleDownedStateChanged(bool previousValue, bool newValue)
        {
            SetRagdollPhysicsActive(newValue || IsRagdolled.Value, Vector3.zero);
            if (bodyCarryable != null)
            {
                bodyCarryable.enabled = newValue && !IsSoldAsBiomass.Value;
            }
        }

        private void SetRagdollPhysicsActive(bool active, Vector3 impulse)
        {
            if (characterController != null)
            {
                characterController.enabled = !active;
            }

            if (_hasDedicatedRagdollRig)
            {
                for (int i = 0; i < ragdollRigidbodies.Length; i++)
                {
                    Rigidbody rb = ragdollRigidbodies[i];
                    if (rb == null)
                    {
                        continue;
                    }

                    rb.isKinematic = !active || !IsServer;
                    if (active && IsServer && impulse.sqrMagnitude > 0.001f)
                    {
                        rb.AddForce(impulse, ForceMode.Impulse);
                    }
                }

                if (ragdollColliders != null)
                {
                    for (int i = 0; i < ragdollColliders.Length; i++)
                    {
                        if (ragdollColliders[i] != null)
                        {
                            ragdollColliders[i].enabled = active;
                        }
                    }
                }
            }
            else if (pelvisRigidbody != null)
            {
                pelvisRigidbody.isKinematic = !active || !IsServer;
                if (active && IsServer && impulse.sqrMagnitude > 0.001f)
                {
                    pelvisRigidbody.AddForce(impulse, ForceMode.Impulse);
                }
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ApplyRagdollImpulseClientRpc(Vector3 worldImpulse)
        {
            SetRagdollPhysicsActive(true, worldImpulse);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyDamageClientRpc(float amount, DamageSource source)
        {
            OnDamaged?.Invoke(amount, source);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyDownedClientRpc()
        {
            OnPlayerDowned?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyRevivedClientRpc()
        {
            OnPlayerRevived?.Invoke();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifySoldAsBiomassClientRpc(int rublesAwarded, string zinaidaLine)
        {
            OnSoldAsBiomass?.Invoke(rublesAwarded, zinaidaLine);
        }

        #region IInteractable (Downed Body Carry / Defibrillator Revive)

        public string GetPromptText(GameObject interactor)
        {
            if (!IsDowned.Value || IsSoldAsBiomass.Value)
            {
                return string.Empty;
            }

            FirstPersonPlayerController fp = interactor != null ? interactor.GetComponent<FirstPersonPlayerController>() : null;
            if (fp != null && fp.HasDefibrillatorEquipped)
            {
                return "[E] Реанимировать товарища дефибриллятором";
            }

            return "[E] Тащить тело товарища (кушетка или весы — 15 ₽)";
        }

        public bool CanInteract(GameObject interactor)
        {
            if (!IsSpawned || !IsDowned.Value || IsSoldAsBiomass.Value)
            {
                return false;
            }

            return interactor != null && interactor != gameObject;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            FirstPersonPlayerController fp = interactor.GetComponent<FirstPersonPlayerController>();
            if (fp != null && fp.HasDefibrillatorEquipped)
            {
                RequestReviveServerRpc(50f);
                return;
            }

            if (bodyCarryable != null && bodyCarryable.CanInteract(interactor))
            {
                bodyCarryable.Interact(interactor);
            }
        }

        #endregion
    }
}

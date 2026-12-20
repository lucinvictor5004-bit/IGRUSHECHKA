using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Core;

namespace ZaoLastCatch.Fishing
{
    public enum BobberState : byte
    {
        InAir = 0,
        Floating = 1,
        Nibble = 2,
        Biting = 3,
        Reeling = 4
    }

    /// <summary>
    /// Host-authoritative & offline-capable fishing bobber with WaveHeightProvider buoyancy,
    /// water splash VFX/SFX hooks, depth probe, nibble dip, and lively biting jerk motion.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class FishingBobber : NetworkBehaviour
    {
        [Header("Buoyancy & Motion")]
        [SerializeField] private float buoyancyStrength = 22f;
        [SerializeField] private float waterLinearDamping = 4.5f;
        [SerializeField] private float maxDepthRaycast = 35f;
        [SerializeField] private LayerMask groundLayerMask = ~0;

        public NetworkVariable<BobberState> State { get; } = new NetworkVariable<BobberState>(
            BobberState.InAir,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public NetworkVariable<float> MeasuredDepth { get; } = new NetworkVariable<float>(
            2f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        public BobberState CurrentState => IsSpawned ? State.Value : _offlineState;
        public float CurrentMeasuredDepth => IsSpawned ? MeasuredDepth.Value : _offlineMeasuredDepth;
        public bool IsInWater => CurrentState != BobberState.InAir;
        public event Action<Vector3> OnWaterSplash;

        private bool IsSimulationAuthority => !IsSpawned || IsServer;

        private Rigidbody _rb;
        private BobberState _offlineState = BobberState.InAir;
        private float _offlineMeasuredDepth = 2.5f;
        private float _nibbleOffsetY;
        private float _nibbleTimer;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.mass = 0.25f;
            _rb.linearDamping = 0.2f;
            _rb.angularDamping = 1.5f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (_rb != null)
            {
                _rb.isKinematic = !IsServer;
            }
        }

        /// <summary>
        /// Launches the bobber from the rod tip (works on Server or in Offline mode).
        /// </summary>
        public void Launch(Vector3 initialVelocity)
        {
            if (!IsSimulationAuthority || _rb == null)
            {
                return;
            }

            _rb.isKinematic = false;
            _rb.linearVelocity = initialVelocity;
            SetCurrentState(BobberState.InAir);
        }

        public void SetStateOnServer(BobberState newState)
        {
            if (!IsSimulationAuthority)
            {
                return;
            }

            SetCurrentState(newState);
            if (newState == BobberState.Nibble)
            {
                _nibbleTimer = 0.35f;
                DispatchSplash(transform.position, heavy: false);
            }
            else if (newState == BobberState.Biting)
            {
                DispatchSplash(transform.position, heavy: false);
            }
        }

        /// <summary>
        /// Moves the bobber smoothly along the water surface toward a target XZ position during reeling.
        /// </summary>
        public void MoveDuringReeling(Vector3 targetWorldPos, float lerpSpeed)
        {
            if (!IsSimulationAuthority || _rb == null)
            {
                return;
            }

            float waterY = SampleWaterHeight(targetWorldPos);
            float thrashJitter = Mathf.Sin(Time.time * 20f) * 0.06f;
            Vector3 desired = new Vector3(targetWorldPos.x, waterY - 0.10f + thrashJitter, targetWorldPos.z);
            Vector3 next = Vector3.Lerp(_rb.position, desired, Mathf.Clamp01(lerpSpeed * Time.fixedDeltaTime));
            _rb.MovePosition(next);
            _rb.linearVelocity = Vector3.zero;
        }

        private void FixedUpdate()
        {
            if (!IsSimulationAuthority || _rb == null)
            {
                return;
            }

            BobberState st = CurrentState;
            if (st == BobberState.Reeling)
            {
                return;
            }

            float waterY = SampleWaterHeight(_rb.position);

            if (st == BobberState.InAir)
            {
                if (_rb.position.y <= waterY)
                {
                    EnterWater(waterY);
                }
                return;
            }

            // Apply wave-matched buoyancy plus nibble dip or lively biting jerk animation.
            if (_nibbleTimer > 0f)
            {
                _nibbleTimer -= Time.fixedDeltaTime;
                _nibbleOffsetY = -0.20f * Mathf.Sin((_nibbleTimer / 0.35f) * Mathf.PI);
            }
            else if (st == BobberState.Biting)
            {
                // Sharp rhythmic underwater tug so the player clearly sees the bite!
                _nibbleOffsetY = -0.32f + Mathf.Sin(Time.time * 24f) * 0.14f;
            }
            else
            {
                _nibbleOffsetY = 0f;
            }

            float targetY = waterY + _nibbleOffsetY;
            float submersion = targetY - _rb.position.y;
            if (submersion > -0.25f)
            {
                _rb.AddForce(Vector3.up * (submersion * buoyancyStrength), ForceMode.Acceleration);
                _rb.linearVelocity = Vector3.Lerp(_rb.linearVelocity, Vector3.zero, waterLinearDamping * Time.fixedDeltaTime);
            }
        }

        private void EnterWater(float waterY)
        {
            SetCurrentState(BobberState.Floating);
            _rb.linearVelocity *= 0.25f;

            float depth = MeasureDepthAt(_rb.position, waterY);
            if (IsSpawned)
            {
                MeasuredDepth.Value = depth;
            }
            else
            {
                _offlineMeasuredDepth = depth;
            }

            DispatchSplash(new Vector3(_rb.position.x, waterY, _rb.position.z), heavy: false);
        }

        private float MeasureDepthAt(Vector3 pos, float waterY)
        {
            Vector3 origin = new Vector3(pos.x, waterY - 0.05f, pos.z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, maxDepthRaycast, groundLayerMask, QueryTriggerInteraction.Ignore))
            {
                return Mathf.Max(0.5f, hit.distance);
            }

            if (FishingZoneVolume.TryGetZoneAtPosition(pos, out FishingZoneVolume zone))
            {
                return zone.DefaultWaterDepth;
            }

            return 3.0f;
        }

        private float SampleWaterHeight(Vector3 worldPos)
        {
            WaveHeightProvider provider = WaveHeightProvider.Instance;
            if (provider == null)
            {
                return 0f;
            }

            float time = IsSpawned && NetworkManager != null && NetworkManager.IsListening
                ? (float)NetworkManager.ServerTime.Time
                : provider.CurrentWaveTime;

            return provider.BaseWaterLevel + WaveHeightProvider.SampleWaveHeight(worldPos, time, provider.StormIntensity);
        }

        private void SetCurrentState(BobberState newState)
        {
            if (IsSpawned)
            {
                State.Value = newState;
            }
            else
            {
                _offlineState = newState;
            }
        }

        private void DispatchSplash(Vector3 splashPosition, bool heavy)
        {
            if (IsSpawned)
            {
                EmitSplashClientRpc(splashPosition, heavy);
            }
            else
            {
                HandleSplashVisual(splashPosition, heavy);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void EmitSplashClientRpc(Vector3 splashPosition, bool heavy)
        {
            HandleSplashVisual(splashPosition, heavy);
        }

        private void HandleSplashVisual(Vector3 splashPosition, bool heavy)
        {
            OnWaterSplash?.Invoke(splashPosition);
            if (GameJuiceController.Instance != null)
            {
                GameJuiceController.Instance.SpawnWaterSplash(splashPosition, heavy);
            }
        }
    }
}

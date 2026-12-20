using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;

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
    /// Host-authoritative fishing bobber with WaveHeightProvider buoyancy, splash events, depth probe, and bite dip animation.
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

        public bool IsInWater => State.Value != BobberState.InAir;
        public event Action<Vector3> OnWaterSplash;

        private Rigidbody _rb;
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
        /// Launches the bobber from the rod tip on the server.
        /// </summary>
        public void Launch(Vector3 initialVelocity)
        {
            if (!IsServer || _rb == null)
            {
                return;
            }

            _rb.isKinematic = false;
            _rb.linearVelocity = initialVelocity;
            State.Value = BobberState.InAir;
        }

        public void SetStateOnServer(BobberState newState)
        {
            if (!IsServer)
            {
                return;
            }

            State.Value = newState;
            if (newState == BobberState.Nibble)
            {
                _nibbleTimer = 0.35f;
                EmitSplashClientRpc(transform.position);
            }
            else if (newState == BobberState.Biting)
            {
                EmitSplashClientRpc(transform.position);
            }
        }

        /// <summary>
        /// Moves the bobber smoothly along the water surface toward a target XZ position during reeling (server-side).
        /// </summary>
        public void MoveDuringReeling(Vector3 targetWorldPos, float lerpSpeed)
        {
            if (!IsServer || _rb == null)
            {
                return;
            }

            float waterY = SampleWaterHeight(targetWorldPos);
            Vector3 desired = new Vector3(targetWorldPos.x, waterY - 0.12f, targetWorldPos.z);
            Vector3 next = Vector3.Lerp(_rb.position, desired, Mathf.Clamp01(lerpSpeed * Time.fixedDeltaTime));
            _rb.MovePosition(next);
            _rb.linearVelocity = Vector3.zero;
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || _rb == null)
            {
                return;
            }

            if (State.Value == BobberState.Reeling)
            {
                return;
            }

            float waterY = SampleWaterHeight(_rb.position);

            if (State.Value == BobberState.InAir)
            {
                if (_rb.position.y <= waterY)
                {
                    EnterWaterOnServer(waterY);
                }
                return;
            }

            // Apply wave-matched buoyancy plus bite/nibble vertical dip.
            if (_nibbleTimer > 0f)
            {
                _nibbleTimer -= Time.fixedDeltaTime;
                _nibbleOffsetY = -0.18f * Mathf.Sin((_nibbleTimer / 0.35f) * Mathf.PI);
            }
            else
            {
                _nibbleOffsetY = State.Value == BobberState.Biting ? -0.32f : 0f;
            }

            float targetY = waterY + _nibbleOffsetY;
            float submersion = targetY - _rb.position.y;
            if (submersion > -0.25f)
            {
                _rb.AddForce(Vector3.up * (submersion * buoyancyStrength), ForceMode.Acceleration);
                _rb.linearVelocity = Vector3.Lerp(_rb.linearVelocity, Vector3.zero, waterLinearDamping * Time.fixedDeltaTime);
            }
        }

        private void EnterWaterOnServer(float waterY)
        {
            State.Value = BobberState.Floating;
            _rb.linearVelocity *= 0.25f;
            MeasuredDepth.Value = MeasureDepthAt(_rb.position, waterY);
            EmitSplashClientRpc(new Vector3(_rb.position.x, waterY, _rb.position.z));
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

            float time = NetworkManager != null && NetworkManager.IsListening
                ? (float)NetworkManager.ServerTime.Time
                : provider.CurrentWaveTime;

            return provider.BaseWaterLevel + WaveHeightProvider.SampleWaveHeight(worldPos, time, provider.StormIntensity);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void EmitSplashClientRpc(Vector3 splashPosition)
        {
            OnWaterSplash?.Invoke(splashPosition);
        }
    }
}

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Boat;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Safety KillZone & perimeter guardrail for «Гнилой Затон».
    /// Softly returns any player or Kazanka boat that falls below Y = -12m or leaves
    /// the playable basin (|X| > 165m, Z < -45m, Z > 285m) back to the ZAO Pier without losing control.
    /// </summary>
    public class WorldKillZone : MonoBehaviour
    {
        [Header("Playable World Bounds")]
        [SerializeField] private float minY = -12f;
        [SerializeField] private float minX = -165f;
        [SerializeField] private float maxX = 165f;
        [SerializeField] private float minZ = -45f;
        [SerializeField] private float maxZ = 285f;

        [Header("Respawn Targets")]
        [SerializeField] private Transform playerRespawnPoint;
        [SerializeField] private Transform boatRespawnPoint;
        [SerializeField] private Vector3 fallbackPlayerRespawn = new Vector3(0f, 3.0f, -4f);
        [SerializeField] private Vector3 fallbackBoatRespawn = new Vector3(9.5f, 0.35f, 5.5f);

        [Header("Polling")]
        [SerializeField] private float checkIntervalSeconds = 0.25f;

        private float _nextCheckTime;
        private readonly List<FirstPersonPlayerController> _cachedPlayers = new List<FirstPersonPlayerController>(8);
        private readonly List<BoatBuoyancyController> _cachedBoats = new List<BoatBuoyancyController>(4);

        /// <summary>
        /// Configures respawn points and bounds (called by Step3MapBuilder).
        /// </summary>
        public void Configure(
            Transform playerSpawn,
            Transform boatSpawn,
            float killMinY = -12f,
            float boundMinX = -165f,
            float boundMaxX = 165f,
            float boundMinZ = -45f,
            float boundMaxZ = 285f)
        {
            playerRespawnPoint = playerSpawn;
            boatRespawnPoint = boatSpawn;
            minY = killMinY;
            minX = boundMinX;
            maxX = boundMaxX;
            minZ = boundMinZ;
            maxZ = boundMaxZ;
        }

        /// <summary>
        /// Returns true if the given world position is outside the safe playable basin.
        /// </summary>
        public bool IsOutOfBounds(Vector3 pos)
        {
            return pos.y < minY || pos.x < minX || pos.x > maxX || pos.z < minZ || pos.z > maxZ;
        }

        private void Update()
        {
            if (Time.time < _nextCheckTime)
            {
                return;
            }

            _nextCheckTime = Time.time + Mathf.Max(0.05f, checkIntervalSeconds);
            CheckPlayers();
            CheckBoats();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null)
            {
                return;
            }

            FirstPersonPlayerController player = other.GetComponentInParent<FirstPersonPlayerController>();
            if (player != null && player.IsLocalControlActive)
            {
                RespawnPlayer(player);
                return;
            }

            BoatBuoyancyController boat = other.GetComponentInParent<BoatBuoyancyController>();
            if (boat != null)
            {
                RespawnBoat(boat);
            }
        }

        private void CheckPlayers()
        {
            _cachedPlayers.Clear();
            FirstPersonPlayerController[] found = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
            {
                FirstPersonPlayerController fp = found[i];
                if (fp == null || !fp.IsLocalControlActive)
                {
                    continue;
                }

                if (IsOutOfBounds(fp.transform.position))
                {
                    RespawnPlayer(fp);
                }
            }
        }

        private void CheckBoats()
        {
            // Only the server (or offline singleplayer) moves the physics boat.
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && !NetworkManager.Singleton.IsServer)
            {
                return;
            }

            _cachedBoats.Clear();
            BoatBuoyancyController[] found = FindObjectsByType<BoatBuoyancyController>(FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
            {
                BoatBuoyancyController boat = found[i];
                if (boat == null)
                {
                    continue;
                }

                if (IsOutOfBounds(boat.transform.position))
                {
                    RespawnBoat(boat);
                }
            }
        }

        private void RespawnPlayer(FirstPersonPlayerController player)
        {
            Vector3 targetPos = playerRespawnPoint != null ? playerRespawnPoint.position : fallbackPlayerRespawn;
            Quaternion targetRot = playerRespawnPoint != null ? playerRespawnPoint.rotation : Quaternion.identity;

            player.TeleportTo(targetPos, targetRot);
            Debug.Log($"[WorldKillZone] Returned player '{player.name}' safely to ZAO Pier ({targetPos}).");
        }

        private void RespawnBoat(BoatBuoyancyController boat)
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && !NetworkManager.Singleton.IsServer)
            {
                return;
            }

            Vector3 targetPos = boatRespawnPoint != null ? boatRespawnPoint.position : fallbackBoatRespawn;
            Quaternion targetRot = boatRespawnPoint != null ? boatRespawnPoint.rotation : Quaternion.Euler(0f, 15f, 0f);

            Rigidbody rb = boat.HullRigidbody != null ? boat.HullRigidbody : boat.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = targetPos;
                rb.rotation = targetRot;
            }
            else
            {
                boat.transform.SetPositionAndRotation(targetPos, targetRot);
            }

            Debug.Log($"[WorldKillZone] Returned boat '{boat.name}' safely to ZAO Pier ({targetPos}).");
        }
    }
}

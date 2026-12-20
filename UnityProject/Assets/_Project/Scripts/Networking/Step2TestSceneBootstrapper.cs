using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Player;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Automatically starts a local NGO Host in TestScene_FPS_Playground so the tester immediately
    /// spawns in 1st-person on the pier deck at PlayerSpawnPoint (Y = 1.6m above deck).
    /// Also provides quick Esc cursor toggle, R respawn-to-pier, and H headbob toggle for Step 2 QA.
    /// </summary>
    public class Step2TestSceneBootstrapper : MonoBehaviour
    {
        [Header("Spawn & Auto-Host")]
        [SerializeField] private Transform playerSpawnPoint;
        [SerializeField] private bool autoStartLocalHost = true;
        [SerializeField] private ushort localPort = 7777;
        [SerializeField] private float killZoneY = -12f;

        private InputAction _escapeAction;
        private InputAction _respawnAction;
        private InputAction _toggleHeadbobAction;
        private InputAction _demoCatchAction;
        private bool _subscribed;

        private void Awake()
        {
            _escapeAction = new InputAction("Step2Escape", InputActionType.Button, "<Keyboard>/escape");
            _respawnAction = new InputAction("Step2Respawn", InputActionType.Button, "<Keyboard>/r");
            _toggleHeadbobAction = new InputAction("Step2Headbob", InputActionType.Button, "<Keyboard>/h");
            _demoCatchAction = new InputAction("Step2DemoCatch", InputActionType.Button, "<Keyboard>/t");
        }

        private void OnEnable()
        {
            _escapeAction?.Enable();
            _respawnAction?.Enable();
            _toggleHeadbobAction?.Enable();
            _demoCatchAction?.Enable();
        }

        private void OnDisable()
        {
            _escapeAction?.Disable();
            _respawnAction?.Disable();
            _toggleHeadbobAction?.Disable();
            _demoCatchAction?.Disable();
            UnsubscribeCallbacks();
        }

        private void OnDestroy()
        {
            UnsubscribeCallbacks();
            _escapeAction?.Dispose();
            _respawnAction?.Dispose();
            _toggleHeadbobAction?.Dispose();
            _demoCatchAction?.Dispose();
        }

        private void Start()
        {
            if (playerSpawnPoint == null)
            {
                GameObject sp = GameObject.Find("PlayerSpawnPoint");
                if (sp != null)
                {
                    playerSpawnPoint = sp.transform;
                }
            }

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null)
            {
                nm = FindFirstObjectByType<NetworkManager>();
            }

            if (nm != null)
            {
                // ALWAYS subscribe so EVERY joining online friend spawns on top of the pier (never at 0,0,0 under pier!)
                SubscribeCallbacks(nm);
            }

            if (!autoStartLocalHost)
            {
                return;
            }

            if (nm == null)
            {
                Debug.LogWarning("[Step2TestSceneBootstrapper] NetworkManager not found; running in offline mode.");
                return;
            }

            if (!nm.IsListening)
            {
                SubscribeCallbacks(nm);

                if (NetworkSessionManager.Instance != null)
                {
                    NetworkSessionManager.Instance.SetLocalPlayerName("Игорь");
                    NetworkSessionManager.Instance.StartLocalHost(localPort);
                }
                else
                {
                    UnityTransport transport = nm.GetComponent<UnityTransport>();
                    if (transport != null)
                    {
                        transport.SetConnectionData("127.0.0.1", localPort, "0.0.0.0");
                    }

                    nm.StartHost();
                }

                // Immediately place already-spawned local host player at PlayerSpawnPoint
                PositionClientPlayerAtSpawn(nm.LocalClientId);
            }
        }

        private void Update()
        {
            if (_demoCatchAction != null && _demoCatchAction.WasPressedThisFrame())
            {
                var rod = FindLocalRodController();
                rod?.TriggerDemoCatchFromWater();
            }

            if (_escapeAction != null && _escapeAction.WasPressedThisFrame() && FindFirstObjectByType<ZaoLastCatch.UI.MainMenuAndLobbyUI>() == null)
            {
                bool lockCursor = Cursor.lockState != CursorLockMode.Locked;
                Cursor.lockState = lockCursor ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !lockCursor;
            }

            FirstPersonPlayerController localPlayer = FindLocalPlayer();
            if (localPlayer == null)
            {
                return;
            }

            if (_respawnAction != null && _respawnAction.WasPressedThisFrame())
            {
                TeleportPlayerToSpawn(localPlayer);
            }

            if (_toggleHeadbobAction != null && _toggleHeadbobAction.WasPressedThisFrame())
            {
                localPlayer.SetHeadbobEnabled(!localPlayer.EnableHeadbob);
            }

            // Safety killzone respawn if player falls off the world
            if (localPlayer.transform.position.y < killZoneY)
            {
                TeleportPlayerToSpawn(localPlayer);
            }
        }

        private void SubscribeCallbacks(NetworkManager nm)
        {
            if (_subscribed || nm == null)
            {
                return;
            }

            nm.OnClientConnectedCallback += HandleClientConnected;
            _subscribed = true;
        }

        private void UnsubscribeCallbacks()
        {
            if (_subscribed && NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
            }
            _subscribed = false;
        }

        private void HandleClientConnected(ulong clientId)
        {
            PositionClientPlayerAtSpawn(clientId);
        }

        private void PositionClientPlayerAtSpawn(ulong clientId)
        {
            if (NetworkManager.Singleton == null || playerSpawnPoint == null)
            {
                return;
            }

            if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
                client.PlayerObject != null)
            {
                // Spread friends gently along the pier deck so they never spawn inside each other or under the pier
                int slot = (int)(clientId % 6UL);
                float offsetX = (slot - 0.5f) * 1.15f * (slot == 0 ? 0f : 1f);
                float offsetZ = (slot >= 3) ? -1.2f : 0f;
                Vector3 safePos = playerSpawnPoint.position + new Vector3(offsetX, 0.25f, offsetZ);

                FirstPersonPlayerController fp = client.PlayerObject.GetComponent<FirstPersonPlayerController>();
                if (fp != null)
                {
                    fp.TeleportTo(safePos, playerSpawnPoint.rotation);
                }
                else
                {
                    client.PlayerObject.transform.SetPositionAndRotation(safePos, playerSpawnPoint.rotation);
                }
            }
        }

        private void TeleportPlayerToSpawn(FirstPersonPlayerController fp)
        {
            if (fp == null || playerSpawnPoint == null)
            {
                return;
            }

            fp.TeleportTo(playerSpawnPoint.position, playerSpawnPoint.rotation);
        }

        private static FishingRodController FindLocalRodController()
        {
            FirstPersonPlayerController fp = FindLocalPlayer();
            return fp != null ? fp.GetComponent<FishingRodController>() : null;
        }

        private static FirstPersonPlayerController FindLocalPlayer()
        {
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                return NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<FirstPersonPlayerController>();
            }

            return FindFirstObjectByType<FirstPersonPlayerController>();
        }
    }
}

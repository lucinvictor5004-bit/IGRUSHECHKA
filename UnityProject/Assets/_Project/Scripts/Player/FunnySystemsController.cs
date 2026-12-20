using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Economy;
using ZaoLastCatch.Fishing;

namespace ZaoLastCatch.Player
{
    public enum PlayerEmoteType : byte
    {
        None = 0,
        Wave = 1,      // [5] Махнуть
        Point = 2,     // [6] Указать
        Clap = 3,      // [7] Хлопать
        Facepalm = 4   // [8] Фейспалм
    }

    /// <summary>
    /// Hosts the 5 chaotic co-op "Funny Systems" for «ЗАО ПОСЛЕДНИЙ УЛОВ»:
    /// 1) Push Friend into Water ([Q] when not carrying) — knockback + stumble + splash/bonk SFX.
    /// 2) Boat Capsize & Recovery — subscribes to BoatBuoyancyController capsize events for local camera juice & feedback.
    /// 3) Heavy Fish Drags Player — when reeling a HeavyCoop / >35 kg fish at tension > 0.72, slides the angler toward the bobber unless braced/helped!
    /// 4) Steal Teammate's Catch ([E] on a carrying teammate, 3s cooldown) — playfully snatches their fish!
    /// 5) Emotes / Gestures ([5] Махнуть, [6] Указать, [7] Хлопать, [8] Фейспалм) — NetworkVariable synced + procedural animation + SFX!
    /// </summary>
    public class FunnySystemsController : NetworkBehaviour
    {
        [Header("1. Push Friend into Water ([Q])")]
        [SerializeField] private float pushRange = 2.4f;
        [SerializeField] private float pushKnockbackImpulse = 7.2f;
        [SerializeField] private float pushStumbleDuration = 0.85f;
        [SerializeField] private float pushCooldownSeconds = 2.5f;

        [Header("3. Heavy Fish Drags Player")]
        [SerializeField] private float heavyDragTensionThreshold = 0.72f;
        [SerializeField] private float heavyDragPullSpeed = 2.35f;
        [SerializeField] private float heavyDragBracedMultiplier = 0.25f;

        [Header("4. Steal Teammate's Catch ([E])")]
        [SerializeField] private float stealRange = 2.6f;
        [SerializeField] private float stealCooldownSeconds = 3.0f;

        [Header("5. Emotes ([5]-[8])")]
        [SerializeField] private float emoteDurationSeconds = 2.6f;

        public NetworkVariable<byte> ActiveEmoteNet { get; } = new NetworkVariable<byte>(
            (byte)PlayerEmoteType.None,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public PlayerEmoteType CurrentEmote => (PlayerEmoteType)(IsSpawned ? ActiveEmoteNet.Value : (byte)_offlineEmote);
        public bool IsLocalControlActive => IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);

        /// <summary>
        /// Broadcasts funny notifications locally (can be displayed by HUD or Zinaida subtitle bar).
        /// </summary>
        public static event Action<string> OnFunnyNotification;

        private FirstPersonPlayerController _fpController;
        private PlayerCarryController _carryController;
        private FishingRodController _fishingRod;
        private RepkaChainHelper _repkaChain;
        private PlayerHealthAndRagdoll _healthAndRagdoll;

        private InputAction _pushAction;
        private InputAction _stealAction;
        private InputAction _emoteWaveAction;
        private InputAction _emotePointAction;
        private InputAction _emoteClapAction;
        private InputAction _emoteFacepalmAction;

        private float _nextPushTime;
        private float _nextStealTime;
        private float _emoteTimer;
        private PlayerEmoteType _offlineEmote = PlayerEmoteType.None;
        private bool _offlineInputEnabled;
        private BoatBuoyancyController _subscribedBoat;

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            _carryController = GetComponent<PlayerCarryController>();
            _fishingRod = GetComponent<FishingRodController>();
            _repkaChain = GetComponent<RepkaChainHelper>();
            _healthAndRagdoll = GetComponent<PlayerHealthAndRagdoll>();

            CreateInputActions();
        }

        private void Start()
        {
            TrySubscribeBoatCapsize();

            if (!IsSpawned && IsLocalControlActive)
            {
                EnableInputs();
                _offlineInputEnabled = true;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            TrySubscribeBoatCapsize();

            if (IsOwner)
            {
                EnableInputs();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                DisableInputs();
            }

            UnsubscribeBoatCapsize();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            if (_offlineInputEnabled)
            {
                DisableInputs();
            }

            UnsubscribeBoatCapsize();
            DisposeInputActions();
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsLocalControlActive)
            {
                return;
            }

            if (_healthAndRagdoll != null && _healthAndRagdoll.IsIncapacitated)
            {
                return;
            }

            bool cursorActive = Cursor.lockState == CursorLockMode.Locked || Gamepad.current != null;
            if (!cursorActive)
            {
                return;
            }

            UpdateEmoteInputAndTimer(Time.deltaTime);
            UpdatePushFriendInput();
            UpdateStealCatchInput();
            UpdateHeavyFishDrag(Time.deltaTime);
        }

        #region System 1: Push Friend into Water ([Q])

        private void UpdatePushFriendInput()
        {
            // Do not conflict with PlayerCarryController's Q drop/throw while carrying an item.
            if (_carryController != null && _carryController.IsCarrying)
            {
                return;
            }

            if (!_pushAction.WasPressedThisFrame() || Time.time < _nextPushTime)
            {
                return;
            }

            FirstPersonPlayerController target = FindNearestTeammate(pushRange);
            if (target == null)
            {
                return;
            }

            _nextPushTime = Time.time + pushCooldownSeconds;

            Vector3 dir = target.transform.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f)
            {
                dir = transform.forward;
            }
            dir.Normalize();

            Vector3 impulse = (dir * 0.85f + Vector3.up * 0.35f).normalized * pushKnockbackImpulse;

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.RagdollBonk, target.transform.position, 0.9f);
            }

            if (IsSpawned)
            {
                NetworkObject targetNet = target.GetComponent<NetworkObject>();
                if (targetNet != null)
                {
                    PushTeammateServerRpc(targetNet.OwnerClientId, impulse);
                }
            }
            else
            {
                target.AddExternalDisplacement(dir * 1.4f);
                BroadcastLocalFunnyToast("Вы легонько толкнули коллегу к воде!");
            }
        }

        [Rpc(SendTo.Server)]
        private void PushTeammateServerRpc(ulong targetClientId, Vector3 worldImpulse)
        {
            if (!IsServer || NetworkManager == null || NetworkManager.ConnectedClients == null)
            {
                return;
            }

            if (!NetworkManager.ConnectedClients.TryGetValue(targetClientId, out NetworkClient targetClient) ||
                targetClient.PlayerObject == null)
            {
                return;
            }

            float dist = Vector3.Distance(transform.position, targetClient.PlayerObject.transform.position);
            if (dist > pushRange + 1.2f)
            {
                return;
            }

            PlayerHealthAndRagdoll targetHealth = targetClient.PlayerObject.GetComponent<PlayerHealthAndRagdoll>();
            if (targetHealth != null && !targetHealth.IsDowned.Value)
            {
                targetHealth.TriggerTemporaryRagdoll(pushStumbleDuration, worldImpulse);
            }

            NotifyPushEffectsClientRpc(targetClient.PlayerObject.transform.position, targetClientId, worldImpulse * 0.18f);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyPushEffectsClientRpc(Vector3 impactPos, ulong victimClientId, Vector3 knockDisplacement)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.RagdollBonk, impactPos, 0.85f);
                AudioManager.Instance.PlaySfx(SfxId.WaterSplashSmall, impactPos, 0.7f);
            }

            if (NetworkManager != null && NetworkManager.LocalClientId == victimClientId && _fpController != null)
            {
                _fpController.AddExternalDisplacement(knockDisplacement);
                if (GameJuiceController.Instance != null)
                {
                    GameJuiceController.Instance.AddCameraShake(0.22f);
                }
            }

            BroadcastLocalFunnyToast("Коллега отправился проверять глубину водоёма!");
        }

        #endregion

        #region System 2: Boat Capsize & Recovery Hook

        private void TrySubscribeBoatCapsize()
        {
            if (_subscribedBoat != null)
            {
                return;
            }

            _subscribedBoat = FindFirstObjectByType<BoatBuoyancyController>();
            if (_subscribedBoat != null)
            {
                _subscribedBoat.OnBoatCapsized += HandleBoatCapsized;
                _subscribedBoat.OnBoatRighted += HandleBoatRighted;
            }
        }

        private void UnsubscribeBoatCapsize()
        {
            if (_subscribedBoat != null)
            {
                _subscribedBoat.OnBoatCapsized -= HandleBoatCapsized;
                _subscribedBoat.OnBoatRighted -= HandleBoatRighted;
                _subscribedBoat = null;
            }
        }

        private void HandleBoatCapsized()
        {
            if (!IsLocalControlActive)
            {
                return;
            }

            if (GameJuiceController.Instance != null)
            {
                GameJuiceController.Instance.AddCameraShake(0.32f);
            }

            BroadcastLocalFunnyToast("«Казанка-М» перевернулась! Жмите [E] у корпуса, чтобы поставить на киль!");
        }

        private void HandleBoatRighted()
        {
            if (!IsLocalControlActive)
            {
                return;
            }

            BroadcastLocalFunnyToast("Лодка «Казанка-М» снова на плаву!");
        }

        #endregion

        #region System 3: Heavy Fish Drags Player

        private void UpdateHeavyFishDrag(float dt)
        {
            if (_fishingRod == null || _fpController == null || !_fishingRod.IsReelingHeavyFish)
            {
                return;
            }

            float tension = _fishingRod.TensionNormalized;
            if (tension <= heavyDragTensionThreshold)
            {
                return;
            }

            Vector3 toBobber = _fishingRod.ActiveBobberWorldPosition - transform.position;
            toBobber.y = 0f;
            if (toBobber.sqrMagnitude < 0.25f)
            {
                return;
            }

            toBobber.Normalize();

            // Bracing (crouching, pulling back with S, or having a Repka teammate) reduces slide!
            bool isBracing = _fpController.IsCrouching || _fpController.LocalMoveInput.y < -0.35f;
            bool hasRepkaHelp = _repkaChain != null && _repkaChain.IsChainActive && _repkaChain.HelperCount > 0;

            float severity = Mathf.InverseLerp(heavyDragTensionThreshold, 1.0f, tension);
            float braceMult = (isBracing || hasRepkaHelp) ? heavyDragBracedMultiplier : 1.0f;
            Vector3 pullStep = toBobber * (heavyDragPullSpeed * Mathf.Lerp(0.45f, 1.25f, severity) * braceMult * dt);

            _fpController.AddExternalDisplacement(pullStep);
        }

        #endregion

        #region System 4: Steal Teammate's Catch ([E])

        private void UpdateStealCatchInput()
        {
            if (_carryController != null && _carryController.IsCarrying)
            {
                return;
            }

            if (!_stealAction.WasPressedThisFrame() || Time.time < _nextStealTime)
            {
                return;
            }

            // Only steal if not already looking at a normal world interactable (like shop/scales/boat).
            if (_fpController != null && _fpController.CurrentInteractable != null)
            {
                return;
            }

            FirstPersonPlayerController carryingTeammate = FindNearestCarryingTeammate(stealRange);
            if (carryingTeammate == null)
            {
                return;
            }

            _nextStealTime = Time.time + stealCooldownSeconds;

            if (IsSpawned)
            {
                NetworkObject victimNet = carryingTeammate.GetComponent<NetworkObject>();
                if (victimNet != null)
                {
                    RequestStealCatchServerRpc(victimNet.OwnerClientId);
                }
            }
        }

        [Rpc(SendTo.Server)]
        private void RequestStealCatchServerRpc(ulong victimClientId)
        {
            if (!IsServer || NetworkManager == null || NetworkManager.ConnectedClients == null)
            {
                return;
            }

            if (!NetworkManager.ConnectedClients.TryGetValue(victimClientId, out NetworkClient victimClient) ||
                victimClient.PlayerObject == null)
            {
                return;
            }

            if (Vector3.Distance(transform.position, victimClient.PlayerObject.transform.position) > stealRange + 1.2f)
            {
                return;
            }

            // Locate the CarryableItem currently held by the victim.
            CarryableItem[] items = FindObjectsByType<CarryableItem>(FindObjectsSortMode.None);
            for (int i = 0; i < items.Length; i++)
            {
                CarryableItem item = items[i];
                if (item != null && item.IsSpawned && !item.IsPlayerBody && item.IsHeldBy(victimClientId))
                {
                    if (item.TransferHolderOnServer(victimClientId, OwnerClientId))
                    {
                        string itemName = item.ItemDisplayName;
                        NotifyCatchStolenClientRpc(itemName, item.transform.position);
                        DispatcherZinaidaController.Instance?.SpeakCustomOnServer(
                            $"Внимание! Кто-то увёл «{itemName}» прямо из-под носа напарника! Премия всё равно общая!",
                            4.5f);
                    }
                    return;
                }
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyCatchStolenClientRpc(string itemName, Vector3 pos)
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx(SfxId.UiClick, pos, 0.9f);
            }

            BroadcastLocalFunnyToast($"Улов «{itemName}» вероломно перехвачен у товарища!");
        }

        #endregion

        #region System 5: Emotes / Gestures ([5]..[8])

        private void UpdateEmoteInputAndTimer(float dt)
        {
            if (_emoteWaveAction.WasPressedThisFrame()) TriggerEmote(PlayerEmoteType.Wave);
            else if (_emotePointAction.WasPressedThisFrame()) TriggerEmote(PlayerEmoteType.Point);
            else if (_emoteClapAction.WasPressedThisFrame()) TriggerEmote(PlayerEmoteType.Clap);
            else if (_emoteFacepalmAction.WasPressedThisFrame()) TriggerEmote(PlayerEmoteType.Facepalm);

            if (_emoteTimer > 0f)
            {
                _emoteTimer -= dt;
                if (_emoteTimer <= 0f)
                {
                    SetEmoteState(PlayerEmoteType.None);
                }
            }
        }

        public void TriggerEmote(PlayerEmoteType emote)
        {
            _emoteTimer = emote == PlayerEmoteType.None ? 0f : emoteDurationSeconds;
            SetEmoteState(emote);

            if (emote != PlayerEmoteType.None && AudioManager.Instance != null)
            {
                SfxId sfx = emote switch
                {
                    PlayerEmoteType.Clap => SfxId.ScaleWeighDing,
                    PlayerEmoteType.Facepalm => SfxId.RagdollBonk,
                    _ => SfxId.UiClick
                };
                AudioManager.Instance.PlaySfx(sfx, transform.position, 0.55f);
            }
        }

        private void SetEmoteState(PlayerEmoteType emote)
        {
            _offlineEmote = emote;
            if (IsSpawned && IsOwner)
            {
                ActiveEmoteNet.Value = (byte)emote;
            }
        }

        #endregion

        #region Helpers & Input Setup

        private FirstPersonPlayerController FindNearestTeammate(float maxDist)
        {
            FirstPersonPlayerController[] all = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            FirstPersonPlayerController best = null;
            float bestSqr = maxDist * maxDist;

            for (int i = 0; i < all.Length; i++)
            {
                FirstPersonPlayerController candidate = all[i];
                if (candidate == null || candidate == _fpController)
                {
                    continue;
                }

                float sqr = (candidate.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = candidate;
                }
            }

            return best;
        }

        private FirstPersonPlayerController FindNearestCarryingTeammate(float maxDist)
        {
            FirstPersonPlayerController[] all = FindObjectsByType<FirstPersonPlayerController>(FindObjectsSortMode.None);
            FirstPersonPlayerController best = null;
            float bestSqr = maxDist * maxDist;

            for (int i = 0; i < all.Length; i++)
            {
                FirstPersonPlayerController candidate = all[i];
                if (candidate == null || candidate == _fpController)
                {
                    continue;
                }

                PlayerCarryController carry = candidate.GetComponent<PlayerCarryController>();
                bool isCarrying = carry != null && carry.IsCarrying;

                // On remote clients, check CarryableItem HolderLeft/Right if local reference isn't populated.
                if (!isCarrying && IsSpawned)
                {
                    NetworkObject netObj = candidate.GetComponent<NetworkObject>();
                    if (netObj != null)
                    {
                        CarryableItem[] items = FindObjectsByType<CarryableItem>(FindObjectsSortMode.None);
                        for (int j = 0; j < items.Length; j++)
                        {
                            if (items[j] != null && !items[j].IsPlayerBody && items[j].IsHeldBy(netObj.OwnerClientId))
                            {
                                isCarrying = true;
                                break;
                            }
                        }
                    }
                }

                if (!isCarrying)
                {
                    continue;
                }

                float sqr = (candidate.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = candidate;
                }
            }

            return best;
        }

        public static void RaiseFunnyNotification(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                OnFunnyNotification?.Invoke(message);
            }
        }

        private static void BroadcastLocalFunnyToast(string message)
        {
            RaiseFunnyNotification(message);
        }

        private void CreateInputActions()
        {
            _pushAction = new InputAction("FunnyPush", InputActionType.Button);
            _pushAction.AddBinding("<Keyboard>/q");

            _stealAction = new InputAction("FunnySteal", InputActionType.Button);
            _stealAction.AddBinding("<Keyboard>/e");

            _emoteWaveAction = new InputAction("EmoteWave", InputActionType.Button);
            _emoteWaveAction.AddBinding("<Keyboard>/5");

            _emotePointAction = new InputAction("EmotePoint", InputActionType.Button);
            _emotePointAction.AddBinding("<Keyboard>/6");

            _emoteClapAction = new InputAction("EmoteClap", InputActionType.Button);
            _emoteClapAction.AddBinding("<Keyboard>/7");

            _emoteFacepalmAction = new InputAction("EmoteFacepalm", InputActionType.Button);
            _emoteFacepalmAction.AddBinding("<Keyboard>/8");
        }

        private void EnableInputs()
        {
            _pushAction?.Enable();
            _stealAction?.Enable();
            _emoteWaveAction?.Enable();
            _emotePointAction?.Enable();
            _emoteClapAction?.Enable();
            _emoteFacepalmAction?.Enable();
        }

        private void DisableInputs()
        {
            _pushAction?.Disable();
            _stealAction?.Disable();
            _emoteWaveAction?.Disable();
            _emotePointAction?.Disable();
            _emoteClapAction?.Disable();
            _emoteFacepalmAction?.Disable();
        }

        private void DisposeInputActions()
        {
            _pushAction?.Dispose();
            _stealAction?.Dispose();
            _emoteWaveAction?.Dispose();
            _emotePointAction?.Dispose();
            _emoteClapAction?.Dispose();
            _emoteFacepalmAction?.Dispose();
        }

        #endregion
    }
}

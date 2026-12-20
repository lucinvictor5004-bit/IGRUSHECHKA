using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Fishing;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// Compact network-synchronized 3rd-person animation state (6 bytes total).
    /// </summary>
    public struct PlayerAnimNetState : INetworkSerializable, IEquatable<PlayerAnimNetState>
    {
        public byte SpeedQuantized;    // 0..255 => 0..10 m/s
        public sbyte StrafeQuantized;  // -127..127 => -1..1
        public sbyte PitchDegrees;     // -85..85
        public byte Flags;             // bit0:Grounded, bit1:Crouching, bit2:Carrying, bit3:Sprinting, bit4:EmoteWave
        public byte FishingPhaseByte;  // FishingPhase

        public bool IsGrounded => (Flags & 1) != 0;
        public bool IsCrouching => (Flags & 2) != 0;
        public bool IsCarrying => (Flags & 4) != 0;
        public bool IsSprinting => (Flags & 8) != 0;
        public bool IsEmoteWaving => (Flags & 16) != 0;
        public float SpeedMetersPerSec => (SpeedQuantized / 255f) * 10f;
        public float StrafeNormalized => StrafeQuantized / 127f;

        public static byte PackFlags(bool grounded, bool crouch, bool carry, bool sprint, bool wave)
        {
            byte f = 0;
            if (grounded) f |= 1;
            if (crouch) f |= 2;
            if (carry) f |= 4;
            if (sprint) f |= 8;
            if (wave) f |= 16;
            return f;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref SpeedQuantized);
            serializer.SerializeValue(ref StrafeQuantized);
            serializer.SerializeValue(ref PitchDegrees);
            serializer.SerializeValue(ref Flags);
            serializer.SerializeValue(ref FishingPhaseByte);
        }

        public bool Equals(PlayerAnimNetState other)
        {
            return SpeedQuantized == other.SpeedQuantized &&
                   StrafeQuantized == other.StrafeQuantized &&
                   PitchDegrees == other.PitchDegrees &&
                   Flags == other.Flags &&
                   FishingPhaseByte == other.FishingPhaseByte;
        }
    }

    /// <summary>
    /// Third-person character animation controller for «ЗАО ПОСЛЕДНИЙ УЛОВ».
    /// Supports both Humanoid AnimatorController playback AND procedural bone pose overrides
    /// (Idle breathing, Walk/Run limbs, Jump, Crouch, Cast/Reel, Carry, Emote Wave) so teammates
    /// and pier NPC friends NEVER appear frozen in T-pose.
    /// Synchronizes over NGO via a compact NetworkVariable&lt;PlayerAnimNetState&gt;.
    /// </summary>
    public class PlayerCharacterAnimator : NetworkBehaviour
    {
        private static readonly int ParamSpeed = Animator.StringToHash("Speed");
        private static readonly int ParamIsGrounded = Animator.StringToHash("IsGrounded");
        private static readonly int ParamIsCrouching = Animator.StringToHash("IsCrouching");
        private static readonly int ParamIsCarrying = Animator.StringToHash("IsCarrying");
        private static readonly int ParamFishingPhase = Animator.StringToHash("FishingPhase");
        private static readonly int ParamEmoteWave = Animator.StringToHash("EmoteWave");

        [Header("Standalone NPC / Preview Mode")]
        [SerializeField] private bool standaloneIdleMode;
        [SerializeField] private float idlePhaseOffset;
        [SerializeField] private bool occasionalFriendlyWave = true;

        [Header("Procedural Pose Tuning")]
        [SerializeField] private float armRelaxAdductionDeg = 64f;
        [SerializeField] private float elbowIdleBendDeg = 16f;
        [SerializeField] private float walkCycleFrequency = 8.5f;
        [SerializeField] private float walkLegSwingDeg = 34f;
        [SerializeField] private float runLegSwingDeg = 54f;
        [SerializeField] private float walkArmSwingDeg = 28f;
        [SerializeField] private float breathingFrequency = 1.9f;
        [SerializeField] private float breathingChestDeg = 2.6f;
        [SerializeField] private float crouchSpineForwardDeg = 22f;
        [SerializeField] private float crouchHipDropMeters = 0.34f;

        public NetworkVariable<PlayerAnimNetState> SyncedAnimState { get; } = new NetworkVariable<PlayerAnimNetState>(
            new PlayerAnimNetState { Flags = 1 },
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private FirstPersonPlayerController _fpController;
        private FishingRodController _fishingRod;
        private PlayerCarryController _carryController;
        private FunnySystemsController _funnySystems;

        private Animator _activeAnimator;
        private Transform _activeModelRoot;
        private bool _hasValidController;

        // Cached humanoid / rig bones for procedural pose (prevents T-pose even without AnimatorController)
        private Transform _pelvis;
        private Transform _spine;
        private Transform _chest;
        private Transform _head;
        private Transform _upperArmL;
        private Transform _upperArmR;
        private Transform _lowerArmL;
        private Transform _lowerArmR;
        private Transform _thighL;
        private Transform _thighR;
        private Transform _calfL;
        private Transform _calfR;

        private Vector3 _pelvisBindLocalPos;
        private Quaternion _spineBindRot;
        private Quaternion _chestBindRot;
        private Quaternion _headBindRot;
        private Quaternion _upperArmLBindRot;
        private Quaternion _upperArmRBindRot;
        private Quaternion _lowerArmLBindRot;
        private Quaternion _lowerArmRBindRot;
        private Quaternion _thighLBindRot;
        private Quaternion _thighRBindRot;
        private Quaternion _calfLBindRot;
        private Quaternion _calfRBindRot;
        private bool _bonesBound;

        private float _smoothedSpeed;
        private float _walkCyclePhase;
        private float _crouchBlend;
        private float _carryBlend;
        private float _waveBlend;
        private float _emoteBlend;
        private PlayerEmoteType _activeEmote;
        private float _fishBlend;
        private float _nextNetSyncTime;
        private float _npcWaveTimer;
        private float _npcWaveDuration;
        private PlayerAnimNetState _localState = new PlayerAnimNetState { Flags = 1 };

        private void Awake()
        {
            _fpController = GetComponent<FirstPersonPlayerController>();
            _fishingRod = GetComponent<FishingRodController>();
            _carryController = GetComponent<PlayerCarryController>();
            _funnySystems = GetComponent<FunnySystemsController>();

            if (standaloneIdleMode && Mathf.Approximately(idlePhaseOffset, 0f))
            {
                idlePhaseOffset = Mathf.Abs(GetInstanceID() % 97) * 0.13f;
            }

            _npcWaveTimer = UnityEngine.Random.Range(4f, 11f);
            BindActiveModel(null);
        }

        /// <summary>
        /// Configures this animator as a standalone living NPC friend (e.g. teammates on the pier).
        /// </summary>
        public void ConfigureStandaloneNpc(float phaseOffset, bool allowWave = true)
        {
            standaloneIdleMode = true;
            idlePhaseOffset = phaseOffset;
            occasionalFriendlyWave = allowWave;
            _npcWaveTimer = UnityEngine.Random.Range(3f, 9f);
            BindActiveModel(transform);
        }

        /// <summary>
        /// Re-binds the animator and procedural skeleton cache whenever the active character model switches.
        /// </summary>
        public void BindActiveModel(Transform modelRoot)
        {
            _activeModelRoot = modelRoot;
            _activeAnimator = null;
            _hasValidController = false;
            _bonesBound = false;

            if (modelRoot != null)
            {
                _activeAnimator = modelRoot.GetComponentInChildren<Animator>(includeInactive: true);
            }
            else
            {
                Animator[] animators = GetComponentsInChildren<Animator>(includeInactive: false);
                if (animators.Length > 0)
                {
                    _activeAnimator = animators[0];
                    _activeModelRoot = _activeAnimator.transform;
                }
            }

            if (_activeAnimator != null)
            {
                // Cache humanoid bones while Animator is still valid, then disable Animator so
                // generated Anim_Idle (RootT.y=0) NEVER pulls networked friends halfway into the pier!
                CacheHumanoidBones(_activeAnimator, _activeModelRoot != null ? _activeModelRoot : transform);
                _activeAnimator.enabled = false;
                _hasValidController = false;
            }
            else if (_activeModelRoot != null)
            {
                CacheHumanoidBones(null, _activeModelRoot);
            }

            // Ensure visual feet sit cleanly at player root Y = 0 (full ~1.82m height)
            if (_activeModelRoot != null && !standaloneIdleMode)
            {
                Renderer[] rends = _activeModelRoot.GetComponentsInChildren<Renderer>(includeInactive: false);
                if (rends.Length > 0)
                {
                    Bounds b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    if (b.size.y > 0.25f)
                    {
                        float targetHeight = 1.82f;
                        if (b.size.y < 1.35f || b.size.y > 2.25f)
                        {
                            float factor = targetHeight / b.size.y;
                            _activeModelRoot.localScale *= factor;
                            b = rends[0].bounds;
                            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                        }
                        float footDelta = transform.position.y - b.min.y;
                        if (Mathf.Abs(footDelta) > 0.03f)
                        {
                            _activeModelRoot.position += new Vector3(0f, footDelta, 0f);
                        }
                    }
                }
            }
        }

        private void Update()
        {
            if (standaloneIdleMode)
            {
                UpdateStandaloneNpcState(Time.deltaTime);
                UpdateAnimatorParameters(_localState, Time.deltaTime);
                return;
            }

            bool isLocalDriver = IsSpawned ? IsOwner : (_fpController != null && _fpController.IsLocalControlActive);
            if (isLocalDriver)
            {
                PlayerAnimNetState sampled = SampleLocalControllerState();
                _localState = sampled;

                if (IsSpawned && Time.unscaledTime >= _nextNetSyncTime)
                {
                    _nextNetSyncTime = Time.unscaledTime + 0.066f; // ~15 Hz
                    if (!SyncedAnimState.Value.Equals(sampled))
                    {
                        SyncedAnimState.Value = sampled;
                    }
                }
            }
            else if (IsSpawned)
            {
                _localState = SyncedAnimState.Value;
            }

            UpdateAnimatorParameters(_localState, Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (!_bonesBound)
            {
                return;
            }

            // If a full Humanoid AnimatorController is running, apply subtle additive head/wave polish;
            // if no AnimatorController is assigned, run the complete procedural rig so T-pose NEVER happens.
            if (!_hasValidController)
            {
                ApplyProceduralBoneRig(_localState);
            }
            else
            {
                ApplyAdditiveHeadLook(_localState);
            }
        }

        private void UpdateStandaloneNpcState(float dt)
        {
            bool waving = false;
            if (occasionalFriendlyWave)
            {
                if (_npcWaveDuration > 0f)
                {
                    _npcWaveDuration -= dt;
                    waving = true;
                }
                else
                {
                    _npcWaveTimer -= dt;
                    if (_npcWaveTimer <= 0f)
                    {
                        _npcWaveDuration = UnityEngine.Random.Range(1.8f, 2.8f);
                        _npcWaveTimer = UnityEngine.Random.Range(7f, 15f);
                        waving = true;
                    }
                }
            }

            _localState = new PlayerAnimNetState
            {
                SpeedQuantized = 0,
                StrafeQuantized = 0,
                PitchDegrees = 0,
                Flags = PlayerAnimNetState.PackFlags(grounded: true, crouch: false, carry: false, sprint: false, wave: waving),
                FishingPhaseByte = 0
            };
        }

        private PlayerAnimNetState SampleLocalControllerState()
        {
            float speed = _fpController != null ? _fpController.HorizontalSpeed : 0f;
            Vector2 moveIn = _fpController != null ? _fpController.LocalMoveInput : Vector2.zero;
            float pitch = _fpController != null ? _fpController.CurrentPitch : 0f;
            bool grounded = _fpController == null || _fpController.IsGrounded;
            bool crouch = _fpController != null && _fpController.IsCrouching;
            bool sprint = _fpController != null && _fpController.IsSprinting;
            bool wave = _fpController != null && _fpController.IsEmoteWaving;
            bool carry = _carryController != null && _carryController.IsCarrying;
            byte fishPhase = _fishingRod != null ? (byte)_fishingRod.CurrentPhase : (byte)0;

            return new PlayerAnimNetState
            {
                SpeedQuantized = (byte)Mathf.Clamp(Mathf.RoundToInt((speed / 10f) * 255f), 0, 255),
                StrafeQuantized = (sbyte)Mathf.Clamp(Mathf.RoundToInt(moveIn.x * 127f), -127, 127),
                PitchDegrees = (sbyte)Mathf.Clamp(Mathf.RoundToInt(pitch), -85, 85),
                Flags = PlayerAnimNetState.PackFlags(grounded, crouch, carry, sprint, wave),
                FishingPhaseByte = fishPhase
            };
        }

        private void UpdateAnimatorParameters(PlayerAnimNetState state, float dt)
        {
            _smoothedSpeed = Mathf.Lerp(_smoothedSpeed, state.SpeedMetersPerSec, Mathf.Clamp01(dt * 12f));
            _crouchBlend = Mathf.MoveTowards(_crouchBlend, state.IsCrouching ? 1f : 0f, dt * 8f);
            _carryBlend = Mathf.MoveTowards(_carryBlend, state.IsCarrying ? 1f : 0f, dt * 8f);

            PlayerEmoteType sampledEmote = _funnySystems != null ? _funnySystems.CurrentEmote : PlayerEmoteType.None;
            if (sampledEmote == PlayerEmoteType.None && state.IsEmoteWaving)
            {
                sampledEmote = PlayerEmoteType.Wave;
            }

            if (sampledEmote != PlayerEmoteType.None)
            {
                _activeEmote = sampledEmote;
            }

            _emoteBlend = Mathf.MoveTowards(_emoteBlend, sampledEmote != PlayerEmoteType.None ? 1f : 0f, dt * 7f);
            _waveBlend = Mathf.MoveTowards(_waveBlend, (state.IsEmoteWaving || sampledEmote == PlayerEmoteType.Wave) ? 1f : 0f, dt * 6f);
            bool fishingActive = state.FishingPhaseByte != (byte)FishingPhase.Idle;
            _fishBlend = Mathf.MoveTowards(_fishBlend, fishingActive ? 1f : 0f, dt * 7f);

            if (_smoothedSpeed > 0.15f && state.IsGrounded)
            {
                float strideScale = Mathf.Clamp(_smoothedSpeed / 4.6f, 0.5f, 1.65f);
                _walkCyclePhase += dt * walkCycleFrequency * strideScale;
            }

            if (_activeAnimator == null || !_hasValidController || !_activeAnimator.isActiveAndEnabled)
            {
                return;
            }

            _activeAnimator.SetFloat(ParamSpeed, _smoothedSpeed);
            _activeAnimator.SetBool(ParamIsGrounded, state.IsGrounded);
            _activeAnimator.SetBool(ParamIsCrouching, state.IsCrouching);
            _activeAnimator.SetBool(ParamIsCarrying, state.IsCarrying);
            _activeAnimator.SetInteger(ParamFishingPhase, state.FishingPhaseByte);
            _activeAnimator.SetBool(ParamEmoteWave, state.IsEmoteWaving);
        }

        private void ApplyAdditiveHeadLook(PlayerAnimNetState state)
        {
            if (_head == null)
            {
                return;
            }

            float t = Time.time + idlePhaseOffset;
            float idleYaw = standaloneIdleMode ? Mathf.Sin(t * 0.55f) * 14f : 0f;
            float pitch = standaloneIdleMode ? Mathf.Sin(t * 0.9f) * 3.5f : Mathf.Clamp(state.PitchDegrees * 0.45f, -35f, 35f);
            _head.localRotation *= Quaternion.Euler(pitch, idleYaw, 0f);
        }

        private void ApplyProceduralBoneRig(PlayerAnimNetState state)
        {
            float t = Time.time + idlePhaseOffset;
            float breath = Mathf.Sin(t * breathingFrequency);
            float moveNorm = Mathf.Clamp01(_smoothedSpeed / 6.5f);
            float swingSin = Mathf.Sin(_walkCyclePhase);
            float swingCos = Mathf.Cos(_walkCyclePhase);

            // 1. Pelvis bounce + crouch drop
            if (_pelvis != null)
            {
                float walkBounce = state.IsGrounded ? Mathf.Abs(swingCos) * 0.045f * moveNorm : 0f;
                float breathY = breath * 0.008f;
                Vector3 targetPelvis = _pelvisBindLocalPos + new Vector3(0f, walkBounce + breathY - _crouchBlend * crouchHipDropMeters, 0f);
                _pelvis.localPosition = targetPelvis;
            }

            // 2. Spine & Chest breathing + crouch lean
            if (_spine != null)
            {
                float lean = _crouchBlend * crouchSpineForwardDeg + moveNorm * 6f;
                float twist = swingSin * 4.5f * moveNorm;
                _spine.localRotation = _spineBindRot * Quaternion.Euler(lean, twist, 0f);
            }

            if (_chest != null)
            {
                float chestBreath = breath * breathingChestDeg;
                _chest.localRotation = _chestBindRot * Quaternion.Euler(chestBreath, 0f, 0f);
            }

            // 3. Head look
            if (_head != null)
            {
                float headYaw = standaloneIdleMode ? Mathf.Sin(t * 0.52f) * 16f : 0f;
                float headPitch = standaloneIdleMode
                    ? Mathf.Sin(t * 0.85f) * 4f
                    : Mathf.Clamp(state.PitchDegrees * 0.5f, -38f, 38f);
                _head.localRotation = _headBindRot * Quaternion.Euler(headPitch, headYaw, 0f);
            }

            // 4. Legs (Walk / Run / Jump / Crouch)
            float legAmp = Mathf.Lerp(walkLegSwingDeg, runLegSwingDeg, state.IsSprinting ? 1f : moveNorm * 0.5f);
            float leftThighPitch = state.IsGrounded
                ? swingSin * legAmp * moveNorm - _crouchBlend * 34f
                : -26f;
            float rightThighPitch = state.IsGrounded
                ? -swingSin * legAmp * moveNorm - _crouchBlend * 34f
                : 18f;

            float leftCalfBend = state.IsGrounded
                ? Mathf.Max(0f, -swingCos) * 42f * moveNorm + _crouchBlend * 52f
                : 44f;
            float rightCalfBend = state.IsGrounded
                ? Mathf.Max(0f, swingCos) * 42f * moveNorm + _crouchBlend * 52f
                : 24f;

            ApplyWorldAxisBoneOffset(_thighL, _thighLBindRot, transform.right, leftThighPitch);
            ApplyWorldAxisBoneOffset(_thighR, _thighRBindRot, transform.right, rightThighPitch);
            ApplyWorldAxisBoneOffset(_calfL, _calfLBindRot, transform.right, leftCalfBend);
            ApplyWorldAxisBoneOffset(_calfR, _calfRBindRot, transform.right, rightCalfBend);

            // 5. Arms (Relaxed down from T-pose + Walk swing + Carry + Fishing + Wave)
            float idleSway = Mathf.Sin(t * 1.15f) * 2.5f;
            float leftArmPitch = -swingSin * walkArmSwingDeg * moveNorm + idleSway;
            float rightArmPitch = swingSin * walkArmSwingDeg * moveNorm - idleSway;

            // Blend into Carry (both arms raised forward)
            leftArmPitch = Mathf.Lerp(leftArmPitch, -58f, _carryBlend);
            rightArmPitch = Mathf.Lerp(rightArmPitch, -58f, _carryBlend);

            // Blend into Fishing (right arm forward/up holding rod)
            if (_fishBlend > 0.01f)
            {
                float fishPitch = state.FishingPhaseByte == (byte)FishingPhase.ChargingCast ? -115f : -62f;
                rightArmPitch = Mathf.Lerp(rightArmPitch, fishPitch, _fishBlend);
                leftArmPitch = Mathf.Lerp(leftArmPitch, -40f, _fishBlend);
            }

            // Blend into Emotes ([5] Wave, [6] Point, [7] Clap, [8] Facepalm)
            float leftAdduction = armRelaxAdductionDeg;
            float rightAdduction = armRelaxAdductionDeg;
            float leftElbowBend = elbowIdleBendDeg + Mathf.Max(0f, swingSin) * 18f * moveNorm + _carryBlend * 35f;
            float rightElbowBend = elbowIdleBendDeg + _carryBlend * 35f + _fishBlend * 24f;

            if (_emoteBlend > 0.01f)
            {
                switch (_activeEmote)
                {
                    case PlayerEmoteType.Wave:
                    {
                        float waveOsc = Mathf.Sin(Time.time * 10.5f) * 24f;
                        rightAdduction = Mathf.Lerp(rightAdduction, -48f + waveOsc * 0.4f, _emoteBlend);
                        rightArmPitch = Mathf.Lerp(rightArmPitch, -18f, _emoteBlend);
                        rightElbowBend = Mathf.Lerp(rightElbowBend, 55f + waveOsc, _emoteBlend);
                        break;
                    }
                    case PlayerEmoteType.Point:
                    {
                        rightAdduction = Mathf.Lerp(rightAdduction, 12f, _emoteBlend);
                        rightArmPitch = Mathf.Lerp(rightArmPitch, -88f, _emoteBlend);
                        rightElbowBend = Mathf.Lerp(rightElbowBend, 4f, _emoteBlend);
                        break;
                    }
                    case PlayerEmoteType.Clap:
                    {
                        float clapOsc = Mathf.Abs(Mathf.Sin(Time.time * 11f));
                        leftAdduction = Mathf.Lerp(leftAdduction, 34f - clapOsc * 16f, _emoteBlend);
                        rightAdduction = Mathf.Lerp(rightAdduction, 34f - clapOsc * 16f, _emoteBlend);
                        leftArmPitch = Mathf.Lerp(leftArmPitch, -64f, _emoteBlend);
                        rightArmPitch = Mathf.Lerp(rightArmPitch, -64f, _emoteBlend);
                        leftElbowBend = Mathf.Lerp(leftElbowBend, 68f + clapOsc * 18f, _emoteBlend);
                        rightElbowBend = Mathf.Lerp(rightElbowBend, 68f + clapOsc * 18f, _emoteBlend);
                        break;
                    }
                    case PlayerEmoteType.Facepalm:
                    {
                        rightAdduction = Mathf.Lerp(rightAdduction, 18f, _emoteBlend);
                        rightArmPitch = Mathf.Lerp(rightArmPitch, -118f, _emoteBlend);
                        rightElbowBend = Mathf.Lerp(rightElbowBend, 108f, _emoteBlend);
                        if (_head != null)
                        {
                            _head.localRotation = _headBindRot * Quaternion.Euler(22f * _emoteBlend, 0f, -8f * _emoteBlend);
                        }
                        break;
                    }
                }
            }

            ApplyArmWorldOffset(_upperArmL, _upperArmLBindRot, isLeft: true, leftAdduction, leftArmPitch);
            ApplyArmWorldOffset(_upperArmR, _upperArmRBindRot, isLeft: false, rightAdduction, rightArmPitch);

            ApplyWorldAxisBoneOffset(_lowerArmL, _lowerArmLBindRot, -transform.right, leftElbowBend);
            ApplyWorldAxisBoneOffset(_lowerArmR, _lowerArmRBindRot, -transform.right, rightElbowBend);
        }

        private void ApplyWorldAxisBoneOffset(Transform bone, Quaternion bindLocalRot, Vector3 worldAxis, float angleDeg)
        {
            if (bone == null || bone.parent == null)
            {
                return;
            }

            Vector3 parentLocalAxis = bone.parent.InverseTransformDirection(worldAxis);
            bone.localRotation = Quaternion.AngleAxis(angleDeg, parentLocalAxis) * bindLocalRot;
        }

        private void ApplyArmWorldOffset(Transform bone, Quaternion bindLocalRot, bool isLeft, float adductionDeg, float forwardPitchDeg)
        {
            if (bone == null || bone.parent == null)
            {
                return;
            }

            // Drop arm from T-pose down toward body around character forward axis, then swing around character right axis.
            float rollSign = isLeft ? 1f : -1f;
            Vector3 fwdInParent = bone.parent.InverseTransformDirection(transform.forward);
            Vector3 rightInParent = bone.parent.InverseTransformDirection(transform.right);

            Quaternion dropRot = Quaternion.AngleAxis(adductionDeg * rollSign, fwdInParent);
            Quaternion pitchRot = Quaternion.AngleAxis(forwardPitchDeg, rightInParent);
            bone.localRotation = pitchRot * dropRot * bindLocalRot;
        }

        private void CacheHumanoidBones(Animator animator, Transform root)
        {
            _pelvis = ResolveBone(animator, HumanBodyBones.Hips, root, "pelvis", "hips");
            _spine = ResolveBone(animator, HumanBodyBones.Spine, root, "spine_01", "spine");
            _chest = ResolveBone(animator, HumanBodyBones.Chest, root, "spine_02", "chest");
            _head = ResolveBone(animator, HumanBodyBones.Head, root, "head");
            _upperArmL = ResolveBone(animator, HumanBodyBones.LeftUpperArm, root, "upperarm_l");
            _upperArmR = ResolveBone(animator, HumanBodyBones.RightUpperArm, root, "upperarm_r");
            _lowerArmL = ResolveBone(animator, HumanBodyBones.LeftLowerArm, root, "lowerarm_l");
            _lowerArmR = ResolveBone(animator, HumanBodyBones.RightLowerArm, root, "lowerarm_r");
            _thighL = ResolveBone(animator, HumanBodyBones.LeftUpperLeg, root, "thigh_l");
            _thighR = ResolveBone(animator, HumanBodyBones.RightUpperLeg, root, "thigh_r");
            _calfL = ResolveBone(animator, HumanBodyBones.LeftLowerLeg, root, "calf_l");
            _calfR = ResolveBone(animator, HumanBodyBones.RightLowerLeg, root, "calf_r");

            if (_pelvis != null) _pelvisBindLocalPos = _pelvis.localPosition;
            if (_spine != null) _spineBindRot = _spine.localRotation;
            if (_chest != null) _chestBindRot = _chest.localRotation;
            if (_head != null) _headBindRot = _head.localRotation;
            if (_upperArmL != null) _upperArmLBindRot = _upperArmL.localRotation;
            if (_upperArmR != null) _upperArmRBindRot = _upperArmR.localRotation;
            if (_lowerArmL != null) _lowerArmLBindRot = _lowerArmL.localRotation;
            if (_lowerArmR != null) _lowerArmRBindRot = _lowerArmR.localRotation;
            if (_thighL != null) _thighLBindRot = _thighL.localRotation;
            if (_thighR != null) _thighRBindRot = _thighR.localRotation;
            if (_calfL != null) _calfLBindRot = _calfL.localRotation;
            if (_calfR != null) _calfRBindRot = _calfR.localRotation;

            _bonesBound = _pelvis != null || _upperArmL != null || _upperArmR != null;
        }

        private static Transform ResolveBone(Animator animator, HumanBodyBones humanBone, Transform root, params string[] fallbackNames)
        {
            if (animator != null && animator.isHuman)
            {
                Transform t = animator.GetBoneTransform(humanBone);
                if (t != null)
                {
                    return t;
                }
            }

            if (root == null)
            {
                return null;
            }

            Transform[] all = root.GetComponentsInChildren<Transform>(includeInactive: true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                for (int j = 0; j < fallbackNames.Length; j++)
                {
                    if (string.Equals(n, fallbackNames[j], StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i];
                    }
                }
            }

            return null;
        }
    }
}

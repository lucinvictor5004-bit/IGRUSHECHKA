using UnityEngine;
using UnityEngine.Rendering.Universal;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core.Configs;
using ZaoLastCatch.Fishing;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// First-person hands & equipment ViewModel controller rendered by a dedicated URP Overlay camera
    /// (FirstPersonArmsCamera, culling ONLY Layer 'ViewModel').
    /// Guarantees zero wall/boat clipping, uses real Prop_FishingRod.fbx + FP_Arms.fbx (no primitives),
    /// provides RodTipTransform for world-space fishing line alignment, and drives procedural
    /// Idle / Walk / Run / CastCharge / CastThrow / Reeling / Carrying animations.
    /// </summary>
    public class FirstPersonViewModelController : MonoBehaviour
    {
        [Header("Configuration")]
        [SerializeField] private PlayerMovementConfigSO movementConfig;

        [Header("Cameras")]
        [SerializeField] private Camera mainCamera;
        [SerializeField] private Camera armsOverlayCamera;

        [Header("ViewModel Hierarchy")]
        [SerializeField] private Transform viewModelRoot;
        [SerializeField] private Transform armsPivot;
        [SerializeField] private Transform fishingRodPivot;
        [SerializeField] private Transform rodTipTransform;
        [SerializeField] private Transform flashlightPivot;
        [SerializeField] private Transform carryHoldPoint;

        [Header("Slot Base Poses (Local to ArmsPivot)")]
        [SerializeField] private Vector3 rodBaseLocalPos = new Vector3(0.28f, -0.30f, 0.56f);
        [SerializeField] private Vector3 rodBaseLocalEuler = new Vector3(12f, -6f, 3f);
        [SerializeField] private Vector3 carryArmsOffset = new Vector3(0f, -0.10f, 0.14f);
        [SerializeField] private Vector3 carryArmsEuler = new Vector3(-14f, 0f, 0f);
        [SerializeField] private float hiddenSlotDropY = -0.55f;

        public Camera OverlayCamera => armsOverlayCamera;
        public Transform RodTipTransform => rodTipTransform;
        public Transform CarryHoldPoint => carryHoldPoint;

        private FirstPersonPlayerController _fpController;
        private FishingRodController _fishingRod;
        private PlayerCarryController _carryController;
        private CatchRevealAnimator _catchReveal;

        private Vector3 _armsBaseLocalPos;
        private Quaternion _armsBaseLocalRot = Quaternion.identity;
        private Vector3 _rodInitLocalPos;
        private Quaternion _rodInitLocalRot = Quaternion.identity;
        private bool _rodAttachedToHandBone;
        private Vector3 _currentSwayPos;
        private float _currentStrafeTilt;
        private float _walkBobTimer;
        private float _breathTimer;
        private float _castThrowImpulse;
        private float _throwItemImpulse;
        private float _rodEquipBlend = 1f;
        private float _flashlightEquipBlend;
        private float _carryBlend;
        private float _trophyHoldBlend;
        private bool _isLocalOwner;

        // Cached FP_Arms bones for vivid per-arm procedural animation (Idle, Walk, Cast, Reel, Carry, Throw)
        private Transform _leftArmBone;
        private Transform _rightArmBone;
        private Transform _leftHandBone;
        private Transform _rightHandBone;
        private Quaternion _leftArmBindRot = Quaternion.identity;
        private Quaternion _rightArmBindRot = Quaternion.identity;
        private Quaternion _leftHandBindRot = Quaternion.identity;
        private Quaternion _rightHandBindRot = Quaternion.identity;
        private Vector3 _leftArmBindPos;
        private Vector3 _rightArmBindPos;
        private bool _wasCarryingLastFrame;

        private void Awake()
        {
            _fpController = GetComponentInParent<FirstPersonPlayerController>();
            _fishingRod = GetComponentInParent<FishingRodController>();
            _carryController = GetComponentInParent<PlayerCarryController>();
            _catchReveal = GetComponentInParent<CatchRevealAnimator>();

            if (movementConfig == null)
            {
                movementConfig = ScriptableObject.CreateInstance<PlayerMovementConfigSO>();
            }

            if (viewModelRoot == null)
            {
                viewModelRoot = transform;
            }

            if (armsPivot != null)
            {
                _armsBaseLocalPos = armsPivot.localPosition;
                _armsBaseLocalRot = armsPivot.localRotation;
                CacheFpArmBones();
            }

            if (fishingRodPivot != null)
            {
                _rodInitLocalPos = fishingRodPivot.localPosition;
                _rodInitLocalRot = fishingRodPivot.localRotation;
                _rodAttachedToHandBone = armsPivot != null && fishingRodPivot.parent != armsPivot;
            }

            ApplyViewModelLayer();
        }

        /// <summary>
        /// Enables or disables the first-person arms & overlay camera depending on local ownership.
        /// </summary>
        public void SetActiveForLocalOwner(bool isLocalOwner, Camera baseCamera)
        {
            _isLocalOwner = isLocalOwner;
            if (baseCamera != null)
            {
                mainCamera = baseCamera;
            }

            if (viewModelRoot != null)
            {
                viewModelRoot.gameObject.SetActive(isLocalOwner);
            }

            if (armsOverlayCamera != null)
            {
                armsOverlayCamera.enabled = isLocalOwner;
            }

            if (isLocalOwner)
            {
                ApplyViewModelLayer();
                ConfigureOverlayCamera(mainCamera);
            }
        }

        /// <summary>
        /// Ensures FirstPersonArmsCamera is configured as a URP Overlay camera on the ViewModel layer
        /// and registered cleanly in the base camera's URP camera stack.
        /// </summary>
        public void ConfigureOverlayCamera(Camera baseCamera)
        {
            if (baseCamera == null)
            {
                return;
            }

            mainCamera = baseCamera;

            int viewModelMask = ZaoLayerNames.ViewModelMask;
            int localBodyMask = ZaoLayerNames.LocalPlayerBodyMask;

            // Main camera excludes both LocalPlayerBody (P0-1 fix) and ViewModel (rendered by overlay).
            baseCamera.cullingMask &= ~(viewModelMask | localBodyMask);

            UniversalAdditionalCameraData baseData = baseCamera.GetUniversalAdditionalCameraData();
            if (baseData != null)
            {
                baseData.renderType = CameraRenderType.Base;
            }

            if (armsOverlayCamera == null)
            {
                return;
            }

            armsOverlayCamera.cullingMask = viewModelMask;
            armsOverlayCamera.nearClipPlane = 0.01f;
            armsOverlayCamera.farClipPlane = 10f;
            armsOverlayCamera.fieldOfView = baseCamera.fieldOfView;
            armsOverlayCamera.allowHDR = baseCamera.allowHDR;
            armsOverlayCamera.allowMSAA = baseCamera.allowMSAA;

            AudioListener overlayListener = armsOverlayCamera.GetComponent<AudioListener>();
            if (overlayListener != null)
            {
                overlayListener.enabled = false;
            }

            UniversalAdditionalCameraData overlayData = armsOverlayCamera.GetUniversalAdditionalCameraData();
            if (overlayData != null)
            {
                overlayData.renderType = CameraRenderType.Overlay;
                overlayData.renderShadows = false;
            }

            if (baseData != null && !baseData.cameraStack.Contains(armsOverlayCamera))
            {
                baseData.cameraStack.Add(armsOverlayCamera);
            }
        }

        /// <summary>
        /// Triggers the snappy forward cast flick animation when releasing LMB cast charge.
        /// </summary>
        public void TriggerCastThrow()
        {
            _castThrowImpulse = 1.0f;
        }

        public void SetConfig(PlayerMovementConfigSO config)
        {
            if (config != null)
            {
                movementConfig = config;
            }
        }

        private void LateUpdate()
        {
            if (!_isLocalOwner)
            {
                return;
            }

            // Keep overlay FOV matched to main camera so world-space fishing line aligns exactly with RodTip.
            if (armsOverlayCamera != null && mainCamera != null)
            {
                armsOverlayCamera.fieldOfView = mainCamera.fieldOfView;
            }

            UpdateProceduralAnimations(Time.deltaTime);
        }

        private void UpdateProceduralAnimations(float dt)
        {
            if (armsPivot == null || movementConfig == null)
            {
                return;
            }

            bool isHoldingTrophy = _catchReveal != null && _catchReveal.IsHoldingTrophy;
            bool isCarrying = (_carryController != null && _carryController.IsCarrying) || isHoldingTrophy;
            int activeSlot = _fpController != null ? _fpController.ActiveSlot : 0;
            bool wantsRod = !isCarrying && activeSlot == (int)InventorySlotType.FishingRod;
            bool wantsFlashlight = !isCarrying && activeSlot == (int)InventorySlotType.Flashlight;

            float switchRate = movementConfig.slotSwitchSpeed * dt;
            _rodEquipBlend = Mathf.MoveTowards(_rodEquipBlend, wantsRod ? 1f : 0f, switchRate);
            _flashlightEquipBlend = Mathf.MoveTowards(_flashlightEquipBlend, wantsFlashlight ? 1f : 0f, switchRate);
            _carryBlend = Mathf.MoveTowards(_carryBlend, isCarrying ? 1f : 0f, switchRate);
            _trophyHoldBlend = Mathf.MoveTowards(_trophyHoldBlend, isHoldingTrophy ? 1f : 0f, switchRate * 1.4f);

            // 1. Weapon sway from raw look delta
            Vector2 lookDelta = _fpController != null ? _fpController.LastLookDelta : Vector2.zero;
            Vector3 targetSway = new Vector3(
                Mathf.Clamp(-lookDelta.x * movementConfig.swayAmount, -movementConfig.maxSwayOffset, movementConfig.maxSwayOffset),
                Mathf.Clamp(-lookDelta.y * movementConfig.swayAmount, -movementConfig.maxSwayOffset, movementConfig.maxSwayOffset),
                0f);
            _currentSwayPos = Vector3.Lerp(_currentSwayPos, targetSway, Mathf.Clamp01(movementConfig.swaySmoothSpeed * dt));

            // 2. Strafe roll tilt
            Vector2 moveInput = _fpController != null ? _fpController.LocalMoveInput : Vector2.zero;
            float targetTilt = -moveInput.x * movementConfig.strafeTiltDegrees;
            _currentStrafeTilt = Mathf.Lerp(_currentStrafeTilt, targetTilt, Mathf.Clamp01(movementConfig.swaySmoothSpeed * dt));

            // 3. Idle breathing + Walk/Run figure-8 bobbing
            _breathTimer += dt * movementConfig.idleBreathFreq;
            Vector3 breathOffset = new Vector3(
                Mathf.Cos(_breathTimer * 0.5f) * movementConfig.idleBreathAmp * 0.5f,
                Mathf.Sin(_breathTimer) * movementConfig.idleBreathAmp,
                0f);

            Vector3 walkBobOffset = Vector3.zero;
            bool grounded = _fpController != null && _fpController.IsGrounded;
            float moveNorm = _fpController != null ? _fpController.NormalizedMoveSpeed : 0f;
            if (grounded && moveNorm > 0.08f)
            {
                bool sprinting = _fpController.IsSprinting;
                float bobFreq = movementConfig.headbobFreq * (sprinting ? movementConfig.sprintHeadbobFreqMultiplier : 1f);
                _walkBobTimer += dt * bobFreq;
                float amp = movementConfig.viewModelBobAmp * Mathf.Clamp01(moveNorm) * (sprinting ? 1.35f : 1f);
                walkBobOffset = new Vector3(
                    Mathf.Cos(_walkBobTimer * 0.5f) * amp,
                    Mathf.Abs(Mathf.Sin(_walkBobTimer)) * -amp * 0.85f,
                    0f);
            }
            else
            {
                _walkBobTimer = Mathf.Lerp(_walkBobTimer, 0f, Mathf.Clamp01(dt * 6f));
            }

            // 4. Carry & Trophy Showcase & Cast motion on arms root (so hand + rod always move as one unit!)
            if (_wasCarryingLastFrame && !isCarrying)
            {
                _throwItemImpulse = 1.0f;
            }
            _wasCarryingLastFrame = isCarrying;
            _throwItemImpulse = Mathf.MoveTowards(_throwItemImpulse, 0f, dt * 4.5f);

            float castCharge = _fishingRod != null ? _fishingRod.CastChargeNormalized : 0f;
            float throwCharge = _carryController != null ? _carryController.ThrowChargeNormalized : 0f;
            FishingPhase fishPhase = _fishingRod != null ? _fishingRod.CurrentPhase : FishingPhase.Idle;
            bool isReelingNow = _fishingRod != null && _fishingRod.IsActivelyReeling;
            float tensionNow = _fishingRod != null ? _fishingRod.TensionNormalized : 0f;

            Vector3 carryPos = Vector3.Lerp(Vector3.zero, carryArmsOffset + new Vector3(0f, 0.06f, 0.08f), _carryBlend);
            carryPos += new Vector3(0f, 0.14f * _trophyHoldBlend, 0.12f * _trophyHoldBlend);
            carryPos += new Vector3(0f, -throwCharge * 0.06f, -throwCharge * 0.12f + _throwItemImpulse * 0.16f);
            Quaternion carryRot = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(carryArmsEuler + new Vector3(12f, 0f, 0f)), _carryBlend);
            Quaternion throwRot = Quaternion.Euler(-throwCharge * 18f + _throwItemImpulse * 22f, 0f, 0f);

            Vector3 castArmOffset = new Vector3(0f, castCharge * 0.09f, -castCharge * 0.11f) + new Vector3(0f, -_castThrowImpulse * 0.05f, _castThrowImpulse * 0.12f);
            Quaternion castArmRot = Quaternion.Euler(-castCharge * 24f + _castThrowImpulse * 28f, 0f, 0f);

            // Vivid idle/walk/reel breathing on root
            Vector3 vividWalkBob = walkBobOffset * 1.85f;
            Vector3 vividBreath = breathOffset * 1.75f;
            armsPivot.localPosition = _armsBaseLocalPos + _currentSwayPos + vividBreath + vividWalkBob + carryPos + castArmOffset;
            armsPivot.localRotation = _armsBaseLocalRot * carryRot * throwRot * castArmRot * Quaternion.Euler(0f, 0f, _currentStrafeTilt * 1.35f);

            AnimateIndividualArmBones(dt, moveNorm, grounded, castCharge, throwCharge, fishPhase, isReelingNow, tensionNow);

            // 5. Fishing Rod pose (Idle / CastCharge / CastThrow / Reeling)
            UpdateFishingRodPose(dt);

            // 6. Flashlight pose
            if (flashlightPivot != null)
            {
                bool showFlashlight = _flashlightEquipBlend > 0.01f;
                if (flashlightPivot.gameObject.activeSelf != showFlashlight)
                {
                    flashlightPivot.gameObject.SetActive(showFlashlight);
                }

                if (showFlashlight)
                {
                    float drop = Mathf.Lerp(hiddenSlotDropY, 0f, _flashlightEquipBlend);
                    flashlightPivot.localPosition = new Vector3(0.24f, -0.22f + drop, 0.48f);
                }
            }
        }

        private void UpdateFishingRodPose(float dt)
        {
            if (fishingRodPivot == null)
            {
                return;
            }

            bool showRod = _rodEquipBlend > 0.01f;
            if (fishingRodPivot.gameObject.activeSelf != showRod)
            {
                fishingRodPivot.gameObject.SetActive(showRod);
            }

            if (!showRod)
            {
                return;
            }

            _castThrowImpulse = Mathf.MoveTowards(_castThrowImpulse, 0f, movementConfig.castThrowDecaySpeed * dt);

            float castCharge = _fishingRod != null ? _fishingRod.CastChargeNormalized : 0f;
            FishingPhase phase = _fishingRod != null ? _fishingRod.CurrentPhase : FishingPhase.Idle;
            float tension = _fishingRod != null ? _fishingRod.TensionNormalized : 0f;
            bool activelyReeling = _fishingRod != null && _fishingRod.IsActivelyReeling;

            float equipDropY = Mathf.Lerp(hiddenSlotDropY, 0f, _rodEquipBlend);

            // Cast charge pulls the rod back and pitches the tip upward
            Vector3 chargeOffset = new Vector3(0f, castCharge * 0.09f, -castCharge * movementConfig.castChargePullBackZ);
            float chargePitch = -castCharge * movementConfig.castChargePitchUpDeg;

            // Cast throw snaps the rod forward then smoothly recovers
            float throwPitch = -_castThrowImpulse * movementConfig.castThrowKickPitchDeg;
            Vector3 throwOffset = new Vector3(0f, -_castThrowImpulse * 0.04f, _castThrowImpulse * 0.14f);

            // Reeling bends/tilts the rod back under tension and adds high-frequency vibration
            Vector3 reelOffset = Vector3.zero;
            Vector3 reelEuler = Vector3.zero;
            if (phase == FishingPhase.BiteWindow)
            {
                float biteTwitch = Mathf.Sin(Time.time * 28f) * 4.5f;
                reelEuler.x = biteTwitch;
                reelOffset.y = Mathf.Sin(Time.time * 28f) * 0.015f;
            }
            else if (phase == FishingPhase.Reeling)
            {
                float tensionPull = Mathf.Lerp(0.25f, 1.0f, tension);
                float crankCycle = activelyReeling ? Mathf.Sin(Time.time * 16f) * 0.014f : 0f;
                float vibAmp = tension * tension * movementConfig.reelingTensionShakeAmp;
                float t = Time.time * movementConfig.reelingTensionShakeFreq;

                reelOffset = new Vector3(
                    (Mathf.PerlinNoise(t, 1.7f) * 2f - 1f) * vibAmp + crankCycle * 0.5f,
                    (Mathf.PerlinNoise(3.1f, t) * 2f - 1f) * vibAmp + crankCycle,
                    -0.06f * tensionPull);

                float counterPullYaw = 0f;
                if (_fishingRod != null)
                {
                    if (_fishingRod.CurrentFightState == FishFightState.ThrashLeft) counterPullYaw = -8f * tensionPull;
                    else if (_fishingRod.CurrentFightState == FishFightState.ThrashRight) counterPullYaw = 8f * tensionPull;
                }

                reelEuler = new Vector3(
                    -movementConfig.reelingRodTiltDeg * tensionPull,
                    counterPullYaw,
                    Mathf.Sin(t * 0.5f) * 3.5f * tension);
            }

            if (_rodAttachedToHandBone)
            {
                // Rod sits directly inside the right hand's WeaponSocket_R: keep grip locked in palm, only add subtle bend/vibe!
                fishingRodPivot.localPosition = _rodInitLocalPos + new Vector3(0f, equipDropY * 0.4f, 0f) + reelOffset * 0.35f;
                fishingRodPivot.localRotation = _rodInitLocalRot * Quaternion.Euler(
                    chargePitch * 0.45f + throwPitch * 0.55f + reelEuler.x,
                    reelEuler.y,
                    reelEuler.z);
            }
            else
            {
                fishingRodPivot.localPosition = rodBaseLocalPos + new Vector3(0f, equipDropY, 0f) + chargeOffset + throwOffset + reelOffset;
                fishingRodPivot.localRotation = Quaternion.Euler(
                    rodBaseLocalEuler.x + chargePitch + throwPitch + reelEuler.x,
                    rodBaseLocalEuler.y + reelEuler.y,
                    rodBaseLocalEuler.z + reelEuler.z);
            }
        }

        private void CacheFpArmBones()
        {
            if (armsPivot == null) return;
            Transform[] all = armsPivot.GetComponentsInChildren<Transform>(includeInactive: true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name.ToLowerInvariant();
                if (_leftArmBone == null && (n.Contains("arm_l") || n.Contains("upperarm_l") || n.Contains("forearm_l") || n == "l_arm"))
                {
                    _leftArmBone = all[i];
                    _leftArmBindRot = all[i].localRotation;
                    _leftArmBindPos = all[i].localPosition;
                }
                else if (_rightArmBone == null && (n.Contains("arm_r") || n.Contains("upperarm_r") || n.Contains("forearm_r") || n == "r_arm"))
                {
                    _rightArmBone = all[i];
                    _rightArmBindRot = all[i].localRotation;
                    _rightArmBindPos = all[i].localPosition;
                }
                else if (_leftHandBone == null && (n.Contains("hand_l") || n.Contains("wrist_l")))
                {
                    _leftHandBone = all[i];
                    _leftHandBindRot = all[i].localRotation;
                }
                else if (_rightHandBone == null && (n.Contains("hand_r") || n.Contains("wrist_r")))
                {
                    _rightHandBone = all[i];
                    _rightHandBindRot = all[i].localRotation;
                }
            }
        }

        private void AnimateIndividualArmBones(
            float dt,
            float moveNorm,
            bool grounded,
            float castCharge,
            float throwCharge,
            FishingPhase phase,
            bool isReeling,
            float tension)
        {
            float walkSin = grounded && moveNorm > 0.05f ? Mathf.Sin(_walkBobTimer) * Mathf.Clamp01(moveNorm) : 0f;
            float idleWave = Mathf.Sin(_breathTimer * 1.2f);
            float reelCrank = isReeling ? Mathf.Sin(Time.time * 16f) : 0f;
            float biteShake = phase == FishingPhase.BiteWindow ? Mathf.Sin(Time.time * 30f) * 6f : 0f;

            if (_leftArmBone != null)
            {
                float lPitch = idleWave * 2.5f + walkSin * 11f - _carryBlend * 18f - throwCharge * 16f + _throwItemImpulse * 26f + (isReeling ? -10f : 0f);
                float lYaw = _carryBlend * 14f;
                float lRoll = walkSin * 4f + _carryBlend * 10f;
                _leftArmBone.localRotation = _leftArmBindRot * Quaternion.Euler(lPitch, lYaw, lRoll);
            }

            if (_rightArmBone != null)
            {
                float rPitch = -idleWave * 2.5f - walkSin * 11f - castCharge * 22f + _castThrowImpulse * 34f
                             - _carryBlend * 18f - throwCharge * 16f + _throwItemImpulse * 26f
                             + (isReeling ? (-12f * tension + reelCrank * 9f) : 0f) + biteShake;
                float rYaw = -_carryBlend * 14f + (isReeling ? Mathf.Cos(Time.time * 16f) * 5f : 0f);
                float rRoll = -walkSin * 4f - _carryBlend * 10f + (isReeling ? reelCrank * 6f : 0f);
                _rightArmBone.localRotation = _rightArmBindRot * Quaternion.Euler(rPitch, rYaw, rRoll);
            }

            if (_leftHandBone != null)
            {
                _leftHandBone.localRotation = _leftHandBindRot * Quaternion.Euler(idleWave * 3f + _carryBlend * 15f, 0f, 0f);
            }

            if (_rightHandBone != null)
            {
                _rightHandBone.localRotation = _rightHandBindRot * Quaternion.Euler(
                    -idleWave * 2.5f + (isReeling ? reelCrank * 12f : 0f) + _castThrowImpulse * 18f,
                    0f,
                    isReeling ? Mathf.Cos(Time.time * 16f) * 8f : 0f);
            }
        }

        private void ApplyViewModelLayer()
        {
            if (viewModelRoot != null)
            {
                ZaoLayerNames.SetLayerRecursively(viewModelRoot.gameObject, ZaoLayerNames.ViewModelLayer);
            }
        }
    }
}

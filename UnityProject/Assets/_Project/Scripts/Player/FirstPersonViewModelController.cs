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
        private float _rodEquipBlend = 1f;
        private float _flashlightEquipBlend;
        private float _carryBlend;
        private float _trophyHoldBlend;
        private bool _isLocalOwner;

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
            float castCharge = _fishingRod != null ? _fishingRod.CastChargeNormalized : 0f;
            Vector3 carryPos = Vector3.Lerp(Vector3.zero, carryArmsOffset, _carryBlend);
            carryPos += new Vector3(0f, 0.14f * _trophyHoldBlend, 0.12f * _trophyHoldBlend);
            Quaternion carryRot = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(carryArmsEuler), _carryBlend);

            Vector3 castArmOffset = new Vector3(0f, castCharge * 0.06f, -castCharge * 0.08f) + new Vector3(0f, -_castThrowImpulse * 0.03f, _castThrowImpulse * 0.08f);
            Quaternion castArmRot = Quaternion.Euler(-castCharge * 14f - _castThrowImpulse * 18f, 0f, 0f);

            armsPivot.localPosition = _armsBaseLocalPos + _currentSwayPos + breathOffset + walkBobOffset + carryPos + castArmOffset;
            armsPivot.localRotation = _armsBaseLocalRot * carryRot * castArmRot * Quaternion.Euler(0f, 0f, _currentStrafeTilt);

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

        private void ApplyViewModelLayer()
        {
            if (viewModelRoot != null)
            {
                ZaoLayerNames.SetLayerRecursively(viewModelRoot.gameObject, ZaoLayerNames.ViewModelLayer);
            }
        }
    }
}

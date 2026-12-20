using UnityEngine;

namespace ZaoLastCatch.Core.Configs
{
    /// <summary>
    /// Centralized tuning parameters for First-Person movement, stamina, camera feel,
    /// crouching, interaction range, and object carrying/throwing.
    /// Zero magic numbers in player scripts.
    /// </summary>
    [CreateAssetMenu(fileName = "PlayerMovementConfig", menuName = "ZAO/Configs/Player Movement Config")]
    public class PlayerMovementConfigSO : ScriptableObject
    {
        [Header("Locomotion Speeds (m/s)")]
        [Min(0.5f)] public float walkSpeed = 4.6f;
        [Min(1.0f)] public float sprintSpeed = 7.0f;
        [Min(0.5f)] public float crouchSpeed = 2.4f;

        [Header("Acceleration & Air Control")]
        [Min(1f)] public float groundAcceleration = 34f;
        [Min(1f)] public float groundDeceleration = 30f;
        [Range(0f, 1f)] public float airControl = 0.35f;

        [Header("Jump, Gravity & Forgiveness")]
        [Min(0.2f)] public float jumpHeight = 1.25f;
        public float gravity = -24f;
        public float groundedStickForce = -2.5f;
        [Min(0f)] public float coyoteTime = 0.14f;
        [Min(0f)] public float jumpBufferTime = 0.14f;

        [Header("CharacterController Geometry")]
        [Min(0.05f)] public float stepOffset = 0.4f;
        [Range(15f, 75f)] public float slopeLimit = 45f;
        [Min(1.2f)] public float standingHeight = 1.8f;
        [Min(0.6f)] public float crouchHeight = 1.1f;
        [Min(0.15f)] public float controllerRadius = 0.35f;
        [Min(0.01f)] public float skinWidth = 0.04f;
        [Min(1f)] public float crouchTransitionSpeed = 12f;
        [Min(0.01f)] public float ceilingCheckMargin = 0.08f;

        [Header("Stamina")]
        [Min(10f)] public float maxStamina = 100f;
        [Min(0f)] public float sprintStaminaCost = 18f;
        [Min(1f)] public float carrySprintStaminaMultiplier = 1.5f;
        [Min(0f)] public float jumpStaminaCost = 14f;
        [Min(0f)] public float staminaRegen = 24f;
        [Min(0f)] public float staminaRegenDelay = 1.1f;
        [Min(0f)] public float exhaustedLockDuration = 2.2f;
        [Min(0.1f)] public float minSprintStaminaThreshold = 0.5f;

        [Header("Look Input")]
        [Min(0.01f)] public float defaultMouseSensitivity = 0.14f;
        [Min(10f)] public float defaultGamepadSensitivity = 145f;
        [Range(0.01f, 0.5f)] public float gamepadDeadzone = 0.15f;
        [Range(-89f, 0f)] public float minPitch = -85f;
        [Range(0f, 89f)] public float maxPitch = 85f;

        [Header("Camera FOV, Headbob & Landing Recoil")]
        [Range(60f, 110f)] public float baseFov = 80f;
        [Range(50f, 90f)] public float minFov = 60f;
        [Range(90f, 120f)] public float maxFov = 110f;
        [Range(0f, 20f)] public float sprintFovBoost = 8f;
        [Min(1f)] public float fovLerpSpeed = 9f;
        [Min(0.01f)] public float nearClipPlane = 0.05f;
        public float standingCameraY = 1.62f;
        public float crouchCameraY = 0.96f;
        [Min(0f)] public float headbobFreq = 9.5f;
        [Min(0f)] public float headbobAmp = 0.042f;
        [Min(0f)] public float headbobHorizontalAmp = 0.022f;
        [Min(0.1f)] public float sprintHeadbobFreqMultiplier = 1.35f;
        [Min(0.1f)] public float crouchHeadbobFreqMultiplier = 0.65f;
        [Min(1f)] public float cameraPosSmoothSpeed = 14f;
        [Min(0f)] public float landRecoilDip = 0.16f;
        [Min(0.5f)] public float landRecoilMinFallSpeed = 3.5f;
        [Min(2f)] public float landRecoilMaxFallSpeed = 16f;
        [Min(1f)] public float landRecoilRecoverySpeed = 11f;

        [Header("Interaction & Carrying")]
        [Min(0.5f)] public float interactDistance = 3.0f;
        public Vector3 carryLocalOffset = new Vector3(0f, -0.15f, 1.25f);
        [Min(0.1f)] public float maxThrowChargeSeconds = 0.85f;
        [Min(0.05f)] public float tapDropMaxSeconds = 0.18f;
        [Min(0.5f)] public float minThrowImpulse = 3.5f;
        [Min(1f)] public float maxThrowImpulse = 13.5f;
        [Range(0f, 0.8f)] public float throwUpwardBias = 0.28f;
        [Min(1f)] public float localCarryFollowSpeed = 20f;
        [Min(0.5f)] public float localCarryMaxDistance = 2.6f;

        [Header("First-Person ViewModel Sway & Feel")]
        public float swayAmount = 0.018f;
        public float maxSwayOffset = 0.055f;
        public float swaySmoothSpeed = 10f;
        public float strafeTiltDegrees = 2.8f;
        public float idleBreathFreq = 1.6f;
        public float idleBreathAmp = 0.008f;
        public float viewModelBobAmp = 0.022f;
        public float castChargePullBackZ = 0.22f;
        public float castChargePitchUpDeg = 34f;
        public float castThrowKickPitchDeg = -48f;
        public float castThrowDecaySpeed = 9f;
        public float reelingRodTiltDeg = 26f;
        public float reelingTensionShakeAmp = 0.014f;
        public float reelingTensionShakeFreq = 38f;
        public float slotSwitchSpeed = 11f;
    }
}

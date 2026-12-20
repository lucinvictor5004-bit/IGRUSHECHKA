using UnityEngine;

namespace ZaoLastCatch.Core
{
    /// <summary>
    /// Centralized physics, motor, drag, load, and capsize configuration for the «Казанка-М» boat.
    /// Zero magic numbers in BoatBuoyancyController or BoatHelmController.
    /// </summary>
    [CreateAssetMenu(fileName = "BoatConfig", menuName = "ZAO/Configs/Boat Config")]
    public class BoatConfigSO : ScriptableObject
    {
        [Header("Hull & Buoyancy Stiffness")]
        [Min(50f)] public float hullMassKg = 220f;
        public Vector3 centerOfMassOffset = new Vector3(0f, -0.55f, 0f);
        [Min(100f)] public float buoyancyForcePerPoint = 1180f;
        [Min(0.2f)] public float maxSubmersionDepth = 1.25f;

        [Header("Hydrodynamic Water Drag")]
        [Min(0.1f)] public float waterLinearDrag = 1.35f;
        [Min(0.1f)] public float waterAngularDrag = 2.6f;

        [Header("Motor Thrust & Rudder Torque")]
        [Min(100f)] public float motorForwardForce = 1950f;
        [Min(100f)] public float motorReverseForce = 980f;
        [Min(1f)] public float motorMaxSpeed = 9.0f;
        [Min(50f)] public float rudderTorque = 540f;
        [Min(1f)] public float stallImpactSpeed = 5.2f;
        [Range(1, 6)] public int starterPullsRequired = 3;

        [Header("Manual Oar Rowing")]
        [Min(20f)] public float oarForwardImpulse = 265f;
        [Min(20f)] public float oarYawTorqueImpulse = 135f;
        [Min(0.15f)] public float oarStrokeCooldown = 0.55f;

        [Header("Passenger & Fish Cargo Load")]
        [Min(30f)] public float estimatedPlayerMassKg = 75f;
        [Range(1, 6)] public int maxComfortablePassengers = 4;
        [Min(50f)] public float baseMaxCargoKg = 260f;
        [Min(100f)] public float upgradedMaxCargoKg = 440f;
        [Min(0.2f)] public float deckWeightTorqueMultiplier = 1.12f;

        [Header("Capsize & Recovery")]
        [Range(30f, 85f)] public float baseCapsizeRollDegrees = 55f;
        [Range(40f, 89f)] public float upgradedCapsizeRollDegrees = 72f;
        [Min(0.15f)] public float capsizeHoldSeconds = 0.55f;
        [Min(1f)] public float capsizeEjectImpulse = 5.5f;
        [Min(0.5f)] public float rightingRequiredSeconds = 2.6f;
        [Min(1.5f)] public float rightingMaxDistance = 4.5f;
        public string capsizeRecoveryPrompt = "[E] Перевернуть лодку «Казанка-М»";
    }
}

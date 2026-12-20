using UnityEngine;

namespace ZaoLastCatch.Core.Configs
{
    /// <summary>
    /// Centralized tuning parameters for first-person casting, bite timing,
    /// reeling tension mini-game, line catenary rendering, and audio/juice feedback.
    /// Zero magic numbers in fishing scripts.
    /// </summary>
    [CreateAssetMenu(fileName = "FishingConfig", menuName = "ZAO/Configs/Fishing Config")]
    public class FishingConfigSO : ScriptableObject
    {
        [Header("Cast Charging & Trajectory")]
        [Min(0.05f)] public float minCastCharge = 0.15f;
        [Min(0.2f)] public float maxCastCharge = 1.4f;
        [Min(1f)] public float minCastSpeed = 8.5f;
        [Min(2f)] public float maxCastSpeed = 22.5f;
        [Range(5f, 65f)] public float castUpAngle = 28f;
        [Range(8, 32)] public int castPreviewPointCount = 16;
        [Min(0.02f)] public float castPreviewTimeStep = 0.11f;

        [Header("Bite & Hook Window")]
        [Min(1f)] public float minBiteWait = 4.0f;
        [Min(2f)] public float maxBiteWait = 12.0f;
        [Tooltip("Quick-bite wait range (seconds) during the first minute of a session/test for instant gratification.")]
        public Vector2 firstMinuteQuickBiteWait = new Vector2(3.0f, 6.0f);
        [Min(0f)] public float firstMinuteWindowSeconds = 60f;
        [Min(0.2f)] public float nibbleLeadSeconds = 1.2f;
        [Min(0.4f)] public float hookWindow = 1.4f;

        [Header("Reeling & Tension Mini-Game")]
        [Min(0.5f)] public float baseReelSpeed = 2.6f;
        [Range(0.1f, 1f)] public float thrashReelEfficiency = 0.35f;
        [Min(0.05f)] public float tensionRiseRate = 0.38f;
        [Min(0.02f)] public float tiredTensionRiseRate = 0.12f;
        [Min(0.05f)] public float tensionDecayRate = 0.30f;
        [Min(0f)] public float thrashIdleTensionRise = 0.06f;
        [Range(0.05f, 0.6f)] public float initialHookTension = 0.25f;
        [Min(1f)] public float maxTensionCap = 1.25f;
        [Range(0.8f, 1.1f)] public float snapThreshold = 1.0f;
        [Min(0.1f)] public float snapGraceSeconds = 0.85f;
        [Range(0.01f, 0.2f)] public float slackThreshold = 0.05f;
        [Min(0.5f)] public float slackEscapeSeconds = 2.5f;
        [Min(0.5f)] public float catchDistance = 1.6f;
        [Min(5f)] public float maxFishDistance = 35f;

        [Header("Fight States, Counter-Pull & Yank")]
        [Min(0.2f)] public float rodYankDistance = 1.5f;
        [Range(0.05f, 0.6f)] public float rodYankTensionSpike = 0.24f;
        [Min(0.2f)] public float rodYankCooldown = 0.75f;
        [Range(0.2f, 1f)] public float counterPullTensionMultiplier = 0.65f;
        [Min(1f)] public float counterPullStaminaDrain = 15f;
        [Min(1f)] public float normalStaminaDrain = 7.5f;
        [Min(0.1f)] public float heavyFishSoloDragSpeed = 1.8f;
        public Vector2 tiredDurationRange = new Vector2(2.0f, 3.0f);
        public Vector2 thrashDurationRange = new Vector2(1.5f, 3.0f);
        [Min(0.01f)] public float inputSendIntervalSeconds = 0.05f;

        [Header("Fishing Line Visuals")]
        [Range(6, 24)] public int linePointCount = 12;
        [Min(0.05f)] public float lineSagAmount = 1.15f;
        [Min(0.01f)] public float lineTautSagAmount = 0.04f;
        [Min(0.002f)] public float lineStartWidth = 0.012f;
        [Min(0.002f)] public float lineEndWidth = 0.008f;

        [Header("Feedback, Audio & Catch Launch")]
        [Min(0.04f)] public float reelTickIntervalMin = 0.09f;
        [Min(0.08f)] public float reelTickIntervalMax = 0.24f;
        [Range(0.4f, 0.95f)] public float creakTensionThreshold = 0.75f;
        [Min(0.15f)] public float creakSfxCooldown = 0.65f;
        [Range(0f, 0.4f)] public float highTensionShakeIntensity = 0.08f;
        [Min(1f)] public float catchLaunchSpeed = 6.2f;
        [Range(0.1f, 1.2f)] public float catchLaunchUpBias = 0.65f;
        [Min(0.5f)] public float snapRagdollDuration = 1.5f;
        [Min(1f)] public float snapRagdollImpulse = 6.0f;
    }
}

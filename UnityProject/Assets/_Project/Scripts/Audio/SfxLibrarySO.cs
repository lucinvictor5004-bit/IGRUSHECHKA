using UnityEngine;

namespace ZaoLastCatch.Audio
{
    public enum SfxId
    {
        RodCastWhoosh = 0,
        WaterSplashSmall = 1,
        WaterSplashHeavy = 2,
        BiteAlert = 3,
        ReelTick = 4,
        LineTensionCreak = 5,
        LineSnap = 6,
        CatchFanfare = 7,
        RagdollBonk = 8,
        EelShock = 9,
        BoatCreak = 10,
        BoatMotorLoop = 11,
        ScaleWeighDing = 12,
        ShiftSiren = 13,
        UiClick = 14,
        DefibZap = 15
    }

    public enum AmbienceId
    {
        SwampDay = 0,
        SwampNight = 1
    }

    /// <summary>
    /// ScriptableObject catalog holding all 18 audio clips for ZAO Last Catch
    /// with zero-allocation lookup helpers and sensible default mix values.
    /// </summary>
    [CreateAssetMenu(fileName = "SfxLibrary", menuName = "ZAO Last Catch/Audio/SFX Library")]
    public class SfxLibrarySO : ScriptableObject
    {
        [Header("Fishing & Water SFX")]
        [SerializeField] private AudioClip rodCastWhoosh;
        [SerializeField] private AudioClip waterSplashSmall;
        [SerializeField] private AudioClip waterSplashHeavy;
        [SerializeField] private AudioClip biteAlert;
        [SerializeField] private AudioClip reelTick;
        [SerializeField] private AudioClip lineTensionCreak;
        [SerializeField] private AudioClip lineSnap;
        [SerializeField] private AudioClip catchFanfare;

        [Header("Physics, Threats & Boat SFX")]
        [SerializeField] private AudioClip ragdollBonk;
        [SerializeField] private AudioClip eelShock;
        [SerializeField] private AudioClip boatCreak;
        [SerializeField] private AudioClip boatMotorLoop;

        [Header("Economy, Shift & UI SFX")]
        [SerializeField] private AudioClip scaleWeighDing;
        [SerializeField] private AudioClip shiftSiren;
        [SerializeField] private AudioClip uiClick;
        [SerializeField] private AudioClip defibZap;

        [Header("Ambience Loops (12s Seamless)")]
        [SerializeField] private AudioClip swampDayLoop;
        [SerializeField] private AudioClip swampNightLoop;

        public AudioClip RodCastWhoosh => rodCastWhoosh;
        public AudioClip WaterSplashSmall => waterSplashSmall;
        public AudioClip WaterSplashHeavy => waterSplashHeavy;
        public AudioClip BiteAlert => biteAlert;
        public AudioClip ReelTick => reelTick;
        public AudioClip LineTensionCreak => lineTensionCreak;
        public AudioClip LineSnap => lineSnap;
        public AudioClip CatchFanfare => catchFanfare;
        public AudioClip RagdollBonk => ragdollBonk;
        public AudioClip EelShock => eelShock;
        public AudioClip BoatCreak => boatCreak;
        public AudioClip BoatMotorLoop => boatMotorLoop;
        public AudioClip ScaleWeighDing => scaleWeighDing;
        public AudioClip ShiftSiren => shiftSiren;
        public AudioClip UiClick => uiClick;
        public AudioClip DefibZap => defibZap;
        public AudioClip SwampDayLoop => swampDayLoop;
        public AudioClip SwampNightLoop => swampNightLoop;

        /// <summary>
        /// Returns the AudioClip mapped to the given SfxId without allocations.
        /// </summary>
        public AudioClip GetSfxClip(SfxId id)
        {
            switch (id)
            {
                case SfxId.RodCastWhoosh: return rodCastWhoosh;
                case SfxId.WaterSplashSmall: return waterSplashSmall;
                case SfxId.WaterSplashHeavy: return waterSplashHeavy;
                case SfxId.BiteAlert: return biteAlert;
                case SfxId.ReelTick: return reelTick;
                case SfxId.LineTensionCreak: return lineTensionCreak;
                case SfxId.LineSnap: return lineSnap;
                case SfxId.CatchFanfare: return catchFanfare;
                case SfxId.RagdollBonk: return ragdollBonk;
                case SfxId.EelShock: return eelShock;
                case SfxId.BoatCreak: return boatCreak;
                case SfxId.BoatMotorLoop: return boatMotorLoop;
                case SfxId.ScaleWeighDing: return scaleWeighDing;
                case SfxId.ShiftSiren: return shiftSiren;
                case SfxId.UiClick: return uiClick;
                case SfxId.DefibZap: return defibZap;
                default: return null;
            }
        }

        /// <summary>
        /// Returns the ambience loop AudioClip mapped to the given AmbienceId.
        /// </summary>
        public AudioClip GetAmbienceClip(AmbienceId id)
        {
            switch (id)
            {
                case AmbienceId.SwampDay: return swampDayLoop;
                case AmbienceId.SwampNight: return swampNightLoop;
                default: return null;
            }
        }

        /// <summary>
        /// Recommended default relative volume per SFX so the mix feels balanced out of the box.
        /// </summary>
        public float GetDefaultVolume(SfxId id)
        {
            switch (id)
            {
                case SfxId.ReelTick: return 0.55f;
                case SfxId.UiClick: return 0.65f;
                case SfxId.BoatMotorLoop: return 0.60f;
                case SfxId.BoatCreak: return 0.70f;
                case SfxId.LineTensionCreak: return 0.75f;
                case SfxId.CatchFanfare: return 0.85f;
                case SfxId.ShiftSiren: return 0.85f;
                default: return 0.90f;
            }
        }

        /// <summary>
        /// Recommended default pitch randomization range (+/-) to prevent ear fatigue.
        /// </summary>
        public float GetDefaultPitchVariance(SfxId id)
        {
            switch (id)
            {
                case SfxId.ReelTick: return 0.12f;
                case SfxId.WaterSplashSmall: return 0.10f;
                case SfxId.WaterSplashHeavy: return 0.08f;
                case SfxId.RodCastWhoosh: return 0.08f;
                case SfxId.RagdollBonk: return 0.10f;
                case SfxId.BoatCreak: return 0.09f;
                case SfxId.EelShock: return 0.07f;
                case SfxId.UiClick: return 0.04f;
                case SfxId.CatchFanfare: return 0.015f;
                case SfxId.ShiftSiren: return 0.02f;
                case SfxId.BoatMotorLoop: return 0.0f;
                default: return 0.05f;
            }
        }
    }
}

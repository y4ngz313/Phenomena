namespace Y4NGZAnklager
{
    /// <summary>An Animator state of the Anklager's controller, or <see cref="Locomotion"/> for the movement clips.</summary>
    internal enum AnklagerClip : byte
    {
        /// <summary>No fixed clip: each machine picks idle, float or float_fast from how fast the Anklager moves.</summary>
        Locomotion,
        Idle,
        Observe,
        Stare,
        Float,
        FloatFast,
        Charge,
        ChargeHold,
        Release,
        Recover,
    }

    /// <summary>A sound in the bundle.</summary>
    internal enum AnklagerSound : byte
    {
        Blast,
        Bless,
        Charge,
        Death,
        DroneAngry,
        DroneCalm,
        DroneFurious,
        DroneSuspicious,
        FlashRing,
        GuiltTension,
        Heartbeat,
        JudgementToll,
        Notice,
        Rebuke,
        Recover,
        TeleportIn,
        TeleportOut,
        Whisper1,
        Whisper2,
        Whisper3,
        Witness,
    }

    /// <summary>The names the bundle uses for clips and sounds.</summary>
    internal static class AnklagerAssetNames
    {
        private static readonly string[] ClipStates =
        {
            null, "idle", "observe", "stare", "float", "float_fast", "charge", "charge_hold", "release", "recover",
        };

        private static readonly string[] SoundNames =
        {
            "blast", "bless", "charge", "death", "drone_angry", "drone_calm", "drone_furious", "drone_suspicious",
            "flash_ring", "guilt_tension", "heartbeat", "judgement_toll", "notice", "rebuke", "recover",
            "teleport_in", "teleport_out", "whisper_1", "whisper_2", "whisper_3", "witness",
        };

        internal static int ClipCount => ClipStates.Length;

        internal static int SoundCount => SoundNames.Length;

        /// <summary>The Animator state and clip name; null for <see cref="AnklagerClip.Locomotion"/> and for a value that is not a clip.</summary>
        internal static string StateName(AnklagerClip clip)
        {
            return (int)clip < ClipStates.Length ? ClipStates[(int)clip] : null;
        }

        /// <summary>The audio file's base name; null for a value that is not a sound.</summary>
        internal static string SoundName(AnklagerSound sound)
        {
            return (int)sound < SoundNames.Length ? SoundNames[(int)sound] : null;
        }
    }
}

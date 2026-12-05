namespace Y4NGZAnklager
{
    /// <summary>
    /// The world whispers of the Anklager's target: from Suspicious on, one of three whispers at a volume that
    /// grows with the stage, then a wait that shrinks with it: 18, 12, 7 or 5 s plus up to 60 % more.
    /// </summary>
    internal static class AnklagerWatcherWhispers
    {
        private static readonly float[] StageGap =
        {
            0f,
            AnklagerWatcherTuning.WhisperGapSuspicious,
            AnklagerWatcherTuning.WhisperGapAngry,
            AnklagerWatcherTuning.WhisperGapFurious,
            AnklagerWatcherTuning.WhisperGapFinalJudgement,
        };

        /// <summary>A whisper is due: the stage is Suspicious or higher and the time has come.</summary>
        internal static bool Due(AnklagerStage stage, float now, float next) => Whispers(stage) && now >= next;

        /// <summary>Suspicious or higher; Peaceful never whispers.</summary>
        internal static bool Whispers(AnklagerStage stage) => stage >= AnklagerStage.Suspicious;

        /// <summary>The least wait after a whisper at the stage: 18, 12, 7, 5 s from Suspicious to Final Judgement; 0 for Peaceful.</summary>
        internal static float Gap(AnklagerStage stage)
        {
            return (int)stage < StageGap.Length ? StageGap[(int)stage] : StageGap[StageGap.Length - 1];
        }

        /// <summary>The wait after a whisper at the stage: its gap plus a random share of the gap up to 0.6.</summary>
        internal static float Wait(AnklagerStage stage, IAnklagerWatcherDice dice)
        {
            float gap = Gap(stage);
            return gap + dice.Range(0f, AnklagerWatcherTuning.WhisperGapSpreadShare * gap);
        }

        /// <summary>0.3 + 0.12 per stage above Peaceful: 0.42, 0.54, 0.66, 0.78; 0 for Peaceful.</summary>
        internal static float Volume(AnklagerStage stage)
        {
            if (!Whispers(stage))
                return 0f;

            int level = (int)stage > (int)AnklagerStage.FinalJudgement ? (int)AnklagerStage.FinalJudgement : (int)stage;
            return AnklagerWatcherTuning.WhisperVolumeBase + AnklagerWatcherTuning.WhisperVolumePerLevel * level;
        }

        /// <summary>0.86 to 1.04.</summary>
        internal static float Pitch(IAnklagerWatcherDice dice) => dice.Range(AnklagerWatcherTuning.WhisperPitchMin, AnklagerWatcherTuning.WhisperPitchMax);

        /// <summary>One of the three whispers, each as likely.</summary>
        internal static AnklagerSound Pick(IAnklagerWatcherDice dice)
        {
            int index = (int)(dice.Next() * 3f);
            return (AnklagerSound)((int)AnklagerSound.Whisper1 + (index > 2 ? 2 : index));
        }
    }
}

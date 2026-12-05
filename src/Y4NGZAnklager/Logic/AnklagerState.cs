namespace Y4NGZAnklager
{
    /// <summary>What the Anklager is doing. The host's brain picks it; every machine reads it from the snapshot.</summary>
    internal enum AnklagerState : byte
    {
        /// <summary>Nobody near: it rests or wanders.</summary>
        Dormant,
        /// <summary>It watches the crew and the creatures around it without accusing anyone.</summary>
        Observing,
        /// <summary>It approaches and watches the accused.</summary>
        Suspicious,
        /// <summary>It follows the accused and freezes when looked at.</summary>
        Stalking,
        /// <summary>It turns to a crime it perceived and stares.</summary>
        Witnessing,
        /// <summary>It moves between an aggressor and its victim and rebukes the aggressor.</summary>
        Protecting,
        /// <summary>It hunts the accused and fires the quick blast.</summary>
        Enraged,
        /// <summary>Final Judgement: it closes in, tolls and freezes the accused.</summary>
        Judging,
        /// <summary>Charge, hold and release of a blast.</summary>
        Attacking,
        /// <summary>The pause after a blast.</summary>
        Recovering,
    }

    /// <summary>How guilty an actor is in one ledger; the thresholds are config.</summary>
    internal enum AnklagerStage : byte
    {
        Peaceful,
        Suspicious,
        Angry,
        Furious,
        FinalJudgement,
    }

    /// <summary>How the eye and head track; the snapshot carries it.</summary>
    internal enum AnklagerEyeMode : byte
    {
        /// <summary>Slow glances; follows the look-at actor.</summary>
        Calm,
        /// <summary>Turning toward the accused.</summary>
        Suspicious,
        /// <summary>A fixed stare at the accused.</summary>
        Stare,
        /// <summary>Fast, jittering tracking of the accused.</summary>
        Furious,
        /// <summary>Locked on the accused while a blast charges.</summary>
        Charging,
    }

    /// <summary>Which of the four drone loops plays; every machine derives it from the state.</summary>
    internal enum AnklagerMood : byte
    {
        Calm,
        Suspicious,
        Angry,
        Furious,
    }

    internal static class AnklagerStates
    {
        internal const int Count = 10;

        /// <summary>The eye mode a state starts in; a behaviour may change it while it runs.</summary>
        internal static AnklagerEyeMode DefaultEyeMode(AnklagerState state)
        {
            switch (state)
            {
                case AnklagerState.Suspicious:
                case AnklagerState.Witnessing:
                    return AnklagerEyeMode.Suspicious;
                case AnklagerState.Stalking:
                case AnklagerState.Protecting:
                    return AnklagerEyeMode.Stare;
                case AnklagerState.Enraged:
                case AnklagerState.Judging:
                    return AnklagerEyeMode.Furious;
                case AnklagerState.Attacking:
                    return AnklagerEyeMode.Charging;
                default:
                    return AnklagerEyeMode.Calm;
            }
        }

        /// <summary>The mood of a state, the same on every machine and for a late joiner.</summary>
        internal static AnklagerMood Mood(AnklagerState state)
        {
            switch (state)
            {
                case AnklagerState.Suspicious:
                case AnklagerState.Recovering:
                    return AnklagerMood.Suspicious;
                case AnklagerState.Stalking:
                case AnklagerState.Witnessing:
                case AnklagerState.Protecting:
                    return AnklagerMood.Angry;
                case AnklagerState.Enraged:
                case AnklagerState.Judging:
                case AnklagerState.Attacking:
                    return AnklagerMood.Furious;
                default:
                    return AnklagerMood.Calm;
            }
        }

        /// <summary>
        /// True for the states that last as long as the brain keeps choosing them: the calm ones and the ones that
        /// follow the accused's stage. The others run once and end by themselves.
        /// </summary>
        internal static bool LastsWhileChosen(AnklagerState state)
        {
            switch (state)
            {
                case AnklagerState.Dormant:
                case AnklagerState.Observing:
                case AnklagerState.Suspicious:
                case AnklagerState.Stalking:
                case AnklagerState.Enraged:
                    return true;
                default:
                    return false;
            }
        }
    }
}

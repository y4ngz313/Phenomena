namespace Y4NGZAnklager
{
    /// <summary>What one guilty player's machine is told about that player's guilt.</summary>
    internal readonly struct AnklagerGuiltState
    {
        /// <summary>0 to 1: how strong the guilt effects are.</summary>
        internal readonly float Intensity;
        /// <summary>The player's stage in the ledger of everything that happened.</summary>
        internal readonly AnklagerStage Stage;
        /// <summary>The highest stage any Anklager perceives for the player.</summary>
        internal readonly AnklagerStage KnownStage;
        /// <summary>0 to 1: how far a judgement against the player has come.</summary>
        internal readonly float Judgement;
        internal readonly bool Paralysed;

        internal AnklagerGuiltState(float intensity, AnklagerStage stage, AnklagerStage knownStage, float judgement, bool paralysed)
        {
            Intensity = intensity;
            Stage = stage;
            KnownStage = knownStage;
            Judgement = judgement;
            Paralysed = paralysed;
        }
    }

    /// <summary>A burst of light every machine draws at a point.</summary>
    internal enum AnklagerBurst : byte
    {
        TeleportOut,
        TeleportIn,
        Blast,
        Rebuke,
        /// <summary>Something the Anklager judged dissolves.</summary>
        Death,
    }

    /// <summary>Where a teleport puts the Anklager, relative to the actor it is about.</summary>
    internal enum AnklagerTeleportMode : byte
    {
        /// <summary>Behind the actor's back.</summary>
        Behind,
        /// <summary>Out of the actor's sight.</summary>
        Concealed,
        /// <summary>Between an aggressor and its victim, in plain view.</summary>
        Protect,
        /// <summary>In the open, with a clear line to the actor.</summary>
        Judgement,
    }

    /// <summary>How much the Anklager likes a player.</summary>
    internal enum AnklagerFavorTier : byte
    {
        Neutral,
        Liked,
        Cherished,
    }

    /// <summary>How an Anklager came to know of a crime.</summary>
    internal enum AnklagerPerception : byte
    {
        /// <summary>Not perceived: the value in <c>CrimeCommitted</c>.</summary>
        None,
        /// <summary>It saw the offender or the scene itself.</summary>
        Seen,
        /// <summary>It heard the crime and saw the culprit near the scene soon after.</summary>
        HeardAndConfirmed,
        /// <summary>It sensed a crime it could neither see nor hear.</summary>
        Sensed,
    }

    internal enum AnklagerCrimeKind : byte
    {
        Injury,
        SeriousInjury,
        Murder,
    }
}

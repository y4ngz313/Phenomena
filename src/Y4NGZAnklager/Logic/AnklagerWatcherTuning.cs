namespace Y4NGZAnklager
{
    /// <summary>
    /// The watcher's fixed numbers: the original's, its lengths converted at <see cref="AnklagerUnits.MetresPerUnit"/>.
    /// The ones a player can change are config entries of <c>AnklagerConfig.Watcher.cs</c>. A speed here is a share
    /// of one of the three config speeds, which take <c>SpeedFactor</c> when used.
    /// </summary>
    internal static class AnklagerWatcherTuning
    {
        private const float M = AnklagerUnits.MetresPerUnit;

        // Cadence.
        internal const float PerceiveSeconds = 0.3f;
        internal const float TargetSeconds = 0.5f;
        /// <summary>
        /// One pass of the original's behaviour loop, the unit its per-pass chances are given in: the engine's
        /// NextBot update of 0.1 s.
        /// </summary>
        internal const float PassSeconds = 0.1f;

        // Target choice.
        internal const float TargetHoldSeconds = 8f;
        internal const float ChallengerFactor = 1.35f;
        internal const float ChallengerMargin = 5f;
        /// <summary>After a forgiveness that kept some guilt, it leaves the actor alone this long.</summary>
        internal const float RespiteSeconds = 45f;

        // Sight.
        internal const float SightConeDegrees = 150f;
        /// <summary>Closer than this it senses an actor in any direction.</summary>
        internal const float SightNearRange = 380f * M;
        /// <summary>The furthest sight test is this share of the larger of the detection and witness ranges.</summary>
        internal const float SightRangeShare = 1.25f;
        /// <summary>The wider cone of a glance.</summary>
        internal const float GlanceConeDegrees = 200f;
        /// <summary>The target looks at the eye: the dot of its aim with the line to the eye is above this.</summary>
        internal const float WatchedDot = 0.93f;
        /// <summary>A sight line goes on this far beyond a player or creature it passed.</summary>
        internal const float LineSkin = 0.01f;
        /// <summary>A sight line that has passed this many colliders of players and creatures reads as blocked; it bounds the walk.</summary>
        internal const int LineMaxCharacters = 32;

        // Glow.
        internal const float GlowRisePerSecond = 1.4f;
        internal const float GlowFallPerSecond = 0.6f;

        // The agent.
        internal const float Acceleration = 520f * M;
        internal const float TurnDegreesPerSecond = 160f;

        // Dormant.
        internal const float DormantWaitMin = 3f;
        internal const float DormantWaitMax = 6f;
        internal const float WanderChance = 0.35f;
        internal const float WanderSeconds = 8f;
        internal const float WanderTolerance = 50f * M;
        internal const float WanderMin = 200f * M;
        internal const float WanderMax = 900f * M;
        internal const float WanderSpeedShare = 0.7f;

        // Observing.
        internal const float ObserveSliceSeconds = 6f;
        internal const float ObserveFar = 1300f * M;
        internal const float ObserveFarUnseen = 800f * M;
        internal const float ObserveFollow = 900f * M;
        internal const float ObserveFollowTolerance = 120f * M;
        internal const float ObserveNear = 420f * M;
        internal const float ObserveBack = 650f * M;
        internal const float ObserveBackTolerance = 60f * M;
        internal const float ObserveBackSpeedShare = 0.8f;
        internal const float ObservePauseChance = 0.006f;
        internal const float ObservePauseMin = 2f;
        internal const float ObservePauseMax = 5f;
        /// <summary>While it holds, the observe clip plays when sin(time × this) is above <see cref="ObserveClipThreshold"/>.</summary>
        internal const float ObserveClipFrequency = 0.25f;
        internal const float ObserveClipThreshold = 0.35f;

        // Whom it observes, and its glances.
        internal const float ObservePlayerMin = 40f;
        internal const float ObservePlayerMax = 90f;
        internal const float ObserveCreatureMin = 15f;
        internal const float ObserveCreatureMax = 35f;
        /// <summary>A creature that has attacked someone counts at this share of its distance.</summary>
        internal const float FightingDistanceShare = 0.5f;
        internal const float SurveySeconds = 6f;
        internal const float SurveyGlanceInterval = 0.9f;
        internal const float SurveyGlanceSeconds = 0.8f;
        internal const float GlanceIntervalMin = 3f;
        internal const float GlanceIntervalMax = 6f;
        internal const float GlanceChance = 0.45f;
        internal const float GlanceMin = 1.2f;
        internal const float GlanceMax = 2.5f;
        internal const float GlanceRange = 1800f * M;

        // Suspicious.
        internal const float SuspiciousSliceSeconds = 6f;
        internal const float SuspiciousStillMin = 1.5f;
        internal const float SuspiciousStillMax = 3f;
        internal const float SuspiciousFar = 1000f * M;
        internal const float SuspiciousFarUnseen = 500f * M;
        internal const float SuspiciousFollow = 750f * M;
        internal const float SuspiciousFollowTolerance = 100f * M;
        internal const float SuspiciousApproachSpeedShare = 0.8f;
        internal const float SuspiciousNear = 480f * M;
        internal const float SuspiciousBack = 650f * M;
        internal const float SuspiciousBackTolerance = 60f * M;
        internal const float SuspiciousPauseChance = 0.01f;
        internal const float SuspiciousPauseMin = 1.5f;
        internal const float SuspiciousPauseMax = 3.5f;

        // The heard-scene investigation.
        /// <summary>A crime this share of the witness distance away is heard.</summary>
        internal const float HeardRangeShare = 0.6f;
        /// <summary>A heard scene older than this is not investigated.</summary>
        internal const float InvestigateWithinSeconds = 30f;
        internal const float InvestigateSeconds = 12f;
        internal const float InvestigateTolerance = 120f * M;
        internal const float InvestigateLookSeconds = 3f;
        internal const float InvestigateGlow = 0.08f;

        // Looking around.
        internal const float LookAroundTurnChance = 0.02f;
        internal const float LookAroundTurnDegrees = 120f;

        // Stalking.
        internal const float StalkSliceSeconds = 5f;
        internal const float StalkWatchedRange = 900f * M;
        internal const float StalkFar = 650f * M;
        internal const float StalkFarTolerance = 300f * M;
        internal const float StalkNear = 300f * M;
        internal const float StalkNearTolerance = 260f * M;
        internal const float StalkNearSpeedShare = 0.6f;
        internal const float StalkFirstPauseMin = 4f;
        internal const float StalkFirstPauseMax = 7f;
        internal const float StalkPauseMin = 1.2f;
        internal const float StalkPauseMax = 2.5f;
        internal const float StalkNextPauseMin = 5f;
        internal const float StalkNextPauseMax = 8f;
        internal const float StalkSearchSeconds = 2.5f;
        internal const float StalkLostTeleportSeconds = 25f;

        /// <summary>A lost subject's last known position is reached this close.</summary>
        internal const float LostTolerance = 80f * M;
        /// <summary>
        /// This port's addition: the wait before a teleport toward an unseen subject doubles for each teleport since
        /// it was last seen, at most this many times.
        /// </summary>
        internal const int BlindWaitDoublings = 16;

        // Enraged.
        internal const float EnragedSliceSeconds = 5f;
        internal const float EnragedTeleportRange = 1500f * M;
        internal const float EnragedLostTeleportSeconds = 4f;
        internal const float EnragedSeenTolerance = 220f * M;
        internal const float EnragedSearchSeconds = 1f;

        // Navigation failure.
        internal const float StuckSeconds = 2.5f;
        internal const float NudgeRadius = 400f * M;

        // Teleport.
        internal const float TeleportFirstSeconds = 4f;
        internal const float TeleportFloorSeconds = 6f;
        /// <summary>An urgent teleport may come this share of the base cooldown early.</summary>
        internal const float TeleportUrgentShare = 0.5f;
        /// <summary>
        /// This port's addition: after a search that found no landing, no teleport is tried for this long, so a
        /// failed search is not repeated every frame.
        /// </summary>
        internal const float TeleportRetrySeconds = 1f;
        internal const float TeleportOutSeconds = 0.45f;
        internal const float TeleportInSeconds = 0.1f;
        internal const float TeleportSettleSeconds = 0.3f;
        internal const int TeleportCandidates = 40;
        internal const int TeleportEvaluated = 28;
        internal const float TeleportMaxRise = 260f * M;
        /// <summary>Without a mode's own preference the best distance is this share of min plus max.</summary>
        internal const float TeleportWantShare = 0.45f;
        internal const float TeleportMinSpan = 50f * M;
        internal const float BehindWant = 450f * M;
        internal const float ProtectMin = 60f * M;
        internal const float ProtectMax = 320f * M;
        internal const float ProtectWant = 160f * M;
        internal const float JudgementMin = 350f * M;
        internal const float JudgementSpan = 100f * M;
        /// <summary>A judgement spot lies within this share of the blast range.</summary>
        internal const float JudgementReachShare = 0.7f;
        /// <summary>No player or creature may stand this close to a spot.</summary>
        internal const float CharacterClearance = 56f * M;
        /// <summary>The height, as a share of the body, the target must see for a spot to count as seen: 64 of 95.7 units.</summary>
        internal const float SeenHeightShare = 64f / 95.7f;
        /// <summary>A NavMesh passage narrower than this is a corridor.</summary>
        internal const float CorridorWidth = 110f * M;
        internal const float CorridorAspect = 2.5f;

        // Whispers: the world sounds of a guilty target, timed by its stage (Suspicious to Final Judgement).
        /// <summary>The first whisper may come this long after the spawn.</summary>
        internal const float WhisperFirstSeconds = 8f;
        internal const float WhisperGapSuspicious = 18f;
        internal const float WhisperGapAngry = 12f;
        internal const float WhisperGapFurious = 7f;
        internal const float WhisperGapFinalJudgement = 5f;
        /// <summary>A whisper's gap grows by a random share of itself up to this.</summary>
        internal const float WhisperGapSpreadShare = 0.6f;
        /// <summary>The volume of a whisper is this plus <see cref="WhisperVolumePerLevel"/> per stage above Peaceful.</summary>
        internal const float WhisperVolumeBase = 0.3f;
        internal const float WhisperVolumePerLevel = 0.12f;
        internal const float WhisperPitchMin = 0.86f;
        internal const float WhisperPitchMax = 1.04f;

        // Gait: the original picks its movement clip from its horizontal speed.
        internal const float FloatFastAbove = 160f * M;
        internal const float FloatFastRateSpeed = 250f * M;
        internal const float FloatFastRateMin = 0.7f;
        internal const float FloatFastRateMax = 1.6f;
        internal const float FloatAbove = 15f * M;
        internal const float FloatRateSpeed = 80f * M;
        internal const float FloatRateMin = 0.6f;
        internal const float FloatRateMax = 1.5f;
        /// <summary>Time constant of the measured speed, so one uneven frame does not switch the clip.</summary>
        internal const float GaitSmoothingSeconds = 0.15f;
        /// <summary>A frame that moved faster than this was a teleport, not movement.</summary>
        internal const float GaitTeleportSpeed = 30f;
    }
}

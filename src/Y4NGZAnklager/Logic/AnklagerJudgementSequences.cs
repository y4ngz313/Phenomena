using System;

namespace Y4NGZAnklager
{
    internal enum AnklagerWitnessPhase : byte
    {
        /// <summary>Standing, it turns to the offender.</summary>
        Turn,
        Stare,
        /// <summary>A killing only: it walks toward the offender.</summary>
        Approach,
        Finished,
    }

    [Flags]
    internal enum AnklagerWitnessEvents : byte
    {
        None = 0,
        StareBegins = 1,
        ApproachBegins = 2,
        Finished = 4,
    }

    /// <summary>
    /// The reaction to a crime the Anklager saw: it turns to the offender until it faces it within 8 degrees or
    /// 3 s pass, stares, and after a killing walks toward the offender for 1.5 s. A light notice turns faster
    /// and stares shorter.
    /// </summary>
    internal sealed class AnklagerWitnessSequence
    {
        internal const float TurnMaxSeconds = 3f;
        internal const float FacingDegrees = 8f;
        internal const float GraveTurnDegreesPerSecond = 55f;
        internal const float LightTurnDegreesPerSecond = 70f;
        internal const float GraveStareSeconds = 2f;
        internal const float LightStareSeconds = 1.5f;
        internal const float ApproachSeconds = 1.5f;
        /// <summary>The approach stops this close to the offender (200 of the original's units).</summary>
        internal const float ApproachToleranceMetres = 3.81f;
        internal const float GuiltSpikeSeconds = 3f;

        private const float LightGuiltSpike = 0.25f;
        private const float GraveGuiltSpike = 0.35f;
        private const float GraveGuiltSpikePerStage = 0.12f;
        private const float LightGlowFloor = 0.06f;
        private const float GraveGlowFloor = 0.3f;

        private float _seconds;

        /// <summary>Starts over; <paramref name="grave"/> is a killing, false the light notice of an injury.</summary>
        internal void Begin(bool grave)
        {
            Grave = grave;
            Enter(AnklagerWitnessPhase.Turn);
        }

        internal bool Grave { get; private set; }

        internal AnklagerWitnessPhase Phase { get; private set; }

        internal float TurnDegreesPerSecond => Grave ? GraveTurnDegreesPerSecond : LightTurnDegreesPerSecond;

        internal float StareSeconds => Grave ? GraveStareSeconds : LightStareSeconds;

        /// <summary>0 to 1 through the stare; the glow rises with it.</summary>
        internal float StareProgress => Phase == AnklagerWitnessPhase.Stare ? Math.Min(1f, _seconds / StareSeconds) : Phase > AnklagerWitnessPhase.Stare ? 1f : 0f;

        /// <summary>How strongly the offender feels it, from the stage this Anklager gives the offender.</summary>
        internal float GuiltSpike(AnklagerStage offenderStage)
        {
            return Grave ? GraveGuiltSpike + GraveGuiltSpikePerStage * (int)offenderStage : LightGuiltSpike;
        }

        /// <summary>The glow the stare rises to: the stage's own glow, at least 0.3 after a killing or 0.06 otherwise.</summary>
        internal float StareGlow(AnklagerStage offenderStage)
        {
            return Math.Max(AnklagerJudgementRules.StageGlow(offenderStage), Grave ? GraveGlowFloor : LightGlowFloor);
        }

        /// <param name="facingErrorDegrees">The angle between where the Anklager faces and the offender, this frame.</param>
        internal AnklagerWitnessEvents Advance(float dt, float facingErrorDegrees)
        {
            _seconds += Math.Max(0f, dt);
            switch (Phase)
            {
                case AnklagerWitnessPhase.Turn:
                    if (facingErrorDegrees >= FacingDegrees && _seconds < TurnMaxSeconds)
                        return AnklagerWitnessEvents.None;

                    Enter(AnklagerWitnessPhase.Stare);
                    return AnklagerWitnessEvents.StareBegins;
                case AnklagerWitnessPhase.Stare:
                    if (_seconds < StareSeconds)
                        return AnklagerWitnessEvents.None;

                    if (!Grave)
                    {
                        Enter(AnklagerWitnessPhase.Finished);
                        return AnklagerWitnessEvents.Finished;
                    }

                    Enter(AnklagerWitnessPhase.Approach);
                    return AnklagerWitnessEvents.ApproachBegins;
                case AnklagerWitnessPhase.Approach:
                    if (_seconds < ApproachSeconds)
                        return AnklagerWitnessEvents.None;

                    Enter(AnklagerWitnessPhase.Finished);
                    return AnklagerWitnessEvents.Finished;
                default:
                    return AnklagerWitnessEvents.None;
            }
        }

        private void Enter(AnklagerWitnessPhase phase)
        {
            Phase = phase;
            _seconds = 0f;
        }
    }

    internal enum AnklagerProtectPhase : byte
    {
        /// <summary>Standing, it faces the aggressor.</summary>
        Face,
        /// <summary>It hurries toward the aggressor.</summary>
        Pursue,
        /// <summary>After the rebuke it stares the aggressor down.</summary>
        Stare,
        Finished,
    }

    [Flags]
    internal enum AnklagerProtectEvents : byte
    {
        None = 0,
        /// <summary>The aggressor is too far: teleport between it and its victim.</summary>
        WantsTeleport = 1,
        PursueBegins = 2,
        Rebuke = 4,
        Finished = 8,
    }

    /// <summary>
    /// Stepping between an aggressor and its victim: face the aggressor for 0.6 s, teleport when it is further
    /// than 17.1 m, pursue for at most 4 s until it is within 8 m and in sight, then rebuke it when it is within
    /// 13.3 m and stare for 1.2 s.
    /// </summary>
    internal sealed class AnklagerProtectSequence
    {
        internal const float FaceSeconds = 0.6f;
        /// <summary>900 of the original's units.</summary>
        internal const float TeleportBeyondMetres = 17.145f;
        internal const float PursueSeconds = 4f;
        /// <summary>The pursuit ends this close, when the aggressor is in sight (420 units).</summary>
        internal const float CloseMetres = 8.001f;
        /// <summary>The pursuit's path tolerance (300 units).</summary>
        internal const float PursueToleranceMetres = 5.715f;
        /// <summary>The rebuke reaches this far (700 units).</summary>
        internal const float RebukeReachMetres = 13.335f;
        internal const float StareSeconds = 1.2f;
        /// <summary>The glow it shows while protecting, unless the aggressor's stage glows brighter.</summary>
        internal const float GlowFloor = 0.45f;
        /// <summary>The cooldown of protecting against the same aggressor, from the moment the reaction is queued.</summary>
        internal const float CooldownSeconds = 15f;

        private float _seconds;

        internal AnklagerProtectPhase Phase { get; private set; }

        internal void Begin() => Enter(AnklagerProtectPhase.Face);

        /// <param name="distanceMetres">From the Anklager to the aggressor, this frame.</param>
        /// <param name="seen">The Anklager sees the aggressor this frame.</param>
        internal AnklagerProtectEvents Advance(float dt, float distanceMetres, bool seen)
        {
            _seconds += Math.Max(0f, dt);
            switch (Phase)
            {
                case AnklagerProtectPhase.Face:
                    if (_seconds < FaceSeconds)
                        return AnklagerProtectEvents.None;

                    Enter(AnklagerProtectPhase.Pursue);
                    return distanceMetres > TeleportBeyondMetres
                        ? AnklagerProtectEvents.PursueBegins | AnklagerProtectEvents.WantsTeleport
                        : AnklagerProtectEvents.PursueBegins;
                case AnklagerProtectPhase.Pursue:
                    if (_seconds < PursueSeconds && !(distanceMetres <= CloseMetres && seen))
                        return AnklagerProtectEvents.None;

                    if (distanceMetres > RebukeReachMetres)
                    {
                        Enter(AnklagerProtectPhase.Finished);
                        return AnklagerProtectEvents.Finished;
                    }

                    Enter(AnklagerProtectPhase.Stare);
                    return AnklagerProtectEvents.Rebuke;
                case AnklagerProtectPhase.Stare:
                    if (_seconds < StareSeconds)
                        return AnklagerProtectEvents.None;

                    Enter(AnklagerProtectPhase.Finished);
                    return AnklagerProtectEvents.Finished;
                default:
                    return AnklagerProtectEvents.None;
            }
        }

        private void Enter(AnklagerProtectPhase phase)
        {
            Phase = phase;
            _seconds = 0f;
        }
    }

    internal enum AnklagerJudgePhase : byte
    {
        /// <summary>It hunts the accused until it is close and at least partly exposed.</summary>
        Hunt,
        /// <summary>It stops, tolls, freezes the accused and stares before the charge.</summary>
        Prelude,
        /// <summary>The prelude ended; the charge follows.</summary>
        Finished,
        /// <summary>The hunt ends without the prelude: the accused hid too well, or left the ship it was watched in. The brain chooses again.</summary>
        GaveUp,
    }

    [Flags]
    internal enum AnklagerJudgeEvents : byte
    {
        None = 0,
        /// <summary>Teleport into the open near the accused; the request is urgent.</summary>
        WantsTeleport = 1,
        PreludeBegins = 2,
        Finished = 4,
        GaveUp = 8,
        /// <summary>
        /// The accused in the ship stands on the other side of the facility's walls: the watcher's one crossing to
        /// that side, the concealed teleport its own behaviours ask for, instead of a judgement teleport.
        /// </summary>
        WantsCrossing = 16,
    }

    /// <summary>
    /// Final Judgement before the charge: hunt until the accused is within 0.8 of the blast's range and at least
    /// partly exposed, giving up after 12 s and asking for a teleport while it is too far or after 3 s; then the
    /// 1.4 s prelude, whose first second holds the accused still. While the accused is in the ship the hunt asks
    /// for no judgement teleport: across the facility's walls it asks for the crossing, and on the accused's side
    /// for nothing. When the accused leaves the ship the hunt ends, so the brain chooses again and a fresh hunt
    /// starts.
    /// </summary>
    internal sealed class AnklagerJudgeSequence
    {
        internal const float ReachShare = 0.8f;
        internal const float GiveUpSeconds = 12f;
        internal const float TeleportAfterSeconds = 3f;
        /// <summary>The hunt's path tolerance (200 units).</summary>
        internal const float HuntToleranceMetres = 3.81f;
        internal const float PreludeSeconds = 1.4f;
        internal const float FreezeSeconds = 1f;
        internal const float GuiltSpike = 0.95f;
        internal const float GuiltSpikeSeconds = 2.5f;
        internal const float Flash = 0.2f;
        internal const float TollPitch = 0.92f;

        private const float PreludeGlowFrom = 0.55f;
        private const float PreludeGlowRise = 0.25f;
        private const float PreludeJudgementShare = 0.15f;

        private float _seconds;
        /// <summary>The hunt last saw the accused in the ship.</summary>
        private bool _watchingShip;

        internal AnklagerJudgePhase Phase { get; private set; }

        internal void Begin() => Enter(AnklagerJudgePhase.Hunt);

        internal float PreludeProgress => Phase == AnklagerJudgePhase.Prelude ? Math.Min(1f, _seconds / PreludeSeconds) : Phase == AnklagerJudgePhase.Finished ? 1f : 0f;

        /// <summary>The accused is held still: the first second of the prelude.</summary>
        internal bool Frozen => Phase == AnklagerJudgePhase.Prelude && _seconds < FreezeSeconds;

        internal float PreludeGlow => PreludeGlowFrom + PreludeGlowRise * PreludeProgress;

        /// <summary>The judgement progress the accused sees during the prelude: up to 0.15.</summary>
        internal float PreludeJudgement => PreludeJudgementShare * PreludeProgress;

        /// <param name="distanceMetres">From the Anklager to the accused, this frame.</param>
        /// <param name="exposure">The accused's exposure to the head, this frame; read only while hunting.</param>
        /// <param name="blastRangeMetres"><c>[Judgement] BlastRange</c>.</param>
        /// <param name="accusedInShip">The accused stands in the ship, this frame.</param>
        /// <param name="acrossWalls">The Anklager stands on the other side of the facility's walls from the accused, this frame; read only while the accused is in the ship.</param>
        internal AnklagerJudgeEvents Advance(float dt, float distanceMetres, float exposure, float blastRangeMetres, bool accusedInShip = false,
            bool acrossWalls = false)
        {
            _seconds += Math.Max(0f, dt);
            switch (Phase)
            {
                case AnklagerJudgePhase.Hunt:
                    float reach = blastRangeMetres * ReachShare;
                    if (distanceMetres < reach && exposure > 0f)
                    {
                        Enter(AnklagerJudgePhase.Prelude);
                        return AnklagerJudgeEvents.PreludeBegins;
                    }

                    if (_seconds > GiveUpSeconds || (_watchingShip && !accusedInShip))
                    {
                        Enter(AnklagerJudgePhase.GaveUp);
                        return AnklagerJudgeEvents.GaveUp;
                    }

                    _watchingShip = accusedInShip;
                    if (accusedInShip)
                        return acrossWalls ? AnklagerJudgeEvents.WantsCrossing : AnklagerJudgeEvents.None;

                    return distanceMetres > reach || _seconds > TeleportAfterSeconds ? AnklagerJudgeEvents.WantsTeleport : AnklagerJudgeEvents.None;
                case AnklagerJudgePhase.Prelude:
                    if (_seconds < PreludeSeconds)
                        return AnklagerJudgeEvents.None;

                    Enter(AnklagerJudgePhase.Finished);
                    return AnklagerJudgeEvents.Finished;
                default:
                    return AnklagerJudgeEvents.None;
            }
        }

        /// <summary>Whether the hunt needs to read the accused's exposure this frame: only while hunting within reach.</summary>
        internal bool NeedsExposure(float distanceMetres, float blastRangeMetres)
        {
            return Phase == AnklagerJudgePhase.Hunt && distanceMetres < blastRangeMetres * ReachShare;
        }

        private void Enter(AnklagerJudgePhase phase)
        {
            Phase = phase;
            _seconds = 0f;
            _watchingShip = false;
        }
    }
}

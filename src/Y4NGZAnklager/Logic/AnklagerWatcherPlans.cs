namespace Y4NGZAnklager
{
    /// <summary>Where a step sends the Anklager.</summary>
    internal enum AnklagerWatcherGoal : byte
    {
        /// <summary>Stand still.</summary>
        Hold,
        /// <summary>The point <see cref="AnklagerWatcherStep.Separation"/> from the subject on the Anklager's side of it.</summary>
        FollowSpot,
        /// <summary>The subject itself.</summary>
        Subject,
        /// <summary>Where the subject was last seen.</summary>
        LastKnown,
        /// <summary>Where the subject stood when the latest teleport toward it began; there is one only while it has not been seen since.</summary>
        Lead,
        /// <summary>The plan's own point: the heard scene or the wander point.</summary>
        Point,
    }

    /// <summary>Which config speed a step moves at, before its share and <c>SpeedFactor</c>.</summary>
    internal enum AnklagerWatcherPace : byte
    {
        Peaceful,
        Stalking,
        Enraged,
    }

    internal enum AnklagerWatcherFacing : byte
    {
        /// <summary>Wherever the movement turns it.</summary>
        Ahead,
        /// <summary>Turns to the subject. A move with it stands, turned to the subject, once within its tolerance of its goal.</summary>
        Subject,
        /// <summary>Turns to its own look direction, which <see cref="AnklagerWatcherStep.TurnBy"/> moves.</summary>
        LookAround,
        /// <summary>
        /// Stays turned to the subject while it moves too: it glides backwards, or sideways where the path bends.
        /// Holding, it turns to the subject as with <see cref="Subject"/>.
        /// </summary>
        SubjectWhileMoving,
    }

    /// <summary>Something a step asks of the host besides moving.</summary>
    internal enum AnklagerWatcherAct : byte
    {
        None,
        /// <summary>Rebuke the subject.</summary>
        Rebuke,
        /// <summary>Teleport near the subject in <see cref="AnklagerWatcherStep.TeleportMode"/>.</summary>
        Teleport,
        /// <summary>Pick a wander point; the next steps walk to it.</summary>
        Wander,
    }

    /// <summary>What one plan decides for one host frame.</summary>
    internal struct AnklagerWatcherStep
    {
        internal AnklagerWatcherGoal Goal;
        /// <summary>For <see cref="AnklagerWatcherGoal.FollowSpot"/>: how far from the subject to stand, in metres.</summary>
        internal float Separation;
        /// <summary>The goal counts as reached this close, in metres.</summary>
        internal float Tolerance;
        internal AnklagerWatcherPace Pace;
        /// <summary>The share of the pace's speed.</summary>
        internal float SpeedShare;
        internal AnklagerWatcherFacing Facing;
        /// <summary>For <see cref="AnklagerWatcherFacing.LookAround"/>: degrees to add to the look direction now.</summary>
        internal float TurnBy;
        /// <summary>A fixed clip while it holds, or <see cref="AnklagerClip.Locomotion"/>.</summary>
        internal AnklagerClip Clip;
        internal AnklagerWatcherAct Act;
        internal AnklagerTeleportMode TeleportMode;
        /// <summary>The plan's slice ran out: the host starts it again, as the original restarts its behaviour.</summary>
        internal bool EndSlice;
        /// <summary>The plan is over: the behaviour ends.</summary>
        internal bool Finished;

        internal static AnklagerWatcherStep Hold(AnklagerWatcherFacing facing, AnklagerClip clip = AnklagerClip.Locomotion)
        {
            return new AnklagerWatcherStep { Goal = AnklagerWatcherGoal.Hold, Facing = facing, Clip = clip };
        }

        internal static AnklagerWatcherStep Move(AnklagerWatcherGoal goal, float tolerance, AnklagerWatcherPace pace, float speedShare, float separation = 0f)
        {
            return new AnklagerWatcherStep
            {
                Goal = goal,
                Separation = separation,
                Tolerance = tolerance,
                Pace = pace,
                SpeedShare = speedShare,
                Facing = AnklagerWatcherFacing.Ahead,
                Clip = AnklagerClip.Locomotion,
            };
        }

        internal static AnklagerWatcherStep LookAround(IAnklagerWatcherDice dice, float dt, AnklagerClip clip)
        {
            AnklagerWatcherStep step = Hold(AnklagerWatcherFacing.LookAround, clip);
            if (dice.Chance(AnklagerWatcherTuning.LookAroundTurnChance, dt))
                step.TurnBy = dice.Range(-AnklagerWatcherTuning.LookAroundTurnDegrees, AnklagerWatcherTuning.LookAroundTurnDegrees);
            return step;
        }

        /// <summary>
        /// The subject is in the ship: it goes to the ship rule's point outside the ship, which the subject's goal
        /// turns into, and stands there facing the subject.
        /// </summary>
        internal static AnklagerWatcherStep WatchShip(AnklagerWatcherPace pace)
        {
            AnklagerWatcherStep step = Move(AnklagerWatcherGoal.Subject, AnklagerWatcherTuning.LostTolerance, pace, 1f);
            step.Facing = AnklagerWatcherFacing.Subject;
            return step;
        }

        /// <summary>Backs away from the subject to <paramref name="separation"/> off at the calm pace, staying turned to it.</summary>
        internal static AnklagerWatcherStep BackAway(float tolerance, float speedShare, float separation)
        {
            AnklagerWatcherStep step = Move(AnklagerWatcherGoal.FollowSpot, tolerance, AnklagerWatcherPace.Peaceful, speedShare, separation);
            step.Facing = AnklagerWatcherFacing.SubjectWhileMoving;
            return step;
        }
    }

    /// <summary>What the host measured for a plan this frame. Distances are in metres, times in seconds.</summary>
    internal struct AnklagerWatcherView
    {
        /// <summary>The host's clock.</summary>
        internal float Time;
        /// <summary>From the Anklager to the subject.</summary>
        internal float Distance;
        /// <summary>The last perception saw the subject.</summary>
        internal bool Seeing;
        /// <summary>Since the subject was last seen; large when never.</summary>
        internal float LostSeconds;
        /// <summary>The subject looks at the Anklager's eye.</summary>
        internal bool Watched;
        /// <summary>From the Anklager to where the subject was last seen.</summary>
        internal float LastKnownDistance;
        /// <summary>Teleports toward the subject since it was last seen: each found nothing.</summary>
        internal int BlindTeleports;
        /// <summary>Since the latest of those teleports began; read only while there is one.</summary>
        internal float SinceTeleport;
        /// <summary>From the Anklager to where the subject stood when that teleport began; read only while there is one.</summary>
        internal float LeadDistance;
        /// <summary>The subject stands in the ship.</summary>
        internal bool SubjectInShip;
        /// <summary>From the Anklager to the plan's point.</summary>
        internal float PointDistance;
        /// <summary>No path leads to the plan's point.</summary>
        internal bool PointUnreachable;
        /// <summary>A teleport is allowed now.</summary>
        internal bool CanTeleport;

        /// <summary>
        /// Where an unseen subject is sought: where it stood when the latest teleport toward it began, after a
        /// teleport since it was last seen; else where it was last seen.
        /// </summary>
        internal AnklagerWatcherGoal SoughtGoal => BlindTeleports > 0 ? AnklagerWatcherGoal.Lead : AnklagerWatcherGoal.LastKnown;

        /// <summary>From the Anklager to <see cref="SoughtGoal"/>.</summary>
        internal float SoughtDistance => BlindTeleports > 0 ? LeadDistance : LastKnownDistance;

        /// <summary>A plan's teleport toward the unseen subject, due after <paramref name="lostSeconds"/>, may begin (<see cref="AnklagerWatcherMemory.BlindWaitOver"/>).</summary>
        internal bool BlindWaitOver(float lostSeconds) => AnklagerWatcherMemory.BlindWaitOver(BlindTeleports, SinceTeleport, lostSeconds);
    }

    /// <summary>Dormant: waits 3 to 6 s, then wanders for up to 8 s one time in three, and waits again.</summary>
    internal sealed class AnklagerWatcherDormantPlan
    {
        private float _waitLeft;
        private bool _wandering;
        private float _wanderLeft;

        internal void Begin(IAnklagerWatcherDice dice)
        {
            _waitLeft = dice.Range(AnklagerWatcherTuning.DormantWaitMin, AnklagerWatcherTuning.DormantWaitMax);
            _wandering = false;
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            if (_wandering)
            {
                _wanderLeft -= dt;
                if (!view.PointUnreachable && view.PointDistance > AnklagerWatcherTuning.WanderTolerance && _wanderLeft > 0f)
                {
                    return AnklagerWatcherStep.Move(AnklagerWatcherGoal.Point, AnklagerWatcherTuning.WanderTolerance,
                        AnklagerWatcherPace.Peaceful, AnklagerWatcherTuning.WanderSpeedShare);
                }

                Begin(dice);
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead);
            }

            _waitLeft -= dt;
            if (_waitLeft > 0f)
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead);

            if (dice.Next() >= AnklagerWatcherTuning.WanderChance)
            {
                Begin(dice);
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead);
            }

            _wandering = true;
            _wanderLeft = AnklagerWatcherTuning.WanderSeconds;
            AnklagerWatcherStep step = AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead);
            step.Act = AnklagerWatcherAct.Wander;
            return step;
        }
    }

    /// <summary>
    /// Observing, in 6 s slices: it closes in beyond 24.8 m (15.2 m when it cannot see the actor) to stand 17.1 m
    /// off, backs away inside 8 m to 12.4 m, staying turned to the actor, and otherwise stands facing the actor, now
    /// and then pausing 2 to 5 s.
    /// </summary>
    internal sealed class AnklagerWatcherObservePlan
    {
        private float _sliceTime;
        private float _pauseUntil;

        internal void Begin()
        {
            _sliceTime = 0f;
            _pauseUntil = 0f;
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            _sliceTime += dt;
            AnklagerWatcherStep step = Decide(view, dt, dice);
            step.EndSlice = _sliceTime >= AnklagerWatcherTuning.ObserveSliceSeconds;
            return step;
        }

        private AnklagerWatcherStep Decide(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            if (_sliceTime < _pauseUntil)
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject, AnklagerClip.Observe);

            float distance = view.Distance;
            if (distance > AnklagerWatcherTuning.ObserveFar || (distance > AnklagerWatcherTuning.ObserveFarUnseen && !view.Seeing))
            {
                return AnklagerWatcherStep.Move(AnklagerWatcherGoal.FollowSpot, AnklagerWatcherTuning.ObserveFollowTolerance,
                    AnklagerWatcherPace.Peaceful, 1f, AnklagerWatcherTuning.ObserveFollow);
            }

            if (distance < AnklagerWatcherTuning.ObserveNear)
            {
                return AnklagerWatcherStep.BackAway(AnklagerWatcherTuning.ObserveBackTolerance, AnklagerWatcherTuning.ObserveBackSpeedShare,
                    AnklagerWatcherTuning.ObserveBack);
            }

            if (dice.Chance(AnklagerWatcherTuning.ObservePauseChance, dt))
                _pauseUntil = _sliceTime + dice.Range(AnklagerWatcherTuning.ObservePauseMin, AnklagerWatcherTuning.ObservePauseMax);

            bool observeClip = System.Math.Sin(view.Time * AnklagerWatcherTuning.ObserveClipFrequency) > AnklagerWatcherTuning.ObserveClipThreshold;
            return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject, observeClip ? AnklagerClip.Observe : AnklagerClip.Locomotion);
        }
    }

    /// <summary>
    /// Suspicious of an accused, in 6 s slices that each begin with 1.5 to 3 s of standing still: beyond 19 m
    /// (9.5 m unseen) it follows to 14.3 m off, or to where it seeks them; inside 9.1 m it backs away to 12.4 m,
    /// staying turned to them; otherwise it stands facing them, now and then pausing 1.5 to 3.5 s.
    /// </summary>
    internal sealed class AnklagerWatcherSuspiciousPlan
    {
        private float _sliceTime;
        private float _stillUntil;

        internal void Begin(IAnklagerWatcherDice dice)
        {
            _sliceTime = 0f;
            _stillUntil = dice.Range(AnklagerWatcherTuning.SuspiciousStillMin, AnklagerWatcherTuning.SuspiciousStillMax);
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            _sliceTime += dt;
            AnklagerWatcherStep step = Decide(view, dt, dice);
            step.EndSlice = _sliceTime >= AnklagerWatcherTuning.SuspiciousSliceSeconds;
            return step;
        }

        private AnklagerWatcherStep Decide(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            if (_sliceTime < _stillUntil)
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject, AnklagerClip.Observe);

            float distance = view.Distance;
            if (distance > AnklagerWatcherTuning.SuspiciousFar || (!view.Seeing && distance > AnklagerWatcherTuning.SuspiciousFarUnseen))
            {
                return AnklagerWatcherStep.Move(view.Seeing ? AnklagerWatcherGoal.FollowSpot : view.SoughtGoal,
                    AnklagerWatcherTuning.SuspiciousFollowTolerance, AnklagerWatcherPace.Stalking,
                    AnklagerWatcherTuning.SuspiciousApproachSpeedShare, AnklagerWatcherTuning.SuspiciousFollow);
            }

            if (distance < AnklagerWatcherTuning.SuspiciousNear)
                return AnklagerWatcherStep.BackAway(AnklagerWatcherTuning.SuspiciousBackTolerance, 1f, AnklagerWatcherTuning.SuspiciousBack);

            if (dice.Chance(AnklagerWatcherTuning.SuspiciousPauseChance, dt))
                _stillUntil = _sliceTime + dice.Range(AnklagerWatcherTuning.SuspiciousPauseMin, AnklagerWatcherTuning.SuspiciousPauseMax);

            return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject);
        }
    }

    /// <summary>
    /// The heard-scene investigation: it goes to the scene for up to 12 s, until it is within 2.3 m or finds no
    /// path, then looks around for 3 s and is done.
    /// </summary>
    internal sealed class AnklagerWatcherInvestigatePlan
    {
        private float _elapsed;
        private float _lookLeft;
        private bool _looking;

        internal void Begin()
        {
            _elapsed = 0f;
            _looking = false;
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            if (!_looking)
            {
                _elapsed += dt;
                if (!view.PointUnreachable && view.PointDistance > AnklagerWatcherTuning.InvestigateTolerance
                    && _elapsed < AnklagerWatcherTuning.InvestigateSeconds)
                {
                    return AnklagerWatcherStep.Move(AnklagerWatcherGoal.Point, AnklagerWatcherTuning.InvestigateTolerance,
                        AnklagerWatcherPace.Stalking, 1f);
                }

                _looking = true;
                _lookLeft = AnklagerWatcherTuning.InvestigateLookSeconds;
            }

            _lookLeft -= dt;
            AnklagerWatcherStep step = AnklagerWatcherStep.LookAround(dice, dt, AnklagerClip.Observe);
            step.Finished = _lookLeft <= 0f;
            return step;
        }
    }

    /// <summary>
    /// Stalking an accused, in 5 s slices. Seen: it freezes in a stare while the accused looks at its eye within
    /// 17.1 m; beyond 12.4 m it follows to within 5.7 m and may pause 1.2 to 2.5 s; beyond 5.7 m it creeps to within
    /// 5 m at 0.6 of its speed; within 5.7 m it stops and rebukes. Unseen in the ship: it watches from outside the
    /// ship. Unseen elsewhere for 25 s it teleports out of sight, the next time only after that wait doubled per
    /// teleport that found nothing; otherwise it goes to where it seeks them and searches there for 2.5 s.
    /// </summary>
    internal sealed class AnklagerWatcherStalkPlan
    {
        private float _sliceTime;
        private float _pauseUntil;
        private float _nextPause;
        private float _searchLeft;
        private bool _searching;

        internal void Begin(IAnklagerWatcherDice dice)
        {
            _sliceTime = 0f;
            _pauseUntil = 0f;
            _nextPause = dice.Range(AnklagerWatcherTuning.StalkFirstPauseMin, AnklagerWatcherTuning.StalkFirstPauseMax);
            _searching = false;
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            _sliceTime += dt;
            if (_searching)
            {
                // The search runs its full length; it ends the slice.
                _searchLeft -= dt;
                AnklagerWatcherStep search = AnklagerWatcherStep.LookAround(dice, dt, AnklagerClip.Locomotion);
                search.EndSlice = _searchLeft <= 0f;
                return search;
            }

            AnklagerWatcherStep step = Decide(view, dice);
            step.EndSlice |= _sliceTime >= AnklagerWatcherTuning.StalkSliceSeconds;
            return step;
        }

        private AnklagerWatcherStep Decide(in AnklagerWatcherView view, IAnklagerWatcherDice dice)
        {
            float distance = view.Distance;
            if (view.Seeing)
            {
                if (_sliceTime < _pauseUntil || (view.Watched && distance < AnklagerWatcherTuning.StalkWatchedRange))
                    return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject, AnklagerClip.Stare);

                if (distance > AnklagerWatcherTuning.StalkFar)
                {
                    if (_sliceTime > _nextPause)
                    {
                        _pauseUntil = _sliceTime + dice.Range(AnklagerWatcherTuning.StalkPauseMin, AnklagerWatcherTuning.StalkPauseMax);
                        _nextPause = _sliceTime + dice.Range(AnklagerWatcherTuning.StalkNextPauseMin, AnklagerWatcherTuning.StalkNextPauseMax);
                    }

                    return AnklagerWatcherStep.Move(AnklagerWatcherGoal.Subject, AnklagerWatcherTuning.StalkFarTolerance, AnklagerWatcherPace.Stalking, 1f);
                }

                if (distance > AnklagerWatcherTuning.StalkNear)
                {
                    return AnklagerWatcherStep.Move(AnklagerWatcherGoal.Subject, AnklagerWatcherTuning.StalkNearTolerance,
                        AnklagerWatcherPace.Stalking, AnklagerWatcherTuning.StalkNearSpeedShare);
                }

                AnklagerWatcherStep rebuke = AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Subject);
                rebuke.Act = AnklagerWatcherAct.Rebuke;
                return rebuke;
            }

            if (view.SubjectInShip)
                return AnklagerWatcherStep.WatchShip(AnklagerWatcherPace.Stalking);

            if (view.LostSeconds > AnklagerWatcherTuning.StalkLostTeleportSeconds
                && view.BlindWaitOver(AnklagerWatcherTuning.StalkLostTeleportSeconds) && view.CanTeleport)
            {
                AnklagerWatcherStep teleport = AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead);
                teleport.Act = AnklagerWatcherAct.Teleport;
                teleport.TeleportMode = AnklagerTeleportMode.Concealed;
                teleport.EndSlice = true;
                return teleport;
            }

            if (view.SoughtDistance <= AnklagerWatcherTuning.LostTolerance)
            {
                _searching = true;
                _searchLeft = AnklagerWatcherTuning.StalkSearchSeconds;
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.LookAround);
            }

            return AnklagerWatcherStep.Move(view.SoughtGoal, AnklagerWatcherTuning.LostTolerance, AnklagerWatcherPace.Stalking, 1f);
        }
    }

    /// <summary>
    /// The pursuit of Enraged, in 5 s slices: it hunts the accused at full speed to within 4.2 m, or to where it
    /// seeks them and searches there for 1 s. Beyond 28.6 m, or unseen for 4 s, it teleports behind them (out of
    /// sight when it cannot see them); unseen, the next time only after that wait doubled per teleport that found
    /// nothing. An accused in the ship is watched from outside it, without a teleport. The blast is the host's
    /// question, asked before each step.
    /// </summary>
    internal sealed class AnklagerWatcherPursuePlan
    {
        private float _sliceTime;
        private float _searchLeft;

        internal void Begin()
        {
            _sliceTime = 0f;
            _searchLeft = 0f;
        }

        internal AnklagerWatcherStep Step(in AnklagerWatcherView view, float dt, IAnklagerWatcherDice dice)
        {
            _sliceTime += dt;
            AnklagerWatcherStep step;
            if (_searchLeft > 0f)
            {
                _searchLeft -= dt;
                step = AnklagerWatcherStep.LookAround(dice, dt, AnklagerClip.Locomotion);
            }
            else if (view.SubjectInShip)
            {
                step = AnklagerWatcherStep.WatchShip(AnklagerWatcherPace.Enraged);
            }
            else
            {
                step = Pursue(view);
                if (view.CanTeleport && TeleportDue(view))
                {
                    step.Act = AnklagerWatcherAct.Teleport;
                    step.TeleportMode = view.Seeing ? AnklagerTeleportMode.Behind : AnklagerTeleportMode.Concealed;
                }
            }

            step.EndSlice = _sliceTime >= AnklagerWatcherTuning.EnragedSliceSeconds;
            return step;
        }

        private static bool TeleportDue(in AnklagerWatcherView view)
        {
            if (view.Seeing)
                return view.Distance > AnklagerWatcherTuning.EnragedTeleportRange;

            return (view.Distance > AnklagerWatcherTuning.EnragedTeleportRange || view.LostSeconds > AnklagerWatcherTuning.EnragedLostTeleportSeconds)
                && view.BlindWaitOver(AnklagerWatcherTuning.EnragedLostTeleportSeconds);
        }

        private AnklagerWatcherStep Pursue(in AnklagerWatcherView view)
        {
            if (view.Seeing)
                return AnklagerWatcherStep.Move(AnklagerWatcherGoal.Subject, AnklagerWatcherTuning.EnragedSeenTolerance, AnklagerWatcherPace.Enraged, 1f);

            if (view.SoughtDistance <= AnklagerWatcherTuning.LostTolerance)
            {
                _searchLeft = AnklagerWatcherTuning.EnragedSearchSeconds;
                return AnklagerWatcherStep.Hold(AnklagerWatcherFacing.LookAround);
            }

            return AnklagerWatcherStep.Move(view.SoughtGoal, AnklagerWatcherTuning.LostTolerance, AnklagerWatcherPace.Enraged, 1f);
        }
    }

    /// <summary>Navigation failure: a move that has failed for <see cref="AnklagerWatcherTuning.StuckSeconds"/> calls for recovery.</summary>
    internal struct AnklagerWatcherStuck
    {
        private float _failing;

        /// <summary>True once, when the move has failed long enough; the count then starts again.</summary>
        internal bool Update(bool failing, float dt)
        {
            if (!failing)
            {
                _failing = 0f;
                return false;
            }

            _failing += dt;
            if (_failing <= AnklagerWatcherTuning.StuckSeconds)
                return false;

            _failing = 0f;
            return true;
        }
    }
}

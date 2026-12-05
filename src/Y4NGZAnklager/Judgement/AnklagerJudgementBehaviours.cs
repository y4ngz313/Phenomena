using System;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The reaction to a crime the Anklager saw: it turns to the offender, stares, and after a killing walks toward
    /// the offender. Host only.
    /// </summary>
    internal sealed class AnklagerJudgementWitnessing : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly AnklagerWitnessSequence _sequence = new AnklagerWitnessSequence();
        private AnklagerActor _offender;
        /// <summary>The offender's stage here when the stare began.</summary>
        private AnklagerStage _stage;

        internal AnklagerJudgementWitnessing(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _offender = decision.Subject;
            _stage = AnklagerStage.Peaceful;
            _sequence.Begin(decision.Grave);
            _anklager.HostStop();
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
        }

        public AnklagerStep Tick(float dt)
        {
            if (!AnklagerActors.TryGetPoints(_offender, out _, out _, out Vector3 feet))
                return AnklagerStep.Running;

            AnklagerWitnessPhase phase = _sequence.Phase;
            float error = phase == AnklagerWitnessPhase.Turn || phase == AnklagerWitnessPhase.Stare
                ? _anklager.JudgementTurnTowards(feet, phase == AnklagerWitnessPhase.Turn ? _sequence.TurnDegreesPerSecond : AnklagerAI.JudgementFaceDegreesPerSecond, dt)
                : 0f;
            AnklagerWitnessEvents events = _sequence.Advance(dt, error);
            if ((events & AnklagerWitnessEvents.StareBegins) != 0)
            {
                _anklager.HostPlayClip(AnklagerClip.Stare);
                _anklager.HostSetEyeMode(AnklagerEyeMode.Stare);
                _anklager.HostPlaySound(_sequence.Grave ? AnklagerSound.Witness : AnklagerSound.Notice, 1f, 1f);
                _stage = AnklagerSeams.Ledger.Stage(_anklager, _offender);
                if (_offender.IsPlayer)
                    AnklagerSeams.LocalEffects.HostSpikeGuilt(_offender, _sequence.GuiltSpike(_stage), AnklagerWitnessSequence.GuiltSpikeSeconds);
            }

            if ((events & AnklagerWitnessEvents.ApproachBegins) != 0)
                _anklager.HostPlayClip(AnklagerClip.Locomotion);

            switch (_sequence.Phase)
            {
                case AnklagerWitnessPhase.Stare:
                    _anklager.HostSetGlow(_sequence.StareGlow(_stage) * _sequence.StareProgress);
                    break;
                case AnklagerWitnessPhase.Approach:
                    _anklager.JudgementMoveTowards(feet, _anklager.JudgementSpeed(false), AnklagerWitnessSequence.ApproachToleranceMetres);
                    break;
            }

            return (events & AnklagerWitnessEvents.Finished) != 0 ? AnklagerStep.Done : AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason)
        {
            _anklager.HostStop();
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => _sequence.Phase == AnklagerWitnessPhase.Approach;
    }

    /// <summary>
    /// Stepping between an aggressor and its victim: it faces the aggressor, teleports or hurries closer, rebukes it
    /// and stares it down. Host only.
    /// </summary>
    internal sealed class AnklagerJudgementProtecting : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly AnklagerProtectSequence _sequence = new AnklagerProtectSequence();
        private AnklagerActor _aggressor;
        private AnklagerActor _victim;

        internal AnklagerJudgementProtecting(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _aggressor = decision.Subject;
            _victim = decision.Victim;
            _sequence.Begin();
            _anklager.HostStop();
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
            _anklager.HostRaiseGlow(Math.Max(AnklagerProtectSequence.GlowFloor, AnklagerJudgementRules.StageGlow(AnklagerSeams.Ledger.Stage(_anklager, _aggressor))));
        }

        public AnklagerStep Tick(float dt)
        {
            if (!AnklagerActors.TryGetPoints(_aggressor, out _, out _, out Vector3 feet))
                return AnklagerStep.Running;

            float distance = Vector3.Distance(_anklager.transform.position, feet);
            bool seen = _sequence.Phase == AnklagerProtectPhase.Pursue && AnklagerSeams.Watcher.CanSee(_anklager, _aggressor);
            AnklagerProtectEvents events = _sequence.Advance(dt, distance, seen);
            // No teleport toward an aggressor in the ship: the ship rule moves its goal, and the pursuit stops outside.
            if ((events & AnklagerProtectEvents.WantsTeleport) != 0 && AnklagerSeams.Watcher.OutsideShip(_anklager, feet) == feet
                && !AnklagerSeams.Watcher.TryTeleport(_anklager, AnklagerTeleportMode.Protect, _aggressor, _victim, true))
            {
                AnklagerSeams.Watcher.TryTeleport(_anklager, AnklagerTeleportMode.Behind, _aggressor, AnklagerActor.None, true);
            }

            if ((events & AnklagerProtectEvents.Rebuke) != 0)
            {
                // The stare runs whether or not the rebuke was off its cooldown.
                _anklager.HostStop();
                _anklager.HostJudgementTryRebuke(_aggressor);
                _anklager.HostPlayClip(AnklagerClip.Stare);
            }

            switch (_sequence.Phase)
            {
                case AnklagerProtectPhase.Face:
                case AnklagerProtectPhase.Stare:
                    _anklager.JudgementTurnTowards(feet, AnklagerAI.JudgementFaceDegreesPerSecond, dt);
                    break;
                case AnklagerProtectPhase.Pursue:
                    _anklager.JudgementMoveTowards(feet, _anklager.JudgementSpeed(true), AnklagerProtectSequence.PursueToleranceMetres);
                    break;
            }

            return (events & AnklagerProtectEvents.Finished) != 0 ? AnklagerStep.Done : AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason)
        {
            _anklager.HostStop();
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => false;
    }

    /// <summary>
    /// Final Judgement before the charge: it hunts the accused into reach and the open, tolls, holds the accused
    /// still and stares, then chains to the blast. An accused in the ship is watched from the ship rule's point
    /// outside it, without a judgement teleport; from the other side of the facility's walls it first makes the
    /// watcher's one crossing. Host only.
    /// </summary>
    internal sealed class AnklagerJudgementJudging : IAnklagerBehaviour
    {
        /// <summary>Seconds between two teleport requests while the hunt wants one.</summary>
        private const double TeleportAskSeconds = 0.5;

        private readonly AnklagerAI _anklager;
        private readonly AnklagerJudgeSequence _sequence = new AnklagerJudgeSequence();
        private AnklagerActor _accused;
        /// <summary>The accused is not guilty in this Anklager's eyes: the judgement ends at once.</summary>
        private bool _quit;
        private bool _preludeStarted;
        private double _lastTeleportAsk;

        internal AnklagerJudgementJudging(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _accused = decision.Subject;
            _sequence.Begin();
            _quit = !AnklagerSeams.Judgement.CanBeJudged(_accused) || !AnklagerSeams.Ledger.IsKnownGuilty(_anklager, _accused);
            _preludeStarted = false;
            _lastTeleportAsk = double.NegativeInfinity;
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
            _anklager.HostRaiseGlow(AnklagerJudgementRules.StageGlow(AnklagerStage.FinalJudgement));
        }

        public AnklagerStep Tick(float dt)
        {
            if (_quit)
                return AnklagerStep.Done;
            if (!AnklagerActors.TryGetPoints(_accused, out _, out _, out Vector3 feet))
                return AnklagerStep.Running;

            // While hunting, the ship rule's point for the accused: the feet themselves unless the accused is in the ship.
            Vector3 goal = _sequence.Phase == AnklagerJudgePhase.Hunt ? AnklagerSeams.Watcher.OutsideShip(_anklager, feet) : feet;
            bool inShip = goal != feet;
            // An accused in the ship is outside the facility, so the Anklager is across its walls exactly while inside.
            bool across = inShip && !_anklager.isOutside;
            Vector3 position = _anklager.transform.position;
            // Noted before the hunt may give up, so the brain's next hunt goes on with the same watch.
            if (inShip && !across)
                AnklagerSeams.Watcher.NoteShipWatch(_anklager, _accused, goal, Vector3.Distance(position, goal) <= AnklagerJudgeSequence.HuntToleranceMetres, dt);

            float range = Plugin.ModConfig.BlastRange.Value;
            float distance = Vector3.Distance(position, feet);
            float exposure = _sequence.NeedsExposure(distance, range) ? AnklagerSeams.Judgement.Exposure(_anklager, _accused) : 0f;
            AnklagerJudgeEvents events = _sequence.Advance(dt, distance, exposure, range, inShip, across);
            if ((events & AnklagerJudgeEvents.GaveUp) != 0)
                return AnklagerStep.Done;

            double now = Time.timeAsDouble;
            if ((events & AnklagerJudgeEvents.WantsTeleport) != 0 && now - _lastTeleportAsk >= TeleportAskSeconds)
            {
                _lastTeleportAsk = now;
                AnklagerSeams.Watcher.TryTeleport(_anklager, AnklagerTeleportMode.Judgement, _accused, AnklagerActor.None, true);
            }

            bool player = _accused.IsPlayer;
            if ((events & AnklagerJudgeEvents.PreludeBegins) != 0)
            {
                _preludeStarted = true;
                _anklager.HostStop();
                _anklager.HostPlayClip(AnklagerClip.Stare);
                _anklager.HostSetEyeMode(AnklagerEyeMode.Charging);
                _anklager.HostPlaySound(AnklagerSound.JudgementToll, 1f, AnklagerJudgeSequence.TollPitch);
                _anklager.HostJudgementFreeze(_accused, AnklagerJudgeSequence.FreezeSeconds, 1f, 0f);
                if (player)
                {
                    AnklagerSeams.LocalEffects.HostSpikeGuilt(_accused, AnklagerJudgeSequence.GuiltSpike, AnklagerJudgeSequence.GuiltSpikeSeconds);
                    _anklager.HostFlash(AnklagerActors.Player(_accused), AnklagerJudgeSequence.Flash, false);
                }
            }

            switch (_sequence.Phase)
            {
                case AnklagerJudgePhase.Hunt:
                    // The watcher's one crossing: it stands still until the teleport rules let it go to the accused's side.
                    if ((events & AnklagerJudgeEvents.WantsCrossing) != 0 && AnklagerSeams.Watcher.WaitAcross(_anklager, _accused, dt))
                        break;
                    if (!_anklager.JudgementMoveTowards(goal, _anklager.JudgementSpeed(true), AnklagerJudgeSequence.HuntToleranceMetres) && inShip)
                        _anklager.JudgementTurnTowards(feet, AnklagerAI.JudgementFaceDegreesPerSecond, dt);
                    break;
                case AnklagerJudgePhase.Prelude:
                    _anklager.JudgementTurnTowards(feet, AnklagerAI.JudgementFaceDegreesPerSecond, dt);
                    _anklager.HostSetGlow(_sequence.PreludeGlow);
                    if (player)
                        AnklagerSeams.LocalEffects.HostSetJudgement(_accused, _sequence.PreludeJudgement, _sequence.Frozen);
                    break;
            }

            return (events & AnklagerJudgeEvents.Finished) != 0 ? AnklagerStep.Chain(AnklagerState.Attacking) : AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason)
        {
            _anklager.HostStop();
            // A finished prelude hands the clip and the judgement to the charge.
            if (reason == AnklagerExit.Completed && _sequence.Phase == AnklagerJudgePhase.Finished)
                return;

            _anklager.HostPlayClip(AnklagerClip.Locomotion);
            if (!_preludeStarted || !_accused.IsPlayer)
                return;

            // The prelude's freeze ends with the judgement; the presentation is told last, as it may throw.
            _anklager.HostJudgementUnfreeze(_accused);
            AnklagerSeams.LocalEffects.HostSetJudgement(_accused, 0f, false);
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => false;
    }

    /// <summary>
    /// A blast: the charge, the hold that is the last chance to reach cover, and the release, which fires. Only a
    /// lost target stops it; cover and distance never do. The blast ends it and holds the choice without its
    /// subject, so the rest of the release and the recovery run to their end even when the blast killed the
    /// subject. Host only.
    /// </summary>
    internal sealed class AnklagerJudgementAttacking : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly AnklagerBlastSequence _sequence = new AnklagerBlastSequence();
        private AnklagerActor _target;
        private AnklagerBlastTimes _times;

        internal AnklagerJudgementAttacking(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _target = decision.Subject;
            // From Final Judgement it is the judgement's blast; from the hunt, the quick one.
            _times = AnklagerAI.JudgementBlastTimes(previous == AnklagerState.Judging ? AnklagerBlastKind.Judgement : AnklagerBlastKind.Quick);
            _anklager.JudgementLastBlast = _times;
            _sequence.Begin(_times);
            _anklager.HostStop();
            _anklager.HostPlayClip(AnklagerClip.Charge, _times.ChargeClipSpeed);
            _anklager.HostStartCharge(_times.FireAt);
            _anklager.HostPlaySound(AnklagerSound.Charge, 1f, _times.ChargePitch);
        }

        public AnklagerStep Tick(float dt)
        {
            AnklagerBlastEvents events = _sequence.Advance(dt);
            AnklagerBlastPhase phase = _sequence.Phase;
            bool player = _target.IsPlayer;
            if (phase == AnklagerBlastPhase.Charge || phase == AnklagerBlastPhase.Hold)
            {
                if (AnklagerActors.TryGetPoints(_target, out _, out _, out Vector3 feet))
                    _anklager.JudgementTurnTowards(feet, AnklagerAI.JudgementFaceDegreesPerSecond, dt);
                _anklager.HostSetGlow(_times.Glow(_sequence.Elapsed));
                if (player)
                    AnklagerSeams.LocalEffects.HostSetJudgement(_target, _times.JudgementProgress(_sequence.Elapsed), false);
            }

            if ((events & AnklagerBlastEvents.HoldBegins) != 0)
                _anklager.HostPlayClip(AnklagerClip.ChargeHold, 1f);
            if ((events & AnklagerBlastEvents.ReleaseBegins) != 0)
                _anklager.HostPlayClip(AnklagerClip.Release, 1f);
            if ((events & AnklagerBlastEvents.Fire) == 0)
                return AnklagerStep.Running;

            // Every blast holds the choice, as the original's recovery always plays out (init.lua:938-955); the hold
            // comes before the blast can kill. The recovery keeps the release's own clock: the blast was due this
            // long before now.
            _anklager.Brain?.HoldWithoutSubject();
            _anklager.JudgementFiredAt = Time.timeAsDouble - (_sequence.Elapsed - _times.FireAt);
            _anklager.HostJudgementFire(_target, _times);
            _anklager.HostEndCharge();
            if (player)
                AnklagerSeams.LocalEffects.HostSetJudgement(_target, 0f, false);
            return AnklagerStep.Chain(AnklagerState.Recovering);
        }

        public void Exit(AnklagerExit reason)
        {
            _anklager.HostStop();
            if (reason == AnklagerExit.Completed)
                return;

            // A blast cut short still cools down and leaves the Anklager slowed, as a finished one does. The host's
            // own state comes first; the presentation is told last, as it may throw.
            double now = Time.timeAsDouble;
            _anklager.JudgementClock.StartBlastCooldown(now, _times);
            _anklager.JudgementClock.StartSlowedPeriod(now, _times);
            _anklager.HostEndCharge();
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
            if (_target.IsPlayer)
                AnklagerSeams.LocalEffects.HostSetJudgement(_target, 0f, false);
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => false;
    }

    /// <summary>
    /// The pause after a blast: the rest of the release clip, after which the blast cools down, then the recover
    /// clip, then the Anklager moves at half speed for a while. It needs nothing of its subject and always ends.
    /// Host only.
    /// </summary>
    internal sealed class AnklagerJudgementRecovering : IAnklagerBehaviour
    {
        private const float RecoverGlow = 0.12f;
        private const float RecoverVolume = 0.8f;

        private readonly AnklagerAI _anklager;
        private readonly AnklagerRecoverySequence _sequence = new AnklagerRecoverySequence();

        internal AnklagerJudgementRecovering(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            double now = Time.timeAsDouble;
            _anklager.HostStop();
            if (previous == AnklagerState.Attacking)
            {
                _sequence.BeginAfterBlast(_anklager.JudgementLastBlast, _anklager.JudgementFiredAt);
                _anklager.HostSetEyeMode(AnklagerEyeMode.Charging);
            }
            else
            {
                _sequence.BeginRecover(AnklagerAI.JudgementBlastTimes(AnklagerBlastKind.Quick), now);
            }

            Step(now);
        }

        public AnklagerStep Tick(float dt) => Step(Time.timeAsDouble) ? AnklagerStep.Done : AnklagerStep.Running;

        public void Exit(AnklagerExit reason)
        {
            double now = Time.timeAsDouble;
            AnklagerBlastTimes times = _sequence.Times;
            if (!_sequence.Released)
                _anklager.JudgementClock.StartBlastCooldown(now, times);
            _anklager.JudgementClock.StartSlowedPeriod(now, times);
            _anklager.HostPlayClip(AnklagerClip.Locomotion);
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => false;

        /// <summary>
        /// Moves the recovery on to <paramref name="now"/>. When the release clip has ended the blast cools down from
        /// that moment and the recover clip starts; true once the recover clip has ended.
        /// </summary>
        private bool Step(double now)
        {
            AnklagerRecoveryEvents events = _sequence.Advance(now);
            if ((events & AnklagerRecoveryEvents.ReleaseEnds) != 0)
            {
                AnklagerBlastTimes times = _sequence.Times;
                _anklager.JudgementClock.StartBlastCooldown(_sequence.ReleaseEndedAt, times);
                _anklager.HostSetEyeMode(AnklagerEyeMode.Calm);
                _anklager.HostPlayClip(AnklagerClip.Recover, times.RecoverClipSpeed);
                _anklager.HostPlaySound(AnklagerSound.Recover, RecoverVolume, 1f);
                _anklager.HostSetGlow(RecoverGlow);
            }

            return (events & AnklagerRecoveryEvents.Finished) != 0;
        }
    }
}

using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>What the watcher's five behaviours share.</summary>
    internal static class AnklagerWatcherBehaviours
    {
        /// <summary>A teleport is under way: the behaviour pauses and the Anklager stands still.</summary>
        internal static bool Paused(AnklagerAI anklager)
        {
            if (!anklager.WatcherTeleporting)
                return false;

            anklager.HostStop();
            return true;
        }

        /// <summary>
        /// The subject is on the other side of the facility's walls: the Anklager stands still and teleports to that
        /// side, out of the subject's sight, as soon as it may.
        /// </summary>
        internal static bool WaitAcross(AnklagerAI anklager, AnklagerActor subject, float now, float dt)
        {
            if (!anklager.WatcherOnOtherSide(subject))
                return false;

            anklager.WatcherApply(AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead), subject, default, dt);
            if (anklager.WatcherCanTeleport(now, subject))
                anklager.WatcherTryTeleport(AnklagerTeleportMode.Concealed, subject, AnklagerActor.None, false);
            return true;
        }

        /// <summary>The behaviour's movement and fixed clip end with it; the next behaviour sets its own.</summary>
        internal static void Leave(AnklagerAI anklager)
        {
            // A teleport under way is not cancelled: it is a service the judgement uses too, and it always plays out.
            anklager.HostStop();
            if (anklager.Snapshot.Clip != AnklagerClip.Locomotion)
                anklager.HostPlayClip(AnklagerClip.Locomotion);
        }
    }

    /// <summary>Dormant: nobody is near. It rests and now and then wanders; a crime it hears sends it to the scene.</summary>
    internal sealed class AnklagerWatcherDormant : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly IAnklagerWatcherDice _dice;
        private readonly AnklagerWatcherDormantPlan _plan = new AnklagerWatcherDormantPlan();
        private Vector3 _point;

        internal AnklagerWatcherDormant(AnklagerAI anklager, IAnklagerWatcherDice dice)
        {
            _anklager = anklager;
            _dice = dice;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _plan.Begin(_dice);
            _point = _anklager.transform.position;
            _anklager.WatcherWriteLook(AnklagerActor.None);
        }

        public AnklagerStep Tick(float dt)
        {
            if (AnklagerWatcherBehaviours.Paused(_anklager))
                return AnklagerStep.Running;

            float now = Time.time;
            if (_anklager.WatcherTakeHeardScene(now))
                return AnklagerStep.Chain(AnklagerState.Suspicious);

            AnklagerWatcherStep step = _plan.Step(_anklager.WatcherPointView(_point, now), dt, _dice);
            if (step.Act == AnklagerWatcherAct.Wander)
                _anklager.WatcherPickWanderPoint(out _point);
            _anklager.WatcherApply(step, AnklagerActor.None, _point, dt);
            return AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason) => AnklagerWatcherBehaviours.Leave(_anklager);

        public bool CanBeInterrupted(in AnklagerDecision by) => true;
    }

    /// <summary>Observing: it watches the nearest player, or a creature, without accusing anyone, and glances at the others.</summary>
    internal sealed class AnklagerWatcherObserving : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly IAnklagerWatcherDice _dice;
        private readonly AnklagerWatcherObservePlan _plan = new AnklagerWatcherObservePlan();
        private AnklagerActor _observed;

        internal AnklagerWatcherObserving(AnklagerAI anklager, IAnklagerWatcherDice dice)
        {
            _anklager = anklager;
            _dice = dice;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _plan.Begin();
            _observed = _anklager.WatcherPickObserved(Time.time);
        }

        public AnklagerStep Tick(float dt)
        {
            if (AnklagerWatcherBehaviours.Paused(_anklager))
                return AnklagerStep.Running;

            float now = Time.time;
            if (_anklager.WatcherTakeHeardScene(now))
                return AnklagerStep.Chain(AnklagerState.Suspicious);

            if (_observed.IsNone || !AnklagerActors.IsPresent(_observed))
                _observed = _anklager.WatcherPickObserved(now);
            if (_observed.IsNone)
            {
                // The brain lets it go dormant once nobody is near.
                _anklager.WatcherWriteLook(_anklager.WatcherLookAt(now));
                _anklager.WatcherApply(AnklagerWatcherStep.Hold(AnklagerWatcherFacing.Ahead), AnklagerActor.None, default, dt);
                return AnklagerStep.Running;
            }

            _anklager.WatcherGlance(now);
            _anklager.WatcherWriteLook(_anklager.WatcherLookAt(now));
            AnklagerWatcherStep step = _plan.Step(_anklager.WatcherView(_observed, now), dt, _dice);
            _anklager.WatcherApply(step, _observed, default, dt);
            if (step.EndSlice)
            {
                _observed = _anklager.WatcherPickObserved(now);
                _plan.Begin();
            }

            return AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason) => AnklagerWatcherBehaviours.Leave(_anklager);

        public bool CanBeInterrupted(in AnklagerDecision by) => true;
    }

    /// <summary>
    /// Suspicious of the accused: it follows at a distance and watches. Without an accused, chained from a calm state
    /// that heard a crime, it investigates the scene instead.
    /// </summary>
    internal sealed class AnklagerWatcherSuspicious : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly IAnklagerWatcherDice _dice;
        private readonly AnklagerWatcherSuspiciousPlan _plan = new AnklagerWatcherSuspiciousPlan();
        private readonly AnklagerWatcherInvestigatePlan _investigation = new AnklagerWatcherInvestigatePlan();
        private AnklagerActor _subject;
        private bool _investigating;
        private Vector3 _scene;

        internal AnklagerWatcherSuspicious(AnklagerAI anklager, IAnklagerWatcherDice dice)
        {
            _anklager = anklager;
            _dice = dice;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _subject = decision.Subject;
            _investigating = _subject.IsNone;
            if (_investigating)
            {
                _scene = _anklager.WatcherInvestigatePoint;
                _anklager.WatcherBeginPoint();
                _investigation.Begin();
                _anklager.WatcherWriteLook(AnklagerActor.None);
            }
            else
            {
                _plan.Begin(_dice);
            }
        }

        public AnklagerStep Tick(float dt)
        {
            if (AnklagerWatcherBehaviours.Paused(_anklager))
                return AnklagerStep.Running;

            float now = Time.time;
            AnklagerWatcherStep step;
            if (_investigating)
            {
                step = _investigation.Step(_anklager.WatcherPointView(_scene, now), dt, _dice);
                _anklager.WatcherApply(step, AnklagerActor.None, _scene, dt);
                return step.Finished ? AnklagerStep.Done : AnklagerStep.Running;
            }

            if (AnklagerWatcherBehaviours.WaitAcross(_anklager, _subject, now, dt))
                return AnklagerStep.Running;

            step = _plan.Step(_anklager.WatcherView(_subject, now), dt, _dice);
            _anklager.WatcherApply(step, _subject, default, dt);
            if (step.EndSlice)
                _plan.Begin(_dice);
            return AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason) => AnklagerWatcherBehaviours.Leave(_anklager);

        /// <summary>An investigation is abandoned only for an angrier stage, a reaction or a judgement.</summary>
        public bool CanBeInterrupted(in AnklagerDecision by)
        {
            return !_investigating || AnklagerWatcherHeardScene.InvestigationYieldsTo(by);
        }
    }

    /// <summary>Stalking the accused: it follows, freezes while looked at, rebukes up close and teleports when it lost them.</summary>
    internal sealed class AnklagerWatcherStalking : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly IAnklagerWatcherDice _dice;
        private readonly AnklagerWatcherStalkPlan _plan = new AnklagerWatcherStalkPlan();
        private AnklagerActor _subject;

        internal AnklagerWatcherStalking(AnklagerAI anklager, IAnklagerWatcherDice dice)
        {
            _anklager = anklager;
            _dice = dice;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _subject = decision.Subject;
            _plan.Begin(_dice);
        }

        public AnklagerStep Tick(float dt)
        {
            if (AnklagerWatcherBehaviours.Paused(_anklager))
                return AnklagerStep.Running;

            float now = Time.time;
            if (AnklagerWatcherBehaviours.WaitAcross(_anklager, _subject, now, dt))
                return AnklagerStep.Running;

            AnklagerWatcherStep step = _plan.Step(_anklager.WatcherView(_subject, now), dt, _dice);
            _anklager.WatcherApply(step, _subject, default, dt);
            // The rebuke and its cooldown are the judgement's; it is asked every frame the accused stays that close.
            if (step.Act == AnklagerWatcherAct.Rebuke)
                AnklagerSeams.Judgement.TryRebuke(_anklager, _subject);
            else if (step.Act == AnklagerWatcherAct.Teleport)
                _anklager.WatcherTryTeleport(step.TeleportMode, _subject, AnklagerActor.None, false);
            if (step.EndSlice)
                _plan.Begin(_dice);
            return AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason) => AnklagerWatcherBehaviours.Leave(_anklager);

        public bool CanBeInterrupted(in AnklagerDecision by) => true;
    }

    /// <summary>The pursuit of Enraged: it hunts the accused and asks for the quick blast before every step.</summary>
    internal sealed class AnklagerWatcherEnraged : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private readonly IAnklagerWatcherDice _dice;
        private readonly AnklagerWatcherPursuePlan _plan = new AnklagerWatcherPursuePlan();
        private AnklagerActor _subject;

        internal AnklagerWatcherEnraged(AnklagerAI anklager, IAnklagerWatcherDice dice)
        {
            _anklager = anklager;
            _dice = dice;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _subject = decision.Subject;
            _plan.Begin();
        }

        public AnklagerStep Tick(float dt)
        {
            if (!_anklager.WatcherTeleporting && AnklagerSeams.Judgement.CanBlast(_anklager, _subject))
                return AnklagerStep.Chain(AnklagerState.Attacking);
            if (AnklagerWatcherBehaviours.Paused(_anklager))
                return AnklagerStep.Running;

            float now = Time.time;
            if (AnklagerWatcherBehaviours.WaitAcross(_anklager, _subject, now, dt))
                return AnklagerStep.Running;

            AnklagerWatcherStep step = _plan.Step(_anklager.WatcherView(_subject, now), dt, _dice);
            _anklager.WatcherApply(step, _subject, default, dt);
            if (step.Act == AnklagerWatcherAct.Teleport)
                _anklager.WatcherTryTeleport(step.TeleportMode, _subject, AnklagerActor.None, false);
            if (step.EndSlice)
                _plan.Begin();
            return AnklagerStep.Running;
        }

        public void Exit(AnklagerExit reason) => AnklagerWatcherBehaviours.Leave(_anklager);

        public bool CanBeInterrupted(in AnklagerDecision by) => true;
    }
}

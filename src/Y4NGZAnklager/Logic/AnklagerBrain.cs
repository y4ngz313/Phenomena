using System;

namespace Y4NGZAnklager
{
    /// <summary>What moved the brain to a behaviour, lowest rank first. A higher drive may interrupt a lower one.</summary>
    internal enum AnklagerDrive : byte
    {
        /// <summary>The accused's stage, or nobody accused.</summary>
        Stage,
        /// <summary>Final Judgement called by hitting the Anklager.</summary>
        Judgement,
        /// <summary>A queued protect reaction.</summary>
        Protect,
        /// <summary>A queued witness reaction.</summary>
        Witness,
    }

    /// <summary>A crime the Anklager perceived and will react to.</summary>
    internal readonly struct AnklagerReaction
    {
        internal readonly AnklagerActor Offender;
        internal readonly AnklagerActor Victim;
        /// <summary>A killing: the full reaction. False is the light notice.</summary>
        internal readonly bool Grave;

        internal AnklagerReaction(AnklagerActor offender, AnklagerActor victim, bool grave)
        {
            Offender = offender;
            Victim = victim;
            Grave = grave;
        }
    }

    /// <summary>One choice of the brain: the state to run, whom it is about and why.</summary>
    internal readonly struct AnklagerDecision
    {
        internal readonly AnklagerState State;
        /// <summary>The accused; none for Dormant and Observing.</summary>
        internal readonly AnklagerActor Subject;
        internal readonly AnklagerDrive Drive;
        /// <summary>The victim of the crime behind a Witness or Protect drive; none otherwise.</summary>
        internal readonly AnklagerActor Victim;
        /// <summary>The <see cref="AnklagerReaction.Grave"/> flag of the crime behind a Witness or Protect drive.</summary>
        internal readonly bool Grave;

        internal AnklagerDecision(AnklagerState state, AnklagerActor subject, AnklagerDrive drive, AnklagerActor victim = default, bool grave = false)
        {
            State = state;
            Subject = subject;
            Drive = drive;
            Victim = victim;
            Grave = grave;
        }

        /// <summary>The same choice continued in another state.</summary>
        internal AnklagerDecision In(AnklagerState state) => new AnklagerDecision(state, Subject, Drive, Victim, Grave);
    }

    /// <summary>What the host knows when the brain decides; the Anklager fills it every frame.</summary>
    internal struct AnklagerBrainInputs
    {
        /// <summary>The actor the ledger accuses most; none for nobody.</summary>
        internal AnklagerActor Target;
        internal AnklagerStage TargetStage;
        /// <summary>The blast is off cooldown.</summary>
        internal bool BlastReady;
        /// <summary>Somebody is close enough to watch.</summary>
        internal bool SomeoneNearby;
    }

    /// <summary>Why a behaviour ends.</summary>
    internal enum AnklagerExit : byte
    {
        /// <summary>Its own <see cref="IAnklagerBehaviour.Tick"/> ended it.</summary>
        Completed,
        /// <summary>The brain chose something else and the behaviour allowed it.</summary>
        Interrupted,
        /// <summary>Its subject died, disconnected or despawned. The behaviour is not asked.</summary>
        SubjectLost,
        /// <summary>The behaviour, or something the brain asked that frame, threw. The behaviour is not asked.</summary>
        Faulted,
        /// <summary>The Anklager despawns.</summary>
        Shutdown,
    }

    /// <summary>What a behaviour's tick tells the brain.</summary>
    internal readonly struct AnklagerStep
    {
        private const byte RunningKind = 0;
        private const byte DoneKind = 1;
        private const byte ChainKind = 2;

        private readonly byte _kind;
        /// <summary>The state a chain continues in.</summary>
        internal readonly AnklagerState Next;

        private AnklagerStep(byte kind, AnklagerState next)
        {
            _kind = kind;
            Next = next;
        }

        /// <summary>Keep running.</summary>
        internal static AnklagerStep Running => default;

        /// <summary>Finished: the brain decides again.</summary>
        internal static AnklagerStep Done => new AnklagerStep(DoneKind, default);

        /// <summary>Finished, and the same choice continues in <paramref name="next"/> with the same subject and drive.</summary>
        internal static AnklagerStep Chain(AnklagerState next) => new AnklagerStep(ChainKind, next);

        internal bool IsRunning => _kind == RunningKind;

        internal bool IsChain => _kind == ChainKind;
    }

    /// <summary>One state's behaviour. The brain calls Enter once, Tick every host frame until it ends, then Exit once.</summary>
    internal interface IAnklagerBehaviour
    {
        /// <summary><paramref name="previous"/> is the state the brain ran before this one.</summary>
        void Enter(in AnklagerDecision decision, AnklagerState previous);

        AnklagerStep Tick(float dt);

        /// <summary>Always follows Enter, whatever ends the behaviour; it undoes everything Enter and Tick started.</summary>
        void Exit(AnklagerExit reason);

        /// <summary>False keeps the behaviour running although the brain would now choose <paramref name="by"/>.</summary>
        bool CanBeInterrupted(in AnklagerDecision by);
    }

    /// <summary>
    /// Picks the Anklager's behaviour and runs it. The order of choice is: a queued witness reaction, a queued
    /// protect reaction, a judgement called by provocation, then the behaviour for the accused's stage.
    /// </summary>
    internal sealed class AnklagerBrain
    {
        private readonly IAnklagerBehaviour[] _behaviours;
        private readonly IAnklagerActorProbe _probe;
        private AnklagerDecision _current = new AnklagerDecision(AnklagerState.Dormant, AnklagerActor.None, AnklagerDrive.Stage);
        /// <summary>The state the choice began in; a chain keeps it.</summary>
        private AnklagerState _root;
        private bool _running;
        /// <summary>The running choice goes on although its subject is gone.</summary>
        private bool _heldWithoutSubject;
        private AnklagerReaction _witness;
        private bool _hasWitness;
        private AnklagerReaction _protect;
        private bool _hasProtect;
        private AnklagerActor _provoker;

        /// <param name="behaviours">One behaviour per <see cref="AnklagerState"/>, indexed by the state's value.</param>
        internal AnklagerBrain(IAnklagerBehaviour[] behaviours, IAnklagerActorProbe probe)
        {
            if (behaviours == null || behaviours.Length != AnklagerStates.Count)
                throw new ArgumentException("One behaviour per state is required.", nameof(behaviours));
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] == null)
                    throw new ArgumentException("State " + (AnklagerState)i + " has no behaviour.", nameof(behaviours));
            }

            _behaviours = behaviours;
            _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        }

        /// <summary>The running state; the last one that ran while nothing runs.</summary>
        internal AnklagerState State => _current.State;

        /// <summary>The accused of the running behaviour; none while nothing runs.</summary>
        internal AnklagerActor Subject => _running ? _current.Subject : AnklagerActor.None;

        internal AnklagerDrive Drive => _current.Drive;

        /// <summary>How many times a behaviour was entered so far; it tells one entry from the next.</summary>
        internal int Entries { get; private set; }

        internal bool HasQueuedWitness => _hasWitness;

        internal bool HasQueuedProtect => _hasProtect;

        internal bool HasQueuedJudgement => !_provoker.IsNone;

        /// <summary>One slot: a newer reaction replaces the queued one, except that a light notice never replaces a grave one.</summary>
        internal void QueueWitness(in AnklagerReaction reaction)
        {
            if (reaction.Offender.IsNone || (_hasWitness && _witness.Grave && !reaction.Grave))
                return;

            _witness = reaction;
            _hasWitness = true;
        }

        /// <summary>One slot: a newer reaction replaces the queued one.</summary>
        internal void QueueProtect(in AnklagerReaction reaction)
        {
            if (reaction.Offender.IsNone)
                return;

            _protect = reaction;
            _hasProtect = true;
        }

        /// <summary>One slot: a newer provoker replaces the queued one.</summary>
        internal void QueueJudgement(AnklagerActor provoker)
        {
            _provoker = provoker;
        }

        /// <summary>
        /// One host frame. A subject that is no longer present ends its behaviour at once, unless the choice is
        /// held (<see cref="HoldWithoutSubject"/>). Otherwise the running
        /// behaviour keeps going unless the new choice outranks it and the behaviour allows the interruption. A
        /// choice outranks the running one when its drive is higher, or when both come from the stage and the
        /// state or the accused differs.
        /// </summary>
        internal void Tick(in AnklagerBrainInputs inputs, float dt)
        {
            DropQueuedAgainstAbsent();
            if (_running && !_heldWithoutSubject && !_current.Subject.IsNone && !_probe.IsPresent(_current.Subject))
                Leave(AnklagerExit.SubjectLost);

            AnklagerDecision desired = Decide(inputs);
            if (!_running)
            {
                Enter(desired);
            }
            else if (Outranks(desired) && _behaviours[(int)_current.State].CanBeInterrupted(desired))
            {
                Leave(AnklagerExit.Interrupted);
                Enter(desired);
            }

            AnklagerStep step = _behaviours[(int)_current.State].Tick(dt);
            if (step.IsRunning)
                return;

            Leave(AnklagerExit.Completed);
            if (step.IsChain)
            {
                // A hold covers the blast and its recovery, not a state that would go on following someone who is gone.
                if (AnklagerStates.LastsWhileChosen(step.Next))
                    _heldWithoutSubject = false;
                Start(_current.In(step.Next));
            }
            else
            {
                Enter(Decide(inputs));
            }
        }

        /// <summary>
        /// From now on the running choice does not end when its subject is no longer present and no choice from
        /// the stage replaces it, through its chains, until the brain chooses again or a chain enters a state that
        /// follows the accused. The blast calls it in the frame it fires, so the rest of the release and the
        /// recovery play although the blast killed the accused. A higher drive can still interrupt.
        /// </summary>
        internal void HoldWithoutSubject()
        {
            if (_running)
                _heldWithoutSubject = true;
        }

        /// <summary>Ends the running behaviour; the Anklager despawns.</summary>
        internal void Shutdown()
        {
            if (_running)
                Leave(AnklagerExit.Shutdown);
        }

        /// <summary>
        /// After an exception left a frame half done: ends the running behaviour as <see cref="AnklagerExit.Faulted"/>,
        /// also one whose Enter threw, so the next frame chooses afresh. Nothing to do when the exception came from
        /// an Exit, which the brain had already left.
        /// </summary>
        internal void Abort()
        {
            if (_running)
                Leave(AnklagerExit.Faulted);
        }

        private AnklagerDecision Decide(in AnklagerBrainInputs inputs)
        {
            if (_hasWitness)
                return new AnklagerDecision(AnklagerState.Witnessing, _witness.Offender, AnklagerDrive.Witness, _witness.Victim, _witness.Grave);
            if (_hasProtect)
                return new AnklagerDecision(AnklagerState.Protecting, _protect.Offender, AnklagerDrive.Protect, _protect.Victim, _protect.Grave);
            if (!_provoker.IsNone)
                return new AnklagerDecision(AnklagerState.Judging, _provoker, AnklagerDrive.Judgement);

            if (_probe.IsPresent(inputs.Target))
            {
                switch (inputs.TargetStage)
                {
                    case AnklagerStage.Suspicious:
                        return new AnklagerDecision(AnklagerState.Suspicious, inputs.Target, AnklagerDrive.Stage);
                    case AnklagerStage.Angry:
                        return new AnklagerDecision(AnklagerState.Stalking, inputs.Target, AnklagerDrive.Stage);
                    case AnklagerStage.Furious:
                        return new AnklagerDecision(AnklagerState.Enraged, inputs.Target, AnklagerDrive.Stage);
                    case AnklagerStage.FinalJudgement:
                        // While the blast cools down it hunts instead.
                        return new AnklagerDecision(inputs.BlastReady ? AnklagerState.Judging : AnklagerState.Enraged, inputs.Target, AnklagerDrive.Stage);
                }
            }

            return new AnklagerDecision(inputs.SomeoneNearby ? AnklagerState.Observing : AnklagerState.Dormant, AnklagerActor.None, AnklagerDrive.Stage);
        }

        private bool Outranks(in AnklagerDecision desired)
        {
            if (desired.Drive != _current.Drive)
                return desired.Drive > _current.Drive;

            // A held choice has lost its accused, so the stage always asks for something else; it waits.
            return desired.Drive == AnklagerDrive.Stage && !_heldWithoutSubject
                && (desired.State != _root || desired.Subject != _current.Subject);
        }

        /// <summary>Starts a fresh choice and takes its reaction or judgement out of the queue.</summary>
        private void Enter(in AnklagerDecision decision)
        {
            switch (decision.Drive)
            {
                case AnklagerDrive.Witness:
                    _hasWitness = false;
                    break;
                case AnklagerDrive.Protect:
                    _hasProtect = false;
                    break;
                case AnklagerDrive.Judgement:
                    _provoker = AnklagerActor.None;
                    break;
            }

            _root = decision.State;
            _heldWithoutSubject = false;
            Start(decision);
        }

        private void Start(in AnklagerDecision decision)
        {
            AnklagerState previous = _current.State;
            _current = decision;
            _running = true;
            Entries++;
            _behaviours[(int)decision.State].Enter(decision, previous);
        }

        private void Leave(AnklagerExit reason)
        {
            _running = false;
            _behaviours[(int)_current.State].Exit(reason);
        }

        private void DropQueuedAgainstAbsent()
        {
            if (_hasWitness && !_probe.IsPresent(_witness.Offender))
                _hasWitness = false;
            if (_hasProtect && !_probe.IsPresent(_protect.Offender))
                _hasProtect = false;
            if (!_provoker.IsNone && !_probe.IsPresent(_provoker))
                _provoker = AnklagerActor.None;
        }
    }
}

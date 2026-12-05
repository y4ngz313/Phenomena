using System;
using UnityEngine;

namespace Y4NGZAnklager
{
    // The host's brain: one behaviour slot per state, filled by the parts, and the frame that runs it and
    // publishes what it chose.
    public sealed partial class AnklagerAI
    {
        private readonly IAnklagerBehaviour[] _behaviours = new IAnklagerBehaviour[AnklagerStates.Count];
        private AnklagerBrain _brain;
        /// <summary>The brain's entry count when a behaviour last set the eye mode; -1 for never.</summary>
        private int _eyeModeSetAtEntry = -1;

        /// <summary>Null on a client and outside the Anklager's spawned life.</summary>
        internal AnklagerBrain Brain => _brain;

        /// <summary>
        /// Puts a part's behaviour in a state's slot. Called from an InstallBehaviours hook only; a slot nobody
        /// fills keeps a behaviour that stands still.
        /// </summary>
        internal void SetBehaviour(AnklagerState state, IAnklagerBehaviour behaviour)
        {
            if (behaviour == null)
                return;

            if (_brain != null || _behaviours[(int)state] != null)
            {
                Plugin.ErrorOnce("behaviour:" + state, $"[{Plugin.EnemyName}] The {state} behaviour was set twice or after the brain was built; the first one stays.");
                return;
            }

            _behaviours[(int)state] = behaviour;
        }

        private void HostCreateBrain()
        {
            Array.Clear(_behaviours, 0, _behaviours.Length);
            RaiseInstallBehaviours();
            for (int i = 0; i < _behaviours.Length; i++)
            {
                if (_behaviours[i] == null)
                    _behaviours[i] = new AnklagerStandStill(this);
            }

            _brain = new AnklagerBrain(_behaviours, AnklagerActors.Probe);
        }

        private void HostDestroyBrain()
        {
            if (_brain == null)
                return;

            try { _brain.Shutdown(); } catch (Exception e) { Fault("Brain.Shutdown", e); }
            _brain = null;
        }

        /// <summary>Host, every frame: asks the seams what is true now, runs the brain and publishes its choice.</summary>
        private void HostThink(float dt)
        {
            if (_brain == null)
                return;

            try
            {
                AnklagerBrainInputs inputs;
                inputs.Target = AnklagerSeams.Watcher.Target(this);
                inputs.TargetStage = AnklagerSeams.Ledger.Stage(this, inputs.Target);
                inputs.BlastReady = AnklagerSeams.Judgement.BlastReady(this);
                inputs.SomeoneNearby = AnklagerSeams.Watcher.SomeoneNearby(this);

                AnklagerState before = _brain.State;
                int entriesBefore = _brain.Entries;
                _brain.Tick(inputs, dt);

                AnklagerSnapshot next = _snapshot.Value;
                next.State = _brain.State;
                // A held choice outlives its subject; the snapshot never names an actor that is gone.
                next.Accused = AnklagerActors.IsPresent(_brain.Subject) ? _brain.Subject : AnklagerActor.None;
                next.Stage = next.Accused.IsNone ? AnklagerStage.Peaceful : AnklagerSeams.Ledger.Stage(this, next.Accused);
                // A behaviour entered this frame starts with its state's eye mode unless it chose one itself; a mode
                // set by a behaviour that has ended since does not stay.
                if (_brain.Entries != entriesBefore && _eyeModeSetAtEntry != _brain.Entries)
                    next.EyeMode = AnklagerStates.DefaultEyeMode(next.State);
                // The eye never follows an actor that is gone, whose id a later enemy could get.
                if (!next.LookAt.IsNone && !AnklagerActors.IsPresent(next.LookAt))
                    next.LookAt = AnklagerActor.None;
                HostWrite(next);
                if (next.State != before && Plugin.ModConfig.DebugLogs.Value)
                    Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {before} -> {next.State} ({_brain.Drive}), accused {next.Accused}, stage {next.Stage}.");
            }
            catch (Exception e)
            {
                Fault("HostThink", e);
                // A behaviour that threw must not keep what it holds: it exits once and the next frame chooses afresh.
                try { _brain.Abort(); } catch (Exception abort) { Fault("Brain.Abort", abort); }
            }
        }
    }

    /// <summary>
    /// The behaviour of a state no part has filled: it stands still and gives way to anything. A state the brain
    /// holds until its behaviour ends (a reaction, a judgement, a blast, the recovery) ends at once.
    /// </summary>
    internal sealed class AnklagerStandStill : IAnklagerBehaviour
    {
        private readonly AnklagerAI _anklager;
        private bool _lasting;

        internal AnklagerStandStill(AnklagerAI anklager)
        {
            _anklager = anklager;
        }

        public void Enter(in AnklagerDecision decision, AnklagerState previous)
        {
            _lasting = AnklagerStates.LastsWhileChosen(decision.State);
            _anklager.HostStop();
        }

        public AnklagerStep Tick(float dt) => _lasting ? AnklagerStep.Running : AnklagerStep.Done;

        public void Exit(AnklagerExit reason)
        {
        }

        public bool CanBeInterrupted(in AnklagerDecision by) => true;
    }
}

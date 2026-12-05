using System;
using GameNetcodeStuff;

namespace Y4NGZBoiledOne
{
    /// <summary>Current stage along the 4-stage escalation arc for one haunted target.</summary>
    internal enum BoiledOneEscalationStage : byte
    {
        /// <summary>Initial buildup before Stage 1 (Omen).</summary>
        Buildup = 0,

        /// <summary>Stage 1 (Trumpets omen) fired; pacing toward Stage 2 (Voice + Brief Sighting).</summary>
        Omen = 1,

        /// <summary>Stage 2 fired; pacing toward Stage 3 (Room Lockdown Nightmare).</summary>
        VoiceSighting = 2,

        /// <summary>Stage 3 fired; final grace beat pacing toward Stage 4 (Execution).</summary>
        NightmareRoom = 3,

        /// <summary>Stage 4 warning reckoning manifested; brief lead-in before TryBeginKill.</summary>
        ExecutionPending = 4,
    }

    internal struct BoiledOneExhaustionSettings
    {
        public bool KillEnabled;
        public bool HornAndDim;
        public bool Whisper;
        public bool ScareFlash;
        public bool PreferLockableRoom;
        public float StageIntervalSeconds;
        public float ScareFlashRoomWaitSeconds;
    }

    [Flags]
    internal enum BoiledOneExhaustionEvents : byte
    {
        None = 0,
        HornAndDim = 1,
        Whisper = 2,
        ScareFlash = 4,
        VanishBlink = 8,
        ReckoningFlash = 16,
        /// <summary>Host-only directive: manifest Boiled One for a brief Stage 2 sighting (stripped before ClientRpc).</summary>
        SightingManifest = 32,
        /// <summary>Host-only directive: manifest Boiled One ahead of the victim for Stage 4 execution (stripped before ClientRpc).</summary>
        ReckoningManifest = 64,
        /// <summary>Host-only directive: dismiss an active Stage 4 manifestation when KillEnabled is turned off mid-reckoning (stripped before ClientRpc).</summary>
        DismissManifest = 128,
    }

    /// <summary>
    /// Host-side 4-stage escalation arc for the haunted player:
    /// Stage 1 (Omen: Trumpets), Stage 2 (Voice + Brief Sighting), Stage 3 (Room Lockdown Nightmare +
    /// Capped Voice), Stage 4 (Final Reckoning -> Execution, or non-lethal cycle when KillEnabled is off).
    /// Progresses outside the ship, freezes inside the ship, slows by TeammateExhaustionMultiplier near
    /// living teammates within 17 m, strictly caps voice lines at 2 per haunt, and resets cleanly on
    /// target death, release/countdown survival, kill end, or target swap.
    /// </summary>
    internal sealed class BoiledOneExhaustionModel
    {
        public const BoiledOneExhaustionEvents ClientEffectMask =
            BoiledOneExhaustionEvents.HornAndDim
            | BoiledOneExhaustionEvents.Whisper
            | BoiledOneExhaustionEvents.ScareFlash
            | BoiledOneExhaustionEvents.VanishBlink
            | BoiledOneExhaustionEvents.ReckoningFlash;

        private BoiledOneEscalationStage _stage = BoiledOneEscalationStage.Buildup;
        private float _stageElapsed;
        private float _roomWaitElapsed;
        private float _reckoningElapsed;
        private int _voiceLinesUsed;
        private BoiledOnePhase _seenPhase = BoiledOnePhase.Dormant;
        private PlayerControllerB _seenTarget;

        public BoiledOneEscalationStage Stage => _stage;

        public float StageElapsed => _stageElapsed;

        /// <summary>Seconds spent waiting outside a lockable room since Stage 3 became ready.</summary>
        public float ScareFlashRoomWaitElapsed => _roomWaitElapsed;

        public float ReckoningElapsed => _reckoningElapsed;

        /// <summary>Voice lines played during the current haunt (strictly 0..2).</summary>
        public int VoiceLinesUsed => _voiceLinesUsed;

        /// <summary>Duration in seconds of the pacing beat leaving <paramref name="stage"/>.</summary>
        public static float StageDurationSeconds(BoiledOneEscalationStage stage, float stageIntervalSeconds)
        {
            float baseInterval = Math.Max(1f, stageIntervalSeconds);
            switch (stage)
            {
                case BoiledOneEscalationStage.Buildup:
                    return baseInterval * BoiledOneExhaustionTuning.Stage1OmenFraction;
                case BoiledOneEscalationStage.Omen:
                    return baseInterval * BoiledOneExhaustionTuning.Stage2VoiceFraction;
                case BoiledOneEscalationStage.VoiceSighting:
                    return baseInterval * BoiledOneExhaustionTuning.Stage3NightmareFraction;
                case BoiledOneEscalationStage.NightmareRoom:
                    return baseInterval * BoiledOneExhaustionTuning.Stage4ExecutionFraction;
                default:
                    return BoiledOneExhaustionTuning.Stage4ReckoningLeadSeconds;
            }
        }

        /// <summary>
        /// Host, once per frame. Advances the 4-stage escalation arc while haunting outside the ship
        /// (clamping long hitches to <see cref="BoiledOneExhaustionTuning.MaxDeltaSecondsPerAdvance"/>),
        /// freezes inside the ship, scales stage pacing by <paramref name="paceMultiplier"/>, and
        /// invokes <see cref="IBoiledOneHaunt.TryBeginKill"/> at the end of Stage 4's reckoning lead-in.
        /// </summary>
        public BoiledOneExhaustionEvents Advance(float deltaSeconds, IBoiledOneHaunt haunt,
            in BoiledOneExhaustionSettings settings, float paceMultiplier = 1f, bool inLockableRoom = false)
        {
            BoiledOnePhase phase = haunt.Phase;
            PlayerControllerB target = haunt.Target;
            ObserveHaunt(phase, target);

            if (phase != BoiledOnePhase.Haunting || target == null)
                return BoiledOneExhaustionEvents.None;

            if (haunt.TargetInShip)
            {
                // Escaping into the ship during Stage 4's brief reckoning warning cancels the pending
                // execution cleanly and returns to the Stage 4 grace beat instead of insta-killing later.
                if (_stage == BoiledOneEscalationStage.ExecutionPending)
                {
                    _stage = BoiledOneEscalationStage.NightmareRoom;
                    _stageElapsed = 0f;
                    _reckoningElapsed = 0f;
                }

                return BoiledOneExhaustionEvents.None;
            }

            float dt = deltaSeconds > 0f
                ? Math.Min(deltaSeconds, BoiledOneExhaustionTuning.MaxDeltaSecondsPerAdvance)
                : 0f;
            float pace = paceMultiplier > 0f ? paceMultiplier : 0f;
            float scaledDt = dt * pace;

            switch (_stage)
            {
                case BoiledOneEscalationStage.Buildup:
                    return AdvanceBuildup(scaledDt, in settings);
                case BoiledOneEscalationStage.Omen:
                    return AdvanceOmen(scaledDt, in settings);
                case BoiledOneEscalationStage.VoiceSighting:
                    return AdvanceVoiceSighting(dt, scaledDt, inLockableRoom, in settings);
                case BoiledOneEscalationStage.NightmareRoom:
                    return AdvanceNightmareRoom(scaledDt, in settings);
                case BoiledOneEscalationStage.ExecutionPending:
                    return AdvanceExecutionPending(dt, haunt, in settings);
                default:
                    return BoiledOneExhaustionEvents.None;
            }
        }

        private BoiledOneExhaustionEvents AdvanceBuildup(float scaledDt, in BoiledOneExhaustionSettings settings)
        {
            _stageElapsed += scaledDt;
            if (_stageElapsed < StageDurationSeconds(BoiledOneEscalationStage.Buildup, settings.StageIntervalSeconds))
                return BoiledOneExhaustionEvents.None;

            _stage = BoiledOneEscalationStage.Omen;
            _stageElapsed = 0f;
            // Stage 1 — Omen: Trumpets only; no voice line, no physical manifestation.
            return settings.HornAndDim ? BoiledOneExhaustionEvents.HornAndDim : BoiledOneExhaustionEvents.None;
        }

        private BoiledOneExhaustionEvents AdvanceOmen(float scaledDt, in BoiledOneExhaustionSettings settings)
        {
            _stageElapsed += scaledDt;
            if (_stageElapsed < StageDurationSeconds(BoiledOneEscalationStage.Omen, settings.StageIntervalSeconds))
                return BoiledOneExhaustionEvents.None;

            _stage = BoiledOneEscalationStage.VoiceSighting;
            _stageElapsed = 0f;
            // Stage 2 — Voice + Brief Sighting (6-12 m manifestation, dwell + look-accelerated vanish).
            BoiledOneExhaustionEvents events = BoiledOneExhaustionEvents.SightingManifest;
            if (settings.HornAndDim)
                events |= BoiledOneExhaustionEvents.HornAndDim;
            if (TryConsumeVoiceLine(in settings))
                events |= BoiledOneExhaustionEvents.Whisper;
            return events;
        }

        private BoiledOneExhaustionEvents AdvanceVoiceSighting(float rawDt, float scaledDt, bool inLockableRoom,
            in BoiledOneExhaustionSettings settings)
        {
            float threshold = StageDurationSeconds(BoiledOneEscalationStage.VoiceSighting, settings.StageIntervalSeconds);
            if (_stageElapsed < threshold)
            {
                _stageElapsed += scaledDt;
                if (_stageElapsed < threshold)
                    return BoiledOneExhaustionEvents.None;
            }

            if (settings.ScareFlash && settings.PreferLockableRoom && !inLockableRoom)
            {
                float waitLimit = Math.Max(0f, settings.ScareFlashRoomWaitSeconds);
                if (_roomWaitElapsed < waitLimit)
                {
                    _roomWaitElapsed += rawDt;
                    if (_roomWaitElapsed < waitLimit)
                        return BoiledOneExhaustionEvents.None;
                }
            }

            _stage = BoiledOneEscalationStage.NightmareRoom;
            _stageElapsed = 0f;
            _roomWaitElapsed = 0f;
            // Stage 3 — Room Lockdown Nightmare (+ Trumpets + 2nd capped voice line).
            BoiledOneExhaustionEvents events = BoiledOneExhaustionEvents.None;
            if (settings.ScareFlash)
                events |= BoiledOneExhaustionEvents.ScareFlash;
            if (settings.HornAndDim)
                events |= BoiledOneExhaustionEvents.HornAndDim;
            if (TryConsumeVoiceLine(in settings))
                events |= BoiledOneExhaustionEvents.Whisper;
            return events;
        }

        private BoiledOneExhaustionEvents AdvanceNightmareRoom(float scaledDt, in BoiledOneExhaustionSettings settings)
        {
            _stageElapsed += scaledDt;
            if (_stageElapsed < StageDurationSeconds(BoiledOneEscalationStage.NightmareRoom, settings.StageIntervalSeconds))
                return BoiledOneExhaustionEvents.None;

            _stageElapsed = 0f;
            if (!settings.KillEnabled)
            {
                // Non-lethal haunt: manifests a brief omen sighting and cycles back to Stage 1 buildup
                // while preserving the strict <= 2 voice-line cap for the haunt.
                _stage = BoiledOneEscalationStage.Buildup;
                BoiledOneExhaustionEvents cycleEvents = BoiledOneExhaustionEvents.SightingManifest;
                if (settings.HornAndDim)
                    cycleEvents |= BoiledOneExhaustionEvents.HornAndDim;
                return cycleEvents;
            }

            // Stage 4 — Final Reckoning: brief warning trumpet + manifestation flash leading into VictimHold.
            _stage = BoiledOneEscalationStage.ExecutionPending;
            _reckoningElapsed = 0f;
            BoiledOneExhaustionEvents events = BoiledOneExhaustionEvents.ReckoningManifest
                | BoiledOneExhaustionEvents.ReckoningFlash;
            if (settings.HornAndDim)
                events |= BoiledOneExhaustionEvents.HornAndDim;
            return events;
        }

        private BoiledOneExhaustionEvents AdvanceExecutionPending(float rawDt, IBoiledOneHaunt haunt,
            in BoiledOneExhaustionSettings settings)
        {
            if (!settings.KillEnabled)
            {
                _stage = BoiledOneEscalationStage.Buildup;
                _stageElapsed = 0f;
                _reckoningElapsed = 0f;
                return BoiledOneExhaustionEvents.DismissManifest;
            }

            _reckoningElapsed += rawDt;
            if (_reckoningElapsed >= BoiledOneExhaustionTuning.Stage4ReckoningLeadSeconds
                && haunt.TryBeginKill(BoiledOneKillTrigger.Exhaustion))
            {
                ResetForNewHaunt();
            }

            return BoiledOneExhaustionEvents.None;
        }

        private bool TryConsumeVoiceLine(in BoiledOneExhaustionSettings settings)
        {
            if (!settings.Whisper || _voiceLinesUsed >= BoiledOneExhaustionTuning.MaxVoiceLinesPerHaunt)
                return false;

            _voiceLinesUsed++;
            return true;
        }

        private void ObserveHaunt(BoiledOnePhase phase, PlayerControllerB target)
        {
            bool leftKilling = _seenPhase == BoiledOnePhase.Killing && phase != BoiledOnePhase.Killing;
            bool lostTarget = !ReferenceEquals(_seenTarget, null) && !ReferenceEquals(_seenTarget, target);
            bool inactive = phase == BoiledOnePhase.Dormant || phase == BoiledOnePhase.Resting;
            _seenPhase = phase;
            _seenTarget = target;

            if (leftKilling || lostTarget || inactive)
                ResetForNewHaunt();
        }

        private void ResetForNewHaunt()
        {
            _stage = BoiledOneEscalationStage.Buildup;
            _stageElapsed = 0f;
            _roomWaitElapsed = 0f;
            _reckoningElapsed = 0f;
            _voiceLinesUsed = 0;
        }
    }

    /// <summary>The Unity-free rules the host and the target's machine apply around the escalation model.</summary>
    internal static class BoiledOneExhaustionRules
    {
        /// <summary>
        /// Whether another player slows the target's escalation pacing: not the target, controlled,
        /// not dead, and strictly closer than <see cref="BoiledOneExhaustionTuning.TeammateRadiusMetres"/>.
        /// Walls are ignored and a player in the ship counts. The distance test is vanilla's
        /// NearOtherPlayers (PlayerControllerB.cs:7400-7409), on squared metres.
        /// </summary>
        public static bool CountsAsTeammate(bool isTarget, bool isControlled, bool isDead, float distanceSquared)
        {
            const float radius = BoiledOneExhaustionTuning.TeammateRadiusMetres;
            return !isTarget && isControlled && !isDead && distanceSquared < radius * radius;
        }

        /// <summary>
        /// The vanilla fear the target's machine jumps to for the scares that started: the highest
        /// level among them, 0 when none did (the caller then makes no call).
        /// </summary>
        public static float FearLevel(BoiledOneExhaustionEvents events)
        {
            float level = 0f;
            if ((events & BoiledOneExhaustionEvents.HornAndDim) != 0)
                level = Math.Max(level, BoiledOneExhaustionTuning.FearHornAndDim);
            if ((events & BoiledOneExhaustionEvents.Whisper) != 0)
                level = Math.Max(level, BoiledOneExhaustionTuning.FearWhisper);
            if ((events & BoiledOneExhaustionEvents.ReckoningFlash) != 0)
                level = Math.Max(level, BoiledOneExhaustionTuning.FearReckoning);
            if ((events & BoiledOneExhaustionEvents.ScareFlash) != 0)
                level = Math.Max(level, BoiledOneExhaustionTuning.FearScareFlash);
            return level;
        }
    }
}

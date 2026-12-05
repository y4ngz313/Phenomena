using System;

namespace Y4NGZAnklager
{
    /// <summary>The two blasts.</summary>
    internal enum AnklagerBlastKind : byte
    {
        /// <summary>Fired from the hunt of a furious accused.</summary>
        Quick,
        /// <summary>The end of Final Judgement.</summary>
        Judgement,
    }

    /// <summary>Where a blast is: charging, holding (the last chance to reach cover), releasing, or over.</summary>
    internal enum AnklagerBlastPhase : byte
    {
        Charge,
        Hold,
        Release,
        Finished,
    }

    /// <summary>The moments one step of a blast crossed, in the order they happen.</summary>
    [Flags]
    internal enum AnklagerBlastEvents : byte
    {
        None = 0,
        HoldBegins = 1,
        ReleaseBegins = 2,
        Fire = 4,
        Finished = 8,
    }

    /// <summary>
    /// Every number of one blast. The charge and the hold come from the Final Judgement settings; the quick blast
    /// takes 0.6 of the charge and half of the hold. The release clip fires at 12 % of its length. The cooldown
    /// starts when the release clip ends and the half-speed period when the recover clip ends.
    /// </summary>
    internal readonly struct AnklagerBlastTimes
    {
        /// <summary>Length of the <c>charge</c> clip at speed 1; the charge plays it over its own length.</summary>
        internal const float ChargeClipSeconds = 2.5f;
        /// <summary>Length of the <c>release</c> clip, played at speed 1.</summary>
        internal const float ReleaseClipSeconds = 0.8f;
        /// <summary>Length of the <c>recover</c> clip at speed 1.</summary>
        internal const float RecoverClipSeconds = 2.4f;
        /// <summary>The blast leaves at this share of the release clip.</summary>
        internal const float FireAtReleaseShare = 0.12f;
        internal const float QuickChargeShare = 0.6f;
        internal const float QuickHoldShare = 0.5f;
        internal const float JudgementCooldownFactor = 1.3f;
        /// <summary>The recover clip's pace and the half-speed period scale with this; Final Judgement's is 1.</summary>
        internal const float QuickRecoverScale = 0.6f;
        internal const float SlowedSecondsAtScaleOne = 2.5f;
        /// <summary>Seconds from the start of the release clip to the blast.</summary>
        internal const float FireSeconds = ReleaseClipSeconds * FireAtReleaseShare;

        private const float MinPlayedSeconds = 0.01f;
        private const float MinRecoverScale = 0.3f;
        private const float RecoverPace = 0.8f;
        private const float ChargeGlowFrom = 0.35f;
        private const float ChargeJudgementShare = 0.85f;

        internal readonly AnklagerBlastKind Kind;
        internal readonly float ChargeSeconds;
        /// <summary>The escape window between the end of the charge and the release.</summary>
        internal readonly float HoldSeconds;
        /// <summary>Seconds from the end of the release clip until the next blast may begin.</summary>
        internal readonly float CooldownSeconds;
        internal readonly float DamageMultiplier;

        /// <param name="judgementChargeSeconds"><c>[Judgement] JudgementChargeSeconds</c>.</param>
        /// <param name="judgementEscapeSeconds"><c>[Judgement] JudgementEscapeSeconds</c>.</param>
        /// <param name="cooldownSeconds"><c>[Judgement] BlastCooldownSeconds</c>, the quick blast's.</param>
        /// <param name="quickDamageMultiplier"><c>[Judgement] EnragedDamageMultiplier</c>.</param>
        /// <param name="judgementDamageMultiplier"><c>[Judgement] JudgementDamageMultiplier</c>.</param>
        internal AnklagerBlastTimes(AnklagerBlastKind kind, float judgementChargeSeconds, float judgementEscapeSeconds,
            float cooldownSeconds, float quickDamageMultiplier, float judgementDamageMultiplier)
        {
            bool judgement = kind == AnklagerBlastKind.Judgement;
            Kind = kind;
            ChargeSeconds = Math.Max(MinPlayedSeconds, judgementChargeSeconds * (judgement ? 1f : QuickChargeShare));
            HoldSeconds = Math.Max(0f, judgementEscapeSeconds * (judgement ? 1f : QuickHoldShare));
            CooldownSeconds = Math.Max(0f, cooldownSeconds * (judgement ? JudgementCooldownFactor : 1f));
            DamageMultiplier = Math.Max(0f, judgement ? judgementDamageMultiplier : quickDamageMultiplier);
        }

        internal bool IsJudgement => Kind == AnklagerBlastKind.Judgement;

        /// <summary>Seconds from the start of the charge to the end of the hold.</summary>
        internal float ReleaseAt => ChargeSeconds + HoldSeconds;

        /// <summary>Seconds from the start of the charge to the blast; the snapshot's charge length.</summary>
        internal float FireAt => ReleaseAt + FireSeconds;

        /// <summary>Seconds from the start of the charge to the end of the release clip.</summary>
        internal float FinishedAt => ReleaseAt + ReleaseClipSeconds;

        /// <summary>Speed of the <c>charge</c> clip so that it ends with the charge.</summary>
        internal float ChargeClipSpeed => ChargeClipSeconds / ChargeSeconds;

        /// <summary>Seconds of the release clip left after the blast; the recovery plays them before the recover clip.</summary>
        internal float ReleaseTailSeconds => ReleaseClipSeconds - FireSeconds;

        internal float RecoverScale => IsJudgement ? 1f : QuickRecoverScale;

        internal float RecoverClipSpeed => RecoverPace / Math.Max(RecoverScale, MinRecoverScale);

        /// <summary>How long the recover clip runs at <see cref="RecoverClipSpeed"/>.</summary>
        internal float RecoverSeconds => RecoverClipSeconds / RecoverClipSpeed;

        /// <summary>How long the Anklager moves at half speed once it has recovered.</summary>
        internal float SlowedSeconds => SlowedSecondsAtScaleOne * RecoverScale;

        /// <summary>Size and brightness of the blast's burst.</summary>
        internal float BurstScale => IsJudgement ? 1.6f : 1f;

        /// <summary>The flash strength factor of <see cref="AnklagerJudgementRules.FlashStrength"/>.</summary>
        internal float FlashFactor => IsJudgement ? 1.2f : 0.9f;

        internal float BlastPitch => IsJudgement ? 0.85f : 1f;

        /// <summary>The charge sound plays faster for a shorter charge: 2.7 / charge, between 0.6 and 2.</summary>
        internal float ChargePitch => Math.Min(2f, Math.Max(0.6f, (float)Math.Round(270f / ChargeSeconds) / 100f));

        internal AnklagerBlastPhase PhaseAt(float elapsed)
        {
            if (elapsed < ChargeSeconds)
                return AnklagerBlastPhase.Charge;
            if (elapsed < ReleaseAt)
                return AnklagerBlastPhase.Hold;
            return elapsed < FinishedAt ? AnklagerBlastPhase.Release : AnklagerBlastPhase.Finished;
        }

        /// <summary>0 to 1: how far the judgement against the target has come; 0.85 at the end of the charge, 1 at the release.</summary>
        internal float JudgementProgress(float elapsed)
        {
            if (elapsed < ChargeSeconds)
                return ChargeJudgementShare * Share(elapsed, ChargeSeconds);

            return elapsed < ReleaseAt
                ? ChargeJudgementShare + (1f - ChargeJudgementShare) * Share(elapsed - ChargeSeconds, HoldSeconds)
                : 1f;
        }

        /// <summary>The head's glow: from 0.35 to 1 over the charge, then 1.</summary>
        internal float Glow(float elapsed)
        {
            return elapsed < ChargeSeconds ? ChargeGlowFrom + (1f - ChargeGlowFrom) * Share(elapsed, ChargeSeconds) : 1f;
        }

        private static float Share(float part, float whole)
        {
            return whole <= 0f ? 1f : Math.Min(1f, Math.Max(0f, part / whole));
        }
    }

    /// <summary>One blast from the start of its charge to the end of its release clip, stepped by the host's frames.</summary>
    internal sealed class AnklagerBlastSequence
    {
        private float _elapsed;

        internal AnklagerBlastTimes Times { get; private set; }

        /// <summary>Starts a new blast at the start of its charge.</summary>
        internal void Begin(in AnklagerBlastTimes times)
        {
            Times = times;
            _elapsed = 0f;
        }

        internal float Elapsed => _elapsed;

        internal AnklagerBlastPhase Phase => Times.PhaseAt(_elapsed);

        internal bool Fired => _elapsed >= Times.FireAt;

        /// <summary>Moves on by <paramref name="dt"/> seconds; a long step reports every moment it crossed.</summary>
        internal AnklagerBlastEvents Advance(float dt)
        {
            float before = _elapsed;
            if (before >= Times.FinishedAt)
                return AnklagerBlastEvents.None;

            _elapsed = before + Math.Max(0f, dt);
            AnklagerBlastEvents events = AnklagerBlastEvents.None;
            if (Crossed(before, _elapsed, Times.ChargeSeconds))
                events |= AnklagerBlastEvents.HoldBegins;
            if (Crossed(before, _elapsed, Times.ReleaseAt))
                events |= AnklagerBlastEvents.ReleaseBegins;
            if (Crossed(before, _elapsed, Times.FireAt))
                events |= AnklagerBlastEvents.Fire;
            if (Crossed(before, _elapsed, Times.FinishedAt))
                events |= AnklagerBlastEvents.Finished;
            return events;
        }

        private static bool Crossed(float before, float after, float mark) => before < mark && after >= mark;
    }

    /// <summary>The moments of a recovery, in the order they happen.</summary>
    [Flags]
    internal enum AnklagerRecoveryEvents : byte
    {
        None = 0,
        /// <summary>The release clip ended: the cooldown runs from <see cref="AnklagerRecoverySequence.ReleaseEndedAt"/> and the recover clip starts.</summary>
        ReleaseEnds = 1,
        Finished = 2,
    }

    /// <summary>
    /// The recovery after a blast, on the host's clock: the rest of the release clip, counted from the moment the
    /// blast was due, then the whole recover clip from the moment it starts. It needs nothing of its subject, so it
    /// always ends.
    /// </summary>
    internal sealed class AnklagerRecoverySequence
    {
        private double _recoverEndsAt;
        private bool _released;
        private bool _finished;

        internal AnklagerBlastTimes Times { get; private set; }

        /// <summary>Host time at which the release clip ends, or ended.</summary>
        internal double ReleaseEndedAt { get; private set; }

        /// <summary>After a blast that was due at <paramref name="firedAt"/>.</summary>
        internal void BeginAfterBlast(in AnklagerBlastTimes times, double firedAt) => Begin(times, firedAt + times.ReleaseTailSeconds);

        /// <summary>Without a blast before it: the recover clip starts at the first step.</summary>
        internal void BeginRecover(in AnklagerBlastTimes times, double now) => Begin(times, now);

        /// <summary>Moves on to <paramref name="now"/>; once finished, every later step reports Finished again.</summary>
        internal AnklagerRecoveryEvents Advance(double now)
        {
            if (_finished)
                return AnklagerRecoveryEvents.Finished;

            AnklagerRecoveryEvents events = AnklagerRecoveryEvents.None;
            if (!_released)
            {
                if (now < ReleaseEndedAt)
                    return events;

                _released = true;
                _recoverEndsAt = now + Times.RecoverSeconds;
                events |= AnklagerRecoveryEvents.ReleaseEnds;
            }

            if (now >= _recoverEndsAt)
            {
                _finished = true;
                events |= AnklagerRecoveryEvents.Finished;
            }

            return events;
        }

        internal bool Released => _released;

        private void Begin(in AnklagerBlastTimes times, double releaseEndsAt)
        {
            Times = times;
            ReleaseEndedAt = releaseEndsAt;
            _released = false;
            _finished = false;
        }
    }
}

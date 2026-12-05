using System;

namespace Y4NGZLocust
{
    /// <summary>Current phase of a server-driven procedural needle attack.</summary>
    internal enum HuntAttackPhase : byte
    {
        Idle = 0,
        Windup = 1,
        ActiveSwing = 2,
        FollowThroughWhiff = 3,
        ImpaledLift = 4,
        PostRelease = 5,
    }

    /// <summary>One-shot server lifecycle event produced by <see cref="HuntAttackStateMachine"/>.</summary>
    internal enum HuntAttackEvent : byte
    {
        None = 0,
        ReleaseFling = 1,
        FinishWhiff = 2,
        FinishKill = 3,
        AbortDrop = 4,
        AbortClean = 5,
    }

    /// <summary>
    /// Pure server-side rules and lifecycle state machine for The Locust's procedural needle-impale attacks.
    /// Zero Unity/NGO dependencies so <c>tests/LocustHuntRegression</c> verifies initiation, wind-up vs
    /// committed facing lock, active hit window edges, whiff/kill/stun/disconnect transitions and cooldowns.
    /// </summary>
    internal static class HuntAttackRules
    {
        /// <summary>Unscaled horizontal initiation reach beyond <see cref="HuntBody.BodyRadius"/> (total 2.362 m at scale 1.28).</summary>
        internal const float InitiateReachPastBody = 1.85f;

        /// <summary>Maximum vertical separation to initiate a standing strike (keeps Locust from swinging at another floor).</summary>
        internal const float StandingInitiateVerticalMax = 2.0f;

        /// <summary>Maximum vertical separation to initiate a crouched strike.</summary>
        internal const float CrouchedInitiateVerticalMax = 1.65f;

        /// <summary>Recovery cooldown after a dodged whiff before another swing can start.</summary>
        internal const float WhiffCooldownSeconds = 0.65f;

        /// <summary>Recovery cooldown after completing an impale fling before starting another swing.</summary>
        internal const float KillCooldownSeconds = 0.85f;

        /// <summary>Recovery cooldown after a stun or forced abort.</summary>
        internal const float AbortCooldownSeconds = 0.75f;

        /// <summary>Maximum seconds a machine waits for <c>DeadBodyInfo</c> to spawn after an impale kill RPC.</summary>
        internal const float MaxPendingBodyWaitSeconds = 1.5f;

        internal static float InitiateHorizontalReach(in HuntBody body)
        {
            return body.BodyRadius + InitiateReachPastBody;
        }

        internal static float InitiateVerticalReach(bool crouched, in HuntBody body)
        {
            float max = crouched ? CrouchedInitiateVerticalMax : StandingInitiateVerticalMax;
            return Math.Min(max, crouched ? body.CrouchHeight : body.StandHeight);
        }

        internal static bool CanInitiate(
            LocustState state,
            bool stunned,
            bool attackActive,
            float now,
            float nextAllowedAttackTime,
            bool crouched,
            bool targetAlive,
            bool targetTargetable,
            float horizontalDistance,
            float verticalDistance,
            in HuntBody body)
        {
            return (state == LocustState.Roam || state == LocustState.Chase)
                && !stunned
                && !attackActive
                && now >= nextAllowedAttackTime
                && targetAlive
                && targetTargetable
                && horizontalDistance >= 0f
                && verticalDistance >= 0f
                && horizontalDistance <= InitiateHorizontalReach(in body)
                && verticalDistance <= InitiateVerticalReach(crouched, in body);
        }

        /// <summary>True when <paramref name="elapsed"/> lies inside the wind-up tracking window [0, ActiveHitStartSeconds).</summary>
        internal static bool IsTrackingFacing(in HuntAttackSpec spec, float elapsed)
        {
            return elapsed >= 0f && elapsed < spec.ActiveHitStartSeconds;
        }

        /// <summary>True when <paramref name="elapsed"/> lies inside the active needle hitbox window [ActiveHitStartSeconds, ActiveHitEndSeconds].</summary>
        internal static bool IsActiveHitWindow(in HuntAttackSpec spec, float elapsed)
        {
            return elapsed >= spec.ActiveHitStartSeconds && elapsed <= spec.ActiveHitEndSeconds;
        }
    }

    /// <summary>
    /// Stateful server-side attack controller. Drives timing, facing-lock boundary, single-victim
    /// contact registration, release fling trigger, gentle stun/disconnect drop and post-attack cooldowns.
    /// </summary>
    internal sealed class HuntAttackStateMachine
    {
        private bool _active;
        private HuntAttackSpec _attack;
        private int _aimSlot = -1;
        private int _impaledSlot = -1;
        private float _elapsed;
        private HuntAttackPhase _phase;
        private float _nextAllowedAttackTime = float.NegativeInfinity;
        private HuntAttackKind _lastStandingAttack = HuntAttackKind.None;

        internal bool Active => _active;
        internal HuntAttackSpec Attack => _attack;
        internal int AimSlot => _aimSlot;
        internal int ImpaledSlot => _impaledSlot;
        internal float Elapsed => _elapsed;
        internal HuntAttackPhase Phase => _phase;
        internal float NextAllowedAttackTime => _nextAllowedAttackTime;
        internal HuntAttackKind LastStandingAttack => _lastStandingAttack;

        /// <summary>True only during wind-up, before the committed swing locks facing.</summary>
        internal bool IsTrackingFacing => _active && _phase == HuntAttackPhase.Windup && HuntAttackRules.IsTrackingFacing(in _attack, _elapsed);

        /// <summary>True only while active, no victim has been impaled yet, and elapsed is in [ActiveHitStartSeconds, ActiveHitEndSeconds].</summary>
        internal bool IsHitWindowOpen => _active && _impaledSlot < 0 && HuntAttackRules.IsActiveHitWindow(in _attack, _elapsed);

        /// <summary>True when a victim is currently pinned on the needle awaiting release.</summary>
        internal bool HasPinnedVictim => _active && _impaledSlot >= 0 && _phase == HuntAttackPhase.ImpaledLift;

        internal bool CanInitiate(
            LocustState state,
            bool stunned,
            float now,
            bool crouched,
            bool targetAlive,
            bool targetTargetable,
            float horizontalDistance,
            float verticalDistance,
            in HuntBody body)
        {
            return HuntAttackRules.CanInitiate(
                state,
                stunned,
                _active,
                now,
                _nextAllowedAttackTime,
                crouched,
                targetAlive,
                targetTargetable,
                horizontalDistance,
                verticalDistance,
                in body);
        }

        internal HuntAttackSpec Begin(bool crouched, int aimSlot, Func<int, int> nextInt)
        {
            HuntAttackKind kind = HuntAttackCatalog.Select(crouched, _lastStandingAttack, nextInt);
            HuntAttackSpec spec = HuntAttackCatalog.GetOrFallback(kind, crouched);
            if (!crouched && HuntAttackCatalog.IsStanding(spec.Kind))
                _lastStandingAttack = spec.Kind;

            _active = true;
            _attack = spec;
            _aimSlot = aimSlot;
            _impaledSlot = -1;
            _elapsed = 0f;
            _phase = HuntAttackPhase.Windup;
            return spec;
        }

        /// <summary>
        /// Registers the first (and only) victim contacted during the active strike window.
        /// Returns false if outside the active window, already impaled someone, or slot is invalid.
        /// </summary>
        internal bool TryRegisterContact(int victimSlot)
        {
            if (!IsHitWindowOpen || victimSlot < 0)
                return false;

            _impaledSlot = victimSlot;
            _phase = _elapsed >= _attack.ReleaseSeconds ? HuntAttackPhase.PostRelease : HuntAttackPhase.ImpaledLift;
            return true;
        }

        /// <summary>
        /// Advances the running attack by <paramref name="deltaTime"/>.
        /// <paramref name="aimVictimLostInWindup"/> aborts cleanly if the aimed player died or disconnected
        /// before the strike committed to its active swing.
        /// <paramref name="impaledBodyLost"/> aborts with a gentle drop if the impaled victim disconnected,
        /// vanished, or was gibbed before release.
        /// </summary>
        internal HuntAttackEvent Step(
            float deltaTime,
            float now,
            bool stunned,
            bool aimVictimLostInWindup,
            bool impaledBodyLost)
        {
            if (!_active)
                return HuntAttackEvent.None;

            if (stunned)
                return EndWithAbort(now, HuntAttackRules.AbortCooldownSeconds);

            if (deltaTime > 0f && !float.IsNaN(deltaTime) && !float.IsInfinity(deltaTime))
                _elapsed += deltaTime;

            if (_impaledSlot >= 0)
            {
                if (_phase == HuntAttackPhase.ImpaledLift)
                {
                    if (impaledBodyLost)
                        return EndWithAbort(now, HuntAttackRules.AbortCooldownSeconds);

                    if (_elapsed >= _attack.ReleaseSeconds)
                    {
                        _phase = HuntAttackPhase.PostRelease;
                        return HuntAttackEvent.ReleaseFling;
                    }
                }

                if (_elapsed >= _attack.ClipSeconds)
                {
                    ClearActive();
                    _nextAllowedAttackTime = now + HuntAttackRules.KillCooldownSeconds;
                    return HuntAttackEvent.FinishKill;
                }

                return HuntAttackEvent.None;
            }

            if (_elapsed < _attack.ActiveHitStartSeconds)
            {
                _phase = HuntAttackPhase.Windup;
                if (aimVictimLostInWindup)
                    return EndWithAbort(now, HuntAttackRules.AbortCooldownSeconds);
                return HuntAttackEvent.None;
            }

            _phase = _elapsed <= _attack.ActiveHitEndSeconds
                ? HuntAttackPhase.ActiveSwing
                : HuntAttackPhase.FollowThroughWhiff;

            if (_elapsed >= _attack.ClipSeconds)
            {
                ClearActive();
                _nextAllowedAttackTime = now + HuntAttackRules.WhiffCooldownSeconds;
                return HuntAttackEvent.FinishWhiff;
            }

            return HuntAttackEvent.None;
        }

        /// <summary>Forcibly ends an active attack (e.g. external state change, despawn, round reset).</summary>
        internal HuntAttackEvent ForceAbort(float now)
        {
            if (!_active)
                return HuntAttackEvent.None;
            return EndWithAbort(now, HuntAttackRules.AbortCooldownSeconds);
        }

        internal void Reset()
        {
            ClearActive();
            _nextAllowedAttackTime = float.NegativeInfinity;
            _lastStandingAttack = HuntAttackKind.None;
        }

        private HuntAttackEvent EndWithAbort(float now, float cooldown)
        {
            bool wasPinned = HasPinnedVictim;
            ClearActive();
            _nextAllowedAttackTime = now + cooldown;
            return wasPinned ? HuntAttackEvent.AbortDrop : HuntAttackEvent.AbortClean;
        }

        private void ClearActive()
        {
            _active = false;
            _attack = default;
            _aimSlot = -1;
            _impaledSlot = -1;
            _elapsed = 0f;
            _phase = HuntAttackPhase.Idle;
        }
    }
}

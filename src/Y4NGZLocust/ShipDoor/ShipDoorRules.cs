using System;
using Y4NGZLocust.Broadcast;
using Y4NGZLocust.Emergence;

namespace Y4NGZLocust.ShipDoor
{
    internal enum ShipDoorStage : byte
    {
        Idle = 0,
        Flashing = 1,
        Sequence = 2,
        Emerging = 3,
        Done = 4,
        Aborted = 5,
    }

    internal enum ShipDoorRule : byte { None = 0, NobodyNearTv = 1, NobodyInside = 2, AllTvsOff = 3 }

    internal enum ShipFlashOutcome : byte { Continue = 0, ClearedByPowerOff = 1, Cancelled = 2, CommitSequence = 3 }

    // Host config, sanitised once.
    internal readonly struct ShipDoorSettings
    {
        internal const float MaxSeconds = 3600f;
        internal const float DefaultAllTvsOffShipProbeSeconds = 25f;
        internal const float DefaultShipFlashingEmergeSeconds = 18f;
        internal const float DefaultShipOffClearSeconds = 5f;
        internal const float DefaultShipProbeCooldownSeconds = 45f;
        internal const float MinFlashingEmergeSeconds = 3f;
        internal const float MaxFlashingEmergeSeconds = 300f;
        internal const float MinOffClearSeconds = 1f;
        internal const float MaxOffClearSeconds = 60f;
        internal const float MaxProbeCooldownSeconds = 600f;
        // Charge fills slightly faster while a living player is inside the ship near the monitors.
        internal const float InShipChargeMultiplier = 1.25f;
        // Charge drains quickly when the ship monitor is powered off during Flashing.
        internal const float FlashOffDecayPerSecond = 0.25f;

        internal bool Enabled { get; }
        internal float NobodyNearTvSeconds { get; }
        internal float NobodyInsideSeconds { get; }
        internal float AllTvsOffShipProbeSeconds { get; }
        internal float ShipFlashingEmergeSeconds { get; }
        internal float ShipOffClearSeconds { get; }
        internal float ShipProbeCooldownSeconds { get; }

        private ShipDoorSettings(bool enabled, float nobodyNearTvSeconds, float nobodyInsideSeconds,
            float allTvsOffShipProbeSeconds, float shipFlashingEmergeSeconds, float shipOffClearSeconds,
            float shipProbeCooldownSeconds)
        {
            Enabled = enabled;
            NobodyNearTvSeconds = nobodyNearTvSeconds;
            NobodyInsideSeconds = nobodyInsideSeconds;
            AllTvsOffShipProbeSeconds = allTvsOffShipProbeSeconds;
            ShipFlashingEmergeSeconds = shipFlashingEmergeSeconds;
            ShipOffClearSeconds = shipOffClearSeconds;
            ShipProbeCooldownSeconds = shipProbeCooldownSeconds;
        }

        internal static ShipDoorSettings Create(bool enabled, float nobodyNearTvSeconds, float nobodyInsideSeconds,
            float allTvsOffShipProbeSeconds = DefaultAllTvsOffShipProbeSeconds,
            float shipFlashingEmergeSeconds = DefaultShipFlashingEmergeSeconds,
            float shipOffClearSeconds = DefaultShipOffClearSeconds,
            float shipProbeCooldownSeconds = DefaultShipProbeCooldownSeconds)
        {
            return new ShipDoorSettings(
                enabled,
                SanitiseOptional(nobodyNearTvSeconds, MaxSeconds),
                SanitiseOptional(nobodyInsideSeconds, MaxSeconds),
                SanitiseOptional(allTvsOffShipProbeSeconds, MaxSeconds),
                SanitisePositive(shipFlashingEmergeSeconds, DefaultShipFlashingEmergeSeconds, MinFlashingEmergeSeconds, MaxFlashingEmergeSeconds),
                SanitisePositive(shipOffClearSeconds, DefaultShipOffClearSeconds, MinOffClearSeconds, MaxOffClearSeconds),
                SanitiseOptional(shipProbeCooldownSeconds, MaxProbeCooldownSeconds));
        }

        private static float SanitiseOptional(float seconds, float max)
        {
            if (float.IsNaN(seconds) || seconds < 0f)
                return 0f;

            return Math.Min(seconds, max);
        }

        private static float SanitisePositive(float seconds, float fallback, float min, float max)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds))
                return fallback;

            return Math.Max(min, Math.Min(seconds, max));
        }
    }

    // Server-only trigger clocks of one Locust; default is "not started".
    internal struct ShipDoorClock
    {
        public bool Started;              // set by the first evaluation in On or Off
        public double NearTvSince;        // server time of the last near sample, or of the first evaluation
        public bool NobodyInsideRunning;
        public double NobodyInsideSince;
        public bool AllTvsOffRunning;
        public double AllTvsOffSince;
        public double ProbeCooldownUntil; // server time before which another Flashing probe cannot start
    }

    // Server-only state while ShipDoorStage == Flashing.
    internal struct ShipFlashState
    {
        public float Charge;            // 0..1 toward committed Sequence
        public float MonitorOffSeconds; // continuous seconds monitor remained powered OFF
        public bool MonitorOff;
    }

    // One host Idle evaluation, read every frame after BroadcastRules.Advance.
    internal struct ShipDoorInputs
    {
        public BroadcastPhase Phase;      // the phase after Advance
        public bool Landed;               // ShipDoorRules.Landed(...)
        public bool Available;            // monitors not held by another Locust
        public bool Near;                 // a living player near any facility TV this sample
        public bool MonitorOff;           // ship mapScreen.currentCameraDisabled (or screen missing)
        public int Living;                // players controlled and not dead
        public int LivingInside;          // living players inside the facility
        public int LivingInShip;          // living players inside the ship (isInHangarShipRoom)
        public double Now;                // server time
    }

    // One host Flashing evaluation.
    internal struct ShipFlashInputs
    {
        public bool Landed;
        public bool Dead;
        public bool MonitorOff;           // ship mapScreen.currentCameraDisabled (or screen missing)
        public int Living;
        public int LivingInShip;
        public float DeltaSeconds;
        public double Now;
    }

    internal static class ShipDoorRules
    {
        internal static bool Landed(bool shipHasLanded, bool shipIsLeaving, bool inShipPhase)
            => shipHasLanded && !shipIsLeaving && !inShipPhase;

        /// <summary>Whether the ship door evaluates triggers in this broadcast phase: On or Off.</summary>
        internal static bool Evaluates(BroadcastPhase phase) => phase == BroadcastPhase.On || phase == BroadcastPhase.Off;

        /// <summary>Whether this stage currently holds the exclusive ship monitor slot.</summary>
        internal static bool HoldsShipDoor(ShipDoorStage stage)
            => stage == ShipDoorStage.Flashing || stage == ShipDoorStage.Sequence || stage == ShipDoorStage.Emerging;

        /// <summary>Advances the Idle trigger clocks and returns the rule that begins Flashing now, or None.</summary>
        internal static ShipDoorRule Tick(ref ShipDoorClock clock, in ShipDoorInputs input, in ShipDoorSettings settings)
        {
            if (!Evaluates(input.Phase))
                return ShipDoorRule.None;

            if (!clock.Started)
            {
                clock.Started = true;
                clock.NearTvSince = input.Now;
            }

            if (input.Near)
                clock.NearTvSince = input.Now;

            if (input.Living > 0 && input.LivingInside == 0)
            {
                if (!clock.NobodyInsideRunning)
                {
                    clock.NobodyInsideRunning = true;
                    clock.NobodyInsideSince = input.Now;
                }
            }
            else
            {
                clock.NobodyInsideRunning = false;
            }

            if (input.Phase == BroadcastPhase.Off && input.LivingInShip > 0)
            {
                if (!clock.AllTvsOffRunning)
                {
                    clock.AllTvsOffRunning = true;
                    clock.AllTvsOffSince = input.Now;
                }
            }
            else
            {
                clock.AllTvsOffRunning = false;
            }

            // Never enter Flashing when disabled, unavailable, not landed, nobody living, on probe cooldown,
            // or while the ship monitor is already powered OFF (D12 strict power-ON rule).
            if (!(settings.Enabled && input.Available && input.Landed && input.Living > 0))
                return ShipDoorRule.None;

            if (input.Now < clock.ProbeCooldownUntil || input.MonitorOff)
                return ShipDoorRule.None;

            if (settings.NobodyNearTvSeconds > 0f && input.Now - clock.NearTvSince >= settings.NobodyNearTvSeconds)
                return ShipDoorRule.NobodyNearTv;

            if (settings.NobodyInsideSeconds > 0f && clock.NobodyInsideRunning && input.Now - clock.NobodyInsideSince >= settings.NobodyInsideSeconds)
                return ShipDoorRule.NobodyInside;

            if (settings.AllTvsOffShipProbeSeconds > 0f && clock.AllTvsOffRunning && input.Now - clock.AllTvsOffSince >= settings.AllTvsOffShipProbeSeconds)
                return ShipDoorRule.AllTvsOff;

            return ShipDoorRule.None;
        }

        /// <summary>
        /// Advances the Flashing warning phase on the server. Leaving the ship monitor powered ON builds charge
        /// toward Sequence; powering it OFF pauses/decays charge and clears Flashing back to Idle with a cooldown
        /// once the monitor remains OFF for <see cref="ShipDoorSettings.ShipOffClearSeconds"/>.
        /// </summary>
        internal static ShipFlashOutcome TickFlashing(ref ShipFlashState flash, ref ShipDoorClock clock,
            in ShipFlashInputs input, in ShipDoorSettings settings)
        {
            if (!input.Landed || input.Dead || input.Living <= 0)
            {
                flash = default;
                return ShipFlashOutcome.Cancelled;
            }

            float dt = input.DeltaSeconds > 0f && !float.IsNaN(input.DeltaSeconds) && !float.IsInfinity(input.DeltaSeconds)
                ? input.DeltaSeconds
                : 0f;
            flash.MonitorOff = input.MonitorOff;

            if (input.MonitorOff)
            {
                flash.Charge = Math.Max(0f, flash.Charge - ShipDoorSettings.FlashOffDecayPerSecond * dt);
                flash.MonitorOffSeconds += dt;
                if (flash.MonitorOffSeconds >= settings.ShipOffClearSeconds)
                {
                    clock.Started = true;
                    clock.NearTvSince = input.Now;
                    clock.NobodyInsideRunning = false;
                    clock.AllTvsOffRunning = false;
                    clock.ProbeCooldownUntil = input.Now + settings.ShipProbeCooldownSeconds;
                    flash = default;
                    return ShipFlashOutcome.ClearedByPowerOff;
                }

                return ShipFlashOutcome.Continue;
            }

            flash.MonitorOffSeconds = 0f;
            float rateMultiplier = input.LivingInShip > 0 ? ShipDoorSettings.InShipChargeMultiplier : 1f;
            flash.Charge = Math.Min(1f, flash.Charge + dt / settings.ShipFlashingEmergeSeconds * rateMultiplier);
            if (flash.Charge >= 1f)
            {
                flash.Charge = 1f;
                return ShipFlashOutcome.CommitSequence;
            }

            return ShipFlashOutcome.Continue;
        }

        /// <summary>Seconds the given rule's condition has held at now (0 for None or a stopped clock); for the log line.</summary>
        internal static double HeldSeconds(in ShipDoorClock clock, ShipDoorRule rule, double now)
        {
            switch (rule)
            {
                case ShipDoorRule.NobodyNearTv:
                    return clock.Started ? now - clock.NearTvSince : 0.0;
                case ShipDoorRule.NobodyInside:
                    return clock.NobodyInsideRunning ? now - clock.NobodyInsideSince : 0.0;
                case ShipDoorRule.AllTvsOff:
                    return clock.AllTvsOffRunning ? now - clock.AllTvsOffSince : 0.0;
                default:
                    return 0.0;
            }
        }

        /// <summary>Null when the way out is usable; else the first reason, in this order: "no ship map screen", "the map screen is not the vanilla monitor wall", "no NavMesh within reach of the standing spot".</summary>
        internal static string WayOutRefusal(bool screenFound, bool screenMatches, bool navMeshNear)
        {
            if (!screenFound) return "no ship map screen";
            if (!screenMatches) return "the map screen is not the vanilla monitor wall";
            if (!navMeshNear) return "no NavMesh within reach of the standing spot";
            return null;
        }

        /// <summary>Every machine applies SetEnemyOutside(true) once this is true: the ship door committed and its crawl-out has begun or ended.</summary>
        internal static bool Outside(ShipDoorStage stage, EmergenceStage emergence)
            => (stage == ShipDoorStage.Sequence || stage == ShipDoorStage.Emerging || stage == ShipDoorStage.Done)
                && emergence != EmergenceStage.None;
    }
}

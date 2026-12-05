using System;

namespace Y4NGZLocust.Broadcast
{
    internal enum BroadcastPhase : byte { Unplaced = 0, On = 1, Off = 2, Ready = 3, Broken = 4, Gone = 5 }

    internal enum TvPhase : byte { None = 0, On = 1, Off = 2, Broken = 3, Gone = 4 }

    internal enum ScreenState : byte { Dark = 0, Static = 1, Picture = 2, Broken = 3 }

    // Host config, sanitised once.
    internal sealed class BroadcastSettings
    {
        internal const int MaxTvSlots = 6;
        internal const int DefaultFacilityTvCount = 3;
        internal const float DefaultEmergeSeconds = 120f;
        internal const float DefaultReactivationMinSeconds = 35f;
        internal const float DefaultReactivationMaxSeconds = 65f;
        internal const float DefaultOffChargeDecayPerSecond = 0.004f;
        internal const float DefaultTvAudioMaxDistance = 36f;
        // Each additional active On TV adds +50% to the base charge rate (1 TV = 1.0x, 2 TVs = 1.5x, 3 TVs = 2.0x).
        internal const float MultiTvChargeStep = 0.5f;

        internal int FacilityTvCount { get; }
        internal float EmergeSeconds { get; }
        internal float WatchedMultiplier { get; }
        internal float ReactivationMinSeconds { get; }
        internal float ReactivationMaxSeconds { get; }
        internal float OffChargeDecayPerSecond { get; }

        private BroadcastSettings(int facilityTvCount, float emergeSeconds, float watchedMultiplier,
            float reactivationMinSeconds, float reactivationMaxSeconds, float offChargeDecayPerSecond)
        {
            FacilityTvCount = facilityTvCount;
            EmergeSeconds = emergeSeconds;
            WatchedMultiplier = watchedMultiplier;
            ReactivationMinSeconds = reactivationMinSeconds;
            ReactivationMaxSeconds = reactivationMaxSeconds;
            OffChargeDecayPerSecond = offChargeDecayPerSecond;
        }

        internal static BroadcastSettings Create(int facilityTvCount, float emergeSeconds, float watchedMultiplier,
            float reactivationMinSeconds, float reactivationMaxSeconds, float offChargeDecayPerSecond)
        {
            int tvCount = facilityTvCount < 1 ? 1 : (facilityTvCount > MaxTvSlots ? MaxTvSlots : facilityTvCount);
            float emerge = IsFinite(emergeSeconds) ? Math.Max(1f, emergeSeconds) : DefaultEmergeSeconds;
            float multiplier = IsFinite(watchedMultiplier) ? Math.Max(1f, watchedMultiplier) : 1f;
            float reactMin = IsFinite(reactivationMinSeconds) ? Math.Max(1f, reactivationMinSeconds) : DefaultReactivationMinSeconds;
            float reactMax = IsFinite(reactivationMaxSeconds) ? Math.Max(1f, reactivationMaxSeconds) : DefaultReactivationMaxSeconds;
            if (reactMin > reactMax)
            {
                float swap = reactMin;
                reactMin = reactMax;
                reactMax = swap;
            }

            float decay = IsFinite(offChargeDecayPerSecond) && offChargeDecayPerSecond > 0f
                ? Math.Min(1f, offChargeDecayPerSecond)
                : 0f;
            return new BroadcastSettings(tvCount, emerge, multiplier, reactMin, reactMax, decay);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    // Per-TV phase and start time stored inline inside BroadcastState (value struct, zero allocations).
    internal struct TvSlotState
    {
        public TvPhase Phase;
        public double PhaseStart;
    }

    // Server-side multi-TV broadcast state. Charge is shared across all TVs (0..1).
    internal struct BroadcastState
    {
        public BroadcastPhase Phase;
        public double PhaseStart;         // server time the overall phase began
        public float Charge;              // 0..1, server owned
        public int TvCount;               // 0..BroadcastSettings.MaxTvSlots
        public int SwitchOffs;            // total switch-offs used so far (unlimited; informational/logging)
        public int LastWokenTv;           // index of most recently woken On TV (-1 if none)
        public int LastSwitchedOffTv;     // index of most recently switched-off TV (-1 if none)
        public int EmergeTvIndex;         // TV chosen at Ready / broken at Broken (-1 if none)
        public double NextReactivationAt; // server time the next Off TV wakes On (Infinity when none Off)
        public TvSlotState Slot0;
        public TvSlotState Slot1;
        public TvSlotState Slot2;
        public TvSlotState Slot3;
        public TvSlotState Slot4;
        public TvSlotState Slot5;

        internal TvSlotState GetSlot(int index)
        {
            switch (index)
            {
                case 0: return Slot0;
                case 1: return Slot1;
                case 2: return Slot2;
                case 3: return Slot3;
                case 4: return Slot4;
                case 5: return Slot5;
                default: return default;
            }
        }

        internal void SetSlot(int index, TvSlotState slot)
        {
            switch (index)
            {
                case 0: Slot0 = slot; break;
                case 1: Slot1 = slot; break;
                case 2: Slot2 = slot; break;
                case 3: Slot3 = slot; break;
                case 4: Slot4 = slot; break;
                case 5: Slot5 = slot; break;
            }
        }

        internal TvPhase GetTvPhase(int index) => index >= 0 && index < TvCount ? GetSlot(index).Phase : TvPhase.None;

        internal double GetTvPhaseStart(int index) => index >= 0 && index < TvCount ? GetSlot(index).PhaseStart : 0.0;

        internal int CountInPhase(TvPhase phase)
        {
            int count = 0;
            for (int i = 0; i < TvCount; i++)
            {
                if (GetSlot(i).Phase == phase)
                    count++;
            }

            return count;
        }
    }

    internal static class BroadcastRules
    {
        internal const float StaticSeconds = 4f;         // each power-on shows static this long, then the picture
        internal const int StaticFrameCount = 12;
        internal const float StaticFrameRate = 12f;
        internal const float SpeechIntervalSeconds = 15f;
        internal const float SpeechTvStaggerSeconds = 5f;

        /// <summary>
        /// Starts a placed multi-TV broadcast: TV 0 begins On, TVs 1..N-1 begin Off, and the reactivation
        /// cooldown schedules when the next Off TV wakes (Infinity if only 1 TV was placed).
        /// </summary>
        internal static BroadcastState Begin(int tvCount, double now, double nextReactivationDelay, BroadcastSettings cfg)
        {
            int count = tvCount < 1 ? 1 : (tvCount > BroadcastSettings.MaxTvSlots ? BroadcastSettings.MaxTvSlots : tvCount);
            var s = new BroadcastState
            {
                Phase = BroadcastPhase.On,
                PhaseStart = now,
                Charge = 0f,
                TvCount = count,
                SwitchOffs = 0,
                LastWokenTv = 0,
                LastSwitchedOffTv = -1,
                EmergeTvIndex = -1,
                NextReactivationAt = count > 1 ? now + SanitiseDelay(nextReactivationDelay, cfg) : double.PositiveInfinity,
            };
            s.SetSlot(0, new TvSlotState { Phase = TvPhase.On, PhaseStart = now });
            for (int i = 1; i < count; i++)
                s.SetSlot(i, new TvSlotState { Phase = TvPhase.Off, PhaseStart = now });
            return s;
        }

        /// <summary>
        /// Advances shared charge and periodic TV reactivation on the server.
        /// While at least one TV is On, shared charge fills (faster with multiple On TVs or when any On TV is watched)
        /// until Ready. While ALL TVs are Off, shared charge never rises (pauses or gently decays) and facility emergence
        /// can never trigger. When the reactivation cooldown expires while any TV is Off, one Off TV wakes On (preferring
        /// a TV other than the most recently switched-off TV when N &gt; 1); the wake tick does not also add charge.
        /// </summary>
        internal static BroadcastState Advance(BroadcastState s, double now, float deltaSeconds, int watchedMask,
            BroadcastSettings cfg, int wakeRoll, double nextReactivationDelay)
        {
            if ((s.Phase != BroadcastPhase.On && s.Phase != BroadcastPhase.Off) || s.TvCount <= 0)
                return s;

            float dt = deltaSeconds > 0f && !float.IsNaN(deltaSeconds) && !float.IsInfinity(deltaSeconds) ? deltaSeconds : 0f;
            int onCount = s.CountInPhase(TvPhase.On);
            int offCount = s.CountInPhase(TvPhase.Off);

            if (onCount > 0)
            {
                bool watchedOn = AnyOnTvWatched(in s, watchedMask);
                float rate = ChargeRateMultiplier(onCount, watchedOn, cfg);
                s.Charge = Math.Min(1f, s.Charge + dt / cfg.EmergeSeconds * rate);
                if (s.Charge >= 1f)
                {
                    s.Charge = 1f;
                    s.Phase = BroadcastPhase.Ready;
                    s.PhaseStart = now;
                    s.EmergeTvIndex = PickEmergeTv(in s, watchedMask);
                    s.NextReactivationAt = double.PositiveInfinity;
                    return s;
                }
            }
            else if (cfg.OffChargeDecayPerSecond > 0f && dt > 0f)
            {
                s.Charge = Math.Max(0f, s.Charge - cfg.OffChargeDecayPerSecond * dt);
            }

            if (offCount > 0 && now >= s.NextReactivationAt)
            {
                int wake = PickTvToWake(in s, wakeRoll);
                if (wake >= 0)
                {
                    s.SetSlot(wake, new TvSlotState { Phase = TvPhase.On, PhaseStart = now });
                    s.LastWokenTv = wake;
                    if (s.Phase == BroadcastPhase.Off)
                    {
                        s.Phase = BroadcastPhase.On;
                        s.PhaseStart = now;
                    }

                    s.NextReactivationAt = offCount - 1 > 0
                        ? now + SanitiseDelay(nextReactivationDelay, cfg)
                        : double.PositiveInfinity;
                }
            }

            return s;
        }

        internal static float ChargeRateMultiplier(int onCount, bool watchedOn, BroadcastSettings cfg)
        {
            if (onCount <= 0)
                return 0f;

            float tvScale = 1f + BroadcastSettings.MultiTvChargeStep * (onCount - 1);
            return watchedOn ? tvScale * cfg.WatchedMultiplier : tvScale;
        }

        internal static bool AnyOnTvWatched(in BroadcastState s, int watchedMask)
        {
            for (int i = 0; i < s.TvCount; i++)
            {
                if (s.GetSlot(i).Phase == TvPhase.On && (watchedMask & (1 << i)) != 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Picks which Off TV to wake next. When more than one TV exists and another Off TV is available,
        /// prefers a TV different from <see cref="BroadcastState.LastSwitchedOffTv"/> so players patrol between TVs.
        /// </summary>
        internal static int PickTvToWake(in BroadcastState s, int roll)
        {
            int preferredCount = 0;
            for (int i = 0; i < s.TvCount; i++)
            {
                if (s.GetSlot(i).Phase == TvPhase.Off && i != s.LastSwitchedOffTv)
                    preferredCount++;
            }

            if (preferredCount > 0)
            {
                int pick = ((roll % preferredCount) + preferredCount) % preferredCount;
                for (int i = 0; i < s.TvCount; i++)
                {
                    if (s.GetSlot(i).Phase == TvPhase.Off && i != s.LastSwitchedOffTv && pick-- == 0)
                        return i;
                }
            }

            if (s.LastSwitchedOffTv >= 0 && s.LastSwitchedOffTv < s.TvCount
                && s.GetSlot(s.LastSwitchedOffTv).Phase == TvPhase.Off)
            {
                return s.LastSwitchedOffTv;
            }

            return -1;
        }

        /// <summary>
        /// Picks which On TV The Locust emerges from at full charge: prefers a watched On TV
        /// (breaking ties toward the most recently woken On TV), else the most recently woken On TV, else the first On TV.
        /// </summary>
        internal static int PickEmergeTv(in BroadcastState s, int watchedMask)
        {
            if (s.LastWokenTv >= 0 && s.LastWokenTv < s.TvCount
                && s.GetSlot(s.LastWokenTv).Phase == TvPhase.On
                && (watchedMask & (1 << s.LastWokenTv)) != 0)
            {
                return s.LastWokenTv;
            }

            for (int i = 0; i < s.TvCount; i++)
            {
                if (s.GetSlot(i).Phase == TvPhase.On && (watchedMask & (1 << i)) != 0)
                    return i;
            }

            if (s.LastWokenTv >= 0 && s.LastWokenTv < s.TvCount && s.GetSlot(s.LastWokenTv).Phase == TvPhase.On)
                return s.LastWokenTv;

            for (int i = 0; i < s.TvCount; i++)
            {
                if (s.GetSlot(i).Phase == TvPhase.On)
                    return i;
            }

            return PickFallbackTv(in s);
        }

        internal static int PickFallbackTv(in BroadcastState s)
        {
            if (s.TvCount <= 0)
                return -1;

            if (s.LastWokenTv >= 0 && s.LastWokenTv < s.TvCount)
                return s.LastWokenTv;

            return 0;
        }

        /// <summary>The Locust emerged from <paramref name="emergeTvIndex"/>: that TV breaks and every other TV turns dark (Gone).</summary>
        internal static BroadcastState Break(BroadcastState s, int emergeTvIndex, double now)
        {
            int tv = emergeTvIndex >= 0 && emergeTvIndex < s.TvCount ? emergeTvIndex : PickFallbackTv(in s);
            s.Phase = BroadcastPhase.Broken;
            s.PhaseStart = now;
            s.EmergeTvIndex = tv;
            s.NextReactivationAt = double.PositiveInfinity;
            for (int i = 0; i < s.TvCount; i++)
                s.SetSlot(i, new TvSlotState { Phase = i == tv ? TvPhase.Broken : TvPhase.Gone, PhaseStart = now });
            return s;
        }

        /// <summary>The Locust left through the ship's monitors: every facility TV stays intact, dark and silent (Gone).</summary>
        internal static BroadcastState Depart(BroadcastState s, double now)
        {
            s.Phase = BroadcastPhase.Gone;
            s.PhaseStart = now;
            s.EmergeTvIndex = -1;
            s.NextReactivationAt = double.PositiveInfinity;
            for (int i = 0; i < s.TvCount; i++)
                s.SetSlot(i, new TvSlotState { Phase = TvPhase.Gone, PhaseStart = now });
            return s;
        }

        /// <summary>Unlimited switch-offs: any currently On TV may be switched off while the broadcast is active.</summary>
        internal static bool CanSwitchOff(in BroadcastState s, int tvIndex)
        {
            return (s.Phase == BroadcastPhase.On || s.Phase == BroadcastPhase.Off)
                && tvIndex >= 0 && tvIndex < s.TvCount
                && s.GetSlot(tvIndex).Phase == TvPhase.On;
        }

        internal static BroadcastState SwitchOff(BroadcastState s, int tvIndex, double now, double nextReactivationDelay, BroadcastSettings cfg)
        {
            if (!CanSwitchOff(in s, tvIndex))
                return s;

            s.SetSlot(tvIndex, new TvSlotState { Phase = TvPhase.Off, PhaseStart = now });
            s.SwitchOffs++;
            s.LastSwitchedOffTv = tvIndex;

            int onCount = s.CountInPhase(TvPhase.On);
            if (onCount == 0)
            {
                s.Phase = BroadcastPhase.Off;
                s.PhaseStart = now;
                s.NextReactivationAt = now + SanitiseDelay(nextReactivationDelay, cfg);
            }
            else if (double.IsInfinity(s.NextReactivationAt) || double.IsNaN(s.NextReactivationAt) || s.NextReactivationAt <= now)
            {
                s.NextReactivationAt = now + SanitiseDelay(nextReactivationDelay, cfg);
            }

            return s;
        }

        internal static bool ShowsPrompt(TvPhase tvPhase, bool manifested)
        {
            return tvPhase == TvPhase.On && !manifested;
        }

        internal static ScreenState Screen(TvPhase phase, double phaseStart, double now)
        {
            switch (phase)
            {
                case TvPhase.Broken:
                    return ScreenState.Broken;
                case TvPhase.On:
                    return Math.Max(0.0, now - phaseStart) < StaticSeconds ? ScreenState.Static : ScreenState.Picture;
                default:
                    return ScreenState.Dark;
            }
        }

        internal static bool AnyTvChanged(in BroadcastState a, in BroadcastState b)
        {
            if (a.Phase != b.Phase || a.TvCount != b.TvCount || a.EmergeTvIndex != b.EmergeTvIndex)
                return true;

            for (int i = 0; i < b.TvCount; i++)
            {
                TvSlotState sa = a.GetSlot(i);
                TvSlotState sb = b.GetSlot(i);
                if (sa.Phase != sb.Phase || !sa.PhaseStart.Equals(sb.PhaseStart))
                    return true;
            }

            return false;
        }

        internal static int StaticFrame(double phaseStart, double now)
        {
            double elapsed = now - phaseStart;
            if (!(elapsed > 0.0))
                return 0;

            return (int)((long)Math.Floor(elapsed * StaticFrameRate) % StaticFrameCount);
        }

        // Seeks the picture loop from absolute server time so every machine plays the same moment.
        internal static double AudioPosition(double now, float clipLength)
        {
            if (!(clipLength > 0f))
                return 0.0;

            double position = now % clipLength;
            return position < 0.0 ? position + clipLength : position;
        }

        // Picture speech: one line every SpeechIntervalSeconds of absolute server time.
        internal static long SpeechSlot(double now)
        {
            return (long)Math.Floor(now / SpeechIntervalSeconds);
        }

        internal static int SpeechClip(long slot, int clipCount)
        {
            if (clipCount <= 0)
                return -1;

            return (int)(((slot % clipCount) + clipCount) % clipCount);
        }

        internal static double SpeechOffset(double now)
        {
            return now - SpeechSlot(now) * (double)SpeechIntervalSeconds;
        }

        // Deterministic per-TV speech stagger so multiple simultaneous On TVs interleave rather than echo in unison.
        internal static double SpeechTimeForTv(double now, int tvIndex)
        {
            return now + (tvIndex > 0 ? tvIndex * (double)SpeechTvStaggerSeconds : 0.0);
        }

        internal static int SpeechClipForTv(long slot, int tvIndex, int clipCount)
        {
            return SpeechClip(slot + (tvIndex > 0 ? tvIndex : 0), clipCount);
        }

        private static double SanitiseDelay(double delay, BroadcastSettings cfg)
        {
            if (double.IsNaN(delay) || double.IsInfinity(delay) || delay <= 0.0)
                return cfg.ReactivationMinSeconds;

            return delay;
        }
    }
}

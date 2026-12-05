using System;
using Y4NGZLocust.Broadcast;
using Y4NGZLocust.Emergence;

namespace Y4NGZLocust.ShipDoor
{
    internal enum MonitorStage : byte
    {
        None = 0,
        FlashIdle = 1,
        FlashStatic = 2,
        FlashFace = 3,
        Static = 4,
        Picture = 5,
        CrawlOut = 6,
    }

    internal static class ShipDoorTimeline
    {
        internal const float StaticSeconds = 3f;    // committed Sequence static on the monitors
        internal const float PictureSeconds = 4f;   // then The Locust on the map screen
        internal const float CrawlOutSeconds = StaticSeconds + PictureSeconds; // the server starts the crawl-out at this elapsed time

        // Intermittent Flashing warning cycle (1.6 s): brief static + face flickers with long unobstructed gaps
        // so players still recognize the radar/CCTV and can walk over to power the monitor off.
        internal const float FlashCycleSeconds = 1.6f;
        internal const float HighChargeThreshold = 0.5f;

        /// <summary>
        /// What a machine shows on the ship monitors at <paramref name="elapsed"/> seconds since the current stage began.
        /// None when Idle/Done/Aborted, ship is not landed, or emergence is Out.
        /// During Flashing: FlashIdle whenever the monitor is powered OFF (keeps the dark screen dark), otherwise
        /// intermittent FlashStatic / FlashFace flicker bursts separated by FlashIdle gaps.
        /// During Sequence / Emerging: CrawlOut while Emerging/Climbing, else Static (0..3 s) then Picture (3..7 s+).
        /// </summary>
        internal static MonitorStage Stage(ShipDoorStage stage, bool landed, double elapsed, float flashCharge,
            bool monitorOff, EmergenceStage emergence)
        {
            if (!landed)
                return MonitorStage.None;

            if (stage == ShipDoorStage.Flashing)
            {
                if (emergence != EmergenceStage.None)
                    return MonitorStage.None;

                return monitorOff ? MonitorStage.FlashIdle : FlashStage(elapsed, flashCharge);
            }

            if (stage != ShipDoorStage.Sequence && stage != ShipDoorStage.Emerging)
                return MonitorStage.None;

            if (emergence == EmergenceStage.Out)
                return MonitorStage.None;

            if (stage == ShipDoorStage.Emerging || emergence == EmergenceStage.Climbing)
                return MonitorStage.CrawlOut;

            return elapsed >= StaticSeconds ? MonitorStage.Picture : MonitorStage.Static;
        }

        /// <summary>Deterministic warning flicker pattern during Flashing while the monitor is powered ON.</summary>
        internal static MonitorStage FlashStage(double elapsed, float flashCharge)
        {
            double clamped = elapsed > 0.0 && !double.IsNaN(elapsed) && !double.IsInfinity(elapsed) ? elapsed : 0.0;
            double inCycle = clamped - Math.Floor(clamped / FlashCycleSeconds) * FlashCycleSeconds;
            bool high = !float.IsNaN(flashCharge) && flashCharge >= HighChargeThreshold;

            if (high)
            {
                if (inCycle < 0.12) return MonitorStage.FlashStatic;
                if (inCycle < 0.32) return MonitorStage.FlashFace;
                if (inCycle < 0.42) return MonitorStage.FlashStatic;
                if (inCycle >= 0.80 && inCycle < 0.90) return MonitorStage.FlashStatic;
                if (inCycle >= 0.90 && inCycle < 1.04) return MonitorStage.FlashFace;
                return MonitorStage.FlashIdle;
            }

            if (inCycle < 0.14) return MonitorStage.FlashStatic;
            if (inCycle < 0.28) return MonitorStage.FlashFace;
            if (inCycle < 0.36) return MonitorStage.FlashStatic;
            return MonitorStage.FlashIdle;
        }

        internal static bool CrawlOutDue(double elapsed) => elapsed >= CrawlOutSeconds;

        /// <summary>Only committed Sequence / CrawlOut acquires MonitorArbiter and external takeover; Flashing never fights LethalCCTV or radar.</summary>
        internal static bool RequiresTakeover(MonitorStage stage)
            => stage == MonitorStage.Static || stage == MonitorStage.Picture || stage == MonitorStage.CrawlOut;

        /// <summary>Whether the overlay meshes are rendered on screen in this stage.</summary>
        internal static bool ShowsOverlay(MonitorStage stage)
            => stage != MonitorStage.None && stage != MonitorStage.FlashIdle;

        // Committed static hisses; flashing bursts emit a subtle warning hiss blip; picture breathes and speaks one line.
        internal static bool Hiss(MonitorStage stage) => stage == MonitorStage.Static;

        internal static bool FlashHiss(MonitorStage stage)
            => stage == MonitorStage.FlashStatic || stage == MonitorStage.FlashFace;

        internal static bool Breathes(MonitorStage stage) => stage == MonitorStage.Picture;

        /// <summary>Whether a line fits the picture: a length finite, above 0 and under PictureSeconds. A missing line is length 0.</summary>
        internal static bool LineFits(float seconds) => seconds > 0f && seconds < PictureSeconds;

        /// <summary>
        /// The picture's line as an index into <paramref name="lineSeconds"/>, or -1 when no line fits. The lines that fit, in
        /// line order, are the pool; the facility TV's server-time slot for the door's synced start picks from it, so every
        /// machine picks the same line.
        /// </summary>
        internal static int PictureLine(double start, float[] lineSeconds)
        {
            int fitting = 0;
            for (int i = 0; i < lineSeconds.Length; i++)
            {
                if (LineFits(lineSeconds[i])) fitting++;
            }

            if (fitting == 0)
                return -1;

            int pick = BroadcastRules.SpeechClip(BroadcastRules.SpeechSlot(start), fitting);
            for (int i = 0; ; i++)
            {
                if (LineFits(lineSeconds[i]) && pick-- == 0)
                    return i;
            }
        }

        /// <summary>
        /// Whether a line of <paramref name="seconds"/> started with the picture still plays at <paramref name="elapsed"/> seconds
        /// since the switch fired; <paramref name="offset"/> is how far into it, elapsed past the static and never below 0.
        /// </summary>
        internal static bool LineAt(double elapsed, float seconds, out double offset)
        {
            offset = Math.Max(0.0, elapsed - StaticSeconds);
            return offset < seconds;
        }

        internal static bool MapShowsPicture(MonitorStage stage)
            => stage == MonitorStage.Picture || stage == MonitorStage.FlashFace;

        /// <summary>
        /// Quantised Flashing charge bucket (0..2) so the host publishes ShipDoorSnapshot immediately
        /// whenever FlashCharge crosses HighChargeThreshold (50%) or HittingGlassThreshold (85%) on rise or decay.
        /// </summary>
        internal static byte FlashChargeBucket(float flashCharge)
        {
            float charge = TvScreenFlipbook.SanitizeCharge(flashCharge);
            if (charge >= TvScreenFlipbook.HittingGlassThreshold)
                return 2;
            if (charge >= HighChargeThreshold)
                return 1;
            return 0;
        }

        /// <summary>
        /// Evaluates the ship's main map monitor flipbook sample across Flashing, Sequence and Emerging:
        /// - FlashStatic / Static -> Stage 1 Static (15 fps)
        /// - FlashFace -> escalates with flashCharge: BackToWall (< 50%), HittingGlass early (50-85%), intense (>= 85%)
        /// - Picture (3..7 s of committed Sequence) -> sweeps all 64 frames of HittingGlass (0..63) right up to TvExit
        /// - CrawlOut (Emerging / TvExit) -> intense spiderweb shatter (frames 32..63 @ 12 fps)
        /// </summary>
        internal static TvFlipbookSample MapFlipbook(MonitorStage stage, float flashCharge, double elapsedSeconds)
        {
            double elapsed = TvScreenFlipbook.SanitizeElapsed(elapsedSeconds);
            switch (stage)
            {
                case MonitorStage.FlashStatic:
                case MonitorStage.Static:
                    return TvScreenFlipbook.SampleLoop(TvScreenStage.Static, elapsed);

                case MonitorStage.FlashFace:
                {
                    float charge = TvScreenFlipbook.SanitizeCharge(flashCharge);
                    if (charge < HighChargeThreshold)
                        return TvScreenFlipbook.SampleLoop(TvScreenStage.BackToWall, elapsed);
                    if (charge < TvScreenFlipbook.HittingGlassThreshold)
                    {
                        return TvScreenFlipbook.SampleSubRange(TvScreenStage.HittingGlass,
                            TvScreenFlipbook.EarlyBreakFrameStart, TvScreenFlipbook.EarlyBreakFrameCount,
                            TvScreenFlipbook.HittingGlassFps, elapsed);
                    }

                    return TvScreenFlipbook.SampleSubRange(TvScreenStage.HittingGlass,
                        TvScreenFlipbook.IntenseBreakFrameStart, TvScreenFlipbook.IntenseBreakFrameCount,
                        TvScreenFlipbook.HittingGlassFps, elapsed);
                }

                case MonitorStage.Picture:
                {
                    double inPicture = TvScreenFlipbook.SanitizeElapsed(elapsed - StaticSeconds);
                    double progress = PictureSeconds > 0f ? inPicture / PictureSeconds : 1.0;
                    return TvScreenFlipbook.SampleProgress(TvScreenStage.HittingGlass, progress);
                }

                case MonitorStage.CrawlOut:
                    return TvScreenFlipbook.SampleSubRange(TvScreenStage.HittingGlass,
                        TvScreenFlipbook.IntenseBreakFrameStart, TvScreenFlipbook.IntenseBreakFrameCount,
                        TvScreenFlipbook.HittingGlassFps, elapsed);

                default:
                    return TvScreenFlipbook.SampleFrame(TvScreenStage.Static, 0);
            }
        }

        /// <summary>Evaluates the ship's side monitor flipbook sample (animated analog CRT static).</summary>
        internal static TvFlipbookSample SideFlipbook(double elapsedSeconds)
            => TvScreenFlipbook.SampleLoop(TvScreenStage.Static, elapsedSeconds);
    }
}

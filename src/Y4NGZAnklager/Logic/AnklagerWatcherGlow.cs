using System;

namespace Y4NGZAnklager
{
    /// <summary>How brightly the head glows in the watcher's states, and how fast it gets there.</summary>
    internal static class AnklagerWatcherGlow
    {
        private static readonly float[] StageGlow = { 0f, 0.08f, 0.32f, 0.55f, 0.7f };

        /// <summary>The glow of a stage: 0, 0.08, 0.32, 0.55, 0.7 from Peaceful to Final Judgement.</summary>
        internal static float ForStage(AnklagerStage stage)
        {
            return (int)stage < StageGlow.Length ? StageGlow[(int)stage] : StageGlow[StageGlow.Length - 1];
        }

        /// <summary>
        /// The glow a watcher state settles on: Dormant and Observing that of Peaceful, Suspicious, Stalking and
        /// Enraged those of the stages that lead to them. Null for a state the watcher does not run.
        /// </summary>
        internal static float? ForState(AnklagerState state)
        {
            switch (state)
            {
                case AnklagerState.Dormant:
                case AnklagerState.Observing:
                    return ForStage(AnklagerStage.Peaceful);
                case AnklagerState.Suspicious:
                    return ForStage(AnklagerStage.Suspicious);
                case AnklagerState.Stalking:
                    return ForStage(AnklagerStage.Angry);
                case AnklagerState.Enraged:
                    return ForStage(AnklagerStage.Furious);
                default:
                    return null;
            }
        }

        /// <summary>One step of <paramref name="dt"/> seconds toward <paramref name="target"/>: up at 1.4 a second, down at 0.6.</summary>
        internal static float Approach(float current, float target, float dt)
        {
            if (current < target)
                return Math.Min(target, current + AnklagerWatcherTuning.GlowRisePerSecond * dt);

            return Math.Max(target, current - AnklagerWatcherTuning.GlowFallPerSecond * dt);
        }
    }

    /// <summary>The movement clip every machine picks from how fast the Anklager moves.</summary>
    internal static class AnklagerWatcherGait
    {
        /// <summary>
        /// float_fast above 3.05 m/s, float above 0.29 m/s, else idle, with the original's playback rates. Speeds
        /// are horizontal, in metres per second.
        /// </summary>
        internal static AnklagerClip Clip(float speed, out float rate)
        {
            if (speed > AnklagerWatcherTuning.FloatFastAbove)
            {
                rate = Clamp(speed / AnklagerWatcherTuning.FloatFastRateSpeed, AnklagerWatcherTuning.FloatFastRateMin, AnklagerWatcherTuning.FloatFastRateMax);
                return AnklagerClip.FloatFast;
            }

            if (speed > AnklagerWatcherTuning.FloatAbove)
            {
                rate = Clamp(speed / AnklagerWatcherTuning.FloatRateSpeed, AnklagerWatcherTuning.FloatRateMin, AnklagerWatcherTuning.FloatRateMax);
                return AnklagerClip.Float;
            }

            rate = 1f;
            return AnklagerClip.Idle;
        }

        /// <summary>
        /// The smoothed speed after a frame of <paramref name="dt"/> seconds that moved <paramref name="distance"/>
        /// metres on the ground plane. A frame faster than a teleport's threshold keeps the previous speed.
        /// </summary>
        internal static float Measure(float previous, float distance, float dt)
        {
            if (dt <= 0f)
                return previous;

            float speed = distance / dt;
            if (speed > AnklagerWatcherTuning.GaitTeleportSpeed)
                return previous;

            float blend = 1f - (float)Math.Exp(-dt / AnklagerWatcherTuning.GaitSmoothingSeconds);
            return previous + (speed - previous) * blend;
        }

        private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
    }
}

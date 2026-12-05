using System;

namespace Y4NGZLocust
{
    /// <summary>Schedules the spoken lines: a random gap between lines, and never the same line twice in a row.</summary>
    internal sealed class HuntSpeech
    {
        internal const int LineCount = 7;

        private readonly Random _random;

        internal HuntSpeech(Random random)
        {
            _random = random;
        }

        /// <summary>The last line started; 0 before the first.</summary>
        internal int LastLine { get; private set; }

        /// <summary>The time the next line is due; 0 until <see cref="Schedule"/> runs.</summary>
        internal double NextAt { get; private set; }

        internal void Schedule(double now, float minSeconds, float maxSeconds)
        {
            NextAt = now + Interval(_random.NextDouble(), minSeconds, maxSeconds);
        }

        /// <summary>Returns the line 1..LineCount that starts now (and schedules the next one), or 0. A due line waits while it cannot speak.</summary>
        internal int Tick(double now, bool canSpeak, float minSeconds, float maxSeconds)
        {
            if (!canSpeak || now < NextAt) return 0;

            int line = _random.Next(LastLine > 0 ? LineCount - 1 : LineCount) + 1;
            if (LastLine > 0 && line >= LastLine) line++;
            LastLine = line;
            Schedule(now, minSeconds, maxSeconds);
            return line;
        }

        /// <summary>The gap at <paramref name="unit"/> (0..1) between the bounds; inverted bounds are swapped and negatives become 0.</summary>
        internal static float Interval(double unit, float minSeconds, float maxSeconds)
        {
            double lo = Math.Max(0.0, Math.Min(minSeconds, maxSeconds));
            double hi = Math.Max(0.0, Math.Max(minSeconds, maxSeconds));
            return (float)(lo + unit * (hi - lo));
        }
    }
}

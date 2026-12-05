using System;

namespace Y4NGZLocust
{
    /// <summary>Counts the footstep times a looping clip passes, from the playback clock alone.</summary>
    internal sealed class HuntStepTimer
    {
        internal HuntClip Clip { get; private set; }

        /// <summary>Seconds into the current loop.</summary>
        internal float Phase { get; private set; }

        /// <summary>
        /// Advances the playback clock and returns how many step times were passed. A new clip restarts at phase 0
        /// first; no time passes for a delta or speed that is not positive.
        /// </summary>
        internal int Advance(HuntClip clip, float deltaTime, float playbackSpeed)
        {
            if (clip != Clip)
            {
                Clip = clip;
                Phase = 0f;
            }

            float length = HuntGait.ClipLength(clip);
            if (length <= 0f || !(deltaTime > 0f) || !(playbackSpeed > 0f)) return 0;

            float oldPhase = Phase;
            float newPhase = oldPhase + deltaTime * playbackSpeed;
            Phase = newPhase % length;

            float[] times = HuntGait.StepTimes(clip);
            int passed = 0;
            for (int i = 0; i < times.Length; i++)
            {
                passed += StepsUpTo(newPhase, times[i], length) - StepsUpTo(oldPhase, times[i], length);
            }
            return passed;
        }

        internal void Reset()
        {
            Clip = HuntClip.None;
            Phase = 0f;
        }

        // How many of t, t + length, t + 2 * length, ... are at or before phase.
        private static int StepsUpTo(float phase, float t, float length)
        {
            return Math.Max(0, (int)MathF.Floor((phase - t) / length) + 1);
        }
    }
}

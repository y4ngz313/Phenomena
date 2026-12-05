using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// How the head and the eye turn toward what the Anklager looks at, per eye mode. Angles are degrees, lengths
    /// metres. Each bone keeps a yaw and a pitch that ease toward the wanted angles within its limits.
    /// </summary>
    internal static class AnklagerPresentationAim
    {
        internal const float HeadMaxYaw = 32f;
        internal const float HeadMaxPitch = 18f;
        internal const float EyeMaxYaw = 24f;
        internal const float EyeMaxPitch = 9f;

        /// <summary>A target further round than this is behind the head: the bones look ahead and the body turns instead.</summary>
        internal const float BehindYaw = 120f;

        // By AnklagerEyeMode: calm, suspicious, stare, furious, charging.
        private static readonly float[] HeadGains = { 1.4f, 0.8f, 4f, 7f, 3f };
        private static readonly float[] EyeGains = { 16f, 5f, 20f, 26f, 30f };
        private static readonly float[] SaccadeUnits = { 55f, 22f, 5f, 9f, 0f };

        internal const float CalmGlanceChance = 0.3f;
        internal static readonly float CalmGlance = AnklagerUnits.Metres(160f);
        internal static readonly float LookAhead = AnklagerUnits.Metres(300f);

        internal static float HeadGain(AnklagerEyeMode mode) => HeadGains[Index(mode)];

        internal static float EyeGain(AnklagerEyeMode mode) => EyeGains[Index(mode)];

        /// <summary>The reach of a saccade along each axis.</summary>
        internal static float Saccade(AnklagerEyeMode mode) => AnklagerUnits.Metres(SaccadeUnits[Index(mode)]);

        /// <summary>Seconds to the next saccade: 0.6 to 2.4 while calm, 0.35 to 1.3 otherwise.</summary>
        internal static float SaccadeDelay(AnklagerEyeMode mode, float random01)
        {
            return mode == AnklagerEyeMode.Calm ? 0.6f + 1.8f * random01 : 0.35f + 0.95f * random01;
        }

        /// <summary>The reach of the shake added every frame along each axis: furious 3.5 units, charging 1.2, else none.</summary>
        internal static float Jitter(AnklagerEyeMode mode)
        {
            switch (mode)
            {
                case AnklagerEyeMode.Furious:
                    return AnklagerUnits.Metres(3.5f);
                case AnklagerEyeMode.Charging:
                    return AnklagerUnits.Metres(1.2f);
                default:
                    return 0f;
            }
        }

        /// <summary>From suspicious on, the eye follows the accused; while calm, the look-at actor.</summary>
        internal static bool FollowsAccused(AnklagerEyeMode mode) => mode >= AnklagerEyeMode.Suspicious;

        /// <summary>
        /// The yaw and pitch of a direction given along the bone's gaze, side and up axes; both 0 when the
        /// direction is more than 120 degrees round.
        /// </summary>
        internal static void Wanted(float forward, float side, float up, out float yaw, out float pitch)
        {
            yaw = (float)(Math.Atan2(side, forward) * (180d / Math.PI));
            pitch = (float)(Math.Atan2(up, Math.Sqrt(forward * forward + side * side)) * (180d / Math.PI));
            if (Math.Abs(yaw) > BehindYaw)
                yaw = pitch = 0f;
        }

        /// <summary>One frame of a bone: the wanted angles clamped to its limits, eased in with 1 − e^(−gain × dt).</summary>
        internal static void Step(ref float yaw, ref float pitch, float wantYaw, float wantPitch, float maxYaw, float maxPitch, float gain, float dt)
        {
            float k = 1f - (float)Math.Exp(-gain * dt);
            yaw += (Math.Clamp(wantYaw, -maxYaw, maxYaw) - yaw) * k;
            pitch += (Math.Clamp(wantPitch, -maxPitch, maxPitch) - pitch) * k;
        }

        private static int Index(AnklagerEyeMode mode) => (int)mode < HeadGains.Length ? (int)mode : 0;
    }
}

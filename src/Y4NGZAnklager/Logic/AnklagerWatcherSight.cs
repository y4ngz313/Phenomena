using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Where the Anklager can look: from its eye, inside a cone around the body's facing, any direction when the
    /// point is close, and no further than its sight range. Whether something solid blocks the line is the host's
    /// line test, not part of this rule.
    /// </summary>
    internal static class AnklagerWatcherSight
    {
        private static readonly double ConeCosine = Math.Cos(AnklagerWatcherTuning.SightConeDegrees * 0.5 * Math.PI / 180.0);
        private static readonly double GlanceCosine = Math.Cos(AnklagerWatcherTuning.GlanceConeDegrees * 0.5 * Math.PI / 180.0);
        // Float rounding of the measured vectors must not push an angle of exactly the limit to either side.
        private const double CosineTolerance = 1e-6;

        /// <summary>The furthest it tests sight: a share of the larger of its detection and witness ranges.</summary>
        internal static float Range(float detectionRange, float witnessDistance)
        {
            return Math.Max(detectionRange, witnessDistance) * AnklagerWatcherTuning.SightRangeShare;
        }

        /// <summary>
        /// The point at (<paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/>) from the eye lies in
        /// view of a body facing (<paramref name="forwardX"/>, <paramref name="forwardZ"/>) on the ground plane.
        /// <paramref name="wide"/> uses the wider cone of a glance.
        /// </summary>
        internal static bool InView(float dx, float dy, float dz, float forwardX, float forwardZ, float range, bool wide = false)
        {
            double distance = Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
            if (distance > range)
                return false;
            if (distance <= AnklagerWatcherTuning.SightNearRange)
                return true;

            double forwardLength = Math.Sqrt((double)forwardX * forwardX + (double)forwardZ * forwardZ);
            if (forwardLength <= 0.0)
                return false;

            double cosine = ((double)forwardX * dx + (double)forwardZ * dz) / (forwardLength * distance);
            return cosine >= (wide ? GlanceCosine : ConeCosine) - CosineTolerance;
        }

        /// <summary>
        /// The actor looks at the eye: its aim (<paramref name="aimX"/>, <paramref name="aimY"/>, <paramref name="aimZ"/>)
        /// points along the line from its eyes to the Anklager's eye, (<paramref name="toEyeX"/>, <paramref name="toEyeY"/>,
        /// <paramref name="toEyeZ"/>), closer than <see cref="AnklagerWatcherTuning.WatchedDot"/>.
        /// </summary>
        internal static bool LooksAt(float aimX, float aimY, float aimZ, float toEyeX, float toEyeY, float toEyeZ)
        {
            double aimLength = Math.Sqrt((double)aimX * aimX + (double)aimY * aimY + (double)aimZ * aimZ);
            double lineLength = Math.Sqrt((double)toEyeX * toEyeX + (double)toEyeY * toEyeY + (double)toEyeZ * toEyeZ);
            if (aimLength <= 0.0 || lineLength <= 0.0)
                return false;

            double dot = ((double)aimX * toEyeX + (double)aimY * toEyeY + (double)aimZ * toEyeZ) / (aimLength * lineLength);
            return dot > AnklagerWatcherTuning.WatchedDot;
        }

        /// <summary>
        /// Nothing solid lies on a line of <paramref name="length"/> metres. The line is walked from hit to hit: the
        /// nearest hit of a player or a creature is passed and the walk goes on just beyond it; the first other hit
        /// blocks. So any number of people and creatures on the line never block, as in the original. A line that has
        /// passed <see cref="AnklagerWatcherTuning.LineMaxCharacters"/> of their colliders reads as blocked, which
        /// bounds the walk.
        /// </summary>
        internal static bool LineClear(IAnklagerWatcherLineCaster caster, float length)
        {
            float from = 0f;
            for (int passed = 0; passed < AnklagerWatcherTuning.LineMaxCharacters; passed++)
            {
                if (!caster.Nearest(from, length - from, out float distance, out bool character))
                    return true;
                if (!character)
                    return false;

                from += distance + AnklagerWatcherTuning.LineSkin;
                if (from >= length)
                    return true;
            }

            return false;
        }
    }

    /// <summary>The host's physics for <see cref="AnklagerWatcherSight.LineClear"/>: one line, cast in pieces.</summary>
    internal interface IAnklagerWatcherLineCaster
    {
        /// <summary>
        /// The nearest hit on the line from <paramref name="from"/> metres along it, at most <paramref name="length"/>
        /// metres further. <paramref name="distance"/> counts from <paramref name="from"/>; <paramref name="character"/>
        /// is true for a collider of a player or a creature. False when nothing is hit.
        /// </summary>
        bool Nearest(float from, float length, out float distance, out bool character);
    }
}

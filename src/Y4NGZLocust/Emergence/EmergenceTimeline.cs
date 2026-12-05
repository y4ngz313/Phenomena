using System;

namespace Y4NGZLocust.Emergence
{
    /// <summary>
    /// The crawl-out's timing: which bones are shown at which moment of the TvExit clip, when its footfalls land, how far the
    /// pinned model has been lowered, how a late joiner rebuilds the clock and where the Locust stands when the clip ends. Every
    /// time is an exact clip frame / 60.
    /// </summary>
    internal static class EmergenceTimeline
    {
        // The TvExit clip's length (docs/locust/bundle.md, docs/locust/assets.md): 244 samples, frames 0..243. The pill pack's reveal ends at the same frame.
        internal const float FramesPerSecond = 60f;
        internal const float ClipSeconds = 243f / FramesPerSecond;

        // The pill pack's reveal order: its Lua scales every bone to 0 at 0 s and restores these groups at these frames.
        internal const int GroupCount = 9;
        internal const int RestGroup = 8;
        internal const int AllGroups = (1 << GroupCount) - 1;
        internal const int StepCount = 4;

        /// <summary>A client clock this far behind the server time jumps forward to it; the late-join tolerance.</summary>
        internal const float ResyncSeconds = 0.25f;

        // Horizontal forward slide for the ship monitor exit: starts once the hips clear the map screen (f=62) and
        // finishes as the right foot plants on the ship floor in front of the desk (f=152), keeping both planted feet
        // rock-solid through stand-up (f=152..243). Vertical descent (2.05 m -> 0 m) is baked into the elevated TvExit clip;
        // facility TVs pass Drop = Vector3.zero so this fraction adds nothing.
        internal const int DescentStartFrame = 62;
        internal const int DescentEndFrame = 152;
        internal const float DescentStartSeconds = DescentStartFrame / FramesPerSecond;
        internal const float DescentEndSeconds = DescentEndFrame / FramesPerSecond;

        // Reworked elevated TvExit (#648 L1): head peeks out first (f=1), then upper torso (f=16), arms (f=24, 32),
        // hips (f=62), thighs (f=98), shins (f=122, 146), and rest (f=243).
        private static readonly int[] RevealFrames = { 16, 1, 24, 32, 62, 98, 122, 146, 243 };
        // Needle.L plant (f=58), Needle.R plant (f=82), Foot.R plant (f=152), Foot.L plant (f=178).
        private static readonly int[] StepFrames = { 58, 82, 152, 178 };

        // Reworked elevated TvExit stand offset at scale 1 (exact Idle frame-0 handoff within 0.001 mm; 1.100 m at scale 1.28).
        private const float StandModelX = 0.0000f;
        private const float StandModelZ = 0.8594f;

        // The bones each reveal group 0..7 restores; every other bone is in the rest group.
        private static readonly string[][] GroupBones =
        {
            new[] { "MiddleTorso", "UpperTorso" },
            new[] { "NeckHead", "NeckTail", "Head", "Mouth" },
            new[] { "UpperArm.L", "LowerArm.L", "Needle.L" },
            new[] { "UpperArm.R", "LowerArm.R", "Needle.R" },
            new[] { "LowerTorso", "Waist" },
            new[] { "UpperLeg.L", "UpperLeg.R" },
            new[] { "LowerLeg.R" },
            new[] { "LowerLeg.L" },
        };

        /// <summary>The reveal group of a bone, by exact name; null and unknown names are the rest group. Runs only when the rig binds.</summary>
        internal static int GroupOf(string boneName)
        {
            for (int group = 0; group < GroupBones.Length; group++)
            {
                string[] bones = GroupBones[group];
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == boneName) return group;
                }
            }

            return RestGroup;
        }

        /// <summary>The bone names of reveal group 0..7, comma-separated. Allocates; only for the warning about a group the rig lacks.</summary>
        internal static string GroupBoneNames(int group) => string.Join(", ", GroupBones[group]);

        internal static float RevealSeconds(int group) => RevealFrames[group] / FramesPerSecond;

        /// <summary>The groups shown at a clip time, bit g set when RevealSeconds(g) has passed; a negative or NaN time shows none.</summary>
        internal static int ShownGroups(float clipSeconds)
        {
            int shown = 0;
            for (int group = 0; group < GroupCount; group++)
            {
                if (RevealSeconds(group) <= clipSeconds) shown |= 1 << group;
            }

            return shown;
        }

        internal static bool IsShown(int shownGroups, int group) => (shownGroups & (1 << group)) != 0;

        internal static float StepSeconds(int index) => StepFrames[index] / FramesPerSecond;

        /// <summary>How many footfalls have landed by a clip time; a late joiner plays only the rest.</summary>
        internal static int StepsPassed(float clipSeconds)
        {
            int passed = 0;
            for (int index = 0; index < StepCount; index++)
            {
                if (StepSeconds(index) <= clipSeconds) passed++;
            }

            return passed;
        }

        /// <summary>The clip clock a client rebuilds from the server time elapsed since the emergence began, clamped to the clip; NaN or negative is 0.</summary>
        internal static float ClockAtJoin(double elapsedServerSeconds)
        {
            if (!(elapsedServerSeconds > 0.0)) return 0f;
            return elapsedServerSeconds >= ClipSeconds ? ClipSeconds : (float)elapsedServerSeconds;
        }

        /// <summary>Whether a client clock is more than ResyncSeconds behind the clock rebuilt from the server time; a clock ahead never is.</summary>
        internal static bool Behind(float clock, double elapsedServerSeconds) => ClockAtJoin(elapsedServerSeconds) - clock > ResyncSeconds;

        internal static bool Finished(float clock) => clock >= ClipSeconds;

        /// <summary>
        /// Whether the emergence sound plays at a clip clock, 0 &lt;= clock &lt; its length. It starts with the clip, so a machine
        /// whose clock is past 0 plays it from the clock, and none once the clock is past its end; a negative or NaN clock
        /// and a sound of length 0 never play.
        /// </summary>
        internal static bool SoundJoins(float clock, float soundSeconds) => clock >= 0f && clock < soundSeconds;

        internal static float NormalizedTime(float clock)
        {
            if (!(clock > 0f)) return 0f;
            return clock >= ClipSeconds ? 1f : clock / ClipSeconds;
        }

        /// <summary>
        /// The share of the drop the pinned model has been lowered by at a clip time: 0 at or before DescentStartSeconds (a
        /// negative or NaN time too), 1 at or after DescentEndSeconds, and between them the smoothstep t*t*(3-2t) of the linear
        /// fraction t of the way from start to end.
        /// </summary>
        internal static float DescentFraction(float clipSeconds)
        {
            if (!(clipSeconds > DescentStartSeconds)) return 0f;
            if (clipSeconds >= DescentEndSeconds) return 1f;
            float t = (clipSeconds - DescentStartSeconds) / (DescentEndSeconds - DescentStartSeconds);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Where the Locust stands when the clip ends, from the root pose (x, z, yaw in degrees) the model ends the clip at. Any pose works.
        /// The model's offset is in root-local space (+Z forward), turned about Y by yaw as Quaternion.Euler(0, yaw, 0) turns a vector.
        /// </summary>
        internal static void StandPoint(float x, float z, float yawDegrees, out float standX, out float standZ)
            => AddTurned(x, z, StandModelX * LocustDimensions.Scale, StandModelZ * LocustDimensions.Scale, yawDegrees, out standX, out standZ);

        /// <summary>
        /// Where the Locust stands when the clip ends, from the root pose (x, z, yaw in degrees) the clip climbs out of and the
        /// drop the model is lowered by: StandPoint of the end root, x + dropX and z + dropZ. A zero drop is StandPoint of the pose.
        /// </summary>
        internal static void StandPointAfterDrop(float x, float z, float dropX, float dropZ, float yawDegrees, out float standX, out float standZ)
            => StandPoint(x + dropX, z + dropZ, yawDegrees, out standX, out standZ);

        /// <summary>
        /// Where a point fixed under the root sits once the root stands where the clip ends: the stand point after the drop
        /// (StandPointAfterDrop for x and z, the end root's height y + dropY) plus the point's offset in root-local space, turned
        /// by yaw as in StandPoint. The root is unscaled, so the offset is the point's local position as is. A zero offset is
        /// the stand point; a client holds the emergence sound's source at the source's local position.
        /// </summary>
        internal static void PointAtStand(float x, float y, float z, float dropX, float dropY, float dropZ, float yawDegrees,
            float offsetX, float offsetY, float offsetZ, out float pointX, out float pointY, out float pointZ)
        {
            StandPointAfterDrop(x, z, dropX, dropZ, yawDegrees, out float standX, out float standZ);
            AddTurned(standX, standZ, offsetX, offsetZ, yawDegrees, out pointX, out pointZ);
            pointY = y + dropY + offsetY;
        }

        // (x, z) plus a root-local offset (+Z forward) turned about Y by yaw in degrees, as Quaternion.Euler(0, yaw, 0) turns a vector.
        private static void AddTurned(float x, float z, double offsetX, double offsetZ, float yawDegrees, out float resultX, out float resultZ)
        {
            double yaw = yawDegrees * (Math.PI / 180.0);
            double sin = Math.Sin(yaw);
            double cos = Math.Cos(yaw);
            resultX = (float)(x + offsetX * cos + offsetZ * sin);
            resultZ = (float)(z - offsetX * sin + offsetZ * cos);
        }
    }
}

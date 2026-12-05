using System;

namespace Y4NGZBoiledOne
{
    /// <summary>The first rule an aligned sighting or nightmare-flash placement candidate fails, in check order.</summary>
    internal enum BoiledOneNightmareVerdict : byte
    {
        Accepted,
        OffNavMesh,
        TooClose,
        TooFar,
        OutsideRoom,
        InShip,
        LineBlocked,
        NoBodyRoom,
    }

    /// <summary>One candidate point for a Stage 2 sighting, Stage 3 nightmare flash, or Stage 4 reckoning placement.</summary>
    internal struct BoiledOneNightmareCandidate
    {
        public float OffsetX, OffsetY, OffsetZ;
        public bool OnNavMesh;
        public bool RequireInRoom;
        public bool InRoom;
        public bool InShip;
        public bool LineClear;
        public bool BodyRoom;
    }

    internal static class BoiledOneHauntPlacement
    {
        // Float rounding of the measured vectors must not push an angle of exactly the limit to either side.
        private const double CosineTolerance = 1e-6;
        private static readonly double DirectLookLimitCosine = Math.Cos(BoiledOneHauntTuning.DirectLookHalfAngleDegrees * Math.PI / 180.0);

        // Progressive nightmare search: mid-room first, then closer/farther, all strictly beyond PlacementMinDistance (2.286 m > 1.7145 m proximity kill).
        internal static readonly float[] NightmareDistances = { 5.0f, 3.8f, 6.5f, 3.0f, 8.0f, 9.0f, 2.5f };

        // Progressive Stage 2 sighting search: prefers medium visible range (6-12 m), falling back closer only in tight spaces.
        internal static readonly float[] SightingDistances = { 8.5f, 7.0f, 10.0f, 6.0f, 11.5f, 5.0f, 3.8f, 3.0f };

        // Progressive cone passes around playerEye.forward: centre view first, then wider FOV, then room-corner wall-stare recovery.
        internal static readonly float[] NightmareAnglesDegrees =
        {
            0f, 12f, -12f, 25f, -25f,
            38f, -38f, 50f, -50f,
            70f, -70f, 95f, -95f, 125f, -125f, 155f, -155f, 180f,
        };

        // Stage 2 sighting cone: prefers visible hallway/room framing ahead or slightly off-centre first.
        internal static readonly float[] SightingAnglesDegrees =
        {
            0f, 15f, -15f, 30f, -30f,
            45f, -45f, 65f, -65f, 95f, -95f, 130f, -130f, 160f, -160f, 180f,
        };

        /// <summary>
        /// Offset on the ground plane at <paramref name="distance"/> metres and <paramref name="angleDegrees"/>
        /// clockwise from the target's planar facing. Returns false when the facing vector is degenerate.
        /// </summary>
        public static bool NightmareCandidateOffset(float viewX, float viewZ, float distance, float angleDegrees,
            out float offsetX, out float offsetZ)
        {
            double len = Math.Sqrt((double)viewX * viewX + (double)viewZ * viewZ);
            if (len <= 1e-6 || distance <= 0f)
            {
                offsetX = 0f;
                offsetZ = 0f;
                return false;
            }

            double fx = viewX / len;
            double fz = viewZ / len;
            double radians = angleDegrees * (Math.PI / 180.0);
            double cos = Math.Cos(radians);
            double sin = Math.Sin(radians);
            // Clockwise rotation around +Y in Unity's left-handed XZ plane: right = (fz, -fx).
            double dirX = fx * cos + fz * sin;
            double dirZ = fz * cos - fx * sin;
            offsetX = (float)(dirX * distance);
            offsetZ = (float)(dirZ * distance);
            return true;
        }

        /// <summary>
        /// Checks a Stage 3 nightmare-flash aligned placement candidate: safe minimum distance
        /// (&gt; PlacementMinDistance &gt; proximity kill radius), max distance, optional room
        /// containment, !InShip, LOS and body room.
        /// </summary>
        public static BoiledOneNightmareVerdict CheckNightmare(in BoiledOneNightmareCandidate candidate)
            => CheckAligned(in candidate, BoiledOneHauntTuning.NightmarePlacementMaxDistance);

        /// <summary>
        /// Checks a Stage 2 medium-distance sighting placement candidate (up to
        /// <see cref="BoiledOneHauntTuning.SightingMaxDistance"/> = 12 m).
        /// </summary>
        public static BoiledOneNightmareVerdict CheckSighting(in BoiledOneNightmareCandidate candidate)
            => CheckAligned(in candidate, BoiledOneHauntTuning.SightingMaxDistance);

        /// <summary>
        /// True when the victim's 3D eye forward points within
        /// <see cref="BoiledOneHauntTuning.DirectLookHalfAngleDegrees"/> of Boiled One's head and
        /// the line of sight between them is clear.
        /// </summary>
        public static bool IsLookingDirectlyAt(
            float eyeForwardX, float eyeForwardY, float eyeForwardZ,
            float toHeadX, float toHeadY, float toHeadZ,
            bool lineClear)
        {
            if (!lineClear)
                return false;

            double forwardLen = Math.Sqrt((double)eyeForwardX * eyeForwardX + (double)eyeForwardY * eyeForwardY + (double)eyeForwardZ * eyeForwardZ);
            double headLen = Math.Sqrt((double)toHeadX * toHeadX + (double)toHeadY * toHeadY + (double)toHeadZ * toHeadZ);
            if (forwardLen <= 1e-6 || headLen <= 1e-6)
                return false;

            double dot = (double)eyeForwardX * toHeadX + (double)eyeForwardY * toHeadY + (double)eyeForwardZ * toHeadZ;
            return dot / (forwardLen * headLen) >= DirectLookLimitCosine - CosineTolerance;
        }

        private static BoiledOneNightmareVerdict CheckAligned(in BoiledOneNightmareCandidate candidate, float maxDistance)
        {
            if (!candidate.OnNavMesh)
                return BoiledOneNightmareVerdict.OffNavMesh;

            double x = candidate.OffsetX;
            double y = candidate.OffsetY;
            double z = candidate.OffsetZ;
            double distance = Math.Sqrt(x * x + y * y + z * z);
            if (distance <= BoiledOneHauntTuning.PlacementMinDistance)
                return BoiledOneNightmareVerdict.TooClose;
            if (distance > maxDistance)
                return BoiledOneNightmareVerdict.TooFar;

            if (candidate.RequireInRoom && !candidate.InRoom)
                return BoiledOneNightmareVerdict.OutsideRoom;

            if (candidate.InShip)
                return BoiledOneNightmareVerdict.InShip;

            if (!candidate.LineClear)
                return BoiledOneNightmareVerdict.LineBlocked;

            return candidate.BodyRoom ? BoiledOneNightmareVerdict.Accepted : BoiledOneNightmareVerdict.NoBodyRoom;
        }
    }
}

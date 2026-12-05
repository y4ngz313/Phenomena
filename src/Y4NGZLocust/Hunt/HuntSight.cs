using System;

namespace Y4NGZLocust
{
    /// <summary>
    /// The range, cone and proximity part of the server's sight test, measured from the Head bone. Targetability and
    /// the line-of-sight cast stay in the glue.
    /// </summary>
    internal static class HuntSight
    {
        internal const float Range = 40f;      // metres from the head to a player's camera; a long hall
        internal const float HalfAngle = 60f;  // degrees either side of the body's flattened forward

        private const float RadToDeg = (float)(180.0 / Math.PI);

        /// <summary>
        /// True when the camera at (<paramref name="viewX"/>, <paramref name="viewY"/>, <paramref name="viewZ"/>) is
        /// under <see cref="Range"/> from the head at (<paramref name="headX"/>, <paramref name="headY"/>,
        /// <paramref name="headZ"/>) and either within <see cref="HalfAngle"/> of the flat forward
        /// (<paramref name="forwardX"/>, 0, <paramref name="forwardZ"/>) or closer than <paramref name="proximity"/>.
        /// <paramref name="distance"/> is the distance from the head to the camera.
        /// </summary>
        internal static bool InView(float headX, float headY, float headZ, float forwardX, float forwardZ,
                                    float viewX, float viewY, float viewZ, float proximity, out float distance)
        {
            float x = viewX - headX;
            float y = viewY - headY;
            float z = viewZ - headZ;
            float squared = x * x + y * y + z * z;
            distance = (float)Math.Sqrt(squared);
            if (distance >= Range)
                return false;
            return distance < proximity || Angle(forwardX * forwardX + forwardZ * forwardZ, squared, forwardX * x + forwardZ * z) < HalfAngle;
        }

        // UnityEngine.Vector3.Angle from the two squared lengths and the dot product, in degrees.
        private static float Angle(float fromSquared, float toSquared, float dot)
        {
            float denominator = (float)Math.Sqrt(fromSquared * toSquared);
            if (denominator < 1e-15f)
                return 0f;
            return (float)Math.Acos(Math.Clamp(dot / denominator, -1f, 1f)) * RadToDeg;
        }
    }
}

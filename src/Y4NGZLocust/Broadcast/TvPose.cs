using UnityEngine;

namespace Y4NGZLocust.Broadcast
{
    // Where the local TV stands: floor position and yaw in degrees.
    internal readonly struct TvPose
    {
        public readonly Vector3 Position;
        public readonly float Yaw;

        public TvPose(Vector3 position, float yaw)
        {
            Position = position;
            Yaw = yaw;
        }
    }
}

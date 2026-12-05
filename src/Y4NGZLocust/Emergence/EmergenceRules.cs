namespace Y4NGZLocust.Emergence
{
    internal enum EmergenceStage : byte { None = 0, Climbing = 1, Out = 2 }

    internal enum StandResult : byte { OnStandPoint = 0, Snapped = 1, NoNavMesh = 2 }

    internal static class EmergenceRules
    {
        /// <summary>Radius of the NavMesh sample around the stand point.</summary>
        internal const float StandSearchMeters = 1.5f;

        /// <summary>Farther than this from the stand point is a visible step when the model hands back to the root.</summary>
        internal const float StandToleranceMeters = 0.25f;

        /// <summary>Null when the emergence may begin; otherwise the first reason it may not.</summary>
        internal static string BeginRefusal(EmergenceStage stage, bool spawned, bool dead, bool hunting)
        {
            if (!spawned) return "not spawned";
            if (dead) return "dead";
            if (stage != EmergenceStage.None) return "already " + stage;
            if (hunting) return "already hunting";
            return null;
        }

        /// <summary>Only a climbing Locust is drawn by the emergence; at None or Out the bones array is the rig's own and the body follows Manifested.</summary>
        internal static bool Presents(EmergenceStage stage) => stage == EmergenceStage.Climbing;

        /// <summary>Whether a presentation that ends at this stage was cut short: only Out means the clip ran to its end.</summary>
        internal static bool CutShort(EmergenceStage stage) => stage != EmergenceStage.Out;

        /// <summary>
        /// Whether this machine holds the emergence sound's source at the stand point from the snapshot: only one that is not
        /// the server. A client's root eases toward the position the server warped it to, possibly from far away, so a source
        /// left under it would start the sound there; the server's root is already at the stand point.
        /// </summary>
        internal static bool HoldsSound(bool isServer) => !isServer;

        /// <summary>Whether the NavMesh sample around the stand point found ground, and if so how far the root lands from the stand point.</summary>
        internal static StandResult Stand(bool sampled, float distanceFromStandPoint)
        {
            if (!sampled || float.IsNaN(distanceFromStandPoint) || float.IsInfinity(distanceFromStandPoint)) return StandResult.NoNavMesh;
            return distanceFromStandPoint <= StandToleranceMeters ? StandResult.OnStandPoint : StandResult.Snapped;
        }

        /// <summary>
        /// At the clip's end the Locust is always shown. It hunts only when the start placed the agent at or near the
        /// stand point and the agent is still on the NavMesh; otherwise it stays shown and inert, so it never hunts
        /// from where the start left it.
        /// </summary>
        internal static bool HuntsAtEnd(StandResult stand, bool agentOnNavMesh) => stand != StandResult.NoNavMesh && agentOnNavMesh;
    }
}

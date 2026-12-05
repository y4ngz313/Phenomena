namespace Y4NGZLocust
{
    /// <summary>
    /// The Locust's scale factor and its sizes in metres, measured from the prefab root (its feet) at the builder's LocustScale 1.28.
    /// Later code reads them and never repeats them. They change only together with a bundle pipeline run:
    /// asset-pipeline/locust/Build-LocustBundle.ps1 fails when a builder measurement differs from a value here
    /// by more than 0.001 for Scale or 0.02 m for a size.
    /// </summary>
    internal static class LocustDimensions
    {
        // From "BuildAll START ... LocustScale=": the builder's LocustScale; multiply scale-1 model measurements by it.
        internal const float Scale = 1.28f;
        // From "Measured Idle highest over 601 frames: top y" (frame 14).
        internal const float StandingTop = 3.447f;
        // From "Measured CrouchIdle highest over 745 frames: top y" (frame 145; frame 0 is 1.896).
        internal const float CrouchedTop = 2.042f;
        // From "Measured TvExit highest over 244 frames: top y" (frame 228): the highest point of the body while it crawls out of the TV.
        internal const float CrawlOutTop = 3.495f;
        // From "prefab Locust PASS: capsule r": the agent radius.
        internal const float BodyRadius = 0.512f;
    }
}

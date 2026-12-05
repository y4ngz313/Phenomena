namespace Y4NGZLocust.Broadcast
{
    // The LocustTV prefab in prefab-root metres: pivot at the bottom centre, screen facing +Z. The model values are the
    // bundle build's scale-1 measurements (docs/locust/bundle.md, "Prefab LocustTV" and "Measurements"); the prefab
    // takes the builder's scale like the Locust, so every metre value is a model value times LocustDimensions.Scale.
    internal static class TvGeometry
    {
        // Rolling AV TV cart top shelf (TV_head sits on top of it).
        private const float ModelStandTopShelfY = 1.3046875f;
        // The combined solid BoxCollider around TV_head and TV_stand (grounded at y = 0, antenna top 2.920 m).
        private const float ModelBodyCentreX = 0.0000f;
        private const float ModelBodyCentreY = 1.140625f;
        private const float ModelBodyCentreZ = -0.00078125f;
        private const float ModelBodyWidth = 0.9000f;
        private const float ModelBodyHeight = 2.28125f;
        private const float ModelBodyDepth = 0.66796875f;
        // Screen2's rectangle on the elevated screen plane.
        private const float ModelScreenLeft = -0.128125f;
        private const float ModelScreenRight = 0.346875f;
        private const float ModelScreenBottom = 1.366875f;
        private const float ModelScreenTop = 1.841875f;
        private const float ModelScreenZ = 0.29953125f;

        internal const float StandTopShelfY = ModelStandTopShelfY * LocustDimensions.Scale;
        internal const float BodyCentreX = ModelBodyCentreX * LocustDimensions.Scale;
        internal const float BodyCentreY = ModelBodyCentreY * LocustDimensions.Scale;
        internal const float BodyCentreZ = ModelBodyCentreZ * LocustDimensions.Scale;
        internal const float BodyWidth = ModelBodyWidth * LocustDimensions.Scale;
        internal const float BodyHeight = ModelBodyHeight * LocustDimensions.Scale;
        internal const float BodyDepth = ModelBodyDepth * LocustDimensions.Scale;
        internal const float ScreenLeft = ModelScreenLeft * LocustDimensions.Scale;
        internal const float ScreenRight = ModelScreenRight * LocustDimensions.Scale;
        internal const float ScreenBottom = ModelScreenBottom * LocustDimensions.Scale;
        internal const float ScreenTop = ModelScreenTop * LocustDimensions.Scale;
        internal const float ScreenZ = ModelScreenZ * LocustDimensions.Scale;
        internal const float ScreenCentreX = (ScreenLeft + ScreenRight) * 0.5f;
        internal const float ScreenCentreY = (ScreenBottom + ScreenTop) * 0.5f;

        // The floor the Locust covers crawling out of the screen and standing up: centred on the TV, as wide as the
        // TV or the Locust's body, whichever is wider, from the screen plane to one body width in front of it, where
        // the Locust stands when TvExit ends.
        internal const float CrawlOutHalfWidth = BodyWidth * 0.5f > LocustDimensions.BodyRadius
            ? BodyWidth * 0.5f
            : LocustDimensions.BodyRadius;
        internal const float CrawlOutNear = ScreenZ;
        internal const float CrawlOutFar = ScreenZ + 2f * LocustDimensions.BodyRadius;
    }
}

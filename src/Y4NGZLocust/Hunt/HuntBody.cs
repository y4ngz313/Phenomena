using System;

namespace Y4NGZLocust
{
    /// <summary>Body sizes and clip speeds derived from the model scale; every length and speed scales linearly with it.</summary>
    internal readonly struct HuntBody
    {
        // Model measurements at LocustScale 1 (docs/locust/bundle.md "Measurements"; docs/locust/assets.md "Clips").
        internal const float SourceStandHeight = 2.772f;      // LocustAssetBuilder.SourceHeight
        internal const float SourceCrouchHeight = LocustDimensions.CrouchedTop / LocustDimensions.Scale; // CrouchIdle's highest frame at scale 1
        internal const float SourceBodyRadius = 0.4f;         // LocustAssetBuilder.BodyRadius
        internal const float SourceCollisionHalfWidth = 0.5f; // LocustAssetBuilder.CollisionWidth / 2
        internal const float SourceHeadroomMargin = 0.1f;     // it stands only with this much above the head
        internal const float SourceWalkSpeed = 2.10f;         // pill pack walk, 110 Source units/s
        internal const float SourceRunSpeed = 7.81f;          // run, 410
        internal const float SourceCrouchWalkSpeed = 1.52f;   // ducked walk, 80
        internal const float SourceMoveStartSpeed = 0.35f;    // gait hysteresis, m/s at scale 1
        internal const float SourceMoveStopSpeed = 0.12f;
        internal const float CatchReachPastBody = 2.4f;       // player radius plus position lag at chase speed (not scaled)
        internal const float CrouchLeadSeconds = 0.35f;       // probe look-ahead time at the current speed

        /// <summary>A scale that is zero, negative or NaN counts as 1.</summary>
        internal HuntBody(float scale)
        {
            Scale = scale > 0f ? scale : 1f;
        }

        internal float Scale { get; }

        internal float StandHeight => SourceStandHeight * Scale;

        internal float CrouchHeight => SourceCrouchHeight * Scale;

        internal float BodyRadius => SourceBodyRadius * Scale;

        /// <summary>Headroom the body needs to stand.</summary>
        internal float StandClearance => (SourceStandHeight + SourceHeadroomMargin) * Scale;

        internal float CatchReach => SourceCollisionHalfWidth * Scale + CatchReachPastBody;

        internal float MoveStartSpeed => SourceMoveStartSpeed * Scale;

        internal float MoveStopSpeed => SourceMoveStopSpeed * Scale;

        /// <summary>The ground speed a clip was authored for at this scale; 0 for clips that do not travel.</summary>
        internal float NativeSpeed(HuntClip clip)
        {
            switch (clip)
            {
                case HuntClip.Walk: return SourceWalkSpeed * Scale;
                case HuntClip.Run: return SourceRunSpeed * Scale;
                case HuntClip.CrouchWalk: return SourceCrouchWalkSpeed * Scale;
                default: return 0f;
            }
        }

        /// <summary>How far ahead of the body the headroom probe reaches at the given speed.</summary>
        internal float ProbeLookahead(float speed)
        {
            return BodyRadius + Math.Max(0f, speed) * CrouchLeadSeconds;
        }
    }
}

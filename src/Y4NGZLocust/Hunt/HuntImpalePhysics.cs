using System;

namespace Y4NGZLocust
{
    /// <summary>Minimal pure-C# 3D vector for unit-tested hitbox, release velocity and impact math.</summary>
    internal readonly struct HuntVec3
    {
        internal static readonly HuntVec3 Zero = new HuntVec3(0f, 0f, 0f);

        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;

        internal HuntVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal bool IsFinite =>
            !float.IsNaN(X) && !float.IsInfinity(X)
            && !float.IsNaN(Y) && !float.IsInfinity(Y)
            && !float.IsNaN(Z) && !float.IsInfinity(Z);

        internal float SqrMagnitude => X * X + Y * Y + Z * Z;

        internal float Magnitude => (float)Math.Sqrt(SqrMagnitude);

        internal static float Dot(HuntVec3 a, HuntVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static HuntVec3 operator +(HuntVec3 a, HuntVec3 b) => new HuntVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static HuntVec3 operator -(HuntVec3 a, HuntVec3 b) => new HuntVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static HuntVec3 operator *(HuntVec3 a, float s) => new HuntVec3(a.X * s, a.Y * s, a.Z * s);

        internal static HuntVec3 Lerp(HuntVec3 a, HuntVec3 b, float t)
        {
            return new HuntVec3(
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t,
                a.Z + (b.Z - a.Z) * t);
        }
    }

    /// <summary>Mutable pure state for one flung corpse's wall/floor impact tracker.</summary>
    internal struct HuntThrownCorpseState
    {
        internal float ElapsedSeconds;
        internal float SettledSeconds;
        internal float CooldownRemaining;
        internal int SplatterCount;
        internal bool GibAttempted;
        internal bool Disarmed;
    }

    /// <summary>Pure decision produced when a flung corpse strikes solid world geometry.</summary>
    internal readonly struct HuntCorpseImpactDecision
    {
        internal readonly bool ShouldSplatter;
        internal readonly float SplatterScale;
        internal readonly bool ShouldRequestGib;
        internal readonly bool ShouldDisarm;

        internal HuntCorpseImpactDecision(bool shouldSplatter, float splatterScale, bool shouldRequestGib, bool shouldDisarm)
        {
            ShouldSplatter = shouldSplatter;
            SplatterScale = splatterScale;
            ShouldRequestGib = shouldRequestGib;
            ShouldDisarm = shouldDisarm;
        }
    }

    /// <summary>
    /// Pure 3D segment-to-capsule needle hitbox math, ballistic fling velocity blending/clamping,
    /// and thrown-corpse impact speed gating. Linked directly into <c>tests/LocustHuntRegression</c>.
    /// </summary>
    internal static class HuntImpalePhysics
    {
        // Needle hitbox & player torso capsule geometry.
        internal const float BladeCapsuleRadius = 0.24f;
        internal const float PlayerCapsuleRadius = 0.32f;
        internal const float PlayerCapsuleBottomOffset = 0.35f;
        internal const float PlayerCapsuleDefaultTopOffset = 1.55f;
        internal const float PlayerCapsuleMinTopOffset = 0.90f;
        internal const float PlayerCapsuleMaxTopOffset = 1.75f;

        // Release fling blending & safety bounds.
        internal const float MeasuredVelocityBlendWeight = 0.35f;
        internal const float MinMeasuredVelocityForBlendMps = 3.0f;
        internal const float MinMeasuredAlignmentDot = 0.25f;
        internal const float MinReleaseSpeedMps = 12.0f;
        internal const float MaxReleaseSpeedMps = 22.0f;
        internal const float GentleDropMaxSpeedMps = 1.25f;
        internal const float GentleDropMaxUpSpeedMps = 0.50f;

        // Flung corpse wall/floor impact tracking & BloodFX gates.
        internal const float MaxTrackSeconds = 2.5f;
        internal const float SplatterMinSpeedMps = 5.5f;
        internal const float GibMinSpeedMps = 8.5f;
        internal const float MinNormalApproachSpeedMps = 2.0f;
        internal const float ImpactCooldownSeconds = 0.14f;
        internal const int MaxSplatterImpacts = 3;
        internal const float SettleSpeedMps = 1.0f;
        internal const float SettleDurationSeconds = 0.35f;
        internal const float MinSplatterScale = 0.70f;
        internal const float MaxSplatterScale = 1.80f;

        /// <summary>
        /// Exact squared distance between 3D line segments [p1, q1] and [p2, q2]
        /// (Ericson, Real-Time Collision Detection), returning both closest points.
        /// </summary>
        internal static float SegmentSegmentDistanceSq(
            HuntVec3 p1,
            HuntVec3 q1,
            HuntVec3 p2,
            HuntVec3 q2,
            out HuntVec3 closestOnFirst,
            out HuntVec3 closestOnSecond)
        {
            const float epsilon = 1e-6f;
            HuntVec3 d1 = q1 - p1;
            HuntVec3 d2 = q2 - p2;
            HuntVec3 r = p1 - p2;
            float a = HuntVec3.Dot(d1, d1);
            float e = HuntVec3.Dot(d2, d2);
            float f = HuntVec3.Dot(d2, r);

            float s;
            float t;
            if (a <= epsilon && e <= epsilon)
            {
                closestOnFirst = p1;
                closestOnSecond = p2;
                return (p1 - p2).SqrMagnitude;
            }

            if (a <= epsilon)
            {
                s = 0f;
                t = Clamp01(f / e);
            }
            else
            {
                float c = HuntVec3.Dot(d1, r);
                if (e <= epsilon)
                {
                    t = 0f;
                    s = Clamp01(-c / a);
                }
                else
                {
                    float b = HuntVec3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > epsilon ? Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Clamp01((b - c) / a);
                    }
                }
            }

            closestOnFirst = p1 + d1 * s;
            closestOnSecond = p2 + d2 * t;
            return (closestOnFirst - closestOnSecond).SqrMagnitude;
        }

        /// <summary>
        /// Tests whether a live needle blade segment intersects a player capsule strictly in front
        /// of The Locust (rejecting behind-the-back overlaps and non-finite inputs).
        /// </summary>
        internal static bool TestBladeHit(
            HuntVec3 locustOrigin,
            HuntVec3 locustForward,
            HuntVec3 bladeBase,
            HuntVec3 bladeTip,
            float bladeRadius,
            HuntVec3 playerCapsuleBottom,
            HuntVec3 playerCapsuleTop,
            float playerRadius,
            out HuntVec3 contactPoint,
            out float distanceSq)
        {
            contactPoint = HuntVec3.Zero;
            distanceSq = float.PositiveInfinity;

            if (!locustOrigin.IsFinite || !locustForward.IsFinite
                || !bladeBase.IsFinite || !bladeTip.IsFinite
                || !playerCapsuleBottom.IsFinite || !playerCapsuleTop.IsFinite
                || bladeRadius < 0f || playerRadius < 0f
                || float.IsNaN(bladeRadius) || float.IsNaN(playerRadius))
            {
                return false;
            }

            // Reject targets standing behind The Locust's front plane.
            float fwdLenSq = locustForward.X * locustForward.X + locustForward.Z * locustForward.Z;
            if (fwdLenSq > 1e-6f)
            {
                float invFwd = 1f / (float)Math.Sqrt(fwdLenSq);
                float fx = locustForward.X * invFwd;
                float fz = locustForward.Z * invFwd;
                float px = 0.5f * (playerCapsuleBottom.X + playerCapsuleTop.X) - locustOrigin.X;
                float pz = 0.5f * (playerCapsuleBottom.Z + playerCapsuleTop.Z) - locustOrigin.Z;
                float flatDistSq = px * px + pz * pz;
                if (flatDistSq > 0.0025f && (px * fx + pz * fz) <= 0f)
                    return false;
            }

            float combinedRadius = bladeRadius + playerRadius;
            distanceSq = SegmentSegmentDistanceSq(
                bladeBase,
                bladeTip,
                playerCapsuleBottom,
                playerCapsuleTop,
                out HuntVec3 onBlade,
                out HuntVec3 onPlayer);
            if (distanceSq > combinedRadius * combinedRadius)
                return false;

            contactPoint = HuntVec3.Lerp(onBlade, onPlayer, 0.5f);
            return true;
        }

        /// <summary>
        /// Computes the authoritative ballistic fling velocity at release, blending live measured
        /// socket velocity with the authored world tangent * speed while guarding against NaN/Inf,
        /// slow/stalled framerate spikes, backward jitter and excessive speeds.
        /// </summary>
        internal static HuntVec3 ComputeReleaseVelocity(
            HuntVec3 authoredWorldTangent,
            float authoredSpeedMps,
            HuntVec3 measuredSocketVelocity,
            bool hasMeasuredVelocity,
            bool isGentleDrop)
        {
            if (isGentleDrop)
                return ComputeGentleDropVelocity(measuredSocketVelocity, hasMeasuredVelocity);

            float targetSpeed = float.IsNaN(authoredSpeedMps) || float.IsInfinity(authoredSpeedMps)
                ? MinReleaseSpeedMps
                : Clamp(authoredSpeedMps, MinReleaseSpeedMps, MaxReleaseSpeedMps);

            HuntVec3 authoredDir;
            if (authoredWorldTangent.IsFinite && authoredWorldTangent.SqrMagnitude > 1e-6f)
            {
                float inv = 1f / authoredWorldTangent.Magnitude;
                authoredDir = authoredWorldTangent * inv;
            }
            else
            {
                // Fallback forward-downward unit vector when tangent is degenerate or non-finite.
                const float invFallback = 0.9701425f; // 1 / sqrt(1 + 0.25^2)
                authoredDir = new HuntVec3(0f, -0.25f * invFallback, invFallback);
            }

            HuntVec3 authoredVelocity = authoredDir * targetSpeed;
            if (!hasMeasuredVelocity || !measuredSocketVelocity.IsFinite)
                return authoredVelocity;

            float measuredSpeed = measuredSocketVelocity.Magnitude;
            if (measuredSpeed < MinMeasuredVelocityForBlendMps)
                return authoredVelocity;

            HuntVec3 measuredDir = measuredSocketVelocity * (1f / measuredSpeed);
            if (HuntVec3.Dot(measuredDir, authoredDir) < MinMeasuredAlignmentDot)
                return authoredVelocity;

            float clampedMeasuredSpeed = Clamp(measuredSpeed, MinReleaseSpeedMps, MaxReleaseSpeedMps);
            HuntVec3 clampedMeasured = measuredDir * clampedMeasuredSpeed;
            HuntVec3 blended = HuntVec3.Lerp(authoredVelocity, clampedMeasured, MeasuredVelocityBlendWeight);
            if (!blended.IsFinite || blended.SqrMagnitude <= 1e-6f)
                return authoredVelocity;

            float blendedSpeed = blended.Magnitude;
            float finalSpeed = Clamp(blendedSpeed, MinReleaseSpeedMps, MaxReleaseSpeedMps);
            return blended * (finalSpeed / blendedSpeed);
        }

        /// <summary>Gentle drop velocity when stunned or aborted before release (never a violent throw).</summary>
        internal static HuntVec3 ComputeGentleDropVelocity(HuntVec3 measuredSocketVelocity, bool hasMeasuredVelocity)
        {
            if (!hasMeasuredVelocity || !measuredSocketVelocity.IsFinite)
                return HuntVec3.Zero;

            float y = Math.Min(measuredSocketVelocity.Y, GentleDropMaxUpSpeedMps);
            var damped = new HuntVec3(measuredSocketVelocity.X * 0.15f, y * 0.15f, measuredSocketVelocity.Z * 0.15f);
            float speed = damped.Magnitude;
            if (speed <= 1e-4f)
                return HuntVec3.Zero;
            if (speed > GentleDropMaxSpeedMps)
                damped *= GentleDropMaxSpeedMps / speed;
            return damped;
        }

        /// <summary>
        /// Advances lifetime, impact cooldown and settle timers for a flung corpse.
        /// Returns false once the tracker should disarm.
        /// </summary>
        internal static bool AdvanceThrownCorpse(
            ref HuntThrownCorpseState state,
            float deltaTime,
            float currentSpeedMps,
            bool corpseAliveAndFree,
            bool alreadyGibbed)
        {
            if (state.Disarmed || !corpseAliveAndFree || alreadyGibbed)
            {
                state.Disarmed = true;
                return false;
            }

            float dt = deltaTime > 0f && !float.IsNaN(deltaTime) && !float.IsInfinity(deltaTime) ? deltaTime : 0f;
            state.ElapsedSeconds += dt;
            if (state.CooldownRemaining > 0f)
                state.CooldownRemaining = Math.Max(0f, state.CooldownRemaining - dt);

            if (state.ElapsedSeconds >= MaxTrackSeconds)
            {
                state.Disarmed = true;
                return false;
            }

            float speed = !float.IsNaN(currentSpeedMps) && !float.IsInfinity(currentSpeedMps) ? Math.Abs(currentSpeedMps) : 0f;
            if (speed < SettleSpeedMps)
            {
                state.SettledSeconds += dt;
                if (state.SettledSeconds >= SettleDurationSeconds)
                {
                    state.Disarmed = true;
                    return false;
                }
            }
            else
            {
                state.SettledSeconds = 0f;
            }

            return true;
        }

        /// <summary>
        /// Evaluates a solid wall/floor impact of a flung corpse.
        /// Gates client-local splatter at <see cref="SplatterMinSpeedMps"/> (capped by <see cref="MaxSplatterImpacts"/>)
        /// and host-only gib detonation at <see cref="GibMinSpeedMps"/> (at most once per throw).
        /// </summary>
        internal static HuntCorpseImpactDecision EvaluateCorpseImpact(
            ref HuntThrownCorpseState state,
            HuntVec3 impactVelocity,
            HuntVec3 surfaceNormal,
            bool isServer,
            bool alreadyGibbed)
        {
            if (state.Disarmed || alreadyGibbed)
            {
                state.Disarmed = true;
                return new HuntCorpseImpactDecision(false, 0f, false, true);
            }

            if (!impactVelocity.IsFinite || !surfaceNormal.IsFinite || surfaceNormal.SqrMagnitude <= 1e-4f)
                return new HuntCorpseImpactDecision(false, 0f, false, false);

            if (state.CooldownRemaining > 0f)
                return new HuntCorpseImpactDecision(false, 0f, false, false);

            HuntVec3 unitNormal = surfaceNormal * (1f / surfaceNormal.Magnitude);
            float approachSpeed = -HuntVec3.Dot(impactVelocity, unitNormal);
            if (approachSpeed < MinNormalApproachSpeedMps)
                return new HuntCorpseImpactDecision(false, 0f, false, false);

            float speed = impactVelocity.Magnitude;
            if (speed < SplatterMinSpeedMps)
                return new HuntCorpseImpactDecision(false, 0f, false, false);

            bool shouldSplatter = state.SplatterCount < MaxSplatterImpacts;
            float splatterScale = shouldSplatter ? Clamp(speed / 12f, MinSplatterScale, MaxSplatterScale) : 0f;
            if (shouldSplatter)
                state.SplatterCount++;

            bool shouldRequestGib = isServer && !state.GibAttempted && speed >= GibMinSpeedMps;
            if (shouldRequestGib)
                state.GibAttempted = true;

            state.CooldownRemaining = ImpactCooldownSeconds;
            bool shouldDisarm = state.SplatterCount >= MaxSplatterImpacts && (!isServer || state.GibAttempted);
            if (shouldDisarm)
                state.Disarmed = true;

            return new HuntCorpseImpactDecision(shouldSplatter, splatterScale, shouldRequestGib, shouldDisarm);
        }

        private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);

        private static float Clamp(float value, float min, float max) => value < min ? min : (value > max ? max : value);
    }
}

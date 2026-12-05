using System;

namespace Y4NGZLocust
{
    /// <summary>
    /// The four procedural needle-impale attacks authored in <c>y4ngzlocust.bundle</c>.
    /// Values match wire bytes carried in <see cref="HuntSnapshot.AttackKind"/>.
    /// </summary>
    internal enum HuntAttackKind : byte
    {
        None = 0,
        ImpaleThrow = 1,
        ImpaleSlam = 2,
        ImpaleSweep = 3,
        CrouchStab = 4,
    }

    /// <summary>
    /// Lifecycle phase of an impaled corpse carried by <see cref="HuntSnapshot.ImpaleState"/>.
    /// </summary>
    internal enum HuntImpaleState : byte
    {
        None = 0,
        Pinned = 1,
        Flung = 2,
        Dropped = 3,
    }

    /// <summary>
    /// Authored Unity-sampled metadata for one procedural needle-impale attack clip.
    /// </summary>
    internal readonly struct HuntAttackSpec
    {
        internal readonly HuntAttackKind Kind;
        internal readonly HuntClip Clip;
        internal readonly string StateName;
        internal readonly bool UsesLeftNeedle;
        internal readonly string NeedleBoneName;
        internal readonly string SocketBoneName;
        internal readonly string SocketPath;
        internal readonly bool IsCrouched;
        internal readonly float ActiveHitStartSeconds;
        internal readonly float ActiveHitEndSeconds;
        internal readonly float ReleaseSeconds;
        internal readonly float ClipSeconds;
        internal readonly float ReleaseTangentLocalX;
        internal readonly float ReleaseTangentLocalY;
        internal readonly float ReleaseTangentLocalZ;
        internal readonly float ReleaseSpeedMps;
        internal readonly float MaxHeightMeters;

        internal HuntAttackSpec(
            HuntAttackKind kind,
            HuntClip clip,
            string stateName,
            bool usesLeftNeedle,
            string needleBoneName,
            string socketBoneName,
            string socketPath,
            bool isCrouched,
            float activeHitStartSeconds,
            float activeHitEndSeconds,
            float releaseSeconds,
            float clipSeconds,
            float releaseTangentLocalX,
            float releaseTangentLocalY,
            float releaseTangentLocalZ,
            float releaseSpeedMps,
            float maxHeightMeters)
        {
            Kind = kind;
            Clip = clip;
            StateName = stateName;
            UsesLeftNeedle = usesLeftNeedle;
            NeedleBoneName = needleBoneName;
            SocketBoneName = socketBoneName;
            SocketPath = socketPath;
            IsCrouched = isCrouched;
            ActiveHitStartSeconds = activeHitStartSeconds;
            ActiveHitEndSeconds = activeHitEndSeconds;
            ReleaseSeconds = releaseSeconds;
            ClipSeconds = clipSeconds;
            ReleaseTangentLocalX = releaseTangentLocalX;
            ReleaseTangentLocalY = releaseTangentLocalY;
            ReleaseTangentLocalZ = releaseTangentLocalZ;
            ReleaseSpeedMps = releaseSpeedMps;
            MaxHeightMeters = maxHeightMeters;
        }
    }

    /// <summary>
    /// Catalog and selector for The Locust's four procedural needle-impale attacks (three standing,
    /// one low-ceiling crouched). Pure C# so <c>tests/LocustHuntRegression</c> proves every authored
    /// timing, socket path, release vector and ceiling invariant without Unity.
    /// </summary>
    internal static class HuntAttackCatalog
    {
        internal const float Fps = 60f;

        /// <summary>Authored blade length in needle-bone local +Y space (m before LocustScale 1.28).</summary>
        internal const float NeedleBladeLocalLength = 1.0668f;

        /// <summary>Authored ImpaleSocket / ImpaleSocket.L local +Y offset (65% down blade).</summary>
        internal const float SocketLocalY = 0.6934f;

        /// <summary>Maximum allowed height for crouched attacks to stay strictly under low ceilings.</summary>
        internal const float CrouchCeilingLimitMeters = 2.04f;

        internal const string RightNeedleBoneName = "Needle.R";
        internal const string LeftNeedleBoneName = "Needle.L";
        internal const string RightSocketBoneName = "ImpaleSocket";
        internal const string LeftSocketBoneName = "ImpaleSocket.L";

        internal const string RightSocketPath =
            "VisualRoot/Locust_Rig/Locust/Root/SMILE/LowerTorso/MiddleTorso/UpperTorso/UpperArm.R/LowerArm.R/Needle.R/ImpaleSocket";

        internal const string LeftSocketPath =
            "VisualRoot/Locust_Rig/Locust/Root/SMILE/LowerTorso/MiddleTorso/UpperTorso/UpperArm.L/LowerArm.L/Needle.L/ImpaleSocket.L";

        internal static readonly HuntAttackSpec ImpaleThrow = new HuntAttackSpec(
            HuntAttackKind.ImpaleThrow,
            HuntClip.ImpaleThrow,
            "ImpaleThrow",
            usesLeftNeedle: false,
            RightNeedleBoneName,
            RightSocketBoneName,
            RightSocketPath,
            isCrouched: false,
            activeHitStartSeconds: 15f / Fps,
            activeHitEndSeconds: 27f / Fps,
            releaseSeconds: 107f / Fps,
            clipSeconds: 144f / Fps,
            releaseTangentLocalX: -0.927f,
            releaseTangentLocalY: -0.265f,
            releaseTangentLocalZ: 0.265f,
            releaseSpeedMps: 15.463f,
            maxHeightMeters: 3.471f);

        internal static readonly HuntAttackSpec ImpaleSlam = new HuntAttackSpec(
            HuntAttackKind.ImpaleSlam,
            HuntClip.ImpaleSlam,
            "ImpaleSlam",
            usesLeftNeedle: true,
            LeftNeedleBoneName,
            LeftSocketBoneName,
            LeftSocketPath,
            isCrouched: false,
            activeHitStartSeconds: 21f / Fps,
            activeHitEndSeconds: 33f / Fps,
            releaseSeconds: 93f / Fps,
            clipSeconds: 144f / Fps,
            releaseTangentLocalX: 0.061f,
            releaseTangentLocalY: -0.810f,
            releaseTangentLocalZ: 0.583f,
            releaseSpeedMps: 16.754f,
            maxHeightMeters: 3.472f);

        internal static readonly HuntAttackSpec ImpaleSweep = new HuntAttackSpec(
            HuntAttackKind.ImpaleSweep,
            HuntClip.ImpaleSweep,
            "ImpaleSweep",
            usesLeftNeedle: false,
            RightNeedleBoneName,
            RightSocketBoneName,
            RightSocketPath,
            isCrouched: false,
            activeHitStartSeconds: 21f / Fps,
            activeHitEndSeconds: 51f / Fps,
            releaseSeconds: 54f / Fps,
            clipSeconds: 132f / Fps,
            releaseTangentLocalX: -0.975f,
            releaseTangentLocalY: -0.171f,
            releaseTangentLocalZ: 0.143f,
            releaseSpeedMps: 15.456f,
            maxHeightMeters: 3.472f);

        internal static readonly HuntAttackSpec CrouchStab = new HuntAttackSpec(
            HuntAttackKind.CrouchStab,
            HuntClip.CrouchStab,
            "CrouchStab",
            usesLeftNeedle: false,
            RightNeedleBoneName,
            RightSocketBoneName,
            RightSocketPath,
            isCrouched: true,
            activeHitStartSeconds: 17f / Fps,
            activeHitEndSeconds: 31f / Fps,
            releaseSeconds: 53f / Fps,
            clipSeconds: 108f / Fps,
            releaseTangentLocalX: -0.966f,
            releaseTangentLocalY: -0.171f,
            releaseTangentLocalZ: 0.193f,
            releaseSpeedMps: 15.702f,
            maxHeightMeters: 1.955f);

        internal static readonly HuntAttackSpec[] All =
        {
            ImpaleThrow,
            ImpaleSlam,
            ImpaleSweep,
            CrouchStab,
        };

        private static readonly HuntAttackKind[] StandingAttacks =
        {
            HuntAttackKind.ImpaleThrow,
            HuntAttackKind.ImpaleSlam,
            HuntAttackKind.ImpaleSweep,
        };

        internal static bool IsStanding(HuntAttackKind kind)
        {
            return kind == HuntAttackKind.ImpaleThrow
                || kind == HuntAttackKind.ImpaleSlam
                || kind == HuntAttackKind.ImpaleSweep;
        }

        internal static bool TryGet(HuntAttackKind kind, out HuntAttackSpec spec)
        {
            switch (kind)
            {
                case HuntAttackKind.ImpaleThrow:
                    spec = ImpaleThrow;
                    return true;
                case HuntAttackKind.ImpaleSlam:
                    spec = ImpaleSlam;
                    return true;
                case HuntAttackKind.ImpaleSweep:
                    spec = ImpaleSweep;
                    return true;
                case HuntAttackKind.CrouchStab:
                    spec = CrouchStab;
                    return true;
                default:
                    spec = default;
                    return false;
            }
        }

        internal static HuntAttackSpec GetOrFallback(HuntAttackKind kind, bool crouched)
        {
            if (TryGet(kind, out HuntAttackSpec spec))
                return spec;
            return crouched ? CrouchStab : ImpaleThrow;
        }

        internal static HuntClip ClipFor(HuntAttackKind kind, bool crouched)
        {
            return GetOrFallback(kind, crouched).Clip;
        }

        /// <summary>
        /// Selects the next attack kind. While crouched, always returns <see cref="HuntAttackKind.CrouchStab"/>.
        /// While standing, chooses among the three standing attacks without repeating <paramref name="lastStanding"/>
        /// back-to-back.
        /// </summary>
        internal static HuntAttackKind Select(bool crouched, HuntAttackKind lastStanding, Func<int, int> nextInt)
        {
            if (crouched)
                return HuntAttackKind.CrouchStab;

            bool excludeLast = IsStanding(lastStanding);
            int choices = excludeLast ? StandingAttacks.Length - 1 : StandingAttacks.Length;
            int pick = nextInt != null ? nextInt(choices) : 0;
            if (pick < 0)
                pick = 0;
            else if (pick >= choices)
                pick %= choices;

            int seen = 0;
            for (int i = 0; i < StandingAttacks.Length; i++)
            {
                HuntAttackKind candidate = StandingAttacks[i];
                if (excludeLast && candidate == lastStanding)
                    continue;
                if (seen == pick)
                    return candidate;
                seen++;
            }

            return HuntAttackKind.ImpaleThrow;
        }
    }
}

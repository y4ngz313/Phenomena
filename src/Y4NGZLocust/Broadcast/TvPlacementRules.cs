using System;
using System.Collections.Generic;
using static System.FormattableString;

namespace Y4NGZLocust.Broadcast
{
    internal enum TvPlacementStatus : byte { Pending = 0, Placed = 1, GaveUp = 2 }

    // What one server Tick does while the TV is unplaced.
    internal enum TvTickStep : byte
    {
        Wait = 0,   // between sweeps, before the retry time
        Search = 1, // start a sweep, or resume the one in flight
        GiveUp = 2, // the bound has passed, whatever is in flight
    }

    // The first rule a candidate spot breaks, in the order Judge checks them: the never-relaxed geometry rules, line
    // of sight, then the two distance verdicts. A later ladder step relaxes only the distances and the clear ring, so
    // only a spot turned down for one of those is asked for again.
    internal enum TvSpotVerdict : byte
    {
        Accepted = 0,
        ObjectiveRoom = 1,   // another mod's objective room
        DoorwayView = 2,     // the doorway the TV faces does not see the whole screen
        Cluttered = 3,       // a collider stands inside the clear ring
        CeilingTooLow = 4,   // the crawl-out floor has less free height than RequiredHeadroom, or an unmeasured one
        SeenByPlayer = 5,    // a living player has line of sight to the TV
        TooNearEntrance = 6, // Core's measured entrance path is unmeasured or shorter than the step's MinEntranceDistance
        PlayerTooClose = 7,  // a living player is nearer than the step's MinPlayerDistance
    }

    // One rung of the relax ladder: Core's entrance-path minimum, the player distance and the clear ring for that attempt.
    internal readonly struct TvLadderStep
    {
        public readonly float MinEntranceDistance;
        public readonly float MinPlayerDistance;
        public readonly float Ring;

        public TvLadderStep(float minEntranceDistance, float minPlayerDistance, float ring)
        {
            MinEntranceDistance = minEntranceDistance;
            MinPlayerDistance = minPlayerDistance;
            Ring = ring;
        }
    }

    internal static class TvPlacementRules
    {
        // Core's own MinEntranceDistance default; the ladder never asks for less.
        internal const float EntranceFloorMeters = 24f;
        // The closest a living player may be once every step is spent (never raises a lower config value).
        internal const float PlayerFloorMeters = 8f;
        // Config, midpoint, floor.
        internal const int LadderSteps = 3;
        // Players move, so a sweep in which players turned down at least one offer is tried again this often
        // (ShouldRetry). The whole search, a sweep in flight included, ends GiveUpSeconds after the first Tick.
        internal const double RetryIntervalSeconds = 5.0;
        internal const double GiveUpSeconds = 90.0;
        // Core aims the TV from the tile centre at the doorway; a spot pushed far enough off centre to turn the
        // screen more than this away from the doorway no longer faces it.
        internal const float MaxDoorwayYawDegrees = 45f;
        // Another mod's optional objective (Wesley's Interiors), as the Kettleman's cauldron excludes it.
        internal const string WesleyObjectiveType = "WesleysInteriorTools.Features.OptionalObjectivePrefab";
        // The Locust's root stands this far above the floor (measured in the bundle's pose checks), and the crawl-out
        // keeps this much room above its highest point.
        internal const float RootFloorOffset = 0.06f;
        internal const float HeadroomMargin = 0.15f;
        // The clear ring's rungs after the configured value. It never shrinks below RingFloorMeters: the crawl-out
        // reaches about 0.97 m past the front of the TV's box.
        internal const float RingStepMeters = 1.25f;
        internal const float RingFloorMeters = 1f;

        private static readonly string[] VerdictWords = { "accepted", "objective", "view", "clutter", "ceiling", "seen", "entrance", "near" };

        // Steps from the config values down to the floors, all together; repeated steps are dropped, so a config
        // already at its floors gives one step. A missing or non-finite value counts as its floor; the entrance value
        // is never below Core's 24 m, and a player value below 8 m or a ring at or below 1.0 m stays as it is.
        internal static TvLadderStep[] Ladder(float entranceConfig, float playerConfig, float ringConfig)
        {
            float entrance = IsFinite(entranceConfig) ? Math.Max(entranceConfig, EntranceFloorMeters) : EntranceFloorMeters;
            float player = IsFinite(playerConfig) ? Math.Max(playerConfig, 0f) : PlayerFloorMeters;
            float playerFloor = Math.Min(player, PlayerFloorMeters);
            float ring = IsFinite(ringConfig) ? Math.Max(ringConfig, 0f) : RingFloorMeters;
            var steps = new List<TvLadderStep>(LadderSteps);
            for (int i = 0; i < LadderSteps; i++)
            {
                var step = i == LadderSteps - 1
                    ? new TvLadderStep(EntranceFloorMeters, playerFloor, RingAt(ring, i))
                    : new TvLadderStep(Lerp(entrance, EntranceFloorMeters, i), Lerp(player, playerFloor, i), RingAt(ring, i));
                if (steps.Count == 0 || !SameStep(steps[steps.Count - 1], step))
                    steps.Add(step);
            }

            return steps.ToArray();
        }

        // Free height the crawl-out floor needs, from the floor: the crawl-out's highest point above the root, the
        // root's height above the floor and the margin.
        internal static float RequiredHeadroom(float crawlOutTop) => crawlOutTop + RootFloorOffset + HeadroomMargin;

        // The verdict for one spot from what the job measured there. A non-finite free height counts as too low, a
        // non-finite entrance path (a Core tier that ignored the entrance distance) as too near the entrance and a NaN
        // player distance as too close.
        internal static TvSpotVerdict Judge(bool objectiveRoom, bool doorwaySeesScreen, bool ringClear,
            float freeHeightMeters, float requiredHeadroomMeters, bool seenByPlayer, float entrancePathMeters,
            float nearestPlayerMeters, TvLadderStep step)
        {
            if (objectiveRoom)
                return TvSpotVerdict.ObjectiveRoom;
            if (!doorwaySeesScreen)
                return TvSpotVerdict.DoorwayView;
            if (!ringClear)
                return TvSpotVerdict.Cluttered;
            if (!IsFinite(freeHeightMeters) || freeHeightMeters < requiredHeadroomMeters)
                return TvSpotVerdict.CeilingTooLow;
            if (seenByPlayer)
                return TvSpotVerdict.SeenByPlayer;
            if (!IsFinite(entrancePathMeters) || entrancePathMeters < step.MinEntranceDistance)
                return TvSpotVerdict.TooNearEntrance;
            return nearestPlayerMeters >= step.MinPlayerDistance ? TvSpotVerdict.Accepted : TvSpotVerdict.PlayerTooClose;
        }

        // Whether a spot turned down at one step may pass at the next: only a verdict whose limit the step lowers.
        internal static bool Relaxes(TvSpotVerdict verdict, TvLadderStep from, TvLadderStep to)
        {
            switch (verdict)
            {
                case TvSpotVerdict.Cluttered:
                    return to.Ring < from.Ring;
                case TvSpotVerdict.TooNearEntrance:
                    return to.MinEntranceDistance < from.MinEntranceDistance;
                case TvSpotVerdict.PlayerTooClose:
                    return to.MinPlayerDistance < from.MinPlayerDistance;
                default:
                    return false;
            }
        }

        // Seen and near are the rejects players can change. Core's offers and the room's geometry stay as they are
        // between sweeps.
        internal static bool IsPlayerDependent(TvSpotVerdict verdict)
            => verdict == TvSpotVerdict.SeenByPlayer || verdict == TvSpotVerdict.PlayerTooClose;

        // After a sweep that found no spot: try again when no TV is placed yet, Core offered a tile and at least one
        // reject of the sweep depended on players, whatever the other offers were rejected for. Once at least one TV
        // is already placed, stop cleanly with the placed set rather than stalling the encounter for extra TVs.
        internal static bool ShouldRetry(int offered, int playerRejects)
            => offered > 0 && playerRejects > 0;

        internal static bool ShouldRetry(int offered, int playerRejects, int placedCount)
            => placedCount == 0 && ShouldRetry(offered, playerRejects);

        // When placement finishes early (sweep exhausted, deadline or error): succeed cleanly if >= 1 TV placed.
        internal static TvPlacementStatus SettleEarly(int placedCount)
            => placedCount > 0 ? TvPlacementStatus.Placed : TvPlacementStatus.GaveUp;

        // The non-zero reject counts in Summary's words, such as "view 2, near 1"; "none" when there are none.
        internal static string RejectList(IReadOnlyList<int> byVerdict, int reserved)
        {
            var parts = new List<string>();
            for (int i = 1; i < byVerdict.Count && i < VerdictWords.Length; i++)
            {
                if (byVerdict[i] > 0)
                    parts.Add(Invariant($"{VerdictWords[i]} {byVerdict[i]}"));
            }

            if (reserved > 0)
                parts.Add(Invariant($"reserved {reserved}"));
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        // Why the search ended with no TV, in words: Core offered no tile at all, or the Locust's own checks turned down
        // the tiles it offered (with the last one and its reason); led by the bound when the bound ended it.
        internal static string GiveUpReason(bool deadline, int sweeps, int offeredTiles, IReadOnlyList<int> byVerdict,
            int reserved, string lastReject)
        {
            string who = offeredTiles == 0
                ? "Core offered no tile at any step (Core's reasons are in its PLAN_FAIL lines)"
                : Invariant($"Core offered {offeredTiles} tile(s); the Locust's own checks rejected them: {RejectList(byVerdict, reserved)}; last reject {lastReject ?? "none"}");
            return deadline ? Invariant($"the {GiveUpSeconds:0} s bound ended the search after {sweeps} sweep(s); {who}") : who;
        }

        // Check 1 from its measurements: the screen turns toward the doorway and no line to it is blocked.
        internal static bool SeesScreen(float yawOffDegrees, int blockedLines)
            => yawOffDegrees <= MaxDoorwayYawDegrees && blockedLines == 0;

        // The step for one Tick, checked before a sweep starts or resumes.
        internal static TvTickStep TickStep(double startedAt, double now, bool sweeping, double retryAt)
            => Expired(startedAt, now) ? TvTickStep.GiveUp
                : sweeping || now >= retryAt ? TvTickStep.Search : TvTickStep.Wait;

        // What a judged spot settles: Placed only for an accepted spot before the bound, GaveUp at or after the bound
        // whatever the verdict, otherwise Pending (the tile is excluded and the search goes on).
        internal static TvPlacementStatus Outcome(TvSpotVerdict verdict, double startedAt, double now)
            => Expired(startedAt, now) ? TvPlacementStatus.GaveUp
                : verdict == TvSpotVerdict.Accepted ? TvPlacementStatus.Placed : TvPlacementStatus.Pending;

        internal static bool IsObjectiveTileName(string tileName)
            => tileName != null && tileName.IndexOf("Objective", StringComparison.OrdinalIgnoreCase) >= 0;

        internal static bool IsObjectiveComponent(string typeFullName)
            => string.Equals(typeFullName, WesleyObjectiveType, StringComparison.Ordinal);

        private static float Lerp(float from, float to, int step)
            => from + (to - from) * step / (LadderSteps - 1);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        // The ring for step i: the configured value, then RingStepMeters, then RingFloorMeters, never above the
        // configured value. A configured value at or below RingFloorMeters is used at every step.
        private static float RingAt(float ring, int step)
            => step == 0 || ring <= RingFloorMeters ? ring : Math.Min(ring, step == 1 ? RingStepMeters : RingFloorMeters);

        private static bool Expired(double startedAt, double now) => now >= startedAt + GiveUpSeconds;

        private static bool SameStep(TvLadderStep a, TvLadderStep b)
            => a.MinEntranceDistance == b.MinEntranceDistance && a.MinPlayerDistance == b.MinPlayerDistance && a.Ring == b.Ring;
    }
}

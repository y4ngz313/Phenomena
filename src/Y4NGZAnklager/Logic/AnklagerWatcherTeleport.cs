using System;

namespace Y4NGZAnklager
{
    /// <summary>Where a teleport may land: the ring around a centre and the distance the mode prefers.</summary>
    internal struct AnklagerWatcherTeleportArea
    {
        internal float CenterX, CenterY, CenterZ;
        internal float Min, Max, Want;
    }

    /// <summary>One NavMesh point a teleport could land on, as the host measured it.</summary>
    internal struct AnklagerWatcherSpot
    {
        internal float X, Y, Z;
        /// <summary>The point lies in a narrow passage.</summary>
        internal bool Narrow;
        /// <summary>The target's eyes see the body standing at the point.</summary>
        internal bool Seen;
        /// <summary>From the head at the point, a line reaches the target's eyes, centre or feet.</summary>
        internal bool Exposed;
        /// <summary>The body fits, and no player or creature stands within <see cref="AnklagerWatcherTuning.CharacterClearance"/>.</summary>
        internal bool Clear;
        /// <summary>The point is inside the ship.</summary>
        internal bool InShip;
        /// <summary>The point is inside the mineshaft elevator's car, which would drive off with it.</summary>
        internal bool InElevator;
    }

    /// <summary>
    /// The teleport's pure rules: when it may teleport, and how the four placement modes score a candidate point.
    /// The modes prefer, they do not forbid: a point the mode dislikes still wins when nothing better exists. Only
    /// points out of range, without room for the body, in the ship or in the elevator car are refused.
    /// </summary>
    internal static class AnklagerWatcherTeleport
    {
        private static readonly float[] StageCooldownShare = { 1.5f, 1.3f, 1f, 0.6f, 0.45f };

        /// <summary>Seconds until the next teleport after one at <paramref name="stage"/>: 30, 26, 20, 12, 9 with the default base of 20; never under 6.</summary>
        internal static float Cooldown(AnklagerStage stage, float baseSeconds)
        {
            float share = (int)stage < StageCooldownShare.Length ? StageCooldownShare[(int)stage] : 1f;
            return Math.Max(AnklagerWatcherTuning.TeleportFloorSeconds, baseSeconds * share);
        }

        /// <summary>
        /// It may teleport now: at least 6 s since the last one, and the scheduled time has come. An urgent
        /// teleport may come half the base cooldown early, never before the 6 s floor.
        /// </summary>
        internal static bool Ready(float now, float last, float next, float baseSeconds, bool urgent)
        {
            if (now - last < AnklagerWatcherTuning.TeleportFloorSeconds)
                return false;

            return now >= (urgent ? next - baseSeconds * AnklagerWatcherTuning.TeleportUrgentShare : next);
        }

        /// <summary>
        /// The ring a mode searches. Around the target from <paramref name="minRange"/> to <paramref name="maxRange"/>
        /// (config), preferring 0.45 of their sum; behind prefers at least 8.6 m; protect searches 1.1 m to 6.1 m
        /// around the midpoint of aggressor and victim, preferring 3 m; judgement stays between 6.7 m and 0.7 of the
        /// blast range, preferring the middle.
        /// </summary>
        internal static AnklagerWatcherTeleportArea Area(AnklagerTeleportMode mode, float targetX, float targetY, float targetZ,
            bool hasVictim, float victimX, float victimY, float victimZ, float minRange, float maxRange, float blastRange)
        {
            var area = new AnklagerWatcherTeleportArea
            {
                CenterX = targetX,
                CenterY = targetY,
                CenterZ = targetZ,
                Min = minRange,
                Max = maxRange,
                Want = (minRange + maxRange) * AnklagerWatcherTuning.TeleportWantShare,
            };
            switch (mode)
            {
                case AnklagerTeleportMode.Protect when hasVictim:
                    area.CenterX = 0.5f * (targetX + victimX);
                    area.CenterY = 0.5f * (targetY + victimY);
                    area.CenterZ = 0.5f * (targetZ + victimZ);
                    area.Min = AnklagerWatcherTuning.ProtectMin;
                    area.Max = AnklagerWatcherTuning.ProtectMax;
                    area.Want = AnklagerWatcherTuning.ProtectWant;
                    break;
                case AnklagerTeleportMode.Judgement:
                    area.Min = Math.Max(minRange, AnklagerWatcherTuning.JudgementMin);
                    area.Max = Math.Max(area.Min + AnklagerWatcherTuning.JudgementSpan, Math.Min(maxRange, blastRange * AnklagerWatcherTuning.JudgementReachShare));
                    area.Want = 0.5f * (area.Min + area.Max);
                    break;
                case AnklagerTeleportMode.Behind:
                    area.Want = Math.Max(minRange, AnklagerWatcherTuning.BehindWant);
                    break;
            }

            area.Max = Math.Max(area.Max, area.Min + AnklagerWatcherTuning.TeleportMinSpan);
            return area;
        }

        /// <summary>
        /// The point lies in the ring and less than 4.95 m above or below the target. Only such points are
        /// scored, and at most <see cref="AnklagerWatcherTuning.TeleportEvaluated"/> of them.
        /// </summary>
        internal static bool InRange(in AnklagerWatcherTeleportArea area, float targetY, in AnklagerWatcherSpot spot)
        {
            double dx = spot.X - area.CenterX;
            double dy = spot.Y - area.CenterY;
            double dz = spot.Z - area.CenterZ;
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return distance >= area.Min && distance <= area.Max && Math.Abs(spot.Y - targetY) < AnklagerWatcherTuning.TeleportMaxRise;
        }

        /// <summary>
        /// The score of a point in range: the closer to the preferred distance the better, plus the mode's
        /// preferences. <paramref name="aimX"/> and <paramref name="aimZ"/> are the target's aim on the ground plane.
        /// Negative infinity refuses the point.
        /// </summary>
        internal static float Score(AnklagerTeleportMode mode, in AnklagerWatcherTeleportArea area, float targetX, float targetZ,
            float aimX, float aimZ, in AnklagerWatcherSpot spot)
        {
            if (!spot.Clear || spot.InShip || spot.InElevator)
                return float.NegativeInfinity;

            double cx = spot.X - area.CenterX;
            double cy = spot.Y - area.CenterY;
            double cz = spot.Z - area.CenterZ;
            double fromCenter = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            double score = -Math.Abs(fromCenter - area.Want) / Math.Max(area.Want, AnklagerUnits.MetresPerUnit);
            double front = Front(targetX, targetZ, aimX, aimZ, spot.X, spot.Z);
            switch (mode)
            {
                case AnklagerTeleportMode.Behind:
                    score += (front < -0.2 ? 2.5 : 0.0) + (spot.Seen ? 0.0 : 1.5) + (spot.Narrow ? 1.0 : 0.0);
                    break;
                case AnklagerTeleportMode.Concealed:
                    score += (spot.Seen ? -2.0 : 2.0) + (front < 0.0 ? 1.0 : 0.0) + (spot.Narrow ? 1.5 : 0.0);
                    break;
                case AnklagerTeleportMode.Protect:
                    score += (spot.Seen ? 2.0 : -2.0) + (front > 0.3 ? 1.5 : 0.0);
                    break;
                case AnklagerTeleportMode.Judgement:
                    score += (spot.Exposed ? 3.0 : -5.0) + (front < -0.2 ? 0.5 : 0.0);
                    break;
            }

            return (float)score;
        }

        /// <summary>
        /// The best of the first <paramref name="count"/> points, scoring at most
        /// <see cref="AnklagerWatcherTuning.TeleportEvaluated"/> points in range in their order; -1 when none is accepted.
        /// </summary>
        internal static int Best(AnklagerTeleportMode mode, in AnklagerWatcherTeleportArea area, float targetX, float targetY, float targetZ,
            float aimX, float aimZ, AnklagerWatcherSpot[] spots, int count)
        {
            int best = -1;
            float bestScore = float.NegativeInfinity;
            int evaluated = 0;
            for (int i = 0; i < count && evaluated < AnklagerWatcherTuning.TeleportEvaluated; i++)
            {
                if (!InRange(area, targetY, spots[i]))
                    continue;

                evaluated++;
                float score = Score(mode, area, targetX, targetZ, aimX, aimZ, spots[i]);
                if (score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            return best;
        }

        /// <summary>
        /// The cosine between the target's aim and the direction from the target to the point, on the ground plane:
        /// 1 straight ahead, -1 straight behind. 0 when either has no length.
        /// </summary>
        internal static double Front(float targetX, float targetZ, float aimX, float aimZ, float x, float z)
        {
            double dx = x - targetX;
            double dz = z - targetZ;
            double length = Math.Sqrt(dx * dx + dz * dz);
            double aimLength = Math.Sqrt((double)aimX * aimX + (double)aimZ * aimZ);
            return length <= 0.0 || aimLength <= 0.0 ? 0.0 : (aimX * dx + aimZ * dz) / (length * aimLength);
        }
    }

    /// <summary>The ship rule: the Anklager never stands, walks or lands inside the ship.</summary>
    internal static class AnklagerWatcherShip
    {
        /// <summary>
        /// How far below the goal's height the NavMesh is sought beside the ship, in metres, in this order: the
        /// ground beside the ship can lie metres below its floor. Each search reaches 5 m.
        /// </summary>
        internal static readonly float[] SampleDrops = { 0f, 5f, 10f };

        /// <summary>
        /// The ground point (<paramref name="x"/>, <paramref name="z"/>) lies beyond the edge of the ship's box grown
        /// by <paramref name="margin"/>, at any height: nothing on or within that box, so nothing in or under the ship.
        /// </summary>
        internal static bool OutsideFootprint(float minX, float minZ, float maxX, float maxZ, float margin, float x, float z)
        {
            return x < minX - margin || x > maxX + margin || z < minZ - margin || z > maxZ + margin;
        }

        /// <summary>
        /// A point on the ground plane outside the ship's box grown by <paramref name="margin"/>, nearest to
        /// (<paramref name="fromX"/>, <paramref name="fromZ"/>): where to stand instead of a goal inside the ship.
        /// From outside the grown box that is the nearest point of its edge; from inside, the nearest edge straight out.
        /// </summary>
        internal static void OutsidePoint(float minX, float minZ, float maxX, float maxZ, float margin, float fromX, float fromZ, out float x, out float z)
        {
            minX -= margin;
            minZ -= margin;
            maxX += margin;
            maxZ += margin;
            bool inside = fromX > minX && fromX < maxX && fromZ > minZ && fromZ < maxZ;
            if (!inside)
            {
                x = fromX < minX ? minX : fromX > maxX ? maxX : fromX;
                z = fromZ < minZ ? minZ : fromZ > maxZ ? maxZ : fromZ;
                return;
            }

            float toMinX = fromX - minX;
            float toMaxX = maxX - fromX;
            float toMinZ = fromZ - minZ;
            float toMaxZ = maxZ - fromZ;
            float nearest = Math.Min(Math.Min(toMinX, toMaxX), Math.Min(toMinZ, toMaxZ));
            x = fromX;
            z = fromZ;
            if (nearest == toMinX)
                x = minX;
            else if (nearest == toMaxX)
                x = maxX;
            else if (nearest == toMinZ)
                z = minZ;
            else
                z = maxZ;
        }
    }
}

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The haunt's fixed numbers and config defaults. Distances come from the original's Source
    /// units at <see cref="MetresPerSourceUnit"/>.
    /// </summary>
    internal static class BoiledOneHauntTuning
    {
        public const float MetresPerSourceUnit = 0.01905f;

        /// <summary>Seconds after spawn before the first target is picked.</summary>
        public const float StartDelaySeconds = 2f;

        /// <summary>Seconds after which the host leaves Killing when nobody ended the kill.</summary>
        public const float KillLimitSeconds = 8f;

        /// <summary>
        /// This mod's own number, with no Source origin: after a kill ends, its target cannot be picked
        /// again for this long, so a death still on its way to the host is not taken for a living player.
        /// </summary>
        public const float KillVictimRepickDelaySeconds = 2f;

        /// <summary>Half the side of the square around the target (600 units = 11.43 m).</summary>
        public const float PlacementHalfExtent = 600f * MetresPerSourceUnit;

        /// <summary>A placement must be farther than this from the target (120 units = 2.286 m &gt; 1.7145 m proximity kill).</summary>
        public const float PlacementMinDistance = 120f * MetresPerSourceUnit;

        /// <summary>Maximum 3D distance from the target for a nightmare-flash aligned placement.</summary>
        public const float NightmarePlacementMaxDistance = PlacementHalfExtent;

        /// <summary>Maximum 3D distance from the target for a Stage 2 medium visible sighting.</summary>
        public const float SightingMaxDistance = 12f;

        /// <summary>
        /// Half-angle cone (degrees around <c>playerEye.forward</c>) counting as direct eye contact
        /// during a Stage 2 sighting to accelerate the apparition vanish.
        /// </summary>
        public const float DirectLookHalfAngleDegrees = 28f;

        /// <summary>How far from a candidate the walkable ground may be (100 units).</summary>
        public const float PlacementGroundSearch = 100f * MetresPerSourceUnit;

        /// <summary>Seconds the creature stays hidden as it moves to a non-instant placement.</summary>
        public const float PlacementHiddenSeconds = 0.1f;

        /// <summary>
        /// Seconds after an apparition dwell expires before the host clears <c>Placed</c>, matching
        /// the D25 vanish glitch-blink peak so Boiled One disappears cleanly under the PNG flash.
        /// </summary>
        public const double VanishHidePeakSeconds = 0.10;

        /// <summary>Turn rate while facing the target (the original's turning speed 16 per 0.1 s think).</summary>
        public const float TurnDegreesPerSecond = 160f;

        public const float CountdownDefaultSeconds = 100f;
        public const float CountdownMinSeconds = 10f;
        public const float CountdownMaxSeconds = 600f;

        public const float RestDefaultSeconds = 50f;
        public const float RestMinSeconds = 0f;
        public const float RestMaxSeconds = 600f;

        /// <summary>Default physical manifestation dwell window before vanishing behind the exit blink.</summary>
        public const float ApparitionDwellDefaultSeconds = 3.5f;
        public const float ApparitionDwellMinSeconds = 1.5f;
        public const float ApparitionDwellMaxSeconds = 10f;

        /// <summary>Shortened Stage 2 sighting dwell once the victim looks directly at Boiled One.</summary>
        public const double LookVanishSeconds = 1.8;

        /// <summary>Minimum Stage 3 apparition dwell so Boiled One never vanishes before the 1.2 s nightmare strobe ends.</summary>
        public const float NightmareMinDwellSeconds = 2.0f;

        /// <summary>
        /// Bounded safety dwell for Stage 4 execution reckoning (longer than the 0.65 s reckoning
        /// lead-in so normal kills always transition via TryBeginKill, yet guaranteed to vanish
        /// rather than park indefinitely if execution is ever interrupted).
        /// </summary>
        public const double Stage4ReckoningSafetyDwellSeconds = 2.15;
    }
}

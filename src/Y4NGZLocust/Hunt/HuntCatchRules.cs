namespace Y4NGZLocust
{
    /// <summary>Conditions under which the host accepts a catch.</summary>
    internal static class HuntCatchRules
    {
        /// <summary>After the kill, the catch holds this long before the Locust roams again.</summary>
        internal const float ReleaseSeconds = 0.3f;

        /// <summary>A player the catch let go alive cannot be caught again this long after the catch ended.</summary>
        internal const float RecatchGraceSeconds = 2.0f;

        internal static float JumpscareSeconds => HuntGait.ClipLength(HuntClip.Jumpscare);

        internal static bool CanBegin(LocustState state, bool stunned, bool catchInProgress, bool victimAlive, bool victimJustReleased,
                                      bool victimTargetable, float horizontalDistance, float verticalDistance, in HuntBody body)
        {
            return (state == LocustState.Roam || state == LocustState.Chase)
                && !stunned
                && !catchInProgress
                && victimAlive
                && !victimJustReleased
                && victimTargetable
                && horizontalDistance <= body.CatchReach
                && verticalDistance <= body.StandHeight;
        }

        /// <summary>
        /// True for a player whose slot vanilla let go on disconnect, which clears both flags. Vanilla's
        /// disconnectedMidGame is not read: it is never cleared, and the next player to join the slot reuses its
        /// PlayerControllerB.
        /// </summary>
        internal static bool VictimLeft(bool isPlayerControlled, bool isPlayerDead) => !isPlayerControlled && !isPlayerDead;
    }
}

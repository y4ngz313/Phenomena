using GameNetcodeStuff;

namespace Y4NGZBoiledOne
{
    public enum BoiledOnePhase : byte { Dormant, Haunting, Resting, Killing }

    public enum BoiledOneKillTrigger : byte { Exhaustion, Proximity }

    /// <summary>
    /// The haunt state the creature's other components read. Find it with
    /// <c>GetComponent&lt;IBoiledOneHaunt&gt;()</c> on the creature's root object.
    /// </summary>
    public interface IBoiledOneHaunt
    {
        /// <summary>
        /// Valid on every machine. Dormant: no target. Haunting: a target, with the countdown
        /// running or frozen. Resting: it let go and waits. Killing: the kill sequence owns the target.
        /// </summary>
        BoiledOnePhase Phase { get; }

        /// <summary>Valid on every machine. Not null in Haunting and Killing, null otherwise.</summary>
        PlayerControllerB Target { get; }

        /// <summary>
        /// Valid on every machine. True while the target is inside the ship: the countdown is
        /// frozen and the creature is hidden. In Killing it follows the target's ship flag too,
        /// without ending the kill.
        /// </summary>
        bool TargetInShip { get; }

        /// <summary>True on the target's own machine only.</summary>
        bool IsLocalTarget { get; }

        /// <summary>
        /// Valid on every machine. True while the creature is physically manifested for its target:
        /// during an active apparition window (Stage 2 sighting, Stage 3 room-lockdown reveal, or
        /// Stage 4 reckoning) while outside the ship, and throughout Killing. False while vanished,
        /// in Dormant or Resting, or while the target is in the ship.
        /// While false the creature's position is stale: do not measure distance to it.
        /// </summary>
        bool IsPresent { get; }

        /// <summary>
        /// Valid on every machine while <see cref="Phase"/> is <see cref="BoiledOnePhase.Killing"/>:
        /// whether the active kill began via proximity walk-in or Stage 4 execution. Defaults to
        /// <see cref="BoiledOneKillTrigger.Exhaustion"/> outside Killing.
        /// </summary>
        BoiledOneKillTrigger KillTrigger { get; }

        /// <summary>
        /// Raised on every machine after Phase, Target, TargetInShip or IsPresent changed, and
        /// once after a late joiner applied the state.
        /// </summary>
        event System.Action StateChanged;

        /// <summary>
        /// Host only. Haunting to Killing; returns true. Returns false in any other phase, while
        /// IsPresent is false, when the target is dead or gone, or while the host's kill switch
        /// is off.
        /// </summary>
        bool TryBeginKill(BoiledOneKillTrigger trigger);

        /// <summary>
        /// Host only. Leaves Killing: a new target at once, with no rest, or Dormant when nobody
        /// is eligible.
        /// </summary>
        void EndKill();
    }
}

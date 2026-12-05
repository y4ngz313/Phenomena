using GameNetcodeStuff;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The host's side of the kill: asks the haunt for a proximity kill, times a running kill
    /// whoever started it, and ends it. Unity-free apart from the player type it compares by
    /// reference, so tests/BoiledOneKillRegression links this file with a fake haunt.
    /// </summary>
    internal sealed class BoiledOneKillHost
    {
        private PlayerControllerB _victim;
        private float _killSeconds;
        private float _secondsSinceRefusal = BoiledOneKillTimeline.ProximityRetrySeconds;

        /// <summary>
        /// One host frame. <paramref name="sqrDistanceMetres"/> is the squared distance between
        /// the creature and the target, and is only read while the haunt says the creature is
        /// present. <paramref name="targetLost"/>: the target is dead, disconnected or gone.
        /// <paramref name="targetInShip"/>: the target's ship flag as the host sees it this frame;
        /// the haunt's own TargetInShip follows the player's flag on the haunt's next tick.
        /// </summary>
        internal void Tick(IBoiledOneHaunt haunt, float sqrDistanceMetres, bool targetLost, bool targetInShip, float deltaTime)
        {
            if (haunt.Phase == BoiledOnePhase.Killing)
            {
                PlayerControllerB victim = haunt.Target;
                if (!ReferenceEquals(victim, _victim))
                {
                    _victim = victim;
                    _killSeconds = 0f;
                }
                else
                {
                    _killSeconds += deltaTime;
                }

                if (BoiledOneKillTimeline.HostEndsKill(_killSeconds, targetLost, targetInShip))
                {
                    _victim = null;
                    haunt.EndKill();
                }
                return;
            }

            _victim = null;
            _secondsSinceRefusal += deltaTime;
            if (BoiledOneKillTimeline.ProximityKillDue(haunt.Phase, haunt.IsPresent, targetInShip, sqrDistanceMetres, _secondsSinceRefusal)
                && !haunt.TryBeginKill(BoiledOneKillTrigger.Proximity))
            {
                _secondsSinceRefusal = 0f;
            }
        }
    }
}

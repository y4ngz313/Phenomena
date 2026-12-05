using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The kill sequence's driver, on the creature's root object on every machine. On the host it
    /// feeds <see cref="BoiledOneKillHost"/> every frame, which alone starts a proximity kill and
    /// ends a running one. On the victim's own machine it starts one <see cref="BoiledOneVictimHold"/>
    /// per kill, when the haunt enters Killing with this machine's player as the target; every other
    /// machine runs no presentation. Without an <see cref="IBoiledOneHaunt"/> on the creature it
    /// disables itself at Start and does nothing.
    /// </summary>
    [DisallowMultipleComponent]
    internal sealed class BoiledOneKill : MonoBehaviour
    {
        private readonly BoiledOneKillHost _host = new BoiledOneKillHost();
        private IBoiledOneHaunt _haunt;
        private EnemyAI _enemy;
        private BoiledOneVictimHold _hold;
        // Whether the previous frame was a kill of this machine's player: a hold starts only on the
        // frame that turns true, so a kill whose hold already ended is not shown twice.
        private bool _wasLocalKill;

        private void Start()
        {
            _haunt = GetComponent<IBoiledOneHaunt>();
            _enemy = GetComponent<EnemyAI>();
            if (_haunt == null || _enemy == null)
                enabled = false;
        }

        private void Update()
        {
            // Before the victim part, so a host who is the victim starts in the frame the kill begins.
            if (_enemy.IsServer && _enemy.IsSpawned)
                TickHost();

            bool localKill = _haunt.Phase == BoiledOnePhase.Killing && _haunt.IsLocalTarget;
            if (localKill && !_wasLocalKill)
                BeginLocalHold(_haunt.Target);
            _wasLocalKill = localKill;
        }

        private void TickHost()
        {
            PlayerControllerB target = _haunt.Target;
            bool targetLost = target == null || target.isPlayerDead || !target.isPlayerControlled || target.disconnectedMidGame;
            // The creature's position is stale while it is not present, so no distance is measured then.
            float sqrDistance = target != null && _haunt.IsPresent
                ? (transform.position - target.transform.position).sqrMagnitude
                : float.PositiveInfinity;
            // The player's flag is current this frame; the haunt's TargetInShip follows it on the haunt's next tick.
            bool targetInShip = _haunt.TargetInShip || (target != null && target.isInHangarShipRoom);
            _host.Tick(_haunt, sqrDistance, targetLost, targetInShip, Time.deltaTime);
        }

        /// <summary>
        /// Starts the victim hold when <paramref name="target"/> is this machine's own player, still
        /// alive and controlled. The hold is added to this object the first time it is needed.
        /// </summary>
        private void BeginLocalHold(PlayerControllerB target)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            if (target == null || game == null || target != game.localPlayerController || !target.IsOwner
                || target.isPlayerDead || !target.isPlayerControlled)
            {
                return;
            }

            if (_hold == null)
            {
                _hold = GetComponent<BoiledOneVictimHold>();
                if (_hold == null)
                    _hold = gameObject.AddComponent<BoiledOneVictimHold>();
            }

            _hold.Begin(target, _haunt, _enemy.creatureAnimator, _haunt.KillTrigger);
        }
    }
}

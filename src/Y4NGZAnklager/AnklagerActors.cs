using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>Turns players and enemies into <see cref="AnklagerActor"/> values and back, on any machine.</summary>
    internal static class AnklagerActors
    {
        /// <summary>The share of an enemy's height at which its eyes are taken to be when it has no eye of its own.</summary>
        private const float EyeHeightShare = 0.85f;

        internal static readonly IAnklagerActorProbe Probe = new PresenceProbe();

        internal static AnklagerActor From(PlayerControllerB player)
        {
            return player == null ? AnklagerActor.None : AnklagerActor.Player((int)player.playerClientId);
        }

        /// <summary>None for an enemy that is not spawned and for an Anklager: it never judges its own kind.</summary>
        internal static AnklagerActor From(EnemyAI enemy)
        {
            return enemy == null || !enemy.IsSpawned || enemy is AnklagerAI ? AnklagerActor.None : AnklagerActor.Enemy(enemy.NetworkObjectId);
        }

        /// <summary>The player object of the actor's slot, also when that player is dead or has left (the slot's object stays); null for an enemy and for nobody. <see cref="IsPresent"/> tells whether somebody alive is in it.</summary>
        internal static PlayerControllerB Player(AnklagerActor actor)
        {
            return actor.IsPlayer && actor.Id <= int.MaxValue ? VictimRpc.FromSlot((int)actor.Id) : null;
        }

        /// <summary>The spawned enemy with the actor's id; null once it despawned, and on a machine that has not spawned it yet.</summary>
        internal static EnemyAI Enemy(AnklagerActor actor)
        {
            NetworkManager network = NetworkManager.Singleton;
            if (!actor.IsEnemy || network == null || network.SpawnManager == null
                || !network.SpawnManager.SpawnedObjects.TryGetValue(actor.Id, out NetworkObject networkObject)
                || networkObject == null)
            {
                return null;
            }

            EnemyAI enemy = networkObject.GetComponent<EnemyAI>();
            return enemy != null ? enemy : networkObject.GetComponentInChildren<EnemyAI>();
        }

        /// <summary>A controlled, living player, or a spawned enemy that is not dead.</summary>
        internal static bool IsPresent(AnklagerActor actor)
        {
            if (actor.IsPlayer)
            {
                PlayerControllerB player = Player(actor);
                return player != null && player.isPlayerControlled && !player.isPlayerDead;
            }

            EnemyAI enemy = Enemy(actor);
            return enemy != null && !enemy.isEnemyDead;
        }

        /// <summary>The name a chat line uses; null for an actor that is gone.</summary>
        internal static string Name(AnklagerActor actor)
        {
            if (actor.IsPlayer)
            {
                PlayerControllerB player = Player(actor);
                return player != null ? player.playerUsername : null;
            }

            EnemyAI enemy = Enemy(actor);
            return enemy != null && enemy.enemyType != null ? enemy.enemyType.enemyName : null;
        }

        /// <summary>
        /// The three points sight and cover are tested against. A player's eyes are its camera; an enemy's are its
        /// eye, or a point high on its body. The centre is halfway between eyes and feet. False for an actor that
        /// is gone.
        /// </summary>
        internal static bool TryGetPoints(AnklagerActor actor, out Vector3 eyes, out Vector3 centre, out Vector3 feet)
        {
            eyes = centre = feet = default;
            if (actor.IsPlayer)
            {
                PlayerControllerB player = Player(actor);
                if (player == null)
                    return false;

                feet = player.transform.position;
                eyes = player.gameplayCamera != null ? player.gameplayCamera.transform.position : feet + 1.6f * Vector3.up;
            }
            else
            {
                EnemyAI enemy = Enemy(actor);
                if (enemy == null)
                    return false;

                feet = enemy.transform.position;
                float height = enemy.agent != null ? enemy.agent.height : 1f;
                eyes = enemy.eye != null ? enemy.eye.position : feet + EyeHeightShare * height * Vector3.up;
            }

            centre = 0.5f * (eyes + feet);
            return true;
        }

        private sealed class PresenceProbe : IAnklagerActorProbe
        {
            public bool IsPresent(AnklagerActor actor) => AnklagerActors.IsPresent(actor);
        }
    }
}

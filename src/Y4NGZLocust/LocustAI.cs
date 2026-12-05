using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    /// <summary>Hidden while its TV broadcasts; it crawls out of the TV or the ship's map screen, then hunts.</summary>
    public sealed partial class LocustAI : EnemyAI
    {
        // This file owns every EnemyAI, NetworkBehaviour and Unity message override of the
        // class. Each override calls base first, then the partial hooks declared below:
        // broadcast hooks, then ship door hooks, then emergence hooks, then hunt hooks.
        // Partial files implement hooks and never add an override or a Unity message method.

        internal const string AnimCrouched = "Crouched";

        private readonly ServerOwnershipGuard _ownership = new ServerOwnershipGuard();

        // Broadcast hooks.
        partial void BroadcastStart();
        partial void BroadcastNetworkSpawn();
        partial void BroadcastNetworkDespawn();
        partial void BroadcastUpdate();
        partial void BroadcastDestroy();

        // Ship door hooks.
        partial void ShipDoorNetworkSpawn();
        partial void ShipDoorUpdate();
        partial void ShipDoorNetworkDespawn();
        partial void ShipDoorDestroy();

        // Emergence hooks.
        partial void EmergenceUpdate();
        partial void EmergenceLateUpdate();
        partial void EmergenceNetworkDespawn();
        partial void EmergenceDestroy();

        // Hunt hooks.
        partial void HuntStart();
        partial void HuntNetworkDespawn();
        partial void HuntUpdate();
        partial void HuntLateUpdate();
        partial void HuntAIInterval();
        partial void HuntCollideWithPlayer(Collider other);
        partial void HuntDestroy();

        public override void Start()
        {
            base.Start();
            moveTowardsDestination = false;
            movingTowardsTargetPlayer = false;
            if (agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = true;
            BroadcastStart();
            HuntStart();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            BroadcastNetworkSpawn();
            ShipDoorNetworkSpawn();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            BroadcastNetworkDespawn();
            ShipDoorNetworkDespawn();
            EmergenceNetworkDespawn();
            HuntNetworkDespawn();
        }

        public override void Update()
        {
            _ownership.Ensure(this, Plugin.Log);
            base.Update();
            BroadcastUpdate();
            ShipDoorUpdate();
            EmergenceUpdate();
            HuntUpdate();
        }

        private void LateUpdate()
        {
            EmergenceLateUpdate();
            HuntLateUpdate();
        }

        public override void DoAIInterval()
        {
            base.DoAIInterval();
            HuntAIInterval();
        }

        public override void OnCollideWithPlayer(Collider other)
        {
            base.OnCollideWithPlayer(other);
            HuntCollideWithPlayer(other);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            BroadcastDestroy();
            ShipDoorDestroy();
            EmergenceDestroy();
            HuntDestroy();
        }
    }
}

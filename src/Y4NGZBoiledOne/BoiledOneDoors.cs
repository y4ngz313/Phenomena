using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZBoiledOne
{
    // One held door: its DoorLock or TerminalAccessibleObject and the host server time the hold ends.
    internal struct BoiledOneHeldDoor : INetworkSerializeByMemcpy, IEquatable<BoiledOneHeldDoor>
    {
        public NetworkBehaviourReference Door;
        public double EndTime;

        public BoiledOneHeldDoor(NetworkBehaviourReference door, double endTime)
        {
            Door = door;
            EndTime = endTime;
        }

        public bool Equals(BoiledOneHeldDoor other)
        {
            return Door.Equals(other.Door) && EndTime.Equals(other.EndTime);
        }

        public override bool Equals(object obj)
        {
            return obj is BoiledOneHeldDoor other && Equals(other);
        }

        public override int GetHashCode()
        {
            return unchecked(Door.GetHashCode() * 397 ^ EndTime.GetHashCode());
        }
    }

    /// <summary>
    /// Locks all eligible doors of the haunted player's DunGen room when a nightmare flash fires,
    /// holding them shut for <c>DoorHoldSeconds</c> via a server-authored <see cref="NetworkList{T}"/>.
    /// Every machine applies the same holds from that list (teammates see locked doors synced too;
    /// keys and lockpickers remain blocked).
    /// </summary>
    internal sealed class BoiledOneDoors : NetworkBehaviour
    {
        private static readonly Func<BoiledOneDoorHold, bool> Alive = hold => hold != null;
        private static readonly Action<BoiledOneDoorHold> AcquireHold = hold => hold.Acquire();
        private static readonly Action<BoiledOneDoorHold> ReleaseHold = hold => hold.Release();

        // Server write, everyone read: late joiners receive it with the spawn.
        private NetworkList<BoiledOneHeldDoor> _held;
        private IBoiledOneHaunt _haunt;
        // Host only: the target for whom the current holds were locked; a target swap releases them immediately.
        private PlayerControllerB _heldTarget;
        private bool _reconcile;

        // The holds this creature applied on this machine, and the ones the list asks for.
        private readonly List<BoiledOneDoorHold> _applied = new List<BoiledOneDoorHold>();
        private readonly List<BoiledOneDoorHold> _desired = new List<BoiledOneDoorHold>();
        // Host-only scratch filled from the round-cached DunGen room map on room lockdown.
        private readonly List<NetworkBehaviour> _roomDoors = new List<NetworkBehaviour>(8);

        private void Awake()
        {
            _held = new NetworkList<BoiledOneHeldDoor>(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
            _haunt = GetComponent<IBoiledOneHaunt>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _held.OnListChanged += OnHeldChanged;
            _reconcile = true;
        }

        public override void OnNetworkDespawn()
        {
            _held.OnListChanged -= OnHeldChanged;
            _heldTarget = null;
            ReleaseApplied();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            if (_held != null)
                _held.OnListChanged -= OnHeldChanged;
            _heldTarget = null;
            ReleaseApplied();
            base.OnDestroy();
        }

        private void OnHeldChanged(NetworkListEvent<BoiledOneHeldDoor> change) => _reconcile = true;

        /// <summary>
        /// Host only: locks every currently eligible lockable door of <paramref name="tileIndex"/>
        /// for <paramref name="holdSeconds"/> seconds starting at <paramref name="now"/>. Returns
        /// true when at least one door was locked.
        /// </summary>
        internal bool LockRoomDoors(int tileIndex, double now, float holdSeconds)
        {
            if (!IsServer || !IsSpawned || _haunt == null)
                return false;
            PlayerControllerB target = _haunt.Target;
            if (_haunt.Phase != BoiledOnePhase.Haunting || _haunt.TargetInShip || target == null
                || target.isInHangarShipRoom || target.isPlayerDead || !target.isPlayerControlled)
                return false;
            if (tileIndex < 0 || !Plugin.ModConfig.DoorsEnabled.Value || holdSeconds <= 0f)
                return false;

            int count = BoiledOneRoomMap.CollectEligibleRoomDoors(tileIndex, _roomDoors);
            if (count == 0)
                return false;

            double endTime = now + holdSeconds;
            _heldTarget = target;
            for (int i = 0; i < count; i++)
                _held.Add(new BoiledOneHeldDoor(new NetworkBehaviourReference(_roomDoors[i]), endTime));
            _roomDoors.Clear();

            // Reconcile immediately on host so a second Boiled One on this frame sees these doors as held.
            Reconcile();
            Plugin.Log.LogInfo(
                $"[BoiledOne] Room lockdown on '{BoiledOneRoomMap.TileName(tileIndex)}': held {count} door(s) for {holdSeconds:F1} s.");
            return true;
        }

        private void Update()
        {
            if (!IsSpawned)
                return;
            if (IsServer)
                HostStep();
            if (_reconcile)
                Reconcile();
        }

        private void HostStep()
        {
            double now = NetworkManager.ServerTime.Time;
            // Holds stay active for the full DoorHoldSeconds even after Boiled One vanishes behind the
            // D25 exit blink, releasing immediately on phase change, ship entry, target death, or swap.
            PlayerControllerB target = _haunt != null ? _haunt.Target : null;
            bool inShip = _haunt == null || _haunt.TargetInShip || target == null || target.isInHangarShipRoom;
            bool sameLiveTarget = target != null && target == _heldTarget && target.isPlayerControlled && !target.isPlayerDead;
            bool keepHolds = BoiledOneDoorRules.KeepHolds(
                _haunt != null && _haunt.Phase == BoiledOnePhase.Haunting,
                inShip,
                sameLiveTarget);
            bool changed = false;
            for (int i = _held.Count - 1; i >= 0; i--)
            {
                if (keepHolds && !BoiledOneDoorRules.Expired(_held[i].EndTime, now))
                    continue;
                _held.RemoveAt(i);
                changed = true;
            }

            if (_held.Count == 0)
                _heldTarget = null;

            if (changed)
                Reconcile();
        }

        // An entry whose door does not resolve yet (not spawned on this machine, or destroyed)
        // keeps the mark, so the next frame tries again; the host removes it at its end time.
        private void Reconcile()
        {
            _reconcile = false;
            _desired.Clear();
            for (int i = 0; i < _held.Count; i++)
            {
                BoiledOneDoorHold hold = _held[i].Door.TryGet(out NetworkBehaviour door, NetworkManager)
                    ? BoiledOneDoorHold.For(door)
                    : null;
                if (hold == null)
                    _reconcile = true;
                else
                    _desired.Add(hold);
            }
            BoiledOneDoorRules.Reconcile(_applied, _desired, Alive, AcquireHold, ReleaseHold);
            _desired.Clear();
        }

        private void ReleaseApplied() => BoiledOneDoorRules.ReleaseAll(_applied, Alive, ReleaseHold);
    }
}

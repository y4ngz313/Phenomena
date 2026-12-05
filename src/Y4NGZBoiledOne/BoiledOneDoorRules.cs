using System;
using System.Collections.Generic;

namespace Y4NGZBoiledOne
{
    internal enum BoiledOneDoorKind : byte { Regular, Big }

    // What the host knows about one room door when evaluating or locking a room.
    internal struct BoiledOneDoorCandidate
    {
        public BoiledOneDoorKind Kind;
        public bool Networked;         // spawned NetworkObject: named the same on every machine
        public bool CanBeLocked;       // DoorLock.canBeLocked (always true for Big doors)
        public bool InShip;
        public bool Locked;            // DoorLock.isLocked
        public bool BeingPicked;       // DoorLock.isPickingLock
        public bool Held;              // already held by any Boiled One
        public bool HasTwin;           // one half of a double door
        public int Twin;               // the other half's index in the same list, when HasTwin
    }

    internal static class BoiledOneDoorRules
    {
        internal static bool Eligible(in BoiledOneDoorCandidate door) => Free(door);

        // Returns true when at least one single door or mutual double-door pair in the room can be locked right now.
        internal static bool HasEligibleRoomDoor(IReadOnlyList<BoiledOneDoorCandidate> candidates)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                BoiledOneDoorCandidate door = candidates[i];
                int twin = TwinOf(candidates, i);
                if (twin < 0)
                {
                    if (Free(door))
                        return true;
                }
                else if (twin > i)
                {
                    if (Free(door) && Free(candidates[twin]))
                        return true;
                }
            }

            return false;
        }

        // Fills selected with every currently lockable door of the room. A double door (two candidates
        // that name each other as Twin) is selected only when both halves pass every rule, and puts
        // both halves in selected. A broken/one-way Twin link leaves the door single.
        internal static void SelectRoomDoors(IReadOnlyList<BoiledOneDoorCandidate> candidates, List<int> selected)
        {
            selected.Clear();
            for (int i = 0; i < candidates.Count; i++)
            {
                BoiledOneDoorCandidate door = candidates[i];
                int twin = TwinOf(candidates, i);
                if (twin < 0)
                {
                    if (Free(door))
                        selected.Add(i);
                }
                else if (twin > i)
                {
                    if (Free(door) && Free(candidates[twin]))
                    {
                        selected.Add(i);
                        selected.Add(twin);
                    }
                }
            }
        }

        private static bool Free(in BoiledOneDoorCandidate door)
            => door.Networked && door.CanBeLocked && !door.InShip && !door.Locked && !door.BeingPicked && !door.Held;

        // The other half of candidate index when the two name each other, else -1.
        private static int TwinOf(IReadOnlyList<BoiledOneDoorCandidate> candidates, int index)
        {
            BoiledOneDoorCandidate door = candidates[index];
            if (!door.HasTwin || door.Twin == index || door.Twin < 0 || door.Twin >= candidates.Count)
                return -1;
            BoiledOneDoorCandidate twin = candidates[door.Twin];
            return twin.HasTwin && twin.Twin == index ? door.Twin : -1;
        }

        internal static bool Expired(double endTime, double now) => now >= endTime;

        /// <summary>
        /// Whether existing room-lockdown holds stay active this host tick. Decoupled from Boiled One's
        /// physical apparition visibility so doors remain shut for the full <c>DoorHoldSeconds</c>
        /// after Boiled One vanishes behind the D25 exit blink, while releasing immediately on phase
        /// change, ship entry, target death, or target swap.
        /// </summary>
        internal static bool KeepHolds(bool haunting, bool targetInShip, bool sameTarget)
            => haunting && !targetInShip && sameTarget;

        // Brings applied to desired: a door applied but no longer desired is released, a desired door
        // not yet applied is acquired once. An applied door that is no longer alive (destroyed) is
        // dropped without a call. alive must use Unity's null check for Unity objects.
        internal static void Reconcile<T>(List<T> applied, List<T> desired, Func<T, bool> alive,
            Action<T> acquire, Action<T> release) where T : class
        {
            for (int i = applied.Count - 1; i >= 0; i--)
            {
                T door = applied[i];
                if (alive(door) && desired.Contains(door))
                    continue;
                applied.RemoveAt(i);
                if (alive(door))
                    release(door);
            }
            for (int i = 0; i < desired.Count; i++)
            {
                T door = desired[i];
                if (applied.Contains(door))
                    continue;
                applied.Add(door);
                acquire(door);
            }
        }

        internal static void ReleaseAll<T>(List<T> applied, Func<T, bool> alive, Action<T> release) where T : class
        {
            for (int i = applied.Count - 1; i >= 0; i--)
            {
                T door = applied[i];
                applied.RemoveAt(i);
                if (alive(door))
                    release(door);
            }
        }
    }

    // One door's hold on one machine, shared by every Boiled One that holds it.
    internal sealed class BoiledOneDoorHoldState
    {
        private int _holders;

        internal bool Held => _holders > 0;

        // The picture a big door shows when the hold lifts: open or shut.
        internal bool ShownOpenAtRelease { get; private set; }

        // shownOpen: whether the door shows open right now. True for the first holder: shut the door.
        internal bool Acquire(bool shownOpen)
        {
            if (_holders++ > 0)
                return false;
            ShownOpenAtRelease = shownOpen;
            return true;
        }

        // True for the last holder: lift the hold. A release with no holder does nothing.
        internal bool Release()
        {
            if (_holders == 0)
                return false;
            return --_holders == 0;
        }

        // A vanilla picture write while held: remembered for the release and blocked (returns true).
        internal bool Intercept(bool setTo)
        {
            if (!Held)
                return false;
            ShownOpenAtRelease = setTo;
            return true;
        }

        // A regular door's triggers on release: vanilla keeps interactable equal to !isLocked.
        internal static bool RegularDoorUsable(bool locked) => !locked;
    }
}

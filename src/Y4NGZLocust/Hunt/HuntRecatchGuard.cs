using System;

namespace Y4NGZLocust
{
    /// <summary>
    /// The server's memory of players a catch let go alive: per player slot, the time before which the host refuses
    /// to catch that slot again, and the occupant it was recorded for. Another occupant of the slot is not blocked.
    /// </summary>
    internal sealed class HuntRecatchGuard
    {
        private readonly float[] _deadlines;
        private readonly ulong[] _occupants;

        /// <summary>One entry per player slot (the <c>allPlayerScripts</c> index); a slot outside them is never blocked.</summary>
        internal HuntRecatchGuard(int slots)
        {
            _deadlines = new float[Math.Max(0, slots)];
            _occupants = new ulong[_deadlines.Length];
            ClearAll();
        }

        /// <summary>The catch of <paramref name="slot"/> ended at <paramref name="now"/> with <paramref name="occupant"/> alive.</summary>
        internal void Release(int slot, float now, ulong occupant)
        {
            if (!Has(slot))
                return;

            _deadlines[slot] = now + HuntCatchRules.RecatchGraceSeconds;
            _occupants[slot] = occupant;
        }

        /// <summary>
        /// True while <paramref name="occupant"/> is inside the slot's grace. An expired deadline or another occupant
        /// clears the slot. Asking never moves the deadline.
        /// </summary>
        internal bool Blocks(int slot, float now, ulong occupant)
        {
            if (!Has(slot))
                return false;
            if (now < _deadlines[slot] && _occupants[slot] == occupant)
                return true;

            Clear(slot);
            return false;
        }

        /// <summary>The number of player slots the guard holds.</summary>
        internal int Slots => _deadlines.Length;

        /// <summary>True while the slot's deadline is still ahead of <paramref name="now"/>.</summary>
        internal bool Pending(int slot, float now)
        {
            return Has(slot) && now < _deadlines[slot];
        }

        /// <summary>
        /// The slot's player as it is now: one that is not alive and controlled (dead or disconnected), or another
        /// occupant, clears the slot. A living same occupant keeps the deadline unchanged.
        /// </summary>
        internal void Refresh(int slot, bool aliveAndControlled, ulong occupant)
        {
            if (Has(slot) && (!aliveAndControlled || _occupants[slot] != occupant))
                Clear(slot);
        }

        internal void Clear(int slot)
        {
            if (Has(slot))
                _deadlines[slot] = float.NegativeInfinity;
        }

        internal void ClearAll()
        {
            for (int i = 0; i < _deadlines.Length; i++)
                _deadlines[i] = float.NegativeInfinity;
        }

        private bool Has(int slot)
        {
            return slot >= 0 && slot < _deadlines.Length;
        }
    }
}

namespace Y4NGZLocust
{
    /// <summary>A player the server sees this interval.</summary>
    internal struct HuntSighting
    {
        internal int Slot;
        internal float Distance;

        internal HuntSighting(int slot, float distance)
        {
            Slot = slot;
            Distance = distance;
        }
    }

    /// <summary>Targeting state machine: notices a player, chases the closest one and gives up after losing sight.</summary>
    internal sealed class HuntBrain
    {
        internal const float AcquireSeconds = 0.2f;
        internal const float RetargetBuffer = 1.5f;

        private bool _noticing;

        /// <summary>The chased player slot; -1 for none.</summary>
        internal int TargetSlot { get; private set; } = -1;

        internal float SecondsUnseen { get; private set; }

        internal float SecondsNoticing { get; private set; }

        internal void Reset()
        {
            TargetSlot = -1;
            SecondsUnseen = 0f;
            SecondsNoticing = 0f;
            _noticing = false;
        }

        /// <summary>
        /// One server interval. <paramref name="visible"/>[0..visibleCount) are the players the server sees, in any order.
        /// Only Roam and Chase act, and not while stunned; every other state is returned unchanged.
        /// </summary>
        internal LocustState Tick(LocustState state, bool stunned, HuntSighting[] visible, int visibleCount,
                                  bool targetTargetable, float deltaTime, float loseSeconds)
        {
            if (stunned) return state;
            if (state == LocustState.Roam) return TickRoam(visible, visibleCount, deltaTime);
            if (state == LocustState.Chase) return TickChase(visible, visibleCount, targetTargetable, deltaTime, loseSeconds);
            return state;
        }

        private LocustState TickRoam(HuntSighting[] visible, int visibleCount, float deltaTime)
        {
            int closest = Closest(visible, visibleCount);
            if (closest < 0)
            {
                SecondsNoticing = 0f;
                _noticing = false;
                return LocustState.Roam;
            }

            if (!_noticing)
            {
                _noticing = true;
                SecondsNoticing = 0f;
            }
            else
            {
                SecondsNoticing += deltaTime;
            }

            if (SecondsNoticing < AcquireSeconds) return LocustState.Roam;
            TargetSlot = visible[closest].Slot;
            SecondsUnseen = 0f;
            SecondsNoticing = 0f;
            _noticing = false;
            return LocustState.Chase;
        }

        private LocustState TickChase(HuntSighting[] visible, int visibleCount, bool targetTargetable,
                                      float deltaTime, float loseSeconds)
        {
            if (TargetSlot < 0 || !targetTargetable)
            {
                Reset();
                return LocustState.Roam;
            }

            int closest = Closest(visible, visibleCount);
            if (closest >= 0)
            {
                // A target seen again before the lose timer ends is kept: the timer restarts here.
                SecondsUnseen = 0f;
                int targetIndex = IndexOf(visible, visibleCount, TargetSlot);
                if (targetIndex < 0 || (visible[closest].Slot != TargetSlot
                                        && visible[closest].Distance < visible[targetIndex].Distance - RetargetBuffer))
                {
                    TargetSlot = visible[closest].Slot;
                }
                return LocustState.Chase;
            }

            SecondsUnseen += deltaTime;
            if (SecondsUnseen < loseSeconds) return LocustState.Chase;
            Reset();
            return LocustState.Roam;
        }

        private static int Closest(HuntSighting[] visible, int visibleCount)
        {
            int best = -1;
            for (int i = 0; i < visibleCount; i++)
            {
                if (best < 0 || visible[i].Distance < visible[best].Distance) best = i;
            }
            return best;
        }

        private static int IndexOf(HuntSighting[] visible, int visibleCount, int slot)
        {
            for (int i = 0; i < visibleCount; i++)
            {
                if (visible[i].Slot == slot) return i;
            }
            return -1;
        }
    }
}

using System;

namespace Y4NGZBoiledOne
{
    /// <summary>Host-read facts about one player slot.</summary>
    internal struct BoiledOneHauntPlayer
    {
        /// <summary>Living and controlled.</summary>
        public bool Alive;

        /// <summary>Inside the ship room.</summary>
        public bool InShip;

        /// <summary>Another Boiled One has this player as its target.</summary>
        public bool HauntedByOther;
    }

    internal struct BoiledOneHauntSettings
    {
        public bool KillEnabled;
        public bool CountdownEnabled;
        public float CountdownSeconds;
        public float RestSeconds;
        public float ApparitionDwellSeconds;
    }

    /// <summary>The part of the haunt every machine needs. The network snapshot carries it verbatim.</summary>
    internal struct BoiledOneHauntState : IEquatable<BoiledOneHauntState>
    {
        public BoiledOnePhase Phase;

        /// <summary>-1 when there is no target.</summary>
        public int TargetSlot;

        public bool TargetInShip;

        /// <summary>A physical apparition is currently manifested (or in Killing).</summary>
        public bool Placed;

        /// <summary>True when the latest placement skips the 0.1 s placement hide.</summary>
        public bool InstantPlacement;

        /// <summary>Bumps, wrapping, on every passed manifestation.</summary>
        public ushort Placement;

        /// <summary>Which trigger began the active kill (valid in Killing; default Exhaustion otherwise).</summary>
        public BoiledOneKillTrigger KillTrigger;

        /// <summary>Length of this haunt's countdown; 0 when the countdown is switched off.</summary>
        public float CountdownSeconds;

        /// <summary>0 when unused.</summary>
        public double CountdownEndTime;

        /// <summary>0 while the countdown runs; otherwise the time it froze.</summary>
        public double FrozenTime;

        /// <summary>0 when unused.</summary>
        public double RestEndTime;

        /// <summary>Killing, or Haunting with the target outside the ship during an active manifestation.</summary>
        public readonly bool IsPresent => Phase == BoiledOnePhase.Killing
            || (Phase == BoiledOnePhase.Haunting && !TargetInShip && Placed);

        /// <summary>Seconds left, constant while frozen; 0 outside Haunting and Killing or with the countdown off.</summary>
        public readonly float CountdownSecondsLeft(double now)
        {
            if ((Phase != BoiledOnePhase.Haunting && Phase != BoiledOnePhase.Killing) || CountdownSeconds <= 0f)
            {
                return 0f;
            }

            double left = CountdownEndTime - (FrozenTime > 0.0 ? FrozenTime : now);
            return (float)Math.Min(Math.Max(left, 0.0), CountdownSeconds);
        }

        public readonly bool Equals(BoiledOneHauntState other) => Phase == other.Phase
            && TargetSlot == other.TargetSlot
            && TargetInShip == other.TargetInShip
            && Placed == other.Placed
            && InstantPlacement == other.InstantPlacement
            && Placement == other.Placement
            && KillTrigger == other.KillTrigger
            && CountdownSeconds == other.CountdownSeconds
            && CountdownEndTime == other.CountdownEndTime
            && FrozenTime == other.FrozenTime
            && RestEndTime == other.RestEndTime;

        public override readonly bool Equals(object obj) => obj is BoiledOneHauntState other && Equals(other);

        public override readonly int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(Phase);
            hash.Add(TargetSlot);
            hash.Add(TargetInShip);
            hash.Add(Placed);
            hash.Add(InstantPlacement);
            hash.Add(Placement);
            hash.Add(KillTrigger);
            hash.Add(CountdownSeconds);
            hash.Add(CountdownEndTime);
            hash.Add(FrozenTime);
            hash.Add(RestEndTime);
            return hash.ToHashCode();
        }
    }

    /// <summary>
    /// The haunt's decisions: who is the target, when the countdown ends, when the creature rests,
    /// short physical apparition dwell windows (with Stage 2 direct-look acceleration and a 0.10 s
    /// vanish-peak hold matching the D25 exit blink), and when it may kill. It reads no clock and
    /// no game type; the host passes the time and the player facts in.
    /// </summary>
    internal sealed class BoiledOneHauntLogic
    {
        private BoiledOneHauntState _state;
        private readonly double _startTime;
        private double _manifestEndTime;
        private bool _allowLookAcceleration;
        private bool _lookAccelerated;
        private double _lookVanishSeconds;
        private bool _vanishing;
        private double _vanishHideTime;
        private bool _vanishBlinkPending;
        private double _killStartTime;
        private double[] _repickTimes;

        /// <summary>Dormant with no target; the first pick comes no earlier than the start delay after <paramref name="now"/>.</summary>
        public BoiledOneHauntLogic(double now)
        {
            _state.TargetSlot = -1;
            _startTime = now + BoiledOneHauntTuning.StartDelaySeconds;
        }

        public BoiledOneHauntState State => _state;

        /// <summary>True while Boiled One is physically manifested during Haunting outside the ship.</summary>
        public bool IsManifested => _state.Phase == BoiledOnePhase.Haunting
            && !_state.TargetInShip
            && _state.Placed;

        /// <summary>True during the brief 0.10 s vanish-peak transition before <c>Placed</c> clears.</summary>
        public bool IsVanishing => _vanishing;

        /// <summary>True while the host should test direct victim gaze to accelerate Stage 2 vanish.</summary>
        public bool WantsLookCheck => IsManifested && !_vanishing && _allowLookAcceleration && !_lookAccelerated;

        /// <summary>Server time the current apparition dwell ends; 0 when vanished or indefinite.</summary>
        public double ManifestEndTime => _manifestEndTime;

        /// <summary>
        /// Returns true once on the tick an apparition dwell expires so the host immediately fires the
        /// D25 vanish glitch-blink RPC before clearing <c>Placed</c> at the 0.10 s blink peak.
        /// </summary>
        public bool ConsumeVanishBlinkDue()
        {
            if (!_vanishBlinkPending)
                return false;

            _vanishBlinkPending = false;
            return true;
        }

        /// <summary>Host, once per frame. Only the first <paramref name="playerCount"/> entries are read. Returns true when <see cref="State"/> changed.</summary>
        public bool Tick(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings, Random random)
        {
            BoiledOneHauntState before = _state;
            switch (_state.Phase)
            {
                case BoiledOnePhase.Dormant:
                    if (now >= _startTime)
                    {
                        Pick(now, players, playerCount, settings, random);
                    }

                    break;
                case BoiledOnePhase.Resting:
                    if (now >= _state.RestEndTime)
                    {
                        Pick(now, players, playerCount, settings, random);
                    }

                    break;
                case BoiledOnePhase.Killing:
                    if (now >= _killStartTime + BoiledOneHauntTuning.KillLimitSeconds)
                    {
                        LeaveKilling(now, players, playerCount, settings, random);
                    }
                    else if (_state.TargetSlot >= 0 && _state.TargetSlot < playerCount)
                    {
                        _state.TargetInShip = players[_state.TargetSlot].InShip;
                    }

                    break;
                default:
                    TickHaunting(now, players, playerCount, settings, random);
                    break;
            }

            return !before.Equals(_state);
        }

        /// <summary>
        /// Records a physical apparition manifestation (Stage 2 sighting, Stage 3 room-lockdown reveal,
        /// or Stage 4 execution reckoning). When <paramref name="dwellSeconds"/> is positive, the
        /// apparition automatically triggers its D25 vanish blink at <c>now + dwellSeconds</c> and
        /// clears <c>Placed</c> 0.10 s later at the blink peak; 0 keeps it present until phase change.
        /// </summary>
        public void NoteManifested(double now, double dwellSeconds, bool instantPlacement = true, bool allowLookAcceleration = false)
        {
            if (_state.Phase != BoiledOnePhase.Haunting || _state.TargetInShip)
            {
                return;
            }

            ClearApparition();
            _state.Placed = true;
            _state.InstantPlacement = instantPlacement;
            _state.Placement = unchecked((ushort)(_state.Placement + 1));
            if (dwellSeconds > 0.0)
            {
                _manifestEndTime = now + dwellSeconds;
                _allowLookAcceleration = allowLookAcceleration;
                _lookVanishSeconds = Math.Min(BoiledOneHauntTuning.LookVanishSeconds, dwellSeconds);
            }
        }

        /// <summary>
        /// Host: called when the victim has direct unobstructed eye contact with a Stage 2 sighting.
        /// Shortens the remaining dwell to at most <see cref="BoiledOneHauntTuning.LookVanishSeconds"/>
        /// from <paramref name="now"/> without ever extending it beyond the base dwell.
        /// </summary>
        public void NoteVictimLooked(double now)
        {
            if (!WantsLookCheck)
            {
                return;
            }

            _lookAccelerated = true;
            double acceleratedEnd = now + _lookVanishSeconds;
            if (_manifestEndTime <= 0.0 || acceleratedEnd < _manifestEndTime)
            {
                _manifestEndTime = acceleratedEnd;
            }
        }

        /// <summary>
        /// Host: immediately dismisses any active manifestation or pending vanish during Haunting
        /// (e.g. when KillEnabled is turned off mid-Stage 4 reckoning, or before retrying a fresh
        /// Stage 4 placement over an overlapping Stage 3 dwell).
        /// </summary>
        public void DismissManifestation()
        {
            if (_state.Phase != BoiledOnePhase.Haunting)
            {
                return;
            }

            ClearApparition();
            _state.Placed = false;
            _state.InstantPlacement = false;
        }

        /// <summary>
        /// Haunting to Killing; false and no change unless the creature is present (and not already
        /// blinking out for a proximity kill), the kill switch is on, and the target is alive outside the ship.
        /// </summary>
        public bool TryBeginKill(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings,
            BoiledOneKillTrigger trigger = BoiledOneKillTrigger.Exhaustion)
        {
            if (!settings.KillEnabled
                || _state.Phase != BoiledOnePhase.Haunting
                || !_state.IsPresent
                || (trigger == BoiledOneKillTrigger.Proximity && _vanishing)
                || _state.TargetSlot < 0
                || _state.TargetSlot >= playerCount)
            {
                return false;
            }

            BoiledOneHauntPlayer target = players[_state.TargetSlot];
            if (!target.Alive || target.InShip)
            {
                return false;
            }

            ClearApparition();
            _state.Phase = BoiledOnePhase.Killing;
            _state.KillTrigger = trigger;
            _state.FrozenTime = now;
            _killStartTime = now;
            return true;
        }

        /// <summary>Leaves Killing for a new target at once, or Dormant when nobody is eligible. Returns true when it left Killing.</summary>
        public bool EndKill(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings, Random random)
        {
            if (_state.Phase != BoiledOnePhase.Killing)
            {
                return false;
            }

            LeaveKilling(now, players, playerCount, settings, random);
            return true;
        }

        private void TickHaunting(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings, Random random)
        {
            int slot = _state.TargetSlot;
            if (slot < 0 || slot >= playerCount || !players[slot].Alive)
            {
                Pick(now, players, playerCount, settings, random);
                return;
            }

            bool inShip = players[slot].InShip;
            if (inShip && !_state.TargetInShip)
            {
                _state.TargetInShip = true;
                _state.FrozenTime = now;
                _state.Placed = false;
                _state.InstantPlacement = false;
                ClearApparition();
            }
            else if (!inShip && _state.TargetInShip)
            {
                _state.TargetInShip = false;
                if (_state.CountdownSeconds > 0f)
                {
                    _state.CountdownEndTime += now - _state.FrozenTime;
                }

                _state.FrozenTime = 0.0;
            }

            if (_state.CountdownSeconds > 0f && !_state.TargetInShip && now >= _state.CountdownEndTime)
            {
                ClearApparition();
                _state = new BoiledOneHauntState
                {
                    Phase = BoiledOnePhase.Resting,
                    TargetSlot = -1,
                    Placement = _state.Placement,
                    RestEndTime = now + settings.RestSeconds,
                };
                return;
            }

            if (!_state.TargetInShip && _state.Placed)
            {
                if (!_vanishing && _manifestEndTime > 0.0 && now >= _manifestEndTime)
                {
                    _vanishing = true;
                    _vanishHideTime = now + BoiledOneHauntTuning.VanishHidePeakSeconds;
                    _vanishBlinkPending = true;
                }

                if (_vanishing && now >= _vanishHideTime)
                {
                    ClearApparition();
                    _state.Placed = false;
                    _state.InstantPlacement = false;
                }
            }
        }

        private void ClearApparition()
        {
            _manifestEndTime = 0.0;
            _allowLookAcceleration = false;
            _lookAccelerated = false;
            _lookVanishSeconds = 0.0;
            _vanishing = false;
            _vanishHideTime = 0.0;
            _vanishBlinkPending = false;
        }

        /// <summary>Alive, outside the ship, unhaunted, and past the repick delay of its last kill.</summary>
        private bool IsEligible(double now, int slot, BoiledOneHauntPlayer[] players)
        {
            BoiledOneHauntPlayer player = players[slot];
            bool held = _repickTimes != null && slot < _repickTimes.Length && now < _repickTimes[slot];
            return player.Alive && !player.InShip && !player.HauntedByOther && !held;
        }

        /// <summary>Holds the kill's target back from picks for the repick delay, then picks.</summary>
        private void LeaveKilling(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings, Random random)
        {
            _repickTimes ??= new double[players.Length];
            if (_state.TargetSlot >= 0 && _state.TargetSlot < _repickTimes.Length)
            {
                _repickTimes[_state.TargetSlot] = now + BoiledOneHauntTuning.KillVictimRepickDelaySeconds;
            }

            Pick(now, players, playerCount, settings, random);
        }

        /// <summary>Takes the pick-th eligible slot in slot order, or goes Dormant when nobody is eligible.</summary>
        private void Pick(double now, BoiledOneHauntPlayer[] players, int playerCount, in BoiledOneHauntSettings settings, Random random)
        {
            ClearApparition();
            int eligible = 0;
            for (int i = 0; i < playerCount; i++)
            {
                if (IsEligible(now, i, players))
                {
                    eligible++;
                }
            }

            BoiledOneHauntState next = new BoiledOneHauntState { TargetSlot = -1, Placement = _state.Placement };
            if (eligible > 0)
            {
                int remaining = random.Next(eligible);
                for (int i = 0; i < playerCount; i++)
                {
                    if (IsEligible(now, i, players) && remaining-- == 0)
                    {
                        next.TargetSlot = i;
                        break;
                    }
                }

                next.Phase = BoiledOnePhase.Haunting;
                if (settings.CountdownEnabled)
                {
                    next.CountdownSeconds = settings.CountdownSeconds;
                    next.CountdownEndTime = now + settings.CountdownSeconds;
                }
            }

            _state = next;
        }
    }
}

using System;
using System.Collections.Generic;
using GameNetcodeStuff;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The whisper slow on the local player, shared by every Boiled One that haunts it: one
    /// baseline, written once when the first holder takes it and given back when the last
    /// holder lets go, however many holders overlap. Nothing writes the movement speed in
    /// between, and the shared vanilla hinder counters are never touched.
    /// </summary>
    internal static class BoiledOneScreenSlow
    {
        private struct Holder
        {
            public object Owner;
            public float Until;
        }

        private static readonly List<Holder> Holders = new List<Holder>(4);
        private static PlayerControllerB _player;
        private static float _baseline;
        private static float _slowed;
        private static float _taken;
        private static float _savedSprint;

        /// <summary>
        /// Slows <paramref name="player"/> until <paramref name="until"/> for this holder. Only the
        /// first holder writes the speed; a later hold only records or extends its own time.
        /// </summary>
        internal static void Hold(object holder, PlayerControllerB player, float until)
        {
            if (player == null)
                return;

            if (Holders.Count > 0 && _player != player)
                Restore();

            if (Holders.Count == 0)
            {
                _player = player;
                _baseline = player.movementSpeed;
                _slowed = _baseline * BoiledOneExhaustionTuning.WhisperSpeedFactor;
                _taken = _baseline - _slowed;
                _savedSprint = player.sprintMeter;
                player.movementSpeed = _slowed;
                player.sprintMeter = 0f;
            }

            for (int i = 0; i < Holders.Count; i++)
            {
                if (Holders[i].Owner != holder)
                    continue;

                Holders[i] = new Holder { Owner = holder, Until = Math.Max(Holders[i].Until, until) };
                return;
            }

            Holders.Add(new Holder { Owner = holder, Until = until });
        }

        /// <summary>
        /// Lets go of every hold whose time is up and gives the speed back after the last one.
        /// While a hold remains it empties the sprint meter: at or below 0.1 vanilla refuses a
        /// sprint and stops a running one (PlayerControllerB.cs:5377-5401), and it refills the
        /// meter by itself once this stops. Safe to call from every holder in the same frame.
        /// </summary>
        internal static void Tick(float now)
        {
            if (Holders.Count == 0)
                return;

            for (int i = Holders.Count - 1; i >= 0; i--)
            {
                if (Holders[i].Until <= now)
                    Holders.RemoveAt(i);
            }

            if (Holders.Count == 0 || _player == null)
            {
                Restore();
                return;
            }

            _player.sprintMeter = 0f;
        }

        /// <summary>Lets go of this holder's hold, if it has one; the last one gives the speed back.</summary>
        internal static void Drop(object holder)
        {
            for (int i = 0; i < Holders.Count; i++)
            {
                if (Holders[i].Owner != holder)
                    continue;

                Holders.RemoveAt(i);
                if (Holders.Count == 0)
                    Restore();
                return;
            }
        }

        // The baseline comes back exactly when nothing else changed the speed during the slow;
        // after another change only what the slow took is added back, so that change stays.
        private static void Restore()
        {
            PlayerControllerB player = _player;
            if (player != null)
            {
                if (player.movementSpeed == _slowed)
                    player.movementSpeed = _baseline;
                else
                    player.movementSpeed += _taken;
                player.sprintMeter = Math.Max(player.sprintMeter, _savedSprint);
            }

            Holders.Clear();
            _player = null;
            _baseline = 0f;
            _slowed = 0f;
            _taken = 0f;
            _savedSprint = 0f;
        }
    }
}

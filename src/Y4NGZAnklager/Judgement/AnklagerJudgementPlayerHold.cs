using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The freeze and the movement factor of a player, on the machine that controls the player: the freeze of a
    /// rebuke or of Final Judgement, the rebuke's slow and the local player's guilt slow. Each Anklager's freeze and
    /// slow are kept apart, so one that goes takes only its own; the player is frozen while any freeze runs and
    /// slowed by the lowest slow that runs. The freeze holds the input through <see cref="PlayerInputLock"/>. The
    /// factor is the lower of the rebuke slow and the guilt slow; it is written to <c>movementSpeed</c> and given
    /// back here only, and an entry keeps the speed it took, so a change something else makes to the speed
    /// meanwhile stays. Entering the ship ends nothing.
    /// </summary>
    internal static class AnklagerJudgementPlayerHold
    {
        /// <summary>What one Anklager holds on the player.</summary>
        private struct Contribution
        {
            internal AnklagerAI Owner;
            internal float FrozenUntil;
            internal float SlowUntil;
            internal float SlowFactor;
        }

        private sealed class Entry
        {
            internal readonly List<Contribution> Contributions = new List<Contribution>(2);
            internal PlayerControllerB Player;
            /// <summary>The entry holds the player's input lock.</summary>
            internal bool Locked;
            /// <summary>The speed the applied factor removes now.</summary>
            internal float Taken;
            /// <summary>1 while nothing is applied.</summary>
            internal float AppliedFactor = 1f;
        }

        // One entry per held player: a host can hold its own player and its dummies.
        private static readonly List<Entry> Entries = new List<Entry>(2);

        /// <summary>
        /// <paramref name="owner"/> freezes the player for <paramref name="freezeSeconds"/> and slows it by
        /// <paramref name="slowFactor"/> for <paramref name="slowSeconds"/>, each extending its own running one. A
        /// lock another holder has (another creature, a mod or a vanilla enemy) means no freeze.
        /// </summary>
        internal static void Apply(AnklagerAI owner, PlayerControllerB player, float freezeSeconds, float slowFactor, float slowSeconds)
        {
            if (player == null || player.isPlayerDead || !player.isPlayerControlled)
                return;

            int index = IndexOf(player);
            Entry entry = index >= 0 ? Entries[index] : new Entry { Player = player };
            float now = Time.time;
            int at = ContributionOf(entry, owner);
            Contribution contribution = at >= 0 ? entry.Contributions[at] : new Contribution { Owner = owner, SlowFactor = 1f };
            // A freeze counts only while this assembly holds the lock; one refused (another holder has the player) is dropped.
            if (freezeSeconds > 0f && (entry.Locked || (entry.Locked = PlayerInputLock.Acquire(player, AnklagerAI.InputLockHolder))))
                contribution.FrozenUntil = Mathf.Max(contribution.FrozenUntil, now + freezeSeconds);
            if (slowSeconds > 0f && slowFactor < 1f)
            {
                contribution.SlowFactor = contribution.SlowUntil > now ? Mathf.Min(contribution.SlowFactor, slowFactor) : slowFactor;
                contribution.SlowUntil = Mathf.Max(contribution.SlowUntil, now + slowSeconds);
            }

            if (at >= 0)
                entry.Contributions[at] = contribution;
            else
                entry.Contributions.Add(contribution);

            Refresh(entry, now);
            if (index < 0 && Holds(entry))
                Entries.Add(entry);
        }

        /// <summary>
        /// Every player, every frame, from its Update: ends a freeze or a slow whose time is up and follows the
        /// local player's guilt. Nothing is allocated unless guilt starts to slow the local player.
        /// </summary>
        internal static void Tick(PlayerControllerB player)
        {
            int index = IndexOf(player);
            if (index < 0)
            {
                // Guilt alone can slow the local player, so it is asked every frame; any other player has nothing to do.
                if (!IsLocal(player) || AnklagerJudgementRules.MovementFactor(false, 1f, LocalGuilt()) >= 1f
                    || player.isPlayerDead || !player.isPlayerControlled)
                {
                    return;
                }

                Entry slowed = new Entry { Player = player };
                Refresh(slowed, Time.time);
                Entries.Add(slowed);
                return;
            }

            if (player.isPlayerDead || !player.isPlayerControlled)
            {
                End(index);
                return;
            }

            Entry entry = Entries[index];
            Refresh(entry, Time.time);
            if (!Holds(entry))
                Entries.RemoveAt(index);
        }

        /// <summary>The player cannot move, look or jump now.</summary>
        internal static bool IsFrozen(PlayerControllerB player)
        {
            int index = IndexOf(player);
            return index >= 0 && Entries[index].Locked;
        }

        /// <summary>Gives the player back its input and its whole speed.</summary>
        internal static void Release(PlayerControllerB player)
        {
            int index = IndexOf(player);
            if (index >= 0)
                End(index);
        }

        /// <summary>The judgement that froze the player stopped early: its freeze ends now; its slow, if any, runs on.</summary>
        internal static void Unfreeze(AnklagerAI owner, PlayerControllerB player)
        {
            int index = IndexOf(player);
            if (index < 0)
                return;

            Entry entry = Entries[index];
            int at = ContributionOf(entry, owner);
            if (at < 0)
                return;

            Contribution contribution = entry.Contributions[at];
            contribution.FrozenUntil = 0f;
            entry.Contributions[at] = contribution;
            Refresh(entry, Time.time);
            if (!Holds(entry))
                Entries.RemoveAt(index);
        }

        /// <summary>
        /// The Anklager is gone: the freezes and slows it gave end now; another Anklager's run on, and the guilt slow
        /// follows the guilt.
        /// </summary>
        internal static void ReleaseOwnedBy(AnklagerAI owner)
        {
            float now = Time.time;
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                Entry entry = Entries[i];
                int at = ContributionOf(entry, owner);
                if (at < 0)
                    continue;

                entry.Contributions.RemoveAt(at);
                // A player destroyed with its scene has nothing left to give back.
                if (entry.Player == null)
                {
                    Entries.RemoveAt(i);
                    continue;
                }

                Refresh(entry, now);
                if (!Holds(entry))
                    Entries.RemoveAt(i);
            }
        }

        /// <summary>Round reset, before the input locks are forgotten: every player gets everything back.</summary>
        internal static void ReleaseAll()
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
                End(i);
        }

        private static bool IsLocal(PlayerControllerB player)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            return game != null && ReferenceEquals(game.localPlayerController, player);
        }

        private static bool Holds(Entry entry) => entry.Locked || entry.AppliedFactor < 1f || entry.Contributions.Count > 0;

        /// <summary>
        /// Drops what has run out, gives the lock back when no freeze runs (re-asserting it while one does), and
        /// writes the factor the slows call for now.
        /// </summary>
        private static void Refresh(Entry entry, float now)
        {
            bool frozen = false;
            bool slowing = false;
            float rebukeFactor = 1f;
            for (int i = entry.Contributions.Count - 1; i >= 0; i--)
            {
                Contribution contribution = entry.Contributions[i];
                bool freezing = contribution.FrozenUntil > now;
                bool slows = contribution.SlowUntil > now;
                if (!freezing && !slows)
                {
                    entry.Contributions.RemoveAt(i);
                    continue;
                }

                frozen |= freezing;
                if (slows)
                {
                    slowing = true;
                    rebukeFactor = Mathf.Min(rebukeFactor, contribution.SlowFactor);
                }
            }

            PlayerControllerB player = entry.Player;
            if (entry.Locked && !frozen)
            {
                PlayerInputLock.Release(player, AnklagerAI.InputLockHolder);
                entry.Locked = false;
            }
            else if (entry.Locked)
            {
                PlayerInputLock.Acquire(player, AnklagerAI.InputLockHolder);
            }

            float factor = AnklagerJudgementRules.MovementFactor(slowing, rebukeFactor, IsLocal(player) ? LocalGuilt() : 0f);
            if (factor == entry.AppliedFactor)
                return;

            // A change to the speed made meanwhile counts as a change to its base and stays.
            float trueBase = player.movementSpeed + entry.Taken;
            float written = trueBase * factor;
            entry.Taken = trueBase - written;
            player.movementSpeed = written;
            entry.AppliedFactor = factor;
        }

        /// <summary>
        /// The local player's guilt intensity, or 0 when the reading throws, so a slow still ends and a refresh still
        /// runs. <see cref="AnklagerJudgementRules.MovementFactor"/> reads a value that is not a finite number as 0.
        /// </summary>
        private static float LocalGuilt()
        {
            try
            {
                return AnklagerSeams.LocalEffects.LocalGuiltIntensity();
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("JudgementLocalGuilt", e);
                return 0f;
            }
        }

        private static void End(int index)
        {
            Entry entry = Entries[index];
            Entries.RemoveAt(index);
            PlayerControllerB player = entry.Player;
            // A player destroyed with its scene has nothing left to give back.
            if (player == null)
                return;

            if (entry.Locked)
                PlayerInputLock.Release(player, AnklagerAI.InputLockHolder);
            player.movementSpeed += entry.Taken;
        }

        private static int IndexOf(PlayerControllerB player)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (ReferenceEquals(Entries[i].Player, player))
                    return i;
            }

            return -1;
        }

        private static int ContributionOf(Entry entry, AnklagerAI owner)
        {
            for (int i = 0; i < entry.Contributions.Count; i++)
            {
                if (ReferenceEquals(entry.Contributions[i].Owner, owner))
                    return i;
            }

            return -1;
        }
    }
}

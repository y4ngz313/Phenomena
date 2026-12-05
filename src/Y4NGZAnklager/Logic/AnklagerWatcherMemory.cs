using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// What the host remembers of one actor for the plans: whether the last perception saw it, when it was last
    /// seen, and the teleports toward it since then. The places that go with it (where it was seen, where a
    /// teleport aimed) are the host's.
    /// </summary>
    internal struct AnklagerWatcherMemory
    {
        /// <summary>A time long before any round: an actor never seen, a teleport that never happened.</summary>
        internal const float Never = -100000f;

        internal bool Seeing;
        /// <summary><see cref="Never"/> while never seen.</summary>
        internal float LastSeen;
        /// <summary>Teleports toward it since it was last seen: each found nothing.</summary>
        internal int BlindTeleports;
        /// <summary>When the latest teleport toward it began.</summary>
        internal float LastTeleport;

        /// <summary>An actor never seen and never teleported toward.</summary>
        internal static AnklagerWatcherMemory Unseen => new AnklagerWatcherMemory { LastSeen = Never, LastTeleport = Never };

        /// <summary>One perception. Seeing it clears the teleports that found nothing. True when it saw it.</summary>
        internal bool Perceive(bool seeing, float now)
        {
            Seeing = seeing;
            if (seeing)
            {
                LastSeen = now;
                BlindTeleports = 0;
            }

            return seeing;
        }

        /// <summary>A teleport toward it begins, whoever asked for it.</summary>
        internal void Teleported(float now)
        {
            BlindTeleports++;
            LastTeleport = now;
        }

        /// <summary>
        /// Navigation recovery may teleport toward this accused now: never while the accused is in the ship, and
        /// otherwise only once the blind wait of the pursuit (<see cref="AnklagerWatcherTuning.EnragedLostTeleportSeconds"/>)
        /// has passed. When it may not, the recovery only sets the Anklager on the NavMesh.
        /// </summary>
        internal bool RecoveryMayTeleport(bool accusedInShip, float now)
        {
            return !accusedInShip && BlindWaitOver(BlindTeleports, now - LastTeleport, AnklagerWatcherTuning.EnragedLostTeleportSeconds);
        }

        /// <summary>
        /// A teleport toward an unseen subject, due after <paramref name="lostSeconds"/>, may begin: always before
        /// the first teleport since the subject was last seen; after teleports that found nothing, once more than
        /// <paramref name="lostSeconds"/>, doubled for each of them, has passed since the latest. It doubles at most
        /// <see cref="AnklagerWatcherTuning.BlindWaitDoublings"/> times.
        /// </summary>
        internal static bool BlindWaitOver(int blindTeleports, float sinceTeleport, float lostSeconds)
        {
            return blindTeleports <= 0
                || sinceTeleport > lostSeconds * (1 << Math.Min(blindTeleports, AnklagerWatcherTuning.BlindWaitDoublings));
        }
    }
}

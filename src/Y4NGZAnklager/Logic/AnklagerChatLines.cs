using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>The Anklager's chat lines and how often each may repeat. The callers keep the clocks.</summary>
    internal static class AnklagerChatLines
    {
        /// <summary>Seconds after the spawn before <see cref="Awakens"/> is sent.</summary>
        internal const float AwakensDelaySeconds = 1.5f;
        /// <summary>Per culprit.</summary>
        internal const float WrathCooldownSeconds = 90f;
        /// <summary>Per victim.</summary>
        internal const float DaresToHarmCooldownSeconds = 12f;
        /// <summary>Per healed player.</summary>
        internal const float MendsCooldownSeconds = 45f;
        /// <summary>While someone is liked.</summary>
        internal const float WatchesOverIntervalSeconds = 300f;

        /// <summary>Null when it watches nobody: no line is sent then.</summary>
        internal static string Awakens(int people, int creatures)
        {
            string counts = Count(people, "person", "people");
            string creatureCount = Count(creatures, "creature", "creatures");
            if (counts == null)
                counts = creatureCount;
            else if (creatureCount != null)
                counts += " and " + creatureCount;

            return counts == null ? null : "The Anklager awakens and watches " + counts + ". It will judge their choices.";
        }

        internal static string Wrath(string name) => "The Anklager turns its wrath on " + name + ".";

        internal static string Likes(string name) => "The Anklager likes " + name + ". It will watch over them.";

        internal static string Cherishes(string name) => "The Anklager cherishes " + name + " above all others.";

        internal static string NoLongerFavors(string name) => "The Anklager no longer favors " + name + ".";

        internal static string DaresToHarm(string offender, string victim)
        {
            return offender + " dares to harm " + victim + ". The Anklager will not forgive it.";
        }

        internal static string Mends(string name) => "The Anklager mends the wounds of " + name + ".";

        /// <summary>Null for an empty list.</summary>
        internal static string WatchesOver(IReadOnlyList<string> names)
        {
            return names == null || names.Count == 0 ? null : "The Anklager watches over " + string.Join(", ", names) + ".";
        }

        private static string Count(int count, string one, string many)
        {
            return count <= 0 ? null : count == 1 ? "1 " + one : count + " " + many;
        }
    }
}

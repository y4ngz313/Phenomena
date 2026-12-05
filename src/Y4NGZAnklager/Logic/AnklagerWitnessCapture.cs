namespace Y4NGZAnklager
{
    /// <summary>
    /// The victim's machine: who is hurting its player right now. A patch names the attacker around the vanilla
    /// code that hurts (an enemy's touch or its own attack, a player's melee, a shotgun shot) and restores the one
    /// before when that code ends, so the damage and death patches inside it know whom to report.
    /// </summary>
    internal static class AnklagerWitnessScope
    {
        internal static AnklagerActor Current { get; private set; }

        /// <summary>Names <paramref name="attacker"/> and returns the attacker to restore with <see cref="Exit"/>.</summary>
        internal static AnklagerActor Enter(AnklagerActor attacker)
        {
            AnklagerActor previous = Current;
            Current = attacker;
            return previous;
        }

        internal static void Exit(AnklagerActor previous) => Current = previous;
    }

    /// <summary>What the victim's machine reports to the host.</summary>
    internal static class AnklagerWitnessCapture
    {
        /// <summary>The patches act, and anything is sent, only while an Anklager is alive on this machine.</summary>
        internal static bool Open(int liveAnklagers) => liveAnklagers > 0;

        /// <summary>The attacker named by the scope, else the enemy that holds the victim in a kill animation.</summary>
        internal static AnklagerActor Attacker(AnklagerActor scope, AnklagerActor animation) => scope.IsNone ? animation : scope;

        /// <summary>Health fell and the victim lived.</summary>
        internal static bool IsInjury(bool wasDead, bool isDead, int healthBefore, int healthAfter)
        {
            return !wasDead && !isDead && healthAfter < healthBefore;
        }

        /// <summary>
        /// A hurt that did not kill is reported when health fell and the attacker is known; the host does nothing
        /// with an injury nobody caused. A death reports itself.
        /// </summary>
        internal static bool IsReportedInjury(bool wasDead, bool isDead, int healthBefore, int healthAfter, AnklagerActor attacker)
        {
            return IsInjury(wasDead, isDead, healthBefore, healthAfter) && !attacker.IsNone;
        }

        /// <summary>A death is reported once, at the call that killed, whoever caused it: the host forgives the dead and may find the killer.</summary>
        internal static bool IsReportedDeath(bool wasDead, bool isDead) => !wasDead && isDead;
    }
}

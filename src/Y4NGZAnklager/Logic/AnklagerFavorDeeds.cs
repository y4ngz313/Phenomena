using System.Collections.Generic;

namespace Y4NGZAnklager
{
    /// <summary>What a player's kill was worth to the Anklager.</summary>
    internal enum AnklagerDeed : byte
    {
        None,
        /// <summary>The victim was a wrongdoer the Anklager is angry at, or its target.</summary>
        StoppedWrongdoer,
        /// <summary>The victim was a monster that attacked a crew member or a harmless creature moments before.</summary>
        SavedSomeone,
        /// <summary>The victim was any other monster.</summary>
        SlewMonster,
    }

    /// <summary>Tells the deed rules which enemies are still in the round.</summary>
    internal interface IAnklagerFavorRoster
    {
        /// <summary>The enemy is spawned, alive or dead; false once it despawned.</summary>
        bool IsSpawned(AnklagerActor enemy);
    }

    /// <summary>Whether a live Anklager perceives an actor at the place the caller asks about.</summary>
    internal interface IAnklagerFavorSight
    {
        bool Perceives(AnklagerActor actor);
    }

    /// <summary>
    /// The good deeds in the harm stream. It remembers who started each fight: a blow is aggression unless its
    /// victim wronged the attacker this round or struck it first within <see cref="SelfDefenceSeconds"/>. A
    /// player's kill is then a deed when the victim was not innocent and either angered the Anklager or was a
    /// monster. Host only; it lives for one round.
    /// </summary>
    internal sealed class AnklagerFavorDeeds
    {
        /// <summary>A monster that attacked someone this recently was attacking them when it died.</summary>
        internal const float RescueWindowSeconds = 10f;
        /// <summary>A blow against someone who started the fight this recently is self-defence, not aggression.</summary>
        internal const float SelfDefenceSeconds = 20f;
        /// <summary>Any other monster kill earns this share of a deed.</summary>
        internal const float SlewMonsterShare = 1f / 3f;

        private readonly IAnklagerFavorRoster _roster;
        private readonly Dictionary<Fight, Aggression> _aggression = new Dictionary<Fight, Aggression>();
        /// <summary>Who committed a crime against whom this round: the attacker of the pair wronged its victim.</summary>
        private readonly HashSet<Fight> _wronged = new HashSet<Fight>();
        private readonly List<Fight> _expired = new List<Fight>();

        internal AnklagerFavorDeeds(IAnklagerFavorRoster roster)
        {
            _roster = roster;
        }

        /// <summary>
        /// Every reported harm. <paramref name="victimProtected"/> is true for a crew member and for a harmless
        /// creature: a monster's attack on one of them makes its killer a rescuer.
        /// </summary>
        internal void NoteHarm(AnklagerActor attacker, AnklagerActor victim, bool victimProtected, double now)
        {
            if (attacker.IsNone || victim.IsNone || attacker == victim || _wronged.Contains(new Fight(victim, attacker))
                || Attacked(victim, attacker, now, SelfDefenceSeconds))
            {
                return;
            }

            _aggression[new Fight(attacker, victim)] = new Aggression(now, victimProtected);
        }

        /// <summary>Every crime: whatever its victim does to the offender afterwards is no aggression, for the rest of the round.</summary>
        internal void NoteCrime(AnklagerActor offender, AnklagerActor victim)
        {
            if (!offender.IsNone && !victim.IsNone)
                _wronged.Add(new Fight(offender, victim));
        }

        /// <summary>
        /// The monster started a fight within the last 10 s with a crew member or with a harmless creature that is
        /// still in the round, alive or dead.
        /// </summary>
        internal bool WasAttackingSomeone(AnklagerActor monster, double now)
        {
            foreach (KeyValuePair<Fight, Aggression> pair in _aggression)
            {
                if (pair.Key.Attacker == monster && pair.Value.VictimProtected && now - pair.Value.Time < RescueWindowSeconds
                    && (pair.Key.Victim.IsPlayer || _roster.IsSpawned(pair.Key.Victim)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// What <paramref name="killer"/>'s kill of <paramref name="victim"/> is worth. Only a player earns favor,
        /// and killing an innocent is no deed. <paramref name="angered"/>: the victim stands at Angry or higher in a
        /// ledger, or an Anklager targets it. <paramref name="monster"/>: an enemy that is not a harmless creature.
        /// </summary>
        internal AnklagerDeed Judge(AnklagerActor killer, AnklagerActor victim, bool innocent, bool angered, bool monster, double now)
        {
            if (!killer.IsPlayer || victim.IsNone || killer == victim || innocent)
                return AnklagerDeed.None;
            if (angered)
                return AnklagerDeed.StoppedWrongdoer;
            if (!monster)
                return AnklagerDeed.None;
            return WasAttackingSomeone(victim, now) ? AnklagerDeed.SavedSomeone : AnklagerDeed.SlewMonster;
        }

        /// <summary>
        /// The favor <paramref name="killer"/>'s kill earns: the reward of its deed (<see cref="Judge"/>) when an
        /// Anklager perceived the killer at the kill, else 0. Sight is asked only of a kill worth something.
        /// </summary>
        internal float Credit<TSight>(AnklagerActor killer, AnklagerActor victim, bool innocent, bool angered, bool monster, double now, float deedPoints, ref TSight sight)
            where TSight : struct, IAnklagerFavorSight
        {
            float points = Reward(Judge(killer, victim, innocent, angered, monster, now), deedPoints);
            return points > 0f && sight.Perceives(killer) ? points : 0f;
        }

        /// <summary>The favor a deed earns when the Anklager saw it: a full deed, or a third of one for an ordinary monster.</summary>
        internal static float Reward(AnklagerDeed deed, float deedPoints)
        {
            switch (deed)
            {
                case AnklagerDeed.StoppedWrongdoer:
                case AnklagerDeed.SavedSomeone:
                    return deedPoints;
                case AnklagerDeed.SlewMonster:
                    return deedPoints * SlewMonsterShare;
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// Every 10 s: drops each fight older than <see cref="SelfDefenceSeconds"/>, as no rule looks further back,
        /// and each wrong done by or to an enemy that despawned, before Netcode can give its id to another.
        /// </summary>
        internal void Prune(double now)
        {
            _expired.Clear();
            foreach (KeyValuePair<Fight, Aggression> pair in _aggression)
            {
                if (now - pair.Value.Time >= SelfDefenceSeconds)
                    _expired.Add(pair.Key);
            }

            for (int i = 0; i < _expired.Count; i++)
                _aggression.Remove(_expired[i]);

            _expired.Clear();
            foreach (Fight wrong in _wronged)
            {
                if (Gone(wrong.Attacker) || Gone(wrong.Victim))
                    _expired.Add(wrong);
            }

            for (int i = 0; i < _expired.Count; i++)
                _wronged.Remove(_expired[i]);
        }

        /// <summary>A player who left: its fights and wrongs go, so a later player in the slot starts clean.</summary>
        internal void Forget(AnklagerActor actor)
        {
            _expired.Clear();
            foreach (Fight fight in _aggression.Keys)
            {
                if (fight.Attacker == actor || fight.Victim == actor)
                    _expired.Add(fight);
            }

            foreach (Fight wrong in _wronged)
            {
                if (wrong.Attacker == actor || wrong.Victim == actor)
                    _expired.Add(wrong);
            }

            for (int i = 0; i < _expired.Count; i++)
            {
                _aggression.Remove(_expired[i]);
                _wronged.Remove(_expired[i]);
            }
        }

        /// <summary>Round end: every fight and wrong goes.</summary>
        internal void Clear()
        {
            _aggression.Clear();
            _wronged.Clear();
            _expired.Clear();
        }

        // A despawned enemy's id may name another enemy later; a player stays until it leaves.
        private bool Gone(AnklagerActor actor) => actor.IsEnemy && !_roster.IsSpawned(actor);

        private bool Attacked(AnklagerActor attacker, AnklagerActor victim, double now, float seconds)
        {
            return _aggression.TryGetValue(new Fight(attacker, victim), out Aggression aggression) && now - aggression.Time < seconds;
        }

        private readonly struct Fight : System.IEquatable<Fight>
        {
            internal readonly AnklagerActor Attacker;
            internal readonly AnklagerActor Victim;

            internal Fight(AnklagerActor attacker, AnklagerActor victim)
            {
                Attacker = attacker;
                Victim = victim;
            }

            public bool Equals(Fight other) => Attacker == other.Attacker && Victim == other.Victim;

            public override bool Equals(object obj) => obj is Fight other && Equals(other);

            public override int GetHashCode() => unchecked(Attacker.GetHashCode() * 31 + Victim.GetHashCode());
        }

        private readonly struct Aggression
        {
            internal readonly double Time;
            internal readonly bool VictimProtected;

            internal Aggression(double time, bool victimProtected)
            {
                Time = time;
                VictimProtected = victimProtected;
            }
        }
    }
}

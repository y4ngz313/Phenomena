using System;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>One actor hurt or killed another, as the machines reported it to the host.</summary>
    internal readonly struct AnklagerHarm
    {
        internal readonly AnklagerActor Attacker;
        internal readonly AnklagerActor Victim;
        /// <summary>Health lost for a player; the hit's force for an enemy.</summary>
        internal readonly int Damage;
        internal readonly bool Killed;
        /// <summary>Where the victim stood: the centre of its body.</summary>
        internal readonly Vector3 Position;
        /// <summary>Server time.</summary>
        internal readonly double Time;
        /// <summary>The victim was innocent against this attacker, as the witness rules judged it for this harm.</summary>
        internal readonly bool Innocent;

        internal AnklagerHarm(AnklagerActor attacker, AnklagerActor victim, int damage, bool killed, Vector3 position, double time, bool innocent = false)
        {
            Attacker = attacker;
            Victim = victim;
            Damage = damage;
            Killed = killed;
            Position = position;
            Time = time;
            Innocent = innocent;
        }
    }

    /// <summary>A harm the rules count as a crime: the victim was innocent.</summary>
    internal readonly struct AnklagerCrime
    {
        internal readonly AnklagerActor Offender;
        internal readonly AnklagerActor Victim;
        internal readonly AnklagerCrimeKind Kind;
        /// <summary>Guilt added to the ledger of everything that happened, every multiplier included.</summary>
        internal readonly float Points;
        /// <summary>The offender committed another crime shortly before.</summary>
        internal readonly bool Repeat;
        /// <summary>The victim was liked or cherished.</summary>
        internal readonly bool VictimFavored;
        internal readonly Vector3 Position;
        /// <summary>Server time.</summary>
        internal readonly double Time;
        /// <summary>0 to 1: how much of <see cref="Points"/> the perceiving Anklager took; 0 in <see cref="IAnklagerWitness.CrimeCommitted"/>.</summary>
        internal readonly float Weight;
        /// <summary>
        /// Names the crime: unique per crime on the host for the round, never 0, and the same in
        /// <see cref="IAnklagerWitness.CrimeCommitted"/> and in every <see cref="IAnklagerWitness.CrimePerceived"/>
        /// of that crime, whichever comes first.
        /// </summary>
        internal readonly int Id;
        /// <summary>How the perceiving Anklager came to know of it; <see cref="AnklagerPerception.None"/> in <see cref="IAnklagerWitness.CrimeCommitted"/>.</summary>
        internal readonly AnklagerPerception Perception;

        internal AnklagerCrime(AnklagerActor offender, AnklagerActor victim, AnklagerCrimeKind kind, float points, bool repeat, bool victimFavored, Vector3 position, double time, float weight, int id = 0, AnklagerPerception perception = AnklagerPerception.None)
        {
            Offender = offender;
            Victim = victim;
            Kind = kind;
            Points = points;
            Repeat = repeat;
            VictimFavored = victimFavored;
            Position = position;
            Time = time;
            Weight = weight;
            Id = id;
            Perception = perception;
        }
    }

    /// <summary>The stream of harm and crimes. Every event is raised on the host only, and only while an Anklager is alive.</summary>
    internal interface IAnklagerWitness
    {
        /// <summary>
        /// Every reported harm, crime or not: an innocent hurt, a wrongdoer stopped, a monster killed. For a kill
        /// it is raised before the kill touches any ledger: before the murder's <see cref="CrimeCommitted"/> and
        /// before the death forgives the victim. A handler reads the ledgers and the target as they were.
        /// </summary>
        event Action<AnklagerHarm> Harmed;

        /// <summary>A harm became a crime, whether or not an Anklager perceived it.</summary>
        event Action<AnklagerCrime> CrimeCommitted;

        /// <summary>One Anklager perceived a crime and took <see cref="AnklagerCrime.Weight"/> of it into its own ledger.</summary>
        event Action<AnklagerAI, AnklagerCrime> CrimePerceived;

        /// <summary>An actor's guilt was cleared in every ledger.</summary>
        event Action<AnklagerActor> Forgiven;

        /// <summary>True when a live Anklager perceives <paramref name="actor"/> acting at <paramref name="scene"/> now.</summary>
        bool IsWitnessed(AnklagerActor actor, Vector3 scene);

        /// <summary>The actor is an enemy on the host's list of harmless creatures: an innocent until it attacks first, not a monster.</summary>
        bool IsHarmlessCreature(AnklagerActor actor);
    }

    /// <summary>The witness stream before one exists: nothing happens.</summary>
    internal sealed class AnklagerNoWitness : IAnklagerWitness
    {
        public event Action<AnklagerHarm> Harmed { add { } remove { } }

        public event Action<AnklagerCrime> CrimeCommitted { add { } remove { } }

        public event Action<AnklagerAI, AnklagerCrime> CrimePerceived { add { } remove { } }

        public event Action<AnklagerActor> Forgiven { add { } remove { } }

        public bool IsWitnessed(AnklagerActor actor, Vector3 scene) => false;

        public bool IsHarmlessCreature(AnklagerActor actor) => false;
    }
}

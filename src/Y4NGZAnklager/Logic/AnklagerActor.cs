using System;

namespace Y4NGZAnklager
{
    internal enum AnklagerActorKind : byte
    {
        None,
        /// <summary>The id is the player's slot: its index in the round's player list.</summary>
        Player,
        /// <summary>The id is the enemy's network object id.</summary>
        Enemy,
    }

    /// <summary>
    /// Names one player or one enemy in the ledger, the witness stream, the snapshot and the RPCs. Both ids are the
    /// same on every machine. A player keeps its slot through death and until it disconnects; an enemy keeps its id
    /// until it despawns. An actor that is dead, disconnected or despawned is no longer present: nothing accuses,
    /// follows or blasts it, and its records are forgotten (see <see cref="IAnklagerActorProbe"/>).
    /// </summary>
    internal readonly struct AnklagerActor : IEquatable<AnklagerActor>
    {
        internal static readonly AnklagerActor None = default;

        internal readonly AnklagerActorKind Kind;
        internal readonly ulong Id;

        internal AnklagerActor(AnklagerActorKind kind, ulong id)
        {
            Kind = kind;
            Id = kind == AnklagerActorKind.None ? 0UL : id;
        }

        internal bool IsNone => Kind == AnklagerActorKind.None;

        internal bool IsPlayer => Kind == AnklagerActorKind.Player;

        internal bool IsEnemy => Kind == AnklagerActorKind.Enemy;

        internal static AnklagerActor Player(int slot)
        {
            return slot < 0 ? None : new AnklagerActor(AnklagerActorKind.Player, (ulong)slot);
        }

        internal static AnklagerActor Enemy(ulong networkObjectId)
        {
            return new AnklagerActor(AnklagerActorKind.Enemy, networkObjectId);
        }

        /// <summary>
        /// The actor from the two values a snapshot or an RPC carries. A kind that is not a known one, as a machine
        /// with another build could send, reads as <see cref="None"/>.
        /// </summary>
        internal static AnklagerActor FromWire(byte kind, ulong id)
        {
            return kind == (byte)AnklagerActorKind.Player || kind == (byte)AnklagerActorKind.Enemy
                ? new AnklagerActor((AnklagerActorKind)kind, id)
                : None;
        }

        public bool Equals(AnklagerActor other) => Kind == other.Kind && Id == other.Id;

        public override bool Equals(object obj) => obj is AnklagerActor other && Equals(other);

        public override int GetHashCode() => unchecked(((int)Kind * 397) ^ Id.GetHashCode());

        public static bool operator ==(AnklagerActor left, AnklagerActor right) => left.Equals(right);

        public static bool operator !=(AnklagerActor left, AnklagerActor right) => !left.Equals(right);

        public override string ToString()
        {
            return Kind == AnklagerActorKind.None ? "nobody" : Kind == AnklagerActorKind.Player ? "player " + Id : "enemy " + Id;
        }
    }

    /// <summary>Tells the pure rules whether an actor can still be accused, followed and blasted.</summary>
    internal interface IAnklagerActorProbe
    {
        /// <summary>
        /// True while the actor is in the round and alive: a controlled, living player, or a spawned enemy that is
        /// not dead. False for <see cref="AnklagerActor.None"/>.
        /// </summary>
        bool IsPresent(AnklagerActor actor);
    }
}

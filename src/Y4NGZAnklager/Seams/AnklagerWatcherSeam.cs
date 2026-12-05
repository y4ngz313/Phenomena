using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>What one Anklager sees, whom it picks and where it can go in an instant. Host only.</summary>
    internal interface IAnklagerWatcher
    {
        /// <summary>
        /// The actor this Anklager accuses most by its own ledger; none for nobody. Read every host frame, so it
        /// answers from kept state and allocates nothing.
        /// </summary>
        AnklagerActor Target(AnklagerAI anklager);

        /// <summary>The actor's eyes or centre are inside the sight cone, or it stands close by, and nothing blocks the line.</summary>
        bool CanSee(AnklagerAI anklager, AnklagerActor actor);

        bool CanSee(AnklagerAI anklager, Vector3 point);

        /// <summary>
        /// As <see cref="CanSee(AnklagerAI, AnklagerActor)"/> but all round: a clear line from the eyes to the
        /// actor's eyes or centre within the same range, whichever way the Anklager faces.
        /// </summary>
        bool CanSeeAround(AnklagerAI anklager, AnklagerActor actor);

        /// <summary>Somebody is close enough to watch; false lets the Anklager go dormant. Read every host frame.</summary>
        bool SomeoneNearby(AnklagerAI anklager);

        /// <summary>
        /// Asks for a teleport near <paramref name="target"/>. <paramref name="victim"/> is the one being
        /// protected in <see cref="AnklagerTeleportMode.Protect"/> and none otherwise. <paramref name="urgent"/>
        /// shortens the wait since the last teleport. True when a teleport began; false when teleporting is off,
        /// too soon, already under way or no place was found.
        /// </summary>
        bool TryTeleport(AnklagerAI anklager, AnklagerTeleportMode mode, AnklagerActor target, AnklagerActor victim, bool urgent);

        /// <summary>
        /// The Anklager is between places: gone from where it was and not yet solid where it arrives. Nothing
        /// moves it and no hit on it counts while this is true.
        /// </summary>
        bool IsTeleporting(AnklagerAI anklager);

        /// <summary>
        /// A destination the Anklager may walk to: <paramref name="goal"/> itself, or, when that lies inside the
        /// ship, the nearest point just outside the ship toward the Anklager. Every part passes each destination
        /// it sets through it; nothing else keeps the Anklager out of the ship.
        /// </summary>
        Vector3 OutsideShip(AnklagerAI anklager, Vector3 goal);

        /// <summary>
        /// The watcher's one crossing: while <paramref name="actor"/> stands on the other side of the facility's
        /// walls, the Anklager stands still and teleports to that side, concealed, as soon as the teleport rules
        /// allow it. False, and nothing done, while it stands on the actor's side. Called every frame it waits.
        /// </summary>
        bool WaitAcross(AnklagerAI anklager, AnklagerActor actor, float dt);

        /// <summary>
        /// One frame of a watch of <paramref name="accused"/> in the ship from <paramref name="point"/>, the ship
        /// rule's point; <paramref name="standing"/> while the Anklager stands there. With <c>DebugLogs</c> on it
        /// logs the watch's start and, once, its heading and the bearing to the accused when it has stood there.
        /// </summary>
        void NoteShipWatch(AnklagerAI anklager, AnklagerActor accused, Vector3 point, bool standing, float dt);
    }

    /// <summary>
    /// The watcher before it exists: it sees nothing, accuses nobody, never teleports or crosses, changes no
    /// destination and logs no watch.
    /// </summary>
    internal sealed class AnklagerNoWatcher : IAnklagerWatcher
    {
        public AnklagerActor Target(AnklagerAI anklager) => AnklagerActor.None;

        public bool CanSee(AnklagerAI anklager, AnklagerActor actor) => false;

        public bool CanSee(AnklagerAI anklager, Vector3 point) => false;

        public bool CanSeeAround(AnklagerAI anklager, AnklagerActor actor) => false;

        public bool SomeoneNearby(AnklagerAI anklager) => false;

        public bool TryTeleport(AnklagerAI anklager, AnklagerTeleportMode mode, AnklagerActor target, AnklagerActor victim, bool urgent) => false;

        public bool IsTeleporting(AnklagerAI anklager) => false;

        public Vector3 OutsideShip(AnklagerAI anklager, Vector3 goal) => goal;

        public bool WaitAcross(AnklagerAI anklager, AnklagerActor actor, float dt) => false;

        public void NoteShipWatch(AnklagerAI anklager, AnklagerActor accused, Vector3 point, bool standing, float dt)
        {
        }
    }
}

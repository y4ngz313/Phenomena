using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The watcher seam. Every answer comes from the Anklager's own host state; a client, a missing Anklager or one
    /// whose watcher is not set up gets the default's answer.
    /// </summary>
    internal sealed class AnklagerWatcherService : IAnklagerWatcher
    {
        public AnklagerActor Target(AnklagerAI anklager) => Hosts(anklager) ? anklager.WatcherTarget : AnklagerActor.None;

        public bool CanSee(AnklagerAI anklager, AnklagerActor actor) => Hosts(anklager) && anklager.WatcherCanSee(actor);

        public bool CanSee(AnklagerAI anklager, Vector3 point) => Hosts(anklager) && anklager.WatcherCanSee(point);

        public bool CanSeeAround(AnklagerAI anklager, AnklagerActor actor) => Hosts(anklager) && anklager.WatcherCanSeeAround(actor);

        public bool SomeoneNearby(AnklagerAI anklager) => Hosts(anklager) && anklager.WatcherSomeoneNearby;

        public bool TryTeleport(AnklagerAI anklager, AnklagerTeleportMode mode, AnklagerActor target, AnklagerActor victim, bool urgent)
        {
            return Hosts(anklager) && anklager.WatcherTryTeleport(mode, target, victim, urgent);
        }

        public bool IsTeleporting(AnklagerAI anklager) => Hosts(anklager) && anklager.WatcherTeleporting;

        public Vector3 OutsideShip(AnklagerAI anklager, Vector3 goal) => Hosts(anklager) ? anklager.WatcherOutsideShip(goal) : goal;

        public bool WaitAcross(AnklagerAI anklager, AnklagerActor actor, float dt)
        {
            return Hosts(anklager) && AnklagerWatcherBehaviours.WaitAcross(anklager, actor, Time.time, dt);
        }

        public void NoteShipWatch(AnklagerAI anklager, AnklagerActor accused, Vector3 point, bool standing, float dt)
        {
            if (Hosts(anklager))
                anklager.WatcherNoteShipWatch(accused, point, standing, dt);
        }

        private static bool Hosts(AnklagerAI anklager) => anklager != null && anklager.IsServer && anklager.WatcherHosting;
    }
}

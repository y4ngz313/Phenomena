using System;
using System.Collections.Generic;
using GameNetcodeStuff;

namespace Y4NGZAnklager
{
    // Every hook the parts implement, and the one place that calls them. A hook is a partial method without a
    // body here; the part that needs it writes the body in its own file. The parts and their order are always:
    // Witness, Watcher, Judgement, Presentation, Favor. Each call is guarded: a part's exception is logged once per
    // call site and the other parts still run.
    public sealed partial class AnklagerAI
    {
        private static readonly HashSet<string> FaultedSites = new HashSet<string>(StringComparer.Ordinal);

        // Every machine, from OnNetworkSpawn, before Start. The snapshot is readable; the vanilla fields of Start are not set yet.
        partial void WitnessNetworkSpawn();
        partial void WatcherNetworkSpawn();
        partial void JudgementNetworkSpawn();
        partial void PresentationNetworkSpawn();
        partial void FavorNetworkSpawn();

        // Every machine, at the end of Start, after vanilla Start and after the eye and head transforms are found.
        partial void WitnessStart();
        partial void WatcherStart();
        partial void JudgementStart();
        partial void PresentationStart();
        partial void FavorStart();

        // Host, from OnNetworkSpawn, before the brain exists: a part puts its behaviours in their slots with SetBehaviour.
        partial void WatcherInstallBehaviours();
        partial void JudgementInstallBehaviours();

        // Every machine, every frame, after the host's brain ran.
        partial void WitnessUpdate(float dt);
        partial void WatcherUpdate(float dt);
        partial void JudgementUpdate(float dt);
        partial void PresentationUpdate(float dt);
        partial void FavorUpdate(float dt);

        // Every machine, from LateUpdate: after the Animator wrote the bones.
        partial void WitnessLateUpdate();
        partial void WatcherLateUpdate();
        partial void JudgementLateUpdate();
        partial void PresentationLateUpdate();
        partial void FavorLateUpdate();

        // Host, from DoAIInterval, after vanilla sent the position.
        partial void WitnessAIInterval();
        partial void WatcherAIInterval();
        partial void JudgementAIInterval();
        partial void PresentationAIInterval();
        partial void FavorAIInterval();

        // Every machine that runs vanilla's HitEnemy for the hit: the hitter's own and, through vanilla's relay, the others.
        partial void WitnessHit(int force, PlayerControllerB playerWhoHit, int hitID);
        partial void WatcherHit(int force, PlayerControllerB playerWhoHit, int hitID);
        partial void JudgementHit(int force, PlayerControllerB playerWhoHit, int hitID);
        partial void PresentationHit(int force, PlayerControllerB playerWhoHit, int hitID);
        partial void FavorHit(int force, PlayerControllerB playerWhoHit, int hitID);

        // Every machine, at the end of Update, when the snapshot differs from the one the parts last heard.
        partial void WitnessSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current);
        partial void WatcherSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current);
        partial void JudgementSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current);
        partial void PresentationSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current);
        partial void FavorSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current);

        // Every machine, once, at despawn or destroy, after the host's brain ended its behaviour.
        partial void WitnessShutdown();
        partial void WatcherShutdown();
        partial void JudgementShutdown();
        partial void PresentationShutdown();
        partial void FavorShutdown();

        /// <summary>Logs a part's exception the first time its call site fails.</summary>
        internal static void Fault(string site, Exception e)
        {
            if (FaultedSites.Add(site))
                Plugin.Log?.LogError($"[{Plugin.EnemyName}] {site} failed; later failures there are not logged. {e}");
        }

        private void RaiseNetworkSpawn()
        {
            try { WitnessNetworkSpawn(); } catch (Exception e) { Fault("WitnessNetworkSpawn", e); }
            try { WatcherNetworkSpawn(); } catch (Exception e) { Fault("WatcherNetworkSpawn", e); }
            try { JudgementNetworkSpawn(); } catch (Exception e) { Fault("JudgementNetworkSpawn", e); }
            try { PresentationNetworkSpawn(); } catch (Exception e) { Fault("PresentationNetworkSpawn", e); }
            try { FavorNetworkSpawn(); } catch (Exception e) { Fault("FavorNetworkSpawn", e); }
        }

        private void RaiseStart()
        {
            try { WitnessStart(); } catch (Exception e) { Fault("WitnessStart", e); }
            try { WatcherStart(); } catch (Exception e) { Fault("WatcherStart", e); }
            try { JudgementStart(); } catch (Exception e) { Fault("JudgementStart", e); }
            try { PresentationStart(); } catch (Exception e) { Fault("PresentationStart", e); }
            try { FavorStart(); } catch (Exception e) { Fault("FavorStart", e); }
        }

        private void RaiseInstallBehaviours()
        {
            try { WatcherInstallBehaviours(); } catch (Exception e) { Fault("WatcherInstallBehaviours", e); }
            try { JudgementInstallBehaviours(); } catch (Exception e) { Fault("JudgementInstallBehaviours", e); }
        }

        private void RaiseUpdate(float dt)
        {
            try { WitnessUpdate(dt); } catch (Exception e) { Fault("WitnessUpdate", e); }
            try { WatcherUpdate(dt); } catch (Exception e) { Fault("WatcherUpdate", e); }
            try { JudgementUpdate(dt); } catch (Exception e) { Fault("JudgementUpdate", e); }
            try { PresentationUpdate(dt); } catch (Exception e) { Fault("PresentationUpdate", e); }
            try { FavorUpdate(dt); } catch (Exception e) { Fault("FavorUpdate", e); }
        }

        private void RaiseLateUpdate()
        {
            try { WitnessLateUpdate(); } catch (Exception e) { Fault("WitnessLateUpdate", e); }
            try { WatcherLateUpdate(); } catch (Exception e) { Fault("WatcherLateUpdate", e); }
            try { JudgementLateUpdate(); } catch (Exception e) { Fault("JudgementLateUpdate", e); }
            try { PresentationLateUpdate(); } catch (Exception e) { Fault("PresentationLateUpdate", e); }
            try { FavorLateUpdate(); } catch (Exception e) { Fault("FavorLateUpdate", e); }
        }

        private void RaiseAIInterval()
        {
            try { WitnessAIInterval(); } catch (Exception e) { Fault("WitnessAIInterval", e); }
            try { WatcherAIInterval(); } catch (Exception e) { Fault("WatcherAIInterval", e); }
            try { JudgementAIInterval(); } catch (Exception e) { Fault("JudgementAIInterval", e); }
            try { PresentationAIInterval(); } catch (Exception e) { Fault("PresentationAIInterval", e); }
            try { FavorAIInterval(); } catch (Exception e) { Fault("FavorAIInterval", e); }
        }

        private void RaiseHit(int force, PlayerControllerB playerWhoHit, int hitID)
        {
            try { WitnessHit(force, playerWhoHit, hitID); } catch (Exception e) { Fault("WitnessHit", e); }
            try { WatcherHit(force, playerWhoHit, hitID); } catch (Exception e) { Fault("WatcherHit", e); }
            try { JudgementHit(force, playerWhoHit, hitID); } catch (Exception e) { Fault("JudgementHit", e); }
            try { PresentationHit(force, playerWhoHit, hitID); } catch (Exception e) { Fault("PresentationHit", e); }
            try { FavorHit(force, playerWhoHit, hitID); } catch (Exception e) { Fault("FavorHit", e); }
        }

        private void RaiseSnapshotChanged(in AnklagerSnapshot previous, in AnklagerSnapshot current)
        {
            try { WitnessSnapshotChanged(previous, current); } catch (Exception e) { Fault("WitnessSnapshotChanged", e); }
            try { WatcherSnapshotChanged(previous, current); } catch (Exception e) { Fault("WatcherSnapshotChanged", e); }
            try { JudgementSnapshotChanged(previous, current); } catch (Exception e) { Fault("JudgementSnapshotChanged", e); }
            try { PresentationSnapshotChanged(previous, current); } catch (Exception e) { Fault("PresentationSnapshotChanged", e); }
            try { FavorSnapshotChanged(previous, current); } catch (Exception e) { Fault("FavorSnapshotChanged", e); }
        }

        private void RaiseShutdown()
        {
            try { WitnessShutdown(); } catch (Exception e) { Fault("WitnessShutdown", e); }
            try { WatcherShutdown(); } catch (Exception e) { Fault("WatcherShutdown", e); }
            try { JudgementShutdown(); } catch (Exception e) { Fault("JudgementShutdown", e); }
            try { PresentationShutdown(); } catch (Exception e) { Fault("PresentationShutdown", e); }
            try { FavorShutdown(); } catch (Exception e) { Fault("FavorShutdown", e); }
        }
    }
}

using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    // The witness stream at each Anklager: the host's ledger keeps one record per Anklager, a hit on it counts as
    // provocation, and the victims' machines send the harm their players suffer through it.
    public sealed partial class AnklagerAI
    {
        partial void WitnessNetworkSpawn()
        {
            if (IsServer)
                AnklagerSeams.WitnessService?.HostAddWatcher(this);
        }

        partial void WitnessUpdate(float dt)
        {
            if (IsServer)
                AnklagerSeams.WitnessService?.HostTick();
        }

        // Hits count although they do no harm, except while it is intangible in a teleport, as the original ignores
        // them then. Enough of them call Final Judgement on the hitter unless a blast is under way or a judgement is
        // already queued.
        partial void WitnessHit(int force, PlayerControllerB playerWhoHit, int hitID)
        {
            AnklagerWitnessService witness = AnklagerSeams.WitnessService;
            if (!IsServer || witness == null || AnklagerSeams.Watcher.IsTeleporting(this))
                return;

            AnklagerActor attacker = AnklagerActors.From(playerWhoHit);
            if (!witness.HostProvoke(this, attacker, force))
                return;

            AnklagerBrain brain = Brain;
            if (brain != null && !brain.HasQueuedJudgement && State != AnklagerState.Attacking)
                brain.QueueJudgement(attacker);
        }

        partial void WitnessShutdown()
        {
            AnklagerSeams.WitnessService?.RemoveWatcher(this);
        }

        /// <summary>
        /// The victim's machine: sends the harm its own player suffered to the host through a spawned Anklager; the
        /// host takes its own at once. Nothing is sent while no Anklager is spawned on this machine; with
        /// <c>DebugLogs</c> that is logged.
        /// </summary>
        internal static void WitnessReport(PlayerControllerB victim, AnklagerActor attacker, int damage, bool killed, Vector3 scene)
        {
            if (victim == null)
                return;

            AnklagerAI anklager = FirstSpawned();
            if (anklager == null)
            {
                LogNotSent(victim, attacker, killed, "no Anklager is spawned on this machine");
                return;
            }

            if (anklager.IsServer)
                HostReceiveHarm(victim, attacker, damage, killed, scene);
            else
                anklager.WitnessHarmServerRpc((int)victim.playerClientId, (byte)attacker.Kind, attacker.Id, damage, killed, scene);
        }

        /// <summary>The victim's machine, with <c>DebugLogs</c>: a harm it captured is not sent, and why.</summary>
        internal static void LogNotSent(PlayerControllerB victim, AnklagerActor attacker, bool killed, string reason)
        {
            if (Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {(killed ? "Death" : "Injury")} of {AnklagerActors.From(victim)} by {attacker} is not sent to the host: {reason}.");
        }

        [ServerRpc(RequireOwnership = false)]
        private void WitnessHarmServerRpc(int victimSlot, byte attackerKind, ulong attackerId, int damage, bool killed, Vector3 scene, ServerRpcParams rpcParams = default)
        {
            // Only the machine that runs the victim may report its harm.
            PlayerControllerB victim = VictimRpc.FromSlot(victimSlot);
            AnklagerActor attacker = AnklagerActor.FromWire(attackerKind, attackerId);
            if (VictimRpc.SenderOwnsSlot(rpcParams.Receive.SenderClientId, victim))
                HostReceiveHarm(victim, attacker, damage, killed, scene);
            else
                AnklagerWitnessService.LogNoCrime(attacker, AnklagerActor.Player(victimSlot), killed,
                    victim == null ? AnklagerHarmVerdict.UnknownVictim : AnklagerHarmVerdict.SenderNotOwner);
        }

        private static void HostReceiveHarm(PlayerControllerB victim, AnklagerActor attacker, int damage, bool killed, Vector3 scene)
        {
            try
            {
                AnklagerSeams.WitnessService?.HostReport(attacker, AnklagerActors.From(victim), false, Math.Max(damage, 0), killed, AnklagerWitnessService.PlayerFullHealth, scene);
            }
            catch (Exception e)
            {
                Fault("WitnessReport", e);
            }
        }

        /// <summary>
        /// The enemy's owner: its hit by <paramref name="killer"/> is killing <paramref name="enemy"/>; the host learns
        /// it before the death. Nothing is sent while no Anklager is spawned on this machine.
        /// </summary>
        internal static void WitnessNameKiller(EnemyAI enemy, AnklagerActor killer)
        {
            AnklagerAI anklager = FirstSpawned();
            if (anklager == null || !killer.IsPlayer)
                return;

            if (anklager.IsServer)
                AnklagerSeams.WitnessService?.HostNoteKiller(AnklagerActors.From(enemy), killer);
            else
                anklager.WitnessKillerServerRpc(enemy.NetworkObjectId, (int)killer.Id);
        }

        [ServerRpc(RequireOwnership = false)]
        private void WitnessKillerServerRpc(ulong enemyId, int killerSlot, ServerRpcParams rpcParams = default)
        {
            EnemyAI enemy = AnklagerActors.Enemy(AnklagerActor.Enemy(enemyId));
            PlayerControllerB killer = VictimRpc.FromSlot(killerSlot);
            if (enemy == null || killer == null)
                return;

            try
            {
                ulong sender = rpcParams.Receive.SenderClientId;
                AnklagerSeams.WitnessService?.HostReceiveKiller(AnklagerActors.From(enemy), AnklagerActors.From(killer),
                    VictimRpc.SenderOwnsSlot(sender, killer), enemy.OwnerClientId == sender);
            }
            catch (Exception e)
            {
                Fault("WitnessKiller", e);
            }
        }

        private static AnklagerAI FirstSpawned()
        {
            for (int i = 0; i < LiveList.Count; i++)
            {
                if (LiveList[i] != null && LiveList[i].IsSpawned)
                    return LiveList[i];
            }

            return null;
        }
    }
}

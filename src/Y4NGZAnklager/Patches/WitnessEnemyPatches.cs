using System;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager.Patches
{
    // Hits on enemies and their deaths. The host learns a player's hit from HitEnemyServerRpc, which carries the
    // hitter's slot, and every death from KillEnemy, which names no killer. The enemy's owner runs the killing hit
    // before it sends it, so that hit can reach the host after the death: the owner names the killer itself, from
    // the hit it is running when the enemy dies. Every patch here does nothing while no Anklager is spawned.
    internal static class WitnessEnemyHarm
    {
        /// <summary>The enemy a player's hit is running on, on this machine, and that player; null and nobody between hits.</summary>
        internal static EnemyAI HitEnemy;
        internal static AnklagerActor Hitter;

        /// <summary>The enemy's starting hit points, against which a serious injury is measured.</summary>
        internal static float FullHitPoints(EnemyAI enemy)
        {
            GameObject prefab = enemy.enemyType != null ? enemy.enemyType.enemyPrefab : null;
            EnemyAI template = prefab != null ? prefab.GetComponent<EnemyAI>() : null;
            return Mathf.Max(1f, template != null ? template.enemyHP : enemy.enemyHP);
        }

        internal static Mark Current => new Mark(HitEnemy, Hitter);

        /// <summary>Marks a hit; returns the mark to restore with <see cref="Exit"/>.</summary>
        internal static Mark Enter(EnemyAI enemy, AnklagerActor hitter)
        {
            Mark previous = Current;
            HitEnemy = enemy;
            Hitter = hitter;
            return previous;
        }

        internal static void Exit(in Mark previous)
        {
            HitEnemy = previous.Enemy;
            Hitter = previous.Hitter;
        }

        internal readonly struct Mark
        {
            internal readonly EnemyAI Enemy;
            internal readonly AnklagerActor Hitter;

            internal Mark(EnemyAI enemy, AnklagerActor hitter)
            {
                Enemy = enemy;
                Hitter = hitter;
            }
        }
    }

    // The hitter's own machine runs HitEnemy inside HitEnemyOnLocalClient, before it sends the hit.
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient))]
    internal static class WitnessHitEnemyLocalPatch
    {
        [HarmonyPrefix]
        private static void HitEnemyOnLocalClientPrefix(EnemyAI __instance, PlayerControllerB playerWhoHit, out WitnessEnemyHarm.Mark __state)
        {
            __state = AnklagerWitnessCapture.Open(AnklagerAI.Live.Count)
                ? WitnessEnemyHarm.Enter(__instance, AnklagerActors.From(playerWhoHit))
                : WitnessEnemyHarm.Current;
        }

        [HarmonyFinalizer]
        private static void HitEnemyOnLocalClientFinalizer(WitnessEnemyHarm.Mark __state) => WitnessEnemyHarm.Exit(__state);
    }

    // HitEnemyServerRpc runs twice on a host that hits (once sending, once executing) and its server body is the only
    // code that calls HitEnemyClientRpc there. This patch marks the enemy while the RPC runs; the client RPC's patch
    // takes the hit once, from inside the server body.
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyServerRpc))]
    internal static class WitnessHitEnemyServerPatch
    {
        internal static EnemyAI ServerHit;

        [HarmonyPrefix]
        private static void HitEnemyServerRpcPrefix(EnemyAI __instance, out EnemyAI __state)
        {
            __state = ServerHit;
            if (AnklagerWitnessCapture.Open(AnklagerAI.Live.Count) && __instance.IsServer)
                ServerHit = __instance;
        }

        [HarmonyFinalizer]
        private static void HitEnemyServerRpcFinalizer(EnemyAI __state) => ServerHit = __state;
    }

    // Every other machine runs the hit's HitEnemy inside HitEnemyClientRpc. On the host the same RPC is also where the
    // hit enters the stream, once, from inside the server body of HitEnemyServerRpc.
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyClientRpc))]
    internal static class WitnessHitEnemyClientPatch
    {
        [HarmonyPrefix]
        private static void HitEnemyClientRpcPrefix(EnemyAI __instance, int force, int playerWhoHit, out WitnessEnemyHarm.Mark __state)
        {
            if (!AnklagerWitnessCapture.Open(AnklagerAI.Live.Count))
            {
                __state = WitnessEnemyHarm.Current;
                return;
            }

            __state = WitnessEnemyHarm.Enter(__instance, AnklagerActors.From(VictimRpc.FromSlot(playerWhoHit)));
            if (!ReferenceEquals(WitnessHitEnemyServerPatch.ServerHit, __instance))
                return;

            WitnessHitEnemyServerPatch.ServerHit = null;
            try
            {
                AnklagerWitnessService witness = AnklagerSeams.WitnessService;
                AnklagerActor victim = AnklagerActors.From(__instance);
                AnklagerActor attacker = WitnessEnemyHarm.Hitter;
                if (witness != null && !victim.IsNone && !attacker.IsNone)
                {
                    Vector3 centre = AnklagerWitnessService.Centre(victim, __instance.transform.position);
                    witness.HostReport(attacker, victim, witness.IsHarmlessCreature(victim), force, false, WitnessEnemyHarm.FullHitPoints(__instance), centre);
                }
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessHitEnemy", e);
            }
        }

        [HarmonyFinalizer]
        private static void HitEnemyClientRpcFinalizer(WitnessEnemyHarm.Mark __state) => WitnessEnemyHarm.Exit(__state);
    }

    // The owner kills the enemy inside the hit that brought it down: it names that hit's player as the killer. The
    // name has to reach the host before the kill's own RPC, so it is sent from a prefix that first makes the same
    // checks with which KillEnemyOnOwnerClient refuses a kill.
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemyOnOwnerClient))]
    internal static class WitnessKillerPatch
    {
        [HarmonyPrefix]
        private static void KillEnemyOnOwnerClientPrefix(EnemyAI __instance, bool overrideDestroy)
        {
            if (!AnklagerWitnessCapture.Open(AnklagerAI.Live.Count) || !__instance.IsOwner || __instance.isEnemyDead
                || !ReferenceEquals(WitnessEnemyHarm.HitEnemy, __instance) || WitnessEnemyHarm.Hitter.IsNone)
            {
                return;
            }

            EnemyType type = __instance.enemyType;
            if (type == null || (!type.canDie && !type.destroyOnDeath && !overrideDestroy))
                return;

            try
            {
                AnklagerAI.WitnessNameKiller(__instance, WitnessEnemyHarm.Hitter);
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessKiller", e);
            }
        }
    }

    // Every death of an enemy, whether it dies or is destroyed, runs KillEnemy once on the host. The victim, its
    // place and whether it is harmless are read before a destroying kill despawns it.
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemy))]
    internal static class WitnessKillEnemyPatch
    {
        [HarmonyPrefix]
        private static void KillEnemyPrefix(EnemyAI __instance, out Death __state)
        {
            __state = default;
            if (!AnklagerWitnessCapture.Open(AnklagerAI.Live.Count) || !__instance.IsServer || __instance.isEnemyDead)
                return;

            try
            {
                AnklagerWitnessService witness = AnklagerSeams.WitnessService;
                AnklagerActor victim = AnklagerActors.From(__instance);
                if (witness != null && !victim.IsNone)
                {
                    Vector3 centre = AnklagerWitnessService.Centre(victim, __instance.transform.position);
                    __state = new Death(victim, witness.IsHarmlessCreature(victim), centre, WitnessEnemyHarm.FullHitPoints(__instance));
                }
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessKillEnemy", e);
            }
        }

        [HarmonyPostfix]
        private static void KillEnemyPostfix(EnemyAI __instance, bool destroy, Death __state)
        {
            if (!__state.Armed || !(__instance.isEnemyDead || (destroy && __instance.enemyType != null && __instance.enemyType.canBeDestroyed)))
                return;

            try
            {
                AnklagerSeams.WitnessService?.HostReport(AnklagerActor.None, __state.Victim, __state.Harmless, 0, true, __state.FullHitPoints, __state.Centre);
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessKillEnemy", e);
            }
        }

        internal readonly struct Death
        {
            internal readonly bool Armed;
            internal readonly AnklagerActor Victim;
            internal readonly bool Harmless;
            internal readonly Vector3 Centre;
            internal readonly float FullHitPoints;

            internal Death(AnklagerActor victim, bool harmless, Vector3 centre, float fullHitPoints)
            {
                Armed = true;
                Victim = victim;
                Harmless = harmless;
                Centre = centre;
                FullHitPoints = fullHitPoints;
            }
        }
    }
}

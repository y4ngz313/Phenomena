using System;
using System.Collections.Generic;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager.Patches
{
    // The victim's machine. Vanilla hurts and kills a player only on that player's own machine, and nothing it sends
    // names the attacker. The scope patches below name the attacker around the code that hurts; the damage and death
    // patches report the health lost and the death to the host. Every patch here does nothing while no Anklager is
    // spawned on this machine.
    internal static class WitnessVictim
    {
        internal static bool Open => AnklagerWitnessCapture.Open(AnklagerAI.Live.Count);

        /// <summary>The scope's attacker, else the enemy holding the player in a kill animation.</summary>
        internal static AnklagerActor Attacker(PlayerControllerB player)
        {
            return AnklagerWitnessCapture.Attacker(AnklagerWitnessScope.Current, AnklagerActors.From(player.inAnimationWithEnemy));
        }

        internal static Vector3 Centre(PlayerControllerB player) => AnklagerWitnessService.Centre(AnklagerActors.From(player), player.transform.position);
    }

    // Health lost without dying. A hurt that kills reports itself from KillPlayer, which DamagePlayer calls after it
    // set the health to 0, so the player's health before the hurt is kept here for that report.
    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
    internal static class WitnessDamagePlayerPatch
    {
        /// <summary>The player DamagePlayer is hurting now, or null.</summary>
        internal static PlayerControllerB Victim;
        /// <summary><see cref="Victim"/>'s health before the hurt.</summary>
        internal static int HealthBefore;

        [HarmonyPrefix]
        private static void DamagePlayerPrefix(PlayerControllerB __instance, out Hurt __state)
        {
            __state = default;
            if (!WitnessVictim.Open || !__instance.IsOwner || __instance.isPlayerDead)
                return;

            __state = new Hurt(Victim, HealthBefore, __instance.health);
            Victim = __instance;
            HealthBefore = __instance.health;
        }

        [HarmonyPostfix]
        private static void DamagePlayerPostfix(PlayerControllerB __instance, Hurt __state)
        {
            if (!__state.Armed)
                return;

            try
            {
                AnklagerActor attacker = WitnessVictim.Attacker(__instance);
                if (AnklagerWitnessCapture.IsReportedInjury(false, __instance.isPlayerDead, __state.Health, __instance.health, attacker))
                    AnklagerAI.WitnessReport(__instance, attacker, __state.Health - __instance.health, false, WitnessVictim.Centre(__instance));
                else if (AnklagerWitnessCapture.IsInjury(false, __instance.isPlayerDead, __state.Health, __instance.health))
                    AnklagerAI.LogNotSent(__instance, attacker, false, "no attacker was named");
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessDamagePlayer", e);
            }
        }

        [HarmonyFinalizer]
        private static void DamagePlayerFinalizer(Hurt __state)
        {
            if (!__state.Armed)
                return;

            Victim = __state.PreviousVictim;
            HealthBefore = __state.PreviousHealth;
        }

        internal readonly struct Hurt
        {
            internal readonly bool Armed;
            internal readonly PlayerControllerB PreviousVictim;
            internal readonly int PreviousHealth;
            internal readonly int Health;

            internal Hurt(PlayerControllerB previousVictim, int previousHealth, int health)
            {
                Armed = true;
                PreviousVictim = previousVictim;
                PreviousHealth = previousHealth;
                Health = health;
            }
        }
    }

    // A death, whoever caused it. The kill animation's enemy is read before KillPlayer clears it.
    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer))]
    internal static class WitnessKillPlayerPatch
    {
        [HarmonyPrefix]
        private static void KillPlayerPrefix(PlayerControllerB __instance, out Death __state)
        {
            __state = default;
            if (!WitnessVictim.Open || !__instance.IsOwner || __instance.isPlayerDead)
                return;

            try
            {
                int health = ReferenceEquals(WitnessDamagePlayerPatch.Victim, __instance) ? WitnessDamagePlayerPatch.HealthBefore : __instance.health;
                __state = new Death(WitnessVictim.Attacker(__instance), health, WitnessVictim.Centre(__instance));
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessKillPlayer", e);
            }
        }

        [HarmonyPostfix]
        private static void KillPlayerPostfix(PlayerControllerB __instance, Death __state)
        {
            if (!__state.Armed || !AnklagerWitnessCapture.IsReportedDeath(false, __instance.isPlayerDead))
                return;

            try
            {
                AnklagerAI.WitnessReport(__instance, __state.Attacker, __state.Health, true, __state.Centre);
            }
            catch (Exception e)
            {
                AnklagerAI.Fault("WitnessKillPlayer", e);
            }
        }

        internal readonly struct Death
        {
            internal readonly bool Armed;
            internal readonly AnklagerActor Attacker;
            internal readonly int Health;
            internal readonly Vector3 Centre;

            internal Death(AnklagerActor attacker, int health, Vector3 centre)
            {
                Armed = true;
                Attacker = attacker;
                Health = health;
                Centre = centre;
            }
        }
    }

    // An enemy's touch: vanilla's collision relay calls the enemy's OnCollideWithPlayer, which hurts at once. One
    // patch covers every enemy, vanilla or modded, that hurts through its touch.
    [HarmonyPatch(typeof(EnemyAICollisionDetect), "OnTriggerStay")]
    internal static class WitnessEnemyTouchPatch
    {
        [HarmonyPrefix]
        private static void OnTriggerStayPrefix(EnemyAICollisionDetect __instance, out AnklagerActor __state)
        {
            __state = WitnessVictim.Open ? AnklagerWitnessScope.Enter(AnklagerActors.From(__instance.mainScript)) : AnklagerWitnessScope.Current;
        }

        [HarmonyFinalizer]
        private static void OnTriggerStayFinalizer(AnklagerActor __state) => AnklagerWitnessScope.Exit(__state);
    }

    // Vanilla enemies that hurt the local player inside one of their own methods on the victim's machine, outside
    // their touch and without a kill animation: the Jester's kill, the Nutcracker's kick, the Maneater's kill, the
    // Snare Flea's squeeze, the Giant Sapsucker's peck, the Old Bird's missile and the Circuit Bees' sting.
    [HarmonyPatch]
    internal static class WitnessEnemyAttackPatch
    {
        private static readonly (Type Type, string Method)[] Attacks =
        {
            (typeof(JesterAI), "KillPlayerClientRpc"),
            (typeof(NutcrackerEnemyAI), "LegKickPlayer"),
            (typeof(CaveDwellerAI), "KillPlayerAnimationClientRpc"),
            (typeof(CentipedeAI), "DamagePlayerOnIntervals"),
            (typeof(GiantKiwiAI), "AnimationEventB"),
            (typeof(RadMechAI), "SetExplosion"),
            (typeof(RedLocustBees), "BeeKillPlayerOnLocalClient"),
        };

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach ((Type type, string name) in Attacks)
            {
                MethodInfo method = AccessTools.DeclaredMethod(type, name);
                if (method != null)
                    yield return method;
                else
                    Plugin.Log.LogWarning($"[{Plugin.EnemyName}] {type.Name}.{name} is missing; that attack is no longer attributed to the enemy.");
            }
        }

        [HarmonyPrefix]
        private static void AttackPrefix(EnemyAI __instance, out AnklagerActor __state)
        {
            __state = WitnessVictim.Open ? AnklagerWitnessScope.Enter(AnklagerActors.From(__instance)) : AnklagerWitnessScope.Current;
        }

        [HarmonyFinalizer]
        private static void AttackFinalizer(AnklagerActor __state) => AnklagerWitnessScope.Exit(__state);
    }

    // A player's melee: the victim's machine damages its player inside this RPC, which carries the hitter's slot.
    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayerFromOtherClientClientRpc))]
    internal static class WitnessMeleePatch
    {
        [HarmonyPrefix]
        private static void MeleePrefix(int playerWhoHit, out AnklagerActor __state)
        {
            __state = WitnessVictim.Open ? AnklagerWitnessScope.Enter(AnklagerActors.From(VictimRpc.FromSlot(playerWhoHit))) : AnklagerWitnessScope.Current;
        }

        [HarmonyFinalizer]
        private static void MeleeFinalizer(AnklagerActor __state) => AnklagerWitnessScope.Exit(__state);
    }

    // A shot: every machine runs ShootGun and each victim damages itself inside it. The gun knows its holder: a
    // player, or the Nutcracker that carries it.
    [HarmonyPatch(typeof(ShotgunItem), nameof(ShotgunItem.ShootGun))]
    internal static class WitnessShotgunPatch
    {
        [HarmonyPrefix]
        private static void ShootGunPrefix(ShotgunItem __instance, EnemyAI ___heldByEnemy, out AnklagerActor __state)
        {
            if (!WitnessVictim.Open)
            {
                __state = AnklagerWitnessScope.Current;
                return;
            }

            AnklagerActor shooter = ___heldByEnemy != null ? AnklagerActors.From(___heldByEnemy)
                : __instance.isHeld ? AnklagerActors.From(__instance.playerHeldBy)
                : AnklagerActor.None;
            __state = AnklagerWitnessScope.Enter(shooter);
        }

        [HarmonyFinalizer]
        private static void ShootGunFinalizer(AnklagerActor __state) => AnklagerWitnessScope.Exit(__state);
    }
}

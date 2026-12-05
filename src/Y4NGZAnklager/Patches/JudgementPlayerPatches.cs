using System;
using GameNetcodeStuff;
using HarmonyLib;

namespace Y4NGZAnklager.Patches
{
    // The judgement's hold on the machine that controls a player: each player's Update ticks its freeze and its
    // movement factor, and a frozen player does not jump.
    [HarmonyPatch(typeof(PlayerControllerB))]
    internal static class JudgementPlayerPatches
    {
        [HarmonyPatch("Update")]
        [HarmonyPostfix]
        private static void UpdatePostfix(PlayerControllerB __instance)
        {
            try { AnklagerJudgementPlayerHold.Tick(__instance); }
            catch (Exception e) { AnklagerAI.Fault("JudgementHoldTick", e); }
        }

        // Vanilla's jump reads neither input flag of the lock.
        [HarmonyPatch("Jump_performed")]
        [HarmonyPrefix]
        private static bool JumpPerformedPrefix(PlayerControllerB __instance) => !AnklagerJudgementPlayerHold.IsFrozen(__instance);
    }
}

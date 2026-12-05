using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager.Patches
{
    // A player who turns critical on its own machine sends the critical state but not its new health, so the host's
    // copy keeps the health from before the hit. The host notes it, and favor counts the player as injured until a
    // heal brings the real value. The host runs this RPC's body for every player, its own included.
    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.MakeCriticallyInjuredClientRpc))]
    internal static class FavorHealthPatches
    {
        [HarmonyPostfix]
        private static void MakeCriticallyInjuredClientRpcPostfix(PlayerControllerB __instance)
        {
            NetworkManager network = NetworkManager.Singleton;
            if (network == null || !network.IsServer || VictimRpc.IsVictimLocal(__instance))
                return;

            try { AnklagerSeams.FavorService.HostHealthUnknown(__instance); }
            catch (System.Exception e) { AnklagerAI.Fault("FavorCritical", e); }
        }
    }
}

using HarmonyLib;
using Unity.Netcode;

namespace Y4NGZAnklager.Patches
{
    // A player who leaves loses the Anklager's favor, so a later player in the same slot starts clean. The host runs
    // OnPlayerDC from its own disconnect callback; only the host keeps favor.
    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.OnPlayerDC))]
    internal static class FavorDisconnectPatches
    {
        [HarmonyPostfix]
        private static void OnPlayerDCPostfix(int playerObjectNumber)
        {
            NetworkManager network = NetworkManager.Singleton;
            if (network == null || !network.IsServer)
                return;

            try { AnklagerSeams.FavorService.HostForget(AnklagerActor.Player(playerObjectNumber)); }
            catch (System.Exception e) { AnklagerAI.Fault("FavorDisconnect", e); }
        }
    }
}

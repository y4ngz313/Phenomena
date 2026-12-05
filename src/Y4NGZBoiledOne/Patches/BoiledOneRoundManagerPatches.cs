using HarmonyLib;

namespace Y4NGZBoiledOne.Patches
{
    // Clears the host's cached DunGen room/door map as soon as the moon scene unloads,
    // before destroyed door or tile references can outlive the round.
    [HarmonyPatch(typeof(RoundManager))]
    internal static class BoiledOneRoundManagerPatches
    {
        [HarmonyPatch(nameof(RoundManager.UnloadSceneObjectsEarly))]
        [HarmonyPostfix]
        private static void UnloadSceneObjectsEarlyPostfix(RoundManager __instance)
        {
            if (__instance != null && __instance.IsServer)
                BoiledOneRoomMap.Clear();
        }
    }
}

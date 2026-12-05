using HarmonyLib;

namespace Y4NGZBoiledOne.Patches
{
    // While a Boiled One holds a door shut, vanilla does not open it or change its picture.
    [HarmonyPatch]
    internal static class BoiledOneDoorPatches
    {
        // Stops enemies opening a held door: they wait at it and open it once the hold ends.
        [HarmonyPatch(typeof(DoorLock), "OnTriggerStay")]
        [HarmonyPrefix]
        private static bool OnTriggerStayPrefix(DoorLock __instance)
        {
            return !BoiledOneDoorHold.IsHeld(__instance);
        }

        // Stops vanilla haunted doors swinging a held door.
        [HarmonyPatch(typeof(DoorLock), "TryDoorHaunt")]
        [HarmonyPrefix]
        private static bool TryDoorHauntPrefix(DoorLock __instance)
        {
            return !BoiledOneDoorHold.IsHeld(__instance);
        }

        // Stops the terminal and the breaker showing a held big door open; the hold shows their
        // last write when it lifts.
        [HarmonyPatch(typeof(AnimatedObjectTrigger), nameof(AnimatedObjectTrigger.SetBoolOnClientOnly))]
        [HarmonyPrefix]
        private static bool SetBoolOnClientOnlyPrefix(AnimatedObjectTrigger __instance, bool setTo)
        {
            return !BoiledOneDoorHold.BlocksPicture(__instance, setTo);
        }
    }
}

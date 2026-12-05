using GameNetcodeStuff;
using HarmonyLib;

namespace Y4NGZBoiledOne.Patches
{
    // The held victim's other inputs. PlayerInputLock's disableLookInput and disableMoveInput stop
    // looking and walking only; none of these handlers reads either flag, so the victim could still
    // jump, crouch, interact, emote, drop, switch and use items, which teammates see and which start
    // from the held camera. New presses and the release of the use button are both refused: the
    // victim stands frozen. Each prefix asks the running hold, so the block lives exactly as long as
    // the hold.
    [HarmonyPatch]
    internal static class BoiledOneKillInputPatches
    {
        [HarmonyPatch(typeof(PlayerControllerB), "Jump_performed")]
        [HarmonyPrefix]
        private static bool JumpPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "Crouch_performed")]
        [HarmonyPrefix]
        private static bool CrouchPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "Interact_performed")]
        [HarmonyPrefix]
        private static bool InteractPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        // Hold interactions; isHoldingInteract is cleared so grab logic and cursor tips see no stale hold.
        [HarmonyPatch(typeof(PlayerControllerB), "ClickHoldInteraction")]
        [HarmonyPrefix]
        private static bool ClickHoldInteractionPrefix(PlayerControllerB __instance)
        {
            if (!BoiledOneVictimHold.HoldsLocalPlayer(__instance))
                return true;

            __instance.isHoldingInteract = false;
            return false;
        }

        // Both emote handlers go through PerformEmote.
        [HarmonyPatch(typeof(PlayerControllerB), "PerformEmote")]
        [HarmonyPrefix]
        private static bool PerformEmotePrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "Discard_performed")]
        [HarmonyPrefix]
        private static bool DiscardPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "ScrollMouse_performed")]
        [HarmonyPrefix]
        private static bool ScrollMousePerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "UseUtilitySlot_performed")]
        [HarmonyPrefix]
        private static bool UseUtilitySlotPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        // Priority.First: a prefix returning false also skips the later bool prefixes, so another mod's
        // prefix on item use (Lethal Fists) does not run either.
        [HarmonyPatch(typeof(PlayerControllerB), "ActivateItem_performed")]
        [HarmonyPriority(Priority.First)]
        [HarmonyPrefix]
        private static bool ActivateItemPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        // The release of a hold-to-use item: for a wound-up shovel it is the swing, cast from the held camera.
        [HarmonyPatch(typeof(PlayerControllerB), "ActivateItem_canceled")]
        [HarmonyPrefix]
        private static bool ActivateItemCanceledPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "ItemSecondaryUse_performed")]
        [HarmonyPrefix]
        private static bool ItemSecondaryUsePerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "ItemTertiaryUse_performed")]
        [HarmonyPrefix]
        private static bool ItemTertiaryUsePerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "InspectItem_performed")]
        [HarmonyPrefix]
        private static bool InspectItemPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }

        [HarmonyPatch(typeof(PlayerControllerB), "QEItemInteract_performed")]
        [HarmonyPrefix]
        private static bool QEItemInteractPerformedPrefix(PlayerControllerB __instance)
        {
            return !BoiledOneVictimHold.HoldsLocalPlayer(__instance);
        }
    }
}

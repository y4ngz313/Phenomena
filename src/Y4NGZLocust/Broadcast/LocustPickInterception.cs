using HarmonyLib;

namespace Y4NGZLocust.Broadcast
{
    // A vanilla indoor pick of the Locust opens no vent: the Locust spawns at once, hidden, and places
    // its own TV. Vanilla has already charged power, diversity and the spawn count
    // (RoundManager.cs:2483-2503); SpawnEnemyGameObject charges nothing (:2586-2624). DawnLib wraps
    // AssignRandomEnemyToVent too, in no defined order, so neither patch relies on order.
    [HarmonyPatch]
    internal static class LocustPickInterception
    {
        // Server only: set while the postfix spawns a picked Locust. Instantiate, NetworkObject.Spawn and its
        // OnNetworkSpawn run inside SpawnEnemyGameObject, so the first Locust spawn hook to take it is the
        // picked one; a Locust spawned later within the same call reads false.
        private static bool s_spawningPick;

        internal static bool TakeSpawningPick()
        {
            bool pick = s_spawningPick;
            s_spawningPick = false;
            return pick;
        }

        [HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        [HarmonyPrefix]
        private static void AssignRandomEnemyToVentPrefix(RoundManager __instance, EnemyVent vent,
            out (bool Occupied, float Power, float PowerNoDeaths, int Diversity, int Spawned) __state)
        {
            EnemyType locust = Plugin.LocustEnemyType;
            __state = (vent != null && vent.occupied, __instance.currentEnemyPower, __instance.currentEnemyPowerNoDeaths,
                __instance.currentInsideEnemyDiversityLevel, locust != null ? locust.numberSpawned : 0);
        }

        [HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        [HarmonyPostfix]
        private static void AssignRandomEnemyToVentPostfix(RoundManager __instance, EnemyVent vent,
            (bool Occupied, float Power, float PowerNoDeaths, int Diversity, int Spawned) __state)
        {
            EnemyType locust = Plugin.LocustEnemyType;
            if (!__instance.IsServer || vent == null || locust == null
                || !PickAccounting.ShouldIntercept(__state.Occupied, vent.occupied, vent.enemyType == locust))
            {
                return;
            }

            vent.occupied = false;
            s_spawningPick = true;
            try
            {
                __instance.SpawnEnemyGameObject(vent.floorNode.position, vent.floorNode.eulerAngles.y, vent.enemyTypeIndex);
            }
            finally
            {
                s_spawningPick = false;
            }

            Plugin.Log.LogInfo($"Locust pick intercepted at vent {vent.name}: power {__state.Power}->{__instance.currentEnemyPower}, "
                + $"powerNoDeaths {__state.PowerNoDeaths}->{__instance.currentEnemyPowerNoDeaths}, "
                + $"diversity {__state.Diversity}->{__instance.currentInsideEnemyDiversityLevel}, "
                + $"numberSpawned {__state.Spawned}->{locust.numberSpawned}; no vent opened");
        }

        // Only this RPC marks a client's vent occupied (EnemyVent.cs:83-105), and only an occupied vent
        // plays its sound (:107-130). Skipping it on the server for a Locust keeps every vent silent.
        [HarmonyPatch(typeof(EnemyVent), nameof(EnemyVent.SyncVentSpawnTimeClientRpc))]
        [HarmonyPrefix]
        private static bool SyncVentSpawnTimeClientRpcPrefix(EnemyVent __instance, int enemyIndex)
        {
            return !PickAccounting.ShouldSuppressVentSync(__instance.IsServer, IsLocust(enemyIndex));
        }

        private static bool IsLocust(int enemyIndex)
        {
            SelectableLevel level = RoundManager.Instance != null ? RoundManager.Instance.currentLevel : null;
            return level != null && Plugin.LocustEnemyType != null && enemyIndex >= 0 && enemyIndex < level.Enemies.Count
                && level.Enemies[enemyIndex].enemyType == Plugin.LocustEnemyType;
        }
    }
}

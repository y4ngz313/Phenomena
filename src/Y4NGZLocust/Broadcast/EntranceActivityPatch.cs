using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Y4NGZLocust.Broadcast
{
    // EntranceTeleport.Update (EntranceTeleport.cs:487-528) shows "[Near activity detected!]" for any enemy in
    // SpawnedEnemies within 7.7 m of the exit that is not dead (:505-512). A Locust still searching for its TV
    // room stands hidden at the vent it was picked at, so it counts only once its TV is placed. The patch swaps
    // the loop's isEnemyDead read (:507) for IsInactive; it runs on every machine, as the vanilla check does.
    [HarmonyPatch]
    internal static class EntranceActivityPatch
    {
        // A plain list instead of CodeMatcher: its constructor names ILGenerator from mscorlib, which a
        // netstandard2.1 build cannot resolve.
        [HarmonyPatch(typeof(EntranceTeleport), "Update")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> UpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo isEnemyDead = AccessTools.Field(typeof(EnemyAI), nameof(EnemyAI.isEnemyDead));
            var code = new List<CodeInstruction>(instructions);
            int index = code.FindIndex(instruction => instruction.LoadsField(isEnemyDead));
            if (index < 0)
            {
                Plugin.Log.LogWarning("EntranceTeleport.Update has no isEnemyDead read (another mod rewrote it?); an unplaced Locust may show as near activity.");
                return code;
            }

            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.Method(typeof(EntranceActivityPatch), nameof(IsInactive));
            return code;
        }

        private static bool IsInactive(EnemyAI enemy)
        {
            return enemy.isEnemyDead || (enemy is LocustAI locust && locust.BroadcastUnplaced);
        }
    }
}

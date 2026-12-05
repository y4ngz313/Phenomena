using System;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>Contextual DawnLib spawn policy for the Anklager: <see cref="SpawnWeightTable.Anklager"/> by moon and interior.</summary>
    internal sealed class AnklagerSpawnWeights : ContextualSpawnWeights
    {
        internal AnklagerSpawnWeights(
            Func<float> multiplier,
            Func<string> moonOverrides,
            Action<string> logWarning)
            : base(SpawnWeightTable.Anklager, "Anklager", multiplier, moonOverrides, logWarning)
        {
        }
    }
}

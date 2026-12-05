using System;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    /// <summary>Contextual DawnLib spawn policy for the Locust: <see cref="SpawnWeightTable.Locust"/> by moon and interior.</summary>
    internal sealed class LocustSpawnWeights : ContextualSpawnWeights
    {
        internal LocustSpawnWeights(
            Func<float> multiplier,
            Func<string> moonOverrides,
            Action<string> logWarning)
            : base(SpawnWeightTable.Locust, "Locust", multiplier, moonOverrides, logWarning)
        {
        }
    }
}

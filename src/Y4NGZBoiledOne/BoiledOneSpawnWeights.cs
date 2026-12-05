using System;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    /// <summary>Contextual DawnLib spawn policy for the Boiled One: <see cref="SpawnWeightTable.BoiledOne"/> by moon and interior.</summary>
    internal sealed class BoiledOneSpawnWeights : ContextualSpawnWeights
    {
        internal BoiledOneSpawnWeights(
            Func<float> multiplier,
            Func<string> moonOverrides,
            Action<string> logWarning)
            : base(SpawnWeightTable.BoiledOne, "The Boiled One", multiplier, moonOverrides, logWarning)
        {
        }
    }
}

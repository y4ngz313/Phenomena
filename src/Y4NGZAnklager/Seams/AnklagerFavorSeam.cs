namespace Y4NGZAnklager
{
    /// <summary>Whom the Anklager likes. Host only.</summary>
    internal interface IAnklagerFavor
    {
        AnklagerFavorTier Tier(AnklagerActor actor);

        /// <summary>What the ledger multiplies a crime's guilt by when <paramref name="victim"/> is harmed: 1 for a neutral victim.</summary>
        float ProtectMultiplier(AnklagerActor victim);
    }

    /// <summary>Favor before it exists: it likes nobody.</summary>
    internal sealed class AnklagerNoFavor : IAnklagerFavor
    {
        public AnklagerFavorTier Tier(AnklagerActor actor) => AnklagerFavorTier.Neutral;

        public float ProtectMultiplier(AnklagerActor victim) => 1f;
    }
}

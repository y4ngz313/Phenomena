namespace Y4NGZAnklager
{
    /// <summary>Converts the original's lengths; speeds also take the config's speed factor.</summary>
    internal static class AnklagerUnits
    {
        internal const float MetresPerUnit = 0.01905f;

        internal static float Metres(float units) => units * MetresPerUnit;
    }
}

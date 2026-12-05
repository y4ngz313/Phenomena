namespace Y4NGZAnklager
{
    /// <summary>Whether an effect may use an asset from the bundle; decided once per asset.</summary>
    internal enum AnklagerAssetUse : byte
    {
        Unchecked,
        /// <summary>The asset is there and has the shader property the effect writes.</summary>
        Ready,
        /// <summary>The effect stays off for the session.</summary>
        Off,
    }

    /// <summary>
    /// The bundle assets the presentation needs a shader property on, and the rule that turns one effect off when
    /// the asset or its property is missing: decided at the first use, never again, with one log line. The loader
    /// logs a missing asset itself, so only a missing property adds a line here.
    /// </summary>
    internal static class AnklagerPresentationAssets
    {
        /// <summary>The tint of <c>AnklagerGlow</c> and <c>AnklagerGlowNoDepth</c> (HDRP/Unlit).</summary>
        internal const string GlowColourProperty = "_UnlitColor";

        /// <summary>The emission of the <c>AnklagerHead</c> material (HDRP/Lit).</summary>
        internal const string EmissionProperty = "_EmissiveColor";

        /// <summary>
        /// True when the effect may use the asset. The first call decides from <paramref name="present"/> and
        /// <paramref name="hasProperty"/>; later calls keep that answer. <paramref name="logNow"/> is true once,
        /// on the call that turns the effect off for a missing property.
        /// </summary>
        internal static bool Resolve(ref AnklagerAssetUse use, bool present, bool hasProperty, out bool logNow)
        {
            logNow = false;
            if (use == AnklagerAssetUse.Unchecked)
            {
                use = present && hasProperty ? AnklagerAssetUse.Ready : AnklagerAssetUse.Off;
                logNow = present && !hasProperty;
            }

            return use == AnklagerAssetUse.Ready;
        }
    }
}

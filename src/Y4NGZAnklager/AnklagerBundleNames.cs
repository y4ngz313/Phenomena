namespace Y4NGZAnklager
{
    /// <summary>
    /// Every asset path and object name the plugin looks up in its bundle. The Animator state and sound names are in
    /// <see cref="AnklagerAssetNames"/>.
    /// </summary>
    internal static class AnklagerBundleNames
    {
        internal const string BundleFileName = "y4ngzanklager.bundle";

        internal const string RootPrefabPath = "Assets/Y4NGZ/Anklager/Prefabs/Anklager.prefab";

        /// <summary>A sound is this folder, its <see cref="AnklagerAssetNames.SoundName"/> and <see cref="AudioExtension"/>.</summary>
        internal const string AudioFolder = "Assets/Y4NGZ/Anklager/Audio/";
        internal const string AudioExtension = ".wav";

        /// <summary>An effect texture is this folder, one of the texture names and <see cref="TextureExtension"/>.</summary>
        internal const string TextureFolder = "Assets/Y4NGZ/Anklager/Textures/";
        internal const string TextureExtension = ".png";
        /// <summary>The soft round sprite of the halo, the charge core, the bursts and the bless beam.</summary>
        internal const string GlowTexture = "glow";
        /// <summary>The dark screen edge of a guilty player.</summary>
        internal const string VignetteTexture = "vignette";
        /// <summary>The normal map that warps a guilty player's view.</summary>
        internal const string GuiltWarpNormalTexture = "guilt_warp_n";

        /// <summary>An effect material is this folder, one of the material names and <see cref="MaterialExtension"/>.</summary>
        internal const string MaterialFolder = "Assets/Y4NGZ/Anklager/Materials/";
        internal const string MaterialExtension = ".mat";
        /// <summary>Additive, depth tested, textured with <see cref="GlowTexture"/>.</summary>
        internal const string GlowMaterial = "AnklagerGlow";
        /// <summary>As <see cref="GlowMaterial"/> but drawn through geometry.</summary>
        internal const string GlowNoDepthMaterial = "AnklagerGlowNoDepth";

        // Children of the root prefab.
        internal const string VisualRoot = "VisualRoot";
        internal const string ScanNode = "ScanNode";
        internal const string Collision = "Collision";

        // Under VisualRoot.
        internal const string HeadBone = "Star_Head";
        internal const string EyeBone = "Star_Eye";
        /// <summary>The sight origin: a child of <see cref="EyeBone"/>.</summary>
        internal const string EyesAttachment = "eyes";
        /// <summary>The blast origin and the place of the head's light: a child of <see cref="HeadBone"/>.</summary>
        internal const string HeadGlowAttachment = "head_glow";
        /// <summary>A disabled point light under <see cref="HeadGlowAttachment"/>.</summary>
        internal const string HeadLight = "HeadLight";
        /// <summary>The head's material on the body renderer; its emission is the glow.</summary>
        internal const string HeadMaterial = "AnklagerHead";

        // A name a part adds later goes under its own heading below and nowhere else in this file.
        // Witness.
        // Watcher.
        // Judgement.
        // Presentation.
        // Favor.
    }
}

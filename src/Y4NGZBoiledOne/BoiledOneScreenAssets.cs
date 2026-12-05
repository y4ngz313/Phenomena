using UnityEngine;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The sounds and analog-horror glitch/flicker images of the haunted player's screen, loaded
    /// once from the shipped <c>y4ngzboiledone.bundle</c> (no bundle rebuild required).
    /// <list type="bullet">
    /// <item><c>screenvis/1..20.png</c>: dark looming Boiled One face (nightmare strobe flicker + vanish slot 0).</item>
    /// <item><c>screenvis3/1..20.png</c>: grainy static silhouettes (vanish slots 1-2 + close proximity ghost flicker).</item>
    /// <item><c>screenvis2/{5,6,7,15,16,17}.png</c>: pure screaming wide-jaw Boiled One face frames (D26 proximity lunge snap; GMod corridor frames 1..4 and 10..14 are never loaded).</item>
    /// </list>
    /// </summary>
    internal static class BoiledOneScreenAssets
    {
        private const string AudioDir = "Assets/Y4NGZ/BoiledOne/Audio/";
        private const string FaceFlickerDir = "Assets/Y4NGZ/BoiledOne/Scare/screenvis/";
        private const string StaticSilhouetteDir = "Assets/Y4NGZ/BoiledOne/Scare/screenvis3/";
        private const string LungeFaceDir = "Assets/Y4NGZ/BoiledOne/Scare/screenvis2/";

        private static readonly string[] ScreamNames = { "scream", "scream2" };
        // Verified non-corridor screaming wide-jaw Boiled One close-up frames in screenvis2.
        private static readonly int[] LungeFaceFrameNumbers = { 5, 6, 7, 15, 16, 17 };
        // Verified looming (close) vs receding (dissolving) static silhouettes in screenvis3 (0-based).
        private static readonly int[] LoomingStaticIndices = { 5, 6, 7, 13, 14, 15, 16 };
        private static readonly int[] RecedingStaticIndices = { 0, 1, 8, 11, 18, 19 };

        private static bool _loaded;

        internal static AudioClip Horn { get; private set; }

        internal static readonly AudioClip[] WhisperLines = new AudioClip[BoiledOneExhaustionTuning.WhisperLineCount];

        internal static readonly AudioClip[] Screams = new AudioClip[BoiledOneExhaustionTuning.ScreamCount];

        internal static readonly Texture2D[] FaceFlickerFrames = new Texture2D[BoiledOneExhaustionTuning.ScareFrameCount];

        internal static readonly Texture2D[] StaticSilhouetteFrames = new Texture2D[BoiledOneExhaustionTuning.ScareFrameCount];

        internal static readonly Texture2D[] LungeFaceFrames = new Texture2D[LungeFaceFrameNumbers.Length];

        internal static void EnsureLoaded()
        {
            if (_loaded)
                return;

            _loaded = true;
            Horn = Load<AudioClip>(AudioDir + "warning voice.wav");
            for (int i = 0; i < WhisperLines.Length; i++)
                WhisperLines[i] = Load<AudioClip>(AudioDir + "speak" + (i + 1) + ".wav");
            for (int i = 0; i < Screams.Length; i++)
                Screams[i] = Load<AudioClip>(AudioDir + ScreamNames[i] + ".wav");
            for (int frame = 0; frame < FaceFlickerFrames.Length; frame++)
                FaceFlickerFrames[frame] = Load<Texture2D>(FaceFlickerDir + (frame + 1) + ".png");
            for (int frame = 0; frame < StaticSilhouetteFrames.Length; frame++)
                StaticSilhouetteFrames[frame] = Load<Texture2D>(StaticSilhouetteDir + (frame + 1) + ".png");
            for (int i = 0; i < LungeFaceFrameNumbers.Length; i++)
                LungeFaceFrames[i] = Load<Texture2D>(LungeFaceDir + LungeFaceFrameNumbers[i] + ".png");
        }

        /// <summary>
        /// Picks a verified pure Boiled One texture for D25 vanish glitch slot 0..2:
        /// 0 = staring close-up face (<c>screenvis</c> 11..18), 1 = looming static silhouette
        /// (<c>screenvis3</c>), 2 = receding dissolving silhouette (<c>screenvis3</c>).
        /// </summary>
        internal static Texture2D VanishFrame(int slot, int seed)
        {
            uint unsignedSeed = unchecked((uint)seed);
            Texture2D chosen;
            switch (slot)
            {
                case 0:
                    chosen = FaceFlickerFrames[10 + (int)(unsignedSeed % 8u)];
                    break;
                case 1:
                    chosen = StaticSilhouetteFrames[LoomingStaticIndices[(int)(unsignedSeed % (uint)LoomingStaticIndices.Length)]];
                    break;
                case 2:
                    chosen = StaticSilhouetteFrames[RecedingStaticIndices[(int)(unsignedSeed % (uint)RecedingStaticIndices.Length)]];
                    break;
                default:
                    return null;
            }

            return chosen != null ? chosen : FaceFlickerFrames[(int)(unsignedSeed % (uint)FaceFlickerFrames.Length)];
        }

        private static T Load<T>(string path) where T : Object
        {
            T asset = Plugin.ModAssets != null ? Plugin.ModAssets.LoadAsset<T>(path) : null;
            if (asset == null)
                Plugin.Log.LogError($"{Plugin.BundleFilename} has no {typeof(T).Name} at {path}; the screen effect that uses it is skipped.");
            return asset;
        }
    }
}

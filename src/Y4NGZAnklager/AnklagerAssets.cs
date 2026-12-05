using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The plugin's one bundle and every lookup in it. A sound is loaded once and kept; a missing asset returns
    /// null and logs one error for its path.
    /// </summary>
    internal static class AnklagerAssets
    {
        private static readonly AudioClip[] Clips = new AudioClip[AnklagerAssetNames.SoundCount];
        private static readonly bool[] ClipLoaded = new bool[AnklagerAssetNames.SoundCount];

        internal static AssetBundle Bundle { get; private set; }

        /// <summary>Loads the bundle beside the plugin DLL; false, after the loader's one error line, when it is missing or unreadable.</summary>
        internal static bool LoadBundle()
        {
            Bundle = PluginBoot.LoadBundle(typeof(Plugin).Assembly, AnklagerBundleNames.BundleFileName, Plugin.Log);
            return Bundle != null;
        }

        internal static GameObject RootPrefab() => Load<GameObject>(AnklagerBundleNames.RootPrefabPath);

        internal static AudioClip Clip(AnklagerSound sound)
        {
            int index = (int)sound;
            if (index >= Clips.Length)
                return null;

            if (!ClipLoaded[index])
            {
                ClipLoaded[index] = true;
                Clips[index] = Load<AudioClip>(AnklagerBundleNames.AudioFolder + AnklagerAssetNames.SoundName(sound) + AnklagerBundleNames.AudioExtension);
            }

            return Clips[index];
        }

        /// <summary>An effect texture by one of the texture names of <see cref="AnklagerBundleNames"/>. The caller keeps the result.</summary>
        internal static Texture2D Texture(string name)
        {
            return Load<Texture2D>(AnklagerBundleNames.TextureFolder + name + AnklagerBundleNames.TextureExtension);
        }

        /// <summary>An effect material by one of the material names of <see cref="AnklagerBundleNames"/>. The caller keeps the result.</summary>
        internal static Material Material(string name)
        {
            return Load<Material>(AnklagerBundleNames.MaterialFolder + name + AnklagerBundleNames.MaterialExtension);
        }

        private static T Load<T>(string path) where T : Object
        {
            T asset = Bundle != null ? Bundle.LoadAsset<T>(path) : null;
            if (asset == null)
                Plugin.ErrorOnce("asset:" + path, $"[{PluginInfo.PLUGIN_NAME}] {AnklagerBundleNames.BundleFileName} holds no {typeof(T).Name} at {path}.");
            return asset;
        }
    }
}

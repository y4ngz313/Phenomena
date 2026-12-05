using UnityEngine;

namespace Y4NGZLocust
{
    /// <summary>
    /// The Locust's own sounds, the crawl-out's and the hunt's, loaded once from the bundle. A clip the bundle lacks is
    /// logged at load and stays null; everything that plays these skips a null clip.
    /// </summary>
    internal static class HuntAudio
    {
        private const string Folder = "assets/y4ngz/locust/audio/";
        private const int StepCount = 4;

        internal static readonly AudioClip[] Steps = new AudioClip[StepCount];
        internal static readonly AudioClip[] Speech = new AudioClip[HuntSpeech.LineCount];

        internal static AudioClip Kill { get; private set; }

        /// <summary>The breathing the voice loops while it is not speaking.</summary>
        internal static AudioClip IdleLoop { get; private set; }

        /// <summary>The sound the crawl-out starts with.</summary>
        internal static AudioClip Emerge { get; private set; }

        internal static void Load(AssetBundle bundle)
        {
            for (int i = 0; i < Steps.Length; i++)
                Steps[i] = LoadClip(bundle, "locust_body_step" + (i + 1));
            for (int i = 0; i < Speech.Length; i++)
                Speech[i] = LoadClip(bundle, "locust_speech" + (i + 1));
            Kill = LoadClip(bundle, "locust_killsfx");
            IdleLoop = LoadClip(bundle, "locust_idleloop");
            Emerge = LoadClip(bundle, "locust_emerge");
        }

        private static AudioClip LoadClip(AssetBundle bundle, string name)
        {
            string path = Folder + name + ".wav";
            AudioClip clip = bundle.LoadAsset<AudioClip>(path);
            if (clip == null)
                Plugin.Log.LogWarning($"[Locust] {Plugin.BundleFilename} has no {path}; the hunt plays without it.");
            return clip;
        }
    }
}

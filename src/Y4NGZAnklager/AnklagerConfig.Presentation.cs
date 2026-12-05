using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>Config entries for the guilt effects and the Anklager's lights.</summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionPresentation = "Presentation";

        public AnklagerPresetSetting<float> GuiltIntensity { get; private set; }
        public ConfigEntry<float> LightIntensity { get; private set; }
        public ConfigEntry<float> GuiltEffectStrength { get; private set; }
        public ConfigEntry<bool> HeartbeatEnabled { get; private set; }
        public ConfigEntry<bool> WhispersEnabled { get; private set; }
        public ConfigEntry<bool> DistortionEnabled { get; private set; }
        public ConfigEntry<bool> LightsEnabled { get; private set; }
        public ConfigEntry<bool> FearEnabled { get; private set; }

        partial void BindPresentation(ConfigFile config)
        {
            GuiltIntensity = BindPresetFloat(config, SectionPresentation, AnklagerPresetKey.GuiltIntensity, 1f,
                "Strength of the guilt effects every guilty player gets. Host-only.", 0f, 2f);
            LightIntensity = config.Bind(SectionPresentation, "LightIntensity", 1f,
                new ConfigDescription(
                    "Local: brightness of the Anklager's glow and lights on your screen.",
                    new AcceptableValueRange<float>(0f, 3f)));
            GuiltEffectStrength = config.Bind(SectionPresentation, "GuiltEffectStrength", 1f,
                new ConfigDescription(
                    "Local: strength of your own guilt effects, sound and screen; the white flash of a blast stays.",
                    new AcceptableValueRange<float>(0f, 1f)));
            HeartbeatEnabled = config.Bind(SectionPresentation, "HeartbeatEnabled", true,
                "Local: you hear a heartbeat while guilty.");
            WhispersEnabled = config.Bind(SectionPresentation, "WhispersEnabled", true,
                "Local: you hear whispers while guilty.");
            DistortionEnabled = config.Bind(SectionPresentation, "DistortionEnabled", true,
                "Local: your view warps and blurs while guilty.");
            LightsEnabled = config.Bind(SectionPresentation, "LightsEnabled", true,
                "Local: the Anklager's head and its bursts cast light.");
            FearEnabled = config.Bind(SectionPresentation, "FearEnabled", true,
                "Local: your character's fear rises with guilt, which can bring on the game's heartbeat, screen filter and tense music.");
        }
    }
}

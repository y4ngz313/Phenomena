using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>Config entries for how the Anklager watches, follows and teleports.</summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionMovement = "Movement";

        public ConfigEntry<float> DetectionRange { get; private set; }
        public ConfigEntry<bool> ObserveCreatures { get; private set; }
        public ConfigEntry<float> SpeedPeaceful { get; private set; }
        public ConfigEntry<float> SpeedStalking { get; private set; }
        public AnklagerPresetSetting<float> SpeedEnraged { get; private set; }
        public ConfigEntry<float> SpeedFactor { get; private set; }
        public ConfigEntry<bool> TeleportEnabled { get; private set; }
        public ConfigEntry<float> TeleportMinRange { get; private set; }
        public ConfigEntry<float> TeleportMaxRange { get; private set; }
        public AnklagerPresetSetting<float> TeleportCooldownSeconds { get; private set; }

        partial void BindWatcher(ConfigFile config)
        {
            DetectionRange = config.Bind(SectionMovement, "DetectionRange", 57.15f,
                new ConfigDescription(
                    "Furthest distance in metres at which the Anklager observes and follows. Host-only.",
                    new AcceptableValueRange<float>(4.8768f, 381f)));
            ObserveCreatures = config.Bind(SectionMovement, "ObserveCreatures", true,
                "While calm it also watches creatures, not only the crew. Host-only.");
            SpeedPeaceful = config.Bind(SectionMovement, "SpeedPeaceful", 1.04775f,
                new ConfigDescription(
                    "Calm speed in metres per second before SpeedFactor. Host-only.",
                    new AcceptableValueRange<float>(0.09525f, 11.43f)));
            SpeedStalking = config.Bind(SectionMovement, "SpeedStalking", 2.00025f,
                new ConfigDescription(
                    "Suspicious and stalking speed in metres per second before SpeedFactor. Host-only.",
                    new AcceptableValueRange<float>(0.09525f, 15.24f)));
            SpeedEnraged = BindPresetFloat(config, SectionMovement, AnklagerPresetKey.SpeedEnraged, 4.7625f,
                "Hunting speed in metres per second before SpeedFactor. Host-only.", 0.09525f, 28.575f);
            SpeedFactor = config.Bind(SectionMovement, "SpeedFactor", 1.36f,
                new ConfigDescription(
                    "Multiplies every Anklager speed, so it keeps its pace against a sprinting player. Host-only.",
                    new AcceptableValueRange<float>(0.25f, 3f)));
            TeleportEnabled = config.Bind(SectionMovement, "TeleportEnabled", true,
                "The Anklager teleports after those it watches. Host-only.");
            TeleportMinRange = config.Bind(SectionMovement, "TeleportMinRange", 5.715f,
                new ConfigDescription(
                    "Nearest distance in metres from its target at which it reappears. Host-only.",
                    new AcceptableValueRange<float>(0f, 190.5f)));
            TeleportMaxRange = config.Bind(SectionMovement, "TeleportMaxRange", 26.67f,
                new ConfigDescription(
                    "Furthest distance in metres from its target at which it reappears. Host-only.",
                    new AcceptableValueRange<float>(1.2192f, 381f)));
            TeleportCooldownSeconds = BindPresetFloat(config, SectionMovement, AnklagerPresetKey.TeleportCooldownSeconds, 20f,
                "Base seconds between two teleports; an angrier Anklager waits less. Host-only.", 1f, 600f);
        }
    }
}

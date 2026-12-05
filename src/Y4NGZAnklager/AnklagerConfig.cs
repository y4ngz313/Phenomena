using System;
using BepInEx.Configuration;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The Anklager's settings. This file binds the shared keys (enable, preset, spawning and debug); every other
    /// group binds its own keys in its own part of the class. A setting a preset can replace is an
    /// <see cref="AnklagerPresetSetting{T}"/>: read its Value, not its entry.
    /// </summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionGeneral = "General";
        private const string SectionSpawning = "Spawning";
        private const string SectionDebug = "Debug";

        private static readonly Func<float, float> ToFloat = value => value;
        private static readonly Func<float, bool> ToBool = value => value != 0f;

        public ConfigEntry<bool> Enabled { get; private set; }
        public ConfigEntry<AnklagerPreset> Preset { get; private set; }
        public ConfigEntry<bool> ChatMessages { get; private set; }
        public ConfigEntry<float> SpawnWeightMultiplier { get; private set; }
        public ConfigEntry<string> MoonWeightOverrides { get; private set; }
        public ConfigEntry<int> MaxCount { get; private set; }
        public ConfigEntry<float> PowerLevel { get; private set; }
        public ConfigEntry<bool> DebugLogs { get; private set; }

        public AnklagerConfig(ConfigFile config)
        {
            using (ConfigPersistence.BeginBinding(config, Plugin.Log, "Anklager"))
            {
                BindCore(config);
                BindWitness(config);
                BindWatcher(config);
                BindJudgement(config);
                BindPresentation(config);
                BindFavor(config);
            }
        }

        partial void BindWitness(ConfigFile config);
        partial void BindWatcher(ConfigFile config);
        partial void BindJudgement(ConfigFile config);
        partial void BindPresentation(ConfigFile config);
        partial void BindFavor(ConfigFile config);

        private void BindCore(ConfigFile config)
        {
            Enabled = config.Bind(SectionGeneral, "Enabled", true,
                "Enable the Anklager. Host-only: the host's value decides whether it spawns; every install still registers the creature so clients stay in sync.");
            Preset = config.Bind(SectionGeneral, "Preset", AnklagerPreset.Default,
                "Difficulty preset. Merciful, Default, Wrathful and Nightmare replace the entries whose description lists preset values; every other entry always applies. Custom uses every entry as written. Host-only.");
            ChatMessages = config.Bind(SectionGeneral, "ChatMessages", true,
                "The Anklager's lines appear in the chat for everyone. Host-only.");
            SpawnWeightMultiplier = config.Bind(SectionSpawning, "SpawnWeightMultiplier", 1f,
                new ConfigDescription(
                    "Multiplier applied to the Anklager's contextual moon/interior spawn policy. 0 disables natural spawns.",
                    new AcceptableValueRange<float>(0f, 5f)));
            MoonWeightOverrides = config.Bind(
                SectionSpawning,
                "MoonWeightOverrides",
                string.Empty,
                "Optional comma-separated base moon weights, e.g. Experimentation:8,Offense:15 or namespace:moon=12. Use 0 to disable a moon; unlisted moons keep authored defaults.");
            MaxCount = config.Bind(SectionSpawning, "MaxCount", 1,
                new ConfigDescription(
                    "Maximum number of Anklagers at once.",
                    new AcceptableValueRange<int>(1, 4)));
            PowerLevel = config.Bind(SectionSpawning, "PowerLevel", 1f,
                new ConfigDescription(
                    "Indoor enemy power budget cost for each Anklager.",
                    new AcceptableValueRange<float>(0.5f, 20f)));
            DebugLogs = config.Bind(SectionDebug, "DebugLogs", false,
                "Log the Anklager's decisions (targets, stages, reactions, blasts) at Info level. Host-only: the host's value is the one used.");
        }

        // Binds a number a preset can replace under the preset's name; the description ends with what each preset gives it.
        private AnklagerPresetSetting<float> BindPresetFloat(ConfigFile config, string section, AnklagerPresetKey key, float defaultValue, string description, float min, float max)
        {
            ConfigEntry<float> entry = config.Bind(section, key.ToString(), defaultValue,
                new ConfigDescription(
                    description + " " + AnklagerPresets.Describe(key),
                    new AcceptableValueRange<float>(min, max)));
            return new AnklagerPresetSetting<float>(Preset, key, entry, ToFloat);
        }

        // Binds a switch a preset can replace under the preset's name; the description ends with what each preset gives it.
        private AnklagerPresetSetting<bool> BindPresetBool(ConfigFile config, string section, AnklagerPresetKey key, bool defaultValue, string description)
        {
            ConfigEntry<bool> entry = config.Bind(section, key.ToString(), defaultValue,
                description + " " + AnklagerPresets.Describe(key));
            return new AnklagerPresetSetting<bool>(Preset, key, entry, ToBool);
        }
    }
}

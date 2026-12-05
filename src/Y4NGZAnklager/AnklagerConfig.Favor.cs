using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>Config entries for the Anklager's favor, healing and protection.</summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionFavor = "Favor";

        public ConfigEntry<bool> FavorEnabled { get; private set; }
        public AnklagerPresetSetting<float> FavorThreshold { get; private set; }
        public ConfigEntry<float> FavorDeed { get; private set; }
        public ConfigEntry<float> FavorPassivePerMinute { get; private set; }
        public ConfigEntry<bool> HealEnabled { get; private set; }
        public ConfigEntry<int> HealAmount { get; private set; }
        public AnklagerPresetSetting<float> HealCooldownSeconds { get; private set; }
        public AnklagerPresetSetting<float> FavorProtectMultiplier { get; private set; }

        partial void BindFavor(ConfigFile config)
        {
            FavorEnabled = config.Bind(SectionFavor, "FavorEnabled", true,
                "The Anklager comes to like players who protect others. Host-only.");
            FavorThreshold = BindPresetFloat(config, SectionFavor, AnklagerPresetKey.FavorThreshold, 30f,
                "Favor at which it likes a player; it cherishes at twice this. Host-only.", 1f, 1000f);
            FavorDeed = config.Bind(SectionFavor, "FavorDeed", 12f,
                new ConfigDescription(
                    "Favor for killing a monster that was attacking someone or for stopping a wrongdoer; any other monster kill earns a third. Host-only.",
                    new AcceptableValueRange<float>(0f, 500f)));
            FavorPassivePerMinute = config.Bind(SectionFavor, "FavorPassivePerMinute", 2f,
                new ConfigDescription(
                    "Favor a well-behaved player gains each minute in its sight. Host-only.",
                    new AcceptableValueRange<float>(0f, 60f)));
            HealEnabled = config.Bind(SectionFavor, "HealEnabled", true,
                "It heals players it likes now and then. Host-only.");
            HealAmount = config.Bind(SectionFavor, "HealAmount", 20,
                new ConfigDescription(
                    "Health one healing restores. Host-only.",
                    new AcceptableValueRange<int>(1, 100)));
            HealCooldownSeconds = BindPresetFloat(config, SectionFavor, AnklagerPresetKey.HealCooldownSeconds, 30f,
                "Seconds before it heals the same player again; shorter for a cherished player. Host-only.", 3f, 600f);
            FavorProtectMultiplier = BindPresetFloat(config, SectionFavor, AnklagerPresetKey.FavorProtectMultiplier, 1.75f,
                "Guilt multiplier for harming a liked player; higher again for a cherished one. Host-only.", 1f, 10f);
        }
    }
}

using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>Config entries for the Anklager's blasts and Final Judgement.</summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionJudgement = "Judgement";

        public ConfigEntry<bool> OneHitKill { get; private set; }
        public AnklagerPresetSetting<float> BlastDamage { get; private set; }
        public ConfigEntry<float> BlastRange { get; private set; }
        public ConfigEntry<float> BlastCooldownSeconds { get; private set; }
        public ConfigEntry<float> EnragedDamageMultiplier { get; private set; }
        public AnklagerPresetSetting<float> JudgementDamageMultiplier { get; private set; }
        public AnklagerPresetSetting<float> JudgementChargeSeconds { get; private set; }
        public AnklagerPresetSetting<float> JudgementEscapeSeconds { get; private set; }
        public ConfigEntry<bool> RemoveUnkillableEnemies { get; private set; }

        partial void BindJudgement(ConfigFile config)
        {
            OneHitKill = config.Bind(SectionJudgement, "OneHitKill", true,
                "A blast kills whoever it hits, whatever their health. Host-only.");
            BlastDamage = BindPresetFloat(config, SectionJudgement, AnklagerPresetKey.BlastDamage, 80f,
                "Blast damage when OneHitKill is off, before the multipliers. Host-only.", 0f, 10000f);
            BlastRange = config.Bind(SectionJudgement, "BlastRange", 30.48f,
                new ConfigDescription(
                    "Reach of the blast in metres. Host-only.",
                    new AcceptableValueRange<float>(1.2192f, 381f)));
            BlastCooldownSeconds = config.Bind(SectionJudgement, "BlastCooldownSeconds", 14f,
                new ConfigDescription(
                    "Seconds between two blasts. Host-only.",
                    new AcceptableValueRange<float>(1f, 600f)));
            EnragedDamageMultiplier = config.Bind(SectionJudgement, "EnragedDamageMultiplier", 1.35f,
                new ConfigDescription(
                    "Damage multiplier of the quick blast. Host-only.",
                    new AcceptableValueRange<float>(0f, 10f)));
            JudgementDamageMultiplier = BindPresetFloat(config, SectionJudgement, AnklagerPresetKey.JudgementDamageMultiplier, 2f,
                "Damage multiplier of the Final Judgement blast. Host-only.", 0f, 10f);
            JudgementChargeSeconds = BindPresetFloat(config, SectionJudgement, AnklagerPresetKey.JudgementChargeSeconds, 2.6f,
                "Seconds the Final Judgement charges. Host-only.", 0.5f, 15f);
            JudgementEscapeSeconds = BindPresetFloat(config, SectionJudgement, AnklagerPresetKey.JudgementEscapeSeconds, 1.2f,
                "Seconds between the end of the charge and the blast, the last chance to reach cover. Host-only.", 0f, 10f);
            RemoveUnkillableEnemies = config.Bind(SectionJudgement, "RemoveUnkillableEnemies", true,
                "A judged monster that cannot die is removed from the round instead. Host-only.");
        }
    }
}

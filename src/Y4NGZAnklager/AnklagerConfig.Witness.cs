using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>Config entries for the witness stream, the ledger and provocation.</summary>
    internal sealed partial class AnklagerConfig
    {
        private const string SectionGuilt = "Guilt";
        private const string SectionWitness = "Witness";
        // The two provocation keys are shown with the judgement they call.
        private const string SectionProvocation = "Judgement";

        public ConfigEntry<float> ScoreInjury { get; private set; }
        public ConfigEntry<float> ScoreSeriousInjury { get; private set; }
        public AnklagerPresetSetting<float> ScoreMurder { get; private set; }
        public ConfigEntry<float> ThresholdSuspicious { get; private set; }
        public AnklagerPresetSetting<float> ThresholdAngry { get; private set; }
        public AnklagerPresetSetting<float> ThresholdFurious { get; private set; }
        public AnklagerPresetSetting<float> ThresholdJudgement { get; private set; }
        public AnklagerPresetSetting<float> AngerDecayPerMinute { get; private set; }
        public AnklagerPresetSetting<float> MurderMemorySeconds { get; private set; }
        public ConfigEntry<bool> ForgiveOnDeath { get; private set; }
        public ConfigEntry<float> AngerAfterDeath { get; private set; }
        public AnklagerPresetSetting<float> MonsterGuiltMultiplier { get; private set; }
        public ConfigEntry<bool> ProtectCrew { get; private set; }
        public ConfigEntry<string> HarmlessCreatures { get; private set; }
        public ConfigEntry<bool> JudgeMonsters { get; private set; }
        public AnklagerPresetSetting<float> WitnessDistance { get; private set; }
        public AnklagerPresetSetting<bool> SupernaturalDetection { get; private set; }
        public AnklagerPresetSetting<float> SupernaturalRadius { get; private set; }
        public ConfigEntry<bool> JudgementOnProvoke { get; private set; }
        public AnklagerPresetSetting<float> ProvokeHitPoints { get; private set; }

        partial void BindWitness(ConfigFile config)
        {
            ScoreInjury = config.Bind(SectionGuilt, "ScoreInjury", 6f,
                new ConfigDescription(
                    "Guilt for injuring an innocent. Host-only.",
                    new AcceptableValueRange<float>(0f, 1000f)));
            ScoreSeriousInjury = config.Bind(SectionGuilt, "ScoreSeriousInjury", 22f,
                new ConfigDescription(
                    "Guilt for a serious injury: harm within 0.6 s of at least 40 % of the victim's full health (40 of a player's 100, never under 35) or of a creature's hit points. Host-only.",
                    new AcceptableValueRange<float>(0f, 1000f)));
            ScoreMurder = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.ScoreMurder, 35f,
                "Guilt for killing an innocent. Host-only.", 0f, 1000f);
            ThresholdSuspicious = config.Bind(SectionGuilt, "ThresholdSuspicious", 5f,
                new ConfigDescription(
                    "Guilt at which the Anklager turns suspicious of someone. Host-only.",
                    new AcceptableValueRange<float>(0f, 10000f)));
            ThresholdAngry = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.ThresholdAngry, 30f,
                "Guilt at which it turns angry and stalks. Host-only.", 0f, 10000f);
            ThresholdFurious = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.ThresholdFurious, 75f,
                "Guilt at which it turns furious and hunts. Host-only.", 0f, 10000f);
            ThresholdJudgement = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.ThresholdJudgement, 140f,
                "Guilt at which it passes Final Judgement. Host-only.", 0f, 10000f);
            AngerDecayPerMinute = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.AngerDecayPerMinute, 4f,
                "Guilt from injuries and from hitting the Anklager that fades each minute. Host-only.", 0f, 1000f);
            MurderMemorySeconds = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.MurderMemorySeconds, 600f,
                "Seconds the guilt for a kill stays in full before it fades at half of AngerDecayPerMinute. Host-only.", 0f, 86400f);
            ForgiveOnDeath = config.Bind(SectionGuilt, "ForgiveOnDeath", true,
                "Any death forgives the dead; off, only death by the Anklager forgives. Host-only.");
            AngerAfterDeath = config.Bind(SectionGuilt, "AngerAfterDeath", 0f,
                new ConfigDescription(
                    "Share of the guilt for kills that survives the guilty one's death. Host-only.",
                    new AcceptableValueRange<float>(0f, 1f)));
            MonsterGuiltMultiplier = BindPresetFloat(config, SectionGuilt, AnklagerPresetKey.MonsterGuiltMultiplier, 2.5f,
                "Guilt multiplier when the offender is a monster. Host-only.", 0f, 10f);

            ProtectCrew = config.Bind(SectionWitness, "ProtectCrew", true,
                "Crewmates count as innocents the Anklager protects. Host-only.");
            HarmlessCreatures = config.Bind(SectionWitness, "HarmlessCreatures", "Manticoil,Docile Locust Bees,Tulip Snake,Hoarding bug",
                "Comma-separated enemy names that count as innocents until they attack first; names are the game's enemy type names and case does not matter. Host-only.");
            JudgeMonsters = config.Bind(SectionWitness, "JudgeMonsters", true,
                "Monsters are judged like the crew. Host-only.");
            WitnessDistance = BindPresetFloat(config, SectionWitness, AnklagerPresetKey.WitnessDistance, 41.91f,
                "Furthest distance in metres at which the Anklager witnesses a crime. Host-only.", 1.2192f, 381f);
            SupernaturalDetection = BindPresetBool(config, SectionWitness, AnklagerPresetKey.SupernaturalDetection, false,
                "The Anklager senses crimes it cannot see within SupernaturalRadius, at reduced weight. Host-only.");
            SupernaturalRadius = BindPresetFloat(config, SectionWitness, AnklagerPresetKey.SupernaturalRadius, 34.29f,
                "Radius in metres of SupernaturalDetection. Host-only.", 0f, 381f);

            JudgementOnProvoke = config.Bind(SectionProvocation, "JudgementOnProvoke", true,
                "Hitting the Anklager enough calls Final Judgement on the attacker. Host-only.");
            ProvokeHitPoints = BindPresetFloat(config, SectionProvocation, AnklagerPresetKey.ProvokeHitPoints, 6f,
                "Hit points on the Anklager that call Final Judgement on the attacker; a shovel hit is 1. Host-only.", 0.25f, 24f);
        }
    }
}

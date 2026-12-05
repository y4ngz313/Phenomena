using BepInEx.Configuration;
using BepInEx.Logging;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    internal sealed class BoiledOneConfig
    {
        private const string SectionGeneral = "General";
        private const string SectionSpawning = "Spawning";
        private const string SectionMovement = "Movement";
        private const string SectionCombat = "Combat";
        private const string SectionAbilities = "Abilities";
        private const string SectionPresentation = "Presentation";

        // Sentinel no stored config text can equal, used to detect and remove retired keys cleanly.
        private const string AbsentSentinel = "\x01y4ngz-boiled-one-absent\x01";

        // Pre-existing Anomalies 2.0.0 and B2 keys replaced by the 4-stage escalation arc & short dwell.
        private static readonly ConfigDefinition[] RetiredEntries =
        {
            new ConfigDefinition(SectionAbilities, "DoorIntervalMinSeconds"),
            new ConfigDefinition(SectionAbilities, "DoorIntervalMaxSeconds"),
            new ConfigDefinition(SectionMovement, "TeleportIntervalMinSeconds"),
            new ConfigDefinition(SectionMovement, "TeleportIntervalMaxSeconds"),
            new ConfigDefinition(SectionAbilities, "ExhaustionEnabled"),
            new ConfigDefinition(SectionAbilities, "ExhaustionMovingGain"),
            new ConfigDefinition(SectionAbilities, "ExhaustionWhisperGain"),
            new ConfigDefinition(SectionAbilities, "ExhaustionScareFlashGain"),
            new ConfigDefinition(SectionAbilities, "WhisperCooldownMinSeconds"),
            new ConfigDefinition(SectionAbilities, "WhisperCooldownMaxSeconds"),
            new ConfigDefinition(SectionAbilities, "ScareFlashCooldownMinSeconds"),
            new ConfigDefinition(SectionAbilities, "ScareFlashCooldownMaxSeconds"),
        };

        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<float> SpawnWeightMultiplier { get; }
        public ConfigEntry<string> MoonWeightOverrides { get; }
        public ConfigEntry<int> MaxCount { get; }
        public ConfigEntry<float> PowerLevel { get; }
        public ConfigEntry<bool> KillEnabled { get; }
        public ConfigEntry<bool> CountdownEnabled { get; }
        public ConfigEntry<float> CountdownSeconds { get; }
        public ConfigEntry<float> RestSeconds { get; }
        public ConfigEntry<float> StageIntervalSeconds { get; }
        public ConfigEntry<float> ApparitionDwellSeconds { get; }
        public ConfigEntry<float> TeammateExhaustionMultiplier { get; }
        public ConfigEntry<bool> DoorsEnabled { get; }
        public ConfigEntry<float> DoorHoldSeconds { get; }
        public ConfigEntry<bool> HornAndDim { get; }
        public ConfigEntry<bool> WhisperEnabled { get; }
        public ConfigEntry<bool> ScareFlashEnabled { get; }
        public ConfigEntry<float> ScareFlashRoomWaitSeconds { get; }
        public ConfigEntry<bool> ColourLoss { get; }
        public ConfigEntry<bool> FearEnabled { get; }

        public BoiledOneConfig(ConfigFile config)
        {
            using (ConfigPersistence.BeginBinding(config, Plugin.Log, "Boiled One"))
            {
                RetireReplacedEntries(config, Plugin.Log);

                Enabled = config.Bind(SectionGeneral, "Enabled", true,
                    "Enable the Boiled One encounter. Host-only: the host's value decides whether it spawns; every install still registers the creature so clients stay in sync.");
                SpawnWeightMultiplier = config.Bind(SectionSpawning, "SpawnWeightMultiplier", 1f,
                    new ConfigDescription(
                        "Multiplier applied to the Boiled One's contextual moon/interior spawn policy. 0 disables natural spawns.",
                        new AcceptableValueRange<float>(0f, 5f)));
                MoonWeightOverrides = config.Bind(
                    SectionSpawning,
                    "MoonWeightOverrides",
                    string.Empty,
                    "Optional comma-separated base moon weights, e.g. Experimentation:8,Offense:15 or namespace:moon=12. Use 0 to disable a moon; unlisted moons keep authored defaults.");
                MaxCount = config.Bind(SectionSpawning, "MaxCount", 1,
                    new ConfigDescription(
                        "Maximum number of Boiled Ones at once.",
                        new AcceptableValueRange<int>(1, 4)));
                PowerLevel = config.Bind(SectionSpawning, "PowerLevel", 2f,
                    new ConfigDescription(
                        "Indoor enemy power budget cost for each Boiled One.",
                        new AcceptableValueRange<float>(0.5f, 20f)));
                KillEnabled = config.Bind(SectionCombat, "KillEnabled", true,
                    "Let the Boiled One kill its target on Stage 4 execution or when the target walks into it while manifested. Off: it haunts and cycles cleanly without killing. Host-only.");
                CountdownEnabled = config.Bind(SectionAbilities, "CountdownEnabled", true,
                    "Run the countdown that makes the Boiled One let go of its target. Off: it keeps its target until that player dies or leaves. Host-only.");
                CountdownSeconds = config.Bind(SectionAbilities, "CountdownSeconds", BoiledOneHauntTuning.CountdownDefaultSeconds,
                    new ConfigDescription(
                        "Seconds the target must outlast before the Boiled One lets go. The countdown pauses while the target is inside the ship. Host-only.",
                        new AcceptableValueRange<float>(BoiledOneHauntTuning.CountdownMinSeconds, BoiledOneHauntTuning.CountdownMaxSeconds)));
                RestSeconds = config.Bind(SectionAbilities, "RestSeconds", BoiledOneHauntTuning.RestDefaultSeconds,
                    new ConfigDescription(
                        "Seconds the Boiled One rests after letting go before it picks a new target. Host-only.",
                        new AcceptableValueRange<float>(BoiledOneHauntTuning.RestMinSeconds, BoiledOneHauntTuning.RestMaxSeconds)));
                StageIntervalSeconds = config.Bind(SectionAbilities, "StageIntervalSeconds", BoiledOneExhaustionTuning.StageIntervalDefaultSeconds,
                    new ConfigDescription(
                        "Host-only: base pacing interval in seconds between the 4 escalation stages (Stage 1 Omen at 0.8x, Stage 2 Voice + Sighting at +1.0x, Stage 3 Room Lockdown Nightmare at +1.0x, Stage 4 Execution grace beat at +0.9x). Freezes inside the ship.",
                        new AcceptableValueRange<float>(BoiledOneExhaustionTuning.StageIntervalMinSeconds, BoiledOneExhaustionTuning.StageIntervalMaxSeconds)));
                ApparitionDwellSeconds = config.Bind(SectionAbilities, "ApparitionDwellSeconds", BoiledOneHauntTuning.ApparitionDwellDefaultSeconds,
                    new ConfigDescription(
                        "Host-only: seconds the Boiled One remains physically manifested during a Stage 2 sighting or Stage 3 room-lockdown reveal before vanishing behind the exit glitch-blink (Stage 2 shortens to 1.8 s once directly looked at). Decoupled from DoorHoldSeconds.",
                        new AcceptableValueRange<float>(BoiledOneHauntTuning.ApparitionDwellMinSeconds, BoiledOneHauntTuning.ApparitionDwellMaxSeconds)));
                TeammateExhaustionMultiplier = config.Bind(SectionAbilities, "TeammateExhaustionMultiplier", 0.5f,
                    new ConfigDescription(
                        "Host-only: while another living player is within 17 metres of the haunted player, stage escalation pace is multiplied by this. 1 turns the rule off; 0 pauses stage progression near a teammate.",
                        new AcceptableValueRange<float>(0f, 1f)));
                DoorsEnabled = config.Bind(SectionAbilities, "DoorsEnabled", true,
                    "Lock all lockable doors of the haunted player's room during a Stage 3 nightmare flash. Host-only.");
                DoorHoldSeconds = config.Bind(SectionAbilities, "DoorHoldSeconds", 12f,
                    new ConfigDescription(
                        "How long locked room doors stay shut after a Stage 3 nightmare flash, in seconds. The Boiled One vanishes after ApparitionDwellSeconds while the doors finish locking. Host-only.",
                        new AcceptableValueRange<float>(1f, 120f)));
                HornAndDim = config.Bind(SectionAbilities, "HornAndDimEnabled", true,
                    "Host-only: play the apocalyptic trumpet horn (and brief screen dim outside nightmare flashes) on escalation stage beats.");
                WhisperEnabled = config.Bind(SectionAbilities, "WhisperEnabled", true,
                    "Host-only: let the Boiled One play capped voice lines (at most 2 per haunt: Stage 2 and Stage 3) with smear and slow.");
                ScareFlashEnabled = config.Bind(SectionAbilities, "ScareFlashEnabled", true,
                    "Host-only: let Stage 3 trigger the live 3D nightmare vision (preferring lockable rooms and locking their doors when DoorsEnabled is on).");
                ScareFlashRoomWaitSeconds = config.Bind(SectionAbilities, "ScareFlashRoomWaitSeconds",
                    BoiledOneExhaustionTuning.ScareFlashRoomWaitDefaultSeconds,
                    new ConfigDescription(
                        "Host-only: seconds after Stage 3 is ready that the Boiled One waits for the haunted player to enter a lockable room before falling back to a non-room nightmare flash (such as outside or in doorless caves). 0 disables waiting.",
                        new AcceptableValueRange<float>(
                            BoiledOneExhaustionTuning.ScareFlashRoomWaitMinSeconds,
                            BoiledOneExhaustionTuning.ScareFlashRoomWaitMaxSeconds)));

                ColourLoss = config.Bind(SectionPresentation, "ColourLossEnabled", true,
                    "Local: the world drains toward dark grey while crimson stays vivid when the Boiled One is manifested nearby or executing.");
                FearEnabled = config.Bind(SectionPresentation, "FearEnabled", true,
                    "Local: when the Boiled One scares you or you approach too closely, your character gets frightened too, which can bring on the game's heartbeat, screen filter and tense music. Off: it leaves your fear alone.");
            }
        }

        // Fills the struct the escalation model reads each frame; nothing is allocated.
        public BoiledOneExhaustionSettings ReadExhaustionSettings()
        {
            BoiledOneExhaustionSettings settings;
            settings.KillEnabled = KillEnabled.Value;
            settings.HornAndDim = HornAndDim.Value;
            settings.Whisper = WhisperEnabled.Value;
            settings.ScareFlash = ScareFlashEnabled.Value;
            settings.PreferLockableRoom = DoorsEnabled.Value;
            settings.StageIntervalSeconds = StageIntervalSeconds.Value;
            settings.ScareFlashRoomWaitSeconds = ScareFlashRoomWaitSeconds.Value;
            return settings;
        }

        // Removes retired Anomalies 2.0.0 and B2 keys so BepInEx does not keep them as orphaned
        // entries forever. Runs inside the binding scope before Save().
        private static void RetireReplacedEntries(ConfigFile config, ManualLogSource log)
        {
            for (int i = 0; i < RetiredEntries.Length; i++)
            {
                ConfigDefinition definition = RetiredEntries[i];
                string stored = config.Bind(definition, AbsentSentinel).Value;
                config.Remove(definition);
                if (stored == AbsentSentinel)
                    continue;

                log?.LogInfo(
                    $"[Boiled One] Removed retired setting {definition.Section}.{definition.Key} = {stored}. " +
                    "Replaced by the 4-stage escalation arc and short apparition dwell.");
            }
        }
    }
}

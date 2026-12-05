using System;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    internal sealed class LocustConfig
    {
        private const string SectionGeneral = "General";
        private const string SectionSpawning = "Spawning";
        private const string SectionBroadcast = "Broadcast";
        private const string SectionHunt = "Hunt";
        private const string SectionShipDoor = "ShipDoor";

        private static readonly ConfigDefinition LegacySwitchOffSeconds =
            new ConfigDefinition(SectionBroadcast, "SwitchOffSeconds");
        private const string LegacySwitchOffSecondsDefault = "60,40,25,15";

        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<float> SpawnWeightMultiplier { get; }
        public ConfigEntry<string> MoonWeightOverrides { get; }
        public ConfigEntry<int> MaxCount { get; }
        public ConfigEntry<float> PowerLevel { get; }
        public ConfigEntry<int> FacilityTvCount { get; }
        public ConfigEntry<float> EmergeSeconds { get; }
        public ConfigEntry<float> WatchedMultiplier { get; }
        public ConfigEntry<float> ReactivationMinSeconds { get; }
        public ConfigEntry<float> ReactivationMaxSeconds { get; }
        public ConfigEntry<float> OffChargeDecayPerSecond { get; }
        public ConfigEntry<float> TvAudioMaxDistance { get; }
        public ConfigEntry<float> MinPlayerDistance { get; }
        public ConfigEntry<float> MinEntranceDistance { get; }
        public ConfigEntry<float> ClearRadius { get; }
        internal ConfigEntry<float> RoamSpeed { get; }
        internal ConfigEntry<float> ChaseSpeed { get; }
        internal ConfigEntry<float> CrouchSpeed { get; }
        internal ConfigEntry<float> LoseTargetSeconds { get; }
        internal ConfigEntry<float> SpeechIntervalMin { get; }
        internal ConfigEntry<float> SpeechIntervalMax { get; }
        internal ConfigEntry<bool> ShipDoorEnabled { get; }
        internal ConfigEntry<float> NobodyNearTvSeconds { get; }
        internal ConfigEntry<float> NobodyInsideSeconds { get; }
        internal ConfigEntry<float> AllTvsOffShipProbeSeconds { get; }
        internal ConfigEntry<float> ShipFlashingEmergeSeconds { get; }
        internal ConfigEntry<float> ShipOffClearSeconds { get; }
        internal ConfigEntry<float> ShipProbeCooldownSeconds { get; }

        public LocustConfig(ConfigFile config)
        {
            using (ConfigPersistence.BeginBinding(config, Plugin.Log, "The Locust"))
            {
                RetireLegacyBroadcastEntries(config, Plugin.Log);

                Enabled = config.Bind(SectionGeneral, "Enabled", true,
                    "Enable The Locust encounter. Host-only: the host's value decides whether it spawns; every install still registers the creature so clients stay in sync.");
                SpawnWeightMultiplier = config.Bind(SectionSpawning, "SpawnWeightMultiplier", 1f,
                    new ConfigDescription(
                        "Multiplier applied to The Locust's contextual moon/interior spawn policy. 0 disables natural spawns.",
                        new AcceptableValueRange<float>(0f, 5f)));
                MoonWeightOverrides = config.Bind(
                    SectionSpawning,
                    "MoonWeightOverrides",
                    string.Empty,
                    "Optional comma-separated base moon weights, e.g. Experimentation:8,Offense:15 or namespace:moon=12. Use 0 to disable a moon; unlisted moons keep authored defaults.");
                MaxCount = config.Bind(SectionSpawning, "MaxCount", 1,
                    new ConfigDescription(
                        "Maximum number of living instances of The Locust at once.",
                        new AcceptableValueRange<int>(1, 4)));
                PowerLevel = config.Bind(SectionSpawning, "PowerLevel", 3f,
                    new ConfigDescription(
                        "Indoor enemy power budget cost for each instance of The Locust.",
                        new AcceptableValueRange<float>(0.5f, 20f)));

                FacilityTvCount = config.Bind(SectionBroadcast, "FacilityTvCount", 3,
                    new ConfigDescription(
                        "Number of facility TVs placed in distinct interior rooms per instance of The Locust. One starts on and the rest start off. Host-only.",
                        new AcceptableValueRange<int>(1, 6)));
                EmergeSeconds = config.Bind(SectionBroadcast, "EmergeSeconds", 120f,
                    new ConfigDescription(
                        "Seconds one active TV broadcasts before The Locust is ready to come out, while nobody watches. Additional active TVs fill charge faster. Host-only.",
                        new AcceptableValueRange<float>(10f, 1800f)));
                WatchedMultiplier = config.Bind(SectionBroadcast, "WatchedMultiplier", 3f,
                    new ConfigDescription(
                        "How many times faster the charge fills while at least one living player watches an active screen. Host-only.",
                        new AcceptableValueRange<float>(1f, 10f)));
                ReactivationMinSeconds = config.Bind(SectionBroadcast, "ReactivationMinSeconds", 35f,
                    new ConfigDescription(
                        "Shortest cooldown in seconds before The Locust wakes a switched-off facility TV back on. Host-only.",
                        new AcceptableValueRange<float>(5f, 600f)));
                ReactivationMaxSeconds = config.Bind(SectionBroadcast, "ReactivationMaxSeconds", 65f,
                    new ConfigDescription(
                        "Longest cooldown in seconds before The Locust wakes a switched-off facility TV back on; a value below the minimum is swapped with it. Host-only.",
                        new AcceptableValueRange<float>(5f, 600f)));
                OffChargeDecayPerSecond = config.Bind(SectionBroadcast, "OffChargeDecayPerSecond", 0.004f,
                    new ConfigDescription(
                        "Emergence charge lost per second (0 to 1 scale) while every facility TV is switched off. 0 pauses charge without decaying. Host-only.",
                        new AcceptableValueRange<float>(0f, 0.25f)));
                TvAudioMaxDistance = config.Bind(SectionBroadcast, "TvAudioMaxDistance", 36f,
                    new ConfigDescription(
                        "Maximum distance in metres at which an active facility TV can be heard across rooms and corridors.",
                        new AcceptableValueRange<float>(10f, 80f)));
                MinPlayerDistance = config.Bind(SectionBroadcast, "MinPlayerDistance", 15f,
                    new ConfigDescription(
                        "Metres each TV appears away from every living player. Lowered step by step to 8 when no room qualifies. Host-only.",
                        new AcceptableValueRange<float>(0f, 100f)));
                MinEntranceDistance = config.Bind(SectionBroadcast, "MinEntranceDistance", 40f,
                    new ConfigDescription(
                        "Metres of walking path between the main entrance and each TV. Lowered step by step to 24 when no room qualifies. Host-only.",
                        new AcceptableValueRange<float>(24f, 200f)));
                ClearRadius = config.Bind(SectionBroadcast, "ClearRadius", 1.5f,
                    new ConfigDescription(
                        "Metres of clear floor each TV needs all round it. Lowered step by step to 1.0 when no room qualifies; a value at or below 1.0 is used as it is. Host-only.",
                        new AcceptableValueRange<float>(0.5f, 5f)));

                RoamSpeed = config.Bind(SectionHunt, "RoamSpeed", 2.1f,
                    new ConfigDescription(
                        "Speed in metres per second while The Locust searches for a player. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(0.5f, 10f)));
                ChaseSpeed = config.Bind(SectionHunt, "ChaseSpeed", 10.35f,
                    new ConfigDescription(
                        "Speed in metres per second while The Locust chases a player; the default matches a player's full sprint. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(1f, 20f)));
                CrouchSpeed = config.Bind(SectionHunt, "CrouchSpeed", 1.5f,
                    new ConfigDescription(
                        "Speed in metres per second while The Locust is crouched under a doorway or low ceiling. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(0.3f, 5f)));
                LoseTargetSeconds = config.Bind(SectionHunt, "LoseTargetSeconds", 6f,
                    new ConfigDescription(
                        "Seconds a player can stay out of The Locust's sight before it gives up the chase. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(0.5f, 60f)));
                SpeechIntervalMin = config.Bind(SectionHunt, "SpeechIntervalMin", 25f,
                    new ConfigDescription(
                        "Shortest gap in seconds between The Locust's speech lines. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(5f, 600f)));
                SpeechIntervalMax = config.Bind(SectionHunt, "SpeechIntervalMax", 45f,
                    new ConfigDescription(
                        "Longest gap in seconds between The Locust's speech lines; a value below the minimum is swapped with it. Host-only: the host's value applies to everyone.",
                        new AcceptableValueRange<float>(5f, 600f)));

                ShipDoorEnabled = config.Bind(SectionShipDoor, "Enabled", true,
                    "Let The Locust probe and leave through the ship's monitors when facility TVs are ignored, everyone is out of the facility, or all facility TVs are kept off while someone is in the ship. Off: it always climbs out of a facility TV. Skipped while GeneralImprovements is installed. Host-only.");
                NobodyNearTvSeconds = config.Bind(SectionShipDoor, "NobodyNearTvSeconds", 90f,
                    new ConfigDescription(
                        "Seconds without a living player near any facility TV (in front of a screen, looking toward it within 20 m with a clear line of sight) before The Locust begins flashing the ship's monitors. 0 turns this rule off. Host-only.",
                        new AcceptableValueRange<float>(0f, 3600f)));
                NobodyInsideSeconds = config.Bind(SectionShipDoor, "NobodyInsideSeconds", 60f,
                    new ConfigDescription(
                        "Seconds every living player has been outside the facility (in the ship or out on the moon) before The Locust begins flashing the ship's monitors. 0 turns this rule off. Host-only.",
                        new AcceptableValueRange<float>(0f, 3600f)));
                AllTvsOffShipProbeSeconds = config.Bind(SectionShipDoor, "AllTvsOffShipProbeSeconds", 25f,
                    new ConfigDescription(
                        "Seconds all facility TVs can remain switched off while at least one living player is inside the ship before The Locust begins flashing the ship's monitors. 0 turns this rule off. Host-only.",
                        new AcceptableValueRange<float>(0f, 3600f)));
                ShipFlashingEmergeSeconds = config.Bind(SectionShipDoor, "ShipFlashingEmergeSeconds", 18f,
                    new ConfigDescription(
                        "Seconds the ship's monitor can remain powered on while flashing before The Locust takes over the monitors and crawls out. Builds slightly faster while a player is inside the ship. Host-only.",
                        new AcceptableValueRange<float>(3f, 300f)));
                ShipOffClearSeconds = config.Bind(SectionShipDoor, "ShipOffClearSeconds", 5f,
                    new ConfigDescription(
                        "Seconds the ship's monitor must remain powered off while flashing to stop buildup and clear the warning. Host-only.",
                        new AcceptableValueRange<float>(1f, 60f)));
                ShipProbeCooldownSeconds = config.Bind(SectionShipDoor, "ShipProbeCooldownSeconds", 45f,
                    new ConfigDescription(
                        "Cooldown in seconds after clearing ship monitor flashing before The Locust can probe the ship again. Host-only.",
                        new AcceptableValueRange<float>(0f, 600f)));
            }
        }

        // BepInEx writes an unbound key back as an orphan forever, so the retired Anomalies 2.0.0
        // Broadcast.SwitchOffSeconds key is bound once to pull it out of OrphanedEntries and removed
        // before the batched save. A customized value is named once in a warning.
        private static void RetireLegacyBroadcastEntries(ConfigFile config, ManualLogSource log)
        {
            if (!File.Exists(config.ConfigFilePath))
                return;

            ConfigEntry<string> retired = config.Bind(LegacySwitchOffSeconds, LegacySwitchOffSecondsDefault);
            string stored = retired.Value ?? string.Empty;
            config.Remove(LegacySwitchOffSeconds);
            if (!string.Equals(stored.Trim(), LegacySwitchOffSecondsDefault, StringComparison.OrdinalIgnoreCase))
            {
                log?.LogWarning(
                    $"[The Locust] Removed retired setting Broadcast.SwitchOffSeconds = {stored}. " +
                    "Facility TV switch-offs are now unlimited and governed by Broadcast.ReactivationMinSeconds / ReactivationMaxSeconds.");
            }
        }
    }
}

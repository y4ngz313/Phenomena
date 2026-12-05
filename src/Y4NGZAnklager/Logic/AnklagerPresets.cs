using System;
using System.Globalization;

namespace Y4NGZAnklager
{
    /// <summary>The difficulty presets. Custom replaces nothing.</summary>
    internal enum AnklagerPreset
    {
        Merciful,
        Default,
        Wrathful,
        Nightmare,
        Custom,
    }

    /// <summary>The settings a preset can replace.</summary>
    internal enum AnklagerPresetKey
    {
        ScoreMurder,
        ThresholdAngry,
        ThresholdFurious,
        ThresholdJudgement,
        AngerDecayPerMinute,
        MurderMemorySeconds,
        MonsterGuiltMultiplier,
        WitnessDistance,
        SupernaturalDetection,
        SupernaturalRadius,
        SpeedEnraged,
        TeleportCooldownSeconds,
        BlastDamage,
        JudgementDamageMultiplier,
        JudgementChargeSeconds,
        JudgementEscapeSeconds,
        ProvokeHitPoints,
        GuiltIntensity,
        FavorThreshold,
        HealCooldownSeconds,
        FavorProtectMultiplier,
    }

    /// <summary>
    /// The value each preset gives each setting, in metres, metres per second, seconds and hit points. A preset that
    /// leaves a setting to its config entry has no value for it.
    /// </summary>
    internal static class AnklagerPresets
    {
        internal const int KeyCount = 21;

        // The Merciful, Default, Wrathful and Nightmare columns of the table.
        private const int PresetColumns = 4;

        // A preset that leaves the entry alone.
        private const float Left = float.NaN;

        private static readonly string[] PresetNames = { "Merciful", "Default", "Wrathful", "Nightmare" };

        // One row per AnklagerPresetKey in declaration order; the columns follow PresetNames. SupernaturalDetection is 1 for on, 0 for off.
        private static readonly float[,] Table =
        {
            { 25f, 35f, 45f, 60f },                         // ScoreMurder
            { 45f, 30f, 25f, 15f },                         // ThresholdAngry
            { 110f, 75f, 60f, 40f },                        // ThresholdFurious
            { 220f, 140f, 110f, 55f },                      // ThresholdJudgement
            { 10f, 4f, 2f, 1f },                            // AngerDecayPerMinute
            { 240f, 600f, 1200f, 3600f },                   // MurderMemorySeconds
            { 1.5f, 2.5f, 3.5f, 5f },                       // MonsterGuiltMultiplier
            { Left, 41.91f, Left, 57.15f },                 // WitnessDistance
            { 0f, 0f, Left, 1f },                           // SupernaturalDetection
            { Left, 34.29f, Left, 57.15f },                 // SupernaturalRadius
            { 3.81f, 4.7625f, 5.715f, 6.858f },             // SpeedEnraged
            { 30f, 20f, 14f, 8f },                          // TeleportCooldownSeconds
            { 45f, 80f, 110f, 150f },                       // BlastDamage
            { 1.5f, 2f, 2.5f, 3f },                         // JudgementDamageMultiplier
            { 3.2f, 2.6f, 2.2f, 1.8f },                     // JudgementChargeSeconds
            { 2.2f, 1.2f, 0.9f, 0.6f },                     // JudgementEscapeSeconds
            { 9.6f, 6f, 4.8f, 3.6f },                       // ProvokeHitPoints
            { 0.7f, 1f, 1.2f, 1.5f },                       // GuiltIntensity
            { 20f, 30f, 45f, 60f },                         // FavorThreshold
            { 20f, 30f, Left, Left },                       // HealCooldownSeconds
            { 1.5f, 1.75f, 2.5f, 3f },                      // FavorProtectMultiplier
        };

        /// <summary>True with the preset's value when <paramref name="preset"/> replaces <paramref name="key"/>; false for Custom and for a key the preset leaves to its entry.</summary>
        internal static bool TryGet(AnklagerPreset preset, AnklagerPresetKey key, out float value)
        {
            int column = (int)preset;
            if (column < 0 || column >= PresetColumns)
            {
                value = float.NaN;
                return false;
            }

            value = Table[(int)key, column];
            return !float.IsNaN(value);
        }

        /// <summary>The sentence a config description ends with: the four presets' values for the key and when the entry itself is used.</summary>
        internal static string Describe(AnklagerPresetKey key)
        {
            string listed = string.Empty;
            string[] left = new string[PresetColumns];
            int leftCount = 0;
            for (int column = 0; column < PresetColumns; column++)
            {
                float value = Table[(int)key, column];
                if (float.IsNaN(value))
                {
                    left[leftCount++] = PresetNames[column];
                    continue;
                }

                listed += (listed.Length == 0 ? string.Empty : ", ") + PresetNames[column] + " " + Format(key, value);
            }

            if (leftCount == 0)
                return "Presets: " + listed + "; this entry is used only when Preset is Custom.";

            return "Presets: " + listed + "; this entry is used when Preset is " + string.Join(", ", left, 0, leftCount) + " or Custom.";
        }

        private static string Format(AnklagerPresetKey key, float value)
        {
            if (key == AnklagerPresetKey.SupernaturalDetection)
                return value != 0f ? "on" : "off";

            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}

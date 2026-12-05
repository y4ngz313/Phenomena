using System;
using BepInEx.Configuration;

namespace Y4NGZAnklager
{
    /// <summary>A host setting a preset can replace. <see cref="Value"/> is the chosen preset's value when that preset names the key, else the entry's own value.</summary>
    internal sealed class AnklagerPresetSetting<T>
    {
        private readonly ConfigEntry<AnklagerPreset> _preset;
        private readonly AnklagerPresetKey _key;
        private readonly Func<float, T> _convert;

        internal AnklagerPresetSetting(ConfigEntry<AnklagerPreset> preset, AnklagerPresetKey key, ConfigEntry<T> entry, Func<float, T> convert)
        {
            _preset = preset;
            _key = key;
            Entry = entry;
            _convert = convert;
        }

        internal ConfigEntry<T> Entry { get; }

        internal T Value
        {
            get
            {
                return AnklagerPresets.TryGet(_preset.Value, _key, out float presetValue)
                    ? _convert(presetValue)
                    : Entry.Value;
            }
        }
    }
}

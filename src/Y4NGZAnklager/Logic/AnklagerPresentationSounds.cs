using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// How far each world sound carries, the four mood loops and the world whispers. The original gives each sound
    /// a Source sound level; a level L carries 50 × (L − 50) units in Source's linear attenuation, which becomes a
    /// linear roll-off to silence at that distance in metres. A key the original plays at several levels takes the
    /// loudest.
    /// </summary>
    internal static class AnklagerPresentationSounds
    {
        /// <summary>Every world sound is at full volume this close.</summary>
        internal const float FullVolumeMetres = 1f;

        // By AnklagerSound. 0 marks the three sounds only the guilty player hears, which have no place in the world.
        private static readonly int[] Levels =
        {
            115, // blast: 115 Divine Judgement, 105 quick
            72,  // bless
            110, // charge: 110 Divine Judgement, 95 quick
            95,  // death
            75,  // drone_angry
            75,  // drone_calm
            85,  // drone_furious
            75,  // drone_suspicious
            0,   // flash_ring
            0,   // guilt_tension
            0,   // heartbeat
            120, // judgement_toll
            85,  // notice: 85 on reaching Suspicious, 80 for a minor witnessed harm
            90,  // rebuke
            80,  // recover
            85,  // teleport_in: 85, 80 at spawn
            85,  // teleport_out
            84,  // whisper_1: 68 + 4 × stage, at most 84
            84,  // whisper_2
            84,  // whisper_3
            95,  // witness
        };

        internal const float InactiveDroneVolume = 0.01f;
        internal const float CalmDroneVolume = 0.42f;
        internal const float DroneVolume = 0.7f;
        internal const float CrossfadeSeconds = 2f;

        // The spawn plays teleport_in quieter and lower than a teleport does.
        internal const float ArrivalVolume = 0.8f;
        internal const float ArrivalPitch = 0.9f;

        /// <summary>The original's sound level; 0 for a sound that is not played in the world.</summary>
        internal static int Level(AnklagerSound sound) => (int)sound < Levels.Length ? Levels[(int)sound] : 0;

        internal static bool IsWorldSound(AnklagerSound sound) => Level(sound) > 50;

        /// <summary>Metres to silence for a sound level: 50 × (level − 50) units.</summary>
        internal static float RangeForLevel(int level) => AnklagerUnits.Metres(50f * Math.Max(0, level - 50));

        internal static float Range(AnklagerSound sound) => RangeForLevel(Level(sound));

        internal static AnklagerSound Drone(AnklagerMood mood)
        {
            switch (mood)
            {
                case AnklagerMood.Suspicious:
                    return AnklagerSound.DroneSuspicious;
                case AnklagerMood.Angry:
                    return AnklagerSound.DroneAngry;
                case AnklagerMood.Furious:
                    return AnklagerSound.DroneFurious;
                default:
                    return AnklagerSound.DroneCalm;
            }
        }

        /// <summary>The volume the drone of <paramref name="drone"/>'s mood heads for while the mood is <paramref name="current"/>.</summary>
        internal static float DroneTarget(AnklagerMood drone, AnklagerMood current)
        {
            if (drone != current)
                return InactiveDroneVolume;

            return drone == AnklagerMood.Calm ? CalmDroneVolume : DroneVolume;
        }

        /// <summary>A crossfade from <paramref name="from"/> to <paramref name="to"/>, straight over two seconds.</summary>
        internal static float Crossfade(float from, float to, float elapsed)
        {
            float t = elapsed / CrossfadeSeconds;
            return t >= 1f ? to : from + (to - from) * AnklagerPresentationGuilt.Clamp01(t);
        }
    }
}

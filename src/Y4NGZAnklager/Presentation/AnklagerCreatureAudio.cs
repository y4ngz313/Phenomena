using UnityEngine;
using Y4NGZMonsters.Shared;
using S = Y4NGZAnklager.AnklagerPresentationSounds;

namespace Y4NGZAnklager
{
    /// <summary>
    /// One Anklager's world sounds on every machine: the four mood drones, which start together and crossfade
    /// over two seconds to the mood of the snapshot's state, and a few sources for the one-shots the other parts
    /// ask for. Each sits on its own object at the body's middle, with the game's mixer and wall occlusion,
    /// fading in a straight line to silence at its sound's range.
    /// </summary>
    internal sealed class AnklagerCreatureAudio
    {
        private const int MoodCount = 4;
        private const int OneShotCount = 6;

        private readonly AudioSource[] _drones = new AudioSource[MoodCount];
        private readonly float[] _droneFrom = new float[MoodCount];
        private readonly float[] _droneTo = new float[MoodCount];
        private readonly AudioSource[] _oneShots = new AudioSource[OneShotCount];
        // The order in which each one-shot source last started; several can start in one frame.
        private readonly int[] _oneShotOrder = new int[OneShotCount];
        private int _oneShotCount;
        private int _mood = -1;
        private float _moodSince;
        private bool _routed;

        internal AnklagerCreatureAudio(AnklagerAI anklager)
        {
            Transform anchor = anklager.creatureVoice != null ? anklager.creatureVoice.transform : anklager.transform;
            var host = new GameObject("AnklagerAudio").transform;
            host.SetParent(anchor, false);
            for (int mood = 0; mood < MoodCount; mood++)
            {
                AnklagerSound sound = S.Drone((AnklagerMood)mood);
                AudioSource source = AddSource(host, AnklagerAssetNames.SoundName(sound), S.Range(sound));
                source.loop = true;
                source.volume = S.InactiveDroneVolume;
                _drones[mood] = source;
                _droneFrom[mood] = S.InactiveDroneVolume;
                _droneTo[mood] = S.InactiveDroneVolume;
                AudioClip clip = AnklagerAssets.Clip(sound);
                if (clip == null)
                    continue;

                source.clip = clip;
                source.Play();
            }

            for (int i = 0; i < OneShotCount; i++)
                _oneShots[i] = AddSource(host, "OneShot", S.FullVolumeMetres);
            Route();
        }

        /// <summary>Every frame: a new mood starts a crossfade from wherever each drone stands now.</summary>
        internal void Update(AnklagerMood mood, float now)
        {
            Route();
            if ((int)mood != _mood)
            {
                _mood = (int)mood;
                _moodSince = now;
                for (int i = 0; i < MoodCount; i++)
                {
                    _droneFrom[i] = _drones[i].volume;
                    _droneTo[i] = S.DroneTarget((AnklagerMood)i, mood);
                }
            }

            float elapsed = now - _moodSince;
            for (int i = 0; i < MoodCount; i++)
                _drones[i].volume = S.Crossfade(_droneFrom[i], _droneTo[i], elapsed);
        }

        /// <summary>A one-shot at the Anklager; the three private sounds and a sound the bundle lacks play nothing.</summary>
        internal void Play(AnklagerSound sound, float volume, float pitch)
        {
            if (!S.IsWorldSound(sound))
                return;

            AudioClip clip = AnklagerAssets.Clip(sound);
            if (clip == null)
                return;

            int slot = FreeOneShot();
            AudioSource source = _oneShots[slot];
            _oneShotOrder[slot] = ++_oneShotCount;
            source.clip = clip;
            source.volume = volume;
            source.pitch = pitch;
            source.maxDistance = S.Range(sound);
            source.Play();
            WalkieTalkie.TransmitOneShotAudio(source, clip, volume);
        }

        internal void Stop()
        {
            for (int i = 0; i < MoodCount; i++)
                _drones[i].Stop();
            for (int i = 0; i < OneShotCount; i++)
                _oneShots[i].Stop();
        }

        // A source that is silent, else the one started longest ago.
        private int FreeOneShot()
        {
            int oldest = 0;
            for (int i = 0; i < OneShotCount; i++)
            {
                if (!_oneShots[i].isPlaying)
                    return i;
                if (_oneShotOrder[i] < _oneShotOrder[oldest])
                    oldest = i;
            }

            return oldest;
        }

        // The mixer exists only once the SoundManager does; until then the sources keep the default output.
        private void Route()
        {
            if (_routed)
                return;

            bool routed = true;
            for (int i = 0; i < MoodCount; i++)
                routed &= CreatureAudioSetup.ConfigureSpatial(_drones[i]);
            for (int i = 0; i < OneShotCount; i++)
                routed &= CreatureAudioSetup.ConfigureSpatial(_oneShots[i]);
            _routed = routed;
        }

        // Each source on its own object: vanilla's wall occlusion follows the first source on its object only.
        private static AudioSource AddSource(Transform host, string name, float range)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(host, false);
            AudioSource source = holder.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = S.FullVolumeMetres;
            source.maxDistance = Mathf.Max(S.FullVolumeMetres, range);
            return source;
        }
    }
}

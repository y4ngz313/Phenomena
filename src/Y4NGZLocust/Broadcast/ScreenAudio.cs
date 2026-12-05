using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust.Broadcast
{
    // A screen's two sound sources at one point: a loop and a voice. It plays what the screen's view tells it; loops seek
    // from absolute server time, so every machine plays the same moment. The sources are children of the screen's root,
    // so destroying that root removes them. Every method guards Unity null so teardown after scene unload is safe.
    internal sealed class ScreenAudio
    {
        private const float SeekMargin = 0.05f;
        internal const float FacilityMinDistance = 5f;
        internal const float ShipMinDistance = 2.5f;
        internal const float ShipMaxDistance = 24f;

        // Smooth spatial rolloff reaching exact 0 at maxDistance so active facility TVs are clearly locatable across
        // rooms and corridors without leaking past TvAudioMaxDistance.
        private static readonly AnimationCurve FacilityRolloffCurve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.14f, 1f),
            new Keyframe(0.35f, 0.45f),
            new Keyframe(0.62f, 0.22f),
            new Keyframe(0.85f, 0.08f),
            new Keyframe(1f, 0f));

        private readonly AudioSource _loop;
        private readonly AudioSource _voice;
        private readonly float _baseMinDistance;
        private float _maxDistance;
        private bool _routed;

        internal ScreenAudio(Transform parent, string name, Vector3 localPosition,
            float minDistance = ShipMinDistance, float maxDistance = ShipMaxDistance, bool useFacilityRolloff = false)
        {
            _baseMinDistance = Mathf.Max(0.5f, minDistance);
            _maxDistance = Mathf.Max(_baseMinDistance + 0.5f, maxDistance);
            _loop = AddSource(parent, name + "Loop", true, localPosition, _baseMinDistance, _maxDistance, useFacilityRolloff);
            _voice = AddSource(parent, name + "Voice", false, localPosition, _baseMinDistance, _maxDistance, useFacilityRolloff);
        }

        // Updates max hearing range live when config changes, without allocating.
        internal void SetMaxDistance(float maxDistance)
        {
            if (float.IsNaN(maxDistance) || float.IsInfinity(maxDistance))
                return;

            float clamped = Mathf.Clamp(maxDistance, 10f, 80f);
            if (Mathf.Abs(clamped - _maxDistance) < 0.05f)
                return;

            _maxDistance = clamped;
            float min = Mathf.Min(_baseMinDistance, clamped * 0.25f);
            if (_loop != null)
            {
                _loop.minDistance = min;
                _loop.maxDistance = clamped;
            }

            if (_voice != null)
            {
                _voice.minDistance = min;
                _voice.maxDistance = clamped;
            }
        }

        // Through the diegetic mixer; call every frame, it retries until the SoundManager exists.
        internal void Route()
        {
            if (!_routed)
                _routed = CreatureAudioSetup.ConfigureSpatial(_loop) & CreatureAudioSetup.ConfigureSpatial(_voice);
        }

        // Muted, not stopped: the loop keeps its place in server time.
        internal void Mute(bool muted)
        {
            if (_loop != null)
                _loop.mute = muted;
            if (_voice != null)
                _voice.mute = muted;
        }

        internal void SetLoopVolume(float volume)
        {
            if (_loop != null)
                _loop.volume = Mathf.Clamp01(volume);
        }

        internal void SetVoiceVolume(float volume)
        {
            if (_voice != null)
                _voice.volume = Mathf.Clamp01(volume);
        }

        // Stops the old loop first, so a null clip leaves the loop silent.
        internal void PlayLoop(AudioClip clip, double now, float volume = 1f)
        {
            if (_loop == null)
                return;

            _loop.Stop();
            _loop.clip = clip;
            _loop.volume = Mathf.Clamp01(volume);
            if (clip == null)
                return;

            _loop.Play();
            _loop.time = Seek(clip, BroadcastRules.AudioPosition(now, clip.length));
        }

        internal void StopLoop()
        {
            if (_loop == null)
                return;

            _loop.Stop();
            _loop.clip = null;
        }

        // One line joined offset seconds in; nothing once the line is over.
        internal void Speak(AudioClip clip, double offset, float volume = 1f)
        {
            if (_voice == null || clip == null || !(offset < clip.length))
                return;

            _voice.clip = clip;
            _voice.volume = Mathf.Clamp01(volume);
            _voice.Play();
            _voice.time = Seek(clip, offset);
        }

        internal void StopVoice()
        {
            if (_voice == null)
                return;

            _voice.Stop();
            _voice.clip = null;
        }

        internal static float Seek(AudioClip clip, double position)
        {
            return Mathf.Clamp((float)position, 0f, Mathf.Max(0f, clip.length - SeekMargin));
        }

        private static AudioSource AddSource(Transform parent, string name, bool loop, Vector3 localPosition,
            float minDistance, float maxDistance, bool useFacilityRolloff)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = localPosition;
            AudioSource source = child.gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 1f;
            source.spread = 0f;
            float clampedMin = Mathf.Min(minDistance, maxDistance * 0.25f);
            source.minDistance = clampedMin;
            source.maxDistance = maxDistance;
            if (useFacilityRolloff)
            {
                source.rolloffMode = AudioRolloffMode.Custom;
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FacilityRolloffCurve);
            }
            else
            {
                source.rolloffMode = AudioRolloffMode.Logarithmic;
            }

            return source;
        }
    }
}

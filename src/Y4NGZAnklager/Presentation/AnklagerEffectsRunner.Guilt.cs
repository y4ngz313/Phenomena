using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;
using G = Y4NGZAnklager.AnklagerPresentationGuilt;

namespace Y4NGZAnklager
{
    // The guilty player's own effects: the smoothed intensity and judgement, the flash, the heartbeat, the
    // whispers, the tension loop and vanilla fear. Only this machine's living player ever has them.
    internal sealed partial class AnklagerEffectsRunner
    {
        // What the host last said, and when.
        private float _targetIntensity;
        private float _targetJudgement;
        private bool _paralysed;
        private float _lastMessage = -100f;

        // What this machine shows: before the personal strength is applied.
        private float _intensity;
        private float _judgement;
        private float _flash;
        private float _beat;
        private float _nextBeat;
        private float _nextWhisper;
        private bool _tensionOn;
        private float _tensionVolume;

        // 2D sources on an own object, through the game's mixer.
        private GameObject _audioHost;
        private AudioSource _heartbeatSource;
        private AudioSource _whisperSource;
        private AudioSource _tensionSource;
        private AudioSource _ringSource;
        private bool _audioRouted;

        internal void ReceiveGuilt(in AnklagerGuiltState state)
        {
            _targetIntensity = state.Intensity;
            _targetJudgement = state.Judgement;
            _paralysed = state.Paralysed;
            _lastMessage = Time.time;
        }

        /// <summary>The white-out ignores the personal strength; the ringing ears follow it.</summary>
        internal void ReceiveFlash(float strength, bool ring)
        {
            if (LocalLivingPlayer() == null)
                return;

            _flash = G.FlashAfter(_flash, strength);
            if (!G.RingPlays(ring, strength))
                return;

            EnsureAudio();
            PlayPrivate(_ringSource, AnklagerSound.FlashRing, G.RingVolume(strength, Plugin.ModConfig.GuiltEffectStrength.Value), 1f);
        }

        private void UpdateGuilt(float dt, float now)
        {
            PlayerControllerB local = LocalLivingPlayer();
            if (local == null)
            {
                // Dead or spectating: every guilt effect goes at once.
                ClearGuilt();
                return;
            }

            // The host stopped sending, or no Anklager is left on this machine: the guilt fades.
            if (now - _lastMessage > G.SilenceSeconds || AnklagerAI.Live.Count == 0)
            {
                _targetIntensity = 0f;
                _targetJudgement = 0f;
                _paralysed = false;
            }

            _intensity = G.SmoothIntensity(_intensity, _targetIntensity, dt);
            _judgement = G.SmoothJudgement(_judgement, _targetJudgement, dt);
            _flash = G.FlashDecay(_flash, dt);
            _beat = G.BeatDecay(_beat, dt);

            AnklagerConfig config = Plugin.ModConfig;
            float scale = config.GuiltEffectStrength.Value;
            float i = _intensity * scale;
            float j = _judgement * scale;

            if (G.HeartbeatOn(i, config.HeartbeatEnabled.Value))
            {
                if (now >= _nextBeat)
                {
                    _nextBeat = now + G.HeartbeatInterval(i);
                    _beat = 1f;
                    EnsureAudio();
                    PlayPrivate(_heartbeatSource, AnklagerSound.Heartbeat, G.HeartbeatVolume(i), G.HeartbeatPitch(i));
                }
            }
            else
            {
                _nextBeat = now + G.HeartbeatPostponeSeconds;
            }

            UpdateTension(i, dt);

            if (G.WhisperOn(i, config.WhispersEnabled.Value) && now >= _nextWhisper)
            {
                _nextWhisper = now + G.WhisperDelay(Random.value, i);
                EnsureAudio();
                var whisper = (AnklagerSound)((int)AnklagerSound.Whisper1 + Random.Range(0, 3));
                PlayPrivate(_whisperSource, whisper, G.WhisperVolume(i), Random.Range(G.WhisperPitchMin, G.WhisperPitchMax + 1) / 100f);
            }

            if (config.FearEnabled.Value)
                RaiseFear(local, G.FearLevel(i));

            UpdateScreen(i, j, _beat * i, config.DistortionEnabled.Value);
        }

        // The loop starts quietly above 0.3, follows its target over 0.3 s, fades over 0.5 s below it and stops
        // once the guilt has nearly gone.
        private void UpdateTension(float i, float dt)
        {
            if (G.TensionOn(i))
            {
                if (!_tensionOn)
                    StartTension();
                _tensionVolume = G.FadeStep(_tensionVolume, G.TensionTarget(i, _judgement), G.TensionRiseSeconds, dt);
            }
            else if (_tensionOn)
            {
                _tensionVolume = G.FadeStep(_tensionVolume, 0f, G.TensionFallSeconds, dt);
                if (_intensity < G.TensionStopBelow)
                {
                    _tensionOn = false;
                    _tensionSource.Stop();
                    return;
                }
            }

            if (_tensionOn)
                _tensionSource.volume = _tensionVolume;
        }

        private void StartTension()
        {
            AudioClip clip = AnklagerAssets.Clip(AnklagerSound.GuiltTension);
            if (clip == null)
                return;

            EnsureAudio();
            _tensionOn = true;
            _tensionVolume = G.TensionStartVolume;
            _tensionSource.clip = clip;
            _tensionSource.loop = true;
            _tensionSource.volume = _tensionVolume;
            _tensionSource.Play();
        }

        // Never lowers a fear vanilla raised higher itself.
        private static void RaiseFear(PlayerControllerB local, float level)
        {
            StartOfRound round = StartOfRound.Instance;
            if (level > 0f && round != null && round.fearLevel < level)
                local.JumpToFearLevel(level);
        }

        private bool GuiltIdle()
        {
            return !_tensionOn && _targetIntensity <= 0f && _targetJudgement <= 0f && !_paralysed
                && G.ScreenIdle(_intensity, _judgement, _flash) && !PrivateAudioPlaying();
        }

        private bool PrivateAudioPlaying()
        {
            return _audioHost != null
                && (_heartbeatSource.isPlaying || _whisperSource.isPlaying || _tensionSource.isPlaying || _ringSource.isPlaying);
        }

        // Idempotent and cheap when nothing exists.
        private void ClearGuilt()
        {
            _targetIntensity = 0f;
            _targetJudgement = 0f;
            _paralysed = false;
            _lastMessage = -100f;
            _intensity = 0f;
            _judgement = 0f;
            _flash = 0f;
            _beat = 0f;
            _nextBeat = 0f;
            _nextWhisper = 0f;
            _tensionOn = false;
            _tensionVolume = 0f;
            DestroyScreen();
            _volumeFailed = false;
            _screenFailed = false;
            if (_audioHost != null)
                Destroy(_audioHost);
            _audioHost = null;
            _heartbeatSource = null;
            _whisperSource = null;
            _tensionSource = null;
            _ringSource = null;
        }

        private void EnsureAudio()
        {
            if (_audioHost == null)
            {
                _audioHost = new GameObject("AnklagerGuiltAudio");
                _audioHost.transform.SetParent(transform, false);
                _heartbeatSource = AddPrivateSource(_audioHost);
                _whisperSource = AddPrivateSource(_audioHost);
                _tensionSource = AddPrivateSource(_audioHost);
                _ringSource = AddPrivateSource(_audioHost);
                _audioRouted = false;
            }

            // The mixer exists only once the SoundManager does; until then the sources keep the default output.
            if (!_audioRouted)
            {
                _audioRouted = CreatureAudioSetup.ConfigureSpatial(_heartbeatSource, occlude: false)
                    && CreatureAudioSetup.ConfigureSpatial(_whisperSource, occlude: false)
                    && CreatureAudioSetup.ConfigureSpatial(_tensionSource, occlude: false)
                    && CreatureAudioSetup.ConfigureSpatial(_ringSource, occlude: false);
            }
        }

        private static AudioSource AddPrivateSource(GameObject host)
        {
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.bypassReverbZones = true;
            return source;
        }

        private static void PlayPrivate(AudioSource source, AnklagerSound sound, float volume, float pitch)
        {
            AudioClip clip = AnklagerAssets.Clip(sound);
            if (clip == null)
                return;

            source.pitch = pitch;
            source.PlayOneShot(clip, volume);
        }
    }
}

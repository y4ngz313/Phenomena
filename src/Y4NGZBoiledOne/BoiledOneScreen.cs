using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// What the haunted player sees and hears on their own machine: the trumpet horn and dim,
    /// capped whispers with smear and slow, Stage 3 live 3D nightmare vision, D25 disappearance
    /// PNG-blink glitch, D26 proximity approach visual ramp (crimson chromatic aberration, crushing
    /// dark-red vignette, subtle rapid flicker edges), Stage 4 reckoning flash, and selective-red
    /// colour loss near the creature. Nothing of it exists on any other machine. Each part is made
    /// when first needed and torn down by <see cref="Release"/>, which runs on every frame the
    /// local player is not the live target, and when this component is disabled or destroyed.
    /// </summary>
    internal sealed partial class BoiledOneScreen : MonoBehaviour
    {
        private IBoiledOneHaunt _haunt;
        private BoiledOneAI _ai;
        private EnemyAI _enemy;

        // 2D sources on an own object: the haunt toggles the creature's own audio.
        private GameObject _audioHost;
        private AudioSource _hornSource;
        private AudioSource _voiceSource;
        private AudioSource _screamSource;
        private AudioSource _vanishSource;

        private void Awake()
        {
            _haunt = GetComponent<IBoiledOneHaunt>();
            _ai = GetComponent<BoiledOneAI>();
            _enemy = GetComponent<EnemyAI>();
        }

        private void Update()
        {
            if (!IsActive(out PlayerControllerB local))
            {
                Release();
                return;
            }

            BoiledOneScreenAssets.EnsureLoaded();
            if (_haunt.Phase != BoiledOnePhase.Haunting)
            {
                StopActiveHauntEffects();
            }
            else if (_haunt.TargetInShip || local.isInHangarShipRoom)
            {
                EndFlash();
                EndVanishBlink(keepMeshLatch: false);
                EndReckoningFlash();
            }

            BoiledOneScreenSlow.Tick(Time.time);
            UpdateColourLoss(local);
            UpdateProximityDanger(local);
            UpdateNightmareVision(local);
            UpdateOverlay();
            UpdateSmear();
            UpdateVanishAudio();
        }

        private void OnDisable()
        {
            Release();
        }

        private void OnDestroy()
        {
            Release();
        }

        /// <summary>
        /// Starts the effects the host's escalation model or apparition vanish started.
        /// Ignored outside Haunting and while the target is in the ship.
        /// </summary>
        public void Play(BoiledOneExhaustionEvents events)
        {
            if (!IsActive(out PlayerControllerB local) || _haunt.Phase != BoiledOnePhase.Haunting
                || _haunt.TargetInShip || local.isInHangarShipRoom)
                return;

            // Vanilla fear is one value per machine; this runs only on the target's.
            float fear = BoiledOneExhaustionRules.FearLevel(events);
            if (fear > 0f && Plugin.ModConfig.FearEnabled.Value)
                local.JumpToFearLevel(fear);

            BoiledOneScreenAssets.EnsureLoaded();
            EnsureAudio();

            bool hasScareFlash = (events & BoiledOneExhaustionEvents.ScareFlash) != 0;
            bool hasReckoning = (events & BoiledOneExhaustionEvents.ReckoningFlash) != 0;

            if ((events & BoiledOneExhaustionEvents.HornAndDim) != 0)
            {
                if (BoiledOneScreenAssets.Horn != null)
                {
                    float hornVolume = hasScareFlash
                        ? BoiledOneExhaustionTuning.HornVolume * 0.75f
                        : BoiledOneExhaustionTuning.HornVolume;
                    _hornSource.PlayOneShot(BoiledOneScreenAssets.Horn, hornVolume);
                }

                // Skip the 0.5 s black dim when paired with Stage 3 nightmare vision or Stage 4
                // reckoning flash so it never darkens their own strobe/reveal windows.
                if (!hasScareFlash && !hasReckoning)
                    StartDim();
            }

            if ((events & BoiledOneExhaustionEvents.Whisper) != 0)
            {
                PlayLine(_voiceSource, BoiledOneScreenAssets.WhisperLines, BoiledOneExhaustionTuning.WhisperVolume);
                StartSmear();
                BoiledOneScreenSlow.Hold(this, local, Time.time + BoiledOneExhaustionTuning.WhisperSlowSeconds);
            }

            if (hasScareFlash)
            {
                EndVanishBlink(keepMeshLatch: false);
                StartNightmareVision(Random.Range(0, BoiledOneExhaustionTuning.ScareFrameCount));
                PlayLine(_screamSource, BoiledOneScreenAssets.Screams, BoiledOneExhaustionTuning.ScreamVolume);
            }

            if (hasReckoning)
            {
                EndVanishBlink(keepMeshLatch: false);
                StartReckoningFlash();
            }

            if ((events & BoiledOneExhaustionEvents.VanishBlink) != 0)
            {
                ushort placement = _ai != null ? _ai.CurrentPlacement : (ushort)0;
                StartVanishBlink(placement, Random.Range(0, 1024));
                PlayVanishCue();
            }

            // Apply frame 0 immediately so a host who is the target never renders 1 delayed/ungraded
            // frame when BoiledOneExhaustion or BoiledOneAI fires after BoiledOneScreen.Update.
            UpdateOverlay();
            if (hasScareFlash)
                UpdateNightmareVision(local);
            if ((events & BoiledOneExhaustionEvents.VanishBlink) != 0 && _ai != null)
                _ai.RefreshPresentation();
        }

        // The local player is the target, alive and controlled, in Haunting or Killing.
        private bool IsActive(out PlayerControllerB local)
        {
            local = null;
            if (_haunt == null || !_haunt.IsLocalTarget)
                return false;

            BoiledOnePhase phase = _haunt.Phase;
            if (phase != BoiledOnePhase.Haunting && phase != BoiledOnePhase.Killing)
                return false;

            GameNetworkManager game = GameNetworkManager.Instance;
            local = game != null ? game.localPlayerController : null;
            return local != null && !local.isPlayerDead && local.isPlayerControlled;
        }

        // Entering Killing stops the whisper line, nightmare vision + scream, vanish blink, and
        // reckoning flash. Slow, smear and running dim finish on their own timers; selective-red
        // colour loss stays at full strength during execution.
        private void StopActiveHauntEffects()
        {
            if (_voiceSource != null && _voiceSource.isPlaying)
                _voiceSource.Stop();
            EndFlash();
            EndVanishBlink(keepMeshLatch: false);
            EndReckoningFlash();
            ZeroProximityDanger();
        }

        // Idempotent and cheap when nothing exists.
        private void Release()
        {
            BoiledOneScreenSlow.Drop(this);
            EndSmear();
            DestroyOverlay();
            DestroyAudio();
            DestroyColourLoss();
            DestroyProximityDanger();
            DestroyNightmareVision();
            _colourLossFailed = false;
            _proximityVolumeFailed = false;
            _nightmareVolumeFailed = false;
        }

        private void EnsureAudio()
        {
            if (_audioHost != null)
                return;

            _audioHost = new GameObject("BoiledOneScreenAudio");
            _hornSource = AddSource(_audioHost);
            _voiceSource = AddSource(_audioHost);
            _screamSource = AddSource(_audioHost);
            _vanishSource = AddSource(_audioHost);
        }

        private static AudioSource AddSource(GameObject host)
        {
            AudioSource source = host.AddComponent<AudioSource>();
            CreatureAudioSetup.ConfigureSpatial(source, occlude: false);
            source.spatialBlend = 0f;
            source.playOnAwake = false;
            source.bypassReverbZones = true;
            return source;
        }

        // Stops the source's previous line, then plays a random one of the clips when it loaded.
        private static void PlayLine(AudioSource source, AudioClip[] clips, float volume)
        {
            source.Stop();
            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip == null)
                return;

            source.clip = clip;
            source.volume = volume;
            source.Play();
        }

        private void PlayVanishCue()
        {
            if (_vanishSource == null)
                return;

            _vanishSource.Stop();
            AudioClip clip = BoiledOneScreenAssets.Screams[Random.Range(0, BoiledOneScreenAssets.Screams.Length)];
            if (clip == null)
                clip = BoiledOneScreenAssets.Horn;
            if (clip == null)
                return;

            _vanishSource.clip = clip;
            _vanishSource.pitch = BoiledOneExhaustionTuning.VanishAudioPitch;
            _vanishSource.volume = BoiledOneExhaustionTuning.VanishAudioVolume;
            _vanishSource.Play();
        }

        private void UpdateVanishAudio()
        {
            if (_vanishSource == null || !_vanishSource.isPlaying)
                return;

            if (!_vanishRunning)
            {
                _vanishSource.Stop();
                return;
            }

            float volume = BoiledOneScreenCurves.VanishAudioEnvelope(Time.time - _vanishStart);
            if (volume <= 0f)
                _vanishSource.Stop();
            else
                _vanishSource.volume = volume;
        }

        private void DestroyAudio()
        {
            if (_audioHost != null)
                Destroy(_audioHost);
            _audioHost = null;
            _hornSource = null;
            _voiceSource = null;
            _screamSource = null;
            _vanishSource = null;
        }
    }
}

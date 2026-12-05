using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    // What every machine, the host included, shows of the hunt: the vanilla state index, the gait on the
    // Animator, footsteps, the voice, the catch and the local player's fear, all from the applied snapshot.
    public sealed partial class LocustAI
    {
        private const float GaitCrossFade = 0.2f;        // seconds between gait clips
        private const float AttackCrossFade = 0.08f;     // snappy blend into attack wind-up so blade pose is pure before ActiveHitStartSeconds
        private const float SpeakCrossFade = 0.1f;       // seconds into or out of a Speak clip on the mouth layer
        private const float FearSightWidth = 80f;        // vanilla CrawlerAI's fear check: view half-angle in degrees,
        private const int FearSightRange = 25;           // range in metres,
        private const float FearProximity = 5f;          // awareness radius in metres,
        private const float FearRate = 0.8f;             // fear per second,
        private const float RoamFearCap = 0.5f;          // and the cap while it is not chasing
        private const string SpeakLayerName = "Speak";
        private const string SpeakEmptyState = "Empty";

        private static readonly int CrouchedHash = Animator.StringToHash(AnimCrouched);
        private static readonly string[] SpeakStates = { "Speak1", "Speak2", "Speak3", "Speak4", "Speak5", "Speak6", "Speak7" };

        private readonly HuntStepTimer _huntSteps = new HuntStepTimer();
        private HuntSnapshot _huntApplied = HuntSnapshot.Initial;
        private bool _huntHasApplied;
        private bool _huntPresenting;
        private bool _huntPresentStunned;
        private HuntClip _huntClip;
        private int _huntSpeakLayer = -1;
        private bool _huntSpeaking;

        private void HuntPresent()
        {
            HuntApplyLatest();
            EnsureHuntImpale().TickUpdate(Time.deltaTime, Time.time, IsServer);

            LocustState state = (LocustState)_huntApplied.State;
            if (!LocustStates.IsHunt(state))
            {
                if (_huntPresenting)
                    HuntLeavePresentation();
                return;
            }

            _huntPresenting = true;
            bool stunned = this.IsStunned();
            if (this.TrackStun(ref _huntPresentStunned) == StunEdge.Started)
                HuntStopSpeech();
            HuntAnimate(state, stunned);
            HuntVoice(state);
            HuntFear(state);
        }

        private void HuntApplyLatest()
        {
            HuntSnapshot snapshot = _huntSnapshot.Value;
            if (!_huntHasApplied || !snapshot.Equals(_huntApplied))
                HuntApply(in snapshot);
        }

        // The first apply on a machine (a late joiner) takes the state and the pose but plays no one-shot cue.
        private void HuntApply(in HuntSnapshot snapshot)
        {
            bool first = !_huntHasApplied;
            HuntSnapshot previous = _huntApplied;
            _huntApplied = snapshot;
            _huntHasApplied = true;

            // Vanilla syncs no behaviour state to a late joiner; the snapshot carries it.
            if (!IsServer && snapshot.State != currentBehaviourStateIndex && snapshot.State < enemyBehaviourStates.Length)
                SwitchToBehaviourStateOnLocalClient(snapshot.State);

            LocustState state = (LocustState)snapshot.State;
            if (state == LocustState.Catch)
            {
                if (first || snapshot.CatchSeq != previous.CatchSeq)
                    HuntPresentAttackStart();
                HuntPresentImpale(in snapshot, in previous, first);
            }
            else
            {
                if (_huntImpale != null && _huntImpale.IsPinnedOrPending)
                    _huntImpale.ReleaseGentleDrop();
                if (!first && snapshot.SpeechSeq != previous.SpeechSeq && (state == LocustState.Roam || state == LocustState.Chase))
                    HuntPresentSpeech(snapshot.SpeechLine);
            }
        }

        private void HuntPresentAttackStart()
        {
            // Restarts the attack cross-fade from frame 0 even when the same clip (e.g. CrouchStab) repeats.
            _huntClip = HuntClip.None;
            EnsureHuntImpale().ResetSocketVelocitySample();
            if (creatureVoice != null)
                creatureVoice.Stop();
            HuntEndSpeak();
        }

        private void HuntPresentSpeech(byte line)
        {
            if (line < 1 || line > HuntSpeech.LineCount)
                return;

            AudioClip clip = HuntAudio.Speech[line - 1];
            if (clip != null && creatureVoice != null)
            {
                creatureVoice.Stop();
                creatureVoice.clip = clip;
                creatureVoice.loop = false;
                creatureVoice.Play();
            }
            if (_huntSpeakLayer >= 0)
                creatureAnimator.CrossFadeInFixedTime(SpeakStates[line - 1], SpeakCrossFade, _huntSpeakLayer, 0f);
            _huntSpeaking = true;
            Plugin.Log.LogInfo($"[Locust] speaks line {line} (locust_speech{line})");
        }

        // A stun cuts a speech line short; the breathing loop is not speech.
        private void HuntStopSpeech()
        {
            if (!_huntSpeaking)
                return;

            AudioSource voice = creatureVoice;
            if (voice != null && voice.clip != HuntAudio.IdleLoop)
                voice.Stop();
            HuntEndSpeak();
        }

        // The Speak layer holds a clip's last frame until it is faded back to its empty state.
        private void HuntEndSpeak()
        {
            if (!_huntSpeaking)
                return;

            _huntSpeaking = false;
            if (_huntSpeakLayer >= 0 && creatureAnimator != null)
                creatureAnimator.CrossFadeInFixedTime(SpeakEmptyState, SpeakCrossFade, _huntSpeakLayer, 0f);
        }

        private void HuntAnimate(LocustState state, bool stunned)
        {
            Animator animator = creatureAnimator;
            if (animator == null)
                return;

            animator.SetBool(CrouchedHash, _huntApplied.Crouched);
            HuntClip attackClip = HuntAttackCatalog.ClipFor((HuntAttackKind)_huntApplied.AttackKind, _huntApplied.Crouched);
            HuntClip clip = HuntGait.Choose(state, _huntApplied.Crouched, _huntApplied.Moving, stunned, attackClip);
            if (clip != _huntClip)
            {
                _huntClip = clip;
                animator.CrossFadeInFixedTime(
                    HuntGait.StateName(clip),
                    HuntGait.IsAttack(clip) ? AttackCrossFade : GaitCrossFade,
                    0,
                    0f);
            }

            float playback = HuntGait.PlaybackSpeed(clip, _huntApplied.MoveSpeedCm / 100f, in _huntBody);
            animator.speed = playback;
            // Footsteps from the clip's own step times, so they land with the feet at any playback speed.
            if (_huntSteps.Advance(clip, Time.deltaTime, playback) > 0 && creatureSFX != null)
            {
                AudioClip step = HuntAudio.Steps[Random.Range(0, HuntAudio.Steps.Length)];
                if (step != null)
                    creatureSFX.PlayOneShot(step);
            }
        }

        // Breathing loops whenever it is not speaking; the jumpscare is silent on the voice.
        private void HuntVoice(LocustState state)
        {
            AudioSource voice = creatureVoice;
            // A line ends when the voice stops playing its clip.
            if (_huntSpeaking && (voice == null || !voice.isPlaying || voice.clip == HuntAudio.IdleLoop))
                HuntEndSpeak();
            if (voice == null)
                return;

            if (state == LocustState.Catch)
            {
                if (voice.isPlaying)
                    voice.Stop();
                return;
            }

            if (voice.isPlaying || HuntAudio.IdleLoop == null)
                return;

            voice.clip = HuntAudio.IdleLoop;
            voice.loop = true;
            voice.Play();
        }

        private void HuntFear(LocustState state)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            if (local == null || local.isPlayerDead || !HuntTryHeadPoint(out Vector3 head)
                || !local.HasLineOfSightToPosition(head, FearSightWidth, FearSightRange, FearProximity))
                return;

            if (state == LocustState.Chase || state == LocustState.Catch)
                local.IncreaseFearLevelOverTime(FearRate);
            else
                local.IncreaseFearLevelOverTime(FearRate, RoamFearCap);
        }

        // Once, when the applied state leaves the hunt: the Animator back to the state's own pose, the voice
        // quiet and any active pin dropped gently. After this the hunt touches nothing until it is entered again.
        private void HuntLeavePresentation()
        {
            _huntPresenting = false;
            _huntPresentStunned = false;
            _huntClip = HuntClip.None;
            _huntSteps.Reset();
            if (creatureAnimator != null)
            {
                creatureAnimator.speed = 1f;
                // The hunt drove the Crouched bool; Idle and Crouched take theirs from the behaviour state.
                PlayAnimationOfCurrentState();
                HuntClip pose = currentBehaviourStateIndex == (int)LocustState.Crouched ? HuntClip.CrouchIdle : HuntClip.Idle;
                creatureAnimator.CrossFadeInFixedTime(HuntGait.StateName(pose), GaitCrossFade, 0, 0f);
            }
            if (creatureVoice != null)
                creatureVoice.Stop();
            HuntEndSpeak();
            _huntImpale?.ReleaseGentleDrop();
        }
    }
}

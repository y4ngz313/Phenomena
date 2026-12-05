using Unity.Netcode;
using UnityEngine;

namespace Y4NGZAnklager
{
    // The one network state of an Anklager. The host writes the snapshot through the Host* setters; every machine
    // reads it through the members below. Once a frame, at the end of Update, each machine compares the snapshot
    // with the one its parts last heard and raises the SnapshotChanged hooks when they differ, so several writes
    // in one frame reach the parts as one change, on the host as on a client.
    public sealed partial class AnklagerAI
    {
        private const float ClipFadeSeconds = 0.15f;

        private readonly NetworkVariable<AnklagerSnapshot> _snapshot = new NetworkVariable<AnklagerSnapshot>(
            AnklagerSnapshot.Initial,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        /// <summary>The snapshot the parts last heard.</summary>
        private AnklagerSnapshot _shown = AnklagerSnapshot.Initial;

        private AnklagerClip _shownClip = AnklagerClip.Locomotion;

        /// <summary>The current snapshot: the host's last write, or the last one this client received.</summary>
        internal AnklagerSnapshot Snapshot => _snapshot.Value;

        internal AnklagerState State => _snapshot.Value.State;

        internal AnklagerStage Stage => _snapshot.Value.Stage;

        internal AnklagerActor Accused => _snapshot.Value.Accused;

        /// <summary>0 to 1: how far the running charge has come on this machine's server clock; 0 while nothing charges.</summary>
        internal float ChargeProgress => IsSpawned ? _snapshot.Value.ChargeProgress(NetworkManager.ServerTime.Time) : 0f;

        /// <summary>A behaviour that wants another eye mode than its state's default sets it in Enter or later.</summary>
        internal void HostSetEyeMode(AnklagerEyeMode mode)
        {
            if (_brain != null)
                _eyeModeSetAtEntry = _brain.Entries;
            AnklagerSnapshot next = _snapshot.Value;
            next.EyeMode = mode;
            HostWrite(next);
        }

        /// <summary>Every machine cross-fades to the clip; <see cref="AnklagerClip.Locomotion"/> hands the choice back to each machine.</summary>
        internal void HostPlayClip(AnklagerClip clip, float speed = 1f)
        {
            AnklagerSnapshot next = _snapshot.Value;
            next.Clip = clip;
            next.ClipSpeed = AnklagerSnapshot.Sane(speed, 0f, AnklagerSnapshot.MaxClipSpeed);
            HostWrite(next);
        }

        /// <summary>0 to 1, kept in steps of 0.01 so a slow change does not write every frame.</summary>
        internal void HostSetGlow(float glow)
        {
            AnklagerSnapshot next = _snapshot.Value;
            next.Glow = Mathf.Round(AnklagerSnapshot.Sane(glow, 0f, 1f) * 100f) / 100f;
            HostWrite(next);
        }

        /// <summary>Raises the glow to <paramref name="minimum"/> when it is lower; never lowers it.</summary>
        internal void HostRaiseGlow(float minimum)
        {
            if (_snapshot.Value.Glow < minimum)
                HostSetGlow(minimum);
        }

        /// <summary>1 shows the Anklager, 0 hides it; each machine eases toward the value.</summary>
        internal void HostSetFade(float fade)
        {
            AnklagerSnapshot next = _snapshot.Value;
            next.Fade = AnklagerSnapshot.Sane(fade, 0f, 1f);
            HostWrite(next);
        }

        /// <summary>The actor the eye follows while nobody is accused; none looks ahead.</summary>
        internal void HostSetLookAt(AnklagerActor actor)
        {
            AnklagerSnapshot next = _snapshot.Value;
            next.LookAt = actor;
            HostWrite(next);
        }

        /// <summary>A charge that ends in a blast <paramref name="seconds"/> from now.</summary>
        internal void HostStartCharge(float seconds)
        {
            if (!IsServer || !IsSpawned)
                return;

            AnklagerSnapshot next = _snapshot.Value;
            next.ChargeStart = NetworkManager.ServerTime.Time;
            next.ChargeLength = AnklagerSnapshot.Sane(seconds, 0f, AnklagerSnapshot.MaxChargeSeconds);
            HostWrite(next);
        }

        internal void HostEndCharge()
        {
            AnklagerSnapshot next = _snapshot.Value;
            next.ChargeStart = 0d;
            next.ChargeLength = 0f;
            HostWrite(next);
        }

        /// <summary>
        /// This machine plays the Animator state now; the snapshot's clip uses it, and so does the part that picks
        /// the movement clips while the snapshot's clip is <see cref="AnklagerClip.Locomotion"/>.
        /// </summary>
        internal void ShowClip(AnklagerClip clip, float speed)
        {
            string state = AnklagerAssetNames.StateName(clip);
            if (creatureAnimator == null || state == null)
                return;

            creatureAnimator.speed = speed;
            if (clip == _shownClip)
                return;

            _shownClip = clip;
            creatureAnimator.CrossFadeInFixedTime(state, ClipFadeSeconds);
        }

        private void HostWrite(in AnklagerSnapshot next)
        {
            if (IsServer && IsSpawned && !next.Equals(_snapshot.Value))
                _snapshot.Value = next;
        }

        /// <summary>Every machine, at the end of Update: plays a changed clip and tells the parts what changed.</summary>
        private void ShowSnapshot()
        {
            AnklagerSnapshot current = _snapshot.Value;
            if (current.Equals(_shown))
                return;

            AnklagerSnapshot previous = _shown;
            _shown = current;
            if (current.Clip != AnklagerClip.Locomotion && (current.Clip != previous.Clip || !current.ClipSpeed.Equals(previous.ClipSpeed)))
                ShowClip(current.Clip, current.ClipSpeed);
            RaiseSnapshotChanged(previous, current);
        }
    }
}

using System;
using Unity.Netcode;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Everything every machine draws about one Anklager. Only the host writes it; a machine that joins late gets it
    /// with the spawn.
    /// </summary>
    public struct AnklagerSnapshot : INetworkSerializable, IEquatable<AnklagerSnapshot>
    {
        internal AnklagerState State;
        /// <summary>The accused's stage as this Anklager perceives it; Peaceful with nobody accused.</summary>
        internal AnklagerStage Stage;
        internal AnklagerEyeMode EyeMode;
        /// <summary>The fixed clip every machine plays, or <see cref="AnklagerClip.Locomotion"/>.</summary>
        internal AnklagerClip Clip;
        /// <summary>Playback speed of <see cref="Clip"/>.</summary>
        internal float ClipSpeed;
        /// <summary>0 to 1: how brightly the head glows, in steps of 0.01.</summary>
        internal float Glow;
        /// <summary>1 while it is there, 0 while it is gone during a teleport; each machine eases toward it.</summary>
        internal float Fade;
        internal AnklagerActor Accused;
        /// <summary>The actor the eye follows while nobody is accused.</summary>
        internal AnklagerActor LookAt;
        /// <summary>Server time at which the running charge began.</summary>
        internal double ChargeStart;
        /// <summary>Seconds from the start of the charge to the blast; 0 while nothing charges.</summary>
        internal float ChargeLength;

        internal const float MaxClipSpeed = 10f;
        internal const float MaxChargeSeconds = 60f;

        internal static AnklagerSnapshot Initial => new AnklagerSnapshot { ClipSpeed = 1f, Fade = 1f };

        /// <summary>0 to 1: how far the running charge has come at <paramref name="serverTime"/>; 0 while nothing charges.</summary>
        internal float ChargeProgress(double serverTime)
        {
            if (ChargeLength <= 0f)
                return 0f;

            double progress = (serverTime - ChargeStart) / ChargeLength;
            return progress <= 0d ? 0f : progress >= 1d ? 1f : (float)progress;
        }

        /// <summary><paramref name="value"/> within the bounds; <paramref name="min"/> for a value that is not a number.</summary>
        internal static float Sane(float value, float min, float max)
        {
            return value >= min ? (value <= max ? value : max) : min;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte state = (byte)State;
            byte stage = (byte)Stage;
            byte eyeMode = (byte)EyeMode;
            byte clip = (byte)Clip;
            byte accusedKind = (byte)Accused.Kind;
            ulong accusedId = Accused.Id;
            byte lookAtKind = (byte)LookAt.Kind;
            ulong lookAtId = LookAt.Id;
            serializer.SerializeValue(ref state);
            serializer.SerializeValue(ref stage);
            serializer.SerializeValue(ref eyeMode);
            serializer.SerializeValue(ref clip);
            serializer.SerializeValue(ref ClipSpeed);
            serializer.SerializeValue(ref Glow);
            serializer.SerializeValue(ref Fade);
            serializer.SerializeValue(ref accusedKind);
            serializer.SerializeValue(ref accusedId);
            serializer.SerializeValue(ref lookAtKind);
            serializer.SerializeValue(ref lookAtId);
            serializer.SerializeValue(ref ChargeStart);
            serializer.SerializeValue(ref ChargeLength);
            if (!serializer.IsReader)
                return;

            // A value this build cannot show, as a machine with another build could send, reads as the nearest one it can:
            // an enum's first value, a number's nearest bound.
            ClipSpeed = Sane(ClipSpeed, 0f, MaxClipSpeed);
            Glow = Sane(Glow, 0f, 1f);
            Fade = Sane(Fade, 0f, 1f);
            ChargeLength = Sane(ChargeLength, 0f, MaxChargeSeconds);
            State = state < AnklagerStates.Count ? (AnklagerState)state : AnklagerState.Dormant;
            Stage = stage <= (byte)AnklagerStage.FinalJudgement ? (AnklagerStage)stage : AnklagerStage.Peaceful;
            EyeMode = eyeMode <= (byte)AnklagerEyeMode.Charging ? (AnklagerEyeMode)eyeMode : AnklagerEyeMode.Calm;
            Clip = clip < AnklagerAssetNames.ClipCount ? (AnklagerClip)clip : AnklagerClip.Locomotion;
            Accused = AnklagerActor.FromWire(accusedKind, accusedId);
            LookAt = AnklagerActor.FromWire(lookAtKind, lookAtId);
        }

        public bool Equals(AnklagerSnapshot other)
        {
            return State == other.State
                && Stage == other.Stage
                && EyeMode == other.EyeMode
                && Clip == other.Clip
                && ClipSpeed.Equals(other.ClipSpeed)
                && Glow.Equals(other.Glow)
                && Fade.Equals(other.Fade)
                && Accused == other.Accused
                && LookAt == other.LookAt
                && ChargeStart.Equals(other.ChargeStart)
                && ChargeLength.Equals(other.ChargeLength);
        }

        public override bool Equals(object obj) => obj is AnklagerSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)State | ((int)Stage << 8) | ((int)EyeMode << 16) | ((int)Clip << 24);
                hash = (hash * 397) ^ ClipSpeed.GetHashCode();
                hash = (hash * 397) ^ Glow.GetHashCode();
                hash = (hash * 397) ^ Fade.GetHashCode();
                hash = (hash * 397) ^ Accused.GetHashCode();
                hash = (hash * 397) ^ LookAt.GetHashCode();
                hash = (hash * 397) ^ ChargeStart.GetHashCode();
                hash = (hash * 397) ^ ChargeLength.GetHashCode();
                return hash;
            }
        }
    }
}

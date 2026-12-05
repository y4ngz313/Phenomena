using System;

namespace Y4NGZLocust
{
    /// <summary>The base-layer Animator states the hunt plays.</summary>
    internal enum HuntClip
    {
        None = 0,
        Idle,
        Walk,
        Run,
        CrouchIdle,
        CrouchWalk,
        Jumpscare,
        ImpaleThrow,
        ImpaleSlam,
        ImpaleSweep,
        CrouchStab,
    }

    /// <summary>Clip choice, playback speed and step timing for the hunt gait.</summary>
    internal static class HuntGait
    {
        internal const float MinPlayback = 0.3f;
        internal const float MaxPlayback = 2.5f;

        private const float Fps = 60f;

        private static readonly float[] NoSteps = Array.Empty<float>();
        private static readonly float[] WalkSteps = Frames(40f, 80f, 120f, 160f, 200f, 240f, 280f, 320f);
        private static readonly float[] RunSteps = Frames(2f, 22f);
        private static readonly float[] CrouchWalkSteps = Frames(55f, 110f);

        /// <summary>True for a melee attack clip played during <see cref="LocustState.Catch"/>.</summary>
        internal static bool IsAttack(HuntClip clip)
        {
            return clip == HuntClip.ImpaleThrow
                || clip == HuntClip.ImpaleSlam
                || clip == HuntClip.ImpaleSweep
                || clip == HuntClip.CrouchStab
                || clip == HuntClip.Jumpscare;
        }

        /// <summary>The base-layer state name of a clip; null for <see cref="HuntClip.None"/>.</summary>
        internal static string StateName(HuntClip clip)
        {
            switch (clip)
            {
                case HuntClip.Idle: return "Idle";
                case HuntClip.Walk: return "Walk";
                case HuntClip.Run: return "Run";
                case HuntClip.CrouchIdle: return "CrouchIdle";
                case HuntClip.CrouchWalk: return "CrouchWalk";
                case HuntClip.Jumpscare: return "Jumpscare";
                case HuntClip.ImpaleThrow: return "ImpaleThrow";
                case HuntClip.ImpaleSlam: return "ImpaleSlam";
                case HuntClip.ImpaleSweep: return "ImpaleSweep";
                case HuntClip.CrouchStab: return "CrouchStab";
                default: return null;
            }
        }

        internal static HuntClip Choose(LocustState state, bool crouched, bool moving, bool stunned)
        {
            return Choose(state, crouched, moving, stunned, HuntClip.None);
        }

        internal static HuntClip Choose(LocustState state, bool crouched, bool moving, bool stunned, HuntClip attackClip)
        {
            if (!LocustStates.IsHunt(state)) return HuntClip.None;
            if (state == LocustState.Catch)
            {
                if (stunned) return crouched ? HuntClip.CrouchIdle : HuntClip.Idle;
                if (IsAttack(attackClip)) return attackClip;
                return crouched ? HuntClip.CrouchStab : HuntClip.ImpaleThrow;
            }
            if (stunned || !moving) return crouched ? HuntClip.CrouchIdle : HuntClip.Idle;
            if (crouched) return HuntClip.CrouchWalk;
            return state == LocustState.Chase ? HuntClip.Run : HuntClip.Walk;
        }

        /// <summary>Starts above the start speed and stops below the stop speed; in between it keeps its value.</summary>
        internal static bool UpdateMoving(bool wasMoving, float speed, in HuntBody body)
        {
            return wasMoving ? !(speed < body.MoveStopSpeed) : speed > body.MoveStartSpeed;
        }

        internal static float PlaybackSpeed(HuntClip clip, float moveSpeed, in HuntBody body)
        {
            float native = body.NativeSpeed(clip);
            return native > 0f ? Math.Clamp(moveSpeed / native, MinPlayback, MaxPlayback) : 1f;
        }

        /// <summary>Clip duration in seconds at playback speed 1.</summary>
        internal static float ClipLength(HuntClip clip)
        {
            switch (clip)
            {
                case HuntClip.Idle: return 600f / Fps;
                case HuntClip.Walk: return 320f / Fps;
                case HuntClip.Run: return 40f / Fps;
                case HuntClip.CrouchIdle: return 744f / Fps;
                case HuntClip.CrouchWalk: return 110f / Fps;
                case HuntClip.Jumpscare: return 102f / Fps;
                case HuntClip.ImpaleThrow: return 144f / Fps;
                case HuntClip.ImpaleSlam: return 144f / Fps;
                case HuntClip.ImpaleSweep: return 132f / Fps;
                case HuntClip.CrouchStab: return 108f / Fps;
                default: return 0f;
            }
        }

        /// <summary>Footstep times in seconds into a loop, ascending; the returned array is shared and must not be changed.</summary>
        internal static float[] StepTimes(HuntClip clip)
        {
            switch (clip)
            {
                case HuntClip.Walk: return WalkSteps;
                case HuntClip.Run: return RunSteps;
                case HuntClip.CrouchWalk: return CrouchWalkSteps;
                default: return NoSteps;
            }
        }

        private static float[] Frames(params float[] frames)
        {
            var times = new float[frames.Length];
            for (int i = 0; i < frames.Length; i++) times[i] = frames[i] / Fps;
            return times;
        }
    }
}

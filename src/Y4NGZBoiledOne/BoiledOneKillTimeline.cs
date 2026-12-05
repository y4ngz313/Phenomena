using System;

namespace Y4NGZBoiledOne
{
    /// <summary>What the victim's machine starts at a point of the kill clip.</summary>
    [Flags]
    internal enum BoiledOneKillCues : byte
    {
        None = 0,
        /// <summary>The clip start: down.wav and the fade from black.</summary>
        Down = 1,
        /// <summary>attack speak.wav.</summary>
        Speak = 2,
        /// <summary>heartbeat.wav.</summary>
        Heartbeat = 4,
        /// <summary>finalattack.wav and scaryattacksound.wav.</summary>
        HorrorFx = 8,
    }

    /// <summary>What the victim's machine does this frame of the kill sequence.</summary>
    internal enum BoiledOneVictimStep : byte
    {
        /// <summary>Keep the view on the camera bone.</summary>
        Hold,
        /// <summary>Kill the local player now.</summary>
        Kill,
        /// <summary>Hand everything back to a living player: view, body, lights, fade, sounds, input.</summary>
        Abort,
        /// <summary>The victim is dead and the view is due back: release the hold, keep the death fade and sound.</summary>
        Finish,
    }

    /// <summary>
    /// Times and rules of the kill sequence, from the events stored in the Attack clip (30 frames
    /// a second, 150 frames). Unity-free, so tests/BoiledOneKillRegression links this file.
    /// </summary>
    internal static class BoiledOneKillTimeline
    {
        private const float FramesPerSecond = 30f;

        internal const float ClipSeconds = 150f / FramesPerSecond;
        internal const float SpeakSeconds = 4f / FramesPerSecond;
        internal const float HeartbeatSeconds = 19f / FramesPerSecond;
        internal const float HorrorFxSeconds = 109f / FramesPerSecond;
        internal const float KillPlayerSeconds = 132f / FramesPerSecond;
        internal const float EndCameraSeconds = 139f / FramesPerSecond;

        // A fade from black: the screen stays black, then clears.
        internal const float FadeHoldSeconds = 0.6f;
        internal const float FadeClearSeconds = 1f;
        internal const float FadeSeconds = FadeHoldSeconds + FadeClearSeconds;

        // D26 proximity-kill lunge flash: sharp 0.18 s crimson-black lunge + screaming face snap
        // bridging into the moody low-key VictimHold execution (only for BoiledOneKillTrigger.Proximity).
        internal const float ProximityLungeSeconds = 0.18f;
        internal const float ProximityLungeFaceStartSeconds = 0.04f;
        internal const float ProximityLungeFaceEndSeconds = 0.14f;
        internal const int ProximityLungeFaceFrameCount = 3;
        internal const float ProximityLungeAudioVolume = 0.45f;
        internal const float ProximityLungeUvWidth = 819f / 820f;

        // 90 Source units at 0.01905 m a unit, between the creature's root and the target's feet.
        internal const float ProximityMetres = 90f * 0.01905f;
        // After the haunt refused a proximity kill, the host asks again this much later.
        internal const float ProximityRetrySeconds = 0.5f;

        /// <summary>
        /// The cues whose time lies after <paramref name="previousSeconds"/> and at or before
        /// <paramref name="seconds"/>. Pass a negative <paramref name="previousSeconds"/> on the
        /// first frame, so the clip start is due once.
        /// </summary>
        internal static BoiledOneKillCues CuesDue(float previousSeconds, float seconds)
        {
            BoiledOneKillCues cues = BoiledOneKillCues.None;
            if (Crossed(0f, previousSeconds, seconds))
                cues |= BoiledOneKillCues.Down;
            if (Crossed(SpeakSeconds, previousSeconds, seconds))
                cues |= BoiledOneKillCues.Speak;
            if (Crossed(HeartbeatSeconds, previousSeconds, seconds))
                cues |= BoiledOneKillCues.Heartbeat;
            if (Crossed(HorrorFxSeconds, previousSeconds, seconds))
                cues |= BoiledOneKillCues.HorrorFx;
            return cues;
        }

        /// <summary>
        /// How black the screen is (0..1) this long after a fade from black began: 1 through the
        /// hold, then a straight line down to 0. 0 before the fade and after it.
        /// </summary>
        internal static float FadeAlpha(float secondsSinceFadeStart)
        {
            // A NaN time is no fade.
            if (!(secondsSinceFadeStart >= 0f) || secondsSinceFadeStart >= FadeSeconds)
                return 0f;
            if (secondsSinceFadeStart <= FadeHoldSeconds)
                return 1f;
            return (FadeSeconds - secondsSinceFadeStart) / FadeClearSeconds;
        }

        /// <summary>
        /// Host: whether to ask the haunt for a proximity kill now. Only while it haunts a target
        /// outside the ship from a placed spot, with the target within
        /// <see cref="ProximityMetres"/>, and not within <see cref="ProximityRetrySeconds"/> of a refusal.
        /// </summary>
        internal static bool ProximityKillDue(BoiledOnePhase phase, bool isPresent, bool targetInShip, float sqrDistanceMetres, float secondsSinceRefusal)
        {
            return phase == BoiledOnePhase.Haunting
                && isPresent
                && !targetInShip
                && sqrDistanceMetres <= ProximityMetres * ProximityMetres
                && secondsSinceRefusal >= ProximityRetrySeconds;
        }

        /// <summary>
        /// Host: whether a running kill ends now. It ends when the clip is over, and at once when
        /// the target is dead or gone or was brought into the ship.
        /// </summary>
        internal static bool HostEndsKill(float seconds, bool targetLost, bool targetInShip)
        {
            return targetLost || targetInShip || seconds >= ClipSeconds;
        }

        /// <summary>
        /// Victim's machine: the step for this frame. Before the kill, any way out of the sequence
        /// aborts: the haunt left Killing or no longer names this player
        /// (<paramref name="stillKilling"/> false), the player died of something else, lost
        /// control of the body, or is in the ship (<paramref name="playerInShip"/>: the host ends
        /// the kill then too, but a player brought in on the kill frame would die before that end
        /// reaches this machine). After the kill only the clock counts.
        /// </summary>
        internal static BoiledOneVictimStep VictimStep(float seconds, bool killed, bool stillKilling, bool playerDead, bool playerControlled, bool playerInShip)
        {
            if (killed)
                return seconds >= EndCameraSeconds ? BoiledOneVictimStep.Finish : BoiledOneVictimStep.Hold;
            if (!stillKilling || playerDead || !playerControlled || playerInShip)
                return BoiledOneVictimStep.Abort;
            return seconds >= KillPlayerSeconds ? BoiledOneVictimStep.Kill : BoiledOneVictimStep.Hold;
        }

        /// <summary>
        /// Victim's machine, as the hold starts: whether to release the held item's use button for
        /// the player. The hold refuses the player's own release, so an item that runs while the
        /// button is held (<paramref name="holdToUse"/> and <paramref name="inUse"/>) would run to
        /// the end of the hold. An item whose release is itself the act
        /// (<paramref name="releaseActs"/>: a wound-up shovel swings) is left as it is.
        /// </summary>
        internal static bool StopsHeldItemAtStart(bool holdToUse, bool inUse, bool releaseActs)
        {
            return holdToUse && inUse && !releaseActs;
        }

        /// <summary>
        /// Victim's machine, on execution restore/abort: whether a light muted at hold start should
        /// be re-enabled. Restores only lights that were enabled at start, while the player is still
        /// alive, and (for lights owned by a <c>FlashlightItem</c>) while that flashlight is still in
        /// use (so a battery that died during the hold stays off).
        /// </summary>
        internal static bool ShouldRestoreMutedLight(bool wasEnabled, bool playerDead, bool hasOwnerFlashlight,
            bool ownerFlashlightInUse)
        {
            return wasEnabled && !playerDead && (!hasOwnerFlashlight || ownerFlashlightInUse);
        }

        /// <summary>True when a kill should open with the D26 proximity lunge flash instead of a plain black fade.</summary>
        internal static bool ShouldUseProximityLungeFlash(BoiledOneKillTrigger trigger)
            => trigger == BoiledOneKillTrigger.Proximity;

        /// <summary>True while the D26 0.18 s proximity lunge flash is active.</summary>
        internal static bool ProximityLungeActive(float secondsSinceStart)
            => secondsSinceStart >= 0f && secondsSinceStart < ProximityLungeSeconds;

        /// <summary>
        /// Deep crimson-black backdrop alpha (0..1) during the D26 proximity lunge flash, handing
        /// off seamlessly into pure black <see cref="FadeAlpha"/> at 0.18 s.
        /// </summary>
        internal static float ProximityLungeBackdropAlpha(float secondsSinceStart)
        {
            if (!ProximityLungeActive(secondsSinceStart))
                return 0f;
            if (secondsSinceStart < ProximityLungeFaceStartSeconds)
                return 0.96f;
            if (secondsSinceStart < ProximityLungeFaceEndSeconds)
                return 0.90f;

            float tail = ProximityLungeSeconds - ProximityLungeFaceEndSeconds;
            return Math.Max(0f, 0.90f * (ProximityLungeSeconds - secondsSinceStart) / tail);
        }

        /// <summary>Which screaming face frame slot (0..2) to snap during [0.04, 0.14), or -1 outside.</summary>
        internal static int ProximityLungeFaceSlot(float secondsSinceStart)
        {
            if (!(secondsSinceStart >= ProximityLungeFaceStartSeconds)
                || secondsSinceStart >= ProximityLungeFaceEndSeconds)
            {
                return -1;
            }

            float span = ProximityLungeFaceEndSeconds - ProximityLungeFaceStartSeconds;
            float frameLen = span / ProximityLungeFaceFrameCount;
            int slot = (int)((secondsSinceStart - ProximityLungeFaceStartSeconds) / frameLen);
            return Math.Min(ProximityLungeFaceFrameCount - 1, Math.Max(0, slot));
        }

        /// <summary>Alpha (0..1) of the crimson-tinted screaming face snap during the D26 proximity lunge.</summary>
        internal static float ProximityLungeFaceAlpha(float secondsSinceStart)
        {
            switch (ProximityLungeFaceSlot(secondsSinceStart))
            {
                case 0: return 0.95f;
                case 1: return 0.92f;
                case 2: return 0.80f;
                default: return 0f;
            }
        }

        private static bool Crossed(float cueSeconds, float previousSeconds, float seconds)
        {
            return previousSeconds < cueSeconds && cueSeconds <= seconds;
        }
    }
}

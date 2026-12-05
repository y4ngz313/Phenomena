using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The guilt effects' numbers. The host turns a player's stages, the distance to the nearest Anklager, a spike
    /// and a judgement into one intensity and sends it to that player's machine only; that machine smooths it and
    /// draws the heartbeat, the whispers, the tension loop and the screen from it. Lengths are metres.
    /// </summary>
    internal static class AnklagerPresentationGuilt
    {
        /// <summary>Seconds between two host updates of every player.</summary>
        internal const float SendInterval = 0.25f;

        /// <summary>
        /// Seconds after which an unchanged state that is not quiet is sent again: well inside
        /// <see cref="SilenceSeconds"/>, so a hitch does not let a held judgement dip.
        /// </summary>
        internal const float KeepAliveSeconds = 0.5f;

        /// <summary>Seconds without a message after which the receiving machine lets the guilt fade.</summary>
        internal const float SilenceSeconds = 1.5f;

        internal static readonly float FullPresenceMetres = AnklagerUnits.Metres(1200f);
        internal static readonly float PresenceFalloffMetres = AnklagerUnits.Metres(3300f);
        internal const float PresenceFloor = 0.15f;

        /// <summary>The states in which an Anklager carries out a judgement: the judgement prelude and every charge.</summary>
        internal static bool CarriesJudgement(AnklagerState state) => state == AnklagerState.Judging || state == AnklagerState.Attacking;

        private static readonly float[] StageBase = { 0f, 0.16f, 0.40f, 0.66f, 0.88f };

        internal const float RiseRate = 0.8f;
        internal const float FallRate = 0.45f;
        internal const float JudgementRate = 2.5f;
        internal const float FlashFallRate = 0.75f;
        internal const float BeatFallRate = 3f;

        /// <summary>Below this on every one of intensity, judgement and flash nothing is drawn.</summary>
        internal const float ScreenFloor = 0.004f;

        internal const float HeartbeatThreshold = 0.12f;
        internal const float HeartbeatPostponeSeconds = 0.5f;
        internal const float WhisperThreshold = 0.45f;
        internal const int WhisperPitchMin = 80;
        internal const int WhisperPitchMax = 96;
        internal const float TensionThreshold = 0.3f;
        /// <summary>The loop stops once the smoothed intensity, before the personal scale, is under this.</summary>
        internal const float TensionStopBelow = 0.05f;
        internal const float TensionStartVolume = 0.01f;
        internal const float TensionRiseSeconds = 0.3f;
        internal const float TensionFallSeconds = 0.5f;
        internal const float RingThreshold = 0.2f;
        internal const float WhiteFloor = 0.003f;
        internal const float VignetteOverscan = 0.05f;

        /// <summary>The red, green and blue of the white overlay, 0 to 1.</summary>
        internal static readonly float[] WhiteColour = { 1f, 252f / 255f, 245f / 255f };

        /// <summary>The base intensity of a stage before distance.</summary>
        internal static float StageBaseOf(AnklagerStage stage)
        {
            int index = (int)stage;
            return index < StageBase.Length ? StageBase[index] : 0f;
        }

        /// <summary>1 within 22.9 m of the nearest Anklager, falling to 0.15 at 85.7 m and beyond.</summary>
        internal static float Presence(float nearestMetres)
        {
            if (nearestMetres < FullPresenceMetres)
                return 1f;

            return Math.Max(PresenceFloor, 1f - (nearestMetres - FullPresenceMetres) / PresenceFalloffMetres * 0.85f);
        }

        /// <summary>
        /// The host's intensity for one living player: the global stage scaled by presence, plus 0.06 per known
        /// stage, at least an active spike (0 when none), at least 0.75 + 0.25 × judgement while judged, times the
        /// host's guilt intensity setting, 0 to 1.
        /// </summary>
        internal static float HostIntensity(AnklagerStage stage, AnklagerStage known, float nearestMetres, float spike, bool judged, float judgement, float scale)
        {
            float intensity = StageBaseOf(stage) * (0.45f + 0.55f * Presence(nearestMetres));
            if (known > AnklagerStage.Peaceful)
                intensity += 0.06f * (int)known;
            intensity = Math.Max(intensity, spike);
            if (judged)
                intensity = Math.Max(intensity, 0.75f + 0.25f * judgement);
            return Clamp01(intensity * scale);
        }

        /// <summary>A spike that starts while one is active keeps the higher strength; the new length counts from now.</summary>
        internal static float SpikeAfter(float activeSpike, bool active, float amount)
        {
            return Math.Max(active ? activeSpike : 0f, amount);
        }

        /// <summary>0 to 1 in the original's eight-bit steps.</summary>
        internal static byte ToByte(float value)
        {
            return (byte)Math.Clamp((int)Math.Floor(Clamp01(value) * 255f + 0.5f), 0, 255);
        }

        /// <summary>The state as the wire carries it: intensity and judgement in 1/255 steps.</summary>
        internal static AnklagerGuiltState Quantized(in AnklagerGuiltState state)
        {
            return new AnklagerGuiltState(ToByte(state.Intensity) / 255f, state.Stage, state.KnownStage, ToByte(state.Judgement) / 255f, state.Paralysed);
        }

        /// <summary>Nothing for the receiver to show: no intensity, no judgement, not held.</summary>
        internal static bool IsQuiet(in AnklagerGuiltState state)
        {
            return ToByte(state.Intensity) == 0 && ToByte(state.Judgement) == 0 && !state.Paralysed;
        }

        internal static bool SameOnWire(in AnklagerGuiltState a, in AnklagerGuiltState b)
        {
            return ToByte(a.Intensity) == ToByte(b.Intensity)
                && a.Stage == b.Stage
                && a.KnownStage == b.KnownStage
                && ToByte(a.Judgement) == ToByte(b.Judgement)
                && a.Paralysed == b.Paralysed;
        }

        /// <summary>
        /// True when the host sends <paramref name="next"/>: it differs from what was last sent, a spike is active,
        /// or the receiver would otherwise time out. A quiet state goes once, then nothing until it changes.
        /// </summary>
        internal static bool ShouldSend(in AnklagerGuiltState next, in AnklagerGuiltState sent, float secondsSinceSent, bool spikeActive)
        {
            if (IsQuiet(next) && IsQuiet(sent))
                return false;

            return !SameOnWire(next, sent) || spikeActive || secondsSinceSent >= KeepAliveSeconds;
        }

        /// <summary>Moves toward the target by at most <paramref name="step"/>, never past it.</summary>
        internal static float Approach(float current, float target, float step)
        {
            return current < target ? Math.Min(current + step, target) : Math.Max(current - step, target);
        }

        /// <summary>The receiving machine's intensity: up at 0.8 a second, down at 0.45.</summary>
        internal static float SmoothIntensity(float current, float target, float dt)
        {
            return Approach(current, target, dt * (target > current ? RiseRate : FallRate));
        }

        internal static float SmoothJudgement(float current, float target, float dt) => Approach(current, target, dt * JudgementRate);

        internal static float FlashDecay(float flash, float dt) => Math.Max(0f, flash - dt * FlashFallRate);

        internal static float BeatDecay(float beat, float dt) => Math.Max(0f, beat - dt * BeatFallRate);

        /// <summary>
        /// What the local guilt reads as for other parts: the eased value while this machine's player lives and the
        /// effects run; 0 at once otherwise, before the effects have caught up.
        /// </summary>
        internal static float LocalIntensity(bool living, bool running, float eased) => living && running ? Clamp01(eased) : 0f;

        /// <summary>A received flash never lowers a brighter one.</summary>
        internal static float FlashAfter(float flash, float strength) => Clamp01(Math.Max(flash, strength));

        internal static bool RingPlays(bool ring, float strength) => ring && strength > RingThreshold;

        /// <summary>The ringing ears follow the personal strength; the flash itself does not.</summary>
        internal static float RingVolume(float strength, float personalScale) => Clamp01(strength * personalScale);

        internal static bool HeartbeatOn(float i, bool enabled) => enabled && i > HeartbeatThreshold;

        /// <summary>Seconds to the next beat: 60 to 150 beats a minute.</summary>
        internal static float HeartbeatInterval(float i) => 60f / (60f + 90f * i);

        internal static float HeartbeatPitch(float i) => (100f + LuaRound(10f * i)) / 100f;

        internal static float HeartbeatVolume(float i) => Clamp01(0.25f + 0.75f * i);

        internal static bool WhisperOn(float i, bool enabled) => enabled && i > WhisperThreshold;

        internal static float WhisperVolume(float i) => Math.Clamp(0.15f + 0.3f * i, 0f, 0.6f);

        /// <summary>Seconds to the next whisper; <paramref name="random01"/> picks within 9 to 20 seconds before the guilt term.</summary>
        internal static float WhisperDelay(float random01, float i) => (9f + 11f * random01) * (1.4f - i);

        internal static bool TensionOn(float i) => i > TensionThreshold;

        /// <summary>The loop's volume target from the personal intensity and the judgement before the personal scale.</summary>
        internal static float TensionTarget(float i, float judgement) => Clamp01((i - TensionThreshold) * 0.9f + judgement * 0.4f);

        /// <summary>One frame of a fade that is re-aimed every frame: the gap closes by dt over the fade's seconds.</summary>
        internal static float FadeStep(float current, float target, float fadeSeconds, float dt)
        {
            return current + (target - current) * Math.Min(1f, dt / fadeSeconds);
        }

        /// <summary>Vanilla fear the guilty player's character feels: the personal intensity once the heartbeat starts.</summary>
        internal static float FearLevel(float i) => i > HeartbeatThreshold ? Clamp01(i) : 0f;

        /// <summary>True when every one of intensity, judgement and flash is too small to draw.</summary>
        internal static bool ScreenIdle(float i, float j, float flash) => i < ScreenFloor && j < ScreenFloor && flash < ScreenFloor;

        // The screen, in the original's colour-modify terms. Pulse is the beat times the personal intensity.
        internal static float ColourAddRed(float pulse) => 0.01f * pulse;

        internal static float ColourAddBlue(float i) => 0.012f * i;

        internal static float Brightness(float i, float pulse, float j, float flash) => -0.1f * i - 0.04f * pulse + 0.55f * j * j + 0.85f * flash;

        internal static float Contrast(float i, float j) => 1f + 0.18f * i + 0.25f * j;

        internal static float Saturation(float i, float j, float flash) => Math.Max(0f, 1f - 0.62f * i - 0.7f * j - 0.9f * flash);

        internal static bool WarpOn(float i, float j, bool distortion) => distortion && (i > 0.25f || j > 0f);

        /// <summary>The warp's strength as a share of the screen.</summary>
        internal static float Refraction(float i, float j, float pulse) => 0.004f + 0.025f * Math.Max(i - 0.25f, 0f) + 0.035f * j + 0.01f * pulse;

        internal static bool MotionBlurOn(float i, bool distortion) => distortion && i > 0.6f;

        internal static float MotionBlurAmount(float i) => Math.Clamp((i - 0.6f) * 1.2f, 0f, 0.5f);

        internal static bool BloomOn(float flash, float j) => flash > 0.02f || j > 0.5f;

        internal static float BloomMultiply(float flash, float j) => Math.Min(1.4f * flash + 0.5f * j, 2f);

        /// <summary>The original's bloom darken: what is under it does not bloom.</summary>
        internal const float BloomDarken = 0.65f;

        internal static float VignetteAlpha(float i, float beat, float j, bool paralysed) => Clamp01(0.5f * i + 0.25f * beat * i + 0.35f * j + (paralysed ? 0.25f : 0f));

        internal static float WhiteAlpha(float flash, float j) => Clamp01(flash * 0.9f + j * j * j * 0.45f);

        // HDRP stand-ins for the original's colour modify, bloom and motion blur.

        /// <summary>
        /// The brightness offset as exposure: an offset added to a pixel at 0.25 scales it by 1 + 4 × offset, so the
        /// exposure is the log₂ of that, at most 3 stops either way.
        /// </summary>
        internal static float PostExposure(float brightness)
        {
            return Math.Clamp((float)Math.Log(Math.Max(0.125f, 1f + 4f * brightness), 2d), -3f, 3f);
        }

        /// <summary>HDRP contrast, −100 to 100: the original's multiplier above 1 in percent.</summary>
        internal static float ContrastPercent(float contrast) => Math.Clamp((contrast - 1f) * 100f, -100f, 100f);

        /// <summary>HDRP saturation, −100 (grey) to 0.</summary>
        internal static float SaturationPercent(float saturation) => Math.Clamp((saturation - 1f) * 100f, -100f, 0f);

        /// <summary>HDRP bloom intensity 0 to 1 from the original's multiplier 0 to 2.</summary>
        internal static float BloomIntensity(float multiply) => Clamp01(multiply * 0.5f);

        /// <summary>HDRP motion blur intensity 0 to 1 from the original's blend amount 0 to 0.5.</summary>
        internal static float MotionBlurIntensity(float amount) => Clamp01(amount * 2f);

        /// <summary>
        /// The HDRP lift (x, y, z, w) whose colour grading adds the original's red and blue in linear light. HDRP 14
        /// decodes the lift colour from sRGB, scales it by 0.15, removes its luminance and adds w; the grading then
        /// adds the result to every pixel. So the colour carries the additions and w gives their luminance back.
        /// </summary>
        internal static void Lift(float addRed, float addBlue, out float x, out float y, out float z, out float w)
        {
            x = LinearToSrgb(addRed / LiftScale);
            y = 0f;
            z = LinearToSrgb(addBlue / LiftScale);
            w = LumaRed * addRed + LumaBlue * addBlue;
        }

        /// <summary>HDRP's scale of the decoded lift colour.</summary>
        internal const float LiftScale = 0.15f;

        // HDRP's luminance weights (ColorUtils.Luminance).
        internal const float LumaRed = 0.2126729f;
        internal const float LumaBlue = 0.072175f;

        internal static float LinearToSrgb(float value)
        {
            return value <= 0.0031308f ? 12.92f * value : 1.055f * (float)Math.Pow(value, 1d / 2.4d) - 0.055f;
        }

        /// <summary>Lua's math.Round: halves go up.</summary>
        internal static float LuaRound(float value) => (float)Math.Floor(value + 0.5f);

        internal static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }
}

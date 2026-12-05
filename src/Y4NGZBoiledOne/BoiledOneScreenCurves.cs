using System;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// Time, distance, selective-red colour-grading and live 3D nightmare-vision curves of the
    /// haunted player's screen effects. Unity-free so regression tests verify every curve directly.
    /// </summary>
    internal static class BoiledOneScreenCurves
    {
        // Strobe and snap-back beat boundaries inside NightmareVisionSeconds (1.20 s).
        private const float InitialDarkEnd = 0.09f;
        private const float Strobe1Start = 0.34f;
        private const float Strobe1End = 0.41f;
        private const float Strobe2Start = 0.68f;
        private const float Strobe2End = 0.74f;
        private const float FinalBlinkStart = 0.96f;
        private const float FinalBlinkEnd = 1.03f;
        private const float VolumeHoldEnd = 1.00f;

        /// <summary>0 at or beyond the start distance, 1 at or inside the full distance, linear between.</summary>
        public static float ColourLossStrength(float distanceMetres)
        {
            if (!(distanceMetres < BoiledOneExhaustionTuning.ColourLossStartMetres))
                return 0f;
            if (distanceMetres <= BoiledOneExhaustionTuning.ColourLossFullMetres)
                return 1f;

            return (BoiledOneExhaustionTuning.ColourLossStartMetres - distanceMetres)
                / (BoiledOneExhaustionTuning.ColourLossStartMetres - BoiledOneExhaustionTuning.ColourLossFullMetres);
        }

        /// <summary>
        /// Applies the selective-red <c>ChannelMixer</c> matrix to a linear ACEScg colour. Neutral
        /// greys stay neutral (every row sums to 100%), crimson retains 96% linear red energy, and
        /// green/blue channels collapse toward grey.
        /// </summary>
        public static void ApplySelectiveRedChannelMixer(float r, float g, float b,
            out float rOut, out float gOut, out float bOut)
        {
            rOut = Math.Max(0f,
                (BoiledOneExhaustionTuning.ColourLossRedOutRedIn * 0.01f) * r
                + (BoiledOneExhaustionTuning.ColourLossRedOutGreenIn * 0.01f) * g
                + (BoiledOneExhaustionTuning.ColourLossRedOutBlueIn * 0.01f) * b);
            gOut = Math.Max(0f,
                (BoiledOneExhaustionTuning.ColourLossGreenOutRedIn * 0.01f) * r
                + (BoiledOneExhaustionTuning.ColourLossGreenOutGreenIn * 0.01f) * g
                + (BoiledOneExhaustionTuning.ColourLossGreenOutBlueIn * 0.01f) * b);
            bOut = Math.Max(0f,
                (BoiledOneExhaustionTuning.ColourLossBlueOutRedIn * 0.01f) * r
                + (BoiledOneExhaustionTuning.ColourLossBlueOutGreenIn * 0.01f) * g
                + (BoiledOneExhaustionTuning.ColourLossBlueOutBlueIn * 0.01f) * b);
        }

        /// <summary>
        /// Smoothly interpolates a <c>hueVsSat</c> target value from HDRP's neutral <c>0.5</c>
        /// (1x saturation) at weight 0 to <paramref name="targetSat"/> at weight 1. HDRP's
        /// <c>TextureCurveParameter</c> snaps binary on <c>Volume.weight &gt; 0</c>, so key values
        /// must blend explicitly as distance changes.
        /// </summary>
        public static float BlendHueSat(float targetSat, float weight)
        {
            if (float.IsNaN(weight) || weight <= 0f)
                return 0.5f;
            if (weight >= 1f)
                return targetSat;
            return 0.5f + (targetSat - 0.5f) * weight;
        }

        /// <summary>
        /// Evaluates the looping [0, 1] hue-vs-saturation curve used by HDRP <c>ColorCurves.hueVsSat</c>
        /// (0.5 = 1x neutral saturation, 0 = monochrome, 1 = 2x saturation). Preserves vivid crimson
        /// near hue 0 / 1 while draining yellow, green, cyan, blue and violet to bleak grey.
        /// </summary>
        public static float SelectiveRedHueSat(float hue01, float redSat, float shoulderSat, float nonRedSat)
        {
            if (float.IsNaN(hue01))
                return nonRedSat;

            float h = hue01 - (float)Math.Floor(hue01);
            float distFromRed = Math.Min(h, 1f - h);
            if (distFromRed <= 0.055f)
            {
                float t = distFromRed / 0.055f;
                return redSat + (shoulderSat - redSat) * t;
            }

            if (distFromRed <= 0.11f)
            {
                float t = (distFromRed - 0.055f) / (0.11f - 0.055f);
                return shoulderSat + (nonRedSat - shoulderSat) * t;
            }

            return nonRedSat;
        }

        /// <summary>
        /// Evaluates the full selective-red colour-loss grade (post-exposure darkening, selective-red
        /// channel mixer, balanced gain, and hue-vs-saturation desaturation) on a linear colour.
        /// </summary>
        public static void ApplySelectiveRedGrade(float r, float g, float b,
            out float rOut, out float gOut, out float bOut)
        {
            float exposureScale = 1f - BoiledOneExhaustionTuning.ColourLossDarken;
            ApplySelectiveRedChannelMixer(r * exposureScale, g * exposureScale, b * exposureScale,
                out float mr, out float mg, out float mb);

            mr *= BoiledOneExhaustionTuning.ColourLossRedGain;
            mg *= BoiledOneExhaustionTuning.ColourLossNeutralGain;
            mb *= BoiledOneExhaustionTuning.ColourLossNeutralGain;

            RgbToHsv(mr, mg, mb, out float h, out float s, out float v);
            float curveVal = SelectiveRedHueSat(h,
                BoiledOneExhaustionTuning.ColourLossRedHueSat,
                BoiledOneExhaustionTuning.ColourLossRedShoulderHueSat,
                BoiledOneExhaustionTuning.ColourLossNonRedHueSat);
            float satMultiplier = Math.Max(0f, curveVal * 2f);
            float gradedSat = Math.Min(1f, s * satMultiplier);
            HsvToRgb(h, gradedSat, v, out rOut, out gOut, out bOut);
        }

        /// <summary>HSV saturation (0..1) of a linear RGB colour converted to display sRGB.</summary>
        public static float DisplaySaturation(float r, float g, float b)
        {
            float sr = (float)Math.Pow(Math.Max(0f, Math.Min(1f, r)), 1.0 / 2.2);
            float sg = (float)Math.Pow(Math.Max(0f, Math.Min(1f, g)), 1.0 / 2.2);
            float sb = (float)Math.Pow(Math.Max(0f, Math.Min(1f, b)), 1.0 / 2.2);
            float max = Math.Max(sr, Math.Max(sg, sb));
            float min = Math.Min(sr, Math.Min(sg, sb));
            return max > 1e-5f ? (max - min) / max : 0f;
        }

        /// <summary>True while the live 3D nightmare vision is running.</summary>
        public static bool NightmareActive(float secondsSinceStart)
            => secondsSinceStart >= 0f && secondsSinceStart < BoiledOneExhaustionTuning.NightmareVisionSeconds;

        /// <summary>
        /// Weight (0..1) of the stark nightmare HDRP post-process volume: full strength across the
        /// strobe reveals, then snapping cleanly back to 0 so normal vision lands on the exact 3D pose.
        /// </summary>
        public static float NightmareVolumeWeight(float secondsSinceStart)
        {
            if (!NightmareActive(secondsSinceStart))
                return 0f;
            if (secondsSinceStart <= VolumeHoldEnd)
                return 1f;

            float tail = BoiledOneExhaustionTuning.NightmareVisionSeconds - VolumeHoldEnd;
            return Math.Max(0f, (BoiledOneExhaustionTuning.NightmareVisionSeconds - secondsSinceStart) / tail);
        }

        /// <summary>
        /// Alpha (0..1) of the brief black strobe beats during the live 3D nightmare vision. Zero
        /// throughout every live 3D reveal window so the room and Boiled One remain unobstructed.
        /// </summary>
        public static float NightmareStrobeBlackAlpha(float secondsSinceStart)
        {
            if (!NightmareActive(secondsSinceStart))
                return 0f;
            if (secondsSinceStart < InitialDarkEnd)
                return 0.92f;
            if (secondsSinceStart >= Strobe1Start && secondsSinceStart < Strobe1End)
                return 0.88f;
            if (secondsSinceStart >= Strobe2Start && secondsSinceStart < Strobe2End)
                return 0.82f;
            if (secondsSinceStart >= FinalBlinkStart && secondsSinceStart < FinalBlinkEnd)
                return 0.72f;
            return 0f;
        }

        /// <summary>
        /// Alpha (0..0.22) of the subtle ghost face-flicker pulse from <c>screenvis</c>. Fires only
        /// during the two brief mid-strobe black beats so it never obscures Boiled One's 3D silhouette.
        /// </summary>
        public static float NightmareFaceFlickerAlpha(float secondsSinceStart)
        {
            if (!NightmareActive(secondsSinceStart))
                return 0f;
            if (secondsSinceStart >= Strobe1Start && secondsSinceStart < Strobe1End)
                return BoiledOneExhaustionTuning.NightmareFaceFlickerMaxAlpha;
            if (secondsSinceStart >= Strobe2Start && secondsSinceStart < Strobe2End)
                return BoiledOneExhaustionTuning.NightmareFaceFlickerMaxAlpha * 0.82f;
            return 0f;
        }

        /// <summary>
        /// Which <c>screenvis</c> frame (0..19) to pulse during a face-flicker beat, or -1 outside one.
        /// </summary>
        public static int NightmareFaceFrameIndex(float secondsSinceStart, int startOffset)
        {
            if (NightmareFaceFlickerAlpha(secondsSinceStart) <= 0f)
                return -1;

            int step = (int)(secondsSinceStart / BoiledOneExhaustionTuning.ScareFrameSeconds);
            int count = BoiledOneExhaustionTuning.ScareFrameCount;
            int offset = ((startOffset % count) + count) % count;
            return (offset + step) % count;
        }

        /// <summary>
        /// Intensity scale (0..1) for the temporary target-only rim light near Boiled One during the
        /// live 3D reveal windows, dropping to 0 on dark strobe beats and tapering out on snap-back.
        /// </summary>
        public static float NightmareLightFactor(float secondsSinceStart)
        {
            if (!NightmareActive(secondsSinceStart))
                return 0f;
            if (NightmareStrobeBlackAlpha(secondsSinceStart) > 0f)
                return 0f;
            if (secondsSinceStart < FinalBlinkEnd)
                return 1f;

            float tail = BoiledOneExhaustionTuning.NightmareVisionSeconds - FinalBlinkEnd;
            return Math.Max(0f, (BoiledOneExhaustionTuning.NightmareVisionSeconds - secondsSinceStart) / tail);
        }

        /// <summary>
        /// 0..1: rises linearly over the rise time, falls linearly over the same time, 0 after.
        /// Renderers multiply it by their own maximum.
        /// </summary>
        public static float SmearAmount(float secondsSinceStart)
        {
            float rise = BoiledOneExhaustionTuning.SmearRiseSeconds;
            if (!(secondsSinceStart > 0f) || secondsSinceStart >= 2f * rise)
                return 0f;

            return secondsSinceStart <= rise
                ? secondsSinceStart / rise
                : (2f * rise - secondsSinceStart) / rise;
        }

        /// <summary>The dim overlay's alpha: the full alpha at the start, linear to 0 over the dim time, 0 after.</summary>
        public static float DimAlpha(float secondsSinceStart)
        {
            if (!(secondsSinceStart < BoiledOneExhaustionTuning.DimSeconds))
                return 0f;

            float elapsed = Math.Max(0f, secondsSinceStart);
            return BoiledOneExhaustionTuning.DimAlpha * (1f - elapsed / BoiledOneExhaustionTuning.DimSeconds);
        }

        /// <summary>True while the D25 disappearance glitch-blink is active over [0, VanishBlinkSeconds).</summary>
        public static bool VanishBlinkActive(float secondsSinceStart)
            => secondsSinceStart >= 0f && secondsSinceStart < BoiledOneExhaustionTuning.VanishBlinkSeconds;

        /// <summary>True at and after the D25 blink peak (~0.10 s), when Boiled One's mesh must hide.</summary>
        public static bool VanishShouldHideMesh(float secondsSinceStart)
            => secondsSinceStart >= BoiledOneExhaustionTuning.VanishHidePeakSeconds;

        /// <summary>
        /// Alpha (0..1) of the deep crimson-black blink backdrop during the D25 disappearance glitch:
        /// crisp black/crimson blink on [0.00, 0.06), held behind the 3-frame PNG flash on [0.06, 0.22),
        /// then snapping cleanly back to 0 over [0.22, 0.32).
        /// </summary>
        public static float VanishBackdropAlpha(float secondsSinceStart)
        {
            if (!VanishBlinkActive(secondsSinceStart))
                return 0f;
            if (secondsSinceStart < BoiledOneExhaustionTuning.VanishGlitchStartSeconds)
                return 0.94f;
            if (secondsSinceStart < BoiledOneExhaustionTuning.VanishGlitchEndSeconds)
                return 0.92f;

            float tail = BoiledOneExhaustionTuning.VanishBlinkSeconds - BoiledOneExhaustionTuning.VanishGlitchEndSeconds;
            return Math.Max(0f, 0.85f * (BoiledOneExhaustionTuning.VanishBlinkSeconds - secondsSinceStart) / tail);
        }

        /// <summary>
        /// Which of the 3 vanish glitch frames (0..2) to show during [0.06, 0.22), or -1 outside that window.
        /// Slot 0 = looming face (screenvis), Slot 1 = static silhouette (screenvis3), Slot 2 = dissolving silhouette (screenvis3).
        /// </summary>
        public static int VanishGlitchFrameSlot(float secondsSinceStart)
        {
            if (!(secondsSinceStart >= BoiledOneExhaustionTuning.VanishGlitchStartSeconds)
                || secondsSinceStart >= BoiledOneExhaustionTuning.VanishGlitchEndSeconds)
            {
                return -1;
            }

            float span = BoiledOneExhaustionTuning.VanishGlitchEndSeconds - BoiledOneExhaustionTuning.VanishGlitchStartSeconds;
            float frameLen = span / BoiledOneExhaustionTuning.VanishGlitchFrameCount;
            int slot = (int)((secondsSinceStart - BoiledOneExhaustionTuning.VanishGlitchStartSeconds) / frameLen);
            return Math.Min(BoiledOneExhaustionTuning.VanishGlitchFrameCount - 1, Math.Max(0, slot));
        }

        /// <summary>Alpha (0..1) of the crimson-tinted glitch PNG frame during the D25 vanish blink.</summary>
        public static float VanishGlitchAlpha(float secondsSinceStart)
        {
            switch (VanishGlitchFrameSlot(secondsSinceStart))
            {
                case 0: return 0.88f;
                case 1: return 0.92f;
                case 2: return 0.78f;
                default: return 0f;
            }
        }

        /// <summary>Volume envelope (0..VanishAudioVolume) of the clipped vanish distortion cue.</summary>
        public static float VanishAudioEnvelope(float secondsSinceStart)
        {
            if (!(secondsSinceStart >= 0f) || secondsSinceStart >= BoiledOneExhaustionTuning.VanishAudioStopSeconds)
                return 0f;
            const float fadeStart = 0.16f;
            if (secondsSinceStart <= fadeStart)
                return BoiledOneExhaustionTuning.VanishAudioVolume;

            float tail = BoiledOneExhaustionTuning.VanishAudioStopSeconds - fadeStart;
            return Math.Max(0f, BoiledOneExhaustionTuning.VanishAudioVolume
                * (BoiledOneExhaustionTuning.VanishAudioStopSeconds - secondsSinceStart) / tail);
        }

        /// <summary>
        /// D26 proximity approach danger strength (0..1): 0 at or beyond 4.2 m (or NaN), smoothly and
        /// monotonically accelerating to 1 at or inside the 1.7145 m proximity kill radius.
        /// </summary>
        public static float ProximityDangerStrength(float distanceMetres)
        {
            if (!(distanceMetres < BoiledOneExhaustionTuning.ProximityDangerStartMetres))
                return 0f;
            if (distanceMetres <= BoiledOneExhaustionTuning.ProximityDangerFullMetres)
                return 1f;

            float t = (BoiledOneExhaustionTuning.ProximityDangerStartMetres - distanceMetres)
                / (BoiledOneExhaustionTuning.ProximityDangerStartMetres - BoiledOneExhaustionTuning.ProximityDangerFullMetres);
            return t * (0.35f + 0.65f * t);
        }

        /// <summary>Subtle pulsing crimson screen-edge wash alpha during close proximity approach.</summary>
        public static float ProximityEdgeFlickerAlpha(float strength, float timeSeconds)
        {
            if (!(strength > 0f))
                return 0f;

            float s = Math.Min(1f, strength);
            float pulse = 0.55f + 0.45f * (float)Math.Sin(timeSeconds * (12.0 + 18.0 * s));
            return s * s * BoiledOneExhaustionTuning.ProximityEdgeFlickerMaxAlpha * pulse;
        }

        /// <summary>Brief rapid micro-glitch ghost alpha when critically close (strength &gt; 0.55).</summary>
        public static float ProximityGhostFlickerAlpha(float strength, float timeSeconds)
        {
            if (!(strength > 0.55f))
                return 0f;

            float ramp = Math.Min(1f, (strength - 0.55f) / 0.45f);
            double cycles = timeSeconds * (6.0 + 6.0 * ramp);
            double phase = cycles - Math.Floor(cycles);
            return phase < 0.22 ? ramp * BoiledOneExhaustionTuning.ProximityGhostFlickerMaxAlpha : 0f;
        }

        /// <summary>Rising vanilla fear level (0 when far, 0.25..0.80 as distance approaches proximity kill).</summary>
        public static float ProximityFearLevel(float strength)
        {
            if (!(strength > 0.05f))
                return 0f;

            float s = Math.Min(1f, strength);
            return BoiledOneExhaustionTuning.FearProximityMin
                + (BoiledOneExhaustionTuning.FearProximityMax - BoiledOneExhaustionTuning.FearProximityMin) * s;
        }

        /// <summary>Crimson-black warning flash alpha during Stage 4's brief reckoning lead-in.</summary>
        public static float ReckoningFlashAlpha(float secondsSinceStart)
        {
            float duration = BoiledOneExhaustionTuning.Stage4ReckoningLeadSeconds;
            if (!(secondsSinceStart >= 0f) || secondsSinceStart >= duration)
                return 0f;

            const float dipTime = 0.22f;
            if (secondsSinceStart <= dipTime)
            {
                float t = secondsSinceStart / dipTime;
                return 0.70f - 0.45f * t;
            }

            float rise = (secondsSinceStart - dipTime) / (duration - dipTime);
            return 0.25f + 0.45f * rise;
        }

        private static void RgbToHsv(float r, float g, float b, out float h, out float s, out float v)
        {
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float delta = max - min;
            v = max;
            s = max > 1e-6f ? delta / max : 0f;
            if (delta <= 1e-6f)
            {
                h = 0f;
                return;
            }

            if (max == r)
                h = ((g - b) / delta) % 6f;
            else if (max == g)
                h = (b - r) / delta + 2f;
            else
                h = (r - g) / delta + 4f;

            h /= 6f;
            if (h < 0f)
                h += 1f;
        }

        private static void HsvToRgb(float h, float s, float v, out float r, out float g, out float b)
        {
            if (s <= 1e-6f)
            {
                r = g = b = v;
                return;
            }

            float sector = (h - (float)Math.Floor(h)) * 6f;
            int i = (int)Math.Floor(sector);
            float f = sector - i;
            float p = v * (1f - s);
            float q = v * (1f - s * f);
            float t = v * (1f - s * (1f - f));
            switch (i % 6)
            {
                case 0: r = v; g = t; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = t; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }
        }
    }
}

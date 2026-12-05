using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// How every machine draws the Anklager from its snapshot: the teleport fade, the head's glow, the head light,
    /// the halo and the charge core. <c>g</c> is the rendered glow, 0 to 1.25; <c>li</c> the player's own light
    /// setting; <c>body</c> how many times the original's size the body is built (<see cref="BodyScale"/>).
    /// Lengths are metres. Sizes attached to the body take <c>body</c>; world distances do not.
    /// </summary>
    internal static class AnklagerPresentationGlow
    {
        /// <summary>The longest frame the smoothing and the tracking take, in seconds.</summary>
        internal const float MaxFrameSeconds = 0.1f;

        /// <summary>The fade moves 1 in 0.4 seconds.</summary>
        internal const float FadeRate = 1f / 0.4f;

        /// <summary>Below this fade the body is hidden; at or above it the body is drawn.</summary>
        internal const float FadeShownFrom = 0.5f;

        internal const float GlowSmoothing = 8f;
        internal const float MaxRenderGlow = 1.25f;

        /// <summary>The emission's red, green and blue before the glow scale, 0 to 1.</summary>
        internal static readonly float[] EmissionTint = { 1f, 0.93f, 0.80f };
        internal static readonly float[] HeadLightColour = { 1f, 238f / 255f, 212f / 255f };
        internal static readonly float[] HaloColour = { 1f, 236f / 255f, 205f / 255f };
        internal static readonly float[] CoreColour = { 1f, 250f / 255f, 240f / 255f };

        /// <summary>HDRP lumens for one unit of the original's dynamic light brightness.</summary>
        internal const float LumensPerBrightness = 200f;

        /// <summary>The original model's bind height (S1, docs/anklager/assets.md): the body's height at a body scale of 1.</summary>
        internal const float SourceBindHeightMetres = 1.813f;

        /// <summary>The body's scale against the original: its bind height over the original's; 1 when it is not known.</summary>
        internal static float BodyScale(float bindHeightMetres) => bindHeightMetres > 0f ? bindHeightMetres / SourceBindHeightMetres : 1f;

        internal static float FrameSeconds(float dt) => Math.Clamp(dt, 0f, MaxFrameSeconds);

        internal static float FadeStep(float current, float target, float dt) => AnklagerPresentationGuilt.Approach(current, target, dt * FadeRate);

        internal static bool BodyShown(float fade) => fade >= FadeShownFrom;

        /// <summary>The glow aimed at: the snapshot's, and while attacking at least 0.35 + 0.65 × the charge's progress.</summary>
        internal static float Target(float glow, bool attacking, float chargeProgress)
        {
            return attacking ? Math.Max(glow, 0.35f + 0.65f * chargeProgress) : glow;
        }

        internal static float Smooth(float current, float target, float dt)
        {
            return current + (target - current) * (1f - (float)Math.Exp(-GlowSmoothing * dt));
        }

        /// <summary>A slow breath, a flicker while enraged or judging, a shiver while attacking.</summary>
        internal static float Pulse(float time, bool enragedOrJudging, bool attacking)
        {
            float pulse = 0.07f * (float)Math.Sin(time * 1.7f);
            if (enragedOrJudging)
                pulse += 0.12f * (float)Math.Sin(time * 11f) * (float)Math.Sin(time * 3.1f);
            if (attacking)
                pulse += 0.08f * (float)Math.Sin(time * 23f);
            return pulse;
        }

        internal static float Render(float smoothed, float pulse, float fade)
        {
            return Math.Clamp(smoothed * (1f + pulse), 0f, MaxRenderGlow) * fade;
        }

        /// <summary>The emission tint's scale: (0.04 + 1.7 g) × li; a faint glow stays at g = 0.</summary>
        internal static float EmissionScale(float g, float li) => (0.04f + 1.7f * g) * li;

        internal static bool HeadLightOn(float g, float li, bool lightsEnabled) => lightsEnabled && li > 0f && g > 0.04f;

        /// <summary>The head light's brightness in the original's terms.</summary>
        internal static float HeadLightBrightness(float g, float li) => (0.4f + 4.5f * g) * li;

        internal static float HeadLightRange(float g, float li, float body) => AnklagerUnits.Metres((120f + 760f * g) * Math.Min(li, 1.5f)) * body;

        /// <summary>The halo shows above 0.02 whatever the lights switch says.</summary>
        internal static bool HaloOn(float g) => g > 0.02f;

        internal static float HaloSide(float g, float li, float body)
        {
            float light = Math.Min(li, 1.5f);
            return AnklagerUnits.Metres(1.6f * (24f + 90f * g) * Math.Max(light, 0.3f)) * body;
        }

        internal static float HaloAlpha(float g, float li) => Math.Clamp(110f * g * Math.Min(li, 1.5f), 0f, 255f) / 255f;

        internal static bool CoreOn(float chargeProgress) => chargeProgress > 0f;

        internal static float CoreSide(float chargeProgress, float body) => AnklagerUnits.Metres(10f + 60f * chargeProgress * chargeProgress) * body;

        /// <summary>How far ahead of <c>head_glow</c> the core sits: 10 units.</summary>
        internal static float CoreForward(float body) => AnklagerUnits.Metres(10f) * body;

        internal static float CoreAlpha(float chargeProgress) => AnklagerPresentationGuilt.Clamp01(chargeProgress);

        internal static float Lumens(float brightness) => brightness * LumensPerBrightness;
    }
}

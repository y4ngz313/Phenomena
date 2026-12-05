using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The five bursts of light every machine draws, and the screen shake a blast adds. <c>p</c> is the burst's
    /// age over its length, 0 to 1; <c>q</c> the scale the host sent. Lengths are metres.
    /// </summary>
    internal static class AnklagerPresentationBursts
    {
        // By AnklagerBurst: teleport out, teleport in, blast, rebuke, death.
        private static readonly float[] Seconds = { 0.5f, 0.6f, 1f, 0.45f, 1.6f };
        private static readonly float[] SizeUnits = { 300f, 380f, 1400f, 500f, 900f };
        private static readonly float[] Brightness = { 3f, 4f, 9f, 5f, 7f };

        /// <summary>The light's red, green and blue, 0 to 1.</summary>
        internal static readonly float[] LightColour = { 1f, 242f / 255f, 220f / 255f };

        /// <summary>The sprite's red, green and blue, 0 to 1.</summary>
        internal static readonly float[] SpriteColour = { 1f, 245f / 255f, 225f / 255f };

        /// <summary>A blast burst at this scale or more shakes as Divine Judgement's.</summary>
        internal const float JudgementShakeFrom = 1.3f;

        internal const float QuickShakeAmplitude = 8f;
        internal const float JudgementShakeAmplitude = 14f;

        /// <summary>The spawn's teleport-in burst is smaller than a teleport's.</summary>
        internal const float ArrivalScale = 0.8f;

        /// <summary>The light never goes below this share of its brightness, whatever the light setting.</summary>
        internal const float LightSettingFloor = 0.2f;

        internal static bool IsKnown(AnklagerBurst kind) => (int)kind < Seconds.Length;

        /// <summary>A burst with a scale of 0 or less shows nothing.</summary>
        internal static bool Shows(AnklagerBurst kind, float scale) => IsKnown(kind) && scale > 0f;

        internal static float Duration(AnklagerBurst kind) => Seconds[(int)kind];

        internal static float Progress(AnklagerBurst kind, float age) => age / Duration(kind);

        /// <summary>The light's brightness in the original's terms: base × q × (1 − p)² × the light setting, at least 0.2 of it.</summary>
        internal static float LightBrightness(AnklagerBurst kind, float scale, float p, float lightIntensity)
        {
            float fade = 1f - p;
            return Brightness[(int)kind] * scale * fade * fade * Math.Max(lightIntensity, LightSettingFloor);
        }

        /// <summary>The light's radius: it widens from 0.6 to 1 of size × q over the burst.</summary>
        internal static float LightRadius(AnklagerBurst kind, float scale, float p)
        {
            return AnklagerUnits.Metres(SizeUnits[(int)kind] * scale * (0.6f + 0.4f * p));
        }

        /// <summary>
        /// The kinds the Anklager sends from its own head: their sprite belongs to the body and takes its scale.
        /// The death burst sits on the judged actor, and every burst's light reaches into the world, so both stay at
        /// the original's size.
        /// </summary>
        internal static bool FollowsBody(AnklagerBurst kind) => kind != AnklagerBurst.Death;

        /// <summary>The glow sprite's side: a quarter of the size (a blast's 0.35), growing from half to 1.5 times.</summary>
        internal static float SpriteSide(AnklagerBurst kind, float scale, float p, float body)
        {
            float share = kind == AnklagerBurst.Blast ? 0.35f : 0.25f;
            float side = AnklagerUnits.Metres(SizeUnits[(int)kind] * scale * share * (0.5f + p));
            return FollowsBody(kind) ? side * body : side;
        }

        internal static float SpriteAlpha(float p) => p >= 1f ? 0f : (float)Math.Pow(1f - p, 1.5d);

        /// <summary>
        /// The shake a blast burst gives a player <paramref name="distance"/> metres away: the amplitude (8, or 14
        /// for Divine Judgement) falling to 0 at <paramref name="range"/>; 0 for every other burst.
        /// </summary>
        internal static float ShakeAmplitude(AnklagerBurst kind, float scale, float distance, float range)
        {
            if (kind != AnklagerBurst.Blast || range <= 0f || distance >= range)
                return 0f;

            float amplitude = scale >= JudgementShakeFrom ? JudgementShakeAmplitude : QuickShakeAmplitude;
            return amplitude * (1f - distance / range);
        }

        /// <summary>The vanilla shake for an amplitude: 3 very strong, 1 big, 0 small, −1 none (the values of ScreenShakeType).</summary>
        internal static int VanillaShake(float amplitude)
        {
            if (amplitude >= 10f)
                return 3;
            if (amplitude >= 5f)
                return 1;
            return amplitude >= 1f ? 0 : -1;
        }
    }
}

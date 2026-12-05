using System;

namespace Y4NGZAnklager
{
    /// <summary>The Anklagers that could heal one player, as <see cref="AnklagerFavorLedger.NearestHealer{T}"/> asks about them.</summary>
    internal interface IAnklagerHealerCandidates
    {
        int Count { get; }

        /// <summary>Metres from the candidate's feet to the player's.</summary>
        float Distance(int index);

        bool Sees(int index);
    }

    /// <summary>
    /// The bless every machine draws for 1.4 s after a heal: a beam from the Anklager's head to the player's centre
    /// and a glow on the player. Both fade in and out together. Sizes are in metres; colours are 0 to 1.
    /// </summary>
    internal static class AnklagerFavorBless
    {
        internal const float DurationSeconds = 1.4f;
        /// <summary>The bless sound's volume at the Anklager.</summary>
        internal const float SoundVolume = 0.7f;
        /// <summary>The bless sound when a player becomes liked or cherished: quieter and higher.</summary>
        internal const float TierSoundVolume = 0.35f;
        internal const float TierSoundPitch = 1.12f;
        /// <summary>The glow the head rises to at a heal.</summary>
        internal const float Glow = 0.3f;
        /// <summary>How long the Anklager looks at the player it healed.</summary>
        internal const float GlanceSeconds = 2.5f;

        internal const float BeamRed = 1f;
        internal const float BeamGreen = 240f / 255f;
        internal const float BeamBlue = 200f / 255f;
        internal const float SpriteRed = 220f / 255f;
        internal const float SpriteGreen = 1f;
        internal const float SpriteBlue = 200f / 255f;

        private const float PeakAlpha = 200f / 255f;

        /// <summary>0 at the heal, 1 when the bless is over; past 1 it is drawn no more.</summary>
        internal static float Progress(float age) => age / DurationSeconds;

        /// <summary>13 units at the start, narrowing to 3.</summary>
        internal static float BeamWidth(float progress) => AnklagerUnits.Metres(10f * (1f - progress) + 3f);

        /// <summary>The glow's side: 30 units at the start, growing to 90.</summary>
        internal static float SpriteSize(float progress) => AnklagerUnits.Metres(60f * (0.5f + progress));

        /// <summary>Beam and glow fade in and out along a half sine, at most 200 of 255.</summary>
        internal static float Alpha(float progress) => PeakAlpha * (float)Math.Sin(Math.PI * progress);
    }
}

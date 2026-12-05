using System;

namespace Y4NGZAnklager
{
    /// <summary>The watcher's source of chance, so a test can fix every roll.</summary>
    internal interface IAnklagerWatcherDice
    {
        /// <summary>At least 0 and below 1.</summary>
        float Next();
    }

    internal static class AnklagerWatcherDice
    {
        internal static float Range(this IAnklagerWatcherDice dice, float min, float max) => min + (max - min) * dice.Next();

        /// <summary>
        /// The original rolls <paramref name="perPass"/> once per pass of its behaviour loop
        /// (<see cref="AnklagerWatcherTuning.PassSeconds"/>); this rolls the same chance spread over
        /// <paramref name="dt"/> seconds.
        /// </summary>
        internal static bool Chance(this IAnklagerWatcherDice dice, float perPass, float dt)
        {
            if (dt <= 0f || perPass <= 0f)
                return false;

            double chance = 1.0 - Math.Pow(1.0 - Math.Min(perPass, 1f), dt / AnklagerWatcherTuning.PassSeconds);
            return dice.Next() < chance;
        }
    }

    /// <summary>The game's dice: <see cref="System.Random"/>, one per Anklager.</summary>
    internal sealed class AnklagerWatcherRandomDice : IAnklagerWatcherDice
    {
        // The largest float below 1: a double just under 1 rounds up to 1 as a float.
        private const float BelowOne = 0.99999994f;
        private readonly Random _random = new Random();

        public float Next() => Math.Min((float)_random.NextDouble(), BelowOne);
    }
}

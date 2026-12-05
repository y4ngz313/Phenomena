namespace Y4NGZLocust
{
    /// <summary>
    /// The headroom decision at one probe sample. It crouches wherever the space between its crouched height and its
    /// standing height is blocked. Clutter lower than its crouched height, with free space above it, does not make it
    /// crouch.
    /// </summary>
    internal static class HuntHeadroom
    {
        /// <summary>
        /// The index of the first of the first <paramref name="count"/> obstacle spans [<paramref name="bottoms"/>[i],
        /// <paramref name="tops"/>[i]] (world heights) that reaches into the band from <see cref="HuntBody.CrouchHeight"/>
        /// to <see cref="HuntBody.StandClearance"/> above <paramref name="floor"/>, the sample's own floor height, or -1
        /// when none does. A span that ends exactly at the crouched height, or starts exactly at the standing clearance,
        /// is outside it.
        /// </summary>
        internal static int FirstLowSpan(in HuntBody body, float floor, float[] bottoms, float[] tops, int count)
        {
            float bandBottom = floor + body.CrouchHeight;
            float bandTop = floor + body.StandClearance;
            for (int i = 0; i < count; i++)
            {
                if (bottoms[i] < bandTop && tops[i] > bandBottom)
                    return i;
            }
            return -1;
        }
    }
}

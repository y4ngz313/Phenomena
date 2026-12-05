using UnityEngine;

namespace Y4NGZLocust.Broadcast
{
    // The TV's static: grey noise frames with darker scanlines and a quiet hiss loop, baked once per
    // process. HideAndDontSave keeps UnloadUnusedAssets from freeing them between rounds; nothing
    // destroys them.
    internal static class StaticNoise
    {
        private const int FrameWidth = 128;
        private const int FrameHeight = 96;
        private const int HissFrequency = 22050;
        private const int HissSamples = HissFrequency * 2;
        private const float HissAmplitude = 0.18f;

        private static Texture2D[] s_frames;
        private static AudioClip s_hiss;

        internal static Texture2D[] Frames => s_frames ?? (s_frames = BakeFrames());

        internal static AudioClip Hiss => s_hiss != null ? s_hiss : (s_hiss = BakeHiss());

        private static Texture2D[] BakeFrames()
        {
            var frames = new Texture2D[BroadcastRules.StaticFrameCount];
            var pixels = new Color32[FrameWidth * FrameHeight];
            uint noise = 0x9E3779B9u;
            for (int frame = 0; frame < frames.Length; frame++)
            {
                int index = 0;
                for (int y = 0; y < FrameHeight; y++)
                {
                    bool scanline = (y & 3) == 0;
                    for (int x = 0; x < FrameWidth; x++)
                    {
                        noise = Next(noise);
                        byte brightness = (byte)(24 + (noise & 0xD7u));
                        if (scanline)
                            brightness = (byte)(brightness / 2);
                        pixels[index++] = new Color32(brightness, brightness, brightness, 255);
                    }
                }

                var texture = new Texture2D(FrameWidth, FrameHeight, TextureFormat.RGBA32, false)
                {
                    name = "LocustTVStatic" + frame,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                frames[frame] = texture;
            }

            return frames;
        }

        // Two seconds of mono white noise through a one-pole low-pass, so it hisses rather than crackles.
        private static AudioClip BakeHiss()
        {
            var samples = new float[HissSamples];
            uint noise = 0x2545F491u;
            float smoothed = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                noise = Next(noise);
                float white = noise / (float)uint.MaxValue * 2f - 1f;
                smoothed += 0.5f * (white - smoothed);
                samples[i] = smoothed * HissAmplitude;
            }

            AudioClip clip = AudioClip.Create("LocustTVHiss", HissSamples, 1, HissFrequency, false);
            clip.SetData(samples, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        private static uint Next(uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
    }
}

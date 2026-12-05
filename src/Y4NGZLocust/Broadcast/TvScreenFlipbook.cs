using System;

namespace Y4NGZLocust.Broadcast
{
    /// <summary>
    /// The Locust's 4 diegetic animated TV stages (#648 D22/D23):
    /// Static (0-25% + boot), EmptyRoom (25-55%), BackToWall (55-85%), HittingGlass (85-100% + active emergence).
    /// </summary>
    internal enum TvScreenStage : byte
    {
        Static = 0,
        EmptyRoom = 1,
        BackToWall = 2,
        HittingGlass = 3,
    }

    /// <summary>
    /// Value-type evaluation of one animated flipbook frame and its Unity _UnlitColorMap_ST UV transform.
    /// Zero heap allocations.
    /// </summary>
    internal readonly struct TvFlipbookSample : IEquatable<TvFlipbookSample>
    {
        internal readonly TvScreenStage Stage;
        internal readonly int FrameIndex;
        internal readonly float ScaleX;
        internal readonly float ScaleY;
        internal readonly float OffsetX;
        internal readonly float OffsetY;

        internal TvFlipbookSample(TvScreenStage stage, int frameIndex, float scaleX, float scaleY, float offsetX, float offsetY)
        {
            Stage = stage;
            FrameIndex = frameIndex;
            ScaleX = scaleX;
            ScaleY = scaleY;
            OffsetX = offsetX;
            OffsetY = offsetY;
        }

        public bool Equals(TvFlipbookSample other) =>
            Stage == other.Stage
            && FrameIndex == other.FrameIndex
            && ScaleX.Equals(other.ScaleX)
            && ScaleY.Equals(other.ScaleY)
            && OffsetX.Equals(other.OffsetX)
            && OffsetY.Equals(other.OffsetY);

        public override bool Equals(object obj) => obj is TvFlipbookSample other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Stage;
                hash = (hash * 397) ^ FrameIndex;
                hash = (hash * 397) ^ ScaleX.GetHashCode();
                hash = (hash * 397) ^ ScaleY.GetHashCode();
                hash = (hash * 397) ^ OffsetX.GetHashCode();
                hash = (hash * 397) ^ OffsetY.GetHashCode();
                return hash;
            }
        }
    }

    /// <summary>
    /// Pure, Unity-free flipbook stage selector and UV-offset calculator for the 4 GPU-compressed
    /// TV screen atlases built by asset-pipeline/locust/build_tv_screen_atlases.py.
    ///
    /// Atlas layout: reading order (frame 0 top-left -> frame N-1 bottom-right in PNG space).
    /// Unity textures map v = 0 to the bottom row and v = 1 to the top row, so rowFromBottom = (rows - 1) - (frame / cols).
    /// Each cell applies a 0.5-texel inset inside its 256x256 cell so FilterMode.Bilinear never bleeds across neighbours.
    /// </summary>
    internal static class TvScreenFlipbook
    {
        internal const int CellPixels = 256;

        // Stage 1: Static (4x4 = 16 frames, 1024x1024, 15 fps)
        internal const int StaticCols = 4;
        internal const int StaticRows = 4;
        internal const int StaticFrameCount = 16;
        internal const float StaticFps = 15f;

        // Stage 2: Empty Room (4x4 = 16 frames, 1024x1024, 12 fps)
        internal const int EmptyRoomCols = 4;
        internal const int EmptyRoomRows = 4;
        internal const int EmptyRoomFrameCount = 16;
        internal const float EmptyRoomFps = 12f;

        // Stage 3: Back to Wall (8x4 = 32 frames, 2048x1024, 12 fps)
        internal const int BackToWallCols = 8;
        internal const int BackToWallRows = 4;
        internal const int BackToWallFrameCount = 32;
        internal const float BackToWallFps = 12f;

        // Stage 4: Hitting Glass / Breaking Out (8x8 = 64 frames, 2048x2048, 12 fps)
        internal const int HittingGlassCols = 8;
        internal const int HittingGlassRows = 8;
        internal const int HittingGlassFrameCount = 64;
        internal const float HittingGlassFps = 12f;
        internal const int EarlyBreakFrameStart = 0;
        internal const int EarlyBreakFrameCount = 32;
        internal const int IntenseBreakFrameStart = 32;
        internal const int IntenseBreakFrameCount = 32;

        // D22 charge thresholds (0..1).
        internal const float EmptyRoomThreshold = 0.25f;
        internal const float BackToWallThreshold = 0.55f;
        internal const float HittingGlassThreshold = 0.85f;
        internal const float IntenseBreakThreshold = 0.95f;

        internal static float SanitizeCharge(float charge01)
        {
            if (float.IsNaN(charge01) || float.IsNegativeInfinity(charge01) || charge01 <= 0f)
                return 0f;
            if (float.IsPositiveInfinity(charge01) || charge01 >= 1f)
                return 1f;
            return charge01;
        }

        internal static double SanitizeElapsed(double elapsedSeconds)
        {
            return double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds <= 0.0
                ? 0.0
                : elapsedSeconds;
        }

        /// <summary>
        /// Quantised visual stage bucket (0..4) so the host publishes BroadcastSnapshot immediately
        /// whenever charge crosses 25%, 55%, 85%, or 95% even if the step is below ChargePublishStep.
        /// </summary>
        internal static byte ChargeBucket(float charge01)
        {
            float c = SanitizeCharge(charge01);
            if (c >= IntenseBreakThreshold) return 4;
            if (c >= HittingGlassThreshold) return 3;
            if (c >= BackToWallThreshold) return 2;
            if (c >= EmptyRoomThreshold) return 1;
            return 0;
        }

        internal static void AtlasSpec(TvScreenStage stage, out int cols, out int rows, out int frameCount, out float fps)
        {
            switch (stage)
            {
                case TvScreenStage.EmptyRoom:
                    cols = EmptyRoomCols;
                    rows = EmptyRoomRows;
                    frameCount = EmptyRoomFrameCount;
                    fps = EmptyRoomFps;
                    return;
                case TvScreenStage.BackToWall:
                    cols = BackToWallCols;
                    rows = BackToWallRows;
                    frameCount = BackToWallFrameCount;
                    fps = BackToWallFps;
                    return;
                case TvScreenStage.HittingGlass:
                    cols = HittingGlassCols;
                    rows = HittingGlassRows;
                    frameCount = HittingGlassFrameCount;
                    fps = HittingGlassFps;
                    return;
                default:
                    cols = StaticCols;
                    rows = StaticRows;
                    frameCount = StaticFrameCount;
                    fps = StaticFps;
                    return;
            }
        }

        /// <summary>
        /// Computes the Unity _UnlitColorMap_ST (scaleX, scaleY, offsetX, offsetY) for one cell in the given atlas.
        /// Applies a 0.5-texel inset on all four edges so bilinear sampling never bleeds from neighbouring cells.
        /// </summary>
        internal static void CellUv(TvScreenStage stage, int frameIndex, out float scaleX, out float scaleY,
            out float offsetX, out float offsetY)
        {
            AtlasSpec(stage, out int cols, out int rows, out int frameCount, out _);
            int clamped = frameIndex < 0 ? 0 : (frameIndex >= frameCount ? frameCount - 1 : frameIndex);
            int col = clamped % cols;
            int rowFromTop = clamped / cols;
            int rowFromBottom = (rows - 1) - rowFromTop;

            float atlasWidth = cols * CellPixels;
            float atlasHeight = rows * CellPixels;
            scaleX = (CellPixels - 1f) / atlasWidth;
            scaleY = (CellPixels - 1f) / atlasHeight;
            offsetX = (col * CellPixels + 0.5f) / atlasWidth;
            offsetY = (rowFromBottom * CellPixels + 0.5f) / atlasHeight;
        }

        /// <summary>
        /// Composes a normalised inner aspect-ratio crop [0..1]x[0..1] (such as ShipScreenGeometry.PictureCrop)
        /// inside an already half-texel-inset flipbook cell, keeping the resulting UVs strictly within that cell.
        /// </summary>
        internal static void ComposeCrop(in TvFlipbookSample sample, float cropScaleU, float cropScaleV,
            float cropOffsetU, float cropOffsetV, out float scaleX, out float scaleY, out float offsetX, out float offsetY)
        {
            float su = Clamp01(cropScaleU, 1f);
            float sv = Clamp01(cropScaleV, 1f);
            float ou = Clamp01(cropOffsetU, 0f);
            float ov = Clamp01(cropOffsetV, 0f);
            if (ou + su > 1f)
                su = 1f - ou;
            if (ov + sv > 1f)
                sv = 1f - ov;

            scaleX = sample.ScaleX * su;
            scaleY = sample.ScaleY * sv;
            offsetX = sample.OffsetX + sample.ScaleX * ou;
            offsetY = sample.OffsetY + sample.ScaleY * ov;
        }

        /// <summary>
        /// Evaluates a facility AV-cart TV screen from its synced slot phase, shared emergence charge (0..1),
        /// elapsed seconds since the slot entered its phase, and active emergence override.
        /// </summary>
        internal static TvFlipbookSample Evaluate(TvPhase phase, float charge01, double elapsedSeconds, bool isEmerging)
        {
            double elapsed = SanitizeElapsed(elapsedSeconds);
            if (isEmerging)
                return SampleSubRange(TvScreenStage.HittingGlass, IntenseBreakFrameStart, IntenseBreakFrameCount, HittingGlassFps, elapsed);

            if (phase != TvPhase.On)
                return SampleFrame(TvScreenStage.Static, 0);

            // Initial boot-up flash always plays analog CRT static for BroadcastRules.StaticSeconds.
            if (elapsed < BroadcastRules.StaticSeconds)
                return SampleLoop(TvScreenStage.Static, elapsed);

            float charge = SanitizeCharge(charge01);
            if (charge < EmptyRoomThreshold)
                return SampleLoop(TvScreenStage.Static, elapsed);

            if (charge < BackToWallThreshold)
                return SampleLoop(TvScreenStage.EmptyRoom, elapsed);

            if (charge < HittingGlassThreshold)
                return SampleLoop(TvScreenStage.BackToWall, elapsed);

            if (charge < IntenseBreakThreshold)
                return SampleSubRange(TvScreenStage.HittingGlass, EarlyBreakFrameStart, EarlyBreakFrameCount, HittingGlassFps, elapsed);

            return SampleSubRange(TvScreenStage.HittingGlass, IntenseBreakFrameStart, IntenseBreakFrameCount, HittingGlassFps, elapsed);
        }

        /// <summary>Loops across every frame of <paramref name="stage"/> at its authored playback FPS.</summary>
        internal static TvFlipbookSample SampleLoop(TvScreenStage stage, double elapsedSeconds)
        {
            AtlasSpec(stage, out _, out _, out int frameCount, out float fps);
            return SampleFrame(stage, LoopFrame(SanitizeElapsed(elapsedSeconds), fps, frameCount));
        }

        /// <summary>Loops across a contiguous sub-range of frames inside <paramref name="stage"/>.</summary>
        internal static TvFlipbookSample SampleSubRange(TvScreenStage stage, int startFrame, int count, float fps, double elapsedSeconds)
        {
            AtlasSpec(stage, out _, out _, out int totalFrames, out _);
            int safeStart = startFrame < 0 ? 0 : (startFrame >= totalFrames ? totalFrames - 1 : startFrame);
            int maxCount = totalFrames - safeStart;
            int safeCount = count < 1 ? 1 : (count > maxCount ? maxCount : count);
            int offset = LoopFrame(SanitizeElapsed(elapsedSeconds), fps, safeCount);
            return SampleFrame(stage, safeStart + offset);
        }

        /// <summary>Maps normalized progress [0..1] linearly across all frames of <paramref name="stage"/> (clamped at the final frame).</summary>
        internal static TvFlipbookSample SampleProgress(TvScreenStage stage, double progress01)
        {
            AtlasSpec(stage, out _, out _, out int frameCount, out _);
            if (double.IsNaN(progress01) || double.IsNegativeInfinity(progress01) || progress01 <= 0.0)
                return SampleFrame(stage, 0);
            if (double.IsPositiveInfinity(progress01) || progress01 >= 1.0)
                return SampleFrame(stage, frameCount - 1);

            int frame = (int)Math.Floor(progress01 * frameCount);
            if (frame < 0) frame = 0;
            if (frame >= frameCount) frame = frameCount - 1;
            return SampleFrame(stage, frame);
        }

        internal static TvFlipbookSample SampleFrame(TvScreenStage stage, int frameIndex)
        {
            AtlasSpec(stage, out _, out _, out int frameCount, out _);
            int clamped = frameIndex < 0 ? 0 : (frameIndex >= frameCount ? frameCount - 1 : frameIndex);
            CellUv(stage, clamped, out float sx, out float sy, out float ox, out float oy);
            return new TvFlipbookSample(stage, clamped, sx, sy, ox, oy);
        }

        private static int LoopFrame(double elapsedSeconds, float fps, int frameCount)
        {
            if (frameCount <= 1 || !(fps > 0f) || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds) || elapsedSeconds <= 0.0)
                return 0;

            double period = frameCount / (double)fps;
            double inCycle = elapsedSeconds - Math.Floor(elapsedSeconds / period) * period;
            if (double.IsNaN(inCycle) || double.IsInfinity(inCycle) || inCycle <= 0.0)
                return 0;
            int frame = (int)Math.Floor(inCycle * fps);
            if (frame < 0)
                return 0;
            return frame >= frameCount ? frameCount - 1 : frame;
        }

        private static float Clamp01(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return fallback;
            if (value < 0f)
                return 0f;
            return value > 1f ? 1f : value;
        }
    }
}

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// Every fixed number of the haunted player's 4-stage escalation arc, vanish blink, proximity
    /// danger ramp, sounds and screen effects. Unity-free so the logic core and its tests can share it.
    /// </summary>
    internal static class BoiledOneExhaustionTuning
    {
        // 4-Stage Escalation Arc pacing (default StageIntervalSeconds = 25 s -> 20 / 25 / 25 / 22.5 = 92.5 s solo).
        public const float StageIntervalDefaultSeconds = 25f;
        public const float StageIntervalMinSeconds = 10f;
        public const float StageIntervalMaxSeconds = 90f;
        public const float Stage1OmenFraction = 0.80f;
        public const float Stage2VoiceFraction = 1.00f;
        public const float Stage3NightmareFraction = 1.00f;
        public const float Stage4ExecutionFraction = 0.90f;
        public const float Stage4ReckoningLeadSeconds = 0.65f;
        public const int MaxVoiceLinesPerHaunt = 2;
        public const float MaxDeltaSecondsPerAdvance = 0.5f;

        // Another player this close to the target (straight line, walls ignored; vanilla's
        // NearOtherPlayers shape) multiplies stage pacing by TeammateExhaustionMultiplier.
        public const float TeammateRadiusMetres = 17f;

        // Vanilla fear the target's machine jumps to when a scare starts or proximity rises.
        public const float FearHornAndDim = 0.3f;
        public const float FearWhisper = 0.6f;
        public const float FearScareFlash = 0.9f;
        public const float FearReckoning = 0.85f;
        public const float FearProximityMin = 0.25f;
        public const float FearProximityMax = 0.80f;

        // Patience window waiting for a lockable room once Stage 3 is ready.
        public const float ScareFlashRoomWaitDefaultSeconds = 20f;
        public const float ScareFlashRoomWaitMinSeconds = 0f;
        public const float ScareFlashRoomWaitMaxSeconds = 120f;

        // D25 Disappearance / exit glitch-blink effect (re-using existing bundle screenvis/screenvis3 frames).
        public const float VanishBlinkSeconds = 0.32f;
        public const float VanishHidePeakSeconds = 0.10f;
        public const float VanishGlitchStartSeconds = 0.06f;
        public const float VanishGlitchEndSeconds = 0.22f;
        public const int VanishGlitchFrameCount = 3;
        public const float VanishAudioStopSeconds = 0.26f;
        public const float VanishAudioVolume = 0.42f;
        public const float VanishAudioPitch = 1.35f;

        // D26 Proximity-death approach visual ramp (4.2 m -> 1.7145 m = 90 Source units).
        public const float ProximityDangerStartMetres = 4.2f;
        public const float ProximityDangerFullMetres = 90f * 0.01905f;
        public const float ProximityVignetteMaxIntensity = 0.62f;
        public const float ProximityChromaticMaxIntensity = 0.85f;
        public const float ProximityGrainMaxIntensity = 0.75f;
        public const float ProximityEdgeFlickerMaxAlpha = 0.24f;
        public const float ProximityGhostFlickerMaxAlpha = 0.16f;

        // Horn and dim.
        public const float DimSeconds = 0.5f;
        public const float DimAlpha = 200f / 255f;
        public const float HornVolume = 1f;

        // Whisper.
        public const float SmearRiseSeconds = 5f / 1.2f;
        public const float SmearMaxAmount = 0.6f;
        // The smear blends the game view into its accumulation this often, at this alpha.
        public const float SmearUpdateSeconds = 0.027f;
        public const float SmearAddAlpha = 0.04f;
        public const float WhisperSlowSeconds = 5f;
        public const float WhisperSpeedFactor = 0.4f;
        public const float WhisperVolume = 0.8f;
        public const int WhisperLineCount = 5;

        // Live 3D nightmare vision (replaces opaque 2D GMod corridor montage).
        public const float ScreamVolume = 0.8f;
        public const int ScreamCount = 2;
        public const int ScareFrameCount = 20;
        public const float ScareFrameSeconds = 0.05f;
        public const float ScareUvWidth = 819f / 820f;
        public const float NightmareVisionSeconds = 1.20f;
        public const float NightmareFaceFlickerMaxAlpha = 0.22f;
        public const float NightmarePostExposure = -0.75f;
        public const float NightmareContrast = 52f;
        public const float NightmareRedOutRedIn = 110f;
        public const float NightmareRedOutGreenIn = 0f;
        public const float NightmareRedOutBlueIn = 0f;
        public const float NightmareGreenOutRedIn = 4f;
        public const float NightmareGreenOutGreenIn = 62f;
        public const float NightmareGreenOutBlueIn = 34f;
        public const float NightmareBlueOutRedIn = 4f;
        public const float NightmareBlueOutGreenIn = 58f;
        public const float NightmareBlueOutBlueIn = 38f;
        public const float NightmareRedHueSat = 0.68f;
        public const float NightmareRedShoulderHueSat = 0.50f;
        public const float NightmareNonRedHueSat = 0.02f;
        public const float NightmareVignetteIntensity = 0.58f;
        public const float NightmareFilmGrainIntensity = 0.85f;
        public const float NightmareChromaticAberrationIntensity = 0.45f;
        public const float NightmareLightRangeMetres = 4.2f;
        public const float NightmareLightLumens = 55f;

        // Selective-red colour loss near the creature (close haunting & execution).
        // Each ChannelMixer row sums to 100% so neutral grey walls stay neutral dark grey,
        // red keeps 96% linear energy, and green/blue collapse toward grey while ColorCurves.hueVsSat
        // drains non-red hues to bleak monochrome and preserves vivid burnt crimson.
        public const float ColourLossStartMetres = 11.43f;
        public const float ColourLossFullMetres = 5.715f;
        public const float ColourLossDarken = 0.18f;
        public const float ColourLossContrast = 12f;
        public const float ColourLossRedOutRedIn = 96f;
        public const float ColourLossRedOutGreenIn = 4f;
        public const float ColourLossRedOutBlueIn = 0f;
        public const float ColourLossGreenOutRedIn = 6f;
        public const float ColourLossGreenOutGreenIn = 66f;
        public const float ColourLossGreenOutBlueIn = 28f;
        public const float ColourLossBlueOutRedIn = 6f;
        public const float ColourLossBlueOutGreenIn = 62f;
        public const float ColourLossBlueOutBlueIn = 32f;
        public const float ColourLossRedHueSat = 0.58f;
        public const float ColourLossRedShoulderHueSat = 0.48f;
        public const float ColourLossNonRedHueSat = 0.05f;
        public const float ColourLossRedGain = 1.06f;
        public const float ColourLossNeutralGain = 0.96f;
    }
}

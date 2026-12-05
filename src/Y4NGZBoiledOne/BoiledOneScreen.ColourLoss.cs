using System;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Y4NGZBoiledOne
{
    // Selective-red colour loss near the creature (close haunting & execution) AND the stark
    // live 3D nightmare vision HDRP Volume + temporary target-only rim light during nightmare flashes.
    internal sealed partial class BoiledOneScreen
    {
        private const int ColourLossHueSteps = 20;
        private const int NightmareHueSteps = 10;

        private GameObject _colourLossHost;
        private Volume _colourLossVolume;
        private VolumeProfile _colourLossProfile;
        private ColorAdjustments _colourAdjustments;
        private ChannelMixer _channelMixer;
        private ColorCurves _colourCurves;
        private TextureCurve _colourLossHueCurve;
        private LiftGammaGain _liftGammaGain;
        private int _appliedColourLossHueStep = -1;
        // Set when the volume could not be made, so it is not retried every frame of this haunt.
        private bool _colourLossFailed;

        // D26 proximity approach visual ramp HDRP volume (priority +1.5, orthogonal to ColourLoss:
        // overrides Vignette, ChromaticAberration and FilmGrain only, never ColorAdjustments/ChannelMixer/ColorCurves).
        private GameObject _proximityHost;
        private Volume _proximityVolume;
        private VolumeProfile _proximityProfile;
        private Vignette _proximityVignette;
        private ChromaticAberration _proximityChromatic;
        private FilmGrain _proximityGrain;
        private bool _proximityVolumeFailed;

        // Live 3D nightmare vision HDRP post-process volume (priority above ColourLoss) and rim light.
        private GameObject _nightmareHost;
        private Volume _nightmareVolume;
        private VolumeProfile _nightmareProfile;
        private ColorAdjustments _nightmareAdjustments;
        private ChannelMixer _nightmareMixer;
        private ColorCurves _nightmareCurves;
        private TextureCurve _nightmareHueCurve;
        private Vignette _nightmareVignette;
        private FilmGrain _nightmareGrain;
        private ChromaticAberration _nightmareChromatic;
        private int _appliedNightmareHueStep = -1;
        private bool _nightmareVolumeFailed;

        private GameObject _nightmareLightHost;
        private HDAdditionalLightData _nightmareLightData;

        // The creature's position is stale while it is not present, so nothing is measured then.
        // During Killing the camera sits on the rig's camera bone regardless of body distance, so
        // selective-red colour loss holds at full weight 1.0 throughout execution.
        private void UpdateColourLoss(PlayerControllerB local)
        {
            bool killing = _haunt.Phase == BoiledOnePhase.Killing;
            bool allow = Plugin.ModConfig.ColourLoss.Value
                && _haunt.IsPresent
                && (killing || (!_haunt.TargetInShip && !local.isInHangarShipRoom && !IsVanishHidingCurrentPlacement()));
            float weight = !allow ? 0f
                : killing ? 1f
                : BoiledOneScreenCurves.ColourLossStrength(Vector3.Distance(local.transform.position, transform.position));

            if (weight > 0f && _colourLossVolume == null && !_colourLossFailed)
                CreateColourLoss();
            if (_colourLossVolume != null)
            {
                _colourLossVolume.weight = weight;
                ApplyQuantizedHueCurve(
                    _colourCurves,
                    _colourLossHueCurve,
                    weight,
                    ColourLossHueSteps,
                    BoiledOneExhaustionTuning.ColourLossRedHueSat,
                    BoiledOneExhaustionTuning.ColourLossRedShoulderHueSat,
                    BoiledOneExhaustionTuning.ColourLossNonRedHueSat,
                    ref _appliedColourLossHueStep);
            }
        }

        // D26 proximity approach visual escalation (4.2 m -> 1.7145 m) while Boiled One is
        // physically manifested during Haunting outside the ship. Layers orthogonally over
        // ColourLoss (Vignette + ChromaticAberration + FilmGrain only) and clears immediately on
        // retreat, vanish, ship entry, or phase change.
        private void UpdateProximityDanger(PlayerControllerB local)
        {
            bool allow = _haunt.Phase == BoiledOnePhase.Haunting
                && _haunt.IsPresent
                && !_haunt.TargetInShip
                && !local.isInHangarShipRoom
                && !IsVanishHidingCurrentPlacement();
            float strength = allow
                ? BoiledOneScreenCurves.ProximityDangerStrength(Vector3.Distance(local.transform.position, transform.position))
                : 0f;
            _proximityDangerStrength = strength;

            if (strength > 0f && _proximityVolume == null && !_proximityVolumeFailed)
                CreateProximityDangerVolume();
            if (_proximityVolume != null)
                _proximityVolume.weight = strength;

            if (strength > 0f && Plugin.ModConfig.FearEnabled.Value)
            {
                float fear = BoiledOneScreenCurves.ProximityFearLevel(strength);
                if (fear > 0f)
                    local.JumpToFearLevel(fear);
            }
        }

        private void ZeroProximityDanger()
        {
            _proximityDangerStrength = 0f;
            if (_proximityVolume != null)
                _proximityVolume.weight = 0f;
        }

        private void CreateProximityDangerVolume()
        {
            HUDManager hud = HUDManager.Instance;
            if (hud == null)
                return;

            try
            {
                _proximityHost = new GameObject("BoiledOneProximityDanger");
                _proximityHost.layer = hud.insanityScreenFilter != null ? hud.insanityScreenFilter.gameObject.layer : 0;
                _proximityVolume = _proximityHost.AddComponent<Volume>();
                _proximityVolume.isGlobal = true;
                _proximityVolume.priority = HighestHudVolumePriority(hud) + 1.5f;
                _proximityVolume.weight = 0f;
                _proximityProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                _proximityVolume.sharedProfile = _proximityProfile;

                _proximityVignette = _proximityProfile.Add<Vignette>(false);
                _proximityVignette.mode.Override(VignetteMode.Procedural);
                _proximityVignette.color.Override(new Color(0.24f, 0.01f, 0.01f, 1f));
                _proximityVignette.intensity.Override(BoiledOneExhaustionTuning.ProximityVignetteMaxIntensity);
                _proximityVignette.smoothness.Override(0.38f);
                _proximityVignette.roundness.Override(1f);

                _proximityChromatic = _proximityProfile.Add<ChromaticAberration>(false);
                _proximityChromatic.intensity.Override(BoiledOneExhaustionTuning.ProximityChromaticMaxIntensity);

                _proximityGrain = _proximityProfile.Add<FilmGrain>(false);
                _proximityGrain.type.Override(FilmGrainLookup.Large01);
                _proximityGrain.intensity.Override(BoiledOneExhaustionTuning.ProximityGrainMaxIntensity);
                _proximityGrain.response.Override(0.65f);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"The Boiled One proximity danger volume could not be created: {e.Message}");
                DestroyProximityDanger();
                _proximityVolumeFailed = true;
            }
        }

        private void DestroyProximityDanger()
        {
            _proximityDangerStrength = 0f;
            if (_proximityVolume != null)
            {
                _proximityVolume.weight = 0f;
                _proximityVolume.enabled = false;
            }
            if (_proximityHost != null)
                Destroy(_proximityHost);
            if (_proximityVignette != null)
                Destroy(_proximityVignette);
            if (_proximityChromatic != null)
                Destroy(_proximityChromatic);
            if (_proximityGrain != null)
                Destroy(_proximityGrain);
            if (_proximityProfile != null)
                Destroy(_proximityProfile);

            _proximityHost = null;
            _proximityVolume = null;
            _proximityProfile = null;
            _proximityVignette = null;
            _proximityChromatic = null;
            _proximityGrain = null;
        }

        // Target's machine only: drives the stark live 3D nightmare post-process volume and faint
        // rim light near Boiled One while a nightmare flash is active.
        private void UpdateNightmareVision(PlayerControllerB local)
        {
            if (!_flashRunning)
            {
                ZeroNightmareVolume();
                DestroyNightmareLight();
                return;
            }

            float elapsed = Time.time - _flashStart;
            float volumeWeight = BoiledOneScreenCurves.NightmareVolumeWeight(elapsed);
            if (volumeWeight > 0f && _nightmareVolume == null && !_nightmareVolumeFailed)
                CreateNightmareVolume();
            if (_nightmareVolume != null)
            {
                _nightmareVolume.weight = volumeWeight;
                ApplyQuantizedHueCurve(
                    _nightmareCurves,
                    _nightmareHueCurve,
                    volumeWeight,
                    NightmareHueSteps,
                    BoiledOneExhaustionTuning.NightmareRedHueSat,
                    BoiledOneExhaustionTuning.NightmareRedShoulderHueSat,
                    BoiledOneExhaustionTuning.NightmareNonRedHueSat,
                    ref _appliedNightmareHueStep);
            }

            float lightFactor = _haunt.IsPresent ? BoiledOneScreenCurves.NightmareLightFactor(elapsed) : 0f;
            if (lightFactor > 0f)
            {
                EnsureNightmareLight();
                if (_nightmareLightHost != null && _nightmareLightData != null)
                {
                    PositionNightmareLight(local);
                    _nightmareLightData.SetIntensity(BoiledOneExhaustionTuning.NightmareLightLumens * lightFactor, LightUnit.Lumen);
                }
            }
            else if (_nightmareLightData != null)
            {
                _nightmareLightData.SetIntensity(0f, LightUnit.Lumen);
            }
        }

        private void ZeroNightmareVolume()
        {
            if (_nightmareVolume != null)
                _nightmareVolume.weight = 0f;
            if (_nightmareCurves != null)
                _nightmareCurves.hueVsSat.overrideState = false;
            _appliedNightmareHueStep = 0;
        }

        // HDRP's TextureCurveParameter does not interpolate with Volume.weight (it snaps binary on
        // weight > 0), so key values are blended smoothly from neutral 0.5 in quantized steps via
        // zero-allocation MoveKey calls only when the step changes.
        private static void ApplyQuantizedHueCurve(
            ColorCurves curves,
            TextureCurve hueCurve,
            float weight,
            int steps,
            float redSat,
            float shoulderSat,
            float nonRedSat,
            ref int appliedStep)
        {
            if (curves == null || hueCurve == null)
                return;

            int step = Mathf.RoundToInt(Mathf.Clamp01(weight) * steps);
            if (step == appliedStep)
                return;

            appliedStep = step;
            bool active = step > 0;
            curves.hueVsSat.overrideState = active;
            if (!active)
                return;

            float t = step / (float)steps;
            UpdateSelectiveRedHueCurve(
                hueCurve,
                BoiledOneScreenCurves.BlendHueSat(redSat, t),
                BoiledOneScreenCurves.BlendHueSat(shoulderSat, t),
                BoiledOneScreenCurves.BlendHueSat(nonRedSat, t));
        }

        // On the insanity filter's layer, so the gameplay camera's volume mask picks it up, and
        // one above the highest HUD volume. Selective-red ChannelMixer + ColorCurves.hueVsSat drains
        // the surrounding facility cold dark grey while keeping Boiled One's burnt crimson vivid.
        private void CreateColourLoss()
        {
            HUDManager hud = HUDManager.Instance;
            if (hud == null)
                return;

            try
            {
                _colourLossHost = new GameObject("BoiledOneColourLoss");
                _colourLossHost.layer = hud.insanityScreenFilter != null ? hud.insanityScreenFilter.gameObject.layer : 0;
                _colourLossVolume = _colourLossHost.AddComponent<Volume>();
                _colourLossVolume.isGlobal = true;
                _colourLossVolume.priority = HighestHudVolumePriority(hud) + 1f;
                _colourLossVolume.weight = 0f;
                _colourLossProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                _colourLossVolume.sharedProfile = _colourLossProfile;

                _colourAdjustments = _colourLossProfile.Add<ColorAdjustments>(false);
                _colourAdjustments.postExposure.Override(Mathf.Log(1f - BoiledOneExhaustionTuning.ColourLossDarken, 2f));
                _colourAdjustments.contrast.Override(BoiledOneExhaustionTuning.ColourLossContrast);

                _channelMixer = _colourLossProfile.Add<ChannelMixer>(false);
                _channelMixer.redOutRedIn.Override(BoiledOneExhaustionTuning.ColourLossRedOutRedIn);
                _channelMixer.redOutGreenIn.Override(BoiledOneExhaustionTuning.ColourLossRedOutGreenIn);
                _channelMixer.redOutBlueIn.Override(BoiledOneExhaustionTuning.ColourLossRedOutBlueIn);
                _channelMixer.greenOutRedIn.Override(BoiledOneExhaustionTuning.ColourLossGreenOutRedIn);
                _channelMixer.greenOutGreenIn.Override(BoiledOneExhaustionTuning.ColourLossGreenOutGreenIn);
                _channelMixer.greenOutBlueIn.Override(BoiledOneExhaustionTuning.ColourLossGreenOutBlueIn);
                _channelMixer.blueOutRedIn.Override(BoiledOneExhaustionTuning.ColourLossBlueOutRedIn);
                _channelMixer.blueOutGreenIn.Override(BoiledOneExhaustionTuning.ColourLossBlueOutGreenIn);
                _channelMixer.blueOutBlueIn.Override(BoiledOneExhaustionTuning.ColourLossBlueOutBlueIn);

                _colourCurves = _colourLossProfile.Add<ColorCurves>(false);
                _colourLossHueCurve = CreateSelectiveRedHueCurve(0.5f, 0.5f, 0.5f);
                _colourCurves.hueVsSat.value = _colourLossHueCurve;
                _colourCurves.hueVsSat.overrideState = false;
                _appliedColourLossHueStep = -1;

                _liftGammaGain = _colourLossProfile.Add<LiftGammaGain>(false);
                _liftGammaGain.gain.Override(new Vector4(
                    BoiledOneExhaustionTuning.ColourLossRedGain,
                    BoiledOneExhaustionTuning.ColourLossNeutralGain,
                    BoiledOneExhaustionTuning.ColourLossNeutralGain,
                    0f));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"The Boiled One colour loss volume could not be created; no colour loss this haunt: {e.Message}");
                DestroyColourLoss();
                _colourLossFailed = true;
            }
        }

        // Priority +2 (above BoiledOneColourLoss) so the 1.2 s live 3D nightmare vision temporarily
        // plunges the room into stark high-contrast selective-red analog horror, then snaps cleanly back.
        private void CreateNightmareVolume()
        {
            HUDManager hud = HUDManager.Instance;
            if (hud == null)
                return;

            try
            {
                _nightmareHost = new GameObject("BoiledOneNightmareVision");
                _nightmareHost.layer = hud.insanityScreenFilter != null ? hud.insanityScreenFilter.gameObject.layer : 0;
                _nightmareVolume = _nightmareHost.AddComponent<Volume>();
                _nightmareVolume.isGlobal = true;
                _nightmareVolume.priority = HighestHudVolumePriority(hud) + 2f;
                _nightmareVolume.weight = 0f;
                _nightmareProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                _nightmareVolume.sharedProfile = _nightmareProfile;

                _nightmareAdjustments = _nightmareProfile.Add<ColorAdjustments>(false);
                _nightmareAdjustments.postExposure.Override(BoiledOneExhaustionTuning.NightmarePostExposure);
                _nightmareAdjustments.contrast.Override(BoiledOneExhaustionTuning.NightmareContrast);

                _nightmareMixer = _nightmareProfile.Add<ChannelMixer>(false);
                _nightmareMixer.redOutRedIn.Override(BoiledOneExhaustionTuning.NightmareRedOutRedIn);
                _nightmareMixer.redOutGreenIn.Override(BoiledOneExhaustionTuning.NightmareRedOutGreenIn);
                _nightmareMixer.redOutBlueIn.Override(BoiledOneExhaustionTuning.NightmareRedOutBlueIn);
                _nightmareMixer.greenOutRedIn.Override(BoiledOneExhaustionTuning.NightmareGreenOutRedIn);
                _nightmareMixer.greenOutGreenIn.Override(BoiledOneExhaustionTuning.NightmareGreenOutGreenIn);
                _nightmareMixer.greenOutBlueIn.Override(BoiledOneExhaustionTuning.NightmareGreenOutBlueIn);
                _nightmareMixer.blueOutRedIn.Override(BoiledOneExhaustionTuning.NightmareBlueOutRedIn);
                _nightmareMixer.blueOutGreenIn.Override(BoiledOneExhaustionTuning.NightmareBlueOutGreenIn);
                _nightmareMixer.blueOutBlueIn.Override(BoiledOneExhaustionTuning.NightmareBlueOutBlueIn);

                _nightmareCurves = _nightmareProfile.Add<ColorCurves>(false);
                _nightmareHueCurve = CreateSelectiveRedHueCurve(0.5f, 0.5f, 0.5f);
                _nightmareCurves.hueVsSat.value = _nightmareHueCurve;
                _nightmareCurves.hueVsSat.overrideState = false;
                _appliedNightmareHueStep = -1;

                _nightmareVignette = _nightmareProfile.Add<Vignette>(false);
                _nightmareVignette.mode.Override(VignetteMode.Procedural);
                _nightmareVignette.color.Override(new Color(0.06f, 0f, 0f, 1f));
                _nightmareVignette.intensity.Override(BoiledOneExhaustionTuning.NightmareVignetteIntensity);
                _nightmareVignette.smoothness.Override(0.45f);
                _nightmareVignette.roundness.Override(1f);

                _nightmareGrain = _nightmareProfile.Add<FilmGrain>(false);
                _nightmareGrain.type.Override(FilmGrainLookup.Large01);
                _nightmareGrain.intensity.Override(BoiledOneExhaustionTuning.NightmareFilmGrainIntensity);
                _nightmareGrain.response.Override(0.7f);

                _nightmareChromatic = _nightmareProfile.Add<ChromaticAberration>(false);
                _nightmareChromatic.intensity.Override(BoiledOneExhaustionTuning.NightmareChromaticAberrationIntensity);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"The Boiled One nightmare vision volume could not be created: {e.Message}");
                DestroyNightmareVision();
                _nightmareVolumeFailed = true;
            }
        }

        private static TextureCurve CreateSelectiveRedHueCurve(float redSat, float shoulderSat, float nonRedSat)
        {
            Keyframe[] keys =
            {
                new Keyframe(0.00f, redSat, 0f, 0f),
                new Keyframe(0.055f, shoulderSat, 0f, 0f),
                new Keyframe(0.11f, nonRedSat, 0f, 0f),
                new Keyframe(0.50f, nonRedSat, 0f, 0f),
                new Keyframe(0.89f, nonRedSat, 0f, 0f),
                new Keyframe(0.945f, shoulderSat, 0f, 0f),
                new Keyframe(1.00f, redSat, 0f, 0f),
            };
            Vector2 bounds = new Vector2(0f, 1f);
            return new TextureCurve(keys, 0.5f, true, in bounds);
        }

        private static void UpdateSelectiveRedHueCurve(TextureCurve curve, float redSat, float shoulderSat, float nonRedSat)
        {
            Keyframe k0 = new Keyframe(0.00f, redSat, 0f, 0f);
            Keyframe k1 = new Keyframe(0.055f, shoulderSat, 0f, 0f);
            Keyframe k2 = new Keyframe(0.11f, nonRedSat, 0f, 0f);
            Keyframe k3 = new Keyframe(0.50f, nonRedSat, 0f, 0f);
            Keyframe k4 = new Keyframe(0.89f, nonRedSat, 0f, 0f);
            Keyframe k5 = new Keyframe(0.945f, shoulderSat, 0f, 0f);
            Keyframe k6 = new Keyframe(1.00f, redSat, 0f, 0f);
            curve.MoveKey(0, in k0);
            curve.MoveKey(1, in k1);
            curve.MoveKey(2, in k2);
            curve.MoveKey(3, in k3);
            curve.MoveKey(4, in k4);
            curve.MoveKey(5, in k5);
            curve.MoveKey(6, in k6);
        }

        private void EnsureNightmareLight()
        {
            if (_nightmareLightHost != null)
                return;

            Color rimColor = new Color(1f, 0.32f, 0.25f);
            _nightmareLightHost = new GameObject("BoiledOneNightmareLight");
            Light light = _nightmareLightHost.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = BoiledOneExhaustionTuning.NightmareLightRangeMetres;
            light.color = rimColor;
            light.shadows = LightShadows.None;

            _nightmareLightData = _nightmareLightHost.AddComponent<HDAdditionalLightData>();
            _nightmareLightData.SetRange(BoiledOneExhaustionTuning.NightmareLightRangeMetres);
            _nightmareLightData.SetColor(rimColor);
            _nightmareLightData.EnableShadows(false);
            _nightmareLightData.volumetricDimmer = 0f;
            _nightmareLightData.affectsVolumetric = false;
            _nightmareLightData.affectSpecular = false;
            _nightmareLightData.SetIntensity(0f, LightUnit.Lumen);
        }

        private void PositionNightmareLight(PlayerControllerB local)
        {
            Vector3 head = _enemy != null && _enemy.eye != null
                ? _enemy.eye.position
                : transform.position + Vector3.up * 2.0f;
            Vector3 viewer = local.gameplayCamera != null
                ? local.gameplayCamera.transform.position
                : local.transform.position + Vector3.up * 1.6f;
            Vector3 toViewer = viewer - head;
            float dist = toViewer.magnitude;
            Vector3 offset = dist > 0.25f ? (toViewer / dist) * Mathf.Min(0.85f, dist * 0.4f) : transform.forward * 0.65f;
            _nightmareLightHost.transform.position = head + offset;
        }

        private void DestroyNightmareLight()
        {
            if (_nightmareLightHost != null)
                Destroy(_nightmareLightHost);
            _nightmareLightHost = null;
            _nightmareLightData = null;
        }

        private static float HighestHudVolumePriority(HUDManager hud)
        {
            float priority = 0f;
            priority = Higher(priority, hud.playerGraphicsVolume);
            priority = Higher(priority, hud.drunknessFilter);
            priority = Higher(priority, hud.poisonFilter);
            priority = Higher(priority, hud.insanityScreenFilter);
            priority = Higher(priority, hud.flashbangScreenFilter);
            priority = Higher(priority, hud.CadaverBloomFilter);
            priority = Higher(priority, hud.underwaterScreenFilter);
            return priority;
        }

        private static float Higher(float priority, Volume volume)
        {
            return volume != null && volume.priority > priority ? volume.priority : priority;
        }

        private void DestroyColourLoss()
        {
            // Zero and disable before releasing the curve and calling deferred Destroy so HDRP
            // never renders or re-allocates a TextureCurve GPU texture on the remaining frame.
            if (_colourLossVolume != null)
            {
                _colourLossVolume.weight = 0f;
                _colourLossVolume.enabled = false;
            }
            if (_colourCurves != null)
                _colourCurves.hueVsSat.overrideState = false;
            if (_colourLossHueCurve != null)
                _colourLossHueCurve.Release();
            if (_colourLossHost != null)
                Destroy(_colourLossHost);
            if (_colourAdjustments != null)
                Destroy(_colourAdjustments);
            if (_channelMixer != null)
                Destroy(_channelMixer);
            if (_colourCurves != null)
                Destroy(_colourCurves);
            if (_liftGammaGain != null)
                Destroy(_liftGammaGain);
            if (_colourLossProfile != null)
                Destroy(_colourLossProfile);

            _colourLossHost = null;
            _colourLossVolume = null;
            _colourLossProfile = null;
            _colourAdjustments = null;
            _channelMixer = null;
            _colourCurves = null;
            _colourLossHueCurve = null;
            _liftGammaGain = null;
            _appliedColourLossHueStep = -1;
        }

        private void DestroyNightmareVision()
        {
            DestroyNightmareLight();
            if (_nightmareVolume != null)
            {
                _nightmareVolume.weight = 0f;
                _nightmareVolume.enabled = false;
            }
            if (_nightmareCurves != null)
                _nightmareCurves.hueVsSat.overrideState = false;
            if (_nightmareHueCurve != null)
                _nightmareHueCurve.Release();
            if (_nightmareHost != null)
                Destroy(_nightmareHost);
            if (_nightmareAdjustments != null)
                Destroy(_nightmareAdjustments);
            if (_nightmareMixer != null)
                Destroy(_nightmareMixer);
            if (_nightmareCurves != null)
                Destroy(_nightmareCurves);
            if (_nightmareVignette != null)
                Destroy(_nightmareVignette);
            if (_nightmareGrain != null)
                Destroy(_nightmareGrain);
            if (_nightmareChromatic != null)
                Destroy(_nightmareChromatic);
            if (_nightmareProfile != null)
                Destroy(_nightmareProfile);

            _nightmareHost = null;
            _nightmareVolume = null;
            _nightmareProfile = null;
            _nightmareAdjustments = null;
            _nightmareMixer = null;
            _nightmareCurves = null;
            _nightmareHueCurve = null;
            _nightmareVignette = null;
            _nightmareGrain = null;
            _nightmareChromatic = null;
            _appliedNightmareHueStep = -1;
        }
    }
}

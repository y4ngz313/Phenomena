using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;
using G = Y4NGZAnklager.AnklagerPresentationGuilt;

namespace Y4NGZAnklager
{
    // The guilty player's screen: an own global HDRP volume for darkness, contrast, colour loss, bloom and blur,
    // and three images just above the game view and below the HUD: the warp, the dark edges and the white-out.
    // Both exist only while something shows.
    internal sealed partial class AnklagerEffectsRunner
    {
        private static Texture2D _vignetteTexture;
        private static bool _vignetteLoaded;

        private GameObject _volumeHost;
        private VolumeProfile _profile;
        private ColorAdjustments _colour;
        private LiftGammaGain _lift;
        private Bloom _bloom;
        private MotionBlur _blur;
        private bool _volumeFailed;

        private GameObject _screenRoot;
        private RawImage _gameView;
        private AnklagerWarpImage _warp;
        private RawImage _vignette;
        private Image _white;
        private bool _screenFailed;

        // i and j carry the personal strength; the flash does not.
        private void UpdateScreen(float i, float j, float pulse, bool distortion)
        {
            float flash = _flash;
            if (G.ScreenIdle(i, j, flash))
            {
                DestroyScreen();
                return;
            }

            if (_volumeHost == null && !_volumeFailed)
                CreateVolume();
            if (_volumeHost != null)
            {
                _colour.postExposure.value = G.PostExposure(G.Brightness(i, pulse, j, flash));
                _colour.contrast.value = G.ContrastPercent(G.Contrast(i, j));
                _colour.saturation.value = G.SaturationPercent(G.Saturation(i, j, flash));
                G.Lift(G.ColourAddRed(pulse), G.ColourAddBlue(i), out float x, out float y, out float z, out float w);
                _lift.lift.value = new Vector4(x, y, z, w);
                _bloom.active = G.BloomOn(flash, j);
                _bloom.intensity.value = G.BloomIntensity(G.BloomMultiply(flash, j));
                _blur.active = G.MotionBlurOn(i, distortion);
                _blur.intensity.value = G.MotionBlurIntensity(G.MotionBlurAmount(i));
            }

            if (_screenRoot == null && !_screenFailed)
                CreateScreen();
            if (_screenRoot == null)
                return;

            if (_vignette != null)
                _vignette.color = new Color(1f, 1f, 1f, G.VignetteAlpha(i, _beat, j, _paralysed));

            float white = G.WhiteAlpha(flash, j);
            _white.enabled = white > G.WhiteFloor;
            _white.color = new Color(G.WhiteColour[0], G.WhiteColour[1], G.WhiteColour[2], white);

            bool warp = G.WarpOn(i, j, distortion) && AnklagerWarpImage.NormalLoaded() && _gameView != null;
            if (_warp.gameObject.activeSelf != warp)
                _warp.gameObject.SetActive(warp);
            if (warp)
                _warp.Show(_gameView, G.Refraction(i, j, pulse), Time.time);
        }

        // On the insanity filter's layer, so the gameplay camera's volume mask picks it up, and one above the
        // highest HUD volume. Only the parameters set here are overridden; the others blend through.
        private void CreateVolume()
        {
            HUDManager hud = HUDManager.Instance;
            if (hud == null)
                return;

            try
            {
                _volumeHost = new GameObject("AnklagerGuiltVolume");
                _volumeHost.transform.SetParent(transform, false);
                _volumeHost.layer = hud.insanityScreenFilter != null ? hud.insanityScreenFilter.gameObject.layer : 0;
                Volume volume = _volumeHost.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = HighestHudVolumePriority(hud) + 1f;
                volume.weight = 1f;
                _profile = ScriptableObject.CreateInstance<VolumeProfile>();
                volume.sharedProfile = _profile;

                _colour = _profile.Add<ColorAdjustments>(false);
                _colour.postExposure.Override(0f);
                _colour.contrast.Override(0f);
                _colour.saturation.Override(0f);
                _lift = _profile.Add<LiftGammaGain>(false);
                _lift.lift.Override(Vector4.zero);
                _bloom = _profile.Add<Bloom>(false);
                _bloom.threshold.Override(G.BloomDarken);
                _bloom.intensity.Override(0f);
                _bloom.active = false;
                _blur = _profile.Add<MotionBlur>(false);
                _blur.intensity.Override(0f);
                _blur.active = false;
            }
            catch (Exception e)
            {
                Plugin.ErrorOnce("guilt-volume", $"[{PluginInfo.PLUGIN_NAME}] The guilt screen volume could not be made; no darkening, colour loss, bloom or blur: {e.Message}");
                DestroyVolume();
                _volumeFailed = true;
            }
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

        // A sibling right after the game view on its rect, so the HUD stays above it. Nothing is drawn while
        // the HUD is missing; the next frame tries again.
        private void CreateScreen()
        {
            HUDManager hud = HUDManager.Instance;
            RawImage screen = hud != null ? hud.playerScreenTexture : null;
            if (screen == null || screen.rectTransform.parent == null)
                return;

            try
            {
                _gameView = screen;
                _screenRoot = new GameObject("AnklagerGuiltScreen", typeof(RectTransform));
                RectTransform root = (RectTransform)_screenRoot.transform;
                RectTransform screenRect = screen.rectTransform;
                root.SetParent(screenRect.parent, false);
                root.SetSiblingIndex(screenRect.GetSiblingIndex() + 1);
                root.anchorMin = screenRect.anchorMin;
                root.anchorMax = screenRect.anchorMax;
                root.pivot = screenRect.pivot;
                root.offsetMin = screenRect.offsetMin;
                root.offsetMax = screenRect.offsetMax;
                root.localRotation = screenRect.localRotation;
                root.localScale = screenRect.localScale;

                _warp = AddLayer<AnklagerWarpImage>(root, "Warp", 0f);
                _warp.gameObject.SetActive(false);

                if (!_vignetteLoaded)
                {
                    _vignetteLoaded = true;
                    _vignetteTexture = AnklagerAssets.Texture(AnklagerBundleNames.VignetteTexture);
                }

                if (_vignetteTexture != null)
                {
                    _vignette = AddLayer<RawImage>(root, "Vignette", G.VignetteOverscan);
                    _vignette.texture = _vignetteTexture;
                    _vignette.color = Color.clear;
                }

                _white = AddLayer<Image>(root, "White", 0f);
                _white.color = Color.clear;
            }
            catch (Exception e)
            {
                Plugin.ErrorOnce("guilt-screen", $"[{PluginInfo.PLUGIN_NAME}] The guilt screen images could not be made; no warp, dark edges or white-out: {e.Message}");
                DestroyImages();
                _screenFailed = true;
            }
        }

        private static T AddLayer<T>(RectTransform parent, string name, float overscan) where T : Graphic
        {
            var layer = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)layer.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(-overscan, -overscan);
            rect.anchorMax = new Vector2(1f + overscan, 1f + overscan);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            T graphic = layer.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        // Idempotent and cheap when nothing exists. A failure is not retried until the guilt has cleared.
        private void DestroyScreen()
        {
            DestroyVolume();
            DestroyImages();
        }

        private void DestroyVolume()
        {
            if (_volumeHost != null)
                Destroy(_volumeHost);
            if (_colour != null)
                Destroy(_colour);
            if (_lift != null)
                Destroy(_lift);
            if (_bloom != null)
                Destroy(_bloom);
            if (_blur != null)
                Destroy(_blur);
            if (_profile != null)
                Destroy(_profile);

            _volumeHost = null;
            _profile = null;
            _colour = null;
            _lift = null;
            _bloom = null;
            _blur = null;
        }

        private void DestroyImages()
        {
            if (_screenRoot != null)
                Destroy(_screenRoot);
            _screenRoot = null;
            _gameView = null;
            _warp = null;
            _vignette = null;
            _white = null;
        }
    }
}

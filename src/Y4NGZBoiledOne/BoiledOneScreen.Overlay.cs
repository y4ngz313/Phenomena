using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Y4NGZBoiledOne
{
    // The dim, D26 proximity edge/ghost flicker, Stage 3 live 3D nightmare strobe (+ subtle
    // screenvis face flicker), Stage 4 reckoning flash, D25 disappearance glitch-blink PNG flash,
    // and whisper smear, drawn on the vanilla HUD canvas.
    internal sealed partial class BoiledOneScreen
    {
        private GameObject _overlayRoot;
        private Image _dimImage;
        private Image _proximityEdgeImage;
        private RawImage _proximityGhostImage;
        private Image _strobeImage;
        private RawImage _faceFlickerImage;
        private Image _reckoningFlashImage;
        private Image _vanishBackdropImage;
        private RawImage _vanishGlitchImage;

        private bool _dimRunning;
        private float _dimStart;

        private bool _flashRunning;
        private float _flashStart;
        private int _faceFrameOffset;
        private int _shownFaceFrame = -1;

        private bool _reckoningRunning;
        private float _reckoningStart;

        // D25 disappearance glitch-blink state + placement mesh-hide latch (prevents 1-frame pop-back
        // on high-latency clients if Placed=false arrives slightly after the 0.32 s blink ends).
        private bool _vanishRunning;
        private float _vanishStart;
        private ushort _vanishPlacement;
        private int _vanishSeed;
        private int _shownVanishSlot = -1;
        private bool _hasHiddenPlacement;
        private ushort _hiddenPlacement;

        private float _proximityDangerStrength;
        private int _shownProximityGhostFrame = -1;

        // The smear: an accumulation of the game view, shown just above it and below the HUD.
        // Both render textures hold alpha 1 in every pixel, so no blend depends on the alpha the
        // game view happens to carry.
        private RawImage _smearScreen;
        private GameObject _smearObject;
        private RawImage _smearImage;
        private RenderTexture _smearAccumulation;
        private RenderTexture _smearScratch;
        private Material _smearOpaqueMaterial;
        private Material _smearBlendMaterial;
        private bool _smearRunning;
        private float _smearStart;
        private float _nextSmearBlend;

        /// <summary>
        /// Pure read: true once the D25 vanish blink has reached its 0.10 s peak for
        /// <paramref name="currentPlacement"/> (or remains latched until the host's
        /// <c>Placed = false</c> snapshot clears the latch).
        /// </summary>
        internal bool VanishHidesMeshFor(ushort currentPlacement)
        {
            if (_vanishRunning && _vanishPlacement == currentPlacement
                && BoiledOneScreenCurves.VanishShouldHideMesh(Time.time - _vanishStart))
            {
                return true;
            }

            return _hasHiddenPlacement && _hiddenPlacement == currentPlacement;
        }

        /// <summary>Clears the local vanish mesh-hide latch once the snapshot confirms Boiled One is gone or moved.</summary>
        internal void ClearVanishMeshLatch()
        {
            _hasHiddenPlacement = false;
        }

        private bool IsVanishHidingCurrentPlacement()
            => _ai != null && VanishHidesMeshFor(_ai.CurrentPlacement);

        private void StartDim()
        {
            _dimRunning = true;
            _dimStart = Time.time;
            EnsureOverlay();
        }

        private void StartNightmareVision(int faceFrameOffset)
        {
            _flashRunning = true;
            _flashStart = Time.time;
            _faceFrameOffset = faceFrameOffset;
            _shownFaceFrame = -1;
            EnsureOverlay();
        }

        private void StartReckoningFlash()
        {
            _reckoningRunning = true;
            _reckoningStart = Time.time;
            EnsureOverlay();
        }

        private void EndReckoningFlash()
        {
            _reckoningRunning = false;
        }

        private void StartVanishBlink(ushort placement, int seed)
        {
            _vanishRunning = true;
            _vanishStart = Time.time;
            _vanishPlacement = placement;
            _vanishSeed = seed;
            _shownVanishSlot = -1;
            EnsureOverlay();
        }

        private void EndVanishBlink(bool keepMeshLatch)
        {
            if (keepMeshLatch && _vanishRunning)
            {
                _hasHiddenPlacement = true;
                _hiddenPlacement = _vanishPlacement;
            }
            else if (!keepMeshLatch)
            {
                _hasHiddenPlacement = false;
            }

            if (!_vanishRunning)
                return;

            _vanishRunning = false;
            _shownVanishSlot = -1;
            if (_vanishSource != null && _vanishSource.isPlaying)
                _vanishSource.Stop();
        }

        // Ends the live 3D nightmare vision, hides its strobe/flicker, zeros its volume, destroys
        // the temporary rim light and stops the scream.
        private void EndFlash()
        {
            if (!_flashRunning)
                return;

            _flashRunning = false;
            _shownFaceFrame = -1;
            ZeroNightmareVolume();
            DestroyNightmareLight();
            if (_screamSource != null)
                _screamSource.Stop();
        }

        private void UpdateOverlay()
        {
            if (_dimRunning)
            {
                float elapsed = Time.time - _dimStart;
                if (elapsed >= BoiledOneExhaustionTuning.DimSeconds)
                    _dimRunning = false;
                else if (_dimImage != null)
                    _dimImage.color = new Color(0f, 0f, 0f, BoiledOneScreenCurves.DimAlpha(elapsed));
            }

            float proxEdgeAlpha = 0f;
            float proxGhostAlpha = 0f;
            bool showProxGhost = false;
            if (_proximityDangerStrength > 0f && !_flashRunning && !_vanishRunning)
            {
                EnsureOverlay();
                proxEdgeAlpha = BoiledOneScreenCurves.ProximityEdgeFlickerAlpha(_proximityDangerStrength, Time.time);
                if (_proximityEdgeImage != null && proxEdgeAlpha > 0f)
                    _proximityEdgeImage.color = new Color(0.28f, 0.01f, 0.01f, proxEdgeAlpha);

                proxGhostAlpha = BoiledOneScreenCurves.ProximityGhostFlickerAlpha(_proximityDangerStrength, Time.time);
                if (proxGhostAlpha > 0f && _proximityGhostImage != null)
                {
                    int frame = (int)(Time.time * 18f) % BoiledOneExhaustionTuning.ScareFrameCount;
                    Texture2D texture = BoiledOneScreenAssets.StaticSilhouetteFrames[frame];
                    if (texture != null)
                    {
                        if (frame != _shownProximityGhostFrame)
                        {
                            _shownProximityGhostFrame = frame;
                            _proximityGhostImage.texture = texture;
                        }

                        _proximityGhostImage.color = new Color(0.95f, 0.18f, 0.14f, proxGhostAlpha);
                        showProxGhost = true;
                    }
                }
            }

            float strobeAlpha = 0f;
            float faceAlpha = 0f;
            bool showFace = false;
            if (_flashRunning)
            {
                float elapsed = Time.time - _flashStart;
                if (!BoiledOneScreenCurves.NightmareActive(elapsed))
                {
                    EndFlash();
                }
                else
                {
                    strobeAlpha = BoiledOneScreenCurves.NightmareStrobeBlackAlpha(elapsed);
                    if (_strobeImage != null && strobeAlpha > 0f)
                        _strobeImage.color = new Color(0f, 0f, 0f, strobeAlpha);

                    faceAlpha = BoiledOneScreenCurves.NightmareFaceFlickerAlpha(elapsed);
                    int frame = BoiledOneScreenCurves.NightmareFaceFrameIndex(elapsed, _faceFrameOffset);
                    if (faceAlpha > 0f && frame >= 0 && _faceFlickerImage != null)
                    {
                        Texture2D texture = BoiledOneScreenAssets.FaceFlickerFrames[frame];
                        if (texture != null)
                        {
                            if (frame != _shownFaceFrame)
                            {
                                _shownFaceFrame = frame;
                                _faceFlickerImage.texture = texture;
                            }
                            _faceFlickerImage.color = new Color(1f, 0.85f, 0.85f, faceAlpha);
                            showFace = true;
                        }
                    }
                }
            }

            float reckoningAlpha = 0f;
            if (_reckoningRunning)
            {
                float elapsed = Time.time - _reckoningStart;
                reckoningAlpha = BoiledOneScreenCurves.ReckoningFlashAlpha(elapsed);
                if (reckoningAlpha <= 0f)
                    _reckoningRunning = false;
                else if (_reckoningFlashImage != null)
                    _reckoningFlashImage.color = new Color(0.16f, 0.01f, 0.01f, reckoningAlpha);
            }

            float vanishBackdropAlpha = 0f;
            bool showVanishGlitch = false;
            if (_vanishRunning)
            {
                float elapsed = Time.time - _vanishStart;
                if (BoiledOneScreenCurves.VanishShouldHideMesh(elapsed))
                {
                    bool firstLatch = !_hasHiddenPlacement || _hiddenPlacement != _vanishPlacement;
                    _hasHiddenPlacement = true;
                    _hiddenPlacement = _vanishPlacement;
                    if (firstLatch && _ai != null)
                        _ai.RefreshPresentation();
                }

                if (!BoiledOneScreenCurves.VanishBlinkActive(elapsed))
                {
                    EndVanishBlink(keepMeshLatch: true);
                }
                else
                {
                    vanishBackdropAlpha = BoiledOneScreenCurves.VanishBackdropAlpha(elapsed);
                    if (_vanishBackdropImage != null && vanishBackdropAlpha > 0f)
                        _vanishBackdropImage.color = new Color(0.10f, 0.0f, 0.0f, vanishBackdropAlpha);

                    int slot = BoiledOneScreenCurves.VanishGlitchFrameSlot(elapsed);
                    float glitchAlpha = BoiledOneScreenCurves.VanishGlitchAlpha(elapsed);
                    if (slot >= 0 && glitchAlpha > 0f && _vanishGlitchImage != null)
                    {
                        Texture2D texture = BoiledOneScreenAssets.VanishFrame(slot, _vanishSeed);
                        if (texture != null)
                        {
                            if (slot != _shownVanishSlot)
                            {
                                _shownVanishSlot = slot;
                                _vanishGlitchImage.texture = texture;
                            }

                            _vanishGlitchImage.color = new Color(1.0f, 0.28f, 0.24f, glitchAlpha);
                            showVanishGlitch = true;
                        }
                    }
                }
            }

            if (_overlayRoot == null)
                return;

            bool showProxEdge = proxEdgeAlpha > 0f;
            bool showStrobe = _flashRunning && strobeAlpha > 0f;
            bool showReckoning = _reckoningRunning && reckoningAlpha > 0f;
            bool showVanishBackdrop = _vanishRunning && vanishBackdropAlpha > 0f;

            Show(_dimImage, _dimRunning);
            Show(_proximityEdgeImage, showProxEdge);
            Show(_proximityGhostImage, showProxGhost);
            Show(_strobeImage, showStrobe);
            Show(_faceFlickerImage, showFace);
            Show(_reckoningFlashImage, showReckoning);
            Show(_vanishBackdropImage, showVanishBackdrop);
            Show(_vanishGlitchImage, showVanishGlitch);

            bool show = _dimRunning || showProxEdge || showProxGhost || showStrobe
                || showFace || showReckoning || showVanishBackdrop || showVanishGlitch;
            if (_overlayRoot.activeSelf == show)
                return;

            _overlayRoot.SetActive(show);
            if (show)
                _overlayRoot.transform.SetAsLastSibling();
        }

        private static void Show(Graphic graphic, bool show)
        {
            if (graphic != null && graphic.gameObject.activeSelf != show)
                graphic.gameObject.SetActive(show);
        }

        // One full-screen root, last on the HUD canvas, holding the dim, proximity flicker, nightmare
        // strobe/face flicker, Stage 4 reckoning flash and D25 vanish glitch-blink layers.
        private void EnsureOverlay()
        {
            if (_overlayRoot != null)
                return;

            HUDManager hud = HUDManager.Instance;
            RawImage screen = hud != null ? hud.playerScreenTexture : null;
            Canvas canvas = screen != null ? screen.canvas : null;
            if (canvas == null)
                return;

            try
            {
                _overlayRoot = new GameObject("BoiledOneScreen", typeof(RectTransform));
                RectTransform root = (RectTransform)_overlayRoot.transform;
                root.SetParent(canvas.transform, false);
                Stretch(root);
                root.SetAsLastSibling();

                _dimImage = AddLayer<Image>(root, "Dim");
                _dimImage.color = Color.clear;
                _proximityEdgeImage = AddLayer<Image>(root, "ProximityEdge");
                _proximityEdgeImage.color = Color.clear;
                _proximityGhostImage = AddLayer<RawImage>(root, "ProximityGhost");
                _proximityGhostImage.uvRect = new Rect(0f, 0f, BoiledOneExhaustionTuning.ScareUvWidth, 1f);
                _proximityGhostImage.color = Color.clear;
                _strobeImage = AddLayer<Image>(root, "NightmareStrobe");
                _strobeImage.color = Color.clear;
                _faceFlickerImage = AddLayer<RawImage>(root, "NightmareFaceFlicker");
                _faceFlickerImage.uvRect = new Rect(0f, 0f, BoiledOneExhaustionTuning.ScareUvWidth, 1f);
                _faceFlickerImage.color = Color.clear;
                _reckoningFlashImage = AddLayer<Image>(root, "ReckoningFlash");
                _reckoningFlashImage.color = Color.clear;
                _vanishBackdropImage = AddLayer<Image>(root, "VanishBackdrop");
                _vanishBackdropImage.color = Color.clear;
                _vanishGlitchImage = AddLayer<RawImage>(root, "VanishGlitch");
                _vanishGlitchImage.uvRect = new Rect(0f, 0f, BoiledOneExhaustionTuning.ScareUvWidth, 1f);
                _vanishGlitchImage.color = Color.clear;

                _dimImage.gameObject.SetActive(false);
                _proximityEdgeImage.gameObject.SetActive(false);
                _proximityGhostImage.gameObject.SetActive(false);
                _strobeImage.gameObject.SetActive(false);
                _faceFlickerImage.gameObject.SetActive(false);
                _reckoningFlashImage.gameObject.SetActive(false);
                _vanishBackdropImage.gameObject.SetActive(false);
                _vanishGlitchImage.gameObject.SetActive(false);
                _overlayRoot.SetActive(false);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"The Boiled One screen overlay could not be created; no dim, vanish or nightmare strobe this time: {e.Message}");
                DestroyOverlay();
            }
        }

        private static T AddLayer<T>(RectTransform parent, string name) where T : Graphic
        {
            var layer = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)layer.transform;
            rect.SetParent(parent, false);
            Stretch(rect);
            T graphic = layer.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private void DestroyOverlay()
        {
            _dimRunning = false;
            _proximityDangerStrength = 0f;
            _shownProximityGhostFrame = -1;
            EndReckoningFlash();
            EndVanishBlink(keepMeshLatch: false);
            EndFlash();
            if (_overlayRoot != null)
                Destroy(_overlayRoot);
            _overlayRoot = null;
            _dimImage = null;
            _proximityEdgeImage = null;
            _proximityGhostImage = null;
            _strobeImage = null;
            _faceFlickerImage = null;
            _reckoningFlashImage = null;
            _vanishBackdropImage = null;
            _vanishGlitchImage = null;
        }

        // Restarts the rise. The accumulation and its image are made at the first start and kept
        // until the smear ends.
        private void StartSmear()
        {
            _smearStart = Time.time;
            if (_smearAccumulation != null)
            {
                _smearRunning = true;
                return;
            }

            HUDManager hud = HUDManager.Instance;
            RawImage screen = hud != null ? hud.playerScreenTexture : null;
            RenderTexture source = screen != null ? screen.texture as RenderTexture : null;
            if (source == null || screen.rectTransform.parent == null)
                return;

            try
            {
                RenderTextureDescriptor descriptor = source.descriptor;
                descriptor.depthBufferBits = 0;
                descriptor.msaaSamples = 1;
                descriptor.bindMS = false;
                _smearAccumulation = new RenderTexture(descriptor) { name = "BoiledOneSmear" };
                _smearAccumulation.Create();
                _smearScratch = new RenderTexture(descriptor) { name = "BoiledOneSmearScratch" };
                _smearScratch.Create();

                // UI/Default outputs (tint * (texel + _TextureSampleAdd)) with its rgb multiplied by
                // its alpha, blended One / OneMinusSrcAlpha. The opaque pass writes alpha only:
                // texel alpha + 1 clamps to 1. The blend pass writes rgb only, at the tint's alpha,
                // from a source whose alpha is 1, so the accumulation's alpha stays 1.
                Shader shader = Shader.Find("UI/Default");
                if (shader == null)
                    throw new InvalidOperationException("the UI/Default shader was not found");
                _smearOpaqueMaterial = new Material(shader) { color = Color.white };
                _smearOpaqueMaterial.SetVector("_TextureSampleAdd", new Vector4(0f, 0f, 0f, 1f));
                _smearOpaqueMaterial.SetFloat("_ColorMask", (float)ColorWriteMask.Alpha);
                _smearBlendMaterial = new Material(shader)
                {
                    color = new Color(1f, 1f, 1f, BoiledOneExhaustionTuning.SmearAddAlpha),
                };
                _smearBlendMaterial.SetVector("_TextureSampleAdd", Vector4.zero);
                _smearBlendMaterial.SetFloat("_ColorMask",
                    (float)(ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue));

                // Seeded with an opaque copy, so the first blends smear the current view, not black.
                CopyOpaque(source, _smearAccumulation);

                // The sibling right after the game view, on its rect, so the HUD stays sharp above it.
                _smearObject = new GameObject("BoiledOneSmear", typeof(RectTransform));
                RectTransform rect = (RectTransform)_smearObject.transform;
                RectTransform screenRect = screen.rectTransform;
                rect.SetParent(screenRect.parent, false);
                rect.SetSiblingIndex(screenRect.GetSiblingIndex() + 1);
                rect.anchorMin = screenRect.anchorMin;
                rect.anchorMax = screenRect.anchorMax;
                rect.pivot = screenRect.pivot;
                rect.offsetMin = screenRect.offsetMin;
                rect.offsetMax = screenRect.offsetMax;
                rect.localRotation = screenRect.localRotation;
                rect.localScale = screenRect.localScale;

                _smearImage = _smearObject.AddComponent<RawImage>();
                _smearImage.raycastTarget = false;
                _smearImage.texture = _smearAccumulation;
                _smearImage.uvRect = screen.uvRect;
                _smearImage.color = new Color(1f, 1f, 1f, 0f);

                _smearScreen = screen;
                _nextSmearBlend = Time.time + BoiledOneExhaustionTuning.SmearUpdateSeconds;
                _smearRunning = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"The Boiled One whisper smear could not be created; no smear this whisper: {e.Message}");
                EndSmear();
            }
        }

        // GMod's DrawMotionBlur: every update the game view is blended into the accumulation at
        // a low alpha, and the accumulation is drawn over the view at the smear's amount.
        private void UpdateSmear()
        {
            if (!_smearRunning)
                return;

            float elapsed = Time.time - _smearStart;
            float amount = BoiledOneScreenCurves.SmearAmount(elapsed);
            if ((amount <= 0f && elapsed > 0f) || _smearImage == null || _smearScreen == null)
            {
                EndSmear();
                return;
            }

            if (Time.time >= _nextSmearBlend)
            {
                _nextSmearBlend = Time.time + BoiledOneExhaustionTuning.SmearUpdateSeconds;
                Texture view = _smearScreen.texture;
                if (view != null)
                {
                    CopyOpaque(view, _smearScratch);
                    Graphics.Blit(_smearScratch, _smearAccumulation, _smearBlendMaterial);
                }
            }

            _smearImage.color = new Color(1f, 1f, 1f, amount * BoiledOneExhaustionTuning.SmearMaxAmount);
        }

        // An exact copy of the rgb with alpha 1.
        private void CopyOpaque(Texture source, RenderTexture target)
        {
            Graphics.Blit(source, target);
            Graphics.Blit(source, target, _smearOpaqueMaterial);
        }

        private void EndSmear()
        {
            _smearRunning = false;
            if (_smearObject != null)
                Destroy(_smearObject);
            if (_smearOpaqueMaterial != null)
                Destroy(_smearOpaqueMaterial);
            if (_smearBlendMaterial != null)
                Destroy(_smearBlendMaterial);
            // The image that shows the accumulation is destroyed before the next render, so
            // nothing re-creates it.
            DestroyTexture(_smearAccumulation);
            DestroyTexture(_smearScratch);

            _smearScreen = null;
            _smearObject = null;
            _smearImage = null;
            _smearOpaqueMaterial = null;
            _smearBlendMaterial = null;
            _smearAccumulation = null;
            _smearScratch = null;
        }

        private static void DestroyTexture(RenderTexture texture)
        {
            if (texture == null)
                return;

            texture.Release();
            Destroy(texture);
        }
    }
}

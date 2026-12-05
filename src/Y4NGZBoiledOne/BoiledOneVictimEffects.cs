using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// The kill's black overlay, optional D26 proximity lunge flash (0.18 s crimson-black lunge +
    /// screaming face snap), and 2D sounds, on the victim's machine only. One instance at most,
    /// created on first use on its own GameObject that is not under the creature, because the death
    /// fade and its sound outlast the kill sequence and may outlast the creature. The overlay sits
    /// under the HUD canvas, as its last child, or on its own overlay canvas when there is no HUD.
    /// The object destroys itself, with the overlay, once the fade/lunge is over and no sound plays.
    /// </summary>
    internal sealed class BoiledOneVictimEffects : MonoBehaviour
    {
        private const string AudioPathPrefix = "Assets/Y4NGZ/BoiledOne/Audio/";
        private const string AudioPathSuffix = ".wav";

        // Loaded clips by name; a clip the bundle lacks is kept as null, so it warns once.
        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static BoiledOneVictimEffects _instance;

        private AudioSource _source;
        private AudioSource _lungeSource;
        private GameObject _overlayRoot;
        private Image _overlay;
        private Image _lungeBackdrop;
        private RawImage _lungeFace;
        private bool _fading;
        private float _fadeSeconds;
        private bool _lunging;
        private float _lungeSeconds;
        private int _lungeStartOffset;
        private int _shownLungeSlot = -1;

        /// <summary>(Re)starts a plain fade from black now; clears any active proximity lunge flash.</summary>
        internal static void FadeFromBlack()
        {
            BoiledOneVictimEffects effects = GetOrCreate();
            effects.StopLunge();
            effects._fadeSeconds = 0f;
            effects._fading = true;
            effects.SetOverlayAlpha(BoiledOneKillTimeline.FadeAlpha(0f));
        }

        /// <summary>
        /// D26 proximity kill entry: starts the fade from black underneath a crisp 0.18 s
        /// crimson-black lunge flash + screaming Boiled One face snap bridging cleanly into
        /// <see cref="BoiledOneVictimHold"/>.
        /// </summary>
        internal static void LungeFlashIntoFade()
        {
            BoiledOneVictimEffects effects = GetOrCreate();
            effects._fadeSeconds = 0f;
            effects._fading = true;
            effects.SetOverlayAlpha(BoiledOneKillTimeline.FadeAlpha(0f));

            BoiledOneScreenAssets.EnsureLoaded();
            effects._lungeSeconds = 0f;
            effects._lunging = true;
            effects._lungeStartOffset = Random.Range(0, BoiledOneScreenAssets.LungeFaceFrames.Length);
            effects._shownLungeSlot = -1;
            effects.ApplyLungeFrame(0f);

            AudioClip sting = LoadClip("scream");
            if (sting != null && effects._lungeSource != null)
            {
                effects._lungeSource.Stop();
                effects._lungeSource.clip = sting;
                effects._lungeSource.volume = BoiledOneKillTimeline.ProximityLungeAudioVolume;
                effects._lungeSource.pitch = 1.15f;
                effects._lungeSource.Play();
            }
        }

        /// <summary>
        /// Plays the bundle's <c>Audio/<paramref name="clipName"/>.wav</c> once, unspatialised, on
        /// vanilla's UI mixer group. A clip the bundle lacks is skipped.
        /// </summary>
        internal static void Play(string clipName)
        {
            AudioClip clip = LoadClip(clipName);
            if (clip != null)
                GetOrCreate()._source.PlayOneShot(clip);
        }

        /// <summary>Removes the overlay and stops every sound at once.</summary>
        internal static void Clear()
        {
            BoiledOneVictimEffects effects = _instance;
            _instance = null;
            if (effects == null)
                return;

            if (effects._source != null)
                effects._source.Stop();
            if (effects._lungeSource != null)
                effects._lungeSource.Stop();
            // Destroy lands at the end of the frame; until then its Update must not rebuild the overlay.
            effects._fading = false;
            effects._lunging = false;
            effects.enabled = false;
            effects.DestroyOverlay();
            Destroy(effects.gameObject);
        }

        private static BoiledOneVictimEffects GetOrCreate()
        {
            if (_instance != null)
                return _instance;

            var go = new GameObject("BoiledOneVictimEffects");
            var source = AddAudioSource(go);
            var lungeSource = AddAudioSource(go);

            _instance = go.AddComponent<BoiledOneVictimEffects>();
            _instance._source = source;
            _instance._lungeSource = lungeSource;
            return _instance;
        }

        private static AudioSource AddAudioSource(GameObject go)
        {
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.volume = 1f;
            HUDManager hud = HUDManager.Instance;
            if (hud != null && hud.UIAudio != null)
                source.outputAudioMixerGroup = hud.UIAudio.outputAudioMixerGroup;
            return source;
        }

        private static AudioClip LoadClip(string clipName)
        {
            if (Clips.TryGetValue(clipName, out AudioClip clip))
                return clip;

            string path = AudioPathPrefix + clipName + AudioPathSuffix;
            clip = Plugin.ModAssets != null ? Plugin.ModAssets.LoadAsset<AudioClip>(path) : null;
            if (clip == null)
                Plugin.Log.LogWarning($"[{PluginInfo.PLUGIN_NAME}] {Plugin.BundleFilename} has no {path}; the kill plays without it.");
            Clips[clipName] = clip;
            return clip;
        }

        private void Update()
        {
            if (_fading)
            {
                _fadeSeconds += Time.deltaTime;
                float alpha = BoiledOneKillTimeline.FadeAlpha(_fadeSeconds);
                SetOverlayAlpha(alpha);
                _fading = alpha > 0f;
            }

            if (_lunging)
            {
                _lungeSeconds += Time.deltaTime;
                if (!BoiledOneKillTimeline.ProximityLungeActive(_lungeSeconds))
                {
                    StopLunge();
                }
                else
                {
                    ApplyLungeFrame(_lungeSeconds);
                }
            }

            bool playing = (_source != null && _source.isPlaying)
                || (_lungeSource != null && _lungeSource.isPlaying);
            if (!_fading && !_lunging && !playing)
                Destroy(gameObject);
        }

        private void ApplyLungeFrame(float elapsed)
        {
            if (_overlay == null)
                CreateOverlay();

            float backdropAlpha = BoiledOneKillTimeline.ProximityLungeBackdropAlpha(elapsed);
            if (_lungeBackdrop != null)
            {
                bool showBackdrop = backdropAlpha > 0f;
                if (_lungeBackdrop.gameObject.activeSelf != showBackdrop)
                    _lungeBackdrop.gameObject.SetActive(showBackdrop);
                if (showBackdrop)
                    _lungeBackdrop.color = new Color(0.32f, 0.01f, 0.01f, backdropAlpha);
            }

            int slot = BoiledOneKillTimeline.ProximityLungeFaceSlot(elapsed);
            float faceAlpha = BoiledOneKillTimeline.ProximityLungeFaceAlpha(elapsed);
            bool showFace = false;
            if (_lungeFace != null && slot >= 0 && faceAlpha > 0f)
            {
                Texture2D[] frames = BoiledOneScreenAssets.LungeFaceFrames;
                if (frames.Length > 0)
                {
                    Texture2D texture = frames[(_lungeStartOffset + slot) % frames.Length];
                    if (texture != null)
                    {
                        if (slot != _shownLungeSlot)
                        {
                            _shownLungeSlot = slot;
                            _lungeFace.texture = texture;
                        }

                        _lungeFace.color = new Color(1.0f, 0.24f, 0.20f, faceAlpha);
                        showFace = true;
                    }
                }
            }

            if (_lungeFace != null && _lungeFace.gameObject.activeSelf != showFace)
                _lungeFace.gameObject.SetActive(showFace);
        }

        private void StopLunge()
        {
            _lunging = false;
            _shownLungeSlot = -1;
            if (_lungeSource != null && _lungeSource.isPlaying)
                _lungeSource.Stop();
            if (_lungeBackdrop != null && _lungeBackdrop.gameObject.activeSelf)
                _lungeBackdrop.gameObject.SetActive(false);
            if (_lungeFace != null && _lungeFace.gameObject.activeSelf)
                _lungeFace.gameObject.SetActive(false);
        }

        private void SetOverlayAlpha(float alpha)
        {
            if (_overlay == null)
                CreateOverlay();
            _overlay.color = new Color(0f, 0f, 0f, alpha);
        }

        private void CreateOverlay()
        {
            Canvas parentCanvas = null;
            HUDManager hud = HUDManager.Instance;
            if (hud != null && hud.playerScreenTexture != null)
                parentCanvas = hud.playerScreenTexture.canvas;

            DestroyOverlay();
            _overlayRoot = new GameObject("BoiledOneVictimOverlay");
            if (parentCanvas != null)
            {
                _overlayRoot.transform.SetParent(parentCanvas.transform, false);
                _overlayRoot.transform.SetAsLastSibling();
            }
            else
            {
                var canvas = _overlayRoot.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 650;

                var scaler = _overlayRoot.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
            }

            var rect = _overlayRoot.GetComponent<RectTransform>();
            if (rect == null)
                rect = _overlayRoot.AddComponent<RectTransform>();
            Stretch(rect);

            _overlay = _overlayRoot.AddComponent<Image>();
            _overlay.raycastTarget = false;

            _lungeBackdrop = AddChildGraphic<Image>(rect, "ProximityLungeBackdrop");
            _lungeBackdrop.color = Color.clear;
            _lungeBackdrop.gameObject.SetActive(false);

            _lungeFace = AddChildGraphic<RawImage>(rect, "ProximityLungeFace");
            _lungeFace.uvRect = new Rect(0f, 0f, BoiledOneKillTimeline.ProximityLungeUvWidth, 1f);
            _lungeFace.color = Color.clear;
            _lungeFace.gameObject.SetActive(false);
        }

        private static T AddChildGraphic<T>(RectTransform parent, string name) where T : Graphic
        {
            var go = new GameObject(name, typeof(RectTransform));
            var childRect = (RectTransform)go.transform;
            childRect.SetParent(parent, false);
            Stretch(childRect);
            T graphic = go.AddComponent<T>();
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
            if (_overlayRoot != null)
                Destroy(_overlayRoot);
            _overlayRoot = null;
            _overlay = null;
            _lungeBackdrop = null;
            _lungeFace = null;
        }

        private void OnDestroy()
        {
            DestroyOverlay();
            if (_instance == this)
                _instance = null;
        }
    }
}

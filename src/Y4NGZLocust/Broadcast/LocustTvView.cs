using System;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Object = UnityEngine.Object;

namespace Y4NGZLocust.Broadcast
{
    // One local facility TV built from the LocustTV prefab at its slot pose on every machine; never networked
    // and never a child of the creature. Each instance tracks its own index, pose, screen centre, interact trigger
    // and spatial audio cleanly with zero static screen-centre cache.
    internal sealed class LocustTvView : IDisposable
    {
        private const string ScreenDarkPath = "VisualRoot/LocustTV/Screen1";
        internal const string ScreenLivePath = "VisualRoot/LocustTV/Screen2";
        private const string ScreenBrokenPath = "VisualRoot/LocustTV/Screen3";
        // The vanilla action a player presses on the trigger (InteractTrigger with holdInteraction off).
        private const string InteractAction = "Interact";
        // InteractableObject: blocks players, ignored by weapon and line-of-sight masks.
        private const int InteractableObjectLayer = 9;
        private const float StaticLoopVolume = 0.85f;
        private const float PictureLoopVolume = 1f;
        private const float VoiceVolume = 1f;

        internal static readonly int UnlitColorMapId = Shader.PropertyToID("_UnlitColorMap");

        private static Sprite s_hoverIcon;
        private static bool s_warnedNoIcon;

        private readonly GameObject _root;
        private readonly InteractTrigger _trigger;
        private readonly GameObject _screenDark;
        private readonly GameObject _screenLive;
        private readonly GameObject _screenBroken;
        private readonly Material _screenMaterial;
        private readonly Texture _picture;
        private readonly ScreenAudio _sound;
        private readonly bool _hasIcon;
        private ScreenState? _screen;
        private Texture _appliedTexture;
        private float _appliedScaleX;
        private float _appliedScaleY;
        private float _appliedOffsetX;
        private float _appliedOffsetY;
        private long _speechSlot = long.MinValue;
        private bool _disposed;
        // The Interact label the hover tip shows now.
        private string _key;

        internal byte TvIndex { get; }
        internal TvPose Pose { get; }
        internal Vector3 ScreenCentreLocal { get; }
        internal Vector3 Forward { get; }

        private LocustTvView(byte tvIndex, TvPose pose, Action<byte> switchOff)
        {
            TvIndex = tvIndex;
            Pose = pose;
            Quaternion rotation = Quaternion.Euler(0f, pose.Yaw, 0f);
            Forward = rotation * Vector3.forward;

            _root = Object.Instantiate(Plugin.LocustTvPrefab, pose.Position, rotation);
            _root.name = $"LocustTV (broadcast #{tvIndex + 1})";
            _root.layer = InteractableObjectLayer;
            _root.tag = "InteractTrigger";

            _screenDark = _root.transform.Find(ScreenDarkPath).gameObject;
            Transform live = _root.transform.Find(ScreenLivePath);
            _screenLive = live.gameObject;
            _screenBroken = _root.transform.Find(ScreenBrokenPath).gameObject;
            Renderer liveRenderer = live.GetComponent<Renderer>();
            _picture = liveRenderer.sharedMaterial.GetTexture(UnlitColorMapId);
            _screenMaterial = new Material(liveRenderer.sharedMaterial);
            liveRenderer.sharedMaterial = _screenMaterial;
            _appliedTexture = _picture;
            _appliedScaleX = 1f;
            _appliedScaleY = 1f;
            _appliedOffsetX = 0f;
            _appliedOffsetY = 0f;

            MeshFilter liveMesh = live.GetComponent<MeshFilter>();
            ScreenCentreLocal = liveMesh != null && liveMesh.sharedMesh != null
                ? _root.transform.InverseTransformPoint(live.TransformPoint(liveMesh.sharedMesh.bounds.center))
                : new Vector3(TvGeometry.ScreenCentreX, TvGeometry.ScreenCentreY, TvGeometry.ScreenZ);

            byte capturedIndex = tvIndex;
            _trigger = AddSwitchOffTrigger(_root, () => switchOff(capturedIndex));
            _hasIcon = _trigger.hoverIcon != null;

            float maxDistance = Plugin.ModConfig != null
                ? Plugin.ModConfig.TvAudioMaxDistance.Value
                : BroadcastSettings.DefaultTvAudioMaxDistance;
            _sound = new ScreenAudio(_root.transform, $"Tv{tvIndex + 1}", ScreenCentreLocal,
                ScreenAudio.FacilityMinDistance, maxDistance, useFacilityRolloff: true);
            Plugin.Log.LogInfo($"Locust TV #{tvIndex + 1} built at {pose.Position} yaw {pose.Yaw:0.#}");
        }

        // Checks the prefab parts the view drives once at load. False clears the TV prefab, and the server
        // then removes every instance of The Locust that spawns (LocustAI.TickBroadcastServer).
        internal static bool Prepare(GameObject prefab)
        {
            Transform dark = prefab.transform.Find(ScreenDarkPath);
            Transform live = prefab.transform.Find(ScreenLivePath);
            Transform broken = prefab.transform.Find(ScreenBrokenPath);
            MeshFilter mesh = live != null ? live.GetComponent<MeshFilter>() : null;
            Renderer renderer = live != null ? live.GetComponent<Renderer>() : null;
            if (dark == null || broken == null || mesh == null || mesh.sharedMesh == null || renderer == null || renderer.sharedMaterial == null)
            {
                Plugin.Log.LogWarning($"LocustTV prefab lacks {ScreenDarkPath}, {ScreenBrokenPath}, or a mesh, renderer and material on {ScreenLivePath}; every instance of The Locust that spawns is removed again.");
                return false;
            }

            TvScreenAtlases.Load(Plugin.ModAssets);
            return true;
        }

        // Null when the bundle has no usable TV prefab.
        internal static LocustTvView Create(byte tvIndex, TvPose pose, Action<byte> switchOff)
        {
            return Plugin.LocustTvPrefab != null ? new LocustTvView(tvIndex, pose, switchOff) : null;
        }

        // World point on this TV's screen normal, depthInFront metres in front of this instance's measured screen centre.
        internal Vector3 ScreenWorldPoint(float depthInFront)
        {
            return Pose.Position + Quaternion.Euler(0f, Pose.Yaw, 0f) * (ScreenCentreLocal + Vector3.forward * depthInFront);
        }

        // Geometry-only fallback point when no instantiated view is available.
        internal static Vector3 GeometryScreenPoint(TvPose pose, float depthInFront)
        {
            return pose.Position + Quaternion.Euler(0f, pose.Yaw, 0f)
                * new Vector3(TvGeometry.ScreenCentreX, TvGeometry.ScreenCentreY, TvGeometry.ScreenZ + depthInFront);
        }

        internal void Tick(in TvSlotSnapshot slot, float charge01, bool isEmerging, bool manifested, double now)
        {
            if (_disposed || _root == null)
                return;

            _sound.Route();
            if (Plugin.ModConfig != null)
                _sound.SetMaxDistance(Plugin.ModConfig.TvAudioMaxDistance.Value);

            string key = LocalActionLabel.Of(InteractAction);
            if (key != _key)
            {
                _key = key;
                _trigger.hoverTip = "Switch off : [" + key + "]";
            }

            TvPhase phase = slot.CurrentPhase;
            _trigger.interactable = _hasIcon && BroadcastRules.ShowsPrompt(phase, manifested);

            ScreenState screen = BroadcastRules.Screen(phase, slot.PhaseStart, now);
            if (screen != _screen)
                Show(screen, now);

            if (screen == ScreenState.Static || screen == ScreenState.Picture)
            {
                TvFlipbookSample sample = TvScreenFlipbook.Evaluate(phase, charge01, now - slot.PhaseStart, isEmerging);
                ApplyScreenSample(in sample, slot.PhaseStart, now);
            }

            if (screen == ScreenState.Picture)
                Speak(now);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _sound.StopVoice();
            _sound.StopLoop();
            if (_root != null)
                Object.Destroy(_root);
            if (_screenMaterial != null)
                Object.Destroy(_screenMaterial);
            Plugin.Log.LogInfo($"Locust TV #{TvIndex + 1} removed");
        }

        private void Show(ScreenState screen, double now)
        {
            _screen = screen;
            _screenDark.SetActive(screen == ScreenState.Dark);
            _screenLive.SetActive(screen == ScreenState.Static || screen == ScreenState.Picture);
            _screenBroken.SetActive(screen == ScreenState.Broken);
            _speechSlot = long.MinValue;
            _sound.StopVoice();
            if (screen == ScreenState.Static)
            {
                _sound.PlayLoop(StaticNoise.Hiss, now, StaticLoopVolume);
            }
            else if (screen == ScreenState.Picture)
            {
                _sound.PlayLoop(Plugin.TvIdleLoop, now, PictureLoopVolume);
            }
            else
            {
                // Off, Gone, None and Broken stay 100% silent immediately.
                _sound.StopLoop();
            }
        }

        private void ApplyScreenSample(in TvFlipbookSample sample, double phaseStart, double now)
        {
            Texture2D atlas = TvScreenAtlases.Get(sample.Stage);
            if (atlas != null)
            {
                ApplyMaterialTexture(atlas, sample.ScaleX, sample.ScaleY, sample.OffsetX, sample.OffsetY);
                return;
            }

            // Graceful fallback when running against an older bundle missing the L4 flipbook atlases.
            if (sample.Stage == TvScreenStage.Static)
            {
                int legacyFrame = BroadcastRules.StaticFrame(phaseStart, now);
                ApplyMaterialTexture(StaticNoise.Frames[legacyFrame], 1f, 1f, 0f, 0f);
            }
            else
            {
                ApplyMaterialTexture(_picture, 1f, 1f, 0f, 0f);
            }
        }

        private void ApplyMaterialTexture(Texture texture, float scaleX, float scaleY, float offsetX, float offsetY)
        {
            if (_screenMaterial == null)
                return;

            if (texture != _appliedTexture)
            {
                _appliedTexture = texture;
                _screenMaterial.SetTexture(UnlitColorMapId, texture);
            }

            if (scaleX != _appliedScaleX || scaleY != _appliedScaleY)
            {
                _appliedScaleX = scaleX;
                _appliedScaleY = scaleY;
                _screenMaterial.SetTextureScale(UnlitColorMapId, new Vector2(scaleX, scaleY));
            }

            if (offsetX != _appliedOffsetX || offsetY != _appliedOffsetY)
            {
                _appliedOffsetX = offsetX;
                _appliedOffsetY = offsetY;
                _screenMaterial.SetTextureOffset(UnlitColorMapId, new Vector2(offsetX, offsetY));
            }
        }

        // One speech line per staggered slot of server time, joined at the slot's offset while it still plays.
        private void Speak(double now)
        {
            double tvTime = BroadcastRules.SpeechTimeForTv(now, TvIndex);
            long slot = BroadcastRules.SpeechSlot(tvTime);
            if (slot == _speechSlot)
                return;

            _speechSlot = slot;
            AudioClip[] lines = Plugin.TvSpeech;
            int index = lines != null ? BroadcastRules.SpeechClipForTv(slot, TvIndex, lines.Length) : -1;
            AudioClip clip = index >= 0 ? lines[index] : null;
            _sound.Speak(clip, BroadcastRules.SpeechOffset(tvTime), VoiceVolume);
        }

        private static InteractTrigger AddSwitchOffTrigger(GameObject root, Action switchOff)
        {
            Sprite icon = HoverIcon();
            InteractTrigger trigger = root.AddComponent<InteractTrigger>();
            trigger.hoverIcon = icon;
            trigger.disabledHoverTip = string.Empty;
            trigger.interactable = false;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = false;
            trigger.interactCooldown = true;
            trigger.cooldownTime = 1f;
            trigger.disableTriggerMesh = false;
            trigger.holdingInteractEvent = new InteractEventFloat();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.onInteract.AddListener(_ => switchOff());
            return trigger;
        }

        // Vanilla's interact hand icon, taken once from any trigger in the loaded scenes.
        private static Sprite HoverIcon()
        {
            if (s_hoverIcon != null)
                return s_hoverIcon;

            InteractTrigger[] triggers = Object.FindObjectsOfType<InteractTrigger>();
            for (int i = 0; i < triggers.Length && s_hoverIcon == null; i++)
                s_hoverIcon = triggers[i].hoverIcon;

            if (s_hoverIcon == null && !s_warnedNoIcon)
            {
                s_warnedNoIcon = true;
                Plugin.Log.LogWarning("Locust TV: no interact icon in the loaded scenes; the TV cannot be switched off.");
            }

            return s_hoverIcon;
        }
    }
}

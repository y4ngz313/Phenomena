using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Y4NGZMonsters.Shared;
using A = Y4NGZAnklager.AnklagerPresentationAim;
using L = Y4NGZAnklager.AnklagerPresentationGlow;
using Random = UnityEngine.Random;

namespace Y4NGZAnklager
{
    /// <summary>
    /// How one Anklager looks and sounds on every machine, from its snapshot alone, so a late joiner sees the same:
    /// the teleport fade, the head's glow, the head light, the halo, the charge core, the head and eye tracking and
    /// the world sounds. A part the bundle lacks is logged once and left out; the rest still runs.
    /// </summary>
    internal sealed class AnklagerCreatureView
    {
        private static readonly int EmissiveColorId = Shader.PropertyToID(AnklagerPresentationAssets.EmissionProperty);
        // Every Anklager has the same head material, so the check is made once for all of them.
        private static AnklagerAssetUse _headEmission;
        // The original's tint is sRGB; HDRP's emission is linear.
        private static readonly Vector4 EmissionTint = new Vector4(
            Mathf.GammaToLinearSpace(L.EmissionTint[0]), Mathf.GammaToLinearSpace(L.EmissionTint[1]), Mathf.GammaToLinearSpace(L.EmissionTint[2]), 1f);

        /// <summary>
        /// How many times the original's size the body is built, measured from the model at each Anklager's start;
        /// 1 until then and when the body cannot be measured. Every Anklager shares one model, and the bursts
        /// read it too.
        /// </summary>
        internal static float BodyScale { get; private set; } = 1f;

        private readonly AnklagerAI _ai;
        private readonly Renderer[] _renderers;
        private readonly Renderer _headRenderer;
        private readonly int _headSlot;
        private readonly MaterialPropertyBlock _headBlock = new MaterialPropertyBlock();
        private readonly Light _headLight;
        private readonly HDAdditionalLightData _headLightData;
        private readonly SkinnedMeshRenderer _skin;
        private readonly AnklagerBoneAim _headAim;
        private readonly AnklagerBoneAim _eyeAim;
        private readonly AnklagerCreatureAudio _audio;

        private float _fade;
        private float _glow;
        private float _render;
        private bool _shown = true;
        private Vector3 _saccade;
        private float _nextSaccade;

        internal AnklagerCreatureView(AnklagerAI ai)
        {
            _ai = ai;
            AnklagerSnapshot snapshot = ai.Snapshot;
            _fade = snapshot.Fade;
            _glow = snapshot.Glow;

            Transform visual = ai.transform.Find(AnklagerBundleNames.VisualRoot);
            _renderers = visual.GetComponentsInChildren<Renderer>(true);
            _headSlot = -1;
            Material headMaterial = null;
            foreach (Renderer renderer in _renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length && _headRenderer == null; slot++)
                {
                    if (materials[slot] != null && materials[slot].name.StartsWith(AnklagerBundleNames.HeadMaterial, StringComparison.Ordinal))
                    {
                        _headRenderer = renderer;
                        _headSlot = slot;
                        headMaterial = materials[slot];
                    }
                }

                if (_skin == null && renderer is SkinnedMeshRenderer skin && Array.IndexOf(skin.bones, ai.HeadBone) >= 0)
                    _skin = skin;
            }

            if (_headRenderer == null)
                Missing("head-material", $"no {AnklagerBundleNames.HeadMaterial} material on the body; the head does not glow");

            // A material without the emission property would take the block and show nothing, without a word.
            bool emission = AnklagerPresentationAssets.Resolve(ref _headEmission, headMaterial != null,
                headMaterial != null && headMaterial.HasProperty(EmissiveColorId), out bool logNow);
            if (logNow)
                Missing("head-emission", $"{AnklagerBundleNames.HeadMaterial} has no {AnklagerPresentationAssets.EmissionProperty}; the head does not glow");
            if (!emission)
                _headRenderer = null;

            Transform lightTransform = PrefabPrep.FindChildRecursive(ai.HeadGlow, AnklagerBundleNames.HeadLight);
            _headLight = lightTransform != null ? lightTransform.GetComponent<Light>() : null;
            if (_headLight != null)
            {
                _headLight.gameObject.SetActive(true);
                _headLight.enabled = false;
                _headLight.type = LightType.Point;
                _headLight.shadows = LightShadows.None;
                _headLightData = _headLight.GetComponent<HDAdditionalLightData>();
                if (_headLightData == null)
                    _headLightData = _headLight.gameObject.AddComponent<HDAdditionalLightData>();
                var colour = new Color(L.HeadLightColour[0], L.HeadLightColour[1], L.HeadLightColour[2]);
                _headLight.color = colour;
                _headLightData.SetColor(colour);
                _headLightData.EnableShadows(false);
            }
            else
            {
                Missing("head-light", $"no {AnklagerBundleNames.HeadLight} light under {AnklagerBundleNames.HeadGlowAttachment}; the head casts no light");
            }

            _headAim = AnklagerBoneAim.Create(ai.HeadBone, _skin, ai.transform);
            _eyeAim = AnklagerBoneAim.Create(ai.EyeBone, _skin, ai.transform);
            if (_headAim == null || _eyeAim == null)
                Missing("tracking", $"no skin moves {AnklagerBundleNames.HeadBone} and {AnklagerBundleNames.EyeBone}; the eye does not follow anyone");

            if (_skin != null && _skin.sharedMesh != null)
                BodyScale = L.BodyScale(BindHeight(_skin, ai.transform));
            else
                Missing("body-scale", "no skinned body to measure; the halo, core, head light and bursts keep the original's size");

            _audio = new AnklagerCreatureAudio(ai);
            Show(L.BodyShown(_fade));
        }

        // The body's height in world metres along the root's up axis at the bind pose: the skin's mesh holds its
        // vertices as bound, in the skin's own space, so its bounds, carried into the world, measure the body as
        // built, with every scale on the way. The import turns the mesh by quarter turns only, so the box's corners
        // are exact.
        private static float BindHeight(SkinnedMeshRenderer skin, Transform root)
        {
            Bounds bounds = skin.sharedMesh.bounds;
            Matrix4x4 meshToWorld = skin.transform.localToWorldMatrix;
            Vector3 up = root.up;
            float low = float.MaxValue;
            float high = float.MinValue;
            for (int corner = 0; corner < 8; corner++)
            {
                var sign = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                float y = Vector3.Dot(meshToWorld.MultiplyPoint3x4(bounds.center + Vector3.Scale(bounds.extents, sign)), up);
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
            }

            return high - low;
        }

        internal void PlaySound(AnklagerSound sound, float volume, float pitch) => _audio.Play(sound, volume, pitch);

        /// <summary>
        /// The spawn's own sound and burst, on this machine; a machine that joins late plays them when it joins,
        /// because nothing in the snapshot tells how long the Anklager has stood there.
        /// </summary>
        internal void PlayArrival()
        {
            _audio.Play(AnklagerSound.TeleportIn, AnklagerPresentationSounds.ArrivalVolume, AnklagerPresentationSounds.ArrivalPitch);
            AnklagerEffectsRunner.Get().ReceiveBurst(AnklagerBurst.TeleportIn, _ai.HeadGlow.position, AnklagerPresentationBursts.ArrivalScale);
        }

        /// <summary>Every frame: the fade, the glow, the head's emission and the mood loop.</summary>
        internal void Update(float dt)
        {
            float step = L.FrameSeconds(dt);
            AnklagerSnapshot snapshot = _ai.Snapshot;
            _fade = L.FadeStep(_fade, snapshot.Fade, step);
            bool shown = L.BodyShown(_fade);
            if (shown != _shown)
                Show(shown);

            bool attacking = snapshot.State == AnklagerState.Attacking;
            bool furious = snapshot.State == AnklagerState.Enraged || snapshot.State == AnklagerState.Judging;
            _glow = L.Smooth(_glow, L.Target(snapshot.Glow, attacking, _ai.ChargeProgress), step);
            _render = L.Render(_glow, L.Pulse(Time.time, furious, attacking), _fade);

            if (_headRenderer != null)
            {
                // The head material adds the emission times the albedo and ignores exposure, as Source's self-illumination
                // does, so the original's tint scale goes in as it is: 0.04 to about 2.2 in linear HDR.
                float scale = L.EmissionScale(_render, Plugin.ModConfig.LightIntensity.Value);
                _headBlock.SetVector(EmissiveColorId, EmissionTint * scale);
                _headRenderer.SetPropertyBlock(_headBlock, _headSlot);
            }

            _audio.Update(AnklagerStates.Mood(snapshot.State), Time.time);
        }

        /// <summary>After the Animator: the head and eye turn, then the light and the sprites follow the head.</summary>
        internal void LateUpdate(float dt)
        {
            Track(L.FrameSeconds(dt));

            AnklagerConfig config = Plugin.ModConfig;
            float li = config.LightIntensity.Value;
            float body = BodyScale;
            if (_headLight != null)
            {
                bool on = L.HeadLightOn(_render, li, config.LightsEnabled.Value);
                if (_headLight.enabled != on)
                    _headLight.enabled = on;
                if (on)
                {
                    // The bundle places the light 8 units ahead of head_glow at the model's size; it moves with the head.
                    _headLightData.SetIntensity(L.Lumens(L.HeadLightBrightness(_render, li)), LightUnit.Lumen);
                    _headLightData.SetRange(L.HeadLightRange(_render, li, body));
                }
            }

            Vector3 head = _ai.HeadGlow.position;

            if (L.HaloOn(_render))
                AnklagerGlowSprite.Draw(AnklagerGlowSprite.Glow, head, L.HaloSide(_render, li, body), L.HaloColour, L.HaloAlpha(_render, li));

            float charge = _ai.ChargeProgress;
            if (L.CoreOn(charge))
                AnklagerGlowSprite.Draw(AnklagerGlowSprite.GlowNoDepth, head + _ai.transform.forward * L.CoreForward(body), L.CoreSide(charge, body), L.CoreColour, L.CoreAlpha(charge));
        }

        internal void Shutdown()
        {
            _audio.Stop();
            if (_headLight != null)
                _headLight.enabled = false;
        }

        // The original skips its bones while the body is not drawn; so does this.
        private void Track(float dt)
        {
            if (_headAim == null || _eyeAim == null || !_skin.isVisible)
                return;

            AnklagerSnapshot snapshot = _ai.Snapshot;
            AnklagerEyeMode mode = snapshot.EyeMode;
            float now = Time.time;
            // As the original: a new saccade only when the running one's time is up, also across a change of
            // eye mode, so a charge (no saccade of its own) lets a running glance finish.
            if (now > _nextSaccade)
            {
                _saccade = RandomCube() * A.Saccade(mode);
                if (mode == AnklagerEyeMode.Calm && Random.value < A.CalmGlanceChance)
                    _saccade += RandomCube() * A.CalmGlance;
                _nextSaccade = now + A.SaccadeDelay(mode, Random.value);
            }

            Vector3 look = LookPoint(snapshot, mode) + _saccade;
            float jitter = A.Jitter(mode);
            if (jitter > 0f)
                look += RandomCube() * jitter;
            _headAim.Aim(look, A.HeadMaxYaw, A.HeadMaxPitch, A.HeadGain(mode), dt);
            _eyeAim.Aim(look, A.EyeMaxYaw, A.EyeMaxPitch, A.EyeGain(mode), dt);
        }

        // The accused's eyes from suspicion on, else the look-at actor's, else straight ahead.
        private Vector3 LookPoint(in AnklagerSnapshot snapshot, AnklagerEyeMode mode)
        {
            if (A.FollowsAccused(mode) && TryEyes(snapshot.Accused, out Vector3 eyes))
                return eyes;
            if (TryEyes(snapshot.LookAt, out eyes))
                return eyes;
            return _ai.HeadGlow.position + _ai.transform.forward * A.LookAhead;
        }

        private static bool TryEyes(AnklagerActor actor, out Vector3 eyes)
        {
            eyes = default;
            return !actor.IsNone && AnklagerActors.IsPresent(actor) && AnklagerActors.TryGetPoints(actor, out eyes, out _, out _);
        }

        private static Vector3 RandomCube() => new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f));

        // Hidden below half the fade: the body, its shadow and its tracking go together.
        private void Show(bool shown)
        {
            _shown = shown;
            foreach (Renderer renderer in _renderers)
            {
                if (renderer != null)
                    renderer.enabled = shown;
            }
        }

        private static void Missing(string key, string what)
        {
            Plugin.ErrorOnce("presentation:" + key, $"[{PluginInfo.PLUGIN_NAME}] {AnklagerBundleNames.BundleFileName}: {what}.");
        }
    }
}

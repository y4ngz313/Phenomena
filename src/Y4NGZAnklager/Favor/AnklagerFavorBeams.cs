using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The blesses one Anklager draws on this machine: for <see cref="AnklagerFavorBless.DurationSeconds"/> after a
    /// heal, a beam from its head to the healed player's centre and a glow facing the camera on the player, both with
    /// the glow material. The renderers live under the Anklager and are reused; nothing shows once a bless is over.
    /// </summary>
    internal sealed class AnklagerFavorBeams
    {
        /// <summary>The glow material is HDRP/Unlit, transparent and additive; this colour tints it and its alpha weighs the texture's.</summary>
        private static readonly int UnlitColour = Shader.PropertyToID("_UnlitColor");

        private static Material _material;
        private static bool _materialLoaded;

        private readonly Transform _parent;
        private readonly List<Bless> _blesses = new List<Bless>();
        private readonly MaterialPropertyBlock _properties = new MaterialPropertyBlock();

        internal AnklagerFavorBeams(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>Starts a bless toward <paramref name="player"/> at <paramref name="now"/>, this machine's game time.</summary>
        internal void Show(AnklagerActor player, float now)
        {
            Material material = GlowMaterial();
            if (material == null)
                return;

            Bless bless = null;
            for (int i = 0; i < _blesses.Count && bless == null; i++)
            {
                if (!_blesses[i].Active)
                    bless = _blesses[i];
            }

            if (bless == null)
            {
                bless = new Bless(_parent, material);
                _blesses.Add(bless);
            }

            bless.Player = player;
            bless.Start = now;
            bless.Active = true;
        }

        /// <summary>Every frame after the Animator moved the head: places, sizes and fades each running bless.</summary>
        internal void Draw(Transform head, float now)
        {
            StartOfRound round = StartOfRound.Instance;
            Camera camera = round != null ? round.activeCamera : null;
            for (int i = 0; i < _blesses.Count; i++)
            {
                Bless bless = _blesses[i];
                if (!bless.Active)
                    continue;

                float progress = AnklagerFavorBless.Progress(now - bless.Start);
                if (progress >= 1f || head == null || !AnklagerActors.TryGetPoints(bless.Player, out _, out Vector3 centre, out _))
                {
                    bless.Hide();
                    continue;
                }

                float alpha = AnklagerFavorBless.Alpha(progress);
                bless.Beam.SetPosition(0, head.position);
                bless.Beam.SetPosition(1, centre);
                bless.Beam.widthMultiplier = AnklagerFavorBless.BeamWidth(progress);
                Tint(bless.Beam, new Color(AnklagerFavorBless.BeamRed, AnklagerFavorBless.BeamGreen, AnklagerFavorBless.BeamBlue), alpha);
                bless.Beam.enabled = true;

                // A line as long as it is wide, along the camera's up and drawn facing the camera, is a square glow.
                if (camera == null)
                {
                    bless.Glow.enabled = false;
                    continue;
                }

                float size = AnklagerFavorBless.SpriteSize(progress);
                Vector3 half = 0.5f * size * camera.transform.up;
                bless.Glow.SetPosition(0, centre - half);
                bless.Glow.SetPosition(1, centre + half);
                bless.Glow.widthMultiplier = size;
                Tint(bless.Glow, new Color(AnklagerFavorBless.SpriteRed, AnklagerFavorBless.SpriteGreen, AnklagerFavorBless.SpriteBlue), alpha);
                bless.Glow.enabled = true;
            }
        }

        /// <summary>At the Anklager's despawn: every renderer goes.</summary>
        internal void Destroy()
        {
            for (int i = 0; i < _blesses.Count; i++)
            {
                if (_blesses[i].Root != null)
                    Object.Destroy(_blesses[i].Root);
            }

            _blesses.Clear();
        }

        // The colour is also scaled by the fade, so the additive glow fades out however the blend weighs alpha.
        private void Tint(LineRenderer line, Color colour, float alpha)
        {
            line.GetPropertyBlock(_properties);
            _properties.SetColor(UnlitColour, new Color(colour.r * alpha, colour.g * alpha, colour.b * alpha, alpha));
            line.SetPropertyBlock(_properties);
        }

        private static Material GlowMaterial()
        {
            if (!_materialLoaded)
            {
                _materialLoaded = true;
                _material = AnklagerAssets.Material(AnklagerBundleNames.GlowMaterial);
            }

            return _material;
        }

        private sealed class Bless
        {
            internal readonly GameObject Root;
            internal readonly LineRenderer Beam;
            internal readonly LineRenderer Glow;
            internal AnklagerActor Player;
            internal float Start;
            internal bool Active;

            internal Bless(Transform parent, Material material)
            {
                Root = new GameObject("FavorBless");
                Root.transform.SetParent(parent, false);
                Beam = CreateLine(Root.transform, "Beam", material);
                Glow = CreateLine(Root.transform, "Glow", material);
            }

            internal void Hide()
            {
                Active = false;
                Beam.enabled = false;
                Glow.enabled = false;
            }

            private static LineRenderer CreateLine(Transform parent, string name, Material material)
            {
                GameObject holder = new GameObject(name);
                holder.transform.SetParent(parent, false);
                LineRenderer line = holder.AddComponent<LineRenderer>();
                line.enabled = false;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.alignment = LineAlignment.View;
                line.textureMode = LineTextureMode.Stretch;
                line.numCapVertices = 0;
                line.startWidth = 1f;
                line.endWidth = 1f;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.sharedMaterial = material;
                return line;
            }
        }
    }
}

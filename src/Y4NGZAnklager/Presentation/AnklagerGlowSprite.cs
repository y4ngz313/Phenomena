using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Draws the soft round <c>glow</c> sprite as a square facing the camera this machine looks through, in that
    /// camera only and for the current frame only, so nothing is left behind and the ship's map shows none. The
    /// halo and the bursts use the depth-tested material, the charge core the one drawn through geometry. The tint
    /// goes in <c>_UnlitColor</c>: HDRP's additive blend multiplies its colour by its alpha times the map's alpha,
    /// as the original's additive sprite does with the vertex alpha, so the colour is not premultiplied here.
    /// </summary>
    internal static class AnklagerGlowSprite
    {
        private static readonly int UnlitColorId = Shader.PropertyToID(AnklagerPresentationAssets.GlowColourProperty);

        private static Mesh _quad;
        private static MaterialPropertyBlock _block;
        private static Material _glow;
        private static Material _glowNoDepth;
        private static bool _loaded;

        /// <summary>Depth tested; null, after one log line, when the bundle lacks it or it has no <c>_UnlitColor</c>.</summary>
        internal static Material Glow
        {
            get
            {
                Load();
                return _glow;
            }
        }

        /// <summary>Drawn through geometry; null, after one log line, when the bundle lacks it or it has no <c>_UnlitColor</c>.</summary>
        internal static Material GlowNoDepth
        {
            get
            {
                Load();
                return _glowNoDepth;
            }
        }

        /// <summary>
        /// One sprite <paramref name="side"/> metres across at <paramref name="position"/>; the colour is the
        /// original's 0 to 1 red, green and blue, which are sRGB.
        /// </summary>
        internal static void Draw(Material material, Vector3 position, float side, float[] colour, float alpha)
        {
            if (material == null || side <= 0f || alpha <= 0f)
                return;

            Camera camera = ViewCamera();
            if (camera == null)
                return;

            Transform view = camera.transform;
            Vector3 away = position - view.position;
            if (away.sqrMagnitude < 1e-6f)
                return;

            Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.LookRotation(away, view.up), new Vector3(side, side, side));
            _block.SetVector(UnlitColorId, new Vector4(
                Mathf.GammaToLinearSpace(colour[0]),
                Mathf.GammaToLinearSpace(colour[1]),
                Mathf.GammaToLinearSpace(colour[2]),
                alpha));
            Graphics.DrawMesh(_quad, matrix, material, 0, camera, 0, _block, ShadowCastingMode.Off, false);
        }

        private static Camera ViewCamera()
        {
            StartOfRound round = StartOfRound.Instance;
            Camera camera = round != null ? round.activeCamera : null;
            return camera != null ? camera : Camera.main;
        }

        private static void Load()
        {
            if (_loaded)
                return;

            _loaded = true;
            _glow = Usable(AnklagerAssets.Material(AnklagerBundleNames.GlowMaterial), AnklagerBundleNames.GlowMaterial, "the halo and the bursts' sprites are not drawn");
            _glowNoDepth = Usable(AnklagerAssets.Material(AnklagerBundleNames.GlowNoDepthMaterial), AnklagerBundleNames.GlowNoDepthMaterial, "the charge core is not drawn");
            _block = new MaterialPropertyBlock();
            _quad = new Mesh { name = "AnklagerGlowQuad" };
            _quad.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f),
            };
            _quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            _quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            _quad.RecalculateNormals();
            _quad.RecalculateBounds();
            _quad.UploadMeshData(true);
        }

        // A material without the tint property would draw nothing and say nothing: the effect is turned off instead.
        // Load runs once, so each material is checked once.
        private static Material Usable(Material material, string name, string whatStops)
        {
            AnklagerAssetUse use = AnklagerAssetUse.Unchecked;
            bool usable = AnklagerPresentationAssets.Resolve(ref use, material != null, material != null && material.HasProperty(UnlitColorId), out bool logNow);
            if (logNow)
                Plugin.ErrorOnce("presentation:" + name, $"[{PluginInfo.PLUGIN_NAME}] {name} has no {AnklagerPresentationAssets.GlowColourProperty}; {whatStops}.");
            return usable ? material : null;
        }
    }
}

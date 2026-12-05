using UnityEngine;
using UnityEngine.UI;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The guilt warp: the game view drawn again over itself on a grid whose texture coordinates the
    /// <c>guilt_warp_n</c> normal map pushes aside, scrolling slowly, as the original's refraction overlay does.
    /// The normal map is read once into memory; without it there is no warp.
    /// </summary>
    internal sealed class AnklagerWarpImage : RawImage
    {
        private const int Columns = 32;
        private const int Rows = 18;
        // The original scrolls the normal map at 0.035 a second along 70 degrees.
        private const float ScrollRate = 0.035f;
        private static readonly float ScrollU = ScrollRate * Mathf.Cos(70f * Mathf.Deg2Rad);
        // Source's texture coordinates point down the screen and the UI's up, so every V the original adds,
        // the scroll's and the green's (which assets.md reads as pointing down the texture), is subtracted here.
        private static readonly float ScrollV = ScrollRate * Mathf.Sin(70f * Mathf.Deg2Rad);

        private static Color32[] _normal;
        private static int _width;
        private static int _height;
        private static bool _loadTried;

        private float _amount;
        private float _time;

        /// <summary>True once the normal map is in memory; the first call reads it, and logs once when it is missing.</summary>
        internal static bool NormalLoaded()
        {
            if (!_loadTried)
            {
                _loadTried = true;
                try { Load(); }
                catch (System.Exception e) { Plugin.ErrorOnce("guilt-warp", $"[{PluginInfo.PLUGIN_NAME}] {AnklagerBundleNames.GuiltWarpNormalTexture} could not be read; no warp: {e.Message}"); }
            }

            return _normal != null;
        }

        /// <summary>Shows <paramref name="view"/> pushed aside by up to <paramref name="amount"/> of the screen.</summary>
        internal void Show(RawImage view, float amount, float time)
        {
            texture = view.texture;
            uvRect = view.uvRect;
            _amount = amount;
            _time = time;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (_normal == null)
                return;

            Rect rect = GetPixelAdjustedRect();
            Rect uv = uvRect;
            Color32 tint = color;
            float scrollU = _time * ScrollU;
            float scrollV = _time * ScrollV;
            for (int y = 0; y <= Rows; y++)
            {
                float v = y / (float)Rows;
                for (int x = 0; x <= Columns; x++)
                {
                    float u = x / (float)Columns;
                    Sample(u + scrollU, v - scrollV, out float pushU, out float pushDown);
                    var position = new Vector3(rect.xMin + u * rect.width, rect.yMin + v * rect.height, 0f);
                    var texel = new Vector4(uv.x + (u + pushU * _amount) * uv.width, uv.y + (v - pushDown * _amount) * uv.height, 0f, 0f);
                    vh.AddVert(position, tint, texel);
                }
            }

            for (int y = 0; y < Rows; y++)
            {
                for (int x = 0; x < Columns; x++)
                {
                    int corner = y * (Columns + 1) + x;
                    vh.AddTriangle(corner, corner + Columns + 1, corner + 1);
                    vh.AddTriangle(corner + 1, corner + Columns + 1, corner + Columns + 2);
                }
            }
        }

        // The normal's red (right) and green (down the texture, as Source reads it), −1 to 1, bilinear, repeating.
        private static void Sample(float u, float v, out float x, out float y)
        {
            float fu = (u - Mathf.Floor(u)) * _width - 0.5f;
            float fv = (v - Mathf.Floor(v)) * _height - 0.5f;
            int u0 = Mathf.FloorToInt(fu);
            int v0 = Mathf.FloorToInt(fv);
            float tu = fu - u0;
            float tv = fv - v0;
            Color32 a = Texel(u0, v0);
            Color32 b = Texel(u0 + 1, v0);
            Color32 c = Texel(u0, v0 + 1);
            Color32 d = Texel(u0 + 1, v0 + 1);
            float red = Mathf.Lerp(Mathf.Lerp(a.r, b.r, tu), Mathf.Lerp(c.r, d.r, tu), tv);
            float green = Mathf.Lerp(Mathf.Lerp(a.g, b.g, tu), Mathf.Lerp(c.g, d.g, tu), tv);
            x = red / 127.5f - 1f;
            y = green / 127.5f - 1f;
        }

        private static Color32 Texel(int x, int y)
        {
            x = ((x % _width) + _width) % _width;
            y = ((y % _height) + _height) % _height;
            return _normal[y * _width + x];
        }

        // The bundle keeps the map on the GPU only (not readable): it is copied once through a render target, and
        // only that copy is read back, never the asset.
        private static void Load()
        {
            Texture2D source = AnklagerAssets.Texture(AnklagerBundleNames.GuiltWarpNormalTexture);
            if (source == null)
                return;

            _width = source.width;
            _height = source.height;
            RenderTexture target = RenderTexture.GetTemporary(_width, _height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            RenderTexture previous = RenderTexture.active;
            var copy = new Texture2D(_width, _height, TextureFormat.RGBA32, false, true);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0f, 0f, _width, _height), 0, 0);
                copy.Apply(false);
                _normal = copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(copy);
            }
        }
    }
}

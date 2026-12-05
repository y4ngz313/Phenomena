using System;
using UnityEngine;

namespace Y4NGZLocust.Broadcast
{
    /// <summary>
    /// Holds the 4 GPU-compressed TV screen flipbook Texture2Ds loaded once from y4ngzlocust.bundle.
    /// Bundle-owned textures are shared read-only across all facility TVs and ship monitor overlays
    /// and are never destroyed by individual views.
    /// </summary>
    internal static class TvScreenAtlases
    {
        private const string TextureFolder = "Assets/Y4NGZ/Locust/Source/Textures/";

        internal const string StaticPath = TextureFolder + "tv_screen_static.png";
        internal const string EmptyRoomPath = TextureFolder + "tv_screen_empty.png";
        internal const string BackToWallPath = TextureFolder + "tv_screen_wall.png";
        internal const string HittingGlassPath = TextureFolder + "tv_screen_break.png";

        private static readonly Texture2D[] s_atlases = new Texture2D[4];
        private static AssetBundle s_loadedBundle;

        internal static void Load(AssetBundle bundle)
        {
            s_loadedBundle = bundle;
            if (bundle == null)
            {
                Array.Clear(s_atlases, 0, s_atlases.Length);
                return;
            }

            s_atlases[(int)TvScreenStage.Static] = LoadOne(bundle, StaticPath);
            s_atlases[(int)TvScreenStage.EmptyRoom] = LoadOne(bundle, EmptyRoomPath);
            s_atlases[(int)TvScreenStage.BackToWall] = LoadOne(bundle, BackToWallPath);
            s_atlases[(int)TvScreenStage.HittingGlass] = LoadOne(bundle, HittingGlassPath);
        }

        internal static Texture2D Get(TvScreenStage stage)
        {
            if (Plugin.ModAssets != null && s_loadedBundle != Plugin.ModAssets)
                Load(Plugin.ModAssets);

            int index = (int)stage;
            return index >= 0 && index < s_atlases.Length ? s_atlases[index] : null;
        }

        private static Texture2D LoadOne(AssetBundle bundle, string path)
        {
            Texture2D tex = bundle.LoadAsset<Texture2D>(path);
            if (tex == null && Plugin.Log != null)
                Plugin.Log.LogWarning($"Locust bundle has no {path}; falling back to static/legacy screen texture for this stage.");
            return tex;
        }
    }
}

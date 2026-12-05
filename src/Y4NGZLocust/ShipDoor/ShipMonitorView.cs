using System;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.Rendering;
using Y4NGZCore.Modules.Monitor;
using Y4NGZCore.Modules.ShipSystems;
using Y4NGZLocust.Broadcast;
using Object = UnityEngine.Object;

namespace Y4NGZLocust.ShipDoor
{
    // The ship's two big monitors while The Locust flashes a warning or leaves through them, built on every machine
    // and never networked: two meshes copied from the vanilla MonitorWall/Cube.001 screen faces sit 4 mm in front of
    // them. Nothing of anyone else's (materials, render textures, renderers) is touched, so hiding or removing the
    // overlay is the whole restore.
    //
    // During Flashing, the overlay toggles visible only during brief flicker bursts and never claims MonitorArbiter
    // or ShipSystems external takeover, so players see the radar/LethalCCTV feed and can freely hit the red power
    // button; powering the monitor OFF hides the overlay and silences warning blips immediately. Once Sequence begins,
    // it acquires the MonitorWall lease and external takeover scope so Company's monitor mods stand down cleanly.
    internal sealed class ShipMonitorView : IDisposable
    {
        private const string GeneralImprovementsGuid = "ShaosilGaming.GeneralImprovements";
        private const float FlashHissVolume = 0.45f;
        private const float StaticHissVolume = 0.75f;

        private static bool? s_generalImprovements;
        // The view that opened the external takeover scope; only it closes the scope.
        private static ShipMonitorView s_scopeOwner;

        private struct MaterialState
        {
            public Texture Texture;
            public float ScaleX;
            public float ScaleY;
            public float OffsetX;
            public float OffsetY;

            public void Apply(Material material, Texture texture, float scaleX, float scaleY, float offsetX, float offsetY)
            {
                if (material == null)
                    return;

                if (texture != Texture)
                {
                    Texture = texture;
                    material.SetTexture(LocustTvView.UnlitColorMapId, texture);
                }

                if (scaleX != ScaleX || scaleY != ScaleY)
                {
                    ScaleX = scaleX;
                    ScaleY = scaleY;
                    material.SetTextureScale(LocustTvView.UnlitColorMapId, new Vector2(scaleX, scaleY));
                }

                if (offsetX != OffsetX || offsetY != OffsetY)
                {
                    OffsetX = offsetX;
                    OffsetY = offsetY;
                    material.SetTextureOffset(LocustTvView.UnlitColorMapId, new Vector2(offsetX, offsetY));
                }
            }
        }

        private readonly string _ownerId;
        private readonly GameObject _root;
        private readonly Mesh _mapMesh;
        private readonly Mesh _sideMesh;
        private readonly Material _mapMaterial;
        private readonly Material _sideMaterial;
        private readonly MeshRenderer _mapRenderer;
        private readonly MeshRenderer _sideRenderer;
        private readonly Texture _picture;
        private readonly float _cellCropScaleU;
        private readonly float _cellCropScaleV;
        private readonly float _cellCropOffsetU;
        private readonly float _cellCropOffsetV;
        private readonly float _legacyCropScaleU;
        private readonly float _legacyCropScaleV;
        private readonly float _legacyCropOffsetU;
        private readonly float _legacyCropOffsetV;
        private readonly ScreenAudio _sound;
        // The picture's line lengths by Plugin.TvSpeech index; a missing line is 0.
        private readonly float[] _lineSeconds;
        private MonitorLease _lease;
        private bool _takeoverAcquired;
        // The scope was open from another view at acquisition: this view opens its own once that view closes it.
        private bool _scopeWaiting;
        private bool _safetyHidden;
        private bool _renderersVisible;
        private MonitorStage _stage;
        private MaterialState _mapState;
        private MaterialState _sideState;
        private bool _disposed;

        private ShipMonitorView(string ownerId, MeshRenderer screen, Material liveMaterial)
        {
            _ownerId = ownerId;
            Transform parent = screen.transform;
            int layer = screen.gameObject.layer;
            _root = new GameObject("LocustShipMonitors") { layer = layer };
            _root.transform.SetParent(parent, false);

            Vector3 scale = parent.lossyScale;
            float largest = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float push = largest > 0f ? ShipScreenGeometry.PushMeters / largest : 0f;
            _mapMaterial = new Material(liveMaterial);
            _sideMaterial = new Material(liveMaterial);
            _mapRenderer = AddFace(_root.transform, "Map", layer, ShipScreenGeometry.MapPositions, ShipScreenGeometry.MapNormals,
                ShipScreenGeometry.MapUvs, ShipScreenGeometry.MapTriangles, push, _mapMaterial, out _mapMesh);
            _sideRenderer = AddFace(_root.transform, "Side", layer, ShipScreenGeometry.SidePositions, ShipScreenGeometry.SideNormals,
                ShipScreenGeometry.SideUvs, ShipScreenGeometry.SideTriangles, push, _sideMaterial, out _sideMesh);
            // Start hidden until the first Tick selects a visible stage (keeps powered-off screens strictly dark).
            _mapRenderer.enabled = false;
            _sideRenderer.enabled = false;
            _renderersVisible = false;

            // Aspect-ratio crop for 1:1 flipbook cells and legacy picture fallback on the 1.314:1 ship monitors.
            _picture = liveMaterial.GetTexture(LocustTvView.UnlitColorMapId);
            ShipScreenGeometry.PictureCrop(TvScreenFlipbook.CellPixels, TvScreenFlipbook.CellPixels,
                out _cellCropScaleU, out _cellCropScaleV, out _cellCropOffsetU, out _cellCropOffsetV);
            ShipScreenGeometry.PictureCrop(_picture != null ? _picture.width : 0, _picture != null ? _picture.height : 0,
                out _legacyCropScaleU, out _legacyCropScaleV, out _legacyCropOffsetU, out _legacyCropOffsetV);
            _mapState = new MaterialState { Texture = _picture, ScaleX = 1f, ScaleY = 1f, OffsetX = 0f, OffsetY = 0f };
            _sideState = new MaterialState { Texture = _picture, ScaleX = 1f, ScaleY = 1f, OffsetX = 0f, OffsetY = 0f };

            _sound = new ScreenAudio(_root.transform, "ShipMonitor", Average(ShipScreenGeometry.MapPositions),
                ScreenAudio.ShipMinDistance, ScreenAudio.ShipMaxDistance, useFacilityRolloff: false);
            AudioClip[] lines = Plugin.TvSpeech;
            _lineSeconds = new float[lines != null ? lines.Length : 0];
            for (int i = 0; i < _lineSeconds.Length; i++)
                _lineSeconds[i] = lines[i] != null ? lines[i].length : 0f;

            Plugin.Log.LogInfo("Locust ship monitors: built");
        }

        /// <summary>Whether GeneralImprovements is loaded on this machine; checked once per process.</summary>
        internal static bool GeneralImprovementsLoaded
            => s_generalImprovements ?? (s_generalImprovements = Chainloader.PluginInfos.ContainsKey(GeneralImprovementsGuid)).Value;

        /// <summary>
        /// The ship's map screen renderer and its mesh (either may be null), and whether they are the vanilla monitor wall
        /// whose screen faces ShipScreenGeometry copies. Reads only submesh metadata, which a non-readable mesh keeps.
        /// </summary>
        internal static bool FindScreen(out MeshRenderer screen, out Mesh mesh)
        {
            StartOfRound round = StartOfRound.Instance;
            ManualCameraRenderer map = round != null ? round.mapScreen : null;
            screen = map != null ? map.mesh : null;
            MeshFilter filter = screen != null ? screen.GetComponent<MeshFilter>() : null;
            mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                return false;

            // GetSubMesh throws only for an index outside subMeshCount.
            int subMeshCount = mesh.subMeshCount;
            return ShipScreenGeometry.Matches(subMeshCount, map.materialIndex,
                subMeshCount > ShipScreenGeometry.MapSubmesh ? mesh.GetSubMesh(ShipScreenGeometry.MapSubmesh).vertexCount : 0,
                subMeshCount > ShipScreenGeometry.SideSubmesh ? mesh.GetSubMesh(ShipScreenGeometry.SideSubmesh).vertexCount : 0);
        }

        /// <summary>Builds the overlay on this machine; null, with the reason, when GeneralImprovements is loaded, the map screen is missing or not the vanilla wall, or the TV prefab has no live screen material.</summary>
        internal static ShipMonitorView TryCreate(string ownerId, out string refusal)
        {
            refusal = null;
            bool matches = FindScreen(out MeshRenderer screen, out Mesh mesh);
            GameObject tv = Plugin.LocustTvPrefab;
            Transform live = tv != null ? tv.transform.Find(LocustTvView.ScreenLivePath) : null;
            Renderer liveRenderer = live != null ? live.GetComponent<Renderer>() : null;
            Material liveMaterial = liveRenderer != null ? liveRenderer.sharedMaterial : null;
            if (GeneralImprovementsLoaded)
                refusal = "GeneralImprovements is loaded";
            else if (mesh == null || !matches)
                refusal = ShipDoorRules.WayOutRefusal(mesh != null, matches, true);
            else if (liveMaterial == null)
                refusal = $"no live screen material on the TV prefab's {LocustTvView.ScreenLivePath}";

            return refusal == null ? new ShipMonitorView(ownerId, screen, liveMaterial) : null;
        }

        internal void Tick(MonitorStage stage, float flashCharge, double start, double now)
        {
            if (_disposed || _root == null)
                return;

            _sound.Route();

            if (ShipDoorTimeline.RequiresTakeover(stage))
            {
                if (!_takeoverAcquired)
                    AcquireTakeover();
                else if (_scopeWaiting && s_scopeOwner == null)
                    Plugin.Log.LogInfo($"Locust ship monitors: scope {OpenScope()}");
            }
            else if (_takeoverAcquired)
            {
                ReleaseTakeover();
            }

            // Ship Systems' battery warning paints the real screens at Safety: the overlay steps aside until it ends.
            bool safetyHidden = MonitorArbiter.IsAnyHeldAtOrAbove(MonitorPriority.Safety);
            bool visible = !safetyHidden && ShipDoorTimeline.ShowsOverlay(stage);
            if (visible != _renderersVisible)
            {
                _renderersVisible = visible;
                _mapRenderer.enabled = visible;
                _sideRenderer.enabled = visible;
            }

            if (safetyHidden != _safetyHidden)
            {
                _safetyHidden = safetyHidden;
                _sound.Mute(safetyHidden);
            }

            if (stage != _stage)
            {
                _stage = stage;
                _sound.StopVoice();
                if (ShipDoorTimeline.FlashHiss(stage))
                {
                    _sound.PlayLoop(StaticNoise.Hiss, now, FlashHissVolume);
                }
                else if (ShipDoorTimeline.Hiss(stage))
                {
                    _sound.PlayLoop(StaticNoise.Hiss, now, StaticHissVolume);
                }
                else if (ShipDoorTimeline.Breathes(stage))
                {
                    _sound.PlayLoop(Plugin.TvIdleLoop, now, 1f);
                    // The same line on every machine, chosen once here; one that builds the view mid-picture enters Picture
                    // on its first Tick and joins the line at its offset, or plays none once it is over.
                    int line = ShipDoorTimeline.PictureLine(start, _lineSeconds);
                    if (line >= 0 && ShipDoorTimeline.LineAt(now - start, _lineSeconds[line], out double offset))
                        _sound.Speak(Plugin.TvSpeech[line], offset, 1f);
                }
                else
                {
                    // FlashIdle, CrawlOut and None stay silent from the monitors.
                    _sound.StopLoop();
                }
            }

            if (!visible)
                return;

            double elapsed = now - start;
            TvFlipbookSample mapSample = ShipDoorTimeline.MapFlipbook(stage, flashCharge, elapsed);
            ApplyMonitorSample(_mapMaterial, ref _mapState, in mapSample, isMap: true, start, now);

            TvFlipbookSample sideSample = ShipDoorTimeline.SideFlipbook(elapsed);
            ApplyMonitorSample(_sideMaterial, ref _sideState, in sideSample, isMap: false, start, now);
        }

        private void ApplyMonitorSample(Material material, ref MaterialState state, in TvFlipbookSample sample,
            bool isMap, double start, double now)
        {
            Texture2D atlas = TvScreenAtlases.Get(sample.Stage);
            if (atlas != null)
            {
                TvScreenFlipbook.ComposeCrop(in sample, _cellCropScaleU, _cellCropScaleV, _cellCropOffsetU, _cellCropOffsetV,
                    out float sx, out float sy, out float ox, out float oy);
                state.Apply(material, atlas, sx, sy, ox, oy);
                return;
            }

            // Graceful fallback when running against an older bundle missing the L4 flipbook atlases.
            if (sample.Stage == TvScreenStage.Static)
            {
                Texture2D noise = StaticNoise.Frames[BroadcastRules.StaticFrame(start, now)];
                if (isMap)
                    state.Apply(material, noise, _legacyCropScaleU, _legacyCropScaleV, _legacyCropOffsetU, _legacyCropOffsetV);
                else
                    state.Apply(material, noise, 1f, 1f, 0f, 0f);
            }
            else if (isMap)
            {
                state.Apply(material, _picture, _legacyCropScaleU, _legacyCropScaleV, _legacyCropOffsetU, _legacyCropOffsetV);
            }
            else
            {
                state.Apply(material, _picture, 1f, 1f, 0f, 0f);
            }
        }

        // Idempotent; on the destroy path any Unity object may already be gone.
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            // Release static scope owner and MonitorArbiter lease before touching any Unity objects that may already be torn down.
            ReleaseTakeover();
            _sound.StopVoice();
            _sound.StopLoop();

            if (_root != null)
                Object.Destroy(_root);
            if (_mapMesh != null)
                Object.Destroy(_mapMesh);
            if (_sideMesh != null)
                Object.Destroy(_sideMesh);
            if (_mapMaterial != null)
                Object.Destroy(_mapMaterial);
            if (_sideMaterial != null)
                Object.Destroy(_sideMaterial);

            Plugin.Log.LogInfo("Locust ship monitors: removed");
        }

        private void AcquireTakeover()
        {
            _takeoverAcquired = true;
            _lease = MonitorArbiter.Acquire(new MonitorLeaseRequest(_ownerId, MonitorSurfaces.MonitorWall, MonitorPriority.QuotaTakeover,
                reason: "The Locust ship door"), out MonitorLeaseOutcome outcome);
            if (outcome == MonitorLeaseOutcome.NoSurface || outcome == MonitorLeaseOutcome.Rejected)
                _lease = null;
            Plugin.Log.LogInfo($"Locust ship monitors: takeover acquired (lease {outcome}, scope {OpenScope()})");
        }

        private void ReleaseTakeover()
        {
            _takeoverAcquired = false;
            _scopeWaiting = false;
            if (s_scopeOwner == this)
            {
                s_scopeOwner = null;
                ShipSystemsServices.EndExternalMonitorTakeover();
            }

            if (_lease != null)
            {
                MonitorArbiter.Release(_lease);
                _lease = null;
            }
        }

        // Opens the external takeover scope unless it is already open; the result for the log line.
        private string OpenScope()
        {
            _scopeWaiting = false;
            if (ShipSystemsServices.IsExternalMonitorTakeoverActive)
            {
                _scopeWaiting = s_scopeOwner != null;
                return "already open";
            }

            if (!ShipSystemsServices.BeginExternalMonitorTakeover(null))
                return "unavailable";

            s_scopeOwner = this;
            return "opened";
        }

        private static MeshRenderer AddFace(Transform root, string name, int layer, float[] positions, float[] normals, float[] uvs,
            int[] triangles, float push, Material material, out Mesh mesh)
        {
            var vertices = new Vector3[ShipScreenGeometry.ScreenVertices];
            var uv = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 normal = new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]).normalized;
                vertices[i] = new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]) + normal * push;
                uv[i] = new Vector2(uvs[i * 2], uvs[i * 2 + 1]);
            }

            mesh = new Mesh { name = "LocustShipMonitor" + name, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateBounds();

            var face = new GameObject(name) { layer = layer };
            face.transform.SetParent(root, false);
            face.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = face.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static Vector3 Average(float[] positions)
        {
            Vector3 sum = Vector3.zero;
            int count = positions.Length / 3;
            for (int i = 0; i < count; i++)
                sum += new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);
            return sum / count;
        }
    }
}

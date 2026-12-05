using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Y4NGZAnklager;
using static Y4NGZ.AnklagerEditor.AnklagerAssetBuilder;
using Object = UnityEngine.Object;

namespace Y4NGZ.AnklagerEditor
{
    // Review renders of a built y4ngzanklager.bundle under HDRP (docs/anklager/bundle.md, "Review sheets").
    // Look sheet: front, side and back at rest; the head close up; the head's emission at four glow levels in the dark;
    // the head and the chest of the robe under a grazing top light, each with a flat normal map (the geometry alone),
    // the built normal map and the map with the other green reading; the head under a side light; the two glow
    // materials half behind a wall. Height sheet: the creature at each SheetHeights height beside a 2.5 m figure,
    // standing in Lethal Company's steel door frame (front) and under the wall above its leaf (side), every panel at one
    // scale. panels.txt holds one line "sheet||heading" per sheet and one line "sheet|file|label" per panel PNG, in
    // order; Build-AnklagerBundle.ps1 -Sheets lays the sheets out.
    //   -executeMethod Y4NGZ.AnklagerEditor.AnklagerSheets.RunSheets -anklagerBundle <path> -anklagerSheets <folder>
    public static class AnklagerSheets
    {
        // The Lua's AnklagerGlow proxy: self-illumination tint (1, 0.93, 0.80) x (0.04 + 1.7 g) for the glow g.
        private static readonly Color GlowTint = new Color(1f, 0.93f, 0.80f, 1f);
        private const float GlowFloor = 0.04f;
        private const float GlowGain = 1.7f;
        private static readonly float[] GlowLevels = { 0f, 0.3f, 0.7f, 1f };

        private static readonly float[] SheetHeights = { 2.9f, 3.1f, 3.3f };
        private const float FigureHeight = 2.5f;
        private const float FigureWidth = 0.6f;
        // Lethal Company's interior steel door in the isolated copy; its leaf, trigger and radar square are hidden.
        private const string VanillaDoorPath = "Assets/LethalCompany/Game/Prefabs/NetworkObject/SteelDoorMapModel.prefab";
        private const float WallAboveDoor = 0.4f;
        // The height panels show y -0.15 to 4.45 m, so every height panel has one scale.
        private const float HeightViewCentre = 2.15f;
        private const float HeightViewHalf = 2.3f;

        private const int PanelSize = 900;
        private const float Margin = 1.08f;
        private const float Background = 0.22f;
        private const float DarkBackground = 0.02f;
        private const float SkyLevel = 1f;
        private const float KeyLux = 27f;
        private const float RimLux = 10.8f;
        private const float ExposureEv = 3f;
        private static readonly Vector3 KeyDirection = new Vector3(0.469846f, -0.573576f, -0.671010f).normalized;
        private static readonly Vector3 RimDirection = new Vector3(-0.383022f, -0.642788f, 0.663414f).normalized;
        // Grazing lights for the normal-map panels: from above the face, and from the creature's right side.
        private static readonly Vector3 TopDirection = new Vector3(0f, -0.94f, -0.34f).normalized;
        private static readonly Vector3 SideDirection = new Vector3(-0.94f, -0.2f, -0.28f).normalized;
        private const float GrazingLux = KeyLux * 1.6f;
        private const string ScratchDir = Root + "/Sheets";

        private sealed class Stage
        {
            public Camera Camera;
            public HDAdditionalCameraData Data;
            public GradientSky Sky;
            public HDAdditionalLightData Key;
            public HDAdditionalLightData Rim;
            public Texture2D Pixels;
            public string Folder;
            public readonly List<string> Panels = new List<string>();
            public readonly List<Object> Temporary = new List<Object>();
        }

        public static void RunSheets() => RunBatch("SHEETS", () => Render(CommandLineValue("-anklagerBundle"), CommandLineValue("-anklagerSheets")));

        private static void Render(string bundlePath, string folder)
        {
            Directory.CreateDirectory(folder);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetBundle bundle = AssetBundle.LoadFromFile(Path.GetFullPath(bundlePath));
            Check(bundle != null, "AssetBundle.LoadFromFile " + bundlePath);
            var stage = new Stage { Folder = folder };
            RenderTexture target = null;
            try
            {
                target = new RenderTexture(PanelSize, PanelSize, 24, RenderTextureFormat.ARGB32);
                target.Create();
                SetUp(stage, target);
                GameObject prefab = Load<GameObject>(bundle, PrefabPath);
                stage.Panels.Add($"look||Anklager look sheet: the optimised bundle under HDRP (Unity {Application.unityVersion}), fixed exposure, no tonemapping");
                LookSheet(stage, prefab);
                GlowShot(stage, bundle);
                HeightSheet(stage, prefab);
                File.WriteAllLines(Path.Combine(folder, "panels.txt"), stage.Panels);
                Log($"Sheets PASS: {stage.Panels.Count(p => !p.Contains("||"))} panels in {folder}");
            }
            finally
            {
                if (stage.Camera != null)
                    stage.Camera.targetTexture = null;
                RenderTexture.active = null;
                foreach (Object obj in stage.Temporary)
                {
                    if (obj != null)
                        Object.DestroyImmediate(obj);
                }

                if (target != null)
                    Object.DestroyImmediate(target);
                bundle.Unload(true);
                AssetDatabase.DeleteAsset(ScratchDir);
            }
        }

        // An orthographic HDRP camera with fixed exposure, no tonemapping and no post effects, a uniform sky for ambient
        // light, a key and a rim directional light.
        private static void SetUp(Stage stage, RenderTexture target)
        {
            stage.Pixels = Keep(stage, new Texture2D(PanelSize, PanelSize, TextureFormat.RGB24, false));
            var cameraObject = Keep(stage, new GameObject("AnklagerSheetCamera"));
            stage.Camera = cameraObject.AddComponent<Camera>();
            stage.Camera.orthographic = true;
            stage.Camera.nearClipPlane = 0.1f;
            stage.Camera.farClipPlane = 100f;
            stage.Camera.targetTexture = target;
            stage.Camera.clearFlags = CameraClearFlags.SolidColor;
            stage.Camera.allowHDR = false;
            stage.Data = cameraObject.AddComponent<HDAdditionalCameraData>();
            stage.Data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            stage.Data.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            var volume = Keep(stage, new GameObject("AnklagerSheetVolume")).AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000;
            VolumeProfile profile = Keep(stage, volume.profile);
            var exposure = profile.Add<Exposure>(true);
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(ExposureEv);
            profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.None);
            profile.Add<Bloom>(true).intensity.Override(0f);
            profile.Add<Vignette>(true).intensity.Override(0f);
            profile.Add<ScreenSpaceAmbientOcclusion>(true).intensity.Override(0f);
            profile.Add<Fog>(true).enabled.Override(false);
            var environment = profile.Add<VisualEnvironment>(true);
            environment.skyType.Override((int)SkyType.Gradient);
            environment.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
            stage.Sky = profile.Add<GradientSky>(true);
            stage.Key = DirectionalLight(stage, "AnklagerSheetKey");
            stage.Rim = DirectionalLight(stage, "AnklagerSheetRim");
            Studio(stage);
        }

        private static void Studio(Stage stage) => Lights(stage, Background, SkyLevel, KeyLux, KeyDirection, RimLux);

        private static void Lights(Stage stage, float background, float sky, float keyLux, Vector3 keyDirection, float rimLux)
        {
            stage.Data.backgroundColorHDR = new Color(background, background, background, 1f);
            var skyColor = new Color(sky, sky, sky, 1f);
            stage.Sky.top.Override(skyColor);
            stage.Sky.middle.Override(skyColor);
            stage.Sky.bottom.Override(skyColor);
            stage.Key.intensity = keyLux;
            stage.Key.transform.rotation = Quaternion.LookRotation(keyDirection);
            stage.Rim.intensity = rimLux;
            stage.Rim.transform.rotation = Quaternion.LookRotation(RimDirection);
        }

        private static void LookSheet(Stage stage, GameObject prefab)
        {
            GameObject body = Pose(stage, prefab, 1f);
            SkinnedMeshRenderer skin = body.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var baked = Keep(stage, new Mesh());
            skin.BakeMesh(baked, true);
            Matrix4x4 toWorld = skin.transform.localToWorldMatrix;
            Vector3[] vertices = baked.vertices.Select(v => toWorld.MultiplyPoint3x4(v)).ToArray();
            int headSlot = Slot(skin, AnklagerBundleNames.HeadMaterial);
            int robeSlot = Slot(skin, "AnklagerRobe");
            Vector3[] head = baked.GetTriangles(headSlot).Distinct().Select(i => vertices[i]).ToArray();
            Vector3[] chest = baked.GetTriangles(robeSlot).Distinct().Select(i => vertices[i]).Where(p => p.y > 0.3f * Height && p.y < 0.55f * Height).ToArray();

            Shot(stage, "look", "front.png", $"Front at rest (Idle frame 0), {F(Height)} m", vertices, Vector3.back);
            Shot(stage, "look", "side.png", "Right side at rest", vertices, Vector3.left);
            Shot(stage, "look", "back.png", "Back at rest", vertices, Vector3.forward);
            Shot(stage, "look", "head.png", "Head close up, maps imported at 1024 px", head, Vector3.back);

            // The head in the dark: what the plugin's _EmissiveColor does at each glow level.
            Lights(stage, DarkBackground, 0.05f, KeyLux * 0.1f, KeyDirection, 0f);
            var block = new MaterialPropertyBlock();
            foreach (float g in GlowLevels)
            {
                Color emissive = GlowTint * (GlowFloor + GlowGain * g);
                emissive.a = 1f;
                block.SetColor("_EmissiveColor", emissive);
                skin.SetPropertyBlock(block, headSlot);
                Shot(stage, "look", $"glow_{F(g)}.png", $"Dark, glow {F(g)}: _EmissiveColor = ({F(emissive.r)}, {F(emissive.g)}, {F(emissive.b)})", head, Vector3.back);
            }

            skin.SetPropertyBlock(null, headSlot);

            // Normal maps under grazing light: the geometry alone (a flat map, same shader variant), the map as built, and
            // the map with the other green reading.
            Texture2D flat = FlatNormal(stage);
            Lights(stage, Background, 0f, GrazingLux, TopDirection, 0f);
            NormalShots(stage, skin, headSlot, flat, head, "head", "Head, top light");
            Lights(stage, Background, 0f, GrazingLux, SideDirection, 0f);
            Shot(stage, "look", "head_side_light.png", $"Head, light from its right: {Reading(FlipBodyNormalGreen)} (as built)", head, Vector3.back);
            Lights(stage, Background, 0f, GrazingLux, TopDirection, 0f);
            NormalShots(stage, skin, robeSlot, flat, chest, "robe", "Robe, top light");
            body.SetActive(false);
            Studio(stage);
        }

        private static void NormalShots(Stage stage, SkinnedMeshRenderer skin, int slot, Texture2D flat, Vector3[] frame, string part, string label)
        {
            Material[] shipped = skin.sharedMaterials;
            Material built = shipped[slot];
            foreach (var (file, map, text) in new[]
            {
                ($"{part}_geometry.png", flat, "geometry only (flat normal map)"),
                ($"{part}_built.png", null, Reading(FlipBodyNormalGreen) + " (as built)"),
                ($"{part}_other.png", OtherReading(stage, built.name), Reading(!FlipBodyNormalGreen)),
            })
            {
                Material[] swapped = (Material[])shipped.Clone();
                if (map != null)
                {
                    swapped[slot] = Keep(stage, new Material(built) { name = built.name + "_" + file });
                    swapped[slot].SetTexture("_NormalMap", map);
                }

                skin.sharedMaterials = swapped;
                Shot(stage, "look", file, label + ": " + text, frame, Vector3.back);
            }

            skin.sharedMaterials = shipped;
        }

        private static string Reading(bool flipGreen) => flipGreen ? "green flipped (Source read green-down)" : "green as stored (read green-up)";

        // A 4 x 4 linear map of (0.5, 0.5, 1): every normal along the surface's own.
        private static Texture2D FlatNormal(Stage stage)
        {
            var flat = Keep(stage, new Texture2D(4, 4, TextureFormat.RGBA32, false, true));
            flat.SetPixels32(Enumerable.Repeat(new Color32(128, 128, 255, 255), 16).ToArray());
            flat.Apply();
            return flat;
        }

        // A copy of the material's normal map imported with the other green reading, in a scratch folder Render deletes.
        private static Texture2D OtherReading(Stage stage, string material)
        {
            EnsureScratch();
            string source = BodyNormalPath(material);
            string path = ScratchDir + "/" + Path.GetFileNameWithoutExtension(source) + "_other.png";
            File.Copy(source, path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.NormalMap;
            importer.flipGreenChannel = !FlipBodyNormalGreen;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
            return Require<Texture2D>(path);
        }

        private static void EnsureScratch()
        {
            if (!AssetDatabase.IsValidFolder(ScratchDir))
                AssetDatabase.CreateFolder(Root, Path.GetFileName(ScratchDir));
        }

        // The two glow materials on quads with their centres behind a grey wall: the depth-tested one shows only above
        // the wall, the other draws through it.
        private static void GlowShot(Stage stage, AssetBundle bundle)
        {
            Lights(stage, DarkBackground, 0.2f, KeyLux * 0.5f, KeyDirection, 0f);
            var set = new List<GameObject>();
            set.Add(Box(stage, LitMaterial(stage, new Color(0.3f, 0.3f, 0.3f)), new Vector3(0f, -0.5f, 0f), new Vector3(4f, 1f, 0.1f)));
            var block = new MaterialPropertyBlock();
            block.SetColor("_UnlitColor", new Color(1f, 0.925f, 0.804f, 1f));
            var points = new List<Vector3>();
            // The camera looks along -Z, so +X is on the left of the frame.
            foreach (var (name, x) in new[] { (AnklagerBundleNames.GlowMaterial, 1f), (AnklagerBundleNames.GlowNoDepthMaterial, -1f) })
            {
                var quad = Keep(stage, GameObject.CreatePrimitive(PrimitiveType.Quad));
                Object.DestroyImmediate(quad.GetComponent<Collider>());
                quad.transform.SetPositionAndRotation(new Vector3(x, 0f, -0.5f), Quaternion.identity);
                quad.transform.localScale = Vector3.one * 1.8f;
                var renderer = quad.GetComponent<Renderer>();
                renderer.sharedMaterial = Load<Material>(bundle, MaterialPath(name));
                renderer.SetPropertyBlock(block);
                set.Add(quad);
                points.Add(quad.transform.position + new Vector3(-0.9f, -0.9f, 0f));
                points.Add(quad.transform.position + new Vector3(0.9f, 0.9f, 0f));
            }

            Shot(stage, "look", "glow_materials.png", "AnklagerGlow (left) and AnklagerGlowNoDepth (right), centres behind a wall", points.ToArray(), Vector3.back);
            set.ForEach(o => o.SetActive(false));
            Studio(stage);
        }

        private static void HeightSheet(Stage stage, GameObject prefab)
        {
            var (door, leaf, frame) = VanillaDoor(stage);
            Material figure = LitMaterial(stage, new Color(0.55f, 0.7f, 0.9f));
            Material wall = LitMaterial(stage, new Color(0.25f, 0.25f, 0.27f));
            Material floor = LitMaterial(stage, new Color(0.45f, 0.45f, 0.45f));
            stage.Panels.Add($"height||Anklager height sheet, one scale: blue figure {F(FigureHeight)} m; Lethal Company steel door leaf "
                + $"{F(leaf.size.x)} x {F(leaf.size.y)} m, top {F(leaf.max.y)} m above the floor, in its frame {F(frame.size.x)} x {F(frame.size.y)} m (front); "
                + "the wall above the leaf, with a line at the leaf's top (side)");
            foreach (bool side in new[] { false, true })
            {
                foreach (float height in SheetHeights)
                {
                    var set = new List<GameObject> { Pose(stage, prefab, height / Height) };
                    // Front: the vanilla frame around the creature. Side: the frame seen edge-on would hide the creature,
                    // so a slab marks the wall above the opening, from the leaf's top up, and a thin line carries the
                    // leaf's top across the panel.
                    door.SetActive(!side);
                    if (side)
                    {
                        set.Add(Box(stage, wall, new Vector3(0f, leaf.max.y + WallAboveDoor / 2f, 0f), new Vector3(frame.size.x, WallAboveDoor, frame.size.z)));
                        set.Add(Box(stage, wall, new Vector3(0f, leaf.max.y + 0.01f, 0f), new Vector3(frame.size.x, 0.02f, 8f)));
                    }
                    // The figure stands beside the door: to the creature's left in front, behind it in the side view.
                    Vector3 spot = side ? new Vector3(0f, 0f, -1.8f) : new Vector3(-frame.size.x / 2f - 1.1f, 0f, 0f);
                    float bodyHeight = FigureHeight - FigureWidth;
                    set.Add(Primitive(stage, PrimitiveType.Cylinder, figure, spot + Vector3.up * (bodyHeight / 2f), new Vector3(FigureWidth, bodyHeight / 2f, FigureWidth)));
                    set.Add(Primitive(stage, PrimitiveType.Sphere, figure, spot + Vector3.up * (bodyHeight + FigureWidth / 2f), Vector3.one * FigureWidth));
                    set.Add(Box(stage, floor, new Vector3(0f, -0.05f, 0f), new Vector3(10f, 0.1f, 10f)));

                    Vector3 direction = side ? Vector3.left : Vector3.back;
                    Vector3 across = side ? Vector3.forward : Vector3.right;
                    float centre = side ? -0.8f : -0.75f;
                    Place(stage, Vector3.up * HeightViewCentre + across * centre, direction, HeightViewHalf);
                    Capture(stage, "height", $"{(side ? "side" : "front")}_{F(height)}.png",
                        $"{(side ? "Side" : "Front")}: Anklager {F(height)} m (model scale {F(height / Height * ModelScale)})");
                    set.ForEach(Object.DestroyImmediate);
                }
            }
        }

        // The vanilla steel door frame with its bottom centre at the origin: the bounds of its leaf (the opening it closes)
        // and of its frame, in metres.
        private static (GameObject Door, Bounds Leaf, Bounds Frame) VanillaDoor(Stage stage)
        {
            var door = Keep(stage, (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(VanillaDoorPath)));
            Renderer frameRenderer = Bone(door.transform, "DoorFrame").GetComponent<Renderer>();
            Renderer leafRenderer = Bone(door.transform, "DoorMesh").GetComponent<Renderer>();
            Check(frameRenderer != null && leafRenderer != null, VanillaDoorPath + " has a DoorFrame and a DoorMesh renderer");
            Bounds frame = frameRenderer.bounds;
            Bounds leaf = leafRenderer.bounds;
            foreach (Renderer renderer in door.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = renderer.transform.IsChildOf(frameRenderer.transform);
            Vector3 offset = new Vector3(frame.center.x, frame.min.y, frame.center.z);
            door.transform.position -= offset;
            frame.center -= offset;
            leaf.center -= offset;
            Log($"Sheet vanilla steel door ({VanillaDoorPath}): frame {V(frame.size)} m, leaf {V(leaf.size)} m from y={F(leaf.min.y)} to {F(leaf.max.y)}");
            return (door, leaf, frame);
        }

        // An instance of the prefab at the origin, scaled, in Idle frame 0, with its Animator off.
        private static GameObject Pose(Stage stage, GameObject prefab, float scale)
        {
            GameObject body = Keep(stage, Object.Instantiate(prefab));
            body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            body.transform.localScale = Vector3.one * scale;
            Animator animator = body.GetComponentInChildren<Animator>(true);
            animator.enabled = false;
            animator.runtimeAnimatorController.animationClips.First(c => c.name == StateName(AnklagerClip.Idle)).SampleAnimation(animator.gameObject, 0f);
            return body;
        }

        private static int Slot(SkinnedMeshRenderer skin, string material)
        {
            int slot = Array.FindIndex(skin.sharedMaterials, m => m.name == material);
            Check(slot >= 0, $"{skin.name} has the material {material}");
            return slot;
        }

        // Frames the points from direction: centred on their box in camera space, sized by the larger extent.
        private static void Shot(Stage stage, string sheet, string file, string label, Vector3[] points, Vector3 direction)
        {
            Check(points.Length > 0, "points to frame for " + file);
            Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
            Quaternion inverse = Quaternion.Inverse(rotation);
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            foreach (Vector3 point in points)
            {
                Vector3 local = inverse * point;
                lo = Vector3.Min(lo, local);
                hi = Vector3.Max(hi, local);
            }

            Place(stage, rotation * ((lo + hi) * 0.5f), direction, Mathf.Max(hi.x - lo.x, hi.y - lo.y) * Margin / 2f);
            Capture(stage, sheet, file, label);
        }

        private static void Place(Stage stage, Vector3 centre, Vector3 direction, float half)
        {
            stage.Camera.orthographicSize = half;
            stage.Camera.transform.SetPositionAndRotation(centre - 20f * direction.normalized, Quaternion.LookRotation(direction, Vector3.up));
        }

        private static void Capture(Stage stage, string sheet, string file, string label)
        {
            for (int warm = 0; warm < 4; warm++)
                stage.Camera.Render();
            Check(RenderPipelineManager.currentPipeline is HDRenderPipeline, "the camera executed HDRP");
            RenderTexture.active = stage.Camera.targetTexture;
            stage.Pixels.ReadPixels(new Rect(0, 0, PanelSize, PanelSize), 0, 0);
            stage.Pixels.Apply(false);
            RenderTexture.active = null;
            string name = sheet + "_" + file;
            File.WriteAllBytes(Path.Combine(stage.Folder, name), stage.Pixels.EncodeToPNG());
            Color32[] frame = stage.Pixels.GetPixels32();
            Color32 corner = frame[0];
            float shown = frame.Count(c => Mathf.Abs(c.r - corner.r) + Mathf.Abs(c.g - corner.g) + Mathf.Abs(c.b - corner.b) > 12) / (float)frame.Length;
            Check(shown > 0.02f, $"{name} shows its subject ({F(shown)} of the pixels differ from the corner)");
            stage.Panels.Add($"{sheet}|{name}|{label}");
            Log($"Sheet panel {name}: {label}; ortho half={F(stage.Camera.orthographicSize)} camera={V(stage.Camera.transform.position)} shown={F(shown)}");
        }

        private static GameObject Box(Stage stage, Material material, Vector3 centre, Vector3 size) =>
            Primitive(stage, PrimitiveType.Cube, material, centre, size);

        private static GameObject Primitive(Stage stage, PrimitiveType type, Material material, Vector3 centre, Vector3 scale)
        {
            GameObject shape = Keep(stage, GameObject.CreatePrimitive(type));
            Object.DestroyImmediate(shape.GetComponent<Collider>());
            shape.transform.SetPositionAndRotation(centre, Quaternion.identity);
            shape.transform.localScale = scale;
            shape.GetComponent<Renderer>().sharedMaterial = material;
            return shape;
        }

        private static Material LitMaterial(Stage stage, Color color)
        {
            var material = Keep(stage, new Material(Shader.Find("HDRP/Lit")));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.2f);
            HDMaterial.ValidateMaterial(material);
            return material;
        }

        private static HDAdditionalLightData DirectionalLight(Stage stage, string name)
        {
            GameObject holder = Keep(stage, new GameObject(name));
            Light light = holder.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.shadows = LightShadows.None;
            return holder.AddComponent<HDAdditionalLightData>();
        }

        private static T Keep<T>(Stage stage, T obj) where T : Object
        {
            stage.Temporary.Add(obj);
            return obj;
        }
    }
}

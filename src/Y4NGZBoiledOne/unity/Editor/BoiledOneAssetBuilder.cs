using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace Y4NGZ.BoiledOne.Editor
{
    // Visual-only Boiled One prefab and bundle (contract: docs/boiled-one/assets.md and the S2 prefab contract).
    // The plugin adds NetworkObject, BoiledOneAI, NavMeshAgent and the AudioSources at load.
    //
    // Batch entries (never -nographics), each ending with one "[BoiledOneAssetBuilder] <step> PASS|FAIL" line
    // and exiting Unity with 0 or 1:
    //   Unity.exe -batchmode -projectPath <project> -executeMethod Y4NGZ.BoiledOne.Editor.BoiledOneAssetBuilder.RunBuildAll -logFile <log>
    //   ... -executeMethod Y4NGZ.BoiledOne.Editor.BoiledOneAssetBuilder.RunValidateBundle (validates BOILEDONE_BUNDLE)
    // Environment: BOILEDONE_SRC (source tree, default below), BOILEDONE_REST_BONES (required: rest positions of the
    // 39 bones in root space, {"bones":[{"name","unity":[x,y,z]}]}), BOILEDONE_BUNDLE (bundle to validate).
    public static class BoiledOneAssetBuilder
    {
        private const string Menu = "Y4NGZ Tools/Boiled One/";
        private const string Root = "Assets/Y4NGZ/BoiledOne";
        private const string SourceDir = Root + "/Source";
        private const string TextureDir = Root + "/Textures";
        private const string MaterialDir = Root + "/Materials";
        private const string AudioDir = Root + "/Audio";
        private const string ScareDir = Root + "/Scare";
        private const string RigPath = SourceDir + "/BoiledOne_Rig.fbx";
        private const string ControllerPath = Root + "/Controllers/BoiledOne.controller";
        private const string PrefabPath = Root + "/Prefabs/BoiledOne.prefab";
        private const string BundleDirectory = "AssetBundles/BoiledOne";
        private const string BundleName = "y4ngzboiledone.bundle";
        private const string DefaultSourceTree = @"C:\Lethal Company Modding\Monsters\Assets\BoiledOne";

        public const float ModelScale = 1f;
        // Bind-pose height of the mesh at ModelScale 1 (S1 parity).
        private const float BindHeight = 2.7014f;
        // $alphatest references: vetement sets none, the cheveux VMTs set 0.2.
        private const float ClothCutoff = 0.5f;
        private const float HairCutoff = 0.2f;
        // The 819x512 sources get one appended column repeating their last column, so 4x4 DXT1 blocks fit; the visible
        // image is u 0..819/820.
        private const int ScareSourceWidth = 819;
        private const int ScareWidth = 820;
        private const int ScareHeight = 512;
        private const TextureImporterCompression ScareCompression = TextureImporterCompression.Compressed;
        private const TextureFormat ScareFormat = TextureFormat.DXT1;
        private const float VorbisQuality = 0.7f;

        // (state and clip, frames, fps, loops). Idle3 is one held pose and keeps the importer's loop flag (off).
        private static readonly (string Name, int Frames, float Fps, bool Loop)[] Clips =
        {
            ("Idle", 105, 30f, true), ("Idle2", 105, 30f, true), ("Idle3", 105, 50f, false), ("Attack", 151, 30f, false),
        };
        // (material, base part, alpha cutoff or 0, two-sided, fallback smoothness, mask part or null,
        // reconstructed OpenGL tangent-space normal part or null, normal scale); names are the FBX slots.
        private static readonly (string Name, string Base, float Cutoff, bool TwoSided, float Smoothness, string Mask, string Normal, float NormalScale)[] Materials =
        {
            ("boiled_cage_material", "cage", 0f, false, 0.38f, "cage", null, 0f),
            ("boiled_organes_material", "organes", 0f, false, 0.48f, "organes", null, 0f),
            ("boiled_vetement_material", "vetement", ClothCutoff, true, 0.15f, null, null, 0f),
            ("boiled_noir_material", "vetement", 0f, false, 0.15f, null, null, 0f),
            ("boiled_tete_material", "tete", 0f, false, 0.40f, "tete", "tete", 0.75f),
            ("boiled_wawa_material", "wawa", 0f, false, 0.50f, null, null, 0f),
            ("boiled_cheveux-1_material", "cheveux-1", HairCutoff, true, 0.25f, null, null, 0f),
            ("boiled_cheveux-2_material", "cheveux-2", HairCutoff, true, 0.25f, null, null, 0f),
            ("boiled_cheveux-3_material", "cheveux-3", HairCutoff, true, 0.25f, null, null, 0f),
            ("boiled_machoire_material", "machoire", 0f, false, 0.38f, "machoire", null, 0f),
            ("boiled_yeux_material", "yeux", 0f, false, 0.80f, null, null, 0f),
        };
        private static readonly string[] Sounds =
        {
            "attack speak", "dead", "down", "finalattack", "heartbeat", "scaryattacksound", "scream", "scream2",
            "speak1", "speak2", "speak3", "speak4", "speak5", "warning voice",
        };
        // The clips of 4 s and longer stay compressed in memory; the short ones decompress on load.
        private static readonly string[] CompressedInMemorySounds = { "attack speak", "speak1", "speak2", "speak3", "speak4", "speak5" };
        private static readonly string[] ScareSets = { "screenvis", "screenvis2", "screenvis3" };
        private const int ScareImagesPerSet = 20;
        // Attack events (seconds) and S1's Head-to-camera distance there (metres).
        private static readonly (string Event, int Frame, float HeadCamera)[] AttackEvents =
        {
            ("speak", 4, 1.902f), ("heartsound", 19, 1.902f), ("horrorfx", 109, 0.746f), ("killplayer", 132, 0.432f), ("endcamera", 139, 1.304f),
        };

        [Serializable] private class RestBone { public string name; public float[] unity; }
        [Serializable] private class RestBones { public RestBone[] bones; }

        [MenuItem(Menu + "Build All")]
        public static void BuildAll() => Run("BUILD_ALL", BuildSteps);

        public static void RunBuildAll() => Exit(Run("BUILD_ALL", BuildSteps));

        public static void RunValidateBundle() => Exit(Run("VALIDATE", ValidateBundle));

        private static void BuildSteps()
        {
            Log("BuildAll START Unity=" + Application.unityVersion);
            CopyInputs();
            ImportTextures();
            ImportAudio();
            BuildMaterials();
            ImportModels();
            BuildController();
            BuildPrefab();
            BuildBundle();
            ValidateBundle();
        }

        private static bool Run(string step, Action action)
        {
            bool ok = false;
            try
            {
                action();
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError("[BoiledOneAssetBuilder] " + e);
            }
            Log(step + (ok ? " PASS" : " FAIL"));
            return ok;
        }

        private static void Exit(bool ok)
        {
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        [MenuItem(Menu + "Copy Inputs")]
        public static void CopyInputs()
        {
            string source = Environment.GetEnvironmentVariable("BOILEDONE_SRC");
            if (string.IsNullOrEmpty(source)) source = DefaultSourceTree;
            int copied = 0;
            copied += Copy(Path.Combine(source, "BoiledOne_Rig.fbx"), RigPath);
            foreach (var clip in Clips)
                copied += Copy(Path.Combine(source, "BoiledOne@" + clip.Name + ".fbx"), ClipPath(clip.Name));
            foreach (string texture in TextureNames())
                copied += Copy(Path.Combine(source, "Textures", texture), TextureDir + "/" + texture);
            foreach (string sound in Sounds)
                copied += Copy(Path.Combine(source, "Audio", sound + ".wav"), SoundPath(sound));
            foreach (string scare in ScarePaths())
                copied += Write(PadScare(Path.Combine(source, scare.Substring(Root.Length + 1))), scare);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Log($"CopyInputs PASS: source={source}; {copied} files copied, the rest already equal");
        }

        private static int Copy(string from, string assetPath)
        {
            Check(File.Exists(from), "source file " + from);
            return Write(File.ReadAllBytes(from), assetPath);
        }

        private static int Write(byte[] bytes, string assetPath)
        {
            if (File.Exists(assetPath) && File.ReadAllBytes(assetPath).AsSpan().SequenceEqual(bytes)) return 0;
            Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
            File.WriteAllBytes(assetPath, bytes);
            return 1;
        }

        // PNG of the source image with its last column repeated once on the right; every source pixel keeps its place.
        private static byte[] PadScare(string from)
        {
            Check(File.Exists(from), "source file " + from);
            var source = new Texture2D(2, 2);
            source.LoadImage(File.ReadAllBytes(from));
            Check(source.width == ScareSourceWidth && source.height == ScareHeight, $"{from} is {ScareSourceWidth}x{ScareHeight}");
            Color32[] pixels = source.GetPixels32(), padded = new Color32[ScareWidth * ScareHeight];
            for (int y = 0; y < ScareHeight; y++)
            {
                Array.Copy(pixels, y * ScareSourceWidth, padded, y * ScareWidth, ScareSourceWidth);
                padded[y * ScareWidth + ScareSourceWidth] = pixels[y * ScareSourceWidth + ScareSourceWidth - 1];
            }
            var target = new Texture2D(ScareWidth, ScareHeight, TextureFormat.RGB24, false);
            target.SetPixels32(padded);
            byte[] png = target.EncodeToPNG();
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(target);
            return png;
        }

        [MenuItem(Menu + "Import Textures")]
        public static void ImportTextures()
        {
            foreach (var group in Materials.GroupBy(m => m.Base))
                ConfigureBaseTexture(TexturePath(group.Key), group.Max(m => m.Cutoff));
            foreach (string part in MaskParts())
                ConfigureMaskTexture(MaskTexturePath(part));
            foreach (string part in NormalParts())
                ConfigureNormalTexture(NormalTexturePath(part));
            foreach (string path in ScarePaths())
            {
                var importer = Importer<TextureImporter>(path);
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.None;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = 1024;
                importer.textureCompression = ScareCompression;
                importer.isReadable = false;
                importer.SaveAndReimport();
                Texture2D texture = Require<Texture2D>(path);
                Check(texture.width == ScareWidth && texture.height == ScareHeight && texture.mipmapCount == 1 && texture.format == ScareFormat, $"{path} {ScareWidth}x{ScareHeight} {ScareFormat} without mipmaps");
            }
            Log($"ImportTextures PASS: {TextureNames().Count()} material maps (10 diffuse sRGB, {MaskParts().Count()} linear _MaskMap, {NormalParts().Count()} OpenGL _NormalMap; max 1024, mipmaps); {ScarePaths().Count()} scare images {ScareWidth}x{ScareHeight} (source {ScareSourceWidth} wide + 1 repeated column) sRGB clamp no mipmaps npot None {ScareCompression} format={ScareFormat}");
        }

        private static void ConfigureBaseTexture(string path, float cutoff)
        {
            var importer = Importer<TextureImporter>(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = true;
            // Cutout maps keep their alpha-tested coverage in the smaller mipmaps.
            importer.mipMapsPreserveCoverage = cutoff > 0f;
            importer.alphaTestReferenceValue = cutoff > 0f ? cutoff : 0.5f;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }

        private static void ConfigureMaskTexture(string path)
        {
            var importer = Importer<TextureImporter>(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = true;
            importer.mipMapsPreserveCoverage = false;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }

        private static void ConfigureNormalTexture(string path)
        {
            var importer = Importer<TextureImporter>(path);
            importer.textureType = TextureImporterType.NormalMap;
            // Reconstructed tete_normal_ts is already OpenGL tangent-space (+G up); never flip green.
            importer.flipGreenChannel = false;
            importer.sRGBTexture = false;
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.isReadable = false;
            importer.SaveAndReimport();
        }

        [MenuItem(Menu + "Import Audio")]
        public static void ImportAudio()
        {
            foreach (string sound in Sounds)
            {
                string path = SoundPath(sound);
                var importer = Importer<AudioImporter>(path);
                importer.forceToMono = false;
                importer.loadInBackground = false;
                importer.ambisonic = false;
                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                settings.loadType = SoundLoadType(sound);
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = VorbisQuality;
                settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
                AudioClip clip = Require<AudioClip>(path);
                Check(clip.channels == 2 && clip.frequency == 44100 && clip.loadType == SoundLoadType(sound), sound + " stereo 44.1 kHz " + SoundLoadType(sound));
                Log($"Import audio {sound}: length={F(clip.length)} channels={clip.channels} frequency={clip.frequency} loadType={clip.loadType} Vorbis quality={F(VorbisQuality)}");
            }
            Log($"ImportAudio PASS: {Sounds.Length} stereo Vorbis AudioClips");
        }

        [MenuItem(Menu + "Build Materials")]
        public static void BuildMaterials()
        {
            Directory.CreateDirectory(MaterialDir);
            Shader shader = Shader.Find("HDRP/Lit");
            Check(shader != null && shader.isSupported, "supported HDRP/Lit shader");
            foreach (var m in Materials)
            {
                string path = MaterialPath(m.Name);
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(shader) { name = m.Name };
                    AssetDatabase.CreateAsset(material, path);
                }
                else
                {
                    var defaults = new Material(shader);
                    material.shader = shader;
                    material.CopyPropertiesFromMaterial(defaults);
                    Object.DestroyImmediate(defaults);
                }
                material.SetColor("_BaseColor", Color.white);
                material.SetTexture("_BaseColorMap", Require<Texture2D>(TexturePath(m.Base)));
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Smoothness", m.Smoothness);
                if (m.Mask != null)
                {
                    material.SetTexture("_MaskMap", Require<Texture2D>(MaskTexturePath(m.Mask)));
                    material.SetFloat("_MetallicRemapMin", 0f);
                    material.SetFloat("_MetallicRemapMax", 0f);
                    material.SetFloat("_SmoothnessRemapMin", 0f);
                    material.SetFloat("_SmoothnessRemapMax", 1f);
                    material.SetFloat("_AORemapMin", 0f);
                    material.SetFloat("_AORemapMax", 1f);
                }
                if (m.Normal != null)
                {
                    material.SetTexture("_NormalMap", Require<Texture2D>(NormalTexturePath(m.Normal)));
                    material.SetFloat("_NormalScale", m.NormalScale);
                }
                material.SetFloat("_AlphaCutoffEnable", m.Cutoff > 0f ? 1f : 0f);
                material.SetFloat("_AlphaCutoff", m.Cutoff > 0f ? m.Cutoff : 0.5f);
                material.SetFloat("_DoubleSidedEnable", m.TwoSided ? 1f : 0f);
                material.SetFloat("_DoubleSidedNormalMode", 1f); // Mirror
                HDMaterial.ValidateMaterial(material);
                HDShaderUtils.ResetMaterialKeywords(material);
                EditorUtility.SetDirty(material);
                Log($"Material {m.Name}: base={m.Base} mask={(m.Mask ?? "none")} normal={(m.Normal != null ? m.Normal + "@" + F(m.NormalScale) : "none")} cutoff={(m.Cutoff > 0f ? F(m.Cutoff) : "off")} twoSided={m.TwoSided} smoothness={F(m.Smoothness)} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
            }
            AssetDatabase.SaveAssets();
            Log($"BuildMaterials PASS: {Materials.Length} HDRP/Lit materials");
        }

        [MenuItem(Menu + "Import Models")]
        public static void ImportModels()
        {
            var rig = Importer<ModelImporter>(RigPath);
            ConfigureModel(rig);
            rig.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            rig.importAnimation = false;
            rig.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            rig.materialLocation = ModelImporterMaterialLocation.InPrefab;
            foreach (var m in Materials)
                rig.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.Name), Require<Material>(MaterialPath(m.Name)));
            rig.SaveAndReimport();
            Avatar avatar = Require<Avatar>(RigPath);
            Check(avatar.isValid && !avatar.isHuman, "valid Generic avatar");
            GameObject model = Require<GameObject>(RigPath);
            foreach (var clip in Clips)
            {
                string path = ClipPath(clip.Name);
                var importer = Importer<ModelImporter>(path);
                ConfigureModel(importer);
                importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = avatar;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.importAnimation = true;
                importer.animationCompression = ModelImporterAnimationCompression.Off;
                importer.resampleCurves = true;
                ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
                Check(takes.Length == 1, path + " holds one take");
                ModelImporterClipAnimation take = takes[0];
                take.name = clip.Name;
                if (clip.Name != "Idle3") take.loopTime = clip.Loop;
                take.loopPose = false;
                take.keepOriginalOrientation = true;
                take.keepOriginalPositionY = true;
                take.keepOriginalPositionXZ = true;
                importer.clipAnimations = new[] { take };
                importer.SaveAndReimport();
                AnimationClip imported = LoadClip(clip.Name);
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(imported);
                Check(bindings.Length > 0 && bindings.All(b => b.path.Length == 0 || model.transform.Find(b.path) != null), clip.Name + " curves bind to the rig");
                Check(Mathf.Abs(imported.length - (clip.Frames - 1) / clip.Fps) < 0.001f && Mathf.Approximately(imported.frameRate, clip.Fps), clip.Name + " length and frame rate");
                Check(imported.isLooping == clip.Loop && imported.averageSpeed.sqrMagnitude < 1e-6f, clip.Name + " loop flag and no root motion");
                Log($"Import clip {clip.Name}: length={F(imported.length)} fps={F(imported.frameRate)} loop={imported.isLooping} bindings={bindings.Length} averageSpeed={V(imported.averageSpeed)}");
            }
            var renderer = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            Check(renderer.sharedMaterials.Select(m => m.name).OrderBy(n => n).SequenceEqual(Materials.Select(m => m.Name).OrderBy(n => n)), "every FBX slot remapped to its material");
            Log($"ImportModels PASS: Generic avatar from BoiledOne_Rig.fbx, scale={F(ModelScale)}, no root node, optimizeGameObjects off, {Clips.Length} clips (animation compression off), {renderer.sharedMaterials.Length} slots remapped");
        }

        private static void ConfigureModel(ModelImporter importer)
        {
            importer.globalScale = ModelScale;
            importer.useFileScale = true;
            importer.bakeAxisConversion = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.isReadable = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.preserveHierarchy = true;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.optimizeGameObjects = false;
            importer.motionNodeName = string.Empty;
        }

        [MenuItem(Menu + "Build Controller")]
        public static void BuildController()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            else
            {
                // Keep the asset (and its GUID): drop the old layer and its states, then add a fresh base layer.
                controller.layers = Array.Empty<AnimatorControllerLayer>();
                foreach (Object subasset in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                    if (subasset != controller) Object.DestroyImmediate(subasset, true);
                controller.AddLayer("Base Layer");
            }
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            for (int i = 0; i < Clips.Length; i++)
            {
                AnimatorState state = machine.AddState(Clips[i].Name, new Vector3(300f, i * 80f));
                state.motion = LoadClip(Clips[i].Name);
                state.writeDefaultValues = true;
                if (i == 0) machine.defaultState = state;
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            Log($"BuildController PASS: 1 layer, states {string.Join(", ", machine.states.Select(s => s.state.name))}, default {machine.defaultState.name}, no parameters, no transitions");
        }

        [MenuItem(Menu + "Build Prefab")]
        public static void BuildPrefab()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            int enemies = LayerMask.NameToLayer("Enemies");
            int scanLayer = LayerMask.NameToLayer("ScanNode");
            Check(enemies == 19 && scanLayer == 22, "layers Enemies=19 and ScanNode=22");
            Check(UnityEditorInternal.InternalEditorUtility.tags.Contains("Enemy") && UnityEditorInternal.InternalEditorUtility.tags.Contains("DoNotSet"), "tags Enemy and DoNotSet");
            Bounds body = IdleBounds();
            var root = new GameObject("BoiledOne") { layer = enemies, tag = "Enemy" };
            try
            {
                var visual = new GameObject("VisualRoot") { layer = enemies };
                visual.transform.SetParent(root.transform, false);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(RigPath));
                model.transform.SetParent(visual.transform, false);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = enemies;
                Animator animator = model.GetComponent<Animator>();
                Check(animator != null && animator.avatar != null, "rig Animator with avatar");
                animator.runtimeAnimatorController = Require<AnimatorController>(ControllerPath);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                SkinnedMeshRenderer renderer = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                Check(renderer.name == "BoiledOneMesh", "SkinnedMeshRenderer BoiledOneMesh");
                renderer.updateWhenOffscreen = true;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;

                var scan = new GameObject("ScanNode") { layer = scanLayer, tag = "DoNotSet" };
                scan.transform.SetParent(root.transform, false);
                scan.transform.localPosition = body.center;
                scan.AddComponent<BoxCollider>().isTrigger = true;
                var properties = scan.AddComponent<ScanNodeProperties>();
                properties.headerText = "The Boiled One";
                properties.subText = string.Empty;
                properties.nodeType = 1;
                properties.minRange = 1;
                properties.maxRange = 20;
                properties.requiresLineOfSight = true;
                properties.creatureScanID = -1;

                var collision = new GameObject("Collision") { layer = enemies };
                collision.transform.SetParent(root.transform, false);
                var box = collision.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = body.center;
                box.size = body.size;
                var rigidbody = collision.AddComponent<Rigidbody>();
                rigidbody.isKinematic = true;
                rigidbody.useGravity = false;
                var detect = collision.AddComponent<EnemyAICollisionDetect>();
                detect.canCollideWithEnemies = false;
                detect.onlyCollideWhenGrounded = false;
                detect.alwaysAllowHitting = false;

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                Check(saved, "prefab save");
                Log($"BuildPrefab PASS: {PrefabPath}; rig {model.name}; ScanNode at {V(scan.transform.localPosition)}; Collision box center={V(box.center)} size={V(box.size)} (Idle frame 0 mesh bounds)");
            }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
        }

        // Root-space bounds of the skinned mesh in Idle frame 0, on a probe instance at the origin.
        private static Bounds IdleBounds()
        {
            var probe = Object.Instantiate(Require<GameObject>(RigPath));
            try
            {
                LoadClip("Idle").SampleAnimation(probe, 0f);
                return MeshBounds(probe.GetComponentInChildren<SkinnedMeshRenderer>(true), probe.transform);
            }
            finally { Object.DestroyImmediate(probe); }
        }

        private static Bounds MeshBounds(SkinnedMeshRenderer renderer, Transform space)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, true);
                Vector3[] vertices = mesh.vertices;
                Check(vertices.Length > 0, "baked mesh vertices");
                Transform t = renderer.transform;
                var bounds = new Bounds(space.InverseTransformPoint(t.position + t.rotation * vertices[0]), Vector3.zero);
                foreach (Vector3 v in vertices) bounds.Encapsulate(space.InverseTransformPoint(t.position + t.rotation * v));
                return bounds;
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [MenuItem(Menu + "Build Bundle")]
        public static void BuildBundle()
        {
            Directory.CreateDirectory(BundleDirectory);
            var build = new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = ContractAssets().Select(a => a.Path).ToArray(),
            };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(BundleDirectory, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
            Check(manifest != null, "bundle manifest");
            string file = Path.Combine(BundleDirectory, BundleName);
            Log($"BuildBundle PASS: {Path.GetFullPath(file)} bytes={new FileInfo(file).Length} explicit assets={build.assetNames.Length} compression=ChunkBasedCompression");
        }

        [MenuItem(Menu + "Validate Bundle")]
        public static void ValidateBundle()
        {
            string file = Environment.GetEnvironmentVariable("BOILEDONE_BUNDLE");
            if (string.IsNullOrEmpty(file)) file = Path.Combine(BundleDirectory, BundleName);
            AssetBundle bundle = AssetBundle.LoadFromFile(file);
            Check(bundle != null, "load " + file);
            GameObject instance = null;
            try
            {
                Log($"Validate {Path.GetFullPath(file)} bytes={new FileInfo(file).Length}");
                var expected = ContractAssets().ToArray();
                Check(bundle.GetAllAssetNames().Length == expected.Length, $"bundle lists {expected.Length} explicit assets (found {bundle.GetAllAssetNames().Length})");
                foreach (var (path, type) in expected)
                {
                    Object asset = bundle.LoadAsset(path);
                    Check(asset != null && type.IsInstanceOfType(asset), $"{path} loads as {type.Name}");
                    Log($"Asset {path} type={asset.GetType().Name} name={asset.name}");
                }
                ValidateAudio(bundle);
                ValidateScare(bundle);

                GameObject prefab = bundle.LoadAsset<GameObject>(PrefabPath);
                ValidatePrefab(prefab);
                instance = Object.Instantiate(prefab);
                ValidatePose(instance.transform);
                Log("ValidateBundle PASS");
            }
            finally
            {
                if (instance != null) Object.DestroyImmediate(instance);
                bundle.Unload(true);
            }
        }

        private static void ValidateAudio(AssetBundle bundle)
        {
            foreach (string sound in Sounds)
            {
                AudioClip clip = bundle.LoadAsset<AudioClip>(SoundPath(sound));
                Check(clip.name == sound && clip.channels == 2 && clip.frequency == 44100 && clip.loadType == SoundLoadType(sound) && clip.length > 1f, sound + " stereo 44.1 kHz " + SoundLoadType(sound));
                Log($"Audio {sound}: length={F(clip.length)} channels={clip.channels} frequency={clip.frequency} loadType={clip.loadType}");
            }
        }

        private static void ValidateScare(AssetBundle bundle)
        {
            foreach (string path in ScarePaths())
            {
                Texture2D texture = bundle.LoadAsset<Texture2D>(path);
                bool srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
                Log($"Scare {path}: {texture.width}x{texture.height} format={texture.format}/{texture.graphicsFormat} mips={texture.mipmapCount} wrap={texture.wrapMode} sRGB={srgb}");
                Check(texture.width == ScareWidth && texture.height == ScareHeight && texture.format == ScareFormat && texture.mipmapCount == 1 && texture.wrapMode == TextureWrapMode.Clamp && srgb, path + " size, format, no mipmaps, clamp, sRGB");
            }
            Log($"Scare images PASS: {ScarePaths().Count()} Texture2D {ScareWidth}x{ScareHeight} {ScareFormat}, 1 mip, clamp, sRGB");
        }

        private static void ValidatePrefab(GameObject prefab)
        {
            Transform root = prefab.transform;
            Check(root.GetComponents<Component>().Length == 1 && prefab.layer == 19 && prefab.CompareTag("Enemy"), "root: Transform only, layer Enemies, tag Enemy");
            Transform visual = root.Find("VisualRoot");
            Check(visual != null && visual.localPosition == Vector3.zero && visual.localRotation == Quaternion.identity && visual.localScale == Vector3.one && visual.childCount == 1, "VisualRoot identity with one rig");
            Transform rig = visual.GetChild(0);
            Animator animator = rig.GetComponent<Animator>();
            Log($"Animator on {rig.name}: controller={(animator != null && animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "null")} avatar={(animator != null && animator.avatar != null ? animator.avatar.name + " valid=" + animator.avatar.isValid + " human=" + animator.avatar.isHuman : "null")} applyRootMotion={animator != null && animator.applyRootMotion} culling={(animator != null ? animator.cullingMode.ToString() : "-")}");
            Check(animator != null && animator.runtimeAnimatorController != null && animator.runtimeAnimatorController.name == "BoiledOne" && animator.avatar != null && animator.avatar.isValid && !animator.avatar.isHuman && !animator.applyRootMotion && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate, "rig Animator (controller, Generic avatar, no root motion, AlwaysAnimate)");
            SkinnedMeshRenderer renderer = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            Check(renderer.name == "BoiledOneMesh" && renderer.updateWhenOffscreen && renderer.sharedMesh != null, "SkinnedMeshRenderer BoiledOneMesh updateWhenOffscreen");
            foreach (Material material in renderer.sharedMaterials)
            {
                var m = Materials.Single(x => x.Name == material.name);
                bool clip = material.GetFloat("_AlphaCutoffEnable") > 0.5f;
                bool twoSided = material.GetFloat("_DoubleSidedEnable") > 0.5f;
                bool expectMask = m.Mask != null;
                bool expectNormal = m.Normal != null;
                Texture2D baseTex = material.GetTexture("_BaseColorMap") as Texture2D;
                Texture2D maskTex = material.GetTexture("_MaskMap") as Texture2D;
                Texture2D normalTex = material.GetTexture("_NormalMap") as Texture2D;
                Check(baseTex != null && baseTex.width <= 1024 && baseTex.height <= 1024, material.name + " base map <= 1024");
                Check(material.shader.name == "HDRP/Lit" && material.shader.isSupported && clip == m.Cutoff > 0f && clip == material.IsKeywordEnabled("_ALPHATEST_ON")
                    && (!clip || Mathf.Approximately(material.GetFloat("_AlphaCutoff"), m.Cutoff)) && twoSided == m.TwoSided && twoSided == material.IsKeywordEnabled("_DOUBLESIDED_ON")
                    && expectMask == (maskTex != null) && expectMask == material.IsKeywordEnabled("_MASKMAP")
                    && (!expectMask || (maskTex.width <= 1024 && maskTex.height <= 1024 && !GraphicsFormatUtility.IsSRGBFormat(maskTex.graphicsFormat)))
                    && expectNormal == (normalTex != null) && expectNormal == material.IsKeywordEnabled("_NORMALMAP")
                    && (!expectNormal || (normalTex.width <= 1024 && normalTex.height <= 1024 && Mathf.Approximately(material.GetFloat("_NormalScale"), m.NormalScale))),
                    material.name + " settings");
                Log($"Material {material.name}: shader={material.shader.name} base={baseTex.name} mask={(maskTex != null ? maskTex.name + "(linear=" + !GraphicsFormatUtility.IsSRGBFormat(maskTex.graphicsFormat) + ")" : "none")} normal={(normalTex != null ? normalTex.name + "@" + F(material.GetFloat("_NormalScale")) : "none")} alphaClip={(clip ? F(material.GetFloat("_AlphaCutoff")) : "off")} twoSided={twoSided} smoothness={F(material.GetFloat("_Smoothness"))} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
            }
            Check(renderer.sharedMaterials.Length == Materials.Length, $"{Materials.Length} material slots");
            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            foreach (var c in Clips)
            {
                AnimationClip clip = clips.Single(x => x.name == c.Name);
                Check(clip.isLooping == c.Loop && Mathf.Abs(clip.length - (c.Frames - 1) / c.Fps) < 0.001f, c.Name + " loop and length");
                Log($"Clip {c.Name}: length={F(clip.length)} fps={F(clip.frameRate)} loop={clip.isLooping}");
            }
            Check(clips.Length == Clips.Length, $"{Clips.Length} controller clips");
            foreach (string bone in new[] { "camera", "facelight" })
                Log($"Bone {bone}: path={HierarchyPath(root, rig.GetComponentsInChildren<Transform>(true).Single(t => t.name == bone))}");

            Transform scan = root.Find("ScanNode");
            var properties = scan.GetComponent<ScanNodeProperties>();
            var scanBox = scan.GetComponent<BoxCollider>();
            Check(scan.gameObject.layer == 22 && scan.CompareTag("DoNotSet") && scanBox != null && scanBox.isTrigger && properties.headerText == "The Boiled One" && properties.subText == string.Empty && properties.nodeType == 1 && properties.minRange == 1 && properties.maxRange == 20 && properties.requiresLineOfSight && properties.creatureScanID == -1, "ScanNode");
            Transform collision = root.Find("Collision");
            var box = collision.GetComponent<BoxCollider>();
            var body = collision.GetComponent<Rigidbody>();
            var detect = collision.GetComponent<EnemyAICollisionDetect>();
            Check(collision.gameObject.layer == 19 && collision.GetComponents<Collider>().Length == 1 && box.isTrigger && body.isKinematic && !body.useGravity && detect != null && !detect.canCollideWithEnemies && !detect.onlyCollideWhenGrounded && !detect.alwaysAllowHitting && detect.mainScript == null, "Collision");
            Check(root.childCount == 3, "root children VisualRoot, ScanNode, Collision");
            Log($"Hierarchy: {string.Join(" | ", root.GetComponentsInChildren<Transform>(true).Where(t => t.parent == root || t == rig || t.parent == rig).Select(t => HierarchyPath(root, t) + " [" + string.Join(",", t.GetComponents<Component>().Select(c => c.GetType().Name)) + "] layer=" + t.gameObject.layer))}");
            Log($"ScanNode local={V(scan.localPosition)} box={V(scanBox.size)}; Collision box center={V(box.center)} size={V(box.size)}");

            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            Check(all.All(t => t.name.IndexOf("MapDot", StringComparison.OrdinalIgnoreCase) < 0), "rule: no MapDot");
            Log("Rule PASS: no MapDot");
            Check(root.GetComponentsInChildren<Collider>(true).All(c => c.isTrigger), "rule: no non-trigger collider");
            Log($"Rule PASS: no non-trigger collider ({root.GetComponentsInChildren<Collider>(true).Length} colliders, all triggers)");
            var allowed = new[] { typeof(Transform), typeof(Animator), typeof(SkinnedMeshRenderer), typeof(BoxCollider), typeof(Rigidbody), typeof(ScanNodeProperties), typeof(EnemyAICollisionDetect) };
            Component[] components = root.GetComponentsInChildren<Component>(true);
            Check(components.All(c => c != null && allowed.Contains(c.GetType())), "rule: no NetworkObject, NetworkTransform or plugin script (only " + string.Join(", ", allowed.Select(t => t.Name)) + ")");
            Log($"Rule PASS: no NetworkObject/NetworkTransform/plugin script; component types {string.Join(", ", components.Select(c => c.GetType().Name).Distinct())}");
        }

        private static void ValidatePose(Transform root)
        {
            Transform rig = root.Find("VisualRoot").GetChild(0);
            var bones = rig.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.Single());
            SkinnedMeshRenderer renderer = rig.GetComponentInChildren<SkinnedMeshRenderer>(true);

            string restFile = Environment.GetEnvironmentVariable("BOILEDONE_REST_BONES");
            if (string.IsNullOrEmpty(restFile))
            {
                string source = Environment.GetEnvironmentVariable("BOILEDONE_SRC");
                if (string.IsNullOrEmpty(source)) source = DefaultSourceTree;
                restFile = Path.Combine(source, "s1-rest-bones.json");
            }
            Check(!string.IsNullOrEmpty(restFile) && File.Exists(restFile), "BOILEDONE_REST_BONES names the rest-bone JSON (" + restFile + ")");
            RestBone[] rest = JsonUtility.FromJson<RestBones>(File.ReadAllText(restFile)).bones;
            Check(rest.Length == 39, "39 bones in the rest-bone JSON");
            float worst = 0f;
            foreach (RestBone bone in rest)
            {
                Check(bones.ContainsKey(bone.name), "bone " + bone.name);
                Vector3 position = root.InverseTransformPoint(bones[bone.name].position);
                float error = Vector3.Distance(position, new Vector3(bone.unity[0], bone.unity[1], bone.unity[2]) * ModelScale);
                worst = Mathf.Max(worst, error);
                Log($"Rest {bone.name}: root={V(position)} error={(error * 1000f).ToString("0.000", CultureInfo.InvariantCulture)} mm");
            }
            Check(worst <= 0.001f, "rest bones within 1 mm");
            Log($"Rest bones PASS: 39 bones, max error {(worst * 1000f).ToString("0.000", CultureInfo.InvariantCulture)} mm (file {restFile})");

            Bounds bind = MeshBounds(renderer, root);
            Check(Mathf.Abs(bind.size.y - BindHeight * ModelScale) <= 0.01f && Mathf.Abs(bind.min.y) <= 0.01f, "bind pose height and floor");
            Log($"Bind pose: height={F(bind.size.y)} m (expected {F(BindHeight * ModelScale)}), lowest vertex y={F(bind.min.y)}, bounds center={V(bind.center)} size={V(bind.size)}");

            AnimationClip[] clips = rig.GetComponent<Animator>().runtimeAnimatorController.animationClips;
            clips.Single(c => c.name == "Idle").SampleAnimation(rig.gameObject, 0f);
            Bounds idle = MeshBounds(renderer, root);
            Vector3 eyes = (root.InverseTransformPoint(bones["Eye.Left"].position) + root.InverseTransformPoint(bones["Eye.Right"].position)) * 0.5f;
            Vector3 face = eyes - root.InverseTransformPoint(bones["Head"].position);
            float faceAngle = Vector3.SignedAngle(Vector3.forward, new Vector3(face.x, 0f, face.z), Vector3.up);
            Check(Mathf.Abs(idle.min.y) <= 0.01f && Mathf.Abs(faceAngle) <= 10f, "Idle frame 0 floor and facing +Z");
            Log($"Idle frame 0: height={F(idle.size.y)} m, lowest vertex y={F(idle.min.y)}, face (eyes midpoint - Head)={V(face)} angle to +Z={F(faceAngle)} deg");

            AnimationClip attack = clips.Single(c => c.name == "Attack");
            string viewName = null;
            foreach (var e in AttackEvents)
            {
                float seconds = e.Frame / 30f;
                attack.SampleAnimation(rig.gameObject, seconds);
                Transform camera = bones["camera"];
                Vector3 position = root.InverseTransformPoint(camera.position);
                Vector3 head = root.InverseTransformPoint(bones["Head"].position);
                var axes = new[]
                {
                    ("+X", camera.right), ("-X", -camera.right), ("+Y", camera.up), ("-Y", -camera.up), ("+Z", camera.forward), ("-Z", -camera.forward),
                }.Select(a => (Name: a.Item1, Dir: root.InverseTransformDirection(a.Item2))).ToArray();
                // The view looks back at the creature (its root, horizontally) and upwards.
                var view = axes.Where(a => Vector2.Angle(new Vector2(a.Dir.x, a.Dir.z), new Vector2(-position.x, -position.z)) < 45f && Elevation(a.Dir) > 40f && Elevation(a.Dir) < 75f).ToArray();
                Check(view.Length == 1 && (viewName == null || viewName == view[0].Name), $"one camera axis looks back at the creature 40-75 deg up at {F(seconds)} s");
                viewName = view[0].Name;
                var up = axes.Where(a => Mathf.Abs(Vector3.Dot(a.Dir, view[0].Dir)) < 0.1f).OrderByDescending(a => a.Dir.y).First();
                float distance = Vector3.Distance(position, head);
                Check(Mathf.Abs(distance - e.HeadCamera * ModelScale) <= 0.01f, $"Head-camera distance at {e.Event}");
                Log($"Kill view {e.Event} t={F(seconds)} s: camera root={V(position)} right={V(axes[0].Dir)} up={V(axes[2].Dir)} forward={V(axes[4].Dir)}; view axis {view[0].Name}={V(view[0].Dir)} elevation={F(Elevation(view[0].Dir))} deg, up axis {up.Name}; Head-camera {F(distance)} m (S1 {F(e.HeadCamera)})");
            }
            Log($"Kill view PASS: the camera bone looks along its local {viewName} axis at all {AttackEvents.Length} events");
        }

        private static float Elevation(Vector3 direction) => Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;

        private static IEnumerable<(string Path, Type Type)> ContractAssets()
        {
            yield return (PrefabPath, typeof(GameObject));
            yield return (ControllerPath, typeof(RuntimeAnimatorController));
            foreach (string sound in Sounds) yield return (SoundPath(sound), typeof(AudioClip));
            foreach (string scare in ScarePaths()) yield return (scare, typeof(Texture2D));
        }

        private static IEnumerable<string> ScarePaths() =>
            ScareSets.SelectMany(set => Enumerable.Range(1, ScareImagesPerSet).Select(i => $"{ScareDir}/{set}/{i}.png"));

        private static IEnumerable<string> MaskParts() =>
            Materials.Where(m => m.Mask != null).Select(m => m.Mask).Distinct();

        private static IEnumerable<string> NormalParts() =>
            Materials.Where(m => m.Normal != null).Select(m => m.Normal).Distinct();

        private static IEnumerable<string> TextureNames() =>
            Materials.Select(m => TextureFile(m.Base))
                .Concat(MaskParts().Select(MaskTextureFile))
                .Concat(NormalParts().Select(NormalTextureFile))
                .Distinct();

        private static string TextureFile(string part) => $"boiled_by-doumty_{part}_coat-dif.png";
        private static string TexturePath(string part) => TextureDir + "/" + TextureFile(part);
        private static string MaskTextureFile(string part) => $"boiled_by-doumty_{part}_mask.png";
        private static string MaskTexturePath(string part) => TextureDir + "/" + MaskTextureFile(part);
        private static string NormalTextureFile(string part) => $"boiled_by-doumty_{part}_normal_ts.png";
        private static string NormalTexturePath(string part) => TextureDir + "/" + NormalTextureFile(part);
        private static string MaterialPath(string name) => MaterialDir + "/" + name + ".mat";
        private static string ClipPath(string name) => SourceDir + "/BoiledOne@" + name + ".fbx";
        private static string SoundPath(string name) => AudioDir + "/" + name + ".wav";
        private static AudioClipLoadType SoundLoadType(string name) =>
            CompressedInMemorySounds.Contains(name) ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;

        private static AnimationClip LoadClip(string name)
        {
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(ClipPath(name)).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
            Check(clips.Length == 1 && clips[0].name == name, "one clip named " + name);
            return clips[0];
        }

        private static T Importer<T>(string path) where T : AssetImporter
        {
            var importer = AssetImporter.GetAtPath(path) as T;
            Check(importer != null, typeof(T).Name + " " + path);
            return importer;
        }

        private static T Require<T>(string path) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Check(asset != null, typeof(T).Name + " " + path);
            return asset;
        }

        private static string HierarchyPath(Transform root, Transform t) => t == root ? root.name : HierarchyPath(root, t.parent) + "/" + t.name;
        private static string F(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        private static string V(Vector3 value) => $"({F(value.x)},{F(value.y)},{F(value.z)})";
        private static void Log(string message) => Debug.Log("[BoiledOneAssetBuilder] " + message);
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FAILED: " + message);
        }
    }
}

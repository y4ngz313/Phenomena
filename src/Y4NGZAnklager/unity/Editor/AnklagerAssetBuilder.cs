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
using Y4NGZAnklager;
using Object = UnityEngine.Object;

namespace Y4NGZ.AnklagerEditor
{
    // Builds y4ngzanklager.bundle for Unity 2022.3.9f1 + HDRP 14 from the converted files of docs/anklager/assets.md;
    // the bundle's record is docs/anklager/bundle.md. The bundle carries no plugin script: the plugin adds networking,
    // AI, navigation, the audio sources and the radar dot when it registers the prefab. This file is excluded from the
    // plugin build (unity\**). asset-pipeline/anklager/Build-AnklagerBundle.ps1 copies it, AnklagerSheets.cs and the
    // plugin's own AnklagerBundleNames.cs and Logic/AnklagerAssetNames.cs into Assets/Y4NGZ/Anklager/Editor/ and runs it
    // headless, so every path, object, state and sound name below is the plugin's constant.
    //
    // BuildAll: copy the source files in -> import settings -> materials -> models and clips -> controller -> prefab
    // -> AssetBundles/StandaloneWindows/y4ngzanklager.bundle -> load-back validation of that file. A failed check
    // throws before anything later runs.
    //
    // Batch entries (never -nographics; each exits Unity with 0 on success):
    //   -executeMethod Y4NGZ.AnklagerEditor.AnklagerAssetBuilder.RunBuildAll        last line ANKLAGER_BUILD_DONE ok=true|false
    //   -executeMethod Y4NGZ.AnklagerEditor.AnklagerAssetBuilder.RunValidateBundle -anklagerBundle <path>
    public static class AnklagerAssetBuilder
    {
        // The height constant: the bind pose's height in metres. The import scale and every size derive from it.
        // 3.1 m is Lawson's pick: the star's top stays under a vanilla steel door (leaf top 3.17 m, frame 3.25 m).
        public const float Height = 3.1f;
        // Bind-pose mesh height and lowest vertex at source scale (assets.md, "Numbers for the Unity build").
        private const float SourceHeight = 1.813f;
        private const float SourceLowest = -0.0035f;
        public const float ModelScale = Height / SourceHeight;

        private const string Tag = "[AnklagerAssetBuilder] ";
        private const string SourceDir = @"C:\Lethal Company Modding\Monsters\Assets\Anklager";
        private const string SourceDirEnv = "ANKLAGER_SRC";
        internal const string Root = "Assets/Y4NGZ/Anklager";
        private const string SourceRoot = Root + "/Source";
        private const string SourceTextureDir = SourceRoot + "/Textures";
        private const string RigPath = SourceRoot + "/Anklager_Rig.fbx";
        private const string ControllerPath = Root + "/Controllers/Anklager.controller";
        // Made from anklager_head.png's alpha: the glow mask.
        private const string GlowMaskName = "anklager_head_glow";
        private const string BundleDirectory = "AssetBundles/StandaloneWindows";
        internal const string ModelName = "Anklager_Rig";
        internal const string MeshName = "AnklagerMesh";
        // The scan node's header: the creature's shown name.
        private const string ScanHeader = "Anklager";

        private const int EnemiesLayer = 19;
        private const int ScanNodeLayer = 22;
        private const float Fps = 30f;
        private const float FacingToleranceDegrees = 10f;
        // Bind-pose height, lowest vertex and socket positions against S1's numbers times ModelScale.
        private const float MeasureToleranceMetres = 0.01f;
        private const float SocketToleranceMetres = 0.002f;
        // head_glow travel in the blast clips against S1's, after keyframe reduction.
        private const float TravelToleranceMetres = 0.01f;
        // Corner normals this close count as one vertex when the mesh is compared with S1's vertex count.
        private const float NormalWeldDegrees = 1f;
        private const float RotationErrorDegrees = 0.1f;
        private const float PositionErrorPercent = 0.1f;
        private const float VorbisQuality = 0.7f;
        // Sounds this long or longer stay compressed in memory; shorter ones decompress on load.
        private const float CompressedInMemorySeconds = 5f;
        private const int CreatureMapMax = 1024;

        // Values of HDRP's internal SurfaceType and BlendMode enums, as the materials store them.
        private const float OpaqueSurface = 0f;
        private const float TransparentSurface = 1f;
        private const float AdditiveBlend = 1f;

        // S1's mesh: LoD 0, one body part (assets.md, "Model and rig").
        private const int SourceVertices = 24972;
        private const int SourceTriangles = 34502;
        private static readonly string[] Bones =
        {
            "ValveBiped.Bip01_Pelvis", "ValveBiped.Bip01_Spine", "ValveBiped.Bip01_Spine1", "ValveBiped.Bip01_Spine2",
            "ValveBiped.Bip01_Spine4", "ValveBiped.Bip01_Neck1", "ValveBiped.Bip01_Head1",
            "ValveBiped.Bip01_L_Clavicle", "ValveBiped.Bip01_L_UpperArm", "ValveBiped.Bip01_L_Forearm", "ValveBiped.Bip01_L_Hand",
            "ValveBiped.Bip01_R_Clavicle", "ValveBiped.Bip01_R_UpperArm", "ValveBiped.Bip01_R_Forearm", "ValveBiped.Bip01_R_Hand",
            AnklagerBundleNames.HeadBone, AnklagerBundleNames.EyeBone,
            "Robe_Front_1", "Robe_Front_2", "Robe_Back_1", "Robe_Back_2", "Robe_L_1", "Robe_L_2", "Robe_R_1", "Robe_R_2",
        };

        // (FBX slot, material, base map, normal map or null, smoothness, S1 triangles). Smoothness is the GGX match of the
        // VMT's $phongexponent (6, 16, 70): 1 - sqrt(sqrt(2 / (exponent + 2))).
        private static readonly (string Slot, string Material, string Base, string Normal, float Smoothness, int Triangles)[] BodyMaterials =
        {
            ("anklager_robe", "AnklagerRobe", "anklager_robe", "anklager_robe_n", 0.3f, 21568),
            ("anklager_head", AnklagerBundleNames.HeadMaterial, "anklager_head", "anklager_head_n", 0.42f, 10016),
            ("anklager_eye", "AnklagerEye", "anklager_eye", null, 0.6f, 2918),
        };

        // The body normal maps' green channel on import. assets.md reads Source's maps as green pointing down the texture;
        // the look sheet renders both readings against the geometry alone.
        internal const bool FlipBodyNormalGreen = true;

        // (S1's FBX clip, state, frames at 30 fps, loops); assets.md, "Clips".
        private static readonly (string Fbx, AnklagerClip Clip, int Frames, bool Loop)[] Clips =
        {
            ("Idle", AnklagerClip.Idle, 121, true), ("Observe", AnklagerClip.Observe, 151, true), ("Stare", AnklagerClip.Stare, 61, true),
            ("Float", AnklagerClip.Float, 73, true), ("FloatFast", AnklagerClip.FloatFast, 37, true), ("Charge", AnklagerClip.Charge, 76, false),
            ("ChargeHold", AnklagerClip.ChargeHold, 31, true), ("Release", AnklagerClip.Release, 25, false), ("Recover", AnklagerClip.Recover, 73, false),
        };

        // (socket, parent bone, bind position in root space at source scale); assets.md, "Attachments".
        private static readonly (string Name, string Bone, Vector3 Bind)[] Sockets =
        {
            (AnklagerBundleNames.EyesAttachment, AnklagerBundleNames.EyeBone, new Vector3(0f, 1.42200f, 0.13732f)),
            (AnklagerBundleNames.HeadGlowAttachment, AnklagerBundleNames.HeadBone, new Vector3(0f, 1.42500f, 0.14685f)),
        };

        // head_glow in the three blast clips at source scale: largest distance from frame 0, last-frame position;
        // assets.md, "Numbers for the Unity build".
        private static readonly (AnklagerClip Clip, float Travel, Vector3 End)[] HeadGlowTravel =
        {
            (AnklagerClip.Charge, 0.140f, new Vector3(0f, 1.484f, 0.022f)),
            (AnklagerClip.Release, 0.195f, new Vector3(0f, 1.416f, 0.160f)),
            (AnklagerClip.Recover, 0.122f, new Vector3(0f, 1.425f, 0.147f)),
        };

        // The six parameters vanilla EnemyAI writes on every enemy's Animator.
        private static readonly (string Name, AnimatorControllerParameterType Type)[] VanillaParameters =
        {
            ("inSpawningAnimation", AnimatorControllerParameterType.Bool), ("Stunned", AnimatorControllerParameterType.Bool),
            ("stunned", AnimatorControllerParameterType.Bool), ("stun", AnimatorControllerParameterType.Bool),
            ("KillEnemy", AnimatorControllerParameterType.Trigger), ("Dead", AnimatorControllerParameterType.Bool),
        };

        // (effect texture, size, wrap, mipmaps, linear). A linear texture is data the plugin reads: guilt_warp_n is a
        // Default texture with sRGB off and its alpha dropped, not a Normal map, because the guilt warp copies its red and
        // green as stored (AnklagerWarpImage). All three are BC7.
        private static readonly (string Name, int Size, TextureWrapMode Wrap, bool Mipmaps, bool Linear)[] EffectTextures =
        {
            (AnklagerBundleNames.GlowTexture, 256, TextureWrapMode.Clamp, true, false),
            (AnklagerBundleNames.VignetteTexture, 512, TextureWrapMode.Clamp, false, false),
            (AnklagerBundleNames.GuiltWarpNormalTexture, 256, TextureWrapMode.Repeat, true, true),
        };

        // (effect material, transparent ZTest).
        private static readonly (string Name, CompareFunction ZTest)[] EffectMaterials =
        {
            (AnklagerBundleNames.GlowMaterial, CompareFunction.LessEqual),
            (AnklagerBundleNames.GlowNoDepthMaterial, CompareFunction.Always),
        };

        // The head light's offset ahead of head_glow (the Lua's 8 units, scaled) and its colour and range at rest.
        private const float HeadLightAheadMetres = 8f * 0.01905f * ModelScale;
        private static readonly Color HeadLightColor = new Color(1f, 238f / 255f, 212f / 255f, 1f);
        private const float HeadLightRangeMetres = 120f * 0.01905f;

        private static readonly Type[] AllowedComponents =
        {
            typeof(Transform), typeof(Animator), typeof(SkinnedMeshRenderer), typeof(BoxCollider), typeof(Rigidbody),
            typeof(ScanNodeProperties), typeof(EnemyAICollisionDetect), typeof(Light), typeof(HDAdditionalLightData),
        };

        [MenuItem("Y4NGZ Tools/Anklager/Build All")]
        public static void BuildAll()
        {
            Log($"BuildAll START Unity {Application.unityVersion} Height={F(Height)} ModelScale={F(ModelScale)}");
            CheckContract();
            CopyInputs();
            ImportTexturesAndAudio();
            BuildMaterials();
            ImportModels();
            BuildController();
            BuildPrefab();
            ValidatePrefab(Require<GameObject>(PrefabPath), "prefab");
            ValidateBundle(BuildBundle());
        }

        public static void RunBuildAll() => RunBatch("BUILD", BuildAll);

        public static void RunValidateBundle() => RunBatch("VALIDATE", () => ValidateBundle(CommandLineValue("-anklagerBundle")));

        internal static void RunBatch(string step, Action action)
        {
            bool ok = false;
            try
            {
                action();
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + step + " failed: " + e);
            }
            finally
            {
                Log($"ANKLAGER_{step}_DONE ok={(ok ? "true" : "false")}");
            }

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        internal static string CommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            Check(index >= 0 && index + 1 < args.Length, name + " <value> on the command line");
            return args[index + 1];
        }

        // The plugin's names must fit this builder: every path under Root, one clip row per state, the 21 sounds.
        private static void CheckContract()
        {
            foreach (string path in new[] { AnklagerBundleNames.RootPrefabPath, AnklagerBundleNames.AudioFolder, AnklagerBundleNames.TextureFolder, AnklagerBundleNames.MaterialFolder })
                Check(path.StartsWith(Root + "/", StringComparison.Ordinal), path + " lies under " + Root);
            AnklagerClip[] states = Enum.GetValues(typeof(AnklagerClip)).Cast<AnklagerClip>().Where(c => c != AnklagerClip.Locomotion).ToArray();
            Check(states.Length == AnklagerAssetNames.ClipCount - 1 && states.OrderBy(c => c).SequenceEqual(Clips.Select(c => c.Clip).OrderBy(c => c)),
                "one clip row per AnklagerClip state");
            Check(SoundNames().Length == AnklagerAssetNames.SoundCount && SoundNames().All(n => n != null), "one sound per AnklagerSound");
            Log($"Contract PASS: {Clips.Length} states [{string.Join(", ", Clips.Select(c => StateName(c.Clip)))}], {SoundNames().Length} sounds, {EffectTextures.Length} effect textures, {EffectMaterials.Length} effect materials");
        }

        // Copies the rig, the nine clip FBXs, the five body maps, the three effect textures and the 21 sounds into the
        // project, then writes the glow mask. A file is written only when its bytes differ.
        public static void CopyInputs()
        {
            string source = Environment.GetEnvironmentVariable(SourceDirEnv);
            if (string.IsNullOrEmpty(source))
                source = SourceDir;
            var files = new List<(string From, string To)> { (Path.Combine(source, "Anklager_Rig.fbx"), RigPath) };
            files.AddRange(Clips.Select(c => (Path.Combine(source, "Anklager@" + c.Fbx + ".fbx"), ClipPath(c.Fbx))));
            files.AddRange(BodyMaps().Select(t => (Path.Combine(source, "Textures", t + ".png"), BodyMapPath(t))));
            files.AddRange(EffectTextures.Select(t => (Path.Combine(source, "Textures", t.Name + ".png"), EffectTexturePath(t.Name))));
            files.AddRange(SoundNames().Select(s => (Path.Combine(source, "Audio", s + ".wav"), SoundPath(s))));

            int written = 0;
            foreach (var (from, to) in files)
            {
                Check(File.Exists(from), "source file " + from);
                written += Write(File.ReadAllBytes(from), to);
            }

            written += Write(GlowMask(File.ReadAllBytes(Path.Combine(source, "Textures", "anklager_head.png"))), BodyMapPath(GlowMaskName));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Log($"CopyInputs PASS: {files.Count} files from {source} and the glow mask; {written} written, the rest already equal");
        }

        private static int Write(byte[] bytes, string assetPath)
        {
            if (File.Exists(assetPath) && File.ReadAllBytes(assetPath).AsSpan().SequenceEqual(bytes))
                return 0;
            Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
            File.WriteAllBytes(assetPath, bytes);
            return 1;
        }

        // A grey PNG of the head map's alpha (0 to 244): the self-illumination mask of the VMT.
        private static byte[] GlowMask(byte[] headPng)
        {
            var head = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            Texture2D mask = null;
            try
            {
                Check(head.LoadImage(headPng), "decode anklager_head.png");
                Color32[] pixels = head.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(pixels[i].a, pixels[i].a, pixels[i].a, 255);
                mask = new Texture2D(head.width, head.height, TextureFormat.RGB24, false, true);
                mask.SetPixels32(pixels);
                mask.Apply();
                return mask.EncodeToPNG();
            }
            finally
            {
                Object.DestroyImmediate(head);
                if (mask != null)
                    Object.DestroyImmediate(mask);
            }
        }

        public static void ImportTexturesAndAudio()
        {
            foreach (var m in BodyMaterials)
            {
                ConfigureTexture(BodyMapPath(m.Base), srgb: true, normal: false, flipGreen: false, alpha: false, TextureWrapMode.Repeat, CreatureMapMax, mipmaps: true, TextureImporterCompression.Compressed);
                if (m.Normal != null)
                    ConfigureTexture(BodyMapPath(m.Normal), srgb: false, normal: true, FlipBodyNormalGreen, alpha: false, TextureWrapMode.Repeat, CreatureMapMax, mipmaps: true, TextureImporterCompression.Compressed);
            }

            ConfigureTexture(BodyMapPath(GlowMaskName), srgb: false, normal: false, flipGreen: false, alpha: false, TextureWrapMode.Repeat, CreatureMapMax, mipmaps: true, TextureImporterCompression.Compressed);
            foreach (var t in EffectTextures)
            {
                ConfigureTexture(EffectTexturePath(t.Name), srgb: !t.Linear, normal: false, flipGreen: false, alpha: !t.Linear, t.Wrap, t.Size, t.Mipmaps,
                    TextureImporterCompression.CompressedHQ);
            }

            foreach (string name in SoundNames())
                ConfigureAudio(name);
            AssetDatabase.SaveAssets();
            Log($"ImportTexturesAndAudio PASS: {BodyMaps().Count()} body maps and the glow mask (max {CreatureMapMax}), {EffectTextures.Length} effect textures, {SoundNames().Length} sounds");
        }

        private static void ConfigureTexture(string path, bool srgb, bool normal, bool flipGreen, bool alpha, TextureWrapMode wrap, int maxSize, bool mipmaps, TextureImporterCompression compression)
        {
            var importer = Importer<TextureImporter>(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.flipGreenChannel = flipGreen;
            importer.sRGBTexture = srgb;
            importer.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = mipmaps;
            importer.streamingMipmaps = false;
            importer.wrapMode = wrap;
            importer.filterMode = FilterMode.Bilinear;
            importer.isReadable = false;
            importer.maxTextureSize = maxSize;
            importer.textureCompression = compression;
            importer.SaveAndReimport();
            Texture2D texture = Require<Texture2D>(path);
            Check(Mathf.Max(texture.width, texture.height) <= maxSize && (texture.mipmapCount > 1) == mipmaps, $"{path} at most {maxSize} px, mipmaps {mipmaps}");
            Log($"Import texture {Path.GetFileName(path)}: {texture.width}x{texture.height} format={texture.format} mips={texture.mipmapCount} sRGB={srgb} normal={normal} flipGreen={importer.flipGreenChannel} alpha={alpha} wrap={wrap}");
        }

        private static void ConfigureAudio(string name)
        {
            string path = SoundPath(name);
            var importer = Importer<AudioImporter>(path);
            float seconds = Require<AudioClip>(path).length;
            AudioClipLoadType loadType = seconds < CompressedInMemorySeconds ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
            importer.forceToMono = false;
            importer.loadInBackground = false;
            importer.ambisonic = false;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = loadType;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = VorbisQuality;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();

            AudioClip clip = Require<AudioClip>(path);
            Check(clip.channels == 1 && clip.frequency == 44100 && clip.loadType == loadType, $"{name} imports mono 44.1 kHz with {loadType}");
            Log($"Import sound {name}: {F(clip.length)} s channels={clip.channels} frequency={clip.frequency} loadType={clip.loadType} Vorbis {F(VorbisQuality)} preload");
        }

        public static void BuildMaterials()
        {
            EnsureFolder(AnklagerBundleNames.MaterialFolder.TrimEnd('/'));
            foreach (var m in BodyMaterials)
            {
                Material material = LoadOrCreateMaterial(m.Material, "HDRP/Lit");
                material.SetColor("_BaseColor", Color.white);
                material.SetTexture("_BaseColorMap", Require<Texture2D>(BodyMapPath(m.Base)));
                material.SetTexture("_NormalMap", m.Normal != null ? Require<Texture2D>(BodyMapPath(m.Normal)) : null);
                material.SetFloat("_NormalScale", 1f);
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Smoothness", m.Smoothness);
                if (m.Material == AnklagerBundleNames.HeadMaterial)
                {
                    // Emission = _EmissiveColor x base colour x glow mask, unscaled by exposure as the VMT's self-illumination;
                    // black at rest. The plugin writes _EmissiveColor.
                    material.SetTexture("_EmissiveColorMap", Require<Texture2D>(BodyMapPath(GlowMaskName)));
                    material.SetColor("_EmissiveColor", Color.black);
                    material.SetFloat("_UseEmissiveIntensity", 0f);
                    material.SetFloat("_AlbedoAffectEmissive", 1f);
                    material.SetFloat("_EmissiveExposureWeight", 0f);
                }

                Finish(material);
            }

            Texture2D glow = Require<Texture2D>(EffectTexturePath(AnklagerBundleNames.GlowTexture));
            foreach (var e in EffectMaterials)
            {
                Material material = LoadOrCreateMaterial(e.Name, "HDRP/Unlit");
                material.SetColor("_UnlitColor", Color.white);
                material.SetTexture("_UnlitColorMap", glow);
                material.SetFloat("_SurfaceType", TransparentSurface);
                material.SetFloat("_BlendMode", AdditiveBlend);
                material.SetFloat("_DoubleSidedEnable", 1f);
                material.SetFloat("_ZTestTransparent", (float)e.ZTest);
                material.SetFloat("_TransparentZWrite", 0f);
                material.SetFloat("_EnableFogOnTransparent", 0f);
                material.SetFloat("_AlphaCutoffEnable", 0f);
                Finish(material);
            }

            AssetDatabase.SaveAssets();
            foreach (string name in BodyMaterials.Select(m => m.Material).Concat(EffectMaterials.Select(e => e.Name)))
            {
                Material material = Require<Material>(MaterialPath(name));
                Check(material.shader.isSupported, name + " shader " + material.shader.name + " is supported");
                Log($"Material {name}: shader={material.shader.name} renderQueue={material.renderQueue} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
            }

            Log("BuildMaterials PASS");
        }

        public static void ImportModels()
        {
            ModelImporter rig = ConfigureModel(RigPath, null, animated: false);
            rig.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            rig.materialLocation = ModelImporterMaterialLocation.InPrefab;
            foreach (var m in BodyMaterials)
                rig.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.Slot), Require<Material>(MaterialPath(m.Material)));
            rig.SaveAndReimport();
            string[] embedded = AssetDatabase.LoadAllAssetsAtPath(RigPath).OfType<Material>().Select(m => m.name).ToArray();
            Check(embedded.Length == 0, $"{RigPath} keeps no unmapped FBX material (found {string.Join(", ", embedded)})");

            Avatar avatar = Require<Avatar>(RigPath);
            Check(avatar.isValid && !avatar.isHuman, "valid Generic avatar from " + RigPath);
            GameObject model = Require<GameObject>(RigPath);
            SkinnedMeshRenderer skin = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            string[] slots = skin.sharedMaterials.Select(m => m == null ? "<null>" : m.name).ToArray();
            Check(slots.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(BodyMaterials.Select(m => m.Material).OrderBy(n => n, StringComparer.Ordinal)),
                $"{MeshName} slots remapped to the body materials (found {string.Join(", ", slots)})");

            foreach (var spec in Clips)
                ImportClip(spec, avatar, model);
            AssetDatabase.SaveAssets();
            Log($"ImportModels PASS: Generic avatar, scale {F(ModelScale)}, slots [{string.Join(", ", slots)}], {Clips.Length} clips");
        }

        private static ModelImporter ConfigureModel(string path, Avatar avatar, bool animated)
        {
            var importer = Importer<ModelImporter>(path);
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
            importer.importVisibility = false;
            importer.preserveHierarchy = true;
            importer.addCollider = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.optimizeGameObjects = false;
            importer.motionNodeName = string.Empty;
            importer.avatarSetup = avatar == null ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
            importer.sourceAvatar = avatar;
            importer.importAnimation = animated;
            importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
            importer.animationRotationError = RotationErrorDegrees;
            importer.animationPositionError = PositionErrorPercent;
            importer.animationScaleError = PositionErrorPercent;
            importer.resampleCurves = true;
            importer.SaveAndReimport();
            return importer;
        }

        private static void ImportClip((string Fbx, AnklagerClip Clip, int Frames, bool Loop) spec, Avatar avatar, GameObject rig)
        {
            string path = ClipPath(spec.Fbx);
            ModelImporter importer = ConfigureModel(path, avatar, animated: true);
            ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
            Check(takes.Length == 1, $"{path} holds one take (found {takes.Length})");
            ModelImporterClipAnimation take = takes[0];
            Check(Mathf.Abs(take.firstFrame) < 0.01f && Mathf.Abs(take.lastFrame - (spec.Frames - 1)) < 0.01f,
                $"{path} take '{take.takeName}' frames {F(take.firstFrame)}..{F(take.lastFrame)} = 0..{spec.Frames - 1}");
            take.name = StateName(spec.Clip);
            take.loopTime = spec.Loop;
            take.loopPose = false;
            take.lockRootRotation = false;
            take.lockRootHeightY = false;
            take.lockRootPositionXZ = false;
            take.keepOriginalOrientation = true;
            take.keepOriginalPositionY = true;
            take.keepOriginalPositionXZ = true;
            take.events = Array.Empty<AnimationEvent>();
            importer.clipAnimations = new[] { take };
            importer.SaveAndReimport();

            AnimationClip clip = LoadClip(spec.Fbx);
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            string[] unbound = bindings.Select(b => b.path).Distinct().Where(p => p.Length > 0 && rig.transform.Find(p) == null).ToArray();
            Check(bindings.Length > 0 && unbound.Length == 0, $"{spec.Fbx} curves bind to the rig (unbound: {string.Join(", ", unbound)})");
            CheckClip(clip, "import");
        }

        private static void CheckClip(AnimationClip clip, string stage)
        {
            var spec = Clips.Single(c => StateName(c.Clip) == clip.name);
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate) + 1;
            string line = $"{stage} clip {clip.name}: frames={frames} (S1 {spec.Frames}) length={F(clip.length)} s (S1 {F((spec.Frames - 1) / Fps)}) frameRate={F(clip.frameRate)} loop={clip.isLooping} (S1 {spec.Loop}) events={clip.events.Length} averageSpeed={V(clip.averageSpeed)}";
            Check(frames == spec.Frames && Mathf.Abs(clip.length - (spec.Frames - 1) / Fps) < 0.001f && Mathf.Approximately(clip.frameRate, Fps)
                && clip.isLooping == spec.Loop && clip.events.Length == 0 && clip.averageSpeed.magnitude < 0.001f, line);
            Log(line);
        }

        // One layer, one state per clip named as the clip, default idle, the six vanilla parameters, no transitions.
        public static void BuildController()
        {
            EnsureFolder(Path.GetDirectoryName(ControllerPath).Replace('\\', '/'));
            // Reuse the controller asset in place so its GUID, and every reference to it, survives a rebuild.
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }
            else
            {
                controller.layers = Array.Empty<AnimatorControllerLayer>();
                foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                {
                    if (sub != controller)
                        Object.DestroyImmediate(sub, true);
                }

                controller.AddLayer("Base Layer");
            }

            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            foreach (var (name, type) in VanillaParameters)
                controller.AddParameter(name, type);
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            for (int i = 0; i < Clips.Length; i++)
            {
                AnimatorState state = machine.AddState(StateName(Clips[i].Clip), new Vector3(300f, i * 70f, 0f));
                state.motion = LoadClip(Clips[i].Fbx);
                state.writeDefaultValues = true;
            }

            machine.defaultState = machine.states.Single(s => s.state.name == StateName(AnklagerClip.Idle)).state;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            AnimatorControllerLayer[] layers = controller.layers;
            Check(layers.Length == 1 && layers[0].stateMachine.states.Length == Clips.Length && layers[0].stateMachine.stateMachines.Length == 0
                && layers[0].stateMachine.anyStateTransitions.Length == 0 && layers[0].stateMachine.entryTransitions.Length == 0
                && layers[0].stateMachine.states.All(s => s.state.transitions.Length == 0), $"one layer, {Clips.Length} states, no transitions");
            Log($"BuildController PASS: states [{string.Join(", ", machine.states.Select(s => s.state.name + "=" + s.state.motion.name))}], default {machine.defaultState.name}, parameters [{string.Join(", ", controller.parameters.Select(p => p.name + ":" + p.type))}]");
        }

        public static void BuildPrefab()
        {
            EnsureFolder(Path.GetDirectoryName(PrefabPath).Replace('\\', '/'));
            Check(Layer("Enemies") == EnemiesLayer && Layer("ScanNode") == ScanNodeLayer, "layers Enemies=19 and ScanNode=22");
            Check(UnityEditorInternal.InternalEditorUtility.tags.Contains("Enemy") && UnityEditorInternal.InternalEditorUtility.tags.Contains("DoNotSet"), "tags Enemy and DoNotSet");
            Bounds body = IdleBounds();
            var root = new GameObject(PrefabName) { layer = EnemiesLayer, tag = "Enemy" };
            try
            {
                var visual = new GameObject(AnklagerBundleNames.VisualRoot) { layer = EnemiesLayer };
                visual.transform.SetParent(root.transform, false);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(RigPath));
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                model.transform.SetParent(visual.transform, false);
                model.name = ModelName;
                Animator animator = model.GetComponent<Animator>();
                Check(animator != null, "Animator on the rig model");
                animator.runtimeAnimatorController = Require<AnimatorController>(ControllerPath);
                animator.avatar = Require<Avatar>(RigPath);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.updateMode = AnimatorUpdateMode.Normal;
                SkinnedMeshRenderer skin = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                Check(skin.name == MeshName, "SkinnedMeshRenderer " + MeshName);
                skin.updateWhenOffscreen = true;
                skin.shadowCastingMode = ShadowCastingMode.On;
                skin.receiveShadows = true;

                Transform headGlow = Bone(model.transform, AnklagerBundleNames.HeadGlowAttachment);
                var lightObject = new GameObject(AnklagerBundleNames.HeadLight);
                lightObject.transform.SetParent(headGlow, false);
                lightObject.transform.position = headGlow.position + root.transform.forward * HeadLightAheadMetres;
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = HeadLightColor;
                light.range = HeadLightRangeMetres;
                light.shadows = LightShadows.None;
                lightObject.AddComponent<HDAdditionalLightData>();
                light.enabled = false;
                foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = EnemiesLayer;

                var scan = new GameObject(AnklagerBundleNames.ScanNode) { layer = ScanNodeLayer, tag = "DoNotSet" };
                scan.transform.SetParent(root.transform, false);
                scan.transform.localPosition = body.center;
                scan.AddComponent<BoxCollider>().isTrigger = true;
                var properties = scan.AddComponent<ScanNodeProperties>();
                properties.headerText = ScanHeader;
                properties.subText = string.Empty;
                properties.nodeType = 1;
                properties.minRange = 1;
                properties.maxRange = 20;
                properties.requiresLineOfSight = true;
                properties.creatureScanID = -1;

                var collision = new GameObject(AnklagerBundleNames.Collision) { layer = EnemiesLayer, tag = "Enemy" };
                collision.transform.SetParent(root.transform, false);
                var box = collision.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = body.center;
                box.size = body.size;
                var rigidbody = collision.AddComponent<Rigidbody>();
                rigidbody.isKinematic = true;
                rigidbody.useGravity = false;
                var detect = collision.AddComponent<EnemyAICollisionDetect>();
                detect.mainScript = null;
                detect.canCollideWithEnemies = false;
                detect.onlyCollideWhenGrounded = false;
                detect.alwaysAllowHitting = false;

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool success);
                Check(success && saved != null, "save " + PrefabPath);
                Log($"BuildPrefab PASS: {PrefabPath}; ScanNode at {V(scan.transform.localPosition)}; Collision box center={V(box.center)} size={V(box.size)} (Idle frame 0 mesh bounds); HeadLight {F(HeadLightAheadMetres)} m ahead of head_glow");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            AssetDatabase.SaveAssets();
        }

        // Root-space bounds of the skinned mesh in Idle frame 0, on a probe instance of the model at the origin.
        private static Bounds IdleBounds()
        {
            var probe = Object.Instantiate(Require<GameObject>(RigPath));
            var baked = new Mesh();
            try
            {
                LoadClip("Idle").SampleAnimation(probe, 0f);
                BakedPose pose = Bake(probe.GetComponentInChildren<SkinnedMeshRenderer>(true), probe.transform, baked);
                return new Bounds((pose.Min + pose.Max) * 0.5f, pose.Max - pose.Min);
            }
            finally
            {
                Object.DestroyImmediate(probe);
                Object.DestroyImmediate(baked);
            }
        }

        public static string BuildBundle()
        {
            Directory.CreateDirectory(BundleDirectory);
            var build = new AssetBundleBuild { assetBundleName = AnklagerBundleNames.BundleFileName, assetNames = BundleAssets().Select(a => a.Path).ToArray() };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(BundleDirectory, new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);
            Check(manifest != null, "BuildPipeline.BuildAssetBundles returned a manifest");
            Check(manifest.GetAllDependencies(AnklagerBundleNames.BundleFileName).Length == 0, AnklagerBundleNames.BundleFileName + " depends on no other bundle");
            string path = Path.GetFullPath(Path.Combine(BundleDirectory, AnklagerBundleNames.BundleFileName));
            Check(File.Exists(path), "bundle written to " + path);
            Log($"BuildBundle PASS {path} bytes={new FileInfo(path).Length} assets={build.assetNames.Length}");
            return path;
        }

        // Loads the bundle file and checks everything docs/anklager/code-layout.md section 10 names, the prefab rules,
        // the materials, the clips and the measurements against S1's numbers.
        public static void ValidateBundle(string path)
        {
            string full = Path.GetFullPath(path);
            AssetBundle bundle = AssetBundle.LoadFromFile(full);
            Check(bundle != null, "AssetBundle.LoadFromFile " + full);
            GameObject instance = null;
            try
            {
                string[] names = bundle.GetAllAssetNames().OrderBy(n => n, StringComparer.Ordinal).ToArray();
                (string Path, Type Type)[] expected = BundleAssets().ToArray();
                Check(names.SequenceEqual(expected.Select(a => a.Path.ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal)),
                    $"bundle lists exactly the {expected.Length} contract assets (found {names.Length}: {string.Join(", ", names)})");
                foreach (var (assetPath, type) in expected)
                {
                    Object asset = bundle.LoadAsset(assetPath);
                    Check(asset != null && type.IsInstanceOfType(asset), $"{assetPath} loads as {type.Name}");
                    Log($"Bundle asset {assetPath}: {asset.GetType().Name} '{asset.name}'");
                }

                foreach (string name in SoundNames())
                {
                    AudioClip clip = Load<AudioClip>(bundle, SoundPath(name));
                    AudioClipLoadType loadType = clip.length < CompressedInMemorySeconds ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
                    Check(clip.name == name && clip.channels == 1 && clip.frequency == 44100 && clip.loadType == loadType && clip.length > 0.5f, $"bundle sound {name} mono 44.1 kHz {loadType}");
                    Log($"Bundle sound {name}: {F(clip.length)} s channels={clip.channels} frequency={clip.frequency} loadType={clip.loadType}");
                }

                Texture2D glow = Load<Texture2D>(bundle, EffectTexturePath(AnklagerBundleNames.GlowTexture));
                foreach (var t in EffectTextures)
                {
                    Texture2D texture = Load<Texture2D>(bundle, EffectTexturePath(t.Name));
                    Check(texture.width == t.Size && texture.height == t.Size && texture.wrapMode == t.Wrap && (texture.mipmapCount > 1) == t.Mipmaps
                        && texture.format == TextureFormat.BC7 && GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat) == !t.Linear,
                        $"bundle texture {t.Name} {t.Size} px, wrap {t.Wrap}, mipmaps {t.Mipmaps}, BC7, sRGB {!t.Linear}");
                    Log($"Bundle texture {t.Name}: {texture.width}x{texture.height} format={texture.format} graphicsFormat={texture.graphicsFormat} mips={texture.mipmapCount} wrap={texture.wrapMode}");
                }

                foreach (var e in EffectMaterials)
                {
                    Material material = Load<Material>(bundle, MaterialPath(e.Name));
                    Check(material.shader.name == "HDRP/Unlit" && material.shader.isSupported && material.GetTexture("_UnlitColorMap") == glow
                        && material.GetFloat("_SurfaceType") == TransparentSurface && material.GetFloat("_BlendMode") == AdditiveBlend
                        && material.GetFloat("_ZTestTransparent") == (float)e.ZTest && material.GetFloat("_ZTestDepthEqualForOpaque") == (float)e.ZTest
                        && material.GetFloat("_DoubleSidedEnable") == 1f && material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"),
                        $"bundle material {e.Name}: HDRP/Unlit, glow, transparent additive, ZTest {e.ZTest}, two-sided");
                    Log($"Bundle material {e.Name}: shader={material.shader.name} map={material.GetTexture("_UnlitColorMap").name} blend=Additive zTest={e.ZTest} cull={material.GetFloat("_CullModeForward")} renderQueue={material.renderQueue} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
                }

                GameObject prefab = Load<GameObject>(bundle, PrefabPath);
                ValidatePrefab(prefab, "bundle");
                instance = Object.Instantiate(prefab);
                Measure(instance);
                Log($"VALIDATION PASS {full} bytes={new FileInfo(full).Length}");
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                bundle.Unload(true);
            }
        }

        // The structure, components and settings of the prefab, in the project ("prefab") or loaded from the bundle.
        private static void ValidatePrefab(GameObject prefab, string stage)
        {
            string where = stage + " " + PrefabName;
            Transform root = prefab.transform;
            CheckPluginAccepts(prefab, where);
            Check(prefab.name == PrefabName && prefab.CompareTag("Enemy") && prefab.layer == EnemiesLayer && root.GetComponents<Component>().Length == 1,
                where + " root: Transform only, tag Enemy, layer Enemies (19)");
            Check(root.childCount == 3 && new[] { AnklagerBundleNames.VisualRoot, AnklagerBundleNames.ScanNode, AnklagerBundleNames.Collision }.All(n => root.Find(n) != null),
                where + " children VisualRoot, ScanNode, Collision");

            Component[] components = prefab.GetComponentsInChildren<Component>(true);
            string[] bad = components.Where(c => c == null || !AllowedComponents.Contains(c.GetType())).Select(c => c == null ? "<missing script>" : c.GetType().Name + " on " + c.name).ToArray();
            Check(bad.Length == 0, $"{where} components limited to {string.Join(", ", AllowedComponents.Select(t => t.Name))} (found {string.Join(", ", bad)})");
            Check(prefab.GetComponentsInChildren<Transform>(true).All(t => t.name.IndexOf("MapDot", StringComparison.OrdinalIgnoreCase) < 0), where + " has no MapDot");
            Check(prefab.GetComponentsInChildren<Collider>(true).All(c => c.isTrigger), where + " colliders are all triggers");
            Log($"{where} components: {string.Join(", ", components.GroupBy(c => c.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + " x" + g.Count()))}");

            Transform visual = root.Find(AnklagerBundleNames.VisualRoot);
            Check(visual.localPosition == Vector3.zero && visual.localRotation == Quaternion.identity && visual.localScale == Vector3.one && visual.childCount == 1
                && visual.GetComponents<Component>().Length == 1 && visual.GetComponentsInChildren<Transform>(true).All(t => t.gameObject.layer == EnemiesLayer),
                where + " VisualRoot: identity, one model, every object on Enemies");
            Transform model = visual.GetChild(0);
            Animator animator = model.GetComponent<Animator>();
            Check(model.name == ModelName && visual.GetComponentsInChildren<Animator>(true).Length == 1 && animator.runtimeAnimatorController != null
                && animator.runtimeAnimatorController.name == "Anklager" && animator.avatar != null && animator.avatar.isValid && !animator.avatar.isHuman
                && !animator.applyRootMotion && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate,
                where + " one Animator on " + ModelName + " (Anklager controller, Generic avatar, no root motion, AlwaysAnimate)");

            SkinnedMeshRenderer skin = visual.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            Check(skin.name == MeshName && skin.sharedMesh != null && skin.updateWhenOffscreen, where + " " + MeshName + " updates off screen");
            Check(skin.sharedMaterials.Select(m => m == null ? "<null>" : m.name).OrderBy(n => n, StringComparer.Ordinal)
                .SequenceEqual(BodyMaterials.Select(m => m.Material).OrderBy(n => n, StringComparer.Ordinal)), where + " body materials " + string.Join(", ", BodyMaterials.Select(m => m.Material)));
            foreach (Material material in skin.sharedMaterials)
                CheckBodyMaterial(material, where);

            foreach (var (name, bone, _) in Sockets)
            {
                Transform socket = Bone(model, name);
                Check(socket.parent != null && socket.parent.name == bone && socket.GetComponents<Component>().Length == 1, $"{where} {name} is an empty child of {bone}");
            }

            Transform headLight = Bone(model, AnklagerBundleNames.HeadLight);
            Light light = headLight.GetComponent<Light>();
            Check(headLight.parent.name == AnklagerBundleNames.HeadGlowAttachment && headLight.gameObject.activeSelf && light != null && !light.enabled
                && light.type == LightType.Point && light.shadows == LightShadows.None && headLight.GetComponent<HDAdditionalLightData>() != null,
                where + " HeadLight: disabled point Light without shadows under head_glow, with HDAdditionalLightData");
            Log($"{where} HeadLight: local={V(headLight.localPosition)} color={C(light.color)} range={F(light.range)} intensity={F(light.intensity)} enabled={light.enabled}");

            Transform scan = root.Find(AnklagerBundleNames.ScanNode);
            var properties = scan.GetComponent<ScanNodeProperties>();
            var scanBox = scan.GetComponent<BoxCollider>();
            Check(scan.gameObject.layer == ScanNodeLayer && scan.CompareTag("DoNotSet") && scanBox != null && scanBox.isTrigger && properties.headerText == ScanHeader
                && string.IsNullOrEmpty(properties.subText) && properties.nodeType == 1 && properties.minRange == 1 && properties.maxRange == 20
                && properties.requiresLineOfSight && properties.creatureScanID == -1, where + " ScanNode (layer 22, DoNotSet, trigger box, header Anklager, range 1-20, line of sight)");

            Transform collision = root.Find(AnklagerBundleNames.Collision);
            var box = collision.GetComponent<BoxCollider>();
            var body = collision.GetComponent<Rigidbody>();
            var detect = collision.GetComponent<EnemyAICollisionDetect>();
            Check(collision.CompareTag("Enemy") && collision.gameObject.layer == EnemiesLayer && collision.localPosition == Vector3.zero && collision.GetComponents<Collider>().Length == 1
                && box.isTrigger && body != null && body.isKinematic && !body.useGravity && detect.mainScript == null && !detect.canCollideWithEnemies
                && !detect.onlyCollideWhenGrounded && !detect.alwaysAllowHitting, where + " Collision (Enemy, trigger box, kinematic Rigidbody, EnemyAICollisionDetect unbound)");

            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips.Distinct().OrderBy(c => c.name, StringComparer.Ordinal).ToArray();
            Check(clips.Select(c => c.name).SequenceEqual(Clips.Select(c => StateName(c.Clip)).OrderBy(n => n, StringComparer.Ordinal)), where + " controller clips");
            foreach (AnimationClip clip in clips)
                CheckClip(clip, stage);
            Log($"{where} PASS: ScanNode at {V(scan.localPosition)}; Collision center={V(box.center)} size={V(box.size)}");
        }

        // The checks of Plugin.PreparePrefab, in its order, with its lookups (Transform.Find for the root's children,
        // a depth-first search by name under VisualRoot).
        private static void CheckPluginAccepts(GameObject prefab, string where)
        {
            Transform visualRoot = prefab.transform.Find(AnklagerBundleNames.VisualRoot);
            Animator animator = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            Transform scanNode = prefab.transform.Find(AnklagerBundleNames.ScanNode);
            Transform collision = prefab.transform.Find(AnklagerBundleNames.Collision);
            BoxCollider body = collision != null ? collision.GetComponent<BoxCollider>() : null;
            var rows = new[]
            {
                (AnklagerBundleNames.VisualRoot + " child", visualRoot != null),
                ("Animator under " + AnklagerBundleNames.VisualRoot, animator != null),
                (AnklagerBundleNames.HeadBone + " bone", FindDepthFirst(visualRoot, AnklagerBundleNames.HeadBone) != null),
                (AnklagerBundleNames.EyeBone + " bone", FindDepthFirst(visualRoot, AnklagerBundleNames.EyeBone) != null),
                (AnklagerBundleNames.EyesAttachment + " attachment", FindDepthFirst(visualRoot, AnklagerBundleNames.EyesAttachment) != null),
                (AnklagerBundleNames.HeadGlowAttachment + " attachment", FindDepthFirst(visualRoot, AnklagerBundleNames.HeadGlowAttachment) != null),
                (AnklagerBundleNames.ScanNode + " child with ScanNodeProperties", scanNode != null && scanNode.GetComponent<ScanNodeProperties>() != null),
                (AnklagerBundleNames.Collision + " child with EnemyAICollisionDetect", collision != null && collision.GetComponent<EnemyAICollisionDetect>() != null),
                ("trigger BoxCollider on " + AnklagerBundleNames.Collision, body != null && body.isTrigger),
            };
            foreach (var (part, present) in rows)
            {
                Log($"{where} PreparePrefab {part}: {(present ? "present" : "MISSING")}");
                Check(present, $"{where} has the part Plugin.PreparePrefab requires: {part}");
            }
        }

        private static Transform FindDepthFirst(Transform parent, string name)
        {
            if (parent == null || parent.name == name)
                return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDepthFirst(parent.GetChild(i), name);
                if (found != null)
                    return found;
            }

            return null;
        }

        private static void CheckBodyMaterial(Material material, string where)
        {
            var spec = BodyMaterials.Single(m => m.Material == material.name);
            Texture baseMap = material.GetTexture("_BaseColorMap");
            Texture normalMap = material.GetTexture("_NormalMap");
            bool head = spec.Material == AnklagerBundleNames.HeadMaterial;
            Texture emissive = material.GetTexture("_EmissiveColorMap");
            Check(material.shader.name == "HDRP/Lit" && material.shader.isSupported && baseMap != null && baseMap.name == spec.Base
                && Mathf.Max(baseMap.width, baseMap.height) <= CreatureMapMax && (normalMap != null) == (spec.Normal != null)
                && (normalMap == null || normalMap.name == spec.Normal && Mathf.Max(normalMap.width, normalMap.height) <= CreatureMapMax)
                && material.IsKeywordEnabled("_NORMALMAP") == (spec.Normal != null) && Mathf.Approximately(material.GetFloat("_Smoothness"), spec.Smoothness)
                && material.GetFloat("_Metallic") == 0f && material.GetFloat("_SurfaceType") == OpaqueSurface && material.IsKeywordEnabled("_EMISSIVE_COLOR_MAP") == head,
                $"{where} material {material.name}: HDRP/Lit opaque, base {spec.Base}, normal {spec.Normal ?? "none"}, smoothness {F(spec.Smoothness)}, maps at most {CreatureMapMax} px");
            if (head)
            {
                Check(emissive != null && emissive.name == GlowMaskName && material.GetColor("_EmissiveColor") == Color.black
                    && material.GetFloat("_AlbedoAffectEmissive") == 1f && material.GetFloat("_EmissiveExposureWeight") == 0f && material.GetFloat("_UseEmissiveIntensity") == 0f,
                    $"{where} {material.name} emission: glow mask x base colour, _EmissiveColor black at rest, exposure weight 0");
            }

            Log($"{where} material {material.name}: base={baseMap.name} {baseMap.width}x{baseMap.height} normal={(normalMap != null ? normalMap.name + " " + normalMap.width + "x" + normalMap.height : "none")} smoothness={F(material.GetFloat("_Smoothness"))}"
                + (head ? $" emissiveMap={emissive.name} {emissive.width}x{emissive.height} _EmissiveColor={C(material.GetColor("_EmissiveColor"))} albedoAffectsEmissive={F(material.GetFloat("_AlbedoAffectEmissive"))} exposureWeight={F(material.GetFloat("_EmissiveExposureWeight"))}" : "")
                + $" keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
        }

        // Measurements on an instance of the bundle's prefab: mesh and rig counts, the bind pose's height, floor, sockets
        // and facing, the Animator's states and parameters, each clip's height range and head_glow's travel in the blast clips.
        private static void Measure(GameObject instance)
        {
            Transform root = instance.transform;
            Animator animator = instance.GetComponentInChildren<Animator>(true);
            SkinnedMeshRenderer skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            Mesh mesh = skin.sharedMesh;
            var baked = new Mesh();
            try
            {
                int triangles = Enumerable.Range(0, mesh.subMeshCount).Sum(i => (int)mesh.GetIndexCount(i) / 3);
                string[] perSlot = Enumerable.Range(0, mesh.subMeshCount).Select(i => skin.sharedMaterials[i].name + "=" + mesh.GetIndexCount(i) / 3).ToArray();
                string[] skinBones = skin.bones.Select(b => b.name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

                // The bind pose is the rig's default pose (assets.md): the instance before any clip is sampled.
                BakedPose bind = Bake(skin, root, baked);
                // Unity splits a vertex whose corners differ: in tangent (mirrored UVs) or in normal (the FBX stores a normal per
                // corner, within 0.31 deg of the MDL's, assets.md "Verification"). S1's vertices are the ones left when
                // vertices with the same position and UV and normals within NormalWeldDegrees count once.
                Vector3[] positions = baked.vertices, normals = baked.normals;
                Vector2[] uvs = baked.uv;
                int exact = Enumerable.Range(0, positions.Length).Select(i => (positions[i], normals[i], uvs[i])).Distinct().Count();
                float weld = Mathf.Cos(NormalWeldDegrees * Mathf.Deg2Rad);
                int welded = Enumerable.Range(0, positions.Length).GroupBy(i => (positions[i], uvs[i]))
                    .Sum(group => group.Aggregate(new List<Vector3>(), (kept, i) =>
                    {
                        if (!kept.Any(n => Vector3.Dot(n, normals[i]) >= weld))
                            kept.Add(normals[i]);
                        return kept;
                    }).Count);
                Log($"Measure mesh {mesh.name}: vertices={mesh.vertexCount}; distinct in position, normal and UV={exact} (split for tangents {mesh.vertexCount - exact}); with normals within {F(NormalWeldDegrees)} deg as one={welded} (S1 {SourceVertices}); triangles={triangles} (S1 {SourceTriangles}) [{string.Join(", ", perSlot)}]; skin bones={skinBones.Length} (S1 {Bones.Length})");
                Check(welded == SourceVertices && triangles == SourceTriangles && mesh.subMeshCount == BodyMaterials.Length
                    && BodyMaterials.All(m => mesh.GetIndexCount(Array.FindIndex(skin.sharedMaterials, s => s.name == m.Material)) / 3 == m.Triangles),
                    "vertex, triangle and per-material triangle counts equal S1's");
                Check(skinBones.SequenceEqual(Bones.OrderBy(n => n, StringComparer.Ordinal)), "the renderer's bones are S1's 25 under their own names");

                float height = bind.Max.y - bind.Min.y;
                Log($"Measure bind pose: height={F(height)} m (expected {F(Height)}), lowest vertex y={F(bind.Min.y)} (expected {F(SourceLowest * ModelScale)}), top y={F(bind.Max.y)}, bounds min={V(bind.Min)} max={V(bind.Max)}");
                Check(Mathf.Abs(height - Height) <= MeasureToleranceMetres && Mathf.Abs(bind.Min.y - SourceLowest * ModelScale) <= MeasureToleranceMetres,
                    $"bind pose {F(Height)} m tall with its feet at the origin, within {F(MeasureToleranceMetres)} m");

                foreach (var (name, bone, source) in Sockets)
                {
                    Vector3 position = root.InverseTransformPoint(Bone(root, name).position);
                    Vector3 expected = source * ModelScale;
                    Log($"Measure socket {name}: root={V(position)} expected={V(expected)} (S1 {V(source)} x {F(ModelScale)}) error={F((position - expected).magnitude * 1000f)} mm");
                    Check((position - expected).magnitude <= SocketToleranceMetres, $"{name} at S1's position times the scale within {F(SocketToleranceMetres * 1000f)} mm");
                }

                Transform headBone = Bone(root, AnklagerBundleNames.HeadBone);
                Transform eyeBone = Bone(root, AnklagerBundleNames.EyeBone);
                float facing = Yaw(root.InverseTransformPoint(Bone(root, AnklagerBundleNames.HeadGlowAttachment).position) - root.InverseTransformPoint(headBone.position));
                Log($"Measure facing at bind: Star_Head -> head_glow {F(facing)} deg from +Z; Star_Head axes in root space: {Axes(headBone, root)}; Star_Eye: {Axes(eyeBone, root)}");
                Check(Mathf.Abs(facing) <= FacingToleranceDegrees, $"the creature faces +Z within {F(FacingToleranceDegrees)} deg");

                animator.Rebind();
                animator.Update(0f);
                Check(animator.layerCount == 1 && animator.GetCurrentAnimatorStateInfo(0).IsName(StateName(AnklagerClip.Idle)), "bundle controller: one layer, default state idle");
                // Each state plays its own clip and keeps playing it well past the clip's end, so no exit-time transition
                // leaves it. Build-AnklagerBundle.ps1's offline listing proves these are the only states and that the
                // controller has no transition at all.
                foreach (var spec in Clips)
                {
                    string state = StateName(spec.Clip);
                    Check(animator.HasState(0, Animator.StringToHash("Base Layer." + state)), "bundle controller state " + state);
                    animator.Play(state, 0, 0f);
                    animator.Update(0f);
                    AnimatorClipInfo[] playing = animator.GetCurrentAnimatorClipInfo(0);
                    Check(playing.Length == 1 && playing[0].clip.name == state, $"bundle controller state {state} plays the clip {state}");
                    animator.Update(2f * playing[0].clip.length + 0.1f);
                    Check(animator.GetCurrentAnimatorStateInfo(0).IsName(state) && !animator.IsInTransition(0), $"bundle controller state {state} is still playing after twice its length");
                }

                animator.Rebind();
                animator.Update(0f);
                Check(animator.parameters.Select(p => (p.name, p.type)).OrderBy(p => p.name, StringComparer.Ordinal)
                    .SequenceEqual(VanillaParameters.OrderBy(p => p.Name, StringComparer.Ordinal)), "bundle controller parameters are the six vanilla ones");
                Log($"Measure controller: states [{string.Join(", ", Clips.Select(c => StateName(c.Clip)))}], default idle, parameters [{string.Join(", ", animator.parameters.Select(p => p.name + ":" + p.type))}]");
                animator.enabled = false;

                AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
                Transform headGlow = Bone(root, AnklagerBundleNames.HeadGlowAttachment);
                foreach (var spec in Clips)
                {
                    AnimationClip clip = clips.First(c => c.name == StateName(spec.Clip));
                    float top = float.NegativeInfinity, lowest = float.PositiveInfinity;
                    Vector3 start = Vector3.zero, end = Vector3.zero;
                    float travel = 0f;
                    for (int frame = 0; frame < spec.Frames; frame++)
                    {
                        clip.SampleAnimation(animator.gameObject, Mathf.Min(frame / Fps, clip.length));
                        BakedPose pose = Bake(skin, root, baked);
                        top = Mathf.Max(top, pose.Max.y);
                        lowest = Mathf.Min(lowest, pose.Min.y);
                        end = root.InverseTransformPoint(headGlow.position);
                        if (frame == 0)
                            start = end;
                        travel = Mathf.Max(travel, (end - start).magnitude);
                    }

                    Log($"Measure clip {clip.name} over {spec.Frames} frames: top y={F(top)} lowest y={F(lowest)}; head_glow start={V(start)} end={V(end)} largest travel={F(travel)} m");
                    foreach (var t in HeadGlowTravel.Where(t => t.Clip == spec.Clip))
                    {
                        Check(Mathf.Abs(travel - t.Travel * ModelScale) <= TravelToleranceMetres && (end - t.End * ModelScale).magnitude <= TravelToleranceMetres,
                            $"{clip.name} head_glow travel {F(travel)} m and end {V(end)} match S1's {F(t.Travel)} m and {V(t.End)} times the scale within {F(TravelToleranceMetres)} m");
                    }
                }

                clips.First(c => c.name == StateName(AnklagerClip.Idle)).SampleAnimation(animator.gameObject, 0f);
                BakedPose idle = Bake(skin, root, baked);
                Log($"Measure Idle frame 0: height={F(idle.Max.y - idle.Min.y)} m top y={F(idle.Max.y)} lowest y={F(idle.Min.y)} bounds min={V(idle.Min)} max={V(idle.Max)}");
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        // Which local axis of the bone points along root +Z (forward), +Y (up) and +X (the creature's left is -X).
        private static string Axes(Transform bone, Transform root)
        {
            var axes = new[] { ("+X", bone.right), ("-X", -bone.right), ("+Y", bone.up), ("-Y", -bone.up), ("+Z", bone.forward), ("-Z", -bone.forward) }
                .Select(a => (Name: a.Item1, Dir: root.InverseTransformDirection(a.Item2))).ToArray();
            string Along(Vector3 target) => axes.OrderByDescending(a => Vector3.Dot(a.Dir, target)).First().Name;
            return $"forward={Along(Vector3.forward)} up={Along(Vector3.up)} right={Along(Vector3.right)}";
        }

        internal sealed class BakedPose
        {
            public Vector3 Min;
            public Vector3 Max;
        }

        // BakeMesh with useScale returns vertices in the renderer's space with its scale applied, so the renderer-to-root
        // matrix carries them into prefab-root space.
        internal static BakedPose Bake(SkinnedMeshRenderer skin, Transform root, Mesh baked)
        {
            skin.BakeMesh(baked, true);
            Matrix4x4 toRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            var pose = new BakedPose { Min = Vector3.positiveInfinity, Max = Vector3.negativeInfinity };
            foreach (Vector3 vertex in baked.vertices)
            {
                Vector3 p = toRoot.MultiplyPoint3x4(vertex);
                pose.Min = Vector3.Min(pose.Min, p);
                pose.Max = Vector3.Max(pose.Max, p);
            }

            return pose;
        }

        // The explicit assets of the bundle: code-layout.md section 10.
        internal static IEnumerable<(string Path, Type Type)> BundleAssets()
        {
            yield return (PrefabPath, typeof(GameObject));
            foreach (string name in SoundNames())
                yield return (SoundPath(name), typeof(AudioClip));
            foreach (var t in EffectTextures)
                yield return (EffectTexturePath(t.Name), typeof(Texture2D));
            foreach (var e in EffectMaterials)
                yield return (MaterialPath(e.Name), typeof(Material));
        }

        private static Material LoadOrCreateMaterial(string name, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            Check(shader != null && shader.isSupported, "supported shader " + shaderName);
            string path = MaterialPath(name);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
                return material;
            }

            // An existing material is reset to the shader defaults so a rebuild never keeps stale values.
            var defaults = new Material(shader);
            material.shader = shader;
            material.CopyPropertiesFromMaterial(defaults);
            Object.DestroyImmediate(defaults);
            return material;
        }

        private static void Finish(Material material)
        {
            HDMaterial.ValidateMaterial(material);
            HDShaderUtils.ResetMaterialKeywords(material);
            EditorUtility.SetDirty(material);
        }

        private static string[] SoundNames() =>
            Enum.GetValues(typeof(AnklagerSound)).Cast<AnklagerSound>().Select(AnklagerAssetNames.SoundName).ToArray();

        private static IEnumerable<string> BodyMaps() =>
            BodyMaterials.Select(m => m.Base).Concat(BodyMaterials.Where(m => m.Normal != null).Select(m => m.Normal));

        internal static string StateName(AnklagerClip clip) => AnklagerAssetNames.StateName(clip);

        internal static string PrefabPath => AnklagerBundleNames.RootPrefabPath;

        private static string PrefabName => Path.GetFileNameWithoutExtension(PrefabPath);

        private static string ClipPath(string fbx) => SourceRoot + "/Anklager@" + fbx + ".fbx";

        private static string BodyMapPath(string name) => SourceTextureDir + "/" + name + ".png";

        internal static string BodyNormalPath(string material) => BodyMapPath(BodyMaterials.Single(m => m.Material == material).Normal);

        internal static string EffectTexturePath(string name) => AnklagerBundleNames.TextureFolder + name + AnklagerBundleNames.TextureExtension;

        internal static string MaterialPath(string name) => AnklagerBundleNames.MaterialFolder + name + AnklagerBundleNames.MaterialExtension;

        private static string SoundPath(string name) => AnklagerBundleNames.AudioFolder + name + AnklagerBundleNames.AudioExtension;

        private static AnimationClip LoadClip(string fbx)
        {
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(ClipPath(fbx)).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
            string state = StateName(Clips.Single(c => c.Fbx == fbx).Clip);
            Check(clips.Length == 1 && clips[0].name == state, $"one clip named {state} in {ClipPath(fbx)}");
            return clips[0];
        }

        internal static T Load<T>(AssetBundle bundle, string path) where T : Object
        {
            T asset = bundle.LoadAsset<T>(path);
            Check(asset != null, $"bundle {typeof(T).Name} {path}");
            return asset;
        }

        internal static Transform Bone(Transform under, string name)
        {
            Transform[] matches = under.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
            Check(matches.Length == 1, $"exactly one '{name}' under {under.name} (found {matches.Length})");
            return matches[0];
        }

        private static T Importer<T>(string path) where T : AssetImporter
        {
            var importer = AssetImporter.GetAtPath(path) as T;
            Check(importer != null, typeof(T).Name + " for " + path);
            return importer;
        }

        internal static T Require<T>(string path) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Check(asset != null, $"{typeof(T).Name} at {path}");
            return asset;
        }

        private static int Layer(string name)
        {
            int layer = LayerMask.NameToLayer(name);
            Check(layer >= 0, "layer " + name + " exists");
            return layer;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // Horizontal angle of a root-space direction from +Z, positive toward +X.
        internal static float Yaw(Vector3 direction) => Vector3.SignedAngle(Vector3.forward, new Vector3(direction.x, 0f, direction.z), Vector3.up);

        internal static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(Tag + "FAILED: " + message);
        }

        internal static void Log(string message) => Debug.Log(Tag + message);

        internal static string F(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        internal static string V(Vector3 value) => $"({F(value.x)}, {F(value.y)}, {F(value.z)})";

        private static string C(Color value) => $"({F(value.r)}, {F(value.g)}, {F(value.b)}, {F(value.a)})";
    }
}

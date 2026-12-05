using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace Y4NGZ.LocustEditor
{
    // Builds the Locust visual assets for Unity 2022.3.9f1 + HDRP 14. The bundle carries no plugin script:
    // the plugin adds networking, AI, navigation and audio sources when it registers the prefab. This file is
    // excluded from the plugin build (unity\**); asset-pipeline/locust/Build-LocustBundle.ps1 copies it to
    // Assets/Y4NGZ/Locust/Editor/ and runs it headless.
    //
    // BuildAll: copy the source files in -> import settings -> materials -> controller -> Locust and LocustTV
    // prefabs -> prefab checks and measurements -> AssetBundles/StandaloneWindows/y4ngzlocust.bundle ->
    // load-back validation of that file. A failed check throws before anything later runs.
    //
    // Batch entries (never -nographics; each exits Unity with 0 on success):
    //   -executeMethod Y4NGZ.LocustEditor.LocustAssetBuilder.RunBuildAll        last line LOCUST_BUILD_DONE ok=true|false
    //   -executeMethod Y4NGZ.LocustEditor.LocustAssetBuilder.RunValidateBundle -locustBundle <path>
    public static class LocustAssetBuilder
    {
        // Height constant: every collider size, child offset and the VisualRoot scale derive from it.
        public const float LocustScale = 1.28f;
        // Yaw of both VisualRoots; the measurement step requires the Idle face to point along +Z.
        public const float ModelYaw = 0f;

        private const string Tag = "[LocustAssetBuilder] ";
        private const string SourceDir = @"C:\Lethal Company Modding\Monsters\Assets\Locust";
        private const string SourceDirEnv = "LOCUST_SRC";
        private const string Root = "Assets/Y4NGZ/Locust";
        private const string SourceRoot = Root + "/Source";
        private const string TextureDir = SourceRoot + "/Textures";
        private const string MaterialDir = Root + "/Materials";
        private const string ControllerDir = Root + "/Controllers";
        private const string PrefabDir = Root + "/Prefabs";
        private const string AudioDir = Root + "/Audio";
        private const string RigPath = SourceRoot + "/Locust_Rig.fbx";
        private const string TvModelPath = SourceRoot + "/LocustTV.fbx";
        private const string MaskPath = MaterialDir + "/Locust_Mask.png";
        private const string ControllerPath = ControllerDir + "/Locust.controller";
        private const string MouthMaskPath = ControllerDir + "/LocustMouth.mask";
        private const string PrefabPath = PrefabDir + "/Locust.prefab";
        private const string TvPrefabPath = PrefabDir + "/LocustTV.prefab";
        private const string BundleName = "y4ngzlocust.bundle";
        private const string BundleDirectory = "AssetBundles/StandaloneWindows";

        // Bind pose height of the source model and the collider proportions at LocustScale 1.
        private const float SourceHeight = 2.772f;
        private const float Height = SourceHeight * LocustScale;
        // Lowest bind-pose vertex of the source model: its Black-material tips reach 4 cm below the origin; Body's
        // lowest point is +0.020.
        private const float SourceLowest = -0.0405f;
        private const float Lowest = SourceLowest * LocustScale;
        private const float BodyRadius = 0.4f;
        private const float CollisionWidth = 1.0f;
        private const int EnemiesLayer = 19;
        private const int ScanNodeLayer = 22;
        private const float FacingToleranceDegrees = 10f;
        private const float MeasureToleranceMetres = 0.01f;

        // Authored ImpaleSocket / ImpaleSocket.L local pose under Needle.R and Needle.L (identical bone local axes):
        // 65% down the 1.0668 m blade (0.888 m world from wrist); local +Z points back toward Locust chest/face, +Y world UP on stab/lift.
        private static readonly Vector3 ImpaleSocketLocalPosition = new Vector3(0f, 0.6934f, 0f);
        private static readonly Vector3 ImpaleSocketLocalEuler = new Vector3(90f, 0f, 0f);

        private static readonly (string Name, int Frames, float Fps, bool Loop)[] Clips =
        {
            ("Idle", 601, 60f, true), ("Walk", 321, 60f, true), ("Run", 41, 60f, true), ("CrouchIdle", 745, 60f, true),
            ("CrouchWalk", 111, 60f, true), ("TvExit", 244, 60f, false), ("Jumpscare", 103, 60f, false),
            ("ImpaleThrow", 145, 60f, false), ("ImpaleSlam", 145, 60f, false), ("ImpaleSweep", 133, 60f, false),
            ("CrouchStab", 109, 60f, false),
            ("Speak1", 71, 30f, false), ("Speak2", 71, 30f, false), ("Speak3", 71, 30f, false), ("Speak4", 71, 30f, false),
            ("Speak5", 341, 30f, false), ("Speak6", 201, 30f, false), ("Speak7", 81, 30f, false),
        };
        private static readonly string[] BaseStates =
        {
            "Idle", "Walk", "Run", "CrouchIdle", "CrouchWalk", "TvExit", "Jumpscare",
            "ImpaleThrow", "ImpaleSlam", "ImpaleSweep", "CrouchStab",
        };
        private static readonly string[] SpeakStates = { "Speak1", "Speak2", "Speak3", "Speak4", "Speak5", "Speak6", "Speak7" };
        private static readonly string[] TextureNames = { "black", "blackmap", "body_d", "body_n", "body_r", "locust4", "television", "tube", "tubemap", "tv_cart_d", "tv_cart_m", "tv_cart_n" };
        // GPU-compressed 4-stage animated TV screen flipbook atlases (#648 D22/D23): 256x256 cells, no mipmaps, Clamp + Bilinear.
        private static readonly (string Name, int Width, int Height)[] TvScreenAtlases =
        {
            ("tv_screen_static", 1024, 1024),
            ("tv_screen_empty", 1024, 1024),
            ("tv_screen_wall", 2048, 1024),
            ("tv_screen_break", 2048, 2048),
        };
        private static readonly string[] NormalMaps = { "body_n", "blackmap", "tubemap", "tv_cart_n" };
        private static readonly string[] SoundNames =
        {
            "backintime", "camerachance", "locust_body_step1", "locust_body_step2", "locust_body_step3", "locust_body_step4",
            "locust_emerge", "locust_idleloop", "locust_killsfx", "locust_speech1", "locust_speech2", "locust_speech3",
            "locust_speech4", "locust_speech5", "locust_speech6", "locust_speech7",
        };
        // FBX material name -> builder material.
        private static readonly (string Source, string Material)[] RigMaterials =
            { ("Black", "Locust_Black"), ("Body", "Locust_Body"), ("Tube", "Locust_Tube"), ("Face", "Locust_Face") };
        private static readonly (string Source, string Material)[] TvMaterials =
            { ("Television", "LocustTV_Cabinet"), ("TVStand", "LocustTV_Stand"), ("Screen", "LocustTV_Screen"), ("ScreenOff", "LocustTV_ScreenOff") };
        // The bundle lists these by address so code can load the screen materials by path.
        private static readonly string[] ScreenMaterials = { "LocustTV_Screen", "LocustTV_ScreenOff" };
        private static readonly string[] ReportedBones = { "Head", "camera", "Mouth", "NeckTail", "Root", "Needle.R", "ImpaleSocket", "Needle.L", "ImpaleSocket.L" };
        private static readonly Type[] LocustComponents =
        {
            typeof(Transform), typeof(Animator), typeof(SkinnedMeshRenderer), typeof(MeshFilter), typeof(MeshRenderer),
            typeof(CapsuleCollider), typeof(BoxCollider), typeof(Rigidbody), typeof(ScanNodeProperties), typeof(EnemyAICollisionDetect),
        };
        private static readonly Type[] TvComponents = { typeof(Transform), typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider) };

        [MenuItem("Y4NGZ Tools/Locust/Build All")]
        public static void BuildAll()
        {
            Log($"BuildAll START Unity {Application.unityVersion} LocustScale={F(LocustScale)} ModelYaw={F(ModelYaw)}");
            CopyInputs();
            ImportSettings();
            BuildMaterials();
            BuildController();
            BuildPrefabs();
            ValidatePrefabs();
            ValidateBundle(BuildBundle());
        }

        public static void RunBuildAll()
        {
            bool ok = false;
            try
            {
                BuildAll();
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "BuildAll failed: " + e);
            }
            finally
            {
                Log("LOCUST_BUILD_DONE ok=" + (ok ? "true" : "false"));
            }

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void RunValidateBundle()
        {
            bool ok = false;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-locustBundle");
                Check(index >= 0 && index + 1 < args.Length, "-locustBundle <path> on the command line");
                ValidateBundle(args[index + 1]);
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "ValidateBundle failed: " + e);
            }
            finally
            {
                Log("LOCUST_VALIDATE_DONE ok=" + (ok ? "true" : "false"));
            }

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        // Copies the rig, the 14 clip FBXs (not the five Look* poses), the TV, the textures and the sounds into the
        // project. A file is copied when the project copy is missing or older; a project copy without a source stays.
        public static void CopyInputs()
        {
            string source = Environment.GetEnvironmentVariable(SourceDirEnv);
            if (string.IsNullOrEmpty(source))
                source = SourceDir;
            var files = new List<(string From, string To)>
            {
                (Path.Combine(source, "Locust_Rig.fbx"), RigPath),
                (Path.Combine(source, "LocustTV.fbx"), TvModelPath),
            };
            files.AddRange(Clips.Select(c => (Path.Combine(source, "Locust@" + c.Name + ".fbx"), ClipPath(c.Name))));
            files.AddRange(TextureNames.Select(t => (Path.Combine(source, "Textures", t + ".png"), TexturePath(t))));
            files.AddRange(TvScreenAtlases.Select(a => (Path.Combine(source, "Textures", a.Name + ".png"), TexturePath(a.Name))));
            files.AddRange(SoundNames.Select(s => (Path.Combine(source, "Audio", s + ".wav"), SoundPath(s))));

            string project = Directory.GetParent(Application.dataPath).FullName;
            int copied = 0;
            var missing = new List<string>();
            foreach (var (from, to) in files)
            {
                string destination = Path.Combine(project, to.Replace('/', Path.DirectorySeparatorChar));
                bool sourceExists = File.Exists(from);
                if (!sourceExists && !File.Exists(destination))
                {
                    missing.Add(from);
                    continue;
                }

                if (!sourceExists || (File.Exists(destination) && File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(from)))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(from, destination, true);
                copied++;
            }

            Check(missing.Count == 0, "source files present: missing " + string.Join(", ", missing));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Log($"CopyInputs PASS: {files.Count} files from {source} ({copied} copied, the rest current)");
        }

        public static void ImportSettings()
        {
            foreach (string name in TextureNames)
                ConfigureTexture(TexturePath(name), srgb: name != "body_r" && name != "tv_cart_m" && !NormalMaps.Contains(name), normal: NormalMaps.Contains(name));
            foreach (var atlas in TvScreenAtlases)
            {
                string atlasPath = TexturePath(atlas.Name);
                ConfigureTvScreenAtlas(atlasPath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(atlasPath);
                Texture2D loaded = Require<Texture2D>(atlasPath);
                Check(importer.sRGBTexture && !importer.mipmapEnabled && importer.filterMode == FilterMode.Bilinear
                    && importer.wrapMode == TextureWrapMode.Clamp && importer.textureCompression == TextureImporterCompression.CompressedHQ
                    && loaded.width == atlas.Width && loaded.height == atlas.Height && loaded.mipmapCount == 1,
                    $"TV atlas {atlas.Name} imports {atlas.Width}x{atlas.Height} sRGB, no mips, Bilinear, Clamp, CompressedHQ (actual {loaded.width}x{loaded.height} mips={loaded.mipmapCount} fmt={loaded.format})");
                Log($"Import TV atlas {atlas.Name}: {loaded.width}x{loaded.height} fmt={loaded.format} mips={loaded.mipmapCount} filter={loaded.filterMode} wrap={loaded.wrapMode}");
            }
            foreach (string name in NormalMaps)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath(name));
                Check(importer.textureType == TextureImporterType.NormalMap && importer.flipGreenChannel, name + " imports as a normal map with flipGreenChannel");
                Log($"Import normal map {name}: textureType={importer.textureType} flipGreenChannel={importer.flipGreenChannel}");
            }

            ConfigureModel(RigPath, ModelImporterAnimationType.Generic, null, animated: false, importMaterials: true);
            Avatar avatar = Require<Avatar>(RigPath);
            Check(avatar.isValid && !avatar.isHuman, "valid Generic avatar from " + RigPath);
            GameObject rig = Require<GameObject>(RigPath);
            foreach (var spec in Clips)
                ImportClip(spec, avatar, rig);
            ConfigureModel(TvModelPath, ModelImporterAnimationType.None, null, animated: false, importMaterials: true);
            foreach (string name in SoundNames)
                ConfigureAudio(name);
            AssetDatabase.SaveAssets();
            Log($"ImportSettings PASS: {TextureNames.Length} textures, {TvScreenAtlases.Length} tv atlases, rig, {Clips.Length} clips, TV, {SoundNames.Length} sounds");
        }

        public static void BuildMaterials()
        {
            EnsureFolder(MaterialDir);
            BuildMask();
            Texture2D mask = Require<Texture2D>(MaskPath);
            foreach (var (name, baseMap, normalMap) in new[]
            {
                ("Locust_Body", "body_d", "body_n"), ("Locust_Face", "body_d", "body_n"),
                ("Locust_Black", "black", "blackmap"), ("Locust_Tube", "tube", "tubemap"),
            })
            {
                Material material = Lit(name, SourceTexture(baseMap), Color.white, SourceTexture(normalMap));
                material.SetTexture("_MaskMap", mask);
                material.SetFloat("_MetallicRemapMin", 0f);
                material.SetFloat("_MetallicRemapMax", 0f);
                material.SetFloat("_SmoothnessRemapMin", 0f);
                material.SetFloat("_SmoothnessRemapMax", 1f);
                material.SetFloat("_AORemapMin", 0f);
                material.SetFloat("_AORemapMax", 1f);
                Finish(material);
            }

            Material cabinet = Lit("LocustTV_Cabinet", SourceTexture("television"), new Color(0.35f, 0.35f, 0.35f, 1f), SourceTexture("blackmap"));
            cabinet.SetFloat("_Smoothness", 0.5f);
            Finish(cabinet);
            Material stand = Lit("LocustTV_Stand", SourceTexture("tv_cart_d"), Color.white, SourceTexture("tv_cart_n"));
            stand.SetTexture("_MaskMap", SourceTexture("tv_cart_m"));
            stand.SetFloat("_MetallicRemapMin", 0f);
            stand.SetFloat("_MetallicRemapMax", 1f);
            stand.SetFloat("_SmoothnessRemapMin", 0f);
            stand.SetFloat("_SmoothnessRemapMax", 1f);
            stand.SetFloat("_AORemapMin", 0f);
            stand.SetFloat("_AORemapMax", 1f);
            Finish(stand);
            Material screenOff = Lit("LocustTV_ScreenOff", null, Color.black, null);
            screenOff.SetFloat("_Smoothness", 0.85f);
            Finish(screenOff);
            Unlit("LocustTV_Screen", SourceTexture("locust4"), Color.white);
            Unlit("Locust_MapDot", null, new Color(0.9f, 0.1f, 0.1f, 1f));
            AssetDatabase.SaveAssets();

            foreach (string name in RigMaterials.Select(m => m.Material).Concat(TvMaterials.Select(m => m.Material)).Append("Locust_MapDot"))
            {
                Material material = Require<Material>(MaterialPath(name));
                Check(material.shader.isSupported, name + " shader " + material.shader.name + " is supported");
                Log($"Material {name}: shader={material.shader.name} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
            }

            RemapMaterials(RigPath, RigMaterials);
            RemapMaterials(TvModelPath, TvMaterials);
            Log("BuildMaterials PASS");
        }

        public static void BuildController()
        {
            EnsureFolder(ControllerDir);
            GameObject rig = Require<GameObject>(RigPath);
            string mouthPath = AnimationUtility.CalculateTransformPath(Bone(rig.transform, "Mouth"), rig.transform);
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MouthMaskPath);
            if (mask == null)
            {
                mask = new AvatarMask();
                AssetDatabase.CreateAsset(mask, MouthMaskPath);
            }

            for (int part = 0; part < (int)AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)part, false);
            Transform[] transforms = rig.GetComponentsInChildren<Transform>(true);
            mask.transformCount = transforms.Length;
            for (int i = 0; i < transforms.Length; i++)
            {
                string path = AnimationUtility.CalculateTransformPath(transforms[i], rig.transform);
                mask.SetTransformPath(i, path);
                mask.SetTransformActive(i, path == mouthPath);
            }

            EditorUtility.SetDirty(mask);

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
            controller.AddParameter("Crouched", AnimatorControllerParameterType.Bool);
            controller.AddLayer("Speak");
            AnimatorControllerLayer[] layers = controller.layers;
            layers[1].defaultWeight = 1f;
            layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
            layers[1].avatarMask = mask;
            controller.layers = layers;

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            var states = new Dictionary<string, AnimatorState>();
            for (int i = 0; i < BaseStates.Length; i++)
            {
                AnimatorState state = machine.AddState(BaseStates[i], new Vector3(300f, i * 70f, 0f));
                state.motion = LoadClip(BaseStates[i]);
                states[BaseStates[i]] = state;
            }

            machine.defaultState = states["Idle"];
            CrouchTransition(states["Idle"], states["CrouchIdle"], true);
            CrouchTransition(states["CrouchIdle"], states["Idle"], false);

            AnimatorStateMachine speak = controller.layers[1].stateMachine;
            AnimatorState empty = speak.AddState("Empty", new Vector3(300f, 0f, 0f));
            empty.writeDefaultValues = false;
            speak.defaultState = empty;
            for (int i = 0; i < SpeakStates.Length; i++)
                speak.AddState(SpeakStates[i], new Vector3(300f, (i + 1) * 70f, 0f)).motion = LoadClip(SpeakStates[i]);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            AnimatorControllerLayer[] built = controller.layers;
            Check(built.Length == 2 && built[0].name == "Base Layer" && built[1].name == "Speak"
                && Mathf.Approximately(built[1].defaultWeight, 1f) && built[1].blendingMode == AnimatorLayerBlendingMode.Override
                && built[1].avatarMask == mask, "controller layers Base Layer and Speak (weight 1, Override, LocustMouth mask)");
            Check(controller.parameters.Length == 1 && controller.parameters[0].name == "Crouched"
                && controller.parameters[0].type == AnimatorControllerParameterType.Bool && !controller.parameters[0].defaultBool,
                "the only parameter is Crouched (bool, false)");
            foreach (AnimatorControllerLayer layer in built)
            {
                Check(layer.stateMachine.anyStateTransitions.Length == 0 && layer.stateMachine.entryTransitions.Length == 0
                    && layer.stateMachine.stateMachines.Length == 0, layer.name + " has no Any State, entry or sub-machine transitions");
            }

            Check(built[0].stateMachine.states.Length == BaseStates.Length
                && built[0].stateMachine.states.Sum(s => s.state.transitions.Length) == 2, $"Base Layer: {BaseStates.Length} states, the two crouch transitions only");
            Check(built[1].stateMachine.states.Length == SpeakStates.Length + 1
                && built[1].stateMachine.states.All(s => s.state.transitions.Length == 0), "Speak: Empty and Speak1-7, no transitions");
            Log($"BuildController PASS: mask active path '{mouthPath}' of {transforms.Length} rig transforms");
        }

        public static void BuildPrefabs()
        {
            EnsureFolder(PrefabDir);
            BuildLocustPrefab();
            BuildTvPrefab();
            AssetDatabase.SaveAssets();
            Log("BuildPrefabs PASS");
        }

        public static void ValidatePrefabs()
        {
            ValidateLocust(Require<GameObject>(PrefabPath), "prefab");
            ValidateTv(Require<GameObject>(TvPrefabPath), "prefab");
            var failures = new List<string>();
            MeasureLocust(failures);
            MeasureTv(failures);
            Check(failures.Count == 0, string.Join("; ", failures));
            Log("ValidatePrefabs PASS");
        }

        public static string BuildBundle()
        {
            Directory.CreateDirectory(BundleDirectory);
            var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = BundleAssets() };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(BundleDirectory, new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
            Check(manifest != null, "BuildPipeline.BuildAssetBundles returned a manifest");
            Check(manifest.GetAllDependencies(BundleName).Length == 0, BundleName + " depends on no other bundle");
            string path = Path.GetFullPath(Path.Combine(BundleDirectory, BundleName));
            Check(File.Exists(path), "bundle written to " + path);
            Log($"BuildBundle PASS {path} bytes={new FileInfo(path).Length} assets={build.assetNames.Length}");
            return path;
        }

        // Loads the bundle file and checks what the plugin relies on: the asset list, both prefabs, the screen
        // materials, the sounds and the controller's states, parameter, clips, mask and crouch transitions.
        public static void ValidateBundle(string path)
        {
            string full = Path.GetFullPath(path);
            AssetBundle bundle = AssetBundle.LoadFromFile(full);
            Check(bundle != null, "AssetBundle.LoadFromFile " + full);
            GameObject instance = null;
            try
            {
                string[] names = bundle.GetAllAssetNames().OrderBy(n => n, StringComparer.Ordinal).ToArray();
                foreach (string name in names)
                {
                    Object asset = bundle.LoadAsset(name);
                    Check(asset != null, "bundle asset loads: " + name);
                    Log($"Bundle asset {name}: {asset.GetType().Name} '{asset.name}'");
                }

                string[] expected = BundleAssets().Select(a => a.ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Check(names.SequenceEqual(expected), $"bundle lists exactly the {expected.Length} build roots (found {names.Length})");

                GameObject locust = Load<GameObject>(bundle, PrefabPath);
                ValidateLocust(locust, "bundle");
                ValidateTv(Load<GameObject>(bundle, TvPrefabPath), "bundle");
                foreach (string name in ScreenMaterials)
                {
                    Material material = Load<Material>(bundle, MaterialPath(name));
                    Check(material.shader != null && material.shader.isSupported, $"bundle {name} shader supported");
                    Log($"bundle material {name}: shader={material.shader.name}");
                }

                foreach (var atlas in TvScreenAtlases)
                {
                    Texture2D tex = Load<Texture2D>(bundle, TexturePath(atlas.Name));
                    bool gpuCompressed = tex.format == TextureFormat.BC7 || tex.format == TextureFormat.DXT1 || tex.format == TextureFormat.DXT5;
                    Check(tex.width == atlas.Width && tex.height == atlas.Height && tex.mipmapCount == 1
                        && tex.filterMode == FilterMode.Bilinear && tex.wrapMode == TextureWrapMode.Clamp
                        && !tex.isReadable && gpuCompressed,
                        $"bundle TV atlas {atlas.Name}: {tex.width}x{tex.height} fmt={tex.format} mips={tex.mipmapCount} filter={tex.filterMode} wrap={tex.wrapMode} readable={tex.isReadable}");
                    Log($"bundle TV atlas {atlas.Name}: {tex.width}x{tex.height} fmt={tex.format} mips={tex.mipmapCount} filter={tex.filterMode} wrap={tex.wrapMode}");
                }

                foreach (string name in SoundNames)
                {
                    AudioClip clip = Load<AudioClip>(bundle, SoundPath(name));
                    Check(clip.channels == 1 && clip.length > 0f, $"bundle sound {name} is mono");
                    Log($"bundle sound {name}: {F(clip.length)}s channels={clip.channels} loadType={clip.loadType}");
                }

                Check(bundle.LoadAllAssets<AudioClip>().Length == SoundNames.Length, $"bundle holds {SoundNames.Length} sounds");
                instance = Object.Instantiate(locust);
                ValidateRuntimeController(instance);
                Log($"VALIDATION PASS {full} bytes={new FileInfo(full).Length}");
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                bundle.Unload(true);
            }
        }

        private static void ImportClip((string Name, int Frames, float Fps, bool Loop) spec, Avatar avatar, GameObject rig)
        {
            string path = ClipPath(spec.Name);
            ModelImporter importer = ConfigureModel(path, ModelImporterAnimationType.Generic, avatar, animated: true, importMaterials: false);
            ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
            Check(takes.Length == 1, $"{path} holds one take (found {takes.Length})");
            ModelImporterClipAnimation take = takes[0];
            Check(Mathf.Abs(take.firstFrame) < 0.01f && Mathf.Abs(take.lastFrame - (spec.Frames - 1)) < 0.01f,
                $"{path} take '{take.takeName}' frames {F(take.firstFrame)}..{F(take.lastFrame)} = 0..{spec.Frames - 1}");
            take.name = spec.Name;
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

            AnimationClip clip = LoadClip(spec.Name);
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            string[] unbound = bindings.Select(b => b.path).Distinct().Where(p => p.Length > 0 && rig.transform.Find(p) == null).ToArray();
            Check(bindings.Length > 0 && unbound.Length == 0, $"{spec.Name} curves bind to the rig (unbound: {string.Join(", ", unbound)})");
            CheckClip(clip, "import");
        }

        private static void CheckClip(AnimationClip clip, string stage)
        {
            var spec = Clips.Single(c => c.Name == clip.name);
            float expected = (spec.Frames - 1) / spec.Fps;
            string line = $"{stage} clip {clip.name}: length={F(clip.length)}s (expected {F(expected)}) frameRate={F(clip.frameRate)} loop={clip.isLooping} averageSpeed={V(clip.averageSpeed)} events={clip.events.Length}";
            Check(Mathf.Abs(clip.length - expected) < 0.001f && Mathf.Approximately(clip.frameRate, spec.Fps) && clip.isLooping == spec.Loop
                && clip.averageSpeed.magnitude < 0.001f && clip.events.Length == 0, line);
            Log(line);
        }

        private static ModelImporter ConfigureModel(string path, ModelImporterAnimationType type, Avatar avatar, bool animated, bool importMaterials)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            Check(importer != null, "ModelImporter for " + path);
            importer.globalScale = 1f;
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
            importer.materialImportMode = importMaterials ? ModelImporterMaterialImportMode.ImportViaMaterialDescription : ModelImporterMaterialImportMode.None;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.animationType = type;
            if (type == ModelImporterAnimationType.Generic)
            {
                importer.optimizeGameObjects = false;
                importer.motionNodeName = string.Empty;
                importer.avatarSetup = avatar == null ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = avatar;
            }

            importer.importAnimation = animated;
            importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
            importer.resampleCurves = true;
            importer.SaveAndReimport();
            return importer;
        }

        private static void ConfigureTvScreenAtlas(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Check(importer != null, "TextureImporter for " + path);
            importer.textureType = TextureImporterType.Default;
            importer.flipGreenChannel = false;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.anisoLevel = 1;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static void ConfigureTexture(string path, bool srgb, bool normal)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Check(importer != null, "TextureImporter for " + path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.flipGreenChannel = normal;
            importer.sRGBTexture = srgb;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SaveAndReimport();
        }

        private static void ConfigureAudio(string name)
        {
            string path = SoundPath(name);
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            Check(importer != null, "AudioImporter for " + path);
            float seconds = Require<AudioClip>(path).length;
            AudioClipLoadType loadType = seconds < 5f ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
            importer.forceToMono = true;
            importer.loadInBackground = false;
            importer.ambisonic = false;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = loadType;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();

            AudioClip clip = Require<AudioClip>(path);
            Check(clip.channels == 1 && clip.loadType == loadType, $"{name} imports mono with {loadType}");
            Log($"Import sound {name}: {F(clip.length)}s channels={clip.channels} loadType={clip.loadType} Vorbis 0.7 preload");
        }

        // Locust_Mask: HDRP mask map from body_r (metallic 0, AO 1, no detail mask, smoothness = 1 - roughness).
        private static void BuildMask()
        {
            var roughness = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            Texture2D mask = null;
            try
            {
                Check(roughness.LoadImage(File.ReadAllBytes(TexturePath("body_r"))), "decode body_r.png");
                Color32[] pixels = roughness.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(0, 255, 0, (byte)(255 - pixels[i].r));
                mask = new Texture2D(roughness.width, roughness.height, TextureFormat.RGBA32, false, true);
                mask.SetPixels32(pixels);
                mask.Apply();
                File.WriteAllBytes(MaskPath, mask.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(roughness);
                if (mask != null)
                    Object.DestroyImmediate(mask);
            }

            AssetDatabase.ImportAsset(MaskPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigureTexture(MaskPath, srgb: false, normal: false);
        }

        private static Material Lit(string name, Texture2D baseMap, Color baseColor, Texture2D normalMap)
        {
            Material material = LoadOrCreateMaterial(name, "HDRP/Lit");
            material.SetColor("_BaseColor", baseColor);
            material.SetTexture("_BaseColorMap", baseMap);
            material.SetTexture("_NormalMap", normalMap);
            material.SetFloat("_NormalScale", 1f);
            material.SetFloat("_Metallic", 0f);
            return material;
        }

        private static void Unlit(string name, Texture2D map, Color color)
        {
            Material material = LoadOrCreateMaterial(name, "HDRP/Unlit");
            material.SetColor("_UnlitColor", color);
            material.SetTexture("_UnlitColorMap", map);
            Finish(material);
        }

        // An existing material is reset to the shader defaults so a rebuild never keeps stale values.
        private static Material LoadOrCreateMaterial(string name, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            Check(shader != null, "shader " + shaderName);
            string path = MaterialPath(name);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
                return material;
            }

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

        private static void RemapMaterials(string modelPath, (string Source, string Material)[] map)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            foreach (var (source, material) in map)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source), Require<Material>(MaterialPath(material)));
            importer.SaveAndReimport();

            string[] embedded = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>().Select(m => m.name).ToArray();
            Check(embedded.Length == 0, $"{modelPath} keeps no unmapped FBX material (found {string.Join(", ", embedded)})");
            string[] used = Require<GameObject>(modelPath).GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
                .Select(m => m == null ? "<null>" : m.name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(used.SequenceEqual(map.Select(m => m.Material).OrderBy(n => n, StringComparer.Ordinal)),
                $"{modelPath} renderers use [{string.Join(", ", used)}]");
            Log($"Remap {modelPath}: {string.Join(", ", map.Select(m => m.Source + "->" + m.Material))}");
        }

        private static void CrouchTransition(AnimatorState from, AnimatorState to, bool crouched)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = 0.25f;
            transition.AddCondition(crouched ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, "Crouched");
        }

        private static void BuildLocustPrefab()
        {
            var root = new GameObject("Locust");
            try
            {
                root.tag = "Enemy";
                root.layer = EnemiesLayer;
                CapsuleCollider capsule = root.AddComponent<CapsuleCollider>();
                capsule.isTrigger = false;
                capsule.direction = 1;
                capsule.center = new Vector3(0f, Height / 2f, 0f);
                capsule.height = Height;
                capsule.radius = BodyRadius * LocustScale;
                AddKinematicBody(root);

                GameObject visual = AddVisualRoot(root);
                GameObject model = InstantiateModel(RigPath, visual.transform, "Locust_Rig");
                Animator animator = model.GetComponent<Animator>();
                Check(animator != null, "Animator on the rig model");
                animator.runtimeAnimatorController = Require<AnimatorController>(ControllerPath);
                animator.avatar = Require<Avatar>(RigPath);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.updateMode = AnimatorUpdateMode.Normal;
                foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    skin.updateWhenOffscreen = true;
                    skin.shadowCastingMode = ShadowCastingMode.On;
                    skin.receiveShadows = true;
                }

                Transform needleR = Bone(model.transform, "Needle.R");
                GameObject impaleSocket = AddChild(needleR.gameObject, "ImpaleSocket", ImpaleSocketLocalPosition);
                impaleSocket.transform.localRotation = Quaternion.Euler(ImpaleSocketLocalEuler);

                Transform needleL = Bone(model.transform, "Needle.L");
                GameObject impaleSocketL = AddChild(needleL.gameObject, "ImpaleSocket.L", ImpaleSocketLocalPosition);
                impaleSocketL.transform.localRotation = Quaternion.Euler(ImpaleSocketLocalEuler);

                foreach (Transform child in visual.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = EnemiesLayer;

                GameObject scan = AddChild(root, "ScanNode", new Vector3(0f, 0.65f * Height, 0f));
                scan.layer = ScanNodeLayer;
                scan.tag = "DoNotSet";
                BoxCollider scanBox = scan.AddComponent<BoxCollider>();
                scanBox.isTrigger = true;
                scanBox.size = Vector3.one * LocustScale;
                AddKinematicBody(scan);
                ScanNodeProperties properties = scan.AddComponent<ScanNodeProperties>();
                properties.headerText = "The Locust";
                properties.subText = string.Empty;
                properties.nodeType = 1;
                properties.minRange = 1;
                properties.maxRange = 20;
                properties.requiresLineOfSight = true;
                properties.creatureScanID = -1;

                GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "MapDot";
                dot.transform.SetParent(root.transform, false);
                dot.transform.localPosition = new Vector3(0f, Height + 0.2f, 0f);
                dot.transform.localScale = new Vector3(1.2f, 0.2f, 1.2f);
                Object.DestroyImmediate(dot.GetComponent<Collider>());
                dot.layer = Layer("MapRadar");
                dot.tag = "DoNotSet";
                MeshRenderer dotRenderer = dot.GetComponent<MeshRenderer>();
                dotRenderer.sharedMaterial = Require<Material>(MaterialPath("Locust_MapDot"));
                dotRenderer.shadowCastingMode = ShadowCastingMode.Off;
                dotRenderer.receiveShadows = false;

                GameObject collision = AddChild(root, "Collision", Vector3.zero);
                collision.tag = "Enemy";
                collision.layer = EnemiesLayer;
                BoxCollider hitbox = collision.AddComponent<BoxCollider>();
                hitbox.isTrigger = true;
                hitbox.center = new Vector3(0f, Height / 2f, 0f);
                hitbox.size = new Vector3(CollisionWidth * LocustScale, Height, CollisionWidth * LocustScale);
                AddKinematicBody(collision);
                EnemyAICollisionDetect detect = collision.AddComponent<EnemyAICollisionDetect>();
                detect.mainScript = null;
                detect.alwaysAllowHitting = true;
                detect.canCollideWithEnemies = true;
                detect.onlyCollideWhenGrounded = false;

                SavePrefab(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // LocustTV keeps the FBX origin on y = 0 (cart casters grounded); the screen faces +Z around y = 2.05 m.
        // Screen1 (off) shows; Screen2 (the face) and Screen3 (broken glass) start hidden.
        private static void BuildTvPrefab()
        {
            var root = new GameObject("LocustTV");
            try
            {
                GameObject visual = AddVisualRoot(root);
                GameObject model = InstantiateModel(TvModelPath, visual.transform, "LocustTV");
                Bone(model.transform, "Screen2").gameObject.SetActive(false);
                Bone(model.transform, "Screen3").gameObject.SetActive(false);
                Bounds combined = RootBounds(Bone(model.transform, "TV_head").GetComponent<MeshFilter>(), root.transform);
                combined.Encapsulate(RootBounds(Bone(model.transform, "TV_stand").GetComponent<MeshFilter>(), root.transform));
                BoxCollider box = root.AddComponent<BoxCollider>();
                box.isTrigger = false;
                box.center = combined.center;
                box.size = combined.size;
                SavePrefab(root, TvPrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void ValidateLocust(GameObject prefab, string stage)
        {
            string where = stage + " Locust";
            Transform root = prefab.transform;
            Check(prefab.name == "Locust" && prefab.CompareTag("Enemy") && prefab.layer == EnemiesLayer && Layer("Enemies") == EnemiesLayer,
                where + " root: tag Enemy, layer Enemies (19)");
            CheckAllowedComponents(prefab, LocustComponents, where);
            Check(root.childCount == 4 && new[] { "VisualRoot", "ScanNode", "MapDot", "Collision" }.All(n => root.Find(n) != null),
                where + " children VisualRoot, ScanNode, MapDot, Collision");
            CapsuleCollider capsule = prefab.GetComponent<CapsuleCollider>();
            Check(capsule != null && capsule.enabled && !capsule.isTrigger && capsule.direction == 1 && Near(capsule.center, new Vector3(0f, Height / 2f, 0f))
                && Near(capsule.height, Height) && Near(capsule.radius, BodyRadius * LocustScale), where + " solid Y capsule");
            CheckKinematic(prefab, where + " root");

            Transform visual = root.Find("VisualRoot");
            CheckVisualRoot(visual, where);
            Check(visual.GetComponentsInChildren<Transform>(true).All(t => t.gameObject.layer == EnemiesLayer), where + " VisualRoot hierarchy on Enemies");
            Transform model = visual.Find("Locust_Rig");
            Check(model != null, where + " VisualRoot/Locust_Rig");
            Animator animator = model.GetComponent<Animator>();
            Check(animator != null && animator.runtimeAnimatorController != null && animator.runtimeAnimatorController.name == "Locust"
                && animator.avatar != null && animator.avatar.isValid && !animator.avatar.isHuman && !animator.applyRootMotion
                && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate, where + " Animator (Locust controller, Generic avatar, no root motion, AlwaysAnimate)");
            SkinnedMeshRenderer[] skins = visual.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Check(skins.Length == 1 && skins[0].name == "LocustMesh" && skins[0].sharedMesh != null, where + " one SkinnedMeshRenderer LocustMesh");
            string[] slots = skins[0].sharedMaterials.Select(m => m == null ? "<null>" : m.name).ToArray();
            Check(slots.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(RigMaterials.Select(m => m.Material).OrderBy(n => n, StringComparer.Ordinal))
                && skins[0].sharedMaterials.All(m => m != null && m.shader.name == "HDRP/Lit" && m.shader.isSupported), where + " LocustMesh materials [" + string.Join(", ", slots) + "]");
            Log($"{where} Locust_Rig local position={V(model.localPosition)} rotation={V(model.localEulerAngles)} scale={V(model.localScale)}; LocustMesh slots [{string.Join(", ", slots)}]");
            foreach (string bone in ReportedBones)
                Log($"{where} bone {bone}: {AnimationUtility.CalculateTransformPath(Bone(model, bone), root)}");

            Transform needleR = Bone(model, "Needle.R");
            Transform impaleSocket = Bone(model, "ImpaleSocket");
            Check(impaleSocket.parent == needleR && impaleSocket.GetComponents<Component>().Length == 1
                && impaleSocket.gameObject.layer == EnemiesLayer && Near(impaleSocket.localPosition, ImpaleSocketLocalPosition)
                && Quaternion.Angle(impaleSocket.localRotation, Quaternion.Euler(ImpaleSocketLocalEuler)) < 0.05f,
                $"{where} ImpaleSocket child of Needle.R at {V(ImpaleSocketLocalPosition)} euler {V(ImpaleSocketLocalEuler)}");

            Transform needleL = Bone(model, "Needle.L");
            Transform impaleSocketL = Bone(model, "ImpaleSocket.L");
            Check(impaleSocketL.parent == needleL && impaleSocketL.GetComponents<Component>().Length == 1
                && impaleSocketL.gameObject.layer == EnemiesLayer && Near(impaleSocketL.localPosition, ImpaleSocketLocalPosition)
                && Quaternion.Angle(impaleSocketL.localRotation, Quaternion.Euler(ImpaleSocketLocalEuler)) < 0.05f,
                $"{where} ImpaleSocket.L child of Needle.L at {V(ImpaleSocketLocalPosition)} euler {V(ImpaleSocketLocalEuler)}");

            Transform scan = root.Find("ScanNode");
            BoxCollider scanBox = scan.GetComponent<BoxCollider>();
            ScanNodeProperties properties = scan.GetComponent<ScanNodeProperties>();
            Check(scan.gameObject.layer == ScanNodeLayer && Layer("ScanNode") == ScanNodeLayer && scan.CompareTag("DoNotSet")
                && Near(scan.localPosition, new Vector3(0f, 0.65f * Height, 0f)) && scanBox != null && scanBox.isTrigger && properties != null
                && properties.headerText == "The Locust" && string.IsNullOrEmpty(properties.subText) && properties.nodeType == 1 && properties.minRange == 1
                && properties.maxRange == 20 && properties.requiresLineOfSight && properties.creatureScanID == -1,
                where + " ScanNode (layer 22, DoNotSet, trigger box, header The Locust, range 1-20, line of sight)");
            CheckKinematic(scan.gameObject, where + " ScanNode");

            Transform dot = root.Find("MapDot");
            MeshFilter dotFilter = dot.GetComponent<MeshFilter>();
            MeshRenderer dotRenderer = dot.GetComponent<MeshRenderer>();
            Check(dot.gameObject.layer == Layer("MapRadar") && dot.CompareTag("DoNotSet") && dot.GetComponent<Collider>() == null
                && dotFilter != null && dotFilter.sharedMesh != null && dotRenderer != null && dotRenderer.sharedMaterials.Length == 1
                && dotRenderer.sharedMaterial != null && dotRenderer.sharedMaterial.name == "Locust_MapDot" && dotRenderer.sharedMaterial.shader.name == "HDRP/Unlit"
                && dotRenderer.sharedMaterial.shader.isSupported && dotRenderer.shadowCastingMode == ShadowCastingMode.Off
                && Near(dot.localPosition, new Vector3(0f, Height + 0.2f, 0f)) && Near(dot.localScale, new Vector3(1.2f, 0.2f, 1.2f)),
                where + " MapDot (MapRadar, red unlit sphere, no collider, no shadows)");

            Transform collision = root.Find("Collision");
            BoxCollider hitbox = collision.GetComponent<BoxCollider>();
            EnemyAICollisionDetect detect = collision.GetComponent<EnemyAICollisionDetect>();
            Check(collision.CompareTag("Enemy") && collision.gameObject.layer == EnemiesLayer && collision.localPosition == Vector3.zero
                && hitbox != null && hitbox.isTrigger && Near(hitbox.center, new Vector3(0f, Height / 2f, 0f))
                && Near(hitbox.size, new Vector3(CollisionWidth * LocustScale, Height, CollisionWidth * LocustScale))
                && detect != null && detect.mainScript == null && detect.alwaysAllowHitting && detect.canCollideWithEnemies && !detect.onlyCollideWhenGrounded,
                where + " Collision (Enemy, trigger box, EnemyAICollisionDetect unbound)");
            CheckKinematic(collision.gameObject, where + " Collision");
            Log($"{where} PASS: capsule r={F(capsule.radius)} h={F(capsule.height)}, ScanNode y={F(scan.localPosition.y)}, MapDot y={F(dot.localPosition.y)}, Collision size={V(hitbox.size)}");
        }

        private static void ValidateTv(GameObject prefab, string stage)
        {
            string where = stage + " LocustTV";
            Transform root = prefab.transform;
            CheckAllowedComponents(prefab, TvComponents, where);
            Check(prefab.name == "LocustTV" && root.childCount == 1 && prefab.GetComponentsInChildren<Transform>(true).All(t => t.gameObject.layer == 0),
                where + " root with VisualRoot, every object on Default");
            BoxCollider box = prefab.GetComponent<BoxCollider>();
            Check(box != null && box.enabled && !box.isTrigger && box.size.x > 0.1f && box.size.y > 0.1f && box.size.z > 0.1f, where + " solid BoxCollider");
            Transform visual = root.Find("VisualRoot");
            CheckVisualRoot(visual, where);
            Transform model = visual.Find("LocustTV");
            Check(model != null, where + " VisualRoot/LocustTV");
            foreach (var (part, material, active) in new[]
            {
                ("TV_head", "LocustTV_Cabinet", true), ("TV_stand", "LocustTV_Stand", true),
                ("Screen1", "LocustTV_ScreenOff", true), ("Screen2", "LocustTV_Screen", false),
                ("Screen3", "LocustTV_ScreenOff", false),
            })
            {
                Transform node = Bone(model, part);
                MeshFilter filter = node.GetComponent<MeshFilter>();
                MeshRenderer renderer = node.GetComponent<MeshRenderer>();
                Check(filter != null && filter.sharedMesh != null && renderer != null && node.gameObject.activeSelf == active
                    && renderer.sharedMaterials.Length == 1 && renderer.sharedMaterial != null && renderer.sharedMaterial.name == material
                    && renderer.sharedMaterial.shader.isSupported, $"{where} {part}: {material}, active={active}");
            }

            float boxMinY = box.center.y - box.size.y * 0.5f;
            float boxMaxY = box.center.y + box.size.y * 0.5f;
            Check(Mathf.Abs(boxMinY) <= 0.02f && boxMaxY <= 3.05f,
                $"{where} BoxCollider grounded y=[{F(boxMinY)}, {F(boxMaxY)}] (<= 3.05 m)");

            Transform camera = Bone(model, "camera");
            Check(camera.GetComponents<Component>().Length == 1, where + " camera is an empty");
            Log($"{where} PASS: box center={V(box.center)} size={V(box.size)}; Screen1 on, Screen2 and Screen3 hidden; camera={AnimationUtility.CalculateTransformPath(camera, root)}");
        }

        private static void CheckVisualRoot(Transform visual, string where)
        {
            Check(visual != null && visual.childCount == 1 && visual.GetComponents<Component>().Length == 1 && visual.localPosition == Vector3.zero
                && Quaternion.Angle(visual.localRotation, Quaternion.Euler(0f, ModelYaw, 0f)) < 0.01f && Near(visual.localScale, Vector3.one * LocustScale),
                $"{where} VisualRoot (position 0, yaw {F(ModelYaw)}, scale {F(LocustScale)})");
        }

        private static void CheckAllowedComponents(GameObject prefab, Type[] allowed, string where)
        {
            Component[] components = prefab.GetComponentsInChildren<Component>(true);
            string[] bad = components.Where(c => c == null || !allowed.Contains(c.GetType()))
                .Select(c => c == null ? "<missing script>" : c.GetType().Name + " on " + c.name).ToArray();
            Check(bad.Length == 0, $"{where} components limited to {string.Join(", ", allowed.Select(t => t.Name))} (found {string.Join(", ", bad)})");
            Log($"{where} components: {string.Join(", ", components.GroupBy(c => c.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + " x" + g.Count()))}");
        }

        private static void CheckKinematic(GameObject owner, string where)
        {
            Rigidbody body = owner.GetComponent<Rigidbody>();
            Check(body != null && body.isKinematic && !body.useGravity, where + " kinematic Rigidbody without gravity");
        }

        // Hard checks: the bind pose reproduces the source geometry (2.772 x LocustScale tall, lowest vertex at
        // -0.0405 x LocustScale), and the face points along +Z at Idle frame 0. The bind pose is LocustMesh's own
        // vertices (the skinning bind pose in the renderer's space) carried into prefab-root space, so no bone
        // transform or clip affects it. Top, lowest vertex, height and Head of the clip poses are logged as measured
        // facts and block nothing.
        private static void MeasureLocust(List<string> failures)
        {
            GameObject instance = Object.Instantiate(Require<GameObject>(PrefabPath));
            var baked = new Mesh();
            try
            {
                Transform root = instance.transform;
                GameObject rig = instance.GetComponentInChildren<Animator>(true).gameObject;
                SkinnedMeshRenderer skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Transform head = Bone(root, "Head");
                Transform camera = Bone(root, "camera");
                int faceSubmesh = Array.FindIndex(skin.sharedMaterials, m => m != null && m.name == "Locust_Face");
                Check(faceSubmesh >= 0, "LocustMesh has a Locust_Face submesh");
                int[] face = skin.sharedMesh.GetTriangles(faceSubmesh).Distinct().ToArray();

                Matrix4x4 meshToRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
                float bindTop = float.NegativeInfinity;
                float bindLowest = float.PositiveInfinity;
                foreach (Vector3 vertex in skin.sharedMesh.vertices)
                {
                    float y = meshToRoot.MultiplyPoint3x4(vertex).y;
                    bindTop = Mathf.Max(bindTop, y);
                    bindLowest = Mathf.Min(bindLowest, y);
                }

                float bindHeight = bindTop - bindLowest;
                bool bindPass = Mathf.Abs(bindHeight - Height) <= MeasureToleranceMetres && Mathf.Abs(bindLowest - Lowest) <= MeasureToleranceMetres;
                Log($"Check bind pose (LocustMesh bind-pose vertices in prefab-root space): height={F(bindHeight)} m (expected {F(Height)} = 2.772 x LocustScale within {F(MeasureToleranceMetres)} m), lowest vertex y={F(bindLowest)} (expected {F(Lowest)} = -0.0405 x LocustScale within {F(MeasureToleranceMetres)} m), top y={F(bindTop)}, LocustMesh lossyScale={V(skin.transform.lossyScale)}: {(bindPass ? "PASS" : "FAIL")}");
                Expect(failures, bindPass,
                    $"bind pose height {F(bindHeight)} m and lowest vertex y={F(bindLowest)} are not {F(Height)} m and {F(Lowest)} within {F(MeasureToleranceMetres)} m");

                LoadClip("Idle").SampleAnimation(rig, 0f);
                BakedPose idle = Bake(skin, root, baked);
                LogPose("Idle frame 0", idle, root, head);
                Vector3 headIdle = root.InverseTransformPoint(head.position);
                Vector3 faceCentre = Vector3.zero;
                Vector3 faceNormal = Vector3.zero;
                foreach (int index in face)
                {
                    faceCentre += idle.Vertices[index];
                    faceNormal += idle.Normals[index];
                }

                faceCentre /= face.Length;
                float facing = Yaw(faceCentre - headIdle);
                bool facingPass = Mathf.Abs(facing) <= FacingToleranceDegrees;
                Log($"Check Idle frame 0 facing: Head->Face centroid {F(facing)} deg from +Z (within {F(FacingToleranceDegrees)}; Head={V(headIdle)}, Face centroid={V(faceCentre)}, {face.Length} vertices); Face average normal {F(Yaw(faceNormal))} deg; camera bone forward {F(Yaw(root.InverseTransformDirection(camera.forward)))} deg; ModelYaw={F(ModelYaw)}: {(facingPass ? "PASS" : "FAIL")}");
                Expect(failures, facingPass,
                    $"Idle face points {F(facing)} deg from +Z, more than {F(FacingToleranceDegrees)} deg (about 180 means ModelYaw must be 180)");

                LoadClip("CrouchIdle").SampleAnimation(rig, 0f);
                LogPose("CrouchIdle frame 0", Bake(skin, root, baked), root, head);
                AnimationClip exit = LoadClip("TvExit");
                foreach (float time in new[] { 0f, exit.length })
                {
                    exit.SampleAnimation(rig, time);
                    LogPose($"TvExit frame {Mathf.RoundToInt(time * exit.frameRate)}", Bake(skin, root, baked), root, head);
                }

                foreach (string name in new[] { "Idle", "CrouchIdle", "TvExit", "ImpaleThrow", "ImpaleSlam", "ImpaleSweep", "CrouchStab" })
                {
                    float maxTop = LogHighest(name, rig, skin, root, baked);
                    if (name == "CrouchStab")
                        Expect(failures, maxTop <= 2.04f, $"CrouchStab highest vertex y={F(maxTop)} exceeds CrouchedTop 2.04 m");
                }

                // Cross-verify ImpaleSocket / ImpaleSocket.L world poses and release tangents across all 4 procedural attacks.
                Transform socketR = Bone(root, "ImpaleSocket");
                Transform socketL = Bone(root, "ImpaleSocket.L");
                LogAttackSamples("ImpaleThrow", socketR, rig, root, new[] { ("ActiveStart", 15), ("Stab", 24), ("ActiveEnd", 27), ("LiftPeak", 59), ("Release", 107) }, 107);
                LogAttackSamples("ImpaleSlam", socketL, rig, root, new[] { ("ActiveStart", 21), ("Stab", 27), ("ActiveEnd", 33), ("LiftPeak", 84), ("Release", 93) }, 93);
                LogAttackSamples("ImpaleSweep", socketR, rig, root, new[] { ("ActiveStart", 21), ("SweepMid", 45), ("ActiveEnd", 51), ("Release", 54) }, 54);
                LogAttackSamples("CrouchStab", socketR, rig, root, new[] { ("ActiveStart", 17), ("Stab", 25), ("ActiveEnd", 31), ("LowLift", 47), ("Release", 53) }, 53);
            }
            finally
            {
                Object.DestroyImmediate(instance);
                Object.DestroyImmediate(baked);
            }
        }

        private static void LogAttackSamples(string clipName, Transform socket, GameObject rig, Transform root, (string Label, int Frame)[] checkpoints, int releaseFrame)
        {
            AnimationClip clip = LoadClip(clipName);
            foreach (var (label, frame) in checkpoints)
            {
                clip.SampleAnimation(rig, Mathf.Min(frame / clip.frameRate, clip.length));
                Vector3 sp = root.InverseTransformPoint(socket.position);
                Vector3 sf = root.InverseTransformDirection(socket.forward).normalized;
                Vector3 su = root.InverseTransformDirection(socket.up).normalized;
                Log($"Measured {clipName} {label} (f={frame}, {F(frame / clip.frameRate)}s): {socket.name} pos={V(sp)} fwd={V(sf)} up={V(su)}");
            }

            clip.SampleAnimation(rig, Mathf.Max(0f, (releaseFrame - 1) / clip.frameRate));
            Vector3 relPrev = root.InverseTransformPoint(socket.position);
            clip.SampleAnimation(rig, Mathf.Min((releaseFrame + 1) / clip.frameRate, clip.length));
            Vector3 relNext = root.InverseTransformPoint(socket.position);
            Vector3 relVel = (relNext - relPrev) * (clip.frameRate * 0.5f);
            Log($"Measured {clipName} Release tangent (f={releaseFrame}, {F(releaseFrame / clip.frameRate)}s, {socket.name}): vel={V(relVel)} speed={F(relVel.magnitude)} m/s dir={V(relVel.normalized)}");
        }

        private static void LogPose(string label, BakedPose pose, Transform root, Transform head) =>
            Log($"Measured {label}: top y={F(pose.Max.y)}, lowest vertex y={F(pose.Min.y)}, height={F(pose.Max.y - pose.Min.y)} m, Head={V(root.InverseTransformPoint(head.position))}, bounds min={V(pose.Min)} max={V(pose.Max)}");

        // Samples every frame of the clip and logs the highest vertex over all of them; the bundle pipeline
        // compares this line with LocustDimensions.
        private static float LogHighest(string name, GameObject rig, SkinnedMeshRenderer skin, Transform root, Mesh baked)
        {
            AnimationClip clip = LoadClip(name);
            int last = Mathf.RoundToInt(clip.length * clip.frameRate);
            float maxTop = float.NegativeInfinity;
            int maxFrame = 0;
            for (int k = 0; k <= last; k++)
            {
                clip.SampleAnimation(rig, Mathf.Min(k / clip.frameRate, clip.length));
                float top = Bake(skin, root, baked).Max.y;
                if (top > maxTop)
                {
                    maxTop = top;
                    maxFrame = k;
                }
            }

            Log($"Measured {name} highest over {last + 1} frames: top y={F(maxTop)} at frame {maxFrame}");
            return maxTop;
        }

        private static void MeasureTv(List<string> failures)
        {
            GameObject instance = Object.Instantiate(Require<GameObject>(TvPrefabPath));
            try
            {
                Transform root = instance.transform;
                foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
                {
                    Bounds bounds = RootBounds(filter, root);
                    Log($"Measure LocustTV {filter.name}: root-space bounds min={V(bounds.min)} max={V(bounds.max)} size={V(bounds.size)}");
                }

                Transform screen = Bone(root, "Screen2");
                Mesh quad = screen.GetComponent<MeshFilter>().sharedMesh;
                Matrix4x4 toRoot = root.worldToLocalMatrix * screen.localToWorldMatrix;
                Vector3 normal = quad.normals.Aggregate(Vector3.zero, (sum, n) => sum + toRoot.MultiplyVector(n)).normalized;
                Vector3[] vertices = quad.vertices;
                int[] triangles = quad.triangles;
                Vector3 a = toRoot.MultiplyPoint3x4(vertices[triangles[0]]);
                Vector3 winding = Vector3.Cross(toRoot.MultiplyPoint3x4(vertices[triangles[1]]) - a, toRoot.MultiplyPoint3x4(vertices[triangles[2]]) - a);
                Bounds screenBounds = RootBounds(screen.GetComponent<MeshFilter>(), root);
                Log($"Measure LocustTV Screen2 centre={V(screenBounds.center)} normal={V(normal)} = {F(Yaw(normal))} deg from +Z (first-triangle winding {F(Yaw(winding))} deg); camera empty at {V(root.InverseTransformPoint(Bone(root, "camera").position))}");
                Expect(failures, Mathf.Abs(Yaw(normal)) <= FacingToleranceDegrees && Mathf.Abs(normal.y) < 0.5f,
                    $"LocustTV screen faces {F(Yaw(normal))} deg from +Z, more than {F(FacingToleranceDegrees)} deg");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        // Runtime checks on an instance of the loaded prefab, through the Animator only.
        private static void ValidateRuntimeController(GameObject instance)
        {
            Transform root = instance.transform;
            Animator animator = instance.GetComponentInChildren<Animator>(true);
            animator.Rebind();
            animator.Update(0f);
            Check(animator.layerCount == 2 && animator.GetLayerName(0) == "Base Layer" && animator.GetLayerName(1) == "Speak"
                && Mathf.Approximately(animator.GetLayerWeight(1), 1f), "bundle controller layers Base Layer and Speak (weight 1)");
            AnimatorControllerParameter[] parameters = animator.parameters;
            Check(parameters.Length == 1 && parameters[0].name == "Crouched" && parameters[0].type == AnimatorControllerParameterType.Bool
                && !parameters[0].defaultBool, "bundle controller parameter Crouched (bool, false) only");
            foreach (string state in BaseStates)
                Check(animator.HasState(0, Animator.StringToHash("Base Layer." + state)), "bundle state Base Layer." + state);
            foreach (string state in SpeakStates.Append("Empty"))
                Check(animator.HasState(1, Animator.StringToHash("Speak." + state)), "bundle state Speak." + state);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Idle") && animator.GetCurrentAnimatorStateInfo(1).IsName("Speak.Empty"),
                "bundle default states Idle and Speak.Empty");

            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips.GroupBy(c => c.name).Select(g => g.First())
                .OrderBy(c => c.name, StringComparer.Ordinal).ToArray();
            Check(clips.Select(c => c.name).SequenceEqual(Clips.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal)),
                "bundle controller clips [" + string.Join(", ", clips.Select(c => c.name)) + "]");
            foreach (AnimationClip clip in clips)
                CheckClip(clip, "bundle");

            animator.SetBool("Crouched", true);
            Advance(animator, 0.5f);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.CrouchIdle") && !animator.IsInTransition(0), "Crouched true moves Idle to CrouchIdle");
            animator.SetBool("Crouched", false);
            Advance(animator, 0.5f);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Idle") && !animator.IsInTransition(0), "Crouched false moves CrouchIdle to Idle");

            Transform mouth = Bone(root, "Mouth");
            AnimationClip speak5 = clips.Single(c => c.name == "Speak5");
            int frames = Clips.Single(c => c.Name == "Speak5").Frames;
            speak5.SampleAnimation(animator.gameObject, 0f);
            Vector3 closed = root.InverseTransformPoint(mouth.position);
            float widest = 0f;
            int widestFrame = 0;
            for (int frame = 1; frame < frames; frame++)
            {
                speak5.SampleAnimation(animator.gameObject, Mathf.Min(frame / speak5.frameRate, speak5.length));
                float distance = Vector3.Distance(root.InverseTransformPoint(mouth.position), closed);
                if (distance > widest)
                {
                    widest = distance;
                    widestFrame = frame;
                }
            }

            Log($"bundle Speak5 Mouth moves {F(widest * 100f)} cm at most (frame {widestFrame}) from frame 0");
            Check(widest >= 0.01f, "bundle Speak5 moves Mouth by at least 1 cm after compression");

            // Speak layer mask: Speak5 at its widest frame against Speak.Empty may move Mouth and nothing else.
            Transform[] transforms = animator.GetComponentsInChildren<Transform>(true);
            animator.Rebind();
            animator.Play("Base Layer.Idle", 0, 0f);
            animator.Play("Speak.Empty", 1, 0f);
            animator.Update(0f);
            Vector3[] positions = transforms.Select(t => root.InverseTransformPoint(t.position)).ToArray();
            Quaternion[] rotations = transforms.Select(t => t.localRotation).ToArray();
            animator.Play("Speak.Speak5", 1, widestFrame / (float)(frames - 1));
            animator.Update(0f);
            float mouthMove = 0f;
            float otherMove = 0f;
            float otherTurn = 0f;
            string otherName = "-";
            for (int i = 0; i < transforms.Length; i++)
            {
                float move = Vector3.Distance(root.InverseTransformPoint(transforms[i].position), positions[i]);
                float turn = Quaternion.Angle(transforms[i].localRotation, rotations[i]);
                if (transforms[i] == mouth)
                {
                    mouthMove = move;
                }
                else if (move > otherMove || turn > otherTurn)
                {
                    otherMove = Mathf.Max(otherMove, move);
                    otherTurn = Mathf.Max(otherTurn, turn);
                    otherName = transforms[i].name;
                }
            }

            Log($"bundle Speak mask: Speak5 frame {widestFrame} over Idle moves Mouth {F(mouthMove * 100f)} cm; other transforms at most {F(otherMove * 100f)} cm / {F(otherTurn)} deg ({otherName})");
            Check(mouthMove >= 0.001f && otherMove <= 0.0001f && otherTurn <= 0.01f, "Speak layer moves Mouth only");
        }

        private static void Advance(Animator animator, float seconds)
        {
            for (float t = 0f; t < seconds; t += 1f / 60f)
                animator.Update(1f / 60f);
        }

        private sealed class BakedPose
        {
            public Vector3[] Vertices;
            public Vector3[] Normals;
            public Vector3 Min;
            public Vector3 Max;
        }

        // BakeMesh with useScale returns vertices in the renderer's local space with its scale applied, so the
        // renderer-to-root matrix carries them into prefab-root space, VisualRoot yaw and scale included.
        private static BakedPose Bake(SkinnedMeshRenderer skin, Transform root, Mesh baked)
        {
            skin.BakeMesh(baked, true);
            Matrix4x4 toRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            var pose = new BakedPose { Vertices = baked.vertices, Normals = baked.normals, Min = Vector3.positiveInfinity, Max = Vector3.negativeInfinity };
            for (int i = 0; i < pose.Vertices.Length; i++)
            {
                pose.Vertices[i] = toRoot.MultiplyPoint3x4(pose.Vertices[i]);
                pose.Normals[i] = toRoot.MultiplyVector(pose.Normals[i]).normalized;
                pose.Min = Vector3.Min(pose.Min, pose.Vertices[i]);
                pose.Max = Vector3.Max(pose.Max, pose.Vertices[i]);
            }

            return pose;
        }

        private static Bounds RootBounds(MeshFilter filter, Transform root)
        {
            Bounds local = filter.sharedMesh.bounds;
            Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var bounds = new Bounds(toRoot.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                var sign = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                bounds.Encapsulate(toRoot.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, sign)));
            }

            return bounds;
        }

        // Horizontal angle of a root-space direction from +Z, positive toward +X.
        private static float Yaw(Vector3 direction) =>
            Vector3.SignedAngle(Vector3.forward, new Vector3(direction.x, 0f, direction.z), Vector3.up);

        private static GameObject AddVisualRoot(GameObject root)
        {
            GameObject visual = AddChild(root, "VisualRoot", Vector3.zero);
            visual.transform.localRotation = Quaternion.Euler(0f, ModelYaw, 0f);
            visual.transform.localScale = Vector3.one * LocustScale;
            return visual;
        }

        private static GameObject AddChild(GameObject parent, string name, Vector3 localPosition)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, false);
            child.transform.localPosition = localPosition;
            return child;
        }

        private static GameObject InstantiateModel(string path, Transform parent, string name)
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(path));
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.transform.SetParent(parent, false);
            model.name = name;
            return model;
        }

        private static void AddKinematicBody(GameObject owner)
        {
            Rigidbody body = owner.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private static void SavePrefab(GameObject root, string path)
        {
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            Check(success && saved != null, "save " + path);
        }

        private static string[] BundleAssets() =>
            new[] { PrefabPath, TvPrefabPath, ControllerPath }
                .Concat(SoundNames.Select(SoundPath))
                .Concat(ScreenMaterials.Select(MaterialPath))
                .Concat(TvScreenAtlases.Select(a => TexturePath(a.Name)))
                .ToArray();

        private static Transform Bone(Transform under, string name)
        {
            Transform[] matches = under.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
            Check(matches.Length == 1, $"exactly one '{name}' under {under.name} (found {matches.Length})");
            return matches[0];
        }

        private static AnimationClip LoadClip(string name)
        {
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(ClipPath(name)).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
            Check(clips.Length == 1 && clips[0].name == name, $"one clip named {name} in {ClipPath(name)}");
            return clips[0];
        }

        private static T Load<T>(AssetBundle bundle, string path) where T : Object
        {
            T asset = bundle.LoadAsset<T>(path.ToLowerInvariant());
            Check(asset != null, $"bundle {typeof(T).Name} {path}");
            return asset;
        }

        private static T Require<T>(string path) where T : Object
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

        private static string ClipPath(string clip) => SourceRoot + "/Locust@" + clip + ".fbx";

        private static string TexturePath(string name) => TextureDir + "/" + name + ".png";

        private static Texture2D SourceTexture(string name) => Require<Texture2D>(TexturePath(name));

        private static string MaterialPath(string name) => MaterialDir + "/" + name + ".mat";

        private static string SoundPath(string name) => AudioDir + "/" + name + ".wav";

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.0001f;

        private static bool Near(Vector3 a, Vector3 b) => (a - b).magnitude < 0.0001f;

        private static void Expect(List<string> failures, bool condition, string message)
        {
            if (!condition)
                failures.Add(message);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(Tag + "FAILED: " + message);
        }

        private static void Log(string message) => Debug.Log(Tag + message);

        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private static string V(Vector3 value) => $"({F(value.x)}, {F(value.y)}, {F(value.z)})";
    }
}

using System;
using BepInEx;
using BepInEx.Logging;
using Dawn;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using static Y4NGZMonsters.Shared.PrefabPrep;

namespace Y4NGZLocust
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency(DawnLib.PLUGIN_GUID, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("com.y4ngz.core", "1.0.14")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string BundleFilename = "y4ngzlocust.bundle";
        internal const string PrefabName = "Locust";
        internal const string PrefabPath = "Assets/Y4NGZ/Locust/Prefabs/Locust.prefab";
        internal const string EnemyName = "The Locust";
        internal const string DawnNamespace = "y4ngz_monsters";
        internal const string DawnEnemyKey = "locust";
        internal const string TerminalKeyword = "the locust";

        internal static ManualLogSource Log;
        internal static LocustConfig ModConfig;
        internal static AssetBundle ModAssets;
        internal static GameObject LocustPrefab;
        internal static EnemyType LocustEnemyType;
        internal static LocustSpawnWeights SpawnWeights;

        // Broadcast: TV prefab, sounds and the vent-pick patch.
        internal const string TvPrefabPath = "Assets/Y4NGZ/Locust/Prefabs/LocustTV.prefab";
        private const string TvAudioFolder = "Assets/Y4NGZ/Locust/Audio/";
        private const int TvSpeechCount = 7;
        internal static GameObject LocustTvPrefab;
        internal static AudioClip TvIdleLoop;
        internal static AudioClip[] TvSpeech;

        private static void LoadBroadcast()
        {
            LocustTvPrefab = LoadBroadcastAsset<GameObject>(TvPrefabPath);
            if (LocustTvPrefab != null && !Broadcast.LocustTvView.Prepare(LocustTvPrefab))
                LocustTvPrefab = null;
            TvIdleLoop = LoadBroadcastAsset<AudioClip>(TvAudioFolder + "locust_idleloop.wav");
            TvSpeech = new AudioClip[TvSpeechCount];
            for (int i = 0; i < TvSpeech.Length; i++)
                TvSpeech[i] = LoadBroadcastAsset<AudioClip>($"{TvAudioFolder}locust_speech{i + 1}.wav");
            new HarmonyLib.Harmony(PluginInfo.PLUGIN_GUID).PatchAll(typeof(Plugin).Assembly);
        }

        private static T LoadBroadcastAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = ModAssets.LoadAsset<T>(path);
            if (asset == null)
                Log.LogWarning($"Locust bundle has no {path}; the TV goes without it.");
            return asset;
        }

        private void Awake()
        {
            Log = Logger;

            try
            {
                PluginBoot.InitializeNetcodeRpcs(typeof(Plugin).Assembly, Log);
                ModConfig = new LocustConfig(Config);

                // Round reset, on every machine: at a session start this assembly's copy of the input lock forgets
                // the holders a quit to the menu left behind (docs/ROUND_RESET.md). Never at a revive: a hold can
                // be live there, and vanilla's revive can return before it writes a held player's flags.
                RoundReset.Register(RoundPoint.SessionStarted, "input lock", PlayerInputLock.ClearAll);
                RoundResetPatches.Install(new HarmonyLib.Harmony(PluginInfo.PLUGIN_GUID), Log.LogError);

                ModAssets = PluginBoot.LoadBundle(typeof(Plugin).Assembly, BundleFilename, Log);
                if (ModAssets == null)
                    return;

                LocustPrefab = ModAssets.LoadAsset<GameObject>(PrefabPath);
                if (LocustPrefab == null)
                {
                    Log.LogError($"Locust bundle did not contain the required prefab: {PrefabPath}.");
                    return;
                }

                LocustAI ai = PreparePrefab(LocustPrefab);
                if (ai == null)
                    return;
                HuntAudio.Load(ModAssets);

                LocustEnemyType = CreateEnemyType(LocustPrefab, ai);
                ai.enemyType = LocustEnemyType;
                RegisterWithDawn();
                LoadBroadcast();

                if (!ModConfig.Enabled.Value)
                    Log.LogInfo($"{PluginInfo.PLUGIN_NAME}: registered network prefab; spawning disabled by config.");
                Log.LogInfo($"{PluginInfo.PLUGIN_NAME} v{PluginInfo.PLUGIN_VERSION} loaded. Registered as '{DawnNamespace}:{DawnEnemyKey}'.");
            }
            catch (Exception e)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] Initialization failed: {e}");
            }
        }

        private static void RegisterWithDawn()
        {
            // Enabled gates only the spawn weight. Registration runs on every install so
            // host and clients agree on the network prefab list and bestiary ids.
            SpawnWeights = new LocustSpawnWeights(
                () => ModConfig.Enabled.Value ? ModConfig.SpawnWeightMultiplier.Value : 0f,
                () => ModConfig.MoonWeightOverrides.Value,
                message => Log.LogWarning(message));

            DawnLib.RegisterNetworkPrefab(LocustPrefab);
            DawnLib.DefineEnemy(
                NamespacedKey<DawnEnemyInfo>.From(DawnNamespace, DawnEnemyKey),
                LocustEnemyType,
                builder =>
                {
                    builder
                        .DefineInside(location =>
                            location.SetWeights(table =>
                                table.SetGlobalWeight(SpawnWeights)))
                        .CreateBestiaryNode(LocustBestiary.Text)
                        .CreateNameKeyword(TerminalKeyword)
                        .AddTags(new[] { Tags.Hostile, Tags.Biped, Tags.Large });
                });
        }

        /// <summary>
        /// Adds, once on the prefab, the parts the bundle does not ship: NetworkObject, LocustAI,
        /// NavMeshAgent, the two audio sources, the eye, the collision hook and the behaviour states.
        /// Returns null, after logging the part, when the bundle lacks one the plugin wires to.
        /// </summary>
        private static LocustAI PreparePrefab(GameObject prefab)
        {
            Transform visualRoot = prefab.transform.Find("VisualRoot");
            Animator animator = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            CapsuleCollider body = prefab.GetComponent<CapsuleCollider>();
            Transform collision = prefab.transform.Find("Collision");
            EnemyAICollisionDetect detect = collision != null ? collision.GetComponent<EnemyAICollisionDetect>() : null;
            Transform head = visualRoot != null ? FindChildRecursive(visualRoot, "Head") : null;

            string missing = visualRoot == null ? "VisualRoot"
                : animator == null ? "Animator under VisualRoot"
                : body == null ? "CapsuleCollider on the root"
                : detect == null ? "Collision child with EnemyAICollisionDetect"
                : head == null ? "Head bone under VisualRoot"
                : null;
            if (missing != null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: required part missing: {missing}.");
                return null;
            }

            AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + "." + PrefabName, Log);
            ScanNodeRepair.SetMaxRange(prefab, ScanRange.Indoor);
            ScanNodeProperties[] scanNodes = prefab.GetComponentsInChildren<ScanNodeProperties>(true);
            for (int i = 0; i < scanNodes.Length; i++)
                scanNodes[i].headerText = EnemyName;
            RadarDot.LowerAuthored(prefab);

            LocustAI ai = GetOrAddComponent<LocustAI>(prefab);
            // No NetworkTransform: send vanilla position updates often enough to avoid lurches.
            ai.updatePositionThreshold = 0.3f;
            ai.creatureAnimator = animator;

            NavMeshAgent agent = GetOrAddComponent<NavMeshAgent>(prefab);
            agent.radius = LocustDimensions.BodyRadius;
            agent.height = body.height;
            agent.baseOffset = 0f;
            // Still until the hunt sets a speed.
            agent.speed = 0f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            ai.agent = agent;

            ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", body.center);
            ai.creatureVoice = GetOrCreateAudioSource(head, "CreatureVoice", Vector3.zero);

            Transform camera = FindChildRecursive(visualRoot, "camera");
            ai.eye = camera != null ? camera : head;

            detect.mainScript = ai;

            // Idle first, so the Animator's default state and the state index agree at spawn.
            EnsureBehaviourStates(ai);
            return ai;
        }

        // Idle and Crouched bind the Animator bool through vanilla's SwitchToBehaviourStateOnLocalClient. Hunt
        // states are switched with Crouched false, and the hunt code drives the bool every frame from its posture.
        private static void EnsureBehaviourStates(LocustAI ai)
        {
            string[] names = Enum.GetNames(typeof(LocustState));
            ai.enemyBehaviourStates = new EnemyBehaviourState[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                ai.enemyBehaviourStates[i] = new EnemyBehaviourState
                {
                    name = names[i],
                    IsAnimTrigger = false,
                    parameterString = LocustAI.AnimCrouched,
                    boolValue = i == (int)LocustState.Crouched,
                };
            }

            ai.currentBehaviourStateIndex = (int)LocustState.Idle;
            ai.previousBehaviourStateIndex = (int)LocustState.Idle;
            ai.currentBehaviourState = ai.enemyBehaviourStates[(int)LocustState.Idle];
        }

        private static EnemyType CreateEnemyType(GameObject prefab, LocustAI ai)
        {
            EnemyType enemyType = ScriptableObject.CreateInstance<EnemyType>();
            enemyType.enemyName = EnemyName;
            enemyType.enemyPrefab = prefab;
            enemyType.PowerLevel = ModConfig.PowerLevel.Value;
            enemyType.DiversityPowerLevel = 1;
            enemyType.MaxCount = Mathf.Max(1, ModConfig.MaxCount.Value);
            // Matches the Large tag; unset, vanilla and DawnLib read the enemy as Tiny.
            enemyType.EnemySize = EnemySize.Giant;
            enemyType.spawnInGroupsOf = 1;
            // It cannot be killed: vanilla's KillEnemy and its destroy path both return on these.
            enemyType.canDie = false;
            enemyType.canBeStunned = true;
            enemyType.canBeDestroyed = false;
            enemyType.stunTimeMultiplier = 1f;
            enemyType.stunGameDifficultyMultiplier = 1f;
            enemyType.destroyOnDeath = false;
            enemyType.doorSpeedMultiplier = 1.15f;
            enemyType.isOutsideEnemy = false;
            enemyType.isDaytimeEnemy = false;
            enemyType.normalizedTimeInDayToLeave = 1f;
            enemyType.probabilityCurve = AnimationCurve.Constant(0f, 1f, 1f);
            enemyType.numberSpawnedFalloff = AnimationCurve.Linear(0f, 1f, 1f, 0.25f);
            enemyType.useNumberSpawnedFalloff = true;
            enemyType.disableAnimatorWhenFar = false;
            enemyType.SizeLimit = NavSizeLimit.NoLimit;
            // The bundle ships no stun, hurt or death clip, so every base one-shot stays silent.
            CreatureSfx.Apply(enemyType, ai);
            return enemyType;
        }
    }
}

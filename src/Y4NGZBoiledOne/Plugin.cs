using System;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using Dawn;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using static Y4NGZMonsters.Shared.PrefabPrep;

namespace Y4NGZBoiledOne
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency(DawnLib.PLUGIN_GUID, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string BundleFilename = "y4ngzboiledone.bundle";
        internal const string PrefabName = "BoiledOne";
        internal const string PrefabPath = "Assets/Y4NGZ/BoiledOne/Prefabs/BoiledOne.prefab";
        internal const string EnemyName = "The Boiled One";
        internal const string DawnNamespace = "y4ngz_monsters";
        internal const string DawnEnemyKey = "boiled_one";
        internal const string TerminalKeyword = "boiled";

        internal static ManualLogSource Log;
        internal static BoiledOneConfig ModConfig;
        internal static AssetBundle ModAssets;
        internal static GameObject BoiledOnePrefab;
        internal static EnemyType BoiledOneEnemyType;
        internal static BoiledOneSpawnWeights SpawnWeights;

        private void Awake()
        {
            Log = Logger;

            try
            {
                PluginBoot.InitializeNetcodeRpcs(typeof(Plugin).Assembly, Log);
                ModConfig = new BoiledOneConfig(Config);

                ModAssets = PluginBoot.LoadBundle(typeof(Plugin).Assembly, BundleFilename, Log);
                if (ModAssets == null)
                    return;

                BoiledOnePrefab = ModAssets.LoadAsset<GameObject>(PrefabPath);
                if (BoiledOnePrefab == null)
                {
                    Log.LogError($"Boiled One bundle did not contain the required prefab: {PrefabPath}.");
                    return;
                }

                BoiledOneAI ai = PreparePrefab(BoiledOnePrefab);
                if (ai == null)
                    return;

                BoiledOneEnemyType = CreateEnemyType(BoiledOnePrefab);
                ai.enemyType = BoiledOneEnemyType;
                RegisterWithDawn();
                var harmony = new Harmony(PluginInfo.PLUGIN_GUID);
                Patches.BoiledOneRoundResets.Register();
                RoundResetPatches.Install(harmony, Log.LogError);
                harmony.PatchAll(typeof(Plugin).Assembly);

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
            SpawnWeights = new BoiledOneSpawnWeights(
                () => ModConfig.Enabled.Value ? ModConfig.SpawnWeightMultiplier.Value : 0f,
                () => ModConfig.MoonWeightOverrides.Value,
                message => Log.LogWarning(message));

            DawnLib.RegisterNetworkPrefab(BoiledOnePrefab);
            DawnLib.DefineEnemy(
                NamespacedKey<DawnEnemyInfo>.From(DawnNamespace, DawnEnemyKey),
                BoiledOneEnemyType,
                builder =>
                {
                    builder
                        .DefineInside(location =>
                            location.SetWeights(table =>
                                table.SetGlobalWeight(SpawnWeights)))
                        .CreateBestiaryNode(BoiledOneBestiary.Text)
                        .CreateNameKeyword(TerminalKeyword)
                        // The vanilla Ghost Girl's tags; DawnLib adds Large from EnemySize.
                        .AddTags(new[] { Tags.Hostile, Tags.Biped });
                });
        }

        /// <summary>
        /// Checks the bundle's prefab against the shared contract, then adds, once on the prefab,
        /// the parts the bundle does not ship: NetworkObject, BoiledOneAI, BoiledOneDoors,
        /// BoiledOneScreen, BoiledOneExhaustion, BoiledOneKill, NavMeshAgent, the two audio
        /// sources, the eye and the collision hook. Returns null, after logging the missing
        /// part or broken rule, when the prefab does not match.
        /// </summary>
        private static BoiledOneAI PreparePrefab(GameObject prefab)
        {
            Transform visualRoot = prefab.transform.Find("VisualRoot");
            Animator animator = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            Transform head = visualRoot != null ? FindChildRecursive(visualRoot, "Head") : null;
            Transform scanNode = prefab.transform.Find("ScanNode");
            Transform collision = prefab.transform.Find("Collision");
            EnemyAICollisionDetect detect = collision != null ? collision.GetComponent<EnemyAICollisionDetect>() : null;
            BoxCollider body = collision != null ? collision.GetComponent<BoxCollider>() : null;
            Collider solid = prefab.GetComponentsInChildren<Collider>(true).FirstOrDefault(collider => !collider.isTrigger);

            string missing = visualRoot == null ? "VisualRoot"
                : animator == null ? "Animator under VisualRoot"
                : head == null ? "Head bone under VisualRoot"
                : FindChildRecursive(visualRoot, "camera") == null ? "camera bone under VisualRoot"
                : FindChildRecursive(visualRoot, "facelight") == null ? "facelight bone under VisualRoot"
                : scanNode == null || scanNode.GetComponent<ScanNodeProperties>() == null ? "ScanNode child with ScanNodeProperties"
                : detect == null ? "Collision child with EnemyAICollisionDetect"
                : body == null || !body.isTrigger ? "trigger BoxCollider on Collision"
                : null;
            string problem = missing != null ? "required part missing: " + missing
                : FindChildRecursive(prefab.transform, "MapDot") != null ? "a MapDot child is not allowed: a radar dot shows it to the whole crew"
                : solid != null ? $"non-trigger collider on {solid.name} is not allowed: it is not solid and never blocks a player"
                : null;
            if (problem != null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: {problem}.");
                return null;
            }

            // It starts unseen and unscannable on every machine; only the target's machine turns them on.
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                renderers[i].enabled = false;
            Collider scanCollider = scanNode.GetComponent<Collider>();
            if (scanCollider != null)
                scanCollider.enabled = false;

            AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + "." + PrefabName, Log);
            ScanNodeRepair.SetMaxRange(prefab, ScanRange.Indoor);

            BoiledOneAI ai = GetOrAddComponent<BoiledOneAI>(prefab);
            // Closes and holds shut doors around the haunted player.
            GetOrAddComponent<BoiledOneDoors>(prefab);
            // The target's screen and sound effects that BoiledOneExhaustion plays.
            GetOrAddComponent<BoiledOneScreen>(prefab);
            GetOrAddComponent<BoiledOneExhaustion>(prefab);
            GetOrAddComponent<BoiledOneKill>(prefab);
            // No NetworkTransform: send vanilla position updates often enough to avoid lurches.
            ai.updatePositionThreshold = 0.3f;
            ai.creatureAnimator = animator;
            ai.eye = head;

            // The top of the body trigger, in root space.
            float height = prefab.transform.InverseTransformPoint(
                body.transform.TransformPoint(body.center + 0.5f * body.size.y * Vector3.up)).y;
            NavMeshAgent agent = GetOrAddComponent<NavMeshAgent>(prefab);
            agent.radius = 0.5f;
            agent.height = height;
            agent.baseOffset = 0f;
            // It never walks or turns, and is not solid, so it steers around nothing.
            agent.speed = 0f;
            agent.angularSpeed = 0f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            ai.agent = agent;

            ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", new Vector3(0f, 0.5f * height, 0f));
            ai.creatureVoice = GetOrCreateAudioSource(head, "CreatureVoice", Vector3.zero);

            detect.mainScript = ai;
            return ai;
        }

        private static EnemyType CreateEnemyType(GameObject prefab)
        {
            EnemyType enemyType = ScriptableObject.CreateInstance<EnemyType>();
            enemyType.enemyName = EnemyName;
            enemyType.enemyPrefab = prefab;
            enemyType.PowerLevel = ModConfig.PowerLevel.Value;
            enemyType.DiversityPowerLevel = 1;
            enemyType.MaxCount = Mathf.Max(1, ModConfig.MaxCount.Value);
            enemyType.spawnInGroupsOf = 1;
            // Nothing kills, removes or stuns it: vanilla's kill, destroy and stun paths all return on
            // these. With hitBodySFX null as well, no base stun, hit or death one-shot ever plays, so
            // none needs a clip.
            enemyType.canDie = false;
            enemyType.canBeStunned = false;
            enemyType.canBeDestroyed = false;
            // Never 0: base Update divides the stun timer by it.
            enemyType.stunTimeMultiplier = 1f;
            enemyType.stunGameDifficultyMultiplier = 1f;
            enemyType.destroyOnDeath = false;
            enemyType.doorSpeedMultiplier = 1.15f;
            enemyType.isOutsideEnemy = false;
            enemyType.isDaytimeEnemy = false;
            // Not solid, so it never pushes a player (vanilla pushes players near any layer 19 EnemyAICollisionDetect).
            enemyType.pushPlayerDistance = 0f;
            enemyType.pushPlayerForce = 0f;
            enemyType.normalizedTimeInDayToLeave = 1f;
            enemyType.probabilityCurve = AnimationCurve.Constant(0f, 1f, 1f);
            enemyType.numberSpawnedFalloff = AnimationCurve.Linear(0f, 1f, 1f, 0.25f);
            enemyType.useNumberSpawnedFalloff = true;
            // Its 2.7 m height; DawnLib derives the size tag from this.
            enemyType.EnemySize = EnemySize.Giant;
            enemyType.disableAnimatorWhenFar = false;
            enemyType.SizeLimit = NavSizeLimit.NoLimit;
            return enemyType;
        }
    }
}

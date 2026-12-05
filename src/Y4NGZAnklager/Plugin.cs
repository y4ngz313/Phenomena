using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using Dawn;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using static Y4NGZMonsters.Shared.PrefabPrep;

namespace Y4NGZAnklager
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency(DawnLib.PLUGIN_GUID, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string NetworkHashKey = "Anklager";
        internal const string EnemyName = "Anklager";
        internal const string DawnNamespace = "y4ngz_monsters";
        internal const string DawnEnemyKey = "anklager";
        internal const string TerminalKeyword = "anklager";

        private static readonly HashSet<string> LoggedOnce = new HashSet<string>(StringComparer.Ordinal);

        internal static ManualLogSource Log;
        internal static AnklagerConfig ModConfig;
        internal static GameObject AnklagerPrefab;
        internal static EnemyType AnklagerEnemyType;
        internal static AnklagerSpawnWeights SpawnWeights;

        private void Awake()
        {
            Log = Logger;

            try
            {
                PluginBoot.InitializeNetcodeRpcs(typeof(Plugin).Assembly, Log);
                ModConfig = new AnklagerConfig(Config);

                // Without the bundle nothing is registered: the loader logs one line and the game runs on without the creature.
                if (!AnklagerAssets.LoadBundle())
                    return;

                // A missing root prefab is logged by the lookup.
                AnklagerPrefab = AnklagerAssets.RootPrefab();
                if (AnklagerPrefab == null)
                    return;

                AnklagerAI ai = PreparePrefab(AnklagerPrefab);
                if (ai == null)
                    return;

                AnklagerEnemyType = CreateEnemyType(AnklagerPrefab);
                ai.enemyType = AnklagerEnemyType;
                // Vanilla stun and death one-shots play without null checks; the Anklager plays its own sounds.
                CreatureSfx.Apply(AnklagerEnemyType, ai);
                AnklagerSeams.Install();
                RegisterWithDawn();
                var harmony = new Harmony(PluginInfo.PLUGIN_GUID);
                Patches.AnklagerRoundResets.Register();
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

        /// <summary>Logs <paramref name="message"/> as an error the first time <paramref name="key"/> is reported.</summary>
        internal static void ErrorOnce(string key, string message)
        {
            if (LoggedOnce.Add(key))
                Log?.LogError(message);
        }

        private static void RegisterWithDawn()
        {
            // Enabled gates only the spawn weight. Registration runs on every install so
            // host and clients agree on the network prefab list and bestiary ids.
            SpawnWeights = new AnklagerSpawnWeights(
                () => ModConfig.Enabled.Value ? ModConfig.SpawnWeightMultiplier.Value : 0f,
                () => ModConfig.MoonWeightOverrides.Value,
                message => Log.LogWarning(message));

            DawnLib.RegisterNetworkPrefab(AnklagerPrefab);
            DawnLib.DefineEnemy(
                NamespacedKey<DawnEnemyInfo>.From(DawnNamespace, DawnEnemyKey),
                AnklagerEnemyType,
                builder =>
                {
                    builder
                        .DefineInside(location =>
                            location.SetWeights(table =>
                                table.SetGlobalWeight(SpawnWeights)))
                        .CreateBestiaryNode(AnklagerBestiary.Text)
                        .CreateNameKeyword(TerminalKeyword)
                        // It attacks nobody who has done no wrong; DawnLib adds Large from EnemySize.
                        // AlarmImmune: a Harmonic alarm would overwrite the destination its behaviour set.
                        .AddTags(new[] { Tags.Neutral, Tags.Biped, AnomalyTags.AlarmImmune });
                });
        }

        /// <summary>
        /// Checks the bundle's prefab against the names in <see cref="AnklagerBundleNames"/>, then adds, once on the
        /// prefab, the parts the bundle does not ship: NetworkObject, AnklagerAI, NavMeshAgent, the two audio
        /// sources, the radar dot and the collision hook. Returns null, after logging the missing part, when the
        /// prefab does not match.
        /// </summary>
        private static AnklagerAI PreparePrefab(GameObject prefab)
        {
            Transform visualRoot = prefab.transform.Find(AnklagerBundleNames.VisualRoot);
            Animator animator = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            Transform eyes = FindChildRecursive(visualRoot, AnklagerBundleNames.EyesAttachment);
            Transform scanNode = prefab.transform.Find(AnklagerBundleNames.ScanNode);
            Transform collision = prefab.transform.Find(AnklagerBundleNames.Collision);
            EnemyAICollisionDetect detect = collision != null ? collision.GetComponent<EnemyAICollisionDetect>() : null;
            BoxCollider body = collision != null ? collision.GetComponent<BoxCollider>() : null;

            string missing = visualRoot == null ? AnklagerBundleNames.VisualRoot + " child"
                : animator == null ? "Animator under " + AnklagerBundleNames.VisualRoot
                : FindChildRecursive(visualRoot, AnklagerBundleNames.HeadBone) == null ? AnklagerBundleNames.HeadBone + " bone"
                : FindChildRecursive(visualRoot, AnklagerBundleNames.EyeBone) == null ? AnklagerBundleNames.EyeBone + " bone"
                : eyes == null ? AnklagerBundleNames.EyesAttachment + " attachment"
                : FindChildRecursive(visualRoot, AnklagerBundleNames.HeadGlowAttachment) == null ? AnklagerBundleNames.HeadGlowAttachment + " attachment"
                : scanNode == null || scanNode.GetComponent<ScanNodeProperties>() == null ? AnklagerBundleNames.ScanNode + " child with ScanNodeProperties"
                : detect == null ? AnklagerBundleNames.Collision + " child with EnemyAICollisionDetect"
                : body == null || !body.isTrigger ? "trigger BoxCollider on " + AnklagerBundleNames.Collision
                : null;
            if (missing != null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {AnklagerBundleNames.BundleFileName}: required part missing: {missing}. The Anklager is not registered.");
                return null;
            }

            AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + "." + NetworkHashKey, Log);
            ScanNodeRepair.SetMaxRange(prefab, ScanRange.Indoor);
            // The bundle authors no radar dot.
            RadarDot.AddTo(prefab, Log);

            AnklagerAI ai = GetOrAddComponent<AnklagerAI>(prefab);
            // No NetworkTransform: send vanilla position updates often enough to avoid lurches.
            ai.updatePositionThreshold = 0.3f;
            ai.creatureAnimator = animator;
            ai.eye = eyes;

            // The top of the body trigger, in root space.
            float height = prefab.transform.InverseTransformPoint(
                body.transform.TransformPoint(body.center + 0.5f * body.size.y * Vector3.up)).y;
            NavMeshAgent agent = GetOrAddComponent<NavMeshAgent>(prefab);
            agent.radius = 0.5f;
            agent.height = height;
            agent.baseOffset = 0f;
            // Stands still until a behaviour sets a speed.
            agent.speed = 0f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            ai.agent = agent;

            Vector3 middle = new Vector3(0f, 0.5f * height, 0f);
            ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", middle);
            ai.creatureVoice = GetOrCreateAudioSource(prefab.transform, "CreatureVoice", middle);

            detect.mainScript = ai;
            // Vanilla door locks, pit kill triggers, bridges, vehicles, elevator triggers and other enemies find an
            // enemy by this tag on the collider's own object before they look for EnemyAICollisionDetect.
            TrySetTag(collision.gameObject, "Enemy", Log);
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
            // Nothing kills it: vanilla's kill path returns on canDie, and its own KillEnemy does nothing.
            enemyType.canDie = false;
            // Nothing stuns it: stun grenades, zap guns and flashes test canBeStunned before they call the AI.
            enemyType.canBeStunned = false;
            // Nothing removes it: vanilla's destroying kills (the pit, the Old Bird's stomp) test canBeDestroyed.
            enemyType.canBeDestroyed = false;
            // It never dies, so there is no death to destroy it on.
            enemyType.destroyOnDeath = false;
            // Never 0: base Update divides the stun timer by it.
            enemyType.stunTimeMultiplier = 1f;
            enemyType.stunGameDifficultyMultiplier = 1f;
            enemyType.doorSpeedMultiplier = 1.15f;
            // It spawns inside; it follows the accused outside by teleport.
            enemyType.isOutsideEnemy = false;
            enemyType.isDaytimeEnemy = false;
            // It harms nobody by touch, so it never pushes a player (vanilla pushes players near any layer 19 EnemyAICollisionDetect).
            enemyType.pushPlayerDistance = 0f;
            enemyType.pushPlayerForce = 0f;
            enemyType.normalizedTimeInDayToLeave = 1f;
            enemyType.probabilityCurve = AnimationCurve.Constant(0f, 1f, 1f);
            enemyType.numberSpawnedFalloff = AnimationCurve.Linear(0f, 1f, 1f, 0.25f);
            enemyType.useNumberSpawnedFalloff = true;
            // About 1.3 player heights; DawnLib derives the size tag from this.
            enemyType.EnemySize = EnemySize.Giant;
            enemyType.disableAnimatorWhenFar = false;
            enemyType.SizeLimit = NavSizeLimit.NoLimit;
            return enemyType;
        }
    }
}

using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The Anklager. The host owns every decision: its brain picks a behaviour and the host publishes one snapshot
    /// that every machine draws from. It cannot be hurt, stunned or killed. This file holds every override and
    /// Unity message; the parts implement the hooks of <c>AnklagerAI.Hooks.cs</c> in their own files.
    /// </summary>
    public sealed partial class AnklagerAI : EnemyAI
    {
        /// <summary>The name this assembly's parts hold a player's input lock under.</summary>
        internal const string InputLockHolder = "Y4NGZAnklager";

        private static readonly List<AnklagerAI> LiveList = new List<AnklagerAI>();

        private readonly ServerOwnershipGuard _ownership = new ServerOwnershipGuard();
        private bool _started;
        private bool _spawned;
        private bool _live;
        private bool _shutDown;

        /// <summary>Every spawned Anklager on this machine.</summary>
        internal static IReadOnlyList<AnklagerAI> Live => LiveList;

        /// <summary>The sight origin.</summary>
        internal Transform Eyes { get; private set; }

        /// <summary>The blast origin and the place of the head's light.</summary>
        internal Transform HeadGlow { get; private set; }

        internal Transform HeadBone { get; private set; }

        internal Transform EyeBone { get; private set; }

        /// <summary>Round boundary: forgets Anklagers that are gone without a despawn.</summary>
        internal static void ResetRoundState() => LiveList.RemoveAll(ai => ai == null || !ai.IsSpawned);

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!LiveList.Contains(this))
                LiveList.Add(this);
            _spawned = true;
            // A client has the host's snapshot from the spawn message already.
            _shown = _snapshot.Value;
            if (IsServer)
                HostCreateBrain();
            RaiseNetworkSpawn();
            GoLive();
        }

        public override void Start()
        {
            // The component is added to the prefab at load, so nothing ever serialized this field; vanilla's Update reads it on a client.
            if (currentSearch == null)
                currentSearch = new AISearchRoutine();
            base.Start();
            Transform visual = transform.Find(AnklagerBundleNames.VisualRoot);
            HeadBone = PrefabPrep.FindChildRecursive(visual, AnklagerBundleNames.HeadBone);
            EyeBone = PrefabPrep.FindChildRecursive(visual, AnklagerBundleNames.EyeBone);
            Eyes = PrefabPrep.FindChildRecursive(visual, AnklagerBundleNames.EyesAttachment);
            HeadGlow = PrefabPrep.FindChildRecursive(visual, AnklagerBundleNames.HeadGlowAttachment);
            // It stands still until a behaviour moves it.
            moveTowardsDestination = false;
            movingTowardsTargetPlayer = false;
            HostStop();
            _started = true;
            // The parts read the snapshot as it is now in their Start hooks; every later change reaches them as an event.
            if (_spawned)
                _shown = _snapshot.Value;
            RaiseStart();
            GoLive();
        }

        public override void Update()
        {
            _ownership.Ensure(this, Plugin.Log);
            base.Update();
            if (!_live)
                return;

            float dt = Time.deltaTime;
            if (IsServer)
                HostThink(dt);
            RaiseUpdate(dt);
            ShowSnapshot();
        }

        private void LateUpdate()
        {
            if (_live)
                RaiseLateUpdate();
        }

        public override void DoAIInterval()
        {
            base.DoAIInterval();
            if (IsServer && _live)
                RaiseAIInterval();
        }

        // It cannot be hurt, stunned or killed: every vanilla weapon, explosion, stun and kill path ends in one of
        // these four. A hit still reaches the parts, which count it as provocation. Vanilla despawns it at round end.
        public override void HitEnemy(int force = 1, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            if (_live)
                RaiseHit(force, playerWhoHit, hitID);
        }

        public override void HitFromExplosion(float distance)
        {
        }

        public override void SetEnemyStunned(bool setToStunned, float setToStunTime = 1f, PlayerControllerB setStunnedByPlayer = null)
        {
        }

        public override void KillEnemy(bool destroy = false)
        {
        }

        public override void OnNetworkDespawn()
        {
            Shutdown();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            Shutdown();
            base.OnDestroy();
        }

        /// <summary>The host's agent stops where it is.</summary>
        internal void HostStop()
        {
            if (!IsServer || agent == null)
                return;

            agent.speed = 0f;
            if (agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.isStopped = true;
        }

        /// <summary>The frame hooks, the hit hook and the snapshot hook run from here on: spawned, and vanilla Start has run.</summary>
        private void GoLive()
        {
            if (_live || !_spawned || !_started || _shutDown)
                return;

            _live = true;
            AnklagerSnapshot current = _snapshot.Value;
            if (current.Clip != AnklagerClip.Locomotion)
                ShowClip(current.Clip, current.ClipSpeed);
        }

        /// <summary>Runs once, at despawn or destroy, whichever comes first.</summary>
        private void Shutdown()
        {
            if (_shutDown)
                return;

            _shutDown = true;
            _live = false;
            HostDestroyBrain();
            if (_spawned)
                RaiseShutdown();
            LiveList.Remove(this);
        }
    }
}

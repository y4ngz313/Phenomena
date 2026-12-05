using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// Haunts one player at a time. The host runs <see cref="BoiledOneHauntLogic"/>, manifests the
    /// creature on escalation stage beats (with short apparition dwell windows and D25 exit vanish)
    /// and publishes one snapshot; each machine shows, scans and hears the creature only when its
    /// own player is the target and an apparition is manifested. It never walks and cannot be hurt,
    /// stunned or killed.
    /// </summary>
    public sealed partial class BoiledOneAI : EnemyAI, IBoiledOneHaunt
    {
        private static readonly List<BoiledOneAI> Live = new List<BoiledOneAI>();

        private readonly NetworkVariable<BoiledOneHauntSnapshot> _snapshot = new NetworkVariable<BoiledOneHauntSnapshot>(
            new BoiledOneHauntSnapshot { State = new BoiledOneHauntState { TargetSlot = -1 } },
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);
        private readonly ServerOwnershipGuard _ownership = new ServerOwnershipGuard();
        private readonly System.Random _random = new System.Random();
        private BoiledOneHauntLogic _logic;
        private BoiledOneExhaustion _exhaustion;
        private BoiledOneScreen _screen;
        private BoiledOneHauntPlayer[] _players;
        private BoiledOneHauntState _state = new BoiledOneHauntState { TargetSlot = -1 };
        private PlayerControllerB _target;
        private bool _started;
        private bool _firstApply = true;

        public event Action StateChanged;

        public BoiledOnePhase Phase => _state.Phase;

        public PlayerControllerB Target => _target;

        public bool TargetInShip => _state.TargetInShip;

        public bool IsLocalTarget
        {
            get
            {
                GameNetworkManager game = GameNetworkManager.Instance;
                return _target != null && game != null && _target == game.localPlayerController;
            }
        }

        public bool IsPresent => _state.IsPresent;

        public BoiledOneKillTrigger KillTrigger => _state.KillTrigger;

        internal ushort CurrentPlacement => _state.Placement;

        /// <summary>Round boundary: forgets creatures that are gone without a despawn.</summary>
        internal static void ResetRoundState() => Live.RemoveAll(ai => ai == null || !ai.IsSpawned);

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            Live.Add(this);
            _snapshot.OnValueChanged += OnSnapshotChanged;
            if (IsServer)
                _logic = new BoiledOneHauntLogic(NetworkManager.ServerTime.Time);
            _firstApply = true;
            if (_started)
                ApplySnapshot(_snapshot.Value);
        }

        public override void Start()
        {
            base.Start();
            _exhaustion = GetComponent<BoiledOneExhaustion>();
            _screen = GetComponent<BoiledOneScreen>();
            // Hidden layer and renderers off; base.Start has filled the renderer arrays.
            ApplyMeshVisibility();
            moveTowardsDestination = false;
            movingTowardsTargetPlayer = false;
            agent.updateRotation = false;
            // The lowest priority: the host's other agents ignore it instead of steering around something unseen.
            agent.avoidancePriority = 99;
            if (agent.enabled && agent.isOnNavMesh)
                agent.isStopped = true;
            _scanCollider = transform.Find("ScanNode").GetComponent<Collider>();
            _eyeHeight = eye.position.y - transform.position.y;
            // Off on every machine: an unseen creature must not take melee hits, open the doors it stands
            // at or trip the ship's triggers. Nothing else on it is solid, so nobody collides with it.
            transform.Find("Collision").GetComponent<Collider>().enabled = false;
            _started = true;
            if (IsSpawned)
                ApplySnapshot(_snapshot.Value);
        }

        public override void Update()
        {
            _ownership.Ensure(this, Plugin.Log);
            base.Update();
            // It never walks, so a client keeps it on the snapshot's spot; vanilla's non-owner Update would
            // otherwise carry it with the mineshaft elevator car while the host's copy stays.
            if (!IsServer && _state.Placed)
                serverPosition = transform.position = _snapshot.Value.Position;
            TickHost();
            UpdatePresentation();
        }

        // It never walks and its position travels in the snapshot, so no destination is set and vanilla's
        // position sync stays off.
        public override void DoAIInterval()
        {
        }

        public override void OnNetworkDespawn()
        {
            _snapshot.OnValueChanged -= OnSnapshotChanged;
            Live.Remove(this);
            _logic = null;
            bool hadTarget = _state.TargetSlot >= 0;
            _state = new BoiledOneHauntState { TargetSlot = -1 };
            _target = null;
            if (_screen != null)
                _screen.ClearVanishMeshLatch();
            UpdatePresentation();
            RefreshAudio();
            if (hadTarget)
                StateChanged?.Invoke();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            _snapshot.OnValueChanged -= OnSnapshotChanged;
            Live.Remove(this);
            base.OnDestroy();
        }

        public bool TryBeginKill(BoiledOneKillTrigger trigger)
        {
            if (!IsServer || !IsSpawned || _logic == null)
                return false;

            int playerCount = FillPlayers(StartOfRound.Instance);
            if (!_logic.TryBeginKill(NetworkManager.ServerTime.Time, _players, playerCount, ReadSettings(), trigger))
                return false;

            Plugin.Log.LogInfo($"[BoiledOne] Kill begins on player {_logic.State.TargetSlot} ({trigger}).");
            Commit();
            return true;
        }

        public void EndKill()
        {
            if (!IsServer || !IsSpawned || _logic == null)
                return;

            int playerCount = FillPlayers(StartOfRound.Instance);
            if (_logic.EndKill(NetworkManager.ServerTime.Time, _players, playerCount, ReadSettings(), _random))
                Commit();
        }

        /// <summary>
        /// Host only: places Boiled One at a medium visible spot (6-12 m) for Stage 2's brief
        /// sighting with look-accelerated vanish, then commits the snapshot immediately.
        /// </summary>
        internal bool TriggerStage2Sighting(PlayerControllerB target, float dwellSeconds)
        {
            StartOfRound round = StartOfRound.Instance;
            if (!IsServer || !IsSpawned || _logic == null || round == null || target == null)
                return false;
            if (_logic.State.Phase != BoiledOnePhase.Haunting || _logic.State.TargetInShip)
                return false;

            if (!TryPlaceForStage2Sighting(round, target, _logic.State.TargetSlot))
                return false;

            double now = NetworkManager.ServerTime.Time;
            _logic.NoteManifested(now, dwellSeconds, instantPlacement: true, allowLookAcceleration: true);
            Commit();
            return true;
        }

        /// <summary>
        /// Host only: aligns the creature ahead of <paramref name="target"/>'s eye direction for a
        /// Stage 3 nightmare flash (preferring inside <paramref name="roomTileIndex"/> when non-negative).
        /// Call <see cref="CommitStage3Nightmare"/> right after when placed to start the dwell and commit.
        /// </summary>
        internal bool TryNightmareFlashPlacement(PlayerControllerB target, int roomTileIndex)
        {
            StartOfRound round = StartOfRound.Instance;
            if (!IsServer || !IsSpawned || _logic == null || round == null || target == null)
                return false;
            if (_logic.State.Phase != BoiledOnePhase.Haunting || _logic.State.TargetInShip)
                return false;

            return TryPlaceForNightmareFlash(round, target, _logic.State.TargetSlot, roomTileIndex);
        }

        /// <summary>
        /// Host only: starts Stage 3's short apparition dwell (decoupled from room door hold) and
        /// commits the snapshot immediately so it travels ahead of or alongside the effects RPC.
        /// </summary>
        internal void CommitStage3Nightmare(double now, float dwellSeconds)
        {
            if (!IsServer || !IsSpawned || _logic == null)
                return;

            _logic.NoteManifested(now, dwellSeconds, instantPlacement: true, allowLookAcceleration: false);
            Commit();
        }

        /// <summary>
        /// Host only: manifests Boiled One ahead of <paramref name="target"/> for Stage 4 execution
        /// reckoning with a bounded safety dwell so an interrupted execution never stays parked. When
        /// <paramref name="allowFallback"/> is true, falls back to nearby outside-ship ground so
        /// Stage 4 execution never stalls in a cramped corner.
        /// </summary>
        internal bool TryStage4ReckoningPlacement(PlayerControllerB target, bool allowFallback)
        {
            StartOfRound round = StartOfRound.Instance;
            if (!IsServer || !IsSpawned || _logic == null || round == null || target == null)
                return false;
            if (_logic.State.Phase != BoiledOnePhase.Haunting || _logic.State.TargetInShip)
                return false;

            if (!TryPlaceForStage4Execution(round, target, _logic.State.TargetSlot, allowFallback))
                return false;

            double now = NetworkManager.ServerTime.Time;
            _logic.NoteManifested(now, BoiledOneHauntTuning.Stage4ReckoningSafetyDwellSeconds,
                instantPlacement: true, allowLookAcceleration: false);
            Commit();
            return true;
        }

        /// <summary>
        /// Host only: immediately dismisses any active manifestation during Haunting (for example
        /// when KillEnabled is turned off during Stage 4 reckoning, or before retrying a fresh
        /// Stage 4 placement over a stale Stage 3 dwell).
        /// </summary>
        internal void DismissManifestation()
        {
            if (!IsServer || !IsSpawned || _logic == null)
                return;

            _logic.DismissManifestation();
            Commit();
        }

        // It cannot be hurt, stunned or killed: every vanilla weapon, explosion, stun and kill path ends in
        // one of these four. Vanilla still despawns it at round end.
        public override void HitEnemy(int force = 1, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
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

        /// <summary>Host, every frame: feeds the haunt/dwell logic, checks Stage 2 direct look, fires vanish blink, turns, publishes.</summary>
        private void TickHost()
        {
            StartOfRound round = StartOfRound.Instance;
            if (!IsServer || !IsSpawned || _logic == null || round == null)
                return;

            int playerCount = FillPlayers(round);
            BoiledOneHauntSettings settings = ReadSettings();
            double now = NetworkManager.ServerTime.Time;
            _logic.Tick(now, _players, playerCount, settings, _random);

            int slot = _logic.State.TargetSlot;
            PlayerControllerB target = VictimRpc.FromSlot(slot);
            if (target != null)
            {
                if (_logic.WantsLookCheck && IsTargetLookingDirectlyAtMe(round, target))
                    _logic.NoteVictimLooked(now);
                if (_logic.ConsumeVanishBlinkDue() && _exhaustion != null)
                    _exhaustion.NotifyVanishBlink(target);
                TurnTowards(round, target);
            }
            else
            {
                _logic.ConsumeVanishBlinkDue();
            }

            Commit();
        }

        /// <summary>Fills the host's player facts from the round's slots and returns how many it filled.</summary>
        private int FillPlayers(StartOfRound round)
        {
            if (round == null)
                return 0;

            PlayerControllerB[] scripts = round.allPlayerScripts;
            if (_players == null)
                _players = new BoiledOneHauntPlayer[scripts.Length];
            int count = Math.Min(scripts.Length, _players.Length);
            for (int i = 0; i < count; i++)
            {
                PlayerControllerB player = scripts[i];
                // A player who left reads neither controlled nor dead.
                _players[i].Alive = player != null && player.isPlayerControlled && !player.isPlayerDead;
                _players[i].InShip = player != null && player.isInHangarShipRoom;
                _players[i].HauntedByOther = IsHauntedByOther(i);
            }

            return count;
        }

        private bool IsHauntedByOther(int slot)
        {
            for (int i = 0; i < Live.Count; i++)
            {
                BoiledOneAI other = Live[i];
                if (other == this || other == null || other._logic == null)
                    continue;

                BoiledOneHauntState state = other._logic.State;
                if (state.TargetSlot == slot && (state.Phase == BoiledOnePhase.Haunting || state.Phase == BoiledOnePhase.Killing))
                    return true;
            }

            return false;
        }

        private static BoiledOneHauntSettings ReadSettings()
        {
            BoiledOneConfig config = Plugin.ModConfig;
            return new BoiledOneHauntSettings
            {
                KillEnabled = config.KillEnabled.Value,
                CountdownEnabled = config.CountdownEnabled.Value,
                CountdownSeconds = config.CountdownSeconds.Value,
                RestSeconds = config.RestSeconds.Value,
                ApparitionDwellSeconds = config.ApparitionDwellSeconds.Value,
            };
        }

        /// <summary>Host only: publishes the logic's state with the last placement when either changed.</summary>
        private void Commit()
        {
            BoiledOneHauntSnapshot next = new BoiledOneHauntSnapshot
            {
                State = _logic.State,
                Position = _placedPosition,
                Yaw = _placedYaw,
            };
            if (!next.Equals(_snapshot.Value))
                _snapshot.Value = next;
        }
    }
}

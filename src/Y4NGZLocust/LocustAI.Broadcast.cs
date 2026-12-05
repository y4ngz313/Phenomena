using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZLocust.Broadcast;
using Y4NGZLocust.Emergence;

namespace Y4NGZLocust
{
    // The broadcast: The Locust spawns hidden and inert, the server places up to FacilityTvCount (default 3)
    // local TVs in distinct interior rooms through Y4NGZCore, and one starts On while the rest start Off.
    // Players have unlimited switch-offs; while all TVs are Off, shared charge pauses/decays and facility
    // emergence never triggers, while The Locust periodically wakes another Off TV. One NetworkVariable carries
    // all TV slots and shared state, so late joiners need no RPC.
    public sealed partial class LocustAI
    {
        private const float WatchIntervalSeconds = 0.2f;
        private const int WatchRangeMeters = 20;
        private const float WatchPointDepth = 0.05f;
        private const float SwitchOffReachMeters = 6f;
        private const float ChargePublishStep = 0.01f;

        private readonly NetworkVariable<BroadcastSnapshot> _broadcast = new NetworkVariable<BroadcastSnapshot>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Renderer[] _bodyRenderers;
        private Collider[] _bodyColliders;
        // Each cached collider's enabled state at spawn, before any hiding; showing restores it.
        private bool[] _bodyCollidersEnabled;
        private readonly LocustTvView[] _tvs = new LocustTvView[BroadcastSettings.MaxTvSlots];
        private bool _warnedClientManifest;

        // Server only.
        private BroadcastSettings _broadcastSettings;
        private TvPlacementJob _placement;
        private BroadcastState _broadcastState;
        private float _publishedCharge;
        private readonly Vector3[] _tvWatchPoints = new Vector3[BroadcastSettings.MaxTvSlots];
        private readonly Vector3[] _tvForwards = new Vector3[BroadcastSettings.MaxTvSlots];
        private float _watchTimer;
        private int _watchedMask;

        private double BroadcastNow => NetworkManager != null ? NetworkManager.ServerTime.Time : Time.timeAsDouble;

        // True until the server has placed the facility TVs; read on every machine (EntranceActivityPatch).
        internal bool BroadcastUnplaced => _broadcast.Value.CurrentPhase == BroadcastPhase.Unplaced;

        /// <summary>
        /// Shows or hides The Locust on every machine, late joiners included: its renderers (body and map
        /// dot), its colliders (body, contact trigger and scan node) and, on the server, its agent. Server
        /// only; a client call warns once and does nothing.
        /// </summary>
        internal void SetManifested(bool shown)
        {
            if (!IsServer)
            {
                if (!_warnedClientManifest)
                {
                    _warnedClientManifest = true;
                    Plugin.Log.LogWarning("Locust: SetManifested is server only; ignored on this client.");
                }

                return;
            }

            BroadcastSnapshot snapshot = _broadcast.Value;
            snapshot.Manifested = shown;
            _broadcast.Value = snapshot;
        }

        partial void BroadcastNetworkSpawn()
        {
            _bodyRenderers = GetComponentsInChildren<Renderer>(true);
            _bodyColliders = GetComponentsInChildren<Collider>(true);
            _bodyCollidersEnabled = new bool[_bodyColliders.Length];
            for (int i = 0; i < _bodyColliders.Length; i++)
                _bodyCollidersEnabled[i] = _bodyColliders[i].enabled;
            _broadcast.OnValueChanged += OnBroadcastChanged;
            if (IsServer && _broadcast.Value.CurrentPhase == BroadcastPhase.Unplaced && Plugin.LocustTvPrefab != null)
            {
                LocustConfig config = Plugin.ModConfig;
                _broadcastSettings = BroadcastSettings.Create(
                    config.FacilityTvCount.Value,
                    config.EmergeSeconds.Value,
                    config.WatchedMultiplier.Value,
                    config.ReactivationMinSeconds.Value,
                    config.ReactivationMaxSeconds.Value,
                    config.OffChargeDecayPerSecond.Value);
                // A pick spawns The Locust at the vent's floor node, a tile placement does not prefer;
                // any other spawn prefers the tile it spawned on for its first TV.
                _placement = new TvPlacementJob(
                    transform.position,
                    LocustPickInterception.TakeSpawningPick(),
                    _broadcastSettings.FacilityTvCount);
            }

            ApplyManifested(_broadcast.Value.Manifested);
            EnsureTvs(_broadcast.Value);
        }

        partial void BroadcastStart()
        {
            ApplyManifested(_broadcast.Value.Manifested);
        }

        partial void BroadcastUpdate()
        {
            double now = BroadcastNow;
            if (IsServer && IsSpawned && !isEnemyDead && !TickBroadcastServer(now))
                return;

            BroadcastSnapshot snapshot = _broadcast.Value;
            EmergenceSnapshot emergence = _emergence.Value;
            bool facilityEmerging = snapshot.CurrentPhase == BroadcastPhase.Ready
                || (emergence.CurrentStage == EmergenceStage.Climbing && snapshot.EmergeTvIndex != BroadcastSnapshot.NoTvIndex);
            int count = Math.Min((int)snapshot.TvCount, BroadcastSettings.MaxTvSlots);
            for (int i = 0; i < count; i++)
            {
                LocustTvView tv = _tvs[i];
                if (tv != null)
                {
                    bool isEmerging = facilityEmerging && snapshot.EmergeTvIndex == i;
                    tv.Tick(snapshot.GetSlot(i), snapshot.Charge, isEmerging, snapshot.Manifested, now);
                }
            }
        }

        partial void BroadcastNetworkDespawn()
        {
            ReleaseBroadcast();
        }

        partial void BroadcastDestroy()
        {
            ReleaseBroadcast();
        }

        // False once The Locust has been despawned.
        private bool TickBroadcastServer(double now)
        {
            if (_broadcastState.Phase == BroadcastPhase.Unplaced)
            {
                // No job starts without a usable TV prefab, and The Locust never broadcasts invisibly.
                if (_placement == null)
                {
                    RemoveUnplaced($"no usable TV prefab {Plugin.TvPrefabPath}, removing The Locust");
                    return false;
                }

                TvPlacementStatus status = _placement.Tick(now);
                if (status == TvPlacementStatus.Placed)
                {
                    PlaceTvs(now);
                }
                else if (status == TvPlacementStatus.GaveUp)
                {
                    RemoveUnplaced($"no valid room, removing The Locust: {_placement.Summary}");
                    return false;
                }

                return true;
            }

            if (_broadcastState.Phase == BroadcastPhase.On || _broadcastState.Phase == BroadcastPhase.Off)
            {
                _watchTimer -= Time.deltaTime;
                if (_watchTimer <= 0f)
                {
                    _watchTimer = WatchIntervalSeconds;
                    _watchedMask = SampleWatchedMask();
                }
            }

            int wakeRoll = UnityEngine.Random.Range(0, BroadcastSettings.MaxTvSlots * 16);
            BroadcastState next = BroadcastRules.Advance(_broadcastState, now, Time.deltaTime, _watchedMask,
                _broadcastSettings, wakeRoll, NextReactivationDelay());
            bool stateChanged = BroadcastRules.AnyTvChanged(in _broadcastState, in next);
            if (stateChanged)
                LogBroadcastChange(_broadcastState, next, null);

            if (next.Phase == BroadcastPhase.Ready)
            {
                ShipDoorCancelFlashingForFacilityEmerge();
                next = BroadcastHandOver(in next, now);
            }
            else
            {
                next = ShipDoorDecide(in next, now);
            }

            bool publish = BroadcastRules.AnyTvChanged(in _broadcastState, in next)
                || Mathf.Abs(next.Charge - _publishedCharge) >= ChargePublishStep
                || TvScreenFlipbook.ChargeBucket(next.Charge) != TvScreenFlipbook.ChargeBucket(_publishedCharge);
            bool becameOn = next.Phase == BroadcastPhase.On && _broadcastState.Phase != BroadcastPhase.On;
            _broadcastState = next;
            if (becameOn)
                _watchTimer = 0f;
            if (publish)
                PublishBroadcast();
            return true;
        }

        // At full charge: The Locust comes out of the chosen On TV's screen (breaking that TV and darkening the rest).
        // Ready is never published.
        private BroadcastState BroadcastHandOver(in BroadcastState ready, double now)
        {
            BroadcastSnapshot snapshot = _broadcast.Value;
            int tvIndex = ready.EmergeTvIndex >= 0 && ready.EmergeTvIndex < snapshot.TvCount
                ? ready.EmergeTvIndex
                : BroadcastRules.PickFallbackTv(in ready);
            if (tvIndex >= 0 && tvIndex < snapshot.TvCount)
            {
                TvPose pose = snapshot.GetSlot(tvIndex).Pose;
                BeginEmergence(pose.Position, pose.Yaw, Vector3.zero, false);
            }

            BroadcastState broken = BroadcastRules.Break(ready, tvIndex, now);
            LogBroadcastChange(ready, broken, null);
            return broken;
        }

        private void PlaceTvs(double now)
        {
            IReadOnlyList<TvPose> poses = _placement.Poses;
            if (poses.Count == 0)
            {
                RemoveUnplaced($"no valid room, removing The Locust: {_placement.Summary}");
                return;
            }

            TvPose first = poses[0];
            if (!(agent != null && agent.enabled && agent.isOnNavMesh && agent.Warp(first.Position)))
                transform.position = first.Position;
            transform.rotation = Quaternion.Euler(0f, first.Yaw, 0f);
            // Sends the new position now (EnemyAI.cs:596-605); vanilla Update sends the yaw (:1800-1810).
            SyncPositionToClients();

            _watchTimer = 0f;
            _watchedMask = 0;
            BroadcastState begun = BroadcastRules.Begin(poses.Count, now, NextReactivationDelay(), _broadcastSettings);
            Plugin.Log.LogInfo($"Locust TVs placed: {_placement.Summary}");
            LogBroadcastChange(_broadcastState, begun, null);
            _broadcastState = begun;
            // Writing _broadcast triggers OnBroadcastChanged -> EnsureTvs on the server immediately.
            _broadcast.Value = _broadcast.Value.WithPoses(poses, in _broadcastState);
            _publishedCharge = _broadcastState.Charge;

            for (int i = 0; i < poses.Count; i++)
            {
                LocustTvView view = _tvs[i];
                _tvWatchPoints[i] = view != null
                    ? view.ScreenWorldPoint(WatchPointDepth)
                    : LocustTvView.GeometryScreenPoint(poses[i], WatchPointDepth);
                _tvForwards[i] = view != null
                    ? view.Forward
                    : Quaternion.Euler(0f, poses[i].Yaw, 0f) * Vector3.forward;
            }

            // The warp may have reset the agent; keep it as the snapshot says.
            ApplyManifested(_broadcast.Value.Manifested);
        }

        private double NextReactivationDelay()
        {
            if (_broadcastSettings == null)
                return BroadcastSettings.DefaultReactivationMinSeconds;

            return UnityEngine.Random.Range(
                _broadcastSettings.ReactivationMinSeconds,
                _broadcastSettings.ReactivationMaxSeconds);
        }

        private void RemoveUnplaced(string reason)
        {
            Plugin.Log.LogWarning($"Locust TV: {reason}");
            // Vanilla's MaxCount refusal (RoundManager.cs:2511) keeps it from being picked again this round.
            enemyType.numberSpawned = Mathf.Max(enemyType.numberSpawned, enemyType.MaxCount);
            // EnemyAI.OnDestroy gives its power back once (EnemyAI.cs:2078,2090-2113).
            NetworkObject.Despawn(true);
        }

        private int SampleWatchedMask()
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || _broadcastState.TvCount <= 0)
                return 0;

            int mask = 0;
            int tvCount = Math.Min(_broadcastState.TvCount, BroadcastSettings.MaxTvSlots);
            PlayerControllerB[] players = round.allPlayerScripts;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead || player.playerEye == null)
                    continue;

                Vector3 eye = player.playerEye.position;
                for (int tv = 0; tv < tvCount; tv++)
                {
                    if ((mask & (1 << tv)) != 0)
                        continue;

                    // In front of this TV's screen, then the vanilla sight check (PlayerControllerB.cs:8224-8233).
                    if (Vector3.Dot(_tvForwards[tv], eye - _tvWatchPoints[tv]) > 0f
                        && player.HasLineOfSightToPosition(_tvWatchPoints[tv], 45f, WatchRangeMeters))
                    {
                        mask |= 1 << tv;
                    }
                }
            }

            return mask;
        }

        private Vector3 TvScreenPoint(int tvIndex, float depthInFront)
        {
            if (tvIndex >= 0 && tvIndex < BroadcastSettings.MaxTvSlots)
            {
                LocustTvView view = _tvs[tvIndex];
                if (view != null)
                    return view.ScreenWorldPoint(depthInFront);

                BroadcastSnapshot snapshot = _broadcast.Value;
                if (tvIndex < snapshot.TvCount)
                    return LocustTvView.GeometryScreenPoint(snapshot.GetSlot(tvIndex).Pose, depthInFront);
            }

            return transform.position;
        }

        private void PublishBroadcast()
        {
            _broadcast.Value = _broadcast.Value.With(in _broadcastState);
            _publishedCharge = _broadcastState.Charge;
        }

        private void LogBroadcastChange(in BroadcastState from, in BroadcastState to, string byPlayer)
        {
            int onCount = to.CountInPhase(TvPhase.On);
            int offCount = to.CountInPhase(TvPhase.Off);
            Plugin.Log.LogInfo($"Locust broadcast: {from.Phase} -> {to.Phase} (tvs {to.TvCount}: {onCount} on, {offCount} off; "
                + $"switch-offs {to.SwitchOffs}, charge {to.Charge:0.00}"
                + (to.EmergeTvIndex >= 0 ? $", emerge #{to.EmergeTvIndex + 1}" : string.Empty)
                + ")" + (byPlayer != null ? $" by {byPlayer}" : string.Empty));
        }

        // Runs on the server too: the server's own writes raise OnValueChanged.
        private void OnBroadcastChanged(BroadcastSnapshot previous, BroadcastSnapshot current)
        {
            if (previous.Manifested != current.Manifested)
                ApplyManifested(current.Manifested);
            EnsureTvs(current);
        }

        private void EnsureTvs(in BroadcastSnapshot snapshot)
        {
            if (snapshot.CurrentPhase == BroadcastPhase.Unplaced)
                return;

            int count = Math.Min((int)snapshot.TvCount, BroadcastSettings.MaxTvSlots);
            for (int i = 0; i < count; i++)
            {
                TvSlotSnapshot slot = snapshot.GetSlot(i);
                if (_tvs[i] == null && slot.CurrentPhase != TvPhase.None)
                    _tvs[i] = LocustTvView.Create((byte)i, slot.Pose, RequestSwitchOff);
            }
        }

        // forceRenderingOff, because EnableEnemyMesh (EnemyAI.cs:2304-2343), which StartOfRound calls on
        // every enemy (StartOfRound.cs:4321-4344), never touches it.
        private void ApplyManifested(bool shown)
        {
            if (_bodyRenderers == null)
                return;

            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                if (_bodyRenderers[i] != null)
                    _bodyRenderers[i].forceRenderingOff = !shown;
            }

            for (int i = 0; i < _bodyColliders.Length; i++)
            {
                if (_bodyColliders[i] != null)
                    _bodyColliders[i].enabled = shown && _bodyCollidersEnabled[i];
            }

            if (IsServer && agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = !shown;

            if (!shown)
            {
                if (creatureSFX != null)
                    creatureSFX.Stop();
                if (creatureVoice != null)
                    creatureVoice.Stop();
            }
        }

        private void RequestSwitchOff(byte tvIndex)
        {
            if (IsSpawned)
                BroadcastSwitchOffServerRpc(tvIndex);
        }

        [ServerRpc(RequireOwnership = false)]
        private void BroadcastSwitchOffServerRpc(byte tvIndex, ServerRpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            PlayerControllerB player = SenderPlayer(sender);
            BroadcastSnapshot snapshot = _broadcast.Value;
            string refusal = player == null ? "no player for this client"
                : isEnemyDead ? "dead"
                : !player.isPlayerControlled || player.isPlayerDead || player.playerEye == null ? "player not alive"
                : snapshot.Manifested ? "The Locust is out"
                : tvIndex >= _broadcastState.TvCount || tvIndex >= snapshot.TvCount ? $"invalid tv index {tvIndex} (count {_broadcastState.TvCount})"
                : !BroadcastRules.CanSwitchOff(in _broadcastState, tvIndex) ? $"phase {_broadcastState.Phase}, tv #{tvIndex + 1} phase {_broadcastState.GetTvPhase(tvIndex)}"
                : Vector3.Distance(player.playerEye.position, TvScreenPoint(tvIndex, 0f)) > SwitchOffReachMeters ? "out of reach"
                : null;
            if (refusal != null)
            {
                Plugin.Log.LogDebug($"Locust TV switch-off refused for client {sender}: {refusal}.");
                return;
            }

            BroadcastState next = BroadcastRules.SwitchOff(_broadcastState, tvIndex, BroadcastNow, NextReactivationDelay(), _broadcastSettings);
            LogBroadcastChange(_broadcastState, next, $"{player.playerUsername} (TV #{tvIndex + 1})");
            _broadcastState = next;
            PublishBroadcast();
        }

        private static PlayerControllerB SenderPlayer(ulong clientId)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || !round.ClientPlayerList.TryGetValue(clientId, out int index)
                || index < 0 || index >= round.allPlayerScripts.Length)
            {
                return null;
            }

            return round.allPlayerScripts[index];
        }

        private void ReleaseBroadcast()
        {
            _broadcast.OnValueChanged -= OnBroadcastChanged;
            for (int i = 0; i < _tvs.Length; i++)
            {
                if (_tvs[i] != null)
                {
                    _tvs[i].Dispose();
                    _tvs[i] = null;
                }
            }

            if (_placement != null)
            {
                _placement.Dispose();
                _placement = null;
            }
        }
    }
}

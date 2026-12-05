using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    /// <summary>
    /// Per-Locust controller for needle-bone resolution, live socket velocity sampling, torso ragdoll
    /// pinning onto <c>ImpaleSocket</c> / <c>ImpaleSocket.L</c>, deferred-spawn retry, grab locking,
    /// ballistic release flinging, and gentle stun/abort drops.
    /// </summary>
    internal sealed class LocustRagdollImpale
    {
        // Verified against vanilla PlayerRagdoll.prefab & DeadBodyInfo.cs:
        // bodyParts[0] = spine.004 (head, tracked by victim death camera)
        // bodyParts[5] = spine.002 (chest/torso, vanilla universal pin limb)
        private const int TorsoBodyPartIndex = 5;
        internal const float MaxVictimVerifyDistanceSq = 100f; // 10 m tolerance; rejects ship-teleported players
        private const float LocalDeathCameraMinSeconds = 0.85f;
        private const float PostFlingMaxSyncSnapDistance = 8.0f;
        private const float PostFlingSnapThresholdMeters = 1.5f;
        private const float FlungRagdollMaxAngularVelocity = 7.0f;
        private const float FlungRagdollMaxDepenetrationVelocity = 5.0f;
        private const float FlungRagdollTumbleSpinSpeed = 4.5f;
        private const float SocketVelocitySmoothing = 0.55f;
        private const float FlingRpcGraceSeconds = 0.35f;

        private readonly Transform _locustRoot;
        private readonly LocustThrownCorpseTracker _thrownTracker = new LocustThrownCorpseTracker();

        // Cached bone/socket references (dropped on despawn/destroy).
        private bool _bonesSearched;
        private bool _bonesWarned;
        private Transform _needleR;
        private Transform _needleL;
        private Transform _socketR;
        private Transform _socketL;

        // Live socket velocity tracking during an active strike (sampled in LateUpdate after Animator).
        private Transform _sampledSocket;
        private Vector3 _lastSocketPos;
        private Vector3 _smoothedSocketVelocity;
        private bool _hasSampledSocketPos;
        private bool _hasSocketVelocity;

        // Active pin or pending pin (awaiting DeadBodyInfo spawn across 1-3 frames of netcode latency).
        private bool _pinActive;
        private int _pinSlot = -1;
        private ulong _pinExpectedClientId;
        private byte _pinAttackSeq;
        private byte _pinImpaleSeq;
        private Transform _pinSocket;
        private DeadBodyInfo _pinnedBody;
        private Rigidbody _pinnedTorso;
        private float _pinPendingDeadline;
        private bool _awaitingFlingRpc;
        private float _awaitingFlingDeadline;

        // Deferred fling when HuntRagdollFlingClientRpc arrives before KillPlayerClientRpc finishes spawning DeadBodyInfo
        // (possible on ImpaleSweep late-window contact where ReleaseSeconds is only 50-60 ms after ActiveHitEndSeconds).
        private bool _pendingFling;
        private int _pendingFlingSlot = -1;
        private ulong _pendingFlingClientId;
        private byte _pendingFlingAttackSeq;
        private byte _pendingFlingImpaleSeq;
        private Vector3 _pendingFlingReleasePos;
        private Vector3 _pendingFlingVelocity;
        private float _pendingFlingDeadline;

        // Separate deduplication slots:
        // - ClosedPin prevents stale snapshots from re-pinning after a gentle drop or fling.
        // - AppliedFling prevents duplicate HuntRagdollFlingClientRpc execution without letting an
        //   earlier gentle drop (e.g. lag spike or PostRelease state exit) swallow a valid fling RPC.
        private bool _hasClosedPinSeq;
        private byte _closedPinAttackSeq;
        private byte _closedPinImpaleSeq;
        private bool _hasAppliedFlingSeq;
        private byte _appliedFlingAttackSeq;
        private byte _appliedFlingImpaleSeq;

        internal LocustRagdollImpale(Transform locustRoot)
        {
            _locustRoot = locustRoot;
        }

        internal bool IsPinnedOrPending => _pinActive;
        internal int PinSlot => _pinActive ? _pinSlot : -1;
        internal byte PinAttackSeq => _pinAttackSeq;
        internal byte PinImpaleSeq => _pinImpaleSeq;
        internal bool HasSocketVelocity => _hasSocketVelocity;
        internal Vector3 SocketVelocity => _smoothedSocketVelocity;

        internal bool TryGetBladeSegment(in HuntAttackSpec spec, out Vector3 bladeBase, out Vector3 bladeTip)
        {
            EnsureBones();
            Transform needle = spec.UsesLeftNeedle ? _needleL : _needleR;
            if (needle == null)
            {
                bladeBase = Vector3.zero;
                bladeTip = Vector3.zero;
                return false;
            }

            bladeBase = needle.position;
            bladeTip = needle.TransformPoint(new Vector3(0f, HuntAttackCatalog.NeedleBladeLocalLength, 0f));
            return true;
        }

        internal Transform GetSocket(in HuntAttackSpec spec)
        {
            EnsureBones();
            return spec.UsesLeftNeedle ? _socketL : _socketR;
        }

        internal void ResetSocketVelocitySample()
        {
            _sampledSocket = null;
            _hasSampledSocketPos = false;
            _hasSocketVelocity = false;
            _smoothedSocketVelocity = Vector3.zero;
        }

        /// <summary>Called in LateUpdate (post-Animator) while an attack is active to track live socket velocity.</summary>
        internal void SampleSocketVelocity(in HuntAttackSpec spec, float deltaTime)
        {
            Transform socket = GetSocket(in spec);
            if (socket == null)
                return;

            Vector3 pos = socket.position;
            if (_sampledSocket != socket || !_hasSampledSocketPos)
            {
                _sampledSocket = socket;
                _lastSocketPos = pos;
                _hasSampledSocketPos = true;
                _hasSocketVelocity = false;
                _smoothedSocketVelocity = Vector3.zero;
                return;
            }

            if (deltaTime > 1e-4f && !float.IsNaN(deltaTime) && !float.IsInfinity(deltaTime))
            {
                Vector3 inst = (pos - _lastSocketPos) / deltaTime;
                if (IsFinite(inst))
                {
                    _smoothedSocketVelocity = _hasSocketVelocity
                        ? Vector3.Lerp(_smoothedSocketVelocity, inst, SocketVelocitySmoothing)
                        : inst;
                    _hasSocketVelocity = true;
                }
            }

            _lastSocketPos = pos;
        }

        /// <summary>Begins pinning <paramref name="slot"/>'s DeadBodyInfo onto the attack's socket on every peer.</summary>
        internal void BeginPin(int slot, in HuntAttackSpec spec, byte attackSeq, byte impaleSeq, float now, bool isServer)
        {
            if (slot < 0)
                return;
            if ((_hasClosedPinSeq && _closedPinAttackSeq == attackSeq && _closedPinImpaleSeq == impaleSeq)
                || (_hasAppliedFlingSeq && _appliedFlingAttackSeq == attackSeq && _appliedFlingImpaleSeq == impaleSeq))
            {
                return;
            }

            // If already pinning this exact (attackSeq, impaleSeq), keep going.
            if (_pinActive && _pinSlot == slot && _pinAttackSeq == attackSeq && _pinImpaleSeq == impaleSeq)
                return;

            // Release any prior stale pin safely before starting a new one.
            ReleaseGentleDrop();
            ClearPendingFling();

            Transform socket = GetSocket(in spec);
            if (socket == null)
                return;

            PlayerControllerB player = VictimRpc.FromSlot(slot);
            ulong expectedClientId = player != null ? player.actualClientId : 0UL;

            _pinActive = true;
            _pinSlot = slot;
            _pinExpectedClientId = expectedClientId;
            _pinAttackSeq = attackSeq;
            _pinImpaleSeq = impaleSeq;
            _pinSocket = socket;
            _pinnedBody = null;
            _pinnedTorso = null;
            _pinPendingDeadline = now + HuntAttackRules.MaxPendingBodyWaitSeconds;
            _awaitingFlingRpc = false;
            _awaitingFlingDeadline = 0f;

            TryAttachPendingPin(now, isServer);
        }

        /// <summary>
        /// Called when snapshot switches to <see cref="HuntImpaleState.Flung"/> before the matching
        /// fling RPC arrives: holds off gentle drop briefly so the reliable RPC can deliver the throw.
        /// </summary>
        internal void MarkAwaitingFlingRpc(byte attackSeq, byte impaleSeq, float now)
        {
            if (!_pinActive || _pinAttackSeq != attackSeq || _pinImpaleSeq != impaleSeq)
                return;

            _awaitingFlingRpc = true;
            _awaitingFlingDeadline = now + FlingRpcGraceSeconds;
        }

        /// <summary>
        /// Detaches the pinned torso and launches every rigidbody in <c>deadBody.bodyParts</c> with
        /// <paramref name="flingVelocity"/>, arming wall/floor impact tracking. Queues a brief deferred
        /// fling if <c>DeadBodyInfo</c> has not yet spawned on this machine.
        /// </summary>
        internal void ApplyFling(
            int slot,
            byte attackSeq,
            byte impaleSeq,
            Vector3 releasePos,
            Vector3 flingVelocity,
            float now,
            bool isServer)
        {
            if (slot < 0 || !IsFinite(releasePos) || !IsFinite(flingVelocity))
                return;

            if (_hasAppliedFlingSeq && _appliedFlingAttackSeq == attackSeq && _appliedFlingImpaleSeq == impaleSeq)
                return;

            MarkFlingApplied(attackSeq, impaleSeq);
            MarkPinClosed(attackSeq, impaleSeq);

            PlayerControllerB player = VictimRpc.FromSlot(slot);
            DeadBodyInfo body = null;
            ulong expectedClientId = player != null ? player.actualClientId : 0UL;

            if (_pinActive && _pinSlot == slot && _pinnedBody != null)
            {
                body = _pinnedBody;
                expectedClientId = _pinExpectedClientId;
            }
            else if (player != null && player.isPlayerDead)
            {
                body = player.deadBody;
            }

            Transform ownedSocket = _pinActive && _pinSlot == slot ? _pinSocket : null;
            ClearPinStateOnly();
            ClearPendingFling();

            if (body != null)
            {
                ExecuteFlingOnBody(slot, expectedClientId, body, ownedSocket, releasePos, flingVelocity, isServer);
                return;
            }

            // DeadBodyInfo has not spawned on this peer yet (e.g. fast ImpaleSweep release under ping).
            // Refuse to arm a pending fling on a still-living player who already teleported far away.
            if (player != null
                && (player.isPlayerDead
                    || (player.isPlayerControlled
                        && (player.transform.position - releasePos).sqrMagnitude <= MaxVictimVerifyDistanceSq)))
            {
                _pendingFling = true;
                _pendingFlingSlot = slot;
                _pendingFlingClientId = expectedClientId;
                _pendingFlingAttackSeq = attackSeq;
                _pendingFlingImpaleSeq = impaleSeq;
                _pendingFlingReleasePos = releasePos;
                _pendingFlingVelocity = flingVelocity;
                _pendingFlingDeadline = now + HuntAttackRules.MaxPendingBodyWaitSeconds;
            }
        }

        /// <summary>
        /// Gently releases any currently pinned ragdoll with no violent throw (stun, abort, leave Catch,
        /// despawn, destroy, or round reset). Safe to call repeatedly.
        /// </summary>
        internal void ReleaseGentleDrop()
        {
            if (!_pinActive)
                return;

            DeadBodyInfo body = _pinnedBody;
            Transform ownedSocket = _pinSocket;
            MarkPinClosed(_pinAttackSeq, _pinImpaleSeq);
            ClearPinStateOnly();

            if (body == null || body.deactivated || !body.gameObject.activeInHierarchy)
                return;

            // Never mutate or un-kinematic a corpse that another player or enemy has already claimed.
            if (IsHeldBySomeoneElse(body, ownedSocket))
                return;

            DetachBodyFromSocket(body, ownedSocket, restoreGrab: true);

            HuntVec3 dropVel = HuntImpalePhysics.ComputeGentleDropVelocity(
                new HuntVec3(_smoothedSocketVelocity.x, _smoothedSocketVelocity.y, _smoothedSocketVelocity.z),
                _hasSocketVelocity);
            var unityDrop = new Vector3(dropVel.X, dropVel.Y, dropVel.Z);
            if (body.bodyParts != null)
            {
                for (int i = 0; i < body.bodyParts.Length; i++)
                {
                    Rigidbody rb = body.bodyParts[i];
                    if (rb == null || rb.isKinematic)
                        continue;

                    rb.velocity = unityDrop;
                    rb.angularVelocity = Vector3.zero;
                }
            }
        }

        /// <summary>Runs every Update: retries pending pins/flings, enforces grab lock, and sweeps flung corpses.</summary>
        internal void TickUpdate(float deltaTime, float now, bool isServer)
        {
            if (_pinActive)
            {
                if (_awaitingFlingRpc && now >= _awaitingFlingDeadline)
                {
                    ReleaseGentleDrop();
                }
                else if (_pinnedBody == null)
                {
                    TryAttachPendingPin(now, isServer);
                }
                else if (!ValidatePinnedBody(isServer))
                {
                    ReleaseGentleDrop();
                }
                else
                {
                    EnforcePinConstraints(_pinnedBody);
                    PreserveLocalVictimDeathCamera(_pinSlot, _pinnedBody);
                }
            }

            if (_pendingFling)
                TickPendingFling(now, isServer);

            if (_thrownTracker.HasActive)
                _thrownTracker.Tick(deltaTime, isServer);
        }

        /// <summary>Runs every LateUpdate after RagdollGrabbableObject.Update to keep the pinned corpse ungrabbable.</summary>
        internal void TickLateUpdate(bool isServer)
        {
            if (_pinActive && _pinnedBody != null)
            {
                if (!ValidatePinnedBody(isServer))
                    ReleaseGentleDrop();
                else
                    EnforcePinConstraints(_pinnedBody);
            }
        }

        /// <summary>Clears every active pin, pending fling, thrown tracker and bone cache on despawn/destroy.</summary>
        internal void DropAll(bool dropBones)
        {
            ReleaseGentleDrop();
            ClearPendingFling();
            _thrownTracker.ClearAll();
            ResetSocketVelocitySample();
            _hasClosedPinSeq = false;
            _hasAppliedFlingSeq = false;
            if (dropBones)
            {
                _bonesSearched = false;
                _needleR = null;
                _needleL = null;
                _socketR = null;
                _socketL = null;
            }
        }

        /// <summary>Clears all corpse references on round reset / revive without dropping cached bones.</summary>
        internal void OnRoundReset()
        {
            DropAll(dropBones: false);
        }

        internal bool IsPinnedBodyLostOnServer(int slot, float contactElapsed)
        {
            PlayerControllerB player = VictimRpc.FromSlot(slot);
            if (player == null)
                return true;

            if (HuntCatchRules.VictimLeft(player.isPlayerControlled, player.isPlayerDead))
                return true;

            if (LocustBloodFxBridge.IsBodyGibbed(slot))
                return true;

            // If the living victim teleported far away (e.g. ship teleporter rejected the kill RPC),
            // abort immediately before ReleaseSeconds so no stray fling RPC is ever sent.
            if (!player.isPlayerDead
                && _locustRoot != null
                && (player.transform.position - _locustRoot.position).sqrMagnitude > MaxVictimVerifyDistanceSq)
            {
                return true;
            }

            DeadBodyInfo body = player.deadBody;
            if (body != null)
                return body.deactivated || !body.gameObject.activeInHierarchy;

            // Allow KillPlayerClientRpc / SpawnDeadBody round-trip time before declaring the body missing.
            return contactElapsed > HuntAttackRules.MaxPendingBodyWaitSeconds;
        }

        internal static Rigidbody ResolveTorso(DeadBodyInfo body)
        {
            if (body == null || body.bodyParts == null || body.bodyParts.Length == 0)
                return null;

            if (body.bodyParts.Length > TorsoBodyPartIndex && body.bodyParts[TorsoBodyPartIndex] != null)
                return body.bodyParts[TorsoBodyPartIndex];

            for (int i = 0; i < body.bodyParts.Length; i++)
            {
                if (body.bodyParts[i] != null)
                    return body.bodyParts[i];
            }

            return null;
        }

        private void TryAttachPendingPin(float now, bool isServer)
        {
            if (!_pinActive || _pinnedBody != null)
                return;

            if (_pinSocket == null || now > _pinPendingDeadline)
            {
                ClearPinStateOnly();
                return;
            }

            PlayerControllerB player = VictimRpc.FromSlot(_pinSlot);
            if (player == null || player.actualClientId != _pinExpectedClientId)
            {
                ClearPinStateOnly();
                return;
            }

            if (HuntCatchRules.VictimLeft(player.isPlayerControlled, player.isPlayerDead))
            {
                ClearPinStateOnly();
                return;
            }

            if (isServer && LocustBloodFxBridge.IsBodyGibbed(_pinSlot))
            {
                ClearPinStateOnly();
                return;
            }

            if (!player.isPlayerDead)
                return;

            DeadBodyInfo body = player.deadBody;
            if (body == null)
                return;

            if (body.deactivated || !body.gameObject.activeInHierarchy)
            {
                ClearPinStateOnly();
                return;
            }

            // Do not hijack a corpse already grabbed by a teammate or another enemy.
            if (IsHeldBySomeoneElse(body, _pinSocket))
            {
                ClearPinStateOnly();
                return;
            }

            Rigidbody torso = ResolveTorso(body);
            if (torso == null)
            {
                ClearPinStateOnly();
                return;
            }

            _pinnedBody = body;
            _pinnedTorso = torso;

            body.attachedLimb = torso;
            body.attachedTo = _pinSocket;
            body.matchPositionExactly = true;
            body.lerpBeforeMatchingPosition = false;
            body.bodyBleedingHeavily = true;
            EnforcePinConstraints(body);
            PreserveLocalVictimDeathCamera(_pinSlot, body);
        }

        private bool ValidatePinnedBody(bool isServer)
        {
            DeadBodyInfo body = _pinnedBody;
            if (body == null || _pinSocket == null || body.deactivated || !body.gameObject.activeInHierarchy)
                return false;

            if (isServer && LocustBloodFxBridge.IsBodyGibbed(_pinSlot))
                return false;

            PlayerControllerB player = VictimRpc.FromSlot(_pinSlot);
            if (player == null || player.actualClientId != _pinExpectedClientId
                || !player.isPlayerDead || player.deadBody != body)
            {
                return false;
            }

            // Another system detached or took ownership of this body.
            if (body.attachedTo != null && body.attachedTo != _pinSocket)
                return false;

            return true;
        }

        private void EnforcePinConstraints(DeadBodyInfo body)
        {
            body.canBeGrabbedBackByPlayers = false;
            GrabbableObject grab = body.grabBodyObject;
            if (grab != null)
            {
                grab.grabbable = false;
                grab.grabbableToEnemies = false;
                // HoarderBugAI scans grabbableObjectsInMap without re-checking grabbableToEnemies.
                if (HoarderBugAI.grabbableObjectsInMap != null)
                    HoarderBugAI.grabbableObjectsInMap.Remove(grab.gameObject);
            }
        }

        private static void PreserveLocalVictimDeathCamera(int slot, DeadBodyInfo body)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            if (local == null || (int)local.playerClientId != slot || !local.isPlayerDead || local.deadBody != body)
                return;

            // Keep vanilla's deadBody.bodyParts[0] death camera alive across the lift and fling
            // without touching overrideGameOverSpectatePivot; expires naturally after release or on Full gib.
            if (local.isInGameOverAnimation > 0f && local.isInGameOverAnimation < LocalDeathCameraMinSeconds)
                local.isInGameOverAnimation = LocalDeathCameraMinSeconds;
        }

        private void TickPendingFling(float now, bool isServer)
        {
            if (now > _pendingFlingDeadline)
            {
                ClearPendingFling();
                return;
            }

            PlayerControllerB player = VictimRpc.FromSlot(_pendingFlingSlot);
            if (player == null || player.actualClientId != _pendingFlingClientId
                || HuntCatchRules.VictimLeft(player.isPlayerControlled, player.isPlayerDead))
            {
                ClearPendingFling();
                return;
            }

            if (isServer && LocustBloodFxBridge.IsBodyGibbed(_pendingFlingSlot))
            {
                ClearPendingFling();
                return;
            }

            if (!player.isPlayerDead)
            {
                if ((player.transform.position - _pendingFlingReleasePos).sqrMagnitude > MaxVictimVerifyDistanceSq)
                    ClearPendingFling();
                return;
            }

            DeadBodyInfo body = player.deadBody;
            if (body == null)
                return;

            Rigidbody torso = ResolveTorso(body);
            if (torso == null || (torso.position - _pendingFlingReleasePos).sqrMagnitude > MaxVictimVerifyDistanceSq)
            {
                ClearPendingFling();
                return;
            }

            int slot = _pendingFlingSlot;
            ulong clientId = _pendingFlingClientId;
            Vector3 releasePos = _pendingFlingReleasePos;
            Vector3 flingVel = _pendingFlingVelocity;
            ClearPendingFling();

            ExecuteFlingOnBody(slot, clientId, body, null, releasePos, flingVel, isServer);
        }

        private void ExecuteFlingOnBody(
            int slot,
            ulong expectedClientId,
            DeadBodyInfo body,
            Transform ownedSocket,
            Vector3 releasePos,
            Vector3 flingVelocity,
            bool isServer)
        {
            if (body == null || body.deactivated || !body.gameObject.activeInHierarchy)
                return;
            if (isServer && LocustBloodFxBridge.IsBodyGibbed(slot))
                return;
            if (IsHeldBySomeoneElse(body, ownedSocket))
                return;

            Rigidbody torso = ResolveTorso(body);
            if (torso == null)
                return;

            DetachBodyFromSocket(body, ownedSocket, restoreGrab: true);

            // If this peer's corpse lagged far behind the server release pose (e.g. deferred spawn under ping),
            // align ragdoll parts smoothly toward releasePos when clear of walls.
            Vector3 toRelease = releasePos - torso.position;
            float offsetDist = toRelease.magnitude;
            if (offsetDist > PostFlingSnapThresholdMeters && offsetDist < PostFlingMaxSyncSnapDistance)
            {
                StartOfRound round = StartOfRound.Instance;
                int wallMask = round != null ? round.collidersAndRoomMask : 0;
                if (wallMask == 0 || !Physics.Linecast(torso.position, releasePos, wallMask, QueryTriggerInteraction.Ignore))
                {
                    // Prevent DeadBodyInfo.Start() from reverting shifted bodyParts back to playerScript.bodyParts.
                    body.overrideSpawnPosition = true;
                    if (body.bodyParts != null)
                    {
                        for (int i = 0; i < body.bodyParts.Length; i++)
                        {
                            Rigidbody rb = body.bodyParts[i];
                            if (rb != null)
                                rb.position += toRelease;
                        }
                    }
                }
            }

            Vector3 spinAxis = Vector3.Cross(Vector3.up, flingVelocity);
            Vector3 angular = spinAxis.sqrMagnitude > 0.01f
                ? spinAxis.normalized * FlungRagdollTumbleSpinSpeed
                : Vector3.zero;

            if (body.bodyParts != null)
            {
                for (int i = 0; i < body.bodyParts.Length; i++)
                {
                    Rigidbody rb = body.bodyParts[i];
                    if (rb == null)
                        continue;

                    rb.maxAngularVelocity = FlungRagdollMaxAngularVelocity;
                    rb.maxDepenetrationVelocity = FlungRagdollMaxDepenetrationVelocity;
                    if (!rb.isKinematic)
                    {
                        rb.velocity = flingVelocity;
                        rb.angularVelocity = angular;
                    }
                    rb.WakeUp();
                }
            }

            PreserveLocalVictimDeathCamera(slot, body);
            _thrownTracker.Track(slot, expectedClientId, body, torso, flingVelocity);
        }

        private static void DetachBodyFromSocket(DeadBodyInfo body, Transform ownedSocket, bool restoreGrab)
        {
            if (IsHeldBySomeoneElse(body, ownedSocket))
                return;

            if (ownedSocket != null && body.attachedTo == ownedSocket)
            {
                body.attachedTo = null;
                body.attachedLimb = null;
                body.matchPositionExactly = false;
                body.lerpBeforeMatchingPosition = false;
            }

            if (restoreGrab)
            {
                body.canBeGrabbedBackByPlayers = true;
                GrabbableObject grab = body.grabBodyObject;
                if (grab != null && !body.deactivated && body.gameObject.activeInHierarchy && !grab.deactivated)
                {
                    grab.grabbable = true;
                    grab.grabbableToEnemies = true;
                    if (HoarderBugAI.grabbableObjectsInMap != null && !HoarderBugAI.grabbableObjectsInMap.Contains(grab.gameObject))
                        HoarderBugAI.grabbableObjectsInMap.Add(grab.gameObject);
                }
            }

            // Un-kinematic immediately so fling velocity applies on this exact frame (before DeadBodyInfo.LateUpdate).
            if (body.bodyParts != null)
            {
                for (int i = 0; i < body.bodyParts.Length; i++)
                {
                    Rigidbody rb = body.bodyParts[i];
                    if (rb == null)
                        continue;

                    if (rb.isKinematic)
                    {
                        rb.isKinematic = false;
                        rb.freezeRotation = false;
                        rb.ResetCenterOfMass();
                        rb.ResetInertiaTensor();
                    }

                    Collider col = rb.GetComponent<Collider>();
                    if (col != null && !body.deactivated)
                        col.enabled = true;
                    rb.WakeUp();
                }
            }
        }

        private static bool IsHeldBySomeoneElse(DeadBodyInfo body, Transform ownedSocket)
        {
            if (body.attachedTo != null && body.attachedTo != ownedSocket)
                return true;

            GrabbableObject grab = body.grabBodyObject;
            if (grab == null)
                return false;

            return grab.isHeld
                || grab.isHeldByEnemy
                || grab.heldByPlayerOnServer
                || (grab is RagdollGrabbableObject ragdollGrab && ragdollGrab.heldByEnemy);
        }

        private void EnsureBones()
        {
            if (_bonesSearched
                && (_socketR != null || ReferenceEquals(_socketR, null))
                && (_socketL != null || ReferenceEquals(_socketL, null))
                && (_needleR != null || ReferenceEquals(_needleR, null))
                && (_needleL != null || ReferenceEquals(_needleL, null)))
            {
                return;
            }

            _bonesSearched = true;
            if (_locustRoot == null)
                return;

            _socketR = _locustRoot.Find(HuntAttackCatalog.RightSocketPath)
                ?? PrefabPrep.FindChildRecursive(_locustRoot, HuntAttackCatalog.RightSocketBoneName);
            _socketL = _locustRoot.Find(HuntAttackCatalog.LeftSocketPath)
                ?? PrefabPrep.FindChildRecursive(_locustRoot, HuntAttackCatalog.LeftSocketBoneName);

            _needleR = _socketR != null && _socketR.parent != null
                ? _socketR.parent
                : PrefabPrep.FindChildRecursive(_locustRoot, HuntAttackCatalog.RightNeedleBoneName);
            _needleL = _socketL != null && _socketL.parent != null
                ? _socketL.parent
                : PrefabPrep.FindChildRecursive(_locustRoot, HuntAttackCatalog.LeftNeedleBoneName);

            if ((_needleR == null || _needleL == null || _socketR == null || _socketL == null) && !_bonesWarned)
            {
                _bonesWarned = true;
                Plugin.Log?.LogWarning(
                    $"[Locust] Impale rig bones incomplete (Needle.R={_needleR != null}, Needle.L={_needleL != null}, ImpaleSocket={_socketR != null}, ImpaleSocket.L={_socketL != null}).");
            }
        }

        private void ClearPinStateOnly()
        {
            _pinActive = false;
            _pinSlot = -1;
            _pinExpectedClientId = 0UL;
            _pinSocket = null;
            _pinnedBody = null;
            _pinnedTorso = null;
            _pinPendingDeadline = 0f;
            _awaitingFlingRpc = false;
            _awaitingFlingDeadline = 0f;
        }

        private void ClearPendingFling()
        {
            _pendingFling = false;
            _pendingFlingSlot = -1;
            _pendingFlingClientId = 0UL;
            _pendingFlingDeadline = 0f;
        }

        private void MarkPinClosed(byte attackSeq, byte impaleSeq)
        {
            _hasClosedPinSeq = true;
            _closedPinAttackSeq = attackSeq;
            _closedPinImpaleSeq = impaleSeq;
        }

        private void MarkFlingApplied(byte attackSeq, byte impaleSeq)
        {
            _hasAppliedFlingSeq = true;
            _appliedFlingAttackSeq = attackSeq;
            _appliedFlingImpaleSeq = impaleSeq;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}

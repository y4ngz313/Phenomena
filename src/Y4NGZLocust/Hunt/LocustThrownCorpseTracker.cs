using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    /// <summary>
    /// Per-Locust tracker for flung <see cref="DeadBodyInfo"/> ragdolls. Sweeps torso displacement
    /// against solid world geometry each frame (handling both high-speed tunneling and PhysX-bounced
    /// deceleration spikes) to trigger client-local BloodFX directional wall/floor splatter on every
    /// peer and a single host-authoritative post-death corpse impact gib request on hard slams.
    /// </summary>
    internal sealed class LocustThrownCorpseTracker
    {
        private const int MaxTrackedBodies = 4;
        private const int SweepHitCapacity = 8;
        private const float TorsoSweepRadius = 0.22f;
        private const float SweepLookAheadMeters = 0.16f;
        private const float BounceDecelThresholdMps = 4.0f;
        private const int IgnoredEntityLayers = (1 << 3) | (1 << 19) | (1 << 20); // Player, Enemies, PlayerRagdoll

        private struct Entry
        {
            internal bool Active;
            internal int Slot;
            internal ulong ExpectedClientId;
            internal DeadBodyInfo Body;
            internal Rigidbody Torso;
            internal int SplatterKey;
            internal Vector3 PrevPos;
            internal Vector3 PrevVelocity;
            internal HuntThrownCorpseState State;
        }

        private readonly Entry[] _entries = new Entry[MaxTrackedBodies];
        private readonly RaycastHit[] _hits = new RaycastHit[SweepHitCapacity];

        internal bool HasActive
        {
            get
            {
                for (int i = 0; i < _entries.Length; i++)
                {
                    if (_entries[i].Active)
                        return true;
                }
                return false;
            }
        }

        internal void Track(int slot, ulong expectedClientId, DeadBodyInfo body, Rigidbody torso, Vector3 launchVelocity)
        {
            if (slot < 0 || body == null || torso == null || body.deactivated || !body.gameObject.activeInHierarchy)
                return;

            // Replace an existing entry for the same slot/body, else claim a free or stalest slot.
            int targetIndex = -1;
            float oldestElapsed = -1f;
            int oldestIndex = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].Active && (_entries[i].Slot == slot || _entries[i].Body == body))
                {
                    targetIndex = i;
                    break;
                }
                if (!_entries[i].Active && targetIndex < 0)
                {
                    targetIndex = i;
                }
                else if (_entries[i].Active && _entries[i].State.ElapsedSeconds > oldestElapsed)
                {
                    oldestElapsed = _entries[i].State.ElapsedSeconds;
                    oldestIndex = i;
                }
            }

            if (targetIndex < 0)
                targetIndex = oldestIndex;

            _entries[targetIndex] = new Entry
            {
                Active = true,
                Slot = slot,
                ExpectedClientId = expectedClientId,
                Body = body,
                Torso = torso,
                SplatterKey = body.GetInstanceID(),
                PrevPos = torso.position,
                PrevVelocity = launchVelocity,
                State = default,
            };
        }

        internal void Tick(float deltaTime, bool isServer)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
            {
                ClearAll();
                return;
            }

            int solidMask = round.collidersAndRoomMaskAndDefault & ~IgnoredEntityLayers;
            for (int i = 0; i < _entries.Length; i++)
            {
                if (!_entries[i].Active)
                    continue;

                TickEntry(ref _entries[i], deltaTime, isServer, solidMask);
            }
        }

        internal void ClearAll()
        {
            for (int i = 0; i < _entries.Length; i++)
                _entries[i] = default;
        }

        private void TickEntry(ref Entry entry, float deltaTime, bool isServer, int solidMask)
        {
            DeadBodyInfo body = entry.Body;
            Rigidbody torso = entry.Torso;
            PlayerControllerB player = VictimRpc.FromSlot(entry.Slot);

            bool corpseAliveAndFree = body != null
                && torso != null
                && !body.deactivated
                && body.gameObject.activeInHierarchy
                && player != null
                && player.actualClientId == entry.ExpectedClientId
                && player.isPlayerDead
                && player.deadBody == body
                && body.attachedTo == null
                && !IsGrabbed(body);

            bool alreadyGibbed = isServer && LocustBloodFxBridge.IsBodyGibbed(entry.Slot);
            Vector3 currPos = torso != null ? torso.position : entry.PrevPos;
            Vector3 currVel = torso != null ? torso.velocity : Vector3.zero;
            float currSpeed = currVel.magnitude;

            if (!HuntImpalePhysics.AdvanceThrownCorpse(ref entry.State, deltaTime, currSpeed, corpseAliveAndFree, alreadyGibbed))
            {
                entry = default;
                return;
            }

            if (TryDetectSolidImpact(entry.PrevPos, currPos, entry.PrevVelocity, currVel, deltaTime, solidMask,
                    out Vector3 hitPoint, out Vector3 hitNormal, out Vector3 impactVelocity))
            {
                HuntCorpseImpactDecision decision = HuntImpalePhysics.EvaluateCorpseImpact(
                    ref entry.State,
                    ToHuntVec3(impactVelocity),
                    ToHuntVec3(hitNormal),
                    isServer,
                    alreadyGibbed);

                if (decision.ShouldSplatter)
                {
                    LocustBloodFxBridge.PlayImpactSplatter(
                        entry.SplatterKey,
                        hitPoint,
                        hitNormal,
                        impactVelocity,
                        decision.SplatterScale);
                }

                if (decision.ShouldRequestGib)
                {
                    bool gibbed = LocustBloodFxBridge.RequestCorpseImpactGib(
                        entry.Slot,
                        LocustBloodFxBridge.ThrowImpactSourceKey,
                        hitPoint,
                        hitNormal,
                        impactVelocity);
                    if (gibbed)
                    {
                        Plugin.Log?.LogInfo(
                            $"[Locust] thrown corpse impact gib triggered for slot {entry.Slot} at speed {impactVelocity.magnitude:F1} m/s");
                        if (LocustBloodFxBridge.IsBodyGibbed(entry.Slot)
                            || body.deactivated
                            || !body.gameObject.activeInHierarchy)
                        {
                            entry = default;
                            return;
                        }
                    }
                }

                if (decision.ShouldDisarm)
                {
                    entry = default;
                    return;
                }
            }

            entry.PrevPos = currPos;
            entry.PrevVelocity = currVel;
        }

        private bool TryDetectSolidImpact(
            Vector3 prevPos,
            Vector3 currPos,
            Vector3 prevVel,
            Vector3 currVel,
            float deltaTime,
            int solidMask,
            out Vector3 hitPoint,
            out Vector3 hitNormal,
            out Vector3 impactVelocity)
        {
            hitPoint = Vector3.zero;
            hitNormal = Vector3.zero;
            impactVelocity = Vector3.zero;

            // Probe 1: displacement sweep from previous torso position to current position (+ small look-ahead).
            // Only accept a surface that candidateVel is actually approaching so a post-bounce rebound toward
            // an opposite wall cannot shadow Probe 2's recovery of the primary high-speed impact wall.
            Vector3 delta = currPos - prevPos;
            float dist = delta.magnitude;
            if (dist > 0.01f)
            {
                Vector3 dir = delta / dist;
                Vector3 candidateVel = prevVel.sqrMagnitude > currVel.sqrMagnitude ? prevVel : currVel;
                if (candidateVel.sqrMagnitude < 0.01f && deltaTime > 1e-4f)
                    candidateVel = delta / deltaTime;

                if (SweepWorld(prevPos, dir, dist + SweepLookAheadMeters, solidMask, out Vector3 probePoint, out Vector3 probeNormal)
                    && -Vector3.Dot(candidateVel, probeNormal) >= HuntImpalePhysics.MinNormalApproachSpeedMps)
                {
                    hitPoint = probePoint;
                    hitNormal = probeNormal;
                    impactVelocity = candidateVel;
                    return true;
                }
            }

            // Probe 2: PhysX-bounced impact check. If PhysX stopped or deflected the torso inside FixedUpdate
            // before penetrating the wall, sweep along the pre-impact velocity to recover the struck surface.
            float prevSpeed = prevVel.magnitude;
            if (prevSpeed >= HuntImpalePhysics.SplatterMinSpeedMps)
            {
                Vector3 prevDir = prevVel / prevSpeed;
                float decelAlongTravel = Vector3.Dot(prevVel - currVel, prevDir);
                if (decelAlongTravel >= BounceDecelThresholdMps)
                {
                    float probeDist = Mathf.Clamp(prevSpeed * Mathf.Max(deltaTime, 0.02f) + 0.35f, 0.45f, 1.50f);
                    if (SweepWorld(prevPos, prevDir, probeDist, solidMask, out Vector3 bouncePoint, out Vector3 bounceNormal)
                        && -Vector3.Dot(prevVel, bounceNormal) >= HuntImpalePhysics.MinNormalApproachSpeedMps)
                    {
                        hitPoint = bouncePoint;
                        hitNormal = bounceNormal;
                        impactVelocity = prevVel;
                        return true;
                    }
                }
            }

            return false;
        }

        private bool SweepWorld(
            Vector3 origin,
            Vector3 direction,
            float maxDistance,
            int solidMask,
            out Vector3 hitPoint,
            out Vector3 hitNormal)
        {
            hitPoint = Vector3.zero;
            hitNormal = Vector3.zero;

            int count = Physics.SphereCastNonAlloc(
                origin,
                TorsoSweepRadius,
                direction,
                _hits,
                maxDistance,
                solidMask,
                QueryTriggerInteraction.Ignore);

            float bestDist = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                if (IsIgnoredCollider(hit.collider))
                    continue;

                // SphereCast overlap at distance 0 yields zero hit.point in PhysX; resolve via short backed-up raycast
                // and normalize distance back to origin before comparing against bestDist.
                if (hit.distance <= 0f)
                {
                    const float backupMeters = 0.25f;
                    Vector3 backupOrigin = origin - direction * backupMeters;
                    if (Physics.Raycast(backupOrigin, direction, out RaycastHit rayHit, maxDistance + backupMeters, solidMask, QueryTriggerInteraction.Ignore)
                        && !IsIgnoredCollider(rayHit.collider)
                        && rayHit.normal.sqrMagnitude > 1e-4f)
                    {
                        float adjustedDist = Mathf.Max(0f, rayHit.distance - backupMeters);
                        if (adjustedDist < bestDist)
                        {
                            bestDist = adjustedDist;
                            hitPoint = rayHit.point;
                            hitNormal = rayHit.normal.normalized;
                            found = true;
                        }
                    }
                    continue;
                }

                if (hit.normal.sqrMagnitude > 1e-4f && hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    hitPoint = hit.point;
                    hitNormal = hit.normal.normalized;
                    found = true;
                }
            }

            return found;
        }

        private static bool IsIgnoredCollider(Collider collider)
        {
            if (collider == null || collider.isTrigger)
                return true;

            return collider.GetComponentInParent<PlayerControllerB>() != null
                || collider.GetComponentInParent<EnemyAI>() != null
                || collider.GetComponentInParent<DeadBodyInfo>() != null;
        }

        private static bool IsGrabbed(DeadBodyInfo body)
        {
            GrabbableObject grab = body.grabBodyObject;
            if (grab == null)
                return false;

            return grab.isHeld
                || grab.isHeldByEnemy
                || grab.heldByPlayerOnServer
                || (grab is RagdollGrabbableObject ragdollGrab && ragdollGrab.heldByEnemy);
        }

        private static HuntVec3 ToHuntVec3(Vector3 v) => new HuntVec3(v.x, v.y, v.z);
    }
}

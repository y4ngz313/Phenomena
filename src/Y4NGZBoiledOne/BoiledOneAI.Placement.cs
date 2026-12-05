using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    public sealed partial class BoiledOneAI
    {
        private Vector3 _placedPosition;
        private float _placedYaw;
        private float _eyeHeight;

        /// <summary>
        /// Host: finds a medium visible spot (preferring 6-12 m ahead or slightly off-centre of
        /// <paramref name="target"/>'s synced eye facing) for Stage 2's brief sighting.
        /// </summary>
        private bool TryPlaceForStage2Sighting(StartOfRound round, PlayerControllerB target, int slot)
        {
            TargetEye(target, out Vector3 eyePosition, out Vector3 eyeForward);
            TargetPlanarFacing(target, eyeForward, out float viewX, out float viewZ);
            Vector3 targetPosition = target.transform.position;
            int mask = round.collidersAndRoomMaskAndDefault;
            bool hasShip = round.shipBounds != null;
            Bounds shipBounds = hasShip ? round.shipBounds.bounds : default;

            if (TryFindAlignedSpot(targetPosition, eyePosition, viewX, viewZ, mask, hasShip, shipBounds,
                roomTileIndex: -1, requireInRoom: false,
                BoiledOneHauntPlacement.SightingAnglesDegrees, BoiledOneHauntPlacement.SightingDistances,
                useSightingRange: true, out Vector3 spot))
            {
                WarpAndFace(spot, targetPosition);
                Vector3 offset = spot - targetPosition;
                float angle = Vector2.Angle(new Vector2(viewX, viewZ), new Vector2(offset.x, offset.z));
                Plugin.Log.LogInfo(
                    $"[BoiledOne] Stage 2 sighting for player {slot}: {offset.magnitude:F1} m away, {angle:F0} deg from eye facing.");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Host: finds an aligned, visible spot ahead of <paramref name="target"/>'s synced eye facing
        /// (<c>playerEye.forward</c>) for a Stage 3 live 3D nightmare flash. When <paramref name="roomTileIndex"/>
        /// is valid, searches inside that room first (progressively widening the cone if the player faces
        /// a nearby wall), then falls back to any visible spot ahead if the room is too tight to fit.
        /// </summary>
        private bool TryPlaceForNightmareFlash(StartOfRound round, PlayerControllerB target, int slot, int roomTileIndex)
        {
            TargetEye(target, out Vector3 eyePosition, out Vector3 eyeForward);
            TargetPlanarFacing(target, eyeForward, out float viewX, out float viewZ);
            Vector3 targetPosition = target.transform.position;
            int mask = round.collidersAndRoomMaskAndDefault;
            bool hasShip = round.shipBounds != null;
            Bounds shipBounds = hasShip ? round.shipBounds.bounds : default;

            if (roomTileIndex >= 0
                && TryFindAlignedSpot(targetPosition, eyePosition, viewX, viewZ, mask, hasShip, shipBounds,
                    roomTileIndex, requireInRoom: true,
                    BoiledOneHauntPlacement.NightmareAnglesDegrees, BoiledOneHauntPlacement.NightmareDistances,
                    useSightingRange: false, out Vector3 roomSpot))
            {
                WarpAndFace(roomSpot, targetPosition);
                Vector3 offset = roomSpot - targetPosition;
                float angle = Vector2.Angle(new Vector2(viewX, viewZ), new Vector2(offset.x, offset.z));
                Plugin.Log.LogInfo(
                    $"[BoiledOne] Nightmare-aligned in room '{BoiledOneRoomMap.TileName(roomTileIndex)}' for player {slot}: " +
                    $"{offset.magnitude:F1} m away, {angle:F0} deg from eye facing.");
                return true;
            }

            if (TryFindAlignedSpot(targetPosition, eyePosition, viewX, viewZ, mask, hasShip, shipBounds,
                roomTileIndex, requireInRoom: false,
                BoiledOneHauntPlacement.NightmareAnglesDegrees, BoiledOneHauntPlacement.NightmareDistances,
                useSightingRange: false, out Vector3 fallbackSpot))
            {
                WarpAndFace(fallbackSpot, targetPosition);
                Vector3 offset = fallbackSpot - targetPosition;
                float angle = Vector2.Angle(new Vector2(viewX, viewZ), new Vector2(offset.x, offset.z));
                Plugin.Log.LogInfo(
                    $"[BoiledOne] Nightmare-aligned (fallback) for player {slot}: " +
                    $"{offset.magnitude:F1} m away, {angle:F0} deg from eye facing.");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Host: manifests Boiled One for Stage 4 execution reckoning (ahead of view first; if
        /// <paramref name="allowFallback"/> is true on the final reckoning tick, falls back to nearby
        /// outside-ship NavMesh or target ground so execution never hangs in cramped geometry).
        /// </summary>
        private bool TryPlaceForStage4Execution(StartOfRound round, PlayerControllerB target, int slot, bool allowFallback)
        {
            if (TryPlaceForNightmareFlash(round, target, slot, roomTileIndex: -1))
                return true;

            if (!allowFallback)
                return false;

            bool hasShip = round.shipBounds != null;
            Bounds shipBounds = hasShip ? round.shipBounds.bounds : default;
            Vector3 targetPosition = target.transform.position;
            if (NavMesh.SamplePosition(targetPosition, out NavMeshHit hit, 4.0f, agent.areaMask)
                && !IsInsideMineshaftElevator(hit.position)
                && (!hasShip || !shipBounds.Contains(hit.position + Vector3.up * 0.25f)))
            {
                WarpAndFaceWithFallback(hit.position, target);
                Plugin.Log.LogInfo($"[BoiledOne] Stage 4 reckoning fallback NavMesh placement for player {slot}.");
                return true;
            }

            if (hasShip && shipBounds.Contains(targetPosition + Vector3.up * 0.25f))
                return false;

            WarpAndFaceWithFallback(targetPosition, target);
            Plugin.Log.LogInfo($"[BoiledOne] Stage 4 reckoning direct fallback placement for player {slot}.");
            return true;
        }

        /// <summary>
        /// Host: true when <paramref name="target"/>'s synced eye forward points directly at Boiled
        /// One's head within <see cref="BoiledOneHauntTuning.DirectLookHalfAngleDegrees"/> with clear LOS.
        /// </summary>
        private bool IsTargetLookingDirectlyAtMe(StartOfRound round, PlayerControllerB target)
        {
            TargetEye(target, out Vector3 eyePosition, out Vector3 eyeForward);
            Vector3 headPosition = eye != null ? eye.position : transform.position + Vector3.up * _eyeHeight;
            Vector3 toHead = headPosition - eyePosition;
            if (!BoiledOneHauntPlacement.IsLookingDirectlyAt(
                eyeForward.x, eyeForward.y, eyeForward.z,
                toHead.x, toHead.y, toHead.z,
                lineClear: true))
            {
                return false;
            }

            return !Physics.Linecast(eyePosition, headPosition,
                round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
        }

        private bool TryFindAlignedSpot(Vector3 targetPosition, Vector3 eyePosition, float viewX, float viewZ,
            int mask, bool hasShip, Bounds shipBounds, int roomTileIndex, bool requireInRoom,
            float[] angles, float[] distances, bool useSightingRange, out Vector3 found)
        {
            float capsuleLow = agent.radius + 0.2f;
            float capsuleHigh = agent.height - agent.radius;

            // Outer loop over progressively widening cone angles so centre-of-view spots win over peripheral corners.
            for (int a = 0; a < angles.Length; a++)
            {
                float angle = angles[a];
                for (int d = 0; d < distances.Length; d++)
                {
                    if (!BoiledOneHauntPlacement.NightmareCandidateOffset(viewX, viewZ, distances[d], angle,
                        out float offsetX, out float offsetZ))
                    {
                        continue;
                    }

                    Vector3 probe = targetPosition + new Vector3(offsetX, 0f, offsetZ);
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit hit,
                        BoiledOneHauntTuning.PlacementGroundSearch, agent.areaMask))
                    {
                        continue;
                    }

                    Vector3 point = hit.position;
                    if (IsInsideMineshaftElevator(point))
                        continue;

                    Vector3 offset = point - targetPosition;
                    bool inRoom = !requireInRoom || BoiledOneRoomMap.IsPointInTile(roomTileIndex, point);
                    bool inShip = hasShip && shipBounds.Contains(point + Vector3.up * 0.25f);
                    BoiledOneNightmareCandidate candidate = new BoiledOneNightmareCandidate
                    {
                        OffsetX = offset.x,
                        OffsetY = offset.y,
                        OffsetZ = offset.z,
                        OnNavMesh = true,
                        RequireInRoom = requireInRoom,
                        InRoom = inRoom,
                        InShip = inShip,
                        LineClear = true,
                        BodyRoom = true,
                    };
                    BoiledOneNightmareVerdict cheapVerdict = useSightingRange
                        ? BoiledOneHauntPlacement.CheckSighting(in candidate)
                        : BoiledOneHauntPlacement.CheckNightmare(in candidate);
                    if (cheapVerdict != BoiledOneNightmareVerdict.Accepted)
                        continue;

                    candidate.LineClear = !Physics.Linecast(eyePosition, point + Vector3.up * _eyeHeight,
                        mask, QueryTriggerInteraction.Ignore);
                    if (!candidate.LineClear)
                        continue;

                    candidate.BodyRoom = !Physics.CheckCapsule(
                        point + Vector3.up * capsuleLow,
                        point + Vector3.up * capsuleHigh,
                        agent.radius, mask, QueryTriggerInteraction.Ignore);
                    BoiledOneNightmareVerdict finalVerdict = useSightingRange
                        ? BoiledOneHauntPlacement.CheckSighting(in candidate)
                        : BoiledOneHauntPlacement.CheckNightmare(in candidate);
                    if (finalVerdict != BoiledOneNightmareVerdict.Accepted)
                        continue;

                    found = point;
                    return true;
                }
            }

            found = default;
            return false;
        }

        private void WarpAndFaceWithFallback(Vector3 point, PlayerControllerB target)
        {
            Vector3 toTarget = target.transform.position - point;
            float yaw;
            if (toTarget.x * toTarget.x + toTarget.z * toTarget.z >= 1e-4f)
            {
                yaw = YawTowards(point, target.transform.position);
            }
            else
            {
                TargetEye(target, out _, out Vector3 eyeForward);
                TargetPlanarFacing(target, eyeForward, out float vx, out float vz);
                yaw = Mathf.Atan2(-vx, -vz) * Mathf.Rad2Deg;
            }

            WarpWithYaw(point, yaw);
        }

        private void WarpAndFace(Vector3 point, Vector3 targetPosition)
        {
            WarpWithYaw(point, YawTowards(point, targetPosition));
        }

        private void WarpWithYaw(Vector3 point, float yaw)
        {
            if (!agent.enabled)
                agent.enabled = true;
            if (!agent.Warp(point))
            {
                // Disable NavMeshAgent for off-NavMesh Stage 4 fallback spots so Unity does not snap
                // the host transform back to an older NavMesh point on the next frame.
                agent.enabled = false;
                transform.position = point;
            }
            else if (agent.isOnNavMesh)
            {
                agent.isStopped = true;
            }

            serverPosition = point;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            // The placement yaw travels in the snapshot alone; vanilla's rotation sync only sends later turns.
            VanillaEnemyYaw.Previous(this) = transform.eulerAngles.y;
            _placedPosition = point;
            _placedYaw = yaw;
        }

        /// <summary>Host: while present in Haunting with a clear line to the target's eyes, turns toward the target.</summary>
        private void TurnTowards(StartOfRound round, PlayerControllerB target)
        {
            BoiledOneHauntState state = _logic.State;
            if (state.Phase != BoiledOnePhase.Haunting || !state.IsPresent)
                return;

            TargetEye(target, out Vector3 eyePosition, out _);
            if (Physics.Linecast(eye.position, eyePosition,
                round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                return;
            }

            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, YawTowards(transform.position, target.transform.position),
                BoiledOneHauntTuning.TurnDegreesPerSecond * Time.deltaTime);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        // On the host, vanilla updates playerEye for both the host player and remote clients
        // (PlayerControllerB.cs:5024-5036); gameplayCamera is NOT rotated on remote clients.
        private static void TargetEye(PlayerControllerB target, out Vector3 eyePosition, out Vector3 eyeForward)
        {
            Transform eyeTransform = target.playerEye;
            if (eyeTransform != null)
            {
                eyePosition = eyeTransform.position;
                eyeForward = eyeTransform.forward;
                return;
            }

            if (target.gameplayCamera != null)
            {
                Transform cam = target.gameplayCamera.transform;
                eyePosition = cam.position;
                eyeForward = cam.forward;
                return;
            }

            eyePosition = target.transform.position + Vector3.up * 1.6f;
            eyeForward = target.transform.forward;
        }

        // Projects synced eye forward onto XZ, falling back to body forward if looking straight up or down.
        private static void TargetPlanarFacing(PlayerControllerB target, Vector3 eyeForward, out float viewX, out float viewZ)
        {
            if (eyeForward.x * eyeForward.x + eyeForward.z * eyeForward.z >= 1e-4f)
            {
                viewX = eyeForward.x;
                viewZ = eyeForward.z;
                return;
            }

            Vector3 bodyForward = target.transform.forward;
            viewX = bodyForward.x;
            viewZ = bodyForward.z;
        }

        private static float YawTowards(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
    }
}

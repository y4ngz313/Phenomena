using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZAnklager
{
    // The teleport service: when it may go, where it lands in each of the four modes, then the fade out, the move
    // and the fade in. The move is the Masked's own: the host's agent is switched off around it and every client is
    // told the new position at once, so vanilla's position sync does not glide the body across the map. A move to
    // the other side of the facility's walls changes its side on every machine.
    public sealed partial class AnklagerAI
    {
        /// <summary>A teleport point lies this far from the NavMesh point found for it at most.</summary>
        private const float WatcherSpotSampleRadius = 3f;
        /// <summary>How far each probe for a narrow passage reaches from a point.</summary>
        private const float WatcherPassageProbe = 3f;
        /// <summary>The line of fire from a landing ends this high above the target's feet: 12 of the original's units.</summary>
        private const float WatcherFeetLift = 12f * AnklagerUnits.MetresPerUnit;
        /// <summary>How often a better point is tried after the best one has no path to the target.</summary>
        private const int WatcherPathTries = 3;
        /// <summary>How far from the target's feet its own NavMesh point is searched; every landing needs a complete path to it.</summary>
        private const float WatcherTargetSampleRadius = 10f;

        private static readonly AnklagerWatcherSpot[] WatcherSpots = new AnklagerWatcherSpot[AnklagerWatcherTuning.TeleportCandidates];

        private enum WatcherTeleportPhase : byte
        {
            None,
            /// <summary>Fading out where it stood.</summary>
            Out,
            /// <summary>Moved; fading in.</summary>
            In,
            /// <summary>There again; it waits before it moves.</summary>
            Settle,
        }

        private NavMeshPath _watcherPath;
        private float _watcherTeleportLast = WatcherLongAgo;
        private float _watcherTeleportNext;
        private WatcherTeleportPhase _watcherTeleportPhase;
        private float _watcherTeleportPhaseEnds;
        private Vector3 _watcherTeleportTo;
        private bool _watcherTeleportOutside;
        private AnklagerActor _watcherTeleportFace;
        private AnklagerTeleportMode _watcherTeleportMode;
        /// <summary>The last search that found no landing: no request for the same mode and target is searched again before this time.</summary>
        private float _watcherTeleportRetryAt;
        private AnklagerTeleportMode _watcherTeleportRetryMode;
        private AnklagerActor _watcherTeleportRetryTarget;

        /// <summary>Host: a teleport is under way: the Anklager is faded out or settling; it does not move.</summary>
        internal bool WatcherTeleporting => _watcherTeleportPhase != WatcherTeleportPhase.None;

        /// <summary>
        /// Host: begins a teleport near <paramref name="target"/> in <paramref name="mode"/>. <paramref name="victim"/>
        /// is the one protected in <see cref="AnklagerTeleportMode.Protect"/>. False when teleporting is off, under
        /// way or too soon, when the target is gone, or when no point was found; after a search that found none,
        /// the same mode for the same target is not searched again for <see cref="AnklagerWatcherTuning.TeleportRetrySeconds"/>.
        /// </summary>
        internal bool WatcherTryTeleport(AnklagerTeleportMode mode, AnklagerActor target, AnklagerActor victim, bool urgent)
        {
            if (!IsServer || !IsSpawned || !_watcherHost || agent == null)
                return false;

            AnklagerConfig config = Plugin.ModConfig;
            float now = Time.time;
            if (!config.TeleportEnabled.Value || WatcherTeleporting || !AnklagerActors.IsPresent(target)
                || (now < _watcherTeleportRetryAt && mode == _watcherTeleportRetryMode && target == _watcherTeleportRetryTarget)
                || !AnklagerWatcherTeleport.Ready(now, _watcherTeleportLast, _watcherTeleportNext, config.TeleportCooldownSeconds.Value, urgent)
                || !AnklagerActors.TryGetPoints(target, out Vector3 eyes, out Vector3 centre, out Vector3 feet))
            {
                return false;
            }

            // The target's own NavMesh point: a landing must have a complete path to it, so it never lands on an island.
            if (!NavMesh.SamplePosition(feet, out NavMeshHit targetHit, WatcherTargetSampleRadius, agent.areaMask))
                return WatcherNoLanding(now, mode, target);

            Vector3 victimFeet = default;
            bool hasVictim = AnklagerActors.IsPresent(victim) && AnklagerActors.TryGetPoints(victim, out _, out _, out victimFeet);
            AnklagerWatcherTeleportArea area = AnklagerWatcherTeleport.Area(mode, feet.x, feet.y, feet.z, hasVictim, victimFeet.x, victimFeet.y, victimFeet.z,
                config.TeleportMinRange.Value, config.TeleportMaxRange.Value, config.BlastRange.Value);
            Vector3 aim = WatcherAim(target);
            int count = WatcherGatherSpots(mode, area, eyes, centre, feet);
            for (int attempt = 0; attempt < WatcherPathTries; attempt++)
            {
                int best = AnklagerWatcherTeleport.Best(mode, area, feet.x, feet.y, feet.z, aim.x, aim.z, WatcherSpots, count);
                if (best < 0)
                    return WatcherNoLanding(now, mode, target);

                Vector3 spot = new Vector3(WatcherSpots[best].X, WatcherSpots[best].Y, WatcherSpots[best].Z);
                if (NavMesh.CalculatePath(spot, targetHit.position, agent.areaMask, _watcherPath) && _watcherPath.status == NavMeshPathStatus.PathComplete)
                {
                    WatcherBeginTeleport(now, mode, spot, target, targetHit.position);
                    return true;
                }

                WatcherSpots[best].Clear = false;
            }

            return WatcherNoLanding(now, mode, target);
        }

        /// <summary>
        /// Host: may it teleport near <paramref name="subject"/> now on its own account: off cooldown, and no search
        /// near the subject, in any mode, came up empty within the retry time.
        /// </summary>
        internal bool WatcherCanTeleport(float now, AnklagerActor subject)
        {
            AnklagerConfig config = Plugin.ModConfig;
            return config.TeleportEnabled.Value && !WatcherTeleporting
                && !(now < _watcherTeleportRetryAt && subject == _watcherTeleportRetryTarget)
                && AnklagerWatcherTeleport.Ready(now, _watcherTeleportLast, _watcherTeleportNext, config.TeleportCooldownSeconds.Value, false);
        }

        /// <summary>A search found no landing: the same request waits a moment. Always false.</summary>
        private bool WatcherNoLanding(float now, AnklagerTeleportMode mode, AnklagerActor target)
        {
            _watcherTeleportRetryAt = now + AnklagerWatcherTuning.TeleportRetrySeconds;
            _watcherTeleportRetryMode = mode;
            _watcherTeleportRetryTarget = target;
            return false;
        }

        /// <summary>Host, at spawn: the first teleport may come a few seconds in.</summary>
        private void WatcherStartTeleportClock(float now)
        {
            _watcherTeleportLast = WatcherLongAgo;
            _watcherTeleportNext = now + AnklagerWatcherTuning.TeleportFirstSeconds;
        }

        private void WatcherDropTeleport()
        {
            _watcherTeleportPhase = WatcherTeleportPhase.None;
        }

        /// <summary>
        /// Random NavMesh points in the area's ring, each with the fields the scoring reads. The costly fields are
        /// measured only for points in range, and the search stops once as many are in range as the scoring reads.
        /// </summary>
        private int WatcherGatherSpots(AnklagerTeleportMode mode, in AnklagerWatcherTeleportArea area, Vector3 eyes, Vector3 centre, Vector3 feet)
        {
            int count = 0;
            int inRange = 0;
            float min2 = area.Min * area.Min;
            float max2 = area.Max * area.Max;
            float seenHeight = AnklagerWatcherTuning.SeenHeightShare * agent.height;
            float headHeight = HeadGlow != null ? HeadGlow.position.y - transform.position.y : 0.9f * agent.height;
            for (int i = 0; i < AnklagerWatcherTuning.TeleportCandidates && inRange < AnklagerWatcherTuning.TeleportEvaluated; i++)
            {
                float angle = _watcherDice.Next() * 2f * Mathf.PI;
                float radius = Mathf.Sqrt(min2 + _watcherDice.Next() * (max2 - min2));
                Vector3 aimed = new Vector3(area.CenterX + Mathf.Cos(angle) * radius, area.CenterY, area.CenterZ + Mathf.Sin(angle) * radius);
                if (!NavMesh.SamplePosition(aimed, out NavMeshHit hit, WatcherSpotSampleRadius, agent.areaMask))
                    continue;

                Vector3 point = hit.position;
                ref AnklagerWatcherSpot spot = ref WatcherSpots[count++];
                spot = new AnklagerWatcherSpot
                {
                    X = point.x,
                    Y = point.y,
                    Z = point.z,
                    InShip = WatcherInShip(point),
                    InElevator = WatcherInElevator(point),
                };
                if (!AnklagerWatcherTeleport.InRange(area, feet.y, spot))
                    continue;

                inRange++;
                spot.Clear = WatcherRoomAt(point);
                // The scoring refuses such a point whatever the rest says.
                if (!spot.Clear || spot.InShip || spot.InElevator)
                    continue;

                spot.Seen = WatcherLineClear(eyes, point + Vector3.up * seenHeight);
                if (mode == AnklagerTeleportMode.Judgement)
                {
                    Vector3 head = point + Vector3.up * headHeight;
                    spot.Exposed = WatcherLineClear(head, eyes) || WatcherLineClear(head, centre) || WatcherLineClear(head, feet + Vector3.up * WatcherFeetLift);
                }

                spot.Narrow = WatcherNarrowAt(point);
            }

            return count;
        }

        /// <summary>The body fits at the point and no player or other creature stands within reach of it.</summary>
        private bool WatcherRoomAt(Vector3 point)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || agent == null)
                return false;

            float radius = agent.radius;
            if (Physics.CheckCapsule(point + Vector3.up * (radius + 0.2f), point + Vector3.up * (agent.height - radius), radius,
                round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            float clearance = AnklagerWatcherTuning.CharacterClearance * AnklagerWatcherTuning.CharacterClearance;
            PlayerControllerB[] players = round.allPlayerScripts;
            if (players != null)
            {
                for (int i = 0; i < players.Length; i++)
                {
                    PlayerControllerB player = players[i];
                    if (player != null && player.isPlayerControlled && !player.isPlayerDead
                        && (player.transform.position - point).sqrMagnitude < clearance)
                    {
                        return false;
                    }
                }
            }

            RoundManager rounds = RoundManager.Instance;
            List<EnemyAI> enemies = rounds != null ? rounds.SpawnedEnemies : null;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    EnemyAI enemy = enemies[i];
                    if (enemy != null && enemy != this && !enemy.isEnemyDead && (enemy.transform.position - point).sqrMagnitude < clearance)
                        return false;
                }
            }

            return true;
        }

        /// <summary>The point is in the mineshaft elevator's car, whatever side this Anklager stands on now.</summary>
        private static bool WatcherInElevator(Vector3 point)
        {
            RoundManager rounds = RoundManager.Instance;
            MineshaftElevatorController elevator = rounds != null ? rounds.currentMineshaftElevator : null;
            return elevator != null && elevator.elevatorBounds != null && elevator.elevatorBounds.bounds.Contains(point);
        }

        /// <summary>The NavMesh around the point is a corridor: narrow one way and long the other.</summary>
        private bool WatcherNarrowAt(Vector3 point)
        {
            float widthX = WatcherPassage(point, Vector3.right) + WatcherPassage(point, Vector3.left);
            float widthZ = WatcherPassage(point, Vector3.forward) + WatcherPassage(point, Vector3.back);
            float narrow = Mathf.Min(widthX, widthZ);
            float wide = Mathf.Max(widthX, widthZ);
            return narrow < AnklagerWatcherTuning.CorridorWidth && wide > AnklagerWatcherTuning.CorridorAspect * narrow;
        }

        private float WatcherPassage(Vector3 point, Vector3 direction)
        {
            return NavMesh.Raycast(point, point + direction * WatcherPassageProbe, out NavMeshHit hit, agent.areaMask) ? hit.distance : WatcherPassageProbe;
        }

        /// <summary><paramref name="lead"/>: the target's NavMesh point, to which the landing has a complete path.</summary>
        private void WatcherBeginTeleport(float now, AnklagerTeleportMode mode, Vector3 destination, AnklagerActor face, Vector3 lead)
        {
            _watcherTeleportLast = now;
            _watcherTeleportNext = now + AnklagerWatcherTeleport.Cooldown(AnklagerSeams.Ledger.Stage(this, _watcherChoice.Target),
                Plugin.ModConfig.TeleportCooldownSeconds.Value);
            HostPlaySound(AnklagerSound.TeleportOut);
            HostBurst(AnklagerBurst.TeleportOut, WatcherHead(), 1f);
            HostSetFade(0f);
            HostStop();
            _watcherTeleportPhase = WatcherTeleportPhase.Out;
            _watcherTeleportPhaseEnds = now + AnklagerWatcherTuning.TeleportOutSeconds;
            _watcherTeleportTo = destination;
            _watcherTeleportOutside = WatcherActorOutside(face, out bool outside) ? outside : isOutside;
            _watcherTeleportFace = face;
            _watcherTeleportMode = mode;
            WatcherNoteLead(face, lead, now);
        }

        /// <summary>Host, every frame while a teleport is under way: it stands still and the phases run out in turn.</summary>
        private void WatcherTeleportStep(float now)
        {
            if (!WatcherTeleporting)
                return;

            HostStop();
            if (now < _watcherTeleportPhaseEnds)
                return;

            switch (_watcherTeleportPhase)
            {
                case WatcherTeleportPhase.Out:
                    WatcherLand();
                    HostPlaySound(AnklagerSound.TeleportIn);
                    HostBurst(AnklagerBurst.TeleportIn, WatcherHead(), 1f);
                    _watcherTeleportPhase = WatcherTeleportPhase.In;
                    _watcherTeleportPhaseEnds = now + AnklagerWatcherTuning.TeleportInSeconds;
                    break;
                case WatcherTeleportPhase.In:
                    HostSetFade(1f);
                    _watcherTeleportPhase = WatcherTeleportPhase.Settle;
                    _watcherTeleportPhaseEnds = now + AnklagerWatcherTuning.TeleportSettleSeconds;
                    break;
                default:
                    _watcherTeleportPhase = WatcherTeleportPhase.None;
                    break;
            }
        }

        /// <summary>
        /// The move at the end of the fade out. A destination that lost its room meanwhile, or a target that died,
        /// left or despawned meanwhile, keeps the Anklager where it is; the rest of the teleport still plays and the
        /// cooldown stays.
        /// </summary>
        private void WatcherLand()
        {
            Vector3 from = transform.position;
            Vector3 to = _watcherTeleportTo;
            if (!AnklagerActors.IsPresent(_watcherTeleportFace))
            {
                if (Plugin.ModConfig.DebugLogs.Value)
                    Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Teleport {_watcherTeleportMode}: {_watcherTeleportFace} is gone; it stays at {from}.");
                return;
            }

            if (!WatcherRoomAt(to))
            {
                if (Plugin.ModConfig.DebugLogs.Value)
                    Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Teleport {_watcherTeleportMode}: no room at {to} any more; it stays at {from}.");
                return;
            }

            WatcherRelocate(to);
            if (AnklagerActors.TryGetPoints(_watcherTeleportFace, out _, out _, out Vector3 feet))
                transform.rotation = Quaternion.Euler(0f, WatcherYawTo(to, feet), 0f);

            bool sideChanged = _watcherTeleportOutside != isOutside;
            if (sideChanged)
            {
                SetEnemyOutside(_watcherTeleportOutside);
                _watcherOutside.Value = _watcherTeleportOutside;
            }

            if (Plugin.ModConfig.DebugLogs.Value)
            {
                string side = sideChanged ? (_watcherTeleportOutside ? ", now outside" : ", now inside") : string.Empty;
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Teleport {_watcherTeleportMode} toward {_watcherTeleportFace}: {from} -> {to}{side}.");
            }
        }

        /// <summary>
        /// Host: puts the body at <paramref name="position"/> at once, as the Masked moves itself on its owner, and
        /// tells every client. The agent starts over there, and vanilla's destination becomes that spot, so the AI
        /// interval does not send it back toward a destination set before the move.
        /// </summary>
        private void WatcherRelocate(Vector3 position)
        {
            if (agent != null)
                agent.enabled = false;
            transform.position = position;
            if (agent != null)
                agent.enabled = true;
            serverPosition = position;
            WatcherTeleportClientRpc(position);
            SetDestinationToPosition(position);
            _watcherDestinationWaiting = true;
            _watcherStuck = default;
        }

        /// <summary>Every client: the body is at <paramref name="position"/> now. Its side arrives with <see cref="_watcherOutside"/>.</summary>
        [ClientRpc]
        private void WatcherTeleportClientRpc(Vector3 position)
        {
            if (IsServer)
                return;

            transform.position = position;
            serverPosition = position;
        }
    }
}

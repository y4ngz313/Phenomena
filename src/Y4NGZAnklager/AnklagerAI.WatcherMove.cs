using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZAnklager
{
    // How the watcher's behaviours move the host's agent: each frame one plan step becomes a clip, a goal, a speed
    // and a facing. A goal inside the ship is moved outside it, and a move that keeps failing teleports or nudges
    // the Anklager back onto the NavMesh. Every destination is vanilla's SetDestinationToPosition, the call the
    // judgement's behaviours use too, and vanilla's AI interval hands it to the agent; so neither part's stale
    // destination is applied after the other took over.
    public sealed partial class AnklagerAI
    {
        /// <summary>A goal that moved further than this from the last destination is sent to the agent again.</summary>
        private const float WatcherRepathDistance = 0.5f;
        /// <summary>A move counts as arrived this far beyond its tolerance: the agent may come to rest a little outside it.</summary>
        private const float WatcherArriveSlack = 0.25f;
        /// <summary>How far from a point the NavMesh is searched for it.</summary>
        private const float WatcherSampleRadius = 3f;
        /// <summary>How far outside the ship's box a goal inside it is moved, beyond the agent's radius.</summary>
        private const float WatcherShipMargin = 1f;
        private const float WatcherShipSampleRadius = 5f;

        /// <summary>A destination was set that vanilla's AI interval has not handed to the agent yet.</summary>
        private bool _watcherDestinationWaiting;
        private AnklagerWatcherStuck _watcherStuck;
        private bool _watcherLookingAround;
        private float _watcherLookYaw;
        private bool _watcherPointUnreachable;
        private readonly AnklagerWatcherShipWatch _watcherShipWatch = new AnklagerWatcherShipWatch();
        /// <summary>The frame of the latest move that turned the body to its subject itself; the agent turns the body in every other frame.</summary>
        private int _watcherFacingMoveFrame = -1;

        /// <summary>Host: applies one plan step. <paramref name="point"/> is the plan's own point, for a step that goes there.</summary>
        internal void WatcherApply(in AnklagerWatcherStep step, AnklagerActor subject, Vector3 point, float dt)
        {
            if (Snapshot.Clip != step.Clip)
                HostPlayClip(step.Clip);
            if (step.Facing != AnklagerWatcherFacing.LookAround)
                _watcherLookingAround = false;

            if (step.Goal == AnklagerWatcherGoal.Hold || !WatcherGoal(step, subject, point, out Vector3 goal))
            {
                WatcherHold(step, subject, dt);
                return;
            }

            // A goal in the ship becomes the nearest point outside it; with none, it stands still rather than enter.
            // A move that faces its subject, the watch of an accused in the ship, stands, facing it, once it arrived.
            Vector3 position = transform.position;
            goal = WatcherOutsideShip(goal);
            bool watchesShip = step.Facing == AnklagerWatcherFacing.Subject;
            bool arrived = goal == position || (watchesShip && Vector3.Distance(position, goal) <= step.Tolerance + WatcherArriveSlack);
            if (watchesShip)
                WatcherNoteShipWatch(subject, goal, arrived, dt);
            if (arrived)
            {
                WatcherHold(step, subject, dt);
                return;
            }

            // A move that stays turned to its subject turns the body here; the agent leaves it alone this frame (WatcherUpdate).
            if (step.Facing == AnklagerWatcherFacing.SubjectWhileMoving)
            {
                _watcherFacingMoveFrame = Time.frameCount;
                WatcherFaceSubject(subject, dt);
            }

            WatcherMoveTo(step, goal, dt);
        }

        /// <summary>
        /// Host: <paramref name="goal"/> when it is not in the ship. Otherwise the NavMesh point just outside the
        /// ship's box, grown by the agent's radius and a metre, nearest the Anklager: sought at the goal's height,
        /// then lower (<see cref="AnklagerWatcherShip.SampleDrops"/>), the first one outside the ship's box grown by
        /// the agent's radius alone, in x and z, winning; the Anklager's own position when none is.
        /// </summary>
        internal Vector3 WatcherOutsideShip(Vector3 goal)
        {
            StartOfRound round = StartOfRound.Instance;
            RoundManager rounds = RoundManager.Instance;
            Vector3 position = transform.position;
            if (!WatcherInShip(goal))
                return goal;
            if (rounds == null || agent == null)
                return position;

            Bounds ship = round.shipBounds.bounds;
            float radius = agent.radius;
            AnklagerWatcherShip.OutsidePoint(ship.min.x, ship.min.z, ship.max.x, ship.max.z, radius + WatcherShipMargin, position.x, position.z, out float x, out float z);
            float[] drops = AnklagerWatcherShip.SampleDrops;
            for (int i = 0; i < drops.Length; i++)
            {
                Vector3 outside = rounds.GetNavMeshPosition(new Vector3(x, goal.y - drops[i], z), default, WatcherShipSampleRadius, agent.areaMask);
                // A point up to the extra metre inward of the aimed edge still keeps the body clear of the hull.
                if (rounds.GotNavMeshPositionResult
                    && AnklagerWatcherShip.OutsideFootprint(ship.min.x, ship.min.z, ship.max.x, ship.max.z, radius, outside.x, outside.z))
                {
                    return outside;
                }
            }

            return position;
        }

        /// <summary>
        /// Host, every frame of a watch of <paramref name="accused"/> in the ship from <paramref name="point"/>, the
        /// ship rule's point: with <c>DebugLogs</c> on, one line when the running behaviour starts the watch and one
        /// when it has stood there long enough to face the accused.
        /// </summary>
        internal void WatcherNoteShipWatch(AnklagerActor accused, Vector3 point, bool standing, float dt)
        {
            if (_brain == null || !Plugin.ModConfig.DebugLogs.Value || !AnklagerActors.TryGetPoints(accused, out _, out _, out Vector3 feet))
                return;

            Vector3 position = transform.position;
            AnklagerState state = _brain.State;
            switch (_watcherShipWatch.Note(Time.frameCount, state, accused, standing, dt))
            {
                case AnklagerShipWatchNote.Start:
                    Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {AnklagerWatcherShipWatch.StartLine(state, accused, point.x, point.y, point.z, Vector3.Distance(position, point))}");
                    break;
                case AnklagerShipWatchNote.Settled:
                    Plugin.Log.LogInfo($"[{Plugin.EnemyName}] {AnklagerWatcherShipWatch.SettledLine(state, accused, position.x, position.y, position.z, Vector3.Distance(position, point), transform.eulerAngles.y, WatcherYawTo(position, feet))}");
                    break;
            }
        }

        /// <summary>Host: the subject stands on the other side of the facility's walls, inside where the Anklager is outside or the reverse.</summary>
        internal bool WatcherOnOtherSide(AnklagerActor subject)
        {
            return WatcherActorOutside(subject, out bool outside) && outside != isOutside;
        }

        /// <summary>Host: what the plans measure of <paramref name="subject"/> now.</summary>
        internal AnklagerWatcherView WatcherView(AnklagerActor subject, float now)
        {
            var view = new AnklagerWatcherView
            {
                Time = now,
                Distance = float.MaxValue,
                LastKnownDistance = float.MaxValue,
                LostSeconds = now - WatcherLongAgo,
                CanTeleport = WatcherCanTeleport(now, subject),
            };
            if (!AnklagerActors.TryGetPoints(subject, out Vector3 eyes, out _, out Vector3 feet))
                return view;

            Vector3 position = transform.position;
            view.Distance = Vector3.Distance(position, feet);
            view.LastKnownDistance = view.Distance;
            if (_watcherTracks.TryGetValue(subject, out WatcherTrack track))
            {
                AnklagerWatcherMemory memory = track.Memory;
                view.Seeing = memory.Seeing;
                view.LostSeconds = now - memory.LastSeen;
                if (memory.LastSeen > WatcherLongAgo)
                    view.LastKnownDistance = Vector3.Distance(position, track.LastPos);
                view.BlindTeleports = memory.BlindTeleports;
                if (memory.BlindTeleports > 0)
                {
                    view.SinceTeleport = now - memory.LastTeleport;
                    view.LeadDistance = Vector3.Distance(position, track.Lead);
                }
            }

            view.SubjectInShip = WatcherInShip(feet);

            Vector3 aim = WatcherAim(subject);
            Vector3 toEye = WatcherEye() - eyes;
            view.Watched = AnklagerWatcherSight.LooksAt(aim.x, aim.y, aim.z, toEye.x, toEye.y, toEye.z);
            return view;
        }

        /// <summary>Host: what the plans measure of their own point now: how far it is and whether a path leads there.</summary>
        internal AnklagerWatcherView WatcherPointView(Vector3 point, float now)
        {
            return new AnklagerWatcherView
            {
                Time = now,
                LostSeconds = now - WatcherLongAgo,
                PointDistance = Vector3.Distance(transform.position, point),
                PointUnreachable = _watcherPointUnreachable,
                CanTeleport = WatcherCanTeleport(now, AnklagerActor.None),
            };
        }

        /// <summary>Host: a plan starts going to a new point of its own; no failure is known yet.</summary>
        internal void WatcherBeginPoint()
        {
            _watcherPointUnreachable = false;
        }

        /// <summary>
        /// Host: a NavMesh point in a random direction, a wander's distance away, outside the ship. False, with the
        /// point marked unreachable, when none is found.
        /// </summary>
        internal bool WatcherPickWanderPoint(out Vector3 point)
        {
            WatcherBeginPoint();
            Vector3 position = transform.position;
            point = position;
            float angle = _watcherDice.Next() * 2f * Mathf.PI;
            float distance = _watcherDice.Range(AnklagerWatcherTuning.WanderMin, AnklagerWatcherTuning.WanderMax);
            Vector3 aim = position + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            if (agent != null && NavMesh.SamplePosition(aim, out NavMeshHit hit, WatcherSampleRadius, agent.areaMask) && !WatcherInShip(hit.position))
            {
                point = hit.position;
                return true;
            }

            _watcherPointUnreachable = true;
            return false;
        }

        private bool WatcherGoal(in AnklagerWatcherStep step, AnklagerActor subject, Vector3 point, out Vector3 goal)
        {
            goal = default;
            if (step.Goal == AnklagerWatcherGoal.Point)
            {
                if (agent == null || !NavMesh.SamplePosition(point, out NavMeshHit hit, WatcherSampleRadius, agent.areaMask))
                {
                    _watcherPointUnreachable = true;
                    return false;
                }

                goal = hit.position;
                return true;
            }

            if (!AnklagerActors.TryGetPoints(subject, out _, out _, out Vector3 feet))
                return false;

            switch (step.Goal)
            {
                case AnklagerWatcherGoal.FollowSpot:
                    // On the Anklager's side of the subject; standing on it, behind the subject.
                    Vector3 away = transform.position - feet;
                    away.y = 0f;
                    if (away.sqrMagnitude < 0.0001f)
                    {
                        away = -WatcherActorForward(subject);
                        away.y = 0f;
                    }

                    goal = away.sqrMagnitude < 0.0001f ? feet : feet + away.normalized * step.Separation;
                    return true;
                case AnklagerWatcherGoal.LastKnown:
                    goal = _watcherTracks.TryGetValue(subject, out WatcherTrack track) && track.Memory.LastSeen > WatcherLongAgo ? track.LastPos : feet;
                    return true;
                case AnklagerWatcherGoal.Lead:
                    goal = _watcherTracks.TryGetValue(subject, out WatcherTrack lead) && lead.Memory.BlindTeleports > 0 ? lead.Lead : feet;
                    return true;
                default:
                    goal = feet;
                    return true;
            }
        }

        private void WatcherHold(in AnklagerWatcherStep step, AnklagerActor subject, float dt)
        {
            HostStop();
            _watcherStuck = default;
            switch (step.Facing)
            {
                case AnklagerWatcherFacing.Subject:
                case AnklagerWatcherFacing.SubjectWhileMoving:
                    WatcherFaceSubject(subject, dt);
                    break;
                case AnklagerWatcherFacing.LookAround:
                    if (!_watcherLookingAround)
                    {
                        _watcherLookingAround = true;
                        _watcherLookYaw = transform.eulerAngles.y;
                    }

                    _watcherLookYaw = Mathf.Repeat(_watcherLookYaw + step.TurnBy, 360f);
                    WatcherTurnTowards(_watcherLookYaw, dt);
                    break;
            }
        }

        private void WatcherMoveTo(in AnklagerWatcherStep step, Vector3 goal, float dt)
        {
            if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            {
                if (_watcherStuck.Update(true, dt))
                    WatcherRecover();
                return;
            }

            AnklagerConfig config = Plugin.ModConfig;
            agent.speed = WatcherPaceSpeed(step.Pace) * config.SpeedFactor.Value * step.SpeedShare * AnklagerSeams.Judgement.SpeedFactor(this);
            agent.stoppingDistance = step.Tolerance;
            agent.isStopped = false;
            if (!moveTowardsDestination || (goal - destination).sqrMagnitude > WatcherRepathDistance * WatcherRepathDistance)
            {
                SetDestinationToPosition(goal);
                _watcherDestinationWaiting = true;
            }

            // Until the agent has the destination its path is an old one: nothing is judged from it, and the stuck
            // count holds rather than starting over, so a target that keeps moving does not hide a stuck agent.
            if (agent.pathPending || _watcherDestinationWaiting)
                return;

            if (step.Goal == AnklagerWatcherGoal.Point && agent.pathStatus != NavMeshPathStatus.PathComplete)
                _watcherPointUnreachable = true;

            // Progress is judged against the destination it submitted, not the end of the agent's path: a partial
            // path ends short of it, and standing at that end is no progress.
            bool failing = agent.pathStatus == NavMeshPathStatus.PathInvalid
                || (agent.velocity.sqrMagnitude < 0.0025f && Vector3.Distance(transform.position, destination) > step.Tolerance + WatcherArriveSlack);
            if (_watcherStuck.Update(failing, dt))
                WatcherRecover();
        }

        partial void WatcherAIInterval()
        {
            // Vanilla's interval has just handed the destination to the agent; in a special animation it hands nothing.
            if (!inSpecialAnimation)
                _watcherDestinationWaiting = false;
        }

        /// <summary>
        /// A move failed too long: it teleports near its accused target, out of the target's sight, when the target's
        /// memory allows it (<see cref="AnklagerWatcherMemory.RecoveryMayTeleport"/>: never while the target is in the
        /// ship, and after teleports that found nothing only once the doubled wait has passed); else, or when the
        /// teleport is refused, it steps onto the nearest NavMesh, never into the ship or the mineshaft elevator's car.
        /// The stuck count starts again after each recovery, so a move that keeps failing recovers once per
        /// <see cref="AnklagerWatcherTuning.StuckSeconds"/>.
        /// </summary>
        private void WatcherRecover()
        {
            AnklagerActor target = _watcherChoice.Target;
            if (!target.IsNone && WatcherRecoveryMayTeleport(target, Time.time)
                && WatcherTryTeleport(AnklagerTeleportMode.Concealed, target, AnklagerActor.None, false))
            {
                return;
            }

            if (agent != null && NavMesh.SamplePosition(transform.position, out NavMeshHit hit, AnklagerWatcherTuning.NudgeRadius, agent.areaMask)
                && !WatcherInShip(hit.position) && !WatcherInElevator(hit.position))
            {
                WatcherRelocate(hit.position);
            }
        }

        private bool WatcherRecoveryMayTeleport(AnklagerActor target, float now)
        {
            bool inShip = AnklagerActors.TryGetPoints(target, out _, out _, out Vector3 feet) && WatcherInShip(feet);
            AnklagerWatcherMemory memory = _watcherTracks.TryGetValue(target, out WatcherTrack track) ? track.Memory : AnklagerWatcherMemory.Unseen;
            return memory.RecoveryMayTeleport(inShip, now);
        }

        /// <summary>Host, every frame: an Anklager that ended up in the ship is put just outside it, never into the mineshaft elevator's car.</summary>
        private void WatcherShipGuard()
        {
            Vector3 position = transform.position;
            if (WatcherTeleporting || !WatcherInShip(position))
                return;

            Vector3 outside = WatcherOutsideShip(position);
            if (outside != position && !WatcherInElevator(outside))
                WatcherRelocate(outside);
        }

        private static float WatcherPaceSpeed(AnklagerWatcherPace pace)
        {
            AnklagerConfig config = Plugin.ModConfig;
            switch (pace)
            {
                case AnklagerWatcherPace.Stalking:
                    return config.SpeedStalking.Value;
                case AnklagerWatcherPace.Enraged:
                    return config.SpeedEnraged.Value;
                default:
                    return config.SpeedPeaceful.Value;
            }
        }

        /// <summary>The ship as vanilla tests a player's position against it.</summary>
        private static bool WatcherInShip(Vector3 point)
        {
            StartOfRound round = StartOfRound.Instance;
            return round != null && round.shipBounds != null && round.shipBounds.bounds.Contains(point + Vector3.up * 0.25f);
        }

        /// <summary>False for an actor that is gone. A player is outside while not in the facility; an enemy by its own flag.</summary>
        private static bool WatcherActorOutside(AnklagerActor actor, out bool outside)
        {
            outside = false;
            if (actor.IsPlayer)
            {
                PlayerControllerB player = AnklagerActors.Player(actor);
                if (player == null)
                    return false;

                outside = !player.isInsideFactory;
                return true;
            }

            EnemyAI enemy = AnklagerActors.Enemy(actor);
            if (enemy == null)
                return false;

            outside = enemy.isOutside;
            return true;
        }

        /// <summary>Where the actor looks: a player's camera, an enemy's eye or else its body.</summary>
        private static Vector3 WatcherAim(AnklagerActor actor)
        {
            if (actor.IsPlayer)
            {
                PlayerControllerB player = AnklagerActors.Player(actor);
                if (player == null)
                    return Vector3.zero;

                return player.gameplayCamera != null ? player.gameplayCamera.transform.forward : player.transform.forward;
            }

            EnemyAI enemy = AnklagerActors.Enemy(actor);
            if (enemy == null)
                return Vector3.zero;

            return enemy.eye != null ? enemy.eye.forward : enemy.transform.forward;
        }

        private static Vector3 WatcherActorForward(AnklagerActor actor)
        {
            if (actor.IsPlayer)
            {
                PlayerControllerB player = AnklagerActors.Player(actor);
                return player != null ? player.transform.forward : Vector3.zero;
            }

            EnemyAI enemy = AnklagerActors.Enemy(actor);
            return enemy != null ? enemy.transform.forward : Vector3.zero;
        }

        private static float WatcherYawTo(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        /// <summary>Turns the body toward <paramref name="yaw"/> at its turn rate; vanilla's rotation sync sends the yaw to the clients.</summary>
        private void WatcherTurnTowards(float yaw, float dt)
        {
            float turned = Mathf.MoveTowardsAngle(transform.eulerAngles.y, yaw, AnklagerWatcherTuning.TurnDegreesPerSecond * dt);
            transform.rotation = Quaternion.Euler(0f, turned, 0f);
        }

        /// <summary>
        /// Turns the body toward the subject's feet at its turn rate. A subject that is gone (dead, left or
        /// despawned), or within 1 cm across (straight above or below), leaves the heading as it is.
        /// </summary>
        private void WatcherFaceSubject(AnklagerActor subject, float dt)
        {
            if (!AnklagerActors.IsPresent(subject) || !AnklagerActors.TryGetPoints(subject, out _, out _, out Vector3 feet))
                return;

            Vector3 position = transform.position;
            float x = feet.x - position.x;
            float z = feet.z - position.z;
            if (x * x + z * z >= 0.0001f)
                WatcherTurnTowards(WatcherYawTo(position, feet), dt);
        }
    }
}

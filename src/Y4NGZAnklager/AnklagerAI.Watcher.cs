using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZAnklager
{
    // The watcher on the Anklager. Every machine follows the side it stands on (inside or outside) and picks its
    // movement clip from how fast it moves. The host perceives who is near and whom it sees, chooses whom it
    // accuses, keeps the glow of the watcher's states, sends the spawn survey line, times the world whispers and
    // hears crimes near it. The pure rules of Logic/AnklagerWatcher*.cs decide; this file measures and applies.
    public sealed partial class AnklagerAI
    {
        /// <summary>A time long before any round: an actor never seen, a teleport that never happened.</summary>
        private const float WatcherLongAgo = AnklagerWatcherMemory.Never;
        private const int WatcherFirstBufferLength = 8;

        /// <summary>The host's physics for the line test; one cast at a time, on the main thread.</summary>
        private static readonly WatcherLineCaster WatcherLine = new WatcherLineCaster();

        /// <summary>The host's side: true outside the facility. A late joiner gets it with the spawn.</summary>
        private readonly NetworkVariable<bool> _watcherOutside = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private float _watcherGaitSpeed;
        private Vector3 _watcherGaitLast;

        // Host only: set up in WatcherInstallBehaviours.
        private bool _watcherHost;
        private IAnklagerWatcherDice _watcherDice;
        private AnklagerWatcherTargetChoice _watcherChoice;
        private AnklagerWatcherLook _watcherLook;
        private Dictionary<AnklagerActor, WatcherTrack> _watcherTracks;
        private HashSet<AnklagerActor> _watcherFighting;
        private List<AnklagerActor> _watcherGone;
        private AnklagerWatcherNearby[] _watcherNearby;
        private int _watcherNearbyCount;
        private AnklagerWatcherCandidate[] _watcherCandidates;
        private int _watcherCandidateCount;
        private bool _watcherSomeoneNearby;
        private float _watcherNextPerceive;
        private float _watcherNextTarget;
        private float _watcherGlow;
        private float _watcherAwakensAt;
        private bool _watcherAwakensSent;
        private AnklagerActor _watcherLookWritten;
        private IAnklagerWitness _watcherWitness;
        private readonly AnklagerWatcherHeardScene _watcherHeard = new AnklagerWatcherHeardScene();
        private float _watcherNextWhisper;

        /// <summary>Host: the watcher is set up and answers the seam.</summary>
        internal bool WatcherHosting => _watcherHost;

        /// <summary>Host: whom this Anklager accuses; none for nobody. Kept state, read every frame.</summary>
        internal AnklagerActor WatcherTarget => _watcherHost ? _watcherChoice.Target : AnklagerActor.None;

        /// <summary>Host: at the last perception a player, or a creature while it observes creatures, was within the detection range.</summary>
        internal bool WatcherSomeoneNearby => _watcherHost && _watcherSomeoneNearby;

        /// <summary>Host: where the heard scene it took last lies.</summary>
        internal Vector3 WatcherInvestigatePoint { get; private set; }

        /// <summary>What the last perceptions saw of one actor, and the teleports toward it since.</summary>
        private struct WatcherTrack
        {
            internal AnklagerWatcherMemory Memory;
            /// <summary>The feet when last seen.</summary>
            internal Vector3 LastPos;
            /// <summary>The NavMesh point by its feet when the latest teleport toward it began.</summary>
            internal Vector3 Lead;
        }

        partial void WatcherInstallBehaviours()
        {
            _watcherDice = new AnklagerWatcherRandomDice();
            _watcherChoice = new AnklagerWatcherTargetChoice();
            _watcherLook = new AnklagerWatcherLook();
            _watcherTracks = new Dictionary<AnklagerActor, WatcherTrack>();
            _watcherFighting = new HashSet<AnklagerActor>();
            _watcherGone = new List<AnklagerActor>();
            _watcherNearby = new AnklagerWatcherNearby[WatcherFirstBufferLength];
            _watcherCandidates = new AnklagerWatcherCandidate[WatcherFirstBufferLength];
            _watcherPath = new NavMeshPath();
            _watcherHost = true;

            SetBehaviour(AnklagerState.Dormant, new AnklagerWatcherDormant(this, _watcherDice));
            SetBehaviour(AnklagerState.Observing, new AnklagerWatcherObserving(this, _watcherDice));
            SetBehaviour(AnklagerState.Suspicious, new AnklagerWatcherSuspicious(this, _watcherDice));
            SetBehaviour(AnklagerState.Stalking, new AnklagerWatcherStalking(this, _watcherDice));
            SetBehaviour(AnklagerState.Enraged, new AnklagerWatcherEnraged(this, _watcherDice));
        }

        partial void WatcherNetworkSpawn()
        {
            if (!_watcherHost)
                return;

            IAnklagerWitness witness = AnklagerSeams.Witness;
            witness.Harmed += WatcherOnHarmed;
            witness.CrimeCommitted += WatcherOnCrimeCommitted;
            witness.CrimePerceived += WatcherOnCrimePerceived;
            witness.Forgiven += WatcherOnForgiven;
            _watcherWitness = witness;

            float now = Time.time;
            _watcherLook.BeginSurvey(now);
            _watcherAwakensAt = now + AnklagerChatLines.AwakensDelaySeconds;
            _watcherNextWhisper = now + AnklagerWatcherTuning.WhisperFirstSeconds;
            WatcherStartTeleportClock(now);
        }

        partial void WatcherStart()
        {
            _watcherGaitLast = transform.position;
            if (!_watcherHost)
                return;

            if (agent != null)
            {
                // A NavMeshAgent has no step height of its own: the NavMesh bake sets the climb.
                agent.acceleration = AnklagerWatcherTuning.Acceleration * Plugin.ModConfig.SpeedFactor.Value;
                agent.angularSpeed = AnklagerWatcherTuning.TurnDegreesPerSecond;
                agent.autoBraking = true;
            }

            _watcherOutside.Value = isOutside;
        }

        partial void WatcherUpdate(float dt)
        {
            // First, after the brain's tick: the agent turns the body along its path, except in a frame whose move
            // turned the body to its subject itself (WatcherApply).
            if (_watcherHost && IsServer && agent != null)
                agent.updateRotation = _watcherFacingMoveFrame != Time.frameCount;

            bool outside = _watcherOutside.Value;
            if (isOutside != outside)
                SetEnemyOutside(outside);
            WatcherGait(dt);
            if (!_watcherHost || !IsServer)
                return;

            float now = Time.time;
            WatcherTeleportStep(now);
            WatcherShipGuard();
            if (now >= _watcherNextPerceive)
            {
                _watcherNextPerceive = now + AnklagerWatcherTuning.PerceiveSeconds;
                WatcherPerceive(now);
            }

            if (now >= _watcherNextTarget)
            {
                _watcherNextTarget = now + AnklagerWatcherTuning.TargetSeconds;
                WatcherChooseTarget(now);
            }

            WatcherGlowStep(dt);
            WatcherSurveyLine(now);
            WatcherWhisperStep(now);
        }

        partial void WatcherShutdown()
        {
            if (_watcherWitness != null)
            {
                _watcherWitness.Harmed -= WatcherOnHarmed;
                _watcherWitness.CrimeCommitted -= WatcherOnCrimeCommitted;
                _watcherWitness.CrimePerceived -= WatcherOnCrimePerceived;
                _watcherWitness.Forgiven -= WatcherOnForgiven;
                _watcherWitness = null;
            }

            WatcherDropTeleport();
            _watcherHost = false;
        }

        /// <summary>
        /// Host: the eye follows <paramref name="actor"/>. Written only when the watcher's own look changes, so a look
        /// another part set stays until then, or when the snapshot has none while the watcher wants one (the core
        /// clears a look whose actor is gone).
        /// </summary>
        internal void WatcherWriteLook(AnklagerActor actor)
        {
            if (actor == _watcherLookWritten && !(Snapshot.LookAt.IsNone && !actor.IsNone))
                return;

            _watcherLookWritten = actor;
            HostSetLookAt(actor);
        }

        /// <summary>Host: takes the heard scene when one is waiting and fresh; its point becomes <see cref="WatcherInvestigatePoint"/>.</summary>
        internal bool WatcherTakeHeardScene(float now)
        {
            if (!_watcherHeard.Take(now, out float x, out float y, out float z))
                return false;

            WatcherInvestigatePoint = new Vector3(x, y, z);
            if (Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Heard a crime at {WatcherInvestigatePoint}; it goes to look.");
            return true;
        }

        /// <summary>Host: the actor to observe now, from the actors the last perception found within the detection range.</summary>
        internal AnklagerActor WatcherPickObserved(float now)
        {
            AnklagerConfig config = Plugin.ModConfig;
            return _watcherLook.PickObserved(now, _watcherNearby, _watcherNearbyCount, config.DetectionRange.Value, config.ObserveCreatures.Value, _watcherDice);
        }

        /// <summary>Host: where the calm eye rests now.</summary>
        internal AnklagerActor WatcherLookAt(float now) => _watcherLook.LookAt(now);

        /// <summary>Host: when a glance check is due, marks the nearby actors in the glance's wide view and lets the look pick one.</summary>
        internal void WatcherGlance(float now)
        {
            AnklagerConfig config = Plugin.ModConfig;
            if (!_watcherLook.GlanceDue(now, config.ObserveCreatures.Value))
                return;

            float range = _watcherLook.GlanceRange(now, config.DetectionRange.Value);
            Vector3 origin = WatcherEye();
            Vector3 forward = transform.forward;
            for (int i = 0; i < _watcherNearbyCount; i++)
            {
                ref AnklagerWatcherNearby entry = ref _watcherNearby[i];
                entry.InGlanceView = false;
                if (entry.Distance > range || !AnklagerActors.TryGetPoints(entry.Actor, out Vector3 eyes, out _, out _))
                    continue;

                Vector3 line = eyes - origin;
                entry.InGlanceView = AnklagerWatcherSight.InView(line.x, line.y, line.z, forward.x, forward.z, range, wide: true)
                    && WatcherLineClear(origin, eyes);
            }

            _watcherLook.Glance(now, _watcherNearby, _watcherNearbyCount, _watcherDice);
        }

        /// <summary>
        /// Host: the actor's eyes or centre are in the sight cone, or it stands close by, within the sight range,
        /// and nothing solid blocks the line. A player must be present; an enemy only needs to exist, since a body
        /// is evidence.
        /// </summary>
        internal bool WatcherCanSee(AnklagerActor actor)
        {
            if (!WatcherSightSubject(actor) || !AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out Vector3 centre, out _))
                return false;

            return WatcherSees(WatcherEye(), transform.forward, WatcherSightRange(), eyes, centre);
        }

        /// <summary>Host: as <see cref="WatcherCanSee(AnklagerActor)"/>, in any direction.</summary>
        internal bool WatcherCanSeeAround(AnklagerActor actor)
        {
            if (!WatcherSightSubject(actor) || !AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out Vector3 centre, out _))
                return false;

            Vector3 origin = WatcherEye();
            float range = WatcherSightRange();
            if ((eyes - origin).sqrMagnitude > range * range)
                return false;

            return WatcherLineClear(origin, eyes) || WatcherLineClear(origin, centre);
        }

        /// <summary>Host: the point is in the sight cone, or close by, within the sight range, and nothing solid blocks the line.</summary>
        internal bool WatcherCanSee(Vector3 point)
        {
            Vector3 origin = WatcherEye();
            Vector3 forward = transform.forward;
            Vector3 line = point - origin;
            return AnklagerWatcherSight.InView(line.x, line.y, line.z, forward.x, forward.z, WatcherSightRange())
                && WatcherLineClear(origin, point);
        }

        private static bool WatcherSightSubject(AnklagerActor actor)
        {
            return actor.IsPlayer ? AnklagerActors.IsPresent(actor) : AnklagerActors.Enemy(actor) != null;
        }

        private static bool WatcherSees(Vector3 origin, Vector3 forward, float range, Vector3 eyes, Vector3 centre)
        {
            Vector3 line = eyes - origin;
            return AnklagerWatcherSight.InView(line.x, line.y, line.z, forward.x, forward.z, range)
                && (WatcherLineClear(origin, eyes) || WatcherLineClear(origin, centre));
        }

        private static float WatcherSightRange()
        {
            AnklagerConfig config = Plugin.ModConfig;
            return AnklagerWatcherSight.Range(config.DetectionRange.Value, config.WitnessDistance.Value);
        }

        /// <summary>
        /// Nothing solid lies on the line: vanilla's enemy sight mask (default, room, colliders, terrain, vehicle;
        /// closed doors are on it), triggers ignored. Players and creatures never block, this Anklager included,
        /// however many stand on the line (<see cref="AnklagerWatcherSight.LineClear"/>).
        /// </summary>
        private static bool WatcherLineClear(Vector3 from, Vector3 to)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return false;

            Vector3 line = to - from;
            float length = line.magnitude;
            if (length < 0.001f)
                return true;

            WatcherLine.Origin = from;
            WatcherLine.Direction = line / length;
            WatcherLine.Mask = round.collidersAndRoomMaskAndDefault;
            return AnklagerWatcherSight.LineClear(WatcherLine, length);
        }

        /// <summary>The sight origin.</summary>
        private Vector3 WatcherEye()
        {
            return Eyes != null ? Eyes.position : transform.position + Vector3.up * (0.9f * agent.height);
        }

        /// <summary>The head, where a burst and a landing's line of fire start.</summary>
        private Vector3 WatcherHead()
        {
            return HeadGlow != null ? HeadGlow.position : transform.position + Vector3.up * (0.9f * agent.height);
        }

        /// <summary>Every machine: the movement clip from the horizontal speed, while no fixed clip plays.</summary>
        private void WatcherGait(float dt)
        {
            Vector3 position = transform.position;
            float dx = position.x - _watcherGaitLast.x;
            float dz = position.z - _watcherGaitLast.z;
            _watcherGaitLast = position;
            _watcherGaitSpeed = AnklagerWatcherGait.Measure(_watcherGaitSpeed, Mathf.Sqrt(dx * dx + dz * dz), dt);
            if (Snapshot.Clip == AnklagerClip.Locomotion)
                ShowClip(AnklagerWatcherGait.Clip(_watcherGaitSpeed, out float rate), rate);
        }

        /// <summary>
        /// Host: who is present, whom it sees, who stands within the detection range, and the actors gone for good.
        /// </summary>
        private void WatcherPerceive(float now)
        {
            AnklagerConfig config = Plugin.ModConfig;
            float detection = config.DetectionRange.Value;
            bool creatures = config.ObserveCreatures.Value;
            Vector3 position = transform.position;
            Vector3 origin = WatcherEye();
            Vector3 forward = transform.forward;
            float sightRange = WatcherSightRange();
            _watcherNearbyCount = 0;
            _watcherSomeoneNearby = false;

            StartOfRound round = StartOfRound.Instance;
            PlayerControllerB[] players = round != null ? round.allPlayerScripts : null;
            if (players != null)
            {
                for (int i = 0; i < players.Length; i++)
                {
                    AnklagerActor actor = AnklagerActors.From(players[i]);
                    if (!AnklagerActors.IsPresent(actor))
                        continue;

                    float distance = WatcherObserve(actor, now, position, origin, forward, sightRange);
                    if (distance <= detection)
                    {
                        _watcherSomeoneNearby = true;
                        WatcherAddNearby(actor, distance);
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
                    AnklagerActor actor = AnklagerActors.From(enemy);
                    if (actor.IsNone || enemy.isEnemyDead)
                        continue;

                    float distance = WatcherObserve(actor, now, position, origin, forward, sightRange);
                    if (distance <= detection)
                    {
                        if (creatures)
                            _watcherSomeoneNearby = true;
                        WatcherAddNearby(actor, distance);
                    }
                }
            }

            WatcherPrune();
        }

        /// <summary>Updates the actor's track and returns its distance, feet to feet; infinity for an actor without points.</summary>
        private float WatcherObserve(AnklagerActor actor, float now, Vector3 position, Vector3 origin, Vector3 forward, float sightRange)
        {
            if (!AnklagerActors.TryGetPoints(actor, out Vector3 eyes, out Vector3 centre, out Vector3 feet))
                return float.PositiveInfinity;

            float distance = Vector3.Distance(position, feet);
            if (!_watcherTracks.TryGetValue(actor, out WatcherTrack track))
                track.Memory = AnklagerWatcherMemory.Unseen;

            if (track.Memory.Perceive(distance <= sightRange && WatcherSees(origin, forward, sightRange, eyes, centre), now))
                track.LastPos = feet;

            _watcherTracks[actor] = track;
            return distance;
        }

        /// <summary>
        /// A teleport toward <paramref name="target"/> begins: until it is seen again it is sought at
        /// <paramref name="lead"/>, the NavMesh point by where it stands now.
        /// </summary>
        private void WatcherNoteLead(AnklagerActor target, Vector3 lead, float now)
        {
            if (!_watcherTracks.TryGetValue(target, out WatcherTrack track))
                track.Memory = AnklagerWatcherMemory.Unseen;

            track.Memory.Teleported(now);
            track.Lead = lead;
            _watcherTracks[target] = track;
        }

        private void WatcherAddNearby(AnklagerActor actor, float distance)
        {
            if (_watcherNearbyCount == _watcherNearby.Length)
                Array.Resize(ref _watcherNearby, _watcherNearby.Length * 2);

            _watcherNearby[_watcherNearbyCount++] = new AnklagerWatcherNearby
            {
                Actor = actor,
                Distance = distance,
                Fighting = _watcherFighting.Contains(actor),
            };
        }

        /// <summary>Forgets the actors that left for good, so a later actor with the same id starts clean.</summary>
        private void WatcherPrune()
        {
            _watcherGone.Clear();
            foreach (KeyValuePair<AnklagerActor, WatcherTrack> pair in _watcherTracks)
            {
                if (WatcherGoneForGood(pair.Key))
                    _watcherGone.Add(pair.Key);
            }

            foreach (AnklagerActor actor in _watcherFighting)
            {
                if (WatcherGoneForGood(actor))
                    _watcherGone.Add(actor);
            }

            for (int i = 0; i < _watcherGone.Count; i++)
            {
                AnklagerActor actor = _watcherGone[i];
                _watcherTracks.Remove(actor);
                _watcherFighting.Remove(actor);
                _watcherChoice.Forget(actor);
                _watcherLook.Forget(actor);
            }
        }

        /// <summary>An enemy that despawned, or a player slot that is empty or disconnected; a dead player keeps its slot.</summary>
        private static bool WatcherGoneForGood(AnklagerActor actor)
        {
            if (actor.IsEnemy)
                return AnklagerActors.Enemy(actor) == null;

            PlayerControllerB player = AnklagerActors.Player(actor);
            return player == null || (!player.isPlayerControlled && !player.isPlayerDead);
        }

        /// <summary>Host: every present actor with its score and stage in this Anklager's ledger, then the choice.</summary>
        private void WatcherChooseTarget(float now)
        {
            _watcherCandidateCount = 0;
            StartOfRound round = StartOfRound.Instance;
            PlayerControllerB[] players = round != null ? round.allPlayerScripts : null;
            if (players != null)
            {
                for (int i = 0; i < players.Length; i++)
                {
                    AnklagerActor actor = AnklagerActors.From(players[i]);
                    if (AnklagerActors.IsPresent(actor))
                        WatcherAddCandidate(actor, true);
                }
            }

            bool judgeMonsters = Plugin.ModConfig.JudgeMonsters.Value;
            RoundManager rounds = RoundManager.Instance;
            List<EnemyAI> enemies = rounds != null ? rounds.SpawnedEnemies : null;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    EnemyAI enemy = enemies[i];
                    AnklagerActor actor = AnklagerActors.From(enemy);
                    if (!actor.IsNone && !enemy.isEnemyDead)
                        WatcherAddCandidate(actor, judgeMonsters && AnklagerSeams.Judgement.CanBeJudged(actor));
                }
            }

            AnklagerActor before = _watcherChoice.Target;
            _watcherChoice.Update(now, _watcherCandidates, _watcherCandidateCount);
            if (_watcherChoice.Target != before && Plugin.ModConfig.DebugLogs.Value)
                Plugin.Log.LogInfo($"[{Plugin.EnemyName}] Watcher target {before} -> {_watcherChoice.Target}.");
        }

        private void WatcherAddCandidate(AnklagerActor actor, bool judged)
        {
            if (_watcherCandidateCount == _watcherCandidates.Length)
                Array.Resize(ref _watcherCandidates, _watcherCandidates.Length * 2);

            _watcherCandidates[_watcherCandidateCount++] = new AnklagerWatcherCandidate
            {
                Actor = actor,
                Score = AnklagerSeams.Ledger.Score(this, actor),
                Stage = AnklagerSeams.Ledger.Stage(this, actor),
                Judged = judged,
            };
        }

        /// <summary>
        /// Host, in the watcher's states: eases the glow toward the state's level. A glow another part wrote (a
        /// raise, a blessing) is taken over first. The unrounded value keeps a slow fall moving at any frame rate.
        /// </summary>
        private void WatcherGlowStep(float dt)
        {
            float? target = AnklagerWatcherGlow.ForState(State);
            if (!target.HasValue)
                return;

            float shown = Snapshot.Glow;
            if (Mathf.Abs(shown - _watcherGlow) >= 0.01f)
                _watcherGlow = shown;

            _watcherGlow = AnklagerWatcherGlow.Approach(_watcherGlow, target.Value, dt);
            HostSetGlow(_watcherGlow);
        }

        /// <summary>Host, once, shortly after the spawn: whom it watches, in the chat.</summary>
        private void WatcherSurveyLine(float now)
        {
            if (_watcherAwakensSent || now < _watcherAwakensAt)
                return;

            _watcherAwakensSent = true;
            AnklagerConfig config = Plugin.ModConfig;
            float detection = config.DetectionRange.Value;
            Vector3 position = transform.position;
            int people = 0;
            int creatures = 0;
            StartOfRound round = StartOfRound.Instance;
            PlayerControllerB[] players = round != null ? round.allPlayerScripts : null;
            if (players != null)
            {
                for (int i = 0; i < players.Length; i++)
                {
                    AnklagerActor actor = AnklagerActors.From(players[i]);
                    if (AnklagerActors.IsPresent(actor) && Vector3.Distance(position, players[i].transform.position) <= detection)
                        people++;
                }
            }

            RoundManager rounds = RoundManager.Instance;
            List<EnemyAI> enemies = rounds != null ? rounds.SpawnedEnemies : null;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    EnemyAI enemy = enemies[i];
                    if (!AnklagerActors.From(enemy).IsNone && !enemy.isEnemyDead && Vector3.Distance(position, enemy.transform.position) <= detection)
                        creatures++;
                }
            }

            AnklagerChat.Send(AnklagerChatLines.Awakens(people, config.ObserveCreatures.Value ? creatures : 0));
        }

        /// <summary>Host, any state: the world whispers while its target is Suspicious or higher, the guiltier the louder and the more often.</summary>
        private void WatcherWhisperStep(float now)
        {
            AnklagerActor target = _watcherChoice.Target;
            AnklagerStage stage = target.IsNone ? AnklagerStage.Peaceful : AnklagerSeams.Ledger.Stage(this, target);
            if (!AnklagerWatcherWhispers.Due(stage, now, _watcherNextWhisper))
                return;

            HostPlaySound(AnklagerWatcherWhispers.Pick(_watcherDice), AnklagerWatcherWhispers.Volume(stage), AnklagerWatcherWhispers.Pitch(_watcherDice));
            _watcherNextWhisper = now + AnklagerWatcherWhispers.Wait(stage, _watcherDice);
        }

        private void WatcherOnHarmed(AnklagerHarm harm)
        {
            if (_watcherHost && harm.Attacker.IsEnemy)
                _watcherFighting.Add(harm.Attacker);
        }

        /// <summary>A crime near enough is heard while it is calm or suspicious; it may go to the scene.</summary>
        private void WatcherOnCrimeCommitted(AnklagerCrime crime)
        {
            if (_watcherHost)
            {
                _watcherHeard.Committed(crime.Id, crime.Position.x, crime.Position.y, crime.Position.z,
                    Vector3.Distance(transform.position, crime.Position), Plugin.ModConfig.WitnessDistance.Value, State, Time.time);
            }
        }

        /// <summary>A crime this Anklager saw or sensed is no scene to go and look at; the two events of one crime carry its Id, in either order.</summary>
        private void WatcherOnCrimePerceived(AnklagerAI anklager, AnklagerCrime crime)
        {
            if (_watcherHost && anklager == this)
                _watcherHeard.Perceived(crime.Id, crime.Perception);
        }

        private void WatcherOnForgiven(AnklagerActor actor)
        {
            if (_watcherHost)
                _watcherChoice.Forgive(actor, Time.time, Plugin.ModConfig.AngerAfterDeath.Value > 0f);
        }

        /// <summary>One line of the line test, cast from hit to hit with the nearest-hit raycast.</summary>
        private sealed class WatcherLineCaster : IAnklagerWatcherLineCaster
        {
            internal Vector3 Origin;
            internal Vector3 Direction;
            internal int Mask;

            public bool Nearest(float from, float length, out float distance, out bool character)
            {
                // A cast that starts inside a collider does not report it, so the passed one is not hit again.
                if (!Physics.Raycast(Origin + Direction * from, Direction, out RaycastHit hit, length, Mask, QueryTriggerInteraction.Ignore))
                {
                    distance = 0f;
                    character = false;
                    return false;
                }

                distance = hit.distance;
                Collider collider = hit.collider;
                character = collider == null || collider.GetComponentInParent<PlayerControllerB>() != null || collider.GetComponentInParent<EnemyAI>() != null;
                return true;
            }
        }
    }
}

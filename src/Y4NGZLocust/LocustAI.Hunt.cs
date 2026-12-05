using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZLocust
{
    // The hunt. The server decides in HuntUpdate, HuntAIInterval and the procedural attack tick, and publishes the
    // result in _huntSnapshot; every machine, the host included, presents from that snapshot
    // (LocustAI.Presentation.cs, LocustAI.Catch.cs). In Idle and Crouched the hunt does nothing beyond its
    // one-time cleanup on the way in.
    public sealed partial class LocustAI
    {
        private const float ProximityAwarenessPerScale = 4f;   // metres per unit of scale inside which it senses a player behind it
        private const float AgentAcceleration = 35f;           // reaches chase speed in under a third of a second
        private const float AgentAngularSpeed = 600f;          // degrees per second; turns through doorways without overshooting, and during attack wind-up
        private const float ProbeInterval = 0.1f;              // seconds between headroom readings; a door frame at chase speed is still read in time
        private const float ProbeRadiusScale = 0.75f;          // probe sphere radius over body radius, so walls beside it do not read as ceiling
        private const float ProbeSpacingRadii = 1.5f;          // samples are at most this many probe radii apart
        private const int MaxProbeSamples = 12;                // fixed loop bound for the look-ahead samples
        private const float MaxProbeSlope = 1f;                // rise per metre the samples follow at most; a 45 degree stair, steeper than any interior's
        private const int MiscLevelGeometryLayer = 24;         // door frames (FancyDoorMapModel) are on this layer, outside the collider masks
        private const int ProbeIgnoredLayers = (1 << 3) | (1 << 19) | (1 << 20); // Player, Enemies, PlayerRagdoll: never a ceiling
        private const int ProbeHitCapacity = 16;               // colliders one probe query reads; any one that counts is enough, and a full buffer reads low
        private const int MaxStateEdgesPerFrame = 3;           // an entry that falls back to Roam (Chase without a target, Catch without an active attack) is one more edge

        private static readonly List<LocustAI> LiveHuntInstances = new List<LocustAI>(4);
        private static bool _huntRoundResetRegistered;

        private readonly NetworkVariable<HuntSnapshot> _huntSnapshot = new NetworkVariable<HuntSnapshot>(
            HuntSnapshot.Initial, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly HuntBrain _huntBrain = new HuntBrain();
        private readonly HuntPosture _huntPosture = new HuntPosture();
        private readonly HuntSpeech _huntSpeech = new HuntSpeech(new System.Random());
        private readonly AISearchRoutine _huntSearch = new AISearchRoutine();
        private HuntBody _huntBody = new HuntBody(1f);
        private HuntSighting[] _huntSightings = System.Array.Empty<HuntSighting>();
        private bool _huntAudioReady;

        // Server only.
        private LocustState _huntServerState;
        private HuntSnapshot _huntServerSnapshot = HuntSnapshot.Initial;
        private bool _huntServerStunned;
        private bool _huntMoving;
        private float _huntProbeElapsed;
        private readonly Collider[] _huntProbeColliders = new Collider[ProbeHitCapacity];
        private readonly RaycastHit[] _huntProbeHits = new RaycastHit[ProbeHitCapacity];
        private readonly float[] _huntProbeBottoms = new float[ProbeHitCapacity];
        private readonly float[] _huntProbeTops = new float[ProbeHitCapacity];
        private readonly Collider[] _huntProbeSpanColliders = new Collider[ProbeHitCapacity];
        // The last low reading, for the crouch log line, which is built only when the posture changes. The heights
        // are world heights; the collider is null for a full buffer and is dropped once the stand line is logged.
        private int _huntLowSample;
        private int _huntLowSamples;
        private Vector3 _huntLowFloor;
        private string _huntLowKind;
        private Collider _huntLowCollider;
        private float _huntLowBottom;
        private float _huntLowTop;

        /// <summary>
        /// Server only: leaves Idle or Crouched for Roam; does nothing in a hunt state. The caller has shown the
        /// creature, and its agent is enabled and on the NavMesh.
        /// </summary>
        internal void BeginHunt()
        {
            if (!IsServer || LocustStates.IsHunt((LocustState)currentBehaviourStateIndex))
                return;

            SwitchToBehaviourState((int)LocustState.Roam);
        }

        partial void HuntStart()
        {
            // The capsule is the standing height at the model scale (docs/locust/bundle.md, "Prefab Locust").
            CapsuleCollider capsule = GetComponent<CapsuleCollider>();
            if (capsule != null)
                _huntBody = new HuntBody(capsule.height * transform.lossyScale.y / HuntBody.SourceStandHeight);
            if (creatureAnimator != null)
                _huntSpeakLayer = creatureAnimator.GetLayerIndex(SpeakLayerName);
            HuntConfigureAudio();
            EnsureHuntImpale();
        }

        // Lazily creates the per-Locust impale controller so RPCs arriving between OnNetworkSpawn() and Start()
        // (e.g. a late joiner spawning mid-lift right at release) never drop a pin or fling.
        private LocustRagdollImpale EnsureHuntImpale()
        {
            if (_huntImpale == null)
                _huntImpale = new LocustRagdollImpale(transform);
            RegisterLiveHuntInstance(this);
            return _huntImpale;
        }

        private static void RegisterLiveHuntInstance(LocustAI instance)
        {
            if (!_huntRoundResetRegistered)
            {
                _huntRoundResetRegistered = true;
                RoundReset.Register(RoundPoint.PlayersReviving, "locust impale", HuntResetAllInstancesForRound);
                RoundReset.Register(RoundPoint.PlayersRevived, "locust impale", HuntResetAllInstancesForRound);
                RoundReset.Register(RoundPoint.SessionStarting, "locust impale", HuntClearAllInstancesForSession);
                RoundReset.Register(RoundPoint.SessionEnding, "locust impale", HuntClearAllInstancesForSession);
            }

            if (!LiveHuntInstances.Contains(instance))
                LiveHuntInstances.Add(instance);
        }

        private static void UnregisterLiveHuntInstance(LocustAI instance)
        {
            LiveHuntInstances.Remove(instance);
        }

        private static void HuntResetAllInstancesForRound()
        {
            NetworkManager network = NetworkManager.Singleton;
            bool canBroadcast = network != null && network.IsListening && !network.ShutdownInProgress;
            for (int i = LiveHuntInstances.Count - 1; i >= 0; i--)
            {
                LocustAI instance = LiveHuntInstances[i];
                if (instance == null)
                {
                    LiveHuntInstances.RemoveAt(i);
                    continue;
                }

                instance.HuntOnRoundReset(canBroadcast);
            }
        }

        private static void HuntClearAllInstancesForSession()
        {
            for (int i = LiveHuntInstances.Count - 1; i >= 0; i--)
            {
                LocustAI instance = LiveHuntInstances[i];
                if (instance != null)
                    instance.HuntOnRoundReset(canBroadcast: false);
            }
            LiveHuntInstances.Clear();
        }

        // The Head bone: where the hunt sees from, what fear looks at and what a caught player's view turns to. Not
        // the viewer socket Plugin assigns to EnemyAI (the camera bone, read at the root in the Idle pose). Resolved
        // on first use on every machine. A hidden model keeps its bones, so only a destroyed or absent bone is missing.
        private Transform _huntHead;
        private bool _huntHeadSearched;
        private bool _huntHeadWarned;

        /// <summary>The Head bone's position; false, with one warning per creature, when the bone is missing.</summary>
        private bool HuntTryHeadPoint(out Vector3 point)
        {
            // A bone destroyed since the last search is searched for again.
            if (!_huntHeadSearched || (_huntHead == null && !ReferenceEquals(_huntHead, null)))
            {
                _huntHeadSearched = true;
                _huntHead = PrefabPrep.FindChildRecursive(transform, "Head");
            }

            if (_huntHead == null)
            {
                if (!_huntHeadWarned)
                {
                    _huntHeadWarned = true;
                    Plugin.Log.LogWarning("[Locust] Head bone missing: the hunt sees no one, its sight-based fear does not rise and no caught player's view turns");
                }
                point = default;
                return false;
            }

            point = _huntHead.position;
            return true;
        }

        private void HuntDropHead()
        {
            _huntHead = null;
            _huntHeadSearched = false;
        }

        partial void HuntUpdate()
        {
            if (!_huntAudioReady)
                HuntConfigureAudio();
            if (!IsSpawned)
                return;

            if (IsServer)
                HuntServerTick();
            HuntPresent();
        }

        partial void HuntNetworkDespawn()
        {
            UnregisterLiveHuntInstance(this);
            HuntDropCatch();
            HuntDropHead();
        }

        partial void HuntDestroy()
        {
            UnregisterLiveHuntInstance(this);
            HuntDropCatch();
            HuntDropHead();
        }

        // Returns false until the SoundManager exists; HuntUpdate retries until both sources are routed.
        private void HuntConfigureAudio()
        {
            _huntAudioReady = CreatureAudioSetup.ConfigureSpatial(creatureSFX) & CreatureAudioSetup.ConfigureSpatial(creatureVoice);
        }

        private void HuntServerTick()
        {
            HuntServerFollowState();
            LocustState state = _huntServerState;
            if (!LocustStates.IsHunt(state))
                return;

            bool stunned = this.IsStunned();
            StunEdge stunEdge = this.TrackStun(ref _huntServerStunned);
            if (stunEdge == StunEdge.Started)
                HuntServerStopMoving();
            if (stunned)
                this.HoldAgent();
            else if (stunEdge == StunEdge.Ended && state != LocustState.Catch)
            {
                HuntResumeAgent();
                HuntServerStartMoving(state);
            }

            if (state == LocustState.Catch)
            {
                HuntServerCatchTick(stunned);
                if (currentBehaviourStateIndex != (int)state)
                    return;
            }
            else if (!stunned && HuntServerTryBeginAttack(state))
            {
                return;
            }

            // Keep crouch posture locked through an active strike so CrouchStab never stands under a low ceiling.
            if (state != LocustState.Catch)
                HuntServerProbe(state, Time.deltaTime);

            bool holding = stunned || state == LocustState.Catch;
            float speed = HuntTargetSpeed(state);
            if (!holding && agent != null)
                agent.speed = speed;
            _huntMoving = !holding && HuntGait.UpdateMoving(_huntMoving, HuntAgentGroundSpeed(), in _huntBody);

            LocustConfig config = Plugin.ModConfig;
            int line = _huntSpeech.Tick(Time.timeAsDouble, !holding, config.SpeechIntervalMin.Value, config.SpeechIntervalMax.Value);
            if (line > 0)
            {
                _huntServerSnapshot.SpeechLine = (byte)line;
                _huntServerSnapshot.SpeechSeq++;
            }

            _huntServerSnapshot.State = (byte)state;
            _huntServerSnapshot.Crouched = _huntPosture.Crouched;
            _huntServerSnapshot.Moving = _huntMoving;
            _huntServerSnapshot.MoveSpeedCm = (ushort)Mathf.RoundToInt(speed * 100f);
            HuntPublish();
        }

        // Runs the entry of every state switch since the last frame, whoever made it: BeginHunt, the brain,
        // the catch, or the Pilot's set_state.
        private void HuntServerFollowState()
        {
            for (int i = 0; i < MaxStateEdgesPerFrame && currentBehaviourStateIndex != (int)_huntServerState; i++)
            {
                LocustState from = _huntServerState;
                _huntServerState = (LocustState)currentBehaviourStateIndex;
                HuntServerEnter(from, _huntServerState);
            }
        }

        private void HuntServerEnter(LocustState from, LocustState to)
        {
            int slot = to == LocustState.Chase ? _huntBrain.TargetSlot
                : to == LocustState.Catch ? _huntServerSnapshot.VictimSlot
                : -1;
            Plugin.Log.LogInfo($"[Locust] state {from} -> {to} (target {slot})");

            if (_huntAttack.Active && to != LocustState.Catch)
                HuntAbortAttack("aborted (left Catch)", switchToRoam: false);

            if (!LocustStates.IsHunt(to))
            {
                if (LocustStates.IsHunt(from))
                    HuntServerStop();
                // The sequence numbers carry on, so a machine that never sees this snapshot still reads the
                // next attack, impale or speech line as new.
                byte catchSeq = _huntServerSnapshot.CatchSeq;
                byte impaleSeq = _huntServerSnapshot.ImpaleSeq;
                byte speechSeq = _huntServerSnapshot.SpeechSeq;
                _huntServerSnapshot = HuntSnapshot.Initial;
                _huntServerSnapshot.State = (byte)to;
                _huntServerSnapshot.CatchSeq = catchSeq;
                _huntServerSnapshot.ImpaleSeq = impaleSeq;
                _huntServerSnapshot.SpeechSeq = speechSeq;
                HuntPublish();
                return;
            }

            if (!LocustStates.IsHunt(from))
            {
                _huntServerStunned = false;
                _huntProbeElapsed = 0f;
                LocustConfig config = Plugin.ModConfig;
                _huntSpeech.Schedule(Time.timeAsDouble, config.SpeechIntervalMin.Value, config.SpeechIntervalMax.Value);
            }

            switch (to)
            {
                case LocustState.Roam:
                    HuntResumeAgent();
                    _huntBrain.Reset();
                    movingTowardsTargetPlayer = false;
                    targetPlayer = null;
                    HuntServerStartMoving(LocustState.Roam);
                    break;

                case LocustState.Chase:
                    if (VictimRpc.FromSlot(_huntBrain.TargetSlot) == null)
                    {
                        Plugin.Log.LogInfo("[Locust] chase has no target; back to Roam");
                        SwitchToBehaviourState((int)LocustState.Roam);
                        break;
                    }

                    HuntResumeAgent();
                    HuntServerStartMoving(LocustState.Chase);
                    break;

                case LocustState.Catch:
                    if (!_huntAttack.Active)
                    {
                        Plugin.Log.LogInfo("[Locust] catch has no active attack; back to Roam");
                        SwitchToBehaviourState((int)LocustState.Roam);
                    }
                    break;
            }
        }

        // Leaving the hunt for Idle or Crouched: everything the hunt drives stops, the agent is held at speed 0 as
        // the prefab leaves it, and any active attack clears cleanly.
        private void HuntServerStop()
        {
            HuntServerStopMoving();
            targetPlayer = null;
            if (agent != null)
                agent.speed = 0f;
            this.HoldAgent();
            _huntBrain.Reset();
            _huntPosture.Reset();
            _huntAttack.Reset();
            _huntHasPrevBladePose = false;
            _huntImpale?.ReleaseGentleDrop();
            _huntMoving = false;
            _huntServerStunned = false;
        }

        // Roam walks the vanilla search; Chase follows the brain's target. Nothing while stunned: the stun's
        // end starts it.
        private void HuntServerStartMoving(LocustState state)
        {
            if (this.IsStunned())
                return;

            if (state == LocustState.Roam)
            {
                moveTowardsDestination = true;
                StartSearch(transform.position, _huntSearch);
                return;
            }

            PlayerControllerB target = VictimRpc.FromSlot(_huntBrain.TargetSlot);
            if (state != LocustState.Chase || target == null)
                return;

            moveTowardsDestination = true;
            StopSearch(currentSearch, clear: false);
            SetMovingTowardsTargetPlayer(target);
        }

        // While this holds, neither the search, vanilla's player follow nor DoAIInterval writes a destination.
        private void HuntServerStopMoving()
        {
            StopSearch(currentSearch, clear: false);
            movingTowardsTargetPlayer = false;
            moveTowardsDestination = false;
        }

        private void HuntResumeAgent()
        {
            if (agent == null)
                return;

            agent.acceleration = AgentAcceleration;
            agent.angularSpeed = AgentAngularSpeed;
            if (!this.IsStunned())
                this.ReleaseAgent();
        }

        private static float HuntStandingSpeed(LocustState state)
        {
            LocustConfig config = Plugin.ModConfig;
            return state == LocustState.Chase ? config.ChaseSpeed.Value : config.RoamSpeed.Value;
        }

        private float HuntTargetSpeed(LocustState state)
        {
            return _huntPosture.Crouched ? Plugin.ModConfig.CrouchSpeed.Value : HuntStandingSpeed(state);
        }

        private float HuntAgentGroundSpeed()
        {
            if (agent == null || !agent.enabled)
                return 0f;

            Vector3 velocity = agent.velocity;
            return Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
        }

        private void HuntPublish()
        {
            if (IsSpawned && !_huntSnapshot.Value.Equals(_huntServerSnapshot))
                _huntSnapshot.Value = _huntServerSnapshot;
        }

        private void HuntServerProbe(LocustState state, float deltaTime)
        {
            _huntProbeElapsed += deltaTime;
            if (_huntProbeElapsed < ProbeInterval)
                return;

            float elapsed = _huntProbeElapsed;
            _huntProbeElapsed = 0f;
            if (!_huntPosture.Update(HuntLowSpaceAhead(state), elapsed))
                return;

            Vector3 at = transform.position;
            if (!_huntPosture.Crouched)
            {
                Plugin.Log.LogInfo(System.FormattableString.Invariant($"[Locust] stand at ({at.x:F2}, {at.y:F2}, {at.z:F2})"));
                _huntLowCollider = null;
                return;
            }

            Collider collider = _huntLowCollider;
            Transform parent = collider != null ? collider.transform.parent : null;
            string cause = collider == null ? _huntLowKind
                : $"{_huntLowKind} '{collider.name}' under '{(parent != null ? parent.name : "(none)")}' layer {collider.gameObject.layer}";
            Vector3 floor = _huntLowFloor;
            Plugin.Log.LogInfo(System.FormattableString.Invariant(
                $"[Locust] crouch at ({at.x:F2}, {at.y:F2}, {at.z:F2}) sample {_huntLowSample}/{_huntLowSamples} floor ({floor.x:F2}, {floor.y:F2}, {floor.z:F2}): {cause} span {_huntLowBottom - floor.y:F2}-{_huntLowTop - floor.y:F2} m above floor"));
        }

        // The headroom reading, at samples from the body out to the look-ahead for its speed. It crouches wherever
        // the space between its crouched height and its standing height is blocked. Clutter lower than its crouched
        // height, with free space above it, does not make it crouch (HuntHeadroom).
        private bool HuntLowSpaceAhead(LocustState state)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return false;

            float band = _huntBody.StandClearance - _huntBody.CrouchHeight;
            if (band <= 0f)
                return false;
            // In a band thinner than the probe sphere the sphere shrinks to fit it, and the overlap alone reads it.
            float radius = Mathf.Min(_huntBody.BodyRadius * ProbeRadiusScale, 0.5f * band);
            float sweep = band - 2f * radius;

            Vector3 origin = transform.position;
            Vector3 direction = Vector3.zero;
            float slope = 0f;
            float toCorner = float.PositiveInfinity;
            if (agent != null && agent.enabled && agent.isOnNavMesh && agent.hasPath)
            {
                Vector3 toSteer = agent.steeringTarget - origin;
                float run = Mathf.Sqrt(toSteer.x * toSteer.x + toSteer.z * toSteer.z);
                // A steering target at the body collapses the samples there instead of probing along the forward.
                toCorner = run;
                if (run > 0.01f)
                {
                    direction = new Vector3(toSteer.x / run, 0f, toSteer.z / run);
                    // Up or down a stair the samples follow the floor toward the next corner, so treads ahead
                    // do not read as a ceiling.
                    slope = Mathf.Clamp(toSteer.y / run, -MaxProbeSlope, MaxProbeSlope);
                }
            }
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = transform.forward;
                direction.y = 0f;
                direction.Normalize();
            }

            // A crouch slows it down; the look-ahead keeps the reach of its standing speed, so slowing for a
            // low space never moves that space out of the probe. Samples stop at the next path corner: straight on
            // past it they would reach the wall of the turn, and the space after the turn is probed from there.
            float reach = Mathf.Min(_huntBody.ProbeLookahead(Mathf.Max(HuntAgentGroundSpeed(), HuntStandingSpeed(state))), toCorner);
            int samples = Mathf.Clamp(Mathf.CeilToInt(reach / (ProbeSpacingRadii * radius)) + 1, 2, MaxProbeSamples);
            float spacing = reach / (samples - 1);
            // Level geometry and door frames without the Player, Enemies and PlayerRagdoll layers; HuntProbeIgnores
            // drops a player's or an enemy's collider on any other layer.
            int mask = (round.collidersAndRoomMaskAndDefault | (1 << MiscLevelGeometryLayer)) & ~ProbeIgnoredLayers;
            // One step per horizontal metre along the path, rising or falling with the slope.
            Vector3 step = direction + Vector3.up * slope;
            for (int i = 0; i < samples; i++)
            {
                Vector3 floor = origin + step * (spacing * i);
                if (HuntBandBlocked(floor.y, floor + Vector3.up * (_huntBody.CrouchHeight + radius), radius, sweep, mask))
                {
                    _huntLowSample = i;
                    _huntLowSamples = samples;
                    _huntLowFloor = floor;
                    return true;
                }
            }
            return false;
        }

        // One sample. Only the band above the sample's floor is probed: a sphere resting on the crouched height
        // (overlap), then, when the overlap reads clear, swept up until its top reaches the standing clearance.
        // Nothing below the band is probed, so a desk never hides a ceiling above it, and a passage lower than the
        // crouched body blocks the overlap. A query that fills its buffer may have left out the level hit, so it
        // reads low: crouching clips less than standing. A low reading records its query, collider and span.
        private bool HuntBandBlocked(float floor, Vector3 centre, float radius, float sweep, int mask)
        {
            int spans = 0;
            int overlaps = Physics.OverlapSphereNonAlloc(centre, radius, _huntProbeColliders, mask, QueryTriggerInteraction.Ignore);
            if (overlaps >= _huntProbeColliders.Length)
                return HuntRecordLow("full overlap buffer", null, centre.y - radius, centre.y + radius);
            for (int i = 0; i < overlaps; i++)
            {
                Collider collider = _huntProbeColliders[i];
                if (HuntProbeIgnores(collider))
                    continue;
                _huntProbeSpanColliders[0] = collider;
                _huntProbeBottoms[0] = centre.y - radius;
                _huntProbeTops[0] = centre.y + radius;
                spans = 1;
                break;
            }
            if (HuntRecordFirstLowSpan("overlap", floor, spans))
                return true;
            if (sweep <= 0f)
                return false;

            int hits = Physics.SphereCastNonAlloc(centre, radius, Vector3.up, _huntProbeHits, sweep, mask, QueryTriggerInteraction.Ignore);
            if (hits >= _huntProbeHits.Length)
                return HuntRecordLow("full sweep buffer", null, centre.y - radius, centre.y + sweep + radius);
            spans = 0;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = _huntProbeHits[i];
                if (HuntProbeIgnores(hit.collider))
                    continue;
                // A collider the sphere already overlaps at the start has no contact point: it spans the sphere.
                bool atStart = hit.distance <= 0f;
                _huntProbeSpanColliders[spans] = hit.collider;
                _huntProbeBottoms[spans] = atStart ? centre.y - radius : hit.point.y;
                _huntProbeTops[spans] = atStart ? centre.y + radius : hit.point.y;
                spans++;
            }
            return HuntRecordFirstLowSpan("sweep", floor, spans);
        }

        // The first of one query's spans that reaches into the band (HuntHeadroom), recorded for the crouch log line.
        private bool HuntRecordFirstLowSpan(string kind, float floor, int spans)
        {
            int low = HuntHeadroom.FirstLowSpan(in _huntBody, floor, _huntProbeBottoms, _huntProbeTops, spans);
            return low >= 0 && HuntRecordLow(kind, _huntProbeSpanColliders[low], _huntProbeBottoms[low], _huntProbeTops[low]);
        }

        private bool HuntRecordLow(string kind, Collider collider, float bottom, float top)
        {
            _huntLowKind = kind;
            _huntLowCollider = collider;
            _huntLowBottom = bottom;
            _huntLowTop = top;
            return true;
        }

        // Players and enemies, this Locust included, are never a ceiling, whatever layer a collider of theirs is on.
        private static bool HuntProbeIgnores(Collider collider)
        {
            return collider.GetComponentInParent<PlayerControllerB>() != null || collider.GetComponentInParent<EnemyAI>() != null;
        }

        partial void HuntAIInterval()
        {
            LocustState state = _huntServerState;
            if (!IsServer || currentBehaviourStateIndex != (int)state
                || (state != LocustState.Roam && state != LocustState.Chase) || this.IsStunned())
                return;

            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return;

            int seen = HuntCollectSightings(round);
            PlayerControllerB target = VictimRpc.FromSlot(_huntBrain.TargetSlot);
            bool targetTargetable = target != null && PlayerIsTargetable(target);
            LocustState next = _huntBrain.Tick(state, false, _huntSightings, seen, targetTargetable,
                AIIntervalTime, Plugin.ModConfig.LoseTargetSeconds.Value);
            if (next != state)
            {
                SwitchToBehaviourState((int)next);
                return;
            }

            if (state == LocustState.Roam)
            {
                if (currentSearch == null || !currentSearch.inProgress)
                    StartSearch(transform.position, _huntSearch);
                return;
            }

            // Vanilla NavigateTowardsTargetPlayer re-paths to targetPlayer every 0.25 s.
            target = VictimRpc.FromSlot(_huntBrain.TargetSlot);
            if (target == null || (target == targetPlayer && movingTowardsTargetPlayer))
                return;
            if (target != targetPlayer)
                Plugin.Log.LogInfo($"[Locust] chase retargets to slot {_huntBrain.TargetSlot}");
            SetMovingTowardsTargetPlayer(target);
        }

        // The players the server sees this interval: targetable, in view of the Head bone (HuntSight), with a clear
        // line from the Head bone to their camera. Without a Head bone it sees no one.
        private int HuntCollectSightings(StartOfRound round)
        {
            PlayerControllerB[] players = round.allPlayerScripts;
            if (_huntSightings.Length < players.Length)
                _huntSightings = new HuntSighting[players.Length];
            if (!HuntTryHeadPoint(out Vector3 head))
                return 0;

            Vector3 forward = transform.forward;
            float proximity = ProximityAwarenessPerScale * _huntBody.Scale;
            int mask = round.collidersAndRoomMaskAndDefault;
            int count = 0;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player == null || !PlayerIsTargetable(player))
                    continue;

                Vector3 view = player.gameplayCamera.transform.position;
                if (!HuntSight.InView(head.x, head.y, head.z, forward.x, forward.z, view.x, view.y, view.z, proximity, out float distance)
                    || Physics.Linecast(head, view, mask, QueryTriggerInteraction.Ignore))
                    continue;

                _huntSightings[count++] = new HuntSighting(i, distance);
            }
            return count;
        }
    }
}

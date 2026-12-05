using System;
using System.Collections;
using System.Collections.Generic;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZCompany.Facility.Interior.Placement;
using static System.FormattableString;

namespace Y4NGZLocust.Broadcast
{
    // Server-only multi-TV placement for one Locust: places up to targetCount TVs sequentially in distinct
    // DunGen tiles via Y4NGZCore's round-cached free-standing placement, excluding already-placed tiles and holding
    // a FixtureReservationHandle per placed TV. Succeeds cleanly as long as >= 1 TV places on small/cramped moons.
    internal sealed class TvPlacementJob : IDisposable
    {
        private const string Label = "LocustTV";

        // The LocustTV prefab in metres (TvGeometry): Body is the combined cart + TV BoxCollider;
        // the screen points are Screen2's centre and four corners on the elevated AV cart.
        private static readonly Vector3 BodyCentre = new Vector3(TvGeometry.BodyCentreX, TvGeometry.BodyCentreY, TvGeometry.BodyCentreZ);
        private static readonly Vector3 BodySize = new Vector3(TvGeometry.BodyWidth, TvGeometry.BodyHeight, TvGeometry.BodyDepth);
        private static readonly Vector3[] ScreenPoints =
        {
            new Vector3(TvGeometry.ScreenCentreX, TvGeometry.ScreenCentreY, TvGeometry.ScreenZ),
            new Vector3(TvGeometry.ScreenLeft, TvGeometry.ScreenBottom, TvGeometry.ScreenZ),
            new Vector3(TvGeometry.ScreenRight, TvGeometry.ScreenBottom, TvGeometry.ScreenZ),
            new Vector3(TvGeometry.ScreenLeft, TvGeometry.ScreenTop, TvGeometry.ScreenZ),
            new Vector3(TvGeometry.ScreenRight, TvGeometry.ScreenTop, TvGeometry.ScreenZ),
        };
        // Free height the crawl-out floor needs (the ceiling rule).
        private static readonly float RequiredHeadroom = TvPlacementRules.RequiredHeadroom(LocustDimensions.CrawlOutTop);

        // Vanilla standing eye height above the feet (docs/CROOKED_CHOIR_CONTRACT.md, installed-game measurement).
        private const float PlayerEyeHeight = 2.36f;
        // How far into the room, toward the TV, check 1 stands its viewer: past the door leaf and the frame.
        private const float DoorwayInset = 1f;
        // Check 2 spans the floor gap Core's own clearance box leaves up to RingTop (>= BodyHeight 2.92 m so overhead
        // pipes and beams cannot clip the tall AV cart).
        private const float FloorGap = 0.05f;
        internal const float RingTop = 3.0f;
        // Thickness of the box the ceiling probe sweeps up from the floor gap.
        private const float ProbeSlab = 0.05f;
        // Work per Tick before handing the frame back: the frame budget Core's clearance grid uses.
        private const double FrameBudgetMs = 3.0;
        private const int AllLayers = ~0;
        // MapHazards (layer 21), the mask vanilla finds every indoor hazard with (PlayerCinespecInfo.cs:171).
        private const int MapHazardsMask = 1 << 21;

        private static readonly Collider[] Hits = new Collider[1];
        private static readonly List<Component> Components = new List<Component>();

        private readonly int _targetCount;
        private readonly string _origin;
        private readonly TvLadderStep[] _ladder;
        private readonly InteriorPlacementRequest _request;
        private readonly List<Tile> _excluded = new List<Tile>();
        private readonly List<KeyValuePair<Tile, TvSpotVerdict>> _rejected = new List<KeyValuePair<Tile, TvSpotVerdict>>();
        private readonly System.Diagnostics.Stopwatch _frame = new System.Diagnostics.Stopwatch();
        private readonly Func<bool> _shouldYield;
        private readonly Action<bool, InteriorPlacementPlan> _onPlan;
        private readonly int[] _rejects = new int[(int)TvSpotVerdict.PlayerTooClose + 1];
        private readonly HashSet<Tile> _offered = new HashSet<Tile>();
        private readonly HashSet<Tile> _ceilingOnly = new HashSet<Tile>();
        private readonly HashSet<Tile> _passed = new HashSet<Tile>();
        private readonly string _ladderText;

        private readonly List<TvPose> _placedPoses = new List<TvPose>();
        private readonly List<Tile> _placedTiles = new List<Tile>();
        private readonly List<FixtureReservationHandle> _reservations = new List<FixtureReservationHandle>();
        private readonly List<string> _accepted = new List<string>();

        private TvPlacementStatus _status;
        private IEnumerator _build;
        private InteriorPlacementPlan _plan;
        private bool _sweeping;
        private double _startedAt = double.NaN;
        private double _retryAt;
        private int _step;
        private int _stepsLogged;
        private int _sweeps;
        private int _sweepOffers;
        private int _sweepPlayerRejects;
        private int _plans;
        private int _conflicts;
        private double _worstMs;
        private bool _deadline;
        private string _cause;
        private string _lastReject;

        // A vanilla pick prefers no tile, so Core's own depth-weighted score chooses the rooms. Any other spawn prefers
        // the tile holding its spawn point for the first TV; subsequent TVs spread to distinct rooms.
        internal TvPlacementJob(Vector3 spawnPosition, bool fromPick, int targetCount)
        {
            LocustConfig config = Plugin.ModConfig;
            _targetCount = Mathf.Clamp(targetCount, 1, BroadcastSettings.MaxTvSlots);
            Tile spawnTile = fromPick ? null : FindTile(spawnPosition);
            string at = Invariant($"({spawnPosition.x:0.0}, {spawnPosition.y:0.0}, {spawnPosition.z:0.0})");
            _origin = fromPick ? $"pick at {at}: no preferred tile" : $"spawn {at} in '{(spawnTile != null ? spawnTile.name : "no tile")}'";
            _ladder = TvPlacementRules.Ladder(config.MinEntranceDistance.Value, config.MinPlayerDistance.Value, config.ClearRadius.Value);
            _request = new InteriorPlacementRequest
            {
                Role = InteriorPlacementRole.FreeStandingFloorProp,
                Footprint = FixtureFootprint.FreeStanding(BodySize.x, BodySize.y, BodySize.z),
                AllowEntranceRoom = false,
                JudgeTileByFloor = true,
                PreferredTile = spawnTile,
                ExcludedTiles = _excluded,
                DebugLabel = Label,
            };
            _shouldYield = () => _frame.Elapsed.TotalMilliseconds >= FrameBudgetMs;
            _onPlan = (found, plan) => _plan = found ? plan : null;

            var entrance = new string[_ladder.Length];
            var players = new string[_ladder.Length];
            var rings = new string[_ladder.Length];
            for (int i = 0; i < _ladder.Length; i++)
            {
                entrance[i] = Invariant($"{_ladder[i].MinEntranceDistance:0.#}");
                players[i] = Invariant($"{_ladder[i].MinPlayerDistance:0.#}");
                rings[i] = Invariant($"{_ladder[i].Ring:0.00}");
            }
            _ladderText = Invariant($"ladder entrance >= {string.Join("/", entrance)} m, players >= {string.Join("/", players)} m, ring {string.Join("/", rings)} m");
        }

        // Valid once Tick returned Placed: 1.._targetCount poses in distinct DunGen tiles.
        internal IReadOnlyList<TvPose> Poses => _placedPoses;

        internal string Summary
        {
            get
            {
                string ceiling = Invariant($"ceiling rule (headroom {RequiredHeadroom:0.00} m): tiles offered {_offered.Count}, passed all but it {_ceilingOnly.Count}, passed with it {_passed.Count}, TVs placed {_placedPoses.Count}/{_targetCount}");
                string cost = Invariant($"plans {_plans}, sweeps {_sweeps}, worst single Tick {_worstMs:0.00} ms");
                if (_status == TvPlacementStatus.Placed)
                    return $"{_origin}; placed {_placedPoses.Count}/{_targetCount} TV(s) [{string.Join(" | ", _accepted)}]; own checks rejected before them: {TvPlacementRules.RejectList(_rejects, _conflicts)}; {ceiling}; {cost}";

                string reason = TvPlacementRules.GiveUpReason(_deadline, _sweeps, _offered.Count, _rejects, _conflicts, _lastReject);
                return $"{_origin}; gave up: {(_cause != null ? _cause + "; " : string.Empty)}{reason}; {_ladderText}; {ceiling}; {cost}";
            }
        }

        internal TvPlacementStatus Tick(double now)
        {
            if (_status != TvPlacementStatus.Pending)
                return _status;

            _frame.Restart();
            try
            {
                Advance(now);
            }
            catch (Exception e)
            {
                Settle(false, $"{e.GetType().Name}: {e.Message}");
            }

            _worstMs = Math.Max(_worstMs, _frame.Elapsed.TotalMilliseconds);
            return _status;
        }

        public void Dispose()
        {
            EndBuild();
            for (int i = 0; i < _reservations.Count; i++)
            {
                if (_reservations[i].IsValid)
                    FixtureReservationRegistry.Release(_reservations[i]);
            }

            _reservations.Clear();
            if (_status == TvPlacementStatus.Pending)
                GiveUp(false, "disposed before a spot was found");
        }

        private void Advance(double now)
        {
            if (double.IsNaN(_startedAt))
                _startedAt = now;
            TvTickStep next = TvPlacementRules.TickStep(_startedAt, now, _sweeping, _retryAt);
            if (next == TvTickStep.GiveUp)
                Settle(true, null);
            if (next != TvTickStep.Search)
                return;
            if (!_sweeping)
                BeginSweep();

            while (_frame.Elapsed.TotalMilliseconds < FrameBudgetMs)
            {
                if (_build == null)
                {
                    _plan = null;
                    _plans++;
                    _build = InteriorPlacementService.TryBuildPlanBudgeted(_request, _onPlan, _shouldYield);
                }

                if (_build.MoveNext())
                    return;

                _build = null;
                if (_plan == null || _plan.Pose.Tile == null)
                {
                    if (!Relax(now))
                        return;
                }
                else if (TryAccept(_plan, now))
                {
                    return;
                }
            }
        }

        private void BeginSweep()
        {
            _sweeping = true;
            _sweeps++;
            _sweepOffers = _sweepPlayerRejects = 0;
            _step = 0;
            _excluded.Clear();
            // Already-placed tiles stay excluded across every sweep and ladder step so every TV occupies a distinct room.
            for (int i = 0; i < _placedTiles.Count; i++)
                _excluded.Add(_placedTiles[i]);
            _rejected.Clear();
            UseStep();
        }

        // Core found no room at this step: advance the ladder, finish cleanly if >= 1 TV is already placed,
        // or retry/give up when 0 TVs are placed.
        private bool Relax(double now)
        {
            if (_step + 1 < _ladder.Length)
            {
                _step++;
                // A tile turned down only for a limit this step lowers is worth asking for again.
                for (int i = _rejected.Count - 1; i >= 0; i--)
                {
                    if (!TvPlacementRules.Relaxes(_rejected[i].Value, _ladder[_step - 1], _ladder[_step]))
                        continue;

                    _excluded.Remove(_rejected[i].Key);
                    _rejected.RemoveAt(i);
                }

                UseStep();
                return true;
            }

            _sweeping = false;
            if (_placedPoses.Count > 0)
            {
                _status = TvPlacementStatus.Placed;
                return false;
            }

            if (!TvPlacementRules.ShouldRetry(_sweepOffers, _sweepPlayerRejects, _placedPoses.Count))
            {
                GiveUp(false, null);
                return false;
            }

            _retryAt = now + TvPlacementRules.RetryIntervalSeconds;
            if (_sweeps == 1)
                Plugin.Log.LogInfo(Invariant($"Locust TV placement: players turned down at least one offered tile, retrying every {TvPlacementRules.RetryIntervalSeconds:0} s for up to {TvPlacementRules.GiveUpSeconds:0} s"));
            return false;
        }

        private void UseStep()
        {
            TvLadderStep step = _ladder[_step];
            _request.MinEntranceDistance = step.MinEntranceDistance;
            _request.FreeStandingClearanceRadiusMeters = step.Ring;
            if (_step < _stepsLogged)
                return;

            _stepsLogged = _step + 1;
            Plugin.Log.LogInfo(Invariant($"Locust TV placement step {_step + 1}/{_ladder.Length}: entrance path >= {step.MinEntranceDistance:0.#} m, players >= {step.MinPlayerDistance:0.#} m, ring {step.Ring:0.00} m; {_origin}"));
        }

        // The plugin's own checks on Core's plan; claims the spot when every one passes before the bound.
        // True when this Tick's search ends (all targetCount TVs placed, or deadline reached).
        private bool TryAccept(InteriorPlacementPlan plan, double now)
        {
            PlacementPose pose = plan.Pose;
            Tile tile = pose.Tile;
            _offered.Add(tile);
            _sweepOffers++;
            TvLadderStep step = _ladder[_step];
            int staticMask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            float yaw = pose.Rotation.eulerAngles.y;
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 position = SeatOnFloor(pose.Position, staticMask, out float ringBase);

            bool objective = IsObjectiveRoom(tile);
            Doorway doorway = FacingDoorway(tile);
            bool view = DoorwaySeesScreen(doorway, position, rotation, out float yawOff, out int blocked);
            bool clear = RingClear(position, rotation, ringBase, step.Ring, out Collider blocker);
            float headroom = FreeHeight(position, rotation, out Collider overhead);
            float nearest = NearestPlayer(position, rotation, staticMask, out bool seen);
            TvSpotVerdict verdict = TvPlacementRules.Judge(objective, view, clear, headroom, RequiredHeadroom, seen,
                pose.EntrancePathDistance, nearest, step);
            if (verdict == TvSpotVerdict.Accepted)
                _passed.Add(tile);
            else if (verdict == TvSpotVerdict.CeilingTooLow && TvPlacementRules.Judge(objective, view, clear, RequiredHeadroom,
                         RequiredHeadroom, seen, pose.EntrancePathDistance, nearest, step) == TvSpotVerdict.Accepted)
                _ceilingOnly.Add(tile);
            TvPlacementStatus outcome = TvPlacementRules.Outcome(verdict, _startedAt, now);
            if (outcome == TvPlacementStatus.GaveUp)
            {
                Settle(true, null);
                return true;
            }

            if (outcome == TvPlacementStatus.Placed)
            {
                // The claim covers the ring too, so later TVs and other placers keep clear of this TV's floor.
                FixtureFootprint claim = FixtureFootprint.FreeStanding(BodySize.x + 2f * step.Ring, BodySize.y, BodySize.z + 2f * step.Ring);
                if (FixtureReservationRegistry.TryReserve(Label, claim, position, rotation,
                        out FixtureReservationHandle reservation, out FixtureReservationConflict conflict))
                {
                    _reservations.Add(reservation);
                    _placedPoses.Add(new TvPose(position, yaw));
                    _placedTiles.Add(tile);
                    _accepted.Add(Invariant($"#{_placedPoses.Count} tile '{pose.TileName}' tier {plan.FallbackTier}, entrance {pose.EntrancePathDistance:0.0} m, step {_step + 1}/{_ladder.Length}, ring {step.Ring:0.00} m, doorway '{doorway.name}' yaw {yawOff:0} deg, clear to {RingTop:0.0} m, nearest {nearest:0.0} m, headroom {headroom:0.00}/{RequiredHeadroom:0.00} m"));

                    if (_placedPoses.Count >= _targetCount)
                    {
                        _status = TvPlacementStatus.Placed;
                        _sweeping = false;
                        return true;
                    }

                    // Spread subsequent TVs into other distinct rooms using Core's depth-weighted score.
                    _request.PreferredTile = null;
                    BeginSweep();
                    return false;
                }

                _conflicts++;
                Reject(tile, Invariant($"reservation conflict with '{conflict.ExistingLabel}'"));
                return false;
            }

            _rejects[(int)verdict]++;
            if (TvPlacementRules.IsPlayerDependent(verdict))
                _sweepPlayerRejects++;
            _rejected.Add(new KeyValuePair<Tile, TvSpotVerdict>(tile, verdict));
            Reject(tile, Describe(verdict, plan, doorway, yawOff, blocked, clear ? overhead : blocker, headroom, nearest, step));
            return false;
        }

        private void Reject(Tile tile, string why)
        {
            _excluded.Add(tile);
            _lastReject = $"tile '{tile.name}' {why}";
            Plugin.Log.LogDebug($"Locust TV placement: rejected {_lastReject}");
        }

        private static string Describe(TvSpotVerdict verdict, InteriorPlacementPlan plan, Doorway doorway, float yawOff,
            int blocked, Collider blocker, float headroom, float nearest, TvLadderStep step)
        {
            switch (verdict)
            {
                case TvSpotVerdict.ObjectiveRoom:
                    return "objective room";
                case TvSpotVerdict.DoorwayView:
                    return doorway == null
                        ? "no used doorway"
                        : Invariant($"doorway '{doorway.name}' view: yaw off {yawOff:0} deg, {blocked}/{ScreenPoints.Length} lines blocked");
                case TvSpotVerdict.Cluttered:
                    return Invariant($"ring holds '{blocker.name}' (layer {blocker.gameObject.layer}{(blocker.isTrigger ? ", trigger" : string.Empty)})");
                case TvSpotVerdict.CeilingTooLow:
                    return Invariant($"headroom {headroom:0.00} m needs {RequiredHeadroom:0.00} m under '{(blocker != null ? blocker.name : "nothing")}' (layer {(blocker != null ? blocker.gameObject.layer : -1)})");
                case TvSpotVerdict.SeenByPlayer:
                    return "a living player has line of sight";
                case TvSpotVerdict.TooNearEntrance:
                    return Invariant($"entrance path {plan.Pose.EntrancePathDistance:0.0} m (tier {plan.FallbackTier}), needs {step.MinEntranceDistance:0.#} m");
                default:
                    return Invariant($"nearest player {nearest:0.0} m, needs {step.MinPlayerDistance:0.#} m");
            }
        }

        private void Settle(bool deadline, string cause)
        {
            if (TvPlacementRules.SettleEarly(_placedPoses.Count) == TvPlacementStatus.Placed)
            {
                EndBuild();
                _sweeping = false;
                _status = TvPlacementStatus.Placed;
                return;
            }

            GiveUp(deadline, cause);
        }

        private void GiveUp(bool deadline, string cause)
        {
            EndBuild();
            _sweeping = false;
            _status = TvPlacementStatus.GaveUp;
            _deadline = deadline;
            _cause = cause;
        }

        private void EndBuild()
        {
            (_build as IDisposable)?.Dispose();
            _build = null;
        }

        // The floor collider under Core's NavMesh-snapped point: the TV stands on it. The ring starts just above the
        // higher of the two, as Core's own clearance box does.
        private static Vector3 SeatOnFloor(Vector3 navPoint, int staticMask, out float ringBase)
        {
            Vector3 seat = navPoint;
            if (Physics.Raycast(navPoint + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 1f, staticMask,
                    QueryTriggerInteraction.Ignore))
                seat.y = hit.point.y;
            ringBase = Mathf.Max(navPoint.y, seat.y);
            return seat;
        }

        private static Tile FindTile(Vector3 point)
        {
            RoundManager round = RoundManager.Instance;
            if (round == null || round.dungeonGenerator == null || round.dungeonGenerator.Generator == null)
                return null;
            Dungeon dungeon = round.dungeonGenerator.Generator.CurrentDungeon;
            if (dungeon == null)
                return null;

            for (int i = 0; i < dungeon.AllTiles.Count; i++)
            {
                Tile tile = dungeon.AllTiles[i];
                if (tile != null && tile.Bounds.Contains(point))
                    return tile;
            }

            return null;
        }

        // Check 4: another mod's objective room, by tile name or Wesley's objective component, as the cauldron
        // excludes them. Core already skips the Rubber Rooms padded cells in every plan.
        private static bool IsObjectiveRoom(Tile tile)
        {
            if (TvPlacementRules.IsObjectiveTileName(tile.name))
                return true;

            tile.GetComponentsInChildren(true, Components);
            bool found = false;
            for (int i = 0; i < Components.Count && !found; i++)
                found = Components[i] != null && TvPlacementRules.IsObjectiveComponent(Components[i].GetType().FullName);
            Components.Clear();
            return found;
        }

        // The doorway Core faced the pose at: the used doorway nearest the tile centre on the horizontal plane.
        private static Doorway FacingDoorway(Tile tile)
        {
            Vector3 centre = tile.Bounds.center;
            Doorway nearest = null;
            float nearestSqr = float.PositiveInfinity;
            for (int i = 0; i < tile.UsedDoorways.Count; i++)
            {
                Doorway doorway = tile.UsedDoorways[i];
                if (doorway == null)
                    continue;

                Vector3 offset = doorway.transform.position - centre;
                offset.y = 0f;
                float sqr = offset.sqrMagnitude;
                if (sqr < 1e-4f || sqr >= nearestSqr)
                    continue;

                nearestSqr = sqr;
                nearest = doorway;
            }

            return nearest;
        }

        // Check 1: a standing player just inside that doorway sees the screen: it turns toward them within
        // MaxDoorwayYawDegrees, and the lines from their eye (PlayerEyeHeight above the doorway's pivot, which DunGen
        // puts at the bottom of the opening) to its centre and four corners hit no solid collider on any layer.
        private static bool DoorwaySeesScreen(Doorway doorway, Vector3 position, Quaternion rotation, out float yawOff,
            out int blocked)
        {
            yawOff = float.NaN;
            blocked = 0;
            if (doorway == null)
                return false;

            Vector3 door = doorway.transform.position;
            Vector3 inward = position - door;
            inward.y = 0f;
            float distance = inward.magnitude;
            if (distance < 0.01f)
                return false;

            inward /= distance;
            yawOff = Vector3.Angle(rotation * Vector3.forward, -inward);
            Vector3 eye = door + inward * Mathf.Min(DoorwayInset, distance * 0.5f) + Vector3.up * PlayerEyeHeight;
            for (int i = 0; i < ScreenPoints.Length; i++)
            {
                if (Physics.Linecast(eye, position + rotation * ScreenPoints[i], AllLayers, QueryTriggerInteraction.Ignore))
                    blocked++;
            }

            return TvPlacementRules.SeesScreen(yawOff, blocked);
        }

        // Check 2: the TV cart's box grown by the step's ring, from FloorGap to RingTop (3.0 m >= BodyHeight 2.92 m),
        // holds no solid collider on any layer and no MapHazards trigger.
        private static bool RingClear(Vector3 position, Quaternion rotation, float ringBase, float ring, out Collider blocker)
        {
            var half = new Vector3(BodySize.x * 0.5f + ring, (RingTop - FloorGap) * 0.5f, BodySize.z * 0.5f + ring);
            Vector3 centre = new Vector3(position.x, ringBase + FloorGap + half.y, position.z)
                             + rotation * new Vector3(BodyCentre.x, 0f, BodyCentre.z);
            bool hit = Physics.OverlapBoxNonAlloc(centre, half, Hits, rotation, AllLayers, QueryTriggerInteraction.Ignore) > 0
                       || Physics.OverlapBoxNonAlloc(centre, half, Hits, rotation, MapHazardsMask, QueryTriggerInteraction.Collide) > 0;
            blocker = hit ? Hits[0] : null;
            Hits[0] = null;
            return !hit;
        }

        // Check 5, the ceiling rule: the free height over the floor the Locust covers crawling out and standing up
        // (TvGeometry.CrawlOut*), measured from the floor the TV stands on up to RequiredHeadroom.
        private static float FreeHeight(Vector3 position, Quaternion rotation, out Collider blocker)
        {
            var half = new Vector3(TvGeometry.CrawlOutHalfWidth, (RequiredHeadroom - FloorGap) * 0.5f,
                (TvGeometry.CrawlOutFar - TvGeometry.CrawlOutNear) * 0.5f);
            Vector3 ahead = rotation * new Vector3(0f, 0f, (TvGeometry.CrawlOutNear + TvGeometry.CrawlOutFar) * 0.5f);
            var centre = new Vector3(position.x + ahead.x, position.y + FloorGap + half.y, position.z + ahead.z);
            blocker = null;
            if (Physics.OverlapBoxNonAlloc(centre, half, Hits, rotation, AllLayers, QueryTriggerInteraction.Ignore) == 0)
                return RequiredHeadroom;

            blocker = Hits[0];
            Hits[0] = null;
            var slab = new Vector3(half.x, ProbeSlab * 0.5f, half.z);
            centre.y = position.y + FloorGap + slab.y;
            if (!Physics.BoxCast(centre, slab, Vector3.up, out RaycastHit hit, rotation, RequiredHeadroom - FloorGap - ProbeSlab,
                    AllLayers, QueryTriggerInteraction.Ignore))
                return FloorGap;

            blocker = hit.collider;
            return FloorGap + ProbeSlab + hit.distance;
        }

        // Check 3: the nearest living player's distance from the TV, and whether any living player in the facility
        // has a clear line from the eye to the TV's centre or top, whichever way they face.
        private static float NearestPlayer(Vector3 position, Quaternion rotation, int staticMask, out bool seen)
        {
            seen = false;
            float nearest = float.PositiveInfinity;
            Vector3 centre = position + rotation * BodyCentre;
            Vector3 top = position + rotation * new Vector3(BodyCentre.x, BodySize.y, BodyCentre.z);
            PlayerControllerB[] players = StartOfRound.Instance.allPlayerScripts;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead)
                    continue;

                nearest = Mathf.Min(nearest, Vector3.Distance(player.transform.position, position));
                if (seen || !player.isInsideFactory)
                    continue;

                Vector3 eye = player.playerEye != null
                    ? player.playerEye.position
                    : player.transform.position + Vector3.up * PlayerEyeHeight;
                seen = !Physics.Linecast(eye, centre, staticMask, QueryTriggerInteraction.Ignore)
                       || !Physics.Linecast(eye, top, staticMask, QueryTriggerInteraction.Ignore);
            }

            return nearest;
        }
    }
}

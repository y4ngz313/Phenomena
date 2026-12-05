using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZLocust.Broadcast;
using Y4NGZLocust.Emergence;
using Y4NGZLocust.ShipDoor;

namespace Y4NGZLocust
{
    // The ship door, The Locust's second way out. When facility TVs are ignored, everyone is out of the facility,
    // or all facility TVs are held Off while someone is inside the ship, the host begins a Flashing warning phase
    // on the ship's monitors (while the ship monitor is powered ON). Leaving the monitor powered ON builds charge
    // into a committed Sequence (3 s static + 4 s picture -> elevated crawl-out into the ship); powering the
    // monitor OFF stops buildup, hides the warning overlay, and clears Flashing back to Idle with a cooldown.
    public sealed partial class LocustAI
    {
        private const float FlashChargePublishStep = 0.02f;

        private readonly NetworkVariable<ShipDoorSnapshot> _shipDoor = new NetworkVariable<ShipDoorSnapshot>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // Server: the one Locust currently Flashing, running Sequence, or Emerging through the ship monitors;
        // every other Locust waits until it clears or finishes. A destroyed holder reads as null.
        private static LocustAI s_shipDoorHolder;

        // Server only.
        private ShipDoorSettings _shipDoorSettings;
        private ShipDoorClock _shipDoorClock;
        private ShipFlashState _shipFlash;
        private float _publishedFlashCharge;
        // The way-out check failed: the ship door is off for the rest of this Locust's life.
        private bool _shipDoorFailed;
        private bool _shipDoorLoggedGi;

        private ShipMonitorView _shipMonitors;
        // This machine logged once that it shows no monitors.
        private bool _shipMonitorsRefused;
        private bool _shipDoorOutsideApplied;

        partial void ShipDoorNetworkSpawn()
        {
            if (!IsServer)
                return;

            LocustConfig config = Plugin.ModConfig;
            _shipDoorSettings = ShipDoorSettings.Create(
                config.ShipDoorEnabled.Value,
                config.NobodyNearTvSeconds.Value,
                config.NobodyInsideSeconds.Value,
                config.AllTvsOffShipProbeSeconds.Value,
                config.ShipFlashingEmergeSeconds.Value,
                config.ShipOffClearSeconds.Value,
                config.ShipProbeCooldownSeconds.Value);
        }

        partial void ShipDoorUpdate()
        {
            if (!IsSpawned)
                return;

            StartOfRound round = StartOfRound.Instance;
            bool landed = round != null && ShipDoorRules.Landed(round.shipHasLanded, round.shipIsLeaving, round.inShipPhase);
            double now = BroadcastNow;
            if (IsServer)
            {
                ShipDoorStage currentStage = _shipDoor.Value.CurrentStage;
                EmergenceStage currentEmergence = _emergence.Value.CurrentStage;
                if (currentStage == ShipDoorStage.Sequence && currentEmergence == EmergenceStage.None)
                {
                    ShipDoorTickServer(round, landed, now);
                }
                else if (currentStage == ShipDoorStage.Emerging && currentEmergence == EmergenceStage.Out)
                {
                    ShipDoorSnapshot done = _shipDoor.Value;
                    done.Stage = (byte)ShipDoorStage.Done;
                    _shipDoor.Value = done;
                    if (s_shipDoorHolder == this)
                        s_shipDoorHolder = null;
                }
                else if (currentStage == ShipDoorStage.Flashing && (isEnemyDead || !landed || currentEmergence != EmergenceStage.None))
                {
                    // Covers paths where TickBroadcastServer no longer runs (dead, ship left, or emergence started).
                    ShipDoorClearFlashing(isEnemyDead ? "dead" : !landed ? "ship left" : "emerged");
                }
            }

            // Read after the server's writes, so the server acts on them in the same frame.
            ShipDoorSnapshot door = _shipDoor.Value;
            EmergenceSnapshot emergence = _emergence.Value;
            if (!_shipDoorOutsideApplied && ShipDoorRules.Outside(door.CurrentStage, emergence.CurrentStage))
                ShipDoorApplyOutside(round, in emergence);

            // During Flashing, also read local mapScreen.currentCameraDisabled so pressing the red button hides
            // the warning overlay immediately on the local client without waiting for a server round-trip.
            bool monitorOff = door.CurrentStage == ShipDoorStage.Flashing
                && (door.MonitorOff || LocalMapScreenDisabled(round));
            MonitorStage stage = ShipDoorTimeline.Stage(door.CurrentStage, landed, now - door.Start,
                door.FlashCharge, monitorOff, emergence.CurrentStage);
            if (stage == MonitorStage.None)
            {
                ShipDoorReleaseMonitors();
                if (IsServer && !ShipDoorRules.HoldsShipDoor(door.CurrentStage) && s_shipDoorHolder == this)
                    s_shipDoorHolder = null;
                return;
            }

            if (_shipMonitors == null && !_shipMonitorsRefused)
            {
                _shipMonitors = ShipMonitorView.TryCreate($"Y4NGZLocust.ShipDoor.{NetworkObjectId}", out string refusal);
                if (_shipMonitors == null)
                {
                    _shipMonitorsRefused = true;
                    Plugin.Log.LogInfo($"Locust ship monitors: not shown on this machine, {refusal}");
                }
            }

            _shipMonitors?.Tick(stage, door.FlashCharge, door.Start, now);
        }

        partial void ShipDoorNetworkDespawn()
        {
            ShipDoorRelease();
        }

        partial void ShipDoorDestroy()
        {
            ShipDoorRelease();
        }

        // Called by TickBroadcastServer when a facility TV reaches full charge first.
        private void ShipDoorCancelFlashingForFacilityEmerge()
        {
            if (_shipDoor.Value.CurrentStage == ShipDoorStage.Flashing)
                ShipDoorClearFlashing("facility emergence won");
        }

        // Server, from TickBroadcastServer after BroadcastRules.Advance unless it returned Ready.
        // Returns next unchanged (Idle or Flashing), or Gone when Flashing commits to Sequence.
        private BroadcastState ShipDoorDecide(in BroadcastState next, double now)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return next;

            bool generalImprovements = ShipMonitorView.GeneralImprovementsLoaded;
            if (generalImprovements && _shipDoorSettings.Enabled && next.Phase == BroadcastPhase.On && !_shipDoorLoggedGi)
            {
                _shipDoorLoggedGi = true;
                Plugin.Log.LogInfo("Locust ship door: off, GeneralImprovements is loaded");
            }

            ShipDoorStage stage = _shipDoor.Value.CurrentStage;
            if (stage == ShipDoorStage.Flashing)
                return ShipDoorTickFlashing(round, in next, now);

            if (stage != ShipDoorStage.Idle)
                return next;

            // A phase that never switches, or the ship door off for good: no clock to run.
            if (!ShipDoorRules.Evaluates(next.Phase) || !_shipDoorSettings.Enabled || _shipDoorFailed || generalImprovements)
                return next;

            CountPlayers(round, out int living, out int livingInside, out int livingInShip);
            bool landed = ShipDoorRules.Landed(round.shipHasLanded, round.shipIsLeaving, round.inShipPhase);
            bool monitorOff = LocalMapScreenDisabled(round);

            var inputs = new ShipDoorInputs
            {
                Phase = next.Phase,
                Landed = landed,
                Available = s_shipDoorHolder == null || s_shipDoorHolder == this,
                Near = _watchedMask != 0,
                MonitorOff = monitorOff,
                Living = living,
                LivingInside = livingInside,
                LivingInShip = livingInShip,
                Now = now,
            };
            ShipDoorRule rule = ShipDoorRules.Tick(ref _shipDoorClock, in inputs, in _shipDoorSettings);
            if (rule == ShipDoorRule.None)
                return next;

            bool screenMatches = ShipMonitorView.FindScreen(out _, out Mesh mesh);
            bool navMeshNear = ShipDoorCrawlOutPose(round.elevatorTransform, out _, out _, out _, out Vector3 stand)
                && SampleEmergenceStand(stand, out _);
            string refusal = ShipDoorRules.WayOutRefusal(mesh != null, screenMatches, navMeshNear);
            if (refusal != null)
            {
                // The facility TV exit stays.
                _shipDoorFailed = true;
                Plugin.Log.LogWarning($"Locust ship door: off for this Locust, {refusal}");
                return next;
            }

            s_shipDoorHolder = this;
            _shipFlash = default;
            _publishedFlashCharge = 0f;
            Plugin.Log.LogInfo($"Locust ship door: {rule} for {ShipDoorRules.HeldSeconds(in _shipDoorClock, rule, now):0.#} s; flashing ship monitors");
            _shipDoor.Value = new ShipDoorSnapshot
            {
                Stage = (byte)ShipDoorStage.Flashing,
                Start = now,
                FlashCharge = 0f,
                MonitorOff = false,
            };
            return next;
        }

        // Server, while Flashing warning is active: monitor ON builds toward Sequence, monitor OFF clears back to Idle.
        private BroadcastState ShipDoorTickFlashing(StartOfRound round, in BroadcastState next, double now)
        {
            if (!ShipDoorRules.Evaluates(next.Phase))
            {
                ShipDoorClearFlashing($"broadcast phase {next.Phase}");
                return next;
            }

            CountPlayers(round, out int living, out _, out int livingInShip);
            bool landed = ShipDoorRules.Landed(round.shipHasLanded, round.shipIsLeaving, round.inShipPhase);
            bool monitorOff = LocalMapScreenDisabled(round);

            var flashInputs = new ShipFlashInputs
            {
                Landed = landed,
                Dead = isEnemyDead,
                MonitorOff = monitorOff,
                Living = living,
                LivingInShip = livingInShip,
                DeltaSeconds = Time.deltaTime,
                Now = now,
            };
            ShipFlashOutcome outcome = ShipDoorRules.TickFlashing(ref _shipFlash, ref _shipDoorClock, in flashInputs, in _shipDoorSettings);
            if (outcome == ShipFlashOutcome.ClearedByPowerOff)
            {
                ShipDoorClearFlashing($"ship monitor powered off for {_shipDoorSettings.ShipOffClearSeconds:0.#} s (cooldown {_shipDoorSettings.ShipProbeCooldownSeconds:0.#} s)");
                return next;
            }

            if (outcome == ShipFlashOutcome.Cancelled)
            {
                ShipDoorClearFlashing(!landed ? "ship left" : isEnemyDead ? "dead" : "no living players");
                return next;
            }

            if (outcome == ShipFlashOutcome.CommitSequence)
            {
                Plugin.Log.LogInfo("Locust ship door: monitor stayed powered on; committing takeover sequence");
                BroadcastState gone = BroadcastRules.Depart(next, now);
                LogBroadcastChange(next, gone, null);
                _shipFlash = default;
                _publishedFlashCharge = 0f;
                _shipDoor.Value = new ShipDoorSnapshot
                {
                    Stage = (byte)ShipDoorStage.Sequence,
                    Start = now,
                    FlashCharge = 1f,
                    MonitorOff = false,
                };
                return gone;
            }

            ShipDoorSnapshot current = _shipDoor.Value;
            if (current.MonitorOff != _shipFlash.MonitorOff
                || Mathf.Abs(_shipFlash.Charge - _publishedFlashCharge) >= FlashChargePublishStep
                || ShipDoorTimeline.FlashChargeBucket(_shipFlash.Charge) != ShipDoorTimeline.FlashChargeBucket(_publishedFlashCharge))
            {
                current.FlashCharge = _shipFlash.Charge;
                current.MonitorOff = _shipFlash.MonitorOff;
                _shipDoor.Value = current;
                _publishedFlashCharge = _shipFlash.Charge;
            }

            return next;
        }

        private void ShipDoorClearFlashing(string reason)
        {
            _shipFlash = default;
            _publishedFlashCharge = 0f;
            _shipDoor.Value = default;
            if (s_shipDoorHolder == this)
                s_shipDoorHolder = null;
            Plugin.Log.LogInfo($"Locust ship door: flashing cleared ({reason})");
        }

        // Server, while the committed sequence runs and the crawl-out has not begun.
        private void ShipDoorTickServer(StartOfRound round, bool landed, double now)
        {
            if (!landed || isEnemyDead)
            {
                // The Locust stays hidden; vanilla's UnloadSceneObjectsEarly despawns it after the ship leaves.
                ShipDoorAbort();
                Plugin.Log.LogInfo($"Locust ship door: cut short, {(isEnemyDead ? "dead" : "ship left")}");
                return;
            }

            if (!ShipDoorTimeline.CrawlOutDue(now - _shipDoor.Value.Start))
                return;

            // BeginEmergence's sample and warp are the check: it refuses, with nothing changed, when the agent cannot stand there.
            if (ShipDoorCrawlOutPose(round.elevatorTransform, out Vector3 startRoot, out float yaw, out Vector3 drop, out Vector3 stand)
                && BeginEmergence(startRoot, yaw, drop, true))
            {
                ShipDoorSnapshot emerging = _shipDoor.Value;
                emerging.Stage = (byte)ShipDoorStage.Emerging;
                _shipDoor.Value = emerging;
                Plugin.Log.LogInfo($"Locust ship door: crawl-out at {startRoot} yaw {yaw:0.#} drop {drop}");
                return;
            }

            // Never shown and inert in the ship: The Locust climbs out of a facility TV now, breaking that TV.
            ShipDoorAbort();
            Plugin.Log.LogWarning($"Locust ship door: no crawl-out at the ship stand point {stand}; climbing out of a facility TV instead");
            BroadcastSnapshot broadcast = _broadcast.Value;
            int fallbackTv = BroadcastRules.PickFallbackTv(in _broadcastState);
            if (fallbackTv >= 0 && fallbackTv < broadcast.TvCount)
            {
                TvPose tv = broadcast.GetSlot(fallbackTv).Pose;
                BeginEmergence(tv.Position, tv.Yaw, Vector3.zero, false);
                BroadcastState broken = BroadcastRules.Break(_broadcastState, fallbackTv, now);
                LogBroadcastChange(_broadcastState, broken, null);
                _broadcastState = broken;
                PublishBroadcast();
            }
        }

        private void ShipDoorAbort()
        {
            ShipDoorSnapshot door = _shipDoor.Value;
            door.Stage = (byte)ShipDoorStage.Aborted;
            _shipDoor.Value = door;
            if (s_shipDoorHolder == this)
                s_shipDoorHolder = null;
        }

        private static bool LocalMapScreenDisabled(StartOfRound round)
        {
            ManualCameraRenderer map = round != null ? round.mapScreen : null;
            return map == null || map.currentCameraDisabled;
        }

        private static void CountPlayers(StartOfRound round, out int living, out int livingInside, out int livingInShip)
        {
            living = 0;
            livingInside = 0;
            livingInShip = 0;
            PlayerControllerB[] players = round.allPlayerScripts;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead)
                    continue;

                living++;
                if (player.isInsideFactory)
                    livingInside++;
                if (player.isInHangarShipRoom)
                    livingInShip++;
            }
        }

        // The crawl-out pose in world space from the ship's transform, with the end stand point BeginEmergence samples; false
        // without a ship.
        private static bool ShipDoorCrawlOutPose(Transform ship, out Vector3 startRoot, out float yaw, out Vector3 drop, out Vector3 stand)
        {
            if (ship == null)
            {
                startRoot = drop = stand = Vector3.zero;
                yaw = 0f;
                return false;
            }

            Vector3 endRoot = ship.TransformPoint(new Vector3(ShipScreenGeometry.EndRootX, ShipScreenGeometry.EndRootY, ShipScreenGeometry.EndRootZ));
            drop = ship.TransformVector(new Vector3(ShipScreenGeometry.DropX, ShipScreenGeometry.DropY, ShipScreenGeometry.DropZ));
            yaw = ship.eulerAngles.y + ShipScreenGeometry.Yaw;
            startRoot = endRoot - drop;
            stand = EmergenceStandPoint(startRoot, yaw, drop);
            return true;
        }

        // Once per machine when the crawl-out from the ship begins, or on a late joiner after it ended. isInsidePlayerShip is
        // seeded here because the colliders stay off until the crawl-out ends; afterwards vanilla's ship AudioReverbTriggers
        // keep it (AudioReverbTrigger.cs:218-237), and nothing after EnemyAI.Start (EnemyAI.cs:279) resets isOutside.
        private void ShipDoorApplyOutside(StartOfRound round, in EmergenceSnapshot emergence)
        {
            _shipDoorOutsideApplied = true;
            if (!isOutside)
                SetEnemyOutside(true);
            Vector3 point = emergence.CurrentStage == EmergenceStage.Climbing
                ? EmergenceStandPoint(emergence.Position, emergence.Yaw, emergence.Drop)
                : transform.position;
            Collider ship = round != null ? round.shipInnerRoomBounds : null;
            bool wasInShip = isInsidePlayerShip;
            isInsidePlayerShip = ship != null && ship.bounds.Contains(point);
            // As vanilla does whenever the flag changes (AudioReverbTrigger.cs:228-235): re-shows or hides every enemy for a
            // local player in the ship with the hangar doors closed (StartOfRound.SetPlayerSafeInShip, StartOfRound.cs:4321-4347).
            if (isInsidePlayerShip != wasInShip && round != null)
                round.SetPlayerSafeInShip();
            Plugin.Log.LogInfo($"Locust ship door: outside, in ship {isInsidePlayerShip}");
        }

        // Idempotent; on the destroy path any Unity object may already be gone.
        private void ShipDoorRelease()
        {
            ShipDoorReleaseMonitors();
            if (s_shipDoorHolder == this)
                s_shipDoorHolder = null;
        }

        private void ShipDoorReleaseMonitors()
        {
            if (_shipMonitors == null)
                return;

            _shipMonitors.Dispose();
            _shipMonitors = null;
        }
    }
}

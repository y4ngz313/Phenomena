using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// Host-authoritative driver for the Boiled One's 4-stage escalation arc:
    /// Stage 1 (Omen trumpets), Stage 2 (Trumpets + capped voice + brief sighting), Stage 3
    /// (Room-preferred live 3D nightmare vision + locked doors + capped voice + brief aligned
    /// manifestation), and Stage 4 (Final reckoning -> execution, or non-lethal cycle when
    /// KillEnabled is off). Sends strictly target-only effects to <see cref="BoiledOneScreen"/>.
    /// </summary>
    public sealed class BoiledOneExhaustion : NetworkBehaviour
    {
        private IBoiledOneHaunt _haunt;
        private BoiledOneAI _ai;
        private BoiledOneDoors _doors;
        private BoiledOneScreen _screen;

        private BoiledOneExhaustionModel _model;

        private void Awake()
        {
            _haunt = GetComponent<IBoiledOneHaunt>();
            _ai = GetComponent<BoiledOneAI>();
            _doors = GetComponent<BoiledOneDoors>();
            _screen = GetComponent<BoiledOneScreen>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
                _model = new BoiledOneExhaustionModel();
        }

        public override void OnNetworkDespawn()
        {
            _model = null;
            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (_haunt == null || !IsSpawned)
                return;

            if (IsServer && _model != null)
                AdvanceHost();
        }

        /// <summary>
        /// Host only: notifies the haunted victim's machine to play the D25 0.32 s disappearance
        /// glitch-blink right as an apparition dwell expires (0.10 s before <c>Placed</c> clears).
        /// </summary>
        internal void NotifyVanishBlink(PlayerControllerB target)
        {
            if (!IsServer || !IsSpawned || _haunt == null || target == null)
                return;
            if (_haunt.Phase != BoiledOnePhase.Haunting || _haunt.TargetInShip
                || target.isInHangarShipRoom || target.isPlayerDead || !target.isPlayerControlled)
            {
                return;
            }

            PlayEffectsClientRpc((byte)BoiledOneExhaustionEvents.VanishBlink, target.actualClientId,
                VictimRpc.TargetOnly(target));
        }

        private void AdvanceHost()
        {
            PlayerControllerB target = _haunt.Target;
            bool haunting = _haunt.Phase == BoiledOnePhase.Haunting;
            // If the target just entered the ship or died on this frame before BoiledOneAI.Update refreshed
            // the snapshot, wait one frame so no stage event or door lockdown fires for a player already in ship.
            if (haunting && !_haunt.TargetInShip && target != null
                && (target.isInHangarShipRoom || target.isPlayerDead || !target.isPlayerControlled))
            {
                return;
            }

            bool liveOutsideShip = haunting
                && target != null
                && !_haunt.TargetInShip
                && target.isPlayerControlled
                && !target.isPlayerDead
                && !target.isInHangarShipRoom;

            // During Stage 4's brief reckoning lead-in, ensure Boiled One is manifested before TryBeginKill runs.
            if (liveOutsideShip && _model.Stage == BoiledOneEscalationStage.ExecutionPending
                && !_haunt.IsPresent && _ai != null)
            {
                bool finalTick = _model.ReckoningElapsed + Time.deltaTime >= BoiledOneExhaustionTuning.Stage4ReckoningLeadSeconds;
                _ai.TryStage4ReckoningPlacement(target, allowFallback: finalTick);
            }

            int roomTileIndex = -1;
            bool inLockableRoom = false;
            if (liveOutsideShip && _model.Stage == BoiledOneEscalationStage.VoiceSighting)
            {
                BoiledOneRoomMap.EnsureBuilt(RoundManager.Instance);
                inLockableRoom = BoiledOneRoomMap.TryGetQualifyingRoom(target.transform.position, out roomTileIndex);
            }

            BoiledOneExhaustionSettings settings = Plugin.ModConfig.ReadExhaustionSettings();
            BoiledOneExhaustionEvents events = _model.Advance(Time.deltaTime, _haunt, in settings,
                TeammatePaceMultiplier(target), inLockableRoom);
            if (events == BoiledOneExhaustionEvents.None)
                return;

            target = _haunt.Target;
            if (target == null)
                return;

            if ((events & BoiledOneExhaustionEvents.ScareFlash) != 0)
            {
                if (!liveOutsideShip || _haunt.Phase != BoiledOnePhase.Haunting || _haunt.TargetInShip)
                {
                    events &= ~BoiledOneExhaustionEvents.ScareFlash;
                }
                else
                {
                    TriggerStage3Nightmare(target, roomTileIndex);
                }
            }
            else if ((events & BoiledOneExhaustionEvents.SightingManifest) != 0)
            {
                if (liveOutsideShip && _ai != null)
                    _ai.TriggerStage2Sighting(target, Plugin.ModConfig.ApparitionDwellSeconds.Value);
            }
            else if ((events & BoiledOneExhaustionEvents.ReckoningManifest) != 0)
            {
                if (liveOutsideShip && _ai != null
                    && !_ai.TryStage4ReckoningPlacement(target, allowFallback: false))
                {
                    // Clear any stale overlapping Stage 3 dwell so ExecutionPending retries fresh
                    // placement cleanly and never fires a stray vanish blink during ReckoningFlash.
                    _ai.DismissManifestation();
                }
            }
            else if ((events & BoiledOneExhaustionEvents.DismissManifest) != 0)
            {
                if (_ai != null)
                    _ai.DismissManifestation();
            }

            BoiledOneExhaustionEvents clientEvents = events & BoiledOneExhaustionModel.ClientEffectMask;
            if (clientEvents == BoiledOneExhaustionEvents.None)
                return;

            PlayEffectsClientRpc((byte)clientEvents, target.actualClientId, VictimRpc.TargetOnly(target));
        }

        // Host only: Stage 3 aligns Boiled One ahead of playerEye.forward inside the room (or fallback)
        // for the short ApparitionDwellSeconds window (decoupled from DoorHoldSeconds), locks all
        // eligible room doors for DoorHoldSeconds, and commits the snapshot before the ClientRpc goes out.
        private void TriggerStage3Nightmare(PlayerControllerB target, int roomTileIndex)
        {
            double now = NetworkManager.ServerTime.Time;
            float holdSeconds = Plugin.ModConfig.DoorHoldSeconds.Value;
            float dwellSeconds = Math.Max(Plugin.ModConfig.ApparitionDwellSeconds.Value, BoiledOneHauntTuning.NightmareMinDwellSeconds);

            bool placed = _ai != null && _ai.TryNightmareFlashPlacement(target, roomTileIndex);
            if (placed)
                _ai.CommitStage3Nightmare(now, dwellSeconds);
            if (roomTileIndex >= 0 && _doors != null)
                _doors.LockRoomDoors(roomTileIndex, now, holdSeconds);
        }

        // Host: the configured multiplier while another living player is within 17 m of the target, else 1.
        // Positions are the host's own, as in vanilla's NearOtherPlayers; nothing is allocated.
        private static float TeammatePaceMultiplier(PlayerControllerB target)
        {
            float multiplier = Plugin.ModConfig.TeammateExhaustionMultiplier.Value;
            StartOfRound round = StartOfRound.Instance;
            if (multiplier >= 1f || target == null || round == null)
                return 1f;

            PlayerControllerB[] players = round.allPlayerScripts;
            Vector3 origin = target.transform.position;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player != null && BoiledOneExhaustionRules.CountsAsTeammate(player == target,
                        player.isPlayerControlled, player.isPlayerDead, (origin - player.transform.position).sqrMagnitude))
                    return multiplier;
            }

            return 1f;
        }

        [ClientRpc]
        private void PlayEffectsClientRpc(byte events, ulong targetClientId, ClientRpcParams clientRpcParams = default)
        {
            if (_haunt == null || !VictimRpc.IsLocalVictim(targetClientId) || !_haunt.IsLocalTarget)
                return;

            _screen.Play((BoiledOneExhaustionEvents)events);
        }
    }
}

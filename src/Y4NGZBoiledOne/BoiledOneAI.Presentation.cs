using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne
{
    public sealed partial class BoiledOneAI
    {

        private readonly List<AudioSource> _audioSources = new List<AudioSource>();
        private Collider _scanCollider;
        private float _hiddenUntil;
        // False from the start: the prefab's renderers and scan node collider are off. This class writes
        // Renderer.enabled itself; vanilla's EnableEnemyMesh only moves the layer.
        private bool _shown;

        // Vanilla's ship-door, ship-room and spectator refreshes call this on every enemy on every machine;
        // only this machine's own decision shows or hides the creature.
        public override void EnableEnemyMesh(bool enable, bool overrideDoNotSet = false, bool tamperWithMeshes = false)
        {
            if (_started)
                ApplyMeshVisibility();
        }

        // The only writer of the mesh visibility. Vanilla's EnableEnemyMesh moves the layer (19 shown, 23 hidden);
        // this class writes Renderer.enabled itself, because the common mod StarlancerAIFix replaces EnableEnemyMesh
        // with a version that only changes layers and never turns a renderer back on.
        private void ApplyMeshVisibility()
        {
            base.EnableEnemyMesh(_shown, true, !_shown);
            for (int i = 0; i < skinnedMeshRenderers.Length; i++)
                skinnedMeshRenderers[i].enabled = _shown;
            for (int i = 0; i < meshRenderers.Length; i++)
                meshRenderers[i].enabled = _shown;
        }

        private void OnSnapshotChanged(BoiledOneHauntSnapshot previous, BoiledOneHauntSnapshot current)
        {
            if (_started)
                ApplySnapshot(current);
        }

        /// <summary>Takes the host's snapshot on this machine: the target, a new placement, the audio and <see cref="StateChanged"/>.</summary>
        private void ApplySnapshot(BoiledOneHauntSnapshot snapshot)
        {
            BoiledOneHauntState previous = _state;
            bool first = _firstApply;
            _firstApply = false;
            _state = snapshot.State;
            _target = VictimRpc.FromSlot(_state.TargetSlot);
            if (_state.Placed && (first || _state.Placement != previous.Placement))
            {
                // The host already stands there. Elsewhere vanilla eases toward serverPosition and the
                // target yaw, so both move with the creature.
                if (!IsServer)
                {
                    transform.position = snapshot.Position;
                    serverPosition = snapshot.Position;
                    transform.rotation = Quaternion.Euler(0f, snapshot.Yaw, 0f);
                    VanillaEnemyYaw.Target(this) = snapshot.Yaw;
                }

                if (!first)
                {
                    _hiddenUntil = _state.InstantPlacement
                        ? 0f
                        : Time.time + BoiledOneHauntTuning.PlacementHiddenSeconds;
                }
            }

            if (_screen != null && (!_state.Placed || _state.Phase != BoiledOnePhase.Haunting))
                _screen.ClearVanishMeshLatch();

            if (_state.InstantPlacement || previous.Placed != _state.Placed)
                UpdatePresentation();

            RefreshAudio();
            if (first
                || previous.Phase != _state.Phase
                || previous.TargetSlot != _state.TargetSlot
                || previous.TargetInShip != _state.TargetInShip
                || previous.IsPresent != _state.IsPresent)
            {
                StateChanged?.Invoke();
            }
        }

        /// <summary>Mutes every audio source under the creature unless this machine's player is the target.</summary>
        private void RefreshAudio()
        {
            bool mute = !IsLocalTarget;
            GetComponentsInChildren(true, _audioSources);
            for (int i = 0; i < _audioSources.Count; i++)
                _audioSources[i].mute = mute;
        }

        internal void RefreshPresentation() => UpdatePresentation();

        /// <summary>
        /// Every frame: shows the mesh and the scan node to the target alone, while manifested and not
        /// hidden by the D25 vanish blink peak. While haunting, the target's machine also hides it as
        /// soon as its player enters the ship or dies, before the host's snapshot says so; in Killing
        /// it stays shown.
        /// </summary>
        private void UpdatePresentation()
        {
            bool vanishHidden = _state.Phase == BoiledOnePhase.Haunting
                && _screen != null
                && _screen.VanishHidesMeshFor(_state.Placement);
            bool shown = IsLocalTarget && _state.IsPresent && !vanishHidden && Time.time >= _hiddenUntil
                && (_state.Phase == BoiledOnePhase.Killing || (!_target.isInHangarShipRoom && !_target.isPlayerDead));
            if (shown == _shown)
                return;

            _shown = shown;
            ApplyMeshVisibility();
            if (_scanCollider != null)
                _scanCollider.enabled = shown;
        }
    }
}

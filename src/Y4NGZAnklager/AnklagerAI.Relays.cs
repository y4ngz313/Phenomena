using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    // What the host sends as a one-off: a world sound and a burst to every machine, a flash and the guilt state to
    // one player's machine. Each arrives at the local effects seam of the machine that got it. State that must
    // survive a late join belongs in the snapshot, not here; nothing orders a message against a snapshot change.
    public sealed partial class AnklagerAI
    {
        // What a receiving machine accepts; a number outside is taken as the nearest bound.
        private const float MinPitch = 0.1f;
        private const float MaxPitch = 3f;
        private const float MaxBurstScale = 10f;

        /// <summary>Every machine plays the one-shot at the Anklager: volume 0 to 1, pitch 0.1 to 3. Nothing is sent before the host's Anklager is live, and a client whose Anklager has not started yet skips it.</summary>
        internal void HostPlaySound(AnklagerSound sound, float volume = 1f, float pitch = 1f)
        {
            if (IsServer && _live)
                PlaySoundClientRpc((byte)sound, volume, pitch);
        }

        /// <summary>Every machine draws a burst of light at <paramref name="position"/>: scale 0 to 10. Nothing is sent before the host's Anklager is live, and a client whose Anklager has not started yet skips it.</summary>
        internal void HostBurst(AnklagerBurst kind, Vector3 position, float scale = 1f)
        {
            if (IsServer && _live)
                BurstClientRpc((byte)kind, position, scale);
        }

        /// <summary>The player's own machine flashes white. Nothing is sent for a dead or absent player.</summary>
        internal void HostFlash(PlayerControllerB player, float strength, bool ring)
        {
            if (HostMaySendTo(player))
                FlashClientRpc(player.playerClientId, strength, ring, VictimRpc.TargetOwner(player));
        }

        /// <summary>The player's own machine learns how guilty its player is. Nothing is sent for a dead or absent player.</summary>
        internal void HostSendGuilt(PlayerControllerB player, in AnklagerGuiltState state)
        {
            if (HostMaySendTo(player))
                GuiltClientRpc(player.playerClientId, state.Intensity, (byte)state.Stage, (byte)state.KnownStage, state.Judgement, state.Paralysed, VictimRpc.TargetOwner(player));
        }

        /// <summary>Host, for a living player a person controls; a host dummy has no screen to show anything on.</summary>
        private bool HostMaySendTo(PlayerControllerB player)
        {
            return IsServer && IsSpawned && player != null && player.isPlayerControlled && !player.isPlayerDead && !VictimRpc.IsHostDummy(player);
        }

        /// <summary>The player in <paramref name="slot"/> when it is this machine's own living player, else null.</summary>
        private static PlayerControllerB LocalPlayerInSlot(ulong slot)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            return local != null && local.playerClientId == slot && !local.isPlayerDead ? local : null;
        }

        [ClientRpc]
        private void PlaySoundClientRpc(byte sound, float volume, float pitch)
        {
            // A message can arrive before this machine's Start; what it would play on does not exist yet.
            if (!_live || sound >= AnklagerAssetNames.SoundCount)
                return;

            try { AnklagerSeams.LocalEffects.ReceiveSound(this, (AnklagerSound)sound, AnklagerSnapshot.Sane(volume, 0f, 1f), AnklagerSnapshot.Sane(pitch, MinPitch, MaxPitch)); }
            catch (System.Exception e) { Fault("ReceiveSound", e); }
        }

        [ClientRpc]
        private void BurstClientRpc(byte kind, Vector3 position, float scale)
        {
            if (!_live || kind > (byte)AnklagerBurst.Death)
                return;

            try { AnklagerSeams.LocalEffects.ReceiveBurst((AnklagerBurst)kind, position, AnklagerSnapshot.Sane(scale, 0f, MaxBurstScale)); }
            catch (System.Exception e) { Fault("ReceiveBurst", e); }
        }

        [ClientRpc]
        private void FlashClientRpc(ulong slot, float strength, bool ring, ClientRpcParams rpcParams = default)
        {
            if (LocalPlayerInSlot(slot) == null)
                return;

            try { AnklagerSeams.LocalEffects.ReceiveFlash(AnklagerSnapshot.Sane(strength, 0f, 1f), ring); }
            catch (System.Exception e) { Fault("ReceiveFlash", e); }
        }

        [ClientRpc]
        private void GuiltClientRpc(ulong slot, float intensity, byte stage, byte knownStage, float judgement, bool paralysed, ClientRpcParams rpcParams = default)
        {
            if (LocalPlayerInSlot(slot) == null || stage > (byte)AnklagerStage.FinalJudgement || knownStage > (byte)AnklagerStage.FinalJudgement)
                return;

            try { AnklagerSeams.LocalEffects.ReceiveGuilt(new AnklagerGuiltState(AnklagerSnapshot.Sane(intensity, 0f, 1f), (AnklagerStage)stage, (AnklagerStage)knownStage, AnklagerSnapshot.Sane(judgement, 0f, 1f), paralysed)); }
            catch (System.Exception e) { Fault("ReceiveGuilt", e); }
        }
    }
}

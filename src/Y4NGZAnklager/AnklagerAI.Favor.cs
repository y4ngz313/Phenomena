using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager
{
    // Favor on one Anklager: the host's favor tick, the heal that runs on the healed player's own machine, and the
    // bless every machine draws. The heal goes host -> the player's machine (it changes its own health) -> host
    // (what it restored) -> every machine (the new health and the bless).
    public sealed partial class AnklagerAI
    {
        private AnklagerFavorBeams _favorBeams;
        private AnklagerActor _favorGlance;
        private double _favorGlanceUntil;

        partial void FavorUpdate(float dt)
        {
            if (!IsServer)
                return;

            AnklagerSeams.FavorService.HostTick();
            if (_favorGlance.IsNone || NetworkManager.ServerTime.Time < _favorGlanceUntil)
                return;

            // The glance is over: the eye is free again unless something else chose a look since.
            if (Snapshot.LookAt == _favorGlance)
                HostSetLookAt(AnklagerActor.None);
            _favorGlance = AnklagerActor.None;
        }

        partial void FavorLateUpdate()
        {
            if (_favorBeams != null)
                _favorBeams.Draw(HeadGlow, Time.time);
        }

        partial void FavorShutdown()
        {
            if (_favorBeams != null)
                _favorBeams.Destroy();
            _favorBeams = null;
        }

        /// <summary>Host: asks the player's own machine to heal it by up to <paramref name="amount"/>, as request <paramref name="request"/>.</summary>
        internal void FavorHostHeal(PlayerControllerB player, int amount, int request)
        {
            if (IsServer && IsSpawned && player != null && request != 0)
                FavorHealClientRpc(player.playerClientId, amount, request, VictimRpc.TargetOwner(player));
        }

        /// <summary>
        /// Host, after a heal's answer: every machine takes the player's real health. With <paramref name="bless"/>
        /// every machine also draws the bless, the Anklager sounds it, its head glows up and, while it accuses
        /// nobody, it looks at the player for a moment.
        /// </summary>
        internal void FavorHostShowHealth(PlayerControllerB player, int health, bool bless)
        {
            if (!IsServer || !IsSpawned)
                return;

            FavorHealthClientRpc(player.playerClientId, health, bless);
            if (!bless)
                return;

            HostPlaySound(AnklagerSound.Bless, AnklagerFavorBless.SoundVolume);
            HostRaiseGlow(AnklagerFavorBless.Glow);
            if (State != AnklagerState.Dormant && State != AnklagerState.Observing)
                return;

            _favorGlance = AnklagerActors.From(player);
            _favorGlanceUntil = NetworkManager.ServerTime.Time + AnklagerFavorBless.GlanceSeconds;
            HostSetLookAt(_favorGlance);
        }

        // The healed player's own machine (a host dummy's is the host): it alone may change the player's health. It
        // answers with the request's number, so the host can tell this answer from any other.
        [ClientRpc]
        private void FavorHealClientRpc(ulong slot, int amount, int request, ClientRpcParams rpcParams = default)
        {
            PlayerControllerB player = VictimRpc.LocalVictimFromSlot(slot);
            if (player == null || player.isPlayerDead || !player.isPlayerControlled)
                return;

            int healed = AnklagerFavorLedger.HealedAmount(player.health, amount);
            if (healed > 0)
                FavorHeal(player, healed);
            FavorHealedServerRpc(slot, request, player.health, healed);
        }

        [ServerRpc(RequireOwnership = false)]
        private void FavorHealedServerRpc(ulong slot, int request, int health, int healed, ServerRpcParams rpcParams = default)
        {
            PlayerControllerB player = slot <= int.MaxValue ? VictimRpc.FromSlot((int)slot) : null;
            if (player == null || !VictimRpc.SenderOwnsSlot(rpcParams.Receive.SenderClientId, player))
                return;

            try { AnklagerSeams.FavorService.HostHealed(this, player, request, Mathf.Clamp(health, 0, AnklagerFavorLedger.FullHealth), healed); }
            catch (System.Exception e) { Fault("FavorHealed", e); }
        }

        // Every machine: the others' copies of the player's health take the value its own machine set, and the bless is drawn.
        [ClientRpc]
        private void FavorHealthClientRpc(ulong slot, int health, bool bless)
        {
            PlayerControllerB player = slot <= int.MaxValue ? VictimRpc.FromSlot((int)slot) : null;
            if (player == null)
                return;

            if (!VictimRpc.IsVictimLocal(player))
                player.health = Mathf.Clamp(health, 0, AnklagerFavorLedger.FullHealth);
            if (!bless)
                return;

            if (_favorBeams == null)
                _favorBeams = new AnklagerFavorBeams(transform);
            _favorBeams.Show(AnklagerActors.From(player), Time.time);
        }

        // Health rises as vanilla's own regeneration raises it: the critical state ends at its threshold and the
        // HUD updates without the hurt effects; a negative DamagePlayer would play them.
        private static void FavorHeal(PlayerControllerB player, int healed)
        {
            player.health += healed;
            if (player.criticallyInjured && player.health >= AnklagerFavorLedger.CriticalRecoveryHealth)
                player.MakeCriticallyInjured(false);

            GameNetworkManager game = GameNetworkManager.Instance;
            HUDManager hud = HUDManager.Instance;
            if (hud == null || game == null || player != game.localPlayerController)
                return;

            // The HUD leaves its critical look only below full health, so a heal to full passes one point under it first.
            if (player.health >= AnklagerFavorLedger.FullHealth)
                hud.UpdateHealthUI(AnklagerFavorLedger.FullHealth - 1, false);
            hud.UpdateHealthUI(player.health, false);
            hud.SetCracksOnVisor(player.health);
        }
    }
}

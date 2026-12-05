using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The local effects seam. On the host it keeps each player's guilt spike and judgement and, four times a
    /// second, sends each living player its guilt state, to that player's machine only. On every machine it hands
    /// what arrives to the effects runner, or to the Anklager that plays the sound.
    /// </summary>
    internal sealed class AnklagerLocalEffects : IAnklagerLocalEffects
    {
        internal static readonly AnklagerLocalEffects Instance = new AnklagerLocalEffects();

        // Host: one record per player slot, grown when the lobby has more slots.
        private PlayerGuilt[] _players = new PlayerGuilt[4];
        private float _nextTick;

        private struct PlayerGuilt
        {
            internal float Spike;
            internal float SpikeUntil;
            internal float Judgement;
            internal bool Paralysed;
            internal AnklagerGuiltState Sent;
            internal float SentAt;
        }

        public void HostSpikeGuilt(AnklagerActor player, float intensity, float seconds)
        {
            if (!TryHostSlot(player, out int slot))
                return;

            float now = Time.time;
            ref PlayerGuilt record = ref _players[slot];
            record.Spike = AnklagerPresentationGuilt.SpikeAfter(record.Spike, now < record.SpikeUntil, AnklagerPresentationGuilt.Clamp01(intensity));
            record.SpikeUntil = now + Mathf.Max(0f, seconds);
        }

        public void HostSetJudgement(AnklagerActor player, float judgement, bool paralysed)
        {
            if (!TryHostSlot(player, out int slot))
                return;

            ref PlayerGuilt record = ref _players[slot];
            record.Judgement = AnklagerPresentationGuilt.Clamp01(judgement);
            record.Paralysed = paralysed;
        }

        public void ReceiveGuilt(in AnklagerGuiltState state) => AnklagerEffectsRunner.Get().ReceiveGuilt(state);

        public void ReceiveFlash(float strength, bool ring) => AnklagerEffectsRunner.Get().ReceiveFlash(strength, ring);

        public void ReceiveBurst(AnklagerBurst kind, Vector3 position, float scale)
        {
            if (AnklagerPresentationBursts.Shows(kind, scale))
                AnklagerEffectsRunner.Get().ReceiveBurst(kind, position, scale);
        }

        public void ReceiveSound(AnklagerAI anklager, AnklagerSound sound, float volume, float pitch)
        {
            if (anklager != null)
                anklager.PresentationPlaySound(sound, volume, pitch);
        }

        /// <summary>
        /// The eased intensity before the player's own effect strength, so a screen setting never changes what
        /// reads it (the guilt slow): the original slowed by the host's intensity, which that setting does not touch.
        /// </summary>
        public float LocalGuiltIntensity() => AnklagerEffectsRunner.LocalIntensity;

        /// <summary>
        /// Host, every frame, from the first live Anklager, which sends: every 0.25 s each living player's state
        /// goes to that player's machine when it changed, while a spike runs, and often enough to outlast the
        /// receiver's timeout; once more when it falls quiet.
        /// </summary>
        internal void HostTick(AnklagerAI sender, float now)
        {
            if (now < _nextTick)
                return;

            _nextTick = now + AnklagerPresentationGuilt.SendInterval;
            StartOfRound round = StartOfRound.Instance;
            PlayerControllerB[] players = round != null ? round.allPlayerScripts : null;
            if (players == null)
                return;

            EnsureSlots(players.Length);
            IReadOnlyList<AnklagerAI> live = AnklagerAI.Live;
            float scale = Plugin.ModConfig.GuiltIntensity.Value;
            for (int slot = 0; slot < players.Length; slot++)
            {
                PlayerControllerB player = players[slot];
                ref PlayerGuilt record = ref _players[slot];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead)
                {
                    // Death ends every spike and judgement; the player's own machine clears its effects itself.
                    record = default;
                    continue;
                }

                // A judgement no live Anklager carries out any more ends, as the original's ended with its judge.
                if (record.Judgement > 0f && !BeingJudged(AnklagerActor.Player(slot), live))
                    record.Judgement = 0f;

                AnklagerGuiltState next = HostState(slot, player, record, live, scale, now, out bool spiking);
                if (!AnklagerPresentationGuilt.ShouldSend(next, record.Sent, now - record.SentAt, spiking))
                    continue;

                sender.HostSendGuilt(player, next);
                record.Sent = next;
                record.SentAt = now;
            }
        }

        /// <summary>Round boundary: every record goes.</summary>
        internal void HostReset()
        {
            Array.Clear(_players, 0, _players.Length);
            _nextTick = 0f;
        }

        private static AnklagerGuiltState HostState(int slot, PlayerControllerB player, in PlayerGuilt record, IReadOnlyList<AnklagerAI> live, float scale, float now, out bool spiking)
        {
            spiking = now < record.SpikeUntil;
            if (scale <= 0f)
                return default;

            AnklagerActor actor = AnklagerActor.Player(slot);
            AnklagerStage stage = AnklagerSeams.Ledger.GlobalStage(actor);
            AnklagerStage known = AnklagerSeams.Ledger.KnownStage(actor);
            bool judged = record.Judgement > 0f;
            float intensity = AnklagerPresentationGuilt.HostIntensity(stage, known, NearestMetres(player.transform.position, live),
                spiking ? record.Spike : 0f, judged, record.Judgement, scale);
            return AnklagerPresentationGuilt.Quantized(new AnklagerGuiltState(intensity, stage, known, record.Judgement, record.Paralysed));
        }

        private static float NearestMetres(Vector3 position, IReadOnlyList<AnklagerAI> live)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < live.Count; i++)
            {
                AnklagerAI anklager = live[i];
                if (anklager != null)
                    nearest = Mathf.Min(nearest, Vector3.Distance(position, anklager.transform.position));
            }

            return nearest;
        }

        private static bool BeingJudged(AnklagerActor actor, IReadOnlyList<AnklagerAI> live)
        {
            for (int i = 0; i < live.Count; i++)
            {
                AnklagerAI anklager = live[i];
                if (anklager != null && anklager.Accused == actor && AnklagerPresentationGuilt.CarriesJudgement(anklager.State))
                    return true;
            }

            return false;
        }

        private bool TryHostSlot(AnklagerActor player, out int slot)
        {
            slot = -1;
            NetworkManager network = NetworkManager.Singleton;
            if (network == null || !network.IsServer || !player.IsPlayer || player.Id >= int.MaxValue)
                return false;

            slot = (int)player.Id;
            StartOfRound round = StartOfRound.Instance;
            if (round == null || round.allPlayerScripts == null || slot >= round.allPlayerScripts.Length)
                return false;

            EnsureSlots(round.allPlayerScripts.Length);
            return true;
        }

        private void EnsureSlots(int count)
        {
            if (_players.Length < count)
                Array.Resize(ref _players, count);
        }
    }
}

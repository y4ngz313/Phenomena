using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Everything one machine draws or plays, and the two host calls that feed a player's guilt. The host sends
    /// through <see cref="AnklagerAI.HostPlaySound"/>, <see cref="AnklagerAI.HostBurst"/>,
    /// <see cref="AnklagerAI.HostFlash"/> and <see cref="AnklagerAI.HostSendGuilt"/>; the Receive members run on
    /// the machine that got the message.
    /// </summary>
    internal interface IAnklagerLocalEffects
    {
        /// <summary>Host: the player's guilt effects are at least <paramref name="intensity"/> for <paramref name="seconds"/>.</summary>
        void HostSpikeGuilt(AnklagerActor player, float intensity, float seconds);

        /// <summary>Host: how far a judgement against the player has come (0 ends it) and whether the player is held.</summary>
        void HostSetJudgement(AnklagerActor player, float judgement, bool paralysed);

        /// <summary>This machine's own player is this guilty now. No message for a while means no guilt.</summary>
        void ReceiveGuilt(in AnklagerGuiltState state);

        /// <summary>The white flash of a blast or a rebuke on this machine's screen; <paramref name="ring"/> adds the ringing ears.</summary>
        void ReceiveFlash(float strength, bool ring);

        /// <summary>A burst of light in the world, on every machine.</summary>
        void ReceiveBurst(AnklagerBurst kind, Vector3 position, float scale);

        /// <summary>A one-shot sound at the Anklager, on every machine.</summary>
        void ReceiveSound(AnklagerAI anklager, AnklagerSound sound, float volume, float pitch);

        /// <summary>This machine: 0 to 1, the guilt intensity its own player feels now, eased as the effects show it.</summary>
        float LocalGuiltIntensity();
    }

    /// <summary>Local effects before they exist: nothing is shown or heard.</summary>
    internal sealed class AnklagerNoLocalEffects : IAnklagerLocalEffects
    {
        public void HostSpikeGuilt(AnklagerActor player, float intensity, float seconds)
        {
        }

        public void HostSetJudgement(AnklagerActor player, float judgement, bool paralysed)
        {
        }

        public void ReceiveGuilt(in AnklagerGuiltState state)
        {
        }

        public void ReceiveFlash(float strength, bool ring)
        {
        }

        public void ReceiveBurst(AnklagerBurst kind, Vector3 position, float scale)
        {
        }

        public void ReceiveSound(AnklagerAI anklager, AnklagerSound sound, float volume, float pitch)
        {
        }

        public float LocalGuiltIntensity() => 0f;
    }
}

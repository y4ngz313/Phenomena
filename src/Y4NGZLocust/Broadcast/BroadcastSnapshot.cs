using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZLocust.Broadcast
{
    // Replicated pose and phase of one facility TV slot inside BroadcastSnapshot.
    internal struct TvSlotSnapshot : INetworkSerializable, IEquatable<TvSlotSnapshot>
    {
        internal byte Phase;
        internal double PhaseStart;
        internal Vector3 Position;
        internal float Yaw;

        internal TvPhase CurrentPhase => (TvPhase)Phase;

        internal TvPose Pose => new TvPose(Position, Yaw);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref PhaseStart);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
        }

        public bool Equals(TvSlotSnapshot other) =>
            Phase == other.Phase
            && PhaseStart.Equals(other.PhaseStart)
            && Position.Equals(other.Position)
            && Yaw.Equals(other.Yaw);
    }

    // The one replicated broadcast value: shared phase/charge/manifested state and up to MaxTvSlots (6)
    // inline facility TV slots. Only the active TvCount slots are written on the wire, so late joiners
    // rebuild every TV, screen and sound in one NetworkVariable with zero extra join RPCs.
    internal struct BroadcastSnapshot : INetworkSerializable, IEquatable<BroadcastSnapshot>
    {
        internal const byte NoTvIndex = 255;

        internal byte TvCount;
        internal byte Phase;
        internal byte EmergeTvIndex;
        internal float Charge;
        internal bool Manifested;
        internal TvSlotSnapshot Slot0;
        internal TvSlotSnapshot Slot1;
        internal TvSlotSnapshot Slot2;
        internal TvSlotSnapshot Slot3;
        internal TvSlotSnapshot Slot4;
        internal TvSlotSnapshot Slot5;

        internal BroadcastPhase CurrentPhase => (BroadcastPhase)Phase;

        internal TvSlotSnapshot GetSlot(int index)
        {
            switch (index)
            {
                case 0: return Slot0;
                case 1: return Slot1;
                case 2: return Slot2;
                case 3: return Slot3;
                case 4: return Slot4;
                case 5: return Slot5;
                default: return default;
            }
        }

        internal void SetSlot(int index, TvSlotSnapshot slot)
        {
            switch (index)
            {
                case 0: Slot0 = slot; break;
                case 1: Slot1 = slot; break;
                case 2: Slot2 = slot; break;
                case 3: Slot3 = slot; break;
                case 4: Slot4 = slot; break;
                case 5: Slot5 = slot; break;
            }
        }

        // Initial placement: writes every slot's pose together with the server's initial BroadcastState.
        internal BroadcastSnapshot WithPoses(IReadOnlyList<TvPose> poses, in BroadcastState state)
        {
            BroadcastSnapshot next = default;
            next.Manifested = Manifested;
            int count = poses != null ? Math.Min(poses.Count, BroadcastSettings.MaxTvSlots) : 0;
            next.TvCount = (byte)count;
            for (int i = 0; i < count; i++)
            {
                TvPose pose = poses[i];
                TvSlotState slotState = state.GetSlot(i);
                next.SetSlot(i, new TvSlotSnapshot
                {
                    Phase = (byte)slotState.Phase,
                    PhaseStart = slotState.PhaseStart,
                    Position = pose.Position,
                    Yaw = pose.Yaw,
                });
            }

            next.Phase = (byte)state.Phase;
            next.EmergeTvIndex = state.EmergeTvIndex >= 0 && state.EmergeTvIndex < count ? (byte)state.EmergeTvIndex : NoTvIndex;
            next.Charge = state.Charge;
            return next;
        }

        // Updates shared state and every active slot's phase/PhaseStart while keeping poses and Manifested.
        internal BroadcastSnapshot With(in BroadcastState state)
        {
            BroadcastSnapshot next = this;
            int count = Math.Min((int)next.TvCount, BroadcastSettings.MaxTvSlots);
            next.Phase = (byte)state.Phase;
            next.EmergeTvIndex = state.EmergeTvIndex >= 0 && state.EmergeTvIndex < count ? (byte)state.EmergeTvIndex : NoTvIndex;
            next.Charge = state.Charge;
            for (int i = 0; i < count; i++)
            {
                TvSlotSnapshot slot = next.GetSlot(i);
                TvSlotState slotState = state.GetSlot(i);
                slot.Phase = (byte)slotState.Phase;
                slot.PhaseStart = slotState.PhaseStart;
                next.SetSlot(i, slot);
            }

            return next;
        }

        // Field order is the wire format; NetworkSerialize and Equals cover every active field.
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte count = TvCount > BroadcastSettings.MaxTvSlots ? (byte)BroadcastSettings.MaxTvSlots : TvCount;
            serializer.SerializeValue(ref count);
            if (serializer.IsReader)
            {
                TvCount = count > BroadcastSettings.MaxTvSlots ? (byte)BroadcastSettings.MaxTvSlots : count;
                count = TvCount;
            }

            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref EmergeTvIndex);
            serializer.SerializeValue(ref Charge);
            serializer.SerializeValue(ref Manifested);

            if (count > 0) Slot0.NetworkSerialize(serializer); else if (serializer.IsReader) Slot0 = default;
            if (count > 1) Slot1.NetworkSerialize(serializer); else if (serializer.IsReader) Slot1 = default;
            if (count > 2) Slot2.NetworkSerialize(serializer); else if (serializer.IsReader) Slot2 = default;
            if (count > 3) Slot3.NetworkSerialize(serializer); else if (serializer.IsReader) Slot3 = default;
            if (count > 4) Slot4.NetworkSerialize(serializer); else if (serializer.IsReader) Slot4 = default;
            if (count > 5) Slot5.NetworkSerialize(serializer); else if (serializer.IsReader) Slot5 = default;
        }

        public bool Equals(BroadcastSnapshot other) =>
            TvCount == other.TvCount
            && Phase == other.Phase
            && EmergeTvIndex == other.EmergeTvIndex
            && Charge.Equals(other.Charge)
            && Manifested == other.Manifested
            && Slot0.Equals(other.Slot0)
            && Slot1.Equals(other.Slot1)
            && Slot2.Equals(other.Slot2)
            && Slot3.Equals(other.Slot3)
            && Slot4.Equals(other.Slot4)
            && Slot5.Equals(other.Slot5);
    }
}

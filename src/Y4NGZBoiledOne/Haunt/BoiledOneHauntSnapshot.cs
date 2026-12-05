using System;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZBoiledOne
{
    /// <summary>The host's haunt state as every machine receives it, with where the last placement put the creature.</summary>
    internal struct BoiledOneHauntSnapshot : INetworkSerializable, IEquatable<BoiledOneHauntSnapshot>
    {
        public BoiledOneHauntState State;

        /// <summary>Where the last passed placement put the creature.</summary>
        public Vector3 Position;

        /// <summary>Its yaw there, in degrees.</summary>
        public float Yaw;

        // Field order is the wire format; it lists every BoiledOneHauntState field.
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            byte phase = (byte)State.Phase;
            sbyte targetSlot = (sbyte)State.TargetSlot;
            byte killTrigger = (byte)State.KillTrigger;
            serializer.SerializeValue(ref phase);
            serializer.SerializeValue(ref targetSlot);
            serializer.SerializeValue(ref State.TargetInShip);
            serializer.SerializeValue(ref State.Placed);
            serializer.SerializeValue(ref State.InstantPlacement);
            serializer.SerializeValue(ref State.Placement);
            serializer.SerializeValue(ref killTrigger);
            serializer.SerializeValue(ref State.CountdownSeconds);
            serializer.SerializeValue(ref State.CountdownEndTime);
            serializer.SerializeValue(ref State.FrozenTime);
            serializer.SerializeValue(ref State.RestEndTime);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
            if (serializer.IsReader)
            {
                State.Phase = (BoiledOnePhase)phase;
                State.TargetSlot = targetSlot;
                State.KillTrigger = (BoiledOneKillTrigger)killTrigger;
            }
        }

        public bool Equals(BoiledOneHauntSnapshot other) => State.Equals(other.State)
            && Position.Equals(other.Position)
            && Yaw.Equals(other.Yaw);

        public override bool Equals(object obj) => obj is BoiledOneHauntSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(State);
            hash.Add(Position);
            hash.Add(Yaw);
            return hash.ToHashCode();
        }
    }
}

using System;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZLocust.Emergence
{
    /// <summary>
    /// The crawl-out, written by the server: the stage, the server time the clip began, the root pose it climbs out of
    /// and the drop the model is lowered by during the clip (zero from a TV). Every machine, late joiners included,
    /// plays the clip from it with no RPC.
    /// </summary>
    internal struct EmergenceSnapshot : INetworkSerializable, IEquatable<EmergenceSnapshot>
    {
        internal byte Stage;
        internal double Start;
        internal Vector3 Position;
        internal float Yaw;
        internal Vector3 Drop;

        internal EmergenceStage CurrentStage => (EmergenceStage)Stage;

        // Field order is the wire format; NetworkSerialize and Equals list every field.
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Stage);
            serializer.SerializeValue(ref Start);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
            serializer.SerializeValue(ref Drop);
        }

        public bool Equals(EmergenceSnapshot other) => Stage == other.Stage && Start.Equals(other.Start) &&
            Position.Equals(other.Position) && Yaw.Equals(other.Yaw) && Drop.Equals(other.Drop);
    }
}

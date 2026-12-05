using System;
using Unity.Netcode;

namespace Y4NGZLocust.ShipDoor
{
    /// <summary>
    /// The ship door, written by the server: the current stage (Idle, Flashing, Sequence, Emerging, Done, Aborted),
    /// the server time the current phase began, the warning charge during Flashing, and whether the host observes
    /// the ship monitor powered OFF. Every machine, late joiners included, rebuilds the monitors and outside flags
    /// from it with no RPC.
    /// </summary>
    internal struct ShipDoorSnapshot : INetworkSerializable, IEquatable<ShipDoorSnapshot>
    {
        internal byte Stage;
        internal double Start;
        internal float FlashCharge;
        internal bool MonitorOff;

        internal ShipDoorStage CurrentStage => (ShipDoorStage)Stage;

        // Field order is the wire format; NetworkSerialize and Equals list every field.
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Stage);
            serializer.SerializeValue(ref Start);
            serializer.SerializeValue(ref FlashCharge);
            serializer.SerializeValue(ref MonitorOff);
        }

        public bool Equals(ShipDoorSnapshot other) =>
            Stage == other.Stage
            && Start.Equals(other.Start)
            && FlashCharge.Equals(other.FlashCharge)
            && MonitorOff == other.MonitorOff;
    }
}

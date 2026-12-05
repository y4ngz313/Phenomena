using System;
using Unity.Netcode;

namespace Y4NGZLocust
{
    /// <summary>
    /// The hunt as the server last decided it. Every machine presents from it and a late joiner starts from it.
    /// The sequence numbers carry one-shot cues: a changed <see cref="CatchSeq"/> in Catch starts a new attack
    /// of <see cref="AttackKind"/>; a changed <see cref="ImpaleSeq"/> with <see cref="ImpaleState"/> equal to
    /// <see cref="HuntImpaleState.Pinned"/> pins <see cref="ImpaledSlot"/> onto the striking needle; a changed
    /// <see cref="SpeechSeq"/> starts line <see cref="SpeechLine"/>.
    /// </summary>
    internal struct HuntSnapshot : INetworkSerializable, IEquatable<HuntSnapshot>
    {
        internal static readonly HuntSnapshot Initial = new HuntSnapshot
        {
            VictimSlot = -1,
            ImpaledSlot = -1,
        };

        internal byte State;
        internal bool Crouched;
        internal bool Moving;
        internal ushort MoveSpeedCm;
        internal short VictimSlot;
        internal byte CatchSeq;
        internal byte AttackKind;
        internal short ImpaledSlot;
        internal byte ImpaleSeq;
        internal byte ImpaleState;
        internal byte SpeechLine;
        internal byte SpeechSeq;

        // Field order is the wire format; NetworkSerialize and Equals list every field.
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref State);
            serializer.SerializeValue(ref Crouched);
            serializer.SerializeValue(ref Moving);
            serializer.SerializeValue(ref MoveSpeedCm);
            serializer.SerializeValue(ref VictimSlot);
            serializer.SerializeValue(ref CatchSeq);
            serializer.SerializeValue(ref AttackKind);
            serializer.SerializeValue(ref ImpaledSlot);
            serializer.SerializeValue(ref ImpaleSeq);
            serializer.SerializeValue(ref ImpaleState);
            serializer.SerializeValue(ref SpeechLine);
            serializer.SerializeValue(ref SpeechSeq);
        }

        public bool Equals(HuntSnapshot other) => State == other.State && Crouched == other.Crouched &&
            Moving == other.Moving && MoveSpeedCm == other.MoveSpeedCm && VictimSlot == other.VictimSlot &&
            CatchSeq == other.CatchSeq && AttackKind == other.AttackKind && ImpaledSlot == other.ImpaledSlot &&
            ImpaleSeq == other.ImpaleSeq && ImpaleState == other.ImpaleState &&
            SpeechLine == other.SpeechLine && SpeechSeq == other.SpeechSeq;
    }
}

namespace Y4NGZAnklager
{
    /// <summary>
    /// The scene of a crime the Anklager only heard, and whether it goes to look. A crime within
    /// <see cref="AnklagerWatcherTuning.HeardRangeShare"/> of the witness distance, while it is Dormant, Observing or
    /// Suspicious, is heard; a newer one replaces the older. A crime it saw or sensed at once is no scene to look at,
    /// whichever of the two events comes first. Hearing the crime and then seeing the culprit near the scene
    /// (<see cref="AnklagerPerception.HeardAndConfirmed"/>) only adds to the culprit's score, as in the original: a
    /// scene still waiting stays, and a walk to the scene already begun goes on. Only a choice that outranks the
    /// investigation ends the walk (<see cref="InvestigationYieldsTo"/>).
    /// </summary>
    internal sealed class AnklagerWatcherHeardScene
    {
        private bool _pending;
        private int _pendingId;
        private float _heardAt;
        private float _x, _y, _z;
        /// <summary>The last crime this Anklager saw or sensed; its CrimeCommitted may come after the perception.</summary>
        private int _perceivedId;

        /// <summary>A crime was committed <paramref name="distance"/> metres from the Anklager, which runs <paramref name="state"/>.</summary>
        internal void Committed(int id, float x, float y, float z, float distance, float witnessDistance, AnklagerState state, float now)
        {
            if (state > AnklagerState.Suspicious || (id != 0 && id == _perceivedId)
                || distance > AnklagerWatcherTuning.HeardRangeShare * witnessDistance)
            {
                return;
            }

            _pending = true;
            _pendingId = id;
            _heardAt = now;
            _x = x;
            _y = y;
            _z = z;
        }

        /// <summary>This Anklager perceived the crime.</summary>
        internal void Perceived(int id, AnklagerPerception perception)
        {
            if (id == 0 || (perception != AnklagerPerception.Seen && perception != AnklagerPerception.Sensed))
                return;

            _perceivedId = id;
            if (_pending && _pendingId == id)
                _pending = false;
        }

        /// <summary>
        /// Takes the waiting scene when it was heard at most <see cref="AnklagerWatcherTuning.InvestigateWithinSeconds"/>
        /// ago; a staler one is dropped. False when there is none.
        /// </summary>
        internal bool Take(float now, out float x, out float y, out float z)
        {
            x = _x;
            y = _y;
            z = _z;
            if (!_pending)
                return false;

            _pending = false;
            return now - _heardAt <= AnklagerWatcherTuning.InvestigateWithinSeconds;
        }

        /// <summary>
        /// The walk to a heard scene gives way to a reaction, a judgement, or a stage of Angry or higher; a calm or
        /// suspicious choice waits until it is over.
        /// </summary>
        internal static bool InvestigationYieldsTo(in AnklagerDecision by)
        {
            return by.Drive != AnklagerDrive.Stage || by.State > AnklagerState.Suspicious;
        }
    }
}

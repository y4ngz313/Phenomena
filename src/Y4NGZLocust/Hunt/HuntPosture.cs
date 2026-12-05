namespace Y4NGZLocust
{
    /// <summary>Crouch decision with hysteresis: it ducks at the first low reading and stands only after a continuous clear stretch.</summary>
    internal sealed class HuntPosture
    {
        internal const float StandUpDelay = 0.4f;

        private float _clearSeconds;

        internal bool Crouched { get; private set; }

        /// <summary>Feeds one headroom reading; returns true when <see cref="Crouched"/> changed.</summary>
        internal bool Update(bool lowSpace, float deltaTime)
        {
            if (lowSpace)
            {
                _clearSeconds = 0f;
                if (Crouched) return false;
                Crouched = true;
                return true;
            }

            if (!Crouched) return false;
            _clearSeconds += deltaTime;
            if (_clearSeconds < StandUpDelay) return false;
            Crouched = false;
            _clearSeconds = 0f;
            return true;
        }

        internal void Reset()
        {
            Crouched = false;
            _clearSeconds = 0f;
        }
    }
}

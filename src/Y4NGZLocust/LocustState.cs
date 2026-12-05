namespace Y4NGZLocust
{
    /// <summary>
    /// The vanilla behaviour states, indexed by value. Idle and Crouched bind the Animator bool <see cref="LocustAI.AnimCrouched"/>
    /// (false and true); the hunt states (Roam, Chase, Catch) are switched with it false and the hunt code sets the bool
    /// every frame from its posture.
    /// </summary>
    internal enum LocustState
    {
        Idle = 0,
        Crouched = 1,
        Roam = 2,
        Chase = 3,
        Catch = 4,
    }

    internal static class LocustStates
    {
        internal static bool IsHunt(LocustState state)
        {
            return state == LocustState.Roam || state == LocustState.Chase || state == LocustState.Catch;
        }
    }
}

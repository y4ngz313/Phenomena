namespace Y4NGZLocust.Broadcast
{
    // The counters one vanilla indoor pick touches, plus the vent flags the Locust interception changes.
    internal struct PickLedger
    {
        public float Power;
        public float PowerNoDeaths;
        public int Diversity;
        public int NumberSpawned;
        public bool HasSpawnedAtLeastOne;
        public bool VentOccupied;
        public bool VentSynced;
    }

    // Model of vanilla pick accounting and of the Locust interception, which keeps every
    // pick counter and frees the vent without the vent sound reaching clients.
    internal static class PickAccounting
    {
        // RoundManager.cs:2511 - the MaxCount clause of InsideEnemyCannotBeSpawned.
        internal static bool CanAssign(in PickLedger l, int maxCount)
        {
            return l.NumberSpawned < maxCount;
        }

        // RoundManager.cs:2483-2503 (AssignRandomEnemyToVent); the vent sync RPC is skipped while
        // catching up (:2489-2496) and diversity is added only for the first pick of a type (:2497-2501).
        internal static PickLedger VanillaAssign(PickLedger l, float powerLevel, int diversityPowerLevel, bool catchingUp)
        {
            l.Power += powerLevel;
            l.PowerNoDeaths += powerLevel;
            l.VentOccupied = true;
            l.VentSynced = !catchingUp;
            if (!l.HasSpawnedAtLeastOne)
                l.Diversity += diversityPowerLevel;
            l.NumberSpawned++;
            l.HasSpawnedAtLeastOne = true;
            return l;
        }

        // RoundManager.cs:2532-2540 (SpawnEnemyFromVent): the vent frees, nothing is charged.
        internal static PickLedger VanillaVentSpawn(PickLedger l)
        {
            l.VentOccupied = false;
            return l;
        }

        // What the Locust patch writes after a vanilla pick: the vent frees as at :2539 and the
        // sync of :2495 was suppressed; every counter written at :2483-2503 stays.
        internal static PickLedger Intercept(PickLedger l)
        {
            l.VentOccupied = false;
            l.VentSynced = false;
            return l;
        }

        // The vent RPC of RoundManager.cs:2495 is dropped only on the server, only for a Locust.
        internal static bool ShouldSuppressVentSync(bool isServer, bool enemyIsLocust)
        {
            return isServer && enemyIsLocust;
        }

        // A pick is intercepted when this call occupied the vent (:2487) with a Locust.
        internal static bool ShouldIntercept(bool ventOccupiedBefore, bool ventOccupiedAfter, bool assignedIsLocust)
        {
            return !ventOccupiedBefore && ventOccupiedAfter && assignedIsLocust;
        }
    }
}

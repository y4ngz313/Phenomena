namespace Y4NGZBoiledOne
{
    internal static class BoiledOneDoorTuning
    {
        // Door-to-DunGen-doorway match tolerances (metres), matching Y4NGZType05's proven topology thresholds.
        internal const float DoorwayMatchHorizontalMetres = 1.25f;
        internal const float DoorwayMatchVerticalMetres = 2f;

        // What a held regular door's cursor shows: vanilla's word for a door that will not open.
        internal const string HeldTip = "Locked";
    }
}

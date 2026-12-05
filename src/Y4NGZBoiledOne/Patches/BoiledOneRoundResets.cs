using Y4NGZMonsters.Shared;

namespace Y4NGZBoiledOne.Patches
{
    // Round resets for this assembly's static state, through the shared RoundReset. Both points run on every
    // machine. PlayersRevived is the end of each round: vanilla's ReviveDeadPlayers runs after the round-end
    // despawn and writes every player's look/move flags false itself, so no holder may outlive it.
    // SessionStarted is StartOfRound.Start: a new session, where nothing from the previous one is still alive
    // and slot ids belong to different players.
    internal static class BoiledOneRoundResets
    {
        internal static void Register()
        {
            // The kill sequence's state on this machine: the running victim hold gives back the view, body,
            // lights and input lock; then the kill's overlay and sounds; then this assembly's copy of
            // PlayerInputLock.
            RoundReset.RegisterRoundAndSession("victim hold", BoiledOneVictimHold.ReleaseActive);
            RoundReset.RegisterRoundAndSession("victim effects", BoiledOneVictimEffects.Clear);
            RoundReset.RegisterRoundAndSession("input lock", PlayerInputLock.ClearAll);

            // The live Boiled One list and host round-cached DunGen room/door map.
            RoundReset.RegisterRoundAndSession("live list", BoiledOneAI.ResetRoundState);
            RoundReset.RegisterRoundAndSession("room map", BoiledOneRoomMap.Clear);
        }
    }
}

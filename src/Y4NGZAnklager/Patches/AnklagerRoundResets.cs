using Y4NGZMonsters.Shared;

namespace Y4NGZAnklager.Patches
{
    // Round reset for this assembly's static state on this machine, through the shared round reset
    // (src/Shared/RoundReset.cs): each part's own state (what it holds on a player it gives back first), this
    // assembly's copy of PlayerInputLock and the live Anklager list. They run after ReviveDeadPlayers, which
    // every machine runs at the end of each round after the round-end despawn, and after StartOfRound.Start,
    // which begins a new session where slot ids belong to different players. Each is its own reset, so one
    // that fails does not skip the next.
    internal static class AnklagerRoundResets
    {
        internal static void Register()
        {
            // The parts first: the lock's holders are forgotten only after what holds a player has let go.
            RoundReset.RegisterRoundAndSession("parts", AnklagerSeams.ResetRound);
            RoundReset.RegisterRoundAndSession("input lock", PlayerInputLock.ClearAll);
            RoundReset.RegisterRoundAndSession("live list", AnklagerAI.ResetRoundState);
        }
    }
}

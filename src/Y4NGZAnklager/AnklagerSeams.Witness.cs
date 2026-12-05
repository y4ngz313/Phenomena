namespace Y4NGZAnklager
{
    internal static partial class AnklagerSeams
    {
        /// <summary>The ledger and the witness stream with their host entry points; null until the plugin installed the seams.</summary>
        internal static AnklagerWitnessService WitnessService { get; private set; }

        static partial void InstallWitness(ref IAnklagerLedger ledger, ref IAnklagerWitness witness)
        {
            WitnessService = new AnklagerWitnessService();
            ledger = WitnessService;
            witness = WitnessService;
        }

        static partial void ResetWitness() => WitnessService?.ResetRound();
    }
}

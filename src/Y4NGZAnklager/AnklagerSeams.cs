using System;

namespace Y4NGZAnklager
{
    /// <summary>
    /// The parts of the Anklager as the other parts see them. Each starts as a default that does nothing; a part
    /// installs its own from its <c>Install</c> method, in its own file.
    /// </summary>
    internal static partial class AnklagerSeams
    {
        internal static IAnklagerLedger Ledger { get; private set; } = new AnklagerNoLedger();

        internal static IAnklagerWitness Witness { get; private set; } = new AnklagerNoWitness();

        internal static IAnklagerWatcher Watcher { get; private set; } = new AnklagerNoWatcher();

        internal static IAnklagerJudgement Judgement { get; private set; } = new AnklagerNoJudgement();

        internal static IAnklagerLocalEffects LocalEffects { get; private set; } = new AnklagerNoLocalEffects();

        internal static IAnklagerFavor Favor { get; private set; } = new AnklagerNoFavor();

        // A part assigns the seams it owns; one it leaves alone, or sets to null, keeps its default.
        static partial void InstallWitness(ref IAnklagerLedger ledger, ref IAnklagerWitness witness);
        static partial void InstallWatcher(ref IAnklagerWatcher watcher);
        static partial void InstallJudgement(ref IAnklagerJudgement judgement);
        static partial void InstallPresentation(ref IAnklagerLocalEffects localEffects);
        static partial void InstallFavor(ref IAnklagerFavor favor);

        // Round boundary, on every machine: a part drops its static state and gives back what it holds.
        static partial void ResetWitness();
        static partial void ResetWatcher();
        static partial void ResetJudgement();
        static partial void ResetPresentation();
        static partial void ResetFavor();

        /// <summary>Once, at plugin load, on every machine.</summary>
        internal static void Install()
        {
            // Each seam is in place before the next part installs, so a later part may subscribe to an earlier one's events here.
            IAnklagerLedger ledger = null;
            IAnklagerWitness witness = null;
            try { InstallWitness(ref ledger, ref witness); } catch (Exception e) { AnklagerAI.Fault("InstallWitness", e); }
            if (ledger != null)
                Ledger = ledger;
            if (witness != null)
                Witness = witness;

            IAnklagerWatcher watcher = null;
            try { InstallWatcher(ref watcher); } catch (Exception e) { AnklagerAI.Fault("InstallWatcher", e); }
            if (watcher != null)
                Watcher = watcher;

            IAnklagerJudgement judgement = null;
            try { InstallJudgement(ref judgement); } catch (Exception e) { AnklagerAI.Fault("InstallJudgement", e); }
            if (judgement != null)
                Judgement = judgement;

            IAnklagerLocalEffects localEffects = null;
            try { InstallPresentation(ref localEffects); } catch (Exception e) { AnklagerAI.Fault("InstallPresentation", e); }
            if (localEffects != null)
                LocalEffects = localEffects;

            IAnklagerFavor favor = null;
            try { InstallFavor(ref favor); } catch (Exception e) { AnklagerAI.Fault("InstallFavor", e); }
            if (favor != null)
                Favor = favor;
        }

        /// <summary>
        /// Round boundary, on every machine: every part resets, in the order witness, watcher, judgement,
        /// presentation, favor.
        /// </summary>
        internal static void ResetRound()
        {
            try { ResetWitness(); } catch (Exception e) { AnklagerAI.Fault("ResetWitness", e); }
            try { ResetWatcher(); } catch (Exception e) { AnklagerAI.Fault("ResetWatcher", e); }
            try { ResetJudgement(); } catch (Exception e) { AnklagerAI.Fault("ResetJudgement", e); }
            try { ResetPresentation(); } catch (Exception e) { AnklagerAI.Fault("ResetPresentation", e); }
            try { ResetFavor(); } catch (Exception e) { AnklagerAI.Fault("ResetFavor", e); }
        }
    }
}

namespace Y4NGZAnklager
{
    internal static partial class AnklagerSeams
    {
        static partial void InstallJudgement(ref IAnklagerJudgement judgement)
        {
            judgement = new AnklagerJudgementService();
            // The witness seam is in place before this part installs; the subscription lasts as long as the plugin.
            Witness.CrimePerceived += AnklagerAI.JudgementOnCrimePerceived;
        }

        static partial void ResetJudgement()
        {
            AnklagerJudgementPlayerHold.ReleaseAll();
            AnklagerJudgementService.Strikes.Clear();
        }
    }
}

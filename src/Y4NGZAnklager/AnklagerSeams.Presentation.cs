namespace Y4NGZAnklager
{
    internal static partial class AnklagerSeams
    {
        static partial void InstallPresentation(ref IAnklagerLocalEffects localEffects)
        {
            localEffects = AnklagerLocalEffects.Instance;
        }

        // Every guilt record goes and every effect on this machine stops at once.
        static partial void ResetPresentation()
        {
            AnklagerLocalEffects.Instance.HostReset();
            AnklagerEffectsRunner.ResetAll();
        }
    }
}

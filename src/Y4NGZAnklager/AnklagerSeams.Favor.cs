namespace Y4NGZAnklager
{
    internal static partial class AnklagerSeams
    {
        /// <summary>The favor part itself, for its own hooks and patches; the other parts use <see cref="Favor"/>.</summary>
        internal static readonly AnklagerFavorService FavorService = new AnklagerFavorService();

        static partial void InstallFavor(ref IAnklagerFavor favor)
        {
            FavorService.Listen(Witness);
            favor = FavorService;
        }

        static partial void ResetFavor()
        {
            FavorService.Reset();
        }
    }
}

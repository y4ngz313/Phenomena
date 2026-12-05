namespace Y4NGZAnklager
{
    internal static partial class AnklagerSeams
    {
        static partial void InstallWatcher(ref IAnklagerWatcher watcher)
        {
            watcher = new AnklagerWatcherService();
        }
    }
}

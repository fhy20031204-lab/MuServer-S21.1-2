namespace MuServer.JoinServer;

internal static class ListReloadWatcherSelfTest
{
    public static void Run() => RunAsync().GetAwaiter().GetResult();

    private static async Task RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "JoinServer-ListWatch-" + Guid.NewGuid().ToString("N"));
        string first = Path.Combine(root, "one", "list.txt");
        string second = Path.Combine(root, "two", "list.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.WriteAllText(first, "old");
        File.WriteAllText(second, "old");
        int calls = 0;
        int failures = 0;
        string observed = string.Empty;
        bool poison = true;
        try
        {
            using (var watcher = new ListReloadWatcher([first, second], () =>
            {
                Interlocked.Increment(ref calls);
                if (poison)
                {
                    poison = false;
                    throw new IOException("injected reload failure");
                }
                Volatile.Write(ref observed, File.Exists(second) ? File.ReadAllText(second) : "missing");
            }, _ => Interlocked.Increment(ref failures), TimeSpan.FromMilliseconds(250)))
            {
                File.WriteAllText(first, "trigger failure");
                await WaitAsync(() => Volatile.Read(ref failures) == 1, "reload errors are isolated");

                // A second save inside the debounce window must be applied, not dropped.
                File.WriteAllText(second, "intermediate");
                await Task.Delay(100);
                File.WriteAllText(second, "final");
                await WaitAsync(() => Volatile.Read(ref observed) == "final", "last save in a burst is applied across configured directories");

                File.Delete(second);
                await WaitAsync(() => Volatile.Read(ref observed) == "missing", "deletion reloads the fail-closed empty list");
                File.WriteAllText(second, "recreated");
                await WaitAsync(() => Volatile.Read(ref observed) == "recreated", "a recreated file reloads");
                string temporary = second + ".new";
                File.WriteAllText(temporary, "renamed");
                File.Move(temporary, second, overwrite: true);
                await WaitAsync(() => Volatile.Read(ref observed) == "renamed", "atomic replacement reloads");

                // Queue a save and dispose before it is due. The pending callback must stop.
                File.WriteAllText(second, "pending");
            }
            int afterDispose = Volatile.Read(ref calls);
            File.WriteAllText(second, "disposed");
            await Task.Delay(400);
            if (Volatile.Read(ref calls) != afterDispose)
                throw new InvalidOperationException("A reload ran after watcher disposal.");
            Console.WriteLine("LIST-RELOAD SELF-TEST PASSED: 6 assertions");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task WaitAsync(Func<bool> condition, string description)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
                throw new InvalidOperationException("List reload timeout: " + description);
            await Task.Delay(20);
        }
    }
}

namespace MuServer.EXDataServer;

internal static class RegressionChecks
{
    private static int _count;
    public static int Count => Volatile.Read(ref _count);
    public static void Passed() => Interlocked.Increment(ref _count);
    public static void Reset() => Interlocked.Exchange(ref _count, 0);
}

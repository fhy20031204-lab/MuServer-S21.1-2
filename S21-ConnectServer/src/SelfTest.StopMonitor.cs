namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    private static bool StopRequestSurvivesLogFailure()
    {
        bool pass;
        try { pass = StopRequestSurvivesLogFailureAsync().GetAwaiter().GetResult(); }
        catch (TimeoutException) { pass = false; }
        Report("AUDIT34 stop.request cancels host even when its log write fails", pass);
        return pass;
    }

    private static async Task<bool> StopRequestSurvivesLogFailureAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_stop_log_failure_" + Guid.NewGuid().ToString("N"));
        TextWriter previous = Console.Error;
        using var errors = new StringWriter();
        using var cts = new CancellationTokenSource();
        try
        {
            int clockReads = 0;
            using var log = new ServerLog(root, () => Interlocked.Increment(ref clockReads) == 1
                ? DateTime.Now : throw new IOException("injected log failure"));
            string stop = Path.Combine(root, "stop.request");
            File.WriteAllText(stop, "stop");
            Console.SetError(errors);
            await Program.MonitorStopRequestAsync(stop, log, cts).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            return cts.IsCancellationRequested && errors.ToString().Contains("injected log failure", StringComparison.Ordinal);
        }
        finally
        {
            cts.Cancel();
            Console.SetError(previous);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}

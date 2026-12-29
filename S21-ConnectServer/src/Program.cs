using System.Text;

namespace MuServer.ConnectServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // CP936 (GBK) is not available by default on .NET Core; the native
        // ServerList.dat is GBK (roadmap §11.2), so register the code-page provider
        // before any parsing happens (parse runs in self-test too).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Tests moved to S21-ConnectServer/tests/MuServer.ConnectServer.Tests.csproj; run that project with the same test flag.");
            return 2;
        }

        using var cancellation = new CancellationTokenSource();
        string logRoot = AppContext.BaseDirectory;
        string stopRequestPath = Path.Combine(logRoot, "runtime", "stop.request");
        string? requestedLogRoot = GetStringArgument(args, "--log-root");
        bool stopRequestPathResolved = requestedLogRoot is null;
        int? runForMilliseconds = GetInt32Argument(args, "--run-for-ms");
        if (runForMilliseconds is > 0)
        {
            cancellation.CancelAfter(runForMilliseconds.Value);
        }

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        // START-01: everything that touches the disk - reading the ini, opening
        // the LOG/PACKET_LOG writers - used to sit OUTSIDE this try. An
        // unreadable ini or log directory therefore escaped as an unhandled
        // exception: no "Fatal:" line, no LOG, and an exit code that is not the
        // agreed 1 (the launcher's stop logic keys on 0/1).
        Task stopMonitor = Task.CompletedTask;
        int exitCode = 1;
        try
        {
            if (requestedLogRoot is not null)
            {
                logRoot = Path.GetFullPath(requestedLogRoot);
                stopRequestPath = Path.Combine(logRoot, "runtime", "stop.request");
                stopRequestPathResolved = true;
            }

            TryDelete(stopRequestPath);

            string configPath = GetStringArgument(args, "--config")
                ?? Path.Combine(AppContext.BaseDirectory, "ConnectServer.ini");
            ConnectServerOptions options = ConnectServerOptions.Load(configPath);
            if (GetInt32Argument(args, "--port") is int port)
            {
                options = options with { ConnectServerPortTcp = Math.Clamp(port, 1, 65535) };
            }

            if (GetInt32Argument(args, "--udp-port") is int udpPort)
            {
                options = options with { ConnectServerPortUdp = Math.Clamp(udpPort, 1, 65535) };
            }

            using var log = new ServerLog(logRoot);
            using var host = new ConnectServerHost(options, log);
            stopMonitor = MonitorStopRequestAsync(stopRequestPath, log, cancellation);
            try
            {
                await host.RunAsync(cancellation.Token).ConfigureAwait(false);
                exitCode = 0;
            }
            finally
            {
                cancellation.Cancel();
                await ObserveStopMonitorAsync(stopMonitor).ConfigureAwait(false);
                stopMonitor = Task.CompletedTask;
            }
        }
        catch (Exception exception)
        {
            string message = "Fatal: " + exception;
            bool logged = false;
            if (stopRequestPathResolved)
            {
                try
                {
                    // An explicit log root never falls back into the application
                    // directory. If that root fails, report the fatal error on stderr.
                    using var fallback = new ServerLog(logRoot);
                    fallback.Warn(message);
                    logged = true;
                }
                catch (Exception)
                {
                }
            }

            if (!logged)
            {
                try
                {
                    Console.Error.WriteLine(message);
                }
                catch (Exception)
                {
                }
            }

            exitCode = 1;
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await stopMonitor.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Stop-monitor cleanup must never replace the server exit code.
            }

            if (stopRequestPathResolved)
            {
                TryDelete(stopRequestPath);
            }
        }

        return exitCode;
    }

    private static string? GetStringArgument(string[] args, string name)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static int? GetInt32Argument(string[] args, string name) =>
        int.TryParse(GetStringArgument(args, name), out int value) ? value : null;

    private static async Task ObserveStopMonitorAsync(Task stopMonitor)
    {
        try
        {
            await stopMonitor.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Terminal cleanup faults must not mask the host result or fatal exception.
        }
    }

    internal static async Task MonitorStopRequestAsync(
        string path,
        ServerLog log,
        CancellationTokenSource cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellation.Token).ConfigureAwait(false))
                {
                    return;
                }

                if (!File.Exists(path))
                {
                    continue;
                }

                cancellation.Cancel();
                try
                {
                    log.Info("Graceful stop requested by local control panel.");
                }
                catch (Exception exception)
                {
                    try { Console.Error.WriteLine("Could not log graceful stop request: " + exception.Message); }
                    catch (Exception) { }
                }

                return;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A transient filesystem or logging failure must not permanently
                // disable graceful stop monitoring. Report when possible, then
                // let the timer retry on its next tick.
                try
                {
                    log.Warn($"Stop-request monitor failed: {exception.Message}");
                }
                catch (Exception)
                {
                    try { Console.Error.WriteLine("Stop-request monitor failed: " + exception.Message); }
                    catch (Exception) { }
                }
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

}

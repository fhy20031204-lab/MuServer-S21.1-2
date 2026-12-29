using System.Text;
using System.Text.Json;

namespace MuServer.ChatServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
            CrashDump.TryWrite(Path.Combine(AppContext.BaseDirectory, "runtime", "dumps"));
        // Native hangs a TopLevelExceptionFilter that dumps with the real EXCEPTION_POINTERS;
        // the AppDomain hook above only sees the managed exception (CHAT2-F-10 / K3-22).
        CrashDump.InstallNativeFilter(Path.Combine(AppContext.BaseDirectory, "runtime", "dumps"));
        try { return await RunAsync(args).ConfigureAwait(false); }
        catch (Exception exception)
        {
            WriteFatalStatus(exception);
            Console.Error.WriteLine("Fatal: " + exception);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTest.Run();
            return 0;
        }

        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Contains("--probe-original", StringComparer.OrdinalIgnoreCase))
        {
            return await OriginalCompatibilityProbe.RunAsync(args).ConfigureAwait(false);
        }

        // C7-10: a present flag whose value cannot be parsed used to install NO
        // timeout at all, so a CI smoke run with a mistyped duration kept the server
        // alive forever while the harness believed it was bounded.
        bool runForRequested = args.Contains("--run-for-ms", StringComparer.OrdinalIgnoreCase);
        int? runForMilliseconds = GetInt32Argument(args, "--run-for-ms");
        if (runForRequested && runForMilliseconds is null)
        {
            Console.Error.WriteLine("--run-for-ms requires an integer number of milliseconds.");
            return 2;
        }

        string configPath = GetStringArgument(args, "--config")
            ?? Path.Combine(AppContext.BaseDirectory, "ChatServer.ini");
        ChatServerOptions options = ChatServerOptions.Load(configPath);
        // Report C8 N-21 / C9-04: the ini port path truncates like the native and only
        // warns, while `--port` is a harness/CI switch - once the flag appears, a
        // missing, non-integer, overflowing, or out-of-range value must fail loudly
        // instead of looking like "not specified" and silently running on the ini port.
        if (args.Contains("--port", StringComparer.OrdinalIgnoreCase))
        {
            string? rawPort = GetStringArgument(args, "--port");
            if (rawPort is null)
            {
                Console.Error.WriteLine("--port requires an integer value within [0, 65535].");
                return 2;
            }

            if (!int.TryParse(rawPort, out int port))
            {
                Console.Error.WriteLine(IsIntegerLiteral(rawPort)
                    ? $"--port {rawPort} overflows a 32-bit integer."
                    : $"--port must be an integer within [0, 65535] (got \"{rawPort}\").");
                return 2;
            }

            if (port is < 0 or > 65535)
            {
                Console.Error.WriteLine($"--port must be within [0, 65535] (got {port}).");
                return 2;
            }

            options = options with { ListenPort = port };
        }

        using var log = new ServerLog(AppContext.BaseDirectory, options.LegacyLogFormat, options.EnablePacketLog);
        // The loader used to fall back to defaults in silence; a UTF-16 or partially
        // filled ini then looked like a working server (CHAT2-L-04).
        foreach (string warning in options.Warnings)
        {
            log.Warn(warning);
        }

        using var cancellation = new CancellationTokenSource();
        string stopRequestPath = Path.Combine(AppContext.BaseDirectory, "runtime", "stop.request");
        TryDelete(stopRequestPath);
        if (runForMilliseconds is int runFor)
        {
            // Report #31 A-10: `--run-for-ms 0` used to mean "never cancel", so a CI
            // smoke test that asked for a zero-length run hung forever. The flag is a
            // duration, not a threshold: 0 or negative means "stop immediately".
            cancellation.CancelAfter(Math.Max(0, runFor));
        }

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        Task stopMonitor = Task.CompletedTask;
        try
        {
            await using var host = new ChatServerHost(options, log);
            stopMonitor = MonitorStopRequestAsync(stopRequestPath, log, cancellation);
            await host.RunAsync(cancellation.Token);
            return 0;
        }
        catch (Exception exception)
        {
            log.Warn("Fatal: " + exception);
            WriteFatalStatus(exception);
            return 1;
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await stopMonitor.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            TryDelete(stopRequestPath);
        }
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

    /// <summary>
    /// C9-04: tells an integer literal that overflowed int apart from text that is not
    /// a number at all, so each --port rejection can say which one it was.
    /// </summary>
    private static bool IsIntegerLiteral(string text)
    {
        int index = text[0] is '+' or '-' ? 1 : 0;
        return index < text.Length && text[index..].All(char.IsAsciiDigit);
    }

    private static async Task MonitorStopRequestAsync(
        string path,
        ServerLog log,
        CancellationTokenSource cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellation.Token).ConfigureAwait(false))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                log.Info("Graceful stop requested by local control panel.");
                cancellation.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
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

    /// <summary>
    /// On a fatal startup failure the host never reaches its running-state writer, so any
    /// status.json left behind by a previous instance would mislead the control panel into
    /// reporting a healthy server. Overwrite it with an explicit exited/failed record.
    /// Report C8 N-10: that record is a SECOND schema (state:"exited" + 7 keys, no
    /// clients/rooms/ipAccess/...), which a panel that assumes the running key set cannot
    /// parse. It is now also mirrored to runtime/status.fatal.json so the forensics copy
    /// survives a later healthy overwrite of status.json.
    /// </summary>
    private static void WriteFatalStatus(Exception exception)
    {
        try
        {
            string runtimeDir = Path.Combine(AppContext.BaseDirectory, "runtime");
            Directory.CreateDirectory(runtimeDir);
            string path = Path.Combine(runtimeDir, "status.json");
            string? inner = exception.InnerException?.Message;
            var status = new
            {
                state = "exited",
                reason = "fatal",
                exitCode = 1,
                error = exception.GetType().Name + ": " + exception.Message,
                innerError = inner,
                pid = Environment.ProcessId,
                updatedUtc = DateTime.UtcNow,
            };
            string json = JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
            File.WriteAllText(Path.Combine(runtimeDir, "status.fatal.json"), json);
        }
        catch
        {
            // best-effort; the host already logged the fatal error.
        }
    }
}

using System.Text;
using System.Text.Json;

namespace MuServer.JoinServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        // F-1 (缺口总账 2026-10-26 §四): the native writes a crash minidump
        // (MiniDumpWriteDump / dbghelp / SetUnhandledExceptionFilter are all in the
        // unpacked image); without this a crash scene was unrecoverable. The
        // AppDomain hook catches managed escapes, the native filter catches the
        // real EXCEPTION_POINTERS — same pairing as the S21-ChatServer lane.
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
            CrashDump.TryWrite(Path.Combine(AppContext.BaseDirectory, "runtime", "dumps"));
        CrashDump.InstallNativeFilter(Path.Combine(AppContext.BaseDirectory, "runtime", "dumps"));
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                SelfTest.Run();
                return 0;
            }
            catch (Exception exception)
            {
                // A failed assertion used to escape as a bare CLR abort (0xE0434352)
                // with the message lost; print it and return a clean failure code.
                Console.Error.WriteLine(exception.ToString());
                return 1;
            }
        }

        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception.ToString());
                return 1;
            }
        }

        if (HasArgument(args, "--analyze-capture"))
        {
            if (!TryGetRequiredArgument(args, "--analyze-capture", out string analyzePath) ||
                !OptionalArgumentIsValid(args, "--analysis-output"))
            {
                return InvalidCaptureArguments("--analyze-capture requires an input path");
            }

            return AnalyzeCapture(analyzePath, GetStringArgument(args, "--analysis-output"));
        }

        if (HasArgument(args, "--replay-capture"))
        {
            if (!TryGetRequiredArgument(args, "--replay-capture", out string replayPath) ||
                !OptionalArgumentIsValid(args, "--replay-output"))
            {
                return InvalidCaptureArguments("--replay-capture requires an input path");
            }

            return ReplayCapture(replayPath, GetStringArgument(args, "--replay-output"));
        }

        if (HasArgument(args, "--diff-capture"))
        {
            if (!TryGetTwoArguments(args, "--diff-capture", out string leftPath, out string rightPath) ||
                leftPath.StartsWith("--", StringComparison.Ordinal) ||
                rightPath.StartsWith("--", StringComparison.Ordinal) ||
                !OptionalArgumentIsValid(args, "--diff-output"))
            {
                return InvalidCaptureArguments("--diff-capture requires left and right input paths");
            }

            return DiffCapture(leftPath, rightPath, GetStringArgument(args, "--diff-output"));
        }

        string configPath = GetStringArgument(args, "--config")
            ?? Path.Combine(AppContext.BaseDirectory, "JoinServer.ini");
        JoinServerOptions options;
        try
        {
            options = JoinServerOptions.Load(configPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The ini exists but cannot be opened (permissions, exclusive lock,
            // path shape). IniDocument already degrades an unreadable file to the
            // parser defaults; anything that still escapes must not leave the
            // process dying before it can write a fatal status file -- which is
            // exactly what used to happen, because this load sat outside the try.
            using var fatalLog = new ServerLog(AppContext.BaseDirectory);
            fatalLog.Warn($"Fatal: configuration {configPath} could not be loaded: {exception}");
            WriteFatalStatus(exception);
            return 1;
        }

        if (options.ConfigLoadError is { } configError)
        {
            using var configLog = new ServerLog(AppContext.BaseDirectory);
            configLog.Warn($"[Config] {configError} -- falling back to parser defaults");
        }
        if (GetInt32Argument(args, "--port") is int port)
        {
            options = options with { ListenPort = port };
        }

        if (GetInt32Argument(args, "--capture-only") is int captureOnly)
        {
            options = options with { CaptureOnly = captureOnly != 0 };
        }

        if (GetStringArgument(args, "--capture-output") is string captureOutput)
        {
            options = options with { RecordPackets = true, CaptureOutputPath = captureOutput };
        }

        if (GetInt32Argument(args, "--record-packets") is int recordPackets)
        {
            options = options with { RecordPackets = recordPackets != 0 };
        }

        using var log = new ServerLog(AppContext.BaseDirectory);
        if (log.OpenError is { Length: > 0 } logError)
        {
            // Report §五 A-26 ⚠: the log constructor used to sit outside any try, so a
            // read-only LOG directory killed the process before it could write a
            // status file. It now degrades to console-only; surface that once.
            log.Warn("[ServerLog] " + logError);
        }

        // JS27-07 (2026-10-27): the native connects to the database FIRST and, on
        // failure, opens no listener at all (A-11, live: LOG only shows
        // "Could not connect to database", the process stays alive, and the pid
        // owns zero listeners). This rewrite binds first and turns every database
        // failure into a protocol answer through SafeAccountRepository, so an
        // operator can see the socket come up while the database is being repaired.
        // This is a declared engineering divergence, not an equivalence claim.
        IAccountRepository rawRepository = options.CaptureOnly
            ? new OfflineAccountRepository()
            : new SqlAccountRepository(options);
        // Report §三.2 / A-35: one SQL hiccup used to bubble out of the frame handler,
        // land in the receive loop's catch-all and let the finally clause tear the
        // whole connection (and every account it owned) down. The decorator turns a
        // database failure into the native "return a failure code, keep the session"
        // answer instead.
        IAccountRepository repository = new SafeAccountRepository(rawRepository, log);
        using var cancellation = new CancellationTokenSource();
        string stopRequestPath = Path.Combine(AppContext.BaseDirectory, "runtime", "stop.request");
        TryDelete(stopRequestPath);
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

        Task stopMonitor = Task.CompletedTask;
        try
        {
            await using var host = new JoinServerHost(options, log, repository);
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

    private static int AnalyzeCapture(string inputPath, string? outputPath)
    {
        try
        {
            JoinCaptureDocument document = JoinCaptureAnalysisEngine.Load(inputPath);
            JoinCaptureAnalysis analysis = JoinCaptureAnalysisEngine.Analyze(document);
            if (outputPath is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(analysis, JoinCaptureJson.Options));
            }
            else
            {
                JoinCaptureFile.Write(outputPath, analysis);
                Console.WriteLine($"CAPTURE ANALYSIS WRITTEN: {Path.GetFullPath(outputPath)}");
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine("CAPTURE ANALYSIS FAILED: " + exception.Message);
            return 1;
        }
    }

    private static int DiffCapture(string leftPath, string rightPath, string? outputPath)
    {
        try
        {
            JoinCaptureDiff diff = JoinCaptureDiffEngine.Diff(
                JoinCaptureAnalysisEngine.Load(leftPath),
                JoinCaptureAnalysisEngine.Load(rightPath));
            if (outputPath is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(diff, JoinCaptureJson.Options));
            }
            else
            {
                JoinCaptureFile.Write(outputPath, diff);
                Console.WriteLine($"CAPTURE DIFF WRITTEN: {Path.GetFullPath(outputPath)}");
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine("CAPTURE DIFF FAILED: " + exception.Message);
            return 1;
        }
    }

    private static int ReplayCapture(string inputPath, string? outputPath)
    {
        try
        {
            JoinReplayResult replay = JoinCaptureReplayEngine.Replay(JoinCaptureAnalysisEngine.Load(inputPath));
            if (outputPath is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(replay, JoinCaptureJson.Options));
            }
            else
            {
                JoinCaptureFile.Write(outputPath, replay);
                Console.WriteLine($"CAPTURE REPLAY WRITTEN: {Path.GetFullPath(outputPath)}");
            }

            return replay.InvalidEventCount == 0 ? 0 : 1;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine("CAPTURE REPLAY FAILED: " + exception.Message);
            return 1;
        }
    }

    private static bool HasArgument(string[] args, string name) =>
        args.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetRequiredArgument(string[] args, string name, out string value)
    {
        value = string.Empty;
        for (int index = 0; index < args.Length; index++)
        {
            if (!args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            value = args[index + 1];
            return true;
        }

        return false;
    }

    private static bool OptionalArgumentIsValid(string[] args, string name)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (!args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal);
        }

        return true;
    }

    private static int InvalidCaptureArguments(string message)
    {
        Console.Error.WriteLine("CAPTURE ARGUMENTS FAILED: " + message);
        return 2;
    }

    private static bool TryGetTwoArguments(string[] args, string name, out string left, out string right)
    {
        for (int index = 0; index < args.Length - 2; index++)
        {
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                left = args[index + 1];
                right = args[index + 2];
                return true;
            }
        }

        left = string.Empty;
        right = string.Empty;
        return false;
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

    private static void WriteFatalStatus(Exception exception)
    {
        try
        {
            string runtimeDir = Path.Combine(AppContext.BaseDirectory, "runtime");
            Directory.CreateDirectory(runtimeDir);
            string path = Path.Combine(runtimeDir, "status.json");
            var status = new
            {
                state = "exited",
                reason = "fatal",
                exitCode = 1,
                error = exception.GetType().Name + ": " + exception.Message,
                pid = Environment.ProcessId,
                updatedUtc = DateTime.UtcNow,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // best-effort; the host already logged the fatal error.
        }
    }
}

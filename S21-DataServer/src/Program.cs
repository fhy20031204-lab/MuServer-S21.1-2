using System.Text;
using System.Text.Json;

namespace MuServer.DataServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        // GBK 代码页一次注册（P1-1，2026-10-24）：账号/角色名按 GBK 编解码的前提（.NET Core 默认无 936）。
        Handlers.GbkInit.Ensure();
        if (args.Contains("--dispatch-inventory", StringComparer.OrdinalIgnoreCase))
        {
            string? inventoryPath = GetStringArgument(args, "--dispatch-inventory");
            if (string.IsNullOrWhiteSpace(inventoryPath))
            {
                Console.Error.WriteLine("--dispatch-inventory requires an output JSON path.");
                return 2;
            }
            string output = Path.GetFullPath(inventoryPath);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using var inventoryLog = new ServerLog(Path.Combine(Path.GetTempPath(),
                "MuServer.DataServer.Inventory", Guid.NewGuid().ToString("N")));
            // Constructor only: load the real registration table with no socket listener or SQL access.
            await using var inventoryHost = new DataServerHost(
                new DataServerOptions { CaptureOnly = true, UseControlIp = false }, inventoryLog);
            if (inventoryHost.DispatcherConflictCount != 0)
                throw new InvalidOperationException("Cannot export a conflicted dispatch table.");
            File.WriteAllText(output, JsonSerializer.Serialize(inventoryHost.DispatchInventory,
                new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"DISPATCH-INVENTORY: {inventoryHost.DispatchInventory.Count} registrations -> {output}");
            return 0;
        }
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            SelfTest.Run();
            await CrossServerSelfTest.RunAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Contains("--cross-server-test", StringComparer.OrdinalIgnoreCase))
        {
            await CrossServerSelfTest.RunAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
            return 0;
        }

        string configPath = GetStringArgument(args, "--config")
            ?? Path.Combine(AppContext.BaseDirectory, "DataServer.ini");
        DataServerOptions options;
        try { options = DataServerOptions.Load(configPath); }
        catch (Exception error)   // 配置装载失败一律走致命退出契约（含解析类 Format/Overflow）
        {
            Console.Error.WriteLine($"Configuration error: {error.Message}");
            WriteFatalStatus(error, exitCode: 2);
            return 2;
        }
        if (args.Contains("--isolated-db-test", StringComparer.OrdinalIgnoreCase))
        {
            if (GetStringArgument(args, "--config") is null)
            {
                Console.Error.WriteLine("--isolated-db-test requires an explicit --config path (creates and removes its own scratch database).");
                return 2;
            }
            try
            {
                await SelfTestLiveSqlGap26.RunAsync(options).ConfigureAwait(false);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
        if (GetInt32Argument(args, "--port") is int port)
        {
            options = options with { ListenPort = port };
        }

        if (GetInt32Argument(args, "--capture-only") is int captureOnly)
        {
            options = options with { CaptureOnly = captureOnly != 0 };
        }

        using var log = new ServerLog(AppContext.BaseDirectory);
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
            await using var host = new DataServerHost(options, log);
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

    private static void WriteFatalStatus(Exception exception, int exitCode = 1)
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
                exitCode,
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

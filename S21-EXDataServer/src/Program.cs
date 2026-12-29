using System.Text;
using System.Text.Json;

namespace MuServer.EXDataServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"EXDataServer startup failed: {exception.Message}");
            if (args.Contains("--self-test") || args.Contains("--integration-test"))
                Console.Error.WriteLine(exception);
            WriteFatalStatus(exception);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            RegressionChecks.Reset();
            SelfTest.Run();
            ShopRepairSelfTest.Run();
            StartupRegressionSelfTest.Run();
            Console.WriteLine($"ASSERTIONS PASSED: {RegressionChecks.Count}");
            return 0;
        }

        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
        {
            RegressionChecks.Reset();
            await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunGapRegressionAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunPartyRepairAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunGapMatrixAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopRepairAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopSettlementConcurrencyAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopWalletAsync().ConfigureAwait(false);
            await IntegrationSelfTest.RunShopWalletCompensationAsync().ConfigureAwait(false);
            Console.WriteLine($"ASSERTIONS PASSED: {RegressionChecks.Count}");
            return 0;
        }

        string configPath = GetStringArgument(args, "--config")
            ?? Path.Combine(AppContext.BaseDirectory, "EXDataServer.ini");
        bool explicitCapture = GetInt32Argument(args, "--capture-only") is int capture && capture != 0;
        EXDataServerOptions options = !File.Exists(configPath) && explicitCapture
            ? new EXDataServerOptions { CaptureOnly = true }
            : EXDataServerOptions.Load(configPath);
        if (args.Contains("--check-schema", StringComparer.OrdinalIgnoreCase))
        {
            using var schemaLog = new ServerLog(AppContext.BaseDirectory);
            var sql = new SqlExDataRepository(options, schemaLog);
            var rows = await sql.QueryAsync(
                "SELECT " +
                "(SELECT COUNT(*) FROM sys.parameters WHERE object_id=OBJECT_ID('dbo.WZ_InsertWaitPartyMatching') AND parameter_id>0) AS WaitParameters, " +
                "(SELECT COUNT(*) FROM sys.parameters WHERE object_id=OBJECT_ID('dbo.WZ_InsertPartyMatchingList') AND parameter_id>0) AS CreateParameters, " +
                "CASE WHEN COL_LENGTH('dbo.T_WaitPartyMatching','UseAssingHelper') IS NULL THEN 0 ELSE 1 END AS HasHelperColumn, " +
                "CASE WHEN OBJECT_ID('dbo.WZ_GetPartyMatchingWaitMemberInfo','P') IS NULL THEN 0 ELSE 1 END AS HasWaitMemberInfo, " +
                "CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_EXDSShopWalletLedger_ReserveKey_Kind' " +
                "AND object_id=OBJECT_ID('dbo.EXDSShopWalletLedger') AND is_unique=1) THEN 1 ELSE 0 END AS HasLedgerUniqueIndex, " +
                ExSchemaContract.CountObjects(ExSchemaContract.Tables, "U", "BaseTables") + ", " +
                ExSchemaContract.CountObjects(ExSchemaContract.Procedures, "P", "Procedures"),
                CancellationToken.None).ConfigureAwait(false);
            bool valid = rows.Count == 1 && rows[0].GetValueOrDefault("WaitParameters") == "7"
                && rows[0].GetValueOrDefault("CreateParameters") == "13"
                && rows[0].GetValueOrDefault("HasHelperColumn") == "1"
                && rows[0].GetValueOrDefault("HasWaitMemberInfo") == "1"
                && rows[0].GetValueOrDefault("HasLedgerUniqueIndex") == "1"
                && rows[0].GetValueOrDefault("BaseTables") == ExSchemaContract.Tables.Length.ToString()
                && rows[0].GetValueOrDefault("Procedures") == ExSchemaContract.Procedures.Length.ToString();
            Console.WriteLine(valid ? "S21 EXDS SCHEMA PASSED: dependency tables, procedures and S21 party parameters present" :
                "S21 EXDS SCHEMA FAILED: verify SQL connectivity and apply sql/000_exds_base.sql, 001_wait_party_matching_s21.sql, 002_personal_shop_s21.sql, 003_shop_wallet_ledger.sql in order. This check verifies object presence, the party parameter counts and the wallet-ledger unique (ReserveKey,Kind) index, not every column type.");
            return valid ? 0 : 1;
        }
        if (GetInt32Argument(args, "--port") is int port)
        {
            if (port < 0 || port > ushort.MaxValue)
            {
                Console.Error.WriteLine("--port must be between 0 and 65535.");
                return 1;
            }
            options = options with { ListenPort = port };
        }

        if (GetInt32Argument(args, "--capture-only") is int captureOnly)
        {
            options = options with { CaptureOnly = captureOnly != 0 };
        }

        using var log = new ServerLog(AppContext.BaseDirectory);
        IExDataRepository repository = options.CaptureOnly
            ? new OfflineExDataRepository()
            : new SqlExDataRepository(options, log);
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
            await using var host = new EXDataServerHost(options, log, repository);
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
            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            // best-effort; the host already logged the fatal error.
        }
    }
}

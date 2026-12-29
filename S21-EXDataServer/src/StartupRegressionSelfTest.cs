namespace MuServer.EXDataServer;

internal static class StartupRegressionSelfTest
{
    public static void Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "exds37-options-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "EXDataServer.ini");
        try
        {
            bool rejected = false;
            try { EXDataServerOptions.Load(path); }
            catch (FileNotFoundException) { rejected = true; }
            Check(rejected, "T-8 missing deployment configuration must fail startup");
            File.WriteAllText(path, "[EXDataServerInfo]\nEXDataServerPort=0\n");
            Check(!EXDataServerOptions.Load(path).CaptureOnly,
                "T-8 omitted CaptureOnly key preserves live service mode");
            File.AppendAllText(path, "CaptureOnly=1\n");
            Check(EXDataServerOptions.Load(path).CaptureOnly, "T-8 diagnostic mode remains explicit");

            // G13①/② (跨服台账共用坑, 2026-11-05): a native-shaped ini without Db keys defaults
            // the endpoint to localhost,1433 and selects integrated authentication for the
            // empty-credential shape (the release-package inis never carried USER/PASS).
            EXDataServerOptions nativeShape = EXDataServerOptions.Load(path);
            Check(nativeShape.DbServer == "localhost,1433",
                "T-13 a native-shaped ini defaults DbServer to localhost,1433 (G13①)");
            Check(SqlExDataRepository.IsIntegratedAuth(nativeShape),
                "T-13 an ini without USER/PASS keys selects integrated auth (G13②)");
            string integratedCs = SqlExDataRepository.BuildConnectionString(nativeShape);
            Check(integratedCs.Contains("Integrated Security=True", StringComparison.OrdinalIgnoreCase),
                "T-13 the integrated-auth connection string carries Integrated Security=True");
            Check(!integratedCs.Contains("User ID=", StringComparison.OrdinalIgnoreCase),
                "T-13 the integrated-auth connection string carries no empty SQL credentials");
            Check(SqlExDataRepository.BuildConnectionString(nativeShape with { DbUser = "sa" })
                    .Contains("User ID=sa", StringComparison.OrdinalIgnoreCase),
                "T-13 any explicit user keeps SQL authentication");
            Check(!SqlExDataRepository.IsIntegratedAuth(nativeShape with { DbPassword = "x" }),
                "T-13 a password with an empty user still uses SQL authentication");

            // G11 (跨服台账): a tracked ini must not carry the credential - deployments inject it
            // through MUES_DB_*. The override must win over the ini, and an unset variable must
            // leave the ini value untouched.
            File.AppendAllText(path, "DbPassword=ini-secret\nDbUser=ini-user\n");
            Environment.SetEnvironmentVariable("MUES_DB_PASSWORD", "env-secret");
            try
            {
                EXDataServerOptions live = EXDataServerOptions.Load(path);
                Check(live.DbPassword == "env-secret", "T-9 MUES_DB_PASSWORD overrides the ini credential");
                Check(live.DbUser == "ini-user", "T-9 an unset MUES_DB_USER leaves the ini value in place");
            }
            finally
            {
                Environment.SetEnvironmentVariable("MUES_DB_PASSWORD", null);
            }

            Check(EXDataServerOptions.Load(path).DbPassword == "ini-secret",
                "T-9 clearing the variable falls back to the ini value");
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
        Console.WriteLine("STARTUP REGRESSION PASSED: missing configuration and explicit diagnostic mode.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        RegressionChecks.Passed();
    }
}

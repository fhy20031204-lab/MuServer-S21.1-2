using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using EX = MuServer.EXDataServer;

internal static class Program
{
    private static int _checks;
    private static string Connection(string database, string user, string password) => new SqlConnectionStringBuilder
    {
        DataSource = "127.0.0.1,1433", InitialCatalog = database,
        UserID = user, Password = password, TrustServerCertificate = true,
        Encrypt = false, ConnectTimeout = 5,
    }.ConnectionString;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 2) { Console.Error.WriteLine("Usage: LiveSql35 <repository> <MUPAK directory> [--apply-muonline]"); return 2; }
        string root = Path.GetFullPath(args[0]), pack = Path.GetFullPath(args[1]);
        string output = Path.Combine(root, "build/exds-repair35/live-sql", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(output);
        string credentials = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(pack, "数据库密码.txt")));
        string user = Credential(credentials, "数据库账号"), password = Credential(credentials, "密码");
        string testDatabase = "EXDS35_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
        try
        {
            using var master = new SqlConnection(Connection("master", user, password));
            await master.OpenAsync();
            string version = Convert.ToString(await Scalar(master, "SELECT SERVERPROPERTY('ProductVersion')"))!;
            Console.WriteLine($"SQL connected: version={version}; creating isolated database {testDatabase}");
            await Execute(master, $"CREATE DATABASE [{testDatabase}]");
            using var isolated = new SqlConnection(Connection(testDatabase, user, password));
            await isolated.OpenAsync();
            await Execute(isolated, """
                CREATE TABLE dbo.T_WaitPartyMatching (
                    IdentNo bigint IDENTITY PRIMARY KEY, LeaderName varchar(10), MemberName varchar(10),
                    Class tinyint, MemberLevel smallint, MemberDBNumber int, JoinType int, RegDate datetime);
                INSERT dbo.T_WaitPartyMatching (LeaderName,MemberName,Class,MemberLevel,MemberDBNumber,JoinType,RegDate)
                VALUES ('OldLeader','Existing',2,123,111,0,GETDATE());
                """);
            string script = File.ReadAllText(Path.Combine(root, "S21-EXDataServer/sql/001_wait_party_matching_s21.sql"));
            await Apply(isolated, script);
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM dbo.T_WaitPartyMatching WHERE MemberName='Existing'")) == 1,
                "upgrade preserves pre-existing rows");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM sys.parameters WHERE object_id=OBJECT_ID('dbo.WZ_InsertWaitPartyMatching') AND parameter_id>0")) == 7,
                "SQL 2014 accepts seven-parameter migration");
            await Apply(isolated, script);
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM dbo.T_WaitPartyMatching")) == 1,
                "reapplying upgrade is idempotent");

            // Exercise production SqlExDataRepository (not a fake connection or SQL clone).
            using var repositoryLog = new EX.ServerLog(Path.Combine(output, "repository"));
            var repository = new EX.SqlExDataRepository(new EX.EXDataServerOptions
            { DbServer = "127.0.0.1,1433", Database = testDatabase, DbUser = user, DbPassword = password }, repositoryLog);
            int inserted = await repository.ExecuteAsync(
                "EXEC WZ_InsertWaitPartyMatching @leader,@member,@class,@level,@db,@join,@helper", default,
                ("@leader", "Leader"), ("@member", "Applicant"), ("@class", 3), ("@level", 321),
                ("@db", 222), ("@join", 1), ("@helper", 1));
            Check(inserted == 0, "production executor reads result zero from successful NOCOUNT procedure");
            int duplicate = await repository.ExecuteAsync(
                "EXEC WZ_InsertWaitPartyMatching 'Leader','Applicant',3,321,222,1,1", default);
            Check(duplicate == -1, "duplicate keeps native negative result");
            var applicant = await repository.QueryAsync("EXEC WZ_GetPartyMatchingWaitMemberInfo @name", default, ("@name", "Applicant"));
            Check(applicant.Count == 1 && applicant[0]["Class"] == "3" && applicant[0]["MemberLevel"] == "321"
                && applicant[0]["UseAssingHelper"] == "1", "production wait-member query returns persisted level/class/helper");
            Check(await repository.ExecuteAsync("EXEC WZ_InsertWaitPartyMatching 'Leader','Legacy',1,200,333,0", default) == 0,
                "legacy six-parameter caller remains compatible");
            Check(Convert.ToInt32(await Scalar(isolated, "SELECT UseAssingHelper FROM dbo.T_WaitPartyMatching WHERE MemberName='Legacy'")) == 0,
                "six-parameter call persists helper default zero");
            Check(await repository.ExecuteAsync("SET NOCOUNT ON; UPDATE dbo.T_WaitPartyMatching SET MemberLevel=322 WHERE MemberName='Applicant'", default) == 0,
                "successful NOCOUNT DML is not an SQL failure");
            Check(await repository.ExecuteAsync("EXEC dbo.EXDS35_MissingProcedure", default) == -1,
                "SQL execution error returns failure");
            int[] concurrent = await Task.WhenAll(
                repository.ExecuteAsync("EXEC WZ_InsertWaitPartyMatching 'Leader','Concurrent',1,100,444,0,0", default),
                repository.ExecuteAsync("EXEC WZ_InsertWaitPartyMatching 'Leader','Concurrent',1,100,444,0,0", default));
            Check(concurrent.Order().SequenceEqual(new[] { -1, 0 })
                && Convert.ToInt32(await Scalar(isolated, "SELECT COUNT(*) FROM dbo.T_WaitPartyMatching WHERE MemberName='Concurrent'")) == 1,
                "concurrent duplicate requests insert exactly one applicant");

            // Read the actual S21 thirteen-argument procedure from MuOnline, then run
            // it against schema cloned WITHOUT player rows into the isolated database.
            using var live = new SqlConnection(Connection("MuOnline", user, password));
            await live.OpenAsync();
            string createDefinition = Convert.ToString(await Scalar(live,
                "SELECT OBJECT_DEFINITION(OBJECT_ID('dbo.WZ_InsertPartyMatchingList'))")) ?? "";
            Check(createDefinition.Length > 0, "actual MuOnline create procedure is available");
            await Execute(isolated, "SELECT TOP(0) * INTO dbo.T_PartyMatching FROM MuOnline.dbo.T_PartyMatching");
            await Execute(isolated, Regex.Replace(createDefinition, @"\b(?:CREATE|ALTER)\s+PROC(?:EDURE)?\b", "CREATE PROCEDURE", RegexOptions.IgnoreCase));
            var createParameters = new (string Name, object Value)[]
            {
                ("@leader", "SqlLeader"), ("@title", "EXDS35 test"), ("@password", ""), ("@min", 100),
                ("@max", 400), ("@count", 1), ("@usePassword", 0), ("@accept", 0), ("@channel", 201),
                ("@gens", 1), ("@level", 321), ("@class", 3), ("@energy", 1),
            };
            int createResult = await repository.ExecuteAsync(
                "EXEC WZ_InsertPartyMatchingList @leader,@title,@password,@min,@max,@count,@usePassword,@accept,@channel,@gens,@level,@class,@energy",
                default, createParameters);
            Check(createResult >= 0 && Convert.ToInt32(await Scalar(isolated,
                "SELECT COUNT(*) FROM dbo.T_PartyMatching WHERE PartyLeaderName='SqlLeader' AND LeaderChannel=201")) == 1,
                "actual thirteen-parameter create procedure persists channel 201");
            Check(await CheckSchema(root, testDatabase, user, password) == 0,
                "production --check-schema passes against verified isolated schema");

            bool applied = args.Contains("--apply-muonline");
            foreach (string procedure in new[] { "WZ_InsertWaitPartyMatching", "WZ_GetPartyMatchingWaitMemberInfo" })
            {
                string original = Convert.ToString(await Scalar(live, $"SELECT OBJECT_DEFINITION(OBJECT_ID('dbo.{procedure}'))")) ?? "";
                File.WriteAllText(Path.Combine(output, procedure + ".before.sql"), original, Encoding.UTF8);
            }
            if (applied)
            {
                long before = Convert.ToInt64(await Scalar(live, "SELECT COUNT_BIG(*) FROM dbo.T_WaitPartyMatching"));
                using (var transaction = live.BeginTransaction())
                {
                    await Apply(live, script, transaction);
                    transaction.Commit();
                }
                long after = Convert.ToInt64(await Scalar(live, "SELECT COUNT_BIG(*) FROM dbo.T_WaitPartyMatching"));
                Check(before == after, "MuOnline upgrade preserves waiting row count");
                Check(await CheckSchema(root, "MuOnline", user, password) == 0,
                    "production --check-schema passes on actual MuOnline");
            }
            File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
            { passed = true, checks = _checks, version, testDatabase, appliedToMuOnline = applied,
                testDatabaseRetained = true, credentialsLogged = false }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"LIVE SQL REGRESSION PASSED: {_checks} checks; appliedToMuOnline={applied}; evidence={output}");
            return 0;
        }
        catch (Exception error)
        {
            // Never print a connection string or credential file contents.
            Console.Error.WriteLine($"LIVE SQL REGRESSION FAILED: {error.GetType().Name}: {error.Message}");
            File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
            { passed = false, checks = _checks, testDatabase, error = error.Message }));
            return 1;
        }
    }

    private static string Credential(string text, string key)
    {
        var match = Regex.Match(text, @"(?m)^" + Regex.Escape(key) + @"\s*[:：=]?\s*(\S+)\s*$");
        if (!match.Success) throw new InvalidDataException("Credential file format is not recognized.");
        return match.Groups[1].Value;
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; Console.WriteLine("PASS " + message); }
    private static async Task<object?> Scalar(SqlConnection connection, string sql)
    { using var command = new SqlCommand(sql, connection); return await command.ExecuteScalarAsync(); }
    private static async Task Execute(SqlConnection connection, string sql)
    { using var command = new SqlCommand(sql, connection) { CommandTimeout = 30 }; await command.ExecuteNonQueryAsync(); }
    private static async Task Apply(SqlConnection connection, string script, SqlTransaction? transaction = null)
    {
        foreach (string batch in Regex.Split(script, @"^\s*GO\s*(?:--[^\r\n]*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch))
            {
                using var command = new SqlCommand(batch, connection, transaction) { CommandTimeout = 30 };
                await command.ExecuteNonQueryAsync();
            }
    }
    private static async Task<int> CheckSchema(string root, string database, string user, string password)
    {
        string file = Path.Combine(Path.GetTempPath(), "exds35-sql-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            File.WriteAllText(file, $"[EXDataServerInfo]\nDbServer=127.0.0.1,1433\nDbDatabase={database}\nDbUser={user}\nDbPassword={password}\n");
            return await EX.Program.Main(["--check-schema", "--config", file]);
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }
}

using System.Buffers.Binary;
using System.Data;
using System.Data.Odbc;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using DS = MuServer.DataServer;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static partial class Program
{
    private static readonly List<Process> Owned = new();
    private static readonly List<object> Results = new();
    private static string Output = "";
    private static string Database = "";
    private static string RewriteDatabase = "";
    private static string DsnName = "";
    private static DS.DataServerOptions Options = new();
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(35);
    private static bool DsnCreated;
    private static bool TraceCreated;
    private static bool LoginCreated;
    private static string NativeUser="", NativePassword="";

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 1 && args[0] == "--self-test") return await SelfTest();
        if (args.Length == 1 && args[0] == "--list-cases")
        { foreach (var item in CaseCatalog()) Console.WriteLine($"{item.Id}: {item.Label}"); return 0; }
        if (args.Length < 2) { Console.Error.WriteLine("NativeAB <repository-root> <MUPAK-root> [--case ID[,ID...]] [--odbc-trace] [--fixture-test] [--read-timeout 秒] | --fault-disconnect | --fault-kill | --fault-deadlock | --list-cases | --self-test"); return 2; }
        // 故障矩阵三支（断连 / 掉电 / 死锁互推）：只起重写侧，不复用 A/B 对拍目录；路由必须在 SelectCases 之前。
        string? faultFlag = args.Skip(2).FirstOrDefault(argument => argument is "--fault-disconnect" or "--fault-kill" or "--fault-deadlock");
        if (faultFlag is not null)
            return await RunFaultTests(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]),
                faultFlag == "--fault-kill" ? "kill" : faultFlag == "--fault-deadlock" ? "deadlock" : "disconnect");
        TimeSpan? readTimeout = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--read-timeout") continue;
            if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out int seconds) || seconds is < 1 or > 300)
            { Console.Error.WriteLine("--read-timeout expects 1..300 seconds."); return 2; }
            readTimeout = TimeSpan.FromSeconds(seconds);
        }
        List<NativeCase> selected;
        try { selected = SelectCases(args.Skip(2).ToArray()); }
        catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 2; }
        string root = Path.GetFullPath(args[0]), pack = Path.GetFullPath(args[1]);
        string id = Guid.NewGuid().ToString("N");
        Database = "MuDsAB_" + id[..16];
        RewriteDatabase = "MuDsAB_" + id[16..];
        // 原版两条连接路径共用同一 ini 键：SQLConnect 拿它当数据源名，
        // CQueryManager 拼 `DRIVER={SQL Server};Server=(local);DATABASE=%s;…` 时拿它当**库名**
        // （见 src/DataServer.ini §SQL endpoint）。两者不同名 ⇒ CQueryManager 连不上，句柄恒 0，
        // 首条 SQL 即 SQL_INVALID_HANDLE(-2)，原版进无终止的诊断循环、永不回帧（DS41-B2 根因）。
        DsnName = Database;
        NativeUser="DsAB_"+id[..12];NativePassword="DsAB!"+Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        Output = Path.Combine(root, "build", "ds-native-ab", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + id[..6]);
        Directory.CreateDirectory(Output);
        Options = DS.DataServerOptions.Load(Path.Combine(root, "S21-DataServer/src/DataServer.ini"));
        var createdDatabases = new List<string>();
        string phase = "inspect original assets";
        int result = 1;
        try
        {
            string server = Path.Combine(pack, "MUS2026/SERVER");
            string nativeSource = Path.Combine(server, "DataServer/DataServer.exe");
            string originalHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(nativeSource)));
            string localHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(root, "S21-DataServer/DataServer.exe"))));
            if (originalHash != localHash) throw new InvalidOperationException("Original executable does not match the reverse-engineered sample.");
            await File.WriteAllTextAsync(Path.Combine(Output, "manifest.json"), JsonSerializer.Serialize(new
            { mode = args.Contains("--fixture-test") ? "fixture-test" : "native-ab", originalPath = nativeSource, originalSha256 = originalHash, database = Database, rewriteDatabase = RewriteDatabase, sourceBackup = Path.Combine(pack, "MUS2026/DB/MuOnline.BAK"), cases = selected.Select(c => c.Id),
                rewriteAssembly = typeof(DS.DataServerOptions).Assembly.Location,
                rewriteSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(typeof(DS.DataServerOptions).Assembly.Location))) }, JsonOptions));
            string nativeDirectory = Path.Combine(Output, "native", "DataServer");
            Directory.CreateDirectory(nativeDirectory);
            foreach (string name in new[] { "DataServer.exe", "DataServer.ini", "AllowableIpList.txt", "BadSyntax.txt" })
                File.Copy(Path.Combine(server, "DataServer", name), Path.Combine(nativeDirectory, name));
            CopyDirectory(Path.Combine(server, "Data"), Path.Combine(Output, "native", "Data"));
            phase = "restore package backup into unique scratch database";
            foreach (string targetDatabase in new[] { Database, RewriteDatabase })
            {
                using (var master = Open("master"))
                {
                    string backup = Path.Combine(pack, "MUS2026/DB/MuOnline.BAK");
                    using var files = master.CreateCommand();
                    files.CommandTimeout = 30;
                    files.CommandText = $"RESTORE FILELISTONLY FROM DISK={Sql(backup)}";
                    var moves = new List<string>();
                    using (var reader = await files.ExecuteReaderAsync())
                    {
                        int n = 0;
                        while (await reader.ReadAsync())
                        {
                            string logical = reader.GetString(reader.GetOrdinal("LogicalName"));
                            string type = reader.GetString(reader.GetOrdinal("Type"));
                            string extension = type == "L" ? ".ldf" : n == 0 ? ".mdf" : ".ndf";
                            // SQL Server already owns this package's data directory.
                            string target = Path.Combine(pack, "WWNMP/SQL/MSSQL/Data", targetDatabase + "_" + n++ + extension);
                            moves.Add($"MOVE {Sql(logical)} TO {Sql(target)}");
                        }
                    }
                    if (moves.Count == 0) throw new InvalidOperationException("Backup has no database files.");
                    if (await Scalar(master, $"SELECT DB_ID({Sql(targetDatabase)})") is not null and not DBNull)
                        throw new InvalidOperationException("Scratch database unexpectedly exists.");
                    createdDatabases.Add(targetDatabase); // A failed RESTORE can still leave a database to clean up.
                    await Execute(master, $"RESTORE DATABASE [{targetDatabase}] FROM DISK={Sql(backup)} WITH {string.Join(",", moves)}, RECOVERY");
                }
                using (var db = Open(targetDatabase))
                {
                    long tables = Convert.ToInt64(await Scalar(db, "SELECT COUNT_BIG(*) FROM sys.tables"));
                    long procedures = Convert.ToInt64(await Scalar(db, "SELECT COUNT_BIG(*) FROM sys.procedures"));
                    Console.WriteLine($"RESTORE VERIFIED tables={tables} procedures={procedures} database={targetDatabase}");
                    // Each case/side prepares its own fixture immediately before sending.
                }
            }
            if (args.Contains("--fixture-test"))
            {
                phase = "verify scratch SQL fixtures";
                await VerifySqlFixtures(selected);
                result = Results.Any(value => !JsonSerializer.SerializeToElement(value).GetProperty("passed").GetBoolean()) ? 1 : 0;
            }
            else
            {
                using(var master=Open("master"))
                {
                    await Execute(master,$"CREATE LOGIN [{NativeUser}] WITH PASSWORD={Sql(NativePassword)}, DEFAULT_DATABASE=[{Database}], DEFAULT_LANGUAGE=[us_english], CHECK_POLICY=OFF");
                    LoginCreated=true;
                }
                using(var db=Open(Database))
                    await Execute(db,$"CREATE USER [{NativeUser}] FOR LOGIN [{NativeUser}]; EXEC sp_addrolemember N'db_owner', {Sql(NativeUser)}");
                using (var master=Open("master"))
                {
                    int dbId=Convert.ToInt32(await Scalar(master,$"SELECT DB_ID({Sql(Database)})"));
                    if(dbId<=4) throw new InvalidOperationException("Scratch trace database guard failed.");
                    await Execute(master,$"CREATE EVENT SESSION [{DsnName}] ON SERVER ADD EVENT sqlserver.error_reported(ACTION(sqlserver.client_pid,sqlserver.database_name,sqlserver.sql_text) WHERE ([sqlserver].[database_id]=({dbId}))), ADD EVENT sqlserver.sql_batch_starting(ACTION(sqlserver.client_pid,sqlserver.database_name,sqlserver.sql_text) WHERE ([sqlserver].[database_id]=({dbId}))) ADD TARGET package0.ring_buffer");
                    TraceCreated=true;
                    await Execute(master,$"ALTER EVENT SESSION [{DsnName}] ON SERVER STATE=START");
                }
                int originalPort = FreePort(), rewritePort = FreePort();
                while (rewritePort == originalPort) rewritePort = FreePort();
                string originalIniPath = Path.Combine(nativeDirectory, "DataServer.ini");
                // 原版 SQLConnect 用 DataServerODBC 作数据源名；CQueryManager 用同一值作库名 ⇒ DSN 与库同名。
                CreateScratchDsn();
                string originalIni = await File.ReadAllTextAsync(originalIniPath);
                originalIni = SetIni(originalIni, "DataServerODBC", DsnName);
                originalIni = SetIni(originalIni, "DataServerPort", originalPort.ToString());
                originalIni = SetIni(originalIni, "DataServerUSER", NativeUser);
                originalIni = SetIni(originalIni, "DataServerPASS", NativePassword);
                await File.WriteAllTextAsync(originalIniPath, originalIni, new UTF8Encoding(false));
                phase = "start package local license service";
                bool licenseAlreadyRunning = IsListening(1235);
                if (!licenseAlreadyRunning)
                {
                    string license = Path.Combine(Output, "MuDevsLicEmulator.exe");
                    File.Copy(Path.Combine(server, "MuDevsLicEmulator.exe"), license);
                    Process process = Start(license, Output);
                    await WaitPort(1235, process);
                }
                phase = "start original DataServer copy";
                Process original = Start(Path.Combine(nativeDirectory, "DataServer.exe"), nativeDirectory);
                await WaitPort(originalPort, original);
                _originalPid = original.Id;
                Console.WriteLine($"ORIGINAL READY pid={original.Id} port={originalPort} hash={originalHash}");
                if(args.Contains("--odbc-trace"))
                {
                    string ready=Path.Combine(Output,"odbc.ready");
                    Process tracer=Start("python",root,Path.Combine(root,"S21-DataServer/tools/NativeAB/trace_odbc.py"),
                        original.Id.ToString(),Path.Combine(root,"build/ds-native-ab/.frida-runtime"),Path.Combine(Output,"odbc-calls.jsonl"),ready);
                    var watch=Stopwatch.StartNew();
                    while(!File.Exists(ready))
                    {
                        if(tracer.HasExited || watch.Elapsed>TimeSpan.FromSeconds(12)) throw new InvalidOperationException("ODBC tracer failed to attach.");
                        await Task.Delay(100);
                    }
                    Console.WriteLine("ODBC HANDLE TRACE READY");
                }
                using(var master=Open("master"))
                {
                    int privateSessions=Convert.ToInt32(await Scalar(master,$"SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE host_process_id={original.Id} AND login_name={Sql(NativeUser)}"));
                    Console.WriteLine("NATIVE PRIVATE LOGIN sessions="+privateSessions);
                }
                phase = "start rewrite DataServer";
                string rewriteIni = Path.Combine(Output, "rewrite.ini");
                string template = await File.ReadAllTextAsync(Path.Combine(root, "S21-DataServer/src/DataServer.ini.template"));
                template = SetIni(template, "DataServerPort", rewritePort.ToString());
                template = SetIni(template, "DbDatabase", RewriteDatabase);
                template = SetIni(template, "DataServerODBC", RewriteDatabase);
                template = SetIni(template, "DbUser", Options.DbUser);
                template = SetIni(template, "DbPassword", Options.DbPassword);
                template = SetIni(template, "DbServer", Options.DbServer);
                template = SetIni(template, "UseControlIP", "0");
                await File.WriteAllTextAsync(rewriteIni, template);
                string rewriteDll = typeof(DS.DataServerOptions).Assembly.Location;
                Process rewrite = Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet/dotnet.exe"),
                    Path.GetDirectoryName(rewriteDll)!, rewriteDll, "--config", rewriteIni);
                await WaitPort(rewritePort, rewrite);
                Console.WriteLine($"REWRITE READY pid={rewrite.Id} port={rewritePort}");
                phase = "compare production network frames";
                await RunCases(selected, originalPort, rewritePort, PrepareCase, CaptureCaseState, CancellationToken.None, readTimeout, verifyBinding: VerifyNativeSqlBinding);
                result = Results.Any(value => JsonSerializer.Serialize(value).Contains("\"passed\":false", StringComparison.Ordinal)) ? 1 : 0;
            }
        }
        catch (Exception error)
        {
            // Never emit provider messages or process command lines with credentials.
            string code = error is OdbcException odbc ? string.Join(",", odbc.Errors.Cast<OdbcError>().Select(e => e.SQLState + "/" + e.NativeError)) : "n/a";
            Console.Error.WriteLine($"NATIVE AB FAILED phase={phase}; type={error.GetType().Name}; SQLSTATE/native={code}");
            Results.Add(new { passed = false, phase, errorType = error.GetType().Name, providerCodes = code });
        }
        finally
        {
            async Task Cleanup(string operation, Func<Task> action)
            {
                try { await action(); }
                catch (Exception error)
                {
                    result = 1;
                    Results.Add(new { passed = false, phase = "cleanup", operation, errorType = error.GetType().Name });
                    Console.Error.WriteLine($"CLEANUP FAILED {operation}: {error.GetType().Name}");
                }
            }
            foreach (Process process in Owned.AsEnumerable().Reverse())
                await Cleanup("owned process", async () =>
                {
                    try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
                    finally { process.Dispose(); }
                });
            if (TraceCreated)
                await Cleanup("SQL trace", async () =>
                {
                    using var master = Open("master");
                    object? xml = await Scalar(master, $"SELECT CONVERT(nvarchar(max),t.target_data) FROM sys.dm_xe_session_targets t JOIN sys.dm_xe_sessions s ON s.address=t.event_session_address WHERE s.name={Sql(DsnName)} AND t.target_name='ring_buffer'");
                    await File.WriteAllTextAsync(Path.Combine(Output, "sql-events.xml"), Convert.ToString(xml) ?? "");
                    await Execute(master, $"ALTER EVENT SESSION [{DsnName}] ON SERVER STATE=STOP; DROP EVENT SESSION [{DsnName}] ON SERVER");
                    Console.WriteLine("CLEANUP VERIFIED scratch SQL trace=" + DsnName);
                });
            foreach (string cleanupDatabase in createdDatabases)
                await Cleanup("database " + cleanupDatabase, async () =>
                {
                    if (!Regex.IsMatch(cleanupDatabase, "^MuDsAB_[0-9a-f]{16}$")) throw new InvalidOperationException("Scratch database name guard failed.");
                    using var master = Open("master");
                    if (await Scalar(master, $"SELECT DB_ID({Sql(cleanupDatabase)})") is not null and not DBNull)
                        await Execute(master, $"ALTER DATABASE [{cleanupDatabase}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{cleanupDatabase}]");
                    if (await Scalar(master, $"SELECT DB_ID({Sql(cleanupDatabase)})") is not null and not DBNull)
                        throw new InvalidOperationException("Scratch database cleanup verification failed.");
                    Console.WriteLine("CLEANUP VERIFIED database=" + cleanupDatabase);
                });
            if (LoginCreated)
                await Cleanup("SQL login", async () =>
                {
                    using var master = Open("master");
                    await Execute(master, $"DROP LOGIN [{NativeUser}]");
                    Console.WriteLine("CLEANUP VERIFIED scratch SQL login");
                });
            if (DsnCreated)
                await Cleanup("ODBC DSN", () =>
                {
                    using RegistryKey? sources = Registry.CurrentUser.OpenSubKey(@"Software\ODBC\ODBC.INI\ODBC Data Sources", writable: true);
                    sources?.DeleteValue(DsnName, throwOnMissingValue: false);
                    Registry.CurrentUser.DeleteSubKeyTree(@"Software\ODBC\ODBC.INI\" + DsnName, throwOnMissingSubKey: false);
                    Console.WriteLine("CLEANUP VERIFIED scratch ODBC DSN=" + DsnName);
                    return Task.CompletedTask;
                });
            await File.WriteAllTextAsync(Path.Combine(Output, "results.json"), JsonSerializer.Serialize(new { passed = result == 0 && Results.Count > 0, results = Results }, JsonOptions));
            Console.WriteLine("EVIDENCE " + Output);
        }
        return result;
    }

    private static async Task<int> SelfTest()
    {
        static void Check(bool ok, string message)
        { if (!ok) throw new InvalidOperationException(message); }
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var peer = await Peer.Connect(((IPEndPoint)listener.LocalEndpoint).Port, CancellationToken.None);
            using var server = await listener.AcceptTcpClientAsync();
            listener.Stop();
            using var other = new Peer(new TcpClient());
            // Fresh stream receives a malformed DEVS header.
            await server.GetStream().WriteAsync(new byte[] { 0, 10, 0, 0, 0 });
            Check(await TryRead(peer, CancellationToken.None) is null
                && peer.ReadError == nameof(InvalidDataException) && peer.Desynced,
                "Malformed frame must record InvalidDataException and desync.");
            RecordSkip("malformed", peer, other);
            Check(JsonSerializer.SerializeToElement(Results[^1]).GetProperty("reason").GetString() == nameof(InvalidDataException),
                "Malformed frame skip must retain its actual cause.");

            // A direct new Read clears stale diagnostic state; no bytes arrive, so use the real 6s frame timeout.
            peer.Desynced = false;
            Check(await TryRead(peer, CancellationToken.None) is null && peer.ReadError is null && peer.Desynced,
                "Local timeout must clear the previous frame error and mark desync.");
            other.ReadError = nameof(IOException); // healthy peer's stale error must not contaminate skip.
            RecordSkip("timeout", peer, other);
            Check(JsonSerializer.SerializeToElement(Results[^1]).GetProperty("reason").GetString() == "earlier read timeout",
                "Skip must attribute cause only to a desynced peer.");

            using var cancelListener = new TcpListener(IPAddress.Loopback, 0);
            cancelListener.Start();
            using var cancelPeer = await Peer.Connect(((IPEndPoint)cancelListener.LocalEndpoint).Port, CancellationToken.None);
            using var cancelServer = await cancelListener.AcceptTcpClientAsync();
            cancelListener.Stop();
            cancelPeer.ReadError = nameof(IOException);
            using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            bool cancelled = false;
            try { await TryRead(cancelPeer, deadline.Token); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { cancelled = true; }
            Check(cancelled && !cancelPeer.Desynced && cancelPeer.ReadError is null,
                "Global cancellation must propagate without recording peer failure.");

            using var validListener = new TcpListener(IPAddress.Loopback, 0);
            validListener.Start();
            using var validPeer = await Peer.Connect(((IPEndPoint)validListener.LocalEndpoint).Port, CancellationToken.None);
            using var validServer = await validListener.AcceptTcpClientAsync();
            validListener.Stop();
            await validServer.GetStream().WriteAsync(Frame(0x77, 8, 192));
            validPeer.ReadError = nameof(IOException);
            byte[]? valid = await TryRead(validPeer, CancellationToken.None);
            Check(valid is { Length: 192 } && validPeer.ReadError is null && !validPeer.Desynced,
                "Successful Read must clear stale error state.");
            await VerifyCaseIsolation();
            await VerifyZeroReplyShape();
            Console.WriteLine("NATIVEAB SELF-TEST PASSED (loopback TCP; malformed header, local timeout, skip cause, per-read reset, global cancellation; case-shape invariants; zero-reply + database-state form. No SQL/DSN)");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("NATIVEAB SELF-TEST FAILED: " + error); return 1; }
        finally { Results.Clear(); }
    }

    /// <summary>
    /// 单侧读失败返回 null 并把该 peer 标为失步；只有全局 90s deadline 才继续向上抛。
    /// 除读超时外也收 <see cref="InvalidDataException"/>（帧头不是 0x38 / 长度非法）与 IO 异常 ——
    /// 它们和超时是同一个失效模式：一帧出错就把整轮证据带走。
    /// </summary>
    private static async Task<byte[]?> TryRead(Peer peer, CancellationToken ct)
    {
        try { return await peer.Read(ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { peer.Desynced = true; return null; }
        catch (Exception error) when (error is InvalidDataException or IOException or ObjectDisposedException)
        { peer.Desynced = true; peer.ReadError = error.GetType().Name; return null; }
    }

    private static void RecordSkip(string name, Peer original, Peer rewrite)
    {
        // 失步原因按实际异常取名：非超时失步（InvalidDataException/IOException）不再冒充 read timeout。
        string? originalReason = original.Desynced ? original.ReadError ?? "earlier read timeout" : null;
        string? rewriteReason = rewrite.Desynced ? rewrite.ReadError ?? "earlier read timeout" : null;
        string reason = originalReason ?? rewriteReason ?? "peer unavailable";
        Results.Add(new { name, passed = false, skipped = true,
            reason, originalReason, rewriteReason,
            originalDesynced = original.Desynced, rewriteDesynced = rewrite.Desynced });
        Console.WriteLine($"SKIP {name} ({reason})");
    }

    private sealed class Peer(TcpClient client) : IDisposable
    {
        /// <summary>读过一次超时即置位：此后这条流上的帧边界不可信，只能整帧跳过。</summary>
        public bool Desynced { get; set; }
        /// <summary>非超时类读失败的异常类型名；纯读超时时为 null。</summary>
        public string? ReadError { get; set; }
        public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(6);
        public static async Task<Peer> Connect(int port,CancellationToken ct)
        {
            var client = new TcpClient { NoDelay = true };
            try { await client.ConnectAsync(IPAddress.Loopback, port, ct); return new Peer(client); }
            catch { client.Dispose(); throw; }
        }
        public async Task Register(ushort code,CancellationToken ct, string? evidence = null)
        {
            byte[] frame=Frame(0,0,68); Text(frame,14,"NativeAB"+code);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(12),55901);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(64),code);
            await Send(frame,ct);
            var frames=new List<byte[]>();
            for(int i=0;i<4;i++)
            {
                byte[] received = await Read(ct); frames.Add(received);
                if (evidence is not null) await File.WriteAllBytesAsync(Path.Combine(evidence, $"register-{code}-{i}.bin"), received, ct);
            }
            if(frames[0].Length!=16 || frames[0][8]!=0) throw new InvalidOperationException("Registration ACK not received.");
            Console.WriteLine($"REGISTER code={code} frames={string.Join(',',frames.Select(f=>$"{f[8]:X2}/{f[6]:X2}:{f.Length}"))}");
        }
        public async Task Send(byte[] frame,CancellationToken ct) => await client.GetStream().WriteAsync(frame,ct);
        public async Task<byte[]> Read(CancellationToken ct)
        {
            // 每帧重置：上一帧的异常名不得冒充本帧的纯读超时（TryRead 超时支不写 ReadError）。
            ReadError = null;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(ReadTimeout);
            byte[] header=new byte[5]; await client.GetStream().ReadExactlyAsync(header,timeout.Token);
            if(header[0]!=0x38) throw new InvalidDataException("Expected native DEVS header.");
            int length=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            if(length<10 || length>0x80000) throw new InvalidDataException("Invalid native frame length.");
            byte[] frame=new byte[length]; header.CopyTo(frame,0); await client.GetStream().ReadExactlyAsync(frame.AsMemory(5),timeout.Token); return frame;
        }
        public void Dispose()=>client.Dispose();
    }

    private static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CreateScratchDsn()
    {
        using RegistryKey? existing = Registry.CurrentUser.OpenSubKey(@"Software\ODBC\ODBC.INI\" + DsnName);
        if(existing is not null) throw new InvalidOperationException("Scratch ODBC DSN unexpectedly exists.");
        const string driverName="ODBC Driver 17 for SQL Server";
        using RegistryKey? installed = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI\"+driverName);
        string driver=installed?.GetValue("Driver") as string ?? throw new InvalidOperationException("Native SQL Server ODBC driver is not installed.");
        using RegistryKey dsn=Registry.CurrentUser.CreateSubKey(@"Software\ODBC\ODBC.INI\"+DsnName);
        DsnCreated=true;
        dsn.SetValue("Driver",driver);dsn.SetValue("Server",Options.DbServer);dsn.SetValue("Database",Database);
        dsn.SetValue("LastUser",NativeUser);dsn.SetValue("Trusted_Connection","No");dsn.SetValue("Language","us_english");
        using RegistryKey sources=Registry.CurrentUser.CreateSubKey(@"Software\ODBC\ODBC.INI\ODBC Data Sources");
        sources.SetValue(DsnName,driverName);
    }
    private static byte[] Frame(byte head,byte sub,int length)
    { byte[] f=new byte[length];f[0]=0x38;BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(1),length);f[5]=0xF9;f[6]=sub;f[8]=head;return f; }
    private static void Text(byte[] frame,int offset,string text)=>Encoding.ASCII.GetBytes(text).CopyTo(frame,offset);
    /// <summary>写一个 **NUL 结尾**的定长名字段（原版三段 `%s` 都靠 NUL 截断，少写 NUL 就会把后一个字段的图案吃进来）。</summary>
    private static void NameAt(byte[] frame,int offset,string text)
    { Text(frame,offset,text); frame[offset+text.Length]=0; }
    private static OdbcConnection Open(string database)
    { var options=Options with{Database=database,DbUseDsn=false,CaptureOnly=false};return (OdbcConnection)new DS.Repositories.SqlConnectionFactory(options).Create(); }
    private static async Task Execute(OdbcConnection db,string sql,CancellationToken ct = default)
    { using var c=db.CreateCommand();c.CommandTimeout=60;c.CommandText=sql;await c.ExecuteNonQueryAsync(ct); }
    private static async Task<object?> Scalar(OdbcConnection db,string sql,CancellationToken ct = default)
    { using var c=db.CreateCommand();c.CommandTimeout=30;c.CommandText=sql;return await c.ExecuteScalarAsync(ct); }
    private static string Sql(string text)=>"N'"+text.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string SetIni(string input,string key,string value)
    { string pattern=@"(?m)^\s*"+Regex.Escape(key)+@"\s*=.*$"; return Regex.IsMatch(input,pattern)?Regex.Replace(input,pattern,_=>key+"="+value):input.TrimEnd()+"\n"+key+"="+value+"\n"; }
    private static int FreePort(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
    private static bool IsListening(int port)
    { try { using var c=new TcpClient();return c.ConnectAsync(IPAddress.Loopback,port).Wait(250)&&c.Connected; }catch(AggregateException){return false;} }
    private static async Task WaitPort(int port,Process process)
    { var watch=Stopwatch.StartNew();while(watch.Elapsed<StartupTimeout){if(process.HasExited)throw new InvalidOperationException("Owned process exited before listening.");if(IsListening(port))return;await Task.Delay(200);}throw new TimeoutException("Owned process did not start listening."); }
    private static Process Start(string file,string workingDirectory,params string[] args)
    {
        var info=new ProcessStartInfo(file){WorkingDirectory=workingDirectory,WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false,CreateNoWindow=true};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        Process p=Process.Start(info)??throw new InvalidOperationException("Process start returned no process.");Owned.Add(p);return p;
    }
    private static void CopyDirectory(string source,string target)
    { Directory.CreateDirectory(target);foreach(string f in Directory.EnumerateFiles(source))File.Copy(f,Path.Combine(target,Path.GetFileName(f)));foreach(string d in Directory.EnumerateDirectories(source))CopyDirectory(d,Path.Combine(target,Path.GetFileName(d))); }
}

using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuServer.ConnectServer;

/// <summary>
/// End-to-end integration test. Spawns the published rewrite as a real
/// subprocess (so the TCP loopback path matches production), injects GS/JS
/// UDP heartbeats (the native server-online mechanism), connects a raw
/// Socket client, and exercises the native-whitelisted handshake
/// (F4 06 server list -> F4 03 connection info -> silent gates ->
/// whitelist disconnect) against the actual listener.
/// </summary>
internal static class IntegrationSelfTest
{
    public static async Task RunAsync()
    {
        // Locate the built rewrite assembly (next to this test assembly).
        string assemblyDir = AppContext.BaseDirectory;
        string dllPath = Path.Combine(assemblyDir, "ConnectServer.Rewrite.dll");
        if (!File.Exists(dllPath))
        {
            Console.WriteLine($"  [FAIL] rewrite assembly not found at {dllPath}.");
            Environment.Exit(1);
            return;
        }

        // In-process gate matrix first: F4 06/F4 03 gate semantics (HIDE /
        // heartbeat-offline entries, the 0x400/0x401 JoinServer-load boundary
        // with its busy log line), the two INDEPENDENT 10 s heartbeat timers
        // (12.2) and the DisconnectLog=1 audit line are cheapest to prove
        // against a live host object without a subprocess round-trip.
        if (!await RunHostGateMatrixAsync().ConfigureAwait(false))
        {
            Console.WriteLine("INTEGRATION-TEST FAILED");
            Environment.Exit(1);
            return;
        }

        using var joinPeer = new TestJoinPeer();
        int port = GetFreePort();
        int udpPort = GetFreeUdpPort();

        // Stage a temp ServerList with one visible server for deterministic checks.
        string tempDir = Path.Combine(Path.GetTempPath(), "cs_inttest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string serverListPath = Path.Combine(tempDir, "ServerList.dat");
        string configPath = Path.Combine(tempDir, "ConnectServer.ini");
        File.WriteAllText(serverListPath,
            "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
            "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "end\n");
        File.WriteAllText(configPath,
            "[ConnectServerInfo]\n" +
            $"ConnectServerPortTCP = {port}\n" +
            $"ConnectServerPortUDP = {udpPort}\n" +
            $"JoinServerPort = {joinPeer.Port}\n" +
            $"ServerListPath = {serverListPath}\n" +
            // The auto-ban ladder is unit-tested; keep the end-to-end run
            // deterministic (the ladder bans the loopback after 5 connects).
            "AntiDdosAutoBan = 0\n" +
            // Arms the 0x05 version gate (sub_140004B90): the handshake below
            // positively controls C1 06 05 -> C1 04 02 01, then proves the
            // raw[1] != 6 silent gate with a C2 short frame.
            "Version = 1.02.03\n");

        bool ok;
        bool deploymentStateUnchanged = true;
        Process? process = null;
        Dictionary<string, string> deploymentStateBefore = CaptureDeploymentState(assemblyDir);
        try
        {
            bool badLogRootExitCodeOk = await CheckInvalidLogRootExitCodeAsync(
                dllPath, configPath, tempDir).ConfigureAwait(false);
            if (badLogRootExitCodeOk)
                Console.WriteLine("  [PASS] unusable --log-root returns exit 1 through START-01");

            string dotnetExe = "dotnet";
            var startInfo = new ProcessStartInfo
            {
                FileName = dotnetExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = assemblyDir,
            };
            startInfo.ArgumentList.Add(dllPath);
            startInfo.ArgumentList.Add("--port");
            startInfo.ArgumentList.Add(port.ToString());
            startInfo.ArgumentList.Add("--udp-port");
            startInfo.ArgumentList.Add(udpPort.ToString());
            startInfo.ArgumentList.Add("--config");
            startInfo.ArgumentList.Add(configPath);
            startInfo.ArgumentList.Add("--log-root");
            startInfo.ArgumentList.Add(tempDir);

            // The child owns this run-specific root, so its LOG, PACKET_LOG,
            // status.json and stop.request cannot touch the deployment tree.
            string logPath = Path.Combine(tempDir, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
            int logStartLineCount = File.Exists(logPath) ? ReadAllLinesShared(logPath).Length : 0;
            process = Process.Start(startInfo);
            if (process is null)
            {
                throw new InvalidOperationException("could not start rewrite subprocess");
            }

            // Drain stdout/stderr continuously (BENCH-02 / LOGCON-01): the
            // server echoes every Info line, and a full 4 KB pipe would block its
            // log lock - the subprocess would then look "hung" for reasons that
            // have nothing to do with the protocol.
            var childStdout = new StringBuilder();
            var childStderr = new StringBuilder();
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (childStdout)
                    {
                        childStdout.AppendLine(e.Data);
                    }
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (childStderr)
                    {
                        childStderr.AppendLine(e.Data);
                    }
                }
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            string? lastError = null;

            // N-01: the handshake's heartbeat injections must land on a bound
            // UDP ingress. The wait reads runtime/status.json under the
            // isolated --log-root, so it also proves that directory stays
            // child-owned; a bind that keeps failing (exclusion range, port
            // stolen between probe and bind) fails HERE with its own message
            // instead of as a phantom heartbeat-assertion failure below.
            if (!await WaitForUdpListeningAsync(tempDir, 15_000).ConfigureAwait(false))
            {
                Console.WriteLine("  [FAIL] subprocess never reported udpListening in its isolated runtime/status.json " +
                                  $"(UDP port {udpPort} lost the handoff race, sits in an exclusion range, or the bind keeps failing).");
                Console.WriteLine($"         subprocess has exited: {process.HasExited}" +
                                  (process.HasExited ? $" (code {process.ExitCode})" : string.Empty));
                throw new InvalidOperationException("subprocess UDP heartbeat ingress never came up");
            }

            // Wait for the listener, connect, and run the full handshake on a
            // single connection (a second separate connect to the in-process
            // listener is unreliable on loopback, so we never reconnect).
            bool handshakeOk = false;
            for (int attempt = 0; attempt < 100 && !process.HasExited; attempt++)
            {
                try
                {
                    using var client = new TcpClient();
                    client.Connect(IPAddress.Loopback, port);
                    handshakeOk = RunHandshake(client.Client, udpPort, port, serverListPath);
                    if (handshakeOk)
                    {
                        break;
                    }
                }
                catch (Exception exception)
                {
                    lastError = exception.GetType().Name + ": " + exception.Message;
                    await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (!handshakeOk)
            {
                Console.WriteLine("  [FAIL] could not complete handshake with rewrite subprocess.");
                if (lastError is not null)
                {
                    Console.WriteLine($"         last attempt error: {lastError}");
                }

                if (process.HasExited)
                {
                    Console.WriteLine($"         subprocess exited early (code {process.ExitCode}).");
                }

                Console.WriteLine("         --- subprocess stdout ---");
                lock (childStdout)
                {
                    string text = childStdout.ToString().TrimEnd();
                    Console.WriteLine(text.Length > 0 ? text : "(none)");
                }

                Console.WriteLine("         --- subprocess stderr ---");
                lock (childStderr)
                {
                    string text = childStderr.ToString().TrimEnd();
                    Console.WriteLine(text.Length > 0 ? text : "(none)");
                }

                throw new InvalidOperationException("could not complete handshake with rewrite subprocess");
            }

            ok = badLogRootExitCodeOk && ValidateSubprocessLog(logPath, logStartLineCount);

            // The udpListening wait above already read runtime/status.json
            // under the isolated --log-root, so the "status file stays out of
            // the assembly directory" property is proven there.

            // BENCH-02: the old harness ended with process.Kill(), so a graceful
            // stop that exits 1 (SHUT-01) was invisible. Ask for a real stop and
            // require exit code 0.
            ok &= StopGracefully(process, tempDir);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"  [FAIL] integration threw: {exception.Message}");
            ok = false;
        }
        finally
        {
            if (process is not null && !process.HasExited)
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(2000);
                }
                catch (Exception)
                {
                }
            }

            deploymentStateUnchanged = DeploymentStateMatches(assemblyDir, deploymentStateBefore);
            if (!deploymentStateUnchanged)
            {
                Console.WriteLine("  [FAIL] integration subprocess changed LOG, PACKET_LOG or runtime files under its assembly directory.");
            }

            try
            {
                Directory.Delete(tempDir, true);
            }
            catch (Exception)
            {
            }
        }

        ok &= deploymentStateUnchanged;
        if (deploymentStateUnchanged)
            Console.WriteLine("  [PASS] subprocess LOG/PACKET_LOG/runtime stay isolated; assembly-directory fingerprints unchanged");

        Console.WriteLine(ok ? "INTEGRATION-TEST PASSED" : "INTEGRATION-TEST FAILED");
        if (!ok)
        {
            Environment.Exit(1);
        }
    }

    private static async Task<bool> CheckInvalidLogRootExitCodeAsync(
        string dllPath,
        string configPath,
        string tempDir)
    {
        string blockedRoot = Path.Combine(tempDir, "log-root-is-a-file");
        File.WriteAllText(blockedRoot, "not a directory");
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add(dllPath);
        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(configPath);
        startInfo.ArgumentList.Add("--log-root");
        startInfo.ArgumentList.Add(blockedRoot);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("could not start invalid-log-root subprocess");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10000))
        {
            process.Kill();
            await process.WaitForExitAsync().ConfigureAwait(false);
            Console.WriteLine("  [FAIL] invalid --log-root: process did not exit within 10 s.");
            return false;
        }

        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        if (process.ExitCode == 1)
        {
            return true;
        }

        Console.WriteLine($"  [FAIL] invalid --log-root: exit code {process.ExitCode} (want 1).");
        return false;
    }

    private static Dictionary<string, string> CaptureDeploymentState(string assemblyDir)
    {
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string date = DateTime.Now.ToString("yyyy-MM-dd");
        foreach (string name in new[] { "LOG", "PACKET_LOG", "runtime" })
        {
            string directory = Path.Combine(assemblyDir, name);
            state["dir:" + name] = Directory.Exists(directory) ? "present" : "missing";
            if (!Directory.Exists(directory))
            {
                continue;
            }

            IEnumerable<string> files = name == "runtime"
                ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                : new[] { Path.Combine(directory, date + ".txt") }.Where(File.Exists);
            foreach (string file in files)
            {
                string relative = Path.GetRelativePath(assemblyDir, file);
                var info = new FileInfo(file);
                string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
                state["file:" + relative] = $"{info.Length}:{info.LastWriteTimeUtc.Ticks}:{hash}";
            }
        }

        return state;
    }

    private static bool DeploymentStateMatches(string assemblyDir, Dictionary<string, string> before)
    {
        Dictionary<string, string> after = CaptureDeploymentState(assemblyDir);
        return before.Count == after.Count && before.All(pair =>
            after.TryGetValue(pair.Key, out string? value) && value == pair.Value);
    }

    /// <summary>
    /// BENCH-02 (审计 32 号 §6.3/§6.4): the old harness ended with
    /// <c>process.Kill()</c>, so a graceful stop that blew up (SHUT-01) or exited
    /// with 1 was invisible. Write <c>runtime/stop.request</c> the way the local
    /// control panel does and require exit code 0.
    /// </summary>
    private static bool StopGracefully(Process process, string baseDirectory)
    {
        string runtimeDir = Path.Combine(baseDirectory, "runtime");
        Directory.CreateDirectory(runtimeDir);
        string stopPath = Path.Combine(runtimeDir, "stop.request");
        try
        {
            File.WriteAllText(stopPath, string.Empty);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"  [FAIL] graceful stop: could not write stop.request ({exception.Message}).");
            return false;
        }

        if (!process.WaitForExit(15000))
        {
            Console.WriteLine("  [FAIL] graceful stop: process still running after 15 s.");
            return false;
        }

        try
        {
            File.Delete(stopPath);
        }
        catch (Exception)
        {
        }

        bool pass = process.ExitCode == 0;
        if (!pass)
        {
            Console.WriteLine($"  [FAIL] graceful stop: exit code {process.ExitCode} (want 0).");
        }

        return pass;
    }

    /// <summary>TCP-face port probe (client/listener sockets only - never
    /// feed the result to a UDP bind, see <see cref="GetFreeUdpPort"/>).</summary>
    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>N-01: UDP ports are probed with an actual UDP bind so the
    /// handed-out port cannot sit in a Windows UDP exclusion range (a TCP
    /// probe can and did), and the readiness wait below covers the handoff
    /// race between this probe close and the server's bind.</summary>
    private static int GetFreeUdpPort()
    {
        var probe = new UdpClient(0);
        int port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        probe.Close();
        return port;
    }

    /// <summary>N-01: heartbeat assertions must not fire before the UDP
    /// ingress exists. Waits for the subprocess to report udpListening in its
    /// runtime/status.json (bind failures retry every 5 s, so the wait also
    /// absorbs a lost handoff race instead of failing the heartbeat asserts).</summary>
    private static async Task<bool> WaitForUdpListeningAsync(string tempDir, int timeoutMilliseconds)
    {
        string statusPath = Path.Combine(tempDir, "runtime", "status.json");
        for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 200)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(
                    await File.ReadAllTextAsync(statusPath).ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("udpListening", out JsonElement value) && value.GetBoolean())
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException or JsonException)
            {
                // status.json not written yet or mid-rewrite; keep waiting.
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// In-process gate matrix against a live <see cref="ConnectServerHost"/>:
    /// F4 06/F4 03 gate semantics (HIDE entry excluded even while
    /// heartbeat-online; heartbeat-offline entries never listed; the
    /// 0x400/0x401 JoinServer-load boundary with its busy log line), the two
    /// INDEPENDENT 10 s heartbeat timers (12.2 "两个独立计时器") and the
    /// DisconnectLog=1 audit line (12.8).
    /// </summary>
    private static async Task<bool> RunHostGateMatrixAsync()
    {
        using var joinPeer = new TestJoinPeer();
        string tempDir = Path.Combine(Path.GetTempPath(), "cs_hostmatrix_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string serverListPath = Path.Combine(tempDir, "ServerList.dat");
        File.WriteAllText(serverListPath,
            "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
            "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "21\t0\t\"第二组\"\t\"192.168.0.101\"\t55902\t\"SHOW\"\n" +
            "22\t0\t\"离线组\"\t\"192.168.0.102\"\t55903\t\"SHOW\"\n" +
            "end\n");

        var options = new ConnectServerOptions
        {
            JoinServerPort = joinPeer.Port,
            ConnectServerPortTcp = GetFreePort(),
            ConnectServerPortUdp = GetFreeUdpPort(),
            ServerListPath = serverListPath,
            AntiDdosAutoBan = false,
            DisconnectLog = true,
        };

        bool ok = true;
        using ServerLog log = new(tempDir);
        using ConnectServerHost host = new(options, log);
        using CancellationTokenSource hostCts = new();
        Task hostTask = host.RunAsync(hostCts.Token);
        try
        {
            using TcpClient client = await ConnectWhenReadyAsync(options.ConnectServerPortTcp).ConfigureAwait(false);
            if (!ExpectHello(client.Client, "host matrix accept"))
            {
                return false;
            }

            // N-01: same handoff-race guard as the subprocess path - a UDP
            // bind that lost its port must fail this wait, not the heartbeat
            // assertions below.
            await WaitForAsync(() => host.UdpListening, 15_000, "UDP heartbeat listener").ConfigureAwait(false);

            // Heartbeat every entry, INCLUDING the HIDE one, plus the JoinServer.
            InjectGameServerHeartbeat(options.ConnectServerPortUdp, 19, 1);
            InjectGameServerHeartbeat(options.ConnectServerPortUdp, 20, 70);
            InjectGameServerHeartbeat(options.ConnectServerPortUdp, 21, 50);
            InjectGameServerHeartbeat(options.ConnectServerPortUdp, 22, 9);
            InjectJoinServerHeartbeat(options.ConnectServerPortUdp, 100);
            await Task.Delay(400).ConfigureAwait(false);

            List<int> codes = host.VisibleServers.Select(s => s.ServerCode).ToList();
            ok &= Check("host matrix: HIDE+online entry excluded, SHOW+online entries listed (gate ④)",
                host.IsServerOnline(19) && codes.SequenceEqual([20, 21, 22]));

            InjectJoinServerHeartbeat(options.ConnectServerPortUdp, 0x400);
            await Task.Delay(400).ConfigureAwait(false);
            ok &= Check("host matrix: JS load 0x400 still lists (busy boundary inclusive)",
                host.VisibleServers.Count == 3);

            InjectJoinServerHeartbeat(options.ConnectServerPortUdp, 0x401);
            await Task.Delay(400).ConfigureAwait(false);
            client.Client.Send([0xC1, 0x06, 0xF4, 0x03, 0x14, 0x00]);
            bool f403Silent = ExpectSilence(client.Client, "busy F4 03 (host matrix)");
            bool busyLogged = ReadLogLines(tempDir).Any(l => l.Contains("joinserver is busy [1025/1024]"));
            ok &= Check("host matrix: JS load 0x401 -> empty list + F4 03 silent + busy [1025/1024] logged",
                host.VisibleServers.Count == 0 && f403Silent && busyLogged);

            InjectJoinServerHeartbeat(options.ConnectServerPortUdp, 0x10);
            await Task.Delay(400).ConfigureAwait(false);
            ok &= Check("host matrix: JS load restored -> gate reopens", host.VisibleServers.Count == 3);

            // Two independent 10 s timers. The refresher below keeps 20/21
            // alive while 22's heartbeat is stopped: only 22's entry drops and
            // the JS gate stays open.
            using CancellationTokenSource refresherCts = new();
            Task refresher = RefreshHeartbeatsAsync(options.ConnectServerPortUdp, refresherCts.Token);
            try
            {
                await WaitForAsync(() => !host.IsServerOnline(22), 20_000, "GS 22 heartbeat timeout")
                    .ConfigureAwait(false);
                ok &= Check("host matrix: GS heartbeat timeout drops only its entry, JS gate still passes",
                    !host.IsServerOnline(22) && host.IsServerOnline(20) && host.IsServerOnline(21) &&
                    host.VisibleServers.Select(s => s.ServerCode).SequenceEqual([20, 21]));

                // Now stop the JS heartbeat as well: the whole list empties even
                // though fresh GS heartbeats keep the GameServer state online.
                await WaitForAsync(() => !host.IsJoinServerOnline(), 20_000, "JS heartbeat timeout")
                    .ConfigureAwait(false);
                ok &= Check("host matrix: JS heartbeat timeout empties the list, GS heartbeat state survives",
                    host.VisibleServers.Count == 0 && host.IsServerOnline(20) && host.IsServerOnline(21));
            }
            finally
            {
                refresherCts.Cancel();
                try
                {
                    await refresher.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            // DisconnectLog=1 (options above): the whitelist reject writes the
            // native audit line with caller + line (12.8).
            client.Client.Send([0xC1, 0x04, 0x02, 0x00]);
            bool disconnected = ExpectDisconnect(client.Client, "0x02 whitelist reject (host matrix)");
            bool auditLogged = ReadLogLines(tempDir)
                .Any(l => l.Contains("[SocketManager][Disconnect] (CSocketManager::DataRecv,353)"));
            ok &= Check("host matrix: DisconnectLog=1 -> [SocketManager][Disconnect] (caller,line) audit line",
                disconnected && auditLogged);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"  [FAIL] host matrix threw: {exception.GetType().Name}: {exception.Message}");
            ok = false;
        }
        finally
        {
            hostCts.Cancel();
            try
            {
                await hostTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        try
        {
            Directory.Delete(tempDir, true);
        }
        catch (Exception)
        {
        }

        return ok;
    }

    private static bool Check(string name, bool pass)
    {
        Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name}");
        return pass;
    }

    private static async Task<TcpClient> ConnectWhenReadyAsync(int port)
    {
        for (int attempt = 0; ; attempt++)
        {
            var client = new TcpClient();
            try
            {
                client.Connect(IPAddress.Loopback, port);
                return client;
            }
            catch (SocketException) when (attempt < 50)
            {
                client.Dispose();
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMilliseconds, string what)
    {
        for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 200)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        throw new TimeoutException($"{what} not observed within {timeoutMilliseconds} ms.");
    }

    /// <summary>Keeps the GS 20/21 heartbeats alive during the 10 s timeout
    /// waits so the timer-independence assertions isolate exactly one timer.</summary>
    private static async Task RefreshHeartbeatsAsync(int udpPort, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                InjectGameServerHeartbeat(udpPort, 20, 70);
                InjectGameServerHeartbeat(udpPort, 21, 5);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string[] ReadLogLines(string baseDirectory)
    {
        string logPath = Path.Combine(baseDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
        return File.Exists(logPath) ? ReadAllLinesShared(logPath) : [];
    }

    /// <summary>Reads a log file that ServerLog still holds a write handle on
    /// (writer opened with FileShare.ReadWrite, so the reader must share too).
    /// ServerLog writes GBK/CP936 since the native-ANSI alignment round, so the
    /// reader must decode as GBK; the asserted substrings are pure ASCII and
    /// would survive a UTF-8 read as mojibake-free lines anyway.</summary>
    private static string[] ReadAllLinesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.GetEncoding(936));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines.ToArray();
    }

    /// <summary>
    /// Log-face assertions over the lines the subprocess appended this run
    /// (12.7 line format, 12.8 byte-exact message texts, 12.2 busy line and
    /// the DisconnectLog=0 silence - the ini leaves the key unset).
    /// </summary>
    private static bool ValidateSubprocessLog(string logPath, int startLineCount)
    {
        if (!File.Exists(logPath))
        {
            Console.WriteLine("  [FAIL] subprocess LOG file not found: " + logPath);
            return false;
        }

        string[] lines = ReadAllLinesShared(logPath);
        if (startLineCount > lines.Length)
        {
            startLineCount = 0;   // file rotated away between the two reads
        }

        string[] fresh = lines.Skip(startLineCount).ToArray();
        if (fresh.Length == 0)
        {
            Console.WriteLine("  [FAIL] subprocess wrote no LOG lines.");
            return false;
        }

        bool pass = true;
        foreach (string line in fresh)
        {
            // 12.7: "HH:MM:SS <text>" - 8-char stamp, no milliseconds, no level
            // tag anywhere in the file; warnings only carry "(warn)" on console.
            if (!Regex.IsMatch(line, @"^\d{2}:\d{2}:\d{2} \S.*$") ||
                line.Contains("[INFO]") || line.Contains("[WARN]") || line.Contains("[PACKET]"))
            {
                pass = false;
                Console.WriteLine($"  [FAIL] LOG line format (want \"HH:MM:SS <text>\"): {line}");
                break;
            }
        }

        void Require(bool condition, string what)
        {
            if (!condition)
            {
                pass = false;
                Console.WriteLine($"  [FAIL] {what}");
            }
        }

        Require(fresh.Any(l => l.Contains("joinserver is busy [1025/1024]")),
            "12.2 busy log line 'joinserver is busy [1025/1024]' missing");
        Require(fresh.Any(l => l.Contains("[DefPack] Head:FE | Sub:0 -  [ipaddr")),
            "12.8 [DefPack] line must carry exactly two spaces after the dash");
        Require(fresh.Any(l => l.Contains("invalid packet (Index: ") && l.Contains(",subhead: ")),
            "12.8 invalid packet line must use ',subhead: ' (no space after the comma)");
        Require(!fresh.Any(l => l.Contains(", subhead")),
            "12.8 invalid packet line must not contain ', subhead'");
        Require(fresh.Any(l => l.Contains("[1] Protocol size error") && l.Contains(") [ipaddrs")),
            "12.8 [1] Protocol size error line (single space) missing");
        Require(fresh.Any(l => l.Contains("[2] Protocol size error") && l.Contains(")  [ipaddrs")),
            "12.8 [2] Protocol size error line (two spaces) missing");
        Require(!fresh.Any(l => l.Contains("[SocketManager][Disconnect]")),
            "12.8 DisconnectLog=0 must keep every [SocketManager][Disconnect] line out of the LOG");
        Require(fresh.Any(l => l.Contains("decoder: receive buffer exceeded 2x packet limit")),
            "backlog valve must log its own diagnostic line (not a [1] size error)");
        Require(fresh.Count(l => l.Contains("[1] Protocol size error")) == 1,
            "backlog valve must not masquerade as an extra [1] size error line");
        return pass;
    }

    private static bool RunHandshake(Socket socket, int udpPort, int port, string serverListPath)
    {
        // 1) Accept greeting: native sub_140002CF0 sends C1 04 00 01 right after
        // the slot is initialised (n16778433 = 0x010004C1).
        if (!ExpectHello(socket, "accept"))
        {
            return false;
        }

        // 2) Cold list (no heartbeat of any kind yet): the JoinServer gate
        // empties the list, but F4 06 still answers the 7-byte empty frame
        // `C2 00 07 F4 06 00 00` (not silence, CS-配置与日志面台账 §3.1) - and
        // the companion frame must NOT follow a count=0 list (runtime capture
        // §3.2/§3.3: only "F4 06 且 count > 0" emits it).
        socket.Send([0xC1, 0x04, 0xF4, 0x06]);
        if (!ValidateEmptyServerList(ReceiveFrame(socket), "cold F4 06 (no heartbeat)"))
        {
            return false;
        }

        if (!ExpectSilence(socket, "cold F4 06 companion"))
        {
            return false;
        }

        // 3) Heartbeats: GS 19 (HIDE yet heartbeat-online), GS 20 (SHOW, load 70),
        // JoinServer load 100. Native UDP format (sub_140016900).
        InjectGameServerHeartbeat(udpPort, 19, 1);
        InjectGameServerHeartbeat(udpPort, 20, 70);
        InjectJoinServerHeartbeat(udpPort, 100);
        Thread.Sleep(400);

        // 4) Server list: one SHOW entry carrying the heartbeat load (70),
        // followed by the byte-exact companion frame.
        socket.Send([0xC1, 0x04, 0xF4, 0x06]);
        if (!ValidateServerList(ReceiveServerList(socket, expectCompanion: true), "F4 06", expectedCount: 1,
                expectedCode: 20, expectedLoad: 70))
        {
            return false;
        }

        // 3) A known SHOW + heartbeat-online server resolves to the configured
        // endpoint (JS online, load <= 0x400).
        socket.Send([0xC1, 0x06, 0xF4, 0x03, 0x14, 0x00]);
        byte[] info = ReceiveFrame(socket);
        if (info.Length != 22 || info[0] != 0xC1 || info[2] != 0xF4 || info[3] != 0x03)
        {
            Console.WriteLine("  [FAIL] expected ConnectionInfo (C1 F4 03, 22 bytes).");
            return false;
        }

        string ip = Encoding.UTF8.GetString(info, 4, 16).TrimEnd('\0');
        ushort infoPort = BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(20));
        if (ip != "192.168.0.100" || infoPort != 55901)
        {
            Console.WriteLine($"  [FAIL] ConnectionInfo mismatch: ip={ip} port={infoPort}.");
            return false;
        }

        // 4) An unknown server id gets SILENCE (the native drops without a
        // frame) - not a zeroed response.
        socket.Send([0xC1, 0x06, 0xF4, 0x03, 0xFF, 0x7F]);
        if (!ExpectSilence(socket, "unknown-id ConnectionInfo"))
        {
            return false;
        }

        // 5) JoinServer busy boundary (runtime capture §3.6 load sweep): JS
        // load 0x401 empties the list AND silences F4 03 - the gates are
        // gate-for-gate identical for both frames (12.2).
        InjectJoinServerHeartbeat(udpPort, 0x401);
        Thread.Sleep(400);
        socket.Send([0xC1, 0x04, 0xF4, 0x06]);
        if (!ValidateEmptyServerList(ReceiveFrame(socket), "busy F4 06 (JS load 0x401)"))
        {
            return false;
        }

        if (!ExpectSilence(socket, "busy F4 06 companion"))
        {
            return false;
        }

        socket.Send([0xC1, 0x06, 0xF4, 0x03, 0x14, 0x00]);
        if (!ExpectSilence(socket, "busy F4 03"))
        {
            return false;
        }

        // 6) Restoring the JS load reopens the gate immediately, no restart.
        InjectJoinServerHeartbeat(udpPort, 0x10);
        Thread.Sleep(400);
        socket.Send([0xC1, 0x04, 0xF4, 0x06]);
        if (!ValidateServerList(ReceiveServerList(socket, expectCompanion: true), "F4 06 recovery", expectedCount: 1,
                expectedCode: 20, expectedLoad: 70))
        {
            return false;
        }

        // 7) 0xFE 00 keepalive passes the whitelist and is never answered.
        socket.Send([0xC1, 0x04, 0xFE, 0x00]);
        if (!ExpectSilence(socket, "FE 00 keepalive"))
        {
            return false;
        }

        // 7a) A 0x05 frame whose declared length is not 6: sub_140004B90 wraps
        // the WHOLE compare/answer body in if(raw[1]==6), so this is answered
        // with NOTHING - not even the A8 announcement (native final truth).
        socket.Send([0xC1, 0x08, 0x05, 0x01, 0x02, 0x03, 0xAA, 0x00]);
        if (!ExpectSilence(socket, "0x05 non-6 shape (silent, no A8)"))
        {
            return false;
        }

        // 7b) C2 short frame (declared 4 == header size) is enqueued like the
        // native with head = raw[3] = 0xFE and an empty body -> sub = 0: the
        // [DefPack] path (Head:FE | Sub:0 in the LOG, no answer). Connection
        // aliveness after this silence is proven by 7c on the same socket.
        socket.Send([0xC2, 0x00, 0x04, 0xFE]);
        if (!ExpectSilence(socket, "C2 short frame FE (DefPack, silent)"))
        {
            return false;
        }

        // 7c) Version check positive control (Version = 1.02.03 in the ini):
        // the matching C1 06 05 shape answers C1 04 02 01, proving the 0x05
        // gate is armed AND the connection survived the two silences above.
        socket.Send([0xC1, 0x06, 0x05, 0x01, 0x02, 0x03]);
        byte[] versionOkay = ReceiveFrame(socket);
        if (versionOkay.Length != 4 || versionOkay[0] != 0xC1 ||
            versionOkay[1] != 0x04 || versionOkay[2] != 0x02 || versionOkay[3] != 0x01)
        {
            Console.WriteLine(
                $"  [FAIL] expected version-okay C1 04 02 01, got {Convert.ToHexString(versionOkay)}.");
            return false;
        }

        // 7d) C2 short frame with head = raw[3] = 0x05 and an empty body: the
        // 0x05 gate answers NOTHING (a C2's raw[1] is the length HIGH byte,
        // 0 != 6). Without that gate this frame pulled a 168-byte A8.
        socket.Send([0xC2, 0x00, 0x04, 0x05]);
        if (!ExpectSilence(socket, "C2 short frame 0x05 (raw[1] != 6 silent gate)"))
        {
            return false;
        }

        // 7e) A proper C1 06 05 shape with a MISMATCHED version still pulls
        // the C1 A8 announcement: the raw[1] != 6 gate silences non-6 shapes
        // only, not version mismatches.
        socket.Send([0xC1, 0x06, 0x05, 0x63, 0x63, 0x63]);
        byte[] notice = ReceiveFrame(socket);
        if (notice.Length != 168 || notice[0] != 0xC1 || notice[1] != 0xA8 ||
            notice[2] != 0x05 || notice[3] != 0x01 || notice[4] != 0x02 || notice[5] != 0x03)
        {
            Console.WriteLine(
                $"  [FAIL] expected C1 A8 05 01 02 03 announcement (168 bytes), got {notice.Length} bytes: " +
                $"{Convert.ToHexString(notice.Length >= 6 ? notice[..6] : notice)}.");
            return false;
        }

        // 8) Hot reload: the native trigger is the GUI menu (32771); the
        // headless equivalent is "file timestamp changed", polled every 2 s.
        // The reloaded table adds SHOW entry 21 (heartbeated) and SHOW entry 22
        // (never heartbeated): the list must settle at exactly 20+21 - entry 22
        // proves the heartbeat-offline gate, entry 19 (HIDE but heartbeat-online,
        // injected in step 3) proves the HIDE gate (F4 06 gate ④, 12.2).
        File.WriteAllText(serverListPath,
            "19\t0\t\"GameServerCS\"\t\"127.0.0.1\"\t55919\t\"HIDE\"\n" +
            "20\t0\t\"一个人的世界\"\t\"192.168.0.100\"\t55901\t\"SHOW\"\n" +
            "21\t0\t\"第二组\"\t\"192.168.0.101\"\t55902\t\"SHOW\"\n" +
            "22\t0\t\"离线组\"\t\"192.168.0.102\"\t55903\t\"SHOW\"\n" +
            "end\n");
        // Refresh the GS 20 heartbeat so the 10 s timer cannot race the reload
        // poll, then heartbeat the new entry 21.
        InjectGameServerHeartbeat(udpPort, 20, 70);
        InjectGameServerHeartbeat(udpPort, 21, 5);
        if (!WaitForServerListCount(socket, 2))
        {
            return false;
        }

        // 9) Reload preserves heartbeat state (forensics §11.6): entry 20 still
        // reports the heartbeat load 70 across the rebuild, and the new entry 21
        // reports its own heartbeat load 5.
        socket.Send([0xC1, 0x04, 0xF4, 0x06]);
        byte[] reloaded = ReceiveServerList(socket, expectCompanion: true);
        if (!ValidateServerList(reloaded, "reloaded F4 06", expectedCount: 2, expectedCode: 20, expectedLoad: 70) ||
            BinaryPrimitives.ReadUInt16LittleEndian(reloaded.AsSpan(11)) != 21 ||
            reloaded[13] != 5)
        {
            Console.WriteLine("  [FAIL] hot reload: expected entries (20, load 70) + (21, load 5).");
            return false;
        }

        // 10) A non-whitelisted head (0x02 patch - no native case) writes the
        // SOFT ban type 3 and closes this connection; a reconnect is allowed.
        socket.Send([0xC1, 0x04, 0x02, 0x00]);
        if (!ExpectDisconnect(socket, "0x02 whitelist reject"))
        {
            return false;
        }

        socket.Dispose();

        // 11) Frame-length gates ([1] declared size < 3 / [2] > 0x800): the
        // native logs "[1]/[2] Protocol size error" and drops the connection
        // but NEVER calls sub_140001920 - no enabledType is written (the type-4
        // call site 0x12D is the "buffer remainder < 3" case, a different
        // check; DataRecv pseudo-code shows both size branches going straight
        // to the close path).
        using (TcpClient second = ConnectWithRetry(port))
        {
            if (!ExpectHello(second.Client, "second connection (soft ban must not block)"))
            {
                return false;
            }

            second.Client.Send([0xC1, 0x02, 0x00]);
            if (!ExpectDisconnect(second.Client, "[1] Protocol size error disconnect"))
            {
                return false;
            }
        }

        using (TcpClient third = ConnectWithRetry(port))
        {
            if (!ExpectHello(third.Client, "third connection ([1] size error must not ban)"))
            {
                return false;
            }

            third.Client.Send([0xC2, 0x08, 0x01, 0x00]);
            if (!ExpectDisconnect(third.Client, "[2] Protocol size error disconnect"))
            {
                return false;
            }
        }

        // 11b) Decoder backlog valve: an incomplete frame keeps the read loop
        // pending, then one oversized recv overflows the 2x-limit buffer. The
        // rewrite's valve logs "decoder: receive buffer exceeded 2x packet
        // limit ..." (NOT a [1] size error, no enabledType - the native has no
        // such concept) and closes the connection; a reconnect stays admitted.
        using (TcpClient valve = ConnectWithRetry(port))
        {
            if (!ExpectHello(valve.Client, "valve connection (no ban)"))
            {
                return false;
            }

            // The pending frame's FIRST send must deliver >= 3 bytes in one go,
            // or the round-5 "recv buffer < 3" gate (type 4 at 301) fires
            // instead of the valve (a lone C1 xx prefix is a 2-byte recv).
            // Declared 201 bytes with 200 sent keeps TryRead pending; the one
            // max-size recv then overflows the 2x-limit buffer.
            //
            // The pending frame must ALSO pass the head/sub whitelist: since
            // GATE-01 (审计 32 号) the whitelist runs on the buffered prefix -
            // exactly like the native, which checks v9[2]/v9[3] BEFORE
            // `if (size > count) break;` - so a partial frame with a garbage
            // head is now rejected at once instead of waiting for the valve.
            // 0xF4/0x03 is whitelisted, so only the incomplete-length wait
            // applies and the valve still gets its turn.
            byte[] partial = new byte[200];
            partial[0] = 0xC1;
            partial[1] = 0xC9;                      // declared 201
            partial[2] = 0xF4;                      // whitelisted head
            partial[3] = 0x03;                      // whitelisted sub
            valve.Client.Send(partial);             // 200 < 201 -> pending
            valve.Client.Send(new byte[0x2400]);    // one max-size recv overflows
            // ExpectRejected, not ExpectDisconnect: the close lands while the
            // flooded bytes are still unread in the receive queue, so the OS
            // answers with RST - a clean FIN is impossible here. Both the
            // reset and a rare clean close prove "the server closed".
            if (!ExpectRejected(valve.Client, "decoder backlog valve"))
            {
                return false;
            }
        }

        // 11c) C2 short frame with a non-whitelisted head: the enqueued frame
        // (declared 4, head = raw[3] = 0x99) runs the whitelist and takes the
        // invalid packet + enabledType 3 + disconnect path - identical to the
        // native modal behaviour for a garbage head.
        using (TcpClient shortBad = ConnectWithRetry(port))
        {
            if (!ExpectHello(shortBad.Client, "C2 short frame bad-head connection"))
            {
                return false;
            }

            shortBad.Client.Send([0xC2, 0x00, 0x04, 0x99]);
            if (!ExpectDisconnect(shortBad.Client, "C2 short frame head 0x99 (invalid packet + soft ban)"))
            {
                return false;
            }
        }

        // 12) Both size errors fired and neither hard-banned: the loopback is
        // still admitted and greeted.
        using (TcpClient fourth = ConnectWithRetry(port))
        {
            if (!ExpectHello(fourth.Client, "fourth connection (size errors must not hard-ban)"))
            {
                return false;
            }

            // 13) A C3 frame is not part of the client face: the native framer
            // never yields it, DataRecv:333 writes the HARD ban type 4 and
            // disconnects.
            fourth.Client.Send([0xC3, 0x04, 0x05, 0x00]);
            if (!ExpectDisconnect(fourth.Client, "C3 framing reject (hard ban)"))
            {
                return false;
            }
        }

        // 14) The hard-banned loopback is now refused at accept: no hello, an
        // immediate close.
        using (TcpClient fifth = ConnectWithRetry(port))
        {
            if (!ExpectRejected(fifth.Client, "hard ban at accept"))
            {
                return false;
            }
        }

        // 15) B-11 (16 号报告 §3.1): a C3 frame whose DECLARED SIZE is out of
        // range must hit the HEADER gate (DataRecv:333, enabledType 4 hard
        // ban), not the [1]/[2] size branches - the native checks the header
        // first. Driven from 127.0.0.2 (Windows routes all of 127/8 to
        // loopback) because 127.0.0.1 is already hard-banned above. The log
        // face is pinned too: ValidateSubprocessLog counts exactly ONE
        // "[1] Protocol size error" (step 11's C1) - this frame must not add
        // a second.
        using (TcpClient b11 = ConnectFromRetry(port, SecondaryLoopback))
        {
            if (!ExpectHello(b11.Client, "B-11 connection (fresh 127.0.0.2 record)"))
            {
                return false;
            }

            b11.Client.Send([0xC3, 0x02, 0x05]);      // C3 head + declared 2 < 3
            if (!ExpectDisconnect(b11.Client, "B-11 C3 declared-2 (header gate, not size gate)"))
            {
                return false;
            }
        }

        // 16) The 127.0.0.2 record now carries type 4: refused at accept.
        using (TcpClient b11Again = ConnectFromRetry(port, SecondaryLoopback))
        {
            if (!ExpectRejected(b11Again.Client, "B-11 hard ban at accept (127.0.0.2)"))
            {
                return false;
            }
        }

        Console.WriteLine(
            "  [PASS] hello -> cold list -> ServerList(F4 06)+companion -> ConnectionInfo(F4 03) -> " +
            "JS busy boundary -> silent gates -> hot reload (heartbeat kept) -> soft ban -> " +
            "[1]/[2] size errors without ban -> backlog valve -> C2 bad head -> hard ban -> accept reject " +
            "-> B-11 C3-bad-size header-gate ban (127.0.0.2) " +
            "(+ version gate: 6-shape ok / A8 on mismatch / non-6 and C2-short silent).");
        return true;
    }

    private static void InjectGameServerHeartbeat(int udpPort, ushort serverCode, byte load)
    {
        using var udp = new UdpClient();
        udp.Connect(IPAddress.Loopback, udpPort);
        byte[] gsHeartbeat = new byte[16];
        gsHeartbeat[0] = 0xC1;
        gsHeartbeat[1] = 0x10;
        gsHeartbeat[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(gsHeartbeat.AsSpan(4), serverCode);
        gsHeartbeat[6] = load;
        udp.Send(gsHeartbeat);
    }

    private static void InjectJoinServerHeartbeat(int udpPort, uint load)
    {
        // Native JS heartbeat (sub_140015FA0): C1 08 02 00 <load u32LE> -
        // sets the JoinServer online flag and its load for the <= 0x400 gate.
        using var udp = new UdpClient();
        udp.Connect(IPAddress.Loopback, udpPort);
        byte[] jsHeartbeat = new byte[8];
        jsHeartbeat[0] = 0xC1;
        jsHeartbeat[1] = 0x08;
        jsHeartbeat[2] = 0x02;
        BinaryPrimitives.WriteUInt32LittleEndian(jsHeartbeat.AsSpan(4), load);
        udp.Send(jsHeartbeat);
    }

    /// <summary>Secondary loopback source address for benches that need a
    /// fresh AntiDDos record while 127.0.0.1 is already banned (Windows routes
    /// the whole 127/8 block to loopback).</summary>
    private static readonly IPAddress SecondaryLoopback = IPAddress.Parse("127.0.0.2");

    private static TcpClient ConnectWithRetry(int port)
    {
        for (int attempt = 0; ; attempt++)
        {
            var client = new TcpClient();
            try
            {
                client.Connect(IPAddress.Loopback, port);
                return client;
            }
            catch (SocketException) when (attempt < 20)
            {
                client.Dispose();
                Thread.Sleep(100);
            }
        }
    }

    /// <summary><see cref="ConnectWithRetry"/> with an explicit source address
    /// (binds before connecting so the server sees the secondary loopback).</summary>
    private static TcpClient ConnectFromRetry(int port, IPAddress source)
    {
        for (int attempt = 0; ; attempt++)
        {
            var client = new TcpClient();
            try
            {
                client.Client.Bind(new IPEndPoint(source, 0));
                client.Connect(IPAddress.Loopback, port);
                return client;
            }
            catch (SocketException) when (attempt < 20)
            {
                client.Dispose();
                Thread.Sleep(100);
            }
        }
    }

    private static bool ExpectHello(Socket socket, string what)
    {
        byte[] hello = ReceiveFrame(socket);
        if (hello.Length == 4 && hello[0] == 0xC1 && hello[1] == 0x04 &&
            hello[2] == 0x00 && hello[3] == 0x01)
        {
            return true;
        }

        Console.WriteLine($"  [FAIL] {what}: expected accept greeting C1 04 00 01, got {Convert.ToHexString(hello)}.");
        return false;
    }

    private static bool WaitForServerListCount(Socket socket, int expected)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            socket.Send([0xC1, 0x04, 0xF4, 0x06]);
            byte[] list = ReceiveServerList(socket, expectCompanion: true);
            int count = BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(5));
            if (count == expected)
            {
                return true;
            }

            Thread.Sleep(1000);
        }

        Console.WriteLine($"  [FAIL] hot reload: server list never reached {expected} entries.");
        return false;
    }

    private static bool ExpectRejected(Socket socket, string what)
    {
        socket.ReceiveTimeout = 3000;
        try
        {
            int received = socket.Receive(new byte[64]);
            if (received == 0)
            {
                return true;
            }

            Console.WriteLine($"  [FAIL] {what}: expected close, got {received} bytes.");
            return false;
        }
        catch (SocketException exception)
            when (exception.SocketErrorCode is SocketError.ConnectionReset or SocketError.TimedOut)
        {
            // ConnectionReset = the server closed on a socket that still had
            // unread data; TimedOut would mean the accept gate let it through
            // silently, which is also a reject-without-frames in practice but we
            // treat it as a pass only for resets.
            if (exception.SocketErrorCode == SocketError.ConnectionReset)
            {
                return true;
            }

            Console.WriteLine($"  [FAIL] {what}: still connected (no reset, no data).");
            return false;
        }
    }

    /// <summary>Reads an F4 06 answer plus its companion frame. The companion
    /// must be byte-exact <c>C2 00 08 FF 01 00 00 00</c> (runtime capture §3.3:
    /// only after a non-empty list).</summary>
    private static byte[] ReceiveServerList(Socket socket, bool expectCompanion)
    {
        byte[] list = ReceiveFrame(socket);
        if (!expectCompanion)
        {
            return list;
        }

        byte[] companion = ReceiveFrame(socket);
        byte[] expectedCompanion = [0xC2, 0x00, 0x08, 0xFF, 0x01, 0x00, 0x00, 0x00];
        if (companion.Length != expectedCompanion.Length ||
            !companion.AsSpan().SequenceEqual(expectedCompanion))
        {
            throw new InvalidDataException(
                $"expected list companion C2 00 08 FF 01 00 00 00, got {Convert.ToHexString(companion)}.");
        }

        return list;
    }

    /// <summary>Native cold/gate-failed F4 06 answer: the 7-byte empty list
    /// frame <c>C2 00 07 F4 06 00 00</c> - an empty list is a frame, not
    /// silence (CS-配置与日志面台账 §3.1).</summary>
    private static bool ValidateEmptyServerList(byte[] list, string what)
    {
        if (list.Length == 7 && list[0] == 0xC2 && list[3] == 0xF4 && list[4] == 0x06 &&
            BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(5)) == 0)
        {
            return true;
        }

        Console.WriteLine(
            $"  [FAIL] {what}: expected empty list C2 00 07 F4 06 00 00, got {Convert.ToHexString(list)}.");
        return false;
    }

    private static bool ValidateServerList(
        byte[] list,
        string requestName,
        int expectedCount,
        ushort expectedCode,
        byte expectedLoad)
    {
        if (list.Length < 11 || list[0] != 0xC2 || list[3] != 0xF4 || list[4] != 0x06)
        {
            Console.WriteLine($"  [FAIL] expected ServerListResponse for {requestName}.");
            return false;
        }

        int declaredSize = (list[1] << 8) | list[2];
        int count = BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(5));
        if (declaredSize != list.Length || count != expectedCount)
        {
            Console.WriteLine($"  [FAIL] {requestName} list size/count mismatch: size={declaredSize}/{list.Length}, count={count}.");
            return false;
        }

        ushort listedId = BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(7));
        if (listedId != expectedCode || list[9] != expectedLoad || list[10] != 0)
        {
            Console.WriteLine($"  [FAIL] {requestName} expected visible code {expectedCode} with heartbeat load {expectedLoad}.");
            return false;
        }

        return true;
    }

    private static bool ExpectSilence(Socket socket, string what)
    {
        socket.ReceiveTimeout = 800;
        try
        {
            int received = socket.Receive(new byte[64]);
            Console.WriteLine($"  [FAIL] {what}: expected silence, got {(received == 0 ? "close" : $"{received} bytes")}.");
            return false;
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.TimedOut)
        {
            return true;
        }
    }

    private static bool ExpectDisconnect(Socket socket, string what)
    {
        socket.ReceiveTimeout = 5000;
        try
        {
            int received = socket.Receive(new byte[64]);
            if (received == 0)
            {
                return true;
            }

            Console.WriteLine($"  [FAIL] {what}: expected close, got {received} bytes.");
            return false;
        }
        catch (SocketException exception)
        {
            Console.WriteLine($"  [FAIL] {what}: still connected ({exception.SocketErrorCode}).");
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private static byte[] ReceiveFrame(Socket socket)
    {
        socket.ReceiveTimeout = 5000;
        byte[] header = new byte[3];
        int read = 0;
        while (read < 3)
        {
            int n = socket.Receive(header, read, 3 - read, SocketFlags.None);
            if (n == 0)
            {
                throw new EndOfStreamException("socket closed waiting for header.");
            }

            read += n;
        }

        int size = header[0] == 0xC1 || header[0] == 0xC3
            ? header[1]
            : (header[1] << 8) | header[2];
        byte[] frame = new byte[size];
        header.CopyTo(frame, 0);
        int remaining = size - 3;
        int got = 0;
        while (got < remaining)
        {
            int n = socket.Receive(frame, 3 + got, remaining - got, SocketFlags.None);
            if (n == 0)
            {
                throw new EndOfStreamException("socket closed waiting for body.");
            }

            got += n;
        }

        return frame;
    }
}

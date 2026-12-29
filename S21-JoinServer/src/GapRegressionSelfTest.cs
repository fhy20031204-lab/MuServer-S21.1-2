using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.JoinServer;

/// <summary>
/// Bench for the 2026-10-24 gap-fix round that does not need a live host: the
/// bounded outbound queue, the database-failure decorator, the capture-mode head
/// whitelist, the three-table rate limiter parsing and the new slot-info storage.
/// <para>
/// Wire-level behaviour (the C1 5D 50 replay, the duplicate-login kick, the
/// slot-gone broadcast, the limiter on the real dispatch path) lives in
/// <see cref="IntegrationSelfTest"/> instead.
/// </para>
/// </summary>
internal static class GapRegressionSelfTest
{
    private static int _passed;

    public static void Run()
    {
        VerifyOutboundQueueBound();
        VerifySendTimeout();
        VerifySafeAccountRepository();
        VerifyCaptureHeadWhitelist();
        VerifyRateTableParsing();
        VerifyServerInfoStorage();
        VerifyNativeConfigFallbacks();

        Console.WriteLine(
            "GAP SELF-TEST PASSED: bounded outbound queue + fault semantics, send timeout, SafeAccountRepository " +
            "failure semantics (report §三.2 / B-14 / B-17), capture-mode head whitelist (§二 P0), " +
            "three-table limiter parsing (§三.9), the C1 5D 50 info storage (§三.6) and the JS27 native " +
            "config fallbacks (JoinServerODBC database fallback, port clamps, 1 s heartbeat default).");
        Console.WriteLine($"GAP SELF-TEST ASSERTIONS: {_passed} passed");
    }

    /// <summary>
    /// Report §三.3 / B-14: the native has a 128 KB send-queue bound and closes the
    /// socket when it is crossed (<c>FUN_140018b50 @ C:17832-17857</c>). The rewrite
    /// had no bound at all, so a peer that stopped reading could freeze the read loop
    /// and every account it owned.
    /// </summary>
    private static void VerifyOutboundQueueBound()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient(AddressFamily.InterNetwork);
        client.Connect(IPAddress.Loopback, port);
        using TcpClient peer = listener.AcceptTcpClient();

        var connection = new ServerConnection(1, client, captureOutbound: null, maxPendingBytes: 0x1000);
        Assert(connection.PendingBytes == 0, "a fresh connection has nothing queued");
        Assert(!connection.IsFaulted, "a fresh connection is live");

        // A single frame bigger than the bound must be refused before it is written.
        OutboundQueueOverflowException? overflow = null;
        try
        {
            connection.SendAsync(new byte[0x2000], CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (OutboundQueueOverflowException exception)
        {
            overflow = exception;
        }

        Assert(overflow is not null, "an oversized frame raises OutboundQueueOverflowException");
        Assert(connection.IsFaulted, "crossing the outbound bound faults the connection");
        Assert(connection.PendingBytes == 0, "the refused frame is not left counted as pending");
        Assert(connection.FaultReason is { Length: > 0 }, "the fault reason is recorded for the log");

        bool secondFault = connection.Fault("again");
        Assert(!secondFault, "faulting twice is a no-op (the teardown chain runs once)");

        InvalidOperationException? dead = null;
        try
        {
            connection.SendAsync([0xC1, 0x08, 0x00, 0x01], CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException exception)
        {
            dead = exception;
        }

        Assert(dead is not null, "a faulted connection refuses further sends");

        // A frame inside the bound still writes normally.
        using var healthyListener = new TcpListener(IPAddress.Loopback, 0);
        healthyListener.Start();
        var healthyPort = ((IPEndPoint)healthyListener.LocalEndpoint).Port;
        using var healthyClient = new TcpClient(AddressFamily.InterNetwork);
        healthyClient.Connect(IPAddress.Loopback, healthyPort);
        using TcpClient healthyPeer = healthyListener.AcceptTcpClient();
        var healthy = new ServerConnection(2, healthyClient, captureOutbound: null, maxPendingBytes: 0x1000);
        healthy.SendAsync(new byte[0x100], CancellationToken.None).GetAwaiter().GetResult();
        Assert(!healthy.IsFaulted && healthy.PendingBytes == 0, "a frame inside the bound writes and releases its budget");
    }

    /// <summary>
    /// §五 台架空白 (缺口总账 2026-10-26): the per-send timeout used to have zero
    /// coverage. A peer that accepts but never reads fills its socket buffer; the
    /// timed-out write must fault the connection exactly like the native "non-997
    /// send failure" (closesocket + teardown chain).
    /// </summary>
    private static void VerifySendTimeout()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient(AddressFamily.InterNetwork);
        client.Connect(IPAddress.Loopback, port);
        using TcpClient silentPeer = listener.AcceptTcpClient();
        // The peer never reads and never gets a write budget refill.

        var connection = new ServerConnection(3, client, captureOutbound: null, maxPendingBytes: 0, sendTimeoutMilliseconds: 1);
        Exception? failure = null;
        byte[] payload = new byte[0x10000];
        for (int attempt = 0; attempt < 512 && failure is null; attempt++)
        {
            try
            {
                connection.SendAsync(payload, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                failure = exception;
            }
        }

        Assert(failure is not null, "a non-reading peer trips the send timeout (or the OS buffer aborts)");
        Assert(connection.IsFaulted, "the timed-out send faults the connection");
        Assert(connection.FaultReason is { Length: > 0 }, "the fault reason names the send failure");
        silentPeer.Dispose();
    }

    /// <summary>
    /// Report §三.2 / A-35: the native QueryManager returns a failure code when the
    /// database misbehaves and keeps the connection; the rewrite let the exception
    /// escape into the receive loop and the finally clause tore the link down.
    /// </summary>
    private static void VerifySafeAccountRepository()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.JoinServer.GapTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var throwing = new ThrowingAccountRepository();
        var safe = new SafeAccountRepository(throwing, log);

        Assert(!safe.IsHardwareBannedAsync("HW", CancellationToken.None).GetAwaiter().GetResult(),
            "a failing BanMacInfo query answers 'not banned'");
        Assert(safe.GetPasswordHashAsync("acc", CancellationToken.None).GetAwaiter().GetResult() is null,
            "a failing password query answers null (account treated as unknown)");
        Assert(safe.GetAccountRowAsync("acc", CancellationToken.None).GetAwaiter().GetResult() is null,
            "a failing MEMB_INFO query answers null");
        Assert(safe.GetAccountLevelAsync("acc", CancellationToken.None).GetAwaiter().GetResult() is null,
            "a failing WZ_GetAccountLevel query answers null");
        Assert(safe.GetMembStatAsync("acc", CancellationToken.None).GetAwaiter().GetResult() is null,
            "a failing MEMB_STAT query answers null");
        Assert(safe.GetAccountIndexAsync("acc", CancellationToken.None).GetAwaiter().GetResult().State == AccountIndexState.QueryFailed,
            "a failing AccountCharacter query answers the QueryFailed state");
        safe.ConnectMemberAsync("acc", "srv", "127.0.0.1", "HW", CancellationToken.None).GetAwaiter().GetResult();
        safe.DisconnectMemberAsync("acc", "srv", "127.0.0.1", "HW", CancellationToken.None).GetAwaiter().GetResult();
        safe.SetAccountLevelAsync("acc", 1, 0, CancellationToken.None).GetAwaiter().GetResult();
        Assert(safe.FailureCount == 9, "every swallowed failure is counted");
        Assert(safe.LastFailureQueries == 9, "the decorator tracks how many queries were lost");
        Assert(safe.LastFailureMember.Length > 0, "the decorator remembers which member failed last");

        // A cancel must not be swallowed: it is a shutdown, not a database fault.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool cancellationEscaped = false;
        try
        {
            new SafeAccountRepository(new CancellingAccountRepository(), log)
                .GetPasswordHashAsync("acc", cancelled.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            cancellationEscaped = true;
        }

        Assert(cancellationEscaped, "cancellation is not swallowed by the decorator");
    }

    /// <summary>
    /// Report §二 P0: live mode is the production default; capture mode is an
    /// opt-in head whitelist. Head 0x00 can never be filtered out — it creates
    /// the server table every other head addresses.
    /// </summary>
    private static void VerifyCaptureHeadWhitelist()
    {
        HashSet<byte> defaults = JoinServerOptions.ParseHeadList(null);
        Assert(defaults.Contains(0x00) && defaults.Contains(0x05) && defaults.Contains(0x20),
            "the default capture whitelist dispatches registration, the level query and the count report");
        Assert(!defaults.Contains(0x01) && !defaults.Contains(0x03) && !defaults.Contains(0x40),
            "the default capture whitelist keeps the database-writing heads logged-only");

        HashSet<byte> custom = JoinServerOptions.ParseHeadList("40, 0x03;garbage");
        Assert(custom.Contains(0x40) && custom.Contains(0x03), "the whitelist parses hex and decimal digits");
        Assert(custom.Contains(0x00), "registration is always dispatched, even if the ini forgets it");
        Assert(!custom.Contains(0x01), "unlisted heads stay out");

        var options = new JoinServerOptions();
        Assert(!options.CaptureOnly, "production default is live mode, not capture-only");
        Assert(options.CaptureDispatchHeads.Contains(0x00), "the options default keeps registration dispatchable");
    }

    /// <summary>
    /// Report §三.9: the native limiter reads three parallel tables indexed by the
    /// request byte <c>+0x35</c>; the dump never exported their contents (EVIDENCE
    /// GAP §九 甲档 6), so the rewrite reads them from the ini and defaults to an
    /// all-zero row, which never limits.
    /// </summary>
    private static void VerifyRateTableParsing()
    {
        var empty = new ConnectSwitchRateTable(null);
        Assert(!empty.AnyConfigured, "a missing ini key leaves the limiter unconfigured");
        Assert(empty[7] == ConnectSwitchRateLimit.Disabled, "an unconfigured row is the zero row");
        Assert(empty[7].WindowMilliseconds == 0, "the zero row has a zero window");

        var table = new ConnectSwitchRateTable("0:60:2:0; 3:0:0:5000;bogus;9:1:2");
        Assert(table.AnyConfigured, "a well-formed ini key configures the limiter");
        Assert(table[0] == new ConnectSwitchRateLimit(60, 2, 0), "row 0 window/max/reset are parsed");
        Assert(table[3] == new ConnectSwitchRateLimit(0, 0, 5000), "row 3 parses independently of row 0");
        Assert(table[9] == ConnectSwitchRateLimit.Disabled, "a malformed tuple is ignored");
        Assert(table[0].WindowMilliseconds == 60000, "the window is expressed in milliseconds for the gate");

        // The native tables are the six ini keys MaxSwitchServerTimeCheck_N /
        // MaxSwitchCount_N / PenaltyTime_N with N ∈ {0,1}. Their UNITS were pinned by a
        // live A/B on 2026-11-05: with PenaltyTime_0=5000 / MaxSwitchCount_0=1 /
        // MaxSwitchServerTimeCheck_0=30 the native answered head 0x03 with status 55 and
        // remaining = 4998 seconds, i.e. the retry window is PenaltyTime × 1000 while
        // MaxSwitchServerTimeCheck is compared raw against a tick difference in
        // milliseconds. An earlier revision had the two keys swapped (which reproduced the
        // 55 but reported 28 seconds).
        var native = ConnectSwitchRateTable.FromNativeKeys(key => key switch
        {
            "MaxSwitchServerTimeCheck_0" => 30,
            "MaxSwitchCount_0" => 4,
            "PenaltyTime_0" => 5000,
            "MaxSwitchServerTimeCheck_1" => 120,
            "MaxSwitchCount_1" => 1,
            "PenaltyTime_1" => 60000,
            _ => 0,
        });
        Assert(native.AnyConfigured, "the six native keys configure the limiter");
        Assert(native[0] == new ConnectSwitchRateLimit(5000, 4, 30),
            "level 0: PenaltyTime is the window (seconds), MaxSwitchCount the threshold, MaxSwitchServerTimeCheck the reset (ms)");
        Assert(native[0].WindowMilliseconds == 5_000_000,
            "the 55-gate window is PenaltyTime × 1000 (native reported 4998 s remaining, not 28 s)");
        Assert(native[1] == new ConnectSwitchRateLimit(60000, 1, 120),
            "level 1 maps the same way");
        Assert(native[2] == ConnectSwitchRateLimit.Disabled,
            "the native table has exactly two levels; req+0x35 values above 1 stay disabled");

        var allZero = ConnectSwitchRateTable.FromNativeKeys(_ => 0);
        Assert(!allZero.AnyConfigured, "an ini without the six keys leaves the limiter unconfigured");

        // The compact spec has the last word on a level it configures.
        var merged = native.WithOverrides(new ConnectSwitchRateTable("0:10:1:0"));
        Assert(merged[0] == new ConnectSwitchRateLimit(10, 1, 0), "the compact spec overrides level 0");
        Assert(merged[1] == new ConnectSwitchRateLimit(60000, 1, 120), "unrelated levels keep the native values");
        Assert(native[0] == new ConnectSwitchRateLimit(5000, 4, 30), "overriding does not mutate the source table");
    }

    /// <summary>
    /// Report §三.6: the head-0x50 body is stored in the slot entry (native
    /// <c>node+0x40</c> IP string and <c>node+0x60</c> 74-byte block) so that a later
    /// registration can replay it.
    /// </summary>
    /// <summary>
    /// JS27 round: the native ini keys are the ones an operator's original file
    /// carries. JS27-06 adds the JoinServerODBC -> Database fallback (the native key
    /// is the DATABASE name, not a DSN), JS27-01 makes ConnectServerPort a real
    /// listener key, JS27-02 moves the heartbeat default to the measured 1 s, and
    /// JS27-04 clamps port keys at the configuration boundary.
    /// </summary>
    private static void VerifyNativeConfigFallbacks()
    {
        var defaults = new JoinServerOptions();
        Assert(defaults.StatusBroadcastSeconds == 1, "JS27-02: the in-code heartbeat default is 1 s");
        Assert(defaults.ConnectServerPort == 55557, "JS27-01: the second listener keeps the native default port");

        string directory = Path.Combine(
            Path.GetTempPath(), "MuServer.JoinServer.Options", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "JoinServer.ini");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                path,
                "[JoinServerInfo]\r\n" +
                "JoinServerODBC = MuOnlineOriginal\r\n" +
                "JoinServerUSER = native-user\r\n" +
                "JoinServerPASS = native-pass\r\n" +
                "JoinServerPort = 1234\r\n" +
                "ConnectServerPort = 1235\r\n" +
                "ConnectServerPortUDP = 1236\r\n");
            JoinServerOptions options = JoinServerOptions.Load(path);
            Assert(options.Database == "MuOnlineOriginal",
                "JS27-06: Database falls back to the native JoinServerODBC key");
            Assert(options.DbUser == "native-user" && options.DbPassword == "native-pass",
                "the native JoinServerUSER/JoinServerPASS fallback still applies");
            Assert(options.ListenPort == 1234 && options.ConnectServerPort == 1235 &&
                   options.ConnectServerPortUdp == 1236,
                "JS27-01: both TCP listeners and the UDP target read their native keys");
            Assert(options.StatusBroadcastSeconds == 1,
                "JS27-02: an ini without StatusBroadcastSeconds uses the measured 1 s period");

            File.WriteAllText(
                path,
                "[JoinServerInfo]\r\n" +
                "DbDatabase = ExplicitDb\r\n" +
                "JoinServerODBC = IgnoredDb\r\n" +
                "JoinServerPort = 70000\r\n" +
                "ConnectServerPort = -5\r\n" +
                "StatusBroadcastSeconds = 0\r\n");
            options = JoinServerOptions.Load(path);
            Assert(options.Database == "ExplicitDb",
                "JS27-06: an explicit DbDatabase still wins over JoinServerODBC");
            Assert(options.ListenPort == 65535 && options.ConnectServerPort == 0,
                "JS27-04: port keys are clamped to 0..65535 at the configuration boundary");
            Assert(options.StatusBroadcastSeconds == 1,
                "JS27-02: a zero heartbeat period is clamped to one second");
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void VerifyServerInfoStorage()
    {
        var registry = new ServerRegistry(4);
        Assert(registry.TryRegister(1, 0, 55901, "GameServer", 20, out RegisteredServer? registered),
            "the slot registers");
        Assert(registered is not null && registered.IpAddress.Length == 0 && registered.InfoBlob is null,
            "a fresh slot carries no uploaded service data");

        byte[] blob = new byte[0x4A];
        for (int index = 0; index < blob.Length; index++)
        {
            blob[index] = (byte)index;
        }

        RegisteredServer? updated = registry.UpdateInfo(1, "10.1.2.3", blob);
        Assert(updated is not null && updated.IpAddress == "10.1.2.3", "the uploaded IP lands in the slot");
        Assert(updated is not null && updated.InfoBlob is not null &&
               updated.InfoBlob.AsSpan().SequenceEqual(blob), "the 74-byte service block lands in the slot");

        // Native FUN_1400084b0 only inserts an absent IP key; a repeat 0x50 keeps
        // the first report instead of replacing the stored block.
        byte[] later = new byte[0x4A];
        later[0] = 0xAA;
        RegisteredServer? repeated = registry.UpdateInfo(1, "10.1.2.5", later);
        Assert(repeated is not null && repeated.IpAddress == "10.1.2.3" &&
               repeated.InfoBlob is not null && repeated.InfoBlob.AsSpan().SequenceEqual(blob),
            "a repeat 0x50 keeps the first-seen report");

        // A shorter upload is zero-padded to the native 74-byte size (fresh slot).
        Assert(registry.TryRegister(2, 0, 55902, "OtherServer", 21, out _), "the second slot registers");
        RegisteredServer? padded = registry.UpdateInfo(2, "10.1.2.4", blob.AsSpan(0, 10));
        Assert(padded is not null && padded.InfoBlob is { Length: 0x4A },
            "a short upload is padded to the native 74-byte block");
        Assert(padded is not null && padded.InfoBlob![10] == 0, "the padding is zero");

        // Re-registration reuses the slot and must not wipe the stored data.
        Assert(registry.TryRegister(1, 0, 55901, "GameServer", 20, out RegisteredServer? reregistered),
            "re-registration reuses the slot");
        Assert(reregistered is not null && reregistered.IpAddress == "10.1.2.3",
            "re-registration keeps the stored IP");
        Assert(reregistered is not null && reregistered.InfoBlob is { Length: 0x4A },
            "re-registration keeps the stored service block");

        Assert(registry.UpdateInfo(99, "1.1.1.1", blob) is null, "an unknown slot has nowhere to store");
        Assert(!ReferenceEquals(ServerRegistry.EmptyInfoBlob, ServerRegistry.EmptyInfoBlob),
            "EmptyInfoBlob hands out a fresh array so callers cannot clobber the shared one");
        Assert(ServerRegistry.EmptyInfoBlob.Length == 0x4A, "the empty block is 74 bytes");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Gap self test failed: " + message);
        }

        _passed++;
    }

    private sealed class ThrowingAccountRepository : IAccountRepository
    {
        private static InvalidOperationException Boom() =>
            new("simulated database outage (connection is not open)");

        public Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken) => throw Boom();

        public Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken) => throw Boom();

        public Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken) => throw Boom();

        public Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken) => throw Boom();

        public Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken) => throw Boom();

        public Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken) => throw Boom();

        public Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => throw Boom();

        public Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => throw Boom();

        public Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken) => throw Boom();
    }

    private sealed class CancellingAccountRepository : IAccountRepository
    {
        private static Task<string?> Cancel(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(null);
        }

        public Task<bool> IsHardwareBannedAsync(string hardwareId, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<string?> GetPasswordHashAsync(string account, CancellationToken cancellationToken) => Cancel(cancellationToken);

        public Task<AccountRow?> GetAccountRowAsync(string account, CancellationToken cancellationToken) => Task.FromResult<AccountRow?>(null);

        public Task<AccountLevelRow?> GetAccountLevelAsync(string account, CancellationToken cancellationToken) => Task.FromResult<AccountLevelRow?>(null);

        public Task<MembStatRow?> GetMembStatAsync(string account, CancellationToken cancellationToken) => Task.FromResult<MembStatRow?>(null);

        public Task<AccountIndexLookup> GetAccountIndexAsync(string account, CancellationToken cancellationToken) =>
            Task.FromResult(AccountIndexLookup.NoRow);

        public Task ConnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectMemberAsync(string account, string serverName, string ipAddress, string hardwareId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetAccountLevelAsync(string account, ushort level, uint expireTime, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

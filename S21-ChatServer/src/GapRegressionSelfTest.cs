using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using MuServer.Protocol;

namespace MuServer.ChatServer;

internal static class GapRegressionSelfTest
{
    public static void Run()
    {
        VerifyServiceDefaultsAndCaptureKeepAlive();
        VerifyClientSendQueue();
        VerifyClientSendFailureLog();
        VerifyDegradedStateSynthesis();
        VerifyLogAndDump();
        VerifyCaptureTokenRedaction();
        VerifyAdministration();
        VerifyShutdownDisposesSessions().GetAwaiter().GetResult();
        VerifyRunForMillisecondsArgument();
        VerifyStrictFraming();
        VerifyIniEncodingAndWarnings();
        VerifyDesxInnerSizePlaceholder();
        VerifyCreationFailures();
        VerifyOneShotReinviteAndPendingBounds();
        VerifyPrimaryNameSnapshot();
        VerifyDualA0ResponseAttempts().GetAwaiter().GetResult();
        VerifyInvitationSendFailureKeepsTicket().GetAwaiter().GetResult();
        VerifyInvitationAuthTableFullLogsNativeLine().GetAwaiter().GetResult();
        VerifyUpstreamHandlerFaultKeepsLink().GetAwaiter().GetResult();
        VerifyChatLengthClampDoesNotThrow();
        VerifyC4AuthenticationLeg();
        VerifyChatHeaderTolerance();
        VerifyMonitorPumpSurvivesTickFault().GetAwaiter().GetResult();
        VerifyStatusRoomView();
        VerifyStatusRoomSnapshotThrottle();
        VerifyStatusWriteDedupe();
        VerifyNativeTableLogLines();
        VerifyJoinLogFamily();
        VerifyRoomOverflowLogLine();
        VerifyLongHeaderChatLog();
        VerifyTicketExpiryWindow();
        VerifyReinviteSlotSpentDoesNotFallThrough();
        VerifyClientSlotAllocation();
        VerifyLongHeaderSizeErrorHeadByte();
        VerifyRegistrationPortTruncatesLikeNative();
        VerifyCrashDumpWritesOncePerProcess();
        // Report C8 (2026-10-29) fixes.
        VerifyControlIpGateSemantics();
        VerifyTicketOutOfRangeIsConsumed();
        VerifyInvitationBranchLogValues();
        VerifyCreateRoomLogOrder();
        VerifyLegacyMainLogStaysAscii();
        VerifyLegacyMainLogAsciiGuard();
        VerifyDecoderOverflowIsRecorded();
        VerifyIpControlLineIsolation();
        VerifyLongHeaderIpAuthorization();
        // Report C9 (2026-10-30) fixes.
        VerifyPortArgumentStrictness();
        VerifyConfigurationSurfaceParity();
        Console.WriteLine("GAP-REGRESSION PASSED: service defaults, capture keepalive/token redaction, strict headers, short-size wait, undersized-chat drop, A0 failure fields/dual sends, invite send failure, one-shot A2, 150B pending, primary slot snapshot, case-sensitive names, over-long chat length clamp, C4 authentication leg, C2/C4 chat header tolerance, monitor pump survival with degraded marker, per-pump degraded synthesis, status room view + snapshot throttle, status write dedupe + segment caches (低-8), native table log lines, CSRoomJoinUser log family, [30,40)s ticket window, A2 slot-one spent no fall-through, 0..9999 client slot pool, ordered per-session send queue with native Type 2/4 overflow, packet-directory set, one-record clear, admission counters, ini encodings + native prefix semantics + range warnings, DESX 0xFF placeholder, scan-memory dump type, filter return codes, crash-dump dedup latch, long-head size-error head byte (+3), native registration port truncation, ControlIPActive=0 rewrite deny-all gate, consumed out-of-range ticket replay, invitation branch values (-1/out-of-range), A0 create-line order, ASCII-only legacy LOG literals, decoder backlog-overflow record, auth-table-full 172 line + handler-fault link retention (低-10), per-line ip-control isolation, long-header 0x50 authorization, shipped ini/template parity + license keys + wrap warning, ControlIPActive exact-1 gate matrix (C9-01), ChatServerPortTCP WORD truncation (C9-02), --port argument strictness (C9-04), standalone-delivery ini key fixture (C9-03).");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Gap regression: " + message);
    }

    private static void VerifyServiceDefaultsAndCaptureKeepAlive()
    {
        ChatServerOptions options = ChatServerOptions.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ini"));
        Check(!options.CaptureOnly && options.EnableUpstreamConnections && !options.EnforceIpConnectionLimit,
            "missing INI must start normal service without NAT cap");
        string iniPath = Path.Combine(AppContext.BaseDirectory, "ChatServer.ini");
        ChatServerOptions shipped = ChatServerOptions.Load(iniPath);
        Check(File.Exists(iniPath) && !shipped.CaptureOnly && shipped.EnableUpstreamConnections,
            "shipped INI disabled the service");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var session = new ClientSession(0, accepted, 0x2400);
        session.RequestedRoom = 0;
        session.LastKeepAliveUtc = DateTime.UtcNow.AddMinutes(-1);
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "ChatGapTests", Guid.NewGuid().ToString("N")));
        new PacketInspector(log).InspectAsync(session, new MuPacketFrame(MuPacketHeader.ShortPlain, 3, 3, 5, [0xC1, 3, 5]))
            .GetAwaiter().GetResult();
        Check(session.LastKeepAliveUtc > DateTime.UtcNow.AddSeconds(-1), "capture keepalive did not refresh");
    }

    private static void VerifyClientSendQueue()
    {
        // Report #31 A-05/A-08. The session used to serialize WriteAsync behind a
        // SemaphoreSlim, which excludes but does not order: a 1s-pump pending-chat
        // delivery could overtake a newer broadcast from the receive thread. It is now
        // a single-reader queue, and the overflow surface is the native one.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new TcpClient();
        peer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var session = new ClientSession(7, accepted, 0x2400);
        var overflows = new List<(int Type, int Size)>();
        session.SendOverflow = (type, size) => overflows.Add((type, size));

        // Order: three distinguishable frames must leave in submission order.
        session.SendAsync(new byte[] { 0xC1, 0x03, 0xAA }, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        session.SendAsync(new byte[] { 0xC1, 0x03, 0xBB }, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        session.SendAsync(new byte[] { 0xC1, 0x03, 0xCC }, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        byte[] observed = new byte[9];
        peer.GetStream().ReadExactly(observed);
        Check(observed[2] == 0xAA && observed[5] == 0xBB && observed[8] == 0xCC,
            "queued sends left the session out of order");

        // Native sub_140015240: >= 9216 bytes logs Type 4, drops the frame and KEEPS
        // the socket; a pending buffer above 0x40000 logs Type 2 and closes it.
        session.SendAsync(new byte[ClientSession.MaximumFrameSize], CancellationToken.None)
            .AsTask().GetAwaiter().GetResult();
        Check(overflows.Count == 1 && overflows[0].Type == 4 &&
              overflows[0].Size == ClientSession.MaximumFrameSize,
            "an oversized frame did not report the native Type 4 overflow");
        Check(!session.Disposed, "the native Type 4 branch must keep the connection");

        // Shrink both buffers so the pump blocks quickly and the queue is what grows.
        // Each chunk must stay below ClientSession.MaximumFrameSize, otherwise every
        // enqueue takes the native Type 4 branch and nothing is ever queued.
        accepted.SendBufferSize = 4096;
        peer.ReceiveBufferSize = 4096;
        byte[] chunk = new byte[8192];
        for (int index = 0; index < 1024 && overflows.All(entry => entry.Type != 2); index++)
        {
            session.SendAsync(chunk, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }

        Check(overflows.Any(entry => entry.Type == 2 && entry.Size > ClientSession.MaximumQueuedSendBytes),
            "a pending queue above 256KB did not report the native Type 2 overflow");
        for (int attempt = 0; attempt < 100 && !session.Faulted; attempt++)
        {
            Thread.Sleep(20);
        }

        Check(session.Faulted && !session.Client.Client.Connected,
            "the native Type 2 branch must close the session's socket");
    }

    private static void VerifyLogAndDump()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapLog", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory, legacyFormat: true))
        {
            log.Info("legacy-test");
            log.Info("raw=\u00D6\u00D0");
            log.Packet("disabled");
        }
        byte[] bytes = File.ReadAllBytes(Directory.GetFiles(Path.Combine(directory, "LOG"))[0]);
        Check(bytes.Length > 10 && bytes[^2] == 13 && bytes[^1] == 10 && bytes[8] == 32 &&
            !System.Text.Encoding.ASCII.GetString(bytes).Contains("[INFO]"), "legacy LOG layout/CRLF changed");
        Check(bytes.AsSpan().IndexOf(new byte[] { 0xD6, 0xD0 }) >= 0,
            "legacy LOG did not preserve raw protocol bytes");
        // CHAT2-F-06: native creates LOG\ and MESSAGE_LOG\ only. An empty PACKET_LOG\ (no
        // writer while the opt-in is off) or BANNED_IP\ (no writer at all) advertises a
        // surface the server does not have.
        Check(!Directory.Exists(Path.Combine(directory, "PACKET_LOG")),
            "PACKET_LOG created while packet logging is disabled");
        Check(!Directory.Exists(Path.Combine(directory, "BANNED_IP")),
            "BANNED_IP created although nothing writes to it");
        string packetDirectory = Path.Combine(Path.GetTempPath(), "ChatGapPacketLog", Guid.NewGuid().ToString("N"));
        using (var packetLog = new ServerLog(packetDirectory, enablePacketLog: true))
        {
            packetLog.Packet("packet-line");
        }
        string[] packetFiles = Directory.GetFiles(Path.Combine(packetDirectory, "PACKET_LOG"));
        Check(packetFiles.Length == 1 && File.ReadAllText(packetFiles[0]).Contains("packet-line"),
            "packet log opt-in neither created nor wrote PACKET_LOG");
        if (OperatingSystem.IsWindows())
        {
            // CHAT2-F-10 / K3-22: sub_14000CCF0 dumps with
            // MiniDumpScanMemory|MiniDumpWithIndirectlyReferencedMemory, not MiniDumpNormal.
            // On this Windows the stream directory is identical for both types (dbghelp
            // already writes a memory info list for MiniDumpNormal), so the observable
            // difference is the scanned memory the native type pulls into the dump.
            Check(CrashDump.NativeDumpType == 0x50, "minidump type drifted from sub_14000CCF0");
            string? dump = CrashDump.TryWrite(Path.Combine(directory, "dumps"));
            Check(dump is not null && File.ReadAllBytes(dump).AsSpan(0, 4).SequenceEqual("MDMP"u8),
                "Windows minidump smoke test failed");
            string probePath = WriteProbeDump();
            Check(dump is not null && new FileInfo(dump).Length > new FileInfo(probePath).Length,
                "scan-memory dump is not larger than the MiniDumpNormal snapshot, so the type is not applied");

            // Report #29 (swapped filter constants): Win32 EXCEPTION_EXECUTE_HANDLER
            // is 1 and EXCEPTION_CONTINUE_SEARCH is 0. A successful native-filter write
            // must STOP the search (1); only a failed write keeps searching (0).
            var crashType = typeof(CrashDump);
            const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;
            int continueSearch = (int)crashType.GetField("ExceptionContinueSearch", privateStatic)!.GetRawConstantValue()!;
            int executeHandler = (int)crashType.GetField("ExceptionExecuteHandler", privateStatic)!.GetRawConstantValue()!;
            Check(continueSearch == 0 && executeHandler == 1,
                "the unhandled-exception filter return codes are swapped against Win32");
            crashType.GetField("_filterDirectory", privateStatic)!.SetValue(null, Path.Combine(directory, "dumps"));
            // 2026-10-28 去重 latch（双写消解）：上面的直写已把 latch 置位；本条契约检查
            // 模拟的是「filter 自己这一腿写成功 ⇒ 返回 1」，先归零再调。
            crashType.GetField("_dumpWritten", privateStatic)!.SetValue(null, 0);
            var filter = crashType.GetMethod("OnNativeUnhandledException", privateStatic)!;
            Check((int)filter.Invoke(null, [IntPtr.Zero])! == 1,
                "a successful dump write must return EXCEPTION_EXECUTE_HANDLER (1)");
        }
    }

    private static string WriteProbeDump()
    {
        string path = Path.Combine(Path.GetTempPath(), "ChatGapDumpProbe", Guid.NewGuid().ToString("N") + ".dmp");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var writeDump = typeof(CrashDump).GetMethod("MiniDumpWriteDump",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        bool ok = (bool)writeDump.Invoke(null,
            [process.Handle, (uint)process.Id, stream.SafeFileHandle, 0u, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero])!;
        Check(ok, "probe minidump write failed");
        return path;
    }

    private static void VerifyCaptureTokenRedaction()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapToken", Guid.NewGuid().ToString("N"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var session = new ClientSession(0, accepted, 0x2400);
        using (var log = new ServerLog(directory))
        {
            byte[] raw = ChatProtocol.BuildAuthenticationRequest(0, 123456);
            var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0, raw);
            new PacketInspector(log).InspectAsync(session, frame).GetAwaiter().GetResult();
        }
        Check(session.RequestedName is not null && !session.RequestedName.Contains("123456", StringComparison.Ordinal),
            "capture token leaked into RequestedName");
        string text = File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "LOG"))[0]);
        Check(!text.Contains("123456", StringComparison.Ordinal), "capture token leaked into LOG");
    }

    private static void VerifyAdministration()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapAdmin", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, Path.Combine(directory, "status.json"));
        var access = (IpAccessManager)typeof(ChatServerHost).GetField("_ipAccess", flags)!.GetValue(host)!;
        void RunCommands(string commands)
        {
            File.WriteAllText(Path.Combine(directory, "ip-control.request"), commands);
            typeof(ChatServerHost).GetMethod("ProcessIpControlRequest", flags)!.Invoke(host, null);
        }

        access.Allow(IPAddress.Loopback, "fixture");
        access.Revoke(IPAddress.Loopback);
        DateTime insertedUtc = access.Snapshot()[0].UpdatedUtc;
        RunCommands("allow 127.0.0.1");
        Check(access.IsAllowed(IPAddress.Loopback), "file command could not restore revoked IP");
        IpAccessEntry restored = access.Snapshot()[0];
        // CHAT2-G-06: the native allow verb sets Status and the Tick field, is not an
        // authorization, and never rewrites the record creation time.
        Check(restored.AuthorizationCount == 1, "manual allow counted as an issued authorization");
        Check(restored.LastActivityUtc is not null, "manual allow did not refresh the native Tick field");
        Check(restored.UpdatedUtc == insertedUtc, "manual allow rewrote the record creation time");
        // CHAT2-G-03: ConetCnt counts admitted connections, not authorizations.
        access.TouchAccepted(IPAddress.Loopback);
        access.TouchAccepted(IPAddress.Loopback);
        Check(access.Snapshot()[0].ConnectCount == 2, "admitted connections were not counted");
        access.TouchAccepted(IPAddress.Parse("192.0.2.9"));
        Check(!access.Snapshot().Any(entry => entry.Address.Equals(IPAddress.Parse("192.0.2.9"))),
            "counting an admitted connection invented a record");
        typeof(ChatServerHost).GetMethod("WriteStatus", flags)!.Invoke(host, ["running"]);
        using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "status.json"))))
        {
            System.Text.Json.JsonElement entry = json.RootElement.GetProperty("ipAccess")[0];
            Check(entry.GetProperty("address").GetString() == "127.0.0.1", "status did not expose IP table");
            Check(entry.GetProperty("ConnectCount").GetInt32() == 2 &&
                  entry.GetProperty("AuthorizationCount").GetInt32() == 1 &&
                  entry.GetProperty("LastActivityUtc").GetDateTime() > DateTime.MinValue,
                "status did not separate the connection count from the authorization count");
        }

        // CHAT2-G-06 again: allowing an address that never produced a 0x50 is ignored.
        RunCommands("allow 203.0.113.77");
        Check(!access.Snapshot().Any(entry => entry.Address.Equals(IPAddress.Parse("203.0.113.77"))),
            "manual allow invented an authorization record");
        // CHAT2-F-12: the manual clear verb removes one record; a bare clear must not
        // turn the whole table off, which would lock every new client out.
        RunCommands("clear 127.0.0.1\nclear");
        Check(access.Snapshot().Count == 0, "clear <ip> did not remove the single record");
        access.Allow(IPAddress.Parse("198.51.100.4"), "fixture");
        RunCommands("clear");
        Check(access.Snapshot().Count == 1, "bare clear still wiped the whole table");
        RunCommands("clear-all");
        Check(access.Snapshot().Count == 0, "clear-all did not wipe the table");

        // C7-11: a batch that fails after the claim rename used to be abandoned as
        // ip-control.request.processing - no tick looks at that name again, so the
        // commands were lost for good. The batch is now restored for the next tick.
        var noisy = IPAddress.Parse("198.51.100.9");
        access.Allow(noisy, "fixture");
        access.Revoke(noisy);
        string requestPath = Path.Combine(directory, "ip-control.request");
        File.WriteAllText(requestPath, "allow 198.51.100.9");
        host.ThrowInNextIpControlForTest = new IOException("ip-control-fault-test");
        typeof(ChatServerHost).GetMethod("ProcessIpControlRequest", flags)!.Invoke(host, null);
        Check(File.Exists(requestPath) && !File.Exists(requestPath + ".processing"),
            "a failed claimed batch was neither restored nor cleaned up (orphan left behind)");
        Check(!access.IsAllowed(noisy), "a batch that failed before reading was applied anyway");
        typeof(ChatServerHost).GetMethod("ProcessIpControlRequest", flags)!.Invoke(host, null);
        Check(access.IsAllowed(noisy), "the restored batch was not applied on the next tick");
        Check(!File.Exists(requestPath) && !File.Exists(requestPath + ".processing"),
            "a processed batch left request files behind");
    }

    private static async Task VerifyShutdownDisposesSessions()
    {
        // CHAT2-C7-09: both shutdown paths called session.Client.Dispose(), so every
        // live session's send CTS and queue writer outlived the stop. They now go
        // through ClientSession.Dispose().
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapShutdown", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new TcpClient();
        peer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var session = new ClientSession(5, accepted, 0x2400);
        var clients = (ConcurrentDictionary<int, ClientSession>)typeof(ChatServerHost)
            .GetField("_clients", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
        clients[5] = session;

        await host.DisposeAsync().ConfigureAwait(false);
        Check(session.Disposed, "the shutdown path closed the socket but never disposed the session");
    }

    private static void VerifyRunForMillisecondsArgument()
    {
        // CHAT2-C7-10: a present flag whose value cannot be parsed installed no
        // timeout at all - the server ran forever while CI believed it was bounded.
        Check(Program.Main(["--run-for-ms"]).GetAwaiter().GetResult() == 2,
            "a bare --run-for-ms must exit with the usage error code");
        Check(Program.Main(["--run-for-ms", "soon"]).GetAwaiter().GetResult() == 2,
            "a non-numeric --run-for-ms must exit with the usage error code");
    }

    private static void VerifyStrictFraming()
    {
        foreach (byte invalid in new byte[] { 0x38, 0x99, 0 })
        {
            var decoder = new ChatPacketStreamDecoder();
            decoder.Append([invalid, 0xC1, 3, 5]);
            bool rejected = false;
            try { decoder.TryRead(out _); } catch (InvalidDataException) { rejected = true; }
            Check(rejected && decoder.InvalidHeaderRejected, "invalid header accepted or garbage skipped");
            // Report #31 A-01: the native line carries the offending header byte.
            Check(decoder.LastInvalidHeader == invalid, "the rejected header byte was not preserved for the native log line");
        }
        var shortDecoder = new ChatPacketStreamDecoder(waitOnShortSize: true);
        shortDecoder.Append([0xC1, 2, 5]);
        Check(!shortDecoder.TryRead(out _) && shortDecoder.BufferedBytes == 3 && !shortDecoder.InvalidHeaderRejected,
            "short frame must remain buffered without header punishment");
        var large = new ChatPacketStreamDecoder();
        large.Append([0xC2, 0x24, 1]);
        bool oversized = false;
        try { large.TryRead(out _); } catch (InvalidDataException) { oversized = true; }
        Check(oversized && !large.InvalidHeaderRejected, "size violation classified as invalid header");
        // CHAT2-H-10: native sub_140014870.c:40 rejects only size < 3 for every
        // header type, so a long header declaring exactly 3 is consumed and
        // dispatched; waiting for the 4-byte header size used to钉死 the
        // receive pipeline of that connection.
        var size3 = new ChatPacketStreamDecoder(waitOnShortSize: true);
        size3.Append([0xC2, 0x00, 0x03]);
        Check(size3.TryRead(out MuPacketFrame? size3Frame) && size3Frame is { Size: 3 } &&
              size3.BufferedBytes == 0 && !size3.InvalidHeaderRejected,
            "C2 size 3 must dispatch instead of stalling the pipeline");
        var size2 = new ChatPacketStreamDecoder(waitOnShortSize: true);
        size2.Append([0xC2, 0x00, 0x02]);
        Check(!size2.TryRead(out _) && size2.BufferedBytes == 3,
            "C2 size 2 must stay buffered below the native minimum of 3");
        // CHAT2-H-12: one recorded rejection is handed out exactly once, because both the
        // waiting leg and the throwing leg can see it.
        var reported = new ChatPacketStreamDecoder(waitOnShortSize: true);
        reported.Append([0xC1, 2, 5]);
        reported.TryRead(out _);
        Check(reported.TryTakeSizeRejection(out byte rejectedHeader, out int rejectedSize,
                  out byte rejectedHead, out bool tooSmall) &&
              rejectedHeader == 0xC1 && rejectedSize == 2 && rejectedHead == 5 && !tooSmall,
            "short-size rejection not handed to the caller in native field order");
        Check(!reported.TryTakeSizeRejection(out _, out _, out _, out _),
            "one size rejection reported twice");
        var oversizeReport = new ChatPacketStreamDecoder();
        oversizeReport.Append([0xC2, 0x24, 1]);
        try { oversizeReport.TryRead(out _); } catch (InvalidDataException) { }
        Check(oversizeReport.TryTakeSizeRejection(out _, out int overSize, out _, out bool tooLarge) &&
              tooLarge && overSize == 9217, "oversize rejection not classified as native [2]");
    }

    private static void VerifyIniEncodingAndWarnings()
    {
        // CHAT2-L-04: the original distribution ships ChatServer.ini as UTF-16 with a BOM,
        // which GetPrivateProfileString reads. The plain UTF-8 reader found no key at all
        // and the server then ran on defaults without a word.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapIni", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        const string body = "[ChatServerInfo]\r\n" +
            "DataServerAddress = 10.0.0.1\r\n" +
            "DataServerPort = 55961 ; upstream on a non-default port\r\n" +
            "JoinServerAddress = \"10.0.0.2\"\r\n" +
            "JoinServerPort = 55970\r\n" +
            "ChatServerPort = 55906\r\n" +
            "ChatServerPortTCP = 55981\r\n" +
            "MaxPacketPerSecond = 7\r\n" +
            "ControlIPActive = 1\r\n";
        foreach ((Encoding encoding, string suffix) in new (Encoding, string)[]
                 {
                     (new UnicodeEncoding(false, true), "utf16le"),
                     (new UnicodeEncoding(true, true), "utf16be"),
                     (new UTF8Encoding(true), "utf8bom"),
                     (new UTF8Encoding(false), "utf8"),
                 })
        {
            string path = Path.Combine(directory, $"ChatServer-{suffix}.ini");
            File.WriteAllText(path, body, encoding);
            ChatServerOptions loaded = ChatServerOptions.Load(path);
            Check(loaded.DataServerAddress == "10.0.0.1" && loaded.ListenPort == 55981 &&
                  loaded.MaxPacketPerSecond == 7 && loaded.ControlIpActive,
              $"keys lost through the {suffix} encoding");
            Check(loaded.JoinServerAddress == "10.0.0.2", $"quotes kept inside the {suffix} value");
            Check(loaded.DataServerPort == 55961, $"inline comment kept inside the {suffix} value");
            Check(loaded.Warnings.Count == 0, $"{suffix} ini with the full native key set warned");
        }

        string partial = Path.Combine(directory, "ChatServer-partial.ini");
        File.WriteAllText(partial, "[ChatServerInfo]\r\nChatServerPortTCP = 55980\r\n");
        ChatServerOptions sparse = ChatServerOptions.Load(partial);
        Check(sparse.Warnings.Any(text => text.Contains("DataServerPort", StringComparison.Ordinal)) &&
              sparse.Warnings.Any(text => text.Contains("ControlIPActive", StringComparison.Ordinal)),
            "missing native keys stayed silent");
        Check(!sparse.Warnings.Any(text => text.Contains("ChatServerPortTCP", StringComparison.Ordinal)),
            "a present key was warned about");
        ChatServerOptions absent = ChatServerOptions.Load(Path.Combine(directory, "missing.ini"));
        Check(absent.Warnings.Any(text => text.Contains("no key could be read", StringComparison.Ordinal)),
            "an unreadable ini produced no warning");

        // Report #29 (ini non-numeric direction): GetPrivateProfileIntA parses the
        // leading decimal prefix; a present-but-non-numeric value is 0, never the
        // built-in default. "ControlIPActive = true" must therefore DISABLE the gate
        // like the native, not reject every connection.
        string footgun = Path.Combine(directory, "ChatServer-footgun.ini");
        File.WriteAllText(footgun, "[ChatServerInfo]\r\n" +
            "ControlIPActive = true\r\n" +
            "MaxPacketPerSecond = 12x\r\n" +
            "DataServerPort = port\r\n");
        ChatServerOptions native = ChatServerOptions.Load(footgun);
        Check(!native.ControlIpActive, "ControlIPActive = true must parse as 0 (disabled) like GetPrivateProfileIntA");
        Check(native.MaxPacketPerSecond == 12, "MaxPacketPerSecond = 12x must parse the leading 12");
        Check(native.DataServerPort == 0, "DataServerPort = port must parse as 0, not the 55960 default");
        Check(!native.Warnings.Any(text => text.Contains("MaxPacketPerSecond", StringComparison.Ordinal)),
            "an in-range parsed value does not warn");

        // Out-of-range values now pass through with a warning instead of a silent clamp.
        string extremes = Path.Combine(directory, "ChatServer-extremes.ini");
        File.WriteAllText(extremes, "[ChatServerInfo]\r\n" +
            "MaxPacketPerSecond = 0\r\n" +
            "MaxIpConnection = 99999\r\n" +
            "UpstreamRegistrationId = 300\r\n");
        ChatServerOptions raw = ChatServerOptions.Load(extremes);
        Check(raw.MaxPacketPerSecond == 0 && raw.MaxIpConnection == 99999 && raw.UpstreamRegistrationId == (byte)(300 & 0xFF),
            "out-of-range values are used as-is (native never clamps), registration id truncates to its low byte");
        Check(raw.Warnings.Any(text => text.Contains("MaxPacketPerSecond=0", StringComparison.Ordinal)) &&
              raw.Warnings.Any(text => text.Contains("MaxIpConnection=99999", StringComparison.Ordinal)) &&
              raw.Warnings.Any(text => text.Contains("UpstreamRegistrationId=300", StringComparison.Ordinal)),
            "out-of-range values must warn");
    }

    private static void VerifyDesxInnerSizePlaceholder()
    {
        // CHAT2-H-15: sub_140015240.c:29-46 overwrites the inner size byte with 0xFF
        // before encrypting (a3[1] for C1, a3[2] for C2); the receiver rebuilds the
        // header, so only a byte-level A/B capture can see the difference.
        byte[] shortPlain = [0xC1, 0x09, 0x04, 0x07, 0x61, 0x62, 0x63, 0x64, 0x65];
        byte[] wrappedShort = ChatDesx.WrapClientFrame(shortPlain);
        Check(DecryptBlocksForProbe(wrappedShort, 2)[0] == 0xFF,
            "C3 inner size placeholder is not the native 0xFF");

        var plainLong = new byte[30];
        plainLong[0] = 0xC2;
        plainLong[1] = 0;
        plainLong[2] = (byte)plainLong.Length;
        plainLong[3] = 0x02;
        for (int index = 4; index < plainLong.Length; index++)
        {
            plainLong[index] = (byte)(0x40 + index);
        }

        byte[] wrappedLong = ChatDesx.WrapClientFrame(plainLong);
        Check(DecryptBlocksForProbe(wrappedLong, 3)[0] == 0xFF,
            "C4 inner size placeholder is not the native 0xFF");
        var wire = new MuPacketFrame(
            MuPacketHeader.LongEncrypted, wrappedLong.Length, 4, wrappedLong[3], wrappedLong);
        Check(ChatDesx.TryUnwrap(wire, out MuPacketFrame? unwrapped) && unwrapped is not null &&
              unwrapped.Raw.AsSpan(3, plainLong.Length - 3).SequenceEqual(plainLong.AsSpan(3)),
            "0xFF placeholder broke the unwrap round trip");
    }

    private static byte[] DecryptBlocksForProbe(byte[] wire, int ciphertextOffset)
    {
        int bodyLength = wire.Length - ciphertextOffset - 1;
        byte[] decrypted = ChatDesx.DecryptBlocks(wire.AsSpan(ciphertextOffset, bodyLength));
        return decrypted;
    }

    private static Dictionary<uint, AuthenticationGrant> Grants(ChatRoomRegistry rooms) =>
        (Dictionary<uint, AuthenticationGrant>)typeof(ChatRoomRegistry).GetField("_grants", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(rooms)!;

    private static async Task VerifyInvitationAuthTableFullLogsNativeLine()
    {
        // 低-10: AuthTableFullException flows through the same InvalidOperationException
        // dispatch as a failed ticket allocation (report #31 A-16), so the A1 leg must
        // log the native "There are no tickets." line (DSProtocol.cpp 172) instead of
        // falling through to the generic "packet handler rejected" catch.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapAuthFull", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory))
        {
            var host = new ChatServerHost(
                new ChatServerOptions { CaptureOnly = false, EnableUpstreamConnections = false }, log);
            var rooms = (ChatRoomRegistry)typeof(ChatServerHost)
                .GetField("_rooms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            ushort roomId = rooms.CreateRoom();
            FillGrants(rooms, 5000);
            await using var upstream = new UpstreamConnection(
                "TestUpstream", "127.0.0.1", 1, 55906, 1, log, (_, _) => ValueTask.CompletedTask);
            var method = typeof(ChatServerHost).GetMethod(
                "HandleUpstreamPacketAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            byte[] raw = BuildA1Frame(roomId, "Carol");
            var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0xA1, raw);
            await ((ValueTask)method.Invoke(host, [upstream, frame])!).ConfigureAwait(false);
        }

        string text = File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "LOG"))[0]);
        Check(text.Contains("[DCRoomInvitationReq] There are no tickets. ", StringComparison.Ordinal) &&
              text.Contains("DSProtocol.cpp 172", StringComparison.Ordinal),
            "a full auth table did not log the native no-tickets invitation line");
        Check(!text.Contains("packet handler rejected", StringComparison.Ordinal),
            "the full-auth-table invitation fell through to the generic upstream catch");
    }

    private static async Task VerifyUpstreamHandlerFaultKeepsLink()
    {
        // 低-10: a handler fault is an ops surface, not a wire error. The native
        // dispatch (sub_14000BF20) has no handler-failure concept - its default branch
        // simply returns and sub_140009C70 only closes the link for wire errors - so
        // the generic catch logs the rejected head and KEEPS the link.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapHandlerFault", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        byte delivered;
        using (var log = new ServerLog(directory))
        {
            var secondFrame = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var upstream = new UpstreamConnection(
                "FaultDS", "127.0.0.1", port, 55906, 1, log,
                (_, frame) =>
                {
                    if (frame.HeadCode == 0x0A)
                    {
                        throw new InvalidOperationException("handler-fault-test");
                    }

                    secondFrame.TrySetResult(frame.HeadCode);
                    return ValueTask.CompletedTask;
                });
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task upstreamTask = upstream.RunAsync(cancellation.Token);
            using TcpClient accepted = await listener.AcceptTcpClientAsync(cancellation.Token).ConfigureAwait(false);
            // The registration bytes stay unread in the fake peer's buffer; only the two
            // inbound frames matter here.
            Stream peer = accepted.GetStream();
            await peer.WriteAsync(new byte[] { 0xC1, 0x03, 0x0A }, cancellation.Token).ConfigureAwait(false);
            await peer.WriteAsync(new byte[] { 0xC1, 0x03, 0x0B }, cancellation.Token).ConfigureAwait(false);

            delivered = await secondFrame.Task
                .WaitAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            try
            {
                await upstreamTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        listener.Stop();
        Check(delivered == 0x0B,
            "the frame after a handler fault never arrived (the generic catch closed the link)");
        // The legacy LOG writer holds the file open; read it after disposal only.
        string text = File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "LOG"))[0]);
        Check(text.Contains("packet handler rejected head=0x0A", StringComparison.Ordinal),
            "a handler fault was not reported on the generic upstream surface");
    }

    private static async Task VerifyDualA0ResponseAttempts()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapA0Send", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory))
        {
            var host = new ChatServerHost(
                new ChatServerOptions { CaptureOnly = false, EnableUpstreamConnections = false }, log);
            await using var upstream = new UpstreamConnection(
                "TestUpstream", "127.0.0.1", 1, 55906, 1, log, (_, _) => ValueTask.CompletedTask);
            var method = typeof(ChatServerHost).GetMethod(
                "HandleUpstreamPacketAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            byte[] raw = BuildA0Frame("Alice", "Bob");
            var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0xA0, raw);
            await ((ValueTask)method.Invoke(host, [upstream, frame])!).ConfigureAwait(false);
        }
        string text = File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "LOG"))[0]);
        Check(CountOccurrences(text, "response send failed") == 2,
            "first A0 response failure stopped the second response attempt");
    }

    private static async Task VerifyInvitationSendFailureKeepsTicket()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapInviteSend", Guid.NewGuid().ToString("N"));
        ChatRoomRegistry rooms;
        using (var log = new ServerLog(directory))
        {
            var host = new ChatServerHost(
                new ChatServerOptions { CaptureOnly = false, EnableUpstreamConnections = false }, log);
            rooms = (ChatRoomRegistry)typeof(ChatServerHost)
                .GetField("_rooms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            var created = rooms.CreateRoomWithGrants("Alice", "Bob");
            await using var upstream = new UpstreamConnection(
                "TestUpstream", "127.0.0.1", 1, 55906, 1, log, (_, _) => ValueTask.CompletedTask);
            var method = typeof(ChatServerHost).GetMethod(
                "HandleUpstreamPacketAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            byte[] raw = BuildA1Frame(created.RoomId, "Carol");
            var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0xA1, raw);
            await ((ValueTask)method.Invoke(host, [upstream, frame])!).ConfigureAwait(false);
        }
        Check(Grants(rooms).Values.Any(grant => grant.Name == "Carol"),
            "invitation send failure revoked the ticket");
    }

    private static byte[] BuildA0Frame(string clientName, string friendName)
    {
        byte[] raw = new byte[32];
        raw[0] = 0xC1;
        raw[1] = 32;
        raw[2] = 0xA0;
        WriteFixedName(raw.AsSpan(3, 10), clientName);
        WriteFixedName(raw.AsSpan(13, 10), friendName);
        raw[23] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(24, 2), 0x120);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(28, 2), 0x121);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(30, 2), 1);
        return raw;
    }

    private static byte[] BuildA1Frame(ushort roomId, string name)
    {
        byte[] raw = new byte[21];
        raw[0] = 0xC1;
        raw[1] = 21;
        raw[2] = 0xA1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(4, 2), roomId);
        WriteFixedName(raw.AsSpan(6, 10), name);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16, 2), 0x120);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18, 2), 1);
        raw[20] = 2;
        return raw;
    }

    private static void WriteFixedName(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = Encoding.Latin1.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static void FillGrants(ChatRoomRegistry rooms, int count)
    {
        var grants = Grants(rooms);
        for (ushort i = 0; i < count; i++)
        {
            uint token = (1500u << 16) + i;
            grants.Add(token, new AuthenticationGrant(i, 4999, "Fixture", token, DateTime.UtcNow.AddHours(1)));
        }
    }

    private static void VerifyCreationFailures()
    {
        var empty = new ChatRoomRegistry();
        var e = empty.CreateRoomForUpstream("", "Bob");
        Check(e.ClientSuccess && e.FriendSuccess && e.RoomId == 0 && e.Client.Token == 0 && e.Friend.Token == 0 && empty.RoomCount == 0,
            "empty-name native initialized outcome changed");
        var full = new ChatRoomRegistry();
        FillGrants(full, 5000);
        var f = full.CreateRoomForUpstream("Alice", "Bob");
        Check(!f.ClientSuccess && f.FriendSuccess && f.Client.Token == uint.MaxValue && f.Friend.Token == 0,
            "first AuthAdd failure must leave second initialized value intact");
        var one = new ChatRoomRegistry();
        FillGrants(one, 4999);
        var o = one.CreateRoomForUpstream("Alice", "Bob");
        Check(o.ClientSuccess && !o.FriendSuccess && o.Client.AuthSlot == 4999 && o.Friend.Token == uint.MaxValue &&
            !Grants(one).ContainsKey(o.Client.Token) && one.PendingGrantCount == 4999,
            "second AuthAdd failure did not preserve response token while revoking it");
        var roomFull = new ChatRoomRegistry();
        for (int i = 0; i < ChatRoomRegistry.MaximumRooms; i++) roomFull.CreateRoom();
        var r = roomFull.CreateRoomForUpstream("Alice", "Bob");
        Check(r.RoomId == ushort.MaxValue && r.ClientSuccess && r.FriendSuccess && roomFull.PendingGrantCount == 2,
            "room-full must still run both AuthAdd calls");
        byte[] packet = ChatProtocol.BuildAuthenticationResponse(f.ClientSuccess, f.Client, f.Friend, 0x120, 1, 0);
        Check(packet.Length == 44 && packet[3] == 0 && BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(32)) == uint.MaxValue,
            "A0 failure response layout changed");
    }

    private static void VerifyOneShotReinviteAndPendingBounds()
    {
        foreach (int length in new[] { 0, 150, 151 })
        {
            var rooms = new ChatRoomRegistry();
            var c = rooms.CreateRoomWithGrants("Alice", "Bob");
            Check(rooms.TryJoin(c.RoomId, c.Client.Token, 1, out _, out _, out _), "Alice join failed");
            Check(rooms.TryJoin(c.RoomId, c.Friend.Token, 2, out _, out _, out _), "Bob join failed");
            rooms.Leave(2, c.RoomId, c.Friend.Token);
            Check(rooms.TryCreateReinvite(c.RoomId, 0, new byte[length], out AuthenticationGrant? grant), "A2 missing");
            Check((grant!.PendingChat is not null) == (length == 150), "pending boundary must be 1..150 bytes");
            if (length == 0)
            {
                // Expire the ticket without sleeping; native AuthDel cannot reset the A2 state.
                Grants(rooms)[grant.Token] = grant with { ExpiresUtc = DateTime.UtcNow.AddSeconds(-1) };
                rooms.CleanupExpired();
            }
            else rooms.RevokeGrant(grant.Token);
            Check(!rooms.TryCreateReinvite(c.RoomId, 0, [1], out _), "expiry/revoke rearmed one-shot A2");
        }
        var ticks = new ChatRoomRegistry();
        var stale = ticks.CreateRoomWithGrants("A", "B");
        var states = (System.Collections.IDictionary)typeof(ChatRoomRegistry).GetField("_rooms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ticks)!;
        object state = states[stale.RoomId]!;
        state.GetType().GetProperty("LastActivityUtc")!.SetValue(state, DateTime.UtcNow.AddSeconds(-11));
        Check(ticks.TryJoin(stale.RoomId, stale.Client.Token, 1, out _, out _, out _), "room swept outside timer");
        ticks.Leave(1, stale.RoomId, stale.Client.Token);
        ticks.CleanupExpired();
        Check(!ticks.RoomExists(stale.RoomId), "join refreshed room age");
        var names = new ChatRoomRegistry();
        var first = names.CreateRoomWithGrants("knight", "Bob");
        names.TryJoin(first.RoomId, first.Client.Token, 1, out _, out _, out _);
        var upper = names.Register(first.RoomId, "Knight");
        Check(names.TryJoin(first.RoomId, upper.Token, 2, out _, out _, out _), "case-distinct invitation rejected");
    }

    private static void VerifyPrimaryNameSnapshot()
    {
        var rooms = new ChatRoomRegistry();
        var created = rooms.CreateRoomWithGrants("Alice", "Dora");
        Check(rooms.TryJoin(created.RoomId, created.Client.Token, 101, out JoinResult? alice, out _, out _) &&
              alice!.JoinedMember.Index == 0,
            "snapshot Alice did not take slot 0");
        Check(rooms.TryJoin(created.RoomId, created.Friend.Token, 102, out JoinResult? dora, out _, out _) &&
              dora!.JoinedMember.Index == 1,
            "snapshot Dora did not take slot 1");
        rooms.Leave(101, created.RoomId, created.Client.Token);

        AuthenticationGrant bob = rooms.Register(created.RoomId, "Bob");
        Check(rooms.TryJoin(created.RoomId, bob.Token, 103, out JoinResult? bobJoin, out _, out _) &&
              bobJoin!.JoinedMember.Index == 0,
            "Bob did not take the free slot 0");
        rooms.Leave(103, created.RoomId, bob.Token);

        Check(rooms.TryCreateReinvite(created.RoomId, 1, [0xAA], out AuthenticationGrant? first) &&
              first!.Name == "Alice",
            "primary slot-0 snapshot was overwritten by replacement member Bob");
        rooms.RevokeGrant(first!.Token);

        AuthenticationGrant carol = rooms.Register(created.RoomId, "Carol");
        Check(rooms.TryJoin(created.RoomId, carol.Token, 104, out JoinResult? carolJoin, out _, out _) &&
              carolJoin!.JoinedMember.Index == 0,
            "Carol did not take slot 0");
        rooms.Leave(104, created.RoomId, carol.Token);

        Check(rooms.TryCreateReinvite(created.RoomId, 1, [], out AuthenticationGrant? second) &&
              second!.Name == "Carol",
            "state 2 did not allow the primary slot-0 snapshot to be replaced");
    }

    private static void VerifyChatLengthClampDoesNotThrow()
    {
        // CHAT2-I-23: native sub_14000A660.c:68-73 broadcasts the received
        // frame as-is (a1[3] = sender index) and keeps the connection even
        // when the declared length byte exceeds the remainder; the old
        // InvalidDataException dropped the sender.
        byte[] oversized = [0xC1, 0x08, 0x04, 0x00, 0x64, 0xAA, 0xBB, 0xCC];
        var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, oversized.Length, 3, 0x04, oversized);
        byte[] forwarded = ChatProtocol.ForwardChatMessage(frame, 3)!;
        Check(forwarded.Length == 8 && forwarded[3] == 3 && forwarded[4] == 0x64 &&
              forwarded.AsSpan(5).SequenceEqual(oversized.AsSpan(5)),
            "over-long declared length was not forwarded byte-for-byte");
        Check(ChatProtocol.ReadChatMessage(frame).Length == 3,
            "chat reader did not clamp the declared length to the remainder");
        byte[] tiny = [0xC1, 0x04, 0x04, 0x02];
        var tinyFrame = new MuPacketFrame(MuPacketHeader.ShortPlain, 4, 3, 0x04, tiny);
        byte[] tinyForward = ChatProtocol.ForwardChatMessage(tinyFrame, 1)!;
        Check(tinyForward.Length == 4 && tinyForward[3] == 1,
            "4-byte chat frame without a length byte was rejected");
        byte[] undersized = [0xC1, 0x03, 0x04];
        var undersizedFrame = new MuPacketFrame(MuPacketHeader.ShortPlain, 3, 3, 0x04, undersized);
        Check(ChatProtocol.ForwardChatMessage(undersizedFrame, 1) is null,
            "3-byte chat frame must be dropped (null), not thrown - the native keeps the connection (CHAT2-I-23 residue)");
    }

    private static void VerifyC4AuthenticationLeg()
    {
        // CHAT2-H-04: a C4 frame reconstructs a C2 (sub_140014870.c:119-121)
        // and the native join handler (sub_14000AC20) reads +4/+6 absolutely,
        // so the long-header leg must authenticate like the C1 leg.
        byte[] plain = new byte[16];
        plain[0] = 0xC2;
        plain[1] = 0;
        plain[2] = 16;
        plain[3] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(4, 2), 0x1234);
        WriteFixedName(plain.AsSpan(6, 10), "987654321");
        ChatProtocol.Xor3(plain.AsSpan(6, 10));
        byte[] c4 = ChatDesx.WrapClientFrame(plain);
        Check(c4[0] == 0xC4, "long client frame did not wrap into C4");
        var wire = new MuPacketFrame(MuPacketHeader.LongEncrypted, c4.Length, 3, c4[2], c4);
        Check(ChatDesx.TryUnwrap(wire, out MuPacketFrame? unwrapped) && unwrapped is not null,
            "C4 authentication frame did not unwrap");
        Check(unwrapped!.Header == MuPacketHeader.LongPlain && unwrapped.HeadCode == 0x00 &&
              unwrapped.Raw.Length >= 16,
            "unwrapped C4 frame is not the reconstructed C2");
        Check(ChatProtocol.TryReadAuthentication(unwrapped, out ushort roomId, out uint token) &&
              roomId == 0x1234 && token == 987654321,
            "C4 (reconstructed C2) authentication leg was rejected");
        byte[] c1 = ChatProtocol.BuildAuthenticationRequest(0x1234, 987654321);
        var c1Frame = new MuPacketFrame(MuPacketHeader.ShortPlain, c1.Length, 3, 0x00, c1);
        Check(ChatProtocol.TryReadAuthentication(c1Frame, out ushort c1Room, out uint c1Token) &&
              c1Room == 0x1234 && c1Token == 987654321,
            "C1 authentication leg regressed");
    }

    private static void VerifyChatHeaderTolerance()
    {
        // CHAT2-H-05: sub_14000A660 never checks the header shape - it
        // overwrites a1[3] and broadcasts whatever arrived, keeping the
        // connection. A C2/C4 chat frame (head at [3]) must forward with the
        // unconditional [3] overwrite instead of throwing: the H-04 C4
        // authentication leg makes such senders reachable, and the old throw
        // disconnected them on their first C4 chat.
        byte[] plain = new byte[9];
        plain[0] = 0xC2;
        plain[1] = 0;
        plain[2] = 9;
        plain[3] = 0x04;
        plain[4] = 0x00;
        plain[5] = 0x02;
        plain[6] = 0x41;
        plain[7] = 0x42;
        plain[8] = 0x43;
        var longFrame = new MuPacketFrame(MuPacketHeader.LongPlain, 9, 3, 0x04, plain);
        byte[] forwarded = ChatProtocol.ForwardChatMessage(longFrame, 1)!;
        Check(forwarded.Length == 9 && forwarded[3] == 1 && forwarded[4] == 0 &&
              forwarded[5] == 0x02 && forwarded[6] == 0x41,
            "C2-shaped 0x04 chat frame forwards with the unconditional [3] overwrite");

        // Same frame through a real C4 wrap/unwrap round-trip (the wire form
        // a C4 client actually sends).
        byte[] c4 = ChatDesx.WrapClientFrame(plain);
        Check(c4[0] == 0xC4, "long chat frame did not wrap into C4");
        var wire = new MuPacketFrame(MuPacketHeader.LongEncrypted, c4.Length, 3, c4[2], c4);
        Check(ChatDesx.TryUnwrap(wire, out MuPacketFrame? unwrapped) && unwrapped is not null &&
              ChatProtocol.ForwardChatMessage(unwrapped!, 0)!.Length == unwrapped!.Raw.Length,
            "C4-unwrapped chat frame forwards without dropping the sender");

        // The C1 leg is byte-for-byte unchanged.
        byte[] c1Chat = ChatProtocol.BuildChatMessage(0, "hi");
        var c1ChatFrame = new MuPacketFrame(MuPacketHeader.ShortPlain, c1Chat.Length, 3, 0x04, c1Chat);
        byte[] c1Forwarded = ChatProtocol.ForwardChatMessage(c1ChatFrame, 1)!;
        Check(c1Forwarded.Length == c1Chat.Length && c1Forwarded[3] == 1,
            "C1 chat forwarding regressed");
    }

    private static void VerifyLongHeaderChatLog()
    {
        // Report #31 N-7: ForwardChatMessage already relays a C2/C4-shaped 0x04 frame,
        // but ReadChatMessage required ShortPlain, so MESSAGE_LOG got an empty MSG block
        // for exactly those frames. Native sub_14000A660 reads the length at the absolute
        // offset 4 and the body at 5 for every plain header.
        byte[] text = Encoding.Latin1.GetBytes("hi");
        byte[] plain = new byte[5 + text.Length];
        plain[0] = 0xC2;
        plain[1] = (byte)(plain.Length >> 8);
        plain[2] = (byte)plain.Length;
        plain[3] = 0x04;
        plain[4] = (byte)text.Length;
        text.CopyTo(plain, 5);
        ChatProtocol.Xor3(plain.AsSpan(5));
        var frame = new MuPacketFrame(MuPacketHeader.LongPlain, plain.Length, 4, 0x04, plain);
        Check(ChatProtocol.ReadChatMessage(frame) == "hi",
            "a C2-shaped chat frame logged an empty message body (N-7 regressed)");

        byte[] c1 = ChatProtocol.BuildChatMessage(0, "hi");
        Check(ChatProtocol.ReadChatMessage(new MuPacketFrame(MuPacketHeader.ShortPlain, c1.Length, 3, 0x04, c1)) == "hi",
            "the C1 chat log leg regressed");
    }

    private static void VerifyJoinLogFamily()
    {
        // Report #31 A-02: the native CSRoomJoinUser family (Req Join / Join Successfully
        // / room out of range) had zero hits in this tree - the rewrite printed a
        // self-made "[Join] room=" line instead, so the AuthIndex evidence chain was cut.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapJoinLog", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new TcpClient();
        peer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions { ControlIpActive = false }, log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var rooms = (ChatRoomRegistry)typeof(ChatServerHost).GetField("_rooms", flags)!.GetValue(host)!;
        var grants = (Dictionary<uint, AuthenticationGrant>)typeof(ChatRoomRegistry)
            .GetField("_grants", flags)!.GetValue(rooms)!;
        var authenticate = typeof(ChatServerHost).GetMethod("AuthenticateClientAsync", flags)!;
        using var session = new ClientSession(41, accepted, 0x2400);

        var created = rooms.CreateRoomForUpstream("Alice", "Bob");
        byte[] raw = ChatProtocol.BuildAuthenticationRequest(created.RoomId, created.Client.Token);
        var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0x00, raw);
        ((ValueTask)authenticate.Invoke(host, [session, frame, CancellationToken.None])!).AsTask()
            .GetAwaiter().GetResult();
        Check(session.RequestedName == "Alice", "the join log fixture did not authenticate");

        string text = ReadSharedLogText(directory);
        Check(text.Contains($"[CSRoomJoinUser] Req Join AuthIndex:{created.Client.Token}", StringComparison.Ordinal),
            "the native Req Join line is missing");
        Check(text.Contains(
                $"[CSRoomJoinUser] Join Successfully [AuthIndex:{created.Client.Token}][Name:Alice]",
                StringComparison.Ordinal),
            "the native Join Successfully line is missing");
        Check(!text.Contains("[Join] room=", StringComparison.Ordinal),
            "the self-made join line is still in the main LOG");

        // C7-02 / C7-05: native 0x14000AC20 prints the AuthGet +20 out-parameter in
        // [RoomIndex:%d] (the pending-chat sender feed; -1 for an ordinary ticket), and
        // the range check runs AFTER Join Successfully without consuming the ticket.
        // An ordinary ticket must therefore print -1, not its auth slot.
        var orphan = rooms.Register(created.RoomId, "Eve");
        grants[orphan.Token] = orphan with { RoomId = 5000 };
        using var listener2 = new TcpListener(IPAddress.Loopback, 0);
        listener2.Start();
        using var peer2 = new TcpClient();
        peer2.Connect(IPAddress.Loopback, ((IPEndPoint)listener2.LocalEndpoint).Port);
        using TcpClient accepted2 = listener2.AcceptTcpClient();
        using var second = new ClientSession(42, accepted2, 0x2400);
        byte[] orphanRaw = ChatProtocol.BuildAuthenticationRequest(5000, orphan.Token);
        var orphanFrame = new MuPacketFrame(MuPacketHeader.ShortPlain, orphanRaw.Length, 3, 0x00, orphanRaw);
        ((ValueTask)authenticate.Invoke(host, [second, orphanFrame, CancellationToken.None])!).AsTask()
            .GetAwaiter().GetResult();

        string after = ReadSharedLogText(directory);
        Check(after.Contains("[CSRoomJoinUser][RoomIndex:-1] room out of range.", StringComparison.Ordinal),
            "an ordinary ticket must feed the AuthGet +20 value (-1) to [RoomIndex:%d], not its auth slot");
        Check(Grants(rooms).ContainsKey(orphan.Token),
            "the native AC20 out-of-range branch consumed the ticket (native only logs and returns)");
        int successLine = after.IndexOf(
            $"[CSRoomJoinUser] Join Successfully [AuthIndex:{orphan.Token}]", StringComparison.Ordinal);
        int rangeLine = after.IndexOf("[CSRoomJoinUser][RoomIndex:-1] room out of range.", StringComparison.Ordinal);
        Check(successLine >= 0 && rangeLine > successLine,
            "the room range check must run after AuthGet/Join Successfully (native AC20 order)");

        // A reinvite ticket carries the A2 SENDER's member index in the native auth row's
        // +20 dword (AuthAdd's a5 = FindByName result), and AC20 prints THAT value in
        // [RoomIndex:%d] - not the slot being reinvited (report C8 N-08).
        var reinviteShaped = new AuthenticationGrant(
            77, 5000, "Zoe", 0x0500004D, DateTime.UtcNow.AddSeconds(30),
            PendingChat: null, ReinviteSlot: 1, SenderIndex: 1);
        grants[reinviteShaped.Token] = reinviteShaped;
        using var listener3 = new TcpListener(IPAddress.Loopback, 0);
        listener3.Start();
        using var peer3 = new TcpClient();
        peer3.Connect(IPAddress.Loopback, ((IPEndPoint)listener3.LocalEndpoint).Port);
        using TcpClient accepted3 = listener3.AcceptTcpClient();
        using var third = new ClientSession(43, accepted3, 0x2400);
        byte[] reinviteShapedRaw = ChatProtocol.BuildAuthenticationRequest(5000, reinviteShaped.Token);
        var reinviteShapedFrame = new MuPacketFrame(
            MuPacketHeader.ShortPlain, reinviteShapedRaw.Length, 3, 0x00, reinviteShapedRaw);
        ((ValueTask)authenticate.Invoke(host, [third, reinviteShapedFrame, CancellationToken.None])!).AsTask()
            .GetAwaiter().GetResult();
        Check(ReadSharedLogText(directory).Contains(
                "[CSRoomJoinUser][RoomIndex:1] room out of range.", StringComparison.Ordinal),
            "the reinvite ticket's +20 sender feed did not reach the room-out-of-range line");

        // The reinvited SLOT must not leak into that field: a row with a slot but no
        // sender feed keeps printing the native -1.
        int minusOneBefore = CountOccurrences(
            ReadSharedLogText(directory), "[CSRoomJoinUser][RoomIndex:-1] room out of range.");
        var slotOnly = new AuthenticationGrant(
            78, 5000, "Yan", 0x0500004E, DateTime.UtcNow.AddSeconds(30), PendingChat: null, ReinviteSlot: 0);
        grants[slotOnly.Token] = slotOnly;
        using var listener4 = new TcpListener(IPAddress.Loopback, 0);
        listener4.Start();
        using var peer4 = new TcpClient();
        peer4.Connect(IPAddress.Loopback, ((IPEndPoint)listener4.LocalEndpoint).Port);
        using TcpClient accepted4 = listener4.AcceptTcpClient();
        using var fourth = new ClientSession(44, accepted4, 0x2400);
        byte[] slotOnlyRaw = ChatProtocol.BuildAuthenticationRequest(5000, slotOnly.Token);
        var slotOnlyFrame = new MuPacketFrame(
            MuPacketHeader.ShortPlain, slotOnlyRaw.Length, 3, 0x00, slotOnlyRaw);
        ((ValueTask)authenticate.Invoke(host, [fourth, slotOnlyFrame, CancellationToken.None])!).AsTask()
            .GetAwaiter().GetResult();
        Check(CountOccurrences(
                  ReadSharedLogText(directory), "[CSRoomJoinUser][RoomIndex:-1] room out of range.") ==
              minusOneBefore + 1,
            "ReinviteSlot leaked into the [RoomIndex:%d] sender feed");
    }

    private static void VerifyClientSendFailureLog()
    {
        // CHAT2-C7-01: native sub_140015240 logs
        // "[SocketManager] WSASend() failed with error: %d" before closing the
        // recipient. The A-05 single-writer refactor moved the send into
        // ClientSession's pump and the host's [Send] catches became unreachable,
        // so a failing recipient produced no line at all. The pump reports the
        // WSA error through SendFailed and the host prints the native wording.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapSendFail", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        host.ReportClientSendFailure(10054);
        Check(ReadSharedLogText(directory)
                .Contains("[SocketManager] WSASend() failed with error: 10054", StringComparison.Ordinal),
            "the native WSASend failure line is missing from the main LOG");

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new TcpClient();
        peer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        using var session = new ClientSession(9, accepted, 0x2400);
        var failures = new List<int>();
        session.SendFailed = failures.Add;
        // Abort the peer with a RST so the pump's write fails with a WSA error.
        peer.Client.LingerState = new LingerOption(enable: true, seconds: 0);
        peer.Dispose();
        for (int attempt = 0; attempt < 200 && failures.Count == 0; attempt++)
        {
            session.SendAsync(new byte[] { 0xC1, 0x03, 0x05 }, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            if (failures.Count == 0)
            {
                Thread.Sleep(10);
            }
        }

        Check(failures.Count > 0, "an aborted recipient never reached the SendFailed seam");
        Check(failures[0] is 10053 or 10054,
            $"the send failure did not carry the native socket error code (got {failures[0]})");
    }

    private static void VerifyRoomOverflowLogLine()
    {
        // CHAT2-C7-03: native sub_140012BD0 prints
        // [RoomInfo][AddUser] UserCount Overflow [%d/%d] before refusing the join.
        // The rewrite keeps the 10-member cap (the native admits an 11th member and
        // overwrites slot 0 - a defect that is deliberately not reproduced), so the
        // line fires one admission earlier with [10/10] and must stay grep-able.
        var warnings = new List<string>();
        var rooms = new ChatRoomRegistry { NativeWarn = warnings.Add };
        var created = rooms.CreateRoomWithGrants("Overflow0", "Overflow1");
        var grants = new List<AuthenticationGrant> { created.Client, created.Friend };
        for (int index = 2; index < ChatRoomRegistry.MaximumMembersPerRoom; index++)
        {
            grants.Add(rooms.Register(created.RoomId, $"Overflow{index}"));
        }

        int sessionId = 700;
        foreach (AuthenticationGrant grant in grants)
        {
            Check(rooms.TryJoin(created.RoomId, grant.Token, sessionId++, out _, out JoinFailure joined, out _) &&
                  joined == JoinFailure.None,
                "the overflow fixture could not fill the room");
        }

        AuthenticationGrant eleventh = rooms.Register(created.RoomId, "Overflow10");
        Check(!rooms.TryJoin(created.RoomId, eleventh.Token, sessionId, out _, out JoinFailure full, out _) &&
              full == JoinFailure.RoomFull,
            "the eleventh member was not rejected with RoomFull");
        Check(warnings.Any(text => text == "[RoomInfo][AddUser] UserCount Overflow [10/10]"),
            "the native UserCount Overflow line is missing from the full-room rejection");
    }

    /// <summary>The server keeps the LOG writer open (FileShare.ReadWrite), so a reader
    /// must ask for the same sharing or Windows rejects the open.</summary>
    private static string ReadSharedLogText(string directory)
    {
        string path = Directory.GetFiles(Path.Combine(directory, "LOG"))[0];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        return reader.ReadToEnd();
    }

    private static void VerifyNativeTableLogLines()
    {
        // Report #29 log families: the native table primitives log their own
        // decision branches (sub_140013100/31B0/13610/06010); the registry pipes
        // them through the NativeInfo/NativeWarn seams with native severities.
        var warnings = new List<string>();
        var infos = new List<string>();
        var rooms = new ChatRoomRegistry { NativeInfo = infos.Add, NativeWarn = warnings.Add };

        rooms.Leave(1, 5001, 0x111);
        Check(warnings.Any(text => text.EndsWith("[RoomIndex:5001] room out of range.", StringComparison.Ordinal)),
            "LogoutUser out-of-range branch did not log the native line");
        rooms.Leave(1, 4999, 0x112);
        Check(warnings.Any(text => text.EndsWith("[RoomIndex:4999] room not created.", StringComparison.Ordinal)),
            "LogoutUser not-created branch did not log the native line");

        var created = rooms.CreateRoomForUpstream("Alice", "Bob");
        // Two same-name tickets must both be issued BEFORE either joins (the
        // native AuthAdd defers name-uniqueness to the join primitive).
        AuthenticationGrant duplicate = rooms.Register(created.RoomId, "Alice");
        Check(rooms.TryJoin(created.RoomId, created.Client.Token, 41, out _, out _, out _),
            "fixture join for the table logs failed");
        Check(infos.Any(text =>
                text == $"[RoomInfo][AddUser] Join Successfully [AuthIndex:{created.Client.Token}][Name:Alice][Slot:41][UserCount:0]"),
            "the native Join Successfully line is missing or lost the swapped Slot/UserCount feeds");
        Check(!rooms.TryJoin(created.RoomId, duplicate.Token, 42, out _, out _, out _),
            "duplicate-name fixture join unexpectedly succeeded");
        Check(warnings.Any(text =>
                text == $"[RoomInfo][AddUser] SearchUser , User Already Registered [Name:Alice][Index:42]"),
            "the native duplicate-name line is missing");
        rooms.Leave(999, created.RoomId, created.Friend.Token);
        Check(warnings.Any(text => text.Contains("[RoomIndex:0][NameBob] room Del User.", StringComparison.Ordinal)),
            "LogoutUser member-not-found branch lost the native [Name%s] (no colon) line");

        // Fill both tables: 2501 creates exhaust the 5000 grant slots (AddUser
        // occupied), 5001 creates exhaust the 5000 rooms (CreateRoom occupied).
        for (int index = 0; index < 5001; index++)
        {
            rooms.CreateRoomForUpstream($"A{index}", $"B{index}");
        }

        Check(warnings.Any(text => text.Contains("[AuthManager][AddUser] All the Auth are occupied.", StringComparison.Ordinal)),
            "AddUser occupied branch did not log the native line");
        Check(warnings.Any(text => text.Contains("[RoomManager][CreateRoom] All the rooms are occupied.", StringComparison.Ordinal)),
            "CreateRoom occupied branch did not log the native line");
    }

    private static void VerifyDegradedStateSynthesis()
    {
        // Report #31 A-03: the two pumps shared one `state` string, so whichever ticked
        // last erased the other's marker. Each pump now owns a flag and WriteStatus
        // synthesizes; an event write ("running") must not hide a degraded pump.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapDegraded", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string statusPath = Path.Combine(directory, "status.json");
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, statusPath);
        var idle = typeof(ChatServerHost).GetField("_idleStatusDegraded", flags)!;
        var cleanup = typeof(ChatServerHost).GetField("_cleanupStatusDegraded", flags)!;

        string ReadState(out bool idlePump, out bool cleanupPump)
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath));
            idlePump = json.RootElement.GetProperty("degradedPumps").GetProperty("idle").GetBoolean();
            cleanupPump = json.RootElement.GetProperty("degradedPumps").GetProperty("cleanup").GetBoolean();
            return json.RootElement.GetProperty("state").GetString() ?? string.Empty;
        }

        void Write(string state) => typeof(ChatServerHost).GetMethod("WriteStatus", flags)!.Invoke(host, [state]);

        // A degraded cleanup pump survives a healthy idle tick (this was the exact lost
        // symptom: "30s ticket expiry / 10s room sweep dead" while status said running).
        cleanup.SetValue(host, true);
        Write("running");
        Check(ReadState(out bool idlePump, out bool cleanupPump) == "degraded" && cleanupPump && !idlePump,
            "a degraded cleanup pump was overwritten by an event-status write");

        // And the other direction.
        cleanup.SetValue(host, false);
        idle.SetValue(host, true);
        Write("running");
        Check(ReadState(out idlePump, out cleanupPump) == "degraded" && idlePump && !cleanupPump,
            "a degraded idle pump was not visible in status.json");

        idle.SetValue(host, false);
        Write("running");
        Check(ReadState(out idlePump, out cleanupPump) == "running" && !idlePump && !cleanupPump,
            "clearing both pumps did not restore the running state");

        // Shutdown is not a health claim: "stopped" must win over any marker.
        cleanup.SetValue(host, true);
        Write("stopped");
        Check(ReadState(out _, out _) == "stopped", "the stopped state was overridden by a degradation marker");
        cleanup.SetValue(host, false);
    }

    private static void VerifyStatusRoomSnapshotThrottle()
    {
        // Report #31 N-1: SnapshotRooms (sort + 2 clones per room, under the room lock)
        // ran on every accept. It is now refreshed only when the room set changed or
        // after 5s, so an unrelated event write reuses the previous projection.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapSnapshot", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string statusPath = Path.Combine(directory, "status.json");
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, statusPath);
        var rooms = (ChatRoomRegistry)typeof(ChatServerHost).GetField("_rooms", flags)!.GetValue(host)!;
        var dirty = typeof(ChatServerHost).GetField("_roomsDirty", flags)!;
        void Write() => typeof(ChatServerHost).GetMethod("WriteStatus", flags)!.Invoke(host, ["running"]);
        int RoomCount()
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath));
            return json.RootElement.GetProperty("rooms").GetArrayLength();
        }

        Write();
        Check(RoomCount() == 0, "cold status write must project the current room set");

        // A room created behind the host's back does not set the dirty flag; the event
        // write inside the 5s window must reuse the cached projection.
        rooms.CreateRoomForUpstream("Alice", "Bob");
        Write();
        Check(RoomCount() == 0, "the room projection was regenerated on every write (N-1 regressed)");

        dirty.SetValue(host, true);
        Write();
        Check(RoomCount() == 1, "a dirty room set was not re-projected");

        // C7-07: the projection, its timestamp and the dirty flag are shared by the
        // accept thread, both receive loops and both pumps. Concurrent event writes
        // must still produce a parseable document and must project the current set.
        rooms.CreateRoomForUpstream("Carol", "Dave");
        dirty.SetValue(host, true);
        Parallel.For(0, 100, _ => Write());
        Check(RoomCount() == 2, "concurrent status writes lost the room projection (C7-07)");
    }

    private static void VerifyStatusWriteDedupe()
    {
        // 低-8: unchanged content no longer rewrites status.json on every patrol tick
        // or connection event, and updatedUtc keeps naming the last CONTENT change.
        // The cached connections/ipAccess fragments must still track every mutation.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapStatusDedupe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string statusPath = Path.Combine(directory, "status.json");
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, statusPath);
        var access = (IpAccessManager)typeof(ChatServerHost).GetField("_ipAccess", flags)!.GetValue(host)!;
        var clients = (ConcurrentDictionary<int, ClientSession>)typeof(ChatServerHost)
            .GetField("_clients", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
        var version = typeof(ChatServerHost).GetField("_connectionsVersion", flags)!;
        void Write() => typeof(ChatServerHost).GetMethod("WriteStatus", flags)!.Invoke(host, ["running"]);
        void BumpConnections() => version.SetValue(host, (long)version.GetValue(host)! + 1);
        int ArrayLength(string property)
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath));
            return json.RootElement.GetProperty(property).GetArrayLength();
        }

        Write();
        string written = File.ReadAllText(statusPath);
        Check(!written.Contains("STATUS-SENTINEL", StringComparison.Ordinal),
            "the updatedUtc sentinel leaked into status.json");
        using (var json = System.Text.Json.JsonDocument.Parse(written))
        {
            Check(json.RootElement.GetProperty("updatedUtc").GetDateTime() > DateTime.MinValue,
                "updatedUtc was not replaced with the real write time");
        }

        // Repeat writes with no content change must not touch the file at all.
        Write();
        Write();
        string stable = File.ReadAllText(statusPath);
        Write();
        Check(File.ReadAllText(statusPath) == stable,
            "unchanged payloads still rewrote status.json (低-8 dedupe regressed)");

        // A mutation must flow through the cached ipAccess fragment and rewrite the file.
        access.Allow(IPAddress.Loopback, "fixture");
        Write();
        Check(File.ReadAllText(statusPath) != stable, "a mutated payload did not rewrite status.json");
        Check(ArrayLength("ipAccess") == 1, "the cached ipAccess fragment missed a mutation (低-8)");

        // The connections fragment is keyed by the host's mutation counter; mirror the
        // host's add/remove pairing (every _clients change is followed by a bump).
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new TcpClient();
        peer.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient accepted = listener.AcceptTcpClient();
        var session = new ClientSession(3, accepted, 0x2400);
        clients[3] = session;
        BumpConnections();
        Write();
        Check(ArrayLength("connections") == 1, "the cached connections fragment missed an add (低-8)");
        clients.TryRemove(3, out _);
        BumpConnections();
        Write();
        Check(ArrayLength("connections") == 0, "the cached connections fragment missed a remove (低-8)");
        session.Dispose();
        peer.Dispose();
        listener.Stop();
    }

    private static void VerifyTicketExpiryWindow()
    {
        // Report #31 N-5: native 0x14000AC20 has no GetTickCount at all - the ONLY
        // expiry is the 10s sweep (0x140006490, > 0x7530 ms). A ticket in [30s, 40s)
        // therefore still joins; the rewrite rejected it and logged GetAuthIndex == false.
        var rooms = new ChatRoomRegistry();
        var created = rooms.CreateRoomWithGrants("Alice", "Bob");
        var grants = (Dictionary<uint, AuthenticationGrant>)typeof(ChatRoomRegistry)
            .GetField("_grants", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rooms)!;
        grants[created.Client.Token] = created.Client with { ExpiresUtc = DateTime.UtcNow.AddSeconds(-5) };
        Check(rooms.TryJoin(created.RoomId, created.Client.Token, 11, out _, out JoinFailure windowed, out _),
            "a ticket inside the native sweep window was rejected by wall clock (N-5 regressed)");
        Check(windowed == JoinFailure.None, "the windowed join reported a failure code");

        // Once the sweep ran, the ticket is gone - exactly like the native 10s timer.
        var expired = rooms.CreateRoomWithGrants("Carol", "Dave");
        grants[expired.Client.Token] = expired.Client with { ExpiresUtc = DateTime.UtcNow.AddSeconds(-31) };
        rooms.CleanupExpired();
        Check(!rooms.TryJoin(expired.RoomId, expired.Client.Token, 12, out _, out JoinFailure swept, out _) &&
              swept == JoinFailure.UnknownToken,
            "a swept ticket was still accepted");
    }

    private static void VerifyStatusRoomView()
    {
        // Report #29: status.json had no room dimension - "who is in a room with
        // whom, which slot holds which name" was only reconstructible from
        // MESSAGE_LOG.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapRooms", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string statusPath = Path.Combine(directory, "status.json");
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, statusPath);
        var rooms = (ChatRoomRegistry)typeof(ChatServerHost).GetField("_rooms", flags)!.GetValue(host)!;

        var created = rooms.CreateRoomForUpstream("Alice", "Bob");
        Check(rooms.TryJoin(created.RoomId, created.Client.Token, 41, out _, out _, out _),
            "fixture join for the room view failed");
        Check(rooms.TryJoin(created.RoomId, created.Friend.Token, 42, out _, out _, out _),
            "fixture join for the room view failed");

        typeof(ChatServerHost).GetMethod("WriteStatus", flags)!.Invoke(host, ["running"]);
        using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath)))
        {
            System.Text.Json.JsonElement room = json.RootElement.GetProperty("rooms")[0];
            Check(room.GetProperty("roomId").GetUInt16() == created.RoomId, "status rooms[] lost the room id");
            Check(room.GetProperty("slots")[0].GetString() == "Alice" && room.GetProperty("slots")[1].GetString() == "Bob",
                "status rooms[] slots do not show who sits in slot 0/1");
            Check(room.GetProperty("slots").GetArrayLength() == 10, "status rooms[] must expose the native 10 slots");
        }
    }

    private static async Task VerifyMonitorPumpSurvivesTickFault()
    {
        // Report #29 "monitor pumps without fallback": a non-OCE exception inside an
        // idle tick used to fault the pump permanently - idle reaping, pending
        // delivery and ip-control.request died silently while status.json kept
        // saying "running". The pump must survive its own bad tick, mark the state
        // degraded, and restore running on the next good tick.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapPump", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string statusPath = Path.Combine(directory, "status.json");
        typeof(ChatServerHost).GetField("_statusPath", flags)!.SetValue(host, statusPath);

        string ReadState()
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath));
                return json.RootElement.GetProperty("state").GetString() ?? string.Empty;
            }
            catch (IOException)
            {
                return string.Empty;
            }
            catch (System.Text.Json.JsonException)
            {
                return string.Empty;
            }
        }

        host.ThrowInNextIdleTickForTest = new InvalidOperationException("pump-fault-test");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Task pump = (Task)typeof(ChatServerHost).GetMethod("IdleLoopAsync", flags)!.Invoke(host, [cancellation.Token])!;

        string observed = string.Empty;
        for (int attempt = 0; attempt < 50 && observed != "degraded"; attempt++)
        {
            observed = ReadState();
            if (observed != "degraded")
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
        Check(observed == "degraded", "a failed monitor tick did not mark status degraded");

        for (int attempt = 0; attempt < 50 && observed != "running"; attempt++)
        {
            observed = ReadState();
            if (observed != "running")
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
        Check(observed == "running", "the monitor pump did not survive its own failed tick");
        Check(!pump.IsFaulted, "the idle pump faulted instead of surviving (report #29)");

        await pump.WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
        Check(pump.Status == TaskStatus.RanToCompletion,
            "cancellation did not end the idle pump cleanly");
    }

    private static void VerifyReinviteSlotSpentDoesNotFallThrough()
    {
        // 2026-10-25 main-agent review: native sub_14000A660.c:38-66 is a
        // two-level check - slot 1 whenever its session slot is empty, and
        // only a live slot-1 member falls through to slot 0. A spent slot-1
        // one-shot (state 2) must block the invitation instead of穿透 to slot 0.
        var rooms = new ChatRoomRegistry();
        var created = rooms.CreateRoomWithGrants("Alice", "Bob");
        Check(rooms.TryJoin(created.RoomId, created.Client.Token, 1, out _, out _, out _), "Alice join failed");
        Check(rooms.TryJoin(created.RoomId, created.Friend.Token, 2, out _, out _, out _), "Bob join failed");
        rooms.Leave(1, created.RoomId, created.Client.Token);
        rooms.Leave(2, created.RoomId, created.Friend.Token);
        Check(rooms.TryCreateReinvite(created.RoomId, 0, [0xAA], out AuthenticationGrant? first) &&
              first!.Name == "Bob",
            "first reinvite must take slot 1");
        rooms.RevokeGrant(first!.Token);
        Check(!rooms.TryCreateReinvite(created.RoomId, 0, [0xAA], out _),
            "spent slot-1 one-shot fell through to slot 0 (A2 slot penetration)");
        // Control: a live slot-1 member still routes the reinvite to slot 0.
        var control = new ChatRoomRegistry();
        var second = control.CreateRoomWithGrants("Carol", "Dave");
        Check(control.TryJoin(second.RoomId, second.Client.Token, 1, out _, out _, out _), "Carol join failed");
        Check(control.TryJoin(second.RoomId, second.Friend.Token, 2, out _, out _, out _), "Dave join failed");
        control.Leave(1, second.RoomId, second.Client.Token);
        Check(control.TryCreateReinvite(second.RoomId, 1, [0xBB], out AuthenticationGrant? routed) &&
              routed!.Name == "Carol",
            "live slot-1 member did not route the reinvite to slot 0");
    }

    private static void VerifyClientSlotAllocation()
    {
        // CHAT2-G-09 / K3-10 / L-01: native sub_140016A90 hands out connection
        // indexes in [0, 9999] with a 10s reuse isolation (sub_14000C8B0
        // threshold 0x2710); a monotonic id wrapped the 16-bit self index of
        // the 0x02 member list after 65536 connections.
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapSlots", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var allocate = typeof(ChatServerHost).GetMethod("AllocateClientSlot", flags)!;
        var release = typeof(ChatServerHost).GetMethod("ReleaseClientSlot", flags)!;
        var releasedSlots = (Dictionary<int, DateTime>)typeof(ChatServerHost)
            .GetField("_releasedSlots", flags)!.GetValue(host)!;
        var clients = (ConcurrentDictionary<int, ClientSession>)typeof(ChatServerHost)
            .GetField("_clients", flags)!.GetValue(host)!;

        // Three live sessions on the native zero base. Null placeholders are
        // enough: the allocator only checks table membership, and the session
        // payload is irrelevant to slot bookkeeping.
        clients[0] = null!;
        clients[1] = null!;
        clients[2] = null!;
        Check((int)allocate.Invoke(host, null)! == 3, "allocation must skip live slots");
        clients[3] = null!;
        // Simulate a disconnect: the table entry leaves first, then the slot
        // joins the reuse pool (ChatServerHost finally-block order).
        clients.TryRemove(3, out _);
        release.Invoke(host, [3]);
        Check((int)allocate.Invoke(host, null)! == 4, "released slot reused inside the 10s isolation window");
        clients[4] = null!;
        releasedSlots[3] = DateTime.UtcNow.AddSeconds(-11);
        Check((int)allocate.Invoke(host, null)! == 3, "aged released slot was not recycled from the pool");
        Check(releasedSlots.Count == 0, "recycled slot stayed in the release pool");
        clients[3] = null!;

        // Fill the remaining domain: every slot 0..9999 exactly once, then -1
        // (the native sub_140016A90 failure branch). The table holds ten thousand
        // indexes even though the admission gate stops at 9999 live clients (CHAT2-F-17).
        var handedOut = new HashSet<int>();
        for (int index = 0; index < 9995; index++)
        {
            int slot = (int)allocate.Invoke(host, null)!;
            Check(slot is >= 0 and < 10000, "client slot left the native [0,9999] domain");
            Check(handedOut.Add(slot), "client slot was handed out twice while live");
            clients[slot] = null!;
        }

        Check((int)allocate.Invoke(host, null)! == -1, "exhausted slot pool must return -1");
        Check(clients.Count == 10000, "slot domain must cover the native indexes 0..9999");
    }

    // 29 号窄窗③：长头 size<3 的日志 Head 字节取扫描缓冲 +3（size 字段后那个字节），
    // 此前取 [start+2]（= size 低字节）。+3 尚未到达时用确定性 0 占位（原生固定缓冲里
    // 是上一帧残渣）；短头语义不变（+2 即 head）。
    private static void VerifyLongHeaderSizeErrorHeadByte()
    {
        var longDecoder = new ChatPacketStreamDecoder();
        longDecoder.Append([0xC2, 0x00, 0x02, 0x77]);
        bool threwLong = false;
        try
        {
            longDecoder.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            threwLong = true;
        }

        Check(threwLong && longDecoder.LastRejectedSize == 2 && longDecoder.LastRejectedHead == 0x77,
            "long-header size error must report the native +3 head byte");

        var waitingDecoder = new ChatPacketStreamDecoder();
        waitingDecoder.Append([0xC2, 0x00, 0x02]);
        bool threwWaiting = false;
        try
        {
            waitingDecoder.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            threwWaiting = true;
        }

        Check(threwWaiting && waitingDecoder.LastRejectedHead == 0,
            "head byte beyond the buffered bytes stands in as zero");

        var shortDecoder = new ChatPacketStreamDecoder();
        shortDecoder.Append([0xC1, 0x02, 0x55]);
        bool threwShort = false;
        try
        {
            shortDecoder.TryRead(out _);
        }
        catch (InvalidDataException)
        {
            threwShort = true;
        }

        Check(threwShort && shortDecoder.LastRejectedHead == 0x55,
            "short-header size error keeps the +2 head byte");
    }

    // 29 号窄窗②：ChatServerPort > 65535 时 native 无校验截断照样起服；告警入主 LOG。
    private static void VerifyRegistrationPortTruncatesLikeNative()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapPortTruncate", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory, legacyFormat: true))
        {
            Check(ChatServerHost.NativeTruncateRegistrationPort(log, 70000) == 0x1170,
                "port 70000 must truncate to 0x1170 like the native unsigned short cast");
            Check(ChatServerHost.NativeTruncateRegistrationPort(log, -1) == 0xFFFF,
                "negative port must truncate like the native unchecked cast");
            // C9-02: the LISTEN port goes through the same native WORD store
            // (word_14039D2B8); 70000 must bind as 0x1170 instead of killing startup.
            Check(ChatServerHost.NativeTruncatePort(log, 70000, "ChatServerPortTCP") == 0x1170,
                "ChatServerPortTCP 70000 must truncate to 0x1170 like the native WORD store");
        }

        // ServerLog 用本地时区滚动文件名（EnsureWriterUnsafe 传 DateTime.Now），
        // 不是 UtcNow —— 午夜跨越时两者日期不同。
        string logText = File.ReadAllText(
            Path.Combine(directory, "LOG", $"{DateTime.Now:yyyy-MM-dd}.txt"), Encoding.Latin1);
        Check(logText.Contains("outside unsigned short range", StringComparison.Ordinal),
            "out-of-range registration port must warn in the main log");
    }

    // 29 号崩溃兑底②③：AppDomain 钩子与原生 filter 各调一次写盘，去重 latch 让
    // 先成功的一方赢（双写消解）；UEF 回调里不再取托管锁。
    private static void VerifyCrashDumpWritesOncePerProcess()
    {
        // VerifyLogAndDump 在调度表更早处已真实落盘一次；反射归零 latch 后本用例
        // 自控完整生命周期（先成功 → 第二次被抑制）。
        var latch = typeof(CrashDump).GetField("_dumpWritten", BindingFlags.Static | BindingFlags.NonPublic)!;
        latch.SetValue(null, 0);
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapCrashDump", Guid.NewGuid().ToString("N"));
        string? first = CrashDump.TryWrite(directory);
        Check(first is not null && File.Exists(first), "first crash dump write must succeed");
        Check(CrashDump.TryWrite(directory) is null,
            "second crash dump write must be suppressed by the dedup latch");
    }

    /// <summary>
    /// Report C8 P1-05: native fnCondition (0x140016130) is
    /// <c>if (flag == 1) { if (in allowlist) return true; } return false;</c> - the flag
    /// being 0 means EVERY connection is rejected, not "whitelist disabled". The rewrite
    /// used to invert it. The retired rewrite semantics survive behind a non-native key
    /// so a lab can still run without a 0x50 source.
    /// </summary>
    private static void VerifyControlIpGateSemantics()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapIpGate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "ChatServer.ini");

        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = 0\r\n");
        ChatServerOptions off = ChatServerOptions.Load(path);
        Check(!off.ControlIpActive && !off.ControlIpDisabledAllowsAll,
            "ControlIPActive=0 must parse as the rewrite deny-all gate, not as an admit-all switch");

        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = 0\r\nControlIpDisabledAllowsAll = 1\r\n");
        ChatServerOptions legacy = ChatServerOptions.Load(path);
        Check(!legacy.ControlIpActive && legacy.ControlIpDisabledAllowsAll,
            "the non-native allow-all switch was not read");

        // C9-01 matrix: native fnCondition keeps the raw DWORD and only opens the
        // IP-table check for the EXACT value 1; 0/2/-1 (and a non-numeric read as 0)
        // all deny every connection. The old `!= 0` read turned 2/-1 into an active
        // whitelist once a 0x50 authorization existed.
        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = 1\r\n");
        ChatServerOptions exactOne = ChatServerOptions.Load(path);
        Check(exactOne.ControlIpActive && exactOne.ControlIpActiveRaw == 1,
            "ControlIPActive=1 must run the native strict gate");

        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = 2\r\n");
        ChatServerOptions two = ChatServerOptions.Load(path);
        Check(!two.ControlIpActive && two.ControlIpActiveRaw == 2,
            "ControlIPActive=2 must keep the rewrite deny-all gate, not run the whitelist");

        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = -1\r\n");
        ChatServerOptions minusOne = ChatServerOptions.Load(path);
        Check(!minusOne.ControlIpActive && minusOne.ControlIpActiveRaw == -1,
            "ControlIPActive=-1 must keep the rewrite deny-all gate, not run the whitelist");

        File.WriteAllText(path, "[ChatServerInfo]\r\nControlIPActive = 2\r\nControlIpDisabledAllowsAll = 1\r\n");
        ChatServerOptions twoEscape = ChatServerOptions.Load(path);
        Check(!twoEscape.ControlIpActive && twoEscape.ControlIpDisabledAllowsAll,
            "the non-native escape switch must stay separately controllable for non-1 values");

        ChatServerOptions missing = ChatServerOptions.Load(Path.Combine(directory, "absent.ini"));
        Check(missing.ControlIpActive && missing.ControlIpActiveRaw == 1,
            "a missing ControlIPActive key must default to the native 1 (gate on)");

        // The shipped files must not sit on the deny-all value (that would stop the
        // service dead after this fix).
        ChatServerOptions shipped = ChatServerOptions.Load(Path.Combine(AppContext.BaseDirectory, "ChatServer.ini"));
        Check(shipped.ControlIpActive && !shipped.ControlIpDisabledAllowsAll,
            "the shipped ini must run the native strict gate (ControlIPActive=1)");
    }

    /// <summary>
    /// Report C8 N-01: AuthGet (0x140006370) sets the row to used (dword 2) BEFORE AC20
    /// reaches its room-range check, so a failed out-of-range join must consume the
    /// ticket - the same ticket replayed against a legal room id has to fail. The row
    /// itself stays in the table (the native runs no AuthDel on that branch) and is
    /// retired silently by the 30 s sweep.
    /// </summary>
    private static void VerifyTicketOutOfRangeIsConsumed()
    {
        var rooms = new ChatRoomRegistry { NativeWarn = _ => { } };
        var created = rooms.CreateRoomWithGrants("Alice", "Bob");
        var grants = Grants(rooms);
        // Only a row whose recorded room IS the out-of-range id can reach the branch (a
        // mismatching ticket is rejected earlier by the C7-02 hardening), so forge one.
        grants[created.Client.Token] = created.Client with { RoomId = 5000 };

        Check(!rooms.TryJoin(5000, created.Client.Token, 51, out _, out JoinFailure first, out _) &&
              first == JoinFailure.RoomOutOfRange,
            "the out-of-range join no longer reports RoomOutOfRange");
        Check(grants.ContainsKey(created.Client.Token),
            "the out-of-range branch must not AuthDel the ticket (native AC20 returns without one)");

        // AuthGet already flipped the row to used, so the SAME ticket must now behave like
        // a spent one: the second attempt is "GetAuthIndex == false", not another
        // range failure (N-01).
        Check(!rooms.TryJoin(5000, created.Client.Token, 52, out _, out JoinFailure replay, out _) &&
              replay == JoinFailure.UnknownToken,
            "the out-of-range branch left the ticket reusable (replay reported " + replay + ") - N-01");

        // A consumed ticket belongs to nobody, so the sweep retires it silently (native
        // leaves the row in state 2 forever, which would leak a table slot per attempt).
        grants[created.Client.Token] = grants[created.Client.Token] with { ExpiresUtc = DateTime.UtcNow.AddSeconds(-31) };
        var expiredLines = new List<string>();
        rooms.NativeInfo = expiredLines.Add;
        rooms.CleanupExpired();
        Check(!grants.ContainsKey(created.Client.Token), "a consumed ticket was never retired by the sweep");
        Check(!expiredLines.Any(text => text.Contains("Auth not used.. Close..", StringComparison.Ordinal)),
            "a consumed ticket printed the state-1 expiry line (native prints nothing for state 2)");
    }

    /// <summary>
    /// Report C8 N-02 / N-03 / N-07: the A1 invitation family. A room that was never
    /// created makes GetRoomUserCount return -1 and only that negative feed prints BCB0's
    /// Max line; a room id >= 5000 makes it return 0, so the native prints its own line
    /// and NO Max line; an empty name still reaches AuthAdd and prints its own line
    /// before BCB0's 157.
    /// </summary>
    private static void VerifyInvitationBranchLogValues()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapInviteLogs", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(
            new ChatServerOptions { CaptureOnly = false, EnableUpstreamConnections = false }, log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var handler = typeof(ChatServerHost).GetMethod("HandleUpstreamPacketAsync", flags)!;
        var rooms = (ChatRoomRegistry)typeof(ChatServerHost).GetField("_rooms", flags)!.GetValue(host)!;

        void SendInvitation(ushort roomId, string name)
        {
            byte[] raw = BuildA1Frame(roomId, name);
            var frame = new MuPacketFrame(MuPacketHeader.ShortPlain, raw.Length, 3, 0xA1, raw);
            ((ValueTask)handler.Invoke(host, [UpstreamStub(log), frame])!).AsTask().GetAwaiter().GetResult();
        }

        SendInvitation(4999, "Nobody");
        string missing = ReadSharedLogText(directory);
        Check(missing.Contains(
                "[DCRoomInvitationReq] Max Invitation req  [RoomUserCount:-1][RoomNumber:4999] ", StringComparison.Ordinal),
            "the not-created room must feed the native -1 into [RoomUserCount] (N-02)");
        Check(!missing.Contains("[RoomUserCount:-2]", StringComparison.Ordinal),
            "an invented -2 survived in the invitation family");

        rooms.CreateRoom();
        string afterRoom = ReadSharedLogText(directory);
        int maxLinesBefore = CountOccurrences(afterRoom, "Max Invitation req");
        SendInvitation(5000, "Nobody");
        string outOfRange = ReadSharedLogText(directory);
        Check(outOfRange.Contains("[RoomManager][GetRoomUserCount][RoomIndex:5000] room out of range.", StringComparison.Ordinal),
            "the out-of-range invitation did not print GetRoomUserCount's own line");
        Check(CountOccurrences(outOfRange, "Max Invitation req") == maxLinesBefore,
            "the room id >= 5000 branch printed an invented Max Invitation line (N-03)");

        SendInvitation(0, "");
        string emptyName = ReadSharedLogText(directory);
        Check(emptyName.Contains("[AuthManager][AddUser] Name -> Invalid Format ", StringComparison.Ordinal),
            "the empty-name invitation skipped the native AuthAdd line (N-07)");
        Check(emptyName.Contains("Room Invitation req [RoomNumber:0]", StringComparison.Ordinal) &&
              emptyName.Contains("DSProtocol.cpp 157", StringComparison.Ordinal),
            "the empty-name invitation skipped BCB0's 157 branch");
        int authFormat = emptyName.IndexOf("[AuthManager][AddUser] Name -> Invalid Format ", StringComparison.Ordinal);
        int branch157 = emptyName.IndexOf("Room Invitation req [RoomNumber:0]", StringComparison.Ordinal);
        Check(authFormat >= 0 && branch157 > authFormat,
            "the AuthAdd line must precede BCB0's branch line (native call order)");
    }

    /// <summary>
    /// Report C8 N-19: native sub_14000B980 prints the create line right after
    /// CreateRoom and BEFORE both AuthAdd calls, and error-L1 before the unconditional
    /// Successfully line. The registry now emits the whole family in that order.
    /// </summary>
    private static void VerifyCreateRoomLogOrder()
    {
        var lines = new List<(bool Warn, string Text)>();
        var rooms = new ChatRoomRegistry
        {
            NativeInfo = text => lines.Add((false, text)),
            NativeWarn = text => lines.Add((true, text)),
        };
        FillGrants(rooms, 5000);

        var created = rooms.CreateRoomForUpstream("Alice", "Bob");
        Check(!created.ClientSuccess, "the full auth table fixture did not fail AuthAdd");

        int create = lines.FindIndex(line => line.Text.StartsWith("[Create Room][Name:Alice][Friend:Bob][RoomIndex:", StringComparison.Ordinal) &&
                                            !line.Text.Contains("Successfully", StringComparison.Ordinal));
        int occupied = lines.FindIndex(line => line.Text.Contains("All the Auth are occupied.", StringComparison.Ordinal));
        int success = lines.FindIndex(line => line.Text.Contains("Successfully [aAuthIndex:", StringComparison.Ordinal));
        Check(create >= 0 && occupied >= 0 && success >= 0,
            "the native A0 log family lost one of its three line kinds");
        Check(create < occupied && occupied < success,
            "the A0 family is out of native order (create line must precede AuthAdd's warning) - N-19");
        Check(created.Client.Token == uint.MaxValue && created.Friend.Token == 0,
            "the A0 failure token feeds changed");

        var emptyLines = new List<(bool Warn, string Text)>();
        var empty = new ChatRoomRegistry
        {
            NativeInfo = text => emptyLines.Add((false, text)),
            NativeWarn = text => emptyLines.Add((true, text)),
        };
        empty.CreateRoomForUpstream("", "Bob");
        int errorL1 = emptyLines.FindIndex(line => line.Text.StartsWith("error-L1 : [  ][ Bob ] RoomCreate fail", StringComparison.Ordinal));
        int emptySuccess = emptyLines.FindIndex(line => line.Text.Contains("Successfully [aAuthIndex:0][bAuthIndex:0]", StringComparison.Ordinal));
        Check(errorL1 >= 0 && emptySuccess > errorL1,
            "the empty-name create family is out of native order (error-L1 before Successfully)");
        Check(emptyLines[emptySuccess].Text.StartsWith("[Create Room][Name:][Friend:Bob][RoomIndex:0]", StringComparison.Ordinal),
            "the empty-name Successfully line lost the native zeroed RoomIndex");
    }

    /// <summary>
    /// Report C8 N-04: the legacy main LOG is Latin1, so a non-ASCII log literal lands on
    /// disk as a question-mark run. The admission-degrade line used to be the only one;
    /// this scan keeps the surface clean (the runtime guard below catches dynamic values).
    /// </summary>
    private static void VerifyLegacyMainLogStaysAscii()
    {
        string? sourceDirectory = FindSourceDirectory();
        if (sourceDirectory is null)
        {
            return;
        }

        var offenders = new List<string>();
        foreach (string file in Directory.GetFiles(sourceDirectory, "*.cs"))
        {
            int lineNumber = 0;
            foreach (string line in File.ReadAllLines(file))
            {
                lineNumber++;
                bool isMainLog = line.Contains("log.Info(", StringComparison.Ordinal) ||
                                 line.Contains("log.Warn(", StringComparison.Ordinal) ||
                                 line.Contains("events.Info(", StringComparison.Ordinal) ||
                                 line.Contains("events.Warn(", StringComparison.Ordinal);
                if (!isMainLog || line.Contains("//", StringComparison.Ordinal) &&
                    line.IndexOf("//", StringComparison.Ordinal) < line.IndexOf("log.", StringComparison.Ordinal))
                {
                    continue;
                }

                if (line.Any(value => value > '\u00FF'))
                {
                    offenders.Add($"{Path.GetFileName(file)}:{lineNumber}");
                }
            }
        }

        Check(offenders.Count == 0,
            "legacy Latin1 main-LOG literals with non-ASCII text: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// Report C8 N-04 runtime guard: ServerLog counts every main-LOG line Latin1 cannot
    /// represent, so a future non-ASCII literal is visible instead of being silently
    /// written as '?'.
    /// </summary>
    private static void VerifyLegacyMainLogAsciiGuard()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapAscii", Guid.NewGuid().ToString("N"));
        using (var log = new ServerLog(directory, legacyFormat: true))
        {
            log.Info("plain ascii line");
            Check(log.LegacyNonAsciiLines == 0, "an ASCII line was counted as a Latin1 loss");
            log.Warn("degraded -> admit (\u8be5\u5730\u5740\u672a\u6536\u5230)");
            Check(log.LegacyNonAsciiLines == 1, "a non-ASCII legacy line was not counted");
        }

        using (var tagged = new ServerLog(directory + "-utf8", legacyFormat: false))
        {
            tagged.Warn("degraded -> admit (\u8be5\u5730\u5740)");
            Check(tagged.LegacyNonAsciiLines == 0,
                "the UTF-8 log surface must not report a Latin1 loss");
        }
    }

    /// <summary>
    /// Report C8 N-09: a backlog past 2x the packet size used to close the socket with no
    /// line at all (native sub_140014870 logs on every exit). The decoder now records the
    /// evidence the host needs for a native-shaped [2] line.
    /// </summary>
    private static void VerifyDecoderOverflowIsRecorded()
    {
        var decoder = new ChatPacketStreamDecoder(maximumPacketSize: 10);
        decoder.Append([0xC1, 0x08, 0x04, 0x11, 0x22, 0x33, 0x44]);
        Check(!decoder.TryRead(out _), "the incomplete fixture frame must wait");
        Check(!decoder.OverflowRejected, "a normal wait was reported as an overflow");
        bool threw = false;
        try
        {
            decoder.Append(new byte[14]);
        }
        catch (InvalidDataException)
        {
            threw = true;
        }

        Check(threw && decoder.OverflowRejected, "the backlog overflow was not recorded");
        Check(decoder.OverflowHeader == 0xC1, "the overflow evidence lost the buffered header byte");
        Check(decoder.OverflowBytes == 21, $"the overflow evidence lost the byte count (got {decoder.OverflowBytes})");
    }

    /// <summary>
    /// Report C8 N-15: one unparsable line used to abort the whole ip-control batch, and a
    /// failed batch is renamed back for the next tick - so a single bad line blocked every
    /// later command forever.
    /// </summary>
    private static void VerifyIpControlLineIsolation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ChatGapIpControl", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var host = new ChatServerHost(new ChatServerOptions(), log);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ChatServerHost).GetField("_statusPath", flags)!
            .SetValue(host, Path.Combine(directory, "status.json"));
        var access = (IpAccessManager)typeof(ChatServerHost).GetField("_ipAccess", flags)!.GetValue(host)!;
        // A manual revoke only touches an existing record (native GUI find==end returns 0),
        // so seed the row the first command is supposed to flip.
        Check(access.Allow(IPAddress.Parse("10.9.9.9"), "0x50"), "the ip-control fixture could not seed a record");

        string requestPath = Path.Combine(directory, "ip-control.request");
        File.WriteAllLines(requestPath, [
            "revoke 10.9.9.9",
            "allow not-an-address",
            "allow 10.8.8.8",
        ]);
        typeof(ChatServerHost).GetMethod("ProcessIpControlRequest", flags)!.Invoke(host, null);

        Check(!File.Exists(requestPath), "a batch with one bad line was not consumed (poison batch)");
        Check(access.Snapshot().Any(entry => entry.Address.ToString() == "10.9.9.9" && !entry.Allowed),
            "the first command of a batch with a bad line was lost");
        Check(!access.Snapshot().Any(entry => entry.Address.ToString() == "10.8.8.8"),
            "the third line was applied even though no record existed for it (manual allow must be ignored)");
        Check(ReadSharedLogText(directory).Contains("[IP control] invalid command: allow not-an-address", StringComparison.Ordinal),
            "the bad line was skipped without a word");
    }

    /// <summary>
    /// Report C8 N-17: the native upstream dispatch keys on the head byte only, so a
    /// C2-shaped 0x50 admission must still authorize the address. Dropping it silently
    /// would leave the player unauthorized and disconnected.
    /// </summary>
    private static void VerifyLongHeaderIpAuthorization()
    {
        byte[] shortFrame = ChatProtocol.BuildIpAuthorization(IPAddress.Parse("10.1.2.3"), "GS");
        var shortPacket = new MuPacketFrame(
            MuPacketHeader.ShortPlain, shortFrame.Length, 3, 0x50, shortFrame);
        Check(ChatProtocol.TryParseIpAuthorization(shortPacket, out IPAddress? shortAddress, out string shortSource) &&
              shortAddress!.ToString() == "10.1.2.3" && shortSource == "GS",
            "the C1 authorization leg regressed");

        byte[] longFrame = new byte[4 + 16 + 4];
        longFrame[0] = 0xC2;
        longFrame[1] = (byte)(longFrame.Length >> 8);
        longFrame[2] = (byte)longFrame.Length;
        longFrame[3] = 0x50;
        WriteFixedName(longFrame.AsSpan(4, 16), "10.4.5.6");
        WriteFixedName(longFrame.AsSpan(20, 4), "EXDS");
        var longPacket = new MuPacketFrame(MuPacketHeader.LongPlain, longFrame.Length, 4, 0x50, longFrame);
        Check(ChatProtocol.TryParseIpAuthorization(longPacket, out IPAddress? longAddress, out string longSource) &&
              longAddress!.ToString() == "10.4.5.6" && longSource == "EXDS",
            "a C2-shaped 0x50 authorization was dropped (N-17)");

        byte[] otherHead = (byte[])longFrame.Clone();
        otherHead[3] = 0x51;
        Check(!ChatProtocol.TryParseIpAuthorization(
                new MuPacketFrame(MuPacketHeader.LongPlain, otherHead.Length, 4, 0x51, otherHead), out _, out _),
            "a non-0x50 long frame was accepted as an authorization");
    }

    /// <summary>
    /// Report C8 N-11 / N-12 / P3-02: the shipped ini and the template must expose the
    /// same key set; a debug switch that breaks upstream byte-compatibility must warn; the
    /// two native license keys are read (reported, never acted on).
    /// </summary>
    private static void VerifyConfigurationSurfaceParity()
    {
        string shipped = Path.Combine(AppContext.BaseDirectory, "ChatServer.ini");
        // The csproj ships the ini (the template is the fallback when no ini exists), so
        // the template is compared from the source tree - that is where the divergence was.
        string? sourceDirectory = FindSourceDirectory();
        var shippedKeys = ReadIniKeys(shipped);
        if (sourceDirectory is not null)
        {
            string template = Path.Combine(sourceDirectory, "ChatServer.ini.template");
            Check(File.Exists(template), "the ini template is missing from the source tree");
            var templateKeys = ReadIniKeys(template);
            string[] onlyShipped = shippedKeys.Except(templateKeys, StringComparer.OrdinalIgnoreCase).ToArray();
            string[] onlyTemplate = templateKeys.Except(shippedKeys, StringComparer.OrdinalIgnoreCase).ToArray();
            Check(onlyShipped.Length == 0 && onlyTemplate.Length == 0,
                $"shipped ini and template diverged (only in ini: [{string.Join(",", onlyShipped)}], " +
                $"only in template: [{string.Join(",", onlyTemplate)}])");
        }
        else
        {
            // C9-03: a standalone delivery (custom -o output, shipped folder) has no
            // source tree, and the parity check used to die there with exit 1. Compare
            // against the bundled fixture below instead - it ships inside this binary.
            var fixtureKeys = IniKeyFixture.Select(key => "[ChatServerInfo]:" + key).ToList();
            string[] onlyShipped = shippedKeys.Except(fixtureKeys, StringComparer.OrdinalIgnoreCase).ToArray();
            string[] onlyFixture = fixtureKeys.Except(shippedKeys, StringComparer.OrdinalIgnoreCase).ToArray();
            Check(onlyShipped.Length == 0 && onlyFixture.Length == 0,
                $"shipped ini diverged from the bundled key fixture (only in ini: [{string.Join(",", onlyShipped)}], " +
                $"only in fixture: [{string.Join(",", onlyFixture)}])");
        }

        string directory = Path.Combine(Path.GetTempPath(), "ChatGapIniSurface", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "ChatServer.ini");
        File.WriteAllText(path, "[ChatServerInfo]\r\nWrapDataServerResponses = 0\r\n");
        Check(ChatServerOptions.Load(path).Warnings.Any(text =>
                text.Contains("WrapDataServerResponses=0", StringComparison.Ordinal)),
            "WrapDataServerResponses=0 broke upstream compatibility without a warning (N-11)");

        File.WriteAllText(path, "[ChatServerInfo]\r\nNewLicenseServer = 1\r\nEuropeLicenseServer = 2\r\n");
        ChatServerOptions licensed = ChatServerOptions.Load(path);
        Check(licensed.NewLicenseServer == "1" && licensed.EuropeLicenseServer == "2",
            "the two native license keys are not read any more (P3-02)");
        Check(!licensed.Warnings.Any(text => text.Contains("LicenseServer", StringComparison.Ordinal)),
            "reading the license keys added a missing-key warning");
    }

    private static List<string> ReadIniKeys(string path)
    {
        var keys = new List<string>();
        string section = string.Empty;
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('['))
            {
                section = line;
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator > 0)
            {
                keys.Add(section + ":" + line[..separator].Trim());
            }
        }

        return keys;
    }

    /// <summary>
    /// C9-03 fixture: the exact key set of ChatServer.ini.template, bundled so the
    /// parity check keeps working in a standalone delivery directory where the source
    /// tree (and with it the template) does not exist. Keep in sync with the template.
    /// </summary>
    private static readonly string[] IniKeyFixture =
    [
        "MaxIpConnection", "MaxPacketPerSecond", "ControlIPActive", "ControlIpDisabledAllowsAll",
        "ControlIPFallbackAllow", "ChatServerPortTCP", "ChatServerPort", "DataServerAddress",
        "DataserverPort", "JoinServerAddress", "JoinServerPort", "CaptureOnly",
        "EnableUpstreamConnections", "EnforceIpConnectionLimit", "UpstreamRegistrationId",
        "WrapDataServerResponses", "LegacyLogFormat", "EnablePacketLog",
    ];

    /// <summary>Source tree lookup for the ASCII-literal scan and the ini/template parity
    /// check; the bench usually runs from <c>S21-ChatServer/src/bin/Release/net8.0/win-x64</c>.
    /// C9-03: a custom <c>-o</c> output (e.g. <c>build/&lt;audit&gt;/bin</c>) does not sit
    /// inside src/, so the upward walk is repeated against the repo-root marker
    /// <c>S21-ChatServer/src</c> before giving up.</summary>
    private static string? FindSourceDirectory()
    {
        string? direct = WalkUp(AppContext.BaseDirectory,
            static path => IsChatServerSourceDirectory(path) ? path : null);
        if (direct is not null)
        {
            return direct;
        }

        return WalkUp(AppContext.BaseDirectory, static path =>
        {
            string candidate = Path.Combine(path, "S21-ChatServer", "src");
            return IsChatServerSourceDirectory(candidate) ? candidate : null;
        });
    }

    private static string? WalkUp(string start, Func<string, string?> probe)
    {
        var directory = new DirectoryInfo(start);
        for (int depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            string? hit = probe(directory.FullName);
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    private static bool IsChatServerSourceDirectory(string path) =>
        File.Exists(Path.Combine(path, "MuServer.ChatServer.csproj")) &&
        File.Exists(Path.Combine(path, "ChatRoomRegistry.cs"));

    /// <summary>
    /// C9-04: once the --port flag appears it must never fall back to the ini port.
    /// A missing value, non-integer text, an integer that overflows int, and an
    /// out-of-range port all have to exit 2 with an explicit message. Program.Main
    /// returns on these paths before any listener or log file exists, so the calls
    /// are side-effect free in-process.
    /// </summary>
    private static void VerifyPortArgumentStrictness()
    {
        Check(Program.Main(["--port"]).GetAwaiter().GetResult() == 2,
            "--port with no value must exit 2, not fall back to the ini port");
        Check(Program.Main(["--port", "abc"]).GetAwaiter().GetResult() == 2,
            "--port abc must exit 2, not fall back to the ini port");
        Check(Program.Main(["--port", "99999999999999999999999"]).GetAwaiter().GetResult() == 2,
            "--port above the 32-bit range must exit 2, not fall back to the ini port");
        Check(Program.Main(["--port", "70000"]).GetAwaiter().GetResult() == 2,
            "--port 70000 must keep the explicit out-of-range rejection (exit 2)");
    }

    /// <summary>An unconnected upstream: the failure branches under test never send.</summary>
    private static UpstreamConnection UpstreamStub(ServerLog log) =>
        new("TestUpstream", "127.0.0.1", 1, 55906, 1, log, (_, _) => ValueTask.CompletedTask);
}

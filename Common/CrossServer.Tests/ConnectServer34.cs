using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using CS = MuServer.ConnectServer;
using GS = MuServer.GameServer;
using JS = MuServer.JoinServer;

namespace MuServer.CrossServer.Tests;

internal static partial class Program
{
    /// <summary>
    /// Cross-server regression for AUDIT34: real CS client intake and real JS
    /// dispatch/storage/broadcast, followed by the production GS frame consumer.
    /// The registered GS TCP peer is deliberately a wire peer; its captured 93B
    /// frames are passed to GameServerHost.OnJoinServerFrame so this checks the
    /// production GS consumer without starting unrelated DS/EXDS services.
    /// </summary>
    internal static async Task CheckConnectServer34(string root)
    {
        const string firstHwid = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01";
        const string secondHwid = "FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF";
        const string clientIp = "127.0.0.2";
        const string unregisteredGsIp = "203.0.113.77";

        string testRoot = Path.Combine(Path.GetFullPath(root), "cs-js-gs34-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testRoot);
        using var baseDirectory = new Audit34BaseDirectoryScope(testRoot);

        string allowListPath = Path.Combine(testRoot, "AllowableIpList.txt");
        string connectionListPath = Path.Combine(testRoot, "AllowConectionManagerList.txt");
        string serverListPath = Path.Combine(testRoot, "ServerList.dat");
        File.WriteAllText(allowListPath, "0\r\n\"127.0.0.1\"\r\nend\r\n");
        File.WriteAllText(connectionListPath, "0\r\n// Max HID Limit\r\n10\r\nend\r\n\r\n1\r\nend\r\n");
        File.WriteAllText(serverListPath, "20 0 \"GS\" \"127.0.0.1\" 55901 \"SHOW\"\r\nend\r\n");
        int jsPort = FreePort();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var jsLog = new JS.ServerLog(Path.Combine(testRoot, "js-log"));
        var csLog = new CS.ServerLog(Path.Combine(testRoot, "cs-log"));
        var gsLog = new GS.ServerLog(Path.Combine(testRoot, "gs-log"));
        var js = new JS.JoinServerHost(new JS.JoinServerOptions
        {
            ListenPort = jsPort,
            // JS27-01 的第二监听默认 55557（原生 ini 键 ConnectServerPort）。本机若已在跑
            // 原生 JoinServer.exe（55557 LISTENING），这里会 bind 10048 整场景崩 ⇒ 显式 0
            // 让 OS 分配临时端口（选项文档注明与原版 bind(…, 0) 同义）；本场景不寻址第二监听。
            ConnectServerPort = 0,
            AllowableIpListPath = allowListPath,
            AllowConnectionListPath = connectionListPath,
            HardwareIdExceptionListPath = Path.Combine(testRoot, "HardwareIdExceptionList.txt"),
            ListHotReload = false,
            MaxServers = 8,
            MaxConnections = 8,
            SilentAcceptSlotReclaimSeconds = 0,
        }, jsLog, new JS.OfflineAccountRepository());

        var cs = new CS.ConnectServerHost(new CS.ConnectServerOptions
        {
            ConnectServerPortTcp = FreePort(),
            ConnectServerPortUdp = FreePort(),
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = jsPort,
            ServerListPath = serverListPath,
            BannedIpListPath = Path.Combine(testRoot, "BannedIpList.txt"),
            AntiDdosAutoBan = false,
        }, csLog);
        var gsConsumer = new GS.GameServerHost(
            new GS.GameServerConfig { ServerCode = 20 },
            new GS.GameOptions { PendingSaveDirectory = Path.Combine(testRoot, "gs-outbox") },
            gsLog);

        Task jsRun = js.RunAsync(cts.Token);
        Task csRun = cs.RunAsync(cts.Token);
        TcpClient? registeredGs = null;
        TcpClient? unregisteredPeer = null;
        TcpClient? firstClient = null;
        TcpClient? secondClient = null;
        int checks = 0;
        try
        {
            await UntilAsync(() => js.BoundPort != 0 && cs.JoinLinkConnected, cts.Token);

            registeredGs = new TcpClient();
            await registeredGs.ConnectAsync(IPAddress.Loopback, js.BoundPort, cts.Token);
            NetworkStream gsStream = registeredGs.GetStream();
            await gsStream.WriteAsync(JS.JoinProtocol.BuildRegistration(
                new JS.JoinProtocol.RegistrationRequest(1, 55901, "CrossServerGS", 20)), cts.Token);
            byte[] ack = await ReadFrameAsync(gsStream, cts.Token);
            Check(ack.AsSpan().SequenceEqual(JS.JoinProtocol.BuildRegistrationAck()),
                "AUDIT34 real JS accepts a registered GS wire peer", ref checks);
            await UntilAsync(() => RegisteredServerCount(js) == 1, cts.Token);

            long beforeFirst = js.ObservedFrameCount;
            firstClient = await ConnectClientFromAsync(clientIp, cs.Options.ConnectServerPortTcp, cts.Token);
            Check(await ReadGreetingAsync(firstClient.GetStream(), cts.Token),
                "ConnectServer sends the expected four-byte client greeting", ref checks);
            await firstClient.GetStream().WriteAsync(BuildHwidHandshake(firstHwid), cts.Token);

            byte[] firstReport = await ReadFrameAsync(gsStream, cts.Token);
            Check(IsHwidReport(firstReport, clientIp, firstHwid),
                "first same-IP HWID reaches JS registered-GS broadcast as a 93-byte 0x50", ref checks);
            gsConsumer.OnJoinServerFrame("JoinServer", firstReport);
            Check(GsInfoContains(gsConsumer, clientIp, HwidBlob(firstHwid)),
                "production GS 0x50 consumer stores the broadcast blob under the client IP", ref checks);
            await UntilAsync(() => js.ObservedFrameCount >= beforeFirst + 1, cts.Token);
            Check(js.ObservedFrameCount == beforeFirst + 1,
                "one successful first HWID handshake enters the real JS dispatcher once", ref checks);

            secondClient = await ConnectClientFromAsync(clientIp, cs.Options.ConnectServerPortTcp, cts.Token);
            Check(await ReadGreetingAsync(secondClient.GetStream(), cts.Token),
                "second ConnectServer client receives the expected greeting", ref checks);
            await secondClient.GetStream().WriteAsync(BuildHwidHandshake(secondHwid), cts.Token);
            await secondClient.GetStream().WriteAsync(new byte[] { 0xC1, 0x04, 0xF4, 0x06 }, cts.Token);
            byte[] listReply = await ReadFrameAsync(secondClient.GetStream(), cts.Token);
            Check(listReply.Length >= 5 && listReply[0] == 0xC2 && listReply[3] == 0xF4 && listReply[4] == 0x06,
                "second same-IP session remains live after its HWID handshake", ref checks);
            await Task.Delay(150, cts.Token);
            Check(js.ObservedFrameCount == beforeFirst + 1,
                "second valid HWID for the same IP produces no second JS 0x50 dispatch", ref checks);

            var jsReports = UnregisteredInfoBlobs(js);
            Check(jsReports.TryGetValue(clientIp, out byte[]? storedClientBlob)
                && storedClientBlob.AsSpan().SequenceEqual(HwidBlob(firstHwid)),
                "real JS first-seen storage keeps the first HWID blob for the client IP", ref checks);

            byte[] unregisteredBlob = Enumerable.Range(0, JS.JoinProtocol.ServerInfoBlobLength)
                .Select(index => (byte)(0xA0 + index)).ToArray();
            unregisteredPeer = new TcpClient();
            await unregisteredPeer.ConnectAsync(IPAddress.Loopback, js.BoundPort, cts.Token);
            await unregisteredPeer.GetStream().WriteAsync(
                JS.JoinProtocol.BuildServerInfoBroadcast(unregisteredGsIp, unregisteredBlob), cts.Token);

            byte[] unregisteredReport = await ReadFrameAsync(gsStream, cts.Token);
            Check(IsServerInfoReport(unregisteredReport, unregisteredGsIp, unregisteredBlob),
                "an unregistered JS TCP peer can still submit 0x50 and reach registered GS", ref checks);
            gsConsumer.OnJoinServerFrame("JoinServer", unregisteredReport);
            Check(GsInfoContains(gsConsumer, unregisteredGsIp, unregisteredBlob),
                "production GS consumer stores the unregistered sender's 0x50 report", ref checks);
            Check(UnregisteredInfoBlobs(js).TryGetValue(unregisteredGsIp, out byte[]? jsUnregisteredBlob)
                && jsUnregisteredBlob.AsSpan().SequenceEqual(unregisteredBlob),
                "real JS retains the unregistered sender's submitted blob", ref checks);

            var history = (MuServer.Protocol.ExpiringReportCache)typeof(JS.JoinServerHost)
                .GetField("_unregisteredInfoBlobs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(js)!;
            for (int index = 0; index < MuServer.Protocol.ExpiringReportCache.DefaultCapacity + 4; index++)
            {
                string address = $"10.{index >> 16}.{(index >> 8) & 255}.{index & 255}";
                history.TryAdd(address, unregisteredBlob);
                gsConsumer.OnJoinServerFrame("JoinServer", JS.JoinProtocol.BuildServerInfoBroadcast(address, unregisteredBlob));
            }
            Check(history.Snapshot().Count == 4096 && !history.Snapshot().ContainsKey(clientIp),
                "JS historical IP reports are capped and oldest client IP is evicted", ref checks);
            Check(gsConsumer.JoinServerServerInfo.Count == 4096 && !gsConsumer.JoinServerServerInfo.ContainsKey(clientIp),
                "production GS consumer caps the same report history", ref checks);
            using var replayGs = new TcpClient();
            await replayGs.ConnectAsync(IPAddress.Loopback, js.BoundPort, cts.Token);
            await replayGs.GetStream().WriteAsync(JS.JoinProtocol.BuildRegistration(
                new JS.JoinProtocol.RegistrationRequest(1, 55902, "ReplayGS", 21)), cts.Token);
            byte[] replayAck = await ReadFrameAsync(replayGs.GetStream(), cts.Token);
            Check(replayAck.AsSpan().SequenceEqual(JS.JoinProtocol.BuildRegistrationAck()),
                "new GS registration still receives ACK before report replay", ref checks);
            HashSet<string> replayed = new(StringComparer.Ordinal);
            for (int index = 0; index < 4096; index++)
            {
                byte[] replay = await ReadFrameAsync(replayGs.GetStream(), cts.Token);
                replayed.Add(JS.JoinProtocol.ReadFixedString(replay.AsSpan(3, JS.JoinProtocol.ServerInfoIpLength)));
            }
            Check(replayed.Count == 4096 && !replayed.Contains(clientIp),
                "real JS registration replays bounded history without evicted client identity", ref checks);

            Console.WriteLine($"PASS AUDIT34 CS→JS→GS: {checks} assertions; first same-IP HWID stored/broadcast once; unregistered JS 0x50 still accepted");
        }
        finally
        {
            firstClient?.Dispose();
            secondClient?.Dispose();
            unregisteredPeer?.Dispose();
            registeredGs?.Dispose();
            cts.Cancel();
            try { await Task.WhenAll(csRun, jsRun).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            cs.Dispose();
            await js.DisposeAsync().ConfigureAwait(false);
            await gsConsumer.DisposeAsync().ConfigureAwait(false);
            csLog.Dispose();
            jsLog.Dispose();
            gsLog.Dispose();
            try { Directory.Delete(testRoot, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static byte[] BuildHwidHandshake(string hardwareId)
    {
        byte[] packet = new byte[78];
        packet[0] = 0xC1;
        packet[1] = 78;
        packet[2] = 0x01;
        packet[3] = 0xFF;
        byte[] plain = new byte[74];
        Encoding.ASCII.GetBytes(hardwareId).CopyTo(plain, 0);
        ReadOnlySpan<byte> key = [0xFD, 0x48, 0xFF];
        for (int index = 0; index < plain.Length; index++)
            packet[index + 4] = (byte)(plain[index] ^ key[index % key.Length]);
        return packet;
    }

    private static byte[] HwidBlob(string hardwareId)
    {
        byte[] blob = new byte[JS.JoinProtocol.ServerInfoBlobLength];
        Encoding.ASCII.GetBytes(hardwareId).CopyTo(blob, 0);
        return blob;
    }

    private static bool IsHwidReport(byte[] frame, string ip, string hardwareId) =>
        IsServerInfoReport(frame, ip, HwidBlob(hardwareId));

    private static bool IsServerInfoReport(byte[] frame, string ip, byte[] blob) =>
        frame.Length == 0x5D && frame[0] == 0xC1 && frame[1] == 0x5D && frame[2] == 0x50
        && JS.JoinProtocol.ReadFixedString(frame.AsSpan(3, JS.JoinProtocol.ServerInfoIpLength)) == ip
        && frame.AsSpan(0x13, JS.JoinProtocol.ServerInfoBlobLength).SequenceEqual(blob);

    private static async Task<TcpClient> ConnectClientFromAsync(string sourceIp, int port, CancellationToken token)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            client.Client.Bind(new IPEndPoint(IPAddress.Parse(sourceIp), 0));
            await client.ConnectAsync(IPAddress.Loopback, port, token);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<bool> ReadGreetingAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] greeting = new byte[4];
        await stream.ReadExactlyAsync(greeting, token);
        return greeting.AsSpan().SequenceEqual(new byte[] { 0xC1, 4, 0, 1 });
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] header = new byte[2];
        await stream.ReadExactlyAsync(header, token);
        int length;
        int prefixLength;
        if (header[0] == 0xC2)
        {
            byte[] thirdByte = new byte[1];
            await stream.ReadExactlyAsync(thirdByte, token);
            byte third = thirdByte[0];
            length = (header[1] << 8) | third;
            prefixLength = 3;
            byte[] frame = new byte[length];
            header.CopyTo(frame, 0);
            frame[2] = third;
            await stream.ReadExactlyAsync(frame.AsMemory(prefixLength), token);
            return frame;
        }

        length = header[1];
        prefixLength = 2;
        byte[] c1 = new byte[length];
        header.CopyTo(c1, 0);
        await stream.ReadExactlyAsync(c1.AsMemory(prefixLength), token);
        return c1;
    }

    private sealed class Audit34BaseDirectoryScope : IDisposable
    {
        private readonly string _previous = AppContext.BaseDirectory;
        public Audit34BaseDirectoryScope(string directory) => AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", directory);
        public void Dispose() => AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", _previous);
    }

    private static async Task UntilAsync(Func<bool> predicate, CancellationToken token)
    {
        while (!predicate()) await Task.Delay(10, token);
    }

    private static int RegisteredServerCount(JS.JoinServerHost host)
    {
        FieldInfo field = typeof(JS.JoinServerHost).GetField("_servers", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("JoinServerHost._servers field missing");
        object registry = field.GetValue(host)!;
        PropertyInfo count = registry.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException("ServerRegistry.Count missing");
        return (int)count.GetValue(registry)!;
    }

    private static IReadOnlyDictionary<string, byte[]> UnregisteredInfoBlobs(JS.JoinServerHost host)
    {
        FieldInfo field = typeof(JS.JoinServerHost).GetField("_unregisteredInfoBlobs", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("JoinServerHost._unregisteredInfoBlobs field missing");
        return ((MuServer.Protocol.ExpiringReportCache)field.GetValue(host)!).Snapshot();
    }

    private static bool GsInfoContains(GS.GameServerHost host, string ip, byte[] blob) =>
        host.JoinServerServerInfo.TryGetValue(ip, out byte[]? stored) && stored.AsSpan().SequenceEqual(blob);

    private static void Check(bool condition, string message, ref int count)
    {
        count++;
        if (!condition) throw new InvalidOperationException($"AUDIT34 failed: {message}");
    }
}

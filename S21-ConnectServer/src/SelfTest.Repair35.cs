using System.Net;
using System.Net.Sockets;
using System.Reflection;
using MuServer.Protocol;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    internal static bool Repair35Regression()
    {
        bool ok = JoinIngressFraming35();
        ok &= JoinIngressDisconnect35();
        ok &= ReportCacheBounds35();
        ok &= IniAndProtocolLimit35();
        ok &= SlowHeartbeatLog35();
        return ok;
    }

    private static bool JoinIngressFraming35()
    {
        bool pass = true;
        byte[] large = new byte[4096];
        large[0] = 0xC2; large[1] = 0x10; large[2] = 0; large[3] = 0x42;
        byte[] stream = [0xC1, 4, 1, 1, .. large, 0xC1, 3, 2];
        foreach (int chunk in new[] { 1, 2, 3, 17, 4096, stream.Length })
        {
            var reader = new JoinLinkFrameReader();
            var packets = new List<byte[]>();
            for (int offset = 0; offset < stream.Length; offset += chunk)
                reader.Append(stream.AsSpan(offset, Math.Min(chunk, stream.Length - offset)),
                    (packet, _) => packets.Add(packet));
            pass &= packets.Count == 3 && packets[1].AsSpan().SequenceEqual(large) && reader.BufferedBytes == 0;
        }
        foreach (byte[] invalid in new byte[][] { [0x38, 4, 1], [0xC3, 4, 1], [0xC4, 0, 4],
                     [0xC1, 2, 1], [0xC2, 0, 2], [0xC2, 0x10, 1] })
        {
            try { new JoinLinkFrameReader().Append(invalid, (_, _) => { }); pass = false; }
            catch (InvalidDataException) { }
        }
        Report("AUDIT35 JS C1/C2 framing: fragmentation, coalescing, 4096 boundary, bad header/size", pass);
        return pass;
    }

    private static bool JoinIngressDisconnect35()
    {
        bool pass = true;
        using (var h = HostHarness.Start("js-ingress35", autoBan: false, runLoops: true))
        {
            foreach (byte[] invalid in new byte[][] { [0x38, 4, 1], [0xC1, 2, 1], [0xC2, 0x10, 1] })
            {
                h.SendGsHeartbeat(20, 70);
                h.SendJsHeartbeat(100);
                pass &= h.WaitFor(() => h.Host.VisibleServers.Count == 1);
                int connections = h.JoinPeer.Connections;
                h.JoinPeer.Send(invalid);
                pass &= h.WaitFor(() => !h.Host.JoinLinkConnected);
                pass &= h.Host.VisibleServers.Count == 0;
                pass &= h.WaitFor(() => h.Host.JoinLinkConnected && h.JoinPeer.Connections > connections, 8000);
            }
            h.JoinPeer.Send([0xC1, 4, 1]);
            Thread.Sleep(100);
            pass &= h.Host.JoinLinkConnected;
            h.JoinPeer.Send([1, 0xC2, 0, 4, 2]);
            pass &= h.WaitFor(() => PacketLog(h).Contains("JS frame received"));
            pass &= h.Host.JoinLinkConnected;
        }
        Report("AUDIT35 malformed JS frames close list gate; reconnect and valid fragmented frames recover", pass);
        return pass;
    }

    private static bool ReportCacheBounds35()
    {
        long now = 1;
        var cache = new ExpiringReportCache(2, 100, () => now);
        byte[] original = [1];
        bool pass = cache.TryAdd("a", original);
        original[0] = 9;
        now = 40;
        pass &= !cache.TryAdd("a", [2]);
        cache.TryAdd("b", [3]);
        pass &= cache.Snapshot()["a"][0] == 1;
        cache.TryAdd("c", [4]);
        pass &= cache.Snapshot().Count == 2 && !cache.Snapshot().ContainsKey("a");
        now = 140;
        pass &= cache.Snapshot().Count == 0;
        cache.Set("a", [1]);
        now = 200;
        cache.Set("a", [2]);
        now = 240;
        pass &= cache.Snapshot()["a"][0] == 2;
        now = 300;
        pass &= cache.Snapshot().Count == 0;
        Parallel.For(0, 1000, index => cache.Set(index.ToString(), [1]));
        pass &= cache.Snapshot().Count == 2;
        long firstSeenClock = 1;
        var firstSeen = new ExpiringReportCache(2, 100, () => firstSeenClock);
        firstSeen.TryAdd("client", [1]);
        firstSeenClock = 60;
        firstSeen.TryAdd("client", [2]);
        firstSeenClock = 101;
        pass &= firstSeen.Snapshot().Count == 0; // Repeats cannot pin an identity forever.
        Report("AUDIT35 report history: first-seen TTL, update TTL, capacity eviction and concurrent insert", pass);
        return pass;
    }

    private static bool IniAndProtocolLimit35()
    {
        string path = Path.Combine(Path.GetTempPath(), "cs_ini35_" + Guid.NewGuid().ToString("N") + ".ini");
        bool pass = true;
        try
        {
            foreach (int size in new[] { 4, 2048, 9216 })
            {
                File.WriteAllText(path, $"[ConnectServerInfo] ; section note\nConnectServerPortTCP = 45678\nMaximumPacketSize = {size}\n");
                ConnectServerOptions options = ConnectServerOptions.Load(path);
                pass &= options.ConnectServerPortTcp == 45678 && options.MaximumPacketSize == 2048;
            }
        }
        finally { File.Delete(path); }
        pass &= typeof(ConnectServerHost).Assembly.GetType("MuServer.ConnectServer.SelfTest") is null;
        Report("AUDIT35 INI section tail; immutable 2048 protocol gates; production assembly excludes tests", pass);
        return pass;
    }

    private static bool SlowHeartbeatLog35()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_slowlog35_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var blocked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int slow = 0;
        bool pass = false;
        Task? logging = null;
        try
        {
            string servers = Path.Combine(root, "ServerList.dat");
            File.WriteAllText(servers, "20 0 \"GS\" \"127.0.0.1\" 55901 \"SHOW\"\nend\n");
            using var log = new ServerLog(root, () =>
            {
                if (Volatile.Read(ref slow) != 0) { blocked.Set(); release.Wait(TimeSpan.FromSeconds(5)); }
                return DateTime.Now;
            });
            using var host = new ConnectServerHost(new ConnectServerOptions
            {
                ServerListPath = servers, BannedIpListPath = Path.Combine(root, "bans.txt"),
                RequireJoinServerForList = false,
            }, log);
            MethodInfo dispatch = typeof(ConnectServerHost).GetMethod("DispatchUdpFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
            byte[] heartbeat = [0xC1, 16, 1, 0, 20, 0, 70, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            Volatile.Write(ref slow, 1);
            logging = Task.Run(() => dispatch.Invoke(host, [heartbeat, 0, heartbeat.Length, (byte)1]));
            pass = blocked.Wait(2000);
            Task next = Task.Run(() => dispatch.Invoke(host, [heartbeat, 0, heartbeat.Length, (byte)1]));
            pass &= next.Wait(1000); // Fails if either nested state lock still owns the slow write.
            release.Set();
            Task.WaitAll([logging, next], 3000);
        }
        finally
        {
            release.Set();
            logging?.Wait(3000);
            Directory.Delete(root, true);
        }
        Report("AUDIT35 slow log IO does not hold the UDP heartbeat state lock", pass);
        return pass;
    }
}

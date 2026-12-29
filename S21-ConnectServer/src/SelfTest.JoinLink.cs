using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    private static bool JoinLinkGateAndRecovery()
    {
        bool pass;
        using (var h = HostHarness.Start("join-recovery", autoBan: false, runLoops: true))
        {
            h.SendGsHeartbeat(20, 70);
            h.SendJsHeartbeat(100);
            pass = h.WaitFor(() => h.Host.VisibleServers.Count == 1);
            using var client = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(client.Client, "join recovery");
            h.JoinPeer.Pause();
            pass &= h.WaitFor(() => !h.Host.JoinLinkConnected);
            h.SendGsHeartbeat(20, 70);
            h.SendJsHeartbeat(100);
            pass &= h.WaitFor(() => h.Host.VisibleServers.Count == 0);
            client.GetStream().Write([0xC1, 0x04, 0xF4, 0x06]);
            pass &= ExpectFrame(client.Client, "empty list while TCP down", out byte[] empty)
                && empty.AsSpan().SequenceEqual(new byte[] { 0xC2, 0, 7, 0xF4, 6, 0, 0 });
            client.GetStream().Write([0xC1, 0x06, 0xF4, 0x03, 20, 0]);
            pass &= ExpectSilence(client.Client, "selection while TCP down", 100);
            h.JoinPeer.Resume();
            pass &= h.WaitFor(() => h.Host.JoinLinkConnected && h.JoinPeer.Connections >= 2, 8000);
            h.SendGsHeartbeat(20, 70);
            h.SendJsHeartbeat(100);
            pass &= h.WaitFor(() => h.Host.VisibleServers.Count == 1);
            client.GetStream().Write([0xC1, 0x06, 0xF4, 0x03, 20, 0]);
            pass &= ExpectFrame(client.Client, "selection after TCP recovery", out byte[] info)
                && info.Length == 22 && info[2] == 0xF4 && info[3] == 3;
            pass &= h.ConsoleLines().Count(line => line.EndsWith("[ServerList] JoinServer online", StringComparison.Ordinal)) == 2;
            pass &= h.ConsoleLines().Count(line => line.EndsWith("[ServerList] JoinServer offline", StringComparison.Ordinal)) == 1;
        }
        Report("AUDIT34 JS TCP loss gates list+selection despite fresh UDP; reconnect restores both", pass);
        return pass;
    }

    private static bool HardwareIdWireReportOncePerIp()
    {
        bool pass;
        const string first = "0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01";
        const string second = "FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF-FFFFFFFF";
        using (var h = HostHarness.Start("hwid-wire", autoBan: false, runLoops: true))
        {
            using var a = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass = ExpectGreeting(a.Client, "first HWID report");
            a.GetStream().Write(BuildHardwareIdHandshake(first));
            pass &= h.WaitFor(() => h.JoinPeer.Frames.Length == 1);
            using var b = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(b.Client, "second HWID report");
            b.GetStream().Write([.. BuildHardwareIdHandshake(second), 0xC1, 0x04, 0xF4, 0x06]);
            pass &= ExpectFrame(b.Client, "second handshake processed", out _);
            Thread.Sleep(100);
            byte[][] frames = h.JoinPeer.Frames;
            pass &= frames.Length == 1;
            if (frames.Length > 0)
            {
                byte[] frame = frames[0];
                pass &= frame.Length == 93 && frame[0] == 0xC1 && frame[1] == 93 && frame[2] == 0x50;
                pass &= Encoding.ASCII.GetString(frame, 3, 16).TrimEnd('\0') == "127.0.0.1";
                pass &= Encoding.ASCII.GetString(frame, 19, 71) == first;
                pass &= frame.AsSpan(90, 3).SequenceEqual(new byte[3]);
            }
        }
        Report("AUDIT34 HWID wire report is 93 bytes and first-report-only per IP", pass);
        return pass;
    }

    private static byte[] BuildHardwareIdHandshake(string hardwareId)
    {
        byte[] packet = new byte[78];
        packet[0] = 0xC1; packet[1] = 78; packet[2] = 1; packet[3] = 0xFF;
        byte[] plain = new byte[74];
        Encoding.ASCII.GetBytes(hardwareId).CopyTo(plain, 0);
        byte[] key = [0xFD, 0x48, 0xFF];
        for (int index = 0; index < plain.Length; index++) packet[index + 4] = (byte)(plain[index] ^ key[index % 3]);
        return packet;
    }

    private static bool PartialClientFramesRemainValid()
    {
        bool pass = true;
        using (var h = HostHarness.Start("prefix34", autoBan: false, runLoops: true))
        {
            foreach (byte[] prefix in new byte[][] { [0xC1, 0x80, 0x12], [0xC2, 0, 0x80, 0x12] })
            {
                using var bad = ConnectWithRetry(h.Options.ConnectServerPortTcp);
                pass &= ExpectGreeting(bad.Client, "unknown head prefix");
                bad.GetStream().Write(prefix);
                pass &= ExpectClose(bad.Client, "unknown head without sub");
            }
            h.SendGsHeartbeat(20, 70);
            h.SendJsHeartbeat(100);
            pass &= h.WaitFor(() => h.Host.VisibleServers.Count == 1);
            using var good = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(good.Client, "split F4");
            good.GetStream().Write([0xC1, 0x04, 0xF4]);
            pass &= ExpectSilence(good.Client, "valid head waits for sub", 100);
            good.GetStream().Write([0x06]);
            pass &= ExpectFrame(good.Client, "split F4 response", out byte[] list)
                && list.Length >= 11 && BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(5, 2)) == 1;
            using var stalled = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(stalled.Client, "stalled F4");
            stalled.GetStream().Write([0xC1, 0x04, 0xF4]);
            pass &= h.WaitFor(() => stalled.Client.Poll(0, SelectMode.SelectRead),
                ClientSession.PartialFrameTimeoutMilliseconds + 2500);
            pass &= ExpectClose(stalled.Client, "incomplete F4 deadline");
            using var version = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(version.Client, "split 05");
            version.GetStream().Write([0xC1, 0x80, 0x05]);
            pass &= ExpectSilence(version.Client, "05 waits for whole frame", 100);
        }
        foreach (string diagnostic in BenchDiagnostics) Console.WriteLine("         " + diagnostic);
        BenchDiagnostics.Clear();
        Report("AUDIT35 unknown head rejects; legal fragments survive; stalled F4 closes within deadline", pass);
        return pass;
    }

    private static bool OptionalJoinGateAppliesToBothRequests()
    {
        bool pass;
        using (var h = HostHarness.Start("optional-join-gate", autoBan: false, runLoops: true, requireJoinServer: false))
        {
            h.JoinPeer.Pause();
            pass = h.WaitFor(() => !h.Host.JoinLinkConnected);
            h.SendGsHeartbeat(20, 70);
            h.SendJsHeartbeat(0x401); // TCP down and JS busy: both bypass only when explicitly configured.
            pass &= h.WaitFor(() => h.Host.VisibleServers.Count == 1);
            using var client = ConnectWithRetry(h.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(client.Client, "optional JoinServer gate");
            client.GetStream().Write([0xC1, 6, 0xF4, 3, 20, 0]);
            pass &= ExpectFrame(client.Client, "optional gate selects visible server", out byte[] info)
                && info.Length == 22 && info[2] == 0xF4 && info[3] == 3;
        }
        Report("AUDIT34 RequireJoinServerForList=0 applies equally to listing and selection", pass);
        return pass;
    }
}

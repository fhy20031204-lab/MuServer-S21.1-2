using System.Text.Json;
using System.Net;
using System.Net.Sockets;

namespace MuServer.ConnectServer;

internal static partial class SelfTest
{
    private static bool RemainingGapRegression()
    {
        bool ok = UdpTailRegression();
        ok &= StatusLivenessRegression();
        ok &= AdmissionRollbackRegression();
        ok &= AdmissionCancellationRegression();
        ok &= SendFailureAuditRegression();
        ok &= BackgroundRestartRegression();
        ok &= LogRolloverRegression();
        ok &= ConcurrentDisposeRegression();
        return ok;
    }

    private static bool LogRolloverRegression()
    {
        string root = Path.Combine(Path.GetTempPath(), "cs_rollover_" + Guid.NewGuid().ToString("N"));
        DateTime now = new(2026, 10, 26, 23, 59, 59);
        bool pass;
        try
        {
            using (var log = new ServerLog(root, () => now))
            {
                log.Info("before midnight");
                log.Packet("before midnight packet");
                now = now.AddSeconds(2);
                log.Info("after midnight");
                log.Packet("after midnight packet");
                log.Dispose();
                log.Dispose();
            }
            pass = ReadShared(Path.Combine(root, "LOG", "2026-10-26.txt")).Contains("before midnight")
                && !ReadShared(Path.Combine(root, "LOG", "2026-10-26.txt")).Contains("after midnight")
                && ReadShared(Path.Combine(root, "LOG", "2026-10-27.txt")).Contains("after midnight")
                && ReadShared(Path.Combine(root, "PACKET_LOG", "2026-10-27.txt")).Contains("after midnight packet");
        }
        finally { Directory.Delete(root, true); }
        Report("A-26 both log files rotate across midnight without restarting", pass);
        return pass;
    }

    private static bool ConcurrentDisposeRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("dispose-race", autoBan: false))
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                using var peer = new TcpClient();
                peer.Connect((IPEndPoint)listener.LocalEndpoint);
                using TcpClient accepted = listener.AcceptTcpClient();
                ClientSession session = harness.Host.RegisterTestSession(accepted);
                int winners = 0;
                Parallel.For(0, 64, _ => { if (session.TryDispose()) { Interlocked.Increment(ref winners); } });
                pass = winners == 1 && harness.Host.SessionCount == 0;
            }
            finally { listener.Stop(); }
        }
        Report("DISP-02 concurrent close has exactly one owner", pass);
        return pass;
    }

    private static bool BackgroundRestartRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("supervisor", autoBan: false))
        using (var cancellation = new CancellationTokenSource())
        {
            int attempts = 0;
            Task task = harness.Host.Supervise("test-reload", cancellation.Token, async () =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw new InvalidOperationException("injected reload failure");
                }
                await Task.Delay(Timeout.Infinite, cancellation.Token);
            });
            pass = harness.WaitFor(() => Volatile.Read(ref attempts) == 2, 4000);
            pass &= !task.IsCompleted && MainLog(harness).Contains("test-reload' failed, restarting");
            cancellation.Cancel();
            pass &= task.Wait(3000) && !task.IsFaulted;
        }
        Report("RELOAD-01 unexpected background exception restarts the loop and cancellation joins it", pass);
        return pass;
    }

    private static bool AdmissionRollbackRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("admission-rollback", autoBan: false, runLoops: true, maxIpConnection: 1))
        {
            harness.Host.SessionAdmissionHook = () => throw new IOException("injected session constructor failure");
            using (TcpClient failed = ConnectWithRetry(harness.Options.ConnectServerPortTcp))
            {
                pass = ExpectClose(failed.Client, "admission failure closes socket");
            }
            pass &= harness.WaitFor(() => harness.Host.GetIpCount(IPAddress.Loopback) == 0);
            harness.Host.SessionAdmissionHook = null;
            using TcpClient next = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass &= ExpectGreeting(next.Client, "next admission after constructor failure");
        }
        Report("CNT-01 construction failure rolls back IP count and permits the next connection", pass);
        return pass;
    }

    private static bool AdmissionCancellationRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("admission-cancel", autoBan: false, runLoops: false))
        using (var cancellation = new CancellationTokenSource())
        {
            harness.Host.SessionAdmissionHook = cancellation.Cancel;
            Task run = harness.Host.RunAsync(cancellation.Token);
            using TcpClient client = ConnectWithRetry(harness.Options.ConnectServerPortTcp);
            pass = ExpectClose(client.Client, "cancel between accept and registration");
            pass &= run.Wait(3000);
            harness.Host.Dispose();
            pass &= harness.Host.SessionCount == 0 && harness.Host.GetIpCount(IPAddress.Loopback) == 0;
        }
        Report("ACC-02 cancellation inside admission leaves no session or IP reservation", pass);
        return pass;
    }

    private static bool SendFailureAuditRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("send-failure", autoBan: false, disconnectLog: true))
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                using var peer = new TcpClient();
                peer.Connect((IPEndPoint)listener.LocalEndpoint);
                using TcpClient accepted = listener.AcceptTcpClient();
                ClientSession session = harness.Host.RegisterTestSession(accepted);
                // Inject at the write boundary; a real RST can race with a
                // successful kernel-buffered send and would make this flaky.
                session.SimulatedSendFailures = 1;
                session.WriteAsync([0xC1, 4, 0, 1]).GetAwaiter().GetResult();
                pass = session.IsDisposed && MainLog(harness).Contains("(CSocketManager::DataSend,480)");
            }
            finally { listener.Stop(); }
        }
        Report("B-22 injected WSASend failure closes once and records DataSend/480", pass);
        return pass;
    }

    private static bool UdpTailRegression()
    {
        bool pass = true;
        var reader = new UdpFrameReader();
        var heads = new List<byte>();
        int errors = 0;
        void Dispatch(byte[] _, int offset, int size, byte head) => heads.Add(head);
        void Append(byte[] data) => reader.Append(data, _ => errors++, (_, _, _) => errors++, Dispatch, () => errors++);
        try
        {
            // Both heads must survive: _count becomes the remaining byte count
            // after the first frame, whereas offset still indexes the whole buffer.
            Append([0xC1, 4, 1, 0, 0xC1, 4, 2, 0]);
            pass &= heads.SequenceEqual(new byte[] { 1, 2 });
            heads.Clear();

            // A one-byte tail at the last buffer position must be retained,
            // without reading its absent length bytes or stale buffer contents.
            byte[] boundary = new byte[4096];
            boundary[0] = 0xC2;
            boundary[1] = 0x0F;
            boundary[2] = 0xFF;
            boundary[3] = 3;
            boundary[^1] = 0xC2;
            Append(boundary);
            pass &= reader.BufferedBytes == 1 && heads.SequenceEqual(new byte[] { 3 });
            Append([0, 4, 4]);
            pass &= reader.BufferedBytes == 0 && heads.SequenceEqual(new byte[] { 3, 4 });

            // A too-large datagram is a receive error, never a valid prefix
            // heartbeat followed by silently discarded bytes.
            reader.Reset();
            heads.Clear();
            byte[] overflow = new byte[4097];
            overflow[0] = 0xC2;
            overflow[1] = 0x10;
            overflow[3] = 1;
            Append(overflow);
            pass &= heads.Count == 0 && reader.BufferedBytes == 0 && errors == 1;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"         UDP boundary threw: {exception.GetType().Name}: {exception.Message}");
            pass = false;
        }

        Report("D-12 UDP tails (second head, 4095+1 boundary, oversized datagram flush)", pass);
        return pass;
    }

    private static bool StatusLivenessRegression()
    {
        bool pass;
        using (HostHarness harness = HostHarness.Start("status-liveness", autoBan: false, runLoops: true))
        {
            string path = Path.Combine(harness.Root, "runtime", "status.json");
            string? UpdatedAt()
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                    return doc.RootElement.GetProperty("updatedAt").GetString();
                }
                catch (IOException) { return null; }
                catch (JsonException) { return null; }
            }

            pass = harness.WaitFor(() => UpdatedAt() is not null);
            string? before = UpdatedAt();
            pass &= harness.WaitFor(() => UpdatedAt() is string current && current != before, 4000);
            harness.Host.Dispose();
            using JsonDocument stopped = JsonDocument.Parse(File.Exists(path) ? File.ReadAllText(path) : "{}");
            pass &= stopped.RootElement.TryGetProperty("running", out JsonElement running) && !running.GetBoolean();
        }

        Report("STATUS-01 isolated, periodic liveness snapshot and stopped marker", pass);
        return pass;
    }
}

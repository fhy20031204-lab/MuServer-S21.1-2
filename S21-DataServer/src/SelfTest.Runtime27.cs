using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.DataServer;

internal static class SelfTestRuntime27
{
    public static async Task RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "MuServer.DsRuntime27", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        VerifyConfigBounds(root);
        VerifyLogBounds(root);
        await VerifyConnectionLifetimeAsync(root).ConfigureAwait(false);
        Console.WriteLine("RUNTIME27 PASSED: config bounds, log retention, connection cap, absolute registration deadline, concurrent disposal");
    }

    private static void VerifyConfigBounds(string root)
    {
        string path = Path.Combine(root, "bounds.ini");
        foreach ((string key, string invalid) in new[] { ("MaxConnections", "0"), ("RegistrationTimeoutSeconds", "0"),
                     ("DbConnectionTimeoutSeconds", "0"), ("DbConnectRetryCount", "4"), ("MaxConnections", "typo") })
        {
            File.WriteAllText(path, $"[DataServerInfo]\n{key}={invalid}\n");
            bool rejected = false;
            try { DataServerOptions.Load(path); }
            catch (ArgumentException error) { rejected = error.Message.Contains(key); }
            Check(rejected, $"invalid {key} is rejected explicitly");
        }
        File.WriteAllText(path, "[DataServerInfo]\nDbConnectionTimeoutSeconds=5\nDbConnectRetryCount=2\nMaxConnections=3\nRegistrationTimeoutSeconds=2\n");
        DataServerOptions options = DataServerOptions.Load(path);
        Check(options.DbConnectionTimeoutSeconds == 5 && options.DbConnectRetryCount == 2
            && options.MaxConnections == 3 && options.RegistrationTimeoutSeconds == 2, "governance options are loaded");
    }

    private static void VerifyLogBounds(string root)
    {
        string directory = Path.Combine(root, "rotation");
        Directory.CreateDirectory(Path.Combine(directory, "PACKET_LOG"));
        string unrelated = Path.Combine(directory, "PACKET_LOG", "operator-notes.txt");
        File.WriteAllText(unrelated, "preserve");
        using (var log = new ServerLog(directory, maxFileBytes: 512, retainedFiles: 3))
        {
            for (int i = 0; i < 20; i++) log.Packet($"{i:D2}:" + new string('x', 300));
            log.Packet(new string('界', 2000));
            log.Packet("19:latest");
        }
        string[] files = Directory.GetFiles(Path.Combine(directory, "PACKET_LOG"), "*.txt")
            .Where(path => path != unrelated).ToArray();
        Check(files.Length == 3 && files.All(path => new FileInfo(path).Length <= 512), "rotated logs obey size and retention bounds");
        Check(files.Any(path => File.ReadAllText(path).Contains("19:")), "newest log entry survives rotation");
        Check(File.ReadAllText(unrelated) == "preserve", "unrelated log directory files survive retention");
    }

    private static async Task VerifyConnectionLifetimeAsync(string root)
    {
        using var log = new ServerLog(Path.Combine(root, "lifetime"));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new DataServerHost(new DataServerOptions
        { ListenPort = 0, UseControlIp = false, CaptureOnly = true, MaxConnections = 1, RegistrationTimeoutSeconds = 1 }, log);
        Task running = host.RunAsync(deadline.Token);
        try
        {
            using var first = new TcpClient();
            await first.ConnectAsync(IPAddress.Loopback, host.BoundPort, deadline.Token);
            // A partial frame proves that the deadline is not an idle timeout reset by traffic.
            await first.GetStream().WriteAsync(new byte[] { 0x38, 68, 0 }, deadline.Token);
            await Task.Delay(100, deadline.Token);
            using var excess = new TcpClient();
            await excess.ConnectAsync(IPAddress.Loopback, host.BoundPort, deadline.Token);
            await ExpectClosedAsync(excess, deadline.Token);
            await ExpectClosedAsync(first, deadline.Token);
            await Task.Delay(50, deadline.Token);
            using var registered = new TcpClient();
            await registered.ConnectAsync(IPAddress.Loopback, host.BoundPort, deadline.Token);
            byte[] request = new byte[58];
            request[0] = 0xC1; request[1] = 58; request[2] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4), 55901);
            DataProtocol.WriteFixedString(request.AsSpan(6, 50), "Runtime27");
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(56), 20);
            await registered.GetStream().WriteAsync(request, deadline.Token);
            var reply = new byte[8];
            await registered.GetStream().ReadExactlyAsync(reply, deadline.Token);
            // 旧季 C1 注册回 SDHP_RESULT 8B（C1 08 00 01 + ItemCount），不是回显请求。
            Check(reply[0] == 0xC1 && reply[1] == 8 && reply[2] == 0 && reply[3] == 1,
                "legacy C1 registration answers with SDHP_RESULT (8B, C1 08 00 01)");
            Check(host.ServerCount == 1, "registration releases the pre-registration deadline");
            await Task.Delay(1200, deadline.Token);
            Check(registered.Client.Poll(0, SelectMode.SelectRead) == false, "registered socket stays open after deadline");
            await Task.WhenAll(host.DisposeAsync().AsTask(), host.DisposeAsync().AsTask()).WaitAsync(deadline.Token);
            await running.WaitAsync(deadline.Token);
            await ExpectClosedAsync(registered, deadline.Token);
            Check(host.ServerCount == 0, "shutdown waits for connection cleanup");
        }
        finally
        {
            deadline.Cancel();
            await running.ConfigureAwait(false);
        }
    }

    private static async Task ExpectClosedAsync(TcpClient client, CancellationToken token)
    {
        var bytes = new byte[1];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try { Check(await client.GetStream().ReadAsync(bytes, timeout.Token) == 0, "socket closed without unexpected payload"); }
        catch (IOException) { /* TCP reset is also a closed connection. */ }
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException("Runtime27: " + message); }
}

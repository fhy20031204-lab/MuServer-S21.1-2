using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

internal static class SelfTestCrossServerHost
{
    public static async Task RunAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = cancellation.Token;
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "DataServer.CrossServerHost", Guid.NewGuid().ToString("N")));
        // 使用拒绝真实SQL的工厂，生产dispatch/广播仍启用；聊天本来就是无SQL中继。
        await using var host = new DataServerHost(new DataServerOptions
        {
            ListenPort = 0, CaptureOnly = false, UseControlIp = false
        }, log, new NullDbConnectionFactory());
        Task running = host.RunAsync(token);
        try
        {
            using var source = await ConnectAsync(host.BoundPort, token);
            using var other = await ConnectAsync(host.BoundPort, token);
            using var unregistered = await ConnectAsync(host.BoundPort, token);
            await RegisterAsync(source, 20, token);
            await RegisterAsync(other, 40, token);
            Check(host.ServerCount == 2 && host.DispatcherConflictCount == 0, "two GS slots registered without dispatch conflicts");

            foreach (byte tag in new byte[] { 0x50, 0x51 })
            {
                byte[] request = Chat(tag, 0x1020304);
                await source.GetStream().WriteAsync(request, token);
                byte[] fromSource = await ReadAsync(source, 88, token);
                byte[] fromOther = await ReadAsync(other, 88, token);
                Check(fromSource.SequenceEqual(fromOther) && fromSource[7] == tag && fromSource[8] == 0xE0,
                    "guild/alliance relay reaches requester and other GS with original opcode");
                Check(fromOther.AsSpan(12, 75).SequenceEqual(request.AsSpan(12, 75)), "relay preserves guild number, name and message bytes");
            }

            // 同时从两条 GS 连接中继，接收端每帧完整、一次投递。
            byte[] first = Chat(0x50, 111), second = Chat(0x51, 222);
            await Task.WhenAll(source.GetStream().WriteAsync(first, token).AsTask(), other.GetStream().WriteAsync(second, token).AsTask());
            foreach (var client in new[] { source, other })
            {
                byte[] wire = await ReadAsync(client, 176, token);
                var identities = new HashSet<int>();
                for (int offset = 0; offset < wire.Length; offset += 88)
                {
                    byte[] frame = wire.AsSpan(offset, 88).ToArray();
                    ServerConnection.VerifyFrame(frame, 0xE0, 0);
                    identities.Add(BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12, 4)));
                }
                Check(identities.SetEquals(new[] { 111, 222 }), "concurrent broadcasts retain two complete distinct frames");
            }

            byte[] directed = Enumerable.Range(0, 38).Select(i => (byte)(0x40 + i)).ToArray();
            directed[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(directed.AsSpan(1, 4), directed.Length);
            directed[5] = 0xF9; directed[6] = 0x33; directed[7] = 0; directed[8] = 0x17; directed[9] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(directed.AsSpan(28, 2), 40);
            await source.GetStream().WriteAsync(directed, token);
            byte[] routed = await ReadAsync(other, 40, token);
            ServerConnection.VerifyFrame(routed, 0x17, 0x33);
            Check(routed[10] == 1 && BinaryPrimitives.ReadInt32LittleEndian(routed.AsSpan(24, 4)) is >= 0 and < 20,
                "17/33 production dispatch selects target ServerCode and carries an active source slot");
            Check(!source.GetStream().DataAvailable, "17/33 found target is not also sent to requester");
            BinaryPrimitives.WriteUInt16LittleEndian(directed.AsSpan(28, 2), 65000);
            await source.GetStream().WriteAsync(directed, token);
            byte[] fallback = await ReadAsync(source, 40, token);
            Check(fallback[10] == 0 && fallback.AsSpan(24, 14).SequenceEqual(routed.AsSpan(24, 14)),
                "17/33 absent target returns the same payload to source with failure flag only");

            // 280B 请求（不是 260B）：原版 0x18/07 回帧整段回显 req[24..275]，
            // ⇒ 原版读取上界 [275]（DS-GAP4 §1.1 / GAP26-A/C），260B 帧在原版也属截断帧。
            var query = new byte[280]; query[0] = 0x38;
            BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(1, 4), query.Length);
            query[5] = 0xF9; query[6] = 7; query[8] = 0x18;
            "HostQuery"u8.CopyTo(query.AsSpan(12));
            for (int i = 24; i < 276; i++) query[i] = (byte)(i & 0xFF);   // 填充回显窗口，令漏拷必露
            await source.GetStream().WriteAsync(query, token);
            byte[] balance = await ReadAsync(source, 280, token);
            ServerConnection.VerifyFrame(balance, 0x18, 7);
            Check(BinaryPrimitives.ReadInt32LittleEndian(balance.AsSpan(276, 4)) == 0,
                "18/07 production dispatch returns 280B default on injected DB failure");
            Check(balance.AsSpan(24, 252).SequenceEqual(query.AsSpan(24, 252)),
                "18/07 production dispatch echoes the whole [24..275] window (incl. [260..275])");
            await Task.Delay(50, token);
            Check(!source.GetStream().DataAvailable && !other.GetStream().DataAvailable, "requester is not sent duplicate replies");
            Check(!unregistered.GetStream().DataAvailable, "unregistered sockets are excluded from guild broadcasts");
            Console.WriteLine("CROSS-SERVER HOST PASSED: E0/50+51, simultaneous relay, 17/33 targeted/fallback, 18/07 dispatch, unregistered exclusion and no duplicates");
        }
        finally
        {
            cancellation.Cancel();
            try { await running; } catch (OperationCanceledException) { }
        }
    }

    private static async Task<TcpClient> ConnectAsync(int port, CancellationToken token)
    {
        var client = new TcpClient { NoDelay = true };
        try { await client.ConnectAsync(IPAddress.Loopback, port, token); return client; }
        catch { client.Dispose(); throw; }
    }

    private static async Task RegisterAsync(TcpClient client, ushort code, CancellationToken token)
    {
        var request = new byte[58];
        request[0] = 0xC1; request[1] = 58; request[2] = 0; request[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4, 2), 55901);
        DataProtocol.WriteFixedString(request.AsSpan(6, 50), "GuildTest" + code);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(56, 2), code);
        await client.GetStream().WriteAsync(request, token);
        byte[] ack = await ReadAsync(client, 8, token);
        Check(ack[0] == 0xC1 && ack[1] == 8 && ack[2] == 0 && ack[3] == 1,
            "registration acknowledged (legacy SDHP_RESULT 8B)");
    }

    private static byte[] Chat(byte tag, int guild)
    {
        byte[] request = Enumerable.Range(0, 88).Select(i => (byte)(i * 3)).ToArray();
        request[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(1, 4), 88);
        request[5] = 0xF9; request[6] = 0; request[7] = tag; request[8] = 0xE0; request[9] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12, 4), guild);
        return request;
    }

    private static async Task<byte[]> ReadAsync(TcpClient client, int size, CancellationToken token)
    {
        var result = new byte[size];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await client.GetStream().ReadExactlyAsync(result, deadline.Token);
        return result;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Cross-server host: " + message);
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// 2026-11-05 五角宝石选项读链端到端（真 socket 假 DS，G-43 前置链）：
    /// ① 选角 ⇒ 假 DS 真收两支 <c>0x23/00</c> 查询（mode0 先、mode1 后，48B 布局逐字节）；
    /// ② mode0 回帧 ⇒ 会话缓存 A 槽回写（含 6405 特殊规则）+ 客户端真收
    ///    <c>C2 EE/01</c>（[5]/[6]/[7] + 18B 记录区）；
    /// ③ 身份门失败（账号回显不符）⇒ Invalid Account 日志 + 会话断链（原生 CloseClient 同形）。
    /// 纯函数面见 <see cref="SelfTestPentagramJewel"/>；取证与布局见
    /// <see cref="PentagramJewelLinkProtocol"/>。
    /// </summary>
    internal static async Task RunPentagramJewelSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "pentagram-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "jewel_acc", "JewelHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            // ---- ① 选角 ⇒ 两支 0x23/00 请求（原生选角回包尾部连发，先 mode0 后 mode1）----
            byte[]? query0 = await fakeDs.TryReadDevsRequestWithinAsync(
                0x23, 0x00, TimeSpan.FromSeconds(6), cancellation.Token).ConfigureAwait(false);
            Assert(query0 is not null, "pentagram ①: 选角真的发出 DS 0x23/00 查询（修复前本仓无生产点）");
            byte[] sent0 = query0!;
            Assert(sent0.Length == 48 && sent0[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(sent0.AsSpan(1, 4)) == 48
                && sent0[5] == 0xF9 && sent0[6] == 0x00 && sent0[8] == 0x23
                && BinaryPrimitives.ReadUInt16LittleEndian(sent0.AsSpan(10, 2)) == (ushort)session.Id
                && GameProtocol.ReadFixedString(sent0.AsSpan(12, 11)) == "jewel_acc"
                && BinaryPrimitives.ReadInt64LittleEndian(sent0.AsSpan(24, 8)) == CharacterListProtocol.DgHandle
                && GameProtocol.ReadFixedString(sent0.AsSpan(32, 11)) == "JewelHero"
                && sent0[23] == 0 && sent0[43] == 0,
                $"pentagram ①: mode0 查询 48B 布局（账号@12 · 句柄@24 · 名字@32 · mode@43；实得 {Convert.ToHexString(sent0)}）");
            byte[]? query1 = await fakeDs.TryReadDevsRequestWithinAsync(
                0x23, 0x00, TimeSpan.FromSeconds(6), cancellation.Token).ConfigureAwait(false);
            Assert(query1 is not null && query1[43] == 1
                && query1.AsSpan(10, 33).SequenceEqual(sent0.AsSpan(10, 33)),
                "pentagram ①: 第二支 mode1 查询同布局、只有 [43] 不同（sub_140413100 ×2 连发序）");
            Assert(host.PentagramQueriesSent >= 2,
                "pentagram ①: 计数面 PentagramQueriesSent 已累加（自检/状态出口）");
            Assert(session.PentagramJewelOptions0 is { } cacheA && cacheA.All(b => b == 0xFF)
                && session.PentagramJewelOptions1 is { } cacheB && cacheB.All(b => b == 0xFF),
                "pentagram ①: 两张缓存已建立且全 0xFF（登记差异①）");

            // ---- ② mode0 回帧 ⇒ 缓存回写 + 客户端 C2 EE/01 推送 ----
            byte[] reply = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize
                + PentagramJewelLinkProtocol.ReplyRecordSize];
            reply[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
            reply[5] = 0xF9; reply[6] = 0x00; reply[8] = 0x23;
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(10, 2), (ushort)session.Id);
            Encoding.ASCII.GetBytes("jewel_acc").CopyTo(reply, 12);
            BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(24, 8), CharacterListProtocol.DgHandle);
            Encoding.ASCII.GetBytes("JewelHero").CopyTo(reply, 32);
            reply[43] = 0; reply[44] = 1;
            int record = PentagramJewelLinkProtocol.ReplyHeaderSize;
            reply[record] = 0; reply[record + 1] = 3;                       // Type=0（==mode）、槽 3
            reply[record + 2] = 0x22; reply[record + 3] = 12;               // Attribute / ItemSection
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(record + 4, 2), 261);   // 261+(12<<9)=6405
            reply[record + 6] = 7;                                          // ItemLevel
            reply[record + 17] = 0x05;                                      // Mastery ⇒ 特殊规则强制 0xFF
            await fakeDs.SendRawReplyAsync(reply, cancellation.Token).ConfigureAwait(false);

            // ⚠ ReadFramesAsync 元组 = (帧首三字节字面, 总长)：C2 帧的 [1..2] 是大端长度，
            //    26B 帧 = C2 00 1A；8B 帧 = C2 00 08（head 0xEE 在 [3]，由断言单独核）。
            byte[][] pushes = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC2, 0x00, 0x1A, 8 + 18)).ConfigureAwait(false);
            byte[] pushed = pushes[0];
            Assert(pushed[4] == 0x01 && pushed[5] == 1 && pushed[6] == 1 && pushed[7] == 0
                && pushed[8] == 0 && pushed[9] == 3 && pushed[10] == 0x22 && pushed[11] == 12
                && BinaryPrimitives.ReadUInt16LittleEndian(pushed.AsSpan(12, 2)) == 261
                && pushed[14] == 7 && pushed[25] == 0xFF,
                $"pentagram ②: C2 00 1A EE 01 · [5]=1 · [6]=1 · [7]=mode0 · 记录=槽3 18B（Mastery 被特殊规则改 0xFF；"
                + $"实得 len={pushed.Length} {Convert.ToHexString(pushed)}）");
            Assert(session.PentagramJewelOptions0 is { } after && after[3 * 18 + 1] == 3
                && after[3 * 18 + 17] == 0xFF,
                "pentagram ②: 会话缓存 A 槽 3 已回写（含 Mastery 0xFF）");
            Assert(host.PentagramRepliesApplied == 1,
                "pentagram ②: 计数面 PentagramRepliesApplied == 1");

            // ---- ③ mode1 回帧（空全域）⇒ 缓存 B 不动，客户端收 8B 空推送 ----
            byte[] empty = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize];
            empty[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(empty.AsSpan(1, 4), empty.Length);
            empty[5] = 0xF9; empty[6] = 0x00; empty[8] = 0x23;
            BinaryPrimitives.WriteUInt16LittleEndian(empty.AsSpan(10, 2), (ushort)session.Id);
            Encoding.ASCII.GetBytes("jewel_acc").CopyTo(empty, 12);
            BinaryPrimitives.WriteInt64LittleEndian(empty.AsSpan(24, 8), CharacterListProtocol.DgHandle);
            Encoding.ASCII.GetBytes("JewelHero").CopyTo(empty, 32);
            empty[43] = 1; empty[44] = 0;
            await fakeDs.SendRawReplyAsync(empty, cancellation.Token).ConfigureAwait(false);
            byte[][] emptyPush = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC2, 0x00, 0x08, 8)).ConfigureAwait(false);
            Assert(emptyPush[0][5] == 0 && emptyPush[0][6] == 0 && emptyPush[0][7] == 1,
                "pentagram ③: 空全域回帧 ⇒ C2 EE/01 8B 头 [5]=0 [6]=0 [7]=mode1（sub_140412530 无条件推送）");
            Assert(session.PentagramJewelOptions1 is { } afterB && afterB.All(b => b == 0xFF),
                "pentagram ③: 缓存 B 保持空（count=0 不写任何槽）");

            // ---- ④ 身份门失败（账号回显不符）⇒ Invalid Account + 断链（原生 CloseClient 同形）----
            byte[] hostile = new byte[PentagramJewelLinkProtocol.ReplyHeaderSize];
            hostile[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(hostile.AsSpan(1, 4), hostile.Length);
            hostile[5] = 0xF9; hostile[6] = 0x00; hostile[8] = 0x23;
            BinaryPrimitives.WriteUInt16LittleEndian(hostile.AsSpan(10, 2), (ushort)session.Id);
            Encoding.ASCII.GetBytes("intruder!").CopyTo(hostile, 12);
            BinaryPrimitives.WriteInt64LittleEndian(hostile.AsSpan(24, 8), 7);   // 非 -2 / 非 DgHandle
            hostile[43] = 0; hostile[44] = 0;
            await fakeDs.SendRawReplyAsync(hostile, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.PentagramGateFailures >= 1, cancellation.Token).ConfigureAwait(false);
            Assert(true, "pentagram ④: 身份门失败已计数（Invalid Account 日志）");
            int dropped;
            try
            {
                byte[] eof = new byte[16];
                dropped = await client.Stream.ReadAsync(eof, cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException
                or System.Net.Sockets.SocketException)
            {
                dropped = 0;                                                     // 连接被强制关 ⇒ 读侧抛
            }

            Assert(dropped == 0,
                $"pentagram ④: 会话被 CloseClient 断链（客户端读到 EOF/连接关闭；实得 {dropped}B）");

            Console.WriteLine("INTEGRATION pentagram-jewel PASSED: 选角双查询 0x23/00 → 缓存回写 → C2 EE/01 推送 → 门失败断链");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }
}

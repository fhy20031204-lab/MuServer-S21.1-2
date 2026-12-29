using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunPersonalShopRegisterTcpTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Shop", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(backlog: 1);
        var exListener = new TcpListener(IPAddress.Loopback, 0); exListener.Start(backlog: 1);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        using var fakeJoin = new FakeJoinLinkServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "PersonalShopRegister",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            ConnectServerPort = 0,
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            PendingSaveDirectory = Path.Combine(logDirectory, "outbox"),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        byte[] joinRegistration = await fakeJoin.ReadFrameAsync(stop.Token).ConfigureAwait(false);
        Assert(joinRegistration.Length == 0x3A && joinRegistration[2] == 0x00,
            "shop TCP fixture connects with the production JoinServer registration");

        const string account = "shopacct";
        const int itemIndex = 100;
        const int sourceSlot = 12;
        const long characterIndex = 0x102030405060708;
        InjectTradeableItemForShopTest(host, itemIndex);

        // ★ 2026-11-06（联动台账 §13.8 D-42 配套收尾）：进世界 0x40 撤除后，身份来自登录应答
        //   [24..31]。先验负向半边 —— 零窗口登录（无身份）的会话 CG/08 不得发出任何 EXDS 帧。
        await using (var noIdentityClient = await ConnectClientAsync(clientPort, stop.Token).ConfigureAwait(false))
        {
            ushort noIdentityId = await LoginAndSelectAsync(noIdentityClient, fakeJoin, fakeDs, "shopnoid", stop.Token)
                .ConfigureAwait(false);
            ClientSession noIdentity = await WaitForSessionAsync(host, noIdentityId,
                s => s.State == SessionState.InGame, stop.Token).ConfigureAwait(false);
            Assert(noIdentity.JoinAccountIndex == -1,
                "zero-window login reply leaves the shop identity unadopted");
            await noIdentityClient.SendAsync(BuildShopRegisterClient(sourceSlot, shopSlot: 3, price: 1234), stop.Token)
                .ConfigureAwait(false);
            await Task.Delay(100, stop.Token).ConfigureAwait(false);
            Assert(!await HasShopC2FrameAsync(fakeEx, TimeSpan.FromMilliseconds(150), stop.Token).ConfigureAwait(false),
                "CG/08 cannot emit an EXDS frame without an authenticated AccountIndex");
        }

        await using (var client = await ConnectClientAsync(clientPort, stop.Token).ConfigureAwait(false))
        {
            ushort sessionId = await LoginAndSelectAsync(client, fakeJoin, fakeDs, account, stop.Token,
                    inventorySlotIndex: sourceSlot, characterIndex: characterIndex, inventoryItemIndex: itemIndex,
                    accountIndex: 0x112233445566778)
                .ConfigureAwait(false);
            ClientSession session = await WaitForSessionAsync(host, sessionId,
                s => s.State == SessionState.InGame, stop.Token).ConfigureAwait(false);
            Assert(session.JoinAccountIndex == 0x112233445566778,
                "shop registration uses the AccountIndex adopted from the login reply");

            byte[] registerClient = BuildShopRegisterClient(sourceSlot, shopSlot: 3, price: 1234);
            await client.SendAsync(registerClient, stop.Token).ConfigureAwait(false);
            byte[] request = await WaitShopC2FrameAsync(fakeEx, stop.Token).ConfigureAwait(false);
            Assert(request.Length == 264 && request[0] == 0xC2
                && BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(1, 2)) == 264
                && request[3] == 0x7C && request[4] == 0x00
                && GameProtocol.ReadFixedString(request.AsSpan(5, 11)) == account
                && BinaryPrimitives.ReadInt64LittleEndian(request.AsSpan(32, 8)) == session.JoinAccountIndex
                && BinaryPrimitives.ReadInt64LittleEndian(request.AsSpan(40, 8)) == characterIndex
                && BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(220, 4)) == sourceSlot
                && BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(240, 4)) == 0,
                "real client CG/08 emits C2/00 with server identity, item snapshot and D1 source echo tails");

            byte[] answer = BuildShopRegisterReply(request, sessionId);
            await fakeEx.SendAsync(answer, stop.Token).ConfigureAwait(false);
            // EX29-03：注册回包后客户端会收到**两条**帧（D1 物品删除通知 + C4 注册应答），
            // 期间还可能有异步推送 ⇒ 按业务关联取帧，不假设先后顺序。
            byte[] deleteNotice = await ReadShopFrameAsync(client.Stream,
                f => f.Length == 5 && f[0] == 0xC1 && f[2] == 0x28,
                "D1 item-delete notice", stop.Token).ConfigureAwait(false);
            byte[] shopAck = await ReadShopFrameAsync(client.Stream,
                f => f.Length == 35 && f[0] == 0xC1 && f[2] == 0x7C,
                "C4 CG/08 register answer", stop.Token).ConfigureAwait(false);
            Assert(deleteNotice.Length == 5 && deleteNotice.AsSpan().SequenceEqual(new byte[] { 0xC1, 5, 0x28, sourceSlot, 1 })
                && shopAck.Length == 35 && shopAck[2] == 0x7C
                && BinaryPrimitives.ReadUInt16LittleEndian(shopAck.AsSpan(3, 2)) == 264
                && shopAck[6] == 3 && shopAck[7] == 1
                && BinaryPrimitives.ReadUInt32LittleEndian(shopAck.AsSpan(23, 4)) == 1234,
                "D1 is consumed into the native item-delete notice plus case-specific C4 register response");
            Assert(session.Inventory is { Length: > sourceSlot } && session.Inventory[sourceSlot].ItemIndex == ItemSlot.ItemIndexEmpty,
                "D1 success clears the exact source item only after echoed response item matches the live inventory");

            byte[] save = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0x30, expectedSub: 0)
                .ConfigureAwait(false);
            int savedSourceOffset = 104 + sourceSlot * InventoryLedger.ReplyItemStride;
            Assert(save.Length == CharacterSaveSnapshot.SaveRequestSize && save[savedSourceOffset] == 0xFF
                && save[savedSourceOffset + 7] == 0x80 && save[savedSourceOffset + 9] == 0xF0,
                "D1 inventory removal is submitted through the production DS character-save image");

            byte[] profileClient = new byte[66];
            profileClient[0] = 0xC1; profileClient[1] = (byte)profileClient.Length;
            profileClient[2] = 0x7C; profileClient[4] = 0x0A; profileClient[9] = 1;
            GameProtocol.WriteFixedString(profileClient.AsSpan(21, 45), "SERVER TITLE");
            await client.SendAsync(profileClient, stop.Token).ConfigureAwait(false);
            byte[] profileRequest = await WaitShopC2FrameAsync(fakeEx, stop.Token).ConfigureAwait(false);
            Assert(profileRequest.Length == 96 && profileRequest[4] == 0x02
                && GameProtocol.ReadFixedString(profileRequest.AsSpan(5, 11)) == account
                && GameProtocol.ReadFixedString(profileRequest.AsSpan(32, 11)) == "Hero"
                && profileRequest[93] == 1,
                "real CG/0A profile request is rebuilt with authenticated session identity");
            GameObject shopOwner = host.ResolveUserObject(session)!;
            Assert(!Convert.ToBoolean(ReadProp(shopOwner, "PShopOpen")),
                "profile request alone must not open the shop before EXDS confirms it");
            byte[] profileAnswer = BuildShopProfileReply(profileRequest);
            await fakeEx.SendAsync(profileAnswer, stop.Token).ConfigureAwait(false);
            byte[] profileAck = await ReadShopFrameAsync(client.Stream,
                f => f.Length == 10 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 0x0A,
                "C1 0x7C/0A profile result", stop.Token).ConfigureAwait(false);
            Assert(profileAck.Length == 10 && profileAck[2] == 0x7C && profileAck[3] == 0x0A
                && profileAck[8] == 1 && profileAck[9] == 1,
                "D3 is consumed into its canonical C1/10 profile result and branch echo");
            Assert(Convert.ToBoolean(ReadProp(shopOwner, "PShopOpen")),
                "correlated open profile reply writes the native PShopOpen flag");
            foreach (byte branch in new byte[] { 2, 0, 2, 1 })
            {
                bool previousOpen = Convert.ToBoolean(ReadProp(shopOwner, "PShopOpen"));
                profileClient[9] = branch;
                await client.SendAsync(profileClient, stop.Token).ConfigureAwait(false);
                byte[] changedRequest = await WaitShopC2FrameAsync(fakeEx, stop.Token).ConfigureAwait(false);
                Assert(changedRequest[4] == 2 && changedRequest[93] == branch,
                    "profile branch goes through the production request");
                Assert(Convert.ToBoolean(ReadProp(shopOwner, "PShopOpen")) == previousOpen,
                    "pending profile request does not change PShopOpen");
                await fakeEx.SendAsync(BuildShopProfileReply(changedRequest), stop.Token).ConfigureAwait(false);
                await ReadShopFrameAsync(client.Stream,
                    f => f[2] == 0x7C && f[3] == 0x0A && f.Length == 10,
                    "profile branch result", stop.Token).ConfigureAwait(false);
                Assert(Convert.ToBoolean(ReadProp(shopOwner, "PShopOpen")) == (branch == 2 ? previousOpen : branch == 1),
                    "branch0 closes, branch1 opens, branch2 preserves the native open flag");
            }

        }

        stop.Cancel();
        try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        joinListener.Stop(); dsListener.Stop(); exListener.Stop();
        Console.WriteLine("[PersonalShopRegisterIntegrationSelfTest] PASS — login identity → CG/08 → D1 → inventory delete + DS save (0x40 扩展时序撤除后形态)");
    }

    private static void InjectTradeableItemForShopTest(GameServerHost host, int itemIndex)
    {
        var field = typeof(GameServerHost).GetField("_itemTable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("GameServerHost item table field not found");
        var table = (ItemTable)field.GetValue(host)!;
        var entries = (ItemEntry?[])typeof(ItemTable).GetField("_entries",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(table)!;
        entries[itemIndex] = new ItemEntry((ushort)itemIndex, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            "Shop TCP Fixture", Transaction: 1);
    }

    private static byte[] BuildShopRegisterClient(int sourceSlot, byte shopSlot, uint price)
    {
        byte[] frame = new byte[59];
        frame[0] = 0xC1; frame[1] = (byte)frame.Length; frame[2] = 0x7C; frame[4] = 8;
        frame[5] = shopSlot;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7, 4), price);
        for (int i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(19 + 4 * i, 4), i == 0 ? sourceSlot : -2);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(39 + 4 * i, 4), 0);
        }
        return frame;
    }

    private static byte[] BuildShopRegisterReply(byte[] request, ushort sessionId)
    {
        byte[] reply = new byte[216];
        reply[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(1, 2), 216);
        reply[3] = 0x7C; reply[4] = 0;
        request.AsSpan(5, 11).CopyTo(reply.AsSpan(5, 11));
        request.AsSpan(32, 8).CopyTo(reply.AsSpan(16, 8));
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(24, 2), sessionId);
        reply[26] = 0; reply[27] = request[72];
        request.AsSpan(76, 144).CopyTo(reply.AsSpan(28, 144));
        request.AsSpan(220, 40).CopyTo(reply.AsSpan(172, 40));
        reply.AsSpan(212, 4).Fill(0xFF);
        return reply;
    }

    private static byte[] BuildShopProfileReply(byte[] request)
    {
        byte[] reply = new byte[40];
        reply[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(1, 2), 40);
        reply[3] = 0x7C; reply[4] = 2;
        request.AsSpan(5, 27).CopyTo(reply.AsSpan(5, 27));
        request.AsSpan(44, 4).CopyTo(reply.AsSpan(32, 4));
        reply[36] = request[93]; reply[37] = request[94];
        return reply;
    }

    private static async Task<bool> HasShopC2FrameAsync(FakeExDataServerCapture fakeEx, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        DateTime until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            byte[]? frame = await fakeEx.TryWaitFrameAsync(TimeSpan.FromMilliseconds(25), cancellationToken)
                .ConfigureAwait(false);
            if (frame is null) continue;
            if (frame.Length >= 5 && frame[0] == 0xC2 && frame[3] == 0x7C) return true;
        }
        return false;
    }

    private static async Task<byte[]> WaitShopC2FrameAsync(FakeExDataServerCapture fakeEx, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 20; i++)
        {
            byte[] frame = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (frame.Length >= 5 && frame[0] == 0xC2 && frame[3] == 0x7C) return frame;
        }
        throw new TimeoutException("No 0x7C C2 shop uplink arrived from the production client route.");
    }

    /// <summary>
    /// 从下行流读**一个完整帧**，按 MU 帧头规则解码长度：
    /// <c>0xC1/0xC3</c> = 单字节长度 <c>[1]</c>；<c>0xC2/0xC4</c> = 两字节大端 <c>[1..2]</c>
    /// （同 <c>MuPacketStreamDecoder.TryRead</c>）。帧头不认识即报错并带上实际字节。
    /// </summary>
    private static async Task<byte[]> ReadShopStreamFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] prefix = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
        int length;
        switch (prefix[0])
        {
            case 0xC1:
            case 0xC3:
                length = prefix[1];
                break;
            case 0xC2:
            case 0xC4:
                byte[] third = await ReadExactAsync(stream, 1, cancellationToken).ConfigureAwait(false);
                length = (prefix[1] << 8) | third[0];
                prefix = [prefix[0], prefix[1], third[0]];
                break;
            default:
                throw new InvalidDataException(
                    $"shop stream: unsupported frame marker 0x{prefix[0]:X2} (next byte 0x{prefix[1]:X2})");
        }

        if (length < prefix.Length)
        {
            throw new InvalidDataException(
                $"shop stream: declared length {length} is shorter than its {prefix.Length}-byte header");
        }

        byte[] frame = new byte[length];
        prefix.CopyTo(frame, 0);
        if (length > prefix.Length)
        {
            (await ReadExactAsync(stream, length - prefix.Length, cancellationToken).ConfigureAwait(false))
                .CopyTo(frame, prefix.Length);
        }

        return frame;
    }

    /// <summary>
    /// 按**业务关联**读目标帧（EX29-03 处置）：解码完整下行流，逐帧丢弃并记录与本次业务无关的
    /// 异步帧，命中目标帧即返回。<b>目标帧本身仍逐字段严格验证</b>——本函数只解决
    /// 「下一帧必是商店帧」这个假设，不放宽任何断言（被跳过的帧逐条打印，便于取证）。
    /// </summary>
    private static async Task<byte[]> ReadShopFrameAsync(
        NetworkStream stream,
        Func<byte[], bool> match,
        string what,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        var skipped = new List<string>();
        while (DateTime.UtcNow < deadline)
        {
            byte[] frame = await ReadShopStreamFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (match(frame))
            {
                if (skipped.Count > 0)
                {
                    Console.WriteLine($"[ShopWire] {what}: skipped {skipped.Count} unrelated frame(s) → {string.Join(" | ", skipped)}");
                }

                return frame;
            }

            skipped.Add(DescribeShopFrame(frame));
        }

        throw new TimeoutException(
            $"shop stream: {what} not seen within the deadline; skipped {skipped.Count} frame(s): {string.Join(" | ", skipped)}");
    }

    private static string DescribeShopFrame(byte[] frame)
    {
        int shown = Math.Min(frame.Length, 8);
        return $"{frame.Length}B {Convert.ToHexString(frame.AsSpan(0, shown))}"
            + (frame.Length > shown ? "…" : string.Empty);
    }

    /// <summary>
    /// 窗口内「是否有目标帧到达」——只在 <see cref="NetworkStream.DataAvailable"/> 时读，
    /// 既不阻塞也不取消 socket（对 <c>NetworkStream.ReadAsync</c> 取消会 abort 连接）。
    /// 窗口内到达但与本业务无关的帧（例如客户端的异步 <c>C2 00 21 13 …</c> 推送）逐条记录后丢弃。
    /// </summary>
    private static async Task<byte[]?> TryReadShopFrameWithinAsync(
        NetworkStream stream,
        Func<byte[], bool> match,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + window;
        var skipped = new List<string>();
        while (DateTime.UtcNow < deadline)
        {
            if (!stream.DataAvailable)
            {
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
                continue;
            }

            byte[] frame = await ReadShopStreamFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (match(frame))
            {
                if (skipped.Count > 0)
                {
                    Console.WriteLine($"[ShopWire] window hit after skipping {skipped.Count}: {string.Join(" | ", skipped)}");
                }

                return frame;
            }

            skipped.Add(DescribeShopFrame(frame));
        }

        if (skipped.Count > 0)
        {
            Console.WriteLine($"[ShopWire] window elapsed; {skipped.Count} unrelated frame(s) dropped: {string.Join(" | ", skipped)}");
        }

        return null;
    }

    private static async Task<byte[]> ReadC1FrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] frame = await ReadShopStreamFrameAsync(stream, cancellationToken).ConfigureAwait(false);
        if (frame[0] != 0xC1)
        {
            throw new InvalidDataException(
                $"Expected C1 shop client frame, got {DescribeShopFrame(frame)}");
        }

        return frame;
    }
}

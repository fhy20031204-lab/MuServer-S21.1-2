using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ 2026-11-06 重排（联动台账 §13.8 D-42 配套 GS 收尾）：进世界 0x40 扩展时序撤除后，
    /// 身份（JoinAccountIndex）的唯一来源 = 登录应答 [24..31]（原生 obj+8 ← a1+24 同位）。
    /// 本测试证明：登录应答带 [24..31] ⇒ 登录即采纳、仓库打开按它发 DS 0x05/00；
    /// 零窗口（[24..31] 全 0）不发明身份；已 InGame 会话收到乱入 80B 无动作。
    /// （旧形「0x40 restore 应答采纳身份 / status-25 采纳」随 0x40 消费撤除一并退役。）
    /// </summary>
    public static async Task RunWarehouseIdentityTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.WarehouseIdentity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeJoinLinkServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "WarehouseIdentity",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = exDataServer.BoundPort,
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
        byte[] registration = await fakeJoin.ReadFrameAsync(stop.Token).ConfigureAwait(false);
        Assert(registration.Length == 0x3A && registration[2] == 0x00,
            "warehouse identity: JoinServer registration precedes normal login");

        const long intendedAccountIndex = 0x0102030405060708;
        await using (var client = await ConnectClientAsync(clientPort, stop.Token).ConfigureAwait(false))
        {
            ushort firstIndex = await LoginAndSelectAsync(client, fakeJoin, fakeDs, "whidentity", stop.Token,
                accountIndex: intendedAccountIndex).ConfigureAwait(false);
            ClientSession first = await WaitForSessionAsync(host, firstIndex,
                s => s.State == SessionState.InGame, stop.Token).ConfigureAwait(false);
            Assert(first.JoinAccountIndex == intendedAccountIndex,
                "login reply [24..31] adopts its 64-bit AccountIndex at login time (0x40 回程已撤)");

            // 乱入 80B（与登录应答同形）对已 InGame 会话无动作：身份/状态不被改写。
            await fakeJoin.SendRawAsync(BuildRestoreReply(firstIndex, JoinAuthProtocol.ResultSuccess,
                "whidentity", 0x7fff000000000001), stop.Token).ConfigureAwait(false);
            await Task.Delay(100, stop.Token).ConfigureAwait(false);
            Assert(first.State == SessionState.InGame && first.JoinAccountIndex == intendedAccountIndex,
                "late 80B reply cannot overwrite the login-adopted identity of an in-game session");

            Assert(host.PrepareWarehouseNpcForIdentityTest(firstIndex, out int npcIndex),
                "fixture adds a class-0xF0 NPC at the real selected character location");
            byte[] npcTalk = ClientCodeRemap.ToWireFrame([0xC1, 0x05, WarehouseProtocol.ClientNpcTalk,
                (byte)(npcIndex >> 8), (byte)npcIndex]);
            await client.Stream.WriteAsync(npcTalk, stop.Token).ConfigureAwait(false);
            byte[] readRequest = await fakeDs.ReadDevsRequestAsync(stop.Token,
                expectedHead: WarehouseProtocol.DataHead, expectedSub: WarehouseProtocol.ReadSub).ConfigureAwait(false);
            Assert(readRequest.Length == 40
                && BinaryPrimitives.ReadUInt16LittleEndian(readRequest.AsSpan(10, 2)) == firstIndex
                && GameProtocol.ReadFixedString(readRequest.AsSpan(12, 11)) == "whidentity"
                && BinaryPrimitives.ReadInt64LittleEndian(readRequest.AsSpan(32, 8)) == intendedAccountIndex,
                "real NPC open reaches DS 0x05/00 with the AccountIndex adopted from the login reply");

            byte[] items = Enumerable.Repeat((byte)0xFF, WarehouseProtocol.ItemsLength).ToArray();
            await fakeDs.SendRawReplyAsync(BuildWarehouseReadReply(readRequest, items), stop.Token).ConfigureAwait(false);
            byte[] openAck = await ReadBusinessFrameAsync(client.Stream, 0xB2, 2, stop.Token).ConfigureAwait(false);
            byte[] list = await ReadBusinessFrameAsync(client.Stream, 0x31, 0, stop.Token).ConfigureAwait(false);
            byte[] money = await ReadBusinessFrameAsync(client.Stream, 0xB7, 1, stop.Token).ConfigureAwait(false);
            byte[] password = await ReadBusinessFrameAsync(client.Stream, 0x71, 0, stop.Token).ConfigureAwait(false);
            Assert(openAck.AsSpan().SequenceEqual(new byte[] { 0xC3, 0x0C, 0xB2, 0x02, 0, 0, 0, 0, 0, 0, 0, 0 })
                && list.Length == 7 && money.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC1, 0x0C, 0xB7, 0x01 })
                && password.AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x00 }),
                "warehouse opens for the session whose identity was adopted at login");
        }

        // 零窗口（登录应答 [24..31] 全 0）不得把缺省 -1 变 0 —— 下游判据列全是 `< 0` 拒绝，
        // 0 会被当合法身份放行（生产侧 `loginAccountIndex > 0` 守门，GameServerHost.HandleJoinLoginReply）。
        // ★ 2026-11-05 基线回归订正的守门句在这里延续：只是守门点从 0x40 的 25 支移到了登录应答。
        await using (var zeroClient = await ConnectClientAsync(clientPort, stop.Token).ConfigureAwait(false))
        {
            ushort zeroIndex = await LoginAndSelectAsync(zeroClient, fakeJoin, fakeDs, "whzerowin", stop.Token)
                .ConfigureAwait(false);
            ClientSession second = await WaitForSessionAsync(host, zeroIndex,
                s => s.State == SessionState.InGame, stop.Token).ConfigureAwait(false);
            Assert(second.JoinAccountIndex == -1,
                "zero-window login reply does not invent an AccountIndex (stays -1)");
        }

        stop.Cancel();
        try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        joinListener.Stop();
        dsListener.Stop();
        Console.WriteLine("[WarehouseIdentityIntegrationSelfTest] PASS — login-reply identity adoption → real NPC warehouse read; zero-window keeps -1 / late 80B ignored (0x40 扩展时序撤除后形态)");
    }

    private static async Task<ushort> LoginAndSelectAsync(FakeClient client, FakeJoinLinkServer fakeJoin,
        FakeDataServer fakeDs, string account, CancellationToken cancellationToken,
        int inventorySlotIndex = 0, long characterIndex = 1, int inventoryItemIndex = 0x1900,
        long accountIndex = 0)
    {
        await client.SendWireAsync(BuildClientLogin(account, "pw"), cancellationToken).ConfigureAwait(false);
        byte[] login = await fakeJoin.ReadFrameOfHeadAsync(0x01, 120, cancellationToken).ConfigureAwait(false);
        ushort index = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4, 2));
        await fakeJoin.SendLoginReplyAsync(index, JoinAuthProtocol.ResultSuccess, account, cancellationToken,
            accountIndex: accountIndex).ConfigureAwait(false);
        byte[] clientReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellationToken)
            .ConfigureAwait(false);
        Assert(clientReply.Length == 5 && clientReply[4] == JoinAuthProtocol.ResultSuccess,
            $"warehouse identity: normal login succeeds for {account}");

        await client.SendAsync(new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 },
            cancellationToken).ConfigureAwait(false);
        byte[] selection;
        do
        {
            selection = await fakeDs.ReadDevsRequestAsync(cancellationToken).ConfigureAwait(false);
        } while (selection.Length <= 8 || selection[8] != CharacterOpsProtocol.DgHeadSelect);
        await fakeDs.SendCharacterSelectAsync(selection, cancellationToken, characterName: "Hero",
            characterIndex: characterIndex, inventorySlotIndex: inventorySlotIndex,
            inventoryItemIndex: inventoryItemIndex).ConfigureAwait(false);
        await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellationToken).ConfigureAwait(false);
        // ★ F-4：OnCharacterEntry 现在真的派发 ⇒ Welcome.lua 的 3 条 0x0D 公告进入下行流。
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellationToken).ConfigureAwait(false);
        return index;
    }

    /// <summary>
    /// 80B 登录应答同形帧（C1 50 01）。★ 2026-11-06 起只用于「乱入 80B 对 InGame 会话无动作」
    /// 的负向例（旧「0x40 restore 应答」消费者已随 D-42 收尾撤除）。
    /// </summary>
    private static byte[] BuildRestoreReply(ushort sessionIndex, byte result, string account, long accountIndex)
    {
        byte[] frame = new byte[JoinAuthProtocol.JoinReplyLength];
        frame[0] = 0xC1;
        frame[1] = JoinAuthProtocol.JoinReplySizeByte;
        frame[2] = JoinAuthProtocol.JoinHead;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(JoinAuthProtocol.JoinReplySessionOffset, 2), sessionIndex);
        Encoding.ASCII.GetBytes(account).CopyTo(frame.AsSpan(JoinAuthProtocol.JoinReplyAccountOffset, 11));
        frame[JoinAuthProtocol.JoinReplyResultOffset] = result;
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24, 8), accountIndex);
        return frame;
    }

    private static byte[] BuildWarehouseReadReply(byte[] request, byte[] items)
    {
        byte[] reply = new byte[WarehouseProtocol.ReadReplyLength];
        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = GameProtocol.DevsConstant;
        reply[6] = WarehouseProtocol.ReadSub;
        reply[8] = WarehouseProtocol.DataHead;
        request.AsSpan(10, 13).CopyTo(reply.AsSpan(10, 13));
        request.AsSpan(32, 8).CopyTo(reply.AsSpan(24, 8));
        items.CopyTo(reply, WarehouseProtocol.ReadItemsOffset);
        return reply;
    }

    private static async Task<ClientSession> WaitForSessionAsync(GameServerHost host, int sessionId,
        Func<ClientSession, bool> condition, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 500; i++)
        {
            ClientSession? session = host.ResolveSessionForLinkTest(sessionId);
            if (session is not null && condition(session)) return session;
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException($"Warehouse identity session {sessionId} did not reach the expected state.");
    }

    private static async Task WaitUntilWarehouseIdentityAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 500; i++)
        {
            if (condition()) return;
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException("Warehouse identity condition was not reached.");
    }
    private static async Task<byte[]> ReadWarehouseIdentityClientFrameAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] prefix = await ReadExactAsync(stream, 3, token).ConfigureAwait(false);
        int length = prefix[0] is 0xC2 or 0xC4 ? (prefix[1] << 8) | prefix[2] : prefix[1];
        if (length < 3) throw new InvalidDataException("Invalid warehouse client frame");
        byte[] result = new byte[length];
        prefix.CopyTo(result, 0);
        (await ReadExactAsync(stream, length - 3, token).ConfigureAwait(false)).CopyTo(result, 3);
        return result;
    }

}

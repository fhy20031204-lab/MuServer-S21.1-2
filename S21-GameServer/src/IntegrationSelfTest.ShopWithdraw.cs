using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunShopWithdrawalTcpTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.ShopWithdraw", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(2);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        var exListener = new TcpListener(IPAddress.Loopback, 0); exListener.Start(1);
        using var fakeJoin = new FakeJoinLinkServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "PersonalShopWithdraw",
            ServerCode = 20,
            ServerPort = port,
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
            PendingSaveDirectory = Path.Combine(directory, "outbox"),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        FakeClient? failedClient = null;
        FakeClient? successClient = null;
        ushort? failedSessionId = null;
        ushort? successSessionId = null;
        try
        {
            await Task.Delay(250, stop.Token).ConfigureAwait(false);

            failedClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort failedId, ClientSession failedSession) = await LoginSelectShopBuyerAsync(
                host, failedClient, fakeJoin, fakeDs, "withfail", "WFail", 701, 801,
                money: 0, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            failedSessionId = failedId;
            byte[] item = BuildShopWithdrawalTestItem();
            byte[] twoItemBlock = BuildShopWithdrawalShelf(item, slot: 0, itemCount: 2);
            await fakeEx.SendAsync(BuildShopPurchaseD8("WFail", twoItemBlock), stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("WFail", 0), stop.Token).ConfigureAwait(false);
            await failedClient.SendAsync(BuildShopWithdrawalClientDelete(slot: 0, price: 100, itemCount: 2), stop.Token)
                .ConfigureAwait(false);
            byte[] failDeleteRequest = await WaitShopC2FrameAsync(fakeEx, stop.Token).ConfigureAwait(false);
            Assert(failDeleteRequest.Length == 48 && failDeleteRequest[4] == 1
                && GameProtocol.ReadFixedString(failDeleteRequest.AsSpan(5, 11)) == "withfail"
                && BinaryPrimitives.ReadUInt16LittleEndian(failDeleteRequest.AsSpan(36, 2)) == failedId,
                "shop withdrawal TCP: CG/09 emits correlated EXDS C2/01 with trusted account/session identity");

            byte[] failD2 = BuildShopWithdrawalDeleteReply(failDeleteRequest, result: 0);
            await fakeEx.SendAsync(failD2, stop.Token).ConfigureAwait(false);
            byte[] firstAdd = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0xE5, expectedSub: 3)
                .ConfigureAwait(false);
            Assert(firstAdd.Length == 120 && firstAdd[5] == 0xF9 && firstAdd[6] == 3 && firstAdd[8] == 0xE5
                && GameProtocol.ReadFixedString(firstAdd.AsSpan(16, 11)) == "withfail"
                && GameProtocol.ReadFixedString(firstAdd.AsSpan(27, 11)) == "WFail"
                && firstAdd[40] == 4 && firstAdd[41] == 0
                && firstAdd.AsSpan(43, 25).SequenceEqual(item)
                && BinaryPrimitives.ReadInt64LittleEndian(firstAdd.AsSpan(104, 8)) == 701
                && BinaryPrimitives.ReadInt64LittleEndian(firstAdd.AsSpan(112, 8)) == 801,
                "shop withdrawal TCP: first shelf item becomes a trusted, identity-bound DS E5/03 write");
            await fakeDs.SendRawReplyAsync(BuildShopWithdrawalAddReply(firstAdd, result: 0, guid: 31), stop.Token)
                .ConfigureAwait(false);
            byte[] firstNotice = await ReadShopFrameAsync(failedClient.Stream,
                f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x4F && f[3] == 1,
                "Gremory add notice after the first DS insertion", stop.Token).ConfigureAwait(false);
            Assert(firstNotice.Length == 52 && firstNotice[0] == 0xC1 && firstNotice[1] == 52
                && firstNotice[2] == 0x4F && firstNotice[3] == 1 && firstNotice[4] == 4
                && firstNotice[5] == 0 && firstNotice[8] == 31,
                "shop withdrawal TCP: confirmed first DS insertion emits the native Gremory add notice");

            byte[] secondAdd = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0xE5, expectedSub: 3)
                .ConfigureAwait(false);
            Assert(secondAdd.Length == 120 && secondAdd.AsSpan(43, 25).SequenceEqual(item),
                "shop withdrawal TCP: a multi-item shelf is delivered serially, one DS write at a time");
            await fakeDs.SendRawReplyAsync(BuildShopWithdrawalAddReply(secondAdd, result: 1, guid: 32), stop.Token)
                .ConfigureAwait(false);
            Assert(host.IsShopDeletePending(failedSession)
                && await TryReadShopFrameWithinAsync(failedClient.Stream,
                    f => f.Length == 10 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 9,
                    TimeSpan.FromMilliseconds(250), stop.Token).ConfigureAwait(false) is null,
                "shop withdrawal TCP: a failed second DS write leaves the shelf pending and emits no success ACK");
            string recoveryDirectory = Path.Combine(AppContext.BaseDirectory, "ShopWithdrawalRecovery");
            string[] failureJournals = Directory.Exists(recoveryDirectory)
                ? Directory.GetFiles(recoveryDirectory, $"withdraw-{failedId}-*.json")
                : [];
            string[] failureJournalText = failureJournals.Select(File.ReadAllText).ToArray();
            Assert(failureJournals.Length == 1
                && failureJournalText[0].Contains("RecoveryRequired", StringComparison.Ordinal)
                && failureJournalText[0].Contains("Rejected", StringComparison.Ordinal)
                && failureJournalText[0].Contains("DataServer reported E5/03 failure code 1", StringComparison.Ordinal),
                "shop withdrawal TCP: partial delivery persists per-item failure and recovery identity");
            await fakeEx.SendAsync(failD2, stop.Token).ConfigureAwait(false);
            Assert(await TryReadNoShopAddRequestAsync(fakeDs, TimeSpan.FromMilliseconds(250), stop.Token).ConfigureAwait(false) is null,
                "shop withdrawal TCP: replayed D2 after a partial write cannot duplicate the first Gremory item");

            successClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort successId, ClientSession successSession) = await LoginSelectShopBuyerAsync(
                host, successClient, fakeJoin, fakeDs, "withok", "WOk", 702, 802,
                money: 0, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            successSessionId = successId;
            byte[] successItem = BuildShopWithdrawalTestItem();
            byte[] successBlock = BuildShopWithdrawalShelf(successItem, slot: 0, itemCount: 2);
            await fakeEx.SendAsync(BuildShopPurchaseD8("WOk", successBlock), stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("WOk", 0), stop.Token).ConfigureAwait(false);
            await successClient.SendAsync(BuildShopWithdrawalClientDelete(slot: 0, price: 100, itemCount: 2), stop.Token)
                .ConfigureAwait(false);
            byte[] successDeleteRequest = await WaitShopC2FrameAsync(fakeEx, stop.Token).ConfigureAwait(false);
            byte[] successD2 = BuildShopWithdrawalDeleteReply(successDeleteRequest, result: 0);
            await fakeEx.SendAsync(successD2, stop.Token).ConfigureAwait(false);
            for (byte guid = 41; guid <= 42; guid++)
            {
                byte[] add = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0xE5, expectedSub: 3)
                    .ConfigureAwait(false);
                Assert(add.AsSpan(43, 25).SequenceEqual(successItem),
                    $"shop withdrawal TCP: successful delivery serial {guid - 40} carries the cached item bytes");
                await fakeDs.SendRawReplyAsync(BuildShopWithdrawalAddReply(add, result: 0, guid), stop.Token)
                    .ConfigureAwait(false);
                byte[] notice = await ReadShopFrameAsync(successClient.Stream,
                    f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x4F && f[3] == 1,
                    $"Gremory add notice for DS success {guid}", stop.Token).ConfigureAwait(false);
                Assert(notice.Length == 52 && notice[2] == 0x4F && notice[3] == 1 && notice[8] == guid,
                    $"shop withdrawal TCP: DS success {guid} emits one correlated Gremory notice");
            }
            byte[] withdrawAck = await ReadShopFrameAsync(successClient.Stream,
                f => f.Length == 10 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 9,
                "CG/09 success ACK", stop.Token).ConfigureAwait(false);
            Assert(withdrawAck.Length == 10 && withdrawAck[2] == 0x7C && withdrawAck[3] == 9
                && withdrawAck[8] == 1 && withdrawAck[9] == 0
                && !host.IsShopDeletePending(successSession)
                && !host.ShopPurchaseHasShelfForTest("WOk", 0),
                "shop withdrawal TCP: only after both DS ACKs does CG/09 receive success and the cached shelf clear");
            await fakeEx.SendAsync(successD2, stop.Token).ConfigureAwait(false);
            Assert(await TryReadNoShopAddRequestAsync(fakeDs, TimeSpan.FromMilliseconds(250), stop.Token).ConfigureAwait(false) is null,
                "shop withdrawal TCP: replayed successful D2 is ignored after correlation has been consumed");

        }
        finally
        {
            if (failedClient is not null) await failedClient.DisposeAsync().ConfigureAwait(false);
            if (successClient is not null) await successClient.DisposeAsync().ConfigureAwait(false);
            stop.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            joinListener.Stop(); dsListener.Stop(); exListener.Stop();
            string recoveryDirectory = Path.Combine(AppContext.BaseDirectory, "ShopWithdrawalRecovery");
            if (Directory.Exists(recoveryDirectory))
            {
                foreach (ushort id in new[] { failedSessionId, successSessionId }.OfType<ushort>())
                foreach (string journal in Directory.GetFiles(recoveryDirectory, $"withdraw-{id}-*.json"))
                    try { File.Delete(journal); } catch (IOException) { }
            }
        }
        Console.WriteLine("[PersonalShopWithdrawalIntegrationSelfTest] PASS — D2→serial E5/03, partial-failure recovery/dedupe, Gremory notices, final ACK");
    }

    private static byte[] BuildShopWithdrawalShelf(byte[] item, int slot, int itemCount)
    {
        byte[] block = BuildShopPurchaseShelfBlock(item, price: 100);
        BinaryPrimitives.WriteInt32LittleEndian(block, slot);
        if (itemCount > 1) item.CopyTo(block, 29);
        return block;
    }

    private static byte[] BuildShopWithdrawalTestItem()
    {
        byte[] record = new byte[25];
        record[0] = 100;
        record[2] = 37;
        // DB25 的序列号在 [3..6] 是**大端**（解码器 RSerialHi=3 … RSerialLo=6）；
        // 旧夹具有写成小端，等于把 0x12345678 序列号倒成 0x78563412（字节比较断言看不出，
        // 但物品身份与 GremoryCase 落库身份都不对）。
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(3, 4), 0x12345678);
        if (ItemRecordDecoder.DecodeItemIndex(record) != 100)
            throw new InvalidOperationException("Withdrawal test fixture item record is malformed.");
        return record;
    }

    private static byte[] BuildShopWithdrawalClientDelete(int slot, uint price, int itemCount)
    {
        byte[] frame = new byte[25];
        frame[0] = 0xC1; frame[1] = (byte)frame.Length; frame[2] = 0x7C; frame[4] = 9;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7, 4), price);
        frame[20] = (byte)slot;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(21, 4), itemCount);
        return frame;
    }

    private static byte[] BuildShopWithdrawalDeleteReply(byte[] request, byte result)
    {
        byte[] reply = new byte[48];
        reply[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(1, 2), 48);
        reply[3] = 0x7C; reply[4] = 1;
        request.AsSpan(5, 31).CopyTo(reply.AsSpan(5));
        request.AsSpan(36, 2).CopyTo(reply.AsSpan(36));
        request.AsSpan(40, 4).CopyTo(reply.AsSpan(40));
        reply[44] = result;
        return reply;
    }

    private static byte[] BuildShopWithdrawalAddReply(byte[] request, byte result, byte guid)
    {
        byte[] reply = new byte[80];
        reply[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
        reply[5] = 0xF9; reply[6] = 3; reply[8] = 0xE5;
        request.AsSpan(12, 4).CopyTo(reply.AsSpan(12));
        reply[16] = result;
        reply[17] = request[38]; reply[24] = request[40]; reply[25] = request[41]; reply[26] = guid;
        request.AsSpan(43, 25).CopyTo(reply.AsSpan(27));
        request.AsSpan(72, 4).CopyTo(reply.AsSpan(52));
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(56, 4), 0x55667788);
        request.AsSpan(88, 8).CopyTo(reply.AsSpan(64));
        request.AsSpan(96, 8).CopyTo(reply.AsSpan(72));
        return reply;
    }

    /// <summary>
    /// 「窗口内没有该帧到达」的负向检查。
    /// ★ 2026-10-30：旧实现把超时令牌交给 <see cref="FakeDataServer.ReadDevsRequestAsync"/> 的
    /// <c>NetworkStream.ReadAsync</c> —— 取消会 abort socket，于是本用例第二段登录再读 DS 帧就抛
    /// 「The operation is not allowed on non-connected sockets」；改成「读与延时赛跑」又会留一个
    /// 孤儿读者把后续选角帧吃掉（实测：session 23001 的 0x04 选角请求被吞，GS 30 秒超时）。
    /// 现改用 harness 自带的**窗口读**：等待在信号量上，超时返回 null，绝不取消 socket。
    /// </summary>
    private static Task<byte[]?> TryReadNoShopAddRequestAsync(FakeDataServer fakeDs, TimeSpan timeout,
        CancellationToken cancellationToken) =>
        fakeDs.TryReadDevsRequestWithinAsync(expectedHead: 0xE5, expectedSub: 3, timeout, cancellationToken);
}

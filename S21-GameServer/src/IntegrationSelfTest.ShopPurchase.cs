using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static void VerifyShopPurchaseWireAndPricing()
    {
        Assert(GameServerHost.CalculateShopNetZen(100, 0) == 100,
            "shop purchase: native image's default zero tax preserves 100 Zen");
        Assert(GameServerHost.CalculateShopNetZen(100, 25) == 75,
            "shop purchase: configured 25% tax truncates the single-precision net amount");
        Assert(GameServerHost.CalculateShopNetZen(19, 100) == 0,
            "shop purchase: 100% tax yields a zero seller net amount");
        // ★ 2026-11-03 R229：宝石腿走**宝石键**（原生 dword_1444D44CC，部署 3），不是金币键（部署 1）。
        Assert(GameServerHost.SplitJewelCreditPure(100, 3, 0) == (97u, 0u),
            "shop purchase: jewel credit = (100-3)% of 100 = 97（旧实现误用金币率会得 99）");
        Assert(GameServerHost.SplitJewelCreditPure(100, 1, 0) == (99u, 0u)
            && GameServerHost.SplitJewelCreditPure(100, 3, 0) != GameServerHost.SplitJewelCreditPure(100, 1, 0),
            "shop purchase: 宝石率 3 与金币率 1 结果必须不同（误接即红）");
        Assert(GameServerHost.SplitJewelCreditPure(1000, 3, 30) == (970u % 30u, 970u / 30u),
            "shop purchase: 折减后再按堆叠上限拆 (松散, 整堆)");

        byte[] u4 = GameServerHost.BuildShopBuyU4(
            "buyer", "Hero", 0x11223344, 0x55667788, 0x1234, "Seller", 7, 900);
        Assert(u4.Length == 88 && u4[0] == 0xC2 && u4[1] == 0 && u4[2] == 88
            && u4[3] == 0x7C && u4[4] == 4,
            "shop purchase: ordinary D8 buyer emits the native 88B U4/04 frame");
        Assert(GameProtocol.ReadFixedString(u4.AsSpan(5, 11)) == "buyer"
            && GameProtocol.ReadFixedString(u4.AsSpan(16, 11)) == "Hero"
            && BinaryPrimitives.ReadUInt32LittleEndian(u4.AsSpan(28, 4)) == 0x1234
            && BinaryPrimitives.ReadInt64LittleEndian(u4.AsSpan(32, 8)) == 0x11223344
            && BinaryPrimitives.ReadInt64LittleEndian(u4.AsSpan(40, 8)) == 0x55667788
            && GameProtocol.ReadFixedString(u4.AsSpan(48, 11)) == "Seller"
            && BinaryPrimitives.ReadUInt32LittleEndian(u4.AsSpan(60, 4)) == 7
            && BinaryPrimitives.ReadInt64LittleEndian(u4.AsSpan(64, 8)) == 900
            && u4.AsSpan(72, 16).IndexOfAnyExcept((byte)0) < 0,
            "shop purchase: U4 contains trusted buyer identity, owner/slot and all-zero Zen-only jewel credit fields");

        byte[] u4j = GameServerHost.BuildShopBuyU4(
            "buyer", "Hero", 1, 2, 0x1234, "Seller", 3, 700,
            chaosCreditLoose: 4, chaosCreditStacks: 1, blessCreditLoose: 0, blessCreditStacks: 2);
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(u4j.AsSpan(72, 4)) == 4
            && BinaryPrimitives.ReadUInt32LittleEndian(u4j.AsSpan(76, 4)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(u4j.AsSpan(80, 4)) == 0
            && BinaryPrimitives.ReadUInt32LittleEndian(u4j.AsSpan(84, 4)) == 2,
            "shop purchase: U4 Raw72 carries the (loose, stacks) seller jewel credit split per type");

        byte[] botShelf = new byte[800];
        BinaryPrimitives.WriteInt32LittleEndian(botShelf.AsSpan(0, 4), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(botShelf.AsSpan(132, 4), 250);
        BinaryPrimitives.WriteUInt32LittleEndian(botShelf.AsSpan(136, 4), 7);
        byte[] u6 = GameServerHost.BuildShopBotBuyU6(
            "botacct", "BotBuyer", 0x1111, 0x2222, 0x3333, "BotSeller", payType: 1, botShelf);
        Assert(u6.Length == 208 && u6[0] == 0xC2 && u6[2] == 208 && u6[3] == 0x7C && u6[4] == 0x20
            && GameProtocol.ReadFixedString(u6.AsSpan(5, 11)) == "botacct"
            && GameProtocol.ReadFixedString(u6.AsSpan(16, 11)) == "BotBuyer"
            && BinaryPrimitives.ReadUInt32LittleEndian(u6.AsSpan(28, 4)) == 0x3333
            && BinaryPrimitives.ReadInt64LittleEndian(u6.AsSpan(32, 8)) == 0x1111
            && BinaryPrimitives.ReadInt64LittleEndian(u6.AsSpan(40, 8)) == 0x2222
            && GameProtocol.ReadFixedString(u6.AsSpan(48, 11)) == "BotSeller"
            && u6[59] == 1
            && u6.AsSpan(60, 144).SequenceEqual(botShelf.AsSpan(0, 144))
            && u6.AsSpan(204, 4).IndexOfAnyExcept((byte)0) < 0,
            "shop purchase: bot route emits the native 208B U6/20 with the 144B shelf record head (EXDS ParseShopBotBuy read points)");

        byte[] u7 = GameServerHost.BuildShopSlotReleaseU7("selleracct", "Seller", 0x1234, 7);
        Assert(u7.Length == 36 && u7[0] == 0xC2 && u7[3] == 0x7C && u7[4] == 0x10
            && GameProtocol.ReadFixedString(u7.AsSpan(5, 11)) == "selleracct"
            && GameProtocol.ReadFixedString(u7.AsSpan(16, 11)) == "Seller"
            && BinaryPrimitives.ReadUInt32LittleEndian(u7.AsSpan(32, 4)) == 7,
            "shop purchase: successful owner settlement emits the native 36B U7/10 withdrawal frame");

        byte[] u5 = GameServerHost.BuildShopSettlementU5(
            "buyer", "Hero", 0x1234, 0x11223344, 0x55667788,
            "selleracct", "Seller", 21, 7);
        Assert(u5.Length == 120 && u5[0] == 0xC2 && u5[1] == 0 && u5[2] == 120
            && u5[3] == 0x7C && u5[4] == 5 && u5[32] == 0
            && GameProtocol.ReadFixedString(u5.AsSpan(5, 11)) == "buyer"
            && GameProtocol.ReadFixedString(u5.AsSpan(16, 11)) == "Hero"
            && BinaryPrimitives.ReadUInt32LittleEndian(u5.AsSpan(28, 4)) == 0x1234
            && BinaryPrimitives.ReadInt64LittleEndian(u5.AsSpan(40, 8)) == 0x11223344
            && BinaryPrimitives.ReadInt64LittleEndian(u5.AsSpan(48, 8)) == 0x55667788
            && GameProtocol.ReadFixedString(u5.AsSpan(56, 11)) == "selleracct"
            && GameProtocol.ReadFixedString(u5.AsSpan(67, 11)) == "Seller"
            && BinaryPrimitives.ReadInt32LittleEndian(u5.AsSpan(84, 4)) == 21
            && BinaryPrimitives.ReadInt32LittleEndian(u5.AsSpan(88, 4)) == 7,
            "shop purchase: U5/05 returns trusted identities and the buyer's server/slot route");

        byte[] status = GameServerHost.BuildShopPurchaseClientStatus(6);
        Assert(status.Length == 21 && status[0] == 0xC1 && status[1] == 21
            && status[2] == 0x7C && status[3] == 5 && status[4] == 6,
            "shop purchase: C4/05 error response enters the transport wrapper as canonical C1 payload");
        byte[] notice = GameServerHost.BuildShopPurchaseClientNotice("Buyer", 7, true);
        Assert(notice.Length == 32 && notice[0] == 0xC1 && notice[1] == 32
            && notice[2] == 0x7C && notice[3] == 0x0C && notice[18] == 1
            && notice[19] == 7 && notice[20] == 1
            && GameProtocol.ReadFixedString(notice.AsSpan(21, 11)) == "Buyer",
            "shop purchase: native C4/22 notice has canonical C1 body and evidenced buyer/slot/status fields");

        byte[] before = new byte[800];
        BinaryPrimitives.WriteInt32LittleEndian(before, 0);
        // Empty Pentagram extension entries use the native 0xFF sentinel. Zeroed
        // bytes would describe twenty-five occupied entries to the D6 validator.
        for (int itemIndex = 0; itemIndex < 5; itemIndex++)
            for (int jewel = 0; jewel < 5; jewel++)
                before[144 + 90 * itemIndex + 18 * jewel + 1] = 0xFF;
        before[19] = 3;
        before[145] = 3;
        byte[] settled = before.ToArray();
        settled[19] = 10;
        settled[145] = 10;
        Assert(GameServerHost.IsSettledShopBlockMatch(before, settled),
            "shop purchase: D6 accepts only a linked Pentagram index rewrite while preserving the rest of 800B block");
        settled[300] ^= 1;
        Assert(!GameServerHost.IsSettledShopBlockMatch(before, settled),
            "shop purchase: D6 rejects an unrelated mutation in the authoritative block");

        byte[] delivered = new byte[72];
        delivered[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(delivered.AsSpan(1, 2), 72);
        delivered[3] = 0x7C; delivered[4] = 0x50;
        BinaryPrimitives.WriteUInt32LittleEndian(delivered.AsSpan(8, 4), 0x1234);
        BinaryPrimitives.WriteUInt16LittleEndian(delivered.AsSpan(16, 2), 4);
        delivered[18] = 0x2A;
        byte[] deliveredItem = new byte[25];
        deliveredItem[0] = 100; deliveredItem[7] = 0x80; deliveredItem[9] = 0x10;
        deliveredItem.CopyTo(delivered, 19);
        BinaryPrimitives.WriteInt32LittleEndian(delivered.AsSpan(48, 4), 0x55667788);
        BinaryPrimitives.WriteUInt32LittleEndian(delivered.AsSpan(64, 4), 0x66778899);
        byte[] gremory = GameServerHost.BuildShopGremoryClientNotice(delivered);
        Assert(gremory.Length == 52 && gremory[0] == 0xC1 && gremory[1] == 52
            && gremory[2] == 0x4F && gremory[3] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(gremory.AsSpan(4, 2)) == 4
            && BinaryPrimitives.ReadInt32LittleEndian(gremory.AsSpan(8, 4)) == 0x2A
            && BinaryPrimitives.ReadInt32LittleEndian(gremory.AsSpan(28, 4)) == 0x55667788
            && BinaryPrimitives.ReadUInt32LittleEndian(gremory.AsSpan(32, 4)) == 0x66778899,
            "shop purchase: D9/50 is remapped to the native C1 34 4F 01 Gremory notice");
    }

    internal static async Task RunShopPurchaseSettlementAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.ShopPurchase", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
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
            ServerName = "PersonalShopPurchase",
            ServerCode = 20,
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            ConnectServerPort = 0,
            EnableMonsterSimulation = false,
            PersonalShopMoneyCommisionRate = 0,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            PendingSaveDirectory = Path.Combine(directory, "outbox"),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        FakeClient? sellerClient = null;
        FakeClient? buyerClient = null;
        try
        {
            await WaitUntilAsync(() => host.ShopPurchaseItemTableReadyForTest(), stop.Token).ConfigureAwait(false);
            InjectTradeableItemForShopTest(host, 100);
            sellerClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort sellerId, ClientSession seller) = await LoginSelectShopBuyerAsync(
                host, sellerClient, fakeJoin, fakeDs, "selleracct", "Seller", accountIndex: 501,
                characterIndex: 601, money: 10, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            buyerClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort buyerId, ClientSession buyer) = await LoginSelectShopBuyerAsync(
                host, buyerClient, fakeJoin, fakeDs, "buyeracct", "Buyer", accountIndex: 502,
                characterIndex: 602, money: 500, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            Assert(sellerId != buyerId && seller.Money == 10 && buyer.Money == 500,
                "shop purchase TCP: seller and buyer load distinct authenticated sessions and balances");

            byte[] itemRecord = ItemRecordEncoder.Encode(seller.Inventory![12]);
            byte[] shelfBlock = BuildShopPurchaseShelfBlock(itemRecord, price: 100);
            byte[] snapshot = BuildShopPurchaseD8("Seller", shelfBlock);
            await fakeEx.SendAsync(snapshot, stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("Seller", 0), stop.Token).ConfigureAwait(false);

            byte[] request = BuildShopPurchaseClientFrame("Seller", 0, itemRecord, price: 100);
            await buyerClient.SendAsync(request, stop.Token).ConfigureAwait(false);
            byte[] u4 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x04, stop.Token).ConfigureAwait(false);
            Assert(u4.Length == 88 && GameProtocol.ReadFixedString(u4.AsSpan(5, 11)) == "buyeracct"
                && GameProtocol.ReadFixedString(u4.AsSpan(16, 11)) == "Buyer"
                && BinaryPrimitives.ReadUInt32LittleEndian(u4.AsSpan(28, 4)) == buyerId
                && GameProtocol.ReadFixedString(u4.AsSpan(48, 11)) == "Seller"
                && BinaryPrimitives.ReadUInt32LittleEndian(u4.AsSpan(60, 4)) == 0
                && BinaryPrimitives.ReadInt64LittleEndian(u4.AsSpan(64, 8)) == 100,
                "shop purchase TCP: CG/05 emits U4/04 from cached slot and trusted buyer identity");

            // A competing inventory mutation is suppressed while the native D4/D6
            // decision is outstanding; a repeated CG/05 gets a canonical busy reply.
            await buyerClient.SendAsync(new byte[] { 0xC1, 0x06, ItemFamilyProtocol.CgItemDrop, 0, 0, 12 }, stop.Token)
                .ConfigureAwait(false);
            await buyerClient.SendAsync(request, stop.Token).ConfigureAwait(false);
            byte[] busyReply = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == 21 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 0x05 && f[4] == 6,
                "C4 CG/05 busy status", stop.Token).ConfigureAwait(false);
            Assert(busyReply.Length == 21 && busyReply[2] == 0x7C && busyReply[3] == 5 && busyReply[4] == 6
                && buyer.Inventory![12].ItemIndex == 100,
                "shop purchase TCP: pending buy blocks inventory mutation and duplicate buy returns native busy status");

            byte[] d5 = BuildShopPurchaseD5(seller, buyer, sellerId, buyerId, "Seller", "selleracct", 0, 100);
            seller.Money = 2_000_000_000L - 50;
            seller.Attributes!.Money = seller.Money;
            await fakeEx.SendAsync(d5, stop.Token).ConfigureAwait(false);
            byte[] cappedU5 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x05, stop.Token).ConfigureAwait(false);
            Assert(cappedU5.Length == 120 && cappedU5[32] == 7 && seller.Money == 1_999_999_950L
                && host.ShopPurchaseHasShelfForTest("Seller", 0)
                && await fakeEx.TryWaitFrameAsync(TimeSpan.FromMilliseconds(100), stop.Token).ConfigureAwait(false) is null,
                "shop purchase TCP: seller Zen ceiling returns native U5/05 failure 7 before consuming the shelf or emitting U7");
            seller.Money = 10;
            seller.Attributes.Money = 10;

            await fakeEx.SendAsync(d5, stop.Token).ConfigureAwait(false);
            byte[] u7 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x10, stop.Token).ConfigureAwait(false);
            byte[] u5 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x05, stop.Token).ConfigureAwait(false);
            Assert(u7.Length == 36 && u5.Length == 120 && u5[32] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(u5.AsSpan(84, 4)) == 21
                && seller.Money == 110,
                "shop purchase TCP: D5 settles in U7 withdrawal then U5 buyer settlement order and credits seller once");
            _ = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0x30, expectedSub: 0)
                .ConfigureAwait(false);

            await fakeEx.SendAsync(d5, stop.Token).ConfigureAwait(false);
            Assert(await fakeEx.TryWaitFrameAsync(TimeSpan.FromMilliseconds(250), stop.Token).ConfigureAwait(false) is null
                && seller.Money == 110,
                "shop purchase TCP: duplicate D5 after local consume produces no second EXDS settlement or seller credit");

            byte[] d9 = BuildShopPurchaseGremoryPush((uint)buyerId, itemRecord, guid: 0x2A, auth: 0x55667788);
            await fakeEx.SendAsync(d9, stop.Token).ConfigureAwait(false);
            byte[] gremory = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x4F && f[3] == 1,
                "GremoryCase notice (C1 4F/01)", stop.Token).ConfigureAwait(false);
            Assert(gremory.Length == 52 && gremory[2] == 0x4F && gremory[3] == 1
                && BinaryPrimitives.ReadInt32LittleEndian(gremory.AsSpan(8, 4)) == 0x2A,
                "shop purchase TCP: correlated D9/50 reaches buyer as the native GremoryCase C1 notification");

            byte[] d6 = BuildShopPurchaseD6(buyer, "Seller", shelfBlock);
            // 前一轮运行可能在同一输出目录留下同名 recovery 文件（session id 固定基址；
            // ShopRecovery 对账器还会把它改名为 *.json.ManualReviewRequired），先清掉本
            // buyer 的所有旧文件，断言只统计本轮写入。目录自建（生产写侧
            // PersistShopPurchaseRecovery 也会建，但全新输出目录里枚举先于首写发生）。
            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery"));
            foreach (string stale in Directory.GetFiles(
                Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery"),
                $"purchase-{buyerId}-*"))
                File.Delete(stale);
            byte[] malformedD6 = d6.ToArray();
            malformedD6[64 + 300] ^= 1;
            await fakeEx.SendAsync(malformedD6, stop.Token).ConfigureAwait(false);
            await Task.Delay(100, stop.Token).ConfigureAwait(false);
            await buyerClient.SendAsync(new byte[] { 0xC1, 0x06, ItemFamilyProtocol.CgItemDrop, 0, 0, 12 }, stop.Token)
                .ConfigureAwait(false);
            string[] recoveryFiles = Directory.GetFiles(
                Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery"),
                $"purchase-{buyerId}-*.json");
            Assert(buyer.Money == 500 && buyer.Inventory![12].ItemIndex == 100
                && recoveryFiles.Length == 1
                && File.ReadAllText(recoveryFiles[0]).Contains("RecoveryRequired", StringComparison.Ordinal),
                "shop purchase TCP: mismatched successful D6 keeps the mutation reservation and journals reconciliation without retry"
                + $"（money={buyer.Money} inv12={(buyer.Inventory is null ? -1 : buyer.Inventory[12].ItemIndex)} "
                + $"files=[{string.Join(",", recoveryFiles.Select(Path.GetFileName))}]）");

            await fakeEx.SendAsync(d6, stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => buyer.Money == 400, stop.Token).ConfigureAwait(false);
            byte[] money = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == QuestProtocol.MoneyUpdateFrameLength && f[0] == 0xC3 && f[2] == 0x95 && f[3] == 0xFE,
                "C3 95 FE money update", stop.Token).ConfigureAwait(false);
            Assert(money[0] == 0xC3 && BinaryPrimitives.ReadUInt32BigEndian(money.AsSpan(7, 4)) == 400,
                "shop purchase TCP: successful D6 charges buyer exactly once and sends the money update");
            // ★ G-55④：D5 已 ConsumeSlot ⇒ D6 成功时缓存失效支会发一次货架刷新。
            //   本台架 UseTransportCipher=false（线上字节不套信封），故用生产探针核对
            //   「这条路径选的 marker」；删掉 0xC4 即红。
            await WaitUntilAsync(() => host.LastShelfRefreshMarkerForTest != 0, stop.Token).ConfigureAwait(false);
            Assert(host.LastShelfRefreshMarkerForTest == 0xC4,
                "g55: post-purchase shelf refresh takes the same 0xC4 envelope as the normal list path");
            byte[] buyerSave = await fakeDs.ReadDevsRequestAsync(stop.Token, expectedHead: 0x30, expectedSub: 0)
                .ConfigureAwait(false);
            // ★ 2026-10-30：Money 在 0x30 存帧里的偏移是**包内偏移 48**，不是 58 ——
            //   CharacterSaveProtocol 的 WriteI32/WriteU16 收的是「包内偏移」（内部减 DevsHeaderLength），
            //   见 BuildRequest 的 `WriteI32(body, 48, (int)session.Money)`；旧断言用 58 是在读
            //   LevelUpPoints/Experience 之后一格，恒读到 0（该断言此前从未被执行到过）。
            int savedBuyerMoney = BinaryPrimitives.ReadInt32LittleEndian(buyerSave.AsSpan(48, 4));
            Assert(savedBuyerMoney == 400,
                "shop purchase TCP: D6 debit is included in the production DataServer character-save image"
                + $"（实得 {savedBuyerMoney}；len={buyerSave.Length} "
                + $"name='{GameProtocol.ReadFixedString(buyerSave.AsSpan(23, 11))}' "
                + $"hex={Convert.ToHexString(buyerSave.AsSpan(40, 24))}）");

            await fakeEx.SendAsync(d6, stop.Token).ConfigureAwait(false);
            await Task.Delay(100, stop.Token).ConfigureAwait(false);
            Assert(buyer.Money == 400,
                "shop purchase TCP: replayed D6 has no pending correlation and cannot debit twice");
            foreach (string recoveryFile in recoveryFiles)
                try { File.Delete(recoveryFile); } catch (IOException) { }

            // ================================================================
            // EX29-02：断线 → 会话槽复用 → 新购买不再被旧 key 挡成 busy 常量；
            //          旧的未知结果交易进对账日志，不静默丢、也不误扣。
            // ================================================================
            await fakeEx.SendAsync(BuildShopPurchaseD8("Seller", BuildShopPurchaseShelfBlock(itemRecord, price: 100)),
                stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("Seller", 0), stop.Token).ConfigureAwait(false);

            await buyerClient.SendAsync(request, stop.Token).ConfigureAwait(false);
            _ = await WaitShopPurchaseUplinkAsync(fakeEx, 0x04, stop.Token).ConfigureAwait(false);
            Assert(host.ShopPurchaseHasPendingForTest(buyer),
                "EX29-02: 买家 CG/05 后活动表里有该会话的购买单（对照基线）");

            // 买家硬断线（不等 EXDS 决策）。会话号取自空闲槽环形复用 ⇒ 下一次连接会拿到同一个槽号。
            await buyerClient.DisposeAsync().ConfigureAwait(false);
            buyerClient = null;
            bool detached = false;
            try
            {
                await WaitUntilAsync(() => host.ShopPurchaseHasDetachedForTest(buyerId), stop.Token).ConfigureAwait(false);
                detached = true;
            }
            catch (TimeoutException)
            {
            }

            Assert(detached,
                "EX29-02: 槽释放必须把仍在等 EXDS 的购买单摘进孤儿表（未摘 ⇒ 槽号复用后新会话会被"
                + " TryAdd(session.Id) 永久挡成 busy 6，且晚到的 D6 无处对账）");
            Assert(!host.ShopPurchaseHasPendingForTest(buyer),
                "EX29-02: 槽释放后购买 pending 立刻从活动表摘除（旧 key 不再占用新会话入口）");

            // 会话号取自 [MinSessionSlot,MaxSessionSlot] 的**环形游标**：只有绕满一圈才会把
            // 同一槽号再发出去（`AllocateSessionSlot` 每次推进 cursor），所以「同号复用」本身
            // 无法在台架上直接撞出来 —— EX29-02 的判据因此钉在**活动表状态**上（下表两断言：
            // 摘除 + 不误扣 + 落对账），那正是同号复用时 `TryAdd(session.Id)` 会不会被挡住的原因。
            FakeClient reusedClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort reusedId, ClientSession reusedSession) = await LoginSelectShopBuyerAsync(
                host, reusedClient, fakeJoin, fakeDs, "buyer2acct", "Buyer2", accountIndex: 503,
                characterIndex: 603, money: 500, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            Assert(reusedId != buyerId && !host.ShopPurchaseHasPendingForTest(reusedSession),
                $"EX29-02: 新会话进入时活动表里没有属于它的购买单（新槽 {reusedId} / 旧槽 {buyerId}）");

            // 同一 owner/slot 的新购买必须真的发出去（旧实现在这里只会回 C4 7C/05 忙码 6）
            byte[] reusedRequest = BuildShopPurchaseClientFrame("Seller", 0, itemRecord, price: 100);
            await reusedClient.SendAsync(reusedRequest, stop.Token).ConfigureAwait(false);
            byte[] reusedU4 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x04, stop.Token).ConfigureAwait(false);
            Assert(reusedU4.Length == 88
                && GameProtocol.ReadFixedString(reusedU4.AsSpan(16, 11)) == "Buyer2"
                && BinaryPrimitives.ReadUInt32LittleEndian(reusedU4.AsSpan(28, 4)) == reusedId,
                "EX29-02: 复用同一会话槽号的新会话可以正常发起购买（不再被旧 pending 挡成 busy）");

            // 旧交易的 EXDS 决策晚到：不得扣新会话的钱、不得崩，只落对账日志
            int reusedMoney = (int)reusedSession.Money;
            await fakeEx.SendAsync(BuildShopPurchaseD6(buyer, "Seller",
                BuildShopPurchaseShelfBlock(itemRecord, price: 100)), stop.Token).ConfigureAwait(false);
            await Task.Delay(150, stop.Token).ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery"));
            string[] lateJournals = Directory.GetFiles(
                Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery"), $"purchase-{buyerId}-*.json");
            string lateJournalText = lateJournals.Length > 0 ? File.ReadAllText(lateJournals[0]) : string.Empty;
            Assert(reusedSession.Money == reusedMoney && buyer.Money == 400 && lateJournals.Length == 1
                && lateJournalText.Contains("released", StringComparison.Ordinal)
                && lateJournalText.Contains("RecoveryRequired", StringComparison.Ordinal),
                "EX29-02: 槽释放后才到的 D6 只进对账日志（RecoveryRequired），既不扣款也不重放"
                + $"（journals={lateJournals.Length} reusedMoney={reusedSession.Money}/{reusedMoney}）");
            Assert(host.ShopPurchaseHasPendingForTest(reusedSession),
                "EX29-02: 新会话自己的 pending 未被旧回包误删");

            foreach (string journal in lateJournals)
                try { File.Delete(journal); } catch (IOException) { }
            await reusedClient.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (sellerClient is not null) await sellerClient.DisposeAsync().ConfigureAwait(false);
            if (buyerClient is not null) await buyerClient.DisposeAsync().ConfigureAwait(false);
            stop.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            joinListener.Stop(); dsListener.Stop(); exListener.Stop();
        }
        Console.WriteLine("[PersonalShopPurchaseIntegrationSelfTest] PASS — CG/05→U4, D5→U7/U5, D9 Gremory notice, D6 charge/save");
    }

    /// <summary>
    /// 机器人商店路由（sub_1402787C0 的 node+136 ≠ 0 分支）：配置 bot 卖家名单 → D8 快照
    /// → CG/05 改发 208B 0x7C/20 上行 → EXDS bot D4 拒绝→客户端状态 2 →
    /// 第二笔走 "_System_" D6 成功（144B 记录回声、无本地扣款）→ 关联 D9/50 Gremory 推送。
    /// </summary>
    internal static async Task RunShopBotPurchaseAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.ShopBot", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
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
            ServerName = "PersonalShopBot",
            ServerCode = 20,
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            ConnectServerPort = 0,
            EnableMonsterSimulation = false,
            PersonalShopMoneyCommisionRate = 0,
            PersonalShopBotSellerNames = "BotSeller, SomeoneElse",
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            PendingSaveDirectory = Path.Combine(directory, "outbox"),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        FakeClient? buyerClient = null;
        try
        {
            await WaitUntilAsync(() => host.ShopPurchaseItemTableReadyForTest(), stop.Token).ConfigureAwait(false);
            InjectTradeableItemForShopTest(host, 100);
            buyerClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort buyerId, ClientSession buyer) = await LoginSelectShopBuyerAsync(
                host, buyerClient, fakeJoin, fakeDs, "buyeracct", "BotBuyer", accountIndex: 502,
                characterIndex: 602, money: 500, sourceSlot: 12, stop.Token).ConfigureAwait(false);

            byte[] itemRecord = ItemRecordEncoder.Encode(buyer.Inventory![12]);
            byte[] shelfBlock = BuildShopPurchaseShelfBlock(itemRecord, price: 100);
            await fakeEx.SendAsync(BuildShopPurchaseD8("BotSeller", shelfBlock, payType: 1), stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("BotSeller", 0), stop.Token).ConfigureAwait(false);

            byte[] request = BuildShopPurchaseClientFrame("BotSeller", 0, itemRecord, price: 100);
            await buyerClient.SendAsync(request, stop.Token).ConfigureAwait(false);
            byte[] u6 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x20, stop.Token).ConfigureAwait(false);
            Assert(u6.Length == 208 && u6[0] == 0xC2 && u6[2] == 208 && u6[3] == 0x7C && u6[4] == 0x20
                && GameProtocol.ReadFixedString(u6.AsSpan(5, 11)) == "buyeracct"
                && GameProtocol.ReadFixedString(u6.AsSpan(16, 11)) == "BotBuyer"
                && BinaryPrimitives.ReadUInt32LittleEndian(u6.AsSpan(28, 4)) == buyerId
                && BinaryPrimitives.ReadInt64LittleEndian(u6.AsSpan(32, 8)) == 502
                && BinaryPrimitives.ReadInt64LittleEndian(u6.AsSpan(40, 8)) == 602
                && GameProtocol.ReadFixedString(u6.AsSpan(48, 11)) == "BotSeller"
                && u6[59] == 1
                && u6.AsSpan(60, 144).SequenceEqual(shelfBlock.AsSpan(0, 144)),
                "shop bot TCP: CG/05 on a bot route emits the native 208B U6/20 with identity, pay type and the 144B shelf record head");

            Assert(host.ShopPurchaseHasPendingForTest(buyer),
                "shop bot TCP: the bot leg registers the buyer pending");
            await buyerClient.SendAsync(new byte[] { 0xC1, 0x06, ItemFamilyProtocol.CgItemDrop, 0, 0, 12 }, stop.Token)
                .ConfigureAwait(false);
            Assert(buyer.Inventory![12].ItemIndex == 100,
                "shop bot TCP: pending bot buy suppresses inventory mutation");

            // D9/50 Gremory 推送在 pending 仍在时关联（与普通购买测试同序）。
            byte[] d9 = BuildShopPurchaseGremoryPush(buyerId, itemRecord, guid: 0x33, auth: 0x11223344);
            await fakeEx.SendAsync(d9, stop.Token).ConfigureAwait(false);
            byte[] gremory = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == 52 && f[0] == 0xC1 && f[2] == 0x4F && f[3] == 1,
                "GremoryCase notice (C1 4F/01)", stop.Token).ConfigureAwait(false);
            Assert(gremory.Length == 52 && BinaryPrimitives.ReadInt32LittleEndian(gremory.AsSpan(8, 4)) == 0x33,
                "shop bot TCP: the correlated D9/50 reaches the buyer as the GremoryCase notification");

            // Bot D4 拒绝（32B、sub 4）：[5..16) 账号、[16..24) 账号索引、[24..28) 会话回显、[28] 判定码。
            byte[] d4 = new byte[32];
            d4[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(d4.AsSpan(1, 2), 32);
            d4[3] = 0x7C; d4[4] = 4;
            GameProtocol.WriteFixedString(d4.AsSpan(5, 11), "buyeracct");
            BinaryPrimitives.WriteInt64LittleEndian(d4.AsSpan(16, 8), 502);
            BinaryPrimitives.WriteUInt32LittleEndian(d4.AsSpan(24, 4), buyerId);
            d4[28] = 8;
            await fakeEx.SendAsync(d4, stop.Token).ConfigureAwait(false);
            byte[] status = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == 21 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 0x05 && f[4] == 2,
                "C4 CG/05 bot reject status", stop.Token).ConfigureAwait(false);
            Assert(status.Length == 21 && status[4] == 2 && !host.ShopPurchaseHasPendingForTest(buyer),
                "shop bot TCP: the bot D4 reject releases the pending and returns client status 2");

            // 第二笔 → U6 再上行；"_System_" D6 成功收尾（无本地扣款，钱包归 EXDS）。
            await buyerClient.SendAsync(request, stop.Token).ConfigureAwait(false);
            _ = await WaitShopPurchaseUplinkAsync(fakeEx, 0x20, stop.Token).ConfigureAwait(false);
            byte[] d6 = new byte[864];
            d6[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(d6.AsSpan(1, 2), 864);
            d6[3] = 0x7C; d6[4] = 6;
            GameProtocol.WriteFixedString(d6.AsSpan(5, 11), "buyeracct");
            BinaryPrimitives.WriteInt64LittleEndian(d6.AsSpan(16, 8), 502);
            GameProtocol.WriteFixedString(d6.AsSpan(24, 11), "BotBuyer");
            BinaryPrimitives.WriteUInt32LittleEndian(d6.AsSpan(36, 4), buyerId);
            d6[40] = 0;
            GameProtocol.WriteFixedString(d6.AsSpan(41, 11), "_System_");
            GameProtocol.WriteFixedString(d6.AsSpan(52, 11), "BotSeller");
            shelfBlock.AsSpan(0, 144).CopyTo(d6.AsSpan(64, 144));
            await fakeEx.SendAsync(d6, stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => !host.ShopPurchaseHasPendingForTest(buyer), stop.Token).ConfigureAwait(false);
            Assert(buyer.Money == 500 && buyer.Inventory![12].ItemIndex == 100,
                "shop bot TCP: the _System_ D6 completes the bot purchase without a local wallet debit (EXDS-side WCoinC)");
        }
        finally
        {
            if (buyerClient is not null) await buyerClient.DisposeAsync().ConfigureAwait(false);
            stop.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            joinListener.Stop(); dsListener.Stop(); exListener.Stop();
        }
        Console.WriteLine("[PersonalShopBotIntegrationSelfTest] PASS — bot route: CG/05→U6/20, D4 reject, _System_ D6, D9 Gremory notice");
    }

    private static async Task<(ushort Id, ClientSession Session)> LoginSelectShopBuyerAsync(
        GameServerHost host, FakeClient client, FakeJoinLinkServer fakeJoin, FakeDataServer fakeDs,
        string account, string character, long accountIndex, long characterIndex, uint money,
        int sourceSlot, CancellationToken cancellationToken)
    {
        await client.SendWireAsync(BuildClientLogin(account, "pw"), cancellationToken).ConfigureAwait(false);
        byte[] login = await fakeJoin.ReadFrameOfHeadAsync(0x01, 120, cancellationToken).ConfigureAwait(false);
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4, 2));
        // ★ 2026-11-06（D-42 收尾）：身份改由登录应答 [24..31] 采纳 —— 进世界 0x40 扩展时序已撤除。
        await fakeJoin.SendLoginReplyAsync(id, JoinAuthProtocol.ResultSuccess, account, cancellationToken,
            accountIndex: accountIndex).ConfigureAwait(false);
        _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellationToken).ConfigureAwait(false);
        byte[] select = new byte[12];
        select[0] = 0xC1; select[1] = 12; select[2] = 0xF3; select[3] = CharacterOpsProtocol.CgSubInfo;
        GameProtocol.WriteFixedString(select.AsSpan(4, 8), character);
        await client.SendAsync(select, cancellationToken).ConfigureAwait(false);
        byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellationToken,
            expectedHead: CharacterOpsProtocol.DgHeadSelect, expectedSub: CharacterOpsProtocol.DgSub).ConfigureAwait(false);
        await fakeDs.SendCharacterSelectAsync(selectRequest, cancellationToken,
            inventoryItemIndex: 100, money: money, characterName: character, characterIndex: characterIndex,
            inventorySlotIndex: sourceSlot).ConfigureAwait(false);
        _ = await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellationToken).ConfigureAwait(false);
        // ★ F-4：OnCharacterEntry 现在真的派发 ⇒ Welcome.lua 的 3 条 0x0D 公告进入下行流。
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellationToken).ConfigureAwait(false);
        await WaitUntilWarehouseIdentityAsync(() =>
            host.ResolveSessionForLinkTest(id)?.JoinAccountIndex == accountIndex, cancellationToken).ConfigureAwait(false);
        ClientSession session = GetLiveClientSession(host, id);
        return (id, session);
    }

    private static byte[] BuildShopPurchaseD8(string owner, byte[] block, byte payType = 0)
    {
        byte[] frame = new byte[868];
        frame[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), 868);
        frame[3] = 0x7C; frame[4] = 0x20; frame[5] = 1;
        GameProtocol.WriteFixedString(frame.AsSpan(6, 10), owner);
        GameProtocol.WriteFixedString(frame.AsSpan(17, 45), "purchase fixture");
        frame[62] = 1; frame[63] = payType; BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(64, 4), 1);
        block.CopyTo(frame, 68);
        return frame;
    }

    private static byte[] BuildShopPurchaseShelfBlock(byte[] item, uint price)
    {
        byte[] block = new byte[800];
        BinaryPrimitives.WriteInt32LittleEndian(block, 0);
        for (int i = 0; i < 5; i++)
        {
            Span<byte> row = block.AsSpan(4 + 25 * i, 25);
            row[0] = 0xFF; row[7] = 0x80; row[9] = 0xF0;
            for (int jewel = 0; jewel < 5; jewel++)
            {
                int offset = 144 + 90 * i + 18 * jewel;
                block[offset] = block[offset + 1] = block[offset + 2] = block[offset + 3] = block[offset + 4] = 0xFF;
                block[offset + 5] = 1; block.AsSpan(offset + 7, 11).Fill(0xFF);
            }
        }
        item.CopyTo(block, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(132, 4), price);
        return block;
    }

    private static byte[] BuildShopPurchaseClientFrame(string owner, int slot, byte[] item, uint price)
    {
        byte[] frame = new byte[123];
        frame[0] = 0xC1; frame[1] = (byte)frame.Length; frame[2] = 0x7C; frame[4] = 5;
        GameProtocol.WriteFixedString(frame.AsSpan(9, 11), owner);
        frame[20] = (byte)slot;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(32, 4), 1);
        ItemSlot source = ItemSlot.CreateCleared();
        Assert(ItemRecordDecoder.DecodeInto(source, item), "shop purchase fixture item decodes");
        source.EncodeAppearance15().CopyTo(frame.AsSpan(36, 15));
        for (int i = 0; i < 3; i++) BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(111 + i * 4, 4), i == 0 ? price : 0);
        return frame;
    }

    private static byte[] BuildShopPurchaseD5(ClientSession seller, ClientSession buyer,
        ushort sellerId, ushort buyerId, string sellerName, string sellerAccount, int slot, uint net)
    {
        byte[] raw = new byte[120];
        raw[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1, 2), 120);
        raw[3] = 0x7C; raw[4] = 5;
        GameProtocol.WriteFixedString(raw.AsSpan(5, 11), sellerAccount);
        GameProtocol.WriteFixedString(raw.AsSpan(24, 11), sellerName);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(36, 2), sellerId);
        GameProtocol.WriteFixedString(raw.AsSpan(40, 11), buyer.AccountId!);
        GameProtocol.WriteFixedString(raw.AsSpan(51, 11), buyer.CharacterName!);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(64, 8), buyer.JoinAccountIndex);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(72, 8), 602);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(80, 4), buyerId);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(84, 4), 21);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(88, 4), slot);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(92, 8), net);
        // [100..116] is the jewel credit split (chaos/bless loose+stacks); this fixture is a
        // Zen-only sale, so the four dwords stay zero.
        _ = seller;
        return raw;
    }

    private static byte[] BuildShopPurchaseGremoryPush(uint echo, byte[] item, byte guid, int auth)
    {
        byte[] raw = new byte[72];
        raw[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1, 2), 72);
        raw[3] = 0x7C; raw[4] = 0x50;
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(8, 4), echo);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16, 2), 4);
        raw[18] = guid; item.CopyTo(raw, 19);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(48, 4), auth);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(64, 4), 0x66778899);
        return raw;
    }

    private static byte[] BuildShopPurchaseD6(ClientSession buyer, string owner, byte[] shelfBlock)
    {
        byte[] raw = new byte[864];
        raw[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1, 2), 864);
        raw[3] = 0x7C; raw[4] = 6;
        GameProtocol.WriteFixedString(raw.AsSpan(5, 11), buyer.AccountId!);
        BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(16, 8), buyer.JoinAccountIndex);
        GameProtocol.WriteFixedString(raw.AsSpan(24, 11), buyer.CharacterName!);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(36, 4), (uint)buyer.Id);
        raw[40] = 0;
        GameProtocol.WriteFixedString(raw.AsSpan(52, 11), owner);
        shelfBlock.CopyTo(raw, 64);
        return raw;
    }

    private static async Task<byte[]> WaitShopPurchaseUplinkAsync(FakeExDataServerCapture fakeEx, byte sub,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            byte[]? frame = await fakeEx.TryWaitFrameAsync(deadline - DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            if (frame is { Length: >= 5 } && frame[0] == 0xC2 && frame[3] == 0x7C && frame[4] == sub)
                return frame;
        }
        throw new TimeoutException($"shop purchase: no 0x7C/{sub:X2} uplink arrived");
    }

    /// <summary>
    /// EX30-02/EX30-01: wallet and Ruud pay types end-to-end plus the recovery-journal
    /// reconciler drill. Runs against the same fake-upstream harness as the Zen settlement
    /// test; the wallet itself is EXDS authority, so the GS assertions pin the GS-side
    /// half: no local Zen movement for pay types 1/2/3, Ruud mirrors obj+224, and the
    /// journal sweep closes journals idempotently.
    /// </summary>
    internal static async Task RunShopPurchasePayTypesAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.ShopPayTypes", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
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
            ServerName = "PersonalShopPayTypes",
            ServerCode = 21,
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            ConnectServerPort = 0,
            EnableMonsterSimulation = false,
            PersonalShopMoneyCommisionRate = 0,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            PendingSaveDirectory = Path.Combine(directory, "outbox"),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        FakeClient? sellerClient = null;
        FakeClient? buyerClient = null;
        try
        {
            await WaitUntilAsync(() => host.ShopPurchaseItemTableReadyForTest(), stop.Token).ConfigureAwait(false);
            InjectTradeableItemForShopTest(host, 100);
            sellerClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort sellerId, ClientSession seller) = await LoginSelectShopBuyerAsync(
                host, sellerClient, fakeJoin, fakeDs, "selleracct", "Seller", accountIndex: 501,
                characterIndex: 601, money: 10, sourceSlot: 12, stop.Token).ConfigureAwait(false);
            buyerClient = await ConnectClientAsync(port, stop.Token).ConfigureAwait(false);
            (ushort buyerId, ClientSession buyer) = await LoginSelectShopBuyerAsync(
                host, buyerClient, fakeJoin, fakeDs, "buyeracct", "CashBuyer", accountIndex: 502,
                characterIndex: 602, money: 10, sourceSlot: 12, stop.Token).ConfigureAwait(false);

            byte[] itemRecord = ItemRecordEncoder.Encode(seller.Inventory![12]);
            byte[] shelfBlock = BuildShopPurchaseShelfBlock(itemRecord, price: 100);

            // ================================================================
            // Wallet purchase (payType 2 = WCoinP): the buyer's Zen is BELOW the price on
            // purpose - the wallet lives in CashShopData and EXDS gates it, so CG/05 must
            // still forward the U4 and neither side may touch session Zen.
            // ================================================================
            await fakeEx.SendAsync(BuildShopPurchaseD8("Seller", shelfBlock, payType: 2), stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("Seller", 0), stop.Token).ConfigureAwait(false);
            byte[] cashRequest = BuildShopPurchaseClientFrame("Seller", 0, itemRecord, price: 100);
            await buyerClient.SendAsync(cashRequest, stop.Token).ConfigureAwait(false);
            byte[] cashU4 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x04, stop.Token).ConfigureAwait(false);
            Assert(cashU4.Length == 88 && GameProtocol.ReadFixedString(cashU4.AsSpan(5, 11)) == "buyeracct",
                "EX30-02 GS: wallet purchase forwards U4 without a local Zen balance check");
            Assert(host.ShopPurchaseHasPendingForTest(buyer),
                "EX30-02 GS: wallet purchase registers the pending reservation");

            byte[] cashD5 = BuildShopPurchaseD5(seller, buyer, sellerId, buyerId, "Seller", "selleracct", 0, 100);
            await fakeEx.SendAsync(cashD5, stop.Token).ConfigureAwait(false);
            byte[] cashU7 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x10, stop.Token).ConfigureAwait(false);
            byte[] cashU5 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x05, stop.Token).ConfigureAwait(false);
            Assert(cashU7.Length == 36 && cashU5.Length == 120 && cashU5[32] == 0,
                "EX30-02 GS: wallet D5 still settles through U7 then U5 switch 0");
            Assert(seller.Money == 10,
                "EX30-02 GS: wallet sale does NOT credit seller Zen (EXDS credits the seller wallet at settle)");

            byte[] cashD6 = BuildShopPurchaseD6(buyer, "Seller", shelfBlock);
            await fakeEx.SendAsync(cashD6, stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => !host.ShopPurchaseHasPendingForTest(buyer), stop.Token).ConfigureAwait(false);
            Assert(buyer.Money == 10,
                "EX30-02 GS: successful wallet D6 leaves the buyer's Zen untouched (EXDS debited CashShopData)");

            // ================================================================
            // Ruud purchase (payType 4): obj+224 is GS-local on both ends.
            // ================================================================
            await fakeEx.SendAsync(BuildShopPurchaseD8("Seller", shelfBlock, payType: 4), stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.ShopPurchaseHasShelfForTest("Seller", 0), stop.Token).ConfigureAwait(false);
            await buyerClient.SendAsync(cashRequest, stop.Token).ConfigureAwait(false);
            byte[] ruudShort = await ReadShopFrameAsync(buyerClient.Stream,
                f => f.Length == 21 && f[0] == 0xC1 && f[2] == 0x7C && f[3] == 0x05 && f[4] == 2,
                "C4 CG/05 insufficient status", stop.Token).ConfigureAwait(false);
            Assert(ruudShort[4] == 2 && buyer.Money == 10,
                "EX30-02 GS: pay type 4 with an empty Ruud balance is refused with status 2 and no U4");

            buyer.Attributes!.RuudMoney = 500;
            await buyerClient.SendAsync(cashRequest, stop.Token).ConfigureAwait(false);
            byte[] ruudU4 = await WaitShopPurchaseUplinkAsync(fakeEx, 0x04, stop.Token).ConfigureAwait(false);
            Assert(ruudU4.Length == 88,
                "EX30-02 GS: funded Ruud purchase forwards U4");
            byte[] ruudD5 = BuildShopPurchaseD5(seller, buyer, sellerId, buyerId, "Seller", "selleracct", 0, 100);
            await fakeEx.SendAsync(ruudD5, stop.Token).ConfigureAwait(false);
            _ = await WaitShopPurchaseUplinkAsync(fakeEx, 0x10, stop.Token).ConfigureAwait(false);
            _ = await WaitShopPurchaseUplinkAsync(fakeEx, 0x05, stop.Token).ConfigureAwait(false);
            Assert(seller.Attributes!.RuudMoney == 100 && seller.Money == 10,
                "EX30-02 GS: Ruud sale credits the seller's obj+224 mirror, not Zen");
            byte[] ruudD6 = BuildShopPurchaseD6(buyer, "Seller", shelfBlock);
            await fakeEx.SendAsync(ruudD6, stop.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => !host.ShopPurchaseHasPendingForTest(buyer), stop.Token).ConfigureAwait(false);
            Assert(buyer.Attributes.RuudMoney == 400 && buyer.Money == 10,
                "EX30-02 GS: successful Ruud D6 debits the buyer's obj+224 mirror only");

            // ================================================================
            // EX30-01: the recovery-journal reconciler - classification, rename-once
            // idempotency, and the second sweep being a no-op.
            // ================================================================
            string recoveryDirectory = Path.Combine(AppContext.BaseDirectory, "ShopPurchaseRecovery");
            Directory.CreateDirectory(recoveryDirectory);
            byte[] successD6 = new byte[864]; successD6[40] = 0;
            byte[] rejectD4 = new byte[32]; rejectD4[28] = 8;
            File.WriteAllText(Path.Combine(recoveryDirectory, "purchase-9101-1.json"), JsonSerializer.Serialize(new
            {
                State = "RecoveryRequired", SessionId = 9101, SessionToken = 1L, Account = "buyeracct",
                BuyerName = "CashBuyer", OwnerName = "Seller", ShopSlot = 0, Price = 100L, NetPrice = 100L,
                PayType = (byte)2, RecordedUtc = DateTimeOffset.UtcNow,
                Reason = "bench", D6Hex = Convert.ToHexString(successD6), AutomaticRetry = false,
            }));
            File.WriteAllText(Path.Combine(recoveryDirectory, "purchase-9101-2.json"), JsonSerializer.Serialize(new
            {
                State = "RecoveryRequired", SessionId = 9102, SessionToken = 2L, Account = "buyeracct",
                BuyerName = "CashBuyer", OwnerName = "Seller", ShopSlot = 0, Price = 100L, NetPrice = 100L,
                PayType = (byte)0, RecordedUtc = DateTimeOffset.UtcNow,
                Reason = "bench", D6Hex = Convert.ToHexString(successD6), AutomaticRetry = false,
            }));
            File.WriteAllText(Path.Combine(recoveryDirectory, "purchase-9101-3.json"), JsonSerializer.Serialize(new
            {
                State = "RecoveryRequired", SessionId = 9103, SessionToken = 3L, Account = "buyeracct",
                BuyerName = "CashBuyer", OwnerName = "Seller", ShopSlot = 0, Price = 100L, NetPrice = 100L,
                PayType = (byte)2, RecordedUtc = DateTimeOffset.UtcNow,
                Reason = "bench", D6Hex = Convert.ToHexString(rejectD4), AutomaticRetry = false,
            }));
            File.WriteAllText(Path.Combine(recoveryDirectory, "purchase-9101-4.json"), JsonSerializer.Serialize(new
            {
                State = "RecoveryRequired", SessionId = 9104, SessionToken = 4L, Account = "buyeracct",
                BuyerName = "CashBuyer", OwnerName = "Seller", ShopSlot = 0, Price = 100L, NetPrice = 100L,
                PayType = (byte)2, RecordedUtc = DateTimeOffset.UtcNow,
                Reason = "bench", D6Hex = string.Empty, AutomaticRetry = false,
            }));

            IReadOnlyList<GameServerHost.ShopRecoveryOutcome> sweep = await host.RunShopRecoverySweepAsync(stop.Token).ConfigureAwait(false);
            Assert(sweep.Count == 4, $"EX30-01 GS: the sweep classified every journal (got {sweep.Count})");
            Assert(File.Exists(Path.Combine(recoveryDirectory, "purchase-9101-1.json.WalletAuthoritative")),
                "EX30-01 GS: wallet D6 success closes as WalletAuthoritative (EXDS owns the wallet movement)");
            Assert(File.Exists(Path.Combine(recoveryDirectory, "purchase-9101-2.json.ManualReviewRequired")),
                "EX30-01 GS: Zen D6 success stays ManualReviewRequired (character-save debit needs a human)");
            Assert(File.Exists(Path.Combine(recoveryDirectory, "purchase-9101-3.json.RejectedNoDebit")),
                "EX30-01 GS: D4 rejection closes as RejectedNoDebit");
            Assert(File.Exists(Path.Combine(recoveryDirectory, "purchase-9101-4.json")),
                "EX30-01 GS: a journal without an EXDS decision stays in place for the next sweep");

            IReadOnlyList<GameServerHost.ShopRecoveryOutcome> secondSweep = await host.RunShopRecoverySweepAsync(stop.Token).ConfigureAwait(false);
            Assert(secondSweep.Count == 1 && secondSweep[0].State == "PendingExdsDecision",
                "EX30-01 GS: the second sweep only revisits the undecided journal (idempotent replay drill)");
            Assert(!File.Exists(Path.Combine(recoveryDirectory, "purchase-9101-1.json")),
                "EX30-01 GS: closed journals are renamed, never deleted or reprocessed");

            foreach (string leftover in Directory.GetFiles(recoveryDirectory, "purchase-9101-*"))
                try { File.Delete(leftover); } catch (IOException) { }
        }
        finally
        {
            if (sellerClient is not null) await sellerClient.DisposeAsync().ConfigureAwait(false);
            if (buyerClient is not null) await buyerClient.DisposeAsync().ConfigureAwait(false);
            stop.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            joinListener.Stop(); dsListener.Stop(); exListener.Stop();
        }
        Console.WriteLine("[PersonalShopPayTypesIntegrationSelfTest] PASS - wallet payType 2, Ruud payType 4, EX30-01 reconciler drill");
    }
}

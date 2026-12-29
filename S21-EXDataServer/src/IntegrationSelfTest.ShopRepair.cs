using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.EXDataServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>Runs repaired shop branches through real client TCP sockets and the host dispatcher.</summary>
    public static async Task RunShopRepairAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CancellationToken ct = cancellation.Token;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.EXDataServer.ShopRepair", Guid.NewGuid().ToString("N"));
        using var log = new ServerLog(logDirectory);
        var repository = new TestRepository();
        // EX30-02: the reserve-time wallet debit needs real CashShopData rows for buyer and seller.
        repository.SeedWallet("buyer", 5000, 4000, 3000);
        repository.SeedWallet("acct01", 5000, 4000, 3000);
        await using var host = new EXDataServerHost(new() { ListenPort = 0, UseControlIp = false, CaptureOnly = false }, log, repository);
        Task running = host.RunAsync(ct);
        try
        {
        using var ownerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        using var buyerClient = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await ownerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        await buyerClient.ConnectAsync(IPAddress.Loopback, host.BoundPort, ct);
        NetworkStream ownerStream = ownerClient.GetStream();
        NetworkStream buyerStream = buyerClient.GetStream();
        await ownerStream.WriteAsync(BuildRegistration(1, 55901, "Shop-Owner", 23), ct);
        await ReadFrameAsync(ownerStream, ct);
        await buyerStream.WriteAsync(BuildRegistration(2, 55902, "Shop-Buyer", 30), ct);
        await ReadFrameAsync(buyerStream, ct);

        ShopCache shops = State<ShopCache>(host, "_shopCache");
        State<NameCache>(host, "_nameCache").Upsert(new NameCacheEntry("Owner", "acct01", 77, 101, 23, 0));
        ShopNode shop = shops.GetOrAdd("Owner", "acct01", 0);
        shop.ShopName = "Before";
        shop.SellType = 1;
        shop.PayType = 1;
        shop.Status = 1;

        // C-8: branch zero updates the database and clears Status, but does not rewrite
        // cached title/pay type. The response and both server broadcasts cross TCP.
        await ownerStream.WriteAsync(BuildShopProfile("acct01", "Owner", "After", 0, 3), ct);
        byte[] profile = await ReadFrameAsync(ownerStream, ct);
        byte[] ownerBroadcast = await ReadFrameAsync(ownerStream, ct);
        byte[] buyerBroadcast = await ReadFrameAsync(buyerStream, ct);
        Assert(profile.Length == 40 && profile[38] == ShopVerdicts.Found, "C-8 branch 0 sends native verdict");
        Assert(ownerBroadcast.Length == 68 && buyerBroadcast.Length == 68 &&
               ExProtocol.ReadFixedString(ownerBroadcast.AsSpan(17, 45)) == "Before" &&
               ownerBroadcast[62] == 0 && ownerBroadcast[63] == 1,
            "C-8 database update leaves cached title/pay type untouched and broadcasts the cache");
        Assert(shop.ShopName == "Before" && shop.PayType == 1 && shop.SellType == 1,
            "C-8 profile branch only changes the native cache status byte");

        // C-8: no synthetic empty-name gate before branch 2. The native path inserts a row,
        // creates the cache node, then returns its 49 verdict and broadcast.
        int insertsBeforeEmptyName = repository.InsertShopRowCalls;
        await ownerStream.WriteAsync(BuildShopProfile("acct01", string.Empty, "", 2, 0), ct);
        byte[] emptyNameAnswer = await ReadFrameAsync(ownerStream, ct);
        Assert(emptyNameAnswer[38] == ShopVerdicts.InsertDone &&
               repository.InsertShopRowCalls == insertsBeforeEmptyName + 1,
            "C-8 empty name reaches the native branch-2 insert path");
        await AssertQuietAsync(ownerClient.Client, "C-8 empty-name node is not findable for the post-handler broadcast", ct);
        await AssertQuietAsync(buyerClient.Client, "C-8 empty-name branch emits no peer broadcast", ct);

        // C-5: the switch short circuit echoes [32] in response[40] and never enters SQL.
        byte[] switchRequest = ShopC2(96, 0x05);
        ExProtocol.WriteFixedString(switchRequest.AsSpan(5, 11), "buyer");
        ExProtocol.WriteFixedString(switchRequest.AsSpan(16, 11), "BuyerChar");
        switchRequest[32] = 7;
        BinaryPrimitives.WriteInt32LittleEndian(switchRequest.AsSpan(84, 4), 1);
        int queriesBeforeSwitch = repository.QueryCalls;
        int executesBeforeSwitch = repository.ExecuteCalls;
        await ownerStream.WriteAsync(switchRequest, ct);
        byte[] switchAnswer = await ReadFrameAsync(buyerStream, ct);
        Assert(switchAnswer.Length == 864 && switchAnswer[40] == 7 &&
               repository.QueryCalls == queriesBeforeSwitch && repository.ExecuteCalls == executesBeforeSwitch,
            "C-5 switch early answer echoes the request without SQL");

        // C-1 and the purchase push: route a real 0x04 request from buyer GS to the owner GS,
        // asserting the overlap and the [62..63] hole on the emitted 120-byte C2 frame.
        shop.Status = 1;
        shop.PayType = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(0, 4), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(shop.Blocks[2].AsSpan(132, 4), 50);
        byte[] buy = ShopC2(96, 0x04);
        ExProtocol.WriteFixedString(buy.AsSpan(5, 11), "buyer");
        buy[23] = 0xA0; buy[24] = 0xA1; buy[25] = 0xA2; buy[26] = 0xA3;
        BinaryPrimitives.WriteInt64LittleEndian(buy.AsSpan(32, 8), 0x0807060504030201);
        BinaryPrimitives.WriteInt64LittleEndian(buy.AsSpan(40, 8), 0x1817161514131211);
        ExProtocol.WriteFixedString(buy.AsSpan(48, 12), "Owner");
        BinaryPrimitives.WriteInt32LittleEndian(buy.AsSpan(60, 4), 2);
        await buyerStream.WriteAsync(buy, ct);
        byte[] purchaseOrder = await ReadFrameAsync(ownerStream, ct);
        Assert(purchaseOrder.Length == 120 && purchaseOrder[3] == 0x7C && purchaseOrder[4] == 0x05,
            "C-1 purchase handler emits the 120-byte C2 7C/05 push");
        Assert(purchaseOrder[58] == 0xA0 && purchaseOrder[59] == 0xA1 && purchaseOrder[60] == 0xA2 && purchaseOrder[61] == 0xA3 &&
               purchaseOrder[62] == 0 && purchaseOrder[63] == 0 &&
               BinaryPrimitives.ReadInt64LittleEndian(purchaseOrder.AsSpan(64, 8)) == 0x0807060504030201 &&
               BinaryPrimitives.ReadInt64LittleEndian(purchaseOrder.AsSpan(72, 8)) == 0x1817161514131211,
            "C-1 production push preserves its overlapping byte, two-byte hole, and three native fields");
        Assert(shop.SlotInUse[5], "purchase handler reserves the display slot before settlement");

        // C-4 / EX-W02: the wallet delivery is all-or-nothing. A failing item persistence
        // statement must hand NOTHING over, write NO Deliver marker and answer the failure
        // verdict - the reserve is refunded instead of charging a buyer for goods that never
        // landed. The native branch ("ignore the failed INSERT/UPDATE, still answer 864/0") is
        // recorded as a deliberate deviation in EXDataServer_现状总账 §二 EX-W02.
        byte[] block = shop.Blocks[2];
        PutItem(block, 0, 6344); // ItemGroup 25 pentagram
        block.AsSpan(144, 450).Fill(0xFF);
        block.AsSpan(144, 18).Clear(); block[145] = 7;
        PutItem(block, 1, 6324); // ItemGroup 6 / KindA 106 wing core
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(4 + 25 + 3, 4), 0x01020304);
        repository.NextPentagramIndexValue = 300;
        repository.FailJewelWrite = true;
        repository.FailWingWrite = true;
        int gremoryBeforeFailure = repository.GremoryCaseCalls;
        int jewelBeforeFailure = repository.JewelWrites;
        int wingBeforeFailure = repository.WingWrites;
        byte[] settle = BuildShopSettle("buyer", "BuyerChar", "acct01", "Owner", targetSlot: 1, shopSlot: 2);
        await ownerStream.WriteAsync(settle, ct);
        byte[] refusedSettlement = await ReadFrameAsync(buyerStream, ct);
        Assert(refusedSettlement.Length == 864 && refusedSettlement[40] == ShopVerdicts.BuyFailed,
            "EX-W02 a rolled-back delivery answers 864/BuyFailed instead of the native silent 864/0");
        Assert(repository.GremoryCaseCalls == gremoryBeforeFailure && repository.JewelWrites == jewelBeforeFailure
            && repository.WingWrites == wingBeforeFailure,
            "EX-W02 the rolled-back delivery hands over nothing (no GremoryCase, Pentagram or WingCore row)");
        Assert(!repository.WalletLedger.Any(row => row.Kind == "Deliver" && row.ShopSlot == 2),
            "EX-W02 no Deliver marker is written for goods that were never handed over");
        Assert(repository.WalletLedger.Any(row => row.Kind == "Refund" && row.ShopSlot == 2),
            "EX-W02 the buyer's reserve is refunded when the delivery transaction fails");

        // The retried sale: the failed attempt released the slot reservation with the refund, so
        // the buyer has to reserve the slot again (a fresh 0x7C/04) before the settle can land.
        shop.SlotInUse[5] = true;
        repository.FailJewelWrite = false;
        repository.FailWingWrite = false;
        await ownerStream.WriteAsync(settle, ct);
        byte[] jewelPush = await ReadFrameAsync(buyerStream, ct);
        byte[] corePush = await ReadFrameAsync(buyerStream, ct);
        byte[] settlement = await ReadFrameAsync(buyerStream, ct);
        Assert(jewelPush.Length == 72 && corePush.Length == 72 && settlement.Length == 864 && settlement[40] == 0,
            "EX-W02 the retried delivery hands both items over and answers the 864-byte success");
        Assert(repository.WalletLedger.Any(row => row.Kind == "Deliver" && row.ShopSlot == 2),
            "EX-W02 the committed delivery writes the Deliver marker inside the same transaction");
        Assert(await WaitUntilAsync(() => BinaryPrimitives.ReadUInt32LittleEndian(block) == ShopNode.EmptyDisplaySlot, ct),
            "C-3 cache reset follows the already-transmitted 864-byte answer");
        Assert(repository.JewelWrites == jewelBeforeFailure + 1 && repository.WingWrites == wingBeforeFailure + 1
            && shop.SlotInUse[5],
            "C-4 runs both persistence branches in the committed transaction while keeping the native reservation bit");
        Assert(BinaryPrimitives.ReadUInt32LittleEndian(block) == ShopNode.EmptyDisplaySlot,
            "C-3 settlement resets the display-slot sentinel");
        Assert(block.AsSpan(4, 125).ToArray().All(static value => value == 0xFF) &&
               block.AsSpan(132, 12).ToArray().All(static value => value == 0),
            "C-3 settlement resets item bytes and prices");
        Assert(block[144] == 0xFF && block[600] == 0 && block.AsSpan(612, 25).ToArray().All(static value => value == 0xFF),
            "C-3 settlement resets the Pentagram and WingCore extension sentinels");

        int gremoryBeforeRepeat = repository.GremoryCaseCalls;
        await ownerStream.WriteAsync(settle, ct);
        byte[] repeatSettlement = await ReadFrameAsync(buyerStream, ct);
        Assert(repeatSettlement.Length == 864 && repeatSettlement[40] == ShopVerdicts.BuyFailed &&
               repository.GremoryCaseCalls == gremoryBeforeRepeat,
            "C-3 a second settlement cannot deliver the already-sold cached items again");

        // C-15: rebuild two persisted extension records, with exact query keys and payloads,
        // then inspect the shelf broadcast that crossed the same TCP connections.
        var persisted = Enumerable.Repeat((byte)0xFF, ShopNode.DbItemsSize).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(persisted.AsSpan(0, 4), 0);
        byte[] firstSlot = persisted.AsSpan(0, ShopNode.DbSlotSize).ToArray();
        PutItem(firstSlot, 0, 6344);
        firstSlot[4 + 15] = 7;
        firstSlot.AsSpan(4 + 16, 4).Fill(0xFF);
        PutItem(firstSlot, 1, 6324);
        BinaryPrimitives.WriteInt32BigEndian(firstSlot.AsSpan(4 + 25 + 3, 4), 0x01020304);
        firstSlot.CopyTo(persisted, 0);
        repository.SeedShopRow("acct01", "Rebuild", persisted);
        repository.PentagramBackfillRow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Type"] = "0", ["Index"] = "7", ["Attribute"] = "1", ["ItemSection"] = "2", ["ItemType"] = "4660", ["ItemLevel"] = "5",
            ["OptionIndexRank1"] = "6", ["OptionLevelRank1"] = "7", ["OptionIndexRank2"] = "8", ["OptionLevelRank2"] = "9",
            ["OptionIndexRank3"] = "10", ["OptionLevelRank3"] = "11", ["OptionIndexRank4"] = "12", ["OptionLevelRank4"] = "13",
            ["OptionIndexRank5"] = "14", ["OptionLevelRank5"] = "15", ["MasteryOptionIndex"] = "16",
        };
        byte[] wingInfo = Enumerable.Range(0, 25).Select(static value => (byte)value).ToArray();
        repository.WingCoreBackfillRow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["coreSerial"] = "16909060", ["coreSlot"] = "9", ["itemInfoHex"] = Convert.ToHexString(wingInfo),
        };
        await ownerStream.WriteAsync(BuildShopProfile("acct01", "Rebuild", "Persisted", 1, 2), ct);
        byte[] rebuildAnswer = await ReadFrameAsync(ownerStream, ct);
        byte[] rebuiltOwnerShelf = await ReadFrameAsync(ownerStream, ct);
        byte[] rebuiltBuyerShelf = await ReadFrameAsync(buyerStream, ct);
        Assert(rebuildAnswer.Length == 40 && rebuildAnswer[38] == 32 && rebuiltOwnerShelf.Length == 868 && rebuiltBuyerShelf.Length == 868,
            "C-15 branch-1 rebuild responds and broadcasts one reconstructed shelf block");
        Assert(rebuiltOwnerShelf[68 + 144] == 0 && rebuiltOwnerShelf[68 + 145] == 7 &&
               BinaryPrimitives.ReadUInt16LittleEndian(rebuiltOwnerShelf.AsSpan(68 + 148, 2)) == 0x1234 &&
               rebuiltOwnerShelf[68 + 161] == 16,
            "C-15 PentagramJewel fields are reconstructed at the 18-byte item extension offset");
        Assert(BinaryPrimitives.ReadInt64LittleEndian(rebuiltOwnerShelf.AsSpan(68 + 640, 8)) == 0x01020304 &&
               BinaryPrimitives.ReadInt32LittleEndian(rebuiltOwnerShelf.AsSpan(68 + 648, 4)) == 9 &&
               rebuiltOwnerShelf.AsSpan(68 + 652, 25).SequenceEqual(wingInfo),
            "C-15 WingCoreItem serial, slot, and varbinary itemInfo are reconstructed");
        Assert(repository.PentagramBackfillQueries == 1 && repository.WingCoreBackfillQueries == 1 &&
               repository.SqlCalls.Any(call => call.Sql.Contains("FROM PentagramJewel", StringComparison.Ordinal) &&
                   (string)call.Parameters.Single(parameter => parameter.Name == "@account").Value == "acct01" &&
                   (string)call.Parameters.Single(parameter => parameter.Name == "@name").Value == "Rebuild" &&
                   (int)call.Parameters.Single(parameter => parameter.Name == "@index").Value == 7) &&
               repository.SqlCalls.Any(call => call.Sql.Contains("FROM WingCoreItem", StringComparison.Ordinal) &&
                   (long)call.Parameters.Single(parameter => parameter.Name == "@serial").Value == 0x01020304),
            "C-15 backfill SQL binds account/name/index/serial values and reads the varbinary through hex conversion");
        }
        finally
        {
            cancellation.Cancel();
            await running.ConfigureAwait(false);
        }
        Console.WriteLine("SHOP TCP REGRESSION PASSED: profile, native purchase layout, settlement failure/reset, extension backfill.");
    }

    private static byte[] ShopC2(int length, byte sub)
    {
        byte[] frame = new byte[length];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)length);
        frame[3] = 0x7C;
        frame[4] = sub;
        return frame;
    }

    private static byte[] BuildShopSettle(string account, string name, string ownerAccount, string ownerName, int targetSlot, int shopSlot)
    {
        byte[] frame = ShopC2(96, 0x05);
        ExProtocol.WriteFixedString(frame.AsSpan(5, 11), account);
        ExProtocol.WriteFixedString(frame.AsSpan(16, 11), name);
        ExProtocol.WriteFixedString(frame.AsSpan(56, 11), ownerAccount);
        ExProtocol.WriteFixedString(frame.AsSpan(67, 11), ownerName);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(84, 4), targetSlot);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(88, 4), shopSlot);
        return frame;
    }
}

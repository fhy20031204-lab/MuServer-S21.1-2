using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>Real client and DataServer TCP regression for warehouse open/read/close/save.</summary>
internal static class WarehouseIntegrationSelfTest
{
    public static async Task RunAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Warehouse", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        string itemXml = "<ItemList><Section Index=\"0\">"
            + "<Item Index=\"1\" Width=\"1\" Height=\"1\" Name=\"Warehouse Probe\" Durability=\"10\" Value=\"1500\""
            + " Repair=\"1\" Slot=\"255\" Level=\"0\" ItemGroup=\"0\" KindA=\"0\" KindB=\"0\"/>"
            + "<Item Index=\"2\" Width=\"2\" Height=\"2\" Name=\"Warehouse Crate\" Durability=\"10\" Value=\"1500\""
            + " Repair=\"1\" Slot=\"255\" Level=\"0\" ItemGroup=\"0\" KindA=\"0\" KindB=\"0\"/>"
            + "</Section></ItemList>";
        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath, itemXml);
        ItemTable itemTable = ItemTable.Parse(itemXml);
        string luckyXmlPath = Path.Combine(logDirectory, "LuckySystem.xml");
        File.WriteAllText(luckyXmlPath,
            "<LuckySystem><LuckyListItem><ItemList ListID=\"1\" Group=\"0\">"
            + "<Item Category=\"0\" Index=\"1\"/></ItemList></LuckyListItem></LuckySystem>");
        using var ds = new WarehousePeer();
        using var js = new WarehousePeer();
        using var ex = new WarehousePeer();
        Task dsLoop = ds.AcceptAsync();
        Task jsLoop = js.AcceptAndHoldAsync();
        Task exLoop = ex.AcceptAndHoldAsync();

        int gamePort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "WarehouseIntegration",
            ServerCode = 20,
            ServerPort = gamePort,
            DataServerAddress = "127.0.0.1", DataServerPort = ds.Port,
            JoinServerAddress = "127.0.0.1", JoinServerPort = js.Port,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = ex.Port,
            ConnectServerPort = 0,
            EnableMonsterSimulation = false,
            ItemDataPath = itemXmlPath,
            LuckySystemDataPath = luckyXmlPath,
            // ★ G-38④：本用例刻意把个人码门打开，验 sub_1404A9040 建模后「开=1 不再恒拒」。
            PersonalCodeCheck = true,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = false,
            ReconnectDelayMs = 100,
            UseTransportCipher = false,
            PendingSaveDirectory = Path.Combine(logDirectory, "outbox"),
        };

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(stop.Token);
        using var client = await ConnectClientAsync(gamePort, stop.Token).ConfigureAwait(false);
        // ★ 2026-11-04 G-51 轮顺带修复：ClientListener 在 accept 后按原版先下发 17B
        //   C1 11 22 00 …"10405"（真客户端收到它之前不弹登录框，见 ClientListener.cs:481）。
        //   本用例走裸 TcpClient + 不跳帧的 ReadClientFrameAsync，若不消费 hello，
        //   后面的「仓库 open ACK 应为 C3 0C B2 02」就会读到 hello 并恒红。
        byte[] hello = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(hello.Length == 17 && hello[0] == 0xC1 && hello[1] == 0x11
               && hello[2] == 0x22 && hello[3] == 0x00
               && hello.AsSpan(12, 5).SequenceEqual("10405"u8),
            "GS hello C1 11 22 00 …\"10405\" arrives immediately after accept");
        int sessionId = await WaitForSessionAsync(host, stop.Token).ConfigureAwait(false);
        Assert(host.PrepareWarehouseSocketTestSession(sessionId, out int npcIndex), "fixture creates live player and class-0xF0 NPC");

        byte[] talk = ClientCodeRemap.ToWireFrame([0xC1, 0x05, WarehouseProtocol.ClientNpcTalk,
            (byte)(npcIndex >> 8), (byte)npcIndex]);
        await client.GetStream().WriteAsync(talk, stop.Token).ConfigureAwait(false);
        byte[] readRequest = await ds.ReadDevsFrameAsync(stop.Token).ConfigureAwait(false);
        Assert(readRequest.Length == 40
            && readRequest.AsSpan(0, 10).SequenceEqual(new byte[] { 0x38, 0x28, 0, 0, 0, 0xF9, 0, 0, 0x05, 0 }),
            "NPC conversation reaches DataServer 0x05/00 as a 40-byte request");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(readRequest.AsSpan(10, 2)) == sessionId
            && GameProtocol.ReadFixedString(readRequest.AsSpan(12, 11)) == "WHSTEST"
            && BinaryPrimitives.ReadInt32LittleEndian(readRequest.AsSpan(24, 4)) == 0
            && BinaryPrimitives.ReadInt64LittleEndian(readRequest.AsSpan(32, 8)) == 0x0102030405060708,
            "read request carries the live session, account, main warehouse number, and adopted account index");

        byte[] items = Enumerable.Repeat((byte)0xFF, WarehouseProtocol.ItemsLength).ToArray();
        byte[] sourceRecord = new byte[WarehouseProtocol.ItemRecordLength];
        sourceRecord[0] = 1;
        sourceRecord[1] = 0x48;
        sourceRecord[2] = 7;
        sourceRecord[3] = 0x91;
        sourceRecord[7] = 1;
        sourceRecord[9] = 0x06;
        for (int i = 15; i < sourceRecord.Length; i++) sourceRecord[i] = (byte)(0xA0 + i);
        sourceRecord.CopyTo(items, 0);
        byte[] reply = BuildReadReply(readRequest, items, 1_234_567, 42);
        await ds.WriteFrameAsync(reply, stop.Token).ConfigureAwait(false);

        byte[] openAck = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(openAck.AsSpan().SequenceEqual(new byte[] { 0xC3, 0x0C, 0xB2, 0x02, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "read reply begins with native C3 0C B2 02 open acknowledgment");
        byte[] listFrame = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        ItemSlot expectedSlot = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(expectedSlot, sourceRecord);
        ItemDurability.ApplySlotDerivation(expectedSlot, ItemTable.Empty);
        Assert(listFrame.Length == 23
            && listFrame.AsSpan(0, 8).SequenceEqual(new byte[] { 0xC2, 0x00, 0x17, 0x31, 0x00, 0x01, 0x00, 0x00 })
            && BinaryPrimitives.ReadUInt16LittleEndian(listFrame.AsSpan(5, 2)) == 1
            && listFrame[7] == 0 && listFrame.AsSpan(8, 15).SequenceEqual(expectedSlot.EncodeAppearance15()),
            "read reply emits one C2 item row at the original warehouse slot");
        byte[] warehouseMoneyFrame = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        byte[] passwordFrame = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(warehouseMoneyFrame.AsSpan().SequenceEqual(new byte[]
            { 0xC1, 0x0C, 0xB7, 0x01, 0x87, 0xD6, 0x12, 0x00, 0x40, 0xE2, 0x01, 0x00 })
            && passwordFrame.AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x01 }),
            "read reply emits native C1 0C B7 01 money update and C1 04 71 locked flag (PW=42)");

        // ★ G-36：密码仓开仓即锁（state 1）——错 PW ⇒ state 10，正确 PW ⇒ state 12。
        await client.GetStream().WriteAsync(
            ClientCodeRemap.ToWireFrame(BuildPasswordFrame(0, 41)), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x0A }),
            "wrong warehouse password yields native state 10");
        await client.GetStream().WriteAsync(
            ClientCodeRemap.ToWireFrame(BuildPasswordFrame(0, 42)), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x0C }),
            "stored warehouse password unlocks with native state 12");

        // ★ G-38④：PersonalCodeCheck=1 的真比较（一手 sub_1404A9040 两支：存空恒过 / min(10,strlen(存)) 截断）。
        //   旧实现在这个开关下一律回 13（假拒）⇒ 下面五支把它钉成「与原生同判据」。
        ClientSession personalCodeSession = host.ResolveSessionForLinkTest(sessionId)
            ?? throw new InvalidOperationException("G-38④: live session disappeared before the personal-code leg");
        Assert(personalCodeSession.PersonalCode.Length == 0,
            "G-38④: 个人码槽缺省为空（原生 +153 的写点只有 Lua，本包无 DS 装载点 = 已登记 EVIDENCE GAP）");

        await client.GetStream().WriteAsync(ClientCodeRemap.ToWireFrame(
            BuildPasswordFrameWithCode(1, 42, "1234567890")), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x01 }),
            "G-38④: 存量为空 ⇒ n = min(10, 0) = 0 ⇒ 原生恒过 ⇒ 设密成功 state 1（旧实现此处是假拒 13）");

        personalCodeSession.PersonalCode = "7777";
        await client.GetStream().WriteAsync(ClientCodeRemap.ToWireFrame(
            BuildPasswordFrameWithCode(2, 0, "1234")), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x0D }),
            "G-38④: 存量 7777 而供串 1234 ⇒ 逐字节截断比较判负 ⇒ state 13（不是恒拒，是真比较）");

        await client.GetStream().WriteAsync(ClientCodeRemap.ToWireFrame(
            BuildPasswordFrameWithCode(2, 0, "77778888")), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x00 }),
            "G-38④: 供串 77778888 只截前 min(10, strlen(存)=4) = 4 字节比 ⇒ 原生「供比存长仍过」⇒ state 0");

        await client.GetStream().WriteAsync(ClientCodeRemap.ToWireFrame(
            BuildPasswordFrameWithCode(1, 42, "7777")), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x01 }),
            "G-38④: 等值个人码 ⇒ 过 ⇒ 重设 PW=42 并回 state 1（把后续支的财务初值复原）");

        await client.GetStream().WriteAsync(ClientCodeRemap.ToWireFrame(
            BuildPasswordFrame(0, 42)), stop.Token).ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))
            .AsSpan().SequenceEqual(new byte[] { 0xC1, 0x04, 0x71, 0x0C }),
            "G-38④: 解锁支原生不查个人码 ⇒ 个人码已设成 7777 也照旧 state 12（锁回 0，取放支前置不变）");

        // ★ 2026-10-29 P0-6：仓库取放（0x24 旗 2）—— 存入拒绝支 / 存入 / 取出（含手续费）/ 仓内移动。
        byte[] storedRecord = new byte[WarehouseProtocol.ItemRecordLength];
        storedRecord[0] = 1;
        storedRecord[1] = 0x48;
        storedRecord[2] = 7;
        storedRecord[3] = 0x91;
        storedRecord[4] = 0x92;
        storedRecord[5] = 0x93;
        storedRecord[6] = 0x94;
        storedRecord[7] = 1;
        storedRecord[9] = 0x04;
        for (int i = 15; i < storedRecord.Length; i++) storedRecord[i] = (byte)(0xA0 + i);
        Assert(host.PrepareWarehouseSocketTestItem(sessionId, 12, storedRecord),
            "fixture places one storable item in inventory slot 12");
        ItemSlot expectedStored = ItemSlot.CreateCleared();
        ItemRecordDecoder.DecodeInto(expectedStored, storedRecord);
        ItemDurability.ApplySlotDerivation(expectedStored, itemTable);

        // 扩展仓门：槽 0x78 需要 ExtWarehouse ≥ 1（夹具为 0）⇒ 24B 拒绝（[6..7] 仍是源槽）。
        await SendMoveAsync(client.GetStream(), 0, 12, ItemFamilyProtocol.MoveStorageWarehouse, 0x78, stop.Token)
            .ConfigureAwait(false);
        byte[] extendReject = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(extendReject.Length == ItemFamilyProtocol.MoveSelfReplyLength
            && extendReject.AsSpan(0, 5).SequenceEqual(new byte[] { 0xC3, 0x18, 0x4B, 0x00, 0xFF })
            && BinaryPrimitives.ReadUInt16LittleEndian(extendReject.AsSpan(6, 2)) == 12
            && extendReject.AsSpan(8, 15).SequenceEqual(expectedStored.EncodeAppearance15()),
            "0x24 store rejects slot >= 0x78 without an extended warehouse and echoes the source appearance");

        // ★ LuckyItem i_34：item index 1 在临时 LuckySystem.xml 中 ⇒ 存入门拒；清表后同一次存入成功。
        Assert(LuckyItemTable.IsLuckyItem(1), "fixture LuckySystem.xml marks item 1 as LuckyItem");
        await SendMoveAsync(client.GetStream(), 0, 12, ItemFamilyProtocol.MoveStorageWarehouse, 5, stop.Token)
            .ConfigureAwait(false);
        byte[] luckyReject = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(luckyReject.Length == ItemFamilyProtocol.MoveSelfReplyLength
            && luckyReject.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC3, 0x18, 0x4B, 0x00 })
            && luckyReject[4] == 0xFF
            && BinaryPrimitives.ReadUInt16LittleEndian(luckyReject.AsSpan(6, 2)) == 12
            && luckyReject.AsSpan(8, 15).SequenceEqual(expectedStored.EncodeAppearance15()),
            "0x24 store rejects a LuckyItem and echoes the source slot/appearance");
        Assert(host.GetWarehouseSocketTestInventorySlot(sessionId, 12) is { IsEmpty: false, ItemIndex: 1 },
            "a LuckyItem rejection leaves the inventory source intact");
        LuckyItemTable.Clear();

        await SendMoveAsync(client.GetStream(), 0, 12, ItemFamilyProtocol.MoveStorageWarehouse, 5, stop.Token)
            .ConfigureAwait(false);
        byte[] storeReply = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(storeReply.Length == ItemFamilyProtocol.MoveSelfReplyLength
            && storeReply.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC3, 0x18, 0x4B, 0x00 })
            && storeReply[4] == ItemFamilyProtocol.MoveStorageWarehouse
            && BinaryPrimitives.ReadUInt16LittleEndian(storeReply.AsSpan(6, 2)) == 5
            && storeReply.AsSpan(8, 15).SequenceEqual(expectedStored.EncodeAppearance15()),
            "0x24 store accepts the inventory item and replies with the warehouse slot record");
        Assert(host.GetWarehouseSocketTestInventorySlot(sessionId, 12) is { IsEmpty: true },
            "0x24 store clears the inventory source slot");

        await SendMoveAsync(client.GetStream(), ItemFamilyProtocol.MoveStorageWarehouse, 5,
            ItemFamilyProtocol.MoveStorageInventory, 12, stop.Token).ConfigureAwait(false);
        byte[] money22 = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        byte[] fee12 = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        byte[] takeReply = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        uint moneyAfterFee = 123456u - 5600u;   // Level 350² × 0.04 = 4900，PW≠0 追加 2×350 ⇒ 5600
        Assert(money22.Length == 22
            && money22.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC3, 0x16, 0x95, 0xFE })
            && money22[7] == (byte)(moneyAfterFee >> 24) && money22[8] == (byte)(moneyAfterFee >> 16)
            && money22[9] == (byte)(moneyAfterFee >> 8) && money22[10] == (byte)moneyAfterFee,
            "0x24 withdraw charges the native fee on character money and emits the 22-byte C3 16 95 FE frame");
        Assert(fee12.Length == 12
            && fee12.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC1, 0x0C, 0xB7, 0x01 })
            && BinaryPrimitives.ReadInt32LittleEndian(fee12.AsSpan(4, 4)) == 1_234_567
            && BinaryPrimitives.ReadUInt32LittleEndian(fee12.AsSpan(8, 4)) == moneyAfterFee,
            "0x24 withdraw emits native C1 0C B7 01 with warehouse money and the remaining character money");
        Assert(takeReply.Length == ItemFamilyProtocol.MoveSelfReplyLength
            && takeReply.AsSpan(0, 4).SequenceEqual(new byte[] { 0xC3, 0x18, 0x4B, 0x00 })
            && takeReply[4] == ItemFamilyProtocol.MoveStorageInventory
            && BinaryPrimitives.ReadUInt16LittleEndian(takeReply.AsSpan(6, 2)) == 12
            && takeReply.AsSpan(8, 15).SequenceEqual(expectedStored.EncodeAppearance15()),
            "0x24 withdraw replies with the inventory target slot and its record");
        ItemSlot? withdrawn = host.GetWarehouseSocketTestInventorySlot(sessionId, 12);
        Assert(withdrawn is { IsEmpty: false } && withdrawn.ItemIndex == 1 && withdrawn.Serial == 0x91929394,
            "0x24 withdraw restores the full inventory record (index + serial)");

        // 存回 → 仓内移动（旗 2↔2）→ 关闭；存档必须从 312B 模型逆编码。
        await SendMoveAsync(client.GetStream(), 0, 12, ItemFamilyProtocol.MoveStorageWarehouse, 5, stop.Token)
            .ConfigureAwait(false);
        Assert((await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false))[4] == 2,
            "0x24 second store succeeds after the withdraw");
        await SendMoveAsync(client.GetStream(), ItemFamilyProtocol.MoveStorageWarehouse, 5,
            ItemFamilyProtocol.MoveStorageWarehouse, 6, stop.Token).ConfigureAwait(false);
        byte[] rearrangeReply = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(rearrangeReply.Length == ItemFamilyProtocol.MoveSelfReplyLength
            && rearrangeReply[4] == ItemFamilyProtocol.MoveStorageWarehouse
            && BinaryPrimitives.ReadUInt16LittleEndian(rearrangeReply.AsSpan(6, 2)) == 6
            && rearrangeReply.AsSpan(8, 15).SequenceEqual(expectedStored.EncodeAppearance15()),
            "0x24 warehouse-to-warehouse move lands on the requested slot");

        // ---- ★ G-38①：CG 0x81 仓库金币存取（原生 sub_1404B9E60 的三支门序逐条过）----
        // 此刻账面：背包 117,856 / 仓库 1,234,567（取件支已扣过手续费 5,600）。
        // A. 存入 117,756 ⇒ 背包剩 100、仓库 1,352,323（原生存支**不查锁**，且只发一次 22B 同步）
        await SendMoneyMoveAsync(client.GetStream(), WarehouseProtocol.MoneyMoveDeposit, 117_756, stop.Token)
            .ConfigureAwait(false);
        byte[] depositSync = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        byte[] depositResult = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(depositSync.Length == 22 && depositSync[0] == 0xC3 && depositSync[1] == 0x16
                && depositSync[2] == 0x95 && depositSync[3] == 0xFE
                && BinaryPrimitives.ReadUInt32BigEndian(depositSync.AsSpan(7, 4)) == 100,
            $"G-38: 存入后 22B 金钱同步帧 = 100（实得 len={depositSync.Length} {Convert.ToHexString(depositSync)}）");
        Assert(depositResult.AsSpan().SequenceEqual(new byte[]
            { 0xC1, 0x0C, 0xB7, 0x01, 0x83, 0xA2, 0x14, 0x00, 0x64, 0x00, 0x00, 0x00 }),
            $"G-38: 存入回帧 = C1 0C B7 01 ⟨仓钱 1_352_323⟩⟨背包 100⟩（实得 {Convert.ToHexString(depositResult)}）");

        // B. 取出 1,000 ⇒ 先入 1,100，手续费 5,600 **背包不够 ⇒ 扣仓库钱**（原生第二段扣款支）
        await SendMoneyMoveAsync(client.GetStream(), WarehouseProtocol.MoneyMoveWithdraw, 1_000, stop.Token)
            .ConfigureAwait(false);
        byte[] withdrawSync = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        byte[] withdrawResult = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(withdrawSync.Length == 22 && BinaryPrimitives.ReadUInt32BigEndian(withdrawSync.AsSpan(7, 4)) == 1_100,
            "G-38: 取出入账后只发一次金钱同步（手续费走仓钱 ⇒ 没有第二次 22B 帧）");
        Assert(withdrawResult.AsSpan().SequenceEqual(new byte[]
            { 0xC1, 0x0C, 0xB7, 0x01, 0xBB, 0x88, 0x14, 0x00, 0x4C, 0x04, 0x00, 0x00 }),
            $"G-38: 取出现金回帧 = 仓钱 1_345_723 / 背包 1_100（实得 {Convert.ToHexString(withdrawResult)}）");

        // C. 取出超过仓钱 ⇒ 拒帧，且**载荷两个钱字段清零**（原生 v33 = 0），不发任何 22B 同步
        await SendMoneyMoveAsync(client.GetStream(), WarehouseProtocol.MoneyMoveWithdraw, 1_400_000, stop.Token)
            .ConfigureAwait(false);
        byte[] overDraw = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(overDraw.AsSpan().SequenceEqual(new byte[]
            { 0xC1, 0x0C, 0xB7, 0x00, 0, 0, 0, 0, 0, 0, 0, 0 }),
            $"G-38: 超仓钱取出 = 12B 拒帧且钱字段清零（实得 {Convert.ToHexString(overDraw)}）");

        // D. 存入超过背包钱 ⇒ 同样拒帧；E. 方向 ≥2 ⇒ 原生裸 return（**零回帧**）
        await SendMoneyMoveAsync(client.GetStream(), WarehouseProtocol.MoneyMoveDeposit, 100_000, stop.Token)
            .ConfigureAwait(false);
        byte[] overDeposit = await ReadClientFrameAsync(client.GetStream(), stop.Token).ConfigureAwait(false);
        Assert(overDeposit.Length == 12 && overDeposit.AsSpan(0, 4).SequenceEqual(
                new byte[] { 0xC1, 0x0C, 0xB7, 0x00 })
                && overDeposit.AsSpan(4, 8).SequenceEqual(new byte[8]),
            $"G-38: 超背包钱存入 = 12B 拒帧且钱字段清零（实得 {Convert.ToHexString(overDeposit)}）");
        await SendMoneyMoveAsync(client.GetStream(), 2, 1, stop.Token).ConfigureAwait(false);
        (List<byte[]> strays, bool noMoneyReply) = await NoMoneyReplyWithinAsync(
            client, client.GetStream(), TimeSpan.FromMilliseconds(400), stop.Token).ConfigureAwait(false);
        Assert(noMoneyReply,
            "G-38: 方向 2 原生直接 return ⇒ 客户端收不到本请求的回帧（窗口内排干的无关帧 "
            + string.Join("|", strays.Select(f => Convert.ToHexString(f.AsSpan(0, Math.Min(4, f.Length)))))
            + " 不算）");

        byte[] close = ClientCodeRemap.ToWireFrame([0xC1, 0x03, WarehouseProtocol.ClientClose]);
        await client.GetStream().WriteAsync(close, stop.Token).ConfigureAwait(false);
        byte[] save = await ds.ReadDevsFrameAsync(stop.Token).ConfigureAwait(false);
        Assert(save.Length == WarehouseProtocol.SaveRequestLength
            && save.AsSpan(0, 10).SequenceEqual(new byte[] { 0x38, 0xA0, 0x17, 0, 0, 0xF9, 0x30, 0, 0x05, 0 }),
            "warehouse close reaches DataServer 0x05/30 with the exact 6048-byte envelope");
        byte[] savedMoved = save.AsSpan(WarehouseProtocol.SaveItemsOffset + 6 * 25, 25).ToArray();
        Assert(ItemRecordDecoder.DecodeItemIndex(savedMoved) == 1
            && savedMoved[3] == 0x91 && savedMoved[6] == 0x94
            && savedMoved.AsSpan(11, 4).SequenceEqual(storedRecord.AsSpan(11, 4)),
            "save re-encodes the moved 312B record at warehouse slot 6 (index/serial/options survive)");
        Assert(ItemRecordDecoder.IsEmptyRecord(save.AsSpan(WarehouseProtocol.SaveItemsOffset + 5 * 25, 25))
            && ItemRecordDecoder.IsEmptyRecord(save.AsSpan(WarehouseProtocol.SaveItemsOffset + 7 * 25, 25)),
            "save encodes vacated warehouse slots as empty records");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(WarehouseProtocol.SaveMoneyOffset, 4)) == 1_345_723
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(WarehouseProtocol.SavePasswordOffset, 4)) == 42
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(WarehouseProtocol.SaveNumberOffset, 4)) == 0
            && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(WarehouseProtocol.SaveAccountIndexOffset, 8)) == 0x0102030405060708,
            "save retains money/password/main number and account-index key");
        // ★ 这条原来是「读下一帧 == C1 03 CA」⇒ 一台**时序性**的门：关仓请求后面还可能排在途的
        //   背包/仓库通知帧（实测过一轮 6 条 C2 00 21 13 + 一条 C1 0C B7 抢先），谁先谁后由 socket
        //   排程决定 ⇒ 同一份二进制三次跑能两次绿一次红。门不该看时序脸色：改成按标记取帧，
        //   跳过非本帧的合法通知，**取不到仍然失败**（令牌到期即抛），所以不会把真缺陷洗成绿。
        byte[] closeReply = await ReadClientFrameWithMarkerAsync(client.GetStream(),
            new byte[] { 0xC1, 0x03, 0xCA }, stop.Token).ConfigureAwait(false);
        Assert(closeReply.AsSpan().SequenceEqual(new byte[] { 0xC1, 0x03, 0xCA }), "close sends native C1 03 CA acknowledgment");

        // ★ 2026-11-01 生产接线钉：磨损腿本体在 --self-test 面已逐门钉住，这里只钉「有没有人调它」——
        //   装备自然衰减拍挂在 GroundTick 的 1 s 拍上 ⇒ 删掉 GameServerHost 里 TickItemWear() 那一行调用
        //   就 RED。有界等待（≤3 s）而不是死读 ⇒ 不给时序留活口。
        for (int wait = 0; wait < 12 && ItemWearFlow.TickCalls == 0; wait++)
        {
            await Task.Delay(250, stop.Token).ConfigureAwait(false);
        }

        Assert(ItemWearFlow.TickCalls > 0,
            $"1 s 地拍确实在驱动 TickItemWear（obj+112 TimeCount 每拍 +1；实得 TickCalls={ItemWearFlow.TickCalls}）");

        Console.WriteLine("[WarehouseIntegrationSelfTest] PASS — real client socket → production NPC/open route → DS read reply → " +
            "0x24 store/withdraw/rearrange with native fee + re-encoded save");

        stop.Cancel();
        try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        ds.Dispose(); js.Dispose(); ex.Dispose();
        await Task.WhenAll(dsLoop, jsLoop, exLoop).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
    }

    private static async Task SendMoveAsync(NetworkStream stream, byte sourceFlag, int sourceSlot,
        byte targetFlag, int targetSlot, CancellationToken cancellationToken)
    {
        byte[] frame = new byte[ItemFamilyProtocol.MoveFrameMinimumLength];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = ItemFamilyProtocol.CgItemMove;
        frame[3] = sourceFlag;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), (ushort)sourceSlot);
        frame[21] = targetFlag;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(22, 2), (ushort)targetSlot);
        await stream.WriteAsync(ClientCodeRemap.ToWireFrame(frame), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>★ G-38①：CG 0x81 金币存取请求帧 <c>C1 08 81 ⟨方向⟩ ⟨金额 i32 LE⟩</c>。</summary>
    private static async Task SendMoneyMoveAsync(NetworkStream stream, byte direction, uint amount,
        CancellationToken cancellationToken)
    {
        var frame = new byte[8];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = WarehouseProtocol.ClientMoneyMove;
        frame[3] = direction;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), amount);
        await stream.WriteAsync(ClientCodeRemap.ToWireFrame(frame), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 负向判定：**不取消 socket 读**（cancel 一条 <c>NetworkStream</c> 读会 abort 整条连接，
    /// 本仓已付过一次学费），改为在窗口内把**已到达**的帧排干后逐帧判型。
    /// <para>★ 为什么不能断言「窗口内一个字节都没有」：视口 tick 会往本人塞 <c>C2 … 13 01</c>
    /// 出现帧（怪物/NPC 进入视野），这套形态本仓已第三次踩到（走路探针、角色存档周期拍、这里是第三处）
    /// ⇒ 判据必须写成「没有**本请求的**回帧」，不是「什么都没收到」。</para>
    /// </summary>
    private static async Task<(List<byte[]> Frames, bool Clean)> NoMoneyReplyWithinAsync(TcpClient client,
        NetworkStream stream, TimeSpan window, CancellationToken cancellationToken)
    {
        var frames = new List<byte[]>();
        DateTime deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            if (client.Available > 0)
            {
                frames.Add(await ReadClientFrameAsync(stream, cancellationToken).ConfigureAwait(false));
            }
            else
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }
        }
        bool clean = !frames.Any(f => f.Length == 12 && f[2] == 0xB7);
        return (frames, clean);
    }

    private static byte[] BuildPasswordFrame(byte type, short password, ulong personalCode = 0)
    {
        var frame = new byte[16];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = WarehouseProtocol.ClientPassword;
        frame[3] = type;
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(4, 2), password);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(6, 8), personalCode);
        return frame;
    }

    /// <summary>★ G-38④：把个人码按原生 <c>p_n5057 + 6</c> 的 10 字节 ASCII 域铺进帧尾。</summary>
    private static byte[] BuildPasswordFrameWithCode(byte type, short password, string personalCode)
    {
        var frame = new byte[16];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = WarehouseProtocol.ClientPassword;
        frame[3] = type;
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(4, 2), password);
        System.Text.Encoding.ASCII.GetBytes(personalCode)
            .AsSpan(0, Math.Min(personalCode.Length, PersonalCode.CompareLimit))
            .CopyTo(frame.AsSpan(6));
        return frame;
    }

    private static byte[] BuildReadReply(byte[] request, byte[] items, int money, short password)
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
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(WarehouseProtocol.ReadMoneyOffset, 4), money);
        BinaryPrimitives.WriteInt16LittleEndian(reply.AsSpan(WarehouseProtocol.ReadPasswordOffset, 2), password);
        return reply;
    }

    private static async Task<int> WaitForSessionAsync(GameServerHost host, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 100; i++)
        {
            int id = host.GetWarehouseSocketTestSessionId();
            if (id >= 0) return id;
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }
        throw new InvalidOperationException("ClientListener did not register the socket session.");
    }

    private static async Task<TcpClient> ConnectClientAsync(int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
        return client;
    }

    /// <summary>
    /// 按标记取帧：读到 <paramref name="marker"/> 开头的那一条才返回，其余合法在途帧跳过。
    /// <para>⚠ 这只消除**时序**，不消除**缺失** —— 标记帧迟迟不来就会一直读到令牌到期并抛出，
    /// 所以「生产侧根本没回这一帧」仍然是失败，不会被洗成绿。</para>
    /// </summary>
    private static async Task<byte[]> ReadClientFrameWithMarkerAsync(NetworkStream stream,
        byte[] marker, CancellationToken cancellationToken)
    {
        for (int skipped = 0; skipped < 64; skipped++)
        {
            byte[] frame = await ReadClientFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame.Length >= marker.Length && frame.AsSpan(0, marker.Length).SequenceEqual(marker))
            {
                return frame;
            }
        }

        throw new InvalidOperationException(
            $"读了 64 帧仍没等到标记帧 {Convert.ToHexString(marker)} ⇒ 判失败（不是无限等，也不是放宽判据）");
    }

    private static async Task<byte[]> ReadClientFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] head = new byte[3];
        await ReadExactlyAsync(stream, head, cancellationToken).ConfigureAwait(false);
        int length = head[0] is 0xC2 or 0xC4
            ? (head[1] << 8) | head[2]
            : head[1];
        if (length < head.Length) throw new InvalidDataException($"Invalid client frame length {length}.");
        byte[] frame = new byte[length];
        head.CopyTo(frame, 0);
        await ReadExactlyAsync(stream, frame.AsMemory(3), cancellationToken).ConfigureAwait(false);
        return frame;
    }

    private static async Task ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (!buffer.IsEmpty)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException();
            buffer = buffer[read..];
        }
    }

    private static int ReservePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("[WarehouseIntegrationSelfTest] " + message);
    }

    private sealed class WarehousePeer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private volatile TcpClient? _client;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public WarehousePeer() => _listener.Start();

        public async Task AcceptAsync()
        {
            _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
        }

        public async Task AcceptAndHoldAsync()
        {
            _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
            try
            {
                byte[] buffer = new byte[256];
                while (await _client.GetStream().ReadAsync(buffer).ConfigureAwait(false) != 0) { }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }

        public async Task<byte[]> ReadDevsFrameAsync(CancellationToken cancellationToken)
        {
            TcpClient client = await WaitClientAsync(cancellationToken).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            byte[] prefix = new byte[6];
            await ReadExactlyAsync(stream, prefix, cancellationToken).ConfigureAwait(false);
            if (prefix[0] != GameProtocol.DevsMarker) throw new InvalidDataException("Expected DEVS frame.");
            int length = BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(1, 4));
            if (length < prefix.Length || length > 16_384) throw new InvalidDataException($"Invalid DEVS length {length}.");
            byte[] frame = new byte[length];
            prefix.CopyTo(frame, 0);
            await ReadExactlyAsync(stream, frame.AsMemory(prefix.Length), cancellationToken).ConfigureAwait(false);
            return frame;
        }

        public async Task WriteFrameAsync(byte[] frame, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitClientAsync(cancellationToken).ConfigureAwait(false);
            await client.GetStream().WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }

        private async Task<TcpClient> WaitClientAsync(CancellationToken cancellationToken)
        {
            for (int i = 0; i < 200; i++)
            {
                if (_client is { Connected: true }) return _client;
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }
            throw new TimeoutException("GameServer did not connect to fake upstream.");
        }

        public void Dispose()
        {
            try { _client?.Dispose(); } catch { }
            _listener.Stop();
        }
    }
}

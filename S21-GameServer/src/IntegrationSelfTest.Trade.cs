using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// 交易窗整链端到端（2026-10-27 轮）：
    /// 0x36 请求 → 0x37 接受 → 0x24 背包→交易窗 → 0x3A 金额 → 0x3C 双方确认成交 →
    /// 第二笔 0x36/0x37 → 0x24 → 0x3D 取消回滚。
    ///
    /// <para>断言点：五码帧逐字节（C3 0D 91 / C1 14 54 / C3 13 39 / C1 04 73 / C1 08 3B /
    /// C1 04 3E / C1 04 BD）、物品真的从 A 背包搬到 B 背包、金币按「各付各的 +1208」结算、
    /// 取消后物品回原槽、<c>+1164</c> 三段状态字与 <c>+792</c> 伙伴索引在成交/取消后清零。</para>
    /// </summary>
    internal static async Task RunTradeLifecycleTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        string itemXmlPath = Path.Combine(directory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Slot=\"0\" Width=\"1\" Height=\"1\" TwoHand=\"0\" " +
            "RequireLevel=\"0\" RequireStrength=\"0\" RequireDexterity=\"0\" RequireVitality=\"0\" " +
            "RequireEnergy=\"0\" RequireLeadership=\"0\" DW=\"1\" DK=\"1\" Transaction=\"1\" " +
            "Name=\"Trade Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        var exListener = new TcpListener(IPAddress.Loopback, 0); exListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        host.TradeConfirmGateMs = 0; // 生产 6000；台架不等 6 秒（金额变更冷却）
        Task hostTask = host.RunAsync(cancellation.Token);

        FakeClient? clientA = null;
        FakeClient? clientB = null;
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            clientA = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort slotA, ClientSession sessionA) = await LoginAndSelectAsync(
                host, clientA, "trade_a", "TraderA", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            clientB = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort slotB, ClientSession sessionB) = await LoginAndSelectAsync(
                host, clientB, "trade_b", "TraderB", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(slotA != slotB, "trade: two live sessions occupy distinct slots");

            // ---- 夹具：A 装备槽 0 放一件可交易物（序列号唯一、+230 绑定位清 0）；
            //      B 的同款默认物清掉（否则 AntiDup 会看到双方同序列号 1）。----
            Assert(sessionA.Inventory is not null && sessionB.Inventory is not null, "trade: inventories loaded");
            sessionA.Inventory![0].Serial = 0x11111111;
            sessionA.Inventory[0].SetByte(230, 0);
            sessionA.Inventory[0].Durability = 1f;
            sessionB.Inventory![0].ClearInPlace();
            InventoryLedger.RebuildEquipmentOccupiedFlags(sessionA.Inventory);
            InventoryLedger.RebuildEquipmentOccupiedFlags(sessionB.Inventory);

            sessionA.Money = 1_000;
            sessionB.Money = 0;
            if (sessionA.Attributes is { } ta) { ta.Money = 1_000; }
            if (sessionB.Attributes is { } tb) { tb.Money = 0; }

            // ---- ① 0x36 请求：B 收 C3 0D 91 ⟨A 名⟩ ----
            byte[] request = [0xC1, 0x05, TradePartyProtocol.CgTradeRequest, (byte)(slotB >> 8), (byte)slotB];
            GameObject tradeA = host.ResolveUserObject(sessionA)!;
            GameObject tradeB = host.ResolveUserObject(sessionB)!;
            int originalMap = sessionA.Attributes!.MapNumber;
            var originalMapRates = MonsterRewardMapRates.Current;
            try
            {
                var disabledMap = MonsterRewardMapRates.Parse([
                    $"{originalMap} 0 12 100 100 0 0 0 100 1 1 0 1 1 0 1"]);
                MonsterRewardMapRates.Install(disabledMap);
                await clientA.SendAsync(request, cancellation.Token).ConfigureAwait(false);
                byte[] deniedMap = await ReadNextC1FrameAsync(clientA.Stream, cancellation.Token).ConfigureAwait(false);
                Assert(deniedMap[2] == 0x0D && System.Text.Encoding.ASCII.GetString(deniedMap).Contains("You can not Trade on this map.")
                    && host.TradeSessionCount == 0, "trade: column11=0 sends native notice672 and creates no pair");
            }
            finally { MonsterRewardMapRates.Install(originalMapRates); }

            sessionA.Attributes.MapNumber = sessionB.Attributes!.MapNumber = 9;
            MonsterRewardMapRates.Install(MonsterRewardMapRates.Parse([
                "9 0 12 100 100 0 0 0 100 1 1 1 1 1 0 1"]));
            try
            {
                await clientA.SendAsync(request, cancellation.Token).ConfigureAwait(false);
                byte[] eventDenied = await ReadNextC1FrameAsync(clientA.Stream, cancellation.Token).ConfigureAwait(false);
                Assert(eventDenied[2] == 0x54 && eventDenied[3] == 0 && host.TradeSessionCount == 0,
                    "trade: static event-map ban overrides an enabled TradeEnable column");
            }
            finally
            {
                MonsterRewardMapRates.Install(originalMapRates);
                sessionA.Attributes.MapNumber = sessionB.Attributes.MapNumber = originalMap;
            }
            tradeA.TrySet("PShopOpen", true);
            await clientA.SendAsync(request, cancellation.Token).ConfigureAwait(false);
            byte[] shopDenied = await ReadNextC1FrameAsync(clientA.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(shopDenied[2] == 0x54 && shopDenied[3] == 0 && host.TradeSessionCount == 0,
                "trade: open personal shop blocks request");
            tradeA.TrySet("PShopOpen", false);
            host.Guilds.BindPlayer(slotA, 123);
            host.Guilds.BindPlayer(slotB, 456);
            await clientA.SendAsync(request, cancellation.Token).ConfigureAwait(false);
            byte[] prompt = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeItemNotifyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(prompt[0] == 0xC3 && prompt[1] == 0x0D && prompt[2] == TradePartyProtocol.ReplyTradeItemNotify
                   && GameProtocol.ReadFixedString(prompt.AsSpan(3, 10)) == "TraderA",
                $"trade: 0x36 → C3 0D 91 ⟨TraderA⟩ (实得 {Convert.ToHexString(prompt)})");
            Assert(GameServerHost.IsTradeInterfaceOpen(sessionA) && GameServerHost.IsTradeInterfaceOpen(sessionB)
                   && !GameServerHost.IsTradeInterfaceActive(sessionA),
                "trade: 0x36 sets both sides +1164 type=1 state=0");

            // The native accept handler re-reads MapManager and leaves the pair
            // pending if a map was disabled between the two handshake packets.
            MonsterRewardMapRates.Install(MonsterRewardMapRates.Parse([
                $"{originalMap} 0 12 100 100 0 0 0 100 1 1 0 1 1 0 1"]));
            try
            {
                await clientB.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeResponse, 1], cancellation.Token)
                    .ConfigureAwait(false);
                byte[] disabledAccept = await ReadNextC1FrameAsync(clientB.Stream, cancellation.Token).ConfigureAwait(false);
                Assert(disabledAccept[2] == 0x0D && host.TradeSessionCount == 1
                    && !GameServerHost.IsTradeInterfaceActive(sessionA)
                    && !GameServerHost.IsTradeInterfaceActive(sessionB),
                    "trade: accept rechecks column11, sends notice672 and keeps the pending pair");
            }
            finally { MonsterRewardMapRates.Install(originalMapRates); }

            // ---- ② 0x37 接受：双方各收 C1 14 54 01 ⟨对方名⟩ ⟨等级⟩ 0 ----
            await clientB.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeResponse, 1], cancellation.Token)
                .ConfigureAwait(false);
            byte[] openA = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeItemAddLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] openB = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeItemAddLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(openA[0] == 0xC1 && openA[1] == 0x14 && openA[2] == TradePartyProtocol.ReplyTradeItemAdd
                   && openA[3] == 1 && GameProtocol.ReadFixedString(openA.AsSpan(4, 10)) == "TraderB"
                   && openB[3] == 1 && GameProtocol.ReadFixedString(openB.AsSpan(4, 10)) == "TraderA",
                "trade: 0x37 accept → both get C1 14 54 01 with the other name");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(openA.AsSpan(16)) == 456
                && BinaryPrimitives.ReadUInt32LittleEndian(openB.AsSpan(16)) == 123,
                "trade: accept frames carry the other player's guild number in bytes16..19");
            Assert(GameServerHost.IsTradeInterfaceActive(sessionA) && GameServerHost.IsTradeInterfaceActive(sessionB)
                   && sessionA.TradePartnerIndex == slotB && sessionB.TradePartnerIndex == slotA,
                "trade: 0x37 accept sets +1164 state=1 and +792 partner on both");

            // ---- ③ 0x24 背包→交易窗：A 收 24B C3 18 4B [4]=1，B 收 C3 13 39 ⟨槽0⟩ ----
            byte[] moveToTrade = new byte[24];
            moveToTrade[0] = 0xC1;
            moveToTrade[1] = 0x18;
            moveToTrade[2] = 0x24;
            moveToTrade[3] = ItemFamilyProtocol.MoveStorageInventory;
            moveToTrade[4] = 0;                              // 源槽 0（装备槽）
            moveToTrade[21] = ItemFamilyProtocol.MoveStorageTrade;
            moveToTrade[22] = 0;                             // 交易窗槽 0
            await clientA.SendAsync(moveToTrade, cancellation.Token).ConfigureAwait(false);
            byte[] moveReply = await ReadExactAsync(clientA.Stream, ItemFamilyProtocol.MoveSelfReplyLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] slotAdd = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeSlotAddLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(moveReply[0] == 0xC3 && moveReply[1] == 0x18 && moveReply[2] == 0x4B
                   && moveReply[4] == ItemFamilyProtocol.MoveStorageTrade && moveReply[6] == 0 && moveReply[7] == 0,
                $"trade: 0x24 背包→交易窗 → 24B C3 18 4B [4]=1 [6..7]=0 (实得 {Convert.ToHexString(moveReply)})");
            Assert(slotAdd[0] == 0xC3 && slotAdd[1] == 0x13 && slotAdd[2] == TradePartyProtocol.ReplyTradeSlotAdd
                   && slotAdd[3] == 0 && slotAdd.AsSpan(4, 15).SequenceEqual(moveReply.AsSpan(8, 15)),
                "trade: partner gets C3 13 39 ⟨slot 0⟩ with the same 15B appearance");
            Assert(sessionA.Inventory![0].IsEmpty, "trade: inventory source slot cleared after 0x24");
            _ = await ReadExactAsync(clientA.Stream, CharacterRecalc.RecalcNotifyLength, cancellation.Token)
                .ConfigureAwait(false); // 装备槽源 ⇒ 52B C1 34 55 57 重算

            // ---- ④ 0x3A 金额 500：A 收 22B 金币预算 + C1 04 73 01 + C1 04 3E 00；
            //      B 收 C1 04 3E 02 + C1 08 3B 500。A 钱包暂不扣。----
            await clientA.SendAsync([0xC1, 0x08, TradePartyProtocol.CgTradeMoney, 0, 0xF4, 0x01, 0x00, 0x00],
                cancellation.Token).ConfigureAwait(false);
            byte[] projected = await ReadExactAsync(clientA.Stream, QuestProtocol.MoneyUpdateFrameLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] moneyAccepted = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] selfPending = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] partnerPending = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] partnerMoney = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeMoneyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(projected.AsSpan(0, 4).SequenceEqual(QuestProtocol.BuildMoneyUpdateFrame(500).AsSpan(0, 4))
                   && moneyAccepted.SequenceEqual(TradePartyProtocol.BuildTradeMoneyAccepted())
                   && selfPending.SequenceEqual(TradePartyProtocol.BuildTradeResult(0))
                   && partnerPending.SequenceEqual(TradePartyProtocol.BuildTradeResult(2))
                   && partnerMoney.SequenceEqual(TradePartyProtocol.BuildTradeMoney(500)),
                "trade: 0x3A frames (money budget / 73 01 / 3E 00 / 3E 02 / 3B 500)");
            Assert(sessionA.Money == 1_000, "trade: 0x3A does not deduct (native only previews)");

            // ---- ⑤ 双方确认：A 确认 → B 收 3E 01；B 确认 → A 收 3E 01 + 22B 金币 + BD 01，
            //      B 收 22B 金币 + BD 01。成交后物品到 B 背包、金币按「各付各的」结算。----
            await clientA.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeOkButton, 1], cancellation.Token)
                .ConfigureAwait(false);
            byte[] aConfirmed = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(aConfirmed.SequenceEqual(TradePartyProtocol.BuildTradeResult(1)),
                "trade: A confirm notifies B with C1 04 3E 01");

            await clientB.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeOkButton, 1], cancellation.Token)
                .ConfigureAwait(false);
            byte[] bConfirmed = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(clientA.Stream, QuestProtocol.MoneyUpdateFrameLength, cancellation.Token)
                .ConfigureAwait(false);
            byte[] doneA = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(clientB.Stream, QuestProtocol.MoneyUpdateFrameLength, cancellation.Token)
                .ConfigureAwait(false);
            byte[] doneB = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(bConfirmed.SequenceEqual(TradePartyProtocol.BuildTradeResult(1))
                   && doneA.SequenceEqual(TradePartyProtocol.BuildTradeCancel(1))
                   && doneB.SequenceEqual(TradePartyProtocol.BuildTradeCancel(1)),
                "trade: second confirm completes with C1 04 BD 01 on both sides");
            _ = await ReadExactAsync(clientA.Stream, CharacterRecalc.RecalcNotifyLength, cancellation.Token)
                .ConfigureAwait(false);
            _ = await ReadExactAsync(clientB.Stream, CharacterRecalc.RecalcNotifyLength, cancellation.Token)
                .ConfigureAwait(false);

            Assert(sessionA.Money == 500 && sessionB.Money == 500,
                $"trade: money split 1000 - 500 / + 500 (实得 A={sessionA.Money} B={sessionB.Money})");
            int landedInB = FindItemSlot(sessionB.Inventory!, 0x1900);
            Assert(sessionA.Inventory![0].IsEmpty && landedInB >= InventoryGrid.FirstSlot,
                $"trade: item 0x1900 moved to B's bag (实得 slot {landedInB})");
            Assert(sessionA.TradePartnerIndex == -1 && sessionB.TradePartnerIndex == -1
                   && sessionA.InterfaceWord == 0 && sessionB.InterfaceWord == 0
                   && host.TradeSessionCount == 0,
                "trade: completion clears +792/+1164 and the registry");

            // ---- ⑥ 第二笔：B 用刚收到的物品发起，A 接受，B 放进交易窗后取消 ⇒ 原槽回滚 ----
            byte[] secondRequest = [0xC1, 0x05, TradePartyProtocol.CgTradeRequest, (byte)(slotA >> 8), (byte)slotA];
            await clientB.SendAsync(secondRequest, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeItemNotifyLength, cancellation.Token)
                .ConfigureAwait(false);
            await clientA.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeResponse, 1], cancellation.Token)
                .ConfigureAwait(false);
            _ = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeItemAddLength, cancellation.Token)
                .ConfigureAwait(false);
            _ = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeItemAddLength, cancellation.Token)
                .ConfigureAwait(false);

            byte[] moveToTrade2 = new byte[24];
            moveToTrade2[0] = 0xC1;
            moveToTrade2[1] = 0x18;
            moveToTrade2[2] = 0x24;
            moveToTrade2[3] = ItemFamilyProtocol.MoveStorageInventory;
            moveToTrade2[4] = (byte)landedInB;
            moveToTrade2[21] = ItemFamilyProtocol.MoveStorageTrade;
            moveToTrade2[22] = 0;
            await clientB.SendAsync(moveToTrade2, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(clientB.Stream, ItemFamilyProtocol.MoveSelfReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            _ = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeSlotAddLength, cancellation.Token)
                .ConfigureAwait(false);

            await clientB.SendAsync([0xC1, 0x04, TradePartyProtocol.CgTradeCancelButton, 0], cancellation.Token)
                .ConfigureAwait(false);
            byte[] cancelB = await ReadExactAsync(clientB.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] cancelA = await ReadExactAsync(clientA.Stream, TradePartyProtocol.TradeShortResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(cancelB.SequenceEqual(TradePartyProtocol.BuildTradeCancel(0))
                   && cancelA.SequenceEqual(TradePartyProtocol.BuildTradeCancel(0)),
                "trade: 0x3D cancel sends C1 04 BD 00 to both");
            Assert(FindItemSlot(sessionB.Inventory!, 0x1900) == landedInB && sessionA.Inventory![0].IsEmpty,
                "trade: cancel returns the item to its original bag slot");
            Assert(sessionB.Money == 500 && sessionA.Money == 500 && host.TradeSessionCount == 0,
                "trade: cancel leaves money and registry unchanged");

            Console.WriteLine(
                "INTEGRATION trade PASSED: 0x36/37/3A/3C/3D + 0x24 trade-window moves, money split, " +
                "cancel rollback and interface-word reset over two live TCP clients");
        }
        finally
        {
            if (clientA is not null) { await clientA.DisposeAsync().ConfigureAwait(false); }
            if (clientB is not null) { await clientB.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static int FindItemSlot(ItemSlot[] inventory, ushort itemIndex)
    {
        for (int slot = 0; slot < inventory.Length; slot++)
        {
            if (inventory[slot].ItemIndex == itemIndex)
            {
                return slot;
            }
        }

        return -1;
    }
}

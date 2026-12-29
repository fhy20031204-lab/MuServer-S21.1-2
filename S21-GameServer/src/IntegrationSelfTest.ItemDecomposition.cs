using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ G-47 分解入口端到端（2026-11-02）：
    /// 成功链（0x35 → 5B → 12B → 80B 07 → DS 回帧 → 22B 背包直投）、
    /// 取号在途时原子拒绝（不扣 Zen、不清槽）、
    /// 背包内同 Serial 的查重拒绝（交易箱/摊位段由 DuplicateItemGuard 与接线代码覆盖；
    /// 交易窗开启时 InterfaceWord 门先拒，0x35 到不了查重）。
    /// </summary>
    internal static async Task RunItemDecompositionTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        string itemXmlPath = Path.Combine(directory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"0\">" +
            "<Item Index=\"256\" ItemGroup=\"28\" KindA=\"1\" KindB=\"0\" Width=\"1\" Height=\"1\" " +
            "Durability=\"50\" Transaction=\"1\" Name=\"Decomp Artifact\"/>" +
            "</Section>" +
            "<Section Index=\"14\">" +
            "<Item Index=\"23\" ItemGroup=\"0\" KindA=\"1\" KindB=\"0\" Width=\"1\" Height=\"1\" " +
            "Durability=\"50\" Name=\"Quest Stone\"/>" +
            "<Item Index=\"290\" ItemGroup=\"29\" KindA=\"1\" KindB=\"0\" Width=\"1\" Height=\"1\" " +
            "Durability=\"50\" Name=\"Decomp Result\"/>" +
            "</Section>" +
            "</ItemList>");
        string decompositionPath = Path.Combine(directory, "ItemDecomposition.xml");
        File.WriteAllText(decompositionPath,
            "<ItemDecomposition>" +
            "<Info ItemKind=\"5\" AcquisitionCount=\"1\" ItemBagMode=\"0\" rIndexNormal=\"7458\" " +
            "RateNormal=\"10000\" rIndexRare=\"-1\" RateRare=\"0\" rIndexEpic=\"-1\" RateEpic=\"0\" " +
            "NeedMoneyManual=\"300\" NeedMoneyAuto=\"1000\"/>" +
            "</ItemDecomposition>");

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
            ItemDecompositionDataPath = decompositionPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        ItemDecompositionTable deployedTable = ItemDecompositionTable.Current;

        FakeClient? client = null;
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            // 台架用自造表覆盖部署表（Path.dat 键会压过 ItemDecompositionDataPath 兜底）。
            ItemDecompositionTable.Install(ItemDecompositionTable.Parse(File.ReadAllText(decompositionPath)));
            client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(
                host, client, "decomp_a", "DecompHero", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(session.Inventory is not null, "decomposition: inventory loaded");

            // ---- ① 成功链：槽 12 放套装件 → 扣 300 Zen / 清槽 / 取号 235 / 回帧落包 ----
            SeedDecomposable(session, 12, 0x12345678);
            session.Money = 1_000;
            session.Attributes!.Money = 1_000;

            await client.SendAsync([0xC1, 0x06, ItemDecompositionProtocol.Head, 12, 1, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] use = await ReadExactAsync(client.Stream, ItemFamilyProtocol.UseSuccessLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(use[0] == 0xC1 && use[1] == 0x05 && use[2] == 0x28 && use[3] == 12 && use[4] == 1,
                $"decomposition: success emits 5B C1 05 28 12 01 (实得 {Convert.ToHexString(use)})");
            byte[] reply = await ReadExactAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(reply[0] == 0xC1 && reply[2] == ItemDecompositionProtocol.Head && reply[3] == 1
                   && BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(4, 4)) == 7458
                   && BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(8, 4)) == 1,
                $"decomposition: 12B success carries result 7458 / count 1 (实得 {Convert.ToHexString(reply)})");
            Assert(session.Inventory![12].IsEmpty, "decomposition: source slot cleared");
            Assert(session.Money == 700, $"decomposition: 300 Zen deducted (现得 {session.Money})");

            byte[] request = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(request.Length == 80 && request[8] == 0x07
                   && request[34] == ItemSerialProtocol.InventoryDestination,
                "decomposition: DS receives 80B 07 with destination 235");
            await fakeDs.SendRawReplyAsync(SelfTestItemSerial.BuildDsReply(request, 0x0A0B0C0D), cancellation.Token)
                .ConfigureAwait(false);
            byte[] get = await ReadExactAsync(client.Stream, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(get[0] == 0xC3 && get[2] == 0x95 && get[3] < InventoryLedger.SlotCount,
                $"decomposition: 22B get reply carries allocated slot (实得 {Convert.ToHexString(get)})");
            int directSlot = get[3];
            Assert(session.Inventory![directSlot].ItemIndex == 7458
                   && session.Inventory[directSlot].Serial == 0x0A0B0C0D,
                "decomposition: DS reply lands result item in inventory");

            // 取三个空槽做后续夹具，避开刚落入的结果件。
            int busySlot = -1, duplicateSlot = -1, duplicatePeer = -1;
            for (int i = 12; i <= 238 && duplicatePeer < 0; i++)
            {
                if (!session.Inventory![i].IsEmpty) { continue; }
                if (busySlot < 0) { busySlot = i; }
                else if (duplicateSlot < 0) { duplicateSlot = i; }
                else { duplicatePeer = i; }
            }
            Assert(busySlot >= 0 && duplicateSlot >= 0 && duplicatePeer >= 0,
                "decomposition: free fixture slots available");

            // ---- ② 取号在途：0x35 必须在扣 Zen / 清槽之前原子拒绝 ----
            SeedDecomposable(session, busySlot, 0x22223333);
            session.Money = 1_000;
            session.Attributes.Money = 1_000;
            GameObject entity = host.ResolveUserObject(session)!;
            var quest = new QuestObjectiveHooks.QuestItemDropRequest(7191, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            entity.TrySet("QuestItemDropIndex", 7191);
            Assert(host.RequestQuestItemDrop(session, entity, quest, unchecked((uint)Environment.TickCount64)),
                "decomposition: fixture starts an in-flight quest create");
            byte[] questRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);

            await client.SendAsync([0xC1, 0x06, ItemDecompositionProtocol.Head, (byte)busySlot, 1, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] busy = await ReadExactAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(busy[3] == 0, "decomposition: in-flight create rejects 0x35 with 12B fail");
            Assert(session.Money == 1_000 && session.Inventory![busySlot].ItemIndex == 256
                   && session.Inventory[busySlot].Serial == 0x22223333,
                "decomposition: rejected request keeps Zen and source item");
            await fakeDs.SendRawReplyAsync(SelfTestItemSerial.BuildDsReply(questRequest, 0x0A0B0C0E),
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(50, cancellation.Token).ConfigureAwait(false);

            // ---- ③ 查重：背包里同 Serial 出现两处 ⇒ 拒绝且不扣 Zen / 不清槽 ----
            SeedDecomposable(session, duplicateSlot, 0x77778888);
            SeedDecomposable(session, duplicatePeer, 0x77778888);
            session.Money = 1_000;
            session.Attributes.Money = 1_000;
            await client.SendAsync([0xC1, 0x06, ItemDecompositionProtocol.Head, (byte)duplicateSlot, 1, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] duplicate = await ReadExactAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(duplicate[3] == 0, "decomposition: duplicate serial in inventory rejects 0x35");
            Assert(session.Money == 1_000 && session.Inventory![duplicateSlot].ItemIndex == 256
                   && session.Inventory[duplicateSlot].Serial == 0x77778888,
                "decomposition: duplicate rejection keeps Zen and source item");
            session.Inventory[duplicatePeer].ClearInPlace();
            InventoryLedger.RebuildEquipmentOccupiedFlags(session.Inventory);
        }
        finally
        {
            ItemDecompositionTable.Install(deployedTable);
            if (client is not null) { await client.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static void SeedDecomposable(ClientSession session, int slot, uint serial)
    {
        ItemSlot record = session.Inventory![slot];
        record.ClearInPlace();
        record.ItemIndex = 256;
        record.Serial = serial;
        record.SetByte(230, 0);   // 非限时件 ⇒ ItemGroup 28 走 Artifact 分类 5
        InventoryLedger.RebuildEquipmentOccupiedFlags(session.Inventory);
    }
}

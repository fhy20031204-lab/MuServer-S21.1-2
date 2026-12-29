using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunPeriodicItemTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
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
            ServerPort = port, DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(65));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] login = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort index = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4));
            await fakeJoin.SendReplyAsync(index, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync([0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0],
                cancellation.Token).ConfigureAwait(false);
            byte[] select = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(select, cancellation.Token, inventoryItemIndex: 0,
                inventorySlotIndex: 12, guardFlag: true, configureReply: reply =>
                {
                    int a = InventoryLedger.ReplyItemsOffset + 12 * InventoryLedger.ReplyItemStride;
                    int b = a + InventoryLedger.ReplyItemStride;
                    Array.Copy(reply, a, reply, b, InventoryLedger.ReplyItemStride);
                    reply[b + 6] = 2;
                }).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            ClientSession session = GetLiveClientSession(host, index);
            byte[] query = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x18, expectedSub: 5).ConfigureAwait(false);
            Assert(query.Length == 56 && query[0] == 0x38 && query[6] == 5 && query[8] == 0x18 && query[32] == 2 && query[40] == 12 && query[48] == 13
                && BinaryPrimitives.ReadUInt32LittleEndian(query.AsSpan(44)) == 1
                && BinaryPrimitives.ReadUInt32LittleEndian(query.AsSpan(52)) == 2,
                "periodic: real character-entry query carries two slots and serials");
            ItemSlot[] inventory = session.Inventory!;
            Assert(inventory[12].Flag230 == 1 && inventory[12].Raw[231] == 0
                && BinaryPrimitives.ReadUInt32LittleEndian(inventory[12].Raw.Slice(232)) == 0,
                "periodic: DB25 load requires independent expiry recovery");
            byte[] Reply(byte[] request, params (int Slot, uint Serial, uint Expiry)[] rows)
            {
                byte[] frame = GameProtocol.BuildDevsFrame(0x18, 5, new byte[30 + 12 * rows.Length]);
                request.AsSpan(10, 22).CopyTo(frame.AsSpan(10)); frame[32] = (byte)rows.Length;
                for (int i = 0; i < rows.Length; i++)
                {
                    frame[40 + i * 12] = (byte)rows[i].Slot;
                    BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(44 + i * 12), rows[i].Serial);
                    BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(48 + i * 12), rows[i].Expiry);
                }
                return frame;
            }
            const uint expiry = 2_000_000_000;
            byte[] first = Reply(query, (12, 1, expiry));
            byte[] badToken = first.ToArray(); badToken[24]++;
            byte[] badAccount = first.ToArray(); badAccount[12]++;
            byte[] badLength = first.ToArray(); badLength[32] = 2;
            await fakeDs.SendRawReplyAsync(badToken, cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(badAccount, cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(badLength, cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(Reply(query, (12, 1, expiry), (13, 99, expiry)), cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(Reply(query, (12, 1, expiry), (12, 1, expiry)), cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(Reply(query, (239, 1, expiry)), cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(inventory[12].Raw[231] == 0 && inventory[13].Raw[231] == 0,
                "periodic: malformed/foreign/duplicate batches never partially mutate inventory");
            inventory[12].Serial = 99;
            await fakeDs.SendRawReplyAsync(first, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(60, cancellation.Token).ConfigureAwait(false);
            Assert(inventory[12].Raw[231] == 0, "periodic: same slot with changed live serial cannot receive old expiry");
            inventory[12].Serial = 1;
            await fakeDs.SendRawReplyAsync(first, cancellation.Token).ConfigureAwait(false);
            byte[] notice = await ReadFrameAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(notice.SequenceEqual(new byte[] { 0xC1, 0x0C, 0xD2, 0x12, 0, 0, 12, 0, 0, 0x94, 0x35, 0x77 })
                && inventory[12].Raw[231] == 1
                && BinaryPrimitives.ReadUInt32LittleEndian(inventory[12].Raw.Slice(232)) == expiry
                && inventory[13].Raw[231] == 0,
                "periodic: partial DS reply restores exactly one slot and emits native D2/12");
            await fakeDs.SendRawReplyAsync(Reply(query), cancellation.Token).ConfigureAwait(false);
            byte[] retry = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x18, expectedSub: 5).ConfigureAwait(false);
            Assert(retry.Length == 48 && retry[32] == 1 && retry[40] == 13
                && BinaryPrimitives.ReadUInt64LittleEndian(retry.AsSpan(24)) != BinaryPrimitives.ReadUInt64LittleEndian(query.AsSpan(24)),
                "periodic: zero/partial response retains and retries unresolved rows with a fresh token");
            await fakeDs.SendRawReplyAsync(Reply(query, (13, 2, 123)), cancellation.Token).ConfigureAwait(false);
            await Task.Delay(60, cancellation.Token).ConfigureAwait(false);
            Assert(inventory[13].Raw[231] == 0, "periodic: expired read token cannot overwrite retry state");
            await fakeDs.SendRawReplyAsync(Reply(retry, (13, 2, 0)), cancellation.Token).ConfigureAwait(false);
            notice = await ReadFrameAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(notice.SequenceEqual(new byte[] { 0xC1, 0x0C, 0xD2, 0x12, 0, 0, 13, 0, 0, 0, 0, 0 })
                && inventory[13].Raw[231] == 1,
                "periodic: DS missing-row zero time is still a completed native read");
            await fakeDs.SendRawReplyAsync(Reply(retry, (13, 2, 555)), cancellation.Token).ConfigureAwait(false);
            await Task.Delay(60, cancellation.Token).ConfigureAwait(false);
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(inventory[13].Raw.Slice(232)) == 0,
                "periodic: replay cannot alter completed expiry");
            Assert(await fakeDs.TryReadDevsRequestWithinAsync(0x18, 5, TimeSpan.FromSeconds(16), cancellation.Token).ConfigureAwait(false) is null,
                "periodic: fully restored batch stops retrying");
            Assert(host.SaveCharacter(session, "periodic-expiry-save"), "periodic: live character save submits to DS");
            byte[] saved = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x18, expectedSub: 0x34).ConfigureAwait(false);
            Assert(saved.Length == 40 && saved[0] == 0x38 && saved[6] == 0x34 && saved[8] == 0x18
                && saved[23] == 2 && BinaryPrimitives.ReadUInt16LittleEndian(saved.AsSpan(10)) == index
                && GameProtocol.ReadFixedString(saved.AsSpan(12, 11)) == "test"
                && saved.AsSpan(24).SequenceEqual(new byte[] { 1, 0, 0, 0, 0, 0x94, 0x35, 0x77, 2, 0, 0, 0, 0, 0, 0, 0 }),
                "periodic: live save emits native 18/34 batch with absolute expiry and zero-time row");
            Console.WriteLine("INTEGRATION periodic-item PASSED: entry -> DS 18/05 TCP -> serial-bound expiry + D2/12, partial retry, stale/replay rejection");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
        await RunPeriodicItemSaveOutboxTestAsync().ConfigureAwait(false);
    }

    private static async Task RunPeriodicItemSaveOutboxTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.PeriodicSave", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        var config = new GameServerConfig
        {
            ServerPort = ReservePort(), ConnectServerPort = 0,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true, ReconnectDelayMs = 100, UseTransportCipher = false,
            CharacterSaveIntervalMs = 0, CharacterSaveRetryIntervalMs = 100,
            PendingSaveDirectory = Path.Combine(directory, "outbox"), PendingSaveMemoryLimit = 1,
        };
        await using var host = new GameServerHost(config, options, log);
        using var tcp = new TcpClient();
        byte[] select = new byte[CharacterSaveSnapshot.SelectReplySize];
        for (int i = 0; i < InventoryLedger.SlotCount; i++)
        {
            int row = InventoryLedger.ReplyItemsOffset + i * InventoryLedger.ReplyItemStride;
            select[row] = 0xFF; select[row + 7] = 0x80; select[row + 9] = 0xF0;
        }
        var session = new ClientSession(7, tcp)
        {
            AccountId = "offline", CharacterName = "PeriodHero", State = SessionState.InGame,
            Type = SessionType.Player, Attributes = new CharacterAttributes(),
            Inventory = InventoryLedger.FromDataServerSelectReply(select),
            SaveSnapshot = CharacterSaveSnapshot.Capture(select),
        };
        session.SaveSnapshot.CaptureInventoryBaseline(session.Inventory);
        Assert(GameServerHost.BuildPeriodicItemSave(session) is null, "periodic: no ready items means no 18/34 packet");
        for (int i = 12; i <= 13; i++)
        {
            ItemSlot item = session.Inventory[i]; item.ItemIndex = 0; item.Serial = (uint)(i - 11);
            item.Flag230 = 1; item.SetByte(231, 1); item.SetDword(232, (uint)(i - 11) * 100);
        }
        Assert(!host.SaveCharacter(session, "periodic-offline"), "periodic: offline socket cannot claim character submission");
        Assert(host.PendingPeriodicItemSaveCount == 1, "periodic: two failed items respect one-entry memory cache");
        string folder = Directory.GetDirectories(options.PendingSaveDirectory, "periodic-items", SearchOption.AllDirectories).Single();
        Assert(Directory.GetFiles(folder, "*.json").Length == 2, "periodic: all serials survive on disk even when memory cache is full");
        session.Inventory[12].SetDword(232, 222);
        session.Inventory[13].ClearInPlace();
        Assert(!host.SaveCharacter(session, "periodic-offline-newer"), "periodic: newer offline state remains unsubmitted");
        var retained = new Dictionary<uint, uint>();
        foreach (string path in Directory.GetFiles(folder, "*.json"))
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            byte[] frame = json.RootElement.GetProperty("Frame").GetBytesFromBase64();
            Assert(frame.Length == 32 && frame[6] == 0x34 && frame[8] == 0x18 && frame[23] == 1,
                "periodic: durable single-row frame retains native wire format");
            retained[BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(24))] = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(28));
        }
        Assert(retained.Count == 2 && retained[1] == 222 && retained[2] == 200,
            "periodic: newer serial value replaces older expiry without discarding an item absent from the latest inventory");
        Assert(!host.FlushBeforeCharacterSelect("offline", "PeriodHero"), "periodic: select cannot read before failed expiry updates submit");
        // Copy the pending evidence to a separate process fixture without disturbing the live owner's retry.
        string foreignRoot = Path.Combine(directory, "foreign");
        string foreignFolder = Path.Combine(foreignRoot, config.ServerCode.ToString(), "periodic-items");
        Directory.CreateDirectory(foreignFolder);
        foreach (string path in Directory.GetFiles(folder, "*.json")) File.Copy(path, Path.Combine(foreignFolder, Path.GetFileName(path)));
        await using (var foreign = new GameServerHost(config, new GameOptions
        {
            RegisterWithUpstreams = false, UseTransportCipher = false, PendingSaveDirectory = foreignRoot,
        }, log))
        {
            Assert(!foreign.FlushBeforeCharacterSelect("offline", "PeriodHero"),
                "periodic: previous process owner is quarantined and blocks selection immediately");
            Assert(!foreign.FlushBeforeCharacterSelect("offline", "PeriodHero"),
                "periodic: existing quarantine continues to block stale replay");
        }
        Assert(Directory.GetFiles(foreignFolder, "*.expired").Length == 2,
            "periodic: previous-owner expiry records are preserved for reconciliation");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            var submitted = new Dictionary<uint, uint>();
            for (int i = 0; i < 2; i++)
            {
                byte[] frame = await fakeDs.ReadDevsRequestAsync(cancellation.Token, expectedHead: 0x18, expectedSub: 0x34).ConfigureAwait(false);
                Assert(frame.Length == 32 && frame[23] == 1, "periodic: reconnect flushes a valid retained row over TCP");
                submitted.Add(BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(24)), BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(28)));
            }
            Assert(submitted.Count == 2 && submitted[1] == 222 && submitted[2] == 200,
                "periodic: reconnect never replays the superseded expiry and drains disk-only serials");
            for (int i = 0; i < 200 && Directory.GetFiles(folder, "*.json").Length != 0; i++)
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            Assert(host.PendingPeriodicItemSaveCount == 0 && Directory.GetFiles(folder, "*.json").Length == 0
                && host.FlushBeforeCharacterSelect("offline", "PeriodHero"),
                "periodic: completed submission drains cache/disk and releases the select gate");
            for (int i = 0; i < InventoryLedger.SlotCount; i++)
            {
                ItemSlot item = session.Inventory[i]; item.ItemIndex = 0; item.Serial = (uint)i;
                item.Flag230 = 1; item.SetByte(231, 1);
            }
            byte[] maximum = GameServerHost.BuildPeriodicItemSave(session)!;
            Assert(maximum.Length == 1936 && maximum[23] == 239
                && BinaryPrimitives.ReadUInt32LittleEndian(maximum.AsSpan(1928)) == 238,
                "periodic: full 239-slot save includes final slot without count overflow");
            session.Inventory[0].SetByte(231, 0);
            session.Inventory[1].Flag230 = 0;
            session.Inventory[2].ItemIndex = 0x2C00;
            Assert(GameServerHost.BuildPeriodicItemSave(session)![23] == 236,
                "periodic: unresolved, ordinary, and invalid slots never produce expiry writes");
            Console.WriteLine("INTEGRATION periodic-item-save PASSED: native 18/34, per-serial durable retention, bounded cache, reconnect, select ordering, foreign-owner quarantine");
        }
        finally { cancellation.Cancel(); await hostTask.ConfigureAwait(false); }
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-50 采矿族端到端（真 socket，00 与 01 两支都走）。钉五件事：
/// <list type="number">
/// <item><b>0x4C 真的进了分派</b>：帧发到客户端 socket 上必须回得出东西；落到
///   <c>TryHandleRecognizedSubcode</c> / <c>SwallowedPacketProtocol</c> 兜底就是零帧。</item>
/// <item><b>工具门读的是装备槽 0</b>：槽 0 摆编号 41 且耐久足够 ⇒ 过；摆别的 ⇒ 结果码 <b>18</b>
///   （一手：<c>sub_1403BD4D0</c> 里工具/可收物两支的 <c>n3 = 18</c>，先前本仓误记为 3）。</item>
/// <item><b>00 支不给物</b>：扣耐久 → 8B 进度帧 → 20B 回帧（itemCount 只是表行回显），
///   这一支期间 DS 侧必须**没有** 07/00 请求。</item>
/// <item><b>双侧互指</b>：我 Stage=1 / Index=对端，对端 Stage=1 / Index=我；01 支核对后归零回空闲哨兵。</item>
/// <item><b>交付在 01 支</b>：DS 收到 80B 07/00 且逐参对一手 —— 目的地 U16 [34..35]=235、
///   数量在 a7 耐久字节 [39]、a19 [60..63]=0、owner [44..45]=发起者、末参 [74] DropType=8。</item>
/// </list>
/// 0x4C/03（失败收尾）的字节形状已由 <c>SelfTestGapRepair20261105</c> 钉住，其清场语义与 01 支共用
/// <c>ClearMiningState</c>，本用例不再重复。
/// </summary>
internal static partial class IntegrationSelfTest
{
    internal static async Task RunMiningTestAsync(bool largeBatch = false)
    {
        // Do not resolve against the checkout or the native installation: those paths hid the
        // missing build item. This also checks a published executable from an unrelated cwd.
        string deployedPath = Path.Combine(AppContext.BaseDirectory, "Data", "Mining.txt");
        MiningTable packaged = MiningTable.Load(deployedPath, null);
        if (packaged.Count != 15
            || !packaged.TryGet(605, 1, out var first) || first.ItemRate != 4750 || first.ItemCount != 1
            || !packaged.TryGet(607, 5, out var last) || last.BonusItemCount != 1000)
        {
            throw new InvalidOperationException($"mining: packaged routing table missing or invalid: {deployedPath} ({packaged.Count} rows)");
        }

        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "mining-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        string itemXmlPath = Path.Combine(directory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList><Section Index=\"0\">"
            + "<Item Index=\"41\" ItemGroup=\"28\" KindA=\"1\" KindB=\"0\" Width=\"1\" Height=\"1\" "
            + "Durability=\"60\" Name=\"Mining Tool\"/>"
            // 7181 照部署件那一格抄（Data/Item/Item.xml 第 3463 行：Section 14 × 512 + 13 = 7181，
            // ItemOverlap="50"）。Overlap 决定原生给物腿的拆分口径：>0 ⇒ 整包 count/overlap + 零头，
            // 且**数量就写在这个 a7 耐久字节里**；缺了它 ⇒ 走「一件一发」支，会被本仓的在途 07 节流吞掉。
            + "<Item Index=\"7181\" ItemGroup=\"9\" KindA=\"56\" KindB=\"0\" Width=\"1\" Height=\"1\" "
            + "Durability=\"1\" ItemOverlap=\"50\" Value=\"150\" Name=\"Jewel of Bless\"/>"
            + "</Section></ItemList>");

        // Mining.txt 的**原文形状**（已对一手部署件核对：`build/ds-native-ab/*/native/Data/Mining.txt`，
        // 12 份快照 md5 全同，1,575B / 136 token = 15 行 × 9 + 收尾 `end`，且 `end` 后**没有**换行）：
        // 一行 `//` 列名注释 + 每行 9 个 token，**没有 MemScript 的节号行**（`MiningTable.Parse` 按 9 token
        // 一行的扁平流消费，行边界不参与解析）⇒ 夹具若套 `0 … end` 外壳，首列会整体错位一格（本用例第一版就栽在这）。
        // 造的是 Index=605 / Stage=1 ⇒ 请求里 Stage=0 才命中（原生查 stage+1）；
        // ItemRate=10000 ⇒ 必中（**注意**：原版这一档是 4750，夹具放大只为让断言不随随机数翻红）；
        // 加产三列写 `*` ⇒ 原生落成 -1 ⇒ 不设加产门。收尾 `end` 与部署件同形（大小写敏感，见 gap-repair 那两条针）。
        string miningPath = Path.Combine(directory, "Mining.txt");
        File.WriteAllText(miningPath,
            "//Index   Stage   Value   ItemRate   ItemIndex   ItemCount   BonusItemRate   BonusItemIndex   BonusItemCount\n"
            + (largeBatch ? "605 1 10 10000 7181 125 10000 7181 100\n"
                : "605 1 10 10000 7181 3 * * *\n")
            + "end");

        MiningTable deployedMining = MiningTable.Current;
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
            MiningDataPath = miningPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);

        FakeClient? minerClient = null;
        FakeClient? peerClient = null;
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            MiningTable.Install(MiningTable.Load(miningPath, log));
            Assert(MiningTable.Current.Count > 0, "mining: 路由表已装（否则 00 只会被结果码 3 挡）");

            minerClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort minerIndex, ClientSession miner) = await LoginAndSelectAsync(
                host, minerClient, "mine_a", "MinerA", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            peerClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort peerIndex, ClientSession peer) = await LoginAndSelectAsync(
                host, peerClient, "mine_b", "MinerB", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(minerIndex != peerIndex, "mining: 两个客户端各占一个会话号");

            byte[] dig = BuildMiningRequest(minerIndex, peerIndex, 605, (byte)peer.MapNumber, stage: 0);

            // ── ① 槽 0 不是工具 ⇒ 结果码 **18**（原生 `n3 = 18`，不是 3），且不发进度帧也不给物 ──
            miner.Inventory![0].ItemIndex = 1234;
            miner.Inventory![0].Durability = 60f;
            await minerClient.SendAsync(dig, cancellation.Token).ConfigureAwait(false);
            byte[] wrongTool = await ReadExactAsync(minerClient.Stream, MiningProtocol.StartReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(wrongTool[1] == 20 && wrongTool[2] == 0x24 && wrongTool[3] == 0x01
                   && BinaryPrimitives.ReadInt32LittleEndian(wrongTool.AsSpan(16, 4)) == 18,
                $"装备槽 0 非编号 41 ⇒ 20B 回帧结果码应为 18（实得 {Convert.ToHexString(wrongTool)}）");

            // ── ② 工具就位 ⇒ 先 8B 进度帧（耐久 60-10=50），再 20B 回帧：itemCount 只是**回显** ──
            miner.Inventory![0].ItemIndex = MiningProtocol.ToolItemIndex;
            miner.Inventory![0].Durability = 60f;
            await minerClient.SendAsync(dig, cancellation.Token).ConfigureAwait(false);
            byte[] progress = await ReadExactAsync(minerClient.Stream, MiningProtocol.DurabilityNotifyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(progress[1] == 8 && progress[2] == MiningProtocol.DurabilityNotifyHead
                   && progress[3] == 0 && progress[4] == 50,
                $"扣完耐久后的 8B 进度帧应为 C1 08 2A 00 32…（实得 {Convert.ToHexString(progress)}）");
            Assert(Math.Abs(miner.Inventory![0].Durability - 50f) < 0.01f,
                $"装备槽 0 耐久应被扣到 50（实得 {miner.Inventory![0].Durability}）");

            byte[] ack = await ReadExactAsync(minerClient.Stream, MiningProtocol.StartReplyLength,
                cancellation.Token).ConfigureAwait(false);
            int resultCode = BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(16, 4));
            int itemCount = BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(12, 4));
            Assert(ack[1] == 20 && ack[2] == 0x24 && ack[3] == 0x01
                   && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(4, 2)) == minerIndex
                   && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(6, 2)) == peerIndex
                   && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(8, 2)) == 605
                   && ack[11] == 1,
                $"出物回帧的回显字段不合（[11] 应回显新 Stage=1；实得 {Convert.ToHexString(ack)}）");
            Assert(resultCode == 0 && itemCount == (largeBatch ? 125 : 3),
                "Mining 00 成功支应为结果码 0 + itemCount 回显 3。若得 17 ⇒ MiningIndex 初值没建（门 9 误判）；"
                + "若得 3 ⇒ 对端 Live/图不合；若得 10 ⇒ Change(+780) 静值没建 -1；"
                + "若得 18 ⇒ 工具门读错槽；"
                + $"实得 result={resultCode} itemCount={itemCount}");

            // ── ③ ★ 00 支**不给物**（一手：sub_1403BD4D0 里零次造物调用）⇒ DS 侧此刻必须安静 ──
            byte[]? early = await fakeDs.TryReadDevsRequestWithinAsync(0x07, 0,
                TimeSpan.FromMilliseconds(400), cancellation.Token).ConfigureAwait(false);
            Assert(early is null,
                "00 支不该发 07/00 造物请求（交付属于 01 支 sub_1403BD2B0）；实得 "
                + (early is null ? "" : Convert.ToHexString(early.AsSpan(0, 40))));

            // ── ④ 双侧状态互指：我 Stage=1 / Index=对端，对端 Stage=1 / Index=我 ──
            GameObject minerGo = host.ResolveObjectForTest(minerIndex)!;
            GameObject peerGo = host.ResolveObjectForTest(peerIndex)!;
            Assert(ReadGo(minerGo, "MiningStage") == 1 && ReadGo(minerGo, "MiningIndex") == peerIndex,
                $"00 后自身应 Stage=1/Index=对端（实得 {ReadGo(minerGo, "MiningStage")}/{ReadGo(minerGo, "MiningIndex")}）");
            Assert(ReadGo(peerGo, "MiningStage") == 1 && ReadGo(peerGo, "MiningIndex") == minerIndex,
                $"00 后对端应 Stage=1/Index=发起者（实得 {ReadGo(peerGo, "MiningStage")}/{ReadGo(peerGo, "MiningIndex")}）");
            Assert((miner.InterfaceWord & MiningProtocol.InterfaceFamilyMask)
                   == MiningProtocol.InterfaceFamilyPattern,
                $"00 后自身界面字低字应是采矿族（实得 0x{miner.InterfaceWord:X8}）");

            // ── ⑤ 01 支 = 真交付：Stage 回显 1 ⇒ 14B result 3 + 双侧清场 + DS 07/00 ──
            await minerClient.SendAsync(BuildMiningRequest(minerIndex, peerIndex, 605,
                (byte)peer.MapNumber, stage: 1, sub: MiningProtocol.SubResult), cancellation.Token).ConfigureAwait(false);
            byte[] finish = await ReadFrameByMarkerAsync(minerClient.Stream, 0xC1, 0x0E,
                MiningProtocol.ResultReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(finish[1] == 14 && finish[2] == 0x24 && finish[3] == 0x06
                   && BinaryPrimitives.ReadUInt16LittleEndian(finish.AsSpan(4, 2)) == minerIndex
                   && BinaryPrimitives.ReadUInt16LittleEndian(finish.AsSpan(6, 2)) == peerIndex
                   && BinaryPrimitives.ReadUInt16LittleEndian(finish.AsSpan(8, 2)) == 605
                   && finish[11] == 1 && finish[12] == 3,
                $"01 支回帧应为 C1 0E 24 06 …结果码 3（实得 {Convert.ToHexString(finish)}）");
            Assert(ReadGo(minerGo, "MiningStage") == MiningProtocol.IdleMiningStage
                   && ReadGo(minerGo, "MiningIndex") == MiningProtocol.IdleMiningIndex
                   && ReadGo(peerGo, "MiningStage") == MiningProtocol.IdleMiningStage
                   && ReadGo(peerGo, "MiningIndex") == MiningProtocol.IdleMiningIndex,
                "01 支应把双侧 Stage/Index 归零回空闲哨兵（原生 LABEL_64）");
            Assert(miner.InterfaceWord == 0u,
                $"清场只归零发起方自己的界面字低字（实得 0x{miner.InterfaceWord:X8}）");

            // ── ⑥ 给物出口 = DS 的 80B 07/00，逐参对一手 ──
            // ⚠ 目的地是 **U16**（`BuildRequest` 第 42 行写 [34..35]），数量走 **a7 = 耐久字节 [39]**
            //   （原生这两支的 a19 传 0），owner = 发起者自己（[44..45]），末参 DropType = 8（[74]）。
            byte[] create = await fakeDs.TryReadDevsRequestWithinAsync(0x07, 0,
                TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false) ?? [];
            Assert(create.Length == 80,
                $"mining: 01 支未在 DS 侧等到 80B 07/00 造物请求 ⇒ 交付腿没抵达 235 出口（实得 {create.Length}B）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(34, 2)) == ItemSerialProtocol.InventoryDestination,
                $"给物必须走 235 背包直投（实得目的地 {BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(34, 2))}）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(36, 2)) == 7181,
                $"造物编号应为表行主产 7181（实得 {BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(36, 2))}）");
            Assert(create[39] == (largeBatch ? 50 : 3),
                $"数量应落 a7=耐久字节 [39]（原生把 ItemCount 拆进这里），实得 [39]={create[39]}");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(create.AsSpan(60, 4)) == 0,
                $"原生采矿腿的 a19（[60..63] 槽 +184 数量）恒 0，实得 {BinaryPrimitives.ReadInt32LittleEndian(create.AsSpan(60, 4))}");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(44, 2)) == minerIndex,
                $"owner 应是发起者自己的会话号（原生 a11 = n0x658F），实得 {BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(44, 2))}");
            Assert(create[74] == MiningProtocol.ProductDropType,
                $"采矿给物末参 DropType 应为 8（sub_1403BD2B0 三处调用的末参），实得 {create[74]}");

            if (largeBatch)
            {
                int[] expectedCounts = [50, 50, 25, 50, 50];
                for (int packet = 0; packet < expectedCounts.Length; packet++)
                {
                    byte[] request = packet == 0 ? create
                        : await fakeDs.TryReadDevsRequestWithinAsync(0x07, 0,
                            TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false) ?? [];
                    Assert(request.Length == 80 && request[39] == expectedCounts[packet]
                        && request[74] == MiningProtocol.ProductDropType,
                        $"mining batch: packet {packet} must carry quantity {expectedCounts[packet]} (got {Convert.ToHexString(request)})");
                    await fakeDs.SendRawReplyAsync(SelfTestItemSerial.BuildDsReply(request,
                        (uint)(0xBA700001 + packet)), cancellation.Token).ConfigureAwait(false);
                }
                byte[]? extra = await fakeDs.TryReadDevsRequestWithinAsync(0x07, 0,
                    TimeSpan.FromMilliseconds(200), cancellation.Token).ConfigureAwait(false);
                Assert(extra is null, "mining batch: 125 main + 100 bonus must produce exactly five requests");
                lock (miner.ActionSync)
                {
                    ItemSlot[] landed = miner.Inventory!.Where(slot =>
                        slot.Serial >= 0xBA700001 && slot.Serial <= 0xBA700005).ToArray();
                    Assert(landed.Length == 5 && landed.Select(slot => slot.Serial).Distinct().Count() == 5
                        && landed.Sum(slot => slot.Durability) == 225,
                        "mining batch: five distinct serials must land in inventory with total quantity 225");
                }
                Console.WriteLine("MINING BATCH TEST PASSED: main 125 + bonus 100 => 50/50/25/50/50 via verified DS replies");
                return;
            }

            // ── ⑦ 同族读数口径的反证（本轮根因刀：GetGoIntTolerant 对 Kind.Char 格恒读 0）──
            //   原生走路腿 <c>sub_14041C0E0</c> 第三道门是 <c>if (*(_BYTE*)(obj+560)) return;</c>，
            //   本仓该格是 Char ⇒ TryGet 回单字符字符串；旧读法 Convert.ToInt32 抛 ⇒ 一律按 0 ⇒ 门恒不触发
            //   （同一格 Viewport/MapMoveEngine 的读法却是对的 ⇒ 一个格两种真值，才是本轮的病）。
            //   这里用「正对照 + 反证」钉住：Teleport 归 0 时走路有回帧，置 3 后必须静默。
            byte[] walk = [0xC1, 0x06, 0x10, 0x05, 0x00, 0x05];
            await minerClient.SendAsync(walk, cancellation.Token).ConfigureAwait(false);
            byte[] walkFrame = await ReadNextC1FrameAsync(minerClient.Stream, cancellation.Token)
                .ConfigureAwait(false);
            Assert(walkFrame.Length == 7 && walkFrame[2] == 0x4C,
                "mining ⑦ 正对照：Teleport=0 时走路应回 C1 07 4C（不回 ⇒ 本条反证失去意义，先看台架是否缺地图件）"
                + $"（实得 {Convert.ToHexString(walkFrame)}）");

            minerGo.TrySet("Teleport", (byte)3);
            await minerClient.SendAsync(walk, cancellation.Token).ConfigureAwait(false);
            byte[] probe = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await minerClient.SendAsync(probe, cancellation.Token).ConfigureAwait(false);
            byte[] afterTeleport = await ReadNextC1FrameAsync(minerClient.Stream, cancellation.Token)
                .ConfigureAwait(false);
            Assert(afterTeleport.Length == 5 && afterTeleport[2] == 0xCB && afterTeleport[4] == 0xCC,
                "Teleport=3 时走路必须静默（下一帧应是探针 0x23 的回帧）；读到 7B C1 07 4C ⇒ +560 那一格"
                + "又被读成 0 了（GetGoIntTolerant 的 Char 口径回归）"
                + $"（实得 {Convert.ToHexString(afterTeleport)}）");
            minerGo.TrySet("Teleport", (byte)0);

            // Re-enter mining, then remove the target while the initiator remains online.
            // Native DelCharacterInfo releases the remaining object's two pair fields.
            await minerClient.SendAsync(BuildMiningRequest(minerIndex, peerIndex, 605, 3, 0),
                cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(minerClient.Stream, MiningProtocol.DurabilityNotifyLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] restarted = await ReadExactAsync(minerClient.Stream, MiningProtocol.StartReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(restarted[11] == 1 && ReadGo(minerGo, "MiningIndex") == peerIndex,
                "mining disconnect: establish a second live pair");
            await peerClient.DisposeAsync().ConfigureAwait(false);
            peerClient = null;
            long closeDeadline = Environment.TickCount64 + 5000;
            while (ReadGo(minerGo, "MiningIndex") != MiningProtocol.IdleMiningIndex
                && Environment.TickCount64 < closeDeadline)
            {
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }
            Assert(ReadGo(minerGo, "MiningStage") == MiningProtocol.IdleMiningStage
                && ReadGo(minerGo, "MiningIndex") == MiningProtocol.IdleMiningIndex,
                "mining disconnect: target teardown must release the surviving object's pair state");
            Console.WriteLine("MINING DISCONNECT TEST PASSED: target close releases the surviving pair");
        }
        finally
        {
            MiningTable.Install(deployedMining);
            if (minerClient is not null) await minerClient.DisposeAsync().ConfigureAwait(false);
            if (peerClient is not null) await peerClient.DisposeAsync().ConfigureAwait(false);
            cancellation.Cancel();
            try { await hostTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            try { Directory.Delete(directory, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// 采矿请求帧。原生读 <c>*(u16*)(a2+4)</c> / <c>+6</c> / <c>+8</c> ⇒ 小端；
    /// 与背包/交易族的**大端**目标号不是一套口径（同仓并存，抄错就永远找不到对端）。
    /// </summary>
    private static byte[] BuildMiningRequest(ushort self, ushort target, ushort index, byte map, byte stage,
        byte sub = MiningProtocol.SubStart)
    {
        var frame = new byte[MiningProtocol.RequestLength];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = MiningProtocol.Head;
        frame[3] = sub;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), self);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), target);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8, 2), index);
        frame[10] = map;
        frame[11] = stage;
        return frame;
    }

    /// <summary>读实体格（未装载 ⇒ 用一个不可能出现的哨兵，让断言指名失败而不是静默 0）。</summary>
    private static int ReadGo(GameObject go, string name)
    {
        if (!go.TryGet(name, out object? value) || value is null)
        {
            return int.MinValue;
        }

        return value switch
        {
            int i => i,
            uint u => unchecked((int)u),
            short s => s,
            ushort us => us,
            byte b => b,
            _ => Convert.ToInt32(value),
        };
    }
}

using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// ★ G-29 BossBattle 入场腿端到端（CG 内码 <c>0x8B</c> / 子码 <c>08</c>，实现体
/// <c>sub_1401B4240</c>）。
///
/// <para><b>钉五件事，每件都是「只有真 socket 才看得到」的那种</b>：</para>
/// <list type="number">
/// <item><b>部署件决定这条腿跑不跑</b>：外层 <c>if (dword_1444D4E14)</c> = Event.dat 槽 15945
/// <c>BossBattleEventSwitch</c>（现网值 1）。把表换成「那把键写 0」⇒ 同一条请求帧必须<strong>一帧不发</strong>，
/// 而计数落在 <c>SwitchOffSilences</c> 上 ⇒ 这是 Event.dat 的第三条生产消费腿。</item>
/// <item><b>子码 08 之外的支没被我方吞掉</b>：<c>0x8B/09</c> 不得进入本腿（原生那一层是
/// ArtifactMapInventory 族的 3/4/5/6/0x20）。</item>
/// <item><b>门序</b>：把 <c>obj+128</c> 改成 2（不是 1 也不是 6）而 <c>InterfaceWord</c> 仍命中 ⇒
/// 必须走「前缀门拒、不发帧」。<strong>如果实现把 1164 那一支写在类型门之前，这条就红</strong>。</item>
/// <item><b>−1 帧逐字节出现在客户端 socket 上</b>：<c>C1 08 32 FD FF FF FF FF</c>。</item>
/// <item><b>每个解析成功的帧恰好落在一个出口</b>（关/前缀拒/命中回帧/停在未建模件）⇒ 判据是等式，
/// 不是「至少一次」。</item>
/// </list>
/// </summary>
internal static partial class IntegrationSelfTest
{
    internal static async Task RunBossBattleEntrySocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "boss-battle-" + Guid.NewGuid().ToString("N"));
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
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        EventInfoTable shippedEvent = EventInfoTable.Current;
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "bb_atk", "BossHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject user = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("boss-battle: 玩家像缺失");
            user.TrySet("Type", (ushort)1);
            user.TrySet("ExtInventory", 0);

            // ① 这条腿的开关来自<strong>部署件</strong>，不是本仓的默认值。
            Assert(EventInfoTable.Current.Get(15945) == 1,
                "boss-battle: 宿主装载的 Event.dat 槽 15945 必须是 1（现网件实值），" +
                $"实得 {EventInfoTable.Current.Get(15945)} ⇒ 值不是 1 就说明这条腿压根没被数据驱动");

            BossBattleProtocol.ResetCounters();
            const byte head = BossBattleProtocol.CgBossBattle;
            const byte sub = BossBattleProtocol.SubEntryRequest;

            // ② 先把开关按「厂商关掉」的样子换掉 ⇒ 原生 L28 整个不做事 ⇒ 一帧不发。
            EventInfoTable.Install(EventInfoTable.Parse("[GameServerInfo]\r\nBossBattleEventSwitch = 0\r\n"));
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(BossBattleProtocol.EntryFramesParsed == 1
                    && BossBattleProtocol.SwitchOffSilences == 1
                    && BossBattleProtocol.InterfaceBusyReplies == 0
                    && BossBattleProtocol.StalledOnModel == 0
                    && BossBattleProtocol.PrefixRejected == 0,
                "boss-battle: 槽 15945=0 ⇒ 只该落在「开关关」这一格，实得 " +
                $"parsed={BossBattleProtocol.EntryFramesParsed} switchOff={BossBattleProtocol.SwitchOffSilences} " +
                $"prefix={BossBattleProtocol.PrefixRejected} busy={BossBattleProtocol.InterfaceBusyReplies} " +
                $"stalled={BossBattleProtocol.StalledOnModel}");

            EventInfoTable.Install(shippedEvent);

            // ③ 子码不是 08 ⇒ 本腿不认领（原生那一层还有 3/4/5/6/0x20 五支别的 handler）。
            await client.SendAsync([0xC1, 0x04, head, 0x09], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(BossBattleProtocol.EntryFramesParsed == 1,
                "boss-battle: 0x8B/09 不该被入场腿认领（parsed 必须还是 1），实得 " +
                BossBattleProtocol.EntryFramesParsed);

            // ④ 门序反证：类型不是 1/6 而 1164 已命中 ⇒ 必须「前缀拒、不发帧」。
            session.InterfaceWord = 0x40;
            user.TrySet("Type", (ushort)2);
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(BossBattleProtocol.EntryFramesParsed == 2
                    && BossBattleProtocol.PrefixRejected == 1
                    && BossBattleProtocol.InterfaceBusyReplies == 0,
                "boss-battle: obj+128=2 必须在前缀门就被拒（且不发 −1 帧）——" +
                $"实得 parsed={BossBattleProtocol.EntryFramesParsed} prefix={BossBattleProtocol.PrefixRejected} " +
                $"busy={BossBattleProtocol.InterfaceBusyReplies}；若这里冒出 −1，说明把 1164 那一支写到了类型门前面");

            // ⑤ 真正发帧的那一支：类型回到 1、1164 命中 ⇒ 客户端 socket 上必须出现逐字节的 −1 帧。
            user.TrySet("Type", (ushort)1);
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            byte[] resultFrame = await ReadBossBattleResultAsync(client.Stream, cancellation.Token)
                .ConfigureAwait(false);
            Assert(resultFrame.Length == 8 && resultFrame[0] == 0xC1 && resultFrame[1] == 0x08
                    && resultFrame[2] == 0x32 && resultFrame[3] == 0xFD
                    && resultFrame[4] == 0xFF && resultFrame[5] == 0xFF
                    && resultFrame[6] == 0xFF && resultFrame[7] == 0xFF,
                $"boss-battle: 客户端应收到 C1 08 32 FD FF FF FF FF（code −1），实得 {Convert.ToHexString(resultFrame)}");
            Assert(BossBattleProtocol.InterfaceBusyReplies == 1,
                "boss-battle: 发帧计数必须与 socket 上那一帧一一对应，实得 "
                + BossBattleProtocol.InterfaceBusyReplies);

            // ⑥ 过了 1164 那一支就进券扫描：背包里没有 10349 ⇒ 真发 code −9。
            session.InterfaceWord = 0;
            var inventory = new ItemSlot[239];
            for (int i = 0; i < inventory.Length; i++)
            {
                inventory[i] = ItemSlot.CreateCleared();
            }

            session.Inventory = inventory;
            user.TrySet("ExtInventory", 0);   // 行数分档 0 ⇒ 前 76 行
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            byte[] noTicketFrame = await ReadBossBattleResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(noTicketFrame.Length == 8 && noTicketFrame[2] == 0x32 && noTicketFrame[3] == 0xFD
                    && noTicketFrame[4] == 0xF7 && noTicketFrame[5] == 0xFF
                    && noTicketFrame[6] == 0xFF && noTicketFrame[7] == 0xFF,
                $"boss-battle: 无券应回 C1 08 32 FD F7 FF FF FF（code −9），实得 {Convert.ToHexString(noTicketFrame)}");
            Assert(BossBattleProtocol.TicketScans == 1 && BossBattleProtocol.NoTicketReplies == 1
                    && BossBattleProtocol.InterfaceBusyReplies == 1,
                "boss-battle: 券扫描必须真跑过一次并落 −9 出口 —— " +
                $"scans={BossBattleProtocol.TicketScans} noTicket={BossBattleProtocol.NoTicketReplies} " +
                $"busy={BossBattleProtocol.InterfaceBusyReplies}");

            // ⑦ 券在窗口内 ⇒ 原生下一道是 L78 `if (!dword_144CEFFB0) goto LABEL_9;`，
            //    而 LABEL_9 发的是 8B 结果帧、HIDWORD 仍是字面量自带的 **-1**。
            //    ★ 2026-11-02 R172：本仓此前在这里一帧不发（记 StalledOnModel），与原版「拒绝」而非
            //    「沉默」相反 —— 现在按原生同形回 code −1，并把它钉在 socket 上。
            inventory[75].ItemIndex = (ushort)BossBattleProtocol.EntryTicketItemIndex;
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            byte[] noInstance = await ReadBossBattleResultAsync(client.Stream, cancellation.Token)
                .ConfigureAwait(false);
            Assert(noInstance.Length == 8 && noInstance[2] == 0x32 && noInstance[3] == 0xFD
                    && noInstance[4] == 0xFF && noInstance[5] == 0xFF
                    && noInstance[6] == 0xFF && noInstance[7] == 0xFF,
                "boss-battle: 券扫到但无活动实例 ⇒ 必须上 socket C1 08 32 FD FF FF FF FF（code −1），"
                + $"实得 {Convert.ToHexString(noInstance)}");
            Assert(BossBattleProtocol.NoInstanceReplies == 1 && BossBattleProtocol.StalledOnModel == 0
                    && BossBattleProtocol.NoTicketReplies == 1 && BossBattleProtocol.TicketScans == 2,
                "boss-battle: 券在窗口内 ⇒ 出口是「无实例 −1」而不是「停在未建模件」，实得 " +
                $"noInstance={BossBattleProtocol.NoInstanceReplies} stalled={BossBattleProtocol.StalledOnModel} " +
                $"noTicket={BossBattleProtocol.NoTicketReplies} scans={BossBattleProtocol.TicketScans}");

            // ⑦b 反证「不猜后面的档」：把实例旗强置 1 ⇒ 下一道 L83 读的是授权门 44 之后的全局，
            //     本仓不复刻门态 ⇒ 必须**回到沉默**并记 StalledOnModel，绝不能顺推一个 2/-2/-6 帧。
            BossBattleEventInstance.InstanceLive = true;
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(250, cancellation.Token).ConfigureAwait(false);
            Assert(BossBattleProtocol.StalledOnModel == 1 && BossBattleProtocol.NoInstanceReplies == 1,
                "boss-battle: 实例旗置 1 ⇒ 应停在 L83 未取证门（沉默 + 记账），不得发任何猜测帧，实得 " +
                $"stalled={BossBattleProtocol.StalledOnModel} noInstance={BossBattleProtocol.NoInstanceReplies}");
            BossBattleEventInstance.InstanceLive = false;

            // ⑧ 把同一张券挪到第 76 行（越出 ExtInventory=0 的窗口）⇒ 又扫不到 ⇒ 再回 −9。
            //    这一条钉的是「行数上限真的在参与裁决」，不是摆设。
            inventory[75].ItemIndex = ItemSlot.ItemIndexEmpty;
            inventory[76].ItemIndex = (ushort)BossBattleProtocol.EntryTicketItemIndex;
            await client.SendAsync([0xC1, 0x04, head, sub], cancellation.Token).ConfigureAwait(false);
            byte[] outOfWindow = await ReadBossBattleResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(outOfWindow[4] == 0xF7 && outOfWindow[5] == 0xFF
                    && BossBattleProtocol.NoTicketReplies == 2 && BossBattleProtocol.NoInstanceReplies == 1,
                "boss-battle: 券在第 76 行、窗口只有 76 行 ⇒ 必须扫不到（再回 −9）；" +
                $"实得 frame={Convert.ToHexString(outOfWindow)} noTicket={BossBattleProtocol.NoTicketReplies} " +
                $"noInstance={BossBattleProtocol.NoInstanceReplies}");

            // ⑨ 六个出口互斥且覆盖 ⇒ 等式而不是「至少一次」。
            Assert(BossBattleProtocol.SwitchOffSilences + BossBattleProtocol.PrefixRejected
                    + BossBattleProtocol.InterfaceBusyReplies + BossBattleProtocol.NoTicketReplies
                    + BossBattleProtocol.NoInstanceReplies + BossBattleProtocol.StalledOnModel
                    == BossBattleProtocol.EntryFramesParsed,
                "boss-battle: 每个解析成功的帧都必须恰好落在一个出口 —— " +
                $"switchOff={BossBattleProtocol.SwitchOffSilences} prefix={BossBattleProtocol.PrefixRejected} " +
                $"busy={BossBattleProtocol.InterfaceBusyReplies} noTicket={BossBattleProtocol.NoTicketReplies} " +
                $"noInstance={BossBattleProtocol.NoInstanceReplies} stalled={BossBattleProtocol.StalledOnModel} " +
                $"parsed={BossBattleProtocol.EntryFramesParsed}");
            Assert(BossBattleProtocol.ParseFailures == 0,
                "boss-battle: 七条合法请求帧都不该算解析失败，实得 " + BossBattleProtocol.ParseFailures);

            Console.WriteLine("INTEGRATION boss-battle PASSED: 件驱动的开关门(15945) → 子码不越界认领 → 门序(类型先于 1164) " +
                "→ C1 08 32 FD FF FF FF FF 上 socket → 券扫描(312B/行 · 行内 +6) 无券回 F7 FF FF FF → " +
                "★ 券在窗口内 + 无活动实例 ⇒ 原生同形回 code −1（R172，此前是一帧不发的沉默）→ " +
                "实例旗置 1 时停在 L83 未取证门（沉默 + 记账，不猜后续档）→ 券越出 ExtInventory 窗口又回 −9 → 六出口等式");
        }
        finally
        {
            EventInfoTable.Install(shippedEvent);
            BossBattleProtocol.ResetCounters();
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 取下一条 <c>C1 08 32 FD</c>：中途跳过的只能是在途的合法服务端帧（视口/心跳之类），
    /// 读到流错位或令牌到期一律抛 —— 不把「等不到」洗成「没有」。
    /// </summary>
    private static async Task<byte[]> ReadBossBattleResultAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 64; i++)
        {
            byte[] frame = await ReadOneClientFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame.Length == BossBattleProtocol.EntryResultLength
                && frame[0] == 0xC1 && frame[2] == BossBattleProtocol.GcHead
                && frame[3] == BossBattleProtocol.GcSub)
            {
                return frame;
            }
        }

        throw new InvalidOperationException("boss-battle: 连读 64 帧仍没有 C1 08 32 FD 结果帧 ⇒ 判失败，不当超时放行");
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ G-29 入场限次的端到端：选角 ⇒ GS 真的构造并发出 DS <c>0xEC/00</c> ⇒ 回程按关联号配对入账
    /// ⇒ 用满日限后入场判定真的拦。
    ///
    /// <para><b>为什么必须有一台架</b>：总账 §数据消费写死「只加载或打印不记完成」。0xEC 这条腿
    /// 旧状态是「DS 全实现、GS 侧 0 —— 无构造器、无调用点」，光有构帧函数等于没接。
    /// 本台架看的是**真 socket 上那一帧**和它落地之后的判定，不是内部字段。</para>
    ///
    /// <para>「无行支 ⇒ 八列不读、按 0 入账」那一判据由 <see cref="SelfTestEventActivity"/> 的
    /// ③ 组直接钉住（它是纯解析，不需要真链路）；这里不重复，以免为了凑第二次查询去加测试后门。</para>
    /// </summary>
    internal static async Task RunEventEntryLimitDataServerLinkTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "event-entry-" + Guid.NewGuid().ToString("N"));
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

        // 整份配置走真 ini —— SourceConfigPath 必须由装载器带出来，宿主才读得到 [EventLoop]/[EventActivity]。
        // 排期给「今天这一整个星期」+ 等待期 1440min ⇒ 任何时刻都落在 Stand，入场门才可判。
        string iniPath = Path.Combine(directory, "GameServer.ini");
        File.WriteAllText(iniPath,
            "[GameServerInfo]\n" +
            $"ServerPort = {port}\n" +
            "DataServerAddress = 127.0.0.1\n" +
            $"DataServerPort = {fakeDs.BoundPort}\n" +
            "JoinServerAddress = 127.0.0.1\n" +
            $"JoinServerPort = {fakeJoin.BoundPort}\n" +
            "EXDataServerAddress = 127.0.0.1\n" +
            $"EXDataServerPort = {fakeEx.BoundPort}\n" +
            "RegisterWithUpstreams = 1\n" +
            "UseTransportCipher = 0\n" +
            "EnableMonsterSimulation = 0\n" +
            "[EventLoop]\nEnabled = 1\nTickIntervalMs = 1000\n" +
            // ★ Family=None：本台架验的是 **DS 0xEC 那条限次腿**，不主张血堡活动真的开着。
            //   部署件 Event.dat 里没有 BloodCastleEvent 键 ⇒ 值 0 ⇒ EventEnableGate 判关 ⇒
            //   阶段恒 Blank（这是 2026-10-30 接上门控之后的**正确**现网行为，见
            //   --event-switch-list-test 的④组）。留默认族就会让这条腿永远进不了 Stand。
            "[EventActivity]\nEnabled = 1\nFamily = None\nSchedule = 1-2-3-4-5-6-7@23:30=20#1\n" +
            "StandLeadMinutes = 1440\nDailyEntryLimit = 2\nMaxUsers = 0\nEntryEventType = 0\n");
        GameServerConfig config = GameServerConfig.Load(iniPath);
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(900, cancellation.Token).ConfigureAwait(false);
            Assert(config.SourceConfigPath == Path.GetFullPath(iniPath)
                || string.Equals(config.SourceConfigPath, iniPath, StringComparison.Ordinal),
                "装载器必须把「读的是哪份 ini」原样带出来，否则宿主二次读 [EventLoop]/[EventActivity] "
                + $"就会拼到别的件上（实得 \"{config.SourceConfigPath}\"，写入 \"{iniPath}\"）");
            Assert(host.EventActivity is not null,
                "★ [EventActivity] Enabled=1 + 合法 Schedule ⇒ 控制器建起来了"
                + "（这里为 null 的话，下面全部断言都是在测一条没接的路）");
            // ★ G-40：角色索引刻意取得与会话槽号不同，否则「键域错配」在台架上测不出来。
            const long characterIndex = 4242;
            Assert(host.EventActivity!.PeekEntryCount(characterIndex) is null,
                "选角前这个角色的限次是「没查过」（null），不是 0 —— 0 是「查过且没用」");

            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort sessionSlot, ClientSession session) = await LoginAndSelectAsync(host, client, "evt_entry", "EntryHero",
                fakeJoin, fakeDs, cancellation.Token, characterIndex).ConfigureAwait(false);
            Assert(!session.IsClosing && session.State == SessionState.InGame,
                "台架前置：会话已进入 InGame（选角真的落地）");
            Assert(sessionSlot != characterIndex,
                "台架前置：会话槽号必须与角色索引不同，否则本台架又回到「两边喂同一个 int」的盲区");

            // ---- ① GS 侧真的把 0xEC/00 发到 DS 的 socket 上 ----
            byte[]? query = await fakeDs.TryReadDevsRequestWithinAsync(
                0xEC, 0x00, TimeSpan.FromSeconds(10), cancellation.Token).ConfigureAwait(false);
            Assert(query is not null,
                "选角之后 GS 必须自己发出 0xEC/00 —— 旧账「GS 侧 0xEC 无构造器、无调用点」在此结案");
            byte[] sent = query!;
            Assert(sent.Length == 40 && sent[0] == 0x38 && sent[5] == 0xF9
                    && sent[8] == 0xEC && sent[9] == 0x00
                    && BinaryPrimitives.ReadInt64LittleEndian(sent.AsSpan(32, 8)) == characterIndex,
                $"0xEC/00 在 socket 上的实形（40B · CharacterIndex i64@32 = fixture 的 1）："
                + Convert.ToHexString(sent));
            int echo = BinaryPrimitives.ReadInt32LittleEndian(sent.AsSpan(12, 4));
            Assert(echo != 0, "关联号必须非 0，否则 DS 侧那条无 ACK 的回程能和任一挂起项撞上");

            // ---- ② 关联号对不上的回程 ⇒ 不认领、不入账 ----
            await fakeDs.SendRawReplyAsync(BuildEntryReply(echo ^ 0x5A5A5A5A, found: true, entry: 0),
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(400, cancellation.Token).ConfigureAwait(false);
            Assert(host.EventActivity!.PeekEntryCount(characterIndex) is null,
                "★ 回显号不匹配的 0xEC 回程一律作废：DS 那一支没有 ACK，迟到/串号回包不得覆盖新状态，"
                + "而真正的挂起项必须还留着（下一条才入得了账）");

            // ---- ③ 正常回程 ⇒ 入账，并且日限判定跟着变 ----
            await fakeDs.SendRawReplyAsync(BuildEntryReply(echo, found: true, entry: 2),
                cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.EventActivity!.PeekEntryCount(characterIndex) == 2, cancellation.Token)
                .ConfigureAwait(false);

            host.TickEventActivityOnce(DateTime.Now);   // 把阶段推到 Stand（不等 1s 调度项撞时钟）
            Assert(host.EventActivity!.Phase == EventPhase.Stand,
                $"排期今天 23:30 开、等待期 1440min ⇒ 现在应在 Stand（实得 {host.EventActivity!.Phase}）");
            Assert(host.EventActivity!.EvaluateEntry(characterIndex) == EventEntryReject.DailyLimitReached,
                "日限 2、DS 回来说已用 2 ⇒ 拦。这是「限次真的参与判定」的正面证据 —— "
                + "只在构帧函数里判断限次等于没接");
            Assert(host.EventActivity!.EvaluateEntry(99) == EventEntryReject.EntryCountUnknown,
                "另一个角色从没查过 ⇒ EntryCountUnknown，而不是「默认 0 次随便进」");

            // ---- ④ G-40：入场腿裁决必须走同一个角色键 ----
            // 上面的 0xEC/00 入账键是 characterIndex；入场腿若拿 session.Id 去查，
            // 同一个角色会被判成 EntryCountUnknown（「没查过」），而不是已用满的 DailyLimitReached。
            GameObject user = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("event-entry: 玩家像缺失");
            user.TrySet("Type", (ushort)1);
            session.InterfaceWord = 0;
            session.Inventory![0].ItemIndex = (ushort)EventEntryLimitProtocol.ClientEntryTicket;
            EventEntryLimitProtocol.ResetClientEntryCountersForTest();
            await client.SendAsync([0xC1, 0x05, EventEntryLimitProtocol.CgEventEntry, 0x00, 0x00],
                cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => EventEntryLimitProtocol.ClientEntryStoppedAtAssembly == 1,
                cancellation.Token).ConfigureAwait(false);
            Assert(EventEntryLimitProtocol.ClientEntryKeyUnavailable == 0,
                "★ G-40：入场腿必须取得到选角回帧的 CharacterIndex，不能退化成「角色键不可用」");
            Assert(EventEntryLimitProtocol.LastClientEntryVerdict == EventEntryReject.DailyLimitReached,
                "★ G-40：同一角色 0xEC/00 入账 2 次后，入场腿必须用**同一个** CharacterIndex 读到日限已满；"
                + $"实得 {EventEntryLimitProtocol.LastClientEntryVerdict}（EntryCountUnknown 即键域错配复发）");
            Console.WriteLine("INTEGRATION event-entry PASSED: 选角→0xEC/00 出站→串号回程被拒→正常回程入账"
                + "→日限拦→入场腿同键读到日限");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// ★ G-29 血堡客户端入场腿（CG 内码 <c>0x9A</c> / wire <c>0x81</c>，实现体 <c>sub_1402D35C0</c>）——
    /// 帧层 + 门序 + 券主码 + 原生 4B 拒绝帧真的上 socket。
    ///
    /// <para><b>钉四件事</b>：① 件开关关 ⇒ 整支静默（无回帧）；② 槽域/类型域/券主码 ⇒
    /// <c>C1 04 C3 01</c> 逐字节；③ <c>obj+1164</c> 忙 ⇒ 同一回帧（与 BossBattle 腿同一判据）；
    /// ④ 门序全过 ⇒ <b>不传送、不发成功帧</b>（落点装配未建模），且六个出口构成覆盖等式。</para>
    /// </summary>
    internal static async Task RunEventClientEntrySocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "event-client-entry-" + Guid.NewGuid().ToString("N"));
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
            // ★ 0x9A L53 的 dword_1444D42C0 = IsInstanceServer：要验「血堡关 ⇒ 整支静默」
            //   必须把这台台架设成实例服（部署件是 0 ⇒ 普通 GS 不静默，走门序）。
            IsInstanceServer = 1,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        EventInfoTable shippedEvent = EventInfoTable.Current;
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "evt_client", "EntryHero2",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject user = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("event-client-entry: 玩家像缺失");
            user.TrySet("Type", (ushort)1);
            var inventory = new ItemSlot[239];
            for (int i = 0; i < inventory.Length; i++)
            {
                inventory[i] = ItemSlot.CreateCleared();
            }

            session.Inventory = inventory;
            session.InterfaceWord = 0;

            EventEntryLimitProtocol.ResetClientEntryCountersForTest();
            const byte head = EventEntryLimitProtocol.CgEventEntry;

            // ① 部署件形态（件里没有 BloodCastleEvent 键）⇒ EventEnableGate 判关 ⇒ 整支静默。
            EventInfoTable.Install(EventInfoTable.Parse("[GameServerInfo]\r\n"));
            EventEntryLimitProtocol.ResetClientEntryCountersForTest();
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x00], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            Assert(EventEntryLimitProtocol.ClientEntriesParsed == 1
                    && EventEntryLimitProtocol.ClientEntrySwitchOff == 1
                    && EventEntryLimitProtocol.ClientEntryReplies == 0,
                "event-client-entry: 件关 ⇒ 原生整支不做事（parsed=1/switchOff=1/零回帧），实得 "
                + $"parsed={EventEntryLimitProtocol.ClientEntriesParsed} off={EventEntryLimitProtocol.ClientEntrySwitchOff} "
                + $"replies={EventEntryLimitProtocol.ClientEntryReplies}");

            // ② 把件换成开着的那一族，逐门钉。
            EventInfoTable.Install(EventInfoTable.Parse("[GameServerInfo]\r\nBloodCastleEvent = 1\r\n"));
            EventEntryLimitProtocol.ResetClientEntryCountersForTest();

            // ②a 空槽 ⇒ 券主码 0xFFFF ⇒ C1 04 C3 01
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x00], cancellation.Token).ConfigureAwait(false);
            byte[] noTicket = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(noTicket.Length == 4 && noTicket[0] == 0xC1 && noTicket[1] == 0x04
                    && noTicket[2] == 0xC3 && noTicket[3] == 0x01,
                $"event-client-entry: 无券应回 C1 04 C3 01，实得 {Convert.ToHexString(noTicket)}");

            // ②b 券主码合法 ⇒ 门序全过 ⇒ 停在落点装配（不传送、不发成功帧）
            inventory[0].ItemIndex = (ushort)EventEntryLimitProtocol.ClientEntryTicket;
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x00], cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            Assert(EventEntryLimitProtocol.ClientEntryStoppedAtAssembly == 1
                    && EventEntryLimitProtocol.ClientEntryReplies == 1
                    && EventEntryLimitProtocol.ClientEntryLimitGateSkipped == 1,
                "event-client-entry: 券合法 ⇒ 停在落点装配（不回帧、不传送），实得 "
                + $"stopped={EventEntryLimitProtocol.ClientEntryStoppedAtAssembly} "
                + $"replies={EventEntryLimitProtocol.ClientEntryReplies} "
                + $"limitSkipped={EventEntryLimitProtocol.ClientEntryLimitGateSkipped}");

            // ②c 槽 205 在拒绝域 [204,235] ⇒ 回 1
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0xCD], cancellation.Token).ConfigureAwait(false);
            byte[] badSlot = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(badSlot[3] == 0x01, $"event-client-entry: 槽 205 必须拒（C1 04 C3 01），实得 {Convert.ToHexString(badSlot)}");

            // ②d 类型 8 越界 ⇒ 回 1
            await client.SendAsync([0xC1, 0x05, head, 0x08, 0x00], cancellation.Token).ConfigureAwait(false);
            byte[] badType = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(badType[3] == 0x01, $"event-client-entry: eventType 8 必须拒，实得 {Convert.ToHexString(badType)}");

            // ②e obj+1164 忙 ⇒ 同一回帧（与 BossBattle 腿同一个 sub_1404B3950）
            session.InterfaceWord = 0x40;
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x00], cancellation.Token).ConfigureAwait(false);
            byte[] busy = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(busy[3] == 0x01 && EventEntryLimitProtocol.ClientEntryBusyReplies == 1,
                $"event-client-entry: InterfaceWord 命中 ⇒ C1 04 C3 01（实得 {Convert.ToHexString(busy)}，" +
                $"busy={EventEntryLimitProtocol.ClientEntryBusyReplies}）");
            session.InterfaceWord = 0;

            // ③ 六个出口覆盖等式（每个解析帧恰好落一个出口）。
            Assert(EventEntryLimitProtocol.ClientEntrySwitchOff + EventEntryLimitProtocol.ClientEntryPrefixRejects
                    + EventEntryLimitProtocol.ClientEntryBusyReplies + EventEntryLimitProtocol.ClientEntryMalformedReplies
                    + EventEntryLimitProtocol.ClientEntryNoTicketReplies + EventEntryLimitProtocol.ClientEntryStoppedAtAssembly
                    + EventEntryLimitProtocol.ClientEntryInstanceHandled
                    == EventEntryLimitProtocol.ClientEntriesParsed,
                "event-client-entry: 出口等式不成立 —— "
                + $"off={EventEntryLimitProtocol.ClientEntrySwitchOff} prefix={EventEntryLimitProtocol.ClientEntryPrefixRejects} "
                + $"busy={EventEntryLimitProtocol.ClientEntryBusyReplies} malformed={EventEntryLimitProtocol.ClientEntryMalformedReplies} "
                + $"noTicket={EventEntryLimitProtocol.ClientEntryNoTicketReplies} stopped={EventEntryLimitProtocol.ClientEntryStoppedAtAssembly} "
                + $"instance={EventEntryLimitProtocol.ClientEntryInstanceHandled} "
                + $"parsed={EventEntryLimitProtocol.ClientEntriesParsed}");
            Assert(EventEntryLimitProtocol.ClientEntryReplies == 4,
                "event-client-entry: 回帧数必须与「无券/坏槽/坏类型/忙」四处拒绝一一对应，实得 "
                + EventEntryLimitProtocol.ClientEntryReplies);

            Console.WriteLine("INTEGRATION event-client-entry PASSED: 件驱动开关(静默) → C1 04 C3 01 上 socket " +
                "→ 券合法停在落点装配 → 槽/类型/1164 三门各回一帧 → 六出口等式");
        }
        finally
        {
            EventInfoTable.Install(shippedEvent);
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// ★ G-29 实例服 0x9A 真入场链（<c>sub_1402D35C0</c> 的 <c>IsInstanceServer==1</c> 分支）：
    /// 档位（<c>sub_140209D60</c>）→ 扣券（<c>sub_140393E20</c>）→ <c>C1 04 C3 00</c>
    /// → Gate 66（BC 地图 11 的矩形 12..14 / 5..10）→ 占位 + DS <c>0xEC/01</c>；
    /// 另验「请求档高于应进档 ⇒ code 4 且券不扣」。
    /// </summary>
    internal static async Task RunEventInstanceEntrySocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "event-instance-entry-" + Guid.NewGuid().ToString("N"));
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

        string iniPath = Path.Combine(directory, "GameServer.ini");
        File.WriteAllText(iniPath,
            "[GameServerInfo]\n" +
            $"ServerPort = {port}\n" +
            $"DataServerPort = {fakeDs.BoundPort}\n" +
            "DataServerAddress = 127.0.0.1\n" +
            "JoinServerAddress = 127.0.0.1\n" +
            $"JoinServerPort = {fakeJoin.BoundPort}\n" +
            "EXDataServerAddress = 127.0.0.1\n" +
            $"EXDataServerPort = {fakeEx.BoundPort}\n" +
            "RegisterWithUpstreams = 1\n" +
            "UseTransportCipher = 0\n" +
            "EnableMonsterSimulation = 0\n" +
            // ★ 实例服：只有这一档才走真入场（普通 GS 的默认门记录全 0）。
            "IsInstanceServer = 1\n" +
            "[EventLoop]\nEnabled = 1\nTickIntervalMs = 1000\n" +
            "[EventActivity]\nEnabled = 1\nFamily = BloodCastle\n" +
            "Schedule = 1-2-3-4-5-6-7@23:30=20#1\nStandLeadMinutes = 1440\n" +
            "DailyEntryLimit = 0\nMaxUsers = 2\nEntryEventType = 0\n");
        GameServerConfig config = GameServerConfig.Load(iniPath);
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        EventInfoTable shippedEvent = EventInfoTable.Current;
        try
        {
            await Task.Delay(900, cancellation.Token).ConfigureAwait(false);
            Assert(host.EventActivity is not null,
                "event-instance-entry: [EventActivity] Enabled=1 + BloodCastle ⇒ 控制器已建");
            Assert(EventMapEntryInfoTable.IsLoaded && EventMapEntryInfoTable.Count >= 1,
                "event-instance-entry: EventMapEntryInfoManager.xml 已装载（缺件 ⇒ 档位不可解）");

            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "evt_instance", "InstanceHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(session.Attributes is { Level: 380, MasterLevel: 12 },
                "event-instance-entry: 夹具等级 380+12 = 392（BC 档 0）");

            // 选角读腿：0xEC/00 已在 socket 上，回一个 0 次行，避免它和后面的 0xEC/01 抢读。
            byte[]? limitQuery = await fakeDs.TryReadDevsRequestWithinAsync(
                0xEC, 0x00, TimeSpan.FromSeconds(10), cancellation.Token).ConfigureAwait(false);
            Assert(limitQuery is not null && limitQuery!.Length == 40,
                "event-instance-entry: 选角后 0xEC/00 必须已在 socket 上");
            int limitEcho = BinaryPrimitives.ReadInt32LittleEndian(limitQuery!.AsSpan(12, 4));
            await fakeDs.SendRawReplyAsync(BuildEntryReply(limitEcho, found: true, entry: 0),
                cancellation.Token).ConfigureAwait(false);

            // 券放普通槽 12（耐久 0 ⇒ 清槽路径），并在网格里占位。
            var inventory = session.Inventory!;
            inventory[12].ItemIndex = (ushort)EventEntryLimitProtocol.ClientEntryTicket;
            inventory[12].Serial = 0x0BADF00D;
            inventory[12].Durability = 0f;
            _ = session.Grid.OccupyForSlot(12, 1, 1);

            // ★ G-29：实例服人数门读 Event.dat 的 BloodCastleMaxUser；部署件缺键 ⇒ 0 ⇒ 原生恒满。
            //   成功用例必须在件里显式配 >0（这里 2），否则只应得到 code 5。
            EventInfoTable.Install(EventInfoTable.Parse(
                "[GameServerInfo]\r\nBloodCastleEvent = 1\r\nBloodCastleMaxUser = 2\r\n"));
            host.TickEventActivityOnce(DateTime.Now);
            Assert(host.EventActivity!.Phase == EventPhase.Stand,
                $"event-instance-entry: 排期今天 23:30 开、等待期 1440min ⇒ Stand（实得 {host.EventActivity!.Phase}）");
            EventEntryLimitProtocol.ResetClientEntryCountersForTest();
            const byte head = EventEntryLimitProtocol.CgEventEntry;

            // ---- ① 档 0 成功：扣券 5B → 成功 4B → Gate 66 传送 ----
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x0C], cancellation.Token).ConfigureAwait(false);
            byte[] consume = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 5, 5, cancellation.Token).ConfigureAwait(false);
            Assert(consume[2] == 0x28 && consume[3] == 0x0C && consume[4] == 0x01,
                $"event-instance-entry: 券耐久≤1 ⇒ 清槽 5B C1 05 28 0C 01（实得 {Convert.ToHexString(consume)}）");
            byte[] success = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(success[3] == EventEntryLimitProtocol.ClientEntryCodeSuccess,
                $"event-instance-entry: 成功帧 C1 04 C3 00（实得 {Convert.ToHexString(success)}）");

            // ★ 成功帧先于 MoveGate（原生顺序）⇒ 客户端读到 4B 时传送可能还没完成，
            //   必须等生产尾段把 Map/X/Y 与占位写完，不能读「发帧那一瞬」的旧坐标。
            await WaitUntilAsync(() =>
            {
                GameObject? go = host.ResolveUserObject(session);
                return go is not null && Convert.ToInt32(go.TryGet("Map", out object? map) ? map : -1) == 11;
            }, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.EventActivity!.OccupantCount == 1,
                cancellation.Token).ConfigureAwait(false);

            GameObject user = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("event-instance-entry: 玩家像缺失");
            Assert(Convert.ToInt32(user.TryGet("Map", out object? mapRaw) ? mapRaw : -1) == 11,
                "event-instance-entry: Gate 66 ⇒ BC 地图 11");
            int x = Convert.ToInt32(user.TryGet("X", out object? xRaw) ? xRaw : -1);
            int y = Convert.ToInt32(user.TryGet("Y", out object? yRaw) ? yRaw : -1);
            Assert(x is >= 12 and <= 14 && y is >= 5 and <= 10,
                $"event-instance-entry: 落点必须在 Gate 66 矩形 x∈[12,14] y∈[5,10]（实得 {x},{y}）");
            Assert(inventory[12].IsEmpty,
                "event-instance-entry: 券已被扣（槽 12 清空）");
            Assert(host.EventActivity!.OccupantCount == 1,
                $"event-instance-entry: CommitEntry 占位 1（实得 {host.EventActivity!.OccupantCount}）");

            // ★ 夹具的 MatchesDevsFrame 按 [6] 判 sub，而 0xEC 请求的 sub 在 [9]
            //   （EventEntryLimitProtocol 的逐字节布局）⇒ 这里按 head 取下一帧再断言 [9]，
            //   不拿夹具的旧 [6] 口径当协议判据。
            byte[]? save = await fakeDs.TryReadDevsRequestWithinAsync(
                0xEC, null, TimeSpan.FromSeconds(10), cancellation.Token).ConfigureAwait(false);
            Assert(save is not null && save!.Length == 40 && save[9] == 0x01
                    && save[27] == 0 && save[28] == 1
                    && BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(32, 8)) == 1,
                "event-instance-entry: DS 收到 0xEC/01（[9]=1、EventType=0 列、次数 1、角色键 1），实得 "
                + (save is null ? "null" : Convert.ToHexString(save)));
            Assert(EventEntryLimitProtocol.ClientEntryInstanceHandled == 1,
                "event-instance-entry: 实例服入场腿计数 1");

            // ---- ①b 缺 BloodCastleMaxUser（部署件形态）⇒ 原生人数门恒满 code 5，券不扣 ----
            inventory[13].ItemIndex = (ushort)EventEntryLimitProtocol.ClientEntryTicket;
            inventory[13].Serial = 0x0BADF00E;
            inventory[13].Durability = 0f;
            _ = session.Grid.OccupyForSlot(13, 1, 1);
            EventInfoTable.Install(EventInfoTable.Parse("[GameServerInfo]\r\nBloodCastleEvent = 1\r\n"));
            await client.SendAsync([0xC1, 0x05, head, 0x00, 0x0D], cancellation.Token).ConfigureAwait(false);
            byte[] maxZero = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(maxZero[3] == EventEntryLimitProtocol.ClientEntryCodeFull,
                $"event-instance-entry: BloodCastleMaxUser 缺键/0 ⇒ C1 04 C3 05（实得 {Convert.ToHexString(maxZero)}）");
            Assert(!inventory[13].IsEmpty,
                "event-instance-entry: 人数门拒绝必须先于扣券（槽 13 仍持有券）");

            // ---- ② 档 1 高于应进档 0 ⇒ code 4，且券不扣 ----
            EventInfoTable.Install(EventInfoTable.Parse(
                "[GameServerInfo]\r\nBloodCastleEvent = 1\r\nBloodCastleMaxUser = 2\r\n"));
            await client.SendAsync([0xC1, 0x05, head, 0x01, 0x0D], cancellation.Token).ConfigureAwait(false);
            byte[] tierHigh = await ReadEventEntryResultAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(tierHigh[3] == EventEntryLimitProtocol.ClientEntryCodeTierTooHigh,
                $"event-instance-entry: 请求档 1 > 应进档 0 ⇒ C1 04 C3 04（实得 {Convert.ToHexString(tierHigh)}）");
            Assert(!inventory[13].IsEmpty,
                "event-instance-entry: 档位拒绝必须先于扣券（槽 13 仍持有券）");

            Console.WriteLine("INTEGRATION event-instance-entry PASSED: 档 0 → 扣券 → C1 04 C3 00 → Gate 66(map11) "
                + "→ 占位 1 → DS 0xEC/01；档 1 ⇒ code 4 且券不扣");
        }
        finally
        {
            EventInfoTable.Install(shippedEvent);
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static async Task<byte[]> ReadEventEntryResultAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        for (int i = 0; i < 64; i++)
        {
            byte[] frame = await ReadOneClientFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame.Length == 4 && frame[0] == 0xC1 && frame[2] == 0xC3)
            {
                return frame;
            }
        }

        throw new InvalidOperationException("event-client-entry: 连读 64 帧仍没有 C1 04 C3 结果帧 ⇒ 判失败，不当超时放行");
    }

    /// <summary>DS 0xEC/00 的 28B 回程（逐字节同 DS 侧 <c>BuildReadFrame</c>）。</summary>
    private static byte[] BuildEntryReply(int echo, bool found, byte entry)
    {
        byte[] frame = new byte[28];
        frame[0] = 0x38;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), 28);
        frame[5] = 0xF9;
        frame[8] = 0xEC;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), echo);
        frame[16] = (byte)(found ? 1 : 0);
        frame[17] = entry;
        if (!found)
        {
            // 无行支刻意放脏值：验的是 GS「读不读」，不是 DS「写什么」。
            frame[17] = 0xFF;
        }

        return frame;
    }

    /// <summary>
    /// ★ G-29 排期<b>数据生产者</b>端到端（2026-11-02）：ini 里<b>一个 Schedule 都没写</b>，
    /// 控制器仍然建成、等待期仍然精确等于件里的 <c>WarningTime=5</c> 分钟 ——
    /// 这证的是「<c>Data\Event\BloodCastle.dat</c> 经生产路径流到阶段机」，不是台架自己拼的表。
    ///
    /// <para><b>为什么这条必须存在</b>：总账 §一.3 的判据是「实装 ≠ 可达」，而
    /// 「排期槽一律由调用方（配置/台架）注入」正是「判据已就位但无数据生产者 ⇒ 与接线前逐位一致」
    /// 的半成品形态。本台架把 ini 的 <c>Schedule</c> 与 <c>StandLeadMinutes</c> 两行<b>整条删掉</b>，
    /// 若件没接上，控制器就是 null（不建）⇒ 后面全部断言当场红，测不出假绿。</para>
    ///
    /// <para><b>不主张的部分</b>：<c>Family = None</c> 只关掉 <c>Event.dat</c> 运行期开关门，
    /// 不代表血堡在生产上开着（部署件 <c>BloodCastleEvent</c> 缺键 ⇒ 值 0 ⇒ 现网恒 Blank 是对的）；
    /// 真客户端入场、完场奖励施加与 DS <c>0xEC/01</c> 持久提交仍归 G-29 未闭项。</para>
    /// </summary>
    internal static async Task RunBloodCastleFileScheduleTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "bc-file-schedule-" + Guid.NewGuid().ToString("N"));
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

        Assert(BloodCastleEventTable.Current.IsLoaded,
            "★ 前置：宿主装载期必须已经把真件读进 BloodCastleEventTable"
            + "（空表 ⇒ 本台架只是在测「没接上」那一支）");

        // ★ 关键：这份 ini 刻意**不写** Schedule、也**不写** StandLeadMinutes。
        string iniPath = Path.Combine(directory, "GameServer.ini");
        File.WriteAllText(iniPath,
            "[GameServerInfo]\n" +
            $"ServerPort = {port}\n" +
            "DataServerAddress = 127.0.0.1\n" +
            $"DataServerPort = {fakeDs.BoundPort}\n" +
            "JoinServerAddress = 127.0.0.1\n" +
            $"JoinServerPort = {fakeJoin.BoundPort}\n" +
            "EXDataServerAddress = 127.0.0.1\n" +
            $"EXDataServerPort = {fakeEx.BoundPort}\n" +
            "RegisterWithUpstreams = 1\n" +
            "UseTransportCipher = 0\n" +
            "EnableMonsterSimulation = 0\n" +
            "[EventLoop]\nEnabled = 1\nTickIntervalMs = 60000\n" +
            "[EventActivity]\nEnabled = 1\nFamily = None\nDailyEntryLimit = 0\nMaxUsers = 0\n");

        // ★ 2026-11-03 R205：**把调度器挡在注入时刻之外** —— 本台架用「19:54 / 19:55 / 20:00」三个
        //   注入时刻钉「等待期来自件里 WarningTime=5」，而 1s 调度器是用**真实墙钟**求
        //   `TryNextStart` 的：跑在 20:00 之后时它会先把「下一场」解成 22:00（件里 12 个时段），
        //   随后 19:54/19:55 两个注入时刻永远落在「距开 2h」⇒ `Stand` 断言必红。
        //   实测 2026-11-03 20:09 触发过一次（同一份代码 19:4x 跑是绿的）⇒ 间隔放到 60s，
        //   让第一次 tick 晚于本用例的全部注入（`EventLoopTask` 构造时 LastRunMs=now，首拍在 interval 之后）。

        GameServerConfig config = GameServerConfig.Load(iniPath);
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        FakeClient? client = null;
        try
        {
            await Task.Delay(900, cancellation.Token).ConfigureAwait(false);
            Assert(host.EventActivity is not null,
                "★ ini 没有任何排期 ⇒ 控制器仍然建成，只能是件侧排期供的（此处 null ⇒ 生产者没接上）");

            // 真客户端选角：清场出口按角色索引找在线会话，必须走真实 select reply 的索引缓存。
            client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(
                host, client, "bc_file", "BcHero", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(host.TryGetSelectedCharacterIndex(session, out long characterIndex),
                "选角回帧必须写入角色索引（否则收场清场找不到在线对象）");

            // 件里有一场 20:00 开、EventTime=15min；等待期 = 件里 WarningTime=5min。
            DateTime today = DateTime.Now.Date;
            DateTime start = today.AddHours(20);

            // 19:54 ⇒ 距开 6 分钟 > 5 ⇒ 还没进等待期。
            host.TickEventActivityOnce(start.AddMinutes(-6));
            Assert(host.EventActivity!.Phase == EventPhase.Empty,
                $"距开 6min > 件里 WarningTime=5min ⇒ Empty（实得 {host.EventActivity!.Phase}）");

            // 19:55 ⇒ 正好 5 分钟 ⇒ 进 Stand。这一对把「等待期来自件」钉死：
            // 若 standLead 走的是 ini 缺省 0（旧行为），19:55 仍会是 Empty ⇒ 当场红。
            host.TickEventActivityOnce(start.AddMinutes(-5));
            Assert(host.EventActivity!.Phase == EventPhase.Stand,
                "距开正好 5min ⇒ Stand —— 5 只能来自件里的 WarningTime（ini 里没这个键）");
            host.EventActivity!.CommitEntry(characterIndex, session.CharacterName ?? "BcHero");
            Assert(host.EventActivity.OccupantCount == 1, "台架直接提交一人进入占位");

            host.TickEventActivityOnce(start);
            Assert(host.EventActivity!.Phase == EventPhase.Start, "到点 ⇒ Start");

            // 件里 EventTime=15 / CloseTime=4 ⇒ 15..19min 为 Clean；19 分钟后才解下一场。
            host.TickEventActivityOnce(start.AddMinutes(14));
            Assert(host.EventActivity!.Phase == EventPhase.Start, "14min < 件里 EventTime=15 ⇒ 仍在 Start");
            host.TickEventActivityOnce(start.AddMinutes(16));
            Assert(host.EventActivity!.Phase == EventPhase.Clean,
                $"16min ⇒ Clean（CloseTime=4 已消费，实得 {host.EventActivity!.Phase}）");
            byte[] cleanupFrame = await ReadFrameAsync(client.Stream, 14, cancellation.Token).ConfigureAwait(false);
            Assert(Convert.ToHexString(cleanupFrame) == "C10E9B020000000000000000FF00",
                $"收场清场帧 = C1 0E 9B 02 … FF 00（实得 {Convert.ToHexString(cleanupFrame)}）");
            Assert(host.EventActivity.OccupantCount == 0, "Clean 清场后占位归零（在线对象已收到清场帧）");
            host.TickEventActivityOnce(start.AddMinutes(18));
            Assert(host.EventActivity!.Phase == EventPhase.Clean,
                $"18min < 15+4 ⇒ 仍在 Clean（实得 {host.EventActivity!.Phase}）");
            host.TickEventActivityOnce(start.AddMinutes(19));
            Assert(host.EventActivity!.Phase == EventPhase.Empty,
                $"19min ⇒ 离开 Clean 并解出下一场（2:00 距 35min > WarningTime=5 ⇒ Empty，实得 {host.EventActivity!.Phase}）");
        }
        finally
        {
            if (client is not null) { await client.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            try { await hostTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception) { }
        }

        Console.WriteLine("INTEGRATION bloodcastle-file-schedule PASSED: "
            + "ini 无排期 ⇒ 件供 12 场 + WarningTime=5min ⇒ Empty/Stand/Start/Clean 全部按件推进；"
            + "Clean 逐人清场 14B 真客户端收到");
    }
}

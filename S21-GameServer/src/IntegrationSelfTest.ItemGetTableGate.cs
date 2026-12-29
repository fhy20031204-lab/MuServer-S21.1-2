using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// 0x22 拾取链的 <b>S21 表依赖拒因</b>端到端用例（2026-11-01 R167）。
///
/// <para><b>为什么要有这一套</b>：R163/R164 落的两道表门（`IsEventItem` / `IsMuunItem·Util` /
/// `QuestObjectiveItemCount` / `Duplicate ring`）此前只有自检的纯函数断言 —— 纯函数绿 ≠ 生产可达。
/// 本用例走真 TCP，把地面物品**直接注入地面容器**（绕开 0x23 落地门，避免用落地链的拒绝掩盖拾取链的判据），
/// 再用 0x22 打一枪，用回帧 <c>[3]</c> 判「拒 / 过」。</para>
///
/// <para><b>判据</b>：回帧 <c>[3] == GetReplyFull(0xFF)</c> = 拒（`GetReplyFull` 同时是「背包满/早期拒绝」的共用值，
/// 所以本用例必须配一条**同夹具的对照过**：普通件 7 必须 <c>!= 0xFF</c>。否则「恒拒」也能骗绿）。</para>
///
/// <para><b>为什么只测 IsEventItem 一档</b>：部署态 `Item.xml` 里 <c>KindB==12 ∧ KindA∈{0,67}</c> 的行
/// 实测为 <b>0 条</b>（2026-11-01 现扫）⇒ 那道 muun 兜底支在部署数据上不可达，只能由自检的合成件覆盖；
/// muun 表命中支需要 MuunInfo 里登记的**物品**索引，本用例不猜。事件装备 <c>KindB==11</c> 有真行（128 =
/// `Temple Guard Sword [S]`）⇒ 用它。</para>
/// </summary>
internal static partial class IntegrationSelfTest
{
    internal static async Task RunItemGetTableGateRejectTestAsync()
    {
        string directory = Path.Combine(
            Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = port,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.BoundPort,
            // 同「部署态物品表」用例：候选① 必须缺（目录刻意不建），落到二进制同侧的部署件。
            ItemDataPath = Path.Combine(directory, "absent", "Data", "Item", "Item.xml"),
            EffectDataPath = Path.Combine(directory, "absent", "Data", "Effect.txt"),
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 200,
            UseTransportCipher = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        _ = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);

        await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
        byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
        ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
        await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token)
            .ConfigureAwait(false);
        byte[] loginReply = await ReadFrameAsync(
            client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
        Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess,
            "table-gate: login accepted before the 0x22 table-gate case");

        byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
        await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
        byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
        // 背包槽 0 带一件**普通**件（7 = Bolt），保证选角链本身不引入事件/muun 语义。
        await fakeDs.SendCharacterSelectAsync(
            selReq, cancellation.Token, inventoryItemIndex: 7).ConfigureAwait(false);
        await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token)
            .ConfigureAwait(false);
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

        MapGroundItems ground = host.GroundFor(3);

        // ---- ① 事件装备（KindB==11）在地面 ⇒ 0x22 必须拒（IsEventItem）----
        MapGroundItems.GroundItemReject reject = MapGroundItems.GroundItemReject.None;
        ItemSlot eventRecord = ItemSlot.CreateCleared();
        eventRecord.ItemIndex = EventItemIndex;
        int eventSlot = ground.TryInsert(
            eventRecord, x: 0, y: 0, ownerIndex: -1,
            nowMs: (uint)Environment.TickCount64, expireSeconds: 120, publicLoot: true);
        Assert(eventSlot == 0, $"table-gate: fixture lands the event item in ground slot 0 (got {eventSlot})");
        ground.Tick((uint)Environment.TickCount64 + 1);   // 落地 → PLAYING
        Assert(ground.Meta(0).State == MapGroundItems.StatePlaying,
            "table-gate: injected ground item reached PLAYING so CheckItemGive cannot be the reject reason");

        byte[] eventPick = await PickUpGroundAsync(client, 0, cancellation.Token).ConfigureAwait(false);
        Assert(eventPick[3] == ItemFamilyProtocol.GetReplyFull,
            $"table-gate: KindB==11 event item must be rejected by the 0x22 table gate " +
            $"(got [3]=0x{eventPick[3]:X2} ⇒ 非 0xFF 说明 IsEventItem 没生效)");
        Assert(reject == MapGroundItems.GroundItemReject.None, "table-gate: placeholder keeps the enum referenced");

        // ---- ② 对照：普通件必须能捡（同夹具、同位置）----
        ItemSlot plainRecord = ItemSlot.CreateCleared();
        plainRecord.ItemIndex = PlainItemIndex;
        int plainSlot = ground.TryInsert(
            plainRecord, x: 0, y: 0, ownerIndex: -1,
            nowMs: (uint)Environment.TickCount64, expireSeconds: 120, publicLoot: true);
        Assert(plainSlot > 0, $"table-gate: control item must land in a fresh slot (got {plainSlot})");
        ground.Tick((uint)Environment.TickCount64 + 2);
        byte[] plainPick = await PickUpGroundAsync(client, plainSlot, cancellation.Token).ConfigureAwait(false);
        Assert(plainPick[3] != ItemFamilyProtocol.GetReplyFull,
            $"table-gate: control item {PlainItemIndex} must still be pickable (got 0xFF ⇒ 拒因不是表门，夹具/链路有问题)");
    }

    /// <summary>部署态 <c>Item.xml</c> 中 <c>KindB==11</c> 的真行（`Temple Guard Sword [S]`，1×4）。</summary>
    private const int EventItemIndex = 128;

    /// <summary>普通 1×1 件（`Bolt`），用作「同夹具必须能捡」的对照。</summary>
    private const int PlainItemIndex = 7;

    /// <summary>
    /// <see cref="QuestObjectiveItemCount"/> 的端到端（原生 <c>sub_140395E60</c> L262-305，R169）。
    ///
    /// <para><b>夹具构造</b>：选角后直接改会话态 ——
    /// <c>session.QuestState[0] = 1</c>（任务 0 状态 = 1，2 bit 字段）+
    /// <c>session.Inventory[0].ItemIndex = 7191</c>（占有目标件，数量 1 已达 <c>Quantity</c>）。
    /// 部署件 `QuestObjective.txt` 里 <c>Number=0 / Type=1 / Index=7191 / Qty=1 / Level=0 /
    /// RequireIndex=0 / RequireState=1 / 职业列 1,1,1,0,0,1</c> ⇒ 恰好命中这条门。</para>
    ///
    /// <para><b>判据</b>：地面再放一件 7191 ⇒ 0x22 必须拒；对照 = 地面放 7192
    /// （其行 <c>RequireIndex=1</c>，而任务 1 状态为 0）⇒ 必须放行。</para>
    /// </summary>
    internal static async Task RunItemGetQuestObjectiveRejectTestAsync()
    {
        string directory = Path.Combine(
            Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = port,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.BoundPort,
            ItemDataPath = Path.Combine(directory, "absent", "Data", "Item", "Item.xml"),
            EffectDataPath = Path.Combine(directory, "absent", "Data", "Effect.txt"),
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 200,
            UseTransportCipher = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        _ = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
        await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
        byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
        ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
        await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token)
            .ConfigureAwait(false);
        _ = await ReadFrameAsync(
            client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

        byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
        await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
        int sessionId = (int)clientIndex;
        byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
        await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token, inventoryItemIndex: 7)
            .ConfigureAwait(false);
        await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token)
            .ConfigureAwait(false);
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

        ClientSession session = await WaitForSessionAsync(host, sessionId, _ => true, cancellation.Token)
            .ConfigureAwait(false);

        // 夹具：任务 0 状态 = 1（2 bit 字段第 0 位）＋ 占有目标件 7191（Quantity=1 已满足）。
        session.QuestState = new byte[50];
        session.QuestState[0] = 1;
        Assert(session.Inventory is { Length: > 0 }, "quest-gate: session inventory must be modelled after select");
        session.Inventory![0].ItemIndex = (ushort)ObjectiveItemIndex;

        MapGroundItems ground = host.GroundFor(3);
        ItemSlot objectiveRecord = ItemSlot.CreateCleared();
        objectiveRecord.ItemIndex = (ushort)ObjectiveItemIndex;
        int objectiveSlot = ground.TryInsert(
            objectiveRecord, x: 0, y: 0, ownerIndex: -1,
            nowMs: (uint)Environment.TickCount64, expireSeconds: 120, publicLoot: true);
        Assert(objectiveSlot >= 0, "quest-gate: objective item lands on the ground");
        ground.Tick((uint)Environment.TickCount64 + 1);
        byte[] objectivePick = await PickUpGroundAsync(client, objectiveSlot, cancellation.Token)
            .ConfigureAwait(false);
        Assert(objectivePick[3] == ItemFamilyProtocol.GetReplyFull,
            $"quest-gate: owning Quantity(1)×7191 with quest 0 state 1 must reject the pickup " +
            $"(got [3]=0x{objectivePick[3]:X2})");

        // 对照：7192 的行 RequireIndex=1，而任务 1 状态仍 0 ⇒ 该行不成立 ⇒ 可捡。
        ItemSlot otherRecord = ItemSlot.CreateCleared();
        otherRecord.ItemIndex = (ushort)ControlObjectiveItemIndex;
        int otherSlot = ground.TryInsert(
            otherRecord, x: 0, y: 0, ownerIndex: -1,
            nowMs: (uint)Environment.TickCount64, expireSeconds: 120, publicLoot: true);
        Assert(otherSlot >= 0, "quest-gate: control objective item lands on the ground");
        ground.Tick((uint)Environment.TickCount64 + 2);
        byte[] otherPick = await PickUpGroundAsync(client, otherSlot, cancellation.Token).ConfigureAwait(false);
        Assert(otherPick[3] != ItemFamilyProtocol.GetReplyFull,
            $"quest-gate: 7192 belongs to quest 1 (state 0) so it must stay pickable " +
            $"(got 0xFF ⇒ 拒因不是这条门)");
    }

    /// <summary>任务 0 的目标件（`QuestObjective.txt`：Type=1 · Index=7191 · Qty=1 · RequireIndex=0 · RequireState=1）。</summary>
    private const int ObjectiveItemIndex = 7191;

    /// <summary>对照件（同表 Type=1 · Index=7192 · RequireIndex=1）—— 任务 1 状态为 0，不该被挡。</summary>
    private const int ControlObjectiveItemIndex = 7192;

    /// <summary>0x22 拾取一发并读回 22B 回帧（标记 <c>C3 16 95</c>）。</summary>
    private static async Task<byte[]> PickUpGroundAsync(
        FakeClient client, int groundIndex, CancellationToken cancellationToken)
    {
        byte[] request =
        [
            0xC1, 0x05, 0x22, (byte)(groundIndex >> 8), (byte)groundIndex,
        ];
        await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ReadFrameByMarkerAsync(
            client.Stream, 0xC3, 0x16, ItemFamilyProtocol.GetReplyLength, cancellationToken)
            .ConfigureAwait(false);
    }
}

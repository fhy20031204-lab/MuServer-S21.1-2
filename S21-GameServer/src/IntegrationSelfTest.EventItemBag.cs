using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunEventItemBagTestAsync()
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
            EnableMonsterSimulation = false, MoneyAmountDropRates = [100, 100, 100, 100],
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false,
            // ★ G-37：发奖 outbox 与角色存档 outbox 同根 ⇒ 必须留在本用例的临时目录里，
            //   否则缺省值会把件写进构建输出目录（污染仓）。
            PendingSaveDirectory = Path.Combine(directory, "outbox"),
        };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        EventItemBagTable previousTable = EventItemBagTable.Current;
        int[] deterministicRolls = Enumerable.Range(0, 3)
            .SelectMany(_ => new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 }).ToArray();
        await using var host = new GameServerHost(config, options, log)
        { EventBagRandom = new ScriptedBagRandom(deterministicRolls, fallback: 0) };
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            EventItemBagTable fixture = EventItemBagTable.ParseManager(["999 * * 1999 *", "end"]);
            Assert(fixture.TryGetManager(999, out EventBagManagerRecord record) && record.MonsterClass == 1999,
                "event-bag: manager fixture registers monster class 1999");
            record.Bag = new EventItemBag
            {
                ItemDropCount = 3, ItemDropRate = 100,
                Items = [new EventItemBagItem(0, 0, 1, 1, 17, 100, 100, 100, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0)],
            };
            string itemPath = Path.Combine(AppContext.BaseDirectory, "Data", "Item", "Item.xml");
            Assert(File.Exists(itemPath), "event-bag: deployed Item.xml exists for item validation");
            ItemTable itemTable = ItemTable.Load(itemPath, null);
            Assert(itemTable.Find(0) is { ItemGroup: 1 }, "event-bag: item 0 exists in Item.xml and is an ordinary group-1 item");
            EventItemBagTable.Install(fixture);

            await using var client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "bag_test", "BagHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject entity = host.ResolveUserObject(session)!;
            CharacterAttributes attrs = session.Attributes!;
            int map = attrs.MapNumber;
            int legal = Enumerable.Range(0, 65536).First(i =>
                MapCollisionTables.IsItemDropAllowed(map, i % 256, i / 256)
                && MapCollisionTables.IsWalkable(map, i % 256, i / 256));
            attrs.PositionX = legal % 256; attrs.PositionY = legal / 256;
            attrs.Level = 100; attrs.Experience = 0;
            Assert(GameObjectPartyTable.TryCreate(session.Id, out int rewardParty), "event-bag: contributor has a real party roster");
            entity.TrySet("PartyNumber", rewardParty);
            MapGroundItems ground = host.GroundFor(map);
            int InitialBagGroundCount() => Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive && ground.Record(i).ItemIndex == 0);
            int ordinaryBefore = (int)host.MonsterItemDropsRequested;
            var definition = new MonsterDefinition(1999, 100, 100, 0, 10,
                new Dictionary<string, int> { ["MoneyRate"] = 0, ["ItemRate"] = 0 });
            MonsterKilled Death(int generation)
            {
                var player = new MonsterPlayer(session.Id, session, map, attrs.PositionX, attrs.PositionY,
                    0, true, PveStats.Capture(entity));
                return new MonsterKilled(19998, generation, map, attrs.PositionX, attrs.PositionY,
                    definition.Class, definition, [new(player, 100, Environment.TickCount64)]);
            }

            host.SettleMonsterDeath(Death(1));
            byte[] first = await ReadBagRequestAsync(fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(first.Length == 80 && first[0] == 0x38 && first[8] == 7 && first[9] == 0,
                "event-bag: first item is an 80-byte DEVS 07/00 create");
            Assert(first[74] == EventItemBagRoll.MonsterBagDropType,
                $"event-bag: native monster-bag DropType 15 (got {first[74]})");
            void CheckRolledFields(byte[] request, string nth)
            {
                int item = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(36, 2));
                Assert(item == 0 && request[38] == 1 && request[39] == 17 && request[40] == 1
                    && request[41] == 1 && request[42] == 1 && BitCount(request[43]) == 2,
                    $"event-bag: {nth} item has item0/lvl1/dur17/skill1/luck1/option1 and two excellent bits " +
                    $"(item={item},lvl={request[38]},dur={request[39]},skill={request[40]},luck={request[41]},opt={request[42]},exc={request[43]:X2})");
                Assert(BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(44, 2)) == session.Id,
                    $"event-bag: {nth} item carries contributor as ground owner");
            }
            CheckRolledFields(first, "first");
            Assert(host.EventBagItemsRequested == 1, "event-bag: only the first serial request is sent initially");

            byte[] badReply = SelfTestItemSerial.BuildDsReply(first, 0xBA600001);
            badReply[24] ^= 1; // stale connection token
            await fakeDs.SendRawReplyAsync(badReply, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(InitialBagGroundCount() == 0 && host.EventBagItemsRequested == 1,
                "event-bag: wrong return token neither lands an item nor advances the batch");

            byte[] reply1 = SelfTestItemSerial.BuildDsReply(first, 0xBA600001);
            await fakeDs.SendRawReplyAsync(reply1, cancellation.Token).ConfigureAwait(false);
            await WaitForBagStateAsync(() => host.EventBagItemsRequested == 2, cancellation.Token).ConfigureAwait(false);
            byte[] second = await ReadBagRequestAsync(fakeDs, cancellation.Token).ConfigureAwait(false);
            CheckRolledFields(second, "second");
            Assert(InitialBagGroundCount() == 1, "event-bag: correct first response lands exactly one item");

            // A replay from completed serial 1 must not consume or advance serial 2.
            await fakeDs.SendRawReplyAsync(reply1, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(InitialBagGroundCount() == 1 && host.EventBagItemsRequested == 2,
                "event-bag: replay of the prior serial cannot fulfill the next queued create");

            byte[] reply2 = SelfTestItemSerial.BuildDsReply(second, 0xBA600002);
            await fakeDs.SendRawReplyAsync(reply2, cancellation.Token).ConfigureAwait(false);
            await WaitForBagStateAsync(() => host.EventBagItemsRequested == 3, cancellation.Token).ConfigureAwait(false);
            byte[] third = await ReadBagRequestAsync(fakeDs, cancellation.Token).ConfigureAwait(false);
            CheckRolledFields(third, "third");
            byte[] reply3 = SelfTestItemSerial.BuildDsReply(third, 0xBA600003);
            await fakeDs.SendRawReplyAsync(reply3, cancellation.Token).ConfigureAwait(false);
            await WaitForBagStateAsync(() => InitialBagGroundCount() == 3, cancellation.Token).ConfigureAwait(false);
            Assert(InitialBagGroundCount() == 3 && host.EventBagItemsRequested == 3,
                "event-bag: three items land serially after three verified responses");
            host.SettleMonsterDeath(Death(1));
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(InitialBagGroundCount() == 3 && host.EventBagItemsRequested == 3,
                "event-bag: duplicate death generation does not issue another reward");
            Assert(host.MonsterItemDropsRequested == ordinaryBefore,
                "event-bag: event bag route does not increment ordinary monster-drop requests");

            // Rate miss is the native ground-Zen fallback and suppresses ordinary item drops.
            record.Bag = new EventItemBag { ItemDropCount = 1, ItemDropRate = 0, DropZen = 123 };
            long moneyBefore = attrs.Money;
            int goldBefore = Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            host.SettleMonsterDeath(Death(2));
            await WaitForBagStateAsync(() => host.EventBagZenGranted >= 123, cancellation.Token).ConfigureAwait(false);
            int goldAfter = Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            Assert(goldAfter == goldBefore + 1 && attrs.Money == moneyBefore
                && host.MonsterItemDropsRequested == ordinaryBefore,
                "event-bag: rate miss inserts ground Zen 123, leaves character money unchanged, and suppresses ordinary drop");
            int goldSlot = Enumerable.Range(0, MapGroundItems.SlotCount).First(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            Assert(ground.Record(goldSlot).GetSingle(132) == 123f && ground.Record(goldSlot).GetSingle(136) == 123f,
                "event-bag: ground gold record carries the requested Zen amount");

            long rejectedBefore = host.EventBagUnrepresentable;
            record.Bag = new EventItemBag { HasExtendedConfiguration = true, ItemDropCount = 1, ItemDropRate = 100,
                Items = [new EventItemBagItem(0, 0, 1, 1, 17, 100, 100, 100, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0)] };
            host.SettleMonsterDeath(Death(3));
            await WaitForBagStateAsync(() => host.EventBagUnrepresentable > rejectedBefore, cancellation.Token).ConfigureAwait(false);
            Assert(host.EventBagUnrepresentable == rejectedBefore + 1
                && host.EventBagItemsRequested == 3 && host.MonsterItemDropsRequested == ordinaryBefore,
                "event-bag: Ex-only schema is explicitly rejected and never emitted as a classic item");

            // ---- Ex（BagConfigEx）支：逐 Config 各产一份 + DropType 20 + RUUD + 地面金币 ----
            // 换成全 0 的确定骰：上面那组 [0×12,1] 循环已被前几轮消耗掉一部分，
            // 用它会让本段的抽取序不可复算。
            host.EventBagRandom = new ScriptedBagRandom([], fallback: 0);
            static EventBagExDropInfo ExInfo(int index, int section, int rate = 10000, int money = 0,
                EventBagExRuud[]? ruud = null, EventBagExItem[]? items = null)
                => new(index, section, rate, money, 0, 0, 0, 0, [1, 1, 1, 1],
                    [.. Enumerable.Repeat(1, 16)], ruud ?? [], [], items ?? []);
            record.Bag = new EventItemBag
            {
                ExConfigs =
                [
                    // Config0：物品支（Option* 全 −1 ⇒ 不掷骰、保留预置值）
                    new(0, 10000, 0, [ExInfo(0, 6, items: [new EventBagExItem(6, 0, 0, 0, 17,
                        -1, -1, -1, -1, -1, -1, -1, 0, 0, 0)])]),
                    // Config1：RUUD 支（闭区间 40..40 ⇒ 恒 40）
                    new(1, 10000, 0, [ExInfo(1, 5, ruud: [new EventBagExRuud(5, 40, 40)])]),
                    // Config2：三 vector 全空 ⇒ MoneyAmount 走地面金币
                    new(2, 10000, 0, [ExInfo(2, 7, money: 777)]),
                    // Config3：DropRate 0 ⇒ 整条不产出（原版 LABEL_169 直接跳下一条）
                    new(3, 0, 0, [ExInfo(3, 8, money: 5000)]),
                ],
            };
            long ruudBefore = attrs.RuudMoney;
            long zenBefore = host.EventBagZenGranted;
            int exGoldBefore = Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            host.SettleMonsterDeath(Death(4));
            await WaitForBagStateAsync(() => host.EventBagExRuudGranted >= 40, cancellation.Token).ConfigureAwait(false);

            byte[] exRequest = await ReadBagRequestAsync(fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(exRequest.Length == 80 && exRequest[0] == 0x38 && exRequest[8] == 7,
                "event-bag-ex: 物品支发出 80B DEVS 07/00 建物请求");
            Assert(exRequest[74] == EventItemBagExRoll.MonsterBagExDropType,
                $"event-bag-ex: DropType = 20（sub_140386AB0:718 末参；实得 {exRequest[74]}）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(exRequest.AsSpan(36, 2)) == 0
                && exRequest[38] == 0 && exRequest[39] == 17 && exRequest[40] == 0 && exRequest[43] == 0,
                "event-bag-ex: Option* 全 −1 ⇒ 保留预置值（物品 0 / 等级 0 / 耐久 17 / 无技能无卓越）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(exRequest.AsSpan(44, 2)) == session.Id,
                "event-bag-ex: 地面归属仍是击杀贡献者");

            byte[] ruudFrame = await ReadFrameAsync(client.Stream, 16, cancellation.Token).ConfigureAwait(false);
            Assert(ruudFrame[0] == 0xC1 && ruudFrame[1] == 0x10 && ruudFrame[2] == 0xD0 && ruudFrame[3] == 0xF1,
                $"event-bag-ex: RUUD 通知帧头 C1 10 D0 F1（实得 {ruudFrame[0]:X2} {ruudFrame[1]:X2} {ruudFrame[2]:X2} {ruudFrame[3]:X2}）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(ruudFrame.AsSpan(4, 4)) == (int)(ruudBefore + 40)
                && BinaryPrimitives.ReadInt32LittleEndian(ruudFrame.AsSpan(8, 4)) == 40 && ruudFrame[12] == 0x01,
                "event-bag-ex: RUUD 帧 [4..7]=变更后总额、[8..11]=本次增量 40、[12]=01");
            Assert(attrs.RuudMoney == ruudBefore + 40 && host.EventBagExRuudGranted == 40,
                $"event-bag-ex: 钱包 obj+224 记 40（{ruudBefore} → {attrs.RuudMoney}）");

            int exGoldAfter = Enumerable.Range(0, MapGroundItems.SlotCount).Count(i =>
                ground.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive
                && ground.Record(i).ItemIndex == ItemFamilyProtocol.GoldBagItemIndex);
            Assert(exGoldAfter == exGoldBefore + 1 && host.EventBagZenGranted == zenBefore + 777,
                $"event-bag-ex: Config2 的 MoneyAmount 777 落成一份地面金币（实得增量 {host.EventBagZenGranted - zenBefore}）");
            Assert(host.EventBagZenGranted == zenBefore + 777 && host.MonsterItemDropsRequested == ordinaryBefore,
                "event-bag-ex: DropRate 0 的 Config3 不产出（5000 未落地面），且普通掉落仍被抑制");
            Assert(host.EventBagItemsRequested == 4,
                $"event-bag-ex: 一次击杀只有物品支那一份进序列号队列（实得 {host.EventBagItemsRequested}）");
            await fakeDs.SendRawReplyAsync(SelfTestItemSerial.BuildDsReply(exRequest, 0xBA600010), cancellation.Token)
                .ConfigureAwait(false);
            await WaitForBagStateAsync(() => InitialBagGroundCount() == 4, cancellation.Token).ConfigureAwait(false);
            Assert(InitialBagGroundCount() == 4, "event-bag-ex: 校验通过的回包让 Ex 物品真的落地");

            // 不可表征面：时限物品（Attribute = 秒数）显式拒收，不降级成普通物品。
            long exRejectedBefore = host.EventBagUnrepresentable;
            record.Bag = new EventItemBag
            {
                ExConfigs =
                [
                    new(0, 10000, 0, [ExInfo(0, 6, items: [new EventBagExItem(6, 0, 0, 0, 1,
                        -1, -1, -1, -1, -1, -1, -1, 3600, 0, 0)])]),
                ],
            };
            host.SettleMonsterDeath(Death(5));
            await WaitForBagStateAsync(() => host.EventBagUnrepresentable > exRejectedBefore, cancellation.Token)
                .ConfigureAwait(false);
            Assert(host.EventBagUnrepresentable == exRejectedBefore + 1 && host.EventBagItemsRequested == 4,
                "event-bag-ex: 时限面拒收并计数，不发出任何建物请求");

            // 单批序列号容量（64）是**本方工程约束**（原版无上限）：第 65 条 Config 起记溢出并跳过，
            // 已准入的 64 件整批进队、仍只有第一件上线。
            long overflowBefore = host.EventBagExBatchOverflow;
            long requestedBefore = host.EventBagItemsRequested;
            record.Bag = new EventItemBag
            {
                ExConfigs =
                [
                    .. Enumerable.Range(0, 65).Select(i => new EventBagExConfig(i, 10000, 0,
                        [ExInfo(i, 6, items: [new EventBagExItem(6, 0, 0, 0, 1, -1, -1, -1, -1, -1, -1, -1, 0, 0, 0)])])),
                ],
            };
            host.SettleMonsterDeath(Death(6));
            await WaitForBagStateAsync(() => host.EventBagExBatchOverflow > overflowBefore, cancellation.Token)
                .ConfigureAwait(false);
            Assert(host.EventBagExBatchOverflow == overflowBefore + 1
                && host.EventBagItemsRequested == requestedBefore + 1,
                $"event-bag-ex: 65 条 Config 触发单批容量门（溢出 {host.EventBagExBatchOverflow - overflowBefore} 次），" +
                $"已准入的 64 件只有第一件上线（请求数 +{host.EventBagItemsRequested - requestedBefore}）");

            // ---- ★ G-37（对比册 N4）：单批容量拒收 ⇒ 落持久 outbox ⇒ 容量释放后按会话身份重放 ----
            // 此刻会话队列里还压着 63 件（1 件在途），经典支这一批 1 件必然被整批拒收 ——
            // 而拒收点在建队之前 ⇒ 一件都没上线 ⇒ outbox 重放仍是 at-most-once。
            int requestedBeforeOutbox = (int)host.EventBagItemsRequested;
            Assert(host.RewardOutboxRetained == 0 && host.RewardOutboxPendingCount == 0,
                "G-37: 已受理的批次不进 outbox（只有确定没上线的才登记）");
            record.Bag = new EventItemBag
            {
                ItemDropCount = 1, ItemDropRate = 100,
                Items = [new EventItemBagItem(0, 0, 1, 1, 17, 100, 100, 100, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0)],
            };
            // 换成开局那副已证能出货的确定骰（Ex 阶段换成了全 0 骰，池抽取序不可复算）。
            host.EventBagRandom = new ScriptedBagRandom(deterministicRolls, fallback: 0);
            host.SettleMonsterDeath(Death(7));
            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            Assert(host.EventBagItemsRequested == requestedBeforeOutbox,
                "G-37: 队列满 ⇒ 这一批一件都没上线（原先这条腿只留一行 Warn 就丢）");
            Assert(host.RewardOutboxRetained == 1 && host.RewardOutboxPendingCount == 1,
                $"G-37: 拒收批次落进持久 outbox（retained={host.RewardOutboxRetained} pending={host.RewardOutboxPendingCount}）");
            string outbox = host.RewardOutboxDirectory;
            string[] pendingFiles = Directory.GetFiles(outbox, "*.json");
            Assert(pendingFiles.Length == 1, $"G-37: outbox 目录里正好一个件（实得 {pendingFiles.Length}）");
            RetainedRewardBatch? persisted = RewardOutboxStore.Decode(File.ReadAllBytes(pendingFiles[0]));
            Assert(persisted is { Drops.Length: 1 } && persisted.Account == "bag_test"
                && persisted.Name == "BagHero" && persisted.SessionId == session.Id
                && persisted.SessionToken == session.SessionToken
                && persisted.Drops[0].DropType == EventItemBagRoll.MonsterBagDropType
                && persisted.Drops[0].Owner == session.Id && persisted.BagIndex == 999,
                "G-37: 件里就是那一份未上线的奖励（账号/角色/会话/袋号/DropType 全带）");

            host.TickGroundItems((uint)Environment.TickCount64);
            Assert(host.RewardOutboxPendingCount == 1
                && host.EventBagItemsRequested == requestedBeforeOutbox,
                "G-37: 容量没空 ⇒ 重放被拒，件留在 outbox 等下一拍（既不丢也不越权挤进队列）");

            // 将 64 件逐件回包 ⇒ 队列腾空 ⇒ outbox 那 1 件补上线。
            // 单批序列号是**单飞 FIFO** ⇒ 重放帧只会在 64 件之后出现（受理 ≠ 上线：
            // 中途容量一空出来就被塞进队尾，但仍在 64 件之后才轮到发）。
            byte[]? replayed = null;
            int exCleared = 0;
            for (int step = 0; step < 70 && (exCleared < 64 || replayed is null); step++)
            {
                byte[] request = await ReadBagRequestAsync(fakeDs, cancellation.Token).ConfigureAwait(false);
                await fakeDs.SendRawReplyAsync(SelfTestItemSerial.BuildDsReply(request,
                    0x0CC0_0000 + (uint)step), cancellation.Token).ConfigureAwait(false);
                if (request[74] == EventItemBagRoll.MonsterBagDropType) { replayed = request; }
                else
                {
                    Assert(request[74] == EventItemBagExRoll.MonsterBagExDropType,
                        $"G-37: 队列里只应有 DropType 15/20（实得 {request[74]}）");
                    exCleared++;
                }
                host.TickGroundItems((uint)Environment.TickCount64);
                await Task.Delay(20, cancellation.Token).ConfigureAwait(false);
            }

            Assert(replayed is not null, "G-37: outbox 批次最终被重放上线");
            Assert(exCleared == 64, $"G-37: 64 件 Ex 全部走完才轮到重放（实得 {exCleared}）");
            byte[] replayFrame = replayed!;
            Assert(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
                    replayFrame.AsSpan(36, 2)) == 0 && replayFrame[74] == EventItemBagRoll.MonsterBagDropType
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(replayFrame.AsSpan(44, 2)) == session.Id,
                "G-37: 重放帧仍是同一份奖励（物品 0 / DropType 15 / 归属同一会话）");
            Assert(host.RewardOutboxReplayed == 1 && host.RewardOutboxPendingCount == 0
                && !File.Exists(pendingFiles[0]),
                $"G-37: 重放提交后摘镜像 + 删件（replayed={host.RewardOutboxReplayed} pending={host.RewardOutboxPendingCount}）");
            Assert(host.EventBagItemsRequested == requestedBeforeOutbox + 64,
                $"G-37: 64 件队列 + 1 件重放 = 64 次新上线请求（实得 {host.EventBagItemsRequested - requestedBeforeOutbox}）");
            Assert(Directory.GetFiles(outbox, "*.json").Length == 0
                && Directory.GetFiles(outbox, "*.expired").Length == 0,
                "G-37: 正常收敛后 outbox 目录既无待发件也无隔离件");

            byte[]? extra = await fakeDs.TryReadDevsRequestWithinAsync(7, 0,
                TimeSpan.FromMilliseconds(300), cancellation.Token).ConfigureAwait(false);
            Assert(extra is null, "G-37: 提交后不再有第二条腿（同一批次不二次投递）");

            // 跨进程腿：上一个进程留下的件按异主隔离，不自动重放（同角色存档 outbox 的处置）。
            RewardOutboxStore.Write(outbox, "foreign.json", new RetainedRewardBatch(session.Id,
                session.SessionToken, "bag_test", "BagHero", DateTime.UtcNow, Guid.NewGuid(), 999,
                [new ItemSerialProtocol.Drop(0, 1, 1, 1, 1, 2, map, attrs.PositionX, attrs.PositionY,
                    session.Id, EventItemBagRoll.MonsterBagDropType, 17)]));
            int requestedAfterReplay = (int)host.EventBagItemsRequested;
            Assert(host.LoadRetainedRewardBatches() == 0 && host.RewardOutboxQuarantined == 1
                && !File.Exists(Path.Combine(outbox, "foreign.json"))
                && File.Exists(Path.Combine(outbox, "foreign.json.expired")),
                $"G-37: 异主件就地改名 .expired 并计隔离（quarantined={host.RewardOutboxQuarantined}）");
            host.TickGroundItems((uint)Environment.TickCount64);
            Assert(host.RewardOutboxPendingCount == 0 && host.EventBagItemsRequested == requestedAfterReplay,
                "G-37: 隔离不产生任何 DS 请求，也不留在待发镜像里");
            Assert(host.RewardOutboxLost == 0, "G-37: 本用例没触到 outbox 容量上限");

            GameObjectPartyTable.RemoveParty(rewardParty);
            Console.WriteLine("INTEGRATION event-item-bag PASSED: DropType 15, verified serial batch, Zen fallback, "
                + "Ex rejection, Ex per-Config rewards (DropType 20 / RUUD D0F1 / MoneyAmount Zen), "
                + "Ex batch-capacity gate, G-37 durable reward outbox (refuse→retain→replay-once, foreign owner quarantined)");
        }
        finally
        {
            cancellation.Cancel();
            try { await hostTask.ConfigureAwait(false); }
            finally { EventItemBagTable.Install(previousTable); }
        }
    }

    private static int BitCount(byte value) => System.Numerics.BitOperations.PopCount((uint)value);

    private static async Task<byte[]> ReadBagRequestAsync(FakeDataServer fakeDs, CancellationToken cancellationToken)
    {
        // Character selection also emits DS queries (including periodic-item state).
        // Select the create reply family instead of treating the next unrelated frame as 07.
        return await fakeDs.TryReadDevsRequestWithinAsync(0x07, 0,
            TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("event-bag: no DS 07/00 create within timeout");
    }

    private static async Task WaitForBagStateAsync(Func<bool> predicate, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (predicate()) { return; }
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        Assert(predicate(), "event-bag: bounded wait for async reward state");
    }
}

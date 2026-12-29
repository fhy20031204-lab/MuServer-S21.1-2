using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ R-A02 定向双线程测试（总账「二、当前剩余缺口」对修锁序的验收要求）。
    ///
    /// <para><b>撞的是哪条环</b>：锁序不变式 <c>Lua 执行门 → 会话动作锁</c> 单向
    /// （<see cref="ClientSession.ActionSync"/> 文档、手册 §四 并发边界）。修复前
    /// 「怪→玩家」（<c>ApplyMonsterAttack</c>）与「技能→玩家」（<c>ExecuteSkillAttackCore</c>）
    /// 把整段落伤罩在受害者的 <c>ActionSync</c> 里，而死亡链的 <c>OnUserDie</c> 就在锁内进 Lua 门 ⇒ 与脚本侧
    /// <c>CGItemDropRecv → HandleItemDrop → lock (session.ActionSync)</c> 的「持门等会话锁」构成 ABBA。</para>
    ///
    /// <para><b>两条腿</b>：① 注入腿走<b>生产脚本路的真身</b> —— 在 <c>host.Lua.Gate.Run</c> 内
    /// 直调 <c>LuaCalcHostApi.InjectItemDrop</c>（= Lua <c>CGItemDropRecv</c> 的绑定入口），带一件
    /// 真物品（背包槽 12 = 部署 Item.xml 的 4096 青铜甲 2×2），于是「持 Lua 门 ⇒ 等会话动作锁」
    /// 这条等待是<b>生产代码</b>产生的（旧台架是自己 <c>lock</c> 一下做同序<b>模型</b>）；
    /// ② 生产腿走真实客户端 0x19 帧 ⇒ <c>HandleSkillAttack</c> ⇒ 致死技能 ⇒ 死亡链。
    /// 旧写法下 ② 持着受害者会话锁去要门，而门被 ① 占着 ⇒ 双双卡死；本轮改为
    /// 「锁外问钩子 → 锁内纯写 → 锁外通知」，两腿只互相排队，不成环。</para>
    ///
    /// <para><b>判据</b>：<see cref="LuaExecutionGate.EnterProbe"/> 在申请门的瞬间用
    /// <see cref="Monitor.IsEntered(object)"/>（按<b>当前线程</b>的持有权判定）查两张会话锁，
    /// 命中即违例 ⇒ 这条是确定性的，不靠时序碰运气；同时整轮必须在限时内跑完 ⇒ 那条是死锁本身的兜底；
    /// 每轮注入后校验源槽真的被腾空 ⇒ 「真物品走过 0x23 落地」不是空转。</para>
    /// </summary>
    internal static async Task RunActionSyncLuaGateLockOrderTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "lock-order-" + Guid.NewGuid().ToString("N"));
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
            MaxStatPoints = [65000, 65000, 65000, 65000],
            FruitAddPointMin = 1, FruitAddPointMax = 1, FruitSubPointMin = 1, FruitSubPointMax = 1,
            FruitAddSuccessRates = [100, 0, 100, 100], FruitSubSuccessRates = [100, 100, 100, 100],
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        Func<int, int, int>? savedRecord = CombatPipeline.SkillRecordField;
        Func<int, int>? savedRadio = CombatPipeline.SkillRadio;
        // 探针必须在任何情况下撤掉，否则会漏给同一进程里的后续测试。
        LuaExecutionGate.EnterProbe = null;
        int violations = 0, gateEntries = 0, injectedLegs = 0, realDrops = 0;
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient attacker = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            await using FakeClient victim = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession attackerSession) = await LoginAndSelectAsync(host, attacker, "lk_order_a", "OrderHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession victimSession) = await LoginAndSelectAsync(host, victim, "lk_order_v", "OrderPeer",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            GameObject attackerObject = host.ResolveUserObject(attackerSession)
                ?? throw new InvalidOperationException("lock-order: attacker object missing");
            GameObject victimObject = host.ResolveUserObject(victimSession)
                ?? throw new InvalidOperationException("lock-order: victim object missing");
            // Native CheckUserKiller gates PK accounting, not HP/death. A blocking
            // PK result must neither cancel skill death nor leave a zero-HP live player.
            int pkChecksBefore = host.LuaHookDispatchCount(LuaHook.CheckUserKiller);
            host.Lua.RegisterHandler(LuaHook.CheckUserKiller, _ => 1);

            const int map = 3, ax = 20, ay = 20, tx = 21, ty = 20;
            void Place(ClientSession session, GameObject go, int x, int y)
            {
                session.Attributes!.MapNumber = map;
                session.Attributes.PositionX = x; session.Attributes.PositionY = y;
                session.MapNumber = map;
                go.TrySet("Type", 1);
                go.TrySet("Map", (ushort)map); go.TrySet("X", (short)x); go.TrySet("Y", (short)y);
            }
            Place(attackerSession, attackerObject, ax, ay);
            Place(victimSession, victimObject, tx, ty);

            // 注入腿用的真物品：25B 记录（主码位分布 = ItemRecordDecoder.DecodeItemIndex 的逆）。
            //   4096 = 部署 Item.xml 第 8 节第 0 项「Bronze Armor」，2×2。
            static byte[] BuildDropRecord(int itemIndex, uint serial)
            {
                var record = new byte[ItemRecordDecoder.RecordSize];
                record[0] = (byte)(itemIndex & 0xFF);
                record[7] = (byte)(((itemIndex >> 8) & 1) << 7);
                record[9] = (byte)(((itemIndex >> 9) & 0xF) << 4);
                record[3] = (byte)(serial >> 24);
                record[4] = (byte)(serial >> 16);
                record[5] = (byte)(serial >> 8);
                record[6] = (byte)serial;
                return record;
            }
            bool PlaceDropItem() => host.PrepareWarehouseSocketTestItem(
                (int)victimSession.Id, 12, BuildDropRecord(4096, 0x0A0B0C0D));

            // A jewel use must wait for the inventory owner (move/drop/save).
            // Exercise the production socket path, with a real configured jewel.
            byte[] jewelRecord = BuildDropRecord(7671, 0x11223344);
            jewelRecord[2] = 1;
            Assert(host.PrepareWarehouseSocketTestItem((int)victimSession.Id, 12, jewelRecord)
                && host.PrepareWarehouseSocketTestItem((int)victimSession.Id, 20,
                    BuildDropRecord(4096, 0x55667788)), "item-use concurrency fixture");
            using (var held = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                Task owner = Task.Run(() =>
                {
                    lock (victimSession.ActionSync)
                    {
                        held.Set();
                        if (!release.Wait(TimeSpan.FromSeconds(10)))
                            throw new TimeoutException("item-use inventory owner timed out");
                    }
                });
                try
                {
                    Assert(held.Wait(TimeSpan.FromSeconds(5)), "inventory owner acquired action lock");
                    await victim.SendAsync(new byte[] { 0xC1, 6, 0x26, 12, 20, 0 }, cancellation.Token).ConfigureAwait(false);
                    await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 24, 24, cancellation.Token).ConfigureAwait(false);
                    await Task.Delay(150, cancellation.Token).ConfigureAwait(false);
                    Assert(!victimSession.Inventory![12].IsEmpty && victimSession.Inventory[20].Level == 0,
                        "in-flight item use cannot consume or upgrade while inventory owner holds the lock");
                }
                finally
                {
                    release.Set();
                    await owner.ConfigureAwait(false);
                }
            }
            await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 5, 5, cancellation.Token).ConfigureAwait(false);
            Assert(victimSession.Inventory![12].IsEmpty && victimSession.Inventory[20].Level == 1,
                "pending item use resumes once, upgrades target and consumes source");
            Console.WriteLine("INTEGRATION item-use-action-lock PASSED: inventory owner blocks jewel use until release");

            // Native fruit input uses source item level, not the target slot.
            for (int equip = 0; equip < 12; equip++) victimSession.Inventory![equip].ClearInPlace();
            victimSession.Attributes!.Level = 100;
            victimSession.Attributes.FruitAddPoint = 0;
            victimSession.Attributes.FruitSubPoint = 0;
            victimSession.Attributes.Base[0] = 100;
            victimSession.Attributes.Base[3] = 100;
            int originalPoints = victimSession.Attributes.LevelUpPoints;
            for (int direction = 0; direction < 2; direction++)
            {
                byte[] fruit = BuildDropRecord(6671, (uint)(0xAABB0000 + direction));
                fruit[1] = (byte)(3 << 3); // level 3 = Strength
                fruit[2] = 9; // fruit path deletes the whole item, not durability-1
                Assert(host.PrepareWarehouseSocketTestItem((int)victimSession.Id, 12, fruit), "fruit socket fixture");
                await victim.SendAsync(new byte[] { 0xC1, 6, 0x26, 12, 255, (byte)direction }, cancellation.Token).ConfigureAwait(false);
                await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 24, 24, cancellation.Token).ConfigureAwait(false);
                byte[] response = await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 36, 36, cancellation.Token).ConfigureAwait(false);
                await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 52, 52, cancellation.Token).ConfigureAwait(false);
                await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 5, 5, cancellation.Token).ConfigureAwait(false);
                Assert(response[2] == 0x2C && response[3] == (direction == 0 ? 0 : 3)
                    && response[6] == 3 && BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(8)) == 1
                    && victimSession.Inventory![12].IsEmpty, "fruit native result and whole-item deletion");
            }
            Assert(victimSession.Attributes.Base[0] == 100 && victimSession.Attributes.LevelUpPoints == originalPoints + 1
                && victimSession.Attributes.FruitAddPoint == 1 && victimSession.Attributes.FruitSubPoint == 1,
                "production fruit add/sub updates stats, refund and independent counters");
            byte[] fruitSave = victimSession.SaveSnapshot!.BuildRequest(victimSession);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(fruitSave.AsSpan(6394)) == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(fruitSave.AsSpan(6396)) == 1,
                "production fruit changes reach the common save serializer");
            byte[] rejectedFruit = BuildDropRecord(6671, 0xAABBCCDD);
            rejectedFruit[2] = 9;
            Assert(host.PrepareWarehouseSocketTestItem((int)victimSession.Id, 12, rejectedFruit), "fruit refusal fixture");
            victimSession.Attributes.Level = 9;
            await victim.SendAsync(new byte[] { 0xC1, 6, 0x26, 12, 255, 0 }, cancellation.Token).ConfigureAwait(false);
            await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 24, 24, cancellation.Token).ConfigureAwait(false);
            byte[] refusedFruit = await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 36, 36, cancellation.Token).ConfigureAwait(false);
            Assert(refusedFruit[3] == 2 && victimSession.Inventory![12].Durability == 9,
                "native level refusal preserves the fruit");
            victimSession.Attributes.Level = 100;
            victimSession.AccountLevel = 1; // configured zero success rate below
            await victim.SendAsync(new byte[] { 0xC1, 6, 0x26, 12, 255, 0 }, cancellation.Token).ConfigureAwait(false);
            await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 24, 24, cancellation.Token).ConfigureAwait(false);
            byte[] failedFruit = await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 36, 36, cancellation.Token).ConfigureAwait(false);
            await ReadFrameByMarkerAsync(victim.Stream, 0xC1, 5, 5, cancellation.Token).ConfigureAwait(false);
            Assert(failedFruit[3] == 1 && victimSession.Inventory![12].IsEmpty
                && victimSession.Attributes.FruitAddPoint == 1, "probability failure deletes whole fruit and leaves counters unchanged");
            victimSession.AccountLevel = 0;
            Console.WriteLine("INTEGRATION fruit-use PASSED: add/sub socket dispatch, reply, whole-item deletion and save projection");

            // 落点必须过地图 3 的 .att 可落格门（地面容器按 IsWalkable 拦），故先扫一格。
            int dropX = -1, dropY = -1;
            for (int radius = 0; radius <= 8 && dropX < 0; radius++)
            {
                for (int oy = -radius; oy <= radius && dropX < 0; oy++)
                {
                    for (int ox = -radius; ox <= radius && dropX < 0; ox++)
                    {
                        int x = tx + ox, y = ty + oy;
                        if (x >= 0 && y >= 0 && MapCollisionTables.IsItemDropAllowed(map, x, y))
                        {
                            dropX = x;
                            dropY = y;
                        }
                    }
                }
            }
            Assert(dropX >= 0, $"lock-order：受害者 ({tx},{ty}) 半径 8 内没有可落格 ⇒ 注入腿无法真落地");
            attackerObject.TrySet("PhysiDamageMin", 100);
            attackerObject.TrySet("PhysiDamageMax", 120);
            // 台架技能记录：自索引有效、Mana 10、Range 5、DK 职业位 = 1（与 skill-attack 台架同参）。
            CombatPipeline.SkillRecordField = (_, offset) => offset switch
            {
                0 => 1,
                264 => 10,
                272 => 5,
                344 + 4 * 1 => 1,
                _ => 0,
            };
            CombatPipeline.SkillRadio = _ => 5;
            SkillAttackProtocol.ResetCounters();

            LuaExecutionGate.EnterProbe = () =>
            {
                Interlocked.Increment(ref gateEntries);
                // Monitor.IsEntered 只对「当前线程是否已持有」为真 ⇒ 这正是不变式要问的那件事。
                if (Monitor.IsEntered(victimSession.ActionSync) || Monitor.IsEntered(attackerSession.ActionSync))
                {
                    Interlocked.Increment(ref violations);
                }
            };

            byte[] cg =
            [
                0xC1, 0x07, SkillAttackProtocol.CgSkillAttack,
                (byte)(victimSession.Id >> 8), (byte)(2999 >> 8), (byte)victimSession.Id, (byte)(2999 & 0xFF),
            ];
            const int Rounds = 8;
            int lethalRounds = 0;
            for (int round = 0; round < Rounds; round++)
            {
                // 技能 CD 门（_antiHack.CheckAllowSendSkill，逐职业毫秒阈值）会拒掉连发 ⇒ 轮间留开。
                if (round > 0) { await Task.Delay(1400, cancellation.Token).ConfigureAwait(false); }
                // 每轮把受害者复位成一个「一击致死」的目标：门链要求 Live=1 且 State∈{1,2}。
                GameObjectStorage.TrySetU8(victimObject, GameObjectProperties.Live, 1);
                victimObject.TrySet("State", 1u);
                victimObject.TrySet("Life", 40f);
                victimObject.TrySet("Shield", 0);
                victimSession.DieRegen = 0;
                attackerObject.TrySet("Mana", 500f);
                attackerObject.TrySet("Life", 1000f);

                // ① 注入腿：门内直调生产的 Lua 掉落入口 —— 带一件真物品（槽 12 = 4096 青铜甲 2×2）。
                //   Gate 是同线程可重入的，故这一次注入 = 「持 Lua 门 ⇒ 等受害者会话动作锁」的真实形态。
                Assert(PlaceDropItem(), $"lock-order 第 {round} 轮：槽 12 未能放入真物品 ⇒ 注入腿会空转");
                Task injector = Task.Run(() => host.Lua.Gate.Run(() =>
                {
                    if (LuaCalcHostApi.InjectItemDrop is not { } inject)
                    {
                        throw new InvalidOperationException("lock-order: LuaCalcHostApi.InjectItemDrop 未接线");
                    }

                    bool arrived = inject((int)victimSession.Id, 12, dropX, dropY, 1);
                    if (arrived) { Interlocked.Increment(ref injectedLegs); }
                    return arrived;
                }));

                // ② 生产腿：真实 0x19 帧 ⇒ 致死 ⇒ 死亡链（旧写法在这里持着锁进 Lua 门）。
                await attacker.SendAsync(cg, cancellation.Token).ConfigureAwait(false);
                int appliedBefore = SkillAttackProtocol.SkillAttackDamageApplied;
                int landedBefore = SkillAttackProtocol.SkillAttackDamageApplied
                    + SkillAttackProtocol.SkillAttackDamageSkipped;
                long deadline = Environment.TickCount64 + 8000;
                while (SkillAttackProtocol.SkillAttackDamageApplied + SkillAttackProtocol.SkillAttackDamageSkipped
                        == landedBefore
                    && Environment.TickCount64 < deadline)
                {
                    await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
                }
                Assert(SkillAttackProtocol.SkillAttackDamageApplied + SkillAttackProtocol.SkillAttackDamageSkipped
                    != landedBefore,
                    $"lock-order 第 {round} 轮：0x19 没有抵达伤害落地点 ⇒ 台架没搭起来，不是锁序问题" +
                    $"（parsed={SkillAttackProtocol.SkillAttackFramesParsed} gate={SkillAttackProtocol.SkillAttackGatePassed} " +
                    $"rejected={SkillAttackProtocol.SkillAttackGateRejected} applied={appliedBefore}→" +
                    $"{SkillAttackProtocol.SkillAttackDamageApplied} skipped={SkillAttackProtocol.SkillAttackDamageSkipped} " +
                    $"attackerState={attackerSession.State} victimState={victimSession.State}）");
                _ = appliedBefore;
                await injector.ConfigureAwait(false);
                if (host.GetWarehouseSocketTestInventorySlot((int)victimSession.Id, 12) is { IsEmpty: true })
                {
                    Interlocked.Increment(ref realDrops);
                }
                if (Convert.ToSingle(ReadProp(victimObject, "Life")) <= 0f)
                {
                    lethalRounds++;
                    Assert(victimSession.DieRegen == 1
                        && Convert.ToUInt32(ReadProp(victimObject, "State")) == 4u,
                        "skill death must set DieRegen/State even with a blocking PK hook");
                }
                // 把这一轮产生的帧排掉，别让字节流堆到下一轮的读取里。
                byte[] drain = new byte[4096];
                while (victim.Stream.DataAvailable)
                {
                    _ = await victim.Stream.ReadAsync(drain, cancellation.Token).ConfigureAwait(false);
                }
                while (attacker.Stream.DataAvailable)
                {
                    _ = await attacker.Stream.ReadAsync(drain, cancellation.Token).ConfigureAwait(false);
                }
            }

            Assert(violations == 0,
                "★ R-A02：申请 Lua 门时当前线程<b>从不</b>持有会话动作锁" +
                $"（门申请 {gateEntries} 次、违例 {violations} 次、注入腿落地 {injectedLegs}/{Rounds} 轮）" +
                "—— 旧写法在锁内派发 OnUserDie，这里会直接记到违例");
            Assert(injectedLegs == Rounds,
                $"注入腿每一轮都真的抵达生产 0x23 handler（实得 {injectedLegs}/{Rounds}）" +
                "⇒ 两腿确实交叠过，不是各跑各的");
            Assert(realDrops > 0,
                $"至少一轮真物品经注入腿落到地面（源槽清空，实得 {realDrops}/{Rounds}）" +
                "⇒ 这条腿走的是生产掉落路径本身，不是同序模型");
            Assert(lethalRounds > 0,
                $"至少一轮是致死技能（实得 {lethalRounds}/{Rounds}）⇒ 死亡链这条腿真的被走过");
            Assert(host.LuaHookDispatchCount(LuaHook.CheckUserKiller) == pkChecksBefore,
                "skill death must not invoke the native PK hook as a death veto");
            Console.WriteLine($"INTEGRATION lock-order PASSED: {Rounds} 轮「Lua 门⇄会话动作锁」交叠 · " +
                $"门申请 {gateEntries} 次 · 违例 {violations} · 真物品落地 {realDrops} · 致死轮 {lethalRounds}");
        }
        finally
        {
            LuaExecutionGate.EnterProbe = null;
            CombatPipeline.SkillRecordField = savedRecord;
            CombatPipeline.SkillRadio = savedRadio;
            SkillAttackProtocol.ResetCounters();
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }
}

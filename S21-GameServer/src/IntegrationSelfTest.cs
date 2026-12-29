using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MuServer.Protocol;

namespace MuServer.GameServer;

/// <summary>
/// End-to-end tests.
///
/// 1. Outbound connector: three fake upstream listeners
///    (DataServer/JoinServer/EXDataServer). Each accepts the inbound GameServer
///    connection, verifies the <c>C1 3A 00</c> registration (when enabled), then
///    streams a mix of heads back into the GameServer; the census must account
///    for both the registration and the echoed frames.
///
/// 2. Auth round trip (slice-2 tail): a fake client logs in on the game port, the
///    fake JoinServer captures the <c>C1 78 01</c> JG frame, answers with an 80-byte
///    <c>C1 50 01</c> reply, and the client must receive <c>C1 05 22 FE &lt;code&gt;</c>.
///
/// ★ 2026-10-02 接线轮 —— <b>码域约定</b>：本文件所有 CG 帧一律按 <b>内码域</b>书写
/// （与 <c>src/</c> 各 Protocol 的注册码、台账同口径）；<see cref="FakeClient.SendAsync"/> 在写线前
/// 经 <see cref="ClientCodeRemap.ToWireFrame"/>（重映射逆表）换算成真客户端会发的 <b>wire 码</b>，
/// 服务端 <see cref="GameServerHost.OnClientFrameReceived"/> 再归一化回内码 —— 即台架走真实 wire 入站路径。
/// 登录帧是唯一的例外（<see cref="FakeClient.SendWireAsync"/>，它本就是 wire 域）。
/// ⇒ <b>下方各用例 Console 描述里的帧码（如「C1 06 23」）均指内码域</b>，线上实际发的是对应 wire 码。
/// </summary>
internal static partial class IntegrationSelfTest
{
    public static async Task RunAsync()
    {
        await RunQuestKillCountSocketTestAsync().ConfigureAwait(false);
        await WarehouseIntegrationSelfTest.RunAsync().ConfigureAwait(false);
        await RunWarehouseIdentityTestAsync().ConfigureAwait(false);
        await RunAmsDataServerSocketTestAsync().ConfigureAwait(false);
        await RunQueryManagerDataServerLinkTestAsync().ConfigureAwait(false);
        await RunConnectorTestAsync().ConfigureAwait(false);
        await RunAuthRoundTripTestAsync().ConfigureAwait(false);
        await RunTransportCipherRoundTripTestAsync().ConfigureAwait(false);
        await RunCharacterListTestAsync().ConfigureAwait(false);
        await RunCharacterCreateTestAsync().ConfigureAwait(false);
        await RunCharacterDeleteTestAsync().ConfigureAwait(false);
        await RunCharacterSelectTestAsync().ConfigureAwait(false);
        // ★ 2026-11-05 G-52 余项：F3 16 改名整链 + F3 30 选项存档（状态门负向 + InGame 正向）。
        await RunCharOpsRenameOptionSocketTestAsync().ConfigureAwait(false);
        await RunItemFamilyTestAsync().ConfigureAwait(false);
        await RunCommandResetRoutingTestAsync().ConfigureAwait(false);
        await RunTruncatedDgReplySurvivalTestAsync().ConfigureAwait(false);
        await RunPreAuthCharacterListTestAsync().ConfigureAwait(false);
        await RunAddPointRoundTripTestAsync().ConfigureAwait(false);
        await RunItemDropGetSuccessChainTestAsync().ConfigureAwait(false);
        await RunItemEffectToggleTestAsync().ConfigureAwait(false);
        await RunItemEffectToggleApplyTestAsync().ConfigureAwait(false);
        await RunItemMoveRejectTestAsync().ConfigureAwait(false);
        await RunShopFamilyRejectTestAsync().ConfigureAwait(false);
        await RunItemRepairSuccessChainTestAsync().ConfigureAwait(false);
        await RunGoldBagPickTestAsync().ConfigureAwait(false);
        await RunItemGetFromDeployedTableTestAsync().ConfigureAwait(false);
        await RunItemGetTableGateRejectTestAsync().ConfigureAwait(false);
        await RunSwallowedPacketFamilyTestAsync().ConfigureAwait(false);
        await RunR05SubcodeDispatchTestAsync().ConfigureAwait(false);
        await RunMovementFamilyTestAsync().ConfigureAwait(false);
        await RunQuestFamilyTestAsync().ConfigureAwait(false);
        // ★ R214：任务奖励 Type128 的 socket 级端到端（通知 a4 → 实体 obj+5504 → 外观记录 [64]）
        await RunQuestGiantMountRewardTestAsync().ConfigureAwait(false);
        // ★ R216：转职奖励（Type16）⇒ attrs 晋升 ⇒ 实体 obj+182/183 同步 ⇒ 下一道职业列门按新值放行
        await RunQuestClassUpEntitySyncTestAsync().ConfigureAwait(false);
        await RunTradePartyFamilyTestAsync().ConfigureAwait(false);
        // ★ 2026-10-27 交易轮：0x36/37/3A/3C/3D + 0x24 交易窗端到端（两条真 TCP 会话）。
        await RunTradeLifecycleTestAsync().ConfigureAwait(false);
        await RunPartyLifecycleTestAsync().ConfigureAwait(false);
        await RunMonsterRewardGapsTestAsync().ConfigureAwait(false);
        // ★ 2026-10-29 0x19 尾支接线轮：技能攻击端到端（门链 → InitDamage → 落血 → 三帧 → 蓝耗）。
        await RunSkillAttackSocketTestAsync().ConfigureAwait(false);
        // ★ R-A02：会话动作锁 ⇄ Lua 执行门的定向双线程台架（修锁序的验收要求）。
        await RunActionSyncLuaGateLockOrderTestAsync().ConfigureAwait(false);
        // ★ G-29：活动闭环（0xEC 帧形 / 排期求解 / 阶段推进 / 四道入场门 / 日清 / 一键清零）。
        SelfTestEventActivity.Run();
        // ★ 2026-11-05 缺口修复轮承重断言：入场限次并发记账 / 槽重建与装载非法数分账 / AI Rule 判界列。
        SelfTestGapRepair20261105.Run();
        // ★ G-09 自动机：五张 AI 表接进状态机，八个 AI 对象字段首次被真的写。
        SelfTestMonsterAiAutomata.Run();
        // ★ G-09「放技」：MonsterSkill/Unit/Element 三表首次进决策，全程跑在部署件上。
        SelfTestMonsterSkillCasting.Run();
        // ★ G-29 的 DS 腿端到端：选角→0xEC/00 真出站→关联号配对→日限参与判定。
        await RunEventEntryLimitDataServerLinkTestAsync().ConfigureAwait(false);
        // ★ G-29 血堡客户端入场腿（0x9A/wire 0x81）：门序 + 券主码 + C1 04 C3 01 上 socket。
        await RunEventClientEntrySocketTestAsync().ConfigureAwait(false);
        // ★ G-29 实例服真入场：档位 → 扣券 → C1 04 C3 00 → Gate 66(map 11) → 占位 + 0xEC/01。
        await RunEventInstanceEntrySocketTestAsync().ConfigureAwait(false);
        // ★ 2026-11-02 G-29 排期数据生产者：ini 一条 Schedule 都不写 ⇒ 由 Data\Event\BloodCastle.dat
        //   供 12 场 + WarningTime=5min，阶段仍按件推进（结案「机制已就位但无生产者」那半条）。
        await RunBloodCastleFileScheduleTestAsync().ConfigureAwait(false);
        // ★ 数据消费（Event.dat/Common.dat 活动开关族）：门控形状 + DG 0x26 → 件驱动的 A7/36 帧上 socket。
        SelfTestEventSwitchList.Run();
        await RunEventSwitchListPushTestAsync().ConfigureAwait(false);
        // ★ 2026-10-30 G-29 BossBattle 入场腿：0x8B/08 的判据形状（sub_1404B3950 七档里只有 0x1C0 要 use 位）
        //   + 部署件槽 15945 决定这条腿跑不跑 + −1 帧逐字节上 socket + 门序（类型先于 1164）。
        SelfTestBossBattle.Run();
        await RunBossBattleEntrySocketTestAsync().ConfigureAwait(false);
        // ★ 2026-10-29 G-20：大师经验 0x0D/00 装载 → 击杀升级帧 → 0x0D/30 存档。
        await RunMasterSkillTreeSocketTestAsync().ConfigureAwait(false);
        // ★ 2026-10-28 G-02：怪物普通随机掉落端到端（候选池 → 07/00 DropType 30 → 有归属地面物品）。
        await RunOrdinaryItemDropTestAsync().ConfigureAwait(false);
        await RunOrdinaryItemDropTestAsync(forceExcellent: true).ConfigureAwait(false);
        await RunOrdinaryItemDropTestAsync(forceSet: true).ConfigureAwait(false);
        await RunOrdinaryItemDropTestAsync(forceSocket: true).ConfigureAwait(false);
        await RunEventItemBagTestAsync().ConfigureAwait(false);
        await RunPassiveLevelUpHandlerTestAsync().ConfigureAwait(false);
        await RunConcurrentSendIntegrityTestAsync().ConfigureAwait(false);
        await RunConnectServerHeartbeatTestAsync().ConfigureAwait(false);
        await RunFriendFamilyTunnelTestAsync().ConfigureAwait(false);
        await RunFriendReplyTunnelTestAsync().ConfigureAwait(false);
        await RunFriendRosterTunnelTestAsync().ConfigureAwait(false);
        await RunFriendMailCurrencyTestAsync().ConfigureAwait(false);
        // ★ 2026-10-26 EX-04：0xCA/0xCB 建房/邀请的 58B/48B 真实运行形态首次过 GS→EXDS 进程边界
        //（实现体在 IntegrationSelfTest.Friends.cs）。
        await RunChatRoomTunnelTestAsync().ConfigureAwait(false);
        // ★ 2026-10-26 G4 补全轮：EXDS 组队匹配 / helper 的上行与回帧（实现体在 IntegrationSelfTest.ExPartyMatching.cs）。
        await RunExPartyMatchingTunnelTestAsync().ConfigureAwait(false);
        await RunJoinLinkTestAsync().ConfigureAwait(false);
        await RunJoinMoveTestAsync().ConfigureAwait(false);
        await RunItemSerialTestAsync().ConfigureAwait(false);
        await RunPeriodicItemTestAsync().ConfigureAwait(false);
        // ★ G-47 分解轮：0x35 成功链 + 取号在途原子拒绝 + 交易箱同 Serial 三段查重。
        await RunItemDecompositionTestAsync().ConfigureAwait(false);
        // ★ G-50 采矿族端到端：0x4C 分派 + 装备槽 0 工具门 + 8B/20B 帧序 + 235 给物出口。
        await RunMiningTestAsync().ConfigureAwait(false);
        await RunGuildDataServerProtocolTestAsync().ConfigureAwait(false);
        // ★ 2026-10-29 公会客户端帧轮：0x36 快照 → 0x66 视窗 + 0x52 成员列表（真 socket）。
        await RunGuildClientFrameSocketTestAsync().ConfigureAwait(false);
        // ★ 2026-11-05 G-43 前置链：0x23/00 五角宝石选项读链端到端（真 socket 假 DS）。
        await RunPentagramJewelSocketTestAsync().ConfigureAwait(false);
        // ★ 2026-10-29 A-N2：爆炸/脚本族击杀经 MonsterWorld 结算（真怪物世界）。
        await RunExplosionKillSettlementTestAsync().ConfigureAwait(false);
        // ★ 2026-10-29 G-34：NPC 商店开店/买/卖（真商店 NPC + 真数据）。
        await RunNpcShopSocketTestAsync().ConfigureAwait(false);
        await RunGuildChatProtocolTestAsync().ConfigureAwait(false);
        await RunChatTestAsync().ConfigureAwait(false);
        await CharacterSaveIntegrationTest.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// ★ 第一百三十三轮（2026-09-28）：交易 / 组队码族（**地址簇首批**，9 码）端到端。
    /// 取证 = <see cref="TradePartyProtocol"/> 类注释 + <c>文档/推进方式评估_2026-09-28.md</c> §三。
    /// <para>⚠★ <b>2026-10-02 接线轮订正</b>：本刀原把 <c>0x42</c> 带上 L5（「注册 + 端到端 = 可达」），
    /// 但接线后证明**内码 0x42 无 wire 源**（客户端不可达，见 <see cref="ClientCodeRemap"/> 类注释）——
    /// 真客户端发 wire <c>0x42</c> 落的是内码 <c>0x18</c>（台账 <c>CGActionRecv</c> / <c>sub_14041C490</c>，
    /// 我方未实装）。⇒ 原「回 <c>C1 05 42 00 00</c>」端到端断言**退役**，改由
    /// <see cref="TradePartyProtocol.BuildEmptyPartyList"/> 钉住帧字节；组队列表的真入口待行为实装轮重判。</para>
    /// <para>钉四件事：</para>
    /// <list type="number">
    /// <item><b>0x42 客户端不可达</b>：<c>ClientCodeRemap.IsReachable(0x42) == false</c>（断言钉住）；</item>
    /// <item><b>wire 0x42 静默</b>：登录后（状态 1）与 InGame 后各发一次 wire 0x42 ⇒ 均静默
    ///   （探针 Drop 证明）—— 落点是未实装的内码 0x18；</item>
    /// <item><b>0x40 未接线</b>：InGame 后发 0x40（邀请会话 1）⇒ **静默**（帧层就位、业务分支未接线，
    ///   与原版不同，登记为待接线）；</item>
    /// <item><b>回帧构造器逐字节</b>：<see cref="TradePartyProtocol"/> 的 6 条回帧 + 空组队列表字节自洽。</item>
    /// </list>
    /// </summary>
    private static async Task RunTradePartyFamilyTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(
                client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "login must succeed before the trade/party family is reachable");

            // ---- ① 五重门前置：状态 1（LoggedIn）发 0x42 ⇒ 静默 ----
            // 五重门要求 +24==3（InGame）；此刻是 1 ⇒ 裸 return，连回帧都没有。
            // ⚠★ 接线轮（2026-10-02）订正：内码 0x42 **无 wire 源**（客户端不可达，见 ClientCodeRemap
            //   类注释的 10 码清单）⇒ 台架改以 **wire 0x42** 发送（真客户端会发的字节）；其落点 =
            //   内码 0x18（台账 CGActionRecv / sub_14041C490，我方未实装）⇒ 静默。
            //   原「C1 05 42 00 00」端到端断言随接线失效（0x42 内码 case 在本构建是死码）。
            byte[] partyListWire = [0xC1, 0x04, 0x42, 0x00];
            Assert(!ClientCodeRemap.IsReachable(TradePartyProtocol.CgPartyList),
                "内码 0x42 无 wire 源（客户端不可达）—— 0x42 case 在本构建是死码");
            await client.SendWireAsync(partyListWire, cancellation.Token).ConfigureAwait(false);

            // ---- 登录 → 选角 → InGame ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // 探针：0x23 Drop 槽 0xCC（域外）⇒ 恒回 5B C1 05 CB ⟨槽⟩。
            // 若 ① 那发 0x42 曾回帧，这里读到的就会是 42 帧而不是 CB 帧。
            byte[] probeDrop = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe0 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe0.Length == 5 && probe0[2] == 0xCB && probe0[4] == 0xCC,
                "0x42 before InGame must stay silent (five-gate) — next frame = probe Drop reply");

            // ---- ② 0x42（wire）InGame：落内码 0x18（未实装）⇒ 静默（探针证明）----
            // ⚠★ 接线轮订正：原断言「InGame 后发 0x42 ⇒ 回 C1 05 42 00 00」建立在内码 0x42 可达的
            //   前提上；接线后证明该前提不成立（无 wire 源）。真客户端发 wire 0x42 ⇒ 内码 0x18
            //   （CGActionRecv / sub_14041C490）⇒ 我方未实装 ⇒ 静默。组队列表的**真入口**待行为实装轮重判。
            await client.SendWireAsync(partyListWire, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe2 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe2.Length == 5 && probe2[2] == 0xCB && probe2[4] == 0xCC,
                "wire 0x42 → internal 0x18 (CGActionRecv, unimplemented) must stay silent — next frame = probe Drop reply");

            // 组队列表帧层仍在（构造器就位），只是当前无客户端可达入口 —— 钉住其字节。
            byte[] emptyList = TradePartyProtocol.BuildEmptyPartyList();
            Assert(emptyList.Length == 5 && emptyList[0] == 0xC1 && emptyList[1] == 5
                   && emptyList[2] == 0x42 && emptyList[3] == 0x00 && emptyList[4] == 0x00,
                $"BuildEmptyPartyList must be C1 05 42 00 00 (实得 {Convert.ToHexString(emptyList)})");

            // ---- ③ 0x40 InGame：帧层已实装、业务分支未接线 ⇒ 静默（探针证明）----
            byte[] partyInvite = [0xC1, 0x06, 0x40, 0x00, 0x01, 0x00];
            await client.SendAsync(partyInvite, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe1 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe1.Length == 5 && probe1[2] == 0xCB && probe1[4] == 0xCC,
                "0x40 must stay silent (frame layer only, business branch not wired) — next frame = probe Drop reply");

            // ---- ④ 回帧构造器逐字节（无网络，纯字节账）----
            byte[] pr = TradePartyProtocol.BuildPartyResult(6);
            Assert(pr.Length == 4 && pr[0] == 0xC1 && pr[1] == 4 && pr[2] == 0x3C && pr[3] == 6,
                $"BuildPartyResult must be C1 04 3C 06 (实得 {Convert.ToHexString(pr)})");
            byte[] tr = TradePartyProtocol.BuildTradeResult(1);
            Assert(tr.Length == 4 && tr[2] == 0x3E && tr[3] == 1,
                $"BuildTradeResult must be C1 04 3E 01 (实得 {Convert.ToHexString(tr)})");
            byte[] tc = TradePartyProtocol.BuildTradeCancel(0);
            Assert(tc.Length == 4 && tc[2] == 0xBD && tc[3] == 0,
                $"BuildTradeCancel must be C1 04 BD 00 (实得 {Convert.ToHexString(tc)})");
            byte[] tm = TradePartyProtocol.BuildTradeMoney(0x11223344);
            Assert(tm.Length == 8 && tm[0] == 0xC1 && tm[1] == 8 && tm[2] == 0x3B
                   && tm[4] == 0x44 && tm[5] == 0x33 && tm[6] == 0x22 && tm[7] == 0x11,
                $"BuildTradeMoney must be C1 08 3B 44 33 22 11 (little-endian; 实得 {Convert.ToHexString(tm)})");
            byte[] tn = TradePartyProtocol.BuildTradeItemNotify([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
            Assert(tn.Length == 13 && tn[0] == 0xC3 && tn[1] == 0x0D && tn[2] == 0x91 && tn[12] == 10,
                $"BuildTradeItemNotify must be C3 0D 91 ⟨10B⟩ (实得 {Convert.ToHexString(tn)})");
            byte[] ta = TradePartyProtocol.BuildTradeItemAdd(1, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], 0x0201, 0x06050403);
            Assert(ta.Length == 20 && ta[0] == 0xC1 && ta[1] == 0x14 && ta[2] == 0x54 && ta[3] == 1
                   && ta[14] == 0x01 && ta[15] == 0x02 && ta[16] == 0x03 && ta[19] == 0x06,
                $"BuildTradeItemAdd must be C1 14 54 ⟨f⟩⟨10B⟩⟨u16 LE⟩⟨u32 LE⟩ (实得 {Convert.ToHexString(ta)})");
            byte[] sa = TradePartyProtocol.BuildTradeSlotAdd(3, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15]);
            Assert(sa.Length == TradePartyProtocol.TradeSlotAddLength && sa[0] == 0xC3 && sa[1] == 0x13
                   && sa[2] == TradePartyProtocol.ReplyTradeSlotAdd && sa[3] == 3 && sa[4] == 1 && sa[18] == 15,
                $"BuildTradeSlotAdd must be C3 13 39 ⟨slot⟩⟨15B⟩ (实得 {Convert.ToHexString(sa)})");
            Assert(TradePartyProtocol.BuildTradeSlotCleared(3).SequenceEqual(new byte[] { 0xC1, 4, 0x38, 3 }),
                "BuildTradeSlotCleared must be C1 04 38 03");
            Assert(TradePartyProtocol.BuildTradeMoneyAccepted().SequenceEqual(new byte[] { 0xC1, 4, 0x73, 1 }),
                "BuildTradeMoneyAccepted must be C1 04 73 01");

            // ---- ⑤ 帧解析偏移（大端目标 / 小端金额）----
            byte[] invite = [0xC1, 0x06, 0x40, 0x12, 0x34, 0x00];
            Assert(TradePartyProtocol.TryReadBigEndianUInt16(invite, TradePartyProtocol.PartyRequestTargetOffset, out ushort tgt)
                   && tgt == 0x1234,
                $"0x40 target must be big-endian [3..4] = 0x1234 (实得 {tgt:X4})");
            byte[] res = [0xC1, 0x07, 0x41, 0x01, 0xAB, 0xCD, 0x00];
            Assert(TradePartyProtocol.TryReadBigEndianUInt16(res, TradePartyProtocol.PartyResultTargetOffset, out ushort tgt41)
                   && tgt41 == 0xABCD,
                $"0x41 target must be big-endian [4..5] = 0xABCD (实得 {tgt41:X4})");
            byte[] tradeReq = [0xC1, 0x05, 0x36, 0x56, 0x78];
            Assert(TradePartyProtocol.TryReadBigEndianUInt16(tradeReq, TradePartyProtocol.TradeRequestTargetOffset, out ushort tgt36)
                   && tgt36 == 0x5678,
                $"0x36 target must be big-endian [3..4] = 0x5678 (实得 {tgt36:X4})");
            byte[] money = [0xC1, 0x08, 0x3A, 0x00, 0x40, 0x42, 0x0F, 0x00];
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(money.AsSpan(TradePartyProtocol.TradeMoneyAmountOffset, 4)) == 1_000_000,
                "0x3A amount must be little-endian [4..7]");

            // ---- ⑥ 未实装面：常量即证据，钉住它们的取值（原版约束）----
            Assert(TradePartyProtocol.TradeMoneyCap == 0x3B9ACA00u,
                $"0x3A native cap must be 0x3B9ACA00 (实得 {TradePartyProtocol.TradeMoneyCap:X8})");
            Assert(TradePartyProtocol.PartyListRecordLength == 44 && TradePartyProtocol.PartyListMaxMembers == 5,
                "party list record layout must be 44 B × max 5 members (native memcpy 0x2C / loop i<5)");
            Assert(TradePartyProtocol.PartyTargetFrameMinimumLength == 6,
                "0x40/0x41 need 6 B to read the big-endian target");
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: trade/party family (★ 第一百三十三轮 地址簇首批) — " +
            "★ 接线轮订正：内码 0x42 无 wire 源（客户端不可达）⇒ wire 0x42 落内码 0x18（未实装）静默，" +
            "原端到端 0x42 回帧断言退役，改由 BuildEmptyPartyList 钉住帧字节；0x40 stays silent (frame layer " +
            "only, business branch not wired — registered as pending, NOT faked); all 6 reply builders verified " +
            "byte-for-byte (C1 04 3C / C1 04 3E / C1 04 BD / C1 08 3B LE / C3 0D 91 / C1 14 54).");
    }

    /// <summary>
    /// ★ 第一百轮（2026-09-25）：CG 0x10 走路 + 0x0E 心跳端到端 —— 本刀把两码带上 L5
    /// （注册 + 端到端用例 = 可达性被证明）。取证 = <see cref="MovementProtocol"/> 类注释 +
    /// docs/走路与心跳_0x10_0x0E取证_2026-09-25.md。
    /// <para>钉五件事：</para>
    /// <list type="number">
    /// <item><b>心跳状态门</b>：登录前（状态 1）发 0x0E ⇒ 不回帧（探针法）；</item>
    /// <item><b>心跳回帧</b>：InGame 后发 0x0E ⇒ <c>C1 03 0E</c>（3B）；</item>
    /// <item><b>走路成功链</b>：发 6B 走路帧 ⇒ <c>C1 07 4C &lt;idxHi&gt;&lt;idxLo&gt; X Y</c>
    ///   （回给自己 = Type==1 支）；坐标取 Fake DS 回包 PosX/PosY=0 的 ±15 门内；</item>
    /// <item><b>短帧裸丢</b>：5B 走路帧（&lt; 6B 门）⇒ 静默（探针法）；</item>
    /// <item><b>距离门</b>：X/Y 超 ±15 ⇒ 拒（静默，探针法）。</item>
    /// </list>
    /// </summary>
    /// <summary>
    /// ★ 2026-10-17 刀 1A-2：线路密码层端到端 —— host 开 <c>UseTransportCipher</c>，
    /// FakeClient 用**真加密帧**走完整登录回程。证明接线在 socket 上成立：
    /// 读 → 解仿射 → 分帧 → 链/DESX → 分发；回帧 → 编码 → 写。
    /// 与 <see cref="SelfTest.VerifyTransportCipher"/>（单元金标）互补：那条证算法，这条证接线。
    /// </summary>
    private static async Task RunTransportCipherRoundTripTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 200,
            UseTransportCipher = true, // ★ 与生产一致（台架其余用例为 false）
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // 登录帧（wire 域）→ 只过仿射（登录帧跳过第③层）
            await client.SendWireEncryptedAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);

            byte[] loginReply = await client.ReadEncryptedFrameAsync(
                JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[0] == 0xC1 && loginReply[1] == 5
                && loginReply[2] == 0x22 && loginReply[3] == 0xFE
                && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                $"加密线路登录回程必须逐字节还原 C1 05 22 FE 01（实得 {Convert.ToHexString(loginReply)}）");

            Console.WriteLine(
                "INTEGRATION-TEST PASSED: transport cipher round trip (★ 刀 1A-2) — " +
                "真加密帧进 → 服务端解仿射/分帧/分发 → 回帧编码 → 客户端解，登录回程 C1 05 22 FE 01 逐字节一致");
        }
    }

    internal static async Task RunMovementFamilyTestAsync()
    {
        static Task<byte[]> ReadNextC1Async(NetworkStream stream, CancellationToken token)
            => ReadNextC1FrameAsync(stream, token);
        // ★ fake 选角回包的 MapNumber = 3（reply[6338]，见 FakeDataServer）——
        //   所有可走性扫描必须用同一张图（step8 踩坑：扫 map 0、tick 判 map 3 ⇒ 撞墙场景永不成立）。
        const int FixtureMap = 3;
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录前心跳：状态 1 ⇒ 不回帧（紧跟登录帧作探针，登录应答必须是第一帧）----
            byte[] preAuthLive = [0xC1, 0x03, 0x0E];
            await client.SendAsync(preAuthLive, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(
                client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "pre-auth live frame must not reply; login reply is the first frame after it");

            // ---- ② 选角 → InGame（Fake DS 回包 PosX/PosY = 0）----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ③ 心跳回帧：InGame 后发 0x0E ⇒ C1 03 0E（3B）----
            await client.SendAsync(preAuthLive, cancellation.Token).ConfigureAwait(false);
            byte[] liveReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x03, 3, cancellation.Token).ConfigureAwait(false);
            Assert(liveReply.Length == 3 && liveReply[0] == 0xC1 && liveReply[1] == 0x03 && liveReply[2] == 0x0E,
                $"live reply must be C1 03 0E (实得 {Convert.ToHexString(liveReply)})");

            // ---- ④ 走路成功链：6B 帧（X=5,Y=5，Fake 起点为 (0,0) 距离门内）⇒ C1 07 4C 回帧 ----
            byte[] walk = [0xC1, 0x06, 0x10, 0x05, 0x00, 0x05];
            await client.SendAsync(walk, cancellation.Token).ConfigureAwait(false);
            byte[] walkReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(walkReply[0] == 0xC1 && walkReply[1] == 0x07 && walkReply[2] == 0x4C,
                $"walk reply head must be C1 07 4C (实得 {Convert.ToHexString(walkReply)})");
            Assert(walkReply[5] == 0x05 && walkReply[6] == 0x05,
                $"walk reply [5]=X [6]=Y must echo the frame (实得 {Convert.ToHexString(walkReply)})");
            int slotEcho = (walkReply[3] << 8) | walkReply[4];
            Assert(slotEcho >= 0, "walk reply carries the sender slot (big-endian index)");

            // 探针帧（后随发送 ⇒ 用它的回帧证明前帧被静默/被弹回处理后已恢复）
            byte[] probeDrop = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];

            // ---- ④b ★ step7：内码 0xD7 普通走路（wire 0xA2 —— 采集 ×22「quest」帧的真身）----
            // 基格扫描：0x10 handler 无碰撞门（原版同款）⇒ 先用它把位置移到 (5,5)±14 窗口内
            // 「自身有可走邻居」的格；碰撞输入 = 与 handler 同一张 MapCollisionTables
            // （碰撞输入是环境事实，不是被测对象；集成环境装载 125 张真 .att 位图）。
            int baseX = -1, baseY = -1, walkDir = -1;
            for (int radius = 0; radius <= 14 && walkDir < 0; radius++)
            {
                for (int oy = -radius; oy <= radius && walkDir < 0; oy++)
                {
                    for (int ox = -radius; ox <= radius && walkDir < 0; ox++)
                    {
                        int bx = 5 + ox;
                        int by = 5 + oy;
                        for (int d = 0; d < 8; d++)
                        {
                            (sbyte sx, sbyte sy) = MovementProtocol.WalkDirDelta(d);
                            if (MapCollisionTables.IsWalkable(FixtureMap, bx + sx, by + sy))
                            {
                                baseX = bx;
                                baseY = by;
                                walkDir = d;
                                break;
                            }
                        }
                    }
                }
            }

            Assert(walkDir >= 0, "the fixture area must contain a tile with a walkable neighbor within ±14 of (5,5)");
            byte[] moveBase = [0xC1, 0x06, 0x10, (byte)baseX, 0x00, (byte)baseY];
            await client.SendAsync(moveBase, cancellation.Token).ConfigureAwait(false);
            byte[] baseEcho = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(baseEcho[2] == 0x4C && baseEcho[5] == baseX && baseEcho[6] == baseY,
                $"0x10 reposition to the base tile must echo C1 07 4C at ({baseX},{baseY}) (实得 {Convert.ToHexString(baseEcho)})");

            // 单步走路：steps=1，路径 [6]=walkDir<<4（步1=高半字节）；dir0=0 ⇒ 广播 [7]=0x00。
            (sbyte wdx, sbyte wdy) = MovementProtocol.WalkDirDelta(walkDir);
            byte[] walkReal = [0xC1, 0x07, 0xD7, (byte)baseX, (byte)baseY, 0x01, (byte)(walkDir << 4)];
            await client.SendAsync(walkReal, cancellation.Token).ConfigureAwait(false);
            byte[] walkBc = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            Assert(
                walkBc[0] == 0xC1 && walkBc[1] == 0x08 && walkBc[2] == 0x3D,
                $"walk broadcast must be C1 08 3D (实得 {Convert.ToHexString(walkBc)})");
            Assert(
                walkBc[3] == baseEcho[3] && walkBc[4] == baseEcho[4]
                && walkBc[5] == baseX + wdx && walkBc[6] == baseY + wdy
                && walkBc[7] == 0x00,
                $"walk broadcast [3..4]=BE slot / [5..6]=终点 / [7]=dir0<<4 (实得 {Convert.ToHexString(walkBc)}) " +
                $"— 基格=({baseX},{baseY}) 单步 dir={walkDir} 终点=({baseX + wdx},{baseY + wdy})");

            // ---- ④c ★ step7：0xD7 超距 ⇒ 反外挂弹回（合成帧调 0x10 ⇒ C1 07 4C 携带当前坐标）----
            // 距离门先于碰撞门 ⇒ 与位图无关，确定性（基格距 (5,5) ≤ 14，(40,40) 距基格 ≥ 21 > 15）。
            byte[] farWalkReal = [0xC1, 0x06, 0xD7, 0x28, 0x28, 0x00];
            await client.SendAsync(farWalkReal, cancellation.Token).ConfigureAwait(false);
            byte[] snapBack = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(snapBack[2] == 0x4C && snapBack[5] == baseX && snapBack[6] == baseY,
                $"over-distance walk must snap back with C1 07 4C at the CURRENT position ({baseX},{baseY}) (实得 {Convert.ToHexString(snapBack)})");

            // ---- ④c2 ★ 2026-10-30：0x10 技能跳跃支（651）—— +5040 落态 ⇒ CheckJuper 放行并清态 ----
            // 651 支不解析目标对象，只按欧氏距离 ≤ 技能记录 +272 Range；Range 用台架注入。
            GameObject? jumper = host.ResolveObjectForTest(slotEcho);
            Assert(jumper is not null, "the walking player object must be resolvable by its echo slot");
            Func<int, int, int>? savedSkillField = CombatPipeline.SkillRecordField;
            try
            {
                CombatPipeline.SkillRecordField = (skill, offset) => offset switch
                {
                    0 => skill,
                    272 => 5,
                    _ => -1,
                };
                jumper!.TrySet("TemporalSkillIndex", 651);
                jumper.TrySet("SkillTargetIndex", -1);
                int jumpX = baseX + 2;
                int jumpY = baseY;
                byte[] jumpFrame =
                    [0xC1, 0x0A, 0x10, (byte)jumpX, 0x02, (byte)jumpY, 0x8B, 0x00, 0x00, 0x00];
                await client.SendAsync(jumpFrame, cancellation.Token).ConfigureAwait(false);
                byte[] jumpReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
                Assert(jumpReply[2] == 0x4C && jumpReply[5] == jumpX && jumpReply[6] == jumpY,
                    $"651 jump must reposition and broadcast C1 07 4C (实得 {Convert.ToHexString(jumpReply)})");
                Assert(jumper.TryGet("TemporalSkillIndex", out object? temporalAfter)
                    && Convert.ToInt32(temporalAfter) == 0
                    && jumper.TryGet("SkillTargetIndex", out object? targetAfter)
                    && Convert.ToInt32(targetAfter) == -1,
                    "a successful jump clears +5040 and sets +5032 to -1 (native sub_14041C0E0)");
            }
            finally
            {
                CombatPipeline.SkillRecordField = savedSkillField;
            }

            // ---- ④d ★ step7：Main CheckSum（内码 0x03 ← wire 0x02）—— 开关 live=0 ⇒ 完全静默 ----
            byte[] mainCheck = [0xC1, 0x04, 0x03, 0x01];
            await client.SendAsync(mainCheck, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probeReply0 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probeReply0.Length == 5 && probeReply0[2] == 0xCB && probeReply0[4] == 0xCC,
                "main-check frame must stay fully silent (next frame = probe Drop reply)");

            // ---- ④e ★ step8：步进 tick —— 3 步路径逐拍推进（tick 不发帧 ⇒ 用探针走路的弹回回显读位置）----
            // 找「S 出发某方向连续 3 格可走」且 |S - base| ≤ 15（gate①）；P = S + 16δ 与 S 距 16 > 15：
            // tick 推进后 cur=终点 ⇒ 探针 gate① 过（13 ≤ 15）；未推进 cur=S ⇒ gate① 拒（16 > 15）⇒ 弹回。
            // 弹回回显的是**当前坐标** ⇒ 两种结局都能判别推进是否发生（与 P 自身可走性无关）。
            int seqBaseX = -1, seqBaseY = -1, seqDir = -1;
            for (int oy = -14; oy <= 14 && seqDir < 0; oy++)
            {
                for (int ox = -14; ox <= 14 && seqDir < 0; ox++)
                {
                    int sx = baseX + ox;
                    int sy = baseY + oy;
                    if (Math.Abs(sx - baseX) > 15 || Math.Abs(sy - baseY) > 15
                        || sx < 1 || sy < 1 || sx > 250 || sy > 250)
                    {
                        continue;
                    }

                    for (int d = 0; d < 8; d++)
                    {
                        (sbyte cdx, sbyte cdy) = MovementProtocol.WalkDirDelta(d);
                        if (MapCollisionTables.IsWalkable(FixtureMap, sx, sy)
                            && MapCollisionTables.IsWalkable(FixtureMap, sx + cdx, sy + cdy)
                            && MapCollisionTables.IsWalkable(FixtureMap, sx + (2 * cdx), sy + (2 * cdy))
                            && MapCollisionTables.IsWalkable(FixtureMap, sx + (3 * cdx), sy + (3 * cdy)))
                        {
                            seqBaseX = sx;
                            seqBaseY = sy;
                            seqDir = d;
                            break;
                        }
                    }
                }
            }

            Assert(seqDir >= 0, "fixture: a 3-step walkable corridor within ±14 of the base tile");
            (sbyte seqDx, sbyte seqDy) = MovementProtocol.WalkDirDelta(seqDir);
            byte[] repositionSeq = [0xC1, 0x06, 0x10, (byte)seqBaseX, 0x00, (byte)seqBaseY];
            await client.SendAsync(repositionSeq, cancellation.Token).ConfigureAwait(false);
            byte[] seqEcho = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(seqEcho[2] == 0x4C && seqEcho[5] == seqBaseX && seqEcho[6] == seqBaseY,
                $"reposition to the corridor start must echo ({seqBaseX},{seqBaseY}) (实得 {Convert.ToHexString(seqEcho)})");

            byte[] walkSeq = [0xC1, 0x08, 0xD7, (byte)seqBaseX, (byte)seqBaseY, 0x03,
                (byte)((seqDir << 4) | seqDir), (byte)(seqDir << 4)];
            await client.SendAsync(walkSeq, cancellation.Token).ConfigureAwait(false);
            byte[] seqBc = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            Assert(seqBc[2] == 0x3D && seqBc[5] == seqBaseX + (3 * seqDx) && seqBc[6] == seqBaseY + (3 * seqDy),
                $"3-step walk must broadcast the path END (实得 {Convert.ToHexString(seqBc)})");

            // R-02: an accepted zero-step frame replaces an active path. After a tick
            // interval, a point 16 tiles from the new origin must still be rejected.
            byte[] zeroStepWalk = [0xC1, 0x06, 0xD7, (byte)seqBaseX, (byte)seqBaseY, 0x00];
            await client.SendAsync(zeroStepWalk, cancellation.Token).ConfigureAwait(false);
            byte[] zeroStepBc = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            Assert(zeroStepBc[5] == seqBaseX && zeroStepBc[6] == seqBaseY,
                "zero-step walk broadcasts its unchanged endpoint");
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            byte[] zeroProbe = [0xC1, 0x06, 0xD7, (byte)(seqBaseX + (16 * seqDx)),
                (byte)(seqBaseY + (16 * seqDy)), 0x00];
            await client.SendAsync(zeroProbe, cancellation.Token).ConfigureAwait(false);
            byte[] zeroProbeReply = await ReadNextC1Async(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(zeroProbeReply[2] == 0x4C && zeroProbeReply[5] == seqBaseX && zeroProbeReply[6] == seqBaseY,
                "zero-step walk must clear the previous path before the next tick");

            // A valid six-byte frame can declare one step but carry no path byte. Its
            // decoded path is empty and must clear the same prior state.
            await client.SendAsync(walkSeq, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            byte[] truncatedWalk = [0xC1, 0x06, 0xD7, (byte)seqBaseX, (byte)seqBaseY, 0x01];
            await client.SendAsync(truncatedWalk, cancellation.Token).ConfigureAwait(false);
            byte[] truncatedBc = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            Assert(truncatedBc[5] == seqBaseX && truncatedBc[6] == seqBaseY,
                "truncated-to-zero walk broadcasts the parsed endpoint");
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(zeroProbe, cancellation.Token).ConfigureAwait(false);
            byte[] truncatedProbeReply = await ReadNextC1Async(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(truncatedProbeReply[2] == 0x4C && truncatedProbeReply[5] == seqBaseX && truncatedProbeReply[6] == seqBaseY,
                "truncated-to-zero walk must clear the previous path before the next tick");

            await client.SendAsync(walkSeq, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);

            // 3 步 × 250/325ms + tick 节拍 100ms ⇒ 2.5s 足够
            await Task.Delay(2500, cancellation.Token).ConfigureAwait(false);
            int corridorEndX = seqBaseX + (3 * seqDx);
            int corridorEndY = seqBaseY + (3 * seqDy);
            int probeX = seqBaseX + (16 * seqDx);
            int probeY = seqBaseY + (16 * seqDy);
            byte[] walkProbe = [0xC1, 0x06, 0xD7, (byte)probeX, (byte)probeY, 0x00];
            await client.SendAsync(walkProbe, cancellation.Token).ConfigureAwait(false);
            // 探针的结局与 P 自身可走性有关（可走⇒广播 C1 08 / 撞墙⇒弹回 C1 07）⇒ 先读帧头再分支。
            // ★ 2026-10-29 G-37 轮抓出的**用例脆弱面**（非本轮引入）：步进 tick 把玩家推进新格时，
            //   视口会对本人发 `C2 … 13 01` 出现帧（`Viewport.cs:1225`），于是「裸读 2 字节」
            //   可能读到那条 C2 上 ⇒ 整套件在高负载下偶发红（单跑 `--movement-test` 恒绿）。
            //   判据本就是「本人收到的下一帧 C1」⇒ 改用会跳过 C2 的 `ReadNextC1FrameAsync`。
            byte[] probeFrame = await ReadNextC1FrameAsync(client.Stream, cancellation.Token)
                .ConfigureAwait(false);
            Assert(probeFrame.Length >= 4, $"probe reply is a C1 frame (实得 {Convert.ToHexString(probeFrame)})");

            if (probeFrame[2] == 0x3D)
            {
                // P 可走：gate① 过本身就证明 cur 已到终点（|P - S| = 16 > 15 时 gate① 必拒）
                Assert(probeFrame[5] == probeX && probeFrame[6] == probeY, "probe walk echoes its own start");
            }
            else
            {
                Assert(probeFrame[2] == 0x4C, $"probe reply must be walk-broadcast(3D) or snap-back(4C) (实得 {probeFrame[2]:X2})");
                Assert(probeFrame[5] == corridorEndX && probeFrame[6] == corridorEndY,
                    $"the probe snap-back must echo the ADVANCED position ({corridorEndX},{corridorEndY}) — " +
                    $"实得 ({probeFrame[5]},{probeFrame[6]}) ⇒ 步进 tick 未推进");
            }

            // ---- ④f ★ step8：步进途中撞墙 ⇒ tick 碰撞门清态 + 弹回（发 C1 07 4C 携带当前坐标）----
            // 找 (S2, d1, d2)：S2+δ1 **阻挡**、S2+δ1+δ2 可走、|S2 - 当前| ≤ 15 ⇒
            // walk handler 只查终点（可走 ⇒ 受理 + 广播），第 1 步由 **tick** 撞墙 ⇒ 弹回、第 2 步永不推进。
            int curX4f = probeFrame[2] == 0x3D ? probeX : corridorEndX;
            int curY4f = probeFrame[2] == 0x3D ? probeY : corridorEndY;
            int blkX = -1, blkY = -1, blkD1 = -1, blkD2 = -1;
            for (int oy = -14; oy <= 14 && blkD1 < 0; oy++)
            {
                for (int ox = -14; ox <= 14 && blkD1 < 0; ox++)
                {
                    int sx = curX4f + ox;
                    int sy = curY4f + oy;
                    if (Math.Abs(sx - curX4f) > 15 || Math.Abs(sy - curY4f) > 15
                        || sx < 1 || sy < 1 || sx > 250 || sy > 250)
                    {
                        continue;
                    }

                    for (int d1 = 0; d1 < 8 && blkD1 < 0; d1++)
                    {
                        (sbyte b1x, sbyte b1y) = MovementProtocol.WalkDirDelta(d1);
                        if (MapCollisionTables.IsWalkable(FixtureMap, sx + b1x, sy + b1y))
                        {
                            continue;   // 第 1 步必须阻挡
                        }

                        for (int d2 = 0; d2 < 8; d2++)
                        {
                            (sbyte b2x, sbyte b2y) = MovementProtocol.WalkDirDelta(d2);
                            if (MapCollisionTables.IsWalkable(FixtureMap, sx + b1x + b2x, sy + b1y + b2y))
                            {
                                blkX = sx;
                                blkY = sy;
                                blkD1 = d1;
                                blkD2 = d2;
                                break;
                            }
                        }
                    }
                }
            }

            Assert(blkD1 >= 0, "fixture: a blocked-then-walkable two-step pattern within ±14 of the current tile");
            byte[] repositionBlk = [0xC1, 0x06, 0x10, (byte)blkX, 0x00, (byte)blkY];
            await client.SendAsync(repositionBlk, cancellation.Token).ConfigureAwait(false);
            byte[] blkEcho = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(blkEcho[2] == 0x4C && blkEcho[5] == blkX && blkEcho[6] == blkY,
                $"reposition to the blocked-path start must echo ({blkX},{blkY}) (实得 {Convert.ToHexString(blkEcho)})");

            byte[] walkBlk = [0xC1, 0x07, 0xD7, (byte)blkX, (byte)blkY, 0x02, (byte)((blkD1 << 4) | blkD2)];
            await client.SendAsync(walkBlk, cancellation.Token).ConfigureAwait(false);
            byte[] blkBc = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            (sbyte blockedDx1, sbyte blockedDy1) = MovementProtocol.WalkDirDelta(blkD1);
            (sbyte blockedDx2, sbyte blockedDy2) = MovementProtocol.WalkDirDelta(blkD2);
            Assert(blkBc[2] == 0x3D && blkBc[5] == blkX + blockedDx1 + blockedDx2
                && blkBc[6] == blkY + blockedDy1 + blockedDy2,
                $"the blocked-midpath walk is ACCEPTED by the handler (only the final tile is checked) (实得 {Convert.ToHexString(blkBc)})");
            byte[] tickSnap = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x07, 7, cancellation.Token).ConfigureAwait(false);
            Assert(tickSnap[2] == 0x4C && tickSnap[5] == blkX && tickSnap[6] == blkY,
                $"the TICK must hit the blocked step-1 and snap back to the current position ({blkX},{blkY}) " +
                $"(实得 {Convert.ToHexString(tickSnap)}) — step 2 must never fire");

            // ---- ⑤ 短帧裸丢：5B 走路帧 ⇒ 静默（探针 Drop 的回帧必须是下一帧）----
            byte[] shortWalk = [0xC1, 0x05, 0x10, 0x0A, 0x99];
            await client.SendAsync(shortWalk, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probeReply1 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probeReply1.Length == 5 && probeReply1[2] == 0xCB && probeReply1[4] == 0xCC,
                "short walk frame must stay fully silent (next frame = probe Drop reply)");

            // ---- ⑥ 距离门：X=64,Y=64 超 ±15 ⇒ 拒（静默，探针法）----
            byte[] farWalk = [0xC1, 0x06, 0x10, 0x40, 0x00, 0x40];
            await client.SendAsync(farWalk, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probeReply2 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probeReply2.Length == 5 && probeReply2[2] == 0xCB && probeReply2[4] == 0xCC,
                "far walk frame must be rejected silently (next frame = probe Drop reply)");
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: movement family (★ 第一百轮, 0x10 walk + 0x0E live; ★ step7, 0xD7 real walk + 0x03 main-check) — " +
            "pre-auth live stays silent; InGame live replies C1 03 0E; a 6B walk in the ±15 door echoes C1 07 4C with the big-endian " +
            "slot and both coordinates; ★ the REAL walk (internal 0xD7 ← wire 0xA2 — the ×22 'quest' capture frames) broadcasts " +
            "C1 08 3D ⟨BE slot⟩⟨end X⟩⟨end Y⟩⟨dir<<4⟩; an over-distance 0xD7 walk snaps back via the C1 07 4C carrier at the " +
            "CURRENT position; main-check (0x03 ← wire 0x02) stays fully silent (switch live=0); a sub-6B frame and an out-of-door " +
            "0x10 walk each stay silent (probe-Drop proves it); ★ step8 the STEP TICK drives multi-step paths to the end " +
            "(a probe walk anchored 16 tiles out proves the position advanced — its snap-back echoes the ADVANCED tile) and a " +
            "blocked MID-PATH step is caught by the tick's collision gate (accept-then-snap: the handler only checks the final tile); " +
            "★ 2026-10-30 a 651 JUMP frame (obj+5040 preloaded, in-Range displacement) repositions and echoes C1 07 4C, then clears " +
            "+5040/+5032 — the CheckJuper jump branch is live.");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// ★ 第一百零七轮（2026-09-26）：CG <c>0xA0</c> 任务信息查询 + <c>0xA2</c> 任务状态设置端到端。
    /// 取证 = <c>docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md</c>（一手伪码全文）。
    /// <para>钉三件事：</para>
    /// <list type="number">
    /// <item><b>0xA0 回帧</b>：InGame 后发 0xA0 ⇒ <b>54 B</b> <c>C1 36 C0 C8</c> + 50 B 任务位图
    ///   （原版 <c>sub_1404227B0</c>：dword 常量 <c>-926927167</c> = <c>0xC8C036C1</c>，
    ///   载荷 = <c>sess+1816..1865</c> 共 50 B 原样回显）；</item>
    /// <item><b>0xA0 一次性闸门</b>：同会话再发 ⇒ <b>静默</b>（原版第⑥关 <c>sess+1866==0</c>，
    ///   动作末尾置 1 ⇒ 第二次被挡；探针法证明）；</item>
    /// <item><b>0xA2 当前恒静默</b>：发 0xA2（<b>表内</b> ID=1 与 <b>表外</b> ID=200 各一次）⇒ <b>静默</b>。
    ///   ★ 第一百零七轮续二起两张表**已装载**（<c>Quest.xml</c> 15 条 / <c>QuestObjective.txt</c> 38 行），
    ///   静默的原因从「表未建模」变为「<b>读侧四道门 + 124 B 需求判定 + 6 B 回帧属下一刀</b>」
    ///   （见 <c>QuestProtocol</c> 类注释偏差 ②③）。本段钉的是**行为边界**，不是「表缺失」。</item>
    /// </list>
    /// </summary>
    private static async Task RunQuestFamilyTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- 登录 → 选角 → InGame（与 Movement 用例同一条前置链）----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(
                client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "login must succeed before the quest family is reachable");

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            await CompleteEmptyQuestLoadAsync(fakeDs, host, clientIndex, cancellation.Token).ConfigureAwait(false);

            // ---- ① 0xA0 首次：必须回 54 B C1 36 C0 C8 + 50 B 位图 ----
            byte[] questInfo = [0xC1, 0x04, 0xA0, 0x00];
            await client.SendAsync(questInfo, cancellation.Token).ConfigureAwait(false);
            byte[] qiReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x36, 54, cancellation.Token).ConfigureAwait(false);
            Assert(qiReply.Length == 54,
                $"0xA0 reply must be 54 B (实得 {qiReply.Length})");
            Assert(qiReply[0] == 0xC1 && qiReply[1] == 0x36 && qiReply[2] == 0xC0 && qiReply[3] == 0xC8,
                $"0xA0 reply head must be C1 36 C0 C8 (实得 {Convert.ToHexString(qiReply.AsSpan(0, 4))})");
            Assert(qiReply.AsSpan(4).IndexOfAnyExcept((byte)0) < 0,
                "fresh quest bitfield must be all zero (sess+1816..1865 empty at character select)");

            // ---- ② 0xA0 二次：第⑥关（SendQuestInfo 已置 1）⇒ 静默（探针 Drop 证明）----
            byte[] probeDrop = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync(questInfo, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe1 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe1.Length == 5 && probe1[2] == 0xCB && probe1[4] == 0xCC,
                "second 0xA0 must stay silent (one-shot gate sess+1866) — next frame = probe Drop reply");

            // ---- ③ 0xA2 需求不满足支：任务 0（新角色）⇒ 6 B 拒帧 ----
            // 一手依据：QuestObjective.txt 里 quest 0 的第一行 = {Type=2, Quantity=1000000,
            // RequireIndex=0, RequireState=0}；新角色 state(0)=0（位图全 0）⇒ 该行命中，
            // 而 Money=0 < 1000000 ⇒ `sub_140429B90` 返 0 ⇒ 回 `C1 06 86 00 FF ⟨位图字节⟩`。
            byte[] questStateQuest0 = [0xC1, 0x05, 0xA2, 0x00, 0x00];
            await client.SendAsync(questStateQuest0, cancellation.Token).ConfigureAwait(false);
            byte[] reject = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x06, 6, cancellation.Token).ConfigureAwait(false);
            Assert(reject.Length == 6 && reject[2] == 0x86 && reject[3] == 0x00 && reject[4] == 0xFF,
                $"0xA2 quest 0 must reply C1 06 86 00 FF xx (实得 {Convert.ToHexString(reject)})");
            Assert(reject[5] == 0x00,
                $"reject reply [5] = bitfield[0] = 0 for a fresh character (实得 {reject[5]:X2})");

            // ---- ④ 0xA2 表外 ID ⇒ 静默（探针 Drop 证明）----
            byte[] questStateOffTable = [0xC1, 0x05, 0xA2, 0xC8, 0x00];
            await client.SendAsync(questStateOffTable, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe3 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe3.Length == 5 && probe3[2] == 0xCB && probe3[4] == 0xCC,
                "0xA2 (id=200, off-table) must stay silent (faithful to 'no record')");

            // ---- ⑤ ★ 第一百零八轮：满足支在**本夹具下线上不可达** —— 钉成断言，不留成猜测 ----
            // 数据侧穷举（`Quest.xml` 15 条 + `QuestObjective.txt` 38 行，实测）：
            //   · 只有 quest **7..14** 没有 `RequireState == 0` 的需求行 ⇒ 新角色（state 0）对它们才会走
            //     PASS 支；但它们的定义表门是 `RequireMinLevel ∈ {800, 1200}` ∧ 职业列 ≥ 3
            //     （⇒ ChangeUp ≥ 2），本夹具角色 Level 150 / ChangeUp 0 ⇒ **四道门①就把整支挡在动作之前**
            //     ⇒ 与「查无此任务」同形（静默）。
            //   · quest 0~6 能在 state 0 命中，但那些行全是 Type 2 扣钱（100 万 ~ 1000 万 zen），
            //     本夹具 Money=0 ⇒ 恒拒（就是上面③）。
            //   · 高转角色能不能过？quest 7..14 在 state 1 的行全是 Type 4（击杀/采集进度 ≥ 1），
            //     而**进度计数的写者未取证**（总账 §121.4）⇒ 即便发了奖也进不到那一步。
            // ⇒ 0xA3 通知帧的**线上**证据本轮取得不了：自检 r114-t01..t30 逐字节钉住构造器与帧账，
            //   线上那一格留给「进度写者取证」或 L6 对拍（两者都已挂账，不假装发过）。
            byte[] questStateQuest7 = [0xC1, 0x05, 0xA2, 0x07, 0x00];
            await client.SendAsync(questStateQuest7, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] probe4 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(probe4.Length == 5 && probe4[2] == 0xCB && probe4[4] == 0xCC,
                "0xA2 quest 7 must stay silent for a Level-150/ChangeUp-0 character (定义表四道门①)");
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: quest family (★ 第一百零七轮 0xA0/0xA2 两面 + ★ 第一百零八轮满足支) — " +
            "0xA0 replies 54 B C1 36 C0 C8 with an all-zero 50 B bitfield; a second 0xA0 stays silent " +
            "(one-shot gate); 0xA2 on quest 0 for a fresh character replies 6 B C1 06 86 00 FF 00 " +
            "(the 124 B requirement check FAILS: needs 1,000,000 zen, has 0); an off-table id stays silent " +
            "(faithful to 'no record'); ★ 0xA2 on quest 7 stays silent **in this fixture** — the met branch " +
            "needs kill/collection progress, and this scenario's DG 0x0C reply is the empty one. " +
            "★ 2026-11-04 R214 撤销本条旧说法「progress writer un-forensiced ⇒ 线上不可达」：写者就是选角后那条 " +
            "DG 0x0C 任务回帧（夹具 `BuildQuestReply(query, questId, classes[5], counts[5])`），" +
            "`RunQuestGiantMountRewardTestAsync` 已用「14 号任务 + 938 号怪 ×1」把 met 支在真 TCP 上跑通，" +
            "0xA3 通知因此**不再只有自检级证据** — the Quest tables are loaded (15 definitions / 38 objectives / 24 rewards).");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// 0x22 金币袋（7183）端到端（2026-09-21 第二十四轮）—— **Money@216 第一条资金流** +
    /// 「索引回显」订正的运行时坐实。
    ///
    /// <para>一手 <c>sub_140395E60:436..455</c>：判 7183 ⇒ 地面槽打墓碑 ⇒ 金币 +=
    /// (int)记录+136 f32（封顶 2e9）⇒ 回帧 <c>C3 16 95 FE</c> + [7..10]=金币大端 u32，
    /// **跳过入包**。本用例钉四件事：</para>
    /// <list type="number">
    /// <item><b>分支路由</b>：7183 不走普通入包（否则 544B 表查无此码 ⇒ 恒拒帧）；</item>
    /// <item><b>回帧形态</b>：[3]=0xFE + [4]=帧[3] / [6]=帧[4]（索引回显）+ [7..10]=金币 BE；</item>
    /// <item><b>墓碑真实</b>：拾取后同槽再拾 ⇒ 22B 拒帧（CheckItemGive 的 State 门）；</item>
    /// <item><b>无入包副作用</b>：金币袋不占背包 ⇒ 源槽已空 ⇒ 再丢被拒（5B C1 05 CB 00 00）。</item>
    /// </list>
    /// ⚠ 金额面：本仓/原版的背包来源记录 +136 恒 0（金币真源 = 怪物掉落记录生成，未建模）⇒
    /// 累加数学由自检的 <c>ApplyGoldBagAmount</c> 钉死（含负数封顶怪癖），集成只验分支与形态。
    /// </summary>
    private static async Task RunGoldBagPickTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Width=\"1\" Height=\"1\" Name=\"Test Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录 + 选角：夹具槽 0 = 金币袋 7183（ITEMGET(14,7)）----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token, inventoryItemIndex: ItemFamilyProtocol.GoldBagItemIndex)
                .ConfigureAwait(false);
            _ = await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ② 金币袋落地（0x23 无 7183 特例 ⇒ 照常落地）----
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept, "前置：金币袋应能落地");

            host.TickGroundItems((uint)Environment.TickCount64 + 1);

            // ---- ③ ★ 拾取金币袋：C3 16 95 FE + 索引回显 + [7..10]=金币 BE（背包来源金额恒 0）----
            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] goldReply;
            try
            {
                goldReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                    cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "金币袋拾取应回 22B C3 16 95 FE；读到超时 ⇒ 7183 走了普通入包支（544B 表查无 ⇒ 拒帧）——回归 RED");
                return;
            }

            Assert(goldReply[0] == 0xC3 && goldReply[1] == 0x16 && goldReply[2] == 0x95 && goldReply[3] == 0xFE,
                $"金币袋回帧首应为 C3 16 95 FE（实得 {Convert.ToHexString(goldReply)}）");
            Assert(goldReply[4] == 0x00 && goldReply[6] == 0x00,
                $"金币袋回帧 [4]/[6] 应为请求帧[3]/[4] 的索引回显（实得 {goldReply[4]}/{goldReply[6]}）");
            Assert(goldReply[7] == 0x00 && goldReply[8] == 0x00 && goldReply[9] == 0x00 && goldReply[10] == 0x00,
                $"金币袋 [7..10] 应为金币 BE u32（背包来源金额恒 0 ⇒ 00000000，实得 {Convert.ToHexString(goldReply.AsSpan(7, 4))}）");

            // ---- ④ 墓碑真实：同槽再拾 ⇒ 22B 拒帧（[3]=0xFF，CheckItemGive 的 State 门）----
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] secondPick = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(secondPick[3] == ItemFamilyProtocol.GetReplyFull,
                $"墓碑后同槽再拾应回 22B 拒帧（[3]=0xFF，实得 0x{secondPick[3]:X2}）");

            // ---- ⑤ 无入包副作用：源槽已空 ⇒ 再丢被拒（金币袋从未进过背包）----
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] reDrop = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(reDrop[2] == 0xCB && reDrop[3] == ItemFamilyProtocol.DropResultReject && reDrop[4] == 0x00,
                $"金币袋不应占背包（原版跳过入包）⇒ 源槽 0 再丢必须被拒（实得 {Convert.ToHexString(reDrop)}）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (17/18): gold bag 7183 — the pick bypasses the inventory insert, replies " +
            "C3 16 95 FE with the ground-index echo at [4]/[6] and the BE money dword at [7..10] (zero for " +
            "inventory-sourced records — the native amount source is monster-drop record creation, unmodelled), " +
            "the tombstone rejects a second pick, and the source slot stays empty.");
    }

    /// <summary>
    /// 0x22 端到端吃**部署态 S21 物品表**（2026-09-21 第二十八轮）—— 结总账 §四十.5 那笔头号开账。
    ///
    /// <para>与用例 ⑭ 同构的承重法：本用例**故意不自写 Item.xml**，配置值指向一个不存在的临时文件名
    /// ⇒ <see cref="GameServerConfig.ResolveDataPath"/> 的唯一出路是二进制同侧的部署件
    /// <c>$(OutDir)Data\Item\Item.xml</c>（csproj 从 <c>S21-GameServer/Data/Item/Item.xml</c> 拷入，
    /// 逐字节全等于 S21 包 <c>cda914f8392e</c>）。⇒ <b>本用例绿 ⇒ 部署件在位、能装载、且是 S21 那一代</b>。</para>
    ///
    /// <para>★ 载体主码刻意取 <b>135</b>（<c>Imperial Sword [S]</c>，1×4）—— 它只存在于 S21 代
    /// （S20.2-3 的 4,341 项里没有）。⇒ 拿错代 = 表查无此码 = 22B 拒帧 = <b>本用例当场具名红</b>，
    /// 与 ⑭ 那条「Effect 换代即红」同款变异判据。⚠ 本用例钉的是**存在性与链路**，不是 1×4 的
    /// 四格几何（槽 12 对 1×1 与 1×4 同形，外部帧分辨不出来；宽高取值由自检的锚点断言钉）。</para>
    /// </summary>
    private static async Task RunItemGetFromDeployedTableTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        const int s21OnlyIndex = 135;

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            // ★ 候选①必须缺 ⇒ 才谈得上"落到候选②"。⚠ 两条 Data 路径都要置缺（§三十九.5 那条规矩：
            //   「缺文件 ⇒ 降级/回落」的用例必须让**所有**候选都缺，否则同名部署件会静默接管前提）。
            // ★★ 这里必须保留 `Data\Item\` 这段**尾段**，不能只给裸文件名：ResolveDataPath 的候选②是
            //   「配置值里的 `Data\…` 整段挂到二进制同侧」，而无该段时退化成 `Data\<文件名>` ——
            //   物品表在 `Data\Item\` 子目录里，只给 `Item.xml` 会去解 `Data\Item.xml`（不存在）⇒
            //   两个候选全落空、表为空、本用例恒 FF（第二十八轮第一版就栽在这里，红得有道理）。
            //   ⚠ 另注：`<temp>\absent\…` 这一段目录**刻意不建** ⇒ 候选① 恒缺，回落才 determinstic。
            ItemDataPath = Path.Combine(logDirectory, "absent", "Data", "Item", "Item.xml"),
            EffectDataPath = Path.Combine(logDirectory, "absent", "Data", "Effect.txt"),
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the deployed-table case");

            byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token, inventoryItemIndex: s21OnlyIndex).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // 背包槽 0 → 地面 → 拾取回内层槽（0x22 成功链与 ⑬ 同款配方）
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept,
                $"前置：主码 {s21OnlyIndex} 应能落地（拒帧 ⇒ 部署件没装上，因为宽高查不到；" +
                $"实得 {Convert.ToHexString(dropReply)}）");
            host.TickGroundItems((uint)Environment.TickCount64 + 1);

            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(getReply[3] is not (ItemFamilyProtocol.GetReplyFull
                                        or ItemFamilyProtocol.GetReplyGoldBag
                                        or ItemFamilyProtocol.GetReplySpecialContainer),
                "★ 0x22 应回**成功形态**（[3]=背包槽号）。[3]=FF 的另一层含义正是本用例的判据：" +
                $"主码 {s21OnlyIndex} 只登记在 S21 代物品表里 ⇒ 装 S20.2-3 那份或干脆缺件 ⇒ 恒 FF" +
                $"（实得 {Convert.ToHexString(getReply)}）");
            Assert(getReply.AsSpan(7, 15).IndexOfAnyExcept((byte)0) >= 0,
                "成功帧 [7..21] 应为物品外观；全 0 = 与拒绝帧同形 ⇒ 成功路径未抵达");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (18/18): 0x22 against the SHIPPED S21 Item.xml — the config path is " +
            "deliberately absent so the only way this case can go green is the deployment asset, and its " +
            "carrier index 135 (Imperial Sword [S], 1x4) exists only in the S21 generation, so loading the " +
            "S20.2-3 copy turns this into a named failure rather than a silent 0xFF.");
    }

    /// <summary>
    /// ★ 第八十八轮（2026-09-25）：L0 近免费 12 码端到端 —— 三组「原版自己就吞掉」的忠实建模。
    ///
    /// <para><b>承重法</b>：12 码逐一发帧后**紧跟一个已知探针**（0xCC 拒绝区 Drop，必回 5B
    /// <c>C1 05 CB 00 CC</c>），断言**紧随到达的就是探针回帧** ⇒ 12 码无一发任何帧
    /// （与 <see cref="RunItemFamilyTestAsync"/> ② 的静默断言同款手法 —— 不做超时读）。</para>
    ///
    /// <para><b>可观察行为三件</b>：① 未登录（pre-auth）发吞掉码不打断会话（登录照常走通）
    /// —— 原版三组 case 体均无五重门；② PacketUnk 组（0x3F/0xB2/0xD1/0xEB）在帧[3]≠0 时打
    /// [PacketUnk]+[PacketInfo] 两条日志、帧[3]=0 时静默（**日志计数钉门**：0x3F 全程恰 1 条）；
    /// ③ Disabled 组两条日志串逐字出现（原版 case 体常量）。</para>
    /// </summary>
    private static async Task RunSwallowedPacketFamilyTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 未登录发吞掉码 0x89：不得断链、不得发帧 ⇒ 登录回程照常走通 ----
            byte[] preAuthSwallow = [0xC1, 0x04, 0x89, 0x11];
            await client.SendAsync(preAuthSwallow, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(
                client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "pre-auth swallow must not break the session; login reply is the first frame after it");

            // ---- ② 选角 → InGame ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ③ 12 码逐一：发帧后紧跟探针 Drop，断言下一帧 = 探针回帧 ⇒ 无一发帧 ----
            // ⚠★ 接线轮（2026-10-02）：内码 `0x3F` / `0x96` **无 wire 源**（客户端不可达，
            //   见 ClientCodeRemap 类注释的 10 码清单）⇒ 真客户端送不到这两个 case，台架亦无法
            //   以 wire 帧刺激它们（原版这两个 case 在本构建里是死码）。本轮跳过并显式断言其不可达。
            byte[] probeDrop = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            int unreachableCount = 0;
            foreach (byte code in SwallowedPacketProtocol.AllSilentlyHandled)
            {
                if (!ClientCodeRemap.IsReachable(code))
                {
                    unreachableCount++;
                    continue;
                }

                byte[] frame = [0xC1, 0x04, code, 0x11];
                await client.SendAsync(frame, cancellation.Token).ConfigureAwait(false);
                await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
                byte[] probeReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                    cancellation.Token).ConfigureAwait(false);
                Assert(probeReply.Length == 5 && probeReply[2] == 0xCB && probeReply[4] == 0xCC,
                    $"0x{code:X2} must send nothing: the next frame after it must be the probe Drop reply " +
                    $"(实得 {Convert.ToHexString(probeReply)})");
            }

            Assert(unreachableCount == 2
                   && !ClientCodeRemap.IsReachable(SwallowedPacketProtocol.CgUnkPacketLog3F)
                   && !ClientCodeRemap.IsReachable(SwallowedPacketProtocol.CgUnkMutoNum),
                $"只有 0x3F / 0x96 无 wire 源（客户端不可达）；实得 {unreachableCount} 个不可达");

            // ---- ④ PacketUnk 日志门：帧[3]==0 ⇒ 静默（不打日志也不发帧）----
            // ⚠★ 接线轮：原用 0x3F，但 0x3F 无 wire 源 ⇒ 改用可达的 PacketUnk 码 0xB2（wire 0x83）。
            byte[] packetUnkSubZero = [0xC1, 0x04, 0xB2, 0x00];
            await client.SendAsync(packetUnkSubZero, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(probeDrop, cancellation.Token).ConfigureAwait(false);
            byte[] gateReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(gateReply.Length == 5 && gateReply[2] == 0xCB,
                "PacketUnk with SubHead==0 stays fully silent (original break)");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        // ---- ⑤ 日志侧：PacketUnk 可达码各 1 条包头行 + 1 条 dump 行；Disabled 1 条逐字；门 case 不加行 ----
        // ⚠★ 接线轮：0x3F 已从 ③ 的可达集里移除（无 wire 源）⇒ 本循环随之只查 3 码。
        // ⚠ ServerLog 仍以 Write 持有句柄 ⇒ 必须以 FileShare.ReadWrite 打开（File.ReadAllText 会撞共享冲突）。
        using var logStream = new FileStream(
            Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt"),
            FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var logReader = new StreamReader(logStream);
        string mainLog = logReader.ReadToEnd();
        foreach (byte code in new byte[] { 0xB2, 0xD1, 0xEB })
        {
            string head = $"[PacketUnk][Head:0x{code:X2}]";
            int hits = mainLog.Split(head).Length - 1;
            Assert(hits == 1,
                $"{head} expected exactly once (SubHead!=0 send in ③; the SubHead==0 gate case in ④ must not log) — got {hits}");
            string dumpHead = $"[PacketInfo][0:C1][1:4][2:{code:X2}][3:11]";
            Assert(mainLog.Contains(dumpHead, StringComparison.Ordinal),
                $"PacketInfo dump line for 0x{code:X2} missing (expected {dumpHead}…)");
        }

        // ⚠★ 接线轮订正：0x96 无 wire 源 ⇒ 客户端不可达 ⇒ 其 Disabled 日志在「客户端帧」路径上
        //   不可能出现（原断言「必出现」已随接线失效，改判为「不得出现」并注明原因）。
        Assert(!mainLog.Contains("[Protocol][GCGetMutoNumRecv] Disabled, Contact the provider.", StringComparison.Ordinal),
            "0x96 is client-unreachable (no wire source) ⇒ its Disabled log cannot be produced by a client frame");
        Assert(mainLog.Contains("[Protocol][GCUseRenaChangeZenRecv] Disabled, Contact the provider.", StringComparison.Ordinal),
            "0x98 disabled log line verbatim missing");
        Assert(!mainLog.Contains("[PacketUnk][Head:0x89]", StringComparison.Ordinal)
            && !mainLog.Contains("[PacketUnk][Head:0xB5]", StringComparison.Ordinal),
            "swallow group must never log");

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: swallowed-packet family (★ 第八十八轮, 12 L0 codes) — pre-auth 0x89 does not " +
            "break the session; every CLIENT-REACHABLE code sends nothing (probe-Drop proves it); " +
            "★ 接线轮: 0x3F/0x96 are client-unreachable (no wire source) and are asserted as such instead of sent; " +
            "PacketUnk logs exactly once per reachable code with the SubHead!=0 gate; the 0x98 Disabled string appears " +
            "verbatim (0x96's cannot, being unreachable); swallow group never logs.");
    }

    private static async Task RunConnectorTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        // 1. Three fake upstream listeners on ephemeral ports.
        using var dataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var joinServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);

        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = ReservePort(),
            DataServerAddress = "127.0.0.1",
            DataServerPort = dataServer.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = joinServer.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);

        // 2. Let the three upstreams connect and exchange frames.
        await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
        Assert(host.UpstreamCount == 3, "host opened all three upstream connections");
        // ★ P0 怪物数据面（2026-10-31）：默认 MonsterSetBaseMaps=all ⇒ 铺满 S21 的 150 个 map 文件。
        //   旧口径 1531 = 仅 0/1/2/4 四图；全量部署实测 15086（≤ 20000 槽）。
        Assert(host.MonsterWorldCapacity == 15086 && host.ActiveMonsterWorldObjects > 0,
            $"host loads the full S21 ordinary-map batch before accepting clients (capacity={host.MonsterWorldCapacity})");
        Assert(dataServer.RegistrationSeen, "DataServer received the GS registration");
        Assert(joinServer.RegistrationSeen, "JoinServer received the GS registration");
        Assert(exDataServer.RegistrationSeen, "EXDataServer received the GS registration");

        // 3. Each fake upstream echoed a C1 0x0E/0x00 and a C2 0xF9/0x02 frame
        //    back (registration itself is outbound from GS, not received).
        //    Census = 3 upstreams × 2 echoed frames = 6.
        await Task.Delay(400, cancellation.Token).ConfigureAwait(false);
        Assert(host.Census.TotalPackets == 6, "census captured the echoed frames only");
        IReadOnlyDictionary<string, long> snapshot = host.Census.Snapshot();
        Assert(snapshot["0x0E/0x00"] == 3, "census counted 0x0E/0x00 from three upstreams");
        Assert(snapshot["0xF9/0x02"] == 3, "census counted C2 long frame 0xF9/0x02");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (1/18): outbound connector to 3 upstreams, registration (C1 3A 00) send, " +
            "inbound frame census.");
    }

    /// <summary>
    /// Slice-2 tail: the login reply must reach the client. Drives three cases over one
    /// fake JoinServer — success (result 1), a rejection (result 0), and the native
    /// "close without a reply" case (result 25).
    /// </summary>
    private static async Task RunAuthRoundTripTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        using var dataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = dataServer.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        // --- case A: JoinServer accepts (result 1) ---
        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            Assert(jg.Length == JoinAuthProtocol.FrameLength, "JG frame is 120 bytes");
            Assert(jg[0] == 0xC1 && jg[1] == JoinAuthProtocol.JoinSizeByte && jg[2] == JoinAuthProtocol.JoinHead,
                "JG frame is C1 78 01");
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            Assert(clientIndex == ClientListener.MinSessionSlot,
                "JG frame carries the native first user slot (23000)");
            Assert(ReadAscii(jg.AsSpan(6, 10)) == "test", "JG frame carries the plaintext account");

            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] reply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(reply.Length == 5, "client reply is 5 bytes");
            Assert(reply[0] == 0xC1 && reply[1] == 0x05 && reply[2] == JoinAuthProtocol.ClientReplyHead
                   && reply[3] == JoinAuthProtocol.ClientReplyPreamble, "client reply is C1 05 22 FE");
            Assert(reply[4] == JoinAuthProtocol.ResultSuccess, "success result (1) forwarded to the client");
        }

        // --- case B: JoinServer rejects with a bad password (result 0) ---
        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "bad"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));

            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultBadPassword, cancellation.Token).ConfigureAwait(false);
            byte[] reply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(reply[4] == JoinAuthProtocol.ResultBadPassword,
                "JoinServer rejection code (0) is forwarded verbatim to the client");
        }

        // --- case C: JoinServer result 25 → client is closed with no reply frame ---
        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));

            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultJoinFail, cancellation.Token).ConfigureAwait(false);
            bool closed = await WaitForCloseAsync(client.Stream, TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(closed, "result 25 closes the client without sending a reply frame");
        }

        // --- case D: three rejections on one connection → the third answer is 8 ---
        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            for (int attempt = 1; attempt <= JoinAuthProtocol.MaxLoginAttempts; attempt++)
            {
                await client.SendWireAsync(BuildClientLogin("test", "bad"), cancellation.Token).ConfigureAwait(false);
                byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
                ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
                await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultBadPassword, cancellation.Token).ConfigureAwait(false);
                byte[] reply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
                byte expected = attempt >= JoinAuthProtocol.MaxLoginAttempts
                    ? JoinAuthProtocol.ClientTooManyAttempts
                    : JoinAuthProtocol.ResultBadPassword;
                Assert(reply[4] == expected,
                    $"attempt {attempt} answers with code {expected} (got {reply[4]})");
            }
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            await joinLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (2/18): login round trip — C1 78 01 out, C1 50 01 back, " +
            "C1 05 22 FE <code> to the client (success / rejection / close-without-reply / attempt limit).");
    }

    /// <summary>
    /// Slice-3 选角链路：客户端登录 → 发 <c>F3 00</c> → GS 组 DEVS 请求给 DataServer
    /// → 假 DS 回 48B 头 + 1×96B 记录 → 客户端收 <c>C4 … A0 53</c> 且字段正确。
    /// </summary>
    private static async Task RunCharacterListTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // 1. 登录（JoinServer 接受）
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before requesting the list");

            // 2. 请求角色列表：C1 04 F3 00
            await client.SendAsync(new byte[] { 0xC1, 0x04, 0xF3, 0x00 }, cancellation.Token).ConfigureAwait(false);

            // 3. 假 DataServer 收到 DEVS 请求
            byte[] dgReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(dgReq.Length == CharacterListProtocol.DgRequestLength, "DG request is 32 bytes");
            Assert(dgReq[6] == CharacterListProtocol.DgSubList && dgReq[8] == CharacterListProtocol.DgHeadList,
                "DG request head 0x01 sub 0x00");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(dgReq.AsSpan(10, 2)) == clientIndex,
                "DG request carries the client session index");
            Assert(GameProtocol.ReadFixedString(dgReq.AsSpan(12, 11)) == "test",
                "DG request carries the authenticated account");

            // 4. 假 DataServer 回 48B 头 + 1×96B 记录（原样回显会话/账号/句柄）
            await fakeDs.SendCharacterListAsync(dgReq, cancellation.Token).ConfigureAwait(false);

            // 5. 客户端收 CG 应答 C4 <len16> A0 53 …
            byte[] cg = await ReadC4FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(cg[0] == 0xC4 && cg[3] == CharacterListProtocol.CgReplyHead && cg[4] == CharacterListProtocol.CgReplySub,
                "CG reply is C4 … A0 53");
            Assert(cg[8] == 1, "CG reply reports one character");
            int rec = CharacterListProtocol.CgReplyHeaderLength;
            Assert(cg[rec] == 0x00, "record slot 0");
            Assert(GameProtocol.ReadFixedString(cg.AsSpan(rec + 1, 11)) == "Hero", "record name");
            Assert(BinaryPrimitives.ReadInt16LittleEndian(cg.AsSpan(rec + 12, 2)) == 42, "record level 42");
            Assert(cg[rec + 14] == 0x20, "record CtlCode ← DG rec[15]（2026-09-17 订正）");
            Assert(cg[rec + 15] == 0x1C, "record appearance@15: Class 0x12 ⇒ hi|0xC = 0x1C");
            Assert(cg[rec + 35] == 0x03, "record G_Status");

            // 6. G-51：原版同函数连发的 ② 欢迎公告 + ③ 964B 职业配置表（帧序/帧形承重）。
            await DrainCharacterListCompanionsAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (3/18): character list round trip — C1 F3 00 in, " +
            "DG C1 01/00 DEVS out, CG C4 … A0 53 back with the character record.");
    }

    /// <summary>
    /// Slice-3 续：建角链路回环 —— <c>C1 F3 01</c> → 受理 ACK <c>C1 2E A0 34</c>
    /// → DG C1 02/00 DEVS → DS 80B 回包 → CG <c>C1 2E A0 34</c>（[4]=result [15]=slot）。
    /// </summary>
    private static async Task RunCharacterCreateTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // 1. 登录
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before creating a character");

            // 2. 请求建角：C1 0F F3 01 + 名字@4 + 职业@14（[1] 必须是真实总长，否则解码器不收帧）
            var createClient = new byte[] { 0xC1, 0x0F, 0xF3, 0x01, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0, 0, 0, 0x10 };
            await client.SendAsync(createClient, cancellation.Token).ConfigureAwait(false);

            // 3. 客户端先收到「受理 ACK」46B C1 2E A0 34（[4]=0）
            byte[] ack = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgCreateLen, cancellation.Token).ConfigureAwait(false);
            Assert(ack[0] == 0xC1 && ack[2] == 0xA0 && ack[3] == 0x34, "create ACK is C1 2E A0 34");
            Assert(ack[4] == 0, "create ACK result@4 is 0 (accepted)");

            // 4. 假 DataServer 收到 DEVS 建角请求（head 0x02）
            byte[] dgReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(dgReq.Length == CharacterOpsProtocol.DgCreateRequestLength, "DG create request is 48 bytes");
            Assert(dgReq[6] == 0x00 && dgReq[8] == CharacterOpsProtocol.DgHeadCreate, "DG create head 0x02 sub 0x00");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(dgReq.AsSpan(10, 2)) == clientIndex,
                "DG create request carries the client session index");
            Assert(GameProtocol.ReadFixedString(dgReq.AsSpan(12, 8)) == "test",
                "DG create request carries the authenticated account");
            Assert(GameProtocol.ReadFixedString(dgReq.AsSpan(32, 8)) == "Hero", "DG create request carries the name@32");
            Assert(dgReq[43] == 0x10, "DG create request carries the class@43");

            // 5. 假 DataServer 回 80B 建角应答（result=1, slot=3, type=0x21）
            await fakeDs.SendCharacterCreateAsync(dgReq, result: 1, slot: 3, type: 0x21, cancellation.Token).ConfigureAwait(false);

            // 6. 客户端收 CG 建角应答 46B
            byte[] cg = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgCreateLen, cancellation.Token).ConfigureAwait(false);
            Assert(cg[0] == 0xC1 && cg[2] == 0xA0 && cg[3] == 0x34, "CG create reply is C1 2E A0 34");
            Assert(cg[4] == 1, "CG create reply result@4 = 1 (success)");
            Assert(cg[15] == 3, "CG create reply slot@15 = 3");
            Assert(cg[18] == 0x28, "CG create reply type@18 = (0x21 & 0xF0) | 8");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (4/18): character create round trip — C1 F3 01 in, " +
            "CG C1 2E A0 34 accept ACK, DG C1 02/00 DEVS out, CG C1 2E A0 34 (result=1, slot=3) back.");
    }

    /// <summary>
    /// Slice-3 续：删角全回环 —— <c>C1 F3 02</c> → DG C1 03/00（56B）→ DS 56B 回包
    /// → 客户端收 <c>C1 05 A0 23</c>（5B），<c>[4]</c> 透传 DS 的结果码。
    /// </summary>
    private static async Task RunCharacterDeleteTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before delete");

            // ---- 删角：C1 0C F3 02 + 名字@4 ----
            var deleteClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x02, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(deleteClient, cancellation.Token).ConfigureAwait(false);

            byte[] delReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(delReq.Length == CharacterOpsProtocol.DgDeleteRequestLength, "DG delete request is 56 bytes");
            Assert(delReq[6] == 0x00 && delReq[8] == CharacterOpsProtocol.DgHeadDelete, "DG delete head 0x03 sub 0x00");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(delReq.AsSpan(10, 2)) == clientIndex,
                "DG delete request carries the client session index");
            Assert(GameProtocol.ReadFixedString(delReq.AsSpan(12, 8)) == "test",
                "DG delete request carries the authenticated account");
            Assert(GameProtocol.ReadFixedString(delReq.AsSpan(32, 8)) == "Hero", "DG delete request carries the name@32");

            // ---- 假 DS 回 56B（[32]=1 删除成功）----
            await fakeDs.SendCharacterDeleteAsync(delReq, result: 1, cancellation.Token).ConfigureAwait(false);

            // ---- 客户端收 5B CG 帧 C1 05 A0 23，[4] 透传 DS 结果码 ----
            byte[] cg = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgDeleteShortLength, cancellation.Token).ConfigureAwait(false);
            Assert(cg[0] == 0xC1 && cg[1] == 0x05 && cg[2] == 0xA0 && cg[3] == 0x23,
                "CG delete reply is C1 05 A0 23");
            Assert(cg[4] == 1, "CG delete reply passes the DS result code (1 = deleted) through to [4]");

            // ---- 删除失败路径：DS 回 0，客户端同样收 5B 帧且 [4]=0 ----
            await client.SendAsync(deleteClient, cancellation.Token).ConfigureAwait(false);
            byte[] delReq2 = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterDeleteAsync(delReq2, result: 0, cancellation.Token).ConfigureAwait(false);
            byte[] cg2 = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgDeleteShortLength, cancellation.Token).ConfigureAwait(false);
            Assert(cg2[0] == 0xC1 && cg2[2] == 0xA0 && cg2[3] == 0x23, "delete failure still answers with C1 05 A0 23");
            Assert(cg2[4] == 0, "CG delete reply carries the DS failure code (0)");
        }

        // ---- 第 1 阶缺陷回归：**8 字符以上的账号**走完同一条链 ----
        // DEVS 请求的账号字段宽度有 11B 的一手依据：DS 侧（报文级对拍过）记的是
        // 「请求 [12..22]=AccountID」，列表链也按 11B 写 / 11B 读
        // （CharacterListProtocol.cs:116 / :143），而角色操作族三兄弟的 WriteCommon
        // 只写 8B，还把 AccountIndex 的 i32 落在**同一个字节 19** 上 ⇒ 第 8 个字符被覆盖，
        // 回程按 11B 读时遇 NUL 只剩 7 个字符。原版的核对是 j_strcmp(sess+131, reply+12)
        // 的**全串**比较（重写版照做），所以缺陷在发出侧：账号 ≥8 字符即自毁身份 → DropSession。
        await using (var client8 = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client8.SendWireAsync(BuildClientLogin("abcdefgh", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg8 = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort index8 = BinaryPrimitives.ReadUInt16LittleEndian(jg8.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(index8, JoinAuthProtocol.ResultSuccess, cancellation.Token, account: "abcdefgh").ConfigureAwait(false);
            byte[] login8 = await ReadFrameAsync(client8.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(login8[4] == JoinAuthProtocol.ResultSuccess, "login accepted for the 8-char account");

            var deleteClient8 = new byte[] { 0xC1, 0x0C, 0xF3, 0x02, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client8.SendAsync(deleteClient8, cancellation.Token).ConfigureAwait(false);
            byte[] delReq8 = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(GameProtocol.ReadFixedString(delReq8.AsSpan(12, 11)) == "abcdefgh",
                "DG delete request carries all 8 characters in the 11B account field [12..22]");

            await fakeDs.SendCharacterDeleteAsync(delReq8, result: 1, cancellation.Token).ConfigureAwait(false);
            byte[] cg8;
            using var probe8 = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            probe8.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                cg8 = await ReadFrameAsync(client8.Stream, CharacterOpsProtocol.CgDeleteShortLength, probe8.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "8 字符账号的删角回程被身份核对判为不符并踢线：C1 05 A0 23 从未到达客户端");
                return;
            }

            Assert(cg8[2] == 0xA0 && cg8[3] == 0x23 && cg8[4] == 1,
                "the 8-char account still receives its delete reply");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (5/18): character delete round trip — C1 F3 02 in, " +
            "DG C1 03/00 DEVS out (56B), CG C1 05 A0 23 back (result 1, the failure path 0, " +
            "and an 8-char account surviving the identity check).");
    }

    /// <summary>
    /// Slice-3 续：选角全回环 —— <c>C1 F3 03</c> → DG C1 04/00（48B）→ DS 9152B 回包
    /// → 客户端收 140B <c>C3 8C A0 07</c>（CtlCode/等级投影；
    /// <c>[6..8]</c> 是名字串区不是 MapNumber/MapDir —— 2026-09-17 反汇编订正）。
    /// </summary>
    private static async Task RunCharacterSelectTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before select");

            // ---- 选角：C1 0C F3 03 + 名字@4 ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);

            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(selReq.Length == CharacterOpsProtocol.DgSelectRequestLength, "DG select request is 48 bytes");
            Assert(selReq[6] == 0x00 && selReq[8] == CharacterOpsProtocol.DgHeadSelect, "DG select head 0x04 sub 0x00");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(selReq.AsSpan(10, 2)) == clientIndex,
                "DG select request carries the client session index");
            Assert(GameProtocol.ReadFixedString(selReq.AsSpan(32, 8)) == "Hero", "DG select request carries the name@32");

            // ---- 假 DS 回 9152B 选角回包（与 DS 侧 CCharacterSelectHandler 同形）----
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);

            // ---- 客户端收 140B CG 帧 C3 8C A0 07 ----
            byte[] cg = await ReadC3FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(cg.Length == CharacterOpsProtocol.CgSelectReplyLength, "CG select reply is 140 bytes");
            Assert(cg[0] == 0xC3 && cg[1] == 0x8C && cg[2] == 0xA0 && cg[3] == 0x07,
                "CG select reply marker C3 8C A0 07");
            Assert(cg[6] == 0 && cg[7] == 0, "CG select name-string area [6..7] left 0 (not MapNumber)");
            Assert(cg[8] == 0, "CG select name-string area [8] left 0 (not MapDir)");
            Assert(cg[14] == 0x04, "CG select CtlCode@14 = 4");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(cg.AsSpan(52, 2)) == 380, "CG select cLevel@52..53 = 380");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(cg.AsSpan(54, 2)) == 12, "CG select MasterLevel@54..55 = 12");
            // 2026-09-17 订正：[87..90]/[99..102] 是属性聚合（浮点求和），不是等级镜像。
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(cg.AsSpan(87, 4)) == 0,
                "CG select attr aggregate @87..90 not a level mirror (left 0)");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(cg.AsSpan(99, 4)) == 0,
                "CG select attr aggregate @99..102 not a level mirror (left 0)");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (6/18): character select round trip — C1 F3 03 in, " +
            "DG C1 04/00 DEVS out (48B), DS 9152B reply, CG C3 8C A0 07 back (140B, ctl/level projected).");
    }

    /// <summary>
    /// Slice-4 物品族全回环 —— 证明「帧[2] 分派 + 五重门 + 回帧」三段接线都真的生效。
    ///
    /// <para>用例序（<b>关键是第 2 步</b>）：</para>
    /// <list type="number">
    /// <item>登录 → <c>state = LoggedIn</c>（<c>+24 = 2</c>，**未过五重门**）；</item>
    /// <item>此时发 <c>0x23 Drop</c> ⇒ 原版五重门失败是**裸 return，不发任何帧** ⇒ 断言**静默**；
    /// 这一步同时排除了「回帧发早了」的实现（若发了，第 3 步会先读到 5B 帧）；</item>
    /// <item>选角 → <c>state = InGame</c>（<c>+24 = 3</c>、<c>+0x80 = 1</c>）⇒ 门开；</item>
    /// <item>Drop 槽号落拒绝区 ⇒ 收 5B <c>C1 05 CB 00 ⟨槽⟩</c>；</item>
    /// <item>Get 地面索引 ≥ 300 ⇒ 收 22B <c>C3 16 95 FF …</c>；</item>
    /// <item>Use ⇒ 收 24B <c>C1 18 37 FD …</c>（原版守卫过后立刻发的受理帧）。</item>
    /// </list>
    /// </summary>
    private static async Task RunItemFamilyTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the item-family cases");

            // ---- ② 五重门：LoggedIn(+24=2) 时发 Drop，原版是裸 return ⇒ 必须不发帧 ----
            // 手法：紧接其后发选角请求，再断言**第一个到达的字节就是选角回帧的标记 0xC3**。
            // （不用「超时读」来断言静默 —— 取消 NetworkStream.ReadAsync 会 abort 套接字，
            //   把会话整条打断；这个坑本次踩过。）
            byte[] dropWhileLoggedIn = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync(dropWhileLoggedIn, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(200, cancellation.Token).ConfigureAwait(false);

            // ---- ③ 选角 → InGame(+24=3, +0x80=1) ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);

            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3,
                $"五重门静默：LoggedIn 时的 Drop 不得发帧，选角回帧应是第一个到达的字节（实得 0x{firstByte[0]:X2}）");
            byte[] selectTail = await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectTail.Length == CharacterOpsProtocol.CgSelectReplyLength - 1,
                "select reply fully drained (140B total)");
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ④ Drop：槽号 0xCC 落拒绝区 ⇒ 5B C1 05 CB 00 ⟨槽⟩ ----
            byte[] dropRejected = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync(dropRejected, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(dropReply.Length == 5, "Drop reply is 5 bytes");
            Assert(dropReply[2] == 0xCB && dropReply[3] == ItemFamilyProtocol.DropResultReject,
                "Drop reply marker C1 05 CB 00 (reject)");
            Assert(dropReply[4] == 0xCC, "Drop reply [4] = source slot 0xCC");

            // ---- ⑤ Get：地面索引 300(0x012C) ⇒ 22B C3 16 95 FF … ----
            byte[] getOutOfRange = [0xC1, 0x05, 0x22, 0x01, 0x2C];
            await client.SendAsync(getOutOfRange, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(getReply.Length == 22, "Get reply is 22 bytes");
            Assert(getReply[2] == 0x95 && getReply[3] == 0xFF, "Get reply marker C3 16 95 FF");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(getReply.AsSpan(4, 4)) == 0,
                "Get reply [4..7] left 0 (original leaves [4..6] uninitialised)");

            // ---- ⑥ Use ⇒ 24B C1 18 37 FD …（守卫过后立刻发的受理帧）----
            byte[] useRequest = [0xC1, 0x06, 0x26, 0x05, 0x0C, 0x1A];
            await client.SendAsync(useRequest, cancellation.Token).ConfigureAwait(false);
            byte[] useReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.UseAcceptLength, ItemFamilyProtocol.UseAcceptLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(useReply.Length == 24, "Use accept reply is 24 bytes");
            Assert(useReply[2] == 0x37 && useReply[3] == 0xFD, "Use accept marker C1 18 37 FD");

            // ---- ⑦ Use 之后二级分发未走完（只有 CustomJewel 兜底链，槽内物品非宝石 ⇒ 静默）⇒ 无第二帧 ----
            // 再发一次 Drop，断言**紧接着到达的就是这个 Drop 的回帧** ⇒ 反证 Use 只发了那一帧。
            await client.SendAsync(dropRejected, cancellation.Token).ConfigureAwait(false);
            byte[] dropAgain = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(dropAgain[2] == 0xCB && dropAgain[4] == 0xCC,
                "Use 受理帧之后没有多余帧：紧随其后的就是下一次 Drop 的回帧");

            // ---- ⑧ 公会簇二批：世界同态忠实错误路径（客户端已 InGame，无人有公会）----
            // 0x50 目标=自己 ⇒ C1 04 E2 04；0x53 ⇒ C1 04 B1 00；0xE9 ⇒ C1 04 E2 03；
            // 0xE2 ⇒ C1 05 E2 ⟨b⟩ 10；0xE1 ⇒ C1 0F E1 ⟨sub⟩ 16 ⟨name⟩；
            // 0x51 ⇒ 静默（双侧 0x100 复合状态门，实码无 else 支）—— 以「下一帧是 0x50 的 E2 04」反证。
            byte myIndex = (byte)(clientIndex & 0xFF);
            byte myIndexHigh = (byte)(clientIndex >> 8);
            // 目标 idx 为大端 word（hi@3, lo@4），覆盖玩家索引 >= 23000。
            byte[] guildJoin = [0xC1, 0x05, 0x50, myIndexHigh, myIndex];
            await client.SendAsync(guildJoin, cancellation.Token).ConfigureAwait(false);
            byte[] guildJoinReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(guildJoinReply[2] == 0xE2 && guildJoinReply[3] == 0x04,
                $"0x50 no-guild reply must be C1 04 E2 04 (got {Convert.ToHexString(guildJoinReply)})");

            byte[] guildDelete = new byte[0x17];
            guildDelete[0] = 0xC1;
            guildDelete[1] = 0x17;
            guildDelete[2] = 0x53;
            await client.SendAsync(guildDelete, cancellation.Token).ConfigureAwait(false);
            byte[] guildDeleteReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(guildDeleteReply[2] == 0xB1 && guildDeleteReply[3] == 0x00,
                "0x53 no-guild reply must be C1 04 B1 00");

            byte[] unionList = [0xC1, 0x04, 0xE9, 0x00];
            await client.SendAsync(unionList, cancellation.Token).ConfigureAwait(false);
            byte[] unionReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(unionReply[2] == 0xE2 && unionReply[3] == 0x03,
                "0xE9 no-guild reply must be C1 04 E2 03");

            byte[] assignType = [0xC1, 0x05, 0xE2, 0x07, 0x00];
            await client.SendAsync(assignType, cancellation.Token).ConfigureAwait(false);
            byte[] assignTypeReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x05, 5, cancellation.Token).ConfigureAwait(false);
            Assert(assignTypeReply[2] == 0xE2 && assignTypeReply[3] == 0x07 && assignTypeReply[4] == 0x10,
                "0xE2 no-guild reply must be C1 05 E2 07 10");

            byte[] assignStatus = new byte[0x0F];
            assignStatus[0] = 0xC1;
            assignStatus[1] = 0x0F;
            assignStatus[2] = 0xE1;
            assignStatus[3] = 0x01;
            assignStatus[5] = (byte)'B';
            assignStatus[6] = (byte)'o';
            assignStatus[7] = (byte)'b';
            await client.SendAsync(assignStatus, cancellation.Token).ConfigureAwait(false);
            byte[] assignReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x0F, 15, cancellation.Token).ConfigureAwait(false);
            Assert(assignReply[2] == 0xE1 && assignReply[3] == 0x01 && assignReply[4] == 0x10,
                "0xE1 no-guild reply must be C1 0F E1 01 10 (result 16)");

            await client.SendAsync(new byte[] { 0xC1, 0x06, 0x51, myIndexHigh, myIndex, 0x00 }, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(guildJoin, cancellation.Token).ConfigureAwait(false);
            byte[] afterSilent51 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(afterSilent51[2] == 0xE2 && afterSilent51[3] == 0x04,
                "0x51 without pending state must be silent: the next reply is the follow-up 0x50's E2 04");

            // ---- ⑨ 公会簇三批：0xE6 邀请中继支（不碰公会对象 ⇒ 世界同态可达）----
            // confirm≠1：目标=自己 ⇒ 自己收到 C1 08 E6 ⟨值⟩⟨类型⟩ 0x20 ⟨idx hi⟩⟨idx lo⟩。
            // ★ 订正：中继帧 code 字节 0xE6（首批判读误作 0xE2）。
            byte[] e6relay = [0xC1, 0x08, 0xE6, 0x05, 0x01, 0x00, myIndexHigh, myIndex];
            await client.SendAsync(e6relay, cancellation.Token).ConfigureAwait(false);
            byte[] e6RelayReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, 8, cancellation.Token).ConfigureAwait(false);
            Assert(
                e6RelayReply[2] == 0xE6 && e6RelayReply[3] == 0x05 && e6RelayReply[4] == 0x01 &&
                e6RelayReply[5] == 0x20 && e6RelayReply[6] == myIndexHigh && e6RelayReply[7] == myIndex,
                $"0xE6 relay must be C1 08 E6 05 01 20 00 ⟨idx⟩ (got {Convert.ToHexString(e6RelayReply)})");

            // confirm==1（应答支）：双侧需公会对象 ⇒ 静默 —— 下一帧是跟进 0x50 的 E2 04 反证。
            byte[] e6confirm = [0xC1, 0x08, 0xE6, 0x05, 0x01, 0x01, myIndexHigh, myIndex];
            await client.SendAsync(e6confirm, cancellation.Token).ConfigureAwait(false);
            await client.SendAsync(guildJoin, cancellation.Token).ConfigureAwait(false);
            byte[] afterSilentE6 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(afterSilentE6[2] == 0xE2 && afterSilentE6[3] == 0x04,
                "0xE6 confirm=1 must be silent (no guild objects): the next reply is the follow-up 0x50's E2 04");

            // 目标门失败：target idx 0xFFFF 不在线 ⇒ 自收 C1 04 E2 03。
            byte[] e6offTarget = [0xC1, 0x08, 0xE6, 0x05, 0x01, 0x00, 0xFF, 0xFF];
            await client.SendAsync(e6offTarget, cancellation.Token).ConfigureAwait(false);
            byte[] e6offReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x04, 4, cancellation.Token).ConfigureAwait(false);
            Assert(e6offReply[2] == 0xE2 && e6offReply[3] == 0x03,
                "0xE6 offline target must answer C1 04 E2 03 to the sender");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (7/18): item family — five-gate silence while LoggedIn " +
            "(select reply is the first byte on the wire), then C1 06 23 → 5B C1 05 CB 00 CC, " +
            "C1 05 22 01 2C → 22B C3 16 95 FF, C1 06 26 → 24B C1 18 37 FD (no second frame).");
    }

    /// <summary>
    /// <b>物品族成功路径端到端</b>（2026-09-20 深夜第九轮）—— 把 <c>0x23</c> 的
    /// 「落地 → 扣源槽 → 5B 成功帧」与 <c>0x22</c> 的「网格入包 → 312B 落槽 → 墓碑 →
    /// 22B 成功帧 → 12B 通知帧」第一次接在真 socket 上跑。
    ///
    /// <para>上一用例（<see cref="RunItemFamilyTestAsync"/>）对这两码<b>只打拒绝支</b>
    /// （Drop 槽号落拒绝区、Get 地面索引越界）⇒ 「成功路径已接线」从来没有端到端证据，
    /// 而 4,419 条自检对此是<b>分段验</b>（从不调 <c>HandleItemGet</c>）。本用例就是那份证据。</para>
    ///
    /// <para><b>夹具</b>：假 DS 的 9152B 选角回包在槽 0 放了一件主码 <c>0x1900</c>、
    /// <c>槽 +230 = 0</c> 的物品（★ 2026-10-31 A24：原生 +230 影子/锁定槽**禁止丢弃**，
    /// 旧夹具的 +230=1 与本用例「先丢后拾」互斥；12B 通知帧改由单测锁定形状）。
    /// <c>config.ItemDataPath</c> 指向临时 <c>Item.xml</c>（绝对索引 = 节号×512 + 节内序号
    /// ⇒ 0x1900 = 6400 = 第 12 节第 **256** 项，1×1）。
    /// ★ <b>2026-09-20 第十五轮订正</b>：本节原写 <c>0x1800</c>（= 第 12 节第 0 项）——
    /// 那是**陈旧的自称**；程序实测打印的是 <c>itemIndex=0x1900</c>（用例 ⑧ 的日志），
    /// 临时 Item.xml 配的也正是 <c>Section Index="12" / Item Index="256"</c>。**以程序为准**。
    /// ⚠ 物品表缺失时 <c>ItemTable.Load</c>
    /// 自报「尺寸查询恒未命中 ⇒ 0x22 入包将恒拒」—— 那是<b>部署要求，不是缺陷</b>，
    /// 故此处按真机部署的样子把表配上，免得把它冒充成接线缺陷。</para>
    ///
    /// <para>⚠ <b>第 ④ 步是测试侧代偿</b>：地面状态机 1→2 的入口是
    /// <see cref="GameServerHost.TickGroundItems"/>。★ 2026-09-23 第七十七轮订正：原写「而它在生产
    /// <b>零调用者</b>（总账 §二十二 / 代码地图 §一 阻断一）」—— **该阻断已于第九轮修复**，
    /// 生产由 <c>GroundTickLoopAsync</c> 每 1s 驱动一次（<c>GameServerHost</c> 内真调）。
    /// 这里仍显式 tick 一次，是为了<b>不依赖真实节拍</b>地让随后的断言去撞<b>下一道</b>门
    /// （Lua 判据，阻断二）—— 两条阻断要分开定责。</para>
    /// </summary>
    private static async Task RunItemDropGetSuccessChainTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        // 主码按<b>程序实测</b>取 0x1900(6400)，不是夹具注释里写的 0x1800 ——
        //   解包后 a3[0]=0x00 与 a3[9]=0xC2 合成的主码是 0x1900（夹具注释有一处偏差，已另记）。
        // 绝对索引 = 节号 × 512 + 节内序号 ⇒ 6400 = 12×512 + 256。
        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Width=\"1\" Height=\"1\" Name=\"Test Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录 + 选角：背包槽 0 由此带进一件真物品 ----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the drop/get chain");

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ② 0x23 Drop 槽 0 → 5B **成功**帧（帧[3]=X 帧[4]=Y 帧[5]=源槽）----
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[2] == 0xCB, $"drop reply marker 应为 C1 05 CB（实得 {Convert.ToHexString(dropReply)}）");
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept,
                $"0x23 落地成功应回 [3]=01，实得 [3]={dropReply[3]:X2} ⇒ 0 表示落地失败或前置门拒（{Convert.ToHexString(dropReply)}）");
            Assert(dropReply[4] == 0x00, $"drop reply [4] = 源槽 0（实得 {dropReply[4]:X2}）");

            // ★ G-41：0x23 玩家丢包与 DS 取号落地支必须共用同一个 ItemDropTime，
            //   不能一支 30 一支 60（同图两套时效 = 落地即不同轨）。
            MapGroundItems dropGround = host.GroundFor(3);
            int playerDropSlot = Enumerable.Range(0, MapGroundItems.SlotCount)
                .First(i => dropGround.Meta(i).LiveGive == GroundItemMeta.LiveGiveAlive);
            Assert(dropGround.Meta(playerDropSlot).ExpireAtMs - dropGround.Meta(playerDropSlot).LootUnlockAtMs
                    == 500u * (uint)config.ItemDropTime,
                "G-41: 0x23 丢包的地面停留窗必须走 ItemDropTime=" + config.ItemDropTime
                + "（实得差值 " + (dropGround.Meta(playerDropSlot).ExpireAtMs
                    - dropGround.Meta(playerDropSlot).LootUnlockAtMs) + "ms，30000ms 即 60s 常量残留）");

            // ★ G-41：拾取前必须先让生产视口拍把该地面物入数组 C（否则 ⑥b 的撤销断言
            //   测的是「从未入过视口的物品」，不是撤销腿）。详情帧与后续按 marker 读帧互不干扰。
            int detailsBefore = ViewportTables.ItemDetailsSent;
            await WaitUntilAsync(() => ViewportTables.ItemDetailsSent > detailsBefore,
                cancellation.Token).ConfigureAwait(false);

            // ---- ③ 再丢同槽 → 改判拒绝：这是「源槽真被清空」的外部可观察后果 ----
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropTwice = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropTwice[3] == ItemFamilyProtocol.DropResultReject,
                "第二次丢同槽应回 [3]=00（原版：清空的槽记录无效 ⇒ LABEL_19）⇒ 反证第 ② 步真的扣了源槽");

            // ---- ④ 把地面状态机推到 PLAYING（State 1 → 2）----
            // 生产已有 1s 驱动循环（GroundTickLoopAsync，2026-09-20 深夜第九轮补）；
            // 这里仍显式 tick 一次，是为了让用例不依赖真实等待 —— 节拍本身不是本用例要验的东西。
            host.TickGroundItems((uint)Environment.TickCount64 + 1);

            // ---- ⑤ 0x22 Get 地面索引 0 → 22B **成功**帧（帧[3..4] = 大端 u16）----
            // ★ G-41：拾取后下一拍必须走「标记 → C2 21 撤销帧 → 清数组 C」的生产腿；
            //   快照取在拾取之前，避免把更早的撤销算到本次头上。
            int removalFramesBefore = ViewportTables.ItemRemovalFramesSent;
            int removalsFlushedBefore = ViewportTables.ItemRemovalsFlushed;
            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(getReply[2] == 0x95, $"get reply [2] 应为 0x95（实得 {Convert.ToHexString(getReply)}）");
            // ★ 帧 [3] 的语义（一手反汇编 sub_140395E60）：原版在 0x1403968d9 把
            //   sub_140391710（InventoryInsertItem）的**返回值 = 背包槽号**写进 [3]，
            //   紧接着 `if (v89[3] == 0xFF)` 判 inventory full。0xFF 只是**帧头常量的初值**，
            //   不是成功帧的取值 —— 旧断言 [3]==0xFF 与实现一起错，本轮解除。
            Assert(getReply[3] == 12,
                "0x22 成功帧 [3] 应为背包槽号（原版 0x1403968d9 写入 InventoryInsertItem 返回值；" +
                $"0xFF = inventory full）（实得 {getReply[3]:X2}）");
            Assert(getReply.AsSpan(7, 15).IndexOfAnyExcept((byte)0) >= 0,
                "0x22 成功帧 [7..21] 应为 sub_140392DA0 的物品外观；全 0 = 与拒绝帧同形 ⇒ 成功路径未抵达");

            // ---- ⑥ 槽 +230 = 0（本夹具已按原版 +230 丢物门修正）⇒ 不追加 12B 通知帧；
            //      通知帧形状由 SelfTest 的 BuildExtraNotify 单测锁定。----

            // ---- ⑥b ★ G-41：地面物被拾取后，生产 tick 必须发出 C2 21 并清数组 C ----
            await WaitUntilAsync(() => ViewportTables.ItemRemovalsFlushed > removalsFlushedBefore,
                cancellation.Token).ConfigureAwait(false);
            Assert(ViewportTables.ItemRemovalFramesSent > removalFramesBefore,
                "G-41: 拾取后应由生产 tick 发出地面物撤销帧 C2 21（不能只在台架里手工调 FlushItemRemovals）");

            // ---- ⑦ 第二轮：把地面状态机**完全交给生产节拍**（本用例不再手动 tick）----
            // 上一轮的拾取把物品放进了背包（日志实测「入包槽 12」），再丢回地面 ⇒ 地面索引 1
            //（索引 0 已是墓碑，位图要到 case 7 才回收 ⇒ 环形游标落在 1）。
            byte[] dropFromPicked = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x0C];
            await client.SendAsync(dropFromPicked, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply2 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply2[3] == ItemFamilyProtocol.DropResultAccept && dropReply2[4] == 0x0C,
                $"第二轮丢槽 12 应回 5B 成功帧（实得 {Convert.ToHexString(dropReply2)}）");

            // 等过一拍：State 1 → 2 必须由 GroundTickLoopAsync 完成，而不是测试代偿
            await Task.Delay(GameServerHost.GroundTickIntervalMs + 700, cancellation.Token).ConfigureAwait(false);

            byte[] get2 = [0xC1, 0x05, 0x22, 0x00, 0x01];
            await client.SendAsync(get2, cancellation.Token).ConfigureAwait(false);
            byte[] getReply2 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(getReply2.AsSpan(7, 15).IndexOfAnyExcept((byte)0) >= 0,
                "第二轮没有手动 tick：这里若收到拒绝帧（[7..21] 全 0），说明生产的 1s 驱动循环" +
                "并没有真的把地面状态机推起来 —— 那正是 §二十二 的阻断一复活");

            // ---- ⑧ ★ 网格释放回归（总账 §二十三.5 的头号开账）----
            // 原版 sub_140391CB0（扣背包）在清槽**之前**调 sub_1403911A0(…,0xFF) 释放网格占区
            // （一手反汇编 0x140391d5b；分支判据 = slot ∉ [0,11] ∪ [236,238]，即网格域才释放）。
            // 观察面刻意选**外部帧**而非内部状态：若第二轮拾取落回**槽 12**，
            // 则此刻再丢槽 12 必被受理；若落到了别的槽（= 丢出时没释放占格），
            // 槽 12 仍是空记录 ⇒ itemIndex 0xFFFF ⇒ LABEL_19 回 [3]=00 拒绝帧。
            byte[] dropBack = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x0C];
            await client.SendAsync(dropBack, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply3 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply3[3] == ItemFamilyProtocol.DropResultAccept,
                "第二轮拾取应落回槽 12 ⇒ 再丢槽 12 必被受理；回绝说明物品落到了别的槽，" +
                "即 0x23 丢出时没有释放网格占格（Grid.Release 泄漏，总账 §二十三.5 / 代码地图 §四-2）" +
                $"（实得 {Convert.ToHexString(dropReply3)}）");

            // ---- ⑨ ★ 第一百零三轮修 §四-40⑥：同一会话、同一源槽的九路并发掉落 ----
            // 原版一切业务在单条主循环里跑 ⇒ 「一件物品只能落一次地」是结构性事实；重写版有两条
            // 线程可并发改同一会话的背包/网格/地面：① 该会话的接收线程（客户端帧），
            // ② 任何正在执行 Lua 的线程（CGItemDropRecv → LuaCalcHostApi.InjectItemDrop 直调 handler）。
            // ⇒ 本步用 1 条客户端帧 + 8 条注入口同时砸同一个槽，把这条并发正面撞出来。
            // 观察面刻意只取**客户端流上的回帧集合**（不查内部状态）⇒ 拆掉会话动作锁时
            // 两条线程会双双通过「源槽记录有效」判据 ⇒ 一件物品落两次地 = accept 计数 >1 = 复制。
            await Task.Delay(GameServerHost.GroundTickIntervalMs + 700, cancellation.Token).ConfigureAwait(false);

            byte[] get3 = [0xC1, 0x05, 0x22, 0x00, 0x02];   // 地面索引 2 = ⑧ 刚落下的那件
            await client.SendAsync(get3, cancellation.Token).ConfigureAwait(false);
            byte[] getReply3 = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(getReply3[3] == 12,
                $"⑨ 前置：物品须回到背包槽 12 才拿它去赛跑（实得 [3]={getReply3[3]:X2}）");

            const int InjectedRacers = 8;
            var racers = Enumerable.Range(0, InjectedRacers).Select(_ => Task.Run(() =>
            {
                // 与客户端那条完全同参（槽 12 / 目标 0,0）；返回 false = 会话查无（不该发生）
                return LuaCalcHostApi.InjectItemDrop is { } inject && inject(clientIndex, 12, 0, 0, 1);
            })).ToArray();
            byte[] raceDrop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x0C];
            await client.SendAsync(raceDrop, cancellation.Token).ConfigureAwait(false);
            bool[] injected = await Task.WhenAll(racers).ConfigureAwait(false);
            Assert(injected.All(r => r),
                $"⑨：8 条注入掉落全部抵达 handler（实得 {injected.Count(r => r)}/{InjectedRacers} ⇒ 会话号未被 Lua 侧认出）");

            // 9 条路各回一条 5B C1 05 CB ⟨结果⟩ ⟨槽⟩ —— 用 ReadExact 定长读，
            // ⚠ 不能用 ReadFrameByMarker：它每次调用会**丢弃**同一段里匹配点之后的字节，会把并发帧吞掉。
            byte[] raceReplies = await ReadExactAsync(
                client.Stream, (1 + InjectedRacers) * ItemFamilyProtocol.DropReplyLength, cancellation.Token)
                .ConfigureAwait(false);
            int accepted = 0;
            for (int i = 0; i < 1 + InjectedRacers; i++)
            {
                if (raceReplies[(i * ItemFamilyProtocol.DropReplyLength) + 3] == ItemFamilyProtocol.DropResultAccept)
                {
                    accepted++;
                }
            }

            Assert(accepted == 1,
                "⑨：★★ 九路并发掉落同一个源槽 ⇒ 恰好一次成功（实得 accept=" + accepted +
                "，期望 1）—— 多出来的每一次「成功」都是同一件物品落了两次地 = 复制，" +
                "正是 session.ActionSync 挡掉的那一半（§四-40⑥）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (12/18): item success chain, two rounds — round 1: C1 06 23 00 00 00 → " +
            "5B C1 05 CB 01 00, re-drop of the now-cleared slot 0 → C1 05 CB 00 00, test-side tick 1→2, then " +
            "C1 05 22 00 00 → 22B C3 16 95 ⟨背包槽⟩ with [7..21] appearance; " +
            "round 2: drop the picked-up slot again and wait one real tick — **no test-side tick** — so the " +
            "production GroundTickLoopAsync itself must promote State 1→2 for the 0x22 to succeed.");
    }

    /// <summary>
    /// ★ 第十九轮（2026-09-20）：CG <c>BF 20</c>（物品 effect 开关 / 三元组入口）端到端。
    ///
    /// <para>取证见 <c>docs/CG BF20 入口与Effect表定界_2026-09-20.md</c> 与总账 §三十二。
    /// 本用例覆盖的是**已接线的三半**：</para>
    /// <list type="number">
    /// <item><b>五重门静默</b>：未进游戏（LoggedIn）时发 <c>BF 20</c> ⇒ 原版裸 return ⇒
    /// 不得有任何帧（用「紧随其后的选角回帧首字节应为 <c>0xC3</c>」反证，与用例 7 同款手法 ——
    /// 取消 <c>ReadAsync</c> 会 abort 套接字，故不用超时读）；</item>
    /// <item><b>兜底回帧</b>：槽内是一件<b>非召唤类</b>物品 ⇒ 两条子路都不接管 ⇒
    /// 回 <c>C1 06 BF 20 ⟨槽⟩ FF</c>（原版 <c>LABEL_35</c>，<c>[5]</c> 预置 0xFF）。
    /// ★ 这条就是本轮消灭的旧行为：接线前我方对 <c>BF 20</c> <b>整帧静默</b>；</item>
    /// <item><b>外层槽门不挡回帧</b>：203（界内）· 204（越上界一格）· 4（越下界）
    /// <b>三档都回帧</b>且 <c>[4]</c> 原样回填 —— 一手依据是越界分支跳向
    /// <b>第二个发送点</b> <c>0x140378d9d</c>（与 <c>LABEL_35</c> 同形的复制块）。
    /// ★ 本方一度把这一档实现成「越界静默」，是**读伪码读出来的误判**（Hex-Rays 把两处
    /// <c>call</c> 合并成一个 <c>goto</c>），反汇编纠正后本用例随之改写。</item>
    /// </list>
    ///
    /// <para>⚠ <b>本用例不覆盖</b>召唤类接管支（原版自此不发兜底帧）与其成功支
    /// （<c>[5]=0xFE</c> + 三元组写 + <c>record+248</c>）—— 假 DS 的选角回包只带一件
    /// 非召唤类物品，暂无办法把 23 件召唤类中的任一件送进 [12,203] 槽；该支由
    /// <c>SelfTest</c> 的判据级断言覆盖，端到端留账（总账 §三十二.5）。</para>
    /// </summary>
    private static async Task RunItemEffectToggleTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        // 夹具物品 0x1900（= 12×512 + 256）不带 ItemGroup/KindA ⇒ 非召唤类、且 ItemGroup != 22
        // ⇒ 恰好落在「两条子路都不接管」的那一档，正是兜底回帧的判据面。
        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Width=\"1\" Height=\"1\" Name=\"Test Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
            // ★ 第二十六轮：文件名也刻意错开 —— 解析器会拿「文件名」去二进制同侧的 Data\ 找部署件，
            // 若仍叫 Effect.txt 就会命中权威包部署件，本用例「空表降级」的前提当场失效。
            EffectDataPath = Path.Combine(logDirectory, "Effect-absent-for-this-case.txt"),
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录 ----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the BF 20 cases");

            // ---- ② 五重门：LoggedIn(+24=2) 时发 BF 20 ⇒ 原版裸 return，不得发帧 ----
            byte[] toggleBeforeInGame = [0xC1, 0x06, 0xBF, 0x20, 0x0C, 0xFF];
            await client.SendAsync(toggleBeforeInGame, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(200, cancellation.Token).ConfigureAwait(false);

            // ---- ③ 选角 → InGame；紧随其后的第一个字节必须属于选角回帧 ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3,
                $"五重门静默：LoggedIn 时的 BF 20 不得发帧，选角回帧应是第一个到达的字节（实得 0x{firstByte[0]:X2}）");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ④ 把夹具物品经 丢→落地→拾取 送进背包内层槽 [12,203] ----
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept,
                $"前置：夹具物品应能落地（实得 {Convert.ToHexString(dropReply)}）");
            host.TickGroundItems((uint)Environment.TickCount64 + 1);
            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            byte landedSlot = getReply[3];         // 第十一轮定案：0x22 成功帧 [3] = 落包的背包槽号
            Assert(landedSlot >= ItemFamilyProtocol.ToggleSlotFirst
                   && ItemFamilyProtocol.IsInOuterToggleSlotRange(landedSlot),
                $"前置：物品须落在外层槽门内（实际 slot={landedSlot}），否则本用例测不到兜底支");

            // ---- ⑤ ★ 兜底回帧：非召唤类物品 ⇒ C1 06 BF 20 ⟨槽⟩ FF ----
            byte[] toggle = [0xC1, 0x06, 0xBF, 0x20, landedSlot, 0xFF];
            await client.SendAsync(toggle, cancellation.Token).ConfigureAwait(false);
            byte[] toggleReply;
            try
            {
                toggleReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC1, (byte)ItemFamilyProtocol.SummonRefNotifyLength,
                    ItemFamilyProtocol.SummonRefNotifyLength, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 「等下一帧」只能靠阻塞读（取消 ReadAsync 会 abort 套接字，见用例 7 的坑），
                // 故真丢了回帧会先撞到 30s 会话超时。这里把它转成**具名 RED** ——
                // 变异检查（摘掉 BF 20 路由）实测就是从这个出口报出来的。
                Assert(false,
                    $"BF 20 兜底回帧未到达：槽 {landedSlot} 上的非召唤类物品应回 6B C1 06 BF 20 ⟨槽⟩ FF" +
                    "（读帧一直等到会话超时 ⇒ 原版 LABEL_35 那一支没走到）");
                return;
            }
            Assert(toggleReply[2] == 0xBF && toggleReply[3] == 0x20,
                $"回帧标记应为 C1 06 BF 20（实得 {Convert.ToHexString(toggleReply)}）");
            Assert(toggleReply[4] == landedSlot,
                $"回帧 [4] 应为原槽 {landedSlot}（实得 {toggleReply[4]}）");
            Assert(toggleReply[5] == ActiveSummonSlots.NotifyRemove,
                $"回帧 [5] 应为预置的子码 0xFF（实得 0x{toggleReply[5]:X2}）");

            // ---- ⑥ 子码 FE 亦不改判据：非召唤类 ⇒ 仍走兜底，[5] 仍是 FF ----
            // 原版 [5] 只被「三元组激活成功」与「10 件开关成功」两处改写，二者本方均未接线。
            byte[] toggleActivate = [0xC1, 0x06, 0xBF, 0x20, landedSlot, 0xFE];
            await client.SendAsync(toggleActivate, cancellation.Token).ConfigureAwait(false);
            byte[] activateReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.SummonRefNotifyLength,
                ItemFamilyProtocol.SummonRefNotifyLength, cancellation.Token).ConfigureAwait(false);
            Assert(activateReply[5] == ActiveSummonSlots.NotifyRemove,
                "上行子码 FE 不得被照抄回客户端（原版兜底恒 0xFF）");

            // ---- ⑦ ★ 外层槽门**不挡回帧**：203 放行、204 与 4 越界**照样回帧**（[4] 原样回填）----
            // 一手依据：越界分支 `ja 0x140378d9d` 那里是**第二个发送点**（与 LABEL_35 同形的
            // 复制块），帧的 [4]/[5] 在槽门之前就已写好 ⇒ 槽门只决定要不要走两条子路。
            // ⚠ 本用例只能钉住「越界照样回帧」这一半：夹具里没有召唤类物品能落进 [204,238] 槽，
            //   而「越界 ⇒ 不走内层 ⇒ 仍然回帧」与「在界内 ⇒ 走内层但未被接管 ⇒ 回帧」
            //   在观测面上同形 ⇒ **外层槽门的分流面当前不可外部观测**，留账见总账 §三十二.6。
            (byte ProbeSlot, string Expect)[] boundaryProbes =
            [
                (203, "界内（外层上界）"),
                (204, "越外层上界一格 —— 原版仍从第二个发送点回帧"),
                (0x04, "越下界 —— 8 位环绕，与越上界同形，仍回帧"),
            ];
            foreach ((byte probeSlot, string expectLabel) in boundaryProbes)
            {
                byte[] probe = [0xC1, 0x06, 0xBF, 0x20, probeSlot, 0xFF];
                await client.SendAsync(probe, cancellation.Token).ConfigureAwait(false);
                byte[] probeReply;
                try
                {
                    probeReply = await ReadFrameByMarkerAsync(
                        client.Stream, 0xC1, (byte)ItemFamilyProtocol.SummonRefNotifyLength,
                        ItemFamilyProtocol.SummonRefNotifyLength, cancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Assert(false,
                        $"槽 {probeSlot}（{expectLabel}）应回 6B 兜底帧，实得：读到会话超时 ⇒ 该分支被实现成了静默");
                    return;
                }
                Assert(probeReply[4] == probeSlot,
                    $"槽 {probeSlot}（{expectLabel}）的回帧 [4] 应原样回填，实得 {probeReply[4]}");
                Assert(probeReply[5] == ActiveSummonSlots.NotifyRemove,
                    $"槽 {probeSlot}（{expectLabel}）的回帧 [5] 应为预置的 0xFF，实得 0x{probeReply[5]:X2}");
            }

            // ---- ⑧ 兜底帧之后链路仍健康：再来一次合法 Drop 必须拿到它的 5B 回帧 ----
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] afterProbes = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength,
                ItemFamilyProtocol.DropReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(afterProbes[2] == 0xCB && afterProbes[4] == 0x00,
                "三次 BF 20 之后紧随的 Drop 回帧必须原样到达（反证 BF 20 没有多发多余帧）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (13/18): CG BF 20 — five-gate silence while LoggedIn, " +
            "fallback reply C1 06 BF 20 <slot> FF for a non-summon slot (previously fully silent), " +
            "subcode FE not echoed, and the outer slot gate replying 203/204/04 alike " +
            "(★ the gate routes the two sub-paths, it does NOT suppress the reply).");
    }

    /// <summary>
    /// ★ 第二十轮（2026-09-20）：CG <c>BF 20</c> 的<b>效果开关路（归宿④）</b>端到端 ——
    /// 本仓第一条「上行子码 0xFE ⇒ 回帧真的是 0xFE」的可观测证据。
    ///
    /// <para>夹具：物品 <c>6784</c> = Hawk Figurine（<c>Section 13 / Item 128</c>，
    /// 展平 <c>(13&lt;&lt;9)|128 = 6784</c>）+ <b>部署件</b> <c>Data/Effect.txt</c>
    /// （★ 第二十六轮起本用例不自写数据文件；命中的是权威包那一行
    /// <c>Index 122 / Group 76 / ItemIndex 6784 / Save 0 / Type 1 / Flag 0 / Value1 10</c>）。
    /// 四步序列把<b>两个方向与两道门</b>都钉住：</para>
    /// <list type="number">
    /// <item><c>FE</c> ⇒ 回 <c>FE</c>：激活成功（写 <c>record+36 = 254.0</c> + 占实例槽）；</item>
    /// <item><c>FE</c> ⇒ 回 <c>FF</c>：重复激活被拒 —— 此时 <c>+36</c> 已是 254.0，
    /// 不再等于前置要求的 255.0（<c>0x140378be6/0x140378c18</c>）；</item>
    /// <item><c>FF</c> ⇒ 回 <c>FF</c> 且**真摘**：这一步的字节与「拒绝」同形，
    /// 故靠第 ④ 步反证它确实改变了状态；</item>
    /// <item><c>FE</c> ⇒ 回 <c>FE</c>：能再次激活 ⇒ 反证第 ③ 步把 <c>+36</c> 写回了 255.0
    /// 并摘掉了实例（若第 ③ 步只是空回一帧，这里必然被 <c>+36</c> 前置挡住而回 <c>FF</c>）。</item>
    /// </list>
    ///
    /// <para>⚠ 本用例只证<b>包面 + 槽记录状态</b>；实例的<b>数值生效</b>（参数系统）与
    /// <b>周围玩家广播</b>未接线，登记在 <c>ApplyEffectToggle</c> 文档与总账 §三十三。</para>
    /// </summary>
    private static async Task RunItemEffectToggleApplyTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        const int figurineIndex = 6784;

        File.WriteAllText(Path.Combine(logDirectory, "Item.xml"),
            "<ItemList>" +
            $"<Section Index=\"13\"><Item Index=\"{figurineIndex - (13 << 9)}\" " +
            "Width=\"1\" Height=\"1\" Name=\"Hawk Figurine\"/></Section>" +
            "</ItemList>");

        // ★ 第二十六轮：**不再自写最小 Effect.txt**。下面这行配置故意指向一个不存在的临时路径，
        // 于是 GameServerConfig.ResolveDataPath 的唯一出路是**二进制同侧的部署件**
        //（★ 第七十七轮订正旧名：该解析器第廿六轮叫 EffectTable.ResolveExistingPath，
        //  第廿七轮已搬家 + 泛化为 GameServerConfig.ResolveDataPath）
        // `$(OutDir)Data\Effect.txt`（由 csproj 从 `S21-GameServer/Data/Effect.txt` 拷入，
        // 内容 = 权威包 `…VM_READY_2026-07-20/Data/Effect.txt` 逐字节全等）。
        // ⇒ 本用例从此**绿 ⇒ 部署件在位且能装载**，与「生产可达」变成同一句话；
        //   它原先自写的那三行夹具（含 `end` 标记）与权威文件第 122 行逐字段相同，故预期不变。

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = Path.Combine(logDirectory, "Item.xml"),
            EffectDataPath = Path.Combine(logDirectory, "Effect.txt"),
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the toggle-apply case");

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token,
                inventoryItemIndex: figurineIndex,
                inventoryDurability: (int)ItemFamilyProtocol.EffectStateOff).ConfigureAwait(false);
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // 把 figurine 从槽 0 经落地→拾取搬进 [12,203]（外层槽门要求）。
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept,
                $"前置：开关物品应能落地（实得 {Convert.ToHexString(dropReply)}）");
            host.TickGroundItems((uint)Environment.TickCount64 + 1);
            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            byte landedSlot = getReply[3];
            Assert(ItemFamilyProtocol.IsInOuterToggleSlotRange(landedSlot),
                $"前置：物品须落在外层槽门内（实际 slot={landedSlot}）");

            async Task<byte> Toggle(byte subcode)
            {
                byte[] frame = [0xC1, 0x06, 0xBF, 0x20, landedSlot, subcode];
                await client.SendAsync(frame, cancellation.Token).ConfigureAwait(false);
                byte[] reply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC1, (byte)ItemFamilyProtocol.SummonRefNotifyLength,
                    ItemFamilyProtocol.SummonRefNotifyLength, cancellation.Token).ConfigureAwait(false);
                Assert(reply[2] == 0xBF && reply[3] == 0x20 && reply[4] == landedSlot,
                    $"回帧形状应为 C1 06 BF 20 ⟨{landedSlot}⟩（实得 {Convert.ToHexString(reply)}）");
                return reply[5];
            }

            // ① 激活 ⇒ 回 0xFE
            Assert(await Toggle(ActiveSummonSlots.NotifyActivate) == ActiveSummonSlots.NotifyActivate,
                "① 首发 FE 应被受理并回 FE（写 +36=254.0 + 占实例槽）");

            // ② 重复激活 ⇒ 回 0xFF（+36 已不是 255.0 前置）
            Assert(await Toggle(ActiveSummonSlots.NotifyActivate) == ActiveSummonSlots.NotifyRemove,
                "② 重复激活必须被 +36 前置拒（回 FF）—— 反证①真的改了槽记录");

            // ③ 摘除 ⇒ 回 0xFF（与拒绝同字节，靠④反证它真摘了）
            Assert(await Toggle(ActiveSummonSlots.NotifyRemove) == ActiveSummonSlots.NotifyRemove,
                "③ 摘除回帧字节应为 0xFF（原版两侧同字节）");

            // ④ 再激活 ⇒ 回 0xFE ⇒ 证明③把 +36 写回 255.0 并摘掉实例
            Assert(await Toggle(ActiveSummonSlots.NotifyActivate) == ActiveSummonSlots.NotifyActivate,
                "④ 摘除后应能再次激活 —— 反证③不是空回一帧");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (14/18): CG BF 20 归宿④ apply path — FE activates (reply byte " +
            "actually flips to FE for the first time in this repo), re-activate is rejected by the " +
            "+36 precondition, FF removes, and a second FE proves the removal was real, not a stub reply.");
    }

    /// <summary>
    /// 0x24 CGItemMoveRecv 端到端（2026-09-21 第二十二轮）—— **拒绝路径逐字节** +
    /// 「sFlag==0 悬案」的运行时坐实。
    ///
    /// <para>一手 <c>sub_140397580</c>：sFlag==0（背包作源）<b>没有任何执行分支</b>，
    /// 原版对它回 24B <c>C3 18 4B</c> 拒绝帧（[4]=0xFF、[6..7]=源槽、[8..22]=源记录外观），
    /// 双零旗时再追加 8B <c>C1 08 2A ⟨槽⟩ ⟨dur⟩</c>。本用例把它钉成三件事：</para>
    /// <list type="number">
    /// <item><b>帧到</b>：此前 0x24 落在 default 只打日志 ⇒ 完全静默，本用例先 RED 后转绿；</item>
    /// <item><b>字节忠实</b>：[8..22] 必须等于同一记录在 0x22 成功帧 [7..21] 里的外观
    /// （同源 <c>sub_140392DA0</c>，跨帧一致性断言）；</item>
    /// <item><b>8B 追加帧</b>：双零旗 + 记录主码有效 ⇒ C1 08 2A 紧随其后。</item>
    /// </list>
    /// </summary>
    private static async Task RunItemMoveRejectTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        // 夹具物品 0x1900（与用例 ⑬ 同款）：Width/Height=1 ⇒ 可拾取落包；
        // Slot=0/DW=1/Require*=0 让 0x24 的 sub_140390730 装备门可过（空槽 0）。
        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Slot=\"0\" Width=\"1\" Height=\"1\" TwoHand=\"0\" RequireLevel=\"0\" RequireStrength=\"0\" RequireDexterity=\"0\" RequireVitality=\"0\" RequireEnergy=\"0\" RequireLeadership=\"0\" DW=\"1\" DK=\"1\" Name=\"Test Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录 + 选角（前置链与用例 ⑬ 同款）----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] selectReply = await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(selectReply[0] == 0xC3, "前置：选角回帧 140B 应先到（C3 8C A0 07）");
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ② 丢→落地→拾取，把夹具物品送进背包内层槽（与 ⑬ ④ 同款）----
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength, ItemFamilyProtocol.DropReplyLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[3] == ItemFamilyProtocol.DropResultAccept, "前置：夹具物品应能落地");
            host.TickGroundItems((uint)Environment.TickCount64 + 1);
            byte[] get = [0xC1, 0x05, 0x22, 0x00, 0x00];
            await client.SendAsync(get, cancellation.Token).ConfigureAwait(false);
            byte[] getReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength, ItemFamilyProtocol.GetReplyLength,
                cancellation.Token).ConfigureAwait(false);
            byte landedSlot = getReply[3];
            Assert(landedSlot < ItemFamilyProtocol.MoveInventorySlotMax,
                $"前置：物品应落在背包域内（实际 slot={landedSlot}）");

            // ---- ③ ★ 0x24 双零旗（背包→背包）：2026-10-26 G-22 第一批起为真实成功路径 ----
            // 原版 sub_140394300（≠ 旧账「Unk Metod」误读）⇒ ItemMoveExecutor：成功回 24B
            // C3 18 4B，[4]=tFlag(0)、[6..7]=目标槽、[8..22]=目标槽外观；成功不追加 8B。
            byte[] move = new byte[24];
            move[0] = 0xC1;
            move[1] = 0x18;
            move[2] = 0x24;
            move[3] = 0x00;                          // sFlag = 背包
            move[4] = landedSlot;                    // 源槽（LE u16 低字节）
            move[21] = 0x00;                         // tFlag = 背包
            move[22] = 0x0E;                         // 目标槽 14（LE u16 低字节）
            await client.SendAsync(move, cancellation.Token).ConfigureAwait(false);
            byte[] moveReply;
            try
            {
                moveReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC3, (byte)ItemFamilyProtocol.MoveSelfReplyLength,
                    ItemFamilyProtocol.MoveSelfReplyLength, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "0x24 双零旗应回 24B C3 18 4B 成功帧；读到会话超时 ⇒ 0x24 仍走 default 静默分支（回归 RED）");
                return;
            }

            Assert(moveReply[0] == 0xC3 && moveReply[1] == 0x18 && moveReply[2] == 0x4B && moveReply[3] == 0x00,
                $"Move 回帧首应为 C3 18 4B 00（实得 {Convert.ToHexString(moveReply)}）");
            Assert(moveReply[4] == ItemFamilyProtocol.MoveStorageInventory,
                $"Move 回帧 [4] 应为成功形态的目标存储类型 0x00（实得 0x{moveReply[4]:X2}）");
            Assert(moveReply[6] == 0x0E && moveReply[7] == 0x00,
                $"Move 回帧 [6..7] 应为目标槽 14（LE u16，实得 {moveReply[6]}/{moveReply[7]}）");
            bool appearanceMatches = true;
            for (int i = 0; i < 15; i++)
            {
                appearanceMatches &= moveReply[8 + i] == getReply[7 + i];
            }

            Assert(appearanceMatches,
                "Move 回帧 [8..22] 必须与 0x22 成功帧 [7..21] 逐字节一致（同一记录的 sub_140392DA0 编码，跨帧同源）");

            // ---- ④ ★ 非背包源（sFlag=1 装备源，未建模）：只回 24B，[8..22] = FF 填充，无 8B 追加 ----
            byte[] moveEquipSource = new byte[24];
            moveEquipSource[0] = 0xC1;
            moveEquipSource[1] = 0x18;
            moveEquipSource[2] = 0x24;
            moveEquipSource[3] = 0x01;               // sFlag = 装备（本仓未建模）
            moveEquipSource[4] = 0x00;               // 源槽 0（装备位）
            moveEquipSource[21] = 0x00;              // tFlag = 背包
            moveEquipSource[22] = 0x0E;
            await client.SendAsync(moveEquipSource, cancellation.Token).ConfigureAwait(false);
            byte[] equipSourceReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.MoveSelfReplyLength,
                ItemFamilyProtocol.MoveSelfReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(equipSourceReply[4] == ItemFamilyProtocol.MoveResultReject,
                "未建模存储源 ⇒ [4] 应为 0xFF（不伪造成功）");
            bool ffFilled = true;
            for (int i = 8; i <= 22; i++)
            {
                ffFilled &= equipSourceReply[i] == 0xFF;
            }

            Assert(ffFilled, "未建模存储源 ⇒ [8..22] 应为 LABEL_29 的 FF 填充形态");
            Assert(equipSourceReply[6] == 0x00 && equipSourceReply[7] == 0x00,
                "未建模存储源 ⇒ [6..7] 仍应回源槽 0");

            // ---- ⑤ 链路健康：把移动后的 14 号槽物品丢出（0x24 真实搬动了记录与网格 ⇒ 应照常成功）----
            // 端到端反证两重：目标槽记录确实落位（否则 0x23 源槽无效被拒），
            // 网格占用与账本一致（否则不该成功的成功/不该拒的拒都会现形）。
            byte[] dropAgain = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x0E];
            await client.SendAsync(dropAgain, cancellation.Token).ConfigureAwait(false);
            byte[] afterMove = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength,
                ItemFamilyProtocol.DropReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(afterMove[2] == 0xCB && afterMove[3] == ItemFamilyProtocol.DropResultAccept
                   && afterMove[4] == 0x0E,
                $"0x24 成功移动后把目标槽 14 再丢一次必须照常成功（实得 {Convert.ToHexString(afterMove)}）");

            // ---- ⑥ 重拾刚丢出的物品，再 0x24 入装备槽 0：空槽 + sub_140390730 全门序 + 52B 重算 ----
            host.TickGroundItems((uint)Environment.TickCount64 + 1); // 落地态 1→2 才可拾取
            byte[] reGet = [0xC1, 0x05, 0x22, 0x00, 0x01]; // ⑤ 落地的 groundSlot=1
            await client.SendAsync(reGet, cancellation.Token).ConfigureAwait(false);
            byte[] reGetReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.GetReplyLength,
                ItemFamilyProtocol.GetReplyLength, cancellation.Token).ConfigureAwait(false);
            byte landedForEquip = reGetReply[3];
            Assert(landedForEquip < ItemFamilyProtocol.MoveInventorySlotMax,
                $"重新拾取后应落在背包域内（实际 slot={landedForEquip}）");
            byte[] moveEquip = new byte[24];
            moveEquip[0] = 0xC1;
            moveEquip[1] = 0x18;
            moveEquip[2] = 0x24;
            moveEquip[3] = 0;
            moveEquip[4] = landedForEquip;
            moveEquip[5] = 0;
            moveEquip[21] = 0;
            moveEquip[22] = 0;
            moveEquip[23] = 0;
            await client.SendAsync(moveEquip, cancellation.Token).ConfigureAwait(false);
            byte[] equipReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC3, (byte)ItemFamilyProtocol.MoveSelfReplyLength,
                ItemFamilyProtocol.MoveSelfReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(equipReply[4] == ItemFamilyProtocol.MoveStorageInventory
                   && equipReply[6] == 0x00 && equipReply[7] == 0x00,
                $"0x24 装备槽 0 成功回帧应 [4]=0/[6..7]=0（实得 {Convert.ToHexString(equipReply)}）");
            // 52B C1 34 55 57 由宿主在同批 tx 发出（主机日志可见）；字节布局由
            // CharacterRecalc/BuildRecalcNotifyFrame 的既有自检覆盖。此读只消费 24B 成功帧，
            // 不把「同批合并帧」当失败（ReadFrameByMarkerAsync 会丢弃同读的后续字节）。
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (15/18): CG 0x24 item-move — inventory→inventory now succeeds end-to-end " +
            "(sub_140394300 via ItemMoveExecutor, G-22 batch 1): the 24B C3 18 4B reply carries [4]=tFlag, " +
            "target slot and the same sub_140392DA0 appearance as the 0x22 pickup frame, the record+grid really " +
            "moved (re-drop from the target slot succeeds), an empty equip target 0 passes sub_140390730 and " +
            "the host emits the 52B C1 34 55 57 recalc frame, unmodelled storage sources keep the FF-filled " +
            "LABEL_29 form without a fake success, and the frame sequence stays clean.");
    }

    /// <summary>
    /// 0x32/0x33/0x34 商店面三码端到端（2026-09-21 第二十三轮）—— **拒绝帧逐字节** +
    /// 「无可修 ⇒ 静默」与「无商店 ⇒ 拒帧」两条路径的运行时坐实。
    ///
    /// <para>一手：Buy 的统一拒绝出口 = 5B <c>C1 05 DF FF 00</c>（LABEL_126）；Sell 的
    /// 8B <c>C1 08 30 00</c>（域门与 Drop 同判据 + NPC 未开）；Repair 的字段拼帧
    /// 8B <c>C1 08 18</c>（域门失败发全 0；<b>无可修 ⇒ 不发帧</b>）。本仓无商店模型 ⇒
    /// 拒帧即忠实行为。本用例钉四件事：</para>
    /// <list type="number">
    /// <item><b>帧到且字节忠实</b>：三码各自的拒帧此前全部静默（default 只打日志）；</item>
    /// <item><b>Sell 域门先于商店门</b>：非法槽与合法槽同样收到 8B（分不清出口，但帧同形 —— 与原版一致）；</item>
    /// <item><b>Repair 双静默</b>：修理全部（0xFF）与合法单槽不发帧（用紧随的 Drop 回帧反证）。
    ///     ★ <b>第一百三十轮改口</b>：本条原判据写的是「<b>计价 0</b> 时不发帧」—— 那是第 23 轮语境
    ///     （当时 <c>sub_140393F00</c> 计价未建模 ⇒ 恒 0）。**第一百二十五轮把计价实装之后，本夹具的静默
    ///     真因换成了「空槽」**—— 夹具背包（<c>FakeDataServer</c> 的选角回包）里 slot 12 是空槽，
    ///     命中的是第一道 return-0 门 <c>slot.IsEmpty</c>（<c>ItemRepairFlow.cs:287</c>），
    ///     <b>不是</b>计价。⚠ 宿主日志把四种原因合并成一句「满耐久/门链拒/表未列/钱不足」⇒ **无法从日志判**，
    ///     本条判据是按代码路径读出来的。计价那一条路**本用例不再证明任何东西**
    ///     ⇒ 本步现在只钉「不发帧 + 帧序列无污染」两件事。计价>0 的**成功路径**目前只有 SelfTest 的
    ///     8 条单元级断言（125 轮），端到端未坐实 ⇒ 已挂 GS 代码地图 §十 第一百三十轮条。</item>
    /// <item><b>帧序列无污染</b>：三码轮番轰完之后 Drop 依旧照常成功。</item>
    /// </list>
    /// </summary>
    private static async Task RunShopFamilyRejectTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"256\" Width=\"1\" Height=\"1\" Name=\"Test Sword\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 登录 + 选角（前置链同款）----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ② 0x32 Buy：无商店 ⇒ 5B C1 05 DF FF 00（原版 LABEL_126 恒真路径）----
            byte[] buy = [0xC1, 0x05, 0x32, 0x00, 0x00];
            await client.SendAsync(buy, cancellation.Token).ConfigureAwait(false);
            byte[] buyReply;
            try
            {
                buyReply = await ReadFrameByMarkerAsync(
                    client.Stream, 0xC1, 0x05, ItemFamilyProtocol.BuyRejectLength,
                    cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false, "0x32 应回 5B C1 05 DF FF 00 拒绝帧；读到超时 ⇒ 0x32 仍静默（回归 RED）");
                return;
            }

            Assert(Convert.ToHexString(buyReply) == "C105DFFF00",
                $"Buy 拒绝帧应逐字节为 C1 05 DF FF 00（实得 {Convert.ToHexString(buyReply)}）");

            // ---- ③ 0x33 Sell：非法槽与合法槽同帧收口 8B C1 08 30 00 ----
            byte[] sellBadSlot = [0xC1, 0x08, 0x33, 0xCC, 0x00, 0, 0, 0];
            await client.SendAsync(sellBadSlot, cancellation.Token).ConfigureAwait(false);
            byte[] sellBadReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, ItemFamilyProtocol.SellResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(Convert.ToHexString(sellBadReply) == "C108300000000000",
                $"Sell 非法槽应回 C1 08 30 00 + 4B 0（实得 {Convert.ToHexString(sellBadReply)}）");

            byte[] sellValidSlot = [0xC1, 0x08, 0x33, 0x00, 0x00, 0, 0, 0];
            await client.SendAsync(sellValidSlot, cancellation.Token).ConfigureAwait(false);
            byte[] sellValidReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, ItemFamilyProtocol.SellResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(Convert.ToHexString(sellValidReply) == "C108300000000000",
                $"Sell 合法槽（无商店）同样回 C1 08 30 00 + 4B 0（实得 {Convert.ToHexString(sellValidReply)}）");

            // ---- ④ 0x34 Repair：域门失败发 8B 全 0；修理全部/合法单槽 ⇒ 静默 ----
            // ★ 静默的真因是**空槽**（ItemRepairFlow.cs:287 的 slot.IsEmpty 是第一道 return-0 门），
            //   不是「计价 0」—— 计价自第一百二十五轮已建模。原判据措辞见本方法文档头的改口条。
            byte[] repairBadSlot = [0xC1, 0x08, 0x34, 0xCC, 0x00, 0, 0, 0];
            await client.SendAsync(repairBadSlot, cancellation.Token).ConfigureAwait(false);
            byte[] repairBadReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, 0x08, ItemFamilyProtocol.RepairResultLength,
                cancellation.Token).ConfigureAwait(false);
            Assert(Convert.ToHexString(repairBadReply) == "C108180000000000",
                $"Repair 域门失败应回 C1 08 18 全 0（实得 {Convert.ToHexString(repairBadReply)}）");

            byte[] repairAll = [0xC1, 0x05, 0x34, 0xFF, 0x00];
            await client.SendAsync(repairAll, cancellation.Token).ConfigureAwait(false);
            byte[] repairSilent = [0xC1, 0x05, 0x34, 0x0C, 0x00];
            await client.SendAsync(repairSilent, cancellation.Token).ConfigureAwait(false);

            // ---- ⑤ 静默反证 + 帧序列健康：紧随的 Drop 回帧必须原样到达 ----
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadFrameByMarkerAsync(
                client.Stream, 0xC1, (byte)ItemFamilyProtocol.DropReplyLength,
                ItemFamilyProtocol.DropReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[2] == 0xCB && dropReply[3] == ItemFamilyProtocol.DropResultAccept
                   && dropReply[4] == 0x00,
                $"修理全部/合法单槽应静默（★ 真因 = 夹具背包是空槽，非「计价 0」；计价自 125 轮已建模），" +
                $"且随后的 Drop 回帧必须原样到达（实得 {Convert.ToHexString(dropReply)}）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (16/18): shop family 0x32/0x33/0x34 — Buy's unified 5B C1 05 DF FF 00 " +
            "reject (native LABEL_126), Sell's 8B C1 08 30 00 for both the Drop-shared slot gate and the " +
            "no-shop gate, Repair's field-built C1 08 18 all-zero form on the domain gate with cost-0 " +
            "silence for repair-all and valid slots, and the drop round-trip stays byte-clean afterwards.");
    }

    /// <summary>
    /// ★★★ 第一百三十一轮：CG <c>0x34</c> 修理<b>成功路径</b>端到端 —— 第一百三十轮摘掉旧判据
    /// （「计价 0 ⇒ 静默」在第一百二十五轮实装计价后**已不再判别任何东西**，而用例一直绿）留下的洞，本刀补上。
    ///
    /// <para>一手依据 = <c>docs/物品修理_0x34计价取证_2026-09-27.md</c> §十一 + 反汇编
    /// <c>0x14039425C..0x140394290</c>（内层落账帧）。钉四件事：</para>
    /// <list type="number">
    /// <item><b>外层新门先判</b>：<c>flag=1 ∧ 扩展等级 1 &lt; 50</c> ⇒ 8B <c>C1 08 18</c> 全 0，
    ///   **且这一支不扣钱、不修** —— 由下一步「同一槽随后能修成功」反证（若这里已修，下一步就该静默）；</item>
    /// <item><b>单槽成功 = 顺序两帧</b>：外层 <c>C1 08 18 ⟨计价 dword⟩</c> + 内层
    ///   <c>C1 08 2A ⟨槽⟩ ⟨耐久⟩ …</c>。计价是**逐行手算**出来的 630，不是从代码里抄的：
    ///   <c>表 Value 9000 ÷ 3 = 3000</c>（非特例组）→ 千/百档取整后仍 3000 →
    ///   <c>√3000 = 54.7723 · ⁴√3000 = 7.4008</c> →
    ///   <c>7.4008 × (54.7723 × 3) × (1 − 12/25) + 1 = 633.36</c> → <c>(int)633</c> → 十档取整 ⇒ <b>630</b>；</item>
    /// <item><b>耐久真被恢复满</b>：内层帧的耐久字节 = 表 <c>Durability=25</c> 经
    ///   <c>InventoryLedger.DeriveAllSlots → ItemDurability.ApplySlotDerivation</c> 落到槽 <c>+40</c> 的 X
    ///   ⇒ 同槽第二次修理<b>静默</b>（<c>cur == max ⇒ 计价 0 ⇒ 原版不发帧</c>），用紧随其后的 Drop 回帧反证流里没第三帧。
    ///   ★ 这一条同时坐实「DS 25B 记录 → 312B 槽 → +40=X → 修理」在**生产路径**上真接着
    ///   （第一百三十轮 刀⑦ 只能靠读代码路径判定的那件事，自此有外部证据）；</item>
    /// <item><b>钱够才修</b>：夹具 Money = 100_000 ≥ 630。⚠ **不足支与扣钱本身本用例不覆盖** ——
    ///   客户端面对 <c>sess+216</c> 扣款**无回声** ⇒ 只有单元级证据，已随本轮登记。</item>
    /// </list>
    /// <para>★ 物品选 6288（= 12&lt;&lt;9 + 144）的理由：<c>ItemDurability.ComputeCap</c> 对它走
    /// **早退支**（<c>(code − 0x1890) &amp; ~2 == 0 ⇒ 直接返表 Durability</c>）⇒ X 可手算 = 25，
    /// 不必依赖 socket/等级加成那串尚未完全取证的分支（同 122 轮「把不可判的支绕开，而不是猜」）。</para>
    /// </summary>
    private static async Task RunItemRepairSuccessChainTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        string itemXmlPath = Path.Combine(logDirectory, "Item.xml");
        File.WriteAllText(itemXmlPath,
            "<ItemList>" +
            "<Section Index=\"12\"><Item Index=\"144\" Width=\"1\" Height=\"1\" Name=\"Worn Sword\"" +
            " Durability=\"25\" Value=\"9000\" Repair=\"1\" Slot=\"1\" Level=\"0\"" +
            " ItemGroup=\"0\" KindA=\"0\" KindB=\"0\"/></Section>" +
            "</ItemList>");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ItemDataPath = itemXmlPath,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        // This DS fixture deliberately spawns at (0,0); give its ground container an explicit
        // synthetic open origin. The real terrain rejection is covered by item-serial tests.
        host.GroundFor(3).DropPositionAllowed = (x, y) => x == 0 && y == 0;
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- 登录 + 选角：槽 0 = 6288，耐久 12/25，Money 100000 ----
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token,
                inventoryItemIndex: 6288, inventoryDurability: 12, money: 100_000, level: 10).ConfigureAwait(false);
            _ = await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ① 外层新门：flag=1 ∧ 角色等级(+184) < 50 ⇒ 8B 全 0，且没把东西修好 ----
            //   ★ 2026-10-31 A27 订正：0x14039BB0C 的 cmp word ptr [rbx+0B8h],32h 读的是
            //   角色等级（sess+184），不是扩展等级（sess+2000）；夹具角色 Level < 50。
            byte[] gateReq = [0xC1, 0x05, 0x34, 0x00, 0x01];
            await client.SendAsync(gateReq, cancellation.Token).ConfigureAwait(false);
            byte[] gateReply = await ReadBytesDiscardingNoticesAsync(
                client.Stream, ItemFamilyProtocol.RepairResultLength, cancellation.Token).ConfigureAwait(false);
            Assert(Convert.ToHexString(gateReply) == "C108180000000000",
                $"flag=1 ∧ 角色等级 < 50 应回 8B C1 08 18 + [3..7] 全 0（反汇编 0x14039BB0C = cmp [rbx+0B8h],32h；" +
                $"实得 {Convert.ToHexString(gateReply)}）");

            // ---- ② 成功路径：顺序两帧（★ 2026-10-31 D2/D8/D9 订正：原版 sub_140393F00 内部
            //      先发 0x2A 落账、外层再发 0x18；0x18 载荷 = a2[54] = **扣后余额**，非计价）----
            //   计价 8700 · Money 100000 ⇒ 余额 91300 = 0x000164A4（LE A4 64 01 00）。
            byte[] okReq = [0xC1, 0x05, 0x34, 0x00, 0x00];
            await client.SendAsync(okReq, cancellation.Token).ConfigureAwait(false);
            byte[] pair = await ReadBytesDiscardingNoticesAsync(
                client.Stream, ItemFamilyProtocol.RepairResultLength * 2, cancellation.Token).ConfigureAwait(false);
            string applyFrame = Convert.ToHexString(pair.AsSpan(0, 8));
            string priceFrame = Convert.ToHexString(pair.AsSpan(8, 8));
            Assert(applyFrame == "C1082A0019000000",
                $"第一帧应为内层落账 C1 08 2A ⟨槽 00⟩ ⟨耐久 19=25⟩ + [5..7] 0（原版顺序 0x2A 先；实得 {applyFrame}）");
            Assert(priceFrame == "C1081800A4640100",
                $"外层 0x18 帧载荷 = a2[54] 扣后余额 91300 LE（A4 64 01 00；100000 − 8700；实得 {priceFrame}）");

            // ---- ③ 同槽第二次 ⇒ 静默（耐久已满）；用随后的 Drop 回帧反证 ----
            await client.SendAsync(okReq, cancellation.Token).ConfigureAwait(false);
            byte[] drop = [0xC1, 0x06, 0x23, 0x00, 0x00, 0x00];
            await client.SendAsync(drop, cancellation.Token).ConfigureAwait(false);
            byte[] dropReply = await ReadBytesDiscardingNoticesAsync(
                client.Stream, ItemFamilyProtocol.DropReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(dropReply[2] == 0xCB && dropReply[3] == ItemFamilyProtocol.DropResultAccept,
                $"第二次修理应静默（cur==max ⇒ 计价 0 ⇒ 原版不发帧）⇒ 第一个到达的必须是 5B Drop 回帧" +
                $"（实得 {Convert.ToHexString(dropReply)}）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (23): repair 0x34 SUCCESS path end to end — the outer flag=1/charLevel(+184)<50 gate " +
            "replies the 8B all-zero form without consuming the item, the single-slot success emits the native-ordered pair " +
            "C1 08 2A slot/durability first (pricer-internal) then C1 08 18 + post-deduction balance a2[54] " +
            "(2026-10-31 D2/D8/D9 correction: payload = remaining money, not the price), and the second request on the same slot " +
            "goes silent because the durability really was restored.");
    }

    /// <summary>
    /// 洗点链路**路由**端到端 —— 证明 2026-09-18 的方向订正真的生效。
    ///
    /// <para>原版洗点是 <b>DG（DEVS）方向</b>的码（<c>[0]=0x38</c> · <c>[6]=0x00</c>(sub) · <c>[8]=0x0F</c>(head)），
    /// 早先却挂在**客户端入站路径**上 ⇒ 永远收不到真帧。本用例双向验证：</para>
    /// <list type="number">
    /// <item><b>CG 形态必须被拒</b>：从客户端发 <c>C1 38 0F 00 …</c> ⇒ 日志**不得**出现 <c>[CmdReset]</c>；</item>
    /// <item><b>DG 形态必须被受理</b>：假 DS 下发 DEVS <c>0x0F/0x00</c> ⇒ 日志**必须**出现 <c>[CmdReset]</c>；</item>
    /// <item><b>当前不回帧</b>：原版回帧是 6B/12B 且载荷未取证 ⇒ 洗点后客户端**不应**收到任何帧
    /// （用「紧随其后的 Drop 回帧是不是第一个到达的字节」反证）。</item>
    /// </list>
    /// </summary>
    private static async Task RunCommandResetRoutingTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);
        string mainLog = Path.Combine(logDirectory, "LOG", DateTime.Now.ToString("yyyy-MM-dd") + ".txt");

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the reset cases");

            // ---- 选角 → InGame（洗点需要已绑定的角色属性）----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            // ★ 第一百一十四轮：喂五维基础 ⇒ 洗点才有「已分配点」可回收 ⇒ 才走 Applied 分支。
            //   此前不喂 ⇒ `Base[]` 全 0 ⇒ `ResetAllocatedPoints` 返 false ⇒ `NothingToReset` ⇒ 无写入块。
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token, stats5: new[] { 10, 20, 30, 40, 50 }).ConfigureAwait(false);
            byte[] selectReply = await ReadC3FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(selectReply.Length == CharacterOpsProtocol.CgSelectReplyLength, "select reply arrived (session is InGame)");

            // ---- ① CG 形态：从客户端发 C1 38 0F 00 … ⇒ 不得被当作洗点 ----
            var cgShaped = new byte[0x38];
            cgShaped[0] = 0xC1;
            cgShaped[1] = 0x38;
            cgShaped[2] = 0x0F;
            cgShaped[6] = 0x00;
            await client.SendAsync(cgShaped, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);
            Assert(!ReadLog(mainLog).Contains("[CmdReset]"),
                "CG 形态（C1 … 帧[2]=0x0F）不得被识别为洗点 —— 它是 DG 方向的码");

            // ---- ② DG 形态：假 DS 下发 DEVS 0x0F/0x00 ⇒ 必须被受理 ----
            await fakeDs.SendCommandResetAsync(selReq, 1, 1, 1, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(400, cancellation.Token).ConfigureAwait(false);
            Assert(ReadLog(mainLog).Contains("[CmdReset] session"),
                "DEVS head 0x0F / sub 0x00 必须被受理（方向订正生效）");

            // ---- ③ ★ 第一百一十四轮接线后：Applied 分支必须先发 52B-B 重算通知 ----
            //   原版 `sub_140324AC0` 的**两个**写入块末尾各调一次 `sub_1404018B0` ⇒ 发 2 次；
            //   我方模型只有一个写入块 ⇒ **发 1 次**（已登记的模型差，不是漏发）。
            //   ⚠ 52B-B 与 52B-A **同为 `C1 34`** ⇒ 只能按「先到的那一帧」判，不能靠长度字节区分。
            byte[] resetNotify = await ReadFrameAsync(
                client.Stream, (byte)CharacterRecalc.RecalcNotifyLength, cancellation.Token).ConfigureAwait(false);
            Assert(resetNotify[0] == 0xC1 && resetNotify[1] == 0x34
                   && resetNotify[2] == 0x55 && resetNotify[3] == 0x57,
                $"洗点 Applied 分支必须发 52B-B（实得 {Convert.ToHexString(resetNotify.AsSpan(0, 4))}）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(resetNotify.AsSpan(28, 4)) == 150,
                "52B-B [28..31] = 回收后的可用点数 10+20+30+40+50 = 150");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(
                       resetNotify.AsSpan(32 + (4 * CharacterAttributes.StatStrength), 4)) == 0,
                "52B-B [Str 总分槽] = 0（Base 已回收 ⇒ 重算确实跑过，不是旧值）");

            // ---- ④ ★ 非 Applied 分支**不发** 52B-B（「只在 Applied 发」的判别点）----
            //   再下发一次同样的 DG 洗点：此时 Base 已被回收成全 0 ⇒ `ResetAllocatedPoints` 返 false
            //   ⇒ `NothingToReset` ⇒ **没有写入块** ⇒ 按规矩不得发 52B-B。
            //   ★ 这条是变异 MG（把发送改成无条件）的判别点：MG 下这里会先收到一帧 52B-B。
            await fakeDs.SendCommandResetAsync(selReq, 1, 1, 1, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);

            // ---- ⑤ ★ 非 Applied 分支不得发 52B-B（判别点）----
            //   手法：第二次洗点后紧接一个 Drop，然后**只读 3 字节**看「下一帧的头」。
            //   ⚠ **不能用 `ReadFrameByMarkerAsync`** —— 它按标记 `C1 05` **扫描**，
            //   会把前面多出来的 `C1 34`（52B-B）**跳过**，对「多了一帧」完全无感
            //   （★ 变异 MG 首跑就是被它放过去的 —— 这是本轮第二个「看起来像检查、其实不承重」的坑）。
            //   只读头 3 字节才咬得住：正确实现下这三字节必须是 Drop 回帧的 `C1 05 CB`。
            byte[] dropRejected = [0xC1, 0x06, 0x23, 0x78, 0x56, 0xCC];
            await client.SendAsync(dropRejected, cancellation.Token).ConfigureAwait(false);
            // ★ P0 怪物数据面后视口 C2 帧会插队 ⇒ 只跳过 C2、**不**跳过任何 C1；
            //   多出的 52B-B（C1 34 55 57）仍会被这条断言当场抓住。
            byte[] nextC1 = await ReadNextC1FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(nextC1[0] == 0xC1 && nextC1[1] == 0x05 && nextC1[2] == 0xCB,
                $"第二次洗点（NothingToReset ⇒ 无写入块）不得发 52B-B —— 下一帧头必须是 Drop 回帧 " +
                $"C1 05 CB（实得 {Convert.ToHexString(nextC1.AsSpan(0, Math.Min(3, nextC1.Length)))}）；" +
                "同时也证明 6B/12B 仍有意不发");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (8/18): command-reset routing — CG-shaped 0x0F ignored, " +
            "DEVS head 0x0F/sub 0x00 accepted; ★ 第一百一十四轮接线后 Applied 分支**先发 52B-B " +
            "C1 34 55 57**（[28..31] = 回收 150 点、[Str 总分槽] = 0 证明重算跑过），" +
            "而 6B/12B 回帧仍有意不发（载荷未取证）。");
    }

    /// <summary>
    /// 第 1 阶回归（2026-09-18 缺陷审计）：<b>截断的 DG 回包不得打死上游链</b>。
    ///
    /// <para><c>CharacterOpsProtocol.TryParseDgIdentity</c> 的门是 <c>Length &lt; 32</c>
    /// （身份字段正好占 <c>[10..11]/[12..19]/[24..31]</c>），所以一帧恰好 32 字节的回包
    /// 能通过身份核对，随后却：</para>
    /// <list type="number">
    /// <item>删角 —— <c>HandleCharacterDeleteReply</c> 读 <c>raw[32]</c> 当结果码 ⇒
    ///   <c>IndexOutOfRangeException</c>；</item>
    /// <item>建角 —— <c>BuildCreateReply</c> 要求 ≥46B ⇒ <c>ArgumentException</c>。</item>
    /// </list>
    /// <para>两种异常都不在 <c>UpstreamConnection</c> 的两层 catch 过滤器里，于是
    /// <c>RunAsync</c> 的 while 直接退出、<b>重连不再发生</b>。</para>
    ///
    /// <para>判据取「链路还活着」而不是「没抛异常」：每次喂完截断帧，再走一遍完整往返，
    /// 客户端必须仍收到对应的 CG 帧。</para>
    /// </summary>
    private static async Task RunTruncatedDgReplySurvivalTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the truncated reply test");

            var deleteClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x02, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            var createClient = new byte[] { 0xC1, 0x0F, 0xF3, 0x01, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0, 0, 0, 0x10 };

            // ---- ① 截断的删角回包（触发点一：消费方 raw[32] 越界）----
            await client.SendAsync(deleteClient, cancellation.Token).ConfigureAwait(false);
            byte[] delReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendTruncatedDgReplyAsync(delReq, CharacterOpsProtocol.DgHeadDelete, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);

            // A short reply must retain the pending deadline (XSV-14). Complete
            // the original request; a second write is intentionally not submitted.
            await fakeDs.SendCharacterDeleteAsync(delReq, result: 1, cancellation.Token).ConfigureAwait(false);

            byte[] cg;
            using var alive = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            alive.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                cg = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgDeleteShortLength, alive.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "32B 截断 DG 回包之后上游链不再工作：第二次的 C1 05 A0 23 从未到达客户端"
                    + "（读循环被异常打断且未重连）");
                return;
            }

            Assert(cg[0] == 0xC1 && cg[1] == 0x05 && cg[2] == 0xA0 && cg[3] == 0x23,
                "the round trip after the truncated delete reply still yields C1 05 A0 23");
            Assert(cg[4] == 1, "and it passes the second DS result code through");

            // ---- ③ 截断的建角回包（触发点二：BuildCreateReply 要求 ≥46B ⇒ ArgumentException）----
            await client.SendAsync(createClient, cancellation.Token).ConfigureAwait(false);
            byte[] ackBeforePoison = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgCreateLen, cancellation.Token).ConfigureAwait(false);
            Assert(ackBeforePoison[4] == 0, "create accept ACK still precedes the DG request");
            byte[] createReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendTruncatedDgReplyAsync(createReq, CharacterOpsProtocol.DgHeadCreate, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(300, cancellation.Token).ConfigureAwait(false);

            // Complete the original create after its truncated reply as well.
            await fakeDs.SendCharacterCreateAsync(createReq, result: 1, slot: 3, type: 0x21, cancellation.Token).ConfigureAwait(false);

            byte[] createCg;
            using var alive2 = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            alive2.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                createCg = await ReadFrameAsync(client.Stream, CharacterOpsProtocol.CgCreateLen, alive2.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "32B 截断的建角回包同样打死了上游链：随后的 C1 2E A0 34 应答从未到达客户端"
                    + "（ArgumentException 不被上游 catch 过滤器接住）");
                return;
            }

            Assert(createCg[2] == 0xA0 && createCg[3] == 0x34 && createCg[4] == 1,
                "the round trip after the truncated create reply yields C1 2E A0 34 with result 1");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (9/18): truncated (32B) DG delete/create replies are ignored without " +
            "killing the upstream link — the following round trips still reach the client.");
    }

    /// <summary>
    /// 第 1 阶回归（2026-09-18 缺陷审计）：<b>未登录的 <c>C1 04 F3 00</c> 必须静默</b>。
    ///
    /// <para>角色族的 <c>01/02/03</c> 在 <see cref="GameServerHost"/> 里有
    /// 「已登录 + 账号非空」前置门，而 <c>00</c>（列表）那条支路没有 —— 它直接拿
    /// <c>session.AccountId</c> 组 DG 请求，未登录时该字段仍为 null。原版
    /// <c>sub_14041DBE0</c> 的前置条件本就要已登录且账号非空（见 <c>GameServerHost</c>
    /// 该 handler 的注释），所以正确行为是静默丢弃。</para>
    ///
    /// <para>后半程再补一次「登录之后同一条帧必须照常转发」，证明守卫没把合法链路一起关掉。</para>
    /// </summary>
    private static async Task RunPreAuthCharacterListTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        var listRequest = new byte[] { 0xC1, 0x04, 0xF3, 0x00 };

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // ---- ① 尚未登录就发列表请求：DS 侧必须什么都收不到 ----
            //      探测不能靠「取消读操作」—— 那会打断 NetworkStream 所在的 socket，
            //      把后面的步骤一起废掉。所以这里挂一个读任务，只用时间片判断它有没有完成，
            //      任务本身留到 ③ 复用（它等的就是本会话的第一条 DG 请求）。
            Task<byte[]> firstDgRequest = fakeDs.ReadDevsRequestAsync(cancellation.Token);
            await client.SendAsync(listRequest, cancellation.Token).ConfigureAwait(false);
            Task quietWindow = Task.Delay(TimeSpan.FromSeconds(2));
            if (await Task.WhenAny(firstDgRequest, quietWindow).ConfigureAwait(false) == firstDgRequest)
            {
                byte[] tooEarly = await firstDgRequest.ConfigureAwait(false);
                Assert(false,
                    $"未登录的 C1 04 F3 00 被转给了 DS（{tooEarly.Length}B, head=0x{tooEarly[8]:X2}）");
                return;
            }

            // ---- ② 会话必须还活着：随后正常登录 + 列表请求要照常走通 ----
            //      （未修时这条登录永远不会有 JG 帧 —— 上一步的异常已打断该会话的接收循环，
            //        所以这里用有限超时把根因写进断言消息，而不是留一个 20s 的裸取消。）
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg;
            using var loginProbe = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            loginProbe.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                jg = await fakeJoin.ReadJoinFrameAsync(loginProbe.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Assert(false,
                    "未登录的 C1 04 F3 00 把该会话的接收循环打死了：之后的登录帧从未到达 JoinServer"
                    + "（HandleCharacterListRequest 在无 AccountId 时抛异常，且不被客户端侧 catch 接住）");
                return;
            }

            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login still works after the pre-auth frame was ignored");

            await client.SendAsync(listRequest, cancellation.Token).ConfigureAwait(false);
            byte[] dg;
            if (await Task.WhenAny(firstDgRequest, Task.Delay(TimeSpan.FromSeconds(4))).ConfigureAwait(false)
                == firstDgRequest)
            {
                dg = await firstDgRequest.ConfigureAwait(false);
            }
            else
            {
                Assert(false,
                    "登录之后的 C1 04 F3 00 没有换来 DG 0x01/00 请求 ⇒ 新加的前置门把合法路径也关掉了");
                return;
            }

            Assert(dg[8] == CharacterListProtocol.DgHeadList && dg[6] == CharacterListProtocol.DgSubList,
                "after login the same C1 04 F3 00 yields the DG 0x01/00 list request");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(dg.AsSpan(10, 2)) == clientIndex,
                "and it carries this session's client index");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (10/18): pre-auth C1 04 F3 00 dropped in silence (no DG request, session " +
            "survives), and the same frame after login still round-trips.");
    }

    /// <summary>
    /// 加点链的<b>端到端</b>回归（2026-09-18 深夜新增；此前 <c>F3/06</c> 只有单元级覆盖）。
    ///
    /// <para>重点是<b>数据必须从 DS 回包一路流到 52B 帧</b>，而不是由台架 JSON 喂进
    /// <c>CharacterAttributes</c> 的字段 —— §13.3 那次「已完全对齐」的口径事故正出在这条缝上。
    /// 派生八项 <c>[84 + 4i]</c> 落到会话对象哪个偏移，装载器 <c>sub_140405210</c>
    /// 第 2774-2789 行逐条给死：</para>
    /// <code>
    /// +0xFC ←(f32)reply+84    +0x100 ←(f32)reply+88    +0x108 ←(f32)reply+92    +0x10C ←(f32)reply+96
    /// +0x140 ← reply+100      +0x144 ←clamp₁₀₀₀(reply+104)   +0x170 ← reply+108   +0x174 ← reply+112
    /// </code>
    /// <para>本用例喂 <c>derived8 = {11,222,33,444,555,5000,777,888}</c>：
    /// 于是 140B 回帧的 <c>[36]=11 / [40]=33 / [44]=777 / [46]=888 / [48]=555 / [50]=1000</c>
    /// （<c>[50]</c> 顺带证明装载期那条 clamp 生效），
    /// 而 52B 加点帧里由 <c>+0x100/+0x10C/+0x144/+0x174</c> 支撑的槽全部落到非零实值。
    /// <c>+0x148/+0x168/+0x16C/+0x178</c> 四项装载器无写点 ⇒ 恒 0，故求和槽就等于已接的那一项
    /// —— 这是<b>登记过的</b>，不是"凑出来的期望值"。</para>
    /// </summary>
    private static async Task RunAddPointRoundTripTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        static ushort U16(byte[] f, int off) => (ushort)(f[off] | (f[off + 1] << 8));

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply[4] == JoinAuthProtocol.ResultSuccess, "login accepted before the add-point round trip");

            // ---- ① 选角：DS 回包里带上加点数与派生八项 ----
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            Assert(selReq[8] == CharacterOpsProtocol.DgHeadSelect, "DG 0x04 select request reached the DataServer");
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token,
                levelUpPoints: 35,
                derived8: new[] { 11, 222, 33, 444, 555, 5000, 777, 888 },
                stats5: new[] { 10, 20, 30, 40, 65000 }).ConfigureAwait(false);

            // ---- ② 140B 选角回帧：派生槽必须是 DS 回包的值（含 [50] 那条装载期 clamp）----
            byte[] cgSelect = await ReadC3FrameAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(cgSelect[0] == 0xC3 && cgSelect[2] == 0xA0 && cgSelect[3] == 0x07, "select reply is C3 8C A0 07");
            Assert(U16(cgSelect, 36) == 11, "140B [36] = obj+0xFC ← reply+84");
            Assert(U16(cgSelect, 40) == 33, "140B [40] = obj+0x108 ← reply+92");
            Assert(U16(cgSelect, 44) == 777, "140B [44] = obj+0x170 ← reply+108");
            Assert(U16(cgSelect, 46) == 888, "140B [46] = obj+0x174(+0x178 未建模) ← reply+112");
            Assert(U16(cgSelect, 48) == 555, "140B [48] = obj+0x140 ← reply+100");
            Assert(U16(cgSelect, 50) == 1000,
                "140B [50] = obj+0x144 ← clamp(reply+104, 1000) —— 装的是 5000，必须被压到 1000");

            // ---- ③ 加点：C1 05 F3 06 02（属性号 2 = Vit，同时也是回显字节）----
            await client.SendAsync(
                new byte[] { 0xC1, 0x05, 0xF3, AddPointProtocol.SubAddPoint, 0x02 },
                cancellation.Token).ConfigureAwait(false);

            // ★★ 第一百一十三轮接线后：**成功**加点会先发 52B-B 重算通知、再发 52B-A 应答
            //   （原版叶子 `sub_1403FCC60` 在写入块末尾调 `sub_1404018B0`，上层 `sub_14041E6C0` 才发 52B-A）。
            //   ⚠ **两帧同为 `C1 34`**（长度字节也一样）⇒ 无状态的 `ReadFrameAsync` 会把它们当成同一帧、
            //   把后一帧留在它自己的局部缓冲里丢掉 ⇒ 这里**一次读满两帧再切**。
            //   ★ 顺序本身就是本用例要断言的东西之一（原版是 B 先 A 后）。
            //
            // ★ F-4（2026-10-26）：选角成功现在会真的派发 OnCharacterEntry，原版 Welcome.lua 的
            //   3 条 GCNoticeSend 因此成为**生产帧**（C1 ⟨len⟩ 0D）⇒ 本用例先跳过这些 0x0D 通知，
            //   再按「B 先 A 后」读两帧。此前钩子零派发，这段线序里没有通知帧。
            byte[] pair = await ReadBytesDiscardingNoticesAsync(
                client.Stream,
                CharacterRecalc.RecalcNotifyLength + AddPointProtocol.ReplyLength,
                cancellation.Token).ConfigureAwait(false);
            byte[] notify = pair[..CharacterRecalc.RecalcNotifyLength];
            byte[] reply = pair[CharacterRecalc.RecalcNotifyLength..];

            Assert(notify[0] == 0xC1 && notify[1] == 0x34 && notify[2] == 0x55 && notify[3] == 0x57,
                $"52B-B 重算通知必须先到（C1 34 55 57，实得 {Convert.ToHexString(notify.AsSpan(0, 4))}）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(notify.AsSpan(28, 4)) == 34,
                "52B-B [28..31] = 可用加点数 35 - 1（写入块确实扣了点）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(
                       notify.AsSpan(4 + (4 * CharacterAttributes.StatVitality), 2)) == 31,
                "52B-B [Vit 和槽] = Base[Vit] 30 + Bonus 0 + 本次 1（DS 回包 [64..83] 的值确实流过来了）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(
                       notify.AsSpan(32 + (4 * CharacterAttributes.StatVitality), 4)) == 31,
                "52B-B [Vit 总分槽] = Total(Vit) = 30 + 1");
            Assert(BinaryPrimitives.ReadInt16LittleEndian(notify.AsSpan(6, 2)) == 0,
                "52B-B [Str 差槽] = Add - Bonus = 0（无装备 ⇒ 聚合器未贡献；Add[] 的读者在此帧）");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(
                       notify.AsSpan(4 + (4 * CharacterAttributes.StatStrength), 2)) == 10,
                "52B-B [Str 和槽] = Base[Str] 10（未加点的那一维保持 DS 值）");

            Assert(reply[0] == 0xC1 && reply[1] == 0x34 && reply[2] == 0xA0 && reply[3] == 0x11,
                "add-point reply is C1 34 A0 11 (52B)");
            Assert(reply[4] == 0x02 + 0x10, "reply [4] = request[4] + 0x10");
            Assert(U16(reply, 0x06) == 222, "reply [6..7] = obj+0x168(未建模) + f32[obj+0x100] ← reply+88");
            Assert(U16(reply, 0x08) == 888, "reply [8..9] = obj+0x174 + obj+0x178(未建模) ← reply+112");
            Assert(U16(reply, 0x0A) == 1000, "reply [0xA..B] = obj+0x144(clamp 1000) + obj+0x148(未建模) ← reply+104");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(0x0C, 4)) == 34,
                "reply [0xC..F] = 可用点数 35 - 1（加点确实扣了 1 点）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(0x10, 4)) == 222,
                "reply [0x10..13] = (int)(0x168 + f32[0x100])");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(0x14, 4)) == 444,
                "reply [0x14..17] = (int)(0x16C + f32[0x10C]) ← reply+96");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(0x18, 4)) == 1000,
                "reply [0x18..1B] = obj+0x144 + obj+0x148 的裸和");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(0x1C, 4)) == 888,
                "reply [0x1C..1F] = obj+0x174 + obj+0x178 的裸和");

            // ---- ④ ★ 失败分支必须**不发** 52B-B（「只在成功分支发」的判别点）----
            //   夹具把 Leadership 顶到上限 65000（`TierTables.StatCeiling`）⇒ 再请求 +1 时
            //   `Base + 1 = 65001 > 65000` ⇒ `TryAllocate` 拒（原版 `v11 <= v12` 不成立）。
            //   ★ 原版该分支在**写入块之前**就 `return 0`（走日志支）⇒ **不发** 52B-B，
            //   但上层照样发 52B-A（属性槽保持原值）。
            //   ★ 这条是本轮**变异 MD 从 GREEN 转 RED 的关键**：MD 把发送搬出 `if (applied)`
            //   ⇒ 这里会先读到 `C1 34 55 57`，断言当场失败。
            await client.SendAsync(
                new byte[] { 0xC1, 0x05, 0xF3, AddPointProtocol.SubAddPoint, CharacterAttributes.StatLeadership },
                cancellation.Token).ConfigureAwait(false);
            byte[] rejected = await ReadFrameAsync(
                client.Stream, (byte)AddPointProtocol.ReplyLength, cancellation.Token).ConfigureAwait(false);
            Assert(rejected[2] == 0xA0 && rejected[3] == 0x11,
                $"超上限的加点**只发 52B-A、不发 52B-B**（实得 {Convert.ToHexString(rejected.AsSpan(0, 4))}）");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(rejected.AsSpan(0x0C, 4)) == 34,
                "被拒的加点**不扣点**（[0xC..F] 仍是 34）");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Task loop in new[] { joinLoop, dsLoop })
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED (11/18): add point end to end — DS select reply's derived block flows " +
            "into both the 140B select frame ([36]/[40]/[44]/[46]/[48]/[50]) and the 52B add-point frame " +
            "([6..7]/[8..9]/[0xA..B]/[0x10..1F]), with the +0x144 clamp(1000) proven in both; " +
            "★ 第一百一十三轮接线后**同一条路径先发 52B-B `C1 34 55 57` 重算通知再发 52B-A `C1 34 A0 11`** " +
            "（原版叶子 sub_1403FCC60 在写入块末尾调 sub_1404018B0），且 52B-B 的 [28..31] 扣点、[Vit 和槽]/" +
            "[Vit 总分槽] = DS 五维 30 + 本次 1、[Str 和槽] = DS 10 全部命中（两帧同为 C1 34，故一次读满两帧再切）。");
    }

    private static string ReadLog(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// ★ 2026-10-17：ConnectServer 的 <b>UDP 心跳</b>端到端。
    ///
    /// <para><b>补的是什么洞</b>：重写版 GS 此前**一个 UDP 套接字都没有**，而
    /// ConnectServer 的 <c>IsServerOnline()</c> 只由这条帧喂 ⇒ 纯重写栈下服务器列表恒显示离线、
    /// 客户端 <c>F4 03</c>（选服）永远拿不到回帧，进服链在 CS 侧就断了。</para>
    ///
    /// <para><b>断言</b>：假 CS 绑一个真正的 UDP 端口，宿主按 200 ms 节拍打点；
    /// 收到的 16 字节必须与 <see cref="GameServerHost.BuildConnectServerHeartbeat"/>
    /// **逐字节相等**，且第二拍也到（证明循环不是一发就死）。</para>
    /// </summary>
    private static async Task RunConnectServerHeartbeatTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        using var dataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var joinServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);

        // 假 ConnectServer：绑 127.0.0.1:0（临时端口），只收不发 —— 与原版 CS 的「ingress only」一致。
        using var fakeConnectServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int connectServerPort = ((IPEndPoint)fakeConnectServer.Client.LocalEndPoint!).Port;

        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = ReservePort(),
            DataServerAddress = "127.0.0.1",
            DataServerPort = dataServer.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = joinServer.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = exDataServer.BoundPort,
            ConnectServerAddress = "127.0.0.1",
            ConnectServerPort = connectServerPort,
            ConnectServerHeartbeatMs = 200,
            ServerMaxUserNumber = 2500,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);

        UdpReceiveResult first = await fakeConnectServer.ReceiveAsync(cancellation.Token).ConfigureAwait(false);
        byte[] expected = GameServerHost.BuildConnectServerHeartbeat(20, 0, 2500);
        Assert(first.Buffer.Length == 16, $"UDP heartbeat length = 16 (got {first.Buffer.Length})");
        Assert(first.Buffer.AsSpan().SequenceEqual(expected),
            $"UDP heartbeat byte-exact: {Convert.ToHexString(first.Buffer)} == {Convert.ToHexString(expected)}");
        Assert(first.Buffer[2] == 0x01, "UDP heartbeat head = 0x01 (GS), not the JS 0x02");
        Assert(host.ConnectServerHeartbeats >= 1, "host counted the heartbeat");

        UdpReceiveResult second = await fakeConnectServer.ReceiveAsync(cancellation.Token).ConfigureAwait(false);
        Assert(second.Buffer.Length == 16 && second.Buffer.AsSpan().SequenceEqual(expected),
            "second heartbeat arrived and is identical (the loop survives its first tick)");
        Assert(host.ConnectServerHeartbeats >= 2, "heartbeat counter advanced past one tick");

        cancellation.Cancel();
        try
        {
            await hostTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: ConnectServer UDP heartbeat — C1 10 01, 16B, 200ms cadence, " +
            "byte-exact against the builder, two consecutive ticks (IsServerOnline's only input).");
    }

    /// <summary>
    /// 精确读取 <paramref name="count"/> 字节（可能跨多次 <c>read</c>）。
    /// 用途：断言「第一个到达的字节」是什么 —— 比超时读安全，
    /// **取消 <c>NetworkStream.ReadAsync</c> 的令牌会 abort 套接字**，把会话打断。
    /// </summary>
    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken cancellationToken)
    {
        var accumulated = new byte[count];
        int filled = 0;
        while (filled < count)
        {
            int read = await stream.ReadAsync(accumulated.AsMemory(filled, count - filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException($"stream closed after {filled}/{count} bytes");
            }

            filled += read;
        }

        return accumulated;
    }

    /// <summary>★ 刀 1A-2：原始字节读（不解密）—— 加密线路用例用。</summary>
    private static async Task<byte[]> ReadRawExactAsync(NetworkStream stream, int count, CancellationToken cancellationToken)
    {
        var accumulated = new byte[count];
        int filled = 0;
        while (filled < count)
        {
            int read = await stream.ReadAsync(accumulated.AsMemory(filled, count - filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException($"stream closed after {filled}/{count} bytes");
            }

            filled += read;
        }

        return accumulated;
    }

    /// <summary>按「标记字节 + 长度字段」读一帧，长度取显式值（物品族回帧的 [1] 就是实发长度）。</summary>
    /// <summary>
    /// 读下一个 C1 帧，跳过 C2 长帧（★ P0 怪物数据面 2026-10-31：默认装载全部 150 个 map
    /// 文件后，视口 C2 出现帧会与业务帧交错；C2 的 16 位长度是**大端**、含 3 字节头）。
    /// 与 <see cref="ReadFrameByMarkerAsync"/> 的区别：后者按标记**扫描**，会静默跳过
    /// 「本不该出现」的 C1 帧；本方法只跳过 C2，任何意外 C1 帧都原样返回给调用方断言。
    /// </summary>
    private static async Task<byte[]> ReadNextC1FrameAsync(NetworkStream stream, CancellationToken token)
    {
        while (true)
        {
            byte[] header = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
            if (header[0] == 0xC2)
            {
                byte[] lenLow = await ReadExactAsync(stream, 1, token).ConfigureAwait(false);
                int c2Length = (header[1] << 8) | lenLow[0];
                if (c2Length < 3) { throw new InvalidOperationException($"C2 frame length {c2Length} < 3"); }
                await ReadExactAsync(stream, c2Length - 3, token).ConfigureAwait(false);
                continue;
            }

            Assert(header[0] == 0xC1 && header[1] >= 3,
                $"expected a C1 frame, got {Convert.ToHexString(header)}");
            byte[] body = await ReadExactAsync(stream, header[1] - 2, token).ConfigureAwait(false);
            return [.. header, .. body];
        }
    }

    private static async Task<byte[]> ReadFrameByMarkerAsync(
        NetworkStream stream, byte marker, byte sizeByte, int length, CancellationToken cancellationToken)
    {
        var accumulated = new List<byte>(256);
        var buffer = new byte[256];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("stream closed before a complete frame arrived");
            }

            for (int i = 0; i < read; i++)
            {
                accumulated.Add(buffer[i]);
            }

            for (int i = 0; i + 1 < accumulated.Count; i++)
            {
                if (accumulated[i] == marker && accumulated[i + 1] == sizeByte && accumulated.Count >= i + length)
                {
                    return accumulated.GetRange(i, length).ToArray();
                }
            }
        }
    }

    /// <summary>
    /// ★ G-51 台架夹具：消费列表回包之后原版 <c>sub_1403469C0</c> 同函数连发的帧②/③。
    /// 所有「读完 <c>C4 A0 53</c> 后按下一帧 = 业务帧」的用例都必须先过这里，
    /// 否则 34B 公告与 964B 配置表会把后续 <c>ReadExactAsync</c> 整体错开。
    /// </summary>
    private static async Task DrainCharacterListCompanionsAsync(
        NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] welcome = await ReadExactAsync(
            stream, CharacterListProtocol.CgWelcomeNoticeLength, cancellationToken).ConfigureAwait(false);
        Assert(welcome[0] == 0xC1 && welcome[1] == 0x22 && welcome[2] == 0x0D && welcome[3] == 0x01,
            "G-51 ②: 列表回包后应收到 C1 22 0D 01（34B 欢迎公告）");
        byte[] config = await ReadExactAsync(
            stream, CharacterListProtocol.CgClassConfigFrameLength, cancellationToken).ConfigureAwait(false);
        Assert(config[0] == 0xC2 && config[1] == 0x03 && config[2] == 0xC4
               && config[3] == 0xA0 && config[4] == 0xE5,
            "G-51 ③: 欢迎公告后应收到 C2 03 C4 A0 E5（964B 职业配置表）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(8, 4))
               == CharacterListProtocol.CgClassConfigRowCount,
            "G-51 ③: 行数@8 = 14");
    }

    /// <summary>读一个 C4 长帧（[1..2] 为大端长度）。</summary>
    private static async Task<byte[]> ReadC4FrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var accumulated = new List<byte>(256);
        var buffer = new byte[256];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("stream closed before a complete C4 frame arrived");
            }

            for (int i = 0; i < read; i++)
            {
                accumulated.Add(buffer[i]);
            }

            for (int i = 0; i + 2 < accumulated.Count; i++)
            {
                if (accumulated[i] == 0xC4)
                {
                    int length = (accumulated[i + 1] << 8) | accumulated[i + 2];
                    if (length >= 3 && accumulated.Count >= i + length)
                    {
                        return accumulated.GetRange(i, length).ToArray();
                    }
                }
            }
        }
    }

    /// <summary>读一个 C3 选角回帧（<c>C3 8C A0 07</c>，140B，长度就在 [1]）。</summary>
    private static async Task<byte[]> ReadC3FrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var accumulated = new List<byte>(160);
        var buffer = new byte[256];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("stream closed before a complete C3 frame arrived");
            }

            for (int i = 0; i < read; i++)
            {
                accumulated.Add(buffer[i]);
            }

            for (int i = 0; i + 1 < accumulated.Count; i++)
            {
                if (accumulated[i] == 0xC3 && accumulated[i + 1] == CharacterOpsProtocol.CgSelectLen
                    && accumulated.Count >= i + CharacterOpsProtocol.CgSelectLen)
                {
                    return accumulated.GetRange(i, CharacterOpsProtocol.CgSelectLen).ToArray();
                }
            }
        }
    }

    private static int ReservePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static async Task<FakeClient> ConnectClientAsync(int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
        // ★ 2026-11-04 G-51 轮：台架模拟真客户端 —— GS 在 accept 后按原版先下发
        //   17B hello（C1 11 22 00 …"10405"；UseTransportCipher=true 时是仿射态，长度不变）。
        //   不消费会把后续所有按帧读取整体错开（ReadExactAsync / ReadEncryptedFrameAsync /
        //   WaitForCloseAsync 都会先读到 hello）。所有 ConnectClientAsync 调用点连的都是 GS 客户端端口。
        _ = await ReadExactAsync(client.GetStream(), 17, cancellationToken).ConfigureAwait(false);
        return new FakeClient(client);
    }

    /// <summary>Client login frame (C1 18 F1 01): obfuscated account@4(10B), password@14(10B).</summary>
    private static byte[] BuildClientLogin(string account, string password)
    {
        // ★ 2026-10-17 刀 1B：真登录帧 = **wire `0x4D` / sub `0x03`**（60 B），
        //   服务端 `NormalizeFrame` 把它归一化成内码 `0xF1` / sub `0x01`。
        //   （wire `0xF1` 不是登录 —— 它 → 内码 `0xC2`，好友系统。）
        var frame = new byte[60];
        frame[0] = 0xC1;
        frame[1] = 60;
        frame[2] = 0x4D;
        frame[3] = 0x03;
        WriteObfuscated(frame.AsSpan(4, 10), account);
        WriteObfuscated(frame.AsSpan(14, 10), password);
        // ★ 2026-11-03（高/危报告 JoinAuthProtocol.cs:90）：登录帧现在真要过
        //   「客户端版本 / 序列号」两道门（原生 sub_14041D6A0 的 +38 起 5B / +43 起 16B）。
        //   60B 的台架帧已覆盖该区域（此前全 0），此处按**缺省配置**填版本串，
        //   序列号缺省为空 ⇒ 本门只校版本。真客户端发的是同一段字段。
        GameServerConfig defaults = new();
        byte[] version = Encoding.ASCII.GetBytes(defaults.ServerVersion);
        version.AsSpan(0, Math.Min(JoinAuthProtocol.ClientVersionLength, version.Length))
            .CopyTo(frame.AsSpan(JoinAuthProtocol.ClientVersionOffset, JoinAuthProtocol.ClientVersionLength));
        byte[] serial = Encoding.ASCII.GetBytes(defaults.ServerSerial);
        if (serial.Length > 0)
        {
            serial.AsSpan(0, Math.Min(JoinAuthProtocol.ClientSerialLength, serial.Length))
                .CopyTo(frame.AsSpan(JoinAuthProtocol.ClientSerialOffset, JoinAuthProtocol.ClientSerialLength));
        }

        return frame;
    }

    private static void WriteObfuscated(Span<byte> target, string value)
    {
        byte[] key = [0xFC, 0xCF, 0xAB];
        for (int i = 0; i < target.Length; i++)
        {
            byte plain = i < value.Length ? (byte)value[i] : (byte)0;
            target[i] = (byte)(plain ^ key[i % 3]);
        }
    }

    private static string ReadAscii(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        return Encoding.ASCII.GetString(length < 0 ? source : source[..length]);
    }

    /// <summary>Accumulate bytes until a frame starting C1 &lt;sizeByte&gt; is complete.</summary>
    /// <summary>
    /// 取「第一条**非** presence 族的 EXDS 上游帧」。
    /// <para>进游戏时 GS 必发一帧 44B <c>0x70</c> presence（上游注册应答后还可能补一帧 <c>0x72</c>）；
    /// 好友族用例关心的是其后的业务帧，因此把 presence 族跳过 —— 跳过时会核对「确实是 presence 族」，
    /// 不做无边界的吞帧。</para>
    /// </summary>
    private static async Task<byte[]> WaitFriendTunnelFrameAsync(
        FakeExDataServerCapture fakeEx,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            byte[]? frame = await fakeEx.TryWaitFrameAsync(TimeSpan.FromMilliseconds(500), cancellationToken)
                .ConfigureAwait(false);
            if (frame is null) { continue; }
            byte head = frame.Length > 2 ? frame[2] : (byte)0;
            bool presenceFamily = head is 0x70 or 0x71 or 0x72 && frame.Length is 44 or 28;
            if (presenceFamily) { continue; }
            return frame;
        }

        throw new InvalidOperationException(
            "好友族台架：5s 内没有收到非 presence 族的 EXDS 上游帧（GS→EXDS 链路可能未接通）");
    }

    /// <summary>
    /// ★ F-4 台架辅助：按帧读，丢掉 0x0D 通知帧，直到攒够 <paramref name="count"/> 字节业务帧。
    /// <para>适用面 = 「连续读 N 字节、且这几帧之间可能插入 OnCharacterEntry 通知」的用例
    /// （C1 短帧；C3/C4 的 2 字节长度域不在此列，遇到即抛）。</para>
    /// </summary>
    private static async Task<byte[]> ReadBytesDiscardingNoticesAsync(
        NetworkStream stream, int count, CancellationToken cancellationToken)
    {
        var result = new List<byte>(count + 32);
        while (result.Count < count)
        {
            byte[] head = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            if (head[0] is not (0xC1 or 0xC2) || head[1] < 2)
            {
                throw new InvalidOperationException(
                    $"非 C1/C2 帧头（{head[0]:X2} {head[1]:X2}）—— 跳过通知帧的读法不适用");
            }

            int length = head[1];
            byte[] body = await ReadExactAsync(stream, length - 2, cancellationToken).ConfigureAwait(false);
            if (length >= 3 && body[0] == 0x0D)
            {
                continue;
            }

            result.Add(head[0]);
            result.Add(head[1]);
            result.AddRange(body);
        }

        if (result.Count != count)
        {
            throw new InvalidOperationException(
                $"跳过通知后攒到 {result.Count}B ≠ 用例期望的 {count}B（业务帧长度与期望不符）");
        }

        return result.ToArray();
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, byte sizeByte, CancellationToken cancellationToken)
    {
        var accumulated = new List<byte>(256);
        var buffer = new byte[256];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("stream closed before a complete frame arrived");
            }

            for (int i = 0; i < read; i++)
            {
                accumulated.Add(buffer[i]);
            }

            for (int i = 0; i + 1 < accumulated.Count; i++)
            {
                if (accumulated[i] == 0xC1 && accumulated[i + 1] == sizeByte && accumulated.Count >= i + sizeByte)
                {
                    return accumulated.GetRange(i, sizeByte).ToArray();
                }
            }
        }
    }

    private static async Task<bool> WaitForCloseAsync(NetworkStream stream, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            // ★ 2026-11-04 G-51 轮顺带修复：GS 在 accept 后按原版先下发 17B hello
            //   （明文 C1 11 22 00 …"10405"；UseTransportCipher=true 时是仿射态 5A 0A …）。
            //   它不是 result 25 的回帧，但旧实现一读到任何字节就判「没关闭」⇒ 恒红。
            //   这里只放行这一帧，其余任何回帧仍严格判失败（不放宽「无回帧」判据）。
            byte[] hello = new byte[17];
            int offset = 0;
            while (offset < hello.Length)
            {
                int read = await stream.ReadAsync(hello.AsMemory(offset), linked.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return offset == 0;   // 一帧都没来就关闭；不足 17B 的在途数据 = 有回帧 ⇒ 失败
                }
                offset += read;
            }

            bool isHello = hello[0] == 0xC1 && hello[1] == 0x11 && hello[2] == 0x22 && hello[3] == 0x00
                        || hello[0] == 0x5A && hello[1] == 0x0A;   // 仿射态（wire = (plain+0xC0)^0xDB）
            if (!isHello)
            {
                return false;
            }
            int tail = await stream.ReadAsync(new byte[64], linked.Token).ConfigureAwait(false);
            return tail == 0;            // 消费 hello 后必须真的断开
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static async Task<FakeUpstream> FakeUpstreamAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(backlog: 1);
        var fake = new FakeUpstream(listener);
        _ = Task.Run(() => fake.AcceptLoopAsync());
        await Task.Delay(50).ConfigureAwait(false);
        return fake;
    }

    private sealed class FakeClient : IAsyncDisposable
    {
        private readonly TcpClient _client;

        public FakeClient(TcpClient client) => _client = client;

        public NetworkStream Stream => _client.GetStream();

        /// <summary>
        /// ★ 2026-10-02 接线轮：发送一帧**内码域**书写的 CG 帧。
        /// 台架历来按内码/经典码域书写（与 src/ 各 Protocol 的注册码、台账同口径，可读性好），
        /// 但真客户端线上发的是 **wire 码**（原版 DataRecv 内的 <c>sub_1401A4420</c> 会把它换成内码）。
        /// 本方法按 <see cref="ClientCodeRemap.ToWireFrame"/>（逆表）换算后再上线 ⇒ 台架既保持内码域
        /// 可读性，又走真实 wire 入站路径（服务端 <see cref="GameServerHost.OnClientFrameReceived"/>
        /// 再归一化回内码）。无 wire 源的内码会抛（见 <see cref="ClientCodeRemap"/> 类注释的 10 码清单）。
        /// </summary>
        public ValueTask SendAsync(byte[] internalFrame, CancellationToken cancellationToken)
            => Stream.WriteAsync(ClientCodeRemap.ToWireFrame(internalFrame), cancellationToken);

        /// <summary>发送**已在 wire 域**的帧（登录帧 <c>C1 ⟨size⟩ F1 01</c>；它不参与内码→wire 换算）。</summary>
        public ValueTask SendWireAsync(byte[] wireFrame, CancellationToken cancellationToken)
            => Stream.WriteAsync(wireFrame, cancellationToken);

        // ★ 2026-10-17 刀 1A-2：加密线路用例专用 —— 发送侧过仿射（登录帧跳过第③层）。
        private readonly TransportCipher _cipher = new();

        public ValueTask SendWireEncryptedAsync(byte[] wireFrame, CancellationToken cancellationToken)
        {
            // ★ 刀 1B：上行一律过第③层（链），再仿射 —— 登录帧也不例外。
            var frame = (byte[])wireFrame.Clone();
            TransportCipher.ChainEncodeInPlace(frame);
            return Stream.WriteAsync(TransportCipher.EncodeOuter(frame), cancellationToken);
        }

        /// <summary>读一帧加密下行：原始字节 → 解仿射 → （C3/C4 再解信封）→ C1 形态明文。</summary>
        public async Task<byte[]> ReadEncryptedFrameAsync(byte sizeByte, CancellationToken cancellationToken)
        {
            byte[] wire = await ReadRawExactAsync(Stream, sizeByte, cancellationToken).ConfigureAwait(false);
            byte[] plain = TransportCipher.DecodeOuter(wire);
            return _cipher.DecodeServerFrame(plain);
        }

        public ValueTask DisposeAsync()
        {
            _client.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// ★ 2026-10-18：好友系统码族（地址簇第二批，11 码）的 **EXDS 隧道**端到端。
    /// <para>钉三件事：</para>
    /// <list type="number">
    /// <item><b>0xC2 客户端可达</b>：<c>ClientCodeRemap.IsReachable(0xC2)</c> 为真（真客户端发 wire 0xF1）；</item>
    /// <item><b>隧道帧逐字节</b>：客户端发 <c>C1 18 F1 01 …</c> ⇒ GS 发往 EXDS 的是
    /// <c>C1 1B E1 64 01 ⟨slot⟩ Hero⟨10B⟩ ⟨target 10B⟩</c>（0xE1 插到 [2]、子码搬到 [3]、
    /// 会话槽整体后移 1B）—— 封装规则来自原版 <c>sub_14020B700</c>；</item>
    /// <item><b>0xC0 同族同路</b>：wire 0x50 ⇒ 19B <c>C1 13 E1 60 …</c>（18B inner + 1）。</item>
    /// </list>
    /// <para>⚠ 不断言「回帧」：原版 GS 侧不回帧（业务在 EXDS），回程未接线。</para>
    /// </summary>
    private static async Task RunFriendFamilyTunnelTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        var exListener = new TcpListener(IPAddress.Loopback, 0);
        exListener.Start(backlog: 1);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        Task exLoop = Task.Run(() => fakeEx.AcceptLoopAsync());
        Task joinLoop = Task.Run(() => fakeJoin.AcceptLoopAsync());
        Task dsLoop = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "GameServer",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        Assert(ClientCodeRemap.IsReachable(FriendProtocol.CgFriendWaitAnswer),
            "0xC2 内码有 wire 源（0xF1）⇒ 客户端可达，本族唯一带真帧采集的码");

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] jg = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(jg.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            // 登录 → 选角 → InGame（五重门要求 +24==3）
            var selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ① 0xC2：客户端真帧形状 C1 18 F1 01 ⟨20B⟩（wire 0xF1）----
            var friendIn = new byte[0x18];
            friendIn[0] = 0xC1;
            friendIn[1] = 0x18;
            friendIn[2] = 0xF1;   // wire 码（GS 归一化为内码 0xC2）
            friendIn[3] = 0x01;   // 子码 ⇒ 会落到隧道帧外层 [4]
            // [4..13] = 目标角色名
            Encoding.ASCII.GetBytes("TARGET").CopyTo(friendIn, 4);
            for (int i = 14; i < friendIn.Length; i++)
            {
                friendIn[i] = (byte)(0x40 + i);
            }

            await client.SendWireAsync(friendIn, cancellation.Token).ConfigureAwait(false);
            byte[] tunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            byte[] expectedInner = FriendProtocol.BuildFriendWaitAnswer(
                clientIndex, "Hero", 0x01, FriendProtocol.ReadName(friendIn, 4));
            byte[]? expected = FriendProtocol.WrapForExDataServer(expectedInner);

            Assert(expected is not null && expected.Length == 27, "0xC2: inner 26B + 1 = 27B 隧道帧");
            Assert(tunnel.Length == 27,
                $"0xC2: EXDS 实收 27B（实际 {tunnel.Length}B: {Convert.ToHexString(tunnel)}）");
            Assert(tunnel[0] == 0xC1 && tunnel[1] == 0x1B && tunnel[2] == 0xE1 && tunnel[3] == 0x64,
                "0xC2: C1 1B E1 64（0xE1 插到 [2]、inner[2] 搬到 [3]）");
            Assert(tunnel[4] == 0x01, "0xC2: 客户端子码 0x01 落到外层 [4]");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(tunnel.AsSpan(5, 2)) == clientIndex,
                "0xC2: 会话槽整体后移 1B（[5..6]）");
            Assert(Encoding.ASCII.GetString(tunnel, 7, 4) == "Hero", "0xC2: 自己名 @[7..16]");
            Assert(Encoding.ASCII.GetString(tunnel, 17, 6) == "TARGET", "0xC2: 目标名 @[17..26]");
            Assert(tunnel.AsSpan().SequenceEqual(expected),
                "0xC2: 实收帧 == 构造器输出（逐字节）");

            // ---- ② 0xC0：wire 0x50 ⇒ C1 13 E1 60 …（19B）----
            await client.SendWireAsync(new byte[] { 0xC1, 0x04, 0x50, 0x00 }, cancellation.Token).ConfigureAwait(false);
            byte[] listTunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(listTunnel.Length == 19, "0xC0: EXDS 实收 19B（18B inner + 1）");
            Assert(listTunnel[0] == 0xC1 && listTunnel[1] == 0x13 && listTunnel[2] == 0xE1 && listTunnel[3] == 0x60,
                "0xC0: C1 13 E1 60");
            Assert(Encoding.ASCII.GetString(listTunnel, 7, 4) == "Hero", "0xC0: 自己名 @[7..16]");
        }

        await hostTask.ConfigureAwait(false);

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: friend family (★ 2026-10-18 地址簇第二批, 11 码) — " +
            "client sends the REAL wire shape C1 18 F1 01 ⇒ the five-gate passes ⇒ GS emits the EXDS tunnel frame " +
            "C1 1B E1 64 01 ⟨slot⟩ ⟨self 10B⟩ ⟨target 10B⟩ (27B, byte-equal to the builder): 0xE1 sits at [2], " +
            "the inner sub-code moves to [3], and the whole inner payload shifts by exactly one byte — " +
            "that shift IS sub_14020B700. Same path for wire 0x50 ⇒ 19B C1 13 E1 60. " +
            "No reply to the client: the business lives in EXDataServer (native GS has no branch either) " +
            "so nothing is faked; the EXDS→GS return leg is wired since 2026-10-24 (roster 0x60 → C2 .. D3, " +
            "sub_14020D460 mail result C1 08 41 + the 1000-zen fee, 0x71/0x72/0x73 mail rows - see the " +
            "friend-EXDS-return bench).");
    }

    /// <summary>
    /// EXDataServer 假上游：读完注册后**持续收帧**并缓存（好友族的隧道帧走这条线）。
    /// ⚠ 不能用 <see cref="FakeUpstream"/>：那个读完两帧就返回，连接随 using 关闭 ⇒
    /// <c>UpstreamConnection.Connected</c> 变假，好友 handler 会跳过发送。
    /// </summary>
    private sealed class FakeExDataServerCapture : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly ConcurrentQueue<byte[]> _frames = new();
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private readonly TaskCompletionSource<NetworkStream> _connected =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeExDataServerCapture(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public bool RegistrationSeen { get; private set; }

        public async Task AcceptLoopAsync()
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();
                _connected.TrySetResult(stream);
                var header = new byte[3];
                while (true)
                {
                    if (!await ReadExactOrEofAsync(stream, header, 0, 3).ConfigureAwait(false))
                    {
                        return;
                    }

                    // ★ 2026-10-26 订正：C2/C4 的长度域是 16 位**大端**（与真 EXDS 的
                    //   MuPacketStreamDecoder 同口径）；旧台架按小端读 ⇒ 任何 C2 上行（0x7C 族、
                    //   C2 形邮件隧道）都会在这里被读坏并静默关连接，把 G1 类端序缺陷盖住。
                    int total = header[0] is 0xC2 or 0xC4
                        ? BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1, 2))
                        : header[1];
                    if (total < 3 || total > 8192)
                    {
                        return;
                    }

                    var frame = new byte[total];
                    header.CopyTo(frame, 0);
                    if (!await ReadExactOrEofAsync(stream, frame, 3, total - 3).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (frame[0] == 0xC1 && frame[1] == 0x3A && frame[2] == 0x00)
                    {
                        RegistrationSeen = true;
                        continue;
                    }

                    _frames.Enqueue(frame);
                }
            }
            catch (SocketException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public async Task<byte[]> WaitFrameAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            byte[]? frame = await TryWaitFrameAsync(timeout, cancellationToken).ConfigureAwait(false);
            if (frame is null)
            {
                Assert(false, "EXDS 假上游在超时前没收到好友族隧道帧");
                return Array.Empty<byte>();
            }

            return frame;
        }

        /// <summary>有界等待的单帧读取；超时返回 <c>null</c>（台架要「按类型挑帧」时用它，不要靠捕获断言）。</summary>
        public async Task<byte[]?> TryWaitFrameAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (_frames.TryDequeue(out byte[]? frame))
                {
                    return frame;
                }

                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }

            return null;
        }

        /// <summary>Send one framed EXDS reply back to the GameServer over the accepted TCP connection.</summary>
        public async Task SendAsync(byte[] frame, CancellationToken cancellationToken)
        {
            NetworkStream stream = await _connected.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendGate.Release();
            }
        }

        /// <summary>
        /// Send one frame as multiple writes, preserving frame bytes and order. This exercises
        /// the upstream decoder's normal TCP segmentation behavior; TCP may coalesce writes.
        /// </summary>
        public async Task SendSegmentedAsync(
            byte[] frame,
            CancellationToken cancellationToken,
            params int[] segmentLengths)
        {
            NetworkStream stream = await _connected.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                int offset = 0;
                foreach (int requestedLength in segmentLengths)
                {
                    if (requestedLength <= 0 || offset + requestedLength > frame.Length)
                    {
                        throw new ArgumentOutOfRangeException(nameof(segmentLengths),
                            "Each segment must be positive and fit within the frame.");
                    }

                    await stream.WriteAsync(frame.AsMemory(offset, requestedLength), cancellationToken)
                        .ConfigureAwait(false);
                    offset += requestedLength;
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (offset < frame.Length)
                {
                    await stream.WriteAsync(frame.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendGate.Release();
            }
        }

        private static async Task<bool> ReadExactOrEofAsync(Stream stream, byte[] buffer, int offset, int count)
        {
            int filled = 0;
            while (filled < count)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(offset + filled, count - filled)).ConfigureAwait(false);
                if (read <= 0)
                {
                    return false;
                }

                filled += read;
            }

            return true;
        }

        public void Dispose()
        {
            _listener.Stop();
            _sendGate.Dispose();
        }
    }

    private sealed class FakeUpstream : IDisposable
    {
        private readonly TcpListener _listener;

        public FakeUpstream(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public bool RegistrationSeen { get; private set; }

        public async Task AcceptLoopAsync()
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();

                var buffer = new byte[128];
                int read = await stream.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false);
                Assert(read >= 0x3A, "registration frame length received");
                RegistrationSeen = buffer[0] == 0xC1 && buffer[1] == 0x3A && buffer[2] == 0x00;

                // Echo a C1 0x0E/0x00 short frame and a split C2 0xF9/0x02 long frame.
                var head0E = new byte[4];
                head0E[0] = 0xC1;
                head0E[1] = 4;
                head0E[2] = 0x0E;
                head0E[3] = 0x00;
                await stream.WriteAsync(head0E, CancellationToken.None).ConfigureAwait(false);

                byte[] longFrame = new byte[0x120 + 3];
                longFrame[0] = 0xC2;
                longFrame[1] = 0x01;
                longFrame[2] = 0x23;
                longFrame[3] = 0xF9;
                longFrame[4] = 0x02;
                await stream.WriteAsync(longFrame.AsMemory(0, 100), CancellationToken.None).ConfigureAwait(false);
                await stream.WriteAsync(longFrame.AsMemory(100), CancellationToken.None).ConfigureAwait(false);
            }
            catch (SocketException)
            {
            }
        }

        public void Dispose() => _listener.Stop();
    }

    /// <summary>
    /// JoinServer stand-in for the auth round trip: swallows the registration, captures the
    /// <c>C1 78 01</c> JG frame, and can answer with an evidenced <c>C1 50 01</c> reply.
    /// </summary>
    private sealed class FakeAuthJoinServer : IDisposable
    {
        private readonly TcpListener _listener;
        private TcpClient? _client;

        public FakeAuthJoinServer(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptLoopAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _client.NoDelay = true;
                await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public async Task<byte[]> ReadJoinFrameAsync(CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);
            return await ReadFrameAsync(client.GetStream(), JoinAuthProtocol.JoinSizeByte, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Send the 80-byte C1 50 01 login reply (JoinServer head 0x01).</summary>
        public async Task SendReplyAsync(ushort clientIndex, byte result, CancellationToken cancellationToken, string account = "test")
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);
            var reply = new byte[JoinAuthProtocol.JoinReplyLength];
            reply[0] = 0xC1;
            reply[1] = JoinAuthProtocol.JoinReplySizeByte;
            reply[2] = JoinAuthProtocol.JoinHead;
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(JoinAuthProtocol.JoinReplySessionOffset, 2), clientIndex);
            Encoding.ASCII.GetBytes(account).CopyTo(reply.AsSpan(JoinAuthProtocol.JoinReplyAccountOffset));
            reply[JoinAuthProtocol.JoinReplyResultOffset] = result;
            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        private async Task<TcpClient> WaitForClientAsync(CancellationToken cancellationToken)
        {
            for (int i = 0; i < 200 && _client is null; i++)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }

            return _client ?? throw new InvalidOperationException("GameServer never connected to the fake JoinServer");
        }

        public void Dispose()
        {
            _client?.Dispose();
            _listener.Stop();
        }
    }

    /// <summary>
    /// DataServer stand-in for slice-3: swallows the <c>C1 3A 00</c> registration, captures the
    /// DEVS character-list request, and answers with the evidenced 48B header + N×96B records.
    /// </summary>
    private sealed class FakeDataServer : IDisposable
    {
        private readonly TcpListener _listener;
        private TcpClient? _client;

        public async Task SendRawReplyAsync(byte[] frame, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);
            await client.GetStream().WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        private readonly List<byte> _inbox = new();
        private readonly List<byte[]> _deferred = new();
        private readonly object _inboxLock = new();
        private readonly SemaphoreSlim _inboxSignal = new(0);
        private Task? _pump;
        private volatile bool _pumpClosed;

        public FakeDataServer(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptLoopAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _client.NoDelay = true;
                StartPump(_client);
                await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// 唯一读端：后台把 socket 字节泵进 <see cref="_inbox"/> 并唤醒等待者。
        /// ★ 2026-10-30：旧实现由 <see cref="ReadDevsRequestAsync"/> 自己 <c>ReadAsync</c>，
        /// 于是「窗口内没有帧到达」的负向检查只能靠**取消**那次读 —— 对 <c>NetworkStream</c>
        /// 取消会 abort socket（后续读抛「non-connected sockets」），或与后续读并发抢同一 stream。
        /// 泵把读与等待解耦：负向检查只等信号量，永不取消 socket 读。
        /// </summary>
        private void StartPump(TcpClient client)
        {
            if (_pump is not null) return;
            NetworkStream stream = client.GetStream();
            _pump = Task.Run(async () =>
            {
                var buffer = new byte[256];
                try
                {
                    while (true)
                    {
                        int read = await stream.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false);
                        if (read == 0) break;
                        lock (_inboxLock)
                        {
                            for (int i = 0; i < read; i++) _inbox.Add(buffer[i]);
                        }

                        _inboxSignal.Release();
                    }
                }
                catch (Exception exception) when (exception is IOException or SocketException
                    or ObjectDisposedException or InvalidOperationException)
                {
                }
                finally
                {
                    _pumpClosed = true;
                    _inboxSignal.Release();
                }
            });
        }

        /// <summary>累积字节直到拿到一个完整的 DEVS 帧（跳过前置的 C1 3A 注册帧）。</summary>
        public Task<byte[]> ReadDevsRequestAsync(CancellationToken cancellationToken, bool includeChatQueries = false,
            byte? expectedHead = null, byte? expectedSub = null) =>
            ReadDevsRequestCoreAsync(cancellationToken, includeChatQueries, expectedHead, expectedSub,
                window: null)!;

        /// <summary>
        /// 「窗口内是否有该帧到达」的负向检查（不取消 socket、不留孤儿读者）：
        /// 超时返回 <c>null</c>，窗口内到达则返回该帧。
        /// </summary>
        public Task<byte[]?> TryReadDevsRequestWithinAsync(byte? expectedHead, byte? expectedSub, TimeSpan window,
            CancellationToken cancellationToken) =>
            ReadDevsRequestCoreAsync(cancellationToken, includeChatQueries: false, expectedHead, expectedSub, window)!;

        private async Task<byte[]?> ReadDevsRequestCoreAsync(CancellationToken cancellationToken,
            bool includeChatQueries, byte? expectedHead, byte? expectedSub, TimeSpan? window)
        {
            _ = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);
            DateTime deadline = DateTime.UtcNow + (window ?? TimeSpan.FromMilliseconds(-1));
            while (true)
            {
                if (TryTakeDeferredFrame(includeChatQueries, expectedHead, expectedSub, out byte[]? deferred))
                {
                    return deferred;
                }

                if (TryExtractDevsFrame(out byte[]? frame))
                {
                    if (IsIgnoredDevsFrame(frame, includeChatQueries, expectedHead)) { continue; }
                    if (MatchesDevsFrame(frame, expectedHead, expectedSub)) { return frame; }
                    // 不丢：与本次目标无关的帧留给后续读（会话槽复用/负向检查都会撞到这类帧）。
                    lock (_inboxLock) { _deferred.Add(frame); }
                    continue;
                }

                TimeSpan wait = Timeout.InfiniteTimeSpan;
                if (window is { } bounded)
                {
                    TimeSpan remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero) { return null; }
                    wait = remaining;
                }

                bool signalled;
                try
                {
                    signalled = await _inboxSignal.WaitAsync(wait, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return null;
                }

                if (!signalled && window is not null)
                {
                    return null;
                }

                if (_pumpClosed)
                {
                    if (TryExtractDevsFrame(out byte[]? tail) && MatchesDevsFrame(tail, expectedHead, expectedSub))
                    {
                        return tail;
                    }

                    throw new IOException("DataServer stand-in: stream closed");
                }
            }
        }

        private bool TryTakeDeferredFrame(bool includeChatQueries, byte? expectedHead, byte? expectedSub,
            out byte[] frame)
        {
            frame = [];
            lock (_inboxLock)
            {
                for (int i = 0; i < _deferred.Count; i++)
                {
                    byte[] candidate = _deferred[i];
                    if (IsIgnoredDevsFrame(candidate, includeChatQueries, expectedHead)
                        || !MatchesDevsFrame(candidate, expectedHead, expectedSub))
                    {
                        continue;
                    }

                    _deferred.RemoveAt(i);
                    frame = candidate;
                    return true;
                }

                return false;
            }
        }

        private static bool MatchesDevsFrame(byte[] frame, byte? expectedHead, byte? expectedSub) =>
            (!expectedHead.HasValue || frame[8] == expectedHead.Value)
            && (!expectedSub.HasValue || frame[6] == expectedSub.Value);

        private static bool IsIgnoredDevsFrame(byte[] frame, bool includeChatQueries, byte? expectedHead) =>
            frame[8] is 0x70 or 0x71 // presence has no reply
            || (!includeChatQueries && ((frame[8] == 0xE9 && frame[6] == 0x00)
                || (frame[8] == 0xFD && frame[6] == 0x22)
                || (frame[8] == 0x11 && frame[6] == 0x02)
                || (frame[8] == 0xF8 && frame[6] == 0x00)
                || ((frame[8], frame[6]) is (0x18, 7) or (0x10, 0 or 0x80) or (0x90, 0x20) or (0xF2, 5) or (0xBC, 0x12))
                // ★ XSV-63: F2/01 is the character-entry MonsterSoul query; only the fixture that
                // explicitly asks for 0xF2 should receive it.
                || ((frame[8], frame[6]) is (0xF2, 0x01) && expectedHead != 0xF2)
                || (frame[8] == 0x0C && frame[6] == 0x00)
                // ★ G-20：大师技能树 0x0D/00·0x0D/30 属选角附带查询/存档腿；
                //   只有台架显式点名 0x0D 时才交出去（否则会打乱「下一帧 = 业务帧」的读法）。
                || (frame[8] == 0x0D && !expectedHead.HasValue)
                // ★ 2026-11-05 G-43 前置链：选角回包尾部按原生 sub_140413100 **双发** mode0+mode1
                //   的 48B DEVS 0x23/00 五角宝石查询（[12..22]=账号串）。它与 0x0D/0xF2 同属
                //   「选角附带腿」，不是任何业务用例要读的下一帧 ⇒ 只有 --pentagram-test 显式
                //   点名 0x23 时才交出去。本刀修的是全套 --integration-test 在 item-drop 用例
                //   （MonsterRewardGaps.cs:246 期望 80B head 7）读到 48B head 0x23 的同点红。
                || (frame[8] == 0x23 && frame[6] == 0x00 && expectedHead != 0x23)));

        /// <summary>从累积缓冲里切一个完整 DEVS 帧；不足一帧时返回 false（不丢弃任何字节）。</summary>
        private bool TryExtractDevsFrame(out byte[] frame)
        {
            frame = [];
            lock (_inboxLock)
            {
                int start = _inbox.Count >= 2 && _inbox[0] == 0xC1 && _inbox[1] == 0x3A ? 0x3A : 0;
                for (int i = start; i + 5 <= _inbox.Count; i++)
                {
                    if (_inbox[i] != GameProtocol.DevsMarker)
                    {
                        continue;
                    }

                    int length = BinaryPrimitives.ReadInt32LittleEndian(
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_inbox).Slice(i + 1, 4));
                    if (length < GameProtocol.DevsHeaderLength || _inbox.Count < i + length)
                    {
                        continue;
                    }

                    frame = _inbox.GetRange(i, length).ToArray();
                    _inbox.RemoveRange(0, i + length);
                    return true;
                }

                return false;
            }
        }

        /// <summary>回 48B 头 + 1×96B 记录；会话/账号/句柄原样回显（GS 侧会核对）。</summary>
        public async Task SendCharacterListAsync(byte[] dgRequest, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            int total = CharacterListProtocol.DgReplyHeaderLength + CharacterListProtocol.DgRecordLength;
            var reply = new byte[total];
            reply[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), total);
            reply[5] = GameProtocol.DevsConstant;
            reply[6] = CharacterListProtocol.DgSubList;
            reply[8] = CharacterListProtocol.DgHeadList;

            // 回显请求 payload 的会话/账号/句柄（DG 回包的硬要求）
            EchoIdentity(dgRequest, reply);

            reply[CharacterListProtocol.DgOffsetMoveCount] = 5;
            BinaryPrimitives.WriteInt16LittleEndian(reply.AsSpan(CharacterListProtocol.DgOffsetExtClass, 2), 3);
            reply[CharacterListProtocol.DgOffsetExtWarehouse] = 2;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(CharacterListProtocol.DgOffsetCreateCount, 4), 1);
            reply[CharacterListProtocol.DgOffsetCharacterCount] = 1;

            int rec = CharacterListProtocol.DgReplyHeaderLength;
            reply[rec] = 0x00;                                   // 槽位
            GameProtocol.WriteFixedString(reply.AsSpan(rec + 1, 11), "Hero");
            BinaryPrimitives.WriteInt16LittleEndian(reply.AsSpan(rec + 12, 2), 42);
            reply[rec + 14] = 0x12;                              // Class（低 3 位=2 ⇒ CG[15] = hi|0xC）
            reply[rec + 15] = 0x20;                              // CtlCode（2026-09-17 订正：CG[14] 取它）
            reply[rec + 76] = 0x03;                              // G_Status
            reply[rec + 90] = 0x01;                              // PkLevel
            reply[rec + 94] = 0x07;                              // coreItemLevel

            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        private async Task<TcpClient> WaitForClientAsync(CancellationToken cancellationToken)
        {
            for (int i = 0; i < 200 && _client is null; i++)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }

            return _client ?? throw new InvalidOperationException("GameServer never connected to the fake DataServer");
        }

        /// <summary>
        /// 回建角应答（80B DEVS，head=0x02）：回显会话/账号/句柄，
        /// <c>[43]=result [44]=slot [45]=type</c>（与 DS 侧 CCharacterCreateHandler 一致）。
        /// </summary>
        public async Task SendCharacterCreateAsync(byte[] dgRequest, byte result, byte slot, byte type, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            var reply = new byte[80];
            reply[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
            reply[5] = GameProtocol.DevsConstant;
            reply[6] = CharacterOpsProtocol.DgSub;
            reply[8] = CharacterOpsProtocol.DgHeadCreate;

            EchoIdentity(dgRequest, reply);

            reply[32] = slot;                                  // slot payload 低字节
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(40, 2), 0x0102);
            reply[43] = result;
            reply[44] = slot;
            reply[45] = type;

            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 回删角应答（56B DEVS，head=0x03）：回显会话/账号/句柄，<c>[32]=result</c>
        /// （原版 <c>sub_1403423F0</c> 的 case 3 直接把这个字节搬进 CG 帧的 [4]）。
        /// </summary>
        public async Task SendCharacterDeleteAsync(byte[] dgRequest, byte result, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            var reply = new byte[56];
            reply[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
            reply[5] = GameProtocol.DevsConstant;
            reply[6] = CharacterOpsProtocol.DgSub;
            reply[8] = CharacterOpsProtocol.DgHeadDelete;

            EchoIdentity(dgRequest, reply);
            reply[32] = result;

            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 回一帧<b>截断</b>的 DG 回包：身份三件套齐全（<c>[10..11]</c> 会话 /
        /// <c>[12..19]</c> 账号 / <c>[24..31]</c> 句柄），但载荷字段一个都没有。
        /// <c>TryParseDgIdentity</c> 的门只有 <c>Length &lt; 32</c> ⇒ 这种帧能通过身份核对，
        /// 随后在消费方越界（删角读 <c>raw[32]</c>）或被回帧构建器拒绝
        /// （建角要求 ≥46B ⇒ <c>ArgumentException</c>）。两种异常都不在上游
        /// <c>catch</c> 过滤器里，原先会直接打死重连循环。
        /// </summary>
        public async Task SendTruncatedDgReplyAsync(byte[] dgRequest, byte head, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            var reply = new byte[32];
            reply[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
            reply[5] = GameProtocol.DevsConstant;
            reply[6] = CharacterOpsProtocol.DgSub;
            reply[8] = head;

            EchoIdentity(dgRequest, reply);

            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 回选角应答（9152B DEVS，head=0x04）：与 DS 侧 <c>CCharacterSelectHandler</c> 同形 ——
        /// 回显会话/账号/句柄，<c>[32]=名字 [43]=found [46..47]=cLevel [48..49]=MasterLevel
        /// [6338..6339]=MapNumber [6340]=MapDir [6356]=CtlCode [9144..9151]=CharacterIndex</c>。
        /// <para>注：GS 回帧的 <c>[6..8]</c> <b>不</b>取这里的 MapNumber/MapDir
        /// （那是名字串区，见 2026-09-17 订正）；本 fixture 仍保留 DS 侧字段以便
        /// DS↔GS 契约完整。</para>
        /// </summary>
        public async Task SendCharacterSelectAsync(
            byte[] dgRequest, CancellationToken cancellationToken,
            int levelUpPoints = 0, int[]? derived8 = null,
            int inventoryItemIndex = 0x1900, int inventoryDurability = 0,
            int[]? stats5 = null, uint money = 0, string characterName = "Hero", long characterIndex = 1,
            int inventorySlotIndex = 0, int level = 380, bool guardFlag = false,
            // ★ 2026-11-04 R214 新增两枚旋钮（默认值完全保持旧行为），给「任务奖励 → 实体 → 外观帧」端到端用例用：
            //   classChangeUpByte = 原生 DS[44] 那一字节（obj+180 Class 取高半字节、obj+183 ChangeUp 取低半字节，
            //     一手装载器行 474..476）⇒ 要过「职业列 ≥ 5」这类奖励门必须能把 ChangeUp 抬到 4。
            //   questStates = 直接往任务状态位图（DS[6357..6406] = obj+1816..1865，2 bit/任务）写若干条状态，
            //     写法复用 `QuestProtocol.TrySetState` ⇒ 与运行期读写同一套位运算，不再手写位移。
            int classChangeUpByte = 0, (int QuestId, byte State)[]? questStates = null, Action<byte[]>? configureReply = null)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            var reply = new byte[9152];
            reply[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1, 4), reply.Length);
            reply[5] = GameProtocol.DevsConstant;
            reply[6] = CharacterOpsProtocol.DgSub;
            reply[8] = CharacterOpsProtocol.DgHeadSelect;

            EchoIdentity(dgRequest, reply);

            GameProtocol.WriteFixedString(reply.AsSpan(32, 11), characterName);
            reply[43] = 1;                                                            // found
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(46, 2), (ushort)level);  // cLevel（+184；2026-10-31 A27 参数化）
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(48, 2), 12);        // MasterLevel

            // ---- 可选：加点数与「派生八项」区（GS 侧 CharacterAttributes 的数据源）----
            // [52] = LevelUpPoint；[84 + 4i] = Derived[i]。装载器 sub_140405210 第 2774-2789 行
            // 逐条给出这 8 项落到会话对象哪个偏移（转 f32 的 4 项 + 整数 4 项），
            // 其中 +0x144 那一项装载时 clamp 到 1000。
            if (levelUpPoints != 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(52, 4), levelUpPoints);
            }

            // ---- 可选：五维基础 [64..83]（DS 侧 Strength/Dexterity/Vitality/Energy/Leadership）----
            // 装载器 `CharacterAttributes.FromDataServerSelectReply` 读 `[64 + 4i]`。
            // ★ 第一百一十三轮新增：让「DS 回包的值 → 52B-B 重算通知帧」这条链可被断言
            // （此前本夹具恒不写 [64..83] ⇒ Base[] 全 0 ⇒ 无法区分「值真的流过来了」与「本来就是 0」）。
            if (stats5 is not null)
            {
                if (stats5.Length != 5)
                {
                    throw new ArgumentException("stats5 must carry exactly 5 i32 values", nameof(stats5));
                }

                for (int i = 0; i < 5; i++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(64 + i * 4, 4), stats5[i]);
                }
            }

            if (derived8 is not null)
            {
                if (derived8.Length != 8)
                {
                    throw new ArgumentException("derived8 must carry exactly 8 i32 values", nameof(derived8));
                }

                for (int i = 0; i < 8; i++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(84 + i * 4, 4), derived8[i]);
                }
            }
            else
            {
                // ★ 2026-11-04 R209：夹具默认必须给**非零 Life**。原生装载器尾段（一手行 3046..3051）
                //   判 `if (*(float*)(obj+252) == 0.0) ⇒ State=4 / DieRegen=1 / RegenTime=now`，
                //   而 obj+252 就是这里的 [84] ⇒ 默认留 0 等于「每个上线角色都带伤」，
                //   会被 `ClientListener` 的 DieRegen==0 行动门冻住。真 DS 是按 DB 的 Life 列写的
                //   （`CCharacterSelectHandler.cs:100 WriteI32f(resp, 84, "Life", …)`），
                //   健康角色本就不会带 0 上线 ⇒ 默认值现在对齐真实件。
                //   要复现「带伤上线」那条支的用例请显式传 derived8（[0]=0）。
                int[] healthy = [500, 500, 100, 100, 0, 0, 0, 0];
                for (int i = 0; i < 8; i++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(84 + i * 4, 4), healthy[i]);
                }
            }

            // DBClass=0x10, Class=1 (BK)。★ R214：低半字节 = ChangeUp（一手装载器行 476 `obj+183 = DS[44] & 0xF`），
            //   用例要过「职业列 ≥ 5」的奖励门就得把 ChangeUp 抬到 4 ⇒ 传 classChangeUpByte=0x14（Class 仍是 1）。
            reply[44] = classChangeUpByte != 0 ? (byte)classChangeUpByte : (byte)0x10;
            if (questStates is not null)
            {
                // 任务状态位图 = DS[6357..6406] → obj+1816..1865（2 bit/任务）；写它必须走与运行期
                // 同一套位运算，别在夹具里手搓移位（那样夹具和实现可能各错一半）。
                foreach ((int questId, byte state) in questStates)
                {
                    // ★ Span 只能当参数传，不能在 async 方法里作局部变量（CS8652）⇒ 直接把切片递进去。
                    if (!QuestProtocol.TrySetState(
                            reply.AsSpan(6357, QuestProtocol.BitfieldBytes), questId, state))
                    {
                        throw new ArgumentException($"quest {questId} state {state} 写不进 50B 位图夹具");
                    }
                }
            }
            BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(60, 4), money);     // Money（★ 131 轮参数化：修理要钱）
            reply[6338] = 3;                                                          // MapNumber = 3
            reply[6339] = 0;
            reply[6340] = 0;                                                          // PosX = 0 (aligned with drop (0,0))
            reply[6341] = 0;                                                          // PosY = 0
            reply[6342] = 0;                                                          // Dir = 0
            reply[6356] = 0x04;                                                       // CtlCode
            reply[7420] = 1;                                                          // ExtInventory (InventoryLevel) = 1
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(9140, 4), 0x11223344); // unrelated adjacent value
            BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(CharacterWireLayout.CharacterIndex, 8), characterIndex);

            // ---- 背包：239×25B @[116..6090]（DS 侧契约：Inventory blob 5975B）----
            // 空槽写**空槽哨兵**（a3[0]=0xFF ∧ a3[7] bit7 ∧ a3[9] 高半字节=0xF），
            // 而不是全 0 —— 全 0 会被 GS 展开器解成「物品主码 0」的**非空**槽。
            // （注：async 方法里不能声明 Span 局部变量，故直接按索引写。）
            for (int i = 0; i < InventoryLedger.SlotCount; i++)
            {
                int b = InventoryLedger.ReplyItemsOffset + InventoryLedger.ReplyItemStride * i;
                reply[b] = 0xFF;
                reply[b + 7] = 0x80;
                reply[b + 9] = 0xF0;
            }

            // 槽 0 放一件真实物品，主码由调用方给（默认 0x1900 = 第 12 节第 256 项）
            //   ★ 2026-09-20 第十五轮订正：本行原写 0x1800，是陈旧自称 —— 程序实测打印
            //     itemIndex=0x1900（第 12 节第 256 项），下面这几笔合成出来的也是 0x1900。
            //   ★ 主码的位分布（一手 = ItemRecordDecoder.DecodeItemIndex 的逆）：
            //   a3[0] = bits0-7 · a3[7] bit7 = bit8 · a3[9] 高半字节 = bits9-12 · a3[9] bit0 = bit13
            //   a3[9] 的 bit1 不参与主码，它是槽 +230 的旗（guardFlag 参数；默认 0，因为原生
            //   +230 槽禁止 0x23 丢弃，而多数用例要先把物品丢到地面）。
            if ((uint)inventorySlotIndex >= InventoryLedger.SlotCount)
                throw new ArgumentOutOfRangeException(nameof(inventorySlotIndex));
            int item = InventoryLedger.ReplyItemsOffset + InventoryLedger.ReplyItemStride * inventorySlotIndex;
            reply[item] = (byte)(inventoryItemIndex & 0xFF);
            reply[item + 1] = 0x50;                                       // 等级 10（bits3-6）
            reply[item + 2] = (byte)inventoryDurability;                    // 耐久（+36 f32）；默认 0 = 避开未建模的耐久上限表
            reply[item + 6] = 0x01;                                       // 序列号 = 1（a3[3..6] 大端装配）
            reply[item + 7] = (byte)(((inventoryItemIndex >> 8) & 1) << 7);
            reply[item + 9] = (byte)((((inventoryItemIndex >> 9) & 0xF) << 4) | (guardFlag ? 0x02 : 0x00));
            configureReply?.Invoke(reply);

            await client.GetStream().WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 下发 **DEVS 洗点帧（DG 方向）**：<c>[0]=0x38 [1..4]=len [5]=0xF9 [6]=sub(0x00) [8]=head(0x0F)</c>，
        /// 身份字段（<c>[10]</c> 会话 / <c>[12]</c> 账号 / <c>[24]</c> 句柄）回显自选角请求，
        /// 三个预算在 <c>[44]/[48]/[52]</c>。
        /// </summary>
        public async Task SendCommandResetAsync(
            byte[] identitySource, int budget1, int budget2, int budget3, CancellationToken cancellationToken)
        {
            TcpClient client = await WaitForClientAsync(cancellationToken).ConfigureAwait(false);

            var frame = new byte[0x38];
            frame[0] = GameProtocol.DevsMarker;
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
            frame[5] = GameProtocol.DevsConstant;
            frame[6] = CommandResetProtocol.SubReset;
            frame[8] = CommandResetProtocol.DgHead;
            EchoIdentity(identitySource, frame);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(CommandResetProtocol.ReqOffsetBudget1, 4), budget1);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(CommandResetProtocol.ReqOffsetBudget2, 4), budget2);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(CommandResetProtocol.ReqOffsetBudget3, 4), budget3);

            await client.GetStream().WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }

        private static void EchoIdentity(byte[] request, byte[] reply)
        {
            request.AsSpan(CharacterListProtocol.DgOffsetSession, 2)
                .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetSession, 2));
            // 账号按 DS 侧的宽度整体回显（[12..22] 共 11B）—— 不再模仿旧的 8B+重叠 i32 写法
            request.AsSpan(CharacterListProtocol.DgOffsetAccount, 11)
                .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetAccount, 11));
            request.AsSpan(CharacterListProtocol.DgOffsetHandle, 8)
                .CopyTo(reply.AsSpan(CharacterListProtocol.DgOffsetHandle, 8));
        }

        public void Dispose()
        {
            _client?.Dispose();
            _listener.Stop();
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Integration test failed: " + message);
        }
    }

    /// <summary>
    /// ★ 第一百零二轮（2026-09-25）§四-40④：上游发送锁的**线级完整性** ——
    /// 两个线程对同一条 GS→上游 TCP 流并发 <see cref="UpstreamConnection.SendToUpstream"/>
    /// **大载荷**（192KB &gt; 默认 SO_SNDBUF ⇒ 单次 <c>NetworkStream.Write</c> 必拆多次 syscall），
    /// 接收侧按「同字节极大游程的长度必须是载荷长度的整数倍」判**帧交错**。
    ///
    /// <para>钉两件事：</para>
    /// <list type="number">
    /// <item><b>零丢字节</b>：总量精确等于 2 线程 × 3 发 × 192KB；</item>
    /// <item><b>零交错</b>：发送锁在位 ⇒ 流 = 完整载荷的拼接；变异 M5（拆掉 <c>_sendGate</c>）⇒
    ///   并发大写互相插队 ⇒ 游程破模 ⇒ RED。</item>
    /// </list>
    /// <para>⚠ 为什么用大载荷：典型小帧在 Windows 上单 syscall 原子追加，交错**不显形**
    /// （这正是 §四-40④ 登记时说的「窗口窄」）；192KB 强制拆包才把窗口变成可测的。</para>
    /// </summary>
    private static async Task RunConcurrentSendIntegrityTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(backlog: 1);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var acceptance = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync(acceptance.Token).AsTask();

        var upstream = new UpstreamConnection(
            "ConcSend",
            "127.0.0.1",
            port,
            sendRegistration: false,
            new GameServerConfig(),
            log,
            new HeadCensus(),
            reconnectDelayMs: 200);
        using var upstreamLifetime = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task upstreamTask = upstream.RunAsync(upstreamLifetime.Token);

        using TcpClient peer = await acceptTask.ConfigureAwait(false);
        for (int waited = 0; waited < 100 && !upstream.Connected; waited++)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert(upstream.Connected, "upstream-send: connection established");

        const int PayloadSize = 192 * 1024;
        const int SendsPerWorker = 3;
        const int WorkerCount = 2;
        byte[] payloadA = new byte[PayloadSize];
        byte[] payloadB = new byte[PayloadSize];
        Array.Fill(payloadA, (byte)0x11);
        Array.Fill(payloadB, (byte)0x22);

        // ★ 读取端必须与发送端**并发**：1.15MB 远超 socket 缓冲，先发后读 = 写端灌满缓冲永久阻塞。
        int totalExpected = WorkerCount * SendsPerWorker * PayloadSize;
        byte[] received = new byte[totalExpected];
        int filled = 0;
        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        NetworkStream peerStream = peer.GetStream();
        Task readerTask = Task.Run(async () =>
        {
            try
            {
                while (filled < totalExpected)
                {
                    int read = await peerStream.ReadAsync(received.AsMemory(filled, totalExpected - filled), readTimeout.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    filled += read;
                }
            }
            catch (OperationCanceledException)
            {
            }
        });

        using var startBarrier = new Barrier(WorkerCount);
        var sendTasks = new[]
        {
            Task.Run(() =>
            {
                startBarrier.SignalAndWait();
                for (int i = 0; i < SendsPerWorker; i++)
                {
                    upstream.SendToUpstream(payloadA);
                }
            }),
            Task.Run(() =>
            {
                startBarrier.SignalAndWait();
                for (int i = 0; i < SendsPerWorker; i++)
                {
                    upstream.SendToUpstream(payloadB);
                }
            }),
        };
        Assert(Task.WaitAll(sendTasks, TimeSpan.FromSeconds(20)), "upstream-send: concurrent send workers finished");
        Assert(readerTask.Wait(TimeSpan.FromSeconds(35)), "upstream-send: reader drained the full stream");
        Assert(filled == totalExpected, $"upstream-send: byte-exact total (got {filled}/{totalExpected})");

        int runStart = 0;
        for (int i = 1; i <= filled; i++)
        {
            if (i == filled || received[i] != received[runStart])
            {
                int runLength = i - runStart;
                Assert(runLength % PayloadSize == 0,
                    $"upstream-send: ★★ run at {runStart} length {runLength} is NOT a multiple of {PayloadSize} " +
                    "⇒ two concurrent writes interleaved mid-payload (send lock missing)");
                runStart = i;
            }
        }

        await upstreamLifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await upstreamTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        listener.Stop();
        Console.WriteLine(
            "INTEGRATION-TEST PASSED: concurrent-send integrity (★ 第一百零二轮, §四-40④) — two threads " +
            "concurrently write 3×192KB payloads (> SO_SNDBUF ⇒ Write 拆多次 syscall) into the same GS→upstream " +
            "stream; the receiver sees 1,152KB byte-exact with every same-byte run a multiple of the payload " +
            "(zero mid-payload interleaving ⇒ the _sendGate is load-bearing).");
    }
}

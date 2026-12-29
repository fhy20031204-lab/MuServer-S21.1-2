using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    private static async Task CompleteEmptyQuestLoadAsync(FakeDataServer ds, GameServerHost host, int slot, CancellationToken token)
    {
        byte[] query = await ds.ReadDevsRequestAsync(token, true, 0x0C, 0);
        byte[] response = new byte[88]; FillDevs(response, 0x0C, 0, 0);
        query.AsSpan(10, 13).CopyTo(response.AsSpan(10));
        query.AsSpan(24, 19).CopyTo(response.AsSpan(24));
        for (int i = 44; i < 68; i += 4)
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(i, 4), -1);
        await ds.SendRawReplyAsync(response, token);
        await WaitUntilAsync(() => host.IsQuestDataServerReady(GetLiveClientSession(host, checked((ushort)slot))), token);
    }

    /// <summary>
    /// ★ 第一百一十四轮续（2026-11-04 R214）：<b>任务奖励 Type128 的 socket 级端到端</b> ——
    /// 补的是总账 §五.9 ① 自己登记的那条验收边界（「29 条都在纯函数面，宿主那条腿没有
    /// 一条『完成任务 ⇒ 外观帧 [64] 变』的断言」）。
    /// <para>链路：<c>真 TCP 登录 → 选角（带 14 号任务状态）→ CG 0xA2 交付 → 0xA3 通知 →
    /// 实体 obj+5504/5505 → 出站外观记录 [64]</c>。三道一手门由<b>部署件</b>给出，不放宽：
    /// <c>Quest.xml</c> 的 14 号 <c>RequireMinLevel=1200</c> ⇒ 夹具 <c>level=1200</c>
    /// （<c>MasterLevel=12</c> ⇒ 有效等级 = 1200+12，与 <c>TryResolveQuestRecord</c> 的门①同式）；
    /// 全 15 个职业列 = 5 ⇒ <c>DS[44]=0x14</c>（Class=1 BK · ChangeUp=4，装载器行 474..476）；
    /// 奖励行 <c>RequireIndex=14 / RequireState=1</c> ⇒ 位图 14 号必须=1（走
    /// <see cref="QuestProtocol.TrySetState"/> 同一套位运算写进 DS[6357..6406]）。</para>
    /// <para>随机性处理：原生 <c>sub_1404B46A0</c> 是全域随机，掷出什么不可预测 ⇒ 断言只钉
    /// <b>值域</b>（1..3）与<b>一致性</b>（通知 a4 == 实体 5504 == 外观 [64] 的低 6 位），
    /// 不钉具体值；且开工前必须先证「装载后这两格是 0」——否则读到非 0 说明不了是奖励写的。</para>
    /// </summary>
    private static async Task RunQuestGiantMountRewardTestAsync()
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
                "login must succeed before the giant-mount reward is reachable");

            byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token,
                level: 1200, classChangeUpByte: 0x14,
                questStates: new[] { (14, (byte)1) }).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);
            // ★ 任务进度必须由 DG 0x0C 回帧带进来 —— 这正是上一支 PASSED 文本里「met 支在假线上不可达」的
            //   唯一原因：部署件里 14 号任务只有一行 `Type=4 / Index=938 / Quantity=1 / RequireState=1`
            //   （击杀进度型），空回帧 ⇒ 需求永不满足 ⇒ 0xA2 全程静默。这里改用 `BuildQuestReply` 带 1 只
            //   938 号击杀，让 124B 需求判定真的过关，奖励支才是在「需求满足」而非「绕过需求」下被验到的。
            byte[] questQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x0C, 0)
                .ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(
                BuildQuestReply(questQuery, 14, [938, -1, -1, -1, -1], [1, 0, 0, 0, 0]),
                cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(
                () => host.IsQuestDataServerReady(GetLiveClientSession(host, clientIndex)),
                cancellation.Token).ConfigureAwait(false);

            ClientSession session = GetLiveClientSession(host, clientIndex)
                ?? throw new InvalidOperationException("selected Hero must have a live session");
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("selected Hero must have a live GameObject wrapper");

            // ---- 前置：坐骑两格此刻必须是 0（夹具不写 DS[9136]/[9137]）⇒ 之后非 0 才只能是奖励写的 ----
            _ = GameObjectStorage.TryGetU8(entity, 5504, out byte mountBefore);
            _ = GameObjectStorage.TryGetU8(entity, 5505, out byte statusBefore);
            Assert(mountBefore == 0 && statusBefore == 0,
                $"mount pair must start at 0 in this fixture (DS[9136]/[9137] untouched) —— 实得 {mountBefore}/{statusBefore}");
            Assert(QuestProtocol.GetState(session.QuestState ?? Array.Empty<byte>(), 14) == 1,
                "quest 14 state must arrive as 1 from the DS quest blob (otherwise the reward row's own gate blocks and the test proves nothing)");

            await client.SendAsync(new byte[] { 0xC1, 0x05, 0xA2, 0x0E, 0x00 }, cancellation.Token).ConfigureAwait(false);

            byte[]? notify = null;
            byte[]? stateReply = null;
            for (int hop = 0; hop < 14 && (notify is null || stateReply is null); hop++)
            {
                // ★ 每一帧各给 3 秒的**读预算**：不这么做的话，「奖励支根本没跑到」这种真失败
                //   会表现成整支用例挂到 30s 取消、栈顶停在 socket 读上（变异复验第一次就是这样），
                //   看的人分不清是断言错了还是链子断了。读不到就跳出，让下面的断言报出真实原因。
                using var hopTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                hopTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] frame;
                try
                {
                    frame = await ReadNextClientFrameAsync(client.Stream, hopTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (frame.Length == 12 && frame[0] == 0xC1 && frame[2] == 0xA3)
                {
                    notify = frame;
                }
                else if (frame.Length == 6 && frame[0] == 0xC1 && frame[2] == 0x86 && frame[3] == 0x0E)
                {
                    stateReply = frame;
                }
            }

            Assert(notify is not null, "0xA2 on quest 14 must produce the 12 B 0xA3 reward notify (Type128 leg)");
            Assert(stateReply is not null, "0xA2 on quest 14 must also produce the 6 B C1 06 86 state reply");
            Assert(notify![5] == 208,
                $"0xA3 a3 必须是奖励行的 Index 列 = 208（一手 sub_140422FF0 的 v7[2]）—— 实得 {notify[5]}");
            byte roll = notify[6];
            Assert(roll is >= 1 and <= 3,
                $"Type128 掷骰 a4 必须 ∈ [1,Value=3]（原生 (v58 % 3) + 1）—— 实得 {roll}");
            Assert(((stateReply![5] >> 4) & 0b11) == 2,
                $"状态回帧 [5] 应显示 14 号已从 1 推进到 2（byte3 的 bit4..5 = 10 ⇒ 0x20）—— 实得 0x{stateReply[5]:X2}");

            // ---- 出站侧：实体两字节 + 外观记录 [64] 必须与通知 a4 完全一致 ----
            _ = GameObjectStorage.TryGetU8(entity, 5504, out byte mountAfter);
            _ = GameObjectStorage.TryGetU8(entity, 5505, out byte statusAfter);
            Assert(mountAfter == roll && statusAfter == 0,
                $"奖励必须把掷出的坐骑号写进实体 obj+5504 并清 obj+5505 —— 实得 {mountAfter}/{statusAfter}，通知 a4={roll}");
            var record = new byte[ViewportTables.PlayerAppearRecordBase];
            ViewportTables.WritePlayerAppearRecord(record, entity);
            Assert(record[64] == (byte)(roll & 0x3F),
                $"外观记录 [64] 低 6 位必须回显坐骑号（5505=0 ⇒ bit7 不出；夹具马车位=0）—— 实得 0x{record[64]:X2}，期望 0x{(byte)(roll & 0x3F):X2}");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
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
    /// 读一整条客户端下行帧：<c>C1 ⟨1 字节总长⟩</c> 与 <c>C2 ⟨2 字节 BE 总长⟩</c> 两种信封都支持
    /// （同一帧里还混着小端 u16 载荷，见总账 §五.9 的字节序判据）⇒ 信封长度各自按各自的原生形态读。
    /// </summary>
    private static async Task<byte[]> ReadNextClientFrameAsync(
        NetworkStream stream, CancellationToken token)
    {
        byte[] head = await ReadExactAsync(stream, 1, token).ConfigureAwait(false);
        if (head[0] == 0xC2)
        {
            byte[] len2 = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
            int total = BinaryPrimitives.ReadUInt16BigEndian(len2);
            byte[] rest = await ReadExactAsync(stream, total - 3, token).ConfigureAwait(false);
            var frame = new byte[total];
            frame[0] = 0xC2;
            len2.CopyTo(frame.AsSpan(1));
            rest.CopyTo(frame.AsSpan(3));
            return frame;
        }

        byte[] len1 = await ReadExactAsync(stream, 1, token).ConfigureAwait(false);
        int totalC1 = len1[0];
        byte[] body = await ReadExactAsync(stream, totalC1 - 2, token).ConfigureAwait(false);
        var c1 = new byte[totalC1];
        c1[0] = head[0];
        c1[1] = len1[0];
        body.CopyTo(c1.AsSpan(2));
        return c1;
    }

    /// <summary>
    /// ★ 第一百一十六轮（2026-11-04 R216）：<b>转职奖励 ⇒ 实体 obj+182/183 同步</b>的 socket 级端到端。
    /// <para>补的是 R215 那一刀的<b>下半段</b>：R215 让「登录时 DS[44] 的 ChangeUp 落到实体」，但奖励支的
    /// <c>PromoteClass</c> 改的是 <b>attrs</b>，而<b>资格门</b>（<c>TryResolveQuestRecord</c> 的职业列
    /// <c>required == changeUp + 1</c>）读的是<b>实体</b> —— 原生 <c>LABEL_73</c> 直接写 obj 那两字节，
    /// 不同步就意味着「刚转完职的角色在下一道转职门前仍按旧 ChangeUp 被拒」。</para>
    /// <para><b>三段判据（全部由部署件给数，不放宽任何一门）</b>：
    /// ① 6 号任务「Into the Realm of Darkness」（<c>RequireMinLevel=400</c> · 职业列 2 ⇒
    ///    <c>ChangeUp==1</c>）<c>DS[44]=0x01</c>（Class=DW=高半字节 0 · ChangeUp=低半字节 1）
    ///    ⇒ 交付 ⇒ 奖励行 <c>Type=16 Index=204</c> ⇒ 晋升到 2，通知 <c>a4 = Label74NotifyArg(0x02) = 0x0C</c>；
    /// ② <b>实体</b> obj+182 由 0x01 变 0x02、obj+183 由 1 变 2（★ 这一条就是 R216 本身，删掉那两行必红）；
    /// ③ 紧接着对 7 号任务（职业列 3 ⇒ 需要 <c>ChangeUp==2</c> · <c>RequireMinLevel=800</c> ·
    ///    夹具 <c>level=800</c>）再发一次 0xA2：<b>没有</b>击杀进度 763 ⇒ 124B 需求<b>不过</b>，
    ///    原版此时仍回 6 B <c>C1 06 86 07 FF ⟨位图⟩</c>。而<b>资格门</b>不过则是<b>整支静默</b>
    ///    —— 所以「收到 FF 回帧」= 资格门已按<b>新</b> ChangeUp 放行 ⇒ 消费腿闭合。
    ///    这一条把「同步」从"写了没人读"抬到"读的人确实读到了新值"。</para>
    /// </summary>
    private static async Task RunQuestClassUpEntitySyncTestAsync()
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

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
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
                "login must succeed before the class-up reward is reachable");

            byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(
                selReq, cancellation.Token,
                level: 800, classChangeUpByte: 0x01,
                questStates: new[] { (6, (byte)1), (7, (byte)1) }).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "select reply (C3 8C A0 07) follows");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            byte[] questQuery = await fakeDs.ReadDevsRequestAsync(cancellation.Token, true, 0x0C, 0)
                .ConfigureAwait(false);
            await fakeDs.SendRawReplyAsync(
                BuildQuestReply(questQuery, 6, [412, -1, -1, -1, -1], [1, 0, 0, 0, 0]),
                cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(
                () => host.IsQuestDataServerReady(GetLiveClientSession(host, clientIndex)),
                cancellation.Token).ConfigureAwait(false);

            ClientSession session = GetLiveClientSession(host, clientIndex)
                ?? throw new InvalidOperationException("selected Hero must have a live session");
            GameObject entity = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("selected Hero must have a live GameObject wrapper");

            // ---- 前置：R215 的装载腿必须先把旧 ChangeUp 放上实体，之后的变化才归因于奖励 ----
            _ = GameObjectStorage.TryGetU8(entity, 182, out byte dbBefore);
            _ = GameObjectStorage.TryGetU8(entity, 183, out byte changeUpBefore);
            Assert(dbBefore == 0x01 && changeUpBefore == 1,
                $"entity obj+182/183 must arrive as 0x01/1 from DS[44] (the R215 seed) —— 实得 0x{dbBefore:X2}/{changeUpBefore}");
            Assert(QuestProtocol.GetState(session.QuestState ?? Array.Empty<byte>(), 6) == 1,
                "quest 6 state must arrive as 1 from the DS quest blob (otherwise the reward row's own gate blocks and the test proves nothing)");

            await client.SendAsync(new byte[] { 0xC1, 0x05, 0xA2, 0x06, 0x00 }, cancellation.Token).ConfigureAwait(false);

            byte[]? promoteNotify = null;
            byte[]? stateReply = null;
            for (int hop = 0; hop < 14 && (promoteNotify is null || stateReply is null); hop++)
            {
                using var hopTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                hopTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] frame;
                try
                {
                    frame = await ReadNextClientFrameAsync(client.Stream, hopTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (frame.Length == 12 && frame[0] == 0xC1 && frame[2] == 0xA3 && frame[5] == 204)
                {
                    promoteNotify = frame;
                }
                else if (frame.Length == 6 && frame[0] == 0xC1 && frame[2] == 0x86 && frame[3] == 0x06)
                {
                    stateReply = frame;
                }
            }

            Assert(promoteNotify is not null, "0xA2 on quest 6 must produce the 12 B 0xA3 notify for the Type16 row (Index=204)");
            Assert(stateReply is not null, "0xA2 on quest 6 must also produce the 6 B C1 06 86 state reply");
            Assert(promoteNotify![6] == QuestProtocol.Label74NotifyArg(0x02),
                $"Type16 通知 a4 必须是 LABEL_74 的半字节映射（DBClass=0x02 ⇒ 0x0C）—— 实得 0x{promoteNotify[6]:X2}");
            Assert(((stateReply![5] >> 4) & 0b11) == 2,
                $"状态回帧 [5] 应显示 6 号已从 1 推进到 2 —— 实得 0x{stateReply[5]:X2}");

            // ---- ② R216 本体：实体两格必须跟着 attrs 走 ----
            _ = GameObjectStorage.TryGetU8(entity, 182, out byte dbAfter);
            _ = GameObjectStorage.TryGetU8(entity, 183, out byte changeUpAfter);
            Assert(dbAfter == 0x02 && changeUpAfter == 2,
                $"转职奖励必须把 obj+182/183 同步成 0x02/2（原生 LABEL_73 直写实体）—— 实得 0x{dbAfter:X2}/{changeUpAfter}");
            Assert(session.Attributes is { } promoted && promoted.DBClass == 0x02 && promoted.ChangeUp == 2,
                "attrs and the entity must agree on the promoted class (the storage split R216 closes)");
            Assert(dbAfter == session.Attributes!.DBClass && changeUpAfter == session.Attributes.ChangeUp,
                "the entity copy must be the attrs copy, byte for byte");

            // ---- ③ 消费腿：7 号任务的职业列 3 ⇒ 资格门必须按**新** ChangeUp 放行 ----
            await client.SendAsync(new byte[] { 0xC1, 0x05, 0xA2, 0x07, 0x00 }, cancellation.Token)
                .ConfigureAwait(false);
            byte[]? quest7Reply = null;
            for (int hop = 0; hop < 8 && quest7Reply is null; hop++)
            {
                using var hopTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                hopTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] frame;
                try
                {
                    frame = await ReadNextClientFrameAsync(client.Stream, hopTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (frame.Length == 6 && frame[0] == 0xC1 && frame[2] == 0x86 && frame[3] == 0x07)
                {
                    quest7Reply = frame;
                }
            }

            Assert(quest7Reply is not null,
                "★ 消费腿：0xA2 on quest 7 must NOT stay silent —— 静默 = 资格门仍按旧 ChangeUp=1 判负（R216 未生效）");
            Assert(quest7Reply![4] == 0xFF,
                $"7 号无击杀进度 ⇒ 需求不过 ⇒ 回帧旗必须 0xFF（而不是推进状态）—— 实得 0x{quest7Reply[4]:X2}");
            Assert(((quest7Reply[5] >> 4) & 0b11) == 2,
                $"回帧位图字节（同一枚承载 6/7 两号）里 6 号必须已是 2 —— 实得 0x{quest7Reply[5]:X2}");
            Assert((quest7Reply[5] >> 6) == 1,
                $"7 号在这一支必须**仍是 1**（需求不过 ⇒ 原版只回旗不写位图）—— 实得 0x{quest7Reply[5]:X2}");
            _ = GameObjectStorage.TryGetU8(entity, 183, out byte changeUpFinal);
            Assert(changeUpFinal == 2,
                "the eligibility gate that produced the FF reply must have read ChangeUp=2 from the entity");
        }

        cancellation.Cancel();
        try
        {
            await hostTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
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

        Console.WriteLine("INTEGRATION quest-class-up-entity-sync PASSED: Type16 奖励 → attrs 晋升 → 实体 obj+182/183 → 7 号资格门按新值放行");
    }
}

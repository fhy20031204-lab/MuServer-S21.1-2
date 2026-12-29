using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ 数据消费的端到端：DS 侧一条 DG <c>0x26</c> ⇒ 客户端 socket 上真的收到
    /// <c>C1 08 A7 36 ⟨类型⟩</c> 那一串帧，且<strong>发哪几帧由两份件的字节决定</strong>
    /// （<c>Common.dat</c> 的四把开关 + 宿主装载的部署件 <c>Event.dat</c>）。
    ///
    /// <para><b>为什么必须真 socket</b>：总账 §数据消费写死「只加载或打印不记完成」。
    /// <c>Event.dat</c> 此前的状态是「装载 + 类型化访问口 + 审计登记，零消费者」。
    /// 光有 <see cref="EventSwitchListProtocol.BuildEnabledFrames"/> 不算接上 ——
    /// 本台架看的是客户端那一侧真的出现了这些字节。</para>
    ///
    /// <para>期望的六个类型号（<c>00 08 09 0B 13 15</c>）是<strong>手算</strong>的：
    /// 主开关与 Common 侧三键在临时 ini 里写 1（对应部署件 <c>Common.dat:566/585/590/595</c> 的实值），
    /// Event 侧只有 <c>MapleLeafSwitch</c>/<c>20THAnniversarySwitch</c> 两键在部署件里为 1，
    /// 其余七个键（MonsterEgg/LunarNewYear/MerryChristmas/NewYear/CherryBlossom/Chicken/BlessingBox）
    /// 在部署件里<strong>没有键</strong> ⇒ 取装载器第三参 0 ⇒ 不发。
    /// 顺序照 <c>sub_14035C4C0</c> 里的出现次序，不是类型号序。</para>
    /// </summary>
    internal static async Task RunEventSwitchListPushTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "event-switch-" + Guid.NewGuid().ToString("N"));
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

        // 四把 Common 侧开关写进临时 ini（= 部署件实值 1）；Event 侧一律**不**写 ⇒
        // 由宿主从 Data\GameServerInfo - Event.dat 装载的那份部署件决定。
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
            "EventInventorySwitch = 1\nBombHuntSwitch = 1\nJewelBingoSwitch = 1\nBallsAndCowsSwitch = 1\n");
        GameServerConfig config = GameServerConfig.Load(iniPath);
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(900, cancellation.Token).ConfigureAwait(false);

            // ---- 前置：Event 侧确实装的是部署件，且只有两把键为 1 ----
            Assert(EventInfoTable.Current.LoadedKeyCount == 32,
                "台架前置：宿主要把部署件 Event.dat（32 键）装进 Current，否则下面的期望是空测。"
                + $"实得 {EventInfoTable.Current.LoadedKeyCount} 键");
            Assert(EventInfoTable.Current.MapleLeafSwitch == 1 && EventInfoTable.Current.Anniversary20THSwitch == 1
                    && EventInfoTable.Current.MonsterEggSwitch == 0 && EventInfoTable.Current.BlessingBoxSwitch == 0,
                "部署件里 Event 侧应恰好 MapleLeaf/20TH 为 1、MonsterEgg/BlessingBox 为 0"
                + $"（实得 {EventInfoTable.Current.MapleLeafSwitch}/"
                + $"{EventInfoTable.Current.Anniversary20THSwitch}/"
                + $"{EventInfoTable.Current.MonsterEggSwitch}/{EventInfoTable.Current.BlessingBoxSwitch}）");

            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "evt_switch", "SwitchHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(session.AccountId == "evt_switch",
                $"台架前置：会话账号名要落上（身份门第 4 条要比它），实得 \"{session.AccountId}\"");

            // 宿主的路由必须把四个 Common 槽读对（读错=整条链发错活动）。
            Assert(host.ReadEventSwitchSlot(EventSwitchListProtocol.MasterSlot) == 1
                    && host.ReadEventSwitchSlot(15727) == 1 && host.ReadEventSwitchSlot(15726) == 1
                    && host.ReadEventSwitchSlot(15728) == 1,
                "ReadEventSwitchSlot 要把 Common 侧四槽路由到 config 的四个键（15715/15727/15726/15728）");
            Assert(host.ReadEventSwitchSlot(15738) == EventInfoTable.Current.MapleLeafSwitch
                    && host.ReadEventSwitchSlot(15945) == EventInfoTable.Current.BossBattleEventSwitch,
                "其余槽必须落到 EventInfoTable（15738=MapleLeaf、15945=BossBattle 两条抽样核对）");
            Assert(host.ReadEventSwitchSlot(99999) == 0,
                "两件的槽区之外 ⇒ 0（关），不抛也不猜");

            // ---- ① 六帧真的出现在客户端 socket 上 ----
            host.OnDataServerFrame("DataServer", BuildSwitchEnvelope(session, "evt_switch", session.SessionToken));
            List<byte[]> frames = await ReadSwitchFramesAsync(client, 6, cancellation.Token).ConfigureAwait(false);
            string types = string.Join(" ", frames.Select(f => $"0x{f[4]:X2}"));
            Assert(frames.Count == 6 && types == "0x00 0x08 0x09 0x0B 0x13 0x15",
                $"DG 0x26 之后客户端应收到 6 帧、顺序 = 伪码出现次序（00 08 09 0B 13 15）；"
                + $"实得 {frames.Count} 帧：{types}");
            foreach (byte[] frame in frames)
            {
                Assert(frame.Length == 8 && frame[0] == 0xC1 && frame[1] == 8
                        && frame[2] == 0xA7 && frame[3] == 0x36 && frame[5] == 0 && frame[6] == 0 && frame[7] == 0,
                    $"帧形应为 C1 08 A7 36 ⟨类型⟩ 00 00 00（原版 8 字节常量的 LE 展开），实得 {Convert.ToHexString(frame)}");
            }

            Assert(EventSwitchListProtocol.PushedFrames >= 6,
                "推出去的帧计数要跟着涨，否则「客户端收到了」无法归因到这一支（实得 "
                + EventSwitchListProtocol.PushedFrames + "）");
            Assert(session.EventSwitchListPushed,
                "一次性标记（原生 gObj dword +321）必须在**发帧之前**就置上 —— 零帧那次也算推过");

            // ---- ② 同一个会话再来一次 DG 0x26 ⇒ 一帧都不发 ----
            // ★ 这一腿用**同步计数**当主判据，不用「等两秒没帧」：OnDataServerFrame 是同步走完的，
            //   真要有帧，PushedFrames 在调用返回前就已经涨了。负判据用计数才是无竞态的口径；
            //   正判据（确实会发）由 ① 在真 socket 上钉住。
            //   背景：本台架里会话在选角后约 2s 会被宿主自己关掉（走 [JoinServer] disconnect 那一支），
            //   拿「长时间没收到帧」当判据就会撞上它 ⇒ 表现为假失败，也就会掩盖真失败。
            int afterFirst = EventSwitchListProtocol.PushedFrames;
            host.OnDataServerFrame("DataServer", BuildSwitchEnvelope(session, "evt_switch", session.SessionToken));
            Assert(!session.IsClosing, "台架前置：会话还活着。已经断了的话，下面两条判据都没被检验过");
            Assert(EventSwitchListProtocol.PushedFrames == afterFirst,
                "★ 第二次请求必须一帧不发 —— 原版的 if ( !v4[321] ) 只让每会话推一次。"
                + "计数涨了说明一次性标记没生效（客户端会看到重复的活动清单）");
            ExpectSilent(await NoSwitchFrameWithinAsync(client, TimeSpan.FromMilliseconds(300), cancellation.Token)
                .ConfigureAwait(false), "②");

            // ---- ③ socket 通配支（-2）：解开第 5 条身份门，但不绕一次性门 ----
            host.OnDataServerFrame("DataServer", BuildSwitchEnvelope(session, "evt_switch", -2));
            Assert(EventSwitchListProtocol.RejectedFrames == 0,
                "-2 通配要是被判成身份不符，RejectedFrames 会涨（原生是 v6 == -2 || v5 == v6 的或支）；"
                + $"实得 {EventSwitchListProtocol.RejectedFrames}");
            Assert(EventSwitchListProtocol.PushedFrames == afterFirst,
                "通配放行之后仍然不该发 —— 一次性门在身份门之后，通配解不开它");

            // ---- ④ 账号名不符 ⇒ 按原生语义断会话（另开一条连接，别污染上面那个已推过的会话）----
            await using FakeClient other = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession victim) = await LoginAndSelectAsync(host, other, "evt_switch2", "SwitchHero2",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(victim.AccountId == "evt_switch2" && !victim.EventSwitchListPushed,
                "第二台架前置：换一个账号的会话要真的建起来、且还没推过"
                + $"（实得账号 \"{victim.AccountId}\"，已推={victim.EventSwitchListPushed}）");
            int pushedBefore = EventSwitchListProtocol.PushedFrames;
            int rejectedBefore = EventSwitchListProtocol.RejectedFrames;
            host.OnDataServerFrame("DataServer", BuildSwitchEnvelope(victim, "NotTheSame", victim.SessionToken));
            await WaitUntilAsync(() => victim.IsClosing, cancellation.Token).ConfigureAwait(false);
            Assert(EventSwitchListProtocol.RejectedFrames == rejectedBefore + 1,
                "身份门必须**恰好**记一笔账：拒了要看得出是这一支拒的，"
                + "不能掉进「unsupported head」那条 Warn 里把「拒了」洗成「没这码」");
            Assert(EventSwitchListProtocol.PushedFrames == pushedBefore,
                "身份不过 ⇒ 一帧都不许发（原版走 Invalid Account → closesocket，而不是继续推）");
            Assert(!victim.EventSwitchListPushed,
                "被拒的请求不该把一次性标记置上 —— 否则一次误发就把这个会话的活动清单永久关死");

            Console.WriteLine("INTEGRATION event-switch-list PASSED: DG 0x26→件驱动 6 帧上 socket→二次静默"
                + "→-2 通配不越一次性门→账号不符断会话且零帧");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    /// <summary>建 DG 0x26 的 DEVS 封套（[6]=0 才进这一支、[8]=0x26、[10]=会话号、[12]=账号名、[24]=socket）。</summary>
    private static byte[] BuildSwitchEnvelope(ClientSession session, string account, long socket)
    {
        var frame = new byte[40];
        frame[0] = GameProtocol.DevsMarker;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), frame.Length);
        frame[5] = GameProtocol.DevsConstant;
        frame[6] = 0;                                  // 原版 case 0x26 的 if ( !*(frame+6) )
        frame[8] = EventSwitchListProtocol.DgHeadEventInventory;
        BinaryPrimitives.WriteUInt16LittleEndian(
            frame.AsSpan(CharacterOpsProtocol.DgOffsetSession, 2), (ushort)session.Id);
        byte[] name = System.Text.Encoding.ASCII.GetBytes(account);
        name.AsSpan(0, Math.Min(name.Length, 10)).CopyTo(frame.AsSpan(CharacterOpsProtocol.DgOffsetAccount));
        BinaryPrimitives.WriteInt64LittleEndian(
            frame.AsSpan(CharacterOpsProtocol.DgOffsetHandle, 8), socket);
        return frame;
    }

    /// <summary>
    /// 取前 <paramref name="count"/> 条 <c>A7/36</c> 帧；<b>跳过的是合法在途帧</b>
    /// （登录/选角/视口广播都会往同一条 socket 上写），取不到仍然超时抛。
    /// <para>★ 与仓库里另外两处同类修正同一口径：按 <c>[0]/[1]/[1..2]</c> 取真实帧长整帧消费，
    /// 绝不按「期望长度」反推字节 —— 那会被任何一条无关帧整体带偏。</para>
    /// </summary>
    private static async Task<List<byte[]>> ReadSwitchFramesAsync(
        FakeClient client, int count, CancellationToken cancellationToken)
    {
        var found = new List<byte[]>();
        for (int skipped = 0; skipped < 128 && found.Count < count; skipped++)
        {
            byte[] frame = await ReadOneClientFrameAsync(client.Stream, cancellationToken).ConfigureAwait(false);
            if (frame.Length == EventSwitchListProtocol.FrameLength
                && frame[2] == EventSwitchListProtocol.GcCode
                && frame[3] == EventSwitchListProtocol.GcSub)
            {
                found.Add(frame);
            }
        }

        return found;
    }

    /// <summary>「不该再有 A7/36 帧」这一判据的三种结局 —— 第三种<b>不能</b>算通过。</summary>
    private enum SilenceResult
    {
        /// <summary>连接仍在，窗口内一条 A7/36 都没有 ⇒ 静默成立。</summary>
        Silent,
        /// <summary>又发来一条 A7/36 ⇒ 一次性门/主开关门没生效。</summary>
        SawFrame,
        /// <summary>连接断了 —— 「没收到」的原因若是「收不到」，那这条判据就没被检验过。</summary>
        ConnectionLost,
    }

    private static void ExpectSilent(SilenceResult result, string leg)
    {
        switch (result)
        {
            case SilenceResult.SawFrame:
                throw new InvalidOperationException(
                    $"event-switch-list 台架 {leg}：又收到一条 C1 08 A7 36 ⇒ 一次性门（原生 gObj dword +321）"
                    + "或主开关门没生效，客户端会看到重复的活动清单");
            case SilenceResult.ConnectionLost:
                throw new InvalidOperationException(
                    $"event-switch-list 台架 {leg}：连接在窗口内断了 ⇒ 「这一拍没有活动清单帧」根本没被检验到。"
                    + "把假绿算成通过是本仓最贵的错法，这里宁可抛");
            default:
                break;
        }
    }

    /// <summary>这段时间内不该再出现任何 A7/36 帧（其它在途帧照收不误，只判这一族）。</summary>
    private static async Task<SilenceResult> NoSwitchFrameWithinAsync(
        FakeClient client, TimeSpan budget, CancellationToken outerCancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(outerCancellationToken);
        timeout.CancelAfter(budget);
        NetworkStream stream;
        try
        {
            stream = client.Stream;      // 已经断开的 socket 上 GetStream() 会直接抛
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                            or ObjectDisposedException or SocketException)
        {
            return SilenceResult.ConnectionLost;
        }

        try
        {
            for (int index = 0; index < 64; index++)
            {
                byte[] frame = await ReadOneClientFrameAsync(stream, timeout.Token).ConfigureAwait(false);
                if (frame.Length == EventSwitchListProtocol.FrameLength
                    && frame[2] == EventSwitchListProtocol.GcCode
                    && frame[3] == EventSwitchListProtocol.GcSub)
                {
                    return SilenceResult.SawFrame;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return SilenceResult.Silent;   // 到期没等到这一族 ⇒ 静默成立
        }
        catch (Exception exception) when (exception is EndOfStreamException
                                            or InvalidOperationException
                                            or ObjectDisposedException
                                            or SocketException)
        {
            // 半截帧/断流都说明「这一族的帧没来，但对侧已经不可信」⇒ 不能判成静默。
            return SilenceResult.ConnectionLost;
        }

        return SilenceResult.Silent;
    }

    /// <summary>按帧头取一条完整帧：C1/C3 的 [1] 是整帧长，C2/C4 的 [1..2] 是大端整帧长。</summary>
    private static async Task<byte[]> ReadOneClientFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        // 先读 3 字节：够同时解出 C1/C3 的单字节长度与 C2/C4 的双字节大端长度。
        byte[] head = await ReadRawExactAsync(stream, 3, cancellationToken).ConfigureAwait(false);
        int size = head[0] switch
        {
            0xC1 or 0xC3 => head[1],
            0xC2 or 0xC4 => BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(1, 2)),
            _ => -1,
        };
        if (size < 3)
        {
            throw new InvalidOperationException(
                $"帧头 [0]=0x{head[0]:X2} 长度={size} 不是已知线路头（C1/C2/C3/C4）⇒ 流已错位，台架不再猜");
        }

        var frame = new byte[size];
        head.CopyTo(frame, 0);
        byte[] rest = await ReadRawExactAsync(stream, size - 3, cancellationToken).ConfigureAwait(false);
        rest.CopyTo(frame, 3);
        return frame;
    }
}

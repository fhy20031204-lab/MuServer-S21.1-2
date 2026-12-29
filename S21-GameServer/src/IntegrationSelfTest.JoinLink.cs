using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// ★ 2026-10-25 JS 联动轮端到端（链路缺陷档 GG-02/03/05 的行为验收）：真 TCP 假 JS 上验
    /// 注册 → 人数上报（脏检查）→ 登录 → 选角进服 → 人数变 1 →
    /// 强踢（C1 20 30 → 旧会话被断 + C1 38 02 下线请求）→ 重复登录本地关旧会话。
    /// ★ 2026-11-06（D-42 收尾）：进世界 C1 12 40 扩展时序撤除 —— 身份由登录应答 [24..31]
    /// 承担，乱入 80B 对 InGame 会话无动作。
    /// </summary>
    public static async Task RunJoinLinkTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeJoinLinkServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            UseControlIp = true,
            MaxPacketPerSecond = 10,
            MaxPacketPerSecondBannedSwitch = 1,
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
        static byte[] IpReplay(string ip)
        {
            var frame = new byte[93];
            frame[0] = 0xC1; frame[1] = 93; frame[2] = 0x50;
            Encoding.ASCII.GetBytes(ip).CopyTo(frame, 3);
            Encoding.ASCII.GetBytes("verified-account").CopyTo(frame, 19);
            return frame;
        }
        // Deterministically deliver a JS replay before the listener even exists.
        // Its separate source IP must remain verified when client accepts begin.
        host.OnJoinServerFrame("JoinServer", IpReplay("127.0.0.2"));
        Task hostTask = host.RunAsync(cancellation.Token);

        // ---- ① 注册帧（C1 3A 00, 58B）----
        byte[] registration = await fakeJoin.ReadFrameAsync(cancellation.Token).ConfigureAwait(false);
        Assert(registration.Length == 0x3A && registration[0] == 0xC1 && registration[2] == 0x00,
            $"join-link: registration C1 3A 00 / 58B (got {registration.Length}B head={registration[2]:X2})");

        // ---- ② 首拍人数上报（脏检查：连上后必发一帧 cur=0）----
        byte[] firstCount = await fakeJoin.ReadFrameOfHeadAsync(0x20, cancellation.Token).ConfigureAwait(false);
        Assert(firstCount.Length == 10
            && BinaryPrimitives.ReadUInt16LittleEndian(firstCount.AsSpan(4, 2)) == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(firstCount.AsSpan(6, 2)) == config.ServerMaxUserNumber,
            "join-link: first user-count report cur=0/max=ServerMaxUserNumber (dirty-check fires once after connect)");

        for (int attempt = 0; attempt < 4; attempt++)
        {
            using var early = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
            await early.ConnectAsync(IPAddress.Loopback, clientPort, cancellation.Token).ConfigureAwait(false);
            byte[] hello = await ReadExactAsync(early.GetStream(), 17, cancellation.Token).ConfigureAwait(false);
            Assert(hello[0] == 0xC1 && hello[1] == 17,
                "IP verification received before listener startup survives into all four TCP accepts");
        }

        // ---- ③ 登录 → 进服：C1 78 01 → 回 80B result=1（[24..31]=55 ⇒ 登录即定身份）→ 选角 → InGame ----
        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("linkacc", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] login = await fakeJoin.ReadFrameOfHeadAsync(0x01, 120, cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4, 2));
            await fakeJoin.SendLoginReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, "linkacc", cancellation.Token,
                accountIndex: 55).ConfigureAwait(false);
            byte[] loginReply = await ReadFrameAsync(
                client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
            Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
                "join-link: login succeeds before the link chain");
            // ★ 2026-11-05 取证后补 25 语义轮：登录应答 [24..31] = AccountIndex（原生 obj+8 ← a1+24 同位）
            //   ⇒ 登录即定身份，不再只依赖 0x40 回程（JS 复刻 D-42 后 0x40 会回 25）。
            ClientSession? loginSession = null;
            DateTime loginIdentityDeadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < loginIdentityDeadline)
            {
                loginSession = host.ResolveSessionForLinkTest(clientIndex);
                if (loginSession is { JoinAccountIndex: 55 }) { break; }
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }
            Assert(loginSession is { JoinAccountIndex: 55, AccountId: "linkacc" },
                $"join-link: login reply [24..31] sets JoinAccountIndex at login time (got {loginSession?.JoinAccountIndex})");

            byte[] selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selReq = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selReq, cancellation.Token).ConfigureAwait(false);
            byte[] firstByte = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(firstByte[0] == 0xC3, "join-link: select reply follows");
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                .ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // 进游戏 ⇒ 人数变 1 的 C1 0A 20（GG-02）。★ 2026-11-06（D-42 收尾）：
            //   进世界不再发 C1 12 40（扩展时序撤除，原生形状）—— 假 JS 上对进游戏会话
            //   迟到一枚 80B 0x40 型应答，只能落到登录路径的 in-game 门被丢弃。
            byte[] countOne = await fakeJoin.ReadFrameOfHeadAsync(0x20, cancellation.Token).ConfigureAwait(false);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(countOne.AsSpan(4, 2)) == 1,
                "join-link: user count advances to 1 after entering game");

            // 迟到/乱入的 80B（与登录应答同形 C1 50 01）对已 InGame 会话必须无动作：
            // 不改状态、不采纳身份、不给客户端补 C1 05 22 FE（原生分派器无此消费支）。
            await fakeJoin.SendRawAsync(BuildRestoreReply(clientIndex, JoinAuthProtocol.ResultSuccess, "linkacc", 55),
                cancellation.Token).ConfigureAwait(false);
            await Task.Delay(150, cancellation.Token).ConfigureAwait(false);
            ClientSession? afterLate = host.ResolveSessionForLinkTest(clientIndex);
            Assert(afterLate is { State: SessionState.InGame, JoinAccountIndex: 55, IsClosing: false },
                "join-link: late 80B reply for an in-game session is ignored (D-42 原生形态, 0x40 消费已撤)");

            // ---- ④ 强踢（GG-05）：假 JS 推 C1 20 30 ⇒ 旧客户端被断 + GS 回 C1 38 02 下线请求 ----
            await fakeJoin.SendRawAsync(JoinServerLinkProtocolForceLogoutFrame(clientIndex, "linkacc"), cancellation.Token)
                .ConfigureAwait(false);
            byte[] disconnect = await fakeJoin.ReadFrameOfHeadAsync(0x02, 56, cancellation.Token).ConfigureAwait(false);
            Assert(disconnect.Length == 56
                && BinaryPrimitives.ReadUInt16LittleEndian(disconnect.AsSpan(4, 2)) == clientIndex
                && Encoding.ASCII.GetString(disconnect.AsSpan(6, 7)) == "linkacc",
                "join-link: session close pushes C1 38 02 disconnect request (GG-03)");
            Assert(await ClientReachesEofAsync(client, cancellation.Token).ConfigureAwait(false),
                "join-link: kicked client connection is closed (C1 20 30 → DropSession)");

            // 人数回到 0（脏检查下一拍）
            byte[] countZero = await fakeJoin.ReadFrameOfHeadAsync(0x20, cancellation.Token).ConfigureAwait(false);
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(countZero.AsSpan(4, 2)) == 0,
                "join-link: user count returns to 0 after the session closes");
        }

        // ---- ⑤ 重复登录本地关旧会话（原 sub_1403A25B0 中段）：同账号 3 连试 result=3 ⇒ 旧会话被断 ----
        await using (var first = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await LoginToInGameAsync(first, fakeJoin, fakeDs, "dupacc", cancellation.Token).ConfigureAwait(false);
            await using var second = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false);
            for (int attempt = 1; attempt <= JoinAuthProtocol.MaxLoginAttempts; attempt++)
            {
                await second.SendWireAsync(BuildClientLogin("dupacc", "pw"), cancellation.Token).ConfigureAwait(false);
                byte[] dup = await fakeJoin.ReadFrameOfHeadAsync(0x01, 120, cancellation.Token).ConfigureAwait(false);
                ushort dupIndex = BinaryPrimitives.ReadUInt16LittleEndian(dup.AsSpan(4, 2));
                await fakeJoin.SendLoginReplyAsync(dupIndex, 3, "dupacc", cancellation.Token).ConfigureAwait(false);
                byte[] dupReply = await ReadFrameAsync(
                    second.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);
                Assert(dupReply.Length == 5 && dupReply[4] == (attempt >= JoinAuthProtocol.MaxLoginAttempts ? 8 : 3),
                    $"join-link: duplicate-login reply attempt {attempt} code={dupReply[4]}");
            }

            Assert(await ClientReachesEofAsync(first, cancellation.Token).ConfigureAwait(false),
                "join-link: third duplicate-login reply closes the in-server session (native sub_1403A25B0 branch)");
            byte[] dupDisconnect = await fakeJoin.ReadFrameOfHeadAsync(0x02, 56, cancellation.Token).ConfigureAwait(false);
            Assert(JoinServerLinkProtocol.ReadFixedString(dupDisconnect.AsSpan(6, 11)) == "dupacc",
                "join-link: the closed session pushes its C1 38 02 as well");
        }

        // Three prior loopback connections have exhausted the unknown-IP allowance.
        async Task ExpectIpRejectedAsync()
        {
            using var blocked = new TcpClient();
            await blocked.ConnectAsync(IPAddress.Loopback, clientPort, cancellation.Token).ConfigureAwait(false);
            bool eof;
            try { eof = await blocked.GetStream().ReadAsync(new byte[1], cancellation.Token).ConfigureAwait(false) == 0; }
            catch (IOException) { eof = true; }
            Assert(eof, "IP control rejects before sending the server hello");
        }
        await ExpectIpRejectedAsync().ConfigureAwait(false);
        await fakeJoin.SendRawAsync(IpReplay("127.0.0.1"), cancellation.Token).ConfigureAwait(false);
        while (!host.JoinServerServerInfo.ContainsKey("127.0.0.1"))
        { await Task.Delay(10, cancellation.Token).ConfigureAwait(false); }
        await using (var known = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            // Ten harmless frames trigger the packet-rate ban and revoke IP verification.
            byte[] burst = Enumerable.Range(0, 10).SelectMany(_ => new byte[] { 0xC1, 3, 0 }).ToArray();
            await known.SendAsync(burst, cancellation.Token).ConfigureAwait(false);
            Assert(await ClientReachesEofAsync(known, cancellation.Token).ConfigureAwait(false),
                "packet-rate ban closes the verified client");
        }
        await ExpectIpRejectedAsync().ConfigureAwait(false);
        Console.WriteLine("IP CONTROL TCP PASSED: early JS0x50 survives startup, three attempts, fourth denied, JS0x50 permits, packet ban revokes");

        await host.DisposeAsync().ConfigureAwait(false);
        try { await hostTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: join link (★ 2026-10-25; 2026-11-06 D-42 收尾) — 注册后首拍人数上报(cur=0) → " +
            "登录([24..31]=55 登录即定身份) → 进服 + 人数变 1（0x40 扩展时序撤除，乱入 80B 无动作）→ " +
            "假 JS 推 C1 20 30 强踢 ⇒ 旧客户端被断 + GS 回 C1 38 02 下线请求 + 人数回 0；" +
            "重复登录第 3 拒后本地关同账号旧会话并同样回 C1 38 02。布局全部对照一手取证" +
            "（GS 发送原语 sub_1404DF4C0 调用点反查 × 原版分派器 sub_1403A22E0）。");
    }

    internal static async Task RunPacketRateCloseWithoutBanTestAsync()
    {
        using var log = new ServerLog(Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N")));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var config = new GameServerConfig
        {
            ServerPort = ReservePort(), UseControlIp = true,
            MaxPacketPerSecond = 2, MaxPacketPerSecondBannedSwitch = 0,
        };
        var gate = new ClientIpControl();
        gate.Verify("127.0.0.1");
        await using var listener = new ClientListener(config, log, new HeadCensus(), false, gate);
        Task listenerTask = listener.RunAsync(cancellation.Token);
        try
        {
            // Four connections exceed the unknown-IP quota, proving the non-ban
            // rate branch closes the session while preserving IP verification.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                await using var client = await ConnectClientAsync(config.ServerPort, cancellation.Token).ConfigureAwait(false);
                await client.SendAsync(new byte[] { 0xC1, 3, 0, 0xC1, 3, 0 }, cancellation.Token).ConfigureAwait(false);
                Assert(await ClientReachesEofAsync(client, cancellation.Token).ConfigureAwait(false),
                    "packet-rate switch0 closes every over-limit TCP connection");
            }
            Assert(listener.PacketRateStops == 4 && listener.PacketRateBans == 0,
                "switch0 retains verification across four connections and records only non-ban closes");
            Console.WriteLine("PACKET RATE NON-BAN TCP PASSED: four closes, IP remains verified");
        }
        finally
        {
            cancellation.Cancel();
            try { await listenerTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private static async Task LoginToInGameAsync(FakeClient client, FakeJoinLinkServer fakeJoin,
        FakeDataServer fakeDs, string account, CancellationToken cancellationToken)
        => await LoginToInGameAsync(client, fakeJoin, fakeDs, account, expectUserCount: true, cancellationToken);

    /// <summary>
    /// expectUserCount=false：跳过尾部的 0x20 期待 —— 进服路径的 <c>TickJoinUserCount</c> 是<b>脏检查</b>，
    /// 当 cur 与上一会话期相同（换服台架里源/失配会话交替）时这帧被正确吞掉，台架不能按固定时序等它。
    /// </summary>
    private static async Task LoginToInGameAsync(FakeClient client, FakeJoinLinkServer fakeJoin,
        FakeDataServer fakeDs, string account, bool expectUserCount, CancellationToken cancellationToken)
    {
        await client.SendWireAsync(BuildClientLogin(account, "pw"), cancellationToken).ConfigureAwait(false);
        byte[] login = await fakeJoin.ReadFrameOfHeadAsync(0x01, 120, cancellationToken).ConfigureAwait(false);
        ushort index = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(4, 2));
        await fakeJoin.SendLoginReplyAsync(index, JoinAuthProtocol.ResultSuccess, account, cancellationToken)
            .ConfigureAwait(false);
        await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellationToken).ConfigureAwait(false);

        byte[] selectClient = new byte[] { 0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 };
        await client.SendAsync(selectClient, cancellationToken).ConfigureAwait(false);
        // 假 DS 收件箱里可能滞留前一会话关闭产生的存档提交（DEVS 0x30）——
        // 只取 head==0x04 的选角请求，其余丢弃（共享 ReadDevsRequestAsync 不分头）。
        byte[] selReq;
        while (true)
        {
            selReq = await fakeDs.ReadDevsRequestAsync(cancellationToken).ConfigureAwait(false);
            if (selReq.Length > 8 && selReq[8] == 0x04) { break; }
        }
        await fakeDs.SendCharacterSelectAsync(selReq, cancellationToken).ConfigureAwait(false);
        await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellationToken)
            .ConfigureAwait(false);
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellationToken).ConfigureAwait(false);
        // 吞掉进服产生的链路帧（可选的 C1 0A 20），留给调用方按需断言。
        // ★ 2026-11-06：进世界 0x40（C1 12 40）已随 D-42 收尾撤除，不再有这帧可吞。
        if (expectUserCount)
        {
            _ = await fakeJoin.ReadFrameOfHeadAsync(0x20, cancellationToken).ConfigureAwait(false);
        }
    }

    private static byte[] JoinServerLinkProtocolForceLogoutFrame(ushort sessionIndex, string account)
    {
        var frame = new byte[32];
        frame[0] = 0xC1; frame[1] = 0x20; frame[2] = 0x30;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionIndex);
        Encoding.ASCII.GetBytes(account).CopyTo(frame.AsSpan(6));
        return frame;
    }

    private static async Task<bool> ClientReachesEofAsync(FakeClient client, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var buffer = new byte[64];
            int read = await client.Stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            return read == 0;
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            return true; // 连接被重置同样视为「已断」
        }
    }

    /// <summary>
    /// ★ 2026-10-25 换服轮（GG-04）端到端：真 TCP 假 JS 上验源服 0x03 → 指路帧 → 目标服 0xB1/01 →
    /// 0x04 → 接管（身份采纳 + LoggedIn + 角色列表）→ 0x02 身份栏带 AccountIndex，以及
    /// status=0 失败支的全零指路帧与无表时的 CHANGE 兜底。
    /// </summary>
    public static async Task RunJoinMoveTestAsync()
    {
        string logDirectory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        using var log = new ServerLog(logDirectory);

        var joinListener = new TcpListener(IPAddress.Loopback, 0);
        joinListener.Start(backlog: 1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0);
        dsListener.Start(backlog: 1);
        using var exDataServer = await FakeUpstreamAsync().ConfigureAwait(false);
        using var fakeJoin = new FakeJoinLinkServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var moveTargets = new Dictionary<ushort, (string Ip, ushort Port)> { [21] = ("10.9.8.7", 55901) };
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
            MoveTargetServers = moveTargets,
            MapServerRoutes = new Dictionary<ushort, ushort> { [1] = 21 },
            // 票据留空 = 宽松模式（原生静态 16B 未取证；台架走「不校验」支）
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        _ = await fakeJoin.ReadFrameOfHeadAsync(0x00, 58, cancellation.Token).ConfigureAwait(false);   // 注册
        _ = await fakeJoin.ReadFrameOfHeadAsync(0x20, cancellation.Token).ConfigureAwait(false);       // 首拍人数

        // ---- ① 源服：登录进服 → BeginMapServerMove → 假 JS 收 64B C1 40 03 ----
        // tick（16B 一次性票据）在方法域声明：③ 目标服 0xB1 帧在 ① 的 using 块外复用同一 stamp。
        byte[] tick = new byte[16];
        for (int i = 0; i < 16; i++) { tick[i] = (byte)(0xC0 + i); }

        await using (var source = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await LoginToInGameAsync(source, fakeJoin, fakeDs, "moveacc", cancellation.Token).ConfigureAwait(false);
            ClientSession? sourceSession = null;
            DateTime bindDeadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < bindDeadline)
            {
                sourceSession = host.ResolveSessionForLinkTest(GetSessionIndex(host, "moveacc"));
                if (sourceSession is { State: SessionState.InGame }) { break; }
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }

            Assert(sourceSession is { State: SessionState.InGame }, "join-move: source session is InGame");
            GameObject sourceObject = host.ResolveUserObject(sourceSession!)!;
            int sourceMap = sourceSession!.MapNumber;
            Assert(MapMoveEngine.MoveGate(sourceObject, 1) == MoveGateOutcome.Moved,
                "join-move: production Gate 1 routes map 1 to GS21");
            Assert(sourceSession.MapNumber == sourceMap && !sourceSession.CanActInGame()
                && !host.BeginMapServerMove(sourceSession, 21),
                "join-move: source map remains local and duplicate moves/actions freeze while JS is pending");

            byte[] move = await fakeJoin.ReadFrameOfHeadAsync(0x03, 64, cancellation.Token).ConfigureAwait(false);
            ushort moveIndex = BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(4, 2));
            Assert(move.Length == 64
                && JoinServerLinkProtocol.ReadFixedString(move.AsSpan(6, 11)) == "moveacc"
                && BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(44, 2)) == 20
                && BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(46, 2)) == 21,
                "join-move: C1 40 03 layout (account/source 20/target 21)");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(move.AsSpan(48)) == 1
                && move[50] is >= 107 and <= 110 && move[51] == 247,
                "join-move: destination map and gate landing coordinates go to JS");

            // ---- ② 假 JS 回 72B status=1 → 源服回客户端 40B C3 28 90 01 指路帧 ----
            var moveReply = new byte[72];
            moveReply[0] = 0xC1; moveReply[1] = 0x48; moveReply[2] = 0x03;
            BinaryPrimitives.WriteUInt16LittleEndian(moveReply.AsSpan(4, 2), moveIndex);
            Encoding.ASCII.GetBytes("moveacc").CopyTo(moveReply.AsSpan(6));
            moveReply[43] = 1;
            BinaryPrimitives.WriteUInt64LittleEndian(moveReply.AsSpan(44, 8), 21UL << 16);   // 回显 qword：目标服码在 [46..47]
            tick.CopyTo(moveReply.AsSpan(52, 16));
            await fakeJoin.SendRawAsync(moveReply, cancellation.Token).ConfigureAwait(false);

            byte[] redirect = await ReadExactAsync(source.Stream, 40, cancellation.Token).ConfigureAwait(false);
            Assert(redirect[0] == 0xC3 && redirect[1] == 0x28 && redirect[2] == 0x90 && redirect[3] == 0x01
                && Encoding.ASCII.GetString(redirect.AsSpan(4, 8)) == "10.9.8.7"
                && BinaryPrimitives.ReadUInt16LittleEndian(redirect.AsSpan(20, 2)) == 55901
                && BinaryPrimitives.ReadUInt16LittleEndian(redirect.AsSpan(22, 2)) == 21
                && redirect.AsSpan(24, 16).SequenceEqual(tick),
                "join-move: source server forwards C3 28 90 01 with ip/port/code/tick from MoveTargetServers");
            Assert(host.ResolveSessionForLinkTest(moveIndex) is { MapMoveDeparting: true },
                "join-move: source session flagged MapMoveDeparting");
        }

        // 源客户端断开 → 拆除路径发 0x02（身份未采纳 ⇒ [0x18]=0）
        byte[] sourceDisconnect = await fakeJoin.ReadFrameOfHeadAsync(0x02, 56, cancellation.Token).ConfigureAwait(false);
        Assert(JoinServerLinkProtocol.ReadFixedString(sourceDisconnect.AsSpan(6, 11)) == "moveacc"
            && BinaryPrimitives.ReadUInt64LittleEndian(sourceDisconnect.AsSpan(0x18, 8)) == 0,
            "join-move: departing source pushes C1 38 02 with identity 0 (not yet adopted)");

        // ---- ③ 目标服：新客户端直发内码 0xB1/01（wire 0x96）→ 假 JS 收 48B C1 30 04 ----
        await using (var target = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            var auth = new byte[69];
            auth[0] = 0xC1; auth[1] = 0x45; auth[2] = 0xB1; auth[3] = 0x01;
            var accountField = new byte[11];
            Encoding.ASCII.GetBytes("moveacc").CopyTo(accountField, 0);
            byte[] xorKey = [0xFC, 0xCF, 0xAB];
            for (int i = 0; i < 11; i++) { auth[4 + i] = (byte)(accountField[i] ^ xorKey[i % 3]); }
            Encoding.ASCII.GetBytes("moveaccECHO").CopyTo(auth.AsSpan(0x10));
            auth.AsSpan(0x1C, 16).CopyTo(tick);          // 源服指路帧里带来的 16B stamp
            auth.AsSpan(0x30, 21).Fill(0xEE);            // 票据区（配置空 ⇒ 不校验）
            await target.SendAsync(auth, cancellation.Token).ConfigureAwait(false);

            byte[] reconnect = await fakeJoin.ReadFrameOfHeadAsync(0x04, 48, cancellation.Token).ConfigureAwait(false);
            ushort targetIndex = BinaryPrimitives.ReadUInt16LittleEndian(reconnect.AsSpan(4, 2));
            Assert(JoinServerLinkProtocol.ReadFixedString(reconnect.AsSpan(6, 11)) == "moveacc",
                $"join-move: C1 30 04 plaintext account (got '{JoinServerLinkProtocol.ReadFixedString(reconnect.AsSpan(6, 11))}')");
            Assert(Encoding.ASCII.GetString(reconnect.AsSpan(0x11, 7)) == "moveacc" && reconnect[0x11 + 7] == (byte)'E',
                "join-move: C1 30 04 raw echo window");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(reconnect.AsSpan(0x1C, 2)) == 20,
                $"join-move: C1 30 04 source server code (got {BinaryPrimitives.ReadUInt16LittleEndian(reconnect.AsSpan(0x1C, 2))})");
            Assert(reconnect.AsSpan(0x20, 16).SequenceEqual(tick),
                "join-move: C1 30 04 stamp passthrough");

            // ---- ④ 假 JS 回 88B result=1 + AccountIndex=77 → 接管 ----
            var rcReply = new byte[88];
            rcReply[0] = 0xC1; rcReply[1] = 0x58; rcReply[2] = 0x04;
            BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(4, 2), targetIndex);
            Encoding.ASCII.GetBytes("moveacc").CopyTo(rcReply.AsSpan(6));
            Encoding.ASCII.GetBytes("Hero").CopyTo(rcReply.AsSpan(32));
            rcReply[42] = 1; rcReply[43] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(44, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(rcReply.AsSpan(46, 2), 3);
            rcReply[48] = 24; rcReply[49] = 25;
            BinaryPrimitives.WriteUInt64LittleEndian(rcReply.AsSpan(80, 8), 77UL);
            await fakeJoin.SendRawAsync(rcReply, cancellation.Token).ConfigureAwait(false);

            byte[] takeover = await ReadExactAsync(target.Stream, 5, cancellation.Token).ConfigureAwait(false);
            Assert(takeover is [0xC1, 0x05, 0x90, 0x00, 0x01],
                "join-move: take-over accepted → client gets C1 05 90 00 01");

            ClientSession? taken = null;
            DateTime takeoverDeadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < takeoverDeadline)
            {
                taken = host.ResolveSessionForLinkTest(targetIndex);
                if (taken is { State: SessionState.LoggedIn, JoinAccountIndex: 77 }) { break; }
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }

            Assert(taken is { State: SessionState.LoggedIn, JoinAccountIndex: 77, AccountId: "moveacc" },
                "join-move: session takes over (LoggedIn + AccountIndex 77 from reply [80..87])");

            // 接管后触发角色列表（原 FUN_14034cea0 → DS）
            byte[] listRequest;
            do { listRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false); }
            while (listRequest[8] != 1);
            Assert(listRequest.Length > 8, "join-move: character-list request reaches the DataServer after take-over");
            await fakeDs.SendCharacterListAsync(listRequest, cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(target.Stream, CharacterListProtocol.CgReplyHeaderLength + CharacterListProtocol.CgRecordLength,
                cancellation.Token).ConfigureAwait(false);
            // ★ G-51：列表回包后还有 34B 公告 + 964B 配置表；不消费会把下面的选角回帧读错位。
            await DrainCharacterListCompanionsAsync(target.Stream, cancellation.Token).ConfigureAwait(false);
            await target.SendAsync(new byte[] { 0xC1, 12, 0xF3, 3, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0 },
                cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest;
            do { selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false); }
            while (selectRequest[8] != 4);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
            await ReadExactAsync(target.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(target.Stream, cancellation.Token).ConfigureAwait(false);
            Assert(taken!.MapNumber == 3 && taken.Attributes!.PositionX == 24 && taken.Attributes.PositionY == 25
                && taken.MapMoveArrival is null, "join-move: selected character consumes JS destination, overriding stale DS source position");

            // ---- ⑤ 接管会话关闭 → 0x02 身份栏 = 77（GG-04 联动：obj+8 已采纳）----
        }

        byte[] takenDisconnect = await fakeJoin.ReadFrameOfHeadAsync(0x02, 56, cancellation.Token).ConfigureAwait(false);
        Assert(JoinServerLinkProtocol.ReadFixedString(takenDisconnect.AsSpan(6, 11)) == "moveacc"
            && BinaryPrimitives.ReadUInt64LittleEndian(takenDisconnect.AsSpan(0x18, 8)) == 77,
            "join-move: taken-over session pushes C1 38 02 with identity 77 (AccountIndex adopted)");

        // ---- ⑥ 失败支：status=0 → 全零指路帧；status=1 但目标服无表 → CHANGE + 全零指路帧 ----
        await using (var failClient = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await LoginToInGameAsync(failClient, fakeJoin, fakeDs, "failacc", expectUserCount: false, cancellation.Token)
                .ConfigureAwait(false);
            ClientSession? failSession = null;
            DateTime bindDeadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < bindDeadline)
            {
                failSession = host.ResolveSessionForLinkTest(GetSessionIndex(host, "failacc"));
                if (failSession is { State: SessionState.InGame }) { break; }
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            }

            Assert(failSession is { State: SessionState.InGame }, "join-move: fail-branch session InGame");

            // status=0
            Assert(host.BeginMapServerMove(failSession!, 21), "join-move: fail branch move sent");
            byte[] failMove = await fakeJoin.ReadFrameOfHeadAsync(0x03, 64, cancellation.Token).ConfigureAwait(false);
            ushort failIndex = BinaryPrimitives.ReadUInt16LittleEndian(failMove.AsSpan(4, 2));
            await fakeJoin.SendRawAsync(BuildMoveReplyFrame(failIndex, "failacc", 0, 21), cancellation.Token)
                .ConfigureAwait(false);
            byte[] zeroed = await ReadExactAsync(failClient.Stream, 40, cancellation.Token).ConfigureAwait(false);
            Assert(zeroed[0] == 0xC3 && zeroed[2] == 0x90 && zeroed.AsSpan(4).ToArray().All(b => b == 0),
                "join-move: status 0 → zeroed C3 28 90 01 redirect");

            // status=1 但目标服不在表（服码 99）
            Assert(host.BeginMapServerMove(failSession!, 99), "join-move: untabled move sent");
            byte[] untabled = await fakeJoin.ReadFrameOfHeadAsync(0x03, 64, cancellation.Token).ConfigureAwait(false);
            ushort untabledIndex = BinaryPrimitives.ReadUInt16LittleEndian(untabled.AsSpan(4, 2));
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(untabled.AsSpan(46, 2)) == 99,
                "join-move: untabled move carries target 99");
            await fakeJoin.SendRawAsync(BuildMoveReplyFrame(untabledIndex, "failacc", 1, 99), cancellation.Token)
                .ConfigureAwait(false);
            byte[] change = await fakeJoin.ReadFrameOfHeadAsync(0x10, 18, cancellation.Token).ConfigureAwait(false);
            Assert(change.Length == 18 && JoinServerLinkProtocol.ReadFixedString(change.AsSpan(6, 11)) == "failacc",
                "join-move: untabled target → C1 12 10 CHANGE fallback");
            byte[] zeroedTwo = await ReadExactAsync(failClient.Stream, 40, cancellation.Token).ConfigureAwait(false);
            Assert(zeroedTwo.AsSpan(4).ToArray().All(b => b == 0),
                "join-move: untabled target → zeroed redirect after CHANGE");
        }

        await host.DisposeAsync().ConfigureAwait(false);
        try { await hostTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: join move (★ 2026-10-25 GG-04) — 源服 C1 40 03 → C3 28 90 01 指路帧(IP/port/服码/16B tick) → " +
            "目标服内码 0xB1/01(wire 0x96) → C1 30 04(明文账号+回显+stamp 原样) → 88B 应答接管(身份 [80..87]→AccountIndex、" +
            "LoggedIn、角色列表) → 0x02 身份栏随采纳值;status=0 全零指路帧、无表目标走 C1 12 10 CHANGE 兜底。" +
            "布局对照 sub_1403A3870/sub_14041CC00/sub_1403A2B10/sub_1403A2F40 逐字节取证。");
    }

    /// <summary>按账号找活跃会话号（源服/接管共用；进服后账号即绑定）。</summary>
    private static int GetSessionIndex(GameServerHost host, string account)
    {
        foreach (int id in host.SessionIdsForLinkTest())
        {
            ClientSession? session = host.ResolveSessionForLinkTest(id);
            if (session is { IsClosing: false } && session.AccountId == account)
            {
                return id;
            }
        }

        return -1;
    }

    private static byte[] BuildMoveReplyFrame(ushort sessionIndex, string account, byte status, ushort targetServerCode)
    {
        var reply = new byte[72];
        reply[0] = 0xC1; reply[1] = 0x48; reply[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(4, 2), sessionIndex);
        Encoding.ASCII.GetBytes(account).CopyTo(reply.AsSpan(6));
        reply[43] = status;
        // [44..51] = 请求 +44 qword 的回显：目标服码在请求里落在 [46..47] ⇒ 左移 16 位。
        BinaryPrimitives.WriteUInt64LittleEndian(reply.AsSpan(44, 8), (ulong)targetServerCode << 16);
        return reply;
    }

    /// <summary>
    /// 假 JoinServer（链路版）：**顺序**读 C1 帧（与 FakeAuthJoinServer 的标记扫描不同 ——
    /// 本测试要按到达顺序断言每一帧，不能跳读），并可回推任意原始帧。
    /// </summary>
    private sealed class FakeJoinLinkServer : IDisposable
    {
        private readonly TcpListener _listener;
        private TcpClient? _client;

        public FakeJoinLinkServer(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptLoopAsync()
        {
            try
            {
                _client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _client.NoDelay = true;
                await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        /// <summary>读一帧完整 C1（[1] 为长度）；流里前面若有别的头，先原样读出（调用方按需断言）。</summary>
        public async Task<byte[]> ReadFrameAsync(CancellationToken cancellationToken)
        {
            NetworkStream stream = await WaitForStreamAsync(cancellationToken).ConfigureAwait(false);
            int first = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            if (first != 0xC1)
            {
                throw new IOException($"expected C1 frame head, got 0x{first:X2}");
            }

            int length = await ReadByteAsync(stream, cancellationToken).ConfigureAwait(false);
            var frame = new byte[length];
            frame[0] = 0xC1;
            frame[1] = (byte)length;
            await ReadExactToAsync(stream, frame, 2, length - 2, cancellationToken).ConfigureAwait(false);
            return frame;
        }

        /// <summary>读「长度 = size 且 [2] = head」的帧；路上经过的其它链路帧原样跳读并丢弃（带日志计数）。</summary>
        public async Task<byte[]> ReadFrameOfHeadAsync(byte head, CancellationToken cancellationToken)
            => await ReadFrameOfHeadAsync(head, 0, cancellationToken).ConfigureAwait(false);

        public async Task<byte[]> ReadFrameOfHeadAsync(byte head, int expectedSize, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            while (true)
            {
                byte[] frame = await ReadFrameAsync(timeout.Token).ConfigureAwait(false);
                if (frame[2] == head && (expectedSize == 0 || frame.Length == expectedSize))
                {
                    return frame;
                }
            }
        }

        public async Task SendLoginReplyAsync(ushort clientIndex, byte result, string account,
            CancellationToken cancellationToken, long accountIndex = 0)
        {
            var reply = new byte[JoinAuthProtocol.JoinReplyLength];
            reply[0] = 0xC1;
            reply[1] = JoinAuthProtocol.JoinReplySizeByte;
            reply[2] = JoinAuthProtocol.JoinHead;
            BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(JoinAuthProtocol.JoinReplySessionOffset, 2), clientIndex);
            Encoding.ASCII.GetBytes(account).CopyTo(reply.AsSpan(JoinAuthProtocol.JoinReplyAccountOffset));
            reply[JoinAuthProtocol.JoinReplyResultOffset] = result;
            if (accountIndex > 0)
            {
                // ★ 2026-11-05 取证后补 25 语义轮：原生登录应答成功支在 [24..31] 写 AccountIndex
                //   （JS 侧 BuildLoginResponse 同位），GS 按 obj+8 ← a1+24 同位消费。
                BinaryPrimitives.WriteInt64LittleEndian(reply.AsSpan(24, 8), accountIndex);
            }
            await SendRawAsync(reply, cancellationToken).ConfigureAwait(false);
        }

        public async Task SendRawAsync(byte[] frame, CancellationToken cancellationToken)
        {
            NetworkStream stream = await WaitForStreamAsync(cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }

        private async Task<NetworkStream> WaitForStreamAsync(CancellationToken cancellationToken)
        {
            for (int i = 0; i < 400 && (_client is null || !_client.Connected); i++)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }

            return _client?.GetStream() ?? throw new InvalidOperationException("GameServer never connected to the fake JoinServer");
        }

        private static async Task<int> ReadByteAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            var buffer = new byte[1];
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            return read == 0 ? throw new IOException("fake JoinServer stream closed") : buffer[0];
        }

        private static async Task ReadExactToAsync(NetworkStream stream, byte[] target, int offset, int count,
            CancellationToken cancellationToken)
        {
            int position = 0;
            while (position < count)
            {
                int read = await stream.ReadAsync(target.AsMemory(offset + position, count - position), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0) { throw new IOException("fake JoinServer stream closed mid-frame"); }
                position += read;
            }
        }

        public void Dispose()
        {
            _client?.Dispose();
            _listener.Stop();
        }
    }
}

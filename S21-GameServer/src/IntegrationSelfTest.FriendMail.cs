using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Exercises the native D130 pre-forward balance/size gates and D460 result/fee path
    /// over client TCP plus a fake EXDS TCP peer. It also checks the derived 22-byte money
    /// notification follows the 8-byte mail result and mirrors the session attribute value.
    /// </summary>
    internal static async Task RunFriendMailCurrencyTestAsync()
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
        using var fakeEx = new FakeFriendMailExDataServer(exListener);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

        int clientPort = ReservePort();
        var config = new GameServerConfig
        {
            ServerName = "FriendMailCurrencyGS",
            ServerCode = 20,
            ServerPort = clientPort,
            DataServerAddress = "127.0.0.1",
            DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1",
            JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1",
            EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions
        {
            RegisterWithUpstreams = true,
            ReconnectDelayMs = 200,
            UseTransportCipher = false,
        };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] joinRequest = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinRequest.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            byte[] selectClient =
            [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token, money: 999).ConfigureAwait(false);
            byte[] selectHead = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectHead[0] == 0xC3, "friend mail: character select produces the normal C3 reply");
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                .ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            ClientSession session = GetLiveClientSession(host, clientIndex);
            GameObject hero = host.ResolveUserObject(session)
                ?? throw new InvalidOperationException("friend mail: selected Hero has no live GameObject");
            AssertMoneyMirror(session, hero, 999, "select seed");

            // D130 balance gate precedes the size gate and EXDS forwarding. A following
            // adequately funded request with a distinct echo proves no low-balance frame
            // was left in the asynchronous upstream capture queue.
            byte[] underfunded = BuildClientMailRequest(0x11223344, "FIRST", bodyLength: 0);
            await client.SendAsync(underfunded, cancellation.Token).ConfigureAwait(false);
            byte[] underfundedReply = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(underfundedReply.AsSpan().SequenceEqual(FriendProtocol.BuildMailResult(7, 0x11223344)),
                "friend mail: balance 999 produces local D460 result 7 with request echo");

            SetMoney(hero, 1000);
            byte[] oversize = BuildClientMailRequest(0x22334455, "OVERSIZE", bodyLength: 1001, includeBody: false);
            await client.SendAsync(oversize, cancellation.Token).ConfigureAwait(false);
            byte[] oversizeReply = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(oversizeReply.AsSpan().SequenceEqual(FriendProtocol.BuildMailResult(0, 0x22334455)),
                "friend mail: funded declared body length 1001 produces local D130 result 0");

            byte[] forwarded = BuildClientMailRequest(0x33445566, "REAL", bodyLength: 0);
            await client.SendAsync(forwarded, cancellation.Token).ConfigureAwait(false);
            byte[] forwardedTunnel = await fakeEx.WaitMailFrameAsync(cancellation.Token).ConfigureAwait(false);
            byte[] expectedTunnel = FriendProtocol.WrapForExDataServer(
                FriendProtocol.BuildMailSend(clientIndex, "Hero", forwarded, 0))!;
            Assert(forwardedTunnel.AsSpan().SequenceEqual(expectedTunnel),
                "friend mail: only the later funded request reaches EXDS and its C2 bytes stay unchanged");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(forwardedTunnel.AsSpan(9, 4)) == 0x33445566
                && Encoding.ASCII.GetString(forwardedTunnel, 23, 4) == "REAL",
                "friend mail: the surviving EXDS request carries the later echo and recipient");

            await fakeEx.SendReplyAsync(
                BuildMailResultEnvelope(clientIndex, "Hero", result: 0, echo: 0x33445566), cancellation.Token)
                .ConfigureAwait(false);
            byte[] failedResult = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(failedResult.AsSpan().SequenceEqual(FriendProtocol.BuildMailResult(0, 0x33445566)),
                "friend mail: EXDS result 0 reaches client unchanged");
            AssertMoneyMirror(session, hero, 1000, "EXDS failure");
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "failed mail has no money notification")
                .ConfigureAwait(false);

            // Exactly 1000 pays down to zero. The result and notification are intentionally
            // read as a pair: seeing them in this order verifies SendToClientInOrder.
            byte[] exactFee = BuildClientMailRequest(0x44556677, "EXACT", bodyLength: 0);
            await client.SendAsync(exactFee, cancellation.Token).ConfigureAwait(false);
            byte[] exactFeeTunnel = await fakeEx.WaitMailFrameAsync(cancellation.Token).ConfigureAwait(false);
            Assert(exactFeeTunnel.AsSpan().SequenceEqual(FriendProtocol.WrapForExDataServer(
                    FriendProtocol.BuildMailSend(clientIndex, "Hero", exactFee, 0))!),
                "friend mail: exact-fee request preserves its original upstream bytes");
            await fakeEx.SendReplyAsync(
                BuildMailResultEnvelope(clientIndex, "Hero", result: 1, echo: 0x44556677), cancellation.Token)
                .ConfigureAwait(false);
            byte[] exactResult = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            byte[] exactMoney = await ReadExactAsync(client.Stream, QuestProtocol.MoneyUpdateFrameLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(exactResult.AsSpan().SequenceEqual(FriendProtocol.BuildMailResult(1, 0x44556677))
                && exactMoney.AsSpan().SequenceEqual(QuestProtocol.BuildMoneyUpdateFrame(0)),
                "friend mail: successful exact-fee send emits C1 result before 22B zero-balance refresh");
            AssertMoneyMirror(session, hero, 0, "exact fee");

            SetMoney(hero, 2500);
            byte[] normalFee = BuildClientMailRequest(0x55667788, "NORMAL", bodyLength: 0);
            await client.SendAsync(normalFee, cancellation.Token).ConfigureAwait(false);
            byte[] normalFeeTunnel = await fakeEx.WaitMailFrameAsync(cancellation.Token).ConfigureAwait(false);
            Assert(normalFeeTunnel.AsSpan().SequenceEqual(FriendProtocol.WrapForExDataServer(
                    FriendProtocol.BuildMailSend(clientIndex, "Hero", normalFee, 0))!),
                "friend mail: funded request at 2500 preserves its original upstream bytes");
            await fakeEx.SendReplyAsync(
                BuildMailResultEnvelope(clientIndex, "Hero", result: 1, echo: 0x55667788), cancellation.Token)
                .ConfigureAwait(false);
            byte[] normalResult = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            byte[] normalMoney = await ReadExactAsync(client.Stream, QuestProtocol.MoneyUpdateFrameLength, cancellation.Token)
                .ConfigureAwait(false);
            Assert(normalResult.AsSpan().SequenceEqual(FriendProtocol.BuildMailResult(1, 0x55667788))
                && normalMoney.AsSpan().SequenceEqual(QuestProtocol.BuildMoneyUpdateFrame(1500)),
                "friend mail: 2500 balance pays 1000 and emits ordered 1500 refresh");
            AssertMoneyMirror(session, hero, 1500, "normal fee");

            // Wrong-name 0x70 is rejected by FriendReplyProtocol before the fee branch.
            byte[] wrongName = BuildClientMailRequest(0x66778899, "WRONG", bodyLength: 0);
            await client.SendAsync(wrongName, cancellation.Token).ConfigureAwait(false);
            _ = await fakeEx.WaitMailFrameAsync(cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendReplyAsync(
                BuildMailResultEnvelope(clientIndex, "OTHER", result: 1, echo: 0x66778899), cancellation.Token)
                .ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "wrong-name mail result is rejected")
                .ConfigureAwait(false);
            AssertMoneyMirror(session, hero, 1500, "wrong-name reply");

            // Native JoinServer's "webzen\0" result is log-only even with Result=1.
            byte[] webzen = BuildClientMailRequest(0x778899AA, "WEBZEN", bodyLength: 0);
            await client.SendAsync(webzen, cancellation.Token).ConfigureAwait(false);
            _ = await fakeEx.WaitMailFrameAsync(cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendReplyAsync(
                BuildWebzenMailResultEnvelope(clientIndex, result: 1, echo: 0x778899AA), cancellation.Token)
                .ConfigureAwait(false);
            await AssertNoClientBytesAsync(client.Stream, cancellation.Token, "webzen mail result is log-only")
                .ConfigureAwait(false);
            AssertMoneyMirror(session, hero, 1500, "webzen result");
        }

        cancellation.Cancel();
        await hostTask.ConfigureAwait(false);
        Console.WriteLine(
            "INTEGRATION-TEST PASSED: friend mail balance/size rejection, D460 result routing, ordered currency frames, and session-money mirror.");
    }

    private static byte[] BuildClientMailRequest(uint echo, string recipient, int bodyLength, bool includeBody = true)
    {
        int carriedBodyLength = includeBody ? bodyLength : 0;
        byte[] packet = new byte[54 + carriedBodyLength];
        packet[0] = 0xC1;
        packet[1] = checked((byte)packet.Length);
        packet[2] = FriendProtocol.CgFriendMailSend;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        FriendProtocol.WriteName(packet.AsSpan(8, FriendProtocol.NameLength), recipient);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(52, 2), checked((ushort)bodyLength));
        for (int i = 0; i < carriedBodyLength; i++)
        {
            packet[54 + i] = (byte)(0xA0 + i);
        }

        return packet;
    }

    private static byte[] BuildMailResultEnvelope(ushort slot, string name, byte result, uint echo)
    {
        byte[] inner = new byte[24];
        inner[0] = 0xC1;
        inner[1] = 24;
        inner[2] = FriendProtocol.SubFriendMailSend;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        FriendProtocol.WriteName(inner.AsSpan(6, FriendProtocol.NameLength), name);
        inner[16] = result;
        BinaryPrimitives.WriteUInt32LittleEndian(inner.AsSpan(20, 4), echo);
        return WrapFriendReply(inner);
    }

    private static byte[] BuildWebzenMailResultEnvelope(ushort slot, byte result, uint echo)
    {
        byte[] inner = new byte[24];
        inner[0] = 0xC1;
        inner[1] = 24;
        inner[2] = FriendProtocol.SubFriendMailSend;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        Encoding.ASCII.GetBytes("webzen\0").CopyTo(inner, 6);
        inner[16] = result;
        BinaryPrimitives.WriteUInt32LittleEndian(inner.AsSpan(20, 4), echo);
        return WrapFriendReply(inner);
    }

    private static ClientSession GetLiveClientSession(GameServerHost host, ushort slot)
    {
        // IntegrationSelfTest intentionally uses the production GameServerHost + ClientListener.
        // Reflection is limited to retrieving the already accepted session so the test can
        // directly assert Attributes.Money, which has no external wire read API.
        FieldInfo listenerField = typeof(GameServerHost).GetField("_clientListener", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("GameServerHost._clientListener field not found");
        ClientListener listener = listenerField.GetValue(host) as ClientListener
            ?? throw new InvalidOperationException("GameServerHost has no active ClientListener");
        return listener.TryGetSession(slot, out ClientSession? session) && session is not null
            ? session
            : throw new InvalidOperationException($"GameServerHost has no live session at slot {slot}");
    }

    private static void SetMoney(GameObject user, long money)
    {
        Assert(user.TrySet("Money", money), $"friend mail: set test Money={money} through production GameObject mapping");
    }

    private static void AssertMoneyMirror(ClientSession session, GameObject user, long expected, string context)
    {
        Assert(session.Money == expected, $"friend mail: session Money={expected} ({context})");
        Assert(session.Attributes?.Money == expected, $"friend mail: CharacterAttributes Money={expected} ({context})");
        Assert(user.TryGet("Money", out object? value) && Convert.ToInt64(value) == expected,
            $"friend mail: live GameObject Money={expected} ({context})");
    }

    private static async Task AssertNoClientBytesAsync(
        NetworkStream stream,
        CancellationToken cancellationToken,
        string message)
    {
        // Do not cancel a pending NetworkStream.ReadAsync merely to prove silence: on some
        // socket providers that cancellation tears down the connected TcpClient. Give the
        // production reply path a bounded scheduling window, then inspect.
        //
        // ★ 断言对象是「没有对本请求的应答」，**不是**「链路上没有字节」。默认装载全部 map 后，
        //   GroundTick 视口会向在游戏的客户端发**服务器主动**帧，它们与邮件应答无关 ⇒ 按
        //   「帧头族 + 子码」逐个吞掉，其余任何帧仍判失败：
        //     C2 0x12 玩家出现 · C2 0x13 怪物出现 · C2 0x20 地面物品详情
        //     C1 0x14 视口移除/销毁 —— Viewport.BuildRemovalFrame（4 + 2×count）
        //   C1 0x14 与本用例的邮件/货币应答族无碰撞：同形的 SkillAttackProtocol.BuildSkillActionError()
        //   只登记、运行时不发（其发射点未取证）。
        await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        while (stream.DataAvailable)
        {
            byte[] head = await ReadExactAsync(stream, 3, cancellationToken).ConfigureAwait(false);
            bool isC2 = head[0] == 0xC2;
            int length = isC2 ? (head[1] << 8) | head[2] : head[1];
            if (head[0] is not (0xC1 or 0xC2) || length < 3)
            {
                Assert(false, $"{message}: unexpected client bytes are queued: {Convert.ToHexString(head)}");
            }

            byte[] body = await ReadExactAsync(stream, length - 3, cancellationToken).ConfigureAwait(false);
            int code = isC2 ? (body.Length > 0 ? body[0] : -1) : head[2];
            bool periodicViewportPush = isC2 ? code is 0x12 or 0x13 or 0x20 : code == 0x14;
            if (!periodicViewportPush)
            {
                Assert(false, $"{message}: unexpected client {(isC2 ? "C2" : "C1")} frame code 0x{code:X2}");
            }
        }
    }

    private sealed class FakeFriendMailExDataServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly ConcurrentQueue<byte[]> _mailFrames = new();
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private readonly TaskCompletionSource<NetworkStream> _connected =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeFriendMailExDataServer(TcpListener listener) => _listener = listener;

        public int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async Task AcceptLoopAsync()
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();
                _connected.TrySetResult(stream);
                while (true)
                {
                    byte[]? frame = await ReadUpstreamFrameOrEofAsync(stream).ConfigureAwait(false);
                    if (frame is null)
                    {
                        return;
                    }

                    if (frame[0] == 0xC1 && frame[1] == 0x3A && frame.Length >= 3 && frame[2] == 0)
                    {
                        continue; // GS registration frame, not a friend/mail request.
                    }

                    // ★ 2026-10-26：进游戏时 GS 必发一帧 44B 0x70 presence（上游注册应答后可能补 0x72）；
                    //   它是 EXDS 上行的**控制帧**，不是邮件业务帧 —— 本台架只收业务帧，
                    //   因此与 roster 台架同口径跳过（presence 本身的逐字节断言在新用例
                    //   IntegrationSelfTest.ExPartyMatching.cs 里做）。
                    byte presenceHead = frame.Length > 2 ? frame[2] : (byte)0;
                    if (frame.Length is 44 or 28 && presenceHead is 0x70 or 0x71 or 0x72)
                    {
                        continue;
                    }

                    _mailFrames.Enqueue(frame);
                }
            }
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
            {
            }
        }

        public async Task<byte[]> WaitMailFrameAsync(CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            while (true)
            {
                if (_mailFrames.TryDequeue(out byte[]? frame))
                {
                    return frame;
                }

                await Task.Delay(10, timeout.Token).ConfigureAwait(false);
            }
        }

        public async Task SendReplyAsync(byte[] frame, CancellationToken cancellationToken)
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

        private static async Task<byte[]?> ReadUpstreamFrameOrEofAsync(NetworkStream stream)
        {
            byte[] header = new byte[3];
            if (!await ReadExactOrEofAsync(stream, header, 0, header.Length).ConfigureAwait(false))
            {
                return null;
            }

            int total = header[0] switch
            {
                0xC1 or 0xC3 => header[1],
                0xC2 or 0xC4 => BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1, 2)),
                _ => 0,
            };
            if (total < header.Length || total > 0x8000)
            {
                throw new IOException($"Invalid fake EXDS frame length {total}");
            }

            byte[] frame = new byte[total];
            header.CopyTo(frame, 0);
            if (!await ReadExactOrEofAsync(stream, frame, header.Length, total - header.Length).ConfigureAwait(false))
            {
                return null;
            }

            return frame;
        }

        private static async Task<bool> ReadExactOrEofAsync(Stream stream, byte[] buffer, int offset, int count)
        {
            int filled = 0;
            while (filled < count)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(offset + filled, count - filled)).ConfigureAwait(false);
                if (read == 0)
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
}

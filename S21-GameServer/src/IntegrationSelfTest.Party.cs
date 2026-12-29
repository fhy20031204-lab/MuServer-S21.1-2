using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunPartyLifecycleTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        var exListener = new TcpListener(IPAddress.Loopback, 0); exListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = new FakeExDataServerCapture(exListener);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());

        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
        };
        var options = new GameOptions { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        FakeClient? leaderClient = null;
        FakeClient? memberClient = null;
        int partyNumber = -1;
        GameObjectPartyTable.Clear();
        try
        {
            await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
            leaderClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort leaderIndex, ClientSession currentLeaderSession) = await LoginAndSelectAsync(
                host, leaderClient, "party_lead", "PLeader", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            memberClient = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (ushort memberIndex, ClientSession currentMemberSession) = await LoginAndSelectAsync(
                host, memberClient, "party_mem", "PMember", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
            Assert(leaderIndex != memberIndex, "party lifecycle: two live TCP clients occupy distinct session slots");

            byte[] invite =
            [
                0xC1, 0x06, TradePartyProtocol.CgPartyRequest,
                (byte)(memberIndex >> 8), (byte)memberIndex, 0,
            ];
            await leaderClient.SendAsync(invite, cancellation.Token).ConfigureAwait(false);
            byte[] prompt = await ReadFrameAsync(memberClient.Stream, 5, cancellation.Token).ConfigureAwait(false);
            Assert(prompt.Length == 5 && prompt[0] == 0xC1 && prompt[1] == 5
                && prompt[2] == TradePartyProtocol.CgPartyRequest
                && BinaryPrimitives.ReadUInt16BigEndian(prompt.AsSpan(3, 2)) == leaderIndex,
                "party lifecycle: invite over real wire reaches target as the native five-byte 0x40 prompt");

            byte[] reject =
            [
                0xC1, 0x07, TradePartyProtocol.CgPartyRequestResult, 0,
                (byte)(leaderIndex >> 8), (byte)leaderIndex, 0,
            ];
            await memberClient.SendAsync(reject, cancellation.Token).ConfigureAwait(false);
            byte[] rejection = await ReadExactAsync(
                leaderClient.Stream, TradePartyProtocol.PartyResultLength, cancellation.Token).ConfigureAwait(false);
            Assert(rejection.AsSpan().SequenceEqual(TradePartyProtocol.BuildPartyResult(1)),
                "party lifecycle: native rejection result 1 is returned to inviter");

            await leaderClient.SendAsync(invite, cancellation.Token).ConfigureAwait(false);
            byte[] secondPrompt = await ReadFrameAsync(memberClient.Stream, 5, cancellation.Token).ConfigureAwait(false);
            Assert(secondPrompt.Length == 5 && secondPrompt[2] == TradePartyProtocol.CgPartyRequest,
                "party lifecycle: rejection does not queue a result frame to the target before a later invite");

            byte[] accept =
            [
                0xC1, 0x07, TradePartyProtocol.CgPartyRequestResult, 1,
                (byte)(leaderIndex >> 8), (byte)leaderIndex, 0,
            ];
            await memberClient.SendAsync(accept, cancellation.Token).ConfigureAwait(false);

            GameObject leaderObject = host.ResolveUserObject(currentLeaderSession)!;
            GameObject memberObject = host.ResolveUserObject(currentMemberSession)!;
            partyNumber = await WaitForPartyNumberAsync(leaderObject, cancellation.Token).ConfigureAwait(false);
            Assert(partyNumber >= 0 && ReadPartyNumber(memberObject) == partyNumber,
                "party lifecycle: acceptance commits the same PartyNumber to both live character objects");
            Assert(currentLeaderSession.PartyNumber == partyNumber && currentMemberSession.PartyNumber == partyNumber,
                "party lifecycle: both live sessions mirror the committed PartyNumber without a torn/stale value");
            Assert(GameObjectPartyTable.GetMembers(partyNumber).SequenceEqual([leaderIndex, memberIndex]),
                "party lifecycle: accepted TCP clients appear together in the production roster in leader/member slots");

            byte[] leaderRoster = await ReadPartyRosterAsync(leaderClient.Stream, cancellation.Token).ConfigureAwait(false);
            byte[] memberRoster = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);
            AssertPartyRosterHeader(leaderRoster, expectedCount: 2, "party lifecycle: leader receives successful member roster");
            AssertPartyRosterHeader(memberRoster, expectedCount: 2, "party lifecycle: joining member receives successful member roster");
            AssertPartyRosterNames(leaderRoster, "PLeader", "PMember");
            AssertPartyRosterNames(memberRoster, "PLeader", "PMember");

            byte[] kickMember = BuildPartyDeleteRequest("PMember");
            await leaderClient.SendAsync(kickMember, cancellation.Token).ConfigureAwait(false);
            byte[] kickedRoster = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);
            AssertPartyRosterHeader(kickedRoster, expectedCount: 0, "party lifecycle: kicked member receives an empty roster");
            byte[] leaderAfterKick = await ReadPartyRosterAsync(leaderClient.Stream, cancellation.Token).ConfigureAwait(false);
            AssertPartyRosterHeader(leaderAfterKick, expectedCount: 1, "party lifecycle: leader roster refreshes after kick");
            Assert(ReadPartyNumber(memberObject) < 0 && currentMemberSession.PartyNumber < 0,
                "party lifecycle: kick clears the removed member's character and session party IDs");

            byte[] reInvite =
            [
                0xC1, 0x06, TradePartyProtocol.CgPartyRequest,
                (byte)(memberIndex >> 8), (byte)memberIndex, 0,
            ];
            await leaderClient.SendAsync(reInvite, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(memberClient.Stream, 5, cancellation.Token).ConfigureAwait(false);
            byte[] reAccept =
            [
                0xC1, 0x07, TradePartyProtocol.CgPartyRequestResult, 1,
                (byte)(leaderIndex >> 8), (byte)leaderIndex, 0,
            ];
            await memberClient.SendAsync(reAccept, cancellation.Token).ConfigureAwait(false);
            partyNumber = await WaitForPartyNumberAsync(leaderObject, cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyRosterAsync(leaderClient.Stream, cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);

            // A non-leader cannot remove the leader. There is intentionally no
            // reply on this path; the following leader self-exit reads both
            // clients' rosters and doubles as a probe for any stray response.
            await memberClient.SendAsync(BuildPartyDeleteRequest("PLeader"), cancellation.Token)
                .ConfigureAwait(false);
            Assert(GameObjectPartyTable.GetMembers(partyNumber).SequenceEqual([leaderIndex, memberIndex])
                && ReadPartyNumber(leaderObject) == partyNumber && currentLeaderSession.PartyNumber == partyNumber
                && ReadPartyNumber(memberObject) == partyNumber && currentMemberSession.PartyNumber == partyNumber,
                "party lifecycle: non-leader kick of leader is rejected without changing party state");

            await leaderClient.SendAsync(BuildPartyDeleteRequest("PLeader"), cancellation.Token).ConfigureAwait(false);
            byte[] oldLeaderRoster = await ReadPartyRosterAsync(leaderClient.Stream, cancellation.Token).ConfigureAwait(false);
            byte[] promotedLeaderRoster = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);
            AssertPartyRosterHeader(oldLeaderRoster, expectedCount: 0,
                "party lifecycle: departing leader receives an empty roster");
            AssertPartyRosterHeader(promotedLeaderRoster, expectedCount: 1,
                "party lifecycle: remaining member receives roster after leader exit");
            Assert(GameObjectPartyTable.GetMembers(partyNumber).SequenceEqual([memberIndex])
                && ReadPartyNumber(memberObject) == partyNumber && currentMemberSession.PartyNumber == partyNumber
                && ReadPartyNumber(leaderObject) < 0 && currentLeaderSession.PartyNumber < 0,
                "party lifecycle: leader exit promotes the remaining member into slot 0 and clears the leaver");

            byte[] memberInvite =
            [
                0xC1, 0x06, TradePartyProtocol.CgPartyRequest,
                (byte)(leaderIndex >> 8), (byte)leaderIndex, 0,
            ];
            await memberClient.SendAsync(memberInvite, cancellation.Token).ConfigureAwait(false);
            _ = await ReadFrameAsync(leaderClient.Stream, 5, cancellation.Token).ConfigureAwait(false);
            byte[] leaderRejoin =
            [
                0xC1, 0x07, TradePartyProtocol.CgPartyRequestResult, 1,
                (byte)(memberIndex >> 8), (byte)memberIndex, 0,
            ];
            await leaderClient.SendAsync(leaderRejoin, cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyRosterAsync(leaderClient.Stream, cancellation.Token).ConfigureAwait(false);
            _ = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);

            await leaderClient.DisposeAsync().ConfigureAwait(false);
            leaderClient = null;
            await WaitUntilAsync(() =>
            {
                int[] members = GameObjectPartyTable.GetMembers(partyNumber);
                return members.Length == 1 && members[0] == memberIndex
                    && ReadPartyNumber(memberObject) == partyNumber;
            }, cancellation.Token).ConfigureAwait(false);
            Assert(!GameObjectPartyTable.GetMembers(partyNumber).Contains(leaderIndex),
                "party lifecycle: disconnect removes the departed session from the live roster");
            byte[] rosterAfterDisconnect = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token)
                .ConfigureAwait(false);
            AssertPartyRosterHeader(rosterAfterDisconnect, expectedCount: 1,
                "party lifecycle: surviving member receives refreshed roster after peer disconnect");
            byte[] promotedUpstream = await WaitPartyChangeLeaderAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(GameProtocol.ReadFixedString(promotedUpstream.AsSpan(4, 11)) == "PMember"
                && BinaryPrimitives.ReadUInt32LittleEndian(promotedUpstream.AsSpan(16, 4)) == memberIndex
                && promotedUpstream[20] == 0,
                "party lifecycle: leader disconnect sends A4/07 with member name@4, echo@16, and ordinary mode@20");

            // Put a new live session object into the just-released numeric slot
            // to exercise the exact identity guard used by roster snapshots.
            using (var replacementSocket = new TcpClient())
            using (var replacementSession = new ClientSession(leaderIndex, replacementSocket)
            {
                State = SessionState.InGame,
                Type = SessionType.Player,
                CharacterName = "PReplace",
                Attributes = new CharacterAttributes(),
            })
            {
                Assert(host.InjectPartySnapshotSessionForTest(replacementSession)
                    && !host.IsCurrentPartySnapshotRecipientForTest(currentLeaderSession)
                    && host.IsCurrentPartySnapshotRecipientForTest(replacementSession),
                    "party lifecycle: recycled slot rejects stale snapshot session and accepts replacement instance");
                host.ReleasePartySnapshotSessionForTest(leaderIndex);
            }

            await memberClient.SendAsync(BuildPartyDeleteRequest("PMember"), cancellation.Token).ConfigureAwait(false);
            byte[] memberAfterLeave = await ReadPartyRosterAsync(memberClient.Stream, cancellation.Token).ConfigureAwait(false);
            AssertPartyRosterHeader(memberAfterLeave, expectedCount: 0,
                "party lifecycle: voluntary leave clears the departing member's roster");
            Assert(!GameObjectPartyTable.IsParty(partyNumber)
                && ReadPartyNumber(memberObject) < 0 && currentMemberSession.PartyNumber < 0,
                "party lifecycle: voluntary leave clears final party and member IDs");
            byte[] finalLeaderExit = await WaitPartyChangeLeaderAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(GameProtocol.ReadFixedString(finalLeaderExit.AsSpan(4, 11)) == "PMember"
                && BinaryPrimitives.ReadUInt32LittleEndian(finalLeaderExit.AsSpan(16, 4)) == memberIndex
                && finalLeaderExit[20] == 11,
                "party lifecycle: last leader departure sends A4/07 mode 11 to trigger native disband without a requester ack");

            await memberClient.DisposeAsync().ConfigureAwait(false);
            memberClient = null;
            await WaitUntilAsync(() => currentMemberSession.State == SessionState.Empty, cancellation.Token)
                .ConfigureAwait(false);
            Console.WriteLine("INTEGRATION party PASSED: two TCP sessions invite/accept into the production roster; disconnects clean both memberships");
        }
        finally
        {
            if (leaderClient is not null) { await leaderClient.DisposeAsync().ConfigureAwait(false); }
            if (memberClient is not null) { await memberClient.DisposeAsync().ConfigureAwait(false); }
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
            GameObjectPartyTable.Clear();
        }
    }

    private static async Task<(ushort Slot, ClientSession Session)> LoginAndSelectAsync(
        GameServerHost host,
        FakeClient client,
        string account,
        string characterName,
        FakeAuthJoinServer fakeJoin,
        FakeDataServer fakeDs,
        CancellationToken cancellationToken,
        long characterIndex = 1)
    {
        await client.SendWireAsync(BuildClientLogin(account, "pw"), cancellationToken).ConfigureAwait(false);
        byte[] joinFrame = await fakeJoin.ReadJoinFrameAsync(cancellationToken).ConfigureAwait(false);
        ushort slot = BinaryPrimitives.ReadUInt16LittleEndian(joinFrame.AsSpan(4, 2));
        await fakeJoin.SendReplyAsync(slot, JoinAuthProtocol.ResultSuccess, cancellationToken, account)
            .ConfigureAwait(false);
        byte[] loginReply = await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellationToken)
            .ConfigureAwait(false);
        Assert(loginReply.Length == 5 && loginReply[4] == JoinAuthProtocol.ResultSuccess,
            $"party lifecycle: fake auth accepts account '{account}'");

        byte[] select = new byte[12];
        select[0] = 0xC1; select[1] = 0x0C;
        select[2] = 0xF3;
        select[3] = CharacterOpsProtocol.CgSubInfo;
        GameProtocol.WriteFixedString(select.AsSpan(4, 8), characterName);
        await client.SendAsync(select, cancellationToken).ConfigureAwait(false);
        // ★ G-20 轮：选角路径现在会附带 0x0D/00 大师技能树查询 ⇒ 这里必须**点名** DG 选角请求
        //   （0x04/00），否则会拿到上位查询帧并把错误身份回显给 GS（选角超时）。
        byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellationToken,
            expectedHead: 0x04, expectedSub: 0x00).ConfigureAwait(false);
        await fakeDs.SendCharacterSelectAsync(selectRequest, cancellationToken, characterName: characterName,
                characterIndex: characterIndex)
            .ConfigureAwait(false);
        await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength, cancellationToken)
            .ConfigureAwait(false);
        // ★ F-4（2026-10-26）：选角成功现在会真的派发 OnCharacterEntry ⇒ 原版 Welcome.lua 的
        //   3 条 GCNoticeSend 成为生产帧。本 helper 的所有调用方随后都按「下一帧 = 业务帧」读，
        //   故先按脚本契约消费这 3 条通知（0x0D）；不消费就会被当成业务帧。
        await DrainCharacterEntryNoticesAsync(client.Stream, cancellationToken).ConfigureAwait(false);
        return (slot, GetLiveClientSession(host, slot));
    }

    /// <summary>
    /// ★ F-4 台架夹具：消费 OnCharacterEntry 的 3 条 <c>GCNoticeSend</c>（C1 ⟨len⟩ 0D）。
    /// <para>条数依据 = 仓库内 <c>Data/Scripts/LuaScript/Welcome.lua</c> 的 3 行公告
    /// （主 <c>SelfTest</c> 的 <c>VerifyLuaInterpreter</c> 也钉了「恰好 3 次」）。脚本若改文案，
    /// 这里只校验帧形（C1 + 子码 0x0D），不校验正文。</para>
    /// </summary>
    private static async Task DrainCharacterEntryNoticesAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        for (int index = 0; index < 3; index++)
        {
            byte[] head = await ReadExactAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            Assert(head[0] == 0xC1 && head[1] >= 3,
                $"OnCharacterEntry 通知帧头应为 C1 ⟨len≥3⟩（实得 {head[0]:X2} {head[1]:X2}）");
            byte[] body = await ReadExactAsync(stream, head[1] - 2, cancellationToken).ConfigureAwait(false);
            Assert(body[0] == 0x0D,
                $"OnCharacterEntry 通知子码应为 0x0D（实得 {body[0]:X2}）");
        }
    }

    private static async Task<int> WaitForPartyNumberAsync(GameObject go, CancellationToken cancellationToken)
    {
        int party = -1;
        await WaitUntilAsync(() => (party = ReadPartyNumber(go)) >= 0, cancellationToken).ConfigureAwait(false);
        return party;
    }

    private static int ReadPartyNumber(GameObject go)
    {
        if (!go.TryGet("PartyNumber", out object? value))
        {
            throw new InvalidOperationException("party lifecycle: GameObject.PartyNumber is not readable");
        }
        return Convert.ToInt32(value);
    }

    private static byte[] BuildPartyDeleteRequest(string name)
    {
        byte[] frame = new byte[TradePartyProtocol.PartyDeleteFrameMinimumLength];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = TradePartyProtocol.CgPartyDeleteMember; // FakeClient maps internal 0x43 to wire 0xC3.
        GameProtocol.WriteFixedString(frame.AsSpan(TradePartyProtocol.PartyDeleteNameOffset,
            TradePartyProtocol.PartyDeleteNameLength), name);
        return frame;
    }

    /// <summary>
    /// 读「下一条组队名册帧」—— 按帧切分并跳过不属于本族的帧。
    /// <para>★ 原来这里是「读固定字节数」：长度由 <c>PartyListHeaderLength + count×44</c> 反推，
    /// 于是任何一条**无关的**服务端广播（怪物攻击/伤害帧、视口通知…）挤在前面都会把解析整体错位，
    /// 表现为「leader roster refreshes after kick」这类**假失败**。协议台架不该依赖链路上只有它一种流量：
    /// 现在按 [0]/[1]/[1..2] 拿到真实帧长后整帧消费，命中 <c>ReplyPartyList</c> 才返回。
    /// 名册帧迟迟不来仍然会失败（令牌到期即抛），所以这不是把判据放宽。</para>
    /// </summary>
    private static async Task<byte[]> ReadPartyRosterAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            byte[] head = await ReadExactAsync(stream, 3, cancellationToken).ConfigureAwait(false);
            int length = head[0] is 0xC2 or 0xC4
                ? (head[1] << 8) | head[2]
                : head[1];
            if (length < 4)
            {
                throw new InvalidDataException($"party lifecycle: 帧长非法 {length}（首字节 0x{head[0]:X2}）");
            }

            byte[] rest = await ReadExactAsync(stream, length - 3, cancellationToken).ConfigureAwait(false);
            byte[] frame = head.Concat(rest).ToArray();
            if (frame[0] == 0xC1 && frame[2] == TradePartyProtocol.ReplyPartyList)
            {
                return frame;
            }
        }
    }

    private static async Task<byte[]> WaitPartyChangeLeaderAsync(
        FakeExDataServerCapture fakeEx,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            byte[]? frame = await fakeEx.TryWaitFrameAsync(deadline - DateTime.UtcNow, cancellationToken)
                .ConfigureAwait(false);
            if (frame is null) { break; }
            if (frame.Length == 24 && frame[0] == 0xC1 && frame[2] == 0xA4 && frame[3] == 0x07)
                return frame;
        }

        throw new TimeoutException("party lifecycle: no 24-byte EXDS A4/07 change-leader uplink arrived");
    }

    private static void AssertPartyRosterHeader(byte[] header, byte expectedCount, string message)
    {
        Assert(header.Length == TradePartyProtocol.PartyListHeaderLength
                + expectedCount * TradePartyProtocol.PartyListRecordLength
            && header[0] == 0xC1 && header[2] == TradePartyProtocol.ReplyPartyList
            && header[3] == (expectedCount == 0 ? 0 : 1) && header[4] == expectedCount, message);
    }

    private static void AssertPartyRosterNames(byte[] frame, string first, string second)
    {
        byte[] firstBytes = System.Text.Encoding.ASCII.GetBytes(first);
        byte[] secondBytes = System.Text.Encoding.ASCII.GetBytes(second);
        Assert(frame.Length == TradePartyProtocol.PartyListHeaderLength + 2 * TradePartyProtocol.PartyListRecordLength
            && frame[4] == 2
            && frame.AsSpan(TradePartyProtocol.PartyListHeaderLength, 10).StartsWith(firstBytes)
            && frame.AsSpan(TradePartyProtocol.PartyListHeaderLength + TradePartyProtocol.PartyListRecordLength, 10)
                .StartsWith(secondBytes),
            "party lifecycle: roster record bytes preserve native leader/member slot order and names");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 300; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (condition()) { return; }
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException("party lifecycle: expected production roster state did not arrive in time");
    }
}

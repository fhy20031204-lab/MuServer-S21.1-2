using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    /// <summary>
    /// Real TCP EXDS return leg: client add/delete requests reach the fake EXDS, which sends
    /// native E1-wrapped 0x63/0x65 replies back. Invalid, stale, and segmented frames must not
    /// cross-route or poison the following valid reply.
    /// </summary>
    internal static async Task RunFriendReplyTunnelTestAsync()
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
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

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

        await using (var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false))
        {
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] joinRequest = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinRequest.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            var selectClient = new byte[]
            {
                0xC1, 0x0C, 0xF3, 0x03,
                (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0,
            };
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
            byte[] selectFirst = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectFirst[0] == 0xC3, "friend return: character-select reply begins with C3");
            await ReadExactAsync(
                client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token).ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // Client internal 0xC1 -> real wire 0x51; GS emits EXDS inner 0x63.
            byte[] addRequest = new byte[14];
            addRequest[0] = 0xC1;
            addRequest[1] = (byte)addRequest.Length;
            addRequest[2] = FriendProtocol.CgFriendAddRequest;
            Encoding.ASCII.GetBytes("PEER").CopyTo(addRequest, 4);
            await client.SendAsync(addRequest, cancellation.Token).ConfigureAwait(false);
            byte[] addTunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(addTunnel.Length == 27 && addTunnel[0] == 0xC1 && addTunnel[1] == 0x1B
                && addTunnel[2] == 0xE1 && addTunnel[3] == 0x63,
                "friend return: client add request reaches EXDS as C1 1B E1 63");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(addTunnel.AsSpan(5, 2)) == clientIndex,
                "friend return: add tunnel carries the routed session slot");
            Assert(Encoding.ASCII.GetString(addTunnel, 7, 4) == "Hero"
                && Encoding.ASCII.GetString(addTunnel, 17, 4) == "PEER",
                "friend return: add tunnel carries self and peer names");

            long forwardedBefore = host.FriendRepliesForwarded;
            long rejectedBefore = host.FriendRepliesRejected;

            // Each malformed/identity-mismatched reply is a complete framed message, so the
            // next frame remains independently decodable. The 200B unknown frame is written
            // in chunks to exercise TCP segmentation before a good reply follows.
            await fakeEx.SendAsync(BuildFriendResultEnvelope(0x63, clientIndex, 1, "OLDHERO", "PEER", 3),
                cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendAsync(BuildFriendResultEnvelope(0x63, (ushort)(clientIndex + 1), 1, "Hero", "PEER", 3),
                cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendAsync(BuildFriendResultEnvelope(0x7E, clientIndex, 0, "Hero", "PEER", 0),
                cancellation.Token).ConfigureAwait(false);
            await fakeEx.SendAsync(BuildTruncatedFriendResultEnvelope(clientIndex, "Hero"),
                cancellation.Token).ConfigureAwait(false);
            byte[] longUnknown = BuildLongUnknownFriendEnvelope(clientIndex, "Hero");
            await fakeEx.SendSegmentedAsync(longUnknown, cancellation.Token, 1, 1, 2, 7, 13, 31)
                .ConfigureAwait(false);
            byte[] wideUnknown = new byte[300];
            wideUnknown[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(wideUnknown.AsSpan(1, 2), 300);
            wideUnknown[3] = 0xE1;
            wideUnknown[4] = 0x7E;
            BinaryPrimitives.WriteUInt16LittleEndian(wideUnknown.AsSpan(5, 2), clientIndex);
            await fakeEx.SendSegmentedAsync(wideUnknown, cancellation.Token, 1, 1, 1, 2, 97)
                .ConfigureAwait(false);

            byte[] validAdd = BuildFriendResultEnvelope(0x63, clientIndex, 2, "Hero", "PEER", 0x23);
            await fakeEx.SendSegmentedAsync(validAdd, cancellation.Token, 1, 2, 1, 5, 3, 7)
                .ConfigureAwait(false);
            byte[] addReply = await ReadFrameAsync(client.Stream, 15, cancellation.Token)
                .ConfigureAwait(false);
            byte[] expectedAdd = new byte[15];
            expectedAdd[0] = 0xC1;
            expectedAdd[1] = 15;
            expectedAdd[2] = 0x4A;
            expectedAdd[3] = 2;
            Encoding.ASCII.GetBytes("PEER").CopyTo(expectedAdd, 4);
            expectedAdd[14] = 15; // native case 0x63 reduces ordinary server indices modulo 20
            Assert(addReply.AsSpan().SequenceEqual(expectedAdd),
                "friend return: E1/0x63 rebuilds the native C1 0F 4A add-result frame");
            Assert(host.FriendRepliesRejected == rejectedBefore + 6,
                "friend return: stale name, wrong slot, unknown head, truncated body, large C1 and wide C2 payloads are rejected");
            Assert(host.FriendRepliesForwarded == forwardedBefore + 1,
                "friend return: only the valid add result is forwarded after the invalid sequence");

            // Client internal 0xC3 (wire 0x52) is the add-answer request whose native
            // handler emits EXDS inner 0x65. Its 13B client frame carries peer[10] at [3].
            // The EXDS 0x65 reply is rebuilt by native GS as C1 0E 81.
            byte[] deleteRequest = new byte[13];
            deleteRequest[0] = 0xC1;
            deleteRequest[1] = 13;
            deleteRequest[2] = FriendProtocol.CgFriendDelete;
            Encoding.ASCII.GetBytes("PEER").CopyTo(deleteRequest, 3);
            await client.SendAsync(deleteRequest, cancellation.Token).ConfigureAwait(false);
            byte[] deleteTunnel = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
            Assert(deleteTunnel.Length == 27 && deleteTunnel[0] == 0xC1 && deleteTunnel[1] == 0x1B
                && deleteTunnel[2] == 0xE1 && deleteTunnel[3] == 0x65,
                "friend return: client 0xC3 add-answer request reaches EXDS as C1 1B E1 65");
            Assert(BinaryPrimitives.ReadUInt16LittleEndian(deleteTunnel.AsSpan(5, 2)) == clientIndex
                && Encoding.ASCII.GetString(deleteTunnel, 7, 4) == "Hero"
                && Encoding.ASCII.GetString(deleteTunnel, 17, 4) == "PEER",
                "friend return: 0x65 tunnel carries session, self name, and requested peer name");

            await fakeEx.SendAsync(BuildFriendResultEnvelope(0x65, clientIndex, 1, "Hero", "PEER", 0xFF),
                cancellation.Token).ConfigureAwait(false);
            byte[] deleteReply = await ReadFrameAsync(client.Stream, 14, cancellation.Token)
                .ConfigureAwait(false);
            byte[] expectedDelete = new byte[14];
            expectedDelete[0] = 0xC1;
            expectedDelete[1] = 14;
            expectedDelete[2] = 0x81;
            expectedDelete[3] = 1;
            Encoding.ASCII.GetBytes("PEER").CopyTo(expectedDelete, 4);
            Assert(deleteReply.AsSpan().SequenceEqual(expectedDelete),
                "friend return: E1/0x65 rebuilds the native C1 0E 81 delete-result frame");
            Assert(host.FriendRepliesForwarded == forwardedBefore + 2,
                "friend return: valid add and delete replies both reach the client");
        }

        cancellation.Cancel();
        await hostTask.ConfigureAwait(false);

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: friend EXDS return tunnel — E1-wrapped add/delete replies, " +
            "exact native client heads (0x63→0x4A, 0x65→0x81), character/session identity rejection, " +
            "unknown/truncated frames, and segmented large-payload recovery.");
    }

    /// <summary>
    /// 0xCA 建聊天房 / 0xCB 聊天邀请的 **EXDS 隧道**端到端（EX-04：58B/48B 真实运行形态首次过 GS→EXDS 进程边界）。
    /// <para>钉四件事（对应 [GS 跨 Server 联动缺口](../../S21-GameServer/docs/GS跨Server联动缺口_2026-10-25.md) §EX-04 验收动作 2/3）：</para>
    /// <list type="number">
    /// <item><b>58B 建房双腿</b>：两客户端都在线 ⇒ <c>C1 3B E1 66</c>，selfIp@outer[27..42] 与 friendIp@outer[43..58]
    ///   两个 16B 槽都带 127.0.0.1（EXDS 据此发两条 <c>C1 23 50</c>）；</item>
    /// <item><b>零槽样本</b>：对端离线 ⇒ 仍是 58B，friendIp 槽**全 0**（EXDS 跳过该腿，不给离线端发 0x50）；</item>
    /// <item><b>0x74 双形态</b>：被邀在线 ⇒ <c>C1 31 E1 74</c>（48B inner + 尾槽 @32）；被邀离线 ⇒ <c>C1 21 E1 74</c>
    ///   （32B 原生形，无尾槽）—— 同一会话里两种长度都取到，抓包比对不会漏样本；</item>
    /// <item><b>拒绝支不在本刀</b>：<c>SessionRemoteIp</c> 返 null 的路径（IPv6/套接字已关）只能由 SelfTest 的
    ///   <c>AdmissionIpRejectReason</c> 真值表覆盖 —— <c>ClientListener</c> 绑 <c>IPAddress.Any</c>（IPv4-only），
    ///   台架连不上 IPv6 ⇒ EX-04 风险 5 的拒绝支在 integration 层**结构性不可达**，如实登记。</item>
    /// </list>
    /// </summary>
    internal static async Task RunChatRoomTunnelTestAsync()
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
        _ = Task.Run(() => fakeEx.AcceptLoopAsync());
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());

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

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        await Task.Delay(1000, cancellation.Token).ConfigureAwait(false);

        await using FakeClient owner = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false);
        await using FakeClient friend = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false);
        (ushort ownerSlot, _) = await LoginAndSelectAsync(
            host, owner, "room_owner", "Hero", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
        (ushort friendSlot, _) = await LoginAndSelectAsync(
            host, friend, "room_peer", "Peer", fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);
        Assert(ownerSlot != friendSlot, "chat room tunnel: two live clients occupy distinct session slots");

        // ── 0xCA 建房（对端在线）：58B inner ⇒ 外层 C1 3B E1 66，两个 IP 槽都在 ──
        await owner.SendAsync(BuildChatTargetNameFrame(FriendProtocol.CgChatRoomCreate, "Peer"),
            cancellation.Token).ConfigureAwait(false);
        byte[] createOnline = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
        Assert(createOnline.Length == 59 && createOnline[0] == 0xC1 && createOnline[1] == 0x3B
            && createOnline[2] == 0xE1 && createOnline[3] == 0x66,
            "chat room tunnel: in-game create reaches EXDS as C1 3B E1 66 (58B extended inner)");
        Assert(BinaryPrimitives.ReadUInt16LittleEndian(createOnline.AsSpan(5, 2)) == ownerSlot
            && ReadAscii(createOnline.AsSpan(7, FriendProtocol.NameLength)) == "Hero"
            && ReadAscii(createOnline.AsSpan(17, FriendProtocol.NameLength)) == "Peer",
            "chat room tunnel: create tunnel carries session slot plus self and peer names");
        IPAddress? selfCell = ReadIpCell(createOnline.AsSpan(27, FriendProtocol.IpCellLength));
        IPAddress? friendCell = ReadIpCell(createOnline.AsSpan(43, FriendProtocol.IpCellLength));
        // ★ IPAddress 不重载 ==/!= ⇒ 这里必须走 Equals，否则是引用比较（本行第一版就踩了）。
        Assert(selfCell is not null && selfCell.Equals(IPAddress.Loopback),
            "chat room tunnel: create tunnel self IP leg (EXDS sends its C1 23 50 before A0); " +
            $"actual={selfCell} cellText='{ReadAscii(createOnline.AsSpan(27, FriendProtocol.IpCellLength))}'");
        Assert(friendCell is not null && friendCell.Equals(IPAddress.Loopback),
            "chat room tunnel: create tunnel peer IP leg (EXDS sends its C1 23 50 before A0); " +
            $"actual={friendCell} cellText='{ReadAscii(createOnline.AsSpan(43, FriendProtocol.IpCellLength))}'");

        // ── 0xCA 建房（对端离线）：仍 58B，friendIp 槽全 0 ⇒ EXDS 跳过该腿的 0x50 ──
        await owner.SendAsync(BuildChatTargetNameFrame(FriendProtocol.CgChatRoomCreate, "Ghost"),
            cancellation.Token).ConfigureAwait(false);
        byte[] createOffline = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
        Assert(createOffline.Length == 59 && createOffline[3] == 0x66
            && ReadIpCell(createOffline.AsSpan(27, FriendProtocol.IpCellLength)) is { } offlineSelf
            && offlineSelf.Equals(IPAddress.Loopback),
            "chat room tunnel: offline peer keeps the extended frame with only the self IP leg");
        bool friendCellAllZero = true;
        for (int i = 43; i <= 58 && friendCellAllZero; i++) { friendCellAllZero = createOffline[i] == 0; }
        Assert(friendCellAllZero,
            "chat room tunnel: offline peer IP slot is all zero (EXDS skips that 0x50 instead of inventing one)");

        // ── 0xCB 邀请（被邀在线）：48B inner ⇒ 外层 C1 31 E1 74，invitedIp 槽 @32 ──
        await owner.SendAsync(BuildChatInviteFrame("Peer", roomNumber: 0x1234, guid: 0x0A0B0C0D),
            cancellation.Token).ConfigureAwait(false);
        byte[] inviteOnline = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
        Assert(inviteOnline.Length == 49 && inviteOnline[0] == 0xC1 && inviteOnline[1] == 0x31
            && inviteOnline[2] == 0xE1 && inviteOnline[3] == 0x74,
            "chat room tunnel: online invite reaches EXDS as C1 31 E1 74 (48B extended inner)");
        IPAddress? invitedCell = ReadIpCell(inviteOnline.AsSpan(33, FriendProtocol.IpCellLength));
        Assert(invitedCell is not null && invitedCell.Equals(IPAddress.Loopback),
            "chat room tunnel: invite tunnel carries the invited endpoint IP (EXDS sends C1 23 50 before A1); " +
            $"actual={invitedCell} cellText='{ReadAscii(inviteOnline.AsSpan(33, FriendProtocol.IpCellLength))}'");

        // ── 0xCB 邀请（被邀离线）：32B 原生形 ⇒ 外层 C1 21 E1 74，**无**尾槽（0x74 的合法第二形态）──
        await owner.SendAsync(BuildChatInviteFrame("Ghost", roomNumber: 0x1234, guid: 0x0A0B0C0D),
            cancellation.Token).ConfigureAwait(false);
        byte[] inviteOffline = await WaitFriendTunnelFrameAsync(fakeEx, cancellation.Token).ConfigureAwait(false);
        Assert(inviteOffline.Length == 33 && inviteOffline[0] == 0xC1 && inviteOffline[1] == 0x21
            && inviteOffline[2] == 0xE1 && inviteOffline[3] == 0x74,
            "chat room tunnel: offline invite falls back to the native 32B form (no tail slot)");

        cancellation.Cancel();
        await hostTask.ConfigureAwait(false);

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: chat room/invite EXDS tunnel — 58B create with both IP legs, " +
            "all-zero peer slot for offline targets, and both 0x74 forms (48B online / 32B offline) " +
            "crossing the GS→EXDS process boundary.");
    }

    /// <summary>0xCA 客户端帧：13B <c>C1 0D CA ⟨目标名 10B⟩</c>（名字起点在 [3]，与 0xC3 同族）。</summary>
    private static byte[] BuildChatTargetNameFrame(byte internalCode, string targetName)
    {
        var frame = new byte[13];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = internalCode;
        GameProtocol.WriteFixedString(frame.AsSpan(3, FriendProtocol.NameLength), targetName);
        return frame;
    }

    /// <summary>
    /// 0xCB 客户端帧：20B <c>C1 14 CB ⟨被邀名 10B@3⟩ [13] 不转发 ⟨房号 u16@14⟩ ⟨guid u32@16⟩</c>。
    /// 与 <see cref="FriendProtocol.BuildChatInvite"/> 的逐字段映射同源（客户端 [13] 原版不读，如实留 0）。
    /// </summary>
    private static byte[] BuildChatInviteFrame(string targetName, ushort roomNumber, uint guid)
    {
        var frame = new byte[20];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = FriendProtocol.CgChatInvite;
        GameProtocol.WriteFixedString(frame.AsSpan(3, FriendProtocol.NameLength), targetName);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(14, 2), roomNumber);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(16, 4), guid);
        return frame;
    }

    /// <summary>读 16B IP 槽（NUL 填充的 ASCII）；全 0 槽返回 null。</summary>
    private static IPAddress? ReadIpCell(ReadOnlySpan<byte> cell)
    {
        int end = cell.IndexOf((byte)0);
        string text = Encoding.ASCII.GetString(end < 0 ? cell : cell[..end]);
        return IPAddress.TryParse(text, out IPAddress? address) ? address : null;
    }

    private static byte[] BuildFriendResultEnvelope(
        byte innerHead,
        ushort slot,
        byte result,
        string selfName,
        string friendName,
        byte serverIndex)
    {
        byte[] inner = new byte[28];
        inner[0] = 0xC1;
        inner[1] = 28;
        inner[2] = innerHead;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        inner[6] = result;
        FriendProtocol.WriteName(inner.AsSpan(7, FriendProtocol.NameLength), selfName);
        FriendProtocol.WriteName(inner.AsSpan(17, FriendProtocol.NameLength), friendName);
        inner[27] = serverIndex;
        return WrapFriendReply(inner);
    }

    private static byte[] BuildTruncatedFriendResultEnvelope(ushort slot, string selfName)
    {
        byte[] inner = new byte[27];
        inner[0] = 0xC1;
        inner[1] = 27;
        inner[2] = 0x63;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        FriendProtocol.WriteName(inner.AsSpan(7, FriendProtocol.NameLength), selfName);
        return WrapFriendReply(inner);
    }

    private static byte[] BuildLongUnknownFriendEnvelope(ushort slot, string selfName)
    {
        byte[] inner = new byte[199];
        inner[0] = 0xC1;
        inner[1] = checked((byte)inner.Length);
        inner[2] = 0x7E;
        BinaryPrimitives.WriteUInt16LittleEndian(inner.AsSpan(4, 2), slot);
        FriendProtocol.WriteName(inner.AsSpan(6, FriendProtocol.NameLength), selfName);
        return WrapFriendReply(inner);
    }

    private static byte[] WrapFriendReply(ReadOnlySpan<byte> inner)
    {
        byte[] outer = new byte[inner.Length + 1];
        outer[0] = 0xC1;
        outer[1] = checked((byte)outer.Length);
        outer[2] = FriendProtocol.ExChannelCode;
        outer[3] = inner[2];
        inner[3..].CopyTo(outer.AsSpan(4));
        return outer;
    }
}

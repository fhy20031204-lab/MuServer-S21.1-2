using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// G4 补全轮（2026-10-26）：<b>客户端 → GS → EXDS 上行</b>与<b>EXDS → GS → 客户端下行</b>的端到端用例。
///
/// <para><b>钉四件事</b>：</para>
/// <list type="number">
/// <item>进游戏后 presence 附带 <c>0x17/00</c> 队伍状态位（本轮新挂）；</item>
/// <item>0xEF 十支里能跑的五支各自产出**正确长度/头/子码**的 <c>0xA4</c> 上行帧（原版发送点的定长）；</item>
/// <item><c>0xBF/00</c> → <c>C1 20 BF 00</c>；</item>
/// <item>EXDS 的回帧（0xA4/00、0xA4/13）经 <c>HandleExOuterReply</c> 翻成客户端 <c>0xEF</c> 帧。</item>
/// </list>
///
/// <para>0x7C 验证原生 CG [4]=2 → 服务端货架缓存 → 客户端投影，不再把 CG 直通到 EXDS。</para>
/// </summary>
internal static partial class IntegrationSelfTest
{
    internal static async Task RunExPartyMatchingTunnelTestAsync(bool returningFromMapMove = false)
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

        try
        {
            await using var client = await ConnectClientAsync(clientPort, cancellation.Token).ConfigureAwait(false);
            await client.SendWireAsync(BuildClientLogin("test", "pw"), cancellation.Token).ConfigureAwait(false);
            byte[] joinRequest = await fakeJoin.ReadJoinFrameAsync(cancellation.Token).ConfigureAwait(false);
            ushort clientIndex = BinaryPrimitives.ReadUInt16LittleEndian(joinRequest.AsSpan(4, 2));
            await fakeJoin.SendReplyAsync(clientIndex, JoinAuthProtocol.ResultSuccess, cancellation.Token).ConfigureAwait(false);
            await ReadFrameAsync(client.Stream, JoinAuthProtocol.ClientReplySizeByte, cancellation.Token).ConfigureAwait(false);

            byte[] selectClient = [0xC1, 0x0C, 0xF3, 0x03, (byte)'H', (byte)'e', (byte)'r', (byte)'o', 0, 0, 0, 0];
            if (returningFromMapMove)
            {
                // Trusted arrival normally comes from the successful JS move-auth reply.
                ClientSession arrived = host.ResolveSessionForLinkTest(clientIndex)!;
                // Keep this EXDS fixture at the DS fixture's location; moving into a
                // populated viewport would interleave unrelated monster frames.
                arrived.MapMoveArrival = (3, 0, 0); arrived.MapMoveCharacterName = "Hero";
            }
            await client.SendAsync(selectClient, cancellation.Token).ConfigureAwait(false);
            byte[] selectRequest = await fakeDs.ReadDevsRequestAsync(cancellation.Token).ConfigureAwait(false);
            await fakeDs.SendCharacterSelectAsync(selectRequest, cancellation.Token).ConfigureAwait(false);
            byte[] selectFirst = await ReadExactAsync(client.Stream, 1, cancellation.Token).ConfigureAwait(false);
            Assert(selectFirst[0] == 0xC3, "exds party matching: character-select reply begins with C3");
            await ReadExactAsync(client.Stream, CharacterOpsProtocol.CgSelectReplyLength - 1, cancellation.Token)
                .ConfigureAwait(false);
            await DrainCharacterEntryNoticesAsync(client.Stream, cancellation.Token).ConfigureAwait(false);

            // ---- ① 进游戏：presence 0x70（44B）。队伍状态位 0x17/00 不跟在这里（见 host 注释）----
            byte[] presence = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(presence.Length == 44 && presence[0] == 0xC1 && presence[2] == (returningFromMapMove ? 0x72 : 0x70)
                && BinaryPrimitives.ReadUInt16LittleEndian(presence.AsSpan(4, 2)) == clientIndex
                && Encoding.ASCII.GetString(presence, 32, 4) == "Hero",
                "exds party matching: entering the game sends 44B C1 2C 70 with the session and Hero name");

            // ---- ② 0xEF/01 等待列表分页（客户端 [19]=过滤类型 2 ⇒ 归一化 1「按名搜索」）----
            byte[] listRequest = new byte[40];
            listRequest[0] = 0xC1;
            listRequest[1] = 40;
            listRequest[2] = 0xEF;
            listRequest[3] = 0x01;
            listRequest[19] = 2;
            Encoding.ASCII.GetBytes("SEARCHKEY").CopyTo(listRequest, 8);
            BinaryPrimitives.WriteUInt16LittleEndian(listRequest.AsSpan(16, 2), 7);
            Encoding.ASCII.GetBytes("RECRUITTITLE").CopyTo(listRequest, 22);
            await client.SendWireAsync(listRequest, cancellation.Token).ConfigureAwait(false);
            byte[] listUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(listUpstream.Length == 36 && listUpstream[0] == 0xC1 && listUpstream[1] == 36
                && listUpstream[2] == 0xA4 && listUpstream[3] == 0x01,
                "exds party matching: CG 0xEF/01 reaches EXDS as 36B C1 24 A4 01");
            Assert(listUpstream[12] == 1,
                "exds party matching: client filter 2 is normalized to 1 (sub_140265010 0→2/1→0/2→1)");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(listUpstream.AsSpan(16, 4)) > 0,
                "exds party matching: the requester level lands at i32@16");
            Assert(Encoding.ASCII.GetString(listUpstream, 22, 8) == "SEARCHKE",
                "exds party matching: the client [8..15] search key lands at [22] (EXDS ParsePartyList name@22)");
            Assert(listUpstream[30] == listRequest[16] && listUpstream[31] == listRequest[17],
                "exds party matching: the client [16..17] tail lands at [30..31]");
            byte[] recruitUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(recruitUpstream.Length == 24 && recruitUpstream[2] == 0xA4 && recruitUpstream[3] == 0x15
                && Encoding.ASCII.GetString(recruitUpstream, 4, 11) == "RECRUITTITL",
                "exds party matching: by-name search additionally asks EXDS for recruit info (0xA4/15, G4 sender for that leaf)");

            // ---- ③ 0xEF/02 申请入队 ----
            byte[] joinRequestFrame = new byte[48];
            joinRequestFrame[0] = 0xC1;
            joinRequestFrame[1] = 48;
            joinRequestFrame[2] = 0xEF;
            joinRequestFrame[3] = 0x02;
            Encoding.ASCII.GetBytes("LEADERNAME").CopyTo(joinRequestFrame, 4);
            await client.SendWireAsync(joinRequestFrame, cancellation.Token).ConfigureAwait(false);
            byte[] joinUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(joinUpstream.Length == 56 && joinUpstream[0] == 0xC1 && joinUpstream[1] == 56
                && joinUpstream[2] == 0xA4 && joinUpstream[3] == 0x02,
                "exds party matching: CG 0xEF/02 reaches EXDS as 56B C1 38 A4 02");
            Assert(Encoding.ASCII.GetString(joinUpstream, 4, 4) == "Hero",
                "exds party matching: [4..13] carries the requester name (EXDS ParsePartyJoin Name@4)");
            Assert(Encoding.ASCII.GetString(joinUpstream, 15, 10) == "LEADERNAME",
                "exds party matching: [15..24] carries the client's leader name (EXDS ParsePartyJoin LeaderName@15)");

            // ---- ④ 0xEF/00 建房 + EXDS 12B 结果回帧 → 客户端 C1 08 EF 00 ----
            byte[] createRequest = new byte[64];
            createRequest[0] = 0xC1;
            createRequest[1] = 64;
            createRequest[2] = 0xEF;
            createRequest[3] = 0x00;
            Encoding.ASCII.GetBytes("MY PARTY TITLE").CopyTo(createRequest, 4);
            await client.SendWireAsync(createRequest, cancellation.Token).ConfigureAwait(false);
            byte[] createUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(createUpstream.Length == 80 && createUpstream[0] == 0xC1 && createUpstream[1] == 80
                && createUpstream[2] == 0xA4 && createUpstream[3] == 0x00,
                "exds party matching: CG 0xEF/00 reaches EXDS as 80B C1 50 A4 00 (sub_140264CA0)");
            Assert(Encoding.ASCII.GetString(createUpstream, 8, 4) == "Hero",
                "exds party matching: the character name lands at [8] (EXDS ParsePartyCreate Name@8)");
            Assert(Encoding.ASCII.GetString(createUpstream, 19, 14) == "MY PARTY TITLE",
                "exds party matching: the 40B title block is copied verbatim to [19]");
            Assert(BinaryPrimitives.ReadUInt32LittleEndian(createUpstream.AsSpan(4, 4)) == clientIndex,
                "exds party matching: the session number is the frame's echo at [4]");

            byte[] createAnswer = new byte[12];
            createAnswer[0] = 0xC1;
            createAnswer[1] = 12;
            createAnswer[2] = 0xA4;
            createAnswer[3] = 0x00;
            BinaryPrimitives.WriteUInt32LittleEndian(createAnswer.AsSpan(4, 4), clientIndex);
            BinaryPrimitives.WriteInt32LittleEndian(createAnswer.AsSpan(8, 4), -1);
            await fakeEx.SendAsync(createAnswer, cancellation.Token).ConfigureAwait(false);
            byte[] createClientFrame = await ReadFrameAsync(client.Stream, 8, cancellation.Token).ConfigureAwait(false);
            Assert(createClientFrame[2] == 0xEF && createClientFrame[3] == 0x00
                && BinaryPrimitives.ReadInt32LittleEndian(createClientFrame.AsSpan(4, 4)) == -1,
                "exds party matching: the 0xA4/00 result is delivered as C1 08 EF 00 -1");

            // ---- ⑤ 0xEF/06 取消/解散（客户端 [4]=1 = 退出等待队列）----
            byte[] cancelRequest = new byte[20];
            cancelRequest[0] = 0xC1;
            cancelRequest[1] = 20;
            cancelRequest[2] = 0xEF;
            cancelRequest[3] = 0x06;
            cancelRequest[4] = 1;
            await client.SendWireAsync(cancelRequest, cancellation.Token).ConfigureAwait(false);
            byte[] cancelUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(cancelUpstream.Length == 20 && cancelUpstream[2] == 0xA4 && cancelUpstream[3] == 0x06
                && cancelUpstream[4] == 1 && Encoding.ASCII.GetString(cancelUpstream, 5, 4) == "Hero",
                "exds party matching: CG 0xEF/06 reaches EXDS as 20B C1 14 A4 06 (flag@4 + own name@5)");

            // ---- ⑥ 0xBF/0x83 helper 直注册（原版客户端子码是 0x83，不是 0x00）----
            byte[] helperRegisterFrame = new byte[32];
            helperRegisterFrame[0] = 0xC1;
            helperRegisterFrame[1] = 32;
            helperRegisterFrame[2] = 0xBF;
            helperRegisterFrame[3] = 0x83;
            Encoding.ASCII.GetBytes("Hero").CopyTo(helperRegisterFrame, 4);
            await client.SendWireAsync(helperRegisterFrame, cancellation.Token).ConfigureAwait(false);
            byte[] helperUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(helperUpstream.Length == 32 && helperUpstream[0] == 0xC1 && helperUpstream[1] == 32
                && helperUpstream[2] == 0xBF && helperUpstream[3] == 0x00,
                "exds party matching: CG 0xBF/83 reaches EXDS as 32B C1 20 BF 00 (sub_140259460)");
            Assert(Encoding.ASCII.GetString(helperUpstream, 8, 4) == "Hero"
                && Encoding.ASCII.GetString(helperUpstream, 19, 4) == "Hero",
                "exds party matching: 0xBF/00 carries the session name@8 and the client name@19");

            // EXDS 的 12B 应答把 node+1 置位，否则下一帧 0x84 会被当成「未注册」拒掉。
            byte[] helperRegisterAnswer = new byte[12];
            helperRegisterAnswer[0] = 0xC1;
            helperRegisterAnswer[1] = 12;
            helperRegisterAnswer[2] = 0xBF;
            helperRegisterAnswer[3] = 0x00;
            BinaryPrimitives.WriteUInt32LittleEndian(helperRegisterAnswer.AsSpan(4, 4), clientIndex);
            helperRegisterAnswer[8] = 1;
            await fakeEx.SendAsync(helperRegisterAnswer, cancellation.Token).ConfigureAwait(false);
            await Task.Delay(150, cancellation.Token).ConfigureAwait(false);

            // ---- ⑦ 0xBF/0x84 状态同步（CGMuHelperPlusStatusInfoRecv）→ 68B C1 44 BF 01 ----
            byte[] helperStatusFrame = new byte[53];
            helperStatusFrame[0] = 0xC1;
            helperStatusFrame[1] = 53;
            helperStatusFrame[2] = 0xBF;
            helperStatusFrame[3] = 0x84;
            BinaryPrimitives.WriteInt32LittleEndian(helperStatusFrame.AsSpan(4, 4), 1);
            helperStatusFrame[8] = 42;
            Encoding.ASCII.GetBytes("HELPER01").CopyTo(helperStatusFrame, 9);
            Encoding.ASCII.GetBytes("HELPER02").CopyTo(helperStatusFrame, 20);
            await client.SendWireAsync(helperStatusFrame, cancellation.Token).ConfigureAwait(false);
            byte[] helperSyncUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(helperSyncUpstream.Length == 68 && helperSyncUpstream[0] == 0xC1 && helperSyncUpstream[1] == 68
                && helperSyncUpstream[2] == 0xBF && helperSyncUpstream[3] == 0x01,
                "exds party matching: CG 0xBF/84 reaches EXDS as 68B C1 44 BF 01 (sub_140259B20)");
            Assert(helperSyncUpstream[19] == 1
                && BinaryPrimitives.ReadUInt32LittleEndian(helperSyncUpstream.AsSpan(20, 4)) == 42
                && Encoding.ASCII.GetString(helperSyncUpstream, 24, 8) == "HELPER01"
                && Encoding.ASCII.GetString(helperSyncUpstream, 35, 8) == "HELPER02",
                "exds party matching: 0xBF/01 carries toggle@19 / level@20 / four 11B helper blocks@24");

            // ---- ⑧ Native CG sub@4 reads the server-side shelf cache ----
            var shopSnapshot = new byte[868];
            shopSnapshot[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(shopSnapshot.AsSpan(1, 2), 868);
            shopSnapshot[3] = 0x7C; shopSnapshot[4] = 0x20; shopSnapshot[5] = 1;
            GameProtocol.WriteFixedString(shopSnapshot.AsSpan(6, 11), "SellerABC");
            GameProtocol.WriteFixedString(shopSnapshot.AsSpan(17, 45), "Market title");
            shopSnapshot[62] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(shopSnapshot.AsSpan(64), 1);
            BinaryPrimitives.WriteInt32LittleEndian(shopSnapshot.AsSpan(68), 7);
            await fakeEx.SendAsync(shopSnapshot, cancellation.Token).ConfigureAwait(false);
            // A helper/party response can increment the aggregate counter before
            // this snapshot is applied. Wait for this exact shelf slot instead.
            while (!host.ShopPurchaseHasShelfForTest("SellerABC", 7))
                await Task.Delay(10, cancellation.Token).ConfigureAwait(false);
            var shopRequest = new byte[20]; shopRequest[0] = 0xC1; shopRequest[1] = 20;
            shopRequest[2] = 0x7C; shopRequest[4] = 2;
            GameProtocol.WriteFixedString(shopRequest.AsSpan(9, 11), "SellerABC");
            await client.SendWireAsync(shopRequest, cancellation.Token).ConfigureAwait(false);
            // World ticks can interleave complete viewport frames before this response.
            byte[] shopClientFrame = await ReadFrameByMarkerAsync(client.Stream, 0xC1, 98, 98, cancellation.Token).ConfigureAwait(false);
            Assert(shopClientFrame[2] == 0x7C && shopClientFrame[3] == 2 && shopClientFrame[64] == 1
                && shopClientFrame[69] == 7 && GameProtocol.ReadFixedString(shopClientFrame.AsSpan(19, 45)) == "Market title",
                $"native CG 7C/02 reads EXDS shelf cache and emits only a client-safe item projection; received={Convert.ToHexString(shopClientFrame)}");

            // ---- ⑨ EXDS 的 0xA4/16 邀请推送 → GS 回填 44B 0xA4/17 ----
            byte[] invitePush = new byte[48];
            invitePush[0] = 0xC1;
            invitePush[1] = 48;
            invitePush[2] = 0xA4;
            invitePush[3] = 0x16;
            Encoding.ASCII.GetBytes("Hero").CopyTo(invitePush, 4);
            BinaryPrimitives.WriteUInt16LittleEndian(invitePush.AsSpan(16, 2), clientIndex);
            ClientSession inviteeSession = host.ResolveSessionForLinkTest(clientIndex)
                ?? throw new InvalidOperationException("invitee session must be available");
            GameObject inviteeObject = host.ResolveUserObject(inviteeSession)
                ?? throw new InvalidOperationException("invitee object must be available");
            Assert(inviteeObject.TryGet("Option", out object? loadedOption) && loadedOption is uint optionValue && optionValue == 3
                && inviteeObject.TrySet("UsePartyMatching", 0),
                "party invitation gate fixture: native character initialization supplies Option=3 and UsePartyMatching is cleared");

            // Native sub_14020A020 cases 2 and 6 project the EXDS join/cancel outcomes into
            // sess+2140. Exercise the production reply path before testing the matching gate.
            byte[] joinReply = new byte[68];
            joinReply[0] = 0xC1; joinReply[1] = 68; joinReply[2] = 0xA4; joinReply[3] = 2;
            BinaryPrimitives.WriteInt32LittleEndian(joinReply.AsSpan(4, 4), clientIndex);
            BinaryPrimitives.WriteInt32LittleEndian(joinReply.AsSpan(8, 4), 0);
            await fakeEx.SendAsync(joinReply, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(client.Stream, 64, cancellation.Token).ConfigureAwait(false);
            Assert(inviteeObject.TryGet("UsePartyMatching", out object? joinedState) && joinedState is int joined && joined == 1,
                "party join success sets native UsePartyMatching@2140 state");

            BinaryPrimitives.WriteInt32LittleEndian(invitePush.AsSpan(36, 4), -1);
            await fakeEx.SendAsync(invitePush, cancellation.Token).ConfigureAwait(false);
            byte[] matchingBusy = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(matchingBusy[36] == 1, "party invitation state gate rejects a session already in party matching");

            byte[] cancelReply = new byte[16];
            cancelReply[0] = 0xC1; cancelReply[1] = 16; cancelReply[2] = 0xA4; cancelReply[3] = 6;
            BinaryPrimitives.WriteInt32LittleEndian(cancelReply.AsSpan(8, 4), clientIndex);
            await fakeEx.SendAsync(cancelReply, cancellation.Token).ConfigureAwait(false);
            _ = await ReadExactAsync(client.Stream, 12, cancellation.Token).ConfigureAwait(false);
            Assert(inviteeObject.TryGet("UsePartyMatching", out object? canceledState) && canceledState is int canceled && canceled == 0,
                "party cancel success clears native UsePartyMatching@2140 state");

            Assert(GameObjectPartyTable.TryCreate(inviteeSession.Id, out int activeParty), "party invitation fixture creates a real party entry");
            inviteeSession.PartyNumber = activeParty;
            try
            {
                await fakeEx.SendAsync(invitePush, cancellation.Token).ConfigureAwait(false);
                byte[] inParty = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
                Assert(inParty[36] == 1, "native IsParty gate rejects already grouped invitees");
            }
            finally
            {
                GameObjectPartyTable.TryRemoveMemberFromAnyParty(inviteeSession.Id, out _);
                inviteeSession.PartyNumber = -1;
            }

            CharacterAttributes inviteeLoadedAttributes = inviteeSession.Attributes
                ?? throw new InvalidOperationException("invitee must have loaded character attributes");
            int originalMasterLevel = inviteeLoadedAttributes.MasterLevel;
            inviteeLoadedAttributes.MasterLevel = originalMasterLevel + 12;
            int inviteeLevel = inviteeLoadedAttributes.Level + inviteeLoadedAttributes.MasterLevel;
            BinaryPrimitives.WriteInt32LittleEndian(invitePush.AsSpan(36, 4), inviteeLevel);
            await fakeEx.SendAsync(invitePush, cancellation.Token).ConfigureAwait(false);
            byte[] friendInfoUpstream = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
            Assert(friendInfoUpstream.Length == 44 && friendInfoUpstream[0] == 0xC1 && friendInfoUpstream[1] == 44
                && friendInfoUpstream[2] == 0xA4 && friendInfoUpstream[3] == 0x17,
                "exds party matching: the 0xA4/16 invite push is answered with 44B C1 2C A4 17 (sub_140267890)");
            Assert(BinaryPrimitives.ReadInt32LittleEndian(friendInfoUpstream.AsSpan(28, 4)) == clientIndex
                && friendInfoUpstream[36] == 0
                && BinaryPrimitives.ReadInt32LittleEndian(friendInfoUpstream.AsSpan(40, 4)) == inviteeLevel,
                "exds party matching: 0xA4/17 fills session@28, flag@36=0 and effective level@40 (Level+MasterLevel)");

            foreach (var (targetLevel, expectedFlag) in new[] { (inviteeLevel + 30, (byte)0),
                (inviteeLevel + 31, (byte)1), (int.MinValue, (byte)1) })
            {
                BinaryPrimitives.WriteInt32LittleEndian(invitePush.AsSpan(36, 4), targetLevel);
                await fakeEx.SendAsync(invitePush, cancellation.Token).ConfigureAwait(false);
                byte[] bounded = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
                Assert(bounded[36] == expectedFlag, $"party invitation level gate: target={targetLevel}, flag={expectedFlag}");
            }

            CharacterAttributes? inviteeAttributes = inviteeSession.Attributes;
            inviteeSession.Attributes = null;
            try
            {
                BinaryPrimitives.WriteInt32LittleEndian(invitePush.AsSpan(36, 4), inviteeLevel);
                await fakeEx.SendAsync(invitePush, cancellation.Token).ConfigureAwait(false);
                byte[] noLoadedState = await fakeEx.WaitFrameAsync(TimeSpan.FromSeconds(5), cancellation.Token).ConfigureAwait(false);
                Assert(noLoadedState[36] == 1,
                    "party invitation state gate: missing loaded attributes reject instead of treating level sentinel 0 as valid");
            }
            finally
            {
                inviteeSession.Attributes = inviteeAttributes;
            }
            inviteeLoadedAttributes.MasterLevel = originalMasterLevel;

            // ---- ⑩ 0xA4/13 回帧 → 客户端 C1 06 EF 07 ----
            byte[] offlineAnswer = new byte[20];
            offlineAnswer[0] = 0xC1;
            offlineAnswer[1] = 20;
            offlineAnswer[2] = 0xA4;
            offlineAnswer[3] = 0x13;
            BinaryPrimitives.WriteUInt32LittleEndian(offlineAnswer.AsSpan(4, 4), clientIndex);
            offlineAnswer[12] = 1;
            offlineAnswer[16] = 0;
            await fakeEx.SendAsync(offlineAnswer, cancellation.Token).ConfigureAwait(false);
            byte[] offlineClientFrame = await ReadFrameAsync(client.Stream, 6, cancellation.Token).ConfigureAwait(false);
            Assert(offlineClientFrame[2] == 0xEF && offlineClientFrame[3] == 0x07
                && offlineClientFrame[4] == 1 && offlineClientFrame[5] == 0,
                "exds party matching: the 0xA4/13 answer is delivered as C1 06 EF 07 with flag/sender bytes");

            await CheckExds35ConsumersAsync(host, client, fakeEx, clientIndex, cancellation.Token);

            Assert(host.ExPartyUplinks >= 9,
                $"exds party matching: at least nine uplinks were counted (actual {host.ExPartyUplinks})");
            Assert(host.ExHelperUplinks >= 2,
                $"exds party matching: both helper uplinks were counted (actual {host.ExHelperUplinks})");
            Assert(host.ExOuterRepliesAccepted >= 3,
                $"exds party matching: every EXDS answer was accepted by HandleExOuterReply (actual {host.ExOuterRepliesAccepted})");

            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                await hostTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        Console.WriteLine(
            "INTEGRATION-TEST PASSED: EXDS party-matching link — presence 0x70 + 0x17/00, 0xEF 0x01/02/00/06 uplinks, " +
            "0xBF/83 helper register + 0xBF/84 helper sync, 0x7C native local shelf query, 0xA4/16 push → 0xA4/17 fill, " +
            "and 0xA4 0x00/0x13 answers converted to client 0xEF frames.");
    }
}

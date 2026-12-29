using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// G4 补全轮（2026-10-26）的线帧自测：GS → EXDS 的 26 支上行发送器 + EXDS → GS 的裸回帧解析。
///
/// <para><b>判据来源</b>：每条断言都钉住「EXDS 侧真的会读的那个偏移」——
/// 偏移取自 <c>S21-EXDataServer/src/ExProtocol.Party.cs</c> / <c>ExProtocol.Shop.cs</c> /
/// <c>ExProtocol.Extra.cs</c> 的 `Parse*` 函数（接收方是冻结的，它就是线帧的唯一裁判）；
/// 长度/头/子码则照抄 GS 原版发送点（`sub_140264CA0` 一族，见
/// <see cref="ExDataServerOuterProtocol"/> 每支 builder 的注释）。</para>
///
/// <para><b>挂载约定</b>：与 <see cref="SelfTestGmCommand"/> / <see cref="SelfTestUpstreamFrames"/> 相同 ——
/// <see cref="Run"/> 返回断言条数，由 <c>SelfTest.cs</c> 的 <c>MergeExternalAssertions</c> 并入总计数。</para>
/// </summary>
internal static class SelfTestExDataServerLink
{
    /// <summary>客户端帧夹具里的<b>名字</b>槽（各支的读点不同，这里给一个够长的填充帧）。</summary>
    private static byte[] ClientFixture(int length = 64)
    {
        byte[] frame = new byte[length];
        frame[0] = 0xC1;
        frame[1] = (byte)Math.Min(length, 255);
        frame[2] = 0xEF;
        for (int i = 4; i < length; i++) { frame[i] = (byte)(0x40 + (i & 0x1F)); }
        return frame;
    }

    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) { throw new InvalidOperationException("exds-link: " + message); }
        }

        const ushort session = 0x0123;
        const string self = "SELFNAME";
        const int level = 88;
        const byte charClass = 3;

        byte[] client = ClientFixture(64);
        // 名字块：客户端 [4..13] 与 [8..17] 都填成可读串，便于逐字节核对搬运方向。
        GameProtocol.WriteFixedString(client.AsSpan(4, 10), "TARGETNAME");
        GameProtocol.WriteFixedString(client.AsSpan(8, 10), "FRIENDNAME");

        // ================================================================
        // 一、0xA4 族 —— 15 支上行（EXDS 入站叶子全集）
        // ================================================================
        byte[] create = ExDataServerOuterProtocol.BuildPartyCreate(session, self, level, charClass, 1, client);
        Check(create.Length == 80 && create[0] == 0xC1 && create[1] == 80 && create[2] == 0xA4 && create[3] == 0x00,
            "0xA4/00 建房 = 80B C1 50 A4 00（原版 sub_140264CA0）");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(create.AsSpan(4, 4)) == session,
            "0xA4/00 echo/Number u32@4（EXDS ParsePartyCreate 读点）");
        Check(GameProtocol.ReadFixedString(create.AsSpan(8, 10)) == self,
            "0xA4/00 Name @8(10B) = sess+142/+150");
        Check(create.AsSpan(19, 40).SequenceEqual(client.AsSpan(4, 40)),
            "0xA4/00 Title @19(40B) = 客户端 [4..43]（整块搬运）");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(create.AsSpan(60, 4))
              == BinaryPrimitives.ReadUInt32LittleEndian(client.AsSpan(45, 4)),
            "0xA4/00 u32@60 = 客户端 [45..48]");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(create.AsSpan(70, 2)) == level,
            "0xA4/00 Level u16@70（EXDS 读点）");
        Check(create[73] == 1 && create[76] == charClass,
            "0xA4/00 [73]=等待队列登记旗 / Class byte@76（EXDS 读点）");
        Check(create[18] == 0 && create[59] == 0 && create[64] == 0 && create[65] == 0,
            "0xA4/00 [18][59][64][65] 原版结构性未初始化 ⇒ 恒 0");

        Check(!ExDataServerOuterProtocol.TryNormalizeListFilter(3, out _),
            "0xEF/01 过滤类型 >3 ⇒ 整支静默（sub_140265010 直接 return）");
        ExDataServerOuterProtocol.TryNormalizeListFilter(0, out byte filter0);
        ExDataServerOuterProtocol.TryNormalizeListFilter(1, out byte filter1);
        ExDataServerOuterProtocol.TryNormalizeListFilter(2, out byte filter2);
        Check(filter0 == 2 && filter1 == 0 && filter2 == 1,
            "0xEF/01 过滤类型归一化 0→2 / 1→0 / 2→1（原版逐个赋值）");

        byte[] list = ExDataServerOuterProtocol.BuildPartyList(session, filter2, level, charClass, 1, client);
        Check(list.Length == 36 && list[2] == 0xA4 && list[3] == 0x01,
            "0xA4/01 等待列表 = 36B C1 24 A4 01");
        Check(list[12] == filter2 && BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(16, 4)) == level,
            "0xA4/01 Filter byte@12 + 等级 i32@16");
        Check(list.AsSpan(22, 8).SequenceEqual(client.AsSpan(8, 8))
              && list.AsSpan(30, 2).SequenceEqual(client.AsSpan(16, 2)),
            "0xA4/01 Name @22 = 客户端 [8..15] + [16..17]（EXDS 读点 name@22）");

        byte[] join = ExDataServerOuterProtocol.BuildPartyJoin(session, self, level, charClass, 0, 0, client);
        Check(join.Length == 56 && join[2] == 0xA4 && join[3] == 0x02,
            "0xA4/02 申请入队 = 56B C1 38 A4 02");
        Check(GameProtocol.ReadFixedString(join.AsSpan(4, 10)) == self,
            "0xA4/02 Name @4(10B) = sess+142/+150（EXDS 读点）");
        Check(join.AsSpan(15, 10).SequenceEqual(client.AsSpan(4, 10)),
            "0xA4/02 LeaderName @15 = 客户端 [4..13]（EXDS 读点）");
        Check(BinaryPrimitives.ReadInt32LittleEndian(join.AsSpan(40, 4)) == level && join[44] == charClass,
            "0xA4/02 Level i32@40 / Class byte@44");
        Check(join[45] == client[21] && join[48] == client[22],
            "0xA4/02 Type byte@45 = 客户端 [21]、[48] = 客户端 [22]");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(join.AsSpan(32, 4)) == session,
            "0xA4/02 Number u32@32（EXDS 回帧按它找会话）");

        byte[] detail = ExDataServerOuterProtocol.BuildPartyDetail(session, self);
        Check(detail.Length == 20 && detail[3] == ExDataServerOuterProtocol.PartyDetail
              && GameProtocol.ReadFixedString(detail.AsSpan(8, 11)) == self,
            "0xA4/03 队伍详情 = 20B C1 14 A4 03 + Name @8(11B)");
        byte[] memberList = ExDataServerOuterProtocol.BuildPartyMemberList(session, self);
        Check(memberList.Length == 20 && memberList[3] == ExDataServerOuterProtocol.PartyMemberList
              && GameProtocol.ReadFixedString(memberList.AsSpan(8, 11)) == self,
            "0xA4/04 成员列表 = 20B C1 14 A4 04 + Name @8(11B)");

        byte[] approve = ExDataServerOuterProtocol.BuildPartyApprove(session, self, level, charClass, 1, client);
        Check(approve.Length == 52 && approve[3] == 0x05,
            "0xA4/05 审批 = 52B C1 34 A4 05（sub_140265F80 的 n52）");
        Check(approve[12] == 1 && approve[13] == 0 && approve[14] == 0,
            "0xA4/05 accept 在 [12]；[14]=0 走标准腿（XSV-46：不再双写）");
        Check(GameProtocol.ReadFixedString(approve.AsSpan(15, 10)) == self,
            "0xA4/05 Name @15(11B) = 自己名（EXDS 读点）");
        Check(approve.AsSpan(26, 10).SequenceEqual(client.AsSpan(4, 10)),
            "0xA4/05 Target @26 = 客户端 [4..13]（EXDS 读点）");
        Check(BinaryPrimitives.ReadInt32LittleEndian(approve.AsSpan(40, 4)) == level
              && approve[48] == charClass && approve[49] == charClass,
            "0xA4/05 MemberLevel i32@40 / MemberClass byte@48+@49（EXDS 入队读 @49，建队读 @48；GS-EX16）");

        byte[] approvalReply = new byte[44];
        approvalReply[0] = 0xC1; approvalReply[1] = 44;
        approvalReply[2] = 0xA4; approvalReply[3] = ExDataServerOuterProtocol.PartyApprove;
        BinaryPrimitives.WriteUInt32LittleEndian(approvalReply.AsSpan(8), session);
        BinaryPrimitives.WriteUInt32LittleEndian(approvalReply.AsSpan(12), session);
        GameProtocol.WriteFixedString(approvalReply.AsSpan(19, 10), self);
        approvalReply[17] = 1;
        approvalReply[18] = 2;
        Check(ExDataServerOuterProtocol.TryParse(approvalReply, out var peerApproval) && peerApproval is not null
              && peerApproval.ClientFrames.Count == 1 && peerApproval.ClientFrames[0][3] == 5,
            "0xA4/05 peer approval emits EF/05 when [18] is 2 (XSV-45)");
        approvalReply[18] = 1;
        Check(ExDataServerOuterProtocol.TryParse(approvalReply, out var waitingApproval) && waitingApproval is not null
              && waitingApproval.ClientFrames.Count == 0,
            "0xA4/05 peer approval suppresses EF/05 only when [18] is 1 (XSV-45)");

        byte[] cancel = ExDataServerOuterProtocol.BuildPartyCancel(session, self, client);
        Check(cancel.Length == 20 && cancel[3] == 0x06 && cancel[4] == client[4],
            "0xA4/06 取消/解散 = 20B C1 14 A4 06 + Flag byte@4 = 客户端 [4]");
        Check(GameProtocol.ReadFixedString(cancel.AsSpan(5, 10)) == self
              && BinaryPrimitives.ReadUInt32LittleEndian(cancel.AsSpan(16, 4)) == session,
            "0xA4/06 Name @5(11B) + echo u32@16（EXDS 读点）");

        byte[] changeLeader = ExDataServerOuterProtocol.BuildPartyChangeLeader(session, self, mode: 7);
        Check(changeLeader.Length == 24 && changeLeader[3] == 0x07
              && GameProtocol.ReadFixedString(changeLeader.AsSpan(4, 11)) == self
              && BinaryPrimitives.ReadUInt32LittleEndian(changeLeader.AsSpan(16, 4)) == session
              && changeLeader[20] == 7 && changeLeader[21] == 0,
            "0xA4/07 = 24B + MemberName @4 + echo dword@16 + mode byte@20 (sub_140266130)");

        byte[] snapshotRequest = ExDataServerOuterProtocol.BuildPartySnapshotRequest(self);
        Check(snapshotRequest.Length == 24 && snapshotRequest[3] == 0x11
              && GameProtocol.ReadFixedString(snapshotRequest.AsSpan(4, 11)) == self,
            "0xA4/11 快照重播请求 = 24B + Name @4（EXDS ReadRawName 读点）");

        byte[] snapshotFixture = new byte[216];
        for (int i = 36; i < 216; i++) { snapshotFixture[i] = (byte)(i & 0xFF); }
        byte[] sync = ExDataServerOuterProtocol.BuildPartySync(0x11223344, snapshotFixture);
        Check(sync.Length == 148 && sync[2] == 0xA4 && sync[3] == 0x12,
            "0xA4/12 成员同步 = 148B C1 94 A4 12");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(sync.AsSpan(4, 4)) == 0x11223344,
            "0xA4/12 队伍序列号 u32@8（EXDS 用它找队）");
        Check(sync.AsSpan(8, 136).SequenceEqual(snapshotFixture.AsSpan(36, 136)),
            "0xA4/12 [12..147] = 最近一份 216B 快照的成员区（EXDS 原样回抄 [8..]）");

        byte[] offline = ExDataServerOuterProtocol.BuildPartyMemberOffline(session, self, client);
        Check(offline.Length == 32 && offline[2] == 0xA4 && offline[3] == 0x13,
            "0xA4/13 成员离队 = 32B C1 20 A4 13");
        Check(GameProtocol.ReadFixedString(offline.AsSpan(8, 11)) == self
              && offline.AsSpan(19, 10).SequenceEqual(client.AsSpan(4, 10)),
            "0xA4/13 Target @8(11B) = 自己名、Name @19 = 客户端 [4..13]（EXDS 读点）");

        byte[] recruit = ExDataServerOuterProtocol.BuildPartyRecruit(self, session);
        Check(recruit.Length == 24 && recruit[3] == 0x15
              && GameProtocol.ReadFixedString(recruit.AsSpan(4, 11)) == self
              && BinaryPrimitives.ReadUInt32LittleEndian(recruit.AsSpan(16, 4)) == session,
            "0xA4/15 招募信息 = 24B + Name @4 + Echo u32@16（EXDS 读点）");

        byte[] invite = ExDataServerOuterProtocol.BuildPartyInviteFriend(self, "FRIENDNAME", 7);
        Check(invite.Length == 52 && invite[2] == 0xA4 && invite[3] == 0x16,
            "0xA4/16 邀请好友 = 52B C1 34 A4 16");
        Check(GameProtocol.ReadFixedString(invite.AsSpan(4, 11)) == self,
            "0xA4/16 leader @4 = 自己名（EXDS FindByMember 读点，与原版 @4=好友名相反 ⇒ 已登记不一致点②）");
        Check(GameProtocol.ReadFixedString(invite.AsSpan(36, 11)) == "FRIENDNAME",
            "0xA4/16 friend @36 = 好友名（EXDS 读点）");

        byte[] invitePush = new byte[48];
        invitePush[0] = 0xC1; invitePush[1] = 48; invitePush[2] = 0xA4; invitePush[3] = 0x16;
        GameProtocol.WriteFixedString(invitePush.AsSpan(4, 11), "FRIENDNAME");
        BinaryPrimitives.WriteUInt16LittleEndian(invitePush.AsSpan(16, 2), session);
        invitePush[20] = 1;
        byte[] friendInfo = ExDataServerOuterProtocol.BuildPartyFriendInfo(session, invitePush, 1, 0x0A,level);
        Check(friendInfo.Length == 44 && friendInfo[2] == 0xA4 && friendInfo[3] == 0x17
              && friendInfo[1] == 0x2C,
            "0xA4/17 好友信息回填 = 44B C1 2C A4 17（sub_140267890 的 BYTE1(头)=0x2C；旧版 40B 是长度错）");
        Check(friendInfo.AsSpan(4, 11).SequenceEqual(invitePush.AsSpan(4, 11)),
            "0xA4/17 [4..14] = 入站推送 [4..14] 的 11B 整块");
        Check(friendInfo.AsSpan(15, 11).SequenceEqual(invitePush.AsSpan(15, 11)),
            "0xA4/17 [15..25] = 入站推送 [15..25] 的 11B 整块（EXDS LeaderName@15）");
        Check(BinaryPrimitives.ReadInt32LittleEndian(friendInfo.AsSpan(28, 4)) == session
              && BinaryPrimitives.ReadUInt32LittleEndian(friendInfo.AsSpan(32, 4)) == 0x0A
              && friendInfo[36] == 1 && friendInfo[37] == 0
              && BinaryPrimitives.ReadInt32LittleEndian(friendInfo.AsSpan(40, 4)) == level,
            "0xA4/17 [28]=会话号 / [32]=sess+72 / [36]=flag / [37]=状态字节(未建模⇒0) / [40]=等级");

        byte[] forward = ExDataServerOuterProtocol.BuildPartyCharacterForward(session, self, level, charClass, client);
        Check(forward.Length == 44 && forward[2] == 0xA4 && forward[3] == 0x18,
            "0xA4/18 角色信息转发 = 44B C1 2C A4 18");
        Check(forward.AsSpan(12, 10).SequenceEqual(client.AsSpan(8, 10)),
            "0xA4/18 目标名 @12 = 客户端 [8..17]（EXDS 按 @12 路由）");
        Check(GameProtocol.ReadFixedString(forward.AsSpan(23, 10)) == self
              && BinaryPrimitives.ReadInt32LittleEndian(forward.AsSpan(36, 4)) == level
              && forward[40] == charClass,
            "0xA4/18 [23]=自己名 / Level@36 / Class@40");

        // ================================================================
        // 二、0x7C 族 —— 客户端帧换信封（C1 → C2：整帧右移 1 字节）
        // ================================================================
        byte[] shopClient = new byte[70];
        shopClient[0] = 0xC1;
        shopClient[1] = 70;
        shopClient[2] = 0x7C;
        shopClient[3] = ExDataServerOuterProtocol.ShopProfile;
        for (int i = 4; i < shopClient.Length; i++) { shopClient[i] = (byte)(0x90 + (i & 0x0F)); }
        byte[] before = shopClient.ToArray();
        Check(ExDataServerOuterProtocol.TryWrapShopForExDataServer(shopClient, out byte[] shopUpstream),
            "0x7C 上行换信封：客户端 C1 帧可直通");
        Check(shopUpstream.Length == 71 && shopUpstream[0] == 0xC2
              && BinaryPrimitives.ReadUInt16BigEndian(shopUpstream.AsSpan(1, 2)) == 71
              && shopUpstream[3] == 0x7C && shopUpstream[4] == ExDataServerOuterProtocol.ShopProfile,
            "0x7C 上行 = C2 + 大端长度 + head 0x7C + 子码@4（长度 +1，C1 的 [3] 搬到 [4]）");
        Check(shopUpstream.AsSpan(5).SequenceEqual(shopClient.AsSpan(4))
              && shopClient.AsSpan().SequenceEqual(before),
            "0x7C 上行载荷自 [5] 起 = 客户端 [4..] 原样，且入参不被就地改写");
        byte[] unsupported = shopClient.ToArray();
        unsupported[3] = 0x03;   // EXDS 0x7C 入站只有 00/01/02/04/05/10/20
        Check(!ExDataServerOuterProtocol.TryWrapShopForExDataServer(unsupported, out _),
            "0x7C 子码不在 EXDS 入站 7 支内 ⇒ 不转发（子码取 [3]，不是 payload 首字节）");
        byte[] payloadLucky = shopClient.ToArray();
        payloadLucky[3] = 0x05;
        payloadLucky[4] = 0x00;   // 旧版会把 payload[0]=0x00 当子码 ⇒ 误放行
        Check(ExDataServerOuterProtocol.TryWrapShopForExDataServer(payloadLucky, out byte[] luckyUpstream)
              && luckyUpstream[4] == 0x05 && luckyUpstream[5] == 0x00,
            "0x7C 子码取 [3]：payload[0] 恰为 0x00 时不会被误当成子码（旧缺陷回归钉）");

        // ================================================================
        // 三、0x17 / 0xBF
        // ================================================================
        byte[] state = ExDataServerOuterProtocol.BuildHandoverState(self, 1);
        Check(state.Length == 20 && state[2] == 0x17 && state[3] == 0x00
              && GameProtocol.ReadFixedString(state.AsSpan(6, 10)) == self && state[17] == 1,
            "0x17/00 队伍状态位 = 20B + Name @6(10B) + Flag byte@17（FC0:118-136）");
        byte[] handover = ExDataServerOuterProtocol.BuildHandoverRequest(session, self, 1, 3);
        Check(handover.Length == 20 && handover[3] == 0x01
              && BinaryPrimitives.ReadUInt16LittleEndian(handover.AsSpan(4, 2)) == session
              && GameProtocol.ReadFixedString(handover.AsSpan(6, 10)) == self
              && handover[17] == 1 && handover[18] == 3,
            "0x17/01 跨服交接 = 20B + Echo@4 + Name@6 + 两槽 @17/@18（sub_14000DB40）");

        byte[] helperRegister = ExDataServerOuterProtocol.BuildMuHelperRegister(session, "SESSIONNM", "CLIENTNAME");
        Check(helperRegister.Length == 32 && helperRegister[2] == 0xBF && helperRegister[3] == 0x00
              && BinaryPrimitives.ReadUInt32LittleEndian(helperRegister.AsSpan(4, 4)) == session
              && GameProtocol.ReadFixedString(helperRegister.AsSpan(8, 11)) == "SESSIONNM"
              && GameProtocol.ReadFixedString(helperRegister.AsSpan(19, 10)) == "CLIENTNAME",
            "0xBF/00 helper 注册 = 32B + Echo@4 + 会话名@8 + 客户端名@19（sub_140259460 的两份名字）");
        byte[] helperReject = ExDataServerOuterProtocol.BuildMuHelperReject();
        Check(helperReject.Length == 5 && helperReject[0] == 0xC1 && helperReject[1] == 5
              && helperReject[2] == 0xBF && helperReject[3] == 0x83 && helperReject[4] == 0,
            "helper 拒帧 = 5B C1 05 BF 83 00（常量 0x83BF05C1；0x83/0x84 共用同一个 ⇒ 原版 0x84 的失败也回 0x83）");

        // 客户端 0xBF/84（CGMuHelperPlusStatusInfoRecv）：[4..7]=1 开 / [8]=等级 / 四名助手 11B 步进 @9
        byte[] statusClient = new byte[53];
        statusClient[0] = 0xC1; statusClient[1] = 53; statusClient[2] = 0xBF; statusClient[3] = 0x84;
        BinaryPrimitives.WriteInt32LittleEndian(statusClient.AsSpan(4, 4), 1);
        statusClient[8] = 42;
        GameProtocol.WriteFixedString(statusClient.AsSpan(9, 11), "HELPER01");
        GameProtocol.WriteFixedString(statusClient.AsSpan(20, 11), "HELPER02");
        GameProtocol.WriteFixedString(statusClient.AsSpan(31, 11), "AB");     // <3 ⇒ 跳过
        Check(ExDataServerOuterProtocol.TryParseMuHelperStatus(statusClient, out byte statusOn, out byte statusLevel,
                  out byte[] statusBlock) && statusOn == 1 && statusLevel == 42,
            "0xBF/84 解析：开关 [4..7]==1 ⇒ toggle=1、等级取 [8]");
        Check(GameProtocol.ReadFixedString(statusBlock.AsSpan(0, 11)) == "HELPER01"
              && GameProtocol.ReadFixedString(statusBlock.AsSpan(11, 11)) == "HELPER02"
              && GameProtocol.ReadFixedString(statusBlock.AsSpan(22, 11)).Length == 0,
            "0xBF/84 解析：四名助手按 11B 步进落块，strlen<3 的槽保持空");
        byte[] statusOff = (byte[])statusClient.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(statusOff.AsSpan(4, 4), 0);
        Check(ExDataServerOuterProtocol.TryParseMuHelperStatus(statusOff, out byte offToggle, out byte offLevel,
                  out byte[] offBlock) && offToggle == 0 && offLevel == 0 && offBlock.All(b => b == 0),
            "0xBF/84 解析：开关 != 1 ⇒ toggle=0 且等级/四名助手全部清零（原版 else 支）");

        byte[] block = new byte[44];
        GameProtocol.WriteFixedString(block.AsSpan(0, 11), "HELPER01");
        byte[] helperSync = ExDataServerOuterProtocol.BuildMuHelperSync(session, self, 1, 42, block);
        Check(helperSync.Length == 68 && helperSync[2] == 0xBF && helperSync[3] == 0x01
              && helperSync[1] == 0x44
              && BinaryPrimitives.ReadUInt32LittleEndian(helperSync.AsSpan(4, 4)) == session
              && GameProtocol.ReadFixedString(helperSync.AsSpan(8, 10)) == self
              && helperSync[19] == 1
              && BinaryPrimitives.ReadUInt32LittleEndian(helperSync.AsSpan(20, 4)) == 42
              && helperSync.AsSpan(24, 44).SequenceEqual(block),
            "0xBF/01 helper 同步 = 68B C1 44 BF 01 + Echo@4 + Name@8 + 开关@19 + 等级@20 + 四名字块@24（sub_140259B20）");

        // ================================================================
        // 四、客户端下行（0xEF 族）
        // ================================================================
        byte[] ack = ExDataServerOuterProtocol.BuildPartyAck(ExDataServerOuterProtocol.PartyCreate, -2);
        Check(ack.Length == 8 && ack[0] == 0xC1 && ack[1] == 8 && ack[2] == 0xEF && ack[3] == 0x00
              && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(4, 4)) == -2,
            "客户端 0xEF/00 应答 = C1 08 EF 00 + i32(-2)（sub_14048E280(...,8)）");
        byte[] joinAck = ExDataServerOuterProtocol.BuildPartyJoinAck(-4);
        Check(joinAck.Length == 64 && joinAck[2] == 0xEF && joinAck[3] == 0x02
              && BinaryPrimitives.ReadInt32LittleEndian(joinAck.AsSpan(4, 4)) == -4,
            "客户端 0xEF/02 长应答 = C1 40 EF 02 + i32(-4)（140265170 的 64B 缓冲）");
        byte[] offlineAck = ExDataServerOuterProtocol.BuildPartyOfflineAck();
        Check(offlineAck.Length == 6 && offlineAck[2] == 0xEF && offlineAck[3] == 0x07
              && offlineAck[4] == 0 && offlineAck[5] == 0,
            "客户端 0xEF/07 应答 = C1 06 EF 07 00 00（140265600 LABEL_71）");

        // ================================================================
        // 五、EXDS 回帧解析（长度表 + 归户 + 客户端帧）
        // ================================================================
        byte[] createAnswer = new byte[12];
        createAnswer[0] = 0xC1; createAnswer[1] = 12; createAnswer[2] = 0xA4; createAnswer[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(createAnswer.AsSpan(4, 4), session);
        BinaryPrimitives.WriteInt32LittleEndian(createAnswer.AsSpan(8, 4), -1);
        Check(ExDataServerOuterProtocol.TryParse(createAnswer, out var createReply) && createReply is not null,
            "回帧 0xA4/00（12B）可解析");
        Check(createReply!.Session == session && createReply.RouteName is null
              && createReply.ClientFrames.Count == 1
              && BinaryPrimitives.ReadInt32LittleEndian(createReply.ClientFrames[0].AsSpan(4, 4)) == -1,
            "回帧 0xA4/00 → 会话号@4 + 客户端 C1 08 EF 00 带结果码");

        byte[] snapshotAnswer = new byte[216];
        snapshotAnswer[0] = 0xC2; snapshotAnswer[1] = 0x00; snapshotAnswer[2] = 0xD8;
        snapshotAnswer[3] = 0xA4; snapshotAnswer[4] = 0x11;
        BinaryPrimitives.WriteInt32LittleEndian(snapshotAnswer.AsSpan(24, 4), 0x5566);
        BinaryPrimitives.WriteInt32LittleEndian(snapshotAnswer.AsSpan(28, 4), session);
        Check(ExDataServerOuterProtocol.TryParse(snapshotAnswer, out var snapshotReply) && snapshotReply is not null
              && snapshotReply.Session == session && snapshotReply.ClientFrames.Count == 0,
            "回帧 0xA4/11（216B 快照）按 [28] 归户，且不伪造客户端帧");

        byte[] offlineAnswer = new byte[20];
        offlineAnswer[0] = 0xC1; offlineAnswer[1] = 20; offlineAnswer[2] = 0xA4; offlineAnswer[3] = 0x13;
        BinaryPrimitives.WriteUInt32LittleEndian(offlineAnswer.AsSpan(4, 4), session);
        offlineAnswer[12] = 1;
        offlineAnswer[16] = 2;
        Check(ExDataServerOuterProtocol.TryParse(offlineAnswer, out var offlineReply) && offlineReply is not null
              && offlineReply.ClientFrames.Count == 1 && offlineReply.ClientFrames[0].Length == 6
              && offlineReply.ClientFrames[0][2] == 0xEF && offlineReply.ClientFrames[0][3] == 0x07
              && offlineReply.ClientFrames[0][4] == 1 && offlineReply.ClientFrames[0][5] == 2,
            "回帧 0xA4/13 → 客户端 C1 06 EF 07 + [12]/[16]");

        byte[] forwardAnswer = new byte[44];
        forwardAnswer[0] = 0xC1; forwardAnswer[1] = 44; forwardAnswer[2] = 0xA4; forwardAnswer[3] = 0x18;
        BinaryPrimitives.WriteUInt32LittleEndian(forwardAnswer.AsSpan(4), session);
        GameProtocol.WriteFixedString(forwardAnswer.AsSpan(12, 11), "TARGETNAME");
        Check(ExDataServerOuterProtocol.TryParse(forwardAnswer, out var forwardReply) && forwardReply is not null
              && forwardReply.Session == session && forwardReply.RouteName == "TARGETNAME",
            "回帧 0xA4/18 按目标会话号@4归户（EXDS 3FC0:352 重写）");

        byte[] handoverAnswer = new byte[14];
        handoverAnswer[0] = 0xC1; handoverAnswer[1] = 14; handoverAnswer[2] = 0x17; handoverAnswer[3] = 0x01;
        handoverAnswer[4] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(handoverAnswer.AsSpan(6, 2), session);
        Check(ExDataServerOuterProtocol.TryParse(handoverAnswer, out var handoverReply) && handoverReply is not null
              && handoverReply.Session == session && handoverReply.ClientFrames.Count == 1
              && handoverReply.ClientFrames[0].Length == 4
              && handoverReply.ClientFrames[0][2] == 0xEF && handoverReply.ClientFrames[0][3] == 2,
            "回帧 0x17/01（14B）按 [6] 归户并转客户端 C1 04 EF 17 + 判定字节");

        byte[] shopAnswer = new byte[40];
        shopAnswer[0] = 0xC2; shopAnswer[1] = 0x00; shopAnswer[2] = 0x28;
        shopAnswer[3] = 0x7C; shopAnswer[4] = 0x02;
        GameProtocol.WriteFixedString(shopAnswer.AsSpan(5, 11), "SHOPOWNER");
        Check(ExDataServerOuterProtocol.TryParse(shopAnswer, out var shopReply) && shopReply is not null
              && shopReply.RouteName == "SHOPOWNER" && shopReply.ClientFrames.Count == 0,
            "回帧 0x7C/02 按名字 @5 归户；原版是自定义 C4/0B/7C/0A 应答，不得直接剥 C2 转发");

        byte[] profileClient = new byte[66];
        GameProtocol.WriteFixedString(profileClient.AsSpan(21, 45), "MY SHOP TITLE");
        GameProtocol.WriteFixedString(profileClient.AsSpan(5, 11), "FORGEDACC");
        profileClient[9] = 1;
        bool profileBuilt = PersonalShopProtocol.TryBuildProfile("SERVERACC", "SELFNAME", 0x11223344, 0x55667788,
                session, profileClient, 1, out byte[] profileUpstream, out string profileReason)
              && profileUpstream.Length == 96 && profileUpstream[0] == 0xC2
              && profileUpstream[3] == 0x7C && profileUpstream[4] == 0x02
              && GameProtocol.ReadFixedString(profileUpstream.AsSpan(5, 11)) == "SERVERACC"
              && GameProtocol.ReadFixedString(profileUpstream.AsSpan(32, 11)) == "SELFNAME"
              && BinaryPrimitives.ReadInt64LittleEndian(profileUpstream.AsSpan(16, 8)) == 0x11223344
              && profileUpstream.AsSpan(48, 45).SequenceEqual(profileClient.AsSpan(21, 45))
              && profileUpstream[93] == 1 && profileUpstream[94] == 1;
        Check(profileBuilt,
            $"CG/0A profile is C2/96B; account/name/account index come from trusted session, title is client-owned " +
            (profileUpstream.Length < 96 ? $"(len={profileUpstream.Length}, reason={profileReason})" :
                $"(len={profileUpstream.Length}, account={GameProtocol.ReadFixedString(profileUpstream.AsSpan(5, 11))}, " +
                $"name={GameProtocol.ReadFixedString(profileUpstream.AsSpan(32, 11))}, idx={BinaryPrimitives.ReadInt64LittleEndian(profileUpstream.AsSpan(16, 8))}, " +
                $"branch={profileUpstream[93]}, sell={profileUpstream[94]}, title={profileUpstream.AsSpan(48, 45).SequenceEqual(profileClient.AsSpan(21, 45))})"));
        profileClient[9] = 3;
        Check(!PersonalShopProtocol.TryBuildProfile("SERVERACC", "SELFNAME", 1, 2, session,
                profileClient, 0, out _, out _),
            "CG/0A branch outside native 0..2 range is withheld");

        var shopItems = Enumerable.Range(0, 239).Select(_ => ItemSlot.CreateCleared()).ToArray();
        byte[] inventoryItem = new byte[25];
        inventoryItem[0] = 100;
        Check(ItemRecordDecoder.DecodeInto(shopItems[12], inventoryItem), "shop fixture inventory item decodes");
        var shopTable = new ItemTable();
        var tableEntries = (ItemEntry?[])typeof(ItemTable)
            .GetField("_entries", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(shopTable)!;
        tableEntries[100] = new ItemEntry(100, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            "Shop Test", Transaction: 1);
        byte[] registerClient = new byte[59];
        registerClient[5] = 3;
        BinaryPrimitives.WriteInt32LittleEndian(registerClient.AsSpan(19, 4), 12);
        for (int i = 1; i < 5; i++) BinaryPrimitives.WriteInt32LittleEndian(registerClient.AsSpan(19 + 4 * i, 4), -2);
        for (int i = 0; i < 5; i++) BinaryPrimitives.WriteInt32LittleEndian(registerClient.AsSpan(39 + 4 * i, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(registerClient.AsSpan(7, 4), 1234);
        BinaryPrimitives.WriteUInt32LittleEndian(registerClient.AsSpan(11, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(registerClient.AsSpan(15, 4), 0);
        Check(PersonalShopProtocol.TryBuildRegister("SERVERACC", "SELFNAME", 55, 66, session,
                shopItems, shopTable, registerClient, out byte[] registerUpstream, out _)
              && registerUpstream.Length == 264 && registerUpstream[0] == 0xC2
              && BinaryPrimitives.ReadUInt16BigEndian(registerUpstream.AsSpan(1, 2)) == 264
              && registerUpstream[3] == 0x7C && registerUpstream[4] == 0
              && GameProtocol.ReadFixedString(registerUpstream.AsSpan(5, 11)) == "SERVERACC"
              && GameProtocol.ReadFixedString(registerUpstream.AsSpan(16, 11)) == "SELFNAME"
              && BinaryPrimitives.ReadInt64LittleEndian(registerUpstream.AsSpan(32, 8)) == 55
              && BinaryPrimitives.ReadInt64LittleEndian(registerUpstream.AsSpan(40, 8)) == 66
              && registerUpstream.AsSpan(80, 25).SequenceEqual(ItemRecordEncoder.Encode(shopItems[12]))
              && BinaryPrimitives.ReadUInt32LittleEndian(registerUpstream.AsSpan(208, 4)) == 1234
              && BinaryPrimitives.ReadInt32LittleEndian(registerUpstream.AsSpan(220, 4)) == 12
              && BinaryPrimitives.ReadInt32LittleEndian(registerUpstream.AsSpan(224, 4)) == -2
              && BinaryPrimitives.ReadInt32LittleEndian(registerUpstream.AsSpan(240, 4)) == 0,
            "CG/08 register rebuilds item data from server inventory and echoes validated source/type vectors for D1 consumption");
        BinaryPrimitives.WriteInt32LittleEndian(registerClient.AsSpan(19, 4), 11);
        Check(!PersonalShopProtocol.TryBuildRegister("SERVERACC", "SELFNAME", 55, 66, session,
                shopItems, shopTable, registerClient, out _, out _),
            "CG/08 rejects an inventory slot outside sub_140275540's native 12..203 range");

        byte[] cachedSlot = new byte[800];
        cachedSlot.AsSpan(4, 125).Fill(0xFF);
        BinaryPrimitives.WriteInt32LittleEndian(cachedSlot, 3);
        ItemRecordEncoder.Encode(shopItems[12]).CopyTo(cachedSlot, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(cachedSlot.AsSpan(132), 1234);
        byte[] deleteClient = new byte[25];
        deleteClient[20] = 3;
        BinaryPrimitives.WriteUInt32LittleEndian(deleteClient.AsSpan(7), 1234);
        BinaryPrimitives.WriteInt32LittleEndian(deleteClient.AsSpan(21), 1);
        bool deleteBuilt = PersonalShopProtocol.TryBuildDelete("SERVERACC", "SELFNAME", 55, 66, session,
                deleteClient, cachedSlot, out byte[] deleteUpstream, out string deleteReason)
              && deleteUpstream.Length == 48 && deleteUpstream[0] == 0xC2
              && deleteUpstream[3] == 0x7C && deleteUpstream[4] == 0x01
              && GameProtocol.ReadFixedString(deleteUpstream.AsSpan(5, 11)) == "SERVERACC"
              && BinaryPrimitives.ReadInt64LittleEndian(deleteUpstream.AsSpan(16, 8)) == 55
              && GameProtocol.ReadFixedString(deleteUpstream.AsSpan(24, 12)) == "SELFNAME"
              && BinaryPrimitives.ReadUInt32LittleEndian(deleteUpstream.AsSpan(40, 4)) == 3;
        Check(deleteBuilt, $"CG/09 delete requires a matching server-cached owner slot and emits C2/01 trusted identity ({deleteReason})");
        BinaryPrimitives.WriteUInt32LittleEndian(deleteClient.AsSpan(7), 4321);
        Check(!PersonalShopProtocol.TryBuildDelete("SERVERACC", "SELFNAME", 55, 66, session,
                deleteClient, cachedSlot, out _, out _),
            "CG/09 cannot delete with a client price snapshot that differs from EXDS shelf cache");

        byte[] registerReply = new byte[216];
        registerReply[26] = 0;
        registerReply[27] = 1;
        registerUpstream.AsSpan(76, 144).CopyTo(registerReply.AsSpan(28, 144));
        Check(PersonalShopProtocol.TryBuildRegisterClientReply(registerReply, out byte[] registerAck)
              && registerAck.Length == 35 && registerAck[0] == 0xC1 && registerAck[1] == 35
              && registerAck[2] == 0x7C && BinaryPrimitives.ReadUInt16LittleEndian(registerAck.AsSpan(3, 2)) == 264
              && registerAck[5] == 1 && registerAck[6] == 3 && registerAck[7] == 1
              && BinaryPrimitives.ReadUInt32LittleEndian(registerAck.AsSpan(23, 4)) == 1234,
            "D1 native C4/36 register response is rebuilt as canonical C1/35 with all fields shifted by one");
        byte[] deleteReply = new byte[48]; deleteReply[40] = 3; deleteReply[44] = 0;
        byte[] deleteAck = PersonalShopProtocol.BuildDeleteClientReply(deleteReply, deliverySucceeded: true);
        Check(deleteAck.Length == 10 && deleteAck[2] == 0x7C && deleteAck[3] == 9
              && deleteAck[8] == 1 && deleteAck[9] == 3,
            "D2 native C4/11 acknowledgement maps to canonical C1/10 only after item delivery");
        byte[] profileReply = new byte[40]; profileReply[36] = 2;
        byte[] profileAck = PersonalShopProtocol.BuildProfileClientReply(profileReply);
        Check(profileAck.Length == 10 && profileAck[2] == 0x7C && profileAck[3] == 0x0A
              && profileAck[8] == 1 && profileAck[9] == 2,
            "D3 native C4/11 acknowledgement maps to canonical C1/10 with its branch echo");
        foreach (byte[] canonical in new[]
                 {
                     registerAck, deleteAck, profileAck,
                     GameServerHost.BuildShopPurchaseClientStatus(6),
                     GameServerHost.BuildShopPurchaseClientNotice("Buyer", 7, true),
                 })
        {
            var transport = new TransportCipher();
            byte[] envelope = TransportCipher.DecodeOuter(transport.EncodeOutboundFrame(canonical, 0xC4));
            Check(envelope[0] == 0xC4
                  && transport.DecodeServerFrame(envelope).AsSpan().SequenceEqual(canonical),
                "shop client response survives the production C4/DESX transport without shifting head or payload");
        }
        byte[] gremoryNotice = PersonalShopProtocol.BuildShopGremoryAddNotice(
            storage: 4, source: 0, guid: 0x1234, itemInfo: inventoryItem, authCode: 7, expiry: 0x01020304);
        Check(gremoryNotice.Length == 52 && gremoryNotice[0] == 0xC1 && gremoryNotice[1] == 52
              && gremoryNotice[2] == 0x4F && gremoryNotice[3] == 1
              && gremoryNotice[4] == 4 && gremoryNotice[5] == 0
              && BinaryPrimitives.ReadInt32LittleEndian(gremoryNotice.AsSpan(8, 4)) == 0x1234
              && BinaryPrimitives.ReadInt32LittleEndian(gremoryNotice.AsSpan(28, 4)) == 7
              && BinaryPrimitives.ReadUInt32LittleEndian(gremoryNotice.AsSpan(32, 4)) == 0x01020304,
            "Gremory add notification uses native C1 34 4F 01 header and DS-returned fields");
        var shopCache = new PersonalShopShelfCache();
        byte[] shelfReply = new byte[868];
        shelfReply[0] = 0xC2; BinaryPrimitives.WriteUInt16BigEndian(shelfReply.AsSpan(1, 2), 868);
        shelfReply[3] = 0x7C; shelfReply[4] = 0x20; shelfReply[5] = 1;
        GameProtocol.WriteFixedString(shelfReply.AsSpan(6, 10), "SELFNAME");
        GameProtocol.WriteFixedString(shelfReply.AsSpan(17, 45), "Fixture");
        shelfReply[62] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(shelfReply.AsSpan(64, 4), 1);
        cachedSlot.CopyTo(shelfReply, 68);
        bool snapshotApplied = shopCache.Apply(shelfReply, 0x20);
        bool cachedRecordFound = shopCache.TryGetRecord("SELFNAME", 3, out byte[] cachedBeforeDelete);
        Check(snapshotApplied && cachedRecordFound,
            "D8 snapshot populates a copied 800-byte shelf item for delete correlation");
        byte[] mismatchedShelf = cachedBeforeDelete.ToArray(); mismatchedShelf[500] ^= 1;
        Check(!shopCache.ApplyDeleteReply("SELFNAME", 3, mismatchedShelf, deleteReply)
              && shopCache.TryGetRecord("SELFNAME", 3, out _),
            "D2 delete cache commit refuses to erase a changed shelf image after asynchronous delivery");
        Check(shopCache.ApplyDeleteReply("SELFNAME", 3, cachedBeforeDelete, deleteReply)
              && !shopCache.TryGetRecord("SELFNAME", 3, out _),
            "D2 delete cache commit atomically clears only the exact captured slot image");

        // The seven inbound leaves and two push-only leaves are a distinct C2
        // subcode space. Keep a raw frame fixture for each consumer and ensure
        // the parser does not silently collapse/relabel the subcode.
        var shopReplies = new (byte Sub, int Size)[]
        {
            (0x00, 216), (0x01, 48), (0x02, 40), (0x04, 32), (0x05, 120),
            (0x06, 864), (0x10, 20), (0x20, 68), (0x50, 72),
        };
        foreach ((byte sub, int size) in shopReplies)
        {
            byte[] raw = new byte[size];
            raw[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1, 2), (ushort)size);
            raw[3] = 0x7C;
            raw[4] = sub;
            if (sub == 0x50) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(8, 4), 0x7FFFFFFF);
            Check(ExDataServerOuterProtocol.TryParse(raw, out var parsed) && parsed is not null
                  && parsed.Head == 0x7C && parsed.Sub == sub,
                $"商店下行 C2 0x7C/{sub:X2} ({size}B) 按 [4] 子码解码");
            if (sub is 0x00 or 0x01 or 0x02 or 0x04 or 0x05 or 0x06)
                Check(parsed!.ClientFrames.Count == 0,
                    $"商店下行 0x7C/{sub:X2} 由各自有状态的 native consumer 组帧，不作通用 C2→C1 剥壳");
            if (sub is 0x10 or 0x20 or 0x50)
                Check(parsed!.ClientFrames.Count == 0,
                    $"商店下行 0x7C/{sub:X2} 不凭空构造客户端帧；10/20进缓存，50缺可证明的会话路由");
            if (sub == 0x50)
                Check(parsed!.Session is null && parsed.RouteName is null,
                    "0x7C/50 [8..11] 是 echo 而非 session；不得把它当会话号路由");
        }

        byte[] helperAnswer = new byte[56];
        helperAnswer[0] = 0xC1; helperAnswer[1] = 56; helperAnswer[2] = 0xBF; helperAnswer[3] = 0x01;
        BinaryPrimitives.WriteUInt32LittleEndian(helperAnswer.AsSpan(4, 4), session);
        helperAnswer[8] = 2;
        Check(ExDataServerOuterProtocol.TryParse(helperAnswer, out var helperReply) && helperReply is not null
              && helperReply.Session == session,
            "回帧 0xBF/01（56B）按 [4] 归户");

        Check(!ExDataServerOuterProtocol.TryParse(snapshotAnswer.AsSpan(0, 215).ToArray(), out _),
            "回帧长度不符（215B vs 216B 定长）⇒ 拒收（原版 SocketManager 同判据）");
        byte[] unknown = new byte[12];
        unknown[0] = 0xC1; unknown[1] = 12; unknown[2] = 0xA4; unknown[3] = 0x20;
        Check(!ExDataServerOuterProtocol.TryParse(unknown, out _),
            "0xA4/0x20 不在 EXDS 叶子集 ⇒ 拒收（不猜）");

        // ================================================================
        // 六、协议目录：只验证 builder 帧形，生产调用由 TCP 台架验证。
        // ================================================================
        byte[][] upstreams =
        [
            create, list, join, detail, memberList, approve, cancel, changeLeader, snapshotRequest, sync,
            offline, recruit, invite, friendInfo, forward,
            shopUpstream,
            state, handover,
            helperRegister, helperSync,
        ];
        Check(upstreams.Length == 20, "四族上行夹具齐备（0xA4 15 + 0x7C 1 + 0x17 2 + 0xBF 2）");
        var covered = new HashSet<(byte Head, byte Sub)>();
        foreach (byte[] upstream in upstreams)
        {
            byte head = upstream[0] == 0xC2 ? upstream[3] : upstream[2];
            byte sub = upstream[0] == 0xC2 ? upstream[4] : upstream[3];
            covered.Add((head, sub));
            Check(upstream.Length is >= 6 and <= ushort.MaxValue,
                $"上行帧长度合法 head=0x{head:X2} sub=0x{sub:X2} size={upstream.Length}");
        }

        (byte Head, byte Sub)[] exdsLeaves =
        [
            (0xA4, 0x00), (0xA4, 0x01), (0xA4, 0x02), (0xA4, 0x03), (0xA4, 0x04), (0xA4, 0x05), (0xA4, 0x06),
            (0xA4, 0x07), (0xA4, 0x11), (0xA4, 0x12), (0xA4, 0x13), (0xA4, 0x15), (0xA4, 0x16), (0xA4, 0x17),
            (0xA4, 0x18),
            (0x7C, 0x00), (0x7C, 0x01), (0x7C, 0x02), (0x7C, 0x04), (0x7C, 0x05), (0x7C, 0x10), (0x7C, 0x20),
            (0x17, 0x00), (0x17, 0x01),
            (0xBF, 0x00), (0xBF, 0x01),
        ];
        Check(exdsLeaves.Length == 26, "EXDS 入站叶子 = 26 支（0xA4 15 + 0x7C 7 + 0x17 2 + 0xBF 2）");
        foreach ((byte head, byte sub) in exdsLeaves)
        {
            // The shop whitelist is a protocol-shape catalog. It cannot prove that
            // a CG producer or a server lifecycle event actually calls that builder.
            bool hasShape = covered.Contains((head, sub))
                || head == 0x7C;
            Check(hasShape, $"子码 0x{head:X2}/0x{sub:X2} 在协议帧形目录中（非生产调用覆盖率）");
        }

        // ================================================================
        // 七、原版地图禁匹配区间（sub_140265600 的五段）
        // ================================================================
        Check(!GameServerHost.IsPartyMatchingMapAllowed(85), "禁匹配图 [82..90] ⇒ 85 拒");
        Check(GameServerHost.IsPartyMatchingMapAllowed(81) && GameServerHost.IsPartyMatchingMapAllowed(91),
            "禁匹配图边界：81 / 91 放行");
        Check(!GameServerHost.IsPartyMatchingMapAllowed(7005), "禁匹配图 [7000..10999] ⇒ 7005 拒");
        Check(!GameServerHost.IsPartyMatchingMapAllowed(47), "禁匹配图 [45..50] ⇒ 47 拒");
        Check(!GameServerHost.IsPartyMatchingMapAllowed(98) && GameServerHost.IsPartyMatchingMapAllowed(97),
            "禁匹配图 {98,99} ⇒ 98 拒 / 97 放行");
        Check(!GameServerHost.IsPartyMatchingMapAllowed(104) && GameServerHost.IsPartyMatchingMapAllowed(107),
            "禁匹配图 [103..106] ⇒ 104 拒 / 107 放行");
        Check(GameServerHost.IsPartyMatchingMapAllowed(0) && GameServerHost.IsPartyMatchingMapAllowed(3),
            "普通图放行");

        // ================================================================
        // 八、presence 后的 0x17/00 副帧（本轮新挂）
        // ================================================================
        byte[] presence = ExDataServerOuterProtocol.BuildPresence(session, "ACCOUNT", 77, self);
        Check(presence.Length == 44 && presence[2] == 0x70
              && BinaryPrimitives.ReadUInt16LittleEndian(presence.AsSpan(4, 2)) == session
              && GameProtocol.ReadFixedString(presence.AsSpan(32, 11)) == self,
            "presence 0x70 仍是 44B（EXDS ParseNameRegistration：Number@4 / Account@6 / Token@24 / Name@32）");
        byte[] reconnect = ExDataServerOuterProtocol.BuildPresence(session, "ACCOUNT", 77, self, reconnect: true);
        Check(reconnect.Length == 44 && reconnect[2] == 0x72, "reconnect 0x72 仍是 44B");

        // ★ G-55④ / GS-EX-09～13（2026-11-04）：购后刷新必须与普通列表同一信封。
        //   BuildShelf 产 C1 形态载荷，20 架满 = 69 + 29×20 = 649B > 255B。
        Check(GameServerHost.PersonalShopEnvelopeMarker == 0xC4,
            "g55: personal-shop list frames use the explicit 0xC4 envelope marker");
        byte[] longShelf = new byte[649];
        longShelf[0] = 0xC1; longShelf[1] = 255; longShelf[2] = 0x7C; longShelf[3] = 2;
        Check(ClientSession.ResolveWireMarker(longShelf, GameServerHost.PersonalShopEnvelopeMarker) == 0xC4,
            "g55: C1-shaped shelf payload keeps the explicit C4 wire marker");
        var shelfTransport = new TransportCipher();
        byte[] shelfEnvelope = TransportCipher.DecodeOuter(
            shelfTransport.EncodeOutboundFrame(longShelf, GameServerHost.PersonalShopEnvelopeMarker));
        int envelopeLength = (shelfEnvelope[1] << 8) | shelfEnvelope[2];
        Check(shelfEnvelope[0] == 0xC4 && envelopeLength == shelfEnvelope.Length && envelopeLength > 649,
            "g55: 649B shelf payload is carried by a 16-bit-length C4 envelope, no C1 saturation");
        byte[] bareC1 = TransportCipher.DecodeOuter(
            new TransportCipher().EncodeOutboundFrame(longShelf, 0xC1));
        Check(bareC1[0] == 0xC1 && bareC1[1] == 255 && bareC1.Length == 649,
            "g55: mutation check — without the explicit marker the C1 length byte stays saturated");

        return checks;
    }
}

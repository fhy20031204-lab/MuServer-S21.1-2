using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MuServer.GameServer;

internal static partial class IntegrationSelfTest
{
    internal static async Task RunGuildDataServerProtocolTestAsync()
    {
        byte[] mark = Enumerable.Range(0, 32).Select(i => (byte)(0xA0 + i)).ToArray();
        byte[] request = GuildDataServerProtocol.BuildCreateRequest(0x5A31, "GuildA", "MasterA", 7, mark);
        Assert(request.Length == 65 && request[0] == 0x38 && request[1] == 65
            && request[5] == 0xF9 && request[6] == 0 && request[7] == 0x30 && request[8] == 0xE0
            && request[9] == 0, "guild DS create request header");
        Assert(System.Text.Encoding.ASCII.GetString(request, 10, 8).TrimEnd('\0') == "GuildA"
            && request[18] == 0 && System.Text.Encoding.ASCII.GetString(request, 19, 11).TrimEnd('\0') == "MasterA"
            && request.AsSpan(30, 32).SequenceEqual(mark)
            && BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(62, 2)) == 0x5A31 && request[64] == 7,
            "guild DS create request fields match native offsets");

        // ★ G-15 深支：0x53 的三支配同一个 32B 信封，只差 [7]（一手 sub_140365390 常量
        //   14693120 = 0x00E03300 / 14692608 = 0x00E03100 的小端展开）。
        byte[] memberDel = GuildDataServerProtocol.BuildMembershipDelRequest(
            GuildDataServerProtocol.CodeMemberDelete, 0x5A31, "GuildA", "MemberOne");
        Assert(memberDel.Length == 32 && memberDel[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(memberDel.AsSpan(1, 4)) == 32
                && memberDel[5] == 0xF9 && memberDel[6] == 0 && memberDel[7] == 0x33
                && memberDel[8] == 0xE0 && memberDel[9] == 0
                && BinaryPrimitives.ReadUInt16BigEndian(memberDel.AsSpan(10, 2)) == 0x5A31
                && Encoding.ASCII.GetString(memberDel, 12, 8).TrimEnd('\0') == "GuildA"
                && memberDel[20] == 0
                && Encoding.ASCII.GetString(memberDel, 21, 10).TrimEnd('\0') == "MemberOne"
                && memberDel[31] == 0,
            "guild DS 0x33 成员删除请求：32B · 公会名@12..19 · 槽位大端@10..11 · 成员名@21..30（DS 侧 ReadCStr(req,21) 同形）");
        byte[] guildDel = GuildDataServerProtocol.BuildMembershipDelRequest(
            GuildDataServerProtocol.CodeGuildDelete, 0x0007, "GuildB", "MasterB");
        Assert(guildDel.Length == 32 && guildDel[7] == 0x31 && guildDel[8] == 0xE0
                && BinaryPrimitives.ReadUInt16BigEndian(guildDel.AsSpan(10, 2)) == 0x0007
                && Encoding.ASCII.GetString(guildDel, 12, 8).TrimEnd('\0') == "GuildB"
                && Encoding.ASCII.GetString(guildDel, 21, 10).TrimEnd('\0') == "MasterB",
            "guild DS 0x31 公会删除（解散）请求：与 0x33 同布局只差 [7]（DS 侧 ReadCStr(req,12) 取公会名）");
        // 集合表达式里的十六进制字面量是 int ⇒ SequenceEqual<T> 会推成 <int> 而拒收 Span<byte>；
        // 用显式 byte[] 目标类型钉住 T=byte。
        byte[] deleteGranted = [0xC1, 0x04, 0xB1, 0x01];
        byte[] deleteRefused = [0xC1, 0x04, 0xB1, 0x00];
        Assert(GuildProtocol.BuildGuildDeleteResult(1).AsSpan().SequenceEqual(deleteGranted)
                && GuildProtocol.BuildGuildDeleteResult(0).AsSpan().SequenceEqual(deleteRefused),
            "0x53 族唯一回帧 C1 04 B1 ⟨result⟩ —— 前置门拒与 DS 结果转发共用同一形状（sub_140365390 LABEL_12 / sub_140358A70）");
        // ★ 离队视口通知：手算金标，逐字节抄自 sub_140358A70 L84-88
        //   （LOWORD=1473=0x05C1 ⇒ C1 05；BYTE2=93=0x5D；HIBYTE=(idx>>8)&0x7F；第 5 字节 = idx&0xFF）
        //   23000 = 0x59D8 ⇒ [3]=0x59（0x59&0x7F 仍是 0x59）、[4]=0xD8。
        //   ★ 这里第一版手算成 0x5A98 了 ⇒ 全量台架直接把它抓红（23000>>8 = 89 = 0x59）。
        byte[] leftNotice23000 = GuildProtocol.BuildLeftViewportNotice(23000);
        byte[] leftNoticeGolden = [0xC1, 0x05, 0x5D, 0x59, 0xD8];
        Assert(leftNotice23000.AsSpan().SequenceEqual(leftNoticeGolden),
            $"C1 05 5D ⟨idx 大端⟩（23000=0x59D8 ⇒ 期望 C1 05 5D 59 D8，实得 {Convert.ToHexString(leftNotice23000)}）");
        // 0x7F 掩码在真实对象号区间（23000..25999 ⇒ 高位 0x59..0x65）本来是恒等的，
        // 但判据本身要钉住：给一个高位带 0x80 的槽号，掩码必须真的抹掉它（不抹就是自造写法）。
        byte[] leftNoticeMasked = GuildProtocol.BuildLeftViewportNotice(0x8F98);  // 0x8F 高位
        Assert(leftNoticeMasked[3] == 0x0F && leftNoticeMasked[4] == 0x98,
            $"(idx>>8)&0x7F 这条掩码必须真生效：0x8F98 ⇒ 期望 [3]=0x0F，实得 0x{leftNoticeMasked[3]:X2}");

        // The client CG55 name field is GBK bytes, not ASCII.  Verify parse keeps
        // Chinese names intact so the later native-byte length guard is meaningful.
        byte[] chineseCg = new byte[44];
        chineseCg[0] = 0xC1; chineseCg[1] = 44; chineseCg[2] = GuildProtocol.CgGuildMasterInfoSave;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding.GetEncoding("GBK").GetBytes("公会名").CopyTo(chineseCg, 4);
        Assert(GuildProtocol.TryParseGuildCreateAnswer(chineseCg, out var chineseCreate)
            && chineseCreate.GuildName == "公会名", "CG55 guild name decodes from GBK before byte-length validation");

        byte[] snapshot = NewGuildFrame(110, 0x36);
        BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(12, 4), 101);
        System.Text.Encoding.ASCII.GetBytes("GuildA").CopyTo(snapshot, 16);
        System.Text.Encoding.ASCII.GetBytes("MasterA").CopyTo(snapshot, 25);
        mark.CopyTo(snapshot, 36);
        BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(68, 4), 77);
        snapshot[72] = 7; snapshot[93] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(80, 4), 303);
        System.Text.Encoding.ASCII.GetBytes("RivalA").CopyTo(snapshot, 84);
        System.Text.Encoding.ASCII.GetBytes("MasterA").CopyTo(snapshot, 96);
        snapshot[107] = 128;
        GuildEntry? guild = null;
        Assert(GuildDataServerProtocol.TrySnapshot(snapshot, out guild) && guild is not null
            && guild.Number == 101 && guild.Name == "GuildA" && guild.MasterName == "MasterA"
            && guild.Score == 77 && guild.GuildType == 7 && guild.MemberStatuses["MasterA"] == 128
            && guild.Rival == 303 && guild.RivalName == "RivalA" && guild.UnionName == string.Empty
            && guild.Members.SequenceEqual(["MasterA"]), "guild 0x36 full snapshot parse");
        Assert(!GuildDataServerProtocol.TrySnapshot(snapshot.AsSpan(0, snapshot.Length - 1), out _),
            "guild 0x36 rejects truncated member rows");

        byte[] relation = NewGuildFrame(428, 0xE7);
        relation[11] = 1; relation[12] = 2;
        System.Text.Encoding.ASCII.GetBytes("GuildA").CopyTo(relation, 13);
        BinaryPrimitives.WriteInt32LittleEndian(relation.AsSpan(24, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(relation.AsSpan(28, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(relation.AsSpan(32, 4), 102);
        Assert(GuildDataServerProtocol.TryRelation(relation, out byte type, out int leader, out int[] members)
            && type == 1 && leader == 101 && members.SequenceEqual([101, 102]), "guild E7 relation parse");

        byte[] memberGuild = NewGuildFrame(34, 0x35);
        System.Text.Encoding.ASCII.GetBytes("GuildA").CopyTo(memberGuild, 10);
        System.Text.Encoding.ASCII.GetBytes("MasterA").CopyTo(memberGuild, 19);
        memberGuild[30] = 128; memberGuild[31] = 7;
        Assert(GuildDataServerProtocol.TryMemberGuild(memberGuild, out string parsedGuild, out string member,
            out byte status, out byte guildType) && parsedGuild == "GuildA" && member == "MasterA"
            && status == 128 && guildType == 7, "guild 0x35 member-guild parse");

        var projection = new GuildProjection();
        var a = new GuildEntry { Number = 201, Name = "GuildA" };
        var b = new GuildEntry { Number = 202, Name = "GuildB" };
        var c = new GuildEntry { Number = 203, Name = "GuildC" };
        projection.UpsertGuild(a); projection.UpsertGuild(b); projection.UpsertGuild(c);
        byte[] e5 = NewGuildFrame(48, 0xE5);
        e5[10] = 1; e5[16] = 1; e5[17] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(e5.AsSpan(20, 4), 201);
        BinaryPrimitives.WriteInt32LittleEndian(e5.AsSpan(24, 4), 202);
        System.Text.Encoding.ASCII.GetBytes("GuildA").CopyTo(e5, 28);
        System.Text.Encoding.ASCII.GetBytes("GuildB").CopyTo(e5, 37);
        Assert(GuildDataServerProtocol.TryRelationWrite(e5, out bool origin, out byte writeResult,
            out byte writeType, out int numberA, out int numberB, out string nameA, out string nameB)
            && origin && writeResult == 1 && writeType == 1 && numberA == 201 && numberB == 202
            && projection.ApplyRelationWrite(writeType, numberA, numberB, nameA, nameB)
            && a.Union == 202 && b.Union == 202, "guild E5 successful alliance result updates matched guild identities");

        byte[] e6 = NewGuildFrame(28, 0xE6);
        e6[16] = 1; e6[17] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(e6.AsSpan(20, 4), 201);
        // For op230 the second dword is echoed from req[0x14], not the relation id.
        BinaryPrimitives.WriteInt32LittleEndian(e6.AsSpan(24, 4), 0);
        Assert(GuildDataServerProtocol.TryRelationClear(e6, out _, out byte clearResult, out byte clearType,
            out int clearSelf, out int clearPartner) && clearResult == 1
            && projection.ApplyRelationClear(clearType, clearSelf, clearPartner) && a.Union == 0 && b.Union == 0,
            "guild E6 clears both sides only for a proven new two-guild union");

        var partialProjection = new GuildProjection();
        var partialLeader = new GuildEntry { Number = 302, Name = "Leader", Union = 302,
            UnionMemberNumbers = new HashSet<int> { 302, 301 }, UnionMembersComplete = false };
        var partialMember = new GuildEntry { Number = 301, Name = "Member", Union = 302 };
        partialProjection.UpsertGuild(partialLeader); partialProjection.UpsertGuild(partialMember);
        Assert(partialProjection.ApplyRelationClear(1, 301, 0) && partialMember.Union == 0
            && partialLeader.Union == 302,
            "partial known union membership never clears leader based on cached count");

        var fullProjection = new GuildProjection();
        var fullLeader = new GuildEntry { Number = 402, Name = "FullLeader" };
        var fullMember = new GuildEntry { Number = 401, Name = "FullMember" };
        var formerMember = new GuildEntry { Number = 403, Name = "FormerMember" };
        fullProjection.UpsertGuild(fullLeader); fullProjection.UpsertGuild(fullMember); fullProjection.UpsertGuild(formerMember);
        Assert(fullProjection.ApplyRelationSnapshot(402, 1, [402, 401, 403])
            && fullProjection.ApplyRelationSnapshot(402, 1, [402, 401])
            && formerMember.Union == 0 && fullLeader.UnionMemberNumbers.SetEquals([402, 401]),
            "authoritative E7 replaces union membership and clears stale cached member pointers");
        Assert(fullProjection.ApplyRelationClear(1, 401, 0)
            && fullMember.Union == 0 && fullLeader.Union == 0,
            "authoritative E7 two-member snapshot permits clearing both remaining union pointers");

        b.Union = 202; c.Union = 202;
        byte[] eb = NewGuildFrame(34, 0xEB); eb[6] = 1; eb[10] = 0; eb[15] = 1;
        System.Text.Encoding.ASCII.GetBytes("GuildB").CopyTo(eb, 16);
        System.Text.Encoding.ASCII.GetBytes("GuildC").CopyTo(eb, 25);
        Assert(GuildDataServerProtocol.TryUnionLeave(eb, out _, out byte leaveResult,
            out string leaderName, out string leaving)
            && leaveResult == 1 && projection.ApplyUnionLeave(leaderName, leaving) && c.Union == 0 && b.Union == 202,
            "guild EB success leaves matching member in current union");
        eb[6] = 0;
        Assert(!GuildDataServerProtocol.TryUnionLeave(eb, out _, out _, out _, out _),
            "guild EB requires native sub byte 1");
        byte[] wrongSub = NewGuildFrame(34, 0x30); wrongSub[6] = 1;
        Assert(!GuildDataServerProtocol.TryRead(wrongSub, out _, out _),
            "non-EB guild replies reject sub byte 1");

        // ★ 2026-11-04 E8/E9/op233 消费腿（台账 §13.7 0xE0/0xE8·0xE9 行；一手 sub_14035A630/sub_14035A930/
        //   sub_140367880）。op233 请求：16B 信封、槽位**小端**（__int16 存储），与 0x33/0x31 的大端信封不同族。
        byte[] unionReq = GuildDataServerProtocol.BuildUnionInfoRequest(0x1234, 202);
        Assert(unionReq.Length == 16 && unionReq[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(unionReq.AsSpan(1, 4)) == 16
                && unionReq[5] == 0xF9 && unionReq[6] == 0 && unionReq[7] == 0xE9
                && unionReq[8] == 0xE0 && unionReq[9] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(unionReq.AsSpan(10, 2)) == 0x1234
                && BinaryPrimitives.ReadInt32LittleEndian(unionReq.AsSpan(12, 4)) == 202,
            "op233 请求（sub_140367880）：16B · 槽位小端@10..11 · 联盟号@12..15（DS 侧门已收 16B）");

        // E8 解析 + 落地：联盟支（[11]==0x10）清 [16] 号公会联盟、该号版本 +2（联盟支一次 + 无条件支一次，
        // 原生两条腿都读 [16] ⇒ 净 +2，照抄不合并）；敌对族（0x00）只走无条件支 ⇒ 各号 +1、返回 null。
        byte[] e8 = NewGuildFrame(416, 0xE8);
        e8[10] = 1;                                   // origin：原生一字节不读，钉「解析不依赖它」
        e8[11] = 0x10; e8[12] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(e8.AsSpan(16, 4), 202);
        BinaryPrimitives.WriteInt32LittleEndian(e8.AsSpan(20, 4), 201);
        Assert(GuildDataServerProtocol.TryReadRelationNotification(e8, out byte e8Flag, out int[] e8Numbers)
                && e8Flag == 0x10 && e8Numbers.SequenceEqual([202, 201]),
            "E8 解析：[11]=支别 · [12]=个数 · [16+4i]=编号表（[10] origin 与 [24..] 不参与）");
        Assert(projection.ApplyRelationNotification(e8Flag, e8Numbers) is { } e8Undone
                && e8Undone.Number == 202 && e8Undone.Union == 0
                && b.RelationVersion == 2 && a.RelationVersion == 1,
            "E8 联盟支：[16] 号公会联盟清 0 且版本 +2（联盟支+无条件支），[20] 号只 +1");
        Assert(projection.ApplyRelationNotification(0x00, [201]) is null && a.RelationVersion == 2,
            "E8 敌对族（0x00）：只走无条件支 ⇒ 版本 +1、不清联盟、无公告对象（原生只认 0x10）");

        // E9 中继：DS 24B 头 + 42B×2 行 ⇒ C2 24+41×2=106B；行 42→41 压缩（名字第 9 字节不搬）；帧尾 16 个 0。
        byte[] e9 = NewGuildFrame(24 + 42 * 2, 0xE9);
        e9[10] = 2; e9[11] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(e9.AsSpan(12, 2), 0x1234);   // 目标槽位（小端）
        e9[20] = 1; e9[21] = 3;
        for (int i = 0; i < 32; i++)
        {
            e9[24 + 1 + i] = (byte)(0xD0 + i);
            e9[24 + 42 + 1 + i] = (byte)(0xE0 + i);
        }
        e9[24] = 3; e9[24 + 42] = 1;                                          // 行计数
        Encoding.ASCII.GetBytes("LEADERGX").CopyTo(e9, 24 + 33);              // 名字前 8B
        e9[24 + 41] = (byte)'9';                                              // 名字第 9 字节（原生不搬）
        Encoding.ASCII.GetBytes("MATEGUILD").CopyTo(e9, 24 + 42 + 33);        // 9B 名字
        Assert(GuildDataServerProtocol.TryBuildUnionListRelay(e9, out byte[] relay, out ushort relayTarget)
                && relayTarget == 0x1234 && relay.Length == 24 + 41 * 2,
            "E9 中继：目标槽位取 [12..13] 小端 · 帧长 = 24 + 41×N（sub_14035A930 发送长度）");
        Assert(relay[0] == 0xC2 && BinaryPrimitives.ReadUInt16BigEndian(relay.AsSpan(1, 2)) == relay.Length
                && relay[3] == 0xE9 && relay[4] == 2 && relay[5] == 1 && relay[6] == 1 && relay[7] == 3,
            "E9 中继头：C2 · BE16 总长 · E9 · N · [11]/[20]/[21] 透传（v17/v18/v19）");
        Assert(relay[8] == 3
                && relay.AsSpan(9, 32).ToArray().SequenceEqual(Enumerable.Range(0, 32).Select(i => (byte)(0xD0 + i)))
                && Encoding.ASCII.GetString(relay, 41, 8) == "LEADERGX" && relay[49] == 1,
            "E9 中继行0：计数 | 会徽 32B | 名字前 8B —— 第 9 字节 '9' 不搬（relay[49] 已是行1计数 1）");
        Assert(relay[49] == 1 && Encoding.ASCII.GetString(relay, 82, 8) == "MATEGUIL",
            "E9 中继行1：42→41 压缩按 41 步长对齐（行1 名字取源前 8B）");
        Assert(relay.AsSpan(relay.Length - 16, 16).IndexOfAnyExcept((byte)0) < 0,
            "E9 中继帧尾：16 个 0 —— 原生发送长度 41N+24 比组装缓冲多 16，由零化暂存补足 ⇒ 是帧的一部分");
        byte[] e9BigCount = NewGuildFrame(24, 0xE9); e9BigCount[10] = 101;
        byte[] e9Short = NewGuildFrame(20, 0xE9);
        Assert(!GuildDataServerProtocol.TryBuildUnionListRelay(e9BigCount, out _, out _)
                && !GuildDataServerProtocol.TryBuildUnionListRelay(e9Short, out _, out _),
            "E9 门：N > 100 或 len−24 > 0x1FF8 ⇒ 整帧不发（原生两道门同形）");

        // ★ 2026-11-04 G-15：RESULT 0x51（一手 `sub_140364A40`）两支校正。
        //   (a) 「不收」门读的是**答复方（会长）**的 +1368，不是申请人的；
        //   (b) gens 三支拒绝的收件人是**答复方本人**（`LABEL_40` 用 n0x658F），其余支才用帧内 n0x6590。
        var resultProjection = new GuildProjection(new GuildProjectionConfig { GensEnabled = true }) { Enabled = true };
        resultProjection.UpsertGuild(new GuildEntry { Number = 501, Name = "JoinA", MasterName = "Master501" });
        static GuildPlayerView Master(int gens, bool accept) =>
            new(501, true, "Master501", 501, 400, 0, gens, 0x101, 601, accept);
        static GuildPlayerView Seeker(int gens, bool accept) =>
            new(601, true, "Seeker601", 0, 400, 0, gens, 0x101, 501, accept);

        GuildResultVerdict masterClosed = resultProjection.EvaluateResult(
            Master(7, accept: false), Seeker(7, accept: true), answer: 1, applyMembership: false);
        Assert(masterClosed.Outcome == GuildOpOutcome.Reject
                && masterClosed.ErrorSub == GuildJoinError.BusyOrNotAccepting
                && masterClosed.RecipientIndex == 601,
            "guild RESULT: 会长 +1368=0 ⇒ E2 00 发**申请人**（原生读 v4=答复方，不是申请人）");

        GuildResultVerdict seekerClosed = resultProjection.EvaluateResult(
            Master(7, accept: true), Seeker(7, accept: false), answer: 1, applyMembership: false);
        Assert(seekerClosed.IsAccepted,
            "guild RESULT: 申请人自己的 accept 旗**不是**原生门 ⇒ 不得短路成 E2 00");

        GuildResultVerdict masterGensZero = resultProjection.EvaluateResult(
            Master(0, accept: true), Seeker(7, accept: true), answer: 1, applyMembership: false);
        Assert(masterGensZero.Outcome == GuildOpOutcome.Reject
                && masterGensZero.ErrorSub == GuildJoinError.ApplicantGensZero
                && masterGensZero.RecipientIndex == 501,
            "guild RESULT gens: 答复方 +2376==0 ⇒ E2 A3 发**答复方**（子码按发帧方命名，非笔误）");

        GuildResultVerdict seekerGensZero = resultProjection.EvaluateResult(
            Master(7, accept: true), Seeker(0, accept: true), answer: 1, applyMembership: false);
        Assert(seekerGensZero.ErrorSub == GuildJoinError.TargetGensZero
                && seekerGensZero.RecipientIndex == 501,
            "guild RESULT gens: 申请人 +2376==0 ⇒ E2 A1 同样发答复方");

        GuildResultVerdict gensMismatch = resultProjection.EvaluateResult(
            Master(7, accept: true), Seeker(3, accept: true), answer: 1, applyMembership: false);
        Assert(gensMismatch.ErrorSub == GuildJoinError.GensMismatch && gensMismatch.RecipientIndex == 501,
            "guild RESULT gens: 两侧不等 ⇒ E2 A2 同样发答复方");

        using var oldTcp = new TcpClient();
        using var newTcp = new TcpClient();
        var oldSession = new ClientSession(23001, oldTcp);
        var newSession = new ClientSession(23001, newTcp);
        var pending = new GuildCreatePendingTracker();
        Assert(pending.TryBegin(23001, oldSession, "acct", "MasterA", "GuildA"), "guild create pending begins");
        Assert(!pending.TryTakeMatched(23001, newSession, "acct", "MasterA", "OtherChar", "GuildA")
            && !pending.TryBegin(23001, newSession, "acct", "MasterA", "GuildA"),
            "unrelated reply cannot retire the old slot transaction");
        Assert(!pending.TryBegin(23001, newSession, "acct", "MasterA", "GuildA"),
            "same-slot replacement cannot submit while old create is outstanding");
        Assert(!pending.TryTakeMatched(23001, newSession, "acct", "MasterA", "MasterA", "GuildA"),
            "old same-name reply is discarded for replacement session");
        Assert(pending.TryBegin(23001, newSession, "acct", "MasterA", "GuildA"),
            "new session may submit after stale reply retires old pending");

        // Exercise the production upstream dispatch path (not just protocol helpers).
        string tempLog = Path.Combine(Path.GetTempPath(), "MuServer.GuildDS." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempLog);
        using var log = new ServerLog(tempLog);
        await using var host = new GameServerHost(new GameServerConfig(), new GameOptions(), log);
        host.OnDataServerFrame("DataServer", snapshot);
        Assert(host.Guilds.GuildCount == 1 && host.Guilds.TryGetGuildByName("GuildA", out GuildEntry? hosted)
            && hosted is not null && hosted.Number == 101 && hosted.GuildType == 7,
            "production OnDataServerFrame consumes 0x36 snapshot into Guilds");
        byte[] hostWrite = NewGuildFrame(48, 0xE5);
        hostWrite[10] = 1; hostWrite[16] = 1; hostWrite[17] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(hostWrite.AsSpan(20, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(hostWrite.AsSpan(24, 4), 102); // absent partner
        System.Text.Encoding.ASCII.GetBytes("GuildA").CopyTo(hostWrite, 28);
        System.Text.Encoding.ASCII.GetBytes("GuildB").CopyTo(hostWrite, 37);
        host.OnDataServerFrame("DataServer", hostWrite);
        Assert(host.Guilds.TryGetGuildByName("GuildA", out hosted) && hosted is not null && hosted.Union == 0,
            "production OnDataServerFrame leaves projection unchanged on unmatched successful E5");
        hostWrite[16] = 0; // explicit DS failure result
        host.OnDataServerFrame("DataServer", hostWrite);
        Assert(host.Guilds.TryGetGuildByName("GuildA", out hosted) && hosted is not null && hosted.Union == 0,
            "production OnDataServerFrame leaves projection unchanged on failed E5");
        byte[] failedE6 = NewGuildFrame(28, 0xE6);
        failedE6[16] = 1; failedE6[17] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(failedE6.AsSpan(20, 4), 101);
        // A matched DS success with no current union relation is stale; it must not invent one.
        host.OnDataServerFrame("DataServer", failedE6);
        Assert(host.Guilds.TryGetGuildByName("GuildA", out hosted) && hosted is not null && hosted.Union == 0,
            "production OnDataServerFrame rejects stale E6 success without mutating projection");

        // ★ 2026-11-04 E8 生产链：DS 广播帧真的进消费者（白名单 + case 0xE8），旧白名单整帧丢弃。
        byte[] hostUnion = NewGuildFrame(428, 0xE7);   // 先用 E7 快照立起联盟态（首领=101）
        hostUnion[11] = 1; hostUnion[12] = 2;
        Encoding.ASCII.GetBytes("GuildA").CopyTo(hostUnion, 13);
        BinaryPrimitives.WriteInt32LittleEndian(hostUnion.AsSpan(24, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(hostUnion.AsSpan(28, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(hostUnion.AsSpan(32, 4), 102);
        host.OnDataServerFrame("DataServer", hostUnion);
        Assert(host.Guilds.TryGetGuildByNumber(101, out hosted) && hosted is not null && hosted.Union == 101,
            "production OnDataServerFrame: E7 快照把首领公会立成联盟态（Union=101）");
        byte[] hostE8 = NewGuildFrame(416, 0xE8);
        hostE8[11] = 0x10; hostE8[12] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(hostE8.AsSpan(16, 4), 101);
        BinaryPrimitives.WriteInt32LittleEndian(hostE8.AsSpan(20, 4), 102);
        host.OnDataServerFrame("DataServer", hostE8);
        Assert(host.Guilds.TryGetGuildByNumber(101, out hosted) && hosted is not null
                && hosted.Union == 0 && hosted.RelationVersion == 2,
            "production OnDataServerFrame: E8 联盟支 ⇒ Union 清 0、版本 +2（修复前这帧被白名单丢弃）");
        byte[] hostE8War = NewGuildFrame(416, 0xE8);
        hostE8War[11] = 0x00; hostE8War[12] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(hostE8War.AsSpan(16, 4), 101);
        host.OnDataServerFrame("DataServer", hostE8War);
        Assert(host.Guilds.TryGetGuildByNumber(101, out hosted) && hosted is not null
                && hosted.RelationVersion == 3,
            "production OnDataServerFrame: E8 敌对族只自增版本、不碰联盟");
    }

    /// <summary>
    /// 公会客户端帧端到端：DS <c>0x36</c> 全量快照灌入 GS 本地镜像后 —
    /// ① CG <c>0x66</c>（任意在场玩家，不要求有公会）按公会号回 <c>C1 3C 66</c> 60B（号/Type/联盟名/公会名/纹章）；
    /// ② CG <c>0x52</c>（有绑定）回 <c>C2 ⟨len⟩ E5 01</c> 56B 头 + 13B/员（名/服务器字节/^0x80/G_Status）。
    /// </summary>
    internal static async Task RunGuildClientFrameSocketTestAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "MuServer.GameServer.Tests",
            "guild-frames-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var log = new ServerLog(directory);
        var joinListener = new TcpListener(IPAddress.Loopback, 0); joinListener.Start(1);
        var dsListener = new TcpListener(IPAddress.Loopback, 0); dsListener.Start(1);
        using var fakeJoin = new FakeAuthJoinServer(joinListener);
        using var fakeDs = new FakeDataServer(dsListener);
        using var fakeEx = await FakeUpstreamAsync().ConfigureAwait(false);
        _ = Task.Run(() => fakeJoin.AcceptLoopAsync());
        _ = Task.Run(() => fakeDs.AcceptLoopAsync());
        // ★ 2026-11-04 E8 公告支需要语言表：只放 443 一条（"Alliance was undone %s"，
        //   与部署件 Data/Lang/English.xml Msg 443 同文），钉「文案来自 LanguageDataPath」的判据。
        string langPath = Path.Combine(directory, "Lang443.xml");
        // ⚠ ChatRuntime.Load 要求语言文件带**恰好一个** <Command> 段（GM 词表载体），
        //   缺段整表拒载 ⇒ 最小件里也要放一段无害的假词（FindByTag 落空 ⇒ 不进命令表）。
        await File.WriteAllTextAsync(langPath,
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Language>\r\n<Message>\r\n"
            + "<Msg ID=\"443\" Text=\"Alliance was undone %s\" />\r\n</Message>\r\n"
            + "<Command>\r\n<Msg ID=\"9999\" Text=\"/nonexistent\" />\r\n</Command>\r\n</Language>").ConfigureAwait(false);
        int port = ReservePort();
        var config = new GameServerConfig
        {
            ServerPort = port,
            DataServerAddress = "127.0.0.1", DataServerPort = fakeDs.BoundPort,
            JoinServerAddress = "127.0.0.1", JoinServerPort = fakeJoin.BoundPort,
            EXDataServerAddress = "127.0.0.1", EXDataServerPort = fakeEx.BoundPort,
            LanguageDataPath = langPath,
            EnableMonsterSimulation = false,
        };
        var options = new GameOptions
        { RegisterWithUpstreams = true, ReconnectDelayMs = 200, UseTransportCipher = false };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var host = new GameServerHost(config, options, log);
        Task hostTask = host.RunAsync(cancellation.Token);
        try
        {
            await Task.Delay(800, cancellation.Token).ConfigureAwait(false);
            await using FakeClient client = await ConnectClientAsync(port, cancellation.Token).ConfigureAwait(false);
            (_, ClientSession session) = await LoginAndSelectAsync(host, client, "guild_view", "GuildHero",
                fakeJoin, fakeDs, cancellation.Token).ConfigureAwait(false);

            byte[] mark = Enumerable.Range(0, 32).Select(i => (byte)(0xA0 + i)).ToArray();
            byte[] snapshot = NewGuildFrame(110, 0x36);
            BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(12, 4), 101);
            Encoding.ASCII.GetBytes("GuildA").CopyTo(snapshot, 16);
            Encoding.ASCII.GetBytes("MasterA").CopyTo(snapshot, 25);
            mark.CopyTo(snapshot, 36);
            BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(68, 4), 77); // G_Score
            snapshot[72] = 7;                                                    // Type
            BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(76, 4), 0);  // G_Union
            BinaryPrimitives.WriteInt32LittleEndian(snapshot.AsSpan(80, 4), 0);  // Rival
            snapshot[93] = 1;                                                    // 1 员
            Encoding.ASCII.GetBytes("GuildHero").CopyTo(snapshot, 96);
            snapshot[107] = 128;                                                 // G_Status 会长
            BinaryPrimitives.WriteUInt16LittleEndian(snapshot.AsSpan(108, 2), 0x1234);
            await fakeDs.SendRawReplyAsync(snapshot, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.Guilds.GuildCount > 0
                && host.Guilds.TryGetBinding((ushort)session.Id, out _), cancellation.Token).ConfigureAwait(false);

            // ---- ① 0x66 公会视窗（无「有公会」要求）----
            byte[] viewportRequest =
            [
                0xC1, 0x08, GuildProtocol.CgGuildViewport, 0x00, 101, 0x00, 0x00, 0x00,
            ];
            await client.SendAsync(viewportRequest, cancellation.Token).ConfigureAwait(false);
            byte[][] viewportFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x3C, GuildProtocol.CgGuildViewport, 60)).ConfigureAwait(false);
            byte[] viewport = viewportFrames[0];
            Assert(BinaryPrimitives.ReadInt32LittleEndian(viewport.AsSpan(4, 4)) == 101
                && viewport[8] == 7
                && viewport.AsSpan(3, 1).SequenceEqual([(byte)0])
                && viewport.AsSpan(9, 8).IndexOfAnyExcept((byte)0) < 0
                && Encoding.ASCII.GetString(viewport, 17, 8).TrimEnd('\0') == "GuildA"
                && viewport.AsSpan(25, 32).SequenceEqual(mark),
                "guild 0x66: C1 3C 66 60B（公会号@4/Type@8/联盟名@9..16/公会名@17..24/纹章@25..56）");

            // ---- ② 0x52 成员列表（有绑定；1 员 ⇒ 56+13=69B）----
            await client.SendAsync([0xC1, 0x03, GuildProtocol.CgGuildList], cancellation.Token)
                .ConfigureAwait(false);
            byte[][] listFrames = await ReadFramesAsync(client.Stream, cancellation.Token, (0xC2, 0x00, 0x45, 69))
                .ConfigureAwait(false);
            byte[] list = listFrames[0];
            Assert(list[3] == 0xE5 && list[4] == 0x01 && list[5] == 1
                && BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(8, 4)) == 77,
                "guild 0x52: C2 00 45 E5 01 1 员 · G_Score@8=77");
            Assert(Encoding.ASCII.GetString(list, 56, 10).TrimEnd('\0') == "GuildHero"
                && list[66] == 0x34 && list[67] == 0xB4 && list[68] == 128,
                "guild 0x52: 成员记录 名@56..65 · +10 服务器字节 0x34 · +11 ^0x80=0xB4 · +12 G_Status=128");
            Console.WriteLine("INTEGRATION guild-frames PASSED: 0x36 snapshot → 0x66 C1 3C 66 · 0x52 C2 45 E5 01");

            // ---- ③ ★ G-15 深支：0x53 退会 ⇒ DS 0x33 ⇒ 回程 ⇒ C1 04 B1 01 ⇒ 绑定真的解除 ----
            // 台架里 GuildHero 是成员而 MasterA 是会长名 ⇒ 原生分支 = 非会长 + 名字1==自己 ⇒ 退会（0x33）。
            byte[] leaveRequest = new byte[23];
            leaveRequest[0] = 0xC1; leaveRequest[1] = 23; leaveRequest[2] = GuildProtocol.CgGuildDelete;
            Encoding.ASCII.GetBytes("GuildHero").CopyTo(leaveRequest, 3);
            await client.SendAsync(leaveRequest, cancellation.Token).ConfigureAwait(false);
            byte[]? leaveDsFrame = await fakeDs.TryReadDevsRequestWithinAsync(
                0xE0, 0x00, TimeSpan.FromSeconds(6), cancellation.Token).ConfigureAwait(false);
            Assert(leaveDsFrame is not null, "guild 0x53: 退会请求真的到达 DataServer（旧桩只写日志，零发送）");
            byte[] sent = leaveDsFrame!;
            Assert(sent.Length == 32 && sent[0] == 0x38 && sent[5] == 0xF9 && sent[7] == 0x33 && sent[8] == 0xE0
                && BinaryPrimitives.ReadUInt16BigEndian(sent.AsSpan(10, 2)) == (ushort)session.Id
                && Encoding.ASCII.GetString(sent, 12, 8).TrimEnd('\0') == "GuildA"
                && Encoding.ASCII.GetString(sent, 21, 10).TrimEnd('\0') == "GuildHero",
                $"guild 0x53 → DS 0x33 布局（实得 {Convert.ToHexString(sent)}）");

            byte[] leaveReply = NewGuildFrame(34, 0x33);
            leaveReply[10] = 1;                                                     // result = 成功
            leaveReply[11] = 1;                                                     // origin 副本
            BinaryPrimitives.WriteUInt16BigEndian(leaveReply.AsSpan(12, 2), (ushort)session.Id);
            Encoding.ASCII.GetBytes("GuildA").CopyTo(leaveReply, 14);
            Encoding.ASCII.GetBytes("GuildHero").CopyTo(leaveReply, 23);
            await fakeDs.SendRawReplyAsync(leaveReply, cancellation.Token).ConfigureAwait(false);

            byte[][] leaveFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                // 回帧是 C1 04 **B1** ⟨结果⟩ —— 第 3 字节是 GC 头 0xB1，不是 CG 的 0x53。
                // （元组是 (b0,b1,b2,长度)，这里曾误填 CgGuildDelete ⇒ 永远匹配不上，
                //   把「0x53 发送链已通」误判成「没回帧」。生产侧一直是对的。）
                (0xC1, 0x04, 0xB1, 4)).ConfigureAwait(false);
            Assert(leaveFrames[0][3] == 0x01,
                "guild 0x53: DS 成功回程把结果字节原样转给发起者 ⇒ C1 04 B1 01（sub_140358A70 的 HIBYTE=frame[10]）");
            // ★ 同一条回程的第二节：原生在清 +700 之前，先给离队者**本人**发 C1 05 5D ⟨idx⟩，
            //   再沿他的 75 格视口表发给 type==1||6 的邻居（旧账写「视口邻居广播未接线」⇒ 该帧暂不发，
            //   现在 ViewportTables.BroadcastSeenBy 已存在，这一支接上了）。
            byte[][] leftFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x05, 0x5D, 5)).ConfigureAwait(false);
            Assert(leftFrames[0][3] == (byte)(((ushort)session.Id >> 8) & 0x7F)
                    && leftFrames[0][4] == (byte)((ushort)session.Id & 0xFF),
                $"guild 0x53: 离队者本人收到 C1 05 5D ⟨大端 idx、高位抹 0x7F⟩ —— "
                + $"期望 0x{(((ushort)session.Id >> 8) & 0x7F):X2} {((ushort)session.Id & 0xFF):X2}，"
                + $"实得 {Convert.ToHexString(leftFrames[0])}");
            await WaitUntilAsync(() => !host.Guilds.TryGetBinding((ushort)session.Id, out _)
                && host.Guilds.TryGetGuildByNumber(101, out GuildEntry? afterLeave)
                && !afterLeave.Members.Contains("GuildHero", StringComparer.Ordinal), cancellation.Token)
                .ConfigureAwait(false);
            Assert(true, "guild 0x53: 成员表移除 + 原生 +700/+704 的等价绑定解除（ApplyGuildMembersToLiveSessions）");

            // 再发一次 ⇒ 已无绑定 ⇒ 原生 LABEL_12 的 C1 04 B1 00（同一支也覆盖「公会系统未活」）
            await client.SendAsync(leaveRequest, cancellation.Token).ConfigureAwait(false);
            byte[][] secondLeave = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x04, 0xB1, 4)).ConfigureAwait(false);
            Assert(secondLeave[0][3] == 0x00,
                "guild 0x53: 退会成功后重发 ⇒ 无绑定 ⇒ C1 04 B1 00（不再是「留桩零回帧」）");
            Console.WriteLine("INTEGRATION guild-0x53 PASSED: 退会 → DS 0x33 → C1 04 B1 01 → 离队者本人 C1 05 5D → 绑定解除 → 重发 B1 00");

            // ---- ④ ★ 2026-11-04 E8 关系变更通知（台账 §13.7 0xE0/0xE8 行）：
            //      DS 广播 416B E8（联盟支）⇒ GS 清联盟+版本自增 + 在线成员收消息 443 公告（C1 0x0D）。
            //      ③ 已退会 ⇒ 镜像里补回名字与"还在联盟"的态（公告匹配只看 Members，原生按公会对象成员槽）。
            host.Guilds.TryGetGuildByNumber(101, out GuildEntry? unionGuildRef);
            Assert(unionGuildRef is not null, "guild ④: GuildA 镜像在位");
            GuildEntry unionGuild = unionGuildRef!;
            unionGuild.Members.Add("GuildHero");
            unionGuild.Union = 202;
            int versionBefore = unionGuild.RelationVersion;
            byte[] e8Push = NewGuildFrame(416, 0xE8);
            e8Push[11] = 0x10; e8Push[12] = 2;
            BinaryPrimitives.WriteInt32LittleEndian(e8Push.AsSpan(16, 4), 101);
            BinaryPrimitives.WriteInt32LittleEndian(e8Push.AsSpan(20, 4), 202);
            await fakeDs.SendRawReplyAsync(e8Push, cancellation.Token).ConfigureAwait(false);
            await WaitUntilAsync(() => host.Guilds.TryGetGuildByNumber(101, out GuildEntry? afterE8)
                && afterE8 is not null && afterE8.Union == 0
                && afterE8.RelationVersion == versionBefore + 2, cancellation.Token).ConfigureAwait(false);
            byte[][] noticeFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x2B, 0x0D, 43)).ConfigureAwait(false);
            byte[] notice = noticeFrames[0];
            Assert(Encoding.ASCII.GetString(notice, 13, 26) == "Alliance was undone GuildA" && notice[3] == 1,
                $"guild ④: E8 联盟支 ⇒ 在线成员收 C1 2B 0D 01 + 「Alliance was undone GuildA」"
                + "（语言表 Msg 443，%s=被清联盟的公会名；实得 "
                + Encoding.ASCII.GetString(notice, 13, Math.Min(26, notice.Length - 13)) + "）");

            // ---- ⑤ CG 0xE9 深支（sub_140367880）：有绑定且联盟号非 0 ⇒ DS 收 16B op233；联盟号 0 ⇒ C1 04 E2 03。
            host.Guilds.BindPlayer((ushort)session.Id, 101);
            unionGuild.Union = 202;
            await client.SendAsync([0xC1, 0x03, GuildProtocol.CgUnionList], cancellation.Token).ConfigureAwait(false);
            byte[]? op233 = await fakeDs.TryReadDevsRequestWithinAsync(
                0xE0, 0x00, TimeSpan.FromSeconds(6), cancellation.Token).ConfigureAwait(false);
            Assert(op233 is not null, "guild ⑤: CG 0xE9 深支真的发出 DS op233（旧桩只写日志，零发送）");
            byte[] sent233 = op233!;
            Assert(sent233.Length == 16 && sent233[0] == 0x38
                && BinaryPrimitives.ReadInt32LittleEndian(sent233.AsSpan(1, 4)) == 16
                && sent233[5] == 0xF9 && sent233[7] == 0xE9 && sent233[8] == 0xE0
                && BinaryPrimitives.ReadUInt16LittleEndian(sent233.AsSpan(10, 2)) == (ushort)session.Id
                && BinaryPrimitives.ReadInt32LittleEndian(sent233.AsSpan(12, 4)) == 202,
                $"guild ⑤: op233 请求 16B · 槽位小端@10..11 · 联盟号@12..15（实得 {Convert.ToHexString(sent233)}）");
            unionGuild.Union = 0;
            await client.SendAsync([0xC1, 0x03, GuildProtocol.CgUnionList], cancellation.Token).ConfigureAwait(false);
            byte[][] noUnion = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC1, 0x04, 0xE2, 4)).ConfigureAwait(false);
            Assert(noUnion[0][3] == 0x03,
                "guild ⑤: 联盟号 0 ⇒ C1 04 E2 03（sub_140367880 的 else 支，与无绑定同帧）");

            // ---- ⑥ E9 联盟名单中继（sub_14035A930）：DS op233 回帧 ⇒ 客户端收 C2 65B（24+41×1）。
            byte[] e9Push = NewGuildFrame(24 + 42, 0xE9);
            e9Push[10] = 1; e9Push[11] = 1; e9Push[20] = 0; e9Push[21] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(e9Push.AsSpan(12, 2), (ushort)session.Id);
            e9Push[24] = 2;                                        // 行[0] = 成员槽计数
            for (int i = 0; i < 32; i++) e9Push[25 + i] = (byte)(0xC0 + i);
            Encoding.ASCII.GetBytes("GuildA").CopyTo(e9Push, 24 + 33);
            await fakeDs.SendRawReplyAsync(e9Push, cancellation.Token).ConfigureAwait(false);
            byte[][] relayFrames = await ReadFramesAsync(client.Stream, cancellation.Token,
                (0xC2, 0x00, 0x41, 65)).ConfigureAwait(false);
            byte[] relayed = relayFrames[0];
            Assert(relayed[3] == 0xE9 && relayed[4] == 1 && relayed[5] == 1 && relayed[6] == 0 && relayed[7] == 1
                && relayed[8] == 2
                && relayed.AsSpan(9, 32).ToArray().SequenceEqual(Enumerable.Range(0, 32).Select(i => (byte)(0xC0 + i)))
                && Encoding.ASCII.GetString(relayed, 41, 6) == "GuildA",
                "guild ⑥: E9 中继 C2 41 E9 · 行 42→41 压缩（计数|会徽 32B|名字前 8B）· 帧尾 16 个 0");
            Console.WriteLine("INTEGRATION guild-E8E9 PASSED: E8 联盟支→443 公告 · CG 0xE9→op233/E2 03 · E9→C2 65B 中继");
        }
        finally
        {
            cancellation.Cancel();
            await hostTask.ConfigureAwait(false);
        }
    }

    private static byte[] NewGuildFrame(int length, byte tag)    {
        byte[] frame = new byte[length];
        frame[0] = 0x38; BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1, 4), length);
        frame[5] = 0xF9; frame[7] = tag; frame[8] = 0xE0;
        return frame;
    }
}

using System.Buffers.Binary;
using System.Text;
using MuServer.DataServer.Handlers;

namespace MuServer.DataServer;

/// <summary>
/// 批R 台架：<b>0xE0 公会族 P1-1 补齐</b>（2026-10-24）—— 逐 op 的回帧布局 + 分支可达性。
///
/// <para><b>取证面</b>：<c>python S21-DataServer/tools/pseudo_get.py 0x140042ED0</c>（shard_001.json）
/// 的分支体；帧内偏移 = 局部变量 <c>[rbp-YYh]</c> 与帧首字节变量 <c>[rbp-XXh]</c> 之差
/// （<c>n56 = [rbp-59h]</c>、<c>n56_1 = [rbp-29h]</c>、<c>v146 = [rbp-4Fh]</c>、<c>v151 = [rbp-1Fh]</c>）。</para>
///
/// <para>本批只测**纯函数**（NO-DB、NO-IO）：帧长 / 头 5 字段 / tag7 / 每个关键字节的来源。
/// 异步侧的 <c>SendFrameAsDevsAsync</c> 需要连接，不在台架内（用
/// <see cref="ServerConnection.VerifyFrame"/> 校验帧自洽即可覆盖"能不能上线"）。</para>
/// </summary>
internal static class SelfTestBatchR
{
    public static void Run()
    {
        VerifyOpcodeCoverage();
        VerifyDeleteMemberFrame();
        VerifyUpdateScoreFrame();
        VerifyUpdateNoticeFrame();
        VerifyMemberStatusFrame();
        VerifyGuildTypeFrame();
        VerifyRelay88Frames();
        VerifyMemberGuildFrame();
        VerifyUnionInfoFrame();
        VerifyBroadcast31Frame();
        VerifyCreateBroadcastCopy();
        VerifyCreateGuildSendCount();
    }

    // ------------------------------------------------- 0. 分支可达性：0..255 全域无静默

    /// <summary>
    /// 「任何 op 都不被静默吞掉」的可测版本：<c>pkt[7]</c> 是 byte ⇒ 0..255 全域必须落在
    /// 「已实装（<see cref="CGuildE0Handler.IsImplementedOp"/>）」或「原版本来就是 no-op
    /// （<see cref="CGuildE0Handler.IsOriginalNoOp"/>）」之一，且两者不相交。
    /// </summary>
    private static void VerifyOpcodeCoverage()
    {
        var uncovered = new List<int>();
        var overlap = new List<int>();
        for (int op = 0; op <= 255; op++)
        {
            bool impl = CGuildE0Handler.IsImplementedOp(op);
            bool noop = CGuildE0Handler.IsOriginalNoOp(op);
            if (!impl && !noop) uncovered.Add(op);
            if (impl && noop) overlap.Add(op);
        }
        Assert(uncovered.Count == 0, $"0xE0: pkt[7] 全域无洞（未覆盖 = [{string.Join(',', uncovered)}]）");
        Assert(overlap.Count == 0, $"0xE0: 已实装集合与原版 no-op 集合不相交（相交 = [{string.Join(',', overlap)}]）");

        // 已实装集合逐条点名（含本轮新实装的 9 个）
        foreach (int op in new[] { 2, 48, 49, 50, 51, 53, 55, 56, 80, 81, 225, 226, 229, 230, 233, 235 })
            Assert(CGuildE0Handler.IsImplementedOp(op), $"0xE0: op {op} 已实装");
        // 原版「立即 return」支抽样（pkt[7]=0/1 落 default；case 50/52/55/77/80/222/225/226/229/230/232 ⇒ pkt[7] 各 +2）
        foreach (int op in new[] { 0, 1, 52, 54, 57, 79, 82, 224, 227, 228, 231, 232, 234, 236, 255 })
            Assert(CGuildE0Handler.IsOriginalNoOp(op), $"0xE0: op {op} 属原版立即 return（无 SQL、无回包）");

        // 台账（UnimplementedOpsNote）里除 0（default 说明）之外的键，现在**全部已落地**
        // （要么已实装，要么原版本来就是 no-op，如 op234）—— 保留键只因 SelfTest.BatchL:56-57
        // 断言其存在，本轮纪律不允许改 BatchL，故在值里写明「已实装/已按 no-op 处理」。
        foreach (int key in CGuildE0Handler.UnimplementedOpsNote.Keys)
        {
            if (key == 0) continue;
            Assert(CGuildE0Handler.IsImplementedOp(key) || CGuildE0Handler.IsOriginalNoOp(key),
                $"台账键 {key} 已不再是未实装项（键保留仅为 BatchL 兼容，值已改为『已实装/已 no-op』）");
        }
    }

    // ------------------------------------------------- 1. op 51：34B / tag7=0x33

    /// <summary><c>case 49</c>（<c>:465-520</c>）：34B，<c>[10]=result</c>、<c>[11]=origin</c>、
    /// <c>[12..13]=req[10..11]</c>、<c>[14..33]=req[12..31]</c>（四段写入拼起来是连续回显）。</summary>
    private static void VerifyDeleteMemberFrame()
    {
        byte[] req = Pattern(40, 0x30);

        byte[] f = GuildFrames.BuildDeleteMemberFrame(req, 1);
        Assert(f.Length == 34 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 34,
            "op51 帧: 定长 34B（case 49 的 n34/n31_1 = 34）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0x33 && f[8] == 0xE0 && f[9] == 0x00,
            "op51 帧头: 38 · F9 · sub 00 · tag 0x33(=51) · head E0 · [9]=0（n14680576=14693120=0x00E03300）");
        Assert(f[10] == 1, "op51 帧: [10]=result 1（v146[0]，原版 :488 删成功无条件置 1）");
        Assert(f[11] == 1, "op51 帧: [11]=origin 默认 1（v146[1]，原版初值 1）");
        Assert(f[12] == req[10] && f[13] == req[11], "op51 帧: [12..13]=req[10..11]（*(WORD*)(a2+10)）");
        Assert(Same(f, 14, req, 12, 8), "op51 帧: [14..21]=req[12..19]（*(QWORD*)(a2+12)）");
        Assert(f[22] == req[20], "op51 帧: [22]=req[20]（v146[12]）");
        Assert(Same(f, 23, req, 21, 8), "op51 帧: [23..30]=req[21..28]（*(QWORD*)(a2+21)）");
        Assert(Same(f, 30, req, 28, 4), "op51 帧: [30..33]=req[28..31]（*(DWORD*)(a2+28)，覆盖 [30] 两侧同值）");
        Assert(Same(f, 14, req, 12, 20), "op51 帧: [14..33] 净效果 = req[12..31] 连续 20B 回显");

        byte[] f3 = GuildFrames.BuildDeleteMemberFrame(req, 3);
        Assert(f3[10] == 3, "op51 帧: 内存表查不到成员 ⇒ [10]=3（原版 else 支 :517，只回请求方）");
        Assert(GuildFrames.BuildDeleteMemberFrame(req, 1, origin: false)[11] == 0,
            "op51 帧: origin=false ⇒ [11]=0（原版 20 槽循环里 [11]=槽==请求方）");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 2. op 55：24B / tag7=0x37

    /// <summary><c>case 53</c>（<c>:547-612</c>）：24B，无 result / 无 origin；<c>[19]</c> 原版未赋值 ⇒ 0。</summary>
    private static void VerifyUpdateScoreFrame()
    {
        byte[] req = Pattern(24, 0x40);

        byte[] f = GuildFrames.BuildUpdateScoreFrame(req);
        Assert(f.Length == 24 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 24,
            "op55 帧: 定长 24B（case 53 的 n24/n31_1 = 24）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0x37 && f[8] == 0xE0 && f[9] == 0x00,
            "op55 帧头: tag 0x37(=55)（n14680576=14694144=0x00E03700）");
        Assert(Same(f, 10, req, 10, 8), "op55 帧: [10..17]=req[10..17]（*(QWORD*)v146）");
        Assert(f[18] == req[18], "op55 帧: [18]=req[18]（v146[8]，插在 8B 与 DWORD 之间）");
        Assert(f[19] == 0, "op55 帧: [19] 原版未赋值 ⇒ 清零（有意漂移：不复制栈残留）");
        Assert(Same(f, 20, req, 20, 4), "op55 帧: [20..23]=req[20..23]（*(DWORD*)&v146[10] = G_Score）");
        Assert(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(20, 4)) == 0x57565554,
            "op55 帧: [20..23] 是 4B 小端整数（req[20..23]=0x54 55 56 57 ⇒ 0x57565554，即 G_Score）");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 3. op 56：79B / tag7=0x38

    /// <summary><c>case 54</c>（<c>:613-705</c>，帧基址换成 <c>n56_1</c>）：79B，载荷 = 请求 <c>[10..78]</c> 原样回显。</summary>
    private static void VerifyUpdateNoticeFrame()
    {
        byte[] req = Pattern(90, 0x21);

        byte[] f = GuildFrames.BuildUpdateNoticeFrame(req);
        Assert(f.Length == 79 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 79,
            "op56 帧: 定长 79B（case 54 的 n79/n79_1 = 79）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0x38 && f[8] == 0xE0 && f[9] == 0x00,
            "op56 帧头: tag 0x38(=56)（n14694400=14694400=0x00E03800）");
        Assert(Same(f, 10, req, 10, 69), "op56 帧: [10..78]=req[10..78] 共 69B 原样回显（四段写入拼接后连续）");
        Assert(Same(f, 10, req, 10, 9), "op56 帧: 首段 [10..18]=req[10..18]（*(QWORD*)v151 + v151[8]）");
        Assert(Same(f, 19, req, 19, 16), "op56 帧: 第二段 [19..34]=req[19..34]（*(OWORD*)&v151[9] = *(OWORD*)(a2+19)）");
        Assert(Same(f, 35, req, 35, 16), "op56 帧: 第三段 [35..50]=req[35..50]（*(OWORD*)&v151[25]）");
        Assert(Same(f, 51, req, 51, 28), "op56 帧: 第四段 [51..78]=req[51..78]（[41]<-a2+51 与 [53]<-a2+63 两段 OWORD 叠加）");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 4. op 225：38B / tag7=0xE1

    /// <summary><c>case 223</c>（<c>:784-846</c>）：38B，<c>[10]=origin</c>、<c>[15]=result</c>，
    /// <c>[17..36]=req[14..33]</c>，<c>[11]</c>/<c>[37]</c> 原版未赋值 ⇒ 0。</summary>
    private static void VerifyMemberStatusFrame()
    {
        byte[] req = Pattern(40, 0x50);

        byte[] f = GuildFrames.BuildMemberStatusFrame(req, 1);
        Assert(f.Length == 38 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 38,
            "op225 帧: 定长 38B（case 223 的 n38/n31_1 = 38）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0xE1 && f[8] == 0xE0 && f[9] == 0x00,
            "op225 帧头: tag 0xE1(=225)（n14680576=14737664=0x00E0E100）");
        Assert(f[10] == 1, "op225 帧: [10]=origin 默认 1（v146[0]，原版初值 1 后逐槽改）");
        Assert(f[11] == 0, "op225 帧: [11] 原版未赋值 ⇒ 清零");
        Assert(f[12] == req[10] && f[13] == req[11], "op225 帧: [12..13]=req[10..11]（*(WORD*)(a2+10)）");
        Assert(f[14] == req[12], "op225 帧: [14]=req[12]（v146[4]）");
        Assert(f[15] == 1, "op225 帧: [15]=result（v146[5]=v88：成员槽找到且 UPDATE 成功 ⇒ 1）");
        Assert(f[16] == req[13], "op225 帧: [16]=req[13] 新 G_Status 回显（v146[6]）");
        Assert(Same(f, 17, req, 14, 8), "op225 帧: [17..24]=req[14..21]（*(QWORD*)(a2+14)）");
        Assert(f[25] == req[22], "op225 帧: [25]=req[22]（v146[15]）");
        Assert(Same(f, 26, req, 23, 8), "op225 帧: [26..33]=req[23..30]（*(QWORD*)(a2+23)）");
        Assert(Same(f, 33, req, 30, 4), "op225 帧: [33..36]=req[30..33]（*(DWORD*)(a2+30)，覆盖 [33] 两侧同值）");
        Assert(Same(f, 17, req, 14, 20), "op225 帧: [17..36] 净效果 = req[14..33] 连续 20B 回显");
        Assert(f[37] == 0, "op225 帧: [37] 原版未赋值 ⇒ 清零");

        Assert(GuildFrames.BuildMemberStatusFrame(req, 0)[15] == 0,
            "op225 帧: 成员槽没找到 / UPDATE 失败 ⇒ [15]=0，但**照样发帧**（原版 :826-845 循环在 if 之外）");
        Assert(GuildFrames.BuildMemberStatusFrame(req, 1, origin: false)[10] == 0,
            "op225 帧: origin=false ⇒ [10]=0（原版 20 槽循环里 [10]=槽==请求方）");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 5. op 226：26B / tag7=0xE2

    /// <summary><c>case 224</c>（<c>:847-918</c>）：26B，<c>[10]=origin</c>、<c>[15]=result</c>，扫不到公会也照发。</summary>
    private static void VerifyGuildTypeFrame()
    {
        byte[] req = Pattern(30, 0x60);

        byte[] f = GuildFrames.BuildGuildTypeFrame(req, 1);
        Assert(f.Length == 26 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 26,
            "op226 帧: 定长 26B（case 224 的 n26/n31_1 = 26）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0xE2 && f[8] == 0xE0 && f[9] == 0x00,
            "op226 帧头: tag 0xE2(=226)（n14680576=14737920=0x00E0E200）");
        Assert(f[10] == 1 && f[11] == 0, "op226 帧: [10]=origin 默认 1 · [11] 原版未赋值 ⇒ 0");
        Assert(f[12] == req[10] && f[13] == req[11], "op226 帧: [12..13]=req[10..11]");
        Assert(f[14] == req[12], "op226 帧: [14]=req[12] 新 G_Type 回显（v146[4]）");
        Assert(f[15] == 1, "op226 帧: [15]=result（v146[5]=v105）");
        Assert(Same(f, 16, req, 13, 8), "op226 帧: [16..23]=req[13..20]（*(QWORD*)(a2+13)）");
        Assert(f[24] == req[21], "op226 帧: [24]=req[21]（v146[14]）");
        Assert(f[25] == 0, "op226 帧: [25] 原版未赋值 ⇒ 清零");

        Assert(GuildFrames.BuildGuildTypeFrame(req, 0)[15] == 0,
            "op226 帧: 公会名扫不到 ⇒ 走 LABEL_98 仍发帧，[15]=0");
        Assert(GuildFrames.BuildGuildTypeFrame(req, 1, origin: false)[10] == 0,
            "op226 帧: origin=false ⇒ [10]=0");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 6. op 80 / op 81：88B / tag7=0x50·0x51

    /// <summary><c>case 78 / 79</c>（<c>:706-783</c>）：88B 纯中继，<c>[12..86]=req[12..86]</c>，
    /// 两 case 帧体逐字节相同，只差 tag7。</summary>
    private static void VerifyRelay88Frames()
    {
        byte[] req = Pattern(100, 0x70);

        byte[] f80 = GuildFrames.BuildRelay88Frame(req, 0x50);
        Assert(f80.Length == 88 && BinaryPrimitives.ReadInt32LittleEndian(f80.AsSpan(1, 4)) == 88,
            "op80 帧: 定长 88B（case 78 的 n88/n79_1 = 88）");
        Assert(f80[0] == 0x38 && f80[5] == 0xF9 && f80[6] == 0x00 && f80[7] == 0x50 && f80[8] == 0xE0 && f80[9] == 0x00,
            "op80 帧头: tag 0x50(=80)（n14694400=14700544=0x00E05000）");
        Assert(f80[10] == 0 && f80[11] == 0, "op80 帧: [10]/[11] 原版未赋值 ⇒ 清零");
        Assert(Same(f80, 12, req, 12, 75), "op80 帧: [12..86]=req[12..86] 共 75B 连续回显（7 段 QWORD/OWORD 写入）");
        Assert(f80[87] == 0, "op80 帧: [87] 原版未赋值 ⇒ 清零");

        byte[] f81 = GuildFrames.BuildRelay88Frame(req, 0x51);
        Assert(f81.Length == 88 && f81[7] == 0x51 && f81[8] == 0xE0,
            "op81 帧: 定长 88B，tag 0x51(=81)（n14694400=14700800=0x00E05100）");
        bool bodySame = true;
        for (int i = 0; i < 88; i++)
        {
            if (i == 7) continue;                       // 唯一差别就是 tag7 所在字节
            if (f80[i] != f81[i]) bodySame = false;
        }
        Assert(bodySame, "op80/op81 帧: 除 [7] 外逐字节相同（两 case 的帧体同源，只有 n14694400 常量不同）");

        ServerConnection.VerifyFrame(f80, 0xE0, 0x00);
        ServerConnection.VerifyFrame(f81, 0xE0, 0x00);
    }

    // ------------------------------------------------- 7. op 53：34B / tag7=0x35（FUN_1400444b0）

    /// <summary><c>case 51 → FUN_1400444b0</c>：34B，<c>[10..18]</c>=内存记录里的公会名（不是请求）、
    /// <c>[19..29]=req[12..22]</c>、<c>[30]</c>=成员槽 +11（G_Status）、<c>[31]</c>=公会记录 +16（G_Type）、
    /// <c>[32]</c>=成员槽 +12 的低字节、<c>[33]=0</c>（int16 存 u8）。</summary>
    private static void VerifyMemberGuildFrame()
    {
        byte[] req = Pattern(40, 0x28);

        byte[] f = GuildFrames.BuildMemberGuildFrame("GUILDX", req, memberStatus: 0x81, guildType: 0x02, nameCode: 0xFF);
        Assert(f.Length == 34 && BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(1, 4)) == 34,
            "op53 帧: 定长 34B（FUN_1400444b0 的 n34/n34_1 = 34）");
        Assert(f[0] == 0x38 && f[5] == 0xF9 && f[6] == 0x00 && f[7] == 0x35 && f[8] == 0xE0 && f[9] == 0x00,
            "op53 帧头: tag 0x35(=53)（n14693632=14693632=0x00E03500）");
        Assert(f[10] == (byte)'G' && f[15] == (byte)'X' && f[18] == 0,
            "op53 帧: [10..18]=公会名 9B 定长槽（记录 +17 起，取自内存而非请求）");
        Assert(Same(f, 19, req, 12, 8), "op53 帧: [19..26]=req[12..19]（*(QWORD*)v19 = *(QWORD*)a3）");
        Assert(Same(f, 26, req, 19, 4), "op53 帧: [26..29]=req[19..22]（*(DWORD*)&v19[7] = *(DWORD*)(a3+7)，覆盖 [26] 同值）");
        Assert(Same(f, 19, req, 12, 11), "op53 帧: [19..29] 净效果 = req[12..22] 连续 11B 回显");
        Assert(f[30] == 0x81, "op53 帧: [30]=成员槽 +11（G_Status，v20 = a4）");
        Assert(f[31] == 0x02, "op53 帧: [31]=公会记录 +16（G_Type，v21 = a5）");
        Assert(f[32] == 0xFF && f[33] == 0,
            "op53 帧: [32]=成员槽 +12 名字码低字节（v22 = (u8)a6）；[33]=0（int16 存 u8）");

        byte[] f2 = GuildFrames.BuildMemberGuildFrame("AB", req, 0, 0, 0x12);
        Assert(f2[10] == (byte)'A' && f2[11] == (byte)'B' && f2[12] == 0,
            "op53 帧: 公会名不足 9B 时余下补 0（定长槽语义）");

        ServerConnection.VerifyFrame(f, 0xE0, 0x00);
    }

    // ------------------------------------------------- 8. op 233：24B + 42B×N / tag7=0xE9（FUN_140044260）

    /// <summary><c>case 231 → FUN_140044260</c>：24B 定长头 + 42B×N；<c>[14..15]</c>/<c>[22..23]</c> 与每行
    /// <c>[26..32]</c> 在原版是未初始化栈残留（⚠ 未取证）⇒ 本实现清零。</summary>
    private static void VerifyUnionInfoFrame()
    {
        byte[] req = Pattern(32, 0x31);

        byte[] empty = GuildFrames.BuildUnionInfoFrame(req, found: false, rivalBackRef: false,
            Array.Empty<GuildFrames.UnionInfoRow>(), collected: 0);
        Assert(empty.Length == 24 && BinaryPrimitives.ReadInt32LittleEndian(empty.AsSpan(1, 4)) == 24,
            "op233 帧: 无联盟行时定长 24B（v3 首址 = 24）");
        Assert(empty[0] == 0x38 && empty[5] == 0xF9 && empty[6] == 0x00 && empty[7] == 0xE9
               && empty[8] == 0xE0 && empty[9] == 0x00,
            "op233 帧头: tag 0xE9(=233)（*(DWORD*)(v3+6)=14739712=0x00E0E900）");
        Assert(empty[10] == 0, "op233 帧: [10]=已写行数 0（v3[10]=v5）");
        Assert(empty[11] == 0, "op233 帧: [11]=v6（公会按序号未命中 ⇒ 0），**仍发帧**"
                               + "（★2026-10-25 P1-1：判据只有公会序号，成员名不参与）");
        Assert(empty[12] == req[10] && empty[13] == req[11], "op233 帧: [12..13]=req[10..11]（*((WORD*)v3+6)=v27）");
        Assert(empty[14] == 0 && empty[15] == 0, "op233 帧: [14..15]=v23 原版从未赋值 ⇒ 清零（⚠ 未取证）");
        Assert(empty[16] == 0 && empty[17] == 0 && empty[18] == 0 && empty[19] == 0,
            "op233 帧: [16..19]=0（*((DWORD*)v3+4) = 0 显式清零）");
        Assert(empty[20] == 0, "op233 帧: [20]=v7 敌对回指标志（无对手 ⇒ 0）");
        Assert(empty[21] == 0, "op233 帧: [21]=n5 收集到的联盟公会数（0）");
        Assert(empty[22] == 0 && empty[23] == 0, "op233 帧: [22..23]=v24 原版从未赋值 ⇒ 清零（⚠ 未取证）");

        var mark1 = new byte[32];
        for (int i = 0; i < 32; i++) mark1[i] = (byte)(0xC0 + i);
        var rows = new[]
        {
            new GuildFrames.UnionInfoRow(3, mark1, "LEADER"),
            new GuildFrames.UnionInfoRow(0, new byte[32], "MATE"),
        };
        byte[] two = GuildFrames.BuildUnionInfoFrame(req, found: true, rivalBackRef: true, rows, collected: 3);
        Assert(two.Length == 24 + 42 * 2 && BinaryPrimitives.ReadInt32LittleEndian(two.AsSpan(1, 4)) == 108,
            "op233 帧: 2 行 ⇒ 24 + 42×2 = 108B（n24 每写一行 +42）");
        Assert(two[10] == 2 && two[11] == 1 && two[20] == 1 && two[21] == 3,
            "op233 帧: [10]=2 行 · [11]=found 1 · [20]=敌对回指 1 · [21]=collected 3（行数与收集数可分离）");
        Assert(two[24] == 3, "op233 帧: 行0 [0]=成员槽计数（FUN_140042cb0 扫 80 槽）");
        Assert(Same(two, 25, mark1, 0, 32),
            "op233 帧: 行0 [1..32]=记录 +97 起的满 32B 会徽（D-05：4 个 undefined8 + 位移覆写的净效果）");
        // 旧实现在此只搬 25B 并把 [26..32] 当"未取证"清零 —— 2026-11-03 运行期实样（夹具 0x41×32/0x5A×32）
        // 与 S9.5 sizeof(Mark)/S13 Mark[32] 双双否定该读法。
        Assert(two[50] == 0xD9 && two[56] == 0xDF,
            "op233 帧: 行0 [26]/[32] = 会徽第 26/32 字节（D-05 回归针：旧实现这里恒 0）");
        Assert(two[57] == (byte)'L' && two[62] == (byte)'R' && two[63] == 0,
            "op233 帧: 行0 [33..41]=公会名 9B 定长槽（记录 +17 起，\"LEADER\" ⇒ [57..62] + 3 个补 0）");
        Assert(two[66] == 0, "op233 帧: 行1 [0]=成员槽计数 0");
        Assert(two[99] == (byte)'M' && two[107] == 0,
            "op233 帧: 行1 [33..41]=公会名（第二条行同样 42B 步进）");

        ServerConnection.VerifyFrame(empty, 0xE0, 0x00);
        ServerConnection.VerifyFrame(two, 0xE0, 0x00);
    }

    // ------------------------------------------------- 9. op 48 的 20 槽广播副本

    /// <summary>
    /// op2 的 31B 广播载荷（原版 <c>case 0</c>，<c>0x140042ED0:159-172</c>）：
    /// <c>[10..29]=req[10..29]</c> 透传、<c>[30]=0</c>。
    /// ★2026-10-25（P2-2）：旧实现把 <c>[28]</c>/<c>[29]</c> 也清零 —— 伪码里只有 <c>v146[20]</c>
    /// （帧 <c>[30]</c>）显式置 0，<c>[28]</c>/<c>[29]</c> 来自 req[28]/req[29] 的写入。
    /// </summary>
    private static void VerifyBroadcast31Frame()
    {
        var req = new byte[40];
        for (int i = 0; i < req.Length; i++) req[i] = (byte)(0x60 + i);

        byte[] f = GuildFrames.BuildBroadcast31(req);
        Assert(f.Length == 31, "op2 广播: 定长 31B（n31 = 31）");
        Assert(Same(f, 10, req, 10, 20), "op2 广播: [10..29] = req[10..29] 原样透传 20B");
        Assert(f[28] == req[28] && f[29] == req[29],
            "op2 广播: [28]/[29] = req[28]/req[29]（★P2-2：旧实现清零，改回必 RED）");
        Assert(f[30] == 0, "op2 广播: [30] = 0（原版 :172 v146[20] = 0，唯一显式清零字节）");

        // 短帧安全：不足 31B 时剩余补 0，不抛不越界（原版裸读的安全替代）。
        var shortReq = new byte[25];
        for (int i = 0; i < shortReq.Length; i++) shortReq[i] = (byte)(0x10 + i);
        byte[] sf = GuildFrames.BuildBroadcast31(shortReq);
        Assert(sf.Length == 31 && Same(sf, 10, shortReq, 10, 15) && sf[25] == 0 && sf[30] == 0,
            "op2 广播: 25B 短帧 ⇒ [10..24] 透传、[25..30] 补 0");
    }

    /// <summary>
    /// <c>FUN_140043d90:132-151</c>：成功支遍历 20 槽，每槽发送前把 <c>v35</c>（帧 <c>[11]</c>）
    /// 改成 <c>j == 请求方槽</c>；帧体其余字节完全不动 ⇒ 广播副本 = <c>BuildCreateFrame(..., origin: false)</c>。
    /// </summary>
    private static void VerifyCreateBroadcastCopy()
    {
        var req = new byte[0x41];
        byte[] name = Encoding.ASCII.GetBytes("GUILDX");
        Array.Copy(name, 0, req, 10, name.Length);
        for (int i = 0; i < 32; i++) req[0x1E + i] = (byte)(0xA0 + i);
        req[0x40] = 0x02;

        byte[] origin = GuildFrames.BuildCreateFrame(req, 1, 7);
        byte[] relayed = GuildFrames.BuildCreateFrame(req, 1, 7, origin: false);

        Assert(origin.Length == 72 && relayed.Length == 72, "op48 广播副本: 与请求方帧同为 72B");
        Assert(origin[11] == 1 && relayed[11] == 0,
            "op48 广播副本: [11]=origin（请求方 1 / 别服 0，原版 v35 = j == i_1）");
        bool onlyOrigin = true;
        for (int i = 0; i < 72; i++)
        {
            if (i == 11) continue;
            if (origin[i] != relayed[i]) onlyOrigin = false;
        }
        Assert(onlyOrigin, "op48 广播副本: 除 [11] 外与请求方帧逐字节相同（同一份 72B 缓冲）");
        Assert(relayed[7] == 0x30 && relayed[10] == 1 && BinaryPrimitives.ReadInt32LittleEndian(relayed.AsSpan(12, 4)) == 7,
            "op48 广播副本: 头 tag 0x30 与 [10]=result、[12..15]=Number 都不随 origin 变");

        ServerConnection.VerifyFrame(relayed, 0xE0, 0x00);
    }

    // ------------------------------------------------- 10. op 48 发送次数（P0-1 双发回归护栏）

    /// <summary>
    /// ★2026-10-25（P0-1）：G 轮台架只锁「两帧仅 [11] 不同」，没锁发送次数 ⇒ 逃逸了
    /// 「成功支先直回请求方、再走 20 槽广播（广播入口 ActiveSlots() 含请求方）⇒ 请求方收 2 帧」。
    /// 本用例把 handler 的唯一发送路径 <see cref="CGuildE0Handler.ExecuteCreateGuildSendsAsync"/>
    /// 配记录型委托跑一遍，按**发送次数**断言：成功支恰 1 次广播 0 次直回；失败支/无广播入口恰 1 次直回。
    /// 把实现改回「直回+广播」必 RED。
    /// </summary>
    private static void VerifyCreateGuildSendCount()
    {
        var req = new byte[0x41];
        byte[] name = Encoding.ASCII.GetBytes("GUILDX");
        Array.Copy(name, 0, req, 10, name.Length);
        for (int i = 0; i < 32; i++) req[0x1E + i] = (byte)(0xA0 + i);
        req[0x40] = 0x02;

        int directCount = 0, broadcastCount = 0;
        byte[]? lastRequester = null, lastOthers = null;
        CGuildE0Handler.DirectSender direct = (f, _) =>
        {
            directCount++; lastRequester = (byte[])f.Clone(); return Task.CompletedTask;
        };
        CGuildE0Handler.TaggedBroadcastSender broadcast = (fo, fr, _, _) =>
        {
            broadcastCount++; lastOthers = (byte[])fo.Clone(); lastRequester = (byte[])fr.Clone();
            return Task.CompletedTask;
        };
        void Run(byte result, bool hasBroadcast)
        {
            directCount = 0; broadcastCount = 0; lastRequester = null; lastOthers = null;
            CGuildE0Handler.ExecuteCreateGuildSendsAsync(req, result, 7, hasBroadcast, requesterConnectionId: 42,
                CancellationToken.None, direct, broadcast).GetAwaiter().GetResult();
        }

        // 成功支 + 广播入口：恰 1 次广播、0 次直回 ⇒ 请求方在整个建会流程里只收 1 帧（P0-1 核心断言）。
        Run(result: 1, hasBroadcast: true);
        Assert(broadcastCount == 1 && directCount == 0,
            $"op48 发送次数: 成功支应恰 1 次广播、0 次直回（直回={directCount} 广播={broadcastCount}）—— 旧实现双发");
        Assert(lastRequester is { Length: 72 } rf && rf[11] == 1,
            "op48 发送次数: 广播送达请求方的帧 72B 且 [11]=1（origin:true）");
        Assert(lastOthers is { Length: 72 } of2 && of2[11] == 0,
            "op48 发送次数: 广播送达别服的帧 72B 且 [11]=0（origin:false）");
        Assert(lastRequester is not null && lastOthers is not null
               && !lastRequester.AsSpan().SequenceEqual(lastOthers.AsSpan()),
            "op48 发送次数: 两份广播变体不是同一引用/同一内容（[11] 必须不同）");

        // 失败支（0/2/3/4）：只回请求方，不广播（原版 :167 单发支）。
        foreach (byte r in new byte[] { 0, 2, 3, 4 })
        {
            Run(r, hasBroadcast: true);
            Assert(directCount == 1 && broadcastCount == 0 && lastRequester is { Length: 72 },
                $"op48 发送次数: result={r} 失败支应恰 1 次直回、0 次广播（直回={directCount} 广播={broadcastCount}）");
        }

        // 成功支但宿主未注入广播入口（台架/单测路径）：退化为恰 1 次直回（单 GS 下与广播等价）。
        Run(result: 1, hasBroadcast: false);
        Assert(directCount == 1 && broadcastCount == 0 && lastRequester is { Length: 72 } fb && fb[11] == 1,
            $"op48 发送次数: 无广播入口时成功支退化直回（直回={directCount} 广播={broadcastCount}，[11]=1）");
    }

    // ------------------------------------------------- 台架工具

    private static byte[] Pattern(int length, int start)
    {
        var b = new byte[length];
        for (int i = 0; i < length; i++) b[i] = (byte)(start + i);
        return b;
    }

    private static bool Same(byte[] frame, int frameOff, byte[] req, int reqOff, int len)
    {
        for (int i = 0; i < len; i++)
        {
            if (frame[frameOff + i] != req[reqOff + i]) return false;
        }
        return true;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Self test failed: " + message);
        }
    }
}

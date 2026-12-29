using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 公会码族（地址簇 <c>0x140364770..0x140367CD0</c>，2026-09-29 地址簇批次）——
/// **15 个 CG 一级码的帧层**。选批 = <c>tools/gs_family_cluster.py</c> 地址邻接聚类；
/// 逐函数判读 = 一手伪码全量（<c>.ida-mcp/_guild/</c> 底稿）。
///
/// <para><b>权威表</b>：</para>
/// <code>
/// 0x50 CGGuildRequestRecv        sub_140364770  入会申请（目标 idx 大端@3..4）
/// 0x51 CGGuildResultRecv         sub_140364A40  入会答复（应答@3，申请人 idx 大端@4..5）
/// 0x52 CGGuildListRecv           sub_140364D80  成员列表（无帧读取 → C2 ⟨len⟩ E5 01 …）
/// 0x53 CGGuildDeleteRecv         sub_140365390  退会/踢人/解散（名字1@3..12，名字2@13..22）
/// 0x54 CGGuildMasterAnswerRecv   sub_140365F00  公会长登记（a2+3==1；非五重门）
/// 0x55 CGGuildMasterInfoSave     sub_140366060  建公会答复（名 9B@4..12 + 纹章 32B@12..43）
/// 0x57 CGGuildMasterCreateCancel sub_1403661E0  取消（无帧读取，清 +1164 的 0x140 态）
/// 0x61 Kin:GuildWar              sub_140366650  公会战应答（a2+3；特殊位掩码 0x37E10100FFFA00）
/// 0x66 Kin:GuildViewport         sub_140366D70  按公会号查（dword@4..7 → C1 3C 66 …）
/// 0xE1 Kin:GuildAssignStatus     sub_140365BE0  联盟申请（子命令@3，类型@4，名 10B@5..14）
/// 0xE2 Kin:GuildAssignType       sub_140366E90  联盟退出（1 字节@3 → C1 05 E2 …）
/// 0xE5 Kin:RelationShipReq       sub_140366FB0  关系请求（类型1@3 类型2@4 idx大端@5..6 标志@7 名8B@8..15）
/// 0xE6 Kin:RelationShipAns       sub_140367600  关系应答（字节@3 类型@4 确认@5 idx大端@6..7）
/// 0xE9 Kin:UnionList             sub_140367880  union 号上报（无帧读取 → DS '0x38' E9 帧）
/// 0xED Kin:GuildMatching         sub_140367CD0  资料上报（dword@4..7 原样转发 DS）
/// </code>
///
/// <para><b>守卫分层</b>：0x50/0x51/0x52/0x53/0x66/E1/E2/E5/E6/E9/ED = 五重门内联
/// （= <see cref="ClientSession.CanActInGame"/>；0x52/0x53/E9 追加「有公会」）；
/// 0x54/0x55/0x57 用片断或不用；0x61 无 index 门。失败 ⇒ 裸 return，不发帧。</para>
///
/// <para><b>错误帧家族</b>（一手常量，Python 换算）：<c>C1 04 E2 ⟨sub⟩</c>（sub ∈ 00/02/03/04/05/06/07/A1..A4/EF）、
/// <c>C1 04 B1 ⟨sub⟩</c>（0x53 专用）、<c>C1 04 60 ⟨sub⟩</c>（0x61 专用）。</para>
///
/// <para><b>DS '0x38' 帧家族</b>（<c>sub_1404CA2E0(qword_144829228, buf)</c> 发往 DataServer）：
/// <c>[0]='8'(0x38) [1]=总长 [2..4]=0 [5]=0xF9 [6..9]=命令标签 [10..11]=玩家 idx</c>，载荷随后。
/// 已验证标签：00 30 E0 建会 · 00 32 E0 加员 · 00 33 E0 删员 · 00 E1/E2/E5/E6/E9 E0 联盟族 ·
/// 02 00 E8 与 05 00 E8 删 PeriodBuff · 53 00 F8 解散 · 05 00 FD 会长登记 · 00 00 28 资料上报。</para>
///
/// <para><b>状态字 +1164</b>：高位 = 状态类（0x100 入会待定 · 0x140 会长提问 · 0x380 联盟战），
/// 低 2 位 = 忙标志；配对清理模式 <c>&amp;=0xFFFF0000; +1168=0; +796=-1</c>。
/// 本重写版尚未建模该字段 ⇒ 0x57/0x50/0x51 等的**状态机分支如实留下**。</para>
///
/// <para><b>⚠ 实装边界（诚实登记）</b>：本类只实装**帧层**（码常量 + 解析记录 + 错误帧/回帧构造器 +
/// DS '0x38' 帧构造器 + 标签常量）。业务分支的**求值层**已拆到 <see cref="GuildProjection"/>
/// （GS 本地公会对象镜像 + JOIN 0x50 / RESULT 0x51 判定序逐支复刻 + E2 子码常量 + 计数器，默认 OFF）；
/// 本类负责把裁决**拼成帧**。公会对象深支（+1440 成员链表/纹章 map）与 LIST 0x52 帧布局**已逐行取证**
/// （<see cref="BuildGuildList"/>，2026-10-29；证据 <c>docs/evidence/gs-guild52-2026-10-29/manifest.md</c>）。
/// 判读底稿：<c>.ida-mcp/_guild/*.c</c>；逐码判读表见取证档；投影接线规格见
/// <c>_功能面对照/impl/CS-公会GS投影-本轮实装.md</c>。</para>
/// </summary>
internal static class GuildProtocol
{
    public const byte CgGuildRequest = 0x50;
    public const byte CgGuildResult = 0x51;
    public const byte CgGuildList = 0x52;
    public const byte CgGuildDelete = 0x53;
    public const byte CgGuildMasterAnswer = 0x54;
    public const byte CgGuildMasterInfoSave = 0x55;
    public const byte CgGuildMasterCreateCancel = 0x57;
    public const byte CgGuildWar = 0x61;
    public const byte CgGuildViewport = 0x66;
    public const byte CgGuildAssignStatus = 0xE1;
    public const byte CgGuildAssignType = 0xE2;
    public const byte CgRelationShipReq = 0xE5;
    public const byte CgRelationShipAns = 0xE6;
    public const byte CgUnionList = 0xE9;
    public const byte CgGuildMatching = 0xED;

    private static readonly byte[] FamilyCodes =
    [
        CgGuildRequest, CgGuildResult, CgGuildList, CgGuildDelete, CgGuildMasterAnswer,
        CgGuildMasterInfoSave, CgGuildMasterCreateCancel, CgGuildWar, CgGuildViewport,
        CgGuildAssignStatus, CgGuildAssignType, CgRelationShipReq, CgRelationShipAns,
        CgUnionList, CgGuildMatching,
    ];

    public static bool IsGuildFamilyCode(byte code) => FamilyCodes.Contains(code);

    // ---- 错误帧家族（一手常量） ----

    /// <summary>C1 04 E2 ⟨sub⟩ —— 公会/联盟通用错误（sub 语义见判读表）。</summary>
    public static byte[] BuildGuildError(byte sub) => [0xC1, 0x04, 0xE2, sub];

    /// <summary><c>C1 04 B1 ⟨result⟩</c> —— 0x53（退会/踢人/解散）族的唯一回帧，两种来路共用：
    /// <list type="bullet">
    /// <item>前置门拒：原生 <c>sub_140365390</c> 的 <c>LABEL_12</c> 把常量 <c>n11601089 = 11601089</c>
    /// （小端 <c>C1 04 B1 00</c>）直接发出 ⇒ <c>result = 0</c>；公会系统开关关、无 <c>+700</c> 绑定、
    /// 名字判据不合、个人码不过 —— <b>四类失败同码</b>，不要拆成不同错误号。</item>
    /// <item>DS 回程转发：原生 <c>sub_140358A70</c> / <c>sub_140358670</c> 在
    /// <c>frame[11] == 1</c> 且名字对得上时，把 <c>HIBYTE</c> 换成 <c>frame[10]</c>（DS 的结果字节）
    /// 再发同一形状 ⇒ <c>result</c> 取 DS 原值（1 = 成功，2 = 攻城战公会拒删，3 = 公会/成员不存在）。</item>
    /// </list></summary>
    public static byte[] BuildGuildDeleteResult(byte result) => [0xC1, 0x04, 0xB1, result];

    /// <summary>C1 05 5D ⟨idxHi&amp;0x7F⟩ ⟨idxLo⟩ —— 成员被移出/退会成功后，原生发给
    /// <b>离队者本人 + 他视口里的玩家</b> 的那一条 5B 通知。
    /// <para>一手：<c>sub_140358A70</c>（DS 0x33 回程处理）L84-99 ——</para>
    /// <code>
    /// LOWORD(n95487169) = 1473;                       // 1473 = 0x05C1 ⇒ 小端 C1 05
    /// BYTE2(n95487169)  = 93;                         // 0x5D = 码
    /// HIBYTE(n95487169) = BYTE1(n23000) &amp; 0x7F;     // 高位带 0x7F 掩码
    /// n23000_1          = n23000;                     // 紧接其后的栈字节 = 低位
    /// sub_14048E280(a1, n23000, &amp;n95487169, 5);      // 发给本人
    /// for ( i = 0; i != 75; ++i ) …                   // 再逐格发给视口表里 type==1||6 的邻居
    /// </code>
    /// <para>★ 整帧 5 字节、长度字节 = 5，索引是<b>大端两字节且高位被 0x7F 抹掉</b>：
    /// 掩码不是笔误，同一函数里另一条 <c>C1 04 B1 ⟨result⟩</c> 用的是 <c>LOWORD = 1217</c>
    /// （<c>0x04C1</c>）而没有掩码 ⇒ 两条各自照抄，不合并成一套「索引写法」。</para>
    /// </summary>
    public static byte[] BuildLeftViewportNotice(int objectIndex) =>
        [0xC1, 0x05, 0x5D, (byte)((objectIndex >> 8) & 0x7F), (byte)(objectIndex & 0xFF)];

    /// <summary>C1 05 56 ⟨result⟩ 00 —— 0x55 建会应答（5B）。
    /// 一手证据：<c>sub_140366060</c> 名字长度门失败支 <c>*(_DWORD *)Str = 39192001</c>，
    /// 39192001 = <c>0x025605C1</c> ⇒ 小端 <c>C1 05 56 02</c>，随后
    /// <c>sub_14048E280(..., Str, 5)</c> —— 长度字节声明的 5B 全发，<b>第 5 字节 = Str[4] = 0</b>。
    /// ★ 2026-10-31 修：此前只发 4B 与声明长度不符（台账 E25）。
    /// </summary>
    public static byte[] BuildGuildCreateResult(byte result) => [0xC1, 0x05, 0x56, result, 0];

    /// <summary>C1 04 60 ⟨sub⟩ —— 0x61 公会战错误（4B 支：原版 <c>sub_140366650</c> 的
    /// <c>n6294977 = 73401537 = 0x046004C1</c> 支，即「战已在进行」等拒绝）。
    /// ★ 2026-10-17 续审：0x61 还有**另一条 13B 支**（无公会 ⇒ <c>C1 0D 60 00…</c>），见
    /// <see cref="BuildGuildWarNoGuild"/> —— 两者不是同一个帧，不可互替。</summary>
    public static byte[] BuildGuildWarError(byte sub) => [0xC1, 0x04, 0x60, sub];

    /// <summary>C1 0D 60 00 ×13 —— 0x61 公会战：**玩家无公会**支。
    /// 一手证据：<c>sub_140366650</c> 首支 <c>if (!v6) { n6294977 = 6294977; sub_14048E280(..., 13); return; }</c>，
    /// 6294977 = <c>0x00600DC1</c> ⇒ 小端 <c>C1 0D 60 00</c>，其余 9B 为栈上 0。
    /// （2026-10-17 续审：原「公会战错误应为 13B」的指控**只对这一支成立**，4B 支同时存在。）</summary>
    public static byte[] BuildGuildWarNoGuild() =>
        [0xC1, 0x0D, 0x60, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>C1 05 96 ⟨idx hi⟩⟨idx lo⟩ —— 0x50 入会申请弹窗（发给目标）。
    /// ★ 2026-10-17 续审订正：索引为**大端**（hi@[3]/lo@[4]）。
    /// 一手证据：<c>sub_140364770</c> 成功支 <c>BYTE3(v18) = BYTE1(n0x658F); BYTE4(v18) = n0x658F;</c>
    /// （<c>n0x658F</c> = 申请人自身对象号）；旧实现写小端，字节序相反。</summary>
    public static byte[] BuildGuildJoinNotify(ushort applicantIndex)
    {
        byte[] packet = [0xC1, 0x05, 0x96, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(3), applicantIndex);
        return packet;
    }

    // ---- 请求解析记录（偏移为一手判读） ----

    /// <summary>0x50：目标玩家 index，大端 word @3..4。</summary>
    public readonly record struct GuildJoinRequest(ushort TargetIndex);

    public static bool TryParseGuildJoin(ReadOnlySpan<byte> packet, out GuildJoinRequest request)
    {
        request = default;
        if (packet.Length < 5 || packet[2] != CgGuildRequest)
        {
            return false;
        }

        request = new GuildJoinRequest(BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(3, 2)));
        return true;
    }

    /// <summary>0x51：应答字节 @3（0=拒绝），申请人 index 大端 @4..5。</summary>
    public readonly record struct GuildJoinAnswer(byte Answer, ushort ApplicantIndex);

    public static bool TryParseGuildJoinAnswer(ReadOnlySpan<byte> packet, out GuildJoinAnswer answer)
    {
        answer = default;
        if (packet.Length < 6 || packet[2] != CgGuildResult)
        {
            return false;
        }

        answer = new GuildJoinAnswer(packet[3], BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4, 2)));
        return true;
    }

    /// <summary>0x53：名字1 @3..12（与角色名比对），名字2 @13..22（安全确认字段）。</summary>
    public readonly record struct GuildDeleteRequest(string Name1, string Name2);

    public static bool TryParseGuildDelete(ReadOnlySpan<byte> packet, out GuildDeleteRequest request)
    {
        request = default;
        if (packet.Length < 23 || packet[2] != CgGuildDelete)
        {
            return false;
        }

        request = new GuildDeleteRequest(
            ReadName(packet.Slice(3, 10)),
            ReadName(packet.Slice(13, 10)));
        return true;
    }

    /// <summary>0x55：公会名 **8B** @4..11 + 纹章 32B @12..43。
    /// ★ 2026-10-17 续审二订正：旧文写「名 9B @4..12、纹章首字节与名尾重叠」——那是**误读**。
    /// 一手证据：<c>sub_140366060</c> 反汇编 <c>mov rbp,[rsi+4]</c>（8B）+ <c>mov [rsp+0x28],0</c>（本地补 NUL，不进 wire）
    /// + <c>movups xmm0,[rsi+0xC]</c> / <c>movups xmm1,[rsi+0x1C]</c>（纹章 32B 起于 [12]）；
    /// 伪码同证：<c>v4=*(QWORD*)(a2+4)</c> · <c>v13=0</c> · <c>v21=*(OWORD*)(a2+12)</c> · <c>v22=*(OWORD*)(a2+28)</c>。
    /// ⇒ 名字长度门 = <c>strlen-3 ∈ [0,5]</c>（3~8 字符），9 字符原版根本不接受。</summary>
    public readonly record struct GuildCreateAnswer(byte Sub, string GuildName, byte[] Emblem);

    public static bool TryParseGuildCreateAnswer(ReadOnlySpan<byte> packet, out GuildCreateAnswer answer)
    {
        answer = default;
        if (packet.Length < 44 || packet[2] != CgGuildMasterInfoSave)
        {
            return false;
        }

        byte[] emblem = packet.Slice(12, 32).ToArray();
        answer = new GuildCreateAnswer(packet[3], ReadGbkName(packet.Slice(4, 8)), emblem);
        return true;
    }

    /// <summary>0x66：公会号 dword @4..7。</summary>
    public static bool TryParseGuildViewport(ReadOnlySpan<byte> packet, out uint guildNumber)
    {
        guildNumber = 0;
        if (packet.Length < 8 || packet[2] != CgGuildViewport)
        {
            return false;
        }

        guildNumber = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(4, 4));
        return true;
    }

    /// <summary>0xE1：子命令 @3（1..3），类型 @4，名字 10B @5..14。</summary>
    public readonly record struct GuildAssignRequest(byte SubCommand, byte Type, string Name);

    public static bool TryParseGuildAssign(ReadOnlySpan<byte> packet, out GuildAssignRequest request)
    {
        request = default;
        if (packet.Length < 15 || packet[2] != CgGuildAssignStatus)
        {
            return false;
        }

        request = new GuildAssignRequest(packet[3], packet[4], ReadName(packet.Slice(5, 10)));
        return true;
    }

    /// <summary>0xE5：类型1 @3（1/2），类型2 @4（1/2），目标 idx 大端 @5..6，标志 @7，名字 8B @8..15。</summary>
    public readonly record struct RelationShipRequest(byte Type1, byte Type2, ushort TargetIndex, byte Flag, string Name);

    public static bool TryParseRelationShipReq(ReadOnlySpan<byte> packet, out RelationShipRequest request)
    {
        request = default;
        if (packet.Length < 16 || packet[2] != CgRelationShipReq)
        {
            return false;
        }

        request = new RelationShipRequest(
            packet[3],
            packet[4],
            BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(5, 2)),
            packet[7],
            ReadName(packet.Slice(8, 8)));
        return true;
    }

    /// <summary>0xE6：字节 @3（回传），类型 @4，确认 @5，目标 idx 大端 @6..7。</summary>
    public readonly record struct RelationShipAnswer(byte Value, byte Type, byte Confirm, ushort TargetIndex);

    public static bool TryParseRelationShipAns(ReadOnlySpan<byte> packet, out RelationShipAnswer answer)
    {
        answer = default;
        if (packet.Length < 8 || packet[2] != CgRelationShipAns)
        {
            return false;
        }

        answer = new RelationShipAnswer(
            packet[3],
            packet[4],
            packet[5],
            BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6, 2)));
        return true;
    }

    // ---- 回帧构造器（客户端面，帧长/偏移一手判读） ----

    /// <summary>0x66 命中：C1 3C 66 00 ⟨公会号 d⟩⟨+1828⟩⟨union 名 8B⟩⟨公会名 8B⟩⟨纹章 32B⟩（60B）。
    /// ★ 2026-10-17 续审订正：**整段右移 1 字节**（旧实现把公会号写在 [3]，原版写在 [4]）。
    /// 一手证据：<c>sub_140366D70</c> 栈缓冲（IDA 反编译 + 反汇编双向核）——
    /// <c>[rsp+20]=0x3CC1</c>（C1 3C）· <c>[rsp+22]=0x66</c> · **<c>[rsp+23] 无写者</c>** ·
    /// <c>[rsp+24]=*v8</c>（公会号 LE32）· <c>[rsp+28]=*(v8+1828)</c> · <c>[rsp+29]=union 名 8B</c> ·
    /// <c>[rsp+31]=*(v8+4)</c>（公会名 8B）· <c>[rsp+39]/[rsp+49]=纹章 32B</c>；send 长度 60。
    /// ⇒ 布局 = 3B 头 + 1B 未初始化填充 + 4B 号 + 1B 状态 + 8B union + 8B 名 + 32B 纹章 + 3B 尾。
    /// 原版 [3] 与 [57..59] 是**未初始化栈字节**（未被任何变量覆盖），本实现按 0 发（同长度、同偏移）。</summary>
    public static byte[] BuildGuildViewport(uint guildNumber, byte statusByte, string unionName, string guildName, byte[] emblem)
    {
        byte[] packet = new byte[0x3C];
        packet[0] = 0xC1;
        packet[1] = 0x3C;
        packet[2] = CgGuildViewport;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), guildNumber);
        packet[8] = statusByte;
        WriteName(packet.AsSpan(9, 8), unionName);
        WriteName(packet.AsSpan(17, 8), guildName);
        emblem.AsSpan(0, Math.Min(32, emblem.Length)).CopyTo(packet.AsSpan(25));
        return packet;
    }

    // ---- 0x52 成员列表（sub_140364D80 逐行取证，2026-10-29）----

    /// <summary>0x52 帧头长度（原生 <c>n56 = 56</c> 起算，记录从 [56] 开始）。</summary>
    public const int GuildListHeaderLength = 56;

    /// <summary>0x52 每成员记录长度（原生 <c>n56 += 13</c>）。</summary>
    public const int GuildListRecordLength = 13;

    /// <summary>0x52 成员槽位上限（原生固定扫 <c>0..79</c>）。</summary>
    public const int GuildListMaxMembers = 80;

    /// <summary>0x52 成员记录（原生三元组 <c>guild+47+11i</c> / <c>+1168+i</c> / <c>+1508+4i</c>）。</summary>
    public readonly record struct GuildListMember(string Name, byte ServerFlag, byte Status);

    /// <summary>
    /// 0x52 头部「公会战对手块」—— 原生按 <c>guild+1836</c>（DS <c>G_Rival</c>）查表取对手对象；
    /// 未命中 ⇒ 42 字节全 0。★ 不是自己的名字/纹章（旧读法已订正）。
    /// </summary>
    public readonly record struct GuildListRival(string Name, byte NameNinthByte, byte MemberCount, byte[]? Mark);

    /// <summary>
    /// <c>0x52 CGGuildListRecv</c> 回帧 —— 复刻 <c>sub_140364D80</c>（伪码 L278-295）：
    /// <code>
    /// C2 ⟨len hi⟩ ⟨len lo⟩    len = 56 + 13·N（BE16，含帧头，上限 1096）
    /// E5 01                   [3..4]（n485 = 0x01E5）
    /// N                       [5] 记录数（1..80）
    /// 00 00                   [6..7] 原版未初始化栈 ⇒ 按 0 发
    /// ⟨score LE32⟩            [8..11] 自己的 G_Score（guild+1440）
    /// ⟨warPoint⟩              [12] 自己的公会战点（guild+1437；未建模 ⇒ 调用方传 0）
    /// ⟨对手名 8B⟩             [13..20]（guild+1836 → map 节点 +4；无对手全 0）
    /// ⟨名第9字节⟩ ⟨对手人数⟩   [21]/[22]（对手 +12 / +45）
    /// ⟨对手纹章 32B⟩          [23..54]（对手 +13..+44）
    /// 00                      [55] 原版未初始化栈 ⇒ 按 0 发
    /// N × 13B 记录：name10B | +1168 字节 | 该字节 ^ 0x80 | G_Status
    /// </code>
    /// 请求体<b>不读任何字节</b>（分发器只传玩家索引）；<c>N == 0</c> 或 &gt; 80 ⇒ 原版整帧不发 ⇒ 返回 <c>null</c>。
    /// 名字是 GBK 原字节，wire 只取前 10B（原生同样可能截断半个双字节字符）。
    /// </summary>
    public static byte[]? BuildGuildList(int score, byte warPoint, in GuildListRival rival,
        IReadOnlyList<GuildListMember> members)
    {
        if (members.Count is 0 or > GuildListMaxMembers)
        {
            return null;
        }

        int length = GuildListHeaderLength + GuildListRecordLength * members.Count;
        var packet = new byte[length];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)length);
        packet[3] = 0xE5;
        packet[4] = 0x01;
        packet[5] = (byte)members.Count;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8, 4), score);
        packet[12] = warPoint;
        WriteGbkName(packet.AsSpan(13, 8), rival.Name);
        packet[21] = rival.NameNinthByte;
        packet[22] = rival.MemberCount;
        if (rival.Mark is { Length: > 0 } mark)
        {
            mark.AsSpan(0, Math.Min(32, mark.Length)).CopyTo(packet.AsSpan(23));
        }

        for (int i = 0; i < members.Count; i++)
        {
            GuildListMember member = members[i];
            Span<byte> record = packet.AsSpan(GuildListHeaderLength + GuildListRecordLength * i,
                GuildListRecordLength);
            WriteGbkName(record[..10], member.Name);
            record[10] = member.ServerFlag;
            record[11] = (byte)(member.ServerFlag ^ 0x80);
            record[12] = member.Status;
        }

        return packet;
    }

    /// <summary>对手名第 9 字节（原生 <c>+12</c>，来自 0x36 <c>frame[24]</c>）。</summary>
    public static byte GuildNameNinthByte(string name)
    {
        byte[] bytes = EncodeGbk(name);
        return bytes.Length > 8 ? bytes[8] : (byte)0;
    }

    private static byte[] EncodeGbk(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }

        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        return System.Text.Encoding.GetEncoding("GBK").GetBytes(value);
    }

    /// <summary>GBK 原字节写入定长槽；超长直接截断（不按字符边界断开，原生同样如此）。</summary>
    internal static void WriteGbkName(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = EncodeGbk(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    /// <summary>0xE2 回帧：C1 05 E2 ⟨请求字节⟩⟨结果⟩（10=无公会，11=+724!=128）。</summary>
    public static byte[] BuildGuildAssignType(byte requestByte, byte result) => [0xC1, 0x05, 0xE2, requestByte, result];

    /// <summary>0xE1 回帧：C1 0F E1 ⟨子命令⟩⟨结果⟩⟨名字 10B⟩（15B；结果 33=特殊态直通，16/17/18=各失败）。</summary>
    public static byte[] BuildGuildAssignResult(byte subCommand, byte result, string name)
    {
        byte[] packet = new byte[0x0F];
        packet[0] = 0xC1;
        packet[1] = 0x0F;
        packet[2] = CgGuildAssignStatus;
        packet[3] = subCommand;
        packet[4] = result;
        WriteName(packet.AsSpan(5, 10), name);
        return packet;
    }

    /// <summary>0xE5 结果通知：C1 08 E6 ⟨类型1⟩⟨类型2⟩⟨结果⟩⟨idx hi⟩⟨idx lo⟩（8B；结果 17..30 见判读表）。
    /// ★ 2026-09-29 三批订正：code 字节为 <b>0xE6</b>（sub_140366FB0 实码 `BYTE2 = -26`），
    /// 首批判读曾误作 0xE2 —— 4 字节错误帧家族才是 E2，8 字节中继/通知帧是 E6。</summary>
    public static byte[] BuildRelationShipNotify(byte type1, byte type2, byte result, ushort targetIndex)
    {
        byte[] packet = [0xC1, 0x08, 0xE6, type1, type2, result, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), targetIndex);
        return packet;
    }

    /// <summary>0xE5 成功转发：C1 10 34 ⟨类型1⟩⟨类型2⟩⟨发起者 idx hi/lo⟩ **00** ⟨名字 8B⟩（16B，发给目标）。
    /// ★ 2026-10-17 续审二订正：名字起于 **[8]**，[7] 恒 0 —— 旧实现从 [7] 起写，整段左移 1B。
    /// 一手证据：<c>sub_140366FB0</c> 反汇编（缓冲基址 = rbp+0xF）：
    /// <c>mov word [rbp+0xF],0x10C1</c>（C1 10）· <c>mov byte [rbp+0x11],0x34</c>（[2]）·
    /// <c>mov qword [rbp+0x10],0</c>（[1..8] 清零）· <c>mov byte [rbp+0x12/0x13],[rsi+3/4]</c>（[3]/[4]）·
    /// <c>shr edi,8</c> 后 <c>[rbp+0x15]=dil</c> 与 <c>[rbp+0x14]=dil</c>（[5..6] = idx 大端）·
    /// <c>mov qword [rbp+0x17],[rsi+8]</c>（**[8..15] = 名字 8B**）· <c>r9d=0x10</c> send 16。</summary>
    public static byte[] BuildRelationShipInvite(byte type1, byte type2, ushort requesterIndex, string name)
    {
        byte[] packet = new byte[0x10];
        packet[0] = 0xC1;
        packet[1] = 0x10;
        packet[2] = 0x34;
        packet[3] = type1;
        packet[4] = type2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), requesterIndex);
        WriteName(packet.AsSpan(8, 8), name);
        return packet;
    }

    /// <summary>0xE6 邀请通知：C1 08 E6 ⟨回传字节⟩⟨类型⟩ 0x20 ⟨idx hi⟩⟨idx lo⟩（8B，发给目标）。
    /// ★ 2026-09-29 三批订正：code 字节为 <b>0xE6</b>（sub_140367600 实码 `v34[2] = -26`），
    /// 首批判读曾误作 0xE2。</summary>
    public static byte[] BuildRelationShipAnswerNotify(byte value, byte type, ushort targetIndex)
    {
        byte[] packet = [0xC1, 0x08, 0xE6, value, type, 0x20, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), targetIndex);
        return packet;
    }

    /// <summary>0x61 开战广播：C1 0D 62 ⟨敌公会名 8B⟩⟨+1434⟩⟨+1436⟩（13B，逐成员）。</summary>
    public static byte[] BuildGuildWarStart(string enemyGuildName, byte flagA, byte flagB)
    {
        byte[] packet = new byte[0x0D];
        packet[0] = 0xC1;
        packet[1] = 0x0D;
        packet[2] = 0x62;
        WriteName(packet.AsSpan(3, 8), enemyGuildName);
        packet[11] = flagA;
        packet[12] = flagB;
        return packet;
    }

    // ---- DS '0x38' 帧构造器（发往 DataServer，帧头家族一手） ----

    /// <summary>
    /// 组一帧 DS '0x38'：<c>[0]='8' [1]=总长 [2..4]=0 [5]=0xF9 [6..9]=标签 [10..11]=idx</c> +
    /// 载荷。标签三字节（如 00 30 E0）+ 帧尾标签字节由调用方给全。
    /// </summary>
    public static byte[] BuildDataServerFrame(ushort playerIndex, byte[] tag3, byte tailTag, ReadOnlySpan<byte> payload)
    {
        int length = 12 + payload.Length;
        byte[] packet = new byte[length];
        packet[0] = 0x38;
        packet[1] = (byte)length;
        packet[5] = 0xF9;
        tag3.AsSpan(0, 3).CopyTo(packet.AsSpan(6));
        packet[9] = tailTag;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(10), playerIndex);
        payload.CopyTo(packet.AsSpan(12));
        return packet;
    }

    // ---- DS '0x38' 帧标签常量（一手：类注释「已验证标签」表 + sub_140364A40 接受支实证）----
    //
    // ★ 这些三字节标签是 BuildDataServerFrame 的 tag3 入参。RESULT 0x51 接受成功支
    //   （sub_140364A40 尾段）实证：n14692864 = 0x00E03200 ⇒ 小端 [6..9] = 00 32 E0 00
    //   ⇒ tag3 = {00,32,E0}（加员）、tailTag = 0x00。其余标签同源于类注释「已验证标签」表。
    //
    // ⚠ 诚实登记：加员/删员 DS 帧的**载荷布局**只部分取证 —— sub_140364A40 的 32B 局部缓冲为
    //   [0]=0x38 [1..4]=len(32) [5]=0xF9 [6..9]=00 32 E0 00 [10..17]=申请人角色名(8B)
    //   [18]=公会状态字节 [19..29]=名字(11B) [30..31]=申请人 idx(大端)，与通用
    //   BuildDataServerFrame 的「[10..11]=idx · [12..]=payload」布局**不同** ⇒ 不套通用构造器、
    //   不伪造专用构造器；求值层见 GuildProjection（其 RESULT 接受支只置本地态 + 记数，
    //   DS egress 帧留待协调器按上列 32B 布局接线，记 GuildProjectionCounters.ResultAccepted）。

    /// <summary>DS '0x38' 标签：建会（<c>00 30 E0</c>）。</summary>
    public static readonly byte[] DsTagGuildCreate = [0x00, 0x30, 0xE0];

    /// <summary>DS '0x38' 标签：加员（<c>00 32 E0</c>，sub_140364A40 接受支实证）。</summary>
    public static readonly byte[] DsTagMemberAdd = [0x00, 0x32, 0xE0];

    /// <summary>DS '0x38' 标签：删员（<c>00 33 E0</c>）。</summary>
    public static readonly byte[] DsTagMemberDel = [0x00, 0x33, 0xE0];

    /// <summary>DS '0x38' 标签：ArcaBattle 战盟标记注销，不能替代公会解散（<c>53 00 F8</c>）。</summary>
    public static readonly byte[] DsTagArcaGuildMarkDelete = [0x53, 0x00, 0xF8];

    /// <summary>DS '0x38' 标签：WebBank 读取，不能当作会长登记（<c>05 00 FD</c>）。</summary>
    public static readonly byte[] DsTagWebBankRead = [0x05, 0x00, 0xFD];

    private static string ReadName(ReadOnlySpan<byte> source)
    {
        int end = source.IndexOf((byte)0);
        if (end < 0)
        {
            end = source.Length;
        }

        return System.Text.Encoding.ASCII.GetString(source[..end]);
    }

    private static string ReadGbkName(ReadOnlySpan<byte> source)
    {
        int end = source.IndexOf((byte)0);
        if (end < 0) end = source.Length;
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        return System.Text.Encoding.GetEncoding("GBK").GetString(source[..end]);
    }

    private static void WriteName(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }
}

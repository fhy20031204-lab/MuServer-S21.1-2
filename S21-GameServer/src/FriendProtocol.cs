using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace MuServer.GameServer;

/// <summary>
/// 好友系统码族（<b>地址簇</b> <c>0x14020C520..0x14020DAA0</c>，2026-10-18）——
/// **11 个 CG 一级码的帧层 + EXDataServer 隧道封装**。
///
/// <para><b>为什么这 11 个码是一个批次（三条独立线索互相印证）</b>：</para>
/// <list type="number">
/// <item><b>日志串</b>：<c>0xC1</c> 自报 <c>CFriendSystem::FriendAddRequest</c>，
/// 伪码库中「含 Friend 字样」的函数共 9 个，全部落在 <c>0x14020B880..0x14020DAA0</c> 这一段。</item>
/// <item><b>共享被调</b>：11 个 handler <b>全部</b>调用同一个封装器 <c>sub_14020B700</c>
/// （.ida-mcp/_gob_family.py 离线直出，非人工点名）。</item>
/// <item><b>地址邻接</b>：全部落在 <c>0x14020C520..0x14020DAA0</c>（跨度 +0x1580），
/// 中间无外族函数插入；同段另有 4 个族内助手（<c>B700/B7C0/B880/D460</c>）。</item>
/// </list>
///
/// <para><b>★★ 本族最关键的一条定性：业务不在 GS，在 EXDataServer。</b>
/// 11 个 handler 的形态完全一致 —— 五重门 → 组装一帧 → <c>sub_14020B700</c> 封装 → 发给 EXDS：
/// <code>
/// sub_14020B700(obj, inner, len):
///   if inner[0] == 0xC1:  out = C1 (len+1) E1 inner[2] inner[3..len-1]      // 27B for a 26B inner
///   if inner[0] == 0xC2:  out = C2 (len+1:u16) E1 inner[3] inner[4..len-1]
///   else: return
///   sub_1404DF4C0(&amp;unk_1493C47F0, out, len+1)                              // 真正的发送
/// </code>
/// ⇒ <c>0xE1</c> 是**好友/EX 通道码**，<c>inner[2]</c>（下文「隧道子码」）是好友系统自己的功能号。
/// GS 上行不查库、不建关系；EXDS处理后回推，GS按FriendReplyProtocol转换已证的客户端通知/结果。
/// </para>
///
/// <para><b>权威表</b>（一手伪码；帧头 = 伪码里 <c>__int16 n&lt;常量&gt;</c> 声明的小端字节 +
/// <c>char n&lt;常量&gt;</c> 隧道子码，见 §帧头取证）：</para>
/// <code>
/// 内码  wire  handler       inner 帧头   len  隧道子码  语义（一手日志串）
/// 0xC0  0x50  sub_14020C520 C1 12       18   0x60     好友列表请求
/// 0xC1  0x51  sub_14020C7E0 C1 1A       26   0x63     FriendAddRequest
/// 0xC2  0xF1  sub_14020CBD0 C1 1A       26   0x64     FriendWaitAnswer（★ 客户端可达，有真帧）
/// 0xC3  0x52  sub_14020CDB0 C1 1A       26   0x65     FriendDelete
/// 0xC4  0x4A  sub_14020C680 C1 12       18   0x62     FriendState
/// 0xC5  0xC5  sub_14020D130 C2 变长     Size+88 0x70 Friend mail send（>1000B 走 D460 拒）
/// 0xC7  0x30  sub_14020D7A0 C1 12       18   0x72     Friend Mail read Index:%d
/// 0xC8  0x40  sub_14020D920 C1 12       18   0x73     Friend mail（同形）
/// 0xC9  0x9F  sub_14020D650 C1 10       16   0x71     Friend mail list request
/// 0xCA  0x3D  sub_14020CF70 C1 1A       26   0x66     ChatRoomCreate
/// 0xCB  0x19  sub_14020DAA0 C1 20       32   0x74     ChatInvite
/// </code>
/// <para>★ 隧道子码 <b>0x60..0x74 是一段连续区间</b>（96..116），中间只缺 0x61/0x67~0x6F ——
/// 这是「同一 EXDS 好友子系统」的最强结构性证据。</para>
///
/// <para><b>载荷布局（inner 帧，逐字节）</b>：所有码都是
/// <c>[0]=0xC1 [1]=len [2]=子码 [3]=见下 [4..5]=会话槽(LE16) [6..15]=自己角色名(10B) …</c>，
/// 差异只在 <c>[3]</c> 与 <c>[16..]</c>：</para>
/// <code>
/// 0xC0/0xC9  [16]=dword_1444D4260 低字节(0xC0) / 无(0xC9)        [17]=未初始化
/// 0xC4      [16]=客户端帧[3]（回显）                             [17]=未初始化
/// 0xC1/0xC2 [16..25]=目标角色名 10B（客户端帧 [4..13]）
///           0xC2 额外把客户端 [3] 回显进 inner[3]
/// 0xC3/0xCA/0xCB  [16..25]=客户端帧 [3..12] 的 10B（0xCB 邀请另带 [14..15]u16 + [16..19]u32，[13] 不转发）
/// 0xC7/0xC8  [6..7]=客户端帧[4..5] 邮件索引 u16；[8..15]=自己名前 8B；[16..17]=自己名后 2B
/// 0xC5      C2 变长：见 <see cref="BuildMailSend"/>
/// </code>
///
/// <para><b>⚠ 实装边界（诚实登记，勿读成「全族已实装业务」）</b>：
/// 本类只做 <b>帧层 + 隧道封装</b>，因为原版的业务确实只在 EXDS 侧。GS 侧的可证行为是
/// 「过门 ⇒ 把原版等价的那一帧发给 EXDS」，故这一段可以做到**逐字节忠实**。
/// 不实的部分：</para>
/// <list type="bullet">
/// <item><b>「好友系统不可用」提示支</b>：<c>sub_1404DEDA0(&amp;unk_1493C47F0)</c> 为假时，
/// 原版走 <c>sub_1403BBE00(...,890)</c> 取文案 + <c>sub_1403EB490</c> 发给客户端。
/// ★ 2026-10-30：帧体已按 <c>sub_1403EB490</c> 取证（<see cref="GmCommandProtocol.BuildNoticeFrame"/>），
/// 文案取 LanguageDataPath 第 890 条；EXDS 未连接时 GS 发该帧。</item>
/// <item><b>0xC1 的「目标是非玩家」支</b>：原版打 HACKTOOL 日志并**强制断开客户端**
/// （<c>checksocket</c> 链）。本实现无 NPC 会话模型 ⇒ 该支不可达，登记待接线。</item>
/// <item><b>EXDS → GS 回程</b>：<c>sub_14020D460</c> 是邮件结果回调（出
/// <c>C1 08 41 ⟨result⟩⟨guid u32⟩</c> 并在 <c>result==1</c> 时扣 1000 元）——
/// 2026-10-24 已随名册（0x60 → C2 .. D3）与邮件四回帧一起接线
/// （OnEXDataServerFrame + FriendReplyProtocol + 上行 BuildMailSend 的 D130 重建）。</item>
/// </list>
/// </summary>
internal static class FriendProtocol
{
    // ---- 内码（= 原版分发器 case 值）----
    public const byte CgFriendList = 0xC0;
    public const byte CgFriendAddRequest = 0xC1;
    public const byte CgFriendWaitAnswer = 0xC2;
    public const byte CgFriendDelete = 0xC3;
    public const byte CgFriendStateRequest = 0xC4;
    public const byte CgFriendMailSend = 0xC5;
    public const byte CgFriendMailRead = 0xC7;
    public const byte CgFriendMailErase = 0xC8;
    public const byte CgFriendMailList = 0xC9;
    public const byte CgChatRoomCreate = 0xCA;
    public const byte CgChatInvite = 0xCB;

    /// <summary>隧道子码（EXDS 好友系统功能号）。★ 0x60..0x74 连续区间。</summary>
    public const byte SubFriendList = 0x60;
    public const byte SubFriendState = 0x62;
    public const byte SubFriendAddRequest = 0x63;
    public const byte SubFriendWaitAnswer = 0x64;
    public const byte SubFriendDelete = 0x65;
    public const byte SubChatRoomCreate = 0x66;
    public const byte SubFriendMailSend = 0x70;
    public const byte SubFriendMailList = 0x71;
    public const byte SubFriendMailRead = 0x72;
    public const byte SubFriendMailErase = 0x73;
    public const byte SubChatInvite = 0x74;

    /// <summary>EX 通道码：<c>sub_14020B700</c> 插入到外层帧 [2] 的那一字节。</summary>
    public const byte ExChannelCode = 0xE1;

    /// <summary>邮件发送费（原版 <c>sub_14020D460</c>：<c>result==1</c> 时 <c>-1000</c>）。</summary>
    public const long MailSendFee = 1000;

    /// <summary>邮件体上限（原版 <c>Size &gt; 0x3E8</c> ⇒ 走 D460 拒绝支）。</summary>
    public const int MailBodyLimit = 0x3E8;

    /// <summary>角色名固定 10 字节（原版 <c>obj+142</c> 起的 <c>memcpy(…,10)</c>）。</summary>
    public const int NameLength = 10;

    /// <summary>
    /// 帧尾 IP 槽固定 16 字节（NUL 填充 Latin1，与 ChatServer 0x50 授权帧的 16B 定长单元同构）。
    /// ★ 仅 <see cref="BuildChatRoomCreate"/> / <see cref="BuildChatInvite"/> 的**本栈扩展形态**使用 ——
    /// 原生 0x66/0x74 inner 帧不带 IP（0x66 恰好 26B 结束），而 ChatServer 的 0x50 准入授权
    /// （ControlIPActive=1 出厂值）需要玩家 IP、原生全栈无生产者（29 号报告 P0-1）。
    /// </summary>
    public const int IpCellLength = 16;

    private static readonly byte[] FamilyCodes =
    {
        CgFriendList, CgFriendAddRequest, CgFriendWaitAnswer, CgFriendDelete, CgFriendStateRequest,
        CgFriendMailSend, CgFriendMailRead, CgFriendMailErase, CgFriendMailList, CgChatRoomCreate, CgChatInvite,
    };

    public static bool IsFamilyCode(byte code) => Array.IndexOf(FamilyCodes, code) >= 0;

    /// <summary>内码 → 隧道子码（原版每个 handler 的 <c>char n&lt;常量&gt;</c>）。</summary>
    public static byte TunnelSubCode(byte code) => code switch
    {
        CgFriendList => SubFriendList,
        CgFriendStateRequest => SubFriendState,
        CgFriendAddRequest => SubFriendAddRequest,
        CgFriendWaitAnswer => SubFriendWaitAnswer,
        CgFriendDelete => SubFriendDelete,
        CgChatRoomCreate => SubChatRoomCreate,
        CgFriendMailSend => SubFriendMailSend,
        CgFriendMailList => SubFriendMailList,
        CgFriendMailRead => SubFriendMailRead,
        CgFriendMailErase => SubFriendMailErase,
        CgChatInvite => SubChatInvite,
        _ => 0,
    };

    /// <summary>内码 → 客户端 wire 码（台账 <c>client_code</c> 列，经 <c>sub_1401A4420</c> 归一化）。</summary>
    public static byte WireCode(byte code) => code switch
    {
        CgFriendList => 0x50,
        CgFriendAddRequest => 0x51,
        CgFriendWaitAnswer => 0xF1,
        CgFriendDelete => 0x52,
        CgFriendStateRequest => 0x4A,
        CgFriendMailSend => 0xC5,
        CgFriendMailRead => 0x30,
        CgFriendMailErase => 0x40,
        CgFriendMailList => 0x9F,
        CgChatRoomCreate => 0x3D,
        CgChatInvite => 0x19,
        _ => 0,
    };

    // ────────────────────────────────────────────────────────────────
    // inner 帧构造器（原版每个 handler 在栈上拼的那一帧）
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 通用 inner 帧：<c>C1 len 子码 [3] slot(LE16) 自己名(10B) [16..] tail</c>。
    /// <paramref name="byte3"/> 见各码取证（0xC2 wait-answer 回显客户端 [3]；其余为未初始化 ⇒ 取 0）。
    /// </summary>
    public static byte[] BuildInner(
        byte tunnelSubCode,
        byte byte3,
        ushort sessionSlot,
        string selfName,
        ReadOnlySpan<byte> tail,
        int totalLength)
    {
        var frame = new byte[totalLength];
        frame[0] = 0xC1;
        frame[1] = (byte)totalLength;
        frame[2] = tunnelSubCode;
        frame[3] = byte3;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionSlot);
        WriteName(frame.AsSpan(6, NameLength), selfName);
        if (tail.Length > 0)
        {
            tail.CopyTo(frame.AsSpan(16, Math.Min(tail.Length, totalLength - 16)));
        }

        return frame;
    }

    /// <summary>0xC0 好友列表：<c>C1 12 60 ? slot 自己名(10B) ⟨全局开关⟩ ?</c>。</summary>
    public static byte[] BuildFriendList(ushort slot, string selfName, byte globalFlag) =>
        BuildInner(SubFriendList, 0, slot, selfName, new[] { globalFlag }, 18);

    /// <summary>0xC4 好友状态请求：<c>C1 12 62 ? slot 自己名(10B) ⟨客户端[3]⟩ ?</c>。</summary>
    public static byte[] BuildFriendState(ushort slot, string selfName, byte echo) =>
        BuildInner(SubFriendState, 0, slot, selfName, new[] { echo }, 18);

    /// <summary>0xC1 加好友请求：<c>C1 1A 63 ? slot 自己名(10B) 目标名(10B)</c>。</summary>
    public static byte[] BuildFriendAddRequest(ushort slot, string selfName, ReadOnlySpan<byte> targetName) =>
        BuildInner(SubFriendAddRequest, 0, slot, selfName, targetName, 26);

    /// <summary>
    /// 0xC2 等待应答：<c>C1 1A 64 ⟨客户端[3]⟩ slot 自己名(10B) 目标名(10B)</c>。
    /// ★ 唯一一个把客户端 [3] 回显进 inner[3] 的码（原版 <c>v20 = *(_BYTE*)(a2+3)</c>）。
    /// </summary>
    public static byte[] BuildFriendWaitAnswer(ushort slot, string selfName, byte clientSub, ReadOnlySpan<byte> targetName) =>
        BuildInner(SubFriendWaitAnswer, clientSub, slot, selfName, targetName, 26);

    /// <summary>0xC3 好友删除：<c>C1 1A 65 ? slot 自己名(10B) ⟨客户端[3..12]⟩</c>。</summary>
    public static byte[] BuildFriendDelete(ushort slot, string selfName, ReadOnlySpan<byte> clientName) =>
        BuildInner(SubFriendDelete, 0, slot, selfName, clientName, 26);

    /// <summary>
    /// 0xCA 创建聊天房间：原生形 <c>C1 1A 66 ? slot 自己名(10B) ⟨客户端[3..12]⟩</c>。
    /// <paramref name="selfIp"/>/<paramref name="friendIp"/> 任一非 null 时，帧尾追加两个 16B IP 槽
    /// （selfIp@26、friendIp@42，null 槽写全 0）—— ★ 本栈扩展形态，非原生布局：EXDS 收到后会在
    /// 转发 A0 之前对 ChatServer 发 <c>C1 23 50</c> 准入授权（29 号 P0-1 的生产链）。
    /// 两参都为 null 时保持原生 26B 逐字节不变（台架/A-B 探针的缺省路径）。
    /// </summary>
    public static byte[] BuildChatRoomCreate(
        ushort slot,
        string selfName,
        ReadOnlySpan<byte> clientName,
        IPAddress? selfIp = null,
        IPAddress? friendIp = null)
    {
        byte[] frame = BuildInner(SubChatRoomCreate, 0, slot, selfName, clientName, 26);
        if (selfIp is null && friendIp is null)
        {
            return frame;
        }

        byte[] extended = new byte[26 + IpCellLength * 2];
        frame.CopyTo(extended, 0);
        extended[1] = (byte)extended.Length;
        WriteIpCell(extended.AsSpan(26, IpCellLength), selfIp);
        WriteIpCell(extended.AsSpan(42, IpCellLength), friendIp);
        return extended;
    }

    /// <summary>0xC9 邮件列表请求：<c>C1 10 71 ? slot 自己名(10B)</c>（无客户端载荷）。</summary>
    public static byte[] BuildMailList(ushort slot, string selfName) =>
        BuildInner(SubFriendMailList, 0, slot, selfName, ReadOnlySpan<byte>.Empty, 16);

    /// <summary>
    /// 0xC7 邮件读取：<c>C1 12 72 ? slot ⟨索引 u16⟩ 自己名(10B)</c>。
    /// ★ 与同族其它码不同 —— 索引在自己的名**之前**（原版 <c>v18 = *(WORD*)(a2+4)</c> 落在 [6..7]）。
    /// </summary>
    public static byte[] BuildMailRead(ushort slot, string selfName, ushort mailIndex)
    {
        var frame = new byte[18];
        frame[0] = 0xC1;
        frame[1] = 18;
        frame[2] = SubFriendMailRead;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), slot);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), mailIndex);
        WriteName(frame.AsSpan(8, NameLength), selfName);
        return frame;
    }

    /// <summary>0xC8 邮件删除：与 <see cref="BuildMailRead"/> 同形，子码 0x73。</summary>
    public static byte[] BuildMailErase(ushort slot, string selfName, ushort mailIndex)
    {
        byte[] frame = BuildMailRead(slot, selfName, mailIndex);
        frame[2] = SubFriendMailErase;
        return frame;
    }

    /// <summary>
    /// 0xCB 聊天邀请：<c>C1 20 74 ? slot 自己名(10B) ⟨客户端[3..12]⟩ ⟨客户端[14..15]u16⟩ ⟨客户端[16..19]u32⟩</c>。
    /// ⚠ 客户端 <c>[13]</c> **不转发**（原版逐字段赋值，中间这一字节没人读）—— 如实复刻。
    /// <paramref name="invitedIp"/> 非 null 时帧尾追加一个 16B IP 槽（@32）—— ★ 本栈扩展形态
    /// （被邀玩家将持票连 ChatServer，EXDS 在 A1 前对其发 0x50，见 <see cref="BuildChatRoomCreate"/>）。
    /// </summary>
    public static byte[] BuildChatInvite(
        ushort slot,
        string selfName,
        ReadOnlySpan<byte> clientFrame,
        IPAddress? invitedIp = null)
    {
        var frame = new byte[32];
        frame[0] = 0xC1;
        frame[1] = 32;
        frame[2] = SubChatInvite;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), slot);
        WriteName(frame.AsSpan(6, NameLength), selfName);
        CopyAt(clientFrame, 3, frame, 16, 8);
        CopyAt(clientFrame, 11, frame, 24, 2);
        CopyAt(clientFrame, 14, frame, 26, 2);
        CopyAt(clientFrame, 16, frame, 28, 4);
        if (invitedIp is null)
        {
            return frame;
        }

        byte[] extended = new byte[32 + IpCellLength];
        frame.CopyTo(extended, 0);
        extended[1] = (byte)extended.Length;
        WriteIpCell(extended.AsSpan(32, IpCellLength), invitedIp);
        return extended;
    }

    /// <summary>
    /// 0xC5 邮件发送，按原版 <c>sub_14020D130</c> 逐字段重建（2026-10-24 P0-2：旧布局错位 34B 且
    /// 四个字段块整体缺失、C2 长度误用小端、<paramref name="slot"/> 形参从未落帧）：
    /// <code>
    /// [0]=C2  [1..2]=Size+88 大端  [3]=0x70
    /// [4..5]=会话号(n0x658F, LE16)  [6..7]=未初始化(原版栈残留, 置 0)
    /// [8..11]=客户端[4..7](u32)    [12..21]=自己名(obj+142, 10B)
    /// [22..31]=ToName(客户端[8..17])[32..47]=客户端[18..33]
    /// [48..63]=客户端[34..49]      [64]/[65]=客户端[50]/[51]
    /// [66..67]=Size(LE16)          [68..87]=obj+1077..1096(Photo 20B, 重写无模型 ⇒ 0)
    /// [88..]=邮件体(客户端[54..])
    /// </code>
    /// <para>原版把 <c>Size = *(WORD*)(a2+52)</c>（邮件体长）算进总长 <c>Size+88</c>；
    /// 邮件体 <c>&gt; 0x3E8</c> 时**不发这一帧**，改走 <c>sub_14020D460</c> 拒绝支。
    /// 本构造器只负责可发路径；超限由调用方判。</para>
    /// </summary>
    public static byte[] BuildMailSend(ushort slot, string selfName, ReadOnlySpan<byte> clientFrame, int bodyLength)
    {
        int total = bodyLength + 88;
        var frame = new byte[total];
        frame[0] = 0xC2;
        // D130:107/116-117 - v37[1] = (Size+88)>>8, v37[2] = Size+88: big-endian, and the
        // EXDS-side decoder (MuPacketStreamDecoder) reads C2 lengths big-endian; the old
        // little-endian write made the decoder wait for tens of thousands of bytes forever.
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)total);
        frame[3] = SubFriendMailSend;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), slot);   // D130:119-120 n0x658F_2
        CopyAt(clientFrame, 4, frame, 8, 4);      // v39 = *(DWORD*)(a2+4)
        WriteName(frame.AsSpan(12, NameLength), selfName);   // v40/v41 = obj+142
        CopyAt(clientFrame, 8, frame, 22, 10);    // v42/v43 = a2+8..17 (ToName)
        CopyAt(clientFrame, 18, frame, 32, 16);   // v44 = *(_OWORD*)(a2+18)
        CopyAt(clientFrame, 34, frame, 48, 16);   // v45 = *(_OWORD*)(a2+34)
        CopyAt(clientFrame, 50, frame, 64, 1);    // v46 = a2+50
        CopyAt(clientFrame, 51, frame, 65, 1);    // v47 = a2+51
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(66, 2), (ushort)bodyLength);  // Size_1
        // [68..87] = obj+1077(16B) + obj+1093(4B): the character's 20-byte photo blob.
        // The rewrite has no modelled photo field, so it stays zero; EXDS stores it
        // verbatim into T_FriendMail.Photo (sub_140005800 binds exactly 20 bytes).
        CopyAt(clientFrame, 54, frame, 88, bodyLength);   // j_memcpy(v51, a2+54, Size)
        return frame;
    }

    // ────────────────────────────────────────────────────────────────
    // 隧道封装（原版 sub_14020B700，逐字节复刻）
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 把 inner 帧封装成 EXDS 隧道帧（原版 <c>sub_14020B700</c>）：
    /// <code>
    /// inner C1:  C1 (len+1) E1 inner[2] inner[3..len-1]
    /// inner C2:  C2 (len+1:u16 大端) E1 inner[3] inner[4..len-1]
    /// 其它:      不发送（返回 null）
    /// </code>
    /// ★ <c>inner[2]</c>（C1）或 <c>inner[3]</c>（C2）被搬到外层 <c>[3]</c>，<c>0xE1</c> 插到外层 <c>[2]</c>。
    /// ★ C2 长度是**大端** —— 与 EXDS 侧 <c>ExProtocol.WrapForGameServer</c>（同为 B700 的镜像）
    /// 及共享解码器一致；旧实现的小端与上行 <c>BuildMailSend</c> 是同一处字节序错误（P0-2）。
    /// </summary>
    public static byte[]? WrapForExDataServer(ReadOnlySpan<byte> inner)
    {
        if (inner.Length < 4)
        {
            return null;
        }

        if (inner[0] == 0xC1)
        {
            var outer = new byte[inner.Length + 1];
            outer[0] = 0xC1;
            outer[1] = (byte)(inner.Length + 1);
            outer[2] = ExChannelCode;
            outer[3] = inner[2];
            inner[3..].CopyTo(outer.AsSpan(4));
            return outer;
        }

        if (inner[0] == 0xC2)
        {
            var outer = new byte[inner.Length + 1];
            outer[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(1, 2), (ushort)(inner.Length + 1));
            outer[3] = ExChannelCode;
            outer[4] = inner[3];
            inner[4..].CopyTo(outer.AsSpan(5));
            return outer;
        }

        return null;
    }

    // ────────────────────────────────────────────────────────────────
    // 邮件回程契约（sub_14020D460）：2026-10-24 已接线（GameServerHost.UpstreamReplies 处理扣费）。
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 邮件结果回帧：<c>C1 08 41 ⟨result⟩ ⟨guid:u32 LE⟩</c>（8B）。
    /// <para>一手依据 <c>sub_14020D460</c>：<c>LOWORD=2241(0x08C1)</c> · <c>BYTE2=65(0x41)</c> ·
    /// <c>BYTE3=a2[16]</c>(result) · <c>HIDWORD=a2[20]</c>(guid)。原版在 <c>result==1</c> 时再扣 1000。</para>
    /// <para>⚠ EXDS 侧的输入帧契约：<c>[4..5]</c> 会话槽 · <c>[6..12]</c> = <c>"webzen"</c>（7B 魔数，
    /// 命中 ⇒ 只记日志不回转）· <c>[16]</c> result · <c>[20]</c> guid。</para>
    /// </summary>
    public static byte[] BuildMailResult(byte result, uint guid)
    {
        var frame = new byte[8];
        frame[0] = 0xC1;
        frame[1] = 8;
        frame[2] = 0x41;
        frame[3] = result;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), guid);
        return frame;
    }

    // ────────────────────────────────────────────────────────────────
    // 辅助
    // ────────────────────────────────────────────────────────────────

    /// <summary>角色名 → 固定 10 字节（NUL 填充，超长截断）—— 原版 <c>obj+142</c> 是 <c>char[10]</c>。</summary>
    public static void WriteName(Span<byte> destination, string name)
    {
        destination.Clear();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        int count = Math.Min(name.Length, destination.Length);
        for (int index = 0; index < count; index++)
        {
            char ch = name[index];
            destination[index] = ch <= 0xFF ? (byte)ch : (byte)'?';
        }
    }

    /// <summary>读客户端帧的 10B 名字（原版 <c>memcpy(…,10)</c> 语义：不足补 0）。</summary>
    public static byte[] ReadName(ReadOnlySpan<byte> frame, int offset)
    {
        var name = new byte[NameLength];
        if (offset < frame.Length)
        {
            int available = Math.Min(NameLength, frame.Length - offset);
            frame.Slice(offset, available).CopyTo(name);
        }

        return name;
    }

    /// <summary>
    /// 读 10B 名字槽为字符串（NUL 截断，Latin1）—— <see cref="ReadName"/> 的字符串形态，
    /// 供「按名查会话」（建房/邀请链解析对端 IP）使用。
    /// </summary>
    public static string ReadNameString(ReadOnlySpan<byte> frame, int offset)
    {
        ReadOnlySpan<byte> name = ReadName(frame, offset);
        int end = name.IndexOf((byte)0);
        if (end < 0)
        {
            end = name.Length;
        }

        if (end == 0)
        {
            return string.Empty;
        }

        var chars = new char[end];
        for (int index = 0; index < end; index++)
        {
            chars[index] = (char)name[index];
        }

        return new string(chars);
    }

    /// <summary>
    /// 0x66/0x74 尾槽的准入闸门（EX-04 风险 5）：一个**在线**端点的 IP 必须能解析出 IPv4 ——
    /// 解析不出就发不出 <c>C1 23 50</c> 准入授权，玩家会被 ChatServer「连上即断」踢掉，且全程不报错；
    /// 因此这种情况必须**拒绝并显式报错**，绝不静默回落原生 26B/32B 形。
    /// <b>离线</b>端点（<paramref name="online"/>=false）允许 <paramref name="address"/> 为 null ——
    /// 槽写全 0（<see cref="WriteIpCell"/>），EXDS 跳过该腿的 0x50，这是 0x74 只有 32B 原生形的唯一合法场景。
    /// 返回拒绝理由；null = 放行。
    /// </summary>
    public static string? AdmissionIpRejectReason(bool online, IPAddress? address, string role)
    {
        if (address is not null)
        {
            return null;
        }

        return online
            ? $"{role} 在线但远端 IP 不可得（非 IPv4 / 套接字已关）⇒ 帧尾 IP 槽无值 ⇒ EXDS 发不出 0x50 准入授权，" +
              "玩家会被 ChatServer 静默踢下线"
            : null;
    }

    /// <summary>把玩家 IP 写入 16B 定长槽（NUL 填充；null 或非 IPv4 ⇒ 全 0 = 缺席，EXDS 侧跳过）。</summary>
    private static void WriteIpCell(Span<byte> cell, IPAddress? address)
    {
        cell.Clear();
        if (address is null)
        {
            return;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            WriteName(cell, address.ToString());
        }
    }

    private static void CopyAt(ReadOnlySpan<byte> source, int sourceOffset, byte[] destination, int destinationOffset, int count)
    {
        if (count <= 0 || sourceOffset >= source.Length)
        {
            return;
        }

        int available = Math.Min(count, source.Length - sourceOffset);
        available = Math.Min(available, destination.Length - destinationOffset);
        if (available > 0)
        {
            source.Slice(sourceOffset, available).CopyTo(destination.AsSpan(destinationOffset));
        }
    }
}

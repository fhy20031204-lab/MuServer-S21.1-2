using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// <b>GS ↔ JoinServer 链路协议族</b>（2026-10-25 JS 联动修复轮）—— 证据全部来自
/// <c>ida_pseudo/GameServer_pseudo</c> 的 GS→JS 发送原语 <c>sub_1404DF4C0(&amp;unk_1492C4770, …)</c>
/// 全量调用点反查，与原版 JS 回帧分派器 <c>sub_1403A22E0</c>（GS 侧接收方） /
/// <c>JoinServer_recovered.c</c> 的 dispatcher（JS 侧发送方）双向对拍。
///
/// <para><b>★ 本轮钉死的原版 GS 发送清单（unk_1492C4770 的全部 15 个引用函数）</b>：</para>
/// <code>
/// C1 3A 00 (58B)  服注册     sub_14035E370 / sub_14035F820（连接建立时）        —— 已实装（GameProtocol.BuildRegistration）
/// C1 0A 20 (10B)  人数上报   sub_14035F820:442（脏检查：值变才发，percent=100*cur/max）
/// C1 78 01 (120B) 登录       sub_14041D6A0（客户端登录）                          —— 已实装（JoinAuthProtocol）
/// C1 38 02 (56B)  下线       sub_1403A37E0（独立发送器）· sub_1404A8540:242（对象拆除）· sub_1403A25B0:181/204（登录回应答两支）
/// C1 12 40 (18B)  账号连接   sub_1404355D0（RestoreOfflineConnectAllRecv 离线批量恢复；★ 2026-11-06
///                            D-42 收尾后本仓不再构造/发送 —— 旧「进世界补发」扩展时序已撤除）
/// C1 0E 30 (14B)  账号查询   sub_1403A25B0:154（重复登录 result=3 且 attempts≥2 的另一支）
/// C1 40 03 (64B)  换服       sub_1403A3870 —— ★ 2026-10-25 换服轮已接（GG-04 落地；触发点 = 地图换服/GM 命令）
/// C1 30 04 (48B)  重连       sub_14041CC00（内码 0xB1 CGMapServerMoveAuthRecv 的发送尾段）—— ★ 同轮已接
/// C1 12 10 (18B)  CHANGE     sub_1403A2B10:100 —— ★ 同轮已接（0x03 成功但目标服不在本服表时的兜底支）
/// C1 20 05 (32B)  等级查询   sub_1403A3970（GG-09，无消费 ⇒ 不接）
/// </code>
/// <para>★ <b>没有 0x50 发送者</b>（全库 0x5DC1 / 93B 发送零命中）⇒ 原 S21 GS 不上传服务数据，
/// JS 侧 0x50 handler 是给异构客户端留的 —— GG-07 按此仲裁。</para>
///
/// <para><b>★ 原版 GS 接收分派器 <c>sub_1403A22E0</c>（按帧 [2] 分 case）</b>：
/// 1=登录应答 · 2=下线应答（校验后关会话）· 3/4/5=换服/重连/等级应答 · 48(0x30)=强踢
/// （<c>sub_1403A35D0</c>）· 64(0x40)=人数广播（FreeChannelSwitch 门 + 300 槽服表）·
/// 65(0x41)=槽位下线（清表）· 66(0x42)=账号通知（关会话）· 80(0x50)=服务数据回放（IP+74B 入 map）。
/// <b>没有 case 0x00</b> ⇒ 原版 GS 忽略注册 ACK —— GG-08 按「忽略 + 日志」对齐。</para>
/// </summary>
internal static class JoinServerLinkProtocol
{
    // ---- GS → JS 请求帧 ----

    public const int DisconnectRequestLength = 56;  // C1 38 02
    public const int UserCountUpdateLength = 10;    // C1 0A 20
    public const int AccountQueryLength = 14;       // C1 0E 30
    public const int MoveRequestLength = 64;        // C1 40 03
    public const int ReconnectRequestLength = 48;   // C1 30 04
    public const int ChangeNoticeLength = 18;       // C1 12 10

    // ★ 2026-11-06：`BuildAccountConnected`（C1 12 40，18B）已随进世界 0x40 扩展时序撤除删除。
    //   原生唯一发送点 sub_1404355D0（离线角色批量恢复）本仓无对应功能；会话身份记录由
    //   JS 侧登录腿（D-42）自建，GS 不再有任何 0x40 发送点。保留本注释防止误读「缺 builder」。

    /// <summary>
    /// <c>C1 38 02</c>（56B）—— 下线请求（原 <c>sub_1403A37E0</c>；拆除路径 <c>sub_1404A8540</c> 同形）。
    /// 布局：[4..5]=会话索引 · [6..16]=账号 11B · [0x18..0x1F]=身份 qword（原取对象 +8 =
    /// <b>AccountIndex</b>，2026-10-25 换服轮起由会话身份栏供值，未采纳时 0）·
    /// [0x20..0x2F]=16B 状态块（原取会话 +0x38 blob ⇒ 本仓无对应字段，补 0，登记）·
    /// [0x30]=flag（原 = <c>dword_1444D42A8==1</c> 即 MD5 模式 ⇒ 本仓 0）。
    /// JS 侧回 <c>C1 28 02</c>（40B）应答。
    /// </summary>
    public static byte[] BuildDisconnectRequest(ushort sessionIndex, string account, ulong accountIndex = 0)
    {
        var frame = new byte[DisconnectRequestLength];
        frame[0] = 0xC1;
        frame[1] = (byte)DisconnectRequestLength;
        frame[2] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionIndex);
        WriteFixedString(frame.AsSpan(6, 11), account);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(0x18, 8), accountIndex);
        // [0x20..0x2F] state block：原取会话 +0x38，本仓无对应字段 ⇒ 补 0（登记见类注）
        frame[0x30] = 0;
        return frame;
    }

    /// <summary>
    /// <c>C1 40 03</c>（64B）—— 换服请求（原 <c>sub_1403A3870</c>，源服侧；触发点 =
    /// 地图换服路径 / 0xAF 混沌之城进入，见 <see cref="TradePartyProtocol.CgChaosCastleEnter"/>）。
    /// 栈序逐字节：<c>[4..5]</c> 会话索引 · <c>[6..16]</c> 账号（会话+0x83）· <c>[24..31]</c> 身份
    /// （会话 obj+8 = <b>AccountIndex</b>）· <c>[32..42]</c> 角色名 11B（会话+0x8E）·
    /// <c>[44..45]</c> 源服码（<c>DAT_1444d4260</c> = 本服 ServerCode）· <c>[46..47]</c> 目标服码 ·
    /// <c>[48..49]</c> map · <c>[50]/[51]</c> map 尾 · <c>[52]/[53]</c> 限流开关/档位（JS Q8 门）·
    /// <c>[54..56]</c> move 尾 ×3；<c>[3]/[17..23]/[43]/[57..63]</c> 原生无写者 ⇒ 0。
    /// JS 回 72B <c>C1 48 03</c>（<see cref="TryParseMoveReply"/>）。
    /// </summary>
    public static byte[] BuildMoveRequest(
        ushort sessionIndex,
        string account,
        ulong accountIndex,
        string characterName,
        ushort serverCode,
        ushort targetServerCode,
        ushort map,
        byte mapTail6 = 0,
        byte mapTail7 = 0,
        byte rateLimitEnabled = 0,
        byte rateLimitTier = 0,
        byte moveTail36 = 0,
        byte moveTail37 = 0,
        byte moveTail38 = 0)
    {
        var frame = new byte[MoveRequestLength];
        frame[0] = 0xC1;
        frame[1] = (byte)MoveRequestLength;
        frame[2] = 0x03;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionIndex);
        WriteFixedString(frame.AsSpan(6, 11), account);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(24, 8), accountIndex);
        WriteFixedString(frame.AsSpan(32, 11), characterName);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(44, 2), serverCode);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(46, 2), targetServerCode);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(48, 2), map);
        frame[50] = mapTail6;
        frame[51] = mapTail7;
        frame[52] = rateLimitEnabled;
        frame[53] = rateLimitTier;
        frame[54] = moveTail36;
        frame[55] = moveTail37;
        frame[56] = moveTail38;
        return frame;
    }

    /// <summary>
    /// <c>C1 30 04</c>（48B）—— 换服接管重连请求（原 <c>sub_14041CC00</c> = 内码 <c>0xB1/sub 01</c>
    /// <c>CGMapServerMoveAuthRecv</c>，目标服侧）。票据比对通过后发送：
    /// <c>[4..5]</c> 会话索引 · <c>[6..16]</c> 账号<b>明文</b> 11B（客户端帧 <c>[4..0xE]</c> XOR FC/CF/AB
    /// 解码后回填 —— 原生逐字节即此序，JS 侧按 +6 找记录）·
    /// <c>[0x11..0x1B]</c> 账号回显 11B（客户端帧 <c>[0x10..0x1A]</c> <b>原样</b>字节，不解码）·
    /// <c>[0x1C..0x1D]</c> 本服服码（<c>DAT_1444d4260</c>）· <c>[0x20..0x2F]</c> 16B 状态 stamp
    /// （客户端帧 <c>[0x1C..0x2B]</c> 原样 —— 即源服 0x03 应答的 tick block，JS 侧一次性票据）。
    /// <c>[3]/[0x1E..0x1F]</c> 原生无写者 ⇒ 0。JS 回 88B <c>C1 58 04</c>（<see cref="TryParseReconnectReply"/>）。
    /// </summary>
    public static byte[] BuildReconnectRequest(
        ushort sessionIndex,
        string account,
        ReadOnlySpan<byte> accountEcho,
        ReadOnlySpan<byte> stateStamp,
        ushort serverCode)
    {
        var frame = new byte[ReconnectRequestLength];
        frame[0] = 0xC1;
        frame[1] = (byte)ReconnectRequestLength;
        frame[2] = 0x04;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionIndex);
        WriteFixedString(frame.AsSpan(6, 11), account);
        accountEcho[..Math.Min(accountEcho.Length, 11)].CopyTo(frame.AsSpan(0x11, 11));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(0x1C, 2), serverCode);
        stateStamp[..Math.Min(stateStamp.Length, 16)].CopyTo(frame.AsSpan(0x20, 16));
        return frame;
    }

    /// <summary>
    /// <c>C1 12 10</c>（18B）—— AllowConnection CHANGE（原 <c>sub_1403A2B10:100</c>：
    /// 0x03 应答成功但<b>本服服务器表查不到目标服</b>的兜底支）。<c>[4..5]</c> 会话索引 ·
    /// <c>[6..16]</c> 账号。JS 侧 head 0x10 按记录 <c>+0xC0/+0xC2</c> 处理后静默（无回帧）。
    /// </summary>
    public static byte[] BuildChangeNotice(ushort sessionIndex, string account)
    {
        var frame = new byte[ChangeNoticeLength];
        frame[0] = 0xC1;
        frame[1] = (byte)ChangeNoticeLength;
        frame[2] = 0x10;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), sessionIndex);
        WriteFixedString(frame.AsSpan(6, 11), account);
        return frame;
    }

    /// <summary>
    /// <c>C1 0A 20</c>（10B）—— 人数上报（原 <c>sub_14035F820:442</c>，<b>脏检查后</b>发送：
    /// Cur/Max/percent/flag 任一变化才发；percent = 100*Cur/Max；
    /// flag = <c>dword_1444D4264 &gt; 0</c>（来源未取证 ⇒ 恒 0，登记））。
    /// </summary>
    public static byte[] BuildUserCountUpdate(ushort current, ushort maximum, byte percent, byte flag = 0)
    {
        var frame = new byte[UserCountUpdateLength];
        frame[0] = 0xC1;
        frame[1] = (byte)UserCountUpdateLength;
        frame[2] = 0x20;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), current);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), maximum);
        frame[8] = percent;
        frame[9] = flag;
        return frame;
    }

    /// <summary>
    /// <c>C1 0E 30</c>（14B）—— 账号查询（原 <c>sub_1403A25B0:154</c>，重复登录另一支：
    /// result=3 ∧ attempts≥2 ∧ 门 56 通过）。布局：[3..13]=账号 11B（JS case 0x30 读 <c>param_3+3</c>）。
    /// JS 命中后向属主服推 <c>C1 28 42</c>。
    /// </summary>
    public static byte[] BuildAccountQuery(string account)
    {
        var frame = new byte[AccountQueryLength];
        frame[0] = 0xC1;
        frame[1] = (byte)AccountQueryLength;
        frame[2] = 0x30;
        WriteFixedString(frame.AsSpan(3, 11), account);
        return frame;
    }

    // ---- JS → GS 帧解析（对照 sub_1403A22E0 的各 case）----

    public readonly record struct DisconnectAck(ushort SessionIndex, string Account, ulong Identity, byte Result);

    /// <summary><c>C1 28 02</c>（40B）下线应答：[4..5] 索引 · [6..16] 账号 · [24..31] 身份回显 · [32] 结果。
    /// 原 case 2 校验「索引有效 ∧ 对象活 ∧ 账号相等 ∧ 身份 = -2 或 = 会话身份」后关会话（<c>sub_1403F3830(…, 0)</c>）。</summary>
    public static bool TryParseDisconnectAck(ReadOnlySpan<byte> frame, out DisconnectAck ack)
    {
        ack = default;
        if (frame.Length != 40 || frame[0] != 0xC1 || frame[1] != 0x28 || frame[2] != 0x02)
        {
            return false;
        }

        ack = new DisconnectAck(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            ReadFixedString(frame.Slice(6, 11)),
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(24, 8)),
            frame[32]);
        return true;
    }

    public readonly record struct ForceLogout(ushort SessionIndex, string Account, ulong Identity);

    /// <summary><c>C1 20 30</c>（32B）强踢：[4..5]=记录 UserIndex · [6..16]=账号 · [24..31]=身份块。
    /// 原 case 48 → <c>sub_1403A35D0</c>：校验通过走正式踢；任一校验失败也会在尾部按索引 CloseClient —— 两条路都关。</summary>
    public static bool TryParseForceLogout(ReadOnlySpan<byte> frame, out ForceLogout kick)
    {
        kick = default;
        if (frame.Length != 32 || frame[0] != 0xC1 || frame[1] != 0x20 || frame[2] != 0x30)
        {
            return false;
        }

        kick = new ForceLogout(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            ReadFixedString(frame.Slice(6, 11)),
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(24, 8)));
        return true;
    }

    public readonly record struct AccountNotification(ushort SessionIndex, string Account);

    /// <summary><c>C1 28 42</c>（40B）账号通知：[4..5]=UserIndex · [6..16]=账号 · [32]=0。
    /// 原 case 66 → <c>sub_1403F3830(…, 2)</c> 关会话（与强踢同走 CharacterGameCloseSet）。</summary>
    public static bool TryParseAccountNotification(ReadOnlySpan<byte> frame, out AccountNotification notice)
    {
        notice = default;
        if (frame.Length != 40 || frame[0] != 0xC1 || frame[1] != 0x28 || frame[2] != 0x42)
        {
            return false;
        }

        notice = new AccountNotification(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            ReadFixedString(frame.Slice(6, 11)));
        return true;
    }

    public readonly record struct ServerCount(ushort ServerCode, ushort Current, ushort Maximum, byte Percent, byte Flag);

    /// <summary><c>C1 0C 40</c>（12B）人数广播：[4..5]=服码 · [6..7]=Cur · [8..9]=Max · [10]=percent · [11]=flag。
    /// 原 case 64 由 FreeChannelSwitch 特性门（<c>byte_148AF6AD0</c>）把守，写入 300 槽服表；
    /// 本仓收下入表并日志，FreeChannelSwitch 消费面未建模（登记）。</summary>
    public static bool TryParseServerCount(ReadOnlySpan<byte> frame, out ServerCount count)
    {
        count = default;
        if (frame.Length != 12 || frame[0] != 0xC1 || frame[1] != 0x0C || frame[2] != 0x40)
        {
            return false;
        }

        count = new ServerCount(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(6, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(8, 2)),
            frame[10],
            frame[11]);
        return true;
    }

    /// <summary><c>C1 06 41</c>（6B）槽位下线：[4..5]=服码。原 case 65 清服表槽位。</summary>
    public static bool TryParseServerOffline(ReadOnlySpan<byte> frame, out ushort serverCode)
    {
        serverCode = 0;
        if (frame.Length != 6 || frame[0] != 0xC1 || frame[1] != 0x06 || frame[2] != 0x41)
        {
            return false;
        }

        serverCode = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2));
        return true;
    }

    public readonly record struct MoveReply(
        ushort SessionIndex,
        string Account,
        ulong Identity,
        byte Status,
        ushort TargetServerCode,
        byte[] TickBlock,
        uint RetryAfterSeconds);

    /// <summary>
    /// <c>C1 48 03</c>（72B）换服应答（原 case 3 → <c>sub_1403A2B10</c>，源服侧消费）：
    /// <c>[4..5]</c> 索引 · <c>[6..16]</c> 账号 · <c>[24..31]</c> 身份回显（= 请求 <c>[24..31]</c>）·
    /// <c>[32..42]</c> 状态块 11B（原生读后未用于分派，本仓不入返回值）· <c>[43]</c> 状态
    /// （1=成功 / 0=失败 / 55=限流）· <c>[44..51]</c> 请求 +44 qword 回显 —— 其高半
    /// <c>[46..47]</c> 即<b>目标服码</b> · <c>[52..67]</c> 16B tick block（成功支的一次性票据，
    /// 须原样进 0x04 的 <c>+0x20..0x2F</c>，再由源服整段转告客户端）· <c>[68..71]</c> 剩余秒（55 支）。
    /// </summary>
    public static bool TryParseMoveReply(ReadOnlySpan<byte> frame, out MoveReply reply)
    {
        reply = default;
        if (frame.Length != 72 || frame[0] != 0xC1 || frame[1] != 0x48 || frame[2] != 0x03)
        {
            return false;
        }

        reply = new MoveReply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            ReadFixedString(frame.Slice(6, 11)),
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(24, 8)),
            frame[43],
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(46, 2)),
            frame.Slice(52, 16).ToArray(),
            BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(68, 4)));
        return true;
    }

    public readonly record struct ReconnectReply(
        ushort SessionIndex,
        string Account,
        string AccountEcho,
        ulong Identity,
        byte Result,
        byte BlocCode,
        ushort LastServerCode,
        ushort Map,
        ushort AccountLevel,
        ulong AccountIndex)
    {
        public byte MapX { get; init; }
        public byte MapY { get; init; }

        // record struct 的 init 属性不经过主构造器，编译器无法证明非空 ⇒ CS8618。
        // 公开仓 CI（SDK 8.0.428）起该诊断由警告升级为错误（仓库开 TreatWarningsAsErrors），
        // 故显式初始化为 string.Empty。成功路径上两字段恒由 TryParseReconnectReply
        // 的对象初始化器赋值，行为不变。
        public string ExpireDate { get; init; } = string.Empty;
        public string CharacterName { get; init; } = string.Empty;
    }

    /// <summary>
    /// <c>C1 58 04</c>（88B）重连应答（原 case 4 → <c>sub_1403A2F40</c>，目标服侧消费）：
    /// <c>[4..5]</c> 索引 · <c>[6..16]</c> 账号 · <c>[17..27]</c> 账号回显 · <c>[24..31]</c> 身份回显 ·
    /// <c>[42]</c> 结果（1=成功 / 2=无记录 / 4=stamp 不符）· <c>[43]</c> bloc_code（非 0 ⇒ 封号支关会话）·
    /// <c>[44..45]</c> lastServerCode · <c>[46..47]</c> map · <c>[54..55]</c> AccountLevel
    /// （原版容量门 <c>DAT_1444d4264 &lt;= level</c>）· <c>[56..75]</c> 有效期 20B（原生只存不判）·
    /// <c>[80..87]</c> <b>AccountIndex</b>（记录 +0x40；JS-1 修复后才真正写入 —— 目标服
    /// 必须把它采纳为会话身份，供后续 0x02/0x03/0x05 的 +24 与强踢/清扫推送对拍）。
    /// </summary>
    public static bool TryParseReconnectReply(ReadOnlySpan<byte> frame, out ReconnectReply reply)
    {
        reply = default;
        if (frame.Length != 88 || frame[0] != 0xC1 || frame[1] != 0x58 || frame[2] != 0x04)
        {
            return false;
        }

        reply = new ReconnectReply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            ReadFixedString(frame.Slice(6, 11)),
            ReadFixedString(frame.Slice(17, 11)),
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(24, 8)),
            frame[42],
            frame[43],
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(44, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(46, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(54, 2)),
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(80, 8)))
        {
            MapX = frame[48], MapY = frame[49], CharacterName = ReadFixedString(frame.Slice(32, 11)),
            ExpireDate = ReadFixedString(frame.Slice(56, 20))
        };
        return true;
    }

    public readonly record struct MapMoveAuthRequest(
        string Account,
        byte[] AccountEcho,
        byte[] StateStamp,
        byte[] Ticket,
        uint ClientTick);

    /// <summary>
    /// 客户端换服接管鉴权帧 —— <b>内码域</b> <c>C1 45 B1 01</c>（69B；wire <c>0x96</c> 经
    /// <c>sub_1401A4420</c> 归一化到内码 <c>0xB1</c>）。原 <c>sub_14041CC00</c> 逐字节：
    /// <c>[4..0xE]</c> 账号 11B（XOR FC/CF/AB 从字段起点循环解码）· <c>[0x10..0x1A]</c> 账号回显
    /// 11B（<b>原样</b>，不解码 —— 原生整段拷进 0x04 的 <c>+0x11</c>）·
    /// <c>[0x1C..0x2B]</c> 16B 状态 stamp（原样拷进 0x04 的 <c>+0x20</c>）·
    /// <c>[0x2C..0x2F]</c> 客户端 tick u32（原生记会话 +0x60，本仓仅日志）·
    /// <c>[0x30..0x44]</c> 21B 票据（与全局 <c>DAT_1444D428C..0x1444D42A1</c> 四段比对，
    /// 跳过置 0 的 <c>+0x4291</c> —— 详见 <see cref="GameServerConfig.JoinMoveAuthTicket"/>）。
    /// </summary>
    public static bool TryParseMapMoveAuth(ReadOnlySpan<byte> frame, out MapMoveAuthRequest request)
    {
        request = default;
        if (frame.Length < 69 || frame[0] != 0xC1 || frame[2] != 0xB1 || frame[3] != 0x01)
        {
            return false;
        }

        Span<byte> account = stackalloc byte[11];
        for (int i = 0; i < 11; i++)
        {
            byte key = (byte)(i % 3) switch { 0 => 0xFC, 1 => 0xCF, _ => 0xAB };
            account[i] = (byte)(frame[4 + i] ^ key);
        }

        request = new MapMoveAuthRequest(
            ReadFixedString(account),
            frame.Slice(0x10, 11).ToArray(),
            frame.Slice(0x1C, 16).ToArray(),
            frame.Slice(0x30, 21).ToArray(),
            BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(0x2C, 4)));
        return true;
    }

    /// <summary>换服指路帧长度（<c>C3 28 90 01 …</c>，40B）—— 见 <see cref="BuildMoveRedirect"/>。</summary>
    public const int MoveRedirectLength = 40;

    /// <summary>
    /// <c>C3 28 90 01 …</c>（40B，内码 <c>0x90</c>/子码 <c>0x01</c>；wire 域为 <c>0xE5</c>）——
    /// 源服把 0x03 应答的结果转告客户端的唯一出口（原 <c>sub_1403A2B10</c> 成功支，栈序逐字节）：
    /// <c>[4..19]</c> 目标服 IP（16B 点分串，NUL 结尾）· <c>[20..21]</c> 目标服端口 u16 ·
    /// <c>[22..23]</c> 目标服码 u16 · <c>[24..39]</c> 16B tick block（客户端将原样放进
    /// 0xB1 帧的 <c>[0x1C..0x2B]</c>）。<b>失败支复用同帧、载荷全零</b>（原生 memset 后发送，
    /// 没有独立的失败码 —— 客户端按全零 IP 判失败）。IP/端口来源：原生查 <c>::n26000</c>
    /// 服务器链表（填充者未取证 ⇒ 本仓按配置 <c>MoveTargetServers</c> 供值，EVIDENCE GAP）。
    /// </summary>
    public static byte[] BuildMoveRedirect(string? ipAddress, ushort port, ushort serverCode, ReadOnlySpan<byte> tickBlock)
    {
        var frame = new byte[MoveRedirectLength];
        frame[0] = 0xC3;
        frame[1] = (byte)MoveRedirectLength;
        frame[2] = 0x90;
        frame[3] = 0x01;
        if (!string.IsNullOrEmpty(ipAddress))
        {
            byte[] ip = Encoding.ASCII.GetBytes(ipAddress);
            ip.AsSpan(0, Math.Min(ip.Length, 15)).CopyTo(frame.AsSpan(4));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(20, 2), port);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(22, 2), serverCode);
        tickBlock[..Math.Min(tickBlock.Length, 16)].CopyTo(frame.AsSpan(24, 16));
        return frame;
    }

    /// <summary>
    /// 换服限流回帧 <c>C1 08 55 95 55 &lt;本服服码 u16&gt; 00</c>（8B，原 <c>sub_1403A2B10</c> 的
    /// status 55 支：栈序 <c>C1 08 55 95</c> · <c>[4]=55</c> · <c>[5..6]=n0x12B</c>（本服服码）·
    /// <c>[7]</c> 栈残留 ⇒ 0；剩余秒只进原生日志/effect，不进帧）。内码 <c>0x55</c>（wire <c>0x71</c>）。
    /// </summary>
    public static byte[] BuildMoveRateLimitedReply(ushort serverCode)
    {
        var frame = new byte[8];
        frame[0] = 0xC1;
        frame[1] = 0x08;
        frame[2] = 0x55;
        frame[3] = 0x95;
        frame[4] = 55;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5, 2), serverCode);
        return frame;
    }

    /// <summary>
    /// 换服族通用结果帧 <c>C1 05 90 00 &lt;code&gt;</c>（5B，内码 <c>0x90</c>）。code 语义
    /// （原 <c>sub_14041CC00</c>/<c>sub_1403A2F40</c>）：1=接管成功 · 6=票据不符 · 5=bloc≠0 ·
    /// 9=AccountLevel 低于容量门 · 2/4=JS 结果直传 · 8=尝试次数超限（&gt;2）。
    /// case 3 的失败支用 <see cref="BuildMoveRedirect(null, 0, 0, default)"/>（全零指路帧），
    /// 不用本帧。
    /// </summary>
    public static byte[] BuildMoveResultReply(byte code)
    {
        return [0xC1, 0x05, 0x90, 0x00, code];
    }

    public readonly record struct ServerInfoReplay(string IpAddress, byte[] InfoBlob);

    /// <summary>
    /// <c>C1 5D 50</c>（93B）服务数据回放：[3..0x13)=16B 点分 IP 字符串 · [0x13..0x5D)=74B 服务区。
    /// 原 case 80 → <c>sub_1402BA100</c> 按 IP 置验证旗，供fnCondition连接计数门消费；本仓同样接线。
    /// 74B首个NUL尾串由原生存作诊断文字，其余字段保留不透明缓存。
    /// </summary>
    public static bool TryParseServerInfoReplay(ReadOnlySpan<byte> frame, out ServerInfoReplay replay)
    {
        replay = default;
        if (frame.Length != 0x5D || frame[0] != 0xC1 || frame[1] != 0x5D || frame[2] != 0x50)
        {
            return false;
        }

        replay = new ServerInfoReplay(
            ReadFixedString(frame.Slice(3, 0x10)),
            frame.Slice(0x13, 0x5D - 0x13).ToArray());
        return true;
    }

    internal static string ReadFixedString(ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length < 0)
        {
            length = source.Length;
        }

        return Encoding.ASCII.GetString(source[..length]).Trim();
    }

    private static void WriteFixedString(Span<byte> destination, string value)
    {
        destination.Clear();
        byte[] bytes = Encoding.ASCII.GetBytes(value.Length > destination.Length ? value[..destination.Length] : value);
        bytes.CopyTo(destination);
    }
}

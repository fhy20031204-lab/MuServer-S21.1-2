using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// 交易 / 组队码族（<b>地址簇</b> <c>0x1404E44F0..0x1404E9B10</c>，2026-09-28 第一百三十三轮）——
/// **9 个 CG 一级码的帧层**。
///
/// <para><b>为什么这 9 个码是一个批次</b>：它们由 <see cref="tools.gs_family_cluster"/> 的地址邻接聚类选出，
/// 且 8/8 共享同一守卫 <c>sub_1404A8D10</c>（= <see cref="ClientSession.CanActInGame"/>，
/// 经新通道 <c>ida_xrefs_to</c> 实查 17 个调用点复核，见 <c>文档/推进方式评估_2026-09-28.md</c> §三 3.3）。</para>
///
/// <para><b>权威表</b>（一手伪码 + 调用图双源）：</para>
/// <code>
/// 码   名字                     handler         簇内位置
/// 0x36 CGTradeRequestRecv       sub_1404E8D00   0x1404E72C0..0x1404E9B10（交易 5 码连续）
/// 0x37 CGTradeResponseRecv      sub_1404E9B10
/// 0x3A CGTradeMoneyRecv         sub_1404E77A0
/// 0x3C CGTradeOkButtonRecv      sub_1404E7C40
/// 0x3D CGTradeCancelButtonRecv  sub_1404E72C0
/// 0x40 CGPartyRequestRecv       sub_1404E4860   0x1404E44F0..0x1404E51F0（组队 3 码连续）
/// 0x41 CGPartyRequestResultRecv sub_1404E51F0
/// 0x42 CGPartyListRecv          sub_1404E44F0（dead internal case：无客户端 wire 源）
/// 0x43 CGPartyDelMemberRecv     sub_1404E3420（wire 0xC3 可达）
/// 0xAF CGChaosCastleEnterRecv   sub_1404D6B30   ★ 2026-10-25 订正：旧记「CGMapServerMoveAuthRecv 换服鉴权」是误标（内码命名表 shard_012 L690 定名混沌之城进入；0xAF/1 成功支调 sub_1403A3870 发 0x03 属活动服换服）
/// 0xB1 CGMapServerMoveAuthRecv  sub_14041CC00   ★ 换服接管鉴权真身（wire 0x96，仅子码 1，最小帧 69B）—— 2026-10-25 换服轮已接线（GG-04），见 JoinServerLinkProtocol
/// </code>
///
/// <para><b>回帧常量 —— 一手证据，且帧长字节经反汇编复核</b>：</para>
/// <code>
/// sub_1404E68E0(idx, code)  → C1 04 3C ⟨code⟩                       组队结果
/// sub_1404EB110(idx, code)  → C1 04 3E ⟨code⟩                       交易结果
/// sub_1404EB260(idx, code)  → C1 04 BD ⟨code⟩                       交易取消/关闭
/// sub_1404EB0C0(idx, u32)   → C1 08 3B ⟨u32 LE⟩                     交易金额
/// sub_1404EB160(idx, 10B)   → C3 0D 91 ⟨10B⟩                        交易物品通知
/// sub_1404EB1D0(idx, f, 10B, u16, u32) → C1 14 54 ⟨f⟩⟨10B⟩⟨u16 LE⟩⟨u32 LE⟩  交易物品加入
/// sub_1404E44F0(idx) 自身    → C1 ⟨len⟩ 42 ⟨ok⟩⟨count⟩ [44B 记录 × N]  组队列表
/// </code>
/// <para>★ <c>sub_1404EB160</c> 与 <c>sub_1404EB1D0</c> 的**帧长字节 <c>[1]</c> 在伪码里未显式出现**
/// （反编译器把结构体初始化折叠掉了）—— 已用新通道 <c>ida_python</c> 反汇编复核：
/// 前者 <c>mov [rsp+var_27], 0Dh</c>、后者 <c>mov [rsp+var_27], 14h</c>，与实发长度 13 / 20 自洽。
/// **本条是「伪码看不出、反汇编看得出」的一例，故记下取证路径**。</para>
///
/// <para><b>守卫分层</b>：全部 9 码第一句都是 <c>sub_1404A8D10(n0x658F)</c>（五重门），
/// 失败 ⇒ <b>裸 <c>return</c>，不发任何帧</b>。对应 <see cref="ClientSession.CanActInGame"/>。</para>
///
/// <para>本类提供帧层；生产成功路径已在GameServerHost.Trade/Party接线，不能继续引用旧“八码静默”结论。
/// 已建模队伍号、交易伙伴/金额/确认、界面字及公会投影；0x42无客户端wire源，但状态变化推送roster。
/// 仍未完成的事务/刷新/活动与Bot分支见GS主账G-55及G-22/27/38。</para>
/// <para>保留旧取证锚供逐支对照（不据此判未实现）：sub_1404E2E60、sub_140267E00、sub_140267AD0、
/// sub_1404C0A80、sub_14039CB70、sub_1402DFA20、sub_14035C240。</para>
/// </summary>
internal static class TradePartyProtocol
{
    /// <summary>Static event-map bans shared by native 0x36/0x37. The caller
    /// separately checks MapManager.TradeEnable; current trade requires the same map.</summary>
    internal static bool IsTradeMapForbidden(int map)
        => map is 9 or 32 or 40 or 52 or 53 or 64 or 97
            or >= 11 and <= 23 or >= 45 and <= 50 or >= 65 and <= 68
            or >= 82 and <= 90 or >= 103 and <= 106 or >= 7000 and < 11000;

    // ================================================================
    //  CG 一级码（帧[2]）
    // ================================================================

    /// <summary><c>0x36</c> CGTradeRequestRecv —— 发起交易请求（<c>sub_1404E8D00</c>）。</summary>
    public const byte CgTradeRequest = 0x36;

    /// <summary><c>0x37</c> CGTradeResponseRecv —— 交易请求应答（<c>sub_1404E9B10</c>）。</summary>
    public const byte CgTradeResponse = 0x37;

    /// <summary><c>0x3A</c> CGTradeMoneyRecv —— 交易金额设定（<c>sub_1404E77A0</c>）。</summary>
    public const byte CgTradeMoney = 0x3A;

    /// <summary><c>0x3C</c> CGTradeOkButtonRecv —— 交易确认按钮（<c>sub_1404E7C40</c>）。★ 客户端实测可达。</summary>
    public const byte CgTradeOkButton = 0x3C;

    /// <summary><c>0x3D</c> CGTradeCancelButtonRecv —— 交易取消按钮（<c>sub_1404E72C0</c>）。</summary>
    public const byte CgTradeCancelButton = 0x3D;

    /// <summary><c>0x40</c> CGPartyRequestRecv —— 组队邀请（<c>sub_1404E4860</c>）。</summary>
    public const byte CgPartyRequest = 0x40;

    /// <summary><c>0x41</c> CGPartyRequestResultRecv —— 组队邀请应答（<c>sub_1404E51F0</c>）。</summary>
    public const byte CgPartyRequestResult = 0x41;

    /// <summary><c>0x42</c> 原版死码 CGPartyListRecv（<c>sub_1404E44F0</c>）；客户端无 wire 源，仅作服务端列表帧码。</summary>
    public const byte CgPartyList = 0x42;

    /// <summary><c>0x43</c> CGPartyDelMemberRecv —— 退队/删员（<c>sub_1404E3420</c>），wire <c>0xC3</c> 可达。</summary>
    public const byte CgPartyDeleteMember = 0x43;

    /// <summary>
    /// <c>0xAF</c> CGChaosCastleEnterRecv —— 进混沌之城（<c>sub_1404D6B30</c>，0xAF/子码 1）。
    /// ★ 2026-10-25 订正（JS 链路档 §三 GG-04 订正表）：旧名 <c>CgMapServerMoveAuth</c> 是误标 ——
    /// 内码命名表（<c>shard_012.json</c> key <c>0x140280270</c> L690）定名 <c>CGChaosCastleEnterRecv</c>；
    /// 换服鉴权真身在 <b>内码 <c>0xB1</c></b>（wire <c>0x96</c>，<c>sub_14041CC00</c>，
    /// 见 <see cref="JoinServerLinkProtocol.CgMapServerMoveAuth"/>）。0xAF/1 成功支会调
    /// <c>sub_1403A3870</c> 发 0x03（混沌之城是独立活动服，进入即换服），与 0xB1 不冲突。
    /// </summary>
    public const byte CgChaosCastleEnter = 0xAF;

    /// <summary>
    /// <c>0xB1</c> CGMapServerMoveAuthRecv —— 换服接管鉴权（<c>sub_14041CC00</c>，仅子码 1；
    /// wire <c>0x96</c> 经 <c>sub_1401A4420</c> 归一化到内码 <c>0xB1</c>，最小帧 69B）。
    /// ★ 2026-10-25 换服轮（GG-04）：它是 **GS 侧**（目标服）的客户端入口 —— 比对票据后向
    /// JoinServer 发 <c>C1 30 04</c>；不是 JoinServer head。handler 落点
    /// <c>GameServerHost.HandleMapServerMoveAuth</c>。
    /// </summary>
    public const byte CgMapServerMoveAuth = 0xB1;

    /// <summary>是否交易族 5 码（<c>0x36/0x37/0x3A/0x3C/0x3D</c>）。</summary>
    public static bool IsTradeCode(byte code) =>
        code is CgTradeRequest or CgTradeResponse or CgTradeMoney or CgTradeOkButton or CgTradeCancelButton;

    /// <summary>是否客户端可达的已接入组队码（<c>0x40/0x41/0x43</c>）；死码 0x42 不进入 host 路由。</summary>
    public static bool IsPartyCode(byte code) =>
        code is CgPartyRequest or CgPartyRequestResult or CgPartyDeleteMember;

    /// <summary>是否本族 9 码之一。</summary>
    public static bool IsFamilyCode(byte code) => IsTradeCode(code) || IsPartyCode(code) || code == CgMapServerMoveAuth;

    // ================================================================
    //  CG 帧解析偏移（一手伪码，逐码）
    // ================================================================

    /// <summary>一级码位置（帧[2]）—— 与 <see cref="ItemFamilyProtocol.CgOffsetCode"/> 同。</summary>
    public const int CgOffsetCode = 2;

    /// <summary><c>0x36</c> 目标会话索引：<c>帧[3..4]</c>，**大端**（原版 <c>_byteswap_ushort(*(WORD*)(p+3))</c>）。</summary>
    public const int TradeRequestTargetOffset = 3;

    /// <summary><c>0x37</c> 应答标志：<c>帧[3]</c>。</summary>
    public const int TradeResponseFlagOffset = 3;

    /// <summary><c>0x3A</c> 金额：<c>帧[4..7]</c>，u32 **小端**（原版 <c>*((_DWORD*)p + 1)</c>）。</summary>
    public const int TradeMoneyAmountOffset = 4;

    /// <summary><c>0x3A</c> 金额上限 —— 原版判据 <c>&lt; 0x3B9ACA00</c>（= 1,000,000,000）。</summary>
    public const uint TradeMoneyCap = 0x3B9ACA00;

    /// <summary><c>0x3C</c> 确认标志：<c>帧[3]</c>（<c>0</c>/<c>1</c>）。</summary>
    public const int TradeOkFlagOffset = 3;

    /// <summary><c>0x40</c> 目标会话索引：<c>帧[3..4]</c>，**大端**（同 0x36）。</summary>
    public const int PartyRequestTargetOffset = 3;

    /// <summary><c>0x41</c> 接受标志：<c>帧[3]</c>。</summary>
    public const int PartyResultAcceptOffset = 3;

    /// <summary><c>0x41</c> 目标会话索引：<c>帧[4..5]</c>，**大端**（原版 <c>*((_WORD*)p + 2)</c>，★ 与 0x40 不同偏移）。</summary>
    public const int PartyResultTargetOffset = 4;

    /// <summary>组队请求/应答的最小帧长（要读到 [4]/[5]）。</summary>
    public const int PartyTargetFrameMinimumLength = 6;

    /// <summary>0x43 固定目标名字 `[4..13]`（原版 sub_1404E3420 memcpy 10B）。</summary>
    public const int PartyDeleteNameOffset = 4;
    public const int PartyDeleteNameLength = 10;
    public const int PartyDeleteFrameMinimumLength = PartyDeleteNameOffset + PartyDeleteNameLength;

    /// <summary>
    /// 读 <c>帧[off..off+1]</c> 的**大端** u16（原版 <c>_byteswap_ushort</c>）。
    /// </summary>
    public static bool TryReadBigEndianUInt16(ReadOnlySpan<byte> frame, int offset, out ushort value)
    {
        if (offset < 0 || offset + 2 > frame.Length)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(offset, 2));
        return true;
    }

    // ================================================================
    //  回帧（服务端下行）—— 全部一手取证，帧长字节经反汇编复核
    // ================================================================

    /// <summary>回帧首字节（C1）。</summary>
    public const byte FrameHeadC1 = 0xC1;

    /// <summary>回帧首字节（C3）。</summary>
    public const byte FrameHeadC3 = 0xC3;

    /// <summary><b>组队结果</b>帧码 <c>0x3C</c>（<c>sub_1404E68E0</c>）—— <c>C1 04 3C ⟨code⟩</c>。</summary>
    public const byte ReplyPartyResult = 0x3C;

    /// <summary><b>交易结果</b>帧码 <c>0x3E</c>（<c>sub_1404EB110</c>）—— <c>C1 04 3E ⟨code⟩</c>。</summary>
    public const byte ReplyTradeResult = 0x3E;

    /// <summary><b>交易取消/关闭</b>帧码 <c>0xBD</c>（<c>sub_1404EB260</c>）—— <c>C1 04 BD ⟨code⟩</c>。</summary>
    public const byte ReplyTradeCancel = 0xBD;

    /// <summary><b>交易金额</b>帧码 <c>0x3B</c>（<c>sub_1404EB0C0</c>）—— <c>C1 08 3B ⟨u32 LE⟩</c>。</summary>
    public const byte ReplyTradeMoney = 0x3B;

    /// <summary><b>交易物品通知</b>帧码 <c>0x91</c>（<c>sub_1404EB160</c>，C3 头）—— <c>C3 0D 91 ⟨10B⟩</c>。</summary>
    public const byte ReplyTradeItemNotify = 0x91;

    /// <summary><b>交易物品加入</b>帧码 <c>0x54</c>（<c>sub_1404EB1D0</c>）—— <c>C1 14 54 …</c>。</summary>
    public const byte ReplyTradeItemAdd = 0x54;

    /// <summary><b>交易窗槽位加入</b>帧码 <c>0x39</c>（<c>sub_1404EAFF0</c>，C3 头）—— <c>C3 13 39 ⟨slot⟩⟨15B⟩</c>。</summary>
    public const byte ReplyTradeSlotAdd = 0x39;

    /// <summary><b>交易窗槽位清空</b>帧码 <c>0x38</c>（<c>sub_1404EB070</c>）—— <c>C1 04 38 ⟨slot⟩</c>。</summary>
    public const byte ReplyTradeSlotCleared = 0x38;

    /// <summary><b>交易金额受理</b>帧码 <c>0x73</c>（<c>sub_1404E77A0</c> 栈常量）—— <c>C1 04 73 01</c>。</summary>
    public const byte ReplyTradeMoneyAccepted = 0x73;

    /// <summary>组队列表帧码 <c>0x42</c>（handler 自身）—— <c>C1 ⟨len⟩ 42 ⟨ok⟩⟨count⟩ …</c>。</summary>
    public const byte ReplyPartyList = 0x42;

    /// <summary><c>sub_1404E5F40</c> 组队成员退出通知：<c>C1 04 43 value</c>。</summary>
    public const byte ReplyPartyDeleteMember = 0x43;

    /// <summary>组队结果帧长度（<c>C1 04 3C xx</c>）。</summary>
    public const int PartyResultLength = 4;

    /// <summary>交易结果 / 取消帧长度（<c>C1 04 ⟨code⟩ xx</c>）。</summary>
    public const int TradeShortResultLength = 4;

    /// <summary>交易金额帧长度（<c>C1 08 3B ⟨u32⟩</c>）。</summary>
    public const int TradeMoneyLength = 8;

    /// <summary>交易物品通知帧长度（<c>C3 0D 91 ⟨10B⟩</c>）。</summary>
    public const int TradeItemNotifyLength = 13;

    /// <summary>交易物品加入帧长度（<c>C1 14 54 ⟨f⟩⟨10B⟩⟨u16⟩⟨u32⟩</c>）。</summary>
    public const int TradeItemAddLength = 20;

    /// <summary>交易窗槽位加入帧长度（<c>C3 13 39 ⟨slot⟩⟨15B⟩</c>）。</summary>
    public const int TradeSlotAddLength = 19;

    /// <summary>交易物品载荷字节数（两处发送器的 <c>memcpy</c> 长度）。</summary>
    public const int TradeItemPayloadLength = 10;

    /// <summary>组队列表记录字节数（原版 <c>memcpy(&amp;v15[n5], Src, 0x2C)</c>）。</summary>
    public const int PartyListRecordLength = 44;

    /// <summary>组队列表最大成员槽数（原版循环 <c>i &lt; 5</c>）。</summary>
    public const int PartyListMaxMembers = 5;

    /// <summary>组队列表帧头长度（<c>C1 len 42 ok count</c>）。</summary>
    public const int PartyListHeaderLength = 5;

    /// <summary>
    /// 构造<b>组队结果</b>帧 —— 复刻 <c>sub_1404E68E0</c>：<c>C1 04 3C ⟨code⟩</c>。
    /// <para>★ 已观测到的 <paramref name="result"/> 值（一手，非全枚举）：<c>0</c> 通用拒绝 ·
    /// <c>6</c> 跨服/服务器不同 · <c>9</c> 对方已在交易中 · <c>16</c> 等级或状态不符。</para>
    /// </summary>
    public static byte[] BuildPartyResult(byte result) =>
        new byte[] { FrameHeadC1, PartyResultLength, ReplyPartyResult, result };

    /// <summary>构造 <c>sub_1404E5F40</c> 的4字节删员通知。</summary>
    public static byte[] BuildPartyDeleteMember(byte value) =>
        new byte[] { FrameHeadC1, PartyResultLength, ReplyPartyDeleteMember, value };

    /// <summary>
    /// 构造<b>交易结果</b>帧 —— 复刻 <c>sub_1404EB110</c>：<c>C1 04 3E ⟨code⟩</c>。
    /// </summary>
    public static byte[] BuildTradeResult(byte result) =>
        new byte[] { FrameHeadC1, TradeShortResultLength, ReplyTradeResult, result };

    /// <summary>
    /// 构造<b>交易取消/关闭</b>帧 —— 复刻 <c>sub_1404EB260</c>：<c>C1 04 BD ⟨code⟩</c>。
    /// </summary>
    public static byte[] BuildTradeCancel(byte result) =>
        new byte[] { FrameHeadC1, TradeShortResultLength, ReplyTradeCancel, result };

    /// <summary>
    /// 构造<b>交易金额</b>帧 —— 复刻 <c>sub_1404EB0C0</c>：<c>C1 08 3B ⟨u32 LE⟩</c>。
    /// </summary>
    public static byte[] BuildTradeMoney(uint amount)
    {
        byte[] frame = new byte[TradeMoneyLength];
        frame[0] = FrameHeadC1;
        frame[1] = TradeMoneyLength;
        frame[2] = ReplyTradeMoney;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), amount);
        return frame;
    }

    /// <summary>
    /// 构造<b>交易物品通知</b>帧 —— 复刻 <c>sub_1404EB160</c>：<c>C3 0D 91 ⟨10B⟩</c>。
    /// <para>⚠ 帧长字节 <c>[1] = 0x0D</c> 在伪码里不可见，经反汇编复核（见类注释）。</para>
    /// </summary>
    public static byte[] BuildTradeItemNotify(ReadOnlySpan<byte> itemPayload)
    {
        byte[] frame = new byte[TradeItemNotifyLength];
        frame[0] = FrameHeadC3;
        frame[1] = TradeItemNotifyLength;
        frame[2] = ReplyTradeItemNotify;
        itemPayload.Slice(0, Math.Min(itemPayload.Length, TradeItemPayloadLength))
            .CopyTo(frame.AsSpan(3, TradeItemPayloadLength));
        return frame;
    }

    /// <summary>
    /// 构造<b>交易物品加入</b>帧 —— 复刻 <c>sub_1404EB1D0</c>：
    /// <c>C1 14 54 ⟨flag⟩⟨10B⟩⟨u16 LE⟩⟨u32 LE⟩</c>。
    /// <para>★ 0x36 失败支与 0x37 应答支也复用本帧（flag=0 拒 / 1 成），
    /// <c>⟨10B⟩</c> = 对方角色名，<c>u16</c> = 对方等级，<c>u32</c> = 对方 <c>+700</c>（公会号，来自现有公会投影）。</para>
    /// </summary>
    public static byte[] BuildTradeItemAdd(byte flag, ReadOnlySpan<byte> itemPayload, ushort value16, uint value32)
    {
        byte[] frame = new byte[TradeItemAddLength];
        frame[0] = FrameHeadC1;
        frame[1] = TradeItemAddLength;
        frame[2] = ReplyTradeItemAdd;
        frame[3] = flag;
        itemPayload.Slice(0, Math.Min(itemPayload.Length, TradeItemPayloadLength))
            .CopyTo(frame.AsSpan(4, TradeItemPayloadLength));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(14, 2), value16);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(16, 4), value32);
        return frame;
    }

    /// <summary>
    /// 构造<b>交易窗槽位加入</b>帧 —— 复刻 <c>sub_1404EAFF0</c>：
    /// <c>C3 13 39 ⟨slot⟩⟨15B 外观⟩</c>（19B）。交易中本方把物品放进交易窗后，
    /// 原版只给<b>对方</b>发这一帧（本方拿到的是 0x24 的 24B mover 回帧）。
    /// </summary>
    public static byte[] BuildTradeSlotAdd(byte slot, ReadOnlySpan<byte> appearance15)
    {
        byte[] frame = new byte[TradeSlotAddLength];
        frame[0] = FrameHeadC3;
        frame[1] = TradeSlotAddLength;
        frame[2] = ReplyTradeSlotAdd;
        frame[3] = slot;
        if (appearance15.Length >= 15)
        {
            appearance15.Slice(0, 15).CopyTo(frame.AsSpan(4, 15));
        }

        return frame;
    }

    /// <summary>
    /// 构造<b>交易窗槽位清空</b>帧 —— 复刻 <c>sub_1404EB070</c>：<c>C1 04 38 ⟨slot⟩</c>。
    /// 交易窗物品被取回背包时通知对方该槽已空。
    /// </summary>
    public static byte[] BuildTradeSlotCleared(byte slot) =>
        new byte[] { FrameHeadC1, TradeShortResultLength, ReplyTradeSlotCleared, slot };

    /// <summary>
    /// 构造<b>交易金额受理</b>帧 —— 一手 <c>sub_1404E77A0</c> 的 <c>C1 04 73 01</c>
    /// （原版用栈上 4B 常量 <c>v4 = {0xC1,4,0x73,1}</c> 直发）。
    /// </summary>
    public static byte[] BuildTradeMoneyAccepted() =>
        new byte[] { FrameHeadC1, TradeShortResultLength, ReplyTradeMoneyAccepted, 1 };

    /// <summary>
    /// 构造<b>组队列表</b>帧 —— 复刻 <c>sub_1404E44F0</c>：
    /// <c>C1 ⟨len⟩ 42 ⟨ok⟩⟨memberCount⟩ [44B 记录 × N]</c>。
    ///
    /// <para>★ <paramref name="ok"/> = 原版 <c>v5[3]</c>：队伍存在（<c>IsParty</c>）⇒ <c>1</c>，否则 <c>0</c>；
    /// <paramref name="memberCount"/> = 原版 <c>v5[4] = sub_1404E6930(partyNumber)</c>（= 表 <c>+0</c> 字段，
    /// 门失败/无队伍 ⇒ <c>0</c>）。<paramref name="records"/> 仅在 <paramref name="ok"/> 为 1 时非空。</para>
    ///
    /// <para>⚠ <b>记录（44B）逐字段来源</b>（原版 <c>Src[0..10]</c>）已取证，但**依赖 14 个未建模偏移**
    /// （<c>+142</c> 名字 · <c>+358</c> 地图号 · <c>+1924</c>/<c>+184</c> · <c>+352</c>/<c>+354</c> ·
    /// <c>+252</c>/<c>+256</c>/<c>+264</c>/<c>+268</c> 坐标 · <c>+360</c>/<c>+364</c> · <c>+5268</c> ·
    /// <c>+4480</c>）⇒ 本实现从 <see cref="GameObject"/> 当前可读属性构造可用字段，未建模字段补 0；
    /// 只有通过有效会话身份校验的成员才编码进记录，count 与实际记录数一致。</para>
    /// </summary>
    public static byte[] BuildPartyList(byte ok, byte memberCount, ReadOnlySpan<byte> records)
    {
        int recordBytes = records.Length;
        int total = PartyListHeaderLength + recordBytes;
        byte[] frame = new byte[total];
        frame[0] = FrameHeadC1;
        frame[1] = (byte)total;
        frame[2] = ReplyPartyList;
        frame[3] = ok;
        frame[4] = memberCount;
        if (recordBytes > 0)
        {
            records.CopyTo(frame.AsSpan(PartyListHeaderLength));
        }

        return frame;
    }

    /// <summary>
    /// 「无队伍」组队列表帧 —— 原版在 <c>IsParty(partyNumber)</c> 为假时送出的**完整帧**：
    /// <c>C1 05 42 00 00</c>（<c>ok=0</c>、<c>memberCount=0</c>、无记录）。
    /// <para>★ 本重写版无队伍生命周期 ⇒ <see cref="GameObjectPartyTable"/> 恒空 ⇒ 该帧即**当前状态的忠实回帧**
    /// （不是占位：原版在同一状态下发的就是这 5 个字节）。</para>
    /// </summary>
    public static byte[] BuildEmptyPartyList() => BuildPartyList(0, 0, ReadOnlySpan<byte>.Empty);
}

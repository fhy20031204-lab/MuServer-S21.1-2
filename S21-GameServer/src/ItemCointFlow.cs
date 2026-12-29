using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// S21 <b>ItemCoint（物品计价货币）</b>链路 —— 原版两个函数的一手复刻：
/// <list type="bullet">
/// <item><b>请求侧</b> <c>sub_140313D10</c>（79 行伪码）：客户端「把 coint 换成物品」请求 →
/// 五道门 → 48B <b>DEVS</b> 帧上行 DataServer（日志 <c>[MakeCoint][%s][%s] - (SendMake Coint: %d)</c>）。</item>
/// <item><b>回帧侧</b> <c>sub_140313F60</c>（124 行伪码）：DS 回帧 <c>marker 0x38 / sub[6]=0x04 /
/// head[8]=0x0F</c>（= <c>sub_1403423F0</c> 的 <c>case 0xF</c> → 内层 <c>case 4</c>）→
/// 四段会话校验 → 三个结果码。</item>
/// </list>
///
/// <para><b>★ 帧布局（与 <see cref="CommandResetProtocol"/> 同族，逐字节对齐）</b>：
/// 上行 48B = <c>GameProtocol.BuildDevsFrame(0x0F, 0x04, body[38])</c>，其中
/// <c>body[0..1]</c> = 对象号（u16，取自 <c>*obj</c>）、<c>body[2..13]</c> = 账号（12B，
/// 原版从 <c>obj+0x83</c> 抄 12 字节）、<c>body[14..21]</c> = 句柄（i64，<c>obj+8</c>）、
/// <c>body[22..32]</c> = 角色名（11B，<c>obj+0x8E</c>）、<c>body[33..36]</c> = coint 数量（i32）。</para>
///
/// <para><b>回帧字段（<c>a2</c> = DEVS 帧）</b>：<c>[0x0A]</c> u16 会话号、<c>[0x0C]</c> 账号串、
/// <c>[0x18]</c> i64 句柄、<c>[0x20]</c> u8 结果码、<c>[0x24]</c> i32 数量。</para>
///
/// <para><b>★ 语言消息号（<c>Data\Lang\English.xml</c> 实测 729..737）</b>：
/// 730 <c>[Coin] You can not use it during trade</c> · 731 <c>[Coin] Min: 1</c> ·
/// 732 <c>[Coin] Max: %d</c> · 733 <c>[Coin] Need 1 inv slot</c> ·
/// 734 <c>[Coin] Coint (%d) created</c> · 735 <c>Internal Error</c> ·
/// 736 <c>[Coin] Insufficient coins</c> · 737 <c>[Coin] Coin received.</c></para>
///
/// <para><b>授权门</b>：请求侧整段包在 <c>sub_1404E2140(&amp;unk_14468BC40, 45)</c> 里，
/// 且要求 <c>ItemCointValueEnabledCreate</c>（配置槽 15897）非 0；回帧侧无授权门。</para>
///
/// <para><b>★ 跨服边界（已写入联动台账）</b>：本链路对端是 DataServer —— 48B 上行的落库、
/// 上限累计与「Insufficient coins」判定都在 DS 侧；GS 侧只做门序与结果码翻译。
/// DS 侧缺口见 <c>文档/跨服联动缺陷台账_2026-10-26.md</c>。</para>
/// </summary>
internal static class ItemCointFlow
{
    // ── DEVS 帧标识（与 GameProtocol / CommandResetProtocol 同源）──────────────
    public const byte DgHead = 0x0F;
    /// <summary>DS 回帧 sub —— 原版 <c>sub_1403423F0</c> 的 <c>case 0xF</c> → 内层 <c>case 4</c>。</summary>
    public const byte SubMakeCointReply = 0x04;
    /// <summary>DS 回帧最小长度 —— 原版读 <c>+0x24..+0x27</c>（数量）⇒ 整帧 48B（0x30）。</summary>
    public const int ReplyMinLength = 0x30;
    public const int ReplyOffsetSession = 0x0A;
    public const int ReplyOffsetAccount = 0x0C;
    public const int ReplyOffsetHandle = 0x18;
    public const int ReplyOffsetResult = 0x20;
    public const int ReplyOffsetAmount = 0x24;
    public const int SessionCeiling = 0x6590;

    // ── 上行 48B 帧字段（body 从帧 +0x0A 起）──────────────────────────────────
    /// <summary>上行整帧长度 —— 原版 <c>n48 = 48</c> 写在帧 <c>[1..4]</c> 的长度域。</summary>
    public const int RequestLength = 0x30;
    public const int RequestBodyOffsetSession = 0x0A;
    public const int RequestBodyOffsetAccount = 0x0C;
    public const int RequestBodyOffsetHandle = 0x18;
    public const int RequestBodyOffsetCharacter = 0x20;
    public const int RequestBodyOffsetAmount = 0x2C;
    public const int RequestAccountBytes = 12;
    public const int RequestCharacterBytes = 11;

    // ── 语言消息号 ────────────────────────────────────────────────────────────
    public const int MessageInTrade = 730;
    public const int MessageBelowMin = 731;
    public const int MessageAboveMax = 732;
    public const int MessageNeedInventorySlot = 733;
    public const int MessageCreated = 734;
    public const int MessageInternalError = 735;
    public const int MessageInsufficient = 736;

    /// <summary>原版 <c>ItemCointValueMaxCoint</c> 缺省（部署件无此键 ⇒ <c>GetPrivateProfileIntA</c> 第三参 0）。</summary>
    public const int DefaultMaxCoint = 0;

    /// <summary>
    /// 请求侧五道门的判决 —— 顺序照抄 <c>sub_140313D10</c>（授权门 → Create 开关 →
    /// 交易态 730 → 下限 731 → 上限 732 → 背包格 733）。
    /// </summary>
    internal enum MakeRequestVerdict
    {
        /// <summary>授权门 45 未开或 <c>ItemCointValueEnabledCreate == 0</c> ⇒ 原版整段跳过、<b>不回帧</b>。</summary>
        SilentlyIgnored,
        /// <summary>交易态（<c>(*(u32*)(obj+291*4) &amp; 3) != 0 &amp;&amp; (... &amp; 0xFFC0) == 0x40</c>）⇒ 消息 730。</summary>
        RejectInTrade,
        /// <summary>数量 &lt; 1 ⇒ 消息 731。</summary>
        RejectBelowMin,
        /// <summary>数量 &gt; <c>ItemCointValueMaxCoint</c> ⇒ 消息 732（带 %d）。</summary>
        RejectAboveMax,
        /// <summary>背包无空格（<c>sub_140390F50</c> 返回 0）⇒ 消息 733。</summary>
        RejectNoInventorySlot,
        /// <summary>全门通过 ⇒ 发 48B DEVS 上行。</summary>
        Accepted,
    }

    /// <summary>DS 回帧结果码 —— 原版 <c>*(u8*)(a2+0x20)</c> 三分支。</summary>
    internal enum ReplyOutcome
    {
        /// <summary>0 ⇒ 消息 734（带 %d），并发一件 <c>ItemCointValueItemIndex</c>。</summary>
        Created,
        /// <summary>1 ⇒ 消息 735 <c>Internal Error</c>。</summary>
        InternalError,
        /// <summary>2 ⇒ 消息 736 <c>[Coin] Insufficient coins</c>。</summary>
        InsufficientCoins,
        /// <summary>其余值 ⇒ 原版三分支都不命中，静默（不回任何帧）。</summary>
        Unknown,
    }

    /// <summary>回帧解析视图。</summary>
    public readonly record struct Reply(
        ushort Session, string Account, long Handle, int ResultCode, int Amount);

    /// <summary>
    /// 请求侧判决（纯函数，逐门照抄）。
    /// </summary>
    /// <param name="licenseGranted">授权门 <c>sub_1404E2140(…,45) == 1</c>。</param>
    /// <param name="createEnabled"><c>ItemCointValueEnabledCreate != 0</c>（配置槽 15897）。</param>
    /// <param name="inTrade">交易态门（见 <see cref="IsInTradeState"/>）。</param>
    /// <param name="amount">请求的 coint 数量（原版 <c>sub_140319870</c> 的返回值）。</param>
    /// <param name="maxCoint"><c>ItemCointValueMaxCoint</c>（配置槽 15898）。</param>
    /// <param name="hasFreeInventorySlot"><c>sub_140390F50</c> 的返回值非 0。</param>
    public static MakeRequestVerdict EvaluateMakeRequest(
        bool licenseGranted, bool createEnabled, bool inTrade, int amount, int maxCoint,
        bool hasFreeInventorySlot)
    {
        // 原版：result = 授权门；if (result && dword_1444D4D54) { ... }  else 什么都不做（不回帧）
        if (!licenseGranted || !createEnabled)
        {
            return MakeRequestVerdict.SilentlyIgnored;
        }

        if (inTrade)
        {
            return MakeRequestVerdict.RejectInTrade;
        }

        if (amount < 1)
        {
            return MakeRequestVerdict.RejectBelowMin;
        }

        if (amount > maxCoint)
        {
            return MakeRequestVerdict.RejectAboveMax;
        }

        if (!hasFreeInventorySlot)
        {
            return MakeRequestVerdict.RejectNoInventorySlot;
        }

        return MakeRequestVerdict.Accepted;
    }

    /// <summary>
    /// 交易态门 —— 原版 <c>(*(u32*)(obj + 291*4) &amp; 3) != 0 &amp;&amp; (*(u32*)(obj + 291*4) &amp; 0xFFC0) == 0x40</c>。
    /// <para>参数是 <c>obj+1164</c>（= <c>291*4</c>）处的 dword 原值；本仓即
    /// <see cref="ClientSession.InterfaceWord"/>（同一槽）。</para>
    /// </summary>
    public static bool IsInTradeState(uint obj1164)
        => (obj1164 & 3u) != 0 && (obj1164 & 0xFFC0u) == 0x40u;

    /// <summary>
    /// 命令实参 → coint 数量 —— 原版 <c>sub_140319870(?, args, 0)</c>：按空格切词取**第 0 词**
    /// 再 <c>atoi</c>（非数字前缀一律 0）。
    /// </summary>
    public static int ParseAmount(string? args)
    {
        if (string.IsNullOrEmpty(args))
        {
            return 0;
        }

        ReadOnlySpan<char> span = args.AsSpan();
        int start = 0;
        while (start < span.Length && span[start] == ' ')
        {
            ++start;                                   // 原版先吃掉前导空格（v5 计数在 i==0 时无影响）
        }

        int end = start;
        while (end < span.Length && span[end] != ' ')
        {
            ++end;
        }

        ReadOnlySpan<char> token = span[start..end];
        if (token.Length == 0)
        {
            return 0;
        }

        int value = 0;
        bool negative = false;
        int i = 0;
        if (token[0] is '+' or '-')
        {
            negative = token[0] == '-';
            i = 1;
        }

        for (; i < token.Length; ++i)
        {
            if (token[i] is < '0' or > '9')
            {
                break;                                 // atoi 遇非数字即停
            }

            value = (value * 10) + (token[i] - '0');
        }

        return negative ? -value : value;
    }

    /// <summary>
    /// 「背包有空格」—— 原版 <c>sub_140390F50</c>：按 <c>obj+2000</c>（<see cref="ClientSession.InventoryLevel"/>）
    /// 取行数（8/12/16/20/24），在 <c>obj+1184</c> 的 8×N 位图里找第一个 <c>0xFF</c> 且位置合法的格。
    /// 本仓等价物 = <see cref="InventoryGrid.CanFit"/>(1,1,level)。
    /// </summary>
    public static bool HasFreeInventorySlot(InventoryGrid? grid, int inventoryLevel)
        => grid is not null && grid.CanFit(1, 1, inventoryLevel);

    /// <summary>回帧结果码 → 判决（纯函数）。</summary>
    public static ReplyOutcome ClassifyReply(int resultCode) => resultCode switch
    {
        0 => ReplyOutcome.Created,
        1 => ReplyOutcome.InternalError,
        2 => ReplyOutcome.InsufficientCoins,
        _ => ReplyOutcome.Unknown,
    };

    /// <summary>判决 → 语言消息号；<c>null</c> = 原版该支不回帧。</summary>
    public static int? MessageFor(MakeRequestVerdict verdict) => verdict switch
    {
        MakeRequestVerdict.RejectInTrade => MessageInTrade,
        MakeRequestVerdict.RejectBelowMin => MessageBelowMin,
        MakeRequestVerdict.RejectAboveMax => MessageAboveMax,
        MakeRequestVerdict.RejectNoInventorySlot => MessageNeedInventorySlot,
        _ => null,
    };

    /// <summary>回帧判决 → 语言消息号；<c>null</c> = 静默。</summary>
    public static int? MessageFor(ReplyOutcome outcome) => outcome switch
    {
        ReplyOutcome.Created => MessageCreated,
        ReplyOutcome.InternalError => MessageInternalError,
        ReplyOutcome.InsufficientCoins => MessageInsufficient,
        _ => null,
    };

    /// <summary>是否为本链路的 DS 回帧：<c>[0]==0x38</c> ∧ <c>[6]==0x04</c>(sub) ∧ <c>[8]==0x0F</c>(head)。</summary>
    public static bool IsCointReply(ReadOnlySpan<byte> frame)
    {
        return frame.Length >= GameProtocol.DevsHeaderLength
            && frame[0] == GameProtocol.DevsMarker
            && frame[6] == SubMakeCointReply
            && frame[8] == DgHead;
    }

    /// <summary>解析回帧；过短返回 false（原版按 0x6590 上限与 <c>+0x24</c> 读界，本仓再钉 0x38）。</summary>
    public static bool TryParseReply(ReadOnlySpan<byte> frame, out Reply reply)
    {
        reply = default;
        if (frame.Length < ReplyMinLength || !IsCointReply(frame))
        {
            return false;
        }

        reply = new Reply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(ReplyOffsetSession, 2)),
            GameProtocol.ReadFixedString(frame.Slice(ReplyOffsetAccount, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(ReplyOffsetHandle, 8)),
            frame[ReplyOffsetResult],
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(ReplyOffsetAmount, 4)));
        return true;
    }

    /// <summary>
    /// 组装 48B 上行 DEVS 帧（<c>head 0x0F / sub 0x04</c>）。
    /// <para>账号 12B、角色名 11B 定长 GBK（与 <c>CharacterListProtocol</c> 同口径，超长截断）。</para>
    /// </summary>
    public static byte[] BuildMakeRequestFrame(
        int objectIndex, string account, long handle, string characterName, int amount)
    {
        var body = new byte[RequestLength - GameProtocol.DevsHeaderLength];
        BinaryPrimitives.WriteUInt16LittleEndian(
            body.AsSpan(RequestBodyOffsetSession - GameProtocol.DevsHeaderLength, 2), (ushort)objectIndex);
        GameProtocol.WriteFixedString(
            body.AsSpan(RequestBodyOffsetAccount - GameProtocol.DevsHeaderLength, RequestAccountBytes), account);
        BinaryPrimitives.WriteInt64LittleEndian(
            body.AsSpan(RequestBodyOffsetHandle - GameProtocol.DevsHeaderLength, 8), handle);
        GameProtocol.WriteFixedString(
            body.AsSpan(RequestBodyOffsetCharacter - GameProtocol.DevsHeaderLength, RequestCharacterBytes),
            characterName);
        BinaryPrimitives.WriteInt32LittleEndian(
            body.AsSpan(RequestBodyOffsetAmount - GameProtocol.DevsHeaderLength, 4), amount);
        return GameProtocol.BuildDevsFrame(DgHead, SubMakeCointReply, body);
    }

    /// <summary>
    /// 回帧的四段会话校验（原版 <c>sub_140313F60</c>）：
    /// 会话号 &lt; 0x6590 ∧ 账号串非空且与 <c>sess+131</c> 相等 ∧
    /// <c>sess+8 != -1</c> ∧ 句柄 <c>== -2</c>（通配）或等于 <c>sess+8</c>。
    /// </summary>
    public static bool IsReplySessionValid(
        ushort session, string account, long handle, string sessionAccount, long sessionHandle)
    {
        if (session >= SessionCeiling)
        {
            return false;
        }

        if (string.IsNullOrEmpty(account) || !string.Equals(account, sessionAccount, StringComparison.Ordinal))
        {
            return false;
        }

        if (sessionHandle == -1)
        {
            return false;
        }

        return handle == -2 || handle == sessionHandle;
    }
}

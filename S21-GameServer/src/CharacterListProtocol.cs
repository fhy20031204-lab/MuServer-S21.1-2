using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Slice-3 选角链路：CGCharacterList 的 CG ↔ DG 帧。
///
/// <para><b>证据（2026-09-16，IDA MCP 反编译）</b></para>
///
/// CG 请求：<c>C1 &lt;size&gt; F3 00</c> → <c>sub_14041DBE0(session)</c>（只吃会话号，不吃包体）。
///
/// DG 请求（GS→DataServer，DEVS 32B，汇编逐字节核对）：
/// <code>
/// [0]=0x38  [1..4]=32  [5]=0xF9  [6]=sub(0x00)  [8]=head(0x01)
/// [10..11]=会话索引  [12..22]=账号(11B)  [24..31]=连接句柄
/// </code>
///
/// DG 回包（DS→GS）：<c>48B 头 + N×96B 记录</c>，且**原样回显**请求 payload ——
/// <c>sub_1403469C0</c> 从 +10/+12/+24 核对会话/账号/句柄，不符即
/// <c>Invalid Account</c> → <c>CloseClient</c>。
///
/// CG 应答（GS→客户端，<c>sub_1403469C0</c> 尾部构造）：
/// <code>
/// [0]=0xC4  [1..2]=总长(大端 u16)  [3]=0xA0(head)  [4]=0x53(sub)
/// [5]=原版取请求帧指针的一个字节（ASLR 相关，不可复现 → 置 0）
/// [6]=ExtClass 低字节（原版 v146 是 char，只取低字节）
/// [7]=MoveCnt   [8]=角色数   [9]=10（槽位上限）
/// [10]=ExtWarehouse  [11]=全局配置值(原版 dword_14089E0BC)  [12]=CreateCount 低字节
/// [13 + 40i ..] = N × 40B 角色记录
/// </code>
///
/// <para><b>40B 角色记录的映射（源 = DG 回包里第 i 条 96B 记录，基址 v19 = frame + 96i）</b></para>
/// <code>
/// [0]      = DG rec[0]   槽位
/// [1..11]  = DG rec[1..11] 名（GBK）
/// [12..13] = DG rec[12..13] cLevel + MasterLevel (i16 LE)
/// [14]     = DG rec[15]  **CtlCode**（2026-09-17 订正；原写 rec[14]=Class）
/// [15..33] = 装备外观 / 位标志（EquipmentAppearance.WriteRecord）
/// [34]     = 0（常量）
/// [35]     = DG rec[76]  G_Status
/// [36..37] = DG rec[90]  PkLevel
/// [38]     = 物品属性树查找（原版 v111）—— 运行时数据，本部署留 0
/// [39]     = DG rec[94]  coreItemLevel
/// </code>
///
/// <para><b>★ 2026-09-17 订正：<c>[14]</c> 的来源</b>。重写版此前写 <c>rec[14]</c>（Class），
/// 但原始反汇编是：
/// <code>
/// 14034762b  movzx eax, word ptr [rbx+3Ch]   ; 记录[12..13]（rbx = v19）
/// 14034762f  mov [r8+0Ch], ax
/// 140347634  movzx eax, byte ptr [rbx+3Fh]   ; ★ 记录[15]
/// 140347638  mov [r8+0Eh], al                 ; → CG 帧 [14]
/// </code>
/// 而 <c>v19 + 0x3F = v19 + 63</c>，记录基址 = <c>v19 + 48</c>（DEVS 48B 头）
/// ⇒ 源 = <b>记录 [15]</b>。DS 侧 96B 布局（<c>sub_14001F380</c> 还原）为
/// <c>[14]=Class [15]=CtlCode</c> ⇒ <b>CG 帧 [14] 装的是 CtlCode</b>。
/// 这与 GS 选角 140B 回帧的 <c>[14]=dgReply[6356]=CtlCode</c> 同构，互为旁证。</para>
///
/// <para><b>装备外观 <c>[15..33]</c>（2026-09-17 实装）</b>：由
/// <see cref="EquipmentAppearance"/> 从 96B 记录的 12 个装备槽（<c>[16..75]</c>，每槽 5B）
/// 逐条移植而来。**唯一缺口是 <c>[38]</c>**：原版取自物品属性红黑树
/// （<c>dword_142C43B88</c>，运行时配置数据，静态全 0）⇒ 保留 0。</para>
/// </summary>
internal static class CharacterListProtocol
{
    // ---- CG 请求（客户端 → GS） ----
    public const byte CgCode = GameProtocol.CgCharacterFamily;      // 0xF3
    public const byte CgSubList = GameProtocol.CgSubCharacterList;  // 0x00

    // ---- DG（GS ↔ DataServer，DEVS） ----
    public const byte DgHeadList = 0x01;
    public const byte DgSubList = 0x00;
    public const int DgRequestLength = 32;
    public const int DgReplyHeaderLength = 48;
    public const int DgRecordLength = 96;

    /// <summary>★ 2026-11-04（DS 中继抓帧）：原版 DG 请求 [24..31] 恒为 1 ——
    /// 角色列表/建角/删角/选角都用这个值，随机令牌会让 DataServer 查不到记录。</summary>
    public const long DgHandle = 1;

    public const int DgOffsetSession = 10;      // u16 LE
    public const int DgOffsetAccount = 12;      // 11B, NUL 终止
    public const int DgOffsetHandle = 24;       // i64 LE
    public const int DgOffsetMoveCount = 32;
    public const int DgOffsetExtClass = 34;     // i16 LE
    public const int DgOffsetExtWarehouse = 36;
    public const int DgOffsetCreateCount = 40;  // i32 LE
    public const int DgOffsetCharacterCount = 44;

    // ---- CG 应答（GS → 客户端） ----
    public const byte CgReplyMarker = 0xC4;
    public const byte CgReplyHead = 0xA0;
    public const byte CgReplySub = 0x53;
    public const int CgReplyHeaderLength = 13;
    public const int CgRecordLength = 40;

    /// <summary>槽位上限；原版应答头 [9] 恒为 10。</summary>
    public const byte CgSlotLimit = 10;

    // ---- G-51：列表回包的另外两帧（2026-11-04 IDA 一手 + 金标逐字节） ----
    //
    // 原生 sub_1403469C0 尾段（pseudo/CG_charlist_reply_builder_1403469C0.c）无条件连发三帧：
    //   ① sub_14048E280(..., v147)      → C4 00 35 A0 53（BuildListReply，逐字节已对齐）
    //   ② sub_1403EB490(..., 1, 0, …)  → C1 22 0D 01 …（GCNoticeSend，模板索引 1）
    //   ③ sub_140333560(v95, gObj)     → C2 03 C4 A0 E5（14 行 × 68B）
    // 抓包金标 = .ida-mcp/_r132/live_capture_定向采集_2026-09-19.plain.json 的 index 39/40/41。
    // ★ ③ 的 14 行取值全部来自运行期装载的配置全局（dword_1444D4A50 / 1444D5FB8 /
    //   dword_140AD7CC4[class] 等）：脱壳镜像里这些地址**静态全 0**，装载源未取证 ⇒
    //   本构造器按金标常量回放，不是配置装载；CgClassConfigRowValues 是唯一可替换点。

    /// <summary>帧② 的总长（金标 34B）。</summary>
    public const int CgWelcomeNoticeLength = 34;
    public const byte CgWelcomeNoticeType = 1;
    public const byte CgWelcomeNoticeSub = 0;
    public const string CgWelcomeNoticeText = "Welcome to Server";
    public const byte CgWelcomeLanguageIndexMax = 9;

    /// <summary>帧③ 的头 / 行 / 总长（12B 头 + 14×68B = 964B）。</summary>
    public const int CgClassConfigHeaderLength = 12;
    public const int CgClassConfigRowLength = 68;
    public const int CgClassConfigRowCount = 14;
    public const int CgClassConfigFrameLength =
        CgClassConfigHeaderLength + CgClassConfigRowCount * CgClassConfigRowLength;

    /// <summary>帧③ 行 1 末 dword = <c>*(u16*)(gObj+76)</c> 的金标值（位标志链尚未复刻）。</summary>
    public const ushort CgClassConfigExtClassFlags = 0x1FFF;

    /// <summary>
    /// 帧③ 每行首 dword 的金标值（行 0 另有 [4]/[8] 两个 1，行 1 另有末 dword = ExtClassFlags）。
    /// 行 4 = <c>dword_140AD7CC4[class]</c>（金标 0x11C=284），行 13 = 两张按职业表（金标 0）。
    /// </summary>
    internal static readonly int[] CgClassConfigRowValues =
    [
        1, 0, 1, 1, 284, 0, 0, -1, -1, -1, 0, -1, -1, 0,
    ];

    /// <summary>本地化欢迎文案表（原生 <c>sub_1403BBE00(&amp;off_14421A090, lang, 581)</c>）的注入口。</summary>
    private static string?[]? _welcomeNotices;

    /// <summary>
    /// 装载/卸载按语言索引的欢迎文案（台架可注入；null = 只留索引 0 的金标英文）。
    /// 未登记的索引**回落索引 0**，这是本仓的近似行为，不是原生行为 —— 原生表尚未取证。
    /// </summary>
    public static void InstallWelcomeNotices(string?[]? notices) => _welcomeNotices = notices;

    /// <summary>
    /// 帧② <c>C1 22 0D 01 + 9B 0 + 17B 文案 + 4B 0</c>（34B）。
    /// 复用 <see cref="GmCommandProtocol.BuildNoticeFrame"/>：其 [3]=type / [4]=sub / 正文@13
    /// 与 <c>sub_1403EB490</c> 的栈布局逐字节一致（金标已对拍）。
    /// </summary>
    public static byte[] BuildWelcomeNotice(byte languageIndex = 0)
    {
        string text = CgWelcomeNoticeText;
        if (languageIndex < CgWelcomeLanguageIndexMax + 1
            && _welcomeNotices is not null
            && languageIndex < _welcomeNotices.Length
            && _welcomeNotices[languageIndex] is { } registered)
        {
            text = registered;
        }
        return GmCommandProtocol.BuildNoticeFrame(text, CgWelcomeNoticeType, CgWelcomeNoticeSub);
    }

    /// <summary>
    /// 帧③ <c>C2 03 C4 A0 E5 00 00 00 0E 00 00 00 + 14×68B</c>（964B）。
    /// 头 12B：<c>[0]=C2 [1..2]=总长BE [3..4]=A0 E5 [5..7]=0 [8..11]=行数LE</c>。
    /// </summary>
    public static byte[] BuildClassConfigFrame(ushort extClassFlags = CgClassConfigExtClassFlags)
    {
        var frame = new byte[CgClassConfigFrameLength];
        frame[0] = 0xC2;
        frame[1] = (byte)(frame.Length >> 8);
        frame[2] = (byte)frame.Length;
        frame[3] = CgReplyHead;                 // 0xA0
        frame[4] = 0xE5;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), CgClassConfigRowCount);

        for (int row = 0; row < CgClassConfigRowCount; row++)
        {
            Span<byte> dst = frame.AsSpan(
                CgClassConfigHeaderLength + row * CgClassConfigRowLength, CgClassConfigRowLength);
            BinaryPrimitives.WriteInt32LittleEndian(dst, CgClassConfigRowValues[row]);
            if (row == 0)
            {
                // 门 dword_1444D4A40 != 0 ⇒ 连写三个 dword（4A50 / 4A54 / 4A58，金标均 1）。
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(4, 4), 1);
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(8, 4), 1);
            }
            else if (row == 1)
            {
                // 64B 配置块（金标全零）+ 末 dword = *(u16*)(gObj+76)。
                BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(64, 4), extClassFlags);
            }
        }
        return frame;
    }

    public readonly record struct ListReply(
        ushort Session,
        string Account,
        long Handle,
        int MoveCount,
        short ExtClass,
        byte ExtWarehouse,
        int CreateCount,
        int CharacterCount,
        byte[] Raw);

    /// <summary>
    /// 构造 GS→DataServer 的 DGCharacterList 请求（DEVS 32B）。
    /// 回包必须能回显会话/账号/句柄，否则 DataServer 侧核对失败。
    /// </summary>
    public static byte[] BuildListRequest(ushort session, string account, long handle)
    {
        var body = new byte[DgRequestLength - GameProtocol.DevsHeaderLength];
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(DgOffsetSession - GameProtocol.DevsHeaderLength, 2), session);
        GameProtocol.WriteFixedString(body.AsSpan(DgOffsetAccount - GameProtocol.DevsHeaderLength, 11), account);
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(DgOffsetHandle - GameProtocol.DevsHeaderLength, 8), handle);
        return GameProtocol.BuildDevsFrame(DgHeadList, DgSubList, body);
    }

    /// <summary>
    /// 解析并校验 DG 回包：必须是 DEVS、head 0x01 / sub 0x00，且长度与 [44] 的记录数自洽。
    /// </summary>
    public static bool TryParseListReply(ReadOnlySpan<byte> frame, out ListReply reply)
    {
        reply = default;
        if (frame.Length < DgReplyHeaderLength
            || frame[0] != GameProtocol.DevsMarker
            || frame[6] != DgSubList
            || frame[8] != DgHeadList)
        {
            return false;
        }

        int declared = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(1, 4));
        if (declared > frame.Length)
        {
            return false; // 粘包/拆包未完成
        }

        reply = new ListReply(
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(DgOffsetSession, 2)),
            GameProtocol.ReadFixedString(frame.Slice(DgOffsetAccount, 11)),
            BinaryPrimitives.ReadInt64LittleEndian(frame.Slice(DgOffsetHandle, 8)),
            frame[DgOffsetMoveCount],
            BinaryPrimitives.ReadInt16LittleEndian(frame.Slice(DgOffsetExtClass, 2)),
            frame[DgOffsetExtWarehouse],
            BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(DgOffsetCreateCount, 4)),
            frame[DgOffsetCharacterCount],
            frame.ToArray());
        return true;
    }

    /// <summary>
    /// 把 DG 回包转成 GS→客户端的 CG 应答 <c>C4 &lt;len16&gt; A0 53 …</c>。
    ///
    /// 头部回显 DG 回包的 MoveCnt/ExtClass/ExtWarehouse/CreateCount（原版 <c>v1</c> 就是 DG 回包基址）。
    /// 记录按 96B→40B 机械映射；装备外观 <c>[15..33]</c> 走 <see cref="EquipmentAppearance"/>（见类注释）。
    /// </summary>
    public static byte[] BuildListReply(ReadOnlySpan<byte> dgReply)
    {
        if (dgReply.Length < DgReplyHeaderLength)
        {
            throw new ArgumentException("DG reply shorter than its header", nameof(dgReply));
        }

        int declared = dgReply[44];
        int available = (dgReply.Length - DgReplyHeaderLength) / DgRecordLength;
        int count = Math.Min(declared, available);

        int total = CgReplyHeaderLength + count * CgRecordLength;
        var reply = new byte[total];

        reply[0] = CgReplyMarker;
        reply[1] = (byte)(total >> 8);
        reply[2] = (byte)total;
        reply[3] = CgReplyHead;
        reply[4] = CgReplySub;
        reply[5] = 0;                                   // 原版是请求帧指针的字节（ASLR 相关）
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6, 2), (ushort)BinaryPrimitives.ReadInt16LittleEndian(dgReply.Slice(DgOffsetExtClass, 2)));
        reply[7] = dgReply[DgOffsetMoveCount];          // 覆盖 [7]：原版 [6] 是 char（只取 ExtClass 低字节）
        reply[8] = (byte)count;
        reply[9] = CgSlotLimit;
        reply[10] = dgReply[DgOffsetExtWarehouse];
        // 帧中[11] = 建角上限（原版 dword_14089E0BC / MaxCharacterCreateLimit）。
        // ★ 2026-11-04 按现码订正过时注释：「本部署按 0」不成立 —— 部署件
        //   Data/Character/CharacterCreationLimit.xml 是 Enable="1" MaxCharacterCreateLimit="5"，
        //   装载链 GameServerHost.cs:916-920 已在构造期 Install；缺文件时才回落 0（与原版 strtol 同形）。
        // ★ 只取 Limit 不判 Enable —— 原版列表构造读点（sub_1403469C0 族）不判 Enable，Enable 只管建角门。
        reply[11] = CharacterCreationLimitTable.Shared?.MaxLimit ?? 0;
        reply[12] = (byte)BinaryPrimitives.ReadInt32LittleEndian(dgReply.Slice(DgOffsetCreateCount, 4));

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> src = dgReply.Slice(DgReplyHeaderLength + DgRecordLength * i, DgRecordLength);
            Span<byte> dst = reply.AsSpan(CgReplyHeaderLength + CgRecordLength * i, CgRecordLength);

            dst[0] = src[0];                            // 槽位
            src.Slice(1, 11).CopyTo(dst.Slice(1, 11));  // 名（GBK 11B）
            src.Slice(12, 2).CopyTo(dst.Slice(12, 2));  // cLevel + MasterLevel
            dst[14] = src[15];                          // CtlCode（2026-09-17 订正：原版读 [15] 非 [14]）
            EquipmentAppearance.WriteRecord(dst, src);  // [15..33] 装备外观（[38] 仍留 0，见该类注释）
            dst[34] = 0;
            dst[35] = src[76];                          // G_Status
            dst[36] = src[90];                          // PkLevel
            dst[39] = src[94];                          // coreItemLevel
        }

        return reply;
    }
}

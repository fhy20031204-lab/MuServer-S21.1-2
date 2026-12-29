using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// GS ↔ EXDataServer 线帧层（G4 补全轮，2026-10-26）。
///
/// <para><b>三套头字的固定口径</b>（判据 = EXDS 侧 43 叶子的入站读点，`S21-EXDataServer/src/ExProtocol*.cs`）：</para>
/// <list type="number">
/// <item><b>0xA4 / 0x17 / 0xBF 上行 = C1 形</b>：子码在 <c>[3]</c>、载荷自 <c>[4]</c> 起。
/// EXDS 的 `ExProtocol.Party*` / `ExProtocol.Extra` 全部按 C1 偏移读（0xA4/06 Flag@4、0xA4/00 echo@4/name@8、
/// 0x17/01 echo@4/name@6、0xBF/00 echo@4/name@19），与 C1 形一一对齐。</item>
/// <item><b>0x7C 上行 = C2 形</b>：子码在 <c>[4]</c>、载荷自 <c>[5]</c> 起。
/// EXDS 的 `ExProtocol.Shop` 按 C2 偏移读（Account@5 / Name@16 / i64@32 / Record@76 …），
/// 因此客户端那一帧要**换信封**：<c>[0] 0xC1→0xC2</c>、<c>[1..2] 改 16 位大端长度</c>、
/// <c>[3] 0x7C</c>、<c>[4] 子码（原 C1 的 [3]）</c>、<c>[5..] 载荷（原 C1 的 [4..]）</c>，
/// 整帧长度 +1 —— 见 <see cref="TryWrapShopForExDataServer"/>。</item>
/// <item><b>客户端下行 = 0xEF</b>：原版 0xEF 族的十支 handler 只发两种客户端帧：
/// <c>C1 08 EF &lt;sub&gt; &lt;i32 结果&gt;</c> 与 <c>C1 40 EF 02 &lt;i32 结果&gt;</c>
/// （`sub_14048E280` = 客户端发送器；判据 `.ida-mcp/_frame_sweep.json` 的 0xEF/00、02、07 三条）。</item>
/// </list>
///
/// <para><b>上行帧长度与字段来源</b>：长度/头/子码逐条照抄原版 handler 的发送点
/// （`sub_140264CA0` / `sub_140265010` / `140265170` / `1402653A0` / `140265430` / `1402654C0`+`140265F80` /
/// `140265560` / `140265600` / `140265C50` / `140265E50`）；EXDS 侧那几个「原版未写、但我们这一跳必须给」的
/// 读点（如 0xA4/12 的 [8..]、0xA4/07 的 [20..]）单独在注释里标注 <c>◇</c>。</para>
///
/// <para>⚠ 两处 <b>GS 原版与 EXDS 重写版读点不一致</b>的字节，本层按「EXDS 是冻结接收方」取齐并在注释里注明
/// （0xA4/05 的 Accept@12、Silent@14；0xA4/16 的 leader@4/friend@36）。详见
/// <c>docs/GS_EXDataServer链路缺陷_2026-10-23.md</c> §四·4.6。</para>
/// </summary>
internal static class ExDataServerOuterProtocol
{
    // ---- 头字 ----
    public const byte HeadParty = 0xA4;
    public const byte HeadShop = 0x7C;
    public const byte HeadHandover = 0x17;
    public const byte HeadHelper = 0xBF;

    /// <summary>客户端侧「组队匹配」族头字（CG/GC 同码；子码逐支相同）。</summary>
    public const byte ClientPartyHead = 0xEF;

    /// <summary>客户端侧个人商店族头字。</summary>
    public const byte ClientShopHead = 0x7C;

    /// <summary>客户端侧 mu-helper 族头字。</summary>
    public const byte ClientHelperHead = 0xBF;

    // ---- 0xA4 子码（EXDS 入站 15 支）----
    public const byte PartyCreate = 0x00;
    public const byte PartyList = 0x01;
    public const byte PartyJoin = 0x02;
    public const byte PartyDetail = 0x03;
    public const byte PartyMemberList = 0x04;
    public const byte PartyApprove = 0x05;
    public const byte PartyCancel = 0x06;
    public const byte PartyChangeLeader = 0x07;
    public const byte PartySnapshot = 0x11;
    public const byte PartySync = 0x12;
    public const byte PartyMemberOffline = 0x13;
    public const byte PartyMemberChange = 0x14;
    public const byte PartyRecruit = 0x15;
    public const byte PartyInviteFriend = 0x16;
    public const byte PartyFriendInfo = 0x17;
    public const byte PartyCharacterForward = 0x18;

    // ---- 0x7C 子码（EXDS 入站 7 支）----
    public const byte ShopRegister = 0x00;
    public const byte ShopDeleteItem = 0x01;
    public const byte ShopProfile = 0x02;
    public const byte ShopBuy = 0x04;
    public const byte ShopSettle = 0x05;
    public const byte ShopSlotRelease = 0x10;
    public const byte ShopBroadcast = 0x20;

    // ---- 0x17 / 0xBF 子码 ----
    public const byte HandoverState = 0x00;
    public const byte HandoverRequest = 0x01;
    public const byte HelperRegister = 0x00;
    public const byte HelperSync = 0x01;

    /// <summary>名字域宽度：上行一律 11B 槽（10B 传值 + 1B NUL；EXDS 侧 `FriendNameLength`）。</summary>
    public const int NameSlot = 11;

    // ---- 客户端侧 0xBF 子码（原版分发器 case 191 的二级 switch）----
    /// <summary>CG <c>0xBF/0x83</c> → <c>0xBF/00</c> 直注册（`sub_140259460`）。</summary>
    public const byte ClientHelperRegister = 0x83;

    /// <summary>CG <c>0xBF/0x84</c> = <c>CGMuHelperPlusStatusInfoRecv</c> → <c>0xBF/01</c> 同步（`sub_1402596B0`）。</summary>
    public const byte ClientHelperStatus = 0x84;

    /// <summary>CG <c>0xBF/0x54</c> → <c>0x17/01</c> 逐槽交接（`sub_140225690`）。</summary>
    public const byte ClientHandoverRefresh = 0x54;

    /// <summary>CG <c>0xBF/0x56</c> → <c>0x17/01</c> 指定槽交接（`sub_140225D00`）。</summary>
    public const byte ClientHandoverMove = 0x56;

    // ==================================================================
    // 0x70 / 0x71 / 0x72 上行（presence / offline / reconnect）—— 既有四支
    // ==================================================================

    public static byte[] BuildPresence(ushort number, string account, ulong accountIndex, string name, bool reconnect = false)
    {
        byte[] packet = C1(44, reconnect ? (byte)0x72 : (byte)0x70, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        GameProtocol.WriteFixedString(packet.AsSpan(6, 11), account);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(24, 8), accountIndex);
        GameProtocol.WriteFixedString(packet.AsSpan(32, 11), name);
        return packet;
    }

    public static byte[] BuildOffline(ushort number, string name)
    {
        byte[] packet = C1(28, 0x71, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), number);
        // FC0:159 reads [24..27] as part of the name; never overwrite the name tail.
        GameProtocol.WriteFixedString(packet.AsSpan(17, 11), name);
        return packet;
    }

    // ==================================================================
    // 0xA4 上行 —— 逐支照抄原版发送点
    // ==================================================================

    /// <summary>
    /// 0xEF/00 → <c>C1 50 A4 00</c>（80B，`sub_140264CA0`）。
    /// <para>EXDS 读点：echo/number <c>u32@4</c>、Name <c>@8</c>(10B)、Title <c>@19</c>(40B)、
    /// <c>u32@60</c>、Level <c>u16@70</c>、Class <c>byte@76</c>。</para>
    /// <para>原版字段来源（逐字节）：[4..7]=会话号；[8..15]=<c>sess+142</c> 名前 8B；[16..17]=<c>sess+150</c> 名尾；
    /// [19..34]/[35..50]/[51..58]=客户端 <c>[4..43]</c>（Title 40B）；[60..63]=客户端 <c>[45..48]</c>；
    /// [66]/[68]/[77]=客户端 <c>[50]/[52]/[56]</c>；[70..71]=等级；[72]/[74]=客户端 <c>[54]/[55]</c>；
    /// [73]=等待队列登记旗；[76]=职业字节。<c>[18][59][64][65]</c> 原版结构性未初始化 ⇒ 0。</para>
    /// </summary>
    public static byte[] BuildPartyCreate(ushort number, string name, int level, byte charClass, byte registered,
        ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(80, HeadParty, PartyCreate);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        WriteName(packet, 8, name, 10);
        CopyField(packet, 19, client, 4, 40);   // Title 40B
        CopyField(packet, 60, client, 45, 4);
        CopyField(packet, 66, client, 50, 2);
        CopyField(packet, 68, client, 52, 2);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(70, 2), (ushort)Math.Clamp(level, 0, ushort.MaxValue));
        packet[72] = Field(client, 54);
        packet[73] = registered;
        packet[74] = Field(client, 55);
        packet[75] = 0;
        packet[76] = charClass;
        CopyField(packet, 77, client, 56, 2);
        return packet;
    }

    /// <summary>
    /// 0xEF/01 → <c>C1 24 A4 01</c>（36B，`sub_140265010`）。
    /// <para>EXDS 读点：Filter <c>byte@12</c>、<c>byte@20</c>、<c>byte@21</c>、Name <c>@22</c>(12B)。</para>
    /// <para>原版：[4..7]=会话号；[8..11]=客户端 <c>[4..7]</c>（回显）；[12]=归一化后的过滤类型；
    /// [16..19]=等级；[20]=职业字节；[21]=类型字节；[22..29]=客户端 <c>[8..15]</c>；[30..31]=客户端 <c>[16..17]</c>；
    /// [32..35] 结构性未初始化 ⇒ 0。</para>
    /// </summary>
    public static byte[] BuildPartyList(ushort number, byte filter, int level, byte charClass, byte variant,
        ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(36, HeadParty, PartyList);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        CopyField(packet, 8, client, 4, 4);
        packet[12] = filter;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(16, 4), level);
        packet[20] = charClass;
        packet[21] = variant;
        CopyField(packet, 22, client, 8, 8);
        CopyField(packet, 30, client, 16, 2);
        return packet;
    }

    /// <summary>
    /// 原版 0xEF/01 的过滤类型归一化（`140265010:19-40`）：
    /// 客户端 <c>[19]</c> 0→2、1→0、2→1；&gt;3 ⇒ 整支静默（handler 直接 return）。
    /// </summary>
    public static bool TryNormalizeListFilter(byte raw, out byte filter)
    {
        switch (raw)
        {
            case 0: filter = 2; return true;
            case 1: filter = 0; return true;
            case 2: filter = 1; return true;
            default: filter = 0; return false;
        }
    }

    /// <summary>
    /// 0xEF/02 → <c>C1 38 A4 02</c>（56B，`sub_140265170`）。
    /// <para>EXDS 读点：LeaderName <c>@15</c>(10B)、Name <c>@4</c>(10B)、MemberNumber <c>u16@23</c>、
    /// Echo <c>u16@12</c>、Level <c>i32@40</c>、LevelTolerance <c>i32@52</c>、Number <c>u32@32</c>、
    /// Type <c>byte@45</c>、Password <c>@26</c>(4B)。</para>
    /// <para>原版：[4..11]=<c>sess+142</c> 名 8B；[12..13]=<c>sess+150</c>；[15..22]=客户端 <c>[4..11]</c>（队长名）；
    /// [23..24]=客户端 <c>[12..13]</c>；[26..29]=客户端 <c>[15..18]</c>；[32..35]=会话号；[36..39]=<c>sess+72</c>；
    /// [40..43]=等级；[44]=职业；[45]=客户端 <c>[21]</c>；[47]=0；[48]=客户端 <c>[22]</c>；[52..55]=全局配置 dword。</para>
    /// </summary>
    public static byte[] BuildPartyJoin(ushort number, string name, int level, byte charClass, uint sessionWord43,
        uint globalWord52, ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(56, HeadParty, PartyJoin);
        WriteName(packet, 4, name, 10);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(32, 4), number);
        CopyField(packet, 15, client, 4, 8);
        CopyField(packet, 23, client, 12, 2);
        CopyField(packet, 26, client, 15, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(36, 4), sessionWord43);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(40, 4), level);
        packet[44] = charClass;
        packet[45] = Field(client, 21);
        packet[46] = 0;
        packet[47] = 0;
        packet[48] = Field(client, 22);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(52, 4), globalWord52);
        return packet;
    }

    /// <summary>
    /// 0xEF/03 → <c>C1 14 A4 03</c>（20B，`sub_1402653A0`）。
    /// <para>EXDS 读点：LeaderName <c>@8</c>(11B)、Echo <c>u16@16</c>。</para>
    /// <para>原版只读会话，<b>不读客户端帧</b>：发的是自己名字（= 取「我的队伍详情」）。
    /// <c>[4..7]</c>=会话号、<c>[18][19]</c> 结构性未初始化 ⇒ 0。</para>
    /// </summary>
    public static byte[] BuildPartyDetail(ushort number, string name) => BuildPartyNameQuery(PartyDetail, number, name);

    /// <summary>
    /// 0xEF/04 → <c>C1 14 A4 04</c>（20B，`sub_140265430`）—— 与 0x03 同形，仅子码不同。
    /// <para>EXDS 读点：LeaderName <c>@8</c>(11B)。</para>
    /// </summary>
    public static byte[] BuildPartyMemberList(ushort number, string name) =>
        BuildPartyNameQuery(PartyMemberList, number, name);

    private static byte[] BuildPartyNameQuery(byte sub, ushort number, string name)
    {
        byte[] packet = C1(20, HeadParty, sub);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        WriteName(packet, 8, name, NameSlot);
        return packet;
    }

    /// <summary>
    /// 0xEF/05 → <c>C1 34 A4 05</c>（52B，`sub_1402654C0` → `sub_140265F80`）。
    /// <para>EXDS 读点：Accept <c>byte@12</c>、Flag13 <c>byte@13</c>、Silent <c>byte@14</c>、
    /// Name <c>@15</c>(11B)、MemberNumber <c>u16@23</c>、Target <c>@26</c>(10B)、Echo28 <c>u32@28</c>、
    /// Number <c>u32@4</c>、Level <c>i32@44</c>、MemberLevel <c>i32@40</c>、MemberClass <c>byte@48</c>。</para>
    /// <para>原版：[12]=客户端 <c>[15]</c>；[13]=0；[14]=0；[15..22]=自己名；[23..24]=名尾；
    /// [26..33]=客户端 <c>[4..11]</c>（申请者名）；[34..35]=客户端 <c>[12..13]</c>；[40..43]=自己等级；
    /// [44..47]=0（原版 a7=0 支）；[48]=职业（Flag13 建队腿读）；[49]=职业（标准/静默入队腿读）；
    /// [50]=等待旗；[51] 未初始化。</para>
    /// <para>◇ <b>2026-11-02 GS-EX16 修</b>：原版 GS 只写 <c>[48]</c>、<c>[49]=0</c>，而原版 EXDS
    /// 入队腿读 <c>[49]</c>（<c>102E0:248</c>）⇒ 直连审批的职业恒为 0。跨 GS 回程
    /// <see cref="BuildPartyCharacterReply"/> 早已把成员职业写 <c>[49]</c>，本构造器对齐同一读点；
    /// <c>[48]</c> 保持职业以维持 Flag13 建队腿语义。属有意强于原版，A/B 时不可当原版形状。</para>
    /// <para>◇ <b>分支键（2026-10-27 XSV-46 收口）</b>：原版「同意/拒绝」在 <c>[12]</c>，
    /// <c>[14]</c> 是<b>静默腿旗</b>（0 = 标准腿带 44B 应答 + 快照；非 0 = 只入队不发帧，
    /// EXDS <c>102E0:149/159</c> 与 <c>:320-330</c>）。原版 GS 恒写 <c>[14]=0</c>；
    /// 本层此前把 accept 同时写进 <c>[14]</c> 以迁就 EXDS 的错读，现已撤销。</para>
    /// </summary>
    public static byte[] BuildPartyApprove(ushort number, string myName, int level, byte charClass, byte accept,
        ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(52, HeadParty, PartyApprove);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        packet[12] = accept;
        packet[13] = 0;
        packet[14] = 0;
        WriteName(packet, 15, myName, 10);
        CopyField(packet, 26, client, 4, 8);
        CopyField(packet, 34, client, 12, 2);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(40, 4), level);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(44, 4), 0);
        packet[48] = charClass;
        packet[49] = charClass;
        packet[50] = 0;
        packet[51] = 0;
        return packet;
    }

    /// <summary>
    /// 0xEF/06 → <c>C1 14 A4 06</c>（20B，`sub_140265560`）。
    /// <para>EXDS 读点：Flag <c>byte@4</c>、Name <c>@5</c>(11B)、<c>u32@12</c>、<c>u32@16</c>。</para>
    /// <para>原版：[4]=客户端 <c>[4]</c>（1=退出等待队列 / 0=解散）；[5..12]=自己名 8B；
    /// [13..14]=名尾；<c>[15]</c> 结构性未初始化 ⇒ 0；[16..19]=会话号。</para>
    /// </summary>
    public static byte[] BuildPartyCancel(ushort number, string myName, ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(20, HeadParty, PartyCancel);
        packet[4] = Field(client, 4);
        WriteName(packet, 5, myName, 10);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), number);
        return packet;
    }

    /// <summary>
    /// 队长移交 → <c>C1 18 A4 07</c>（24B）。
    /// <para>原版 <c>sub_140266130</c> 的24B栈帧：成员名 <c>@4</c>(10B)；调用方 dword <c>@16</c>；
    /// 调用方 byte <c>@20</c>。<c>@20</c> 不是会话号：EXDS 的 <c>sub_14000FF30</c> 把它作为状态参数，
    /// 且会将 11 归一成 1。</para>
    /// <para>原版发送器为 <c>sub_140266130</c>（24B），由 <c>sub_140265560</c> 的 0xEF/06 解散分支调用；
    /// 本版额外在本地队伍 roster 换队长/队长离队事件使用同一份已核字段契约。事件挂接见
    /// <c>GameServerHost.EXDataServer.cs</c> 的 <c>SendExPartyRosterRefresh</c>。</para>
    /// </summary>
    public static byte[] BuildPartyChangeLeader(uint echo, string memberName, byte mode = 0)
    {
        byte[] packet = C1(24, HeadParty, PartyChangeLeader);
        WriteName(packet, 4, memberName, 10);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), echo);
        packet[20] = mode;
        return packet;
    }

    /// <summary>
    /// 快照重播请求 → <c>C1 18 A4 11</c>（24B）。
    /// <para>EXDS 读点（`HandlePartySnapshotRequestAsync`）：Name <c>@4</c>（`ReadRawName` 取到 NUL）。
    /// 应答 = 每人在线槽各收一份 216B <c>C2 00 D8 A4 11</c>。</para>
    /// <para>◇ 原版 GS 侧无独立发送器（快照由 EXDS 在 0x60 连接/审批时主动广播）；触发器 = GS 本地 roster 变化。</para>
    /// </summary>
    public static byte[] BuildPartySnapshotRequest(string name)
    {
        byte[] packet = C1(24, HeadParty, PartySnapshot);
        WriteName(packet, 4, name, NameSlot);
        return packet;
    }

    /// <summary>
    /// 成员状态同步 → <c>C1 94 A4 12</c>（148B，dispatcher:247-312）。
    /// <para>EXDS 语义：以 <c>u32@8</c> 当队伍序列号找队（`Serial == userIndex`），
    /// 命中则把请求 <c>[8..151]</c> 原样抄进应答 <c>[12..]</c> 并把 <c>[4]</c>=成员状态、<c>[8]</c>=队伍号回填，
    /// 然后给队内每个在线槽各发一份。</para>
    /// <para>◇ 本层填法：<c>[8..11]</c>=队伍序列号；<c>[12..]</c>=最近一次收到的 216B 快照的成员区
    /// （<c>[36..147]</c>，即 5×36B 块的前 112B）—— 这样 EXDS 的回抄对客户端有意义；不足补 0。
    /// 原版 GS 侧无独立发送器，触发器 = GS 本地 roster 变化。</para>
    /// </summary>
    public static byte[] BuildPartySync(uint partySerial, ReadOnlySpan<byte> snapshot)
    {
        if (snapshot.Length != 216)
            throw new ArgumentException("Party sync requires a complete EXDS member snapshot.", nameof(snapshot));
        byte[] packet = C1(148, HeadParty, PartySync);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), partySerial);
        if (snapshot.Length >= 36)
        {
            int copy = Math.Min(136, snapshot.Length - 36);
            snapshot.Slice(36, copy).CopyTo(packet.AsSpan(8));
        }

        return packet;
    }

    /// <summary>
    /// 0xEF/07 → <c>C1 20 A4 13</c>（32B，`sub_140265600`）。
    /// <para>EXDS 读点：Target <c>@8</c>(11B)、Name <c>@19</c>(11B)、Echo <c>u16@27</c>。</para>
    /// <para>原版：[4..7]=会话号；[8..18]=自己名（11B）；[19..29]=客户端给的目标名（11B）；
    /// <c>[30][31]</c> 结构性未初始化 ⇒ 0。</para>
    /// </summary>
    public static byte[] BuildPartyMemberOffline(ushort number, string myName, ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(32, HeadParty, PartyMemberOffline);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        WriteName(packet, 8, myName, NameSlot);
        CopyField(packet, 19, client, 4, 10);
        return packet;
    }

    /// <summary>
    /// 招募信息查询 → <c>C1 18 A4 15</c>（24B）。
    /// <para>EXDS 读点（`ParsePartyRecruit`）：Name <c>@4</c>(11B)、Echo <c>u32@16</c>。</para>
    /// <para>◇ 原版 GS 侧无独立发送器；触发器见 host 的 <c>SendExPartyRecruit</c>（0xEF/01 的「按名搜索」支 +
    /// 本地 roster 刷新）。</para>
    /// </summary>
    public static byte[] BuildPartyRecruit(string name, uint echo)
    {
        byte[] packet = C1(24, HeadParty, PartyRecruit);
        WriteName(packet, 4, name, NameSlot);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), echo);
        return packet;
    }

    /// <summary>
    /// 0xEF/25 → <c>C1 34 A4 16</c>（52B，`sub_140265C50`）。
    /// <para>EXDS 读点（`HandlePartyInviteFriendAsync`）：leader <c>@4</c>、friend <c>@36</c>、
    /// 推送旗 <c>byte@36</c>、<c>u32@40/@44/@48</c>。</para>
    /// <para>原版：[4..11]=客户端 <c>[4..11]</c>（被邀好友名 8B）；[12..13]=客户端 <c>[12..13]</c>；
    /// [15..22]=自己名；[23..24]=名尾；[28..31]=会话号；[32..35]=<c>sess+72</c>；[36]=<c>sess+2376</c>；
    /// [40..43]=-1；[44..45]/[48..49]=等待队列表两个字。</para>
    /// <para>◇ <b>不一致点 ②</b>：EXDS 以 <c>@4</c> 当**队长**、<c>@36</c> 当**好友**；原版 GS 恰好相反
    /// （@4 好友、@15 自己）。本层按 EXDS 取齐：<c>@4</c> 自己（11B）、<c>@15</c> 自己（原版位，保留兼容）、
    /// <c>@36</c> 好友（11B）。两侧核对后可收单处。</para>
    /// </summary>
    public static byte[] BuildPartyInviteFriend(string leaderName, string friendName, uint sessionWord43)
    {
        byte[] packet = C1(52, HeadParty, PartyInviteFriend);
        WriteName(packet, 4, leaderName, NameSlot);
        WriteName(packet, 15, leaderName, 10);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(28, 4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), sessionWord43);
        // ⚠ [36..46] 是好友名（EXDS 的路由键），因此原版写在 [36]（推送旗）与 [40..43]（-1）的
        // 那几个字节**在本版让位**：名字完整性优先 —— 它们落到 EXDS 侧的
        // `BuildPartyInviteFriendPush` 三个 value 里，本仓的消费面不读这三域。
        WriteName(packet, 36, friendName, NameSlot);
        for (int i = 47; i < 52; i++) { packet[i] = 0; }
        return packet;
    }

    /// <summary>
    /// 好友信息回填 → <c>C1 2C A4 17</c>（<b>44B</b>，`sub_140267890`）。
    /// <para>EXDS 读点（`ParsePartyFriendInfo`）：Echo <c>u16@12</c>、LeaderName <c>@15</c>(10B)、
    /// Flag16 <c>byte@36</c>。flag≠0 ⇒ 只回 12B <c>C1 0C A4 17</c>；flag=0 ⇒ 走
    /// `WZ_InsertWaitPartyMatching` 并借用 0xA4/04 与 0xA4/03 两帧作答。</para>
    /// <para>原版逐字节（`sub_140267890`，唯一调用者 = 组队匹配路由 <c>sub_14020A020</c> 的 <c>case 0x16</c>）：
    /// <c>[4..14]</c>=入站帧 <c>[4..14]</c>（11B 整块）；<c>[15..25]</c>=入站帧 <c>[15..25]</c>（11B 整块）；
    /// <c>[28..31]</c>=会话号（<c>*(DWORD*)sess</c>）；<c>[32..35]</c>=<c>sess+72</c>；
    /// <c>[36]</c>=flag（1 = 拒绝支 LABEL_23，0 = 走回填）；<c>[37]</c>=<c>sess+1077</c> 的位重排（状态字节）；
    /// <c>[40..43]</c>=<c>sess+1924 + (int16)sess+184</c>（等级）。长度由 <c>BYTE1(头 dword)=0x2C</c> 自取。</para>
    /// <para>◇ <c>sess+1077</c> 状态字节没有生产来源（本版仍写 0）。四道 flag 门对应的字段
    /// <c>sess+2376</c>/<c>+1368</c>/<c>+2140</c>/<c>+344</c> 均已登记在 GameObjectProperties，
    /// 但当前缺少角色登录数据来源/GS 会话镜像，不能仅凭偏移表推断运行值；flag 由调用方按可得判据给出
    /// （见 host 的 <c>HandleExInviteFriendPush</c>）。等级输出按 <c>MasterLevel+Level</c>。</para>
    /// 旧版写成 40B <c>C1 28 A4 17</c> 是**长度错**（原版 0x2C），已按伪码订正。</para>
    /// </summary>
    public static byte[] BuildPartyFriendInfo(ushort number, ReadOnlySpan<byte> push, byte flag, uint sessionWord72,
        int level)
    {
        byte[] packet = C1(44, HeadParty, PartyFriendInfo);
        CopyField(packet, 4, push, 4, 11);
        CopyField(packet, 15, push, 15, 11);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(28, 4), number);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(32, 4), sessionWord72);
        packet[36] = flag;
        packet[37] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(40, 4), level);
        return packet;
    }

    /// <summary>
    /// 0xEF/26 → <c>C1 2C A4 18</c>（44B，`sub_140265E50`）。
    /// <para>EXDS 读点（`HandlePartyCharacterForwardAsync`）：目标名 <c>@12</c>（`ReadRawName`）；
    /// 应答 = 原样搬运 <c>[12..40]</c> 的 44B <c>C1 2C A4 18</c> 给目标所在 GS。</para>
    /// <para>原版：[4..7]=会话号；[8..11]=客户端 <c>[4..7]</c>；[12..19]=客户端 <c>[8..15]</c>（目标名）；
    /// [20..21]=客户端 <c>[16..17]</c>；[23..30]=自己名；[31..32]=名尾；[36..39]=等级；[40]=职业；
    /// 前置门：客户端 <c>[8..]</c> 的名字长度 ≥3。<c>[22][33..35][41..43]</c> 结构性未初始化 ⇒ 0。</para>
    /// </summary>
    public static byte[] BuildPartyCharacterForward(ushort number, string myName, int level, byte charClass,
        ReadOnlySpan<byte> client)
    {
        byte[] packet = C1(44, HeadParty, PartyCharacterForward);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), number);
        CopyField(packet, 8, client, 4, 4);
        CopyField(packet, 12, client, 8, 8);
        CopyField(packet, 20, client, 16, 2);
        WriteName(packet, 23, myName, 10);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(36, 4), level);
        packet[40] = charClass;
        return packet;
    }

    /// <summary>20A020 case 18 → 265F80: reply upstream with a 52B A4/05 approval.</summary>
    public static byte[] BuildPartyCharacterReply(ushort number, int level, byte charClass,
        bool helperOn, ReadOnlySpan<byte> forwarded)
    {
        if (forwarded.Length != 44) throw new ArgumentException("Expected 44B A4/18.", nameof(forwarded));
        byte[] packet = C1(52, HeadParty, 5);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), number);
        packet[12] = forwarded[8]; packet[13] = 1;
        forwarded.Slice(12, 10).CopyTo(packet.AsSpan(15));
        forwarded.Slice(23, 10).CopyTo(packet.AsSpan(26));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(40), level);
        forwarded.Slice(36, 4).CopyTo(packet.AsSpan(44));
        packet[48] = charClass; packet[49] = forwarded[40];
        packet[50] = helperOn ? (byte)1 : (byte)0;
        return packet;
    }

    // ==================================================================
    // 0x7C 上行 —— 客户端帧的 C1→C2 换头（长度不变）
    // ==================================================================

    /// <summary>
    /// 客户端 <c>0x7C</c> 帧 → EXDS 上行帧。
    /// <para><b>C1 → C2 是「换信封」不是「改三个字节」</b>：C1 用 1B 长度、C2 用 2B 长度，
    /// 所以整帧要**右移 1 字节**——子码 <c>[3]</c>（C1 形）搬到 <c>[4]</c>（C2 形）、载荷 <c>[4..]</c> 搬到 <c>[5..]</c>，
    /// 输出长度 = 输入长度 + 1。这与 EXDS `ExProtocol.Shop` 的读点（`SubHeadOffset(0xC2)=4`、
    /// `Account@5` / `Name@16` / `i64@32` / `Record@76` …）逐字节对齐。</para>
    /// <para>⚠ 2026-10-26 订正：旧实现只把 <c>[0..3]</c> 就地改成 <c>C2 hi lo 7C</c>，既没搬子码也没加长度字节
    /// ⇒ 子码被丢、EXDS 把 `payload[0]` 当子码读，且子码白名单校验的是 `payload[0]`（几乎恒不在集合内）
    /// ⇒ **0x7C 全族在线上恒被拒**（G4 里 7 个子码"有发送器但发不出去"的真因）。</para>
    /// <para>长度 &gt; 0xFFFE 或子码不在 EXDS 入站 7 支内 ⇒ 返回 false（调用方记账不回帧）。</para>
    /// </summary>
    public static bool TryWrapShopForExDataServer(ReadOnlySpan<byte> client, out byte[] upstream)
    {
        upstream = [];
        if (client.Length < 5 || client[0] != 0xC1 || client[2] != ClientShopHead) { return false; }
        byte sub = client[3];
        if (sub is not (ShopRegister or ShopDeleteItem or ShopProfile or ShopBuy or ShopSettle
            or ShopSlotRelease or ShopBroadcast)) { return false; }
        if (client.Length + 1 > ushort.MaxValue) { return false; }

        byte[] packet = new byte[client.Length + 1];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)packet.Length);
        packet[3] = HeadShop;
        packet[4] = sub;
        client[4..].CopyTo(packet.AsSpan(5));
        upstream = packet;
        return true;
    }

    // ==================================================================
    // 0x17 上行 —— 队伍状态位 / 跨服交接
    // ==================================================================

    /// <summary>
    /// 队伍状态位 → <c>C1 14 17 00</c>（20B，FC0:118-136）。
    /// <para>EXDS 读点：Name <c>@6</c>(10B)、Flag <c>byte@17</c>。队长本人在队内 ⇒ EXDS 什么都不做（原版门）。</para>
    /// </summary>
    public static byte[] BuildHandoverState(string name, byte flag)
    {
        byte[] packet = C1(20, HeadHandover, HandoverState);
        WriteName(packet, 6, name, 10);
        packet[17] = flag;
        return packet;
    }

    /// <summary>
    /// 跨服交接 → <c>C1 14 17 01</c>（20B，`sub_14000DB40`）。
    /// <para>EXDS 读点：Echo <c>u16@4</c>、Name <c>@6</c>(10B)、自己槽 <c>byte@17</c>、目标槽 <c>byte@18</c>
    /// （两槽都必须 &lt;5 且占用+在线）。</para>
    /// <para>应答 14B <c>C1 0E 17 01</c>：<c>[4]</c>=判定（0 无队 / 1 同服 / 2 已转发）。</para>
    /// </summary>
    public static byte[] BuildHandoverRequest(ushort echo, string name, byte fromSlot, byte toSlot)
    {
        byte[] packet = C1(20, HeadHandover, HandoverRequest);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), echo);
        WriteName(packet, 6, name, 10);
        packet[17] = fromSlot;
        packet[18] = toSlot;
        return packet;
    }

    // ==================================================================
    // 0xBF 上行 —— MuHelperPlus
    // ==================================================================

    /// <summary>
    /// helper 直接注册 → <c>C1 20 BF 00</c>（32B，`sub_140259460`）。
    /// <para>EXDS 读点（`ParseMuHelperRegister`）：Echo <c>u32@4</c>、Name <c>@19</c>(10B)。
    /// 应答 12B <c>C1 0C BF 00</c>，<c>[8]</c>=判定（1 接受 / 0 拒）。</para>
    /// <para>原版逐字节：<c>[4..7]</c>=会话号；<c>[8..18]</c>=<b>会话</b>名（<c>sess+142</c> 的 8B + <c>sess+149</c> 的 4B）；
    /// <c>[19..29]</c>=<b>客户端</b>帧 <c>[4..14]</c> 的名字（`v13` 整块 11B 搬运）。
    /// EXDS 只读 <c>@19</c> ⇒ 名字取客户端那一份，<c>[8..18]</c> 仅为对端诊断位。</para>
    /// </summary>
    public static byte[] BuildMuHelperRegister(uint echo, string sessionName, string? registerName = null)
    {
        byte[] packet = C1(32, HeadHelper, HelperRegister);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        WriteName(packet, 8, sessionName, NameSlot);
        WriteName(packet, 19, registerName ?? sessionName, 11);
        return packet;
    }

    /// <summary>
    /// helper 族的两条拒帧：<c>C1 05 BF 83 00</c>（5B）。
    /// <para>原版常量 <c>0x83BF05C1</c>（`sub_140259460` 的 <c>v9</c> 与 `sub_1402596B0` 的 <c>v12</c> 是<b>同一个</b>
    /// 十进制字面量 <c>-2084633151</c>）⇒ <b>0xBF/84 的失败也回 0x83</b>，这是原版行为，不是笔误；
    /// 照发（客户端按「注册失败」处理）。</para>
    /// </summary>
    public static byte[] BuildMuHelperReject()
    {
        byte[] packet = new byte[5];
        packet[0] = 0xC1;
        packet[1] = 5;
        packet[2] = HeadHelper;
        packet[3] = ClientHelperRegister;
        packet[4] = 0;
        return packet;
    }

    /// <summary>
    /// CG <c>0xBF/84</c>（<c>CGMuHelperPlusStatusInfoRecv</c>）的解析（`sub_1402596B0`）：
    /// <c>[4..7]</c> 开关 dword（<c>== 1</c> 为开）、<c>[8]</c> 等级字节、
    /// 四个 11B 助手名块 <c>@9 / @20 / @31 / @42</c>（每块 <c>strlen &gt;= 3</c> 才写）。
    /// </summary>
    public static bool TryParseMuHelperStatus(ReadOnlySpan<byte> client, out byte toggle, out byte level,
        out byte[] block)
    {
        toggle = 0;
        level = 0;
        block = new byte[44];
        if (client.Length < 8) { return false; }
        bool on = BinaryPrimitives.ReadInt32LittleEndian(client.Slice(4, 4)) == 1;
        toggle = on ? (byte)1 : (byte)0;
        if (!on) { return true; }
        level = client[8];
        for (int i = 0; i < 4; i++)
        {
            int offset = 9 + 11 * i;
            if (offset >= client.Length) { break; }
            string name = GameProtocol.ReadFixedString(client.Slice(offset, Math.Min(11, client.Length - offset)));
            if (name.Length >= 3) { GameProtocol.WriteFixedString(block.AsSpan(11 * i, 11), name); }
        }

        return true;
    }

    /// <summary>
    /// helper 同步 → <c>C1 44 BF 01</c>（68B）。
    /// <para>EXDS 读点（`ParseMuHelperSync`）：Echo <c>u32@4</c>、Name <c>@8</c>(10B)、开关 <c>byte@19</c>、
    /// 等级 <c>u32@20</c>、四名字块 44B <c>@24</c>（每 11B 一个，空名/短名跳过）。
    /// 应答 56B <c>C1 38 BF 01</c>，<c>[8]</c>=判定（0 已存 / 1 无队 / 2 助手的队伍不同）。</para>
    /// </summary>
    public static byte[] BuildMuHelperSync(uint echo, string name, byte toggle, uint level, ReadOnlySpan<byte> block)
    {
        byte[] packet = C1(68, HeadHelper, HelperSync);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), echo);
        WriteName(packet, 8, name, 10);
        packet[19] = toggle;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(20, 4), level);
        CopyField(packet, 24, block, 0, Math.Min(44, block.Length));
        return packet;
    }

    // ==================================================================
    // 客户端下行帧（head 0xEF）
    // ==================================================================

    /// <summary>
    /// 原版 0xEF 族最小应答：<c>C1 08 EF &lt;sub&gt; &lt;i32&gt;</c>（`sub_14048E280(..., 8)`）。
    /// <para>值域（全部来自伪码）：0xEF/00 → -2 已在队列 / -3 槽被占；0xEF/02 → -4 已在队列 / -6 无空队。</para>
    /// </summary>
    public static byte[] BuildPartyAck(byte sub, int result)
    {
        byte[] packet = C1(8, ClientPartyHead, sub);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4, 4), result);
        return packet;
    }

    /// <summary>0xEF/02 的长应答：<c>C1 40 EF 02 &lt;i32&gt;</c>（64B，`140265170`）。</summary>
    public static byte[] BuildPartyJoinAck(int result)
    {
        byte[] packet = C1(64, ClientPartyHead, PartyJoin);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4, 4), result);
        return packet;
    }

    /// <summary>0xEF/07 的 6B 应答：<c>C1 06 EF 07 &lt;u16&gt;</c>（`140265600` LABEL_71）。</summary>
    public static byte[] BuildPartyOfflineAck(ushort flag = 0)
    {
        byte[] packet = C1(6, ClientPartyHead, 0x07);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), flag);
        return packet;
    }

    // ==================================================================
    // 入站（EXDS → GS）
    // ==================================================================

    internal sealed record Reply(byte Head, byte Sub, int? Session, string? RouteName, byte[] Raw,
        IReadOnlyList<byte[]> ClientFrames);

    /// <summary>
    /// EXDS 裸回帧解析。帧长表 = EXDS 侧 `ExProtocol.Build*Answer` 的定长常量（逐条亲验）。
    /// <para>路由：0x17/0xBF/0xA4/0x7C 各自有自己的归属域 —— 0xA4 走会话号，0xA4/0x16 走目标会话号，
    /// 0xA4/0x18 与 0x7C 族走**名字**（EXDS 的推送不带会话号）。</para>
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> raw, out Reply? reply)
    {
        reply = null;
        if (!UpstreamReplyProtocol.TryReadHeader(raw, out var header)
            || header.Marker is not (0xC1 or 0xC2) || header.SubHead is not byte sub) { return false; }
        int expected = (header.Head, sub) switch
        {
            (0x17, 1) => 14,
            (0xBF, 0) => 12, (0xBF, 1) => 56,
            (0xA4, 0 or 0x17) => 12, (0xA4, 1) => 768,
            (0xA4, 2 or 3 or 0x15) => 68, (0xA4, 4) => 220,
            (0xA4, 5 or 0x18) => 44, (0xA4, 6) => 16,
            (0xA4, 7 or 0x13 or 0x14) => 20, (0xA4, 8) => 8,
            (0xA4, 0x11) => 216, (0xA4, 0x12) => 148, (0xA4, 0x16) => 48,
            (0x7C, 0) => 216, (0x7C, 1) => 48, (0x7C, 2) => 40,
            (0x7C, 4) => 32, (0x7C, 5) => 120, (0x7C, 6) => 864,
            (0x7C, 0x10) => 20, (0x7C, 0x50) => 72,
            (0x7C, 0x20) => -1,
            _ => 0,
        };
        if (expected == 0 || expected > 0 && raw.Length != expected) { return false; }
        if (expected == -1)
        {
            if (raw.Length < 68) { return false; }
            int count = I32(raw, 64);
            if (count < 0 || count > 20 || raw.Length != 68 + 800 * count || raw[5] != 1 && count != 0) { return false; }
        }
        int? session = header.Head switch
        {
            0x17 => U16(raw, 6), 0xBF => I32(raw, 4),
            0xA4 => sub switch
            {
                1 or 4 or 6 => I32(raw, 8), 5 => I32(raw, raw[17] == 0 ? 8 : 12),
                7 => I32(raw, raw[16] == 0 ? 4 : 8), 0x11 => I32(raw, 28),
                0x16 => U16(raw, 16), 0x18 => I32(raw, 4), _ => I32(raw, 4),
            },
            0x7C => sub switch
            {
                0 or 4 => sub == 0 ? U16(raw, 24) : I32(raw, 24),
                1 => U16(raw, 36), 2 => I32(raw, 32), 5 => U16(raw, 36),
                6 => I32(raw, 36),
                // 0x50 is a GS-side GremoryCase notification. [8..11] is an
                // opaque echoed request value, not a client session id. The
                // frame itself carries no session identity, so GS must not guess one.
                0x50 => null, _ => null,
            },
            _ => null,
        };
        if (session is < 0 or >= 26000) { return false; }

        // 0xA4/0x18 与整个 0x7C 族按名字归户（EXDS 的推送没有会话号）。
        string? routeName = header.Head switch
        {
            0xA4 when sub == 0x18 => ReadName(raw, 12, 11),
            0x7C when sub == 0x50 => null,
            0x7C => ReadName(raw, sub == 0x20 ? 6 : 5, sub == 0x20 ? 10 : 11),
            _ => null,
        };

        List<byte[]> frames = [];
        if (header.Head == 0xA4)
        {
            switch (sub)
            {
                case 0: frames.Add(BuildPartyAck(PartyCreate, I32(raw, 8))); break;
                case 1:
                    int count = I32(raw, 12);
                    if (count < 0 || count > 6) { return false; }
                    byte[] list = C2(21 + 123 * count, ClientPartyHead, 1);
                    raw.Slice(12, 16).CopyTo(list.AsSpan(5));
                    raw.Slice(28, 123 * count).CopyTo(list.AsSpan(21));
                    frames.Add(list);
                    break;
                case 2:
                    byte[] join = C1(64, ClientPartyHead, 2);
                    raw.Slice(8, 56).CopyTo(join.AsSpan(4));
                    frames.Add(join);
                    break;
                case 3:
                    byte[] detail = C1(67, ClientPartyHead, 3);
                    raw.Slice(8, 4).CopyTo(detail.AsSpan(4));
                    BinaryPrimitives.WriteInt32LittleEndian(detail.AsSpan(8, 4), raw[12] + 1);
                    raw.Slice(13, 10).CopyTo(detail.AsSpan(12));
                    raw.Slice(24, 43).CopyTo(detail.AsSpan(23));
                    detail[66] = raw[67];
                    frames.Add(detail);
                    break;
                case 4:
                    int members = I32(raw, 12);
                    if (members < 0 || members > 10) { return false; }
                    byte[] memberList = C2(16 + 20 * members, ClientPartyHead, 4);
                    raw.Slice(12, 8).CopyTo(memberList.AsSpan(8));
                    raw.Slice(20, 20 * members).CopyTo(memberList.AsSpan(16));
                    frames.Add(memberList);
                    break;
                case 5:
                    if (raw[18] != 1)
                    {
                        // 266460: 24-byte EF/05. Two recipients are distinguished by [14].
                        byte[] approval = C1(24, ClientPartyHead, 5);
                        raw.Slice(19, 10).CopyTo(approval.AsSpan(4));
                        approval[15] = raw[16];
                        approval[16] = raw[17] == 0 ? (byte)0 : (byte)1;
                        raw.Slice(4, 4).CopyTo(approval.AsSpan(20));
                        frames.Add(approval);
                    }
                    break;
                case 0x12:
                    // 20A020:749-779: this is a 137B 0x00 client frame, not EF/12.
                    byte[] sync = new byte[137];
                    sync[0] = 0xC1; sync[1] = 137;
                    raw.Slice(136, 10).CopyTo(sync.AsSpan(3));
                    raw.Slice(12, 124).CopyTo(sync.AsSpan(13));
                    frames.Add(sync);
                    break;
                case 0x17:
                    if (raw[8] is 1 or 2)
                        frames.Add([0xC1, 4, 0x3C, raw[8] == 1 ? (byte)12 : (byte)2]);
                    break;
                case 6:
                    byte[] cancel = C1(12, ClientPartyHead, 6);
                    cancel[4] = raw[4];
                    raw.Slice(12, 4).CopyTo(cancel.AsSpan(8));
                    frames.Add(cancel);
                    break;
                case 8: frames.Add(C1(4, ClientPartyHead, 8)); break;
                case 0x13:
                    byte[] offline = C1(6, ClientPartyHead, 0x07);
                    offline[4] = raw[12];
                    offline[5] = raw[16];
                    frames.Add(offline);
                    break;
                case PartyMemberChange:
                    // 20A020:783-801: 16B C1 10 EF 10, type@4 + 11B name@5..15
                    // (immediate 284102849 = 0x10EF10C1).
                    byte[] changed = C1(16, ClientPartyHead, 0x10);
                    changed[4] = raw[8];
                    raw.Slice(9, 11).CopyTo(changed.AsSpan(5));
                    frames.Add(changed);
                    break;
                case 0x15:
                    byte[] recruit = C1(64, ClientPartyHead, 0x18);
                    BinaryPrimitives.WriteInt32LittleEndian(recruit.AsSpan(4, 4), raw[8]);
                    raw.Slice(12, 41).CopyTo(recruit.AsSpan(8));
                    raw.Slice(53, 5).CopyTo(recruit.AsSpan(49));
                    raw.Slice(58, 8).CopyTo(recruit.AsSpan(54));
                    frames.Add(recruit);
                    break;
            }
        }
        else if (header.Head == 0x17 && sub == HandoverRequest)
        {
            byte[] handover = C1(4, ClientPartyHead, 0x17);
            handover[3] = raw[4];
            frames.Add(handover);
        }
        else if (header.Head == 0xBF && sub == 1 && raw[8] != 0)
        {
            byte[] failure = C1(20, 0xBF, 0x80);
            failure[4] = 100;
            frames.Add(failure);
        }

        reply = new(header.Head, sub, session, routeName, raw.ToArray(), frames);
        return true;
    }

    /// <summary>EXDS 推送里带名字的那些：把 11B 槽读成串（NUL 截断）。</summary>
    private static string ReadName(ReadOnlySpan<byte> raw, int offset, int width)
    {
        if (offset >= raw.Length) { return string.Empty; }
        return GameProtocol.ReadFixedString(raw.Slice(offset, Math.Min(width, raw.Length - offset)));
    }

    // ---- 基础工具 ----

    private static int I32(ReadOnlySpan<byte> raw, int offset) => BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(offset, 4));
    private static ushort U16(ReadOnlySpan<byte> raw, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(offset, 2));

    /// <summary>读客户端帧的一个字节；越界按 0（EXDS 侧的「越界域读成 0」语义一致）。</summary>
    private static byte Field(ReadOnlySpan<byte> client, int offset) => offset < client.Length ? client[offset] : (byte)0;

    private static void CopyField(byte[] destination, int destinationOffset, ReadOnlySpan<byte> source, int sourceOffset,
        int length)
    {
        if (sourceOffset >= source.Length || length <= 0) { return; }
        int copy = Math.Min(length, source.Length - sourceOffset);
        if (destinationOffset + copy > destination.Length) { copy = destination.Length - destinationOffset; }
        if (copy > 0) { source.Slice(sourceOffset, copy).CopyTo(destination.AsSpan(destinationOffset)); }
    }

    /// <summary>写 10B/11B 名字槽：NUL 填充、超长截断（与 EXDS 的 `WriteFixedString` 同口径）。</summary>
    private static void WriteName(byte[] packet, int offset, string name, int width) =>
        GameProtocol.WriteFixedString(packet.AsSpan(offset, Math.Min(width, packet.Length - offset)), name);

    private static byte[] C1(int length, byte head, byte sub)
    {
        byte[] packet = new byte[length]; packet[0] = 0xC1; packet[1] = (byte)length; packet[2] = head; packet[3] = sub; return packet;
    }

    private static byte[] C2(int length, byte head, byte sub)
    {
        byte[] packet = new byte[length]; packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1, 2), (ushort)length);
        packet[3] = head; packet[4] = sub; return packet;
    }
}

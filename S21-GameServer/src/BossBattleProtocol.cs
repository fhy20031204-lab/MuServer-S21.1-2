using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ <b>CG 内码 <c>0x8B</c> / 子码 <c>08</c> —— BossBattle（BOSS 混战）入场腿</b>
/// （实现体 <c>sub_1401B4240</c>，168 行，一手底稿
/// <c>build/gs-gap-20261030/0x1401b4240.txt</c>）。
///
/// <para><b>归属复核</b>：分发器 <c>sub_1404162C0</c>（shard_016 键 <c>0x1404162c0</c>）
/// 第 803 行 <c>case 139LL:</c> → 第 804 行 <c>switch (p_n5057[3])</c> → 第 827-828 行
/// <c>case 8u: sub_1401B4240(n3_2, p_n5057, n0x658F)</c>。★ 首实参 <c>n3_2</c> 就是那张
/// 50 槽占用表本体（⇒ 实现体里裸出现的 <c>n3_2</c> 是形参，不是全局）。</para>
///
/// <para><b>wire 侧有两个源</b>：<c>Map[0x73] = Map[0x8B] = 0x8B</c> ⇒ 真客户端发 wire
/// <c>0x73</c> 或 <c>0x8B</c> 都落到内码 <c>0x8B</c>。</para>
///
/// <para><b>★ 回帧字节是从两条 64/32 位字面量反解的，不是排版出来的</b>：
/// <list type="bullet">
/// <item>拒绝/结果帧（8 B）：<c>v23 = -47052607;</c> 赋的是整条 64 位
/// = <c>C1 08 32 FD FF FF FF FF</c>，随后 <c>HIDWORD(v23) = code</c> 只改写 [4..7]，
/// 由 <c>sub_14048E280(…, n0x658F, &amp;v23, 8)</c> 发出 ⇒ <c>C1 08 32 FD ⟨i32 code⟩</c>。
/// ⇒ 它<b>不</b>是「把请求帧头原样回显」（<c>v23 = a2</c> 那一句在上一条赋值之前，已被整个盖掉，
/// 而且 a2 是包指针不是包内容）。</item>
/// <item>成功支的补发帧（6 B）：<c>LODWORD(v23) = 35784385</c> = <c>C1 06 22 02</c>，
/// <c>WORD2(v23) = 8</c> 写第 5..6 字节 = <c>08 00</c>，长度实参 6 ⇒ <c>C1 06 22 02 08 00</c>。
/// 尺寸字节 <c>0x06</c> 与实发 6 字节<b>相等</b>（早期台账把它记成 <c>0x0E</c> 并断言
/// 「尺寸与实发不等是要照抄的旧不致」—— 那是误读，已撤回）。</item>
/// </list>
/// 反解口径：<c>struct.pack("&lt;q", -47052607)</c> / <c>struct.pack("&lt;i", 35784385)</c>。</para>
///
/// <para><b>★ code 表（按实现体行号，九档）</b>：<c>−1</c> L40/L78（两支都不写 HIDWORD，
/// 字面量里的 <c>FF FF FF FF</c> 原样出门）· <c>−9</c> L75 无入场券 · <c>2</c> L83 活动实例门 ·
/// <c>−2</c> L92 等级上限 · <c>−6</c> L104 三把 Common 键 + <c>Level&lt;400</c> + ChangeUp ·
/// <c>−5</c> L109 满员 · <c>−4</c> L134/L145 已在场或表满 · <c>11</c> L153 进场登记失败 ·
/// <c>0</c> L158 成。⇒ 本类只<b>实装</b> <c>−1</c> 那一档（见 <see cref="IsInterfaceBusy"/>），
/// 其余八档的前置件未建模 ⇒ 停在计数里，不发任何猜测帧。</para>
/// </summary>
internal static class BossBattleProtocol
{
    /// <summary>CG 内码（分发器 <c>case 139LL</c>；wire 源 = <c>0x73</c> 与 <c>0x8B</c>）。</summary>
    public const byte CgBossBattle = 0x8B;

    /// <summary>子码：入场请求（<c>switch(帧[3]) → case 8u</c>）。</summary>
    public const byte SubEntryRequest = 0x08;

    /// <summary>结果帧的 GC 头/子码（一手：字面量低 4 字节 <c>C1 08 32 FD</c>）。</summary>
    public const byte GcHead = 0x32;
    public const byte GcSub = 0xFD;

    /// <summary>结果帧总长（字面量 <c>[1]</c> 的尺寸字节 = 8，且实发长度参数也是 8）。</summary>
    public const int EntryResultLength = 8;

    /// <summary>实现体对槽号的上限门：<c>n0x658F &lt;= 0x658F</c>（25999）。</summary>
    public const int EntryIndexBound = 0x6590;

    /// <summary>
    /// L40 那一支的判据 = <c>sub_1404B3950(obj)</c> 的<b>逐字照抄</b>（读 <c>obj+1164</c> u32）：
    /// <code>
    /// v1 = *(DWORD*)(obj + 1164);
    /// return ((v1 &amp; 3) == 1 && (v1 &amp; 0xFFC0) == 0x1C0)
    ///     || (v1 &amp; 0xFFC0) == 0x40
    ///     || (v1 &amp; 0xFFC0) == 0xC0
    ///     || (v1 &amp; 0xFFC0) == 0x440
    ///     || (v1 &amp; 0xFFC0) == 0x340
    ///     || (v1 &amp; 0xFFC0) == 0x180
    ///     || (v1 &amp; 0xFFC0) == 512;
    /// </code>
    /// <para>★ C 的 <c>&amp;&amp;</c> 只绑住<b>第一条</b>：掩码 0x1C0 那一档额外要求 <c>(v1&amp;3)==1</c>，
    /// 其余六档<b>只看掩码</b>。把七档并成「非零即拦」就是把判据读宽，值 2 落在 0x1C0 上原生<b>不</b>拦。</para>
    /// <para>⇒ 命中即回 <c>code = −1</c>（不写 HIDWORD，留字面量的 <c>FF FF FF FF</c>）。
    /// 这一支之所以能实装，是因为 <c>+1164</c> 在本仓<b>有写者</b>：交易五码按原版三段式写 type=1
    /// （<c>GameServerHost.Trade.cs</c>），落进 <c>session.InterfaceWord</c>
    /// （<c>GameObjectStorage</c> 的 [1164] 镜像）。</para>
    /// </summary>
    public static bool IsInterfaceBusy(uint stateWord)
    {
        uint masked = stateWord & 0xFFC0;
        return masked switch
        {
            0x1C0 => (stateWord & 3) == 1,
            0x40 or 0xC0 or 0x440 or 0x340 or 0x180 or 512 => true,
            _ => false,
        };
    }

    /// <summary>
    /// 结果帧 = <c>C1 08 32 FD ⟨i32 code LE⟩</c>。
    /// <para>code 用 <see cref="int"/> 直写（原生写的就是 <c>HIDWORD</c> 那 4 字节，负数就是补码），
    /// 不做任何「先化成正数再截断」的加工。</para>
    /// </summary>
    public static byte[] BuildEntryResult(int code)    {
        var frame = new byte[EntryResultLength];
        frame[0] = 0xC1;
        frame[1] = EntryResultLength;
        frame[2] = GcHead;
        frame[3] = GcSub;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), code);
        return frame;
    }

    /// <summary>
    /// L42-L52 那张「行数由 <c>obj+2000</c>(ExtInventory) 决定」的分档表，逐字来自实现体：
    /// <c>0→76 · 1→108 · 2→140 · 3→172 · 其余→204</c>（每行 <c>312</c> 字节，券 = 行内 <c>+6</c> u16 == 10349）。
    /// <para>本轮只用来把日志写成「原生本来要扫多少行」，<b>不</b>参与裁决（那条物品链本仓无承载）。</para>
    /// </summary>
    public static int TicketRowCount(int extInventory) => extInventory switch
    {
        0 => 76,
        1 => 108,
        2 => 140,
        3 => 172,
        _ => 204,
    };

    /// <summary>结果帧前 4 字节的字面量来源：<c>v23 = -47052607;</c>（Ghidra 显示为 64 位赋值）。</summary>
    public const long ResultFrameLiteral = -47052607;

    /// <summary>
    /// ★ 九档结果码 —— <b>按实现体的行序</b>命名（次序是判据的一部分，不可重排：
    /// 后面的门读的是前面门本该拦住的东西）。
    /// <c>-1</c> = <c>HIDWORD(v23)</c> 从未被改写时字面量自带的缺省值。
    /// </summary>
    public const int CodeSuccess = 0;
    /// <summary>L40 界面占用（<c>sub_1404B3950</c>）与 L78 无活动实例 —— <b>两支同码不同因</b>。</summary>
    public const int CodeNoInstance = -1;
    /// <summary>L75 前 N 行物品链里没有券 10349。</summary>
    public const int CodeNoTicket = -9;
    /// <summary>L83 实例自校验（授权门 44 之后的 <c>qword_148AAF1C0</c> / <c>qword_14329D040</c> 哨兵）。</summary>
    public const int CodeInstanceNotOpen = 2;
    /// <summary>L92 <c>sub_140209D60(…, 5)</c> 求出的档号 &gt; 等级+大师等级。</summary>
    public const int CodeTierUnreachable = -2;
    /// <summary>L104 三把 Common 键 + <c>Level&lt;400</c> + <c>ChangeUp</c> 段。</summary>
    public const int CodeLevelGate = -6;
    /// <summary>L109 已占数 ≥ <c>dword_1444D4E1C</c>（= <c>Event.dat</c> 槽 15947 <c>BossBattleMaxUser</c>）。</summary>
    public const int CodeFull = -5;
    /// <summary>L134/L145 已在场，或 50 槽表满。</summary>
    public const int CodeAlreadyRegistered = -4;
    /// <summary>L153 进场限次登记 <c>sub_1402FF750(&amp;byte_148AADB60, obj, 6)</c> 返回 0。</summary>
    public const int CodeEntryLimitFailed = 11;

    /// <summary>入场券的物品号（一手 L67：<c>*(_WORD*)(312 * i + *(QWORD*)(obj+1176) + 6) == 10349</c>）。</summary>
    public const int EntryTicketItemIndex = 10349;

    /// <summary>物品链上一行的字节数（一手 L66：<c>312LL * v12</c>）—— 与本仓 <see cref="ItemSlot.Size"/> 相等。</summary>
    public const int InventoryRowBytes = 312;

    /// <summary>
    /// L63-L77 的券扫描：沿 <c>obj+1176</c> 的物品链前 <paramref name="rows"/> 行，找行内 <c>+6</c>(u16) == 10349。
    /// <para>★ 这个映射是<strong>逐字对齐</strong>的，不是类比：本仓 <see cref="ItemSlot.Size"/> 就是 312，
    /// <see cref="ItemSlot.ItemIndex"/> 就是行内 <c>+6</c> 的 u16（空槽 = 0xFFFF），
    /// 而 <see cref="TicketRowCount"/> 的 76/108/140/172/204 与 <c>InventoryGrid.RowLimitForSlot</c> 的
    /// 槽域边界完全同一组数 ⇒ 本仓的槽号下标与原生那条链的下标同构。</para>
    /// <para>⚠ 链为 <c>null</c>（本仓未装载背包）按「空链」处理：原生扫一条空链也是扫不到 ⇒ <b>这是 fail-closed 的同形</b>，
    /// 不是猜测。</para>
    /// </summary>
    public static bool HasEntryTicket(ItemSlot[]? inventory, int rows)
    {
        if (inventory is null || rows <= 0)
        {
            return false;
        }

        int limit = Math.Min(rows, inventory.Length);
        for (int i = 0; i < limit; i++)
        {
            if (inventory[i] is { } slot && slot.ItemIndex == EntryTicketItemIndex)
            {
                return true;
            }
        }

        return false;
    }

    // ================================================================
    //  ★ 观测计数（与技能族同一口径：每条码「恰好落在一个出口」是台架的判据）
    // ================================================================

    /// <summary>0x8B/08 入场请求帧被解析的次数。</summary>
    public static int EntryFramesParsed { get; internal set; }

    /// <summary>总开关（Event.dat 槽 15945 <c>BossBattleEventSwitch</c>）判关 ⇒ 原生整个不做事的次数。</summary>
    public static int SwitchOffSilences { get; internal set; }

    /// <summary>前缀门（槽号/像别/类型/关闭中/换服中）拒 ⇒ 原生裸 return 的次数。</summary>
    public static int PrefixRejected { get; internal set; }

    /// <summary><c>sub_1404B3950</c> 命中 ⇒ 真发 <c>−1</c> 帧的次数。</summary>
    public static int InterfaceBusyReplies { get; internal set; }

    /// <summary>L63-L77 券扫描扫不到 ⇒ 真发 <c>−9</c> 帧的次数。</summary>
    public static int NoTicketReplies { get; internal set; }

    /// <summary>
    /// ★ L78 <c>dword_144CEFFB0 == 0</c>（无活动实例）⇒ 真发 <c>−1</c> 帧的次数。
    /// <para>这一条是 2026-11-02 R172 补的：此前本仓在这一支<b>一帧不发</b>，而原生发
    /// <c>C1 08 32 FD FF FF FF FF</c> ⇒ 那是「静默」与「拒绝」两种对外行为之差，不是风格之差。</para>
    /// </summary>
    public static int NoInstanceReplies { get; internal set; }

    /// <summary>券扫描真跑过的次数（扫的是前 N 行；N 由 <c>ExtInventory</c> 决定）。</summary>
    public static int TicketScans { get; internal set; }

    /// <summary>过了 L78 之后停在未取证件（L83 授权门及其后各档）上的次数。</summary>
    public static int StalledOnModel { get; internal set; }

    /// <summary>解析失败（帧太短摸不到子码，或子码不是 08）的次数。</summary>
    public static int ParseFailures { get; internal set; }

    public static void ResetCounters()
    {
        EntryFramesParsed = 0;
        SwitchOffSilences = 0;
        PrefixRejected = 0;
        InterfaceBusyReplies = 0;
        NoTicketReplies = 0;
        NoInstanceReplies = 0;
        TicketScans = 0;
        StalledOnModel = 0;
        ParseFailures = 0;
    }
}

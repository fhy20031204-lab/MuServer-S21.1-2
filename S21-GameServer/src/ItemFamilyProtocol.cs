using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// Slice-4 物品族（Module #11）—— **7 个 CG 一级码 + 1 个码族子码** 的帧层。
///
/// <para><b>权威表</b>（双源吻合，2026-09-18）：</para>
/// <code>
/// 码   名字                     handler          case
/// 0x22 CGItemGetRecv  拾取      sub_140395E60    case 34LL
/// 0x23 CGItemDropRecv 丢弃      sub_140396E60    case 35LL
/// 0x24 CGItemMoveRecv 移动      sub_140397580    case 36LL
/// 0x26 CGItemUseRecv  使用      sub_1403995A0    case 38LL
/// 0x32 CGItemBuyRecv  购买      sub_14039A780    case 50LL
/// 0x33 CGItemSellRecv 出售      sub_14039B160    case 51LL
/// 0x34 CGItemRepairRecv 修理    sub_14039B930    case 52LL
/// —— 另有「开箱」= 码族 0xD0 的二级子码 0xF2（帧[3]），非一级码；见 CgItemFamilyD0
/// </code>
/// 全部 handler 挂同一对象 <c>off_142C43B80</c>（物品管理器）。
///
/// <para><b>回帧常量 —— 一手证据</b>（<c>.ida-mcp/_gs_item_reply_frames.py</c> 严格配对扫描
/// <c>ida_pseudo/GameServer_pseudo/shard_015.json</c>；
/// 完整底稿见 <c>docs/物品族回帧常量_2026-09-18.md</c>）：
/// <b>8 条回帧共 10 处「常量 + 发送」配对，帧长字段 <c>[1]</c> 与实发长度 100% 一致。</b></para>
///
/// <para>⚠ <b>本类订正了上游底稿三处誊写错误</b>：</para>
/// <list type="number">
/// <item>Drop 回帧 <c>0x00CB05C1</c>（<c>C1 05 CB xx</c>）曾被写成 <c>0x00CB0AC1</c>（<c>C1 0A CB xx</c>），
/// 并据此得出「帧长字段 0x0A=10 ≠ 实发 5」的假结论 —— 实际**自洽**。</item>
/// <item>Use 受理帧 <c>0xFD3718C1</c>（<c>C1 18 37 FD</c>，24B）曾被写成 <c>0xFD380CC1</c>（<c>C1 0C 38 FD</c>）。</item>
/// <item>Get 拒绝帧 <c>0xFF9516C3</c>（<c>C3 16 95 FF</c>，22B）曾被写成 <c>0xFF9512C3</c>（<c>C3 12 95 FF</c>）。</item>
/// </list>
/// <para>⇒ 上游底稿「帧长字段与实发长度**系统性不一致**」一节**不成立**，该节已加订正横幅。
/// 三条错误同型：dword 常量的**中间两字节互换**。</para>
///
/// <para><b>守卫分层（0x23 Drop 一手伪码，0x22 Get 同构）</b> —— 两层行为**不同**，实装必须分开：</para>
/// <list type="bullet">
/// <item><b>五重门</b>（会话号边界 → <c>+24==3</c> → <c>+0x80 ∈ {1,6}</c> → <c>+30 ≤ 0</c> → <c>+3432==0</c>）
/// 失败 ⇒ <b>裸 <c>return 0</c>，不发任何帧</b>。对应 <see cref="ClientSession.CanActInGame"/>。</item>
/// <item><b>业务层拒绝</b> ⇒ 一律 <c>goto LABEL_19 → LABEL_20</c>：<b>先发拒绝帧再 <c>return 0</c></b>。</item>
/// </list>
///
/// <para><b>本重写版的实装边界（诚实登记）</b>：物品族的<b>帧层 + 守卫层</b>已按一手证据实装；
/// 背包账本（<c>sess+1176</c>，239 槽 × 312B）也已于 2026-09-18 装载
/// （<see cref="InventoryLedger"/>，在选角回程里填）。**缺的不再是建模能力，而是各码成功路径的判据接线**：</para>
/// <list type="bullet">
/// <item><b>0x26 Use</b>：守卫过即回 24B 受理帧，随后只走 <see cref="CustomJewelTable"/> 的宝石
/// 兜底链（该链已读写账本）；其余二级分支 ⇒ 走原版的
/// 「<b>通用失败 = 静默 return</b>」路径。**与原版行为等价，零伪造**。</item>
/// <item><b>0x22 Get</b>：入包判据未接上 ⇒ 按原版「<c>InventoryInsertItem failed (inventory full)</c>」
/// 回同一 22B 帧 —— 帧字节忠实，语义映射到「无法入包」。</item>
/// <item><b>0x23 Drop</b>：槽占用检查 <c>sub_1404AED80</c> 未接上账本 ⇒ 回 <c>C1 05 CB 00 ⟨槽⟩</c>。</item>
/// </list>
/// <para>⇒ 三条都是「帧忠实、语义落到拒绝分支」，**不伪造成功**。</para>
/// </summary>
internal static class ItemFamilyProtocol
{
    // ================================================================
    //  CG 一级码（帧[2]）
    // ================================================================

    public const byte CgItemGet = 0x22;
    public const byte CgItemDrop = 0x23;
    public const byte CgItemMove = 0x24;
    public const byte CgItemUse = 0x26;
    public const byte CgItemBuy = 0x32;
    public const byte CgItemSell = 0x33;
    public const byte CgItemRepair = 0x34;

    /// <summary>
    /// ★★ 2026-09-18 订正：<b>物品族的第 8 个成员不是一级码 <c>0xF2</c></b>，
    /// 而是**码族 <c>0xD0</c> 的二级子码 <c>0xF2</c>**（<c>帧[3] == 0xF2</c>）。
    ///
    /// <para>一手反汇编（<c>sub_1404162C0</c> 的 <c>case 208LL</c>）：</para>
    /// <code>
    /// case 208LL:                      // 一级码 = 0xD0 = 208
    ///   switch ( p_n5057[3] )          // 二级判别字节 = 帧[3]
    ///   {
    ///     case 0xF2u:
    ///       sub_14039BCD0(&amp;n6784_, p_n5057, n0x658F);   // ← OpenBox handler
    /// </code>
    /// <para>Module11 底稿把「二级判别字节 <c>0xF2</c>」当成了第 8 个**一级码** ——
    /// 与项目自己记录的「帧[3] = 二级判别字节，仅 11 个码族使用」法则相矛盾。
    /// 佐证：CG 分发器的 136 个一级码里**没有 242</b>，但 **<c>0xD0</c> 在**。</para>
    /// </summary>
    public const byte CgItemFamilyD0 = 0xD0;

    /// <summary><c>0xD0</c> 码族的二级子码：开箱（<c>帧[3] == 0xF2</c> → <c>sub_14039BCD0</c>）。</summary>
    public const byte SubOpenBox = 0xF2;

    /// <summary>帧[2] 是否为 <c>0xD0</c> 码族。</summary>
    public static bool IsItemFamilyD0(byte code) => code == CgItemFamilyD0;

    /// <summary>
    /// 帧[2] 是否属于物品族的 **7 个一级码**。
    /// <b>注意不含 <c>0xF2</c></b> —— 它是 <c>0xD0</c> 的二级子码，见 <see cref="CgItemFamilyD0"/>。
    /// </summary>
    public static bool IsItemFamilyCode(byte code) =>
        code is CgItemGet or CgItemDrop or CgItemMove or CgItemUse
             or CgItemBuy or CgItemSell or CgItemRepair;

    // ================================================================
    //  回帧常量（dword，小端写入帧首 4B）
    // ================================================================

    /// <summary>0x22 Get 回帧：<c>0xFF9516C3</c> → <c>C3 16 95 FF</c>（22B）。
    /// 成/拒**同帧同长**，仅载荷不同（成功时 <c>[7..]</c> 由 <c>sub_140392DA0</c> 填物品数据）。</summary>
    public const uint ReplyGet = 0xFF9516C3;
    public const int GetReplyLength = 22;

    /// <summary>
    /// ★ 0x22 Get 回帧 <c>[3]</c> 的原版保留码（2026-09-20 一手反汇编 <c>sub_140395E60</c>）。
    ///
    /// <para><b>此前把 <c>[3]</c> 当帧头常量的一部分写死</b>（<c>C3 16 95 FF</c> 的末字节），
    /// 于是成功帧也发 <c>0xFF</c>，且自检把这个错值断言锁死。实际原版是
    /// <b>先写常量、再按分支改写 <c>[3]</c></b>，共四种取值：</para>
    /// <list type="bullet">
    /// <item><c>0x140395efd</c> 常量初值 <c>0xFF</c> ⇒ <b>inventory full</b>（早期拒绝亦沿用此值）；</item>
    /// <item><c>0x140396618</c> ⇒ <see cref="GetReplyGoldBag"/>（金币袋 7183 分支）；</item>
    /// <item><c>0x140396864</c> / <c>0x1403968b9</c> ⇒ <see cref="GetReplySpecialContainer"/>（特殊容器双分支成功）；</item>
    /// <item><c>0x1403968d9</c> ⇒ <b>0..238 的背包槽号</b>（<c>v89[3] = sub_140391710(…)</c> 的返回值，
    /// 紧接 <c>if (v89[3] == 0xFF)</c> 判满）。</item>
    /// </list>
    /// <para>另：<c>[3]</c> 的值在成功路径上还被复用于 12B 通知帧的 <c>[6..7]</c>
    /// （<c>0x14039697b HIWORD(p_n0x12C) = v89[3]</c>）与广播入参 —— 见 <see cref="BuildExtraNotify"/>。</para>
    /// </summary>
    public const byte GetReplyFull = 0xFF;

    /// <inheritdoc cref="GetReplyFull"/>
    public const byte GetReplyGoldBag = 0xFE;

    /// <inheritdoc cref="GetReplyFull"/>
    public const byte GetReplySpecialContainer = 0xFD;

    /// <summary>槽 <c>+230 ≠ 0</c> 时追加的 12B 通知帧：<c>0x12D20CC1</c> → <c>C1 0C D2 12</c>。
    /// 0x22 Get 与 0x24 Move 复用同一常量。</summary>
    public const uint ReplyExtraNotify = 0x12D20CC1;
    public const int ExtraNotifyLength = 12;

    /// <summary>0x23 Drop 回帧基常量：<c>0x00CB05C1</c> → <c>C1 05 CB 00</c>（5B，<c>[3]</c>=结果、<c>[4]</c>=源槽号）。
    /// 成功时 <c>HIBYTE = 1</c>。</summary>
    public const uint ReplyDropBase = 0x00CB05C1;
    public const int DropReplyLength = 5;

    /// <summary>Drop 结果码（帧 <c>[3]</c>）：拒。</summary>
    public const byte DropResultReject = 0x00;

    /// <summary>Drop 结果码（帧 <c>[3]</c>）：受理（原版 <c>HIBYTE(n13305281) = 1</c>）。</summary>
    public const byte DropResultAccept = 0x01;

    /// <summary>0x26 Use 入口受理帧：<c>0xFD3718C1</c> → <c>C1 18 37 FD</c>（24B）。
    /// 守卫过后**立刻**发，之后各分支自定成败。</summary>
    public const uint ReplyUseAccept = 0xFD3718C1;
    public const int UseAcceptLength = 24;

    /// <summary>0x26 Use 通用成功帧基常量：<c>C1 05 28 ⟨源槽⟩ 01</c>（5B）。
    /// 原版按字段写（<c>LOWORD=1473 / BYTE2=40 / BYTE3=a2[3] / BYTE4=1</c>），非单 dword 常量。</summary>
    public const uint ReplyUseSuccessBase = 0x002805C1;
    public const int UseSuccessLength = 5;

    /// <summary>0x26 Use 通用成功帧尾字节（<c>[4]</c>）。</summary>
    public const byte UseSuccessTail = 0x01;

    /// <summary>
    /// 0x26 Use 兜底链：源槽消耗但<b>未清空</b>时的 8B 数量/耐久扣减帧
    /// （原版 <c>sub_140393E20</c> else 分支，一手伪码：
    /// <c>LOWORD = 2241 (C1 08)</c> · <c>BYTE2 = 42 (0x2A)</c> · <c>BYTE3 = 槽号</c> ·
    /// <c>BYTE4 = (int)剩余耐久</c> · <c>BYTE5 = 0</c> · <c>HIWORD = 0</c>）。
    /// 清空路径回的是 5B <c>C1 05 28 ⟨槽⟩ 01</c>（= <see cref="BuildUseSuccess"/>，两处同帧）。
    /// </summary>
    public const int UseConsumePartialLength = 8;

    public static byte[] BuildUseConsumePartial(byte sourceSlot, byte remainingDurability)
    {
        var frame = new byte[UseConsumePartialLength];
        frame[0] = 0xC1;
        frame[1] = 0x08;
        frame[2] = 0x2A;
        frame[3] = sourceSlot;
        frame[4] = remainingDurability;
        // [5..7] = 0（原版 BYTE5=0 + HIWORD=0）
        return frame;
    }

    /// <summary>
    /// ★ <b>2026-09-21 第二十二轮改判</b>：<c>0x15A01AC1</c>（<c>C1 1A A0 15</c>，26B）不是
    /// mover 自己收到的「0x24 Move 回帧」—— 它是原版发完 mover 回帧<b>之后</b>向<b>视口</b>
    /// 广播的帧（<c>sub_140397580:1340</c>，循环发给视口表成员）。mover 自身的回帧是
    /// 24B <c>C3 18 4B</c>，见 <see cref="ReplyMoveSelf"/>。本常量的构造器 =
    /// <see cref="BuildMoveAppearanceBroadcast"/>；原「回帧」措辞已随改判订正，
    /// 上游《物品族回帧常量》的「Move 26B」行以本注释为准。
    /// </summary>
    public const uint ReplyMove = 0x15A01AC1;
    public const int MoveReplyLength = 26;

    /// <summary>0x32 Buy 回帧：<c>0x054E17C1</c> → <c>C1 17 4E 05</c>（23B）。</summary>
    public const uint ReplyBuy = 0x054E17C1;
    public const int BuyReplyLength = 23;

    /// <summary>0x32 Buy 短回帧：<c>0x00DF15C1</c> → <c>C1 15 DF 00</c>（21B）。</summary>
    public const uint ReplyBuyShort = 0x00DF15C1;
    public const int BuyShortReplyLength = 21;

    /// <summary>0x33 Sell 回帧：<c>0x003008C1</c> → <c>C1 08 30 00</c>（8B）。</summary>
    public const uint ReplySell = 0x003008C1;
    public const int SellReplyLength = 8;

    /// <summary>开箱回帧：<c>0x2AA710C1</c> → <c>C1 10 A7 2A</c>（16B）。
    /// 属于码族 <c>0xD0</c> 的子码 <c>0xF2</c>（<c>帧[3]</c>），不是一级码。</summary>
    public const uint ReplyOpenBox = 0x2AA710C1;
    public const int OpenBoxReplyLength = 16;

    // ================================================================
    //  帧内偏移
    // ================================================================

    /// <summary>一级码所在偏移（客户端帧 <c>C1 &lt;size&gt; &lt;码&gt; …</c>）。</summary>
    public const int CgOffsetCode = 2;

    /// <summary>0x22 Get：地面物品索引 **大端 u16**（<c>[3]</c>=高 <c>[4]</c>=低）。</summary>
    public const int CgOffsetGetGroundIndex = 3;

    /// <summary>0x23 Drop：目标坐标 X（<c>[3]</c>）。</summary>
    public const int CgOffsetDropX = 3;

    /// <summary>0x23 Drop：目标坐标 Y（<c>[4]</c>）。</summary>
    public const int CgOffsetDropY = 4;

    /// <summary>0x23 Drop：背包源槽号（<c>[5]</c>）。</summary>
    public const int CgOffsetDropSlot = 5;

    /// <summary>0x26 Use：源槽号（<c>[3]</c>）。</summary>
    public const int CgOffsetUseSourceSlot = 3;

    /// <summary>0x26 Use：目标槽号（<c>[4]</c>）。</summary>
    public const int CgOffsetUseTargetSlot = 4;

    /// <summary>0x26 Use：附加标志（<c>[5]</c>）。</summary>
    public const int CgOffsetUseFlag = 5;

    // ================================================================
    //  值域（一手伪码判据）
    // ================================================================

    /// <summary>0x22 Get 地面索引上限：帧 <c>[3..4]</c> 大端 u16 <c>≥ 0x12C(300)</c> ⇒ <c>MAP_ITEM_RANGE</c> 拒。</summary>
    public const int MapItemRangeMax = 300;

    /// <summary>0x23 Drop 槽号拒绝区判据里的加数：<c>(u8)(slot + 52) ≤ 0x1F</c>。</summary>
    public const int DropSlotRejectBias = 52;

    /// <summary>0x23 Drop 槽号拒绝区上界判据：<c>(u8)(slot + 52) ≤ 0x1F</c>。</summary>
    public const int DropSlotRejectMask = 0x1F;

    /// <summary>0x23 Drop 槽号拒绝区（由上式解得）：<c>[0xCC, 0xEB]</c>。</summary>
    public const int DropSlotRejectLow = 0xCC;
    public const int DropSlotRejectHigh = 0xEB;

    /// <summary>0x23 Drop 槽号硬上限：<c>slot ≥ 0xEF</c> ⇒ 拒。</summary>
    public const int DropSlotHardMax = 0xEF;

    /// <summary>物品主码上限（槽 <c>+6</c> 的 i16）：<c>&gt; 0x2BFF</c> ⇒ 拒。</summary>
    public const int ItemMainCodeMax = 0x2BFF;

    // ================================================================
    //  请求解析
    // ================================================================

    /// <summary>0x22 Get 请求：地面物品索引（大端 u16）。</summary>
    public readonly record struct GetRequest(ushort GroundIndex);

    /// <summary>0x23 Drop 请求：源槽号 + 目标坐标。</summary>
    public readonly record struct DropRequest(byte SourceSlot, byte TargetX, byte TargetY);

    /// <summary>0x26 Use 请求：源槽号 + 目标槽号 + 附加标志。</summary>
    public readonly record struct UseRequest(byte SourceSlot, byte TargetSlot, byte Flag);

    /// <summary>
    /// 解析 <c>C1 &lt;size&gt; 22 …</c>。原版 <c>sub_140395E60</c> 从 <c>帧[3..4]</c> 读
    /// **大端** u16 地面索引（<c>[3]</c>=高 <c>[4]</c>=低，与 0x4D 活动拾取的 <c>[4]/[5]</c> 同型）。
    /// </summary>
    public static bool TryParseGet(ReadOnlySpan<byte> packet, out GetRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemGet) || packet.Length < CgOffsetGetGroundIndex + 2)
        {
            return false;
        }

        request = new GetRequest((ushort)((packet[CgOffsetGetGroundIndex] << 8) | packet[CgOffsetGetGroundIndex + 1]));
        return true;
    }

    /// <summary>
    /// 解析 <c>C1 &lt;size&gt; 23 …</c>。原版 <c>sub_140396E60</c>：
    /// <c>帧[5]</c> = 背包源槽号（背包基址 <c>sess+1176</c>，312B/槽），<c>帧[3]/[4]</c> = 目标坐标 X/Y。
    /// </summary>
    public static bool TryParseDrop(ReadOnlySpan<byte> packet, out DropRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemDrop) || packet.Length <= CgOffsetDropSlot)
        {
            return false;
        }

        request = new DropRequest(packet[CgOffsetDropSlot], packet[CgOffsetDropX], packet[CgOffsetDropY]);
        return true;
    }

    /// <summary>
    /// 解析 <c>C1 &lt;size&gt; 26 …</c>。原版 <c>sub_1403995A0</c>：
    /// <c>帧[3]</c> = 源槽号、<c>帧[4]</c> = 目标槽号、<c>帧[5]</c> = 附加标志
    /// （<c>0x1A0F</c> 分支用它选路）。
    /// </summary>
    public static bool TryParseUse(ReadOnlySpan<byte> packet, out UseRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemUse) || packet.Length <= CgOffsetUseFlag)
        {
            return false;
        }

        request = new UseRequest(
            packet[CgOffsetUseSourceSlot],
            packet[CgOffsetUseTargetSlot],
            packet[CgOffsetUseFlag]);
        return true;
    }

    private static bool IsFrame(ReadOnlySpan<byte> packet, byte code) =>
        packet.Length > CgOffsetCode && packet[0] == 0xC1 && packet[CgOffsetCode] == code;

    // ================================================================
    //  值域判定
    // ================================================================

    /// <summary>0x22 Get：地面索引越界（原版 <c>MAP_ITEM_RANGE</c> 拒绝段，日志串同名）。</summary>
    public static bool IsGroundIndexOutOfRange(ushort groundIndex) => groundIndex >= MapItemRangeMax;

    /// <summary>
    /// 0x23 Drop：槽号落在拒绝区。
    ///
    /// <para>原版判据（<b>一手伪码</b>，非文档誊写）：
    /// <code>
    /// if ( (unsigned __int8)(slot + 52) &lt;= 0x1Fu ) goto LABEL_19;   // 拒
    /// if ( (unsigned __int8)slot &gt;= 0xEFu )       goto LABEL_19;   // 拒
    /// </code>
    /// 上式解得拒绝区 = <c>slot ∈ [0xCC, 0xEB]</c>（204..235，恰好 32 槽）。
    /// ⚠ 上游底稿写的 <c>[0xCB..0xDF]</c> 是誊写错误（起点与长度都不对）。</para>
    /// </summary>
    public static bool IsRejectedDropSlot(byte slot)
    {
        // 严格照抄原版位运算形态，避免「把区间手算错」这类事故再次发生。
        bool byBias = (byte)(slot + DropSlotRejectBias) <= DropSlotRejectMask;
        bool byHardMax = slot >= DropSlotHardMax;
        return byBias || byHardMax;
    }

    // ================================================================
    //  回帧构造
    // ================================================================

    /// <summary>
    /// 0x22 Get 回帧（22B）：<c>C3 16 95 FF</c> + 18B。
    ///
    /// <para>原版同一缓冲服务成/拒两条路：
    /// <code>
    /// *(_DWORD *)v90 = -7006525;      // [0..3] = C3 16 95 FF
    /// *(QWORD *)&amp;v92[1] = 0; …      // [7..21] 显式清零
    /// sub_14048E280(…, v90, 22);      // 拒：固定 22
    /// sub_14048E280(…, v90, v90[1]);  // 成：长度取帧内 [1] = 0x16 = 22
    /// </code>
    /// ⇒ 成/拒**同帧同长**。成功时 <c>[7..21]</c> 由 <c>sub_140392DA0</c> 填物品外观
    /// （15B，见 <see cref="ItemSlot.EncodeAppearance15"/>）。</para>
    ///
    /// <para>★ 帧 <c>[4]</c>/<c>[6]</c> = <b>请求地面索引回显</b>（一手 <c>0x14039680c..0x14039680f</c>：
    /// <c>v90[4]=*(v102+3)</c>、<c>v92[0]=*(v102+4)</c>，<c>v102=a2</c> = 客户端帧）。
    /// <c>[5]</c> 仍是栈残留（v90/v92 之间的缝隙），按 0 填。</para>
    ///
    /// <para>★ <b>2026-09-20 订正</b>：<c>[3]</c> <b>不是</b>帧头常量的一部分 —— 原版先写常量
    /// 再用分支结果改写它，成功路径写的是<b>背包槽号</b>。见 <see cref="GetReplyFull"/> 的取值表。</para>
    /// </summary>
    /// <param name="result">帧 <c>[3]</c>：<see cref="GetReplyFull"/>（0xFF，inventory full 或早期拒绝）·
    /// <see cref="GetReplyGoldBag"/>（0xFE）· <see cref="GetReplySpecialContainer"/>（0xFD）·
    /// 或 <b>0..238 的背包槽号</b>（普通入包成功）。默认 0xFF = 拒绝/full 形态。</param>
    /// <param name="appearance15">成功路径的物品外观 15B（<c>[7..21]</c>）；
    /// 拒绝路径省略（默认全 0，与原版「显式清零」一致）。</param>
    /// <param name="echoFrame3">帧 <c>[4]</c>：请求帧 <c>[3]</c>（地面索引高字节）回显；早段拒绝支传 0。</param>
    /// <param name="echoFrame4">帧 <c>[6]</c>：请求帧 <c>[4]</c>（地面索引低字节）回显；早段拒绝支传 0。</param>
    public static byte[] BuildGetReply(
        byte result = GetReplyFull,
        ReadOnlySpan<byte> appearance15 = default,
        byte echoFrame3 = 0,
        byte echoFrame4 = 0)
    {
        var frame = new byte[GetReplyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyGet);
        frame[3] = result;                       // 原版 0x140395efd 写常量 → 分支处改写 [3]
        frame[4] = echoFrame3;                   // 原版 v90[4] = 客户端帧[3]（0x14039680c）
        frame[6] = echoFrame4;                   // 原版 v92[0] = 客户端帧[4]（0x14039680f）
        if (appearance15.Length >= 15)
        {
            appearance15.Slice(0, 15).CopyTo(frame.AsSpan(7, 15));
        }

        return frame;
    }

    /// <summary>
    /// 槽 <c>+230 ≠ 0</c> 时追加的 12B 通知帧 <c>C1 0C D2 12</c>。
    ///
    /// <para><b>当前只写前 4 字节，[4..11] 留零 = 已知缺口。</b>
    /// ★ <b>2026-09-20 第十一轮以反汇编订正本节</b>（<c>0x140396968</c>..<c>0x140396995</c>，
    /// 伪码的 <c>WORD2</c>/<c>HIWORD</c> 宏对 <c>int *</c> 有歧义，以指令为准）：</para>
    /// <list type="bullet">
    /// <item><c>[0..3]</c> = 常量 <c>12D20CC1h</c>（<c>mov dword ptr [rbp+60h+p_p_n0x12C], 12D20CC1h</c>）；</item>
    /// <item><c>[4..5]</c> = <c>mov word ptr [..+4], ax</c>，<c>ax = word ptr [rsi+6]</c> ⇒ 槽记录 <c>+6</c> = <b>物品主码</b>；</item>
    /// <item><c>[6..7]</c> = <c>mov word ptr [..+6], ax</c>，<c>ax = byte ptr [rbp+60h+var_E0+3]</c>
    /// ⇒ <b>= <c>v89[3]</c> = 背包槽号</b>（与 22B 帧同源；<b>不是</b>旧注释写的「22B 回包 +12 起的 dword」）；</item>
    /// <item><c>[8..11]</c> = <c>mov [rbp+60h+var_B0], eax</c>，<c>eax = [rsi+0E8h]</c> ⇒ 槽记录 <c>+232</c> 的 dword（取值已确定，语义未定名）。</item>
    /// </list>
    /// <para>⇒ 该帧**四段来源已全部定位**。★ <b>2026-09-20 第十一轮已整帧实装</b>：
    /// 金标向量 <c>item-extra-notify-12B</c> 的未断言字节由 <b>8 收到 0</b>（断言恢复为整 12 字节）。</para>
    /// <para>⚠ 旧注释曾写「本帧目前**没有生产调用方**（0x22 入包成功路径未接上）」—— 该陈述**已过期**：
    /// <c>GameServerHost</c> 的成功路径自 §二十一 起就在发它。</para>
    /// </summary>
    /// <param name="itemIndex">槽记录 <c>+6</c> 的物品主码 → <c>[4..5]</c>（LE u16）。</param>
    /// <param name="slot">背包槽号 → <c>[6..7]</c>（LE u16；原版是 <c>movzx</c> 取字节 ⇒ 高字节恒 0，
    /// 与 22B Get 帧的 <c>[3]</c> 同源）。</param>
    /// <param name="recordDword232">槽记录 <c>+232</c> 的低 dword → <c>[8..11]</c>（LE u32）。</param>
    public static byte[] BuildExtraNotify(ushort itemIndex, byte slot, uint recordDword232)
    {
        var frame = new byte[ExtraNotifyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyExtraNotify);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), itemIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), slot);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8, 4), recordDword232);
        return frame;
    }

    /// <summary>
    /// ★ 三元组联动通知帧（6B）：<c>C1 06 BF 20 ⟨槽号⟩ ⟨子码⟩</c>。
    ///
    /// <para><b>一手反汇编（2026-09-20 第十四轮，<c>sub_140377D50</c>）</b>：
    /// <c>LODWORD(v14) = 549390017</c>（= <c>0x20BF06C1</c> ⇒ <c>C1 06 BF 20</c>）、
    /// <c>BYTE4(v14) = a4</c>（槽号）、<c>BYTE5(v14) = n0xB</c>（子码 254=激活 / 255=移除），
    /// 最后 <c>sub_14048E280(…, &amp;v14, 6)</c>。
    /// ★ <b>长度字段 <c>[1] = 0x06</c> = 实发长度 6</b>（本仓「帧长字段 == 实发长度」不变量又一例）。</para>
    ///
    /// <para>★ <b>发送决策的三道门已于第十八轮全部取证结案</b>（总账 §三十一），本帧的
    /// <b>生产接线于第十九轮开工</b>（见 <see cref="BuildSummonRefNotify"/> 与
    /// <c>GameServerHost.HandleItemEffectToggle</c>）：
    /// 门① 召唤类判据 = <see cref="ItemTable.IsSummonClass"/> ·
    /// 门② <c>record+248</c> = <b>绑定旗标</b>（非物品属性）·
    /// 门③ 500 项表 = <see cref="EffectTable"/>（源 <c>Data/Effect.txt</c>）。</para>
    ///
    /// <para>★ <b>本轮新证（第十九轮，一手伪码 <c>sub_140378A80</c>）</b>：本帧形状
    /// <c>C1 06 BF 20 ⟨槽⟩ ⟨子码⟩</c> 是 <c>BF 20</c> 的<b>兜底回帧</b> —— 原版进入
    /// <c>sub_140378A80</c> 即把 <c>[5]</c> <b>预置为 0xFF</b>，只有两条子路成功才会改写为
    /// <c>0xFE</c>。⇒ 未命中的槽（空槽、普通物品）原版<b>一律回这一帧</b>，此前我方完全静默。</para>
    /// </summary>
    public const uint ReplySummonRefNotify = 0x20BF06C1;

    /// <inheritdoc cref="ReplySummonRefNotify"/>
    public const int SummonRefNotifyLength = 6;

    /// <summary>
    /// 构造三元组联动通知帧（6B）—— 布局见 <see cref="ReplySummonRefNotify"/>。
    ///
    /// <para>★ <b>生产调用方（第十九轮起）</b>：<c>GameServerHost.HandleItemEffectToggle</c> 的
    /// <b>兜底回帧</b>（原版 <c>sub_140378A80</c> 的 <c>LABEL_35</c>）。此前它「只由金标台架与自检消费」
    /// 的状态就此结案。</para>
    /// <para>⚠ <b>子码不是恒 <c>0xFF</c></b>（第二十五轮回改，原载「恒 0xFF」为假）：调用点
    /// <c>GameServerHost</c> 传的是 <c>ApplyEffectToggle</c> 的返回值 —— 移除侧给
    /// <see cref="ActiveSummonSlots.NotifyRemove"/>（255）、**激活成功侧给 254**，
    /// 只有未命中任何归宿时才落 <c>0xFF</c>。本仓第一条「上行 <c>FE</c> ⇒ 回帧真是 <c>FE</c>」
    /// 恰从这个调用点出来（总账 §三十三）。</para>
    /// </summary>
    /// <param name="slot">被清引用所绑定的背包槽号 → <c>[4]</c>。</param>
    /// <param name="subcode">子码 → <c>[5]</c>：<see cref="ActiveSummonSlots.NotifyActivate"/>（254，激活）
    /// 或 <see cref="ActiveSummonSlots.NotifyRemove"/>（255，移除）。</param>
    public static byte[] BuildSummonRefNotify(byte slot, byte subcode)
    {
        var frame = new byte[SummonRefNotifyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplySummonRefNotify);
        frame[4] = slot;
        frame[5] = subcode;
        return frame;
    }

    // ==================================================================
    //  CG 0xBF 码族 —— 物品 effect 开关 / 三元组入口
    //  （2026-09-20 第十九轮一手取证 + 接线；总账 §三十二）
    // ==================================================================

    /// <summary>
    /// ★ 一级码 <c>0xBF</c> —— 原版 CG 分发器 <c>sub_1404162C0</c> 的 <c>case 191LL</c>
    /// 内层 switch（<c>帧[3]</c> 二级判别）的 <c>case 0x20u</c> →
    /// <c>sub_140378A80</c>（调用点 <c>0x1404185db</c>）。
    /// 上行帧形 <c>C1 06 BF 20 ⟨帧[4]=背包槽⟩ ⟨帧[5]=子码 254/255⟩</c>，与下行 6B 回帧<b>同形</b>。
    ///
    /// <para>语义（第十八轮定案）：<b>坐骑/宠物类物品的 effect 绑定激活与移除</b> ——
    /// 门①（召唤类 23 件）⊆ 门③（Effect 表绑定的 105 件），故该路在原版是活的。</para>
    /// </summary>
    public const byte CgItemEffectToggle = 0xBF;

    /// <summary>
    /// 该帧是否 <c>BF 20</c>。⚠ <c>0xBF</c> 在主档里是 <b>35 个子码</b>的码族，本方只接
    /// 已一手取证的 <c>0x20</c>；其余子码零取证 ⇒ 不进 handler（继续只进 census）。
    /// </summary>
    public static bool IsEffectToggleFrame(ReadOnlySpan<byte> frame) =>
        frame.Length > CgOffsetCode + 1
        && frame[CgOffsetCode] == CgItemEffectToggle
        && frame[CgOffsetCode + 1] == EffectToggleSubcode;

    /// <summary>二级判别字节的位置（码族的 <c>帧[3]</c>）—— <c>0xBF</c> 的子码 <c>0x20</c>。
    /// ⚠ 声明为 <c>int</c> 是刻意的：<c>gs_gap_reconcile.py</c> 把 <c>const byte = 0xNN</c>
    /// 当作「按 CG 注册的一级码」，而 <c>0x20</c> 只存在于<b>内层</b> switch（不在分发器
    /// case 集内，见工具输出「模块表有、分发器 case 无」那一段）⇒ 用 byte 会触发方向校验误报。</summary>
    public const int EffectToggleSubcode = 0x20;

    /// <summary>两条槽门共同的<b>下</b>界 —— 原版 <c>(slot - 12)</c> 形态（前后两级同一常数）。
    /// ⚠ 同为 <c>int</c>，理由见 <see cref="EffectToggleSubcode"/>。</summary>
    public const int ToggleSlotFirst = 12;

    /// <summary><c>BF 20</c> 上行帧的背包槽字段偏移（原版 <c>a3[4]</c>）。</summary>
    public const int ToggleOffsetSlot = 4;

    /// <summary><c>BF 20</c> 上行帧的子码字段偏移（原版 <c>a3[5]</c>，254=激活 / 255=移除）。</summary>
    public const int ToggleOffsetSubcode = 5;

    /// <summary>上行帧最小长度 —— 原版读 <c>a3[4]</c>/<c>a3[5]</c>。</summary>
    public const int ToggleFrameMinimumLength = 6;

    /// <summary><b>外层</b>槽门跨度：<c>(u8)(slot-12) &gt; 0xBF</c> ⇒ 不进两条子路 ⇒ 放行区间 <c>[12, 203]</c>
    /// （一手 <c>sub_140378A80</c>:0x140378b16 <c>lea eax,[r9-0Ch]; cmp al,0BFh; ja</c>）。
    /// ⚠ <b>「不进子路」≠「不回帧」</b>：<c>ja</c> 的落点是 <c>0x140378d9d</c> 的**第二个发送点**
    /// （编译器复制了 6B 发送块，Hex-Rays 合并印成 <c>goto LABEL_35</c>）⇒ 越界**照样回兜底帧**。</summary>
    public const int ToggleOuterSlotSpan = 0xBF;

    /// <summary><b>内层</b>槽门跨度：<c>(u8)(slot-12) &gt; 0xE2</c> ⇒ 拒 ⇒ 放行区间 <c>[12, 238]</c>
    /// （一手 <c>sub_140377D50</c>:0x140377d66）。⚠ 与外层是<b>两个不同的界</b>，不可合并。</summary>
    public const int ToggleInnerSlotSpan = 0xE2;

    /// <summary>★ 判据为 8 位环绕（<c>al</c>/<c>rbx</c> 低字节比较）⇒ 越下界与越上界同形被拒。</summary>
    public static bool IsInOuterToggleSlotRange(byte slot) =>
        (byte)(slot - ToggleSlotFirst) <= ToggleOuterSlotSpan;

    /// <inheritdoc cref="IsInOuterToggleSlotRange"/>
    public static bool IsInInnerToggleSlotRange(byte slot) =>
        (byte)(slot - ToggleSlotFirst) <= ToggleInnerSlotSpan;

    /// <summary>
    /// <c>sub_140377D50</c> 入口即排除的<b>四个主码 + 表项无效</b>（一手 0x140377d85..0x140377dcd）：
    /// <c>6661</c> · <c>10488..10490</c> · <c>10496</c> · <c>&gt; 0x2BFF</c>。
    /// 被排除者改走特例路 <c>sub_140378260</c>（门 <c>sess+180(word)==4</c>，语义未取证）。
    /// </summary>
    public static bool IsExcludedFromSummonRef(ushort itemIndex) =>
        itemIndex > ItemTable.ItemIndexMax
        || itemIndex == 6661                                  // Dark Raven
        || itemIndex == 10496
        || (ushort)(itemIndex - 10488) <= 2;                  // 10488..10490（环绕减法，与原版同形）

    /// <summary>表项 <c>+4 ItemGroup</c> == 22 ⇒ 原版走专用路 <c>sub_14045C5B0</c> 并<b>直接 return，不回帧</b>
    /// （一手 <c>sub_140378A80</c>:0x140378b97）。权威包 <c>Item.xml</c> 实测 39 件属该组。</summary>
    public const int EffectBoundItemGroup = 22;

    /// <summary>
    /// ★ <b>效果开关路（归宿④）开放的物品主码</b> —— 一手 <c>sub_140378A80</c>:0x140378bb4..0x140378bd2
    /// 的两段环绕判据：<c>(u16)(code - 6784) &lt;= 6</c> 或 <c>(u16)(code - 6833) &lt;= 2</c>。
    /// 权威包 <c>Effect.txt</c> 逐行对名：Hawk / Goat Figurine · Oak / Maple / Golden Oak /
    /// Golden Maple Charm · Worn Horseshoe（6784..6790）· Talisman of Ascension 1/2/3（6833..6835）。
    /// </summary>
    public static bool IsEffectToggleItem(ushort itemIndex) =>
        (ushort)(itemIndex - 6784) <= 6
        || (ushort)(itemIndex - 6833) <= 2;

    /// <summary>
    /// 槽记录 <c>+36</c>（f32）在开关路上的两个取值 —— ★ 实测就是<b>子码的浮点形态</b>：
    /// <c>dword_14083F9D8 = 0x437F0000 = 255.0</c>（关）· <c>dword_14083F9D4 = 0x437E0000 = 254.0</c>（开）；
    /// 写回值 <c>1132331008 = 254.0</c> / <c>1132396544 = 255.0</c>。
    /// 且原版先挡 <c>+36 == 0.0</c>（视作槽内无有效记录）。
    /// ⚠ 该字段在《背包槽312B权威布局》里记作「耐久 f32」⇒ 同一字段两种用法，定名待仲裁。
    /// </summary>
    public const float EffectStateOff = 255.0f;

    /// <inheritdoc cref="EffectStateOff"/>
    public const float EffectStateOn = 254.0f;

    /// <summary>解析 <c>BF 20</c> 上行帧的槽号与子码；长度不足 ⇒ false。</summary>
    public static bool TryParseEffectToggle(
        ReadOnlySpan<byte> packet,
        out byte slot,
        out byte subcode)
    {
        if (packet.Length < ToggleFrameMinimumLength)
        {
            slot = 0;
            subcode = 0;
            return false;
        }

        slot = packet[ToggleOffsetSlot];
        subcode = packet[ToggleOffsetSubcode];
        return true;
    }

    /// <summary>
    /// 0x23 Drop 回帧（5B）：<c>C1 05 CB ⟨结果⟩ ⟨源槽号⟩</c>。
    ///
    /// <para>原版：<c>n13305281 = 13305281</c>（= <c>0x00CB05C1</c> ⇒ <c>C1 05 CB 00</c>）、
    /// <c>v42 = a2[5]</c>（槽号写在 +4）、成功时 <c>HIBYTE(n13305281) = 1</c>（结果写在 +3），
    /// 最后 <c>sub_14048E280(…, &amp;n13305281, 5)</c>。</para>
    /// </summary>
    public static byte[] BuildDropReply(bool accepted, byte sourceSlot)
    {
        var frame = new byte[DropReplyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyDropBase);
        frame[3] = accepted ? DropResultAccept : DropResultReject;
        frame[4] = sourceSlot;
        return frame;
    }

    /// <summary>
    /// 0x26 Use 入口受理帧（24B）：<c>C1 18 37 FD</c> + 两个会话字段的重复。
    ///
    /// <para>原版（<b>一手伪码</b>）：
    /// <code>
    /// _DWORD v94[2];  char v95;  int v96;  int v97;  int v98;   // 栈上相邻 = 帧缓冲
    /// v94[0] = -46720831;   // [0..3]  = C1 18 37 FD
    /// v94[1] = v7;          // [4..7]  = (int)sess+0xFC
    /// v95    = 0;           // [8]     = 0
    /// v96    = v8;          // [12..15] = sess+0x170
    /// v97    = v7;          // [16..19] = (int)sess+0xFC
    /// v98    = v8;          // [20..23] = sess+0x170
    /// sub_14048E280(…, v94, 24);
    /// </code>
    /// 其中 <c>v7 = (int)*((float *)sess + 63)</c>（<c>sess+0xFC</c> 的 f32 取整）、
    /// <c>v8 = sess[92]</c>（<c>sess+0x170</c> 的 i32）。</para>
    ///
    /// <para>⚠ 帧 <c>[9..11]</c> 是结构体填充，原版**未显式初始化** ⇒ 重写版按 0 填并登记。</para>
    /// </summary>
    public static byte[] BuildUseAccept(float sessFloat0xFC, int sessInt0x170)
    {
        var frame = new byte[UseAcceptLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyUseAccept);

        int truncated = (int)sessFloat0xFC;                 // 原版 (int)f32 截断（向零）
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), truncated);
        frame[8] = 0;                                      // v95
        // [9..11] 结构体填充，原版未初始化 → 0
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), sessInt0x170);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16, 4), truncated);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20, 4), sessInt0x170);
        return frame;
    }

    /// <summary>
    /// 0x26 Use 通用成功帧（5B）：<c>C1 05 28 ⟨源槽号⟩ 01</c>。
    ///
    /// <para>原版按字段写：<c>LOWORD = 1473 (0x05C1)</c> / <c>BYTE2 = 40 (0x28)</c> /
    /// <c>BYTE3 = a2[3]</c>（源槽号）/ <c>BYTE4 = 1</c>，伴随 <c>sub_140391CB0</c>（消耗扣减）
    /// 与 <c>sub_14039CD40</c>（槽刷新）。</para>
    /// </summary>
    public static byte[] BuildUseSuccess(byte sourceSlot)
    {
        var frame = new byte[UseSuccessLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyUseSuccessBase);
        frame[3] = sourceSlot;
        frame[4] = UseSuccessTail;
        return frame;
    }

    /// <summary>
    /// 07/00 背包直投（<c>reply[34] == 235</c>）落格后的 18B 选项帧
    /// （<c>sub_14024CC00</c>，一手伪码）：
    /// <code>
    /// C2 00 12 10 | 21 | storage | 01 00 | slot
    /// | opt1Code | opt1Level u16 | opt2Code | opt2Level u16 | opt3Code | opt3Level u16
    /// </code>
    /// <para>选项字 = 槽 <c>+276/+278/+280</c>（<c>code = word &amp; 0xF</c>、
    /// <c>level = word &gt;&gt; 5</c>）；低 4 位为 0 时 code 写 <c>0xFF</c>、level 保持 0。
    /// 原版<b>只在任一选项存在（且非 <c>0xFFFF</c>）或强制旗置位时</b>才发本帧 ——
    /// 是否发送由 <see cref="HasDirectInsertOptions"/> 判定。</para>
    /// </summary>
    public const int DirectInsertOptionLength = 18;

    public static bool HasDirectInsertOptions(ItemSlot record)
    {
        for (int i = 0; i < 3; i++)
        {
            ushort word = record.GetUInt16(276 + 2 * i);
            if (word != 0xFFFF && (word & 0xF) != 0)
            {
                return true;
            }
        }

        return false;
    }

    public static byte[] BuildDirectInsertOptionFrame(byte slot, ItemSlot record, byte storage = 0)
    {
        var frame = new byte[DirectInsertOptionLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), 0x101200C2u); // C2 00 12 10
        frame[4] = 0x21;
        frame[5] = storage;
        frame[6] = 1;                                            // 原版 v24 = 1
        frame[8] = slot;
        for (int i = 0; i < 3; i++)
        {
            ushort word = record.GetUInt16(276 + 2 * i);
            if ((word & 0xF) != 0)
            {
                frame[9 + 3 * i] = (byte)(word & 0xF);
                BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10 + 3 * i, 2), (ushort)(word >> 5));
            }
            else
            {
                frame[9 + 3 * i] = 0xFF;
            }
        }

        return frame;
    }

    // ==================================================================
    //  CG 0x24 Move —— 背包/装备/仓库间移动
    //  （2026-09-21 第二十二轮：一手伪码 sub_140397580 全文取证 + 帧层实装；
    //    S12 双锚 = Sources S12/GameServer/GameServer/protocol.cpp:5632 CGInventoryItemMove）
    // ==================================================================

    /// <summary>
    /// 0x24 上行帧构（一手 <c>sub_140397580</c> 的全部 <c>a2</c> 读点只有四个字段）：
    /// <code>
    /// [0]=C1  [1]=size  [2]=0x24
    /// [3]     = 源存储类型（sFlag）
    /// [4..5]  = u16 源槽号（LE）
    /// [6..20] = 15B 客户端侧物品信息 —— ★ <b>服务端从不读取</b>（S12 时代读它做校验，
    ///           S21 已退化为捎带载荷；伪码全文无一处 <c>a2+6..20</c> 访问）
    /// [21]    = 目标存储类型（tFlag）
    /// [22..23]= u16 目标槽号（LE）
    /// </code>
    /// ⚠ 原版<b>不设帧长门</b>（信任分发器给到的缓冲），短帧会读到越界字节 ——
    /// 重写版按 24B 显式拒（已知偏差，登记在 <see cref="TryParseMove"/>）。
    /// S12 双锚的帧构是单字节槽号（<c>PMSG_INVENTORYITEMMOVE</c>：sFlag[3]/src[4]/info[5..11]/tFlag[12]/tgt[13]），
    /// S21 把两个槽号升成 u16 并把物品信息扩成 15B —— <b>同码不同代</b>，字节布局不可跨代混用。
    /// </summary>
    public const int MoveFrameMinimumLength = 24;

    /// <summary>0x24 帧内偏移：源存储类型（<c>[3]</c>）。</summary>
    public const int CgOffsetMoveSourceFlag = 3;

    /// <summary>0x24 帧内偏移：源槽号（<c>[4..5]</c>，LE u16）。</summary>
    public const int CgOffsetMoveSourceSlot = 4;

    /// <summary>0x24 帧内偏移：目标存储类型（<c>[21]</c>）。</summary>
    public const int CgOffsetMoveTargetFlag = 21;

    /// <summary>0x24 帧内偏移：目标槽号（<c>[22..23]</c>，LE u16）。</summary>
    public const int CgOffsetMoveTargetSlot = 22;

    /// <summary>0x24 Move 请求：源/目标存储类型 + 两个 u16 槽号。</summary>
    public readonly record struct MoveRequest(byte SourceFlag, ushort SourceSlot, byte TargetFlag, ushort TargetSlot);

    /// <summary>解析 <c>C1 &lt;size&gt; 24 …</c>。⚠ 原版无帧长门，本方要求 ≥ 24B（已知偏差，防越界读）。</summary>
    public static bool TryParseMove(ReadOnlySpan<byte> packet, out MoveRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemMove) || packet.Length < MoveFrameMinimumLength)
        {
            return false;
        }

        request = new MoveRequest(
            packet[CgOffsetMoveSourceFlag],
            BinaryPrimitives.ReadUInt16LittleEndian(packet[CgOffsetMoveSourceSlot..]),
            packet[CgOffsetMoveTargetFlag],
            BinaryPrimitives.ReadUInt16LittleEndian(packet[CgOffsetMoveTargetSlot..]));
        return true;
    }

    // ---- 存储类型表（一手：回帧编码按旗选表 sub_140397580:307..345，偏移 = qword 下标 × 8）----

    /// <summary>存储类型 0 = 背包（<c>sess+1176</c>，239 槽 × 312B）—— 含装备位 0..11 与特殊三槽 236..238。</summary>
    public const byte MoveStorageInventory = 0;

    /// <summary>
    /// 存储类型 1 = <b>交易窗</b>（<c>sess+1192</c>，32 槽）。
    /// ★ 2026-10-27 订正：旧注记「装备位」是误标 —— 一手 <c>sub_1404EAA90</c>（交易确认后清窗）
    /// 逐槽清的就是 <c>+1192</c>，<c>sub_1403910E0</c> 也从 <c>+1192</c> 把物品搬进对方背包；
    /// S12 <c>protocol.cpp:5632</c> 的同一旗位访问的也是 <c>lpObj-&gt;Trade[]</c>。
    /// 装备位不是独立存储，而是背包槽 <b>0..11</b>（见 <see cref="ItemMoveExecutor.IsEquipZoneSlot"/>）。
    /// </summary>
    public const byte MoveStorageTrade = 1;

    /// <summary>
    /// 存储类型 2 = <b>仓库</b>（<c>sess+1216</c>，240 槽）。
    /// 一手 <c>sub_1404BA590</c>（<c>CWarehouse::DGWarehouseItemRecv</c>）循环 240 槽写
    /// <c>qword[152]</c>（+1216）；S12 同旗位也是仓库。
    /// </summary>
    public const byte MoveStorageWarehouse = 2;

    /// <summary>
    /// 存储类型 22 = <b>缪恩背包</b>（<c>sess+1320</c>，103 槽）。
    /// 一手 <c>sub_1403EA8B0</c>（<c>CMuunSystem::DGMuunInventoryRecv</c>）循环 103 槽写
    /// <c>qword[165]</c>（+1320）；与仓库（旗 2 / +1216 / 240 槽）是两套容器。
    /// </summary>
    public const byte MoveStorageMuun = 22;

    /// <summary>存储类型 29 ↔ 29 的特例路（<c>sub_14000FFE0</c>）—— 语义未取证。</summary>
    public const byte MoveStorageSpecial29 = 29;

    /// <summary>背包作源时的槽域门（原版 <c>(u16)srcSlot ≥ 0xEF</c> ⇒ 走 LABEL_29 的 FF 填充形态）。</summary>
    public const int MoveInventorySlotMax = 0xEF;

    /// <summary>源槽是否越过背包域（<c>≥ 239</c>）。</summary>
    public static bool IsInventorySourceSlotOutOfRange(ushort sourceSlot) => sourceSlot >= MoveInventorySlotMax;

    // ---- mover 自身回帧（24B）----

    /// <summary>
    /// ★ <b>0x24 的 mover 自身回帧</b>（24B）：<c>0x004B18C3</c> → <c>C3 18 4B 00</c>
    /// （一手 <c>sub_140397580:301..306</c>：<c>LOWORD(v279)=6339</c>（C3 18）·
    /// <c>BYTE2(v279)=75</c>（0x4B）· <c>BYTE4(v279)=-1</c>（[4]=结果，预置拒）·
    /// <c>WORD3(v279)=源槽</c>；长度字段 [1]=0x18=24 = 实发长度 ✓）。
    ///
    /// <para><b>语义（一手尾链 :1334..1337）</b>：本帧＝「<b>槽 ⟨X⟩ 现在装着 ⟨Y⟩</b>」——</para>
    /// <list type="bullet">
    /// <item>拒绝（[4]=0xFF）：X = <b>源槽</b>（保持 :306 的初值），Y = 源表记录外观 —— 「东西还在原地」；</item>
    /// <item>成功（[4]=目标存储类型字节，各执行器返回 tFlag）：X = <b>目标槽</b>（:1336 改写 <c>WORD3 = *(a2+22)</c>），
    /// Y = 目标表新内容 —— 「东西到这儿了」。</item>
    /// </list>
    /// <para><c>[8..22]</c> = <see cref="ItemSlot.EncodeAppearance15"/>（= <c>sub_140392DA0</c>，15B）；
    /// 槽无效时 <c>[8..22]</c> = 15B <c>0xFF</c>（LABEL_29 形态）；<c>[5]</c>/<c>[23]</c> 恒 0。</para>
    /// <para>⚠ 帧头 <c>[2]=0x4B</c> 的 GC 头语义未定名（0x22 Get 回帧的 <c>[2]=0x95</c> 同类悬置）——
    /// 常量按伪码原样登记，不猜。</para>
    /// </summary>
    public const uint ReplyMoveSelf = 0x004B18C3;

    /// <inheritdoc cref="ReplyMoveSelf"/>
    public const int MoveSelfReplyLength = 24;

    /// <summary>0x24 回帧 <c>[4]</c> 的拒绝值（预置初值，原版 <c>BYTE4(v279) = -1</c>）。</summary>
    public const byte MoveResultReject = 0xFF;

    /// <summary>
    /// 构造 0x24 的 mover 自身回帧（24B）—— 布局见 <see cref="ReplyMoveSelf"/>。
    /// </summary>
    /// <param name="result">帧 <c>[4]</c>：<see cref="MoveResultReject"/>（拒）或目标存储类型字节（成）。</param>
    /// <param name="slot">帧 <c>[6..7]</c>（LE u16）：拒 = 源槽 / 成 = 目标槽。</param>
    /// <param name="appearance15">帧 <c>[8..22]</c>：所指槽记录的 15B 外观；缺省 = FF 填充（LABEL_29 形态）。</param>
    public static byte[] BuildMoveReply(byte result, ushort slot, ReadOnlySpan<byte> appearance15 = default)
    {
        var frame = new byte[MoveSelfReplyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyMoveSelf);
        frame[4] = result;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), slot);
        if (appearance15.Length >= 15)
        {
            appearance15.Slice(0, 15).CopyTo(frame.AsSpan(8, 15));
        }
        else
        {
            for (int i = 8; i <= 22; i++)
            {
                frame[i] = 0xFF;
            }
        }

        return frame;
    }

    /// <summary>
    /// ★ <b>视口广播帧</b>（26B，<c>C1 1A A0 15</c>）—— <see cref="ReplyMove"/> 的<b>改判</b>
    /// （2026-09-21 第二十二轮，一手 <c>sub_140397580:1338..1361</c>）：
    /// 此前本仓把 <c>0x15A01AC1</c> 记作「0x24 的 mover 回帧」。全文取证改判：
    /// 该帧是原版在发完 24B mover 回帧<b>之后</b>、对<b>视口内其他玩家</b>的广播 ——
    /// <c>[4]</c>=会话号高字节（<c>v284[4] = BYTE1(会话号)</c>）、<c>[5]</c>=会话号低字节、
    /// <c>[6..25]</c> = 会话对象 <c>+1077..1096</c> 的连续 20B（16B OWORD + 4B dword，语义未定名），
    /// 循环发给视口表（<c>sess+1120</c> 指针，75 × 6B 项）里 State ∈ {1,6} 的每个成员。
    ///
    /// <para>⚠ <b>本仓无视口模型</b> ⇒ 本构造器当前只由金标/自检消费，生产不发送（诚实登记，
    /// 与 <c>sub_140393B50</c> 广播同一处置）。[4]/[5] 两字节是分别写还是一次 BE u16 写，
    /// 伪码形态为两次单字节赋值，构造器照抄该形态。</para>
    /// </summary>
    /// <param name="sessionIndex">发起移动的会话号 → <c>[4]</c>=高字节 / <c>[5]</c>=低字节。</param>
    /// <param name="sessionBlob20">会话 <c>+1077..1096</c> 的 20B → <c>[6..25]</c>。</param>
    public static byte[] BuildMoveAppearanceBroadcast(ushort sessionIndex, ReadOnlySpan<byte> sessionBlob20)
    {
        var frame = new byte[MoveReplyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyMove);
        frame[4] = (byte)(sessionIndex >> 8);
        frame[5] = (byte)sessionIndex;
        if (sessionBlob20.Length >= 20)
        {
            sessionBlob20.Slice(0, 20).CopyTo(frame.AsSpan(6, 20));
        }

        return frame;
    }

    /// <summary>
    /// 0x32/0x33/0x34 —— **帧解析 + 拒绝路径**（2026-09-21 第二十三轮；一手
    /// <c>sub_14039A780 / sub_14039B160 / sub_14039B930</c>，S12 双锚 =
    /// <c>CGBuyRequestRecv / CGSellRequestRecv / CGModifyRequestItem</c>，
    /// 见 <c>IGCN-S12源码对照_2026-09-21.md</c> §三.2）。三码都挂在 NPC 商店面上，
    /// 本仓无商店模型 ⇒ 走的恰是原版「查无商店 / 域门失败」的<b>忠实拒绝帧</b>。
    /// </summary>

    // ---- 0x32 Buy ----

    /// <summary>0x32 帧内偏移：商店物品位（<c>[3]</c>）。</summary>
    public const int CgOffsetBuyPosition = 3;

    /// <summary>0x32 帧内偏移：二级查找键（<c>[4]</c>，原版嵌套红黑树的内层键）。</summary>
    public const int CgOffsetBuyKey = 4;

    /// <summary>0x32 请求：商店位 + 二级键。最小帧长 5B（原版读 [3]/[4] 无长度门，重写版显式拒）。</summary>
    public readonly record struct BuyRequest(byte Position, byte Key);

    /// <summary>解析 <c>C1 &lt;size&gt; 32 …</c>。</summary>
    public static bool TryParseBuy(ReadOnlySpan<byte> packet, out BuyRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemBuy) || packet.Length <= CgOffsetBuyKey)
        {
            return false;
        }

        request = new BuyRequest(packet[CgOffsetBuyPosition], packet[CgOffsetBuyKey]);
        return true;
    }

    /// <summary>
    /// ★ 0x32 Buy 拒绝帧（5B）：<c>0xFFDF05C1</c> → <c>C1 05 DF FF</c> + <c>[4]=0</c>
    /// （一手 <c>sub_14039A780:119..120</c>：<c>LODWORD(v64) = -2161215; BYTE4(v64) = 0;</c>
    /// LABEL_126 是原版购买链的<b>统一拒绝出口</b>：NPC/商店查无、状态机不符、
    /// <b>Money@216 不足</b>、宠物特例（6727..6731）全部走它）。
    /// 帧长字段 [1]=0x05 == 实发长度 ✓。
    /// </summary>
    public const uint ReplyBuyReject = 0xFFDF05C1;
    public const int BuyRejectLength = 5;

    /// <summary>
    /// 构造 0x32 Buy 拒绝帧（5B）：<c>C1 05 DF FF 00</c>。
    /// ⚠ [3]=0xFF 为预置常量形态；仓库直购支（<c>sub_1403E7880</c>）会改写 [3]=仓库槽号 ——
    /// 该支未建模，本构造器只出 FF 形态。
    /// </summary>
    public static byte[] BuildBuyReject()
    {
        var frame = new byte[BuyRejectLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyBuyReject);
        frame[4] = 0;
        return frame;
    }

    /// <summary>
    /// ★ 0x32 Buy 正常购买成功回执（21B，<c>0x00DF15C1</c> → <c>C1 15 DF 00</c>）：
    /// 一手 :430..438 —— <c>sub_140391710</c>（入包，同 0x22）返回槽号后，
    /// <c>n14620097 = 14620097</c>（帧首 dword）· <c>v88 = 1</c>（[4]）·
    /// <c>v89 = 入包槽号</c>（[5]）· <c>v90..v93 = sub_140392DA0 的 15B 外观</c>（[6..20]）。
    /// ★ 布局由寄存器拷贝序推定（v88→v93 顺序落栈），置信中 —— 接线时以对拍复验。
    /// 当前<b>无生产调用方</b>（商店未建模），只由金标钉布局。
    /// </summary>
    public const uint ReplyBuyReceipt = 0x00DF15C1;
    public const int BuyReceiptLength = 21;
    public const byte BuyReceiptFlag = 0x01;

    /// <summary>构造 0x32 正常购买回执（21B）—— 布局见 <see cref="ReplyBuyReceipt"/>。</summary>
    public static byte[] BuildBuyReceipt(byte slot, ReadOnlySpan<byte> appearance15)
    {
        var frame = new byte[BuyReceiptLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyBuyReceipt);
        frame[4] = BuyReceiptFlag;
        frame[5] = slot;
        if (appearance15.Length >= 15)
        {
            appearance15.Slice(0, 15).CopyTo(frame.AsSpan(6, 15));
        }

        return frame;
    }

    // ---- 0x33 Sell ----

    /// <summary>0x33 帧内偏移：源槽号（<c>[3]</c>）。</summary>
    public const int CgOffsetSellSlot = 3;

    /// <summary>0x33 帧内偏移：源存储旗（<c>[4]</c>：1 = 特殊存储 +1288 表 / 0 = 背包）。</summary>
    public const int CgOffsetSellFlag = 4;

    /// <summary>0x33 请求：源槽号 + 源存储旗。最小帧长 5B。</summary>
    public readonly record struct SellRequest(byte Slot, byte Flag);

    /// <summary>解析 <c>C1 &lt;size&gt; 33 …</c>。</summary>
    public static bool TryParseSell(ReadOnlySpan<byte> packet, out SellRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemSell) || packet.Length <= CgOffsetSellFlag)
        {
            return false;
        }

        request = new SellRequest(packet[CgOffsetSellSlot], packet[CgOffsetSellFlag]);
        return true;
    }

    /// <summary>0x33 的槽域门与 0x23 Drop <b>同判据</b>：旗=0 走 Drop 拒绝区公式，旗=1 上限 0x20。</summary>
    public static bool IsRejectedSellSlot(byte slot, byte flag) =>
        flag == 1 ? slot >= 0x20 : IsRejectedDropSlot(slot);

    /// <summary>
    /// ★ 0x33 Sell 结果帧（8B）：<c>0x003008C1</c> → <c>C1 08 30 00</c>。
    /// 一手两态（<c>sub_14039B160:80/:195..196</c>）：<b>拒</b> = [3]=0、[4..7]=0（域门失败 /
    /// 无 NPC / 物品表无售价列）；<b>成</b> = [3]=1、[4..7] = <b>会话金币低 dword</b>
    /// （<c>p[54]</c> = Money@216，卖出后余额）。
    /// </summary>
    public const uint ReplySellResult = 0x003008C1;
    public const int SellResultLength = 8;
    public const byte SellResultReject = 0x00;
    public const byte SellResultAccept = 0x01;

    /// <summary>构造 0x33 Sell 结果帧（8B）—— 布局见 <see cref="ReplySellResult"/>。</summary>
    /// <param name="accepted">[3]：0=拒 / 1=成。</param>
    /// <param name="moneyLowDword">[4..7]：会话金币低 dword（拒时传 0）。</param>
    public static byte[] BuildSellResult(bool accepted, uint moneyLowDword)
    {
        var frame = new byte[SellResultLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplySellResult);
        frame[3] = accepted ? SellResultAccept : SellResultReject;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), moneyLowDword);
        return frame;
    }

    // ---- 0x33 Sell 成功后的 236..238 槽位通知（原版 sub_140393B50 → sub_14039C8A0）----

    /// <summary>高槽卖出通知长度 —— 原版 <c>HIBYTE(v20)</c> = 0x19。</summary>
    public const int SellSlotNotifyLength = 25;

    /// <summary>
    /// 25B <c>C1 19 25 ⟨connHi⟩ ⟨connLo⟩ ⟨15B 外观⟩ ⟨+944⟩ 00 00 ⟨extra LE16⟩</c>。
    /// 一手 <c>sub_14039C8A0:31..39</c>：<c>v20=6593 (C1 19)</c>、<c>v21=37 (0x25)</c>、
    /// <c>[3]=BYTE1(conn)</c>、<c>[4]=conn</c>、外观 <c>[5..19]</c>；<c>sub_140392DA0</c> 后
    /// <c>v24[1]=(16*槽)|((等级-1)/2&amp;0xF)</c> → 帧 <c>[6]</c>（记录 <c>+8</c> = Level）；
    /// <c>v24[15]=sess+944</c>（ElementalAttribute）
    /// → 帧 <c>[20]</c>；<c>v25=0</c> → <c>[22]</c>；<c>v26</c> 默认 <c>0x00FF</c> → 帧 <c>[23..24]</c>。
    /// </summary>
    /// <param name="connectionId">原版 conn 号（帧里只用低 16 位，高字节在前）。</param>
    /// <param name="slot">卖出槽号（236..238）。</param>
    /// <param name="appearance15">312B 记录 <c>EncodeAppearance15</c> 的 15B。</param>
    /// <param name="level">记录 <c>+8</c> 的 u16 等级；原生 <c>(__int16)(等级-1) / 2 &amp; 0xF</c>。</param>
    /// <param name="elementalAttribute">对象 <c>+944</c>（属性表 ElementalAttribute）低字节。</param>
    /// <param name="extra">帧尾 2B：默认 <c>0x00FF</c>；ItemGroup=6 ∧ KindA=106 ∧ 记录[255]!=0xFF 时
    /// 取记录 <c>[276] | [278]&lt;&lt;8</c>（原生 <c>v26</c> 两支）。</param>
    public static byte[] BuildSellSlotNotify25(int connectionId, byte slot, ReadOnlySpan<byte> appearance15,
        ushort level, byte elementalAttribute, ushort extra)
    {
        var frame = new byte[SellSlotNotifyLength];
        frame[0] = 0xC1;
        frame[1] = (byte)SellSlotNotifyLength;
        frame[2] = 0x25;
        frame[3] = (byte)(connectionId >> 8);
        frame[4] = (byte)connectionId;
        if (appearance15.Length >= 15)
        {
            appearance15[..15].CopyTo(frame.AsSpan(5, 15));
        }

        // 原生 (__int16)(等级-1) / 2，向零截断后再 &0xF。
        int packedLevel = (unchecked((short)(level - 1)) / 2) & 0xF;
        frame[6] = (byte)((16 * slot) | packedLevel);
        frame[20] = elementalAttribute;
        frame[21] = 0;
        frame[22] = 0;
        frame[23] = (byte)(extra & 0xFF);
        frame[24] = (byte)(extra >> 8);
        return frame;
    }

    // ---- 0x30/0x32/0x33 NPC 商店帧族（G-34，证据 docs/evidence/gs-shop-2026-10-29/manifest.txt）----

    /// <summary>开店 ① 12B <c>C3 0C B2 00</c> —— <c>[11]</c> = tab 数；<c>[3..10]</c> 原版未写（发 0）。</summary>
    public const int ShopOpenAckLength = 12;

    public static byte[] BuildShopOpenAck(int tabCount)
    {
        var frame = new byte[ShopOpenAckLength];
        frame[0] = 0xC3;
        frame[1] = 0x0C;
        frame[2] = 0xB2;
        frame[0 + 3] = 0x00; // [3] 原版未写
        frame[11] = (byte)Math.Clamp(tabCount, 0, byte.MaxValue);
        return frame;
    }

    /// <summary>开店 ③ 6B <c>C1 06 53 07 02 ⟨税率%⟩</c>（税率源 DS 0x17 未取证 ⇒ 调用方传 0）。</summary>
    public static byte[] BuildShopTax(byte rate) => [0xC1, 0x06, 0x53, 0x07, 0x02, rate];

    /// <summary>
    /// 开店 ② 商品表 <c>C2 ⟨len⟩ 31 00 ⟨件数⟩ ⟨tab⟩ + 件数×16B</c>；
    /// len = 7 + 16×N，每条 = <c>[0] 列表位(0..119) + [1..15] 15B 外观</c>。
    /// </summary>
    public static byte[] BuildShopList(int tab, IReadOnlyList<(int Position, byte[] Appearance15)> items)
    {
        int length = 7 + 16 * items.Count;
        var frame = new byte[length];
        frame[0] = 0xC2;
        frame[1] = (byte)(length >> 8);
        frame[2] = (byte)length;
        frame[3] = 0x31;
        frame[4] = 0x00;
        frame[5] = (byte)Math.Clamp(items.Count, 0, 120);
        frame[6] = (byte)tab;
        for (int i = 0; i < items.Count; i++)
        {
            int offset = 7 + 16 * i;
            frame[offset] = (byte)items[i].Position;
            if (items[i].Appearance15.Length >= 15)
            {
                items[i].Appearance15.AsSpan(0, 15).CopyTo(frame.AsSpan(offset + 1, 15));
            }
        }

        return frame;
    }

    /// <summary>期限商品附加 12B <c>C1 0C D2 22 ⟨idx LE16⟩ ⟨列表位 LE16⟩ ⟨到期 LE32⟩</c>。</summary>
    public static byte[] BuildShopExpiry(int itemIndex, int position, uint expireAt)
    {
        var frame = new byte[12];
        frame[0] = 0xC1;
        frame[1] = 0x0C;
        frame[2] = 0xD2;
        frame[3] = 0x22;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), (ushort)Math.Clamp(itemIndex, 0, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), (ushort)Math.Clamp(position, 0, ushort.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8, 4), expireAt);
        return frame;
    }

    /// <summary>通用金币刷新 22B <c>C3 16 95 FE ?? ?? ?? ⟨金币 BE32⟩ 11×00</c>（金币上限 2e9）。</summary>
    public static byte[] BuildGoldUpdate(uint money)
    {
        var frame = new byte[22];
        frame[0] = 0xC3;
        frame[1] = 0x16;
        frame[2] = 0x95;
        frame[3] = 0xFE;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(7, 4), Math.Min(money, 2_000_000_000u));
        return frame;
    }

    // ---- 0x34 Repair ----

    /// <summary>0x34 帧内偏移：目标槽号（<c>[3]</c>；0xFF = 修理全部）。</summary>
    public const int CgOffsetRepairSlot = 3;

    /// <summary>0x34 帧内偏移：子旗（<c>[4]</c>，透传给修理计价 <c>sub_140393F00</c>）。</summary>
    public const int CgOffsetRepairFlag = 4;

    /// <summary>0x34 请求：目标槽号 + 子旗。最小帧长 5B。</summary>
    public readonly record struct RepairRequest(byte Slot, byte Flag);

    /// <summary>解析 <c>C1 &lt;size&gt; 34 …</c>。</summary>
    public static bool TryParseRepair(ReadOnlySpan<byte> packet, out RepairRequest request)
    {
        request = default;
        if (!IsFrame(packet, CgItemRepair) || packet.Length <= CgOffsetRepairFlag)
        {
            return false;
        }

        request = new RepairRequest(packet[CgOffsetRepairSlot], packet[CgOffsetRepairFlag]);
        return true;
    }

    /// <summary>0x34 槽域门与 0x23 Drop <b>同域</b>（<c>[0xCC,0xEB]∪[0xEF,0xFF]</c>；原版
    /// 以 <c>slot≥0xCC ∧ (u8)(slot+20)&gt;1 ∧ slot≠0xEE</c> 的另一形态排除 236/237/238 三特例槽）。</summary>
    public static bool IsRejectedRepairSlot(byte slot) => IsRejectedDropSlot(slot);

    /// <summary>
    /// ★ 0x34 Repair 回帧（8B，<b>字段拼帧、无 dword 常量</b> —— 这就是当初
    /// 「常量+发送」配对扫描抓不到它的原因）：<c>LOWORD = 2241</c>（C1 08）·
    /// <c>BYTE2 = 24</c>（头码 <b>0x18</b>）· <c>HIDWORD = <b>扣后 Money 余额</b></c>
    /// （<c>sub_140393F00</c> 尾部 <c>return a2[54]</c> —— a2 是 <c>unsigned int*</c>，
    /// a2[54] 即 <c>obj+216</c> 的低 32 位 = **本次扣款后的余额**，shard_015 实读；
    /// 2026-10-31 订正（D8）：此前误把该 dword 当「修理计价」填）。
    /// 外层 <c>sub_14039B930</c> 只在返回值非 0 时发此帧；域门失败发全 0 形态。
    /// </summary>
    public const int RepairResultLength = 8;
    public const byte RepairResultHead = 0x18;

    /// <summary>构造 0x34 Repair 回帧（8B）—— <paramref name="remainingMoney"/> = 扣款后余额 dword（0 = 空/拒形态）。</summary>
    public static byte[] BuildRepairResult(uint remainingMoney)
    {
        var frame = new byte[RepairResultLength];
        frame[0] = 0xC1;
        frame[1] = 0x08;
        frame[2] = RepairResultHead;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), remainingMoney);
        return frame;
    }

    /// <summary>
    /// ★ 第一百二十五轮（0x34 实装刀，反汇编 <c>0x14039425C..0x140394290</c> 一手裁决）：
    /// 计价器 <c>sub_140393F00</c> 成功路径<b>自己再发一帧</b>：8B
    /// <c>C1 08 2A ⟨槽号⟩ ⟨耐久字节⟩ …</c> —— <c>[3]=bpl=槽号</c>、<c>[4]=al=(u8)槽+36 耐久</c>、
    /// <c>[5]=r14b / [6..7]=r14w</c>（音效/特效支参数寄存器）。即单槽成功 = 外层 0x18 帧
    /// （计价）+ 内层 0x2A 帧（落账）顺序各一。
    /// </summary>
    public const byte RepairApplyHead = 0x2A;

    /// <summary>构造修理**落账**帧（8B，<c>C1 08 2A …</c>）——
    /// <paramref name="slot"/> = 目标槽号，<paramref name="durability"/> = 修理后耐久（(u8)截断）。
    /// [5]/[6..7] 的特效支参数重写版置 0（登记偏差）。</summary>
    public static byte[] BuildRepairApply(byte slot, byte durability)
    {
        var frame = new byte[RepairResultLength];
        frame[0] = 0xC1;
        frame[1] = 0x08;
        frame[2] = RepairApplyHead;
        frame[3] = slot;
        frame[4] = durability;
        return frame;
    }

    /// <summary>修理全部（[3]=0xFF）时的槽段上界 —— 一手 :103..131 按 <c>sess+2000</c> 扩展等级：
    /// 0→76 / 1→108 / 2→140 / 3→172 / ≥4→204（与 <c>InventoryGrid.RowsForLevel</c> 同构）。</summary>
    public static int RepairAllSlotLimit(int expansionLevel) => expansionLevel switch
    {
        0 => 76,
        1 => 108,
        2 => 140,
        3 => 172,
        _ => 204,
    };

    // ==================================================================
    //  0x22 金币袋（7183）—— Money@216 的第一条实装资金流
    //  （2026-09-21 第二十四轮；一手 sub_140395E60:436..455）
    // ==================================================================

    /// <summary>金币袋物品主码 = <c>ITEMGET(14, 7) = 7183</c>（一手 <c>(_WORD)n6694 == 7183</c>）。</summary>
    public const ushort GoldBagItemIndex = 7183;

    /// <summary>金币封顶 —— 一手三处改动点各自判顶的同一常数（<c>n2000000000</c>）：
    /// 金币袋累加、Sell 入账、Buy 后店主进账。</summary>
    public const long MoneyCap = 2_000_000_000;

    /// <summary>
    /// 金币袋拾取回帧（22B）：<c>C3 16 95 FE</c> + <b>[7..10] = 金币大端 u32</b>。
    ///
    /// <para>一手 <c>sub_140395E60:449..455</c>：<c>v90[3] = -2</c>（[3]=0xFE，与
    /// <see cref="GetReplyGoldBag"/> 一致）· <c>v92[1..4] = 金币 dword 的
    /// HIBYTE/BYTE2/BYTE1/LOBYTE</c> ⇒ [7]=b3、[8]=b2、[9]=b1、[10]=b0 = **大端**；
    /// v92 基址 = v90+6（rbp-0x7A vs rbp-0x80）⇒ [7..10] 恰与普通外观区 [7..21] 的前 4 字节同位。</para>
    ///
    /// <para>★ 顺带的取证订正（:434..435，v102 = <b>客户端帧</b>）：reply <c>[4] = 帧[3]</c>、
    /// <c>[6] = 帧[4]</c> —— **地面索引回显**（客户端要据此对号是哪一件地面物）。
    /// 此前本仓把 [4..6] 记作「原版未显式初始化」—— [5] 确为栈残留，但 [4]/[6] 是回显。
    /// 本构造器照写；普通 0x22 回帧的回显订正挂账（总账 §三十七）。</para>
    /// </summary>
    public static byte[] BuildGetReplyGoldBag(byte echoFrame3, byte echoFrame4, uint moneyLowDword)
    {
        var frame = new byte[GetReplyLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), ReplyGet);
        frame[3] = GetReplyGoldBag;
        frame[4] = echoFrame3;
        frame[6] = echoFrame4;
        frame[7] = (byte)(moneyLowDword >> 24);
        frame[8] = (byte)(moneyLowDword >> 16);
        frame[9] = (byte)(moneyLowDword >> 8);
        frame[10] = (byte)moneyLowDword;
        return frame;
    }
}

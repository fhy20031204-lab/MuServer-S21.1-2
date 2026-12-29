namespace MuServer.GameServer;

/// <summary>
/// ★ 四件前置① —— <b>防复制门</b>(原版 <c>sub_1404AED80</c>,263 行)的行为兼容实装。
///
/// <para><b>语义(一手伪码,2026-09-20 取证,见 docs/地面物品模型取证_2026-09-20.md §七-①)</b>:
/// 在玩家的<b>随身容器族</b>里扫描同一物品,同一 Serial 命中<b>第 2 处</b> ⇒ 拒绝(报 482),
/// 恰 0/1 处 ⇒ 放行。它<b>不是</b>「槽占用检查」—— 与目标槽无关,纯按物品 Serial 全容器扫,
/// 防的是「同一件物品在容器族里出现两份」的复制形态。</para>
///
/// <para><b>原版扫描面(8 段)</b>与本实装覆盖:</para>
/// <list type="bullet">
/// <item>背包 239 槽(<c>sess+1176</c>,312B/槽)—— ✅ <see cref="InventoryLedger"/> 已建模,本类实扫;</item>
/// <item>本人交易箱 32 槽(<c>+1192</c>)—— <see cref="TradeBox"/> 已建模,与背包共享命中计数;</item>
/// <item>PersonalShop 20×5(<c>+5192</c>,门 <c>+3976==1</c>)—— ✅ 2026-10-31 G-42：接入
/// <see cref="PersonalShopShelfCache.CountSerial"/>（本人已开张摊位的 20×5 物品记录；状态源 = EXDS D8 快照）；</item>
/// <item>Muun 103 槽(<c>+1320</c>)· 32 槽 ×2(<c>+1288/+1248</c>)· GremoryCase 4 类
/// (<c>a1+980</c> 指针,50/150 槽 × 352B,过期槽跳过)· 5×336B(<c>+3968</c>,门 <c>+3976==1</c>)
/// —— ⬜ 重写版会话对象均未建模, 本类<b>不虚构命中</b>,以 <see cref="UnmodelledSegments"/> 显式登记;
/// 容器建模时逐段把扫描回调接进 <see cref="HasDuplicate"/>。</item>
/// </list>
///
/// <para><b>逐槽判据(照抄原版,顺序有意义)</b>:</para>
/// <code>
/// v3 = 0;
/// for i &lt; 239:
///     if (WORD)(槽+6) &lt;= 0x2BFF:          // ItemIndex 有效门(空槽 0xFFFF 自然被排除)
///         v8 = (DWORD)槽;                   // Serial
///         if (v8 != 0 &amp;&amp; v8 == itemId):
///             if (v3 &gt;= 1) return REJECT;   // ★ 第 2 处命中 ⇒ 拒
///             v3++;
/// return ALLOW;
/// </code>
///
/// <para><b>调用侧语义(0x23,原版 L108-111)</b>:门失败(有重复)⇒ <c>return 0</c>
/// —— <b>不回物品族帧</b>;但门内 L88-90 另有客户端提示:
/// <c>sub_1403BBE00(...,482)</c> 取文案 + <c>sub_1403EB490</c> 发 0x0D 帧
/// (★ 2026-10-31 订正:旧注释写「不回任何帧」,与门内这两行不符)。源槽记录 +6 无效
/// (空槽/越界)⇒ 走 LABEL_19 回 5B 拒绝帧。两态不同,接线见
/// <see cref="GameServerHost.HandleItemDrop"/> 与 <see cref="GameServerHost.BuildDuplicateItemNotice"/>。</para>
/// </summary>
internal static class DuplicateItemGuard
{
    /// <summary>扫描槽数 —— 原版 <c>for (i = 0; i &lt; 239; ++i)</c>。</summary>
    public const int ScannedSlotCount = InventoryLedger.SlotCount;

    /// <summary>槽有效门 —— 原版 <c>*(_WORD *)(v7 + v2 + 6) &lt;= 0x2BFFu</c>。</summary>
    public const ushort ItemIndexMax = 0x2BFF;

    /// <summary>拒绝时的客户端提示消息号 —— 原版 <c>sub_1403BBE00(lang, n9, 482)</c>
    /// (n9 = 会话 <c>+3776</c> 语言下标)。</summary>
    public const int RejectMessageCode = 482;

    /// <summary>
    /// 原版扫描面里重写版<b>尚未建模</b>的容器段 —— 逐段登记,建模后接入
    /// (铁律:不虚构命中,也不静默吞掉扫描面)。
    /// </summary>
    public static IReadOnlyList<string> UnmodelledSegments { get; } =
    [
        "vault32@sess+1288 (32×312B)",
        "gremoryCase@sess+980 (4 类, 50/150×352B, 过期槽跳过)",
        "misc5x336@sess+3968 (5×336B, 门 sess+3976==1)",
        "slot32@sess+1248 (32×312B)",
        "muun103@sess+1320 (103×312B)",
    ];

    /// <summary>已接入的额外段（原版扫描面的其余 6 段里只建了这一段）。</summary>
    public static IReadOnlyList<string> ModelledExtraSegments { get; } =
    [
        "personalShop@sess+5192 (20×5 物品记录, 门 sess+3976==1 ⇒ PersonalShopShelfCache.CountSerial)",
    ];

    /// <summary>
    /// 背包与本人交易箱扫描 —— 两段共享命中计数；调用方须持本人 ActionSync。
    /// </summary>
    /// <param name="inventory">背包 239 槽(未装载时调用方应自行短路)。</param>
    /// <param name="serial">被检物品的 32 位 Serial(原版 a2,来自源槽 <c>+0</c>)。</param>
    /// <param name="ownTradeBox">仅本人交易箱；不得传入对方箱或商店缓存。</param>
    /// <param name="extraSegmentHits">已建模的额外容器段（G-42：本人已开张摊位），
    /// 返回该段内同 Serial 的命中数；<c>null</c> = 该段未接线。</param>
    /// <param name="additionalSlots">G-56②：拆成独立数组的第二容器（当前 = 仓库）。
    /// 与本函数其它段<b>共享同一命中计数</b> —— 原版 sub_1404AED80 扫的是整个随身容器族，
    /// 判据只看总命中数（0/1 放行、≥2 拒），把仓库漏在扫描面外会让「背包一份 + 仓库一份」
    /// 只数到 1 处而错误放行。</param>
    /// <returns><c>true</c> = 发现重复(第 2 处命中)⇒ <b>调用方拒绝物品族回帧并补发 482 提示</b>;
    /// <c>false</c> = 0/1 处命中 ⇒ 放行。</returns>
    public static bool HasDuplicate(ItemSlot[] inventory, uint serial, TradeBox? ownTradeBox = null,
        Func<uint, int>? extraSegmentHits = null, ItemSlot[]? additionalSlots = null)
    {
        int hits = 0;
        for (int i = 0; i < ScannedSlotCount; ++i)
        {
            ItemSlot slot = inventory[i];
            if (slot.ItemIndex > ItemIndexMax)
            {
                continue;                       // 原版:(WORD)(槽+6) <= 0x2BFF 才进入比较
            }

            uint candidate = slot.Serial;       // 原版:(DWORD)槽 —— +0,LE 内存序
            if (candidate == 0)
            {
                continue;                       // 原版:if (v8) —— Serial==0 的槽不算命中
            }

            if (candidate != serial)
            {
                continue;
            }

            if (hits >= 1)
            {
                return true;                    // 原版:if (v3 >= 1) ⇒ LABEL_90(报 482, return 0)
            }

            ++hits;                             // 第 1 处命中 ⇒ 继续扫(不提前放行)
        }

        // 调用方持本人 ActionSync，保证背包与本人交易箱构成一致的扫描面。
        if (ownTradeBox is not null)
        {
            foreach (TradeSession.TradeSlotItem? item in ownTradeBox.Snapshot())
            {
                if (item is null || item.ItemIndex > ItemIndexMax || item.Serial == 0
                    || item.Serial != serial)
                {
                    continue;
                }

                if (++hits >= 2)
                {
                    return true;
                }
            }
        }

        // 原版同一函数按固定顺序继续扫其余容器段；判据只看总命中数（0/1 放行，≥2 拒），
        // 故各段扫描先后不影响结果。
        if (extraSegmentHits is not null)
        {
            hits += extraSegmentHits(serial);
        }

        // ★ G-56②（2026-11-04）：仓库数组与背包分家后，三条仓库移动腿此前只把背包
        //   交给本门 ⇒ 同一 Serial 跨「背包 + 仓库」各一份时只数到 1 处，被判放行。
        //   逐槽判据与背包段逐字相同（ItemIndex 有效门 / Serial 非 0 / 命中计数共享）。
        if (additionalSlots is not null)
        {
            for (int i = 0; i < additionalSlots.Length; ++i)
            {
                ItemSlot slot = additionalSlots[i];
                if (slot.ItemIndex > ItemIndexMax || slot.Serial == 0 || slot.Serial != serial)
                {
                    continue;
                }

                if (++hits >= 2)
                {
                    return true;
                }
            }
        }

        return hits >= 2;                       // 原版:return 1
    }
}

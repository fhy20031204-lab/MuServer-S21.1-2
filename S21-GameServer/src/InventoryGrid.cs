namespace MuServer.GameServer;

/// <summary>
/// ★ 四件前置(0x22 入包)—— <b>背包网格系统</b>托管实装
/// (取证:docs/入包网格系统取证_2026-09-20.md;行为逐条对照
/// <c>sub_1403914E0</c> / <c>sub_1403911A0</c> / <c>sub_140390E50</c> 一手伪码)。
///
/// <para><b>模型</b>:背包 8 列 × N 行的网格;槽号 = 格号 + 12(0..11 为装备区,无网格语义);
/// 每格 1 字节(**0xFF = 空**,1 = 占用);物品按 <b>宽×高</b> 占一片区域(槽 = 区域左上角)。</para>
///
/// <para><b>分区行上限</b>(<c>sub_1403914E0</c>/<c>sub_1403911A0</c> 双处印证):
/// 槽 12..75 ⇒ 8 行 · 76..107 ⇒ 12 · 108..139 ⇒ 16 · 140..171 ⇒ 20 · 172..203 ⇒ 24 ·
/// 204..235 ⇒ 28;**236..238 = 特殊三槽,无网格语义**(独立旁证:扩展等级最高行数 24,
/// 网格分配天然扫不到行 28 —— 与 1391CB0 对三槽走独立分支互相印证)。</para>
///
/// <para><b>与原版的等价性声明</b>:</para>
/// <list type="bullet">
/// <item>原版「试占(sub_1403914E0,不写)成功 → 拷贝 → 写占用 1」三步在单线程 GS 内无观察面,
/// 托管版合并为 <see cref="TryAllocate"/>(找位 + 占区写 1 原子完成);</item>
/// <item>原版网格数组按扩展等级重分配;托管版固定最大容量(8×32=256B,覆盖特殊三槽的行 28)
/// + 等级门控制可用行 —— 行为等价,容量差异无观察面(登记);</item>
/// <item>★ 装载期网格重建(DS 回包已有物品如何占用网格)<b>未取证</b> —— 当前装载后网格全空,
/// 与背包账本可能不一致(入包会覆盖)—— 0x22 接线前的强制前置(登记)。</item>
/// </list>
/// </summary>
internal sealed class InventoryGrid
{
    /// <summary>网格列数 —— 原版全部循环 <c>n8 &lt; 8</c>。</summary>
    public const int Columns = 8;

    /// <summary>
    /// 网格容量行数 —— 覆盖最大分区行上限 28 + 特殊三槽所在行;
    /// ★ 原版数组实际长度未取证,取 32 保证 236..238 的占用写不越界(登记)。
    /// </summary>
    public const int MaxRows = 32;

    /// <summary>槽号 = 格号 + 12(0..11 装备区)。</summary>
    public const int FirstSlot = 12;

    /// <summary>特殊三槽起始 —— 无网格语义(1391CB0 走独立分支)。</summary>
    public const int SpecialSlotFirst = 236;

    /// <summary>空格哨兵 —— 原版 <c>== 0xFF</c> 判空、写 1 占用、写 255(0xFF)清除。</summary>
    public const byte CellFree = 0xFF;

    public const byte CellOccupied = 1;

    private readonly byte[] _cells = new byte[Columns * MaxRows];

    public InventoryGrid()
    {
        Array.Fill(_cells, CellFree);
    }

    /// <summary>清空全部占用（<b>仅供自检造夹具</b>，生产路径无调用者 —— 与 <see cref="ItemSlot.SetDword"/>
    /// 同款 internal 缝纪律）。</summary>
    internal void ResetForTest() => Array.Fill(_cells, CellFree);

    /// <summary>扩展等级 → 可用行数(原版 <c>sess+2000</c> 的四处同款映射)。</summary>
    public static int RowsForLevel(int level) => level switch
    {
        0 => 8,
        1 => 12,
        2 => 16,
        3 => 20,
        _ => 24,
    };

    /// <summary>槽号 → 该槽域的行上限(236..238 无网格语义,返回容量上限)。</summary>
    public static int RowLimitForSlot(int slot) => slot switch
    {
        < 76 => 8,
        < 108 => 12,
        < 140 => 16,
        < 172 => 20,
        < 204 => 24,
        < 236 => 28,
        _ => MaxRows,
    };

    /// <summary>格是否为空(原版 <c>== 0xFF</c>)。</summary>
    public bool IsCellFree(int cell) => _cells[cell] == CellFree;

    /// <summary>
    /// 在 <c>Columns × RowsForLevel(level)</c> 的格位域内数空格 —— 原版 <c>CGMiningStartRecv</c> 的
    /// <c>for (i = 0; i &lt; n160; ++i) if (*(BYTE*)(i + *(QWORD*)(obj+1184)) != 0xFF) free++</c>，
    /// 其中 <c>n160 = 64/96/128/160/192</c> 由 <c>ExtInventory(+2000)</c> 0..4 选，正等于本类的
    /// <c>8 × RowsForLevel</c>。域外的格不计（与原生同界）。
    /// </summary>
    public int CountFreeCells(int level)
    {
        int domain = Columns * RowsForLevel(level);
        int free = 0;
        for (int cell = 0; cell < domain; cell++)
        {
            if (_cells[cell] == CellFree) free++;
        }

        return free;
    }

    /// <summary>
    /// ★ 入包分配 —— <c>sub_140391710</c> 的扫描循环 + <c>sub_1403914E0</c> 试占 + 占区写 1。
    /// 扫描顺序:行优先(行 0 的列 0..7 → 行 1 …),与原版一致。
    /// </summary>
    /// <param name="width">物品占格宽(原版 544B 表 +32;★ 数据源未建模,调用方提供)。</param>
    /// <param name="height">物品占格高(表 +36)。</param>
    /// <param name="level">扩展等级(原版 sess+2000)。</param>
    /// <returns>背包槽号;放不下(或参数非法)⇒ -1(客户端帧中即 0xFF = inventory full)。</returns>
    public int TryAllocate(int width, int height, int level)
    {
        if (width <= 0 || height <= 0 || width > Columns)
        {
            return -1;                           // 原版:列+宽 > 8 / 高 ≤ 0 直接 -1
        }

        int rows = RowsForLevel(level);
        for (int row = 0; row < rows; ++row)
        {
            for (int col = 0; col < Columns; ++col)
            {
                int cell = col + (Columns * row);
                if (_cells[cell] != CellFree)
                {
                    continue;
                }

                int slot = TryOccupyRegion(cell, col, row, width, height);
                if (slot >= 0)
                {
                    FillRegion(col, row, width, height, CellOccupied);
                    return slot;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// 试占 —— <c>sub_1403914E0</c>:分区行上限 + 列/行越界 + w×h 全格空闲检查;
    /// **不写占用表**(原版同;写入由调用方经 <see cref="FillRegion"/>,托管版在
    /// <see cref="TryAllocate"/> 内原子完成)。
    /// </summary>
    /// <returns>背包槽号(格号 + 12);放不下 -1。</returns>
    public int TryOccupyRegion(int cell, int col, int row, int width, int height)
    {
        int slot = cell + FirstSlot;
        int limit = RowLimitForSlot(slot);
        if (col + width > Columns)
        {
            return -1;                           // 原版:n8_1 = n8 + a5 > 8 ⇒ -1
        }

        if (slot < SpecialSlotFirst && row + height > limit)
        {
            return -1;                           // 原版:a4 + a6 > 行上限 ⇒ -1
        }

        for (int r = 0; r < height; ++r)
        {
            for (int c = 0; c < width; ++c)
            {
                if (_cells[col + c + (Columns * (row + r))] != CellFree)
                {
                    return -1;                   // 原版:任一格非 0xFF ⇒ -1
                }
            }
        }

        return slot;
    }

    /// <summary>占用区写 1 —— <c>sub_1403911A0</c> 的 a4=1 形态。</summary>
    public void FillRegion(int col, int row, int width, int height, byte value = CellOccupied)
    {
        for (int r = 0; r < height; ++r)
        {
            for (int c = 0; c < width; ++c)
            {
                _cells[col + c + (Columns * (row + r))] = value;
            }
        }
    }

    /// <summary>
    /// 按槽号占格（<c>sub_1403911A0</c> 的槽参数形态）：格换算 + 行上限门 + w×h 写 1。
    /// 与 <see cref="Release"/> 同款的格换算与门；**不试占**（原版语义 = 照写）。
    /// </summary>
    /// <returns>false = 槽在网格域外（0..11 装备区 / 越界），原版同样原样返回不动。</returns>
    public bool OccupyForSlot(int slot, int width, int height)
    {
        // ★ 2026-10-31 补（C22）：上界门与 <see cref="Release"/> 的 `(unsigned)(slot-12) > 0xE2`
        //   对称 —— 此前缺它，slot≥268 会算出 row≥32 直接越出 8×32 网格写越界。
        if (slot < FirstSlot || slot - FirstSlot > 0xE2 || width <= 0 || height <= 0 || width > Columns)
        {
            return false;
        }

        int col = (slot - FirstSlot) % Columns;
        int row = (slot - FirstSlot) / Columns;
        if (slot < SpecialSlotFirst && row + height > RowLimitForSlot(slot))
        {
            return false;                    // 原版:a4 + a6 > 行上限 ⇒ 原样返回(不写)
        }

        FillRegion(col, row, width, height, CellOccupied);
        return true;
    }

    /// <summary>
    /// ★ 装载期网格重建（2026-09-20）—— DS 选角回包装载背包（239 槽账本）后，
    /// 按账本把已有物品的宽×高占区写进网格，维持「网格 ⇔ 账本」一致性不变量。
    ///
    /// <para><b>为什么需要（取证链）</b>：原版 3911A0 的 xref 全查（IDA MCP py_eval
    /// XrefsTo）只有 4 个<b>运行时</b>调用者（入包/指定槽入包/Use 消耗/移动），
    /// 装载器 <c>sub_140405210</c> 与选角回包处理器 <c>DGCharacterInfoRecv</c>
    /// <b>均不碰网格</b> —— 「装载期显式重建」在静态层面不存在（排除法）。
    /// 原版如何保证「0x22 不覆盖装载来的已有物品」静态未闭环（live RPM 挂账，
    /// 见 <c>docs/入包网格系统取证_2026-09-20.md</c> §五）。</para>
    ///
    /// <para><b>重写版的处置</b>：网格是<b>内部实现</b>（原版 = 随对象生命周期的
    /// 持久字节数组；重写版 = 装载时从账本重建）。可观察行为与原版一致
    /// （0x22 永不覆盖已有物品 —— 原版能正常运营，该不变量必然成立），
    /// 内部路径不同已登记，不伪造任何外部数据。</para>
    /// </summary>
    /// <param name="slots">已装载的 239 槽背包账本。</param>
    /// <param name="table">544B 物品表（宽高列）；未命中 ⇒ 该槽不占格 + 告警（原版装载
    /// 无此问题——原版表必装载；重写版缺表时保持空格并 Warn，行为 = 该槽可被入包覆盖，登记）。</param>
    /// <param name="warn">缺表告警回调（通常为 <c>_log.Warn</c>）。</param>
    /// <returns>重建占格的槽数（不含装备区 0..11 与特殊三槽 236..238 —— 原版无网格语义）。</returns>
    public int RebuildFromInventory(ItemSlot[] slots, ItemTable table, Action<string>? warn)
    {
        int rebuilt = 0;
        int last = Math.Min(slots.Length, SpecialSlotFirst);   // 236：特殊三槽无网格语义
        for (int slot = FirstSlot; slot < last; ++slot)
        {
            ItemSlot record = slots[slot];
            if (record.IsEmpty)
            {
                continue;
            }

            if (!table.TryGetSize(record.ItemIndex, out int width, out int height))
            {
                // ★ 2026-11-03（高/危报告 InventoryGrid.cs:220）：缺项槽**不能留空格**。
                //   此前 continue ⇒ 该槽网格位保持空闲，后续 0x22 入包的 TryAllocate 会把同格判为空位
                //   并覆盖 ⇒ 账本里原有物品被顶掉且无补偿。原版表必装载、不存在该路径；重写版缺表时
                //   按「最保守占位」处理：占住该槽自身那一格（1×1），至少让「同槽入包」不再被当成空位。
                //   ⚠ 若真实物品是 2×2 以上，仍可能有相邻格被误分配 —— 这是「缺表」这条降级路径的
                //   剩余风险，已在计数面上可见（UnresolvedSlots），不对外声称已闭合。
                warn?.Invoke(
                    $"[InventoryGrid] 重建:槽 {slot} 物品主码 0x{record.ItemIndex:X4} 不在物品表 " +
                    "⇒ 按 1×1 保守占位（缺表降级路径，见 UnresolvedSlots）");
                if (OccupyForSlot(slot, 1, 1))
                {
                    UnresolvedSlots++;
                    rebuilt++;
                }

                continue;
            }

            OccupyForSlot(slot, width, height);
            rebuilt++;
        }

        return rebuilt;
    }

    /// <summary>
    /// ★ 2026-11-03：重建时「物品表缺项」的槽数 —— 这些槽按 1×1 保守占位
    /// （见 <see cref="RebuildFromInventory"/> 的缺表分支），是缺表降级路径的可见面。
    /// </summary>
    internal int UnresolvedSlots { get; private set; }

    /// <summary>
    /// 释放 —— <c>sub_1403911A0</c> 的 a4=255(0xFF) 形态:槽域内按 w×h 清区。
    ///
    /// <para>★ 2026-09-20 补齐原版的三道<b>提前返回</b>（一手反汇编 <c>0x1403911A0</c>）——
    /// 原版命中任一条即<b>原样返回、不清格</b>；此前托管版无脑清区，既有行为差异，
    /// 也有越界风险（<c>slot ≥ 268</c> 会算出 row ≥ 32 直接越出 256B 网格数组）：</para>
    /// <list type="number">
    /// <item><c>slot - 12 &gt; 0xE2</c>（即槽 &gt; 238）；</item>
    /// <item><c>col + width &gt; 8</c>；</item>
    /// <item><c>row + height &gt; 分区行上限</c>（仅槽 &lt; 236 —— 原版特殊三槽无此门）。</item>
    /// </list>
    /// </summary>
    /// <returns>false = 槽号在网格域之外、或区域越界；原版同样原样返回不动。</returns>
    public bool Release(int slot, int width, int height)
    {
        if (slot < FirstSlot || width <= 0 || height <= 0 || width > Columns)
        {
            return false;
        }

        if (slot - FirstSlot > 0xE2)
        {
            return false;                        // 原版:(unsigned)(n0xB - 12) > 0xE2 ⇒ 原样返回
        }

        int col = (slot - FirstSlot) % Columns;
        int row = (slot - FirstSlot) / Columns;
        if (col + width > Columns)
        {
            return false;                        // 原版:n8_1 = n8 + a5 > 8 ⇒ 原样返回
        }

        if (slot < SpecialSlotFirst && row + height > RowLimitForSlot(slot))
        {
            return false;                        // 原版:a4 + a6 > 行上限 ⇒ 原样返回
        }

        FillRegion(col, row, width, height, CellFree);
        return true;
    }

    /// <summary>
    /// ★ 按槽记录释放（2026-09-20，Grid.Release 接线用）—— 复刻原版 <c>sub_1403911A0</c>
    /// 的<b>内部查表</b>：宽高<b>不是调用方入参</b>，原版自己按「槽记录 <c>+6</c> 的主码」
    /// 查 544B 物品表的 <c>+32/+36</c>（一手反汇编 <c>0x1403911e2</c>..<c>0x140391256</c>）。
    /// 托管版把这一步收进本方法，使调用点与原版一样<b>只传槽号 + 记录</b>。
    ///
    /// <para><b>一处与原版同形的失败语义</b>：主码查不到表项（主码 &gt; 0x2BFF 或表未装载）
    /// ⇒ 原版<b>提前 return、不清格</b>，占格残留 —— 这是原版行为，不是新缺口，
    /// 故此处同样<b>不释放</b>并告警，不擅自"补清"。</para>
    /// </summary>
    /// <returns>true = 真的清了格。</returns>
    public bool ReleaseByRecord(int slot, ItemSlot record, ItemTable table, Action<string>? warn = null)
    {
        if (!table.TryGetSize(record.ItemIndex, out int width, out int height))
        {
            warn?.Invoke(
                $"[InventoryGrid] 释放:槽 {slot} 物品主码 0x{record.ItemIndex:X4} 不在物品表 " +
                "⇒ 原版同形提前返回，占格不清（登记）");
            return false;
        }

        return Release(slot, width, height);
    }

    /// <summary>
    /// 「放得下吗」—— <c>sub_140390E50/0F50</c> 的布尔语义(全网格扫描,**不改变状态**)。
    /// </summary>
    public bool CanFit(int width, int height, int level)
    {
        int rows = RowsForLevel(level);
        for (int row = 0; row < rows; ++row)
        {
            for (int col = 0; col < Columns; ++col)
            {
                if (_cells[col + (Columns * row)] == CellFree && TryOccupyRegion(col + (Columns * row), col, row, width, height) >= 0)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

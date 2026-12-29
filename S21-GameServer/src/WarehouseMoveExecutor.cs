namespace MuServer.GameServer;

/// <summary>
/// ★ <b>0x24 旗 2 —— 仓库取放执行器</b>（P0-6，2026-10-29）。
///
/// <list type="bullet">
/// <item><b>背包→仓库</b> <c>sub_140395740</c>：源域门 + 扩展行门（<c>sess+2000</c>）+
/// 仓槽 <c>&lt; 0xF0</c> + 扩展仓（<c>≥ 0x78</c> 需 <c>sess+2004 ≥ 1</c>）⇒ 主码有效 ⇒
/// LuckyItem 树 <c>i_34</c> 命中拒（<see cref="LuckyItemTable"/>）⇒ <c>+230</c> 时效物品拒 ⇒ 防复制 <c>sub_1404AED80</c> ⇒
/// <c>sub_140392970</c> 插入（目标空 + 8 列栅格）；成功后清源记录并重算。
/// 尾部 <c>sub_140392970</c> 内的「25 类宠物清五槽」支未建模（登记）。</item>
/// <item><b>仓库→背包</b> <c>sub_140394B80</c>：仓槽 <c>&lt; 0xF0</c> + 目标域门 + 扩展行门 +
/// 扩展仓门 ⇒ <b>取件手续费门</b>（<c>sub_1404B9DF0</c>，角色钱与仓库钱都不足 ⇒ 拒）⇒
/// 防复制 ⇒ 可堆叠类 <c>+248==1</c> 拒 ⇒ 22 类耐久 254 封印拒 ⇒ <c>sub_140390730</c> 目标槽门
/// ⇒ <c>sub_1403918E0</c> 入包（<see cref="ItemMoveExecutor.TryPlaceIntoInventory"/>）⇒
/// 清仓槽 ⇒ 扣费（角色钱优先，否则仓库钱）+ 重算。</item>
/// <item><b>仓内移动</b>（<c>sFlag==2 ∧ tFlag==2</c>）：双槽 <c>&lt; 0xF0</c>、目标扩展仓门、
/// 异槽、防复制 ⇒ 插入目标（目标空 + 栅格）⇒ 清源。</item>
/// </list>
///
/// <para><b>已登记偏差</b>：① LuckyItem 树（<c>i_34</c>）已由 <see cref="LuckyItemTable"/> 装载并接入
/// 存入门；缺件时该门静默失效（启动 Warn）；② 25 类宠物存仓时的
/// 五宠物槽清理（<c>sub_14040FE50/sub_140412530</c>）未建模；③ 审计 <c>sub_1404BF730</c>
/// 降级为日志、26B 视口广播不发送（无视口模型）；④ 防复制扫背包 + 本人交易窗 + **本人已开张摊位段**（2026-11-01 R160 补齐三腿的 `extraDupHits`，与 0x23/0x24-背包/交易三条腿同口径；G-42 余下 5 段容器仍未建模）。</para>
/// </summary>
internal static class WarehouseMoveExecutor
{
    /// <summary>仓槽可用门：<c>slot &lt; 0xF0</c>；<c>slot ≥ 0x78</c> 还要求扩展仓等级 ≥ 1。</summary>
    public static bool IsSlotUsable(int slot, int extWarehouse) =>
        slot >= 0 && slot <= WarehouseProtocol.SlotMax
        && (slot < WarehouseProtocol.ExtSlotFirst || extWarehouse >= 1);

    /// <summary>
    /// 背包→仓库（<c>sub_140395740</c>）。成功时已把记录写入仓库槽并清空背包源槽；
    /// 调用方负责回帧、重算与审计日志。
    /// </summary>
    public static bool TryStore(
        ClientSession session,
        ItemSlot[] warehouse,
        ushort sourceSlot,
        ushort warehouseSlot,
        ItemTable table,
        int extWarehouse,
        TradeBox? ownTradeBox,
        Func<uint, int>? extraDupHits = null,
        Action<string>? info = null,
        Action<string>? warn = null)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null) return false;

        if (!ItemMoveExecutor.IsSlotInDomain(sourceSlot)) return false;
        if (!ItemMoveExecutor.PassesExpansionGate(sourceSlot, session.InventoryLevel)) return false;
        if (!IsSlotUsable(warehouseSlot, extWarehouse)) return false;

        ItemSlot record = inventory[sourceSlot];
        ushort movedIndex = record.ItemIndex;
        if (movedIndex > ItemTable.ItemIndexMax) return false;

        // 原生 sub_140395740:66..78 —— 主码有效后立刻查 LuckyItem 树 i_34，命中 ⇒ -1。
        if (LuckyItemTable.IsLuckyItem(movedIndex))
        {
            warn?.Invoke(
                $"[ItemMove][Warehouse] session {session.Id}: item 0x{movedIndex:X4} 命中 LuckyItem(i_34) ⇒ 不可存仓");
            return false;
        }

        if (record.GetByte(230) != 0) return false;
        // G-56②：仓库自身也必须进防复制扫描面（与背包共享命中计数）。
        if (DuplicateItemGuard.HasDuplicate(inventory, record.Serial, ownTradeBox, extraDupHits, warehouse))
        {
            warn?.Invoke(
                $"[ItemMove][Warehouse] session {session.Id}: slot {sourceSlot} serial 0x{record.Serial:X8} " +
                $"防复制门命中（DuplicateItemGuard.RejectMessageCode={DuplicateItemGuard.RejectMessageCode}）⇒ 拒");
            return false;
        }

        if (!warehouse[warehouseSlot].IsEmpty) return false;
        table.TryGetSize(movedIndex, out int width, out int height);
        if (!WarehouseProtocol.IsRegionFree(warehouse, table, warehouseSlot, width, height)) return false;

        warehouse[warehouseSlot].CopyFrom(record.Raw);
        session.Grid.ReleaseByRecord(sourceSlot, record, table, warn);
        inventory[sourceSlot].ClearInPlace();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
        info?.Invoke(
            $"[ItemMove][Warehouse] session {session.Id}: inventory {sourceSlot} → warehouse {warehouseSlot} " +
            $"item 0x{movedIndex:X4} ({width}×{height}) ⇒ 存入（审计：sub_1404BF730 降级为日志）");
        return true;
    }

    /// <summary>
    /// 仓库→背包（<c>sub_140394B80</c>）。成功时记录已入包、仓槽已清空；扣费由调用方执行。
    /// </summary>
    public static bool TryWithdraw(
        ClientSession session,
        ItemSlot[] warehouse,
        int warehouseMoney,
        ushort warehouseSlot,
        ushort targetSlot,
        ItemTable table,
        int fee,
        TradeBox? ownTradeBox,
        Func<uint, int>? extraDupHits = null,
        Action<string>? info = null,
        Action<string>? warn = null)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null) return false;

        if (!IsSlotUsable(warehouseSlot, session.Attributes?.ExtWarehouse ?? 0)) return false;
        if (!ItemMoveExecutor.IsSlotInDomain(targetSlot)) return false;
        if (!ItemMoveExecutor.PassesExpansionGate(targetSlot, session.InventoryLevel)) return false;
        if (session.Money < fee && warehouseMoney < fee) return false;

        ItemSlot record = warehouse[warehouseSlot];
        ushort movedIndex = record.ItemIndex;
        if (movedIndex > ItemTable.ItemIndexMax) return false;
        if (DuplicateItemGuard.HasDuplicate(inventory, record.Serial, ownTradeBox, extraDupHits, warehouse))
        {
            warn?.Invoke(
                $"[ItemMove][Warehouse] session {session.Id}: warehouse {warehouseSlot} serial 0x{record.Serial:X8} " +
                $"防复制门命中 ⇒ 拒");
            return false;
        }

        if (ItemMoveExecutor.IsStackMoveType(table, movedIndex) && record.GetByte(248) == 1) return false;
        if (ItemMoveExecutor.IsItemGroupLowByte(table, movedIndex, 22)
            && record.Durability == ItemMoveExecutor.SealedDurability) return false;

        if (!ItemMoveExecutor.PassesTargetSlotGate(record, targetSlot, table, session, inventory, out string? reason))
        {
            if (reason is not null) info?.Invoke($"[ItemMove][Warehouse] session {session.Id}: target {targetSlot} ⇒ {reason}");
            return false;
        }

        if (!ItemMoveExecutor.TryPlaceIntoInventory(
                session, inventory, record.Raw, movedIndex, targetSlot, table, info))
        {
            return false;
        }

        warehouse[warehouseSlot].ClearInPlace();
        info?.Invoke(
            $"[ItemMove][Warehouse] session {session.Id}: warehouse {warehouseSlot} → inventory {targetSlot} " +
            $"item 0x{movedIndex:X4} fee={fee} ⇒ 取出");
        return true;
    }

    /// <summary>仓内移动（<c>sFlag==2 ∧ tFlag==2</c>，原版 <c>sub_140397580</c> 内联支）。</summary>
    public static bool TryRearrange(
        ClientSession session,
        ItemSlot[] warehouse,
        ushort sourceSlot,
        ushort targetSlot,
        ItemTable table,
        int extWarehouse,
        TradeBox? ownTradeBox,
        Func<uint, int>? extraDupHits = null,
        Action<string>? info = null,
        Action<string>? warn = null)
    {
        if ((uint)sourceSlot >= WarehouseProtocol.ItemCount) return false;
        if (!IsSlotUsable(targetSlot, extWarehouse) || sourceSlot == targetSlot) return false;

        ItemSlot record = warehouse[sourceSlot];
        ushort movedIndex = record.ItemIndex;
        if (movedIndex > ItemTable.ItemIndexMax) return false;
        if (DuplicateItemGuard.HasDuplicate(session.Inventory ?? [], record.Serial, ownTradeBox, extraDupHits, warehouse))
        {
            warn?.Invoke($"[ItemMove][Warehouse] session {session.Id}: rearrange {sourceSlot} 防复制门命中 ⇒ 拒");
            return false;
        }

        if (!warehouse[targetSlot].IsEmpty) return false;
        table.TryGetSize(record.ItemIndex, out int width, out int height);
        if (!WarehouseProtocol.IsRegionFree(warehouse, table, targetSlot, width, height, ignoreSlot: sourceSlot))
            return false;

        warehouse[targetSlot].CopyFrom(record.Raw);
        warehouse[sourceSlot].ClearInPlace();
        info?.Invoke(
            $"[ItemMove][Warehouse] session {session.Id}: warehouse {sourceSlot} → {targetSlot} " +
            $"item 0x{movedIndex:X4} ⇒ 仓内移动");
        return true;
    }
}

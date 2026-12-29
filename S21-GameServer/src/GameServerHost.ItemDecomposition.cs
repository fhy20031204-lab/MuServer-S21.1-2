namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// CG <b>0x35</b> 物品分解（原版分发器 <c>case 53</c> → <c>sub_1402448D0</c>，
    /// 执行体 <c>sub_140244230</c>，表 <see cref="ItemDecompositionTable"/>）。
    ///
    /// <para>请求 <c>[3]</c> = 槽、<c>[4]</c> = 费用档；回 <b>12B</b>
    /// <c>C1 0C 35 ⟨success⟩ ⟨resultIndex⟩ ⟨count⟩</c>，成功时先发 <b>5B</b>
    /// <c>C1 05 28 ⟨slot⟩ 01</c> 并清源槽。</para>
    ///
    /// <para><b>原生门序</b>（本函数按现码逐条）：五重门 → <c>+5696</c> 事务 →
    /// <c>+5360</c> 反重复 → <c>+5192</c> 商店请求 → 槽域 12..238 → 防复制
    /// <c>sub_1404AED80</c> → <c>i_34</c> 衰减清单未命中 → <c>sub_1402446F0</c> 资格 0 →
    /// 分类查表 → Zen → roll 0..9999 → 结果索引。</para>
    ///
    /// <para><b>诚实边界</b>：① <c>obj+5360</c> 反重复会话态未建模 ⇒ 按未置位处理；
    /// ② 防复制覆盖背包/本人交易箱/本人已开张摊位（G-42 其余段未建模）；
    /// ③ 部署表 <c>ItemBagMode=0</c>，非 0 支（事件袋 + 目的地 255）未接，遇到时**不消耗**并回失败；
    /// ④ 末尾 <c>sub_1401AC690(obj+668, obj, 12, 1)</c> 的任务/事件计数腿未建模。</para>
    ///
    /// <para><b>G-47 受理/回退（2026-11-02）</b>：整段持 <see cref="ClientSession.ActionSync"/>；
    /// 整批取号在扣 Zen / 清源槽<b>之前</b>原子受理，首件发送失败 ⇒ 撤销批次并置不确定态，
    /// 角色状态不动；<c>AcquisitionCount&gt;1</c> 走 Batch 队列由 DS 回程续发。仍开：
    /// ① DS 已受理但回帧超时 / 回 <c>serial=0</c> / 背包放不下时，本栈不回滚源件与 Zen
    /// （原版本地队列同样不回滚，属同形损失面）；② 客户端在回帧前断线，物品随会话清理丢失。</para>
    /// </summary>
    private void HandleItemDecomposition(ClientSession session, ReadOnlySpan<byte> frame)
    {
        // G-47：入口与 DS 回程（HandleItemSerialReply）/断线清理共用会话锁，
        // 校验、取号受理与扣减必须在同一临界区，否则回程可插进「已扣 Zen、未发请求」窗口。
        lock (session.ActionSync)
        {
            HandleItemDecompositionLocked(session, frame);
        }
    }

    private void HandleItemDecompositionLocked(ClientSession session, ReadOnlySpan<byte> frame)
    {
        void Fail(string reason)
        {
            _log.Info($"[ItemDecomposition] session {session.Id}: {reason} ⇒ 12B fail");
            _ = SendToClientAsync(session, ItemDecompositionProtocol.BuildReply(false, 0, 0));
        }

        if (!ItemDecompositionProtocol.TryParse(frame, out byte slot, out byte costMode))
        {
            Fail($"帧长 {frame.Length}B < {ItemDecompositionProtocol.MinimumLength}");
            return;
        }

        if (!session.CanActInGame())
        {
            Fail("五重门拒绝");
            return;
        }

        uint interfaceWord = session.InterfaceWord;
        if ((interfaceWord & 3) != 0 && (interfaceWord & 0xFFC0) != 0xC0)
        {
            Fail($"InterfaceWord=0x{interfaceWord:X8} 非空闲态");
            return;
        }

        if (_objectTable?.GetUser(session.Id) is not { } entity)
        {
            Fail("对象不存在");
            return;
        }

        if (GetGoInt(entity, "PShopOpen") != 0 || GetGoInt(entity, "ChaosLock") != 0)
        {
            Fail("个人商店/合成锁占用");
            return;
        }

        if (session.RestoreTransactionInFlight || IsAnyShopRequestPending(session))
        {
            Fail("事务/商店请求在途");
            return;
        }

        if (slot < 12 || slot > 238)
        {
            Fail($"槽 {slot} 越域 12..238");
            return;
        }

        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null || slot >= inventory.Length)
        {
            Fail("背包未装载");
            return;
        }

        ItemSlot source = inventory[slot];
        if (source.ItemIndex > ItemTable.ItemIndexMax)
        {
            Fail($"槽 {slot} 为空/主码非法");
            return;
        }

        uint serial = source.Serial;
        // G-47：三段查重 —— 背包 + 本人交易箱 + 本人已开张摊位（原版 sub_1404AED80 扫描面）。
        TradeSession? ownTrade = _tradeSessions.FindByParticipant(session.Id);
        if (serial == 0 || DuplicateItemGuard.HasDuplicate(inventory, serial,
                ownTrade is null ? null : BoxOf(ownTrade, session.Id),
                s => PersonalShopDuplicateHits(session, s)))
        {
            Fail($"Serial={serial} 为零或跨容器重复（背包/本人交易箱/本人摊位）");
            return;
        }

        if (LuckyItemTable.IsLuckyItem(source.ItemIndex))
        {
            Fail($"0x{source.ItemIndex:X4} 在 i_34 衰减清单");
            return;
        }

        ItemTable table = _itemTable;
        int category = ItemDecompositionPolicy.Category(source, table);
        if (category == 0)
        {
            Fail($"0x{source.ItemIndex:X4} 不属于可分解类");
            return;
        }

        int reject = ItemDecompositionPolicy.RejectCode(source, table);
        if (reject != 0)
        {
            Fail($"sub_1402446F0 拒因 {reject}（kind={category}）");
            return;
        }

        if (!ItemDecompositionTable.Current.TryGetByKind(category, out ItemDecompositionTable.Row row))
        {
            Fail($"分解表无 ItemKind={category}");
            return;
        }

        if (row.ItemBagMode != 0)
        {
            // 部署件 5 行全为 0；非 0 支要事件袋 roll + 目的地 255，未建模 ⇒ 不扣件。
            Fail($"ItemKind={category} ItemBagMode={row.ItemBagMode} 未建模");
            return;
        }

        int cost = costMode switch
        {
            1 => row.NeedMoneyManual,
            2 => row.NeedMoneyAuto,
            _ => 0,
        };
        if (session.Money < cost)
        {
            Fail($"Zen {session.Money} < {cost}");
            return;
        }

        int roll = Random.Shared.Next(10000);
        int resultIndex = ItemDecompositionPolicy.SelectResult(row, roll);
        if (resultIndex < 0 || resultIndex > ItemTable.ItemIndexMax
            || table.Find((ushort)resultIndex) is null)
        {
            Fail($"roll={roll} 未命中有效结果 ({resultIndex})");
            return;
        }

        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            Fail("DataServer 不可用 ⇒ 不扣件");
            return;
        }

        if (row.AcquisitionCount <= 0 || row.AcquisitionCount > ItemSerialRequests.BatchCapacity)
        {
            Fail($"AcquisitionCount={row.AcquisitionCount} 无法受理（1..{ItemSerialRequests.BatchCapacity}）");
            return;
        }

        // G-47：在扣 Zen / 清源槽之前原子受理整批取号；发送失败 ⇒ 整批撤销且不改角色状态。
        // 多产物走已有 Batch 队列：首件现在发，其余由 DS 回程的 ContinueItemSerialBatch 续发。
        var drops = new List<ItemSerialProtocol.Drop>(row.AcquisitionCount);
        for (int i = 0; i < row.AcquisitionCount; i++)
        {
            drops.Add(new ItemSerialProtocol.Drop(
                resultIndex, 0, 0, 0, 0, 0,
                ItemSerialProtocol.InventoryDestination, 0, 0, -1, 0,
                SpecialOption: 0xFF));
        }

        if (!_itemSerialRequests.TryBeginExclusiveBatch(session, drops, _itemTable,
                unchecked((uint)Environment.TickCount64), out var pending) || pending is null)
        {
            Fail("取号通道在途/不确定或队列已满 ⇒ 原子拒受理");
            return;
        }

        if (!ds.TrySendToUpstream(pending.Request))
        {
            _itemSerialRequests.Cancel(session); // 未知送达 ⇒ 置不确定态，不重试
            Fail("取号请求发送失败 ⇒ 原子回退（未扣 Zen/未清槽）");
            return;
        }

        // 原生顺序：扣 Zen → 清源槽 → 5B C1 05 28 → 取号造物（异步）→ 12B 回帧。
        session.Money -= cost;
        if (session.Grid is { } grid)
        {
            grid.ReleaseByRecord(slot, source, table, _log.Warn);
        }

        inventory[slot] = ItemSlot.CreateCleared();
        InventoryLedger.RebuildEquipmentOccupiedFlags(inventory, entity);
        if (session.SummonRefs.ClearReferenceForSlot(slot, out int removedGroup))
        {
            _log.Info($"[ItemDecomposition] session {session.Id}: 槽 {slot} 三元组组 {removedGroup} 已清");
        }

        _ = SendToClientAsync(session, ItemFamilyProtocol.BuildUseSuccess(slot));

        _ = SendToClientAsync(
            session,
            ItemDecompositionProtocol.BuildReply(true, resultIndex, row.AcquisitionCount));

        _log.Info($"[ItemDecomposition] session {session.Id}: slot={slot} kind={category} " +
            $"cost={cost} roll={roll} result=0x{resultIndex:X4} count={row.AcquisitionCount} " +
            $"requested={row.AcquisitionCount}");
    }
}
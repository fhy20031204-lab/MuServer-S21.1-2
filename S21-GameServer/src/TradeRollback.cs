namespace MuServer.GameServer;

/// <summary>
/// ★ 交易三件套③ —— <b>取消 / 掉线回滚</b>（把交易窗里的物品<b>原样退回双方背包</b>）。
///
/// <para><b>★ 2026-10-27 接线状态</b>：交易轮（<see cref="GameServerHost.Trade"/>）的取消/掉线
/// 回滚走同文件的 <c>ReturnBox</c>（来源槽 → 网格空位 → 地面兜底），本类<b>仍零派发</b> ——
/// 保留为「只按 SourceSlot 原样写回」的纯函数参照，不在生产路径上。差异：本类在来源槽被占时
/// 计入 <see cref="PartyRollbackResult.FailedItems"/>，生产路径会继续找空位/落地，保证不丢物品。</para>
///
/// <para><b>为什么必须有它</b>：交易窗里的物品是从背包<b>摘走</b>的（摘走的动作一旦发生，
/// 物品就只存在于容器里）⇒ 交易不成时若不退回，<b>物品凭空消失</b>。
/// 本重写版此前的交易族「过门后静默」，既没有容器也没有回滚 ⇒ 这条路径是<b>从零建</b>的。</para>
///
/// <para><b>★ 原版（S21 真机）回滚坐标 —— 一手伪码</b>：
/// <c>ida_pseudo/GameServer_pseudo/shard_019.json</c>：
/// <list type="bullet">
/// <item><c>sub_1404EAA90</c> —— <b>交易窗清空</b>：32 槽逐槽 <c>sub_140378DE0</c> 清零
///   + <c>+1200</c> 归属表 <c>memset(255, 0x20)</c>；</item>
/// <item><c>sub_1404EB2B0</c> —— <b>掉线清理</b>：判 <c>(+1164 &amp; 3) != 0 &amp;&amp;
///   ((+1164 &gt;&gt; 6) &amp; 0x3FF) == 1 &amp;&amp; ((+1164 &gt;&gt; 2) &amp; 0xF) != 0</c>
///   ⇒ 是交易中 ⇒ 调 <c>sub_1404C0A80</c>（背包回滚）/ <c>sub_14039CB70</c> / <c>sub_1402DFA20</c> /
///   <c>sub_14035C240</c> / <c>sub_14041FAD0</c>（金币回退）/ <c>sub_1403FCF90</c> /
///   <c>sub_14039CC80</c>，最后 <c>sub_1404EAA90</c> 清容器 + 清 <c>+1164</c> 三段 +
///   <c>+792 = -1</c> + <c>+1212 = 0</c> + <c>+2208 = 0</c> + <c>+1208 = 0</c>；</item>
/// <item><c>sub_1404E72C0</c>（0x3D 取消按钮）—— 双门（自身 + 伙伴）过后同样落回滚链。</item>
/// </list>
/// ★ <b>要点</b>：原版的回滚是「<b>DB 事务回滚</b> + 容器清空 + 状态位复位」三件事，
/// 本类照此三件实现（DB 落库那一半不在本轮接线范围，登记）。</para>
///
/// <para><b>★ 老季回滚坐标（≥2 季）</b>：
/// <list type="bullet">
/// <item><b>S9.5</b>：<c>zSources/GameServer/user.cpp:15072</c>（交易取消 ⇒ 物品回背包）；</item>
/// <item><b>S12</b>：<c>user.cpp:3967</c> / <c>:3971</c>（取消 ⇒ 回滚 + 清 <c>Trade[]</c>）；</item>
/// <item><b>S13</b>：<c>GameServer/GameServer/Trade.cpp:44-58</c> <c>CTrade::ResetTrade</c>：
///   <c>gObjInventoryRollback(aIndex)</c> ⇒ <c>GCItemListSend</c> ⇒ <c>GCMoneySend</c> ⇒
///   <c>ClearTrade(lpObj)</c>（<c>Trade[n].Clear()</c> × 32 + <c>memset(TradeMap, 0xFF, 32)</c>）
///   ⇒ <c>Interface.use = 0</c> / <c>type = INTERFACE_NONE</c> / <c>state = 0</c> /
///   <c>TargetNumber = -1</c> / <c>TradeOk = 0</c> / <c>TradeMoney = 0</c>；</item>
/// <item><b>S16</b>：<c>Game/PlayerTrade.cpp:399-437</c> <c>Player::TradeCancel()</c>：
///   <c>this-&gt;RollBackTransaction();</c> ⇒ <c>GetInterfaceState()-&gt;Reset();</c> ⇒
///   <c>GetTradeInventory()-&gt;Clear();</c> ⇒ <c>MoneySend();</c> ⇒ <c>SendInventory();</c>
///   ⇒ <c>InventoryItemSend();</c> ⇒ <c>PreviewSend();</c> ⇒ <c>SendSkill();</c>；
///   双人版 <c>Player::TradeCancel(p1, p2, result)</c>（<c>:432-437</c>）两方各走一遍
///   ⇒ <b>各自退各自那份</b>；</item>
/// <item><b>MuEmu-CS</b>：<c>MuEmu/Inventory.cs:866-880</c>（取消 ⇒ 交易框物品回背包）。</item>
/// </list></para>
///
/// <para><b>★ 回滚的「原样」定义</b>：本类把 <b>312B 原始槽块</b>逐字节写回来源背包槽
/// ⇒ <b>序列号、数量、耐久、选项、socket 全部不变</b>（老季 S16 搬的是整个 Item 对象，同形）。
/// ★ <b>网格（<see cref="InventoryGrid"/>）不重放</b>：本仓网格在物品<b>入包</b>时占区，
/// 交易窗「摘走」这一步<b>尚未接线</b>（无写者）⇒ 网格里那片占区<b>一直还在</b>，
/// 回滚写回背包槽<b>不需要</b>再占一次（登记：若将来「摘走」落地时同步释放网格，则回滚需重新占区）。</para>
/// </summary>
internal static class TradeRollback
{
    /// <summary>
    /// 一方的回滚结果。
    /// </summary>
    internal sealed class PartyRollbackResult
    {
        /// <summary>该方会话索引。</summary>
        public int SessionIndex { get; init; }

        /// <summary>成功退回的件数。</summary>
        public int RestoredCount { get; init; }

        /// <summary>
        /// <b>退回失败</b>的条目（来源背包槽已被占用 / 槽号越界 / 背包未装载）。
        /// ★ <b>这些物品没有凭空消失</b> —— 它们的 312B 载荷仍在
        /// <see cref="FailedPayloads"/> 里，接线方应把它们落到地面或落地物品表（登记：待接线）。
        /// </summary>
        public IReadOnlyList<TradeSession.TradeSlotItem> FailedItems { get; init; } =
            Array.Empty<TradeSession.TradeSlotItem>();

        /// <summary>失败条目的 312B 载荷（按 <see cref="FailedItems"/> 同序）。</summary>
        public IReadOnlyList<byte[]> FailedPayloads { get; init; } = Array.Empty<byte[]>();

        /// <summary>该方是否<b>完全</b>回滚成功（无失败条目）。</summary>
        public bool FullyRestored => FailedItems.Count == 0;
    }

    /// <summary>
    /// 一方回滚所需的环境（背包账本 + 网格）。
    /// </summary>
    /// <param name="SessionIndex">会话索引。</param>
    /// <param name="Inventory">背包账本（<c>ItemSlot[239]</c>）。<c>null</c> ⇒ 无法回滚（物品不丢，登记待处置）。</param>
    /// <param name="Grid">背包网格（登记用：本轮「摘走」未接 ⇒ 不需重放占区）。</param>
    public readonly record struct PartyContext(int SessionIndex, ItemSlot[]? Inventory, InventoryGrid? Grid);

    /// <summary>
    /// ★ <b>回滚一方</b> —— 把该方交易窗里的物品<b>原样写回自己的背包</b>。
    ///
    /// <para><b>落点规则</b>：写回 <see cref="TradeSession.TradeSlotItem.SourceSlot"/>
    /// （<b>来源槽</b>）—— 这是老季 S16 <c>MoveItemSuccess(TradeInventory, Inventory)</c>
    /// 的逆操作（<c>PlayerCharacter.cpp:13557</c> 的对偶）。
    /// 若来源槽<b>已被占用</b>（不该发生：交易窗期间该槽应为空）⇒ <b>不覆盖</b>，
    /// 计入失败项（物品载荷保留，不丢）。</para>
    /// </summary>
    /// <param name="box">该方的交易窗容器（32 槽）。</param>
    /// <param name="context">该方环境（背包账本等）。</param>
    public static PartyRollbackResult RollbackParty(TradeBox box, in PartyContext context)
    {
        ArgumentNullException.ThrowIfNull(box);

        TradeSession.TradeSlotItem[] snapshot = box.Snapshot();
        var failedItems = new List<TradeSession.TradeSlotItem>();
        var failedPayloads = new List<byte[]>();
        int restored = 0;

        for (int slot = 0; slot < snapshot.Length; slot++)
        {
            TradeSession.TradeSlotItem? item = snapshot[slot];
            if (item is null)
            {
                continue;
            }

            // 先从容器摘掉（无论退回成败，容器都要清 —— 原版 sub_1404EAA90 无条件清 32 槽）。
            box.Take(slot);

            ItemSlot[]? inventory = context.Inventory;
            if (inventory is null)
            {
                failedItems.Add(item);
                failedPayloads.Add(item.Payload);
                continue;
            }

            int target = item.SourceSlot;
            if (target < 0 || target >= inventory.Length)
            {
                failedItems.Add(item);
                failedPayloads.Add(item.Payload);
                continue;
            }

            if (!inventory[target].IsEmpty)
            {
                // 来源槽被占用 ⇒ 不覆盖（登记：待接线方决定落到何处）。
                failedItems.Add(item);
                failedPayloads.Add(item.Payload);
                continue;
            }

            // ★ 312B 逐字节原样写回 ⇒ 序列号 / 数量 / 耐久 / 选项全部不变。
            inventory[target].CopyFrom(item.Payload);
            restored++;
        }

        // 背包账本变更后重建装备占用标志（原版装载器同款收尾，见 InventoryLedger.RebuildEquipmentOccupiedFlags）。
        if (context.Inventory is not null)
        {
            InventoryLedger.RebuildEquipmentOccupiedFlags(context.Inventory);
        }

        return new PartyRollbackResult
        {
            SessionIndex = context.SessionIndex,
            RestoredCount = restored,
            FailedItems = failedItems,
            FailedPayloads = failedPayloads,
        };
    }

    /// <summary>
    /// ★ <b>回滚整笔交易（取消 / 掉线的公共出口）</b>。
    ///
    /// <para><b>顺序</b>：照老季 S13 <c>CTrade::ResetTrade</c> 与 S16 <c>Player::TradeCancel</c>：
    /// <list type="number">
    /// <item>先退<b>物品</b>（各自退各自那份 —— 老季 <c>TradeCancel(p1, p2, result)</c> 两方各走一遍）；</item>
    /// <item>再退<b>金额</b>（原版 <c>+1208</c> 清零；S16 <c>MoneySend()</c> 回金币帧）；</item>
    /// <item>再<b>清容器</b>（原版 <c>sub_1404EAA90</c> / S13 <c>ClearTrade</c>）；</item>
    /// <item>最后<b>清状态位</b>（原版 <c>+1164</c> 三段 / <c>+792 = -1</c> / <c>+1212 = 0</c>）。</item>
    /// </list></para>
    ///
    /// <para>★ <b>金额</b>：本重写版交易金额挂在 <see cref="TradeSession.InitiatorMoney"/> /
    /// <see cref="TradeSession.PartnerMoney"/> 上，<b>扣钱动作在确认瞬间由接线方完成</b>
    /// ⇒ 回滚时金额<b>原样保留在会话对象上</b>供接线方读回并加回钱包；
    /// 本方法<b>不</b>自行改钱包（避免与接线方重复扣/加）。</para>
    /// </summary>
    /// <param name="session">交易会话（将被终结）。</param>
    /// <param name="initiator">发起方环境。</param>
    /// <param name="partner">对方环境。</param>
    /// <returns>双方的回滚结果（发起方在前）。</returns>
    public static (PartyRollbackResult Initiator, PartyRollbackResult Partner) Rollback(
        TradeSession session,
        in PartyContext initiator,
        in PartyContext partner)
    {
        ArgumentNullException.ThrowIfNull(session);

        PartyRollbackResult initiatorResult = RollbackParty(session.InitiatorBox, initiator);
        PartyRollbackResult partnerResult = RollbackParty(session.PartnerBox, partner);

        // 清容器 + 清状态位 + 终结会话（原版 sub_1404EAA90 + 三段 & + 792 = -1 + 1212 = 0 + 1208 = 0）。
        session.Close();

        return (initiatorResult, partnerResult);
    }
}

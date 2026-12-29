namespace MuServer.GameServer;

/// <summary>
/// 时效物品（<c>+230 ≠ 0</c>）的<b>续期合并腿</b> —— 原码 <c>sub_140274BC0</c>，
/// 由 0x24 物品移动 handler <c>sub_1403995A0:176..183</c> 调用：
/// <c>if (源+230 == 1 &amp;&amp; 目标 ∈ [0xC,0xEF)) { if (目标+230 != 0) 本腿(源槽, 会话, 源槽, 目标槽); return; }</c>
/// ⇒ <b>本支是终局的</b>：时效件被拖进背包带时，目标同为时效件才做续期合并，
/// 否则<b>什么都不做</b>（原码直接 return，不走普通移动/堆叠合并支）。
///
/// <para><b>合并语义</b> = 把源件的<b>剩余秒数</b>并进目标件：<c>目标+232 += (源+232 − now)</c>，
/// 上限 <see cref="MaxExtendedSeconds"/> = 4,320,000 s（50 天，原码 <c>&lt;</c> 严格小于）；
/// 成功后源槽被清（<c>sub_140391CB0</c>）+ 5B <c>C1 05 28 ⟨源槽⟩ 01</c> +
/// 12B <c>C1 0C D2 12 ⟨主码⟩⟨目标槽⟩⟨新到期⟩</c>。</para>
///
/// <para><b>三个门族</b>（逐条对齐原码序）：
/// ① 两槽同主码且都是时效件、主码 ≤ <c>0x2BFF</c>；
/// ② 封印/可叠规则 <see cref="ItemPeriodGate.PassSealRule"/>（<c>sub_140377800</c> 的九条件门 +
/// 耐久与 <c>+248</c> 的组合，源与目标各判一次）；
/// ③ 两主码都必须在 <c>PeriodExtendableItem.txt</c> 的位图里
/// （原码 <c>byte_14711BE00[512*Section + Index]</c>，装载器 <c>sub_140274AC0</c>）。</para>
///
/// <para><b>未复刻</b>（登记，不发）：原码成功后还调 <c>sub_14039CD40</c> 发 22B
/// <c>C1 16 A0 02</c> 外观刷新帧 —— 该帧 <c>[4]</c> 与 <c>[6]</c> 两字节在**两处发送点**
/// （<c>sub_14039CD40</c> 与 <c>sub_140331F40</c>）都没有写入者，栈上残留值未取证 ⇒ 不猜布局、不发此帧；
/// 以及尾调 <c>sub_1402E2580</c>（整包 239 槽列表帧）—— 本仓移动链已有自己的回帧口径，不在此重复。</para>
/// </summary>
internal static class PeriodExtendFlow
{
    /// <summary>续期后的总剩余秒数上限 —— 原码 <c>&lt; 4320000</c>（50 天）。</summary>
    internal const int MaxExtendedSeconds = 4_320_000;

    /// <summary>生产计数（状态面与台架差分用）：本腿实际合并过几次。</summary>
    internal static int MergeApplied;

    /// <summary>生产入口 —— 原码用 <c>time64(nullptr)</c> 取当前秒；台架走显式时钟的重载。</summary>
    internal static bool TryExtend(
        ClientSession session, ItemSlot[] inventory,
        int sourceSlot, int targetSlot, ItemTable table,
        Action<byte[]> send, Action<string>? info = null) =>
        TryExtend(session, inventory, sourceSlot, targetSlot, table, send,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), info);

    /// <summary>
    /// 0x24 移动链里的时效支。<b>返回 true = 合并已发生</b>（源槽已清、两帧已发）；
    /// 返回 false = 门未过 ⇒ 不合并（原码同样只 return，不做普通移动）。
    /// </summary>
    internal static bool TryExtend(
        ClientSession session, ItemSlot[] inventory,
        int sourceSlot, int targetSlot, ItemTable table,
        Action<byte[]> send, long nowUnix, Action<string>? info = null)
    {
        ItemSlot source = inventory[sourceSlot];
        ItemSlot target = inventory[targetSlot];

        // ---- 门 1：两槽都必须是时效件、主码有效且同码 ----
        ushort code = source.ItemIndex;
        if (code > ItemTable.ItemIndexMax
            || source.Flag230 == 0
            || target.ItemIndex != code
            || target.Flag230 == 0)
        {
            return false;
        }

        // ---- 门 2：封印/可叠规则（源与目标各一次，原码同一段逻辑写两遍）----
        if (!ItemPeriodGate.PassSealRule(source, table) || !ItemPeriodGate.PassSealRule(target, table))
        {
            info?.Invoke(
                $"[PeriodExtend] session {session.Id}: {sourceSlot}→{targetSlot} code 0x{code:X4} " +
                "⇒ 耐久/+248 封印门未过（sub_140377800 + 254.0f 规则）⇒ 不续期");
            return false;
        }

        // ---- 门 3：主码必须在 PeriodExtendableItem 位图里（byte_14711BE00）----
        if (!PeriodExtendableItemTable.Current.IsExtendableByCode(code))
        {
            info?.Invoke(
                $"[PeriodExtend] session {session.Id}: code 0x{code:X4} 不在续期清单 ⇒ 不续期");
            return false;
        }

        // ---- 门 4：合并后总剩余 < 50 天（原码有符号 int 差值，已过期为负也参与）----
        uint sourceExpiry = source.GetDword(232);
        uint targetExpiry = target.GetDword(232);
        int sourceRemaining = (int)(sourceExpiry - (uint)nowUnix);
        long mergedRemaining = sourceRemaining + (long)(int)(targetExpiry - (uint)nowUnix);
        if (mergedRemaining >= MaxExtendedSeconds)
        {
            info?.Invoke(
                $"[PeriodExtend] session {session.Id}: 续期后总剩余 {mergedRemaining} s " +
                $"=> {MaxExtendedSeconds} s 上限 ⇒ 不续期（原码 < 才合）");
            return false;
        }

        // ---- 落地：目标到期 = 原到期 + 源剩余；源槽清理 + 两帧 ----
        target.SetDword(232, (uint)(targetExpiry + (uint)sourceRemaining));
        session.Grid.ReleaseByRecord(sourceSlot, source, table);
        source.ClearInPlace();
        send(ItemFamilyProtocol.BuildUseSuccess((byte)sourceSlot));
        send(ItemFamilyProtocol.BuildExtraNotify(code, (byte)targetSlot, target.GetDword(232)));
        MergeApplied++;
        info?.Invoke(
            $"[PeriodExtend] session {session.Id}: {sourceSlot}→{targetSlot} code 0x{code:X4} " +
            $"剩余 {sourceRemaining} s 并入 ⇒ 新到期 {target.GetDword(232)} s（5B + 12B 已发）");
        return true;
    }
}

/// <summary>
/// 时效/续期族共用的<b>九条件门</b> —— 原码 <c>sub_140377800(slot)</c>（返回值只有 0/1）。
///
/// <para>判定本体（表列按 544B 表项视角：<c>+0</c> 展平主码有效性、<c>+4</c> ItemGroup、<c>+8</c> KindA）：
/// 主码 ∈ {6784..6790} ∪ {6833..6835} ⇒ <b>直接放行</b>；
/// 否则若 ItemGroup == 22，或主码 ∈ {6658..6661, 6693, 10487..10490, 10496} ⇒ 放行；
/// 再否则要求 <c>ItemGroup == 20 ∧ KindA == 79</c>，不满足 ⇒ 拒。</para>
///
/// <para>原码把该门与「耐久 == <see cref="SealedDurability"/>」「<c>+248</c> 可叠旗」组合成
/// <see cref="PassSealRule"/> 的四分支真值表 —— 注意 <b>耐久恰为 254.0f 的件永远不能续期</b>
/// （可叠 ⇒ 落入 <c>dur &gt; 0</c> 测试而 254 &gt; 0 ⇒ 拒；不可叠 ⇒ 直接拒）。</para>
/// </summary>
internal static class ItemPeriodGate
{
    /// <summary>「满/未开封」耐久标记 —— <c>dword_14083F9D4</c>，脱壳镜像 PE 直读实测 = 254.0f。</summary>
    internal const float SealedDurability = 254.0f;

    /// <summary>九条件门本体（原码 <c>sub_140377800</c> 的返回值）。</summary>
    internal static bool Extends(ItemTable table, ushort code)
    {
        if ((ushort)(code - 6784) <= 6 || (ushort)(code - 6833) <= 2)
        {
            return true;
        }

        // 表项视角：+0 展平主码（&gt; 0x2BFF = 该行未装载）· +4 ItemGroup · +8 KindA。
        int itemGroup = InvalidGroup;
        int kindA = InvalidGroup;
        bool rowValid = false;
        if (code <= ItemTable.ItemIndexMax
            && table.Find(code) is ItemEntry row
            && row.Index <= ItemTable.ItemIndexMax)
        {
            itemGroup = row.ItemGroup;
            kindA = row.KindA;
            rowValid = true;
        }

        if (itemGroup != 22
            && (ushort)(code - 6658) > 3
            && code != 6693
            && (ushort)(code - 10487) > 3
            && code != 10496)
        {
            return rowValid && itemGroup == 20 && kindA == 79;
        }

        return true;
    }

    /// <summary>
    /// 封印/可叠规则（源与目标共用）。四分支真值表见类型注释：
    /// 门未过 ⇒ 不检查（放行）；门过 ⇒ 耐久 254 永远拒；<c>+248 != 1</c> ⇒ 放行；
    /// <c>+248 == 1</c> ⇒ 只在耐久 ≤ 0（已耗尽）时放行。
    /// </summary>
    internal static bool PassSealRule(ItemSlot slot, ItemTable table)
    {
        if (!Extends(table, slot.ItemIndex))
        {
            return true;
        }

        float durability = slot.Durability;
        bool stackable = slot.GetByte(248) == 1;
        if (durability == SealedDurability)
        {
            return false;
        }

        if (!stackable)
        {
            return true;
        }

        return durability <= 0f;
    }

    /// <summary>表项缺失/未装载时的 ItemGroup 取值（原码 <c>LODWORD([68n+1]) &gt; 0x2BFF</c> 支 ⇒ 落到 0）。</summary>
    private const int InvalidGroup = 0;
}

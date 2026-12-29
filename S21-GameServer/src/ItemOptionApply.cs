namespace MuServer.GameServer;

/// <summary>
/// 卓越（ItemOption）选项链 —— 原版三段：
/// <list type="number">
/// <item><c>sub_14039DC50</c>：按 槽 <c>+6</c> 主码 / <c>+8</c> 等级 / <c>+200..203</c> 四条件，
/// 从 <see cref="ItemOptionTable"/> 目录里取 <c>(Index, Value)</c> 写槽 <c>+46+2*i</c>（选项类型）与
/// <c>+78+2*i</c>（选项值）的 16 槽数组。</item>
/// <item><c>sub_14037A450</c> 的选项块：先清 64B + <c>+224</c>，再按 0 → 15 → 1 → 2 → 3 → 4..13 → 14
/// 的顺序展开；其中 0/1/2 成功时把 <c>+200/+201/+202</c> 抬到 1，0 另有「XML Skill 覆盖」
/// （非 0 覆盖类型，66 ⇒ 类型 0 且 <c>+224=1</c>），2 另把 <c>+82 *= +202</c> 并给 <c>+110</c> 加需
/// （显式清单 4×，其余按 <c>i_34</c>=LuckyItem 树命中不加 / 未命中且主码&lt;6144 加 5×）。</item>
/// <item><c>sub_14039DD30</c> + <c>sub_14039DED0</c>：重算两相位（<c>a3=1</c> 只放行类型 105，
/// <c>a3=0</c> 放行其余）扫装备槽，把 <c>(类型, 值)</c> 施加到对象偏移（加算与百分比混合）。</item>
/// </list>
///
/// <para><b>未建模（登记）</b>：① 选项块尾的 <c>sub_140457980</c>（套装/新选项联动）未建模；
/// ② 相位 <c>a3=1</c> 在每次迭代都跑，本仓单轮等价。</para>
///
/// <para><b>★ 2026-11-01 R148 动态槽订正（取代「只接 236」）</b>：<c>sub_14039DD30</c> 的扫描面
/// 一手逐行 = <b>固定 <c>0..11</c> + 四个动态槽</b>，动态槽号来自对象
/// <c>+1360 / +1361 / +1362 / +1365</c>，各自先过槽域门 <c>(u8)(v - 12) &lt;= 0xE2</c>
/// （即槽 ∈ <c>[12,238]</c>，<c>0xFF</c> 哨兵天然落在域外），再过
/// 「主码 ≤ <c>0x2BFF</c> ∧ <c>+228</c> ∧ 耐久 ≠ 0」；
/// ⚠ <b>只有 <c>+1365</c> 那条腿不查 <c>+228</c></b>（伪码 L47 只有主码与耐久两项）。
/// 本仓映射：<c>+1360/+1361/+1362</c> = <see cref="ActiveSummonSlots.GetSourceSlot"/>
/// 的组 0/1/2（<see cref="ClientSession.SummonRefs"/>），<c>+1365</c> =
/// <c>DarkSpiritPos</c>。旧实现把固定的 236 号尾部槽硬当成「<c>+1365</c> 支」是错的：
/// <c>sub_1404018B0</c> 会给 <c>236/237/238</c> 三个固定尾槽置 <c>+228</c>，但
/// <c>sub_14039DD30</c> 的扫描面里<b>没有</b>这三个固定槽 —— 能否被扫只取决于
/// <c>obj+1365</c> 是否恰好指向它。</para>
///
/// <para><b>原判为缺口、复核证死为不可达</b>：<c>sub_14037A450</c> LABEL_618 的「职业类 ⇒ 用
/// <c>GetFormula(type 1 = //ExcellentOption, index 0x19..0x1E)</c> 写 <c>+52/+84</c>」一支挂在
/// <c>sub_14037A130 || sub_14037A1A0</c> 上，而两门各自要求 <c>sub_140027870</c>
/// （KindB∈{45,46,47,48,49,56}）<b>并且</b> <c>i_66[136n+3]</c>（同一列 KindB）== 11 / == 12
/// ⇒ 条件互斥、恒假 ⇒ 本链不需要公式引擎，职业类件的第 3 选项槽恒清零（与原版逐位一致）。</para>
/// </summary>
internal static class ItemOptionApply
{
    internal const int OptionSlots = 16;

    /// <summary>类型 105（<c>0x69</c>）：只在 <c>a3=1</c> 相位生效（<c>+296 += 值×等级 + 10</c>）。</summary>
    internal const int LeadershipOptionType = 105;

    internal readonly record struct Stats(int Slots, int Options, int Multiplied, int Unmapped);

    private static readonly object PhaseOneKey = new();
    private static readonly object PhaseTwoKey = new();

    // ==================== 展开 ====================

    /// <summary><c>sub_14039DC50</c>：展开单个选项槽。</summary>
    internal static bool ExpandOne(ItemSlot slot, int optionSlot)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax || (uint)optionSlot >= OptionSlots)
        {
            return false;
        }

        if (!ItemOptionTable.Current.TryGetOptions(itemIndex, optionSlot, out IReadOnlyList<ItemOptionTable.OptionRec> options)
            || options.Count == 0)
        {
            return false;
        }

        int level = slot.Level;
        int option0 = slot.Flag200;
        int option1 = slot.Flag201;
        int option2 = slot.Flag202;
        int option3 = slot.Flag203;
        foreach (ItemOptionTable.OptionRec record in options)
        {
            if (record.RequiereLevel != -1 && record.RequiereLevel != level) { continue; }
            if (record.RequiereOption1 != -1 && record.RequiereOption1 > option0) { continue; }
            if (record.RequiereOption2 != -1 && record.RequiereOption2 > option1) { continue; }
            if (record.RequiereOption3 != -1 && record.RequiereOption3 > option2) { continue; }
            if (record.RequiereNewOption != -1 && (record.RequiereNewOption & option3) == 0) { continue; }
            slot.SetUInt16(46 + (2 * optionSlot), (ushort)record.Index);
            slot.SetUInt16(78 + (2 * optionSlot), (ushort)record.Value);
            return true;
        }

        return false;
    }

    /// <summary><c>sub_14037A450</c> 选项块：清数组后按原版顺序展开。返回成功展开的槽数。</summary>
    internal static int ExpandSlotOptions(ItemSlot slot, ItemTable? table)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex == ItemSlot.ItemIndexEmpty || itemIndex > ItemTable.ItemIndexMax)
        {
            return 0;
        }

        for (int i = 0; i < OptionSlots; i++)
        {
            slot.SetUInt16(46 + (2 * i), 0);
            slot.SetUInt16(78 + (2 * i), 0);
        }

        slot.SetByte(224, 0);
        int expanded = 0;
        ItemEntry? entry = table?.Find(itemIndex);

        // 0：成功 ⇒ +200 抬到 1；XML Skill 非 0 覆盖类型（66 ⇒ 类型 0 且 +224=1）。
        if (ExpandOne(slot, 0))
        {
            expanded++;
            if (slot.Flag200 == 0) { slot.Flag200 = 1; }
            int skill = entry?.Skill ?? 0;
            if (skill != 0)
            {
                slot.SetUInt16(46, (ushort)(skill == 66 ? 0 : skill));
                if (skill == 66) { slot.SetByte(224, 1); }
            }
        }
        else
        {
            slot.Flag200 = 0;
        }

        // 15：成功保留，失败已清零。
        if (ExpandOne(slot, 15)) { expanded++; }

        // 1：成功 ⇒ +201 抬到 1。
        if (ExpandOne(slot, 1))
        {
            expanded++;
            if (slot.Flag201 == 0) { slot.Flag201 = 1; }
        }
        else
        {
            slot.Flag201 = 0;
        }

        // 2/3 两支共用同一个「职业类」门 sub_140027870（只看主码的 KindB，第一实参原版不读）。
        bool isOptionClass = entry is { } optionClass && IsOptionClassItem(optionClass);

        // 2：职业类（KindB 45..49/56）直接清零；否则成功 ⇒ +202 抬到 1、+82 *= +202、+110 尾支。
        if (isOptionClass)
        {
            slot.SetUInt16(50, 0);
            slot.SetUInt16(82, 0);
        }
        else if (ExpandOne(slot, 2))
        {
            expanded++;
            if (slot.Flag202 == 0) { slot.Flag202 = 1; }
            slot.SetUInt16(82, (ushort)(slot.GetUInt16(82) * slot.Flag202));
            ApplyOption110Requirement(slot, itemIndex);
        }
        else
        {
            slot.Flag202 = 0;
            slot.SetUInt16(50, 0);
            slot.SetUInt16(82, 0);
        }

        // 3：职业类 ⇒ 清零，且**不调目录**。原版 LABEL_618 的公式支（`GetFormula(type 1, index 0x19..0x1E)`
        //     写 +52/+84）挂在 `sub_14037A130 || sub_14037A1A0` 上，而这两个门各自要求
        //     `sub_140027870`（KindB∈{45..49,56}）**并且** `i_66[136n+3]`（= KindB）== 11 / == 12
        //     ⇒ 两个条件互斥、恒假 ⇒ 该支是不可达代码，落 `else` 清 +52/+84。
        //     非职业类才展开，成功 ⇒ +84 *= +202。
        if (isOptionClass)
        {
            slot.SetUInt16(52, 0);
            slot.SetUInt16(84, 0);
        }
        else if (ExpandOne(slot, 3))
        {
            expanded++;
            slot.SetUInt16(84, (ushort)(slot.GetUInt16(84) * slot.Flag202));
        }
        else
        {
            slot.SetUInt16(52, 0);
            slot.SetUInt16(84, 0);
        }

        // 4..13：失败即保持清零。
        for (int i = 4; i <= 13; i++)
        {
            if (ExpandOne(slot, i)) { expanded++; }
        }

        // 14。
        if (ExpandOne(slot, 14)) { expanded++; }

        return expanded;
    }

    /// <summary><c>sub_140027870</c>：KindB ∈ {45,46,47,48,49,56}（选项 2 支路的职业类门）。</summary>
    private static bool IsOptionClassItem(ItemEntry entry) =>
        entry.KindB is 45 or 46 or 47 or 48 or 49 or 56;

    /// <summary>
    /// <c>sub_14037A450:1741..1805</c> 的 <c>+110</c>（等级需求）支：
    /// 显式清单 ⇒ <c>+110 += 4×+202</c>；其余走区间树 <c>i_34</c>（真身 <c>0x143265568</c>，
    /// 即 <see cref="LuckyItemTable"/> 的 <c>Category&lt;&lt;9|Index</c> 集）——
    /// 命中 ⇒ 不加；未命中且主码 &lt; 6144 ⇒ <c>+110 += 5×+202</c>；未命中且 ≥ 6144 ⇒ 不加。
    /// </summary>
    private static void ApplyOption110Requirement(ItemSlot slot, int itemIndex)
    {
        if (IsExplicitOption110Item(itemIndex))
        {
            slot.SetUInt16(110, (ushort)(slot.GetUInt16(110) + (4 * slot.Flag202)));
            return;
        }

        if (LuckyItemTable.IsLuckyItem(itemIndex) || itemIndex >= 6144) { return; }
        slot.SetUInt16(110, (ushort)(slot.GetUInt16(110) + (5 * slot.Flag202)));
    }

    /// <summary><c>+110</c> 加需 4× 支的显式清单（<c>0x1801..0x1806/0x1829/0x182A/0x1831/0x189B/0x189C</c> + 6413/6686）。</summary>
    private static bool IsExplicitOption110Item(int itemIndex) =>
        itemIndex is >= 0x1801 and <= 0x1806 or 0x1829 or 0x182A or 0x1831 or 0x189B or 0x189C
            or 6413 or 6686;

    // ==================== 施加 ====================

    /// <summary><c>a3=1</c> 相位：只放行类型 105（<c>+296 += 值×等级 + 10</c>）。</summary>
    public static void ApplyFirstPhase(CharacterAttributes attrs, ItemSlot[] inventory, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        if (go is null) { return; }

        ObjectContributionLedger.ApplyOrdered(go, PhaseOneKey, virtualObject =>
        {
            foreach (ItemSlot slot in EnumerateOptionSlots(inventory, go))
            {
                for (int i = 0; i < OptionSlots; i++)
                {
                    int type = slot.GetUInt16(46 + (2 * i));
                    if (type != LeadershipOptionType) { continue; }
                    int value = slot.GetUInt16(78 + (2 * i));
                    virtualObject.AddInt(296, (value * slot.Level) + 10);
                }
            }
        });
    }

    /// <summary><c>a3=0</c> 相位：放行除 105 外的全部类型。</summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        if (go is null) { return default; }

        int slotCount = 0, optionCount = 0, multiplied = 0, unmapped = 0;
        int levelSum = attrs.MasterLevel + attrs.Level;
        ObjectContributionLedger.ApplyOrdered(go, PhaseTwoKey, virtualObject =>
        {
            foreach (ItemSlot slot in EnumerateOptionSlots(inventory, go))
            {
                slotCount++;
                for (int i = 0; i < OptionSlots; i++)
                {
                    int type = slot.GetUInt16(46 + (2 * i));
                    if (type == 0 || type == LeadershipOptionType) { continue; }
                    int value = slot.GetUInt16(78 + (2 * i));
                    optionCount++;
                    if (!ApplyOne(type, value, slot.Level, levelSum, attrs, inventory, virtualObject,
                            ref multiplied))
                    {
                        unmapped++;
                    }
                }
            }
        });

        return new Stats(slotCount, optionCount, multiplied, unmapped);
    }

    /// <summary>
    /// <c>sub_14039DD30</c> 的扫描面 —— 固定 12 装备槽 + 四个动态槽
    /// （<c>obj+1360/+1361/+1362</c> = 召唤三元组来源槽，<c>obj+1365</c> = <c>DarkSpiritPos</c>）。
    /// 门 = 槽域 <c>[12,238]</c> ∧ 主码 ≤ <c>0x2BFF</c> ∧ <c>+228</c> ∧ 耐久 ≠ 0；
    /// <b><c>+1365</c> 那一条不查 <c>+228</c></b>（伪码 L47 只有主码与耐久两项）。
    /// </summary>
    /// <param name="inventory">背包 239 槽。</param>
    /// <param name="go">对象（动态槽号的唯一来源）；<c>null</c> ⇒ 只剩固定 12 槽。</param>
    private static IEnumerable<ItemSlot> EnumerateOptionSlots(ItemSlot[] inventory, GameObject? go)
    {
        int equipment = Math.Min(InventoryLedger.EquipmentSlotCount, inventory.Length);
        for (int i = 0; i < equipment; i++)
        {
            ItemSlot slot = inventory[i];
            if (IsOptionSlotValid(slot, requireValidFlag: true)) { yield return slot; }
        }

        if (go is null) { yield break; }

        // +1360/+1361/+1362 = 召唤三元组三组的来源槽（同址同义，见 ActiveSummonSlots）。
        ActiveSummonSlots? summon = go.Session?.SummonRefs;
        if (summon is not null)
        {
            for (int group = 0; group < ActiveSummonSlots.GroupCount; group++)
            {
                ItemSlot? slot = ResolveDynamicSlot(inventory, summon.GetSourceSlot(group));
                if (slot is not null && IsOptionSlotValid(slot, requireValidFlag: true)) { yield return slot; }
            }
        }

        // +1365 = DarkSpiritPos：★ 唯一不查 +228 的一条腿。
        if (GameObjectStorage.TryGetU8(go, GameObjectProperties.DarkSpiritPos, out byte darkSpiritSlot))
        {
            ItemSlot? slot = ResolveDynamicSlot(inventory, darkSpiritSlot);
            if (slot is not null && IsOptionSlotValid(slot, requireValidFlag: false)) { yield return slot; }
        }
    }

    /// <summary>动态槽域门 —— 伪码 <c>(u8)(v - 12) &lt;= 0xE2</code>：槽 ∈ <c>[12,238]</c>（<c>0xFF</c> 哨兵域外）。</summary>
    private static ItemSlot? ResolveDynamicSlot(ItemSlot[] inventory, byte slotIndex)
    {
        if (unchecked((byte)(slotIndex - InventoryLedger.EquipmentSlotCount)) > DynamicSlotRangeMax)
        {
            return null;
        }

        return slotIndex < inventory.Length ? inventory[slotIndex] : null;
    }

    /// <summary>动态槽域宽 —— 伪码字面量 <c>0xE2</c>（226）⇒ 上沿（含）= 12+226 = 238。</summary>
    internal const byte DynamicSlotRangeMax = 0xE2;

    private static bool IsOptionSlotValid(ItemSlot slot, bool requireValidFlag) =>
        slot.ItemIndex <= ItemTable.ItemIndexMax
        && (!requireValidFlag || slot.EquipmentOccupiedFlag != 0)
        && slot.Durability != 0f;

    /// <summary><c>sub_14039DED0</c> 的 switch（类型号 = case + 80）。</summary>
    private static bool ApplyOne(
        int type, int value, int slotLevel, int levelSum, CharacterAttributes attrs,
        ItemSlot[] inventory, ObjectContributionLedger.VirtualObject target, ref int multiplied)
    {
        switch (type - 80)
        {
            case 0: // 80: +840..852 += value
                for (int offset = 840; offset <= 852; offset += 4) { target.AddInt(offset, value); }
                return true;
            case 1: // 81: 原版 case 1 = goto LABEL_52 ⇒ 无条件 +824/+828（职业门只在 case 50）
                target.AddInt(824, value);
                target.AddInt(828, value);
                return true;
            case 2: target.AddInt(940, value); return true;                       // 82
            case 3: target.AddInt(932, value); return true;                       // 83
            case 4: target.AddFloat(3084, value); return true;                    // 84
            case 5: target.AddFloat(3160, value); return true;                    // 85
            case 6: target.AddInt(3140, value); return true;                      // 86
            case 7: target.AddPercent(940, value); multiplied++; return true;     // 87
            case 8: target.AddInt(3272, value); return true;                      // 88
            case 9: target.AddInt(3240, value); return true;                      // 89
            case 10: // 90: +364 += 值 × MaxMana / 100
                target.AddInt(364, (int)(value * target.GetFloat(268) / 100f));
                return true;
            case 11: // 91: +360 += 值 × MaxLife / 100
                target.AddInt(360, (int)(value * target.GetFloat(256) / 100f));
                return true;
            case 12: target.AddFloat(3092, value); return true;                   // 92
            case 13: // 93: +840..852 += (MasterLevel+Level) / 值
                if (value == 0) { return false; }
                for (int offset = 840; offset <= 852; offset += 4)
                {
                    target.AddInt(offset, levelSum / value);
                }

                return true;
            case 14: // 94: 840..852 百分比
                for (int offset = 840; offset <= 852; offset += 4) { target.AddPercent(offset, value); }
                multiplied++;
                return true;
            case 15: // 95: +824/+828 += 等级和 / 值
                if (value == 0) { return false; }
                target.AddInt(824, levelSum / value);
                target.AddInt(828, levelSum / value);
                return true;
            case 16: // 96: 824/828 百分比
                target.AddPercent(824, value);
                target.AddPercent(828, value);
                multiplied++;
                return true;
            case 17: target.AddInt(924, value); target.AddInt(928, value); return true;   // 97
            case 18: target.AddFloat(3284, value); return true;                   // 98
            case 19: target.AddFloat(3288, value); return true;                   // 99
            case 20: target.AddInt(360, (value * slotLevel) + 50); return true;   // 100
            case 21: target.AddInt(364, (value * slotLevel) + 50); return true;   // 101
            case 22: target.AddFloat(3076, value); return true;                   // 102
            case 23: target.AddInt(328, value); return true;                      // 103
            case 24: target.AddInt(328, target.GetInt(324) * value / 100); multiplied++; return true;  // 104
            case 25: return false;                                                // 105：a3=1 专属
            case 29: target.AddFloat(3328, value); return true;                   // 109
            case 30: target.AddFloat(3332, value); return true;                   // 110
            case 31: target.AddFloat(3336, value); return true;                   // 111
            case 33: target.AddInt(832, value); target.AddInt(836, value); return true;   // 113
            case 34: // 114: +832/+836 += 等级和 / 值
                if (value == 0) { return false; }
                target.AddInt(832, levelSum / value);
                target.AddInt(836, levelSum / value);
                return true;
            case 35: // 115: 832/836 百分比
                target.AddPercent(832, value);
                target.AddPercent(836, value);
                multiplied++;
                return true;
            case 36: target.AddFloat(3068, value); return true;                   // 116
            case 37: target.AddInt(3128, value); target.AddInt(3132, value); return true;  // 117
            case 38: // 118: 槽 8 主码 ∈ {6736,6779} 才加
                if (inventory.Length > 8 && inventory[8].ItemIndex is 6736 or 6779)
                {
                    target.AddInt(3128, value);
                    target.AddInt(3132, value);
                }

                return true;
            case 39: target.AddInt(360, value); return true;                      // 119
            case 40: target.AddInt(364, value); return true;                      // 120
            case 41: if (value == 0) { return false; } target.AddInt(360, levelSum / value); return true;  // 121
            case 42: if (value == 0) { return false; } target.AddInt(364, levelSum / value); return true;  // 122
            case 43: // 123: 840..852、824..836 全加
                for (int offset = 824; offset <= 852; offset += 4) { target.AddInt(offset, value); }
                return true;
            case 44: // 124: 824..852 += 等级和 / 值
                if (value == 0) { return false; }
                for (int offset = 824; offset <= 852; offset += 4) { target.AddInt(offset, levelSum / value); }
                return true;
            case 45: // 125: 824..852 全百分比
                for (int offset = 824; offset <= 852; offset += 4) { target.AddPercent(offset, value); }
                multiplied++;
                return true;
            case 46: if (value == 0) { return false; } target.AddInt(932, levelSum / value); return true;  // 126
            case 47: target.AddPercent(932, value); multiplied++; return true;    // 127
            case 48: // 128: 840..852 += 值，然后 824/828 += 值
                for (int offset = 840; offset <= 852; offset += 4) { target.AddInt(offset, value); }
                target.AddInt(824, value);
                target.AddInt(828, value);
                return true;
            case 49: // 129: 840..852 与 824/828 百分比
                for (int offset = 840; offset <= 852; offset += 4) { target.AddPercent(offset, value); }
                target.AddPercent(824, value);
                target.AddPercent(828, value);
                multiplied++;
                return true;
            case 50: // 130: class==5 ⇒ +832/+836 else +824/+828
                if (attrs.Class == 5) { target.AddInt(832, value); target.AddInt(836, value); }
                else { target.AddInt(824, value); target.AddInt(828, value); }
                return true;
            default:
                return false;
        }
    }
}


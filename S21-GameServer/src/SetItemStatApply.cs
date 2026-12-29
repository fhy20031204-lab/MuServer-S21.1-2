namespace MuServer.GameServer;

/// <summary>
/// 重算 <b>pass #1</b> —— 套装属性施加，原版 <c>sub_140457B80</c>
/// （日志串 <c>[SetItemOption][CalcSetItemStat] Option Attr Unk …</c>，95 insns）。
///
/// <para><b>身份链</b>（2026-11-02 R179 反汇编一手，逐地址见
/// <c>S21-GameServer/.ida-runs/r179_n311.txt</c>）：本 pass 扫角色装备固定环
/// 12 槽（<c>[attrs+0x498] + 312*i</c>，本仓 = <c>inventory[0..11]</c>），把每件套装的
/// 档位值 <see cref="ItemSlot.SetOptionStatLevel"/>（槽 <c>+227</c>，生产者
/// <see cref="SetItemOptionLevel"/>）加进<b>镜像五维</b> <c>attrs.Add[0..4]</c>
/// （= <c>sess+0x118/0x11C/0x120/0x124/0x128</c>）；<b>不动</b>加成段 <c>0x12C..</c>
/// ⇒ 因此在 52B 重算通知帧里以 <c>Add[i] - Bonus[i]</c> 的「装备净加成」面目出现
/// （见 <see cref="CharacterRecalc.BuildRecalcNotifyFrame"/>）。</para>
///
/// <para><b>门序照抄</b>（原版 <c>0x140457BB0..0x140457C52</c>）：</para>
/// <list type="number">
/// <item><c>*(i16*)(槽+6) &gt; 0x2BFF</c> ⇒ 跳过；</item>
/// <item><c>sub_14048C020(对象, 槽) == 1</c> ⇒ 跳过 —— 本仓同一判据已建模为
/// <see cref="ItemDurability.ExclorSetItemPacked"/>（须先在
/// <see cref="ItemOptionMaskExemptions"/> 登记，再扫 5 个选项字节的打包值 <c>!= 255</c>）；</item>
/// <item>表项 <c>+0 &gt; 0x2BFF</c> 时<b>只</b>跳过下一条 ItemGroup 检查（原版
/// <c>ja short 0x140457BFC</c>），但同一个比较在 <c>0x140457C35</c> 还会再判一次并真跳过
/// ⇒ 净效果 = 「未装载的表项一律不加」；</item>
/// <item>表项 <c>+4 == 25</c>（<see cref="ItemTable.PentagramItemGroup"/>）⇒ 跳过 ——
/// ★ 这是<b>排除式</b>，与「五角星件走自己那条属性腿」一致，不是「套装 = ItemGroup 25」；</item>
/// <item>主码 ∈ <c>[6649, 6652]</c> ⇒ 跳过；</item>
/// <item>槽 <c>+226 &amp; 0x33 == 0</c> ⇒ 跳过（选项掩码里既无低两位也无 bits4-5）；</item>
/// <item><c>ItemSetTypeTable</c>（= 反汇编里的 <c>n3_11</c> ≡ <c>qword_1445265D8</c>，
/// <c>IsLinked</c>）未登记 ⇒ 跳过；</item>
/// <item>表项 <c>+480</c> 的 <c>(u32)(col + 1) &lt;= 1</c> ⇒ 跳过（<c>-1</c> 与 <c>0</c> 同档）。</item>
/// </list>
///
/// <para><b>加的是多少</b>（<c>0x140457C58..C76</c>）：槽 <c>+227</c> 非 0 就用它；
/// 为 0 时兜底 <c>5 * ((槽+226 &gt;&gt; 2) &amp; 3)</c> —— 即「没算出档位就用选项等级 × 5」。</para>
///
/// <para><b>档位 → 镜像下标</b>（跳表 <c>jpt_140457C8C</c> 实落点逐个核过，<b>不是</b>按 <c>col</c> 顺排）：
/// <c>1 → +0x118</c> · <c>2 → +0x11C</c> · <c>4 → +0x120</c> · <c>3 → +0x124</c> ·
/// <c>5 → +0x128</c> · <c>6 → +0x118..0x124 四路 SIMD 同加，再落入 +0x128</b>（= 五维全加）。
/// ★ <c>col 3 ↔ col 4</c> 的偏移互换是原版事实，必须照抄（与
/// <c>sub_140458260</c> 那条「case 2→+292、3→+288 的顺序差」同族）。
/// <c>col 0</c> 在跳表里是空支（且已被第 8 道门挡住，不可达）；<c>col ≥ 7</c> 原版打
/// <c>Option Attr Unk</c> 日志 —— 权威包实测 <c>+480</c> 取值只有 <c>0..4, 6</c>
/// （<c>6:1155 / 0:777 / 4:713 / 1:191 / 3:147 / 2:70</c>），default 支在真件下不可达。</para>
/// </summary>
internal static class SetItemStatApply
{
    /// <summary>装备固定环长度（原版 12 × 312B，与 <see cref="InventoryLedger.EquipmentSlotCount"/> 同环）。</summary>
    internal const int EquipmentRing = InventoryLedger.EquipmentSlotCount;

    /// <summary>
    /// 列 → 镜像下标（<c>attrs.Add[]</c> 的 0..4）；返回 <c>-1</c> = 不加
    /// （含 <c>col 0</c>、<c>col -1</c> 与 <c>col ≥ 7</c>）。
    /// </summary>
    public static int MirrorIndex(int statType) => statType switch
    {
        1 => 0,
        2 => 1,
        4 => 2,
        3 => 3,
        5 => 4,
        6 => 5,          // 5 = 「五维全加」哨兵，不是下标
        _ => -1,
    };

    /// <summary>本 pass 的加值（槽 +227 优先，为 0 走选项等级 × 5 的兜底）。</summary>
    public static int OptionValue(ItemSlot slot) =>
        slot.SetOptionStatLevel != 0
            ? slot.SetOptionStatLevel
            : 5 * ((slot.Flag226 >> 2) & 3);

    /// <summary>
    /// 整 pass 等价物。原版每轮重算都跑，且**只在镜像上累加**（镜像已在本 pass 之前由
    /// 装备合计重新播种，见 <see cref="CharacterRecalc.Recalculate"/> 的第 1 步）。
    /// </summary>
    public static void Apply(CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);

        int ring = Math.Min(EquipmentRing, inventory.Length);
        for (int i = 0; i < ring; i++)
        {
            ItemSlot slot = inventory[i];
            int code = slot.ItemIndex;
            if ((ushort)code > ItemTable.ItemIndexMax)
            {
                continue;
            }

            if (ItemDurability.ExclorSetItemPacked(slot, table.Find((ushort)code) ?? default, code))
            {
                continue;
            }

            if (table.Find((ushort)code) is not ItemEntry entry)
            {
                continue;                                   // 表项 +0 > 0x2BFF ⇒ 原版第二道同形门
            }

            if (entry.ItemGroup == ItemTable.PentagramItemGroup)
            {
                continue;                                   // ItemGroup 25 是排除式，不是套装定义
            }

            if ((ushort)(code - 6649) <= 3)
            {
                continue;
            }

            int mask = slot.Flag226;
            if ((mask & 0x33) == 0)
            {
                continue;
            }

            if (!ItemSetTypeTable.Current.IsLinked(code))
            {
                continue;                                   // n3_11 ≡ qword_1445265D8 的登记门
            }

            int statType = entry.SetOptionStatType;
            if ((uint)(statType + 1) <= 1)
            {
                continue;                                   // -1 与 0 同档：不加
            }

            int mirror = MirrorIndex(statType);
            if (mirror < 0)
            {
                continue;                                   // 原版 default：只打 Option Attr Unk 日志
            }

            int value = OptionValue(slot);
            if (mirror == 5)
            {
                for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                {
                    attrs.Add[stat] += value;
                }

                continue;
            }

            attrs.Add[mirror] += value;
        }
    }
}

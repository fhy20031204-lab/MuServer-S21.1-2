namespace MuServer.GameServer;

/// <summary>
/// 槽 <c>+227</c>（套装属性档位）的唯一生产者 —— 原版 <c>sub_140457980</c>（508 B，
/// 全库唯一调用点 <c>sub_14037A450 @ 0x14037CEC2</c>）。
///
/// <para><b>为什么本轮才动</b>：2026-09-05 的伪码快照里本函数是<b>残缺</b>的
/// （<c>v11/v12/v13</c> 三条都没有赋值点 —— Hex-Rays 把 <c>sub_140027870</c> 的多输出寄存器丢了）。
/// 本轮按 <c>文档/IDA_MCP新通道使用要点</c> §六「反汇编层」重取，逐指令定死：
/// <c>.ida-mcp/_r174_disasm_457980.py</c> → <c>S21-GameServer/.ida-runs/r174_457980.txt</c>，
/// 跳转表 <c>jpt_140457A51</c> 七档实落点见 <c>.ida-runs/r174_probe2.txt</c>。</para>
///
/// <para><b>原生物面</b>（地址逐条对应反汇编）：</para>
/// <list type="number">
/// <item><c>0x14045798A</c>：入口先挡 <c>(u8)(optionLevel - 1) &gt; 1</c> ⇒ 只有 <b>1 / 2</b> 两档继续，
/// 其余<b>整支不动 <c>+227</c></b>（不是写 0 —— 这一字之差决定「没档位」与「档位 0」的区分）；</item>
/// <item><c>0x14045799C</c>：<c>index = *(i16*)(slot+6)</c>，<c>index &gt; 0x2BFF</c> 或表项 <c>+0 &gt; 0x2BFF</c> ⇒ return；</item>
/// <item><c>0x1404579D2</c>：<c>col = 表项 +480</c>；<c>col == -1</c> ⇒ return（本仓装载器缺属性写 <b>0</b>，
/// 见 <see cref="ItemEntry.SetOptionStatType"/> ⇒ −1 这一支在实装里不可达，照原样保留判据）；</item>
/// <item><c>0x1404579E4</c>：<c>mastery = ItemGroup &lt;= 0x37 ∧ (0x8000020804C000 &gt;&gt; ItemGroup) &amp; 1</c>
/// —— 与 <see cref="ItemTable.IsMasteryItem"/> 同一字面量（这里是内联展开，不走 <c>sub_140379730</c>）；</item>
/// <item><c>0x140457A03</c>：<c>family = sub_140027870(index)</c>，其本体 =
/// 表项 <c>+4</c> 的低字节 ∈ <c>{45,46,47,48,49,56}</c>（<c>46/45</c> 先判，再 <c>(g-47)&lt;=2 ∨ g==56</c>）；
/// <b>非 mastery 且非 family ⇒ 写 <c>+227 = 0</c> 并返回</b>。
/// ⚠★ <b>这一条在跳表之前</b> —— 所以 <c>col == 0</c> 的「只日志不写」支在权威包里根本走不到
/// （实测 <c>stat 0</c> 的 777 行<b>全部</b>既非 mastery 也非族 ⇒ 一律在前一条就被写 0 截走）。
/// 顺序写反（先 switch 再判族）会把「col 0 的 mastery 件」从「不写」变成「写 0」，
/// 而台架用合成表项专门钉了这一格。</item>
/// <item><c>0x140457A3C</c>：跳表按 <c>col</c> 取基址常量 <c>K</c>，再 <c>+= (optionLevel != 1)</c>：
/// <c>col 1..5 ⇒ K = 0,2,4,6,8</c>；<c>col 6</c> 且 mastery <c>⇒ K = 12</c>，<c>col 6</c> 且 family <c>⇒ K = 10</c>；
/// <c>col 0</c> 与 <c>col &gt;= 7</c> ⇒ 只记日志、<b>不写 <c>+227</c></b>（跳表实落 <c>0x140457B35</c>）；</item>
/// <item><c>0x140457ABD</c>：以 <c>tier = K + (optionLevel != 1)</c> 查公式表<b>type 2</b>
/// （<c>[base + 40*tier + 0x7D00] == -1</c> ⇒ 该档没配公式 ⇒ 日志返回；
/// <c>0x7D00 = 40×400×2</c> ⇒ 正是本仓 <see cref="FormulaTable"/> 的「下标 = index + 400×type」，
/// 文本段名 <c>//SetAddStatOption</c>）；</item>
/// <item><c>0x140457B06</c>：<c>sub_140309210(容器, 格式串, 表项 +300)</c> ⇒ 结果
/// <c>cvttsd2si</c> 截断取低 8 位写 <c>*(u8*)(slot+227)</c>。</item>
/// </list>
///
/// <para><b>权威包实测交叉印证</b>（<c>Data/Item/item.xml</c>，脚本
/// <c>.ida-mcp/_r174_itemxml_stat.py</c>）：带 <c>SetOptionStatType</c> 的 3,053 行里
/// <c>stat 6</c> 分两簇 —— mastery 簇（ItemGroup 18，<c>Level(+300) 恒 150</c>）走
/// <c>tier 12/13 = "(%d*0)+7" / "(%d*0)+15"</c> ⇒ 恒定 <b>7 或 15</b>；
/// family 簇（ItemGroup 45/46/47/48，<c>Level ∈ {150,340,360}</c>）走
/// <c>tier 10/11 = "%d/20" / "%d/10"</c> ⇒ 150 ⇒ 7/15、340 ⇒ 17/34、360 ⇒ 18/36。
/// 两簇都收敛到「套装 7 / 15 级」这一 MU 传统档位 ⇒ 上面那条 <c>tier</c> 表不是类比。</para>
/// </summary>
internal static class SetItemOptionLevel
{
    /// <summary>公式表段号：<c>Formula.txt</c> 的 <c>//SetAddStatOption</c>。</summary>
    public const int FormulaType = 2;

    /// <summary>套装族判据 <c>sub_140027870</c> 的 ItemGroup 集合（表项 <c>+4</c> 低字节）。</summary>
    public static bool IsSetItemFamily(int itemGroup) => itemGroup is 45 or 46 or 47 or 48 or 49 or 56;

    /// <summary>
    /// <c>col</c> → 基址常量 <c>K</c>；<c>-1</c> = 原版只记日志、不写 <c>+227</c>
    /// （<c>col 0</c> 与 <c>col &gt;= 7</c>；<c>col 6</c> 的 K 由 mastery/family 决定，故这里返回 −1 之外的值时
    /// 只有 1..5，<c>col 6</c> 请用 <see cref="TierOf"/>）。
    /// </summary>
    public static int BaseTier(int statType, bool mastery) => statType switch
    {
        1 => 0,
        2 => 2,
        3 => 4,
        4 => 6,
        5 => 8,
        6 => mastery ? 12 : 10,
        _ => -1,
    };

    /// <inheritdoc cref="BaseTier(int, bool)"/>
    /// <param name="optionLevel">槽 <c>+226</c> 的选项等级位（<c>(raw &gt;&gt; 2) &amp; 3</c>）；
    /// 非 1/2 时原版直接返回，故 <c>optionLevel != 1</c> 就是「档位取 +1 变体」。</param>
    /// <param name="family"><see cref="IsSetItemFamily"/>；<c>col == 6</c> 且非 mastery 时必须是 family 才有档。</param>
    public static int TierOf(int statType, int optionLevel, bool mastery, bool family)
    {
        if ((byte)(optionLevel - 1) > 1)
        {
            return -1;
        }

        if (statType == 6 && !mastery && !family)
        {
            return -1;
        }

        int baseTier = BaseTier(statType, mastery);
        return baseTier < 0 ? -1 : baseTier + (optionLevel != 1 ? 1 : 0);
    }

    /// <summary>
    /// 整函数等价物。返回 <c>false</c> = 原版<b>不写</b> <c>+227</c>（保持槽里的原字节）；
    /// 返回 <c>true</c> 时 <paramref name="level"/> 即写入值（含「非 mastery 非 family ⇒ 0」那一条）。
    /// </summary>
    public static bool TryCompute(ItemEntry entry, int optionLevel, out byte level)
    {
        bool mastery = ItemTable.IsMasteryGroup(entry.ItemGroup);
        bool family = IsSetItemFamily(entry.ItemGroup & 0xFF);

        // 原版 0x140457A17：非 mastery 支里 family 为假 ⇒ 写 0 并返回（mastery 支不看 family）。
        if (!mastery && !family)
        {
            level = 0;
            return (byte)(optionLevel - 1) <= 1;
        }

        int tier = TierOf(entry.SetOptionStatType, optionLevel, mastery, family);
        if (tier < 0 || !FormulaTable.TryGetCurrent(FormulaType, tier, out string format))
        {
            level = 0;
            return false;
        }

        double value = FormulaEvaluator.Evaluate(format, [entry.Level], out _, out _);
        level = (byte)(int)value;
        return true;
    }

    /// <summary>
    /// <c>sub_14037A450</c> 里 <b>同时</b>产出「槽 <c>+226</c> 的第二阶段终值」与「传给本函数的 <c>v307</c>」。
    ///
    /// <para>★★ R180 反证补正：原版对 <c>+226</c> 是<b>两阶段写</b> ——
    /// 阶段一在 25B 解码器 <c>sub_1403933B0</c>（本仓 <see cref="ItemRecordDecoder.DecodeInto"/>，
    /// 四子句掩码），阶段二在 <c>sub_14037A450</c>（本仓 <see cref="ItemDurability.ApplySlotDerivation"/>）
    /// 的 <c>LABEL_57</c>，拿<b>阶段一的输出</b>当 <c>a7</c> 再算一遍并覆写。
    /// 阶段二多出一档「非法编码 ⇒ <b>0</b>」，是 2026-11-02 登记的 <c>+226</c> 争议行的答案。</para>
    ///
    /// <para>分支（逐地址）：豁免支 <c>0x14037A420</c>（主码已登记 ∧ 合法，或 6644..6647 / 6649..6652）
    /// ⇒ <c>v26 = a7</c> 且 <c>v307 = 0</c>；否则先过非法门
    /// <c>0x14037A426</c> = <c>¬A ∧ ¬B ∨ ¬C</c>（<c>A = (a7&amp;3)∈{1,2}</c> ·
    /// <c>B = (a7&amp;0x30)==0x10</c> · <c>C = ((a7&gt;&gt;2)&amp;3)∈{1,2}</c>）⇒ <c>v26 = 0</c>；
    /// 否则 <c>A</c> ⇒ <c>v26 = a7 &amp; 0xF</c> 且 <c>v307 = (a7 &amp; 0xF) &gt;&gt; 2</c>；
    /// 否则（此时 <c>B ∧ C</c> 必然成立，中间那条 <c>¬B ⇒ 0</c> 是死码）⇒ <c>v26 = a7</c>、
    /// <c>v307 = (a7&gt;&gt;2)&amp;3</c>。</para>
    ///
    /// <para>★ 传给 <see cref="TryCompute"/> 的是 <paramref name="optionLevel"/>（= 原版 <c>v307</c>），
    /// 而<b>不是</b> <paramref name="flag226"/>：豁免支里 <c>v307 = 0</c> 而 <c>v26</c> 是原字节，
    /// 两者会分岔。</para>
    /// </summary>
    /// <param name="stageOneFlag226">阶段一写进槽 <c>+226</c> 的值（原版 <c>a7</c>）。</param>
    /// <param name="exempt">上面那条豁免支成立。</param>
    public static void Normalize(byte stageOneFlag226, bool exempt, out byte flag226, out int optionLevel)
    {
        if (exempt)
        {
            flag226 = stageOneFlag226;
            optionLevel = 0;
            return;
        }

        bool lowPair = (byte)((stageOneFlag226 & 3) - 1) <= 1;
        bool nibble10 = (((stageOneFlag226 & 0x30) - 16) & 0xEF) == 0;
        int bits = (stageOneFlag226 >> 2) & 3;
        bool levelValid = (byte)(bits - 1) <= 1;

        if ((!lowPair && !nibble10) || !levelValid)
        {
            flag226 = 0;                        // 非法编码 ⇒ 原版写 0（阶段一没有这一档）
            optionLevel = 0;
            return;
        }

        flag226 = lowPair ? (byte)(stageOneFlag226 & 0xF) : stageOneFlag226;
        optionLevel = bits;
    }
}


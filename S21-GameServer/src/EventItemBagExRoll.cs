namespace MuServer.GameServer;

/// <summary>Ex 袋资格门所需的三个角色字段（原版直接读角色对象，不经任何缓存）。</summary>
/// <param name="ClassIndex">职业下标 = <c>obj+180</c>(u16)，0..15，序同 <c>sub_1404B5130</c>。</param>
/// <param name="ChangeUp">转生段 = <c>obj+183</c>(u8)；职业门判据是 <c>旗标 &lt;= ChangeUp + 1</c>。</param>
/// <param name="AccountLevel">账号段 = <c>obj+2012</c>(i32)，用作 <c>AccountLevel0..3</c> 的下标。</param>
internal readonly record struct EventBagExWho(int ClassIndex, int ChangeUp, int AccountLevel);

/// <summary>一条 Config 的评估结果种类。</summary>
internal enum EventBagExKind
{
    /// <summary>DropRate 门未过，或无合格 DropInfo（原版静默跳到下一条 Config）。</summary>
    Nothing,

    /// <summary>抽到物品，可表征 ⇒ 交给既有序列号/地面管线。</summary>
    Item,

    /// <summary>抽到 RUUD（写钱包 + <c>C1 10 D0 F1</c> 通知）。</summary>
    Ruud,

    /// <summary>DropInfo 无物品但有 <c>MoneyAmount</c> ⇒ 地面金币。</summary>
    Zen,

    /// <summary>抽到 CashShop 支（需外部 CashShop 服务链路，本仓未接）。</summary>
    CashShop,

    /// <summary>抽到了奖励，但落在本仓不可表征的面上（附 <c>Reason</c>，计数 + WARN）。</summary>
    Rejected,
}

/// <summary>Ex 支抽出的一件物品（字段一一对应 <c>sub_14034CF90</c> 的实参）。</summary>
internal sealed record EventBagExItemRoll(
    int ItemIndex,
    int Level,
    int Skill,
    int Luck,
    int Option,
    int Excellent,
    int Durability,
    int SourceSlot);

/// <summary>一条 Config 的评估结果。</summary>
internal sealed record EventBagExResult(
    EventBagExKind Kind,
    EventBagExItemRoll? Item,
    int Amount,
    bool Fireworks,
    string? Reason)
{
    internal static EventBagExResult Nothing { get; } = new(EventBagExKind.Nothing, null, 0, false, null);
}

/// <summary>
/// <c>BagConfigEx</c> 族（Ex）的抽取模型 —— 一手依据 <b><c>sub_140386AB0</c></b>
/// （<c>ida_pseudo/GameServer_pseudo/shard_015.json</c> 键 <c>0x140386ab0</c>，772 行）。
///
/// <para><b>分派</b>：怪物袋入口 <c>sub_1403818C0:69-70</c> 在
/// <c>*(bag+32088) != *(bag+32096)</c>（Ex vector 非空）时<b>整支改道</b>
/// <c>sub_140386AB0</c>，classic 的 <c>ItemDropCount</c> 轮循环、<c>ItemDropRate</c>、
/// <c>DropZen</c>、<c>Fireworks</c> 四个 <c>BagConfig</c> 属性<b>全不参与</b>；
/// 开箱入口 <c>sub_1403814D0</c> 经 <c>sub_140380DA0:92-94</c> 改道 <c>sub_140384DC0</c>
/// （同一套抽取语义，只是不带落点/烟花/金币）。</para>
///
/// <para><b>轮次语义（与 classic 的根本差别）</b>：Ex 是<b>逐条 Config 各判一次</b> ——
/// <c>sub_140386AB0</c> 的 <c>LABEL_169</c> 无条件 <c>v13 += 926</c>（= 3704 B）走到下一条 Config，
/// 每条 Config 独立掷 <c>rand() % 10000 &lt; DropRate</c>，过了就产出<b>一份</b>奖励
/// ⇒ 一份 3 条 Config 的袋（如 <c>001 - Skeleton King.xml</c>）一次击杀最多产出 3 份。
/// 所有 Config 都没过门 ⇒ 返回 0（什么都不发，也<b>不</b>发地面金币）。</para>
///
/// <para><b>三分支互斥且有序</b>（同一 DropInfo 上）：Ruud vector 非空 → RUUD 支；
/// 否则 CashShop vector 非空 → CashShop 支；否则 ItemEx vector 非空 → 物品支；
/// 三者皆空 → <c>MoneyAmount &gt; 0</c> 时发地面金币（<c>sub_1403AEED0</c>）。</para>
///
/// <para><b>★ 本仓工程约束（不是原版上限）</b>：不可表征面按「拒收 + 计数 + WARN」处理，
/// 见 <see cref="RollItem"/> 的逐条判据与 <c>docs/GS数据面缺口登记_2026-10-28.md</c> §十二。</para>
/// </summary>
internal static class EventItemBagExRoll
{
    /// <summary>
    /// Ex 怪物袋的掉落类别 —— <c>sub_140386AB0:718</c> 调 <c>sub_14034CF90</c> 的<b>末参 = 20</b>
    /// （classic 怪物袋 <c>sub_1403818C0:211</c> 是 15）。落在 DS 建物请求帧 <c>+74</c>。
    /// </summary>
    public const byte MonsterBagExDropType = 20;

    /// <summary>RUUD 钱包钳制上界（<c>if ( v30 + v29 &lt; 2000000000 )</c>，GM 支 <c>sub_140324630</c> 同值）。</summary>
    public const long RuudCap = 2_000_000_000;

    /// <summary>Config 门的模数（<c>v11 = rand() - 10000 * (rand() / 10000)</c>）。</summary>
    public const int ConfigRateModulus = 10_000;

    /// <summary>DropInfo 的 <c>OptionValue</c> 位 0 = 发烟花（<c>sub_140420A20</c>）。</summary>
    public const int OptionValueFireworksBit = 1;

    /// <summary>DropInfo 的 <c>OptionValue</c> 位 1 = 职业门改判<b>组队任一成员</b>（<c>sub_140387840</c> 的 <c>a2</c>）。</summary>
    public const int OptionValuePartyBit = 2;

    /// <summary>卓越位重复抽样的看门狗（原版 <c>if ( ++v109 &gt; 1000 )</c> + <c>[ItemOptionRate][MakeNewOption]</c> 日志）。</summary>
    public const int ExcellentAttemptWatchdog = 1000;

    /// <summary>Config 门：<c>(int)(rand() % 10000) &lt; DropRate</c>。DropRate &gt; 10000 ⇒ 恒过（部署件有 1 条 100000）。</summary>
    public static bool ConfigRateHits(int dropRate, int roll) => Mod(roll, ConfigRateModulus) < dropRate;

    /// <summary>
    /// 职业门 —— <c>sub_140387840</c> 的<b>非组队支</b>（<c>OptionValue &amp; 2 == 0</c>）：
    /// <code>v10 = *(a3 + 4 * *(unsigned __int16 *)player[180]);
    /// return v10 &amp;&amp; v10 &lt;= *(unsigned __int8 *)player[183] + 1;</code>
    /// 即「该职业旗标非 0，且不超过 <c>ChangeUp + 1</c>」—— 与装备面
    /// <c>sub_140390730</c> 的职业门同判据（本仓既有实现 <c>ItemMoveExecutor.cs:378-379</c>）。
    /// <para>⚠ 组队支（<c>OptionValue &amp; 2</c>，遍历 <c>sub_1404E6960</c> 取 5 个队员逐个判）
    /// 本仓<b>未接</b>：S21 部署件 758 条 DropInfo 的 <c>OptionValue</c> 实测<b>全 0</b>
    /// ⇒ 该支在本包不可达；调用方对非 0 值走 <see cref="EventBagExKind.Rejected"/>。</para>
    /// </summary>
    public static bool IsClassEligible(EventBagExDropInfo info, EventBagExWho who)
    {
        if (who.ClassIndex < 0 || who.ClassIndex >= info.ClassFlags.Count) { return false; }
        int flag = info.ClassFlags[who.ClassIndex];
        return flag != 0 && flag <= who.ChangeUp + 1;
    }

    /// <summary>账号段门 —— <c>if ( v17[player[503] + 8] )</c>：取 <c>AccountLevel0..3</c> 里本账号段那一列，非 0 即过。</summary>
    public static bool IsAccountLevelEligible(EventBagExDropInfo info, EventBagExWho who)
    {
        if (who.AccountLevel < 0 || who.AccountLevel >= info.AccountLevel.Count) { return false; }
        return info.AccountLevel[who.AccountLevel] != 0;
    }

    /// <summary>
    /// 在一条 Config 内按 <c>SectionRate</c> 加权抽一条 DropInfo ——
    /// <c>sub_140386AB0:205-235</c>：先 <c>sub_1404345F0(mgr, DropInfoCount)</c> 预留，
    /// 再对每条 DropInfo 过两道门且 <c>SectionRate &gt; 0</c> 才灌一个累计区间
    /// （<c>{ptr, start, start + SectionRate}</c>），最后 <c>sub_140017550</c> 抽一个。
    /// <para>★ <c>SectionRate &lt;= 0</c> 的 DropInfo <b>不进池</b>（部署件 47 条为 0 ⇒ 永不可达）。</para>
    /// <para>★ 原版 <c>CRandomManager</c> 的取值是 <c>(total * rand32) &gt;&gt; 32</c>（乘高位），
    /// 本仓沿用既有 <c>ItemOptionRateTable.Roll</c> 的 <c>roll % total</c> 口径 ——
    /// 同分布、非逐位同源，与 <c>sub_1403C1540</c> 普通掉落支的既有取舍一致。</para>
    /// <para>无合格条目 ⇒ null（原版 <c>sub_140017550</c> 返 0 → 跳下一条 Config）。</para>
    /// </summary>
    public static EventBagExDropInfo? PickDropInfo(EventBagExConfig config, EventBagExWho who, IBagRandom random)
    {
        int total = 0;
        foreach (EventBagExDropInfo info in config.DropInfos)
        {
            if (info.SectionRate <= 0 || !IsClassEligible(info, who) || !IsAccountLevelEligible(info, who))
            { continue; }
            total += info.SectionRate;
        }

        if (total <= 0) { return null; }

        int remaining = Mod(random.Next(), total);
        foreach (EventBagExDropInfo info in config.DropInfos)
        {
            if (info.SectionRate <= 0 || !IsClassEligible(info, who) || !IsAccountLevelEligible(info, who))
            { continue; }
            remaining -= info.SectionRate;
            if (remaining < 0) { return info; }
        }

        return null;
    }

    /// <summary>
    /// 评估一条 Config（门 → 抽 DropInfo → 三分支）。<b>不</b>产生任何副作用：
    /// 落点、序列号批次、钱包写入与发帧全在宿主侧。
    /// </summary>
    public static EventBagExResult EvaluateConfig(EventBagExConfig config, EventBagExWho who,
        IBagRandom random, ItemOptionRateTable rates, ItemTable items)
    {
        if (!ConfigRateHits(config.DropRate, random.Next())) { return EventBagExResult.Nothing; }

        EventBagExDropInfo? info = PickDropInfo(config, who, random);
        if (info is null) { return EventBagExResult.Nothing; }

        bool fireworks = (info.OptionValue & OptionValueFireworksBit) != 0;
        if ((info.OptionValue & ~OptionValueFireworksBit) != 0)
        {
            // OptionValue 位 1（组队职业门）与其余位本仓未接；不静默当成 0 处理。
            return new(EventBagExKind.Rejected, null, 0, fireworks,
                $"OptionValue={info.OptionValue} 的组队/未取证位未接");
        }

        if (info.Ruud.Count > 0)
        {
            EventBagExRuud ruud = info.Ruud[Mod(random.Next(), info.Ruud.Count)];
            return new(EventBagExKind.Ruud, null, RollRuudAmount(ruud, random), fireworks, null);
        }

        if (info.CashShop.Count > 0)
        {
            return new(EventBagExKind.CashShop, null, 0, fireworks,
                "BagCashShopEx 需 CashShop 服务链路（sub_1404CA2E0 → qword_144829228），本仓未接");
        }

        if (info.Items.Count > 0) { return RollItem(info, random, rates, items, fireworks); }

        // 三 vector 全空：sub_140386AB0:747-752 用 MoneyAmount 发地面金币。
        return info.MoneyAmount > 0
            ? new(EventBagExKind.Zen, null, info.MoneyAmount, fireworks, null)
            : EventBagExResult.Nothing;
    }

    /// <summary>
    /// RUUD 金额 —— <c>sub_140386AB0:241-247</c>：先在 RuudInfo 里等概率取一条，
    /// 再 <c>rand() % (RuudMax - RuudMin + 1) + RuudMin</c>（闭区间，与 classic 的等级区间同形）。
    /// </summary>
    public static int RollRuudAmount(EventBagExRuud ruud, IBagRandom random)
    {
        if (ruud.RuudMax < ruud.RuudMin) { return ruud.RuudMin; }
        return ruud.RuudMin + Mod(random.Next(), ruud.RuudMax - ruud.RuudMin + 1);
    }

    /// <summary>
    /// 物品支 —— <c>sub_140386AB0:436-553</c> + <c>:688-695</c>。
    ///
    /// <para><b>抽取序（原样）</b>：等概率取一条 ItemEx → 七个预置值
    /// （Level = <c>ItemEx@Level</c> 的<b>低 8 位</b>、skill/luck/option/exc/set = 0、socket = 0xFF）→
    /// 依次用 <c>Option0..Option6</c> 作行号查 <c>ItemOptionRate.txt</c> 的第 0..6 节
    /// （<c>sub_14039FAA0/FC10/FDC0/FF70</c>、<c>sub_1403A0220/A04A0/A0660</c>）；
    /// <b>行号查不到（含 −1）原版不写出参</b> ⇒ 保留预置值。</para>
    ///
    /// <para><b>卓越位</b>：<c>Option4</c> 抽到的是<b>个数</b>；非 0 时原版先试
    /// <c>sub_140246640</c>（ItemGradeOption 生成器），未命中才走
    /// 「在 <c>sub_1403A08B0</c> 给出的槽数里抽不重复位、1000 次看门狗」的通用支。</para>
    /// </summary>
    public static EventBagExResult RollItem(EventBagExDropInfo info, IBagRandom random,
        ItemOptionRateTable rates, ItemTable items, bool fireworks)
    {
        int slot = Mod(random.Next(), info.Items.Count);
        EventBagExItem item = info.Items[slot];
        int itemIndex = (ushort)item.ItemIndex; // 消费侧 *(unsigned __int16 *)(rec + 4)
        if ((uint)itemIndex >= EventItemBagTable.ItemTypeCount || items.Find((ushort)itemIndex) is not { } entry)
        { return Reject(fireworks, $"物品码 {item.ItemIndex} 不在 Item.xml（Ex 支）"); }

        int level = item.Level & 0xFF;
        // 七节选项：行号查不到（含 −1）或权重全零 ⇒ 原版不掷骰、不写出参 ⇒ 保留上面的预置值。
        if (rates.HasRow(ItemOptionRateTable.SectionLevel, item.Option0))
        { level = rates.Roll(ItemOptionRateTable.SectionLevel, item.Option0, random.Next()); }
        int skill = DrawOption(rates, ItemOptionRateTable.SectionSkill, item.Option1, random);
        int luck = DrawOption(rates, ItemOptionRateTable.SectionLuck, item.Option2, random);
        int option = DrawOption(rates, ItemOptionRateTable.SectionJewelOfLife, item.Option3, random);
        int excellentCount = DrawOption(rates, ItemOptionRateTable.SectionExcellent, item.Option4, random);
        int setValue = DrawOption(rates, ItemOptionRateTable.SectionSet, item.Option5, random);
        int socketCount = rates.HasRow(ItemOptionRateTable.SectionSocket, item.Option6)
            ? rates.Roll(ItemOptionRateTable.SectionSocket, item.Option6, random.Next())
            : -1; // 预置 n255 = -1（五字节 0xFF）

        // ---- 不可表征面（逐条给出原版出处；不静默降级成普通物品）----
        if (item.Attribute != 0)
        {
            // sub_140386AB0:689-692 → time64(nullptr) + Attribute 写进建物请求的时限槽。
            return Reject(fireworks, $"时限物品（Attribute={item.Attribute} 秒）未接");
        }

        if (item.Grade != 0 || item.ErrtelOptionLevel != 0 || item.Duration != 0)
        {
            // :602-651 的 errtel/五角星支：Grade 顶替卓越位、ErrtelOptionLevel 定档、
            // Duration 作为第 0 节行号逐槽生成（sub_140410270 / sub_140202800）。
            return Reject(fireworks,
                $"errtel/五角星面未接（Grade={item.Grade} ErrtelOptionLevel={item.ErrtelOptionLevel} Duration={item.Duration}）");
        }

        if (entry.ItemGroup == 29)
        {
            // :667-672 组 29 把时限拆进 v151/v152 两字节并把耐久清 0（classic 支同判据）。
            return Reject(fireworks, "物品组 29 的时限字节面未接");
        }

        if (entry.ItemOverlap > 0 && item.Durability == entry.ItemOverlap)
        {
            // :654-666 —— 耐久恰好等于该物品的堆叠上限时，原版不是发这件，而是
            // sub_1403A1640 换成另一个物品码并把耐久清 0（classic 支 sub_140380DA0:409-420 同形，
            // 判据同为 dword_142C43D88[136 * idx]）。换码表未接 ⇒ 拒收，不发「看着像但不是」的那件。
            return Reject(fireworks, $"堆叠整包换码（sub_1403A1640）未接（durability={item.Durability} == ItemOverlap）");
        }

        if (setValue != 0)
        {
            // sub_1403A0B30：未登记物品直接写 0；登记过的才解析套装位（需成对表的 +4/+8/+12 三列，本仓只有键集）。
            if (ItemOptionMaskExemptions.IsRegistered(itemIndex))
            { return Reject(fireworks, $"套装位解析（sub_1403A0B30）未接（set={setValue}）"); }
            setValue = 0;
        }

        if (socketCount > 0)
        {
            // :511-553 —— 未登记且 ItemGroup != 25 ⇒ 原版把 socket 复位成 0xFF（等价无孔），可直接放行；
            // 其余两种（登记过 ⇒ min(count, 成对表 kind)；未登记但组 25 ⇒ min(count,5)）都要往
            // 建物请求 +49..53 写 0xFE 孔位标记，而本仓 ItemSlot 侧不承载孔位 ⇒ 拒收。
            if (!ItemOptionMaskExemptions.IsRegistered(itemIndex) && entry.ItemGroup != ItemTable.PentagramItemGroup)
            { socketCount = -1; }
            else { return Reject(fireworks, $"socket 孔位面未接（count={socketCount}）"); }
        }

        int excellent = 0;
        if (excellentCount > 0)
        {
            if (items.IsMasteryItem((ushort)itemIndex))
            {
                // :555-567 掌握族走 sub_1402A8280 生成具体选项值（不是位掩码），本仓未接。
                return Reject(fireworks, "掌握族卓越选项生成器（sub_1402A8280）未接");
            }

            // sub_140386AB0:479：先试 ItemGradeOption 的 sub_140246640；命中即用其首字节，
            // 未命中才走 sub_1403A08B0 的通用不重复位掩码。
            if (itemIndex is 6693 or 6659)
            {
                excellent = excellentCount;
            }
            else if (ItemGradeOptionTable.Current.TryGenerateEventBagMask(
                items, itemIndex, excellentCount, ExcellentSlots(itemIndex, entry), random, out int gradeExcellent))
            {
                excellent = gradeExcellent;
            }
            else
            {
                excellent = RollExcellentMask(itemIndex, entry, excellentCount, random);
            }
        }

        if ((uint)level > 15 || (uint)skill > 1 || (uint)luck > 1 || (uint)option > 7
            || (uint)excellent > 63 || (uint)item.Durability > 255)
        {
            return Reject(fireworks,
                $"抽出值超出序列号请求可表征范围（level={level} skill={skill} luck={luck} option={option} excellent={excellent} durability={item.Durability}）");
        }

        return new(EventBagExKind.Item,
            new EventBagExItemRoll(itemIndex, level, skill, luck, option, excellent, item.Durability, slot),
            0, fireworks, null);
    }

    /// <summary>
    /// 卓越位掩码 —— <c>sub_140386AB0:483-502</c>：在 <see cref="ExcellentSlots"/> 个位里抽
    /// <b>不重复</b>的位直到凑满请求个数，抽满或看门狗 1000 次为止（原版同形，含
    /// <c>[ItemOptionRate][MakeNewOption] onTryCount:%d</c> 那句日志的触发条件）。
    /// </summary>
    public static int RollExcellentMask(int itemIndex, ItemEntry entry, int requested, IBagRandom random)
    {
        int slots = ExcellentSlots(itemIndex, entry);
        if (slots <= 0) { return 0; }
        int mask = 0;
        int drawn = 0;
        int attempts = 0;
        while (drawn < requested && drawn < slots)
        {
            int bit = 1 << Mod(random.Next(), slots);
            if ((mask & bit) == 0) { mask |= bit; drawn++; }
            if (++attempts > ExcellentAttemptWatchdog) { break; }
        }

        return mask;
    }

    /// <summary>
    /// 该物品能挂几个卓越位 —— <c>sub_1403A08B0</c>（<c>shard_015.json:0x1403a08b0</c>）逐支转写。
    /// 判据只用到表项 <c>+0</c> 展平码、<c>+4</c> ItemGroup、<c>+8</c> KindA、<c>+16</c> Slot
    /// （视角与偏移依据见 <see cref="ItemTable"/> 类文档），加一批硬编码物品码。
    /// <para>★ 调用前提是物品码已在 <c>[0, 11264)</c> 且表项在册 —— 物品支在调用前已验过
    /// （<c>sub_140386AB0:469-472</c> 的 <c>&gt;= 0x2C00</c> / 表项 <c>+0 &gt; 0x2BFF</c> 两道门），
    /// 故原版 <c>idx &lt; 0</c> 与 <c>&gt;= 11264</c> 两条支在此不可达。</para>
    /// </summary>
    public static int ExcellentSlots(int itemIndex, ItemEntry entry)
    {
        // 表项 +0（展平码）在册 = 原版 i_66[v2 / 4] <= 0x2BFF；表项 +8 = KindA、+16 = Slot、+4 = ItemGroup。
        bool idRegistered = entry.Index <= ItemTable.ItemIndexMax;
        bool kindARegistered = entry.KindA <= ItemTable.ItemIndexMax;
        int slots = 6;

        // Slot ∈ {24, 26, 27}（且 KindA 在册）⇒ LABEL_11：3，物品码 6686 给 4。
        if (idRegistered && kindARegistered && entry.Slot is 24 or 26 or 27)
        { slots = (itemIndex == 6686 ? 1 : 0) + 3; }

        // 6566..6574 无条件重算同一式（该区间不含 6686 ⇒ 恒 3）。
        if ((uint)(itemIndex - 6566) <= 8) { slots = (itemIndex == 6686 ? 1 : 0) + 3; }

        if (kindARegistered && entry.Slot == 25) { slots = 4; }

        // 6575..6617 里的位图命中（实测 = 6575..6581 / 6613 / 6617），或 6640 / 6301 ⇒ 4。
        if (((uint)(itemIndex - 6575) <= 0x2A
                && (GradeSlotsBitmap & (1UL << (itemIndex - 6575))) != 0)
            || itemIndex is 6640 or 6301)
        { slots = 4; }

        // LABEL_28 那两支合流后的净效果：ItemGroup == 6 且展平码在册时，
        // KindA == 76 ⇒ 4（n4）、KindA == 106 ⇒ 2，其余保持不动。
        if (idRegistered && entry.ItemGroup == 6)
        {
            if (entry.KindA == 76) { slots = 4; }
            else if (entry.KindA == 106) { slots = 2; }
        }

        if ((uint)(itemIndex - 6406) <= 3) { slots = 2; }
        if ((uint)(itemIndex - 6423) <= 3) { slots = 2; }
        if (itemIndex is 6410 or 6411 or 6624 or 6659 or 6693) { return 3; }
        return slots;
    }

    /// <summary><c>sub_1403A08B0</c> 里 <c>_bittest64(&amp;0x4200000007F, itemIndex - 6575)</c> 的字面位图。</summary>
    private const ulong GradeSlotsBitmap = 0x4200000007FUL;

    private static EventBagExResult Reject(bool fireworks, string reason) =>
        new(EventBagExKind.Rejected, null, 0, fireworks, reason);

    /// <summary>预置 0 的那六节（skill/luck/option/exc/set/socket）共用的抽取口。</summary>
    private static int DrawOption(ItemOptionRateTable rates, int section, int row, IBagRandom random) =>
        rates.HasRow(section, row) ? rates.Roll(section, row, random.Next()) : 0;

    internal static int Mod(int value, int divisor) => (int)(((long)value % divisor + divisor) % divisor);
}

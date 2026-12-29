namespace MuServer.GameServer;

/// <summary>
/// 重算 <b>pass #12</b> —— 耳环（Earring）选项施加。原版两件：
/// 驱动 <c>sub_140286D30</c>（891 B，日志串 <c>[CalcEarringItemOption][Normal]</c> /
/// <c>[CalcEarringItemOption][Bonus]</c>）+ 施加器 <c>sub_1402870B0</c>（1,580 B，
/// 32 格跳表 + default 日志 <c>[EarringSystem]…</c>）。
///
/// <para><b>取证口径</b>：全部来自反汇编 + IDA 的跳表逐格标注 + 机器码位移，底稿
/// <c>S21-GameServer/.ida-runs/r184_earring.txt</c>（两条函数全文）、
/// <c>r184_earring_args.txt</c>（参数与栈读的 raw bytes）、
/// <c>r184_earring_tables.txt</c>（三张运行期表的写者与日志串）。
/// 伪码快照对这两件同样是 <c>goto</c> 汤，不作依据。</para>
///
/// <para><b>槽面</b>：耳环不在固定环 12 槽里，而是<b>绝对槽号 237 / 238</b>
/// （原版 <c>lea rax,[rbp+0EDh] / imul rax,138h</c>，<c>0xED = 237</c>）。
/// Normal 腿的门：主码（<c>movsx word [槽+6]</c>）满足 <c>(u16)码 ≤ 0x2BFF</c> ∧
/// <c>0 ≤ (i16)码</c> ∧ <c>(u16)码 &lt; 0x2C00</c>；表项 <c>KindA ≤ 0x2BFF</c> 且
/// <b><c>ItemGroup == 19</c></b>；且该码在 <c>EarringItemOption.txt</c> 段 2 的 map 里有行。</para>
///
/// <para><b>季数</b>：取 map 节点 <c>+0x24</c> = 本仓
/// <see cref="EarringSystemTable.OptionRow.Group"/>（原版 <c>mov rax,[rcx+20h]; shr rax,20h</c>
/// = MSVC <c>std::map</c> 节点「键在 +0x20、值从 +0x24 起」的取法），再折一次
/// <c>n ≥ 8 ? n - 8 : n</c>（<c>lea ebx,[rax-8] / cmovl ebx,eax</c>）。</para>
///
/// <para><b>Normal 腿</b>：每只耳环读 <c>槽+255..+259</c> 五个字节，<c>0xFF</c> ⇒ 跳过该字节；
/// 否则 <b><c>档位 = 字节 &amp; 7</c></b>、<b><c>效果 = 字节 &gt;&gt; 3</c></b>
/// （★ 与直觉相反：那三位在原版日志里就叫 <c>OptionValue</c>，是<b>查表档位</b>；
/// 高五位才是跳表下标）。用 (季, 档位) 在段 4 的 12B 表里<b>线性首中</b>
/// （<see cref="EarringSystemTable.ExtraRow"/> = Group/Index/Value）取<b>量</b>；
/// 取不到 ⇒ 原版打 <c>Table Dont Have Info [EarringSeason:%d][OptionValue:%d]</c>，
/// 本仓计入 <see cref="Stats.MissingRow"/> 不落值。
/// ★ 两只耳环的 Normal 腿<b>都跑</b>，季数不同也不拦 Normal —— 同季只影响 Bonus 旗。</para>
///
/// <para><b>Bonus 腿</b>：旗 = 「第二只与前一只同季」∧「第二只的 <c>槽+36</c>（f32）&gt; 0.0」
/// （原版 <c>comiss</c> 比的是当前这一只的 <c>+36</c>）；随后要求 <c>季 ≤ 8</c>，
/// 取段 3 的 28B 行（<see cref="EarringSystemTable.BonusRow"/>）—— 节点布局 =
/// <c>{季, (效果, 档位) × 3}</c> ⇒ <c>+4/+0xC/+0x14</c> 是<b>效果</b>、
/// <c>+8/+0x10/+0x18</c> 是<b>档位</b>；<c>档位 == -1</c> 跳过，<c>档位 &gt; 8</c> 走日志支。
/// 每格再查一次同一张段 4 表取量。★ <b>第二只耳环</b>对效果 <c>∈ {28,29,30,31}</c> 直接跳过 ——
/// 那四格正是走 <c>//Earrings</c> 公式的重腿，防重复计入，这条最容易写漏。
/// Bonus 腿的门与 Normal 不同：只查 <c>(u16)码 ≤ 0x2BFF</c> + <c>KindA</c> + <c>ItemGroup == 19</c>
/// （<b>没有</b> <c>&lt; 0x2C00</c> 与符号检查），照抄。</para>
///
/// <para><b>施加器参数（raw bytes 定死；<c>arg_XX</c> 标签不可信，见
/// <c>文档/IDA_MCP新通道使用要点_2026-09-24.md</c> §六）</b>：
/// <c>sub_1402870B0(a1=未用, a2=对象, a3=效果, a4=量, a5=相位旗, a6=耳环物品 Level)</c>。
/// 铁证：<c>0x140286F55 = 89 44 24 28</c>（写 <c>[R+28h]</c> = 第六参 ← <c>槽+8</c>）、
/// <c>0x140286F5D = 44 88 64 24 20</c>（写 <c>[R+20h]</c> = 第五参 ← 相位旗）、
/// <c>0x1402870BA = 80 7C 24 50 00</c>（读 <c>[rsp+50h]</c> = <c>R+20h</c> = 相位 ⇒ 选链）、
/// <c>0x140287462 = 44 8B 44 24 58</c>（读 <c>[rsp+58h]</c> = <c>R+28h</c> = 物品等级 ⇒ 公式实参）。
/// 施加器把 <c>rbx</c> 溢出到自己的 <c>a1</c> 影子槽（<c>48 89 5C 24 10</c>）⇒ <c>a1</c> 确实未用。</para>
///
/// <para><b>两条链只看相位旗</b>（与 pass#4/#6 同形）：<c>a5 != 0</c> 时效果 0..4 走
/// <b>镜像五维</b>（<c>0→+0x118 Str · 1→+0x11C Dex · 2→+0x124 Ene · 3→+0x120 Vit ·
/// 4→+0x128 Ldr</c>，★ <c>2↔3</c> 又互换，照抄），效果 ≥ 5 继续进跳表；
/// <c>a5 == 0</c> 时效果 <c>≤ 4</c> 与效果 <c>== 24</c> <b>都直接 return</b>
/// （24 = 「五维全加」那格 ⇒ 只在相位 1 生效）。</para>
///
/// <para><b>32 格落点</b>（量 = <c>a4</c>；偏移名取自 <see cref="GameObjectProperties"/>）：</para>
/// <code>
/// 5   844,852 PhysiDamageMinLeft/MinRight      15  f32 3084
/// 6   840,848 PhysiDamageMaxLeft/MaxRight      16  3088 CriticalDamage
/// 7   824 与 828 各 += 自身*量/100（百分比）    17  f32 3092
/// 8   SIMD 840,844,848,852                    18  3096 ExcellentDamage
/// 9   924,928 Attack/Defense SuccessRate       19  3064 SkillDamageBonus
/// 10  932 Defense                             20  f32 3068
/// 11  360 AddLife                             21  f32 3076
/// 12  364 AddMana                             22  仅当 [槽1]+6 ∈ [0xC00,0xDFF]（盾）
/// 13  328 AddBP                                  ⇒ 932 += 932*量/100
/// 14  f32 3152                                23  SIMD 840..852 + 824 + 828
///                                              24  SIMD 镜像 280,284,288,292 再 +296（仅相位 1）
///                                              25  default ⇒ 日志
///                                              26  SIMD 840..852
///                                              27  824,828,832,836
///                                              28  //Earrings[量](耳环Level) → 824 与 828
///                                              29  → 3096 · 30 → 3088
///                                              31  → SIMD 840..852 且 824,828,832,836
/// </code>
///
/// <para><b>公式族</b>：效果 28..31 读 <c>dword_148AAF2B0 + 0x23280 + 40*量</c> ⇒
/// 下标 = <c>量 + 400×9</c> ⇒ <b>Formula.txt 的 type 9 = <c>//Earrings</c> 段</b>
/// （同一函数里 <c>[FormulaAlgorithm][GetFormulaInfo]</c> 日志支硬编码 <c>r8d = 9</c> 二次确认）。
/// 实参 = <b>耳环物品的 Level</b>（<c>槽+8</c>），结果 <c>cvttsd2si</c> 截断。
/// 先挡 <c>量 &gt; 0x18F</c>（= <see cref="FormulaTable.MaxIndex"/>），再挡 <c>+0 == -1</c> 的无效行。</para>
///
/// <para><b>写点分路（与 <see cref="HarmonyStatApply"/> 同口径）</b>：镜像五维 →
/// <see cref="CharacterAttributes.Add"/>；<c>328/360/364</c> → <c>SessInt148/168/16C</c>
/// （这三槽每轮被派生重算覆写 ⇒ 必须在其后追加）；其余对象偏移 →
/// <see cref="ObjectContributionLedger.ApplyOrdered"/>，因为本 pass 含<b>百分比</b>格
/// （7 与 22），普通差值账本会让百分比每轮复利。</para>
///
/// <para><b>实装边界（诚实登记）</b>：① default 格与两条 <c>Table Dont Have Info</c> 只计数；
/// ② <c>go == null</c> 时对象偏移那半（百分比 / SIMD / 公式 / 战斗属性）没有承载点 ⇒
/// 计入 <see cref="Stats.NoTarget"/> 且不写（与 <see cref="ItemOptionApply"/> 的
/// 「无对象就整支不跑」相比，本件保留镜像与 328/360/364 那几格，因为它们在 attrs 上）；
/// ③ 原版把段 2 行前 48B <c>movups</c> 复制进局部、全文再无读者 ⇒ 不复制、不伪造；
/// ④ 施加器返回值原版未初始化且无人读 ⇒ 不伪造返回值。</para>
/// </summary>
internal static class EarringStatApply
{
    /// <summary>两只耳环的绝对槽号起点（原版 <c>0xED</c>）。</summary>
    internal const int FirstEarringSlot = 237;
    internal const int EarringSlotCount = 2;

    /// <summary>五个选项字节所在槽偏移（<c>0xFF</c> = 该格空）。</summary>
    internal const int OptionByteOffset = 255;
    internal const int OptionByteCount = 5;
    internal const int EmptyByte = 0xFF;

    /// <summary>低三位 = 查表档位（原版日志名 <c>OptionValue</c>），高五位 = 跳表下标。</summary>
    internal const int TierMask = 7;
    internal const int EffectShift = 3;

    /// <summary>Bonus 腿的档位上限（原版 <c>cmp edx, 8 / ja</c>，故 0..8 放行）。</summary>
    internal const int BonusTierMax = 8;

    /// <summary>耳环件 = 表项 <c>+4</c> = <c>ItemGroup == 19</c>（真件 16 件耳环全部
    /// <c>ItemGroup=19 · KindA=77 · KindB=1 · Slot=238/237</c> ⇒ 基址口径的铁证）；
    /// Normal 腿还要求主码 &lt; 0x2C00。</summary>
    internal const int EarringItemGroup = 19;
    internal const int EarringIndexExclusive = 0x2C00;

    /// <summary>季数折叠点（<c>n ≥ 8 ⇒ n-8</c>），Bonus 腿还要求 <c>季 ≤ 8</c>。</summary>
    internal const int SeasonFold = 8;
    internal const int BonusSeasonMax = 8;

    /// <summary>Bonus 行的格数（28B 节点 = 季 + 三对 (效果, 档位)）。</summary>
    internal const int BonusCellCount = 3;

    /// <summary>Formula.txt 的 <c>//Earrings</c> 段 = type 9。</summary>
    public const int FormulaType = 9;

    /// <summary>case 22 的盾段：装备槽 1（左手）主码 ∈ <c>[0xC00, 0xDFF]</c>。</summary>
    internal const int ShieldIndexMin = 0x0C00;
    internal const int ShieldIndexExclusive = 0x0E00;

    internal readonly record struct Stats(
        int Applied, int MissingRow, int DefaultLog, int OutOfRange, int GuardSkipped, int NoTarget);

    /// <summary>第二只耳环在 Bonus 腿里跳过的公式效果。</summary>
    internal static bool IsFormulaEffect(int effect) => effect is >= 28 and <= 31;

    /// <summary>只写 attrs（镜像 / 328 / 360 / 364）的格子；其余都要对象承载点。</summary>
    internal static bool IsAttrsOnlyCell(int effect) =>
        effect is (>= 0 and <= 4) or 11 or 12 or 13 or 24;

    public static int FoldSeason(int raw) => raw >= SeasonFold ? raw - SeasonFold : raw;

    /// <summary>相位 1（<c>sub_1404018B0</c> 传 1 的那次）。</summary>
    /// <summary>★ 两相位各用**各自的账本键**（同 <see cref="ItemOptionApply"/> 的 <c>PhaseTwoKey</c> 口径）：
    /// 相位 1 也写对象偏移（效果 ≥ 5 那几格），若两相位共用一键，相位 0 会把相位 1 的贡献当「上轮」退掉。
    /// </summary>
    private static readonly object PhaseOneKey = new();
    private static readonly object PhaseTwoKey = new();

    public static Stats ApplyFirstPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go) =>
        Run(phaseOne: true, attrs, inventory, table, go, PhaseOneKey);

    /// <summary>相位 0（传 0 的那次）。</summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go) =>
        Run(phaseOne: false, attrs, inventory, table, go, PhaseTwoKey);

    private static Stats Run(
        bool phaseOne,
        CharacterAttributes attrs,
        ItemSlot[] inventory,
        ItemTable table,
        GameObject? go,
        object ledgerKey)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);

        var stats = new Accumulator();
        EarringSystemTable earrings = EarringSystemTable.Current;

        if (go is null)
        {
            Scan(phaseOne, attrs, inventory, table, earrings, target: null, stats);
            return stats.ToStats();
        }

        ObjectContributionLedger.ApplyOrdered(go, ledgerKey,
            target => Scan(phaseOne, attrs, inventory, table, earrings, target, stats));
        return stats.ToStats();
    }

    /// <summary>
    /// 驱动全文。★ 原版顺序不可调换：先把两只耳环的 Normal 腿扫完（同时记下第一只的季数
    /// 与 Bonus 旗），再在「旗 ∧ 季 ≤ 8」时回头对两只各扫一遍 Bonus 腿。
    /// </summary>
    private static void Scan(
        bool phaseOne,
        CharacterAttributes attrs,
        ItemSlot[] inventory,
        ItemTable table,
        EarringSystemTable earrings,
        ObjectContributionLedger.VirtualObject? target,
        Accumulator stats)
    {
        int firstSeason = -1;
        bool bonusEligible = false;

        for (int i = 0; i < EarringSlotCount; i++)
        {
            ItemSlot? slot = EarringSlot(inventory, i);
            if (slot is null || !TryNormalGate(table, slot, out int code))
            {
                continue;
            }

            if (!earrings.TryGetOption(code, out EarringSystemTable.OptionRow row))
            {
                continue;                                       // map 未登记 ⇒ 原版整件跳过
            }

            int season = FoldSeason(row.Group);
            if (i == 0)
            {
                firstSeason = season;
            }
            else if (season == firstSeason && slot.Durability > 0f)
            {
                bonusEligible = true;
            }

            for (int k = 0; k < OptionByteCount; k++)
            {
                int raw = slot.GetByte(OptionByteOffset + k);
                if (raw == EmptyByte)
                {
                    continue;
                }

                if (!earrings.TryGetExtra(season, raw & TierMask, out int amount))
                {
                    stats.MissingRow++;                         // [CalcEarringItemOption][Normal] 日志支
                    continue;
                }

                ApplyCell(phaseOne, attrs, target, raw >> EffectShift, amount, slot.Level,
                    inventory, stats);
            }
        }

        if (!bonusEligible || firstSeason < 0 || firstSeason > BonusSeasonMax
            || !earrings.TryGetBonusRow(firstSeason, out EarringSystemTable.BonusRow bonus))
        {
            return;
        }

        for (int i = 0; i < EarringSlotCount; i++)
        {
            ItemSlot? slot = EarringSlot(inventory, i);
            if (slot is null || !TryBonusGate(table, slot))
            {
                continue;
            }

            for (int k = 0; k < BonusCellCount; k++)
            {
                int effect = bonus.Indexes[k];
                int tier = bonus.Values[k];
                if (tier == -1)
                {
                    continue;
                }

                if ((uint)tier > BonusTierMax)
                {
                    stats.MissingRow++;                         // [CalcEarringItemOption][Bonus] 日志支
                    continue;
                }

                if (i == 1 && IsFormulaEffect(effect))
                {
                    stats.GuardSkipped++;                       // 第二只不重复吃公式腿
                    continue;
                }

                if (!earrings.TryGetExtra(firstSeason, tier, out int amount))
                {
                    stats.MissingRow++;
                    continue;
                }

                ApplyCell(phaseOne, attrs, target, effect, amount, slot.Level, inventory, stats);
            }
        }
    }

    private static ItemSlot? EarringSlot(ItemSlot[] inventory, int i)
    {
        int index = FirstEarringSlot + i;
        return index < inventory.Length ? inventory[index] : null;
    }

    /// <summary>Normal 腿的门：三个主码判据 + 表项 <c>KindA</c> + <c>ItemGroup == 19</c>。</summary>
    private static bool TryNormalGate(ItemTable table, ItemSlot slot, out int code)
    {
        code = slot.ItemIndex;
        int signed = unchecked((short)code);
        if ((ushort)code > ItemTable.ItemIndexMax || signed < 0 || signed >= EarringIndexExclusive)
        {
            return false;
        }

        return table.Find((ushort)code) is ItemEntry entry
            && entry.KindA <= ItemTable.ItemIndexMax && entry.ItemGroup == EarringItemGroup;
    }

    /// <summary>Bonus 腿的门：只有 <c>(u16)码 ≤ 0x2BFF</c> + <c>KindA</c> + <c>ItemGroup == 19</c>。</summary>
    private static bool TryBonusGate(ItemTable table, ItemSlot slot)
    {
        int code = slot.ItemIndex;
        if ((ushort)code > ItemTable.ItemIndexMax)
        {
            return false;
        }

        return table.Find((ushort)code) is ItemEntry entry
            && entry.KindA <= ItemTable.ItemIndexMax && entry.ItemGroup == EarringItemGroup;
    }

    /// <summary>施加器的一格。<c>target</c> 为 null 时只有 attrs 那几格能落。</summary>
    private static void ApplyCell(
        bool phaseOne,
        CharacterAttributes attrs,
        ObjectContributionLedger.VirtualObject? target,
        int effect,
        int amount,
        int itemLevel,
        ItemSlot[] inventory,
        Accumulator stats)
    {
        // 相位 0：效果 0..4（镜像腿）与效果 24（五维全加腿）原版都直接 return。
        if (!phaseOne && (effect <= 4 || effect == 24))
        {
            stats.GuardSkipped++;
            return;
        }

        // default 格（25）与越界格不需要对象承载点：先判，免得把它们记成 NoTarget。
        if (effect == 25)
        {
            stats.DefaultLog++;
            return;
        }

        if (effect is > 31 or < 0)
        {
            stats.OutOfRange++;
            return;
        }

        if (target is null && !IsAttrsOnlyCell(effect))
        {
            stats.NoTarget++;
            return;
        }

        // 相位 1 的效果 0..4 走显式 compare 链（不进跳表），落点仍是镜像；★ 2↔3 互换。
        if (phaseOne && effect <= 4)
        {
            attrs.Add[effect switch
            {
                0 => CharacterAttributes.StatStrength,
                1 => CharacterAttributes.StatDexterity,
                2 => CharacterAttributes.StatEnergy,
                3 => CharacterAttributes.StatVitality,
                _ => CharacterAttributes.StatLeadership,
            }] += amount;
            stats.Applied++;
            return;
        }

        switch (effect)
        {
            case 5: Add(target, 844, amount); Add(target, 852, amount); break;
            case 6: Add(target, 840, amount); Add(target, 848, amount); break;
            case 7:
                target!.AddPercent(824, amount);
                target.AddPercent(828, amount);
                break;
            case 8: AddPhysical(target, amount); break;
            case 9: Add(target, 924, amount); Add(target, 928, amount); break;
            case 10: Add(target, 932, amount); break;
            case 11: attrs.SessInt168 += amount; break;
            case 12: attrs.SessInt16C += amount; break;
            case 13: attrs.SessInt148 += amount; break;
            case 14: AddFloat(target, 3152, amount); break;
            case 15: AddFloat(target, 3084, amount); break;
            case 16: Add(target, 3088, amount); break;
            case 17: AddFloat(target, 3092, amount); break;
            case 18: Add(target, 3096, amount); break;
            case 19: Add(target, 3064, amount); break;
            case 20: AddFloat(target, 3068, amount); break;
            case 21: AddFloat(target, 3076, amount); break;
            case 22:
                // 左手（装备槽 1）持盾才生效：主码 ∈ [0xC00, 0xDFF]。
                if (!HoldsShield(inventory))
                {
                    stats.GuardSkipped++;
                    return;
                }

                target!.AddPercent(932, amount);
                break;
            case 23:
                AddPhysical(target, amount);
                Add(target, 824, amount);
                Add(target, 828, amount);
                break;
            case 24:
                for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                {
                    attrs.Add[stat] += amount;
                }

                break;
            case 25: stats.DefaultLog++; return;
            case 26: AddPhysical(target, amount); break;
            case 27:
                Add(target, 824, amount);
                Add(target, 828, amount);
                Add(target, 832, amount);
                Add(target, 836, amount);
                break;
            case 28:
            case 29:
            case 30:
            case 31:
                ApplyFormula(effect, amount, itemLevel, target!, stats);
                return;
            default: stats.OutOfRange++; return;
        }

        stats.Applied++;
    }

    /// <summary>
    /// 效果 28..31 = <c>//Earrings</c> 公式族：下标 = 量（先挡 &gt; 399），
    /// 实参 = 耳环物品 Level，结果 <c>cvttsd2si</c> 截断。
    /// </summary>
    private static void ApplyFormula(
        int effect, int amount, int itemLevel,
        ObjectContributionLedger.VirtualObject target, Accumulator stats)
    {
        if ((uint)amount > FormulaTable.MaxIndex)
        {
            stats.GuardSkipped++;
            return;
        }

        if (!FormulaTable.TryGetCurrent(FormulaType, amount, out string format))
        {
            stats.MissingRow++;                                 // [FormulaAlgorithm][GetFormulaInfo] nFormulaType:9
            return;
        }

        int value = (int)FormulaEvaluator.Evaluate(format, [itemLevel], out _, out _);
        switch (effect)
        {
            case 28:
                Add(target, 824, value);
                Add(target, 828, value);
                break;
            case 29: Add(target, 3096, value); break;
            case 30: Add(target, 3088, value); break;
            default:
                AddPhysical(target, value);
                Add(target, 824, value);
                Add(target, 828, value);
                Add(target, 832, value);
                Add(target, 836, value);
                break;
        }

        stats.Applied++;
    }

    /// <summary>盾段判据读的是<b>装备槽 1</b> 的 <c>+6</c>（原版 <c>[[obj+498h]+13Eh]</c>）。</summary>
    private static bool HoldsShield(ItemSlot[] inventory)
    {
        const int leftHandSlot = 1;
        return leftHandSlot < inventory.Length
            && (ushort)(inventory[leftHandSlot].ItemIndex - ShieldIndexMin)
               < ShieldIndexExclusive - ShieldIndexMin;
    }

    /// <summary>SIMD 四槽物理伤害（840/844/848/852，不含 856）。</summary>
    private static void AddPhysical(ObjectContributionLedger.VirtualObject? target, int value)
    {
        for (int offset = 840; offset <= 852; offset += 4)
        {
            Add(target, offset, value);
        }
    }

    private static void Add(ObjectContributionLedger.VirtualObject? target, int offset, int value)
    {
        if (target is not null) { target.AddInt(offset, value); }
    }

    private static void AddFloat(
        ObjectContributionLedger.VirtualObject? target, int offset, int value)
    {
        if (target is not null) { target.AddFloat(offset, value); }
    }

    private sealed class Accumulator
    {
        public int Applied;
        public int MissingRow;
        public int DefaultLog;
        public int OutOfRange;
        public int GuardSkipped;
        public int NoTarget;

        public Stats ToStats() => new(Applied, MissingRow, DefaultLog, OutOfRange, GuardSkipped, NoTarget);
    }
}

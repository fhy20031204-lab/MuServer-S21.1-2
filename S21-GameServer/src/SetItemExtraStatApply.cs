namespace MuServer.GameServer;

/// <summary>
/// 重算 <b>pass #3</b> —— 套装<b>追加</b>属性施加，原版三件套：
/// 驱动 <c>sub_140457FA0</c>（702 B）· 取数腿 <c>sub_140457D30</c>（609 B, 日志串
/// <c>[GetSetItemOptionIndex]</c>）· 施加器 <c>sub_140458260</c>（3,479 B, 跳表
/// <c>jpt_1404583CC</c>）· 档位数件 <c>sub_1404578D0</c>（164 B）· 传说门 <c>sub_140027900</c>（1,921 B）。
///
/// <para><b>与 pass#1 的分工</b>：<see cref="SetItemStatApply"/>（原版 <c>sub_140457B80</c>）读的是
/// 槽 <c>+227</c> 的<b>单值档位</b>并按 <c>Item.xml</c> 的 <c>SetOptionStatType</c>（表项 <c>+480</c>）
/// 加进镜像五维；本 pass 走的是<b>另一张表</b> <see cref="SetItemOptionTable"/>（原版
/// <c>off_1444D7420</c> = <c>CSetItemOption</c> 静态单例，记录数组从对象 <c>+8</c> 起、<b>1000 条 × 324 B</b>），
/// 按「穿了几件」的档位加值、集齐后加 <c>Full*</c>、传说套再加 <c>Legendary_Full*</c>。
/// 两者可同时命中同一件装备，互不排斥。</para>
///
/// <para><b>记录布局</b>（一手取数指令定死，见
/// <c>docs/evidence/gs-r172-bossbattle-20261102/run-notes.md</c> §13.2 与同目录 <c>r185_setextra.txt</c>）：</para>
/// <list type="table">
/// <item><term>+8</term><description>自校验的套装编号（= <c>Index</c>），未装载 = −1；本仓用
/// <see cref="SetItemOptionTable.TryGet"/> 的「行存在」代替该 dword</description></item>
/// <item><term>+76 + 16·k</term><description>6 档、每档<b>两对</b> <c>(选项, 量)</c> = <c>+76/+80</c> 与
/// <c>+84/+88</c> ⇒ <see cref="SetItemOptionTable.Row.Slots"/></description></item>
/// <item><term>+172 + 8·i</term><description>10 对 <c>Full*</c> ⇒ <see cref="SetItemOptionTable.Row.Full"/></description></item>
/// <item><term>+252 + 8·j</term><description>10 对 <c>Legendary_Full*</c> ⇒
/// <see cref="SetItemOptionTable.Row.Legendary"/></description></item>
/// </list>
///
/// <para><b>取数腿的门序</b>（<c>sub_140457D30</c> 逐门，偏移 = 312 B 槽内）：</para>
/// <list type="number">
/// <item>主码 <c>+6</c> &gt; <c>0x2BFF</c> ⇒ 跳过；</item>
/// <item><c>sub_14048C020(槽) == 1</c> ⇒ 跳过 —— 本仓 <see cref="ItemDurability.ExclorSetItemPacked"/>；</item>
/// <item>表项已装载 <b>且</b> <c>ItemGroup == 25</c>（五角星件）⇒ 跳过；</item>
/// <item>主码 ∈ <c>[6649, 6652]</c> ⇒ 跳过（与 pass#1 同一组四件排除）；</item>
/// <item>槽 <c>+226 &amp; 0x33 == 0</c> ⇒ 跳过；</item>
/// <item>槽 <c>+228 == 0</c> ⇒ 跳过（<see cref="InventoryLedger.EquipmentOccupiedFlagOffset"/>；pass#1 没有这一门）；</item>
/// <item><see cref="ItemSetTypeTable"/> 未登记该主码 ⇒ 跳过；</item>
/// <item>套装编号 <b>&lt; 1</b> ⇒ 作废；编号走 <c>0x20</c> 那条支时原版只打
/// <c>Number == (0x20 - 1) Invalid</c> 日志并整槽作废。</item>
/// </list>
///
/// <para><b>编号怎么选</b>（<c>cl = 槽+226</c>）：<c>dl = cl &amp; 0x30</c>；
/// <c>dl ∈ {0x10, 0x20}</c> 时保留 <c>dl</c>（<c>0x10 ⇒ ItemSetType +12 /*OptionIndex2*/</c>、
/// <c>0x20 ⇒ 日志作废</c>），否则 <c>cl &amp;= 3</c> 再取 <c>ItemSetType +4/+8/+12</c> 的第
/// <c>cl−1</c> 项。<c>cl &amp; 3 == 0</c> ⇒ 作废。</para>
///
/// <para><b>传说套占位门</b>（同一腿，<b>最容易写反</b>）：套装编号 ≥ 1000 或
/// <see cref="LegendaryItemTable"/> 没登记该编号 ⇒ <b>正常计数</b>；登记了则扫该行的
/// <c>Type0..3</c>（= <see cref="LegendaryItemTable.SetRow.CodeCounts"/> 的键）找当前件码 ——
/// <b>找到 ⇒ 这一件不计入普通档位数</b>。语义 = 「已被传说套登记占用的件，不走普通档位腿」。</para>
///
/// <para><b>档位数件</b> <c>sub_1404578D0(index)</c> = 6 档里「至少一对的<b>选项</b>非 −1」的档数
/// （最多 6）。入口条件 = <c>件数 − 1 == 已定义档数</c> —— ★ <b>不能改成 <c>&gt;=</c></b>：
/// 数据里定义了 2 档的套，穿 3 件先加第 1、2 档再补 Full；穿 2 件只加第 1 档。</para>
///
/// <para><b>传说腿条件</b> <c>sub_140027900(编号, 槽0, 槽1)</c>（等价物见
/// <see cref="LegendaryGate"/>）：两槽各自「主码 ≤ <c>0x2BFF</c> ∧ <c>+228 == 1</c> ∧
/// <c>sub_140379080</c>」且件码在该编号的 <c>Type0..3</c> 里；再按
/// 「该行只登记了<b>一个</b>件码 ⇒ 或」/「多个 ⇒ 与」判；登记计数 = 2 的件码另走
/// 「两槽同码」支。</para>
///
/// <para><b>施加器 <c>sub_140458260</c> 的两相位</b>（<c>a5</c> = 相位旗，与原版一字不差）：</para>
/// <code>
/// a5 != 0（相位 1）：选项 ≤ 4 → 放行；选项 == 24 → 放行；其余 return。
/// a5 == 0（相位 0）：选项 ≤ 4 或 == 24 → return；其余放行。
/// </code>
/// <para>⇒ 两相位<b>互斥</b>：相位 1 只写镜像五维（<c>+0x118..0x128</c>），相位 0 写其余全部落点，
/// 唯一例外是公式族 127/128/129/130 在相位 0 也写 <c>+0x118..</c>（原版如此，照抄）。</para>
///
/// <para><b>量从哪来</b>：普通格用记录的<b>量</b>列；公式族（选项 120..148）改用</para>
/// <code>
/// 选项 ∈ [120, 148] ∧ 量 ≤ 399 ⇒ Σ over 12 槽 (逐槽等级 != 0xFF) of Formula(type 4, 行 = 量, 实参 = 该槽等级)
/// 选项 ∈ [137, 140]          ⇒ Formula(type 4, 行 = 选项, 实参 = 0)      ← 这两条互斥，137..140 不走求和支
/// </code>
/// <para>★ 这里「行 = <b>量</b>」不是笔误：<c>SetItemOption.xml</c> 的 <c>Value</c> 列在公式族里存的是
/// 公式行号（一手伪码 <c>dword_148AAF2B0[10 * n0x18F + 16000]</c>，<c>n0x18F</c> = 量）。</para>
///
/// <para><b>落点全案</b>（<c>p[i]</c> = 对象字节 <c>4·i</c>；<b>逐格来自伪码而非摘要</b>，
/// 摘要里 137..140 的「除以 25」是误记，机器码与伪码都是 <b>/100</b>）：</para>
/// <code>
/// 0→+0x118 1→+0x11C 2→+0x124 3→+0x120 4/24→+0x128(+四维同加) 5→844,852 6→840,848
/// 7→(824,828)百分比 8/26→840..852 9→920百分比 10/36→932 11→360 12→364 13→328
/// 14→f32@3152 15→f32@3084 16→3088 17→f32@3092 18→3096 19→3064 20→f32@3068
/// 21→f32@3076 22→3376 23→(840..852 四格)百分比，门 = 槽0/槽1 的双手旗 25→5080
/// 27→824,828 28→5084 29→5088 30→5092 31→f32@3072 32→5096 33→824..836
/// 34→5200 35→5204
/// 120→840..852(公式) 121→824,828 122→5080 123→3096 124→3088 125→360 126/134/135→3064
/// 127→+0x118 128→+0x11C 129→+0x124 130→+0x128+四维 131→824..836 132→3264
/// 133/143→956,960 137/138/139→f32@5552/5556/5560(÷100) 140→5640(÷100) 141→空支
/// 142→5200 144→952 145→5724 146→5728 147→5564,5568,5572 148→5540
/// 243/244→840..852 各 += ([232]|[236])/量 245→932 += [236]/量 246→932 += [240]/量
/// 247→824,828 += [244]/量 248/254→byte@1106 249→byte@1109 250/253→byte@1108
/// 251→byte@1105 252→byte@1107 default→日志 Option Unk index:%d
/// </code>
///
/// <para><b>实装边界（诚实登记，勿当等价）</b>：① 选项 <c>243..247</c> 的<b>被除数</b>取
/// <see cref="ObjectContributionLedger.VirtualObject.GetInt"/> 的现值（<c>+232/+236/+240/+244</c>），
/// 原版读的是对象同一批偏移 ⇒ 同形；② 选项 <c>248..254</c> 是<b>字节加</b>，
/// 已走贡献账本的字节通道（自然截断，重复重算不复利）；权威包1,000行里这七格出现0次。
/// ③ <c>obj+1881</c> 已按原生两相位入口清零、Full腿置1（读者未定名）；
/// 驱动尾部 <c>sub_140250260</c> 依赖 <c>obj+0x1498</c>，调用仍未接。</para>
///
/// <para><b>证据</b>：<c>docs/evidence/gs-r172-bossbattle-20261102/run-notes.md</c> §十三（13.1~13.7）、
/// 同目录 <c>r185_setextra.txt</c>（四函数全文反汇编 + 名字表）；
/// 真件普查（1,000 行）见 §13.6：六档腿用 0..22/26..30/33 + 公式族 120,121,123,124,126..129,131，
/// Full 腿 0..23/25..27/31/34..36 + 122,125,130,132,134,141，Legendary 腿 137..148。</para>
internal static class SetItemExtraStatApply
{
    /// <summary>装备固定环（原版 <c>[obj+0x498] + 312·i</c>，i = 0..11）。</summary>
    internal const int EquipmentRing = InventoryLedger.EquipmentSlotCount;

    /// <summary>套装编号上界（原版 <c>(u32)编号 &gt;= 0x3E8</c> 即判「未装载」）。</summary>
    internal const int MaxSetIndex = SetItemOptionTable.MaxRows;

    /// <summary>档位数（记录的 <c>+76 + 16·k</c>，k = 0..5）。</summary>
    internal const int TierCount = 6;

    /// <summary><c>Full*</c> / <c>Legendary_Full*</c> 各 10 对。</summary>
    internal const int FullPairCount = 10;

    /// <summary>逐槽等级缓冲长度（原版 <c>v24/v25 = -1</c> 清成 12 个 <c>0xFF</c>）。</summary>
    internal const int CollectBufferLength = 12;

    /// <summary>逐槽等级缓冲的空槽哨兵。</summary>
    internal const byte EmptyLevel = 0xFF;

    /// <summary>312 B 槽内「双手」旗（<c>+12</c>，权威布局表定名 <c>TwoHand</c>）。</summary>
    internal const int TwoHandColumn = 12;

    /// <summary>槽内等级（<c>+8</c>，逐槽等级缓冲取它的低字节）。</summary>
    internal const int LevelColumn = 8;

    /// <summary>公式族用的 <c>Formula.txt</c> 节号（一手：<c>sub_140309360(table, 4, …)</c>）。</summary>
    public const int FormulaType = 4;

    /// <summary>公式族选项下界（<c>n4 − 120 ≤ 0x1C</c> ⇒ 120..148）。</summary>
    internal const int FormulaOptionMin = 120;

    /// <summary>公式族选项上界。</summary>
    internal const int FormulaOptionMax = 148;

    /// <summary>公式行号上界（一手：量 &gt; 0x18F ⇒ 整支不求值）。</summary>
    internal const int FormulaIndexMax = 399;

    /// <summary>
    /// 原版 <c>*(obj+759h) = 1881</c> 的「集齐旗」：入口清零，Full 腿命中置 1。
    /// 一手 = <c>0x140457FCC: mov byte ptr [rdx+759h], 0</c> 与 <c>0x140458206</c> 前后的
    /// <c>mov byte ptr [r15+759h], 1</c>。★ 该字节的<b>读者仍未定名</b> ⇒ 本仓只按原版写、不消费。
    /// </summary>
    internal const int FullSetAppliedFlag = 1881;

    internal readonly record struct Collected(int SetIndex, int Count);

    internal readonly record struct Stats(
        int Sets, int Applied, int InvalidNumber, int FormulaMissing, int DefaultLog);

    private static readonly object PhaseOneKey = new();
    private static readonly object PhaseTwoKey = new();

    /// <summary>相位 1（原版 <c>a3 = 1</c> 那一轮；只放行选项 0..4 与 24）。</summary>
    public static Stats ApplyFirstPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go) =>
        Run(phaseOne: true, attrs, inventory, table, go, PhaseOneKey);

    /// <summary>相位 0（原版 <c>a3 = 0</c> 那一轮）。★ 位次在 <see cref="HarmonyStatApply"/>（#4）之前。</summary>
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

        var counters = new Accumulator();
        List<Collected> sets = Collect(inventory, table, ItemSetTypeTable.Current,
            LegendaryItemTable.Current, out byte[] levels, ref counters);
        counters.Sets = sets.Count;
        // 原版 <c>sub_140457FA0</c> 入口先写 <c>*(obj+759h) = 0</c>，「集齐」腿跑过才置 1 —— 两相位各写一次。
        if (go is not null)
        {
            GameObjectStorage.TrySetU8(go, FullSetAppliedFlag, 0);
        }

        if (go is null)
        {
            ApplyAll(phaseOne, attrs, inventory, sets, levels, target: null, go: null, ref counters);
            return counters.ToStats();
        }

        // Empty collections must still commit: remove this phase's previous
        // object contributions when the final set item has been unequipped.
        ObjectContributionLedger.ApplyOrdered(go, ledgerKey,
            target => ApplyAll(phaseOne, attrs, inventory, sets, levels, target, go, ref counters));
        return counters.ToStats();
    }

    // ==================== 取数腿 sub_140457D30 ====================

    /// <summary>
    /// 取数腿等价物 —— 12 槽逐门，按<b>套装编号</b>聚合件数（原版 <c>std::map&lt;编号, 计数&gt;</c>，
    /// 本仓用字典 + <b>升序遍历</b>还原同一加法次序）。<paramref name="levels"/> 是<b>全局</b>逐槽
    /// 等级缓冲（原版只写在「计入」那条支上 ⇒ 被传说套占用的槽保持 <c>0xFF</c>）。
    /// </summary>
    internal static List<Collected> Collect(
        ItemSlot[] inventory,
        ItemTable table,
        ItemSetTypeTable setTypes,
        LegendaryItemTable legendary,
        out byte[] levels,
        ref Accumulator counters)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(setTypes);

        levels = new byte[CollectBufferLength];
        Array.Fill(levels, EmptyLevel);
        var counts = new Dictionary<int, int>();
        int firstPairSet = -1;
        int secondPairSet = -1;
        int ring = Math.Min(EquipmentRing, inventory.Length);
        for (int i = 0; i < ring; i++)
        {
            ItemSlot slot = inventory[i];
            int code = slot.ItemIndex;
            if (!IsSetOptionCandidate(slot, table, code))
            {
                continue;
            }

            if (!TrySetIndex(slot, setTypes, code, out int setIndex, ref counters))
            {
                continue;
            }

            // ★ 反汇编 0x140457E5D..0x140457EB5 的两道去重门（摘要里没有）：
            //   槽 0/1 与槽 10/11 各自成对 —— 同编号 **且** 两槽同件码 ⇒ 只算一件。
            if (i <= 1 || i is 10 or 11)
            {
                bool firstPair = i <= 1;
                int marker = firstPair ? firstPairSet : secondPairSet;
                if (marker < 0)
                {
                    if (firstPair)
                    {
                        firstPairSet = setIndex;
                    }
                    else
                    {
                        secondPairSet = setIndex;
                    }
                }
                else if (marker == setIndex && PairCodesEqual(inventory, firstPair))
                {
                    continue;
                }
            }

            // 传说套占位门：登记了该编号 ⇒ 扫 Type0..3，命中当前件码则这一件不计入普通档位。
            if (setIndex < MaxSetIndex && legendary is not null
                && legendary.TryGetSet(setIndex, out LegendaryItemTable.SetRow row)
                && row.OptionId < MaxSetIndex
                && row.CodeCounts.ContainsKey(code))
            {
                continue;
            }

            counts[setIndex] = counts.TryGetValue(setIndex, out int count) ? count + 1 : 1;
            if (i < levels.Length)
            {
                levels[i] = slot.GetByte(LevelColumn);
            }
        }

        var result = new List<Collected>(counts.Count);
        foreach (int setIndex in counts.Keys.OrderBy(key => key))
        {
            result.Add(new Collected(setIndex, counts[setIndex]));
        }

        return result;
    }

    /// <summary>
    /// 单槽「是不是本 pass 的候选件」—— 原版 <c>sub_140379080</c> 的门集<b>加</b>取数腿的
    /// <c>+228</c> 那道门。<paramref name="code"/> 由调用方传入是为了让
    /// <see cref="LegendaryGate"/> 复用同一判据。
    /// </summary>
    internal static bool IsSetOptionCandidate(ItemSlot slot, ItemTable table, int code)
    {
        if ((ushort)code > ItemTable.ItemIndexMax)
        {
            return false;
        }

        if (table.Find((ushort)code) is not ItemEntry entry)
        {
            // 表项未装载 ⇒ 原版第 3 道门的第一半为假、整条门不触发 ⇒ 继续走后面的门。
            entry = default;
        }
        else
        {
            if (ItemDurability.ExclorSetItemPacked(slot, entry, code))
            {
                return false;
            }

            if (entry.ItemGroup == ItemTable.PentagramItemGroup)
            {
                return false;                               // ItemGroup 25（五角星件）是排除式
            }
        }

        if ((ushort)(code - 6649) <= 3)
        {
            return false;                                   // 6649..6652 四件排除
        }

        if ((slot.Flag226 & 0x33) == 0)
        {
            return false;
        }

        if (slot.GetByte(InventoryLedger.EquipmentOccupiedFlagOffset) == 0)
        {
            return false;                                   // ★ 取数腿独有的一道门（pass#1 没有）
        }

        return true;
    }

    /// <summary>
    /// 去重门里的「两槽同件码」比较（原版 <c>[rcx+6]</c> vs <c>[rcx+13Eh]</c> 与
    /// <c>[rcx+0C36h]</c> vs <c>[rcx+0D6Eh]</c>）。
    /// </summary>
    private static bool PairCodesEqual(ItemSlot[] inventory, bool firstPair)
    {
        int low = firstPair ? 0 : 10;
        int high = firstPair ? 1 : 11;
        return high < inventory.Length && inventory[low].ItemIndex == inventory[high].ItemIndex;
    }

    /// <summary>套装编号选择（<c>cl = +226</c>；<c>dl = cl &amp; 0x30</c> 的两支见类注释）。</summary>
    private static bool TrySetIndex(
        ItemSlot slot, ItemSetTypeTable setTypes, int code, out int setIndex, ref Accumulator counters)
    {
        setIndex = -1;
        int flag = slot.Flag226;
        int pair = flag & 0x30;
        if (pair is 0x10 or 0x20)
        {
            if (pair == 0x20)
            {
                counters.InvalidNumber++;                   // [GetSetItemOptionIndex] Number == (0x20 - 1) Invalid
                return false;
            }

            if (!setTypes.TryGet(code, out _, out _, out int option2))
            {
                return false;
            }

            setIndex = option2;
        }
        else
        {
            int selector = flag & 3;
            if ((uint)(selector - 1) > 2)
            {
                return false;
            }

            if (!setTypes.TryGet(code, out int option0, out int option1, out int option2))
            {
                return false;
            }

            setIndex = selector switch { 1 => option0, 2 => option1, _ => option2 };
        }

        return setIndex >= 1;                               // 一手：edx < 1 作废
    }

    /// <summary>档位数件 <c>sub_1404578D0</c> —— 「该行定义了几档」（每档两对里任一选项非 −1 即算）。</summary>
    internal static int DefinedTiers(SetItemOptionTable.Row row)
    {
        int defined = 0;
        for (int tier = 0; tier < TierCount && tier * 2 + 1 < row.Slots.Length; tier++)
        {
            if (row.Slots[tier * 2].Option != -1 || row.Slots[tier * 2 + 1].Option != -1)
            {
                defined++;
            }
        }

        return defined;
    }

    /// <summary>
    /// 传说腿条件 <c>sub_140027900(编号, 槽0, 槽1)</c>。
    /// <para>槽「有效」= 主码 ≤ <c>0x2BFF</c> ∧ 槽 <c>+228 == 1</c> ∧
    /// <see cref="IsSetOptionCandidate"/>；件码须在该编号的 <c>Type0..3</c> 里。
    /// 行内只登记一个件码（<c>std::map</c> 长度 == 1）⇒ <b>或</b>；否则 <b>与</b>。
    /// 件码在行内出现两次（计数 == 2）时走「两槽同码」支 —— 原版如此。</para>
    /// </summary>
    internal static bool LegendaryGate(
        int setIndex, ItemSlot? slot0, ItemSlot? slot1, ItemTable table, LegendaryItemTable legendary)
    {
        if ((uint)setIndex >= MaxSetIndex || legendary is null
            || !legendary.TryGetSet(setIndex, out LegendaryItemTable.SetRow row)
            || row.OptionId >= MaxSetIndex)
        {
            return false;
        }

        bool valid0 = IsLegendarySlot(slot0, table, out int code0);
        bool valid1 = IsLegendarySlot(slot1, table, out int code1);
        if (!valid0 && !valid1)
        {
            return false;
        }

        int times0 = 0, times1 = 0;
        bool counted0 = false, counted1 = false;
        if (valid0)
        {
            counted0 = row.CodeCounts.TryGetValue(code0, out times0);
        }

        if (valid1)
        {
            counted1 = row.CodeCounts.TryGetValue(code1, out times1);
        }

        if (!counted0 || times0 != 2)
        {
            if (counted1 && times1 == 2)
            {
                return counted0 && code0 == code1;
            }

            if (row.CodeCounts.Count == 1)
            {
                if (counted0)
                {
                    return true;
                }
            }
            else if (!counted0)
            {
                return false;
            }

            return counted1;
        }

        return counted1 && code0 == code1;
    }

    private static bool IsLegendarySlot(ItemSlot? slot, ItemTable table, out int code)
    {
        code = 0;
        if (slot is not { } found)
        {
            return false;
        }

        code = found.ItemIndex;
        return (ushort)code <= ItemTable.ItemIndexMax
            && found.GetByte(InventoryLedger.EquipmentOccupiedFlagOffset) == 1
            && IsSetOptionCandidate(found, table, code);
    }

    // ==================== 驱动 sub_140457FA0 ====================

    private static void ApplyAll(
        bool phaseOne,
        CharacterAttributes attrs,
        ItemSlot[] inventory,
        List<Collected> sets,
        byte[] levels,
        ObjectContributionLedger.VirtualObject? target,
        GameObject? go,
        ref Accumulator counters)
    {
        SetItemOptionTable options = SetItemOptionTable.Current;
        foreach (Collected collected in sets)
        {
            if (!options.TryGet(collected.SetIndex, out SetItemOptionTable.Row row))
            {
                continue;                                   // 原版 +8 自校验位 == 编号 这道门
            }

            int tiers = collected.Count - 1;
            for (int tier = 0; tier < tiers && tier < TierCount; tier++)
            {
                ApplyPair(phaseOne, attrs, inventory, target, row.Slots[tier * 2], levels, ref counters);
                ApplyPair(phaseOne, attrs, inventory, target, row.Slots[tier * 2 + 1], levels, ref counters);
            }

            if (tiers != DefinedTiers(row))
            {
                continue;
            }

            for (int i = 0; i < FullPairCount && i < row.Full.Length; i++)
            {
                ApplyPair(phaseOne, attrs, inventory, target, row.Full[i], levels, ref counters);
            }

            // 原版：进了 Full 腿就置 <c>*(obj+759h) = 1</c>（传说腿在它之后，不受这支控制）。
            if (go is not null)
            {
                GameObjectStorage.TrySetU8(go, FullSetAppliedFlag, 1);
            }
            ItemSlot? slot0 = inventory.Length > 0 ? inventory[0] : null;
            ItemSlot? slot1 = inventory.Length > 1 ? inventory[1] : null;
            if (!LegendaryGate(collected.SetIndex, slot0, slot1, ItemTable.Current, LegendaryItemTable.Current))
            {
                continue;
            }

            for (int i = 0; i < FullPairCount && i < row.Legendary.Length; i++)
            {
                ApplyPair(phaseOne, attrs, inventory, target, row.Legendary[i], levels, ref counters);
            }
        }
    }

    private static void ApplyPair(
        bool phaseOne,
        CharacterAttributes attrs,
        ItemSlot[] inventory,
        ObjectContributionLedger.VirtualObject? target,
        SetItemOptionTable.Pair pair,
        byte[] levels,
        ref Accumulator counters)
    {
        if (pair.Option == -1)
        {
            return;                                         // 原版：选项 == −1 ⇒ 不调施加器
        }

        if (ApplyCell(phaseOne, attrs, inventory, target, pair.Option, pair.Value, levels, ref counters))
        {
            counters.Applied++;
        }
    }

    /// <summary>
    /// 施加器 <c>sub_140458260</c> 的一格。返回是否命中一个真实落点（只用于计数）。
    /// ★ 相位门在<b>跳表之前</b>、不分格：见类注释的两行 <c>code</c> 块。
    /// </summary>
    internal static bool ApplyCell(
        bool phaseOne,
        CharacterAttributes attrs,
        ItemSlot[] inventory,
        ObjectContributionLedger.VirtualObject? target,
        int option,
        int value,
        byte[] levels,
        ref Accumulator counters)
    {
        // ---- 相位门（原版在跳表之前就 return，两相位互斥） ----
        if (phaseOne)
        {
            if (option > 4 && option != 24)
            {
                return false;
            }
        }
        else if (option <= 4 || option == 24)
        {
            return false;
        }

        // ---- 量：公式族替换 value ----
        int amount = value;
        if (option is >= 137 and <= 140)
        {
            amount = EvalRow(option, 0, ref counters);
        }
        else if (option is >= FormulaOptionMin and <= FormulaOptionMax)
        {
            amount = SumOverSlots(value, levels, ref counters);
        }

        int raw = value;
        switch (option)
        {
            case 0: return Mirror(attrs, 0, raw);
            case 1: return Mirror(attrs, 1, raw);
            case 2: return Mirror(attrs, 3, raw);           // ★ 2↔3 互换（与 pass#1 同族）
            case 3: return Mirror(attrs, 2, raw);
            case 4:
            case 24:
                for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                {
                    attrs.Add[stat] += raw;
                }

                return true;

            case 5:
                AddTo(target, 844, raw);
                AddTo(target, 852, raw);
                return true;
            case 6:
                AddTo(target, 840, raw);
                AddTo(target, 848, raw);
                return true;
            case 7:
                AddPercent(target, 824, raw);
                AddPercent(target, 828, raw);
                return true;
            case 8:
            case 26:
                for (int offset = 840; offset <= 852; offset += 4)
                {
                    AddTo(target, offset, raw);
                }

                return true;
            case 9: AddPercent(target, 920, raw); return true;
            case 10:
            case 36: AddTo(target, 932, raw); return true;
            case 11: AddDirect(attrs, 360, raw); return true;
            case 12: AddDirect(attrs, 364, raw); return true;
            case 13: AddDirect(attrs, 328, raw); return true;
            case 14: AddFloatTo(target, 3152, raw); return true;
            case 15: AddFloatTo(target, 3084, raw); return true;
            case 16: AddTo(target, 3088, raw); return true;
            case 17: AddFloatTo(target, 3092, raw); return true;
            case 18: AddTo(target, 3096, raw); return true;
            case 19: AddTo(target, 3064, raw); return true;
            case 20: AddFloatTo(target, 3068, raw); return true;
            case 21: AddFloatTo(target, 3076, raw); return true;
            case 22: AddTo(target, 3376, raw); return true;
            case 23: return ApplyTwoHandPercent(attrs, inventory, target, raw);
            case 25: AddTo(target, 5080, raw); return true;
            case 27:
                AddTo(target, 824, raw);
                AddTo(target, 828, raw);
                return true;
            case 28: AddTo(target, 5084, raw); return true;
            case 29: AddTo(target, 5088, raw); return true;
            case 30: AddTo(target, 5092, raw); return true;
            case 31: AddFloatTo(target, 3072, raw); return true;
            case 32: AddTo(target, 5096, raw); return true;
            case 33:
                for (int offset = 824; offset <= 836; offset += 4)
                {
                    AddTo(target, offset, raw);
                }

                return true;
            case 34: AddTo(target, 5200, raw); return true;
            case 35: AddTo(target, 5204, raw); return true;

            case 120:
                for (int offset = 840; offset <= 852; offset += 4)
                {
                    AddTo(target, offset, amount);
                }

                return true;
            case 121:
                AddTo(target, 824, amount);
                AddTo(target, 828, amount);
                return true;
            case 122: AddTo(target, 5080, amount); return true;
            case 123: AddTo(target, 3096, amount); return true;
            case 124: AddTo(target, 3088, amount); return true;
            case 125: AddDirect(attrs, 360, amount); return true;
            case 126:
            case 134:
            case 135: AddTo(target, 3064, amount); return true;
            case 127: return Mirror(attrs, 0, amount);
            case 128: return Mirror(attrs, 1, amount);
            case 129: return Mirror(attrs, 3, amount);
            case 130:
                for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                {
                    attrs.Add[stat] += amount;
                }

                return true;

            case 131:
                for (int offset = 824; offset <= 836; offset += 4)
                {
                    AddTo(target, offset, amount);
                }

                return true;
            case 132: AddTo(target, 3264, amount); return true;
            case 133:
            case 143:
                AddTo(target, 956, amount);
                AddTo(target, 960, amount);
                return true;
            case 137: AddFloatTo(target, 5552, amount / 100); return true;
            case 138: AddFloatTo(target, 5556, amount / 100); return true;
            case 139: AddFloatTo(target, 5560, amount / 100); return true;
            case 140: AddTo(target, 5640, amount / 100); return true;
            case 141: return false;                         // 原版空支（return）
            case 142: AddTo(target, 5200, amount); return true;
            case 144: AddTo(target, 952, amount); return true;
            case 145: AddTo(target, 5724, amount); return true;
            case 146: AddTo(target, 5728, amount); return true;
            case 147:
                AddTo(target, 5564, amount);
                AddTo(target, 5568, amount);
                AddTo(target, 5572, amount);
                return true;
            case 148: AddTo(target, 5540, amount); return true;

            case 243:
            case 244:
                {
                    if (raw == 0)
                    {
                        counters.DefaultLog++;              // 原版空支（自赋值）
                        return false;
                    }

                    int source = target?.GetInt(option == 243 ? 232 : 236) ?? 0;
                    for (int offset = 840; offset <= 852; offset += 4)
                    {
                        AddTo(target, offset, source / raw);
                    }

                    return true;
                }

            case 245:
            case 246:
                {
                    if (raw == 0)
                    {
                        counters.DefaultLog++;
                        return false;
                    }

                    int source = target?.GetInt(option == 245 ? 236 : 240) ?? 0;
                    AddTo(target, 932, source / raw);
                    return true;
                }

            case 247:
                {
                    if (raw == 0)
                    {
                        counters.DefaultLog++;
                        return false;
                    }

                    int source = target?.GetInt(244) ?? 0;
                    AddTo(target, 824, source / raw);
                    AddTo(target, 828, source / raw);
                    return true;
                }

            case 248:
            case 254:
                AddByte(target, 1106, raw);                  // 0x452
                return true;
            case 249:
                AddByte(target, 1109, raw);                  // 0x455
                return true;
            case 250:
            case 253:
                AddByte(target, 1108, raw);                  // 0x454
                return true;
            case 251:
                AddByte(target, 1105, raw);                  // 0x451
                return true;
            case 252:
                AddByte(target, 1107, raw);                  // 0x453
                return true;

            default:
                counters.DefaultLog++;                      // [SetItemOption][InsertOption] Option Unk index:%d
                return false;
        }
    }

    // ==================== 公式族 ====================

    /// <summary>
    /// 公式求和支 —— <c>Σ over 12 槽 (等级 != 0xFF) of Formula(type 4, 行 = value, 实参 = 该槽等级)</c>。
    /// 先挡「量 &gt; 399」（原版 <c>n0x18F &gt; 0x18F ⇒ 整支不求值，返回 0</c>）。
    /// </summary>
    private static int SumOverSlots(int rowIndex, byte[] levels, ref Accumulator counters)
    {
        if ((uint)rowIndex > FormulaIndexMax)
        {
            return 0;
        }

        if (!FormulaTable.TryGetCurrent(FormulaType, rowIndex, out string format))
        {
            counters.FormulaMissing++;                      // [FormulaAlgorithm][GetFormulaInfo] nFormulaIndex == -1
            return 0;
        }

        int sum = 0;
        for (int i = 0; i < CollectBufferLength && i < levels.Length; i++)
        {
            if (levels[i] == EmptyLevel)
            {
                continue;
            }

            sum += (int)FormulaEvaluator.Evaluate(format, [levels[i]], out _, out _);
        }

        return sum;
    }

    /// <summary>单行求值（<c>sub_140309360(table, 4, 行, 0)</c>）—— 137..140 那四格。</summary>
    private static int EvalRow(int rowIndex, double argument, ref Accumulator counters)
    {
        if (!FormulaTable.TryGetCurrent(FormulaType, rowIndex, out string format))
        {
            counters.FormulaMissing++;
            return 0;
        }

        return (int)FormulaEvaluator.Evaluate(format, [argument], out _, out _);
    }

    // ==================== 落点小工具 ====================

    private static bool Mirror(CharacterAttributes attrs, int stat, int value)
    {
        attrs.Add[stat] += value;
        return true;
    }

    /// <summary>选项 23：槽 0 / 槽 1 任一「合法且双手」才给 840..852 四格做百分比。</summary>
    private static bool ApplyTwoHandPercent(
        CharacterAttributes attrs, ItemSlot[] inventory,
        ObjectContributionLedger.VirtualObject? target, int percent)
    {
        _ = attrs;
        bool holds = (inventory.Length > 0 && IsTwoHandItem(inventory[0]))
            || (inventory.Length > 1 && IsTwoHandItem(inventory[1]));
        if (!holds)
        {
            return false;
        }

        for (int offset = 840; offset <= 852; offset += 4)
        {
            AddPercent(target, offset, percent);
        }

        return true;
    }

    private static bool IsTwoHandItem(ItemSlot slot) =>
        (ushort)slot.ItemIndex <= ItemTable.ItemIndexMax && slot.GetByte(TwoHandColumn) != 0;

    /// <summary>328/360/364 三槽即时写 <see cref="CharacterAttributes"/>（每轮被派生重算覆写 ⇒ 必须追加）。</summary>
    private static void AddDirect(CharacterAttributes attrs, int offset, int value)
    {
        switch (offset)
        {
            case 328: attrs.SessInt148 += value; break;
            case 360: attrs.SessInt168 += value; break;
            case 364: attrs.SessInt16C += value; break;
        }
    }

    private static void AddTo(ObjectContributionLedger.VirtualObject? target, int offset, int value)
    {
        target?.AddInt(offset, value);
    }

    private static void AddPercent(ObjectContributionLedger.VirtualObject? target, int offset, int percent)
    {
        target?.AddPercent(offset, percent);
    }

    private static void AddFloatTo(ObjectContributionLedger.VirtualObject? target, int offset, int value)
    {
        target?.AddFloat(offset, value);
    }

    /// <summary>字节加格（选项 248..254，落点 1105..1109）—— 走账本的字节通道。</summary>
    private static void AddByte(ObjectContributionLedger.VirtualObject? target, int offset, int value)
    {
        target?.AddByte(offset, unchecked((byte)value));
    }

    internal sealed class Accumulator
    {
        public int Sets;
        public int Applied;
        public int InvalidNumber;
        public int FormulaMissing;
        public int DefaultLog;

        public Stats ToStats() =>
            new(Sets, Applied, InvalidNumber, FormulaMissing, DefaultLog);
    }
}

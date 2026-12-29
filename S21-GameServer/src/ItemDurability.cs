using System.Buffers.Binary;

namespace MuServer.GameServer;

/// <summary>
/// ★ 耐久上限 X（原版 <c>sub_14038F810</c>）+ 槽派生 + 消费缩放 ——
/// <b>GetFormula* 实装刀的硬门槛</b>（总账 §七十七）。
///
/// <para><b>取证</b>：2026-09-23 第六十六轮，IDA MCP 伪码 + 逐指令反汇编双源。
/// 探针 <c>.ida-mcp/_probe_round66_durcap.py</c> / <c>_probe_round66_getformula.py</c> /
/// <c>_probe_round66_callsite.py</c>；产物 <c>.ida-mcp/_decomp_14038F810.c</c> ·
/// <c>_dis_14038F810.txt</c> · <c>_dis_140039A30.txt</c> · <c>_dis_140039C20.txt</c>。</para>
///
/// <para><b>调用约定</b>（<c>sub_14037A450</c> 两调模式，逐指令）：</para>
/// <code>
/// // 窄参探测「有无耐久」—— 余参全 0；返回 0 ⇒ X = 0.0f（不再第二调）
/// probe = sub_14038F810(表项, code, level=0, a4=0, a5=0, a6=0, a7=0);
/// // 全参 —— level=槽+8 · a5=槽+226 · a4=bpl≡0 · a6=槽+255 · a7=槽+276 三词
/// X     = (float)sub_14038F810(表项, code, level, a4, a5, a6, a7);
/// 槽+40 = X;
/// 槽+204/208/212/216 = 0.5X / 0.4X / 0.3X / 0.2X;
/// 槽+220 = 分段系数(槽+36 耐久, X);   // 见 Coefficient()
/// </code>
///
/// <para><b>第六十七轮接线</b>：socket 词 = 槽 <c>+276</c> 三 u16（<c>r12=rbx+114h</c> 一手）；
/// <c>a6</c> = 槽 <c>+255</c> 三字节（<c>r14=rbx+0FFh</c>）；<c>a4=bpl</c> 在调用点前被
/// <c>xor bpl,bpl</c> 清零 ⇒ 恒 0。<c>+32</c> 调整链（支 A~E）已按
/// <c>0x14037B8C4..0x14037BA9F</c> 实装。</para>
///
/// <para><b>仍开</b>：支 A 的链接表 <c>qword_1445265D8</c>（静态全 0，运行期写者未取）默认跳过；
/// <c>sub_14048C020</c> / <c>sub_140379490</c> 两个排除器未建模。</para>
/// </summary>
internal static class ItemDurability
{
    /// <summary><c>sub_14038F810</c>：物品主码域上界。</summary>
    public const int ItemIndexMax = 0x2BFF;

    /// <summary>耐久上限 clamp（原版 <c>cmovg</c> 到 <c>0xFF</c>）。</summary>
    public const int CapMax = 255;

    // ---- 特例早退码位（逐条出自反汇编，十六进制与十进制双写）----

    /// <summary><c>(code-0x1890)&amp;~2==0</c> ⇒ 直接返回表 <c>Durability</c>（6288/6290）。</summary>
    private const int DirectTableBase = 0x1890; // 6288

    /// <summary><c>code-7187</c> 位图 <c>0x405</c>（bits 0,2,10）⇒ 返回 1。</summary>
    private const int ReturnOneA_Base = 7187; // 0x1C13

    /// <summary><c>0x405</c> = bits 0,2,10 ⇒ 码 7187 / 7189 / 7197。</summary>
    private const uint ReturnOneA_Mask = 0x405;

    /// <summary><c>code-7268</c> 位图 <c>0x605</c> ⇒ 返回 1。</summary>
    private const int ReturnOneB_Base = 7268; // 0x1C64

    /// <summary><c>0x605</c> = bits 0,2,10 ⇒ 码 7268 / 7270 / 7278。</summary>
    private const uint ReturnOneB_Mask = 0x605;

    /// <summary>码 7383（0x1CD7）⇒ 返回 1。</summary>
    private const int ReturnOneC = 7383; // 0x1CD7

    /// <summary>码 7445..7446（0x1D15..）⇒ 返回 1。</summary>
    private const int ReturnOneD_Base = 7445; // 0x1D15

    /// <summary><c>code-6674</c> 位图 <c>0x200000801</c> ⇒ 返回 1（bits 0,11,61；61 出界）。</summary>
    private const int ReturnOneE_Base = 6674; // 0x1A12

    /// <summary><c>0x200000801</c> bits 0,11 ⇒ 码 6674 / 6685。</summary>
    private const ulong ReturnOneE_Mask = 0x200000801UL;

    /// <summary>码 7558（0x1D86）⇒ 返回 1。</summary>
    private const int ReturnOneF = 7558; // 0x1D86

    /// <summary><c>(code-0x1A90)&amp;~2==0</c> 且表 <c>Durability==0</c> ⇒ 返回 1（6800/6802）。</summary>
    private const int ZeroDurPairBase = 0x1A90; // 6800

    /// <summary>
    /// 耐久上限 X —— 复刻 <c>sub_14038F810</c> 全分支（反汇编定案）。
    /// 返回 <c>0..255</c>；<c>a7 == null</c> 时 socket 加成恒 0。
    /// </summary>
    public static int ComputeCap(
        ItemTable table,
        int code,
        int level,
        int a4,
        int a5,
        ReadOnlySpan<byte> a6,
        ushort[]? socketWords)
    {
        if ((uint)code > ItemIndexMax)
        {
            return 0;
        }

        ItemEntry? found = table.Find((ushort)code);
        if (found is not ItemEntry entry || entry.Index > ItemIndexMax)
        {
            return 0;
        }

        // 早退：直接返回表 Durability
        if (((code - DirectTableBase) & ~2) == 0 || entry.ItemGroup == 25)
        {
            return entry.Durability;
        }

        // 早退：特例码位 ⇒ 1
        if (ReturnsOne(code, entry))
        {
            return 1;
        }

        // 等级加成（反汇编 switch 逐条）
        int baseDur = entry.Durability;
        int leveled = LevelBonus(baseDur, level);

        int socket = SocketBonus(entry, code, socketWords);

        // KindB ∈ {6,8} ⇒ socket + leveled → final
        if (((entry.KindB - 6) & ~2) == 0)
        {
            return Finish(socket + leveled, code);
        }

        // Slot == 7
        if (entry.Slot == 7)
        {
            return Finish(socket + leveled, code);
        }

        // 登记行（dword_144561B18[2*code] ≤ 0x2BFF）⇒ socket + leveled → final（末尾还会 +15）
        if (ItemOptionMaskExemptions.IsRegistered(code))
        {
            return Finish(socket + leveled, code);
        }

        // ItemGroup == 0x13 (19)
        if (entry.ItemGroup == 0x13)
        {
            return Finish(socket + leveled, code);
        }

        // a4/a5/a6 复杂支（arg_20=a5 · r10=a4 · arg_28=a6）
        if (a5 != 0)
        {
            leveled += 0x14; // +20
            if (a4 != 0)
            {
                return Finish(socket + leveled, code);
            }
        }
        else if (a4 != 0)
        {
            return Finish(socket + 0x0F + leveled, code); // socket + 15 + leveled
        }

        // a6 路径（a5==0&&a4==0 或 a5!=0&&a4==0）
        if (a6.IsEmpty)
        {
            return Finish(socket + leveled, code);
        }

        if (entry.ItemGroup == 0x1A
            || (entry.ItemGroup == 8 && entry.KindA == 0x2C)
            || (uint)(code - 0x19F9) <= 3
            || entry.KindB == 8)
        {
            return Finish(socket + leveled, code);
        }

        if (a6.Length >= 3 && a6[0] >= 0xFE && a6[1] >= 0xFE && a6[2] >= 0xFE)
        {
            return Finish(socket + leveled, code);
        }

        return Finish(socket + 0x0F + leveled, code);
    }

    /// <summary>窄参探测（原版第一调）—— 返回 0 表示无耐久，X 恒 0.0f。</summary>
    public static int ProbeHasDurability(ItemTable table, int code)
        => ComputeCap(table, code, level: 0, a4: 0, a5: 0, default, socketWords: null);

    /// <summary>等级加成后的底值（<c>0x14038F912..0x14038F975</c>）。</summary>
    public static int LevelBonus(int baseDurability, int level)
    {
        if (level < 5)
        {
            return baseDurability + level;
        }

        return level switch
        {
            10 => baseDurability + 17,
            11 => baseDurability + 21,
            12 => baseDurability + 26,
            13 => baseDurability + 32,
            14 => baseDurability + 39,
            15 => baseDurability + 47,
            _ => baseDurability + (2 * (level - 2)),
        };
    }

    /// <summary>
    /// 耐久系数分段（<c>sub_14037A450</c> 的 <c>+220</c> 写点，六档全规格见
    /// <c>docs/槽+220耐久系数分段取证_2026-09-23.md</c>）。
    /// </summary>
    public static float Coefficient(float durability, float capX)
    {
        if (durability == 0f)
        {
            return 0f;
        }

        if (durability < (0.2f * capX))
        {
            return 0.5f;
        }

        if (durability < (0.3f * capX))
        {
            return 0.6f;
        }

        if (durability < (0.4f * capX))
        {
            return 0.7f;
        }

        if (durability < (0.5f * capX))
        {
            return 0.8f;
        }

        return 1f;
    }

    /// <summary>
    /// 槽派生 —— 表→槽直通 + X/阈值/系数 + <c>+32</c> 调整链（<c>sub_14037A450</c>）。
    /// 在 25B 展开后调用；空槽/未登记表项不动。
    /// </summary>
    public static void ApplySlotDerivation(ItemSlot slot, ItemTable table)
    {
        ushort code = slot.ItemIndex;
        if (code == ItemSlot.ItemIndexEmpty || code > ItemIndexMax)
        {
            return;
        }

        if (table.Find(code) is not ItemEntry entry)
        {
            return;
        }

        // 原版 sub_14037A450 的 +261：物品 KindA 命中 ItemGradeOption map ⇒ 1，否则 0。
        // pass#11（sub_1402469A0）只扫 +261 非 0 的装备槽。
        slot.SetByte(261, ItemGradeOptionTable.Current.HasKindA(entry.KindA) ? (byte)1 : (byte)0);

        // ★★ 第一百一十九轮（R180）：+226 的**第二阶段**覆写 —— 原版 sub_14037A450 的 LABEL_57。
        //   入参 a7 就是解码器（sub_1403933B0 → ItemRecordDecoder.DecodeInto）刚写进 +226 的值，
        //   这一阶段比阶段一多出「非法编码 ⇒ 0」一档 ⇒ 终值可能把阶段一留下的位清掉。
        //   同一段还产出传给 sub_140457980 的 v307（选项等级位），两者必须一起算，见 Normalize。
        bool setExempt = ItemOptionMaskExemptions.IsRegistered(code)
                         || (ushort)(code - 6644) <= 3
                         || (ushort)(code - 6649) <= 3;
        SetItemOptionLevel.Normalize(slot.Flag226, setExempt, out byte flag226Final, out int setOptionLevel);
        slot.Flag226 = flag226Final;

        // 表→槽直通（+16/+18/+20/+22/+32，一手 store 位移）
        slot.SetUInt16(16, (ushort)entry.DamageMin);
        slot.SetUInt16(18, (ushort)entry.DamageMax);
        slot.SetByte(20, (byte)entry.DefenseSuccessRate);
        slot.SetUInt16(22, (ushort)entry.Defense);
        slot.SetUInt16(32, (ushort)entry.MagicDamageRate);

        // ★ 第六十七轮：+32 调整链（初值之后、X 之前，与原版 37A450 线性序一致）
        AdjustMagicDamageRate(slot, entry, code);

        ushort[] socketWords = ReadSocketWords(slot);
        ReadOnlySpan<byte> a6 = slot.Raw.Slice(255, 3);   // r14 = slot+255

        int probe = ProbeHasDurability(table, code);
        float x = 0f;
        if (probe != 0)
        {
            // 第二调：level=槽+8 · a5=槽+226 · a4=bpl≡0 · a6=slot+255 · a7=slot+276 三词
            int cap = ComputeCap(
                table, code, slot.Level, a4: 0, a5: slot.Flag226, a6, socketWords);
            x = cap;
        }

        slot.SetSingle(40, x);
        slot.SetSingle(204, 0.5f * x);
        slot.SetSingle(208, 0.4f * x);
        slot.SetSingle(212, 0.3f * x);
        slot.SetSingle(216, 0.2f * x);

        float coef = Coefficient(slot.Durability, x);
        slot.SetSingle(220, coef);

        ApplyConsumptionScale(slot, entry, code, coef);

        // 37A450 选项块（sub_14039DC50 ×16）与尾调 sub_14037D100 计价。
        ItemOptionApply.ExpandSlotOptions(slot, table);

        // ★ R180：套装属性档位 sub_140457980 —— 原版就挂在选项块之后、计价之前（0x14037CEC2），
        //   入参 v307 由上面那次 Normalize 同段算出（不是拿终值 +226 反推）。
        if (SetItemOptionLevel.TryCompute(entry, setOptionLevel, out byte setLevel))
        {
            slot.SetOptionStatLevel = setLevel;
        }

        if (ItemValueTable.Current.IsLoaded) { ItemValueTable.Current.ApplySlotPrice(slot, table); }
    }

    /// <summary>
    /// 槽 <c>+276</c> 起 3×u16 socket/excellence 词 —— 一手 <c>r12 = rbx+114h</c>（= +276），
    /// 作为 <c>sub_14038F810</c> 的 <c>a7</c> 传入，再由 <c>sub_140249AA0</c> 逐词解包。
    /// 覆盖 <c>+276..+281</c>（Dword276 + Word280 低半）。
    /// </summary>
    public static ushort[] ReadSocketWords(ItemSlot slot) =>
    [
        slot.GetUInt16(276),
        slot.GetUInt16(278),
        slot.GetUInt16(280),
    ];

    /// <summary>
    /// <c>+32</c> 调整链 —— 复刻 <c>sub_14037A450</c> @ <c>0x14037B8C4..0x14037BA9F</c>。
    /// 初值（表 <c>+312</c>）已由调用方写入；本函数只做调整。初值 0 ⇒ 整链跳过。
    /// </summary>
    public static void AdjustMagicDamageRate(ItemSlot slot, ItemEntry entry, int code)
    {
        int edi = slot.GetUInt16(32);
        if (edi == 0)
        {
            return;
        }

        int level = slot.Level;
        int t300 = entry.Level;          // 表 +300
        int flag226 = slot.Flag226;
        ushort kindA = (ushort)entry.KindA;

        // ── 支 A ──
        // Flag226≠0 ∧ T300≠0 ∧ 主码合法 ∧ qword_1445265D8[2*code] ≤ 0x2BFF
        //   ⇒ +32 = old + old×25/T300 + 7 + (T300+30)/60
        if (flag226 != 0 && t300 != 0 && (ushort)code <= ItemIndexMax && IsPlus32Linked(code))
        {
            int scaled = (edi * 25) / t300;
            int r15 = t300 + 30;                       // 0x14037B3FA..401
            int bonus = 7 + (r15 / 60);                // 魔数 0x88888889 = 有符号 /60
            slot.SetUInt16(32, (ushort)(edi + scaled + bonus));
            ApplyMagicDamageRateFinal(slot, entry, level, kindA);
            return;
        }

        // ── 支 B/C（互斥）──
        // B: (var_50≠0 ∨ sub_140378F90==1) ∧ esi≠0 ⇒ +32 += esi
        // C: 否则若 T300≠0 ⇒ +32 += old×25/T300 + 5
        int esi = flag226;                              // 14037AA75 首装
        if (HasSecondaryOption(slot, entry, code) && esi != 0)
        {
            slot.SetUInt16(32, (ushort)(edi + esi));
        }
        else if (t300 != 0)
        {
            int scaled = (edi * 25) / t300;
            slot.SetUInt16(32, (ushort)(edi + scaled + 5));
        }

        ApplyMagicDamageRateFinal(slot, entry, level, kindA);
    }

    /// <summary>
    /// 支 D/E 收尾（<c>0x14037B979..0x14037BA9F</c>）—— 两支都做，不互斥于 A/B/C。
    /// </summary>
    private static void ApplyMagicDamageRateFinal(ItemSlot slot, ItemEntry entry, int level, int kindA)
    {
        int cur = slot.GetUInt16(32);

        // 支 D：ItemGroup==45 ∧ KindA≠6
        if (entry.ItemGroup == 45 && kindA != 6)
        {
            if (TryExcellentFormula(61, level, out double f61))
            {
                cur = (ushort)(cur + (short)(int)f61);
            }

            if (level >= 10 && TryExcellentFormula(62, level, out double f62))
            {
                cur = (ushort)(cur + (short)(int)f62);
            }

            slot.SetUInt16(32, (ushort)(cur >> 1));
            return;
        }

        // 支 E
        int bonus = level < 10
            ? 3 * level
            : (3 * 9) + (((level - 2) * (level - 9)) / 2);
        int averaged = (ushort)((cur + bonus) >> 1);
        if (kindA != 6)
        {
            averaged = (2 * level) + averaged;
        }

        slot.SetUInt16(32, (ushort)averaged);
    }

    /// <summary>ExcellentOption（type 1）公式取值；表未装 ⇒ false（不编造）。</summary>
    private static bool TryExcellentFormula(int index, int level, out double value)
    {
        value = 0;
        if (!FormulaTable.TryGetCurrent(1, index, out string formula))
        {
            return false;
        }

        double arg = level;
        value = FormulaEvaluator.Evaluate(formula, [arg, arg, arg, arg], out _, out _);
        return true;
    }

    /// <summary>
    /// <c>sub_140378F90</c> —— 槽是否带「次级选项」（excellence/RGB 三字节非全 0xFF 路径）。
    /// 门序逐字：主码/表项/ItemGroup 位图 <c>0x8000020804C000</c> / <c>sub_14048C020</c> 排除 /
    /// <c>Group==25</c> 排除 / <c>sub_140379490</c> 排除 / <c>+255..257</c> 三字节判。
    /// </summary>
    public static bool HasSecondaryOption(ItemSlot slot, ItemEntry entry, int code)
    {
        if ((ushort)code > ItemIndexMax || entry.Index > ItemIndexMax)
        {
            return false;
        }

        if (entry.ItemGroup > 0x37 || ((SecondaryGroupMask >> entry.ItemGroup) & 1) == 0)
        {
            return false;
        }

        // sub_14048C020 / sub_140379490 两个排除器未建模 ⇒ 按「不触发」走（与无绑定同形）
        // ★ 已登记：有绑定时原版会提前 return 0，本实装可能多判 true —— 挂账。
        if (entry.ItemGroup == 25)
        {
            return false;
        }

        // ★ 第六十八轮：两排除器已实装（原 true ⇒ 本函数 return 0）
        if (IsSetItemExcluded(slot, entry, code))
        {
            return false;
        }

        byte b0 = slot.GetByte(255);
        byte b1 = slot.GetByte(256);
        byte b2 = slot.GetByte(257);
        if (b0 == 0xFF && b1 == 0xFF)
        {
            return b2 != 0xFF;
        }

        return true;
    }

    /// <summary>
    /// 两排除器合判（<c>sub_14048C020</c> ∨ <c>sub_140379490</c>）——
    /// 任一为真 ⇒ <c>sub_140378F90</c> 提前 return 0（不视为次级选项）。
    /// </summary>
    public static bool IsSetItemExcluded(ItemSlot slot, ItemEntry entry, int code)
        => ExclorSetItemPacked(slot, entry, code) || ExclorItemClass(slot, entry, code);

    /// <summary>
    /// <c>sub_140379490</c> —— 类别排除：
    /// <c>ItemGroup==26</c> ∨（<c>ItemGroup==8 ∧ KindA==44</c>）∨ 主码 ∈ <c>[6649,6652]</c>。
    /// </summary>
    public static bool ExclorItemClass(ItemSlot slot, ItemEntry entry, int code)
    {
        _ = slot;
        if ((ushort)code > ItemIndexMax)
        {
            return false;
        }

        if (entry.Index <= ItemIndexMax
            && (entry.ItemGroup == 26
                || (entry.ItemGroup == 8 && entry.KindA == 44)))
        {
            return true;
        }

        return (ushort)(code - 6649) <= 3;
    }

    /// <summary>
    /// <c>sub_14048C020</c> + <c>sub_14048C260</c> ——
    /// 须先在 <see cref="ItemOptionMaskExemptions"/> 登记，再扫 5 个选项字节；
    /// 任一字节的打包值 <c>!= 255</c> 即排除。
    /// </summary>
    public static bool ExclorSetItemPacked(ItemSlot slot, ItemEntry entry, int code)
    {
        _ = entry;
        if ((ushort)code > ItemIndexMax || !ItemOptionMaskExemptions.IsRegistered(code))
        {
            return false;
        }

        byte flag203 = slot.Flag203;
        byte flag226 = slot.Flag226;
        for (int i = 0; i < 5; i++)
        {
            if (PackOptionSlot(i, slot.GetByte(255 + i), flag226, flag203) != 255)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>sub_14048C260</c> —— 五槽选项打包。返回 <c>255</c> 表示空。
    /// 早退：KindB==2 ∧ ItemGroup∈{2,16} ∧ n≥4 ⇒ 255。
    /// </summary>
    internal static int PackOptionSlot(int n, byte optionByte, byte flag226, byte flag203)
    {
        // 早退门（原版表查 + KindB/ItemGroup）
        // 本函数无表参 —— 调用方已保证 code 合法；KindB/ItemGroup 早退由 ExclorSetItemPacked 前置处理缺省不触发。
        // ★ 已登记：KindB==2 ∧ Group∈{2,16} ∧ n≥4 的早退未在此复刻（需表项）——见挂账。
        int a5 = flag226;
        int a6 = flag203;
        int a4 = optionByte;

        switch (n)
        {
            case 0:
            {
                int mask = a5 & 0xC0;
                if (a4 == 0xFF)
                {
                    return mask != 0 ? (a4 | (4 * (a5 & 0xC0))) : 255;
                }

                if (a4 != 0xFE || mask != 0)
                {
                    return a4 | (4 * (a5 & 0xC0));
                }

                return 254;
            }

            case 1:
            {
                int mask = a5 & 0x48;
                if (a4 == 0xFF)
                {
                    return mask != 0 ? (((a5 & 0x30) << 4) | 0xFF) : 255;
                }

                if (a4 != 0xFE || mask != 0)
                {
                    return a4 | ((a5 & 0x30) << 4);
                }

                return 254;
            }

            case 2:
            {
                int mask = a5 & 0x12;
                if (a4 == 0xFF)
                {
                    return mask != 0 ? (((a5 & 0x0C) << 6) | 0xFF) : 255;
                }

                if (a4 != 0xFE || mask != 0)
                {
                    return a4 | ((a5 & 0x0C) << 6);
                }

                return 254;
            }

            case 3:
            {
                int mask = a5 & 3;
                if (a4 == 0xFF)
                {
                    return mask != 0 ? (((a5 & 3) << 8) | 0xFF) : 255;
                }

                if (a4 != 0xFE || mask != 0)
                {
                    return a4 | ((a5 & 3) << 8);
                }

                return 254;
            }

            default:
            {
                int mask = a6 & 0x48;
                if (a4 != 0xFF)
                {
                    if (a4 != 0xFE || mask != 0)
                    {
                        return a4 | ((a6 & 0x30) << 4);
                    }

                    return 254;
                }

                return mask == 0 ? 255 : (a4 | ((a6 & 0x30) << 4));
            }
        }
    }

    /// <summary>次级选项 ItemGroup 位图（<c>sub_140378F90</c> 的 <c>0x8000020804C000</c>）。</summary>
    private const ulong SecondaryGroupMask = 0x8000020804C000UL;

    /// <summary>
    /// 支 A 的链接表门 —— <c>qword_1445265D8[2*code] ≤ 0x2BFF</c>。
    /// ★ 第六十八轮：已接 <see cref="ItemSetTypeTable"/>（<c>SetItemType.xml</c>）。
    /// 表未装 ⇒ 未登记（跳过支 A）。
    /// ★ R179：静态本体收拢到 <see cref="ItemSetTypeTable.Current"/>（同一张表还要喂重算
    /// pass <see cref="SetItemStatApply"/>），这里只留 Host 用的注入转发。
    /// </summary>
    internal static void InstallSetTypeTable(ItemSetTypeTable? table) =>
        ItemSetTypeTable.Install(table);

    private static bool IsPlus32Linked(int code) => ItemSetTypeTable.Current.IsLinked(code);

    /// <summary>
    /// 消费缩放 —— 四个基础字段 × 系数（<c>0x14037CECF..0x14037CF77</c>）。
    /// 豁免：主码 <c>{0x807, 0x80F}</c>（Bolt/Arrow）或 <c>ItemGroup==25</c>；
    /// 截断语义 <c>cvttss2si</c>（向零）。缩放前快照写 <c>+28/+30</c>。
    /// </summary>
    public static void ApplyConsumptionScale(ItemSlot slot, ItemEntry entry, int code, float coef)
    {
        if (code == 0x807 || code == 0x80F || entry.ItemGroup == 25)
        {
            return;
        }

        // 快照 + 缩放（向零取整，与 cvttss2si 一致）
        ushort damageMin = slot.GetUInt16(16);
        ushort damageMax = slot.GetUInt16(18);
        ushort defense = slot.GetUInt16(22);
        byte defenseSuccess = slot.GetByte(20);

        slot.SetUInt16(28, damageMin);
        slot.SetUInt16(30, defense);

        slot.SetUInt16(16, (ushort)(int)(damageMin * coef));
        slot.SetUInt16(18, (ushort)(int)(damageMax * coef));
        slot.SetUInt16(22, (ushort)(int)(defense * coef));
        slot.SetByte(20, (byte)(int)(defenseSuccess * coef));
    }

    /// <summary>
    /// <c>GetFormula*</c> 的武器项 <c>v</c> ——
    /// <c>v = (int)((float)(u16)槽[+32] × 槽[+220]) × scale / 100</c>（有符号 /100）。
    /// 门失败（未装备 / 表未登记 / ItemGroup 不在 <c>{1,14,45}</c> / KindA 不符）⇒ 0。
    /// </summary>
    public static int WeaponTerm(ItemSlot slot, ItemTable table, int requireKindA, int scale)
    {
        ushort code = slot.ItemIndex;
        if ((ushort)code > ItemIndexMax)
        {
            return 0;
        }

        if (slot.EquipmentOccupiedFlag == 0)
        {
            return 0;
        }

        if (table.Find(code) is not ItemEntry entry || entry.Index > ItemIndexMax)
        {
            return 0;
        }

        // ItemGroup 位图 0x200000004002 = bits 1,14,45
        if (entry.ItemGroup > 0x2D || !ItemGroupBit(entry.ItemGroup))
        {
            return 0;
        }

        if (entry.KindA != requireKindA)
        {
            return 0;
        }

        int rate = slot.GetUInt16(32);
        float coef = slot.GetSingle(220);
        int product = (int)(rate * coef);
        return (product * scale) / 100;
    }

    /// <summary>末尾：登记行 +15，再 clamp 255。</summary>
    private static int Finish(int value, int code)
    {
        if (ItemOptionMaskExemptions.IsRegistered(code))
        {
            value += 0x0F;
        }

        return value > CapMax ? CapMax : value;
    }

    private static bool ReturnsOne(int code, ItemEntry entry)
    {
        if ((uint)(code - ReturnOneA_Base) <= 10 && ((ReturnOneA_Mask >> (code - ReturnOneA_Base)) & 1) != 0)
        {
            return true;
        }

        if ((uint)(code - ReturnOneB_Base) <= 10 && ((ReturnOneB_Mask >> (code - ReturnOneB_Base)) & 1) != 0)
        {
            return true;
        }

        if (code == ReturnOneC || (uint)(code - ReturnOneD_Base) <= 1)
        {
            return true;
        }

        if ((uint)(code - ReturnOneE_Base) <= 0x21
            && ((ReturnOneE_Mask >> (code - ReturnOneE_Base)) & 1) != 0)
        {
            return true;
        }

        if (code == ReturnOneF)
        {
            return true;
        }

        if (((code - ZeroDurPairBase) & ~2) == 0 && entry.Durability == 0)
        {
            return true;
        }

        // 表 +512 = ItemOverlap（一手 strcmp→store）：>0 ⇒ 返回 1
        return entry.ItemOverlap > 0;
    }

    /// <summary>ItemGroup ∈ {1, 14, 45} —— 位图 <c>0x200000004002</c>。</summary>
    private static bool ItemGroupBit(int itemGroup)
        => itemGroup is 1 or 14 or 45;

    /// <summary>
    /// socket 加成 <c>sub_140249AA0</c> + 类别 <c>sub_1402499C0</c>（逐指令）。
    /// <c>socketWords == null</c> ⇒ 0（与原版 <c>a7==0</c> 同形）。
    /// </summary>
    public static int SocketBonus(ItemEntry entry, int code, ushort[]? socketWords)
    {
        if (socketWords is null || socketWords.Length == 0)
        {
            return 0;
        }

        int cat = SocketCategory(entry, code);
        if (cat == 0)
        {
            return 0;
        }

        int sum = 0;
        for (int i = 0; i < 3 && i < socketWords.Length; i++)
        {
            ushort word = socketWords[i];
            if (word == 0xFFFF)
            {
                continue;
            }

            int type = word & 0xF;
            if (type == 0)
            {
                continue;
            }

            // cat∈{1,2,4} ⇒ 需 type==9；cat==3 ⇒ 需 type==10；其它 cat 恒加
            bool accept = cat switch
            {
                1 or 2 or 4 => type == 9,
                3 => type == 10,
                _ => true,
            };
            if (accept)
            {
                sum += word >> 5;
            }
        }

        return sum;
    }

    /// <summary>
    /// <c>sub_1402499C0</c> —— socket 词类别 0..4。
    /// 弹药 <c>{0x807,0x80F}</c> / 域外 ⇒ 0；低区 <c>[0,2560)</c> 且 KindA==84 ⇒ 2，否则 1；
    /// 中区 <c>[2560,3072)</c> 且 KindA==14 ⇒ 4，否则 2；<c>**[3072,6143]**</c> ⇒ 3；其余 0。
    /// ★ 2026-09-23 第七十八轮订正：原写 <c>[3072,4096)</c> —— **实现一直是对的、注释算错了**：
    /// 判据是 <c>(uint)(code-3072) &lt;= 0xBFF</c>，而 <c>0xBFF = 3071</c> ⇒ 带 = [3072, 3072+3071] = <b>[3072,6143]</b>。
    /// 一手裁定：伪码库 <c>shard_011</c> 的 <c>sub_1402499C0</c> 逐字为
    /// <c>if ( (unsigned int)(n2560 - 3072) &lt;= 0xBFF ) return 3; return 0;</c>。
    /// ⚠ 该错带曾**四处承载**（本注释 → 自检断言消息 → 代码地图 §七 附节(二) → 总账 §八十九），
    /// 前三处均照抄本注释、无一处回算 0xBFF ⇒ 是「补界值四点」这条规矩抓出来的。
    /// </summary>
    public static int SocketCategory(ItemEntry entry, int code)
    {
        if (code < 0)
        {
            return SocketCategoryHigh(code);
        }

        if (code < 2560)
        {
            if (((code - 2055) & ~8) == 0)   // {0x807, 0x80F}
            {
                return SocketCategoryHigh(code);
            }

            if (entry.Index > ItemIndexMax
                || entry.ItemGroup > 0x2D
                || !ItemGroupBit(entry.ItemGroup))
            {
                return 1;
            }

            return entry.KindA == 84 ? 2 : 1;
        }

        if (code >= 3072)
        {
            return SocketCategoryHigh(code);
        }

        // [2560, 3072)
        if (entry.Index > ItemIndexMax
            || entry.ItemGroup > 0x2D
            || !ItemGroupBit(entry.ItemGroup))
        {
            return 2;
        }

        return entry.KindA == 14 ? 4 : 2;
    }

    private static int SocketCategoryHigh(int code)
        => (uint)(code - 3072) <= 0xBFF ? 3 : 0;
}

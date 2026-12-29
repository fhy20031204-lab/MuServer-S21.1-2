namespace MuServer.GameServer;

/// <summary>
/// 大师物品选项施加 —— 复刻 <c>CharacterCalcAttribute</c> 的 <b>pass#10</b>
/// （<c>sub_1402A86E0</c> → <c>sub_1402A8750</c>，2026-11-02 R193 一手伪码）。
///
/// <para><b>槽门</b>（与 pass#2 同形，逐字照抄）：12 个装备槽，逐槽
/// <c>主码 ≤ 0x2BFF ∧ +228 != 0 ∧ (float)+36 != 0</c>；随后跳过
/// <c>sub_14048C020</c>（socket 装）、<c>ItemGroup == 25</c>（五芒星）、
/// <c>sub_140379490</c>（五芒星宝石）。</para>
///
/// <para><b>两相位</b>（原版 <c>sub_1404018B0</c> 对同一 pass 调两次）：</para>
/// <list type="bullet">
/// <item><b>相位 1</b>（<c>a4=1</c>）：只读槽 <c>+259</c>；命中
/// <see cref="MasteryItemOptionTable"/> 中 <c>Group == 0</c> 的行 ⇒ 该行 <c>Value</c>
/// 直接加到镜像五维 <c>+280/284/288/292/296</c>（Str/Dex/Vit/Ene/Ldr）。</item>
/// <item><b>相位 0</b>（<c>a4=0</c>）：读槽 <c>+255/+256/+257</c> 三个选项字节，
/// 按 <c>ItemGroup</c> 分类 <c>v12</c>（<b>14 ⇒ 0（武器）</b>；
/// <b>15/18/27/33/55 ⇒ 1（防具）</b>）查同一张 MasteryOption 行，取
/// <c>Value</c> 为 <c>Formula.txt</c> <b>type 10（//Group10）</b> 行号，
/// 以 <c>(物品表 Level, MasterLevel + 角色 Level)</c> 求值：
/// <list type="bullet">
/// <item>防具（v12=1）：6→+360、7→+364、8→+3264、9→+3140、10→+3380、
///   11→+5100、12→+5104；</item>
/// <item>武器（v12=0）：只放行 6/7，按 <c>ItemGroup ∈ {1,14,45}</c> 与 KindA 路由 ——
///   KindA ∈ {12,13,78,84,89,90,114,115} ⇒ 魔法伤害 +824/+828；
///   KindA == 14 ⇒ 诅咒伤害 +832/+836；其余 ⇒ 物理伤害 +840/+844/+848/+852。</item>
/// </list>
/// 另：<c>+259</c> 命中 <c>Group == 1</c> 的行 ⇒ 该行 <c>Value</c> 直接加 +3264。</item>
/// </list>
///
/// <para><b>落点</b>：+360/+364 走 <see cref="CharacterAttributes.SessInt168"/>/<see cref="CharacterAttributes.SessInt16C"/>
/// （与 380 pass 同口径，派生重算之后追加）；其余对象偏移全部经
/// <see cref="ObjectContributionLedger.Apply"/> 按「本 pass 贡献」幂等写入，卸装后自动回退。
/// <c>go == null</c> 时只做五维账，不写对象偏移（自检/无对象路径）。</para>
/// </summary>
internal static class MasteryItemOptionApply
{
    /// <summary>Formula.txt 的 <c>//Group10</c> 段号（一手：<c>sub_1402A8750</c> 的 <c>+4000 dword</c>
    /// 无效哨兵 = type 10 记录区首项）。</summary>
    public const int FormulaType = 10;

    /// <summary>槽 <c>+255</c> 起三个选项字节。</summary>
    public const int OptionByteFirst = 255;

    /// <summary>槽 <c>+259</c> 的单选项字节。</summary>
    public const int BonusOptionByte = 259;

    /// <summary>武器攻击类型路由用 ItemGroup 集合（原版位图 <c>0x200000004002</c>）。</summary>
    private static readonly HashSet<int> WeaponGroups = [1, 14, 45];

    /// <summary>魔法伤害 KindA 集合（原版逐支比较的 8 个值）。</summary>
    private static readonly HashSet<int> MagicKindA = [12, 13, 78, 84, 89, 90, 114, 115];

    internal readonly record struct Stats(int Slots, int Applied, int MissingFormula, int SkippedClass);

    /// <summary>相位 1（原版 <c>a4=1</c>）：+259 的 Group 0 行加镜像五维。</summary>
    public static Stats ApplyFirstPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go = null)
        => Apply(attrs, inventory, table, go, firstPhase: true);

    /// <summary>相位 0（原版 <c>a4=0</c>）：+255..257 与 +259 的 Group 1 行。</summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go = null)
        => Apply(attrs, inventory, table, go, firstPhase: false);

    private static Stats Apply(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go, bool firstPhase)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(table);

        int slots = Math.Min(InventoryLedger.EquipmentSlotCount, inventory.Length);
        int visited = 0, applied = 0, missingFormula = 0, skippedClass = 0;

        int life = 0, mana = 0;
        var ints = new Dictionary<int, int>();

        void AddInt(int offset, int value)
        {
            if (value == 0) { return; }
            ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
        }

        for (int slotIndex = 0; slotIndex < slots; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            if ((uint)slot.ItemIndex > ItemTable.ItemIndexMax
                || slot.EquipmentOccupiedFlag == 0
                || slot.Durability == 0f)
            {
                continue;
            }

            if (table.Find(slot.ItemIndex) is not { } entry
                || entry.Index > ItemTable.ItemIndexMax)
            {
                continue;
            }

            visited++;

            // 原版跳过三类：socket 装 / 五芒星本体 / 五芒星宝石。
            if (ItemDurability.ExclorSetItemPacked(slot, entry, slot.ItemIndex)
                || entry.ItemGroup == 25
                || ItemDurability.ExclorItemClass(slot, entry, slot.ItemIndex))
            {
                skippedClass++;
                continue;
            }

            if (!TryCategory(entry.ItemGroup, out int category))
            {
                skippedClass++;
                continue;
            }

            if (firstPhase)
            {
                // 相位 1：只认 +259 的 Group 0 行（镜像五维）。
                byte bonusByte = slot.GetByte(BonusOptionByte);
                if (bonusByte != 0xFF
                    && MasteryItemOptionTable.Current.TryGetOption(0, bonusByte, out int bonusValue))
                {
                    if (category == 0)
                    {
                        for (int i = 0; i < CharacterAttributes.StatCount; i++)
                        {
                            attrs.Add[i] += bonusValue;
                        }

                        applied++;
                    }
                }

                continue;
            }

            // 相位 0：三个选项字节。
            for (int i = 0; i < 3; i++)
            {
                int option = slot.GetByte(OptionByteFirst + i);
                if (option < 6 || option > 254
                    || !MasteryItemOptionTable.Current.TryGetOption(category, option, out int formulaRow))
                {
                    continue;
                }

                if ((uint)formulaRow > FormulaTable.MaxIndex
                    || !FormulaTable.TryGetCurrent(FormulaType, formulaRow, out string formula))
                {
                    missingFormula++;
                    continue;
                }

                int value = (int)FormulaEvaluator.Evaluate(
                    formula, [entry.Level, attrs.MasterLevel + attrs.Level], out _, out _);

                if (category == 1)
                {
                    switch (option)
                    {
                        case 6: life += value; break;
                        case 7: mana += value; break;
                        case 8: AddInt(3264, value); break;
                        case 9: AddInt(3140, value); break;
                        case 10: AddInt(3380, value); break;
                        case 11: AddInt(5100, value); break;
                        case 12: AddInt(5104, value); break;
                        default: continue;
                    }

                    applied++;
                    continue;
                }

                // 武器：只放行 6/7，按 KindA 路由攻击类型。
                if (option is not (6 or 7)) { continue; }
                if (!WeaponGroups.Contains(entry.ItemGroup))
                {
                    AddPhysical(ints, value);
                }
                else if (MagicKindA.Contains(entry.KindA))
                {
                    AddInt(824, value);
                    AddInt(828, value);
                }
                else if (entry.KindA == 14)
                {
                    AddInt(832, value);
                    AddInt(836, value);
                }
                else
                {
                    AddPhysical(ints, value);
                }

                applied++;
            }

            // +259 的 Group 1 行：直接加 +3264（相位 0 专有）。
            byte bonus = slot.GetByte(BonusOptionByte);
            if (bonus != 0xFF
                && MasteryItemOptionTable.Current.TryGetOption(1, bonus, out int damageReduction))
            {
                AddInt(3264, damageReduction);
                applied++;
            }
        }

        if (life != 0) { attrs.SessInt168 += life; }
        if (mana != 0) { attrs.SessInt16C += mana; }

        // ★ 2026-11-05（G-43 #8/#9 同轮订正）：去掉 ints.Count 门 —— 原生 sub_1404A79C0
        //   每轮无条件清桶再累加，贡献账本的空贡献 = 回退旧值；带门时「本轮全门失败」
        //   （如唯一大师件卸下）会跳过对账 ⇒ +824/+3264 等旧贡献滞留对象。
        if (go is not null)
        {
            ObjectContributionLedger.Apply(
                go, typeof(MasteryItemOptionApply), ints, new Dictionary<int, float>());
        }

        return new Stats(visited, applied, missingFormula, skippedClass);
    }

    private static void AddPhysical(Dictionary<int, int> ints, int value)
    {
        Add(ints, 840, value);
        Add(ints, 844, value);
        Add(ints, 848, value);
        Add(ints, 852, value);
    }

    private static void Add(Dictionary<int, int> ints, int offset, int value)
    {
        if (value == 0) { return; }
        ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
    }

    /// <summary>原版 <c>sub_1402A8750</c> 的 ItemGroup → 类别映射：
    /// <c>14 ⇒ 0（武器）</c>；<c>15/18/27/33/55 ⇒ 1（防具）</c>；其余返回 false。</summary>
    public static bool TryCategory(int itemGroup, out int category)
    {
        switch (itemGroup)
        {
            case 14:
                category = 0;
                return true;
            case 15:
            case 18:
            case 27:
            case 33:
            case 55:
                category = 1;
                return true;
            default:
                category = -1;
                return false;
        }
    }
}

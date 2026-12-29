namespace MuServer.GameServer;

/// <summary>
/// LegendaryItem 选项施加 —— <c>CharacterCalcAttribute</c> 的 <b>pass#15</b>
/// （<c>sub_140027AB0</c> → <c>sub_140028260</c>，2026-11-02 R195 反汇编一手）。
///
/// <para>覆盖槽 <c>+259</c> 的 Level 分支和相位0的 <c>+258</c> 武器/盾牌分支。
/// 数据源 = <see cref="LegendaryItemTable"/> 的
/// <c>LegendaryItemBonusOption/OptionArmorList</c> 与 <c>OptionWeaponList</c>
/// （原版 <c>qword_144C62340</c> / <c>qword_144C62350</c>，Level → Option0..3/Value0..3）。</para>
///
/// <para><b>槽门</b>：12 装备槽，<c>主码 ≤ 0x2BFF ∧ +228 != 0 ∧ +36 != 0</c>；
/// 跳过 socket 装 / <c>ItemGroup==25</c> / 五芒星宝石；
/// 物品 <c>KindB ∈ {45,46,47,48,49,56}</c>（<c>sub_140027870</c>）。</para>
///
/// <para><b>+259 分支</b>（原版 <c>sub_140028260:123-220</c>）：</para>
/// <list type="bullet">
/// <item><c>KindB</c> 通过后按 <b>ItemGroup</b> 选表：
/// 46/47/48/49/56 → Armor 表；45 → Weapon 表；其它 → 不处理。</item>
/// <item>表键 = 槽 <c>+259</c>（Level），取 4 对 <c>(OptionType, FormulaID)</c>。</item>
/// <item>公式 = <c>Formula.txt</c> <b>type 1</b>（ExcellentOption），
/// 实参 = 物品表 Level（<c>+300</c>）；公式结果按 OptionType 落点：</item>
/// </list>
/// <code>
/// 1 → +932 Defense        2 → +5540 ExtraDefense
/// 3 → Add[0..4] 五维      4 → +5564 ExtraAddNukeDamage
/// 5 → +5568 ExtraAddBoltDamage  6 → +5572 ExtraAddAoEDamage
/// </code>
/// <para><b>相位</b>：相位 0 放行 OptionType ≠ 3；相位 1 只放行 == 3。</para>
///
/// <para>盾牌组47/56→map1、48→map2、49→map3；原生基址
/// <c>0x144C586B0 + 4*10000 = 0x144C622F0</c> 正是装载器的合法map起点。
/// 特例按0xFF、高3位、低3位顺序施加，不去重。</para>
/// </summary>
internal static class LegendaryItemOptionApply
{
    /// <summary>Legendary 物品 KindB 集合（原版 <c>sub_140027870</c>）。</summary>
    private static readonly HashSet<int> LegendaryKindB = [45, 46, 47, 48, 49, 56];

    /// <summary>走 Armor 表的 ItemGroup（原版 +259 分支）。</summary>
    private static readonly HashSet<int> ArmorGroups = [46, 47, 48, 49, 56];

    /// <summary>走 Weapon 表的 ItemGroup。</summary>
    private const int WeaponGroup45 = 45;

    /// <summary><c>sub_140027B20</c> 的魔法伤害 KindA 集合
    /// （<c>(n14-12)&lt;=1 ∨ n14==30 ∨ (n14-78)&lt;=0x25 ∧ bit 0x3000001841</c>）。</summary>
    private static readonly HashSet<int> MagicKindA = [12, 13, 30, 78, 84, 89, 90, 114, 115];

    /// <summary>走 <c>sub_140028090</c> 的 ItemGroup（其 map 在原生为越界/死路径，本类不复制）。</summary>
    private static readonly HashSet<int> ShieldGroups = [47, 48, 49, 56];

    internal readonly record struct Stats(
        int Slots, int Applied, int MissingFormula, int Skipped, int ShieldHelperSkipped);

    public static Stats ApplyFirstPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, ItemTable table, GameObject? go = null)
        => Apply(attrs, inventory, table, go, firstPhase: true);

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
        int visited = 0, applied = 0, missingFormula = 0, skipped = 0, shieldSkipped = 0;

        var ints = new Dictionary<int, int>();
        var floats = new Dictionary<int, float>();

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

            if (ItemDurability.ExclorSetItemPacked(slot, entry, slot.ItemIndex)
                || entry.ItemGroup == 25
                || ItemDurability.ExclorItemClass(slot, entry, slot.ItemIndex))
            {
                skipped++;
                continue;
            }

            if (!LegendaryKindB.Contains(entry.KindB))
            {
                skipped++;
                continue;
            }

            visited++;

            // 相位 0 的 +258 特例支：组 45 → WeaponGroup(0) 的 0xFF/两 nibble；
            // 组 47/48/49/56 → sub_140028090，读已装载的 WeaponGroup(1..3)。
            if (!firstPhase && ShouldRunPhase0Special(slot, entry))
            {
                if (entry.ItemGroup == WeaponGroup45)
                {
                    int packed = slot.GetByte(258);
                    int low = packed & 7;
                    int high = (packed >> 3) & 7;
                    ApplyWeaponOption(slot, entry, attrs, 0xFF, ints, floats,
                        ref applied, ref missingFormula);
                    if (high != 7)
                    {
                        ApplyWeaponOption(slot, entry, attrs, high, ints, floats,
                            ref applied, ref missingFormula);
                    }

                    if (low != 7)
                    {
                        ApplyWeaponOption(slot, entry, attrs, low, ints, floats,
                            ref applied, ref missingFormula);
                    }
                }
                else if (ShieldGroups.Contains(entry.ItemGroup))
                {
                    int group = entry.ItemGroup switch { 48 => 2, 49 => 3, _ => 1 };
                    int packed = slot.GetByte(258);
                    ApplyShieldOption(group, entry, attrs, 255, ints, ref applied, ref missingFormula, ref shieldSkipped);
                    int high = (packed >> 3) & 7;
                    int low = packed & 7;
                    if (high != 7) ApplyShieldOption(group, entry, attrs, high, ints, ref applied, ref missingFormula, ref shieldSkipped);
                    if (low != 7) ApplyShieldOption(group, entry, attrs, low, ints, ref applied, ref missingFormula, ref shieldSkipped);
                }
            }

            int key = slot.GetByte(259);
            if (key == 0xFF)
            {
                continue;
            }

            LegendaryItemTable.OptionRow? row = null;
            if (ArmorGroups.Contains(entry.ItemGroup))
            {
                if (LegendaryItemTable.Current.TryGetArmorOption(key, out var armor)) { row = armor; }
            }
            else if (entry.ItemGroup == WeaponGroup45)
            {
                if (LegendaryItemTable.Current.TryGetWeaponOption(key, out var weapon)) { row = weapon; }
            }
            else
            {
                continue;
            }

            if (row is null)
            {
                continue;
            }

            if (entry.Level == -1)
            {
                continue;
            }

            for (int i = 0; i < 4; i++)
            {
                int optionType = row.Options[i];
                int formulaRow = row.Values[i];
                if (optionType == -1 || formulaRow == -1)
                {
                    continue;
                }

                bool inPhase = firstPhase ? optionType == 3 : optionType != 3;
                if (!inPhase)
                {
                    continue;
                }

                if (!FormulaTable.TryGetCurrent(1, formulaRow, out string formula))
                {
                    missingFormula++;
                    continue;
                }

                int value = (int)FormulaEvaluator.Evaluate(formula, [entry.Level], out _, out _);
                switch (optionType)
                {
                    case 1: AddInt(932, value); break;
                    case 2: AddInt(5540, value); break;
                    case 3:
                        for (int stat = 0; stat < CharacterAttributes.StatCount; stat++)
                        {
                            attrs.Add[stat] += value;
                        }

                        break;
                    case 4: AddInt(5564, value); break;
                    case 5: AddInt(5568, value); break;
                    case 6: AddInt(5572, value); break;
                    default:
                        skipped++;
                        continue;
                }

                applied++;
            }
        }

        // Phase one only updates mirror stats. Phase zero must commit even an
        // empty result so the last unequipped legendary item leaves no old bonus.
        if (go is not null && !firstPhase)
        {
            ObjectContributionLedger.Apply(
                go, typeof(LegendaryItemOptionApply), ints, floats);
        }

        return new Stats(visited, applied, missingFormula, skipped, shieldSkipped);
    }

    /// <summary><c>sub_140028260:67-76</c> 的相位 0 特例门。</summary>
    private static bool ShouldRunPhase0Special(ItemSlot slot, ItemEntry entry)
    {
        bool special = IsSpecialItem(slot, entry);
        if (!special) { return false; }

        bool wingLike = IsWingLikeItem(slot, entry);
        return slot.ItemIndex is 6659 or 6693
            || (!wingLike && slot.Flag203 == 0);
    }

    private static void ApplyShieldOption(int group, ItemEntry entry, CharacterAttributes attrs, int option,
        Dictionary<int, int> ints, ref int applied, ref int missingFormula, ref int rejected)
    {
        if (!LegendaryItemTable.Current.TryGetWeapon(group, option, out var row)) return;
        if (!FormulaTable.TryGetCurrent(1, row.FormulaId, out string formula))
        {
            missingFormula++;
            return;
        }
        int value = (int)FormulaEvaluator.Evaluate(formula, [entry.Level, attrs.MasterLevel + attrs.Level], out _, out _);
        int offset = option switch
        {
            0 => 3272, 1 => 940, 2 => 360, 3 => 364,
            4 => group == 3 ? 5104 : 3264,
            255 => group == 2 ? 5100 : 3376,
            _ => -1,
        };
        if (offset < 0) { rejected++; return; }
        // These two mirrors are rebuilt from zero by CharacterRecalc each round;
        // recording them in the persistent ledger would subtract them twice.
        if (offset == 360) attrs.SessInt168 += value;
        else if (offset == 364) attrs.SessInt16C += value;
        else AddInt(ints, offset, value);
        applied++;
    }

    /// <summary><c>sub_140379080</c>：非 socket、非五芒星本体、非 6649..6652、
    /// 且 <c>+226 &amp; 0x33 != 0</c>。</summary>
    private static bool IsSpecialItem(ItemSlot slot, ItemEntry entry)
    {
        if (ItemDurability.ExclorSetItemPacked(slot, entry, slot.ItemIndex)
            || entry.ItemGroup == 25)
        {
            return false;
        }

        if (slot.ItemIndex is >= 6649 and <= 6652) { return false; }
        return (slot.Flag226 & 0x33) != 0;
    }

    /// <summary><c>sub_140378F90</c>：ItemGroup ≤ 0x37 且在
    /// <c>0x8000020804C000</c>（14/15/18/27/33/55）内；排除 socket/五芒星/宝石；
    /// 选项字节 +255/+256 全 FF 时要求 +257 非 FF。</summary>
    private static bool IsWingLikeItem(ItemSlot slot, ItemEntry entry)
    {
        if (entry.ItemGroup > 0x37 || entry.ItemGroup is not (14 or 15 or 18 or 27 or 33 or 55))
        {
            return false;
        }

        if (ItemDurability.ExclorSetItemPacked(slot, entry, slot.ItemIndex)
            || entry.ItemGroup == 25
            || ItemDurability.ExclorItemClass(slot, entry, slot.ItemIndex))
        {
            return false;
        }

        if (slot.GetByte(255) == 0xFF && slot.GetByte(256) == 0xFF)
        {
            return slot.GetByte(257) != 0xFF;
        }

        return true;
    }

    /// <summary><c>sub_140027EF0</c>：WeaponGroup(0) 按 option ID 查 FormulaID/Val2，
    /// 公式 type 1，按 option ID 落点。</summary>
    private static void ApplyWeaponOption(
        ItemSlot slot, ItemEntry entry, CharacterAttributes attrs, int optionId,
        Dictionary<int, int> ints, Dictionary<int, float> floats,
        ref int applied, ref int missingFormula)
    {
        _ = slot;
        if (!LegendaryItemTable.Current.TryGetWeapon(0, optionId, out var row))
        {
            return;
        }

        if (!FormulaTable.TryGetCurrent(1, row.FormulaId, out string formula))
        {
            missingFormula++;
            return;
        }

        int value = (int)FormulaEvaluator.Evaluate(
            formula, [entry.Level, attrs.MasterLevel + attrs.Level], out _, out _);
        switch (optionId)
        {
            case 0:
                AddInt(ints, 924, value);
                AddInt(ints, 928, value);
                break;
            case 1:
                AddFloat(floats, 3284, value);
                break;
            case 2:
                AddFloat(floats, 3288, value);
                break;
            case 3:
            case 4:
                ApplyDamageHelper(entry, row.Val2, value, ints);
                break;
            case 255:
                AddFloat(floats, 3092, value);
                break;
            default:
                return;
        }

        applied++;
    }

    /// <summary><c>sub_140027B20</c>：Val2 1=原值 / 2=值/33/20+0.05；
    /// 按 KindA 路由魔法/诅咒/物理，Val2=2 且 KindB∈{47,48,49,56} 时落 +3380。</summary>
    private static void ApplyDamageHelper(
        ItemEntry entry, int val2, int value, Dictionary<int, int> ints)
    {
        if (val2 == 1)
        {
            // 原值。
        }
        else if (val2 == 2)
        {
            value = (int)((float)value / 33.0f / 20.0f + 0.05f);
        }
        else
        {
            return;
        }

        if (MagicKindA.Contains(entry.KindA))
        {
            AddInt(ints, 824, value);
            AddInt(ints, 828, value);
        }
        else if (entry.KindA == 14)
        {
            AddInt(ints, 832, value);
            AddInt(ints, 836, value);
        }
        else if (val2 == 2 && entry.KindB is 47 or 48 or 49 or 56)
        {
            AddInt(ints, 3380, value);
        }
        else
        {
            AddInt(ints, 840, value);
            AddInt(ints, 844, value);
            AddInt(ints, 848, value);
            AddInt(ints, 852, value);
        }
    }

    private static void AddFloat(Dictionary<int, float> floats, int offset, int value)
    {
        if (value == 0) { return; }
        floats[offset] = floats.TryGetValue(offset, out float old) ? old + value : value;
    }

    private static void AddInt(Dictionary<int, int> ints, int offset, int value)
    {
        if (value == 0) { return; }
        ints[offset] = ints.TryGetValue(offset, out int old) ? old + value : value;
    }
}

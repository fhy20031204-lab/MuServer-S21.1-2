namespace MuServer.GameServer;

/// <summary>
/// 大师/4th·5th 翅膀 GradeOption 施加 —— 复刻 <c>CharacterCalcAttribute</c> 的 <b>pass#11</b>
/// （<c>sub_1402469A0</c> → <c>sub_140246A30</c>，2026-11-02 R194 反汇编一手）。
///
/// <para><b>槽门</b>：12 个装备槽，逐槽 <c>主码 ≤ 0x2BFF ∧ +228 != 0 ∧ (float)+36 != 0
/// ∧ +261 != 0</c>。<c>+261</c> 的写者 = <c>sub_14037A450</c>：物品 <c>KindA</c> 命中
/// <see cref="ItemGradeOptionTable"/> 的 map ⇒ 1；本仓已接在
/// <see cref="ItemDurability.ApplySlotDerivation"/>。</para>
///
/// <para><b>两相位</b>（原版对同一 pass 调两次）：</para>
/// <list type="bullet">
/// <item><b>相位 0</b>（<c>a4=0</c>）：只放行选项位置 0..6，落点
/// 0→+3336 / 1→+3332 / 2→+3328 / 3→+3076 / 4→+924 与 +928 / 5→+3092 / 6→+3068。</item>
/// <item><b>相位 1</b>（<c>a4=1</c>）：只放行选项位置 7..10，落镜像五维
/// 7→+280(Str) / 8→+288(Vit) / 9→+292(Ene) / 10→+284(Dex)。</item>
/// </list>
///
/// <para><b>选项字节</b>（原版 map 节点 <c>+36 = ItemOptionType</c>）：</para>
/// <list type="bullet">
/// <item><c>ItemOptionType == 0</c>：读 <b>5 字节</b> <c>+255..+259</c>；
///   每字节高 4 位 = 选项位置（0..10）、低 4 位 = grade tier（0..9）。</item>
/// <item><c>ItemOptionType == 1</c>：读 <b>3 字节</b> <c>+272..+274</c>；
///   整字节 = 选项位置、tier 恒 0。</item>
/// </list>
/// 位置 ≥ 11 或 tier ≥ 10 的字节跳过；命中行取 <c>GradeValue[tier]</c>。
///
/// <para><b>落点</b>：相位 1 直接加 <see cref="CharacterAttributes.Add"/>；
/// 相位 0 的对象偏移经 <see cref="ObjectContributionLedger.Apply"/>（float 通道 6 个 +
/// int 通道 924/928）幂等写入。</para>
/// </summary>
internal static class MasteryGradeOptionApply
{
    /// <summary>mode 0 的 5 个选项字节起点（+255..+259）。</summary>
    public const int OptionByteFirst = 255;

    /// <summary>mode 1 的 3 个选项字节起点（+272..+274）。</summary>
    public const int OptionByteFirstAlt = 272;

    /// <summary>槽 <c>+261</c>：物品 KindA 命中 ItemGradeOption map 的旗。</summary>
    public const int GradeFlagByte = 261;

    /// <summary>选项位置上限（11 个 Option，Index 0..10）。</summary>
    public const int MaxOptionPosition = 10;

    /// <summary>grade tier 上限（GradeValue0..9）。</summary>
    public const int MaxGradeTier = 9;

    internal readonly record struct Stats(int Slots, int Applied, int Skipped);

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
        int visited = 0, applied = 0, skipped = 0;

        var ints = new Dictionary<int, int>();
        var floats = new Dictionary<int, float>();

        void AddFloat(int offset, int value)
        {
            if (value == 0) { return; }
            floats[offset] = floats.TryGetValue(offset, out float old) ? old + value : value;
        }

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
                || slot.Durability == 0f
                || slot.GetByte(GradeFlagByte) == 0)
            {
                continue;
            }

            if (table.Find(slot.ItemIndex) is not { } entry
                || entry.Index > ItemTable.ItemIndexMax)
            {
                continue;
            }

            visited++;

            if (!ItemGradeOptionTable.Current.TryGetGradeKind(
                    entry.KindA, out int mode, out ItemGradeOptionTable.GradeOption[] options)
                || mode is not (0 or 1))
            {
                skipped++;
                continue;
            }

            int count = mode == 0 ? 5 : 3;
            int firstByte = mode == 0 ? OptionByteFirst : OptionByteFirstAlt;
            for (int i = 0; i < count; i++)
            {
                int raw = slot.GetByte(firstByte + i);
                int position = mode == 0 ? raw >> 4 : raw;
                int tier = mode == 0 ? raw & 0xF : 0;

                if (position > MaxOptionPosition || tier > MaxGradeTier
                    || (uint)position >= (uint)options.Length)
                {
                    skipped++;
                    continue;
                }

                ItemGradeOptionTable.GradeOption option = options[position];
                if (option.Index > MaxOptionPosition
                    || (uint)tier >= (uint)option.Values.Length)
                {
                    skipped++;
                    continue;
                }

                bool inPhase = firstPhase ? position >= 7 : position <= 6;
                if (!inPhase) { continue; }

                int value = option.Values[tier];
                if (firstPhase)
                {
                    switch (position)
                    {
                        case 7: attrs.Add[0] += value; break;   // +280 AddStrength
                        case 8: attrs.Add[2] += value; break;   // +288 AddVitality
                        case 9: attrs.Add[3] += value; break;   // +292 AddEnergy
                        case 10: attrs.Add[1] += value; break;  // +284 AddDexterity
                        default: skipped++; continue;
                    }
                }
                else
                {
                    switch (position)
                    {
                        case 0: AddFloat(3336, value); break;
                        case 1: AddFloat(3332, value); break;
                        case 2: AddFloat(3328, value); break;
                        case 3: AddFloat(3076, value); break;
                        case 4: AddInt(924, value); AddInt(928, value); break;
                        case 5: AddFloat(3092, value); break;
                        case 6: AddFloat(3068, value); break;
                        default: skipped++; continue;
                    }
                }

                applied++;
            }
        }

        // ★ 2026-11-05（G-43 #8/#9 同轮订正）：去掉 Count 门 —— 空贡献也必须对账回退
        //   （原生 sub_1404A79C0 每轮清桶；带门时卸下唯一命中件会让旧贡献滞留对象）。
        if (go is not null)
        {
            ObjectContributionLedger.Apply(go, typeof(MasteryGradeOptionApply), ints, floats);
        }

        return new Stats(visited, applied, skipped);
    }
}

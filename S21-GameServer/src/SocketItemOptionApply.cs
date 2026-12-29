namespace MuServer.GameServer;

/// <summary>
/// Socket 选项值施加 —— 复刻原版三段：
/// <list type="number">
/// <item><c>sub_14048C260</c>：把槽 <c>+255+i</c> 的 socket 低字节与 <c>+226</c> / <c>+203</c>
/// 的高位拼成 16 位「选项码」（<c>0xFF/0xFE</c> = 空槽；<c>KindB==2 ∧ ItemGroup∈{2,16}</c>
/// 的第 5 孔恒 255）。</item>
/// <item><c>sub_14048C760</c>: 装备 12 槽；码 &gt; 253 跳过，否则 <c>码 % 50</c> = 选项号、
/// <c>码 / 50</c> = 等级（0..19），取 <c>SocketItemOption</c> 行的 <c>Value[等级]</c> 交给
/// <c>sub_14048CAA0</c>；同槽再读 <c>+260</c> 的 <c>SocketBonusSettings</c>，最后按
/// <c>元素计数</c> 判 <c>SpecialOptionSettings</c>（仅 <c>a3=0</c> 轮）。</item>
/// <item><c>sub_14048CAA0</c>：选项号 → 对象偏移累加（下表）。</item>
/// </list>
///
/// <para><b>选项号 → 写点</b>（<c>p[n]</c> = 字节 <c>4n</c>）：</para>
/// <code>
/// 1→924,928  2→844,852,824,832  3→840,848,828,836  4→824..852(8 项)
/// 5→3204(-=) 11→932,936   12→3376  13→3260  14→3272  16→f32 3284  17→f32 3288
/// 18→3064    19→920       20→3300,3304       21→f32 3144  22→+360  23→+364
/// 24→f32 3148 25→328      26→f32 3152       29→3096  30→f32 3092  31→3088  32→f32 3084
/// 0→等级/MasterLevel 公式（844 用 x/10，其余 7 项用 x/5）  34..37→五维 Add 镜像（仅 a3=1 轮）
/// </code>
///
/// <para><b>偏差登记</b>：① 选项 10（<c>p[235] += p[235]*v/100</c>，乘算）在基值 0 下恒 0，
/// 单独计数不落码；② 原版先由公式 pass 给 <c>p[206..213]</c> 等赋基值，本仓未建模
/// ⇒ 对象偏移经 <see cref="ObjectContributionLedger"/> 以贡献差值写入，不抹其它 pass。
/// ③ <c>+360/+364</c> 在派生重算之后追加（两槽每轮被重算，追加幂等）。</para>
/// </summary>
internal static class SocketItemOptionApply
{
    internal const int EquipmentSlotCount = 12;
    internal const int SocketCount = 5;

    internal readonly record struct Stats(int Options, int Bonuses, int Specials, int Unmapped);

    /// <summary>a3=1 引导轮：只放行 34..37（五维 Add 镜像）。</summary>
    public static int ApplyFirstPhase(CharacterAttributes attrs, ItemSlot[] inventory)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);

        SocketItemOptionTable options = SocketItemOptionTable.Current;
        int applied = 0;
        int slots = Math.Min(EquipmentSlotCount, inventory.Length);
        for (int slotIndex = 0; slotIndex < slots; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            if (!IsSocketCandidate(slot)) { continue; }

            for (int i = 0; i < SocketCount; i++)
            {
                if (!TryResolve(slot, i, options, out SocketItemOptionTable.OptionRow row, out int value))
                {
                    continue;
                }

                switch (row.Index)
                {
                    case 34: attrs.Add[CharacterAttributes.StatStrength] += value; applied++; break;
                    case 35: attrs.Add[CharacterAttributes.StatDexterity] += value; applied++; break;
                    case 36: attrs.Add[CharacterAttributes.StatVitality] += value; applied++; break;
                    case 37: attrs.Add[CharacterAttributes.StatEnergy] += value; applied++; break;
                }
            }
        }

        return applied;
    }

    /// <summary>a3=0 终轮：选项值 / 套装 bonus / 元素计数 special。</summary>
    public static Stats ApplySecondPhase(
        CharacterAttributes attrs, ItemSlot[] inventory, GameObject? go)
    {
        ArgumentNullException.ThrowIfNull(attrs);
        ArgumentNullException.ThrowIfNull(inventory);

        SocketItemOptionTable options = SocketItemOptionTable.Current;
        var ints = new Dictionary<int, int>();
        var floats = new Dictionary<int, float>();
        // 原版计数数组 = v31 + v32(__int128) + v33(qword) = 7 个 int；
        // 下标 = XML Element（1..6）：special 的 Req1..6 依次对 counts[1..6]。
        var elementCounts = new int[7];
        int optionCount = 0, bonusCount = 0, specialCount = 0, unmapped = 0;
        int addLife = 0;
        int addMana = 0;

        int slots = Math.Min(EquipmentSlotCount, inventory.Length);
        for (int slotIndex = 0; slotIndex < slots; slotIndex++)
        {
            ItemSlot slot = inventory[slotIndex];
            if (!IsSocketCandidate(slot)) { continue; }

            for (int i = 0; i < SocketCount; i++)
            {
                if (!TryResolve(slot, i, options, out SocketItemOptionTable.OptionRow row, out int value))
                {
                    continue;
                }

                if (row.Element is > 0 and < 7) { elementCounts[row.Element]++; }
                switch (row.Index)
                {
                    case 0: ApplyLevelScaledOption(attrs, ints, value); break;
                    case 10: break;   // 乘算：基值 0 恒 0（偏差见类注释）
                    case 22: addLife += value; break;
                    case 23: addMana += value; break;
                    case 34:
                    case 35:
                    case 36:
                    case 37: break;   // a3=1 轮专属；a3=0 轮只计元素，不写
                    default:
                        if (!ApplyOption(row.Index, value, ints, floats)) { unmapped++; continue; }
                        break;
                }

                optionCount++;
            }

            int bonusIndex = slot.GetByte(260);
            if (bonusIndex != 0xFF && bonusIndex < SocketItemOptionTable.SlotCount
                && options.TryGetBonus(bonusIndex, out SocketItemOptionTable.BonusRow bonus))
            {
                ApplyBonus(bonus, ints, ref addLife);
                bonusCount++;
            }
        }

        // SpecialOptionSettings 只在 a3=0 轮：Req1..6 依次对元素计数 1..6。
        for (int i = 0; i < SocketItemOptionTable.SlotCount; i++)
        {
            if (!options.TryGetSpecial(i, out SocketItemOptionTable.SpecialRow special)) { continue; }
            int[] required = special.RequiredOptionTypeCounts;
            bool satisfied = true;
            for (int k = 0; k < required.Length; k++)
            {
                int have = k + 1 < elementCounts.Length ? elementCounts[k + 1] : 0;
                if (required[k] > have) { satisfied = false; break; }
            }

            if (!satisfied) { continue; }
            if (i == 0) { AddFloat(floats, 3068, special.Value); }
            else if (i == 1) { AddFloat(floats, 3076, special.Value); }
            else { continue; }
            specialCount++;
        }

        attrs.SessInt168 += addLife;
        attrs.SessInt16C += addMana;
        if (go is not null)
        {
            ObjectContributionLedger.Apply(go, typeof(SocketItemOptionApply), ints, floats);
        }

        return new Stats(optionCount, bonusCount, specialCount, unmapped);
    }

    /// <summary><c>sub_14048C260</c> 的 16 位选项码。</summary>
    internal static ushort DeriveCode(ItemSlot slot, int socketIndex)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex <= ItemTable.ItemIndexMax
            && ItemTable.Current.Find(itemIndex) is { } entry
            && entry.Index <= ItemTable.ItemIndexMax
            && entry.KindB == 2
            && entry.ItemGroup is 2 or 16
            && socketIndex >= 4)
        {
            return 255;
        }

        byte low = slot.GetByte(255 + socketIndex);
        byte flag226 = slot.GetByte(226);
        byte flag203 = slot.GetByte(203);
        switch (socketIndex)
        {
            case 0:
            {
                int high = 4 * (flag226 & 0xC0);
                if (low == 0xFF) { return high != 0 ? (ushort)(low | high) : (ushort)255; }
                if (low == 0xFE) { return high != 0 ? (ushort)(low | high) : (ushort)254; }
                return (ushort)(low | high);
            }
            case 1:
            {
                int high = 16 * (flag226 & 0x30);
                if (low == 0xFF) { return (flag226 & 0x48) != 0 ? (ushort)(low | high) : (ushort)255; }
                if (low == 0xFE) { return (flag226 & 0x48) != 0 ? (ushort)(low | high) : (ushort)254; }
                return (ushort)(low | high);
            }
            case 2:
            {
                int high = (flag226 & 0x0C) << 6;
                if (low == 0xFF) { return (flag226 & 0x12) != 0 ? (ushort)(low | high) : (ushort)255; }
                if (low == 0xFE) { return (flag226 & 0x12) != 0 ? (ushort)(low | high) : (ushort)254; }
                return (ushort)(low | high);
            }
            case 3:
            {
                int high = (flag226 & 0x03) << 8;
                if (low == 0xFF) { return (flag226 & 0x03) != 0 ? (ushort)(low | high) : (ushort)255; }
                if (low == 0xFE) { return (flag226 & 0x03) != 0 ? (ushort)(low | high) : (ushort)254; }
                return (ushort)(low | high);
            }
            default:
            {
                int high = 16 * (flag203 & 0x30);
                if (low == 0xFF) { return (flag203 & 0x48) != 0 ? (ushort)(low | high) : (ushort)255; }
                if (low == 0xFE) { return (flag203 & 0x48) != 0 ? (ushort)(low | high) : (ushort)254; }
                return (ushort)(low | high);
            }
        }
    }

    private static bool IsSocketCandidate(ItemSlot slot)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax
            || !SocketItemTypeTable.Current.IsRegistered(itemIndex))
        {
            return false;
        }

        for (int i = 0; i < SocketCount; i++)
        {
            if (DeriveCode(slot, i) != 255) { return true; }
        }

        return false;
    }

    private static bool TryResolve(
        ItemSlot slot, int socketIndex, SocketItemOptionTable options,
        out SocketItemOptionTable.OptionRow row, out int value)
    {
        row = null!;
        value = 0;
        ushort code = DeriveCode(slot, socketIndex);
        if (code is 254 or 255) { return false; }

        int normalized = code > 0xFF ? code - 2 : code;
        int optionIndex = normalized % SocketItemOptionTable.SlotCount;
        if (!options.TryGetOption(optionIndex, out row)) { return false; }

        int level = (normalized - optionIndex) / SocketItemOptionTable.SlotCount;
        if ((uint)level >= SocketItemOptionTable.ValueCount) { return false; }
        value = row.Values[level];
        return true;
    }

    /// <summary><c>sub_14048CAA0</c>：选项号 → 对象偏移贡献。<c>false</c> = 无写点。</summary>
    private static bool ApplyOption(
        int id, int value, Dictionary<int, int> ints, Dictionary<int, float> floats)
    {
        switch (id)
        {
            case 1: AddInt(ints, 924, value); AddInt(ints, 928, value); return true;
            case 2: AddInt(ints, 844, value); AddInt(ints, 852, value);
                    AddInt(ints, 824, value); AddInt(ints, 832, value); return true;
            case 3: AddInt(ints, 840, value); AddInt(ints, 848, value);
                    AddInt(ints, 828, value); AddInt(ints, 836, value); return true;
            case 4:
                AddInt(ints, 840, value); AddInt(ints, 844, value);
                AddInt(ints, 848, value); AddInt(ints, 852, value);
                AddInt(ints, 824, value); AddInt(ints, 828, value);
                AddInt(ints, 832, value); AddInt(ints, 836, value);
                return true;
            case 5: AddInt(ints, 3204, -value); return true;
            case 11: AddInt(ints, 932, value); AddInt(ints, 936, value); return true;
            case 12: AddInt(ints, 3376, value); return true;
            case 13: AddInt(ints, 3260, value); return true;
            case 14: AddInt(ints, 3272, value); return true;
            case 16: AddFloat(floats, 3284, value); return true;
            case 17: AddFloat(floats, 3288, value); return true;
            case 18: AddInt(ints, 3064, value); return true;
            case 19: AddInt(ints, 920, value); return true;
            case 20: AddInt(ints, 3300, value); AddInt(ints, 3304, value); return true;
            case 21: AddFloat(floats, 3144, value); return true;
            case 24: AddFloat(floats, 3148, value); return true;
            case 25: AddInt(ints, 328, value); return true;
            case 26: AddFloat(floats, 3152, value); return true;
            case 29: AddInt(ints, 3096, value); return true;
            case 30: AddFloat(floats, 3092, value); return true;
            case 31: AddInt(ints, 3088, value); return true;
            case 32: AddFloat(floats, 3084, value); return true;
            default: return false;   // 10 乘算（基值 0 恒 0）、34..37（a3=1 轮）、其余无 case
        }
    }

    /// <summary>选项 0：等级/MasterLevel 缩放（反汇编 0x66666667 魔数 = 除 5 的符号修正式）。</summary>
    private static void ApplyLevelScaledOption(
        CharacterAttributes attrs, Dictionary<int, int> ints, int value)
    {
        int levelSum = attrs.MasterLevel + attrs.Level;
        int x = levelSum / 20;
        int scaled = (value - 10) * (levelSum / 200);
        int common = -3 + x / 5 + x + scaled;
        AddInt(ints, 844, -3 + x / 10 + x + scaled);
        AddInt(ints, 852, common);
        AddInt(ints, 840, common);
        AddInt(ints, 848, common);
        AddInt(ints, 824, common);
        AddInt(ints, 828, common);
        AddInt(ints, 832, common);
        AddInt(ints, 836, common);
    }

    private static void ApplyBonus(
        SocketItemOptionTable.BonusRow bonus, Dictionary<int, int> ints, ref int addLife)
    {
        switch (bonus.SubIndex)
        {
            case 0:
            case 2:
                AddInt(ints, 824, bonus.Value);
                AddInt(ints, 828, bonus.Value);
                AddInt(ints, 840, bonus.Value);
                AddInt(ints, 844, bonus.Value);
                AddInt(ints, 848, bonus.Value);
                AddInt(ints, 852, bonus.Value);
                break;
            case 1:
            case 3:
                AddInt(ints, 3064, bonus.Value);
                break;
            case 4:
                AddInt(ints, 932, bonus.Value);
                break;
            case 5:
                addLife += bonus.Value;
                break;
        }
    }

    private static void AddInt(Dictionary<int, int> ints, int offset, int value) =>
        ints[offset] = (ints.TryGetValue(offset, out int current) ? current : 0) + value;

    private static void AddFloat(Dictionary<int, float> floats, int offset, float value) =>
        floats[offset] = (floats.TryGetValue(offset, out float current) ? current : 0f) + value;
}

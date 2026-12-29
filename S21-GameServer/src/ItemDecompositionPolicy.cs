namespace MuServer.GameServer;

/// <summary>
/// 物品分解的分类/门禁/结果选择 —— 逐条来自 <c>sub_1402448D0</c>（外层门）与
/// <c>sub_140244230</c>（执行体）、<c>sub_1402446F0</c>（分解资格）。
///
/// <para><b>分类</b>（执行体前段，顺序不可换）：</para>
/// <list type="number">
/// <item><c>sub_140379080</c> = 套装件（<c>+226 &amp; 0x33 != 0</c>，排除 25 组/6649..6652/已打包排除）；</item>
/// <item><c>sub_140379490</c> = Errtel（26 组 / 8 组 44 KindA / 6649..6652）；</item>
/// <item>20 组 + KindA 79 = Guardian 坐骑；</item>
/// <item>限时件（<c>+230 == 1</c>）且已过期（<c>+229 == 0 或 +232 == 0</c>）；</item>
/// <item>28 组 = Artifact。</item>
/// </list>
///
/// <para><b>资格</b>：<c>sub_1402446F0</c> 返回 0 才允许分解；1/2/3 都是拒因码（原版外层
/// 只判 <c>!ret</c>，这里保留码值便于日志）。本类按伪码逐支移植，未改判据。</para>
/// </summary>
internal static class ItemDecompositionPolicy
{
    /// <summary><c>sub_140378F90</c> / 资格门共用的 KindB 位图（位 14/15/18/27/33/55）。</summary>
    private const long KindBypassMask = 0x8000020804C000;

    /// <summary>资格门里的特殊主码位图（<c>index-6376</c>，21 位）。</summary>
    private const int SpecialIndexMask = 1049601;

    /// <summary>返回 0 = 不属于任何可分解类；1..5 = 分解表 ItemKind。</summary>
    internal static int Category(ItemSlot slot, ItemTable table)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            return 0;
        }

        ItemEntry? found = table.Find(itemIndex);
        if (found is null)
        {
            return 0;
        }

        ItemEntry entry = found.Value;
        if (IsSetItem(slot, entry, itemIndex))
        {
            return 1;
        }

        if (ItemDurability.ExclorItemClass(slot, entry, itemIndex))
        {
            return 2;
        }

        if (entry.ItemGroup == 20 && entry.KindA == 79)
        {
            return 3;
        }

        bool periodic = slot.GetByte(230) == 1;
        if (!periodic || (slot.GetByte(229) != 0 && (int)slot.GetDword(232) != 0))
        {
            return entry.ItemGroup == 28 ? 5 : 0;
        }

        return 4;
    }

    /// <summary><c>sub_140379080</c>：套装件判定。</summary>
    internal static bool IsSetItem(ItemSlot slot, ItemEntry entry, int itemIndex)
    {
        if (ItemDurability.ExclorSetItemPacked(slot, entry, itemIndex))
        {
            return false;
        }

        if (entry.ItemGroup == 25)
        {
            return false;
        }

        if ((ushort)(itemIndex - 6649) <= 3)
        {
            return false;
        }

        return (slot.GetByte(226) & 0x33) != 0;
    }

    /// <summary><c>sub_1402446F0</c>：0 = 允许分解；1/2/3 = 原生拒因码。</summary>
    internal static int RejectCode(ItemSlot slot, ItemTable table)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            return 1;
        }

        ItemEntry? found = table.Find(itemIndex);
        if (found is null)
        {
            return 1;
        }

        ItemEntry entry = found.Value;
        if (slot.GetByte(230) == 1 && entry.KindB != 4)
        {
            return slot.GetByte(229) != 1 && (int)slot.GetDword(232) > 0 ? 3 : 0;
        }

        if (entry.KindB != 2
            && (itemIndex == 6659 || itemIndex == 6693
                || (!IsSpecialFiveSlot(slot, table)
                    && slot.GetByte(203) == 0 && itemIndex != 6366)))
        {
            int shifted = itemIndex - 6376;
            if ((ushort)shifted <= 0x14 && ((SpecialIndexMask >> shifted) & 1) != 0)
            {
                return 1;
            }

            if (entry.ItemGroup == 20 ? slot.GetByte(248) == 0 : entry.ItemGroup == 28)
            {
                return 0;
            }

            int kindA = entry.KindA;
            if (kindA <= 78)
            {
                if (kindA != 78)
                {
                    if (kindA == 0) { return 1; }
                    if (kindA > 9)
                    {
                        if (kindA <= 11) { return 1; }
                        if (kindA > 20) { return kindA != 44 ? 1 : 0; }
                    }
                }
            }
            else if (kindA != 84)
            {
                return kindA - 85 > 3 ? 1 : 0;
            }

            if (IsSetItem(slot, entry, itemIndex))
            {
                return HasLowNibble(slot.GetUInt16(276))
                    || HasLowNibble(slot.GetUInt16(278))
                    || HasLowNibble(slot.GetUInt16(280)) ? 2 : 0;
            }
        }

        return 1;
    }

    /// <summary><c>sub_140378F90</c>：五孔/特殊件判定（资格门的 <c>sub_140378F90(...) != 1</c> 用它）。</summary>
    internal static bool IsSpecialFiveSlot(ItemSlot slot, ItemTable table)
    {
        ushort itemIndex = slot.ItemIndex;
        if (itemIndex > ItemTable.ItemIndexMax)
        {
            return false;
        }

        ItemEntry? found = table.Find(itemIndex);
        if (found is null)
        {
            return false;
        }

        ItemEntry entry = found.Value;
        if (entry.KindB > 0x37 || !IsKindBypass(entry.KindB))
        {
            return false;
        }

        if (ItemDurability.ExclorSetItemPacked(slot, entry, itemIndex)
            || entry.KindB == 25
            || ItemDurability.ExclorItemClass(slot, entry, itemIndex))
        {
            return false;
        }

        if (slot.GetByte(255) == 0xFF && slot.GetByte(256) == 0xFF)
        {
            return slot.GetByte(257) != 0xFF;
        }

        return true;
    }

    /// <summary>用于 <c>sub_1402446F0</c> 的 <c>sub_140378F90(...) != 1</c> 支。</summary>
    internal static bool IsKindBypass(int kindB) =>
        kindB is >= 0 and < 64 && ((KindBypassMask >> kindB) & 1) != 0;

    private static bool HasLowNibble(ushort word) => word != 0xFFFF && (word & 0xF) != 0;

    /// <summary>
    /// 执行体结果选择：<c>rand % 10000</c> 落在 Normal/Rare/Epic 三段之一；三段都不中 ⇒ −1。
    /// 原版用 <c>9999 * (rand()/0x7FFF) % 10000</c>，本仓用 0..9999 均匀数等价（边界同形）。
    /// </summary>
    internal static int SelectResult(ItemDecompositionTable.Row row, int roll)
    {
        if (roll < row.RateNormal)
        {
            return row.RIndexNormal;
        }

        int rareEnd = row.RateNormal + row.RateRare;
        if (roll < rareEnd)
        {
            return row.RIndexRare;
        }

        int epicEnd = rareEnd + row.RateEpic;
        return roll < epicEnd ? row.RIndexEpic : -1;
    }
}
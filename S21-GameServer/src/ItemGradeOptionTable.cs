using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// S21 <c>Data/Item/ItemGradeOption.xml</c> 特殊卓越/GradeOption 生成器。
///
/// <para>生成规则逐项来自 <c>sub_140246640</c>（<c>ida_pseudo/GameServer_pseudo/shard_011.json</c>）：
/// 用物品表 KindA 查配置；从对应 RateOption 行向量里等概率选一个向量位置；再按该行
/// GradeRate0..9 加权选 grade tier；Type=1 输出 option 向量位置，其他类型输出
/// <c>(optionPosition &lt;&lt; 4) | gradeTier</c>。选项位置不可重复，最多尝试 1000 次。
/// 生成结果是原版 GradeOption 字节序列，不是普通物品 6 位 Excellent mask。</para>
/// </summary>
internal sealed class ItemGradeOptionTable
{
    internal const int MaxOptionRows = 11; // LoadXML sub_140245600 rejects Option Index > 10.
    internal const int MaxGradeTiers = 10;
    internal const int AttemptLimit = 1000; // sub_140246640 increments then exits when count > 1000.

    private readonly Dictionary<int, GradeKind> _byKindA = new();

    internal static ItemGradeOptionTable Empty { get; } = new();
    internal static ItemGradeOptionTable Current { get; private set; } = Empty;
    internal static void Install(ItemGradeOptionTable? table) => Current = table ?? Empty;
    internal int KindCount => _byKindA.Count;
    internal int OptionCount => _byKindA.Values.Sum(kind => kind.Options.Length);

    internal sealed record GradeOption(int Index, int[] Values, int DisplayRate);
    private sealed record GradeRate(int Index, int[] Weights);
    private sealed record GradeKind(int ItemOptionType, GradeOption[] Options, GradeRate[] Rates);

    /// <summary>
    /// 原版 <c>sub_14037A450</c> 的 <c>+261</c> 门：物品 <c>KindA</c> 命中本表 ⇒ 置 1。
    /// pass#11（<c>sub_1402469A0</c>）只扫 +261 非 0 的槽。
    /// </summary>
    internal bool HasKindA(int kindA) => _byKindA.ContainsKey(kindA);

    /// <summary>
    /// pass#11 的数据面：取出 <c>ItemOptionType</c>（0/1）与 11 个
    /// <c>{Index, GradeValue0..9}</c> 条目（原版 map 节点 <c>+36</c> 与 <c>+40 + 48×pos</c>）。
    /// </summary>
    internal bool TryGetGradeKind(int kindA, out int itemOptionType, out GradeOption[] options)
    {
        if (_byKindA.TryGetValue(kindA, out GradeKind? kind))
        {
            itemOptionType = kind.ItemOptionType;
            options = kind.Options;
            return true;
        }

        itemOptionType = 0;
        options = [];
        return false;
    }

    /// <summary>一项生成结果。EncodedByte 对应 sub_140246640 写出的 byte，不是标准卓越位掩码。</summary>
    internal readonly record struct GeneratedValue(byte EncodedByte, int OptionPosition, int GradeTier);

    /// <summary>handler 命中后的输出；即使 requested=0 或 legalSlots=0，原版仍视作已处理。</summary>
    internal sealed record Generation(int ItemKindA, int ItemOptionType, IReadOnlyList<GeneratedValue> Values);

    /// <summary>
    /// 尝试执行特殊生成器。返回 false 表示 item/table/KindA 无命中，等价原版 helper 返回 0，
    /// 调用方可继续普通槽位掩码分支；true 表示命中 ItemGradeOption handler（即使未生成值）。
    /// </summary>
    internal bool TryGenerate(ItemTable items, int itemIndex, int requested, int legalSlots,
        IBagRandom random, out Generation generation)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(random);
        generation = new Generation(-1, -1, Array.Empty<GeneratedValue>());
        if ((uint)itemIndex >= ItemTable.Capacity || items.Find((ushort)itemIndex) is not { } item
            || !_byKindA.TryGetValue(item.KindA, out GradeKind? kind))
        { return false; }

        int cap = kind.ItemOptionType == 1 ? 2 : kind.ItemOptionType == 0 ? 4 : int.MaxValue;
        // Native only clamps Type=1 and Type=0; an unexpected nonzero/non-1 type takes neither clamp branch.
        int target = Math.Min(Math.Min(Math.Max(requested, 0), Math.Max(legalSlots, 0)), cap);
        var values = new List<GeneratedValue>(Math.Min(target, kind.Rates.Length));
        int attempts = 1;
        while (values.Count < target)
        {
            // The native vector is populated in XML order. XML loader rejects Index > 10;
            // this parser additionally validates ordered contiguous indexes before accepting it.
            int optionPosition = (int)(NextUInt32(random) % (uint)kind.Rates.Length);
            int gradeTier = RollGradeTier(kind.Rates[optionPosition].Weights, random);

            bool duplicate = values.Any(existing => existing.OptionPosition == optionPosition);
            if (!duplicate)
            {
                byte encoded = kind.ItemOptionType == 1
                    ? checked((byte)optionPosition)
                    : checked((byte)((optionPosition << 4) | (gradeTier & 0xF)));
                values.Add(new GeneratedValue(encoded, optionPosition, gradeTier));
            }

            // Native starts at 1, increments after each draw, and returns success at 1001.
            if (++attempts > AttemptLimit) { break; }
        }

        generation = new Generation(item.KindA, kind.ItemOptionType, values.ToArray());
        return true;
    }

    /// <summary>
    /// 事件袋支 <c>sub_140386AB0:479</c>：先调 <c>sub_140246640</c>；命中时原版把输出首字节
    /// 当作卓越值（<c>LOBYTE(n2) = n2_2</c>），未命中才走通用位掩码。返回 false = helper miss。
    /// </summary>
    internal bool TryGenerateEventBagMask(ItemTable items, int itemIndex, int requested, int legalSlots,
        IBagRandom random, out int excellent)
    {
        excellent = 0;
        if (!TryGenerate(items, itemIndex, requested, legalSlots, random, out Generation generation))
        { return false; }
        excellent = generation.Values.Count > 0 ? generation.Values[0].EncodedByte : 0;
        return true;
    }

    /// <summary>GradeValue is retained in the loaded OptionList; this getter mirrors the later lookup by position/tier.</summary>
    internal bool TryGetGradeValue(int itemKindA, int optionPosition, int gradeTier, out int value)
    {
        value = 0;
        if (!_byKindA.TryGetValue(itemKindA, out GradeKind? kind)
            || (uint)optionPosition >= kind.Options.Length || (uint)gradeTier >= MaxGradeTiers)
        { return false; }
        value = kind.Options[optionPosition].Values[gradeTier];
        return true;
    }

    internal static ItemGradeOptionTable Load(string path, ServerLog? log)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemGradeOption] unavailable: {e.Message}; special grade-option generation falls through to ordinary excellent slots");
            return Empty;
        }
    }

    internal static ItemGradeOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemGradeOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ItemGradeOption root element missing");
        XElement optionList = root.Elements().SingleOrDefault(element => element.Name.LocalName == "OptionList")
            ?? throw new InvalidDataException("ItemGradeOption/OptionList missing");
        XElement rateList = root.Elements().SingleOrDefault(element => element.Name.LocalName == "RateList")
            ?? throw new InvalidDataException("ItemGradeOption/RateList missing");

        var optionGroups = new Dictionary<int, (int Type, GradeOption[] Options)>();
        foreach (XElement element in optionList.Elements().Where(element => element.Name.LocalName == "ItemOption"))
        {
            int kindA = RequiredInt(element, "ItemKindA");
            int type = RequiredInt(element, "ItemOptionType");
            if (optionGroups.ContainsKey(kindA)) { throw new InvalidDataException($"duplicate OptionList ItemKindA {kindA}"); }
            GradeOption[] options = element.Elements().Where(child => child.Name.LocalName == "Option")
                .Select(ParseGradeOption).ToArray();
            ValidateContiguous(kindA, "OptionList", options.Select(option => option.Index).ToArray());
            optionGroups.Add(kindA, (type, options));
        }

        var rateGroups = new Dictionary<int, (int Type, GradeRate[] Rates)>();
        foreach (XElement element in rateList.Elements().Where(element => element.Name.LocalName == "RateOption"))
        {
            int kindA = RequiredInt(element, "ItemKindA");
            int type = RequiredInt(element, "ItemOptionType");
            if (rateGroups.ContainsKey(kindA)) { throw new InvalidDataException($"duplicate RateList ItemKindA {kindA}"); }
            // Do not sort: sub_140246640 chooses vector position, which is populated in XML order.
            GradeRate[] rates = element.Elements().Where(child => child.Name.LocalName == "Option")
                .Select(ParseGradeRate).ToArray();
            ValidateContiguous(kindA, "RateList", rates.Select(rate => rate.Index).ToArray());
            rateGroups.Add(kindA, (type, rates));
        }

        if (optionGroups.Count != rateGroups.Count || optionGroups.Keys.Any(kindA => !rateGroups.ContainsKey(kindA)))
        { throw new InvalidDataException("OptionList and RateList ItemKindA sets differ"); }

        var table = new ItemGradeOptionTable();
        foreach ((int kindA, (int type, GradeOption[] options)) in optionGroups)
        {
            (int rateType, GradeRate[] rates) = rateGroups[kindA];
            if (type != rateType || options.Length != rates.Length)
            { throw new InvalidDataException($"ItemKindA {kindA} OptionList/RateList type or row count differs"); }
            for (int i = 0; i < options.Length; i++)
            {
                if (options[i].Index != rates[i].Index)
                { throw new InvalidDataException($"ItemKindA {kindA} option/rate Index differs at position {i}"); }
            }
            table._byKindA.Add(kindA, new GradeKind(type, options, rates));
        }
        return table;
    }

    private static GradeOption ParseGradeOption(XElement element)
    {
        int index = RequiredInt(element, "Index");
        int[] values = Enumerable.Range(0, MaxGradeTiers).Select(i => RequiredInt(element, $"GradeValue{i}")).ToArray();
        int rate = RequiredInt(element, "Rate");
        return new GradeOption(index, values, rate);
    }

    private static GradeRate ParseGradeRate(XElement element)
    {
        int index = RequiredInt(element, "Index");
        int[] weights = Enumerable.Range(0, MaxGradeTiers).Select(i => RequiredInt(element, $"GradeRate{i}")).ToArray();
        if (weights.Any(weight => weight < 0)) { throw new InvalidDataException($"negative GradeRate on option {index}"); }
        return new GradeRate(index, weights);
    }

    private static int RollGradeTier(int[] weights, IBagRandom random)
    {
        ulong total = 0;
        foreach (int weight in weights) { if (weight > 0) { total += (uint)weight; } }
        // sub_1400294C0 returns its zero-initialized output when the CRandomManager has no entries.
        if (total <= 0) { return 0; }
        if (total > int.MaxValue)
        { throw new InvalidDataException($"GradeRate total {total} exceeds the native signed total range"); }

        // sub_1400294C0: bounded uint draw via 64-bit multiply-high and rejection threshold.
        // This preserves the native CRandomManager mapping instead of roll % total.
        uint bound = (uint)total;
        uint threshold = unchecked(0u - bound) % bound;
        uint bounded;
        while (true)
        {
            ulong product = (ulong)NextUInt32(random) * bound;
            uint low = (uint)product;
            if (low >= threshold)
            {
                bounded = (uint)(product >> 32);
                break;
            }
        }

        uint remaining = bounded;
        for (int tier = 0; tier < weights.Length; tier++)
        {
            if (weights[tier] <= 0) { continue; }
            if (remaining < (uint)weights[tier]) { return tier; }
            remaining -= (uint)weights[tier];
        }
        return 0;
    }

    private static uint NextUInt32(IBagRandom random) =>
        random is IBagRandomUInt32 fullWidth ? fullWidth.NextUInt32() : unchecked((uint)random.Next());

    private static void ValidateContiguous(int kindA, string listName, int[] indexes)
    {
        if (indexes.Length is < 1 or > MaxOptionRows)
        { throw new InvalidDataException($"ItemKindA {kindA} {listName} row count {indexes.Length} outside 1..{MaxOptionRows}"); }
        for (int i = 0; i < indexes.Length; i++)
        {
            if (indexes[i] != i)
            { throw new InvalidDataException($"ItemKindA {kindA} {listName} Index sequence is not 0..N-1"); }
        }
    }

    private static int RequiredInt(XElement element, string attribute)
    {
        string? raw = element.Attribute(attribute)?.Value;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        { throw new InvalidDataException($"{element.Name.LocalName}@{attribute} missing or invalid"); }
        return value;
    }

}

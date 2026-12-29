using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// WingCore.xml（原版 <c>sub_1404BD1D0</c>）—— 四节：
///
/// <list type="bullet">
/// <item>MixOptionCount/Info → {OptionCount, Rate} 向量追加；</item>
/// <item>MixLevelUP/ItemInfo 键 ItemKindA（先入胜）→ 15 槽 {Level, Money, SuccessRate,
/// RequiereStoneCnt}；Level 越界 0..14 原生 debugbreak ⇒ 本实现抛 InvalidDataException；</item>
/// <item>ItemCoreList/ItemCore 外层键 ItemKindA、内层键 <c>IType+(ISection&lt;&lt;9)</c>
/// （两层均先入胜）；</item>
/// <item>OptionList/ItemOption 键 ItemKindA（先入胜）→ 24 槽，OptionIndex 越界 0..23 原生
/// debugbreak ⇒ 抛 InvalidDataException。</item>
/// </list>
/// <para>未写槽位保留原生初值：MixLevelUP Level=-1/其余 0；OptionList 全 0。</para>
/// </summary>
internal sealed class WingCoreTable
{
    internal const int MaxMixLevels = 15;
    internal const int MaxOptions = 24;

    internal sealed record MixOptionRow(int OptionCount, int Rate);
    internal sealed record LevelSlot(int Level, int Money, int SuccessRate, int RequiereStoneCnt);
    internal sealed record CoreRow(
        int Key, int Index, int CoreType, int Section, int Type, int OptionIndex,
        int FormulaId, int FormulaSub, int TextId, int Rate);
    internal sealed record OptionSlot(
        int CoreType, int OptionIndex, int OptionValue, int TextId, int Rate);

    private readonly List<MixOptionRow> _mixOptions = new();
    private readonly Dictionary<int, LevelSlot[]> _mixLevels = new();
    private readonly Dictionary<int, Dictionary<int, CoreRow>> _cores = new();
    private readonly Dictionary<int, OptionSlot[]> _optionLists = new();

    internal static WingCoreTable Empty { get; } = new();
    internal static WingCoreTable Current { get; private set; } = Empty;
    internal static void Install(WingCoreTable? table) => Current = table ?? Empty;

    internal int MixOptionCount => _mixOptions.Count;
    internal int MixLevelGroupCount => _mixLevels.Count;
    internal int CoreGroupCount => _cores.Count;
    internal int CoreCount => _cores.Values.Sum(map => map.Count);
    internal int OptionGroupCount => _optionLists.Count;
    internal IReadOnlyList<MixOptionRow> MixOptions => _mixOptions;
    internal IReadOnlyDictionary<int, LevelSlot[]> MixLevels => _mixLevels;
    internal IReadOnlyDictionary<int, Dictionary<int, CoreRow>> Cores => _cores;
    internal IReadOnlyDictionary<int, OptionSlot[]> OptionLists => _optionLists;

    internal bool TryGetLevels(int itemKindA, out LevelSlot[] slots) => _mixLevels.TryGetValue(itemKindA, out slots!);
    internal bool TryGetCore(int itemKindA, int key, out CoreRow row)
    {
        if (_cores.TryGetValue(itemKindA, out Dictionary<int, CoreRow>? map) && map.TryGetValue(key, out row!))
        { return true; }
        row = null!;
        return false;
    }
    internal bool TryGetOptions(int itemKindA, out OptionSlot[] slots) => _optionLists.TryGetValue(itemKindA, out slots!);

    internal static WingCoreTable Load(string path, ServerLog? log)
    {
        try
        {
            WingCoreTable table = Parse(File.ReadAllText(path));
            log?.Info($"[WingCore] loaded mixOptions={table.MixOptionCount} levelGroups={table.MixLevelGroupCount} " +
                $"coreGroups={table.CoreGroupCount}/{table.CoreCount} optionGroups={table.OptionGroupCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[WingCore] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static WingCoreTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "WingCore" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("WingCore root element missing");

        var table = new WingCoreTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "MixOptionCount":
                    foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
                    {
                        table._mixOptions.Add(new MixOptionRow(
                            AttrInt(info, "OptionCount"), AttrInt(info, "Rate")));
                    }
                    break;
                case "MixLevelUP":
                    foreach (XElement itemInfo in section.Elements().Where(e => e.Name.LocalName == "ItemInfo"))
                    {
                        int itemKindA = AttrInt(itemInfo, "ItemKindA");
                        LevelSlot[] slots = Enumerable.Range(0, MaxMixLevels)
                            .Select(_ => new LevelSlot(-1, 0, 0, 0)).ToArray();
                        foreach (XElement info in itemInfo.Elements().Where(e => e.Name.LocalName == "Info"))
                        {
                            int level = AttrInt(info, "Level");
                            if ((uint)level >= MaxMixLevels)
                            {
                                throw new InvalidDataException($"WingCore MixLevelUP Level {level} outside 0..{MaxMixLevels - 1}");
                            }
                            slots[level] = new LevelSlot(level, AttrInt(info, "Money"),
                                AttrInt(info, "SuccessRate"), AttrInt(info, "RequiereStoneCnt"));
                        }
                        table._mixLevels.TryAdd(itemKindA, slots);
                    }
                    break;
                case "ItemCoreList":
                    foreach (XElement itemCore in section.Elements().Where(e => e.Name.LocalName == "ItemCore"))
                    {
                        int itemKindA = AttrInt(itemCore, "ItemKindA");
                        if (!table._cores.TryGetValue(itemKindA, out Dictionary<int, CoreRow>? map))
                        {
                            map = new Dictionary<int, CoreRow>();
                            table._cores.Add(itemKindA, map);
                        }
                        foreach (XElement item in itemCore.Elements().Where(e => e.Name.LocalName == "Item"))
                        {
                            int key = AttrInt(item, "IType") + (AttrInt(item, "ISection") << 9);
                            map.TryAdd(key, new CoreRow(
                                key, AttrInt(item, "Index"), AttrInt(item, "CoreType"),
                                AttrInt(item, "ISection"), AttrInt(item, "IType"),
                                AttrInt(item, "OptionIndex"), AttrInt(item, "FormulaID"),
                                AttrInt(item, "FormulaSub"), AttrInt(item, "TextID"), AttrInt(item, "Rate")));
                        }
                    }
                    break;
                case "OptionList":
                    foreach (XElement itemOption in section.Elements().Where(e => e.Name.LocalName == "ItemOption"))
                    {
                        int itemKindA = AttrInt(itemOption, "ItemKindA");
                        OptionSlot[] slots = Enumerable.Range(0, MaxOptions)
                            .Select(_ => new OptionSlot(0, 0, 0, 0, 0)).ToArray();
                        foreach (XElement option in itemOption.Elements().Where(e => e.Name.LocalName == "Option"))
                        {
                            int optionIndex = AttrInt(option, "OptionIndex");
                            if ((uint)optionIndex >= MaxOptions)
                            {
                                throw new InvalidDataException($"WingCore OptionList OptionIndex {optionIndex} outside 0..{MaxOptions - 1}");
                            }
                            slots[optionIndex] = new OptionSlot(
                                AttrInt(option, "CoreType"), optionIndex, AttrInt(option, "OptionValue"),
                                AttrInt(option, "TextID"), AttrInt(option, "Rate"));
                        }
                        table._optionLists.TryAdd(itemKindA, slots);
                    }
                    break;
            }
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

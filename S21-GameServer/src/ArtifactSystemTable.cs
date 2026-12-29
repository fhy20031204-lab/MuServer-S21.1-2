using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ArtifactSystem.xml（原版 <c>sub_14019BAE0</c>）—— 七节容器：
///
/// <list type="bullet">
/// <item>ArtifactGroup/Group 键 ID，先入胜：{FullBonusOptionGroup, iGroup&lt;&lt;9|iIndex,
/// FileInventorySlotInfo/FileShapesLevelInfo（原生 tolower）, GFX_MSGID}；</item>
/// <item>ArtifactItemInfo/Info 键 iGroup&lt;&lt;9|iIndex；</item>
/// <item>ArtifactItemOptionInfo/Option 键 Group → 向量追加；⚠ 原生读小写 <c>unk1/unk2</c>，
/// 部署件写 <c>Unk1/Unk2</c> ⇒ 恒 0（逐字复刻）；</item>
/// <item>ArtifactItemOptionRateInfo/Info 键 Group → 向量追加（RateOption1..3）；</item>
/// <item>ArtifactOptionList/Option 键 OptionGroup，先入胜（OptionLevel0..9/OptionRate0..9/formulaID）；</item>
/// <item>ArtifactLevelUp/Info 键 Level，先入胜；Unk2..5 原生解析后丢弃；</item>
/// <item>ArtifactGradeUp/@Enabled + Info 键 Grade，先入胜。</item>
/// </list>
/// <para>属性缺失或空串按 0；七容器装载前全清。</para>
/// </summary>
internal sealed class ArtifactSystemTable
{
    internal sealed record GroupRow(
        int Id, int FullBonusOptionGroup, int ItemCode,
        string InventorySlotInfo, string ShapesLevelInfo, int GfxMsgId);

    internal sealed record ItemInfoRow(
        int Key, int Group, int Level, int Color, int IGroup, int IIndex, int Rate, int IsBonusItem);

    internal sealed record OptionRow(
        int Group, int Level, int OptionIndex, int Unk1, int Unk2, int Rate);

    internal sealed record OptionRateRow(int Group, int Level, int Rate1, int Rate2, int Rate3);

    internal sealed record OptionListRow(
        int Group, int Index, int[] Levels, int[] Rates, int FormulaId);

    internal sealed record LevelUpRow(
        int Level, int Rate, int TGroup, int TIndex, int TCount,
        int Unk0, int Unk1, int ReqMoney);

    internal sealed record GradeUpRow(
        int Grade, int Id, int Rate, int[] MaterialTypes, int[] MaterialIndexes,
        int[] MaterialCounts, int ReqMoney);

    private readonly Dictionary<int, GroupRow> _groups = new();
    private readonly Dictionary<int, ItemInfoRow> _itemInfos = new();
    private readonly Dictionary<int, List<OptionRow>> _itemOptions = new();
    private readonly Dictionary<int, List<OptionRateRow>> _optionRates = new();
    private readonly Dictionary<int, OptionListRow> _optionList = new();
    private readonly Dictionary<int, LevelUpRow> _levelUps = new();
    private readonly Dictionary<int, GradeUpRow> _gradeUps = new();

    internal static ArtifactSystemTable Empty { get; } = new();
    internal static ArtifactSystemTable Current { get; private set; } = Empty;
    internal static void Install(ArtifactSystemTable? table) => Current = table ?? Empty;

    internal int GroupCount => _groups.Count;
    internal int ItemInfoCount => _itemInfos.Count;
    internal int ItemOptionGroupCount => _itemOptions.Count;
    internal int ItemOptionCount => _itemOptions.Values.Sum(rows => rows.Count);
    internal int OptionRateGroupCount => _optionRates.Count;
    internal int OptionRateCount => _optionRates.Values.Sum(rows => rows.Count);
    internal int OptionListCount => _optionList.Count;
    internal int LevelUpCount => _levelUps.Count;
    internal int GradeUpCount => _gradeUps.Count;
    internal bool GradeUpEnabled { get; private set; }

    internal IReadOnlyDictionary<int, GroupRow> Groups => _groups;
    internal IReadOnlyDictionary<int, ItemInfoRow> ItemInfos => _itemInfos;
    internal IReadOnlyDictionary<int, List<OptionRow>> ItemOptions => _itemOptions;
    internal IReadOnlyDictionary<int, List<OptionRateRow>> OptionRates => _optionRates;
    internal IReadOnlyDictionary<int, OptionListRow> OptionList => _optionList;
    internal IReadOnlyDictionary<int, LevelUpRow> LevelUps => _levelUps;
    internal IReadOnlyDictionary<int, GradeUpRow> GradeUps => _gradeUps;

    internal bool TryGetGroup(int id, out GroupRow row) => _groups.TryGetValue(id, out row!);
    internal bool TryGetItemInfo(int key, out ItemInfoRow row) => _itemInfos.TryGetValue(key, out row!);
    internal bool TryGetOptionList(int group, out OptionListRow row) => _optionList.TryGetValue(group, out row!);
    internal bool TryGetLevelUp(int level, out LevelUpRow row) => _levelUps.TryGetValue(level, out row!);
    internal bool TryGetGradeUp(int grade, out GradeUpRow row) => _gradeUps.TryGetValue(grade, out row!);

    internal static ArtifactSystemTable Load(string path, ServerLog? log)
    {
        try
        {
            ArtifactSystemTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ArtifactSystem] loaded groups={table.GroupCount} items={table.ItemInfoCount} " +
                $"options={table.ItemOptionCount} rates={table.OptionRateCount} " +
                $"optionList={table.OptionListCount} levelUps={table.LevelUpCount} " +
                $"gradeUps={table.GradeUpCount} enabled={table.GradeUpEnabled} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ArtifactSystem] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ArtifactSystemTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ArtifactSystem" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ArtifactSystem root element missing");

        var table = new ArtifactSystemTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "ArtifactGroup":
                    foreach (XElement group in section.Elements().Where(e => e.Name.LocalName == "Group"))
                    {
                        int id = AttrInt(group, "ID");
                        table._groups.TryAdd(id, new GroupRow(
                            id, AttrInt(group, "FullBonusOptionGroup"),
                            AttrInt(group, "iIndex") + (AttrInt(group, "iGroup") << 9),
                            Lower(AttrText(group, "FileInventorySlotInfo")),
                            Lower(AttrText(group, "FileShapesLevelInfo")),
                            AttrInt(group, "GFX_MSGID")));
                    }
                    break;
                case "ArtifactItemInfo":
                    foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
                    {
                        int key = AttrInt(info, "iIndex") + (AttrInt(info, "iGroup") << 9);
                        table._itemInfos.TryAdd(key, new ItemInfoRow(
                            key, AttrInt(info, "Group"), AttrInt(info, "Level"), AttrInt(info, "Color"),
                            AttrInt(info, "iGroup"), AttrInt(info, "iIndex"), AttrInt(info, "Rate"),
                            AttrInt(info, "IsBonusItem")));
                    }
                    break;
                case "ArtifactItemOptionInfo":
                    foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
                    {
                        int group = AttrInt(option, "Group");
                        if (!table._itemOptions.TryGetValue(group, out List<OptionRow>? rows))
                        {
                            rows = new List<OptionRow>();
                            table._itemOptions.Add(group, rows);
                        }
                        // 原生字面量是小写 unk1/unk2；XML 的 Unk1/Unk2 不匹配 ⇒ 0。
                        rows.Add(new OptionRow(
                            group, AttrInt(option, "Level"), AttrInt(option, "OptionIndex"),
                            AttrInt(option, "unk1"), AttrInt(option, "unk2"), AttrInt(option, "Rate")));
                    }
                    break;
                case "ArtifactItemOptionRateInfo":
                    foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
                    {
                        int group = AttrInt(info, "Group");
                        if (!table._optionRates.TryGetValue(group, out List<OptionRateRow>? rows))
                        {
                            rows = new List<OptionRateRow>();
                            table._optionRates.Add(group, rows);
                        }
                        rows.Add(new OptionRateRow(
                            group, AttrInt(info, "Level"), AttrInt(info, "RateOption1"),
                            AttrInt(info, "RateOption2"), AttrInt(info, "RateOption3")));
                    }
                    break;
                case "ArtifactOptionList":
                    foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
                    {
                        int group = AttrInt(option, "OptionGroup");
                        int[] levels = new int[10];
                        int[] rates = new int[10];
                        for (int i = 0; i < 10; i++)
                        {
                            levels[i] = AttrInt(option, $"OptionLevel{i}");
                            rates[i] = AttrInt(option, $"OptionRate{i}");
                        }
                        table._optionList.TryAdd(group, new OptionListRow(
                            group, AttrInt(option, "OptionIndex"), levels, rates,
                            AttrInt(option, "formulaID")));
                    }
                    break;
                case "ArtifactLevelUp":
                    foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
                    {
                        int level = AttrInt(info, "Level");
                        table._levelUps.TryAdd(level, new LevelUpRow(
                            level, AttrInt(info, "Rate"), AttrInt(info, "tGroup"),
                            AttrInt(info, "tIndex"), AttrInt(info, "tCount"),
                            AttrInt(info, "Unk0"), AttrInt(info, "Unk1"), AttrInt(info, "ReqMoney")));
                    }
                    break;
                case "ArtifactGradeUp":
                    table.GradeUpEnabled = AttrInt(section, "Enabled") != 0;
                    foreach (XElement info in section.Elements().Where(e => e.Name.LocalName == "Info"))
                    {
                        int[] types = new int[3];
                        int[] indexes = new int[3];
                        int[] counts = new int[3];
                        for (int i = 0; i < 3; i++)
                        {
                            types[i] = AttrInt(info, $"MaterialType{i}");
                            indexes[i] = AttrInt(info, $"MaterialIndex{i}");
                            counts[i] = AttrInt(info, $"MaterialCnt{i}");
                        }
                        int grade = AttrInt(info, "Grade");
                        table._gradeUps.TryAdd(grade, new GradeUpRow(
                            grade, AttrInt(info, "ID"), AttrInt(info, "Rate"),
                            types, indexes, counts, AttrInt(info, "ReqMoney")));
                    }
                    break;
            }
        }
        return table;
    }

    private static string AttrText(XElement element, string name) => element.Attribute(name)?.Value ?? string.Empty;

    private static string Lower(string value) => value.ToLowerInvariant();

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

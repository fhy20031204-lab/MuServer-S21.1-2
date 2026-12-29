using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// SocketSystemCombinationMixUpgrade.xml（原版 <c>sub_1404910F0</c>）—— 四容器：
///
/// <list type="bullet">
/// <item>CombinationMaterials/Combination → 键 ID（先入胜），9 个 int，ItemCat/ItemIndex
/// 合成 <c>ItemIndex+(ItemCat&lt;&lt;9)</c>；</item>
/// <item>CombinationRequirements/Combination → StartID..EndID-1 每个 ID 追加一条
/// {ID, ItemCatIndex, ItemLevel, ItemDurability, ItemCount}；</item>
/// <item>CombinationResult/Combination → 键 ID（先入胜），SlotRate1..5 缺属性时 255；</item>
/// <item>CombinationFail/Combination → 键 ID（先入胜），11 个字段。</item>
/// </list>
/// <para>装载前四容器全清；缺失属性按 0（SlotRate 例外见上）。</para>
/// </summary>
internal sealed class SocketSystemCombinationUpgradeTable
{
    internal const int MaxSlotRates = 5;
    internal const int DefaultSlotRate = 255;

    internal sealed record MaterialRow(
        int Id, int ItemCatIndex, int ItemMinLevel, int ItemMaxLevel,
        int ReqSkill, int ReqOption, int AllowNonEmptySocket, int MinSocketCount, int ReqMoney);

    internal sealed record RequirementRow(
        int Id, int ItemCatIndex, int ItemLevel, int ItemDurability, int ItemCount);

    internal sealed record ResultRow(
        int Id, int SuccessRate, int ItemCatIndex, int ItemLevel,
        int Skill, int SkillRate, int Luck, int LuckRate,
        int SlotCreateType, int[] SlotRates);

    internal sealed record FailRow(
        int Id, int FailType, int ItemCatIndex, int ItemLevel, int LevelDownValue,
        int ItemDurability, int Skill, int Option, int Luck, int ClearSockets, int SocketSlot);

    private readonly Dictionary<int, MaterialRow> _materials = new();
    private readonly Dictionary<int, List<RequirementRow>> _requirements = new();
    private readonly Dictionary<int, ResultRow> _results = new();
    private readonly Dictionary<int, FailRow> _fails = new();

    internal static SocketSystemCombinationUpgradeTable Empty { get; } = new();
    internal static SocketSystemCombinationUpgradeTable Current { get; private set; } = Empty;
    internal static void Install(SocketSystemCombinationUpgradeTable? table) => Current = table ?? Empty;

    internal int MaterialCount => _materials.Count;
    internal int RequirementKeyCount => _requirements.Count;
    internal int RequirementRecordCount => _requirements.Values.Sum(rows => rows.Count);
    internal int ResultCount => _results.Count;
    internal int FailCount => _fails.Count;
    internal IReadOnlyDictionary<int, MaterialRow> Materials => _materials;
    internal IReadOnlyDictionary<int, List<RequirementRow>> Requirements => _requirements;
    internal IReadOnlyDictionary<int, ResultRow> Results => _results;
    internal IReadOnlyDictionary<int, FailRow> Fails => _fails;

    internal bool TryGetMaterial(int id, out MaterialRow row) => _materials.TryGetValue(id, out row!);
    internal bool TryGetResult(int id, out ResultRow row) => _results.TryGetValue(id, out row!);
    internal bool TryGetFail(int id, out FailRow row) => _fails.TryGetValue(id, out row!);
    internal bool TryGetRequirements(int id, out IReadOnlyList<RequirementRow> rows)
    {
        if (_requirements.TryGetValue(id, out List<RequirementRow>? found)) { rows = found; return true; }
        rows = Array.Empty<RequirementRow>();
        return false;
    }

    internal static SocketSystemCombinationUpgradeTable Load(string path, ServerLog? log)
    {
        try
        {
            SocketSystemCombinationUpgradeTable table = Parse(File.ReadAllText(path));
            log?.Info($"[SocketSystemCombinationUpgrade] loaded materials={table.MaterialCount} " +
                $"requirementKeys={table.RequirementKeyCount} requirementRecords={table.RequirementRecordCount} " +
                $"results={table.ResultCount} fails={table.FailCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[SocketSystemCombinationUpgrade] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static SocketSystemCombinationUpgradeTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "SocketItemUpgrade" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("SocketItemUpgrade root element missing");

        var table = new SocketSystemCombinationUpgradeTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "CombinationMaterials":
                    ParseMaterials(table, section);
                    break;
                case "CombinationRequirements":
                    ParseRequirements(table, section);
                    break;
                case "CombinationResult":
                    ParseResults(table, section);
                    break;
                case "CombinationFail":
                    ParseFails(table, section);
                    break;
            }
        }
        return table;
    }

    private static void ParseMaterials(SocketSystemCombinationUpgradeTable table, XElement section)
    {
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "Combination"))
        {
            int id = AttrInt(element, "ID");
            table._materials.TryAdd(id, new MaterialRow(
                id,
                AttrInt(element, "ItemIndex") + (AttrInt(element, "ItemCat") << 9),
                AttrInt(element, "ItemMinLevel"), AttrInt(element, "ItemMaxLevel"),
                AttrInt(element, "ReqSkill"), AttrInt(element, "ReqOption"),
                AttrInt(element, "AllowNonEmptySocket"), AttrInt(element, "MinSocketCount"),
                AttrInt(element, "ReqMoney")));
        }
    }

    private static void ParseRequirements(SocketSystemCombinationUpgradeTable table, XElement section)
    {
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "Combination"))
        {
            int startId = AttrInt(element, "StartID");
            int endId = AttrInt(element, "EndID");
            int itemCatIndex = AttrInt(element, "ItemIndex") + (AttrInt(element, "ItemCat") << 9);
            int itemLevel = AttrInt(element, "ItemLevel");
            int itemDurability = AttrInt(element, "ItemDurability");
            int itemCount = AttrInt(element, "ItemCount");
            for (int id = startId; id < endId; id++)
            {
                if (!table._requirements.TryGetValue(id, out List<RequirementRow>? rows))
                {
                    rows = new List<RequirementRow>();
                    table._requirements.Add(id, rows);
                }
                rows.Add(new RequirementRow(id, itemCatIndex, itemLevel, itemDurability, itemCount));
            }
        }
    }

    private static void ParseResults(SocketSystemCombinationUpgradeTable table, XElement section)
    {
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "Combination"))
        {
            int id = AttrInt(element, "ID");
            int[] slotRates = new int[MaxSlotRates];
            for (int i = 0; i < MaxSlotRates; i++)
            {
                slotRates[i] = AttrIntOrDefault(element, $"SlotRate{i + 1}", DefaultSlotRate);
            }
            table._results.TryAdd(id, new ResultRow(
                id, AttrInt(element, "SuccessRate"),
                AttrInt(element, "ItemIndex") + (AttrInt(element, "ItemCat") << 9),
                AttrInt(element, "ItemLevel"), AttrInt(element, "Skill"), AttrInt(element, "SkillRate"),
                AttrInt(element, "Luck"), AttrInt(element, "LuckRate"),
                AttrInt(element, "SlotCreateType"), slotRates));
        }
    }

    private static void ParseFails(SocketSystemCombinationUpgradeTable table, XElement section)
    {
        foreach (XElement element in section.Elements().Where(e => e.Name.LocalName == "Combination"))
        {
            int id = AttrInt(element, "ID");
            table._fails.TryAdd(id, new FailRow(
                id, AttrInt(element, "FailType"),
                AttrInt(element, "ItemIndex") + (AttrInt(element, "ItemCat") << 9),
                AttrInt(element, "ItemLevel"), AttrInt(element, "LevelDownValue"),
                AttrInt(element, "ItemDurability"), AttrInt(element, "Skill"), AttrInt(element, "Option"),
                AttrInt(element, "Luck"), AttrInt(element, "ClearSockets"), AttrInt(element, "SocketSlot")));
        }
    }

    private static int AttrInt(XElement element, string name) => AttrIntOrDefault(element, name, 0);

    private static int AttrIntOrDefault(XElement element, string name, int fallback)
    {
        XAttribute? attribute = element.Attribute(name);
        if (attribute is null) { return fallback; }
        return int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
    }
}

using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// HarmonyRefinementOption.xml（原版 <c>sub_1402472C0</c>）—— 根名原拼写 <c>HarmonyRefinament</c>。
/// 根属性 OptionRate1/2/3、MaxBonusLevel；四节 Weapon/Staff/Armor/Books，每节
/// <c>&lt;Option Index OptionRate LowerRate LowerMax MediumRate MediumMax HigherRate HigherMax
/// MajorRate MajorMax Formula/&gt;</c>。
/// <para>记录 80B：Index/OptionRate + 四档 Rate/Max + Formula；<b>仅 Weapon 解析 Formula</b>
/// （其余节恒 0）。四节各建 map（键 Index，重复先入胜）；载入前清表；缺属性 = 0。</para>
/// </summary>
internal sealed class HarmonyRefinementTable
{
    internal enum Section
    {
        Weapon = 0,
        Staff = 1,
        Armor = 2,
        Books = 3,
    }

    internal sealed record OptionRow(
        int Index, int OptionRate, int LowerRate, int LowerMax, int MediumRate, int MediumMax,
        int HigherRate, int HigherMax, int MajorRate, int MajorMax, int Formula);

    private readonly Dictionary<int, OptionRow>[] _sections = [new(), new(), new(), new()];

    internal static HarmonyRefinementTable Empty { get; } = new();
    internal static HarmonyRefinementTable Current { get; private set; } = Empty;
    internal static void Install(HarmonyRefinementTable? table) => Current = table ?? Empty;

    internal int OptionRate1 { get; private set; }
    internal int OptionRate2 { get; private set; }
    internal int OptionRate3 { get; private set; }
    internal int MaxBonusLevel { get; private set; }
    internal int Count => _sections.Sum(section => section.Count);

    internal IReadOnlyDictionary<int, OptionRow> Rows(Section section) => _sections[(int)section];

    internal bool TryGet(Section section, int index, out OptionRow row) =>
        _sections[(int)section].TryGetValue(index, out row!);

    internal static HarmonyRefinementTable Load(string path, ServerLog? log)
    {
        try
        {
            HarmonyRefinementTable table = Parse(File.ReadAllText(path));
            log?.Info($"[HarmonyRefinement] loaded {table.Count} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[HarmonyRefinement] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static HarmonyRefinementTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "HarmonyRefinament" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("HarmonyRefinament root element missing");

        var table = new HarmonyRefinementTable
        {
            OptionRate1 = ParseInt(root.Attribute("OptionRate1")?.Value),
            OptionRate2 = ParseInt(root.Attribute("OptionRate2")?.Value),
            OptionRate3 = ParseInt(root.Attribute("OptionRate3")?.Value),
            MaxBonusLevel = ParseInt(root.Attribute("MaxBonusLevel")?.Value),
        };

        foreach ((string name, Section section) in new[]
                 {
                     ("Weapon", Section.Weapon), ("Staff", Section.Staff),
                     ("Armor", Section.Armor), ("Books", Section.Books),
                 })
        {
            XElement? element = root.Descendants(name).FirstOrDefault();
            if (element is null) { continue; }
            foreach (XElement option in element.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                int index = ParseInt(option.Attribute("Index")?.Value);
                var row = new OptionRow(
                    index,
                    ParseInt(option.Attribute("OptionRate")?.Value),
                    ParseInt(option.Attribute("LowerRate")?.Value),
                    ParseInt(option.Attribute("LowerMax")?.Value),
                    ParseInt(option.Attribute("MediumRate")?.Value),
                    ParseInt(option.Attribute("MediumMax")?.Value),
                    ParseInt(option.Attribute("HigherRate")?.Value),
                    ParseInt(option.Attribute("HigherMax")?.Value),
                    ParseInt(option.Attribute("MajorRate")?.Value),
                    ParseInt(option.Attribute("MajorMax")?.Value),
                    section == Section.Weapon ? ParseInt(option.Attribute("Formula")?.Value) : 0);
                table._sections[(int)section].TryAdd(index, row);
            }
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

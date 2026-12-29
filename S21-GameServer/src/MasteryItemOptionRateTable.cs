using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MasteryOptionRate.xml（原版 <c>sub_1402A6010</c>）—— map&lt;int, vector&lt;44B&gt;&gt;。
///
/// <para>键 = <c>Type + (Section &lt;&lt; 9)</c>；记录为 {Option1..Option6, BonusOption,
/// OptionRate, LuckRate, SkillRate}。装载前清空 map；同一键的多条 Option 追加
/// （不去重）。ItemInfo/@Name 与字段顺序无关，原版读入后丢弃。</para>
/// </summary>
internal sealed class MasteryItemOptionRateTable
{
    internal sealed record RateRow(
        int Option1, int Option2, int Option3, int Option4, int Option5, int Option6,
        int BonusOption, int OptionRate, int LuckRate, int SkillRate);

    private readonly Dictionary<int, List<RateRow>> _byItem = new();

    internal static MasteryItemOptionRateTable Empty { get; } = new();
    internal static MasteryItemOptionRateTable Current { get; private set; } = Empty;
    internal static void Install(MasteryItemOptionRateTable? table) => Current = table ?? Empty;

    internal int ItemCount => _byItem.Count;
    internal int OptionCount => _byItem.Values.Sum(rows => rows.Count);
    internal IReadOnlyDictionary<int, List<RateRow>> Items => _byItem;

    internal bool TryGetRows(int key, out IReadOnlyList<RateRow> rows)
    {
        if (_byItem.TryGetValue(key, out List<RateRow>? found)) { rows = found; return true; }
        rows = Array.Empty<RateRow>();
        return false;
    }

    internal static MasteryItemOptionRateTable Load(string path, ServerLog? log)
    {
        try
        {
            MasteryItemOptionRateTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MasteryItemOptionRate] loaded items={table.ItemCount} " +
                $"options={table.OptionCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MasteryItemOptionRate] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MasteryItemOptionRateTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MasteryOptionRate" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MasteryOptionRate root element missing");

        var table = new MasteryItemOptionRateTable();
        foreach (XElement item in root.Elements().Where(e => e.Name.LocalName == "ItemInfo"))
        {
            int key = AttrInt(item, "Type") + (AttrInt(item, "Section") << 9);
            if (!table._byItem.TryGetValue(key, out List<RateRow>? rows))
            {
                rows = new List<RateRow>();
                table._byItem.Add(key, rows);
            }

            foreach (XElement option in item.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                rows.Add(new RateRow(
                    AttrInt(option, "Option1"), AttrInt(option, "Option2"), AttrInt(option, "Option3"),
                    AttrInt(option, "Option4"), AttrInt(option, "Option5"), AttrInt(option, "Option6"),
                    AttrInt(option, "BonusOption"), AttrInt(option, "OptionRate"),
                    AttrInt(option, "LuckRate"), AttrInt(option, "SkillRate")));
            }
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// PentagramJewelOption.xml（原版 <c>sub_14040F4A0</c>）—— vector&lt;64B&gt;，每行 JewelInfo：
/// Index / ItemIndex / RankNumber / RankOption / RankOptionRate / Value0..10。
/// <para>载入前清空；push_back，无去重/无上限；缺属性 = 0。</para>
/// </summary>
internal sealed class PentagramJewelOptionTable
{
    internal sealed record Row(
        int Index, int ItemIndex, int RankNumber, int RankOption, int RankOptionRate, int[] Values);

    private readonly List<Row> _rows = [];

    internal static PentagramJewelOptionTable Empty { get; } = new();
    internal static PentagramJewelOptionTable Current { get; private set; } = Empty;
    internal static void Install(PentagramJewelOptionTable? table) => Current = table ?? Empty;

    internal int Count => _rows.Count;
    internal IReadOnlyList<Row> Rows => _rows;

    internal bool TryFind(int itemIndex, int rankNumber, int rankOption, out Row row)
    {
        foreach (Row candidate in _rows)
        {
            if (candidate.ItemIndex == itemIndex && candidate.RankNumber == rankNumber
                && candidate.RankOption == rankOption)
            {
                row = candidate;
                return true;
            }
        }

        row = null!;
        return false;
    }

    internal static PentagramJewelOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            PentagramJewelOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[PentagramJewelOption] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[PentagramJewelOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static PentagramJewelOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "PentagramJewelOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("PentagramJewelOption root element missing");

        var table = new PentagramJewelOptionTable();
        foreach (XElement element in root.Descendants("JewelInfo"))
        {
            int[] values = new int[11];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = ParseInt(element.Attribute($"Value{i}")?.Value);
            }

            table._rows.Add(new Row(
                ParseInt(element.Attribute("Index")?.Value),
                ParseInt(element.Attribute("ItemIndex")?.Value),
                ParseInt(element.Attribute("RankNumber")?.Value),
                ParseInt(element.Attribute("RankOption")?.Value),
                ParseInt(element.Attribute("RankOptionRate")?.Value),
                values));
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

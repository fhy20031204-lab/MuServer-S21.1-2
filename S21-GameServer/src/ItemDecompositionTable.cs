using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ItemDecomposition.xml（原版 <c>sub_140243790</c>）—— 44B/条的分解表。
///
/// <para>装载前先清空向量；根 <c>ItemDecomposition/Info</c> 每条按读取顺序追加，
/// 无键、无去重、无上限。字段顺序与原生 44B 记录一致：ItemKind、ItemBagMode、
/// AcquisitionCount、RateNormal、rIndexNormal、RateRare、rIndexRare、RateEpic、
/// rIndexEpic、NeedMoneyManual、NeedMoneyAuto。缺失属性按 0 处理。</para>
/// </summary>
internal sealed class ItemDecompositionTable
{
    internal sealed record Row(
        int ItemKind, int ItemBagMode, int AcquisitionCount,
        int RateNormal, int RIndexNormal, int RateRare, int RIndexRare,
        int RateEpic, int RIndexEpic, int NeedMoneyManual, int NeedMoneyAuto);

    private readonly List<Row> _rows = new();

    internal static ItemDecompositionTable Empty { get; } = new();
    internal static ItemDecompositionTable Current { get; private set; } = Empty;
    internal static void Install(ItemDecompositionTable? table) => Current = table ?? Empty;

    internal int Count => _rows.Count;
    internal IReadOnlyList<Row> Rows => _rows;
    internal bool TryGet(int index, out Row row)
    {
        if ((uint)index < (uint)_rows.Count) { row = _rows[index]; return true; }
        row = null!;
        return false;
    }

    /// <summary>按 XML <c>ItemKind</c> 查行（原生执行体按 <c>v14[0] == kind</c> 线性扫）。</summary>
    internal bool TryGetByKind(int itemKind, out Row row)
    {
        foreach (Row candidate in _rows)
        {
            if (candidate.ItemKind == itemKind)
            {
                row = candidate;
                return true;
            }
        }

        row = null!;
        return false;
    }

    internal static ItemDecompositionTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemDecompositionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemDecomposition] loaded rows={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemDecomposition] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemDecompositionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemDecomposition" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ItemDecomposition root element missing");

        var table = new ItemDecompositionTable();
        foreach (XElement element in root.Elements().Where(child => child.Name.LocalName == "Info"))
        {
            table._rows.Add(new Row(
                AttrInt(element, "ItemKind"),
                AttrInt(element, "ItemBagMode"),
                AttrInt(element, "AcquisitionCount"),
                AttrInt(element, "RateNormal"),
                AttrInt(element, "rIndexNormal"),
                AttrInt(element, "RateRare"),
                AttrInt(element, "rIndexRare"),
                AttrInt(element, "RateEpic"),
                AttrInt(element, "rIndexEpic"),
                AttrInt(element, "NeedMoneyManual"),
                AttrInt(element, "NeedMoneyAuto")));
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

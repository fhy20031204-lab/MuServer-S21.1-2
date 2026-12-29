using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// CollectItemCount.xml（原版 <c>sub_1401BC370</c>）—— map 键 <c>IType+(ISection&lt;&lt;9)</c>：
/// 值 {Index, MaxCollect, DropRate}。装载前整树清空；重复键先入胜；Name 丢弃。
/// </summary>
internal sealed class CollectItemCountTable
{
    internal sealed record Row(int Key, int Index, int MaxCollect, int DropRate);

    private readonly Dictionary<int, Row> _byKey = new();

    internal static CollectItemCountTable Empty { get; } = new();
    internal static CollectItemCountTable Current { get; private set; } = Empty;
    internal static void Install(CollectItemCountTable? table) => Current = table ?? Empty;

    internal int Count => _byKey.Count;
    internal IReadOnlyDictionary<int, Row> Rows => _byKey;
    internal bool TryGet(int key, out Row row) => _byKey.TryGetValue(key, out row!);

    internal static CollectItemCountTable Load(string path, ServerLog? log)
    {
        try
        {
            CollectItemCountTable table = Parse(File.ReadAllText(path));
            log?.Info($"[CollectItemCount] loaded rows={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[CollectItemCount] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static CollectItemCountTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "CollectItemCount" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("CollectItemCount root element missing");

        var table = new CollectItemCountTable();
        foreach (XElement item in root.Elements().Where(e => e.Name.LocalName == "Item"))
        {
            int key = AttrInt(item, "IType") + (AttrInt(item, "ISection") << 9);
            table._byKey.TryAdd(key, new Row(
                key, AttrInt(item, "Index"), AttrInt(item, "MaxCollect"), AttrInt(item, "DropRate")));
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

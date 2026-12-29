using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ItemEquipment.xml（原版 <c>sub_140244D30</c>）—— map&lt;int, 72B&gt; 装备 Buff 表。
///
/// <para>键 = <c>Type + (Section &lt;&lt; 9)</c>；记录 {BuffType, Value0, Value1,
/// 16 个职业标志 DW/DK/FE/MG/DL/SU/RF/GL/RW/SL/GC/KM/LM/IK/AL/CS}。
/// 装载前清空 map；重复键先入胜；缺失属性按 0；Name 原版读入后丢弃。</para>
/// </summary>
internal sealed class ItemEquipmentTable
{
    internal static readonly string[] ClassNames =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS",
    ];

    internal sealed record Row(
        int Key, int BuffType, int Value0, int Value1, int[] ClassFlags);

    private readonly Dictionary<int, Row> _byKey = new();

    internal static ItemEquipmentTable Empty { get; } = new();
    internal static ItemEquipmentTable Current { get; private set; } = Empty;
    internal static void Install(ItemEquipmentTable? table) => Current = table ?? Empty;

    internal int Count => _byKey.Count;
    internal IReadOnlyDictionary<int, Row> Rows => _byKey;

    internal bool TryGet(int key, out Row row) => _byKey.TryGetValue(key, out row!);

    internal static ItemEquipmentTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemEquipmentTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemEquipment] loaded rows={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemEquipment] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemEquipmentTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemEquipment" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ItemEquipment root element missing");

        var table = new ItemEquipmentTable();
        foreach (XElement item in root.Elements().Where(e => e.Name.LocalName == "Item"))
        {
            int key = AttrInt(item, "Type") + (AttrInt(item, "Section") << 9);
            int[] flags = ClassNames.Select(name => AttrInt(item, name)).ToArray();
            table._byKey.TryAdd(key, new Row(
                key, AttrInt(item, "BuffType"), AttrInt(item, "Value0"), AttrInt(item, "Value1"), flags));
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

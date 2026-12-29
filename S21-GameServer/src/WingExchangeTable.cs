using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// WingExchange.xml（原版 <c>sub_1404C2690</c>）—— Enabled + 三段动态表：
/// <list type="bullet">
/// <item>ExchangeHeader/Info：键 <c>(ISection&lt;&lt;9)|IType</c> → {ID, GainOptionCnt}。</item>
/// <item>ExchangeItemList/ExchangeHeaderItem@ID/Info：24B {HeaderID, Slot, packed, ILevel, Unk1, Unk2}。</item>
/// <item>ExchangeOptionList/ExchangeHeaderOption@ID/Info：48B
/// {HeaderID, Slot, Option1..4, OptionLevel1..4, OptionUnk1, OptionRate}。</item>
/// </list>
/// <para>各表以 HeaderID 追加；重复 Header 键先入胜；缺属性 = 0；Enabled 不阻止装载。</para>
/// </summary>
internal sealed class WingExchangeTable
{
    internal sealed record HeaderRow(int Id, int Key, int ItemSection, int ItemType, int GainOptionCnt);

    internal sealed record ItemRow(
        int HeaderId, int Slot, int Key, int ItemSection, int ItemType, int Level, int Unk1, int Unk2);

    internal sealed record OptionRow(
        int HeaderId, int Slot, int Option1, int OptionLevel1, int Option2, int OptionLevel2,
        int Option3, int OptionLevel3, int Option4, int OptionLevel4, int OptionUnk1, int OptionRate);

    private readonly Dictionary<int, HeaderRow> _headers = new();
    private readonly Dictionary<int, List<ItemRow>> _items = new();
    private readonly Dictionary<int, List<OptionRow>> _options = new();

    internal static WingExchangeTable Empty { get; } = new();
    internal static WingExchangeTable Current { get; private set; } = Empty;
    internal static void Install(WingExchangeTable? table) => Current = table ?? Empty;

    internal bool Enabled { get; private set; }
    internal int HeaderCount => _headers.Count;
    internal int ItemCount => _items.Values.Sum(rows => rows.Count);
    internal int OptionCount => _options.Values.Sum(rows => rows.Count);

    internal bool TryGetHeader(int itemCode, out HeaderRow row) => _headers.TryGetValue(itemCode, out row!);

    internal bool TryGetItems(int headerId, out IReadOnlyList<ItemRow> rows)
    {
        rows = Array.Empty<ItemRow>();
        if (!_items.TryGetValue(headerId, out List<ItemRow>? found)) { return false; }
        rows = found;
        return true;
    }

    internal bool TryGetOptions(int headerId, out IReadOnlyList<OptionRow> rows)
    {
        rows = Array.Empty<OptionRow>();
        if (!_options.TryGetValue(headerId, out List<OptionRow>? found)) { return false; }
        rows = found;
        return true;
    }

    internal static WingExchangeTable Load(string path, ServerLog? log)
    {
        try
        {
            WingExchangeTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[WingExchange] enabled={table.Enabled} headers={table.HeaderCount} " +
                $"items={table.ItemCount} options={table.OptionCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[WingExchange] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static WingExchangeTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "WingExchange" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("WingExchange root element missing");

        var table = new WingExchangeTable
        {
            Enabled = ParseInt(root.Attribute("Enabled")?.Value) != 0,
        };

        XElement? headerSection = root.Descendants("ExchangeHeader").FirstOrDefault();
        if (headerSection is not null)
        {
            foreach (XElement header in headerSection.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                int itemSection = ParseInt(header.Attribute("ISection")?.Value);
                int itemType = ParseInt(header.Attribute("IType")?.Value);
                int key = (itemSection << 9) | itemType;
                var row = new HeaderRow(
                    ParseInt(header.Attribute("ID")?.Value), key, itemSection, itemType,
                    ParseInt(header.Attribute("GainOptionCnt")?.Value));
                table._headers.TryAdd(key, row);
            }
        }

        foreach (XElement group in root.Descendants("ExchangeHeaderItem"))
        {
            int headerId = ParseInt(group.Attribute("ID")?.Value);
            foreach (XElement info in group.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                int itemSection = ParseInt(info.Attribute("ISection")?.Value);
                int itemType = ParseInt(info.Attribute("IType")?.Value);
                (table._items.TryGetValue(headerId, out List<ItemRow>? rows)
                    ? rows : table._items[headerId] = []).Add(new ItemRow(
                    headerId,
                    ParseInt(info.Attribute("Slot")?.Value),
                    (itemSection << 9) | itemType,
                    itemSection,
                    itemType,
                    ParseInt(info.Attribute("ILevel")?.Value),
                    ParseInt(info.Attribute("Unk1")?.Value),
                    ParseInt(info.Attribute("Unk2")?.Value)));
            }
        }

        foreach (XElement group in root.Descendants("ExchangeHeaderOption"))
        {
            int headerId = ParseInt(group.Attribute("ID")?.Value);
            foreach (XElement info in group.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                (table._options.TryGetValue(headerId, out List<OptionRow>? rows)
                    ? rows : table._options[headerId] = []).Add(new OptionRow(
                    headerId,
                    ParseInt(info.Attribute("Slot")?.Value),
                    ParseInt(info.Attribute("Option1")?.Value),
                    ParseInt(info.Attribute("OptionLevel1")?.Value),
                    ParseInt(info.Attribute("Option2")?.Value),
                    ParseInt(info.Attribute("OptionLevel2")?.Value),
                    ParseInt(info.Attribute("Option3")?.Value),
                    ParseInt(info.Attribute("OptionLevel3")?.Value),
                    ParseInt(info.Attribute("Option4")?.Value),
                    ParseInt(info.Attribute("OptionLevel4")?.Value),
                    ParseInt(info.Attribute("OptionUnk1")?.Value),
                    ParseInt(info.Attribute("OptionRate")?.Value)));
            }
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

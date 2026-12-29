using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ItemOption.xml（原版 <c>sub_14039CE70</c>）—— 11264 键 × 16 Type 槽的卓越选项目录。
///
/// <para>键 = <c>Section@Type &lt;&lt; 9 | Item@Index</c>；每个 Type 槽是
/// <c>{Index, Value, RequiereLevel, RequiereOption1..3, RequiereNewOption,
/// RequiereNewOptionEx}</c> 的追加向量（同键同槽不去重）。Section/Item/Option 的 Name 丢弃；
/// 属性缺失或空串按 0。原版对 key≥11264 与 Type≥16 无越界守卫（越界写内存），本实现丢弃越界项。</para>
/// </summary>
internal sealed class ItemOptionTable
{
    internal const int MaxKeys = 11264;
    internal const int MaxTypes = 16;

    internal sealed record OptionRec(
        int Index, int Value, int RequiereLevel, int RequiereOption1, int RequiereOption2,
        int RequiereOption3, int RequiereNewOption, int RequiereNewOptionEx);

    private sealed class KeySlot
    {
        internal readonly List<OptionRec>?[] Types = new List<OptionRec>?[MaxTypes];
    }

    private readonly Dictionary<int, KeySlot> _byKey = new();

    internal static ItemOptionTable Empty { get; } = new();
    internal static ItemOptionTable Current { get; private set; } = Empty;
    internal static void Install(ItemOptionTable? table) => Current = table ?? Empty;

    internal int KeyCount => _byKey.Count;
    internal int TypeCount { get; private set; }
    internal int ItemCount { get; private set; }
    internal int OptionCount { get; private set; }

    internal bool TryGetOptions(int key, int optionType, out IReadOnlyList<OptionRec> options)
    {
        if ((uint)optionType < MaxTypes && _byKey.TryGetValue(key, out KeySlot? slot)
            && slot.Types[optionType] is { } list)
        {
            options = list;
            return true;
        }
        options = Array.Empty<OptionRec>();
        return false;
    }

    internal bool ContainsKey(int key) => _byKey.ContainsKey(key);

    internal static ItemOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemOption] loaded types={table.TypeCount} items={table.ItemCount} " +
                $"options={table.OptionCount} keys={table.KeyCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ItemOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ItemOption root element missing");

        var table = new ItemOptionTable();
        foreach (XElement section in root.Elements().Where(e => e.Name.LocalName == "Section"))
        {
            int sectionType = AttrInt(section, "Type");
            table.TypeCount++;
            foreach (XElement item in section.Elements().Where(e => e.Name.LocalName == "Item"))
            {
                table.ItemCount++;
                int key = (sectionType << 9) + AttrInt(item, "Index");
                if ((uint)key >= MaxKeys) { continue; }
                if (!table._byKey.TryGetValue(key, out KeySlot? slot))
                {
                    slot = new KeySlot();
                    table._byKey.Add(key, slot);
                }
                foreach (XElement option in item.Elements().Where(e => e.Name.LocalName == "Option"))
                {
                    int type = AttrInt(option, "Type");
                    if ((uint)type >= MaxTypes) { continue; }
                    List<OptionRec> list = slot.Types[type] ??= new List<OptionRec>();
                    list.Add(new OptionRec(
                        AttrInt(option, "Index"), AttrInt(option, "Value"),
                        AttrInt(option, "RequiereLevel"), AttrInt(option, "RequiereOption1"),
                        AttrInt(option, "RequiereOption2"), AttrInt(option, "RequiereOption3"),
                        AttrInt(option, "RequiereNewOption"), AttrInt(option, "RequiereNewOptionEx")));
                    table.OptionCount++;
                }
            }
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

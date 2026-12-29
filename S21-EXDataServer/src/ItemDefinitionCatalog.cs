using System.Xml.Linq;

namespace MuServer.EXDataServer;

// 8CA0 / CFC0: only the classification fields consumed by settlement are retained.
internal sealed class ItemDefinitionCatalog
{
    internal readonly record struct Definition(int ItemGroup, int KindA);
    private readonly Dictionary<int, Definition> _items = new();
    public int Count => _items.Count;
    public Definition? Find(int key) => _items.TryGetValue(key, out var value) ? value : null;

    public static ItemDefinitionCatalog Load(string path)
    {
        var catalog = new ItemDefinitionCatalog();
        if (!File.Exists(path)) { return catalog; }
        var document = XDocument.Load(path);
        foreach (var section in document.Descendants("Section"))
        {
            if (!int.TryParse((string?)section.Attribute("Index"), out int group)) { continue; }
            foreach (var item in section.Elements("Item"))
            {
                if (!int.TryParse((string?)item.Attribute("Index"), out int index)) { continue; }
                if (group < 0 || group >= 22 || index < 0 || index >= 512) { continue; }
                catalog._items[group * 512 + index] = new(
                    (int?)item.Attribute("ItemGroup") ?? 0, (int?)item.Attribute("KindA") ?? 0);
            }
        }
        return catalog;
    }

    // 1CA00:301-306, 19F30: item key from the persisted 25-byte item, not a flag.
    public static int ItemKey(ReadOnlySpan<byte> item) => item.Length < 10 ? -1
        : item[0] | ((item[7] & 0x80) << 1) | ((item[9] & 0xF0) << 5) | ((item[9] & 1) << 13);
}

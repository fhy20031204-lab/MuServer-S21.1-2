using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// SetItemOption.xml（原版 <c>sub_140456BF0</c>）—— 1000 行 × 324B 套装加成表：
///
/// <para>Index 直接寻址（0..999；越界整行丢弃，重复 Index 后入覆盖）。行内：
/// 6 组 × 2 对 <c>Option{d}_{j}/Value{d}_{j}</c>（12 对）、10 对
/// <c>FullOption{d}/FullValue{d}</c>、10 对 <c>Legendary_FullOption{d}/Legendary_FullValue{d}</c>。
/// Name 保留（strcpy_s 截到 63 字符）；属性缺失按 0。装载前 1000 行的 Index 标记重置为 −1。</para>
/// </summary>
internal sealed class SetItemOptionTable
{
    internal const int MaxRows = 1000;

    internal readonly record struct Pair(int Option, int Value);
    internal sealed record Row(int Index, string Name, Pair[] Slots, Pair[] Full, Pair[] Legendary);

    private readonly Row?[] _rows = new Row?[MaxRows];

    internal static SetItemOptionTable Empty { get; } = new();
    internal static SetItemOptionTable Current { get; private set; } = Empty;
    internal static void Install(SetItemOptionTable? table) => Current = table ?? Empty;

    internal int Count { get; private set; }
    internal bool TryGet(int index, out Row row)
    {
        if ((uint)index < MaxRows && _rows[index] is { } found) { row = found; return true; }
        row = null!;
        return false;
    }

    internal static SetItemOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            SetItemOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[SetItemOption] loaded rows={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[SetItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static SetItemOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "SetItemOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("SetItemOption root element missing");

        var table = new SetItemOptionTable();
        foreach (XElement option in root.Elements().Where(e => e.Name.LocalName == "Option"))
        {
            int index = AttrInt(option, "Index");
            if ((uint)index >= MaxRows) { continue; }
            Pair[] slots = new Pair[12];
            for (int d = 1; d <= 6; d++)
            {
                for (int j = 0; j < 2; j++)
                {
                    slots[(d - 1) * 2 + j] = new Pair(
                        AttrInt(option, $"Option{d}_{j}"), AttrInt(option, $"Value{d}_{j}"));
                }
            }
            Pair[] full = new Pair[10];
            Pair[] legendary = new Pair[10];
            for (int d = 1; d <= 10; d++)
            {
                full[d - 1] = new Pair(AttrInt(option, $"FullOption{d}"), AttrInt(option, $"FullValue{d}"));
                legendary[d - 1] = new Pair(
                    AttrInt(option, $"Legendary_FullOption{d}"), AttrInt(option, $"Legendary_FullValue{d}"));
            }
            string name = option.Attribute("Name")?.Value ?? string.Empty;
            if (name.Length > 63) { name = name[..63]; }
            table._rows[index] = new Row(index, name, slots, full, legendary);
        }
        table.Count = table._rows.Count(row => row is not null);
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

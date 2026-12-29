using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MuunAddOption.xml（原版 <c>sub_1403E63E0</c>）—— 20 个 OptionType，每组一条 <c>vector&lt;40B&gt;</c>。
/// 记录：<c>+0 OptionType / +4 MinLevel / +8 MaxLevel / +12 AddOptionType / +16..+36 OptionValue0..5</c>。
/// <para>键 = OptionType 直索引；重复追加；≥20 原版记 <c>Add option Type overflow</c> 后放弃余下行；
/// 缺属性 = 0。查询取首条 Min≤level≤Max（−1 无界）。</para>
/// </summary>
internal sealed class MuunAddOptionTable
{
    internal const int TypeCapacity = 20;
    internal const int ValueCount = 6;

    internal sealed record Row(
        int OptionType, int MinLevel, int MaxLevel, int AddOptionType, int[] Values);

    private readonly List<Row>?[] _types = new List<Row>?[TypeCapacity];

    internal static MuunAddOptionTable Empty { get; } = new();
    internal static MuunAddOptionTable Current { get; private set; } = Empty;
    internal static void Install(MuunAddOptionTable? table) => Current = table ?? Empty;

    internal int TypeCount => _types.Count(type => type is { Count: > 0 });
    internal int RowCount => _types.Sum(type => type?.Count ?? 0);

    internal bool TryGet(int optionType, int level, out Row row)
    {
        row = null!;
        if ((uint)optionType >= TypeCapacity || _types[optionType] is not { } rows) { return false; }
        foreach (Row candidate in rows)
        {
            if (candidate.MinLevel != -1 && level < candidate.MinLevel) { continue; }
            if (candidate.MaxLevel != -1 && level > candidate.MaxLevel) { continue; }
            row = candidate;
            return true;
        }

        return false;
    }

    internal static MuunAddOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            MuunAddOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MuunAddOption] loaded {table.TypeCount} types / {table.RowCount} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MuunAddOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MuunAddOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MuunAddOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MuunAddOption root element missing");

        var table = new MuunAddOptionTable();
        foreach (XElement element in root.Descendants("Info"))
        {
            int optionType = ParseInt(element, "OptionType");
            if ((uint)optionType >= TypeCapacity)
            {
                break;
            }

            int[] values = new int[ValueCount];
            for (int i = 0; i < ValueCount; i++)
            {
                values[i] = ParseInt(element, $"OptionValue{i}");
            }

            (table._types[optionType] ??= []).Add(new Row(
                optionType,
                ParseInt(element, "MinLevel"),
                ParseInt(element, "MaxLevel"),
                ParseInt(element, "AddOptionType"),
                values));
        }

        return table;
    }

    private static int ParseInt(XElement element, string attribute) =>
        int.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? value : 0;
}

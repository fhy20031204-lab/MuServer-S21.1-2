using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MuunOption.xml（原版 <c>sub_1403E4D50</c>）—— 200 个 OptionGroup，每组一条 <c>vector&lt;60B&gt;</c>。
/// 记录：<c>+0 Group / +4 Type / +8 MinLevel / +12 MaxLevel / +16..+36 OptionValue0..5 /
/// +40 Option1_ConditionType / +44 Val1 / +48 Val2 / +52 Option2_ConditionType / +56 Option2_ConditionVal1</c>。
/// <para>键 = OptionGroup 直索引；重复组追加；Group &lt;0 或 ≥200 原版记
/// <c>muun option group overflow</c> 后放弃余下行。缺属性 = 0。查询取首条 Min≤level≤Max（−1 无界）。</para>
/// </summary>
internal sealed class MuunOptionTable
{
    internal const int GroupCapacity = 200;
    internal const int ValueCount = 6;

    internal sealed record Row(
        int Group, int OptionType, int MinLevel, int MaxLevel, int[] Values,
        int Option1ConditionType, int Option1ConditionVal1, int Option1ConditionVal2,
        int Option2ConditionType, int Option2ConditionVal1);

    private readonly List<Row>?[] _groups = new List<Row>?[GroupCapacity];

    internal static MuunOptionTable Empty { get; } = new();
    internal static MuunOptionTable Current { get; private set; } = Empty;
    internal static void Install(MuunOptionTable? table) => Current = table ?? Empty;

    internal int GroupCount => _groups.Count(group => group is { Count: > 0 });
    internal int RowCount => _groups.Sum(group => group?.Count ?? 0);

    internal bool TryGet(int group, int level, out Row row)
    {
        row = null!;
        if ((uint)group >= GroupCapacity || _groups[group] is not { } rows) { return false; }
        foreach (Row candidate in rows)
        {
            if (candidate.MinLevel != -1 && level < candidate.MinLevel) { continue; }
            if (candidate.MaxLevel != -1 && level > candidate.MaxLevel) { continue; }
            row = candidate;
            return true;
        }

        return false;
    }

    internal static MuunOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            MuunOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MuunOption] loaded {table.GroupCount} groups / {table.RowCount} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MuunOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MuunOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MuunOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MuunOption root element missing");

        var table = new MuunOptionTable();
        foreach (XElement element in root.Descendants("Info"))
        {
            int group = ParseInt(element, "OptionGroup");
            if ((uint)group >= GroupCapacity)
            {
                // 原版：group overflow 记日志后放弃余下行，但已装载的前缀保留。
                break;
            }

            int[] values = new int[ValueCount];
            for (int i = 0; i < ValueCount; i++)
            {
                values[i] = ParseInt(element, $"OptionValue{i}");
            }

            (table._groups[group] ??= []).Add(new Row(
                group,
                ParseInt(element, "OptionType"),
                ParseInt(element, "MinLevel"),
                ParseInt(element, "MaxLevel"),
                values,
                ParseInt(element, "Option1_ConditionType"),
                ParseInt(element, "Option1_ConditionVal1"),
                ParseInt(element, "Option1_ConditionVal2"),
                ParseInt(element, "Option2_ConditionType"),
                ParseInt(element, "Option2_ConditionVal1")));
        }

        return table;
    }

    private static int ParseInt(XElement element, string attribute) =>
        int.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? value : 0;
}

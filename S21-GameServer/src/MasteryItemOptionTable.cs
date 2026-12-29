using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// MasteryOption.xml（原版 <c>sub_1402A53D0</c>）—— 大师系统三张无键向量。
///
/// <list type="bullet">
/// <item>OptionList/Option → 12B {Group, Index, Value}，按 XML 顺序追加；</item>
/// <item>BonusOptionList/Option → 同一 12B 记录（原版无读者，仍按原生装载）；</item>
/// <item>OptionDrop/Option → 16B {Group, Index, ParentIndex, Rate}，追加。</item>
/// </list>
/// <para>装载前清空三向量；Name 属性原版读入后丢弃；缺失属性按 0。</para>
/// </summary>
internal sealed class MasteryItemOptionTable
{
    internal sealed record OptionRow(int Group, int Index, int Value);
    internal sealed record DropRow(int Group, int Index, int ParentIndex, int Rate);

    private readonly List<OptionRow> _options = new();
    private readonly List<OptionRow> _bonusOptions = new();
    private readonly List<DropRow> _optionDrops = new();

    internal static MasteryItemOptionTable Empty { get; } = new();
    internal static MasteryItemOptionTable Current { get; private set; } = Empty;
    internal static void Install(MasteryItemOptionTable? table) => Current = table ?? Empty;

    internal int OptionCount => _options.Count;
    internal int BonusOptionCount => _bonusOptions.Count;
    internal int OptionDropCount => _optionDrops.Count;
    internal IReadOnlyList<OptionRow> Options => _options;
    internal IReadOnlyList<OptionRow> BonusOptions => _bonusOptions;
    internal IReadOnlyList<DropRow> OptionDrops => _optionDrops;

    /// <summary>
    /// 原版 <c>sub_1402A8750</c> / <c>sub_1402A86E0</c> 的选项查表：在
    /// <c>OptionList</c> 向量里线性取**第一条** <c>Group == group ∧ Index == index</c> 的行
    /// （原版 <c>qword_148AA26A0..qword_148AA26A8</c> 顺序扫描，先到先得）。
    /// </summary>
    internal bool TryGetOption(int group, int index, out int value)
    {
        foreach (OptionRow row in _options)
        {
            if (row.Group == group && row.Index == index)
            {
                value = row.Value;
                return true;
            }
        }

        value = 0;
        return false;
    }

    internal static MasteryItemOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            MasteryItemOptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[MasteryItemOption] loaded options={table.OptionCount} " +
                $"bonus={table.BonusOptionCount} drops={table.OptionDropCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[MasteryItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MasteryItemOptionTable Parse(string content)
    {
        // 部署件注释含连续 '-'（`<!------...-->`），严格 XML 不允许；原版解析器忽略注释。
        XDocument document = XDocument.Parse(
            Regex.Replace(content, "<!--.*?-->", string.Empty, RegexOptions.Singleline), LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "MasteryOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("MasteryOption root element missing");

        var table = new MasteryItemOptionTable();
        foreach (XElement section in root.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "OptionList":
                    foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
                    {
                        table._options.Add(new OptionRow(
                            AttrInt(option, "Group"), AttrInt(option, "Index"), AttrInt(option, "Value")));
                    }
                    break;
                case "BonusOptionList":
                    foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
                    {
                        table._bonusOptions.Add(new OptionRow(
                            AttrInt(option, "Group"), AttrInt(option, "Index"), AttrInt(option, "Value")));
                    }
                    break;
                case "OptionDrop":
                    foreach (XElement option in section.Elements().Where(e => e.Name.LocalName == "Option"))
                    {
                        table._optionDrops.Add(new DropRow(
                            AttrInt(option, "Group"), AttrInt(option, "Index"),
                            AttrInt(option, "ParentIndex"), AttrInt(option, "Rate")));
                    }
                    break;
            }
        }
        return table;
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : 0;
}

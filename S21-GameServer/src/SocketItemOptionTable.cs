using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// SocketItemOption.xml（原版 <c>sub_14048AA90</c>）—— 三段独立的 50 槽表，槽号 = XML <c>Index</c>，
/// 原版门限 <c>Index ≤ 0x31</c>（&gt;49 直接跳过，不报错）。
///
/// <para>记录布局（伪码逐字段写点）：</para>
/// <list type="bullet">
/// <item><b>SocketItemOptionSettings</b> 352B：Index/Element/Level/Rate + Value1..20 + Name[256]</item>
/// <item><b>SocketBonusSettings</b> 296B：Index/SubIndex/MinItemSection/MaxItemSection/Value +
/// ReqOptionType1..5 + Name[256]</item>
/// <item><b>SpecialOptionSettings</b> 288B：Index/Value + ReqOptionTypeCount1..6 + Name[256]</item>
/// </list>
/// <para>三段各自 <c>memset(0)</c> 后按属性填；缺属性 ⇒ 0 / 空名。原版不清整表（.bss 零初值）。</para>
/// </summary>
internal sealed class SocketItemOptionTable
{
    internal const int SlotCount = 50;
    internal const int NameLength = 256;
    internal const int ValueCount = 20;
    internal const int BonusRequirementCount = 5;
    internal const int SpecialRequirementCount = 6;

    internal sealed record OptionRow(
        int Index, int Element, int Level, int Rate, int[] Values, string Name);

    internal sealed record BonusRow(
        int Index, int SubIndex, int MinItemSection, int MaxItemSection, int Value,
        int[] RequiredOptionTypes, string Name);

    internal sealed record SpecialRow(
        int Index, int Value, int[] RequiredOptionTypeCounts, string Name);

    private readonly OptionRow?[] _options = new OptionRow?[SlotCount];
    private readonly BonusRow?[] _bonuses = new BonusRow?[SlotCount];
    private readonly SpecialRow?[] _specials = new SpecialRow?[SlotCount];

    internal static SocketItemOptionTable Empty { get; } = new();
    internal static SocketItemOptionTable Current { get; private set; } = Empty;

    internal int OptionCount { get; private set; }
    internal int BonusCount { get; private set; }
    internal int SpecialCount { get; private set; }

    internal static void Install(SocketItemOptionTable? table) => Current = table ?? Empty;

    internal bool TryGetOption(int index, out OptionRow row)
    {
        row = null!;
        if ((uint)index >= SlotCount || _options[index] is not { } found) { return false; }
        row = found;
        return true;
    }

    internal bool TryGetBonus(int index, out BonusRow row)
    {
        row = null!;
        if ((uint)index >= SlotCount || _bonuses[index] is not { } found) { return false; }
        row = found;
        return true;
    }

    internal bool TryGetSpecial(int index, out SpecialRow row)
    {
        row = null!;
        if ((uint)index >= SlotCount || _specials[index] is not { } found) { return false; }
        row = found;
        return true;
    }

    internal static SocketItemOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            SocketItemOptionTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[SocketItemOption] loaded option={table.OptionCount} bonus={table.BonusCount} " +
                $"special={table.SpecialCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[SocketItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static SocketItemOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "SocketItemOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("SocketItemOption root element missing");

        var table = new SocketItemOptionTable();
        XElement? optionSettings = FindSection(root, "SocketItemOptionSettings");
        XElement? bonusSettings = FindSection(root, "SocketBonusSettings");
        XElement? specialSettings = FindSection(root, "SpecialOptionSettings");

        if (optionSettings is not null)
        {
            foreach (XElement element in optionSettings.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                int index = ParseInt(element, "Index");
                if ((uint)index >= SlotCount) { continue; }
                int[] values = new int[ValueCount];
                for (int i = 0; i < ValueCount; i++)
                {
                    values[i] = ParseInt(element, $"Value{i + 1}");
                }

                if (table._options[index] is null) { table.OptionCount++; }
                table._options[index] = new OptionRow(
                    index,
                    ParseInt(element, "Element"),
                    ParseInt(element, "Level"),
                    ParseInt(element, "Rate"),
                    values,
                    element.Attribute("Name")?.Value ?? string.Empty);
            }
        }

        if (bonusSettings is not null)
        {
            foreach (XElement element in bonusSettings.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                int index = ParseInt(element, "Index");
                if ((uint)index >= SlotCount) { continue; }
                int[] requirements = new int[BonusRequirementCount];
                for (int i = 0; i < BonusRequirementCount; i++)
                {
                    requirements[i] = ParseInt(element, $"ReqOptionType{i + 1}");
                }

                if (table._bonuses[index] is null) { table.BonusCount++; }
                table._bonuses[index] = new BonusRow(
                    index,
                    ParseInt(element, "SubIndex"),
                    ParseInt(element, "MinItemSection"),
                    ParseInt(element, "MaxItemSection"),
                    ParseInt(element, "Value"),
                    requirements,
                    element.Attribute("Name")?.Value ?? string.Empty);
            }
        }

        if (specialSettings is not null)
        {
            foreach (XElement element in specialSettings.Elements().Where(e => e.Name.LocalName == "Option"))
            {
                int index = ParseInt(element, "Index");
                if ((uint)index >= SlotCount) { continue; }
                int[] counts = new int[SpecialRequirementCount];
                for (int i = 0; i < SpecialRequirementCount; i++)
                {
                    counts[i] = ParseInt(element, $"ReqOptionTypeCount{i + 1}");
                }

                if (table._specials[index] is null) { table.SpecialCount++; }
                table._specials[index] = new SpecialRow(
                    index,
                    ParseInt(element, "Value"),
                    counts,
                    element.Attribute("Name")?.Value ?? string.Empty);
            }
        }

        return table;
    }

    private static XElement? FindSection(XElement root, string name) =>
        root.Descendants(name).FirstOrDefault();

    private static int ParseInt(XElement element, string attribute) =>
        int.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? value : 0;
}

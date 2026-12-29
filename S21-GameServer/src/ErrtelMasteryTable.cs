using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ErrtelMastery.xml（原版 <c>sub_140207ED0</c>）—— 两张表：
/// <list type="bullet">
/// <item>ErrtelSetOptionRate/Rate：键 <c>Type+(Section&lt;&lt;9)</c> → {Section, Index0/Rate0..2}</item>
/// <item>ErrtelSetOption/OptionInfo：键 Index → {Index, IndexA0/ValueA0..2, IndexB0/ValueB0..2}；
/// Name 原版读入后丢弃</item>
/// </list>
/// <para>缺省全 0；重复键先入胜；无业务上限。</para>
/// </summary>
internal sealed class ErrtelMasteryTable
{
    internal sealed record RateRow(
        int Key, int Section, int Type, int[] Indexes, int[] Rates);

    internal sealed record OptionRow(
        int Index, int[] IndexA, int[] ValueA, int[] IndexB, int[] ValueB);

    private readonly Dictionary<int, RateRow> _rates = new();
    private readonly Dictionary<int, OptionRow> _options = new();

    internal static ErrtelMasteryTable Empty { get; } = new();
    internal static ErrtelMasteryTable Current { get; private set; } = Empty;
    internal static void Install(ErrtelMasteryTable? table) => Current = table ?? Empty;

    internal int RateCount => _rates.Count;
    internal int OptionCount => _options.Count;
    internal IReadOnlyDictionary<int, RateRow> Rates => _rates;
    internal IReadOnlyDictionary<int, OptionRow> Options => _options;

    internal bool TryGetRate(int key, out RateRow row) => _rates.TryGetValue(key, out row!);
    internal bool TryGetOption(int index, out OptionRow row) => _options.TryGetValue(index, out row!);

    internal static ErrtelMasteryTable Load(string path, ServerLog? log)
    {
        try
        {
            ErrtelMasteryTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ErrtelMastery] loaded rates={table.RateCount} options={table.OptionCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ErrtelMastery] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ErrtelMasteryTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ErrtelMastery" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ErrtelMastery root element missing");

        var table = new ErrtelMasteryTable();
        XElement? rateSection = root.Descendants("ErrtelSetOptionRate").FirstOrDefault();
        if (rateSection is not null)
        {
            foreach (XElement element in rateSection.Descendants("Rate"))
            {
                int section = ParseInt(element.Attribute("Section")?.Value);
                int type = ParseInt(element.Attribute("Type")?.Value);
                int key = type + (section << 9);
                int[] indexes = new int[3];
                int[] rates = new int[3];
                for (int i = 0; i < 3; i++)
                {
                    indexes[i] = ParseInt(element.Attribute($"Index{i}")?.Value);
                    rates[i] = ParseInt(element.Attribute($"Rate{i}")?.Value);
                }

                table._rates.TryAdd(key, new RateRow(key, section, type, indexes, rates));
            }
        }

        XElement? optionSection = root.Descendants("ErrtelSetOption").FirstOrDefault();
        if (optionSection is not null)
        {
            foreach (XElement element in optionSection.Descendants("OptionInfo"))
            {
                int index = ParseInt(element.Attribute("Index")?.Value);
                int[] indexA = new int[3];
                int[] valueA = new int[3];
                int[] indexB = new int[3];
                int[] valueB = new int[3];
                for (int i = 0; i < 3; i++)
                {
                    indexA[i] = ParseInt(element.Attribute($"IndexA{i}")?.Value);
                    valueA[i] = ParseInt(element.Attribute($"ValueA{i}")?.Value);
                    indexB[i] = ParseInt(element.Attribute($"IndexB{i}")?.Value);
                    valueB[i] = ParseInt(element.Attribute($"ValueB{i}")?.Value);
                }

                table._options.TryAdd(index, new OptionRow(index, indexA, valueA, indexB, valueB));
            }
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

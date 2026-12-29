using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// PentagramOption.xml（原版 <c>sub_14040E8F0</c>）—— 两张表：
/// <list type="bullet">
/// <item>OptionList/Pentagram：键 <c>Type*512+Index</c> → 64B {Key, OptionNum1..7}</item>
/// <item>OptionSetting/Errtel：键 OptionNum → 104B {OptionNum, Value, Type1..5, Rank1..5, Level1..5}</item>
/// </list>
/// <para>载入前清两表；重复键先入胜；缺属性 = 0；无上限。</para>
/// </summary>
internal sealed class PentagramOptionTable
{
    internal sealed record PentagramRow(
        int Key, int Type, int Index, int[] OptionNums);

    /// <summary>Errtel 行。<c>Type1..5</c> 是**五元组下标 0..4**（指向背包槽 236 记录
    /// <c>+255+Type</c> 的元素选项号），不是背包槽号；<c>Rank1..5</c>/<c>Level1..5</c> 是
    /// 对应元素选项的门（原生 <c>sub_1404103E0</c> R199 复核）。</summary>
    internal sealed record ErrtelRow(
        int OptionNum, int Value, int[] Types, int[] Ranks, int[] Levels);

    private readonly Dictionary<int, PentagramRow> _pentagrams = new();
    private readonly Dictionary<int, ErrtelRow> _errtels = new();

    internal static PentagramOptionTable Empty { get; } = new();
    internal static PentagramOptionTable Current { get; private set; } = Empty;
    internal static void Install(PentagramOptionTable? table) => Current = table ?? Empty;

    internal int PentagramCount => _pentagrams.Count;
    internal int ErrtelCount => _errtels.Count;
    internal IReadOnlyDictionary<int, PentagramRow> Pentagrams => _pentagrams;
    internal IReadOnlyDictionary<int, ErrtelRow> Errtels => _errtels;

    internal bool TryGetPentagram(int key, out PentagramRow row) => _pentagrams.TryGetValue(key, out row!);
    internal bool TryGetErrtel(int optionNum, out ErrtelRow row) => _errtels.TryGetValue(optionNum, out row!);

    internal static PentagramOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            PentagramOptionTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[PentagramOption] loaded pentagram={table.PentagramCount} errtel={table.ErrtelCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[PentagramOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static PentagramOptionTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "PentagramOption" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("PentagramOption root element missing");

        var table = new PentagramOptionTable();
        XElement? optionList = root.Descendants("OptionList").FirstOrDefault();
        if (optionList is not null)
        {
            foreach (XElement element in optionList.Descendants("Pentagram"))
            {
                int type = ParseInt(element.Attribute("Type")?.Value);
                int index = ParseInt(element.Attribute("Index")?.Value);
                int key = type * 512 + index;
                int[] optionNums = new int[7];
                for (int i = 0; i < optionNums.Length; i++)
                {
                    optionNums[i] = ParseInt(element.Attribute($"OptionNum{i + 1}")?.Value);
                }

                table._pentagrams.TryAdd(key, new PentagramRow(key, type, index, optionNums));
            }
        }

        XElement? optionSetting = root.Descendants("OptionSetting").FirstOrDefault();
        if (optionSetting is not null)
        {
            foreach (XElement element in optionSetting.Descendants("Errtel"))
            {
                int optionNum = ParseInt(element.Attribute("OptionNum")?.Value);
                int[] types = new int[5];
                int[] ranks = new int[5];
                int[] levels = new int[5];
                for (int i = 0; i < 5; i++)
                {
                    types[i] = ParseInt(element.Attribute($"Type{i + 1}")?.Value);
                    ranks[i] = ParseInt(element.Attribute($"Rank{i + 1}")?.Value);
                    levels[i] = ParseInt(element.Attribute($"Level{i + 1}")?.Value);
                }

                table._errtels.TryAdd(optionNum, new ErrtelRow(
                    optionNum, ParseInt(element.Attribute("Value")?.Value), types, ranks, levels));
            }
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

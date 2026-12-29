using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ElementalItemRefinemenMixRate.xml（原版 <c>sub_1402FB440</c>）—— 根 <c>ElementalItemRefinemen</c>：
/// <list type="bullet">
/// <item>RankUpgrade(MaxRank) + Info(Rank/Money)：map 键 Rank；MaxRank 仅 &gt;4 采用，否则 5。</item>
/// <item>LevelUp + Info(Level/Money/Rate0..4/ElementalRune0..4)：map 键 Level。</item>
/// <item>SpecialLevelUp(Enabled) + Info(Level/Rate0..4)：map 键 Level。</item>
/// <item>ErrtelRate + Info(Index/Rate)：按文件顺序追加，不去重。</item>
/// </list>
/// <para>四容器载入前清空；重复键先入胜；缺属性 = 0。</para>
/// </summary>
internal sealed class ElementalItemRefinemenMixRateTable
{
    internal const int RuneCount = 5;

    internal sealed record RankRow(int Rank, int Money, int MaxRank);

    internal sealed record LevelRow(int Level, int Money, int[] Runes, int[] Rates);

    internal sealed record SpecialRow(int Level, int[] Rates);

    internal readonly record struct ErrtelRow(int Index, int Rate);

    private readonly Dictionary<int, RankRow> _ranks = new();
    private readonly Dictionary<int, LevelRow> _levels = new();
    private readonly Dictionary<int, SpecialRow> _specials = new();
    private readonly List<ErrtelRow> _errtels = [];

    internal static ElementalItemRefinemenMixRateTable Empty { get; } = new();
    internal static ElementalItemRefinemenMixRateTable Current { get; private set; } = Empty;
    internal static void Install(ElementalItemRefinemenMixRateTable? table) => Current = table ?? Empty;

    internal bool SpecialEnabled { get; private set; }
    internal int RankCount => _ranks.Count;
    internal int LevelCount => _levels.Count;
    internal int SpecialCount => _specials.Count;
    internal int ErrtelCount => _errtels.Count;
    internal IReadOnlyList<ErrtelRow> ErrtelRates => _errtels;

    internal bool TryGetRank(int rank, out RankRow row) => _ranks.TryGetValue(rank, out row!);
    internal bool TryGetLevel(int level, out LevelRow row) => _levels.TryGetValue(level, out row!);
    internal bool TryGetSpecial(int level, out SpecialRow row) => _specials.TryGetValue(level, out row!);

    internal static ElementalItemRefinemenMixRateTable Load(string path, ServerLog? log)
    {
        try
        {
            ElementalItemRefinemenMixRateTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[ElementalItemRefinemenMixRate] ranks={table.RankCount} levels={table.LevelCount} " +
                $"specials={table.SpecialCount} errtelRates={table.ErrtelCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Xml.XmlException)
        {
            log?.Warn($"[ElementalItemRefinemenMixRate] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ElementalItemRefinemenMixRateTable Parse(string content)
    {
        XDocument document = XDocument.Parse(content, LoadOptions.None);
        XElement root = document.Root is { Name.LocalName: "ElementalItemRefinemen" } parsedRoot
            ? parsedRoot : throw new InvalidDataException("ElementalItemRefinemen root element missing");

        var table = new ElementalItemRefinemenMixRateTable();
        XElement? rankSection = root.Descendants("RankUpgrade").FirstOrDefault();
        if (rankSection is not null)
        {
            int declared = ParseInt(rankSection.Attribute("MaxRank")?.Value);
            int maxRank = declared > 4 ? declared : 5;
            foreach (XElement element in rankSection.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                int rank = ParseInt(element.Attribute("Rank")?.Value);
                table._ranks.TryAdd(rank, new RankRow(rank, ParseInt(element.Attribute("Money")?.Value), maxRank));
            }
        }

        XElement? levelSection = root.Descendants("LevelUp").FirstOrDefault();
        if (levelSection is not null)
        {
            foreach (XElement element in levelSection.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                int level = ParseInt(element.Attribute("Level")?.Value);
                int[] runes = new int[RuneCount];
                int[] rates = new int[RuneCount];
                for (int i = 0; i < RuneCount; i++)
                {
                    runes[i] = ParseInt(element.Attribute($"ElementalRune{i}")?.Value);
                    rates[i] = ParseInt(element.Attribute($"Rate{i}")?.Value);
                }

                table._levels.TryAdd(level, new LevelRow(
                    level, ParseInt(element.Attribute("Money")?.Value), runes, rates));
            }
        }

        XElement? specialSection = root.Descendants("SpecialLevelUp").FirstOrDefault();
        if (specialSection is not null)
        {
            table.SpecialEnabled = ParseInt(specialSection.Attribute("Enabled")?.Value) != 0;
            foreach (XElement element in specialSection.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                int level = ParseInt(element.Attribute("Level")?.Value);
                int[] rates = new int[RuneCount];
                for (int i = 0; i < RuneCount; i++)
                {
                    rates[i] = ParseInt(element.Attribute($"Rate{i}")?.Value);
                }

                table._specials.TryAdd(level, new SpecialRow(level, rates));
            }
        }

        XElement? errtelSection = root.Descendants("ErrtelRate").FirstOrDefault();
        if (errtelSection is not null)
        {
            foreach (XElement element in errtelSection.Elements().Where(e => e.Name.LocalName == "Info"))
            {
                table._errtels.Add(new ErrtelRow(
                    ParseInt(element.Attribute("Index")?.Value),
                    ParseInt(element.Attribute("Rate")?.Value)));
            }
        }

        return table;
    }

    private static int ParseInt(string? token) =>
        int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
}

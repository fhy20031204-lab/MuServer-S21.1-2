using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// MonsterSoulConversionMissionInfo.txt（原版 <c>sub_1402A9800</c>）——
/// 以节号为段键（≥1），每行 <c>ID Map Monster ReqSouls DropRate "MapName"</c>；
/// MapName 原版读入临时串后丢弃 ⇒ 本模型只保留前五列。
/// <para>★ 必须先装 MonsterSoulConversion：节号 &gt; 转换表条目数时原版静默停止整文件。
/// 重复节先入胜；记录 20B。</para>
/// </summary>
internal sealed class MonsterSoulConverterMissionTable
{
    internal sealed record Row(int Id, int Map, int Monster, int ReqSouls, int DropRate);

    private readonly Dictionary<int, List<Row>> _sections = new();

    internal static MonsterSoulConverterMissionTable Empty { get; } = new();
    internal static MonsterSoulConverterMissionTable Current { get; private set; } = Empty;
    internal static void Install(MonsterSoulConverterMissionTable? table) => Current = table ?? Empty;

    internal int SectionCount => _sections.Count;
    internal int RowCount => _sections.Values.Sum(rows => rows.Count);

    internal bool TryGetSection(int section, out IReadOnlyList<Row> rows)
    {
        rows = Array.Empty<Row>();
        if (!_sections.TryGetValue(section, out List<Row>? found)) { return false; }
        rows = found;
        return true;
    }

    internal static MonsterSoulConverterMissionTable Load(
        string path, int converterCount, ServerLog? log)
    {
        try
        {
            MonsterSoulConverterMissionTable table = Parse(File.ReadAllText(path), converterCount);
            log?.Info(
                $"[MonsterSoulConverterMission] loaded {table.SectionCount} sections / {table.RowCount} rows " +
                $"from {path} (converter entries={converterCount})");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[MonsterSoulConverterMission] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MonsterSoulConverterMissionTable Parse(string content, int converterCount)
    {
        var table = new MonsterSoulConverterMissionTable();
        if (converterCount <= 0) { return table; }

        int section = -1;
        bool duplicateSection = false;
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                section = -1;
                continue;
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (section < 0)
            {
                section = ParseInt(tokens[0]);
                if (section > converterCount)
                {
                    // 原版：节号超出转换表条目数 ⇒ break 整文件。
                    break;
                }

                if (section <= 0)
                {
                    throw new InvalidDataException($"MonsterSoulConverterMission section {section} out of range");
                }

                if (table._sections.ContainsKey(section))
                {
                    duplicateSection = true;
                }
                else
                {
                    table._sections.Add(section, []);
                    duplicateSection = false;
                }

                continue;
            }

            if (tokens.Length < 5)
            {
                throw new InvalidDataException("MonsterSoulConverterMission requires at least five columns");
            }

            if (duplicateSection) { continue; }

            table._sections[section].Add(new Row(
                ParseInt(tokens[0]), ParseInt(tokens[1]), ParseInt(tokens[2]),
                ParseInt(tokens[3]), ParseInt(tokens[4])));
        }

        return table;
    }

    private static int ParseInt(string token) =>
        token == "*" ? -1 : int.Parse(token, CultureInfo.InvariantCulture);
}

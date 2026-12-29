using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// MonsterSoulConversion.txt（原版 <c>sub_1402A9520</c>）——
/// 节 0 的每个数字覆盖 <c>NumberOfPurchases</c>（后行胜，缺节 = 0）；
/// 节 1 每行 <c>Index Section Type ReqSoulNumber</c>，键 = <c>(Section&lt;&lt;9)|Type</c>，
/// 记录 {Index, ItemCode, ReqSoul}，重复键先入胜。
/// </summary>
internal sealed class MonsterSoulConverterTable
{
    internal sealed record Row(int Index, int ItemCode, int Section, int Type, int ReqSoul);

    private readonly Dictionary<int, Row> _rows = new();

    internal static MonsterSoulConverterTable Empty { get; } = new();
    internal static MonsterSoulConverterTable Current { get; private set; } = Empty;
    internal static void Install(MonsterSoulConverterTable? table) => Current = table ?? Empty;

    internal int NumberOfPurchases { get; private set; }
    internal int Count => _rows.Count;
    internal IReadOnlyDictionary<int, Row> Rows => _rows;

    internal bool TryGet(int itemCode, out Row row) => _rows.TryGetValue(itemCode, out row!);

    internal static MonsterSoulConverterTable Load(string path, ServerLog? log)
    {
        try
        {
            MonsterSoulConverterTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[MonsterSoulConverter] loaded purchases={table.NumberOfPurchases} entries={table.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[MonsterSoulConverter] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MonsterSoulConverterTable Parse(string content)
    {
        var table = new MonsterSoulConverterTable();
        int section = -1;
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
                if (section is not (0 or 1))
                {
                    throw new InvalidDataException($"MonsterSoulConverter section {section} out of range");
                }

                continue;
            }

            if (section == 0)
            {
                if (tokens.Length != 1)
                {
                    throw new InvalidDataException("MonsterSoulConverter section 0 requires one column");
                }

                table.NumberOfPurchases = ParseInt(tokens[0]);
                continue;
            }

            if (tokens.Length != 4)
            {
                throw new InvalidDataException("MonsterSoulConverter section 1 requires four columns");
            }

            int index = ParseInt(tokens[0]);
            int itemSection = ParseInt(tokens[1]);
            int type = ParseInt(tokens[2]);
            int reqSoul = ParseInt(tokens[3]);
            int itemCode = (itemSection << 9) | type;
            table._rows.TryAdd(itemCode, new Row(index, itemCode, itemSection, type, reqSoul));
        }

        return table;
    }

    private static int ParseInt(string token) =>
        token == "*" ? -1 : int.Parse(token, CultureInfo.InvariantCulture);
}

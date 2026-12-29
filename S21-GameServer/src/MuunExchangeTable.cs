using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// MuunExchange.txt（原版 <c>sub_1403E6CB0</c>）—— 四节 MemScript：
/// <list type="number">
/// <item>节 0：StoneOfEvolutionPoint 单值（后行覆盖）</item>
/// <item>节 1：Rank / RankPoint / Level / LevelPoint</item>
/// <item>节 2：Selection / Type / ItemCount / ItemBagIndex</item>
/// <item>节 3：Bag / Selection / Type / Min / Max / Skill / Luck / Option / Excellent /
/// EvoSelection / EvoType（map 键 = Bag，重复先入胜）</item>
/// </list>
/// <para><c>*</c> → −1；每节以 <c>end</c> 结束；节内行宽不符原版会解析错位，本实现直接拒收。</para>
/// </summary>
internal sealed class MuunExchangeTable
{
    internal sealed record RankRow(int Rank, int RankPoint, int Level, int LevelPoint);

    internal sealed record SelectionRow(int Selection, int Type, int ItemCount, int ItemBagIndex);

    internal sealed record BagRow(
        int Bag, int Selection, int Type, int Min, int Max, int Skill, int Luck,
        int Option, int Excellent, int EvoSelection, int EvoType);

    internal int StoneOfEvolutionPoint { get; private set; }
    internal List<RankRow> RankRows { get; } = [];
    internal List<SelectionRow> SelectionRows { get; } = [];
    internal Dictionary<int, BagRow> BagRows { get; } = [];

    internal static MuunExchangeTable Empty { get; } = new();
    internal static MuunExchangeTable Current { get; private set; } = Empty;
    internal static void Install(MuunExchangeTable? table) => Current = table ?? Empty;

    internal static MuunExchangeTable Load(string path, ServerLog? log)
    {
        try
        {
            MuunExchangeTable table = Parse(File.ReadAllText(path));
            log?.Info(
                $"[MuunExchange] loaded stone={table.StoneOfEvolutionPoint} rank={table.RankRows.Count} " +
                $"selection={table.SelectionRows.Count} bag={table.BagRows.Count} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[MuunExchange] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static MuunExchangeTable Parse(string content)
    {
        var table = new MuunExchangeTable();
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
                section = ParseToken(tokens[0]);
                if ((uint)section > 3)
                {
                    throw new InvalidDataException($"MuunExchange section {section} out of range");
                }

                continue;
            }

            switch (section)
            {
                case 0:
                    RequireWidth(tokens, 0, 1);
                    table.StoneOfEvolutionPoint = ParseToken(tokens[0]);
                    break;
                case 1:
                    RequireWidth(tokens, 1, 4);
                    table.RankRows.Add(new RankRow(
                        ParseToken(tokens[0]), ParseToken(tokens[1]),
                        ParseToken(tokens[2]), ParseToken(tokens[3])));
                    break;
                case 2:
                    RequireWidth(tokens, 2, 4);
                    table.SelectionRows.Add(new SelectionRow(
                        ParseToken(tokens[0]), ParseToken(tokens[1]),
                        ParseToken(tokens[2]), ParseToken(tokens[3])));
                    break;
                default:
                    RequireWidth(tokens, 3, 11);
                    var row = new BagRow(
                        ParseToken(tokens[0]), ParseToken(tokens[1]), ParseToken(tokens[2]),
                        ParseToken(tokens[3]), ParseToken(tokens[4]), ParseToken(tokens[5]),
                        ParseToken(tokens[6]), ParseToken(tokens[7]), ParseToken(tokens[8]),
                        ParseToken(tokens[9]), ParseToken(tokens[10]));
                    table.BagRows.TryAdd(row.Bag, row);
                    break;
            }
        }

        return table;
    }

    private static void RequireWidth(string[] tokens, int section, int expected)
    {
        if (tokens.Length != expected)
        {
            throw new InvalidDataException(
                $"MuunExchange section {section} row width {tokens.Length} != {expected}");
        }
    }

    private static int ParseToken(string token) =>
        token == "*" ? -1 : int.Parse(token, CultureInfo.InvariantCulture);
}

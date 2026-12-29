using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// ItemOptionWing.txt（原版 <c>sub_140246FE0</c>）—— MemScript 7 列：
/// <c>Index DefenseA IncDamageA IncDamageB DecDamageA DecDamageB RequireLevelA</c>。
/// <para>原版先 <c>sub_140247250</c> 清空 <c>qword_144EA4840</c> 映射，再按 Index 插入
/// （<c>std::map::insert</c> ⇒ 重复 Index 先到先得），<c>end</c> 结束。</para>
/// </summary>
internal sealed class ItemOptionWingTable
{
    internal sealed record Row(
        int Index, int DefenseA, int IncDamageA, int IncDamageB,
        int DecDamageA, int DecDamageB, int RequireLevelA);

    private readonly Dictionary<int, Row> _rows = new();

    internal static ItemOptionWingTable Empty { get; } = new();
    internal static ItemOptionWingTable Current { get; private set; } = Empty;
    internal static void Install(ItemOptionWingTable? table) => Current = table ?? Empty;
    internal int Count => _rows.Count;

    internal bool TryGet(int index, out Row row) => _rows.TryGetValue(index, out row!);
    internal IReadOnlyDictionary<int, Row> Rows => _rows;

    internal static ItemOptionWingTable Load(string path, ServerLog? log)
    {
        try
        {
            ItemOptionWingTable table = Parse(File.ReadAllText(path));
            log?.Info($"[ItemOptionWing] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[ItemOptionWing] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static ItemOptionWingTable Parse(string content)
    {
        var table = new ItemOptionWingTable();
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }

            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 7)
            {
                throw new InvalidDataException("ItemOptionWing requires seven columns");
            }

            int[] values = new int[7];
            for (int i = 0; i < fields.Length; i++)
            {
                values[i] = int.Parse(fields[i], CultureInfo.InvariantCulture);
            }

            table._rows.TryAdd(values[0], new Row(
                values[0], values[1], values[2], values[3], values[4], values[5], values[6]));
        }

        return table;
    }
}

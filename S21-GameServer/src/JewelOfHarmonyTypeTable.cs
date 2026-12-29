using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// JewelOfHarmonyType.txt（原版 <c>sub_1403A2180</c>）—— 最多 1000 条 × 8B：
/// <c>{key = (Section&lt;&lt;9)|Type, Level}</c>，启动时 key 预填 −1。
/// <para>行 = <c>Section Type Level</c>；key 越界（&lt;0 或 ≥11264）存 −1；超过 1000 条静默丢弃；
/// 无去重；消费线性扫描首条命中。真实件 85 条，首条 <c>0 0 4</c>。</para>
/// </summary>
internal sealed class JewelOfHarmonyTypeTable
{
    internal const int Capacity = 1000;
    internal const int ItemIndexCapacity = 11264;

    internal readonly record struct Row(int Key, int Level);

    private readonly Row[] _rows = new Row[Capacity];
    private int _count;

    public JewelOfHarmonyTypeTable()
    {
        for (int i = 0; i < Capacity; i++) { _rows[i] = new Row(-1, 0); }
    }

    internal static JewelOfHarmonyTypeTable Empty { get; } = new();
    internal static JewelOfHarmonyTypeTable Current { get; private set; } = Empty;
    internal static void Install(JewelOfHarmonyTypeTable? table) => Current = table ?? Empty;

    internal int Count => _count;
    internal IReadOnlyList<Row> Rows => _rows[.._count];

    /// <summary>线性扫描首条 <c>Key == itemCode</c>；命中返回该条 Level。</summary>
    internal bool TryGetLevel(int itemCode, out int level)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_rows[i].Key == itemCode)
            {
                level = _rows[i].Level;
                return true;
            }
        }

        level = 0;
        return false;
    }

    internal static JewelOfHarmonyTypeTable Load(string path, ServerLog? log)
    {
        try
        {
            JewelOfHarmonyTypeTable table = Parse(File.ReadAllText(path));
            log?.Info($"[JewelOfHarmonyType] loaded {table.Count} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[JewelOfHarmonyType] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static JewelOfHarmonyTypeTable Parse(string content)
    {
        var table = new JewelOfHarmonyTypeTable();
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length != 3)
            {
                throw new InvalidDataException("JewelOfHarmonyType requires three columns");
            }

            int section = ParseInt(tokens[0]);
            int type = ParseInt(tokens[1]);
            int level = ParseInt(tokens[2]);
            int key = (section << 9) | type;
            if (key < 0 || key >= ItemIndexCapacity) { key = -1; }
            if (table._count >= Capacity) { continue; }
            table._rows[table._count++] = new Row(key, level);
        }

        return table;
    }

    private static int ParseInt(string token) =>
        int.Parse(token, CultureInfo.InvariantCulture);
}

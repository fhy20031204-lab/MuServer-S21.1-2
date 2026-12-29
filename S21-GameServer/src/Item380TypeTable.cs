using System.Globalization;

namespace MuServer.GameServer;

/// <summary>C380ItemType, sub_1402B8100: six MemScript columns form a 20B indexed record.
/// sub_1403C1540 excludes registered 380 items from excellent candidate pools.</summary>
internal sealed class Item380TypeTable
{
    internal sealed record Row(int ItemIndex, int OptionIndex1, int OptionIndex2, int OptionValue1, int OptionValue2);
    private readonly Dictionary<int, Row> _rows = [];
    internal static Item380TypeTable Empty { get; } = new();
    internal static Item380TypeTable Current { get; private set; } = Empty;
    internal static void Install(Item380TypeTable? table) => Current = table ?? Empty;
    internal int Count => _rows.Count;
    internal bool IsRegistered(int itemIndex) => _rows.ContainsKey(itemIndex);
    internal bool TryGet(int itemIndex, out Row row) => _rows.TryGetValue(itemIndex, out row!);

    internal static Item380TypeTable Parse(string content)
    {
        var table = new Item380TypeTable();
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }
            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 6) { throw new InvalidDataException("380ItemType requires six columns"); }
            int Read(int i) => fields[i] == "*" ? -1 : int.Parse(fields[i], CultureInfo.InvariantCulture);
            int section = Read(0), type = Read(1);
            if ((uint)section >= 22 || (uint)type >= 512) { continue; }
            int index = (section << 9) + type;
            table._rows[index] = new(index, Read(2), Read(4), Read(3), Read(5));
        }
        return table;
    }

    internal static Item380TypeTable Load(string path, ServerLog? log)
    {
        try
        {
            var table = Parse(File.ReadAllText(path));
            log?.Info($"[380ItemType] loaded {table.Count} records");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or OverflowException or InvalidDataException)
        { log?.Warn($"[380ItemType] unavailable: {error.Message}"); return Empty; }
    }
}

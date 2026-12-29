using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// 380ItemOption.txt（原版 <c>sub_1402B7D70</c>）—— 10 槽 × 40B：
/// <c>+0 Index</c>（自索引，初值 -1）、<c>+4 Name[32]</c>、<c>+36 Value</c>。
/// <para>MemScript 行 = <c>Index "Name" Value</c>；<c>Index &gt; 9</c> 原版直接跳过；
/// <c>end</c> 结束。原版不校验重复槽（后写覆盖）。</para>
/// </summary>
internal sealed class Item380OptionTable
{
    internal const int SlotCount = 10;
    internal const int NameCapacity = 32;

    internal sealed record Row(int Index, string Name, int Value);

    private readonly Row?[] _rows = new Row?[SlotCount];

    internal static Item380OptionTable Empty { get; } = new();
    internal static Item380OptionTable Current { get; private set; } = Empty;
    internal static void Install(Item380OptionTable? table) => Current = table ?? Empty;
    internal int Count { get; private set; }

    internal bool TryGet(int index, out Row row)
    {
        row = null!;
        if ((uint)index >= SlotCount || _rows[index] is not { } found) { return false; }
        row = found;
        return true;
    }

    internal static Item380OptionTable Load(string path, ServerLog? log)
    {
        try
        {
            Item380OptionTable table = Parse(File.ReadAllText(path));
            log?.Info($"[380ItemOption] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[380ItemOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static Item380OptionTable Parse(string content)
    {
        var table = new Item380OptionTable();
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }

            (int index, string name, int value) = ParseLine(line);
            if ((uint)index >= SlotCount) { continue; }
            if (table._rows[index] is null) { table.Count++; }
            table._rows[index] = new Row(index, name, value);
        }

        return table;
    }

    private static (int Index, string Name, int Value) ParseLine(string line)
    {
        int cursor = 0;
        string indexToken = ReadToken(line, ref cursor);
        int index = int.Parse(indexToken, CultureInfo.InvariantCulture);

        while (cursor < line.Length && char.IsWhiteSpace(line[cursor])) { cursor++; }
        string name;
        if (cursor < line.Length && line[cursor] == '"')
        {
            int close = line.IndexOf('"', cursor + 1);
            if (close < 0) { throw new InvalidDataException("380ItemOption unterminated name"); }
            name = line[(cursor + 1)..close];
            cursor = close + 1;
        }
        else
        {
            name = ReadToken(line, ref cursor);
        }

        int value = int.Parse(ReadToken(line, ref cursor), CultureInfo.InvariantCulture);
        if (name.Length >= NameCapacity) { name = name[..(NameCapacity - 1)]; }
        return (index, name, value);
    }

    private static string ReadToken(string line, ref int cursor)
    {
        while (cursor < line.Length && char.IsWhiteSpace(line[cursor])) { cursor++; }
        int start = cursor;
        while (cursor < line.Length && !char.IsWhiteSpace(line[cursor])) { cursor++; }
        if (cursor == start) { throw new InvalidDataException("380ItemOption malformed row"); }
        return line[start..cursor];
    }
}

using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// PeriodExtendableItem.txt（原版 <c>sub_140274AC0</c>）—— MemScript 两列
/// <c>Group Index</c>，原版先 <c>memset(byte_14711BE00, 0, …)</c>，
/// 再对每行置 <c>byte[512 * Group + Index] = 1</c>。
/// <para>消费点 <c>sub_140274BC0</c> 以同一组/索引查两个槽位的标记。</para>
/// </summary>
internal sealed class PeriodExtendableItemTable
{
    private readonly HashSet<(int Group, int Index)> _entries = new();

    internal static PeriodExtendableItemTable Empty { get; } = new();
    internal static PeriodExtendableItemTable Current { get; private set; } = Empty;
    internal static void Install(PeriodExtendableItemTable? table) => Current = table ?? Empty;
    internal int Count => _entries.Count;

    internal bool IsExtendable(int group, int index) => _entries.Contains((group, index));

    /// <summary>
    /// 按槽 <c>+6</c> 主码查位图 —— 原码 <c>byte_14711BE00[512*Section + Index]</c>
    /// （装载器 <c>sub_140274AC0</c> 逐行写 1，两列各是一个 float）⇒ 主码 = <c>Section&lt;&lt;9 | Index</c>。
    /// </summary>
    internal bool IsExtendableByCode(int itemCode) =>
        itemCode >= 0
        && itemCode <= ItemTable.ItemIndexMax
        && IsExtendable(itemCode >> 9, itemCode & 0x1FF);

    internal static PeriodExtendableItemTable Load(string path, ServerLog? log)
    {
        try
        {
            PeriodExtendableItemTable table = Parse(File.ReadAllText(path));
            log?.Info($"[PeriodExtendableItem] loaded {table.Count} records from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[PeriodExtendableItem] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static PeriodExtendableItemTable Parse(string content)
    {
        var table = new PeriodExtendableItemTable();
        foreach (string source in content.Split('\n'))
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }

            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2)
            {
                throw new InvalidDataException("PeriodExtendableItem requires two columns");
            }

            table._entries.Add((
                int.Parse(fields[0], CultureInfo.InvariantCulture),
                int.Parse(fields[1], CultureInfo.InvariantCulture)));
        }

        return table;
    }
}

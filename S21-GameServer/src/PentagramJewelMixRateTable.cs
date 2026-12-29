namespace MuServer.GameServer;

/// <summary>
/// PentagramJewelMixRate.txt（原版 <c>sub_14040FBA0</c>）—— MemScript：
/// 按 token 流读取节号，仅节 <c>0</c> 装载；行边界不参与解析，每条记录为
/// <c>Index MixRate0 MixRate1 MixRate2 MixRate3 MixRate4</c>，<c>end</c> 结束。
/// <para>map 键 = Index（Errtel 等级），重复先入胜；载入前清表。</para>
/// </summary>
internal sealed class PentagramJewelMixRateTable
{
    internal sealed record Row(int Index, int[] Rates);

    private readonly Dictionary<int, Row> _rows = new();

    internal static PentagramJewelMixRateTable Empty { get; } = new();
    internal static PentagramJewelMixRateTable Current { get; private set; } = Empty;
    internal static void Install(PentagramJewelMixRateTable? table) => Current = table ?? Empty;

    internal int Count => _rows.Count;
    internal IReadOnlyDictionary<int, Row> Rows => _rows;

    internal bool TryGet(int index, out Row row) => _rows.TryGetValue(index, out row!);

    internal static PentagramJewelMixRateTable Load(string path, ServerLog? log)
    {
        try
        {
            PentagramJewelMixRateTable table = Parse(File.ReadAllText(path));
            log?.Info($"[PentagramJewelMixRate] loaded {table.Count} rows from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or OverflowException or InvalidDataException)
        {
            log?.Warn($"[PentagramJewelMixRate] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static PentagramJewelMixRateTable Parse(string content)
    {
        var table = new PentagramJewelMixRateTable();
        var tokens = new List<MemScriptTableReader.ScriptToken>();
        foreach (string source in content.Split('\n'))
        {
            tokens.AddRange(MemScriptTableReader.Tokenize(MemScriptTableReader.StripComment(source)));
        }

        int cursor = 0;
        while (cursor < tokens.Count)
        {
            // sub_14040FBA0: v6 is the outer section token. Only v6 == 0 enters
            // the record loop; exact "end" returns to the outer section reader.
            if (tokens[cursor++].Number != 0) { continue; }
            while (cursor < tokens.Count)
            {
                if (tokens[cursor].Text.Equals("end", StringComparison.Ordinal))
                {
                    cursor++;
                    break;
                }
                if (tokens.Count - cursor < 6)
                {
                    throw new InvalidDataException("PentagramJewelMixRate requires six tokens per record");
                }

                int index = tokens[cursor++].Number;
                int[] rates = new int[5];
                for (int i = 0; i < rates.Length; i++)
                {
                    rates[i] = tokens[cursor++].Number;
                }
                table._rows.TryAdd(index, new Row(index, rates));
            }
        }

        return table;
    }

}

namespace MuServer.GameServer;

/// <summary>
/// GuardianOption.txt（原版 <c>sub_1402212E0</c>）—— 五段 MemScript：
///
/// <list type="number">
/// <item>段 0/3：Index/Name → map&lt;int,int&gt;（Index→Index，Name 读入后丢弃）；</item>
/// <item>段 1：GuardianID/Index/FormulaID/LevelMin/LevelMax → map 键 GuardianID，追加；</item>
/// <item>段 2：OptionRate1..4 → 4 个全局 int（逐行覆盖写）；</item>
/// <item>段 4：GuardianID/Index/OptionType1/FormulaID1/ValueType1/OptionType2/FormulaID2/ValueType2
/// → map 键 GuardianID，追加。</item>
/// </list>
/// <para><c>*</c> ⇒ −1；装载前清空四容器；原生不清段 2 全局数组。</para>
/// </summary>
internal sealed class GuardianOptionTable
{
    internal sealed record IndexRow(int GuardianId, int Index, int FormulaId, int LevelMin, int LevelMax);
    internal sealed record TypeRow(
        int GuardianId, int Index, int OptionType1, int FormulaId1, int ValueType1,
        int OptionType2, int FormulaId2, int ValueType2);

    private readonly Dictionary<int, int> _section0 = new();
    private readonly Dictionary<int, int> _section3 = new();
    private readonly Dictionary<int, List<IndexRow>> _indexRows = new();
    private readonly Dictionary<int, List<TypeRow>> _typeRows = new();
    private readonly int[] _optionRates = new int[4];

    internal static GuardianOptionTable Empty { get; } = new();
    internal static GuardianOptionTable Current { get; private set; } = Empty;
    internal static void Install(GuardianOptionTable? table) => Current = table ?? Empty;

    internal int KnownIndexCount => _section0.Count;
    internal int KnownTypeCount => _section3.Count;
    internal int IndexRowKeyCount => _indexRows.Count;
    internal int IndexRowRecordCount => _indexRows.Values.Sum(rows => rows.Count);
    internal int TypeRowKeyCount => _typeRows.Count;
    internal int TypeRowRecordCount => _typeRows.Values.Sum(rows => rows.Count);
    internal IReadOnlyList<int> OptionRates => _optionRates;
    internal IReadOnlyDictionary<int, List<IndexRow>> IndexRows => _indexRows;
    internal IReadOnlyDictionary<int, List<TypeRow>> TypeRows => _typeRows;

    internal bool ContainsIndex(int index) => _section0.ContainsKey(index);
    internal bool ContainsType(int index) => _section3.ContainsKey(index);
    internal bool TryGetIndexRows(int guardianId, out IReadOnlyList<IndexRow> rows)
    {
        if (_indexRows.TryGetValue(guardianId, out List<IndexRow>? found)) { rows = found; return true; }
        rows = Array.Empty<IndexRow>();
        return false;
    }
    internal bool TryGetTypeRows(int guardianId, out IReadOnlyList<TypeRow> rows)
    {
        if (_typeRows.TryGetValue(guardianId, out List<TypeRow>? found)) { rows = found; return true; }
        rows = Array.Empty<TypeRow>();
        return false;
    }

    internal static GuardianOptionTable Load(string path, ServerLog? log)
    {
        try
        {
            GuardianOptionTable table = Parse(MemScriptTableReader.Read(path));
            log?.Info($"[GuardianOption] loaded known={table.KnownIndexCount}/{table.KnownTypeCount} " +
                $"indexRows={table.IndexRowRecordCount} typeRows={table.TypeRowRecordCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[GuardianOption] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static GuardianOptionTable Parse(MemScriptTableReader.ScriptDocument document)
    {
        var table = new GuardianOptionTable();
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            IReadOnlyList<MemScriptTableReader.ScriptToken> tokens = row.Tokens;
            switch (row.Section)
            {
                case 0:
                    table._section0.TryAdd(
                        MemScriptTableReader.IntAt(tokens, 0), MemScriptTableReader.IntAt(tokens, 0));
                    break;
                case 3:
                    table._section3.TryAdd(
                        MemScriptTableReader.IntAt(tokens, 0), MemScriptTableReader.IntAt(tokens, 0));
                    break;
                case 1:
                    int guardianId = MemScriptTableReader.IntAt(tokens, 0);
                    if (!table._indexRows.TryGetValue(guardianId, out List<IndexRow>? indexRows))
                    {
                        indexRows = new List<IndexRow>();
                        table._indexRows.Add(guardianId, indexRows);
                    }
                    indexRows.Add(new IndexRow(
                        guardianId, MemScriptTableReader.IntAt(tokens, 1),
                        MemScriptTableReader.IntAt(tokens, 2),
                        MemScriptTableReader.IntAt(tokens, 3),
                        MemScriptTableReader.IntAt(tokens, 4)));
                    break;
                case 2:
                    for (int i = 0; i < table._optionRates.Length; i++)
                    {
                        table._optionRates[i] = MemScriptTableReader.IntAt(tokens, i);
                    }
                    break;
                case 4:
                    int typeGuardianId = MemScriptTableReader.IntAt(tokens, 0);
                    if (!table._typeRows.TryGetValue(typeGuardianId, out List<TypeRow>? typeRows))
                    {
                        typeRows = new List<TypeRow>();
                        table._typeRows.Add(typeGuardianId, typeRows);
                    }
                    typeRows.Add(new TypeRow(
                        typeGuardianId, MemScriptTableReader.IntAt(tokens, 1),
                        MemScriptTableReader.IntAt(tokens, 2), MemScriptTableReader.IntAt(tokens, 3),
                        MemScriptTableReader.IntAt(tokens, 4), MemScriptTableReader.IntAt(tokens, 5),
                        MemScriptTableReader.IntAt(tokens, 6), MemScriptTableReader.IntAt(tokens, 7)));
                    break;
            }
        }
        return table;
    }
}

namespace MuServer.GameServer;

/// <summary>
/// GuardianMix.txt（原版 <c>sub_140220240</c>）—— 八段 MemScript：
///
/// <list type="number">
/// <item>段 0/1/4/6：25 列（Index, MSection, MainType, MainLevel, MainDur,
/// 五组 (MSection,MType,MDurability), ReqMoney, MixSuccessRate, ResultSection,
/// ResultType, ResultDurability）→ 四个 map 键 Index，先入胜；</item>
/// <item>段 2：19 列（ReqLevel, 五组材料, ReqMoney, MixSuccessRate, FailType）→ map 键 ReqLevel；</item>
/// <item>段 3/5：4 列 → map 键 GuardianID，先入胜；</item>
/// <item>段 7：4 列 → map 键 GuardianID，同键追加。</item>
/// </list>
/// <para><c>*</c> ⇒ −1；装载前八容器全清。</para>
/// </summary>
internal sealed class GuardianMixTable
{
    internal sealed record MainRow(
        int Index, int MainSection, int MainType, int MainLevel, int MainDurability,
        int[] MaterialSections, int[] MaterialTypes, int[] MaterialDurabilities,
        int ReqMoney, int MixSuccessRate, int ResultSection, int ResultType, int ResultDurability);

    internal sealed record LevelRow(
        int ReqLevel, int[] MaterialSections, int[] MaterialTypes, int[] MaterialDurabilities,
        int ReqMoney, int MixSuccessRate, int FailType);

    internal sealed record FourRow(int GuardianId, int A, int B, int C);

    private readonly Dictionary<int, MainRow> _section0 = new();
    private readonly Dictionary<int, MainRow> _section1 = new();
    private readonly Dictionary<int, MainRow> _section4 = new();
    private readonly Dictionary<int, MainRow> _section6 = new();
    private readonly Dictionary<int, LevelRow> _levels = new();
    private readonly Dictionary<int, FourRow> _section3 = new();
    private readonly Dictionary<int, FourRow> _section5 = new();
    private readonly Dictionary<int, List<FourRow>> _section7 = new();

    internal static GuardianMixTable Empty { get; } = new();
    internal static GuardianMixTable Current { get; private set; } = Empty;
    internal static void Install(GuardianMixTable? table) => Current = table ?? Empty;

    internal int Section0Count => _section0.Count;
    internal int Section1Count => _section1.Count;
    internal int Section4Count => _section4.Count;
    internal int Section6Count => _section6.Count;
    internal int LevelCount => _levels.Count;
    internal int Section3Count => _section3.Count;
    internal int Section5Count => _section5.Count;
    internal int Section7KeyCount => _section7.Count;
    internal int Section7RecordCount => _section7.Values.Sum(rows => rows.Count);

    internal IReadOnlyDictionary<int, MainRow> Section0 => _section0;
    internal IReadOnlyDictionary<int, MainRow> Section1 => _section1;
    internal IReadOnlyDictionary<int, MainRow> Section4 => _section4;
    internal IReadOnlyDictionary<int, MainRow> Section6 => _section6;
    internal IReadOnlyDictionary<int, LevelRow> Levels => _levels;
    internal IReadOnlyDictionary<int, FourRow> Section3 => _section3;
    internal IReadOnlyDictionary<int, FourRow> Section5 => _section5;
    internal IReadOnlyDictionary<int, List<FourRow>> Section7 => _section7;

    internal bool TryGetSection0(int index, out MainRow row) => _section0.TryGetValue(index, out row!);
    internal bool TryGetLevel(int level, out LevelRow row) => _levels.TryGetValue(level, out row!);
    internal bool TryGetSection3(int id, out FourRow row) => _section3.TryGetValue(id, out row!);
    internal bool TryGetSection5(int id, out FourRow row) => _section5.TryGetValue(id, out row!);
    internal bool TryGetSection7(int id, out IReadOnlyList<FourRow> rows)
    {
        if (_section7.TryGetValue(id, out List<FourRow>? found)) { rows = found; return true; }
        rows = Array.Empty<FourRow>();
        return false;
    }

    internal static GuardianMixTable Load(string path, ServerLog? log)
    {
        try
        {
            GuardianMixTable table = Parse(MemScriptTableReader.Read(path));
            log?.Info($"[GuardianMix] loaded main={table.Section0Count}/{table.Section1Count}/" +
                $"{table.Section4Count}/{table.Section6Count} levels={table.LevelCount} " +
                $"extra={table.Section3Count}/{table.Section5Count}/{table.Section7KeyCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[GuardianMix] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static GuardianMixTable Parse(MemScriptTableReader.ScriptDocument document)
    {
        var table = new GuardianMixTable();
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            IReadOnlyList<MemScriptTableReader.ScriptToken> tokens = row.Tokens;
            switch (row.Section)
            {
                case 0:
                    table._section0.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseMain(tokens));
                    break;
                case 1:
                    table._section1.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseMain(tokens));
                    break;
                case 4:
                    table._section4.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseMain(tokens));
                    break;
                case 6:
                    table._section6.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseMain(tokens));
                    break;
                case 2:
                    int[] sections = new int[5];
                    int[] types = new int[5];
                    int[] durabilities = new int[5];
                    for (int i = 0; i < 5; i++)
                    {
                        sections[i] = MemScriptTableReader.IntAt(tokens, 1 + i * 3);
                        types[i] = MemScriptTableReader.IntAt(tokens, 2 + i * 3);
                        durabilities[i] = MemScriptTableReader.IntAt(tokens, 3 + i * 3);
                    }
                    table._levels.TryAdd(MemScriptTableReader.IntAt(tokens, 0), new LevelRow(
                        MemScriptTableReader.IntAt(tokens, 0), sections, types, durabilities,
                        MemScriptTableReader.IntAt(tokens, 16),
                        MemScriptTableReader.IntAt(tokens, 17),
                        MemScriptTableReader.IntAt(tokens, 18)));
                    break;
                case 3:
                    table._section3.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseFour(tokens));
                    break;
                case 5:
                    table._section5.TryAdd(MemScriptTableReader.IntAt(tokens, 0), ParseFour(tokens));
                    break;
                case 7:
                    int id = MemScriptTableReader.IntAt(tokens, 0);
                    if (!table._section7.TryGetValue(id, out List<FourRow>? rows))
                    {
                        rows = new List<FourRow>();
                        table._section7.Add(id, rows);
                    }
                    rows.Add(ParseFour(tokens));
                    break;
            }
        }
        return table;
    }

    private static MainRow ParseMain(IReadOnlyList<MemScriptTableReader.ScriptToken> tokens)
    {
        int[] sections = new int[5];
        int[] types = new int[5];
        int[] durabilities = new int[5];
        for (int i = 0; i < 5; i++)
        {
            sections[i] = MemScriptTableReader.IntAt(tokens, 5 + i * 3);
            types[i] = MemScriptTableReader.IntAt(tokens, 6 + i * 3);
            durabilities[i] = MemScriptTableReader.IntAt(tokens, 7 + i * 3);
        }
        return new MainRow(
            MemScriptTableReader.IntAt(tokens, 0),
            MemScriptTableReader.IntAt(tokens, 1),
            MemScriptTableReader.IntAt(tokens, 2),
            MemScriptTableReader.IntAt(tokens, 3),
            MemScriptTableReader.IntAt(tokens, 4),
            sections, types, durabilities,
            MemScriptTableReader.IntAt(tokens, 20),
            MemScriptTableReader.IntAt(tokens, 21),
            MemScriptTableReader.IntAt(tokens, 22),
            MemScriptTableReader.IntAt(tokens, 23),
            MemScriptTableReader.IntAt(tokens, 24));
    }

    private static FourRow ParseFour(IReadOnlyList<MemScriptTableReader.ScriptToken> tokens) =>
        new(MemScriptTableReader.IntAt(tokens, 0),
            MemScriptTableReader.IntAt(tokens, 1),
            MemScriptTableReader.IntAt(tokens, 2),
            MemScriptTableReader.IntAt(tokens, 3));
}

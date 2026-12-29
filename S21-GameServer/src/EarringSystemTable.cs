namespace MuServer.GameServer;

/// <summary>
/// EarringItemOption.txt（原版 <c>sub_1402865E0</c>）—— 五段 MemScript：
///
/// <list type="number">
/// <item>Season/RateOption1..5 → 6 个全局 int（逐行覆盖写）；</item>
/// <item>Index/Group/(Idx,Val,Rate)×5 → map 键 Index（先入胜，68B）；</item>
/// <item>Group/(OptIdx,OptVal)×3 → vector 追加（28B）；</item>
/// <item>Group/Index/Value → vector 追加（12B）；</item>
/// <item>Index/Probability/ItemReq/Zen → map 键 Index（先入胜）。</item>
/// </list>
/// <para><c>*</c> ⇒ −1；装载前清空四个容器；原生不清段 0 全局数组。</para>
/// </summary>
internal sealed class EarringSystemTable
{
    internal sealed record SeasonRow(int Season, int[] Rates);
    internal sealed record OptionRow(int Index, int Group, int[] Indexes, int[] Values, int[] Rates);
    internal sealed record BonusRow(int Group, int[] Indexes, int[] Values);
    internal sealed record ExtraRow(int Group, int Index, int Value);
    internal sealed record ProbabilityRow(int Index, int Probability, int ItemReq, int Zen);

    private readonly int[] _season = new int[6];
    private readonly Dictionary<int, OptionRow> _options = new();
    private readonly List<BonusRow> _bonus = new();
    private readonly List<ExtraRow> _extra = new();
    private readonly Dictionary<int, ProbabilityRow> _probabilities = new();

    internal static EarringSystemTable Empty { get; } = new();
    internal static EarringSystemTable Current { get; private set; } = Empty;
    internal static void Install(EarringSystemTable? table) => Current = table ?? Empty;

    internal SeasonRow Season => new(_season[0], _season[1..]);
    internal int OptionCount => _options.Count;
    internal int BonusCount => _bonus.Count;
    internal int ExtraCount => _extra.Count;
    internal int ProbabilityCount => _probabilities.Count;
    internal IReadOnlyDictionary<int, OptionRow> Options => _options;
    internal IReadOnlyList<BonusRow> Bonus => _bonus;
    internal IReadOnlyList<ExtraRow> Extra => _extra;
    internal IReadOnlyDictionary<int, ProbabilityRow> Probabilities => _probabilities;

    internal bool TryGetOption(int index, out OptionRow row) => _options.TryGetValue(index, out row!);
    internal bool TryGetProbability(int index, out ProbabilityRow row) => _probabilities.TryGetValue(index, out row!);

    /// <summary>
    /// 段 4（12B 节点 = 季 / 档位 / 量）的<b>线性首中</b>查找 —— 原版就是
    /// <c>for (p = begin; p != end; p += 12) if (p[0] == 季 &amp;&amp; p[1] == 档位) 命中</c>
    /// ⇒ 同 (季, 档位) 重复时**先入者胜**，与 map 的「先入胜」同形。
    /// </summary>
    internal bool TryGetExtra(int season, int tier, out int amount)
    {
        amount = 0;
        foreach (ExtraRow row in _extra)
        {
            if (row.Group == season && row.Index == tier)
            {
                amount = row.Value;
                return true;
            }
        }

        return false;
    }

    /// <summary>段 3（28B 节点 = 季 + 三对 (效果, 档位)）的线性首中查找。</summary>
    internal bool TryGetBonusRow(int season, out BonusRow row)
    {
        foreach (BonusRow candidate in _bonus)
        {
            if (candidate.Group == season)
            {
                row = candidate;
                return true;
            }
        }

        row = null!;
        return false;
    }

    internal static EarringSystemTable Load(string path, ServerLog? log)
    {
        try
        {
            EarringSystemTable table = Parse(MemScriptTableReader.Read(path));
            log?.Info($"[EarringSystem] loaded options={table.OptionCount} bonus={table.BonusCount} " +
                $"extra={table.ExtraCount} probabilities={table.ProbabilityCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[EarringSystem] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static EarringSystemTable Parse(MemScriptTableReader.ScriptDocument document)
    {
        var table = new EarringSystemTable();
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            IReadOnlyList<MemScriptTableReader.ScriptToken> tokens = row.Tokens;
            switch (row.Section)
            {
                case 0:
                    for (int i = 0; i < table._season.Length; i++)
                    {
                        table._season[i] = MemScriptTableReader.IntAt(tokens, i);
                    }
                    break;
                case 1:
                    int[] indexes = new int[5];
                    int[] values = new int[5];
                    int[] rates = new int[5];
                    for (int i = 0; i < 5; i++)
                    {
                        indexes[i] = MemScriptTableReader.IntAt(tokens, 2 + i * 3);
                        values[i] = MemScriptTableReader.IntAt(tokens, 3 + i * 3);
                        rates[i] = MemScriptTableReader.IntAt(tokens, 4 + i * 3);
                    }
                    table._options.TryAdd(
                        MemScriptTableReader.IntAt(tokens, 0),
                        new OptionRow(MemScriptTableReader.IntAt(tokens, 0),
                            MemScriptTableReader.IntAt(tokens, 1), indexes, values, rates));
                    break;
                case 2:
                    int[] bonusIndexes = new int[3];
                    int[] bonusValues = new int[3];
                    for (int i = 0; i < 3; i++)
                    {
                        bonusIndexes[i] = MemScriptTableReader.IntAt(tokens, 1 + i * 2);
                        bonusValues[i] = MemScriptTableReader.IntAt(tokens, 2 + i * 2);
                    }
                    table._bonus.Add(new BonusRow(
                        MemScriptTableReader.IntAt(tokens, 0), bonusIndexes, bonusValues));
                    break;
                case 3:
                    table._extra.Add(new ExtraRow(
                        MemScriptTableReader.IntAt(tokens, 0),
                        MemScriptTableReader.IntAt(tokens, 1),
                        MemScriptTableReader.IntAt(tokens, 2)));
                    break;
                case 4:
                    table._probabilities.TryAdd(
                        MemScriptTableReader.IntAt(tokens, 0),
                        new ProbabilityRow(
                            MemScriptTableReader.IntAt(tokens, 0),
                            MemScriptTableReader.IntAt(tokens, 1),
                            MemScriptTableReader.IntAt(tokens, 2),
                            MemScriptTableReader.IntAt(tokens, 3)));
                    break;
            }
        }
        return table;
    }
}

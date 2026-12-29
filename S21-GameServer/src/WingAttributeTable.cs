namespace MuServer.GameServer;

/// <summary>
/// WingAttribute.txt（原版 <c>sub_1404BB1E0</c>）—— 四段 MemScript：
///
/// <list type="number">
/// <item>Index/MixRate/MixMoney/MixCount → map 键 Index（先入胜）；</item>
/// <item>Money/MixRate0..10 → 12 个全局 int（逐行覆盖写）；</item>
/// <item>Index/OptionRate/Value0..15 → 18 个全局 int（逐行覆盖写）；</item>
/// <item>Index/OptionRate/Value0..15 → vector 追加（72B 记录）。</item>
/// </list>
/// <para><c>*</c> ⇒ −1；数值按 atof 截断。装载前清空 map 与 vector；
/// 原生不清段 1/2 的全局数组（热重载残留），本实现每次装载新建实例。</para>
/// </summary>
internal sealed class WingAttributeTable
{
    internal sealed record MixRow(int Index, int MixRate, int MixMoney, int MixCount);
    internal sealed record OptionRow(int Index, int OptionRate, int[] Values);

    internal const int MixRateCount = 11;
    internal const int OptionValueCount = 16;

    private readonly Dictionary<int, MixRow> _mixes = new();
    private readonly List<OptionRow> _optionRows = new();
    private readonly int[] _mixMoneyRates = new int[1 + MixRateCount];
    private readonly int[] _option = new int[2 + OptionValueCount];

    internal static WingAttributeTable Empty { get; } = new();
    internal static WingAttributeTable Current { get; private set; } = Empty;
    internal static void Install(WingAttributeTable? table) => Current = table ?? Empty;

    internal int MixCount => _mixes.Count;
    internal int OptionRowCount => _optionRows.Count;
    internal IReadOnlyDictionary<int, MixRow> Mixes => _mixes;
    internal IReadOnlyList<OptionRow> OptionRows => _optionRows;
    internal IReadOnlyList<int> MixMoneyRates => _mixMoneyRates;
    internal IReadOnlyList<int> Option => _option;

    internal bool TryGetMix(int index, out MixRow row) => _mixes.TryGetValue(index, out row!);

    internal static WingAttributeTable Load(string path, ServerLog? log)
    {
        try
        {
            WingAttributeTable table = Parse(MemScriptTableReader.Read(path));
            log?.Info($"[WingAttribute] loaded mixes={table.MixCount} options={table.OptionRowCount} from {path}");
            return table;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or FormatException or InvalidDataException)
        {
            log?.Warn($"[WingAttribute] unavailable: {error.Message}");
            return Empty;
        }
    }

    internal static WingAttributeTable Parse(MemScriptTableReader.ScriptDocument document)
    {
        var table = new WingAttributeTable();
        foreach (MemScriptTableReader.ScriptRow row in document.Rows)
        {
            IReadOnlyList<MemScriptTableReader.ScriptToken> tokens = row.Tokens;
            switch (row.Section)
            {
                case 0:
                    table._mixes.TryAdd(
                        MemScriptTableReader.IntAt(tokens, 0),
                        new MixRow(
                            MemScriptTableReader.IntAt(tokens, 0),
                            MemScriptTableReader.IntAt(tokens, 1),
                            MemScriptTableReader.IntAt(tokens, 2),
                            MemScriptTableReader.IntAt(tokens, 3)));
                    break;
                case 1:
                    for (int i = 0; i < table._mixMoneyRates.Length; i++)
                    {
                        table._mixMoneyRates[i] = MemScriptTableReader.IntAt(tokens, i);
                    }
                    break;
                case 2:
                    for (int i = 0; i < table._option.Length; i++)
                    {
                        table._option[i] = MemScriptTableReader.IntAt(tokens, i);
                    }
                    break;
                case 3:
                    int[] values = new int[OptionValueCount];
                    for (int i = 0; i < values.Length; i++)
                    {
                        values[i] = MemScriptTableReader.IntAt(tokens, 2 + i);
                    }
                    table._optionRows.Add(new OptionRow(
                        MemScriptTableReader.IntAt(tokens, 0),
                        MemScriptTableReader.IntAt(tokens, 1),
                        values));
                    break;
            }
        }
        return table;
    }
}

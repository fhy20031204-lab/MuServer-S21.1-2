using System.Globalization;

namespace MuServer.GameServer;

/// <summary>
/// Reward columns from S21 MapManager.txt, sub_1403AFEA0 (68-byte rows).
///
/// <para>★ G-02 普通掉落：原生 <c>sub_1403C1540</c> 按 <c>17 * map</c> 步长读同一张表，
/// 列偏移逐一对上（表基 <c>dword_143265588</c>）—— <c>+16</c>=<c>unk_143265598</c> 列[4]
/// ItemDropRate（缺列回落 <b>100</b>）· <c>+20</c>=<c>unk_14326559C</c> 列[5] ExcItemDropRate ·
/// <c>+24</c>=<c>unk_1432655A0</c> 列[6] SetItemDropRate · <c>+28</c>=<c>unk_1432655A4</c>
/// 列[7] SocketItemDrop（三者缺列回落 <b>0</b>）· <c>+32</c>=<c>unk_1432655A8</c> 列[8]
/// ZenAmountRate（回落 100）。列[3] ExperienceRate 同族，早已消费。</para>
/// </summary>
internal sealed class MonsterRewardMapRates
{
    /// <param name="Item">列[4] ItemDropRate —— 普通掉落阈值的地图倍率。</param>
    /// <param name="Excellent">列[5] ExcItemDropRate —— 卓越支基线（百万分率，候选等级减25）。</param>
    /// <param name="Set">列[6] SetItemDropRate —— 独立套装支基线（百万分率）。</param>
    /// <param name="Socket">列[7] SocketItemDrop —— socket 候选过滤开关。</param>
    internal readonly record struct Rates(int Experience, int Gold, int Item, int Excellent, int Set, int Socket);

    /// <summary>MapManager 整行里地图开放门要用的两列（<c>+0</c> Index / <c>+56</c> GensBattle）。</summary>
    internal readonly record struct GateRow(int Index, int GensBattle, int TradeEnable);

    private readonly Dictionary<int, Rates> _maps = [];
    private readonly Dictionary<int, GateRow> _gates = [];

    /// <summary>最近一次成功装载的 MapManager；<c>sub_1404AD190</c> 的开放门读它。</summary>
    internal static MonsterRewardMapRates Current { get; private set; } = new();

    internal static void Install(MonsterRewardMapRates? table) => Current = table ?? new();

    internal Rates ForMap(int map) => _maps.GetValueOrDefault(map, new Rates(100, 100, 100, 0, 0, 0));

    /// <summary>
    /// 地图开放门（<c>sub_1404AD190</c> 的 <c>!GensFamily(+2376) &amp;&amp; target&gt;=0</c> 支）：
    /// 读 68B/行表的 <c>+0</c> 与 <c>+56</c>（第 14 列 GensBattle）。原版判据
    /// <c>row[0] &lt;= 0xF4 &amp;&amp; (unsigned)(row[14] + 1) &gt; 1</c> ⇒ 拒。
    /// <para>表由 <c>sub_140006D30</c> 初始化全 1，<c>sub_1403AFEA0</c> 按 MapManager.txt 逐行覆盖；
    /// 未被文件覆盖的行保持全 1 ⇒ 拒（本类同形：缺行 = closed）。<b>唯一安全阀</b>：表完全未装载
    /// （<c>Count==0</c>）时不硬接，返回放行并把现状留给日志/台账。</para>
    /// </summary>
    internal bool IsGateClosedToNonGens(int map)
    {
        if (_gates.Count == 0) { return false; }
        if ((uint)map > 0xF4) { return false; }        // 原版 target >= 245 ⇒ 跳过本门
        if (!_gates.TryGetValue(map, out GateRow row)) { return true; }
        return row.Index <= 0xF4 && (uint)(row.GensBattle + 1) > 1;
    }

    /// <summary>sub_1403B0180: table object +52 is row column 11 (TradeEnable),
    /// because the row payload starts at object +8. Unwritten native rows are all 1.</summary>
    internal bool IsTradeEnabled(int map)
        => (uint)map <= 0xF4 && (!_gates.TryGetValue(map, out GateRow row) || row.TradeEnable == 1);

    internal int GateRowCount => _gates.Count;

    internal static MonsterRewardMapRates Load(string path) => Parse(File.ReadLines(path));

    internal static MonsterRewardMapRates Parse(IEnumerable<string> lines)
    {
        var result = new MonsterRewardMapRates();
        foreach (string source in lines)
        {
            string line = source.Split("//", 2)[0].Trim();
            if (line.Length == 0) { continue; }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase)) { break; }
            string[] columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length != 16) { throw new InvalidDataException("MapManager requires 16 columns"); }
            int[] values = columns.Select(c => c == "*" ? -1
                : int.Parse(c, CultureInfo.InvariantCulture)).ToArray();
            if ((uint)values[0] >= MapCollisionTables.MapSlotCount
                || values[3..9].Any(value => value < -1))
            { throw new InvalidDataException("Invalid MapManager reward row"); }
            result._maps[values[0]] = new Rates(
                Fallback(values[3], 100), Fallback(values[8], 100), Fallback(values[4], 100),
                Fallback(values[5], 0), Fallback(values[6], 0), Fallback(values[7], 0));
            result._gates[values[0]] = new GateRow(values[0], values[14], values[11]);
        }
        return result;
    }

    private static int Fallback(int value, int missing) => value == -1 ? missing : value;
}

using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>Gate.xml 装载结果（机器账）。</summary>
internal sealed record GateTableLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary><c>&lt;Gate&gt;</c> 行总数。</summary>
    public int Rows { get; init; }

    /// <summary>接受的门数（Index 界内）。</summary>
    public int Definitions { get; init; }

    /// <summary>Index 越界被拒的行数（原版门 <c>&gt;= 0x3E8</c> ⇒ error log + 跳过）。</summary>
    public int IndexRejected { get; init; }
}

/// <summary>Move.txt 装载结果（机器账）。</summary>
internal sealed record MoveListLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary>数据行数（不含注释/end）。</summary>
    public int Rows { get; init; }

    /// <summary>接受的行数（Index 界内）。</summary>
    public int Definitions { get; init; }

    /// <summary>Index 越界被拒的行数（原版门 <c>&gt; 0x63</c> ⇒ [Move][Load] Index overflow + 停）。</summary>
    public int IndexRejected { get; init; }
}

/// <summary>
/// Gate 表（原版 <c>dword_140BD4E88</c>，<b>1000 × 56 B = 14 × i32 直索引</b>）+ Move 列表
/// （原版基址 <c>dword_14433BBF8</c>，<b>100 × 72 B = 18 dword/行</b>；★ 2026-10-30 订正：旧注把 <c>dword_14433BC34</c> 当表基址 —— 那是**行内 +60 的 Gate 字段**，与基址同一行、差 60 B，装载器 <c>sub_1403E2C90</c> 以 <c>9*Index</c> 为步长从 <c>BBF8</c> 整行写 18 个 dword）的最小注入模型 —— CG 0x55 传送族与
/// Lua <c>MoveObjectTo</c> 门②的共用数据源（第四十六轮）。
///
/// <para><b>一手取证</b>（伪码 <c>.ida-mcp/_gate_loader.c</c> / <c>_movetxt_loader.c</c> /
/// <c>_moveobj_real.c</c> / <c>_movegate_core.c</c>）：</para>
/// <list type="bullet">
/// <item><b>Gate 表</b>：装载器 <c>sub_140360D00</c>（[PathInfo] <c>Gate</c> 键 →
///   <c>Data\Move\Gate.xml</c>，根 <c>GateData</c>，<c>&lt;Gate Index="…"&gt;</c> 14 属性）。
///   记录 = <c>14×i32 直索引</c>（<c>v105 = 14*Index</c>）：Index/Flag/Map/X/Y/TX/TY/TargetGate/
///   Dir/MinLevel/MaxLevel/MinReset/MaxReset/AccountLevel。装载界 Index &lt; 0x3E8。</item>
/// <item><b>Move 列表</b>：装载器 <c>sub_1403E2C90</c>（[PathInfo] <c>Move</c> 键 →
///   <c>Data\Move\Move.txt</c>，MemScript 词法：<c>//</c> 注释行跳过、<c>"名字"</c> 引号串、
///   <b><c>*</c> ⇒ −1（无限/通配）</b>、<c>end</c> 终止）。记录 72 B 12 字段：
///   Index(i32, 界 ≤ 0x63) / Name(char[32]) / RequireMoney / MinLevel / MaxLevel（后两缺省 −1）/
///   MinReset / MaxReset / AccountLevel / Gate / Difc.Order(u8) / AlphabetOrder(u8) /
///   MonsterClassification(i32)。</item>
/// <item><b>消费语义（CG 0x55 = sub_14001D9A0 · MoveObjectTo = sub_14003F870 共用）</b>：
///   门有效性 = <c>自索引 ≤ 0x3E7 ∧ Map ≤ 0xF4</c>；MoveList 按行升序扫、
///   首个「<c>行.Gate 有效 ∧ Gate[行.Gate].Map == 目标图</c>」的行命中；
///   等级/重置窗 <c>−1 = 不设限</c>；金币消耗在 <c>+344 (AccountLevel) &gt; 4</c> 时 ×50。</item>
/// </list>
///
/// <para>★ 零初始化语义照抄：原版两张表未装载时全 0 —— Gate[0] 读出「自索引 0/Map 0」的
/// 合法像、Move 行 0 的 Gate=0 指向它（§五十二 的「静态全 0 骗局」即此）。
/// 本模型同样以全零数组为未装载形态，不设「已装载」哨兵。</para>
/// </summary>
internal static class TeleportTables
{
    /// <summary>Gate 表装载上界（原版 <c>&gt;= 0x3E8</c> 拒）。</summary>
    public const int GateSlotCount = 0x3E8;

    /// <summary>Gate 记录步长（14 × i32）。</summary>
    public const int GateRecordSize = 56;

    /// <summary>Gate 消费侧自索引上界（<c>≤ 0x3E7</c>）。</summary>
    public const int GateMaxConsumableIndex = 0x3E7;

    /// <summary>地图号消费侧上界（<c>≤ 0xF4</c>）。</summary>
    public const int MapMaxIndex = 0xF4;

    /// <summary>Move 列表装载上界（原版 <c>&gt; 0x63</c> ⇒ Index overflow）。</summary>
    public const int MoveSlotCount = 0x64;

    /// <summary>Move 记录步长。</summary>
    public const int MoveRecordSize = 72;

    /// <summary>Gate 记录（14 × i32，偏移 = 字段序 × 4）。</summary>
    internal readonly record struct GateEntry(
        int Index,
        int Flag,
        int Map,
        int X,
        int Y,
        int TargetX,
        int TargetY,
        int TargetGate,
        int Dir,
        int MinLevel,
        int MaxLevel,
        int MinReset,
        int MaxReset,
        int AccountLevel)
    {
        /// <summary>消费侧有效性（CG 0x55 / MoveObjectTo 同款）：自索引 ≤ 0x3E7 ∧ Map ≤ 0xF4。</summary>
        public bool IsConsumable =>
            (uint)Index <= GateMaxConsumableIndex && (uint)Map <= MapMaxIndex;
    }

    /// <summary>Move 记录（72 B 12 字段；<c>*</c> 列已在装载期落 −1）。</summary>
    internal sealed record MoveEntry(
        int Index,
        string Name,
        int RequireMoney,
        int MinLevel,
        int MaxLevel,
        int MinReset,
        int MaxReset,
        int AccountLevel,
        int Gate,
        int DifcOrder,
        int AlphabetOrder,
        int MonsterClassification);

    private static readonly GateEntry[] GateEntries = new GateEntry[GateSlotCount];
    private static readonly MoveEntry?[] MoveSlots = new MoveEntry?[MoveSlotCount];

    /// <summary>
    /// ★ 2026-11-03（高/危报告 <c>TeleportTables.cs:130</c>）：<b>已装载存在性标志</b>。
    /// <para>此前 <see cref="TryGetGate"/> 只做 <c>0..999</c> 界判，未装载槽返回 <c>true</c> + 全零记录，
    /// 而 <see cref="GateEntry.IsConsumable"/> 对全零记录（Index=0/Map=0）判真 ⇒
    /// <see cref="IsGateConsumable"/> 对**任意未装载门号**都为真。S12 用 <c>m_This = -1</c>、
    /// S13 用 map 命中表达存在性 ⇒ 本表补一位显式标志（零记录不再冒充合法门）。</para>
    /// </summary>
    private static readonly bool[] GateLoaded = new bool[GateSlotCount];

    public static int GateCount { get; private set; }
    public static int MoveCount { get; private set; }

    /// <summary>直索引读 Gate（越界或未装载 ⇒ false + 缺省零记录）。</summary>
    public static bool TryGetGate(int index, out GateEntry entry)
    {
        if (index < 0 || index >= GateSlotCount || !GateLoaded[index])
        {
            entry = default;
            return false;
        }

        entry = GateEntries[index];
        return true;
    }

    /// <summary>消费侧门：<c>Gate[gate]</c> 存在且自索引/Map 双界过。</summary>
    public static bool IsGateConsumable(int gate) =>
        TryGetGate(gate, out GateEntry entry) && entry.IsConsumable;

    /// <summary>按 Move 列表行号直读（0..99；未装载行 ⇒ null，同原版全零行的「零像」语义由调用方表达）。</summary>
    public static MoveEntry? TryGetMove(int row)
    {
        if (row < 0 || row >= MoveSlotCount)
        {
            return null;
        }

        return MoveSlots[row];
    }

    /// <summary>
    /// MoveList 消费扫描（<c>sub_14003F870</c> / CG 0x55 同款）：行号升序，
    /// 首个「<c>行.Gate ≤ 0x3E7 ∧ Gate[行.Gate] 自索引 ≤ 0x3E7 ∧ Gate[行.Gate].Map == map</c>」的行。
    /// ★ 照抄原版对<b>全零行</b>不设防（零行 Gate=0 → Gate[0].Map=0 会命中 map 0）。
    /// </summary>
    /// <returns>命中的行号；扫完 100 行无命中 ⇒ -1。</returns>
    public static int FindRowByTargetMap(int map)
    {
        for (int row = 0; row < MoveSlotCount; row++)
        {
            MoveEntry? entry = MoveSlots[row];
            int gate = entry?.Gate ?? 0;
            if ((uint)gate <= GateMaxConsumableIndex
                && GateEntries[gate].Index <= GateMaxConsumableIndex
                && GateEntries[gate].Map == map)
            {
                return row;
            }
        }

        return -1;
    }

    public static void LoadGates(IEnumerable<GateEntry> entries)
    {
        // ★ 2026-11-03（高/危报告 TeleportTables.cs:180）：重装必须**先清表**。
        //   此前只把 GateCount 归零、不清数组 ⇒ 重复装载后「新表里没有的旧门」仍留在槽内，
        //   并被 IsGateConsumable 判为可消费（S12 Init / S13 map clear 都在装载前清表）。
        Array.Clear(GateEntries);
        Array.Clear(GateLoaded);
        GateCount = 0;
        foreach (GateEntry entry in entries)
        {
            if (entry.Index < 0 || entry.Index >= GateSlotCount)
            {
                continue;
            }

            GateEntries[entry.Index] = entry;
            GateLoaded[entry.Index] = true;
            GateCount++;
        }
    }

    public static void LoadMoves(IEnumerable<MoveEntry> entries)
    {
        // ★ 同上：装载前清表（S13 CMove::Load 装载前 clear）。
        Array.Clear(MoveSlots);
        MoveCount = 0;
        foreach (MoveEntry entry in entries)
        {
            if (entry.Index < 0 || entry.Index >= MoveSlotCount)
            {
                continue;
            }

            MoveSlots[entry.Index] = entry;
            MoveCount++;
        }
    }

    public static void Clear()
    {
        Array.Clear(GateEntries);
        Array.Clear(GateLoaded);
        Array.Clear(MoveSlots);
        GateCount = 0;
        MoveCount = 0;
    }
}

/// <summary>
/// 两张传送表的真实数据源装载器（第四十六轮）：
/// <c>Data\Move\Gate.xml</c>（[PathInfo] <c>Gate</c> 键，<c>sub_140360D00</c>）与
/// <c>Data\Move\Move.txt</c>（[PathInfo] <c>Move</c> 键，<c>sub_1403E2C90</c>）。
/// 原版由 <c>[ServerInfo] Move loaded successfully</c> 块（<c>sub_14043ECA0</c>）统一次序装载：
/// Gate → Move → MoveSummon → FreeChannelSwitch（后两件本轮不部署，登记）。
/// </summary>
internal static class TeleportTableLoader
{
    /// <summary>Gate.xml 根元素名（原版比较的也是它）。</summary>
    public const string GateRoot = "GateData";

    /// <summary>MemScript 词法的数值通配（<c>*</c> ⇒ −1，经典 GetNumber 语义）。</summary>
    public const char Wildcard = '*';

    public static IReadOnlyList<TeleportTables.GateEntry> LoadGates(
        string path,
        ServerLog? log,
        out GateTableLoadReport report)
    {
        var definitions = new List<TeleportTables.GateEntry>();
        if (!TryOpen(path, GateRoot, log, "Gate", out XDocument? document, out string? error))
        {
            report = new GateTableLoadReport { Error = error };
            return definitions;
        }

        int rows = 0;
        int rejected = 0;
        foreach (XElement element in document!.Root!.Elements("Gate"))
        {
            rows++;
            // ★ 2026-10-31 修 D10：原生 MemScript/atoi 对缺失或非数字 Index 取 0（不是 -1 丢行）。
            int index = GetInt(element, "Index", 0);
            if (index < 0 || index >= TeleportTables.GateSlotCount)
            {
                rejected++;
                continue;
            }

            definitions.Add(new TeleportTables.GateEntry(
                index,
                GetInt(element, "Flag", 0),
                GetInt(element, "Map", 0),
                GetInt(element, "X", 0),
                GetInt(element, "Y", 0),
                GetInt(element, "TX", 0),
                GetInt(element, "TY", 0),
                GetInt(element, "TargetGate", 0),
                GetInt(element, "Dir", 0),
                GetInt(element, "MinLevel", 0),
                GetInt(element, "MaxLevel", 0),
                GetInt(element, "MinReset", 0),
                GetInt(element, "MaxReset", 0),
                GetInt(element, "AccountLevel", 0)));
        }

        report = new GateTableLoadReport { Rows = rows, Definitions = definitions.Count, IndexRejected = rejected };
        log?.Info($"[Gate] 装载完成：行 {rows} ⇒ 门 {definitions.Count}（Index 越界拒 {rejected}）");
        return definitions;
    }

    /// <summary>
    /// Move.txt（MemScript 词法）：注释行 <c>//</code> 跳过 · <c>end</c> 终止 ·
    /// 列序 = Index/Name/RequireMoney/MinLevel/MaxLevel/MinReset/MaxReset/AccountLevel/
    /// Gate/Difc.Order/AlphabetOrder/MonsterClassification · 数值列 <c>*</c> ⇒ −1。
    /// </summary>
    public static IReadOnlyList<TeleportTables.MoveEntry> LoadMoves(
        string path,
        ServerLog? log,
        out MoveListLoadReport report)
    {
        var definitions = new List<TeleportTables.MoveEntry>();
        if (!File.Exists(path))
        {
            string error = $"表文件缺失：{path}";
            log?.Warn($"[Move] {error}");
            report = new MoveListLoadReport { Error = error };
            return definitions;
        }

        int rows = 0;
        int rejected = 0;
        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            string[] tokens = SplitTokens(line);
            if (tokens.Length == 1 && tokens[0] == "end")
            {
                break;
            }

            if (tokens.Length < 12)
            {
                continue;
            }

            rows++;
            int index = ParseInt(tokens[0]);
            if (index < 0 || index >= TeleportTables.MoveSlotCount)
            {
                rejected++;
                log?.Warn($"[Move][Load] Index overflow [index:{index}]");
                continue;
            }

            definitions.Add(new TeleportTables.MoveEntry(
                index,
                tokens[1],
                ParseInt(tokens[2]),
                ParseInt(tokens[3]),
                ParseInt(tokens[4]),
                ParseInt(tokens[5]),
                ParseInt(tokens[6]),
                ParseInt(tokens[7]),
                ParseInt(tokens[8]),
                (sbyte)ParseInt(tokens[9]),
                (sbyte)ParseInt(tokens[10]),
                ParseInt(tokens[11])));
        }

        report = new MoveListLoadReport { Rows = rows, Definitions = definitions.Count, IndexRejected = rejected };
        log?.Info($"[Move] 装载完成：行 {rows} ⇒ 记录 {definitions.Count}（Index 越界拒 {rejected}）");
        return definitions;
    }

    /// <summary>
    /// MemScript 分词：空白分隔 + <c>"…"</c> 引号段整体成词（引号剥除）。
    /// </summary>
    private static string[] SplitTokens(string line)
    {
        var tokens = new List<string>();
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            if (i >= line.Length)
            {
                break;
            }

            if (line[i] == '"')
            {
                int end = line.IndexOf('"', i + 1);
                if (end < 0)
                {
                    tokens.Add(line[(i + 1)..]);
                    break;
                }

                tokens.Add(line[(i + 1)..end]);
                i = end + 1;
                continue;
            }

            int start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            tokens.Add(line[start..i]);
        }

        return tokens.ToArray();
    }

    private static int ParseInt(string token)
    {
        if (token.Length == 1 && token[0] == Wildcard)
        {
            return -1;
        }

        return int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : 0;
    }

    private static bool TryOpen(
        string path,
        string rootName,
        ServerLog? log,
        string tag,
        out XDocument? document,
        out string? error)
    {
        document = null;
        error = null;
        if (!File.Exists(path))
        {
            error = $"表文件缺失：{path}";
            log?.Warn($"[{tag}] {error}");
            return false;
        }

        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex)
        {
            error = $"解析失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            log?.Warn($"[{tag}] {error}");
            return false;
        }

        if (document.Root is null || document.Root.Name.LocalName != rootName)
        {
            error = $"根元素不是 <{rootName}>：{path}（实得 <{document.Root?.Name.LocalName ?? "null"}>）";
            log?.Warn($"[{tag}] {error}");
            return false;
        }

        return true;
    }

    private static int GetInt(XElement element, string attribute, int fallback)
    {
        XAttribute? value = element.Attribute(attribute);
        if (value is null)
        {
            return fallback;
        }

        return int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;
    }
}

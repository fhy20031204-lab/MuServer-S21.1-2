namespace MuServer.GameServer;

/// <summary>
/// Quest 需求表 —— 原版 <c>unk_14434C038</c>（<b>124 B/条</b>，计数 <c>qword_14434F0A8</c>）的重建，
/// 装载器 = <c>sub_140429830</c>（863 B，<b>MemScript 空白分词器</b>）。
///
/// <para><b>数据源（一手，第一百零七轮）</b>：<c>[PathInfo] QuestObjective</c> = <c>Quest\QuestObjective.txt</c>
/// （空白分隔的文本表，非 XML）。</para>
///
/// <para><b>★★ 31 列 ↔ 124 B 的闭合（本轮最强一环）</b>：文件表头正好 <b>31 列</b>，
/// 而读侧 <c>sub_140429B90</c> 的取值下标与之<b>逐项对上</b>：</para>
/// <code>
/// [0]  Number        [1]  Type          [2]  Index         [3]  Quantity
/// [4]  Level         [5..7] Option1..3   [8]  NewOption     [9]  DropMinLevel
/// [10] DropMaxLevel  [11] ItemDropRate  [12] RequireIndex  [13] RequireState
/// [14] PartyMode     [15..30] 16 职业列（DW DK FE MG DL SU RF GL RW SL GC LM KM IK AL CS）
/// ⇒ 31 × 4 = 124 B
/// </code>
/// <para>★ 读侧直证：<c>v7[12]</c> = 任务 ID（<c>RequireIndex</c>）· <c>v7[13]</c> = 期望位图状态
/// （<c>RequireState</c>）· <c>v7[15 + 职业索引]</c> = 职业要求（<c>PartyMode</c> 在 <c>[14]</c>，
/// 故职业列从 <c>[15]</c> 起）· <c>v7[1]</c> = 类型（<c>0</c> 恒 0 / <c>1</c>→物品 / <c>2</c>→金币 / <c>4</c>→表）
/// · <c>v7[3]</c> = 数量门槛（与 <c>v11</c> 比较）。<b>语义自洽</b>：样例行 <c>Type=2 / Quantity=1000000</c>
/// 正是「需 100 万金币」。</para>
///
/// <para><b>已知偏差（登记，不得当作已验收）</b>：</para>
/// <list type="bullet">
/// <item><b>① <c>*</c> 的数值语义未取证</b>：文件里 <c>DropMinLevel/DropMaxLevel/ItemDropRate</c>
///   三列出现 <c>*</c>（= 无限制），装载器伪码只见 <c>(int)*(float*)(v4+280)</c> 的通用取值、
///   无特例分支 ⇒ 本仓按 <b>0</b> 解析并计数（<see cref="StarCount"/>）。⚠ 未取 MemScript 对
///   非数字 token 的数值语义 ⇒ 该三列<b>不得消费</b>。</item>
/// <item><b>② 表空 ⇒ 需求判定恒「通过」</b>（读侧 <c>if (v3 &lt;= 0) return 1</c> 直证）——
///   本表未装载时与原版空表同形，**不是**「无需求」的业务含义。</item>
/// </list>
/// </summary>
internal sealed class QuestObjectiveTable
{
    /// <summary>列数（31）—— 也是记录的 dword 数。</summary>
    public const int ColumnCount = 31;

    /// <summary>
    /// 记录字节数 —— ★ <b>推导式</b>（<see cref="ColumnCount"/>×4），不写死 124：
    /// 让「记录宽 == 124」成为算式校验而非同源恒真（同 <see cref="QuestTable.RecordSize"/>）。
    /// </summary>
    public const int RecordSize = ColumnCount * 4;

    /// <summary>职业列起始下标（<c>PartyMode</c> 占 <c>[14]</c>）。</summary>
    public const int ClassColumnBase = 15;

    /// <summary>列名（顺序 = 记录内 dword 下标，与文件表头逐字对应）。</summary>
    public static readonly string[] Columns =
    [
        "Number", "Type", "Index", "Quantity", "Level", "Option1", "Option2", "Option3", "NewOption",
        "DropMinLevel", "DropMaxLevel", "ItemDropRate", "RequireIndex", "RequireState", "PartyMode",
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "LM", "KM", "IK", "AL", "CS",
    ];

    /// <summary>一条 124 B 记录（31 个 dword；下标见 <see cref="Columns"/>）。</summary>
    /// <remarks>
    /// ★ 2026-11-03（高/危报告 <c>QuestObjectiveTable.cs:59</c>）：记录**直接持有外部数组**，
    /// 且所有属性都按固定下标读（<c>[12]/[13]</c>、<c>[15+职业]</c> …）。此前构造不校验长度
    /// ⇒ 任何 <c>new QuestObjective(new int[4])</c>（测试、装配、后续重构）都会在首次访问时抛
    /// <see cref="IndexOutOfRangeException"/>。现在构造处硬校验 <see cref="ColumnCount"/>。
    /// </remarks>
    internal sealed record QuestObjective
    {
        /// <summary>构造：列数必须恰为 <see cref="ColumnCount"/>。</summary>
        internal QuestObjective(int[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (values.Length != ColumnCount)
            {
                throw new ArgumentException(
                    $"QuestObjective 需要 {ColumnCount} 列，实得 {values.Length} 列", nameof(values));
            }

            Values = values;
        }

        /// <summary>31 个 dword 的原始列（长度恒 = <see cref="ColumnCount"/>）。</summary>
        public int[] Values { get; }

        /// <summary>类型（<c>[1]</c>）。</summary>
        public int Type => Values[1];

        /// <summary>
        /// 目标物品主码（<c>[2]</c>）。★ 一手锚点：原版 124B 记录 <c>+8</c> 与地面物主码比较
        /// （<c>sub_140395E60</c> L282，QuestObjectiveItemCount 门）。
        /// </summary>
        public int ItemIndex => Values[2];

        /// <summary>
        /// 目标物品等级（<c>[4]</c>）。★ 一手锚点：原版记录 <c>+16</c> 与地面槽 <c>+8</c> 比较（L286）。
        /// </summary>
        public int Level => Values[4];

        /// <summary>数量门槛（<c>[3]</c>）。</summary>
        public int Quantity => Values[3];

        /// <summary>任务 ID（<c>[12]</c> = <c>RequireIndex</c>）。</summary>
        public int RequireIndex => Values[12];

        /// <summary>期望位图状态（<c>[13]</c> = <c>RequireState</c>）。</summary>
        public int RequireState => Values[13];

        /// <summary>职业要求（<c>[15 + 职业索引]</c>）；越界 ⇒ 0。</summary>
        public int ClassRequirementOf(int classIndex)
        {
            int at = ClassColumnBase + classIndex;
            return classIndex >= 0 && at < Values.Length ? Values[at] : 0;
        }
    }

    private readonly List<QuestObjective> _rows = [];

    /// <summary>空表 —— 文件缺失/解析失败时的降级值（与原版 <c>qword_14434F0A8 == 0</c> 同形）。</summary>
    public static QuestObjectiveTable Empty { get; } = new();

    /// <summary>当前安装的表；未装载 ⇒ <see cref="Empty"/>。</summary>
    public static QuestObjectiveTable Current { get; private set; } = Empty;

    /// <summary>安装/卸载（null ⇒ 回 <see cref="Empty"/>）。</summary>
    public static void Install(QuestObjectiveTable? table) => Current = table ?? Empty;

    /// <summary>已装载行数。</summary>
    public int Count => _rows.Count;

    /// <summary>装载期遇到的 <c>*</c> 个数（偏差 ① 的可见化计数）。</summary>
    public int StarCount { get; private set; }

    /// <summary>装载期跳过的格式错误行数（原版 MemScript 会抛；本仓计数并跳过，登记偏差）。</summary>
    public int MalformedCount { get; private set; }

    /// <summary>是否见到 <c>end</c> 终止标记（MemScript 词法；装载器伪码 <c>aEnd_176</c> 逐字节比较即此项）。</summary>
    public bool EndMarkerSeen { get; private set; }

    /// <summary>全部行（只读视图，供读侧扫描）。</summary>
    public IReadOnlyList<QuestObjective> Rows => _rows;

    /// <summary>从文件加载；缺失/解析失败 ⇒ 抛 <see cref="InvalidDataException"/>。
    /// 原生 `sub_140429830` 在 MemScript 装载失败后打 `Error - %s file load failed!` 并
    /// 跳入 `int3` 填充（`0x140429B8E`），等同 `__debugbreak` 硬停。</summary>
    public static QuestObjectiveTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            string error = $"[QuestObjectiveTable] QuestObjective.txt 缺失（{path}）";
            log?.Warn(error);
            throw new InvalidDataException(error);
        }

        try
        {
            QuestObjectiveTable table = Parse(File.ReadAllLines(path));
            log?.Info($"[QuestObjectiveTable] 已加载 {path}：{table.Count} 行（{ColumnCount} 列 / {RecordSize} B；" +
                      $"`*` {table.StarCount} 个）");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[QuestObjectiveTable] QuestObjective.txt 解析失败（{path}）：{exception.Message}");
            throw new InvalidDataException($"QuestObjective.txt load failed: {path}", exception);
        }
    }

    /// <summary>
    /// 解析 MemScript 空白分隔文本：跳过空行与 <c>//</c> 注释行，<b>遇 <c>end</c> 终止</b>，
    /// 其余每行取前 31 个 token 作 dword。
    /// <para>★ <c>end</c> 终止是**一手**：装载器 <c>sub_140429830</c> 的
    /// <c>v6 = aEnd_176[v5++]; if (v6 != *(v4+v5+283)) break; if (v5 == 4) return;</c>
    /// —— 逐字节比较的正是 <c>"end"</c>（同 EffectTable 的 <c>end</c> 尾标记，第十九/二十六轮）。</para>
    /// </summary>
    public static QuestObjectiveTable Parse(IEnumerable<string> lines)
    {
        var table = new QuestObjectiveTable();
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (line == "end")
            {
                table.EndMarkerSeen = true;
                break;
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < ColumnCount)
            {
                // 原版 MemScript 读不满会走其错误路径；本仓计数跳过（登记偏差），不静默截断。
                table.MalformedCount++;
                continue;
            }

            var values = new int[ColumnCount];
            for (int i = 0; i < ColumnCount; i++)
            {
                string token = tokens[i];
                if (token == "*")
                {
                    // ⚠ 偏差 ①：MemScript 对 `*` 的数值语义未取证 ⇒ 按 0 解析并计数，该列不得消费。
                    table.StarCount++;
                    values[i] = 0;
                }
                else
                {
                    values[i] = int.TryParse(token, out int parsed) ? parsed : 0;
                }
            }

            table._rows.Add(new QuestObjective(values));
        }

        return table;
    }
}

using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// ★ 第一百零七轮续八：Quest 奖励表 —— 原版 <c>sub_14042AA60</c>（3871 B）装载的
/// <c>QuestReward.xml</c>，<c>&lt;Reward&gt;</c> 节点 → <b>116 B 记录（29 dword）</b>；
/// 消费方 = <c>sub_14042B990</c>（2556 B，奖励施加）。
///
/// <para><b>数据源（一手）</b>：<c>GameServerInfo - Path.dat</c> 的
/// <c>[PathInfo] QuestReward</c> = <c>Quest\QuestReward.xml</c>（编排器 <c>sub_14043EE40</c> 的
/// <c>+50444</c> 槽 —— ⚠ 该槽位对位仍是<b>推定</b>，见取证档 §5.2）；
/// 装载器内 <c>j_strcmp</c> 逐字比较 <c>"QuestReward"</c> / <c>"Reward"</c>。</para>
///
/// <para><b>★★ 记录布局（29 dword = 116 B，与 <c>sub_14042B990</c> 的取值下标逐项对上）</b>：</para>
/// <code>
/// [0]  Type           [1]  GremoryEnabled   [2]  Index      [3]  SubIndex
/// [4]  Value          [5]  Level            [6]  Durability [7..9]  Option1..3
/// [10] NewOption      [11] RequireIndex     [12] RequireState
/// [13..28] 16 职业列（DW DK FE MG DL SU RF GL RW SL GC LM KM IK AL CS）
/// </code>
/// <para>★ 直证：<c>sub_14042B990</c> 用 <c>*v7</c>=Type · <c>v7[2]</c>=Index ·
/// <c>v7[4]</c>=Value · <c>v7[6]</c>=Durability · <c>v7[11]</c>=RequireIndex ·
/// <c>v7[12]</c>=RequireState · <c>v7[13 + 职业索引]</c>=职业要求 —— 与 XML 属性序
/// <b>逐位吻合</b>；<c>[3]</c> 由装载器伪码里那个 <c>aSubindex</c> 比较定名
/// （S21 文件未列该属性 ⇒ 恒 0）。</para>
///
/// <para><b>动作类型（<c>Type</c>，<c>sub_14042B990</c> 的分派键）</b>：
/// <c>1</c>=加可用点数 · <c>2</c>=职业升级到 1st · <c>4</c>=特殊（发 11 B 帧 + level&gt;220 加成）·
/// <c>5</c>=物品 · <c>8</c>=特殊 · <c>16</c>=升 2nd（+ 内部通道）· <c>32</c>/<c>64</c>=升 3rd/4th ·
/// <c>128</c>=随机。</para>
///
/// <para>⚠ <b>本类只做装载，不做施加</b>：施加侧 <c>sub_14042B990</c> 依赖未取证的
/// <c>sub_140422FF0</c>（通知）/ <c>sub_1403FCF90</c> / <c>sub_1404CA2E0</c>（内部通道），
/// 见取证档 §5.6 ⇒ 本表<b>当前无生产消费者</b>，由自检覆盖。</para>
/// </summary>
internal sealed class QuestRewardTable
{
    /// <summary>记录 dword 数（29）。</summary>
    public const int FieldCount = 29;

    /// <summary>记录字节数（29 × 4）。</summary>
    public const int RecordSize = FieldCount * 4;

    /// <summary>职业列起始下标。</summary>
    public const int ClassFieldBase = 13;

    /// <summary>S21 职业列名（顺序 = 记录内索引 13..28）。</summary>
    public static readonly string[] ClassColumns =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "LM", "KM", "IK", "AL", "CS",
    ];

    /// <summary>一条 116 B 奖励记录。</summary>
    /// <remarks>
    /// ★ 2026-11-03（高/危报告 <c>QuestRewardTable.cs:56</c>）：与
    /// <see cref="QuestObjectiveTable.QuestObjective"/> 同型缺口 —— 记录直接持有外部数组、
    /// 全部属性按固定下标读，构造处不校验长度 ⇒ <c>new QuestReward(new int[4])</c> 在首次访问即抛
    /// <see cref="IndexOutOfRangeException"/>。此处按 <see cref="FieldCount"/> 硬校验。
    /// </remarks>
    internal sealed record QuestReward
    {
        /// <summary>构造：列数必须恰为 <see cref="FieldCount"/>。</summary>
        internal QuestReward(int[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (values.Length != FieldCount)
            {
                throw new ArgumentException(
                    $"QuestReward 需要 {FieldCount} 列，实得 {values.Length} 列", nameof(values));
            }

            Values = values;
        }

        /// <summary>29 个 dword 的原始列（长度恒 = <see cref="FieldCount"/>）。</summary>
        public int[] Values { get; }

        /// <summary>动作类型（<c>[0]</c>）—— <c>sub_14042B990</c> 的分派键。</summary>
        public int Type => Values[0];

        /// <summary>GremoryCase 开关（<c>[1]</c>）。</summary>
        public int GremoryEnabled => Values[1];

        /// <summary>物品/索引（<c>[2]</c>）。</summary>
        public int Index => Values[2];

        /// <summary>数量/值（<c>[4]</c>）。</summary>
        public int Value => Values[4];

        /// <summary>归属任务 ID（<c>[11]</c> = <c>RequireIndex</c>）。</summary>
        public int RequireIndex => Values[11];

        /// <summary>期望位图状态（<c>[12]</c> = <c>RequireState</c>）。</summary>
        public int RequireState => Values[12];

        /// <summary>职业要求（<c>[13 + 职业索引]</c>）；越界 ⇒ 0。</summary>
        public int ClassRequirementOf(int classIndex)
        {
            int at = ClassFieldBase + classIndex;
            return classIndex >= 0 && at < Values.Length ? Values[at] : 0;
        }
    }

    private readonly List<QuestReward> _rows = [];

    /// <summary>空表。</summary>
    public static QuestRewardTable Empty { get; } = new();

    /// <summary>当前安装的表；未装载 ⇒ <see cref="Empty"/>。</summary>
    public static QuestRewardTable Current { get; private set; } = Empty;

    /// <summary>安装/卸载（null ⇒ 回 <see cref="Empty"/>）。</summary>
    public static void Install(QuestRewardTable? table) => Current = table ?? Empty;

    /// <summary>已装载记录数。</summary>
    public int Count => _rows.Count;

    /// <summary>全部记录（只读视图）。</summary>
    public IReadOnlyList<QuestReward> Rows => _rows;

    /// <summary>按归属任务 ID 取记录（原版是树 + lower-bound 查找；本仓按 <c>RequireIndex</c>
    /// 线性筛选，命中集合与树一致）。</summary>
    public List<QuestReward> ForQuest(int questId)
    {
        var result = new List<QuestReward>();
        foreach (QuestReward row in _rows)
        {
            if (row.RequireIndex == questId)
            {
                result.Add(row);
            }
        }

        return result;
    }

    /// <summary>装载器 strtol 语义（缺属性 = 0）。</summary>
    private static int ParseInt(string? token) => int.TryParse(token, out int value) ? value : 0;

    /// <summary>从文件加载；缺失/解析失败 ⇒ 抛 <see cref="InvalidDataException"/>（原生
    /// `sub_14042AA60` 在 MemScript 装载失败后打 `Error - %s file load failed!` 并
    /// `std::_Xlength_error()`，属硬停而非空表续跑）。</summary>
    public static QuestRewardTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            string error = $"[QuestRewardTable] QuestReward.xml 缺失（{path}）";
            log?.Warn(error);
            throw new InvalidDataException(error);
        }

        try
        {
            QuestRewardTable table = Parse(File.ReadAllText(path));
            log?.Info($"[QuestRewardTable] 已加载 {path}：{table.Count} 条奖励记录（{RecordSize} B/条）");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[QuestRewardTable] QuestReward.xml 解析失败（{path}）：{exception.Message}");
            throw new InvalidDataException($"QuestReward.xml load failed: {path}", exception);
        }
    }

    /// <summary>解析 <c>QuestReward.xml</c> 的 <c>&lt;Reward&gt;</c> 节点（29 dword 布局）。</summary>
    public static QuestRewardTable Parse(string xmlContent)
    {
        var table = new QuestRewardTable();
        foreach (XElement node in XDocument.Parse(xmlContent).Root!.Elements("Reward"))
        {
            var values = new int[FieldCount];
            values[0] = ParseInt(node.Attribute("Type")?.Value);
            values[1] = ParseInt(node.Attribute("GremoryEnabled")?.Value);
            values[2] = ParseInt(node.Attribute("Index")?.Value);
            values[3] = ParseInt(node.Attribute("SubIndex")?.Value);
            values[4] = ParseInt(node.Attribute("Value")?.Value);
            values[5] = ParseInt(node.Attribute("Level")?.Value);
            values[6] = ParseInt(node.Attribute("Durability")?.Value);
            values[7] = ParseInt(node.Attribute("Option1")?.Value);
            values[8] = ParseInt(node.Attribute("Option2")?.Value);
            values[9] = ParseInt(node.Attribute("Option3")?.Value);
            values[10] = ParseInt(node.Attribute("NewOption")?.Value);
            values[11] = ParseInt(node.Attribute("RequireIndex")?.Value);
            values[12] = ParseInt(node.Attribute("RequireState")?.Value);
            for (int i = 0; i < ClassColumns.Length; i++)
            {
                values[ClassFieldBase + i] = ParseInt(node.Attribute(ClassColumns[i])?.Value);
            }

            table._rows.Add(new QuestReward(values));
        }

        return table;
    }
}

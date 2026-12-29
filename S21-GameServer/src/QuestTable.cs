using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>
/// Quest 定义表 —— 原版 <c>unk_144340C78</c>（<b>92 B/条</b>，计数 <c>n0x1F3_0</c> @ <c>0x14434C028</c>）的重建，
/// 装载器 = <c>sub_140421950</c>（2390 B）。
///
/// <para><b>数据源（一手，第一百零七轮）</b>：<c>GameServerInfo - Path.dat</c> 的
/// <c>[PathInfo] Quest</c> = <c>Quest\Quest.xml</c>；XML 节点名 <c>Quest</c> / <c>QuestData</c>
/// 与属性名均由装载器<b>逐字 <c>j_strcmp</c> 直证</b>。</para>
///
/// <para><b>记录布局（三方闭合：写侧装载器 × XML 属性 × 读侧 <c>sub_1404222B0</c>）</b>：</para>
/// <code>
/// +0  = Index              （XML "Index"）
/// +4  = StartType          （XML "StartType"，strtol 十/十六进制双认）
/// +8  = MonsterClass       （XML "MonsterClass"）
/// +12 = RequireMinLevel    （XML "RequireMinLevel"，-1 = 无门）
/// +16 = RequireMaxLevel    （XML "RequireMaxLevel"，-1 = 无门）
/// +20 = RequireMinReset    （XML "RequireMinReset"，-1 = 无门）
/// +24 = RequireMaxReset    （XML "RequireMaxReset"，-1 = 无门）
/// +28 + 4*i = 职业要求[i]  （XML 16 列：DW DK FE MG DL SU RF GL RW SL GC LM KM IK AL CS）
/// ⇒ 28 + 16×4 = 92 B
/// </code>
/// <para>旁证：装载器 <c>memset(v77+12, 0, 64)</c> 的 <b>64 B</b> 正是职业区。</para>
///
/// <para><b>★★ 代别陷阱</b>：职业列 <b>S20 = 15 个（<c>DW…AL</c>）/ S21 = 16 个（多 <c>CS</c>）</b>
/// ⇒ 记录 <b>88 B vs 92 B</b>。两代文件全文只差 58 行（含版本头）、条目数都是 15 条 ⇒
/// <b>装错代不报错、不空表，只让职业门静默错位一列</b>（同第七十二轮脚本代别）。
/// 本表按 <b>S21</b> 16 列解析，并在自检里钉住 <c>CS</c> 列存在。</para>
///
/// <para><b>职业列语义（读侧 <c>sub_1404222B0</c> 定案）</b>：<c>Class[i] == 0</c> ⇒ 该职业不可接此任务；
/// 否则要求 <c>Class[i] == sess+183(ChangeUp) + 1</c>（1 = 一转前 / 2 = 一转 / 3 = 二转 …）。</para>
/// </summary>
internal sealed class QuestTable
{
    /// <summary>职业列数（S21 代；S20 代是 15 —— 见类注释「代别陷阱」）。</summary>
    public const int ClassCount = 16;

    /// <summary>记录头字节数（<c>Index/StartType/MonsterClass/RequireMin/MaxLevel/RequireMin/MaxReset</c> = 7 dword）。</summary>
    public const int HeaderSize = 28;

    /// <summary>
    /// 记录字节数 —— ★ <b>推导式</b>（<see cref="HeaderSize"/> + <see cref="ClassCount"/>×4），
    /// 不写死 92：这样「记录宽 == 92」这条断言才是**算式校验**而不是同源恒真
    /// （第七十八轮点名形态；改职业列数 ⇒ 记录宽跟着变 ⇒ 断言当场红）。
    /// </summary>
    public const int RecordSize = HeaderSize + (ClassCount * 4);

    /// <summary>S21 代职业列名（顺序 = 记录内索引 0..15，由 <c>sub_1404B5130</c> 名表定序）。</summary>
    public static readonly string[] ClassColumns =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "LM", "KM", "IK", "AL", "CS",
    ];

    /// <summary>一条 92 B 记录（不可变）。</summary>
    internal sealed record QuestRecord(
        int Index,
        int StartType,
        int MonsterClass,
        int RequireMinLevel,
        int RequireMaxLevel,
        int RequireMinReset,
        int RequireMaxReset,
        int[] ClassRequirement)
    {
        /// <summary>该职业（<paramref name="classIndex"/> = <c>sess+180</c>）的职业要求列值；越界 ⇒ 0。</summary>
        public int ClassRequirementOf(int classIndex) =>
            classIndex >= 0 && classIndex < ClassRequirement.Length ? ClassRequirement[classIndex] : 0;
    }

    private readonly Dictionary<int, QuestRecord> _byIndex = [];

    /// <summary>空表 —— 文件缺失/解析失败时的降级值（与原版 <c>n0x1F3_0 == 0</c> 同形：查无记录）。</summary>
    public static QuestTable Empty { get; } = new();

    /// <summary>当前安装的表；未装载 ⇒ <see cref="Empty"/>。</summary>
    public static QuestTable Current { get; private set; } = Empty;

    /// <summary>安装/卸载（null ⇒ 回 <see cref="Empty"/>；台架 try/finally 隔离用）。</summary>
    public static void Install(QuestTable? table) => Current = table ?? Empty;

    /// <summary>已装载条目数（诊断/自检用）。</summary>
    public int Count => _byIndex.Count;

    /// <summary>按任务 ID 查记录（原版 <c>sub_1404222B0</c> 的线性扫描等价物：本仓用字典，
    /// 命中集合与扫描一致 —— 原版对重复 Index 取首个命中，本表同样「首个胜出」）。</summary>
    public QuestRecord? Find(int questIndex) =>
        _byIndex.TryGetValue(questIndex, out QuestRecord? record) ? record : null;

    /// <summary>装载器 strtol 语义（缺属性 = 0）。</summary>
    private static int ParseInt(string? token) => int.TryParse(token, out int value) ? value : 0;

    /// <summary>从文件加载；缺失/解析失败 ⇒ 抛 <see cref="InvalidDataException"/>。
    /// 原生 `sub_140421950` 失败支打 `Error - %s file load failed!` 后跳入 `int3` 填充
    /// （`0x1404222A5`），等同 `__debugbreak` 硬停。</summary>
    public static QuestTable Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            string error = $"[QuestTable] Quest.xml 缺失（{path}）";
            log?.Warn(error);
            throw new InvalidDataException(error);
        }

        try
        {
            QuestTable table = Parse(File.ReadAllText(path));
            log?.Info($"[QuestTable] 已加载 {path}：{table.Count} 条任务定义（{ClassCount} 职业列）");
            return table;
        }
        catch (Exception exception)
        {
            log?.Warn($"[QuestTable] Quest.xml 解析失败（{path}）：{exception.Message}");
            throw new InvalidDataException($"Quest.xml load failed: {path}", exception);
        }
    }

    /// <summary>解析 <c>Quest.xml</c> 的 <c>&lt;QuestData&gt;</c> 节点（16 职业列按 <see cref="ClassColumns"/> 顺序）。</summary>
    public static QuestTable Parse(string xmlContent)
    {
        var table = new QuestTable();
        foreach (XElement node in XDocument.Parse(xmlContent).Root!.Elements("QuestData"))
        {
            int index = ParseInt(node.Attribute("Index")?.Value);
            var classes = new int[ClassCount];
            for (int i = 0; i < ClassCount; i++)
            {
                classes[i] = ParseInt(node.Attribute(ClassColumns[i])?.Value);
            }

            var record = new QuestRecord(
                index,
                ParseInt(node.Attribute("StartType")?.Value),
                ParseInt(node.Attribute("MonsterClass")?.Value),
                ParseInt(node.Attribute("RequireMinLevel")?.Value),
                ParseInt(node.Attribute("RequireMaxLevel")?.Value),
                ParseInt(node.Attribute("RequireMinReset")?.Value),
                ParseInt(node.Attribute("RequireMaxReset")?.Value),
                classes);

            // 原版按 Index 直索引写入表；重复 Index 后写覆盖前写。本仓取「首个胜出」
            // （与原版线性扫描 sub_1404222B0 的命中语义一致，见 Find 注释）。
            _ = table._byIndex.TryAdd(index, record);
        }

        return table;
    }
}

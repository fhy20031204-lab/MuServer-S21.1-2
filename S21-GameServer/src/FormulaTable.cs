using System.Globalization;

namespace MuServer.GameServer;

/// <summary><c>Formula.txt</c> 的一个段（形如 <c>//SkillTree</c> + 紧随的段号）。</summary>
internal sealed record FormulaSection(string Name, int Type, IReadOnlyDictionary<int, string> Formulas);

/// <summary>
/// <c>Formula.txt</c> → 原版公式表 <c>qword_148AAF2B0</c> 的静态模型。
///
/// <para><b>原版结构</b>（一手取证：<c>sub_140309360</c> / <c>sub_140309210</c>）：
/// 记录下标 = <c>index + 400 × type</c>，**40 B/条** =
/// <c>+0</c> 有效性哨兵（<c>-1</c> ⇒ 无效）+ <c>+8</c> MSVC <c>std::string</c> 32 B
/// （<c>+8</c> SSO 缓冲 16 B / <c>+24</c> size / <b><c>+32</c> capacity ≤ 15 ⇒ 走内联</b>，
/// 原版就是拿这个判据取串）。</para>
///
/// <para><b><c>Formula.txt</c> 文本格式</b>：
/// <code>
/// //&lt;段名&gt;            ← 段头注释
/// &lt;段号&gt;               ← 裸整数行 = type
/// //Index    Formula
/// &lt;index&gt;  "&lt;printf 格式串&gt;"
/// ...
/// end                  ← 段结束
/// </code>
/// 段内可有被 <c>//</c> 注释掉的旧公式行（如 Character 段的 <c>//38</c>），须跳过。</para>
///
/// <para>★ <b><c>//SkillTree</c>（type 3）是大师技能树的地址空间</b>：
/// 大师树记录的职业块 <c>+28</c>（<c>ExtValue</c>）就是该段的 index。
/// 反证闭合：<c>byte_148ABAE38 − qword_148AAF2B0 = 0xBB88 = 48,008 = 40×400×3 + 8</c>
/// ⇒ 原版加载器算的串基址正是「type 3 区 + 8」。</para>
/// </summary>
internal sealed class FormulaTable
{
    /// <summary>单段最大 index（原版 <c>if (index &gt; 0x18F) return 0.0</c>）。</summary>
    public const int MaxIndex = 0x18F;

    /// <summary>每段保留 400 条（原版下标 = <c>index + 400 × type</c>）。</summary>
    public const int IndicesPerType = 400;

    /// <summary>原版记录步长。</summary>
    public const int RecordSize = 40;

    /// <summary><c>//SkillTree</c> 段号 —— 大师树 <c>ExtValue</c> 的地址空间。</summary>
    public const int SkillTreeType = 3;

    private readonly Dictionary<(int Type, int Index), string> _byKey;
    private readonly List<FormulaSection> _sections;

    private FormulaTable(List<FormulaSection> sections)
    {
        _sections = sections;
        _byKey = [];
        foreach (FormulaSection section in sections)
        {
            foreach (KeyValuePair<int, string> pair in section.Formulas)
            {
                _byKey[(section.Type, pair.Key)] = pair.Value;
            }
        }
    }

    public IReadOnlyList<FormulaSection> Sections => _sections;

    /// <summary>
    /// 运行期已装好的公式表（原版 <c>qword_148AAF2B0</c> 的静态模型）。
    /// 公式族 Lua API 从这里取串；<c>null</c> ⇒ 那些 API 一律返回 0（**不编造**）。
    /// </summary>
    public static FormulaTable? Current { get; private set; }

    public static void Install(FormulaTable? table) => Current = table;

    /// <summary>取一段公式串（<c>null</c> ⇒ 表未装或该 (type, index) 无公式）。</summary>
    public static bool TryGetCurrent(int type, int index, out string formula)
    {
        if (Current is null)
        {
            formula = string.Empty;
            return false;
        }

        return Current.TryGet(type, index, out formula);
    }

    /// <summary>总条数（所有段之和）。</summary>
    public int Count => _byKey.Count;

    public bool IsLoaded => true;

    public FormulaSection? FindSection(int type)
    {
        foreach (FormulaSection section in _sections)
        {
            if (section.Type == type)
            {
                return section;
            }
        }

        return null;
    }

    public bool TryGet(int type, int index, out string formula)
        => _byKey.TryGetValue((type, index), out formula!);

    /// <summary>
    /// 解析 <c>Formula.txt</c>。段头判据 = <c>//&lt;名&gt;</c> 行**紧随**一个裸整数行
    /// （这样文件开头的版权注释块不会被误当段名）。
    /// 解析失败 ⇒ 空表 + 告警（与原版一致的降级口径）。
    /// </summary>
    public static FormulaTable Load(string path, ServerLog? log, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"公式表文件缺失：{path}";
            log?.Warn($"[FormulaTable] {error}");
            return new FormulaTable([]);
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex)
        {
            error = $"读文件失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            log?.Warn($"[FormulaTable] {error}");
            return new FormulaTable([]);
        }

        var sections = new List<FormulaSection>();
        string? pendingName = null;
        string? currentName = null;
        int currentType = -1;
        Dictionary<int, string>? current = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                string body = line[2..].Trim();
                // 被注释掉的旧公式行（`//38  "…"`）⇒ 整行丢弃，不改段名
                if (body.Length > 0 && char.IsDigit(body[0]) && body.Contains('"'))
                {
                    continue;
                }

                pendingName = body;
                continue;
            }

            // 一手：MemScript 收尾逐字节 Ordinal（见 MiningTable 同注）⇒ 大写 END 不闭段。
            if (string.Equals(line, "end", StringComparison.Ordinal))
            {
                current = null;
                currentType = -1;
                currentName = null;
                continue;
            }

            // 裸整数 + 上一行是 //<名> ⇒ 段头
            if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int asType)
                && pendingName is not null)
            {
                currentName = pendingName;
                currentType = asType;
                current = new Dictionary<int, string>();
                sections.Add(new FormulaSection(currentName, currentType, current));
                pendingName = null;
                continue;
            }

            // `<index>\t\t"<format>"`
            int tab = line.IndexOf('"');
            if (tab > 0 && line.EndsWith('"') && current is not null)
            {
                string head = line[..tab].Trim();
                if (int.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                {
                    current[index] = line[(tab + 1)..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
                }
            }
        }

        int total = 0;
        foreach (FormulaSection section in sections)
        {
            total += section.Formulas.Count;
        }

        if (total == 0)
        {
            error = $"未解析出任何公式：{path}";
            log?.Warn($"[FormulaTable] {error}");
        }

        return new FormulaTable(sections);
    }
}

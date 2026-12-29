namespace MuServer.GameServer;

/// <summary>
/// 原版 <c>CExperienceTable</c>（装载器 <c>sub_14035CCB0</c>，件 = <c>Data/Util/ExperienceTable.txt</c>）
/// 的托管实装 —— <b>经验倍率表</b>，不是升级经验曲线。
///
/// <para><b>判据来源（一手伪码）</b>：行 = 9 个 int32（36 B），列序按件首注释
/// <c>MinLevel · MaxLevel · MinMasterLevel · MaxMasterLevel · MinReset · MaxReset ·
/// MinMasterReset · MaxMasterReset · ExperienceRate</c>；装载器逐列
/// <c>(int)*(float*)(memscript+280)</c>（向零截断）。两个取率口的列用法：</para>
/// <list type="bullet">
/// <item><c>sub_14035D070(unused, obj)</c> = <b>普通经验</b>口径：
///   列 0/1 对 <c>obj+184</c>（Level，<b>int16</b> 读法）、列 4/5 对 <c>obj+2320</c>（Reset）、
///   列 6/7 对 <c>obj+2324</c>（MasterReset）；命中 ⇒ 返回列 8；</item>
/// <item><c>sub_14035D130(unused, obj)</c> = <b>大师经验</b>口径：同一判据，只把第一对
///   换成列 2/3 对 <c>obj+1924</c>（MasterLevel）。
///   调用点选口径的旗 = 大师施放旗（<c>sub_1403F95B0:64..74</c> 的 <c>v10</c> =
///   <c>dword_1444D4970 ∧ Level ≥ 400 ∧ obj+183 ≥ 2</c>，我方 <c>RewardMasterLevelsEnabled</c> 同位）。</item>
/// </list>
///
/// <para><b>通配与缺省</b>：任一边界 <c>== -1</c> ⇒ 该轴不约束。件里写 <c>*</c> ——
/// MemScript 词法器 <c>sub_1403B9CE0:110..114</c> 对「独立一个 <c>*</c>」的 token 不跑 atof，
/// 而取常量 <c>dword_14083FA28</c>；脱壳镜像 <c>dump/GameServerU.exe</c> RVA <c>0x83FA28</c>
/// 直读 = <b>-1.0f</b> ⇒ <c>*</c> ⇒ int <b>-1</b> ⇒ 正是取率口比的 <c>-1</c>。
/// 表空（<c>dword_1492C4768 ≤ 0</c>）或全不命中 ⇒ 返回 <b>100</b>（恒等）。</para>
///
/// <para><b>消费位置</b>：四条经验发放支（<c>sub_1403F95B0</c> 单人/legacy、
/// <c>sub_1403FA570</c> 传统组队、<c>sub_1403FB380</c> 新式组队、<c>sub_140285C50</c>）
/// 的<b>末尾同一段</b>：<c>v = (上一段 × 地图率) / 100 × 本表率 / 100</c>
/// （<c>_r130_f95b0_exp.c:248</c>、<c>FA570:493</c>、<c>FB380:350</c>、<c>285C50:262</c>）——
/// 即本表是地图率之后、特性旗倍率之前的最后一段 <c>/100</c>。</para>
///
/// <para><b>已登记偏差（不伪造）</b>：</para>
/// <list type="bullet">
/// <item>率列写 <c>*</c> 时原生取 <c>*(unsigned int*)</c> = <c>0xFFFFFFFF</c>（天文数字，
///   原版自伤），我方经 <see cref="MonsterRewards.ScaleExperience"/> 既有的一致口径钳到 0；
///   S21 部署件从不这么写，三条率恒 100/100/50；</item>
/// <item>原版行缓冲分配 <c>sub_1404FFDD8(0x320)</c> 与「100 行 × 36 B」的算式对不上
///   （初始化环写满 100 行），本实现用数组 ⇒ 无越界，也<b>不复刻</b>那个容量缺陷；</item>
/// <item>S21 部署件第 1 行的 MasterLevel 界是 <c>0 .. *</c> ⇒ 大师口径下它<b>遮蔽</b>后两行
///   （首命中即返回），故现网三行的实际倍率恒 100 = 行为与接线前逐拍一致；
///   第 3 行的 50% 需改件（把第 1 行的 MasterLevel 界收紧）才生效 —— 这是原数据的事实，不改动。</item>
/// </list>
/// </summary>
internal static class ExperienceRateTable
{
    /// <summary>件里 <c>*</c>（DONT APPLY）的原生值 = MemScript 常量 <c>dword_14083FA28</c> = -1.0f。</summary>
    public const int Wildcard = -1;

    /// <summary>空表 / 全不命中的原生缺省倍率（百分数）。</summary>
    public const int DefaultPercent = 100;

    /// <summary>每行列数（<c>sub_14035CCB0</c> 逐行读 9 个 token）。</summary>
    public const int ColumnCount = 9;

    /// <summary>结束标记 token（原生逐字节比 <c>"end"</c>，见 <c>sub_14035CCB0:92..99</c>）。</summary>
    public const string EndToken = "end";

    public readonly record struct Row(int MinLevel, int MaxLevel, int MinMasterLevel, int MaxMasterLevel,
        int MinReset, int MaxReset, int MinMasterReset, int MaxMasterReset, int Rate);

    private static Row[] _rows = [];

    /// <summary>压力表：本表实际命中的次数（按口径分列），以及走 100 缺省的次数。</summary>
    public static int LevelHits { get; private set; }
    public static int MasterHits { get; private set; }
    public static int DefaultUsed { get; private set; }

    public static int Count => _rows.Length;
    public static bool IsLoaded => _rows.Length > 0;
    public static IReadOnlyList<Row> Rows => _rows;

    public static void Install(IEnumerable<Row> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _rows = [.. rows];
    }

    public static void Clear() => _rows = [];

    public static void ResetCounters()
    {
        LevelHits = 0;
        MasterHits = 0;
        DefaultUsed = 0;
    }

    /// <summary>
    /// <c>sub_14035D070</c> = 普通经验口径：<b>Level</b> 带 + Reset 带 + MasterReset 带。
    /// </summary>
    public static int ForLevel(int level, int reset, int masterReset)
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            Row row = _rows[i];
            if (InBand(row.MinLevel, row.MaxLevel, level)
                && InBand(row.MinReset, row.MaxReset, reset)
                && InBand(row.MinMasterReset, row.MaxMasterReset, masterReset))
            {
                LevelHits++;
                return row.Rate;
            }
        }

        DefaultUsed++;
        return DefaultPercent;
    }

    /// <summary>
    /// <c>sub_14035D130</c> = 大师经验口径：把第一对界换成 <b>MasterLevel</b>，其余两对同判据。
    /// </summary>
    public static int ForMasterLevel(int masterLevel, int reset, int masterReset)
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            Row row = _rows[i];
            if (InBand(row.MinMasterLevel, row.MaxMasterLevel, masterLevel)
                && InBand(row.MinReset, row.MaxReset, reset)
                && InBand(row.MinMasterReset, row.MaxMasterReset, masterReset))
            {
                MasterHits++;
                return row.Rate;
            }
        }

        DefaultUsed++;
        return DefaultPercent;
    }

    /// <summary>单轴界判据（伪码 <c>v == -1 ∨ v ≤ value</c> 与 <c>v == -1 ∨ v ≥ value</c>）。</summary>
    public static bool InBand(int min, int max, int value) =>
        (min == Wildcard || min <= value) && (max == Wildcard || max >= value);

    /// <summary>
    /// 解析件文本。规则照抄 MemScript 词法器 <c>sub_1403B9CE0</c>：
    /// 空白分隔、<c>//</c> 到行尾整段丢弃、独立 <c>*</c> ⇒ <see cref="Wildcard"/>、
    /// 数字按 float 取后<b>向零截断</b>；遇 <c>end</c> 或 EOF 收尾，不足 9 列的尾巴丢弃并计入
    /// <paramref name="incompleteTrailing"/>。
    /// </summary>
    public static ParseResult Parse(string text, out int incompleteTrailing)
    {
        ArgumentNullException.ThrowIfNull(text);
        var rows = new List<Row>();
        var values = new List<int>(ColumnCount);
        incompleteTrailing = 0;
        bool ended = false;

        int i = 0;
        while (!ended && i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && !(text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/'))
            {
                i++;
            }

            string token = text[start..i];
            if (token == EndToken)
            {
                ended = true;
                continue;
            }

            if (token == "*")
            {
                values.Add(Wildcard);
            }
            else if (TryTokenValue(token, out int value))
            {
                values.Add(value);
            }
            else
            {
                // 原生对认不出的 token 把值缓冲清零后继续（= 0）；这里同样推进，但把该列记 0 并计数。
                values.Add(0);
            }

            if (values.Count != ColumnCount)
            {
                continue;
            }

            rows.Add(new Row(values[0], values[1], values[2], values[3], values[4], values[5],
                values[6], values[7], values[8]));
            values.Clear();
        }

        if (values.Count > 0)
        {
            incompleteTrailing = values.Count;
        }

        return new ParseResult(rows, ended);
    }

    /// <summary>
    /// token → int：先按 float 解析（词法器把 <c>- . 0-9 * 0xFF</c> 都收进同一缓冲后交 atof），
    /// 再向零截断 —— 与装载器的 <c>(int)*(float*)(…+280)</c> 同宽同序。
    /// </summary>
    private static bool TryTokenValue(string token, out int value)
    {
        value = 0;
        if (!float.TryParse(token, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float parsed)
            || !float.IsFinite(parsed))
        {
            return false;
        }

        double truncated = Math.Truncate(parsed);
        value = truncated is < int.MinValue or > int.MaxValue ? 0 : (int)truncated;
        return true;
    }

    /// <summary>读件并 <see cref="Install"/>。缺件/IO 异常 ⇒ 清表（倍率恒 <see cref="DefaultPercent"/>）。</summary>
    public static bool Load(string path, ServerLog? log)
    {
        if (!File.Exists(path))
        {
            Clear();
            log?.Warn($"[ExperienceTable] ★ 未装载（{path} 不存在）⇒ 经验倍率恒 100（= 不乘）。");
            return false;
        }

        try
        {
            ParseResult parsed = Parse(File.ReadAllText(path), out int incompleteTrailing);
            Install(parsed.Rows);
            log?.Info(
                $"[ExperienceTable] 装载完成：{Count} 行" +
                (parsed.SawEnd ? string.Empty : "（件内无 end 标记，按 EOF 收尾）") +
                (incompleteTrailing > 0 ? $"（末尾不足 9 列的 {incompleteTrailing} 个值已丢弃）" : ""));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Clear();
            log?.Warn($"[ExperienceTable] ★ 读取失败（{path}）：{exception.Message} ⇒ 倍率恒 100。");
            return false;
        }
    }

    internal readonly record struct ParseResult(IReadOnlyList<Row> Rows, bool SawEnd);
}

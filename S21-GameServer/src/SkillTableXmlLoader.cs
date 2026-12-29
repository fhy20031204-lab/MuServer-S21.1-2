using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>技能表装载结果（机器账；<see cref="Ok"/> 为假时 <see cref="Error"/> 是原因）。</summary>
internal sealed record SkillTableLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary>阶段①（<c>Skill.xml</c>）接受的记录头条数。</summary>
    public int HeaderRecords { get; init; }

    /// <summary>阶段②（<c>MasterSkillTree.xml</c>）的 <c>&lt;Skill&gt;</c> 行数。</summary>
    public int MasterTreeRows { get; init; }

    /// <summary>最终产出的记录条数（有 ≥1 个职业块的技能）。</summary>
    public int Definitions { get; init; }

    /// <summary>接受写入的职业块数。</summary>
    public int ClassBlocks { get; init; }

    /// <summary>值块已装入的职业数。</summary>
    public int LoadedClassValues { get; init; }

    /// <summary>值块待装槽数 = （职业块 − 已装值块的职业）× 20。</summary>
    public int ValueSlotsPending { get; init; }

    /// <summary>职业块的 <c>ExtValue</c> 在 <c>//SkillTree</c> 段查无公式（或公式表未装载）的次数。</summary>
    public int FormulaMissing { get; init; }

    /// <summary><c>ExtValue</c> 落在求值区间外（<c>0</c> 或 <c>&gt;399</c>）⇒ 原版**不求值**、
    /// 值块保持预填 <c>1.0f</c> 的次数。S21 数据侧 = <b>25</b>（全部是 <c>ExtValue="0"</c>）。</summary>
    public int FormulaPrefilled { get; init; }

    /// <summary>公式占位符多于实参的次数 —— 原版此处是读未初始化 varargs（UB），本实装按 0 补齐并计数。</summary>
    public int FormulaArgsMissing { get; init; }

    /// <summary>成功求值并装入值块的职业数。</summary>
    public int FormulaEvaluated { get; init; }

    public int HeaderIndexRejected { get; init; }
    public int ClassIndexRejected { get; init; }
    public int SkillIndexRejected { get; init; }

    /// <summary>大师树引用了一个 <c>Skill.xml</c> 里没有的记录头。</summary>
    public int MissingHeader { get; init; }

    /// <summary>记录头 <c>+340</c>（<c>SkillUseType</c>）∉ {3,4} ⇒ 原版访问器也取不到。</summary>
    public int TypeGateRejected { get; init; }

    /// <summary>顺序门被撞：没有记录头就装大师树。</summary>
    public bool OrderingGateTripped { get; init; }
}

internal sealed record SkillRecordFieldLoadReport
{
    public string? Error { get; init; }
    public int Records { get; init; }
    public int IndexRejected { get; init; }
    public int DuplicateIndex { get; init; }
    public bool Ok => Error is null;
}

/// <summary>
/// 大师技能表（原版 <c>qword_144556418</c>，2584 B/条 × 3000）的**真实数据源装载器**。
///
/// <para><b>两个数据源</b>（一手取证见 <c>docs/技能表生产数据源取证_2026-09-21.md</c>）：
/// <list type="number">
/// <item><c>Skill.xml</c>（原版加载器 <c>sub_140460550</c>）—— 写**记录头 408 B**：
///   <c>+0</c> 自索引 · <c>+276</c> <c>Radio</c>（半径）· <c>+340</c> <c>SkillUseType</c> ·
///   <c>+344..+404</c> 16 个职业标志。落位 = <c>memcpy(table + 2584×Index, buf, 2584)</c>。</item>
/// <item><c>MasterSkillTree.xml</c>（原版加载器 <c>sub_1403B2C50</c>）—— 写 **16 个职业块**，
///   块基址 = <c>记录 + 408 + 136×Class</c>（<c>408 + 136×16 = 2584</c> 精确闭合）。</item>
/// </list></para>
///
/// <para>★ <b>顺序不可颠倒</b>：原版在写职业块前有一道自索引门
/// （<c>if (*v81 &gt; 0xBB7) → 报错 + __debugbreak()</c>），而 <c>record+0</c> 只由
/// <c>Skill.xml</c> 那一遍写 ⇒ 先装大师树会让类型门全灭，
/// <b>表现为「技能树全空」而不是崩</b>。<see cref="Load"/> 把两阶段串在一起（顺序即语义），
/// <see cref="LoadMasterSkillTreeStandalone"/> 留作自检，证明该门确实咬人。</para>
///
/// <para>★ <b>值块来源</b>：职业块的 20 个值不是 <c>MasterSkillTree.xml</c> 的字段，而是
/// <c>ExtValue</c> 索引 **<c>Formula.txt</c> 的 <c>//SkillTree</c> 段（type 3）** 的公式、
/// 按 1-based 游戏等级 1..20 求值算出来的（原版 <c>sub_140309210</c> → <c>sub_140308EB0</c>）。
/// 本条已闭合：<c>byte_148ABAE38 − qword_148AAF2B0 = 0xBB88 = 40×400×3 + 8</c>。
/// 公式表缺失或该 <c>ExtValue</c> 无公式 ⇒ **该职业不留值块**（查询走 false），
/// <b>不塞零值冒充生产值</b>。</para>
/// </summary>
internal static class SkillTableXmlLoader
{
    /// <summary>职业名表（原版 <c>sub_1404B5130</c>；ID 即索引：<c>0=DW … 15=CS</c>）。</summary>
    internal static readonly string[] ClassNames =
    [
        "DW", "DK", "FE", "MG", "DL", "SU", "RF", "GL",
        "RW", "SL", "GC", "KM", "LM", "IK", "AL", "CS",
    ];

    /// <summary>Skill.xml 根元素名（原版比较的也是它）。</summary>
    public const string SkillRoot = "SkillList";

    /// <summary>MasterSkillTree.xml 根元素名。</summary>
    public const string MasterTreeRoot = "MasterSkillTree";

    /// <summary>
    /// Load the proven Skill.xml dword fields used by the native CheckSkill* family.
    /// The native writer builds a 2584-byte record, but this rewrite intentionally makes only the
    /// documented +0 and +260..+404 integer fields readable; name bytes and +408.. class blocks
    /// remain unavailable through this accessor.
    /// </summary>
    public static IReadOnlyList<GameObjectSkillRecordTable.Definition> LoadSkillRecordFields(
        string skillXmlPath, ServerLog? log, out SkillRecordFieldLoadReport report)
    {
        if (!TryLoadDocument(skillXmlPath, SkillRoot, log, out XDocument? doc, out string? error))
        {
            log?.Warn($"[SkillRecord] {error}");
            report = new SkillRecordFieldLoadReport { Error = error };
            return [];
        }

        var records = new Dictionary<int, GameObjectSkillRecordTable.Definition>();
        int rejected = 0;
        int duplicates = 0;
        foreach (XElement element in doc!.Root!.Elements("Skill"))
        {
            int index = GetInt(element, "Index", -1);
            if (index < 0 || index > GameObjectMasterSkillTable.MaxSkillIndex)
            {
                rejected++;
                continue;
            }

            var fields = new Dictionary<int, int>
            {
                [0] = index,
                // +20/+24 = CSkill 伤害下限/上限（sub_1402BD460:L2544 的 Fenrir/Physi 输入）。
                // Skill.xml 只有一个 Damage 属性 ⇒ 两槽同值（区间宽 0，random 项恒 0）。
                [20] = GetInt(element, "Damage", 0),
                [24] = GetInt(element, "Damage", 0),
                [260] = GetInt(element, "Damage", 0),
                [264] = GetInt(element, "Mana", 0),
                [268] = GetInt(element, "BP", 0),
                [272] = GetInt(element, "Range", 0),
                [276] = GetInt(element, "Radio", 0),
                [280] = GetInt(element, "Delay", 0),
                [284] = GetInt(element, "ElementType", 0),
                [288] = GetInt(element, "Effect", 0),
                [292] = GetInt(element, "RequireLevel", 0),
                [296] = GetInt(element, "RequireEnergy", 0),
                [300] = GetInt(element, "RequireLeadership", 0),
                [304] = GetInt(element, "RequireKillCount", 0),
                [308] = GetInt(element, "RequireGuildStatus", 0),
                [312] = GetInt(element, "DivisionStat0", 0),
                [316] = GetInt(element, "DivisionStat1", 0),
                [320] = GetInt(element, "DivisionValue0", 0),
                [324] = GetInt(element, "DivisionValue1", 0),
                [328] = GetInt(element, "SkillDamageType", 0),
                [332] = GetInt(element, "ElementImprintBonus", 0),
                [336] = GetInt(element, "AddDamageOption", 0),
                [340] = GetInt(element, "SkillUseType", 0),
            };
            for (int classIndex = 0; classIndex < ClassNames.Length; classIndex++)
                fields[344 + (4 * classIndex)] = GetInt(element, ClassNames[classIndex], 0);

            if (records.ContainsKey(index)) duplicates++;
            records[index] = new GameObjectSkillRecordTable.Definition(index, fields);
        }

        report = new SkillRecordFieldLoadReport
        {
            Records = records.Count,
            IndexRejected = rejected,
            DuplicateIndex = duplicates,
        };
        return records.Values.ToArray();
    }

    /// <summary>
    /// 两阶段装载：① <paramref name="skillXmlPath"/>（记录头）→ ② <paramref name="masterSkillTreePath"/>（职业块）。
    /// 顺序即语义，调用方无法搞错。任一阶段失败 ⇒ <see cref="SkillTableLoadReport.Ok"/> 为假 + 空表。
    /// </summary>
    public static IReadOnlyList<GameObjectMasterSkillTable.Definition> Load(
        string skillXmlPath,
        string masterSkillTreePath,
        FormulaTable? formulas,
        ServerLog? log,
        out SkillTableLoadReport report)
    {
        Dictionary<int, Header> headers = LoadHeaders(skillXmlPath, log, out int headerRejected);
        if (headers.Count == 0)
        {
            report = new SkillTableLoadReport
            {
                Error = $"Skill.xml 未产出任何记录头：{skillXmlPath}",
                HeaderIndexRejected = headerRejected,
            };
            return [];
        }

        IReadOnlyList<GameObjectMasterSkillTable.Definition> definitions =
            LoadTree(masterSkillTreePath, headers, formulas, log, out SkillTableLoadReport partial);
        report = partial with
        {
            HeaderRecords = headers.Count,
            HeaderIndexRejected = headerRejected,
        };
        return definitions;
    }

    /// <summary>
    /// ★ <b>仅供自检</b>：不给记录头就直接装大师树 —— 复刻「顺序反了」的原版形态。
    /// 期望结果 = <b>0 条记录</b>且 <see cref="SkillTableLoadReport.OrderingGateTripped"/> 为真。
    /// </summary>
    internal static IReadOnlyList<GameObjectMasterSkillTable.Definition> LoadMasterSkillTreeStandalone(
        string masterSkillTreePath,
        ServerLog? log,
        out SkillTableLoadReport report)
        => LoadTree(masterSkillTreePath, [], null, log, out report);

    private readonly record struct Header(int Index, int Radio, int SkillUseType, bool[] ClassFlags);

    private static Dictionary<int, Header> LoadHeaders(string path, ServerLog? log, out int rejected)
    {
        rejected = 0;
        var headers = new Dictionary<int, Header>();
        if (!TryLoadDocument(path, SkillRoot, log, out XDocument? doc, out string? error))
        {
            log?.Warn($"[SkillTable] {error}");
            return headers;
        }

        foreach (XElement element in doc!.Root!.Elements("Skill"))
        {
            int index = GetInt(element, "Index", -1);
            if (index < 0 || index > GameObjectMasterSkillTable.MaxSkillIndex)
            {
                rejected++;
                continue;
            }

            var flags = new bool[GameObjectMasterSkillTable.MaxClassIndex + 1];
            for (int c = 0; c < flags.Length; c++)
            {
                flags[c] = GetInt(element, ClassNames[c], 0) != 0;
            }

            headers[index] = new Header(
                index,
                GetInt(element, "Radio", 0),
                GetInt(element, "SkillUseType", 0),
                flags);
        }

        return headers;
    }

    private static IReadOnlyList<GameObjectMasterSkillTable.Definition> LoadTree(
        string path,
        Dictionary<int, Header> headers,
        FormulaTable? formulas,
        ServerLog? log,
        out SkillTableLoadReport report)
    {
        int classIndexRejected = 0;
        int skillIndexRejected = 0;
        int missingHeader = 0;
        int typeGateRejected = 0;
        int formulaMissing = 0;
        int formulaPrefilled = 0;
        int formulaEvaluated = 0;
        int formulaArgsMissing = 0;
        int rows = 0;
        int classBlocks = 0;
        bool orderingGateTripped = false;

        if (!TryLoadDocument(path, MasterTreeRoot, log, out XDocument? doc, out string? error))
        {
            log?.Warn($"[SkillTable] {error}");
            report = new SkillTableLoadReport { Error = error };
            return [];
        }

        // skillIndex → (classId → (结构字段, 值块))
        var perSkill = new Dictionary<int, Dictionary<int, (MasterSkillClassBlock Block, float[] Values)>>();

        foreach (XElement classElement in doc!.Root!.Elements("Class"))
        {
            int classIndex = GetInt(classElement, "ID", -1);
            if (classIndex < 0 || classIndex > GameObjectMasterSkillTable.MaxClassIndex)
            {
                // ★ 原版写侧**没有**这道门（`Class/@ID` 直接当 `408+136×ID` 的块偏移），
                //   畸形 XML 会越界写进下一条记录；读侧 sub_1403B39C0 反而有 `>= 16 → nullptr`。
                //   本实装选择比原版更严：拒收并告警，登记为偏差（取证档 §7.2-4）。
                classIndexRejected++;
                continue;
            }

            foreach (XElement skillElement in classElement.Elements("Skill"))
            {
                rows++;
                int skillIndex = GetInt(skillElement, "Skill", -1);
                if (skillIndex < 0 || skillIndex > GameObjectMasterSkillTable.MaxSkillIndex)
                {
                    skillIndexRejected++;
                    continue;
                }

                if (!headers.TryGetValue(skillIndex, out Header header))
                {
                    // ★ 顺序门：没有记录头 ⇒ 这条在原版里就是「技能树全空」的那一支。
                    missingHeader++;
                    continue;
                }

                if (header.SkillUseType is not (GameObjectMasterSkillTable.MinValidType
                    or GameObjectMasterSkillTable.MaxValidType))
                {
                    // 复刻 sub_1403B39C0 的类型门 (type - 3) <= 1。
                    typeGateRejected++;
                    continue;
                }

                int grid = GridSlot(header.Index);
                if (!perSkill.TryGetValue(skillIndex, out Dictionary<int, (MasterSkillClassBlock, float[])>? blocks))
                {
                    blocks = [];
                    perSkill[skillIndex] = blocks;
                }

                int extValue = GetInt(skillElement, "ExtValue", 0);
                blocks[classIndex] = (
                    new MasterSkillClassBlock(
                        Index: GetInt(skillElement, "Index", 0),
                        Skill: skillIndex,
                        Group: GetInt(skillElement, "Group", 0),
                        Row: grid / 4,
                        Col: grid % 4,
                        MinLevel: GetInt(skillElement, "MinLevel", 0),
                        MaxLevel: GetInt(skillElement, "MaxLevel", 0),
                        ExtValue: extValue,
                        RelatedSkill: GetInt(skillElement, "RelatedSkill", 0),
                        ReplaceSkill: GetInt(skillElement, "ReplaceSkill", 0),
                        RequireSkill0: GetInt(skillElement, "RequireSkill0", 0),
                        RequireSkill1: GetInt(skillElement, "RequireSkill1", 0),
                        ValueType: GetInt(skillElement, "ValueType", 0)),
                    BuildValues(extValue, formulas, ref formulaEvaluated, ref formulaPrefilled, ref formulaMissing, ref formulaArgsMissing));
                classBlocks++;
            }
        }

        var definitions = new List<GameObjectMasterSkillTable.Definition>(perSkill.Count);
        int loadedClassValues = 0;
        foreach (KeyValuePair<int, Dictionary<int, (MasterSkillClassBlock Block, float[] Values)>> pair in perSkill)
        {
            Header header = headers[pair.Key];
            var classValues = new Dictionary<int, float[]>();
            var blocks = new Dictionary<int, MasterSkillClassBlock>();
            foreach (KeyValuePair<int, (MasterSkillClassBlock Block, float[] Values)> entry in pair.Value)
            {
                blocks[entry.Key] = entry.Value.Block;
                if (entry.Value.Values.Length > 0)
                {
                    classValues[entry.Key] = entry.Value.Values;
                    loadedClassValues++;
                }
            }

            definitions.Add(new GameObjectMasterSkillTable.Definition(
                header.Index,
                header.SkillUseType,
                header.Radio,
                classValues,
                header.ClassFlags,
                blocks));
        }

        if (headers.Count == 0)
        {
            orderingGateTripped = true;
            log?.Warn(
                "[SkillTable] ★ 顺序门被撞：没有记录头就装大师树 ⇒ 全部职业块被拒 " +
                $"（rows={rows}）—— 原版形态是「技能树全空」而非崩。必须先装 Skill.xml。");
        }

        // ★ 记录头普查（第四十五轮）：**不分 3/4 类型门全量登记** ——
        //   0x7E 05 的计数环/槽位扫描要按 UseType ∈ [7,11] 认被动族头（0x140465396 形状）。
        GameObjectMasterSkillTable.LoadSkillHeaders(
            headers.Select(static pair => (pair.Key, pair.Value.Index, pair.Value.SkillUseType)));

        report = new SkillTableLoadReport
        {
            MasterTreeRows = rows,
            Definitions = definitions.Count,
            ClassBlocks = classBlocks,
            LoadedClassValues = loadedClassValues,
            ValueSlotsPending = (classBlocks - loadedClassValues) * GameObjectMasterSkillTable.ValueSlotCount,
            FormulaMissing = formulaMissing,
            FormulaPrefilled = formulaPrefilled,
            FormulaArgsMissing = formulaArgsMissing,
            FormulaEvaluated = formulaEvaluated,
            ClassIndexRejected = classIndexRejected,
            SkillIndexRejected = skillIndexRejected,
            MissingHeader = missingHeader,
            TypeGateRejected = typeGateRejected,
            OrderingGateTripped = orderingGateTripped,
        };
        return definitions;
    }

    /// <summary>
    /// 职业块的值块 = <c>ExtValue</c> 索引 <c>//SkillTree</c>（<see cref="FormulaTable.SkillTreeType"/> = 3）
    /// 的公式，按 **1-based 游戏等级 1..20** 求值，依次落 dword <c>[8 + (level-1)]</c>
    /// （= 0-based 等级 0..19，与 <c>sub_1403B4E40</c> 的读侧逐格吻合）。
    ///
    /// <para>★★ <b><c>ExtValue == 0</c> 是「无公式」哨兵</b>：原版的门是
    /// <c>if ((unsigned)(ExtValue - 1) &lt;= 0x18E)</c> ⇒ <b>0 与 &gt;399 都不进求值</b>，
    /// 此时类块值块保持循环外的**预填值** —— 预填来自
    /// <c>_mm_load_si128(xmmword_14083FCB0)</c>，实测 = <c>{1.0f, 1.0f, 1.0f, 1.0f}</c> 广播
    /// （<c>si128_1..si128_10 = si128</c>，每 4 槽一份 ×5 ⇔ dword <c>[8..27]</c>）。
    /// ⇒ 本实装对这类块填 <b>20 × 1.0f</b>，而不是留空也不是塞 0。</para>
    ///
    /// <para>⚠ 另有 <c>ExtValue ∈ [1,399]</c> 但公式记录缺失的一支：数据侧当前**不会发生**
    /// （<c>//SkillTree</c> 段 index 1..335 无空洞，实测）。本实装保守按预填处理并计数
    /// （原版此处是读缺失记录，属未定义行为，登记为偏差）。</para>
    /// </summary>
    private static float[] BuildValues(
        int extValue,
        FormulaTable? formulas,
        ref int formulaEvaluated,
        ref int formulaPrefilled,
        ref int formulaMissing,
        ref int formulaArgsMissing)
    {
        if (extValue <= 0 || extValue > FormulaTable.MaxIndex)
        {
            // 原版这一支**确实**留预填值 ⇒ 忠实预填，不是编造。
            formulaPrefilled++;
            return PrefilledValues();
        }

        if (formulas is null || !formulas.TryGet(FormulaTable.SkillTreeType, extValue, out string formula))
        {
            // ⚠ 这一支是**我方降级**（公式表没装 / 解析漏了）：原版此刻一定算得出值 ⇒
            //   我们不知道 ⇒ **留空**（TryGetValue 走 false），绝不拿 1.0 冒充算出来的值。
            formulaMissing++;
            return [];
        }

        formulaEvaluated++;
        var values = new float[GameObjectMasterSkillTable.ValueSlotCount];
        var args = new double[1];
        for (int level = 1; level <= values.Length; level++)
        {
            args[0] = level;
            values[level - 1] = (float)FormulaEvaluator.Evaluate(formula, args, out int missing, out _);
            if (missing > 0)
            {
                formulaArgsMissing++;
            }
        }

        return values;
    }

    /// <summary>原版的类块预填值（<c>xmmword_14083FCB0</c> 实测 = <c>1.0f</c> 广播）。</summary>
    private static float[] PrefilledValues()
    {
        var values = new float[GameObjectMasterSkillTable.ValueSlotCount];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = PrefillValue;
        }

        return values;
    }

    /// <summary>预填常量（实测 = <c>1.0f</c>）。</summary>
    internal const float PrefillValue = 1.0f;

    /// <summary>原版网格派生：<c>n35 = Index%36 - 1</c>（<c>Index%36==0</c> 取 35）⇒ <c>Row = n35/4</c> / <c>Col = n35%4</c>。</summary>
    private static int GridSlot(int index)
    {
        int remainder = index % 36;
        if (index != 0 && remainder == 0)
        {
            return 35;
        }

        return remainder - 1;
    }

    private static bool TryLoadDocument(
        string path,
        string expectedRoot,
        ServerLog? log,
        out XDocument? document,
        out string? error)
    {
        document = null;
        error = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            error = $"表文件缺失：{path}";
            return false;
        }

        try
        {
            XDocument loaded = XDocument.Load(path);
            if (loaded.Root is null || !string.Equals(loaded.Root.Name.LocalName, expectedRoot, StringComparison.Ordinal))
            {
                error = $"根元素不是 <{expectedRoot}>：{path}（实得 <{loaded.Root?.Name.LocalName ?? "null"}>）";
                return false;
            }

            document = loaded;
            return true;
        }
        catch (Exception ex)
        {
            // 与原版一致的降级口径：坏配置 ⇒ 空表 + 告警（原版对坏配置是致命路径，登记为偏差）。
            error = $"解析失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            return false;
        }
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

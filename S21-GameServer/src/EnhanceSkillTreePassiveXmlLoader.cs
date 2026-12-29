using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>强化被动表装载结果（机器账）。</summary>
internal sealed record EnhanceSkillTreePassiveLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary><c>&lt;Class&gt;</c> 节点数。</summary>
    public int ClassNodes { get; init; }

    /// <summary><c>&lt;Skill&gt;</c> 行总数。</summary>
    public int Rows { get; init; }

    /// <summary>接受的记录数（Class/Group/Skill 门均过）。</summary>
    public int Definitions { get; init; }

    public int ClassIndexRejected { get; init; }

    /// <summary>Group 越界被静默丢弃的行数（原版 push 门 <c>(unsigned)group ≤ 1</c>，无日志）。</summary>
    public int GroupRejected { get; init; }

    /// <summary><c>Skill &lt; 0</c> 或 <c>&gt; 0xBB7</c> 的行数。</summary>
    public int SkillIndexRejected { get; init; }

    /// <summary>真求值的公式段数（每条记录 2 段）。</summary>
    public int SegmentsEvaluated { get; init; }

    /// <summary>公式缺失而留空的段数（FormulaID 越界或表中查无）。</summary>
    public int SegmentsMissing { get; init; }
}

/// <summary>
/// 强化被动表（原版 <c>qword_147122AC0</c>）的真实数据源装载器 ——
/// 源文件 <c>Data/Skill/EnhanceSkillTree/EnhanceSkillTreePassive.xml</c>
/// （原版经 <c>[PathInfo] EnhanceSkillTreePassive</c> 键取路径，编排器 <c>sub_140440320</c>）。
///
/// <para><b>一手取证（第四十四轮）</b>，伪码见 <c>.ida-mcp/_passive_loader.c</c>：</para>
/// <list type="bullet">
/// <item>加载器 <c>sub_140289840</c>（0xE9D B；引用 XML 节名 <c>"EnhanceSkillTreePassive"</c> @<c>0x140666160</c>）。</item>
/// <item>先按 XML 解析 <c>Group/Index/Skill</c> + 9 个条件（<c>PointCondition%d/NeedPoint%d/MaxPoint%d</c>，
///   <c>wsprintfA</c> 动态拼名），再对 <c>v8 = 0,1</c> 两段各解析
///   <c>StartPoint%d/EndPoint%d/FormulaID%d</c>。</item>
/// <item>FormulaID 门：<c>0 ≤ FormulaID &lt; 0x190</c>，公式表记录存在（<c>!= -1</c>）才走
///   <c>sub_140309210</c> 按等级 1..40 求值 40 槽；否则打
///   <c>[FormulaAlgorithm][GetFormulaInfo] nFormulaIndex == -1) Type:3</c> 日志并**跳过值块**。</item>
/// <item>push：<c>group ≤ 1</c> 才入 <c>arr[Class][Group]</c> 的内层 vector（<c>+= 404</c>），
///   其余行静默丢弃；Class 界 16 由中层遍历天然保证。</item>
/// </list>
///
/// <para>值块留空口径与强化主表一致：公式缺失 ⇒ **空数组**（不塞 0 也不塞 1.0）；
/// 数据侧 24 组 FormulaID 对（152..225）全部在 <c>Formula.txt //SkillTree</c> 段内。</para>
/// </summary>
internal static class EnhanceSkillTreePassiveXmlLoader
{
    /// <summary>根元素名（原版比较的也是它）。</summary>
    public const string Root = "EnhanceSkillTreePassive";

    public static IReadOnlyList<GameObjectEnhanceSkillPassiveTable.Definition> Load(
        string path,
        FormulaTable? formulas,
        ServerLog? log,
        out EnhanceSkillTreePassiveLoadReport report)
    {
        if (!File.Exists(path))
        {
            string error = $"表文件缺失：{path}";
            log?.Warn($"[EnhanceSkillTreePassive] {error}");
            report = new EnhanceSkillTreePassiveLoadReport { Error = error };
            return [];
        }

        XDocument document;
        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception ex)
        {
            string error = $"解析失败：{path}（{ex.GetType().Name}: {ex.Message}）";
            log?.Warn($"[EnhanceSkillTreePassive] {error}");
            report = new EnhanceSkillTreePassiveLoadReport { Error = error };
            return [];
        }

        if (document.Root is null || document.Root.Name.LocalName != Root)
        {
            string error = $"根元素不是 <{Root}>：{path}（实得 <{document.Root?.Name.LocalName ?? "null"}>）";
            log?.Warn($"[EnhanceSkillTreePassive] {error}");
            report = new EnhanceSkillTreePassiveLoadReport { Error = error };
            return [];
        }

        int rows = 0;
        int classNodes = 0;
        int classRejected = 0;
        int groupRejected = 0;
        int skillRejected = 0;
        int evaluated = 0;
        int missing = 0;
        var definitions = new List<GameObjectEnhanceSkillPassiveTable.Definition>();

        foreach (XElement classElement in document.Root.Elements("Class"))
        {
            classNodes++;
            int classIndex = GetInt(classElement, "ID", -1);
            if (classIndex < 0 || classIndex > GameObjectEnhanceSkillPassiveTable.MaxClassIndex)
            {
                classRejected++;
                continue;
            }

            foreach (XElement skillElement in classElement.Elements("Skill"))
            {
                rows++;
                int group = GetInt(skillElement, "Group", -1);
                // ★ 原版 push 门 (unsigned)group <= 1 —— group 2 槽存在但数据静默丢弃（无日志）。
                if (group < 0 || group > GameObjectEnhanceSkillPassiveTable.MaxLoadableGroup)
                {
                    groupRejected++;
                    continue;
                }

                int skillIndex = GetInt(skillElement, "Skill", -1);
                if (skillIndex < 0 || skillIndex > GameObjectEnhanceSkillPassiveTable.MaxSkillIndex)
                {
                    skillRejected++;
                    continue;
                }

                int[] pointConditions = new int[GameObjectEnhanceSkillPassiveTable.ConditionStageCount];
                int[] needPoints = new int[GameObjectEnhanceSkillPassiveTable.ConditionStageCount];
                int[] maxPoints = new int[GameObjectEnhanceSkillPassiveTable.ConditionStageCount];
                for (int stage = 0; stage < GameObjectEnhanceSkillPassiveTable.ConditionStageCount; stage++)
                {
                    pointConditions[stage] = GetInt(skillElement, $"PointCondition{stage}", 0);
                    needPoints[stage] = GetInt(skillElement, $"NeedPoint{stage}", 0);
                    maxPoints[stage] = GetInt(skillElement, $"MaxPoint{stage}", 0);
                }

                var segments = new GameObjectEnhanceSkillPassiveTable.FormulaSegment[
                    GameObjectEnhanceSkillPassiveTable.SegmentCount];
                for (int segment = 0; segment < GameObjectEnhanceSkillPassiveTable.SegmentCount; segment++)
                {
                    int startPoint = GetInt(skillElement, $"StartPoint{segment}", 0);
                    int endPoint = GetInt(skillElement, $"EndPoint{segment}", 0);
                    int formulaId = GetInt(skillElement, $"FormulaID{segment}", 0);
                    segments[segment] = new GameObjectEnhanceSkillPassiveTable.FormulaSegment(
                        startPoint,
                        endPoint,
                        formulaId,
                        BuildValues(formulaId, formulas, ref evaluated, ref missing));
                }

                definitions.Add(new GameObjectEnhanceSkillPassiveTable.Definition(
                    classIndex,
                    group,
                    GetInt(skillElement, "Index", 0),
                    skillIndex,
                    pointConditions,
                    needPoints,
                    maxPoints,
                    segments[0],
                    segments[1]));
            }
        }

        report = new EnhanceSkillTreePassiveLoadReport
        {
            ClassNodes = classNodes,
            Rows = rows,
            Definitions = definitions.Count,
            ClassIndexRejected = classRejected,
            GroupRejected = groupRejected,
            SkillIndexRejected = skillRejected,
            SegmentsEvaluated = evaluated,
            SegmentsMissing = missing,
        };
        log?.Info(
            $"[EnhanceSkillTreePassive] 装载完成：Class {classNodes} / 行 {rows} ⇒ 记录 {definitions.Count}" +
            $"（Class 越界拒 {classRejected} · Group 门拒 {groupRejected} · Skill 越界拒 {skillRejected}）；" +
            $"公式段已装 {evaluated} · 留空 {missing}");
        return definitions;
    }

    /// <summary>
    /// 40 槽值块：<c>FormulaID</c> 索引 <c>//SkillTree</c>（type 3），按 **1-based 等级 1..40** 求值。
    /// ★ <c>FormulaID</c> 越界（原版门 <c>&lt; 0x190</c>）或公式缺失 ⇒ <b>空数组</b>（不冒充数值）。
    /// </summary>
    private static float[] BuildValues(
        int formulaId,
        FormulaTable? formulas,
        ref int evaluated,
        ref int missing)
    {
        if (formulaId < 0
            || formulaId >= 0x190
            || formulas is null
            || !formulas.TryGet(FormulaTable.SkillTreeType, formulaId, out string formula))
        {
            missing++;
            return [];
        }

        evaluated++;
        var values = new float[GameObjectEnhanceSkillPassiveTable.ValueSlotCount];
        var args = new double[1];
        for (int level = 1; level <= values.Length; level++)
        {
            args[0] = level;
            values[level - 1] = (float)FormulaEvaluator.Evaluate(formula, args, out int absent, out _);
            if (absent > 0)
            {
                // 公式缺参时该槽落 0（FormulaEvaluator 的语义），仍计入已装段 ——
                // 数据侧 24 组公式全为单参 (%d) 公式，正常运行不会走到这里。
            }
        }

        return values;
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

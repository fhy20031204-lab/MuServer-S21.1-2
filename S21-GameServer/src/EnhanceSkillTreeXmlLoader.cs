using System.Globalization;
using System.Xml.Linq;

namespace MuServer.GameServer;

/// <summary>强化技能表装载结果（机器账）。</summary>
internal sealed record EnhanceSkillTreeLoadReport
{
    public bool Ok => Error is null;
    public string? Error { get; init; }

    /// <summary><c>&lt;Class&gt;</c> 节点数。</summary>
    public int ClassNodes { get; init; }

    /// <summary><c>&lt;Skill&gt;</c> 行总数。</summary>
    public int Rows { get; init; }

    /// <summary>接受的记录数（Class/Skill 门均过）。</summary>
    public int Definitions { get; init; }

    public int ClassIndexRejected { get; init; }

    /// <summary><c>Skill &lt; 0</c> 或 <c>&gt; 0xBB7</c> 的行数（数据侧有 <c>Skill="-1"</c> 空槽哨兵）。</summary>
    public int SkillIndexRejected { get; init; }

    /// <summary>值块真求值的记录数。</summary>
    public int FormulaEvaluated { get; init; }

    /// <summary>值块留空的记录数（<c>ExtValue ≤ 0</c> 或公式缺失）。</summary>
    public int FormulaMissing { get; init; }

    /// <summary>值块待装槽数 = 留空记录数 × 40。</summary>
    public int ValueSlotsPending { get; init; }

    public int FormulaArgsMissing { get; init; }
}

/// <summary>
/// 强化技能表（原版 <c>qword_147122940</c>）的真实数据源装载器 —— 源文件 <c>Data/Skill/EnhanceSkillTree.xml</c>。
///
/// <para><b>一手取证（第三十九轮）</b>，伪码见 <c>.ida-mcp/_gs_enhanceskilltree_loader.c</c>：</para>
/// <list type="bullet">
/// <item>加载器 <c>sub_140288990</c>（引用串 <c>"EnhanceSkillTree"</c> @<c>0x140666040</c>）。</item>
/// <item>记录 = 一段**连续栈区** <c>224 B = 14 × 16 B</c>（<c>v131</c> → <c>v132[11]</c> → <c>v133</c> → <c>v134</c>），
///   整体 push 进 <c>arr[Class][Skill]</c> 的 <c>std::vector</c>（<c>*(v110+8) += 224</c>）。</item>
/// <item><b>224 B 逐字段</b>：<c>+0</c> Class · <c>+4</c> Group · <c>+8</c> Index · <b><c>+12</c> Skill</b> ·
///   <c>+16</c> Color · <c>+20</c> MinLevel · <c>+24</c> MaxLevel · <c>+28</c> ExtValue ·
///   <b><c>+32..+191</c> 值块 = 40 × float（等级 1..40）</b> · <c>+192</c> 未赋值 ·
///   <c>+196</c> RelatedSkill · <c>+200..211</c> RequireSkill1/2/3 · <c>+212..+223</c> RequireSkillPoint1/2/3。</item>
/// <item>索引 = <c>arr[Class][Skill]</c>（访问器 <c>sub_14028B6F0</c>：<c>Class &lt; 16</c> ·
///   <c>Skill ≤ 0xBB7</c> · 记录 <c>+12 == Skill</c>（自索引）· <c>+4 == group</c>，<c>group == 0xFF</c> 为通配）。</item>
/// <item>值块的公式**与大师树同一个地址空间**：<c>byte_148ABAE38 + 40×ExtValue</c>（= type 3 区 + 8，
///   即 <c>Formula.txt</c> 的 <c>//SkillTree</c> 段），<c>sub_140309210(engine, 串, 等级)</c>，等级 <b>1..40</b>。</item>
/// </list>
///
/// <para>⚠ <b>本加载器没有预填</b>（对比大师树有 <c>1.0f</c> 预填）⇒ <c>ExtValue ≤ 0</c> 的行（数据侧 62 行全是 <c>-1</c>）
/// 原版走 <c>n0x18F = 0</c> 的退化支、其语义未取证 ⇒ 本实装**留空值块**（<c>TryGetValue</c> 走 false），
/// <b>不塞 0 也不塞 1.0</b>。</para>
/// </summary>
internal static class EnhanceSkillTreeXmlLoader
{
    /// <summary>根元素名（原版比较的也是它）。</summary>
    public const string Root = "EnhanceSkillTree";

    public static IReadOnlyList<GameObjectEnhanceSkillTable.Definition> Load(
        string path,
        FormulaTable? formulas,
        ServerLog? log,
        out EnhanceSkillTreeLoadReport report)
    {
        if (!File.Exists(path))
        {
            string error = $"表文件缺失：{path}";
            log?.Warn($"[EnhanceSkillTree] {error}");
            report = new EnhanceSkillTreeLoadReport { Error = error };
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
            log?.Warn($"[EnhanceSkillTree] {error}");
            report = new EnhanceSkillTreeLoadReport { Error = error };
            return [];
        }

        if (document.Root is null || document.Root.Name.LocalName != Root)
        {
            string error = $"根元素不是 <{Root}>：{path}（实得 <{document.Root?.Name.LocalName ?? "null"}>）";
            log?.Warn($"[EnhanceSkillTree] {error}");
            report = new EnhanceSkillTreeLoadReport { Error = error };
            return [];
        }

        int rows = 0;
        int classNodes = 0;
        int classRejected = 0;
        int skillRejected = 0;
        int evaluated = 0;
        int missing = 0;
        int argsMissing = 0;
        var definitions = new List<GameObjectEnhanceSkillTable.Definition>();

        foreach (XElement classElement in document.Root.Elements("Class"))
        {
            classNodes++;
            int classIndex = GetInt(classElement, "ID", -1);
            if (classIndex < 0 || classIndex > GameObjectEnhanceSkillTable.MaxClassIndex)
            {
                classRejected++;
                continue;
            }

            foreach (XElement skillElement in classElement.Elements("Skill"))
            {
                rows++;
                int skillIndex = GetInt(skillElement, "Skill", -1);
                // 数据侧有 Skill="-1" 的空槽哨兵；原版访问器把它当 (unsigned) > 0xBB7 拒掉。
                if (skillIndex < 0 || skillIndex > GameObjectEnhanceSkillTable.MaxSkillIndex)
                {
                    skillRejected++;
                    continue;
                }

                int extValue = GetInt(skillElement, "ExtValue", -1);
                float[] values = BuildValues(extValue, formulas, ref evaluated, ref missing, ref argsMissing);
                definitions.Add(new GameObjectEnhanceSkillTable.Definition(
                    skillIndex,
                    classIndex,
                    GetInt(skillElement, "Group", 0),
                    // ⚠ 原版**没有** Type 字段语义（见模型类注释的否证）⇒ 恒 0，且不做门。
                    type: 0,
                    values,
                    // 第四十五轮补两字段（0x7E 05 计数环/槽位 MatchIndex 的消费点）：
                    color: GetInt(skillElement, "Color", 0),
                    relatedSkill: GetInt(skillElement, "RelatedSkill", 0),
                    // R197：0x7E 01 主树码的 224B 记录其余列（一手布局见类注释）。
                    index: GetInt(skillElement, "Index", 0),
                    minLevel: GetInt(skillElement, "MinLevel", 0),
                    maxLevel: GetInt(skillElement, "MaxLevel", 0),
                    requireSkills:
                    [
                        GetInt(skillElement, "RequireSkill1", 0),
                        GetInt(skillElement, "RequireSkill2", 0),
                        GetInt(skillElement, "RequireSkill3", 0),
                    ],
                    requireSkillPoints:
                    [
                        GetInt(skillElement, "RequireSkillPoint1", -1),
                        GetInt(skillElement, "RequireSkillPoint2", -1),
                        GetInt(skillElement, "RequireSkillPoint3", -1),
                    ]));
            }
        }

        report = new EnhanceSkillTreeLoadReport
        {
            ClassNodes = classNodes,
            Rows = rows,
            Definitions = definitions.Count,
            ClassIndexRejected = classRejected,
            SkillIndexRejected = skillRejected,
            FormulaEvaluated = evaluated,
            FormulaMissing = missing,
            ValueSlotsPending = missing * GameObjectEnhanceSkillTable.ValueSlotCount,
            FormulaArgsMissing = argsMissing,
        };
        log?.Info(
            $"[EnhanceSkillTree] 装载完成：Class {classNodes} / 行 {rows} ⇒ 记录 {definitions.Count}" +
            $"（Class 越界拒 {classRejected} · Skill 越界拒 {skillRejected}）；" +
            $"值块已装 {evaluated} 条 · 留空 {missing} 条（ExtValue ≤ 0，原版退化支未取证）");
        return definitions;
    }

    /// <summary>
    /// 40 槽值块：<c>ExtValue</c> 索引 <c>//SkillTree</c>（type 3），按 **1-based 等级 1..40** 求值，
    /// 落 dword <c>[8 + (level-1)]</c>。
    /// ★ <c>ExtValue ≤ 0</c> 或公式缺失 ⇒ <b>空数组</b>（本表**没有**预填 —— 见类注释）。
    /// </summary>
    private static float[] BuildValues(
        int extValue,
        FormulaTable? formulas,
        ref int evaluated,
        ref int missing,
        ref int argsMissing)
    {
        if (extValue <= 0
            || extValue > FormulaTable.MaxIndex
            || formulas is null
            || !formulas.TryGet(FormulaTable.SkillTreeType, extValue, out string formula))
        {
            missing++;
            return [];
        }

        evaluated++;
        var values = new float[GameObjectEnhanceSkillTable.ValueSlotCount];
        var args = new double[1];
        for (int level = 1; level <= values.Length; level++)
        {
            args[0] = level;
            values[level - 1] = (float)FormulaEvaluator.Evaluate(formula, args, out int absent, out _);
            if (absent > 0)
            {
                argsMissing++;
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

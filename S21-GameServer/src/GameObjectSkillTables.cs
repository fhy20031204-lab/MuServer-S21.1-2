namespace MuServer.GameServer;

/// <summary>
/// 原版 OBJECTSTRUCT 内的 120 项大师技能数组项（obj+1952，32 B/项）。
/// </summary>
internal readonly record struct GameObjectMasterSkillSlot(int SkillIndex, int MatchIndex, int Level)
{
    public const int SlotCount = 120;
    public const int Empty = -1;
}

/// <summary>
/// 原版 OBJECTSTRUCT 内的 120 项强化技能数组项（obj+4376，32 B/项）。
/// </summary>
internal readonly record struct GameObjectEnhanceSkillSlot(
    int SkillIndex,
    int MatchIndex,
    int Group,
    int Level,
    int DefinitionMarker)
{
    public const int SlotCount = 120;
    public const int Empty = -1;
    public const int DefinitionFree = 0xFFFF;
}

/// <summary>
/// 大师技能职业块（原版记录内 136 B = 34 dword）的**结构字段**（值块除外，见 <see cref="GameObjectMasterSkillTable.Definition"/>）。
/// 字段↔偏移的一手取证见 <c>docs/技能表生产数据源取证_2026-09-21.md</c> §2.2。
/// </summary>
internal readonly record struct MasterSkillClassBlock(
    int Index,
    int Skill,
    int Group,
    int Row,
    int Col,
    int MinLevel,
    int MaxLevel,
    int ExtValue,
    int RelatedSkill,
    int ReplaceSkill,
    int RequireSkill0,
    int RequireSkill1,
    int ValueType);

/// <summary>
/// 大师技能全局表 qword_144556418 的最小注入模型。
/// 未 Load 时所有技能 API 按原版无有效表项处理，不拿空数组伪造生产技能值。
/// </summary>
internal static class GameObjectMasterSkillTable
{
    public const int RecordSize = 2584;
    public const int MaxSkillIndex = 0xBB7;
    public const int MaxClassIndex = 0x0F;
    public const int MaxMasterLevel = 0x14;

    /// <summary>职业块值块槽数：原版 dword <c>[8..27]</c> ⇔ 0-based 等级 0..19 ⇔ 游戏等级 1..20。
    /// ★ 读侧 <c>sub_1403B4E40</c> 的守卫写的是 <c>level &lt;= 0x14</c>（宽松 1 格），
    /// 实际有效槽只有 20 个——取证档 §5.1 那笔「20 vs 21 槽」的结案值。</summary>
    public const int ValueSlotCount = 20;

    public const int MinValidType = 3;
    public const int MaxValidType = 4;

    internal sealed class Definition
    {
        private readonly float[][] _classValues;

        public Definition(
            int selfIndex,
            int type,
            int radius,
            IReadOnlyDictionary<int, float[]> classValues,
            IReadOnlyList<bool>? classFlags = null,
            IReadOnlyDictionary<int, MasterSkillClassBlock>? classes = null)
        {
            SelfIndex = selfIndex;
            Type = type;
            Radius = radius;
            _classValues = new float[MaxClassIndex + 1][];
            foreach (KeyValuePair<int, float[]> pair in classValues)
            {
                if (pair.Key is >= 0 and <= MaxClassIndex)
                {
                    _classValues[pair.Key] = (float[])pair.Value.Clone();
                }
            }

            var flags = new bool[MaxClassIndex + 1];
            if (classFlags is not null)
            {
                for (int i = 0; i < flags.Length && i < classFlags.Count; i++)
                {
                    flags[i] = classFlags[i];
                }
            }

            ClassFlags = flags;
            Classes = classes ?? new Dictionary<int, MasterSkillClassBlock>();
        }

        public int SelfIndex { get; }
        public int Type { get; }
        public int Radius { get; }

        /// <summary>记录 <c>+344..+404</c> 的 16 个职业标志（<c>Skill.xml</c> 的 <c>DW</c>…<c>CS</c> 列）。</summary>
        public IReadOnlyList<bool> ClassFlags { get; }

        /// <summary>职业块的结构字段（值块不在其中）。未装配的生产表为空。</summary>
        public IReadOnlyDictionary<int, MasterSkillClassBlock> Classes { get; }

        /// <summary>本记录已装入值块的职业数。0 ⇒ 值块尚未接（依赖公式引擎）。</summary>
        public int LoadedClassValueCount
        {
            get
            {
                int n = 0;
                foreach (float[]? v in _classValues)
                {
                    if (v is not null)
                    {
                        n++;
                    }
                }

                return n;
            }
        }

        public bool TryGetValue(int classIndex, int level, out float value)
        {
            value = 0;
            if (classIndex is < 0 or > MaxClassIndex || level is < 0 or > MaxMasterLevel)
            {
                return false;
            }

            float[]? values = _classValues[classIndex];
            if (values is null || level >= values.Length)
            {
                return false;
            }

            value = values[level];
            return true;
        }
    }

    private static Dictionary<int, Definition>? _records;

    /// <summary>
    /// Skill.xml 记录头普查（第四十五轮）：技能号 →（自索引，SkillUseType）。
    /// ★ **不分类型门全量登记** —— 主表的值块访问器只收 type 3/4，但 0x7E 05 的
    /// 计数环/槽位扫描要的是 <c>UseType ∈ [7,11]</c> 的被动族头（<c>0x140465396</c> 形状）。
    /// </summary>
    private static Dictionary<int, (int SelfIndex, int UseType)>? _skillHeaders;

    public static bool IsLoaded => _records is not null;
    public static int Count => _records?.Count ?? 0;

    /// <summary>
    /// 槽位扫描谓词（<c>0x140465396</c> / <c>0x14028e442</c> 同形）：
    /// 技能号 &lt; 0xBB8 ∧ 大师头存在 ∧ 自索引 ≤ 0xBB7 ∧ <c>SkillUseType ∈ [7,11]</c>。
    /// </summary>
    public static bool IsValidPassiveMasterHeader(int skillIndex)
    {
        if (skillIndex < 0
            || skillIndex > MaxSkillIndex
            || _skillHeaders is null
            || !_skillHeaders.TryGetValue(skillIndex, out (int SelfIndex, int UseType) header))
        {
            return false;
        }

        return header.SelfIndex <= MaxSkillIndex
            && header.UseType is >= 7 and <= 11;
    }

    /// <summary>安装记录头普查（由 <c>SkillTableXmlLoader</c> 在装载时调用；重复调用整表替换）。</summary>
    public static void LoadSkillHeaders(IEnumerable<(int Skill, int SelfIndex, int UseType)> headers)
    {
        var map = new Dictionary<int, (int SelfIndex, int UseType)>();
        foreach ((int skill, int selfIndex, int useType) in headers)
        {
            map[skill] = (selfIndex, useType);
        }

        _skillHeaders = map;
    }

    public static void Load(IEnumerable<Definition> definitions)
    {
        var map = new Dictionary<int, Definition>();
        foreach (Definition definition in definitions)
        {
            map[definition.SelfIndex] = definition;
        }

        _records = map;
    }

    public static void Clear()
    {
        _records = null;
        _skillHeaders = null;
    }

    /// <summary>二进制 sub_1404651C0 的两个技能号重映射。</summary>
    public static int NormalizeSkillIndex(int skillIndex)
        => skillIndex switch
        {
            58 => 40,
            395 => 392,
            _ => skillIndex,
        };

    public static bool TryGetDefinition(int skillIndex, out Definition definition)
    {
        definition = null!;
        if (_records is null
            || skillIndex < 0
            || skillIndex > MaxSkillIndex
            || !_records.TryGetValue(skillIndex, out Definition? candidate)
            || candidate.SelfIndex < 0
            || candidate.SelfIndex > MaxSkillIndex
            || candidate.Type < MinValidType
            || candidate.Type > MaxValidType)
        {
            return false;
        }

        definition = candidate;
        return true;
    }

    public static bool TryGetValue(int skillIndex, int classIndex, int level, out float value)
    {
        value = 0;
        return TryGetDefinition(skillIndex, out Definition definition)
            && definition.TryGetValue(classIndex, level, out value);
    }
}

/// <summary>
/// 强化技能全局表 <c>qword_147122940</c> 的最小注入模型。
///
/// <para><b>结构（第三十九轮一手取证）</b>：三层 <c>std::vector</c> ——
/// <c>外(Class 0..15) → 中(Skill ≤ 0xBB7) → 内(记录，224 B/条，按 Group 一槽一条)</c>。
/// 访问器 = <c>sub_14028B6F0(a1, skill, class, group)</c>（<c>group == 0xFF</c> 为通配）。</para>
///
/// <para>★ <b>否证（本轮的实质更正）</b>：本类原先的「有效类型 7..11」门**是误植** ——
/// 它来自 §47.2 对 <c>qword_14482EE58</c> 的旧假设，而那个全局**已被否证不是强化表**。
/// 真访问器 <c>sub_14028B6F0</c> **不引用任何全局、也没有任何 Type 门**；
/// 它的门只有：<c>Class &lt; 16</c> · <c>Skill ≤ 0xBB7</c> ·
/// 记录 <c>dword[3] == Skill</c>（自索引）· <c>dword[1] == group</c>。
/// 故本类**已去掉 Type 范围门**（<see cref="Definition.Type"/> 字段保留仅供追溯）。</para>
///
/// <para>★ 值块 = <b>40 个 float</b>（dword <c>[8..47]</c>）—— 与大师树的 20 槽不同；
/// 与 Passive 表的 <c>MaxPoint2="40"</c>（强化技能最高 40 级）自洽。</para>
/// </summary>
internal static class GameObjectEnhanceSkillTable
{
    public const int MaxSkillIndex = 0xBB7;
    public const int MaxClassIndex = 0x0F;

    /// <summary>记录步长（原版 <c>result += 224</c>）。</summary>
    public const int RecordSize = 224;

    /// <summary>值块槽数：dword <c>[8..47]</c> ⇔ 等级 1..40（1-based，与大师树的 0-based 不同口径）。</summary>
    public const int ValueSlotCount = 40;

    internal sealed class Definition
    {
        private readonly float[] _values;

        public Definition(int skillIndex, int classIndex, int group, int type, float[] values,
            int color = 0, int relatedSkill = 0, int index = 0, int minLevel = 0, int maxLevel = 0,
            int[]? requireSkills = null, int[]? requireSkillPoints = null)
        {
            SkillIndex = skillIndex;
            ClassIndex = classIndex;
            Group = group;
            Type = type;
            Color = color;
            RelatedSkill = relatedSkill;
            Index = index;
            MinLevel = minLevel;
            MaxLevel = maxLevel;
            RequireSkills = requireSkills ?? [0, 0, 0];
            RequireSkillPoints = requireSkillPoints ?? [-1, -1, -1];
            _values = (float[])values.Clone();
        }

        public int SkillIndex { get; }
        public int ClassIndex { get; }
        public int Group { get; }

        /// <summary>记录 <c>+8</c>（XML <c>Index</c>）—— 0x7E 01 回帧 <c>[9..10]</c> 的来源。</summary>
        public int Index { get; }

        /// <summary>
        /// 记录 <c>+20</c>（XML <c>MinLevel</c>）。★ 在 0x7E 01 里被当**每次升级的点数消耗/步长**
        /// 使用（<c>sub_14028DD50</c>：<c>points &lt; rec+20</c> 拒、成功后 <c>points -= rec+20</c>、
        /// 已有槽写 <c>rec+20 + slot.Level</c>），不是角色等级门。
        /// </summary>
        public int MinLevel { get; }

        /// <summary>记录 <c>+24</c>（XML <c>MaxLevel</c>）—— 已有槽 <c>Level+1 ≥ MaxLevel</c> 即拒。</summary>
        public int MaxLevel { get; }

        /// <summary>记录 <c>+200..211</c>（XML <c>RequireSkill1..3</c>）。</summary>
        public int[] RequireSkills { get; }

        /// <summary>记录 <c>+212..223</c>（XML <c>RequireSkillPoint1..3</c>）。</summary>
        public int[] RequireSkillPoints { get; }

        /// <summary>⚠ 原版**没有**这个字段语义（见类注释的否证）；保留供追溯。</summary>
        public int Type { get; }

        /// <summary>记录 <c>+16</c>（XML <c>Color</c> 属性）—— 0x7E 05 计数环把它当
        /// **被动组指示器**用（<c>Color == (被动Group != 0)</c>，第四十五轮消费点）。</summary>
        public int Color { get; }

        /// <summary>记录 <c>+196</c>（XML <c>RelatedSkill</c> 属性）—— 槽位 MatchIndex 的
        /// 第二级回退源（第四十五轮）。</summary>
        public int RelatedSkill { get; }

        public bool TryGetValue(int level, out float value)
        {
            value = 0;
            if (level < 0 || level >= _values.Length)
            {
                return false;
            }

            value = _values[level];
            return true;
        }
    }

    private static Dictionary<(int SkillIndex, int ClassIndex, int Group), Definition>? _records;

    public static bool IsLoaded => _records is not null;
    public static int Count => _records?.Count ?? 0;

    public static void Load(IEnumerable<Definition> definitions)
    {
        var map = new Dictionary<(int SkillIndex, int ClassIndex, int Group), Definition>();
        foreach (Definition definition in definitions)
        {
            map[(definition.SkillIndex, definition.ClassIndex, definition.Group)] = definition;
        }

        _records = map;
    }

    public static void Clear() => _records = null;

    public static bool TryGet(int skillIndex, int classIndex, int group, out Definition definition)
    {
        definition = null!;
        // ★ 门 = sub_14028B6F0 的三道 + 字典命中（**无 Type 门**，见类注释否证）。
        if (_records is null
            || skillIndex < 0
            || skillIndex > MaxSkillIndex
            || classIndex < 0
            || classIndex > MaxClassIndex
            || group < 0
            || !_records.TryGetValue((skillIndex, classIndex, group), out Definition? candidate))
        {
            return false;
        }

        definition = candidate;
        return true;
    }

    /// <summary>
    /// <c>sub_14028B6F0</c> 的<b>通配支</b>（第 4 参 <c>== 0xFF</c> 时那句
    /// <c>a4 == 0xFF ‖ *(DWORD*)(rec+4) == a4</c> 短路成恒真 ⇒ 组号不比，返回该 <c>(class, skill)</c>
    /// 向量里**第一条**自号相符的记录）。族归并号解析（<c>sub_14045D970</c> 的第 ② 级）就是这么调的
    /// —— 它传的正是 AddSkill 的 <c>a5</c>，而选角装载腿恒传 255。
    /// <para>「第一条」= 装载 push 序；本仓字典按装载序枚举 ⇒ 无删除时与原版同序。</para>
    /// </summary>
    public static bool TryGetFirstForSkill(int skillIndex, int classIndex, out Definition definition)
    {
        definition = null!;
        if (_records is null || skillIndex < 0 || skillIndex > MaxSkillIndex
            || classIndex < 0 || classIndex > MaxClassIndex)
        {
            return false;
        }

        foreach (Definition candidate in _records.Values)
        {
            if (candidate.SkillIndex == skillIndex && candidate.ClassIndex == classIndex)
            {
                definition = candidate;
                return true;
            }
        }

        return false;
    }

    public static bool TryGetValue(int skillIndex, int classIndex, int group, int level, out float value)
    {
        value = 0;
        return TryGet(skillIndex, classIndex, group, out Definition definition)
            && definition.TryGetValue(level, out value);
    }
}

/// <summary>
/// 强化被动表 <c>qword_147122AC0</c> 的最小注入模型。
///
/// <para><b>结构（第四十四轮一手取证，伪码 <c>.ida-mcp/_passive_loader.c</c>）</b>：
/// 三层 <c>std::vector</c> —— <c>外(Class 0..15) → 中(Group，24 B/槽 = 内层 vector 三元组) → 内(记录 404 B/条)</c>。
/// 装载器 <c>sub_140289840</c> 先把每个 Class 的中层**预扩到恰好 3 个 Group 槽**、
/// 但 push 门的界是 <c>group ≤ 1</c>（<c>(unsigned)v129 &lt;= 1</c>，越界行**静默丢弃**无日志）；
/// 访问器 = <c>sub_14028B790(class, group, skill)</c>：<c>Class &lt; 16</c> ·
/// <c>group &lt; 中层元素数</c> · 内层**线性扫**判据 <c>rec+4 == group && rec+12 == skill ≤ 0xBB7</c>。</para>
///
/// <para><b>记录 404 B 逐字段</b>（头四字段与 224 B 主表同构）：<c>+0</c> Class · <c>+4</c> Group ·
/// <c>+8</c> Index · <c>+12</c> Skill · <c>+16..+51</c> 9×i32 三段条件
/// （PointCondition_s/NeedPoint_s/MaxPoint_s，s=0..2，各段连续 3 dword）·
/// <b>两个公式段</b>（各 172 B，装载期从公式表 type 3（//SkillTree）按等级 1..40 求值预填 40×f32）：
/// 段 s ∈ {0,1} = <c>{ StartPoint i32 · EndPoint i32 · FormulaID i32 · 40×f32 值块 }</c>
/// （段 0 = <c>+52..+223</c>，段 1 = <c>+224..+395</c>；<c>+396..+403</c> 尾 8 B 无读者、未建模）。
/// handler 侧交叉验证：<c>sub_14028E230</c> 读值块走 <c>rec + 4*(44*s + k) + 60</c>（k=1..40），
/// 与该布局逐字吻合。</para>
///
/// <para>StartPoint/EndPoint 是**加点等级窗**（1-based，数据侧恒 0..30 / 31..40），
/// 值块仍按 1..40 全量预填（原版求值循环 <c>n40 = 1..40</c> 不看窗口）。</para>
/// </summary>
internal static class GameObjectEnhanceSkillPassiveTable
{
    public const int MaxSkillIndex = 0xBB7;
    public const int MaxClassIndex = 0x0F;

    /// <summary>外层每 Class 预扩的中层槽数（装载器 resize 到 3）。</summary>
    public const int GroupSlotCount = 3;

    /// <summary>装载期 push 门：原版 <c>(unsigned)group &lt;= 1</c>，group 2 槽存在但永远填不进数据。</summary>
    public const int MaxLoadableGroup = 1;

    /// <summary>记录步长（原版 <c>*(qword)(v108 + 8) += 404</c>）。</summary>
    public const int RecordSize = 404;

    /// <summary>条件段数（XML 的 PointCondition0..2 / NeedPoint0..2 / MaxPoint0..2）。</summary>
    public const int ConditionStageCount = 3;

    /// <summary>每条记录的公式段数（XML 的 FormulaID0 / FormulaID1 两段）。</summary>
    public const int SegmentCount = 2;

    /// <summary>每段值块槽数：等级 1..40（1-based，与强化主表同口径）。</summary>
    public const int ValueSlotCount = 40;

    /// <summary>公式段：值块 = FormulaId 在 type 3（//SkillTree）按等级 1..40 的预填结果。</summary>
    internal sealed record FormulaSegment(int StartPoint, int EndPoint, int FormulaId, float[] Values);

    internal sealed class Definition
    {
        public Definition(
            int classIndex,
            int group,
            int index,
            int skillIndex,
            int[] pointConditions,
            int[] needPoints,
            int[] maxPoints,
            FormulaSegment segment0,
            FormulaSegment segment1)
        {
            ClassIndex = classIndex;
            Group = group;
            Index = index;
            SkillIndex = skillIndex;
            PointConditions = (int[])pointConditions.Clone();
            NeedPoints = (int[])needPoints.Clone();
            MaxPoints = (int[])maxPoints.Clone();
            Segment0 = segment0;
            Segment1 = segment1;
        }

        public int ClassIndex { get; }
        public int Group { get; }
        public int Index { get; }
        public int SkillIndex { get; }
        public IReadOnlyList<int> PointConditions { get; }
        public IReadOnlyList<int> NeedPoints { get; }
        public IReadOnlyList<int> MaxPoints { get; }
        public FormulaSegment Segment0 { get; }
        public FormulaSegment Segment1 { get; }

        /// <summary>取 <paramref name="segment"/>（0/1）等级 <paramref name="level"/>（0-based 0..39）的值。</summary>
        public bool TryGetSegmentValue(int segment, int level, out float value)
        {
            value = 0;
            FormulaSegment? seg = segment == 0 ? Segment0 : segment == 1 ? Segment1 : null;
            if (seg is null || level < 0 || level >= seg.Values.Length)
            {
                return false;
            }

            value = seg.Values[level];
            return true;
        }

        /// <summary>数值直读（越界 ⇒ 0）—— 0x7E 07 期望值计算的消费形态（第四十五轮）。</summary>
        public float GetValue(int segment, int zeroBasedLevel)
            => TryGetSegmentValue(segment, zeroBasedLevel, out float value) ? value : 0f;
    }

    private static Dictionary<(int ClassIndex, int Group, int SkillIndex), Definition>? _records;

    public static bool IsLoaded => _records is not null;
    public static int Count => _records?.Count ?? 0;

    public static void Load(IEnumerable<Definition> definitions)
    {
        var map = new Dictionary<(int ClassIndex, int Group, int SkillIndex), Definition>();
        foreach (Definition definition in definitions)
        {
            map[(definition.ClassIndex, definition.Group, definition.SkillIndex)] = definition;
        }

        _records = map;
    }

    public static void Clear() => _records = null;

    /// <summary>门 = <c>sub_14028B790</c> 的三道：<c>Class &lt; 16</c> ·
    /// <c>Skill ≤ 0xBB7</c> · 记录 <c>+4 == group && +12 == skill</c>（键即判据）。</summary>
    public static bool TryGet(int classIndex, int group, int skillIndex, out Definition definition)
    {
        definition = null!;
        if (_records is null
            || classIndex < 0
            || classIndex > MaxClassIndex
            || group < 0
            || group >= GroupSlotCount
            || skillIndex < 0
            || skillIndex > MaxSkillIndex
            || !_records.TryGetValue((classIndex, group, skillIndex), out Definition? candidate))
        {
            return false;
        }

        definition = candidate;
        return true;
    }

    /// <summary>
    /// 按 <c>(Class, Group, Index)</c> 查 —— 0x7E 05 handler 的查法
    /// （<c>PAIR64__(index, group)</c> 扫 <c>rec+4/+8</c>，命中后读 <c>+12</c> 才知道技能号）。
    /// 线性扫（同原版 vector 语义），每 Class×Group 只有 ≤ 8 条。
    /// </summary>
    public static bool TryGetByIndex(int classIndex, int group, int index, out Definition definition)
    {
        definition = null!;
        if (_records is null
            || classIndex < 0
            || classIndex > MaxClassIndex
            || group < 0
            || group >= GroupSlotCount
            || index < 0)
        {
            return false;
        }

        foreach (KeyValuePair<(int ClassIndex, int Group, int SkillIndex), Definition> pair in _records)
        {
            if (pair.Key.ClassIndex == classIndex && pair.Key.Group == group
                && pair.Value.Index == index)
            {
                definition = pair.Value;
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// MagicField 表（原版两块**直索引缓冲**）的最小注入模型。
///
/// <para><b>结构（第四十四轮一手取证，伪码 <c>.ida-mcp/_magicfield_loader.c</c>）</b>：
/// 装载器 <c>sub_14028A6E0</c>（引用 XML 节名 <c>MagicFieldInfo</c> @<c>0x140666280</c> /
/// <c>MagicFieldBuffInfo</c> @<c>0x1406661d0</c>）。</para>
///
/// <para><b>MagicFieldInfo：20 B/条，<c>Type 直索引</b></c>（<c>5 * Type</c> dword 跨度写入）：
/// <c>+0</c> Type · <c>+4</c> Class（技能号，数据侧 851/852/853）· <c>+8</c> DisappearMs ·
/// <c>+12</c> CooldownMs —— ★ 两列装载期都是 <c>1000 * strtol</c> ⇒ **毫秒**（2026-10-31 E35 订正：
/// 旧注「+8 存秒」系误读；shard_012 装载器对 DisappearSec/CooldownSec 是同段两个 <c>1000 * strtol</c>）·
/// <c>+16</c> BaseRate f32（strtod）。</para>
///
/// <para><b>MagicFieldBuffInfo：60 B/条 = 15 槽，<c>ID 直索引</c></c>（<c>60 * ID</c> 写入）。
/// ★ 解析口径按原版逐字段**混用 strtol/strtod**（见 <see cref="BuffDefinition"/> 各字段注释），
/// 缺属性一律落 0（与原版 LABEL 分支一致）；<c>Name</c> 属性原版**不解析**（无读者）。</para>
/// </summary>
internal static class MagicFieldTable
{
    /// <summary>MagicFieldInfo 记录步长。</summary>
    public const int FieldRecordSize = 20;

    /// <summary>MagicFieldBuffInfo 记录步长。</summary>
    public const int BuffRecordSize = 60;

    /// <summary>MagicFieldInfo 一行（Type 直索引）。</summary>
    internal sealed record FieldDefinition(int Type, int Class, int DisappearMs, int CooldownMs, float BaseRate);

    /// <summary>
    /// MagicFieldBuffInfo 一行（ID 直索引，60 B 逐字段）。
    /// ★ 数值口径：EffectRateBase / DamagePer / DamageMultiplier / PoisonMultiplier = <b>i32（strtol）</b>，
    /// 其余数值字段 = <b>f32（strtod）</b> —— 与原版赋值语句逐条对应，勿"统一"成同类型。
    /// </summary>
    internal sealed record BuffDefinition(
        int Id,
        int EffectTimeSec,
        int EffectCountBase,
        int EffectRateBase,
        int DamagePer,
        float AddDamageBase,
        int DamageMultiplier,
        float Defense,
        float AddDefenseBase,
        float AttackSpeed,
        float AddAttackSpeedBase,
        float PoisonDamage,
        float PoisonDamageRange,
        float AddPoisonDamageBase,
        int PoisonMultiplier);

    private static Dictionary<int, FieldDefinition>? _fields;
    private static Dictionary<int, BuffDefinition>? _buffs;

    public static bool IsLoaded => _fields is not null && _buffs is not null;
    public static int FieldCount => _fields?.Count ?? 0;
    public static int BuffCount => _buffs?.Count ?? 0;

    public static void Load(IEnumerable<FieldDefinition> fields, IEnumerable<BuffDefinition> buffs)
    {
        var fieldMap = new Dictionary<int, FieldDefinition>();
        foreach (FieldDefinition field in fields)
        {
            fieldMap[field.Type] = field;
        }

        var buffMap = new Dictionary<int, BuffDefinition>();
        foreach (BuffDefinition buff in buffs)
        {
            buffMap[buff.Id] = buff;
        }

        _fields = fieldMap;
        _buffs = buffMap;
    }

    public static void Clear()
    {
        _fields = null;
        _buffs = null;
    }

    public static bool TryGetField(int type, out FieldDefinition field)
    {
        field = null!;
        return _fields is not null && _fields.TryGetValue(type, out field!);
    }

    public static bool TryGetBuff(int id, out BuffDefinition buff)
    {
        buff = null!;
        return _buffs is not null && _buffs.TryGetValue(id, out buff!);
    }
}

namespace MuServer.GameServer;

/// <summary>
/// Monster AI 五表（<c>Data\Monster\AI\</c>）。列序与越界门全部取自
/// <c>GameServer_pseudo</c> 的五个装载器；<b>五表均接而未消费</b>（本仓尚无 AI 运行时），
/// 只提供 <c>TryGet</c>，不得据此声称 AI 行为已复刻。
///
/// <para><b>一手证据</b>：</para>
/// <list type="bullet">
/// <item><c>MonsterAIAutomata</c> = <c>sub_1403CF780</c>：段 0；行
/// <c>Number Name Priority CurrentState NextState TransitionType TransitionRate
/// TransitionValueType TransitionValue DelayTime</c>；门：<c>Number ≤ 0x12B</c>(299)、
/// <c>Priority ≤ 0x1D</c>(29)、<c>CurrentState ≤ 7</c>；槽位键 =
/// <c>(Number,CurrentState,Priority)</c>（原版 <c>132*(Priority+30*CurrentState)</c>）。</item>
/// <item><c>MonsterAIElement</c> = <c>sub_1403D0650</c>：段 0；行
/// <c>Index Name Class Type SuccessRate DelayTime TargetType X Y</c>；门 <c>Index ≤ 0x63</c>(99)。
/// 该装载器末尾还以 <c>Source + "Monster\AI\MovePath\MovePath_35.dat"</c> 调
/// <c>sub_1403D3590</c>（MovePath 装载），本仓本轮只部署 .dat，不解析。</item>
/// <item><c>MonsterAIGroup</c> = <c>sub_1403D2370</c>：段 0；行
/// <c>Number Guid Monster Rank StartAI AI1 AI2 AI3 CreateType Map X Y Dir RegenType</c>；
/// 门 <c>Number ≤ 0x31</c>(49)、<c>Guid ≤ 0x63</c>(99)；按 (Number,Guid) 落槽。</item>
/// <item><c>MonsterAIRule</c> = <c>sub_1403D3740</c>：段 0；行
/// <c>Index Monster Name AIUnit RuleCondition WaitTime ContinuanceTime
/// Month Day Week Hour Minute</c>；原版门是<b>总记录数 ≤ 0xC7</b>(199)（不是 Index 上界），
/// Index/Monster 允许 <c>*</c>（−1）。当前部署件 0 行。</item>
/// <item><c>MonsterAIUnit</c> = <c>sub_1403D42C0</c>：段 0；行
/// <c>Index Name DelayTime Automata AIClassNormal AIClassMove AIClassAttack AIClassHeal
/// AIClassAvoid AIClassHelp AIClassSpecial AIClassEvent</c>；门 <c>Index ≤ 0x63</c>(99)，
/// Automata 只接受 <c>≤0x12B</c>(299) 的已存在号，八个 AI 类只接受 <c>≤0x63</c>(99)
/// 的已存在 Element 号，否则置空（原版不致命）。</item>
/// </list>
///
/// <para><b>本仓差异</b>：越界/重复 WARN + 拒收（原版数组槽位后者覆盖）；引用列只存原始号，
/// 不因“目标表尚未装载/不存在”而清空（引用解析属消费面，未建模）。</para>
/// </summary>
internal sealed record MonsterAiAutomataRow(
    int Number, string Name, int Priority, int CurrentState, int NextState, int TransitionType,
    int TransitionRate, int TransitionValueType, int TransitionValue, int DelayTime);

internal sealed record MonsterAiElementRow(
    int Index, string Name, int Class, int Type, int SuccessRate, int DelayTime,
    int TargetType, int X, int Y);

internal sealed record MonsterAiGroupRow(
    int Number, int Guid, int Monster, int Rank, int StartAi, int Ai1, int Ai2, int Ai3,
    int CreateType, int Map, int X, int Y, int Dir, int RegenType);

internal sealed record MonsterAiRuleRow(
    int Index, int Monster, string Name, int AiUnit, int RuleCondition, int WaitTime,
    int ContinuanceTime, int Month, int Day, int Week, int Hour, int Minute);

internal sealed record MonsterAiUnitRow(
    int Index, string Name, int DelayTime, int Automata,
    int AiClassNormal, int AiClassMove, int AiClassAttack, int AiClassHeal,
    int AiClassAvoid, int AiClassHelp, int AiClassSpecial, int AiClassEvent);

internal sealed class MonsterAiTables
{
    public const int MaxAutomata = 299;
    public const int MaxAutomataPriority = 29;
    public const int MaxAutomataState = 7;
    public const int MaxElement = 99;
    public const int MaxGroup = 49;
    public const int MaxGroupGuid = 99;
    public const int MaxRule = 199;
    public const int MaxUnit = 99;

    private readonly Dictionary<int, List<MonsterAiAutomataRow>> _automata;
    private readonly Dictionary<(int Number, int CurrentState, int Priority), MonsterAiAutomataRow> _automataByState;
    private readonly Dictionary<int, MonsterAiElementRow> _elements;
    private readonly Dictionary<(int Number, int Guid), MonsterAiGroupRow> _groups;
    private readonly List<MonsterAiRuleRow> _rules;
    private readonly Dictionary<int, MonsterAiUnitRow> _units;

    private MonsterAiTables(
        Dictionary<int, List<MonsterAiAutomataRow>> automata,
        Dictionary<(int Number, int CurrentState, int Priority), MonsterAiAutomataRow> automataByState,
        Dictionary<int, MonsterAiElementRow> elements,
        Dictionary<(int Number, int Guid), MonsterAiGroupRow> groups,
        List<MonsterAiRuleRow> rules,
        Dictionary<int, MonsterAiUnitRow> units,
        MonsterTableReport automataReport,
        MonsterTableReport elementReport,
        MonsterTableReport groupReport,
        MonsterTableReport ruleReport,
        MonsterTableReport unitReport)
    {
        _automata = automata;
        _automataByState = automataByState;
        _elements = elements;
        _groups = groups;
        _rules = rules;
        _units = units;
        AutomataReport = automataReport;
        ElementReport = elementReport;
        GroupReport = groupReport;
        RuleReport = ruleReport;
        UnitReport = unitReport;
    }

    public MonsterTableReport AutomataReport { get; }
    public MonsterTableReport ElementReport { get; }
    public MonsterTableReport GroupReport { get; }
    public MonsterTableReport RuleReport { get; }
    public MonsterTableReport UnitReport { get; }

    public bool TryGetAutomata(int number, int currentState, int priority, out MonsterAiAutomataRow row)
        => _automataByState.TryGetValue((number, currentState, priority), out row!);

    public bool TryGetAutomataRows(int number, out IReadOnlyList<MonsterAiAutomataRow> rows)
    {
        if (_automata.TryGetValue(number, out List<MonsterAiAutomataRow>? found))
        {
            rows = found;
            return true;
        }
        rows = [];
        return false;
    }

    public bool TryGetElement(int index, out MonsterAiElementRow row) => _elements.TryGetValue(index, out row!);

    public bool TryGetGroup(int number, int guid, out MonsterAiGroupRow row)
        => _groups.TryGetValue((number, guid), out row!);

    /// <summary>
    /// ★ G-09 绑定链的第一跳：按<b>怪物种类号</b>找它的 AI 群组行（<c>MonsterAIGroup.Monster</c> 列）。
    /// <para>表原本只有 <c>(Number, Guid)</c> 正查口 ⇒ 怪物在运行期拿不到自己的 AI，这条链就断在这里。
    /// 同一怪物号可能有多行（不同 Number/Guid 组），这里按装载顺序取第一行，与原版
    /// 「后写覆盖」同为任意序，<b>不</b>宣称有优先级。</para>
    /// </summary>
    public bool TryGetGroupByMonster(int monster, out MonsterAiGroupRow row)
    {
        foreach (MonsterAiGroupRow candidate in _groups.Values)
        {
            if (candidate.Monster == monster) { row = candidate; return true; }
        }

        row = null!;
        return false;
    }

    public bool TryGetRule(int index, out MonsterAiRuleRow row)
    {
        foreach (MonsterAiRuleRow candidate in _rules)
        {
            if (candidate.Index == index) { row = candidate; return true; }
        }
        row = null!;
        return false;
    }

    public bool TryGetUnit(int index, out MonsterAiUnitRow row) => _units.TryGetValue(index, out row!);

    public static MonsterAiTables Load(string automataPath, string elementPath, string groupPath,
        string rulePath, string unitPath)
    {
        var automata = new Dictionary<int, List<MonsterAiAutomataRow>>();
        // 原版槽位 = 132 * (Priority + 30 * CurrentState)，键是 (Number, CurrentState, Priority)；
        // 同一 Priority 在不同 CurrentState 下重复出现是正常数据（源包 210 行全部唯一）。
        var automataByState = new Dictionary<(int, int, int), MonsterAiAutomataRow>();
        MemScriptTableReader.ScriptDocument automataDocument = MemScriptTableReader.Read(automataPath);
        int rows = 0, rejected = 0, duplicates = 0, outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in automataDocument.Rows)
        {
            rows++;
            try
            {
                int number = MemScriptTableReader.IntAt(row.Tokens, 0);
                string name = MemScriptTableReader.TextAt(row.Tokens, 1);
                int priority = MemScriptTableReader.IntAt(row.Tokens, 2);
                int current = MemScriptTableReader.IntAt(row.Tokens, 3);
                if (number is < 0 or > MaxAutomata || priority is < 0 or > MaxAutomataPriority
                    || current is < 0 or > MaxAutomataState)
                {
                    outOfRange++;
                    rejected++;
                    continue;
                }
                var parsed = new MonsterAiAutomataRow(number, name, priority, current,
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8),
                    MemScriptTableReader.IntAt(row.Tokens, 9));
                if (!automataByState.TryAdd((number, current, priority), parsed))
                {
                    duplicates++;
                    rejected++;
                    continue;
                }
                if (!automata.TryGetValue(number, out List<MonsterAiAutomataRow>? list))
                {
                    list = [];
                    automata.Add(number, list);
                }
                list.Add(parsed);
            }
            catch (FormatException) { rejected++; }
        }
        var automataReport = new MonsterTableReport("MonsterAIAutomata", rows, automataByState.Count,
            rejected, duplicates, outOfRange, automataDocument.EndSeen, null);

        var elements = new Dictionary<int, MonsterAiElementRow>();
        MemScriptTableReader.ScriptDocument elementDocument = MemScriptTableReader.Read(elementPath);
        rows = 0; rejected = 0; duplicates = 0; outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in elementDocument.Rows)
        {
            rows++;
            try
            {
                int index = MemScriptTableReader.IntAt(row.Tokens, 0);
                if (index is < 0 or > MaxElement) { outOfRange++; rejected++; continue; }
                var parsed = new MonsterAiElementRow(index, MemScriptTableReader.TextAt(row.Tokens, 1),
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8));
                if (!elements.TryAdd(index, parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        var elementReport = new MonsterTableReport("MonsterAIElement", rows, elements.Count,
            rejected, duplicates, outOfRange, elementDocument.EndSeen, null);

        var groups = new Dictionary<(int, int), MonsterAiGroupRow>();
        MemScriptTableReader.ScriptDocument groupDocument = MemScriptTableReader.Read(groupPath);
        rows = 0; rejected = 0; duplicates = 0; outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in groupDocument.Rows)
        {
            rows++;
            try
            {
                int number = MemScriptTableReader.IntAt(row.Tokens, 0);
                int guid = MemScriptTableReader.IntAt(row.Tokens, 1);
                if (number is < 0 or > MaxGroup || guid is < 0 or > MaxGroupGuid)
                {
                    outOfRange++;
                    rejected++;
                    continue;
                }
                var parsed = new MonsterAiGroupRow(number, guid,
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8),
                    MemScriptTableReader.IntAt(row.Tokens, 9),
                    MemScriptTableReader.IntAt(row.Tokens, 10),
                    MemScriptTableReader.IntAt(row.Tokens, 11),
                    MemScriptTableReader.IntAt(row.Tokens, 12),
                    MemScriptTableReader.IntAt(row.Tokens, 13));
                if (!groups.TryAdd((number, guid), parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        var groupReport = new MonsterTableReport("MonsterAIGroup", rows, groups.Count,
            rejected, duplicates, outOfRange, groupDocument.EndSeen, null);

        var rules = new List<MonsterAiRuleRow>();
        var ruleIndexes = new HashSet<int>();
        MemScriptTableReader.ScriptDocument ruleDocument = MemScriptTableReader.Read(rulePath);
        rows = 0; rejected = 0; duplicates = 0; outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in ruleDocument.Rows)
        {
            rows++;
            // ★ 界要判在 Index 列上，不是判已收行数的位置。此前写的是 `rules.Count > MaxRule`：
            //   一是比兄弟表（Automata/Element/Group/Unit 全判 id 列）口径不一致，二是 `>` 多收一行
            //   （第 200 行才拒，即 id 允许到 200），三是 Index=99999 或负数照收 ——
            //   TryGetRule 线性扫 Index 相等，收进来也永远取不到，只是把越界行混进 Count 里。
            int ruleIndex;
            try { ruleIndex = MemScriptTableReader.IntAt(row.Tokens, 0); }
            catch (FormatException) { rejected++; continue; }
            if (ruleIndex is < 0 or > MaxRule) { outOfRange++; rejected++; continue; }
            if (!ruleIndexes.Add(ruleIndex)) { duplicates++; rejected++; continue; }
            try
            {
                rules.Add(new MonsterAiRuleRow(
                    ruleIndex,
                    MemScriptTableReader.IntAt(row.Tokens, 1),
                    MemScriptTableReader.TextAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8),
                    MemScriptTableReader.IntAt(row.Tokens, 9),
                    MemScriptTableReader.IntAt(row.Tokens, 10),
                    MemScriptTableReader.IntAt(row.Tokens, 11)));
            }
            catch (FormatException) { rejected++; }
        }
        var ruleReport = new MonsterTableReport("MonsterAIRule", rows, rules.Count,
            rejected, duplicates, outOfRange, ruleDocument.EndSeen, null);

        var units = new Dictionary<int, MonsterAiUnitRow>();
        MemScriptTableReader.ScriptDocument unitDocument = MemScriptTableReader.Read(unitPath);
        rows = 0; rejected = 0; duplicates = 0; outOfRange = 0;
        foreach (MemScriptTableReader.ScriptRow row in unitDocument.Rows)
        {
            rows++;
            try
            {
                int index = MemScriptTableReader.IntAt(row.Tokens, 0);
                if (index is < 0 or > MaxUnit) { outOfRange++; rejected++; continue; }
                var parsed = new MonsterAiUnitRow(index, MemScriptTableReader.TextAt(row.Tokens, 1),
                    MemScriptTableReader.IntAt(row.Tokens, 2),
                    MemScriptTableReader.IntAt(row.Tokens, 3),
                    MemScriptTableReader.IntAt(row.Tokens, 4),
                    MemScriptTableReader.IntAt(row.Tokens, 5),
                    MemScriptTableReader.IntAt(row.Tokens, 6),
                    MemScriptTableReader.IntAt(row.Tokens, 7),
                    MemScriptTableReader.IntAt(row.Tokens, 8),
                    MemScriptTableReader.IntAt(row.Tokens, 9),
                    MemScriptTableReader.IntAt(row.Tokens, 10),
                    MemScriptTableReader.IntAt(row.Tokens, 11));
                if (!units.TryAdd(index, parsed)) { duplicates++; rejected++; }
            }
            catch (FormatException) { rejected++; }
        }
        var unitReport = new MonsterTableReport("MonsterAIUnit", rows, units.Count,
            rejected, duplicates, outOfRange, unitDocument.EndSeen, null);

        return new(automata, automataByState, elements, groups, rules, units,
            automataReport, elementReport, groupReport, ruleReport, unitReport);
    }
}

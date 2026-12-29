namespace MuServer.GameServer;

/// <summary>一拍自动机裁决的结果。</summary>
internal enum AutomataStep
{
    /// <summary>这只怪没有 AI 单元（未绑 AIUnit / 表里没有该号）⇒ 本仓继续跑旧平铺近战，行为不回退。</summary>
    NoAutomata = 0,
    /// <summary>这一拍什么都没做（还没到 <c>DelayTime</c> 节拍）。</summary>
    Waited,
    /// <summary>按优先级扫完所有行，没有一条转移的判据成立 ⇒ 留在当前状态。</summary>
    Held,
    /// <summary>换到了新状态。</summary>
    Transitioned,
}

/// <summary>
/// 自动机型 4/5 要的三个血量量 —— 逐一对应原版对象偏移：
/// <c>Life = obj+252</c>（F32）、<c>MaxLife = obj+256</c>（F32）、<c>AddLife = obj+360</c>（I32，附加血量）。
/// 三个号都能在 <c>GameObjectProperties</c> 里查到同名条目，所以这不是新造的抽象。
/// </summary>
internal readonly record struct AutomataBlood(float Life, float MaxLife, int AddLife)
{
    /// <summary>三个量全 0 —— 用来表达「这只怪的血量没读出来」，判据照原式算（不特殊放行）。</summary>
    public static readonly AutomataBlood Empty = default;
}

/// <summary>
/// 型 0xC 判据要的「另一只怪」快照 —— 对应伪码里 <c>n0x658F_30[i]</c> 的
/// <c>+354/+352</c> 坐标、<c>+358</c> 地图、<c>+180</c> 类号、<c>+130</c> 存活、
/// <c>+540</c> 状态与 <c>+252/+256/+360</c> 三血量量。
/// </summary>
internal readonly record struct AutomataAlly(
    int Index, int Map, int X, int Y, int Class, bool Alive, int State,
    float Life, float MaxLife, int AddLife);

/// <summary>
/// 自动机判据的自体上下文。观察表的度量走 <see cref="MonsterAiAutomata.State"/>（per-monster），
/// 这里只带「自己是谁 + 同批怪快照」—— 型 0xC 的 <c>sub_1403D5E30</c> 要扫全场怪物。
/// </summary>
internal sealed record AutomataSenses(
    int SelfIndex, int SelfClass, int SelfMap, int SelfX, int SelfY, int GroupNumber,
    IReadOnlyList<AutomataAlly>? Allies);

/// <summary>
/// ★ G-09 自动机状态机 —— 原版 <c>sub_1403D0150</c>（254 行，
/// 日志串 <c>"[MonsterAIAutomataInfo][RunAutomataInfo][Unk] Index:%d"</c>）的本仓等价物。
///
/// <para><b>为什么这是"接上"而不是"又写一个类"</b>：<c>MonsterAIAutomata/Unit/Element/Group/Rule</c>
/// 五张表此前是「装载完成、零消费者」，而 <c>BasicAI / CurrentAI / CurrentAIState /
/// LastAutomataRuntime / LastAutomataDelay / GroupNumber / SubGroupNumber / RegenType</c>
/// 这八个对象字段<b>登记了却从没有人写</b>（<c>GameObjectProperties.cs:540-549</c>）。
/// 本类同时把这两头接上：表 → 决策，决策 → 那八个字段。</para>
///
/// <para><b>行布局（一手 <c>sub_1403D0150</c>）</b>：槽 = <c>132 * (Priority + 30 * CurrentState)</c>
/// （⇒ 8 状态 × 30 优先级），行内 <c>+24</c>=TransitionType、<c>+28</c>=TransitionRate、
/// <c>+36</c>=TransitionValue、<c>+40</c>=DelayTime。装载器 <c>sub_1403CF780</c> 的门是
/// <c>Number ≤ 299 / Priority ≤ 29 / CurrentState ≤ 7</c>，都已落在 <see cref="MonsterAiTables"/>。</para>
/// </summary>
internal sealed class MonsterAiAutomata
{
    /// <summary>每状态的优先级槽数（原版 <c>30 * CurrentState</c> 那个 30）。</summary>
    public const int PrioritiesPerState = 30;
    public const int MaxState = 7;

    private readonly MonsterAiTables? _tables;
    private readonly Random _random;

    public MonsterAiAutomata(MonsterDataPlane? plane, Random? random = null)
    {
        _tables = plane?.Ai;
        _random = random ?? Random.Shared;
    }

    public bool HasData => _tables is not null;

    /// <summary>最近一次 <see cref="Step"/> 结束时该状态机停在哪个状态。
    /// 存在的理由只有一个：让调用方（和自测）能核对「跑在状态机里的值」和
    /// 「写进 <c>obj+3560{CurrentAIState}</c> 的值」是同一个 —— 转移的目标态<b>可以是 0</b>，
    /// 所以「字段非 0」不能当接缝判据。</summary>
    public int LastState { get; private set; }

    public long StepsWithoutAutomata { get; private set; }
    public long Transitions { get; private set; }
    /// <summary>判据依赖本仓未建模的<b>群组实例表</b>（<c>unk_149F30F50</c>，0xA/0xB）而跳过的行数。
    /// 部署件 210 行里没有这两型 ⇒ 当前恒 0；这条不是"失败"，是**没证就不当会**的记账。</summary>
    public long UnprovenPredicates { get; private set; }

    /// <summary>观察表播种 / 清槽次数（原版 <c>sub_1404B5420</c> 的 20 槽加边、<c>sub_1404B5BF0</c> 的离屏清槽）。</summary>
    public long ObservationsSeeded { get; private set; }
    public long ObservationsCleared { get; private set; }

    /// <summary>候选之后真的掷过率的次数 / 其中掷空（⇒ 原式继续扫下一行）的次数。</summary>
    public long RateRolls { get; private set; }
    public long RateRollsMissed { get; private set; }

    /// <summary>本仓把「写 obj+3560」直接放在候选成功时做的次数 ——
    /// 原生还要等元素执行器 <c>sub_1403D0EA0</c> 返回非 0 才写（见 <see cref="Commit"/> 的注）。</summary>
    public long StateWritesAfterExecutor { get; private set; }

    /// <summary>最近一次被选中（候选 + 掷中）的那一行；没选中 ⇒ <c>null</c>。供台架钉「跳到哪个态、等了多久」。</summary>
    public MonsterAiAutomataRow? SelectedRow { get; private set; }

    /// <summary>
    /// 一只怪的自动机账。状态与节拍存在这里；<b>20 槽观察表也在这里</b> ——
    /// 原版是 per-monster 运行期内存（<c>obj+3592</c>/<c>+3596</c>），语义是
    /// 「被观察对象号 + 度量」：视口加边时播种 <c>1000</c>，效果脚本再按
    /// <c>value/10</c>（部分技能 <c>/40</c>）累加，离屏/死亡清槽。
    /// </summary>
    internal sealed class State
    {
        /// <summary>MonsterAIGroup.Number / Guid —— 写进 <c>obj+3568{GroupNumber}</c> /
        /// <c>obj+3572{SubGroupNumber}</c>（编队那一支的判据 0xA/0xB 读的就是前者）。</summary>
        public int GroupNumber;
        public int SubGroupNumber;
        /// <summary><c>obj+3580{RegenType}</c>：群组行给的再生类型，本仓只登记不复刻其分支。</summary>
        public int RegenType;
        /// <summary>绑到的 MonsterAIUnit 号（= 群组行的 StartAI）。</summary>
        public int UnitIndex;
        public int AutomataNumber;
        public int CurrentState;
        public long NextRuntimeMs;
        public long NextUnitRuntimeMs;
        public int DelayMs;
        /// <summary>20 槽观察表：<c>Index</c> = 被观察对象号（-1 = 空槽），<c>Metric</c> = 度量。
        /// 只有「玩家进了这只怪的视口」才会占槽；本仓没有怪物侧 75 格视口，按视距近似。</summary>
        public readonly (int Index, int Metric)[] Observed = new (int, int)[20];

        public State()
        {
            // 原版空槽标记是 `+3592 = -1`（对象号 > 0x658F）；C# 数组默认 (0,0) 会被当成
            // 「正在观察 0 号对象」，所以逐槽先写 -1。
            for (int slot = 0; slot < Observed.Length; slot++) { Observed[slot] = (-1, 0); }
        }
    }

    /// <summary>观察表播种值 —— 一手 <c>sub_1404B5420:55</c> 的 <c>*(_DWORD *)(v13 + 3596) = 1000</c>。</summary>
    public const int ObservationSeedMetric = 1000;

    /// <summary>
    /// <summary>
    /// 绑定链：<c>怪物种类 → MonsterAIGroup{StartAI} → MonsterAIUnit{Automata}</c>。
    /// <para>三跳全是部署件里的真实引用，装载器已经校验过「Automata 只接受 ≤299 的<b>已存在</b>号、
    /// 八个 AI 类只接受 ≤99 的<b>已存在</b> Element 号，否则置空」⇒ 这里拿到 0 就是「厂商没给这只怪配 AI」，
    /// 不是查表失败，两者都由 <see cref="StepsWithoutAutomata"/> 计数而不是当成错误。</para>
    /// </summary>
    public bool TryBind(int monsterClass, out State state)
    {
        state = new State();
        if (_tables is null) { return false; }
        if (!_tables.TryGetGroupByMonster(monsterClass, out MonsterAiGroupRow group) || group is null)
        {
            return false;
        }

        state.GroupNumber = group.Number;
        state.SubGroupNumber = group.Guid;
        state.RegenType = group.RegenType;
        if (group.StartAi <= 0 || !_tables.TryGetUnit(group.StartAi, out MonsterAiUnitRow unit) || unit is null)
        {
            return false;
        }

        state.UnitIndex = group.StartAi;
        state.DelayMs = unit.DelayTime;
        if (unit.Automata <= 0 || !_tables.TryGetAutomataRows(unit.Automata, out IReadOnlyList<MonsterAiAutomataRow> rows)
            || rows.Count == 0)
        {
            return false;
        }

        state.AutomataNumber = unit.Automata;
        return true;
    }

    /// <summary>
    /// ★ 20 槽观察表的加边/离屏 —— 一手 <c>sub_1404B5420</c> 与 <c>sub_1404B5BF0</c>：
    /// 怪物视口加入一名<b>玩家</b>时取第一个空槽写 <c>(玩家号, 1000)</c>；玩家离开视口/死亡时清回 <c>-1</c>。
    /// <para>本仓没有怪物侧 75 格视口（<c>obj+1112</c>），这里以「存活 + 同图 + 距 ≤ <c>ViewRange</c>」
    /// 近似视口成员关系 —— 这是本轮唯一自造的近似，已在总账 G-09 明记。</para>
    /// </summary>
    public void Observe(State state, IReadOnlyList<MonsterPlayer> players, int map, int x, int y, int viewRange)
    {
        for (int slot = 0; slot < state.Observed.Length; slot++)
        {
            (int index, _) = state.Observed[slot];
            if (index < 0) { continue; }
            MonsterPlayer? seen = null;
            for (int p = 0; p < players.Count; p++)
            {
                if (players[p].Index == index) { seen = players[p]; break; }
            }
            if (seen is null || !seen.Alive || seen.Map != map
                || MonsterWorld.Distance(x, y, seen.X, seen.Y) > viewRange)
            {
                state.Observed[slot] = (-1, 0);
                ObservationsCleared++;
            }
        }

        for (int p = 0; p < players.Count; p++)
        {
            MonsterPlayer player = players[p];
            if (!player.Alive || player.Map != map
                || MonsterWorld.Distance(x, y, player.X, player.Y) > viewRange) { continue; }
            bool present = false;
            for (int slot = 0; slot < state.Observed.Length; slot++)
            {
                if (state.Observed[slot].Index == player.Index) { present = true; break; }
            }
            if (present) { continue; }
            for (int slot = 0; slot < state.Observed.Length; slot++)
            {
                if (state.Observed[slot].Index >= 0) { continue; }
                state.Observed[slot] = (player.Index, ObservationSeedMetric);
                ObservationsSeeded++;
                break;
            }
        }
    }

    /// <summary>观察表里目标号的度量；不在表（含目标号非法）⇒ <c>-1</c>（原版 <c>v30/v33 = -1</c>）。</summary>
    public static int MetricFor(State state, int targetIndex)
    {
        if (targetIndex is < 0 or > GameObjectProperties.SlotMaxIndex) { return -1; }
        for (int slot = 0; slot < state.Observed.Length; slot++)
        {
            if (state.Observed[slot].Index == targetIndex) { return state.Observed[slot].Metric; }
        }
        return -1;
    }

    /// <summary>
    /// 跑一拍 —— 对应 <c>sub_1403D0150(automataInstance, objIdx)</c> 的<strong>整个扫描</strong>：
    /// 从当前状态的 0 号优先级往下走，第一个「候选且掷中」的行就是它返回的那一行。
    /// </summary>
    /// <param name="targetIndex"><c>obj+784{TargetNumber}</c>；上界 <c>0x658F</c> = 25999。</param>
    /// <param name="distanceToTarget"><c>sub_1404A8AD0(自己, 目标)</c> 的本仓读法。</param>
    /// <param name="attackRange"><c>obj+982{AttackRange}</c>。</param>
    /// <param name="blood"><c>obj+252{Life} / +256{MaxLife} / +360{AddLife}</c> —— 型 4/5 的判据要用。</param>
    /// <param name="senses">自身体感（自身类号/坐标/群组号 + 同批怪快照）—— 型 0xC 的 <c>sub_1403D5E30</c> 要扫怪。
    /// 传 null ⇒ 型 0xC 恒不候选（没有可扫的对象），与「场上没有别的怪」同义。</param>
    public AutomataStep Step(State state, int targetIndex, int distanceToTarget, int attackRange,
        in AutomataBlood blood, long nowMs, Func<MonsterAiAutomataRow, bool>? execute = null,
        AutomataSenses? senses = null)
    {
        SelectedRow = null;
        if (_tables is null || state.AutomataNumber <= 0)
        {
            StepsWithoutAutomata++;
            return AutomataStep.NoAutomata;
        }

        LastState = state.CurrentState;
        // 调用方的节拍门：`GetTickCount() - obj+3752 >= obj+3756`（dword 938/939）。
        // ★ 两个槽都只在「某行被选中」时才被写（3752 由调用方盖戳、3756 由本行写 DelayTime），
        //   所以<strong>没选中 ⇒ 下一拍照常再扫</strong>，不能在这里推进时钟。
        if (nowMs < state.NextUnitRuntimeMs || (state.NextRuntimeMs != 0 && nowMs < state.NextRuntimeMs)) { return AutomataStep.Waited; }

        int targetMetric = MetricFor(state, targetIndex);
        int current = Math.Clamp(state.CurrentState, 0, MaxState);
        for (int priority = 0; priority < PrioritiesPerState; priority++)
        {
            if (!_tables.TryGetAutomata(state.AutomataNumber, current, priority, out MonsterAiAutomataRow row))
            {
                continue;
            }

            AutomataVerdict verdict = Evaluate(row, targetIndex, distanceToTarget, attackRange, in blood,
                targetMetric, senses);
            if (verdict == AutomataVerdict.Unproven)
            {
                UnprovenPredicates++;
                continue;
            }

            if (verdict == AutomataVerdict.Skip)
            {
                // 伪码的非候选支是 `goto LABEL_73` = 直接取下一行，<b>不掷率</b>。
                continue;
            }

            // 候选支 = `goto LABEL_31`：掷一次率，掷中才把 obj+3756 写成 DelayTime 并整体返回这一行；
            // 掷不中是落到 LABEL_73 <b>接着扫下一行</b>，不是整拍作废。
            if (!RollCommits(row)) { continue; }
            return Commit(state, row, nowMs, execute);
        }

        // 一行都没选中 ⇒ 不动时钟、不改状态（原版此时 return 0，调用方连 3752 都不盖）。
        LastState = state.CurrentState;
        return AutomataStep.Held;
    }

    /// <summary>
    /// 原版的率：<c>if (rand % 100 &lt; (DWORD)row.TransitionRate)</c> ⇒ 提交。
    /// <para>★ 比较是<strong>无符号</strong>的（伪码里那一侧写的是 <c>*(_DWORD *)</c>），
    /// 所以装载器把 <c>*</c> 落成 <c>-1</c> 之后，它变成 <c>0xFFFFFFFF</c> ⇒ <b>恒提交</b>；
    /// <c>100</c> 也是恒提交（rand%100 永远 &lt; 100）。部署件里 rate 常见 0/1/2/4/6 ⇒
    /// 那是「每拍 0..6% 的转移概率」，不是「命中率 94%」。</para>
    /// </summary>
    private bool RollCommits(MonsterAiAutomataRow row)
    {
        uint rate = unchecked((uint)row.TransitionRate);
        if (rate >= 100) { return true; }      // 含 -1 ⇒ 0xFFFFFFFF：不掷，直接提交

        RateRolls++;
        if ((uint)(_random.Next(100)) < rate) { return true; }

        RateRollsMissed++;
        return false;
    }

    private AutomataStep Commit(State state, MonsterAiAutomataRow row, long nowMs,
        Func<MonsterAiAutomataRow, bool>? execute)
    {
        // sub_1403CEEF0: selected row updates cadence even if the element fails;
        // CurrentAIState is committed only after ForceAIElement returns nonzero.
        TouchRuntime(state, nowMs, row.DelayTime);
        SelectedRow = row;
        if (execute is not null && !execute(row)) { return AutomataStep.Held; }
        if (_tables is not null && _tables.TryGetUnit(state.UnitIndex, out var unit))
        { state.NextUnitRuntimeMs = nowMs + Math.Max(0, unit.DelayTime); }
        StateWritesAfterExecutor++;
        state.CurrentState = Math.Clamp(row.NextState, 0, MaxState);
        Transitions++;
        LastState = state.CurrentState;
        return AutomataStep.Transitioned;
    }

    /// <summary>S21 sub_1403CEEF0: unit +144 + 8*NextState selects one of eight element pointers.</summary>
    internal bool TryGetElement(State state, MonsterAiAutomataRow row, out MonsterAiElementRow element)
    {
        element = null!;
        if (_tables is null || !_tables.TryGetUnit(state.UnitIndex, out var unit)) { return false; }
        int index = row.NextState switch
        {
            0 => unit.AiClassNormal, 1 => unit.AiClassMove, 2 => unit.AiClassAttack,
            3 => unit.AiClassHeal, 4 => unit.AiClassAvoid, 5 => unit.AiClassHelp,
            6 => unit.AiClassSpecial, 7 => unit.AiClassEvent, _ => -1,
        };
        return index >= 0 && _tables.TryGetElement(index, out element);
    }

    private static void TouchRuntime(State state, long nowMs, int delayMs)
    {
        // The native row delay is used verbatim; zero allows the next host tick.
        state.DelayMs = Math.Max(0, delayMs);
        state.NextRuntimeMs = nowMs + state.DelayMs;
    }

    private enum AutomataVerdict { Accept, Skip, Unproven }

    /// <summary>判据的三态，对台架开放（本仓不给生产代码用，生产只走 <see cref="Step"/>）。</summary>
    internal enum AutomataJudgement { Candidate, NotCandidate, Unproven }

    /// <summary>
    /// ★ 只给自测用的判据缝：把 <see cref="Evaluate"/> 的<strong>单行</strong>结论暴露出来，
    /// 好把型 4/5 的浮点边界钉成确定的数字（走 <see cref="Step"/> 就得靠整表的优先级顺序，
    /// 那是「数据形状碰巧」而不是「判据本身」）。
    /// <para><paramref name="targetMetric"/> 是观察表里目标那格的度量（不在表 = <c>-1</c>）；
    /// <paramref name="senses"/> 供型 0xC 扫同批怪。</para>
    /// </summary>
    internal static AutomataJudgement Judge(MonsterAiAutomataRow row, int targetIndex, int distanceToTarget,
        int attackRange, in AutomataBlood blood, int targetMetric = -1, AutomataSenses? senses = null)
        => Evaluate(row, targetIndex, distanceToTarget, attackRange, in blood, targetMetric, senses) switch
        {
            AutomataVerdict.Accept => AutomataJudgement.Candidate,
            AutomataVerdict.Skip => AutomataJudgement.NotCandidate,
            _ => AutomataJudgement.Unproven,
        };

    /// <summary>
    /// 逐型判据 —— ★ 2026-10-30 的**极性订正**：本函数第一版把伪码那两个标号读反了。
    /// <para><c>sub_1403D0150</c> 里
    /// <c>LABEL_73</c> 是「<b>取下一行接着扫</b>」（它做的是 <c>v18 = obj+3560; ++v19;</c> 然后
    /// <c>while (v19 &lt; 行数)</c> 继续循环），<c>LABEL_31</c> 才是「本行<b>候选</b>」——
    /// 候选之后还要掷一次点：<c>if (rand % 100 &lt; TransitionRate) { obj+3756 = DelayTime; return row; }</c>
    /// 才算真的选中并整体返回；掷不中则<strong>照样落到 LABEL_73 继续扫下一行</strong>。
    /// ⇒ 每个 case 的「跳到 LABEL_73」= 不候选、「跳到 LABEL_31」= 候选。第一版把 73 当成「接受转移」，
    /// 于是 0/1/2/6 四支的极性<strong>全反</strong>。</para>
    /// <para>★ 反证就在部署件第一行：<c>"General -&gt; Go"</c> 是 type 0 / rate 100 /
    /// Delay 1000 —— 按订正后的读法它是「<b>没有合法目标</b>时才候选，rate 100 ⇒ 必候选」，
    /// 正好是「闲逛」；按第一版的读法会变成「<b>一有目标就去逛</b>」，那是说不通的。
    /// 另外 <c>sub_1403D0150</c> 全文<strong>只读不写</strong> <c>obj+3560</c>（只在
    /// <c>LABEL_73</c> 拿它当行索引），真正写 <c>3560</c> 的是调用方
    /// <c>sub_1403CEEF0:118</c> 的 <c>p_obj[890] = *(DWORD*)(row+8)</c>，
    /// 且条件是元素执行器 <c>sub_1403D0EA0</c> 返回非 0 —— 见 <see cref="StateWritesAfterExecutor"/>。</para>
    /// </summary>
    private static AutomataVerdict Evaluate(MonsterAiAutomataRow row, int targetIndex, int distanceToTarget,
        int attackRange, in AutomataBlood blood, int targetMetric, AutomataSenses? senses)
    {
        // 伪码里所有「目标号合法」的判据都是 `*(DWORD*)(obj+784) <= 0x658F`（≤ 25999）。
        // 本仓用 -1 表示「无目标」（TrySet("TargetNumber", -1)），-1 当无符号读是 0xFFFFFFFF ⇒ 不合法 ⇒ 候选。
        bool targetValid = targetIndex >= 0 && targetIndex <= 25999;
        return row.TransitionType switch
        {
            // 0：`if (目标合法) goto LABEL_73; goto LABEL_31;` ⇒ <b>没有</b>合法目标才候选。
            0 => targetValid ? AutomataVerdict.Skip : AutomataVerdict.Accept,
            // 1：目标合法且 `sub_1404A8AD0(自己,目标) <= obj+982{AttackRange}` 才候选；
            //    目标不合法 ⇒ 直接 LABEL_73（连掷点都不掷）。⇒ 「够得着」是这一支的条件。
            1 => targetValid && distanceToTarget <= attackRange
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 2：目标合法且距离 `>= AttackRange` 才候选 ⇒ 「打不着」是这一支的条件。
            //    ★ 与第一版正好相反：1/2 两支的 <=/>= 与方向都被这次订正换了过来。
            2 => targetValid && distanceToTarget >= attackRange
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 4：`if ((float)row.TransitionValue >= obj+252{Life}) goto LABEL_31;` ⇒ 阈值压过当前血量才候选。
            //    三个血量偏移都在本仓属性表里（Life 252 F32 / MaxLife 256 F32 / AddLife 360 I32）——
            //    ★ 第一版注释写「本仓属性表里没有」是错的，登记时未核表。
            4 => (float)row.TransitionValue >= blood.Life
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 5：`((obj+360{AddLife} + obj+256{MaxLife}) * value / 100.0f) >= obj+252{Life}` 才候选。
            //    除数 dword_14083F9BC 按 100.0f 取（同一常量在伪码里全部出现在「/100」的百分数位置）。
            5 => (blood.AddLife + blood.MaxLife) * row.TransitionValue / 100.0f >= blood.Life
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 6：原式就是 `goto LABEL_31` ⇒ <b>恒候选</b>（第一版当成「恒不转」，也是极性读反的连带错）。
            6 => AutomataVerdict.Accept,
            // 3 不在 switch 里 ⇒ 落 default：原版打
            // "[MonsterAIAutomataInfo][RunAutomataInfo][Unk] Index:%d" 之后 goto LABEL_73 ⇒ 不候选、继续扫。
            // ⇒ 这里给 Unproven 反而不对，它是**已证的「不候选」**：用 Skip，并单独计数。
            3 => AutomataVerdict.Skip,
            // 7：`slot = 按 obj+784 在 20 槽观察表里找；v30 = 槽度量，找不到 = -1；
            //     if (v30 < value) goto LABEL_73;` ⇒ 度量 >= 阈值才候选，随后**本 case 自己**掷一次率
            //     （sub_1404B46A0 的 `v31 % 100 < TransitionRate`）—— 与通用候选支同形，故仍走本类的普通掷率。
            // 8：同查槽；`if (v33 <= value) goto LABEL_31;` ⇒ 度量 <= 阈值即候选（找不到 ⇒ -1 <= value ⇒ 候选）。
            // ★ 度量的生产者已定案（2026-10-31）：播种 = 视口加边写 1000；累加 = 效果脚本返回值/10（部分 /40），
            //   见 sub_1404B5420 / sub_1404862E0 / Lua SkillGreaterDefense（返回 value,count）。
            //   本仓无效果引擎 ⇒ 只会停在上限 1000；这一点在总账里单列，不冒充已累加。
            7 => targetValid && targetMetric >= row.TransitionValue
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            8 => targetValid && targetMetric <= row.TransitionValue
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 0xC：`if ((int)sub_1403D5E30(obj, value) < 0 || ... >= 26000) goto LABEL_73;`
            //   sub_1403D5E30 的实际语义（伪码逐行）：扫全场对象，挑
            //     `+24==3`（在局内）∧ `+128==2`（怪）∧ `+130`（存活）∧ `+540==2`（AI 就绪态）
            //     ∧ 非自己 ∧ 同图（`+358`）∧ `sub_1404A8AD0 < 6` ∧ 自身类号不在 524..528
            //   且 `value > Life*100/(AddLife+MaxLife)`（血量百分比低于阈值）的最低血量者；
            //   返回对象号（无则 -1）⇒ 判据 = **有受伤的同伴怪**。它同时是元素 51（Group/Help 治疗）
            //   的选目标函数（sub_1403D0EA0 case 51），两条消费面都把「伤员」当条件。
            12 => HasWoundedAlly(senses, row.TransitionValue)
                ? AutomataVerdict.Accept : AutomataVerdict.Skip,
            // 0xA/0xB 依赖原版运行期群组实例表 unk_149F30F50（50 组 × 100 行 × 72B，
            // 装载器 sub_1403D2370 只写静态列，实例槽 +64 由 AddGroupInstance 在刷怪时回填）。
            // 本仓没有这张运行期表的写者；且部署件 210 行里**没有**这两型（实测只有 0/1/2/4/5/6/7/12）
            // ⇒ 不拿「同 GroupNumber 的怪」自造成员关系，继续记 Unproven。
            _ => AutomataVerdict.Unproven,
        };
    }

    /// <summary>
    /// 型 0xC 的候选条件 —— 一手 <c>sub_1403D5E30</c>（调用点 <c>sub_1403D0150</c> case 0xC）。
    /// <para>自身类号 524..528 不参战：`(unsigned __int16)(*(_WORD *)(a1 + 180) - 524) &gt; 4u` 才继续。</para>
    /// <para>候选怪的 <c>+540 == 2</c> 是原版的「AI 就绪态」：刷出时 <c>gObjSetMonster</c> 写 1，
    /// 再生循环 <c>sub_1403EF9A0</c> 在 2000ms 后写 2 —— 本仓在 <see cref="MonsterWorld"/> 的
    /// <c>Tick</c> 里补了同一条 settle。</para>
    /// </summary>
    private static bool HasWoundedAlly(AutomataSenses? senses, int threshold)
    {
        if (senses is null) { return false; }
        if ((ushort)(senses.SelfClass - 524) <= 4) { return false; }
        IReadOnlyList<AutomataAlly>? allies = senses.Allies;
        if (allies is null) { return false; }
        for (int i = 0; i < allies.Count; i++)
        {
            AutomataAlly ally = allies[i];
            if (ally.Index == senses.SelfIndex || !ally.Alive || ally.Map != senses.SelfMap
                || ally.State != 2) { continue; }
            if (MonsterWorld.Distance(senses.SelfX, senses.SelfY, ally.X, ally.Y) >= 6) { continue; }
            float percent = ally.Life * 100f / (ally.AddLife + ally.MaxLife);
            if (threshold > percent) { return true; }
        }
        return false;
    }
}

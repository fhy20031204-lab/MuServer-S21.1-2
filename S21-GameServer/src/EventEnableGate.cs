namespace MuServer.GameServer;

/// <summary>
/// ★ 被 <c>GameServerInfo - Event.dat</c> 的运行期开关直接门控的活动域。
/// 名单不是本仓自造的：一手 = <c>0x1403D8CE0</c>（444 行一键清零）里那八段
/// 「读某个 Event 槽 ⇒ 决定这个域是 <c>SetState BLANK</c> 还是真的清场」。
/// </summary>
internal enum EventEnableFamily
{
    /// <summary><c>BloodCastleEvent</c> —— 八槽循环（<c>for j in 0..8</c>，步长 213 dword）。</summary>
    BloodCastle,
    /// <summary><c>CastleDeepEvent</c> —— 单槽。</summary>
    CastleDeep,
    /// <summary><c>ChaosCastleSurvivalEvent</c> —— 判据还带一个未建模的第二项（见 <see cref="EventEnableRule.NeedsUnmodeledTerm"/>）。</summary>
    ChaosCastleSurvival,
    /// <summary><c>DevilSquareEvent</c> —— 七槽循环（<c>for n in 0..7</c>，步长 230 dword）。</summary>
    DevilSquare,
    /// <summary><c>TormentedSquareSwitch</c> —— 判据第二项未建模。</summary>
    TormentedSquare,
    /// <summary><c>DoubleGoerEvent</c>（分身/ Doppelganger 重制版）。</summary>
    DoubleGoer,
    /// <summary><c>TormentedSquareBattleSwitch</c>。</summary>
    TormentedSquareBattle,
    /// <summary><c>BossBattleEventSwitch</c> —— ★ 部署件里唯一真的有值（=1）的那一族。</summary>
    BossBattle,
}

/// <summary>门控三态。<b>第三态存在</b>是因为有两族的判据第二项落在没解析的全局上 ⇒ 不能拿猜测当放行。</summary>
internal enum EventEnableVerdict
{
    /// <summary>开 ⇒ 原生会跑该域自己的清场/初始化 routine，并把状态位置 1。</summary>
    Enabled,
    /// <summary>关 ⇒ 原生把该域状态位写 0 并打 <c>"[X] SetState BLANK"</c>。</summary>
    Disabled,
    /// <summary>读得到值但判据没读全 ⇒ <b>不裁决</b>，由调用方保持既有行为并记账。</summary>
    Unresolved,
}

/// <summary>
/// 一条门控规则 = 键名 + 槽号 + 判定形状 + 伪码出处。
/// </summary>
/// <param name="ExactOne">
/// <b>false</b> ⇒ 原生写的是 <c>if (dword_XXXX)</c>（非零即开）；
/// <b>true</b> ⇒ 原生写的是 <c>if (dword_XXXX == 1)</c>（只认 1）。
/// <para>★ 这个区别不是风格问题，是<b>可观测行为</b>：值 2 在 <c>BossBattleEventSwitch</c> 上算开、
/// 在 <c>DoubleGoerEvent</c> 上算关。把两种形状并成「非零」就是伪造。</para>
/// </param>
/// <param name="NeedsUnmodeledTerm">
/// 判据还要求第二个条件，而那个条件读的是<b>本仓尚未解析</b>的全局
/// （血堡幸存要 <c>dword_1444D42A8 == 1</c> 或某模式 <c>== 2</c>；
/// 苦痛广场要 <c>dword_1444D42B8 == 1</c>）⇒ 置 <c>true</c> 时本规则只能给 <see cref="EventEnableVerdict.Unresolved"/>。
/// </param>
internal readonly record struct EventEnableRule(
    EventEnableFamily Family, string Key, int Slot, bool ExactOne, bool NeedsUnmodeledTerm, string Evidence);

/// <summary>一次裁决的结果： verdict 之外还带原始读值与出处，便于台架断言「是这个键、这个值决定的」。</summary>
internal readonly record struct EventEnableResult(
    EventEnableVerdict Verdict, int RawValue, EventEnableRule? Rule, string Why);

/// <summary>
/// ★ <c>EventInfoTable</c> 的第一个<b>生产</b>消费者：把 <c>0x1403D8CE0</c> 里「八族各读自己那一个
/// Event.dat 槽来决定要不要清零」这件事抽成可复用的判据表，并挂到
/// <see cref="EventActivityController.Tick"/> 的阶段机上。
///
/// <para><b>一手判据（逐条抄自伪码，未加工）</b>：</para>
/// <code>
/// 0x1403D8CE0 L71   if ( dword_1444D4CB4 )                        // BloodCastleEvent            槽 15857
/// 0x1403D8CE0 L82   if ( dword_1444D4CD0 )                        // CastleDeepEvent             槽 15864
/// 0x1403D8CE0 L93   if ( dword_1444D4D6C && (n2_0==2 || dword_1444D42A8==1) )  // ChaosCastleSurvivalEvent 槽 15903
/// 0x1403D8CE0 L128  if ( dword_1444D4DA0 )                        // DevilSquareEvent            槽 15916
/// 0x1403D8CE0 L254  if ( dword_1444D4E08 == 1 && dword_1444D42B8 == 1 )        // TormentedSquareSwitch 槽 15942
/// 0x1403D8CE0 L256  if ( dword_1444D4DA8 == 1 )                   // DoubleGoerEvent             槽 15918
/// 0x1403D8CE0 L288  if ( dword_1444D4E00 == 1 )                   // TormentedSquareBattleSwitch 槽 15940
/// 0x1403D8CE0 L290  if ( dword_1444D4E14 )                        // BossBattleEventSwitch       槽 15945
/// </code>
/// <para>每段的 <c>else</c> 支都是「状态位写 0 + 打 <c>SetState BLANK</c> 日志」，
/// 开的那支是「状态位写 1 + 调该域自己的 routine」（血堡 <c>sub_1402D0610</c> 走八槽、
/// 恶魔广场 <c>sub_14033C450</c> 走七槽、BossBattle <c>sub_1401B2BA0</c>）。
/// ⇒ 「关 ⇒ BLANK」是<strong>直证</strong>，不是本仓的推断。</para>
///
/// <para><b>同一形状的第二处直证</b>（入口拒绝腿，同一个全局）：
/// <c>0x1402D35C0</c> L41 <c>if ( !dword_1444D4CB4 && dword_1444D42C0 == 1 )</c>、
/// <c>0x14033D5D0</c> L42（血堡/恶魔广场同形）、<c>0x140341200</c> L83（DoubleGoer）、
/// <c>0x140240510</c> L71（ImperialGuardian）、<c>0x14029C8E0</c> L21（Labyrinth）
/// ⇒ 入口腿是「<b>开关关</b> 且 另一个未解析全局 == 1 ⇒ 拒」，与清零腿共用同一个键。
/// 本仓据此把「开关关」单列成一个拒绝原因（<see cref="EventEntryReject.SwitchOff"/>），
/// 但<strong>不</strong>替那个未解析全局赋值 ⇒ 入口腿仍只按「阶段」拦，见 <see cref="EventActivityController"/>。</para>
///
/// <para><b>部署件现值</b>（<c>Data\GameServerInfo - Event.dat</c>，sha256 见 <see cref="EventInfoTable"/> 类注）：
/// 八键里只有 <c>BossBattleEventSwitch = 1</c> 写在文件里；其余七族在该件里<strong>没有键</strong>
/// ⇒ 取装载器第三参 <b>0</b> ⇒ 判 <see cref="EventEnableVerdict.Disabled"/>。
/// ⇒ 挂上这道门之后，血堡活动控制器在<strong>不接任何配置改动</strong>的部署件上恒为
/// <see cref="EventPhase.Blank"/> —— 这正是原生行为，也让 Event.dat 第一次真的决定玩法。</para>
/// </summary>
internal static class EventEnableGate
{
    /// <summary>八族规则，顺序 = <c>0x1403D8CE0</c> 里的出现次序（不是槽号序）。</summary>
    private static readonly EventEnableRule[] Rules =
    [
        new(EventEnableFamily.BloodCastle, "BloodCastleEvent", 15857,
            ExactOne: false, NeedsUnmodeledTerm: false, "0x1403D8CE0 L71"),
        new(EventEnableFamily.CastleDeep, "CastleDeepEvent", 15864,
            ExactOne: false, NeedsUnmodeledTerm: false, "0x1403D8CE0 L82"),
        new(EventEnableFamily.ChaosCastleSurvival, "ChaosCastleSurvivalEvent", 15903,
            ExactOne: false, NeedsUnmodeledTerm: true, "0x1403D8CE0 L93（第二项 dword_1444D42A8/模式==2 未建模）"),
        new(EventEnableFamily.DevilSquare, "DevilSquareEvent", 15916,
            ExactOne: false, NeedsUnmodeledTerm: false, "0x1403D8CE0 L128"),
        new(EventEnableFamily.TormentedSquare, "TormentedSquareSwitch", 15942,
            ExactOne: true, NeedsUnmodeledTerm: true, "0x1403D8CE0 L254（第二项 dword_1444D42B8 未建模）"),
        new(EventEnableFamily.DoubleGoer, "DoubleGoerEvent", 15918,
            ExactOne: true, NeedsUnmodeledTerm: false, "0x1403D8CE0 L256"),
        new(EventEnableFamily.TormentedSquareBattle, "TormentedSquareBattleSwitch", 15940,
            ExactOne: true, NeedsUnmodeledTerm: false, "0x1403D8CE0 L288"),
        new(EventEnableFamily.BossBattle, "BossBattleEventSwitch", 15945,
            ExactOne: false, NeedsUnmodeledTerm: false, "0x1403D8CE0 L290"),
    ];

    /// <summary>全部规则（台架按条核槽号/键名/判定形状，不允许名单缩水）。</summary>
    internal static IReadOnlyList<EventEnableRule> All => Rules;

    /// <summary>判据没读全就被求值的次数（生产可观测：说明那一族仍不能裁决，不是「裁决成开」）。</summary>
    internal static int UnresolvedEvaluations;

    /// <summary>
    /// 清账（只给台架用）。之所以要显式清：静态计数跨用例累积，
    /// 不断言「恰好 N 次」的门数就成了假绿。
    /// </summary>
    internal static void ResetCountersForTest() => UnresolvedEvaluations = 0;

    /// <summary>按族取规则；不在名单内 ⇒ false（本枚举八个值全在名单内，越界只可能来自强转）。</summary>
    internal static bool TryRule(EventEnableFamily family, out EventEnableRule rule)
    {
        foreach (EventEnableRule candidate in Rules)
        {
            if (candidate.Family == family)
            {
                rule = candidate;
                return true;
            }
        }

        rule = default;
        return false;
    }

    /// <summary>按族名解析（ini 用字符串写族名，大小写不敏感；认不出 ⇒ false，不猜默认族）。</summary>
    internal static bool TryParseFamily(string raw, out EventEnableFamily family)
    {
        foreach (EventEnableRule rule in Rules)
        {
            if (string.Equals(rule.Family.ToString(), raw, StringComparison.OrdinalIgnoreCase))
            {
                family = rule.Family;
                return true;
            }
        }

        family = default;
        return false;
    }

    /// <summary>用当前安装的表求值（生产入口）。</summary>
    internal static EventEnableResult Evaluate(EventEnableFamily family)
        => Evaluate(family, EventInfoTable.Current);

    /// <summary>
    /// 求一个族的门控状态。<b>只读传入的表</b>，不碰静态 <see cref="EventInfoTable.Current"/>
    /// ⇒ 台架可以喂任意构造的表，把「键名/槽号/形状」三者都钉在同一个用例上。
    /// </summary>
    internal static EventEnableResult Evaluate(EventEnableFamily family, EventInfoTable table)
    {
        if (!TryRule(family, out EventEnableRule rule))
        {
            return new EventEnableResult(EventEnableVerdict.Unresolved, 0, null,
                $"{family} 不在 {nameof(EventEnableGate)} 的判据名单里 ⇒ 不裁决");
        }

        int value = table.Get(rule.Slot);
        if (rule.NeedsUnmodeledTerm)
        {
            UnresolvedEvaluations++;
            return new EventEnableResult(EventEnableVerdict.Unresolved, value, rule,
                $"{rule.Key}={value}（{rule.Evidence}）但判据第二项未建模 ⇒ 不裁决（不拿猜测当放行，也不当拦）");
        }

        // 形状照抄伪码：== 1 只认 1；裸 if 非零即真（负数也算真 —— 装载器不吃八进制，值域含负）。
        bool on = rule.ExactOne ? value == 1 : value != 0;
        return new EventEnableResult(
            on ? EventEnableVerdict.Enabled : EventEnableVerdict.Disabled,
            value, rule,
            $"{rule.Key}={value}（槽 {rule.Slot} · {rule.Evidence}）⇒ 原生形状「{(rule.ExactOne ? "== 1" : "非零")}」⇒ {(on ? "开" : "关（SetState BLANK）")}");
    }
}

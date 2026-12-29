namespace MuServer.GameServer;

/// <summary>一次怪物施法决议要用的三张表拼起来的那一组数（全从表里读，不写死）。</summary>
/// <param name="PairSlot">MonsterSkill 行里这对 (Type,Unit) 的下标（原版按行内顺序计数）。</param>
/// <param name="UnitIndex"><c>MonsterSkillUnit</c> 槽号。</param>
/// <param name="ElementIndex"><c>MonsterSkillElement</c> 槽号（unit 的第 0 号元素槽）。</param>
/// <param name="SkillType">行里那对 (Type,Unit) 的 Type —— 原版 <c>sub_1403DFBB0</c> 的第 3 实参就是它，
/// 现网可见值是 2（<c>sub_1403D0EA0</c> 的 element type 23 支调 <c>sub_1403DFBB0(idx, target, 2, -1, 0)</c>）。</param>
/// <param name="TargetType">unit 的目标口径原值（部署件里全是 1）。本仓一律打「当前目标」，
/// 因为 AI 在这一拍手里只有这一个对象；各取值的语义仍未从伪码拆出 ⇒ 原样带出供后续比对，不当筛子用。</param>
/// <param name="ScopeValue">unit 的作用距离（配 <paramref name="scopeType"/> 用）。</param>
/// <param name="DelayMs">这对技能的冷却（unit 的 Delay，单位毫秒；原版按 <c>GetTickCount</c> 差计）。</param>
/// <param name="SuccessRate">element 的命中率（0..100）。</param>
internal readonly record struct MonsterCastPlan(int PairSlot, int UnitIndex, int ElementIndex, int SkillType,
    int TargetType, int ScopeType, int ScopeValue, int DelayMs, int SuccessRate);

/// <summary>
/// ★ G-09「放技」—— 把 <c>MonsterSkill → MonsterSkillUnit → MonsterSkillElement</c> 这三张
/// <b>装载了却零消费者</b>的表接进 AI 决策。
///
/// <para>原生这条链是 <c>sub_1403D0EA0</c>（行为执行）的 <b>element type 23</b> 支：
/// <c>sub_1403DFBB0(怪物号, 目标号, 2, -1, 0)</c>，而 <c>sub_1403DFBB0</c> 自己带一条
/// <c>"[UseMonsterSkill] Value Unk:%d"</c> 的 default 日志 ⇒ 技能号不在表里时原版也是记账不复用。
/// 三张表的装载器分别是 <c>sub_1403DF500</c>(MonsterSkill，上界 1999) /
/// <c>sub_1403E0340</c>? 与 <c>sub_1403DC620</c>(Element，上界 199) —— 列序、上界和 <c>*</c> 语义
/// 已在 <see cref="MonsterSkillTables"/> 头部钉死，本类只消费，不再重述。</para>
///
/// <para><b>刻意不做的事</b>：怪物施法的<b>客户端帧族没有取证</b>（<c>MonsterProtocol</c> 里只有普攻的
/// <c>BuildAction</c>/<c>BuildBasicDamage</c>）。⇒ 本类只产出「要不要放、放哪一支、打谁、冷却多久」
/// 这条<b>决策</b>，落地伤害沿用已证的怪→玩家落血路；<b>不自造一条魔法攻击帧</b>。
/// 帧族登记为 G-09 余支。</para>
/// </summary>
internal sealed class MonsterSkillCasting
{
    private readonly MonsterDataPlane? _plane;
    private readonly Random _random;

    /// <summary>逐怪物实例的冷却账（键 = 对象号，值 = pair 下标 → 下次可用毫秒）。</summary>
    private readonly Dictionary<int, Dictionary<int, long>> _readyAtMs = new();

    /// <summary>本拍真的放出去的次数（自测/台架观察面）。</summary>
    public long CastsOffered { get; private set; }

    /// <summary>被冷却挡住的次数。</summary>
    public long CastsBlockedByDelay { get; private set; }

    /// <summary>命中判定没过（element SuccessRate）的次数。</summary>
    public long CastsBlockedBySuccessRate { get; private set; }

    /// <summary>该怪在 MonsterSkill 表里根本没有行的次数（= 真·不会放技能的怪）。</summary>
    public long MonstersWithoutSkillRow { get; private set; }

    public MonsterSkillCasting(MonsterDataPlane? plane, Random? random = null)
    {
        _plane = plane;
        _random = random ?? Random.Shared;
    }

    /// <summary>MonsterSkill 表是否接线（未接线 ⇒ 决策恒不成立，AI 退回纯近战，行为与接这刀之前一致）。</summary>
    public bool HasData => _plane?.Skill is not null;

    /// <summary>
    /// 选一支现在能放的技能。<b>按行内顺序取第一个可用的对</b>（原版按 unit 槽顺序扫），
    /// 冷却未到或命中判定失败都继续扫下一对 ⇒ 一只怪可以有多支备选。
    /// <para>★ 时间轴只有一个来源 = 调用方传进来的 <paramref name="nowMs"/>（与
    /// <see cref="MonsterWorld.Tick"/> 同一条）。本类内部<b>绝不</b>自读 <c>Environment.TickCount64</c>，
    /// 否则冷却会跑在第二条尺上，再生/换图时差出几十秒。</para>
    /// </summary>
    /// <param name="monsterIndex">怪物对象号（冷却按它记）。</param>
    /// <param name="monsterClass">怪物种类号 = MonsterSkill 的主键。</param>
    /// <param name="distanceToTarget">与选定目标的格距（<c>MonsterWorld.Distance</c> 口径）。</param>
    /// <param name="nowMs">单调毫秒。</param>
    public bool TrySelectCast(int monsterIndex, int monsterClass, int distanceToTarget, long nowMs,
        out MonsterCastPlan plan)
    {
        plan = default;
        if (_plane?.Skill is not { } skillTable) { return false; }
        if (!skillTable.TryGet(monsterClass, out MonsterSkillRow row))
        {
            MonstersWithoutSkillRow++;
            return false;
        }

        // Types 与 Units 是同长并行数组；`*` 在装载器里落成 -1 ⇒ 跳过。
        int pairs = Math.Min(row.Types.Count, row.Units.Count);
        _readyAtMs.TryGetValue(monsterIndex, out Dictionary<int, long>? cooldowns);

        for (int slot = 0; slot < pairs; slot++)
        {
            int unitIndex = row.Units[slot];
            if (unitIndex < 0) { continue; }
            if (cooldowns is not null && cooldowns.TryGetValue(slot, out long ready) && nowMs < ready)
            {
                CastsBlockedByDelay++;
                continue;
            }
            if (_plane.SkillUnit is not { } unitTable || !unitTable.TryGet(unitIndex, out MonsterSkillUnitRow unit))
            {
                // 引用没解析成行 = 厂商表里指向空槽；原版同样不用这一对（不致命）。
                continue;
            }
            if (unit.ElementSlots.Count == 0 || unit.ElementSlots[0] < 0) { continue; }
            if (_plane.SkillElement is not { } elementTable
                || !elementTable.TryGet(unit.ElementSlots[0], out MonsterSkillElementRow element))
            {
                continue;
            }

            // ★ 目标口径：部署件里**每一支** unit 的 TargetType 都是 1（`*` 落成 -1），
            //   而 AI 在这一拍手里只有「当前目标」这一个对象 ⇒ 本仓按当前目标放，
            //   并把 TargetType 原样带进 MonsterCastPlan 供后续取证比对。
            //   ⚠ TargetType 各取值的语义（1 vs 别的）尚未从伪码拆出来，登记在总账 G-09 余支；
            //   这里不拿「不认识」当「不能用」，否则整张表又是零消费。
            // 作用距离：ScopeValue>0 时按格距封顶。
            // ★ 装载器把表里的 `*` 落成 <b>-1</b>（不是 0）⇒ 判「未建模的角度型作用域」只能用 >0，
            //   写成 !=0 会把部署件里几乎每一支（ScopeAngle 全是 `*`）都挡掉，等于这张表还是零消费。
            if (unit.ScopeAngle > 0) { continue; }
            // ★ ScopeValue<=0 的支<b>不放</b>：表里这一列给 0 的是「没有射程概念」的那类（自增益/光环型，
            //   如部署件里 unit 4 "Very" = TargetType 1 · ScopeValue 0 · ESlot 17,23），
            //   而本仓这一拍只会「朝当前目标放」⇒ 拿 0 当「无限射程」会让一只怪隔着全图给自己加 buff。
            //   自增益那一类需要的是「套在自己身上的效果」，属 G-08 效果倍率 + 本仓未证的 element 语义，
            //   在这里登记为余支，而不是提前把它当攻击放出去。
            if (unit.ScopeValue <= 0) { continue; }
            if (distanceToTarget > unit.ScopeValue) { continue; }

            // 命中判定：element 的 SuccessRate 是 0..100；0 ⇒ 从不放（表里真有这种占位行）。
            int rate = Math.Clamp(element.SuccessRate, 0, 100);
            if (rate <= 0) { CastsBlockedBySuccessRate++; continue; }
            if (rate < 100 && _random.Next(100) >= rate)
            {
                CastsBlockedBySuccessRate++;
                // 掷空也要进冷却：否则同一拍反复掷同一支，把成功率的语义掷成「直到命中为止」。
                SetCooldown(monsterIndex, slot, unit.Delay, nowMs, ref cooldowns);
                continue;
            }

            SetCooldown(monsterIndex, slot, unit.Delay, nowMs, ref cooldowns);
            CastsOffered++;
            plan = new MonsterCastPlan(slot, unitIndex, unit.ElementSlots[0], row.Types[slot],
                unit.TargetType, unit.ScopeType, unit.ScopeValue, unit.Delay, rate);
            return true;
        }

        return false;
    }

    private void SetCooldown(int monsterIndex, int slot, int delayMs, long nowMs,
        ref Dictionary<int, long>? cooldowns)
    {
        // Delay<=0 ⇒ 不设冷却（表里真有 0，不能擅自夹成 1ms，那是把厂商的「无冷却」改成「有冷却」）。
        if (delayMs <= 0) { return; }
        if (cooldowns is null)
        {
            if (!_readyAtMs.TryGetValue(monsterIndex, out cooldowns))
            {
                cooldowns = _readyAtMs[monsterIndex] = new Dictionary<int, long>();
            }
        }

        cooldowns[slot] = nowMs + delayMs;
    }

    /// <summary>
    /// 清掉一只怪的冷却账 —— 死亡再生/换图/清场时必须清，
    /// 对象槽是复用的，不清会让新怪继承旧怪的冷却。
    /// </summary>
    public void Forget(int monsterIndex) => _readyAtMs.Remove(monsterIndex);

    public void ForgetAll() => _readyAtMs.Clear();
}

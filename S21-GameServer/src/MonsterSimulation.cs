namespace MuServer.GameServer;

internal sealed record MonsterPlayer(int Index, object Identity, int Map, int X, int Y, int Class,
    bool Alive, PveStats Stats, bool InSafeZone = false, CharacterAttributes? CharacterIdentity = null);
internal sealed record MonsterContribution(MonsterPlayer Player, long Damage, long LastHitMs);
internal sealed record MonsterView(int Index, int Generation, int Map, int X, int Y, int State, bool Live, byte[] Appearance);
internal abstract record MonsterEvent(int Index, int Generation);
internal sealed record MonsterMoved(int Index, int Generation, int Map, int X, int Y) : MonsterEvent(Index, Generation);

/// <summary>
/// ★ G-09「放技」：怪物按 <c>MonsterSkill → Unit → Element</c> 三表决议后放出的技能。
/// <para>原生这条是 <c>sub_1403D0EA0</c> 的 element type 23 支 ⇒ <c>sub_1403DFBB0(idx, target, type, -1, 0)</c>。
/// 伤害落地沿用<b>已证的</b>怪→玩家落血路（<see cref="MonsterAttack"/> 那条），因为<b>怪物施法的客户端
/// 帧族尚未取证</b> ⇒ 不自造魔法攻击帧，这一点在总账 G-09 余支里登记。</para>
/// </summary>
internal sealed record MonsterSkillCast(int Index, int Generation, MonsterPlayer Target, PveStats Stats,
    int SkillType, int UnitIndex, int ElementIndex) : MonsterEvent(Index, Generation);
internal sealed record MonsterAttack(int Index, int Generation, MonsterPlayer Target, PveStats Stats) : MonsterEvent(Index, Generation);
internal sealed record MonsterKilled(int Index, int Generation, int Map, int X, int Y, int Class,
    MonsterDefinition Definition, IReadOnlyList<MonsterContribution> Contributions,
    MonsterPlayer? Killer = null) : MonsterEvent(Index, Generation);
internal readonly record struct MonsterHit(bool Applied, int Damage, bool Killed, int Life = 0);

internal sealed partial class MonsterWorld
{
    private readonly Queue<MonsterEvent> _events = new();
    internal long UnsupportedAiElements { get; private set; }
    internal MovePathTable? AiMovePaths { get; set; }

    public PveStats? CombatStats(int index, int generation)
    {
        lock (_sync)
        {
            Resident? resident = _residents.FirstOrDefault(r => r.Entity?.Index == index && r.Generation == generation);
            return !_disposed && resident?.Entity is { } entity && resident.DeathAt is null
                ? PveStats.Capture(entity) : null;
        }
    }

    /// <summary>怪物/NPC 槽号 → 当前代别（统一视口的成员登记与攻击校验共用这一份权威）。</summary>
    public bool TryGetGeneration(int index, out int generation)
    {
        lock (_sync)
        {
            Resident? resident = _residents.FirstOrDefault(r => r.Entity?.Index == index);
            generation = resident?.Generation ?? 0;
            return resident is not null && !_disposed;
        }
    }

    public IReadOnlyList<MonsterView> CaptureViews()
    {
        lock (_sync)
        {
            return _residents.Where(r => r.Entity is not null).Select(r =>
            {
                GameObject entity = r.Entity!;
                return new MonsterView(entity.Index, r.Generation, Read(entity, "Map"), Read(entity, "X"),
                    Read(entity, "Y"), Read(entity, "State"), Read(entity, "Live") != 0,
                    MonsterProtocol.BuildAppearance(entity));
            }).ToArray();
        }
    }

    public IReadOnlyList<MonsterEvent> DrainEvents()
    {
        lock (_sync) { var result = _events.ToArray(); _events.Clear(); return result; }
    }

    /// <summary>
    /// 玩家→怪物伤害落地。普通攻击传 <paramref name="checkRange"/>=true（近战/弓弩射程门）；
    /// 技能已过自身的 HitJudge/射程门 ⇒ 传 false 只保留地形/存活/代别门。
    /// </summary>
    public MonsterHit TryHit(int index, int generation, MonsterPlayer attacker, int damage, long nowMs,
        bool checkRange = true)
    {
        lock (_sync)
        {
            Resident? resident = _residents.FirstOrDefault(r => r.Entity?.Index == index);
            if (_disposed || resident?.Entity is not { } entity || resident.Generation != generation
                || resident.DeathAt is not null || resident.Spawn.ObjectType != GameObject.ObjectTypeMonster
                || !attacker.Alive || attacker.InSafeZone || attacker.Map != Read(entity, "Map")) { return default; }
            if (checkRange)
            {
                // Same class gate as native CG attack entry sub_1402CACE0.
                int range = attacker.Class == 2 ? 6 : attacker.Class == 10 ? 8 : 3;
                if (Distance(attacker.X, attacker.Y, Read(entity, "X"), Read(entity, "Y")) > range) { return default; }
            }
            if (damage <= 0) { return default; }
            int applied = Math.Min(damage, Read(entity, "Life"));
            if (applied <= 0) { return default; }
            if (resident.Contributions.TryGetValue(attacker.Identity, out MonsterContribution? old))
            { resident.Contributions[attacker.Identity] = old with { Damage = old.Damage + applied, LastHitMs = nowMs, Player = attacker }; }
            else if (resident.Contributions.Count < 40)
            { resident.Contributions.Add(attacker.Identity, new(attacker, applied, nowMs)); }
            entity.TrySet("Life", Math.Max(0, Read(entity, "Life") - applied));
            entity.TrySet("LastAttackerID", attacker.Index);
            resident.TargetIndex = attacker.Index;
            bool killed = Read(entity, "Life") <= 0;
            if (killed)
            {
                MarkDead(resident, nowMs);
                _events.Enqueue(new MonsterKilled(index, generation, Read(entity, "Map"), Read(entity, "X"),
                    Read(entity, "Y"), Read(entity, "Class"), resident.Definition,
                    resident.Contributions.Values.OrderByDescending(c => c.Damage).ToArray(), attacker));
            }
            return new(true, applied, killed, Read(entity, "Life"));
        }
    }

    /// <summary>普通近战 AI；玩家快照在对象锁外取得，网络/玩家写入在事件出队后执行。</summary>
    public void TickAi(long nowMs, IReadOnlyList<MonsterPlayer> players)
    {
        lock (_sync)
        {
            if (_disposed) { return; }
            // 型 0xC（sub_1403D5E30）要扫「全场怪物」找伤员 ⇒ 一拍只建一次快照。
            IReadOnlyList<AutomataAlly>? allies = Ai is { HasData: true } ? CaptureAiAllies() : null;
            foreach (Resident resident in _residents)
            {
                GameObject? entity = resident.Entity;
                if (entity is null || resident.DeathAt is not null || resident.Spawn.ObjectType != GameObject.ObjectTypeMonster)
                { continue; }
                int x = Read(entity, "X"), y = Read(entity, "Y"), map = Read(entity, "Map");
                int viewRange = Read(entity, "ViewRange"), attackRange = Read(entity, "AttackRange");
                MonsterPlayer? target = players.Where(p => p.Alive && !p.InSafeZone && p.Map == map
                    && Distance(x, y, p.X, p.Y) < viewRange)
                    .OrderBy(p => p.Index == resident.TargetIndex ? 0 : 1)
                    .ThenBy(p => Distance(x, y, p.X, p.Y)).FirstOrDefault();
                resident.TargetIndex = target?.Index ?? -1;
                entity.TrySet("TargetNumber", resident.TargetIndex);

                MonsterAiElementRow? aiElement = null;
                MonsterAiAutomataRow? actionRow = null;
                bool useLegacyAction = false;
                // ★ G-09：状态机推进一拍。距离用与近战同一把尺（Manhattan-ish 的格距整数），
                //   目标号 = obj+784，AttackRange = obj+982 —— 三个量都和伪码里同名偏移对得上。
                //   型 4/5 还要三个血量量：obj+252{Life}/+256{MaxLife}（F32）与 obj+360{AddLife}（I32）。
                if (resident.Ai is { } aiState && Ai is { HasData: true } automata)
                {
                    float life = MonsterProtocol.ReadFloat(entity, "Life");
                    float maxLife = MonsterProtocol.ReadFloat(entity, "MaxLife");
                    var blood = new AutomataBlood(life, maxLife, Read(entity, "AddLife"));
                    // 20 槽观察表：视口加边播种 1000（sub_1404B5420）、离屏清槽（sub_1404B5BF0）。
                    // 本仓无怪物侧视口，按「存活 + 同图 + 距 ≤ ViewRange」近似，见 G-09 登记。
                    automata.Observe(aiState, players, map, x, y, viewRange);
                    var senses = new AutomataSenses(entity.Index, Read(entity, "Class"), map, x, y,
                        aiState.GroupNumber, allies);
                    AutomataStep automataStep = automata.Step(aiState, resident.TargetIndex,
                        target is null ? int.MaxValue : Distance(x, y, target.X, target.Y),
                        attackRange, in blood, nowMs, row =>
                        {
                            if (!automata.TryGetElement(aiState, row, out var element)) { return false; }
                            // Exact ForceAIElement rate gate: rand%100 > SuccessRate rejects (inclusive).
                            if (_random.Next(100) > element.SuccessRate) { return false; }
                            if (element.Type is not (1 or 52 or 11 or 12 or 21 or 23))
                            { UnsupportedAiElements++; useLegacyAction = true; return false; }
                            aiElement = element;
                            actionRow = row;
                            return true;
                        }, senses);
                    entity.TrySet("CurrentAIState", aiState.CurrentState);
                    // ★ 原版的 obj+3752（上次运行时刻）与 obj+3756（节拍）<b>只在真的选中一行时才写</b>
                    //   （调用方 sub_1403CEEF0 的 `if (v16) p_obj[938] = tick`）⇒ 没选中就不盖戳，
                    //   下一拍照常再来扫。第一版每拍无条件写，等于把节拍门做成了「每拍都过」。
                    if (automata.SelectedRow is not null)
                    {
                        entity.TrySet("LastAutomataRuntime", unchecked((int)(uint)nowMs));
                        entity.TrySet("LastAutomataDelay", aiState.DelayMs);
                    }
                    // Bound automata owns waits and rate rejection; unknown elements retain legacy actions.
                    // Falling through here used to make every AI row behave like ordinary chase/attack.
                    if (automataStep != AutomataStep.Transitioned && !useLegacyAction) { continue; }
                    if (automataStep == AutomataStep.Transitioned)
                    { entity.TrySet("LastAIRunTime", unchecked((int)(uint)nowMs)); }
                    // Preserve the prior ordinary action for unimplemented element kinds, without
                    // claiming a successful execution or committing their requested state.
                    if (aiElement?.Type is 1 or 52) { continue; }
                }

                // ★ G-09「放技」：有目标就先把 MonsterSkill→Unit→Element 三表扫一遍。
                //   放得出技能时不再走近战（原生是「近战或施法」二选一，不是叠加），
                //   但**冷却/命中都由表决定**，表没接线时这里恒 false ⇒ 与接刀前完全同行为。
                if ((aiElement is null || aiElement.Type is 21 or 23)
                    && target is not null && SkillCasting is { HasData: true } casting
                    && casting.TrySelectCast(entity.Index, Read(entity, "Class"),
                        Distance(x, y, target.X, target.Y), nowMs, out MonsterCastPlan cast))
                {
                    _events.Enqueue(new MonsterSkillCast(entity.Index, resident.Generation, target,
                        PveStats.Capture(entity), cast.SkillType, cast.UnitIndex, cast.ElementIndex));
                    continue;
                }

                if (aiElement?.Type == 23) { continue; }
                if ((aiElement is null || aiElement.Type == 21)
                    && target is not null && Distance(x, y, target.X, target.Y) <= attackRange)
                {
                    int interval = Math.Max(100, resident.Definition.AttackIntervalMs);
                    if (nowMs - resident.LastAttackMs >= interval)
                    {
                        resident.LastAttackMs = nowMs;
                        _events.Enqueue(new MonsterAttack(entity.Index, resident.Generation, target, PveStats.Capture(entity)));
                    }
                    continue;
                }
                if (aiElement?.Type == 21) { continue; }
                int goalX = target?.X ?? Read(entity, "StartX"), goalY = target?.Y ?? Read(entity, "StartY");
                if (aiElement?.Type == 12)
                {
                    goalX = aiElement.X; goalY = aiElement.Y;
                    // sub_1403D15F0: use a nearby path point only if it reduces distance to the goal.
                    if (AiMovePaths is { } paths)
                    {
                        int best = Distance(x, y, goalX, goalY);
                        int finalX = goalX, finalY = goalY;
                        foreach (var point in paths.Rows.Where(point => point.Map == map))
                        {
                            if (Math.Sqrt((x - point.X) * (x - point.X) + (y - point.Y) * (y - point.Y)) >= 20) { continue; }
                            int remaining = Distance(point.X, point.Y, finalX, finalY);
                            if (remaining < best) { best = remaining; goalX = point.X; goalY = point.Y; }
                        }
                    }
                }
                else if (aiElement?.Type == 11 && actionRow?.TransitionType != 2)
                {
                    // sub_1403D54A0: up to ten patrol candidates, bounded by MoveRange.
                    int radius = Math.Clamp(Read(entity, "MoveRange"), 0, 255);
                    goalX = x; goalY = y;
                    for (int attempt = 0; attempt < 10; attempt++)
                    {
                        int px = x - radius + _random.Next(2 * radius + 1);
                        int py = x - radius + _random.Next(2 * radius + 1); // native uses X for both origins
                        if (px is < 0 or > 255 || py is < 0 or > 255 || !_spawnable(map, px, py)) { continue; }
                        goalX = px; goalY = py; break;
                    }
                }
                if (goalX is < 0 or > 255 || goalY is < 0 or > 255) { continue; }
                if (x == goalX && y == goalY) { continue; }
                if (nowMs - resident.LastMoveMs < Math.Max(100, Read(entity, "MoveSpeed"))) { continue; }
                resident.LastMoveMs = nowMs;
                var steps = new List<(int X, int Y)>();
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if ((dx == 0 && dy == 0) || x + dx is < 0 or > 255 || y + dy is < 0 or > 255) { continue; }
                    if (!_walkable(map, x + dx, y + dy)) { continue; }
                    if (dx != 0 && dy != 0 && (!_walkable(map, x + dx, y) || !_walkable(map, x, y + dy))) { continue; }
                    if (Distance(x + dx, y + dy, goalX, goalY) < Distance(x, y, goalX, goalY)) { steps.Add((x + dx, y + dy)); }
                }
                if (steps.Count == 0) { continue; }
                var step = steps.OrderBy(p => Distance(p.X, p.Y, goalX, goalY)).First();
                int oldTx = Read(entity, "TX"), oldTy = Read(entity, "TY");
                int oldReservedX = Read(entity, "OldX"), oldReservedY = Read(entity, "OldY");
                int oldState = Read(entity, "State");
                bool moved = DynamicMapOccupancy.TryCommitPathReservation(entity, map, step.X, step.Y, () =>
                {
                    bool ok = entity.TrySet("X", step.X) && entity.TrySet("Y", step.Y)
                        && entity.TrySet("TX", step.X) && entity.TrySet("TY", step.Y)
                        && entity.TrySet("OldX", step.X) && entity.TrySet("OldY", step.Y)
                        && entity.TrySet("State", 2u);
                    if (!ok)
                    {
                        entity.TrySet("X", x); entity.TrySet("Y", y);
                        entity.TrySet("TX", oldTx); entity.TrySet("TY", oldTy);
                        entity.TrySet("OldX", oldReservedX); entity.TrySet("OldY", oldReservedY);
                        entity.TrySet("State", (uint)oldState);
                    }
                    return ok;
                });
                if (!moved) { continue; }
                _events.Enqueue(new MonsterMoved(entity.Index, resident.Generation, map, step.X, step.Y));
            }
        }
    }

    internal static int Distance(int x1, int y1, int x2, int y2)
        => (int)Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));
    private static int Read(GameObject entity, string property) => MonsterProtocol.Read(entity, property);

    /// <summary>一拍一只的「同批怪」快照 —— 型 0xC 的 <c>sub_1403D5E30</c> 要的四个判据量全在
    /// <see cref="AutomataAlly"/> 里：地图/坐标/类号/存活/状态/三血量。</summary>
    private IReadOnlyList<AutomataAlly> CaptureAiAllies()
    {
        var allies = new List<AutomataAlly>(_residents.Count);
        foreach (Resident resident in _residents)
        {
            if (resident.Entity is not { } entity || resident.DeathAt is not null) { continue; }
            allies.Add(new AutomataAlly(entity.Index, Read(entity, "Map"), Read(entity, "X"), Read(entity, "Y"),
                Read(entity, "Class"), Read(entity, "Live") != 0, Read(entity, "State"),
                MonsterProtocol.ReadFloat(entity, "Life"), MonsterProtocol.ReadFloat(entity, "MaxLife"),
                Read(entity, "AddLife")));
        }
        return allies;
    }
}

/// <summary>Immutable subset of native physical attack fields, captured before crossing object locks.</summary>
internal sealed record PveStats(int Type, int Level, IReadOnlyDictionary<int, int> Slots, float IgnoreDefense)
{
    private static readonly int[] Indices = [204,205,230,233,235,609,612,613,618,621,622,624,646,647,
        659,660,666,669,670,677,680,681,684,685,776,804,805,845,867,868,869,870,1270];
    public int this[int index] => Slots.GetValueOrDefault(index);
    public static PveStats Capture(GameObject entity)
    {
        var slots = new Dictionary<int, int>();
        foreach (int index in Indices)
        { GameObjectStorage.TryGetI32(entity, index * 4, out int value); slots[index] = value; }
        GameObjectStorage.TryGetF32(entity, 3076, out float ignore);
        return new(MonsterProtocol.Read(entity, "Type"), MonsterProtocol.Read(entity, "Level"), slots, ignore);
    }
}

internal static class PvePhysicalDamage
{
    // 0x1402C42B0, 0x1402C6330, 0x1402C6BA0: basic branch, without skill/PvP/effect extensions.
    public static int Roll(PveStats attacker, PveStats target, Random random)
    {
        int hit = attacker[230] + attacker[618];
        hit += hit * attacker[666] / 100; hit -= hit * attacker[680] / 100; hit -= hit * attacker[681] / 100;
        hit = Math.Max(0, hit);
        int avoid = target[235] + target[622];
        avoid += avoid * target[670] / 100; avoid -= avoid * target[685] / 100;
        if (hit >= avoid ? random.Next(Math.Max(1, hit)) < avoid : random.Next(100) >= 5) { return 0; }
        int defense = target[233] + target[621] - target[659] - attacker[647];
        if (target[868] > 0) { defense += target[867]; }
        defense += defense * target[669] / 100; defense -= defense * target[684] / 100;
        if (target.Type == GameObject.ObjectTypeUser) { defense /= 2; }
        if (random.Next(100) < attacker[646] + attacker.IgnoreDefense - target[776]) { defense = 0; }
        int extra = attacker[624] + attacker[845] + attacker[1270];
        if (extra > 0) { defense += Math.Min(extra, target[233]); }
        defense = Math.Max(0, defense);
        int low = attacker[204] + attacker[609] + attacker[612], high = attacker[205] + attacker[609] + attacker[613];
        low += low * attacker[660] / 100; high += high * attacker[660] / 100;
        low -= low * attacker[677] / 100; high -= high * attacker[677] / 100;
        int damage = low + random.Next(Math.Max(1, high - low));
        if (attacker[870] > 0) { damage += attacker[869]; }
        return Math.Max(0, damage - defense);
    }
}

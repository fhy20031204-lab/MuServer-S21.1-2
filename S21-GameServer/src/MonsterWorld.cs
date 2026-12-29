namespace MuServer.GameServer;

/// <summary>普通刷点的实体生产者；事件刷点、AI和死亡奖励由各自系统接入。</summary>
internal sealed partial class MonsterWorld : IDisposable
{
    private sealed class Resident(MonsterSpawn spawn, MonsterDefinition definition)
    {
        public readonly MonsterSpawn Spawn = spawn;
        public readonly MonsterDefinition Definition = definition;
        public GameObject? Entity;
        public long? DeathAt;
        public int Generation;
        public int TargetIndex = -1;
        public long LastMoveMs;
        public long LastAttackMs;
        /// <summary>出生时刻 —— <c>sub_1403EF9A0</c> 的 <c>State 1 → 2</c> settle 用它（2000ms）。</summary>
        public long SpawnedAt;
        /// <summary>★ G-09：这只怪的自动机账（未绑到 AI ⇒ null，继续跑旧平铺近战）。</summary>
        public MonsterAiAutomata.State? Ai;
        public readonly Dictionary<object, MonsterContribution> Contributions = [];
        public long RegenDelayMs => Spawn.RespawnMilliseconds is >= 0
            ? Spawn.RespawnMilliseconds.Value : (long)Definition.RegenSeconds * 1000;
    }

    /// <summary><c>sub_1403EF9A0</c>：出战 State 1 的怪在 2000ms 后转 2（AI 就绪）。</summary>
    internal const long AiReadyDelayMs = 2000;
    private readonly object _sync = new();    private readonly GameObjectTable _objects;
    private readonly List<Resident> _residents = [];
    private readonly Func<int, int, int, bool> _walkable;
    private readonly Func<int, int, int, bool> _spawnable;
    private readonly Random _random;
    private bool _disposed;

    /// <summary>
    /// ★ G-09「放技」决策器。默认 null ⇒ 怪物只走纯近战，行为与接这一刀之前<b>完全一致</b>；
    /// 由宿主在数据面装载后挂上（<c>GameServerHost.Monsters.cs</c>）。
    /// <para>做成后置挂载而不是构造参数：MonsterWorld 的构造器已被 20+ 处台架直接使用，
    /// 加参会把改动面铺到与 AI 无关的测试上。</para>
    /// </summary>
    internal MonsterSkillCasting? SkillCasting { get; set; }

    /// <summary>
    /// ★ G-09：自动机运行器。与 <see cref="SkillCasting"/> 同理，未挂载 ⇒ 状态机不跑，
    /// AI 行为与接这两刀之前逐拍一致。
    /// </summary>
    internal MonsterAiAutomata? Ai { get; set; }

    public MonsterWorld(GameObjectTable objects, IReadOnlyDictionary<int, MonsterDefinition> definitions,
        IReadOnlyList<MonsterSpawn> spawns, Func<int, int, int, bool>? walkable = null, Random? random = null,
        Func<int, int, int, bool>? spawnable = null)
    {
        _objects = objects;
        // Movement uses the terrain movement mask. Monster placement has its own
        // stricter gate (walkable and outside safe-zone cells). Missing terrain
        // therefore keeps movement fail-open but leaves ordinary spawn pending.
        _walkable = walkable ?? MapCollisionTables.IsWalkable;
        _spawnable = spawnable ?? (walkable ?? MapCollisionTables.CanSpawnMonster);
        _random = random ?? Random.Shared;
        int count = spawns.Sum(spawn => spawn.Quantity);
        if (count > GameObjectTable.NonPlayerSlotCount) { throw new InvalidDataException("Monster capacity exceeds 20000"); }
        foreach (MonsterSpawn spawn in spawns)
        {
            if (!definitions.TryGetValue(spawn.Class, out MonsterDefinition? definition))
            {
                throw new InvalidDataException($"Spawn references missing monster class {spawn.Class}");
            }
            if (spawn.ObjectType == GameObject.ObjectTypeMonster && !SupportsOrdinaryRegen(spawn, definition))
            {
                throw new InvalidDataException($"Special/event monster requires its own controller: map={spawn.Map} class={spawn.Class}");
            }
            for (int i = 0; i < spawn.Quantity; i++) { _residents.Add(new(spawn, definition)); }
        }
    }

    // Explicit exclusions in S21 0x1403EF9A0. Dynamic event eligibility remains out of scope.
    private static bool SupportsOrdinaryRegen(MonsterSpawn spawn, MonsterDefinition definition)
    {
        int map = spawn.Map;
        int cls = spawn.Class;
        if (map is >= 18 and <= 23 or 53 or 97 or >= 65 and <= 68 or >= 102 and <= 106 or 39 or 58
            || (map is >= 11 and <= 17 && cls is >= 131 and <= 134)) { return false; }
        if (cls is >= 678 and <= 680 or >= 647 and <= 650 or >= 652 and <= 657
            or >= 674 and <= 677 or >= 733 and <= 734 or 747 or >= 791 and <= 794 or 707 or 918)
        { return false; }
        return !((cls == 295 || cls is >= 300 and <= 303)
            && definition.Fields.GetValueOrDefault("Attribute") == 62);
    }

    /// <summary>自检用只读探针：验证全量部署里没有会被世界构造拒绝的普通怪行。</summary>
    internal static bool SupportsOrdinaryRegenForTest(MonsterSpawn spawn, MonsterDefinition definition)
        => SupportsOrdinaryRegen(spawn, definition);

    public int Capacity => _residents.Count;
    public int ActiveCount
    {
        get { lock (_sync) { return _residents.Count(r => r.Entity is { IsAlive: true } && r.DeathAt is null); } }
    }

    public void Tick(long nowMs)
    {
        lock (_sync)
        {
            if (_disposed) { return; }
            foreach (Resident resident in _residents)
            {
                if (resident.Entity is null)
                {
                    Spawn(resident, nowMs);
                }
                else if (resident.Spawn.ObjectType == GameObject.ObjectTypeMonster)
                {
                    // sub_1403EF9A0: 刚出世的怪是 State 1（gObjSetMonster 写的），再生循环在
                    // 2000ms 后把它推成 2 —— 后者是「AI 就绪态」，0xC 的选目标函数要求目标怪是 2。
                    if (resident.DeathAt is null
                        && nowMs - resident.SpawnedAt >= AiReadyDelayMs
                        && resident.Entity.TryGet("State", out object? stateRaw)
                        && Convert.ToInt32(stateRaw) == 1)
                    {
                        resident.Entity.TrySet("State", 2u);
                    }
                    if (resident.DeathAt is null && resident.Entity.TryGet("Life", out object? life)
                        && Convert.ToSingle(life) <= 0)
                    {
                        MarkDead(resident, nowMs);
                    }
                    if (resident.DeathAt is long died && nowMs - died > resident.RegenDelayMs + 1000)
                    {
                        GameObjectStorage.TrySetU8(resident.Entity, 562, 2); // DieRegen 1 -> 2
                        resident.Entity.TrySet("State", 8u);
                        Spawn(resident, nowMs);
                    }
                }
            }
        }
    }

    /// <summary>只登记普通怪死亡/再生；不结算经验、掉落和任务奖励。</summary>
    public bool NotifyDeath(GameObject entity, long nowMs)
    {
        lock (_sync)
        {
            if (_disposed) { return false; }
            Resident? resident = _residents.FirstOrDefault(r => ReferenceEquals(r.Entity, entity));
            if (resident is null || resident.Spawn.ObjectType != GameObject.ObjectTypeMonster
                || resident.DeathAt is not null) { return false; }
            MarkDead(resident, nowMs);
            return true;
        }
    }

    private static void MarkDead(Resident resident, long nowMs)
    {
        GameObject entity = resident.Entity!;
        resident.DeathAt = nowMs;
        resident.DeathAt = nowMs;
        entity.TrySet("Life", 0f);
        GameObjectStorage.TrySetU8(entity, GameObjectProperties.Live, 0);
        GameObjectStorage.TrySetU8(entity, 562, 1);
        entity.TrySet("State", 4u);
        entity.TrySet("RegenTime", unchecked((uint)nowMs));
    }

    private bool Spawn(Resident resident, long nowMs)
    {
        MonsterSpawn spawn = resident.Spawn;
        int x = spawn.BeginX;
        int y = spawn.BeginY;
        bool found = spawn.ObjectType == GameObject.ObjectTypeNpc;
        int minX = spawn.BeginX - (spawn.RandomAroundPoint ? 3 : 0);
        int minY = spawn.BeginY - (spawn.RandomAroundPoint ? 3 : 0);
        int maxX = spawn.EndX + (spawn.RandomAroundPoint ? 3 : 0);
        int maxY = spawn.EndY + (spawn.RandomAroundPoint ? 3 : 0);
        // S21 0x1403DC0B0: NPC fixed point bypasses terrain; MONSTER uses center +/-3.
        // 0x1403DC3A0: up to 100 attempts for random positions.
        for (int attempt = 0; !found && attempt < 100; attempt++)
        {
            x = _random.Next(minX, Math.Max(minX + 1, maxX));
            y = _random.Next(minY, Math.Max(minY + 1, maxY));
            if (x is >= 0 and <= 255 && y is >= 0 and <= 255 && _spawnable(spawn.Map, x, y))
            { found = true; }
        }
        if (!found) { return false; }
        GameObject? entity = resident.Entity ?? _objects.TryCreateNonPlayer(spawn.ObjectType);
        if (entity is null) { return false; }
        MonsterDefinition definition = resident.Definition;
        void Set(string name, object value)
        {
            if (!entity.TrySet(name, value)) { throw new InvalidOperationException($"Monster property {name} unavailable"); }
        }
        try
        {
            Set("Class", spawn.Class);
            Set("Level", definition.Level);
            Set("Map", spawn.Map);
            Set("X", x); Set("Y", y); Set("StartX", x); Set("StartY", y);
            Set("Dir", spawn.Direction < 0 ? _random.Next(8) : spawn.Direction);
            Set("TX", x); Set("TY", y); Set("SummonIndex", -1);
            Set("MaxLife", definition.MaxLife); Set("Life", definition.MaxLife);
            Set("MaxMana", definition.MaxMana); Set("Mana", definition.MaxMana);
            Set("MaxRegenTime", checked((uint)resident.RegenDelayMs));
            Set("PosNum", _residents.IndexOf(resident));
            foreach (var (name, value) in definition.Fields) { Set(name, value); }
            GameObjectStorage.TrySetU8(entity, GameObjectProperties.Live, 1);
            GameObjectStorage.TrySetU8(entity, 562, 0); // Char binding must use a raw byte, not numeric Lua text.
            Set("State", 1u);
            if (!DynamicMapOccupancy.TryCommitPathReservation(entity, spawn.Map, x, y,
                    () => _objects.ActivateNonPlayer(entity)))
            { throw new InvalidOperationException("Monster activation or occupancy registration failed"); }
            resident.Entity = entity;
            resident.DeathAt = null;
            resident.SpawnedAt = nowMs;
            resident.Generation++;
            resident.TargetIndex = -1;
            resident.Contributions.Clear();
            // ★ G-09：对象槽是复用的 ⇒ 再生/换人时必须清掉上一世的施法冷却，
            //   否则新怪会继承旧怪的 Delay（表现为「刚复活的怪莫名不放技能」）。
            SkillCasting?.Forget(entity.Index);
            // ★ G-09：绑自动机，并把八个「属性表登记了、却从没有人写」的 AI 字段真的写上去。
            //   绑不上（厂商没给这只怪配 AI，或 AI 表缺件）⇒ resident.Ai 为 null，
            //   这一拍起继续走旧的平铺近战决策 —— 挂载 AI 不能把没配 AI 的怪变成不会动。
            resident.Ai = Ai is { HasData: true } automata && automata.TryBind(spawn.Class, out MonsterAiAutomata.State bound)
                ? bound : null;
            entity.TrySet("BasicAI", resident.Ai?.UnitIndex ?? 0);
            entity.TrySet("CurrentAI", resident.Ai?.UnitIndex ?? 0);
            entity.TrySet("LastAIRunTime", 0);
            entity.TrySet("CurrentAIState", resident.Ai?.CurrentState ?? 0);
            entity.TrySet("GroupNumber", resident.Ai?.GroupNumber ?? 0);
            entity.TrySet("SubGroupNumber", resident.Ai?.SubGroupNumber ?? 0);
            entity.TrySet("RegenType", resident.Ai?.RegenType ?? 0);
            entity.TrySet("LastAutomataRuntime", 0);
            entity.TrySet("LastAutomataDelay", resident.Ai?.DelayMs ?? 0);
            return true;
        }
        catch
        {
            DynamicMapOccupancy.Release(entity);
            _objects.ReleaseNonPlayer(entity);
            resident.Entity = null;
            throw;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) { return; }
            _disposed = true;
            foreach (Resident resident in _residents)
            {
                if (resident.Entity is { } entity)
                {
                    DynamicMapOccupancy.Release(entity);
                    _objects.ReleaseNonPlayer(entity);
                }
                resident.Entity = null;
            }
        }
    }
}

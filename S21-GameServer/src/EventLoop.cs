namespace MuServer.GameServer;

/// <summary>
/// ★ <b>状态槽的两种生存期语义</b>（本仓唯一两种，不再增补 —— 增补前先问"它属过期还是属跨 tick 持久"）。
///
/// <para><b>Persistent（跨 tick 持久）</b>：只被显式 <see cref="EventStateStore.Remove"/> 或
/// <see cref="EventStateStore.RollDay"/>（按 Day 清空）抹掉，tick 自身不清它。</para>
/// <para>老季坐标：S16 <c>game.sql:2605 CREATE TABLE event_enter_count(event_id,count)</c> +
/// <c>Game/EventManager.cpp:20 MAP_CLEAR(EventEnterCountMap::iterator, this->m_event_enter_count_map)</c>
/// ⇒ <b>限次表整表按 Day 清空</b>（**不是**按账号 date 逐行比对 ⇒ 限次是全服日粒度）；
/// S12 <c>DataServer/DSprotocol.cpp:1122 GDReqEventEntryCount</c> + <c>DSprotocol.h:4033 BYTE btEventEntryCount[6]</c>
/// ⇒ 槽位形态是 6 个事件各一个 byte 计数。</para>
///
/// <para><b>Expiring（过期自动清理）</b>：带 TTL，到期由 tick 侧的
/// <see cref="EventStateStore.ClearExpired"/> 扫掉；对应原版 DS 侧 10s 环里「到期即删」的那族
/// （<c>ds_all_functions.c:57420 FUN_140057cb0</c> MonsterSoul 周任务过期删、
/// <c>sub_140010DB0</c> BattlePass 换季清 DailyMission）。</para>
/// </summary>
internal enum EventStateLifetime
{
    /// <summary>跨 tick 持久（S16 <c>event_enter_count</c> 那种"到日界整表清"的表态）。</summary>
    Persistent = 0,

    /// <summary>过期自动清理（带 TTL，tick 扫掉）。</summary>
    Expiring = 1,
}

/// <summary>
/// ★ <b>状态槽</b>（EventLoop 三件之二）—— 按 key 注册/查询/更新的<b>线程安全</b>字典。
///
/// <para><b>为什么是字典而不是原版那种定长数组</b>：原版 S12 是 <c>BYTE btEventEntryCount[6]</c> 定长 6 槽
/// （<c>DSprotocol.h:4033</c>），S16 是 <c>event_enter_count(event_id,count)</c> 单表按事件号主键；
/// 两者都是"事件号 → 计数"这一种形状。而重写侧要承载的不止限次（还有活动进度、任务推进水位），
/// key 的种类会随活动增加 ⇒ 用 <see cref="Dictionary{TKey,TValue}"/> + 锁，
/// <b>不</b>照抄定长数组（照抄就得每加一个活动改一次结构）。</para>
///
/// <para><b>线程安全口径</b>：所有读写都在 <c>_sync</c> 锁内做（读写锁不划算 —— 本仓状态槽的量级是
/// "几十个活动 key × 每秒几次"，不是高并发读多写少）。tick 线程与协议线程同用一个实例。</para>
///
/// <para><b>日清口径</b>：<see cref="RollDay"/> 只清<b>带 DayTag</b> 的槽（限次/日界水位那一族），
/// 不带 DayTag 的槽（跨 tick 持久态，如活动状态机）不受影响 —— 对齐 S16
/// <c>MAP_CLEAR</c> 只清限次表、不清其它运行态。</para>
/// </summary>
internal sealed class EventStateStore
{
    /// <summary>单个槽位（内部表示；对外只暴露值与语义）。</summary>
    private sealed class Entry
    {
        public Entry(object? value, EventStateLifetime lifetime, DateTimeOffset? expiresAt, DateOnly? dayTag)
        {
            Value = value;
            Lifetime = lifetime;
            ExpiresAt = expiresAt;
            DayTag = dayTag;
        }

        public object? Value { get; set; }

        public EventStateLifetime Lifetime { get; }

        /// <summary>过期时刻（仅 <see cref="EventStateLifetime.Expiring"/> 有值）。</summary>
        public DateTimeOffset? ExpiresAt { get; }

        /// <summary>日界标签（可空）。非空者参与 <see cref="EventStateStore.RollDay"/> 的"按 Day 清空"。</summary>
        public DateOnly? DayTag { get; }
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>当前槽数（含已过期但尚未清扫的）。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// 注册/覆盖一个槽。
    /// </summary>
    /// <param name="key">槽名（大小写敏感，Ordinal）。</param>
    /// <param name="value">槽值（任意对象；取回时自行转型）。</param>
    /// <param name="lifetime">生存期语义（默认跨 tick 持久）。</param>
    /// <param name="ttl">过期时长（仅 <see cref="EventStateLifetime.Expiring"/> 有效；缺省 = 永不过期）。</param>
    /// <param name="dayTag">日界标签（可空）。非空 ⇒ 参与 <see cref="RollDay"/> 的按日清空。</param>
    public void Set(
        string key,
        object? value,
        EventStateLifetime lifetime = EventStateLifetime.Persistent,
        TimeSpan? ttl = null,
        DateOnly? dayTag = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        DateTimeOffset? expiresAt = lifetime == EventStateLifetime.Expiring && ttl is { } span
            ? DateTimeOffset.UtcNow.Add(span)
            : null;

        lock (_sync)
        {
            _entries[key] = new Entry(value, lifetime, expiresAt, dayTag);
        }
    }

    /// <summary>查一个槽（过期槽在读到时按"已失效"处理并顺手清掉）。</summary>
    public bool TryGet(string key, out object? value)
    {
        value = null;
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                return false;
            }

            if (IsExpired(entry, DateTimeOffset.UtcNow))
            {
                _entries.Remove(key);
                return false;
            }

            value = entry.Value;
            return true;
        }
    }

    /// <summary>查一个槽并转型（转型失败等同"查无此槽"）。</summary>
    public bool TryGet<T>(string key, out T? value)
    {
        value = default;
        if (!TryGet(key, out object? raw))
        {
            return false;
        }

        if (raw is not T typed)
        {
            return false;
        }

        value = typed;
        return true;
    }

    /// <summary>
    /// 原地更新一个槽（读-改-写，锁内完成）。
    /// <para>★ <b>注意</b>：update 回调在锁内执行 ⇒ 回调里<b>不得</b>回调本 store 的任何方法（会自锁）。</para>
    /// </summary>
    /// <returns>槽存在（且未过期）并已更新 ⇒ true。</returns>
    public bool Update(string key, Func<object?, object?> update)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out Entry? entry) || IsExpired(entry, DateTimeOffset.UtcNow))
            {
                _entries.Remove(key);
                return false;
            }

            entry.Value = update(entry.Value);
            return true;
        }
    }

    /// <summary>删一个槽。</summary>
    /// <returns>确实删掉了 ⇒ true。</returns>
    public bool Remove(string key)
    {
        lock (_sync)
        {
            return _entries.Remove(key);
        }
    }

    /// <summary>
    /// 清掉所有已过期的槽（由 tick 周期调用）。
    /// </summary>
    /// <returns>清掉的槽数。</returns>
    public int ClearExpired(DateTimeOffset now)
    {
        lock (_sync)
        {
            List<string>? dead = null;
            foreach ((string key, Entry entry) in _entries)
            {
                if (IsExpired(entry, now))
                {
                    (dead ??= new List<string>()).Add(key);
                }
            }

            if (dead is null)
            {
                return 0;
            }

            foreach (string key in dead)
            {
                _entries.Remove(key);
            }

            return dead.Count;
        }
    }

    /// <summary>
    /// ★ <b>按 Day 清空</b> —— 只清<b>带 DayTag 且日界 ≠ <paramref name="today"/></b> 的槽。
    ///
    /// <para>老季语义：S16 <c>Game/EventManager.cpp:20 MAP_CLEAR(EventEnterCountMap::iterator,
    /// this->m_event_enter_count_map)</c> —— 跨日界把限次表整表清空（<b>不</b>按账号 date 比对）；
    /// 原版 S21 DS 侧对应 <c>ds_all_functions.c:42840 FUN_140044e10</c>（10s tick，
    /// <c>(hour&gt;22) &amp;&amp; (min&lt;59 || hour==0)</c> ⇒ <c>DELETE FROM EventEntryLimit</c>）。
    /// 不带 DayTag 的槽（活动状态机那类跨 tick 持久态）<b>不受</b>此操作影响。</para>
    /// </summary>
    /// <returns>清掉的槽数。</returns>
    public int RollDay(DateOnly today)
    {
        lock (_sync)
        {
            List<string>? stale = null;
            foreach ((string key, Entry entry) in _entries)
            {
                if (entry.DayTag is { } tag && tag != today)
                {
                    (stale ??= new List<string>()).Add(key);
                }
            }

            if (stale is null)
            {
                return 0;
            }

            foreach (string key in stale)
            {
                _entries.Remove(key);
            }

            return stale.Count;
        }
    }

    /// <summary>槽快照（值拷贝，调用方拿到的与内部解耦）。</summary>
    public IReadOnlyList<KeyValuePair<string, object?>> Snapshot()
    {
        lock (_sync)
        {
            var result = new List<KeyValuePair<string, object?>>(_entries.Count);
            foreach ((string key, Entry entry) in _entries)
            {
                if (IsExpired(entry, DateTimeOffset.UtcNow))
                {
                    continue;
                }

                result.Add(new KeyValuePair<string, object?>(key, entry.Value));
            }

            return result;
        }
    }

    /// <summary>槽是否存在（且未过期）。</summary>
    public bool Contains(string key)
    {
        lock (_sync)
        {
            return _entries.TryGetValue(key, out Entry? entry) && !IsExpired(entry, DateTimeOffset.UtcNow);
        }
    }

    private static bool IsExpired(Entry entry, DateTimeOffset now) =>
        entry.Lifetime == EventStateLifetime.Expiring && entry.ExpiresAt is { } at && at <= now;
}

/// <summary>
/// ★ <b>调度项</b>（EventLoop 三件之三的元素）—— 声明式的一条："名字 + 启用开关 + 间隔 + 回调"。
///
/// <para>★ <b>默认 <see cref="Enabled"/> = false</b>：注册了不等于会跑 ⇒ 接线后由配置键或
/// <see cref="EventLoopTable.SetEnabled"/> 显式打开。理由：原版 GS 侧的 18 个活动 + 4 个 10s 环
/// 若在骨架阶段就默认全开，会把"未取证/未接线"的分支变成运行期行为（仓库最贵的错法）。</para>
/// </summary>
internal sealed class EventLoopTask
{
    internal EventLoopTask(string name, TimeSpan interval, Action callback, bool enabled)
    {
        Name = name;
        Interval = interval;
        Callback = callback;
        Enabled = enabled;
        LastRunMs = Environment.TickCount64;
    }

    /// <summary>调度项名（唯一键，Ordinal）。</summary>
    public string Name { get; }

    /// <summary>执行间隔（&gt; 0；小于 1ms 的会被夹到 1ms）。</summary>
    public TimeSpan Interval { get; internal set; }

    /// <summary>执行体（一拍一次；抛异常由围栏吞掉并记账，循环不死）。</summary>
    public Action Callback { get; }

    /// <summary>启用开关（默认 false）。</summary>
    public bool Enabled { get; internal set; }

    /// <summary>上次执行时刻（<see cref="Environment.TickCount64"/> 毫秒基准，单调时钟）。</summary>
    internal long LastRunMs { get; set; }

    /// <summary>已执行次数（自测/台架用）。</summary>
    public long RunCount { get; internal set; }
}

/// <summary>
/// ★ <b>启停表</b>（EventLoop 三件之三）—— 声明式注册 + 按名字启停 + 启动时从配置装载。
///
/// <para><b>与原版 <c>CScheduleManager</c> 的关系（★ 已定案事实，别照抄）</b>：
/// 原版 GS 侧确有共享调度类 <c>CScheduleManager</c>（<c>ida_pseudo/GameServer_pseudo/shard_010.json</c>
/// <c>0x1401b2ba0</c> / <c>0x1401b6e70</c> / <c>0x1401bab20</c> / <c>0x1401c3a30</c>，三处
/// <c>CScheduleManager::vftable</c> + 50 槽表 + <c>time64()</c> 求最小下次开启时刻 + 全局向量
/// <c>qword_14089DD68/DD70</c> + <c>sub_1401BB000()</c> 的 1/2/3 服务器类型门控），
/// 但 <b>它是函数内局部 vtable 对象、不是世界调度器</b>（<c>15e:48</c>／<c>15z:84</c> 已定案：
/// 世界 tick 实为 <c>sub_1403CF400</c> 逐对象驱动 + <c>sub_1403EF9A0</c> 的 26000 槽扫描）。
/// ⇒ 本表<b>不</b>复刻它的 50 槽时段表与服务器类型门控，只取"注册表 + tick 求到期"这一层骨架；
/// 真要排"星期/时段开门"，那是活动侧（本骨架之外）的活。</para>
///
/// <para><b>分层口径</b>（照 MuEmu <c>ME\MuEmu\SubSystem.cs</c> 的 5 worker 折算）：
/// <c>WorkerDelayed:131</c> 100ms ／ <c>WorkerViewPort:164</c> 1s ／ <c>WorkerEvents:708</c> 1s ／
/// <c>WorkerIA:726</c> 100ms ／ <c>WorkerSavePlayers:792</c> 60s。
/// 本仓<b>不</b>开 5 个线程 —— 开 5 个 <c>PeriodicTimer</c> 只会把"哪一拍先跑"的顺序不确定性带进来；
/// 改成 <b>单 tick 源 + 每项独立间隔</b>（宿主已有 <c>GameServerHost.cs:4210/4265/4349/4438/4513</c>
/// 五处技术循环同款写法），间隔语义等价、顺序确定。</para>
///
/// <para><b>配置装载口径</b>（照 <c>*Table.cs</c>／<c>*Options.cs</c> 风格）：
/// 从 ini 的 <c>[EventLoop]</c> 段读 <c>Enabled</c>（总开关）、<c>TickIntervalMs</c>（tick 周期）、
/// <c>Tasks</c>（<c>名字:启用:间隔ms</c>，<c>|</c> 分隔）。
/// ★ 配置里点名了<b>未注册</b>的任务 ⇒ 落 WARN 而非静默（仓库「死接线普查」的规矩：没接上的线要看得见）。</para>
/// </summary>
internal sealed class EventLoopTable
{
    private readonly object _sync = new();
    private readonly Dictionary<string, EventLoopTask> _tasks = new(StringComparer.Ordinal);

    /// <summary>已注册的调度项数。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _tasks.Count;
            }
        }
    }

    /// <summary>
    /// 声明式注册一条调度项。
    /// </summary>
    /// <param name="name">名字（唯一；重复注册返回 false 且不覆盖）。</param>
    /// <param name="interval">执行间隔（&lt; 1ms 夹到 1ms）。</param>
    /// <param name="callback">执行体。</param>
    /// <param name="enabled">启用开关（★ 默认 false —— 接线后打开）。</param>
    /// <returns>注册成功 ⇒ true。</returns>
    public bool Register(string name, TimeSpan interval, Action callback, bool enabled = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(callback);

        TimeSpan clamped = interval < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : interval;

        lock (_sync)
        {
            if (_tasks.ContainsKey(name))
            {
                return false;
            }

            _tasks[name] = new EventLoopTask(name, clamped, callback, enabled);
            return true;
        }
    }

    /// <summary>按名字启停。</summary>
    /// <returns>名字存在 ⇒ true。</returns>
    public bool SetEnabled(string name, bool enabled)
    {
        lock (_sync)
        {
            if (!_tasks.TryGetValue(name, out EventLoopTask? task))
            {
                return false;
            }

            task.Enabled = enabled;
            return true;
        }
    }

    /// <summary>按名字查一条。</summary>
    public bool TryGet(string name, out EventLoopTask? task)
    {
        lock (_sync)
        {
            return _tasks.TryGetValue(name, out task);
        }
    }

    /// <summary>全部调度项的快照。</summary>
    public IReadOnlyList<EventLoopTask> Tasks
    {
        get
        {
            lock (_sync)
            {
                return _tasks.Values.ToList();
            }
        }
    }

    /// <summary>
    /// 把配置里的开关/间隔<b>套到已注册的调度项</b>上（配置里点名的未注册项落 WARN）。
    /// </summary>
    /// <returns>实际被配置改动的项数。</returns>
    public int ApplyConfig(EventLoopOptions options, ServerLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        int applied = 0;
        foreach (EventLoopTaskOption option in options.Tasks)
        {
            bool known;
            lock (_sync)
            {
                known = _tasks.TryGetValue(option.Name, out EventLoopTask? task);
                if (known && task is not null)
                {
                    task.Enabled = option.Enabled;
                    task.Interval = option.Interval;
                }
            }

            if (known)
            {
                applied++;
                continue;
            }

            log?.Warn(
                $"[EventLoop] ★ 配置点名了未注册的调度项 '{option.Name}' ⇒ 已忽略" +
                "（未注册 = 不会跑；要它跑，先 Register 再合入配置）");
        }

        return applied;
    }

    /// <summary>挑出本拍到期的调度项（已启用的）。</summary>
    internal IReadOnlyList<EventLoopTask> CollectDue(long nowMs)
    {
        lock (_sync)
        {
            List<EventLoopTask>? due = null;
            foreach (EventLoopTask task in _tasks.Values)
            {
                if (!task.Enabled)
                {
                    continue;
                }

                if (nowMs - task.LastRunMs < task.Interval.TotalMilliseconds)
                {
                    continue;
                }

                (due ??= new List<EventLoopTask>()).Add(task);
            }

            return (IReadOnlyList<EventLoopTask>?)due ?? Array.Empty<EventLoopTask>();
        }
    }

    /// <summary>记一次执行（推进下次到期时刻）。</summary>
    internal void MarkRun(EventLoopTask task, long nowMs)
    {
        lock (_sync)
        {
            task.LastRunMs = nowMs;
            task.RunCount++;
        }
    }
}

/// <summary>
/// ★ 配置里的一条调度项（<c>名字:启用:间隔ms</c>）。</summary>
internal sealed record EventLoopTaskOption(string Name, bool Enabled, TimeSpan Interval);

/// <summary>
/// ★ <b>EventLoop 的装载项</b>（ini <c>[EventLoop]</c> 段）。
///
/// <para>★ <b>默认 <see cref="Enabled"/> = false</b> —— 接线后由配置键打开（注释写死这句话）。
/// 骨架阶段默认开 ⇒ 会把"未取证的活动分支"变成运行期行为（仓库最贵的错法）。</para>
/// </summary>
internal sealed record EventLoopOptions
{
    /// <summary>★ 接线后打开（默认 false）。</summary>
    public bool Enabled { get; init; }

    /// <summary>tick 周期（ms；默认 100）。</summary>
    public int TickIntervalMs { get; init; } = EventLoop.DefaultTickIntervalMs;

    /// <summary>配置里点名的调度项（可空；由 <see cref="EventLoopTable.ApplyConfig"/> 套到已注册项上）。</summary>
    public IReadOnlyList<EventLoopTaskOption> Tasks { get; init; } = Array.Empty<EventLoopTaskOption>();

    /// <summary>★ AI 层节拍（MuEmu <c>WorkerIA:726</c> = 100ms）。</summary>
    public const int AiTierIntervalMs = 100;

    /// <summary>★ 视口层节拍（MuEmu <c>WorkerViewPort:164</c> = 1s）。</summary>
    public const int ViewportTierIntervalMs = 1000;

    /// <summary>★ 事件层节拍（MuEmu <c>WorkerEvents:708</c> = 1s）。</summary>
    public const int EventTierIntervalMs = 1000;

    /// <summary>★ 存盘层节拍（MuEmu <c>WorkerSavePlayers:792</c> = 60s）。</summary>
    public const int SaveTierIntervalMs = 60_000;

    /// <summary>
    /// 从 ini 装载（段名 <c>[EventLoop]</c>）。★ 文件缺席 ⇒ 全默认（<b>Enabled=false</b>，即"不跑"）。
    /// </summary>
    /// <param name="configPath">ini 路径（<c>GameServer.ini</c>）。</param>
    /// <param name="log">日志（可空）。</param>
    public static EventLoopOptions Load(string configPath, ServerLog? log = null)
    {
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "EventLoop";

        int tick = ini.GetInt32(section, "TickIntervalMs", EventLoop.DefaultTickIntervalMs);
        if (tick <= 0)
        {
            log?.Warn($"[EventLoop] 配置 TickIntervalMs={tick} 非法 ⇒ 回落默认 {EventLoop.DefaultTickIntervalMs}ms");
            tick = EventLoop.DefaultTickIntervalMs;
        }

        var tasks = new List<EventLoopTaskOption>();
        string raw = ini.Get(section, "Tasks", string.Empty);
        foreach (string entry in raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split(':');
            string name = parts[0].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            bool enabled = parts.Length >= 2 && int.TryParse(parts[1], out int flag) && flag != 0;
            TimeSpan interval = TimeSpan.FromMilliseconds(EventLoop.DefaultTickIntervalMs);
            if (parts.Length >= 3 && int.TryParse(parts[2], out int ms) && ms > 0)
            {
                interval = TimeSpan.FromMilliseconds(ms);
            }

            tasks.Add(new EventLoopTaskOption(name, enabled, interval));
        }

        var options = new EventLoopOptions
        {
            Enabled = ini.GetBoolean(section, "Enabled", false),
            TickIntervalMs = tick,
            Tasks = tasks,
        };

        log?.Info(
            $"[EventLoop] loaded: enabled={options.Enabled} tickIntervalMs={options.TickIntervalMs} " +
            $"namedTasks={options.Tasks.Count} ({configPath})");

        return options;
    }
}

/// <summary>
/// ★★ <b>EventLoop</b>（EventLoop 三件之①）—— 可启停的 tick 循环 + 状态槽 + 启停表的宿主。
///
/// <para><b>形态</b>：<see cref="PeriodicTimer"/>（照 <c>GameServerHost.cs:4210</c> 状态文件环 /
/// <c>:4265</c> CS 心跳环 / <c>:4349</c> 走路环 / <c>:4438</c> 地面物品+视口环 /
/// <c>:4513</c> RegenOk 握手环 五处<b>同款</b>写法 —— 同一份仓里已有的 6 个技术循环）。
/// ★ 不新造第 7 套循环机制：本类只做"一个可开关的 tick 源"，把那 5 个既有技术循环<b>留着不动</b>
/// （它们各自有已取证的原版对应物，见各自注释；动它们等于动已核过的证据）。</para>
///
/// <para><b>拍内三件事</b>（顺序固定，先状态后业务）：</para>
/// <list type="number">
/// <item>① <see cref="EventStateStore.ClearExpired"/> —— 清过期槽（Expiring 语义）。</item>
/// <item>② <see cref="EventLoopTable.CollectDue"/> —— 挑本拍到期的调度项（按各自间隔）。</item>
/// <item>③ 逐条执行（<b>围栏吞异常</b>：用 <see cref="BackgroundTickGuard"/> 同款语义 ——
///   一拍炸了只作废这一拍并记 WARN，<b>循环不死</b>；否则一次活动异常会带走全部活动与任务推进）。</item>
/// </list>
///
/// <para><b>★ 默认不跑</b>：<see cref="EventLoopOptions.Enabled"/> 默认 false ⇒
/// <see cref="Start"/> 只落一条 INFO 就返回，<b>一个 tick 都不打</b>。
/// 这是硬约束：骨架阶段不许改变现有进程行为。</para>
///
/// <para><b>原版坐标（★ 别照抄的定案）</b>：原版 GS 侧有共享调度类 <c>CScheduleManager</c>
/// （<c>shard_010.json</c> <c>0x1401b2ba0</c>/<c>0x1401b6e70</c>/<c>0x1401bab20</c>/<c>0x1401c3a30</c>），
/// 但<b>它是函数内局部 vtable 对象、不是世界调度器</b>（<c>15e:48</c>／<c>15z:84</c> 已定案）——
/// 本类只借"注册表 + tick 求到期"的骨架，不复刻它的时段表与服务器类型门控。</para>
///
/// <para><b>老季坐标</b>：限次表的"按 Day 清空"= S12 <c>DSprotocol.cpp:1122</c> +
/// <c>DSprotocol.h:4033 BYTE btEventEntryCount[6]</c>、S16 <c>game.sql:2605 event_enter_count</c>；
/// 四个 10s 环的判据（<c>GetTickCount()-DAT &gt;= 10000</c> + <c>hour&gt;22 / hour&lt;1&amp;&amp;min&lt;1</c>）
/// 见 <c>_功能面对照/07-运营活动奖励与商业化.md:251</c>。</para>
/// </summary>
internal sealed class EventLoop : IAsyncDisposable
{
    /// <summary>默认 tick 周期（ms）—— AI 层 100ms。</summary>
    public const int DefaultTickIntervalMs = 100;

    private readonly ServerLog _log;
    private readonly EventLoopOptions _options;
    private readonly EventLoopTable _table;
    private readonly EventStateStore _state;

    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private long _tickCount;
    private long _failedTicks;

    /// <summary>
    /// 构造。
    /// </summary>
    /// <param name="log">日志（可空；null 时全部日志静默）。</param>
    /// <param name="options">装载项（<see cref="EventLoopOptions.Load"/>）。</param>
    /// <param name="table">启停表（宿主侧注册调度项）。</param>
    /// <param name="state">状态槽（可空 ⇒ 自建一个）。</param>
    public EventLoop(
        ServerLog? log,
        EventLoopOptions options,
        EventLoopTable? table = null,
        EventStateStore? state = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _table = table ?? new EventLoopTable();
        _state = state ?? new EventStateStore();
    }

    /// <summary>启停表（注册/按名字启停）。</summary>
    public EventLoopTable Table => _table;

    /// <summary>状态槽（注册/查询/更新 + 过期清理 + 按日清空）。</summary>
    public EventStateStore State => _state;

    /// <summary>是否在跑。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _loopTask is { IsCompleted: false };
            }
        }
    }

    /// <summary>已打的拍数（自测/台架用）。</summary>
    public long TickCount => Interlocked.Read(ref _tickCount);

    /// <summary>作废过的拍数（围栏记账；非 0 ⇒ 有调度项抛过异常）。</summary>
    public long FailedTicks => Interlocked.Read(ref _failedTicks);

    /// <summary>
    /// 启动 tick 循环。
    /// ★ <b><see cref="EventLoopOptions.Enabled"/> = false ⇒ 只落一条 INFO 就返回，一个 tick 都不打</b>
    /// （硬约束：接线后由配置键打开，骨架阶段不许改变现有进程行为）。
    /// </summary>
    /// <returns>真的启动了 ⇒ true。</returns>
    public bool Start(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _log.Info(
                "[EventLoop] ★ 未启用（配置 [EventLoop] Enabled=0）⇒ 不启动 tick。" +
                "★ 接线后把该键打开才会跑。");
            return false;
        }

        lock (_sync)
        {
            if (_loopTask is { IsCompleted: false })
            {
                return true;
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _loopTask = RunAsync(_cts.Token);
        }

        _log.Info(
            $"[EventLoop] started: tickIntervalMs={_options.TickIntervalMs} " +
            $"tasks={_table.Count} (enabled={_table.Tasks.Count(task => task.Enabled)})");
        return true;
    }

    /// <summary>停 tick 循环（幂等；可重复调用）。</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;

        lock (_sync)
        {
            cts = _cts;
            loop = _loopTask;
            _cts = null;
            _loopTask = null;
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        cts.Dispose();
        _log.Info($"[EventLoop] stopped after {TickCount} tick(s).");
    }

    /// <summary>跑一拍（<b>测试/台架直调入口</b>；不依赖计时器，可确定性断言）。</summary>
    /// <returns>本拍作废过 ⇒ true。</returns>
    public bool TickOnce(long nowMs)
    {
        bool failed = false;

        _state.ClearExpired(DateTimeOffset.UtcNow);

        foreach (EventLoopTask task in _table.CollectDue(nowMs))
        {
            bool ok = BackgroundTickGuard.Run($"EventLoop/{task.Name}", _log, task.Callback);
            _table.MarkRun(task, nowMs);
            if (!ok)
            {
                failed = true;
                Interlocked.Increment(ref _failedTicks);
            }
        }

        Interlocked.Increment(ref _tickCount);
        return failed;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_options.TickIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                long nowMs = Environment.TickCount64;
                try
                {
                    TickOnce(nowMs);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // ★ 本拍整体炸了（调度项之外的异常）：作废这一拍，循环不死。
                    Interlocked.Increment(ref _failedTicks);
                    _log.Warn(
                        $"[EventLoop] tick failed, this tick discarded (loop stays alive): " +
                        $"{exception.GetType().Name}: {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }
}

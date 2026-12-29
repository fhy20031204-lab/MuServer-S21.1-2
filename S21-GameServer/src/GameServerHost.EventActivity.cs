using System.Buffers.Binary;

namespace MuServer.GameServer;
/// <summary>入场拒绝原因（原版每类拒绝都是**裸 return 不回帧**或回一条状态帧，
/// 本仓先把「为什么没放进去」记成可断言的值；具体回帧形状仍待取证 ⇒ 不外发）。</summary>
internal enum EventEntryReject
{
    None = 0,
    /// <summary>活动不在可入场阶段（Blank/Empty/Start/Clean 都算不可进，只有 Stand/Start 之前那档能进）。</summary>
    WrongPhase,
    /// <summary>场上人数已达 <c>BloodCastleMaxUser</c>。</summary>
    Full,
    /// <summary>今日入场次数已达上限（上限值来自配置，配 0 ⇒ 不拦）。</summary>
    DailyLimitReached,
    /// <summary>限次还没从 DS 取回来 —— <b>不放行</b>（拿「没查到」当「没用过」就是复制入场次数）。</summary>
    EntryCountUnknown,
    /// <summary>
    /// ★ 该族的 Event.dat 运行期开关关着 —— 原生入口腿有这一支
    /// （<c>0x1402D35C0</c> L41 <c>if ( !dword_1444D4CB4 && dword_1444D42C0 == 1 )</c>），
    /// 单列出来是为了让「是配置拦的、不是排期拦的」可断言。判据见 <see cref="EventEnableGate"/>。
    /// </summary>
    SwitchOff,
}

/// <summary>
/// ★ G-29 的一种活动闭环控制器（阶段 / 入场限次 / 日清 / 异常退出 / 落库）。
///
/// <para><b>为什么先做这一件</b>：总账对 G-29 的验收写死了「配置/持久化不是玩法，先做**一种**活动的
/// 阶段、入场限次、日清、异常退出、奖励和落库完整链」。本类把前五条做成一条真的链，
/// 奖励那一腿复用已经全通的 <c>EventItemBag</c> 发奖出口（<see cref="GameServerHost.EventItemBag"/>），
/// 不在这里再造第二套发奖。</para>
///
/// <para><b>数值一律注入，不写死</b>：开战时刻、等待期分钟数、人数上限、每日上限
/// 在 S21 部署件里都<b>没有</b>对应实值（BC 的时刻来自活动自己的 <c>.txt</c>，该件不在仓库；
/// <c>BloodCastleMaxUser</c> 等键在 <c>EventInfoTable</c> 里是 0）。
/// ⇒ 本仓实现的是<b>机制</b>，数值等真件到位再填；拿猜测填常数正是这个仓库最贵的错法。</para>
///
/// <para>★ <b>但「这一族到底开没开」不是注入</b>：那一个判据在原版有实值、有直证
/// （<c>0x1403D8CE0</c> 八段 <c>SetState BLANK</c>，见 <see cref="EventEnableGate"/>），
/// 所以 <see cref="_enableFamily"/> 非空时本控制器<b>读 Event.dat</b>，
/// 关掉就恒 <see cref="EventPhase.Blank"/>。部署件上血堡那键不存在 ⇒ 值 0 ⇒ 恒关，
/// 与厂商「<c>BloodCastleEvent</c> 不打开」的现网表现一致，但这一次是<b>数据决定的</b>，
/// 不是我们没接。</para>
/// </summary>
internal sealed class EventActivityController
{
    private readonly EventSchedule _schedule;
    private readonly EventStateStore _state;
    private readonly ServerLog _log;

    /// <summary>0 = 不设每日上限（原版没配就是不拦，不能自己加码成「默认 1 次」）。</summary>
    private readonly int _dailyEntryLimit;
    private readonly int _maxUsers;
    private readonly int _standLeadMinutes;
    private readonly byte _entryEventType;

    /// <summary>受哪一族的 Event.dat 运行期开关门控；<c>null</c> = 本控制器不代表任何有开关的活动族。</summary>
    private readonly EventEnableFamily? _enableFamily;

    /// <summary>上一拍的门控裁决 —— 只在<b>变化</b>那一拍打日志，否则 1s 事件层会把日志刷满。</summary>
    private EventEnableVerdict _lastEnableVerdict = EventEnableVerdict.Enabled;

    private readonly object _sync = new();
    private readonly HashSet<long> _occupancy = [];
    private long _openedAtTicks;
    private DateTime _nextStartLocal = DateTime.MinValue;
    private EventScheduleSlot _nextSlot;

    /// <summary>
    /// Clean 一档的逐人清场出口（原版 <c>sub_1402D0610</c>：14B 帧 + <c>sub_1404AD190(obj,504)</c>）。
    /// 参数 = 角色索引；返回 <c>true</c> = 已找到在线对象并发出清场动作。
    /// <c>null</c> = 未接线（仅清本地占位，不伪造传送）。
    /// </summary>
    internal Func<long, bool>? CleanupParticipant { get; set; }

    /// <summary>
    /// <param name="entryEventType">DS <c>0xEC</c> 的 EventType 列号（0 = EntryBloodCastle）。
    /// 顺序必须与 DS 侧 <c>EntryColumns</c> 一致，写错就把次数记到别的活动上。</param>
    /// <param name="enableFamily">受哪一族的 Event.dat 开关门控（<see cref="EventEnableGate"/>）；
    /// <c>null</c> 只给「不代表任何有开关的活动族」的台架用例用 —— 生产接线必须传。</param>
    internal EventActivityController(
        ServerLog log,
        EventStateStore state,
        EventSchedule schedule,
        byte entryEventType,
        int dailyEntryLimit,
        int maxUsers,
        int standLeadMinutes,
        EventEnableFamily? enableFamily = null)
    {
        _log = log;
        _state = state;
        _schedule = schedule;
        _entryEventType = entryEventType;
        _dailyEntryLimit = Math.Max(0, dailyEntryLimit);
        _maxUsers = Math.Max(0, maxUsers);
        _standLeadMinutes = Math.Max(0, standLeadMinutes);
        _enableFamily = enableFamily;
        Phase = EventPhase.Blank;
    }

    /// <summary>当前阶段。</summary>
    internal EventPhase Phase { get; private set; }

    /// <summary>
    /// 本拍的门控裁决（<c>null</c> = 本控制器不受 Event.dat 开关门控）。
    /// 台架用它断言「阶段是被<strong>配置</strong>按住的，不是被排期按住的」。
    /// </summary>
    internal EventEnableVerdict? EnableVerdict { get; private set; }

    /// <summary>门控裁决的出处（键名/槽号/伪码行），供日志与断言复用。</summary>
    internal string? EnableWhy { get; private set; }

    /// <summary>当前这场战斗类型（原版 1/2/3；Blank 时为 0）。</summary>
    internal int BattleType { get; private set; }

    /// <summary>场上人数（本拍观察值，供台架断言）。</summary>
    internal int OccupantCount
    {
        get { lock (_sync) { return _occupancy.Count; } }
    }

    /// <summary>下一场的开战时刻（本地）；无排期 ⇒ <see cref="DateTime.MinValue"/>。</summary>
    internal DateTime NextStartLocal
    {
        get { lock (_sync) { return _nextStartLocal; } }
    }

    /// <summary>
    /// 一拍的阶段推进 —— 原版是统一事件 tick（<c>0x1404A27C0</c>，1s 节流）里逐域调过去，
    /// 不是每活动自己起线程。本仓挂在 <see cref="EventLoop"/> 的事件层上。
    /// </summary>
    /// <returns>本拍阶段。</returns>
    internal EventPhase Tick(DateTime now)
    {
        lock (_sync)
        {
            // ★ 第一道门是**配置**，不是排期：原版 0x1403D8CE0 对每一族先读它自己的 Event.dat 槽，
            //   关着就恒 SetState BLANK（连该域的清理 routine 都不进）。排期再漂亮也不放行。
            if (_enableFamily is { } family)
            {
                EventEnableResult gate = EventEnableGate.Evaluate(family, EventInfoTable.Current);
                EnableVerdict = gate.Verdict;
                EnableWhy = gate.Why;
                if (gate.Verdict != _lastEnableVerdict)
                {
                    _lastEnableVerdict = gate.Verdict;
                    _log.Info($"[EventActivity] 门控（{family}）：{gate.Why}");
                }

                if (gate.Verdict == EventEnableVerdict.Disabled)
                {
                    // 只把阶段按住；**不**清在场名单 —— 原生那一段 else 支只有「状态位写 0 + 打 BLANK 日志」，
                    // 没有把人摘掉的动作 ⇒ 这里也不替它补一个没证的清理。
                    _openedAtTicks = 0;
                    SetPhase(EventPhase.Blank, 0);
                    return Phase;
                }
            }
            else
            {
                EnableVerdict = null;
            }

            if (!_schedule.HasSlots)
            {
                SetPhase(EventPhase.Blank, 0);
                return Phase;
            }

            // 没解过、或这一场已经过完 ⇒ 重新求「最小的大于现在的未来时刻」。
            if (_nextStartLocal == DateTime.MinValue
                || now >= _nextStartLocal.AddMinutes(_nextSlot.DurationMinutes
                    + Math.Max(1, _nextSlot.CloseMinutes)))
            {
                if (!_schedule.TryNextStart(now, out _nextStartLocal, out _nextSlot))
                {
                    SetPhase(EventPhase.Blank, 0);
                    return Phase;
                }

                _log.Info($"[EventActivity] Sync Start Time. [{EventSchedule.MinutesRemaining(now, _nextStartLocal)}] "
                    + $"min remain（下一场 {now:yyyy-MM-dd HH:mm} → {_nextStartLocal:yyyy-MM-dd HH:mm} "
                    + $"battleType={_nextSlot.BattleType}）");
            }

            bool wasOpen = _openedAtTicks != 0;
            EventPhase next = _schedule.PhaseAt(now, _nextStartLocal, _nextSlot, _standLeadMinutes);
            SetPhase(next, next == EventPhase.Blank ? 0 : _nextSlot.BattleType);

            // 阶段时钟用**注入的 now**，不用墙钟 —— 否则台架没法把「进入 Start」这件事钉在一个确定时刻上。
            if (next == EventPhase.Start)
            {
                _openedAtTicks = now.Ticks;
            }
            else if (next is EventPhase.Blank or EventPhase.Clean)
            {
                _openedAtTicks = 0;
            }

            // Clean 一档收场：只摘在场的人，阶段留在 Clean —— 否则 Clean 一拍都看不见，
            // 而原版这一档本来就是「清场」而非「已清零」（SetState BLANK 是另一支：LeaveAll）。
            if (next == EventPhase.Clean && wasOpen)
            {
                ClearOccupancy("阶段收尾");
            }

            return Phase;
        }
    }

    private void ClearOccupancy(string reason)
    {
        long[] participants;
        lock (_sync)
        {
            participants = _occupancy.ToArray();
            _occupancy.Clear();
        }

        int cleaned = 0;
        int failed = 0;
        foreach (long characterIndex in participants)
        {
            if (CleanupParticipant?.Invoke(characterIndex) == true) { cleaned++; }
            else { failed++; }
        }

        if (participants.Length > 0)
        {
            _log.Info($"[EventActivity] 清场（{reason}）：撤下 {participants.Length} 名在场角色"
                + $"，清场动作成功 {cleaned}、离线/未接线 {failed}");
        }
    }

    private void SetPhase(EventPhase phase, int battleType)
    {
        if (Phase == phase && BattleType == battleType)
        {
            return;
        }

        _log.Info($"[EventActivity] 阶段 {Phase} → {phase}（battleType={battleType}）");
        Phase = phase;
        BattleType = battleType;
    }

    /// <summary>状态槽里某角色某活动列的键。带 DayTag ⇒ 会被 <see cref="RollDay"/> 清掉。</summary>
    private static string EntryKey(long characterIndex, byte eventType)
        => $"event.entry.{characterIndex:X8}.{eventType}";

    /// <summary>DS 0xEC/00 回包里该活动的已用次数入账（八列取第 <c>eventType</c> 列）。</summary>
    internal void ApplyEntryCounts(long characterIndex, byte[] counts)
    {
        if (counts.Length <= _entryEventType)
        {
            _log.Warn($"[EventActivity] 0xEC 回程列数 {counts.Length} 容不下 EventType={_entryEventType}"
                + " ⇒ 不落账（列序两侧必须一致）");
            return;
        }

        _state.Set(EntryKey(characterIndex, _entryEventType), counts[_entryEventType],
            EventStateLifetime.Persistent, dayTag: DateOnly.FromDateTime(DateTime.Now));
    }

    /// <summary>该角色今日的已用次数；<b>没查过 ⇒ null</b>（调用方须按 <see cref="EventEntryReject.EntryCountUnknown"/> 处理）。</summary>
    internal byte? PeekEntryCount(long characterIndex)
        => _state.TryGet<byte>(EntryKey(characterIndex, _entryEventType), out byte used) ? used : null;

    /// <summary>
    /// 入场判定。<b>纯判定，不落账</b> —— 落账要等传送真的成功，故由 <see cref="CommitEntry"/> 记账。
    /// </summary>
    internal EventEntryReject EvaluateEntry(long characterIndex)
    {
        lock (_sync)
        {
            // 入口腿**当场重读**开关，不等下一拍 Tick —— 原型的入口 handler 就是在请求里直接读那个全局
            // （<c>0x1402D35C0</c> L41）。用「上一拍的缓存」放行会晚一秒，用「当场读」才是同一判据。
            if (_enableFamily is { } family)
            {
                EventEnableResult gate = EventEnableGate.Evaluate(family, EventInfoTable.Current);
                EnableVerdict = gate.Verdict;
                EnableWhy = gate.Why;
                if (gate.Verdict == EventEnableVerdict.Disabled)
                {
                    return EventEntryReject.SwitchOff;
                }
            }

            if (Phase is not (EventPhase.Stand or EventPhase.Start))
            {
                return EventEntryReject.WrongPhase;
            }

            if (_maxUsers > 0 && _occupancy.Count >= _maxUsers)
            {
                return EventEntryReject.Full;
            }
        }

        if (_dailyEntryLimit > 0)
        {
            byte? used = PeekEntryCount(characterIndex);
            if (used is null)
            {
                return EventEntryReject.EntryCountUnknown;
            }

            if (used.Value >= _dailyEntryLimit)
            {
                return EventEntryReject.DailyLimitReached;
            }
        }

        return EventEntryReject.None;
    }

    /// <summary>
    /// 入场成功记账：占位 + 次数 +1，并给出要发给 DS 的 <c>0xEC/01</c> 落库帧。
    /// <para>★ DS 侧 0xEC/01 <b>没有回帧</b> ⇒ 「发出」不等于「落库」，这里只把帧交回调用方提交，
    /// 不在本仓把它记成已确认。</para>
    /// </summary>
    internal byte[] CommitEntry(long characterIndex, string characterName)
    {
        byte next;
        int correlation;
        lock (_sync)
        {
            _occupancy.Add(characterIndex);

            // ★ 占位与「已用次数 +1」必须落在同一临界区。此前读与写各拿一次锁，两条并发入场会读到
            //   同一个 used 并都写回 used+1 ⇒ 日限次被吞掉一次，玩家实际能多进一次。
            //   取号同样在锁内：`++_saveCorrelation` 不是原子操作，锁外自增会让两帧带同一个关联号，
            //   DS 回程按号对账时就分不清是谁的落库。
            byte used = PeekEntryCount(characterIndex) ?? 0;
            next = (byte)Math.Min(byte.MaxValue, used + 1);
            _state.Set(EntryKey(characterIndex, _entryEventType), next,
                EventStateLifetime.Persistent, dayTag: DateOnly.FromDateTime(DateTime.Now));
            correlation = ++_saveCorrelation;
        }

        return EventEntryLimitProtocol.BuildSaveRequest(
            characterIndex, characterName, _entryEventType, next, correlation);
    }

    private int _saveCorrelation;

    /// <summary>该角色离开（正常退出/掉线/换服都走这里）—— 只清占位，<b>不</b>退次数（次数是「用过」的事实）。</summary>
    internal void Leave(long characterIndex)
    {
        lock (_sync)
        {
            _occupancy.Remove(characterIndex);
        }
    }

    /// <summary>
    /// ★ 异常退出/一键清零 —— 对应原版 <c>0x1403D8CE0</c>（444 行）对各活动域逐个打
    /// <c>SetState BLANK</c> 并把场清掉。进程关停、GM 强清、活动被配置关掉都走这一支。
    /// </summary>
    internal void LeaveAll(string reason)
    {
        int cleared;
        lock (_sync)
        {
            cleared = _occupancy.Count;
            _occupancy.Clear();
            SetPhase(EventPhase.Blank, 0);
            _nextStartLocal = DateTime.MinValue;
        }

        if (cleared > 0)
        {
            _log.Info($"[EventActivity] 一键清零（{reason}）：撤下 {cleared} 名在场角色 ⇒ SetState BLANK");
        }
    }

    /// <summary>
    /// ★ 日清 —— 只清<b>带日界标记</b>的限次槽，阶段机那类跨拍持久态不受影响。
    /// <para>原版语义两轨都记着：S16 <c>Game/EventManager.cpp:20</c> 是整表
    /// <c>MAP_CLEAR(event_enter_count_map)</c>；S21 DS 侧 <c>FUN_140044e10</c>（10s tick，
    /// <c>(hour&gt;22)&amp;&amp;(min&lt;59 || hour==0)</c>）是 <c>DELETE FROM EventEntryLimit</c>。
    /// 两者都是<b>全服按日界</b>粒度，不是「逐账号比 date 字段」。</para>
    /// </summary>
    /// <returns>清掉的限次槽数。</returns>
    internal int RollDay(DateOnly today)
    {
        int cleared = _state.RollDay(today);
        if (cleared > 0)
        {
            _log.Info($"[EventActivity] 日清 {today:yyyy-MM-dd}：撤下 {cleared} 个入场限次槽");
        }

        return cleared;
    }

    /// <summary>供宿主把「查限次」的读请求构出来（回显号由宿主自己发号并配对）。</summary>
    internal byte[] BuildEntryQuery(long characterIndex, int echo)
        => EventEntryLimitProtocol.BuildReadRequest(characterIndex, echo);

    /// <summary>本活动对应的 DS EventType 列号（宿主路由回程时按列取数）。</summary>
    internal byte EntryEventType => _entryEventType;

    /// <summary>控制器配置的门控族（<c>Family=None</c> ⇒ null，台架档）。</summary>
    internal EventEnableFamily? EnableFamily => _enableFamily;
}

/// <summary>
/// ★ G-29 的宿主接线：<c>EventLoop</c> 驱动 + 日清 + 0xEC 读腿/写腿 + 异常退出。
///
/// <para>旧账「EventLoop 无宿主驱动」到此结案 —— <c>EventLoop.cs</c> 那 805 行的状态槽 /
/// 调度表 / tick 围栏此前<b>零调用者</b>（连自测都没有）。本档把它挂进
/// <see cref="GameServerHost.RunAsync"/> 的循环等待面，并按原版「统一事件 tick 1s 节流」
/// （<c>0x1404A27C0</c>，由 worker <c>0x14035EB30 case 4</c> 驱动）注册事件层调度项。</para>
///
/// <para><b>默认仍然是不开</b>：<see cref="EventLoopOptions.Enabled"/> 由 ini
/// <c>[EventLoop] Enabled</c> 决定，活动数值由 <c>[EventActivity]</c> 注入 ⇒
/// 不接配置就等于不跑，与原样部署的现网行为一致（部署件里 <c>BloodCastleEvent = 0</c> 本就是厂商关掉）。</para>
/// </summary>
internal sealed partial class GameServerHost
{
    internal EventActivityController? EventActivity;

    private EventLoop? _eventLoop;
    private EventStateStore? _eventActivityState;
    private DateOnly _eventRolledDay = DateOnly.MinValue;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, EventEntryPending> _eventEntryPending = new();
    private int _eventEntryCorrelation;

    /// <summary>
    /// 装载 <c>[EventActivity]</c> 并建控制器。数值缺失 ⇒ <b>不建</b>（活动恒不跑），
    /// 而不是拿默认值凑一个能跑的空壳。
    /// </summary>
    private void LoadEventActivity(string configPath)
    {
        IniDocument ini = IniDocument.Load(configPath);
        const string section = "EventActivity";
        if (ini.GetInt32(section, "Enabled", 0) == 0)
        {
            _log.Info("[EventActivity] 配置 [EventActivity] Enabled=0 ⇒ 不建活动控制器"
                + "（时刻/上限/日限缺件时宁可不跑，也不拿猜测常数凑玩法）");
            return;
        }

        var slots = new List<EventScheduleSlot>();
        bool cleanupBloodCastle = false;
        // 等待期先按配置取，件侧兜底在下面（运营显式写了就用运营的，没写才用件里的 WarningTime）。
        int standLeadMinutesFromConfig = ini.GetInt32(section, "StandLeadMinutes", 0);
        string standLeadSource = "ini StandLeadMinutes";
        // ★ 门控族：默认 BloodCastle（与默认 EntryEventType=0 = EntryBloodCastle 同一族）。
        //   写错族名 ⇒ 不建控制器，而不是「猜一个」——猜错就是拿别的活动的开关放行这条链。
        //   显式写 None ⇒ 关掉门控，仅给「验收机制而不主张该活动开着」的台架用（原生没有这一档）。
        string familyRaw = ini.Get(section, "Family", EventEnableFamily.BloodCastle.ToString());
        EventEnableFamily? enableFamily = null;
        if (!string.Equals(familyRaw, "None", StringComparison.OrdinalIgnoreCase))
        {
            if (!EventEnableGate.TryParseFamily(familyRaw, out EventEnableFamily family))
            {
                _log.Warn($"[EventActivity] Family=\"{familyRaw}\" 不在 {nameof(EventEnableGate)} 的八族判据名单里"
                    + " ⇒ 不建控制器（族名决定读 Event.dat 哪一个键，猜不得）");
                return;
            }

            enableFamily = family;
        }
        else
        {
            _log.Warn("[EventActivity] Family=None ⇒ <b>不</b>受 Event.dat 运行期开关门控。"
                + "原生没有这一档：这一支只给「验收排期/限次机制、但不主张该活动真的开着」的台架用，"
                + "生产配置里别写 —— 写了就等于把 0x1403D8CE0 那道门拆了");
        }
        cleanupBloodCastle = enableFamily == EventEnableFamily.BloodCastle;

        // 排期串：`1-2-3@20:00=60#1` 形式，多场用 '|' 分隔；星期用 1..7（周一=1，同原版 wDay 口径）。
        string scheduleText = ini.Get(section, "Schedule", string.Empty);
        foreach (string entry in scheduleText
                     .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryParseScheduleSlot(entry, out EventScheduleSlot slot))
            {
                _log.Warn($"[EventActivity] 排期条目非法 ⇒ 丢掉这一条：\"{entry}\""
                    + "（期望 ⟨日⟩@⟨时:分⟩=⟨分钟⟩#⟨战斗类型⟩，日用 '-' 分隔，周一=1…周日=7）");
                continue;
            }

            slots.Add(slot);
        }

        // ★ 2026-11-02 G-29：ini 没写 Schedule ⇒ 用<b>本族自己的件</b>供排期（R171 血堡 / R172 BossBattle）。
        //   显式 Schedule 仍然优先：运营覆盖件是原生的常态，反过来让件盖住运营配置就说不清了。
        string scheduleSource = "ini [EventActivity] Schedule";
        if (slots.Count == 0)
        {
            // Family=None 是台架档（原生没有这一档），沿默认族 BloodCastle 的口径取件。
            EventEnableFamily fileFamily = enableFamily ?? EventEnableFamily.BloodCastle;
            if (fileFamily == EventEnableFamily.BloodCastle) { cleanupBloodCastle = true; }
            if (TryBuildFileSchedule(fileFamily, out List<EventScheduleSlot> fileSlots,
                    out int fileStandLead, out string fileSource))
            {
                slots.AddRange(fileSlots);
                scheduleSource = fileSource;

                // 等待期同理：运营没显式写 StandLeadMinutes 时用件里的 WarningTime。
                if (string.IsNullOrWhiteSpace(ini.Get(section, "StandLeadMinutes", string.Empty)))
                {
                    standLeadMinutesFromConfig = fileStandLead;
                    standLeadSource = $"件 WarningTime={fileStandLead}min";
                }
            }
            else
            {
                _log.Warn($"[EventActivity] ini 无 Schedule 且族 {fileFamily} 没有可用的件侧排期"
                    + "（件未入库 / 该族件面尚未建模 ⇒ 不猜时刻）");
            }
        }

        if (slots.Count == 0)
        {
            _log.Warn("[EventActivity] Enabled=1 但 Schedule 一条都没解析出来 ⇒ 不建控制器（不跑空表）");
            return;
        }

        _eventActivityState = new EventStateStore();
        EventActivity = new EventActivityController(
            _log, _eventActivityState, new EventSchedule(slots),
            entryEventType: (byte)ini.GetInt32(section, "EntryEventType", 0),
            dailyEntryLimit: ini.GetInt32(section, "DailyEntryLimit", 0),
            maxUsers: ini.GetInt32(section, "MaxUsers", 0),
            standLeadMinutes: standLeadMinutesFromConfig,
            enableFamily: enableFamily);
        // ★ G-29 收场清场：只给血堡接原生 SetState_EMPTY 的 14B + Gate 504；
        //   BossBattle 有自己的收场执行体，不能共用血堡的出口。
        //   Family=None 只用于台架关掉 Event.dat 门；若排期仍来自 BloodCastle.dat，清场仍接同一出口。
        if (cleanupBloodCastle)
        {
            EventActivity.CleanupParticipant = CleanupBloodCastleParticipant;
        }
        string gateText = enableFamily is { } gated
            ? $"{gated} ⇒ {EventEnableGate.Evaluate(gated, EventInfoTable.Current).Why}"
            : "None ⇒ 不受件门控（台架档）";
        _log.Info($"[EventActivity] 已建控制器：族={gateText} 槽={slots.Count} 排期来源={scheduleSource}"
            + $" 日限={ini.GetInt32(section, "DailyEntryLimit", 0)}"
            + $" 人数上限={ini.GetInt32(section, "MaxUsers", 0)}"
            + $" 等待期={standLeadMinutesFromConfig}min（{standLeadSource}）");
    }

    /// <summary>
    /// ★ 件侧排期生产者（族 → 件）。当前只有两族有件：<see cref="EventEnableFamily.BloodCastle"/>
    /// （<c>BloodCastle.dat</c>，R171）与 <see cref="EventEnableFamily.BossBattle"/>
    /// （<c>BossBattleEvent.xml</c>，R172）。
    /// <para><b>其余六族返回 false 是有意的</b>：它们的件在厂商包里存在
    /// （<c>DevilSquare.dat</c> / <c>CastleDeepEvent.dat</c> / <c>ChaosCastleSurvival.dat</c> …，
    /// 见总账 §二「分节件族」行），但<b>本仓尚未逐件定列语义与消费者</b> ⇒
    /// 宁可不建控制器，也不拿「节号大概是这样」的猜测供时刻。加一族 = 同批把件导入 + 类型化 +
    /// 消费腿落地，三件不齐就不接。</para>
    /// </summary>
    internal static bool TryBuildFileSchedule(EventEnableFamily family,
        out List<EventScheduleSlot> slots, out int standLeadMinutes, out string source)
    {
        slots = [];
        standLeadMinutes = 0;
        source = string.Empty;

        switch (family)
        {
            case EventEnableFamily.BloodCastle when BloodCastleEventTable.Current.IsLoaded:
            {
                BloodCastleEventTable bc = BloodCastleEventTable.Current;
                slots.AddRange(bc.BuildScheduleSlots(BloodCastleEventTable.UntieredBattleType));
                standLeadMinutes = bc.WarningTime;
                source = $"件 {bc.SourcePath}（Event={bc.EventTime}min 作进行时长）";
                return slots.Count > 0;
            }
            case EventEnableFamily.BossBattle when BossBattleEventTable.Current.IsLoaded:
            {
                BossBattleEventTable bb = BossBattleEventTable.Current;
                slots.AddRange(bb.BuildScheduleSlots(BossBattleEventTable.UntieredBattleType));
                standLeadMinutes = bb.WarningTime;
                source = $"件 {bb.SourcePath}（Event={bb.EventTime}min 作进行时长）";
                return slots.Count > 0;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// 排期条目解析：<c>days@HH:MM=duration#battleType</c>。
    /// 纯函数，供自测逐条钉住（不接受任何「看起来差不多」的宽松写法）。
    /// </summary>
    internal static bool TryParseScheduleSlot(string raw, out EventScheduleSlot slot)
    {
        slot = default;
        int at = raw.IndexOf('@');
        int eq = raw.IndexOf('=');
        int hash = raw.IndexOf('#');
        if (at <= 0 || eq <= at || hash <= eq)
        {
            return false;
        }

        string[] dayTokens = raw[..at].Split('-',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var days = new HashSet<DayOfWeek>();
        foreach (string token in dayTokens)
        {
            // 周一=1 … 周日=7 ⇒ DayOfWeek(0=Sunday)。
            if (!int.TryParse(token, out int n) || n is < 1 or > 7)
            {
                return false;
            }

            days.Add((DayOfWeek)(n % 7));
        }

        string[] clock = raw[(at + 1)..eq].Split(':');
        if (clock.Length != 2 || !int.TryParse(clock[0], out int hour) || !int.TryParse(clock[1], out int minute)
            || hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            return false;
        }

        if (!int.TryParse(raw[(eq + 1)..hash], out int duration) || duration <= 0
            || !int.TryParse(raw[(hash + 1)..], out int battleType) || battleType <= 0)
        {
            return false;
        }

        slot = new EventScheduleSlot(days, hour, minute, duration, battleType);
        return slot.IsValid;
    }

    /// <summary>
    /// 建并启动 <c>EventLoop</c>，注册三个事件层调度项：阶段推进、日清、状态槽过期清理。
    /// <para>★ 启动与否仍由 ini <c>[EventLoop] Enabled</c> 决定（<see cref="EventLoop.Start"/>
    /// 在未启用时只落一条 INFO 就返回）。这里<b>不</b>替配置打开它。</para>
    /// </summary>
    private void StartEventLoop(string configPath, CancellationToken cancellationToken)
    {
        EventLoopOptions options = EventLoopOptions.Load(configPath, _log);
        var loop = new EventLoop(_log, options, state: _eventActivityState);
        // ★ Register 的默认是 enabled=false（「注册 ≠ 会跑」是这套骨架的硬规矩）⇒ 这里显式打开，
        //   但仍受两道更外层的门：EventLoopOptions.Enabled（ini [EventLoop] Enabled）与
        //   EventActivity 是否为 null（[EventActivity] Enabled=0 ⇒ 不建控制器 ⇒ 调度项跑了也不做事）。
        loop.Table.Register("EventActivityPhase",
            TimeSpan.FromMilliseconds(EventLoopOptions.EventTierIntervalMs), TickEventActivity, enabled: true);
        loop.Table.Register("EventActivityDayRoll",
            TimeSpan.FromMilliseconds(EventLoopOptions.EventTierIntervalMs), RollEventDayIfNeeded, enabled: true);
        loop.Table.ApplyConfig(options, _log);
        _eventLoop = loop;
        loop.Start(cancellationToken);
    }

    private void TickEventActivity()
    {
        if (EventActivity is not { } activity)
        {
            return;
        }

        activity.Tick(DateTime.Now);
    }

    /// <summary>
    /// Blood Castle 收场移动门 —— 原版 <c>sub_1402D0610</c> 对 50 槽逐个调
    /// <c>sub_1404AD190(obj, 504)</c>；Gate.xml 的 504 = Map 79 的出口落点。
    /// </summary>
    internal const int BloodCastleExitGate = 504;

    /// <summary>
    /// 原版 <c>sub_1402D0610</c> 逐人发的 14B 帧：
    /// <c>v33=3777 (C1 0E) / v34=667 / v35=0 / v36=-1</c>；末字节是原版栈填充，本仓写 0 并登记。
    /// </summary>
    internal static byte[] BuildBloodCastleCleanupFrame()
    {
        var frame = new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, 3777);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2), 667);
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(10), 0);
        frame[12] = 0xFF;
        return frame;
    }

    /// <summary>
    /// Clean 一档的清场出口：按角色索引找在线会话 → 发 14B 帧 → <see cref="MapMoveEngine.MoveGate"/> 504。
    /// 找不到在线对象（已掉线/未选角/对象不存在）⇒ 返回 false，不伪造传送。
    /// </summary>
    private bool CleanupBloodCastleParticipant(long characterIndex)
    {
        if (_clientListener is null)
        {
            return false;
        }

        foreach (int sessionId in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(sessionId, out ClientSession? session) || session is null
                || session.IsClosing || session.State != SessionState.InGame)
            {
                continue;
            }

            if (!TryGetSelectedCharacterIndex(session, out long selected) || selected != characterIndex)
            {
                continue;
            }

            if (_objectTable?.GetUser(session.Id) is not { } user)
            {
                return false;
            }

            _ = SendToClientAsync(session, BuildBloodCastleCleanupFrame());
            MapMoveEngine.MoveGate(user, BloodCastleExitGate);
            return true;
        }

        return false;
    }

    /// <summary>
    /// ★ 日清触发 —— 原版 DS 侧那条 10s 环的判据是 <c>(hour &gt; 22) &amp;&amp; (min &lt; 59 || hour == 0)</c>
    /// 的「跨日界一次」。本仓按<b>日期变了没变</b>来判，比按小时判更不容易在一日内重复清。
    /// </summary>
    private void RollEventDayIfNeeded()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        if (_eventRolledDay == today)
        {
            return;
        }

        DateOnly previous = _eventRolledDay;
        _eventRolledDay = today;
        if (previous == DateOnly.MinValue)
        {
            // 进程刚起来：只记今天，不清 —— 首拍就清会把「本进程还没查过」误当成跨日。
            return;
        }

        EventActivity?.RollDay(today);
    }

    /// <summary>一拍的可见入口（自测与宿主共用；不依赖 <c>EventLoop</c> 是否被配置打开）。</summary>
    internal void TickEventActivityOnce(DateTime now) => EventActivity?.Tick(now);

    /// <summary>
    /// 选角成功后查这个角色的入场限次（DS <c>0xEC/00</c>）。
    /// <para>★ 按总账 §三 的读腿约束：请求绑 <b>会话 + 账号 + 角色名 + 独立关联号</b>，
    /// 断线/换角的迟到回包一律作废，不得覆盖新状态。</para>
    /// </summary>
    internal void TryQueryEventEntryLimit(ClientSession session, ReadOnlySpan<byte> selectReply)
    {
        if (EventActivity is not { } activity || session.IsClosing
            || session.State != SessionState.InGame
            || selectReply.Length < MuServer.Protocol.CharacterWireLayout.CharacterIndex + sizeof(long)
            || string.IsNullOrWhiteSpace(session.AccountId) || string.IsNullOrWhiteSpace(session.CharacterName))
        {
            return;
        }

        long characterIndex = BinaryPrimitives.ReadInt64LittleEndian(
            selectReply.Slice(MuServer.Protocol.CharacterWireLayout.CharacterIndex, sizeof(long)));
        if (characterIndex == -1)
        {
            return;
        }

        if (!_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) || ds is null || !ds.Connected)
        {
            _log.Info($"[EventActivity] session={session.Id}: DataServer 不可用 ⇒ 限次不查"
                + "（入场判定会按 EntryCountUnknown 拦，不把「没查到」当「没用过」）");
            return;
        }

        int echo = Interlocked.Increment(ref _eventEntryCorrelation);
        lock (session.ActionSync)
        {
            // ★ 挂起项按**关联号**索引，不按会话号：DS 回程只带得到回显槽，会话号要由回显反查。
            _eventEntryPending[echo] = new EventEntryPending(
                session.Id, session.SessionToken, session.AccountId, session.CharacterName, characterIndex);
        }

        if (!ds.TrySendToUpstream(activity.BuildEntryQuery(characterIndex, echo)))
        {
            _eventEntryPending.TryRemove(echo, out _);
            _log.Warn($"[EventActivity] session={session.Id}: 0xEC/00 未能提交 ⇒ 撤下挂起项");
        }
    }

    private sealed record EventEntryPending(
        int SessionId, long Token, string AccountId, string CharacterName, long CharacterIndex);

    /// <summary>
    /// 消费 DS <c>0xEC/00</c> 回程：按关联号取回挂起项，再核「会话仍在、令牌/账号/角色名都对得上」。
    /// <para>★ 断线/换角/迟到的回包一律丢弃，绝不写入新状态的限次（总账 §三 的读腿约束）。</para>
    /// </summary>
    internal bool TryHandleEventEntryLimitReply(ReadOnlySpan<byte> raw)
    {
        if (EventActivity is not { } activity || !EventEntryLimitProtocol.IsReadReply(raw))
        {
            return false;
        }

        int echo = EventEntryLimitProtocol.ReplyEcho(raw);
        if (!_eventEntryPending.TryRemove(echo, out EventEntryPending? pending) || pending is null)
        {
            // 不是我们的关联号 ⇒ 不认领，交给后续 handler / Census（0xEC 只有一个消费者）。
            return false;
        }

        if (EventEntryLimitProtocol.TryReadReply(raw, echo) is not { } counts)
        {
            return false;
        }

        if (_clientListener is null
            || !_clientListener.TryGetSession(pending.SessionId, out ClientSession? session)
            || session is null || session.IsClosing
            || session.SessionToken != pending.Token
            || !string.Equals(session.AccountId, pending.AccountId, StringComparison.Ordinal)
            || !string.Equals(session.CharacterName, pending.CharacterName, StringComparison.Ordinal))
        {
            _log.Warn($"[EventActivity] 0xEC/00 回程的会话身份与挂起时不符（断线/换角/迟到）"
                + $" session={pending.SessionId} ⇒ 丢弃，不入账");
            return true;
        }

        activity.ApplyEntryCounts(pending.CharacterIndex, counts);
        _log.Info($"[EventActivity] session={session.Id}: 入场限次入账 CharacterIndex={pending.CharacterIndex} "
            + $"EventType={activity.EntryEventType} 已用={counts[activity.EntryEventType]}");
        return true;
    }

    /// <summary>随宿主一起停；停之前先做「一键清零」那一支（原版 <c>0x1403D8CE0</c> 的等价物）。</summary>
    private async Task StopEventLoopAsync()
    {
        EventActivity?.LeaveAll("进程关停");
        if (_eventLoop is { } loop)
        {
            await loop.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 读一个「活动开关」槽的原版值：Common 侧四槽走 <c>GameServerConfig</c>
    /// （件 = <c>GameServerInfo - Common.dat</c>，装载器 <c>sub_14044FB10</c>），
    /// 其余一律走 <see cref="EventInfoTable.Current"/>（件 = <c>GameServerInfo - Event.dat</c>）。
    /// <para>★ 越出这两件槽区的请求 ⇒ <c>Get</c> 返回 0（关），不抛、也不猜。</para>
    /// </summary>
    internal int ReadEventSwitchSlot(int slot) => slot switch
    {
        EventSwitchListProtocol.MasterSlot => _config.EventInventorySwitch,   // 15715 EventInventorySwitch
        15727 => _config.BombHuntSwitch,                                     // dword_1444D4AAC
        15726 => _config.JewelBingoSwitch,                                   // dword_1444D4AA8
        15728 => _config.BallsAndCowsSwitch,                                 // dword_1444D4AB0
        _ => EventInfoTable.Current.Get(slot),                               // 15738..15947 = Event.dat
    };

    /// <summary>
    /// ★ DG <c>0x26</c> —— 活动开关清单推送（<c>sub_1403423F0 case 0x26 → sub_14035C4C0</c>）。
    /// 这是 <c>Event.dat</c>/<c>Common.dat</c> 那批开关的第一个<b>生产</b>消费者：
    /// 判据全在 <see cref="EventSwitchListProtocol"/>，本方法只做「认码 → 核身份 → 一次性 → 发帧」。
    /// <para><b>返回 true 的口径</b>：只要一级码是本 <c>0x26</c> 族就归本方法管，
    /// 被身份门拒掉也算「已处理」—— 不能让它掉进 <c>unsupported head</c> 那条 Warn 里，
    /// 那会把「拒了」洗成「没这码」。</para>
    /// </summary>
    internal bool TryHandleEventSwitchListRequest(ReadOnlySpan<byte> raw, UpstreamReplyProtocol.Header header)
    {
        if (header.Head != EventSwitchListProtocol.DgHeadEventInventory)
        {
            return false;
        }

        // 原版 case 0x26 的进场条件是封套 [6] == 0；非 0 的子码不属于这一支（本仓未取证 ⇒ 记账不猜)。
        if (raw.Length <= EventSwitchListProtocol.DgSubHeadOffset
            || raw[EventSwitchListProtocol.DgSubHeadOffset] != 0)
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.RejectedFrames);
            _log.Warn($"[EventSwitchList] DG 0x26 的 [6]={(raw.Length > 6 ? raw[6] : -1)} 非 0"
                + " ⇒ 不是 sub_14035C4C0 那一支，丢弃（原版同判据：只有 0 才进）");
            return true;
        }

        if (!CharacterOpsProtocol.TryParseDgIdentity(raw, out CharacterOpsProtocol.DgIdentity identity))
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.RejectedFrames);
            _log.Warn($"[EventSwitchList] DG 0x26 封套不足 32B 或非 0x38 起 ⇒ 取不到 [10]/[12]/[24] ⇒ 拒");
            return true;
        }

        if (_clientListener is null || !_clientListener.TryGetSession(identity.Session, out ClientSession? session)
            || session is null)
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.RejectedFrames);
            _log.Warn($"[EventSwitchList] DG 0x26 指向未知会话 {identity.Session} ⇒ 丢弃");
            return true;
        }

        // 原生五重门的后三条（空名 / 账号不一致 / socket 不对齐）。身份不符 ⇒ 与本仓 CharOps 同一处置：踢。
        if (!EventSwitchListProtocol.TryValidateEnvelope(
                raw, session.AccountId ?? string.Empty, session.SessionToken, out string reason))
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.RejectedFrames);
            _log.Warn($"[EventSwitchList] session={session.Id}: Invalid Account ⇒ {reason}");
            _clientListener.DropSession(session);
            return true;
        }

        if (session.EventSwitchListPushed)
        {
            // 原生 dword +321 已经是 1 ⇒ 整段直接跳过（第二次请求什么也不发）。
            _log.Info($"[EventSwitchList] session={session.Id}: 本会话已推过 ⇒ 再来的 0x26 不回任何帧"
                + "（原生 gObj+1284 一次性标记）");
            return true;
        }

        session.EventSwitchListPushed = true;   // ★ 先置位再发：与原生同序，零帧也算「已推过」。
        IReadOnlyList<byte[]> frames = EventSwitchListProtocol.BuildEnabledFrames(ReadEventSwitchSlot);
        if (frames.Count == 0)
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.MasterOffSkips);
            _log.Info($"[EventSwitchList] session={session.Id}: 主开关 EventInventorySwitch=0"
                + " ⇒ 一帧都不发（原生 v27=0 把十三支全按住）");
            return true;
        }

        foreach (byte[] frame in frames)
        {
            System.Threading.Interlocked.Increment(ref EventSwitchListProtocol.PushedFrames);
            _ = SendToClientAsync(session, frame);
        }

        var types = new System.Text.StringBuilder();
        foreach (byte[] frame in frames)
        {
            if (types.Length > 0)
            {
                types.Append(' ');
            }

            types.Append($"0x{frame[4]:X2}");
        }

        _log.Info($"[EventSwitchList] session={session.Id}: 按件推 {frames.Count} 帧 C1 08 A7 36 ⇒ {types}");
        return true;
    }

    // ================================================================
    //  客户端入场码 0x9A/00（wire 0x81）—— sub_1402D35C0 的帧层/门序
    // ================================================================

    /// <summary>
    /// ★ G-29 血堡客户端入场腿（一手 <c>sub_1402D35C0</c>，shard_013 全文 301 行）。
    ///
    /// <para><b>已接</b>：① L53 事件层开关；② 对象/类型/会话前缀门；③ <c>sub_1404B3950</c>
    /// 状态字门（与 BossBattle 腿同一个 <see cref="BossBattleProtocol.IsInterfaceBusy"/>）；
    /// ④ <c>[3] &lt; 8</c>、槽域 <c>[0,203] ∪ [236,238]</c>、券主码 {6674, 6703}；
    /// ⑤ 拒绝帧 <c>C1 04 C3 ⟨code⟩</c>（字面量 12780737 反解 + <c>BYTE3 = code</c>）。</para>
    ///
    /// <para><b>仍停在</b>：<c>byte_148AADB60/61</c> 两个「限次已装载/日限」全局本仓无生产者 ⇒
    /// 那一段整支跳过并计数；<c>dword_1444D42C0</c>（活动类型模式）未建模，v4==1 的实例服分支不认领；
    /// 门后的落点装配 = <c>sub_1402A52E0</c>（按记录取地图对象）+ <c>dword_140BD4E88[14*d]</c>
    /// 的 14 dword 落点记录（地图/x/y 下界/上界）+ **最多 50 次随机重试**（地形 &amp;4/&amp;8 门）
    /// + <c>sub_1403A3870</c> 真传送；该记录表的**数据来源与 <c>n0x3E7_1/2</c> 选择子未证**
    /// ⇒ 无法生成合法落点。与消息号 653 的语言目录一并缺承载 ⇒ <b>不传送、不发成功帧</b>。</para>
    /// </summary>
    private void HandleEventClientEntry(ClientSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < EventEntryLimitProtocol.ClientEntryMinLength)
        {
            EventEntryLimitProtocol.CountClientEntryParseFailure();
            _log.Warn($"[EventEntry] session {session.Id}: 0x9A 帧长 {packet.Length} < "
                + $"{EventEntryLimitProtocol.ClientEntryMinLength} ⇒ 静默（[3]/[4] 读不到）");
            return;
        }

        byte eventType = packet[3];
        byte slot = packet[4];
        EventEntryLimitProtocol.CountClientEntryParsed();

        // L53  if ( !dword_1444D4CB4 && dword_1444D42C0 == 1 ) return;
        //   dword_1444D4CB4 = Event.dat BloodCastleEvent（EventEnableGate 已登记）；
        //   dword_1444D42C0 = [GameServerInfo] IsInstanceServer（装载器 sub_14044FB10 a1+60880 一手）。
        //   ⇒ 只有「实例服且血堡关」才整支静默；普通 GS 即使血堡关也照常走门序（部署件 IsInstanceServer=0）。
        bool bloodCastleOn = EventEnableGate.Evaluate(EventEnableFamily.BloodCastle).Verdict
            == EventEnableVerdict.Enabled;
        if (EventEntryLimitProtocol.ClientEntrySwitchSilences(bloodCastleOn, _config.IsInstanceServer == 1))
        {
            EventEntryLimitProtocol.CountClientEntrySwitchOff();
            _log.Info($"[EventEntry] session {session.Id}: BloodCastleEvent=0 ∧ IsInstanceServer=1 ⇒ 原生整支不做事（无回帧）");
            return;
        }

        // n0x658F > 0x658F ⇒ return
        if ((uint)session.Id > 0x658F)
        {
            EventEntryLimitProtocol.CountClientEntryPrefixReject();
            return;
        }

        // *(DWORD*)(v6+24) != 3 ⇒ return —— 对象表只挂玩家像
        GameObject? user = ResolveUserObject(session);
        if (user is null)
        {
            EventEntryLimitProtocol.CountClientEntryPrefixReject();
            return;
        }

        // n6 = obj+128; (n6 != 1 && n6 != 6) ⇒ return
        int type = GetGoInt(user, "Type");
        if (type is not (1 or 6))
        {
            EventEntryLimitProtocol.CountClientEntryPrefixReject();
            return;
        }

        // *(char*)(v6+30) > 0 || *(BYTE*)(v6+3432) ⇒ return（signed char 差额同 BossBattle 腿登记）
        if (GetGoInt(user, "CloseCount") > 0 || GetGoInt(user, "MapServerMoveQuit") != 0)
        {
            EventEntryLimitProtocol.CountClientEntryPrefixReject();
            return;
        }

        // L59  sub_1404B3950(v8) == 1 ⇒ 与后三条并成同一支：BYTE3 = 1，回 C1 04 C3 01
        if (BossBattleProtocol.IsInterfaceBusy(session.InterfaceWord))
        {
            EventEntryLimitProtocol.CountClientEntryBusyReply();
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeBadSlotOrTicket,
                $"obj+1164 InterfaceWord=0x{session.InterfaceWord:X8} 命中 sub_1404B3950");
            return;
        }

        // n8 = packet[3]; n8 >= 8 ⇒ 同一支
        // (u8)(slot+52) <= 0x1F ∨ slot >= 0xEF ⇒ 同一支
        if (eventType >= EventEntryLimitProtocol.ClientEntryEventTypeCount
            || !EventEntryLimitProtocol.IsClientEntrySlotAllowed(slot))
        {
            EventEntryLimitProtocol.CountClientEntryMalformedReply();
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeBadSlotOrTicket,
                $"eventType={eventType} slot={slot} 越出类型域 [0,8) / 槽域 [0,203]∪[236,238]");
            return;
        }

        // 券：itemId = *(u16*)(obj+1176 + 312*slot + 6)，必须 ∈ {6674, 6703}
        ItemSlot[]? inventory = session.Inventory;
        int itemIndex = inventory is not null && slot < inventory.Length && inventory[slot] is { } item
            ? item.ItemIndex
            : ItemSlot.ItemIndexEmpty;
        if (itemIndex != EventEntryLimitProtocol.ClientEntryTicketLegacy
            && itemIndex != EventEntryLimitProtocol.ClientEntryTicket)
        {
            EventEntryLimitProtocol.CountClientEntryNoTicketReply();
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeBadSlotOrTicket,
                $"槽 {slot} 主码 {itemIndex} 不是入场券 6674/6703");
            return;
        }

        // if (byte_148AADB60) { !obj+4036 ⇒ 消息653+code11；+4028 >= byte_148AADB61 ⇒ code11 }
        //   两个全局没有生产者（DS 的限次读腿只到控制器字典）⇒ 整段跳过并计数，不伪造 4036/4028。
        EventEntryLimitProtocol.CountClientEntryLimitGateSkipped();

        // ★ G-29 实例服真入场腿（IsInstanceServer=1）：档位 → 扣券 → 成功帧 → Gate 传送 → CommitEntry。
        //   普通 GS（部署件 IsInstanceServer=0）不走这支：原生普通分支的默认门记录 dword_140BDBC90
        //   静态全 0（无写者）⇒ 只会落到 map 0 (0,0)，不是活动落点，继续停在装配。
        if (_config.IsInstanceServer == 1
            && EventActivity is { } instanceActivity
            && instanceActivity.EnableFamily is null or EventEnableFamily.BloodCastle
            && TryGetSelectedCharacterIndex(session, out long instanceCharacterIndex))
        {
            EventEntryLimitProtocol.CountClientEntryInstanceHandled();
            HandleInstanceEventEntry(session, user, instanceActivity, instanceCharacterIndex, eventType, slot);
            return;
        }

        // 门后件（落点/传送/成功帧）未建模：控制器裁决只记录，不落账、不传送、不发帧。
        // ★ G-40：裁决腿必须和入账腿（ApplyEntryCounts）用同一个键 —— 选角回帧的 CharacterIndex。
        //   session.Id 是会话槽号，拿它去查必然恒 EntryCountUnknown（「没查过」≠「0 次」）。
        EventEntryReject verdict;
        bool keyAvailable = TryGetSelectedCharacterIndex(session, out long characterIndex);
        if (keyAvailable)
        {
            verdict = EventActivity?.EvaluateEntry(characterIndex) ?? EventEntryReject.None;
        }
        else
        {
            EventEntryLimitProtocol.CountClientEntryKeyUnavailable();
            verdict = EventActivity is null ? EventEntryReject.None : EventEntryReject.EntryCountUnknown;
        }

        EventEntryLimitProtocol.RecordClientEntryVerdict(verdict);
        EventEntryLimitProtocol.CountClientEntryStoppedAtAssembly();
        _log.Info($"[EventEntry] session {session.Id}: 门序全过（eventType={eventType} slot={slot} "
            + $"ticket={itemIndex}）⇒ 停在落点装配（落点记录表/50 次重试/sub_1403A3870 未建模）；"
            + $"控制器裁决={verdict}（角色键={(keyAvailable ? characterIndex.ToString() : "不可用")}；不落账、不发帧）");
    }

    private void ReplyClientEntry(ClientSession session, byte code, string why)
    {
        EventEntryLimitProtocol.CountClientEntryReply();
        byte[] frame = EventEntryLimitProtocol.BuildClientEntryResult(code);
        _log.Info($"[EventEntry] session {session.Id}: {why} ⇒ 回 {Convert.ToHexString(frame)}");
        _ = SendToClientAsync(session, frame);
    }

    /// <summary>
    /// ★ G-29 实例服 0x9A 真入场段（<c>sub_1402D35C0</c> 的 <c>IsInstanceServer==1</c> 分支）。
    /// 顺序照抄原生：控制器裁决 → 档位（<c>sub_140209D60</c>）→ 扣券（<c>sub_140393E20</c>，count=1）
    /// → 成功帧 <c>C1 04 C3 00</c> → Gate 传送（<c>sub_1404AD190</c>）→ 占位 + <c>0xEC/01</c>。
    /// <para>⚠ 与原版的已登记差异：① 原版在传送前就把玩家登记进 50×16B 占位表；本仓只在
    /// <see cref="MapMoveEngine.MoveGate"/> 成功后 <see cref="EventActivityController.CommitEntry"/>
    /// （宁可不记，也不把失败入场记成已入场）。② 原版 8 档的 active/容量由
    /// <c>unk_140B0F110</c> 维护；本仓用单族控制器的 phase/occupancy/MaxUsers 等价，
    /// 「逐档独立状态」仍未建模。</para>
    /// </summary>
    private void HandleInstanceEventEntry(ClientSession session, GameObject user,
        EventActivityController activity, long characterIndex, byte eventType, byte slot)
    {
        // ① 控制器裁决：开关 / 阶段 / 人数 / 日限（与入账腿同键 —— G-40）。
        EventEntryReject verdict = activity.EvaluateEntry(characterIndex);
        EventEntryLimitProtocol.RecordClientEntryVerdict(verdict);
        if (verdict != EventEntryReject.None)
        {
            byte code = verdict switch
            {
                EventEntryReject.Full => EventEntryLimitProtocol.ClientEntryCodeFull,
                EventEntryReject.DailyLimitReached or EventEntryReject.EntryCountUnknown
                    => EventEntryLimitProtocol.ClientEntryCodeLimit,
                _ => EventEntryLimitProtocol.ClientEntryCodeNotOpen,
            };
            ReplyClientEntry(session, (byte)code, $"实例服入场被控制器拦：{verdict}");
            return;
        }

        // ①b 原生人数门 dword_1444D4CB8（= Event.dat BloodCastleMaxUser；静态 0、无写者）：
        //     count >= 0 恒真 ⇒ 部署件缺键时原生恒判满员 code 5，且在扣券/传送之前。
        int nativeMaxUsers = EventInfoTable.Current.BloodCastleMaxUser;
        if (nativeMaxUsers <= 0)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeFull,
                $"BloodCastleMaxUser={nativeMaxUsers}（部署件缺键/0）⇒ 原生 count>=0 人数门恒满");
            return;
        }

        if (activity.OccupantCount >= nativeMaxUsers)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeFull,
                $"场上 {activity.OccupantCount} >= BloodCastleMaxUser={nativeMaxUsers} ⇒ code 5");
            return;
        }

        // ② 应进档 = sub_140209D60（事件 ID=1 BloodCastle；Level+MasterLevel 与职业旗）。
        CharacterAttributes? attrs = session.Attributes;
        int level = (attrs?.Level ?? 0) + (attrs?.MasterLevel ?? 0);
        int classIndex = attrs?.Class ?? -1;
        int expected = EventMapEntryInfoTable.ResolveEntryLevel(
            EventMapEntryInfoTable.BloodCastleEventId, level, classIndex);
        if (expected < 0)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeNotOpen,
                $"实例服入场档位不可解（level={level} class={classIndex}；空表或等级/职业旗不命中）");
            return;
        }

        if (eventType < expected)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeTierTooLow,
                $"请求档 {eventType} < 应进档 {expected}（sub_140209D60）");
            return;
        }

        if (eventType > expected)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeTierTooHigh,
                $"请求档 {eventType} > 应进档 {expected}（sub_140209D60）");
            return;
        }

        int gate = EventEntryLimitProtocol.ClientEntryGateForTier(eventType);
        if (gate < 0)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeNotOpen,
                $"档 {eventType} 没有 Gate 映射");
            return;
        }

        // ③ 扣券（sub_140393E20(..., count=1)）：耐久≤1 ⇒ 清槽 + C1 05 28 01；否则耐久−1 + C1 08 2A。
        byte[]? consumeFrame = TryConsumeEventTicket(session, slot);
        if (consumeFrame is null)
        {
            ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeBadSlotOrTicket,
                $"槽 {slot} 券记录在扣券前失效");
            return;
        }

        _ = SendToClientAsync(session, consumeFrame);

        // ④ 原生顺序：先回 4B 成功帧，再走 Gate 传送（sub_1404AD190）。
        ReplyClientEntry(session, EventEntryLimitProtocol.ClientEntryCodeSuccess,
            $"实例服入场成功 ⇒ Gate {gate}（档 {eventType}）");

        MoveGateOutcome outcome = MapMoveEngine.MoveGate(user, gate);
        if (outcome != MoveGateOutcome.Moved)
        {
            _log.Warn($"[EventEntry] session {session.Id}: 券已扣但 Gate {gate} 传送未成功（{outcome}）"
                + " ⇒ 不占位、不发 0xEC/01（原生在传送前占位；本仓明确选择不记失败入场）");
            return;
        }

        // ⑤ 占位 + 0xEC/01 落库帧（DS 无回帧 ⇒ 发出不等于落库）。
        byte[] save = activity.CommitEntry(characterIndex, session.CharacterName ?? string.Empty);
        SendEventEntryCommitToDataServer(session, save);
        TryReadInt(user, "Map", out int map);
        TryReadInt(user, "X", out int x);
        TryReadInt(user, "Y", out int y);
        _log.Info($"[EventEntry] session {session.Id}: 实例服入场完成 角色键={characterIndex} "
            + $"档={eventType} Gate={gate} map={map} ({x},{y}) 占位={activity.OccupantCount}；0xEC/01 已交 DS（无 ACK）");
    }

    /// <summary>
    /// <c>sub_140393E20</c>（count=1）：耐久 ≤ 1 ⇒ 清槽 + 5B <c>C1 05 28 01</c>；
    /// 否则耐久 −1 + 8B <c>C1 08 2A</c>。清槽含三元组联动 + 网格释放 + 装备重算。
    /// </summary>
    private byte[]? TryConsumeEventTicket(ClientSession session, int slot)
    {
        ItemSlot[]? inventory = session.Inventory;
        if (inventory is null || (uint)slot >= (uint)inventory.Length)
        {
            return null;
        }

        ItemSlot item = inventory[slot];
        if (item.IsEmpty)
        {
            return null;
        }

        if (item.Durability <= 1f)
        {
            if (session.SummonRefs.ClearReferenceForSlot((byte)slot, out int group))
            {
                _log.Info($"[EventEntry] session {session.Id}: 扣券联动 —— 三元组组 {group} 引用清空");
            }

            session.Grid.ReleaseByRecord(slot, item, _itemTable, _log.Warn);
            inventory[slot] = ItemSlot.CreateCleared();
            InventoryLedger.RebuildEquipmentOccupiedFlags(inventory);
            if (slot < InventoryGrid.FirstSlot)
            {
                RecalcAfterTrade(session);
            }

            return ItemFamilyProtocol.BuildUseSuccess((byte)slot);
        }

        item.Durability -= 1f;
        return ItemFamilyProtocol.BuildUseConsumePartial((byte)slot, (byte)item.Durability);
    }

    /// <summary>G-29：<c>0xEC/01</c> 交 DS（DS 无回帧；发出不等于落库）。</summary>
    private void SendEventEntryCommitToDataServer(ClientSession session, byte[] frame)
    {
        if (_upstreams.TryGetValue("DataServer", out UpstreamConnection? ds) && ds is not null && ds.Connected)
        {
            if (ds.TrySendToUpstream(frame))
            {
                _log.Info($"[EventEntry] session {session.Id}: 0xEC/01 已交 DataServer（{frame.Length}B，无 ACK）");
                return;
            }

            _log.Warn($"[EventEntry] session {session.Id}: 0xEC/01 提交失败（DS socket 拒收）⇒ 本地限次已 +1，落库未发");
            return;
        }

        _log.Warn($"[EventEntry] session {session.Id}: DataServer 不可用 ⇒ 0xEC/01 不发（本地限次已 +1）");
    }
}

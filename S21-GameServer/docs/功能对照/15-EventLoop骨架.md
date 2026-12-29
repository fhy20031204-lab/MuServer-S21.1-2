# 03 · EventLoop 骨架（GS 侧重写侧）

> **交付物**：`S21-GameServer/src/EventLoop.cs`（新建，唯一可改文件）
> **状态**：build 0 错 0 警；`--self-test` PASSED（5966 断言，与基线同数）；`--golden-test` PASSED 31/32（1 已知偏差 `live-character-list-amon-53B`，与基线同一条）；另跑**独立临时冒烟 47 条全绿**（临时目录，不入库）。
> **约束遵守**：零业务耦合（不引用任何活动/任务/活动表）；只依赖 `Microsoft.Extensions.Logging` 之外的仓内基础设施（`ServerLog` / `IniDocument` / `BackgroundTickGuard`）；**默认 `Enabled=false`**（两处：整个 loop 与每个调度项），注释写死"接线后打开"。

---

## 一、三件的 API 形态

### ① tick —— `EventLoop`（`EventLoop.cs:615`）

```csharp
internal sealed class EventLoop : IAsyncDisposable
{
    public const int DefaultTickIntervalMs = 100;                       // :618

    public EventLoop(ServerLog? log, EventLoopOptions options,
                     EventLoopTable? table = null, EventStateStore? state = null);   // :638

    public EventLoopTable Table { get; }        // :651  启停表
    public EventStateStore State { get; }       // :654  状态槽
    public bool IsRunning { get; }              // :657
    public long TickCount { get; }              // :669  已打拍数（台架用）
    public long FailedTicks { get; }            // :672  作废过的拍数（围栏记账）

    public bool Start(CancellationToken cancellationToken);   // :680  ★ Enabled=false ⇒ 只落 INFO 就返回
    public Task StopAsync();                                 // :708  幂等
    public bool TickOnce(long nowMs);                        // :751  ★ 确定性单拍入口（不依赖计时器）
    public ValueTask DisposeAsync();                         // :800
}
```

拍内三件事（顺序固定，**先状态后业务**）：

1. `EventStateStore.ClearExpired(now)` —— 清过期槽；
2. `EventLoopTable.CollectDue(nowMs)` —— 挑本拍到期的调度项（按各自间隔）；
3. 逐条执行 —— 走 `BackgroundTickGuard.Run(...)`（`GameServerHost.cs:4602` 同款围栏）：**一拍炸了只作废这一拍并记 WARN，循环不死**。

**周期可配**：默认 100 ms（`EventLoopOptions.TickIntervalMs`）。分层常量已备（`EventLoopOptions.cs:520-529`）：

| 常量 | 值 | MuEmu 参照（`ME\MuEmu\SubSystem.cs`） |
|---|---|---|
| `AiTierIntervalMs` | 100 | `WorkerIA:726`（怪物 AI，`:788 Thread.Sleep(100)`） |
| `ViewportTierIntervalMs` | 1000 | `WorkerViewPort:164`（视口/物品/再生状态机） |
| `EventTierIntervalMs` | 1000 | `WorkerEvents:708` |
| `SaveTierIntervalMs` | 60000 | `WorkerSavePlayers:792`（存盘 + 过期地面物品回收 `:852-874`） |

> ★ **不抄 MuEmu 的 5 个线程**：开 5 个 `PeriodicTimer` 会把"哪一拍先跑"的顺序不确定性带进来。改成**单 tick 源 + 每项独立间隔**，间隔语义等价、顺序确定。

### ② 状态槽 —— `EventStateStore`（`EventLoop.cs:44`）+ `EventStateLifetime`（`:19`）

```csharp
internal enum EventStateLifetime { Persistent = 0, Expiring = 1 }        // :19

internal sealed class EventStateStore
{
    public int Count { get; }                                            // :72
    public void Set(string key, object? value,
                    EventStateLifetime lifetime = EventStateLifetime.Persistent,
                    TimeSpan? ttl = null, DateOnly? dayTag = null);       // :91
    public bool TryGet(string key, out object? value);                   // :111
    public bool TryGet<T>(string key, out T? value);                     // :133  转型失败 ≡ 查无此槽
    public bool Update(string key, Func<object?, object?> update);       // :155  读-改-写，锁内完成
    public bool Remove(string key);                                      // :174
    public int ClearExpired(DateTimeOffset now);                         // :186  ★ 过期自动清理
    public int RollDay(DateOnly today);                                  // :223  ★ 按 Day 清空
    public IReadOnlyList<KeyValuePair<string, object?>> Snapshot();      // :251
    public bool Contains(string key);                                    // :271
}
```

**两种语义标记**（硬约束要求，只这两种）：

| 语义 | 含义 | 谁清它 | 老季坐标 |
|---|---|---|---|
| `Persistent` | **跨 tick 持久** | 只被显式 `Remove` / `RollDay` 抹 | S16 `game.sql:2605 event_enter_count(event_id,count)` + `Game/EventManager.cpp:20 MAP_CLEAR(...)`；S12 `DSprotocol.cpp:1122 GDReqEventEntryCount` + `DSprotocol.h:4033 BYTE btEventEntryCount[6]` |
| `Expiring` | **过期自动清理** | tick 侧 `ClearExpired` 自动扫掉 | 原版 DS 侧 10s 环里"到期即删"那族（`ds_all_functions.c:57420 FUN_140057cb0` MonsterSoul 周任务过期删、`sub_140010DB0` BattlePass 换季清 DailyMission） |

**`RollDay` 的日清口径**（对齐老季）：只清 **带 `DayTag` 且 `DayTag ≠ today`** 的槽；**不带 `DayTag` 的槽（活动状态机那类跨 tick 持久态）不受影响** —— 对齐 S16 `MAP_CLEAR` 只清限次表、不清其它运行态。`dayTag` 是 `Set` 的第 5 个参数，与 `lifetime` **正交**（限次表 = `Persistent` + `dayTag=今天`）。

**线程安全**：所有读写在同一把 `_sync` 锁内（读写锁不划算 —— 量级是"几十个活动 key × 每秒几次"，不是高并发读多写少）。tick 线程与协议线程同用一个实例。

### ③ 启停表 —— `EventLoopTable`（`EventLoop.cs:345`）+ `EventLoopTask`（`:290`）+ `EventLoopOptions`（`:508`）

```csharp
internal sealed class EventLoopTask
{
    public string Name { get; }                          // :302  唯一键（Ordinal）
    public TimeSpan Interval { get; internal set; }      // :305  <1ms 夹到 1ms
    public Action Callback { get; }                      // :308
    public bool Enabled { get; internal set; }           // :311  ★ 默认 false
    public long RunCount { get; internal set; }          // :317  自测/台架用
}

internal sealed class EventLoopTable
{
    public int Count { get; }                                                  // :351
    public bool Register(string name, TimeSpan interval, Action callback,
                        bool enabled = false);                                 // :370  ★ 默认 false
    public bool SetEnabled(string name, bool enabled);                          // :391  ★ 按名字启停
    public bool TryGet(string name, out EventLoopTask? task);                  // :406
    public IReadOnlyList<EventLoopTask> Tasks { get; }                         // :415
    public int ApplyConfig(EventLoopOptions options, ServerLog? log = null);   // :430  ★ 从配置装载
}

internal sealed record EventLoopTaskOption(string Name, bool Enabled, TimeSpan Interval);  // :500

internal sealed record EventLoopOptions
{
    public bool Enabled { get; init; }                    // :511  ★ 接线后打开（默认 false）
    public int TickIntervalMs { get; init; }              // :514  默认 100
    public IReadOnlyList<EventLoopTaskOption> Tasks { get; init; }  // :517
    public static EventLoopOptions Load(string configPath, ServerLog? log = null);  // :536
}
```

**配置装载**（照现有 `*Table.cs`/`*Options.cs` 风格：ini 段 → 记录 → 装载器）：

```ini
[EventLoop]
Enabled = 0              ; ★ 接线后打开；默认 0 ⇒ 骨架阶段零 tick
TickIntervalMs = 100     ; tick 周期
Tasks = EventEntryDailyReset:1:10000 | CustomRewardDailyReset:1:10000
```

- `Tasks` 语法：`名字:启用:间隔ms`，`|` 分隔。
- `ApplyConfig` **只套到已注册的项上**；配置点名了**未注册**的项 ⇒ 落 **WARN**（不静默 —— 仓库「死接线普查」的规矩：没接上的线要看得见）：
  ```
  [EventLoop] ★ 配置点名了未注册的调度项 'ghost' ⇒ 已忽略（未注册 = 不会跑；要它跑，先 Register 再合入配置）
  ```
- 文件缺席 ⇒ 全默认（`Enabled=false`，即"不跑"）。

---

## 二、切法理由（三条，都是"照抄会出事"的反面）

1. **不抄 `CScheduleManager` 的形态。** 原版 GS 侧确有共享调度类 `CScheduleManager`（`ida_pseudo/GameServer_pseudo/shard_010.json` `0x1401b2ba0`/`0x1401b6e70`/`0x1401bab20`/`0x1401c3a30`，三处 `CScheduleManager::vftable` + 50 槽表 + `time64()` 求最小下次开启 + 全局向量 `qword_14089DD68/DD70` + `sub_1401BB000()` 的 1/2/3 服务器类型门控），**但它已定案是函数内局部 vtable 对象、不是世界调度器**（`_功能面对照/15e:48`／`15z:84`：世界 tick 实为 `sub_1403CF400` 逐对象驱动 + `sub_1403EF9A0` 26000 槽扫描）。⇒ 本骨架只借"注册表 + tick 求到期"这一层，**不复刻 50 槽时段表与服务器类型门控** —— 排"星期/时段开门"是活动侧的活，不是骨架的活。
2. **不把 5 个既有技术循环改造成活动调度器。** `GameServerHost.cs:4210/4265/4349/4438/4513` 那 5 个 `PeriodicTimer` 各自有已取证的原版对应物（状态文件 / CS 心跳 / 走路步进 / 地面物品+视口 / RegenOk 握手），动它们 = 动已核过的证据。⇒ 新骨架**旁挂**一个可开关的 tick 源，既有 5 条**原样不动**。
3. **默认全关（两处）。** 18 个活动缺口 + 4 个 10s 环都是"未取证/未接线"的分支；骨架阶段默认开 ⇒ 把它们变成运行期行为（仓库最贵的错法）。⇒ `EventLoopOptions.Enabled` 与 `EventLoopTask.Enabled` **都**默认 `false`，且 `Start()` 在 `Enabled=false` 时**只落一条 INFO 就返回，一个 tick 都不打**。

---

## 三、接线规格（★ 由主 agent 合入；本次**未改** `GameServerHost.cs`/`Program.cs`/`SelfTest.cs`）

### 锚点 ① —— `GameServerHost.cs:24-26`（字段区，紧跟 `_log`）

```csharp
    private readonly GameServerConfig _config;
    private readonly GameOptions _options;
    private readonly ServerLog _log;

    // ★ EventLoop 骨架（tick 源 + 状态槽 + 启停表）。★ 默认不跑：配置 [EventLoop] Enabled=0。
    private EventLoop? _eventLoop;
```

### 锚点 ② —— `GameServerHost.cs:326-331`（`RunAsync` 里起 5 条既有循环的紧后方）

```csharp
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task statusLoop = StatusLoopAsync(lifetime.Token);
        Task groundTickLoop = GroundTickLoopAsync(lifetime.Token);
        Task walkTickLoop = WalkTickLoopAsync(lifetime.Token);
        Task moveHandshakeLoop = MoveHandshakeTickLoopAsync(lifetime.Token);
        Task connectServerHeartbeatLoop = ConnectServerHeartbeatLoopAsync(lifetime.Token);

        // ★ EventLoop 骨架接线（2026-10-23）。★ 默认 Enabled=0 ⇒ 这里只落一条 INFO、零 tick，
        //   不影响现有进程行为；接线后把 GameServer.ini 的 [EventLoop] Enabled 打开才会跑。
        //   ★ 启停表的注册放在这里（每个调度项默认 enabled=false，须再 SetEnabled 或由配置打开）。
        EventLoopOptions eventLoopOptions = EventLoopOptions.Load(
            Path.Combine(AppContext.BaseDirectory, "GameServer.ini"), _log);
        _eventLoop = new EventLoop(_log, eventLoopOptions);
        // 示例（★ 业务侧实装时按实际活动名替换；这里只示范形状，勿直接抄名字）：
        // _eventLoop.Table.Register("EventEntryDailyReset", TimeSpan.FromMilliseconds(10_000),
        //     () => { /* ... */ });
        // _eventLoop.Table.ApplyConfig(eventLoopOptions, _log);
        _eventLoop.Start(lifetime.Token);
```

> ★ **注意顺序**：`ApplyConfig` 必须放在 `Register` **之后**（它按名字覆盖已注册项的 `Enabled`/`Interval`），`Start` 放最后。

### 锚点 ③ —— `GameServerHost.cs:780-789`（`finally` 里的等待面，`await connectServerHeartbeatLoop` 之后）

```csharp
            try
            {
                await statusLoop.ConfigureAwait(false);
                await groundTickLoop.ConfigureAwait(false);
                await moveHandshakeLoop.ConfigureAwait(false);
                await connectServerHeartbeatLoop.ConfigureAwait(false);

                // ★ EventLoop 骨架：随宿主一起停（tick 源不再打拍）。
                if (_eventLoop is not null)
                {
                    await _eventLoop.StopAsync().ConfigureAwait(false);
                    _eventLoop = null;
                }
            }
            catch (OperationCanceledException)
            {
            }
```

### 锚点 ④ —— `GameServer.ini`（新增一段，**不删不改现有段**）

```ini
; ★ EventLoop 骨架（tick 源 + 状态槽 + 启停表）。★ 默认 Enabled=0 ⇒ 零 tick，不影响现有行为。
;   接线后把 Enabled 打开才会跑；Tasks 语法 = 名字:启用:间隔ms（| 分隔）。
[EventLoop]
Enabled = 0
TickIntervalMs = 100
Tasks =
```

> ⚠ `GameServer.ini` 已被 csproj 标 `CopyToOutputDirectory=PreserveNewest` ⇒ 新增段会自动进输出目录，`EventLoopOptions.Load` 读 `AppContext.BaseDirectory/GameServer.ini` 即可命中。

---

## 四、建议补的 3 条自测断言（**本次未改 `SelfTest.cs`**）

放在 `SelfTest.cs` 里（与既有风格一致：构造 → 断言 → 计数）：

```csharp
// ① ★ 默认全关：注册了但不打开 ⇒ 一个 tick 都不打（骨架阶段不许改变现有进程行为）。
var elTable = new EventLoopTable();
int elFired = 0;
elTable.Register("probe", TimeSpan.FromMilliseconds(1), () => elFired++);
var elLoop = new EventLoop(log, new EventLoopOptions { Enabled = false }, elTable);
Assert(!elLoop.Start(CancellationToken.None), "EventLoop: Enabled=false ⇒ Start() 返回 false");
Assert(elLoop.TickCount == 0 && elFired == 0, "EventLoop: Enabled=false ⇒ 零 tick / 零回调");

// ② ★ 围栏：一拍炸了不得带走其余项（循环不死）。
elTable.SetEnabled("probe", true);
elTable.Register("boom", TimeSpan.FromMilliseconds(1), () => throw new InvalidOperationException("boom"));
elTable.SetEnabled("boom", true);
long elNow = Environment.TickCount64 + 5;
Assert(elLoop.TickOnce(elNow), "EventLoop: 炸项 ⇒ 本拍报告作废");
Assert(elLoop.FailedTicks == 1, "EventLoop: FailedTicks 记账");
int elBefore = elFired;
elLoop.TickOnce(elNow + 200);
Assert(elFired > elBefore, "EventLoop: 炸项之后其余项仍继续跑");

// ③ ★ 状态槽两种语义 + 按 Day 清空（S16 event_enter_count 语义）。
var elState = new EventStateStore();
DateOnly elToday = DateOnly.FromDateTime(DateTime.Now);
elState.Set("limit", 3, EventStateLifetime.Persistent, null, elToday);
elState.Set("limitOld", 5, EventStateLifetime.Persistent, null, elToday.AddDays(-1));
elState.Set("machine", "keep", EventStateLifetime.Persistent);      // 无 DayTag
elState.Set("tmp", "x", EventStateLifetime.Expiring, TimeSpan.FromMilliseconds(1));
Assert(elState.RollDay(elToday) == 1, "EventLoop: RollDay 只清 DayTag≠今日的槽");
Assert(!elState.Contains("limitOld") && elState.Contains("limit") && elState.Contains("machine"),
       "EventLoop: 日清不误伤今日槽与无 DayTag 槽");
```

> 第 ① 条还需 `SelfTest.cs` 能拿到 `ServerLog`（若该文件已有 log 实例则直接复用；若无，落 `new ServerLog(Path.GetTempPath())` 亦可 —— `ServerLog` 构造只要目录可写）。

---

## 五、遗留风险（按严重度）

| # | 风险 | 说明 / 缓解 |
|---|---|---|
| **R1** | **四个 10s 调度环的归属面未定** —— 原版那 4 个环（`FUN_14001d710` CustomReward、`FUN_140044e10` EventEntryLimit、`FUN_140057cb0` MonsterSoul 周任务、`sub_140010DB0` BattlePass 换季，判据统一 `GetTickCount()-DAT >= 10000` + `hour>22 / hour<1&&min<1`，见 `_功能面对照/07:251`）**都在 DS 侧**（`ds_all_functions.c`），而本骨架在 **GS 侧**。⇒ GS 侧本骨架直接服务的是**GS 活动框架**（18 个活动缺口 + 任务推进），"限次日清"以状态槽的 `Persistent + dayTag + RollDay` 语义提供。**DS 侧仍需一个同构的 tick 源**（否则 DS 的四环依旧缺失）—— 这是下一刀的活，本刀不越界。 |
| **R2** | **`RollDay` 目前无调用者** —— 日界判定（"何时算新的一天"）需要有人驱动：原版判据是 `hour>22 && (min<59 \|\| hour==0)`（`ds_all_functions.c:42840`），**不是** `DateOnly` 自然翻日。本骨架只提供 `RollDay(today)` 这个**动作**，判据归业务侧。接线时必须补上，否则限次日清永远不发生。 |
| **R3** | **`Update` 的回调在锁内执行** —— 回调里再调本 store 的任何方法 ⇒ **自锁死锁**。已在 XML 注释里写死，但调用方（业务侧）看不到注释就会踩。缓解：后续如真有人踩，改成 `ConcurrentDictionary` + CAS 循环。 |
| **R4** | **状态槽纯内存，无持久化** —— 进程重启即丢。S16 的 `event_enter_count` 是**落库表**（`game.sql:2605`），本骨架的 `Persistent` 只保证"跨 tick 持久"，**不保证跨进程**。落库写侧（`CEventEntryLimitHandler` 补 3 列 + 8 条分派 UPDATE）是 DS 侧的独立缺口。 |
| **R5** | **`TickOnce(nowMs)` 的 `nowMs` 由调用方给** —— 用了 `Environment.TickCount64` 单调时钟基准。若调用方传了**非单调**或**倒退**的值，`nowMs - LastRunMs` 为负 ⇒ 该项永远不到期（静默不跑）。真循环里 `RunAsync` 传的是 `Environment.TickCount64`（安全），只有台架直调要注意。 |
| **R6** | **`ApplyConfig` 只能覆盖已注册项** —— 配置里先写名字、代码后注册 ⇒ 顺序反了 ⇒ 该项永远保持代码里的默认值（`Enabled=false`）且**只在配置装载那一刻落一条 WARN**，之后无声。要消掉这条静默，接线顺序必须"先 `Register` 后 `ApplyConfig`"（锚点 ② 已按此顺序写）。 |

---

## 六、验证记录

| 项 | 结果 |
|---|---|
| `dotnet build MuServer.GameServer.csproj` | **0 错 0 警**（`TreatWarningsAsErrors=true`，新文件零抑制） |
| `--self-test` | **PASSED**，断言 **5966**（与基线同数；本刀未加断言 —— 见 §四） |
| `--golden-test` | **PASSED 31/32**，1 已知偏差 `live-character-list-amon-53B`（与基线同一条，非本刀引入） |
| 独立临时冒烟（临时目录，不入库） | **47 条全绿**：默认关闭 / 注册项默认关 / 按名启停 / 间隔到期 / 围栏不带走循环 / 状态槽 5 项 API / Expiring 过期即失效 / RollDay 语义 / ini 装载 + 未注册落 WARN / 真循环启停 |

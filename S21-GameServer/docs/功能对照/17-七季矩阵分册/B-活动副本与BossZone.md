# B · 活动 / 副本 / BossZone（七季矩阵 · 2026-10-24）

> 行 B1~B8 按 `00-矩阵口径.md` §6。**S21 原版 / 主侧重写两列直接引用** `C-活动事件副本与BossZone.md`（下称 `C册`），本轮不重挖伪码；七季各做 1 次合并 regex + 1 次补查。
> 工具调用：50 次（上限 60）。未改任何源码。
> IGCN-ChatServer 对本册 8 行全部不适用，整列 `—`。

---

## 一、一句话结论

**七季里只有 S16-Legend 同时具备「统一事件总管（`CEventMgr`）+ 入场上限（`EventEnterCountMap`/`CanEnterEvent`/`EventEnter`）+ BC/DS/CC 三副本 + Labyrinth + EvoMon + 6/9 个 BossZone 子项」，是本册最值得整体照搬的 C++ 蓝本**；S13 以「`User.cpp` 单 tick 列表 + `ScheduleManager` + Arca/Labyrinth/Ferea/Nixies」列第二。C# 首选 MuEmu-CS（`EventManagement` + `Event` 四态基类 + 活动类最多），OpenMU 只在 BC/DS/CC 状态机深度与 Invasion 插件上更强。

---

## 二、矩阵表

| 行 | 功能（P0/P1） | S21原版 | 主侧重写 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat | 最佳蓝本 | 缺口/说明 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| B1 | 共享活动框架（事件总管 + 五态/时段表 + 统一 Run） | `●` C册§2-1/2-2：`0x14043C7C0` 装载 + `0x1404A27C0` 1s Run + `CScheduleManager` 五态 | `◐` 主侧:`EventLoop.cs:370/463/680` 骨架，零调用者 | `◐` S9.5:`EventManagement.cpp:185` Run（仅 6 世界事件），`MuTimer.cpp:169`；无时段基类 | `◐` S12:`ScheduleManager.h:10` 时段表 + `EventManagement.cpp:185`（仅 6 事件） | `●` S13:`ScheduleManager.h:10` + `User.cpp:139-183` 统一 MainProc 列表 | `●` S16:`EventManager.h:96` `CEventMgr` + `EventManager.cpp:208` Update；`event_data` 含 Hour/Min/DayOfWeek | `●` MuEmu:`EventManagement.cs:38-76` registry/Update + `Event.cs:29` `Event:StateMachine<EventState>` | `◐` OpenMU:`MiniGameContext` + `PlugIns/PeriodicTasks` 每游戏独立，无事件总管 | `—` | S16 | 七季均无 S21 的 BLANK/EMPTY/STAND/START/CLEAN 五态基类；S16 最接近「总管+时段+统一 Run」 |
| B2 | 入场限次（EventEntryLimit 8 列、GS 发起、日清、Lua） | `◐` C册§2-3/5-1：`0x140079F30`→Lua `EventEntryLimitList`；GS 侧 0xEC 构造器/调用点 0 | `◐` DS `CEventEntryLimitHandler.cs:44-53/183` 8 列全实现；GS 0、日清 0 | `◐` S9.5:`Event.h:133` + `DSProtocol.cpp:358` BC 次数帧；ITL `byEnterCount`；无统一表 | `◐` S12:`Event.cpp:997-1059` BC 次数；CC/DS `MaxEnterCount`；无统一表 | `◐` S13:`User.h`/`User.cpp` + `Protocol.cpp` EnterCount；无 EventEntryLimit | `◐` S16:`EventManager.h:84-94/136-138` + `EventManager.cpp:790-834`；文件驱动，无 8 列/Lua | `◐` MuEmu:`Character.cs:996` 固定 4 + `GameServices.cs:869-872` 固定 10，仅回帧壳 | `○` (EnterCount\|EnterLimit\|MaximumEnter；仅 `GateNpc.cs:20` 门计数) | `—` | S16 | 七季都无「GS 发起 0xEC/8 列/日清/Lua」闭环；S16 的 `EventEnterCountMap` 最可搬 |
| B3 | 血色城堡 + 恶魔广场 + 混沌城堡 | `●` C册§三-1/9/11：BC `0x1402D0610`（入口 `0x1402D35C0`）/ DSN `0x1401E9D30` / CC `0x1401B6E70` | `◐` 主侧:仅 CC 走速窗 `MovementProtocol.cs:79/93`（`GameServerHost.cs:1207`）；BC/DS 0 文件 | `●` S9.5:`BloodCastle.cpp` / `DevilSquare.cpp` / `ChaosCastle.cpp` | `●` S12:`BloodCastle.cpp` / `DevilSquare.cpp` / `ChaosCastle.cpp` | `●` S13:`User.cpp:139/151/161` 三活动 MainProc | `●` S16:`BloodCastle.cpp:1391/1443`、`DevilSquare.cpp:683/753`、`ChaosCastle.cpp:1147/1206` | `●` MuEmu:`BloodCastle.cs:21/82`、`DevilSquare.cs`、`ChaosCastle.cs` | `●` OpenMU:`BloodCastleContext.cs:49`、`ChaosCastleContext.cs`、`DevilSquareContext.cs` + EnterHandler | `—` | OpenMU（状态机）/ S16（与 S21 同构） | 主侧 0；先做 BC 单桥单房间验收 |
| B4 | 幻影寺院 + Doppelganger | `●` C册§三-2/3：ITL `0x140231B60`；Doppel `0x1401FE0D0` READY→`0x1401FDE40` PLAY→`0x1401FD9B0` END | `○` 主侧:(IllusionTemple\|Doppelganger，0 文件) | `●` S9.5:`IllusionTemple*.cpp` + `DoppelGanger.cpp` | `●` S12:`IllusionTemple*.cpp` + `DoppelGanger.cpp` | `◐` S13:`IllusionTemple.cpp`；Doppelganger 0 hit | `●` S16:`IllusionTemple.cpp` + `Doppelganger.cpp` | `○` MuEmu:(IllusionTemple\|Doppelganger，0 hit) | `◐` OpenMU:IllusionTemple 仅地图初始化 + TicketCrafting，无 game context | `—` | S16（同季两域）/ S12 | Doppel 无客户端入口，需自建排期 |
| B5 | ArcaBattle + ImperialGuardian | `●` C册§三-4/6：Arca `0x140190FC0`；IG `0x140240510` | `◐` 主侧:`CombatPipeline.cs:158` 注释 + `GameObjectProperties.cs:713` | `●` S9.5:`ArcaBattle.cpp` + `ImperialGuardian.cpp` | `●` S12:`Eventos/ArcaBattle/ArcaBattle.cpp` + `ImperialGuardian.cpp` | `●` S13:`ArcaBattle.cpp:158/206` + `Protocol.cpp:1365` + `ImperialGuardian.cpp` | `●` S16:`ArkaWar.cpp` + `ImperialFortress.cpp:215/319` | `◐` MuEmu:`ImperialGuardian.cs`；Arka 0 hit | `◐` OpenMU:仅 `FortressOfImperialGuardian1-4` 地图初始化；无 Arca | `—` | S16 | Arca 的 22 个 DS handler 已就绪，只缺 GS 状态机 |
| B6 | 迷宫 + DungeonLeague | `●` C册§三-7/8：Labyrinth `0x14029E1C0`/`0x14024E210`；DL `0x1401C3A30` | `◐` 主侧:`CharacterAttributes.cs:315` 注释 + `GameObjectProperties.cs:393` | `○` S9.5:(Labyrinth\|DungeonLeague，0 hit) | `○` S12:(Labyrinth\|DungeonLeague，0 hit) | `◐` S13:`Labyrinth.cpp:588` 入场 + LabyrinthInfo/Mission；DungeonLeague 0 hit | `◐` S16:`LabyrinthDimensions.cpp`；DungeonLeague 0 hit | `○` MuEmu:(Labyrinth\|DungeonLeague，0 hit) | `○` OpenMU:(Labyrinth\|DungeonLeague，0 hit) | `—` | S13 Labyrinth | DungeonLeague 七季全 0；主侧 DS 已最全 |
| B7 | Kanturu + Raklion + EvoMon | `●` C册§三-10/5/12：Kanturu `0x1403A68F0`；Raklion `0x140431D80`；EvoMon `0x1402958A0` | `◐` 主侧:EvoMon 14 条属性绑定 `GameObjectProperties.cs:585-599`；K/R 0 | `●` S9.5:`Kanturu*.cpp` + `Raklion*.cpp` + `EvoMon.cpp` | `●` S12:`Kanturu*.cpp` + `Raklion*.cpp` + `EvolutionMonsterMng.cpp` | `◐` S13:`Kanturu.cpp:186-222` + `Raklion.cpp`；EvoMon 0 hit | `●` S16:`Kanturu*.cpp` + `Raklion.cpp` + `Evomon.cpp`/`ai_evomon.cpp` | `◐` MuEmu:`Kanturu.cs` + `BattleOfSelupan.cs`；EvoMon 0 hit | `◐` OpenMU:仅 Kanturu/Raklion 地图初始化；EvoMon 0 hit | `—` | S12（EvoMon 最全） | EvoMon 是野外怪不是副本，主侧只有属性绑定 |
| B8 | BossZone 六子区 + CastleDeep + Invasion + Crywolf | `●` C册§2-1/三-13/14/15/16：`0x1404A27C0` 驱动；Ferea/Acheron/LS/CM + CastleDeep `0x1402E3050` + Invasion `0x140375FA0`；Crywolf 仅 `0x140328DE0` | `◐` 主侧:`GameObjectProperties.cs:648-650` 三条 Swamp 绑定 | `◐` S9.5:`AcheronGuardianEvent` + `CastleDeepEvent` + `Crywolf`；无 Ferea/Nixies/Swamp/LS/CM/Invasion | `◐` S12:同上 + LordSilvester 召唤/封锁 `gObjMonster.h:144-148` | `◐` S13:`Ferea.cpp` / `GodOfDarkness.cpp` / `CNixiesLakeBossZone.cpp` / `CastleDeep.cpp` / `Crywolf.cpp` + `gSilvester` `User.cpp:177` | `◐` S16:`ai_ferea.cpp` / `ai_swamp_of_darkness.cpp` / `ai_nixies_lake.cpp` / `ProtectorOfAcheron.cpp` / `CastleDeep.cpp` / `Crywolf.cpp` | `◐` MuEmu:`AcheronGuardian.cs` + `Crywolf.cs` | `◐` OpenMU:`PlugIns/InvasionEvents/SimpleInvasionPlugIn.cs` + Crywolf 仅包/地图 | `—` | S16（6/9） | 无一季 9/9；LS/CM 仅 S21 原版；Invasion 仅 OpenMU 有插件式 |

### 证据路径缩写表

| 缩写 | 绝对路径 |
|---|---|
| `S9.5:` | `E:/IGCN S21/IGCN-S9.5-完整版/zSources/GameServer/` |
| `S12:` | `E:/IGCN S21/Sources S12/GameServer/GameServer/` |
| `S13:` | `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer/` |
| `S16:` | `E:/IGCN S21/参考-S16-Legend/Game/` |
| `MuEmu:` | `E:/IGCN S21/参考-MuEmu-CS/MuEmu/` |
| `OpenMU:` | `E:/IGCN S21/参考-OpenMU/src/` |
| `主侧:` | `E:/MU单机/S20S21服务端逆向/S21-GameServer/src/` |
| `C册` | `E:/MU单机/S20S21服务端逆向/_功能面对照/game/GS-功能面补完-2026-10-24/C-活动事件副本与BossZone.md` |

---

## 三、最佳蓝本 Top 3

### 1. S16-Legend（C++ 首选，整体最值得照搬）

- `EventManager.h:96` / `EventManager.cpp:208,790,804,834`：`CEventMgr` 是七季唯一「事件注册表 + `Update()` 统一驱动 + `GetEventEnterCount/CanEnterEvent/EventEnter` 入场限次」三件套齐备的实现，可直接映射到主侧 `EventLoop` + `EventEntryLimit`。
- `BloodCastle.cpp:1391/1443`：首个副本的「进场校验 → 扣次数」调用序列，正好是 B2/B3 的验收路径。
- `LabyrinthDimensions.cpp` + `ai_ferea.cpp`/`SwampOfDarkness.cpp`：后期副本与 BossZone 的现成状态/刷怪骨架。
- 理由：本册拿 5 个 `●`（B1/B3/B4/B5/B7），且是唯一同时有「总管 + 限次 + Labyrinth + EvoMon + 6/9 BossZone」的季。

### 2. S13（C++ 次选，单 tick 最直观）

- `User.cpp:139-183`：一张硬编码但完整的每拍 `MainProc` 列表，最适合对照主侧 `EventLoop.Register` 逐项接线。
- `ArcaBattle.cpp:158/206` + `Labyrinth.cpp:588`：S16 缺的 Arca 状态机与 Labyrinth 入场处理在这里是运行时实现。
- `Ferea.cpp` / `CNixiesLakeBossZone.cpp`：BossZone 参数化的第二套写法。
- 理由：框架最薄（无 registry、无 EvoMon/Doppel/DungeonLeague），但「一个 tick 跑全部活动」的结构与 S21 原版最像。

### 3. MuEmu-CS（C# 首选）

- `EventManagement.cs:38-76`：`AddEvent/SetEventEnable/GetEvents/Update` 的注册表 + 统一 Update。
- `Event.cs:11-29`：`EventState{None,Closed,Open,Playing}` + `Event : StateMachine<EventState>` + 三段时长，是七季里最干净的 C# 状态基类。
- `BloodCastle.cs:21/82`：`TryAdd` 先判 `CurrentState != Open` 再传送，C# 侧可直接改写；同季还有 `ImperialGuardian.cs`/`Kanturu.cs`/`BattleOfSelupan.cs`/`AcheronGuardian.cs`/`Crywolf.cs`。
- 理由：C# 原生、移植距离最短；短板是 B2 只是硬编码回帧、且无 ITL/Doppel/Labyrinth/DL/EvoMon。

> 补强：OpenMU `BloodCastleContext.cs:49`（BC 状态机注释与实现最细）、`PlugIns/InvasionEvents/SimpleInvasionPlugIn.cs`（唯一 Invasion 运行时）。但 OpenMU 无事件总管，本册仅 1 个 `●`，只适合做 BC/DS/CC 与 Invasion 的局部参照。

---

## 四、仍待证

1. **S16 的 `EventEnterCountMap` 是否落 DS/DB**：`EventManager.cpp:790-834` 只证 GS 内存计数；若确认持久化，B2 的 S16 可从 `◐` 升 `●`。查法：跟 `PlayerDB.cpp`/DS 协议里的 event enter count 写入。
2. **S13 的 `gArcaBattle.MainProc` / `g_Labyrinth` 每拍调用点**：目前只定位到入口（`Protocol.cpp:1365`、`NpcTalk.cpp:1171`、`Labyrinth.cpp:588`），未找到 tick 调用行；不影响「有运行时」判定，但 B1 的「统一 Run」归因偏弱。
3. **S9.5/S12 的 BC/DS/CC 每拍入口**：`MuTimer.cpp` 只找到 `gNotice`/`gCustomEventDrop`；B1 因此判 `◐`。查法：在 `gObjMonster.cpp`/`protocol.cpp` 搜 `BloodCastle`/`DevilSquare` 的 `MainProc|Run`。
4. **OpenMU 的 IG/Kanturu/Raklion 是否只有地图初始化**：`Persistence/Initialization/VersionSeasonSix/Maps/FortressOfImperialGuardian*.cs`、`Kanturu*.cs`、`Raklion*.cs` 是数据；未核 `GameLogic` 是否有对应插件，故 B5/B7 判 `◐`。
5. **B8 六子区无任一季齐全**：LS/CM 仅 S21 原版有（`0x1403C1540`/`0x1403CAFE0`），Invasion 仅 OpenMU 有插件式；「参数化一套还是两套」仍沿用 C册§5-3 的未决结论。

**`?` 行：无。** 上述 5 条为待证项，但每格都已有足够证据落到 `●/◐/○`，未使用 `?`。

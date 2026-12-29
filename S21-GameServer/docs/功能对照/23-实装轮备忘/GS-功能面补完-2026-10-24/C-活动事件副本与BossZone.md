# C · 活动 / 事件 / 副本 / BossZone（GS 侧功能面补完 · 2026-10-24）

> 只读研究，未改任何 `.cs/.py/既有 .md`。主侧 = `S21-GameServer/src`（103 `.cs` / 62,588 行，2026-10-24 HEAD）；真值 = `ida_pseudo/GameServer_pseudo/shard_*.json`（19,496 函数）。
> 工具：`S21-GameServer/tools/gs_kw.py`（按函数名/strings 定位）、`gs_fn.py`（按 addr 抽正文 / `--grep` 全文搜）。本册所有"原版函数数/行数"若标 **簇** 取自 `_伪码索引/audit/C-GS函数索引聚类与盲区.md` §二（str+prop 传播口径），标 **硬标签** 是本轮按日志 tag 在 39 分片正文里实测（可复跑，命令见 §六）。
> 本册**不**碰世界模拟（B 册）、社交（D 册）、战斗公式（E 册）；只判活动域入口、状态机、计时、奖励、持久化与 GS 接线。

---

## 〇、一句话结论

**这不是"少几个活动"，而是"活动层的整套运行时不存在"**：S21 原版有 **1 个事件总管（暂名；`0x14043C7C0` 统一装载 20+ 模块 + `0x1404A27C0` 每拍统一 `Run()`）+ 1 个调度/状态基类（`CScheduleManager`：50/70 槽时段表 + `time64()` 求下次开门 + BLANK/EMPTY/STAND/START/CLEAN 五态 + 周几→BattleType）+ 1 张入场限次表（DS `EventEntryLimit` 8 列，且被塞进 Lua `EventEntryLimitList`）**；主侧只有 804 行 `EventLoop.cs` 骨架（**零生产调用者**）和 4 个活动奖励码的**日志壳**。16 域中 **9 域是"原版整域、我们 0 文件"**，**6 域只有属性绑定/注释**，**1 域（混沌城堡）只有一条走速窗**；**7 域连 DS 都没有任何支撑**。⇒ 先补一个框架（§二）可覆盖全部 16 域，重复造轮子只会把同一套时段表/状态机抄 16 遍。

---

## 一、判定口径与旧账状态

| 项 | 本轮结论 |
|---|---|
| C 册 §二域表计数 | **可用作规模**，但含传播噪声：`恶魔广场族` Top1 `0x1401D4180` 实为 `CustomSellItem` 装载器、Top2 `0x1401E40E0` 实为 **`TormentedSquareBattle` 装载器**（新域，见 §五）；`EvoMon` Top1 `0x14034D990` 是 `GDCharacterInfoSaveSend`。⇒ **簇计数≠该域实现清单**，本册对每域回到正文核 1–3 个函数 |
| A 册 §1.3(b)「72 码原版也无 handler」 | **至少 4 码已证伪**：`0xDB/0xDD/0xE7/0xE8` 在 `sub_1404162C0` 均有 `case`（`0xDD` 见 §二-4）。其余 68 码未逐条核 ⇒ 该清单**不得再当"忠实吞掉"的依据** |
| 15f F5「入场限次只读 5/9 列」 | **DS 侧已过期**：`CEventEntryLimitHandler` 已是 **8 列读 + 8 列写 + INSERT/UPDATE**（`S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs:44-53/183`）；缺的是 **GS 侧发起** |
| 15f F9/F20「无 `RewardState=0→1`」 | **DS 侧已过期**：`S21-DataServer/src/Handlers/LabyrinthRewardClaim.cs:112` 有 `UPDATE … SET RewardState=1 WHERE … RewardState=0`；缺的是 GS 触发 |
| 15f G-8 Crywolf ★★★★☆ | **已推翻**：S21 伪码只有 2 函数的簇（49 行），`0x140328A70` 是数组清零、`0x140328DE0` 是地图属性失败日志 ⇒ **S21 几乎没有 Crywolf 玩法**（§五） |
| EventLoop 注释里的宿主行号 | **已过期**：注释写 `GameServerHost.cs:4210/4265/4349/4438/4513`，当前实际为 `4556/4611/4695/4786/4861` |
| 任务书「EventLoop 已落码未接线」 | **已复核：成立**。全 src 除 `EventLoop.cs` 自身与 `CombatPipeline.cs:119` 一句注释外，**零引用**（`grep -rn "EventLoop"`） |

---

## 二、共享原语：原版确有一套活动框架（这是本册最重要的结论）

### 2-1 事件总管（结构已证，类名暂缺）：装载 + 每拍统一驱动 + 统一清零

> ⚠ 命名口径：S21 GS 伪码里**没有** `CEventManagement` 这个类名字符串（全库 0 命中）。本册用"事件总管"指 `0x14043C7C0` + `0x1404A27C0` 这一对函数，**只作结构指称**；`CEventManagement` 是老季（S16 `EventManagement.cpp:185`）的名字，不能当 S21 证据。

| 原版 | 证据 | 语义 |
|---|---|---|
| `0x14043C7C0`（shard_016 / 223 行） | 依次 `sub_140453E80`（BloodCastleEvent，读 `.\Data\GameServerInfo - Event.dat`）、`0x1402CF140`、`0x1402D3EE0`、30 槽循环、`0x1402E2700`、`0x1404DB1F0`、`0x1401B5E90`、`0x14030A2C0`、`0x14033B470`、ITL 四件（`0x140227060/0x1402268A0/0x140229BE0/0x140229400`）、`0x140239BD0`(IG)、`0x1403738C0`(Invasion)、`0x1403A4CF0`(Kanturu)、`0x1404319F0`(Raklion)、`0x14049E590`、`0x14018C7C0`(ArcaBattle)、`0x1402B8490`，末尾 `GetPrivateProfileIntA("EvolutionMonsterEventOnOff")` | **单一装载入口**：20+ 个活动模块统一构造函数化；配置文件是 `Data\GameServerInfo - Event.dat` + 各活动 `.txt` |
| `0x1404A27C0`（shard_017 / 488 行） | 1s 节流（`GetTickCount()-dword_144DF1D54 >= 0x3E8`），逐域调 `0x1401EAE90`(DSN)、`0x1402CF5F0`(BC)、`0x1402E2B30`(CastleDeep)、`0x1403295C0`(Crywolf)、`0x1401F8F20/0x1401F9710/0x1401FA9D0`(Doppel)、`0x1401C3A30`(DungeonLeague)、`0x14018F5D0…0x140190FC0`(Arca)、`0x1401B6260`(CC)、`0x14033B820/0x14033E020`、`0x14034F610/0x140350020/0x140350180/0x1403521F0`、`0x140375920`(Invasion)、`0x1403A4F80`(Kanturu)、`0x140431D80`(Raklion)、`0x1404DB750`；含 Ferea `ChkCrystalBallRegen`、Nixies `LeaveBossZone` 5 分钟清场 | **统一事件 tick**，不是每活动各自起线程 |
| `0x14035EB30`（shard_014） | `switch(a1)`：`case 4: sub_1404A27C0()`；`case 3` 逐对象世界 tick；`case 5` 26000 槽扫描；`case 9` 日界重置 | 事件 tick 由 **worker 线程组**驱动，`case 4` = 事件层 |
| `0x1403D8CE0`（shard_015 / 444 行） | 顺序对 **BloodCastle / CastleDeep / ChaosCastleSurvival / DevilSquare / ITR / RAKLION / Doppelganger / BossBattleEvent / EvoMon** 打 `SetState BLANK`，并删 BossEgg/Selupan | **一键全员清零**：证明这些域共用同一状态词汇表 |

### 2-2 调度/状态基类：`CScheduleManager`（19 处引用，8 个活动类继承）

- **基类形态**（`0x1401B2BA0` / `0x1401B6E70` / `0x1401BAB20` / `0x1401B2910`）：
  - 时段表：50 槽 × 7 dword（`0x1401B2BA0`）/ 70 房间槽 × 20B + 100 怪槽（`0x1401B6E70`）；条目含 `星期/时/分/…`；
  - 求下次：`time64()` + `difftime64()` 取最小未来时刻，写 `+16`=剩余秒、`+20`=开启时刻，打 `"[X] Sync Start Time. [%d] min remain"`；
  - 状态词汇：`BLANK/EMPTY/STAND/START/CLEAN`（`0x1401B2910` 全串直证）；
  - 周几→战斗类型：`0x1401BB000` 用 `GetLocalTime().wDay` 比三组日号，返回 **1/2/3**（`0x1401BB160` 取 BattleType）；
  - 地图属性复位：`0x1401B8810` 对矩形区域 `&= ~8`（清不可走）。
- **继承者（`CScheduleManager::vftable` 直证）**：`0x1401B2BA0`(Boss Battle Event)、`0x1401C3A30`(Dungeon League)、`0x1402D0610`(CBloodCastle)、`0x1402E3050`(CCastleDeep)、`0x14033C450`(CDevilSquare)、`0x1402B9150`(AcheronGuardian)、`0x140375FA0`(CInvasionManager)、`0x1401B6E70`(CChaosCastleSurvival)、`0x1402D8D20`(BotHide，非活动域)。⇒ **"一个基类覆盖 8 个活动域 + 1 个非活动类"是有伪码直证的**，不是推测。
- 15e/15z 已定案"`CScheduleManager` 不是世界调度器"——**本轮修正为**：它**不是**世界 tick，但**是活动层的调度+状态基类**（每活动一个实例，vtable 是栈上局部对象是 IDA 的产物，不代表它不是基类）。

### 2-3 共享的"入场 → 传送 → 发帧 → 限次"链条

| 原语 | 原版 | 复用面 | 主侧对应 |
|---|---|---|---|
| 入场校验/传送 | `0x1404AD190`（997 行，**85 个调用者**） | Raklion 加人、DSN/DSF 换图、Raklion 非法用户踢出 | `MapMoveEngine`/`TeleportTables` 有换图能力，**无活动调用方** |
| 客户端帧发送 | `0x14048E280`（**1,013 调用者**） | 所有 `GC*` 回帧 | 宿主有发送缝，但活动域 0 调用 |
| 上游/DEVS 发送 | `0x1404CA2E0`（**267 调用者**） | `GDInsertRewardUser`、`GDSaveITL*`、排行请求 | 无 |
| 入场限次 | DS `0xEC/00` 读 28B / `0xEC/01` 写（8 列） | **所有 8 类活动**（BC/CC/DS/DoubleGoer/IG/ITL/BattleBoss/MazeOfDimensions） | DS 全实现；**GS 0**（无 0xEC 构造器、无调用点） |
| 限次下发 Lua | `0x140079F30` → `lua_setfield("EventEntryLimitList")` | 活动入场判定的脚本侧 | 主侧 `LuaCalcHostApi` **无任何 event 绑定** |
| 日界清零 | 原版 DS 10s 环 `DELETE FROM EventEntryLimit`（`EventLoop.cs:216-219` 已引 `ds_all_functions.c:42840`） | 全部活动 | **DS 侧也没有**（只有 ItemDropLimit/BattlePass 两个 10s 环，`DataServerHost.cs:734/785`） |
| 地图属性复位 | `0x1401B8810` / `MapClass` 位 | Chaos Castle 门、BC 桥、CastleDeep | `MapCollisionTables` 有属性表，**无运行时改写 API 调用方** |

### 2-4 入口协议（内码 head / wire / handler，全部回分派器直证）

| 域 | 内码 head（wire） | sub | handler（内码） |
|---|---|---|---|
| 恶魔广场普通场 | `0x90`(wire `0x22`) | 00 | `0x14033D5D0` |
| 恶魔广场 DSN 报名/接受 | `0xDD`(wire `0xDD`) | 01 / 02 | `0x1401ED0A0` / `0x1401ED520` |
| 血色城堡 | `0x9A`(wire `0x81`) | 00 | `0x1402D35C0` |
| 混沌城堡 | `0xAF`(wire `0xAF`) | 01/02，Survival 03/05/06/07/08 | `0x1404D6B30` / `0x1404D79F0` … |
| 幻影寺院（ITL/ITR） | `0xBF`(wire `0xBF`) | 0x52–0x71（0x70=报名 party） | `0x140227E40` 等 |
| Kanturu | `0xD1`(wire `0xD1`) | 00 / 01 | `0x1403A8800` / `0x1403A88D0` |
| 帝国要塞 IG | `0xF7`(wire `0x37`) | 00 / 01 | `0x140240510` / `0x140240400` |
| 亚卡战场 ArcaBattle | `0xF8`(wire `0xF8`) | 09（公会报名/入场/兑换） | `0x140362400` … |
| BossZone（Acheron/Ferea/Nixies/Swamp） | `0x76`(wire `0x76`) | 01 查 / 02 进 / 03 邀请 / 21 Swamp 移动 | `0x1402B51A0` / `0x1402B52B0` |
| 迷宫 Labyrinth | `0x77`(wire `0x77`) | 00 查 / 01 进 / 05 移动 / 20 离 | `0x14029B740` / `0x14029BDD0` |
| EvoMon 奖励箱 | `0x3E`(wire `0x66`) | 08 | `0x140293550` |
| **Doppel / Raklion / Crywolf / CastleDeep / Invasion** | **名字映射器无入口帧** | — | **纯服务端排期，无客户端报名口**（⇒ GS 必须自己拥有调度，不能等客户端触发） |

> 名字映射器 = `0x140280270`（1,523 行，409 case）；分派器 = `0x1404162C0`（1,986 行，136 个顶层 case）。入口 head 的内码↔wire 用 `ClientCodeRemap.Map`（`ClientCodeRemap.cs:38-49`）反查。

### 2-5 主侧 `EventLoop` 骨架覆盖/缺口（逐原语打分）

| 原语 | 原版 | `EventLoop.cs` 现状 | 判定 |
|---|---|---|---|
| 注册调度项 | 各活动实例 + `Run()` 顺序表 | `Register(name, interval, cb, enabled=false)` `:370` | ✅ 有 |
| 到点求值 | `time64()` 求最小下次 | `CollectDue(nowMs)` `:463`（仅 now-last >= interval） | ✅ 有（**只有相对间隔**） |
| 启停/配置 | 各活动 `Enable` + 服务器类型门 | `ApplyConfig` `:430` + `[EventLoop]` 段 | ✅ 有（**无 per-event enable、无服务器类型门**） |
| 状态存储 | 各活动成员 + 全局状态字 | `EventStateStore` `:44`（string→object） | ✅ 有（**无强类型、无事件号、无槽位/房间维度**） |
| 过期/TTL | 各活动自算 | `ClearExpired` `:186` | ✅ 有 |
| 日界清零 | `EventEntryLimit` 整表清 | `RollDay` `:223` | 🟡 有 API，**无调用方、无 DS 写回** |
| 时段表（星期/时/分） | `CScheduleManager` 50/70 槽 | **无** | ❌ 缺 |
| 状态机（5 态 + 迁移 + 每态 Proc） | `SetState_*` 家族 | **无** | ❌ 缺 |
| 事件号/房间/关卡维度 | 50 槽、70 房、8 桥、100 怪槽 | **无**（只有 string key） | ❌ 缺 |
| 入场资格门（等级/道具/队伍/人数） | 各活动 `CheckEnter*` + 配置 | **无** | ❌ 缺 |
| 入场限次读写 | DS 0xEC + `EventEntryLimitList` | **无** | ❌ 缺 |
| 结算发奖 + 幂等（RewardState） | `GDInsertRewardUser` / `RewardState 0→1` | **无** | ❌ 缺 |
| 清场/回城/地图属性复位 | `ClearMonster`/`MapServerMove`/位复位 | **无** | ❌ 缺 |
| 跨服广播 | 20 槽 GS 注册表 + `BroadcastDevs` | **无**（DS 有 relay，GS 无活动用） | ❌ 缺 |
| 回滚 | 报名取消/入场失败回收 | **无** | ❌ 缺 |
| tick 宿主接线 | worker `case 4` | `Start()` `:680` 默认 `Enabled=false`，**零调用者** | ❌ 缺（已落码未接线） |

**结论**：骨架只覆盖"通用 interval 任务 + KV 状态桶"这 2.5 个原语；**活动框架真正值钱的 8 个原语（时段表/状态机/维度/资格门/限次/结算幂等/清场/回滚）一个都没有**。⇒ 不是"接线即可"，是"骨架对，内容空"。

---

## 三、逐域覆盖表

状态列按 00 说明 §2 分类。`原版簇` = C 册 §二（n/行）；`硬标签` = 本轮按日志 tag 实测函数数/行数。⚠ 硬标签**含跨域命中**（例：`[DSN]` 命中 `0x1403C1540` 的 `[DSN] Monster Dropped`，`[ArcaBattle]` 命中含 EvoMon 串的 `0x1402BD460`），只用于"该域确有正文"的判据，不当精确规模。

| # | 域 | 原版簇 n/行 | 硬标签 | Top addr（行） | 入口（内码/wire） | 主侧状态 | 优先级 |
|---|---|---|---|---|---|---|---|
| 1 | 恶魔广场（DSN/DSF/普通场） | 129 / 19,232 | `[DSN]` 26/8,291、`[DSF]` 27/13,373、`[Devil Square]` 7/1,065 | `0x1401E9D30`(579)、`0x1401ED520`(710)、`0x1401E8760`(95) | `0xDD/01,02` + `0x90/00` | **未实装**（0 文件） | P2 |
| 2 | 幻影寺院（ITL/ITR） | 104 / 16,905 | `[ITL]` 7/1,501、`[ITR]` 3/379 | `0x140229BE0`(1418)、`0x140231B60`(373)、`0x140227E40`(230) | `0xBF/0x70`（报名）等 | **未实装**（0 文件） | P2 |
| 3 | Doppelganger | 102 / 11,782 | `[Doppelganger]` 28/7,789 | `0x1401F07F0`(1506)、`0x1401FDE40`(PLAY)、`0x1401FE0D0`(READY)、`0x1401FD9B0`(END) | **无客户端入口**（排期） | **未实装**（0 文件） | P3 |
| 4 | ArcaBattle | 81 / 13,924 | `[ArcaBattle]` 42/19,514 | `0x14018C7C0`(2557 装载)、`0x14018F5D0`(166 周几)、`0x140190FC0`(436) | `0xF8/09` | **未实装**（仅 `CombatPipeline.cs:158` 注释） | P2 |
| 5 | Raklion | 51 / 3,911 | `[ RAKLION ]` 20/1,870（另有共用 `0x1404AD190` 997） | `0x140431D80`(251)、`0x1404AD190`(997 共用) | **无客户端入口**（地图 58 排期） | **未实装**（0 文件） | P3 |
| 6 | ImperialGuardian | 49 / 6,250 | 19 函数/2,238 | `0x140239BD0`(1716 装载)、`0x140240510`(502 进入) | `0xF7/00,01` | **未实装**（仅 `GameObjectProperties.cs:713` 绑定） | P2 |
| 7 | 迷宫 Labyrinth | 48 / 9,432 | `[LABYRINTH]` 26/7,090 | `0x14029E1C0`(1652 装载)、`0x14024E210`(1596 排期装载)、`0x1402A2780`(640) | `0x77/00,01,05,20` | **未实装**（`CharacterAttributes.cs:315` 注释 + `GameObjectProperties.cs:393` 绑定） | P2 |
| 8 | DungeonLeague | 44 / 7,330 | `CustomDungeonLeagueEvent` 4 函数/2,105 | `0x1401C0F30`(1887 装载)、`0x1401C3A30`(SetState EMPTY) | **无客户端入口**（排期 + `0x4A` 排行写） | **未实装**（0 文件） | P3 |
| 9 | 血色城堡 | 36 / 5,143 | `[Blood Castle]` 8/1,499 | `0x1402D0610`(209 EMPTY)、`0x1402D0DF0`(193 CLEAN)、`0x140453E80`(523 配置) | `0x9A/00`（wire `0x81`） | **未实装**（0 文件） | P2（首批施工域） |
| 10 | Kanturu | 47 / 2,599 | `[ KANTURU ]` 17/1,919 | `0x1403A68F0`(317)、`0x1403A4F80`(224) | `0xD1/00,01` | **未实装**（0 文件） | P3 |
| 11 | 混沌城堡 | 113 / 6,951 | `[Chaos Castle…]` 24/6,595 | `0x1401B6E70`(227 EMPTY)、`0x1401B7350`(104 CLEAN)、`0x1401B9920`(323 排行) | `0xAF/01,02` + Survival 03/05–08 | **半成品**（仅走速窗：`MovementProtocol.cs:79/93` + `GameServerHost.cs:1207`） | P2 |
| 12 | EvoMon | 59 / 7,659 | `[EvoMonRenewal]` 41/10,512 | `0x1402958A0`(759 击杀/升级)、`0x1402926D0`(击杀日志) | `0x3E/08`（wire `0x66`，奖励箱） | **未实装**（14 条属性绑定 `GameObjectProperties.cs:585-599` + remap `0x66→0x3E`，**无 handler**） | P3 |
| 13 | BossZone（6 子区） | 103 / 15,898 | Ferea 10/4,098、Nixies 17/3,788、Swamp 7/3,287、Acheron 3/3,389、LS 7/3,132、CM 1/1,101 | `0x140306430`(1751 Ferea 装载)、`0x14049ECD0`(1522 Swamp 装载)、`0x1404A27C0`(488 驱动)、`0x1402B8DD0`(112 Acheron)、`0x1403C1540`(1101 LS)、`0x1403CAFE0`(736 CM) | `0x76/01,02,03,21` | **未实装**（仅 `GameObjectProperties.cs:648-650` 三条 Swamp 绑定） | P2 |
| 14 | CastleDeep | 3 / 305 | 5 函数/324 | `0x1402E31F0`(155 AddMonster)、`0x1402E3050`(87 EMPTY)、`0x1402E2F50`(63 START) | **无客户端入口** | **未实装**（0 文件） | P3 |
| 15 | Crywolf | 2 / 49 | 2 函数/174（另一 tag 命中是 `0x1403423F0` 大函数里的杂串） | `0x140328A70`(149 清零)、`0x140328DE0`(25 地图属性日志) | **无** | **未实装**，但 **原版亦几乎无玩法** ⇒ 不算缺口 | — |
| 16 | InvasionManager | 3 / 2,092 | 3 函数/2,092 | `0x1403738C0`(1851 装载)、`0x140376220`(160)、`0x140375FA0`(81 CLEAR) | **无客户端入口**（排期入侵） | **未实装**（0 文件） | P3 |
| 附 | 活动奖励码族（GoldenArcher/Lotto/Gremory/EndChip） | 节庆族 176/22,039 的一部分 | `0x14030A3E0`(3,579)、`0x14030A6D0`(1,823)、`0x14030B1A0`(9,184) | `0x95/0x97/0x9D/0x4F` | **半成品**（帧层/解析/日志；`0x95` 见 §五-3） | P2 |

### 3-1 逐域要点（只写伪码直证；未取到的标 `待证`）

**1) 恶魔广场**
- 入口：`0x1401ED520` = `CGReqAcceptEnterDSN`，队伍同意/单人两条；`0x1401ED0A0` = `CGReqDSFEnter`；head `0xDD/01|02`（wire 同）。另有 `0x90/00` → `0x14033D5D0`（普通场入口）。
- 条件（伪码直证）：`Find_EmptySlot`（map/party/slot）、`ClearPartyAuthDSN`、`Internal error, DB not load.`（DB 未装载直接拒）、房间 0..4（`n4_1>=4` 打 `return ... DevilSquareNormal.cpp:346`）；等级门本体本轮**未取到**（`g_IT_Event.CheckEnterLevel` 是 ITL 的，不属 DSN）⇒ `待证`。
- 状态机：`0x1401E9D30` 单函数内按 `+2` 状态值走 `Proc_DSNState_None`：`+7`=剩余分、`+6`=剩余 ms、`+3`=报名开、`+5`=下一阶段时刻；门开/门关/开战三支；`+9` 房内人数；每房 20 槽 ×56B（`+5972 + 56*i`）。
- 计时：**不用 `CScheduleManager`**（DSN 自己算 `time64/localtime64_s` 分钟表）；床 `0x1401E77A0` `DSNMonsterRegen`。
- 奖励/持久化：`0x1401E8760` `[DevilSquareNormal][GiveRewardItem]` 发物品；DSF `0x1401D7DE0` `[DevilSquareFinal][GDInsertRewardUser]` → DS `CDevilSquareFinalHandler`（`DataServerHost.cs:168-169`，`0xFC/03|05`）；限次走 DS `0xEC`（列 `EntryDevilSquare`）。
- 主侧：0 文件。缺口 P2；依赖：怪物表 + 队伍 + 0xEC。

**2) 幻影寺院**
- 入口：`0x140227E40` `[IllusionTempleEvent_Renewal] Admission request party`（head `0xBF`，sub `0x70`，dispatcher line 1151）；`0xBF/0x52–0x71` 是 ITL/ITR 整族。
- 状态机：`0x140231B60`（373 行）`Proc_ITLState_None`：`m_bEntrance`、`m_nRemainTimeMin/MSec`、`CanStartITLBattle`（Allied/Illusion 人数）、FINAL/SEMIFINAL 开战、失败存点；`0x140231850` Final End。
- 奖励/持久化：`[ ITL ][GDSaveITLGuildPoint]` / `[GDSaveITLUserPoint]`（`0x140231B60` 内）→ DS `CITLHandlers`（`DataServerHost.cs:527`，`0xFB/A1`）；限次列 `EntryIllusionTemple`。
- 主侧：0 文件。缺口 P2；门槛最高（锦标赛/变身），建议排在 BC/DS 之后。

**3) Doppelganger**
- 数据驱动：`0x1401F07F0`(1506) 解析 `DoppelGanger` 段：`MinParty/MinUserInParty/MonsterAttacksFirst/AttackFirstRate/MonsterClassAllow/Schedule{Notify,Ready,Start}{Hour,Min}/EntryLevel/Room{Number,MinLevel,MaxLevel,RewardExp,Monster…}/InterimChest/FinalChest/ItemBagInx`。
- 状态机：`0x1401FE0D0` READY → `0x1401FDE40` PLAY → `0x1401FD9B0` END，逐 **RoomIndex** 打日志；`0x1401F5A70` Iceworker 任务失败/`0x1401F6430` 任务完成。
- 奖励：`0x1401FA9D0` `[Doppelganger] Reward Contirbute Point`（694 行）；宝箱 `0x1401F4A20`/`0x1401F8470`/`0x1401F8740`。
- 主侧：0 文件；DS 也 0（无 handler）。缺口 P3（自建排期 + 房间 + 宝箱）。

**4) ArcaBattle**
- 数据：`0x14018C7C0`(2557) 解析 `ArcaBattleEvent`：`Enable/MinGuildMember/MasterRegTime/MemberRegTime/ProgressWait/PartyWait/Duration/ChannelClose/ActiveDay/Schedule{Start,Hour,Minute,EventType}/ObeliskInformation`。
- 调度：`0x14018F5D0`(166) 用 `dword_144CC9E5C[wDayOfWeek] == 1` 判当天开不开 + 开时向量（3 dword/条）+ `CheckSync #1` 求下一场；`0x14018FAE0` 开战、`0x14018FD20` 公会报名剩余分钟、`0x140190270` 开战倒计时秒。
- 状态机：`0x140190FC0`(436) 主循环（结束语 "arca war has ended. Move to the village after %d seconds"）；`0x140193620` Request Win Guild Insert；`0x14018F490` RemoveGuildBuff。
- 持久化：DS **最全**（`CArcaBattleF8Handlers.cs` 22 个 handler + `0x3E/0x3F` + 20 个 `0xF8` 类，`DataServerHost.cs:166-167/406-407`）。
- 主侧：0（`CombatPipeline.cs:158` 只提了 `+1968` 状态槽）。缺口 P2：**GS 状态机 + 周几排期 + 公会 Buff 生命周期**，DS 已就绪。

**5) Raklion**
- 入口：**无客户端帧**；玩家被排期传进 map 58，主循环 `0x140431D80`(251) 每拍扫 23000–26000 槽校验 `map==58` 的玩家，非法者 `0x1404AD190(i,286)` 踢出；状态 `IDLE/NOTIFY1/STANDBY/READY/START_BATTLE/…`（`[ RAKLION ] State(%d) -> X`）。
- 奖励：`0x1404AD190` Add User；`CRaklion::BossEggDeleteAll` / `CRaklionSelupan::DeleteSelupan`（`0x1403D8CE0` 内）；**发奖未取到** ⇒ `待证`。
- 主侧：0 文件；DS 0。缺口 P3。

**6) ImperialGuardian**
- 数据：`0x140239BD0`(1716) 解析 `ImperialGuardianRenewal`：`NotifyTime/EventTime/TimeLimit/CloseTime/DefaultMonsterAIUnitNumber/SupportMonsterAIUnitNumber/EventLevel{Info:{MinLevel,MaxLevel,MinReset,MaxReset,Enabled}}/MonsterDifficult`。
- 入口：`0x140240510`(502) `CGImperialGuardianRenewalReqEnterRecv`（head `0xF7`，wire `0x37`；`0x140240400`=sub1），取 instance index/gate/zone level，失败重试。
- 持久化：DS 有 `EntryImperialGuardian` 列 + `ImperialGuardianRenewalWeeklyInfo` 周推送（`RegistrationPushFrames.cs:155`，`0xF3`）。
- 主侧：仅 `GameObjectProperties.cs:713` 绑定。缺口 P2（周阶梯 Day×Zone）。

**7) 迷宫**
- 数据：`0x14029E1C0`(1652) `LabyrinthOfDimension{EventMaps,GoblinMonster,MaxZoneOpen,MissionSettings{Type/Value/MonsterIndex/MonsterCount},MonsterAttributes}`；`0x14024E210`(1596) 排期 `Schedule{Week,Day,Number,Type}` + `WinningPoint/KillGoblin/FirstPlay/FastFinish/Event{Floor,First,Repeat}/RewardInfo/LeagueWinner`。
- 入口：`0x77/00` 查 → `0x14029B740`；`0x77/01` 进 → `0x14029BDD0`；`0x77/05` 移区；`0x77/20` 离。
- 奖励/持久化：任务 `RewardState/RewardRuud`（`0x1402A4000` 日志直证）、`0x1402A33D0` `CALC POINT`；DS `CLabyrinthHandler`（`0x77/00,01,08,09`）+ `LabyrinthSettlement` + `LabyrinthRewardClaim`（`RewardState=1`）**全实现**。
- 主侧：0 逻辑（2 处注释/绑定）。缺口 P2：**GS 侧只有 0**，DS 侧最完整。

**8) DungeonLeague**
- 数据：`0x1401C0F30`(1887) `CustomDungeonLeagueEvent{Enable,MinParty,MinUserInParty,SaveRankingPoint,EventMap,TicketIndex,EventPlayInfo{WarningTime,NotifyTime,EventTime,CloseTime,EventSchedule{Year,Month,Day,DayOfWeek,Hour,Min}}}`。
- 状态机：`0x1401C3A30` `SetState EMPTY`（`CScheduleManager` 继承、`[Dungeon League] Sync Start Time`）。
- 持久化：DS `0x4A` 直通 `INSERT INTO DungeonLeagueEventRanking`（`DataServerHost.cs:463`，`SqlTemplateHandler.cs:204`）。
- 主侧：0 文件。缺口 P3。

**9) 血色城堡**
- 配置：`0x140453E80`(523) 读 `BloodCastleEvent/BloodCastleMaxUser/NeedCloakToOpenInterface/…`（`GameServerInfo - Event.dat`）。
- 状态机：`0x1402D0610`(209) `SetState_EMPTY`（`CScheduleManager` vftable + 门/雕像位 + `SetGate/SetMonster/SetSaintStatue` 调用）、`0x1402D0DF0`(193) `SetState_CLEAN`、`0x1402D2290` SetMonster、`0x1402D20A0` SetSaintStatue；桥数（老季 8 桥）本轮**未逐条核** ⇒ `待证`。
- 入口：`0x9A/00`（wire `0x81`）→ `0x1402D35C0`（与 DS 入口共用一组 helper，如 `0x1403EB490/0x1404E2140/0x14048E280`）；限次列 `EntryBloodCastle`；DS 0x3D `RankingBloodCastle`（`DataServerHost.cs:457`）。
- 主侧：0 文件。缺口 **P2（首批施工域）**：DS 支撑最好（限次列 + 排名模板），最适合做框架首个验收域。

**10) Kanturu**
- 状态机：`0x1403A68F0`(317) `[ KANTURU ][ BattleOfMaya ] State(%d) -> NONE`、`0x1403A4F80`(224) `BattleStanby -> NONE`、`0x1403A88D0`(199) `BossMapMove`；入口 `0xD1/00,01`。
- 配置/奖励：**未取到** ⇒ `待证`（15f 称 6 态 + 6 槽时间表来自老季，S21 伪码本轮只验证到 4 个态名）。
- 主侧：0 文件；DS 0。缺口 P3。

**11) 混沌城堡**
- 状态机：`0x1401B6E70`(227) `SetState EMPTY`（70 房 ×20B、100 怪槽、23..44×75..108 门位、`[Chaos Castle Survival] Sync Start Time`、`GDChaosCastleSurvivalRenewallRanking`）、`0x1401B7350`(104) CLEAN、`0x1401B6260`(127) 状态分支（"Not enough users"）。
- 配置/入口：`0xAF/01,02`（经典）/`0xAF/03,05-08`（Survival 排期/入场/位置/排行/界面态）。
- 持久化：DS `CChaosCastleFinalHandler` 6 sub（`DataServerHost.cs:308-313`）+ 排行模板。
- 主侧：**半成品**——`MovementProtocol.cs:79/93` 的走速窗（0x3E8ms）已在生产路径 `GameServerHost.cs:1207` 拦截。缺口 P2：状态机/房间/结算全缺。

**12) EvoMon**
- 形态：**野外进化怪**（非副本）：`0x1402958A0`(759) `Set EvoMon Kill` / `CheckIsLevelUpCondition`（AuthUser、死亡态、距离、队伍内另一 auth user、memorized level、概率判定）；`0x1402926D0` KILL_LOG；`0x14034D990` 是 `GDCharacterInfoSaveSend`（**误聚类**）。
- 奖励箱：head `0x3E/08`（wire `0x66`）→ `0x140293550`；主侧 remap 到位（`ClientCodeRemap` Map[0x66]=0x3E）但 **无 case**。
- 持久化：DS `0xF1/00` 读 / `0xF1/01` 写（`WZ_EvolutionMonsterInfoLoad/Save`，`DataServerHost.cs:430-431`）。
- 主侧：`GameObjectProperties.cs:585-599` 共 14 条 EvoMon 属性绑定（4133/4144/4152/4156/4172/4176/4178/4180/4181/4182/4183/4184/4188/4192）+ `loadEventEntryLimit` 绑定；**0 业务**。缺口 P3。

**13) BossZone（Acheron / Ferea / Nixies / Swamp / LordSilvester / CoreMagriffi）**
- 装载：Ferea `0x140306430`(1751)：`Enable/HPPhase{Level0..4}/Summon{BeginX..EndY}`；Swamp `0x14049ECD0`(1522)：`Enable/MaxPlayer/GodOfDarknessBattleMinutes/MoveTownTime/SwampMonsterRegen/IsOriginalTime/Day,Hour,Min/SwampMonster/SummonPets{Time,Count}`。
- 驱动：`0x1404A27C0` 1s 节流统一跑（Ferea `ChkCrystalBallRegen`、Nixies 5 分钟超时清场 `[NixiesLake][LeaveBossZone] 5minute Time Over Boss Die`）。
- 子区：Acheron `0x1402B8DD0`(112)（Obelisk PlayGroupNum + 方尖碑/怪创建，`0x1402B9150` 是 `CScheduleManager` 子类 EMPTY）；LordSilvester `0x1403C1540`(1101) `ClearBattleInfo/DieLordSilvester/CheckStateOfTheHenchmen`；CoreMagriffi `0x1403CAFE0`(736) 真身/幻影双体（`Real/Fake Illusion index`、`exist previous illusion monster`）、`0x1402F9EA0`(209)。
- 入口：`0x76/01` 查、`0x76/02` 进、`0x76/03` 邀请、`0x76/21` Swamp 移动到 BossZone。
- 主侧：仅 `GameObjectProperties.cs:648-650` 三条 Swamp 绑定。缺口 P2；**三子项应参数化共用一套**（`[LordSilvester]`/`[CoreMagriffi]` 日志同形已有旁证）。

**14) CastleDeep**
- 仅 3 个业务函数：`0x1402E3050`(87) `SetState EMPTY`（`CScheduleManager` + `[Castle Deep] Sync Start Time`）、`0x1402E2F50`(63) `SetState START`、`0x1402E31F0`(155) AddMonster / `0x1402E3050` ClearMonster。
- 入口/奖励：**无**（排期开门 + 放怪）⇒ 原版本身很薄。主侧 0。缺口 P3（可与 BossZone 共用框架）。

**15) Crywolf**
- **只有 2 函数**：`0x140328A70`(149) 两块数组清零（无串）、`0x140328DE0`(25) `[ Crywolf ] Fail - Chang Map Attribute (State:%d)`。
- ⇒ **S21 没有 Crywolf 状态机/入口/奖励**（老季有 7 态，S21 未继承）。判定 **原版亦无（玩法面）**，主侧不实现是忠实；`GameObjectProperties.cs:536` 的属性槽保留即可。

**16) InvasionManager**
- 数据：`0x1403738C0`(1851) `InvasionManager{InvasionInfo{Name,RespawnMessage,DespawnMessage,BossIndex,BossMessage,InvasionTime,ShowRecount,ShowKillInfo,SendMsgMapGroup,Schedule{Year,Month,Day,DayOfWeek,Hour,Minute,Second},Respawn}}`。
- 状态机：`0x140375FA0`(81) `CInvasionManager::ClearMonster`（`CScheduleManager` 继承）。
- 主侧 0；DS 0。缺口 P3（纯运营，无奖励面）。

---

## 四、Top 缺口（P0 → P3）

> P0 定义 = 阻断进世界/存档/有对象可交互。**本面没有 P0**：16 域均不阻断登录/进图/存档。真正的 P0 依赖在 B 册（怪物/NPC 实体表、26000 槽）——没有它，任何活动"有人可打"都无法验收。

### P1-1 活动框架五件套（覆盖 16 域，**先做这一条**）

- **缺什么**：① 时段表（星期/时/分 + 每活动多条）② 五态状态机（BLANK/EMPTY/STAND/START/CLEAN + 每态 Proc）③ 维度槽（事件号/房间/关卡/怪槽）④ 结算发奖幂等（RewardState 0→1 + `GDInsertRewardUser`）⑤ 清场/回城/地图属性复位。并把它接到 `EventLoop` 的调度项上。
- **原版证据**：`0x14043C7C0`（装载 20+ 模块）、`0x1404A27C0`（1s 统一 Run）、`0x1403D8CE0`（全员 BLANK）、`0x1401B2BA0/0x1401B6E70/0x1401BAB20/0x1401B2910`（`CScheduleManager` 五态 + 50/70 槽 + `time64` 求下次）、`0x1401BB000`（周几→1/2/3）、`0x1401B8810`（地图位复位）。
- **主侧 file:line**：`EventLoop.cs:370`(Register)、`:463`(CollectDue)、`:680`(Start)、`:751`(TickOnce)、`:44`(EventStateStore)；**零调用者**（`GameServerHost.cs` 无 `new EventLoop`）。
- **依赖**：怪物/NPC 实体表（B 册 L4）、队伍表（已有 `GameObjectPartyTable`）、地图属性表（`MapCollisionTables` 已有）。
- **最小验收**：`[EventLoop] Enabled=1` 后宿主起 tick；注册 `chaos.survival` 一个真实项，`TickOnce` 在注入时刻完成 `EMPTY→STAND→START→CLEAN` 四跳并各发 1 帧；`EventStateStore` 的 DayTag 槽在跨日被 `RollDay` 清掉；异常拍不杀循环（`FailedTicks` +1）。

### P1-2 入场限次闭环（GS 发起 + 日界清零）

- **缺什么**：GS 侧 `0xEC/00` 读、`0xEC/01` 写、`8→EventType` 映射、按角色缓存、日界 `DELETE`；以及 `EventEntryLimitList` 的 Lua 绑定。
- **原版证据**：DS `0xEC` 帧（28B/写无回帧）；`0x140079F30` 把 `EventEntryLimitList` 塞进 Lua；GS 侧 8 列顺序 = BC/CC/DS/DoubleGoer/IG/ITL/BattleBoss/MazeOfDimensions。
- **主侧 file:line**：DS 已全实现 `CEventEntryLimitHandler.cs:44-53/183`、注册 `DataServerHost.cs:215-216`；**GS 0**（`GameObjectProperties.cs:569` 只有 `loadEventEntryLimit` 绑定）；日界清 0（DS 只有 ItemDropLimit/BattlePass 两个 10s 环 `DataServerHost.cs:734/785`）。
- **依赖**：P1-1 的状态槽（用 `DayTag`）。
- **最小验收**：角色进 BC 一次 → GS 发 `0xEC/01`（EventType=0）→ DS 行值 +1；再进被拒并回原版拒绝帧；跨日 GS 发 `0xEC/01` 归零（或 DS 10s 环 DELETE），台架断言 8 列不串位。

### P2-1 首批可玩域：血色城堡 + 恶魔广场普通场 + 混沌城堡 Survival

- **为什么是这三个**：DS 支撑最好（BC 有 0x3D 排名 + EntryBloodCastle；DSN 有 0xFC/03|05 + EntryDevilSquare；CC 有 6 sub + 排行），且状态机结构最清晰（`0x1402D0610` / `0x1401E9D30` / `0x1401B6E70`）。
- **主侧 file:line**：全 0；CC 只有 `MovementProtocol.cs:79/93`。
- **最小验收**：每域 1 张图、1 个房间、4 态、1 条结算（BC 名次→物品；DSN 排名分；CC 存活排名），回城与怪清干净。

### P2-2 入场路由与资格门（活动图传送 + 等级/门票/队伍）

- **缺什么**：`0x1404AD190` 等价物（活动换图 + 人数校验 + 非法踢回）与 `CheckEnterLevel/CheckEnterFreeTicket/CheckEnterItem` 三段门。
- **原版**：`0x1404AD190`（85 调用者）、`0x1403EB490`（263 调用者，活动入口与 DS/BC 共用的公共 helper 之一；语义未逐一反编译）以及 BC/IG/Doppel 各自的 `MinLevel/MaxLevel/MinReset/MaxReset/EntryLevel` 配置。
- **主侧**：`MapMoveEngine`/`TeleportTables` 有换图，**无活动调用方**；无任何 `CheckEnter*`。
- **最小验收**：越级/无门票/人数不足三支各回原版拒绝帧；合法者落点与配置 StartX/StartY 一致。

### P2-3 迷宫 + 亚卡战场 + 帝国要塞（DS 已就绪，只缺 GS）

- **原版**：`0x14029E1C0/0x14024E210`（迷宫装载/排期）、`0x14018C7C0/0x14018F5D0/0x140190FC0`（Arca 装载/周几/主循环）、`0x140239BD0/0x140240510`（IG 装载/进入）。
- **DS 证据**：`CLabyrinthHandler` 4 sub + `LabyrinthSettlement` + `LabyrinthRewardClaim`（`RewardState=1` `LabyrinthRewardClaim.cs:112`）；`CArcaBattleF8Handlers` 22 handler；IG 周推送 `RegistrationPushFrames.cs:155`（`0xF3`）。
- **最小验收**：迷宫 1 层 1 任务（`RewardState 0→1` 只发一次）；Arca 1 场（报名→开战→占方尖碑→胜公会写入）；IG 1 个 Day×Zone 台阶。

### P2-4 BossZone 六子区（参数化一套，不写六套）

- **原版**：Ferea `0x140306430`、Swamp `0x14049ECD0`、Acheron `0x1402B8DD0`、LS `0x1403C1540`、CM `0x1403CAFE0`；驱动统一在 `0x1404A27C0`。
- **主侧**：仅 3 条 Swamp 属性绑定 `GameObjectProperties.cs:648-650`。
- **最小验收**：`0x76/02` 进入 → 阶段怪刷新（HPPhase/Level0..4）→ 死亡/超时清场（Nixies 5 分钟语义）→ 奖励箱/掉落一次。

### P3-1 Raklion / Kanturu / Doppelganger / CastleDeep / Invasion

- 共同点：**DS 0 支撑、无客户端报名口、纯排期**；实现成本高、可玩性收益中低。
- **最小验收**（任一域）：排期到点自动开门 → 玩家被送入 → 2 个阶段 → 清场回城；无客户端帧。

### P3-2 活动奖励码族收口

- **现状**：`EventRewardProtocol.cs:42-45` 4 码，宿主 `GameServerHost.cs:1047` 接、`:2228` 只打日志；`0x95` 生产不可达（§五-3）。
- **最小验收**：`0x9D` 抽签登记落 DS（原版只发 DEVS）；`0x4F` 遗物箱在 `obj+5360` 会话态建模后发拒绝帧；`0x95` 从注册面移除或标注 dead。

---

## 五、本轮新发现 / 推翻的旧结论 / 仍待证

### 5-1 新发现

1. **事件总管双函数（结构已证、类名无字符串）**：`0x14043C7C0`（装载 20+ 模块，源 `Data\GameServerInfo - Event.dat` + 各活动 `.txt`）+ `0x1404A27C0`（1s 节流统一 `Run()`，含 Ferea/Nixies 清除）。这比旧账"各活动自计时"的描述更集中 ⇒ **一个框架覆盖 16 域**有了硬证据（不是设计建议）。
2. **`CScheduleManager` 是活动基类，不是世界调度器**：8 个活动类共用其 vftable + 五态 + 50/70 槽；旧结论"函数内局部 vtable ⇒ 不是调度器"只对"世界 tick"成立，**对活动层不成立**。
3. **`0xDD`（DSN 报名/接受）在分派器有 case 221**（`0x1401ED0A0`/`0x1401ED520`），**推翻 A 册"0xDD 原版无 handler"**；同批 `0xDB/0xE7/0xE8` 也各有 case ⇒ A 册 72 码清单须整体重核。
4. **新域 `TormentedSquareBattle`**：`0x1401E40E0`（1,376 行）解析 `TormentedSquareBattle{Time,StartIn,WaitingArea,Round,AfterRound,AfterBossRound,TownSpawn,EventSchedule}`，被聚进"恶魔广场族"Top2。**16 域清单之外还有至少 1 个 S21 活动域**（另有 `BossBattleEvent`、`CustomEventDrop`、`CustomPvPZone`、`HuntingZone` 等配置名）。
5. **活动入口共 11 个 head 家族**（`0x76/0x77/0x90/0x9A/0xAF/0xBF/0xD1/0xDD/0xF7/0xF8` + EvoMon `0x3E`），全部可回分派器；**5 域无客户端入口**（Doppel/Raklion/Crywolf/CastleDeep/Invasion）⇒ 这 5 域必须 GS 自驱。
6. **入场限次在 S21 被塞进 Lua**（`0x140079F30` → `EventEntryLimitList`）：说明"限次判定"有一部分在脚本层，主侧 Lua 宿主没有任何 event 绑定 ⇒ 即使补了 0xEC 帧，脚本侧判定仍缺。
7. **`0x1403C3DF0` 不是 LordSilvester 专属**：同函数含 `[CoreMagriffi] regen`、`[EvoMonRenewal] REGEN_EVOMON`、`CInvasionManager::DeleteMonster`、`CConfusionStone::SummonRespawnProc` ⇒ 是"怪刷新/战斗信息"共用段；GS-生产接线 L3 的归属需订正。
8. **`0x1403C1540` 内含 `[DSN] Monster Dropped (Gremory->CREATE)`** ⇒ BossZone 与 Gremory 掉落链共用一段，奖励面不是各域独立。

### 5-2 推翻/修正旧结论

| 旧结论 | 本轮 | 证据 |
|---|---|---|
| 15f G-8 Crywolf ★★★★☆（S21 有状态机） | **推翻**：S21 只有 2 函数/49 行，无状态机/入口/奖励 | `0x140328A70` 数组清零、`0x140328DE0` 一条地图属性日志 |
| 15f F9/F20 无 `RewardState 0→1` | **DS 侧已过期** | `LabyrinthRewardClaim.cs:112` |
| 15f F5 入场限次"只读 5/9 列" | **DS 侧已过期**（8 列读 + 8 列写） | `CEventEntryLimitHandler.cs:44-53/183` |
| A 册 72 码"原版也无 handler" | **至少 4 码证伪**，其余待核 | `sub_1404162C0` case 219/221/231/232 |
| EventLoop 注释的宿主 5 处行号 | **已过期**（4210/4265/4349/4438/4513 → 4556/4611/4695/4786/4861） | `grep PeriodicTimer GameServerHost.cs` |
| "13 活动域合计 955 函数/162,281 行" | **规模量级成立，但含跨域大函数与误聚类**（DS 簇 Top1/Top2 是别的域） | §五-1-4、`EvoMon` Top1 误聚类 |

### 5-3 仍待证

1. **`0x95`（GoldenArcher）可达性**：`EventRewardProtocol` 声称 wire `0x55`，但本构建 `ClientCodeRemap.Map[0x55]=0x55` 且 `ToWire(0x95)` 会抛"无 wire 源"；`sub_1404162C0` 的 `case 149`（0x95）真实存在。⇒ 需查 **另一条归一化路径**（`0x1401A4420` 之外的入口）或判定该 handler 为 dead。**当前不建议按"已接线"计**。
2. **Raklion / Kanturu 的奖励与限次**：未取到 `GiveReward*`/`GDInsert*` 直证（只有 BossEgg/Selupan 删除与状态日志）⇒ 待逐函数读 `0x1404338C0/0x140433540`。
3. **BossZone 六子区是否同一套机制**：LS/CM 日志同形 + 同一驱动函数是强旁证，但 Ferea/Swamp 的配置键完全不同（HPPhase vs GodOfDarkness）⇒ "参数化一套"可能是 2 套（Ferea/Swamp 一套、Acheron/LS/CM 一套）。
4. **`0x140329C50` / `0x140334B10` 属于哪个活动**：两者都继承 `CScheduleManager` 且被 Crywolf 邻域/`0x140334650` 调用，**无字符串** ⇒ 未定。
5. **`Crywolf` 是否真在 S21 被裁掉**：只有 2 函数，但也可能其逻辑被并入 `0x1403423F0`（3,213 行大函数里出现了 `[ Crywolf ]` 串）⇒ 需读该大函数的 Crywolf 分支。
6. **5 个无客户端入口域的"开门"由谁触发**：目前只知 `0x1404A27C0` 每拍跑；具体是配置时刻到点自动开，还是 GM `StartEvent` 命令触发，未取证（GM 族见 A 册 N-1）。

---

## 六、附录：复核命令与地址清单

```bash
cd "E:/MU单机/S20S21服务端逆向"
# 域函数簇（按日志 tag）
PYTHONIOENCODING=utf-8 python -c "import json,glob; ..."   # 见下"硬标签统计"
python S21-GameServer/tools/gs_kw.py "[DSN]"          # gs_kw 口径 23 函数（正文 tag 口径 26，见下）
python S21-GameServer/tools/gs_kw.py IllusionTemple   # 12
python S21-GameServer/tools/gs_kw.py BossZone         # 20
python S21-GameServer/tools/gs_kw.py Raklion          # 22（含共用 0x1404AD190）
# 单函数正文
python S21-GameServer/tools/gs_fn.py 0x1401e9d30            # DSN 状态机
python S21-GameServer/tools/gs_fn.py 0x14043c7c0 --ctx 60   # 事件总管 LoadAll
python S21-GameServer/tools/gs_fn.py 0x1404a27c0            # 事件总管 Run
python S21-GameServer/tools/gs_fn.py 0x1401b2ba0 --ctx 95   # CScheduleManager EMPTY
python S21-GameServer/tools/gs_fn.py 0x1403d8ce0            # 全员 SetState BLANK
# 分派器入口（内码 head → handler）
python S21-GameServer/tools/gs_fn.py 0x1404162c0 | grep -n "case 221LL\|case 144LL\|case 154LL\|case 175LL\|case 247LL\|case 248LL"
# 名字映射器（head/sub 名）
python S21-GameServer/tools/gs_fn.py 0x140280270 | grep -n "CGDevilSquareEnterRecv\|CGImperialGuardianEnterRecv"
```

**硬标签统计口径**：遍历 `ida_pseudo/GameServer_pseudo/shard_*.json`，对每个函数正文匹配 `"[TAG]"`/`"TAG"` 字面量（含 `[ RAKLION ]`、`[ KANTURU ]` 带空格形态），累计函数数与 `len(body.splitlines())`；`[ Crywolf ]` 的第二处命中在 `0x1403423F0` 属杂串，已剔除。

**关键地址速查**

| addr | 语义 | shard |
|---|---|---|
| `0x14043C7C0` | 事件总管 LoadAll（暂名；20+ 模块构造） | 016 |
| `0x1404A27C0` | 事件总管 Run（暂名；1s 统一 tick） | 017 |
| `0x14035EB30` | 事件 worker（`case 4` → Run） | 014 |
| `0x1403D8CE0` | 全员 SetState BLANK | 015 |
| `0x1401B2BA0` / `0x1401B6E70` / `0x1401BAB20` / `0x1401B2910` | CScheduleManager：EMPTY / CC-EMPTY / 服务器门 / 五态 | 010 |
| `0x1401BB000` / `0x1401BB160` / `0x1401B8810` | 周几→BattleType / 取 Type / 地图位复位 | 010 |
| `0x1404AD190` | 活动换图/加人（85 调用者） | 017 |
| `0x14048E280` / `0x1404CA2E0` | 客户端帧发送（1013）/ DEVS 上行（267） | 017 |
| `0x140079F30` | `EventEntryLimitList` → Lua | 004 |
| `0x1404162C0` | 主分派器（136 顶层 case） | 016 |
| `0x140280270` | 码名映射器（409 case） | 012 |
| `0x140440320` | GameServerInfo 装载（活动开关/排期键） | 016 |

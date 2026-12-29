# DS-L3 · 非包面复核（持久化 / 跨进程契约 / 宿主 / 交付可复现性）2026-10-25

> 只读审计。未修改任何 `.cs` / `.ini` / 既有账本；未执行任何 `git add/commit/stash/checkout/clean`。
> 权威口径：**实测 > 反编译 > 抓包**（`文档/项目总览/权威源声明_2026-09-11.md`）。
> **台架绿 ≠ 真库对 ≠ 真机对**：本仓 L6 真机/真库现值 = **0**，凡只有夹具/内存库/台架证据的条目一律标 `夹具级`。
> 不引用 `S21/ServerSource/src`（`.gitignore` 旧快照）、不引用 `FeatureCatalog.cs` 当完成度依据。

---

## 一页结论

1. **台架与门全绿可复跑，但前门红 5 道**（G1 G3 G6 G8 G10），**DS 只背 G10**：`跟踪 164 / 磁盘 181`。
   ⚠ 与 27 册基线（4 红 G1 G2 G8 G10）相比：**G2 转绿、G3+G6 新增红 ⇒ 门账已漂**。
2. **持久化 = 交付态真开库（`CaptureOnly=0`），但真库执行证据 = 0**。早退 **195** 处（历史 206→195 成立）。
   `SqlConnectionFactory.Create()`（唯一真连库入口）在**整个台架里从未被调用过一次** —— bench 的 live 模式手工注入 `NullDbConnectionFactory`。
   ⇒ 全部 296 叶的落库分支只有**内存夹具**证据。
3. **跨进程契约是本 lane 最大的洞**：DS 有 92 head / 296 叶，**GS 只对 7 个 head 有生产发送点 ⇒ 85 族零发送点**；
   回程方向 GS 只消费 6 个 head，DS 主动广播的 0xE0 / 0x05/01 / 0xF8/3A / 0x1E / 0x20 / 0x21 / 0x72 / 0x11 **全部零 GS 消费者**（正是 EXDS 侧踩过的「单方面做完 = 正确的死数据」）。
4. **交付不可从 git 复现，且比旧账更糟**：未跟踪源码 **9 → 17 个 `.cs`**；`src/Data/` 3 个启动载荷**全部未入库**；
   `DataServer.ini` 被 `.gitignore:52` 的 `*.ini` 整体忽略（连模板 `DataServer.ini.template` 本身也未跟踪）。
   ⇒ **新克隆：编译必失败**（已跟踪的 `Program.cs`/`DataServerHost.cs`/`DataServerOptions.cs` 直接引用未跟踪符号）**+ 即使补源码也启动终止**（BattlePass 装载致命支）。
5. **凭据面 P1-6 基本已清**（5 个 DS 工具改用 `MU_DB_PASS` 环境变量并缺量即退），但**残留 1 处真口令入库**：
   `S21-DataServer/tools/sql_trace.ps1:32  [string]$Password = 'MuDevs@S20'`。
6. **旧账 6 条已失效需订正**：P2-5（`GuildRegistry` 活引用）**已修**、P1-2（0xFD/10 零应答）**已修**、
   24 册 §3.5「`CaptureOnly=1` 头号陷阱」/「`UseControlIP` 注释掉默认 true」/「准入锁死」**三条均已过期**、
   24 册 §3.5「`DbServer` 零读者」**已过期**、P2-9「`RestoreDay` 主侧缺键」**已过期**（键已存在，值为 0）。

---

## C1 · 台架与门现值（全部 2026-10-25 实跑）

| # | 命令 | 结果 | 末行原文 |
|---|---|---|---|
| 1 | `dotnet build S21-DataServer/src/MuServer.DataServer.csproj -c Release --nologo` | exit 0 · **0 警 0 错** | `已用时间 00:00:08.37` |
| 2 | `… bin/Release/net8.0/DataServer.Rewrite.dll --self-test` | exit 0 · 480 行 | `CROSS-SERVER TEST PASSED (scripted SQL + loopback TCP; no live database writes)` |
| 3 | `… --cross-server-test` | exit 0 · 479 行 | 同上 |
| 4 | `… --integration-test` | exit 0 · 355 行 | `INTEGRATION-TEST PASSED: registration table (conflict-free), coalesced/split frame capture, per-head census accounting, live status contract.` |
| 5 | `python S21-DataServer/tools/gap_reconcile.py` | exit 0 | 见下 |
| 6 | `python S21-GameServer/tools/preflight.py` | **exit 1** | `PREFLIGHT FAILED —— 5 道门未通过：G1 G3 G6 G8 G10` |

产物**无 RID 子目录**（`bin/Release/net8.0/`，与 ChatServer/ConnectServer 不同）。
`--self-test` **自带** cross-server serial / host / test 三段（第 1 / 62 / 471 / 480 行四条 PASSED），
⇒ `--self-test` 与 `--cross-server-test` 输出几乎同构（480 vs 479 行），**不是两套独立证据**。

构建/自检 PASSED 原文四条（`--self-test` 内）：
```
SELF-TEST PASSED: C1 + DEVS registration parse (4-field ServerInfo family), … the FeatureCatalog path/registration self-check.
CROSS-SERVER SERIAL PASSED: real handler SQL branches + 80B TCP replies, zero policy, overflow, pet failure, DropLimit SQL/failures, cancellation, send failure
CROSS-SERVER HOST PASSED: two registered GS + unregistered socket, E0/50+51, simultaneous relay, no duplicate replies
CROSS-SERVER TEST PASSED (scripted SQL + loopback TCP; no live database writes)
```

**gap_reconcile 末段原文**（需 `PYTHONIOENCODING=utf-8`，否则 GBK 控制台整片乱码）：
```
[当前源码推导] 注册键(唯一,含head通配) = 321   无法解析 = 0
主档 296 行 → 当前覆盖 288 (97%)   未覆盖 8
对比: profile 快照(旧)标 rewritten=True 仅 134  →  本轮较旧快照新覆盖 154 项
  有真帧可交叉验证 (observed=True): 6   ← 最该做, 能打 A/B 证伪
  零样本只能合成帧 (observed=False): 2   ← 无独立验证, 风险最高
  A 真·空白(head 完全没注册): 0
  B head 在、此项 sub 未命中  : 0
  C 粒度存疑(profile 记 head 级、重写按具体 sub 注册): 8
```
未覆盖 8 项（全 C 档）：`0x05/-` `0x0C/-` `0x1A/-` `0x23/-` `0x7C/-` `0x90/-` `0xE9/-` `0xEC/-`。
⚠ **97% 是「路由可达」口径**，不是「落库/真机」口径。

**preflight**：`preflight.py` **不在 DS 树下**，只有 `S21-GameServer/tools/preflight.py` 一份（全仓共用）。
门总数 **17**（G1~G17，`grep -oE '"G[0-9]+"' preflight.py | sort -u` = 17）。红 5 / 绿 12。
DS 背的门 = **只有 G10**：
```
G10（跟踪口径闭合）失败明细：
      ⛔ S21-DataServer    跟踪 164 / 磁盘 181
      ⛔ S21-EXDataServer  跟踪   9 / 磁盘  17
      ⛔ S21-GameServer    跟踪 147 / 磁盘 161
      ⛔ S21-JoinServer    跟踪  19 / 磁盘  21
      ⛔ 磁盘有、git 无 —— 41 个（未跟踪的源码）
```
其余四红归属：G1/G8 = GS 台账与代码地图；G3 = 文档索引差集；G6 = 根 README `.cs` 承载行。
**DS 一行都不背 G1 G3 G6 G8** ⇒ 27 册 §五.1「完成后 G10 应转绿，G1/G2/G8 属其他服 lane」的判定成立，但红门清单需从 4 条改为 5 条。

### C1 缺口清单

| 级别 | 缺口 | 影响 | 前置 |
|---|---|---|---|
| P2 | 台架门账漂移（27 册记 4 红 G1 G2 G8 G10 ⇒ 现 5 红 G1 G3 G6 G8 G10） | 按旧册核对前门会漏 G3/G6 两道 | 以实跑为准回改 27 册 §四.6 |
| P2 | `--self-test` 内嵌 cross-server 三段 ⇒ 三个入口非独立证据 | 「self + cross + integration 三绿」实际只有两份半证据 | 无（登记即可） |
| P1 | `gap_reconcile` 需 `PYTHONIOENCODING=utf-8` 才可读，否则输出乱码 | 交接/复现时末行不可核对 | 工具内加 `sys.stdout.reconfigure` |

---

## C2 · 持久化到底通不通（L-1 层）

### C2.1 CaptureOnly 四处现值（口径**不一致**，且交付态不可复现）

| 位置 | 现值 | 判定 |
|---|---|---|
| `DataServerOptions.cs:49` | `public bool CaptureOnly { get; init; } = true;` | **默认 true** |
| `DataServerOptions.cs:138` | `CaptureOnly = ini.GetBoolean(section, "CaptureOnly", true),` | 缺键回退 **true** |
| `DataServer.ini:25` | `CaptureOnly = 0` | **交付态真开库** ✅ |
| `IntegrationSelfTest.cs:32` | `CaptureOnly = true,` | 台架空转 |
| `Program.cs:42-44` | `options = options with { CaptureOnly = captureOnly != 0 };`（`--capture-only` 覆盖） | 运行期可改 |

- 24 册 §3.5 的「**头号陷阱 `CaptureOnly = 1`**（`DataServer.ini:15`）」**已过期** —— 现值 0，行号 25。
- ⛔ 但 **交付态不可复现**：`.gitignore:52` = `*.ini` ⇒ `DataServer.ini` **不入库**（`git check-ignore -v` 实证）。
  `!*.ini.template`（:53）确实放开了模板，**而模板本身也未跟踪**（`?? S21-DataServer/src/DataServer.ini.template`）。
  ⇒ 新克隆取不到 ini ⇒ `DataServerOptions.Load` 走**缺键回退 true** ⇒ **静默进入 CaptureOnly 空转态**，
  195 处写支全早退，进程照样启动成功。这是最坏的一种失败方向（**配置缺失 = 静默降级，不是致命**）。

### C2.2 早退计数现值 = **195**（历史 206→195 成立）

```
grep -rn --include=*.cs -E "if\s*\(\s*_options\.CaptureOnly\s*\)\s*return" . | grep -v /bin/|/obj/  →  195
按目录：195 全部在 Handlers/
```
形态全部是 `if (_options.CaptureOnly) return;`（无「捕获后仍回帧」的例外）。
另有 4 处**非早退型**分支：`DataServerHost.cs:780`（探针 skipped）、`:991`（DropLimit 循环 `continue`）、`:1051`（BattlePass 循环 `continue`）、
`RegistrationHandler.cs:81`（`? 0 :` 三元）⇒ **调度循环在 CaptureOnly 下整体空转**，不只是 handler 层。

### C2.3 真库路径：两条串都在，**Open() 零执行**

`Repositories/IDbConnectionFactory.cs`：
- DSN 路径（`:60-61`，原版语义）：`DSN={OdbcDsn};UID={..};PWD={..};Database={..};`
- 无 DSN 路径（`:62-63`，重构侧新增，非原版）：`Driver={DbDriver};Server={DbServer};Database={..};UID={..};PWD={..};`
- `SqlConnectionFactory.Create()`（`:91-95`）= `new OdbcConnection(ConnectionString); conn.Open(); return conn;` —— **无连接池参数、无 ConnectTimeout、无 CommandTimeout、无重试、无重连**。

启动期探针 `DataServerHost.ProbeDatabase`（`:778-797`）：`CaptureOnly ⇒ "skipped"`；`catch ⇒ WARN + "failed" + **不抛**`。
⇒ **连不上不终止进程** ✅（实测证据：`--self-test` 日志 `mode=live … dbProbe=failed dbPath=dsn=MuOnline`，进程跑完 480 行 exit 0）。
`status.json` 含 `dbProbe` 字段（`:1172`）。

⛔ **最硬的一条证据缺口**：`SqlConnectionFactory` 在全仓只被引用两处 ——
`DataServerHost.cs:268`（CaptureOnly=0 时的默认工厂）与 `SelfTest.BatchU.cs:26`（**只断言连接串字符串**）。
台架的 live 模式**手工注入了 NullDb 工厂**：`SelfTest.CrossServerHost.cs:18-19` =
```
ListenPort = 0, CaptureOnly = false, UseControlIp = false
}, log, new NullDbConnectionFactory());
```
⇒ bench 里那条 `[DB] probe FAILED: InvalidOperationException: CaptureOnly=1 — no DB writes in census mode.`
**不是真库连不上，是夹具工厂自抛**。
⇒ **ODBC 两条路径的 `Open()` 从未执行过一次**（台架 0 / 真机 0）。落库正确性证据等级 = **夹具级**。

### C2.4 SQL 面证据缺口（过程名清单）

分母语料：`reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv`（**已入库**，`git ls-files` YES，296 行 / 92 head）
与 `reverse-artifacts/analysis_outputs/ds_all_functions.c`（原版 DS 伪码）。

| 指标 | 现值 |
|---|---|
| 我方 `.cs` 内 distinct `WZ_*` | **105** |
| 原版 DS 伪码内 distinct `WZ_*` | **76** |
| 原版有、我方无 | **1** = `WZ_SaveITLUserPoint`（与 24 册 §3.3 一致，属命名/日志差异） |
| **我方有、原版 DS 伪码查不到** | **30** 个 |

零执行证据的过程名清单（我方在写、**S21 DS 伪码 0 命中** ⇒ 出处不是 S21 DS，而是 GS 伪码/老季 SQL 语料）：
```
WZ_BombHuntLogSetSave  WZ_BombHuntSetDelete  WZ_BombHuntSetSave  WZ_CS_（残缺串）  WZ_CS_GuildSet
WZ_CW_InfoSave  WZ_CustomArenaRanking  WZ_CustomMonsterReward  WZ_DSF_GetReward
WZ_DevilSquareFinal_RenewPartyRank  WZ_EvolutionMonsterInfoSave  WZ_GuildMemberBuffDelete
WZ_HuntingRecordDelete  WZ_HuntingRecordInfoSave  WZ_HuntingRecordInfoUserOpenLoad
WZ_HuntingRecordInfoUserOpenSave  WZ_ITL_GetUserEnterCnt  WZ_ITL_GiveReward  WZ_ITL_RenewGuildRank
WZ_ITL_UpdateGuildEnterCount  WZ_ITL_UpdateGuildPoint  WZ_ITL_UserRewardRenew
WZ_LabyrinthClearLogSetSave  WZ_MonsterKillCount  WZ_PeriodBuffDelete  WZ_PeriodBuffInsert
WZ_SetEnhanceResetInfo  WZ_SetMasterResetInfo  WZ_SetResetInfo
```
⇒ 24 册 §3.3 的「**WZ 命中 89/90**」口径**与本次复算不可比**（它拿 90 过程做分母、只算命中；
本次算出我方引用集比 S21 DS 伪码**多 30 个名字**。这 30 个是**参数/列名/存在性三重未证**的高危面，
其中 `WZ_CS_` 是插值残缺的碎片，本身即代码缺陷）。

**事务/隔离/回滚支证据**：全 DS 只有 **2 个 handler 文件**开事务 ——
`CQuestKillCountSaveHandler.cs:82`（`IsolationLevel.Serializable`）+ `:139` Rollback；
`WarehouseHandler.cs:94/364`（Serializable）、`:298`（默认隔离级）、Rollback 共 6 处（`:126/137/153/165/325/341`）。
其余全部逐语句自动提交。
⇒ **回滚支的唯一证据 = `CrossServerTestDb.cs:43-54` 内存事务夹具**（夹具级）；
真 SQL Server 上 Serializable 的锁行为/死锁/回滚从未验证。

### C2.5 连接池 / 重连 / 超时 / 并发

`grep -iE "Pooling|Connect Timeout|CommandTimeout|Enlist|retry|reconnect" S21-DataServer/src --include=*.cs` ⇒ **生产代码 0 命中**。
命中的 4 条全在测试侧：`CrossServerTestDb.cs:65`（夹具 CommandTimeout override）、`SelfTest.BatchM.cs:23/198`（重置重试判据）、`SelfTest.CrossServerSerial.cs:76`（「DB 失败不触发重试」断言）。
连接创建点 **248 处**（`_db.Create()` / `_dbFactory.Create()`）⇒ **每帧一次物理 ODBC 握手**，无池、无复用、无上限保护。
旧账 P3「DS 无连接池」**现值成立**。

### C2.6 跨服轮强化留下的配额竞争（文档自认未解）

`S21-DataServer/docs/2026-10-25-DataServer跨服联动修复与验收.md`：
- `:11` —— 「每条连接串行写帧，开始发送后异常会关闭连接，防止残帧后继续拼接新帧」「发送失败不再误入 DB 异常支补发另一帧」；
  同句自认「**同会话并发、无歧义重试以及跨连接迟到回复仍需双方协议协商**」。
- `:30` —— 「同一 DS 进程共享 DropLimit 的分配锁…… **多 DS 进程共享一库的配额竞争仍需要数据库层原子分配契约**；
  取号/初始化失败可能消耗号段或限额，本轮采用**保守拒绝且不自动补偿/重试**」。
- `:49` —— 「发送故障不重取号」⇒ 号段已耗但未交付。

⇒ 三个未解：① 跨 DS 进程原子分配（无 DB 层 upsert/`OUTPUT inserted.*` 契约）；② 失败消耗的号段/限额不回滚（无事务，见 C2.4）；③ 迟到回复跨连接无归属。

### C2 缺口清单

| 级别 | 缺口 | 影响 | 前置 |
|---|---|---|---|
| **P0** | **真库执行 = 0**：`SqlConnectionFactory.Create()` 从未跑过（bench 注入 NullDb 工厂 `SelfTest.CrossServerHost.cs:19`） | 296 叶的落库分支全部是**夹具级**代码；列名/参数/类型/权限未证 | 可连 SQL Server + S21 schema/WZ 过程/种子行 + `DataServerODBC` DSN |
| **P0** | **交付 ini 不入库**（`.gitignore:52 *.ini`）且模板也未跟踪 ⇒ 新克隆静默 `CaptureOnly=true` | 失败方向为**静默降级**：进程正常启动、195 处写支全早退、日志不明显 | 把 `DataServer.ini.template` 入库 + 缺 ini 时改致命或 WARN |
| **P1** | 30 个 `WZ_*` 过程名在 S21 DS 伪码 0 命中（含残缺串 `WZ_CS_`） | 出处不属 S21 DS，真库上大概率「过程不存在」 | 逐个回 `ds_all_functions.c` / GS 伪码定源，或改走已证过程 |
| **P1** | 无连接池/无 ConnectTimeout/无 CommandTimeout/无重试；248 处每帧一次握手 | DB 抖动时 GS 侧帧堆积、DS 线程放大；真库首连可挂 15s+ | 串里显式加池/超时 + 单连接复用或池化 |
| **P1** | 事务只有 2 个 handler（Quest 0x0C/30、Warehouse 0x05），其余逐语句自动提交 | 多语句存档/仓库部分失败留脏行；号段被消耗不回收 | 真库执行先跑通，再扩事务面 |
| **P1** | 回滚/Serializable 分支**只有内存夹具证据** | 真锁行为、死锁、隔离级偏差未证 | L6 首批 |
| **P2** | 多 DS 共享一库的配额竞争未解（文档 `:30` 自认） | 多 DS 部署下限流/取号双发或漏发 | DB 层原子分配契约 |
| **P2** | 调度循环（DropLimit `:991` / BattlePass `:1051` / WeeklyRoll）在 CaptureOnly 下整体空转 | 周清零/战令季切换在生产误配时静默失效 | 同 P0 ini 项 |

---

## C3 · 跨进程契约（DS 就绪 ≠ 能跑）

### C3.1 GS→DS 发送点现值 = **7 个 head 族**（旧账 4 个调用点已过期）

DS 帧的**唯一生产出口**是 `UpstreamConnection.TrySendToUpstream/SendToUpstream`，
`_upstreams` 里按名 `"DataServer"` 取连接（`GameServerHost.cs:371` 建链）。逐点：

| # | DEVS head | 构造点 | 发送点 | 触发 |
|---|---|---|---|---|
| 1 | `0x01` 角色列表 | `CharacterListProtocol.cs:118` | `GameServerHost.cs:4348` | 客户端拉列表 |
| 2 | `0x02` 建角 | `CharacterOpsProtocol.cs:251` | `GameServerHost.cs:4403` | `HandleCharacterOpRequest` |
| 3 | `0x03` 删角 | `CharacterOpsProtocol.cs:263` | `GameServerHost.cs:4412` | 同上 |
| 4 | `0x04` 选角 | `CharacterOpsProtocol.cs:271` | `GameServerHost.cs:4422` | 同上（前置 `FlushBeforeCharacterSelect`） |
| 5 | `0x30` 角色存档 | `CharacterSaveProtocol.cs:139` | `GameServerHost.CharacterSave.cs:61` | `:112` 周期 + `GameServerHost.cs:806` SessionClosing |
| 6 | `0x07` 物品序列号 | `ItemSerialProtocol.cs:25` | `GameServerHost.ItemSerial.cs:29` | 任务物品掉落，且被 5 道前置门收窄（`:13-18`） |
| 7 | `0x05/0x40` 仓库罚金 | `LuaCalcHostApi.cs:1508`（←`:1497`） | `GameServerHost.cs:746` | 仅 Lua 桥调用 |

- **DEVS 帧头**：`[0]=0x38 [1..4]=len [5]=0xF9 [6]=sub [8]=head`（`GameProtocol.cs:143`）。
- **仍零 GS 发送点 = 85 / 92 head 族（289 / 296 叶）**。
  00 册 L3 的「66 族里 60 族零发送点」是**旧分母 + 旧计数**；现分母 92、现通 7 ⇒ **85 族零发送**（缺口按分母同步放大）。
- **`GuildProtocol.BuildDataServerFrame`（`GuildProtocol.cs:355`）= 0 生产调用者**，全仓唯一引用是
  `GuildProjection.cs:369` 的一句注释「DS '0x38' 帧……由调用方发出」——**调用方不存在**。
  `BuildGuildMemberAddDsFrame` 同样 0 调用者。⇒ 公会入会/联盟链在 GS 侧**仍是零发送**（00 册 §〇.3「入会申请恒回 E2 04」现值成立）。
- 存档链 `0x30` **已双向接通**（GS 发 + DS 有 handler），但 `SaveCharacter` 无第三类触发（原版有退出/掉线/周期/事件四类；我方只有周期 + 掉线/关停两处），
  且 `GameServerHost.CharacterSave.cs:52` 自己写明 `DB commit unconfirmed (no ACK)` ⇒ **0x30 无应答，落库成功与否 GS 永远不知道**。

### C3.2 DS→GS 回程消费 = **6 个 head**，其余全落 `_unhandledDataReplies`

`GameServerHost.OnDataServerFrame`（`GameServerHost.cs:4448`）的完整消费表：

| DS head | GS 消费者 | 位置 |
|---|---|---|
| `0x07` 序列号应答 | `HandleItemSerialReply` | `GameServerHost.cs:4459-4462` |
| `0x0F/00` 洗点 | `HandleCommandReset` | `:4464-4467` |
| `0x01` 列表回包 | `HandleCharacterListReply` | `:4469-4473` |
| `0x02/0x03/0x04` 建/删/选角回包 | 三个 `HandleCharacter*Reply` | `:4476-4491` |
| **其它一切** | **无** | `:4493 Interlocked.Increment(ref _unhandledDataReplies)` + WARN `no state applied` |

逐条点名核验（`grep "Head == 0x05|0xF8|0xE0|0x1E|0x20|0x21|0x72|0x11"` 在 GS 树 ⇒ **0 命中**）：

| DS 出站帧 | DS 发送点 | GS 接收者 |
|---|---|---|
| 公会 0xE0 广播（op48/op50/op53 等 20 槽） | `DataServerHost.cs:103 BroadcastDevsFrameTaggedAsync`、`Handlers/CGuildE0Handler.cs:337` | **无** |
| 仓库 `0x05/01` | `Handlers/WarehouseHandler.cs:179 SendFrameAsDevsAsync(ack, 0x05, 0x01, …)` | **无** |
| 亚卡心跳应答 `0xF8/3A`（112B） | `Handlers/CHeartbeatHandler.cs:105`、`Handlers/CArcaBattleF8Handlers.cs:437` | **无** |
| 全服广播/公告 `0x1E`/`0x20`/`0x21` | `DataServerHost.cs:749/750/751` | **无** |
| 离线数据 `0x72`（+定向单 GS） | `DataServerHost.cs:746` | **无** |
| Gens 排名变更 `0x11/70` | `DataServerHost.cs:391/392` | **无** |

⇒ **DS 侧「做完」的广播/应答里，除 0x07/0x0F/0x01-04 之外全是零消费者的正确死数据**（EXDS 侧同型教训在 DS 上重现）。

### C3.3 DS / EXDS 职责边界（结论对，论据错）

`ds_dispatcher_profile.tsv` 叶子核验 —— 下列 head 在 S21 DS 分发表里 **0 叶** ⇒ 确属 EXDS，不算 DS 缺口：
`0x62 0x63 0x64 0x65 0x66 0x73 0x74 0xA0 0xA2 0xA4` ✅（与 27 册 §二、24 册 §2.4 一致）。

⚠ **但 27 册 §二「社交归属」那行的行号论据不成立**：
- `0x60` 在 DS **有注册**：`DataServerHost.cs:379 → CEnhanceSkillTreeHandler(0x60, …)`（强化技能树），不是好友。
- `0x70 / 0x71 / 0x72` 在 DS profile 里**各有 1 叶且已实装**（`CLoginNotify(0x70)`、0x71 狩猎记录、`COfflineDataQueryHandler` 0x72，见 `DataServerHost.cs:746`），**语义与 EXDS 的邮件 0x70-73 是两套东西**。
⇒ 「邮件 0x70-73 归 EXDS」是 **head 号撞名**，不是 DS 让位。写缺口账时须按 (head,语义) 双键，不能只看 head。

**本应协作却两边都没接的点**（DS 与 EXDS 各自都有叶子，但 GS 只有一条 DS/一条 EXDS 出口）：
- `0x7C 个人商店`：DS 侧有 `0x7C/00·01·02`（`PersonalShopRenewalList`，profile observed=True）+ 27 册 §二 记「0x7C 2968B 模板已实装」；
  EXDS 侧 `0x7C` 列为「剩余族（GS 侧 16 条发送器已锁，可作蓝本）」（`文档/现在做到哪.md:41`）。
  GS 侧对 **DS 的 0x7C 零发送点** ⇒ DS 的 0x7C handler 是**可达但永不被调**的活码。
- GS→EXDS 出口仅 **1 处**（`GameServerHost.cs:2743/2752`），GS→DS 7 处 ⇒ 两个 DS 进程的契约面都薄，无一边能替另一边兜住。

### C3.4 DS 出站面：**仍无现行册**（P2 现值成立）

| 册 | 时间戳 | 行数 |
|---|---|---|
| `S21-DataServer/docs/DataServer_出站帧清算_2026-09-13.md` | 2026-09-13 | — |
| `S21-DataServer/docs/outbound_heads.tsv` | **2026-09-13 17:12** | 40 条数据行 |

`ls docs/*.md` 按 mtime 排序 ⇒ 2026-09-13 之后**没有任何新的出站面册**；`grep -l 出站 docs/*.md` 只命中上述两册 + 归档卷宗/现状总账的引用行。
现行代码里 DS 主动出站（`BroadcastDevsFrame*`）**共 30 个引用点 / 13 个注册 handler**：
`DataServerHost.cs:67 / :103 / :190`（三个入口）+ 注册点 `:340 :341 :391 :392 :536 :549 :550 :601 :602 :615 :686 :689 :690 :692 :693 :746 :749 :750 :751 :869 :1098`。
⇒ 出站帧全集**从未对照原版发送点核过**（9 月册的分母早于 F/G/U 三轮改动 3 周以上）。

### C3 缺口清单

| 级别 | 缺口 | 影响 | 前置 |
|---|---|---|---|
| **P0** | **85 / 92 DS head 族 GS 零发送点** | DS 的路由/SQL 面几乎全为**潜伏代码**；玩家可感知状态（背包/加点/任务/技能栏/公会）不落库 | 老季 GS 蓝本（S9.5 `DSProtocol.cpp:1981` / S13 `:2203-2207` / S16 `PlayerDB.cpp:1514` 的防重入守卫） |
| **P0** | DS 广播/应答 **6 类零 GS 消费者**（0xE0 / 0x05/01 / 0xF8/3A / 0x1E / 0x20 / 0x21 / 0x72 / 0x11） | 「单方面做完的正确死数据」；多 GS 部署下公会/公告/离线数据不同步 | 先定 GS 侧接收者契约，再谈 DS 补支 |
| **P0** | 公会链 `GuildProtocol.BuildDataServerFrame`（`:355`）+ `BuildGuildMemberAddDsFrame` **0 调用者** | 入会申请仍恒回 `E2 04`；公会功能面在 GS 侧整件未接 | 同上 |
| **P1** | `0x30` 存档**无 ACK** + 只有 2 类触发（周期 / 关停掉线），缺事件类触发 | 存档失败 GS 无从得知；崩溃丢档 | 契约层需与 GS 协商 ACK/回执 |
| **P1** | DS 出站面**无现行册**（最后一册 2026-09-13，tsv 40 行） | 出站帧全集未对照原版发送点 ⇒ 少发/多发无从发现 | 重跑 `gen_outbound_heads.py` + 逐 head 回伪码 |
| **P2** | `0x7C` 个人商店 DS/EXDS 双方各有面、GS 对 DS 零发送 | DS 的 0x7C handler 是可达不可调的死路 | 与 EXDS lane 合并判定 |
| **P2** | 27 册 §二「社交归属」行号论据错（0x60/0x70/0x71/0x72 实为 DS 自有语义） | 后续按 head 号让位会**误删 DS 已有实装** | 回改 27 册该行 |

---

## C4 · 宿主与非包职责

### C4.1 启动 / 关停

| 项 | 现值 | 判定 |
|---|---|---|
| 监听与接入 | `DataServerHost.cs:872-879` `AcceptTcpClientAsync` 循环 + `TrackClient` | ✅ |
| 关停四调度 | `:895-898` 逐一 `await statusLoop / dropLimitLoop / battlePassLoop / weeklyRollLoop`，吞 `OperationCanceledException` | ✅ 干净 |
| 关停连接清理 | `:889 foreach (ServerConnection c in _connections.Values) c.Client.Dispose();` | ⚠ **边枚举边改** |

`:889` 的风险定性：`_connections` 是 `ConcurrentDictionary`（`:26`），枚举**不会抛 InvalidOperationException**（快照式），
但连接任务完成回调 `:913` 的 `_connections.TryRemove(taskId…)` 与该 `foreach` 并发 ⇒
**已从快照消失的连接不会被 Dispose**，或同一连接被 Dispose 两次。
⇒ 与 ConnectServer 的 SHUT-01（List 枚举边删 ⇒ `Fatal:` + exit 1）**同族但轻一级**：DS 是清理不彻底，不是崩。
`:885-887` 已先 `lifetime.Cancel(); _listener.Stop();`，`:892` 给连接任务 5s `WaitAsync` 收敛窗口 ⇒ 窗口内竞态面小。**登记为 P2，不判 P1。**

### C4.2 配置：ini 逐键 vs 原版装载函数（`ds_all_functions.c:21277-21317`）

交付 `DataServer.ini` 现有键（22 个）：
```
BattlePassPath CaptureOnly DataServerODBC DataServerPort DbDatabase DbDriver DbPassword DbServer DbUser
EnableSymbolsOnName ImperialGuardianRenewalDayOfWeekly ImperialGuardianRenewalHour ImperialGuardianRenewalMinute
ItemDropLimitPath MonsterSoulConverterDayOfWeekly MonsterSoulConverterHour MonsterSoulConverterMinute
MonsterSoulConverterPath RestoreDay RestoreHour RestoreMinute UseControlIP
```

| 项 | 现值 | 与旧账 |
|---|---|---|
| `EuropeLicenseServer` | ini **缺**、全 `src` **0 读者** | 27 册 P2-9 **仍成立** |
| `NewLicenseServer` | ini **缺**、**0 读者** | **仍成立** |
| `RecordProtocol` | ini **缺**、**0 读者** | **仍成立** |
| `RestoreDay/Hour/Minute` | **键已存在**：`DataServer.ini:49-51 = 0 / 0 / 0` | 24 册 §3.5「ini 注释掉」/27 册 P2-9「主侧 0 而 S20.2 为 3」 ⇒ **键已补，值仍 0**，S20.2 部署件 = 3 的差异**仍在** |
| `UseControlIP` | `DataServer.ini:92 = 0`（**显式关**） | 24 册 §3.5「注释掉 ⇒ 默认 true」+「准入锁死」 ⇒ **两条均已过期** |
| `DbServer` | `DataServer.ini:35 = 127.0.0.1`，无 DSN 路径读者（`IDbConnectionFactory.cs:62-63`） | 24 册 §3.5「`DbServer` 零读者」 ⇒ **已过期**（U 轮实装） |
| `MaxServers` / `BadSyntaxPath` | 两键**已删**，`DataServerOptions.cs:15-23` 留删除说明（U 轮 P2-2 收口） | 24 册 §3.5「死键零读者」 ⇒ **已过期（销案）** |

**多余（主侧自创、原版无）**：`CaptureOnly` `DbServer` `DbDatabase` `DbUser` `DbPassword` `DbDriver`（6 个）。
原版只走 `DataServerODBC` → `SQLDriverConnect`（`sub_14001E890`），伪码里 `DbServer`/`DbDriver` 0 命中 ⇒ 属重构侧扩展，默认 DSN 路径行为不变。

### C4.3 日志与滚动

`ServerLog.cs`：`Open()`（`:41-45`）= `new StreamWriter(new FileStream(path, FileMode.Append, …))` + `AutoFlush = true`。
`grep -icE "roll|rotate|maxbytes|size limit|backlog|retention" ServerLog.cs` = **0** ⇒
⛔ **无滚动、无大小上限、无保留策略、无清理**。
两个流（`:8 _main` 主日志 / `:9 _packets` 报文日志）都逐行 AutoFlush ⇒ 每包一次同步写盘。
`--self-test` 单次就产出 480 行日志，生产长跑下报文日志无界增长 ⇒ **P1 磁盘面**。

### C4.4 IP 白名单 / 准入

| 判据 | 位置 | 失败方向 |
|---|---|---|
| `UseControlIp=1` 且文件缺失/读失败 | `DataServerHost.cs:258 IpAllowList.LoadOrThrow`（`:1217-1250`，缺文件 `:1222` 抛） | **fail-closed**（构造期致命，对齐原版 `sub_140066ca0` 终止）✅ |
| 装载成功但空表 | `:1255 WARN「空表 ⇒ 将拒绝所有连接（原版语义，非全放行）」` | **fail-closed** ✅（旧账「空表全放行」是反转，已订正） |
| 逐连接判定 | `:919 if (_options.UseControlIp && !_ipAllowList.IsAllowed(addr))` | ✅ |
| **交付态** | `UseControlIP = 0` ⇒ `:263 IpAllowList.Disabled()` ⇒ 门整体旁路 | ⚠ 非本机 GS 现在**一律放行** |

三段格式（首行计数 / 带引号 IP / `end`）解析器实证：`:1226-1250`，忽略计数行、剥引号。
交付件 `AllowableIpList.txt` 现值 = `0` / `"127.0.0.1"` / `end`（无注释，符合「三段格式不许加注释」）。

⚠ **准入账需订正**：24 册 §3.5 的「**准入锁死**：白名单含且仅含 127.0.0.1 + UseControlIP 默认 true ⇒ 非本机 GS 一律被拒」
在现值下**两半都失效**（UseControlIP 显式 0 ⇒ 白名单不装载）。
⇒ 现在的失败方向从「过严」翻成「**过松**」：DS 端口 55960 对任意来源开放注册（`:340 0x39/0xF0` 心跳、`:371 注册` 链）。

### C4.5 异常处理失败方向

`Handlers/` 下 `catch` **405** 处，其中 catch 体只有 `_log.Warn/_log.Error` 的 **273** 处，`throw;` 重抛仅 **3** 处
⇒ **绝大多数写/读支 fail-open（记一行 WARN 后继续，不回错误帧）**。
这**与原版同向**（原版各 handler case 内 `SQLExec` 失败只打日志、进程不退，`DataServerHost.cs:771-775` 注释已钉死），
故不判缺陷；但需区分两类真风险：

| 项 | 现值 | 判定 |
|---|---|---|
| `0xFD/10` DB 异常零应答（27 册 **P1-2**） | `CAccountLockoutHandler.cs:97-104`：`catch ⇒ hasRow = false` ⇒ 落到 `:105+` 的 INSERT 支，注释「**仍发 28B**」 | ✅ **已修**（读支失败与无行同路 ⇒ 与伪码 `0x140008130:68-95/:286` 对齐）。27 册 P1-2 应销案 |
| 探针失败不终止 | `:789-796` | ✅ 对齐原版 |
| `AllowableIpList` 空表 | 拒所有 | ✅ fail-closed |
| `DataServer.ini` 缺失 | 静默取默认 ⇒ `CaptureOnly=true` | ⛔ **静默降级**（见 C2.1） |
| `BadSyntax.txt` 缺失 | `CRenameHandler.cs:44-58`：候选表逐行 `File.Exists` 跳过，最外层 `catch { /* 空表 */ }` | ⚠ fail-**open**：改名屏蔽表退化为恒通过 |

### C4.6 线程 / 锁

**27 册 P2-5（`GuildRegistry` 返回活引用 + 锁外读改写）现值 = 已修**：
```
GuildRegistry.cs:179   if (_guilds.TryGetValue(name, out var g)) { record = g.Clone(); return true; }
GuildRegistry.cs:171-173  注释「★2026-10-25 P2-5：返回 Clone 而非活引用，读→判→写不再能被其它连接的字段写穿插」
```
`TryGetMember`（`:191-200`）、`MembersForGuild`（`:203-209`）、`FindByNumber`（`:228`）全部返回新构造/`Clone`；
`SetScore/SetType/SetNotice/SetMemberStatus`（`:211+`）在 `lock (_sync)` 内。`Clone()`（`:29-32`）连 `Mark` 数组一起 `.Clone()`。
⇒ **P2-5 可销案**。（`op229/230` 的交错风险随之消除。）

其余线程面：`_nextTaskId`/`_nextConnectionId` 用独立单调 ID（`:232-237` 注释记录了旧「用 `.Count` 当键 ⇒ 覆盖在跑任务」缺陷已修）。

### C4.7 定时器 / 调度 —— **「注册了但无人调」在 DS 上不成立**

四个循环全部在宿主 `RunAsync` 内启动并被关停等待（`:864-869` 启动 / `:895-898` 等待）：

| 循环 | 周期 | 位置 | CaptureOnly 行为 |
|---|---|---|---|
| `StatusLoopAsync` | — | `:863` | 恒跑（写 status.json） |
| `ItemDropLimitLoopAsync`（周清零） | `PeriodicTimer(10s)` `:986` | `:864` | `:991 if CaptureOnly continue` ⇒ 空转 |
| `BattlePassLoopAsync`（10s 调度） | `PeriodicTimer(10s)` `:1045` | `:865` | `:1051 continue` ⇒ 空转；`:1039-1042` 根开关 !=1 时 WARN 后 return |
| `WeeklyRollLoops.RunAsync` | `PeriodicTimer(10s)` `WeeklyRollLoops.cs:95` | `:868-869` **已实例化并 RunAsync** | 同 |

⇒ **`WeeklyRollLoops.cs` 不是死码**：`grep WeeklyRollLoops` 现值 = 生产 1 点（`DataServerHost.cs:868`）+ 自身声明。
它承载 WM_TIMER(100) 缺失五支（MSConverter 周滚 / IGRenewal 周滚 / 日清族 / Labyrinth 联赛 / CustomReward 日删，`:866-867` 注释）。
装载侧（`BattlePassSchedule` `:279-286`、`ItemDropLimitTable.Load` `:292-298`）**确实在构造期跑**。
⛔ 但落库支在 CaptureOnly 下 continue ⇒ **调度「跑」不等于「生效」**，真库行为证据仍 0（见 C2）。

### C4.8 随车文件与 `src/Data/` 载荷

| 文件 | 磁盘 | git | csproj | 运行时 |
|---|---|---|---|---|
| `DataServer.ini` | ✅ | ⛔ **ignored**（`.gitignore:52 *.ini`） | `:21 Update … CopyToOutputDirectory` | 缺失 ⇒ 静默默认 |
| `DataServer.ini.template` | ✅ | ⛔ **未跟踪** | — | 无引用 |
| `AllowableIpList.txt` | ✅（3 段格式正确） | ⛔ **未跟踪**（非 ignored） | `:24 Update` | `UseControlIp=1` 时缺 ⇒ 致命 |
| `BadSyntax.txt` | ✅ **13 B**（`//Syntax\r\nend`） | ⛔ **未跟踪** | `:28 Update`（注释「三季均有 13B 空表模板，M-3 补齐 2026-10-24」） | 缺失 ⇒ 屏蔽表恒通过（fail-open） |
| `Data/Event/BattlePass/BattlePass.xml` | ✅ | ⛔ **未入库** | `:31 Include="Data\**\*.xml;Data\**\*.txt" LinkBase="Data"` | **缺失 ⇒ 构造期抛 ⇒ 启动终止** |
| `Data/Item/ItemDropLimit.xml` | ✅ | ⛔ **未入库** | 同上 | **缺失 ⇒ 构造期抛 ⇒ 启动终止** |
| `Data/Item/MonsterSoulConverter/MonsterSoulConversionMissionInfo.txt` | ✅ | ⛔ **未入库** | 同上 | 装载失败 ⇒ 同向致命 |

`git ls-files 'S21-DataServer/src/Data'` = **0 个**，磁盘 = **3 个**，逐个 `--error-unmatch` 全 MISSING。
⇒ **27 册 P0-3 里「3 个 `src/Data/` 启动载荷未入库」现值完全成立**，且致命点已定位：
`DataServerHost.cs:280-285`（BattlePass）与 `:294-298`（ItemDropLimit）两处 `throw new InvalidOperationException`，
注释直接对齐原版 `sub_1400106d0 → FUN_140066ca0` 终止链。

### C4.9 死抽象（P2-6 现值成立）

5 个 Repository 的消费者 = **只有 `FeatureRepositoryRegistry.cs` 一个**，无任何 handler 引用：
```
AbilityEnhancementCoreRepository  -> FeatureRepositoryRegistry.cs
AccountLockoutRepository          -> FeatureRepositoryRegistry.cs
ArtifactSystemRepository          -> FeatureRepositoryRegistry.cs
EventInventoryRepository          -> FeatureRepositoryRegistry.cs
QuestWindowsRepository            -> FeatureRepositoryRegistry.cs
QuestWindowsStore                 -> QuestWindowsStore.cs, Repositories/QuestWindowsRepository.cs（无 handler）
```
启动日志自述 `featureRepos=5(instantiated)/0(consumed-by-handlers)`（`DataServerHost.cs:757`）⇒ 口径一致，**死抽象确认**。
另：`RegistrationPushFrames`（`RegistrationHandler.cs:81`）、`HeadCensus` 为活码，不计入。

### C4 缺口清单

| 级别 | 缺口 | 影响 | 前置 |
|---|---|---|---|
| **P0** | `src/Data/` 3 载荷未入库 ⇒ 新克隆**启动即终止**（`DataServerHost.cs:281/295` 抛） | 交付物不可运行 | 与 C5 同轮 `git add` |
| **P0** | `DataServer.ini` 被 `*.ini` 整体忽略 ⇒ 新克隆静默 `CaptureOnly=true` | 静默降级、无致命信号 | 模板入库 + 缺 ini 时 WARN/致命 |
| **P1** | 日志无滚动、无大小上限、无保留（`ServerLog.cs:41-45`）；报文日志逐行 AutoFlush | 长跑撑爆磁盘；同步写盘拖慢每包 | 加 size-cap 轮转 + 批量 flush |
| **P1** | 交付 `UseControlIP = 0` ⇒ 准入门整体旁路（`:263`），DS 端口对任意来源开放注册/心跳 | 从「锁死」翻成「过松」；测试便利固化进交付件 | 交付件设 1 + 白名单实配，或模板里写 1 |
| **P1** | ini 缺原版 3 键（`EuropeLicenseServer`/`NewLicenseServer`/`RecordProtocol`）且 0 读者 | 授权/协议记录面无对应实现 | 先确认这 3 键在 S21 部署件是否真存在 |
| **P2** | `RestoreDay/Hour/Minute = 0/0/0`，S20.2 部署件为 3 | 道具恢复周期主侧不滚 | 取原版部署件对照 |
| **P2** | 关停 `foreach _connections.Values` 与 `:913 TryRemove` 竞态 ⇒ 连接未 Dispose 或双 Dispose | 关停期泄漏/异常噪声 | 快照后一次性摘除（`ToArray` + `TryRemove` 认领） |
| **P2** | `BadSyntax.txt` 未入库；缺失时屏蔽表恒通过（`CRenameHandler.cs:44-58`） | 改名屏蔽面 fail-open | 随车入库 |
| **P2** | 5 个 Repository 零 handler 消费（死抽象） | 抽象层与真实 SQL 双轨，改一处漏一处 | 要么接线，要么删除并回改账 |

---

## C5 · 交付可复现性与台架盲区

### C5.1 git 现值（全部只读命令）

```
git status --porcelain | wc -l                     → 459
  ??  201    A  59    AM  15    M  174    MM  10
DS 相关：已跟踪改动 79 条（' M'/'MM'），git add 过的新文件 0 条
git diff HEAD --stat -- S21-DataServer | tail -1   →  79 files changed, 6137 insertions(+), 1204 deletions(-)
```

DS 未跟踪**源码** = **17 个 `.cs`**（旧账 9 个 ⇒ 已翻倍）：
```
src/CrossServerSelfTest.cs        src/CrossServerTestDb.cs          src/CrossServerTestPeer.cs
src/GameServerSlotTable.cs        src/Handlers/CFavoriteWarpExtraHandlers.cs
src/SelfTest.BatchR.cs            src/SelfTest.BatchS.cs            src/SelfTest.BatchT.cs
src/SelfTest.BatchU.cs            src/SelfTest.BatchV.cs            src/SelfTest.BatchW.cs
src/SelfTest.CrossServerGuild.cs  src/SelfTest.CrossServerHost.cs   src/SelfTest.CrossServerQuest.cs
src/SelfTest.CrossServerSerial.cs src/SelfTest.CrossServerStorage.cs
src/WeeklyRollLoops.cs
```
DS 未跟踪**非源码** = 9 条：
```
src/AllowableIpList.txt   src/BadSyntax.txt   src/DataServer.ini.template   src/Data/*（3 个载荷）
docs/2026-10-25-DataServer跨服联动修复与验收.md   docs/semantic_reconcile_2026-10-24.tsv   tools/pseudo_get.py
```
`DataServer.ini` 不在未跟踪列表里，因为它是 **ignored**：
```
git check-ignore -v S21-DataServer/src/DataServer.ini  →  .gitignore:52:*.ini
git check-ignore -v …/AllowableIpList.txt /BadSyntax.txt /Data/  →  无输出（**未被忽略，纯粹没 add**）
git check-ignore -v _功能面对照 → .gitignore:145   _三季逐函数对比 → :148
```
⇒ 四棵文档语料（`_功能面对照/ :145`、`_函数对照表/ :146`、`_伪码索引/ :147`、`_三季逐函数对比/ :148`）**全部 ignored**
⇒ **本轮产物所在的 `_功能面对照/build/` 自身也不可入库**（与 27 册 §四.8 一致，24 册 §1.1 的「入库」说法为误）。

### C5.2 ★ 新克隆能否编译 / 能否启动 —— **两个都不能**

**编译必失败（已机械证明，不是推断）**：已跟踪文件直接引用未跟踪符号 ⇒

| 未跟踪符号 | 引用它的**已跟踪**文件 |
|---|---|
| `CrossServerSelfTest` | `S21-DataServer/src/Program.cs`（TRACKED） |
| `GameServerSlotTable` | `DataServerHost.cs`、`DataServerOptions.cs`、`Handlers/CHuntingEtcHandlers.cs`、`Handlers/RegistrationHandler.cs`（全 TRACKED） |
| `WeeklyRollLoops` | `DataServerHost.cs`（TRACKED） |

（`CFavoriteWarpExtraHandlers` / `CrossServerTestDb` / `CrossServerTestPeer` 无已跟踪引用者 ⇒ 只是缺文件，不直接断编译。）
⇒ **只提交已跟踪改动 ⇒ CS0246 类型找不到 ⇒ 编译失败**。27 册 P0-3 此判**现值仍成立**，且缺文件从 9 涨到 17。

**即使补齐 17 个 `.cs`，启动仍终止**：`src/Data/` 三载荷未入库 ⇒ 构造期 `DataServerHost.cs:281`（BattlePass）/ `:295`（ItemDropLimit）`throw` ⇒ 进程退出。

**即使补齐载荷，运行态仍静默降级**：`DataServer.ini` 被忽略 ⇒ 走 `DataServerOptions.cs:138` 缺键回退 `true` ⇒ `CaptureOnly=1` ⇒ 195 处写支全早退。

⇒ 交付可复现所需的**最小入库集合 = 17 `.cs` + 3 `src/Data` 载荷 + `DataServer.ini.template`（或解禁 `DataServer.ini`）+ `AllowableIpList.txt` + `BadSyntax.txt` + `tools/pseudo_get.py` + 2 个 docs/tsv = 27 项**。

规模账同步漂：`find S21-DataServer/src -name '*.cs'`（不含 bin/obj）= **181 个 / 43,118 行**；
`git ls-files` = **164 个**。而 `DataServer_现状总账_2026-09-14.md:26` 仍写「**173 个 .cs / 41,280 行**……★ 9 个前轮未跟踪源码入库后 **git 跟踪 = 磁盘 = 173**」
⇒ 该「跟踪=磁盘」断言**为假**（164 ≠ 181），行数也漂 1,838 行。

### C5.3 凭据面

**P1-6（明文 sa 口令）现值 = 基本已清，残留 1 处。**

```
git grep -nI "_DB_PASS\s*=" -- 'S21-DataServer/tools'
  ab_a2_final.py:7 / ab_a2_retest.py:7 / ab_a2_retest2.py:9 / ab_a2_retest3.py:7 / ab_write_new.py:13
  → 全部 _DB_PASS = os.environ.get('MU_DB_PASS', '')，并在缺量时 sys.exit('sa 口令自 2026-10-25（P1-6）起不再落库')
git grep -nIiE "(password|passwd|pwd)\s*=\s*['\"][^'\"]{4,}['\"]" -- '*.py' '*.ps1' '*.cs'
  ⛔ S21-DataServer/tools/sql_trace.ps1:32:    [string]$Password = 'MuDevs@S20'
  （其余命中：.ida-mcp/_ab_heads.py:31 PASSWORD="1111" 与若干 '1111' 测试账号文档串、
    S21-JoinServer/src/WzMd5SelfTest.cs:149/170 自检用假口令 ⇒ 均非部署凭据）
```
- `ab80_write.ps1:115` 已改为把 `$env:MU_DB_PASS` 写进 ini ⇒ 无字面量。
- `.ini` 侧：`DataServer.ini:37 DbUser = sa` / `:40 DbPassword =`（空）**恰好因 `*.ini` 被忽略而不入库** ⇒ 无入库风险；
  但**这也是 C5.2 交付不可复现的根因** ⇒ 「靠忽略躲凭据」与「靠忽略丢配置」是同一个开关的两面，解一个必须同时解另一个（建议：模板入库 + 值留空 + 真 ini 保持忽略）。
- ⚠ `sql_trace.ps1` 那处 `'MuDevs@S20'` 形态像真口令（大小写 + 符号 + 版本后缀），**已入库可被任何克隆者读到** ⇒ 应改环境变量并**轮换该口令**。

### C5.4 台架盲区

| 盲区 | 现值 | 旧账 | 判定 |
|---|---|---|---|
| `observed=True` 真帧佐证 | **64 / 296 = 21.6%**（`ds_dispatcher_profile.tsv` 第 10 列精确计数） | 27 册 §一「约 64/296」 | ✅ 完全一致，未推进 |
| **零真帧的 head 族** | **53 / 92** 个 head 一条真帧都没有 | 未记 | ⛔ 新计数字段，比 64/296 更能说明问题 |
| 三季台账零判定文件 | **GDS02 未开**：`_三季逐函数对比/shards/` 只有 `GDS01.json`（+ `GJ01.json`），**无 GDS02 shard**；批次止于 `T0223` | 27 册 §三 P2-7「26 个零判定文件未重锚 + F 轮 22 条未回灌」 | ✅ **仍成立，未动** |
| DS 台架批覆盖 | 磁盘 23 个 `SelfTest.Batch*.cs`（A~W）；断言点 `SelfTest.cs`+Batch = **1,449**，全 src = **1,506** | 24 册 §3.4「A–W / 1408」；现状总账「1440 处」 | ⚠ 三个数并存（954 / 1408 / 1440 / 1449），**台账仍漂** |
| **L6 真机/真库** | **0**：`--self-test` 末行原文即 `no live database writes`；`--integration-test` 全程 `NullDbConnectionFactory` | 27 册 P0-2 | ⛔ **最高优先级，未动** |
| 零 L6 的族（27 册 §一列 11 个） | `0xE0 0x28 0xE7 0x71 0x05 0x0C 0x90 0x23 0x7C 0xE9 0xEC` —— 本轮未发现任何真机/真库证据 ⇒ 现值仍 0 | 同 | ✅ |
| 「伪缺口」8 项（C 档粒度） | 仍是 8：`0x05 0x0C 0x1A 0x23 0x7C 0x90 0xE9 0xEC`（其中 `0x05`/`0x1A` observed=**False** ⇒ 无独立验证、风险最高） | gap_reconcile | ✅ |

### C5.5 文档漂移逐条现状（27 册 P2-8 的 5 处）

| # | P2-8 记的漂移 | 本轮实测现状 | 判定 |
|---|---|---|---|
| 1 | `现状总账:25` 164→173 | 现值 **164 tracked / 181 disk**；`现状总账:26` 写「173 个 .cs / 41,280 行 / 跟踪=磁盘=173」 | ⛔ **该条已被再次推翻**，且新增「跟踪=磁盘」假断言 |
| 2 | `:8/:18` 84%/250 与 87%/258 并存 | 实测**同一文件内**：`:6` 一句话版 = **258/296 = 87%**，`:16` 表行 = **250/296 = 84%** | ⛔ **仍并存**，行号漂到 6/16 |
| 3 | `校验报告:23` 1755/1755 | 该文档不在 DS docs 里（本轮 `grep` 未定位到对应册） | ⚠ 未复核（引用路径失效，本身即一条漂移） |
| 4 | `00-总览:15` 206→195 | `00-总览与补做优先级.md:15` **仍写 206 处**；且同句写 `DataServerOptions.cs:26`（实为 **:49/:138**）、`DataServer.ini:15`（实为 **:25**）、`DataServerHost.cs:110` 取 NullDb（实为 **:268**） | ⛔ **四处引用全失效**，数字仍是旧的 206 |
| 5 | 24 册 §3.4 954→1408 | `24:19`（§〇）仍写 **A–Q / 954**；`24:264` 写 954；`24:282` 写 **1408** ⇒ 同册两个数；实测 1,449（SelfTest.cs+Batch A~W） | ⛔ **一册两口径 + 双双过期** |
| 附 | 24 册 §1.1 把 `_函数对照表` 写成入库 | `git check-ignore` 确认 `.gitignore:146` 忽略 | ✅ 27 册 §四.8 订正成立，24 册原文未改 |
| 附 | 24 册 §四.7 差 9（仅 `.cs`） | 现值 17 `.cs` + `pseudo_get.py` + 3 载荷 + ini/白名单/BadSyntax | ⛔ 数字继续漂 |

### C5 缺口清单

| 级别 | 缺口 | 影响 | 前置 |
|---|---|---|---|
| **P0** | **新克隆既不能编译也不能启动**：17 `.cs` + 3 `src/Data` 载荷 + ini 模板 + 白名单 + BadSyntax + `tools/pseudo_get.py` 全未入库 | 交付不可复现；所有「已实装」结论对新环境不可复核；门 G10 红 | 一次 `git add` 27 项（本 lane 无写权限，未执行） |
| **P1** | `sql_trace.ps1:32` 明文口令 `'MuDevs@S20'` 已入库 | 凭据外泄；任何克隆者可读 | 改环境变量 + **轮换该口令**（历史提交里已存在，删字面量不足以止损） |
| **P2** | 台架盲区：observed 64/296 未推进、**53/92 head 零真帧**、L6=0、GDS02 未开（26 零判定 + 22 条回灌） | 帧面结论停在伪码级，无一条能打 A/B 证伪 | 先建真帧/真库通道，再开 GDS02 |
| **P2** | 文档漂移 5 条全部未改，且 `现状总账:26`「git 跟踪 = 磁盘 = 173」是**假断言** | 按册核对会取到错数字 | 与 P0 提交同轮回改 |

---

## 附：本 lane 未做完 / 卡在哪

1. **未开真机、未连真库**（超出只读审计授权 + 无可用 SQL Server）⇒ C2 全部判定停在「夹具级」，L6 现值仍 0。
2. **未执行 `git add`**（明令禁止）⇒ P0 交付缺口只能报告，不能修。
3. **未复核 24 册 §二 跨季矩阵全量行**：27 册 §六.1 已记 Lane A 未交付，本轮亦未重做，仅取 §2.5 的 `WZ_*` 差分口径重算（得到与 24 册 §3.3 不可比的 105/76 双数）。
4. `semantic_reconcile.py` 的自动产物未纳入本轮判定（沿用 27 册 §六.4 口径）。
5. `S21-DataServer/tools/gen_outbound_heads.py` 会**覆写** `docs/outbound_heads.tsv` ⇒ 属写操作，本 lane 未跑，C3.4 的出站面清单改由代码 `grep` 直出（30 引用点），**未与原版发送点全集对拍**。

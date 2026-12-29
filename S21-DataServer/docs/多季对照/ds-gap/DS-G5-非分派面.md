# DS-G5 · 非分派面功能盘点（原版 vs S21 主侧）

lane：G5（非分派面）。日期：2026-10-24。只读取证，未改动任何源码。

---

## 一、范围与方法

**范围**：296 个 headmap 分派项**以外**的全部原版 DataServer 功能面 —— 启动装载、ini 配置键、
后台定时/周期任务、两条网络接收链、服务器注册表与 20 槽位、出站推送与广播、DB 连接、
日志/控制台/status、IP 白名单、优雅退出、上游连接。**不含**单个 head/sub handler 的业务语义（G1-G4 lane）。

**方法**：
1. `ds_main_loop.json` 的 `nodes` 为空（48B，只有 `{"imagebase","chain"}` 之外的空壳），**不可用**。
   改从 `ds_all_functions.c`（152 787 行全量反编译）按地址定位函数体取证，行号一律给到该文件。
2. 关键锚点：`FUN_14001e890`（**WndProc**，`ds_all_functions.c:21220-21474`）—— 原版所有
   「启动装载 + 后台定时 + 优雅退出 + GUI」都挂在这一个窗口过程的消息分派上，是本轮的主入口。
   它把 ini 装载放在 `WM_COMMAND 0x8003`、把周期任务放在 `WM_TIMER wParam=100/101/102/103`、
   把退出放在 `WM_CLOSE(0x10)/WM_DESTROY(2)/WM_COMMAND 0x69/0x84/0x8004`。
3. 网络面用 `ds_net_decompile.c`（winsock API 站点索引）+ `ds_recv_decompile.c`（两条链的正文）
   + `ds_live_decompile.c`（IOCP WSARecv/WSASend 正文）+ `ds_all_functions.c` 交叉定位。
4. 主侧一律读 `S21-DataServer/src` 现行代码给 `file:line`，不引用旧账结论（旧账仅用于交叉校验，
   见 §五 与「现状核对三条」）。

**判定枚举**：有 / 半 / 缺 / 合规替代 / 证据不足。
「.NET 宿主换了形态」（无 GUI 窗口、无 CRT `WinMain`/`atexit` 符号、无 `WSAAsyncSelect`）**不计缺陷**，
先判职责是否仍在。

**现状核对三条（本轮实测，覆盖旧账数字）**：
- `CaptureOnly` 默认 `true`：`DataServerOptions.cs:26` + `DataServer.ini:15` 双证**成立**；
  早退处重新实测 = **194** 处 `if (_options.CaptureOnly)` 语句（全仓 `CaptureOnly` 非注释提及 = 206）。
  旧账记的「192」已过期，本轮以 194 为准。
- 「DS 无 DB 连接池」：**部分成立**。主侧确实无池（`Repositories/IDbConnectionFactory.cs:34-39`
  每次 `new OdbcConnection + Open()`，`NullDbConnectionFactory.Create()` 直接抛）。
  但**原版也不是自由池**：全局单连接 `DAT_142c50748` + 连接/语句对象 checkout 队列
  （`FUN_140079ac0`@85064-85107，环 +0xb8/计数 +0xd0，配平 release `FUN_140005eb0`），
  销毁时若仍有未归还对象则断言 `"DBC are being used by some threads"`（`FUN_140079850`@84934/84972）。
  ⇒ 准确说法：「原版有连接/语句对象复用队列与并发归属断言，主侧无」，属**半**（性能与句柄抖动，不影响正确性）。
- Options 零读者：**只剩 `BadSyntaxPath`（:15）与 `MaxServers`（:17）** 两个（旧账 31 个已收敛，本轮复验）。
  另需补一条：`EnableSymbolsOnName` 虽有 ini loader（:72），但**功能读者为 0** —— 唯一读者是启动日志
  `DataServerHost.cs:615`；原版的读者在建角名字校验（`ds_all_functions.c:22439` 的 `if (DAT_1401b6400 == 0)`）。

---

## 二、功能清单表

| # | 原版功能 | 证据（`ds_all_functions.c` 行号 / 函数地址） | 主侧现状（类/方法 file:line） | 判定 | 缺口 / 影响 | 优先级 |
|---|---|---|---|---|---|---|
| 1 | WinMain + 消息循环 + WndProc（GUI 宿主，承载装载/定时/退出） | `FUN_14001e890`:21220-21474；CRT 初始化族 `FUN_140001a80`:362 | `Program.Main` `Program.cs:8-79` → `DataServerHost.RunAsync` `DataServerHost.cs:605-650` | 合规替代 | 职责（装载/周期/退出/可见性）全部仍在，形态换成 console host；不是缺陷 | — |
| 2 | ini 装载入口（`WM_COMMAND 0x8003`，一次性读全部配置并触发装载） | 21275-21319 | `DataServerOptions.Load` `DataServerOptions.cs:64-84`（构造期一次读） | 有 | 时机等价（都在开始服务前） | — |
| 3 | ini 键 `EnableSymbolsOnName` → 建角名字「允许符号」总开关 | 读 21276-21277；**用 22439**（=0 时逐字符拒绝非字母数字） | 仅日志 `DataServerHost.cs:615`；0x0A 校验用硬编码字符门 `Handlers/CDeepDiveHandlers.cs:211` | 半 | 配置项失效：主侧无法用 ini 放开/收紧名字符号规则；改行为只能改代码 | P2 |
| 4 | ini 键 `EuropeLicenseServer` / `NewLicenseServer`（离线授权服务器） | 21278-21280（`NewLicenseServer!=0` 存 `DAT_1401b63ee`，**全仓仅此一处赋值、无读者**） | 无 | 合规替代 | 授权链整体不重建（私服离线）；`NewLicenseServer` 在原版自己也是死值 | — |
| 5 | ini 键 `RecordProtocol`（协议收发日志开关） | 21281（返回值未存全局，仅落地一次） | 无条件全量落 `PACKET_LOG/yyyy-MM-dd.txt` `ServerLog.cs:19,26` | 合规替代 | 主侧日志恒开、磁盘占用高于原版关档；可日后补开关 | P3 |
| 6 | ini 键 `RestoreDay/RestoreHour/RestoreMinute` → RestoreOffline 过期窗口 | 21282-21285 | `DataServerOptions.cs:80-82` + 换算 `:61-62`，读者 `Handlers/CRestoreOfflineListHandler.cs:89,99` | 有 | 与原版 `DELETE FROM RestoreOffline where GETDATE() > DATEADD(ss,%d,Data)`（**66336**）逐字一致 | — |
| 7 | ini 键 `MonsterSoulConverterPath/DayOfWeekly/Hour/Minute` | 21289-21300 | 无（XML 路径与周滚动时刻都不存在） | 缺 | 见 #19（周期任务缺失）；周任务日/时/分不可配 | P0 |
| 8 | ini 键 `ImperialGuardianRenewalDayOfWeekly/Hour/Minute` | 21302-21310 | 无 | 缺 | 见 #21 | P0 |
| 9 | ini 键 `ItemDropLimitPath` → 装载 ItemDropLimit.xml | 21313-21314 + `FUN_14004f680`:50535 | `DataServerOptions.cs:79` + `DataServerHost.cs:132-136`（`ResolveDataPath` 回退 `Data/Item/`） | 有 | 主侧多一条部署布局回退，方向更宽 | — |
| 10 | ini 键 `BattlePassPath` → 装载 BattlePass.xml | 21317-21318 + `FUN_1400106d0`:11628 | 路径**硬编码** `DataServerHost.cs:126`（`Data/Event/BattlePass/BattlePass.xml`），ini 键不读 | 半 | 部署换目录即装载失败→调度器停摆；ini 可配性丢失 | P1 |
| 11 | BattlePass.xml **根开关**（`*param_1 = 1/0`）→ 10s 调度器的总闸 | 开关写 11801（判据 11786-11798）；调度器读 `if (*param_1=='\0') return;` **12042** | 无根开关解析：`BattlePassSchedule.Load` `Handlers/BattlePassSchedule.cs:187-203` 只取 `Schedule/Info`；主侧闸门是 `LoadError is not null`（`DataServerHost.cs:779`） | 半 | XML 里把 BattlePass 关掉（属性≠'1'）时：原版整条调度器静默停摆，主侧仍会广播事件 2 / 开季事件 1 | P1 |
| 12 | `AllowableIpList.txt` 启动装载（准入白名单） | 调用 21286；装载器 `FUN_140008ba0`:6432，文件名 6488；**准入查表点 28357**（`FUN_140028fa0`:28336） | `IpAllowList.Load` `DataServerHost.cs:118`；判定 `:942`；准入 `:668-673` | 半 | 失败方向反转：原版文件异常 = 终止进程（见 #14），主侧**空表 ⇒ 全放行**（`_allowed.Count == 0 \|\|`），且路径取 `BaseDirectory` 而非原版的 `.\`（CWD） | P1 |
| 13 | `BadSyntax.txt` 启动装载 → 名字屏蔽表 | 调用 21287；装载器 `FUN_14000cda0`:9389（文件名 9407）；**读者 22426-22437**（建角校验） | `Options.BadSyntaxPath` 零读者（`DataServerOptions.cs:15`）；仅 `Handlers/CRenameHandler.cs:38-44` 自己按硬编码候选路径读；0x0A 处不查表（`CDeepDiveHandlers.cs:212` 注释「屏蔽表空」） | 缺 | 屏蔽表不可配、覆盖面只到改名支；建角/0x0A 支与原版判据不同源 | P2 |
| 14 | 装载失败的失败方向：文件缺失/解析失败 = **进程终止** | `FUN_140066ca0`:68894-68899（调 `FUN_14362dacd`，调用点标 `Subroutine does not return`）；站点 11757（BattlePass「Error - %s file load failed!」）、9411（BadSyntax）、6488 区（AllowableIpList） | 一律「不致命 + 启动日志点名」：`DataServerHost.cs:127-128,134-136`、`BattlePassSchedule.cs:79-85`、`ItemDropLimitTable.Load` | 半 | **静默降级**风险：ItemDropLimit 档没读到 ⇒ 掉率闸门整个放行、白名单空 ⇒ 全放行，进程却「启动成功」 | P1 |
| 15 | 启动期公会内存表装载（`CGuildManager`） | `FUN_1400481e0`:44981（`SELECT * FROM Guild`:45033 + `SELECT * FROM GuildMember`:45220） | `Handlers/GuildRegistry.cs:60-80` 首请求懒装载 + 10s 退避；装载失败回退 SQL 存在性判断 | 半 | 可观察差异：**首个 0xE0 请求**落在装载完成前时，结果码 3（同名/不存在）判定与原版不同源；DB 启动期不可用时原版装载即失败、主侧继续跑 | P2 |
| 16 | 主周期任务 `WM_TIMER(100)`（一条定时器挂 6 件事） | 21342-21402 | 主侧拆成两条独立 `PeriodicTimer(10s)`：`DataServerHost.cs:727-755`、`:777-849` | 半 | 只有 2/6 件事被搬过来（#14/#15 两支），其余 4 支见 #17-#21 | P0 |
| 17 | 日清族：`delete_EventEntryLimit` + `UPDATE CreacteCharacterLimit SET CreateCount=0` + `UPDATE QuestWindows SET QuestDaily_*=0` | `FUN_140044e10`（块 42820 起；SQL 42871/42888/42901；日志 42946 `[EventEntryLimit][MainProc] Delete All Info`） | **无任何后台任务**；只有 0xEC 读写 handler（`CEventEntryLimitHandler.cs`）与 QuestWindows 读写 | 缺 | 活动入场次数 / 建角周限制 / 任务日常位**永不清零** ⇒ 关阀后玩家次日仍被计数挡住 | P1 |
| 18 | MonsterSoulConverter 周滚动 | `FUN_140057cb0`（57089 起；SELECT 57144 / INSERT 57265；日志 57233/57391 `[MainProc][1][Expire Mission Info]`） | 无任务；只有注册推送时读一次（`RegistrationPushFrames.cs:112-133`） | **缺** | 0xF2 112B 推送的**数据源**永不推进 ⇒ GS 永远收到旧周任务； ini 的 DayOfWeek/Hour/Minute 也无落点 | P0 |
| 19 | Labyrinth 联赛主循环（`update_T_LabyrinthLeague` 周期推进 + 全清） | `FUN_140053510`（53896 起；UPDATE 53965；日志 54020 `[Labyrinth][MainProc] Delete All Info`） | 无任务；只有 0x77 读写 handler（`CLabyrinthHandler.cs:141-168`） | 缺 | 联赛 `FristPlay/FloorFristPlay` 与结算窗口不随周期推进 | P1 |
| 20 | ImperialGuardianRenewal 周滚动 | `FUN_14004ea40`（49995 起；SELECT 50038 / INSERT 50121 / DELETE 50197；日志 50110/50171） | 无任务；只有注册推送时读一次（`RegistrationPushFrames.cs:149-169`） | **缺** | 0xF3 32B 推送的 `MainAttribute` 永不轮换 ⇒ 守护属性恒定 | P0 |
| 21 | CustomReward 日删 | `FUN_14001d710`（21031 起；`DELETE CustomRewardEveryday`:21086；日志 21127） | 无任务；只有 0xFD/55 读写（`CCustomRewardHandler.cs:42-49`） | 缺 | 每日奖励行不过期 ⇒ 账号永远「今天已领」 | P1 |
| 22 | ItemDropLimit **周清零**（10s 门内的按星期块） | 门 21347-21349（`GetTickCount` 差 ≥10000）；星期算法 21350-21357（`localtime`→`tm_wday+1`）；逐条判据 21361-21374（`node[5]==today && node[6]!=1`）；SQL 21364；置位 21368；日志 21369 | `ItemDropLimitLoopAsync` `DataServerHost.cs:727-755` + `TakeDueRules/ResetDueAsync` `Handlers/ItemDropLimitTable.cs:355-376,395+`（`:357` = `(int)DayOfWeek+1`，`:362-371` = DayOfWeek/标志，`:406` = UPDATE） | 有 | 周期(10s)、星期口径、每日一次标志均一致。**已登记的有意偏离**：`ShouldKeepResetDone`（`:389`）UPDATE 失败回滚标志重试；原版 21368 **无条件**置位 ⇒ 一次瞬时失败丢整周清零机会。主侧更稳 | — |
| 23 | BattlePass 10s 调度器主体 | `FUN_140010db0`:12006-12175（10s 门 12045-12050；严格窗 `start<now<end` 12063-12066；ID 变化判据 12068；清旧季任务 12069-12073；写三字段 12074/12082/12090；INSERT 季行 12092-12096；**广播事件 1** 12097-12114；`[0x7C]=0` 12115；**空闲事件 2 且只发一次** 12122-12142，`[0x7C]` 判据 12122） | `BattlePassLoopAsync` `DataServerHost.cs:777-849` + 纯判据 `BattlePassSchedule.Decide` `:154-177` / `TryGetActive`（严格窗 `:130`）/ `EnsureScheduleRowAsync` `:856-885` / `ResetSeasonMissionsAsync` `:888-896` | 半 | 见「特别核 1」逐条对照：SQL 文本、事件号、只发一次、开季复位四项**完全一致**；差异在**首拍语义**与**总闸来源**（#11）、capture-only 门 | P1 |
| 24 | 装载期补行 `InitBattlePass`（**不广播**） | `FUN_140011100`:12181-12313（严格窗 12228-12231；写三字段 12233-12235；日志 12248；`SELECT * FROM BattlePassSchedule` 12266-12267；**失败或无行 ⇒ INSERT** 判据 12268 `cVar4==0 \|\| sVar5==100`；INSERT 12272-12274；全程无发送器） | `DataServerHost.cs:799-811`（首个 tick 判 `!initialised` → `TryGetActive` → `EnsureScheduleRowAsync` → `continue`） | 半 | 伪码逐支一致；**时机不同**：原版在 ini 装载阶段（服务开始前）执行，主侧推迟到**第一个 10s tick** ⇒ 季行 INSERT 晚约 10s | P2 |
| 25 | 接收链 A：阻塞/`WSAAsyncSelect` **客户端**链（只认 C1/C2/C3/C4） | socket `FUN_14001d080`（net:1337）；connect+`WSAAsyncSelect(0x23)` `FUN_14001d0c0`:20736-20810（站点 20788，收/发缓冲 0x80000 初始化 20790-20793）；recv `FUN_14001d260`:20812（正文 `ds_recv_decompile.c:3-83`，头判据 39-52 **仅 C1/C3 与 C2/C4**，未知头 → 日志 + `closesocket` 45-47）；send `FUN_14001d5b0`:20975；`Max msg size` 守卫 `FUN_14001d3f0`:20900 | 无出站客户端链（对端功能=授权，见 #4）；C1/C2/C3/C4 解析被并入 GS 侧解码器 `Common/Protocol/src/MuPacketStreamDecoder.cs:65-109` + `DataProtocol.Observe` `DataProtocol.cs:56-85` | 合规替代 | 该链自身职责已消 ⇒ 不计缺陷；但它带走的「C1/C3/C2/C4 判据」现在长在 GS 口上 ⇒ 见 #27 的兼容性反转 | — |
| 26 | 接收链 B：asio/IOCP `WSARecv` + `AcceptEx` **服务端**链（GS 口） | WSARecv 路径 `FUN_140077e20`（`ds_live_decompile.c:5-131`，站点 107；错误码归一 109-119）；完成例程 `FUN_140078710`:83878；WSASend `FUN_140078050`（live:297-417）；`PostQueuedCompletionStatus` 关闭广播（live:254）；bind/endpoint 与连接对象池 `FUN_1400708f0`:76727（bind 站点 net:5007） | `TcpListener` `DataServerHost.cs:607-610` + `AcceptTcpClientAsync` `:626` + 单条 `ReadAsync` 流循环 `:681-701` + 集中发送 `ServerConnection.SendFrameAsync/SendFrameAsDevsAsync` `:979-1038` | 合规替代 | IOCP→TAP 属宿主换形态；职责（多连接收/发/异常隔离）仍在，`:695-699` 的逐帧异常隔离比原版更稳 | — |
| 27 | GS 口**帧头判据**：只认 DEVS（`[0]=0x38` 且 `[5]=0xF9`，长度 u32 LE，≥10） | `FUN_140033880`:28998-29147（长度缓冲复用 29033-29035；`param_3<10` ⇒ 0xffffff01 29037；`*param_2==0x38` 29042；`param_2[5]==0xf9` **29044**；`len=u32@[1]` 29045 且 `<10` 报错 29047；其余全部落 `[DEBUG][DEVSNetworkPacket][ParsePacket] MH1/MH2 !=` 返回 0xffffff00 29079-29127） | `MuPacketStreamDecoder.TryRead` case `DevsFrame` `MuPacketStreamDecoder.cs:98-106`：**只验 `[0]=0x38` 与 len≥10，不验 `[5]=0xF9`**；且 `skipLeadingGarbage`（`:65-72`）会主动找下一个 0x38/C1/C2/C3/C4 重同步 | 半 | 主侧对 GS 口是原版**超集**：C1/C2/C3/C4 帧（含 `C1 3A 00` 旧注册形状 `DataProtocol.cs:32-47`、`RegistrationHandler.cs:78-94`）能被解析并派发，原版会拒收；坏 `[5]` 的伪 0x38 帧也会被当合法帧派发。兼容性↑、与原版判据一致性↓ | P2 |
| 28 | 缓冲上限 0x80000 与「协议长度错」拒帧即断连 | 缓冲 20790-20793；长度/头错 ⇒ `closesocket` 返回（`ds_recv_decompile.c:45-57,66-68`） | `ServerConnection.Decoder = new(0x80000)` `DataServerHost.cs:963`；`Append` 超 2×上限抛（`MuPacketStreamDecoder.cs:49-52`）；`HandleConnectionAsync` 捕 `InvalidDataException` ⇒ 结束连接 `:704` | 有 | 上限与失败方向（断连）一致 | — |
| 29 | 20 槽服务器注册表：`AddServer` 满槽判定 + **过期槽顶替**（>10s 最旧） | `FUN_1400291a0`:28449-28645（三字段有效性 `[0]<0x14 / [1]!=0 / conn!=0` 28488-28489；stale 选择 `10000 < now-slotTick` **28490-28495**；无 stale 则回绕扫 20 槽 28502-28515；满且不可顶替 ⇒ `"User connection refused due to no slot available ( %s:%d )"` **28518-28533**；写 tick 28584-28585；`AddServer` 日志 28590；`[OK] Refresh connection successfully [IP:%s][uID:%d][ServerIndex:%d]` 28625） | `_servers` = `ConcurrentDictionary<int,GameServerEntry>` `DataServerHost.cs:25`，键=连接序号 `RegistrationHandler.cs:57/83`；**无上限、无过期淘汰、无拒绝支**；`Options.MaxServers=400` 零读者（`DataServerOptions.cs:17`） | 缺 | 原版硬上限 20 且「死槽 10s 后可被同/新 IP 顶替」；主侧槽位只随 TCP 关闭回收 ⇒ GS 半开连接长期占位、且可无界接入 | P1 |
| 30 | `DelServer`（连接关闭即摘槽并清零槽体） | `FUN_140064e90`:67303（日志 67336）+ 调用点 `FUN_140029520`:28648（按连接上的 `+0x218` 槽号） | `HandleConnectionAsync` finally `DataServerHost.cs:705-712`（`_servers.TryRemove` + `SessionStore.Drop` + `[ServerManager][id] DelServer` + `WriteStatus`） | 有 | 语义一致；主侧额外清了会话表 | — |
| 31 | 广播 = 遍历 20 槽 + 槽有效性过滤（定向中继类也按 ServerCode 选槽） | 12107-12114（事件 1）、12133-12141（事件 2）、22420（应答回指定槽）；`0x80/1c`、`0xFD/20-21`、`0x72/20` 类按 ServerCode 选单槽 | `BroadcastDevsFrameAsync` `DataServerHost.cs:61-84`（遍历 `_servers∩_connections`）、`BroadcastFrameAsync` `:32-55` | 半 | 已登记约定「不臆造槽位过滤」（现状总账 L90/L205）：定向转发在主侧变全广播。影响面属分派层，本轮只登记非分派侧成因（无槽位表 ⇒ 无法定向） | P1 |
| 32 | 注册后出站推送 4 帧（ACK 16B → 0xF2 112B → 0xF3 32B → 0x90/02 40B） | `FUN_14001f010`:21498-21665（ACK 组帧 21552-21557；`SELECT ItemCount` 21588 / 缺行 `INSERT` 21614；ServerInfo 日志 21632；0xF2 21634-21654；0xF3 21655-21662；0x90/02 = `FUN_140012610(&DAT_1400b21e0,param_2,0)` **21663**） | `RegistrationHandler.HandleAsync` DEVS 支 `:51-76` + `RegistrationPushFrames.SendAsync` `:53-65`（含 `ReadItemCountAsync` `:27-50`） | 半 | **CaptureOnly 门**：`RegistrationHandler.cs:61,67` ⇒ 默认模式只回 ACK，后 3 帧不发；原版无条件发 ⇒ GS 端周任务/守护/BattlePass 状态在默认链路拿不到 | P1 |
| 33 | 0x90/02 的第二触发（调度器广播） | 12097-12114 / 12122-12142 | `DataServerHost.cs:838-840` `BroadcastDevsFrameAsync(BuildBattlePassFrame(emit),0x90,0x02)` | 有 | 广播**真到 GS**（`:64-73` 逐连接 `SendFrameAsDevsAsync`，失败有 WARN 计数 `:79-80`）；同样受 `:791` capture-only 门 | — |
| 34 | 注册推送的数据源 = **调度器运行态**（粘性），非独立重算 | `FUN_140012610`:13099 与 `FUN_140010db0`/`FUN_140011100` 共用同一对象 `DAT_1400b21e0`（21663 / 21401 / 21319），字段 `+0x20/+0x48/+0x70` | 两套语义刻意分开：粘性 `BattlePassSchedule.Resolve` `:104-117`（取「已开始中最近一季」）供注册推送；严格窗 `TryGetActive` `:126-138` 供调度器 `Decide` | 半 | 「刻意不合并」**成立**（原版两侧本就不等：切换认严格窗、上报认粘性状态）。残留边界：主侧 `Resolve` 是无状态重算，若 DS 在整季期间下线过，原版上报空闲态而主侧上报该季；且 capture-only 下 `Resolve` 仍工作而调度器不工作 ⇒ 同一进程内两套时钟 | P2 |
| 35 | 主动推送的额外两帧（0x05/01、0xF8/3A） | 原版 A/B 回放实测：注册后**只回 4 帧**（`RegistrationPushFrames.cs:70-73` 注释引 replay_diff 结论） | 已注释停用 `RegistrationPushFrames.cs:74-80`（`SendExtraPushesAsync` 无调用点） | 有 | 与原版一致；死代码建议下轮删除 | P3 |
| 36 | RestoreOffline 过期清扫（按请求触发，非定时） | `FUN_140063c50`:66265（`DELETE … DATEADD`:66336 / `SELECT … ServerCode`:66340；DELETE 失败**不判返回值**） | `CRestoreOfflineListHandler.cs:82-128`（`:99` DELETE 同文本，`:95-106` 失败降级继续，`:108+` SELECT 失败即 return） | 有 | 触发点/周期与原版一致（都是 0xFE/01 请求驱动）；失败方向一致；去重两张 map 亦复刻（`:123-125`） | — |
| 37 | DB 连接建立（DSN-less `DRIVER={SQL Server};Server=(local);…` + 全量诊断枚举） | `FUN_140061c40`:65013（连接串 65032；`SQLDriverConnect` 65038；失败时 `SQLGetDiagRec` 循环到 `!=100` 逐条收集 65041-65048） | `SqlConnectionFactory` `Repositories/IDbConnectionFactory.cs:24-39`（`DSN=…;UID=…;PWD=…;Database=…`，每次新建即抛首条异常） | 半 | 连串形态不同（DSN vs DSN-less）；失败日志只有一条，缺原版的多条诊断 ⇒ 排障信息少 | P3 |
| 38 | 连接/语句对象复用队列 + 未归还断言 | checkout `FUN_140079ac0`:85064-85107（计数 +0xd0、环 +0xb8、锁 +0x70）；release `FUN_140005eb0`（如 21562/21664）；析构断言 `FUN_140079850`:84934（文本 84972） | 无池：每查询 `db.Create()`（如 `RegistrationPushFrames.cs:30`、`DataServerHost.cs:745,807,820`） | 半 | 高并发下句柄/登录抖动、无「未归还」自检；正确性无影响（`.NET ODBC` 驱动层默认池可部分兜住，未在部署 ini 中显式配置） | P2 |
| 39 | 每日日志文件（`%04d-%02d-%02d.txt`）+ 分级打印 | 写文件 `FUN_1400562f0`:55928（串 `S_s__04d__02d__02d_txt`@0x1400562f0）；打印 `FUN_140066d20`:68903（级别 0/1，格式化缓冲 0x1400）；打开失败 `FUN_140056ff0`:56455（`S_s__Could_not_open_file`） | `ServerLog` `ServerLog.cs:11-26`（`LOG/yyyy-MM-dd.txt` + `PACKET_LOG/yyyy-MM-dd.txt`，`AutoFlush`） | 有 | 日切职责仍在，命名格式由 `yyyy-MM-dd.txt` 换为 `0000-00-00.txt` 同构（无功能差）；原版单文件、主侧拆两文件 | — |
| 40 | 控制台/窗口输出 + 终止确认框 | `WM_CLOSE` 提示「closing executable, please wait for all the information to be saved correctly.!」21251-21256；`WM_COMMAND 0x69` 「Are you sure to terminate DataServer?」21264-21267；`0x84`/`WM_DESTROY` → `DestroyWindow`/`PostQuitMessage` 21247-21249,21270-21273 | `Console.OutputEncoding` + 日志 echo（`ServerLog.cs:36`）；`Console.CancelKeyPress` `Program.cs:46-50`；`runtime/stop.request` 250ms 轮询 `Program.cs:97-120` | 合规替代 | 交互形态换了（GUI→控制台/文件信号），职责（可控停止）仍在 | — |
| 41 | 优雅退出：先落数据再销毁，销毁时校验 DB 游标归属 | `0x8004` → `FUN_140074c90`:80535（守卫 `DAT_1401b6540!=0 && +0x78!=0` 21326-21328）；`WM_DESTROY` → `PostQuitMessage` 21247；`FUN_140076df0`（`shutdown` 串 @0x140076df0）；断言 #38 | `RunAsync` finally `DataServerHost.cs:631-649`：取消 → 停 listener → Dispose 连接 → `Task.WhenAll(...).WaitAsync(5s)` → `WriteStatus("stopped")` → `DumpCensus` | 半 | 主侧**无「等待所有存档落库」的排空语义**（5s 超时只等接收任务，不等在途 SQL），原版关闭前明确承诺等待保存；capture-only 下风险被掩盖 | P2 |
| 42 | 运行可见性：槽位/连接状态列表（GUI 每 tick 重绘 27 行、按状态上色） | `WM_TIMER(101)` 块 21404-21461（0xB0 行距、状态 0/1/2/3 → RGB 0/0xFF/0xFF00/0xFF0000） | `StatusLoopAsync` 5s 写 `runtime/status.json` `DataServerHost.cs:715-720,906-916`；`DumpCensus` `:898-904` | 合规替代 | 原版无 status 文件、主侧无 GUI；职责（存活 + 槽位数 + 计数可观测）由 JSON 承担。周期 5s 与原版 GUI tick 无对应，但无功能后果 | — |
| 43 | Licence 出站连接与 8h 保活重连 | `WM_TIMER(102)` → `FUN_14007d250`:86838（门限 `28799999` 86847、`CreateThread` 86849、失败即 `closesocket`+`FUN_14007cdd0` 86854-86855）；线程体 `FUN_14007d340`:86871；应答分派 `FUN_14007b6f0`:86180（0/1/2 支 + `[Packet Unk] Haad:%X`） | 无 | 合规替代 | 唯一出站上游，职责=官方授权校验，私服不需要；不计缺陷。副作用：主侧不存在「出站 socket」这一类代码路径（若日后要接 EX/Join 主动连出需从零建） | — |
| 44 | 上游连接面：DS↔GS（入站 55960）、DS↔Licence（出站）、DS↔EX/Join/Chat | 监听口来自 ini `DataServerPort`；`ws2_32!connect` 全镜像**只有 1 个站点**（`FUN_14001d0c0`，net:1353）⇒ 原版 DS 无任何面向 EX/Join 的出站链 | `DataServerHost.cs:607-610` 单监听口；无出站客户端 | 有 | DS↔GS 入站 + 注册 + 掉线摘槽 主侧齐；DS↔EX/JoinServer 在原版就**不存在**（各自独立服务，GS 分别连），主侧无需补 | — |
| 45 | 注册心跳 / 槽位活跃度刷新点 | 槽 tick 写入点仅见 `AddServer`（28584-28585，`DAT_142e71c70`），`#29` 的 10s 判据即用它；未见独立心跳帧 | 主侧无槽位心跳；GS 侧有 `CHeartbeatHandler(0x39/0xF0)`（`DataServerHost.cs:173-174`，属分派层） | 证据不足 | 「原版是否每帧刷新槽 tick」未定论 ⇒ `#29` 的过期淘汰精确触发条件待补证 | P2 |

---

## 三、P0 / P1 缺口清单（含 file:line）

### P0（数据永久错 / 默认链路功能不可用）

> 计数口径：JSON 里 P0 共 **5 行**，但它们是**同一个缺陷族**——#18/#20 两条根因 +
> #16（父定时器 `WM_TIMER(100)` 只搬 2/6 支，随根因一并修）+ #7/#8（`MonsterSoulConverterPath/DayOfWeekly/Hour/Minute`
> 与 `ImperialGuardianRenewal*` 两组 ini 键因任务缺失而彻底无落点，随任务补回自动闭合）。修一条即修一族。

1. **MonsterSoulConverter 周滚动任务缺失**
   原版：`WM_TIMER(100)` → `FUN_140057cb0`（`ds_all_functions.c:21344`；SQL 57144/57265）。
   主侧：无定时器；`RegistrationPushFrames.cs:112-133` 只在注册时读一次 `MonsterSoulConverterWeeklyInfo`。
   影响：0xF2 112B 推送的 `WeeklyResetDate` 与 5×16B 任务位永不推进；ini 的
   `MonsterSoulConverterDayOfWeekly/Hour/Minute`（21292-21300）无落点。
   落点建议：新增 `MonsterSoulLoopAsync` + `DataServerOptions` 三个键。

2. **ImperialGuardianRenewal 周滚动任务缺失**
   原版：`ds_all_functions.c:21346` → `FUN_14004ea40`（SQL 50038/50121/50197）。
   主侧：无；`RegistrationPushFrames.cs:149-169` 只读一次。
   影响：0xF3 32B 的 `MainAttribute` 恒定；ini `ImperialGuardianRenewal*`（21302-21310）无落点。

### P1（可观察行为差异 / 准入与容量风险）

> 计数口径：JSON 里 P1 共 **11 行**，本清单归并为 9 条 —— `#23 BattlePass 调度器` 并入 #9/#10/#11
> （同一条循环的三处判据差异），`#31 广播定向过滤` 并入 #6（缺槽位表是其唯一成因）。逐行判定见 §二。

3. **日清族整体缺失**（`FUN_140044e10`，`ds_all_functions.c:21343`；SQL 42871/42888/42901）
   ⇒ `EventEntryLimit` 入场次数、`CreacteCharacterLimit.CreateCount`、`QuestWindows.QuestDaily_*` 永不归零。
   落点：`S21-DataServer/src/DataServerHost.cs:618-620`（新 loop 注册处）+ 新 `DayResetTable`。

4. **Labyrinth 联赛主循环缺失**（`FUN_140053510`，21345；UPDATE 53965）
   ⇒ `T_LabyrinthLeague.FristPlay/FloorFristPlay` 与周期全清不发生。

5. **CustomReward 日删缺失**（`FUN_14001d710`，21400；DELETE 21086）
   ⇒ `CustomRewardEveryday` 不过期，与 `CCustomRewardHandler.cs:42-49` 的「今日已领」判据叠加成永久拦截。

6. **20 槽注册表语义缺失**（`FUN_1400291a0`:28449；stale 判据 28490-28495；拒绝 28518-28533）
   主侧 `DataServerHost.cs:25` 无上限、`Options.MaxServers`（`DataServerOptions.cs:17`）零读者、
   死槽仅随 TCP 关闭回收（`DataServerHost.cs:705-712`）。
   影响：无界接入 + 半开连接占位；`#31` 定向转发无法实现（无槽位↔ServerCode 映射）。

7. **白名单空表 = 全放行（失败方向反转）**
   `DataServerHost.cs:942` `IsAllowed => _allowed.Count == 0 || _allowed.Contains(address)`；
   原版文件异常即终止进程（`FUN_140066ca0`:68894，站点 9411/11757）。
   影响：`AllowableIpList.txt` 缺失 ⇒ `UseControlIp`（`:668`）形同关闭。

8. **装载失败一律软降级**（#14）
   `DataServerHost.cs:127-128,134-136`。ItemDropLimit 档没读到 ⇒ 闸门整个放行（掉率限制静默失效）。

9. **BattlePass.xml 根开关未解析**（写 11801、读 12042 vs `BattlePassSchedule.cs:187-203`）
   XML 内把 BattlePass 关掉时主侧仍会广播事件 1/2。

10. **BattlePassPath ini 键未读**（21317-21318 vs `DataServerHost.cs:126` 硬编码路径）。

11. **注册后 3 帧推送被 CaptureOnly 关掉**（`RegistrationHandler.cs:61,67` vs 原版无条件 21634-21663）；
    与全仓 P0-1（`DataServerOptions.cs:26` + `DataServer.ini:15`，早退 **194** 处）同源，但这是
    「即使不关阀也仍要单独验证」的出站面：**默认模式下 GS 收不到 0xF2/0xF3/0x90**。

---

## 四、合规替代与已闭合项（防下轮误修）

**A. 合规替代 —— 宿主换形态，不要当缺口去补**

| 项 | 说明 |
|---|---|
| WinMain/CRT/atexit 符号缺失（#1） | 职责已由 `Program.Main`+`RunAsync` 承担；不要再去找「启动符号」 |
| GUI 窗口、终止确认框、状态列表（#40/#42） | 由控制台 echo + `runtime/status.json` + `stop.request` 承担；**不要**为主侧补 GUI |
| Licence 出站连接与 8h 保活（#43） | 私服离线不需要；`EuropeLicenseServer/NewLicenseServer/RecordProtocol` 三键一并归此类，**不需要按原版语义补**（`NewLicenseServer` 在原版自身也是死值，见 #4） |
| `WSAAsyncSelect`/IOCP/`AcceptEx` → TAP（#26/#28） | 收发热路径等价；主侧逐帧异常隔离（`DataServerHost.cs:695-699`）是加固，非偏离 |
| 接收链 A 整体消失（#25） | 该链唯一客户是 Licence；链职责已消 ⇒ **不要**把它当成「缺一条 GS 兼容链」去重建 |
| DSN vs DSN-less 连串（#37） | 平台无关性优先；不要为了对齐把连串改回 `(local)` |

**B. 已闭合 / 已核对一致 —— 逐项给过结论，勿重复开单**

| 项 | 结论 |
|---|---|
| ItemDropLimit 周清零（#22） | 周期 10s、`tm_wday+1` 口径、每日一次标志、SQL 文本全部一致；失败重试是**已登记的有意偏离**（`ItemDropLimitTable.cs:381-389`，D2），原版 `ds_all_functions.c:21368` 无条件置位 |
| BattlePass 调度器的 4 条语义（#23） | 严格窗 `start<now<end`（`:130` vs 12063-12066）、ID 变化才切（`:159` vs 12068）、**事件 2 只发一次 + 开季复位**（`DataServerHost.cs:102,827,833` vs 12115/12122）、装载期**不广播**（`:810` vs `FUN_140011100` 全文无发送器）—— 已闭合 |
| 装载期补行 SQL（#24） | `SELECT * FROM BattlePassSchedule WHERE BattlePassID=%d` 失败**或**无行才 INSERT（12266-12274）= `EnsureScheduleRowAsync` `DataServerHost.cs:856-885`；两支合并是伪码原样，不是我方兜底 |
| 0x90/02 广播是否真到 GS（#33） | 真到：`BroadcastDevsFrameAsync` `DataServerHost.cs:61-84` → `SendFrameAsDevsAsync` `:1020-1038` → `WriteAsync`；失败有计数与 WARN（`:77-80`） |
| RestoreOffline 过期清扫（#36） | 触发点（请求驱动，非定时）、SQL 文本、DELETE 失败继续 / SELECT 失败即返回 的去向，与 `FUN_140063c50` 66336/66340 一致 |
| 服务器注销 DelServer（#30） | 一致，且主侧附带 `SessionStore.Drop` |
| 帧头判据覆盖（#27） | `DataProtocol.Observe` `:56-85` 覆盖 DEVS(`[8]`，`0xE0` 特例读 `[7]`) + C1/C3(`[2]`) + C2/C4(`[3]`)，与两条原版链的判据并集等价；**唯一未覆盖项是 `[5]=0xF9`**（已列 P2，非分派面） |
| 缓冲上限 0x80000（#28） | 一致（`DataServerHost.cs:963`，注释即引 `sub_14001D260`） |
| 上游连接面（#44） | 原版 DS 无 DS↔EX / DS↔JoinServer 出站链（全镜像仅 1 个 `connect` 站点）⇒ **不存在该缺口**，不要为此新建出站客户端 |
| Options 零读者 | 只剩 `BadSyntaxPath`、`MaxServers` 两个（#13/#6 已分别开单）；旧账「31 个」已失效 |

---

## 五、证据不足

1. **槽位活跃度刷新点（#45 / 缺口 #6 的精确化）**：只证到 `AddServer` 写 `DAT_142e71c70`
   （`ds_all_functions.c:28584-28585`）。每收一帧是否刷新未定论 ⇒ 「10s 无流量即判定为死槽」的
   触发条件不能直接照抄进主侧。取证建议：在 `FUN_140028fa0`/`FUN_140029580`（dispatcher 唯一调用者，
   见 `ds_registry.json` `chain["0x1400296e0"].callers=["0x140029580"]`）里找 tick 写入。
2. **`WM_TIMER(100)` 的实际触发周期**：`SetTimer` 在镜像里只见到 1 个显式站点
   （`ds_all_functions.c:21261`，且 Ghidra 原型退化为 `void`），100/101/102/103 四个 ID 的 ms 间隔未取到。
   ⇒ 主侧 `PeriodicTimer(10s)` 与「原版 10s」的对应关系是靠 **块内 `GetTickCount` 自门**
   （21348 `9999 < Δ`、12046 `< 10000`）反推的，可信但非直证。
3. **`FUN_140033880` 三个错误码（0xffffff01/02/00）在 asio 层的后续处置**：无直接调用者（vftable 目标），
   「拒帧 = 断连还是丢帧续读」未定论 ⇒ 影响 #27 兼容性判定的严重度评级。
4. **IG / MSC 周滚动时是否伴随主动广播**：`RegistrationPushFrames.cs:16-18,21` 记录了 `[28]` 字节
   「注册场景=3，广播路径 1=init/2=newday」的常量族，强烈暗示原版周期任务会广播 0xF2/0xF3，
   但广播站点未在 `FUN_140057cb0`/`FUN_14004ea40` 正文中定位到 ⇒ 缺口 #1/#2 的「广播面」影响待证。
5. **`FUN_140074c90`（退出 0x8004）到底 flush 了什么**：函数体 80535 起是对象图销毁/引用计数收口，
   未定位到「等待在途 SQL 落库」的等待点 ⇒ #41 的排空语义差距只能定性，不能定量。
6. **BattlePass 根开关的属性名**：只证到「属性首字符需为 `'1'` 或落在 `0x2100000021` 位图内」
   （11785-11788），属性名串未定位 ⇒ 主侧要读该开关需先补属性名取证。
7. **`RecordProtocol` 的读者**：调用点 21281 的返回值未存全局（未捕获），可能经 `thunk` 直接落地；
   「日志开关是否真生效」未证 ⇒ #5 保持合规替代但不下「原版无用」的结论。

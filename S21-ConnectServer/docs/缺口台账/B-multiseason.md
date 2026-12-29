# Lane B · 多赛季 ConnectServer 功能对照复核（第 34 轮 · 2026-10-26）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> **仓库根**：`E:\MU单机\S20S21服务端逆向`。下文 `文件:行` 均为仓库相对路径；老季语料在 `E:\IGCN S21\` 下，另标。
> **立场**：全程只读。未改任何 `.cs`/`.ini`/既有文档，未 `git commit/checkout/reset/stash`，未跑 `dotnet build`
> （构建/自检/集成基线由主控实跑：Release 0 警 0 错、`--self-test` 全绿（★量纲按 C2 M7 订正：输出 61 行 PASS / 分母 54 组可失败单元，旧述「61 组 PASS」是量纲错误）、`--integration-test` 全绿、exit 0）。
> **复核对象**：32 号（直接前作）· 33 号（第三轮修复声称 30 条落码）· `文档/跨服联动缺陷台账_2026-10-26.md`（XSV-06/XSV-28）·
> `文档/S21跨服联动修复与验收_2026-10-26.md` · `connect/cs-audit32/B-multiseason.md` · `_函数对照表/S21-ConnectServer/*` · `connect/cs-gap/CS-{A..E}`。
> **判定口径**（与 32 号 §一 一致）：只按职责/结构/**可观察行为**；码值、枚举、偏移、包长、变量名、日志措辞本身不作差异依据
> （码值直接改变可观察行为时除外）。三层分类 ①真缺口（原生有+主侧无）/②老季独有（不算缺陷）/③主侧自身缺陷；P0–P3。
> **本环境没有可运行的原生 CS**，原生侧一律标「静态」；`dump/LOG/2026-10-01.txt` 是**盘上原生历史日志产物（一手文件，非本轮实跑）**，
> 引用时写「原生历史日志」，不写「实测」。

---

## §〇 一页结论

| 问题 | 现值（本轮） | 与 32 号的 Δ |
|---|---|---|
| **闭合率（原生职责 112）** | **78/112 = 69.6%** | 32 号采纳后 70/112 = 62.5% ⇒ **+8 条 / +7.1 pp** |
| **严格一致率** | **75/112 = 67.0%** | 32 号 67/112 = 59.8% ⇒ **+8 条 / +7.2 pp** |
| 六态（117 台账） | **一致 75 · 有差 25 · 未复刻 13 · 加严 1 · 缺失 0 · 证据不足 3** | 32 号 67/29/15/1/2/3 ⇒ 一致 +8、有差 −4、未复刻 −2、**缺失清零** |
| 未做（原生职责） | **7 条**（A-05/A-07/A-18/A-28/A-29 + E-13/E-15） | 32 号 11 条 ⇒ −4 |
| 部分（有差，扣主侧独有 B-20） | **24 条** | 32 号 28 条 ⇒ −4 |
| **新真缺口（因 CS→JS 新链暴露）** | **① 真缺口 3 条**（每 IP 一次门控 GATE-JS-01 · P2 / 512 KB 发送队列 + Max msg Type1/2 门 QUEUE-JS-01 · P2 / JS 入站帧模型 INGRESS-JS-01 · P3）· **③ 主侧缺陷 2 条**（IPv6 地址静默丢帧 ADDR-JS-01 · P3 / 1 s 重拨 CADENCE-JS-01 · P3）· **运维回退 1 条**（DEPLOY-JS-01 · P1，部署位 dll 无 `JoinLinkLoopAsync`/`ForwardHardwareId`）= **合计 6 条**；另有 **2 条文档失真**（DOC-01 随盘 ini 仍写「never dials / 上报不外传」、DOC-02「NOT a fixed 2 s」，见 §6.2） | 32 号「多赛季 0 条新真缺口」的结论**在多赛季维度仍成立**；本轮 6 条全部来自**新写的代码**，不是来自新的赛季对照 |
| **多季复扫（五季 + OpenMU）** | **0 条新①真缺口**；老季 15 族无一族翻案为「原生也有」（F-19 由 0 命中 `sendto/WSASendTo` 新硬证据钉死）；**新翻案 1 条**：S9.5/S12 的 `wsJoinServerCli` **全季零实例化** ⇒ 32 号 §5.2「S9.5 是真实先例」不成立（只是**类形状**先例） | 见 §五 |
| **F-18 CS→JS 拨号判到哪一类** | 「共有·主侧部分」，但**理由换了**：不再是「不拨号（P0 有意分歧）」，而是「链已拨，内部形态三处缺（P2/P3）」。**不再进 §7.2 维持不动清单** | 32 号 §5.1 的四分中 F-18 的归类需改判，见 §三 |
| **`::s` 归属（32 号 §八/取证 §3.3 的「两路冲突」）** | **已用地址算术一手解决**：`byte_1400A30FC = 0x1400230E0 + 524316`，即 WM_USER+2/FD_WRITE 分支里 `send(::s, &byte_1400A30FC[..], ::len)` 冲刷的正是 `sub_140001CB0` 发 93 B 的那个 `CConnection` 的发送队列 ⇒ **`::s` ≡ CS→JS 链的 `+0x10` socket**；授权壳是**另一个**实例 `unk_14052B820`（WM_USER 1025 / 自有线程 `sub_140013FB0` / VM 连接器 `sub_140013870`） | 新证据，见 §四.0 |
| **最该动手三条** | ① **GATE-JS-01**（93 B 每会话转发而非每 IP 一次，且转发在 `RegisterHardwareId` 的门之外）② **DEPLOY-01 回退**（部署位 dll 无 `JoinLinkLoopAsync`/`ForwardHardwareId` ⇒ 现网跑的仍是 fail-open 旧链）③ **QUEUE-JS-01**（链路无发送队列 + 持锁同步 `Write`，慢 JS 会卡住客户端会话线程并**永久丢掉**这条 HWID 上报） | 见 §七 |
| **B-23 改判是否随 AUDIT-01/FIN-01 闭合** | **部分闭合**：555/537/754 三支已落（`ClientSession.cs:149/187/117`），但 **715（accept 线程首笔 WSARecv 失败）整支消失** —— 修 354 归错时把 715 一并删掉，没补可区分的首读路径 ⇒ B-23 现值 **有差·P3**（不是「一致」，也不是全闭合） | 一手：`grep -n 715 S21-ConnectServer/src/*.cs` 仅命中 `ClientSession.cs:146` 的注释 |

**一句话**：**协议主干仍无新差异（未重算，32 号 52 SAME 维持）；进度增量全部来自 33 号 + 跨服轮的实现，闭合率 62.5%→69.6%；新写的 CS→JS 链把「P0 有意分歧」换成了「P2 三条真缺口」，并且部署位又变回了旧件。**

---

## §一 117 条六态重钉（与 32 号 §2.1 同构）

> 分母口径不变：117 条中 5 条主侧独有登记（A-30/A-33/A-34/A-35/B-20）不计入 ⇒ 原生职责 **112**。
> **不重算协议主干**：32 号 C2 复判 52 SAME 的条目本轮只核对「代码是否真的动过」，未动的原样保留。

| 域 | 台账 | 原生职责 | 一致 | 有差 | 未复刻 | 加严 | 缺失 | 证据不足 | 闭合率（本轮） | 本轮改判（vs 32 号） |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| A 宿主/启动/配置/日志/关停 | 35 | 31 | **16** | **9** | 9 | 0 | 0 | 1 | **51.6%** | A-10、A-26 → 一致 |
| B accept/槽位/分帧/白名单/限速 | 30 | 29 | **19** | **8** | 2 | 1 | 0 | 0 | **75.9%** | B-23 一致→有差；B-22 缺失→有差；B-29 未复刻→有差 |
| C 0x05/A8/HWID/main.devs | 15 | 15 | **13** | 1 | 0 | 0 | 0 | 1 | **86.7%** | C-09 → 一致 |
| D ServerList/F4/UDP/定时器/热重载 | 20 | 20 | **16** | **3** | 0 | 0 | 0 | 1 | **80.0%** | D-02/D-04/D-11/D-12/D-19 → 一致 |
| E AntiDDos/断连审计/每 IP 并发 | 17 | 17 | **11** | **4** | 2 | 0 | 0 | 0 | **64.7%** | E-05 → 一致；E-12 未复刻→有差 |
| **合计** | **117** | **112** | **75** | **25** | **13** | **1** | **0** | **3** | **69.6%** | — |

**闭合口径明细（原生职责 112）**

| 口径 | 一致 | 有差 | 未复刻 | 加严 | 缺失 | 证据不足 | 闭合（一致+加严+won't-fix） | 闭合率 | 严格一致率 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **32 号（采纳 D-02/D-11 后）** | 67 | 29 | 15 | 1 | 2 | 3 | 70/112 | 62.5% | 59.8% |
| **本轮（34 号）** | **75** | **25** | 13 | 1 | **0** | 3 | **78/112** | **69.6%** | **67.0%** |
| Δ | **+8** | **−4** | −2 | 0 | **−2** | 0 | **+8** | **+7.1 pp** | **+7.2 pp** |

- 闭合 78 = 一致 75 + 加严 1（B-03）+ won't-fix 2（B-17/B-18 原版越界读）。
- 未做 7 = 原生未复刻 5（A-05/A-07/A-18/A-28/A-29）+ 2（E-13/E-15）；缺失已清零。
- 部分 24 = 有差 25 − 主侧独有 B-20。
- 校验：78 + 24 + 7 + 3 = **112** ✓；六态合计 75+25+13+1+0+3 = **117** ✓。
- **B-23 已在本表按「有差」计入**（32 号 §2.1 明文写「67/29 未计 B-23」；本轮把它连同新证据一并钉死：555/537/754 落、715 消失）。
- **A-34/CAP-01 不参与分母**：A-34 是主侧扩展（status.json），STATUS-01 的修复改善的是扩展件自身，不改 112 口径。

---

## §二 逐条改判清单（ID / 原值 / 现值 / 一手证据）

> 「原值」= 32 号 §2.1 采纳后的现值。「33 号声称」= `_功能面对照/33-...md` §一 的落码声明，本轮**逐条回读源码核实**，不采信声明本身。

### 2.1 改变六态的条目（9 条升 / 1 条降 / 3 条换位）

| ID | 原值 | 现值 | 一手证据（原生静态 → 主侧 file:line） |
|---|---|---|---|
| **A-10** ini 取值语义 | 有差·P3 | **一致** | Win32 实测语义复刻：首键胜 `IniDocument.cs:86`（`TryAdd`）· 重复段不可见 `:62-65` · 剥成对引号 `:80-83` · 行内 `;` 留在值内 `:77`（不再全值剥离）· `#` 不作注释（`:52` 只判 `;`）· 十进制默认 + 仅小写 `0x` 十六进制 + 无八进制 + 首非法字符截断 `:105-160` · 空值≠缺键的两种语义各自正确：字符串走 `Get:92`（返回空串）、整数走 `GetInt32:95`（回退默认） ⇒ 与 32 号 §7.4/§8.3 的 API 一手结论逐条同形 |
| **A-26** 日志跨日滚动 | 有差·P3 | **一致** | 原生逐行判日重开（`recovered.c:11315-11344`，32 号 §7.5 坐实）→ `ServerLog.cs:68-81`（每次 `Write` 比 `yyyy-MM-dd`，变化则两个文件各自重开、旧句柄释放、顺序为「先开新、后关旧」，中途失败不回滚破坏现场 `:72-75`）；台架 `SelfTest.RemainingGaps.cs:22-47` `LogRolloverRegression` 用可控时钟跨零点断言两个目录都滚动 |
| **C-09** = HWID-01 | 有差·P2 | **一致** | 原生 `sub_140001920` 内嵌 `sub_140010900` 当场断 → `ClientSession.cs:427` `Dispose()`（354 审计 `:419/:422` 照旧）；台架 `SelfTest.cs` `HardwareIdFailureDisconnects`（33 号 §三 3），突变 M3 已被抓红（33 号 §四） |
| **D-02** MemScript 词法 | 有差·P3 | **一致** | 原生 `sub_14000EE90` 三类 + unknown/终止符回推 → `ServerListEntry.cs:181-230`（number 起于 `* - . 0-9`、续于 `- . * digit`；quote；alpha 续于 `. _ alnum`；unknown 产出空 token 造成六列错位），注释 `:49-65` 与原生逐类对应；`>=0x80` 按 alpha 是**加严**（护未引号中文名），不构成差异；台架 `MemScriptTokenBoundary` |
| **D-04** 重复 server code | 有差·P2 | **一致** | 原生 map insert-unique → `ServerListEntry.cs:87/116-119`（`seenCodes.Add(code)` 失败即 `continue`，且**仍消费满 6 个 token** `:110-114`，首行胜出、F4 06 不再双列）；台架 `DuplicateServerCodeSingleEntry` |
| **D-11** F4 03 空地址 | 有差·P3 | **一致** | 原生 `0x1400047c0.c:124-129` 无地址非空门 → `ClientSession.cs:654-664`（「不发」分支已删，`BuildConnectionInfoPacket:673-688` 恒发 22 B，空地址 = 16 零字节 + 端口）；日志不再误报「longer than 16 bytes」；台架 `ConnectionInfoAddressBoundary` 重写。⚠ 原生 22 B 尾部是未初始化栈，仍 **UNCERTAIN**（§八.4），但「是否发 22 B」这一职责已同形 |
| **D-12** UDP 帧模型 | 有差·P2 | **一致** | 原生 `0x140011670.c`（4096 累积 `:23-30`、`count<3 continue` `:31`、C1/C2 双头 `:37-54`、`n3_1-3>0xFFD` 尺寸门 `:55`、`n3_1>n3` 等待 `:60`、帧循环 `:33/67`、残余 `memcpy` 回搬 `:68-69`）→ `UdpFrameReader.cs:61-156` 逐条对位（同一顺序、同一门值、同一回搬条件）；GS/JS 短帧守卫 `ConnectServerHost.cs:764-768/791-795` 拒绝原生越界读 = 加严；台架 `UdpFrameModel` + `SelfTest.RemainingGaps.cs:158-206`（二次头/4095+1 边界/超大 datagram 冲刷） |
| **D-19** F4 门② `::s≠-1` | 缺失·P1 | **一致** | 原生四门序（JS 心跳 → `::s` → load≤0x400 → SHOW/online，取证 §3.3 行为事实两路一致）→ `ConnectServerHost.cs:151-163`（`VisibleServers` 前置 `IsJoinServerOnline()`，而 `:249-251` 的谓词是 `JoinLinkConnected && 心跳新鲜`，等价于 ①∧②）+ `ClientSession.cs:640-651`（F4 03 同门）；原生历史日志 `dump/LOG/2026-10-01.txt:2` 证明拨号链真实存在；`::s` 归属本轮由地址算术钉死（§四.0）⇒ 门②不再是「恒真」。F4 06 断链时 count=0 仍发 7 B 帧、无伴随帧（`ClientSession.cs:597-628`），与取证 §3.3「count=0」同形 |
| **E-05** = HWID-01 | 有差·P2 | **一致** | 与 C-09 同一条证据（五个违规写入点 301/333/353/368/354 现均关门）：`ClientSession.cs:126-127/157-158/227-229/274-276/290-292/419-427` |
| **B-23** WSARecv 失败 | 一致（32 号建议改判） | **有差·P3**（**只闭合 3/4**） | 已落：稳态 IO 失败 → `(CSocketManager::OnRecv,555)` `ClientSession.cs:147-149`；尺寸门 → `(...,537)` `:185-187`；clean FIN → `ServerWorkerThread,754` `:110-118`。**未落**：原生 accept 线程首笔 `WSARecv` 失败 = **715**（`0x140010DD0:107-117`），主侧首读与稳态读走同一个 `ReadAsync` catch，715 整支消失（全仓 `grep -n 715` 仅 `ClientSession.cs:146` 注释一行）⇒ 32 号 §5.4 第 9 条的改判**落实了一半**，AUDIT-01/FIN-01 顺带把原本「归错的 715」删干净而没有补可区分支 |
| **B-22** DataSend 门+审计 | 缺失·P2 | **有差·P3** | 已落：出站 0x800 门 + `Max msg size (Type: 1, Index, Size)` `ClientSession.cs:690-699`；F4 06 >510 条构造期拒发 `:564-573/605-614`；WSASend 失败 → `(CSocketManager::DataSend,480)` `:718-731`；突变 M8 已被抓红。**未落**：原生 Type2/450 属其**待发队列**（积压 >4096 断线），主侧逐写 await、无队列 ⇒ 该支结构上不可达，代码自陈 `:720-723` |
| **B-29** 内部 `[Connection]` 工具族 | 未复刻·P2 | **有差·P3** | 原生 5 件套 `0x140002F70/2FB0/3160/32F0/34B0`（connect+WSAAsyncSelect、双 512 KB 收/发缓冲、临界区、帧循环分发、队列冲刷）→ 主侧 `ConnectServerHost.JoinLink.cs` 68 行 TcpClient 循环：connect/重连/单条发送有，**缓冲队列、临界区纪律、入站帧模型、Max msg 门无** ⇒ 职责已承载、形态明确不等价（详见 §四） |
| **E-12** 93 B `C1 5D 50` | 未复刻·P3 | **有差·P2** | 帧本体逐字节同形（§四.1），但**发送门控与原生相反** ⇒ 见 §四.6 GAP-JS-01 |

**A-14 六态不动（仍「有差」），但级与性质变了**：`有差·P0（能力缺·有意分歧）` → **`有差·P2（链内部形态三处缺）`**。键的真实用途已兑现（`ConnectServerOptions.cs:251-252` 两键**有消费者**：`JoinLink.cs:20` `ConnectAsync(Options.JoinServerAddress, Options.JoinServerPort)`），不再是「读入即弃」。

### 2.2 六态不变、但「已闭合」性质需要登记的条目（28 号/32 号增量项，逐条回读核实）

| ID | 32 号状态 | 本轮核实 | 一手证据 |
|---|---|---|---|
| ACC-01 | OPEN·P1 | **CLOSED** | `ConnectServerHost.cs:393-416`（吞全部非取消异常 + Warn 含 `SocketErrorCode` + 200 ms 退避 + continue）；`:429-439` `Admit` 异常不外逸；`:294-300` accept 任务兜底；钩子 `SimulatedAcceptFailures:381-385`；台架 `AcceptSurvivesSocketFailure`（突变 M5 抓红） |
| HOST-01 | OPEN·P2 | **CLOSED** | 构造器不再建 `UdpClient`；`:821-870` `EnsureUdpClientAsync` 失败仅 Warn + 5 s 重试，`:710-714` 循环内取用；端口 clamp `ConnectServerOptions.cs:246-247`（TCP/UDP 双双 `[1,65535]`）；台架 `UdpBindFailureKeepsTcp` |
| SHUT-01 / ACC-02 | OPEN·P2/P3 | **CLOSED** | `ConnectServerHost.cs:1167-1181` `_sessions.ToArray()` 快照 + 逐个 `TryDispose`；`:1183-1193` `Task.WaitAll(3000)` 有界收口；ACC-02 双保险 `:501-521`（锁内复检 `_disposeStarted`/token）+ `:513` `Task.Run(..., CancellationToken.None)`；台架 `GracefulStopWithLiveSessions` + `AdmissionCancellationRegression`（`SelfTest.RemainingGaps.cs:115-131`） |
| INI-01 | OPEN·P3 | **CLOSED** | 见 A-10 行；`:105-160` 整数语义整段重写并写明「Windows P/Invoke 实测口径、Wine 的 base-0 不再引用」 |
| CAP-01 | OPEN·P3 | **CLOSED（取「删键」方案）** | 代码/ini 双清：`ConnectServerOptions.cs:121-125` 只剩墓碑注释、`ConnectServer.ini:115` 同；全仓 `grep CaptureOnly` 仅剩 3 处注释/说明 + `IntegrationSelfTest.cs:66` 注入旧键以断言「被忽略」。⚠ 连带：**A-23 主侧扩展键面少一键**，六态不变 |
| U-01 | OPEN·P3 | **CLOSED** | `UdpFrameReader.cs:94-97`（`count<3` 静默 = 原生 `0x140011670.c:31 continue`）；`:120-132` 头错与尺寸错分成两条互不复用的行；`:73-89` 超大 datagram 走 `recvfrom ... 10040` 冲刷而非「截断前缀当心跳」；`ConnectServerHost.cs:743-747` 两个回调各自具名；台架 `UdpShortFrameLogging` |
| LOG-01 | OPEN·P3 | **CLOSED** | `ConnectServerHost.cs:536-571` `LogRejected`：同 IP 10 s 窗口 1 条 Warn，重复只计数、跨窗附「N 条已抑制」；台架 `RejectLogAggregated`。⚠ **本刀没有覆盖新写的拨号失败日志**（`JoinLink.cs:34` 仍每 1 s 一条 Warn），见 §四.4 |
| DISP-01 | OPEN·P3 | **CLOSED** | `ClientSession.cs:208-213` 帧循环每轮 `IsDisposed` 短路；五处违规支均 `Dispose(); return false;`（`:229/252/276/292`） |
| DISP-02 | OPEN·P3 | **CLOSED** | `:38` `_disposeFlag` int + `:743-768` `TryDispose()` 用 `Interlocked.Exchange`，赢家才 `OnClientDisconnected`；台架 `ConcurrentDisposeRegression`（64 路并发断言 `winners == 1`，`SelfTest.RemainingGaps.cs:49-70`） |
| AUDIT-01 | OPEN·P3 | **CLOSED 3/4** | 见 B-23 行（555/537/754 落，**715 消失**） |
| FIN-01 | OPEN·P3 | **CLOSED** | `ClientSession.cs:110-118` |
| CNT-01 / CNT-02 | OPEN·P3 | **CLOSED** | `ConnectServerHost.cs:597-635`：`TryAdmitIp`/`ReleaseIpSlot` 全部在**单临界区** `_ipCountsLock` 内先判后写；`current<=1` 即 `Remove` 节点（原生 `::Block` 语义），无盲写 `current-1`、无条件 `TryRemove` 已消失；台架 `IpCountsStayExact`（40 路抢 5）+ `AdmissionRollbackRegression` |
| RELOAD-01 | OPEN·P3 | **CLOSED** | `:316-342` `Supervise(name, token, loop)` 统一托管，非取消异常 → Warn + 1 s 重启；六个后台循环全部走它（`:276-282`）；台架 `BackgroundRestartRegression` |
| START-01 | OPEN·P3 | **CLOSED** | `Program.cs:47-68` ini 配载 + `new ServerLog` 已移进 try；`:70-99` 失败走**新建日志句柄**、建不出则 stderr 兜底、`exitCode = 1`；`:100-112` finally 收 stopMonitor |
| STATUS-01 / A-34 | OPEN·P3 | **CLOSED** | `:995-1014` `MarkStatusDirty` + 500 ms `StatusWriterAsync`（脏则立即重写，否则 2 s 节流）；`:1017-1058` 字段面扩到 `running/pid/udpListening/visibleServerCodes/joinServerOnline/joinServerLoad/liveSessions/updatedAt/stoppedAt`，写临时文件 + `File.Move` 原子替换；心跳/重载/上下线/停机四处置脏（`:778/801/920/929/982/1013/1127`）；台架 `StatusLivenessRegression` |
| N-05 | OPEN·P3 | **CLOSED** | `ClientSession.cs:245-249` 按头型取 `_decoder.PrefixHeadByte(2)`（C1）/`(3)`（C2）；`:123/229/274/290` 其余日志同口径；decoder `PrefixHeadByte`/`LastRejectedHead` 已按头型分派（`Common/Protocol/src/MuPacketStreamDecoder.cs:123/229`） |
| N-09 | OPEN·P3 | **CLOSED** | `ConnectServerHost.cs:964-977` 只有 `TryDispose()` 赢家才打 `(ConnectServerTimeoutProc,84)`；台架 `SelfTest.cs:1558-1566`（同一次 sweep 两次调用断言 84 唯一） |
| GATE-01（含 N-06） | OPEN·P3 | **CLOSED** | `ClientSession.cs:215-262` 头型/尺寸/head-sub 三道门全部在**前缀**上判定（`HasClientFacePrefix`/`TryPeekClientFrameSize`/`TryPeekClientFrameCommand`）；`:220-231` 注释即原生门序理由；decoder 新增 4 个探针 API（+91 行，`git diff --stat` 一手）；台架 `WhitelistGateBeforeFullFrame`（突变 M7 抓红） |
| D-13 幽灵 offline | OPEN·P3 | **部分 CLOSED** | 热重载按新表裁剪两张在线表 `ConnectServerHost.cs:200-219` ⇒ N-03 的「删服后补打幽灵 offline」闭合；但原生 `sub_1400159A0` 的「重载清 +54 ⇒ 下一心跳**复燃**再打一次 online」主侧仍无（`:191-198` 注释自陈保留心跳）⇒ **D-13 六态仍为有差·P3** |
| X-01 | OPEN·P3 | **CLOSED（取「追原生」方案）** | `ClientSession.cs:340-341`（`dispatcherSub = frame.Raw[3]`）+ `:352-357`（非 C1 的 `01` → 只打原生死分支 `[0xF3]` 行）+ `:370-375`（非 C1 的 `F4` → 只打 `[0xF4]` 行）⇒ C2 封装的 `01 FF`/`F4 03`/`F4 06` 不再动作；台架 `C2WrappedRequestsStaySilent`（突变 M12 抓红）。⚠ 原生活体仍未做（§八.10） |
| C-13 | OPEN·P2 部署 | **CLOSED（主侧半边）** | `ConnectServerOptions.cs:191-231` 取前三段 + `VersionHasExtraSegments`，`:213-219` 非数值段仍判不可用；`ConnectServerHost.cs:350-372` `LogVersionGate` 把「关」与「用前三段」都打成显式 Info/Warn ⇒ 「四段静默关整门」消失；台架 `VersionPrefixParsing`。**空/四段在原生侧的行为仍 UNCERTAIN**（§八.5），C-13 六态保持有差·P2（有意/部署约束） |
| DEPLOY-01 | CLOSED（33 号 §一#2） | **⚠ 回退为 OPEN** | 见 §二.3 |

### 2.3 本轮新发现的独立缺陷（不在 117 与 28/32/33 号任何账上）

| ID | 级 | 一手证据 | 可观察后果 |
|---|---|---|---|
| **DEPLOY-JS-01**（= DEPLOY-01 **回退**） | P1 运维 | 部署位 `S21\RewrittenServers\ConnectServer\ConnectServer.Rewrite.dll` = **192,000 B / 17:31**，源码产物 `src/bin/Release/net8.0/win-x64/` = **196,608 B / 20:27**；`grep -ao` 扫描：部署 dll 含 `Supervise`/`UdpFrameReader`/`TryPeekClientFrameSize`（= 33 号轮）但**不含 `JoinLinkLoopAsync`/`ForwardHardwareId`**，构建产物两者皆含；`ConnectServerHost.cs` 20:27 改、`JoinLink.cs` 19:59 新建，**均晚于 17:31 部署** | 现网跑的仍是「不拨号 ⇒ 门②恒真 ⇒ 列表 fail-open」的旧件；33 号 §一#2「已用 Release 产物覆盖（dll 180,736 B）」的尺寸与本轮实测不符（已再次漂移） |
| **GATE-JS-01** | **P2** | `ConnectServerHost.cs:1072-1078`：`RegisterHardwareId(...)` 与 `ForwardHardwareId(session)` 是**并列两句**，转发不在登记门内；`AntiDdosGuard.cs:262-264` 的门是 `record.Type==0 && record.HardwareId.Length==0`。原生 `0x140001cb0.c:134` `if (v8 != v6 && !*(_DWORD*)(v8+128) && !*(_QWORD*)(v8+104))` —— 写 HWID（`:136-147`）**和发 93 B（`:162`）在同一道门内**（`+104` = 节点 std::string 的长度、`+128` = enabledType，与主侧 `HardwareId.Length==0`/`Type==0` 一一对应） | ① 同一 IP 的 N 个客户端（NAT/单机多开）⇒ 主侧发 N 条 93 B，原生只发 1 条；② 第二个客户端带**不同 HWID** 时主侧仍把它发给 JS，而 JS 会当服务端块存储（`JoinServerHost.cs:691/724`）⇒ **原生从不上报的 HWID 进入了我方 JS 的 HWID 记录面**；③ 重连会话再次握手 ⇒ 再发。台架对此**零覆盖**（`grep 93 S21-ConnectServer/src/SelfTest.cs` 无 93 B 内容断言） |
| **QUEUE-JS-01** | **P2** | 原生 `0x1400032f0.c:14-45`：待发积压 >0 时**先入队**（保序）、`send` 部分完成后余部落队、`backlog+n > 0x80000` 打 `Max msg size (Type: 1/2)` 并 `closesocket`；`0x1400034b0.c` 由 FD_WRITE 冲刷。主侧 `JoinLink.cs:56-66`：`lock(_joinLinkSync)` 内 `_joinLink.GetStream().Write(packet)` **同步阻塞写、无队列、失败即丢这一帧**；`JoinLink.cs:17` `SendTimeout = 1000` | 慢/挂住的 JS ⇒ 客户端会话线程被 hold 最长 1 s（原生从不阻塞 worker），超时后该 HWID 上报**永久丢失**（原生入队重投）；连续失败还会把链路踢掉 ⇒ 列表门连带关闭 |
| **INGRESS-JS-01** | **P3** | 原生 `0x140003160.c`：`:13-17` 512 KB 累积 · `:18` `n3_1>=3` 才切帧 · `:22-59` 帧循环 · `:25-39` C1/C2 双头 · `:27-30` 头错 `Protocol header error` → `:69-75` **closesocket** · `:40-50` 尺寸门 `n3<3` → `:69-75` **关链** · `:51-52` `n3>n3_1` 等待 · `:53` 分发回调 `*(a1+1048608)` · `:60-61` 残余回搬 · `:65-68` recv 失败 → `:69-75` **关链** → `JoinLink.cs:29-30` 只有 `while (ReadAsync(...) != 0) { }` | 主侧对 JS 的字节**既不切帧也不校验**：JS 若因实现漂移在链上吐垃圾，主侧链路照旧「已连」，列表门照旧开；原生同一情况会断链 ⇒ 门立刻关（取证 §3.4：链路一断下一个 F4 06 立即 count=0）。⇒ **主侧比原生更宽**（门在原生会关的场景下不关） |
| **ADDR-JS-01** | **P3** | `JoinLink.cs:52-53`：`if (address.Length > 15) return;` —— **整条上报静默丢弃、零日志**。原生 `0x140001cb0.c:148` `v26 = *(_OWORD *)v4` 是**固定取 16 字节**（无长度判、无丢弃；IPv4 点分十进制最长 15 + NUL 恰好满窗） | 仅 IPv6 客户端可达（`Address.ToString()` 最长 45 字符）：主侧不发、原生发（截到 16 B、可能不带 NUL）。属「原生有截断语义 / 主侧有丢弃语义」的形态差，无日志 ⇒ 排障不可见 |
| **CADENCE-JS-01** | **P3** | 主侧 `JoinLink.cs:43` `Task.Delay(1000)` 硬编码、无退避、无上限。原生历史日志 `dump/LOG/2026-10-01.txt` 32 条 `[Connection] connect() failed with error: 10061`，分 9 个突发，**突发内间隔严格 2 s**（如 `:6-9` 11:21:59/22:01/22:03/22:05） | 主侧拨号频率 = 原生 2 倍；且 `ConnectServer.ini:34-41` 的注释现在**与代码相反**（见 §六 DOC-01） |

---

## §三 32 族能力面复核（只写有状态变化或有新证据的族）

> 过程稿：`connect/cs-audit32/B-multiseason.md` §4（F-01..F-32 逐族判定 + 32 号 §5.1 四分）。本轮**不重扫未变的 27 族**，
> 只动下面 6 族；结论：四分中的「老季独有 15 / 共有已闭合 12 / 原生独有 1」三个桶**数字不变**，「主侧部分 4」桶内容需改判。

| 族 | 32 号判定 | 本轮判定 | 新证据 |
|---|---|---|---|
| **F-18 CS→JS 拨号** | 共有·主侧部分（= A-14，**P0 有意分歧**，§7.2 维持不动） | 共有·主侧部分，**降级为 P2 真缺口簇（3 条）**；**移出「维持不动」清单** | 链已落码（`JoinLink.cs` 全文 68 行）⇒ 「主侧无」不再成立；残留 = GATE-JS-01 / QUEUE-JS-01 / INGRESS-JS-01（§二.3），全部是「原生有 + 主侧无」的 ① 类 |
| F-17 JS 心跳/就绪门 | 共有已闭合 | **仍闭合，但证据强度上升** | 32 号只核对了 ①③ 两门；本轮 ② 门落码（`ConnectServerHost.cs:151-163/249-251`）且 `::s` 归属由地址算术钉死（§四.0）⇒ 四门齐 |
| F-19 CS→GS 出站/频道广播 | **老季独有（S16）** | **老季独有，新硬证据** | 全库 4,643 函数扫 `sendto`/`WSASendTo`/`send(`：**`send(` 仅 4 个函数**（`0x1400032f0`/`0x1400034b0`/`0x140003e20` = JS+授权两条 CConnection，`0x140010740`/`0x140010a50` = 客户端 WSASend），**`sendto`/`WSASendTo` 0 命中** ⇒ S21 原生 CS **零 UDP egress、零 GS 出站**（检索词台账见 §五.2） |
| F-24 日志滚动/双槽 | 共有·主侧部分（A-26/A-27） | **主侧部分→仅 A-27 残留**（A-26 已闭合） | `ServerLog.cs:68-81` 滚动 + 台架；盘上旁证：原生在 `dump/` 下同时创建了 `LOG/`、`BANNED_IP/`（`BANNED_IP/2026-10-01.txt` 存在且 0 字节）⇒ **原生第二个日志槽是启动即开，不是 GUI 触发才建**；主侧 `LOG/`+`PACKET_LOG/` 同为启动即开两个日期文件（`ServerLog.cs:46-52`），**双槽形状一致、内容映射不同** ⇒ A-27 维持有差·P3，但 32 号 §7.6「槽 1 由 GUI Save IPS 写」的**惰性建文件**暗示需修正 |
| F-25 minidump | 共有·主侧部分（A-07，32 号已翻案掉「老季独有」） | **不变**（A-07 仍 未复刻·有意） | 本轮无新代码触及 |
| F-32 授权壳 | 原生独有（N-10，刻意不复刻） | **原生独有，且本轮新增一条支撑**：授权链是**独立 CConnection 实例** `unk_14052B820`，有自己的工作线程与 VM 连接器，与 JS 链完全分开 | `0x140003e20` WM_USER 1025 → `sub_140013DC0(&unk_14052B820,…)`；timer `'g'` 内第二段 `sub_140013E50(&unk_14052B820)`（`0x140013e50.c`：28.5 s 心跳 + 1388 ms 重连 + `CreateThread(sub_140013FB0)`）；`sub_140013870` 是 Themida 桩（整函数是 `__readeflags`/`InterlockedExchange64` 垃圾 + 尾跳 `.themida`） |

**32 号 §5.1 四分是否需要改？** —— 需要，但只动一格：**F-18 从「主侧部分（P0 有意分歧）」改为「主侧部分（P2 三条 ① 真缺口）」**，
「老季独有 15 / 共有已闭合 12 / 原生独有 1」三桶**不变**；「主侧部分」桶仍 4 族（F-18/F-24/F-25/F-30），只是 F-24 少一半（A-26 已闭合）。

---

## §四 CS→JS 新链的多赛季对拍（逐点表）

### 4.0 前置：`::s` 归属（本轮一手解决，推翻「两路冲突未决」）

`ConnectServer_协议面取证_2026-09-28.md:92-99` 与 §12.9 记「`::s` 属哪条链两路相反（JS vs 授权）」并维持未决；
XSV-06 直接按「JS 链」实装。**本轮用地址算术确认 XSV-06 的前提成立**：

- `sub_140001CB0`（93 B HWID 组装）唯一的发送出口是 `sub_1400032F0(&off_1400230E0, &n24001, 93)`（`0x140001cb0.c:162`）。
- `sub_1400032F0` 操作的 socket 是 `*(_QWORD*)(a1+16)`，发送队列是 `a1+524316`。
- `sub_140003E20` 的 WM_USER+2（`1026`）`lParam==2`（FD_WRITE）分支执行 `send(::s, &byte_1400A30FC[v7], ::len)`。
- **`0x1400230E0 + 524316 = 0x1400A30FC`**（精确相等，本轮 `python` 复算）⇒ FD_WRITE 冲刷的发送队列与 `sub_1400032F0` 写入的队列是**同一块内存**；
  而 timer `'g'` 的判据正是 `if (::s == -1) sub_14000E690(...)`（`0x140003e20.c` case 'g'）。
  ⇒ **`::s` ≡ `off_1400230E0` 这个 CConnection 的 `+0x10` socket ≡ 承载 93 B HWID 的那条链**，即 F4 门② 与 HWID 上报是同一条链。
- 授权壳是**另一个实例**：`unk_14052B820`（`0x14052B820+524316 = 0x1405AB83C`，与 `byte_1400A30FC` 不同块），
  走 WM_USER 1025 + 自有线程 `sub_140013FB0` + VM 连接器 `sub_140013870`。
- ⚠ 残留不确定：`sub_140002FB0`（connect）是**两条链共用**的类方法，且两个调用者（`sub_14000E690`、`sub_140013870`）都在 VM 里；
  `word_14062B9A0`（timer 'g' 传给拨号器的端口）在全库**只有 1 处读、0 处写**（本轮扫 4,643 函数）⇒
  **`dump/LOG` 里那 32 条 10061 无法静态归到具体哪条链**。本节其余「原生侧」结论按 JS 链给出，此点标 UNCERTAIN。

### 4.1 逐点对拍表

| # | 点 | 主侧现值（`JoinLink.cs`） | 原生静态证据 | 老季先例 | 判定 | 级 |
|---|---|---|---|---|---|---|
| 1 | 帧头/总长 | `packet[0]=0xC1, [1]=93, [2]=0x50`（`:51`） | `0x140001cb0.c:150` `n24001=24001`（LE ⇒ `C1 5D`）+ `:152` `n80=80`（`0x50`）+ `:162` 发 93 B ⇒ `C1 5D 50`，len 字节 0x5D=93 | S9.5/S12 无对应帧（39 字符 HWID 体系，`winutil.cpp:317`）；S13/MuEmu 无 HWID 面 | **一致** | — |
| 2 | IP 字段偏移/宽度 | `address.CopyTo(packet, 3)`，槽 `[3..18]`（16 B），零填充 | `:151` `v39 = v26 = *(_OWORD*)v4`（v4 = 槽内 IP 串）⇒ `[3..18]` 定长 16 B | — | **一致** | — |
| 3 | HWID 字段偏移/宽度 | `GetBytes(Hwid, packet.AsSpan(19,74))`（`:55`）⇒ `[19..92]` 74 B | `:153-161` `v40..v43` 依次取 `a3[0..3]`（各 16 B）与 `*(a3+58)`（16 B），落在 `[19..76]`+`[77..92]` ⇒ **净 HWID 窗恰为 `[19..92]` = 74 B**（`v31` 覆写 `v30` 的 `[77..82]` 段，是原生自己的重叠写法，结果窗宽不变） | — | **一致**（33 号/XSV-28 的尺寸口径复核通过：IP@3、HWID@19、总 93） | — |
| 4 | **发送门控** | 无条件转发（`ConnectServerHost.cs:1076`），与登记门平行 | `0x140001cb0.c:134` 记录存在 && `+128`(type)==0 && `+104`(HWID 长度)==0 ⇒ 写 + 发 93 B 全在门内（`:136-162`） | 无先季 | **① 真缺口**（GATE-JS-01） | **P2** |
| 5 | 触发时机 | HWID 校验成功后同步触发（`ClientSession.cs:408-413`） | `sub_140004E80`（HWID 处理）→ `sub_140001CB0` ⇒ 同「校验成功即上报」 | — | **一致** | — |
| 6 | 发送队列 | 无；`Write` 同步、持锁、`SendTimeout=1000`，失败即丢帧（`:56-66`） | `sub_1400032F0.c:12-33`：积压 >0 先入队（保序）；直发不满则余量入队；`backlog+n>0x80000` → `Max msg size (Type:1/2)` + `closesocket`；`sub_1400034B0` 由 FD_WRITE 冲刷 | S9.5 `wsJoinServerCli.h:26` `m_SendBuf[819200]` + `DataSend`/`FDWRITE_MsgDataSend` **同形**（且缓冲更大） | **① 真缺口**（QUEUE-JS-01）；副作用 = 会话线程被 hold ≤1 s | **P2** |
| 7 | 入站帧模型 | **只排空不解析**：`while (ReadAsync(buffer) != 0) { }`（`:29-30`，注释「drain so its send queue cannot stall; heartbeat remains the load authority」） | `sub_140003160.c`：512 KB 累积 → C1/C2 双头切帧 → `n3<3` → `Protocol size error` + **关链** → 头非 C1/C2 → `Protocol header error` + **关链** → `n3>n3_1` 等待 → 分发回调 `*(a1+1048608)` → 残余回搬；`recv` 失败 → 关链 | S9.5 `wsJoinServerCli.cpp:220-291` **算法逐行同形**（800 KB 窗、accumulate、帧循环、`lOfs>0` 回搬），但**无 `[3,0x1000]` 尺寸门、无头校验** ⇒ S21 原生更严 | **① 真缺口**（INGRESS-JS-01）。⚠ 回调目标不可恢复（`off_1400230E0+1048608` 是 .data 里的函数指针，`sub_140002E60` 构造器不写它、两个拨号器在 VM 内）⇒ **JS→CS 入站帧到底改什么原生状态 = UNCERTAIN**，不能断言「丢了也没事」；只能说**客户端可见面**（F4 06/03）不受影响，因为 `sub_1400032F0` 的唯一业务调用者是 HWID，入站不参与列表构造 | — |
| 8 | 重连节奏 | 硬编码 1 s，无限、无退避（`:43`） | timer `'g'` 每次 tick 判 `::s==-1` 才拨；**原生历史日志 32 条 10061，突发内严格 2 s**（`dump/LOG/2026-10-01.txt:6-9/11-13/17-20`）；16 号/取证 §3.4 记「恢复 4~7 s」 | S9.5/S12 该链零实例化；S13 整链删除 | **③ 主侧差**（频率 2×；恢复更慢是好事，更频是坏处）。`ini:29` 现写「NOT a fixed 2 s」**与盘上原生日志直接冲突** | **P3** |
| 9 | 拨号失败日志 | `Log.Warn("[Connection] JoinServer TCP unavailable: {异常类名}")` 每次重试一条（`:34`） | 原生 `[Connection] connect() failed with error: %d`（Winsock 码）+ `[Connection] WSAAsyncSelect() failed with error: %d`；`0x140002fb0.c:22-23` 伪码读作「10060/10061 → 跳过日志直接 closesocket」，**但原生历史日志里 10061 出现 32 次** ⇒ 该静态读法不可信（VM 产物），以盘上产物为准：**原生确实记 10061，且逐次记** | S9.5 `wsJoinServerCli.cpp` 零日志 | **一致（按口径）** —— 措辞与码值呈现不作差异；原生同样是「每次失败一条」，故 LOG-01 那套聚合**不该**顺带套到本路径也不构成加严。真正的问题是 #8 的频率把它放大 2× | — |
| 10 | `::s == -1` 的门效应语义 | `IsJoinServerOnline()` = `JoinLinkConnected && UDP 心跳 ≤10 s`，同时作用 F4 06（`Host.cs:151-163` ⇒ 空列表，`ClientSession.cs:602-618` 仍发 7 B 帧、无伴随帧）与 F4 03（`:640-651` ⇒ 完全无回帧，只在 PACKET_LOG 记 withheld） | 取证 §3.3 行为事实（两路一致）：**F4 06 count=0、F4 03 全静默、无日志**；判序 ①心跳→②`::s`→③load→④SHOW/online；`取证:387` 链路一断**下一个 F4 06 立即 count=0** | S13 用 UDP 0x02 心跳 + `queue>100` 阈值（M-17）；S9.5/S12 无 TCP 门 | **一致**。主侧把 ①② 合成一个谓词，合取语义与原生逐项合取**等价**；`LogJoinServerBusy`（`Host.cs:1086-1098`）的早退顺序也对齐了「②先于③，故断链时不打 busy」的原生次序 | — |
| 11 | 长地址处理 | `if (address.Length > 15) return;` 静默丢整帧（`:53`） | `0x140001cb0.c:148` `*(_OWORD*)v4` 定长 16 B 拷贝，无长度判、无丢弃 | — | **③ 主侧差**（ADDR-JS-01，仅 IPv6 可达；主侧「丢」vs 原生「截」） | **P3** |
| 12 | 断链后的语义 | `finally` 置 0 + 重连（`:35-42`）；写失败额外 `Dispose` + 置 0（`:62-64`） | 关链点 = connect 失败 / WSAAsyncSelect 失败 / recv 失败 / 头错 / 尺寸错 / send 失败 / Max msg size ⇒ **7 个**（`0x140002fb0.c:29-35,41-42`；`0x140003160.c:27-30,40-50,65-68` 三支均汇入 `:69-75`；`0x1400032f0.c:26-31,45-52`；`0x1400034b0.c:31-38`） | — | **主侧只覆盖 3 个**（连接失败/读写异常/主动写失败）⇒ 归入 #6/#7 两条，不另计 | — |
| 13 | 链路对象语义（`MaxIpConnection*4` backlog 类比、双缓冲尺寸） | 4 KB 排空窗（`:29`） | 双 512 KB（`0x140002fb0.c:44-47` `memset(a1+24,0,0x80000)` × 2） | S9.5 = 2×800 KB | **形态差，不作缺陷**（缓冲尺寸按口径不是差异依据；主侧不解析 ⇒ 尺寸无意义） | — |
| 14 | 与 JS 侧的方向分叉 | CS 发 `C1 5D 50`，IP 字段填的是**客户端 IP** | 原生同样填客户端 IP 串（`0x140001cb0.c:45` 取槽内 IP） | — | **一致**。但我方 JS 把入站 0x50 一律当**服务端信息块**存储/回放（`JoinServerHost.cs:691/715/732`，注释自陈「native writes the 93-byte blob exclusively from 0x50」）⇒ 若 GATE-JS-01 多发，**JS 会收到原生不会给的客户端 HWID 记录**；JS 侧的分叉是靠「原生也只有 0x50 这一个写者」成立的，不是靠区分 CS/GS 来源成立的 ⇒ 32 号 §7.1「落码前必须先做 JS 侧方向分叉」这一前置条件**没有以「区分来源」的形式做，而是以「复刻原生 0x50 单写者语义」的形式满足**。可接受，但前提#4 的门控必须补 | P2（并入 GATE-JS-01） |

### 4.2 忠实度小结

**93 B 帧本体 = 逐字节忠实**（点 1/2/3/5/10 全一致，含 F4 门的合取语义与断链即时性）。
**链路其余部分 = 一个「只有发送、没有队列、没有入站、没有门控」的最小实现**：3 条 ① 真缺口（P2/P2/P3）+ 2 条 ③（P3/P3）+ 1 条运维回退。
老季（S9.5/S12）的 `wsJoinServerCli` 恰好**带着主侧缺的两件**（800 KB 双缓冲队列 + FD_WRITE 冲刷 + 入站帧循环）——
即：**主侧新写的这条链，比 S9.5 的反而是裸的**；这不是跨季差异，是本轮实现自身的完成度问题，且 S9.5 提供了现成的形状参照。

---

## §五 多季语料复扫

### 5.1 本轮实际扫了什么

| 季 / 语料 | 位置 | 规模 | 本轮动作 |
|---|---|---|---|
| **S21 原生** | `ida_pseudo/ConnectServer_pseudo/shard_000..009.json` | **4,643 函数**（`python` 计数复算，与 32 号一致） | ① 调用图反查 `sub_1400032F0/2FB0/3160/34B0/E690` 的全部静态调用者；② 全库 egress 扫描（`sendto`/`WSASendTo`/`send(`/`WSASend(`）；③ 老季 15 族的**概念串扫**（§5.2）；④ `word_14062B9A0` 的 xref 唯一性 |
| **S21 原生单函数** | `.ida-mcp/_cs/0x1400*.c` | 35 文件（+10 个 `.txt/.json` 过程件） | 精读 `0x140002fb0/3160/32f0/34b0/1cb0/e690(=MISS)/11670/16510` |
| **原生盘上产物（一手）** | `dump/LOG/2026-10-01.txt`（2,084 B / 37 行）· `dump/CS_LOG/`·`dump/DEV_LOG/`·`dump/BANNED_IP/`（三者均 0 字节但**目录+日期文件存在**） | — | **本轮新增的一手证据源**：2 s 拨号节拍、`[SocketManager] Server started at port [...]` 原生行格式、双日志槽启动即建 |
| **我方 S20** | `S20-ConnectServer/src`（冻结快照） | 生产 7 文件 **966 行**（本轮 `wc -l` 复算：`ClientSession 267 / ConnectServerHost 251 / Options 56 / IniDocument 56 / Program 132 / ServerListEntry 148 / ServerLog 56`；连台架 9 文件共 1,360 行） | **不重扫**（32 号 §5.3 已做方法级对拍，本轮 S20 代码零改动） |
| **S9.5** | `E:\IGCN S21\IGCN-S9.5-完整版\zSources\ConnectServer\` | 40 个 `.cpp/.h` | 精读 `wsJoinServerCli.h` 全文 + `wsJoinServerCli.cpp:220-291`（DataRecv）；全目录 grep `wsJoinServerCli`、`0x5D/HWID` |
| **S12** | `E:\IGCN S21\Sources S12\ConnectServer\ConnectServer\` | 同名一套 C++ | 全目录 grep `wsJoinServerCli` 实例化 |
| **S16 Legend** | `E:\IGCN S21\参考-S16-Legend\ConnectServer\`（13 文件）+ `Server_Link/` | — | `Main.cpp` grep `joinserver/ServerLink/Connect(` ⇒ **0 命中**；`Server_Link/` 实为 GS 侧内容（ArkaWar/CastleSiege/GuildMgr），非 CS 出站 |
| **OpenMU** | `E:\IGCN S21\参考-OpenMU\src\ConnectServer\` | 存在（本轮仅确认可达，未逐文件读） | 32 号未把 OpenMU 计入 5 参考季；本轮亦未纳入判定（标 **未覆盖**，见 §八.11） |
| **上一轮过程稿** | `connect/cs-multiseason/{MuEmu-CS,S13-S9.5,S16-S12}.md` · `connect/cs-audit32/B-multiseason.md` §4 | — | **先读后扫**：32 族的逐族判定未重做，只复核 §三 的 6 族 |

**先读旧稿再决定重扫范围**：`cs-audit32/B-multiseason.md` 的 32 族表证据链完整、判定与我本轮的独立抽查（F-19/F-24/F-32/F-17）**一致**，
因此本轮**不做 1,060 函数逐函数重扫**，只做「新增代码是否暴露新缺口」+「老季独有 15 族有没有第二例 minidump 式翻案」两件事。

### 5.2 grep 检索词台账（确证「老季无 / 原生也无」的都给词）

| 目的 | 语料 | 检索词 | 结果 |
|---|---|---|---|
| 原生 CS 是否有 UDP egress（F-19） | 全 10 shard | `sendto` / `WSASendTo` | **0 命中** |
| 原生 CS 全部出站发送点 | 同上 | `send(` / `WSASend(` | 5 个函数：`0x1400032f0`、`0x1400034b0`、`0x140003e20`、`0x140010740`、`0x140010a50`（前 3 个 = JS+授权 CConnection，后 2 个 = 客户端 DataSend） |
| 93 B 帧是不是链上唯一 egress | 同上 | 调用者反查 `sub_1400032F0(` | **唯一业务调用者 = `0x140001cb0`**（HWID）⇒ **CS→JS 链上没有注册帧/心跳帧/token 帧** |
| 拨号器是否可静态恢复 | 同上 | `sub_140002FB0(` 调用者 | 仅自身；真实调用者在 VM 的 `sub_14000E690`（`// MISS`）⇒ 目标地址/端口静态不可恢复 |
| `::s` 归属 | `0x140003e20` + 算术 | `byte_1400A30FC` vs `off_1400230E0+524316` | 精确相等 ⇒ §4.0 |
| 授权链端口全局 | 全 shard | `word_14062B9A0` | **1 处读 / 0 处写**（初始化在 .data 或 VM）⇒ 10061 突发无法归链 |
| F-07 News 0xFA | 全 shard | `News`、`0xFA` | **0** ⇒ 老季独有成立 |
| F-12 全局连接上限 | 同上 | `MaxConnect`、`TotalConnect`、`MaxUser`、`maxUsers` | **0**（原生只有 per-IP `MaxIpConnection`；`maxUsers=9999` 属授权链尾，非准入） |
| F-13 维护开关 | 同上 | `Mainten`、`ConnectionEnabled`、`Shut`、`EventStart` | **0** |
| F-22 CS 内聊天/好友/Gens | 同上 | `Chat`、`Friend`、`Gens`、`channel` | **0** |
| F-23 加解密 / F-21 token | 同上 | `Encrypt`、`Decrypt`、`SimpleModulus`、`XorKey` / `token`、`apiKey`、`regist` | 加解密 **0**；token/regist 命中 4 个 CRT 内部函数（`0x140016dc4/171a8/17926/17980`，无业务串）⇒ **均老季独有成立** |
| F-26 IP 白名单 | 同上 | `Allow`、`White`、`Banned` | 业务命中仅 2 处：`0x140001920` = `[AntiDDos][BannedManualIP]...`（写日志）、`0x1400043a0` = GUI `Allow IP sucefully` ⇒ **无 allow 表、无 accept 路径白名单门** ⇒ F-26 老季独有成立；E-15（GUI Allow IP 未复刻）成立 |
| F-31 上下线写库 | 同上 | `odbc`、`SQLConnect`、`ConnectDb`、`ExecQuery` | **0**（+ 导入表无 odbc32，16 号 A-15 既有） |
| **S9.5/S12 的 CS→JS 是否真在用**（本轮翻案） | 两季 CS 全目录 | `wsJoinServerCli` | 两季命中均只有 `ConnectServer.cpp:12`/`ConnectServer.h:7` 的 `#include` + 类自身定义/实现文件 ⇒ **零实例化、零调用** |
| S16 CS 是否有 CS→JS 出站 | `参考-S16-Legend/ConnectServer/Main.cpp` | `joinserver`、`ServerLink`、`LinkServer`、`Connect(` | **0** ⇒ S16 的 CS 是纯 accept 姿态（F-19/F-20 老季独有成立） |

### 5.3 老季 15 族的翻案筛查（照 32 号 §5.2「minidump 曾被翻案」的教训重过一遍）

逐族问一句「原生 S21 其实也有？」：

- **F-07/12/13/19/22/23/26/31**：§5.2 的原生串扫 **全部 0 命中或仅 GUI/日志串** ⇒ 老季独有成立，**无翻案**。
- **F-01/02（旧列表形态）/F-29（XML）**：原生 `sub_140016000` 六 token `.dat`，无 XML/DB 读取器（CreateFileA 面仅 4 处，32 号 §8.6 口径）⇒ 成立。
- **F-20（GS-TCP accept）/F-21（token）**：原生 CS 单一 TCP 监听（客户端面），无第二监听、无 token ⇒ 成立。
- **F-18**：不再是「主侧部分 vs 老季先例」的问题，见 §三。
- **F-27（空列表踢）**：原生历史日志与主侧均无该行为；16 号/抓帧实测 count=0 不断线 ⇒ 成立。
- **F-30（GUI/控制台形态）**：本就属形态，32 号已注明它与 15/4 分桶有 1 个交叉。
- **F-25 minidump**：32 号已翻案，本轮无新证据。

⇒ **本轮 0 条翻案**；15 族的「老季独有」定性在当前代码下**不需要改**。
⇒ **32 号 §5.2 的第二句需要改**：S9.5 不能作为「CS→JS 拨号的真实先例」，只能作为「该链**类形状**的先例」；
「老季背书」这一环对 A-14 的定性其实**既不支持也不反对**（A-14 的定性靠原生伪码 + 原生历史日志，现已足够）。

---

## §六 文档 / 台账缺口

### 6.1 32 号 §5.4 十条订正的落实状态（逐条回读原文）

| # | 32 号要求的动作 | 状态 | 一手 |
|---:|---|---|---|
| 1 | 28 号「证据不足 3→2」改回 3 | **未落实** | 28 号仍为其历史形态（本轮未改他人文档，只登记）；32 号自身 §2.1 已写正确口径 ⇒ 下游应引用 32/34 号而非 28 号 |
| 2 | 28 号 §5.3「S20 独有 4 个方法全是发明」 | **未落实** | `28-...md:505` 原句仍在 |
| 3 | 28 号 §4.6「空 Version + 缺省 1.05.91 ⇒ 必回 A8」机制改判 | **未落实（且需细化）** | `28-...md:39` 仍写「由脱壳映像一手坐实」、`:391` 给 `0x140019380="1.05.91"` 邻接 `"Version"`。⚠ 我的复核与 32 号 §8.3 一致：**「编译期缺省串存在」成立**（28 号的字符串面证据是对的），**「空值也走缺省」不成立**（空值返回空串）。⇒ 该条应改为「缺键⇒1.05.91 坐实；存在但空⇒空串、`sscanf` 失败、三元组未初始化」，而不是整句作废 |
| 4 | 删 `协议面取证` 的「fnCondition 子网前缀树/子网 ACL」 | **未落实** | `ConnectServer_协议面取证_2026-09-28.md` 仍 4 处：`:62`（WSAAccept(fnCondition 子网准入)）、`:199`、`:238`、`:250`（均把「fnCondition 子网前缀树准入」列为**未修挂账**）；仅 `:113` 已写「不是子网前缀树」⇒ **`:238/:250` 会把下一刀引向一个不存在的缺口** |
| 5 | 删「S13 Lua 配置族（老季独有）」 | **未落实** | `25-...md:180-181`、`28-...md:563` 原样在 |
| 6 | 16 号 E-14「CreateFileA 全库仅 4 处 = 3 日志 + ServerList」构成订正 | **未落实** | `16-...md:192`、`:282` 仍写「3 个日志文件管理器」；正确构成 = 2 日志管理器（`0x14000E910`/`0x14000EA60`）+ 1 通用读（`0x14000ED70`，唯一调用者 `0x140016000`）+ 1 minidump（`0x14000F2B0`）——本轮扫 `CreateFileA`/`%04d` 复核，仍是这 4 个函数 |
| 7 | CS-A A-06 标题「30 分钟」改 300 s | **未复现**（可能已改） | `grep "30 分钟\|30分钟" （同夹）CS-A.md` **0 命中**；本轮无法证实也无法证伪原句是否已改 ⇒ 标「已不存在，视为已订正」 |
| 8 | CS-A A-14 的「2 s 重拨 + 32 行 10061」按 16 号「4~7 s / 10061 静默」跟改 | **⚠ 反向发现：32 号这条本身需修正** | `（同夹）CS-A.md:27` 仍写「每 2s 重拨」「运行期 32 行 10061 实证」。**盘上一手**：`dump/LOG/2026-10-01.txt` 确有 32 条 `[Connection] connect() failed with error: 10061`，突发内**严格 2 s** ⇒ CS-A 的「32 行 10061」与「2 s」**都被原生自己的日志坐实**；反倒是 32 号 §5.4#8（以及 `ConnectServer.ini:29`「NOT a fixed 2 s」）把「重拨周期(2 s)」与「恢复时延(4~7 s)」混为一谈而判 CS-A 过期。**本轮改判：CS-A:27 不必删，需删的是 ini:29 的「NOT a fixed 2 s」**（另：10061 并非静默，见 §四.9）。⚠ 归属仍受 §4.0 的「共用 connect」限制，两说并列登记 |
| 9 | B-23 改判登记进台账 | **未落实** | `（同夹）CS-B.md:43` 仍写「B-23 WSARecv 失败路径（日志+715 审计）| **一致** | 锚点 `ClientSession.cs:122-130`」——锚点行号语义已作废（`:122-130` 现在是 301 入口门），且现值应为**有差·P3（555/537/754 落、715 消失）** |
| 10 | `_函数对照表/S21-ConnectServer/*` 等批量回填 | **未落实** | `00-模块总览.md:5` 仍是「函数 **93** 个，分布于 **9** 个源文件」；当前生产件 = **11 文件 / 3,750 行**（本轮 `wc -l` 实测：`AntiDdosGuard 335 / ClientSession 771 / JoinLink 68 / ConnectServerHost 1198 / Options 275 / IniDocument 175 / Program 171 / ServerListEntry 377 / ServerLog 112 / UdpFrameReader 157 / VersionMismatchFrame 111`）；台架另有 `SelfTest 2470 / SelfTest.RemainingGaps 236 / IntegrationSelfTest 1216 / TestJoinPeer 26` = 3,948 行 |

**落实率：10 条中 1 条（#7）已不存在，其余 9 条全部未落实；其中 #3/#8 经本轮复核是「原订正方向本身需修正」。**
⇒ 32 号 §5.4 的十条**没有一条被真改进台账**（33 号 §一#30 只动了 ini/Options 注释里的阶梯文案与 `Version`，没动 §5.4 清单）。

### 6.2 本轮新发现的过期引用 / 失真文档（按危害排序）

| ID | 位置 | 失真内容 | 现值 | 危害 |
|---|---|---|---|---|
| **DOC-01** | `S21-ConnectServer/src/ConnectServer.ini:34-41`（= 部署位同一份，md5 `1a3f28fa…` 一致） | 「**A-14 口径差（有意分歧）**: … **this rewrite never dials**, so that condition is always satisfied … **Consequence of not dialing: CS-side HWID registrations are not forwarded**」 | 代码现在**天天拨**（`JoinLink.cs:20`）且**每会话转发**（`Host.cs:1076`）；门② 已生效（`Host.cs:151-163/249-251`） | **最高**：这是随盘配置里对唯一 P0 缺口的官方说明，现在整段与现实相反；按它做运维决策（例如「不用起 JS 的 TCP」）会直接把服务列表判成 fail-open 已消失而实际是旧件在跑（§二.3 DEPLOY-JS-01） |
| **DOC-02** | `ConnectServer.ini:27-30` | 「redial timer 'g' … period is not statically recovered, **runtime capture measured 4~7 s, NOT a fixed 2 s**」 | 原生历史日志突发内严格 2 s（`dump/LOG/2026-10-01.txt`）；4~7 s 是**恢复时延**（取证 `:388`），不是周期 | 会把「主侧 1 s vs 原生 2 s」这条 P3 掩盖成「原生周期不可知」 |
| **DOC-03** | `ConnectServerHost.JoinLink.cs:26` + `Host.cs:1066-1069` 注释 | 注释称拨号目标 = 本机 JS 且「earlier MuDevs licensing guess is disproved」 | **本轮独立复核支持该说法**（§4.0 地址算术），但 `main.devs_连接参数定位_2026-10-23.md`/取证 `:417-418` 仍记「归属两路冲突未决」 | 中：一手结论没回填到取证档，后来者会重新怀疑这条链是否该拨 JS |
| **DOC-04** | `docs/2026-10-26-ConnectServer-32号缺口修复与验收.md`（17:35） | 通篇按「30 条全落码 + 部署位已更新（dll 180,736 B）」口径 | 部署位实测 **192,000 B**、且不含跨服轮代码 | 中：验收档的尺寸与本轮实测都对不上，说明它写于又一次部署之后/之前，不可作为「部署=源码」的依据 |
| **DOC-05** | `（同夹）CS-B.md:43` | B-23 锚点 `ClientSession.cs:122-130` | `:122-130` 现在是 301 入口门；555/537/754 在 `:147-149/185-187/110-118` | 低（机读台账锚点漂移，下游会误判） |
| **DOC-06** | 32 号 §七.2 / 33 号 §五「维持不动清单」 | 仍列 **A-14 + D-19 + E-12**（拨号链/93 B/F4 门）与 **B-29** | 四条中三条已实装 ⇒ §7.2 清单**必须重排**（本文 §七.2） | 高：维持不动清单是后续 lane 的「不要再动」依据 |

---

## §七 台账口径一致性 + 下一刀排序

### 7.1 四类清单的翻案判定

| 类 | 条目 | 本轮判定 |
|---|---|---|
| **有意分歧** | A-14/D-19/E-12/B-29 | **翻案**：不再是「有意不补」，而是「已补但补得不完整」。移出 32 号 §7.2，改入 §七.2 待办 |
| | CAP-01（死键） | **翻案为已闭合**（删键方案，`Options.cs:121-125` + `ini:115`） |
| | A-26（日志滚动）、A-10（ini 语义）、C-13（Version 四段） | **A-26/A-10 翻案为已闭合**；C-13 主侧半边闭合、六态不动（部署约束保留） |
| | A-34/STATUS-01 | 扩展件自身闭合（不进 112 口径） |
| | A-12/E-09/B-04（clamp）、A-17/A-27/A-32、E-08、B-03、D-17/D-18、B-17/B-18、E-14、N-10 | **维持不动**，本轮无新代码触及 |
| **老季独有** | 15 族 | **全部维持**（§5.3 零翻案）；但**删掉一条错误背书**：S9.5/S12 的 `wsJoinServerCli` 零实例化 ⇒ 不能作为「CS→JS 拨号老季在用」的论据 |
| **未复刻** | A-05/A-07/A-18/A-28/A-29、E-13/E-15（原生 7 条） | **维持**；B-29/E-12 移出本类 |
| | A-30/A-33/A-34/A-35、B-17/B-18 | 分类不变（主侧扩展 / 原版缺陷） |
| **证据不足** | A-19（LauncherSwitch）/ C-15（FTPPort 回绕）/ D-20（F4 06 条目序） | **三条全部仍开放**，本轮无新证据；数值仍为 3，不许被「修了一轮」的口径顺带清零 |

### 7.2 下一刀排序（口径照 32 号 §7.1：序 / ID / 级 / 成本 / 处置 / 验收；只列有一手证据的）

| 序 | ID | 级 | 成本 | 处置 | 验收 |
|---:|---|---|---:|---|---|
| 1 | **GATE-JS-01** 93 B 每 IP 一次 | **P2** | 3–6 行 | 让 `RegisterHardwareId` 返回 bool（登记门），`Host.cs:1076` 改为 `if (_antiDdos.RegisterHardwareId(...)) ForwardHardwareId(session);`；把转发**整体搬进**门内（对齐 `0x140001cb0.c:134`） | 新增台架 `HardwareIdReportIsOncePerIp`：同 IP 两会话（不同 HWID）⇒ 对端只收到 1 帧、且第 2 个 HWID 不出现在字节里；断言 93 B 的 `[3..18]/[19..92]` 字段（当前 `grep 93 SelfTest.cs` 零内容断言） |
| 2 | **DEPLOY-JS-01** 部署位回退 | **P1 运维** | **0 行** | 用 `S21-ConnectServer/src/bin/Release/net8.0/win-x64/`（**196,608 B**）整目录覆盖部署位，并**同时覆盖 `MuServer.Protocol.dll`**（部署位 11,776 B/17:13 vs 产物 12,288 B/20:00，decoder 新增 4 个 API 也落后）；ini 已同步（md5 一致） | 部署位 dll 尺寸/时间 == 源码产物；`grep -ao "JoinLinkLoopAsync\|ForwardHardwareId" 部署位dll` 有命中；在部署位跑 `--self-test`/`--integration-test` |
| 3 | **QUEUE-JS-01** 链路无发送队列 + 持锁阻塞写 | **P2** | 中（30–50 行） | ① `ForwardHardwareId` 改为**入队即返回**（有界待发队列，锁外发送）；② 队列溢出按原生 `Max msg size (Type: 1/2)` 记一行并断链重连；③ 去掉 `SendTimeout=1000` 对会话线程的传导 | 台架：JS 对端 accept 后不读 ⇒ 客户端 HWID 握手**不得**被拖 ~1 s；帧入队、对端恢复读后仍送达（原生 `sub_1400034B0` 语义） |
| 4 | **INGRESS-JS-01** 入站不解析 | P3 | 中（30–60 行） | 照 `sub_140003160.c` 复刻帧模型（累积/C1-C2 双切/`[3,0x1000]` 门/头错关链/尺寸错关链/等待/回搬）；分发回调**先只记日志**（回调目标在 .data/VM，语义未恢复，见 §八.12），但**头错/尺寸错必须断链**，让门②的失败方向与原生一致 | 台架：JS 在链上吐非 C1/C2 字节 ⇒ `JoinLinkConnected` 变 0 且下一个 F4 06 立即 count=0（对齐取证 `:387`）；吐 `C1 02 …`（size<3）同理 |
| 5 | **B-23 残留 715** | P3 | 8–15 行 | 首读与稳态读可区分（会话里加 `_firstReadDone`）：首笔 IO 失败 → `(CSocketManager::ServerWorkerThread,715)`，其余 → 555 | 台架 `DisconnectAuditLines` 加第 4 类（当前只断言 754/537/555） |
| 6 | **CADENCE-JS-01 + ADDR-JS-01** | P3 | 2 行 + 3 行 | ① `Task.Delay` 1000 → 2000（对齐原生历史日志 2 s 节拍），失败支改指数/封顶退避；② `address.Length>15` 不再整帧丢弃，改按 16 B 定长窗截断（对齐 `*(_OWORD*)v4`） | 台架：注入连续 3 次连接失败 ⇒ 断言重试间隔 ≥2 s；IPv6 会话 ⇒ 仍发出 93 B（地址字段截断） |
| 7 | **DOC-01/DOC-02/DOC-06** 文档 | P3 | 0 行码 | 重写 `ConnectServer.ini:27-41`（删除「never dials」/「not forwarded」/「NOT a fixed 2 s」三句，改为「本重写版按 `JoinServerAddress/Port` 拨号并 2 s 重拨；F4 门② 已生效；同 IP 上报按 §一.1 门控」）；同步 32 号 §7.2 / 33 号 §五 的维持不动清单 | 随盘 ini 注释与 `JoinLink.cs` 行为可互相印证；两份册子不再把 A-14/D-19/E-12/B-29 列为不动 |
| 8 | **§6.1 十条台账回填** | P3 | 0 行码 | #4（删 fnCondition 子网前缀树的 4 处挂账）优先级最高——它会把下一刀引向不存在的缺口；#6/#9/#10 批量回填 | 每条给「文档 file:line 改前/改后」；`00-模块总览.md:5` 改 11 文件/3,750 行 |
| 9 | **B-22 残留 Type2/450** | P3 | 并入 #3 | 待发队列落地后，450（积压 >4096 断线）顺带可表达 | 与 #3 同批 |
| 10 | **C-13 + 真机联调** | 部署 | 中 | `Version` 显式配成恰好三段（如 `1.04.05`）；起 CS→JS→GS，抓 `C1 F4 06 → C1 F4 03`，并**验证 93 B 真的到达 JS**（当前 CS 侧仍零真机日志） | 客户端看到列表并选服成功 + JS 侧收到 1 条 `C1 5D 50` |

**本轮不动（32 号 §7.2 中仍成立的部分）**：A-12/E-09/B-04 · A-17/A-27/A-32 · C-13 部署半边 · E-08/E-09 · **E-13**（BA994 运行期值仍缺）· E-14 · E-15/A-05/A-28/A-29 · A-07 · B-03 · D-17/D-18 · B-17/B-18 · N-10 · 老季 15 族。
**移出「维持不动」**：A-14 · D-19 · E-12 · B-29（四条同一簇，现由 §七.2 序 1/3/4 承接）。

### 7.3 D-13 / D-18 的连带提醒

`RequireJoinServerForList`（`Options.cs:257`）现在同时关掉 ①②③ 三门（`Host.cs:155`）。原生三门是**硬编码且各自独立**，
把它设 0 等于同时关掉「TCP 已连」这一门 —— 这是主侧发明开关的既有代价（D-18 有差·P2 不变），但本轮之后
**该开关的覆盖面变大了一格**，联调时不要用它来「临时放行列表」，否则会把门②的验收也一起关掉。

---

## §八 未证清单（照实保留，写明下一步查法）

> 32 号 §八 的 10 条**一条都没有在本轮被闭合**（本轮未跑原生、未做真机联调、未跑构建）。逐条列出现状与下一步。

| # | 未证项 | 现状 | 下一步查法（具体、可执行） |
|---:|---|---|---|
| 1 | 原生 Version 解析（空值/四段） | **仍未证** | 需要一次「随盘 ini 原样起原生 + 抓 A8」；本机无授权壳前置 ⇒ 先用 `MuDevsLicEmulator`（取证 `:365` 记的前置条件：1234 有应答 + 55970 有监听 + 有 UDP 心跳），跑通后只读其 LOG 与回帧，比较三元组是否 `1.05.91` 或栈残值 |
| 2 | 原生 SetTimer 周期（'f'/0x64） | 未证；主侧 30 s/2 s 轮询 ⇒ 300 s 实际 300–330 s | 同上，在原生窗口进程里对 `GetTickCount` 打点；或用两条连接的 LOG 时间戳差反推（原生 LOG 精确到秒，够定 ±1 s） |
| 3 | F4 06 >510 条的原生截断语义 | 未证（`0x140015A80` 是 VM thunk）。主侧现值：>510 拒发 + `Max msg size (Type:1,…)`（`ClientSession.cs:605-614`） | 用合成 600 条的 `.dat` 起原生（前置同 #1），看它是截断/报错/内部分帧；主侧现值是「不发」，若原生截断则要改 |
| 4 | F4 03 空地址的 22 B 尾 15 B | 未证（空串只保证首字节 0，其后是未初始化栈）。主侧现值：恒 16 零字节 | 只能原生活体抓帧：造一个地址列为 `""` 的条目，抓 `C1 16 F4 03 …` 看尾部是否为全零 |
| 5 | **A-19** `LauncherSwitch` / `…FristConnection` 语义 | **证据不足，仍开放**（六态计入 3 条之一） | 两键在 VM 装载器里无 xref；下一步从脱壳映像字符串面（28 号 `:391` 用的同一路子）找 `LauncherSwitch` 邻接串，确认它是否门控 `::s` 链的拨号时机 |
| 6 | **C-15** `FTPPort > 65535` 回绕 vs 截断 | **证据不足，仍开放** | 主侧现值 `Math.Clamp(…,0,65535)`（`Options.cs:263`，仍是主侧行为）；原生需读 A8 正文的 2 字节端口字段：把 ini 设 70000 起原生，抓 A8 解 XOR `{FC,CF,AB}` 看那 2 字节 |
| 7 | **D-20** F4 06 条目顺序（文件序 vs map 键序） | **证据不足，仍开放** | 需要一份 code 非单调（如 21/19/20）的原生 .dat 实跑抓帧；主侧现值 = 文件序（`ServerListEntry.cs` List 追加，`ClientSession.cs:586` 按序发） |
| 8 | **E-13** `dword_14062B994` 运行期值（0x05 路径 type=2 放行） | **仍未证**，E-13 保持 未复刻·P2 | 从原生进程（或脱壳映像 .data + VM 装载痕迹）读该 dword；拿不到就先只做「不猜测、不落码」 |
| 9 | **N-10** 授权壳 C2 链逐字段 | 未逐字段解（84/96 B、命令 `0x16/0x0BCA/0x7E2` 来自模拟器 IL + 抓帧）；**刻意不复刻** | 不必动；若要收口：把 `sub_140013FB0` 线程 + `sub_1400122C0` 分发器的 head 0/1/2 三支各自读实（`0x140012010/11D70/11FE0`）——**注意这三条不是 CS→JS 链**（§4.0） |
| 10 | **X-01 原生活体**（C2 封装「只日志不动作」） | 静态确证、未活体；主侧已**追原生**（`ClientSession.cs:352-357/370-375`）⇒ 若原生实为「会动作」，本刀就改错了方向 | 优先做：给原生发一帧 `C2 00 05 F4 06` 活体对照（前置同 #1）；这条是 §七.2 序 10 联调的顺手项 |
| **11** | **OpenMU 参考季未覆盖**（本轮仅确认可达，未逐文件读） | 32 号的 5 参考季不含 OpenMU；本轮沿用该口径并**明示未扫** | 若要补：`参考-OpenMU/src/ConnectServer` 只看「CS→JS/注册/心跳」是否有对应物；OpenMU 是 C# 模块化架构，其能力面与 S21 单进程 CS 不同形，预期只会产 ② 类 |
| **12** | **JS→CS 入站帧的语义**（本轮新未证项） | **未证**。分发回调 `off_1400230E0 + 1048608` 是 .data 函数指针，构造器 `sub_140002E60` 不写它，两个拨号器在 VM ⇒ 原生拿 JS 的 TCP 回帧做什么**不可恢复** | 三条路：① 反查 `unk_14052B820` 对应的回调（授权链的同类字段是否可静态定位，用作形状参照）；② 活体：我方 JS 在 TCP 上回一帧 `C1 04 01 01`，看原生 F4 06 的 count/load 是否变化（唯一能定行为的路）；③ 在 `off_1400230E0+1048608` 的 .data 地址上直接读指针值（需要能读 dump 的数据段，不在本轮范围）。⇒ **§七.2 序 4 的处置因此先只做「校验 + 断链」，不做业务分发**，这是有意的下限而不是遗漏 |
| **13** | **`dump/LOG/` 归属哪条链** | 未证（`sub_140002FB0` 两条链共用、`word_14062B9A0` 零写入点）⇒ 2 s 节拍可归到「CConnection 拨号器」，不能单独归到 CS→JS | 同 #12 的 ②：活体起原生、**只关 55970 不关 1234**（以及反向各一次），看 10061 突发出现在哪种组合下 ⇒ 一次实验即可判链 |
| **14** | **33 号「12 处突变全被抓红」未复跑** | 本轮只读，未跑构建/台架 ⇒ 该结论以 33 号自陈 + `tools/verify_repair32_mutations.py` 存在为据，**未独立验证** | 主控基线已跑 `--self-test` 61 组 PASS（静态 `Report(` 调用点 55+8 = 63 个、唯一标题 63 个，与 61 的差属条件分支，口径同 32 号 §6.1，**以实跑为准**）；突变复跑需要 `tools/verify_repair32_mutations.py`，归下一轮 lane A |
| 15 | **原生历史日志的其余旁证未挖尽** | `dump/` 下还有 `CS_LOG/`、`DEV_LOG/`、`BANNED_IP/`（三份 0 字节但**存在**）、`BadSyntax.txt`、`AllowableIpList.txt` | `AllowableIpList.txt` 值得读一次 —— 若原生 CS 目录下真有该文件而 `sub_140010C20` 不读它，则 F-26/E-14 的「无白名单」再加一条硬证据；`BadSyntax.txt` 可能坐实 `sub_14000EE90` 词法器对坏行的处置（直接关系 D-02） |

---

## §九 产物与复算口径

- 本稿：`E:\MU单机\S20S21服务端逆向\_功能面对照\build\cs-audit34\B-multiseason.md`（本 lane 唯一写入点）。
- 本轮**未修改任何 `.cs`/`.ini`/既有文档**，未执行 `git` 写操作，未执行 `dotnet build`。
- 复算口径：
  - 生产源规模：`wc -l S21-ConnectServer/src/*.cs` 全量，剔除 `SelfTest*`/`IntegrationSelfTest`/`TestJoinPeer` 后 = 11 文件 / 3,750 行。
  - 六态：以 `（同夹）CS-{A..E}.md` 的原值 + 32 号采纳项 + 本文 §二 的逐条改判重算，分母 112；每条改动都给主侧或原生锚点。
  - 原生函数计数：`json.load` 10 个 shard 求并集 = 4,643（与 32 号一致）。
  - 部署位判定：dll 尺寸/时间戳 + `grep -ao` 方法名探针（`JoinLinkLoopAsync`/`ForwardHardwareId`/`Supervise`/`UdpFrameReader`/`TryPeekClientFrameSize`），双向验证（部署位 vs 源码产物）。
- 依赖的一手新证据（32 号未用过）：`.ida-mcp/_cs/0x140003160.c`、`0x1400032f0.c`、`0x1400034b0.c`、`0x140002fb0.c`、`0x140001cb0.c`、`shard_000.json` 的 `0x140003E20`/`0x140013DC0`/`0x140013E50`/`0x140013FB0`/`0x140013870`；`dump/LOG/2026-10-01.txt`；`S21-JoinServer/src/JoinServerHost.cs:678-735`；S9.5/S12 的 `wsJoinServerCli.{h,cpp}` 全目录引用面。

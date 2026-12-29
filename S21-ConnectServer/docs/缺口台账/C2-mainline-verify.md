# Lane C2 · 主侧现值复核（第四轮审计争议裁决，2026-10-26）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> **本 lane 立场**：只裁「我方 C# 代码与运行行为」那一半。原生侧（`.ida-mcp/_cs/*.c`、`dump/LOG`、老季 C++）
> 一律不判，归另一 lane。所有结论的一手出处 = `文件:行 + 抄原文`，或**本 lane 在副本里的实跑原始输出**。
> **交付路径**：`_功能面对照/connect/cs-audit34/C2-mainline-verify.md`（本 lane 唯一写入点）。
> **纪律**：仓库 `.cs/.ini/.csproj/文档` 零改动、零 git 写操作；部署位 `E:\MU单机\S21\RewrittenServers\` 全程只读、未启动、未覆盖。
> 所有改坏与活体只在 `C:\Users\apple\AppData\Local\Temp\cs-audit34-C2`（下称 `$SB`）里做，端口只用 **47700–47799**，
> 停机一律写 `runtime/stop.request` 并断言端口不再 LISTENING + `tasklist` 无残留（每条实验末尾都打印了这两项，全绿）。

## 复现材料（$SB 内，全部可重跑）

| 件 | 路径 | 用途 |
|---|---|---|
| 源码副本 | `$SB\S21-ConnectServer\src\*`（19 文件）+ `$SB\Common\Protocol\src\*`（5 文件）+ `$SB\Directory.Build.props` | 25 文件；`dotnet build -c Release --disable-build-servers -m:1` → **0 警 0 错 / 4.1 s** |
| 副本基线 | `$SB\selftest-baseline.txt` | 61 行 `[PASS]` / 61 个唯一标题 / 0 `[FAIL]` / `SELF-TEST PASSED` / exit 0 |
| 探针脚本 | `$SB\run\{lib,probe-m1m2,probe-m1cap-m10,probe-m4,probe-m4b,probe-cadence-m9,probe-split,verify-mutation,stub-js}.ps1` | 原始输出：`$SB\run\{m1m2,m1cap,m4,m4b,cad,split-mut2,split-pristine,verify-mut,selftest-mutation,selftest-mut2,selftest-pristine,inttest-mutation,inttest-mut2}.txt` |
| ini 副本 | `$SB\run\{gate,ban,m4-down,m4-up,m4-off,maxsize}.ini` | 端口 47700–47715 + 47720，JS 拨号口 47798（stub）/47799（死） |
| JS 桩 | `$SB\tools\JsStub\`（C#，循环 accept + 逐帧解码打印） | 抓 CS 的 93 B 出站帧 |
| 元数据只读探针 | `$SB\tools\MdProbe\`（`System.Reflection.Metadata` PEReader，枚举 TypeDef/MethodDef + 全 IL `ldstr` 扫 #US 堆） | M3 判决用，**不改任何文件** |
| internals 探针 | `$SB\probes\CsProbe\`（AssemblyName=`MuServer.CrossServer.Tests`） | M9 并发面 + M12 internals 暴露面 |

---

## §〇 裁决总表

| # | 争议点 | A 说 | B 说 | **C2 判决** | 置信 | 一手出处 / 实验原始输出 |
|---|---|---|---|---|---|---|
| M1 | GATE-01 是否闭合 | 半修，3 B 前缀不关门，P2 | 闭合 | **CONFIRMED 半修（分支真实存在且实测 4 s 不关线）**；但 **P2 定级与"每人 3 B 占满 10,000 槽"不成立** → 实际 **P3**；修复面比 A 描述的更窄（只有 `default:` 非白名单头那族必须提前关） | 高 | `MuPacketStreamDecoder.cs:103-114`、`ClientSession.cs:256-262` + `$SB\run\m1m2.out`（3 B/4 B 前缀 `closed=False`，对照 `closeMs=0/30/51`）+ `m1cap.out`（一 IP 只放行 5 条，第 6 条 `antiddos: refusing … auto-ban ladder`） |
| M2 | C2 声明尺寸 ∈ [3, headerSize) | 新缺陷 N4-A-07 P2，"两道门两套判据"，且台架零覆盖 | 未列 | **CONFIRMED 判据不一致 + 实跑三条帧逐条复现 A 的日志与断线**；**REFUTED "台架无门"** —— `SelfTest.cs:55` `C2ShortFrameNoBan` 正是这一族且断言 `LastRejectedSize == 3`；且这是**已登记 won't-fix**（台架标题自陈） | 高 | `MuPacketStreamDecoder.cs:220` vs `ClientSession.cs:242` + `m1m2.out` 的 `[1] Protocol size error (Index: 0, Header: c2, Size: 3, Head: 5)` + `SelfTest.cs:1030-1061` |
| M3 | 部署位落后一整轮 | P1，dll 无 JoinLink（UTF-16 串检索） | P1，`grep -ao` 方法名检索 | **CONFIRMED**，且用**第三套方法**（ECMA-335 元数据枚举）钉死：部署 CS dll 缺 `TestJoinPeer` / `<JoinLinkLoopAsync>d__103` / `.<Run>d__6` 三个 TypeDef 与 `JoinLinkLoopAsync`/`ForwardHardwareId`/`get_JoinLinkConnected` 三个 MethodDef，**且 B 的"Protocol.dll 里 decoder 4 个新 API 也落后"= REFUTED**（4 个全在，差的只是 `CharacterWireLayout` 一个类型） | 高 | `MdProbe` 三方输出（见 §三原文）+ 两种字节级检索互证（UTF-16 字面量 MISS / UTF-8 方法名 MISS，构建产物各 HIT） |
| M4 | 列表门恒关（P0） | P0，四部分论证 | 闭合（D-19 判"一致"） | **机制 CONFIRMED**（本 lane 独立复现：TCP 死 + 心跳新鲜 ⇒ `F4 06 count=0` ∧ `F4 03` 无回帧；stub 起来 ≤0.5 s 恢复 count=1）；部署位两个前置件 **CONFIRMED**（55970 vs 55971、无 `AllowableIpList.txt` + JS fail-closed）；**但"门恒关"作为现网 P0 不成立**：部署 dll 根本没有 TCP 项 ⇒ **今天跑的是 fail-open 旧门**，P0 只在"新件上线而 JS 侧两件没跟上"时兑现 ⇒ 改判 **P1 部署前置（阻断级，非现存故障）**。另**新增一条两 lane 都没有的缺陷**：`RequireJoinServerForList=0` **只放行 F4 06、不放行 F4 03** ⇒ B 说的"逃生阀"是半阀 | 高 | `ConnectServerHost.cs:151-163/:249-251`、部署 ini 原文、`JoinServerHost.cs:172/:243`、`AllowConnectionManager.cs:95-101` + `m4.out`/`m4b.out`/`verify-mut.out` 原文 |
| M5 | JS/GS 三张无界表 | P1 | GATE-JS-01 P2 | **CONFIRMED 全部三张表无淘汰 + 重放语义为"每次 GS 注册全量回灌"**，且本 lane 实测把放大倍数钉死：**每客户端会话 1 帧**（同 IP 3 会话 ⇒ 3 帧，含第 2 个不同 HWID 照发）⇒ B 的 GATE-JS-01 成立、A 漏了这个倍数。量化见 §五 | 高 | 全仓 grep（`_unregisteredInfoBlobs` 仅 3 处、`_joinServerInfo` 仅 3 处，**零 Remove/Clear/TTL/上限**）+ `$SB\run\jsstub.log` 三条 FRAME 行 |
| M6 | CAP-01 | 半修（测试夹具仍写死键） | 闭合（注入旧键以断言被忽略） | **CONFIRMED A**：`IntegrationSelfTest.cs:66` 写 `"CaptureOnly = 1\n"` 之后**没有任何一处断言该键被忽略**（全文件 `CaptureOnly` 只命中这一行；日志断言函数 `ValidateSubprocessLog` 只校验行格式）⇒ **B 的"断言被忽略"= REFUTED** | 高 | grep 全命中表 + `IntegrationSelfTest.cs:503-540` 原文 |
| M7 | 自测组数口径 | 54 组 / 61 行 | 静态 55+8=63、唯一标题 63 | **两个都对，量纲不同**：①注册组 **54**（`ok &=` 计数）②静态 `Report(` 调用点 **63**（SelfTest 55 + RemainingGaps 8）③运行 `[PASS]` **61** = 53 个单行组 + `RemainingGapRegression` 一组打 8 行；差的 2 个调用点是 `SelfTest.cs:360/:420` 的 **失败即早退守卫**（只在红的时候打印）。B 的"差属条件分支"说理正确 | 高 | `sed -n '15,93p' SelfTest.cs \| grep -c "ok &= "` = 54；`m1m2`… 副本实跑 61/61 唯一 |
| M8 | `address.Length>15` | REFUTED（生产不可达） | P3 仅 IPv6 可达 | **CONFIRMED A / REFUTED B**：`TcpListener(IPAddress.Any,…)` 是 **AF_INET 单栈**，实测 v6 客户端连 `::ffff:127.0.0.1` 与 `[::1]` **均被拒**（连不上，而不是"连上后丢 HWID"）⇒ 该分支生产不可达，不该排修复；顺带得到一条两 lane 都没写的现值：**这套 CS 根本没有 IPv6 接入面** | 高 | `ConnectServerHost.cs:120` + `m4b.out` 的 `v6 client -> ::ffff:127.0.0.1:47712 FAILED` / `[::1] FAILED` / `listener … 0.0.0.0` |
| M9 | AntiDdos 并发 + `_rejectBursts` | N4-A-08 P3 / N4-A-10 P3（**任务书写成 P2，A 原文是 P3**） | 未列 | **拆两半**：①`_rejectBursts` 只增不删 = **CONFIRMED**（全仓 4 个触点无 Remove，`Dispose` 不清）→ P3；②"同 IP 并发首见双双放行且都不自增 ⇒ 梯子比原生更晚" = **REFUTED（生产不可达）**：`Admit` 全仓只有 `ConnectServerHost.cs:459` 一个调用点，而它在 `AcceptLoopAsync` 里**同步串行**执行；12 路并发客户端实测**恰 5 条放行**（串行预测值），而在 internals 探针里绕过 accept 环直接 64 路并发调 `Admit` 则**放行 13 条** ⇒ 竞争是"潜在形状缺陷"，不是可观察行为。真正可观察的是**跨线程写 `Type`**（会话线程 `RegisterHardwareId`/`NoteViolation` vs accept 线程梯子）可把 type 4 覆盖成 1/3，直方图里 `hard ban (type 4, )` 的空 BanSource 就是两字段非原子写的一手痕迹 | 高 | `m4b`/`cad.out` + `MuServer.CrossServer.Tests.exe` mode1/mode2 原文 |
| M10 | 入站可配 0x2400 / 出站硬 0x800 | P3 | 未列 | **CONFIRMED**：`MaximumPacketSize=9216` 时声明 2049/2048 的入站帧**都静默接受**（不关线、不打日志），默认 2048 时声明 2049 打 `[2] Protocol size error … Size: 2049` 并 33 ms 关线；出站两门（`ClientSession.cs:20/:570/:695`）全是常量 0x800 ⇒ **同一个键只移动一半门**、两门不同源。随盘 ini 现值 = `MaximumPacketSize = 2048`（部署位同值同 md5），故现网不触发 | 高 | `m1cap.out` 原文 + `ConnectServer.ini:124` / `RewrittenServers\ConnectServer\ConnectServer.ini:124` |
| M11 | JoinLink 台架覆盖 | §五 十条表 + "TestJoinPeer 只 accept 一次" + "`JoinLinkConnected` 删掉 61 条全绿" | 说该门已由 CheckConnectLink 闭合 | **CONFIRMED 全部要点，并且本 lane 把两条突变都做出来了**：<br>① 删 `ConnectServerHost.cs:250` 的 `JoinLinkConnected &&` ⇒ **CS 自带 `--self-test` 61/61 全绿、`--integration-test` 8/8 全绿、exit 0**（同时活体证明该突变确实改变行为：TCP 死时 `F4 06` 从 count=0 变 count=1）⇒ A 说对，B 说的"闭合"只存在于 **不在 CS 门内的 `Common/CrossServer.Tests`**。<br>② 删 decoder 的"等 sub"支（`return false`→`return true`）⇒ 同样 61+8 全绿，而活体证明它**把合法分片客户端 `C1 04 F4`+`06` 全杀**（3/3 关线、`invalid packet (Header: f4,subhead: 0)`）⇒ M1 那条分支同样是改坏不红。<br>③ `TestJoinPeer.cs:19` 确实只 accept 一次、`Run()` 无循环 ⇒ CS 重连的第二跳永不 accept ⇒ "链路丢失→恢复"在 CS 台架内结构性不可测。<br>④ `SelfTest.cs:2224` `WaitFor(Host.JoinLinkConnected)` 抛 TimeoutException ⇒ **隐性强门成立**（拨号坏 ⇒ 所有 `runLoops:true` 组变红） | 高 | `selftest-mutation.txt`/`inttest-mutation.txt`/`selftest-mut2.txt`/`verify-mut.out`/`split-mut2.out`/`split-pristine.out` + `TestJoinPeer.cs` 全文 + `Common/CrossServer.Tests/Program.cs:249-250` |
| M12 | 测试码同 assembly + 部署位被污染 | P3 | §七.2 序 2 反而要求"在部署位跑 --self-test/--integration-test" | **CONFIRMED**：csproj 无 `Compile Remove`/`EnableDefaultCompileItems=false`；`InternalsVisibleTo("MuServer.CrossServer.Tests")` **无公钥**，本 lane 用同名未签名工程**真的编译进了 internal 面**（一手证明）。部署位残留：`runtime/status.json` = `tcpPort:4951/udpPort:4952`、`visibleServerCodes:[20,21]`、`joinServerOnline:true`，`LOG/2026-10-26.txt` 尾段整段是 `cs_inttest_b911696b…` 会话 ⇒ **从部署位跑测试必污染生产 LOG/status.json**（`Program.cs:64` 把 `AppContext.BaseDirectory` 直接喂给 `ServerLog`，`--config` 只挪 ini 不挪日志根）。**附带：B 的"下一刀序 2：在部署位跑 --self-test/--integration-test"这条验收建议本身是有害的**（它会再写一次生产目录） | 高 | `MuServer.ConnectServer.csproj` 全文、`AssemblyInfo.CrossServer.cs:2`、部署位 status.json/LOG 原文 |

**计数**：A 被推翻 **2 条完整 + 3 条半**（M4 的 P0 定性、M5 的放大倍数缺失不算推翻、M6 无、M9② 整条、M1 的定级与攻击面数学）；B 被推翻 **4 条**（M4/D-19"闭合"在部署面、M6"断言被忽略"、M3"Protocol 4 API 落后"、M8"IPv6 静默丢帧"）。

---

## §一 M1【GATE-01 到底闭合没有】—— CONFIRMED 半修，但 P2 → P3

### ① 代码回读：等待支确实存在，且覆盖 A 的三条前缀
`$SB\Common\Protocol\src\MuPacketStreamDecoder.cs:103-114`（与仓库同源，行号一致）：

```csharp
        if (packetSize <= headerSize)
        {
            return true;                      // :104-106  头长帧：sub 恒 0
        }
        if (_buffer.Count < headerSize + 1)
        {
            return false;                     // :108-111  头已到、sub 未到 ⇒ "看不出来"
        }
        subCode = _buffer[headerSize];
        return true;
```

`ClientSession.cs:256-262`：

```csharp
            if (!_decoder.TryPeekClientFrameCommand(out byte headCode, out byte subCode))
            {
                // Head/sub bytes not received yet: wait (the native reads them
                // one byte early and would act on stale data; waiting is the
                // hardening, never the loosening).
                return true;
            }
```

⇒ 白名单门（`:267`）在 sub 缺失时**根本不会被求值**，`return true` 回到外层 `ReadAsync` 等下一段。三条前缀逐条落在这条支上（`C1 80 12`：headerSize=3、Count=3、packetSize=128>3、`3 < 4` ⇒ false；`C2 00 80 12`：headerSize=4、Count=4、128>4、`4 < 5` ⇒ false；`C1 80 01`：同上，head 白名单命中与否不参与判断）。**A 的结构描述正确。**

### ② 复跑（副本 47700，`gate.ini`：`AntiDdosAutoBan=0`、`MaxIpConnection=20`、JS 拨 47799 死口）

```
CS started pid=55812 tcp=47700 udp=47701 js=47799(dead) autban=0
C1 80 12    3B head0x12 illegal sub-missing      closed=False closeMs=-1  aliveAfterWatch=True  reply=[]
C2 00 80 12 4B head0x12 illegal sub-missing      closed=False closeMs=-1  aliveAfterWatch=True  reply=[]
C1 80 01    3B head0x01 whitelisted sub-missing  closed=False closeMs=-1  aliveAfterWatch=True  reply=[]
C1 80 12 34 4B CONTROL full head+sub             closed=True  closeMs=51  aliveAfterWatch=False reply=[]
C1 80 01 00 4B CONTROL full head+sub             closed=True  closeMs=0   aliveAfterWatch=False reply=[]
C2 00 80 12 34 5B CONTROL                        closed=True  closeMs=30  aliveAfterWatch=False reply=[]
C1 04 F4 80 4B headF4 sub0x80 illegal            closed=True  closeMs=29  aliveAfterWatch=False reply=[]
C1 80 05    3B head0x05 whitelist(sub not needed)closed=False closeMs=-1  aliveAfterWatch=True  reply=[]
C1 04 FE    3B headFE sub0x00 needed             closed=False closeMs=-1  aliveAfterWatch=True  reply=[]
```

观察：**等待窗口不是 4 s 有限、而是无限**（`WatchMs=4000` 用满仍未关线），三条前缀在 4 s 内**零日志、零违规记账、零回帧**（`Read-LogTail` 的 `invalid packet|size error` 列表里只有四条对照帧的行）。另外两条**新增**（A 未测）：`C1 80 05`（head 在白名单且白名单不看 sub）与 `C1 04 FE`（head 0xFE 要求 sub==0）同样吊死 ⇒ **等待支是"只要有 sub 缺失就等"，与 head 是否已判死无关**，覆盖面比 A 描述更宽。

占槽实证（同一次跑，6 条 3 B 前缀吊着）：

```
status: { "running": true, ..., "tcpPort": 47700, ..., "liveSessions": 6, "tracks": 0, ... }
held 3B-prefix connections = 6
```

⇒ `TryReserveSlot`（`ConnectServerHost.cs:581-587`，判据 `lock(_sessionsLock){ return _sessions.Count < _connectionSlotCount; }`）确实被这种"三字节不动"的会话吃掉 6 个槽，槽位与 300 s 生命周期（`IdleKickMilliseconds = 0x493E0`，`:37`；`SweepIdleClients` 用 `ConnectTicks`）一致。

### ③ `WhitelistGateBeforeFullFrame` 是否"每个用例都带满 sub 字节" —— **是，A 说对，但"台架零覆盖"说错了一半**
`SelfTest.cs:1790-1808` 全文只有**一条**帧，且带满 4 B：

```csharp
            client.Client.Send([0xC1, 0x80, 0x12, 0x00]);       // declared 128, head 0x12
            pass &= ExpectClose(client.Client, "GATE-01 half frame with illegal sub is closed");
            stopwatch.Stop();
            pass &= stopwatch.ElapsedMilliseconds < 1500;
```

⇒ 该组永远处在"sub 已到位"的世界，删掉等待支不会红。**但 A 的 §五"**无 3≤declaredSize<headerSize 用例**"是错的**，见 §二。**

### ④ P2 定级是否恰当 —— **不恰当，应 P3**
真实容量算式（全部一手）：槽上限 `DefaultConnectionSlotCount = 10_000`（`ConnectServerHost.cs:27`，"Fixed 10,000 in production"，可选构造参数只给 B-27 台架用）；每 IP 并发 `MaxIpConnection` 默认/clamp `20 / [1,10000]`（`ConnectServerOptions.cs:27/248`，随盘 ini `:14 = 20`）；**但 `AntiDdosAutoBan=1`（随盘 ini `:90`）的梯子在第 6 条连接硬封**（`AntiDdosGuard.cs:230-243`）。实测（`ban.ini`：AutoBan=1 / MaxIpConnection=20；`Wait-Listening` 自身那次握手算第 1 条，消耗首见短路）：

```
connect #1 got greeting, sent 3B prefix, holding
connect #2 got greeting, sent 3B prefix, holding
connect #3 got greeting, sent 3B prefix, holding
connect #4 got greeting, sent 3B prefix, holding
connect #5 accepted but NO greeting (refused by accept gate)   ×4 (#5..#8)
status: { ..., "liveSessions": 4, ... }
      LOG| 22:17:59 antiddos: refusing 127.0.0.1: auto-ban ladder
```

⇒ **单 IP 上限 = 5 条吊槽**（1 首见 + 4 梯子），不是 20，更不是 A 写的"每人 3 B × 10,000 槽"。要打满 10,000 槽需要 **2,000 个真实可完成三次握手的主机**，且打完之后这 2,000 个 IP 全被永久硬封（`_records` 不裁剪）。A 的"新客户端全被 TryReserveSlot 拒掉"只在 botnet 规模下成立 ⇒ **危害被高估一个量级，应定 P3**；缺陷本身（与原生门序不一致 + 无限吊槽 + 零日志）成立，值得排，但排不进 P2 队列。

**修复面应比 A 更窄**：A 建议"head ∉ {01,05,F4,FE} 直接按 353 关门，只有 head∈白名单才继续等待"。这条**方向正确且必须就这么窄**：对 `0x05` 而言原生 `case 5u` 也不看 sub、也要等整帧（A 自己引的 `0x140010280.c:120-131`），所以 `C1 80 05` 的等待**不是差异**，不该顺手改；只有 `default:` 那一族（本例 `C1 80 12` / `C2 00 80 12`）才是确定性的行为差。

**对下一刀的影响**：排，P3，改动 = decoder 增一个"head 可用 / sub 缺失"的第三返回态 + 会话侧对非白名单 head 走 353；须同时补一条 3 B 前缀的台架（现在没有），否则改坏仍不红（§十一已用突变证明）。

---

## §二 M2【C2 声明尺寸落在 [3, headerSize)】—— 行为 CONFIRMED，"两套判据" CONFIRMED，"台架零覆盖" REFUTED

### 判据不一致（代码一手）
- 第一道门（`ClientSession.cs:233-254`）：`TryPeekClientFrameSize` 拿 `packetSize`，门是 `declaredSize < 3 || declaredSize > Options.MaximumPacketSize` ⇒ **`C2` 声明 3 或 4 都放行**。
- 第二道门（`MuPacketStreamDecoder.cs:103-105`）：`packetSize <= headerSize ⇒ sub = 0` ⇒ `C2 00 03 xx` 得到 `head=raw[3], sub=0`。
- 第三道（`MuPacketStreamDecoder.cs:220`）：`if (packetSize < headerSize || packetSize > _maximumPacketSize)` → 抛 `InvalidDataException`，落到 `ClientSession.cs:179-188` 的通用 catch → `LogSizeError(LastRejected*)` + `NoteDisconnect(...,537)`。

⇒ **同一族尺寸判定确实用了两套判据（`<3` vs `<headerSize`）**，A 的结构结论成立。

### 复跑（`m1m2.out`）
```
C2 00 03 05                            closed=True  closeMs=27   reply=[]
      LOG| 22:16:55 [SocketManager] [1] Protocol size error (Index: 0, Header: c2, Size: 3, Head: 5) [ipaddrs:127.0.0.1][HWID:none]
C2 00 03 F4 06                         closed=True  closeMs=38   reply=[]
      LOG| 22:16:55 [SocketManager] invalid packet (Index: 1, Header: f4,subhead: 0)
C2 00 04 05                            closed=False closeMs=-1   reply=[]
C2 00 03 01                            closed=True  closeMs=37   reply=[]
      LOG| 22:16:59 [SocketManager] invalid packet (Index: 3, Header: 1,subhead: 0)
```

逐条对账：`C2 00 03 05` ⇒ A 抄的日志行**逐字符一致**（含 `[1]`、`Header: c2`、`Size: 3`、`Head: 5`）且关线；`C2 00 03 F4 06` ⇒ `invalid packet (Header: f4,subhead: 0)` + 关线（`ClientSession.cs:267-277` 写 `SoftBanType`，即 enabledType 3）；`C2 00 04 05` ⇒ 无动作（正确）。**新增**：`C2 00 03 01` 同族走 `Header: 1,subhead: 0`（0x01 要求 sub=0xFF，被 sub=0 规则打死）⇒ 该族的行为不是"一条尺寸行"而是"按 head 分支各自关线"，A 只列了三条中的一半。

**主侧会不会真打出 `Size: 3` 的 `[1]` 行：会。**（原生侧那句"原生不可能出现"不由本 lane 判。）后果面按 A 说的两点：①诊断字段取值域比原生多一个 3；②关了一条本可以留着的连接（可被用来打断连接）。

### A 的两处错误
1. **`§四 N4-A-07` 的"台架门：无"是错的**：`SelfTest.cs:55` 注册了 `C2ShortFrameNoBan`，其正文（`SelfTest.cs:1042-1061`）直接构造 `len3.Append([0xC2, 0x00, 0x03, 0xF4])` → 断言 `threw3 && !LastRejectedTooLarge && LastRejectedSize == 3 && LastRejectedHeader == 0xC2`，并另断言 `C2 00 04 05` 的"入队 + head=raw[3] + Body 空"。这正是 A 说"没有"的那一族。
2. **它也不是"新发现的缺陷"，而是已登记的 won't-fix**：组标题自陈 `"[1] reject no ban [won't-fix divergence, no client-visible diff]"`，函数注释（`:1030-1041`）写明"忠实复刻须给未初始化内存建模，不可复制 ⇒ 保留 [1] 拒"。按判定口径（只看可观察行为），差异确实存在（多关一条连接 + 一个 Size 取值），所以**六态该留在"有差"，级 P3（可观察面仅诊断字段 + 连接打断，且已知会分歧）**，但**不该以"13 条新缺陷 N4-A-07 / 台架零覆盖"的名义进下一刀清单**。

**对下一刀的影响**：不排新缺陷；若要收口，只排"两套判据合一"（把 `TryPeek*` 与 `TryRead` 的尺寸门指到同一个量），并保留 `C2ShortFrameNoBan` 现断言。

---

## §三 M3【部署位落后一整轮】—— CONFIRMED（数字全部重钉），B 的一条附带结论 REFUTED

### 尺寸 / mtime（`stat`，只读）
| 文件 | 部署位 | 仓库产物（主控基线） | 本 lane 副本产物 |
|---|---|---|---|
| `ConnectServer.Rewrite.dll` | **192,000 B / 10-26 17:31:06** | **196,608 B / 10-26 20:27:38** | 196,096 B / 22:03（同源不同路径） |
| `MuServer.Protocol.dll` | **11,776 B / 10-26 17:13:55** | **12,288 B / 10-26 20:00:14** | 12,288 B / 22:03 |
| `ConnectServer.ini` | 6,826 B / 17:22:48，md5 `1a3f28fa…` | src 与 template **同一 md5** `1a3f28fa…` | — |

**方法学警告（本 lane 的独立结论）**：**尺寸不可作为同一性判据**。副本与仓库同源同配置，产物尺寸差 512 B、md5 不同（`2d5d4cc9…` vs `a680c056…`），因为 PDB 归一化路径写进了 #Strings 堆。任何"部署 dll == 产物 dll"的断言必须用**元数据内容**或 SHA-256（同机同路径构建）来判，不能用字节数。

### 检索方法为什么可信（三种方法互证）
.NET 元数据的存储形态决定了检索词要分开选：
- 方法名/类型名在 **#Strings 堆，UTF-8、NUL 结尾** ⇒ `grep -ao "JoinLinkLoopAsync"`（B 的方法）**有效**；
- 代码里的字符串字面量在 **#US 堆，UTF-16LE** ⇒ 搜 `"JoinServer TCP connected"` 必须按 UTF-16（A 的方法）**有效**；
- 编译器为 async 方法生成的状态机 **类型名** 形如 `<JoinLinkLoopAsync>d__NN`，同样落 #Strings ⇒ 第三个独立痕迹。

本 lane 用 `System.Reflection.Metadata`（`PEReader`/`MetadataReader`）直接枚举 TypeDef / MethodDef，并扫全部方法体 IL 的 `ldstr`（`0x72` + `0x70??????` token）反查 #US 行 —— 这比字节 grep 强在：**不会假阳性**（只报代码真正引用的串），**不会因分隔符/对齐漏检**。

```
########## DEPLOYED ConnectServer.Rewrite.dll ##########
  size=192000 bytes  mtime=2026-10-26 17:31:06
  TypeDefs=94  MethodDefs=642
    METHOD MuServer.ConnectServer.ConnectServerHost::Supervise
  TYPE   MuServer.ConnectServer.UdpFrameReader
  TYPE   .<Supervise>d__63
  (scanned 635 method bodies for ldstr literals)          ← 无 JoinLink* / 无 "JoinServer TCP connected" / 无 "HWID report"

########## BUILT (repo, 20:27) ConnectServer.Rewrite.dll ##########
  size=196608 bytes  TypeDefs=97  MethodDefs=655
    METHOD MuServer.ConnectServer.ConnectServerHost::Supervise
    METHOD MuServer.ConnectServer.ConnectServerHost::get_JoinLinkConnected
    METHOD MuServer.ConnectServer.ConnectServerHost::JoinLinkLoopAsync
    METHOD MuServer.ConnectServer.ConnectServerHost::ForwardHardwareId
  TYPE   MuServer.ConnectServer.UdpFrameReader
  TYPE   .<JoinLinkLoopAsync>d__103
  TYPE   .<Supervise>d__63
    STRING [ForwardHardwareId] "[Connection] HWID report failed; JoinServer link closed"
    STRING [MoveNext] "[Connection] JoinServer TCP connected"
    STRING [MoveNext] "[Connection] JoinServer TCP unavailable: "

=== TypeDefs: deployed(-) vs built(+) ===
14a15
>   TYPE   MuServer.ConnectServer.TestJoinPeer
37a39
>   TYPE   .<JoinLinkLoopAsync>d__103
86a89
>   TYPE   .<Run>d__6
93c96
<   TYPE   .<>c__DisplayClass32_0
>   TYPE   .<>c__DisplayClass33_0
```

字节级互证（与元数据结论一致）：

```
E:/MU单机/S21/RewrittenServers/ConnectServer/ConnectServer.Rewrite.dll -> utf16-literal/utf8-method: MISS MISS 0 0
…/S21-ConnectServer/src/bin/Release/net8.0/win-x64/ConnectServer.Rewrite.dll -> utf16-literal/utf8-method: HIT HIT 1 3
```

⇒ **部署 CS dll 缺的正好是 JoinLink + TestJoinPeer 这一对（3 个 TypeDef、3 个 MethodDef），其余 33 号轮件（`Supervise`/`UdpFrameReader`/`<Supervise>d__63`）全在。A、B 的定性都对，数字由本 lane 钉死。**

### `MuServer.Protocol.dll` —— **B 的"decoder 新增 4 个 API 也落后"= REFUTED**
```
########## DEPLOYED MuServer.Protocol.dll ##########   size=11776  TypeDefs=4 MethodDefs=44
    METHOD MuServer.Protocol.MuPacketStreamDecoder::get_HasClientFacePrefix
    METHOD MuServer.Protocol.MuPacketStreamDecoder::TryPeekClientFrameSize
    METHOD MuServer.Protocol.MuPacketStreamDecoder::TryPeekClientFrameCommand
    METHOD MuServer.Protocol.MuPacketStreamDecoder::PrefixHeadByte
########## BUILT MuServer.Protocol.dll ##########      size=12288  TypeDefs=5 MethodDefs=44
    （同样 4 个 API 全在）
=== diff TypeDefs: ===
1a2
>   TYPE   MuServer.Protocol.CharacterWireLayout
```
⇒ MethodDefs **44 = 44**，4 个 GATE-01 探针 API **部署位已有**；11,776 vs 12,288 的全部差 = 未跟踪新文件 `Common/Protocol/src/CharacterWireLayout.cs`（GS/DS 线布局件，与 CS 客户端面无关）。**B 的 §七.2 序 2 里"decoder 新增的 4 个 API 也落后"必须删掉**，否则下一刀会白跑一次 Protocol 部署验证。

### 部署位 ini —— **同尺寸、同内容**
`RewrittenServers/ConnectServer/ConnectServer.ini` 与 `S21-ConnectServer/src/ConnectServer.ini`、`…/ConnectServer.ini.template` 三者 **md5 全等（`1a3f28fad20e14475ed2a390d48cda7e`，6,826 B）**，B 说的"ini 已同步"成立。相关行原文：

```
14:MaxIpConnection = 20
42:JoinServerAddress = 127.0.0.1
43:JoinServerPort = 55970
90:AntiDdosAutoBan = 1
100:RequireJoinServerForList = 1
124:MaximumPacketSize = 2048
```

**对下一刀的影响**：部署这一步（0 行代码）仍是 P1，但**验收判据要改**：不要比字节数、不要重取 Protocol 的 4 个 API，而应 (a) 元数据枚举 `JoinLinkLoopAsync/ForwardHardwareId/TestJoinPeer` 存在，(b) 同机同路径构建后的 SHA-256 比对，(c) **验收命令不要在部署位跑 `--self-test`/`--integration-test`**（见 §十二）。

---

## §四 M4【列表门是否恒关】—— 机制 CONFIRMED、部署前置 CONFIRMED、"现网 P0"改判 P1；并新增一条两 lane 都没测的缺陷

### (1) 门定义（一手原文）
`ConnectServerHost.cs:151-163`：

```csharp
    public IReadOnlyList<ServerListEntry> VisibleServers
    {
        get
        {
            if (Options.RequireJoinServerForList &&
                (!IsJoinServerOnline() || JoinServerLoad > 0x400))
            {
                return [];
            }
            return _servers.Where(s => s.Visible && IsServerOnline((ushort)s.ServerCode)).ToList();
        }
    }
```

`ConnectServerHost.cs:249-251`：

```csharp
    public bool IsJoinServerOnline() =>
        JoinLinkConnected && Interlocked.CompareExchange(ref _joinServerSeenTick, 0, 0) != 0 &&
        Environment.TickCount64 - Interlocked.CompareExchange(ref _joinServerSeenTick, 0, 0) <= HeartbeatTimeoutMs;
```

⇒ "TCP 已连 ∧ 心跳新鲜"双条件成立（A 部分 1 CONFIRMED）。F4 03 侧另有一道**独立**的 `IsJoinServerOnline()`（`ClientSession.cs:640-651`），见下面 (5)。

### (2) 部署位端口漂移（两文件原文照抄）
```
E:\MU单机\S21\RewrittenServers\ConnectServer\ConnectServer.ini:42  JoinServerAddress = 127.0.0.1
E:\MU单机\S21\RewrittenServers\ConnectServer\ConnectServer.ini:43  JoinServerPort = 55970
E:\MU单机\S21\RewrittenServers\JoinServer\JoinServer.ini:6         JoinServerPort = 55971
```
且 `S21-JoinServer/src/JoinServerOptions.cs:479 ListenPort = ini.GetInt32(section, "JoinServerPort", 55970)` → `JoinServerHost.cs:139 _listener = new TcpListener(IPAddress.Any, _options.ListenPort);` ⇒ **JS 的服务间接口头就是这一键**：拨 55970、听 55971，永不相遇。（当前 `netstat` 显示 55970/55971/44405/55557 **无人 LISTENING**，两侧都没跑。）

### (3) `AllowableIpList.txt` 缺失 + JS fail-closed
部署 JS 目录 42 个文件，**没有任何 `.txt`**（`ls "$J"/*.txt` 空）⇒ 既无 `AllowableIpList.txt` 也无 `AllowConectionManagerList.txt`。判定链一手：

```
JoinServerHost.cs:170-173   if (_ipAllowList.Count == 0)
                            {
                                _log.Warn("[IP control] AllowableIpList is empty: rejecting every inter-server connection (native fnCondition is fail-closed)");
                            }
JoinServerHost.cs:242-248   if (!(client.Client.RemoteEndPoint is IPEndPoint remote) ||
                                !_ipAllowList.IsAllowed(remote.Address.ToString()))
                            {
                                _log.Connect($"[IP control] rejected unauthorized address {client.Client.RemoteEndPoint}");
                                client.Dispose();
                                continue;
                            }
AllowConnectionManager.cs:95-101   public bool IsAllowed(string address) { … return _allowed.Count > 0 && _allowed.Contains(address); }
```
⇒ **B 指的 `:172` 是启动 Warn，真正的拒绝门在 `:243`**；"空/缺失名单 = 拒一切"成立（A/B 的事实判断对，锚点行号需订正）。

### (4) 本 lane 独立复现的 A/B（副本，端口 47710–47715 / 47798 / 47799）
JS 侧用自写 C# 桩（循环 accept + 逐帧解码）。四阶段原始输出：

```
# A：JS TCP 死（拨 47799），JS/GS UDP 心跳都新鲜（load=100 / GS20=70）
     F4 06=[c2 00 07 f4 06 00 00]                ← count=0
     F4 03=[]                                     ← 完全无回帧
     status: {"visibleServerCount": 0, "visibleServerCodes": [], "joinServerOnline": false, "joinServerLoad": 100, "liveSessions": 1}
     LOG| 22:19:51 [ServerList] JoinServer online
     LOG| 22:19:53 [ServerList] JoinServer offline            ← 心跳一直在，只因 TCP 没连上而报 offline

# B：把桩挂上 47798 ⇒ CS 拨通耗时 264 ms（本 lane 测）；心跳同 A
     F4 06=[c2 00 0b f4 06 00 01 14 00 46 00 c2 00 08 ff 01 00 00 00]     ← count=1 + 伴随帧
     F4 03=[c1 16 f4 03 31 39 32 2e 31 36 38 2e 32 30 30 2e 31 30 30 00 5d da]  ← 22 B
     status: {"visibleServerCount": 1, "visibleServerCodes": [20], "joinServerOnline": true, "joinServerLoad": 100}

# D：运行中杀掉桩 ⇒ 门关闭耗时 1174 ms（status.json 2 s 节流内的实测上界）
     F4 06=[c2 00 07 f4 06 00 00]     F4 03=[]

# E：重启桩 ⇒ 桩在 22:25:02.786 起来，CS 在 22:25:03.223 拨进（0.44 s），随后
     F4 06=[c2 00 0b …0001 1400 4600…]  F4 03=[c1 16 f4 03 …5dda]
```

⇒ A 的活体 A/B **完全复现**，且"断链即时关门 / 恢复即时开门"都拿到时间戳。A 说 ≤3.5 s、本 lane 实测 ≤0.5 s 恢复 + ≤1.3 s 关门，量级一致。

### (5) **新增：`RequireJoinServerForList = 0` 不是完整逃生阀**（A 没测，B 说错了覆盖面）
`m4-off.ini`（同死口 47799，仅把该键设 0）：

```
  C: RequireJoinServerForList=0, JS TCP down, heartbeats fresh:
     F4 06=[c2 00 0b f4 06 00 01 14 00 46 00 c2 00 08 ff 01 00 00 00]   ← 列表回来了，count=1
     F4 03=[]                                                            ← 选服仍然永久无回帧！
     status: {"visibleServerCount": 1, "visibleServerCodes": [20], "joinServerOnline": false, "joinServerLoad": 100}
```

根因：`ClientSession.cs:640-651` 的 F4 03 门**不看** `Options.RequireJoinServerForList`，无条件 `_host.IsJoinServerOnline()`。⇒ **B 的 §7.3「该键现在同时关掉 ①②③ 三门」只对 F4 06 成立**；把该键设 0 会得到"客户端看得见服务器、点进去拿不到地址"的更坏形态（比恒关更难诊断）。**"发明开关覆盖面变大了"这个说法：半对半错** —— F4 06 面确实变 3 门，F4 03 面**没变**，所以它的联调建议"不要用 0 临时放行列表"结论对、理由要改写。

### (6) 定级：P0 还是运维前置？
按口径"P0 = 阻断客户端主路径"：
- **代码层面**：门本身是按 32/33 号裁定实现的（原生事实 = 断链 count=0），不是缺陷；
- **现网层面**：部署位现在跑的是**不含 TCP 项的旧 dll**（§三元数据一手：部署 dll 无 `get_JoinLinkConnected`），且部署 `status.json` 在 17:32 记下 `joinServerOnline: true` + `visibleServerCodes [20,21]` —— 那一刻根本没有任何 TCP 链路可言 ⇒ **旧门的实际形态是 fail-open，客户端今天并不被阻断**；
- **风险层面**：一旦把新产物覆盖上去而 JS 端口/名单不动，门**立刻**恒关（本 lane 已证明该状态由 TCP 项单独导致 —— §十一突变一：删掉 `JoinLinkConnected &&` 后同一配置立刻 count=1）。

⇒ **判决：机制 CONFIRMED；应登记为「P1 部署前置 / 上线阻断项」，不是「现存 P0 故障」**。把它写成 P0 会让台账出现一条"当前没人被阻断的 P0"，并掩盖真正的缺陷来源（部署顺序 + 发明开关覆盖面），也会让 §三的 DEPLOY 这一刀被误判成"修 P0"。A 的 N4-A-02 与 D-19 的"闭合/不闭合"两说在这里同时半对：**门逻辑与原生同形（B 对），但它对运维件的依赖是新引入的单点（A 对）**。

**对下一刀的影响**：①部署步骤里加"CS/JS 端口单一权威源 + `AllowableIpList.txt` 与 CS/JS 同批 + 起服顺序 CS 拨通 JS 验收"；②把 F4 03 也纳入 `RequireJoinServerForList`（或另加一键），否则该开关永远是半阀 —— **这条是本 lane 新报的，成本 1 行，级 P3（主侧自身缺陷，发明开关语义不完整）**；③文档 §7.3 起服清单补一步。

---

## §五 M5【JS/GS 三张无界表】—— CONFIRMED，并实测放大倍数（本 lane 只判事实与后果）

### 读写点全仓穷举（`grep -rn`，含 Remove/TryRemove/Clear/TTL/上限）
```
_unregisteredInfoBlobs   →  S21-JoinServer/src/JoinServerHost.cs:99 (声明)
                             :724 (ReplayServerListAsync 全量遍历)
                             :757 (HandleServerInfoUpdate TryAdd)
                          （另两处命中在 build/js26-template-source、build/registry-red 两个历史快照目录，非生产）
                          —— 无 TryRemove / Remove / Clear / 上限 / TTL：0 命中
_joinServerInfo          →  S21-GameServer/src/GameServerHost.Monsters.cs:14 (声明)
                             S21-GameServer/src/GameServerHost.cs:5256 (_joinServerInfo[replay.IpAddress] = replay.InfoBlob)
                             S21-GameServer/src/GameServerHost.cs:5350 (台架只读枚举)
                          —— 无淘汰；同一 case 分支的 _joinServerCounts 才有 TryRemove（:5252）
```

### 语义一手
- 消费路径：CS 的 93 B `C1 5D 50` 进 JS 的唯一 handler `JoinServerHost.cs:620-621 → :737-776 HandleServerInfoUpdate`；它把 `[3..19)` 当"上报服务器的 IP"、`[19..93)` 当 74 B 服务块（`JoinProtocol.cs:1092-1104` 校验 `packet[0]==0xC1 && packet[2]==0x50 && Length>=0x5D`）。
- 表写入：`:757 _unregisteredInfoBlobs.TryAdd(ipAddress, infoBlob)`（**key = 客户端 IP 字符串**，first-seen-wins）。
- 日志放大：`:759-765` 每次 `UpdateInfo` 返回 null 打一条 `server info update from an unregistered slot` Info —— CS 的连接永不注册（`JoinLink.cs` 无 head 0x00），所以 **每条 93 B 帧一条 Info**，不是每 IP 一条。
- 广播：`:772-775 await SendToAllAsync(…, requireRegisteredCode: true)`，`SendToAllAsync`（`:2109-2131`）跳过 `ServerCode==0` 的槽 ⇒ **CS 收不到（drain 无害，A 对），但每个已注册 GS 各收一份**，GS 落 `_joinServerInfo[clientIp]`（`GameServerHost.cs:5256`）并自带注释"stored, no consumer"（`GameServerHost.Monsters.cs:14`）。
- 重放：`ReplayServerListAsync(connection)`（`:678-735`）在**每次 GS 注册**时把 `_unregisteredInfoBlobs` **全量**逐条 `BuildServerInfoBroadcast`（`:1072-1082` 恒 0x5D=93 B 帧）发给新注册者。

### 放大倍数（本 lane 实测，A/B 都只静态推断）
同一 IP 连开 3 个会话（第 2 个用不同 HWID），桩侧收到的帧：
```
22:24:49.836 FRAME len=93 hdr=c1 5d 50 ipslot=[127.0.0.1] hwid=[1234ABCD-…-ABCDEF01] tailAfterHwid=000000
22:24:52.572 FRAME len=93 hdr=c1 5d 50 ipslot=[127.0.0.1] hwid=[AAAA1111-…-DDDD4444] tailAfterHwid=000000
22:24:55.417 FRAME len=93 hdr=c1 5d 50 ipslot=[127.0.0.1] hwid=[1234ABCD-…-ABCDEF01] tailAfterHwid=000000
```
⇒ **93 B 是按"会话 × HWID 握手"发，不按 IP 去重**：同 IP 多开 / 换 HWID / 重连都会重发，且**第二个不同 HWID 也照发**。这正是 B 的 GATE-JS-01 所断言的门控缺失（原生 `0x140001cb0.c:134` 把"写 HWID"和"发 93 B"关在同一道 `type==0 && HWID 长度==0` 门内 —— 原生侧由另一 lane 判，本 lane 只确认主侧行为与该描述不符），A 的 N4-A-01 只说了"被当服务块消费"、**没量化这个倍数**。

### 量化（最坏长度）
设历史客户端 distinct IP 数 = N，会话/HWID 握手数 = S，注册 GS 数 = G（JS `MaxConnections = 400`，`JoinServerOptions.cs:225`）：

| 面 | 增长 | 单位成本 | 说明 |
|---|---|---|---|
| JS `_unregisteredInfoBlobs` | **单调 N** | key `string`（IPv4 ≈56 B、IPv6 ≈72 B）+ `byte[74]` ≈ 96 B + ConcurrentDictionary 槽/节点 ≈ 40–60 B ⇒ **≈200 B/IP** | 无任何裁剪；`TryAdd` first-seen-wins，同 IP 换 HWID 不改内容但**仍触发广播与日志** |
| JS Info 日志 | **S 条** | ≈120 B/行（GBK 落盘 + `AutoFlush`） | 每握手一行，非每 IP |
| JS→GS 广播 | **S × G 帧 × 93 B** | ≈18.6 KB/100 握手（G=2） | `SendToAllAsync` 逐 GS |
| GS `_joinServerInfo` | **单调 N**，每 GS 一份 | ≈150–200 B/IP × G | 注释自陈无消费面 |
| GS 注册风暴重放 | **每次注册 N 帧 × 93 B** | 93 B × N | `ReplayServerListAsync` 全量 |

对照 CS 侧的上限：CS 自己只有 10,000 并发槽（`DefaultConnectionSlotCount`）、每 IP 5–20 条，**但 N 与 S 是"历史累计"而非"并发"**，CS 侧没有任何键能替 JS 界住它。按 10 万 distinct IP 估：JS ≈20 MB + 每 GS ≈15–20 MB；按 100 万握手/日估：JS 日志 ≈120 MB/日 + 广播 ≈186 MB/日。**后果成立**（跨进程数据面把终端身份灌进服务器身份表，且三处都不落地淘汰）。

**边界声明**：JS/GS 属别的进程，本 lane 不提改动方案（A 的三选一 / B 的"门控搬进 RegisterHardwareId"都属 JS/CS 边界裁决轮）。**CS 侧唯一相关的排项**：`OnHardwareIdRegistered`（`ConnectServerHost.cs:1072-1078`）把 `RegisterHardwareId` 与 `ForwardHardwareId` 并列 ⇒ 若要"每 IP 一次"，改点在 CS 一行（B §七.2 序 1 的形状），**该条应排，P2**。

---

## §六 M6【CAP-01】—— CONFIRMED A（B 的"断言被忽略"REFUTED）

全仓 `CaptureOnly` 命中（CS 工程内只有 4 处）：
```
S21-ConnectServer/src/ConnectServerOptions.cs:121   // 审计 32 号 CAP-01: the old "CaptureOnly" key was removed. …（墓碑注释）
S21-ConnectServer/src/ConnectServer.ini:115         ; The old "CaptureOnly" key was REMOVED …（同）
S21-ConnectServer/src/ConnectServer.ini.template:115（同）
S21-ConnectServer/src/IntegrationSelfTest.cs:66         "CaptureOnly = 1\n" +          ← 唯一"写入"点
（其余命中属 JS/GS/DS/Chat 各自工程的同名键，与 CS 无关）
另：S21-ConnectServer/src/bin/Debug/net8.0/win-x64/ConnectServer.ini:109  CaptureOnly = 1   ← 陈旧 Debug 产物残留，非源码
```

`IntegrationSelfTest.cs:57-70` 的夹具原文（写 ini 的整个语句）：

```csharp
        File.WriteAllText(configPath,
            "[ConnectServerInfo]\n" +
            $"ConnectServerPortTCP = {port}\n" +
            $"ConnectServerPortUDP = {udpPort}\n" +
            $"JoinServerPort = {joinPeer.Port}\n" +
            $"ServerListPath = {serverListPath}\n" +
            // The auto-ban ladder is unit-tested; keep the end-to-end run
            // deterministic (the ladder bans the loopback after 5 connects).
            "AntiDdosAutoBan = 0\n" +
            "CaptureOnly = 1\n" +
            // Arms the 0x05 version gate (sub_140004B90): …
            "Version = 1.02.03\n");
```

该测试用例（`RunAsync` 的子进程协议链段）里与 ini 值有关的断言只有：`Version` 门（握手步 6/6b）、`AntiDdosAutoBan`（注释说明用它保证确定性）、`ServerListPath`（热重载步 11-12）。**没有任何一行断言 CaptureOnly**：`grep -n "CaptureOnly" IntegrationSelfTest.cs` 只命中 :66 本身；日志断言函数 `ValidateSubprocessLog`（`:503-540`）的正文只做

```csharp
            if (!Regex.IsMatch(line, @"^\d{2}:\d{2}:\d{2} \S.*$") ||
                line.Contains("[INFO]") || line.Contains("[WARN]") || line.Contains("[PACKET]"))
```

⇒ **"故意注入旧键以断言被忽略"不成立**：如果真是那个意图，就该断言"`CaptureOnly=1` 没让任何行为变成 capture-only"，而这在 CS 里连可观察面都不存在（属性已删，键无人读）。它就是一处**残留夹具噪声**。
**判决**：A 的"半修"成立 —— 但**无行为后果**（生产面无该属性，ini 解析器对未知键静默），所以严格说 CAP-01 的**代码面已闭合，只有"测试全部清理"这句声称没做到**：级 **P3，台账不符类**，不占下一刀名额，顺手删一行即可。顺带：本 lane 发现 A/B 都没提的 `src/bin/Debug/.../ConnectServer.ini:109 CaptureOnly = 1`（陈旧 Debug 产物），台账"测试全部清理"如果算上产物位就更不成立。

---

## §七 M7【自测组数的正确口径】—— 三个数钉死：54 / 63 / 61

| 量 | 值 | 一手 |
|---|---|---|
| ① 注册测试**组**数 | **54** | `sed -n '15,93p' SelfTest.cs \| grep -c "ok &= "` = 54（`SelfTest.Run` 的 `ok &=` 计数，全文件也只有这 54 处 `ok &=`） |
| ② 静态 `Report(` 调用点 | **63** | `SelfTest.cs` 55 处（定义行 `:2468` 不计）+ `SelfTest.RemainingGaps.cs` 8 处 = 63，**唯一标题也是 63 个**（每个调用点标题各不同） |
| ③ 运行 `[PASS]` 行数 | **61** | 副本实跑：`PASS=61 UNIQUE=61 FAIL=0 / SELF-TEST PASSED / exit=0`（`$SB\run\selftest-pristine.txt`） |

③与②的差 = **2 个"失败即早退"守卫**：`SelfTest.cs:360`（`VersionMismatchEnvelope`，`if (frame is null || frame.Length != 168) { Report(…, false); return false; }`）与 `SelfTest.cs:420`（`VersionMismatchFrameInvariant`，`if (frame is null) { Report(…, false); return false; }`）。绿跑时这两支不执行 ⇒ 63 − 2 = 61。
③与①的差 = **`RemainingGapRegression` 一组打 8 行**（`SelfTest.RemainingGaps.cs:9-20` 依次调 8 个 `*Regression()`，每个各 1 次 `Report`）⇒ 53 单行组 + 8 行 = 61。

⇒ **A 的两个数都对**（54 组、61 是行数），**B 的两个数也都对**（55+8=63、唯一标题 63、"与 61 的差属条件分支"）。这一条不是 A/B 冲突，而是**同一事实的两把尺**。小错一处：A §一 写 `Report()` 在 `SelfTest.cs:2469`，实际定义在 `:2468`。
**台账口径建议**：分母用 **54 组**（这是"注册了多少个可失败单元"的真答案），运行输出用 **61 行**；**"61 组"这个说法必须订正**（16/33 号与验收文档里的"61 组 PASS"是量纲错误）。

---

## §八 M8【IPv4 单栈 ⇒ `address.Length > 15` 不可达】—— CONFIRMED A / REFUTED B

代码：`ConnectServerHost.cs:120`（ctor 内）`_tcpListener = new TcpListener(IPAddress.Any, options.ConnectServerPortTcp);`；取地址两处 `ClientSession.cs:76 Address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;`、`ConnectServerHost.cs:450 IPAddress address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;`；判据 `ConnectServerHost.JoinLink.cs:52-53`。

活体（CS 在 47712 监听，本 lane 显式用 `AddressFamily.InterNetworkV6` 的客户端）：
```
  v6 client -> ::ffff:127.0.0.1:47712 FAILED: Connect 失败: … [::ffff:127.0.0.1]:47712
  v6 client -> [::1]:47712             FAILED: Connect 失败: … [::1]:47712
  listener address family on 47712: 0.0.0.0/
```
⇒ IPv6 客户端**根本连不进来**（连 TCP 握手都过不了），不存在"连进来之后 HWID 被静默丢弃"这条路径；`RemoteEndPoint` 只可能是 `InterNetwork`，`Address.ToString()` 最长就是 `255.255.255.255` = 15 字符（IPv4-mapped/6to4 之类形态在 AF_INET 接受链上取不到，因为 accepted socket 的家族继承监听 socket）。

**判决**：`if (address.Length > 15) return;` 是**生产不可达死分支**（A 对）。B 的 `ADDR-JS-01`「仅 IPv6 可达 · 主侧丢帧 vs 原生截断」**在现网形态下不可达**，不应排修复；真正该记的是另一条事实：**这套 CS 没有 IPv6 接入面**（IPv6-only 客户端连不上），这条属"接入能力"议题，与 HWID 转发无关，且原生侧行为不归本 lane 判。
**影响**：把 B 的 §七.2 序 6 的第 ②项（2→3 行改截断写入）**划掉**；若要留，只留"将来若改 DualMode 监听则必须先处理该分支"的注释级提醒。

---

## §九 M9【LOG-01 聚合表 + AntiDdos 并发】—— 拆两半：表泄漏 CONFIRMED，并发梯子 REFUTED

### `_rejectBursts`（A 的 N4-A-08，P3）—— CONFIRMED
全仓 4 个触点，**无 Remove/Clear**：
```
ConnectServerHost.cs:79    private readonly Dictionary<IPAddress, (long WindowStart, int Count)> _rejectBursts = [];
:545 lock (_rejectBursts)  :547 TryGetValue  :549 _rejectBursts[address] = (now, 1)  :562 = (now, 1)  :567 = (burst.WindowStart, burst.Count + 1)
Dispose（:1130-1197）—— 全文不触及 _rejectBursts
```
⇒ 每个"至少被拒绝过一次"的源 IP 永久驻留。记账需要完成 TCP 握手（`Admit` 在 accept 之后），故增长慢、单条约百字节；**P3 恰当**。台架 `RejectLogAggregated`（`SelfTest.cs:1984`）只断言"5 拒 → 1 Warn"，不断言表大小 ⇒ A 的"半覆盖"对。

### `AntiDdosGuard` 并发（A 的 N4-A-10）—— **A 的因果链 REFUTED**
（注：任务书把这条写成"P2"，A-current.md `:114` 原文实为 **P3**；本节按 P3 判。）

无锁读改写：**是** —— `PerIpRecord`（`AntiDdosGuard.cs:12-41`）是普通可变类，`Admit`（`:195-243`）、`NoteViolation`（`:287-297`）、`RegisterHardwareId`（`:260-272`）、`DumpConnection`（`:300-312`）全部裸改字段，`_records` 只是 `ConcurrentDictionary` 容器。

**但 A 断言的后果（"同 IP 并发首见双双放行且都不自增 ⇒ 梯子比原生更晚触发"）在生产路径不可达**，因为 `Admit` 只有一个调用点且它在单线程环里：
```
ConnectServerHost.cs:459   if (!_antiDdos.Admit(address, out string banReason))     ← 全仓唯一生产调用点
ConnectServerHost.cs:431       Admit(client, token);                                 ← AcceptLoopAsync 内同步调用
ConnectServerHost.cs:387       client = await _tcpListener.AcceptTcpClientAsync(token)  ← 单线程 while 循环
```
两次实跑对照（同一份 AntiDdosGuard 代码）：

1. **绕过 accept 环、64 路并发直接调 `Admit`**（internals 探针 `$SB\probes\CsProbe`，mode 1）：
```
== mode 1: AntiDdosGuard.Admit called by 64 parallel threads, ONE fresh IP ==
  parallel admissions      = 13 / 64
  distinct records         = 1
  reason histogram         = REFUSE:hard ban (type 4, auto-ban ladder (count>=5, strike>=5)) x41,
                             REFUSE:hard ban (type 4, ) x2, ADMIT x13, REFUSE:auto-ban ladder x8
```
⇒ 竞争形状确实存在（串行只应放行 5 条，实放 13 条），且 `REFUSE:hard ban (type 4, )`（**BanSource 为空**）是"Type 与 BanSource 两个字段非原子写"的一手痕迹。

2. **真实 host、12 路并发客户端（走生产 accept 环）**（mode 2）：
```
== mode 2: real host on TCP 17929, 12 parallel sockets, 3B prefix held ==
  NO-GREETING(accept-refused) x8
  ADMITTED+3B-HELD x4
  SessionCount(status) = 4   live 3B-prefix holders = 4
22:29:02 antiddos: refusing 127.0.0.1: auto-ban ladder
```
⇒ 加上 readiness 探测那 1 条，**恰好 5 条放行、第 6 条起全拒** = 串行预测值，**没有双短路、没有计数停滞**。

**判决**：N4-A-10 的两条后果里，① 生产不可达（REFUTED）；②"`count/strike` 读改写丢失"同样不可达（`Admit` 单线程 ⇒ count/strike 只有一个写者）。**真正可达的只剩一条**：accept 线程写 `record.Type`（梯子 →4）与**会话线程**写 `record.Type`（`RegisterHardwareId` →1 / `NoteViolation` →3/4）跨线程竞争 ⇒ 一次自动封禁可以被随后完成的 HWID 登记降级成 type 1（`RegisterHardwareId` 的 `record.Type == 0` 检查与赋值也不是原子的）。窗口极小、方向偏"少封"，**定级 P3（并发形状缺陷 + 无台架），不该按 A 写的"梯子比原生更晚"进 P2**。
**台架面**：`AntiDdosLadderThroughAdmit`（`SelfTest.cs:2059-2081`）确实是**单线程串行** `for (int i = 2; i <= 5; i++) pass &= harness.Host.AntiDdos.Admit(address, out _);` ⇒ A 对；但补一条 A 没说的：该组**绕过 accept 环直接调 guard**，测的是生产不存在的调用形态，而 accept 环的串行性本身无门。若将来要修（把记录改不可变快照/加每 IP 锁），这条突变现在会红（删 `FreshInsert` 短路 ⇒ 第 5 次就封 ⇒ 红），所以**别把"无覆盖"写成"改了不红"**：梯子语义有门，并发面无门。

---

## §十 M10【入站 `MaximumPacketSize` 可配 0x2400 vs 出站硬 0x800】—— CONFIRMED（A 的 N4-A-12，级 P3 恰当）

代码一手：
```
ConnectServerOptions.cs:270   MaximumPacketSize = Math.Clamp(ini.GetInt32(section, "MaximumPacketSize", 0x800), 4, 0x2400),
ClientSession.cs:20            private const int MaximumOutboundPacketSize = 0x800;
ClientSession.cs:242           if (declaredSize < 3 || declaredSize > _host.Options.MaximumPacketSize)      ← 入站用 Options
ClientSession.cs:570           if (payloadLen > MaximumOutboundPacketSize) → return null                     ← F4 06 构造前预判，用常量
ClientSession.cs:695           if (packet.Length > MaximumOutboundPacketSize)                                ← 通用出站门，用常量
```
⇒ **两门不同源**，`MaximumPacketSize` 只移动入站门。

活体（`maxsize.ini` 写 9216 vs `gate.ini` 默认）：
```
[MaximumPacketSize=9216] inbound declared 2049: closed=False closeMs=-1
[MaximumPacketSize=9216] inbound declared 2048: closed=False closeMs=-1
[MaximumPacketSize default (2048)] inbound declared 2049: closed=True closeMs=33
      LOG| 22:18:07 [SocketManager] [2] Protocol size error (Index: 0, Header: c2, Size: 2049, Head: 5)  [ipaddrs:127.0.0.1][HWID:none]
[MaximumPacketSize default (2048)] inbound declared 2048: closed=False closeMs=-1
```
⇒ ini 写 9216 时主侧**真的接受 0x801~0x2400 的入站帧**（无日志、无关线），而 2048 配置下同一帧被 `[2]` 拒并关线。出站侧不受该键影响（常量），所以配置放宽后会出现"收得下 2 KB 的入站、发不出 2 KB 的 F4 06"的不对称（`TryBuildServerListPacket` 仍在 510 条上限处拒发并打 `Max msg size (Type: 1 …)`）。

随盘 ini 现值原文（两处一致）：`S21-ConnectServer/src/ConnectServer.ini:124` 与 `RewrittenServers/ConnectServer/ConnectServer.ini:124` 均为 `MaximumPacketSize = 2048` ⇒ **现网不触发**，属"配置可偏离"的扩展面。原生有无此键由另一 lane 判；本 lane 只确认"主侧有这个可配面、代码里两门不同源"。
**影响**：A 定 **P3** 恰当，且它不是"缺陷"而是"扩展面没收口"。排法：要么删键（若原生无此键），要么让入站门也指常量并在 ini 注释写明"不改协议门"。**不要按 A 顺手改 decoder** —— decoder 的 `maximumPacketSize` 默认 0x2400 也被 JS/GS/DS 复用（`MuPacketStreamDecoder.cs:24`），改默认值会波及其它进程。

---

## §十一 M11【JoinLink 台架覆盖：哪些面改坏不红】—— CONFIRMED（含本 lane 两次突变实验）

### ① 逐条 grep（CS 自带两套台架对 JoinLink 的全部断言面）
```
grep -n "93|0x5D|0x5d|JoinLink|joinPeer|TestJoinPeer" SelfTest.cs IntegrationSelfTest.cs
  SelfTest.cs:2182         private readonly TestJoinPeer _joinPeer = new();
  SelfTest.cs:2206         JoinServerPort = _joinPeer.Port,
  SelfTest.cs:2224         if (!WaitFor(() => Host.JoinLinkConnected)) throw new TimeoutException("test JS TCP link");
  SelfTest.cs:2354         _joinPeer.Dispose();
  IntegrationSelfTest.cs:44/61   using var joinPeer = new TestJoinPeer();  /  $"JoinServerPort = {joinPeer.Port}\n"
  IntegrationSelfTest.cs:285/298 using var joinPeer = new TestJoinPeer();  /  JoinServerPort = joinPeer.Port,
grep -rn "0x50" SelfTest.cs IntegrationSelfTest.cs   → 0 命中
```
⇒ CS 自带台架**没有任何一条**关于 93 B 帧内容 / IP 槽 `[3..19)` / HWID 尾 3 字节 / 重连周期 / 失败日志条数 / 临界区阻塞 / `address>15` 支 / `_joinLink` 生命周期的断言。A 的 §五 十条表逐条对上（①间接强门、②~⑩无门）。真正的 93 B / 双条件门断言只活在 **`Common/CrossServer.Tests/Program.cs:217-256 CheckConnectLink`**：
```
:245-247  Check(report.Length == 93 && report[2] == 0x50 && ASCII.GetString(report, 19, hwid.Length) == hwid, "CS HWID handshake produces a real 93-byte JS service report");
:249-250  js.Stop(); peer.Dispose(); await Until(() => !host.JoinLinkConnected, cts.Token);
          Check(host.VisibleServers.Count == 0, "fresh UDP heartbeat cannot bypass a disconnected JS TCP link");
:251-253  重新 accept ⇒ VisibleServers.Count == 1
```
⇒ ②那一条**确实有外部门**（删 `JoinLinkConnected` 会让 `CheckConnectLink` 红），但**它不在 CS 的门里**：`Common/CrossServer.Tests/run.ps1` 把 `cross` 与 `cs-self` 并列为不同 case，跑不跑由调用者决定。A 说"CS 的台架测不到"成立，B 说"该门已闭合"只在"把 CrossServer.Tests 也算进 CS 门"的口径下成立 —— **两 lane 说的不是同一件事**，需按"进程自带门 / 跨仓门"分开登记。

### ② `TestJoinPeer.cs` 全文（26 行）—— "只 accept 一次" CONFIRMED
```
10    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
14    public TestJoinPeer() { _listener.Start(); _run = Run(); }
15    private async Task Run()
16    {
17        try
18        {
19            using var client = await _listener.AcceptTcpClientAsync(_cts.Token);   ← 唯一一次
20            byte[] bytes = new byte[4096];
21            while (await client.GetStream().ReadAsync(bytes, _cts.Token) != 0) { }
22        }
23        catch (Exception error) when (_cts.IsCancellationRequested && …) { }
24    }
```
⇒ 无 accept 循环、无重连接受。CS 一旦断线重拨，第二跳只进 OS backlog、永不被 accept ⇒ 该桩**结构上无法表达"链路丢失→恢复"**（B 说"93 B 内容 / 断链关门由 CheckConnectLink 把关"正是承认了这一点）。

### ③ `SelfTest.cs:2224` 的隐性强门 —— CONFIRMED
`HostHarness` 在 `runLoops:true` 时 `WaitFor(() => Host.JoinLinkConnected)`，超时抛 `TimeoutException("test JS TCP link")`。本 lane 把拨号件从部署位对照到副本全部跑通可见：所有列表类组（`ServerListFilterFourGates` / `JoinServerBusyBoundary` / `HotReloadKeepsHeartbeat` / `StatusFileRefreshed` / `C2WrappedRequestsStaySilent` / `WhitelistGateBeforeFullFrame` / `RemainingGaps` 里的 4 组…）都经 `HostHarness.Start(…, runLoops: true)` ⇒ **拨号坏 = 成片红**，副作用是"所有列表类测试硬依赖这条链"。A 的判断对，且这是**当前 CS 台架对 JoinLink 唯一的实质保护**。

### ④ 突变实验（本 lane 真的在副本上删了两次）

**突变一：删 `ConnectServerHost.cs:250` 的 `JoinLinkConnected &&`**

改后（副本）：
```csharp
    public bool IsJoinServerOnline() =>
        Interlocked.CompareExchange(ref _joinServerSeenTick, 0, 0) != 0 &&
        Environment.TickCount64 - … <= HeartbeatTimeoutMs;
```
构建 0 警 0 错 → 两套台架：
```
SELFTEST exit=0  PASS=61  FAIL=0  → SELF-TEST PASSED
INTTEST  exit=0  PASS=8   FAIL=0  → INTEGRATION-TEST PASSED
```
并且证明这个产物**确实行为不同**（同一 m4-down 配置：JS TCP 死、心跳新鲜）：
```
  MUTATED build, JS TCP DOWN, F4 06 = [c2 00 0b f4 06 00 01 14 00 46 00 c2 00 08 ff 01 00 00 00]   ← 原为 count=0
  MUTATED build, JS TCP DOWN, F4 03 = [c1 16 f4 03 31 39 32 … 5d da]                                 ← 原为无回帧
  status: {"visibleServerCount": 1, "joinServerOnline": true, …}
```
⇒ **A 的说法逐字成立：删掉 TCP 门项，CS 自带 61 条全绿、集成 8 条全绿、exit 0。**（唯一会红的是 `Common/CrossServer.Tests/Program.cs:250`。）

**突变二：删 decoder 的"等 sub"支（`MuPacketStreamDecoder.cs:108-111` 的 `return false` → `return true`）**
```
SELFTEST exit=0 PASS=61 ; INTTEST exit=0 PASS=8   （0 警 0 错）
```
而活体证明该突变**杀掉合法分片客户端**（真实客户端的 `C1 04 F4` + `06` 两段写）：
```
突变产物：try#1..#3 split-frame F4 06 -> closed=True reply=[]
          LOG| [SocketManager] invalid packet (Index: 0, Header: f4,subhead: 0)   ×3
复原后  ：try#1..#3 split-frame F4 06 -> closed=False reply=[c2 00 07 f4 06 00 00]  ×3
```
⇒ **M1 的等待支同样是"改坏不红"**，且它的危害不是"占槽"，而是**打断合法客户端的正常分片帧**。这条比 A 原本的 N4-A-06 描述更值得排（A 只算了占槽）。

**对下一刀的影响**：JoinLink 面必须补的门至少两条 —— (a) 3 B 前缀不关门 / 合法分片必须活；(b) `JoinLinkConnected=false ∧ 心跳新鲜 ⇒ 空列表`。前者可在 decoder 单元层做（零 socket），后者若要在 CS 自带门里做，得先把 `TestJoinPeer` 改成循环 accept 或加一个"可主动断链的桩"钩子。CS 侧门 + 跨仓门**要分别登记**，否则"闭合"与"零覆盖"会像本轮这样各说各话。

---

## §十二 M12【测试码同 assembly 出货 + 部署位被测试污染】—— CONFIRMED

1. **csproj 无排除**（全文 15 行已回读）：`MuServer.ConnectServer.csproj` 无 `Compile Remove`、无 `EnableDefaultCompileItems=false` ⇒ SDK 默认 glob 把 `src/**/*.cs` 全编进 `ConnectServer.Rewrite.dll`。字节层面互证：部署/构建 dll 的 TypeDef 清单里**有** `MuServer.ConnectServer.TestJoinPeer`、`SelfTest`、`IntegrationSelfTest`（`MdProbe` 输出里的 `METHOD MuServer.ConnectServer.SelfTest::JoinServerBusyBoundary`、`…::IntegrationSelfTest::InjectJoinServerHeartbeat`）。测试面 3,948 行 vs 生产面 3,750 行（本 lane `wc -l` 复算与 B 的 §六.1#10 一致）。
2. **`InternalsVisibleTo` 未签名 —— 本 lane 直接验证**：`AssemblyInfo.CrossServer.cs:2 [assembly: InternalsVisibleTo("MuServer.CrossServer.Tests")]`。副本里新建的探针工程**只写 AssemblyName=`MuServer.CrossServer.Tests`、无任何公钥**，就编译并运行了 `ConnectServerHost` / `AntiDdosGuard` / `ConnectServerOptions` / `ServerLog` 的 internal 面（§九 mode 1/mode 2 的输出即产物）。⇒ "任何同名未签名程序集可拿到全部 internal 面"**实证成立**（顺带也说明 `Common/CrossServer.Tests` 的依赖形状正是靠这个门活着的）。
3. **部署位残留（只读核对）**：
```
RewrittenServers/ConnectServer/runtime/status.json:
{ "running": false, "pid": 33588, "tcpPort": 4951, "udpPort": 4952, "udpListening": false,
  "visibleServerCount": 2, "visibleServerCodes": [20, 21], "joinServerOnline": true, "joinServerLoad": 16,
  "liveSessions": 0, "tracks": 3, "startedAt": "2026-10-26T09:32:17Z", "updatedAt": "2026-10-26T09:32:27Z", "stoppedAt": "…09:32:27Z" }
RewrittenServers/ConnectServer/LOG/2026-10-26.txt 尾部：
17:32:17 rewrite: UDP heartbeat listener on :4952
17:32:27 rewrite: ServerList.dat changed on disk, reloading (C:\Users\apple\AppData\Local\Temp\cs_inttest_b911696b7be1406e9e68769f87ece4d7\ServerList.dat)
17:32:27 [SocketManager] [2] Protocol size error (Index: 0, Header: c2, Size: 2049, Head: 0)  …
17:32:27 decoder: receive buffer exceeded 2x packet limit (Index: 0, buffered: 9416) - closing.
17:32:27 antiddos: refusing 127.0.0.2: hard ban (type 4, CSocketManager::DataRecv:333)
17:32:27 Graceful stop requested by local control panel.
PACKET_LOG/2026-10-26.txt 尾部：C-> 127.0.0.1: ServerListResponse (C2 F4 06) count=2. / disconnect 127.0.0.2 …
```
⇒ `tcpPort/udpPort = 4951/4952`（`IntegrationSelfTest.GetFreePort()` 的临时口，非配置 44405/55557）、`visibleServerCodes [20,21]`（host-matrix 夹具 19 HIDE/20/21 SHOW/22 未心跳 的精确结果）、日志尾段整段是 `cs_inttest_*` 会话 ⇒ **确认是 `--integration-test` 从部署位跑出来的残留**，而不是生产会话。
4. **机制一手**（为什么会污染）：`Program.cs:64 using var log = new ServerLog(AppContext.BaseDirectory);`（`--config` 只改 ini 路径，`:51-53`；没有任何 `--log-root`），`ServerLog.cs:46-49` 在 `baseDirectory` 下建 `LOG/`+`PACKET_LOG/`，`ConnectServerHost.cs:1023 string runtimeDir = Path.Combine(Log.BaseDirectory, "runtime");`，且 `IntegrationSelfTest.cs:88` 干脆把断言用的 logPath 也指到 `assemblyDir`、`:230 StopGracefully(process, assemblyDir)` 往 `assemblyDir/runtime` 写 `stop.request`。**⇒ 从部署位跑任一测试模式都会写生产 LOG/PACKET_LOG/runtime/status.json 并覆盖 status.json。**
5. **附带推翻 B 的一条验收建议**：B §七.2 序 2 把验收写成"…；在部署位跑 `--self-test`/`--integration-test`"。按本节第 4 点，这条**本身会再污染一次生产目录**，必须改成"在构建产物目录跑，或在部署位跑之前先把日志根指到临时目录（需要新增 `--log-root`）"。

**定级**：A 的 P3 恰当（非阻断、纯运维卫生 + internals 面），但**第 4 项（测试写生产日志根）应单列并优先**：它是 STATUS-01 产出的正确性问题（外部监控读到测试态），修一个 `--log-root` 就够，成本 3–5 行。

---

## §十三 我推翻/修正的东西汇总

**推翻 A（A-current.md）**
1. **N4-A-06 的定级与攻击面数学**（P2 → P3）：`每人 3 B × 10,000 槽` 不成立。真实上界 = **每 IP 5 条**（AutoBan 梯子在 16 号 §六/`AntiDdosGuard.cs:230-243` 的第 6 条封），要打满 10,000 槽需 2,000 个真握手主机；`MaxIpConnection=20` 在此**不是**约束项。
2. **N4-A-07 的"台架门：无"**：`SelfTest.cs:55` 的 `C2ShortFrameNoBan` 正是 `C2 00 03 …` 这一族并断言 `LastRejectedSize == 3`；A 的"32 号 §6.4-1 改坏必红不成立"在该族上**不成立**（只有 3 B 前缀那一支确实无门，本 lane 用突变二补证了）。且该行为是台架标题自陈的 **won't-fix**，不该以"新缺陷"名义进清单。
3. **N4-A-10 的并发后果**：`Admit` 全仓唯一生产调用点在**单线程** `AcceptLoopAsync` 内 ⇒ "并发首见双双放行 ⇒ 梯子比原生更晚" **生产不可达**（12 路并发客户端实测恰 5 放行，与串行预测一致；绕过 accept 环才出 13）。可保留的只有"跨线程写 `Type` 可把自动封禁降级"这一小条。另：任务书引的"N4-A-10 P2"与 A 原文 **P3** 不符。
4. **N4-A-04 的频率数字**：A 实测"11 条 / 33 s ≈ 1 条/秒 ⇒ 86,400 行/日、约 5 MB/日"。本 lane 同一 setup 实测 **60 s 内 20 条 = 1 条/3.0 s**（时间戳逐 3 s 一格），根因是一次 refused connect 在本机耗时 **2,037–2,088 ms**（两次独立测量），加 `Task.Delay(1000)` = 3 s 周期 ⇒ **≈28,800 行/日**，A 的日量高估 3 倍，其"重拨频率是原生的 4~7 倍"也随之反噬（实测比原生 2 s **更慢**）。
5. **N4-A-02 的 P0 定性**：部署位当前跑的是**不含 TCP 门项的旧 dll**，且旧件在 17:32 亲自写下 `joinServerOnline: true` + 列表非空 ⇒ **"门恒关"今天是 fail-open 而非恒关**，该条是 P1 上线前置/阻断风险，不是现存 P0。
6. **§三疑点 6 里的一处引用**：JS fail-closed 的**执行门在 `JoinServerHost.cs:243`**（`:170-173` 只是启动 Warn），锚点要订正。
7. **小处**：`Report()` 定义行是 `SelfTest.cs:2468`（A 写 2469）。

**推翻 B（B-multiseason.md）**
1. **§七.2 序 2「`MuServer.Protocol.dll` 里 decoder 新增的 4 个 API 也落后」= REFUTED**：部署位 11,776 B 的 Protocol dll **MethodDefs 44 = 44**，`HasClientFacePrefix/TryPeekClientFrameSize/TryPeekClientFrameCommand/PrefixHeadByte` 四个全在；与 12,288 B 产物的唯一 TypeDef 差是 `MuServer.Protocol.CharacterWireLayout`（未跟踪新文件，与 CS 客户端面无关）。这条会让下一刀白做一次 Protocol 部署验证。
2. **CAP-01「注入旧键以断言『被忽略』」= REFUTED**：`IntegrationSelfTest.cs:66` 是全文件唯一命中，无任何断言；`ValidateSubprocessLog` 只校验行格式。
3. **D-19/§〇 的「F4 门四门齐 ⇒ 一致/闭合」在部署面不闭合**：门逻辑同形这点 B 对（本 lane 也确认原生事实的合取语义无法由主侧证伪），但 B 把一个"由对端两个运维件决定的新硬依赖"记成闭合，掩盖了 M4 的上线前置。
4. **§7.3「`RequireJoinServerForList` 现在同时关掉 ①②③ 三门」只对 F4 06 成立**：F4 03（`ClientSession.cs:640-651`）**不看该键**，实测该键设 0 后 `F4 06 count=1` 而 `F4 03` 依旧无回帧 ⇒ "临时放行列表"其实会把用户卡在选服那一步。B 的"该开关覆盖面变大了一格"需按两脸分别表述。
5. **ADDR-JS-01（IPv6 静默丢帧，P3）= REFUTED**：IPv6 客户端在 TCP 层就被拒（`::ffff:127.0.0.1` / `[::1]` 两式实测 FAILED），不存在可达的丢帧路径；B 的 §七.2 序 6 第②项应删。
6. **CADENCE-JS-01「主侧 1 s、频率为原生 2 倍」= 数字错**：主侧实测 **3.0 s/条**（1 s 固定延迟 + ~2 s refused connect 成本），比原生历史日志的 2 s 节拍**更慢**，不是更快；"硬编码 1 s 无退避"这个代码事实成立（`JoinLink.cs:43`），但据此得出的倍数结论要撤。
7. **「在部署位跑 `--self-test`/`--integration-test`」作为验收步骤**：本身会污染生产 LOG/status.json（本 lane 在部署位读到的正是它的残留）。

**两 lane 都没说、本 lane 新报的**（都是一手）
- **N5-C2-01（P2，CS 一行）**：93 B 转发**按会话/按 HWID 握手**发，不按 IP 去重，实测同 IP 3 会话 = 3 帧、第二个不同 HWID 照发 ⇒ JS 侧存储/广播/日志三重放大（B 静态推断到这一层，本 lane 给出实测量）。
- **N5-C2-02（P3，CS 一行）**：`RequireJoinServerForList=0` 不覆盖 F4 03 ⇒ 发明开关只有半张脸（见上）。
- **N5-C2-03（P3，台架）**：突变二证明"等 sub"支被删后**合法分片客户端被全杀**而 61+8 全绿 ⇒ 分片韧性零覆盖（比占槽问题更实际）。
- **N5-C2-04（P3，诊断）**：链路 flap 时 `[ServerList] JoinServer online/offline` 会由 **TCP 项单独触发**（`m4.out` 的 `22:19:51 online` → `22:19:53 offline`，心跳从未断），而 `first` 判据（`_joinServerSeenTick != 0`）让后续恢复不再打 online ⇒ online/offline 日志配对统计系统性失真（A 的 N4-A-09 只讲了心跳过期这一触发源，本 lane 给出第二个触发源与实测行）。
- **方法学**：dll 字节数**不可**作部署同一性判据（本 lane 同源副本差 512 B / md5 不同）；部署同一性请用 ECMA-335 元数据枚举或同机同路径 SHA-256。

---

## §十四 我没能证实 / 证伪的 + 具体下一步

| # | 未决项 | 现状 | 下一步查法（可执行） |
|---|---|---|---|
| 1 | **JS 侧对本 lane 灌入的 93 B 到底怎么落地** | 只判了 CS 侧"每会话 1 帧"与 JS/GS 三张表无淘汰的**代码事实**；**没有真跑 JS**（JS 属另一进程/另一轮边界），所以"每 IP ≈200 B、每握手 1 条 Info + G 帧广播"的字节量是**静态估算**，不是实测 | 在 `$SB` 里把 `S21-JoinServer/src/*.cs` 也整目录复制（同 M4 手法），用真 JS + 真 GS 各起一份在 477xx，跑 100 次同 IP HWID 握手，读 JS 的 `status.json`/`_unregisteredInfoBlobs.Count` 与 GS 的 `JoinServerServerInfo.Count`（两处都有 internal getter/bench 面）⇒ 一次实验即可把 §五 的估算换成实测斜率 |
| 2 | **`N4-A-05` convoy（持锁同步 `Write` + `SendTimeout=1000`）** | 代码事实确认（`JoinLink.cs:56-59` 锁内 `Write`），但**未能用台架放大到可观察**：循环上单次写只有 93 B，要把 TCP 发送缓冲填满需 ≈700 条以上，而 `MaxIpConnection=20` + 梯子 5 条封 IP 使"同时有很多条会话"在副本里造不出来 | 用 `--noread` 模式的 JsStub（已写好，`$SB\tools\JsStub`，accept 后永不读）+ 临时把 `MaxIpConnection` 提到 10000 且 `UseControlIP=0`、`AntiDdosAutoBan=0`，从 127.0.0.x 多源地址（本机加环回别名）开 700+ 会话触发窗口满 ⇒ 量第 M 条会话 `LogHardwareId` 的耗时。**若仍不可复现，就把该条从"P2 convoy"降级为"设计差（无待发队列）"** |
| 3 | **JS 是否会在链上给 CS 回帧（INGRESS-JS-01 的现实危害）** | 主侧只排空不解析（`JoinLink.cs:29-30`）确认；但 `SendToAllAsync(requireRegisteredCode:true)` 会跳过 `ServerCode==0` 的槽（`:2118-2121` 一手），CS 又从不注册 ⇒ **重写侧结构上零反向流量**，"垃圾字节让门该关不关"只在"JS 实现漂移"前提下才成立 | 让 JsStub 主动向 CS 回 `C1 02 …` / 非 C1C2 垃圾，断言 `JoinLinkConnected` 是否变 0（预测：不变，主侧更宽）。5 分钟即可给 B 的 §二.3 INGRESS-JS-01 一个"现实可达 / 仅理论可达"的定级 |
| 4 | **部署位端口漂移的历史成因（55971 是不是 A/B 期留的）** | 只核实现状（两行 ini 原文照抄）。B 引 `S21-JoinServer/docs/JoinServer_分发器取证记录_2026-09-16.md:326` 等两条文档作解释，本 lane 未复核该出处 | 读那两条 docs 的原文，确认 55971 是否被显式记为"避开原生 55970"；若是，M4 的处置就写成"部署件端口对齐"而不是"配置错误" |
| 5 | **原生侧一切**（`0x140010280.c` 的 `default:` 是否真不看 sub、`Size:3` 是否原生不可能、`0x140001cb0.c:134` 的每 IP 门控、原生 2 s 节拍归属哪条链） | **本 lane 一律未判**，只在"与另一 lane 的伪码描述一致"的假设上给主侧定级 | 归原生 lane。若那边的结论变了，受影响的只有 M1 的行为差判定与 M5 的"每 IP 一次"目标语义 |
| 6 | **`Common/CrossServer.Tests` 本轮是否真的绿** | 未跑（它要一起构建 GS/DS/EXDS/JS/CS 五个工程，且 `CheckConnectLink` 之外还有 12 个跨仓 case）。我只静态确认了它的 `:249-250` 会在突变一下变红 | 由主控跑一次 `Common/CrossServer.Tests/run.ps1`（会写 `build/xsv-final/*`，属仓库产物位、非部署位），把"跨仓门"与"进程自带门"两级状态一起入台账 |
| 7 | **B 的 §6.1 十条台账回填 / §二 六态 78/112 等计数** | 未复核（属台账一致性与原生六态，不在本 lane 边界） | 归台账 lane；本 lane 只交出 §〇 表里 12 条的主侧现值 |
| 8 | **`AntiDdosGuard` 跨线程写 `Type` 把自动封禁降级**（§九 保留的那半） | 代码路径确认（`:241` vs `:267`/`:290`），**未复现**（窗口是微秒级，纯随机跑很难撞上，且不该为验证缺陷去改代码时序） | 若要把这半条钉成"可观察缺陷"：加 `AntiDdosGuard` 内部注入点（`internal Action<PerIpRecord>? RaceHook`）在副本里做 A/B；否则按"潜在形状缺陷、无实测危害"入不动清单 |

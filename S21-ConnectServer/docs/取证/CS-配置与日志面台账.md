# CS 配置键面与日志文案面台账（原生 ConnectServerU.exe ↔ S21-ConnectServer/src）

> 语料：`dump/ConnectServerU.exe`（19,098,112 B，Themida 脱壳版，PDB 路径
> `D:\GitHub\MuOnline-MultiVersion\SourceCode\eMU\ConnectServer\x64\Release_EX2102\ConnectServer.pdb`）；
> 我方实现 `S21-ConnectServer/src/*.cs`（工作区当前状态，行号会随并行改动漂移）；
> 随盘 ini 副本 `S20 取证材料（未随仓分发）/vm_output/MU-S20.2-3_VM_READY_2026-07-20/ConnectServer/ConnectServer.ini`。
> 全程只读，未运行任何 `dump/*.exe`。
> ★ **2026-11-04 迁移注记**:本册由 `_功能面对照/connect/` 迁入 `S21-ConnectServer/docs/取证/`;行号按写作时点,引用现值以源码为准(32 号 §8.10 的过期清单见 docs/缺口台账/前轮审计归档 §二 2.4)。

## 方法与可复现命令

二进制里所有日志/键名字面量集中在同一段（文件偏移 0x19000，raw==RVA，即 VA = `0x140000000 + offset`）：

```bash
python - <<'EOF'
import re
d=open('dump/ConnectServerU.exe','rb').read()
s=d[0x19000:0x19000+0x90bc]
for m in re.finditer(rb'[\x20-\x7e][\x20-\x7e]*', s):
    t=m.group().decode('ascii')
    if len(t)>=4: print(f'{0x19000+m.start():#08x}\t{t}')
EOF
```

三条辅助结论（已实测）：

1. **ini 只按 ANSI 读**。导入表里只有 `GetPrivateProfileIntA`（RVA 0x1234eab）与
   `GetPrivateProfileStringA`（0x1234ec3），**没有 `...W` 版本**。段内那 12 条 UTF-16
   副本（0x1c798 起 `alnum/alpha/...`）是 `std::regex` 的宽字符类名，与配置无关。
   → 键名不存在宽字符变体，全表以 ASCII 字面量为准。
2. **键名的静态 xref 全部丢失**。用 `lea reg,[rip+disp32]` 全段扫描（11 条
   `[\x48\x4c]\x8d[\x05\x0d\x15\x1d\x25\x2d\x35\x3d]` 形态）能命中全部 108 处日志串引用，
   但 `CustomerName`/`ConnectServerInfo`/`AntiDDosLogs` 等键名 **0 命中** —— 配置装载器落在
   `.themida`（VA 0x7b4000 起）虚拟化区，静态不可达。故"键名 → 行为"只能靠
   **字面量相邻顺序 + 随盘 ini + 相邻全局开关的 `cmp ...,1`** 三方交叉推断，下文逐条标注置信度。
3. **没有 ODBC / 没有 HTTP**。导入表 `gdi32 / kernel32 / msvcp140 / rpcrt4 / user32 /
   vcruntime140 / vcruntime140_1 / ws2_32 / ucrtbase / dbghelp`，**无 odbc32、无 sqlext32、
   无 wininet、无 winhttp**。这是"DB 键与自动更新键在 CS 里是死键"的硬证据。

---

## 一、A 表 · 配置键面全表

段名只有一个：`ConnectServerInfo`（0x1c2e0）。全二进制的段名字面量仅此一条——
`[AntiDDos]` / `[ServerList]` / `[SocketManager]` 等**只作日志标签**，不是 ini 段名
（故所有键都写在 `[ConnectServerInfo]` 下）。ini 路径是写死的相对路径
`.\ConnectServer.ini`（0x1c2b8），**CWD 相对**。

机检版：`S21-ConnectServer/docs/缺口台账/cs_config_keys.tsv`（2026-11-04 迁移）（同表，tab 分隔）。行号取工作区当前状态。

| 键名 | 可能所属段 | 我们实现的对应项（文件:行） | 状态 |
|---|---|---|---|
| `ConnectServerInfo` | [段名] | `ConnectServerOptions.cs:152` | 已实现 |
| `CustomerName` | ConnectServerInfo | — | 故意不实现（授权链） |
| `CustomerHardwareId` | ConnectServerInfo | — | 故意不实现（授权链） |
| `ServerSerial` | ConnectServerInfo | — | 故意不实现（授权链） |
| `LauncherSwitch` | ConnectServerInfo | — | 未实现（作用未取证） |
| `ConnectServerPortTCP` | ConnectServerInfo | `ConnectServerOptions.cs:156`（属性 `:11`，默认 44405） | 已实现 |
| `ConnectServerPortUDP` | ConnectServerInfo | `ConnectServerOptions.cs:157`（属性 `:14`，默认 55557） | 已实现 |
| `JoinServerAddress` | ConnectServerInfo | `ConnectServerOptions.cs:161`（属性 `:37`） | 已实现（原生**确实主动 TCP 拨号**，见 §1.5） |
| `JoinServerPort` | ConnectServerInfo | `ConnectServerOptions.cs:162`（属性 `:38`） | 已实现（同上） |
| `MaxIpConnection` | ConnectServerInfo | `ConnectServerOptions.cs:158`（属性 `:27`） | 已实现 |
| `MaxCreateAccount` | ConnectServerInfo | — | 故意不实现（无 ODBC） |
| `UseControlIP` | ConnectServerInfo | `ConnectServerOptions.cs:160`（属性 `:34`） | 已实现 |
| `CreateAccountUniqueHotmail` | ConnectServerInfo | — | 故意不实现（无 ODBC） |
| `ConnectServerODBC` | ConnectServerInfo | `ConnectServerOptions.cs:163`（属性 `:41`） | 只读不用（仅回填属性，不建连接） |
| `ConnectServerUSER` | ConnectServerInfo | — | 故意不实现（无 ODBC） |
| `ConnectServerPASS` | ConnectServerInfo | — | 故意不实现（无 ODBC） |
| `MaxPacketPerSecond` | ConnectServerInfo | `ConnectServerOptions.cs:159`（属性 `:29`，默认 15） | 已实现 |
| `Version` | ConnectServerInfo | `ConnectServerOptions.cs:173`（属性 `:89`） | 已实现 |
| `VersionFile` | ConnectServerInfo | — | **未实现** |
| `HostURL` | ConnectServerInfo | — | 未实现（自动更新，CS 无 HTTP 导入） |
| `FTPLogin` | ConnectServerInfo | — | 未实现（同上） |
| `FTPPasswd` | ConnectServerInfo | — | 未实现（同上） |
| `FTPPort` | ConnectServerInfo | — | 未实现（同上） |
| `EuropeLicenseServer` | ConnectServerInfo | — | 故意不实现（原生读成 INT 后**丢弃**，纯兼容占位，非地址） |
| `NewLicenseServer` | ConnectServerInfo | — | 故意不实现（INT→bool 的「老/新授权协议」开关，**非地址**） |
| `DisconnectLog` | ConnectServerInfo | — | **未实现**（行为可观测，见 §二 #22） |
| `LauncherWEBZEN_enabledFristConnection` | ConnectServerInfo | — | 未实现（原生拼写就是 `Frist`，若补须原样保留） |
| `AntiDDosLogs` | ConnectServerInfo | `ConnectServerOptions.cs:167-170`（属性 `:70` 仍叫 `AntiDdosLog`） | **命名不一致** |
| （`ServerList.dat`） | 硬编码文件名 | `ConnectServerOptions.cs:164`（`ServerListPath`） | **非键** |

### 1.1 已确认的命名不一致

| 原生 | 我方 | 处置 |
|---|---|---|
| `AntiDDosLogs`（复数，0x1c570，全局 `dword_14062B990`） | `AntiDdosLog` | **半修**：`ConnectServerOptions.cs:167-170` 已优先读 `AntiDDosLogs`、回退旧名，但 `ConnectServer.ini:61` 模板仍写 `AntiDdosLog = 0`，`ConnectServerOptions.cs:70` 属性名也是单数。运维照模板写 ini 会命中回退分支——能用，但模板本身仍是"非原生名"。 |

其余键名逐字比对**无**大小写/复数/前缀差异：
`ConnectServerPortTCP`/`ConnectServerPortUDP`/`UseControlIP`/`MaxIpConnection`/`MaxPacketPerSecond`/
`ConnectServerODBC`/`ConnectServerUSER`/`ConnectServerPASS`/`Version`/`VersionFile`/`HostURL`/
`FTPLogin`/`FTPPasswd`/`FTPPort`/`JoinServerAddress`/`JoinServerPort` 全部一致。

### 1.2 `ServerList.dat` 不是 ini 键（重要订正）

任务书把它列进键名清单，但实测它不是键：

* 字面量 `ServerList.dat`（0x1c580）在 `.rdata` 里紧跟在 `AntiDDosLogs` 之后，**前一键的后置**，
  周围没有对应的 `GetPrivateProfileStringA` 调用形态；
* 它被 `sub_140016000`（GUI 菜单 32771 = 热重载）与 `sub_140003E20` 直接当**文件名**用
  （xref 命中 0x1400042d4 的 `lea`），走的是 MemScript 读文件路径
  （`[%s] Could not open file` / `[%s] Could not read file` 那一组，0x1cd10–0x1cd78）；
* 随盘 ini 里没有它。

→ 原生 CS 的服务器列表路径是**写死**的。我方 `ServerListPath` 是扩展键（值相同，drop-in 无害）。

### 1.3 默认值推断（字面量相邻顺序，标注为推断）

| 键 | 推断默认值 | 依据 |
|---|---|---|
| `Version` | `1.05.91` | 0x1c488 紧邻 `Version`（0x1c490）之前 |
| `VersionFile` | `version.dat` | 0x1c498 紧邻 `VersionFile`（0x1c4a8）之前 |
| `HostURL` | `192.168.1.2` | 0x1c4b8 紧邻 `HostURL`（0x1c4c8）之前 |
| `FTPLogin` | `muonline` | 0x1c4d0 紧邻 `FTPLogin`（0x1c4e0）之前 |

**不是** `CustomerName` 的默认值：0x1c330 `www.MuDevs.com` 与 0x1c340 `PREMIUM` 是启动横幅
`[MuDevs:%s] ConnectServer (QueueSize : %d) [%s]`（0x1c348）的实参（调用点 0x140004105，
`r8`=PREMIUM、栈参=www.MuDevs.com、`r9d`=队列长度），与 ini 无关。

### 1.4 我方"扩展键"清单（原生没有，勿混入对账基线）

`ServerListPath` / `BannedIpListPath` / `AntiDdosAutoBan` / `CaptureOnly` /
`MaximumPacketSize` / `VersionMismatchBodyHex` / `RequireJoinServerForList`。

`RequireJoinServerForList`（`ConnectServerOptions.cs:72`，默认 **1**）值得单说：原生**没有**这个开关
（四门是无条件的），我方加它是为了让运维能在"JS 未起"时**故意**保留列表做联调。
默认 1 = 保真；置 0 会造出原生不存在的状态（JS 死了列表还在，客户端点进去必然静默），
**只建议在排障时临时开**。

其中 `BannedIpListPath` 有个**踩坑点**：根目录那份 `AllowableIpList.txt`（内容
`0` + `"127.0.0.1"` + `end`）**属于 JoinServer / DataServer**，不是 ConnectServer 的
（实测：`ConnectServerU.exe` 里 `AllowableIpList` 零命中；`JoinServerU.exe` 偏移 147008、
`DataServerU.exe` 偏移 606520 命中）。而且它的格式（首行计数 + 引号 IP + `end` 收尾）
与我方解析器（`<Type> <IP>` 或裸 IP）不兼容——直接拷进 CS 目录会被逐行判为"非法行"。

### 1.5 三处"键没有覆盖到"的行为（与 cs-license / cs-runtime 的交叉核对）

#### (a) 授权服地址不可配置 —— 没有任何 ini 键能改它

我在键名扫描里就撞见过旁证：段内 `127.0.0.1` / `l1.mudevs.com` / `l2.mudevs.com` /
`l3.mudevs.com` 这四串**重复出现 4 组**（0x19740、0x197c0、0x198c8、0x19958），
就是同一张候选表的 4 个副本；紧邻还有 `Authorization failed.`（0x19828）、
`Visit: MuDevs.com`（0x1983f）、`Error`（0x1981c）—— 授权失败对话框。

结合 cs-license 的取证（`取证/CS-授权链取证.md`（2026-11-04 迁移后同夹））：授权服地址是**写死的 4 元组 +
端口 **1234**（VM 立即数，ASCII 里搜不到），ini 完全没有插手点。
→ 这条直接否掉"加个 `LicenseServerHost` 就能把授权链指到本地"的想法；
`EuropeLicenseServer`（读成 INT 后丢弃）/ `NewLicenseServer`（INT→bool 协议开关）都**不是地址**，
不要把它们当"地址类键"写进任何配置文档。

#### (b) `JoinServerAddress` / `JoinServerPort` 是真在用的，不是遗留声明

> ✅ **2026-10-23 已订正**：`ConnectServer.ini:27-32` 那段注释原写「the native CS never dials the
> JoinServer, it only reads its UDP heartbeat」，是**错的**（原生确有主动拨号，`dump/LOG/2026-10-01.txt`
> 32 条 `connect() failed 10061`、2 s 节拍为证）。现已改为「原生保留一条出站 TCP 链（`::s`，timer 'g'
> 每 2 s 重拨），本重写只保留 UDP 心跳方向、故意不拨」。~~原挂账~~ 已关闭。
> 历史记录（当时待订正的原文）：

* 静态侧：`[Connection] connect() failed with error: %d`（0x1c100）与
  `[Connection] WSAAsyncSelect() failed with error: %d`（0x1c130）成对存在，属同一个
  **出站 TCP 连接对象**（cs-license 定位到 `CConnection` @ 0x1400230E0，socket 别名 `::s`）。
  **注意它不是"异步连接"**：`connect` 是**同步阻塞调用**（所以 10061 是同步返回值），
  异步的只有读写——`WSAAsyncSelect(..., 35)` 的掩码 = `FD_READ(1) | FD_WRITE(2) | FD_CLOSE(0x20)`，
  **不含 `FD_CONNECT`**，正好对上 WndProc 的 lParam `1=收 / 2=发 / 32=断`；
* 运行侧：`dump/LOG/2026-10-01.txt` 里 `[Connection] connect() failed with error: 10061`
  （WSAECONNREFUSED）以约 2 s 间隔连刷 30+ 行 —— 只有"本机主动 connect 到没人监听的端口"
  才会稳定产生 10061，与"只读 UDP 心跳"矛盾；
* 语义：CS 建链后把每个客户端的 `IP[16]+HWID[74]` 用 `C1 5D 50`（93 B）报给 JS，JS 再同步给各 GS
  （GS 侧 HWID 封禁依赖这条链）；
* **这条链还是"能不能选服"的硬前置**（cs-runtime 逐步实验 + cs-license 伪码，双路一致）：
  `0xF4 06`（服务器列表）与 `0xF4 03`（选服）**门禁完全相同**，四门全开才出东西：

  | 门 | 判据 | 备注 |
  |---|---|---|
  | ① JS UDP 心跳 | 10 s 内收到 `C1 08 02 00 <u32>` | 超时 ⇒ 两帧一起失效 |
  | ② `::s` TCP 链 | `::s != -1` | 我方恒满足（因为根本不拨） |
  | ③ JS 负载 | `load <= 0x400` | 实测边界：**1024 放行 / 1025 拦截** |
  | ④ 条目自身 | `SHOW && online` | 无 GS 心跳的条目不出现 |

  **两帧唯一的差别不是门，是粒度**：`F4 03` 按 code 取单条、`F4 06` 遍历取全部可见在线条目。
  所以"06 不看负载"是错的 —— 只改 JS 心跳 load、两帧同时测：`0x10`/`0x400` 两帧都给，
  `0x401`/`0xFFFF` **两帧同时静默**（06 的 count 变 0、03 不回包）。
  拦截时的原生日志实录（可直接与 §2.1 #6 对齐）：
  ```
  [ServerList][CheckJoinServerState] joinserver is busy [1025/1024]
  ```
  ⇒ 我方不出站 = **客户端根本看不到服务器**。失效面是**三处**：列表为空 / 选服静默 / 标题转 STANDBY MODE。
  这不是"少个日志"，是**阻断级功能缺口**；
* 节奏（cs-license 反解 + 我复核 `dump/LOG/2026-10-01.txt` 的 32 行时间戳）：重拨只发生在
  timer `'g'`（`if (::s == -1) sub_14000E690(...)`），失败后 `::s` 仍 -1、下一拍再拨，
  故**失败节奏 = 定时器周期 = 2000 ms**。同时可反证：授权链对象 0x14052B820 的内部节流是
  5 s（`GetTickCount()-*(a1+1048664) >= 0x1388`）/ 8 h 会话刷新，**节奏对不上**，
  所以这 32 行 10061 只可能来自 `::s` 那条链 —— 这是"JoinServerAddress 真在用"最硬的运行期证据。

→ 我方 `ConnectServerOptions.JoinServerAddress/JoinServerPort` 虽已读入，但**当前只用于日志/对账**，
没有出站拨号。这是**已知行为缺口**，须与 `0xF4 03` 的门序问题一起排期。

#### (c) 已被提出、尚未实装的扩展键（登记备查，勿当成"已实现"）

cs-license 建议新增下面 5 个键（全部是**我方扩展**，原生没有；默认值刻意对私服友好）：

| 建议键 | 建议默认 | 作用 |
|---|---|---|
| `RequireJoinServerLink` | `0` | 1=还原「JS TCP 链断 → F4 03 静默 + 标题转 STANDBY MODE」 |
| `RegisterClientHwidToJoinServer` | `0` | 1=启用 `C1 5D 50` HWID 上报（需 JS/GS 同步补收包） |
| `LicenseLinkMode` | `Off` | `Off` / `Emulate` / `Client` |
| `LicenseServerHost` | `127.0.0.1` | **原生没有这个键**（见 (a)），加了即偏离原生键面 |
| `LicenseServerPort` | `1234` | 同上。**若实装，原生值是 1234**（CS 侧硬编码、无 ini 可配）。**注意**：市面 `MuDevsLicEmulator.exe` 监听的是 **1235**，两者差 1 —— "保真直连"必须做 1234→1235 中转，否则必现 `Authorization failed.`。**别把模拟器自述的监听口当成 CS 的目标口**（这个坑已经踩过一次） |

我同意 `RequireJoinServerLink` 默认关：原版那道门是授权/反克隆的连带伤害，我方已有的 JS **心跳**门
才是 `F4 03` 的真实语义；再叠一条 TCP 门会让「55970 被防火墙挡但 UDP 通」的部署莫名选不了服。

---

## 二、B 表 · 日志文案全表

### 2.0 日志行格式：先定这条，否则逐条对文案没意义

原生行前缀由 `%.8s %s`（0x1d5d0，引用点 0x140011962）拼出：`%.8s` 取 `HH:MM:SS`（正好 8 字符），
`%s` 取正文。落盘文件是 `.\%s\%04d-%02d-%02d.txt`（0x1ccd0）→ `.\LOG\2026-10-01.txt`。
实测同目录历史日志 `dump/LOG/2026-10-01.txt` 首行：

```
11:16:09 [SocketManager] Server started at port [44405]
```

即 **`HH:MM:SS <正文>`，无毫秒、无级别标签**。

我方 `ServerLog.cs:30` 是 `"{HH:mm:ss.fff} [{level}] {message}"`：

```
11:16:09.123 [INFO] [SocketManager] Server started at port [44405]
```

→ **时间与标签之间多出 `[INFO]`/`[WARN]`/`[PACKET]` 一级，且毫秒非零**。任何
`^[0-9]{2}:[0-9]{2}:[0-9]{2} \[SocketManager\]` 形态的 grep / 告警规则在我方全部失配。
这是本表里唯一一条"影响所有行"的差异，优先级高于任何单条文案。

**旁证（同一轮并行探针的实跑产物，非本次静态分析）**：`.probe_cs/LOG/2026-10-23.txt`
是原版 `ConnectServerU.exe` 在 44505 端口起跑后写出的日志，格式与本条完全吻合，且提供了
本表 #3/#5/#7 的活体样张：

```
12:03:13 [SocketManager] Server started at port [44505]
12:03:13 [ServerList] ServerList loaded successfully
12:03:45 [SocketManager] WSARecv() failed with error: 10053
12:09:10 [ServerList] GameServer online (B) (20)
12:09:24 [ServerList] GameServer offline (B) (20)
```

它当时的 `ServerList.dat` 是
`20<TAB>0<TAB>"B"<TAB>"127.0.0.1"<TAB>55901<TAB>"SHOW"` + `end`，
故 `(B)` = **服务器名**、`(20)` = **条目 code** —— 与下文 #7 的反汇编读数（`r8`=记录+2 的名字、
`r9d`=word[记录+0] 的 code）逐位对上，`%s/%d` 语义不再依赖推断。

### 2.1 主表

"原生出处"列给的是**格式串字面量 RVA + 引用指令所在函数**（函数起点由 `int3` 填充反推）。
日志调用形态已确认为 `sub_1400118A0(level_ecx, fmt_rdx, ...)`。

> **日志一致性的判据（v10 补，别只按"逐字相等"验收）：**
> 1. **逐字**是基线 —— 空格数、大小写、字段顺序、标点（如 `,subhead` 无空格、`[2]` 双空格）必须相同；
> 2. **字段可空** —— 原生是"**有就填、没有就留空**"，不是"五字段齐全"。典型：`[AntiDDos][BannedManualIP]`
>    在 HWID 校验路径实测为 `[Type:4][ip:][file:CGHardwareIdRecv][line:354]`，**`ip:` 是空的**。
>    所以判据是"**逐路径字段一致**"，不是"格式化成完整五元组"——我方填个"完整的假值"比留空更有害，
>    会让按日志做统计/告警的人被假数据骗；
> 3. **行数一致是次要项** —— 一轮请求打 3 行 vs 2 行属噪音，只要措辞与字段对得上即可。

> **本表的编号约定（v5 起）：一行 = 一个函数 + 一个语义方向。**
> 早期版本把"同一族文案"合并成一格，代价是**指错排查方向**（例如把 `Max msg size` 当成客户端发错包，
> 实际是 JS 不收导致本进程发送队列溢出）。现已按 §2.1 表后那张三行对照表的粒度拆开；
> 若后续新增行，请沿用"同函数 + 同收发方向"才允许合并。

| # | 原生文案 | 原生出处 | 我们的文案（文件:行） | 差异类型 |
|---|---|---|---|---|
| 1 | `[MuDevs:%s] ConnectServer (QueueSize : %d) [%s]` | 0x1c348 / `sub_140003E1F`（0x140004105） | — | 缺失（启动横幅，控制台侧） |
| 2 | `[SocketManager] Server started at port [%d]` | 0x1ce80 / `sub_14000FE7F`（0x140010160） | `ConnectServerHost.cs:131` `ConnectServer (rewrite) TCP listening on :{port}.` | 措辞不同（无 tag、无 `[port]` 包裹） |
| 3 | `[ServerList] ServerList loaded successfully` | 0x199d0 / `sub_140016000`（0x1400164a7） | `ConnectServerHost.cs:87` `[ServerList] Loaded {n} server entries from {path} ({m} visible).` | 措辞不同 |
| 4 | `[ServerList] JoinServer offline` | 0x19a00 / `sub_140016000`（0x14001655f） | — | ★2026-11-04 订正:**已实装**(`RefreshHeartbeatStates` 边沿触发,`ConnectServerHost.cs`;32 号 §8.10 所记「缺失」过期)。原生判据 = 最后一跳心跳起 **10 s**（0x2710） |
| 5 | `[ServerList] GameServer offline (%s) (%d)` | 0x19a20 / `sub_140016000`（0x1400168d6） | — | ★2026-11-04 订正:**已实装**(同上,边沿触发)。判据同为最后一跳心跳起 **10 s**（`sub_140016510` 的 `> 0x2710`）；我方 `HeartbeatTimeoutMs = 10_000` 阈值一致 |
| 6 | `[ServerList][CheckJoinServerState] joinserver is busy [%d/%d]` | 0x19a50 / `sub_14001594F`（0x140015987） | `ConnectServerHost.cs:571`（`LogJoinServerBusy`），`ClientSession.cs:387`/`:432` 两帧共用 | **已对齐**（分母写死 1024，输出等价）。实录 `joinserver is busy [1025/1024]`、`[65535/1024]`；边界 1024 放行 / 1025 拦截。**注意原生一轮打 3 行**（06 + 03 + 构造器再调一次），我方 2 行 |
| 7 | `[ServerList] GameServer online (%s) (%d)` | 0x19a90 / `sub_14001594F`（0x1400159f9） | `ConnectServerHost.cs:344` `[ServerList] GameServer online ({serverCode}) (load {load})` | **措辞+语义错位**：原生 `%s`=记录+2 的**服务器名**、`%d`=`word[记录+0]`=**code**（活体样张 `GameServer online (B) (20)` 已证）；我方第一槽放 code、第二槽放 load |
| 8 | `[ServerList] JoinServer online` | 0x19ac0 / `sub_140015F9F`（0x140015fbb） | `ConnectServerHost.cs:357` `[ServerList] JoinServer online` | **一致** ✅ |
| 9 | `[ServerList] change detected …` | 无 | `ConnectServerHost.cs:292` | 多余（原生是 GUI 菜单触发，无此文案） |
| 10 | `[AntiDDos][BannedManualIP][Type:%d][ip:%s][file:%s][line:%d]` | 0x1c010 / `sub_14000191F`（0x140001ac2，`cmp dword[0x14062B990],1` 门控） | `AntiDdosGuard.cs:270`（同前缀，逐字一致）；`AntiDdosGuard.cs:226`（同前缀但 `file`/`line` 是常量 `[file:AntiDdosGuard][line:0]`） | 一致 + 伪字段。实录 `[Type:4][ip:][file:CGHardwareIdRecv][line:354]` —— **`ip` 可以为空**（HWID 校验路径不回填地址）；我方此路径恒填 `[ip:{addr}]`，且 auto-ban 路径伪造 `[file:AntiDdosGuard][line:0]`。**`Type` 是每路径不同（4=HWID 校验失败），不是通用值** |
| 11 | `[AntiDDos][SetHWIDInfo] HardwareId:%s - Ip:%s` | 0x1c050 / `sub_140001CAF`（0x140001f15） | `AntiDdosGuard.cs:247` | **一致** ✅ |
| 12 | `IPAddr:%s | HWID:%s | ConetCnt:%d | enabledType:%d | Tick:%d` | 0x1c638 / `sub_14000439F`（0x140004531、0x1400046d1） | `AntiDdosGuard.cs:285`（`[AntiDDos] ` 前缀 + 尾部多 `\| Concurrent:`）、`AntiDdosGuard.cs:252` | 措辞不同（多了前缀与尾字段） |
| 13 | `[DefPack] Head:%X | Sub:%X -  [ipaddr:%s][HWID:%s]` | 0x1c710 / `sub_1400047BF`（0x140004851） | `ClientSession.cs:203` `C<- {addr}: [DefPack] head FE sub 00 (keepalive, not answered).` | 措辞不同（`-` 后**两个空格**、字段顺序 `Head/Sub` 在前、方括号包 ip/hwid） |
| 14 | `[0xF4] Head:%X | Sub:%X - [ipaddr:%s][HWID:%s]` | 0x1c6b0 / `sub_1400047BF`（0x14000489e） | — | 故意不实现（**死分支**，见下方白名单证据） |
| 15 | `[0xF3] Head:%X | Sub:%X - [ipaddr:%s][HWID:%s]` | 0x1c6e0 / `sub_1400047BF`（0x140004a33） | — | 故意不实现（**死分支**） |
| 16 | `[Packet Unk] Haad:%X`（原生 `Haad` 即拼写错误） | 0x197a8 / `sub_1400122BF`（0x14001231c） | — | 故意不实现（所在路径不可达） |
| 17 | `[SocketManager] invalid packet (Index: %d, Header: %x,subhead: %x)` | 0x1d170 / `sub_14001027F`=DataRecv（0x14001060b） | `ClientSession.cs:128-129`、`ClientSession.cs:152` 两条 | 措辞不同（原生：`Index/Header/subhead` 三元组、逗号后**无空格**、无 `from`/`disconnecting`；我方：`from <ip> (header XX)`） |
| 18 | `[SocketManager] [1] Protocol size error (Index: %d, Header: %x, Size: %d, Head: %x) [ipaddrs:%s][HWID:%s]` | 0x1d090 / DataRecv（0x1400106b8） | `ClientSession.cs:105` `C<- {addr}: frame rejected ({msg}); hard ban.` | 措辞不同（丢 `[1]` 区分、丢三元组） |
| 19 | `[SocketManager] [2] Protocol size error (…)  [ipaddrs:%s][HWID:%s]`（注意 `)` 后**两个空格**） | 0x1d100 / DataRecv（0x14001066a） | — | **缺失** |
| 20 | `[SocketManager] Max msg size (Type: 1, Index: %d, Size: %d)` | 0x1d1b8 / DataRecv（0x1400107af） | — | 缺失 |
| 21 | `[SocketManager] Max msg size (Type: 2, Index: %d, Size: %d)` | 0x1d1f8 / DataRecv（0x14001080a） | — | 缺失 |
| 22 | `[SocketManager][Disconnect] (%s,%d)` | 0x1d2c0 / 落点 0x140010a1c，`cmp dword[0x14062B998],1` 门控 **= `DisconnectLog`** | — | **缺失** |
| 23 | `ConnectServerTimeoutProc`（作为 `%s` 进上面这条，配套 `line=0x54`=84） | 0x1d5d8 / `sub_140003E1F`（0x140004092，`r8`=该串、`r9d`=0x54） | `ConnectServerHost.cs:504` `LogDisconnect(session, "ConnectServerTimeoutProc", 84)` | **已实装**（原生审计行只打 `(proc,line)`，不打 ip/hwid；明细走 PACKET_LOG） |
| 23b | `(CGHardwareIdRecv,354)`（业务校验点也走 `sub_140010900`） | 0x140001aaf / `sub_14000191F` | `ClientSession.cs` HWID 失败分支 `NoteDisconnect(..., "CGHardwareIdRecv", 354)` | **已实装**（原生共 7 个打点：前 6 个 socket 层 + 这 1 个业务层） |
| 24 | `[Connection] connect() failed with error: %d` | 0x1c100 / `sub_140002FAF`（0x140003071） | — | 未实现（**不是授权链专属**：这是 `CConnection` 拨 JoinServer 的失败分支，10061 天天刷，见 §1.5(b)） |
| 25a | `[Connection] WSAAsyncSelect() failed with error: %d` / `recv() failed with error: %d` / `send() failed with error: %d` | 0x1c130 / 0x1c168 / 0x1c278（调用点 0x1400030da / 0x1400031b1 / **0x140003469**） | — | 未实现（JoinServer 出站链的 **socket 层**失败，同 #24）。注：`send()` 那条的调用点 0x140003469 也在发送函数 `sub_1400032F0` 里，与 #25c 同函数 |
| 25b | `[Connection] Protocol header error (Header: %x)` / `Protocol size error (Header: %x, Size: %d, Head: %x)` | 0x1c198 / 0x1c1d0，**同属收包函数 `sub_140003160`**（调用点 0x140003262 / 0x1400032ae） | — | 未实现（**对端→CS 的收包分帧**；只认 C1 单字节长 / C2 双字节大端长、下限 3 字节） |
| 25c | `[Connection] Max msg size (Type: 1, Size: %d)` / `Max msg size (Type: 2, Size: %d)` | 0x1c218 / 0x1c248，**同属发送函数 `sub_1400032F0`**（调用点 0x140003339 / 0x140003419；该函数下一个入口是 0x1400034B0） | — | 未实现（**CS→对端的发送队列溢出**，上限 `0x80000`=512 KB。**Type 1** = 队列**本来就有积压**、本次追加使 `queued+new > 512 KB`（该分支**根本没调 `send()`**）；**Type 2** = 队列为空→直发→撞 `WSAEWOULDBLOCK(10035)`→把剩余字节入队时超限。**与对端发了什么无关**）<br>排障含义：队列只在 FD_WRITE 时由 `sub_1400034B0` 冲刷 ⇒ 能看到这条说明**对端早就不读了、积压已久**，属**晚期症状不是首因**；两条分支都 `closesocket`+置 `-1` ⇒ 立刻进 STANDBY MODE、2 s 后重拨（与 timer `g` 闭环）。单帧顶不到 512 KB（客户端面还有 2048 上限），**别去查"包太大"** |
| 26 | `[SocketManager] WSASocket() / bind() / listen() / socket() / CreateIoCompletionPort() / CreateThread() / SetThreadPriority() / CreateSemaphore() failed with error: %d` | 0x1ceb0 / 0x1cee8 / 0x1cf18 / 0x1cf48 / 0x1cf78 / 0x1cfb8 / 0x1cff0 / 0x1d030 —— **8 条全在同一个 TCP 启动函数 `sub_14000FE80`**（调用点 0x14000fed9–0x14001010b） | — | 故意不实现（IOCP / Win32 线程原语无对应） |
| 27a | `[SocketManager] WSASend() failed with error: %d` | 0x1d258（调用点 0x1400108dc @ `sub_140010740`=DataSend、0x140010bce @ `sub_140010A50`=发送队列刷出） | — | 故意不实现（IOCP 语义无对应） |
| 27b | `[SocketManager] WSARecv() failed with error: %d` | 0x1d300（调用点 0x140011009 @ `sub_140010DD0`、0x14001122c @ `sub_140011050`=ServerWorkerThread） | `ClientSession.cs:98-100` 的空 `catch (IOException)`（无日志） | **建议补**：`error: 10053`（WSAECONNABORTED，客户端 abort）在活体日志里每连接都会出现，是最常用的"谁断了"线索；我方现在被静默吞掉 |
| 27c | `[SocketManager] closesocket() failed` / `GetQueuedCompletionStatus() failed` / `WaitForSingleObject() failed` | 0x1d288 @ `sub_140010900`（断连助手）/ 0x1d370 @ `sub_140011050` / 0x1d3e0 @ `sub_1400112C0` | — | 故意不实现（IOCP/线程等待语义无对应） |
| 28a | `[SocketManagerUdp] WSASocket() failed` / `bind() failed` / `CreateThread() failed` | 0x1d430 / 0x1d468 / 0x1d498，**同属 UDP 初始化 `sub_1400114B0`**（调用点 0x1400114e2 / 0x14001156c / 0x1400115de） | — | 故意不实现（socket/线程创建失败，.NET 无对应） |
| 28b | `[SocketManagerUdp] Protocol header error (Header: %x)` / `Protocol size error (Header: %x, Size: %d, Head: %x)` / `recvfrom() failed with error: %d` | 0x1d4d0 / 0x1d510 / 0x1d558，**同属 UDP 收包 `sub_140011670`**（调用点 0x1400117f7 / 0x1400117da / 0x1400116ed） | `ConnectServerHost.cs:327`、`:364`（`datagram from … rejected`） | 措辞不同。**我方把原生 header 与 size 两条合成一条**（`:325` 的 `datagram.Length < 4 \|\| datagram[0] != 0xC1` 同时承担两件事），丢掉了 `Size`/`Head` 两个字段 |
| 29 | `[%s] Could not open file / Could not alloc file buffer / Could not read file / Could not get file buffer / The file were not configured correctly / Unknow error code: %d` / `[%s] Could not alloc memory for MemScript` | 0x1cd10–0x1cdc8（日志落盘 `sub_14000E8xx`–`sub_14000F1xx`）、0x19998（MemScript `sub_140016000`） | —（异常直接冒泡） | 缺失（文件解析失败时运维可见性差）。`%s` 实参为 `ServerList.dat` / `version.dat` 等被读文件名 |
| 30 | `CSocketManager::DataRecv / DataSend / OnRecv / OnSend / ServerAcceptThread / ServerWorkerThread` | 0x1d068/0x1d238/0x1d2e8/0x1d330/0x1d348/0x1d3b8 | 以 `"CSocketManager::DataRecv"` 字符串出现在 `NoteViolation` 的 `source` 实参（`ClientSession.cs:106/132/156/165`） | 一致（作为 file 字段值，非独立行） |

**白名单实证（为什么 #14/#15/#16 是死分支）** —— 我按 `sub_140010280`（`CSocketManager::DataRecv`）
逐条反汇编，head 判定是一个 `sub` 链，只放行 **4 个** head：

```
r15b = head;  ecx = head - 1        -> ==0  => 0x01 : cmp dl,0xFF   (子码必须是 0xFF)
              ecx -= 4              -> ==0  => 0x05 : 任意子码
              ecx -= 0xEF           -> ==0  => 0xF4 : cmp dl,3 / cmp dl,6
              cmp ecx,0xA           -> ==0  => 0xFE : test dl,dl    (子码必须是 0)
              否则 -> 0x1400105fc（invalid packet + 断连）
```

即原生白名单 = `0x01(FF) / 0x05(any) / 0xF4(3|6) / 0xFE(00)`，与我方 `ClientSession.cs` 的
`whitelisted` 判定**逐项一致**。`0xF3` 不在其中 ⇒ `[0xF3]` 那条日志**永不可达**，
`[0xF4]`/`[Packet Unk]` 同理落在不可达分支 —— 所以它们不是"缺失"，是**死分支，不该实装**。
（这也纠正了我 v1~v9 把 `[0xF3]` 记成"缺失 + 行为差异"的判断：我方拒绝 `0xF3` 与原生一致。）

> **三族"看着像同一个错"的日志，排障指向完全不同，别指错地方：**
>
> | 日志族 | 子系统 | 字段特征 | 真正含义 / 该查什么 |
> |---|---|---|---|
> | `[SocketManager] [1]/[2] Protocol size error`（#18/#19，0x1d090/0x1d100） | 客户端面 IOCP，`CSocketManager::DataRecv`（10000 槽） | 带 `Index` / `ipaddrs` / `HWID` | **某个客户端发了非法帧** → 查客户端/外挂/抓包 |
> | `[Connection] Protocol header / size error`（#25b，0x1c198/0x1c1d0） | JS 出站链收包，`sub_140003160` | 只有 `Header` / `Size` / `Head` | **对端（JS）的话对不上** → 查 JS 版本/协议不匹配、或链路被塞垃圾 |
> | `[Connection] Max msg size (Type 1/2)`（#25c，0x1c218/0x1c248） | JS 出站链**发送**，`sub_1400032F0` | 只有 `Type` / `Size`，上限 `0x80000` | **本进程发不出去**（对端不读/接收窗口堵，或一次塞 >512 KB）→ 查 **JS 是否卡死/没在读**，跟客户端一个字节关系都没有 |
>
> 三族里只有第一族能归到"客户端行为"；后两族全是 CS↔JS 链路问题。混为一谈会把排查方向带到完全错误的一侧。

**#22 `[SocketManager][Disconnect] (%s,%d)` 的 `%s/%d` 全集**
（**7 个**调用点静态全解；715 / 754 / 354 已被运行期撞见，其余 4 条**未运行期验证**）：

`%d` 的语义是**该断连发生在原生源码的第几行**，不是错误码 / 包号 —— 别当 errcode 读。

| `%s`（proc） | `%d`（line） | 所属函数 | 调用点 | 触发条件 | 运行期验证 |
|---|---|---|---|---|---|
| `CSocketManager::DataSend` | 450（0x1c2） | `sub_140010740` | 0x14001082e | 发送失败 / 对端不可写 | 未撞见 |
| `CSocketManager::OnSend` | 632（0x278） | `sub_140010A50` | 0x140010bf5 | FD_WRITE 冲刷后收尾 | 未撞见 |
| `CSocketManager::OnRecv` | 555（0x22b） | `sub_140011050` | 0x140011252 | 收包侧判定断链 | 未撞见 |
| `CSocketManager::ServerAcceptThread` | 715（0x2cb） | **`sub_140010DD0`** | 0x140011030 | **accept 成功后首次 `WSARecv` 立即失败**（伪码 111-115：`WSARecv(...) == -1 && GetLastError() != 997`；**不排除 10035**） | ✔ 已撞见 |
| `CSocketManager::ServerWorkerThread` | 754（0x2f2） | `sub_140011050` | 0x140011117 | worker 侧断链 | ✔ 已撞见 |
| `ConnectServerTimeoutProc` | 84（0x54） | `sub_140003E1F` | 0x1400040a2 | 30 min（0x493E0）到期的强制踢 | 未撞见 |
| **`CGHardwareIdRecv`** | **354（0x162）** | `sub_14000191F` | **0x140001aaf** | **0x01 FF 的 HWID 摘要/正则校验失败**（`^[0-9A-F]{8}(-[0-9A-F]{8}){7}$`） | ✔ 已撞见 |

运行期实录：
```
[SocketManager][Disconnect] (CSocketManager::ServerAcceptThread,715)
[SocketManager][Disconnect] (CSocketManager::ServerWorkerThread,754)
[SocketManager][Disconnect] (CGHardwareIdRecv,354)
```

> **注意这 7 条不全是 IO 线程**：前 6 条是 socket 层，`CGHardwareIdRecv,354` 是**业务校验点**也会打
> `[Disconnect]`。所以"`[Disconnect]` 行 = 链路异常"是错的，业务拒绝同样走这条审计。
> 配套的 `[AntiDDos][BannedManualIP]` 实测为 `[Type:4][ip:][file:CGHardwareIdRecv][line:354]` ——
> **`ip` 字段为空**（该路径没回填地址）；我方 `AntiDdosGuard.cs:226` 在 auto-ban 路径里
> 强行填 `[ip:{address}]` 并伪造 `[file:AntiDdosGuard][line:0]`，与原生形态不同（见 §2.1 #10）。

> **`(ServerAcceptThread,715)` 不是"启动兜底清槽"，别把它算进启动噪声。**
> 语义是「**有个连接进来了，但对端立刻掐了**」（对端 FIN/RST → accept 出的 socket 上首次
> `WSARecv` 立刻返回 `10054`/`10053`）。实测：启动后 5 s 不主动连 → **该行不出现**；
> 做一次 `connect` 立即 `close` → 立刻出现，且前面**必带** `[SocketManager] WSARecv() failed with error: 10053`。
> 之前"每次启动必现一条"是**探针副作用**（探活用 connect+close 探活），不是原生行为；
> 若你方日志里每次启动都有一条，去找那个"就绪探测"，否则它会长期污染断连统计、并与
> `[SocketManager][Disconnect]` 总量对不上账。

### 2.2 我方独有（原生二进制中不存在对应字面量）· v10 复核后

v9 之前这里列的多条**已被改成不带方括号 tag 的形式**，不再污染 `^..:..:.. \[` 这类 grep。
现状如下（位置取 v10 HEAD）：

| 我方文案 | 位置 | 判定 |
|---|---|---|
| `version-gate: …`（6 条：gate off / armed / ignored / ok / mismatch / notice） | `ConnectServerHost.cs:194`、`:199`；`ClientSession.cs:298`、`:312`、`:333`、`:339` | ✅ **已整改**（原 `[Version]` 标签已废）。全镜像 `[Version]` 计数 = 0，若无方括号前缀则与原生不冲突 |
| `antiddos: no ban file …` / `antiddos: operator ban file loaded …` / `antiddos: {path}:{line} - ignored line` / `antiddos: auto-ban …` | `AntiDdosGuard.cs`（已降级到 PACKET_LOG） | ✅ **已整改**（不再占用 `[AntiDDos]` 命名空间） |
| `antiddos: refusing {addr}: {reason}` / `accept: refusing … MaxIpConnection …` / `accept: slot pool exhausted …` | `ConnectServerHost.cs:228`、`:235`、`:246` | ✅ 已去掉方括号 tag。与原生"静默 close"仍有行为差异，但**不再污染 tag 空间**，可留 |
| `rewrite: UDP heartbeat listener …` / `rewrite: stopped` / `rewrite: ServerList.dat changed …` | `ConnectServerHost.cs:162`、`:179`、`:320` | 建议进一步降为 **console-only** —— 这 3 条纯属我方部署信息，对原生日志归档无价值 |
| `C<- / C-> / F4 03 withheld / disconnect …` 全族 | PACKET_LOG | ✅ 走独立文件，不影响 LOG 主文件 |
| `UDP receive error: …` / `WriteRuntimeStatus failed: …` / `Fatal: …` / `Graceful stop requested …` | `ConnectServerHost.cs:348`、`:532`；`Program.cs:65`、`:114` | 多余但低频，可留 |
| `  code=… name="…" addr=…`（逐条 dump） | `ConnectServerHost.cs:119` | 已降 PACKET_LOG，可留 |

**结论**：`[Version]` 那个"自造 grep 维度"已经消除；现在唯一还带"我方专属语义"的是 `rewrite:`
前缀的 3 条，**不构成与原生日志的冲突**，只是噪音。

## 三、C 表 · 缺口结论

### 3.1 必须补的键（会改变行为 / 影响 drop-in）—— **v10：全部已落地**

| 键 | 为什么必须补 | 最小改动 |
|---|---|---|
| `DisconnectLog` | 直接门控 `[SocketManager][Disconnect] (proc,line)` 这条断连审计行（`cmp dword[0x14062B998],1`，0x140010a0b）。运维排"客户端为什么被踢"完全依赖它；不补则**每一次断连在我方都无痕** | 新增 `bool DisconnectLog`，默认 0（与原生一致：未在任何随盘 ini 出现）。**注意**：补了键还要补 §3.2 的 #22 那条文案，否则键是空转 |
| `VersionFile` | `Version` 已在随盘 ini 里，但只配 `Version` 不配 `VersionFile` 时，原生会去读 `version.dat`（推断）。我方目前只认 `Version` 字符串三元组，**0x05 校验的实际数据源与原生不同** | 至少读入并落到日志/自检里；是否真读文件取决于 `version.dat` 取证结论（另一路 agent 在跟） |

结论：除以上两个，"会改变行为"的原生键我方都已覆盖（`AntiDDosLogs` 已加别名）。

**但有一项"键齐了、行为没齐"的缺口，必须单列，而且它比任何必补键都严重**：
`JoinServerAddress`/`JoinServerPort` 两个键我方都读了，原生却用它们建**出站 TCP 链**
（`CConnection` @ 0x1400230E0，`[Connection]` 系列日志是它的失败分支），并把 `C1 5D 50` 的 HWID 上报挂在这条链上。

> **严重度 = 阻断级，不是"少个功能"**：`0xF4 06`（列表）与 `0xF4 03`（选服）**门禁完全相同**
> （四门：JS UDP 心跳 10 s / `::s != -1` / JS load ≤ 0x400 / 条目 `SHOW && online`），缺一即
> **客户端连服务器列表都拿不到**（实测：只有 GS 心跳时 count 仍为 0）。
> 失效面 **三处**：列表为空 / 选服静默丢弃 / 标题转 STANDBY MODE。
> 所以"键面对账通过"在这里是完全误导的结论：这两个键我方能正确解析、却**没有实现它们唯一真正的用途**。

排序建议：**先补 `::s` 出站链，再谈 §3.2 的日志逐字对齐**——因为链没起时，
运维看到的只是"服务器列表空"，而双方日志都不会报错，属于**静默失效**，比任何日志措辞问题都难查。

**交叉核对项已闭环（v10 复核：team-lead 已改完，我逐行核过 HEAD）**

我 v8/v9 报的"`F4 06` 没过门"当时成立，但**现状已修**，核对结果：

| 门 | 现状 | 位置 |
|---|---|---|
| ① JS UDP 心跳 | ✅ 不满足即返回空列表 | `ConnectServerHost.cs:93`（`VisibleServers`） |
| ② `::s != -1` | ✅ 恒真（我方不拨，语义上恒满足） | 同上（注释已写明） |
| ③ JS `load <= 0x400` | ✅ `> 0x400` 即返回空列表，边界 1024/1025 | 同上 |
| ④ entry `SHOW && online` | ✅ `s.Visible && IsServerOnline(...)` | `ConnectServerHost.cs:97` |
| `joinserver is busy` 两帧共用 | ✅ 抽成 `LogJoinServerBusy()`，`F4 03`(:432) 与 `F4 06`(:387) 都调 | `ConnectServerHost.cs:561` |

**门禁失败时回什么（此前未定，现已定）**：`F4 06` 回 **7 字节空列表帧 `C2 00 07 F4 06 00 00`**（不是静默）；
`F4 03` 才是**完全不回**。伴随帧 `C2 00 08 FF 01 00 00 00` 只在 `count > 0` 时跟。
⇒ 断言写法要分开：列表侧 `Assert(count == 0)`，选服侧 `Assert(noPacket)`。

**残留（唯一没对齐的细节）**：原生一轮请求里 `busy` 会打 **3 行**（`F4 06` 1 + `F4 03` 1 +
列表构造器自己又调一次门 1）。我方两帧各打 1 行、无第三次。属日志条数差异，不影响行为。

### 3.2 必须改成逐字一致的日志（v10：**全部已落地**）

| v1 诉求 | 现状 |
|---|---|
| 行前缀 `HH:mm:ss.fff [LEVEL]` → `HH:mm:ss` | ✅ `ServerLog.cs:44` 已改 `HH:mm:ss <正文>`；级别只留在 console 的 `(warn)` 后缀 |
| `[SocketManager] Server started at port [%d]` | ✅ `ConnectServerHost.cs:159` |
| `[ServerList] GameServer online (%s) (%d)`（名/code 顺序） | ✅ `:387`（`{name}` + `{code}`） |
| `[SocketManager][Disconnect] (%s,%d)` + `DisconnectLog` 键 | ✅ `:441`，键在 `ConnectServerOptions.cs:72`；7 个 proc 全对 |
| `[ServerList]` 掉线/忙碌三行 | ✅ `:469`、`:464`、`LogJoinServerBusy()` |
| `[DefPack]` 双空格 | ✅ `ClientSession.cs:237` |
| `[SocketManager] invalid packet` 逗号后无空格 | ✅ `:153`/`:178` |
| `[1]/[2] Protocol size error`（1 空格 / 2 空格，字段序） | ✅ `:125-127` |
| `[SocketManager] WSARecv() failed` | ✅ `:113` |

**残留仅 1 项（非文案问题）**：原生一轮请求 `busy` 打 3 行、我方 2 行（见 §3.1 表下注），
属日志**条数**差异，措辞本身已一致。

### 3.3 我方"多余"日志（v10：三项诉求已全部落地，仅剩噪音级）

| v9 诉求 | 现状 |
|---|---|
| `[Version]` 全家自造 tag | ✅ **已消除**：全部改为 `version-gate:` 无方括号前缀 |
| `[AntiDDos] refusing / ban file …` 占用原生命名空间 | ✅ **已消除**：改为 `antiddos:` / `accept:`，且 ban-file 类降到 PACKET_LOG |
| `ConnectServer (rewrite) …` 含 `(rewrite)` 字样 | ✅ 已改成 `rewrite:` 前缀（3 条） |

**剩下的唯一建议**（低优先级）：`rewrite:` 那 3 条（`:162`、`:179`、`:320`）纯属我方部署信息，
建议降为 **console-only**，别落 `LOG\`。不降也无害——它们不带方括号，不会与任何原生日志规则冲突。

### 3.4 故意不实现的键（一句话理由）

| 键 | 理由 |
|---|---|
| `ConnectServerODBC` / `ConnectServerUSER` / `ConnectServerPASS` / `MaxCreateAccount` / `CreateAccountUniqueHotmail` | 导入表无 odbc32/sqlext32，CS 从不碰库，这 5 个键在原生里就是死键（我方只回填 `ConnectServerODBC` 属性以保持 ini 可读）。 |
| `CustomerName` / `CustomerHardwareId` / `ServerSerial` / `LauncherSwitch` / `LauncherWEBZEN_enabledFristConnection` | MuDevs 授权链身份键 + launcher 首连开关，私服无授权体系，也无 wininet/winhttp 导入。★ **2026-11-06 A-19 取证收窄**（总账 §二）：①静态——`LauncherSwitch`(0x1c320) 在 `.rdata` 紧邻 `CustomerName`(0x1c2d0)/`ConnectServerInfo` 段名(0x1c2e0)/`CustomerHardwareId`(0x1c2f8)/`ServerSerial`(0x1c310)/`www.MuDevs.com`(0x1c330)/`PREMIUM`(0x1c340)/GUI 标题格式串(0x1c348)，与 JS 链键簇（0x1c3a8 起）分离 ⇒ 授权身份簇定簇；②活体——缺省/`=1`/`=0` 三臂 A/B（各 150s，假 JS accept-hold + 授权中继 1234→1235）零可观察差异：标题三臂同为 `[MuDevs:PREMIUM] ConnectServer (QueueSize : 0) [www.MuDevs.com]`（授权簇字面量确被运行期消费）、JS 拨号三臂同恰 1 次 ⇒ **不门控 `::s` 拨号**；LOG 同形、无早退。证据 `build/cs-a19-launcherswitch-20261106/`；键语义（若有）只在 VM 授权链内部，维持不实现。 |
| `EuropeLicenseServer` / `NewLicenseServer` | 前者被读成 INT 后直接丢弃，后者只是「老/新授权协议」布尔开关；**二者都不是服务器地址**，而且**没有任何 ini 键能改授权服地址**（见 §1.5）。补了也无行为收益。 |
| ~~`HostURL` / `FTPLogin` / `FTPPasswd` / `FTPPort`~~ | ~~自动更新下载参数，CS 侧无 HTTP/FTP 客户端导入~~ ⇒ **已实现**：这四个键就是 `C1 A8` 公告正文的四个数据源（100/20/20/2 字节，见 `CS-运行期抓帧.md` §3.4），由 `VersionMismatchFrame.BuildBody` 生成；CS 仍然没有 HTTP/FTP 客户端导入，它只**把参数告诉客户端**，由客户端的启动器去拉。 |

---

## 四、附：落盘路径核对

| 项 | 原生 | 我方 | 判定 |
|---|---|---|---|
| 日志目录 | `.\LOG\`（`.\%s\%04d-%02d-%02d.txt` + `LOG`） | `ServerLog.cs:14-18` `LOG/yyyy-MM-dd.txt` | 一致 ✅ |
| 行前缀 | `HH:MM:SS <正文>`（`%.8s %s`） | `HH:mm:ss <正文>`（`ServerLog.cs:44`） | **已一致**（级别只留在 console 的 `(warn)` 后缀，不落盘） |
| 封禁名单落盘 | `BANNED_IP\` 目录（`BANNED_IP` 字面量 0x1ce60，"Save IPS" 按钮） | 无（我方只有 `BannedIpListPath` 只读载入） | 缺（GUI 功能，非必须） |
| 抓包日志 | 与主日志同文件（`[0xF4]`/`[0xF3]`/`[DefPack]` 均走 `sub_1400118A0`） | 独立 `PACKET_LOG\` | 结构不同（可接受，但影响"同一份日志互换"） |
| 内存转储 | `%d-%d-%d_%dh%dm%ds.dmp`（`MiniDumpWriteDump`） | 无 | 未实现（.NET 侧有等价物，未做） |

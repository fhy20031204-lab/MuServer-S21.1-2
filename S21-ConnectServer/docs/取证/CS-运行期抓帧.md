# CS 运行期抓帧：原生 ConnectServer 实跑取证

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> 取证日期：2026-10-23　探针目录：`.probe_cs/`　探针脚本：`.probe_cs/probe_cs.py`
> 端口：探针一律 **44505 / 55558**；本机 44405 / 55557 属于用户正在跑的 `ConnectServer.Rewrite.dll`（dotnet），全程未接触、未结束任何 dotnet 进程。

## 0. 结论摘要

> ⚠ **交叉订正（主 agent 加，2026-10-23）**：两份取证对 `::s` 归属给出相反结论——
> `CS-授权链取证.md` 判为 CS→JoinServer 的 TCP 链，`CS-运行期抓帧.md` 判为授权链
> （依据 `C1 5D 50` 的实际 `send` 走 WndProc）。**行为结论一致**：`::s == -1` ⇒
> F4 03 静默 + F4 06 count=0。**归属未决，引用时不得只引一份**；
> `S21-ConnectServer/docs/ConnectServer_协议面取证_2026-09-28.md` §3.3 / §12.5 已按
> 「冲突未决 + 只保留行为结论」落笔。本重写版两条链都不建（等价于链恒通），
> 故该未决项不影响实现与交付。
| 项 | 结果 |
|---|---|
| 起跑 exe | **`dump/ConnectServer.exe`（Themida 原件）** —— 常驻、建 `LOG/`+`BANNED_IP/`、在 44505 监听 |
| 两个脱壳副本 | `ConnectServerU.exe` / `unpacked_ConnectServer.exe` **均不可运行**（dump 损坏，见 §1.1） |
| 起跑的决定性前置条件 | **授权端口 127.0.0.1:1234 必须先有人应答**，否则 CS 永远不连 JoinServer，服务器列表恒空（见 §1.3） |
| ① `0xF4 06` 列表帧 | ✅ **抓到**，0 / 1 / 2 / 3 条四种形态全部实测；字节布局已闭合（§3.2） |
| ② `0x05` 版本不匹配 `C1 A8` | ✅ **抓到 168 字节全文**，162 字节正文的 5 个字段全部解出并与 ini 交叉验证（§3.4） |
| 附带发现 | 非空列表后紧跟一帧 `C2 00 08 FF 01 00 00 00`（原版有、重写版无，§3.3） |
| 附带发现 | UDP 状态通道两条心跳的真实二进制格式（`head=1` GS / `head=2` JoinServer），§2 |
| 附带发现 | **`F4 06` 与 `F4 03` 门禁完全同构**：JS UDP 心跳 + `::s` TCP + `JS load ≤ 0x400` + entry(SHOW/online)，四者全满足才出内容（§3.6，逐项加减条件实测） |

本文件取代 `CS-回帧布局取证.md` §四「② `0xF4 06` 不可忠实实装」的结论：**列表帧布局已由黑盒实跑闭合**，不再需要「自定格式、同构性未证」的口径。

---

## 1. 起跑诊断

### 1.1 三个候选 exe 的实测（硬证据）

| exe | 现象 | 退出码 | 副作用 |
|---|---|---|---|
| `ConnectServerU.exe`（19 MB 脱壳） | 启动 ~10 ms 即退出 | `0xC0000026` = `STATUS_INVALID_DISPOSITION` | 无日志、无 `LOG/`、无 `BANNED_IP/`、不监听 |
| `unpacked_ConnectServer.exe`（19 MB 脱壳） | 同上 | `0xFC12A652`（垃圾值，非合法 NTSTATUS） | 同上 |
| `ConnectServer.exe`（5.6 MB Themida） | **常驻** | — | 建 `LOG/2026-10-23.txt`、`BANNED_IP/2026-10-23.txt`，`[SocketManager] Server started at port [44505]` |

- 早先「`./ConnectServerU.exe` 立刻 exit 0」的观察是 `cmd /c start` 吞掉退出码造成的假象；直接 `Popen` 拿到的真实码见上表。
- Windows 应用事件日志（Event ID 1000/1002/1026/WER 1001）中**没有**这两个 exe 的任何崩溃记录 —— 与「异常未被 WER 接管、进程以 NTSTATUS 形式自杀」相符。
- 结论：**两个 19 MB 副本是坏 dump**（EP 分别 0x1731c / 0x17744，仍指向 `.themida`/`.boot` 段，Scylla 修复不完整）。要拿可调试的非壳版本需要重新 dump，不是本轮的活。原生可运行体只有 Themida 原件。

### 1.2 导入表核对（排除「缺 DLL」）

`ConnectServerU.exe` 与 `unpacked_ConnectServer.exe` 的导入表**只包含系统 DLL**：

```
gdi32 / kernel32 / msvcp140 / rpcrt4 / user32 / vcruntime140 / vcruntime140_1
ws2_32 / ucrtbase(×8) / dbghelp
```

- 无延时导入（delay-load）目录。
- `dpp.dll`、`libsodium.dll`、`libcrypto/libssl`、`lua52/lua-5.4.4`、`opus.dll`、`zlib1.dll` **一律是运行期 `LoadLibrary`**，不在 IAT 里 —— 所以「.probe_cs 里 DLL 不齐」不是退出原因（且 .probe_cs 已放齐全部 11 个）。
- 结论：退出与依赖无关，是 dump 本身不可执行。

### 1.3 授权链 —— 起跑的真门槛（本轮最关键发现）

原生 CS 启动后**先连授权、再连 JoinServer**：

```
CS ──TCP──> 127.0.0.1:1234      授权端口（硬编码，非 ini 可配）
CS ──TCP──> 127.0.0.1:55970     JoinServer（只有授权通道连上后才发起）
```

抓到的授权请求（`CustomerName = Probe`、`CustomerHardwareId` 派生的 HWID）：

```
C2 00 54 00 16 00 00 00 01 00 00 00 04 00 00 00
50 72 6F 62 65 00 ... (CustomerName, 44 B)
42 46 37 33 45 39 35 33 2D 31 44 46 36 45 36 36 43 2D 30 31 41 33 30 39 39 33 2D 45 31 42 35 31 44 46 44 00
                 ("BF73E953-1DF6E66C-01A30993-E1B51DFD")
```

`dump/MuDevsLicEmulator.exe`（"JPersistent MuDevs 21.1.2 license emulator, reversed by rivotril_"）的应答：

```
C2 00 60 00 16 00 00 00 01 00 00 00 05 00 00 00 04 00 00 00
50 72 6F 62 65 00 ... (回显 CustomerName)
42 46 37 33 45 39 35 33 ... 00   (回显 HWID)
0F 27 00 00 00 00 00 00          (0x270F = 9999，疑似授权天数/期限)
```

**但 emulator 监听 1235，CS 拨 1234** —— 直接同时起两个进程时 CS 只会 SYN_SENT 到 1234，永远不会授权成功。探针里加了一个 1234 → 1235 的 TCP 中转（`probe_cs.py: start_licence_relay`）后链路立刻打通。

授权成功后的可观测后果（这是 F4 03/F4 06 能不能出内容的分水岭）：

| 授权 1234 | CS → JoinServer 55970 | `container[8]`(JS online) | `socket` 全局 | F4 03 | F4 06 |
|---|---|---|---|---|---|
| 无人应答 | **不连** | 0 | `-1` | 静默 | `count=0` |
| 中转应答 | 连接建立 | 仍需 UDP 心跳置 1 | `!= -1` | 可出帧 | 可出条目 |

静态侧对得上（`unpacked_ConnectServer.exe`，imagebase `0x140000000`）：

```asm
; F4 03 分支 sub_1400047C0
14000496d  lea rcx,[container]           ; &unk_14062B8E8
140004974  call sub_140015950            ; (a) JS online && load<=0x400
140004979  test al,al / je  silent
140004981  cmp qword ptr [rip+0x1e767],-1 ; (b) 全局 socket(0x1400230F0) != -1
140004989  je  silent
14000498f  movzx edx,byte ptr [rdi+4]     ; 只取 1 字节 server code
1400049a8  cmp byte ptr [rax+0x34],0      ; (c) entry+52 = SHOW
1400049b2  cmp byte ptr [rax+0x36],0      ; (d) entry+54 = online
1400049bc  mov dword ptr [rsp+0x40],0x03F416C1   ; C1 16 F4 03
1400049c4  movups xmm0,[rax+0x22]         ; entry+34 → 16 字节地址
1400049cd  movzx eax,word ptr [rax+0x32]  ; entry+50 → 端口
1400049d6  mov r9d,0x16                   ; 22 字节
```

`0x1400230F0` 在 `.text` 里只有 `s = -1` 一处写（`sub_1400010D0`），赋值点在 `.themida`（VM）内 —— 即「连 JoinServer 成功后把 socket 塞进全局」这一步被虚拟化，只能靠实跑观察。

### 1.4 其它排查项

- **单实例互斥体**：未观察到。同类互斥不成立；`dump/` 下也没有同族常驻进程。
- **端口占用**：44505 被上一轮探针残留进程占用时，新实例**静默退出**（无日志、无窗口），很容易误判成「起不来」。复跑前务必 `Get-Process ConnectServer` 清干净。
- **GUI 子系统**：`cmd /c start` 与本探针的 `Popen` 表现一致（都会跑起来），只有退出码被 `start` 吞掉 —— 不是起跑门槛。
- **`version.dat`**：可选，缺失不影响起跑（ini 的 `Version`/`VersionFile` 才是 0x05 的数据源）。

---

## 2. UDP 状态通道（本轮新证，服务列表的内容来源）

原生 CS 在 `ConnectServerPortUDP`（55558）上收两种心跳，**没有心跳就没有列表内容**。

### 2.1 GameServer 心跳（head = 0x01）

```
C1 10 01 00 <code u16LE> <load u8> <pad u8> <v0 u16> <v1 u16> <v2 u16> <v3 u16>
```

对应 `sub_1400159A0`：按 `code` 在容器里找条目 → `entry+54 = 1`（online）、`entry+56 = GetTickCount()`、`entry+60 = packet[6]`（load）、`entry+62/64/66/68 = packet[8..15]` 四个 u16。
10 秒无心跳 → `sub_140016510` 把 online 清 0 并记 `[ServerList] GameServer offline (%s) (%d)`。

### 2.2 JoinServer 心跳（head = 0x02）

```
C1 08 02 00 <load u32LE>
```

对应 `sub_140015FA0`：`container+8 = 1`（JoinServer online）、`container+16 = load`。F4 03 的第一道门 `sub_140015950` 就是读这两个：`online && load <= 0x400`，否则只记 `[ServerList][CheckJoinServerState] joinserver is busy [%d/%d]` 并静默丢包。

> 注：这两条是 **CS 的接收侧**格式，不是客户端协议。重写版若要有等价的「服务可被列出」语义，需要自己的状态源（现有 `_host.IsServerOnline` 已等价）。

---

## 3. 帧台账

所有请求均由同一个 TCP 会话发出（原版对同 IP 的连续新连接有节流：第 4 条紧邻连接会被 RST，见 §5）。

### 3.1 accept 后首帧

| 请求 | 响应 | 时机 |
|---|---|---|
| （无） | `C1 04 00 01` | accept 后 **< 1 ms** 主动推送；1.2 s 内再无其它主动帧 |

### 3.2 `0xF4 06` 服务器列表帧

**请求**：`C1 04 F4 06`（4 字节，`frame[4]`/`frame[5]` 完全不读）

**响应（2 条可见且在线）**：

```
0000  C2 00 0F F4 06 00 02 13 00 03 00 14 00 07 00
```

| off | 值 | 语义 | 来源 |
|---|---|---|---|
| 0 | `C2` | 帧类型：16 位长度 | 固定 |
| 1..2 | `00 0F` = 15 | **总长（含头，大端）** | `3 + 2 + 2 + 4×count` |
| 3 | `F4` | head | 回显请求 `[2]` |
| 4 | `06` | sub | 回显请求 `[3]` |
| 5..6 | `00 02` | **条目数 u16 大端** | `LOG` 中 online 且 SHOW 的条数 |
| 7..10 | `13 00 03 00` | entry[0]：code `u16LE`=19、load `u8`=3、flag `u8`=0 | ServerList 第 1 行 + GS 心跳 load |
| 11..14 | `14 00 07 00` | entry[1]：code=20、load=7、flag=0 | ServerList 第 2 行 + GS 心跳 load |

**四种形态实测**（同一份 ServerList 顺序即条目顺序，不排序）：

| 场景 | ServerList | 心跳 | 响应 |
|---|---|---|---|
| 冷启动（无任何心跳） | A/B/C SHOW，D HIDE | 无 | `C2 00 07 F4 06 00 00`（count=0） |
| 1 条 | A(19) SHOW、B(20) SHOW | 仅 20 online（load=7） | `C2 00 0B F4 06 00 01 14 00 07 00`（+ 伴随 `FF 01`） |
| 2 条 | A(19)/B(20) SHOW | 19→load3、20→load7 | `C2 00 0F F4 06 00 02 13 00 03 00 14 00 07 00` |
| 3 条 | A/B/C SHOW + D(22) HIDE | 19→1、20→2、21→250、22→4 | `C2 00 13 F4 06 00 03 13 00 01 00 14 00 02 00 15 00 FA 00` |

由此确定：

- **列表过滤 = `entry+52`(SHOW) **且** `entry+54`(online)**。冷启动 4 条 SHOW 全在但 count=0；HIDE 的 D 即使 online 也不出现。
- **但整个 F4 06 还额外挂在「JoinServer 链」上**（补充实验 T1–T4 + load 扫描，见 §3.6）：没有 JoinServer 的 UDP 心跳、`::s`（CS→JS 的 TCP socket）断开、或 JS 负载 > 0x400 时，即使 GS 心跳齐全，count 依然为 0。
- `load` 字节就是 GS 心跳 `packet[6]` 原样（实测 1/2/250/7 一一对应）。
- entry 的第 4 字节恒 `0x00`（实测 load 取 250 时仍是 `15 00 FA 00`），是占位/对齐字节。
- 帧里**只有 code + load**：没有名称、IP、端口 —— 地址要另发 `F4 03` 拿。
- 长度字段是 **总长**且**大端**，与重写版 `ClientSession.SendServerListAsync` 的写法完全一致。

### 3.3 伴随帧 `C2 00 08 FF 01 00 00 00`

条件（四点实测交叉验证）：

| 操作 | 是否出现 |
|---|---|
| 只连不发（idle 3 s） | 否 |
| 只发 `F4 03` | 否 |
| 发 `0x05`（版本不匹配） | 否 |
| 发 `F4 06` 且 **count > 0** | **是**（同一会话连发两次，两次都跟） |
| 发 `F4 06` 但 count == 0（冷列表） | 否 |

```
C2 00 08 | FF | 01 | 00 00 00      ; 8 字节，head=0xFF sub=0x01，3 字节 0
```

语义未证（`.text` 侧无对应构造点，列表帧本身也是 VM 生成）。从触发条件看，最可能是「列表已就绪/列表变更」的伴随通知。**重写版目前不发这一帧**（见 §4）。

### 3.4 `0xF4 03` 单服连接信息帧

**请求**：`C1 06 F4 03 <code u16LE>`（code 只看 `frame[4]` 一个字节）

**响应（code=20，port 55901）**：

```
0000  C1 16 F4 03 31 32 37 2E 30   2E 30 2E 31 00 FE FF  |....127.0.0.1...|
0010  FF FF E8 00 5D DA                                 |....].|
```

| off | 值 | 语义 |
|---|---|---|
| 0 | `C1` | 帧类型：8 位长度 |
| 1 | `16` = 22 | 总长 |
| 2..3 | `F4 03` | head/sub |
| 4..19 | `31 32 37 2E 30 2E 30 2E 31 00 FE FF FF FF E8 00` | **16 字节地址字段**：`"127.0.0.1\0"` + 6 字节**未初始化残留** |
| 20..21 | `5D DA` | **端口 u16 小端** = 0xDA5D = 55901 |

- code=19 → 末两字节 `6F DA` = 55919 ✓（同一地址字段，尾部残留字节相同 `FE FF FF FF E8 00`）。
- 未知 code=99 → **无响应**（静默丢弃）。
- HIDE 条目（code=22，已 online）→ **无响应**。
- 冷启动（无心跳）→ **无响应**。

> 16 字节地址字段尾部为什么是垃圾：`sub_140016000` 用 `strcpy_s(&src[8]+2, 0x10, ip)` 只覆盖到 NUL 为止，而记录是从未清零的栈数组 `_DWORD src[20]` 整块 `qmemcpy` 过去的，于是尾部保留同进程内的栈残留（本轮稳定为 `FE FF FF FF E8 00`）。客户端按 C 字符串读，不影响功能。

### 3.5 `0x05` 版本握手

**不匹配（请求 `C1 06 05 09 09 09`）→ `C1 A8` 168 字节**：

```
0000  C1 A8 05 01 02 03 94 A0   D8 88 E1 CE 84 AE C6 8C  |................|
0010  A3 CE D2 AC C4 91 CF AB   FC CF AB FC CF AB FC CF  |................|
0020  AB FC CF AB FC CF AB FC   CF AB FC CF AB FC CF AB  |................|
0030  FC CF AB FC CF AB FC CF   AB FC CF AB FC CF AB FC  |................|
0040  CF AB FC CF AB FC CF AB   FC CF AB FC CF AB FC CF  |................|
0050  AB FC CF AB FC CF AB FC   CF AB FC CF AB FC CF AB  |................|
0060  FC CF AB FC CF AB FC CF   AB FC 49 08 90 A0 CC 95  |..........I.....|
0070  A1 DE 8F AA D9 FC CF AB   FC CF AB FC CF AB FC CF  |................|
0080  8C AE D8 8F BA D8 99 BD   AB FC CF AB FC CF AB FC  |................|
0090  CF AB FC CF 93 BB C3 99   BD 85 98 AE DF FC CF AB  |................|
00A0  FC CF AB FC CF AB FC CF                           |........|
```

**逐字段（`C1 A8` 之后）**

| 帧偏移 | 正文偏移 | 长度 | 加密 | 值（本次 ini） | 字段 | 验证方式 |
|---|---|---|---|---|---|---|
| 3..5 | — | 3 | 明文 | `01 02 03` | ini `Version` 解析出的 3 字节 | ini 写 `1.02.03` → 实测 `01 02 03`；默认 `1.05.91` → 实测 `01 05 5B` |
| 6..105 | 0..99 | 100 | XOR `FC CF AB`，key 从 0 起 | `"host.example.com"` + 0x00 填充 | ini `HostURL` | ini 改 `host.example.com` → 解出同值；默认时为 `192.168.1.2` |
| 106..107 | 100..101 | 2 | **明文** | `49 08` = 2121 | ini `FTPPort`（u16 LE） | ini 改 2121 → `49 08`；默认 → `15 00` = 21 |
| 108..127 | 102..121 | 20 | XOR `FC CF AB`，key 重新从 0 起 | `"loginuser"` + 0x00 | ini `FTPLogin` | ini 改 `loginuser` → 同值；默认 `muonline` |
| 128..147 | 122..141 | 20 | XOR `FC CF AB`，key 从 0 起 | `"passuser"` + 0x00 | ini `FTPPasswd` | ini 改 `passuser` → 同值；默认 `muonline` |
| 148..167 | 142..161 | 20 | XOR `FC CF AB`，key 从 0 起 | `"other.dat"` + 0x00 | ini `VersionFile` | ini 改 `other.dat` → 同值；默认 `version.dat` |

- 段边界与 `VersionMismatchFrame.cs` 记录的 `(0,100)(102,20)(122,20)(142,20)` **完全吻合**，XOR key `{FC,CF,AB}` 也吻合。
- 这 162 字节正文**不是一句文案**，而是「让启动器去 FTP 拉新客户端」的一整套参数：**HostURL / FTPPort / FTPLogin / FTPPass / 版本文件名**。静态 dump 里读成 0xFF 的原因就是这些全局在 ini 加载后才填充。
- **匹配（请求 `C1 06 05 01 02 03`，ini `Version = 1.02.03`）→ `C1 04 02 01`**（4 字节）。
- 不匹配时连接**保持打开**，可继续在同一会话里发后续请求。

**超长取值行为（截断实测）**：把 ini 设成 `HostURL`=110 个 `H`、`FTPLogin/FTPPasswd/VersionFile` 各 30 字节，仍回 168 B，解出：

| 字段 | 段长 | 实际内容 |
|---|---|---|
| HostURL | 100 | 99 个 `H` + `\x00`（**截到 99 + NUL**） |
| FTPLogin / FTPPasswd / VersionFile | 20 | 19 个字符 + `\x00`（**截到 19 + NUL**） |

无越界：`FTPPort` 仍是 `49 08`，后续各段完整，进程存活。⇒ 原版是**定长缓冲 + 保证 NUL** 的有界拷贝；重写版应按「截断到 len-1 并补 NUL」实现，不要按整段填充。

### 3.6 补充实验：`F4 03` / `F4 06` 的四道门（同构，逐项加减条件实测）

同一进程、同一 ServerList（A=19 SHOW、B=20 SHOW），按顺序改变外部条件：

| 步骤 | JoinServer TCP(`::s`) | JoinServer UDP 心跳 | GS UDP 心跳 | `F4 06` | `F4 03`(code=19) |
|---|---|---|---|---|---|
| T1 | ✅ 已连 | ❌ | ❌ | `count=0` | 静默 |
| T2 | ✅ | ❌ | ✅ A/B 各一条 | `count=0` | 静默 |
| T3 | ✅ | ✅ load=16 | ✅ | **`count=2`** | **回 22 B** |
| T4 | ❌ 服务端掐断 | ✅ 仍在发 | ✅ | `count=0` | 静默 |

**JoinServer 负载门（`sub_140015950` 的 `load <= 0x400`）对两个帧都生效**，同进程内逐个改 load：

| JS 心跳 load | 0x10 | 0x400 | **0x401** | **0xFFFF** |
|---|---|---|---|---|
| `F4 06` count | 1 | 1 | **0** | **0** |
| `F4 03` | 22 B | 22 B | **静默** | **静默** |
| 日志 | — | — | `[ServerList][CheckJoinServerState] joinserver is busy [1025/1024]` | `… [65535/1024]` |

结论（**两次修正**：最初只写「SHOW && online」，其后一度以为 load 门只属 `F4 03`）：

```
F4 06 与 F4 03 的门禁【完全同构】，四道：
  (1) JoinServer UDP 心跳在 10 s 内（container+8 = 1）
  (2) ::s（CS→JoinServer 的 TCP socket）!= -1
  (3) JoinServer 负载 load <= 0x400（1024 放行、1025 拦截，记 joinserver is busy）
  (4) 目标条目 entry+52(SHOW) && entry+54(online, GS 心跳 10 s 内)
※ F4 03 是「按 code 取单条」，F4 06 是「遍历取全部可见在线条目」——门相同，粒度不同。
```

即**「看得见服但点不进去」不会出现**——JoinServer 掉线或负载超限时，列表和选服一起失效。10 s 超时实测见日志：`[ServerList] GameServer offline (A) (19)` / `[ServerList] JoinServer offline`。

> 顺带否证一个静态推断：`F4 06` 的构造器虽然在 VM 内，但它的**门禁与 `F4 03` 同源**，不是「VM 段无此门」。

**`::s` 单独隔离实验（A/B/C）**——把「JS UDP 心跳」固定为有效（超时 10 s），只动 TCP：

| 时点 | 条件 | `F4 03`(code=19) |
|---|---|---|
| A | JS TCP 在 + 心跳齐 | 22 B |
| B | 掐断 JS TCP，**0.4 s 后**（UDP 心跳 0.4 s 前刚发，online 必为 1） | **静默** |
| — | CS **自动重拨** JoinServer（两次采样：4 s / 7 s） | — |
| C | 重拨建立 + 再补一次心跳 | 22 B 恢复 |

B 唯一变化是 `::s` ⇒ **第二道门就是它**，与 `cmp qword[0x1400230F0],-1` 完全对应。同时得到：CS 对 JoinServer 断链**会自动重拨**，不是只拨一次；**重拨间隔两次采样分别为 4 s 与 7 s，不是固定值**（同一批实验里观察到，故只可写「数秒内」）。重拨成功后列表**自动恢复**，无需重启或重发 GS 心跳（`verify_recover.py`）。

### 3.7 补充实验：CS→JoinServer 的出站内容

在授权中转 + 假 JoinServer（55970）下持续观察 **30 s，`::s` 链上收到 0 字节**：CS 建链后不发任何东西（只等 JS 侧数据）。`C1 5D 50` 这类帧在本环境**未观测到**，既不在 55970、也不在授权端口 1234（授权链全程只有 §1.3 那一问一答）。

**再补一次「客户端 0x01 FF（HWID 登记）」负路径实验**：按 `case 1` 的算法（`frame[3]==0xFF`、74 字节 payload 用 key `{FD,48,FF}` 解出 HWID 串）构造 `C1 4E 01 FF …` 发过去，因 16 字节摘要无法伪造，结果：

```
客户端侧回帧：0 个
JS 侧出站  ：0 字节
日志：12:34:01 [SocketManager][Disconnect] (CGHardwareIdRecv,354)
      12:34:01 [AntiDDos][BannedManualIP][Type:4][ip:][file:CGHardwareIdRecv][line:354]
```

即**摘要校验不通过 = 直接断连并记一条 `BannedManualIP Type:4`**，不产生任何出站。所以 `0x50` 只能靠「真客户端走完完整的 `0x01 FF`」采集，探针造不出来。

---

## 4. 与重写版（`S21-ConnectServer/src`）的差异

| 项 | 原生（实测） | 重写版 | 判定 |
|---|---|---|---|
| `F4 06` 帧头 | `C2` + 总长 u16**大端** | 相同 | ✅ 一致 |
| `F4 06` count | `05..06` u16**大端** | `WriteUInt16BigEndian` | ✅ 一致 |
| `F4 06` 条目 | code u16LE + load + `0x00`，4 B | 相同 | ✅ 一致 |
| `F4 06` 过滤 | SHOW && online，且与 F4 03 同构四门（§3.6） | `VisibleServers` + `GetLoad` | ✅ 语义一致（需确认 `VisibleServers` 已含 online 过滤；另三门对应重写版的 JS 心跳/连接/负载状态机） |
| **`C2 00 08 FF 01 00 00 00`** | 列表非空时**必跟一帧** | **不发** | ⚠️ 差异，是否要补需客户端侧验证 |
| `F4 03` 长度/布局 | `C1 16 F4 03` + 16 B 地址 + 端口 u16LE | 相同 | ✅ 一致 |
| `F4 03` 地址尾部 | 栈残留垃圾（`FE FF FF FF E8 00`） | 补 0 | ✅ 可接受（客户端按 NUL 截断） |
| `F4 03` 门禁 | JS online && load≤0x400 && socket≠-1 && SHOW && online | 前 4 条已实现；`socket≠-1` 无对应（重写版无授权链） | ✅ 语义等价 |
| `0x05` 帧壳 | `C1 A8 05` + 3 字节版本 | `VersionMismatchFrame.TryBuild` | ✅ 一致 |
| `0x05` 正文 | HostURL/FTPPort/FTPLogin/FTPPass/VersionFile | 依赖运维手填 `VersionMismatchBodyHex` | ⚠️ **现在可以直接由 5 个配置项生成**，不必再要求「现场抓 162 字节」 |
| `F4 06` 可证性口径 | — | 旧文档写「自定格式、同构未证」 | ❌ **已作废**：本轮黑盒实跑证明布局一致 |

---

## 5. 失败矩阵与未解项

### 5.1 失败矩阵（exe × 前置条件 × 现象）

| exe | 前置条件 | 现象 |
|---|---|---|
| `ConnectServerU.exe` | 任意（DLL 齐/不齐、有无 emulator） | 10 ms 退出，`0xC0000026`，无任何副作用 |
| `unpacked_ConnectServer.exe` | 同上 | 10 ms 退出，`0xFC12A652`，无任何副作用 |
| `ConnectServer.exe`（原件） | 1234 无监听 | 常驻、监听 44505、`0x05`/首帧正常；**F4 06 恒 count=0、F4 03 恒静默** |
| `ConnectServer.exe`（原件） | 1234 有应答、55970 无人监听 | 同上（JoinServer 连接失败 → socket 仍 `-1`） |
| `ConnectServer.exe`（原件） | 1234 有应答 + 55970 有监听 + UDP 心跳 | **全帧可出**（本报告数据） |
| `ConnectServer.exe`（原件） | 44505 已被占用 | 静默退出，无日志（易误判「起不来」） |

### 5.2 未解项

1. **`C2 00 08 FF 01 00 00 00` 的语义**未证：只在「F4 06 且列表非空」后出现，构造点在 VM 内。
2. `F4 06` 的构造器 `sub_140015A80` 仍是纯 VM（`.text` 侧只 `mov dword[rsp+30],7` 后跳 `.themida`）—— 本轮是**黑盒闭合**，静态仍不可读。
3. 授权协议：请求/应答字段（`0x16` 子码、`0x270F`=9999）语义未解；未验证「应答内容是否真的被校验」，只验证了「有应答 → CS 继续连 JoinServer」。
4. 为什么 emulator 监听 1235 而 CS 拨 1234：可能是版本错配（emulator 标 21.1.2）。用中转绕过后不影响取证。
5. 本轮未测：`MaxIpConnection` / `MaxPacketPerSecond` / `BANNED_IP` 的实际阈值（另一份 `CS-AntiDDos取证.md` 已有静态结论）；`LOG_CONNECT`/`CS_LOG` 目录在本配置下**未生成**（`DisconnectLog`/`AntiDDosLogs` 相关，日志只落 `LOG/`）。
6. **CS→JoinServer 建链后 30 s 内零出站**（§3.7）：CS 在 JS 链上只收不发，`C1 5D 50` 未观测到，触发条件未知。
7. ~~每次运行开头都会出现一条 `[SocketManager][Disconnect] (CSocketManager::ServerAcceptThread,715)`~~ **已澄清**：它不是启动兜底清槽。实测（`DisconnectLog=1`）——启动后 5 s 内**无任何客户端连接时该行不出现**；做一次「连上即断」后立刻出现，且前面必带 `WSARecv() failed with error: 10053`。即**715 是接受线程为「连上就消失的对端」打的断连**（本探针早期用 `connect+close` 探活端口，所以每次开头都会看到一条，属探针副作用）。

---

## 6. 附录：复跑方式

```bash
cd "E:/MU单机/S20S21服务端逆向/.probe_cs"
python probe_cs.py          # 全矩阵：F4 06 ×4 形态 / F4 03 / 0x05 / 日志尾
python probe_cs.py --quick  # 只要首帧 + F4 06 + 0x05
```

脚本做的事（`.probe_cs/probe_cs.py`）：

1. 起 `MuDevsLicEmulator.exe`（监听 1235）；
2. 起 `127.0.0.1:1234 → 1235` 的 TCP 中转（**没有这一步就永远拿不到非空列表**）；
3. 起假 JoinServer 监听 `55970`（CS 只需要这条 TCP 连接存在）；
4. 写 `ConnectServer.ini`（`HostURL/FTPPort/FTPLogin/FTPPasswd/VersionFile/Version` 全部设成可辨识值）与 `ServerList.dat`；
5. 起 `ConnectServer.exe`，等 44505；
6. 发 UDP 心跳：`C1 08 02 00 <load32>`（JoinServer）、`C1 10 01 00 <code16><load8>…`（每个 GS）；
7. 单会话走完 `F4 06 → F4 03×3 → 0x05 不匹配 → 0x05 匹配`，再重启进程跑「3 条可见 / 冷列表」两组；
8. 输出同时写 `.probe_cs/probe_out.txt`，末尾附 `LOG/*.txt` 尾 25 行。

本次实测的日志原文（`LOG/2026-10-23.txt`）：

```
[SocketManager] Server started at port [44505]
[ServerList] ServerList loaded successfully
[ServerList] JoinServer online
[ServerList] GameServer online (A) (19)
[ServerList] GameServer online (B) (20)
[ServerList] GameServer offline (B) (20)      ; 10 s 无心跳
[SocketManager] WSARecv() failed with error: 10053   ; 客户端主动断开
```

`DisconnectLog = 1` 时额外可见（本轮实测，可直接用于对齐重写版日志文案）：

```
[SocketManager][Disconnect] (CSocketManager::ServerAcceptThread,715)
[SocketManager][Disconnect] (CSocketManager::ServerWorkerThread,754)
[SocketManager][Disconnect] (CGHardwareIdRecv,354)      ; 0x01 FF 摘要校验失败
[AntiDDos][BannedManualIP][Type:4][ip:][file:CGHardwareIdRecv][line:354]
```

> 同 IP 连续新建连接会被节流：第 4 条紧邻连接直接 RST（`WSARecv 10053` + `ConnectionResetError 10054`）。探针因此改成「一条会话连发多个请求」。复跑时如遇 RST，等 1–2 s 或重启 CS 进程。

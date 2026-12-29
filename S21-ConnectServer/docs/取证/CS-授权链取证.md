# CS 出站链取证：`::s` 到底是什么（授权链 vs JoinServer TCP 链）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> 取证对象：`dump/ConnectServerU.exe`（静态镜像）、`dump/unpacked_ConnectServer.exe`（内存 dump，导入表完好）、
> `dump/MuDevsLicEmulator.exe`（.NET 授权模拟器）、`ida_pseudo/ConnectServer_pseudo/shard_*.json`（4643 函数）、
> `ida_pseudo/JoinServer_pseudo`（4342 函数，做对端交叉验证）。
> 日期 2026-10-23。**未改任何代码**。
>
> **证据标注约定**（本轮踩过 4 次同类坑后立的规矩）：每个数字 / 端口 / 行号都注明**来源**——
> 「伪码行号」「抓包」「IL 反编译」「UI 文案」四类分开写；**UI 文案一律视为"待实测"**，不当一手证据。
> 本轮因此撤回的错误：`25b` 函数归属、`LicenseServerPort 1235`、`Type 1/2` 语义、`#2 起跑即退归因`。

> ⚠ **交叉订正（主 agent 加，2026-10-23）**：两份取证对 `::s` 归属给出相反结论——
> `CS-授权链取证.md` 判为 CS→JoinServer 的 TCP 链，`CS-运行期抓帧.md` 判为授权链
> （依据 `C1 5D 50` 的实际 `send` 走 WndProc）。**行为结论一致**：`::s == -1` ⇒
> F4 03 静默 + F4 06 count=0。~~归属未决，引用时不得只引一份~~；
> ★ **2026-11-04 订正（DOC-03 闭合）**：归属**已终审为 CS→JS 链**——34 号 C1 §三 D3
> CONFIRMED（链条逐环成立 + 本册 §5.3 授权链另有其人 0x14052B820/C2/1234），
> 并有 2026-10-23 活体归因（运行期抓帧 §3.6:掐 JS TCP → F4 03 静默 → 重拨恢复）。
> `S21-ConnectServer/docs/ConnectServer_协议面取证_2026-09-28.md` §3.3 / §12.5 的
> 「冲突未决」口径一并视为已被 D3 取代。
---

## 0. 一句话结论 + 对旧账的重大更正

**`::s` 不是"授权链"，是 CS 主动拨给 JoinServer 的那条 TCP 链的 socket。**
`0xF4 03` 的第二道门 `s != -1` 判的是"我这条到 JS 的 TCP 链还在不在"，不是"授权过没过"。

更正来源（三条独立证据，见 §2/§5）：
1. `::s` = 静态 `CConnection`（镜像 0x1400230E0）的 `+0x10` 成员，该对象经同一条链外发 `C1 5D 50 + IP[16] + HWID[74]`；
2. 这个 93 字节帧在 **JoinServer** 里是**同头同长度、逐字节同构**的协议帧（JS 0x14000A890 `case 0x50`），全服只有 JS 讲 0x50；
3. 真正的"授权链"是**另一个**对象（0x14052B820，C2 帧、5 s keepalive 线程），对端才是 `l1/l2/l3.mudevs.com:1235`／`127.0.0.1:1235`。

⇒ 旧账里 `_功能面对照/15a` 与 `S21-ConnectServer/docs/ConnectServer_协议面取证_2026-09-28.md` §3.3 把它称作
"出站**授权**链"、把 `s != -1` 列为"第一重门"，两处都要改口径（门序也是错的，JS 状态检查在它前面）。

### 0.1 运行期修正（cs-runtime 实测，**优先级高于本文静态推断**）

本文静态结论里有三条被实验推翻/修正，正文相关段落已就地改过并标注：

| 本文原判断 | 实测结论 | 影响面 |
|---|---|---|
| `0xF4 06` 列表不受 `::s` 影响（"看得见服、点不进"） | **推翻。F4 06 与 F4 03 门禁完全同构（四道）**：① JS UDP 心跳 10 s 内 ② `::s != -1` ③ JS 负载 ≤ 0x400 ④ entry(SHOW && online)。两者唯一差别是**粒度**（F4 03 按 code 取单条、F4 06 遍历全部可见在线条目），不是门。⇒ 原版**不存在**"列表有、点不进"的组合，JS 一掉线，列表和选服一起失效 | §1 #3、§4、§8 |
| 授权链端口 = 1235 | **CS 硬编码拨的是 1234**；`MuDevsLicEmulator.exe` 听的是 **1235**（两者不同 ⇒ 直接双起永远授权失败，须加 1234→1235 中转）。**⚠️ 它只解释"授权一直失败/长期 STANDBY"，不解释进程退出**——任务 #2 的退出码是 `0xC0000026`，与授权无关（见 §5.3 注） | §5.3、§7、§8 |
| （未断言）CS 会把 `C1 5D 50` 发到授权链 | 实测**没有**：假 JS(55970) 上 30 s 零字节出站；授权链全程只有一问一答。⇒ "链 A=JS / 链 B=授权"分家**站得住** | §5.2、§9 |

运行期数据源：`取证/CS-运行期抓帧.md`（2026-11-04 迁移注记） §3.6/§3.7，探针 `verify_gate.py` / `verify_links.py` 可复跑。

---

## 1. 结论摘要（逐条 + 证据强度）

| # | 结论 | 强度 |
|---|---|---|
| 1 | `::s` = 镜像 0x1400230E0 的静态 `CConnection` 实例的 socket 成员（`+0x10`，即绝对 0x1400230F0）。它的发送队列就是 WndProc 里用的 `byte_1400A30FC`（= obj+0x8001C = +524316）。**它是 CS→JoinServer 的 TCP 链**，不是授权链 | **强**（地址算术闭合 + 静态初始化 `-1` + JS 侧同构协议） |
| 2 | `0xF4 03` 分支里**确实**判 `if ( s != -1 )`。但它是**第二道**门：第一道是 `sub_140015950`（JS 心跳在线且负载 ≤1024），第三道是目标服记录 `+52 && +54` | **强**（伪码原文，§3） |
| 3 | `::s == -1` 时 `0xF4 03` **完全静默**：不回帧、**连日志都不打**（`sub_140015950` 失败会打 `joinserver is busy`，`s` 这道门什么都不打）。`0xF4 06` 列表**同样被掐**（↔ 原判断"不受影响"已被运行期推翻，见 §0.1）：**两帧门禁完全同构（四道）**，只是 F4 06 遍历全部条目、F4 03 按 code 取单条 | 静默＝**强**（伪码）；四门同构＝**实测强**（cs-runtime 四步加减 + load 扫描 0x10/0x400/0x401/0xFFFF） |
| 4 | `::s` 的拨号目标 = `JoinServerAddress` / `JoinServerPort`（ini，运行时载入 BSS `word_14062B9A0`），由 timer `'g'` 在 `s == -1` 时重拨 `sub_14000E690`；该拨号器是 Themida VM 桩（`jmp 0x140e9874e`），静态不可读 | 对端＝JS **强**（协议同构）；"确实在主动拨" **强**（`dump/LOG/2026-10-01.txt` 32× `connect() failed 10061`、2 s 节拍，§6.1）；端口来源＝**中**（BSS WORD + ini 键 + 55970 常识） |
| 5 | 授权链另有其人：0x14052B820 类，C2 帧、`+0x10` socket、5 s（0x1388 ms）keepalive 线程、8 h（0x1B77400 ms）会话刷新；对端 = `127.0.0.1` / `l1|l2|l3.mudevs.com`，**连通口实测 1234（CS 硬编码）**，模拟器默认听 1235 ⇒ 直连必然失败。协议：请求 `C2 0054 00 16 …`（84 B）、响应 `C2 0060 00 16 … 0F270000`（96 B，尾巴 maxUsers=9999），命令 `0x16 / 0x0BCA / 0x7E2` | **强**（模拟器 IL + 镜像 4 份主机表 + cs-runtime 抓帧逐字节对上） |
| 6 | `MuDevsLicEmulator.exe` 是**假装授权服务器**（.NET 4.0 的 `TcpListener`），**不是** patch 客户端的工具：无 `OpenProcess/WriteProcessMemory/VirtualProtect`，唯一原生导入是 `winmm/uxtheme/user32`（放 mp3 + 主题 + 拖窗） | **强**（元数据 + 导入表 + IL） |

---

## 2. `::s` 是什么：地址级证明

### 2.1 对象布局（`CConnection`，vftable 0x14001C2B0）

| 偏移 | 内容 | 证据 |
|---|---|---|
| `+0x00` | vftable = 0x14001C2B0（镜像内已写好，**静态对象**） | 文件 0x230E0 处 `b0 c2 01 40 01 00 00 00` |
| `+0x08` | HWND（`WSAAsyncSelect` 的目标窗口） | RVA 0x10E8 `mov qword [rip+0x21ff5], 0` |
| `+0x10` | **SOCKET（= `::s`）** | RVA 0x10F3 `mov qword [rip+0x21ff2], -1` → 0x1400230F0 |
| `+0x18` | recv 缓冲 0x80000 | `sub_140002FB0` `memset(a1+24, 0, 0x80000)` |
| `+0x80018` | recv 已收长度 | 524312 |
| `+0x8001C` | send 缓冲 0x80000 = `byte_1400A30FC` | 524316；0x1400230E0+0x8001C = 0x1400A30FC ✔ |
| `+0x10001C` | send 待发长度 = `::len` | 1048604 |
| `+0x100020` | 收包回调函数指针 `f(head, pkt, size)` | `sub_140003160` 唯一一处间接调用 |
| `+0x100030` | CRITICAL_SECTION | `sub_140002F20` `DeleteCriticalSection(a1+1048624)` |

**闭合等式**：WndProc（0x140003E20）用 `send(::s, &byte_1400A30FC[v7], ::len, 0)`；
而 `sub_1400032F0(&off_1400230E0,…)` 里同一块缓冲写作 `(void*)(a1 + v7 + 524316)`、同一个长度写作 `*(DWORD*)(a1+1048604)`；
`524316 = 0x8001C`、`0x1400230E0 + 0x8001C = 0x1400A30FC`。⇒ `a1 == 0x1400230E0`、`::s == *(SOCKET*)(0x1400230E0+0x10)`。
`sub_140017FD0`（静态析构）里 `p____7CConnection__6B_ = &CConnection::vftable; if (s != -1) closesocket(s), s = -1;` 再钉一次。

### 2.2 为什么是 JoinServer 而不是授权服

CS 侧组帧（`sub_140001CB0`，HWID 登记成功后）：

```c
n24001 = 24001;        // 0x5DC1  ->  C1 5D
n80    = 80;           // 0x50
v39 = *(_OWORD *)v4;   // 该客户端 ipaddr 字符串 16B（v4 = &unk_14062BC10 + 112*clientIndex）
…v40/v41/v42/v43 拼 HWID 74B…
sub_1400032F0(&off_1400230E0, &n24001, 93);
if ( dword_14062B990 == 1 ) sub_1400118A0(1, "[AntiDDos][SetHWIDInfo] HardwareId:%s - Ip:%s", a3, v4);
```

JoinServer 侧同头同构（`sub_14000A890`，`switch(head) → case 0x50u`）：

```c
n93 = 93;
*(_WORD *)v62 = 24001;   // C1 5D
v62[2] = 80;             // 0x50
…*(_OWORD *)&v62[3]  = 该服务器记录的 ip（16B）…
…*(_OWORD *)&v62[19/35/51/67/77] = HWID（74B，与 CS 完全相同的 67/77 重叠写法）…
sub_140018B50(&qword_1443155E0, n0x18F, v62, n93);   // 发给请求方
```

**逐字节同构**（`C1 5D 50` + `ip[16]` + `hwid[74]` = 93），且 JS 全库只有这一处 0x50 处理。
CS 是唯一知道"客户端 IP + 客户端 HWID"的进程 ⇒ 这种帧只可能是 CS→JS（JS 再同步给其它服）。
GameServer 的 `case 0x50` 是日/韩版包头重编码表，与本案无关（已排除）。

---

## 3. `0xF4 03` 门的伪码原文（`sub_1400047C0`，行号为伪码行）

```
 111|     case 0xF4:
 112|       n6 = *(unsigned __int8 *)(a3 + 3);
 113|       if ( (_BYTE)n6 == 3 )
 114|       {
 115|         result = sub_140015950(&unk_14062B8E8, n6, (unsigned int)v4);   // 门1: JS 心跳在线且 负载<=0x400
 116|         if ( (_BYTE)result )
 117|         {
 118|           if ( s != -1 )                                                  // 门2: ::s（到 JS 的 TCP 链）
 119|           {
 120|             result = sub_140015E60(&unk_14062B8E8, *(unsigned __int8 *)(a3 + 4));  // 按 code 查记录
 121|             if ( result )
 122|             {
 123|               if ( *(_BYTE *)(result + 52) && *(_BYTE *)(result + 54) )   // 门3: SHOW && GS 心跳在线
 124|               {
 125|                 n66328257 = 66328257;                 // 0x03F416C1 -> C1 16 F4 03
 126|                 v38 = *(_OWORD *)(result + 34);       // 记录 +34 = Ip[16]
 127|                 v39 = *(_WORD *)(result + 50);        // 记录 +50 = Port(u16)
 128|                 return sub_140010740(&off_140125100, (unsigned int)v5, &n66328257, 22);
 129|               }
 130|             }
 131|           }
 132|         }
 133|       }
```

- `sub_140015950` = `if (!*(BYTE*)(a1+8)) return 0; if (*(DWORD*)(a1+16) <= 0x400) return 1; log("joinserver is busy"); return 0;`
  —— `+8` 由 JS 心跳 `sub_140015FA0` 置 1，`+16` = 心跳里的 4 字节用户数。
- **门序更正**：JS 状态判断（115 行）在 `s != -1`（118 行）**之前**。旧文档写反了。
- 记录字段定义来自装载器 `sub_140016000`：`+0 u16 code`、`+2 Name[32]`、`+34 Ip[16]`、`+50 Port(u16)`、`+52 bShow(=="SHOW")`、`+54 bOnline(心跳)`。
- 回帧 22 B = `C1 16 F4 03` + `Ip[16]` + `Port u16 LE`（与旧账一致，本条复核通过）。

---

## 4. `s == -1`（到 JS 的链断）时到底回什么

**什么都不回，也不打日志。** 根据 §3：`s == -1` 时跳过 120~128 全部，落到 129/133 的收尾，`return result`（= `sub_140015950` 的返回值 1），
`sub_140010740`（DataSend）**一次都没被调用**，也没有任何 `sub_1400118A0` 调用。对比：门 1 失败会打 `[ServerList][CheckJoinServerState] joinserver is busy [%d/%d]`，门 3 失败静默。

**客户端可见后果**：客户端发 `0xF4 03` 拿不到回帧 ⇒ 选服时点"进入"无反应（等超时）。

**同类门的旁证**（同一 `::s` 也决定窗口标题栏）：
```c
sub_14000FC60():  if ( !sub_140015950(&unk_14062B8E8,…) || s == -1 )  { 灰字 "STANDBY MODE" }
                  else                                              { 白字 "ACTIVE MODE" }
```
⇒ 原版 CS 主窗口顶部文字在 `::s == -1` 时显示 **STANDBY MODE**（灰），链通则 **ACTIVE MODE**（白）。这是"链断没断"的**外部可观测指示灯**。

**`0xF4 06`（列表）—— 原判断已被运行期推翻，这里改口径**：
分发器层面确实**看不到** `s` 判断（分支体是 VM 调用：`sub_140015A80` → `sub_1407C81EF`，再 `sub_140C2789C`），
**但门在 VM 段里**。cs-runtime 的四步加减实验（同进程、A=19 SHOW、B=20 SHOW）：

| 步骤 | JS TCP(`::s`) | JS UDP 心跳 | GS UDP 心跳 | F4 06 | F4 03(code19) |
|---|---|---|---|---|---|
| T1 | 已连 | 无 | 无 | count=0 | 静默 |
| T2 | 已连 | **无** | A/B 各有 | **count=0** | 静默 |
| T3 | 已连 | 有(load=16) | 有 | **count=2** | 回 22 B |
| T4 | **掐断** | 仍在发 | 有 | count=0 | 静默 |

⇒ **F4 06 与 F4 03 门禁完全同构（四道）**：① `JS UDP 心跳 10 s 内` ② `::s != -1` ③ `JS load <= 0x400`
④ `entry+52 SHOW && entry+54 online`。两者唯一差别是**粒度**：F4 03 按 code 取单条、F4 06 遍历全部可见在线条目。
**原版不存在"看得见服、点不进去"这个组合**——JS 一掉线，列表和选服一起失效。

负载门实测扫描（同进程，只改 JS 心跳里的 load）：

| JS load | 0x10 | 0x400 | 0x401 | 0xFFFF |
|---|---|---|---|---|
| F4 06 count | 1 | 1 | **0** | **0** |
| F4 03 | 22 B | 22 B | 静默 | 静默 |

边界精确 `1024` 放行 / `1025` 拦截，拦截日志 `[ServerList][CheckJoinServerState] joinserver is busy [1025/1024]`。
（我先前写"F4 06 少了 load 门"是错的，以本表为准。）
（静态侧"IDA 重建不出 F4 06 的门"只是**重建不出**，不等于没有；这条我判错了，以实测为准。）

> 对我们重写版的直接含义：**"永远能选服"不是只差 F4 03，而是列表和选服两处都会永久可用**。
> 差异面从"1 个静默帧"扩大到"两个入口 + 一个 UI 状态灯"，见 §8。

---

## 5. 外发帧台账（CS 主动外发，全部方向）

### 5.1 客户端面（CS→客户端，`sub_140010740` / CSocketManager::DataSend）
不属本条线，旧账已列（`C1 16 F4 03`、`C1 04 02 01`、`C1 A8` 版本公告、`C2 F4 06` 列表）。此处只补两条：

1. **F4 03 的回帧是 22 B，无 server code 字节**（4+16+2）。
2. **F4 06 的三种实测形态**（cs-runtime 抓帧）：
```
0 条：C2 00 07 F4 06 00 00                                             (7 B)
2 条：C2 00 0F F4 06 00 02 | 13 00 03 00 | 14 00 07 00                 (15 B)
3 条：C2 00 13 F4 06 00 03 | 13 00 01 00 14 00 02 00 15 00 FA 00       (19 B)
```
   布局：`C2 | 总长 u16BE | F4 | 06 | count u16BE | {code u16LE, load u8, 0x00}×N`；非空时后面还会跟一帧 `C2 00 08 FF 01 00 00 00`。

> **两帧在门禁失败时的行为不同——这是最容易写错的一处**：
> `F4 06` 回 **7 B 的 `C2 00 07 F4 06 00 00`（count=0，客户端渲染成空列表）**；
> `F4 03` **什么都不回**（客户端点"进入"无反应）。
> ⇒ 重写版的自测断言必须分开写：列表侧 `Assert(count == 0)`、选服侧 `Assert(noPacket)`。
> 若把两者混成"都不回包"，测试会因为"错的实现也能收不到包"而**永远绿**。

### 5.2 出站链 A：CS→JoinServer（`::s`，对象 0x1400230E0）

| 帧头 | 长度 | 载荷 | 调用点 | 触发 |
|---|---|---|---|---|
| `C1 5D 50` | 93 | `Ip[16]`（客户端 IP 字符串，NUL 填充）+ `HWID[74]`（客户端上报并校验通过的 HWID） | `sub_140001CB0` 尾 → `sub_1400032F0(&off_1400230E0, &pkt, 93)` | 客户端 `0x01 FF` HWID 握手校验通过（`sub_140005110` 16 B 摘要 OK）且该 IP 首次登记（`v8+128` 未置位） |
| （未知） | — | VM 内的授权/心跳帧 | 只剩 `sub_1400032F0` 一个静态调用点，其余调用方在 .themida | — |

> 该链**收**方向：`sub_140003160` 只认 `C1`（1 B 长度）/`C2`（2 B 大端长度）两种头，长度 3..0x80000，然后把
> `f(head, pkt, size)` 交给 `*(obj+0x100020)`（回调指针由 VM 里的拨号器安装，静态取不到函数体）。
> 即：**这条链是双向的**，JS 可能向 CS 下发东西（未证）。
>
> ⚠️ 运行期校正：用假 JoinServer 在 55970 上建链后 **30 s 零字节出站**（CS 只收不发）。
> 但这不是"机制不明"——静态侧 `sub_140001CB0` **全库只有一个调用点**（`0x1400047C0` 的 `case 1` → 客户端 `0x01 FF` 校验通过分支），
> 所以 `C1 5D 50` 的**唯一触发条件就是"有客户端完成 HWID 登记"**；那 30 s 里没有客户端连上来，零字节是必然。
> ⇒ 想观测它：让**真客户端**（或能过 `sub_140005110` 16 B 摘要的探针）连 CS 并走完 `0x01 FF`，同时在 JS 侧抓包。

**负路径已实测（cs-runtime 造帧）**：手搓 `C1 4E 01 FF <74 B>` 发进去后 —— 客户端回帧 0 个、JS 侧出站 0 字节、日志两行：

```
[SocketManager][Disconnect] (CGHardwareIdRecv,354)
[AntiDDos][BannedManualIP][Type:4][ip:][file:CGHardwareIdRecv][line:354]
```

三个结论：
1. 帧**被正确解析进了 `case 1`**（否则不会打出 `CGHardwareIdRecv` 这个 proc 名）⇒ 顺带实证了 `a3` 就是**帧首**：
   `frame[2]=head(0x01)`、`frame[3]=sub(0xFF)`、`frame[4..77]`=74 B 载荷（我一直按伪码 `a3+3`/`a3+4` 这么读，现在有实测背书）。
2. **16 B 摘要过不了 ⇒ 直接断连 + 就地记一条 `BannedManualIP Type:4`（硬封）**，不重试、不落地 HWID、不发 0x50。
   即：`0x01 FF` 是"要么过摘要、要么本 IP 立即进硬封名单"的二值门，没有中间态。
   实录原文 `[AntiDDos][BannedManualIP][Type:4][ip:][file:CGHardwareIdRecv][line:354]`——**注意两点**：
   ① 这条路径上 **`ip:` 字段是空的**（封禁记录只带 file/line），别按"日志里有 ip"去对账；
   ② `Type:4` 是**本路径的实测值**，`Type` 逐路径不同，不要当成这条日志族的固定类型。
3. 因此 0x50 的采集只能靠**真客户端**（能算出合法摘要）——探针路线到此为止，别再投入。

### 5.3 出站链 B：CS→MuDevs 授权服（对象 0x14052B820）

| 项 | 值 | 证据 |
|---|---|---|
| 端口/端点 | **CS 侧硬编码拨 1234**；`127.0.0.1`、`l1/l2/l3.mudevs.com`（模拟器注明 `l1 = 94.23.120.48`）。**`MuDevsLicEmulator.exe` 默认听 1235**，两者不同 | 主机表：镜像 RVA 0x19740/0x19750/0x19760/0x19770（连同 `Authorization failed.`/`Visit: MuDevs.com` 共 **4 份**，0x197C0/0x198C8/0x19958）；端口：cs-runtime 抓帧（CS 外连 1234，加 1234→1235 中转后握手成功） |
| 帧形态 | `C2 <size BE16> <EX> <command:4> <product:4> <code:4> <customer[32]> <hwid[36]>`，size ∈ [12, 0x2000] | 模拟器 `ReadPacket` IL（**只认 0xC2**）+ `HandleClient` IL；实测请求 84 B = 3+1+4×3+32+36 ✔ |
| 命令 | `0x16`（通用授权）/`0x0BCA`/`0x7E2`（=Client Editor） | 模拟器内联常量 + IL `GetHeaderName`；实测请求第 4 字节 = `16` |
| product | 1=ConnectServer 2=DataServer 3=JoinServer 4=GameServer 5=Client Editor 6=Server Editor | 模拟器 UI 与 `ProductName` IL |
| 请求/响应（实测） | 请求 `C2 00 54 00 16 …`（84 B）；响应 `C2 00 60 00 16 … 0F 27 00 00`（96 B，尾巴 `0x270F`=9999=maxUsers） | cs-runtime `verify_links.py`；与 IL 推断的初响应 96 B 完全一致 |
| 响应（协议细节） | EX=0 → **96 B**（回显 EX/command/customer/hwid，status 与 maxUsers 由服务端填）；EX≥1 → **16 B**（status@4、maxUsers@8）；status 5 = Authorized | `BuildInitialResponse` / `BuildCompactResponse` IL |
| 保活 | 持久会话 + TCP keepalive；CS 侧每 5 s（0x1388）跑一次心跳线程，8 h（0x1B77400）整体重连 | `sub_140013E50`（`GetTickCount()-*(a1+1048664) >= 0x1388`）+ 模拟器 "PERSISTENT SESSION / KEEPALIVE=ON" |
| 失效表现 | `Authorization failed.` + `Visit: MuDevs.com`（向导弹窗文案），HWID 用 `"%08X-%08X-%08X-%08X"` 拼、用 `^[0-9A-F]{8}(-[0-9A-F]{8}){7}$` 校验 | 镜像字符串 + 正则串 |

> 这条链的客户端可见影响**不是** F4 03，而是"授权握手能不能过"。
> 发行包里随身带 `MuDevsLicEmulator.exe` 就是给这条链喂 status=5 的——**但它听 1235、CS 拨 1234**，
> 所以"直接双起"永远握手失败，必须加一条 1234→1235 的本地中转（cs-runtime 实测）。

> **⚠️ 归因收窄（推翻本文前一版，cs-config-surface 提供三条反证）**：
> 端口对不上只解释 **"为什么授权一直失败 / 窗口长期停在 STANDBY"**，**不解释进程起不来**。三条反证：
> 1. `dump/LOG/2026-10-01.txt` 里 `connect() failed 10061` 刷了 32 行、跨 **11:16→21:17 共 10 小时**，进程一直活着
>    ⇒ "对端不可达"的原生表现是**重拨 + 降级**，不是退出。
> 2. 任务 #2 的退出码是 **`0xC0000026` = `STATUS_INVALID_DISPOSITION`**（已核对 Win SDK `ntstatus.h:2409`），
>    这是**异常分发期**的终止码（SEH/ unwind 链无效），不是应用层"授权失败"能产生的码；授权失败最多 `ExitProcess(n)` 或弹框。
> 3. 语义上，`Authorization failed.` 的终点是弹框/STANDBY，链上没有 `ExitProcess` 证据（本文 §9 第 4 条一直标"未证"）。
>
> ⇒ #2 现在最合理的解释是**镜像自身不可运行**（内存 dump / 被打包壳破坏的 `.pdata`+SEH），与授权无关。
> 判别实验：用**原始** `dump/ConnectServer.exe`（未解壳、完整镜像）+ 1234→1235 中转去跑；若它起得来，则 dump 镜像就是元凶。

### 5.4 一张图

```
客户端 ──0xF4 06(列表) / 0xF4 03(选服)──▶ CS ──[链A: ::s, TCP, C1 5D 50 + ip+hwid]──▶ JoinServer :55970(ini)
                                          │                                            └─再同步给各 GameServer
                                          └──[链B: C2 授权帧]──▶ 127.0.0.1 / l1-l3.mudevs.com **:1234**
                                                                （模拟器听 1235，需中转）
```
`::s` 只是链 A。**链 A 断 ⇒ F4 06 和 F4 03 一起失效**（列表空、选服静默）；链 B 断 ⇒ 起不来（弹授权失败）。

---

## 6. 拨号目标是怎么来的

| 链 | 目标来源 | 证据强度 |
|---|---|---|
| A（`::s`） | `JoinServerAddress` / `JoinServerPort`（`.\\ConnectServer.ini [ConnectServerInfo]`） | **中**：CS 镜像内确有这两个键（RVA 0x1C3A8/0x1C3C0）；端口经 `word_14062B9A0`（BSS，运行时写入）传进 `sub_14000E690` 第 3 参；对端＝JS 由协议同构证明。ini 读取代码在 VM 里，无法逐行引用 |
| B（授权） | 硬编码 4 元组 `{127.0.0.1, l1, l2, l3.mudevs.com}`，**端口 1234 硬编码**（VM 内立即数：镜像里搜不到 ASCII "1234"/"1235"，也搜不到绝对地址常量引用） | **强**（4 份主机表 + cs-runtime 抓帧确认外连 1234） |

**关于 ini 里的两个授权键**（历史账里被误读成"授权服地址"）：
```
EuropeLicenseServer    (0x1C508)   ← 读成 INT 后**丢弃**（DataServer 同名实现见 _x_e890.txt:57-61，返回值没人用）
NewLicenseServer       (0x1C520)   ← 读成 INT 后转 bool（老/新授权协议开关），与"地址"无关
```
实测 ini（`.bak_吊炸天ini_20260906/ConnectServer.ini`）：`CustomerName = 739` / `NewLicenseServer=1`。
⇒ **没有任何 ini 键能改授权服地址**；想改只能改二进制或让 127.0.0.1 顶上。

### 6.1 运行期旁证（cs-config-surface 提供，本文复核）

`dump/LOG/2026-10-01.txt`（CS 自己的日志）里有 **32 行**
`[Connection] connect() failed with error: 10061`（WSAECONNREFUSED，"连了但没人监听"），
时间戳成对间隔 **2 s**（如 `11:22:01 / 11:22:03 / 11:22:05`），中间夹着"能连上的安静期"（11:16:29 → 11:21:59 之间空白）。

三点读数：
1. **推翻"原版 CS 从不拨 JoinServer"**（`S21-ConnectServer/src/ConnectServer.ini:27-30` 那句注释）——
   日志来自 `sub_140002FB0` 内的 `sub_14000EA60(&off_140123140, 0, aConnectionConn)`，那是 `CConnection` 的 connect，不是 UDP 心跳路径。
2. **反向定死 timer `'g'` 的周期 = 2000 ms**：重拨只发生在 timer `'g'`（`if (::s == -1) sub_14000E690(...)`），
   失败即 `::s` 保持 -1、下一拍再拨 ⇒ 失败节奏 = 定时器周期。这条把"拨号节拍"从推断变成实测。
   （对比：授权链 0x14052B820 的内部节流是 5 s / 8 h，节奏对不上，可排除这些日志来自授权链。）
3. **断链→恢复的时间不是固定值**：cs-runtime 两次采样为 **4 s** 与 **7 s**（`verify_sgate.py` 7 s / `verify_recover.py` 4 s），
   同机同条件差一倍 ⇒ 只能定性为"**数秒内自动恢复**"；SLA 若必须给数字，用**上界 ≤10 s**，别写"约 7 s"。
   （机制上合理：2 s 一拍只决定"最早何时再试"，真正恢复还要等 connect 成功那一拍 + 一次 JS 心跳。）
4. 该场景下 CS 就是常态 **STANDBY MODE**（§4 的状态灯），但窗口/端口服务照旧起来 ⇒ "起得来、但选不了服"是可复现的正常故障态。

> 附带结论（给实现）：重写版若补链 A，`[Connection] connect() / WSAAsyncSelect() / recv() / send() / Protocol header|size error`
> 这族日志本身就是**行为缺口的上游症状**，不是文案问题——`[Connection] connect()` 成功与否是"链 A 起没起"的第一观测点。

---

## 7. `MuDevsLicEmulator.exe` 的角色

**结论：假装授权服务器，不 patch 客户端。**

| 证据 | 内容 |
|---|---|
| PE | .NET 4.0（`BSJB` + `v4.0.30319`），EP RVA=0，只有 `.text`/`.rsrc`；`.text` 里 2.2 MB 的"随机字节"是内嵌 mp3（`MuDevsLicEmulator.Game8BitOn.mp3`） |
| 类型 | `Program` / `LicenseServer`（`TcpListener`+`TcpClient`+`acceptThread`+`ReadPacket/ReadExact/ReadFixedString/ConfigureKeepAlive`）/ `MainForm`（WinForms 面板、日志 ListView、播放器） |
| 原生导入 | 仅 `winmm.dll`(mciSendString)、`uxtheme.dll`(SetWindowTheme)、`user32.dll`(ReleaseCapture/SendMessage) —— **无 `OpenProcess/WriteProcessMemory/VirtualProtect/CreateRemoteThread`**，物理上不可能改别人的内存 |
| 监听 | `IPAddress.Loopback` + 端口 **1235**（`SERVER ONLINE // 127.0.0.1:1235`、`TCP 1235 // PERSISTENT // v1.2.1`） |
| 自述 | `KNOWN LICENSE ENDPOINTS: l1.mudevs.com:1235 - primary (94.23.120.48) / l2 / l3 / 127.0.0.1:1235 - local emulator` |
| 作者 | `coded and reversed by rivotril_ // 2026 // v1.2.1`；`SUPPORTED OFFICIAL BUILD: ServerVersion 1.04.05 / FileVersion 21.1.2.0` |
| 与 CS 的交互 | 链 B。**端口对不上**：CS 拨 **1234**、模拟器听 **1235** ⇒ "直接双起"必然 `Authorization failed.`；cs-runtime 加 1234→1235 中转后握手成功（`C2 0054 00 16…` → `C2 0060 00 16…0F270000`）。**它不参与 F4 03/F4 06** |
| 无控制台 | WinForms 程序、无控制台窗口，**看不到它的内部日志**（想验证"有没有收到 0x50"只能抓包或反编译，不能看它 UI） |

---

## 8. 落地建议：保真模式 vs 私服模式

先把概念拆对——**这是两条独立的链，不要合成一个开关**：

```
[ConnectServerInfo]
; ── 链 A：到 JoinServer 的 TCP 链（原版 ::s）。
; 开 = 还原"链断则 F4 06 空列表 + F4 03 静默 + 标题转 STANDBY MODE"（原版是三个入口一起失效）
RequireJoinServerLink = 0
; 链 A 连上后是否把每个客户端的 IP+HWID 用 C1 5D 50 报给 JS（原版行为，GS 侧 HWID 封禁依赖它）
RegisterClientHwidToJoinServer = 0

; ── 链 B：MuDevs 授权链。Off=不建链（我们不需要授权）；Client=按原版协议去连
LicenseLinkMode = Off
LicenseServerHost = 127.0.0.1
LicenseServerPort = 1234        ; 原生值就是 1234；市面 emulator 默认听 1235，两者需中转
```

| 模式 | `RequireJoinServerLink` | `LicenseLinkMode` | 行为 |
|---|---|---|---|
| **私服（默认）** | 0 | Off | F4 06 只按 SHOW/online/心跳呈现，F4 03 只查 JS 心跳 + SHOW + online ⇒ **列表和选服都永久可用**；不产生任何外连 |
| **半保真**（推荐给要"像原版"的运营） | 1 | Off | 自建一条到 JS 的 TCP 链；链断则 **F4 06 返回空列表 + F4 03 静默 + 标题转 STANDBY MODE**（与原版三处一起失效一致） |
| **全保真**（复现盗版检测） | 1 | Client | 额外按 `C2 … EX/command/product/code/customer/hwid` 拨 1234，status≠5 就拒绝启动 |

默认值必须全 Off：私服场景下多一条外连没有任何收益，且 `127.0.0.1:1234` 没进程时会拖慢启动（外加 2 s 一次重拨的日志噪音）。

**另外两点判断**（这两条比开关本身更重要）：
1. **不要**把 `RequireJoinServerLink` 默认开。原版这条门是"授权/反克隆"的连带伤害（链 A 断其实等价于 JS 不可达），
   我们的重写版已经有 JS 心跳门（`+8`/`+16`）覆盖了真实语义；再叠一条 TCP 门只会让"JS 端口被防火墙挡住但 UDP 通"的部署莫名**列表空 + 选不了服**。
   注意这条门是**三处**（F4 06 / F4 03 / 窗口标题），实现时要一起动，否则会出现"半开"状态——原版不存在这种状态。
2. **`RegisterClientHwidToJoinServer` 是真缺口，不是可选装饰**。原版 CS 是唯一把"客户端 IP+首次上报的 HWID"喂给 JS 的进程，
   JS 再同步给各 GS；我们的重写版完全不发 ⇒ GS 侧 `BanMacInfo`/`AllowConectionManager` 这类按 HWID 的封禁与计数**永远拿不到数据**。
   建议做成独立开关（默认 0，避免打到还没实现 0x50 的自家 JS），并在 JS/GS 两侧把 0x50 收包一起补上。
   ⚠️ 运行期实测：假 JS 上 30 s **零字节出站**——这不是反证。静态上 `sub_140001CB0` 只有一个调用点（客户端 `0x01 FF` 通过 `sub_140005110` 摘要校验），
   所以 `C1 5D 50` 的触发条件就是"有客户端完成 HWID 登记"；没人连 CS 时必然零字节。实现时把它挂在 HWID 握手成功事件上即可。

---

## 9. 仍未证清单（含"2 分钟决定性实验"）

1. **`0x50` 未观测到真实出站**：运行期在假 JS 上 30 s 零字节。但静态上 `sub_140001CB0` 只有一个调用点（客户端 `0x01 FF` 校验通过），
   所以"零字节"= 那 30 s 没有客户端完成 HWID 登记，**不是机制不明**。要补齐只需一次"真客户端/合法探针连 CS + JS 侧抓包"。
   （语义方向"推送 vs 拉取同步"仍二选一未证，但不影响"对端是 JS"。）
2. **`word_14062B9A0` 到底是端口还是 `WSAAsyncSelect` 的消息号**：它是 BSS 里的 WORD，拨号器第 3 参按 WORD 传。
   若是端口 ⇒ 来自 `JoinServerPort`；若是消息号 ⇒ 端口是 VM 立即数。（我的判断：端口，因为 1026 是编译期常量不该在 BSS。）
3. **链 A 的收包回调 `*(0x1400230E0+0x100020)` 解析什么**：指针由 VM 里的拨号器安装，静态取不到；只知道外层分帧是 C1/C2、按 head 分发。
4. **授权不过时 CS 是否 `ExitProcess`**：只有 `Authorization failed.` 文案，无伪码；且 `dump/LOG` 显示"对端不可达"能撑 10 小时不退出
   ⇒ 倾向"不退出、只降级"。任务 #2 的 10 ms 退出已与授权解耦（`0xC0000026` = `STATUS_INVALID_DISPOSITION`，见 §5.3 注），
   那是**镜像/异常分发**问题，不是本链问题。
5. ~~**`0xF4 06` 是否也受某道门约束**~~ **已闭**：受，且与 F4 03 **四道门完全同构**（含 JS 负载门，§0.1 / §4）。原"不受"判断作废。

### 决定性实验（**已由 cs-runtime 全部跑完，留作复现配方**）

| 步骤 | 实测结果 |
|---|---|
| ① 只起 CS、不起 LicEmulator | 起不来（`0xC0000026`）—— **与授权无关**，是镜像/异常分发问题；授权失败本身只表现成 STANDBY，见 §5.3 注 |
| ② 起 JS + CS 看窗口顶部 | **ACTIVE MODE**（白）；掐断 55970 的 TCP ⇒ 立刻 **STANDBY MODE**（灰） |
| ③ STANDBY 下用客户端选服 | **列表空（F4 06 count=0）+ 选服静默** —— 双向失效，"看得见服点不进"不成立 |
| ④ LicEmulator 侧看有没有 0x50 | **看不到**（WinForms 无控制台）；抓包显示 CS 在 JS 链上**零字节出站** ⇒ 0x50 未发出 |

复现脚本：`_功能面对照/impl/` 下 `verify_gate.py`（四步加减）、`verify_links.py`（链 A/B 抓帧），细节见 `CS-运行期抓帧.md` §3.6/§3.7。

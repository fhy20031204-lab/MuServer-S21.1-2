# Lane C1 · 原生侧证据独立复核（第 34 轮裁决 · 2026-10-26）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/cs-gap/ 或 cs-audit34/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> **立场**：只读。未改任何 `.cs`/`.ini`/既有文档，未跑 `dotnet build`，未跑 exe，未做 `git` 写操作。
> 允许的动作：`Read`/`grep`/`python`（解析 shard JSON）/`ls`/在 `dump/*.exe` 上做**只读字节检索**。
> **本环境未运行原生 CS**。所有「原生会怎么做」只有两种标注：**〔静态〕**（IDA 伪码 / `.ida-mcp/_cs/*.c` / `ida_pseudo` 4,643 函数）
> 与 **〔盘上一手〕**（`dump/` 下的原生历史产物 / 原生镜像字节）。**没有**任何「原生实测」。
> 本 lane 唯一写入点 = 本文件。
>
> **编号说明**：任务书写「§一～§八 按 D1~D8 各一节 / §九 双方都错或都漏 / §十 仍不可证」，但待裁决清单有 9 条（D1~D9）。
> 本稿按 **D1~D9 → §一~§九**，**双方都错或都漏 → §十**，**仍不可证 → §十一**。
>
> **一手语料复算基线**：`python json.load` 10 个 shard 求并集 = **4,643 函数**（与 32/34 号一致）。

---

## §〇 裁决总表

| # | 争议点 | A 的说法 | B 的说法 | **本 lane 判决** | 置信 | 一手出处 |
|---|---|---|---|---|---|---|
| **D1** | GATE-01 残留：head 到、sub 未到，原生关不关线 | 半修·P2（原生 `default:` 不看 sub 直接关） | 已闭合 | **CONFIRMED（A 对，B 错）**：白名单 `switch(v12)` 在尺寸充分性检查**之前**，`default:` → `LABEL_41` 打 `invalid packet` + enabledType 3 + 关线。`C1 80 12`(3 B) **关线**，不等待 | **高** | `0x140010280.c:112-145` |
| **D2** | 原生重拨周期与 10061 日志 | 原生 4~7 s 且 10060/10061 静默 | 盘上 32 条 10061、逐次记、周期 2 s；ini 注释错 | **混合**：**「原生逐次记 10061」= 真（B 对，A 的静默说被否证）**；**「静默」这一静态读法被盘上产物 + 日志槽闭合反证为伪码失真**。但 **B 的「周期 2 s」不完整**：突发内 2 s（8/9 个突发），突发被截断在 2~4 次，突发间 66~33,089 s ⇒ 原生**持续**重拨率远低于 1/2 s。A 的「4~7 s」是**恢复时延**，与重拨周期是两个量（两者都没混淆到不可救，但 A 用它当周期用了） | **高**（记日志）/**中**（周期精确值） | `dump/LOG/2026-10-01.txt` 全 36 行 · `0x140002fb0.c:20-35` · `0x14000ea60` slot0 · `0x1400118a0` 尾 |
| **D3** | `::s` 归属 = CS→JS 链 | 未覆盖 | 地址算术一手判定成立 | **CONFIRMED（链条本身逐环成立）**，且 B 的两条「残留不确定」需**修正**：① 授权链 `sub_140013DC0` 走**成员形** `sub_1400034B0(a1)`，与 `byte_1400A30FC` 完全不相交；② 10061 **能**归链——`CS-运行期抓帧.md:316-325` 已用活体 A/B/C 实验把 `::s` 钉到 `0x1400230F0`（`word_14062B9A0` 1 读 0 写本 lane 复核**成立**，但不足以否归链） | **高** | `0x140003e20.c:82-126,155-157` · `0x1400047c0.c:119` · `0x140013dc0.c:9-11` |
| **D4** | 原生 715 审计支 | AUDIT-01 已落地 | 715 整支消失，B-23 半闭合 | **事实 CONFIRMED（B 对）/定性修正**：715 是**独立**原生日志点（`0x140010dd0.c:112-117`，caller=`CSocketManager::ServerAcceptThread`），与 555（`0x140011050:90`，caller=`CSocketManager::OnRecv`）**两个函数、两个 caller、两个行号**，不是同一处被反编译成两个数字。但差异面**只有审计行的 caller/line**（断连+日志语义两者相同）⇒ **P3 归因差**，不足以判「B-23 只闭合一半」 | **高** | `0x140010dd0.c:107-117` · shard `0x140011050:78-96` · `0x140010900` |
| **D5** | 原生 93 B 发送门控 = 每 IP 一次？ | 未覆盖（A 的 N4-A-01 是另一条） | P2 真缺口 GATE-JS-01 | **CONFIRMED（B 对）**：容器是 `std::map`（**红黑树**，键 = 每 IP 一条字符串节点），`+128` = type（由 `sub_140001920`/`sub_140001B10`/`sub_140001CB0` 三处写 1/2/3/4）、`+104` = 该记录里 HWID `std::string` 的长度字段。门为假 ⇒ **整块跳过**（含 `:162` 的 93 B 发送）。同一 IP 第 2 个客户端（不同 HWID）**原生不发** | **高** | `0x140001cb0.c:44-57,95-118,134-165` · `0x140010c20.c:28` · `0x140001b10` 尾 |
| **D6** | 老季 `wsJoinServerCli` 零实例化 | 未覆盖 | 零实例化 ⇒ 32 号 §5.2「S9.5 是真实先例」不成立 | **CONFIRMED（B 对）**：S9.5/S12 的 **CS 全目录**命中只有 `#include` + 类自身定义/实现；**类实例只在 GameServer 侧**（`wsJServerCli`/`wsDataCli`/`wsExDbCli`/`m_AuthServer`）。B 的 `h:26` 行号有小 slip（`m_SendBuf` 实为 `:34`，`MAX_WS_BUF_LEN=819200` 在 `:16`）；`cpp:220-291` 入站循环如 B 所述，**且** S9.5 无头校验/无尺寸门 | **高** | grep 台账见 §六 |
| **D7** | 原生 egress 面 | 未直接覆盖 | F-19 老季独有成立 | **CONFIRMED，且比 B 更强**：`sendto`/`WSASendTo` 在 4,643 函数 **0 命中**；`send(` 仅 3 个函数、`WSASend(` 仅 2 个；**UDP 线程 `sub_140011670` 只有 `recvfrom`、零出站**（不只是没有 sendto）。`sub_1400032F0` 业务调用者**唯一** = `sub_140001CB0` ⇒ CS→JS 链上无注册帧/心跳帧/token 帧 | **高** | §七 扫描表 · `0x140011670.c:26` |
| **D8** | `dump/` 未挖尽旁证 | 未覆盖 | 「值得读一次」（§八.15） | **两条猜测都被否证，但方向反过来**：`dump/AllowableIpList.txt`（19 B，内容 `\n"127.0.0.1"\nend`）**是原生 JoinServer / DataServer 的产物，不是 CS 的**（CS 镜像里连 `AllowableIpList` 这个字符串都没有）⇒ F-26/E-14 的「CS 无白名单门」拿到**新的硬证据**；主侧 JS 侧的 AllowableIpList 判定则**被原生 JS 坐实为忠实**（`CAllowableIpList` + `AllowableIpList.txt reloaded`）。`dump/BadSyntax.txt`（13 B，`//Syntax\nend`）属 **DataServer 的 `CBadSyntax`**，与 `sub_14000EE90` 无关 ⇒ 主侧 D-02 **不需要**复刻 BadSyntax | **高** | 镜像字节检索 · §八 |
| **D9** | C2 声明尺寸落在 `[3, headerSize)` | 主侧关门 + 打原生取值域外的 `Size:3`；原生入队派发、**连接存活** | 未覆盖 | **双方都不完整**：①「`[1] Protocol size error` 的原生门是 `n3_1 < 3`，故 `Size:3` 确实在原生取值域外」——**A 对**；② 「原生连接存活」——**A 错**：`C2 00 03 05` 只消费 3 B，剩下 `05` 被当新帧头 → `0x140010280.c:65-75` → enabledType **4** + `DataRecv 333` → **原生也关线**；③ 真正的分歧是**方向反了**：原生在这一支**多写了 enabledType 4（硬封）**、并**多派发一条 3 B 截断帧**，主侧两条都没做 ⇒ 主侧在此支是**更宽**，不是 A 说的「加严」 | **高** | `0x140010280.c:76-79,112-121,143-145,190,206-214` · `MuPacketStreamDecoder.cs:220-231` |

**A 被推翻/修正：3 条**（D2 的「原生静默」= 否证；D9 的「原生连接存活 / 主侧加严」= 否证；D1 无争议但 B 被推翻）。
**B 被推翻/修正：3 条**（D1「已闭合」= 否证；D2「突发内严格 2 s」不全 + 「原生周期 2 s」低估截断；D4「只闭合一半」定性过重；D8 两条猜测方向反了）。
**B 被独立确证：D3/D5/D6/D7 四条核心论证全部成立。**

**哪一条直接改变修复方向**：**D5**（+D3）。D5 判实 ⇒ 主侧 `ConnectServerHost.cs:1076` 的 `ForwardHardwareId` 必须搬进 `AntiDdosGuard.cs:262-264` 那道门的**里面**（原生 `0x140001cb0.c:134` 把「写 HWID + 发 93 B」关在同一道每 IP 一次的门内）。这一动同时消掉 A 的 N4-A-01 的前半（每个客户端都往 JS 灌一条服务块 ⇒ 三张无界表爆炸）——**它比 A §〇 列的「最该动手三条」里的 N4-A-02/N4-A-06 更该先做，因为它一行代码就能把 JS/GS 两侧的无界增长源头掐掉。**
第二条改变方向的是 **D9③**：它把「主侧对 `[3,headerSize)` 的处理」从 A 建议的「不关门、静默等待」**反过来**——原生关线且写 enabledType 4，主侧现在既不封也不由 333 关。按 A 的原方向改会把「加严」改成「放松」。

---

## §一 D1 — GATE-01 残留：head 已到、sub 未到时原生关不关线

**结论一句话**：**关线**。原生在「载荷是否充分」这个判断**之前**就已经用 head 字节（`v9[2]` / C2 的 `v9[3]`）跑完白名单，`default:` 分支从不读第 4/5 个字节。**A 对，B 的「已闭合」不成立。**

### 一手原文（`.ida-mcp/_cs/0x140010280.c`，逐字抄录）

入口的字节数门（**只有 `< 3` 这一道，没有 `< 4`/`< 5`**）：

```
39	  n3 = a3[512];
40	  if ( n3 < 3 )
41	  {
42	    sub_140001920(
...
48	      0x12Du);
49	    return 0;
50	  }
```

head 分派（C1 取 `v9[1]/v9[2]/v9[3]`；C2 取 `v9[1]<<8|v9[2]` / `v9[3]` / `v9[4]`；非 C1/C2 → 333 关线）：

```
56	    v10 = *v9;
57	    if ( (_BYTE)v10 == 0xC1 )
58	    {
59	      n3_1 = v9[1];
60	      v12 = v9[2];
61	      n3_2 = v9[3];
62	    }
63	    else
64	    {
65	      if ( (_BYTE)v10 != 0xC2 )
66	      {
67	        sub_140001920(
...
74	        goto LABEL_49;
75	      }
76	      n3_1 = v9[2] | (v9[1] << 8);
77	      v12 = v9[3];
78	      n3_2 = v9[4];
79	    }
```

尺寸门（**下界是 `< 3`，不是 `< headerSize`**）：

```
80	    if ( n3_1 < 3 )
...
94	      goto LABEL_49;
95	    }
96	    if ( n3_1 > 0x800 )
...
110	      goto LABEL_49;
111	    }
```

**白名单 switch → LABEL_41 / LABEL_19 的完整控制流（争议核心）**：

```
112	    switch ( v12 )
113	    {
114	      case 1u:
115	        v14 = n3_2 == 0xFF;
116	        break;
117	      case 5u:
118	        goto LABEL_19;
119	      case 0xF4u:
120	        if ( n3_2 == 3 )
121	          goto LABEL_19;
122	        v14 = n3_2 == 6;
123	        break;
124	      case 0xFEu:
125	        v14 = n3_2 == 0;
126	        break;
127	      default:
128	        goto LABEL_41;
129	    }
130	    if ( !v14 )
131	    {
132	LABEL_41:
133	      sub_1400118A0(1, "[SocketManager] invalid packet (Index: %d, Header: %x,subhead: %x)", a2, v12, n3_2);
134	      sub_140001920(
135	        v29,
136	        a2,
137	        &byte_14062BC10[v5],
138	        3,
139	        aCsocketmanager,                        // "CSocketManager::DataRecv"
140	        0x161u);
141	      goto LABEL_49;
142	    }
143	LABEL_19:
144	    if ( n3_1 > n3 )
145	      break;
```

**「等待」只在 LABEL_19 之后**（`:144 if (n3_1 > n3) break;` → 出循环做残余回搬并 `return 1`），而 `LABEL_19` 的**入口条件是白名单命中**。非白名单 head 在 `:127-128` 直接 `goto LABEL_41`，**永远到不了 `:144`**。

`LABEL_49` → `return 0`，`0x140011050:67-69` 见 0 值再补一次 `OnRecv 537`；同时 `sub_140001920` 自身已在记录上写 enabledType 3（`0x140001920` 尾部 `*(_DWORD *)(v12 + 128) = a4; sub_140010900(&off_140125100, a2, v6, a6);`）。

### 推理（对 `C1 80 12` 这 3 个字节）

1. `n3 = 3` → `:40` 不触发（3 不小于 3）。
2. `:57` head = `0xC1` → `n3_1 = 0x80 = 128`、**`v12 = v9[2] = 0x12`**、`n3_2 = v9[3]` = **越出已收 3 字节、但仍在 2048 B 接收缓冲内的残值**。
3. `:80` `128 < 3` 假；`:96` `128 > 0x800` 假 → 两道尺寸门都不打 `[1]`/`[2]`。
4. `:112 switch(0x12)` → 无一 case → `:127 default: goto LABEL_41` → `:133` 打 `invalid packet (Header: 12, subhead: <残值>)` → `:134-140` `sub_140001920(..., enabledType 3, "CSocketManager::DataRecv", 0x161=353)` → `:141 LABEL_49` → `return 0` → 关线。

**主控提的两种歧义读法裁决**：读法 (a)「声明长 128 > 已收 3 ⇒ 原生先看尺寸、决定等待」**不成立**——尺寸充分性检查（`:144`）在白名单**之后**，且白名单的 key 是 head 字节 `v12`（`:112`），与 `n3_1`/`n3` 无关。原生**在"载荷不足"之前已完成非法头关门**。
（附带：原生这里对 `v9[3]` 是**缓冲内越界读**，读的是上一条帧的残值——这正是 A 在 §四 N4-A-06 里给的「3 B 就够」比 4 B 更省的原因。）

### 对 A/B 的判定

- **A（CONFIRMED）**：`0x140010280.c:128-131` 的表述与原文一致；`C1 80 12` 实测 4.01 s 不断线 vs `C1 80 12 34` 0.00 s 关线，与静态完全自洽。
- **B（REFUTED）**：「已闭合」在本条不成立。主侧 `Common/Protocol/src/MuPacketStreamDecoder.cs` 的原文：

```
102	        headCode = _buffer[headerSize - 1];
103	        if (packetSize <= headerSize)
104	        {
105	            return true;
106	        }
107	
108	        if (_buffer.Count < headerSize + 1)
109	        {
110	            return false;
111	        }
```

`headCode` 在 `:102` **已经拿到**（C1 时 = `_buffer[2]`，3 字节足够），但 `:108-110` 因为要凑 `sub` 而返回 false → `ClientSession.cs:256-261` 走「等待」支。原生在同样输入下**已经关门**。⇒ 主侧缺的正是「head 可用但 sub 缺失」的第三种返回态。

### 对下一刀的影响

按 A 的方向做：head 已到即查白名单，`head ∉ {01,05,F4,FE}` → 353 + enabledType 3（原生同款），只有 head ∈ 白名单才继续等 sub。**级 P2，成本一行返回值语义**。别被 B 的「已闭合」误导而把它排到队尾。

---

## §二 D2 — 原生重拨周期与 10061 日志

**结论一句话**：**「原生逐次记 10061」为真（A 的静态静默说被否证）**；但 **B 的「周期 = 2 s」只描述了突发内节拍**，原生把失败**截断在 2~4 次一条突发**、突发间隔 66 s ~ 9 h，所以主侧 1 s/条的实际分歧倍数**远大于 B 说的 2×**（按同窗口折算是 ~36×，不是 2×）。「恢复时延 4~7 s」（取证 :388 / 抓帧 :322）与「重拨周期」确实是**两个量被混用**。

### 一、`dump/LOG/2026-10-01.txt` 全文件读数〔盘上一手〕

**总行数 36（全部非空）；含 `connect() failed` 的行 = 32；错误码分布 = `10061` × 32，别无他码（0 条 10060、0 条其它）。** 另有 `[SocketManager] Server started at port [...]` 4 行。

| 突发 | 起止 | 条数 | 突发内间隔 |
|---|---|---|---|
| 1 | 11:16:26 → 11:16:29 | 2 | **[3] s** |
| 2 | 11:21:59 → 11:22:05 | 4 | 2 / 2 / 2 |
| 3 | 11:29:22 → 11:29:26 | 3 | 2 / 2 |
| 4 | 11:30:32 → 11:30:36 | 3 | 2 / 2 |
| 5 | 20:42:05 → 20:42:11 | 4 | 2 / 2 / 2 |
| 6 | 21:01:25 → 21:01:31 | 4 | 2 / 2 / 2 |
| 7 | 21:07:03 → 21:07:09 | 4 | 2 / 2 / 2 |
| 8 | 21:13:14 → 21:13:20 | 4 | 2 / 2 / 2 |
| 9 | 21:17:05 → 21:17:11 | 4 | 2 / 2 / 2 |

**突发间间隔**（330 / 437 / **66** / 33089 / 1154 / 332 / 365 / 225 s）。
`Server started` 4 行：`11:16:09 [44405]`、`11:20:36 [55980]`、`11:21:46 [44405]`、`11:27:56 [55980]`。

⇒ **B 的「32 条 / 9 个突发」两个数字本 lane 独立复算一致；但「突发内严格 2 s」不严格**：突发 1 的间隔是 **3 s**。
⇒ **A 与 B 都没注意到「突发被截断」**：如果 timer 'g' 每 2 s 无条件重拨且 `::s` 恒 -1，应当出现连续数百条 2 s 行，而不是 2~4 条后静默 1~19 分钟。原生**10 小时总共只写了 32 行**。

### 二、静态侧原文〔静态〕：伪码确实读作「静默」

```
20	  if ( connect(*(_QWORD *)(a1 + 16), &name, 16) == -1 && WSAGetLastError() != 10035 )
21	  {
22	    if ( WSAGetLastError() == 10060 || WSAGetLastError() == 10061 )
23	      goto LABEL_11;
24	    Error = WSAGetLastError();
25	    [Connection]_connect()_failed_with_error:_%d = aConnectionConn;// "[Connection] connect() failed with error: %d"
26	LABEL_10:
27	    sub_14000EA60(&off_140123140, 0, [Connection]_connect()_failed_with_error:_%d, Error, *(_QWORD *)&name.sa_family);
28	LABEL_11:
29	    s = *(_QWORD *)(a1 + 16);
30	    if ( s != -1 )
31	    {
32	      closesocket(s);
33	      *(_QWORD *)(a1 + 16) = -1;
34	    }
35	    return 0;
36	  }
```

`0x140002fb0.c:9` 另有一道常被忽略的门：`if ( *(_QWORD *)(a1 + 16) == -1 ) return 0;` —— **socket 已是 -1 时连 `connect()` 都不发、也不打日志**，必须先由拨号器（VM 里的 `sub_14000E690`）重建 socket。这是「突发截断」的**唯一静态候选机制**（A/B 均未提）。

### 三、如何调和「伪码读作静默」与「盘上确有 10061」

本 lane 做了一步 A/B 都没做的**闭合归因**：证明这 32 行的生产者只能是 `sub_140002FB0:27`。

1. **字符串唯一性**：4,643 函数全库扫描，`[Connection] connect() failed` 只命中 **1 个函数 = `0x140002fb0`**；`connect(` 也只命中该函数；镜像 `dump/unpacked_ConnectServer.exe` 的字符串面里 `[Connection] connect() failed with error: %d` 存在，且 CS 全镜像只有 5 个文件名串（`.\%s\%04d-%02d-%02d.txt` / `.\ConnectServer.ini` / `ServerList.dat` / `.data` / `version.dat`）——**没有别的 `[Connection]` 生产者**。
2. **日志槽同构**：`sub_140002FB0:27` 走 `sub_14000EA60(&off_140123140, 0, ...)` = **slot 0**；而 `[SocketManager]` 族的 `sub_1400118A0` 最后一行是 `sub_14000EA60((__int64)&off_140123140, 0, "%s", v10)` = **同一个 slot 0**。`sub_14000EA60` 的路径模板正是 `".\\%s\\%04d-%02d-%02d.txt"`、写出格式正是 `"%02d:%02d:%02d %s\r\n"`。⇒ **两类行必然落在同一个 `dump/LOG/` 文件里**，与盘上观测（`[SocketManager]` 与 `[Connection]` 交错同文件、行首 `HH:MM:SS `）**逐字符吻合**。
3. **镜像同一性**：本 lane 另验算了「写日志的 exe」与「被分析的 exe」是否同一构建——`ConnectServerU.exe` 相对 `unpacked_ConnectServer.exe` 整体偏移 0x1800，其 `.rdata` 24 个 0x400 窗口中 **23 个逐字节相同**，唯一差异窗口（0x1fc00）是重定位指针表；两者都含同一 `[Connection] connect() failed with error: %d` 串。⇒ **不能拿「版本不同」当挡箭牌**，静态与盘上必须调和。
4. **反证归零**：A 猜测的「别的日志生产者」不存在（第 1 点）；「`sub_1400118A0` 也能打 `[Connection]`」不成立（全库无第二个调用点）。

⇒ **调和结论**：**`0x140002fb0.c:22-23` 那条「10060/10061 → 跳过 LABEL_10」的分支是反编译/脱壳产物，不是原生行为。** 盘上一手产物压过静态伪码（主控给的优先级正是如此）。

### 四、三个量分开

| 量 | 值 | 来源 | 备注 |
|---|---|---|---|
| **突发内重拨节拍** | **2 s**（8/9 个突发；突发 1 为 3 s） | 〔盘上一手〕 | 只能是 timer 'g' 周期；**静态不可证**——全库 `SetTimer`/`KillTimer`/`timeSetEvent` **0 命中**（在 VM/`.boot` 里），所以 ini 那句「period is not statically recovered」这一半是对的 |
| **重拨次数上限** | **2~4 次后静默 66 s~9 h** | 〔盘上一手〕 | 无人解释；候选机制 = `0x140002fb0.c:9` 的 socket==-1 早退 |
| **断链→恢复时延** | **4 s / 7 s 两采样** | `connect/CS-运行期抓帧.md:322,325`（前人不运行本 lane 的活体） | 与上两条**不是同一个量**；`CS-授权链取证.md:315` 已明写「2 s 一拍只决定最早何时再试」 |

### 五、对 A/B 的判定 + 对下一刀的影响

- **A 的「原生 10060/10061 静默」= REFUTED。** 但 **A 的结论方向（N4-A-04 判 P2）仍成立**，且**更强**：原生 10 h 写 32 行；主侧 1 s + 每条 Warn，同样 10 h = 36,000 行 ⇒ 分歧 **~1000×**（不是 B 的 2×）。⇒ **修复方向照 A 做（降频 + 聚合），但理由要换成「原生逐次记、但原生会截断/退避到分钟级」，不能写「原生不打日志」**——后者已被盘上产物否证，写进代码注释就是把已证伪的结论再钉一次。
- **B 的「盘上确有 10061、逐次记」= CONFIRMED**；「ini 注释『NOT a fixed 2 s』才是错的」= **半对**：`ConnectServer.ini:29` 该句关于「周期」的一半是错的（周期实测 2 s），关于「4~7 s」的一半不是错——那是恢复时延。**注释该改写成分开两行，而不是删掉。**
- **B 的「CADENCE-JS-01 · P3」级判低了一档**：B 的频率论证是「主侧 1 s vs 原生 2 s ⇒ 2×」，而盘上的**持续速率**对比是 ~1000×。该条应回到 A 的 **P2**。
- **B §4.1 #9「原生同样是每次失败一条，故主侧不该套 LOG-01 聚合」= 本 lane 否证**：原生「每次**尝试**一条」，但尝试本身被截断。主侧「每条重试打一条」在原生没有对应物（原生没有无界重试）。聚合/退避该做。

---

## §三 D3 — `::s` 归属 = CS→JS 链？

**结论一句话**：**成立**（链条逐环独立复核通过）。且 B 自己标注的两条「残留不确定」中，**「10061 无法归链」需要撤销**——本 lane 找到前人已有的活体归因；`word_14062B9A0` 的「1 读 0 写」本 lane 复算**成立**。

### 逐环复核（要的是链条本身，不是等式复算）

**① FD_WRITE 分支确实引用 `byte_1400A30FC`，且该分支用的 socket 变量名是 `::s`**〔静态，`.ida-mcp/_cs/0x140003e20.c`〕：

```
76	    if ( (_DWORD)n2 == 1026 )
77	    {
78	      if ( (unsigned __int16)lParam == 1 )
79	      {
80	        sub_140003160((__int64)&off_1400230E0);
81	      }
82	      else if ( (unsigned __int16)lParam == 2 )
83	      {
84	        EnterCriticalSection(&CriticalSection);
85	        s = ::s;
86	        if ( ::s != -1 )
87	        {
88	          len = ::len;
...
94	              v8 = send(s, &byte_1400A30FC[v7], len, 0);
...
106	              j_memcpy(byte_1400A30FC, &byte_1400A30FC[v7], ::len);
...
111	            sub_14000EA60(&off_140123140, 0, "[Connection] send() failed with error: %d", Error);
112	            if ( ::s != -1 )
113	            {
114	              closesocket(::s);
115	              ::s = -1;
116	            }
...
122	      else if ( (unsigned __int16)lParam == 32 && ::s != -1 )
123	      {
124	        closesocket(::s);
125	        ::s = -1;
126	      }
```

`::s` / `::len` / `byte_1400A30FC` 三个全局**只在这个函数里出现**（全库扫描：`byte_1400A30FC` → `0x140003e20` ×3；`::s` → `0x140003e20` ×10；`::len` → `0x140003e20` ×5；别无他处）。**同一 handler 的 FD_READ 支（`:80`）显式对 `&off_1400230E0` 调 `sub_140003160`** ⇒ 1026 号消息 = JS 那条 `CConnection` 的 WSAAsyncSelect 消息，没有第二个解释。

**② `sub_1400032F0` 的队列偏移 = `a1+524316`**〔静态，`0x1400032f0.c`〕：

```
14	  if ( *(_QWORD *)(a1 + 16) == -1 )
15	    goto LABEL_19;
16	  v7 = *(int *)(a1 + 1048604);
17	  if ( (int)v7 > 0 )
18	  {
19	    if ( (int)v7 + (int)n93_1 <= 0x80000 )
20	    {
21	      j_memcpy_0((void *)(a1 + v7 + 524316), p_n24001, n93_1);
```

socket = `a1+16`（`:14/:27/:62`）、队列 = `a1+524316`（`:21/:53`）、队列长度 = `a1+1048604`（`:16/:22/:47/:54`）、CRITICAL_SECTION = `a1+1048624`（`:11-13`）。**B 的两处偏移原文行号即 `:14` 与 `:21`。**

**③ `sub_140001CB0` 的发送目标对象 = `off_1400230E0`**〔静态，`0x140001cb0.c:162`〕：`sub_1400032F0(&off_1400230E0, &n24001, 93);` —— 全库 `off_1400230E0` 只有 2 处引用：`0x140001cb0`（发送）与 `0x140003e20:80`（FD_READ）。

**④ timer `'g'` 分支 `if (::s == -1) → sub_14000E690(...)`**〔静态，`0x140003e20.c:154-158`〕：

```
154	        case 'g':
155	          if ( ::s == -1 )
156	            sub_14000E690(hWndParent, n2, (unsigned __int16)word_14062B9A0, hWndParent);
157	          sub_140013E50(&unk_14052B820);
158	          break;
```

**⑤ 授权链实例 `unk_14052B820` 与上面完全不相交**〔静态，本 lane 新补的一环〕：

```
1 : char __fastcall sub_140013DC0(__int64 a1, WPARAM n104, LPARAM lParam)
...
8 :     case 1u:
9 :       return sub_140003160(a1);
10:     case 2u:
11:       return sub_1400034B0(a1);
12:     case 0x20u:
13:       return sub_140003120(a1);
```

授权链（WM_USER **1025**，`0x140003e20.c:71-73` 转 `sub_140013DC0(&unk_14052B820, …)`）的 FD_WRITE 走**成员形** `sub_1400034B0(a1)`，冲刷 `a1+524316 = 0x14052B820+0x8001C = 0x1405AB83C`；而 `0x1405AB83C` ≠ `0x1400A30FC`。且 `sub_1400032F0` 从不用 `&unk_14052B820` 调（唯一业务调用者是 `0x140001cb0`）。⇒ **两条链在队列、socket、handler 消息号三个维度都不相交。**

### 关键补强：本 lane 找到 B 没用的一条**独立第三源**

`0x1400047c0.c:112-121`（F4 03 处理器）：

```
112	    case 0xF4:
113	      n6 = *(unsigned __int8 *)(a3 + 3);
114	      if ( (_BYTE)n6 == 3 )
115	      {
116	        result = sub_140015950(&unk_14062B8E8, n6, (unsigned int)v4);
117	        if ( (_BYTE)result )
118	        {
119	          if ( s != -1 )
```

`:119` 用的是**裸全局 `s`**（IDA 只在需要与局部消歧时才写 `::s`；本函数无同名局部 ⇒ 与 `0x140003e20` 的 `::s` 同一个对象）。⇒ **F4 03 的 JS 可用性门与 FD_WRITE 冲刷用的是同一个 socket 变量**。再叠 `connect/CS-运行期抓帧.md:316-325`（前人活体）：

```
320	| A | JS TCP 在 + 心跳齐 | 22 B |
321	| B | 掐断 JS TCP，0.4 s 后 | 静默 |
322	| — | CS 自动重拨 JoinServer（两次采样：4 s / 7 s） | — |
325	B 唯一变化是 `::s` ⇒ 第二道门就是它，与 `cmp qword[0x1400230F0],-1` 完全对应。
```

⇒ **`::s` 的地址（`0x1400230F0` = `off_1400230E0 + 0x10`）已由活体实验钉死，不是靠地址算术推的。** 本 lane 另在镜像里验算：RVA `0x230E0`（`unpacked_ConnectServer.exe` 文件偏移 0x1fce0）处 8 字节 = `b0 c2 01 40 01 00 00 00` = `0x14001C2B0` = `CConnection::vftable`，全镜像仅 1 处 ⇒ **`off_1400230E0` 确是镜像里写好的静态 CConnection 对象基址**，其 `+0x10` 就是 socket 成员槽。

**意外收获（同一血统的第三个源）**：S9.5 `wsJoinServerCli.h` 的成员注释偏移 `m_SendBuf // 1C` / `m_SendBufLen // C801C` / `m_RecvBuf // C8020` / `m_RecvBufLen // 190020`，与 S21 原生 `CConnection` 的 `+0x18 recvbuf / +0x80018 recvlen / +0x8001C sendbuf / +0x10001C sendlen / +0x100020 回调 / +0x100030 CS` 是**同一族类的字段角色**（尺寸从 819200 缩到 524288、收发顺序互换）。⇒ `byte_1400A30FC`（=obj+0x8001C）是「CConnection 的发送队列」这一点，被老季脱壳源码独立坐实。

### B 的两条残留的复核

| B 的残留 | 本 lane 复算 | 判决 |
|---|---|---|
| `sub_140002FB0` 两条链共用 | 成立（签名 `sub_140002FB0(a1, cp, hostshort, wMsg)`，wMsg 由调用者给；调用者 `sub_14000E690`/`sub_140013870` 都在 VM）。**但共用不影响 `::s` 归属**：`::s` 只出现在 1026（JS 消息）handler 里 | **事实成立，不影响结论** |
| `word_14062B9A0` 全库 1 读 0 写 ⇒ 10061 无法归链 | 1 读 0 写：**复算成立**（唯一命中 = `0x140003e20:156`）。「无法归链」：**撤销**——`CS-运行期抓帧.md:316-325` 的活体 A/B/C 已把 `::s` 归到 JS 链；`CS-授权链取证.md:312` 另用「授权链内部节流是 5 s / 8 h（B 自己也写了 1388 ms 重连），对不上 2 s 节拍」做过排除 | **B 过虑；本 lane 判归 JS 链，置信高** |

### 对下一刀的影响

`::s ≡ 承载 93 B 的那条链` 成立 ⇒ **F4 门② 与 HWID 上报是同一条链**（XSV-06 的前提得证）。主侧把 `IsJoinServerOnline() = JoinLinkConnected && 心跳新鲜` 合成一个谓词，在原生语义上是**同一条 socket**，不是两条独立资源——所以「拨号失败 ⇒ 列表空」是原生行为，不是主侧新造的耦合。任何「把门②从拨号链路解耦」的提议都是**偏离原生**。

---

## §四 D4 — 原生 715 审计支

**结论一句话**：**715 是一个独立于 555 的原生日志点**（不同函数、不同 caller 串、不同行号，「首笔 vs 稳态」的区分是原生源码里真实存在的），**B 的事实成立、A 的「已落地」在职责面成立**；但差异面只有审计行的 caller/line ⇒ **P3**，不足以判「B-23 只闭合一半」。

### 一手原文

`0x140010dd0.c`（accept worker `StartAddress`）里首笔 `WSARecv` 的失败支：

```
107	        if ( WSARecv((SOCKET)s, (LPWSABUF)&lpOverlapped[1], 1u, &NumberOfBytesRecvd, &Flags, lpOverlapped, nullptr) == -1
108	          && WSAGetLastError() != 997 )
109	        {
110	          Error = WSAGetLastError();
111	          sub_1400118A0(1, "[SocketManager] WSARecv() failed with error: %d", Error);
112	          sub_140010900(
113	            (__int64)dwCallbackData,
114	            i_1,
115	            aCsocketmanager_2,                  // "CSocketManager::ServerAcceptThread"
116	            715);
117	        }
```

同函数其它行号点：`:35 WSAAccept(...)`（失败只 `while` 重试，不打审计）、`:91 closesocket`（满槽，无 caller/line）、`:99 CreateIoCompletionPort` 失败 → `:121-123` `[SocketManager] CreateIoCompletionPort() failed with error: %d` + `closesocket`（**无** `sub_140010900`）。

`0x140011050.c`（worker / IOCP）里的稳态失败支（shard 原文行号）：

```
38:      n754 = 754;
40:      sub_140010900(
43:        aCsocketmanager_3,                      // "CSocketManager::ServerWorkerThread"
44:        n754);
...
58:        n754 = 768;
...
67:        if ( !sub_140010280((__int64)lpThreadParameter, CompletionKey_2, (int *)&lpOverlapped[1].hEvent) )
69:          n537 = 537;
...
78:        if ( WSARecv(
...
89:          sub_1400118A0(1, "[SocketManager] WSARecv() failed with error: %d", Error);
90:          n537 = 555;
92:          sub_140010900(
95:            aCsocketmanager_4,                  // "CSocketManager::OnRecv"
96:            n537);
```

### 全库 `sub_140010900`（断连+审计）/ `sub_140001920`（写 enabledType 后转 `10900`）caller×line 台账〔静态，本 lane python 复算〕

| 函数 | caller 串 | 行号 | 语义 |
|---|---|---|---|
| `0x140010dd0` | `CSocketManager::ServerAcceptThread` | **715** | **accept 线程首笔 WSARecv 失败** |
| `0x140011050` | `CSocketManager::ServerWorkerThread` | **754**（0 字节完成）/ **768**（无 Overlapped） | 稳态 FIN / 异常完成 |
| `0x140011050` | `CSocketManager::OnRecv` | **537**（DataRecv 返 0）/ **555**（重挂 WSARecv 失败） | 门失败 / **稳态**读失败 |
| `0x140010740` | `CSocketManager::DataSend` | **480** / **450**（`Max msg size Type:2`） | 出站失败 |
| `0x140010a50` | `CSocketManager::OnSend` | **632** | 完成包失败 |
| `0x140003e20` | `ConnectServerTimeoutProc` | **84** | 300 s 空闲踢 |
| `0x140010280`（经 `01920`） | `CSocketManager::DataRecv` | **0x12D=301** / **0x14D=333** / **0x161=353** / **0x170=368** | 缓冲 <3 / 头错 / 非法 head / 令牌超限 |
| `0x1400047c0`（经 `01920`） | `CGHardwareIdRecv` | **0x162=354** | HWID 校验失败 |

⇒ 10040 之类的数字**不存在**于原生 caller/line 台账（`sub_140010900` 只吃上面这些值）；若主侧某处出现 10040，那是自造。

### 判定

- **715 vs 555 是两处，不是同一处反编译成两个数字**：`715` 在 `0x140010dd0`（accept 线程，`WSAAccept`+`CreateIoCompletionPort` 之后的**第一次** `WSARecv`），`555` 在 `0x140011050`（IOCP worker，处理完一帧后**重挂**的 `WSARecv`）。caller 串也不同。
- **B（事实对，定性过重）**：主侧 `grep 715` 仅命中 `ClientSession.cs:146` 的注释，无 715 生产者 —— 成立。但主侧 `ClientSession.cs:141-150`（`catch (IOException)` → `[SocketManager] WSARecv() failed with error: %d` + `OnRecv,555`）**覆盖了首读失败的「断连 + 同一条 `[SocketManager]` 行 + 审计」职责**，只是 caller/line 标签取了 555。按 32 号 §一 口径（「日志措辞本身不算差异；码值直接改变可观察行为时除外」），**caller/line 是台账 B-23 在追的字段**，所以记 **P3 归因差**；不是「整支消失」。
- **A（AUDIT-01 已落地）**：在 555/537/754 三支上 CONFIRMED（`ClientSession.cs:117/149/187/251`），B 也承认这三支已落。

### 对下一刀的影响

要补 715 的话，**唯一必要动作**是给主侧一条「首笔读失败」的可区分标注（会话对象上带个 `isFirstReceive` 标志，失败时把审计 caller 换成 `CSocketManager::ServerAcceptThread`/715）。成本 <10 行、P3。**别把它排到 GATE-JS-01 前面。**

---

## §五 D5 — 原生 93 B 发送门控是不是「每 IP 一次」

**结论一句话**：**是每 IP 一次**，容器是 **`std::map<std::string /*IP*/, record>`（MSVC 红黑树）**，门为假时**整块跳过（含 93 B 发送）**。⇒ **B 的 GATE-JS-01 = P2 真缺口成立；主侧「每会话都发」是对照缺口。**

### 一手原文（`0x140001cb0.c`，逐段）

**容器与键（`:44-57`）**：

```
44	  *(_OWORD *)Buf2 = 0;
45	  v4 = (char *)&unk_14062BC10 + 112 * a2;
46	  v33 = 112LL * a2;
47	  v32 = v4;
48	  Size = 0;
49	  n0xF_1 = 0;
50	  v5 = j_strlen(v4);
51	  sub_140002730(Buf2, v4, v5);
52	  v6 = qword_14062BBE8;
53	  n0xF = n0xF_1;
54	  v8 = qword_14062BBE8;
55	  Size_1 = Size;
56	  Buf2_2 = (void **)Buf2[0];
57	  v11 = *(_QWORD *)(qword_14062BBE8 + 8);
```

`a2` 是**客户端索引**，`v4 = unk_14062BC10 + 112*a2` = **槽内 IP 字符串**（`unk_14062BC10 = unk_14062BC00 + 16`，即 slot+16；`0x140010280.c:45` 与 `0x140010900` 用同一表达式当 IP 传，`0x140010900` 里 `*(_OWORD*)(slot+16)=0` 正好清掉 16 B IP 窗）。`Buf2` = 由 IP 现造的 `std::string`；`qword_14062BBE8` = map 头（`+8` = root）。

**树的查找（`:58-118`，MSVC `_Tree` 节点布局逐字段对位）**：

```
58	  if ( !*(_BYTE *)(v11 + 25) )          // +0x19 = _Isnil
...
65	      if ( *(_QWORD *)(v11 + 56) <= 0xFu )     // 键 string.capacity @ +56
66	        Buf1 = (const void *)(v11 + 32);       // 键 string 内联缓冲 @ +32
68	        Buf1 = *(const void **)(v11 + 32);
69	      Size_3 = *(_QWORD *)(v11 + 48);            // 键 string.size @ +48
...
73	      v16 = j_memcmp(Buf1, Buf2_1, Size_2);      // 按 IP 字符串比较
...
82	        v11 = *(_QWORD *)(v11 + 16);             // 右子
...
108	  v21 = j_memcmp(Buf2_3, Buf2_4, Size_4);       // 终节点再比一次
109	  if ( !v21 )
110	  {
111	    if ( Size_1 >= Size_5 )
112	      goto LABEL_29;                             // 命中
113	    goto LABEL_28;                               // 落到 end()
114	  }
```

**门（`:134`）与门内的写 + 发（`:136-162`）**：

```
134	  if ( v8 != v6 && !*(_DWORD *)(v8 + 128) && !*(_QWORD *)(v8 + 104) )
135	  {
136	    v23 = j_strlen((const char *)a3);
137	    v24 = (char **)((char *)&unk_14062BC00 + v33 + 32);
138	    sub_1400021F0(v24, a3, v23);
139	    *(_DWORD *)(v8 + 128) = 1;
140	    if ( (char **)(v8 + 88) != v24 )
141	    {
142	      if ( (unsigned __int64)v24[3] <= 0xF )
143	        v25 = (char *)&unk_14062BC00 + v33 + 32;
144	      else
145	        v25 = *v24;
146	      sub_1400021F0(v8 + 88, v25, v24[2]);
147	    }
148	    v26 = *(_OWORD *)v4;
...
161	    *(_OWORD *)&v43[10] = v31;
162	    sub_1400032F0(&off_1400230E0, &n24001, 93);
163	    if ( dword_14062B990 == 1 )
164	      sub_1400118A0(1, "[AntiDDos][SetHWIDInfo] HardwareId:%s - Ip:%s", (const char *)a3, v4);
165	  }
```

### 逐问答复

**① 每 IP 一条还是每连接一条？表容器？**
**每 IP 一条**。依据三条：(i) 键是从 slot+16 的 **IP 字符串**造的 `std::string`，比较用 `j_memcmp` 对键串做（`:65-73`），不是索引；(ii) 同一张表被 `sub_140001920`（`a3 = &byte_14062BC10[v5]` = 同一个 IP 串，尾部 `*(_DWORD *)(v12 + 128) = a4;`）和 `sub_140001B10`（尾部 `if (v6 != v4) *(_DWORD *)(v6 + 128) = 2;`）用**同样的节点偏移 +32/+48/+56/+128** 操作 ⇒ 同一张 **IP → record** 表；(iii) 记录由 `sub_1400013F0(a1, ipStr)` 建立，**唯一调用者是 `fnCondition`**（`0x140010c20.c:28-29`：`if ( sub_1400013F0(v8, (const char *)Source) == 1 ) return 1;`），即 **WSAAccept 条件回调里、按 `inet_ntoa` 出来的 IP 串**首见即插。
容器类型：**MSVC `std::map`（红黑树）**，不是 `vector`——证据是节点 `_Isnil@+25` / `_Left@+0` / `_Right@+16` / `_Parent@+8` 三叉导航（`:82 v11 = *(_QWORD *)(v11 + 16)` 与 `:86 v11 = *(_QWORD *)v11`）。**键就是 IP 点分十进制字符串。**
⇒ 一个 NAT/多开的 IP 在表里**只有一个节点**，第 2、3… 个客户端会命中**同一条记录**。

**② `+104` 是 HWID `std::string` 的长度字段？`+128` 是 type？**
**都是。**
- `+88` 是节点映射值里的 HWID `std::string`（`sub_1400021F0(v8 + 88, v25, v24[2])` 是 `assign(ptr,len)`）。MSVC `std::string` 内部布局 = 缓冲 16 B / `_Mysize` +16 / `_Myres` +24 ⇒ 从 +88 起算：**size 落在 +88+16 = +104**。门里 `!*(_QWORD *)(v8 + 104)` 读的正是这个 8 字节 `_Mysize` ⇒ **「该 IP 尚未记录过 HWID」**。
- 同一模式在槽侧可对照验证：`0x140010280.c:82-84` 对槽 +32 的 HWID 串判 `*(_QWORD *)&byte_14062BC10[v5 + 40] > 0xF`（= 槽+32+24 = capacity），与 `sub_1400021F0` 的 SSO 分支同构 ⇒ 布局假设成立。
- `+128` = **type/enabledType（int）**：`sub_140001920` 尾部 `*(_DWORD *)(v12 + 128) = a4;`（a4 ∈ {3,4}）、`sub_140001B10` 尾部 `*(_DWORD *)(v6 + 128) = 2;`、`sub_140001CB0:139` 写 `1`。⇒ 同一字段的四种取值 1/2/3/4，与主侧 `PerIpRecord.Type` 一一对应（`HardwareIdType = 1`）。

**③ 门为假时是否跳过发送？**
**是。** `:134` 的 `if` 体覆盖 `:135-165` 整块，`:162` 的 93 B 发送和 `:164` 的 `[AntiDDos][SetHWIDInfo]` 日志**都在门内**。门假（IP 不在表里 / type≠0 / 已有 HWID）⇒ **不写 HWID、不发 93 B、不打 SetHWIDInfo 行**，函数直接结束（该函数无返回值，`:166 }`）。

**④ 同一 IP 的第 2 个客户端（NAT/多开，不同 HWID）原生发不发？**
**不发。** 第 1 个客户端把 `record.Type` 置 1、把 HWID 写进 `+88`（`+104 != 0`），第 2 个客户端进同一函数时 `:134` 的三个合取条件**两重为假** ⇒ 整块跳过。
（附带发现，值得单独立账：若该 IP 曾被协议违规命中（`sub_140001920` 写 type 3/4）或走过 `sub_140001B10`（type 2），**该 IP 从此永久不再上报 93 B**——门是 `type == 0`，不只是 `hwid.Length == 0`。主侧 `AntiDdosGuard.cs:262-264` 已有同样的 `Type == 0` 条件，但主侧的转发不在它里面，所以这个「永久静默」在重写侧不存在。）

### 对 A/B 的判定

- **B（CONFIRMED）**：`:134` 的证据链原文与 B 的表述一致；B 对 `+104`/`+128` 的语义解释经本 lane 独立复核成立；「写 HWID(:136-147) 和发 93 B(:162) 在同一道门内」= 逐字对得上。
- **A（不构成反驳）**：A 的 N4-A-01 讲的是**下游 JS 侧把 93 B 当服务块消费 + 三张无界表**，与本条（**上游 CS 侧该不该发**）是两条独立缺陷；A 没覆盖 D5。但 A 的修复方向 ③（「给 `_unregisteredInfoBlobs`/`_joinServerInfo` 加 TTL 与上限」）在本条判实后**降为兜底**——正解是先按原生把发送关进门内。
- **B 的一处小错**：B 说主侧门是 `record.Type==0 && record.HardwareId.Length==0`，与原生「一一对应」——**不完全**：原生还包含「**IP 不在表里 ⇒ 不发**」这一支（`v8 != v6`）。主侧 `_records.TryGetValue(...) == false` 时 `RegisterHardwareId` 也是什么都不做，但 `ForwardHardwareId` 照发。⇒ 缺口比 B 描述的**更宽一点**（首见 IP 若因故没建记录，主侧仍发、原生不发）。

### 对下一刀的影响

**最小忠实修法**（一行位置）：把 `ConnectServerHost.cs:1076` 的 `ForwardHardwareId(session)` 移进 `_antiDdos.RegisterHardwareId(...)` 的「确实写了新 HWID」返回值里 —— 即让 `AntiDdosGuard.RegisterHardwareId` 返回 bool，`ConnectServerHost.cs:1075-1076` 改成 `if (_antiDdos.RegisterHardwareId(addr,hwid)) ForwardHardwareId(session);`。
可观察后果：N 个同 IP 客户端 ⇒ 只有第 1 条 93 B 上链；JS 侧 `_unregisteredInfoBlobs`/`GS._joinServerInfo` 的增长斜率从 O(客户端数) 降到 O(首次上报的 IP 数)，A 的 N4-A-01 严重度整体下一档。
台架门：**当前零覆盖**（B 已核：`grep 93 SelfTest.cs` 无 93 B 内容断言），必须同时补「同 IP 第 2 会话 ⇒ 不得再发 93 B」这条断言，否则改完仍是纸面。

---

## §六 D6 — 老季 `wsJoinServerCli` 是否零实例化

**结论一句话**：**CS 目录内零实例化、零调用 —— B 成立，32 号 §5.2 的「S9.5 是 CS→JS 拨号的真实先例」不成立**（该类只是**形状**先例；实例全部在 **GameServer** 侧）。

### 检索台账（本 lane 独立跑，全命中列表）

`E:\IGCN S21\IGCN-S9.5-完整版\zSources\ConnectServer\` 全目录（`grep -rn "wsJoinServerCli|JoinServerCli"`）：

```
ConnectServer.cpp:12:#include "wsJoinServerCli.h"
ConnectServer.h:7:#include "wsJoinServerCli.h"
wsJoinServerCli.cpp:2  :// wsJoinServerCli.cpp            （注释）
wsJoinServerCli.cpp:12 :#include "wsJoinServerCli.h"
wsJoinServerCli.cpp:15 :wsJoinServerCli::wsJoinServerCli()
wsJoinServerCli.cpp:20 :wsJoinServerCli::~wsJoinServerCli()
wsJoinServerCli.cpp:25 :BOOL wsJoinServerCli::SetProtocolCore(...)
wsJoinServerCli.cpp:31 :BOOL wsJoinServerCli::Connect(LPSTR ip_addr, WORD port, DWORD WinMsgNum)
wsJoinServerCli.cpp:86 :BOOL wsJoinServerCli::DataSend(PCHAR buf, int len)
wsJoinServerCli.cpp:174:BOOL wsJoinServerCli::FDWRITE_MsgDataSend()
wsJoinServerCli.cpp:220:int  wsJoinServerCli::DataRecv()
wsJoinServerCli.h:2 / :18 / :29 / :30                   （头注释 + 类定义 + 构造/析构声明）
```

`E:\IGCN S21\Sources S12\ConnectServer\ConnectServer\` 同构（`ConnectServer.cpp:12` / `ConnectServer.h:7` 的 `#include` + 类自身定义/实现，行号与 S9.5 完全一致：15/20/25/31/86/174/220，`.h` 的 2/18/29/30）。

⇒ **两季 CS 里除 `#include` 与类自身实现外，0 处实例化、0 处调用。判定：CONFIRMED。**

**同类的实例在别处（关键区分，两季都一样）**：

```
Sources S12/GameServer/GameServer/GameMain.cpp:197: wsJoinServerCli wsJServerCli;   // line : 214 Join Server
Sources S12/GameServer/GameServer/GameMain.cpp:198: wsJoinServerCli wsDataCli;      // line : 215 DataServer
Sources S12/GameServer/GameServer/GameMain.cpp:199: wsJoinServerCli wsExDbCli;      // line : 239 Extra DataBase Server
Sources S12/GameServer/GameServer/Authorization.h:286: wsJoinServerCli m_AuthServer;
（S9.5 同样：zSources/GameServer/GameMain.cpp、SProtocol.cpp、wsJoinServerCli.{h,cpp}）
```

⇒ 该类是 **GS 侧连 JS/DS/ExDB/授权** 的通用客户端形状，**不是 CS 侧**。B 的「只是类形状先例，且先例属于 GS 不属于 CS」比 B 自己写的还更彻底。

### 复核 B 引用的两处 S9.5 代码

**`wsJoinServerCli.h`**（B 记 `:26` 的 `m_SendBuf[819200]` —— **行号有小 slip**，实体在 `:34`；`:16` 是宏）：

```
16	#define MAX_WS_BUF_LEN	819200
...
34		BYTE m_SendBuf[MAX_WS_BUF_LEN];	// 1C
35		int m_SendBufLen;	// C801C
36		BYTE m_RecvBuf[MAX_WS_BUF_LEN];	// C8020
37		int  m_RecvBufLen;	// 190020
38		WsProtocolCore wsProtocolCore;	// 190024
```

⇒ 「819200 = 2×800 KB 双缓冲」实质 **CONFIRMED**（且比 S21 原生的 2×512 KB 更大）。

**`wsJoinServerCli.cpp:220-291` `DataRecv`** —— B 的「与原生 `sub_140003160` 算法逐行同形、但**无 `[3,0x1000]` 尺寸门、无头校验**」**CONFIRMED**：

```
231	nResult=recv(this->m_socket , (CHAR*)&recvbuf[*recvbuflen], (819200-*recvbuflen), 0);
247	*recvbuflen += nResult;
249	if (*recvbuflen<3)  { return 3; }
255	while ( true ) {
256		size = *(WORD*)&recvbuf[lOfs+1];
257		headcode = recvbuf[lOfs];
259		if ( size <= 0 ) { return 0; }          // 无 [3,0x800] 门、无 Protocol size error
261		if ( size <= *recvbuflen ) {               // 够帧 ⇒ 派发
262			this->wsProtocolCore(headcode, &recvbuf[lOfs], size);
263			lOfs += size; *recvbuflen -= size;
268		else if ( lOfs > 0 ) { ... memcpy(recvbuf, &recvbuf[lOfs], *recvbuflen); break; }  // 残余回搬
```

对照 S21 原生 `0x140003160.c:27-30`（头错 → `Protocol header error` → **closesocket**）与 `:40-50`（`n3<3` → `Protocol size error` → **关链**）⇒ **S21 原生比 S9.5 更严（多两道门 + 断链），S9.5 与主侧一样只有「accumulate → 切帧 → dispatch → 回搬」。**

⇒ **B §4.2 的「主侧新写的这条链，比 S9.5 的反而裸」= 事实成立**（`JoinLink.cs:29-30` 只有 `while (ReadAsync(buffer, token) != 0) { }`，无切帧、无门、无队列），但**这句在 D6 判实之后语义变轻了**：S9.5 那条链本身是死代码，所以「比 S9.5 裸」不再构成「老季有实现」的证据，只是「形状参照」——恰好印证 B 自己的翻案。

---

## §七 D7 — 原生 egress 面

**结论一句话**：**S21 原生 CS 零 UDP 出站、零 GS 出站；CS→JS 链上只有 93 B HWID 这一种帧。** B 成立，且本 lane 找到一条比 B 更强的证据。

### 全库 4,643 函数扫描〔静态，python `re`/`str.count`，逐条命中函数〕

| 检索式 | 命中数 | 命中函数 |
|---|---|---|
| `sendto` | **0** | — |
| `WSASendTo` | **0** | — |
| `send(` | **3** | `0x1400032f0`（JS/授权 CConnection 直发）、`0x1400034b0`（成员形 FD_WRITE 冲刷）、`0x140003e20`（WndProc 1026 的全局形 FD_WRITE 冲刷） |
| `WSASend` | **2** | `0x140010740`（`CSocketManager::DataSend`）、`0x140010a50`（`CSocketManager::OnSend`）—— 均对客户端 |
| `connect(` | **1** | `0x140002fb0` |
| `sub_1400032F0(` 调用者 | **1（业务）** | `0x140001cb0`（93 B HWID）。另 `sub_140002FB0(` 调用者 = **0**（真实调用者在 VM 的 `sub_14000E690`，`.ida-mcp/_cs/0x14000e690.c` 内容只有 `// MISS`） |
| `sub_1400034B0(` 调用者 | **1** | `0x140013dc0`（授权链 handler，`:11 return sub_1400034B0(a1)`）⇒ **JS 链不用成员形冲刷，只走 `0x140003e20` 的全局形** |
| `SetTimer` / `KillTimer` / `timeSetEvent` | **0** | （timer 'g' 周期静态不可得，见 §二） |

### 比 B 更强的一条

**原生 CS 的 UDP 面是纯接收**——`CSocketManagerUdp` 线程 `0x140011670.c` 全文只有一个网络调用：

```
26	      v5 = recvfrom(s, &v2[v3], 4096 - v3, 0, &from, &fromlen);
...
62	        sub_140016900(&unk_14062B8E8, v12, &v2[i], n3_1);
```

⇒ 不只是「`sendto`/`WSASendTo` 0 命中」，而是**UDP 处理器从不调用任何 send 族**：GS/JS 心跳帧收到后只更新状态机（`sub_140016900`），**没有任何 UDP 回包**。F-19（CS→GS 出站/频道广播）与 F-21（token）等的「老季独有」判定获得**双份**静态证据。

### 判定与影响

- **B（CONFIRMED）**：F-19 老季独有成立；CS→JS 链上没有注册帧/心跳帧/token 帧（`sub_1400032F0` 业务调用者唯一）。
- **对主侧的意义**：主侧 `JoinLink.cs` 只发 93 B、不注册、不发心跳 ⇒ **原生同样如此**，这一处不存在缺口；反过来说，**JS 侧永远无法从这条 TCP 链上把 CS 当成「已注册服务器」**，主侧 `requireRegisteredCode:true` 的广播跳过 CS 槽是**与原生一致**的（A 的 N4-A-01 里「JS→CS 方向结构上零流量」的判断因此得证）。

---

## §八 D8 — `dump/` 下的未挖尽旁证

**结论一句话**：**两份文件都存在、都不是 0 字节，但都不属于 CS —— `AllowableIpList.txt` 是原生 JoinServer/DataServer 的，`BadSyntax.txt` 是原生 DataServer 的（`CBadSyntax`）。** ⇒ F-26/E-14「CS 无白名单门」获得**新的硬证据**；主侧 JS 的 AllowableIpList 判定被**坐实为忠实**；B §八.15 对 `BadSyntax ↔ sub_14000EE90 ↔ D-02` 的猜想**否证**。

### 盘上一手读数

```
dump/AllowableIpList.txt   19 B   mtime 2023-07-28
  0d 0a 22 31 32 37 2e 30 2e 30 2e 31 22 0d 0a 65 6e 64     ⇒  空行 / "127.0.0.1" / end
dump/BadSyntax.txt         13 B   mtime 2023-07-28
  2f 2f 53 79 6e 74 61 78 0d 0a 65 6e 64                     ⇒  //Syntax / end
dump/CS_LOG/2026-10-01.txt    0 B   （存在）
dump/DEV_LOG/2026-10-01.txt   0 B   （存在）
dump/BANNED_IP/2026-10-01.txt 0 B   （存在）
dump/LOG/2026-09-14.txt       0 B   （存在，另有 2026-10-01.txt 2,084 B）
dump/LOG_ACCOUNT / LOG_CONNECT / LOG_PERSONAL_SHOP / MESSAGE_LOG  ⇒ 日期文件均 0 B 但存在
```

两份 `.txt` 的 mtime（2023-07-28）**早于**本次原生运行（2026-10-01）⇒ 它们是**随包自带的模板/旧残留，不是 10-01 那次运行生成的**——这一点对「存在性即证据」的推法很重要，B 的 §八.15 没做这一步。

### 归属判定：镜像字节检索〔盘上一手，非伪码〕

对 `dump/*.exe` 做只读 `grep -aob`：

| 串 | ConnectServer / unpacked_ConnectServer | JoinServer / unpacked_JoinServer | DataServer / unpacked_dataserver | GameServer | ChatServer |
|---|---|---|---|---|---|
| `AllowableIpList` | **0 命中** | **3 命中** | 1 命中 | 0 | 0 |
| `BadSyntax` | **0 命中** | 0 | **2 命中** | 0 | 0 |

`unpacked_JoinServer.exe` 命中现场（原始字节）：

```
141376 … AllowableIpList.txt\0 AllowConectionManagerList.txt\0 HardwareIdExceptionList.txt\0 …
141568 … Ask terminate JoinServer?\0 AllowableIpList.txt\0 AllowableIpList.txt reloaded\0 …
2050765 … .?AVCAllowableIpList@@  .?AVCConnection@@  .?AVCCriticalSection@@ …
```

`unpacked_dataserver.exe` 命中现场：

```
603472 … AllowableIpList.txt\0 BadSyntax.txt\0 MonsterSoulConverterPath\0 …
733029 … .?AVCAllowableIpList@@ .?AVCArcaBattle@@ .?AVCBadSyntax@@ …
```

⇒ **`AllowableIpList.txt` 由 `CAllowableIpList` 类持有，宿主是 JoinServer 与 DataServer；CS 镜像里连文件名串都不存在。** 老季源码同向（本 lane 复核，仓库外语料）：`AllowableIpList` 在 S9.5/S12 只出现在 **DataServer**（`IGCN-S9.5-完整版/zSources/DataServer/DataServer.cpp:107 LoadAllowableIpList("./IGC_AllowedIPList.xml")`、`Sources S12/DataServer/DataServer/eDataServer.cpp:120 LoadAllowableIpList("./AllowedIPList.ini")`），**CS 目录 0 命中**。

**CS 侧的准入门是什么**（`:28-29` 之外的第二道，本 lane 补）：`0x140010c20.c`（`fnCondition`，WSAAccept 条件回调）全文只做内存查表：

```
19	  if ( !dword_14062BA7C )
20	    return 0;
21	  v5 = inet_ntoa(buf[1]);
...
28	  if ( sub_1400013F0(v8, (const char *)Source) == 1 )
29	    return 1;
...
35	  Block = (unsigned __int16 *)::Block;
...
67	  if ( Block_1 == (const void **)Block )
68	    v14 = dword_14062BA80 != 0;
69	  else
70	    v14 = *((unsigned __int16 *)Block_1 + 40) < dword_14062BA80;
71	  return !v14;
```

⇒ **无 `CreateFile`、无 `.txt`**：只有 (a) 一个总开关 `dword_14062BA7C`（=0 时**拒绝一切**）、(b) 首见 IP 直接放行并建 AntiDDos 记录、(c) 第二张内存表 `::Block`（由 `sub_14000DC40` 填，其唯一调用者是 `sub_140002CF0`，而 `sub_140002CF0` 在 accept 之后被调：`0x140010dd0.c:103`）做每 IP 计数比较。

### 判定

**① 原生 CS 目录下是否真有 `AllowableIpList.txt`？** 文件在 `dump/`（各服**共用目录**）里确实存在，但它**不是 CS 的产物**（CS 镜像零字符串）。⇒ **F-26 / E-14 的「原生 CS 无 IP 白名单门」再获硬证据，且是盘上一手级**（强于 B 设想的「存在性即证据」的推理，因为多了归属证明）。
**反过来对主侧/JS 侧的影响**：主侧 JS 用 `AllowableIpList.txt` 做 fail-closed 门（`JoinServerHost.cs:172`）**不是发明**，而是**对原生 JS 的忠实复刻**（`CAllowableIpList` + `AllowableIpList.txt reloaded` + 同目录里原生就放了 `"127.0.0.1"`）。⇒ **A 的 N4-A-02 里「部署 JS 目录无 AllowableIpList.txt ⇒ 门恒关」的"运维缺口"性质上升**（原生部署目录有这个文件，我方部署目录没有），但「白名单判定本身要重看」这一半**不需要**——判据与原生同向。

**② `BadSyntax.txt` 与 `sub_14000EE90`（MemScript 词法器 / 主侧 D-02）是否相关？** **不相关，否证。** `BadSyntax` 串只在 DataServer 系（`unpacked_dataserver.exe` / `DataServerU.exe` / `test_ds_alt.exe` / 5 个 `redump_*.exe`）命中，且有 RTTI 类 `.?AVCBadSyntax@@`；CS 镜像 0 命中、CS 全库 4,643 函数 0 命中；文件内容 `//Syntax`+`end` 是**一个 MemScript 模板桩**（`//` = 注释行、`end` = 终止符），不是「坏行落盘产物」（真产物的话应含被拒原始行）。⇒ **主侧 D-02 不需要复刻 BadSyntax 生产点。**

### 对下一刀的影响

- F-26/E-14 的证据栏可以从「静态 0 命中」升级为「**静态 0 命中 + CS 镜像零串 + 同目录同名文件归属 JS/DS**」。
- **新增一条运维项**（A 的 N4-A-02 已有雏形）：随盘部署 JS 时必须带 `AllowableIpList.txt`（原生格式：空行 / `"127.0.0.1"` / `end`），否则 `RequireJoinServerForList=1` 下门恒关 = **P0 现网阻断**。
- **不要**给 CS 加白名单门（原生 CS 没有）。若有人提「CS 也照 JS 加个 AllowableIpList」，那是发明，属② 类反向偏离。

---

## §九 D9 — C2 声明尺寸落在 `[3, headerSize)` 时原生怎么做

**结论一句话**：对 `C2 00 03 05`（声明 3、头长 4）：原生走 **④→入队→关线** 的复合路径 —— 先按 3 B **入队派发一条截断帧**，再因剩下那 1 个字节不是 C1/C2 而** enabledType 4 + `DataRecv 333` 关线**；**不会**打 `[1] Protocol size error`（原生 `[1]` 的门是 `n3_1 < 3`）。
⇒ **A 的两半各一半错**：`Size:3` 在原生取值域外 = **对**；「原生继续派发且连接存活」= **错**（连接会关）；且由此推出的「主侧比原生加严」= **错**（主侧反而**漏了原生写的 enabledType 4**，是更宽）。
`C2 00 03 F4 06` 那半：A 说「原生因 `v9[4]==0x06` 判真而放行」= **对（放行）**，但放行后同样**关线**（同一个残余字节机制），所以「主侧 0.00 s 关线 vs 原生不关」这个对照不成立。

### 一手原文

C2 的头长是 4、sub 取第 5 个字节：

```
76	      n3_1 = v9[2] | (v9[1] << 8);
77	      v12 = v9[3];
78	      n3_2 = v9[4];
```

`[1]` 门的原值（**严格小于 3，3 是合法值**）：

```
80	    if ( n3_1 < 3 )
...
87	        "[SocketManager] [1] Protocol size error (Index: %d, Header: %x, Size: %d, Head: %x) [ipaddrs:%s][HWID:%s]",
```

白名单：`0x05` 无需 sub 直接进 LABEL_19；`0xF4` 需 `n3_2 == 3 || n3_2 == 6`：

```
117	      case 5u:
118	        goto LABEL_19;
119	      case 0xF4u:
120	        if ( n3_2 == 3 )
121	          goto LABEL_19;
122	        v14 = n3_2 == 6;
123	        break;
```

等待条件（**声明长 > 已收 ⇒ 等待；否则入队**）与入队长度（**只拷 `n3_1` 个字节**）：

```
143	LABEL_19:
144	    if ( n3_1 > n3 )
145	      break;
...
188	    *(_WORD *)v23 = a2;
189	    *(_BYTE *)(v23 + 2) = v12;
190	    j_memcpy_0((void *)(v23 + 3), v9, n3_1);
191	    *(_DWORD *)(v23 + 2052) = n3_1;
...
206	    a3[512] -= n3_1;
207	    n3 = a3[512];
208	    if ( n3 <= 0 )
209	    {
210	      v28 = 1;
211	      v22 = a1;
212	      goto LABEL_52;
213	    }
214	    v8 = n3_1 + v33;
215	    v4 = a1;
216	  }
```

头错支（残余字节不是 C1/C2 时）：

```
65	      if ( (_BYTE)v10 != 0xC2 )
66	      {
67	        sub_140001920(
68	          a1,
69	          a2,
70	          &byte_14062BC10[v5],
71	          4,
72	          aCsocketmanager,                      // "CSocketManager::DataRecv"
73	          0x14Du);
74	        goto LABEL_49;
75	      }
```

### 推理（逐字节模拟）

**(a) `C2 00 03 05`，缓冲 n3 = 4**
`n3_1 = 0x0003 = 3`，`v12 = v9[3] = 0x05`，`n3_2 = v9[4]` = 残值。
`80` 不触发（3 ≥ 3）→ **不打 `[1]`**；`96` 不触发 → 不打 `[2]`；`112 switch(0x05)` → `:118 goto LABEL_19`（**`case 5u` 不校验 n3_2**）→ `144 if (3 > 4)` 假 → **不等待** → `:188-191` 入队（head 存 `v12=0x05`，载荷只拷 **3 个字节** `C2 00 03`，声明长 3）→ `:206 n3 = 4-3 = 1 > 0` → `:214 v8 = 3` → 回循环顶 → `:56 v9 = buf+3` → `v10 = 0x05` → `:65` 既非 C1 也非 C2 → **`sub_140001920(..., enabledType 4, "CSocketManager::DataRecv", 333)` → LABEL_49 → return 0 → 关线**（再由 `0x140011050:69` 补一条 `OnRecv 537`）。

**(b) `C2 00 03`（正好 3 字节）** → 同 (a) 直到 `:206 n3 = 0` → `:208-212 return 1`，**连接存活**、一条 3 B 截断帧已入队。0x05 处理器 `sub_140004B90:42 if ( a1[1] == 6 )` 读残值，不符则 `return result` ⇒ 静默。

**(c) `C2 00 03 F4 06`，缓冲 5** → `v12 = 0xF4`、`n3_2 = v9[4] = 0x06` → `:122 v14 = (0x06==6)` 真 → 跳过 LABEL_41（**A 说「原生判真放行」，逐字对得上**）→ `144 3 > 5` 假 → 入队 3 B → `n3 = 2` → 下一轮 `v9 = buf+3` → `0xF4` 不是 C1/C2 → **enabledType 4 + 333 → 关线**。

**原生会不会为这种帧打 `[1] Protocol size error`？** **不会**（`:80` 的门是 `n3_1 < 3`，声明 3 恰好过线）。所以主侧在 `declaredSize == 3 && headerSize == 4` 这一支打出的 `[1] ... Size: 3` 行，**其 `Size` 字段确实在原生取值域之外** —— A 的这一半成立。

### 主侧现值对照（一手行号）

- `MuPacketStreamDecoder.cs:60-71`：`TryPeekClientFrameSize` 只挡 `Count < 3`，`declaredSize` 无下界 ⇒ 3 被放行。
- `ClientSession.cs:242`：`if (declaredSize < 3 || declaredSize > MaximumPacketSize)` ⇒ 3 不触发。
- `MuPacketStreamDecoder.cs:103-105`：`packetSize(3) <= headerSize(4)` ⇒ **`subCode = 0` 直接返回 true** ⇒ `IsWhitelisted(0x05, 0)` 通过（05 不查 sub）。
- `MuPacketStreamDecoder.cs:220-231`：`if (packetSize < headerSize || packetSize > _maximumPacketSize) { LastRejectedSize = …; throw InvalidDataException($"Invalid MU packet size …") }`。
- `ClientSession.cs:179-188`：通用 `catch (InvalidDataException)` → `LogSizeError(...)` + `NoteDisconnect("CSocketManager::OnRecv", 537)` + `Dispose()`。

⇒ 主侧：关线 ✔（与原生同结局）、`[1] Size:3` 行 ✘（原生域外）、**enabledType 4 ✘（原生写了 4，主侧一处没写）**、**3 B 截断帧的派发 ✘（原生派发了，主侧整帧丢弃）**、审计行取 537 而原生是 333(+537)。

### 对 A/B 的判定

- A 的 P2 级与「`Size:3` 域外」= **CONFIRMED**。
- A 的「原生…正常入队派发…**连接存活**」= **REFUTED**（仅当帧恰好结束在缓冲边界才成立）。
- A 的修复方向「不写 `[1]`/`[2]` 行、按**等待/静默丢弃**处理」= **方向错误**：静默丢弃会让一条原生会硬封（type 4）的畸形帧留在链上。正解是：**照原生把这条支拆成两步** —— 先按 `min(declaredSize, headerSize)` 入队派发（或至少不丢），再对残余字节走头错门（333 + `NoteViolation(HardBanType)`）。
- B 未覆盖 D9。

---

## §十 A/B 双方都错或都漏（硬要求）

| # | 双方都漏/都错 | 本 lane 的一手 | 为什么重要 |
|---|---|---|---|
| **M-1** | **两份报告都没做「`[Connection]` 行落在哪个日志槽」的闭合，却都在结论里用了「盘上产物 vs 伪码」** | `sub_1400118A0` 尾行 `sub_14000EA60((__int64)&off_140123140, 0, "%s", v10)`；`sub_140002FB0:27` 用**同一个** `&off_140123140, slot 0`；`sub_14000EA60` 路径模板 `".\\%s\\%04d-%02d-%02d.txt"`、行格式 `"%02d:%02d:%02d %s\r\n"` | 有了这条，才能把「32 条 10061」**唯一地**归到 `sub_140002FB0`，从而**判伪码失真**而不是「两个来源说不清」。A 之所以敢写「静默」、B 之所以只能写「以盘上为准但原因不明」，都是缺这一环 |
| **M-2** | **双方都没验证「被分析的镜像」与「写日志的镜像」是否同一构建** | `unpacked_ConnectServer.exe`(19,068,928 B) vs `ConnectServerU.exe`(19,098,112 B)：整体偏移 0x1800，`.rdata` 24 个 0x400 窗口 **23 个逐字节相同**，唯一差异是重定位指针；两镜像都含 `[Connection] connect() failed with error: %d` | 这是 M-1 结论成立的前提。不查就会被「版本不同」这条退路救走，D2 会一直 UNCERTAIN |
| **M-3** | **双方都没注意到「突发被截断」**：原生 10 h 只写 32 行，而不是连续 2 s 一行 | `dump/LOG/2026-10-01.txt` 9 个突发（2/4/3/3/4/4/4/4/4 条），突发间 66 s~33,089 s | 直接改 D2 的量级：主侧 1 s/条 vs 原生**持续** ~3 条/小时 ⇒ 分歧不是 B 说的 2×，也不适用 A 的「4~7 s 退避就够了」。修法应从「退避到 4~7 s」升级为「退避 + 有界尝试次数 + 聚合」 |
| **M-4** | **双方都没读 `sub_140002FB0` 的第 9 行早退** | `0x140002fb0.c:9-10 if ( *(_QWORD *)(a1 + 16) == -1 ) return 0;` | socket 关成 -1 后 `Connect()` **什么都不做**（不 connect、不打日志），必须先由 VM 里的拨号器重建 socket ⇒ 这是 M-3「突发截断」的**唯一静态候选机制**；主侧环（`JoinLink.cs:15-45`）是「每圈 `new TcpClient`」，语义上恰好对应「重建 socket」，但**没有对应的尝试次数上限** |
| **M-5** | **双方都没用上前人已有的活体归因**：`::s` 归属在 2026-10-23 已被实验钉死 | `connect/CS-运行期抓帧.md:316-325`（掐 JS TCP → F4 03 静默 → 4 s/7 s 重拨恢复；「B 唯一变化是 `::s` …与 `cmp qword[0x1400230F0],-1` 完全对应」）、`connect/CS-授权链取证.md:308-315`（已写明该日志推翻 ini 的「never dials」） | A 还在引取证 §3.3 的「两路冲突未决」；B 以为靠地址算术**新**解决并留了「10061 无法归链」的尾巴。**两条残留其实早就闭合了**，D3 可以从「静态强」升级为「活体强」 |
| **M-6** | **A 的 D9 只判到「关门」，没判到原生还多做了两件事** | `0x140010280.c:71`（enabledType **4**）+ `:188-191`（截断帧入队）+ `:206-214`（残余重解析） | 使 A 给出的修复方向（「不关门、静默等待」）从「加严收口」变成「放松」，**方向性错误**；且主侧此支**漏写 type 4** = 比原生宽，属 ① 类而非 ③ 类 |
| **M-7** | **双方都没把 `fnCondition` 的三件套写进账** | `0x140010c20.c:19-20`（`dword_14062BA7C == 0` ⇒ **拒绝一切**）、`:28-29`（首见 IP 放行 + 建 AntiDDos 记录）、`:35-71`（第二张内存表 `::Block` 的每 IP 计数门，由 `sub_14000DC40` ← `sub_140002CF0` ← `0x140010dd0.c:103` 在 accept 后填） | D5 的「`v8 != v6`（IP 不在表里 ⇒ 不发）」依赖这条建表时机；而 `dword_14062BA7C` 这个总开关主侧有没有对应物，两份报告都没查。**下一轮该立一条 E 系列条目** |
| **M-8** | **B 的 D5 描述少了一支** | B 说主侧门与原生「一一对应」`type==0 && hwid.Length==0`；原生实为**三重**合取：`v8 != v6`（IP 在表里）**且** `+128 == 0` **且** `+104 == 0` | 若只按 B 的两句补门，首见但未建记录的 IP 仍会上报 ⇒ 修法要连 `_records.TryGetValue` 失败支一起跳过（本 lane 在 §五 已给） |
| **M-9** | **A 引 `0x140001cb0.c:145` 说原生组帧处「漏了 SSO 分支」；该处其实**不需要**分支** | `v4 = slot+16` 是 **`char[16]` 定长 IP 窗**（`0x140010900` 里 `*(_OWORD *)((char*)&unk_14062BC00 + v8 + 16) = 0;` 一次清 16 B；`0x140010280.c:45` 把它当 C 串传给 `sub_140001920`），而 slot+32 才是 `std::string`（`:140-144` 的 SSO 分支针对的是它） | ⇒ `*(_OWORD *)v4` 是**忠实读定长窗**，不是「把堆指针当字符」的缺陷；A 的「>15 字符原生发指针垃圾」推论**不成立**。主侧 `if (address.Length > 15) return;` 的对照面要重写成「原生截到 16 B 定长窗」 |

---

## §十一 仍不可证 + 具体查法

| # | 不可证项 | 现状 | 下一步查法（具体到文件/地址） |
|---|---|---|---|
| **U-1** | **`0x140002fb0.c:22-23` 的 10060/10061 分支为何与盘上产物矛盾**（本 lane 已判「伪码失真」，但**失真的机理**未定） | 已排除：别的生产者（全库串唯一）、别的槽（slot 0 同文件）、别的镜像（`.rdata` 23/24 窗口同字节）。剩余候选 = Themida 还原时把 `goto LABEL_10` 错配成 `goto LABEL_11` | ① 反汇编 `0x140002FB0` 的原始指令（`unpacked_ConnectServer.exe` 文件偏移需先由节表换算；A 镜像的段表被 Themida 打坏，改用 `ConnectServerU.exe` + 0x1800 偏移）看 `WSAGetLastError` 之后那两个 `cmp 0x270E/0x270F` 分支各自的 `jcc` 目标；② 比对 `dump/IDAHook.log`（29 MB，前人吊床日志）里是否有 `sub_14000EA60` 的实参记录 |
| **U-2** | **timer `'g'` 的真实周期**（2 s 只是盘上推断） | 静态不可得：全库 `SetTimer`/`KillTimer`/`timeSetEvent` **0 命中** | 唯一途径 = 盘上/活体：在 `dump/LOG/` 里找一段**同一天且 ::s 恒 -1** 的长突发（本文件里最长只有 4 条）；或起原生并只关 55970（`缺口台账/探针存档/_probe_cs`（原 `_功能面对照/connect/_probe_cs`）里已有 `verify_recover.py`/`verify_sgate.py` 两个探针），对 32 条以外新行做 ±1 s 的节拍拟合 |
| **U-3** | **突发为什么在 2~4 条后停** | 候选机制 = `0x140002fb0.c:9`；但 VM 里的 `sub_14000E690`（`.ida-mcp/_cs/0x14000e690.c` 内容 = `// MISS`）不可读 | 若要走静态：在 `ida_pseudo` 里找 `sub_140002FB0` 的**其它**调用者（当前 = 0）⇒ 说明调用点全在 `.themida`/`.boot`，静态死路。只能活体：起原生、关 55970，观察是否永远停在 4 条 ⇒ 若是，主侧的「有界尝试次数」应照抄这个上限 |
| **U-4** | **JS→CS 入站帧到底改什么原生状态**（决定主侧 drain 丢弃是否等价） | `0x140003160.c:53` 的回调槽 `a1+1048608` 在**全库只有这 1 处引用、0 处写**（本 lane 复算：`1048608` 仅命中 `0x140003160`）⇒ 与 34 号 B §八.12 同结论：**不可恢复** | 三条路（沿用 B §八.12，本 lane 认可其口径）：① 活体：我方 JS 在 TCP 回一帧 `C1 04 01 01`，看原生 F4 06 的 count/load 是否变化；② 直接读 `off_1400230E0+0x100020` 的运行期指针值（需可读数据段）；③ 形状参照 `sub_140013DC0`（授权链同类 handler）——本 lane 已读，它只做 `sub_140003160/34B0/3120` 三件事，**不含回调注册**，故 ③ 无效 |
| **U-5** | **`fnCondition` 的第二张表 `::Block` + `dword_14062BA80` 的语义**（`*((_WORD*)Block_1+40) < dword_14062BA80` ⇒ `return !v14`，方向看着像反的） | 静态读不通（判据是 `<` 而不是 `>`，且未找到 `Block_1+80` 的自增点） | 读 `sub_14000DC40`（`::Block` 的填充者，唯一调用者 `sub_140002CF0` = `0x140010dd0.c:103`）的**完整体**（shard 已可得，4,543 字符，本 lane 只读了前 1,800），定位 `+80` 那个 WORD 是"剩余额度"还是"已用计数"，再看 `dword_14062BA80` 的 ini 键（`connect/cs_config_keys.tsv`） |
| **U-6** | **`dump/LOG` 里 `Server started at port [55980]` 的来源** | `[SocketManager] Server started at port [%s]` 在全库只有 **1 个** printf 点（`0x14000fe80`，TCP 监听启动），却出现 44405/55980 两个端口、且与 4 条 10061 突发穿插 | 读 `0x14000fe80` 的调用者（GUI Start / WinMain 各一次）；并比对 `dump` 目录下是否有第二份 CS ini（`取证/CS-授权链取证.md:298`（2026-11-04 迁移后同区） 提到 `.bak_吊炸天ini_20260906/ConnectServer.ini`）。**与本 9 条裁决无直接依赖，标为背景未证即可** |

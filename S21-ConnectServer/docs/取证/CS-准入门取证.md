# CS 准入门取证（S21 原版 ConnectServer · `fnCondition`）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

- 取证日期：2026-10-23
- 唯一语料：`ida_pseudo/ConnectServer_pseudo/shard_000..009.json`（4643 条伪码；其中 `< 0x140020000` 的**明文业务函数 421 条**，其余 4222 条落在 `.themida` 段）
- 辅助语料：`dump/*.exe`、`.ida-mcp/_unlicense_cs/unpacked_ConnectServer.exe` 的 `.rdata` 字面量；`S20 取证材料（未随仓分发）/vm_output/MU_CONNECTSERVER_DIAG.txt`（实机 ini）
- 不涉及：`S21/ServerSource/src`（废弃分支）、未改任何代码

---

## 一、结论摘要（逐条作答）

| # | 问题 | 结论 |
|---|---|---|
| 1 | `dword_14062BA7C == 0` 时返回什么 | **`return 0`；而 `fnCondition` 是 `WSAAccept` 的 `LPCONDITIONPROC`，`0 = CF_ACCEPT`（放行）**。故开关关闭 = **全放行**（不是全拒）。原文档 §3.4 写的「0 = 全拒」**错**。精确 IP 表命中 `sub_1400013F0(...)==1` → `return 1 = CF_REJECT` = **拒绝**（不是放行）。 |
| 2 | 树键形态 / 比较语义 / +80 计数 | 键 = **完整点分 IPv4 字符串**（`inet_ntoa` 后 `strcpy_s(dest, 0x10, ip)`，15 字符 + NUL 刚好装下；**不是网段前缀**）。`sub_140002670` = **纯字典序 std::string 比较**（`memcmp(min(len))`，平则比长度），**无前缀语义**。节点 `+80` 的 u16 = **该 IP 当前存活连接数**（插入置 1、命中 `++`、断线 `--`、减到 0 删节点）。 |
| 3 | `dword_14062BA80` / `BA7C` 语义与键名 | `BA80` = **每 IP 最大并发连接数**（`MaxIpConnection`，实测部署值 **20**）；`BA78`(u16) = `MaxPacketPerSecond`（实测 15，用于 `DataRecv` 限速）。`BA7C` = **IP 管控总开关**，ini 键面唯一候选 = **`UseControlIP`**（实测部署 `UseControlIP=1`）——键名属**强推定**，见 §4.3。三个全局在**明文函数里只有读、没有写**：写点在 Themida 虚拟化的 ini 加载器内（`.\ConnectServer.ini` / `[ConnectServerInfo]` / `MaxIpConnection` 等字面量在 `.rdata` 存在，但伪码无引用）→ **运行期取值未证**。 |
| 4 | 「精确 IP 集合」数据来源 | **没有文件/ini 段**。它是运行期内存红黑树 `qword_14062BBE8`（AntiDDos IP 状态表），来源只有两处：① accept 时**首见即自插**（`sub_1400013F0` 未命中 → 插入 `{ip, count=1, hwid="", tick, strike=0, state=0}` 并 `return 0`）；② 面板/协议路径改状态（`state=1` 绑 HWID / `2` 手动放行 / `4` 封禁）。记录形态 = `key=IP串`，值 = `char[16] ip + u16 count + std::string hwid + dword tick + dword strike + dword state`（节点 0x88 B）。 |
| 5 | 树空/查不到时的失败方向 | **由 `dword_14062BA80` 决定，不是由"表空"决定**：未命中 → `v14 = (BA80 != 0)`，`return !v14`；即 **未命中且限额=0 → `return 1` = 拒绝**；**未命中且限额>0 → `return 0` = 放行**。二者可统一写成 `accept ⟺ 计数(IP) < 限额`（缺失视为 0）。**但**整函数首行 `if (!BA7C) return 0` 先短路：出厂/未配 `UseControlIP` 时**空表 = 全放行**。 |
| 6 | 计数生命周期 | **+1**：accept 线程 `StartAddress`(`0x140010DD0`) → `sub_140002CF0`(`0x140002CF0`) → `sub_14000DC40`(`0x14000DC40`)。**-1**：断线 `sub_140010900`(`0x140010900`) → `sub_14000DF50`(`0x14000DF50`)，减到 0 时 `sub_14000E1D0` 取节点并释放（删表项）。 |

> 一句话：**原版准入门 = 「UseControlIP 开关 ∧ 不在封禁态 ∧ 该 IP 存活连接数 < MaxIpConnection」**，三处写死/可配的常量分别是 `MaxIpConnection`(20)、AntiDDos 自动封禁阈值 **5**（硬编码，不可配）、封禁态码 `4`。

---

## 二、伪码证据

### 2.1 `fnCondition`（`0x140010C20`）— 全文

```c
_BOOL8 __fastcall fnCondition(LPWSABUF lpCallerId, LPWSABUF lpCallerData, LPQOS lpSQOS, LPQOS lpGQOS)
{
  ...
  buf = (struct in_addr *)lpCallerId->buf;
  if ( !dword_14062BA7C )            // ← 总开关；0 直接 CF_ACCEPT
    return 0;
  v5 = inet_ntoa(buf[1]);            // ← sockaddr 偏移 +4 = sin_addr，客户端 IP 串
  v17 = 0;  *(_OWORD *)Source = 0;  v6 = v5;  n0xF = 0;
  Size = j_strlen(v5);
  sub_140002730(Source, v6, Size);   // 构造 std::string(key)
  if ( sub_1400013F0(v8, (const char *)Source) == 1 )
    return 1;                        // ← 命中 AntiDDos 封禁态 4 ⇒ CF_REJECT
  ...
  Block   = (unsigned __int16 *)::Block;          // ::Block = 每 IP 并发计数树
  Block_1 = (const void **)::Block;
  Block_2 = *((const void ***)::Block + 1);       // 根
  while ( !*((_BYTE *)Block_2 + 25) )             // 标准 std::_Tree lower_bound
  {
    if ( (unsigned __int8)sub_140002670(Block_2 + 4, (size_t *)Source) )
      Block_2 = (const void **)Block_2[2];
    else
    { Block_1 = Block_2;  Block_2 = (const void **)*Block_2; }
  }
  if ( *((_BYTE *)Block_1 + 25) || (unsigned __int8)sub_140002670((const void **)Source, (size_t *)Block_1 + 4) )
    Block_1 = (const void **)Block;               // 未命中 ⇒ 置为 end()
  ...
  if ( Block_1 == (const void **)Block )          // 未命中
    v14 = dword_14062BA80 != 0;                   //   v14 = (限额 != 0)
  else
    v14 = *((unsigned __int16 *)Block_1 + 40) < dword_14062BA80;   // 命中：count(+80) < 限额
  return !v14;                                    // 0=CF_ACCEPT / 1=CF_REJECT
}
```

**返回值语义的落地证据**（`0x140010DD0`，accept 线程）：

```c
s = (void *)WSAAccept((SOCKET)dwCallbackData[1], &addr, &addrlen,
                      (LPCONDITIONPROC)fnCondition, (DWORD_PTR)dwCallbackData);
while ( s == (void *)-1LL && WSAGetLastError() != 10035 );
```

即 `fnCondition` 就是 `LPCONDITIONPROC`。按 Windows SDK（`winsock2.h` / MSDN）：`CF_ACCEPT=0`、`CF_REJECT=1`、`CF_DEFER=2`；返回 `CF_REJECT` 时 `WSAAccept` 返回 `INVALID_SOCKET` 且 `WSAGetLastError()=WSAECONNREFUSED(10061)`。空循环条件 `err != 10035` 会**立刻重入** WSAAccept，被拒连接表现为「静默不建立」。（副作用：该 reject 分支后续会 `CreateIoCompletionPort(-1)` 失败并打 `[SocketManager] CreateIoCompletionPort() failed` 日志。）

> `sub_1400013F0` 的第一个实参 `v8` 是残留 `rcx`（函数体**不使用** a1，只收 `const char*`），属伪码噪声。

### 2.2 `sub_1400013F0`（`0x1400013F0`）— AntiDDos 状态机（读 + 自插 + 自动封禁）

```c
  // 1) 在 qword_14062BBE8 里 lower_bound 查 key（sub_140002670）
  if ( v5 == v3 )                                  // 未命中 ⇒ 插入新记录
  {
      strcpy_s(Destination, 0x10u, Source);        // char[16] 存 IP 串（截断上界 15）
      v29 = 1;                                     // 新记录 ConetCnt = 1
      LODWORD(v33[0]) = GetTickCount();            // Tick
      *(_QWORD *)((char *)v33 + 4) = 0;            // strike = 0（state 亦为 0）
      ... sub_140002050(insert) ...
      result = 0;                                  // 返回 0 = 不封
  }
  else
  {
      n4 = *(_DWORD *)(v5 + 128);                  // state（enabledType）
      if ( n4 == 4 )                               // 已封禁
        return 1;                                  //   ⇒ CF_REJECT
      n5 = *(_WORD *)(v5 + 80);                    // ConetCnt
      if ( n5 < 5u || n4 )
      {
        if ( n4 || (++*(_DWORD *)(v5 + 124), *(int *)(v5 + 124) < 5) )   // strike 硬编码 5
        {
          *(_WORD *)(v5 + 80) = n5 + 1;            // ConetCnt++
          *(_DWORD *)(v5 + 120) = GetTickCount();  // Tick = now
          return 0;
        }
      }
      *(_DWORD *)(v5 + 128) = 4;                   // 5 次未绑定 ⇒ 自动封禁
      return 1;
  }
```

判读：

- **只有 `state == 4` 会拒**；`state ∈ {0,1,2,3}` 一律放行。`state=3` 也走"放行 + 累加"分支（因为判定式是 `n4 == 4` 而非"是否准封"）。
- `state=0`（首见、未绑 HWID）时：`count<5` 期间逐次累加，第 **5** 次连接（`count` 已达 5 且 `state` 仍为 0）立即置 `state=4` 并永久拒绝。
- `state≠0`（1/2/3，已被显式标记）只累加计数、不触发自动封。
- 阈值 `5` 与状态码 `4` 均**硬编码**，无配置项；该函数**自插**新 IP（见 §2.2 上半），所以"表空"只是第一次调用前的瞬时状态。

### 2.3 `sub_14000DC40`（`0x14000DC40`）— `::Block` 计数 +1 / 插入

```c
void __fastcall sub_14000DC40(__int64 a1, const char *Source)
{
  strcpy_s(Destination, 0x10u, Source);       // 值里的 IP 副本（16 B 定长）
  v32 = 1;                                    // 新节点初始计数 = 1
  ... 构造 std::string(Buf2) 作为 key ...
  ... ::Block lower_bound ...
  if ( Block_2 == Block_1 )                   // 未命中 ⇒ 插节点
  {
      v18 = sub_140016E18(0x58u);             // 节点 0x58 B
      *(_QWORD *)(v18 + 32) = Buf2__1;  *(v18+40)=v10; *(v18+48)=v25; *(v18+56)=n0xF_1;  // key std::string
      *(_OWORD *)(v18 + 64) = v12;            // +64: char[16] = IP 串
      *(_WORD  *)(v18 + 80) = v21;            // +80: u16 计数 = 1
      ...
      sub_140002410(&::Block, (__int64)&Block, v18);
  }
  else
  {
      ++*((_WORD *)Block_2 + 40);             // 命中 ⇒ +80 u16 自增（+40 个 WORD = 字节 80）
  }
}
```

### 2.4 `sub_14000DF50`（`0x14000DF50`）— 计数 -1 / 删表项

```c
  if ( Block_2 != Block_1 && (*((_WORD *)Block_2 + 40))-- == 1 )   // 减后为 0
  {
      v9 = sub_14000E1D0(&Block, Block_2);      // 取节点
      ... 释放 key 缓冲 ...
      j_j_j_free((void *)v10);                  // 删除节点
  }
```

### 2.5 生命周期两端

accept（`0x140010DD0` `LABEL_25`）：

```c
  if ( CreateIoCompletionPort(s, lpThreadParameter_1[2], i_1, 0) )
  {
      v15 = (char *)&unk_14062BC00 + 112 * i_1;
      Source = inet_ntoa(*(struct in_addr *)&addr.sa_data[2]);
      sub_140002CF0((__int64)v15, i_1, Source, (__int64)s);   // ← +1 入口
```

`sub_140002CF0`（`0x140002CF0`）尾部：

```c
  strcpy_s((char *)(a1 + 16), 0x10u, Source);   // 会话槽 +16 = IP 串（15 字符上界）
  ...
  sub_14000DC40(v11, a1 + 16);                  // ← 传"会话槽里的 IP 串"，即完整 IPv4
```

断线（`0x140010900`）：

```c
  if ( closesocket(s) != -1 || WSAGetLastError() == 10038 )
  {
      sub_14000DF50(v10, (const char *)&unk_14062BC00 + v8 + 16);   // ← -1，参数同为会话槽 IP
      *(_DWORD *)((char *)&unk_14062BC00 + v8 + 8)  = -1;
      *(_DWORD *)((char *)&unk_14062BC00 + v8 + 12) = 0;
      ...
```

`sub_140010900` 的调用者有：accept 线程（`WSARecv` 失败）、`DataRecv`（`0x140010280`：协议长度/头非法、每秒包数超 `word_14062BA78`）、`ConnectServerTimeoutProc`（`'f'` 5 min 空闲踢，`0x140003E20`）。

### 2.6 键形态否定「前缀树」的旁证

全库唯一构造「三段 IP 前缀串」的地方是 `0x140004B90` 里的 `sub_14000DB00(Buffer, Format)`，`Format = "%u.%u.%u"`；但该串只用于授权/诱饵包 XOR 解密的比对（`a1[3]/a1[4]/a1[5]` 三字节比较），**从未喂给 `::Block` 或 `qword_14062BBE8`**。两张表的 key 一律是 `strcpy_s(dest,16,inet_ntoa(...))` 的**完整** 15 字符串。

### 2.7 节点布局（两张表同构，尺寸不同）

| 偏移 | `::Block`（0x58 B，每 IP 并发数） | `qword_14062BBE8`（0x88 B，AntiDDos 状态） |
|---|---|---|
| +0/+8/+16 | 左 / 父 / 右（`+25` = isnil） | 同 |
| +32 | key `std::string`（size@+48, cap@+56） | 同 |
| +64 | `char[16]` IP 串 | `char[16]` IP 串 |
| +80 | **u16 并发计数** | **u16 `ConetCnt`（累计连接数）** |
| +88 | — | `std::string` HWID |
| +120 | — | `dword Tick`（最近一次 accept 时刻） |
| +124 | — | `dword strike`（自动封禁计次） |
| +128 | — | `dword enabledType`（0/1/2/4） |

> 三表分立（与 cs-slots 的槽位取证交叉核对一致）：① 槽数组 `unk_14062BC00`（10000 × 112 B，会话/缓冲/HWID）；② `::Block`（每 IP 并发数）；③ `qword_14062BBE8`（AntiDDos 状态）。准入判定只碰 ②③，槽位分配只碰 ①，互不共享计数器。

面板 `DialogFunc`（`0x1400043A0`）逐行打印的格式串把这四个字段钉死：

```c
wsprintfA(lParam, "IPAddr:%s | HWID:%s | ConetCnt:%d | enabledType:%d | Tick:%d",
          (const char *)i_1 + 64,      // ip
          v24,                          // hwid
          *((unsigned __int16 *)i_1 + 40),  // +80 ConetCnt
          *((_DWORD *)i_1 + 32),            // +128 enabledType
          TickCount - v25);                 // 现在 - (+120)
```

状态码写入点：

| 值 | 写入者 | 语义 |
|---|---|---|
| 0 | `sub_1400013F0` 插入路径（`v33[1]=0`） | 首见，未绑 HWID |
| 1 | `sub_140001CB0`（`SetHWIDInfo`，`0x1400047C0` 调用） | 已绑 HWID |
| 2 | `sub_140001B10`（面板「Allow IP」`0x1400043A0`；`0x140004B90` 授权通过路径） | **手动放行** |
| 4 | `sub_1400013F0`（自动）/ `sub_140001920`（`a4=4`，`0x1400047C0` HWID 校验失败、`0x140010280` 协议非法/超速） | **封禁** |

面板「Save」把 `state∈{3,4}` 的行写成 `"*%s"` 落日志（`*` = 封禁标记）。

---

## 三、可落代码的规格

### 3.1 数据结构

```
IpGuard {
    // 表 A：每 IP 并发连接数（原 ::Block，节点 0x58）
    concurrent:  Map<string ip, u16 count>
    // 表 B：AntiDDos 状态（原 qword_14062BBE8，节点 0x88）
    states:      Map<string ip, { u16 conetCnt; string hwid; uint tick; int strike; int enabledType }>
}

Cfg {
    bool   UseControlIP;      // ← dword_14062BA7C（键名为强推定）
    int    MaxIpConnection;   // ← dword_14062BA80（默认 20）
    ushort MaxPacketPerSecond;// ← word_14062BA78（默认 15，与准入门无关，见 §5）
}
```

### 3.2 准入判定（accept 前，等价实现）

```
fnCondition(clientIp):
    # 1. 总开关：关闭 ⇒ 一律放行（CF_ACCEPT=0）
    if Cfg.UseControlIP == 0: return ACCEPT

    # 2. AntiDDos 状态门：命中且 state==4 ⇒ 拒绝（CF_REJECT=1）
    #    （原版此处带副作用：未命中会自插 count=1,state=0；state==0 时 strike 达 5 自动置 4）
    st = states.get(clientIp)
    if st == null:
        states[clientIp] = { conetCnt:1, hwid:"", tick:now, strike:0, enabledType:0 }
    else:
        if st.enabledType == 4: return REJECT
        if st.conetCnt < 5 or st.enabledType != 0:
            if st.enabledType != 0:                      # 已标记（1/2）⇒ 只计数
                st.conetCnt += 1; st.tick = now
            else:
                st.strike += 1
                if st.strike < 5:
                    st.conetCnt += 1; st.tick = now
                else:
                    st.enabledType = 4; return REJECT     # 第 5 次未绑 HWID ⇒ 自动封
        else:
            st.enabledType = 4; return REJECT             # conetCnt>=5 且 state==0

    # 3. 并发限额门：accept ⟺ count < MaxIpConnection（缺失视为 0）
    c = concurrent.get(clientIp) or 0
    return ACCEPT if c < Cfg.MaxIpConnection else REJECT
```

> 注意原版第 3 步把「未命中」写成 `v14 = MaxIpConnection != 0`、再 `return !v14`，与 `0 < 限额` **在限额 ≥0 时完全等价**；只有限额为负（`0xFFFFFFFF`）时两者才分叉（未命中会被拒）。落码用 `c < limit` 更稳。

### 3.3 计数生命周期

```
on_accept(slot, clientIp):            # StartAddress → sub_140002CF0
    slot.ip = clientIp                # 会话槽 +16 存 15 字符以内的 IP 串
    concurrent[clientIp] = (concurrent.get(clientIp) or 0) + 1     # 首次则建 1

on_disconnect(slot):                  # sub_140010900 → sub_14000DF50
    ip = slot.ip
    if ip in concurrent:
        concurrent[ip] -= 1
        if concurrent[ip] == 0: concurrent.remove(ip)              # 减到 0 即删项
```

### 3.4 失败方向（必须照抄，不可"更安全地"反写）

| 条件 | 原版行为 | 落码必须 |
|---|---|---|
| `UseControlIP == 0` | `return 0` = **ACCEPT** | 全放行 |
| 未配 `MaxIpConnection`（=0）且 `UseControlIP == 1` | 未命中 → `return 1` = **REJECT** | **全拒**（这是原版"开闸不设限就全拒"的坑，别改成放行） |
| 两张表皆空 + `UseControlIP == 1` + 限额>0 | 未命中 → `return 0` = ACCEPT | **全放行** |
| 命中 `state==4` | `return 1` = REJECT | 拒 |
| `count >= 限额` | `return 1` = REJECT | 拒 |

---

## 四、配置来源

### 4.1 `.rdata` 键面（`.ida-mcp/_unlicense_cs/unpacked_ConnectServer.exe`）

```
0x17dc8  ".\ConnectServer.ini"
0x17de0  "ServerSerial"        0x17df0  "ConnectServerInfo"
0x17e08  "LauncherSwitch"      0x17e60  "ConnectServerPortTCP"
0x17e78  "ConnectServerPortUDP" 0x17ea0 "JoinServerAddress"   0x17eb8 "JoinServerPort"
0x17ec8  "MaxIpConnection"     0x17ed8  "MaxCreateAccount"    0x17ef0 "UseControlIP"
0x17f00  "CreateAccountUniqueHotmail"
0x17f68  "MaxPacketPerSecond"  0x17f88  "Version" ...
0x18018  "NewLicenseServer"    0x18030  "DisconnectLog"
0x18040  "LauncherWEBZEN_enabledFristConnection"   0x18068 "AntiDDosLogs"
0x18078  "ServerList.dat"
```

### 4.2 实机 ini（`reference/.../MU_CONNECTSERVER_DIAG.txt`）

```ini
[ConnectServerInfo]
MaxIpConnection = 20
MaxPacketPerSecond = 15
UseControlIP=1
```

`MaxIpConnection=20` / `MaxPacketPerSecond=15` 与 `dword_14062BA80` / `word_14062BA78` 一一对应（同型、相邻、语义吻合），可信度高。

### 4.3 `dword_14062BA7C` 键名的置信度

- **可证**：它是布尔型总开关，位于 `MaxPacketPerSecond`(u16, BA78) 与 `MaxIpConnection`(i32, BA80) 之间；`fnCondition` 首行按 `!flag` 短路。
- **强推定**：= `UseControlIP`（ini 键面里唯一符合该位置/语义的布尔键；实机 ini 里 `UseControlIP=1` 与"生效中"一致）。
- **未证**：加载器被 Themida 虚拟化，**明文伪码里 `14062BA7C` / `14062BA80` 只有 1 处引用（均为读）**，无写点、无 `GetPrivateProfile*`、无 `.ini` 字面量引用 → 无法从伪码证明"该键 → 该全局"的赋值链路，也无法证明缺省值。

---

## 五、附带订正（与既有文档冲突处）

1. `S21-ConnectServer/docs/ConnectServer_协议面取证_2026-09-28.md` §3.4「开关 `dword_14062BA7C`（**0 = 全拒**）」→ **错**，应为 **0 = 全放行（CF_ACCEPT）**。
2. 同处「精确 IP 集合命中即**收**」→ **反了**，命中 `sub_1400013F0()==1` 是**拒**（该函数返回值 1 只出现在 `state==4`）。
3. 同处「子网前缀树 / 每**网段**限额」→ **错**，`::Block` 是**每 IP** 并发计数表，键为完整 IPv4 串，比较为字典序，没有任何前缀截断或前缀匹配。
4. 同处 §7 表 ⑤「全局每 IP 计数近似（`MaxIpConnection`）」方向正确，但需补：限额比较在 `::Block` 表、封禁判定在 `qword_14062BBE8` 表，**两套独立计数器**（前者并发、后者累计+状态）。

---

## 六、仍未证

1. **`dword_14062BA7C` / `dword_14062BA80` 的运行期实际值**：ini 加载器在 `.themida`（VM）内，明文 421 函数无写点。两处 exe 的 `.data` 段 `rsz=0x508a00` 仅覆盖到 RVA `0x52BA00`，而这两个全局在 RVA `0x62BA7C`/`0x62BA80` → **文件里是零填充（加载即 0）**，除非被 VM 代码写入。⇒ "出厂是否 0" 无法静态证实；`UseControlIP` 缺省值亦然。
2. **`UseControlIP` → `dword_14062BA7C` 的赋值链**（强推定，非实证）。
3. **`::i` 与 `qword_14062BBE8` 是否同一对象**：`DialogFunc`（`0x1400043A0`）遍历的是 IDA 命名的 `::i`，节点布局与 `qword_14062BBE8` 完全同构；面板「Allow IP」调用的 `sub_140001B10` 明确操作 `qword_14062BBE8`。疑为同一实例的两种符号写法，未逐一验证地址。
4. **`dword_14062B994 == 1` 分支**（`0x140004B90` 里在授权通过时调用 `sub_140001B10` 自动放行）的语义：该全局同为只读、无写点，无法证明何时为 1。
5. **`state==3` 的写入点**未找到（面板 Save 按 `state-3 <= 1` 判 `{3,4}` 为准封禁态，暗示 3 也存在）；亦未找到 `sub_140001920` 以 `a4=3` 调用的位置。
6. **`enabledType` 位图语义**（"enabledType" 字面像位标志，代码却按标量 `==4` 判）——无进一步证据。

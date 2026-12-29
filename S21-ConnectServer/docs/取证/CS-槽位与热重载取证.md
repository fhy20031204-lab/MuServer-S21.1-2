# CS 槽位分配与 ServerList 热重载 · 一手取证

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> 语料：`ida_pseudo/ConnectServer_pseudo/shard_000..009.json`（4643 个函数，地址区间 `0x140001000`–`0x140018300` 为主，另含 CRT/STL 高地址段）
> 方法：逐函数读伪码；关键常量按十六进制原样保留；所有结论都能在下列「伪码证据」小节找到原句。
> 不引用 `S21/ServerSource/src`，未修改任何代码。

---

## 一、结论摘要（7 条）

**① 槽分配是「两段式」，不存在强抢活跃连接。**
`0x140010DD0`（accept 线程）在 `WSAAccept` 成功后进临界区，先跑 **第一段：在「已空闲」的槽里挑一个「最久没被用过」且**空闲时长 `Now - slot+88 > 0x2710`（10000 ms，严格大于）**的槽**；挑不到再跑 **第二段：从全局游标 `i_0` 起环形扫最多 10000 次，取第一个空闲槽**。两段都只接受「空闲槽」，**没有任何一处会关闭/抢占一个正在连的槽**。
所谓「槽满偷最老空闲」应订正为 **「优先复用最老的已断开槽（断开 >10 s 者中取 disconnect 时刻最早的一个）」**，其真实工程目的是给刚释放的槽留 10 s 冷却（避免 IOCP 旧 OVERLAPPED 未回收就复用）。

**② 空闲槽判定三分量（与 `sub_140010740`/`sub_140010900` 的守卫完全互反，可交叉验证）：**

```
free(slot) :=  slot.code(索引,+8) > 9999  ||  slot.connected(+12) == 0  ||  slot.socket(+64) == -1
```

**③ 槽满（10000 个全部在用）时：直接 `closesocket(s)` 丢弃新连接，无任何日志、无返回值、不重试。**
原句：`LABEL_24: closesocket((SOCKET)s); LeaveCriticalSection(lpCriticalSection);`。第二段的退出条件是 `if ( ++v11 >= 10000 ) goto LABEL_24;`。

**④ accept 前后全流程已完整还原（见 §2.4）：`WSAAccept` 带 `fnCondition` 条件回调（按 IP 的在册连接数做准入）；**不设任何 socket 选项**（全库无 `setsockopt`/`TCP_NODELAY`/`SO_RCVBUF` 调用）；成功即 `CreateIoCompletionPort(s, iocp, slotIndex, 0)` → 槽初始化（含**立刻发 4 字节 `C1 04 00 01`**）→ **立刻投递首个 `WSARecv`（2048 B）**。

**⑤ 热重载只有 GUI 一个入口，没有文件监视。**
`WM_COMMAND` 且 `(wParam & 0xFFFF) == 32771` → `sub_140016000(&unk_14062B8E8, "ServerList.dat")`。全库检索 `FindFirstChangeNotification` / `ReadDirectoryChangesW` / `FindNextChangeNotification` **零命中**。

**⑥ 重载的字段保留策略（关键）：**
| 状态 | 位置 | 重载后 |
|---|---|---|
| 旧服务器表 | `map` @ `mgr+24`（节点值 72 B） | **整表清空重建**，重复 code 取首条 |
| 单服运行期（在线标志 / 心跳 tick / 负载 / 4×u16 统计） | 表项 `+54 / +56 / +60 / +62..+69` | **被显式清零**（不保留，重载后全部显示离线） |
| JoinServer 状态（在线标志 / tick / 4 B 负载） | `mgr+8 / +12 / +16` | **原样保留**（不在 map 内） |
| 1 万个客户端槽 | `unk_14062BC00` | **完全不动**（loader 不碰任何 socket 状态） |
| 装载失败（打不开/读不出） | — | 走 `sub_140011810` 报错，**旧表原样保留**（清表发生在 Load 成功之后） |
| 解析中途异常 | — | 异常被 catch，但**表已被清空** → 可能留下半张表 |

**⑦ `ServerList.dat` 文法（6 列，逐 token 顺序已锁定）：**

```
<code:number>  <type:number>  "<name:string>"  "<address:string>"  <port:number>  <SHOW|任意串>
...
end
```

- 第 6 列**不是布尔数字**，而是**字符串和 `"SHOW"` 比较**（`j_strcmp(Str1, "SHOW") == 0`）。
- **不存在 `PasiveServer` 列**——parser 每行只读 6 个 token。
- 终止 token 是 **`"end"`**，它并不是独立常量，而是 `&aAabbccddefgghh_2[36]`：编译器字符串池把 `strftime` 格式串 `"aAbBcCdDeFgGhHIjmMnprRStTuUVwWxXyYzZ"`（36 字符）与 `"end"` 首尾相连成 `"aAbBcCdDeFgGhHIjmMnprRStTuUVwWxXyYzZend"`，偏移 36 正好落在 `'e'`。

---

## 二、伪码证据

### 2.1 槽池与槽结构

`0x140001050`（初始化，静态构造期）：

```c
__int64 sub_140001050()
{
  sub_140016E80(&unk_14062BC00, 112, 10000, sub_140002BB0, sub_140002C80);
  return sub_140016E00(sub_140017F60);
}
```

- `sub_140016E80(a1, n112, n10000, ctor, dtor)`：`for (i = 0; i != n10000; ++i) { ...ctor...; a1 += n112; }` —— **静态数组，112 B × 10000 = 1,120,000 B，进程生命周期内只构造一次**（析构注册 `sub_140017F60 → sub_140016EF0(&unk_14062BC00, 112, 10000)`）。

`sub_140002BB0`（构造）原句：

```c
  *(_QWORD *)a1 = &CClientManager::`vftable';
  *(_DWORD *)(a1 + 8) = -1;                 // 槽索引 = -1（未占用）
  *(_DWORD *)(a1 + 12) = 0;                 // 连接标志 = 0
  *(_QWORD *)(a1 + 64) = -1;                // socket = INVALID_SOCKET
  *(_QWORD *)(a1 + 72) = 0;                 // recv ctx = null
  *(_QWORD *)(a1 + 80) = 0;                 // send ctx = null
  *(_QWORD *)(a1 + 88) = 0;                 // +88 / +92 清零
  *(_QWORD *)(a1 + 96) = 0;
  *(_DWORD *)(a1 + 104) = GetTickCount();
  sub_1400021F0((void **)(a1 + 32), aNone, 4u);   // std::string = "none"
  *(_QWORD *)(a1 + 56) = 15;                // std::string SSO 容量
```

**槽内存布局（112 B，均已实证）：**

| 偏移 | 类型 | 语义 | 写入点 |
|---|---|---|---|
| +0 | vftable | `CClientManager::`vftable'` | ctor |
| +8 | u32 | **槽索引**（`-1` = 未占用） | `sub_140002CF0` / `sub_140010900` |
| +12 | u32 | **已连接标志**（1=占用） | 同上 |
| +16 | char[16] | **IP 串**（`strcpy_s(...,0x10)`） | `sub_140002CF0` |
| +32 | std::string(32 B) | **HWID**（`"none"` 占位，SSO 15） | `sub_1400021F0` |
| +64 | u64 | **SOCKET** | `sub_140002CF0` |
| +72 | ptr | **recv ctx**（0x840=2112 B） | `sub_140002CF0` |
| +80 | ptr | **send ctx**（0x1840=6208 B） | `sub_140002CF0` |
| +88 | u32 | **建连/断连时刻**（timeout 用它！见下） | accept / disconnect |
| +92 | u32 | **最后一帧时刻**（`sub_1400047C0` 每帧刷新） | 帧分发 |
| +96 | u32 | 未见读写（仅 ctor 清零） | — |
| +100 | u32 | **限速计数**（每帧 ++） | `sub_140010280` |
| +104 | u32 | **限速窗口起点**（1 s 窗口） | accept / disconnect |

> 订正既有文档：IP 串实际在 **+16**、HWID 在 **+32**（文档写 "+0 / +16"，是漏掉了 vftable 与 index 两个前置字段）。

### 2.2 槽选择算法（`0x140010DD0`，`WSAAccept` 之后的临界区内）

```c
    EnterCriticalSection(lpCriticalSection);
    i_2 = i_0;                 // 全局游标（见 §5 仍未证）
    i_1 = -1;                  // 选中的槽索引
    n0x2710_1 = 0;             // 当前最大空闲毫秒
    for ( i = 0; i < 10000; ++i )                              // ← 第一段：挑「最老的空闲槽」
    {
      v9 = 112 * v3;
      if ( *((_DWORD *)&unk_14062BC00 + 28 * v3 + 2) > 0x270Fu      // +8 索引 > 9999
        || !*(_DWORD *)((char *)&unk_14062BC00 + v9 + 12)           // 或 +12 == 0
        || *(_QWORD *)((char *)&unk_14062BC00 + v9 + 64) == -1 )    // 或 socket == -1  → 空闲
      {
        if ( *(_QWORD *)((char *)&unk_14062BC00 + v9 + 72) )        // 曾经用过（recv ctx 已分配）
        {
          if ( *(_QWORD *)((char *)&unk_14062BC00 + v9 + 80) )      // 且 send ctx 已分配
          {
            n0x2710 = GetTickCount() - *(_DWORD *)((char *)&unk_14062BC00 + v9 + 88);
            if ( n0x2710 > 0x2710 && n0x2710 > n0x2710_1 )          // 空闲 > 10000 ms，且比当前最优更久
            {
              i_1 = i;                                             // 记下最老的那个
              n0x2710_1 = n0x2710;
            }
          }
        }
      }
      ++v3;
    }
    v3 = 0;
    if ( i_1 != -1 )
      goto LABEL_25;                                            // 命中 → 直接用
    v11 = 0;
    while ( 1 )                                                  // ← 第二段：环形扫第一个空闲槽
    {
      v12 = 112LL * i_2;
      if ( *(_DWORD *)((char *)&unk_14062BC00 + v12 + 8) > 0x270Fu
        || !*(_DWORD *)((char *)&unk_14062BC00 + v12 + 12)
        || *(_QWORD *)((char *)&unk_14062BC00 + v12 + 64) == -1 )
      {
        break;                                                   // 命中
      }
      v13 = i_2 - 9999 < 0;
      if ( v13 == __OFSUB__(++i_2, 10000) )                      // i_2 = ++i_2 % 10000
        i_2 = 0;
      if ( ++v11 >= 10000 )                                      // 转满一圈
        goto LABEL_24;
    }
    i_1 = i_2;
```

**判定条件的语义（逐项确认）：**

- 三个 `||` 分支全部是「**该槽没有被占用**」，不是「该槽在忙」。可用 `sub_140010740`（发送）反向验证：

```c
  if ( (unsigned int)n0x270F > 0x270F ) goto LABEL_7;            // 索引非法
  if ( *((_DWORD *)&unk_14062BC00 + 28 * n0x270F + 2) > 0x270Fu ) goto LABEL_7;
  if ( !*(_DWORD *)((char *)&unk_14062BC00 + v9 + 12) ) goto LABEL_7;   // 未连接
  if ( *(_QWORD *)((char *)&unk_14062BC00 + v9 + 64) == -1 ) goto LABEL_7; // 无 socket
```

- 因此第一段**不可能命中正在服务的槽**（活跃槽三项全不成立），它命中的是「**已经被 `sub_140010900` 断开、但 recv/send ctx 还在（`+72/+80` 非空）**」的槽；这类槽的 `+88` 就是**断开时刻**（见 2.3），所以 `Now - +88` 就是「**已空闲了多久**」。
- 阈值常量：**`0x2710` = 10000 ms = 10 s，严格大于**（`> 0x2710`，即 10000 ms 本身不算）。
- 第一段选中后**不做任何善后**（不 close、不日志）：进门时该槽 `socket == -1` / `connected == 0`，随后 `sub_140002CF0` 直接覆写全部字段；`sub_140002CF0` 里也**没有**对旧 socket 调 `closesocket`（因为调用点已保证 `sock == -1`）。

### 2.3 断开时槽被清成什么样（决定了「空闲时长」的口径）

`sub_140010900(a1, idx, caller, line)`（`[SocketManager][Disconnect] (%s,%d)` 就在这里）：

```c
          if ( closesocket(s) != -1 || WSAGetLastError() == 10038 )
          {
            sub_14000DF50(v10, (const char *)&unk_14062BC00 + v8 + 16);   // 该 IP 在册连接数 -1
            *(_DWORD *)((char *)&unk_14062BC00 + v8 + 8)  = -1;           // 索引 = -1
            *(_DWORD *)((char *)&unk_14062BC00 + v8 + 12) = 0;            // 连接标志 = 0
            *(_OWORD *)((char *)&unk_14062BC00 + v8 + 16) = 0;            // IP 串清空
            *(_QWORD *)((char *)&unk_14062BC00 + v8 + 64) = -1;           // socket = -1
            *(_DWORD *)((char *)&unk_14062BC00 + v8 + 88) = GetTickCount();// ★ 断开时刻
            *(_QWORD *)((char *)&unk_14062BC00 + v8 + 92) = 0;
            *(_DWORD *)((char *)&unk_14062BC00 + v8 + 100) = 0;
            *(_DWORD *)((char *)&unk_14062BC00 + v8 + 104) = GetTickCount();
            sub_1400021F0((void **)&byte_14062BC10[v8 + 16], aNone, 4u);  // HWID = "none"
            if ( dword_14062B998 == 1 )
              sub_1400118A0(1, "[SocketManager][Disconnect] (%s,%d)", a3, a4);
          }
```

→ **`+72/+80` 不释放**（因此「用过」的槽永远满足第一段的内层两个非空判断），**`+88` 被改写为断开时刻**。这两点合起来正是第一段「复用最老空闲槽」的数据基础。

### 2.4 accept 全流程（`0x140010DD0` = `StartAddress`）

```c
  addrlen = 16;
  lpCriticalSection = (struct _RTL_CRITICAL_SECTION *)(lpThreadParameter + 4211024);  // SocketMgr+0x404090
  while ( 1 )
  {
    do
      s = (void *)WSAAccept(
                    (SOCKET)dwCallbackData[1],      // param[1] = listen socket
                    &addr,
                    &addrlen,
                    (LPCONDITIONPROC)fnCondition,   // ★ 条件回调
                    (DWORD_PTR)dwCallbackData);
    while ( s == (void *)-1LL && WSAGetLastError() != 10035 );   // 除 WSAEWOULDBLOCK 外，任何错误都立即重试
    EnterCriticalSection(lpCriticalSection);
    ... 槽选择（§2.2）...
```

命中后（`LABEL_25`）：

```c
LABEL_25:
      dwCallbackData = lpThreadParameter_1;
      if ( CreateIoCompletionPort(s, lpThreadParameter_1[2], i_1, 0) )   // key = 槽索引
      {
        v15 = (char *)&unk_14062BC00 + 112 * i_1;
        Source = inet_ntoa(*(struct in_addr *)&addr.sa_data[2]);
        sub_140002CF0((__int64)v15, i_1, Source, (__int64)s);            // 槽初始化 + 立刻发 4 B
        lpOverlapped = *((LPWSAOVERLAPPED *)v15 + 9);                   // = slot+72（recv ctx）
        NumberOfBytesRecvd = 0;
        Flags = 0;
        if ( WSARecv((SOCKET)s, (LPWSABUF)&lpOverlapped[1], 1u, &NumberOfBytesRecvd, &Flags, lpOverlapped, nullptr) == -1
          && WSAGetLastError() != 997 )
        {
          Error = WSAGetLastError();
          sub_1400118A0(1, "[SocketManager] WSARecv() failed with error: %d", Error);
          sub_140010900((__int64)dwCallbackData, i_1, aCsocketmanager_2 /*"CSocketManager::ServerAcceptThread"*/, 715);
        }
        LeaveCriticalSection(lpCriticalSection);
      }
      else
      {
        LastError = GetLastError();
        sub_1400118A0(1, "[SocketManager] CreateIoCompletionPort() failed with error: %d", LastError);
        closesocket((SOCKET)s);
        LeaveCriticalSection(lpCriticalSection);
      }
```

`sub_140002CF0`（槽初始化，accept 里唯一被调用的「落地」函数）：

```c
  *(_DWORD *)(a1 + 8) = a2;                  // 索引
  *(_DWORD *)(a1 + 12) = 1;                  // 占用
  strcpy_s((char *)(a1 + 16), 0x10u, Source);// IP
  *(_QWORD *)(a1 + 64) = a4;                 // socket
  if ( !v6 || !*(_QWORD *)(a1 + 80) ) { ... dword_14062BAF8 = (dword_14062BAF8+1)%10000 ... }
  if ( !v6 ) v6 = sub_140016E18(0x840u);     // recv ctx 2112 B（首用时分配，之后复用）
  if ( !v8 ) v8 = sub_140016E18(0x1840u);    // send ctx 6208 B
  ... recv ctx: +32=2048(len), +40=+56(buf), +48=0, +52=0, +2104=0
  ... send ctx: +32=2048(len), +40=+56(buf), +48=1, +52=0, +2104=0, +6204=0
  *(_DWORD *)(a1 + 88) = GetTickCount();
  *(_DWORD *)(a1 + 92) = 0;
  *(_DWORD *)(a1 + 100) = 0;                 // 限速计数
  *(_DWORD *)(a1 + 104) = GetTickCount();    // 限速窗口
  sub_1400021F0((void **)(a1 + 32), aNone, 4u);       // HWID = "none"
  sub_14000DC40(v11, a1 + 16);                        // 该 IP 在册连接数 +1
  n16778433 = 16778433;                               // 0x010004C1
  return sub_140010740(&off_140125100, v12, &n16778433, 4);   // ★ 立刻发 4 字节 C1 04 00 01
```

**要点：**
- `WSAAccept` 的 `fnCondition` = `0x140010C20`，`lpCalleeData` 传的是 SocketManager 对象本身；回调**返回 1 = CF_REJECT / 0 = CF_ACCEPT**（`CF_ACCEPT` 才是 0），语义见 §2.4.1。
- **没有** `setsockopt` / `ioctlsocket` / `SO_UPDATE_ACCEPT_CONTEXT`：全库检索 `setsockopt|ioctlsocket|TCP_NODELAY|SO_RCVBUF|SO_SNDBUF|SO_LINGER` **零命中**。监听 socket 建立处也只有：

```c
  s_0 = WSASocketA(2, 1, 0, nullptr, 0, WSA_FLAG_OVERLAPPED);
  ...
  if ( bind(s_0, &name, 16) == -1 ) ...
  if ( listen(s_0, 5) == -1 ) ...              // ★ backlog = 5
```
- **首个 `WSARecv` 在 accept 线程里当场投递**（不等 worker），且是在 CS 临界区内完成的。
- accept 失败：`do{...}while (s == -1 && WSAGetLastError() != 10035)` —— **除了 10035 之外的一切错误都无退避地立刻重试**；若恰好是 10035（WSAEWOULDBLOCK，理论上不会出现在阻塞监听 socket 上），代码会**带着 `s == -1` 继续走分配流程**（`inet_ntoa` 用残留 `addr`、`CreateIoCompletionPort(-1)` 必失败 → 打一条 `CreateIoCompletionPort() failed` 后 `closesocket(-1)`）。这是原版实现的一个真实缺陷，落代码时不应照抄。
- 与「偷槽」的调用关系：**没有任何关系**。accept 从不杀已有连接；腾槽完全依赖两条独立路径：①客户端自己断（worker 收到 0 字节 / 错误）；②GUI timer `'f'` 的 `ConnectServerTimeoutProc`（见 §2.4.2）。

#### 2.4.1 `fnCondition`（0x140010C20）—— 每 IP 在册连接数准入

```c
  buf = (struct in_addr *)lpCallerId->buf;
  if ( !dword_14062BA7C ) return 0;                                  // 功能关闭 → CF_ACCEPT
  v5 = inet_ntoa(buf[1]);
  ... 
  if ( sub_1400013F0(v8, (const char *)Source) == 1 ) return 1;      // AntiDDos 表：仅 enabledType==4 才拒（见下）
  ... 在 ::Block（std::map<IP, {..., u16 count@node+80}>）里查该 IP ...
  if ( Block_1 == (const void **)Block ) v14 = dword_14062BA80 != 0; // 不在表里 → count 视作 0
  else v14 = *((unsigned __int16 *)Block_1 + 40) < dword_14062BA80;  // count < 上限
  return !v14;                                                       // 超限 → 1 = CF_REJECT
```
- `::Block` 的增减由 `sub_14000DC40`（accept 时 `++count`，首次插入）与 `sub_14000DF50`（disconnect 时 `--count`，减到 0 删节点）维护，**在册计数与槽表是两套独立结构**（map 节点 0x58 B：`+32 std::string` / `+64 char[16] IP` / `+80 u16 count`）。
- `sub_1400013F0` **不是**纯查询：它维护第三张表（AntiDDos IP 状态表 `qword_14062BBE8`，节点 0x88 B，与 `::Block`、槽表都不同）——**首见自插**（计数=1、记 tick、`return 0` 放行），命中时**只有 `enabledType(+128)==4` 才返回 1（拒）**；`enabledType∈{1,2,3}` 一律放行。

  其封禁是**带 state 前置的嵌套条件**，不能简化成「`ConetCnt>=5` 或 `strike>=5`」（照抄会误封已放行 IP）：

  ```c
  n4 = *(dword*)(node+128);              // enabledType
  if (n4 == 4) return 1;                 // ★ 唯一拒口
  n5 = *(u16*)(node+80);                 // ConetCnt
  if (n5 < 5u || n4) {                   // state==0 时要求 count<5
      if (n4 || (++strike, strike < 5)) { count = n5+1; tick = now; return 0; }
  }
  *(dword*)(node+128) = 4; return 1;     // 自动封禁（仅 state==0 可达）
  ```
  - `state==0`：`ConetCnt>=5` 立即自动封；否则 `strike` 累加，`strike` 到 5 自动封（两条轨道都在**第 5 次**合流）。
  - `state∈{1,2,3}`：`n4` 为真把内外两层都短路成「放行 + `++ConetCnt`」，**永不自动封**（`ConetCnt` 仍会一直涨）。
  - `state==4` 是唯一拒口 ⇒ `return 1` 只可能来自 `+128==4`（自动置 4，或 `sub_140001920(a4=4)` 手动置 4 并断线）。

  细节由 cs-admission 独立取证（`取证/CS-准入门取证.md`，2026-11-04 迁移后同夹），本报告只钉它在 accept 判序里的位置：**在 `::Block` 计数判定之前**。
- 三个开关常量（`dword_14062BA7C` 启用、`dword_14062BA80` 每 IP 上限、`word_14062BA78` 每秒帧数上限）**在 4643 个函数里只读不写**，来源见 §5 第 3 条。
- **注意方向**：`dword_14062BA7C == 0` 时首行 `return 0` 是 **CF_ACCEPT（放行）**，不是"全拒"。

#### 2.4.2 真正会「踢人」的定时器（`0x140003E20` 的 `WM_TIMER`, id `'f'`）

```c
        case 'f':
          for ( i = 0; i < 10000; ++i )
          {
            v11 = 112LL * (unsigned int)i;
            if ( *(_DWORD *)((char *)&unk_14062BC08 + v11) <= 0x270Fu    // 索引合法
              && *(_DWORD *)((char *)&unk_14062BC0C + v11)               // 已连接
              && *(_QWORD *)((char *)&unk_14062BC40 + v11) != -1         // 有 socket
              && GetTickCount() - *(_DWORD *)((char *)&unk_14062BC58 + v11) > 0x493E0 )  // ★ +88
            {
              sub_140010900(&off_140125100, (unsigned int)i, aConnectservert /*"ConnectServerTimeoutProc"*/, 84);
            }
          }
          break;
```
- 阈值 **`0x493E0` = 300000 ms = 5 分钟**，比较的是 **`+88`（建连时刻）**，**不是 `+92`（最后帧时刻）**。
  → 实际语义是「**单条连接存活超 5 分钟即被 `ConnectServerTimeoutProc` 断开**」，而**不是**「空闲 5 分钟」。
  `+92` 由 `sub_1400047C0` 每帧刷新（`*(_DWORD *)((char *)&unk_14062BC00 + v6 + 92) = GetTickCount();`）但 timeout 从不读它。
- 槽虽被复用，`+88` 在 `sub_140002CF0` 里被重置，所以不会误杀新连接。

### 2.5 热重载链路

**唯一入口**（`0x140003E20` = 主窗口过程，`WM_COMMAND = 273`）：

```c
  if ( (_DWORD)n2 == 273 )
  {
    ...
      if ( (unsigned __int16)n104 == 32771 )            // 0x8003
      {
        sub_140016000(&unk_14062B8E8, aServerlistDat);  // "ServerList.dat"
      }
```

`sub_140016000(mgr, path)` 全文要点（按执行顺序）：

```c
  v20 = sub_140016E18(0x320u);                       // 800 B：MemScript 对象
  if ( v20 ) v21 = sub_14000ECB0(v20);
  if ( !v21 )  return sub_140011810(aSCouldNotAlloc_0 /*"[%s] Could not alloc memory for MemScript"*/, ServerList.dat, ...);

  if ( sub_14000ED70((__int64)v21, ServerList.dat) )  // ★ CreateFileA+ReadFile 整个文件进内存
  {
    v18 = *(_QWORD *)(a1 + 24);
    sub_1400153B0(a1 + 24, a1 + 24, *(_QWORD **)(v18 + 8));   // ★ 递归 free 整棵红黑树
    *(_QWORD *)(v18 + 8) = v18;                                // 头节点复位
    *(_QWORD *)v18 = v18;
    *(_QWORD *)(v18 + 16) = v18;
    *(_QWORD *)(a1 + 32) = 0;                                  // size = 0
    try
    {
      while ( (unsigned int)sub_14000EE90((__int64)v21) != 2 ) // 2 = TOKEN_END
      {
        Str2 = (char *)sub_14000F280((__int64)v21);
        if ( !j_strcmp(&aAabbccddefgghh_2[36], Str2) )          // "end"
          break;
        LOWORD(src[0])   = sub_14000F250((__int64)v21);          // code   (number)
        BYTE1(src[13])   = sub_14000F260((__int64)v21);          // type   (number)
        Source           = (char *)sub_14000F290((__int64)v21);
        strcpy_s((char *)src + 2, 0x20u, Source);                // name[32]
        Source_1         = (char *)sub_14000F290((__int64)v21);
        strcpy_s((char *)&src[8] + 2, 0x10u, Source_1);          // address[16]
        HIWORD(src[12])  = sub_14000F260((__int64)v21);          // port   (number → u16)
        Str1             = (char *)sub_14000F290((__int64)v21);
        LOBYTE(src[13])  = j_strcmp(Str1, ::Str2) == 0;          // SHOW 串比较
        BYTE2(src[13])   = 0;   src[14] = 0;   LOBYTE(src[15]) = 0;
        HIWORD(src[15])  = 0;   src[16] = 0;   LOWORD(src[17]) = 0;   // ★ 运行期字段全部清零
        v33 = LOWORD(src[0]);
        qmemcpy(dst, src, sizeof(dst));                           // 72 B
        sub_140014D10((__int64 *)(a1 + 24), (__int64)&v27, &v33); // map[key] 插入（已存在则不覆盖）
      }
    }
    catch ( ... )
    {
      [%s]_Could_not_alloc_memory_for_MemScript = sub_14000F240((__int64)v21);  // 取 obj+544 的错误串
      sub_140011810(...);
    }
    sub_1400118A0(3, aServerlistServ);   // "[ServerList] ServerList loaded successfully"  ★ level 3
    result = (**v21)(v21, 1);            // 虚析构 delete
  }
  else
  {
    ... sub_14000F240 → 错误串 → sub_140011810(...);  ★ 旧表未清、原样保留
  }
```

**「保留哪些运行期字段」的硬证据**：清表 + 重插之后，每行都显式把 `+54/+56/+60/+62/+64/+66/+68` 清零；而 `sub_1400159A0`（GameServer 心跳）正是往这些位置写：

```c
    *((_BYTE *)v3 + 54) = 1;                     // online
    *((_DWORD *)v3 + 14) = GetTickCount();       // = +56 心跳
    *((_BYTE *)v3 + 60) = *(_BYTE *)(a2 + 6);    // 负载
    *((_WORD *)v3 + 31) = *(_WORD *)(a2 + 8);    // +62
    *((_WORD *)v3 + 32) = *(_WORD *)(a2 + 10);   // +64
    *((_WORD *)v3 + 33) = *(_WORD *)(a2 + 12);   // +66
    *((_WORD *)v3 + 34) = *(_WORD *)(a2 + 14);   // +68
```

对照 `sub_140016510`（health check，`a1` = 同一个 mgr 对象）：

```c
  if ( *(_BYTE *)(a1 + 8) && GetTickCount() - *(_DWORD *)(a1 + 12) > 0x2710 )   // JoinServer 心跳超 10 s
  { *(_BYTE *)(a1 + 8) = 0; *(_DWORD *)(a1 + 12) = 0; sub_1400118A0(1, aServerlistJoin_0 /*"[ServerList] JoinServer offline"*/); }
  ...
    if ( *(_BYTE *)(v2 + 86) )                                    // 该服 online？
      if ( GetTickCount() - *(_DWORD *)(v15 + 60) > 0x2710 )      // 心跳超 10 s
      { *(_BYTE *)(v2 + 86) = 0; *(_DWORD *)(v2 + 88) = 0;
        sub_1400118A0(0, "[ServerList] GameServer offline (%s) (%d)", (const char *)(v2 + 34), *(unsigned __int16 *)(v2 + 32)); }
```

`sub_140015FA0`（JoinServer 心跳）写的是 `mgr+8/+12/+16`，**这三处 `sub_140016000` 完全不碰** → **JoinServer 状态跨重载存活，各 GameServer 的在线状态不存活**。

### 2.6 `ServerList.dat` 行解析：字段顺序与结构偏移

MemScript 词法访问器的真实语义（4 个都是 1~3 行的薄封装，可直接逆向出语法）：

| 地址 | 伪码 | 语义 |
|---|---|---|
| `0x14000F250` | `return (unsigned int)(int)*(float *)(a1 + 280);` | `GetNumber()`：**取当前 token 的数值（内部以 float 存储，取整返回）** |
| `0x14000F260` | `sub_14000EE90(a1); return (unsigned int)(int)*(float *)(a1 + 280);` | `NextToken(); GetNumber();` |
| `0x14000F280` | `return a1 + 284;` | `GetTokenString()`：当前 token 的文本缓冲 |
| `0x14000F290` | `sub_14000EE90(a1); return a1 + 284;` | `NextToken(); GetTokenString();` |
| `0x14000F240` | `return a1 + 544;` | `GetLastError()`：错误串缓冲（`Load` 会写 `"[%s] Could not open file"`） |

→ 注意 **数值一律按 float 解析再截断为整数**（`55901` → 55901.0f → 55901）；端口虽然按 16 位落盘但可到 65535。

**`src` 结构（72 B，即 `int src[20]` 的实占部分，`qmemcpy(dst, src, 72)` 整块拷入 map 节点）：**

| src 偏移 | 实际字节 | 类型 | 来源 token | 备注 |
|---|---|---|---|---|
| src[0] 低 16 | **+0** | u16 | 第 1 个 `GetNumber` | **code / Index**（也是 map 键） |
| src[0] 高 16 | +2 | — | — | `strcpy_s((char*)src+2, 0x20, ...)` 覆盖 |
| src+2 | **+2** | char[32] | 第 1 个 `GetString` | **name** |
| src[8]+2 | **+34** | char[16] | 第 2 个 `GetString` | **address** |
| src[12] 高 16 | **+50** | u16 | 第 2 个 `GetNumber` | **port** |
| src[13] 低 8 | **+52** | u8 | 第 3 个 `GetString` == `"SHOW"` | **show**（1/0） |
| src[13] 次 8 | **+53** | u8 | 第 2 个 `GetNumber` | **type** |
| src[13] 3rd 8 | **+54** | u8 | 清零 | **online（运行期）** |
| src[14] | **+56** | u32 | 清零 | **心跳 tick（运行期）** |
| src[15] 低 8 | **+60** | u8 | 清零 | **负载（运行期）** |
| src[15] 高 16 | **+62** | u16 | 清零 | 统计 1（运行期） |
| src[16] | **+64** | u16 | 清零 | 统计 2（运行期） |
| src[17] 低 16 | **+68** | u16 | 清零 | 统计 3（运行期） |

- map 节点布局：`_Tree_node` 头 **28 B** + `key` **4 B @28** + `ServerInfo` **72 B @32**（health check 里的 `v2+32 / v2+34 / v2+86 / v2+88` 全部对得上）。键宽按「插入时 `*((_DWORD *)v6 + 7) < *v14`、查找时 `int v6 = a2` 传 4 字节」推定为 4 B；实际取值来源 `LOWORD(src[0])`（零扩展），故等价于 u16 索引。
- **与文档对照**：`code u16@0 / name[32]@2 / address[16]@34 / port@50 / SHOW@52 / type@53` —— **完全一致，无订正**。
- **`PasiveServer` 列不存在**：parser 每行恰好消耗 6 个 token（`GetNumber, Next+Number, Next+String, Next+String, Next+Number, Next+String`），多写的列会被当成下一行的起始 token 而解析错乱，没有任何「可选第 7 列」分支。
- **重复 code**：`sub_140014D10` 命中已存在键时直接返回旧节点（`if ( ... !(v8 = *v14 < *(_DWORD *)(v13 + 28)))` → 返回已有），**不覆盖**，即「先出现者生效」。
- **缺 `end` 也能过**：循环条件只是 `!= TOKEN_END(2)`，文件读完（2）同样跳出并打印成功日志，不做「至少 1 条」校验。

### 2.7 终止 token `"end"` 的真身

```c
        if ( !j_strcmp(&aAabbccddefgghh_2[36], Str2) )// "aAbBcCdDeFgGhHIjmMnprRStTuUVwWxXyYzZend"
          break;
```

- 该常量完整内容：`"aAbBcCdDeFgGhHIjmMnprRStTuUVwWxXyYzZend"`（IDA 已把 `strftime` 格式串与 `"end"` 做了字符串池尾接）。
- 前缀 `"aAbBcCdDeFgGhHIjmMnprRStTuUVwWxXyYzZ"` 恰好 **36 字符**（a A b B c C d D e F g G h H I j m M n p r R S t T u U V w W x X y Y z Z），故 `[36]` 起就是 **`"end"`**。
- 比较用 `j_strcmp`（`strcmp` 直通 thunk）：**大小写敏感**，`END` / `End` 都不会终止。

---

## 三、可落代码的规格

### 3.1 槽分配（`AcquireSlot`）

常量：`SLOT_COUNT = 10000`，`SLOT_SIZE = 112`，`REUSE_GRACE_MS = 0x2710`（10000），`INVALID = -1`。

```
AcquireSlot() -> int:                       // 调用时必须已持有 socketMgr 锁
    # 第一段：优先复用「已断开超过 10 s」的槽，取断开最早者
    best = -1; bestIdle = 0; now = GetTickCount()
    for i in 0 ..< 10000:
        s = slots[i]
        if s.index > 9999 or s.connected == 0 or s.socket == INVALID_SOCKET:
            if s.recvCtx != null and s.sendCtx != null:        # 曾被用过（缓冲区未释放）
                idle = (uint32)(now - s.disconnectedAt)        # s+88
                if idle > 10000 and idle > bestIdle:
                    best = i; bestIdle = idle
    if best != -1: return best

    # 第二段：环形扫，最多 10000 次，取第一个空闲
    idx = g_scanCursor                                     # 见「仍未证」
    for n in 0 ..< 10000:
        s = slots[idx]
        if s.index > 9999 or s.connected == 0 or s.socket == INVALID_SOCKET:
            return idx
        idx = (idx + 1) % 10000
    return -1                                              # 满槽 → 调用方 closesocket 丢弃
```

调用方（accept 线程，等价行为）：

```
sock = WSAAccept(listenSock, &addr, &addrLen, fnCondition, ctx)
lock:
    idx = AcquireSlot()
    if idx == -1:
        closesocket(sock); unlock; continue        # 原版：静默丢弃，无日志
    if CreateIoCompletionPort(sock, iocp, idx, 0) == 0:
        log("[SocketManager] CreateIoCompletionPort() failed with error: %d"); closesocket(sock); unlock; continue
    InitSlot(idx, inet_ntoa(addr.sin_addr), sock)  # ①清空/写 idx,connected,ip,socket,+88,+104 ②缓冲区（首用时分配）
                                                   # ③HWID="none" ④IP 在册计数 +1 ⑤send(C1 04 00 01)
    WSARecv(sock, recvCtx.wsabuf, ...)             # 立刻投递首个接收
unlock
```

**必须一并照抄的语义细节（少一条就会改变可观测行为）：**
1. `+88` = 建连时刻，断开时改写为断连时刻；`+72/+80`（缓冲区）**断开不释放**。
2. 「最老空闲」判定要求 `idle > 10000` 严格大于，且要求 recv/send ctx 均已分配（即曾用过）。
3. 槽满 → `closesocket` 静默丢弃，**不排队、不回包、不写日志**。
4. 首帧 `0x010004C1`（LE 字节 `C1 04 00 01`）在 accept 线程内、注册 IOCP 后立即发送，早于任何接收。
5. 每次 accept 都要把该 IP 的在册计数 +1（`sub_14000DC40`），断开 -1 并在归零时删条目（`sub_14000DF50`）。

### 3.2 热重载（`ReloadServerList`）

```
ReloadServerList(path = "ServerList.dat") -> bool:
    parser = MemScript()
    if not parser.Load(path):                       # CreateFileA + ReadFile 整文件
        ReportFatal(parser.LastError)               # "[ServerList.dat] Could not open file" / "...Could not read file"
        return false                                # ★ 旧表保持不动
    ClearServerMap()                                # 递归 free 全部节点；header 复位；count = 0
    while parser.GetToken() != TOKEN_END:
        if parser.TokenString == "end": break       # 大小写敏感
        info = new ServerInfo(72B)                  # 全零
        info.code    = parser.GetNumber()           # u16（float→int 截断）
        info.type    = parser.NextNumber()          # u8
        info.name    = parser.NextString()          # ≤31 字符（strcpy_s 0x20）
        info.address = parser.NextString()          # ≤15 字符（strcpy_s 0x10）
        info.port    = parser.NextNumber()          # u16
        info.show    = (parser.NextString() == "SHOW") ? 1 : 0
        # info.online/lastTick/load/stat1..4 = 0（运行期字段一律归零）
        map.emplace(info.code, info)                # 已存在则忽略（首条生效）
    log(level=3, "[ServerList] ServerList loaded successfully")
    return true
```

**保留策略（照抄）**
- 保留：`mgr+8/+12/+16`（JoinServer 在线标志 / 心跳 tick / 4 B 负载）、1 万个客户端槽、所有 socket。
- 不保留：表内每行的 `+54/+56/+60/+62..+69`。
- 后果（应作为回归用例）：重载后 GUI 上所有 GameServer 立即转为离线，直到它们下一次心跳（`0x01` 帧）重新置位；`[ServerList] GameServer online (...) (...)`, 会**再打一遍**（因为 `+54` 已归零）。

### 3.3 `ServerList.dat` 文法（BNF）

```
file     := { comment_or_blank } { entry } [ "end" ] { junk }
entry    := NUMBER  NUMBER  STRING  STRING  NUMBER  STRING
NUMBER   := 十进制整数（按 float 解析后截断）
STRING   := '"' <任意字符> '"'（互斥：name ≤31B、address ≤15B，超长由 strcpy_s 截断）
comment  := '//' ... EOL（MemScript 词法内部处理）
第6列     := 与 "SHOW" 逐字节相等则 show=1，否则 show=0（大小写敏感）
```

> 与「6 列」文档一致，但请注明：**第 6 列是字符串**，`SHOW` 才置 1，其它任何文本（含写成数字 `1`）都置 0。数字 token 走 `GetTokenString` 时返回的文本形态未单独验证，见 §5。

---

## 四、对既有文档的订正（`S21-ConnectServer/docs/ConnectServer_协议面取证_2026-09-28.md`）

| 行 | 原文 | 订正 |
|---|---|---|
| 43-44 | 「IP 串 @+0 · HWID 串 @+16」 | 实为 **IP @+16、HWID @+32**（+0 是 vftable，+8 是索引，+12 是占用标志） |
| 44 | 「槽满时**偷最老空闲槽**（空闲 >10 s 中取最大者）」 | 阈值对，但不是"偷"活连接：**只在已空闲槽中挑断开最久者**；全都空闲 <10 s 时退化为**从头顺序取第一个空闲**；**全忙则 `closesocket` 静默拒绝** |
| 97 / 227 | 「5 min **空闲**踢」「槽活动时间（最后 accepted 帧）超 0x493E0」 | 比较的是 **+88 建连时刻**，不是 +92 最后帧时刻 ⇒ 实际是「**连接存活超 5 分钟即断**」 |
| 118 | 「菜单 32771 热重载（清 map 重灌）」 | 正确，补充：**失败时旧表保留**（清表在 Load 之后）；解析异常时会留下半张表；JoinServer 状态不受影响 |
| 157 | 「ServerList.dat 字段 code/name/address/port/type/SHOW 一一对应」 | 顺序正确；补充**第 6 列是字符串比较**，无 `PasiveServer` 列 |
| 181 | 「槽满偷最老空闲」 | 同 44 行订正 |

---

## 五、仍未证（需补语料或读二进制才能定案）

1. **全局游标 `i`（伪码中显示为 `i_0`）**：作为第二段回退扫描的起始槽。全库 **4643 个函数里只有这一处读、没有任何一处写**，因此运行期恒为其 `.data` 初值（推测 0，即「从 0 号槽顺序找」）。**需读原始 exe 的 .data 段或完整反汇编确认初值与是否存在库外写入**（本结论不影响算法骨架：只要"从某处起环形扫 10000 次"）。
2. **启动期首次装载的调用点**：伪码库里 `sub_140016000` 仅被 `0x140003E20`（菜单）调用一次，且 `"ServerList.dat"` 字符串也只有一处引用；库里同时**没有任何 `CreateWindowExA/RegisterClassExA/GetMessage/DispatchMessage/SetTimer`**，说明 **WinMain / GUI 初始化函数不在本伪码库内**。因此 timer `'d'/'e'/'f'/'g'/'h'` 的**周期**无法从语料确定（只能确定 `'f'` 的处理体）。
3. **准入/限速三个常量的初值（半解，赋值链仍未证）**：`dword_14062BA7C` / `dword_14062BA80` / `word_14062BA78` 全库只读不写、明文无 `GetPrivateProfile*`/`RegQueryValue*` 调用。但 `.rdata` 中存在 `.\ConnectServer.ini`、`[ConnectServerInfo]`、`MaxIpConnection`、`MaxPacketPerSecond`、`UseControlIP` 等键面字面量，而这两个全局的 RVA 超出 `.data` 的 raw 范围（文件内为零填充）⇒ **加载即 0，除非 VM 段写入**。实机 ini 为 `MaxIpConnection=20 / MaxPacketPerSecond=15 / UseControlIP=1`。**映射（强推定，未证）**：`BA80=MaxIpConnection(20)`、`BA78=MaxPacketPerSecond(15)`、`BA7C=UseControlIP`；赋值链应在 `.themida`(VM) 内（来源：cs-admission 独立取证）。
4. ~~`sub_1400013F0` 名单来源未展开~~ → **已由 cs-admission 回灌解答**：它是 AntiDDos IP 状态表 `qword_14062BBE8`（节点 0x88 B）的**查+首见自插**，仅 `enabledType(+128)==4` 才拒；`state∈{1,2,3}` 放行且**永不自动封**；`state==0` 时 `ConetCnt>=5` 或 `strike>=5` 自动置 4（阈值不可配）。本报告已据此订正 §2.4.1；细节见 `_功能面对照/connect/CS-准入门取证.md`。
5. **重载失败日志的落点**：`sub_140011810` 的伪码被 CRT 内联打散（`positive sp value` 警告），只能确认它收到 `"[%s] Could not open file"` 之类的串，**无法确认输出去向**（是否同时弹 MessageBox / 退出进程）。
6. **首帧 `C1 04 00 01` 的协议含义**：字面字节与「accept 后立即发送」已钉死，且**在 `sub_14000DC40`（IP 计数 +1）之后**（cs-admission 佐证）；但"是否表示『连接已建立，请上报身份』"仍属推测。
7. **槽 `+96`** 字段：ctor 清零后全库未见读写，用途不明（可能是对齐填充或预留）。
8. **`sub_140002CF0` 里 `dword_14062BAF8`（`(x+1)%10000`）** 与槽分配无关（它只在选槽之后自增），其用途未证——不排除是另一处「轮转计数」的残留。
9. **MemScript 对数字 token 调 `GetTokenString` 时的返回文本**：`sub_14000F280` 只是 `return a1 + 284`（token 文本缓冲），未验证数字 token 是否也把原文写入该缓冲；因此「第 6 列写成裸数字 `1` 时 show 必为 0」属推断。

---

## 六、修订记录

- **v3（本文）**：再回灌 cs-admission 的嵌套判据 —— §2.4.1 把自动封禁从「`ConetCnt>=5` 或 `strike>=5`」改为**带 `state` 前置的四行嵌套伪码**（`state∈{1,2,3}` 永不自动封；`state==4` 是唯一拒口），避免实现时误封已放行 IP。
- **v2**：回灌 cs-admission 的独立取证 —— 订正 §2.4.1 中 `sub_1400013F0` 的语义（AntiDDos 表首见自插、仅 `enabledType==4` 才拒，非"黑名单查询"）、补充 `dword_14062BA7C==0` 是**放行**的方向说明、补齐 §5 第 3/4/6 条的证据来源、把 §3.1 的 accept 落地顺序细化为「计数 +1 早于问候帧」。
- v1：初版（7 条结论 + 4 处对既有主文档的订正）。


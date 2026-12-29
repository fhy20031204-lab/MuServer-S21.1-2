# CS-AntiDDos 取证（S21 原版 ConnectServer）

> ★ **2026-11-04 迁移注记**:本件由 _功能面对照/connect/ 迁入 S21-ConnectServer/docs/。文中旧相对路径(_功能面对照/connect/...、connect/CS-*.md、_函数对照表/connect/...)按新布局读:取证↔缺口台账↔多季对照同在 docs/ 下;探针件在 docs/缺口台账/探针存档/;`_probe_cs` 已迁 docs/缺口台账/探针存档/_probe_cs。

> **取证对象**：`ida_pseudo/ConnectServer_pseudo/shard_000..009.json`（4643 个函数，覆盖 `.text` 全段 `0x140001000`–`0x140018228`）
> **方法**：全语料正则枚举字符串字面量（96 条去重）+ 全局变量交叉引用（`14062Bxxx` 全表）+ 调用图回溯。**未打开 IDA 数据库，未反汇编指令级**，全部结论来自伪码文本。
> **约束**：未引用 `S21/ServerSource/src`；未修改任何代码。
> **重要前提**：原版 CS 的 AntiDDos 是**双层表**（IP 封禁表 + IP 并发计数表），两层都以 IP 串为 key，**互不同源**。下文所有偏移均以 `unk_14062BC00`（连接槽数组基址）或 map 节点基址为准。

---

## 一、结论摘要（7 条逐条）

### 1. `[AntiDDos]` 前缀字符串只有 **2 条**，不存在更多

全语料 4643 函数、96 条去重字符串，带 `AntiDDos` 前缀的仅：

| # | 字符串原文 | 所属函数 |
|---|---|---|
| 1 | `"[AntiDDos][SetHWIDInfo] HardwareId:%s - Ip:%s"` | `0x140001cb0` |
| 2 | `"[AntiDDos][BannedManualIP][Type:%d][ip:%s][file:%s][line:%d]"` | `0x140001920` |

**没有** `[AntiDDos][AutoBan]`、`[AntiDDos][Config]`、`[AntiDDos][MaxIp...]` 之类的兄弟串。原版的 AntiDDos 全部行为都收敛进这 2 个函数（+1 个 GUI 打印串），没有独立的"AntiDDos 模块"。

### 2. `dword_14062B990` 是**纯日志开关**，不是功能开关；全语料无写点

- 全语料仅 2 处引用，且**两处都是读**，形态一模一样：`if ( dword_14062B990 == 1 ) sub_1400118A0(1, "[AntiDDos]...")`（`0x140001920`、`0x140001cb0`）。
- 它 **==1 / !=1 只决定那两行日志打不打**，不参与任何放行/拒绝判定。
- **无 ini 加载点**：全语料无 `GetPrivateProfile*`/`WritePrivateProfile*`，无 `.ini`/`.cfg` 字面量；唯一的文件**读** API 调用点（`0x14000ed70` 的 `CreateFileA(...,GENERIC_READ,...)`）只有一个调用者 `0x140016000`，实参是 `"ServerList.dat"`。
- **默认值未证**：`dump/` 下的 exe 是 Themida 壳/内存转储，`0x14062B990` 落在 `VirtualSize ≫ RawSize` 的段里，文件里没有该页；无法从静态文件读到初值。
- 同族的 `dword_14062B998`（`[SocketManager][Disconnect]` 日志开关，`0x140010900`）、`dword_14062B994`（JoinServer 回 0xF4/6 时是否执行"放行 IP"，`0x140004b90`）也是**只读无写**的编译期常量。

### 3. 手动 IP 封禁表：**有"存"没有"取"** —— 无加载函数、无文件名

这是本次取证最反直觉的一条，证据链完整：

- **无读入口**：全语料唯一带 `GENERIC_READ` 的 `CreateFileA` 在 `0x14000ed70`（MemScript 文本解析器），唯一调用者是 `0x140016000`，文件名 `"ServerList.dat"`。全语料**没有**第二个文件读取点。
- **"Manual" 是误名**：`0x140001920` 的 4 个调用点全部是**运行期检测触发**，没有一个是"启动时扫表"：
  | 调用点 | 触发原因 | Type |
  |---|---|---|
  | `0x1400047c0` (0xF3/0xFF 分支) | HWID 正则不匹配 | **4** |
  | `0x140010280` (`0x12D`) | 首包长度 < 3 | **4** |
  | `0x140010280` (`0x14D`) | 包头既非 0xC1 也非 0xC2 | **4** |
  | `0x140010280` (`0x161`) | 非法 head/subhead 组合 | **3** |
  | `0x140010280` (`0x170`) | **包速率超限** | **3** |
- **有"存"**：GUI 按钮 1006（`DialogFunc` `0x1400043a0`）遍历封禁表，对 `enabledType ∈ {3,4}` 的条目写 `"*%s"`（星号 + IP）到日志 sink#1：`sub_14000EA60(&off_140123140, 1, "*%s", node+64)`。落点由 `sub_14000EA60` 拼成 `".\\%s\\%04d-%02d-%02d.txt"`（即 `.\<某目录>\YYYY-MM-DD.txt`，**目录名不是字符串字面量，未证**）。
- **结论**：原版**重启即清空封禁表**；`*IP` 行只是一份人工可读的导出日志，不能回灌。原版没有 `BannedIP.txt`/`IPList.dat` 之类的加载面。

### 4. `enabledType` 取值集合 = **{0,1,2,3,4}**，其中**只有 4 会被拒连**

| 值 | 谁写入 | 语义 | 对后续连接的实际效果 |
|---|---|---|---|
| `0` | 建节点时（`0x1400013f0` 全零初始化） | 正常 / 未登记 HWID | 走全部风控（连击计数、速率、协议） |
| `1` | `0x140001cb0`（`SetHWIDInfo`，HWID 校验通过后） | HWID 已登记 | **跳过**"累计连接数"风控（`type!=0` 短路） |
| `2` | `0x140001b10`（GUI「Allow IP」按钮 1004；或 `0x140004b90` 在 `dword_14062B994==1` 时被 JoinServer 回包触发） | 手工放行 | 同上，且**永久**跳过风控 |
| `3` | `0x140001920` a4=3（非法 head/subhead、**包速率超限**） | 封禁·弱 | **放行**（`0x1400013f0` 只在 `type==4` 时拒绝 → 3 等于只记不挡） |
| `4` | `0x140001920` a4=4（协议长度错、包头错、HWID 正则失败）、`0x1400013f0` 自动升级 | 封禁·强 | **拒绝**（`fnCondition` 里 `if (type==4) return 1`） |

- **3 与 4 不对称是原版真实行为**，不是伪码失真：`0x1400013f0` 的第一条分支就是 `n4 = *(node+128); if (n4 == 4) → reject`，没有任何 `== 3` 的判断。类型 3 只保证"当前这条连接被 `sub_140010900` 立刻 `closesocket`"，下一轮重连畅通无阻。
- **白名单可被覆盖**：`0x140001920` 无条件 `*(node+128) = a4`。一个已被手工放行（2）的 IP，只要发一个非法包就降级为 3/4。
- **`0x1400043a0` 里没有 `switch(enabledType)`**：DialogFunc 对该字段只有两处用法——原样 `%d` 打印，以及保存时的筛选 `(type - 3) <= 1`（即 `type∈{3,4}`）。**不存在按类型改变 GUI 行为的分支**。

### 5. `ConetCnt` 是**每 IP 累计连接次数**（map 节点 `+80`，`WORD`），不是槽字段

三张表要分清，这是最容易写错的地方：

| 结构 | 地址 | 节点/元素布局 | 语义 |
|---|---|---|---|
| **封禁表** `std::map<string, ...>` | `qword_14062BBE8`（哨兵节点，`0x140001000` 建，节点 0x88=136 B） | `+32` key(IP) `\| +64` ip[16] `\| +80` **ConetCnt(WORD)** `\| +88` HWID(std::string) `\| +120` Tick(DWORD) `\| +124` Strike(DWORD) `\| +128` enabledType(int) | 每 IP 一条，**永不删除**、**永不衰减** |
| **并发计数表** `std::map<string, ...>` | `::Block`（IDA 静态名，节点 0x58=88 B） | `+32` key(IP) `\| +64` ip[16] `\| +80` **当前并发数(WORD)** | accept 时 `++`（`0x14000dc40`），断线时 `--`，归零即删节点（`0x14000df50`） |
| **连接槽数组** | `unk_14062BC00`，`sub_140016E80(&unk_14062BC00, 112, 10000, ...)`（`0x140001050`）→ **元素 112 B × 10000 槽** | `+16` ip[16] `\| +32` HWID(std::string) `\| +64` SOCKET `\| +88` tick `\| +92` 收包 tick `\| +100` 窗口内包数 `\| +104` 窗口起始 tick `\| +12` 已连接标志 | 会话态 |

- **`+100`/`+104` 是"每连接 1 秒定窗包计数"，不是 (IP,HWID) 计数**（`0x140010280`）：

```c
if ( GetTickCount() - *(DWORD*)(slot + 104) > 0x3E8 ) {   // 1000 ms 定窗
    *(DWORD*)(slot + 100) = 0;
    *(DWORD*)(slot + 104) = GetTickCount();
}
if ( ++*(DWORD*)(slot + 100) >= (unsigned __int16)word_14062BA78 ) {
    sub_140001920(..., 3, "CSocketManager::DataRecv", 0x170);   // → 封 + 立刻断
}
```
- **"计数上限"来自哪里**：`ConetCnt` 的上限是**硬编码常量 5**（`0x1400013f0` 两处 `< 5`）；包速率上限是 `word_14062BA78`（只读、无写点、值未证）；并发上限是 `dword_14062BA80`。**没有任何配置键名可证。**
- **HWID 登记与 JoinServer 的 `AllowConnectionManager` 是两套东西**：CS 侧 HWID 只写进上面那张 IP 表的 `+88`，字段只被 `DialogFunc` 打印、只被 `0x140001cb0` 的守卫 `!*(node+104)`（=HWID 串长为 0）读一次；CS 侧没有任何"把 HWID 上报给 JoinServer / 从 JoinServer 取白名单"的调用（全语料无跨进程句柄、无相关文件）。

### 6. 有"每 IP 连接数上限"，实现在 **accept 条件回调** `fnCondition`（`0x140010c20`）

```c
BOOL fnCondition(...) {
    if ( !dword_14062BA7C ) return 0;                    // 0 = CF_ACCEPT，等于总开关关闭
    ip = inet_ntoa(lpCallerId->buf[1]);
    if ( sub_1400013F0(ip) == 1 ) return 1;              // 封禁表判死 → CF_REJECT
    node = Block.find(ip);                               // 并发计数表
    if ( node == end ) v14 = (dword_14062BA80 != 0);
    else               v14 = (*(WORD*)(node+80) < dword_14062BA80);
    return !v14;                                         // 1 = CF_REJECT
}
```

- 三个开关：`dword_14062BA7C`（**这门的总开关**，0=全部直通）、`dword_14062BA80`（**每 IP 并发上限**）、`word_14062BA78`（每连接包速率上限）。三者均**只读无写、值未证**。
- ⚠️ **`dword_14062BA80 == 0` 时行为是反的**：`node==end`（新 IP）→ `v14 = (max != 0) = false` → `return true` = **拒绝**。即上限填 0 不是"不限制"，而是"新 IP 一律拒、老 IP 也全拒"（老 IP 分支 `count < 0` 恒假）。这是原版代码的真实形状，落地时必须避开。
- 另有**总槽位上限 10000**（`0x140001050` 的 `sub_140016E80(..., 112, 10000, ...)`），槽满时的"偷槽"逻辑在 `0x140010dd0`（不属于本报告范围，仅记录）。
- **结论**：`MaxIpConnection` 类机制**存在**，但名字未证——变量叫 `dword_14062BA80`，上下文里**没有任何字符串**给出它的配置键名。

### 7. 手工（2）与自动（3/4）**同表不同值**；自动封禁是"**累计连接次数**"触发，**没有时间窗**

`0x1400013f0` 完整判定链（`a2` = 被 move 走的 IP 串）：

```c
node = find(map, ip);
if ( !found ) {                       // 首次见该 IP：建节点
    node->ip        = strcpy_s(dst16, 16, ip);   // 截断到 15 字符
    node->ConetCnt  = 1;                          // WORD +80
    node->Tick      = GetTickCount();             // +120
    node->Strike    = 0;                          // +124
    node->HWID      = "";                         // +88
    node->type      = 0;                          // +128
    return 0;                                     // 放行
}
if ( node->type == 4 ) return 1;                  // ① 硬封：拒
if ( node->ConetCnt < 5 || node->type != 0 ) {
    if ( node->type != 0 || (++node->Strike, node->Strike < 5) ) {
        node->ConetCnt++;                         // ② 放行并累加
        node->Tick = GetTickCount();
        return 0;
    }
}                                                 // ③ 落到下面 = 自动封
node->type = 4;                                   // 升级为硬封
return 1;                                         // 拒
```

- **两条自动封禁触发条件**（都只在 `type==0`，即"从未登记过 HWID"的 IP 上生效）：
  1. **累计连接数 ≥ 5**（第 6 次连接，`ConetCnt` 判 `>=5` 直接封，且**不**再加 Strike）；
  2. **`Strike(+124) >= 5`**（`ConetCnt<5` 时也走这条路，二者其实同步累加，先到先封）。
- **不是"短时间内多次断线"**：`+124` 只有 `建节点=0` 和 `++` 两个写点，**没有任何复位/时间窗/衰减**代码（已按 `+ 124)` 全语料检索确认）。`+120` 的 Tick 只用于 GUI 显示"距上次连接多久"。
- **"断线"不参与判定**：全语料的断线入口 `sub_140010900` 只写槽字段并 `--` 并发计数表，**不碰封禁表**。
- 一旦 `type` 升到 1（HWID 校验通过）或 2（手工放行），`ConetCnt` 仍会无限累加但**不再触发封禁** —— 这就是网吧/NAT 场景能跑通的原因。
- **手工封禁（拒绝）在原版里根本不存在**：GUI 只有「Allow IP」(1004)、「Refresh」(1005)、「Save IPS」(1006)，**没有 Ban 按钮**。所谓 Manual 只有"手工放行"。

---

## 二、字符串台账

### A. `[AntiDDos]` 前缀（穷举，仅 2 条）

| 字符串原文 | 所属地址 | 用途 |
|---|---|---|
| `[AntiDDos][SetHWIDInfo] HardwareId:%s - Ip:%s` | `0x140001cb0` | HWID 首次登记成功；`dword_14062B990==1` 才打 |
| `[AntiDDos][BannedManualIP][Type:%d][ip:%s][file:%s][line:%d]` | `0x140001920` | 封禁生效（含触发点 file:line）；`dword_14062B990==1` 才打 |

### B. 同面但无前缀（8 条）

| 字符串原文 | 所属地址 | 用途 |
|---|---|---|
| `IPAddr:%s \| HWID:%s \| ConetCnt:%d \| enabledType:%d \| Tick:%d` | `0x1400043a0` | GUI 列表框逐行打印（**原版拼写就是 `ConetCnt`**） |
| `*%s` | `0x1400043a0` | 导出封禁行：星号前缀 + IP |
| `Save IPS sucefully` / `Allow IP sucefully` / `Confirm` | `0x1400043a0` | 三个 MessageBox（原版拼写 `sucefully`） |
| `Could not create the combo box` / `Failed Control Creation` | `0x1400043a0` | 控件创建失败 |
| `^[0-9A-F]{8}(-[0-9A-F]{8}){7}$` | `0x140004e80` | **HWID 格式正则**：8 组 × 8 位**大写**十六进制，`-` 分隔，全长 71 |
| `[SocketManager] invalid packet (Index: %d, Header: %x,subhead: %x)` | `0x140010280` | 非法 head/subhead → 封 Type 3 |
| `[SocketManager] [1] Protocol size error (...) [ipaddrs:%s][HWID:%s]` / `[2] ...` | `0x140010280` | 首包长度 <3 / >0x800 → 封 Type 4 |
| `[SocketManager][Disconnect] (%s,%d)` | `0x140010900` | 断线日志（受 `dword_14062B998` 控） |

### C. 封禁触发点的 `__FILE__` 常量（`%s` 实参，共 5 个）

| `__FILE__` 实参 | `__LINE__` | 触发点 |
|---|---|---|
| `"CSocketManager::DataRecv"` | `0x12D` (301) | 缓冲区剩余 < 3 |
| `"CSocketManager::DataRecv"` | `0x14D` (333) | 包头非 C1/C2 |
| `"CSocketManager::DataRecv"` | `0x161` (353) | 非法 head/subhead |
| `"CSocketManager::DataRecv"` | `0x170` (368) | **包速率超限** |
| `"CGHardwareIdRecv"` | `0x162` (354) | HWID 正则校验失败 |
| `"ConnectServerTimeoutProc"` | `84` | 300 s 空闲踢线（**不封**，仅断线） |
| `"CSocketManager::ServerAcceptThread"` | `715` | `WSARecv` 失败（**不封**，仅断线） |

---

## 三、伪码证据

### 3.1 封禁写入 + 立刻断线（`0x140001920`，尾部）

```c
if ( v12 != v10 ) {                       // 找到节点
    *(_DWORD *)(v12 + 128) = a4;          // ← 无条件覆盖 enabledType（白名单也会被降级）
    sub_140010900(&off_140125100, a2, v6, a6);   // ← 当场 closesocket + 清槽
    if ( dword_14062B990 == 1 )
        sub_1400118A0(1, "[AntiDDos][BannedManualIP][Type:%d][ip:%s][file:%s][line:%d]", a4, a3, v6, a6);
}
```
`sub_140010900` 尾部（断线不碰封禁表）：
```c
closesocket(s);
*(DWORD*)(slot+8) = -1; *(DWORD*)(slot+12) = 0;
*(OWORD*)(slot+16) = 0;
*(QWORD*)(slot+64) = -1;
*(DWORD*)(slot+88) = GetTickCount();
*(QWORD*)(slot+92) = 0;                   // +92 收包 tick、+96 一并清 0
*(DWORD*)(slot+100) = 0;                  // 速率计数清 0
*(DWORD*)(slot+104) = GetTickCount();     // 窗口重置
sub_1400021F0(&byte_14062BC10[slot+16], "none", 4);   // HWID ← "none"
sub_14000DF50(ip);                        // 并发计数表 --（归零删节点）
```

### 3.2 HWID 登记守卫（`0x140001cb0` 头部关键行）

```c
if ( v8 != v6                                   // 节点存在
  && !*(_DWORD *)(v8 + 128)                     // enabledType == 0
  && !*(_QWORD *)(v8 + 104) )                   // HWID 串长 == 0
{
    /* 槽 +32 与节点 +88 都写 HWID；节点 +128 = 1 */
    *(_DWORD *)(v8 + 128) = 1;
    /* 组 0xF3(240) 包回给客户端：n24001 = 24001, n80 = 80（93 字节） */
    sub_1400032F0(&off_1400230E0, &n24001, 93);
}
```
→ **`type==0` 且 HWID 为空**才登记，**每 IP 只登记第一个 HWID**。同 IP 第二台机器不会覆盖。

### 3.3 0xF3/0xFF 首包（`0x1400047c0` case 1）

```c
LOWORD(k3) = 0x48FD; BYTE2(k3) = 0xFF;          // XOR key = FD 48 FF（3 字节轮转）
for (i = 0; i < 74; ++i) Str[i] = pkt[4+i] ^ key[i % 3];
sub_140004E80(&re, ..., ...);                    // std::regex 编译 ^[0-9A-F]{8}(-[0-9A-F]{8}){7}$
if ( regex_match(Str, &re, 16) ) sub_140001CB0(idx, Str);           // 登记
else sub_140001920(idx, ip, 4, "CGHardwareIdRecv", 0x162);          // 封 Type 4
```

### 3.4 `enabledType` 的 GUI 用法（`0x1400043a0`，两处同形）

```c
wsprintfA(lParam, "IPAddr:%s | HWID:%s | ConetCnt:%d | enabledType:%d | Tick:%d",
          (char*)node + 64,                       // IP
          hwid.c_str(),                           // +88
          *((WORD*)node + 40),                    // +80  ConetCnt
          *((DWORD*)node + 32),                   // +128 enabledType
          GetTickCount() - *((DWORD*)node + 30)); // +120
SendMessageA(hWnd_list, LB_ADDSTRING, 0, lParam);
SendMessageA(hWnd_list, LB_SETITEMDATA, wParam, (LPARAM)(node + 8));
/* 保存分支： */
if ( (unsigned)(*((DWORD*)node + 32) - 3) <= 1 )   // type ∈ {3,4}
    sub_14000EA60(&off_140123140, 1, "*%s", (char*)node + 64);
```

### 3.5 表初始化 / 尺寸

```c
qword_14062BBE8 = sub_140016E18(0x88);   // 封禁表哨兵，节点 136 B（0x140001000）
sub_140016E80(&unk_14062BC00, 112, 10000, sub_140002BB0, sub_140002C80);  // 槽 112B×10000
```
`sub_140002050`（map 插入）逐字段印证节点布局：`+32` key / `+64` 16B ip / `+80` WORD / `+88` string / `+120,+124,+128` 三个 DWORD。

---

## 四、可落代码的最小可用面

### 4.1 **不需要知道 `enabledType` 也能做**的部分

下面的 3 件事只依赖"封禁表"这一个概念，**完全不依赖 type 的取值集合**，可以先落地：

1. **IP 封禁表（可持久化）**
   - `ConcurrentDictionary<string, IpBanRecord>`，记录 `{ IP, FirstSeenTick, LastSeenTick, ConnCount, Strike, Reason, BannedAt }`
   - 落盘：**原版无加载面，必须自行设计**。建议 `IPBanList.txt`，每行 `IP` 或 `IP<TAB>Reason`（原版导出格式是 `*IP`，可兼容读：**行首 `*` 视作注释掉的历史记录**，避免把导出日志误当封禁表回灌）。
   - **命名建议（原版键名未证）**：`[AntiDDoS] BanFile=IPBanList.txt`、`Enable=1`
2. **命中拒连**
   - 位置与语义照原版：**accept 阶段**（WSAAccept 条件回调等价物）判一次 `Banned` → 直接拒绝，**不发任何包**；命中时不建立会话、不占槽。
   - 顺手补上原版的不对称：**封禁表命中一律拒**（不要复刻"只有 type==4 才拒"的漏洞）。
3. **可观测计数日志**
   - 每连接 3 个计数器（原版同形）：`ConnCount`（该 IP 累计连接数）、`InWindowPacketCount` + `WindowStartTick`（1 s 定窗包数）、`LastRecvTick`。
   - 日志格式直接沿用原版，便于比对：
     `IPAddr:%s | HWID:%s | ConetCnt:%d | enabledType:%d | Tick:%d`
   - 阈值常量照抄原版：**定窗 1000 ms**、**累计连接数 5**、槽位 **10000**。

### 4.2 建议的 ini 键名（全部标注来源）

| 建议键名 | 原版对应 | 来源 |
|---|---|---|
| `[AntiDDoS] Enable` | `dword_14062BA7C` | **变量名未证**（只读无写），键名为**命名建议** |
| `[AntiDDoS] LogEnable` | `dword_14062B990` | 同上（原版仅控制 2 行日志） |
| `[AntiDDoS] MaxConnPerIP` | `dword_14062BA80` | 同上；**注意 0 的语义反向，落地时 0 必须当"不限"处理** |
| `[AntiDDoS] PacketPerSecond` | `word_14062BA78` | 同上 |
| `[AntiDDoS] MaxConnectCount` | 硬编码 `5` | 常量，可直接配置化 |
| `[AntiDDoS] BanFile` | 无 | **纯新增**，原版无此概念 |

### 4.3 明确**不要**照抄的三处

1. `type==3` 只记不挡（封了等于没封）。
2. `MaxIpConnection==0` → 全拒（反向语义）。
3. 封禁表永不淘汰 + 无持久化（重启清零、跑久了 map 无限增长）。

---

## 五、仍未证清单

| # | 未证项 | 已排除的可能 |
|---|---|---|
| 1 | `dword_14062B990` / `dword_14062B994` / `dword_14062B998` / `word_14062BA78` / `dword_14062BA7C` / `dword_14062BA80` 的**初值** | 非 ini：全语料无 `GetPrivateProfile*`；非 .data 静态可读：dump 的 exe 该页未落盘（`VirtualSize≫RawSize`） |
| 2 | 上述参数的**配置来源**（编译期硬编码 or 外部注入） | 全 `.text`（`0x140001000`–`0x140018228`）已穷举，**无写点**；结论只能到"在本 exe 内不可配置" |
| 3 | 封禁导出文件所在的**目录名** | `".\\%s\\%04d-%02d-%02d.txt"` 的 `%s` 实参由 `sub_14000E910(Source)` 传入，**该函数全体 4643 函数中无调用者**（初始化路径不在 `.text` 或已内联） |
| 4 | GUI 列表里 `HWID` 为空时显示什么 | 未追 `std::string` 空串的显示路径；不影响逻辑 |
| 5 | 槽字段 `+0..+15` 与 `+72..+87` 的完整语义 | 仅见 `+8`（`<=9999` 判据）、`+12`（连接标志）、`+64`（SOCKET）、`+72/+80`（`sub_140010dd0` 偷槽判据）被引用；其余未追 |
| 6 | `0x140004b90`（0xF4/6 回包）的 100 字节加密载荷字段含义 | 只确认它在 `dword_14062B994==1` 时调 `0x140001b10` 放行 IP；载荷 XOR 还原后的结构未展开 |
| 7 | `ConetCnt` 是否会在某处被清 0 | 全语料只有 `建节点=1` 与 `++` 两个写点，**未见清零**；但若某条未覆盖路径（如 GUI 删除节点）存在，则此处结论需修订 |

---

## 六、一句话给落地侧

> 原版 CS 的 AntiDDos 没有配置面、没有持久化，唯一的"策略"是三条硬编码常量（1 s / 5 次 / 10000 槽）加一张永不淘汰的 IP 表；真正有用的只有两件事——**accept 期拒连** 和 **每 IP 计数可观测**。落地时照抄这两件，其余（type 语义、0 值语义）必须改。

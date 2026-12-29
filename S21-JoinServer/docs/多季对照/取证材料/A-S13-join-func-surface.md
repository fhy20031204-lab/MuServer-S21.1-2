# A-S13 JoinServer 功能面全集（MuEmu S13 / C++ 原版）

语料唯一来源：`E:/IGCN S21/emulador-muemu-s13/source-files/JoinServer/JoinServer/`
行号均为该目录下文件的行号。所有断言都带 `file:line`；无调用点/无运行时路径的标 `未接线`。
包长为按 MSVC 默认对齐（#pragma pack 未改）计算出的 `sizeof` 值；出站包的实际长度就是 `pMsg.header.size`（全部由 `set(head,sizeof(pMsg))` 写入，是源码事实），入站包长由 GS 侧写入，JS 侧从不校验。

---

## ① head 全表

### 一个必须先说的结构事实
`JoinServerProtocol.h` 里**没有任何 `#define` 的 head 常量**。全文件只有：
- 9 个字节序宏（`SET_NUMBER*` 6 个 + `MAKE_NUMBER*` 3 个，`JoinServerProtocol.h:3-12`）；
- 4 个帧头结构 `PBMSG_HEAD`(`:18-37`) / `PSBMSG_HEAD`(`:39-61`) / `PWMSG_HEAD`(`:63-84`) / `PSWMSG_HEAD`(`:86-110`)；
- 17 个业务包结构，head 只以注释形式出现（`// C1:00` 等，`:118,127,136,144,157,170,177,184,193,200,210,217,230,238,256,273,282`）；
- 14 个函数声明（`:291-304`）。

head 的真值在 `JoinServerProtocol.cpp:15-50` 的 switch 字面量里。实际只用 `PBMSG_HEAD`（C1），其余三种帧头结构全部 `未接线`。

| head | 入站处理函数 | 请求（recv） | 响应（send） | 结果分支 |
|---|---|---|---|---|
| 0x00 | `GJServerInfoRecv` cpp:53 | 58B：header+type+ServerPort+ServerName[50]+ServerCode | C1:00 8B：result=1, ItemCount=0 | 无失败分支；先回包(cpp:63)后 `SetServerInfo`(cpp:65) |
| 0x01 | `GJConnectAccountRecv` cpp:95 | 54B：header+index+account[11]+password[21]+IpAddress[16] | C1:01 70B：index+account+password+PersonalCode[8]+result+BlockCode+AccountLevel+AccountExpireDate[20] | 0=密码错(:147) 1=成功 2=语法非法(:109)/查无账号(:136) 3=已在线(:184) 4=超容量(:126) |
| 0x02 | `GJDisconnectAccountRecv` cpp:247 | 32B：header+index+account[11]+IpAddress[16] | C1:02 18B：index+account+result | 1=成功 0=四道校验任一失败(:258/265/272/279) |
| 0x03 | `GJMapServerMoveRecv` cpp:295 | 36B：header+index+account+name+GameServerCode+NextServerCode+map+x+y | C1:03 52B：上述 + result + 4×AuthCode | 0=账号不存在/UserIndex 不符/ServerCode 不符/已在换服/目标服不存在/目标服满(:313-351)；成功=1 |
| 0x04 | `GJMapServerMoveAuthRecv` cpp:390 | 48B：header+index+account+name+LastServerCode+AuthCode1..4 | C1:04 66B：PersonalCode+result+BlockCode+LastServerCode+map+x+y+AccountLevel+AccountExpireDate | 4=账号不存在/未在换服/AuthCode 不符(:408/415/422)；2=SQL 失败(:430/452)；成功=1 |
| 0x05 | `GJAccountLevelRecv` cpp:482 | 16B：header+index+account | C1:05 38B：index+account+AccountLevel+AccountExpireDate | 账号不在表 → 不发包(:486)；SQL 失败 → 不发包(:502) |
| 0x10 | `GJMapServerMoveCancelRecv` cpp:515 | 16B：header+index+account | 无响应 | 账号不在表 → 静默返回(:519) |
| 0x11 | `GJAccountLevelSaveRecv` cpp:539 | 24B：header+index+account+AccountLevel+AccountExpireTime | 无响应 | 无任何校验，直接 `WZ_SetAccountLevel`(:541) |
| 0x12 | `GJConfirmAccountRecv` cpp:68 | 复用 0x01 的 54B 结构体强转(:42) | 无响应 | 账号已存在则整段跳过(:72) |
| 0x20 | `GJServerUserInfoRecv` cpp:546 | 8B：header+CurUserCount+MaxUserCount | 无响应 | 无 |
| 0x30 | `GJExternalDisconnectAccountRecv` cpp:553 | 14B：header+account[11] | 向该账号所属服转发 C1:02(result=0) | 账号不在表 → 静默丢弃(:557) |

出站专用 2 个：
- `JGExternalDisconnectAccountSend` C1:02 18B（`cpp:565-585`）——被 0x30 处理、超时清道夫、未接线的 `GetAccountsToDisconnect` 三处调用；
- `JGAccountAlreadyConnectedSend` C1:30 16B（`cpp:587-605`）——只在 0x01 result=3 分支触发(:186)。

出站包结构里两个"只占位不填值"的字段（重写时容易误以为有数据）：
- `SDHP_CONNECT_ACCOUNT_SEND.password[21]`：`GJConnectAccountRecv` 只填 header/index/account/result，**password 从未赋值**（`cpp:99-105`），但每次都随 70B 回包发出，即泄漏 21 字节未初始化栈内容。
- `SDHP_SERVER_INFO_SEND.ItemCount`：恒 0（`cpp:61`），全项目无第二处写入。

UDP 侧另有 1 个出站包：`SDHP_JOIN_SERVER_LIVE_SEND` C1:02 size=8（`Util.h:7-11`，`Util.cpp:65-71`）。

### 帧解析边界（决定了"能被喂什么"）
`SocketManager.cpp:245-321`：只认首字节 0xC1（长度取 `buff[c+1]`，head 取 `buff[c+2]`）和 0xC2（长度 `MAKEWORD(buff[c+2],buff[c+1])`，head 取 `buff[c+3]`）。遇到 0xC3/0xC4 直接算协议错误并断链(:271-275)。`size<3 || size>8192` 也断链(:277)。因此 S13 JS 事实上**只接受 C1/C2**。

---

## ② SQL 全表

### 先纠正一个前提
`QueryManager.cpp` 全文 1-293 行**不含任何 SQL 文本、不含任何存储过程名**。它只有 ODBC 执行机制：`Connect`(:27)、`Disconnect`(:55)、`Diagnostic`(:76)、`ExecQuery`(:95，vsprintf 到 4096B 缓冲后 `SQLExecDirect`)、`Close`(:135)、`Fetch`(:141)、`FindIndex`(:146)、`GetAs*`(:159-232)、`Convert*To*`(:248-293)。列上限 100(`QueryManager.h:7`)，单列取值 8192B(`QueryManager.h:41`)。

SQL 实际全部散落在 `JoinServerProtocol.cpp` 与 `AccountManager.cpp`：

| # | SQL / 存储过程 | 位置 | 驱动 head | 读列 |
|---|---|---|---|---|
| 1 | `SELECT memb__pwd FROM MEMB_INFO WHERE memb___id='%s'` | `JoinServerProtocol.cpp:133` | 0x01（MD5Encryption=0） | `memb__pwd` → char[21] |
| 2 | 同上（二进制读） | `JoinServerProtocol.cpp:157` | 0x01（MD5Encryption=1） | `memb__pwd` → `GetAsBinary` |
| 3 | `SELECT sno__numb,bloc_code FROM MEMB_INFO WHERE memb___id='%s'` | `JoinServerProtocol.cpp:190` | 0x01 | `sno__numb`→PersonalCode[8]、`bloc_code`→BlockCode |
| 4 | 同上 | `JoinServerProtocol.cpp:427` | 0x04 | 同上 |
| 5 | `EXEC WZ_GetAccountLevel '%s'` | `JoinServerProtocol.cpp:204` | 0x01 | `AccountLevel`、`AccountExpireDate` |
| 6 | 同上 | `JoinServerProtocol.cpp:449` | 0x04 | 同上 |
| 7 | 同上 | `JoinServerProtocol.cpp:499` | 0x05 | 同上 |
| 8 | `EXEC WZ_CONNECT_MEMB '%s','%s','%s'` | `JoinServerProtocol.cpp:218` | 0x01 成功后 | 参数 = account, `gServerManager[index].m_ServerName`, IpAddress |
| 9 | `EXEC WZ_DISCONNECT_MEMB '%s'` | `JoinServerProtocol.cpp:284` | 0x02 | — |
| 10 | 同上 | `AccountManager.cpp:34` | 30s 换服超时清道夫 | — |
| 11 | 同上 | `AccountManager.cpp:60` | GS 掉线清服（`ClearServerAccountInfo`） | — |
| 12 | `EXEC WZ_SetAccountLevel '%s','%d','%d'` | `JoinServerProtocol.cpp:541` | 0x11 | 参数 = account, AccountLevel, AccountExpireTime |
| 13 | `SELECT TOP 10 memb___id FROM MEMB_STAT WHERE Disconnect = 1` | `AccountManager.cpp:150` | 无（调用点被注释 `JoinServer.cpp:205`） | `memb___id` → 未接线 |

要点：
- 只有 4 个存储过程：`WZ_GetAccountLevel` / `WZ_CONNECT_MEMB` / `WZ_DISCONNECT_MEMB` / `WZ_SetAccountLevel`。
- 全部 SQL 都是 `vsprintf_s` 拼接字符串（`QueryManager.cpp:97-102`），唯一防注入手段是 0x01 入口的 `CheckTextSyntax`（`Util.cpp:74-104`）。0x11 完全不经过该门 → `EXEC WZ_SetAccountLevel` 的 account 参数可被注入（`JoinServerProtocol.cpp:541` 直取 `lpMsg->account`）。
- `WZ_CONNECT_MEMB` 第二参数传的是**服名**不是 ServerCode（`JoinServerProtocol.cpp:218`），第三参数是 GS 转发的客户端 IP，非 socket 对端 IP → 可被 GS 伪造。
- 全局单连接、单 STMT、无连接池；只有 `Diagnostic` 里对 `08S01` 自愈重连（`QueryManager.cpp:89-92`）。

---

## ③ 会话 / 账号状态机

记录结构 `ACCOUNT_INFO`（`AccountManager.h:11-28`，15 字段），容器 `std::map<std::string,ACCOUNT_INFO>` + `CCriticalSection`（`AccountManager.h:44-45`），键在 `CaseSensitive==0` 时 tolower 归一（`AccountManager.cpp:76,97,119`；`Util.cpp:106-116`）。

生命周期（谁建、谁改、谁删）：

```
                ┌── 0x12 GJConfirmAccountRecv  cpp:91   （无密码校验的预占）
创建 ───────────┤
                └── 0x01 成功                 cpp:242
改  ── InsertAccountInfo 已存在则整条覆盖  AccountManager.cpp:107
      ├── 0x03 置 MapServerMove=1 + 4 AuthCode + 坐标   cpp:375-385
      ├── 0x04 清零换服态并改 UserIndex/GameServerCode  cpp:465-479
      └── 0x10 清零换服态（不校验发起者）                cpp:524-534
删 ──┬── 0x02 成功                          cpp:290
      ├── 30s 换服超时清道夫（1s 定时器）    AccountManager.cpp:40
      └── GS 掉线 ClearServerAccountInfo     AccountManager.cpp:64
```

关键细节：
- **换服 30 秒窗口是唯一时效**：申请换服时记 `MapServerMoveTime`（`cpp:376`），`DisconnectProc` 里 `MapServerMove!=0 && now-MapServerMoveTime>=30000` 就强制踢人+落库+删表（`AccountManager.cpp:26-41`）；0x02 下线在 30s 内会被拒（`cpp:277`）。AuthCode 本身**没有**过期时间字段。
- 0x12 与 0x01 重复插入的语义不同：0x12 只在"表里没有"时插（`cpp:72`），0x01 成功后无条件覆盖（`cpp:242` + `AccountManager.cpp:107`）。0x12 写入的 `GameServerCode` 取 `gServerManager[index].m_ServerCode`（`cpp:78`），若该 GS 还没发过 0x00，此值仍是 `0xFFFF`（`ServerManager.cpp:98`）。
- 0x01 是"先发包后写表"（`cpp:222` → `cpp:242`），中间无锁。
- `ClearServerAccountInfo` 是**删记录但不踢服**（GS 已死，踢无意义），也不校验 UserIndex。
- 容量门是 `GetAccountCount() >= MAX_ACCOUNT`（`cpp:124`），`MAX_ACCOUNT=400000`（`AccountManager.h:9`），全进程一个池，不按服分。

---

## ④ 服务器注册表

- 规模：`MAX_SERVER 400`（`ServerManager.h:9`），`SERVER_RANGE` 做边界（`ServerManager.h:11`），`CheckState()` = index 合法 && state!=OFFLINE && socket 有效（`ServerManager.cpp:37-47`）。
- 上线：`AddServer`（`ServerManager.cpp:61-109`）置 ONLINE，`gServerCount` 自增且到 400 归零（:71），IO 上下文只在首次 `new`（:73-75），其余字段清成 0 / 0xFFFF。
- 槽位选择：`GetFreeServerIndex`（`Util.cpp:118-141`）先调 `SearchFreeServerIndex(..., 10000)`（:123），即**优先复用"已离线超过 10 秒且已分配过 IO"的旧槽**（`Util.cpp:150-152`），否则线性找第一个空槽。10s 迟滞的用途是避免旧连接的残留包落到新服上。
- 注册信息：`SetServerInfo`（`ServerManager.cpp:142-151`）写 ServerName[50]/ServerPort/ServerCode。`ServerCode` 允许重复，`FindServerByCode` 返回第一个匹配（`Util.cpp:163-174`）。
- 下线：`DelServer`（`ServerManager.cpp:111-140`）先存 ServerCode（:115）→ 复位 → `ClearServerAccountInfo(ServerCode)`（:139）。不清 IO 上下文。
- 人数上报：只由 0x20 写入（`JoinServerProtocol.cpp:548-550`），JS 不自行计数。
- 换服容量门：`FindServerByCode(NextServerCode)` 找到且 `m_CurUserCount < m_MaxUserCount`（`JoinServerProtocol.cpp:339-353`）。目标服存在但 `m_MaxUserCount==0`（还没上报过）时，任何换服都会被拒。
- 心跳时间：`m_PacketTime` 在协议入口每包刷新（`cpp:13`），只被显示层用于 60s 判定（`ServerDisplayer.cpp:83`），**不参与任何放行或踢服判定**。

---

## ⑤ 原生设施逐项

**UDP 心跳**（`SocketManagerUdp.cpp` + `Util.cpp:62-72`）
- 周期 1 秒，由窗口定时器 `TIMER_1000`(100) 驱动（`JoinServer.cpp:105,199-200`）。
- 帧：C1:02，size=8，载荷 `DWORD QueueSize`（`Util.h:7-11`、`Util.cpp:67-69`）。
- 目标：`ConnectServerAddress:ConnectServerPort`，默认 `127.0.0.1:55557`（`JoinServer.cpp:72-74`），只在 `Connect()` 里记地址（`SocketManagerUdp.cpp:60-92`）。
- **只发不收**：`Start()`（:26-58，会 bind 并起收线程）全项目无调用点，`DataRecv()`（:110-175）因此永不执行。UDP 缓冲 4096B（`SocketManagerUdp.h:7`）。

**显示面板**（`ServerDisplayer.cpp`）
- 标题：`[1.0.0] JoinServer (QueueSize : %d) (AccountCount : %d/%d)`（:54，版本串在 `stdafx.h:8`），初值 0/0/0 由 `JoinServer.cpp:46` 写。
- 上部 0-80px：`STANDBY MODE`（灰 105,105,105）/ `ACTIVE MODE`（绿 110,240,120），Times 50 号字（:18）；ACTIVE 判据 = 任一 GS 在 60s 内有包（:83）。
- 下部：30 行 × 15px，起始 y=65+line*15，四色（黑/红/绿/蓝，:126-140），从最新往回画。
- 刷新 2 秒一次（`JoinServer.cpp:117,203-205`），无条件设置，即使初始化失败。

**日志**（`Log.cpp` + `Log.h`）
- 两路：`LOG_GENERAL=0` → `.\LOG\`，`LOG_ACCOUNT=1` → `.\LOG_ACCOUNT\`（`Log.h:7-13`，注册在 `ServerDisplayer.cpp:38-40`）。
- 文件名 `.\<dir>\YYYY-MM-DD.txt`（`Log.cpp:56,103`），行格式 `hh:mm:ss <text>\r\n`（:130），ANSI 单字节直写（`WriteFile`，:134），`OPEN_ALWAYS`+`FILE_SHARE_READ`。
- 写时比对日期自动切档（:93-119），切档失败则该路永久关闭（`Active=0`，:109）。
- 无大小轮转、无级别过滤、无 UTF-8 转换。
- `LogAdd`（`Util.cpp:30-60`）先把行塞进 30 行内存环（`ServerDisplayer.cpp:156-166`），**同时无条件写一份到 LOG_GENERAL**，且写盘时跳过前 9 字节时间戳 `&text[9]`（:168）。

**MiniDump**（`MiniDump.cpp:13-57`）：`SetUnhandledExceptionFilter`，文件名 `%d-%d-%d_%dh%dm%ds.dmp` 落在**当前工作目录**，类型 `MiniDumpScanMemory+MiniDumpWithIndirectlyReferencedMemory`（:35），`SetErrorMode(SEM_FAILCRITICALERRORS)`（:49）。启动挂（`JoinServer.cpp:28`），退出还原（:132）。

**队列**（`Queue.cpp` + `Queue.h`）：容量 2048（`Queue.h:9`），条目 = index(2)+head(1)+buff[8192]+size(4)。满则静默丢包（`Queue.cpp:50-55`）。**唯一消费者线程**（`SocketManager.cpp:683-705`）串行执行 `JoinServerProtocolCore` → 整个 JS 业务（含 SQL）事实上是单线程，因此代码里没有针对账号表的复杂并发控制。`GetFromQueue` 恒返回 1（`Queue.cpp:79`，空队列也返 1），是源码缺陷，靠上层 `CheckState`（`SocketManager.cpp:697`）兜住。

**名单文件**（`AllowableIpList.cpp` + `MemScript.cpp`）
- 路径字面量 `AllowableIpList.txt`，相对工作目录（`JoinServer.cpp:103`）。
- 格式：节号（必须是 0）→ 逐行一个 IP → `end` 结尾（`AllowableIpList.cpp:53-73`）。IP 存 `IpAddr[32]`，map 键为 IP 原文。
- 词法由 `CMemScript` 提供：`//` 行注释、空白跳过、`"..."` 字符串、`*` 解析为 -1（`MemScript.cpp:113-250`）。单 token 超过 1000ms 抛异常（:138-142），异常被 `AllowableIpList.cpp:77` 捕获后 `ErrorMessageBox` → `ExitProcess(0)`（`Util.cpp:10-28`）。
- **不支持热重载**：`Load` 只在启动调一次，无定时器、无重载入口。
- **准入 IP 门是 fail-open**：`CheckAllowableIp` 第 87 行直接 `return 1`，后面的 map 查找（:89-98）是死代码。回调在 `SocketManager.cpp:565-577`（`WSAAccept` 条件过程），净效果是恒 `CF_ACCEPT`。文件照样解析（`JoinServer.cpp:103`），解析开销照付，拦截效果为零。

---

## ⑥ Protect.cpp 定性（741 行）

**结论：这是作者的商业授权（HWID 绑定）反盗版模块 + 代码段内存加密壳，不是反外挂、不是封包完整性校验、不是客户端版本校验、不是 HWID 白名单登录。而且它在本构建里完全没编译进去、也没有任何调用点。**

主要函数清单（16 个实现，`Protect.cpp`）：

| 函数 | 行 | 职责 |
|---|---|---|
| `GetComputerHardwareId` | 44 | 用卷序列号+UUID+CPU 信息算 32 字符机器码 |
| `ConnectToAuthServer` | 90 | TCP 连授权服务器（域名解密自 `gProtectString3`="AuthServer"） |
| `AuthServerDataSend` | 147 | 发 C1:00 授权请求（EncKey+ServerType+客户名+HWID） |
| `StartAuth` | 200 | 授权主流程：连→发→收→比编码→比客户名→比 HWID→`ReleaseBlock(0)` |
| `ProtectBlock` / `ReleaseBlock` | 346 / 397 | 遍历自身模块内存找 marker，加密 / 解密代码段 |
| `EncryptBlock` / `DecryptBlock` | 470 / 448 | 用 HWID 与 `gProtectTable` 做逐字节加解密 |
| `InsertMemoryMacro` / `RemoveMemoryMacro` / `VerifyMemoryMacro` | 492 / 510 / 528 | 16 字节 marker 的写入/校验（`^0x9F`） |
| `GetInsertStartBlock` / `GetInsertFinalBlock` / `GetRemoveStartBlock` / `GetRemoveFinalBlock` | 549/591/633/675 | 在自身镜像里扫 marker 定位加密区间 |
| `GetEncryptedString` | 717 | `^0xB0` 解出内嵌字符串 |
| `ErrorMessageBox` / `SafeExitProcess` | 318 / 333 | 失败弹框 `Authorization failed. Visit: ltp-team.ru` → 死循环 `TerminateProcess` |

判定依据（4 条，互相独立）：
1. **无调用点**：全目录 grep，`StartAuth` / `ProtectBlock` / `ReleaseBlock` 只出现在 `Protect.cpp` 与 `Protect.h`，`JoinServer.cpp` 的 WinMain 里没有任何调用（对比 `CMiniDump::Start()` 是被调用的，`JoinServer.cpp:28`）。
2. **编译期被关掉**：全目录 19 处 `#if(PROTECT_STATE==1)`（`Protect.cpp:16,46,92,149,202,320,335,348,399,450,472,494,512,530,551,593,635,677,719`），而**全目录没有任何 `#define PROTECT_STATE`**。宏未定义时 `#if` 按 0 处理，19 处全部为假 → 所有函数体被剔除，只剩 `return 0` 桩（如 `:83-87`、`:140-144`）。
3. **授权语义**：校验对象是 `CustomerName`（来自 ini，`JoinServer.cpp:40`）与 `CustomerHardwareId`（`JoinServer.cpp:42`）双因子（`Protect.cpp:275,291`）；失败文案直指作者站点 `ltp-team.ru`（:326）；成功才 `ReleaseBlock`（:299）。
4. **自解密壳**：`ProtectBlock` 在自身镜像里按 16B marker（`gProtectInsertStart/Final`，`Protect.h:96-97`）定位区间并整段加密（`Protect.cpp:379-388`），`EncryptBlock` 的密钥混入 HWID（:482）——即"换机器则解不开自身代码"，典型授权绑定手法，与游戏逻辑无关。

若启用，它的包外形是 C1:00 单包（`Protect.h:38-61`）：`type size head EncKey ServerType Status PackageType PlanType CustomerName[32] CustomerHardwareId[36]`，出站 `[4,size)` 逐字节 `^ (EncKey+0x1A)` 再 `-0x69`（`Protect.cpp:173-177`），入站 `+0xDA` 再 `^ (EncKey+0x25)`（:261-265）。

对 S21 对照的意义：**不需要移植，也不该算进功能面缺口**。S21 若没有这段代码，功能面对等性不受影响。

---

## ⑦ "容易漏掉的职责"清单

非协议、非 SQL，但确实在跑的：

1. **1 秒主循环两件事**：`JoinServerLiveProc()`（UDP 心跳，`JoinServer.cpp:199-200`）+ `gAccountManager.DisconnectProc()`（换服 30s 清道夫，:201）。注意 1s 定时器**只在初始化全链路成功时**才设（:105），DB/端口/UDP 任一失败则定时器不存在 → 换服超时清理也不存在。
2. **2 秒界面刷新**：改标题（含实时 QueueSize/AccountCount）+ 重画状态条 + 重画 30 行日志（`ServerDisplayer.cpp:43-48`）。无条件设置（`JoinServer.cpp:117`）。
3. **ACTIVE/STANDBY 判据**：任一 GS 60s 内有包（`ServerDisplayer.cpp:83`）。纯视觉。
4. **账号语法白名单**：仅 `[0-9A-Za-z]`，禁空格/单双引号（`Util.cpp:74-104`），仅 0x01 入口使用。
5. **账号绑定 MD5 密钥**：`Σ(acc[n]+17)+(10-len)*17` 再 `%256`（`Util.cpp:176-188`），与账号长度耦合。
6. **大小写归一**：`CaseSensitive=0` 时全部 tolower（`Util.cpp:106-116`）。
7. **槽位 10 秒复用迟滞**（`Util.cpp:143-161`）：不是"找第一个空槽"，而是优先回收老槽。
8. **`gServerCount` 环形游标**：到 400 归零（`ServerManager.cpp:71`）。
9. **发送背压与断链**：主 8192 / 侧 65536 双缓冲，侧溢出直接断链（`SocketManager.cpp:350-364`）。
10. **listen backlog = 5**（`SocketManager.cpp:149`）：冷启动同时上线的 GS 超过 5 个会排队。
11. **两路日志 + 跨日自动切档**（`Log.cpp:93-119`），切档失败永久关闭该路。
12. **每条 LogAdd 双写**：内存环 + `.\LOG\` 文件，且写文件时截掉前 9 字节时间戳（`ServerDisplayer.cpp:168`）。
13. **MiniDump 落地到工作目录**（`MiniDump.cpp:21-23`）。
14. **错误即退出**：`ErrorMessageBox` → `ExitProcess(0)`（`Util.cpp:10-28`），名单文件损坏也会杀进程。
15. **日志字符集**：ANSI 单字节 `WriteFile`（`Log.cpp:134`）——中文 Windows 下非 GBK 字符会写坏，S21 若用 UTF-8 会与旧日志不兼容。
16. **菜单退出二次确认**（`JoinServer.cpp:186-191`）。
17. **无命令行参数**（`WinMain` 的 `lpCmdLine` 从未解析，`JoinServer.cpp:24`）。
18. **配置 12 项，只读一次**（`JoinServer.cpp:40,42,62,64,66,68,72,74,76,78,80,81`），无重载。

### 未接线清单（只定义、无调用点/无运行时路径）
- `AutoRegistration` / `AutoRegistrationMinLength`：读了 ini 但全项目无消费（`JoinServer.cpp:80-81`、`stdafx.h:46-47`）→ 自动注册功能没实现。
- `gJoinServerMaxAccount[4][6]`：分级容量表（`AccountManager.h:50`），无任何引用；实际容量门走 `MAX_ACCOUNT`。
- `GetAccountsToDisconnect`：`AccountManager.cpp:146-187` 完整实现，调用点被注释（`JoinServer.cpp:205`）。
- `DisconnectProcedure`：只有声明（`AccountManager.h:42`），无定义无调用。
- `CSocketManagerUdp::Start` / `DataRecv`：UDP 收包能力（`SocketManagerUdp.cpp:26-58,110-175`），从未启用。
- `PSBMSG_HEAD` / `PWMSG_HEAD` / `PSWMSG_HEAD`：三种带 subh/双字节长度的帧头，无使用点。
- `CProtect` 全部：见 ⑥。

---

## ⑧ S13 独有 / 常见 MU JoinServer 都没有的东西

1. **0x12 GJConfirmAccountRecv "预占账号"**（`JoinServerProtocol.cpp:41,68-93`）：登录校验前先占位。头文件里连结构体和 `// C1:12` 注释都没有，是后期补丁式加进来的。常见 JoinServer 是"校验通过才写表"，没有这个预占语义。
2. **换服 AuthCode 四元组 + 30 秒过期靠外部清道夫**（`cpp:365-371`、`AccountManager.cpp:26`）：AuthCode 由 `GetTickCount()%10000/777/8911` 生成，本身不带时间戳，过期完全依赖每秒跑的 `DisconnectProc`。常见实现是给 AuthCode 带 TTL 字段或直接用一次性 token。
3. **0x10 取消换服不校验发起者**（`cpp:515-537`）：只按 account 清态。这是 S13 实现上的宽松点，不是"特性"，但重写时容易"顺手加严"从而与旧 GS 行为不一致。
4. **0x11 由 GS 直接写账号等级**（`cpp:539-544`）：账号等级/到期时间可以由任意已注册 GS 直接落库，无校验、无回包。
5. **`gJoinServerMaxAccount` 分级容量表**（`AccountManager.h:50`）：按授权等级分 4 档 × 6 列的账号上限矩阵，虽未接线，但它是"商业版授权分档"的痕迹，常见开源 JS 没有。
6. **IP 白名单是 fail-open 硬编码短路**（`AllowableIpList.cpp:87`）：文件还在解析、代码还在，但第一行 `return 1`。这是 MuEmu 系整合包常见的"留门"手法。
7. **UDP 心跳只发不收**（`SocketManagerUdp.cpp`：`Start` 无调用点）：JoinServer 单向给 ConnectServer 报 QueueSize。多数实现是双向或根本没有 UDP。
8. **换服槽位 10 秒复用迟滞**（`Util.cpp:143-161`）：`SearchFreeServerIndex(...,10000)` 的 MinTime 参数在别的 JoinServer 里通常传 0。
9. **协议层单线程化**（`SocketManager.cpp:683-705` 单消费者队列）：IOCP 收包 + 队列串行执行，业务代码因此完全无锁。S21 若是多线程 + 并发字典，锁语义会与 S13 不同（尤其 `InsertAccountInfo` 的"整条覆盖"语义）。
10. **`m_PacketTime` 只喂界面不喂业务**（`cpp:13` + `ServerDisplayer.cpp:83`）：60s 判活是纯显示层逻辑，不触发任何踢服——容易在重写时误当作"GS 超时踢人"来实现。

# S13 MuEmu 独立 JoinServer × 本仓 S21 JoinServer 重写 — 功能域级 + 结构面对照（2026-11-03）

> ⚠ **裁定补注（2026-11-03，汇总岗 + JS-D）**：本册行 7 与 §5 要点 7「WZMD5 同族不同派生、两代口令库不互通（有差·中）」**已撤销**——
> S13 `Util.cpp:187` 的 `(10-size)*17` 是精确补偿项（抵消 Σ(char+17) 中的 17·len），代数上 ≡ `(Σchar−86)&0xFF`，与 S21 原版（分片 0x14000b0d0:463-471）、
> S20.2（recovered.c:8270-8294）、S9.5/S12（`Sprotocol.cpp:127-141`）五代恒等，IV 表逐字节同表 ⇒ **口令库互通（一致·高）**。
> 详见 [20 册 §3](../../20-JS多赛季功能与结构对照-2026-11-03.md)；行 7/要点 7 请按此改读。

> 对照岗 JS-A。口径钉死沿用 [19-DS 多季对照 §0](../../../S21-DataServer/docs/多季对照/19-DS多赛季功能与结构对照-2026-11-03.md)：内码/地址/码号/帧内偏移/语句顺序不作对应或差异依据；
> 判据只看读写的表/列/内存态、门控与校验、分支行为、回帧内容语义、事务与失败路径。S13（WebZen SDHP 序列）与本仓 S21 重编号序列按**语义**建映射
> （11 个同号码里仅 0x01 同义，0x02/0x04/0x05/0x30 撞码异义，见 [四小服查找 §2.4](E:\IGCN S21\四小服功能查找_CS_JS_Chat_ExDB_2026-10-26.md)）。
> 证据路径约定：**旧** = `emulador-muemu-s13/source-files/JoinServer/JoinServer/…`（根 `E:\IGCN S21\`）；**我** = `S21-JoinServer/src/…`（根 `E:\MU单机\S20S21服务端逆向\`）。
> 判定档锚在我方（S21 侧）职能存在性：`旧季无对应` = S13 无此域（按 19-DS 口径记代际新增/台架）；S13 独有域不占 §1 判定档，统一在 §3 判代际删减/归属他服。
> 既有资产只做增量：逐函数结论引用 [_三季逐函数对比/02-逐函数对比台账.md](../../_三季逐函数对比/02-逐函数对比台账.md)（S21-JoinServer 368 条：一致114/有差43/我方多实现9/旧季无对应201/证据不足1），本轮不逐函数重判。

## 0. 对手形态卡（S13 MuEmu 独立 JS，本轮实测）

| 维度 | S13 形态 | 证据（旧） |
|---|---|---|
| 进程形态 | Win32 **GUI 窗口程序**：WinMain → 消息循环，WndProc 承担全部定时节拍；顶部 STANDBY/ACTIVE 横幅；Themida 壳宏包裹入口 | `JoinServer.cpp:24,176`；`ServerDisplayer.cpp:59` |
| 端口 | TCP 55970（GS↔JS，ini `JoinServerPort` 默认 55970）；UDP → ConnectServer（`ConnectServerPort` 默认 55557，只发不收线程未启） | `JoinServer.cpp:68-74`；`SocketManagerUdp.cpp:26` |
| 文件规模 | 17 .cpp + 16 .h（33 源文件）；.cpp 实测 **4,239 行**；最大 Protect 741 / SocketManager 710 / JoinServerProtocol 605 | `wc -l` 本轮实测 |
| 分发 | IOCP（WSAAccept+完成端口，8 工作线程）→ CQueue(2048)+信号量 → **单条 ServerQueueThread 串行**执行 `JoinServerProtocolCore`（全部 SQL 在此单线程）；3 字节头 `PBMSG_HEAD`（0xC1），单包 8192、side 65536 | `SocketManager.cpp:245,683`；`Queue.cpp:44` |
| 数据访问 | ODBC3 单连接薄封装；`ExecQuery` 变参 **vsprintf_s 拼接 SQL**（非参数化，BindParameter* 全未调用）；SP：WZ_CONNECT_MEMB(3参)/WZ_DISCONNECT_MEMB(1参)/WZ_GetAccountLevel/WZ_SetAccountLevel(3参)；直查 MEMB_INFO/MEMB_STAT；08S01 自动重连 | `QueryManager.cpp:95,220,248`；`JoinServerProtocol.cpp:133-541` |
| 密码哈希 | WZMD5（WebZen 类族）；key=`MakeAccountKey(account)`＝逐字符 `+17` 累加 + `(10-len)*17`，%256 → **仅 8 位熵**；ini `MD5Encryption` 可切明文 strcmp | `Util.cpp:176`；`JoinServerProtocol.cpp:133-184` |
| 线程与定时器 | WM_TIMER 驱动：`TIMER_1000=100`（1s）→ UDP 心跳 `JoinServerLiveProc` + 迁移超时 `DisconnectProc`；`TIMER_2000=101`（2s）→ 界面重绘（`GetAccountsToDisconnect` 调用被注释） | `JoinServer.h:5-6`；`JoinServer.cpp:105,117,199-205`；`AccountManager.cpp:146` |

## 1. 域级映射表

| # | 功能域 | S13 侧动作与证据（旧） | S21 侧对应与证据（我） | 判定 | 备注 |
|---|---|---|---|---|---|
| 1 | GS 注册（head 0x00） | 回 `SDHP_SERVER_INFO_SEND`（result=1、ItemCount=0）ack 后 `SetServerInfo` 写槽位名/端口/码 | `HandleRegistrationAsync`：**ack 先行**（C1 08 00 01…，拒绝也先发）再 `TryRegister` | 有差(低) | 同为"ack 先行+注册落槽"，语义等价；判有差(低)仅因 S21 原版多清单回放链（见行2，代际新增）。`JoinServerProtocol.cpp:53-66` / `JoinServerHost.cs:842-945` |
| 2 | 服务清单存储与回放（head 0x50） | 无此入口 | 0x50 服务信息按 16B IP **first-seen insert-only** 存储（74B blob），新注册者单点回放 `C1 5D 50`（零 blob 不合成） | 旧季无对应 | 代际新增（S21 原版 `FUN_140008120/1400084b0`），我方按原版还原；S13 蓝本不存在不构成我方多余。`JoinServerProtocol.cpp`（全文无 0x50 case）/ `JoinServerHost.cs:946-988`；`ServerRegistry.cs:213-240` |
| 3 | 人数上报（head 0x20） | `GJServerUserInfoRecv` 只写本槽 `m_CurUserCount/m_MaxUserCount`（供迁移满员门），**无任何广播** | 存槽 + **≥6000ms 节流广播 `C1 0C 40`（含上报者）** + 事后 UDP 状态刷新（有意提前） | 有差(中) | S21 原版把人数升格为跨服广播面；S13 只做本地满员门输入。`JoinServerProtocol.cpp:546-552` / `JoinServerHost.cs:1712-1751` |
| 4 | CS 心跳（UDP） | 每秒 `C1 02` + 队列长度（`GetQueueSize`）发 ConnectServer | 每秒（`StatusBroadcastSeconds=1`）`C1 08 02` 8B，载荷=收包环待派发计数 | 一致 | 同职责同周期同载荷语义（队列积压）；帧布局差一代（S13 队列长在 [3..6]，S21 原版 [3]=栈残值、[4..7] 计数），按口径不作差异依据。`Util.cpp:62-72` / `JoinServerHost.cs:2896-2930`；手册 §设施 |
| 5 | 登录认证（head 0x01） | 一帧内闭环：`CheckTextSyntax`→查 MEMB_INFO 密码（明文 strcmp / WZMD5）→查内存会话（重复→3+踢）→查 `sno__numb,bloc_code`→`WZ_GetAccountLevel`→**`WZ_CONNECT_MEMB` 落库**→`InsertAccountInfo` 建会话→回帧带 PersonalCode/BlockCode/AccountLevel/ExpireDate | `ProcessLoginAsync`：字符集→BanMacInfo HWID 封禁(97)→密码（状态记录 +0x48 副本优先，否则查库；WZMD5/明文逐字节）→重复支（[0x76] 门可跳过）→**不写 WZ_CONNECT_MEMB、不建会话**（`LoginWritesConnectMemb` 兼容开关除外）→回帧只写 [0..2][4..5][6..16][46] | 有差(高) | 最大代际语义分歧：S13 登录=验证+落库+建会话一体；S21 原版 0x01 只验证回帧，落库/建会话移到 0x40 restore（`C:8487/8786/9279` 三处 CONNECT 调用点）。回帧内容差异（VIP/封禁字段）随代际载荷契约。`JoinServerProtocol.cpp:95-243` / `JoinServerHost.cs:1040-1257` |
| 6 | 登录容量闸 | `GetAccountCount() >= MAX_ACCOUNT(400000)` → result **4** | 登录路径无容量门（[46] 无 4 号码）；进程容量 `MaxAccountCount` 在 **restore** 预占时判（超→25） | 有差(低) | 容量门随会话建立时机一起迁到 restore；S13 的 result=4 分支在 S21 载荷契约中不存在。`JoinServerProtocol.cpp:117-121`；`AccountManager.h:9` / `JoinServerHost.cs:1930-1946`；`JoinProtocol.cs:102` |
| 7 | 密码哈希形态 | WZMD5 key=`MakeAccountKey`（Σ(ch+17)+(10-len)·17 mod 256）；ini 可切明文 strcmp | WZMD5 keyIndex=`(Σ(chars)-86)&0xFF` + **1024 项 key 表**（自脱壳原件提取，sha256 校验）；`Md5Encryption` 可切明文逐字节比较 | 有差(中) | 同族（账号派生 8 位熵 WZMD5）但派生式与 key 表不同，**两代口令库不互通**；均支持明文模式。`Util.cpp:176-186` / `WzMd5.cs:33-372,455-465` |
| 8 | 封禁位 bloc_code | 登录查 `bloc_code` 仅回填 BlockCode 字段，**不拦截** | 登录无 bloc_code 拦截（restore 回帧 [47] 回填 bloc_code）；拦截语义由 BanMacInfo/HWID 名单承担 | 有差(低) | 两代都不在登录时按 bloc_code 拒绝；承载位置不同（S13 登录回帧字段 vs S21 restore 回帧字段）。`JoinServerProtocol.cpp:190-198` / `JoinServerHost.cs`（restore [47]）、手册协议速查 0x40 行 |
| 9 | HWID 封禁（BanMacInfo） | 无 | `SELECT Account FROM BanMacInfo WHERE HardwareId=@hwid` 命中→结果 **97**；HWID 形状不合只跳过查询不回 97 | 旧季无对应 | 代际新增（S21 原版防多开/封机），我方按原版还原。`JoinServerHost.cs:1276-1294` / `SqlAccountRepository.cs:31`；手册 §登录 |
| 10 | 顶号/重复登录 | 密码通过后查内存会话：命中→result=3 + `JGAccountAlreadyConnectedSend`（head 0x30 帧）**先回帧后踢**旧会话归属服 | 密码通过且状态记录在：status 3 + `PushForceLogoutAsync` 推 `C1 20 30` 到归属服（先回帧后踢；[0x76] 置位跳过重复支照常回帧） | 一致 | 同语义链：回 3→按记录归属服定位→推踢线帧；帧码不同按口径忽略。S21 多 [0x76] 原版门（见总账 [0x76] 调和段）。`JoinServerProtocol.cpp:173-182,587-605` / `JoinServerHost.cs:1154-1160,1247-1275` |
| 11 | 换服申请（S13 0x03 ↔ 我 0x03） | 五门：在册/UserIndex/归属服/未在迁移/目标服存在且 `Cur<Max`（`>=` 拒）→ 回帧带 map/x/y + **AuthCode1-4=GetTickCount 派生** → 写迁移态 | 门：记录在/UserIndex/归属服码/move flag clear → 目标服存在 + 严格 `Cur<Max` → **三表限流（AllowConectionManagerList 转换树 ADD/CHANGE/DEL）+ 换服限速窗（55 支 [68..71] 剩余秒）** → **先回帧后 WZ_CONNECT_MEMB** | 有差(中) | 门集同族（在册/归属/容量三闸同义）；S21 原版多三表限流与限速窗、少"未在迁移"前置（move flag 语义并入门集）；授权材料代际更替（四码→16B 状态戳）。`JoinServerProtocol.cpp:295-389` / `JoinServerHost.cs:2140-2330`；台账 #277/278 已判有差(中) |
| 12 | 换服落地认证（S13 0x04 ↔ 我 0x04） | 三门：在册/迁移置位/四 AuthCode 全等（**不校验 UserIndex/来源**）→ 查 MEMB_INFO + WZ_GetAccountLevel → 回帧 → 会话归属切换+清迁移态；**不写 WZ_CONNECT_MEMB** | 三门：记录在/move flag 置位/**16B 状态戳全等** → MEMB_INFO + WZ_GetAccountLevel → 回帧 C1 58 04（+42: 1/2/4）→ **WZ_CONNECT_MEMB** → 记录重写清迁移态（AccountIndex 复用记录值，不重查 AccountCharacter） | 有差(低) | 同业务动作同回帧职责；差异：S21 落地补写 CONNECT（原版 C:8786）且复用 AccountIndex；S13 凭据可预测（见 §4）。`JoinServerProtocol.cpp:390-481` / `JoinServerHost.cs:1481-1615`；台账 #272/273 已判有差(中)（对 S12） |
| 13 | 迁移取消/清理（S13 0x10 ↔ 我 0x10） | `GJMapServerMoveCancelRecv`：迁移态+四码+坐标全复位，**无回帧** | `HandleAllowConnection`：无记录静默 → AllowConectionManager CHANGE → 清 `+0xC0..0xD7` 换服块（保留限流块）→ **无回帧** | 一致 | 同为"无回帧的状态清理"；S21 原版多 CHANGE 上报与限流块保留（`C:7207-7300`）。`JoinServerProtocol.cpp:515-538` / `JoinServerHost.cs:1655-1688` |
| 14 | restore 首连（我 0x40） | 无此入口 | `HandleRestoreAsync`：账号 CAS 原子预占（含 `MaxAccountCount` 容量）→ MEMB_STAT → HWID 名额原子预占 → 全门序（记录→25 反向门、MEMB_STAT→25、HWID 限量、bloc_code→25 等）→ 失败回滚（CONNECT 逆向 DISCONNECT+延后重试）→ WZ_CONNECT_MEMB → 回帧 C1 50 01（[47] bloc_code、[24..31] AccountIndex、[52..53] 等级、[54..73] 到期） | 旧季无对应 | 代际新增（S21 原版核心入口，18B 窄形），我方按原版还原并加原子性强化；S13 蓝本只有 0x12 免密占位的残影（见 §3）。`JoinServerHost.cs:1808-2139`；总账 §二 |
| 15 | 注销/下线（head 0x02） | 四门：在册/UserIndex/归属服/**迁移 30 秒窗**→ `WZ_DISCONNECT_MEMB` → 回 result=1 → RemoveAccountInfo | `[0x30]==1` 短路支（跳过一切门与副作用，回 1）→ 同四门（归属按槽码）→ WZ_DISCONNECT_MEMB → 回帧 → 摘记录；DB 失败延后重试 | 一致 | 门集同构同序（写库→回帧→摘记录）；S21 原版多短路支与失败重试（`C:8132/8183/8188/8190`）。`JoinServerProtocol.cpp:247-294` / `JoinServerHost.cs:1320-1443` |
| 16 | 断链清理 | `Disconnect`→`DelServer`→`ClearServerAccountInfo(ServerCode)`：该服全部在线账号 `WZ_DISCONNECT_MEMB`+摘会话 | `TearDownConnectionAsync` 摘连接 + `CleanupSessionsAsync` 清该连接会话（DB 失败入延后队列）；双监听共享容量临界区回收 | 一致 | 同职责（按连接清场+落库）；S21 声明强化=失败可重试。`ServerManager.cpp:111-141`；`AccountManager.cpp:46-69` / `JoinServerHost.cs:687,2662-2675` |
| 17 | 换服超时清扫 | `DisconnectProc`（1s）：`MapServerMove!=0` 且 ≥30000ms → WZ_DISCONNECT_MEMB + 通知原服踢线 + erase | `CleanupLoopAsync`（1s）：`EnumerateMovedRecords(30s)` 两阶段清扫（先枚举→落库成功才摘记录），失败重试 | 一致 | 同谓词同窗口（迁移置位+30s）；S21 两阶段化防"先删后败"。台账 #270/271/353 的"空闲 10 分钟横扫"为旧轮快照判定，现树已按原版 30s 换服窗（见台账行尾改判锚 `AccountRegistry.cs:230`）。`AccountManager.cpp:20-45` / `JoinServerHost.cs:2427-2547`；`AccountRegistry.cs:160` |
| 18 | 等级查询（head 0x05） | 在册门（不在册直接 return）→ WZ_GetAccountLevel → 查询失败**静默不回** → 回 `SDHP_ACCOUNT_LEVEL_SEND` | 无状态记录静默不回、SQL 无行回 0、列缺失 0xFFFF（`FUN_14000D270` 全函数闭账） | 一致 | "无会话静默"两侧等价；台账 #362"缺在册门"已被 2026-10-31 静态闭账修正（总账 §三）。`JoinServerProtocol.cpp:482-513` / `JoinServerHost.cs:1616-1654`；手册 0x05 行 |
| 19 | 等级保存（head 0x11） | `WZ_SetAccountLevel account/level/AccountExpireTime` 三参直写（多余 Fetch 一次） | `+0x12` u16 等级、`+0x14` u32 到期秒数 → 三参参数化写库，无回帧 | 一致 | 台账 #66/#357"到期恒写 0"为旧轮快照判定；现树已解析 +0x14（`TryParseSetAccountLevel` 出参 expireTime）。`JoinServerProtocol.cpp:539-545` / `JoinServerHost.cs:1690-1710`；`JoinProtocol.cs`（TryParseSetAccountLevel） |
| 20 | GS→JS head 0x30（撞码异义） | **外部断线请求**：查内存后把踢线转发到账号真实归属服（`JGExternalDisconnectAccountSend`，head 0x02 result=0）；本函数不删会话 | **账号查询**：解析账号后向归属服推 `C1 28 42` 通知 | 有差(中) | 同码异义典型（四小服 §2.4）；按语义映射，S13 的"外部踢线"职责由我方 `PushOwnerDisconnectAsync`（清扫/顶号路径 head 0x02 result=0）与顶号 `C1 20 30` 承载，非缺失。`JoinServerProtocol.cpp:553-586` / `JoinServerHost.cs:1753-1807,2636` |
| 21 | 接入 IP 名单 | `AllowableIpList.txt`→`CheckAllowableIp` **首行 return 1 短路**，WSAAccept 条件回调永不拒绝（白名单实际关闭，自身 bug） | `AllowableIpList.txt` 无条件 IP 门（ini 开关短路由 JS26-05 移除）：**空表/缺文件=拒全**；另有两张名单（见 §3）+FileSystemWatcher 热重载 | 有差(高) | 名单语义相反：S13 事实全放行（bug），我方按 S21 原版 `fnCondition@0x140019260` 还原真门（accept 前置拒+dispose）。S13 侧按 §5 口径只登记不判我方缺陷。`AllowableIpList.cpp:85-97`；`SocketManager.cpp:565-578` / `JoinServerHost.cs:451-459`；`ListReloadWatcher.cs:3-99` |
| 22 | 数据访问与 SP | ODBC 单连接，vsprintf_s 拼接（注入面仅靠 CheckTextSyntax 挡）；CONNECT **3 参**（account/槽位服名/IP）；DISCONNECT 1 参；直查 MEMB_INFO/MEMB_STAT | 9 仓库接口参数化 SQL（`@memb___id,@ServerName,@IP,@HarwareID` 四参，@HarwareID 拼写为原版原样）；SafeAccountRepository 吸收已知库故障；真库轮钉死 CONNECT 参数序 account/ServerName/IP/HardwareID | 有差(中) | 同 SP 名同职责；参数化/故障吸收=声明强化（总账 §二"数据库"行）。S13 3 参 vs S21 原版 4 参（+HardwareID）为代际形状差；"参数错位"史见 §4（只登记）。`QueryManager.cpp:95`；`JoinServerProtocol.cpp:218,284` / `SqlAccountRepository.cs:203-254`；手册 §会话 |
| 23 | 定时器/周期 | TIMER_1000(100)=1s 心跳+迁移清扫；TIMER_2000(101)=2s 界面；SetTimer 挂 Win32 消息循环 | WM_TIMER(100) 清扫 + UDP 每秒（ID 100/101 与 S13 对应，`JoinServer.h:5-6` 同源）；`PeriodicTimer`/`ITimer` 托管定时器；status.json 代窗口 | 一致 | 双代同为 1s 业务节拍+2s 展示节拍；载体不同（消息泵 vs 托管定时器）。`JoinServer.cpp:105,117,199-205` / `JoinServerHost.cs:2427-2432`；手册 §设施 |
| 24 | ini 配置键面 | `[JoinServerInfo]`：CustomerName/CustomerHardwareId/JoinServerODBC/USER/PASS/JoinServerPort(55970)/ConnectServerAddress(127.0.0.1)/ConnectServerPort(55557)/CaseSensitive/MD5Encryption/AutoRegistration/MinLength | `JoinServerOptions`：ListenPort 55970/ConnectServerAddress/ConnectServerPort(UDP) 55557/ConnectServerPort 55557/OdbcDsn/Md5Encryption/UseControlIp/三名单路径/MaxServers 400/MaxConnections 400/MaxAccountCount 9999/RestoreUsesMembPwd/LoginWritesConnectMemb/CaptureOnly/HonorLoginBlockedFlag=1/LoginResponseLegacyFill/DbServer·Database·DbUser·DbPass/CustomerName·CustomerHardwareId/ListHotReload/StatusBroadcastSeconds/换服限速 | 有差(低) | 同名同义键：端口对、CS 地址对、MD5Encryption、CustomerName/HardwareId（授权字段遗迹）；S13 的 CaseSensitive/AutoRegistration 两键我方无对应（§3）；S21 台架/取证键为原版未析出 INI 缺省下的声明缺省（总账 §三 唯一残留）。`JoinServer.cpp:40-81` / `JoinServerOptions.cs:174-481` |

**判定分布**：一致 **9** · 有差 **12**（高 2：#5 登录、#21 IP 名单；中 5：#3 人数广播、#7 哈希、#11 换服申请、#20 0x30 撞码、#22 数据访问；低 5）· 旧季无对应 **3**（#2 清单回放、#9 BanMacInfo、#14 restore，均为代际新增）· 我方多实现/证据不足 0（台架类归 §3）。

## 2. 结构面对照

| 维度 | S13 | S21 重写 | 判读 |
|---|---|---|---|
| 组织形态 | 17 cpp 单工程：协议（JoinServerProtocol）/会话（AccountManager）/服槽（ServerManager）/SQL（QueryManager）/IO（SocketManager×2）各一文件，全局 `g*` 单例 | 34 cs：Host（编排+12 入口）/Protocol（解析与建帧）/AccountRegistry·ServerRegistry·AllowConnectionManager（三张状态表）/SqlAccountRepository·SafeAccountRepository（数据）/AccessListScript·ListReloadWatcher（名单）/Options/Log/Capture/自检×6 | 同层职责一一有对（协议/会话/服表/SQL/IO/日志）；我方多出取证与自检层（台架，§3） |
| 分发 | IOCP 8 线程收包→队列 2048→**单线程串行**跑全部协议+SQL（吞吐瓶颈换无锁 ODBC） | async/await 每连接顺序派发、跨连接并发；并发安全下沉到三张状态表（锁/CAS/Generation）；backlog 128、双监听共享容量临界区 | 结构等价目标一致（串行化临界区），实现载体代际不同；台账 #277（ADD/CHANGE/DELETE 三分支）已判 |
| 会话存储 | `std::map<string,ACCOUNT_INFO>` + CCriticalSection，上限 MAX_ACCOUNT=400000；upsert 不告知覆盖 | `AccountRegistry`：CAS 预占（TryReserve/RemoveIfGeneration）、迁移态与限流块分字段、30s 换服窗常量 | 同为内存权威+落库异步；我方多并发正确性强化（AccountConcurrencySelfTest 回归） |
| 服表 | `gServerManager[400]` 定长槽位，`FindServerByCode` 线性扫，离线 10s 槽位复用（SearchFreeServerIndex） | `ServerRegistry`：slot 字典+code 索引同锁，连接 id 单调增长（**不得按 0..Max-1 扫描**），容量拒注册（现树已接线，台账 #363 为旧快照） | 槽模型同构；"同槽换 IP 多 map 节点 vs 槽单值"为已登记接受差异（总账 §二） |
| 名单 | 1 张 AllowableIpList.txt（失效）；无热重载 | 3 张（AllowableIpList/AllowConectionManagerList/HardwareIdExceptionList），CMemScript 语义复刻（end 大小写敏感、`//` 注释、`*` 哨兵）+ 看门狗热重载 | S21 原版即三名单（AllowConectionManager 是原生类），热重载看门狗为台架增强 |
| 配置加载 | WinMain 逐键 GetPrivateProfile*，错配置不退出进程（仅弹日志） | `IniDocument`+`JoinServerOptions.Load`，声明缺省（原版 INI 缺省值未析出=总账唯一开放缺口），配置错误 `ConfigLoadError` 上报 | 同为 ini 单节；键面差异见 #24 |
| 日志/取证 | 窗口环形日志 + 2 文件通道（LOG/LOG_ACCOUNT），按天滚动；MiniDump | 四通道（LOG/PACKET_LOG/LOG_ACCOUNT/LOG_CONNECT）+ status.json + JoinCapture 抓包回放 + MiniDump(0x50) | 展示面同职责（S13 窗口标题即 `(QueueSize)(AccountCount)` = 我方 status.json 同数据） |

## 3. 独有域判定

### 3.1 S13 独有 → 判**代际删减**或**归属他服**（不要求我方补，不记漏实现）

| 域 | 判定 | 理由与证据（旧） |
|---|---|---|
| head 0x12 免密占位会话（`GJConfirmAccountRecv`：不查库不验密，不在册即插会话） | 代际删减 | S21 原版 12 类入口无 0x12；且其零校验本身是 S13 已知缺陷（§4）。会话建立的职责在 S21 原版由 0x40 restore 全门序承担。`JoinServerProtocol.cpp:68-93` |
| Protect.cpp 商业授权壳（Auth Server 握手/硬件 ID 采集/代码段加解密，20 函数） | 归属他服 | LTP-team 商业壳职责，非 S21 原版职能；且整块 `#if(PROTECT_STATE==1)` 恒假编译为空（实际零行为）。我方仅保留 CustomerName/CustomerHardwareId 键位遗迹。`Protect.cpp:16-741`；`JoinServer.cpp:40-42` |
| `GetAccountsToDisconnect`（MEMB_STAT `Disconnect=1` 批量踢，葡语定制） | 代际删减 | 调用点在 WndProc 中被注释（功能默认不启用）+ 数组越界缺陷；S21 原版无此入口。`AccountManager.cpp:146-166`；`JoinServer.cpp:176` 注释段 |
| ini `CaseSensitive` 账号大小写策略（`CheckAccountCaseSensitive` 折叠小写） | 代际删减 | S21 原版键面无此键，我方 `NormalizeAccount` 固定归一化；跨季 GS 侧字符集本就纯字母数字（手册 §多赛季）。`Util.cpp:106`；`JoinServer.cpp:76` |
| ini `AutoRegistration/MinLength` | 代际删减 | 键被读入全局但**无任何协议消费点**（死配置），非功能删失。`JoinServer.cpp:22-23,80-81`（全树仅此引用） |
| 迁移授权码 `GetTickCount()%{1,10000,777,8911}` 派生 | 代际更替 | 非"删减"而是被 S21 原版 16B 状态戳+tick 块替代（#11/#12）；旧凭据可预测属 S13 弱点（§4）。`JoinServerProtocol.cpp:365-368` |

### 3.2 我方独有 → 判**代际新增**（按 S21 原版还原）或**台架**（不记 rewrite 漏实现）

| 域 | 判定 | 证据（我） |
|---|---|---|
| 0x40 restore 全门序 + 账号/HWID 双原子预占 + 失败回滚 | 代际新增（原版核心） | `JoinServerHost.cs:1808-2139`；`AllowConnectionManager.cs:167-176,355` |
| 0x50 服务信息 + 注册清单回放 | 代际新增 | `JoinServerHost.cs:946-988`；`ServerRegistry.cs:213-240` |
| 0x20 人数跨服广播 `C1 0C 40`（含上报者、6s 节流） | 代际新增 | `JoinServerHost.cs:1712-1751` |
| BanMacInfo HWID 封禁→97 | 代际新增 | `SqlAccountRepository.cs:31`；`JoinServerHost.cs:1276-1294` |
| 三名单热重载看门狗（FileSystemWatcher+去抖） | 台架（名单本体=原版，重载触发=增强） | `ListReloadWatcher.cs:3-99` |
| 断链/DB 失败延后重试（deferred disconnects）、两阶段清扫 | 台架（失败路径强化，语义不变） | `JoinServerHost.cs:2500-2547,2769` |
| JoinCapture 抓包回放 / SelfTest·IntegrationSelfTest·并发自检×4 / reconcile 脚本 | 台架 | `JoinCapture.cs`；`SelfTest.cs`；`IntegrationSelfTest.cs` |
| status.json（代原生窗口标题）、四通道日志、UDP 事后补充刷新 | 台架（其中 UDP 事后刷新=声明过的有意提前） | `ServerLog.cs`；`JoinServerHost.cs:1745-1749` |
| 双 TCP 监听（55970+55557 共享容量门） | 代际新增（原版即双监听；S13 单监听+UDP） | 手册 §设施；`JoinServerHost.cs:411-470` |

## 4. S13 已知缺陷登记（只说明，不作我方判据）

1. **IP 白名单短路失效**：`CheckAllowableIp` 首行 `return 1;`，其后查表为死代码，`ServerAcceptCondition` 永不拒。`AllowableIpList.cpp:85-87`；`SocketManager.cpp:565-578`
2. **队列出队恒返回成功**：`GetFromQueue` 末尾写死 `return 1;`，空队列配合调用方 `static QUEUE_INFO` 会用陈旧报文重放协议。`Queue.cpp:79`
3. **`static QUEUE_INFO` 多线程共享**：DataRecv（8 工作线程）与 ServerQueueThread 共用一条，分片互相覆盖。`SocketManager.cpp:285,693`
4. **小写十六进制误转**：`ConvertStringToBinary` 判据只认 `>= 'A'`，`a-f` 算出错误半字节 → MD5 库存小写哈希必然验密失败。`QueryManager.cpp:263`
5. **Protect 整块编译为空**：全部函数 `#if(PROTECT_STATE==1)`，工程与全树均无该宏定义。`Protect.cpp:16`；`JoinServer.vcxproj`（无 PROTECT_STATE）
6. **0x12 免密占位零校验**：不查库不验密即可占用在线名额。`JoinServerProtocol.cpp:68-93`
7. **WZ_CONNECT_MEMB 参数错位史**：既有登记（四小服 §2「白熊连参数错位都照抄」）；S13 调用点为 3 参拼接 `account/槽位服名/IP`，与 S21 原版 4 参形状不同，错位细节以既有登记为准——旧季自身 bug，只登记。`JoinServerProtocol.cpp:218`；`SqlAccountRepository.cs:176-207`（白熊复刻注记）
8. **SQL 注入面**：全模块拼接 SQL，仅靠 `CheckTextSyntax`（[0-9A-Za-z]）挡账号字段。`QueryManager.cpp:95`；`Util.cpp:74`
9. **迁移凭据弱**：四段 AuthCode 全部由 `GetTickCount()` 及取模派生，可预测；且 0x04 认证不校验 UserIndex/来源服。`JoinServerProtocol.cpp:365-368,390-425`
10. **批量踢越界**：`GetAccountsToDisconnect` 固定 `AccountInfo[10]` 无上界计数（幸而调用被注释）。`AccountManager.cpp:146-166`
11. **TerminateThread 强杀**：Clean() 强杀持有临界区的线程，遗留死锁风险。`SocketManager.cpp:82`；`SocketManagerUdp.cpp:94`
12. **死配置键**：AutoRegistration/MinLength 读入无人消费。`JoinServer.cpp:80-81`
13. **0x05 查询失败静默不回帧**：GS 侧将无限等待（S21 原版同静默语义，两代共有，非独有缺陷，附注备查）。`JoinServerProtocol.cpp:495-500`

## 5. 给汇总岗的要点（≤10）

1. **登录职责切分是本域最大代际分歧（有差·高）**：S13 一帧 0x01=验密+落库 WZ_CONNECT_MEMB+建内存会话，S21 原版 0x01 只验证回帧、落库/建会话全在 0x40 restore——`emulador-muemu-s13/.../JoinServerProtocol.cpp:95-243` vs `S21-JoinServer/src/JoinServerHost.cs:1040-1257`。
2. **S13 独有 0x12 免密占位=代际删减**，其零校验是自身缺陷，我方 restore 七门序不欠它——`JoinServerProtocol.cpp:68-93` vs `JoinServerHost.cs:1808`。
3. **IP 名单语义相反（有差·高）**：S13 白名单被首行 return 1 短路（事实全放行），我方按 S21 原版还原无条件门+空表拒全+三名单热重载——`AllowableIpList.cpp:85` vs `JoinServerHost.cs:451`。
4. **顶号链路两代同构（一致）**：先回 3 后向归属服推踢帧（帧码 S13 head 0x30 / S21 C1 20 30，按口径不比码）——`JoinServerProtocol.cpp:173,587` vs `JoinServerHost.cs:1247`。
5. **换服三段式（申请/落地/取消）两季同构**，差异集中在授权材料（GetTickCount 四码 vs 16B 状态戳）与三表限流/限速窗（S21 原版新增）——`JoinServerProtocol.cpp:295/390/515` vs `JoinServerHost.cs:2140/1481/1655`。
6. **清扫同窗同谓词（一致）**：双方均"迁移置位且 ≥30s"每秒扫；台账 #270/353"空闲 10 分钟横扫"为旧轮快照，现树已按 30s 换服窗——`AccountManager.cpp:20` vs `JoinServerHost.cs:2427`、`AccountRegistry.cs:160`。
7. **WZMD5 同族不同派生（有差·中）**：key 派生 S13=Σ(ch+17) 系、S21 原版=(Σ-86)&0xFF+1024 项表，两代口令库不互通；均 ini 可切明文——`Util.cpp:176` vs `WzMd5.cs:343`。
8. **GS→JS 0x30 撞码异义（有差·中）**：S13=外部断线转发、S21=账号查询推送；S13 该职责由我方 0x02 短路支与顶号帧承载，非缺失——`JoinServerProtocol.cpp:553` vs `JoinServerHost.cs:1753`。
9. **restore/0x50 回放/人数广播/BanMacInfo=S21 原版新增**（旧季无对应 3 条），我方按原版还原，不记漏实现也不要求 S13 蓝本——`JoinServerHost.cs:1808/946/1712`、`SqlAccountRepository.cs:31`。
10. **台账增量提示**：368 条旧判中 #66/#357（等级保存到期 0）、#270/#353（清扫谓词）、#362（0x05 在册门）、#363（MaxServers 未接线）描述旧轮快照，本轮实读现树均已修正（`JoinServerHost.cs:1706/2427`、`ServerRegistry.cs:197`、总账 §三闭账），汇总时以现树为准。

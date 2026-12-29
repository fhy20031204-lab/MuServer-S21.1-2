# S16 Legend LoginServer × S21 JoinServer 重写 —— 功能域级与结构面对照（2026-11-03）

> 对照岗 JS-C 产出。对手侧 = `E:\IGCN S21\参考-S16-Legend\LoginServer`（17 文件）+ Common 侧数据层；
> 本侧 = `S21-JoinServer/src/`（34 .cs）与两册文档。口径与
> [19-DS 多赛季对照 §0](../../../../S21-DataServer/docs/多季对照/19-DS多赛季功能与结构对照-2026-11-03.md) 一致：内码/头码/码号不作依据，
> 只看读写面、门控、分支行为、回帧语义、事务与失败路径；S16 是 5 字节自研头，与 WebZen C1 序列不通约，按语义建映射。
> 增量原则：S16 侧逐函数语义已全量注释于 `E:\IGCN S21\参考-S16-Legend\_函数对照表\LoginServer\`
> （124 函数 / 10 文件，覆盖率 100%），本轮不复制，只做域级归纳与判定；
> S21 侧逐函数台账可 grep `_三季逐函数对比/02-逐函数对比台账.md`（JoinServer 命中 75 处）。
> 边界：Server_Link 是 S16 的"服间互联"独立工程（公会/攻城），其职责不计入 LoginServer；本轮未引用其任何代码。

## 0. 对手形态卡（S16 LoginServer，实测）

| 维度 | 实测值 | 证据 |
|---|---|---|
| 进程/工程 | 独立 exe（五工程 Common/Server_Link/Game/LoginServer/ConnectServer 之一），Dudusiao 血统，VS2013 + boost::asio | `LoginServer/Main.cpp:9`（`AppConsole("LoginServer","LOGIN SERVER",MAIN_DB_FLAG_MU_LOGIN)`） |
| 监听 | **单 TCP 监听**，`LoginNetwork.Port/BindIP` 配置；网络线程池 `NetworkThread<AuthSocket>` | `Main.cpp:71-80`；`AuthSocketMgr.cpp:247-287` |
| 规模 | 核心 5 cpp = 1387 行（AuthSocket 376 / LoginQueue 595 / ServerList 197 / Main 119 / AuthSocketMgr 100），4 头文件 316 行；Common 侧数据层 `LoginDatabase.cpp` 87 行 + 结构定义 `LoginServerPacket.h` 371 行 | wc 实测 2026-11-03 |
| 分发 | 5 字节自定义头 `CUSTOM_PACKET_HEAD{headcode u8, size u16, server u16}`（server 含组语义 = code/20）；`unordered_map<uint8,LoginHandler>` 12 枚举（CONNECT 0…DUPLICATE 12）表驱动，ReadHandler 按首字节查表 + 定长切帧 | `Common/PacketDefine.h:4-19`；`Common/LoginServerPacket.h:16-34`；`AuthSocket.cpp:21-42,54-81` |
| 数据访问 | MySQL 方言（INSERT IGNORE / REPLACE INTO / AS 别名 UPDATE），`PrepareStatement(QUERY_*,"SQL")` 宏集中 Common/LoginDatabase.cpp，LoginServer 侧 0 条内联 SQL；**登录取数 = 7 表 LEFT JOIN 一次取全** | `Common/LoginDatabase.cpp:18-88`（其中 QUERY_LOGIN_ACCOUNT_LOGIN :27-36） |
| 密码哈希 | `sha256(account + ":" + lower(password))`（自带 Sha256 实现，比较在 SQL WHERE 内） | `LoginQueue.cpp:95-107`；`Common/Sha256.cpp:113` |
| 线程/定时器 | 主循环三定时器：WUPDATE_QUEUE 100ms（登录队列）、WUPDATE_UPD 1s（重载 world_server）、WUPDATE_PINGDB N 分钟；登录请求 LockedQueue 跨线程投递、主循环线程消费；**无 UDP 心跳**，GS 存活性 = TCP 连接存活（OnEnd→ServerClose） | `Main.cpp:59-66,90-119`；`LoginQueue.h:195`；`AuthSocket.cpp:83-86`；`ServerList.cpp:72-79` |
| 表面 | accounts / accounts_status / accounts_allowed / accounts_validation / accounts_warning / accounts_banned / master_pc / accounts_security / block_ip / block_mac / block_diskserial / server_list(引) / world_server | `LoginDatabase.cpp:23-87`；`ServerList.cpp:39` |

S21 本侧重写实测：`src/` 34 .cs 17271 行；双 TCP 55970/55557 共享准入门 + UDP 55557 心跳，`(head,sub)` C1 两级分发，SqlClient 参数化 + `WZ_*`/直查混用。入口见 `docs/JoinServer_总览_2026-10-27.md`。

## 1. 功能域级映射（13 行）

判定档：一致 / 有差(高·中·低) / 我方多实现 / 旧季无对应(=S16 有此职责、S21 侧查无承载，判代际删减或归属他服) / 证据不足。

| # | 功能域 | S16 侧动作（证据） | S21 侧对应（证据） | 判定 |
|---|---|---|---|---|
| D1 | 登录认证 | GS 发 ACCOUNT_LOGIN(3)→入队；出队后 7 表 JOIN 一次取全（账号+密码 / guid / 账号+master_pc 设备三分支 WHERE），sha256(账号:小写密码)（`LoginQueue.cpp:95-113`；`LoginDatabase.cpp:27-36`）；结果码 0-8（WRONG_PASSWORD…THREE_TIMES，`Common/Common.h:266-274`）；门序：封号(banned/blocked/warning)→同组在线→服禁用→名单服→golden 服→三张 block 表；成功回帧带 security_code/facebook_status/golden_channel/authorized（`LoginQueue.cpp:117-297`） | head 0x01 分步门序：字符集双检查→BanMacInfo HWID 封禁→WZMD5 或明文 raw-byte 比较→`[0x76]` 重复支门→回 `[46]`（结果 0/1/2/3/97，`JoinProtocol.cs:37-56`）（`JoinServerHost.cs:1040-1210`）；restore(0x40) 才建记录、默认不写 WZ_CONNECT_MEMB（`JoinServerHost.cs:1172-1190`） | 有差·中：取数形态（一次 JOIN vs 分步）、哈希族（sha256 vs WZMD5/明文）、门集与结果码集（S16 的 BANNED/MAX_USER/golden 门在 S21 登录面无承载，封禁归 restore `bloc_code`→25 与 BanMacInfo→97） |
| D2 | 登录排队 | LockedQueue + 100ms 主循环闸（`Main.cpp:64,100-105`）、每轮 >100 条即停（`LoginQueue.cpp:75-85`）、每 500ms 清离线/超时 moving（`LoginQueue.cpp:27-65`） | **无登录排队**：帧内联派发（`JoinServerHost.cs:87-89` 注释"dispatches frames inline"；`_pendingDispatch` 仅是已收未派发计数）；1 秒清扫只动 move 置位 ≥30s 的记录（总账 §二 运维/取证） | 旧季无对应：S16 独有，S21 原版 12 类入口无排队 → 代际删减，不要求我方补（口径 3） |
| D3 | 换服/迁移 | SERVER_MOVE(5)：生成 auth[4] 一次性令牌（1000 段随机，`AuthSocket.cpp:150-153`）；门：记录存在→cur_server 匹配→未在迁移→目标在线/未禁用→IsServerOnlineAndFree(percent<100)（`AuthSocket.cpp:155-198`）；CheckDestServer 按 world_server 表做 world→server 回退重定向（`ServerList.cpp:128-198`）；SERVER_AUTH(6)：auth[4] 全等 + dest==本服门，成功回 start_server/world/x/y/安全码/golden 等（`AuthSocket.cpp:222-294`）；令牌持久化 accounts_status.warp_auth_1..4（`LoginDatabase.cpp:39-40`）；Account.MovingTime 超时清扫（`LoginQueue.cpp:50-59`） | head 0x03 换服：TryValidateMove 门序→目标 **Cur<Max 严格**→三表限流→**先回帧后写库**→CommitMove 写 16B 戳（`JoinServerHost.cs:2140-2333`）；head 0x04 重连 = 16B 戳全等门（`AccountRegistry.cs:452-455`；`JoinServerHost.cs:1467-1481`）；30 秒换服窗清扫（`JoinServerHost.cs:2427` 起） | 一致（职责级）：一次性令牌(4×i32+落库) 与 16B 戳(内存记录)是同职责两种代际形态；差异：S16 有 world→server 归属重定向与 percent 容量语义，S21 无 world 概念、容量判 Cur<Max（记低档备注） |
| D4 | 顶号/重复登录 | 登录成功即按组广播 ACCOUNT_KICK(type=1) 踢旧会话（`LoginQueue.cpp:253-256`）；组内已登录→result ONLINE(3) + ACCOUNT_ONLINE 广播（`LoginQueue.cpp:247-285`）；成功后 SL_ACCOUNT_DUPLICATE 组广播（`LoginQueue.cpp:287-294`）；ACCOUNT_RECONNECT(2) 供 GS 重连上报（`AuthSocket.cpp:112-117`） | 重复登录→result 3，**先回帧后**向旧记录归属服定向推 `C1 20 30`（`JoinServerHost.cs:1195-1258`）；`[0x76]` 置位=跳过重复支、照常验证回帧（`JoinServerHost.cs:1063-1074`）；重复门双取值 `HonorLoginBlockedFlag` 都回码（总账 §二） | 一致（职责级）：都做"重复登录回码 + 促使旧会话下线"；机制差记备注：S16 组广播 vs S21 定向单服，S16 无 [0x76] 等价门 |
| D5 | 封禁 | COMPLETE_BAN(9)：连坐自动写 block_diskserial/block_mac/block_ip 三表 INSERT IGNORE 并组广播（`LoginQueue.cpp:519-553`；`AuthSocket.cpp:305-312`；`LoginDatabase.cpp:70-72`）；登录成功后再查三张 block 表→WRONG_ACCOUNT（`LoginQueue.cpp:210-245`）；accounts_banned+blocked 封号门（`LoginQueue.cpp:173-180`）；accounts_security 连接审计表为连坐数据源（`LoginQueue.cpp:507-513`） | `bloc_code==1`→restore 25（`JoinServerHost.cs:1992-1997`；`SqlAccountRepository.cs:70`）；BanMacInfo HWID 封禁→登录 97（`JoinServerHost.cs:1270-1288`；`SqlAccountRepository.cs:31`）；HWID 例外名单豁免（`HardwareIdExceptionList.cs`；`AllowConnectionManager.cs:387`）；无 IP/MAC/盘序连坐写黑名单面 | 有差·中：封禁都双侧有，但 S16"运行中连坐自动拉黑三表"在 S21 原版 12 类入口无承载 → 该子职责代际删减（归属外部封禁工具/网页，证据：`docs/JoinServer_协议与取证手册.md` §协议速查入口表） |
| D6 | 设备/HWID 语义 | disk_serial+mac 三用途：①登录凭据分支（master_pc autologin，`LoginDatabase.cpp:35-36`）②连坐封禁键 block_diskserial ③安全码授权键 accounts_validation/warning(account_id,disk_serial)（`LoginQueue.cpp:160-168,327-358`） | HWID 三用途：①容量约束——同 HWID 名额原子预占，FreeServer/例外/短 HWID 不预占（`AllowConnectionManager.cs:384-404`）②封禁键 BanMacInfo ③MEMB_STAT.HardwareID 落库（`SqlAccountRepository.cs:221`） | 有差·中：设备指纹同源（S16 mac+盘序、S21 HWID 串），封禁用途同构（block_mac≈BanMacInfo）；但 S16"凭据化 autologin"与 S21"名额化限容"各自独有，不是同一职责的两种形态而是分叉：认证增强 vs 容量治理 |
| D7 | 踢线 | ACCOUNT_KICK(7) 外部入口：KickAccount 标记 offline + 按组广播全员（`LoginQueue.cpp:380-391`；`AuthSocket.cpp:296-303`）；GS 断链→ServerClose→该服全部账号标记下线（`ServerList.cpp:72-79`） | 无 head 级踢人入口：-5 = 原版管理 GUI 踢语义，重写无 GUI 无对等物（总账 §二；手册 §会话）；顶号 `C1 20 30`（D4）；清扫推 `C1 28 02`（`JoinServerHost.cs:2636-2660`）；断链清理走 TearDown+延迟重试（`JoinServerHost.cs:687-738,2769`） | 有差·低：S16 踢人是协议入口（GS 可请求），S21 原版踢人是进程内 GUI 动作（-5），承载形态不同；S16"断链即全服下线标记"在 S21 是按记录清理+DB 失败延后重试 |
| D8 | 在线状态/人数 | PERCENT(1) 上报 percent/flag/type 更新服务态（`AuthSocket.cpp:105-110`；`ServerList.cpp:81-93`）；账号级：ONLINE 结果广播 ACCOUNT_ONLINE、成功广播 SL_ACCOUNT_DUPLICATE（D4）；online 落库 accounts_status + **启动全量清零** QUERY_LOGIN_ACCOUNT_CLEAN（`Main.cpp:59`；`LoginDatabase.cpp:44`） | head 0x20 人数上报 + `C1 0C 40` 广播（含上报者，≥6000ms 限频，`JoinServerHost.cs:1712-1749`）；在线落库 = WZ_CONNECT_MEMB/WZ_DISCONNECT_MEMB（`SqlAccountRepository.cs:221,240`）；无启动清零（下线写库→回帧→摘记录） | 有差·低：人数/负载上报双侧等价（percent 字段同在）；S16 有账号级自动广播（ONLINE/DUPLICATE），S21 是查询驱动的 head 0x30→`C1 28 42`；落库表不同（accounts_status vs MEMB_STAT），S16 启动清零 vs S21 无 |
| D9 | 黄金通道 TYPE | SL_ACCOUNT_CONNECT_TYPE(11)→UPDATE accounts_status.type（`AuthSocket.cpp:364-377`；`LoginDatabase.cpp:46`）；登录门：golden 服 + `current_time > golden_channel` → ERROR(7)（`LoginQueue.cpp:199-202`；`LoginDatabase.cpp:80-81`） | grep `golden` 在 S21-JoinServer/src 零命中；手册明示"计费/VIP/公告/匹配等没有 S21 原版承载证据的分支，不直接移植"（`docs/JoinServer_协议与取证手册.md` §多赛季参照） | 旧季无对应：S16 独有，S21 原版无 golden 通道承载 → 代际删减 |
| D10 | 服务注册与心跳 | CONNECT(0)：ServerOpen 记 port/ip/flag/type + 回帧（`AuthSocket.cpp:93-103`；`ServerList.cpp:61-70`）；断链即 ServerClose 下线（D7）；1s 定时重载 world_server 表（`Main.cpp:107-112`；`ServerList.cpp:20-29`）；无 UDP | head 0x00 注册 ack 先行 + 已有清单**只向新注册者**回放 `C1 5D 50`（零 blob 不合成，`JoinServerHost.cs:842-945`）；head 0x50 服务信息 16B IP insert-only（`JoinServerHost.cs:946` 起）；UDP 心跳 8B `C1 08 02` 每秒发 CS（`JoinServerHost.cs:2896-2937`） | 有差·中：注册/状态上报职责双侧等价；承载差：S16 存活性=TCP 存活+断链摘除 vs S21 注册表 insert-only 不随断链摘除 + 独立 UDP 心跳；S16 有 world_server 周期重载，S21 无对应（名单热重载是接入名单非服务表） |
| D11 | 结构面（对照不记缺口） | 5B 自定义头 + `unordered_map` 表驱动 + 定长切帧（`AuthSocket.cpp:54-81`）；MySQL PrepareStatement 宏表驱动数据面（`LoginDatabase.cpp:18-88`）；boost 网络线程池 + 主循环定时器；组 = code/20（`Common.h:232`） | C1 头 `(head,sub)` 两级 + switch 派发（`JoinServerHost.cs:779-841`；`JoinProtocol.cs`）；SqlClient 参数化 + `WZ_*` 存储过程/直查（`SqlAccountRepository.cs:31-254`）；.NET Task 双监听共享准入门（`JoinServerHost.cs:391-586`；`JoinServerOptions.cs:174,419`）；1s 清扫/UDP 定时器 | 有差·低：组织形态代际差，不是功能缺口（口径 1/4）；两组间的"组(group)"概念仅 S16 有 |
| D12 | 我方独有入口（等级/账号查询） | S16 LoginServer 无对应：等级、写等级、账号查询不在 12 opcode 内（`LoginServerPacket.h:16-34` 全枚举查无） | head 0x05 等级查询 / 0x11 写等级 / 0x30 账号查询→`C1 28 42`（`JoinServerHost.cs:1616,1690,1753-1806`；`JoinProtocol.cs:838,1024`）——S21 原版 12 类入口（手册 §协议速查） | 我方多实现：按 S21 原版还原的代际新增，不记 rewrite 漏实现（口径 3） |
| D13 | 我方独有运维/台架 | S16 对应物：控制台+4 日志文件（`Main.cpp:20-29`），无热重载/抓包/状态窗 | 三名单热重载（`ListReloadWatcher.cs`；`AccessListScript.cs`）、JoinCapture 捕获回放、MiniDump、status.json 代原生窗口、六类自检台架（`SelfTest.cs` 等）、UDP 心跳（D10） | 我方多实现：台架与运维强化（原版 UDP/窗口有承载，重写以 status.json/捕获工具等价承载，记台架） |

S16 与 S13/S9.5 的关系一句话：**S13 MuEmu 有独立 JoinServer 工程、同为 WebZen C1 头 + MEMB_STAT/WZ_* 血统，是 S21 原版形态的近亲；S16 Legend 是 Dudusiao 自研 5B 头协议，与 S21 原版完全不通约，只作职责参照**（证据：`docs/JoinServer_协议与取证手册.md` §多赛季参照表；`E:\IGCN S21\emulador-muemu-s13\source-files\JoinServer\`）。

## 2. 结构面对照

| 维度 | S16 LoginServer | S21 JoinServer 重写 | 判定 |
|---|---|---|---|
| 线路格式 | 5B `CUSTOM_PACKET_HEAD{headcode,size,server}`，12 个顺序枚举 opcode，与 WebZen/IGCN 序列不通约 | C1 头 `(head,sub)` 两级，12 类 head 入口（00-50），与 S21 原版逐入口对拍 | 结构差，按语义映射（本轮 §1 即映射结果） |
| 分发 | `unordered_map<opcode,handler>` 表驱动，首字节查表+定长切帧 | switch(head) 一级 + 帧解析器二级，未知入口记 `TEST %X` 不拆链 | 结构差 |
| 网络 | boost::asio 单 TCP 监听 + NetworkThread 线程池 | .NET 双 TCP 监听（55970/55557）共享容量临界区 + UDP 心跳 | 结构差 |
| 数据面 | MySQL `PrepareStatement` 宏集中 Common/LoginDatabase.cpp（LoginServer 用 26 条 QUERY_LOGIN_*）；7 表 JOIN 一次取全 | SqlClient 参数化 + `WZ_*` 过程/直查混用（9 接口）；分步取数 | 结构差；S16"一次取全"与 S21"分步门序"是取数风格差异，门语义已逐域对齐（§1） |
| 并发模型 | 登录请求 LockedQueue 跨线程、主循环单线程消费（100ms×100 条）；account_logged_map 单线程访问 | async/Task 内联派发 + 锁内原子预占（账号 CAS、HWID 名额、共享准入门）；并发正确性有探针背书（总账 §四） | 结构差；S16 队列是限流手段，S21 预占是竞态治理手段 |
| 会话状态 | `account_logged_map`（组→guid→AccountData）内存 + accounts_status 落库（warp_auth_1..4/online/dest_*） | 进程内 AccountSession 记录（+0x40 AccountIndex、16B 戳、限流块）+ MEMB_STAT/WZ_* 落库 | 结构等价：内存会话+DB 状态双面同构 |
| 组/服码 | 组 = server/20（`Common.h:232`），广播按组过滤 | 无组概念，全局服码 + 槽位表（insert-only） | 结构差；S16 多组互联是其自研形态 |

## 3. 独有面归档

S16 独有（判代际删减或归属他服，**不要求我方补**）：
1. 登录排队（100ms 闸/100 条/500ms 清理，D2）——代际删减。
2. COMPLETE_BAN 运行中连坐拉黑三表（D5）——代际删减，封禁面归外部工具。
3. 安全码授权与错误计数踢线（VALIDATE(10)→accounts_warning 计数→KICK，`AuthSocket.cpp:314-362`）——代际删减。
4. golden_channel 黄金通道与 golden 服类型门（D9）——代际删减。
5. master_pc 硬件 autologin 凭据分支（D6）——代际删减。
6. world_server 表 world→server 换服重定向（D3/D10）——代际删减。
7. 组(server/20)与按组广播（D4/D7/D11）——S21 无组概念，归属差异不是缺失。

我方独有（判代际新增或台架，**不记 rewrite 漏实现**）：
1. head 0x05/0x11/0x30 等级读写与账号查询（D12）——按 S21 原版还原。
2. 双监听共享准入门、HWID 名额/账号原子预占（D6/D11）——原版语义 + 声明强化的竞态治理。
3. 名单热重载、JoinCapture、status.json、MiniDump、自检台架（D13）——台架。
4. 旧季兼容开关（LoginWritesConnectMemb/LoginResponseLegacyFill/HonorLoginBlockedFlag，`JoinServerHost.cs:1172-1190`；`JoinServerOptions.cs:348`）——兼容台架，默认原生语义。

## 4. S16 已知缺陷/局限登记（只说明，不当我方缺陷）

1. `LOGIN_RESULT_WRONG_PASSWORD(0)` 永不产生：密码参与 JOIN WHERE，密码错=无行=回 WRONG_ACCOUNT(2)，枚举名误导（`LoginQueue.cpp:90,107-115`；`Common/Common.h:266`）。手册已警示"Legend 的 LOGIN_RESULT_THREE_TIMES 名称不能证明固定三次失败封号"。
2. `LOGIN_RESULT_THREE_TIMES(8)` 实际语义是"目标服不在 server_map（疑似非法连接）"，与字面无关（`LoginQueue.cpp:204-207`）。
3. LoginQueue::Update 的 30s VerifyTick 分支是死代码（`LoginQueue.cpp:67-70`）。
4. 启动即全量 `UPDATE accounts_status SET online=0`：LS 重启会误清全部在线态（有损恢复，`Main.cpp:59`；`LoginDatabase.cpp:44`）。
5. Process 内 `ACCOUNT_KICK pMsg(pMsg.account_id)` 遮蔽外层同名回帧变量，可读性隐患（`LoginQueue.cpp:253`）。
6. CompleteAccountBan 注释掉了 accounts 级封号 UPDATE（QUERY_LOGIN_COMPLETE_BAN_ACCOUNT_1..3），连坐只写三张 block 表、不封账号本身（`LoginQueue.cpp:525-535`）。
7. 安全码错误计数为内存态（account_wrong_authorization_list），依赖 DB accounts_warning 行做过期，重启后内存计数归零（`LoginQueue.h:198`；`LoginQueue.cpp:160-164`）。

## 5. 给汇总岗的要点（10 条）

1. S16 LoginServer 与 S21 JoinServer 是**同职责不同世代**：注册/登录/换服/重连/顶号/踢线/在线上报 7 大职责双侧齐备，但线路（5B 自研头 vs C1）、数据面（MySQL 一次 JOIN vs SqlClient 分步）完全不通约（§0/§2）。
2. 密码校验形态三代三样：S16 sha256(账号:小写密码)（`LoginQueue.cpp:107`）、S21 明文 strcmp 或 WZMD5（`JoinServerHost.cs:1290-1318`；`WzMd5.cs:14-22`）——跨季对照不可按哈希族对齐。
3. 换服令牌同职责两种代际形态：S16 auth[4] 一次性令牌+落库 warp_auth_1..4（`AuthSocket.cpp:150-153`；`LoginDatabase.cpp:39-40`）vs S21 16B 内存戳（`AccountRegistry.cs:452-455`）——可作汇总"代际形态演化"例证。
4. S16 登录排队（100ms/100 条/500ms）是全四季仅见的 JS 侧限流，S21 原版无此物，判定代际删减不要求补（D2）。
5. S16 的设备连坐（运行中自动写 block_ip/mac/diskserial）与安全码计数踢线在 S21 无承载，判定代际删减/归属外部工具（D5/§3）。
6. 设备指纹职责在两代间**分叉**而非演化：S16 用于认证（master_pc autologin）+封禁，S21 用于容量（HWID 名额原子预占）+封禁（D6）。
7. S16 独有组(server/20)与按组广播语义；S21 全局服码+槽位模型，归属差异不是缺失（D11/§3.7）。
8. S16 有两处结果码名实不符（WRONG_PASSWORD 永不产生、THREE_TIMES 实为非法连接），汇总引用其结果码时须以行为为准（§4.1/4.2）。
9. golden_channel/黄金通道在 S21 原版零承载（src grep 0 命中 + 手册声明不移植），判定已删（D9）。
10. 三季近缘排序：S13（独立 JS 工程、C1/MEMB_STAT/WZ_* 血统）> S16（自研协议，仅职责参照）；与既有 s13-js-map / s95-s12-js-map 两册拼起来后，S13 册承载协议级对拍、S16 册承载职责蓝本与独有增强清单（D12 定位句）。

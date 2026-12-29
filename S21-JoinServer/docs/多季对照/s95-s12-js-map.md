# 20 — S9.5 × S12 内置 JS 段（DataServer Sprotocol.cpp）× S21 JoinServer 重写 功能域+结构面对照（2026-11-03，JS-B）

> 对照对象：IGCN 两季**没有独立 JoinServer exe**——JS 逻辑内嵌在 DataServer 的 `Sprotocol.cpp`/`.h`
> （`UseJoinServer=1` 时启用，命名 JG*/*JG、SDHP_）。对照的是这个"JS 段"，不是 DS 本体
> （DSprotocol.cpp 只定向 grep，DS 本体另有 19 号对照）。
> 口径沿用 [_功能面对照/19 §0](../../../S21-DataServer/docs/多季对照/19-DS多赛季功能与结构对照-2026-11-03.md)：
> 内码/码号/语句顺序不作依据，按语义建映射（S13 与 IGCN 重编号序列仅 0x01 同义，0x02/04/05/30 撞码异义）；
> S21 原版二进制裁定本季行为；旧季职责在 S21 归他服/已删不是缺失；旧季自身 bug 只登记。
> 既有资产只做增量：逐函数判定引用 [_三季逐函数对比/02-逐函数对比台账.md](../../../_三季逐函数对比/02-逐函数对比台账.md)
> 第 8/9/270-290 行（S21-JoinServer 已判 368 函数中的相关行），不逐函数重判。
>
> 证据路径根：旧季 = `E:\IGCN S21\`，本仓 = `E:\MU单机\S20S21服务端逆向\`。行号为 2026-11-03 快照。

## 0. 对手形态卡

| 维度 | S9.5（IGCN Season 9 EP2） | S12（IGCN Season 10/12 同族，2017 版） |
|---|---|---|
| 承载进程 | DataServer.exe 单 exe 三角色（DS/EXDS/JS），`ServerEngine.cpp:77-79` 按 `ST_JOINSERVER` 把 `CLoginServerProtocol::ProtocolCore` 绑到 IOCP 槽 | 同左（`ServerEngine.cpp:79-81`），文件名/逻辑全同 |
| JS 门控 | `g_UseJoinServer`(默认1) && `!g_DSMode`：`DataServer.cpp:34-35` 读 IGCDS.ini，`Sprotocol.cpp:473-476` Init 门，`giocp.cpp:54-59` 监听门 | 同键同缺省，ini 名换 `DataServer.ini`：`eDataServer.cpp:30-35` |
| 端口 | `SETTINGS JoinServerPort` 缺省 55970（`DataServer.cpp:30`）；**实配**：主服 56970、BattleCore 56770（`zMuServer/1._DataServer/IGCDS.ini:29`、`1._DataServer_BattleCore/DataServer.ini:29`；GameServer.ini:47 同指 56970） | 同键同缺省（`eDataServer.cpp:30`）；本仓 S12 树只有源码无 zMuServer 实配 |
| JS 段规模 | Sprotocol.cpp 43,430 B / 1,427 行；Sprotocol.h 15,052 B / 727 行 | Sprotocol.cpp 43,237 B / ~1,434 行；Sprotocol.h 14,892 B / ~754 行。**diff 仅空白行+ini 名+文件尾水印，见 §4** |
| 分发方式 | `switch(HeadCode)` 15 个启用 case（00,01,02,04,05,06,30,31,7A,7B,7C,80,D3,FF,FE）+ A0-A4 注释未启用（`Sprotocol.cpp:519-582`） | 同 15 case（`Sprotocol.cpp:526` 起，手册 §证据入口已对拍一致） |
| 数据访问 | 三个 `CQuery`（m_AccountDB/m_LogDB/m_VIPDB）连 MeMuOnlineDB（`Sprotocol.cpp:480-496`）；`printf 拼串 ExecQuery`+`Fetch`+`GetAsInteger/Binary/String`（Query.h:28-48）；SQL 注入防御=winutil 黑名单四道 | 同左 |
| 密码哈希 | `SQL PasswordEncryptType`（缺省 1）：0 明文 lstrcmp / 1 WZMD5（MD5.cpp+MD5_KEYVAL.H，key=`MakeAccountKey`）/ 2 标准 md5_hash.cpp 直存；`PasswordEncryptSalt` 读入 m_Salt 但**全库零引用=死配置**（`Sprotocol.cpp:478,708`） | 同（`eDataServer.cpp:33`）；**实配 PasswordEncryptType=0 明文**（zMuServer/1._DataServer/IGCDS.ini:98） |
| 心跳 | UDP 55557→ConnectServer，`C1 02` 8B，RQueue 写死 0，Sleep(1000)（`Sprotocol.cpp:448-463,503-507`） | 同（`Sprotocol.cpp:452-466`，台账 #281 已判） |
| 定时器 | `WM_FIRST_PROC` SetTimer 1000ms → `CheckVIPTimeProc`（`DataServer.cpp:135,405-407`） | 同（`eDataServer.cpp:445`） |
| GUI 运维 | 菜单"JS 踢人"对话框 `JSDisconnect`→`DisconnectPlayer`、HWID 组限制热重载（`DataServer.cpp:348-356,455-478`） | 同（`eDataServer.cpp:386,494`） |

S21 重写形态（主侧，详见 [总览](../../../S21-JoinServer/docs/JoinServer_总览_2026-10-27.md)）：独立 .NET 8 进程，双 TCP 监听 55970/55557 共享容量临界区，12 类入口，ODBC 参数化 SQL（SqlAccountRepository.cs），三张名单热重载，UDP 心跳 `C1 08 02`+QueueSize，JoinCapture/status.json/MiniDump 台架。

## 1. 域级映射表

锚优先级：同一 SP > 同一业务动作 > 同名近名函数 > 结构等价。§1 判定分布（16 行）：一致 1 / 有差 10（高2·中5·低3）/ 旧季无对应 5；§2 结构面另 3 行（有差1·我方多实现1·一致1），两表合计 19 行与 json 一致。

| # | 功能域 | S9.5/S12 侧动作与证据（两季同段，仅列 S9.5 行号） | S21 侧对应与证据 | 判定 | 归属判定 |
|---|---|---|---|---|---|
| 1 | 服务注册 | 0x00 `JoinServerLogin`：MuLoginAddServer 按 ServerCode 查重、存名/端口/VIP/HWID上限，回 `SDHP_RESULT` 1/0（Sprotocol.cpp:584-604）；注册帧含 VIP/MaxHWIDUseCount 两参数（Sprotocol.cpp:51-81） | 0x00 ack 先行（C1 08 00…）→ TryRegister 槽表查重 → C1 5D 50 清单**只回放给新注册者**、16B IP 键 insert-only（JoinServerHost.cs:842-885；JoinProtocol.cs:214-244）；注册帧为 93B IP+74B 服务数据，无 VIP/HWID 字段（JoinProtocol.cs:110-225） | 有差(中) | 注册/查重/回执职责同；清单回放与离线广播是 S21 原版 12 入口自有帧（老季无） |
| 2 | 服务清单/心跳 | 无清单回放帧。UDP 心跳 `C1 02`+RQueue=0 每秒给 CS（Sprotocol.cpp:448-463） | 0x50 服务信息 93B + 注册回放；UDP 心跳 `C1 08 02`+QueueSize 每秒（JoinProtocol.cs:1011-1020）；台账 #281：S12 RQueue 写死 0，S21 发发送队列积压，同语义族 | 有差(低) | 心跳同族三季互证（S13 GetQueueSize 同向，手册§设施已钉）；清单回放=代际新增 |
| 3 | 断链清理 | 断链 → `gObjServerDel` → `DisconnectServer(ServerCode)` 删服+按服/组批量删用户（ServerEngine.cpp:101-106；Sprotocol.cpp:261-276,1332-1336） | DelServer + `C1 06 41` 离线广播给余槽（JoinProtocol.cs:1183-1214）；未注册连接身份兜底 0xFFFF（手册§会话）；DB 失败 `_deferredDisconnects` 延后重试（JoinServerHost.cs:142-148） | 有差(低) | 删服/删会话职责同；离线广播帧与延迟重试=声明强化/新增 |
| 4 | 登录认证 | 0x01 `JGPAccountRequest`（Sprotocol.cpp:606-882）：BuxConvert→黑名单四道（SQLSyntex/Space/QuoteSpace/Percent，winutil.cpp:15-130）→`SELECT * FROM MEMB_INFO WHERE memb___id='%s'` 查无回2→UserNumber/memb_guid→三态验密（WZMD5_CheckValue/pass lstrcmp）→已在线回3+JGOtherJoin(0x08)（:819-837）→HWID Local/Group 限额回4（:839-853）→MuLoginAddUser→ConnectionHistory+`EXEC WZ_CONNECT_MEMB '%s','%s','%s'`（:872-874） | 0x01 `ProcessLoginAsync`（JoinServerHost.cs:1040-1258）：白名单 0-9A-Za-z（JoinProtocol.cs:1271-1290）→BanMacInfo 命中回97（:1270-1283）→验密基准=状态记录 +0x48 副本优先/无记录查库（:1106-1113）→WzMd5.Verify 原始字节（:1119-1124）→重复登录回3+`C1 20 30` 踢先登录（:1138-1157,1240-1258）→[0x76] 门跳过重复支（:1059）→WZ_CONNECT_MEMB 仅 `LoginWritesConnectMemb` 开关（:1146-1172） | 有差(高) | 台账 #283（旧季黑名单比 S21 白名单宽）、#284（+0x76 属原版增补）、#288（旧季 0x01 一帧内联校验+落库，S21 拆 0x01 认证 / 0x04/0x40/0x03 落库）。结果码面差见行 5/6 |
| 5 | 密码哈希 | WZMD5：key=`MakeAccountKey`=(Σ(char+17)+(10−len)×17)%256=(Σchar+170)%256（Sprotocol.cpp:127-141），密钥表 MD5_KEYVAL.H，存 32B 二进制 memb__pwd（:694-718）；Type2=`md5(std::string)` 标准直存（:719-743，md5_hash.cpp）；Type0 明文（:745-756） | `WzMd5.AccountKey`=(Σchar−86)&0xFF≡(Σchar+170)&0xFF，同一 MD5_KEYVAL 表，存 32 hex 大写（WzMd5.cs:342-373,457-476）；明文=原始字节 strcmp（JoinServerHost.cs:1286-1300）；无标准 MD5 Type2 备选 | 一致 | WZMD5 形态+密钥派生**数学恒等**（跨季登录同一账号库可迁移）；Type2 备选=旧季多实现（S21 原版只有 明文/WZMD5 两态） |
| 6 | 登录失败回滚 | 0x02 `GJPAccountFail`：GS 报登录失败→ConnectionHistory "Login Fail"+MuLoginDeleteUser+`EXEC WZ_DISCONNECT_MEMB`（Sprotocol.cpp:884-892） | S21 0x02 = **下线**语义（原版裁决）：[0x30]=1 短路支、记录门+30 秒换服窗、WZ_DISCONNECT_MEMB→回帧→摘记录（JoinServerHost.cs:1320-1440）；**失败回滚内嵌**在 restore 拒绝路径 `RollbackMemberConnectAsync`（:1839-1899） | 有差(中) | 撞码异义：旧季 0x02=登录失败回滚帧，S21 原版 0x02=正常下线；旧季"GS 单独报失败"职责在 S21 由下线+restore 内部回滚承担 |
| 7 | 封禁 | 登录时读 bloc_code 分档回码：0x46→15、0x41→14、0x49→17、其它→5（Sprotocol.cpp:805-817）；`IGC_MachineID_Banned` HWID 封禁回5（:786-799）；0x04 `GJPAccountBlock`：GS 发来的封号令→`UPDATE MEMB_INFO SET bloc_code=1`+删会话（:895-901） | 登录无 bloc_code 分档；HWID 封禁=BanMacInfo 表回97（唯一封禁码，JoinProtocol.cs:34-40）；restore 有 `bloc_code==1` 拒门（JoinServerHost.cs:1808+，手册§会话/总览§二）；**无 0x04 入口** | 有差(高) | 0x04 封号帧在 S21 原版无承载（12 入口无此头，手册§协议速查全列）→代际删减/归属管理工具或他服；HWID 封禁两季不同表（IGC_MachineID_Banned vs BanMacInfo），同为"登录时查硬件封禁"动作 |
| 8 | 踢号 | 0xFE `WJKillUser`：`DisconnectPlayer`（GCUserKillSend 0x07 帧踢 GS 侧）+`EXEC WZ_DISCONNECT_MEMB`（Sprotocol.cpp:1338-1346）；0x07 `GCUserKillSend` 也供 VIP 过期/重复登录 OffTrade 用（:912-934,825-828）；GUI 菜单踢人（DataServer.cpp:455-478） | 踢号载体=重复登录支 `C1 20 30`（JoinProtocol.cs:1105-1115）；0x30 账号查询→`C1 28 42` 定向通知属主服（JoinServerHost.cs:1756-1785）；原生 -5 管理 GUI 踢人语义重写无 GUI、status.json 代（手册§会话） | 旧季无对应→反向：S21 无 0xFE | 0xFE/0x07 踢号帧族 S21 原版无承载→代际删减（踢线走 C1 20 30/GS 侧自行处理）；"按账号踢人"职责在 S21 归管理 GUI（原生）/运维工具 |
| 9 | 注销/断线 | 0x05 `GJPUserClose`：ConnectionHistory "Disconnect"+删会话+`EXEC WZ_DISCONNECT_MEMB`（Sprotocol.cpp:903-910）；0x7B 失败也删会话（:1296-1297） | 0x02 下线（同行 6）；换服超时清扫只动 move 置位且 ≥30s 的记录（AccountRegistry.cs:160-162,764-838；台账 #270/#271） | 有差(低) | 注销职责同（删内存态+DISCONNECT 落库）；承载头不同（0x05 vs 0x02，台账 #287：S12 0x05=用户下线）；清扫判据 S21 已按台账改 30s 换服窗 |
| 10 | 计费 0x06 | `GCJoinBillCheckSend`：`EXEC VIPSystem_CheckAccount`→PayCode 3/4/5+EndsDays/EndTime 回帧+SetVIPData 内存（Sprotocol.cpp:936-1003）；`CheckVIPTimeProc` 每 5 分钟复查、过期 GCUserKillSend 踢（:1348-1403）；VIPServer 登录门 VIP==0 或 Type 低→回 64（:761-784） | 无 0x06 入口；无 VIPSystem_CheckAccount/付费码概念；语义最近邻=0x05 等级族：WZ_GetAccountLevel+AccountExpireDate 有效期文本（JoinServerHost.cs:1616-1655；SqlAccountRepository.cs:101） | 旧季无对应 | 计费/VIP 订阅在 S21 原版无承载证据→手册明裁"计费/VIP…不直接移植"（协议与取证手册.md:99）；归属 S21 生态=商城/EXDS 或已删 |
| 11 | VIP 购买 0xD3 | `GJReqVipAdd`：`EXEC IGC_VipAdd '%s',%d,%d`（Sprotocol.cpp:1418-1422）；台账 #274 已判：S12 走 IGC_VipAdd(账号/天数/类型)，主侧按原版 WZ_SetAccountLevel(账号/等级/到期) 三参 | 0x11 写等级：`EXEC WZ_SetAccountLevel @Account,@AccountLevel,@AccountExpireTime`（JoinProtocol.cs:876-899；JoinServerHost.cs:1706-1710；SqlAccountRepository.cs:254） | 旧季无对应 | 职责不同物：0xD3=买 VIP 时长，0x11=写账号等级+到期秒；S21 侧同 SP 族的最近亲是 WZ_SetAccountLevel（归属=账号等级体系，非计费） |
| 12 | 跨服移动 0x7A/0x7B | 0x7A `GJReqMapSvrMove`：账号空→1/服不在表→2/满员 CheckServerUserLimit→3/不在线→1/HWID 限额→3/已在移动→4，成功生成 iJoinAuthCode1-4=GetTickCount+随机、坐标/密码压 m_vecMapMove（Sprotocol.cpp:1082-1176）；0x7B `GJReqMapSvrAuth`：验四段 AuthCode+目的服码，落地 SetServerCode/回 memb_guid/bloc_code/szPassword，失败 MuLoginDeleteUser（:1178-1305）；CheckMoveTimeOut 60s 超时踢（:278-316） | 0x03 换服：严格 Cur<Max+三表限流+先回帧后写库+[68..71] 剩余秒（手册§协议速查；HandleConnectShortAsync JoinServerHost.cs:2140）；0x04 重连：16B 状态戳 `TryMatchMoveStamp`（:1510-1522，JoinProtocol.cs:810-818）；0x40 restore 建+0x48 副本/AccountIndex；清扫 30s（AccountRegistry.cs:160-162） | 有差(中) | 两段式（申请→落地鉴权）同构；票据=四段 tick vs 16B tick 状态戳、60s vs 30s 窗、回帧带密码 vs 不带——台账 #272/#273/#278/#280 已判。S21 0x40 restore 七门=原版新增 |
| 13 | 人数上报 | 0x7C `GJNotifyMaxUserCount`：iSvrCode+iMaxUserCount+iCurUserCount 三 int 只落本机 m_ServerData 表（Sprotocol.cpp:1307-1315；Sprotocol.h:451-457），供 0x7A 满员门（:544-559） | 0x20：+4 Cur/+6 Max/+8 Percent/+9 Flag→`C1 0C 40` 广播（含上报者）+≥6000ms 限频（JoinProtocol.cs:907-965；JoinServerHost.cs:1712-1750）；槽表供 0x03 门 | 有差(中) | 台账 #8/#9（三值分存 vs 曾 +6 读两遍，已拆 Cur/Max）、#282（S12 无跨服帧、S21 有 0x40 广播）；满员门职责两侧同 |
| 14 | 离线交易 0x80 | `GJReqSetOffTrade`：设 m_bOffTrade 内存态，HWID 计数排除 OffTrade 条目（Sprotocol.cpp:1405-1416,346-353） | 无对应 | 旧季无对应 | 离线交易（摆摊挂机）在 S21 无 JS 承载证据→归属 GameServer/EXDS 或已删；m_bOffTrade 只影响旧季 HWID 限额口径（台账 #275：S12 口径去重+排 OffTrade，S21 计数器） |
| 15 | 爱心活动 0x30/0x31 | `LoveHeartEventRecv`：LoveHeartCount/LoveHeartAll/LoveHeart 三表+rand()%217000 中奖（Sprotocol.cpp:1016-1075）；0x31 heart_count+1（:1077-1080） | 无对应 | 旧季无对应 | 活动道具计数在 S21 原版无承载→代际删减（S13 侧 0x30 是"已在线踢人"，撞码异义，四小服文档 §2.4 已钉） |
| 16 | HWID 限额门 | 两级：`CheckHWIDLimit_Local`(按 ServerCode 切片+该服 MaxHWIDUseCount)/`CheckHWIDLimit_Group`(按 MapSvrGroup+全局 g_MachineIDConnectionLimitPerGroup)，均排除 OffTrade（Sprotocol.cpp:336-386,839-853） | 单层门：`HasRoomFor`/`TryReserveSlot` 原子预占 HWID 名额，FreeServer/例外名单/短 HWID 不预占（AllowConnectionManager.cs:360-460；手册§会话） | 有差(中) | 台账 #275/#276/#277：S12 两级切片 vs S21 单层+原子预占+例外名单；S21 的预占=原版语义还原（防并发双占），例外名单=原生 HardwareIdExceptionList |

## 2. 结构面对照（IGCN JS 段与 DS 本体耦合 vs S21 独立进程）

| 维度 | S9.5/S12 JS 段 | S21 重写 | 判定 |
|---|---|---|---|
| 进程与绑定 | DataServer 单 exe 三角色：`g_Server[]` IOCP 槽按 `ST_JOINSERVER` 类型绑 `CLoginServerProtocol::ProtocolCore` 函数指针（ServerEngine.cpp:70-90,giocp.cpp:294）；JS 与 DS/EXDS 共享窗口消息循环、日志、DB 连接池（DataServer.cpp:145,405-407） | 独立进程，双 TCP 监听共享 `_admitGate` 容量临界区（手册§会话；JoinServerHost.cs:779-840 自有分发） | 结构差（非缺口） |
| 分发形态 | `switch(HeadCode)` 15 case + 注释死码 A0-A4（Sprotocol.cpp:519-582）；无长度白名单，帧长只靠 IOCP 读满 | 同为 switch 12 入口（0x00,01,02,03,04,05,10,11,20,30,40,50），每口先过解析器长度门（JoinProtocol.cs 各 TryParse） | 结构同族，长度门=S21 强化 |
| 数据访问 | printf 拼串 `ExecQuery("…'%s'…")` 直拼 GS 送来的字符串（Sprotocol.cpp:669,699,873,891…全段 30+ 处），防注入靠 winutil 黑名单四道（winutil.cpp:15-130）；三 CQuery 各自连接 | 全参数化 `@account/@hwid/…`（SqlAccountRepository.cs:31-254），9 仓库接口按职责分类，SafeAccountRepository 吸收已知库故障 | 结构差；旧季拼串+黑名单是注入面收窄设计，S21 参数化是代际强化 |
| 密码哈希挂载 | 哈希实现在 DataServer 目录（MD5.cpp/MD5_KEYVAL.H），JS 段直接 new WZMD5（Sprotocol.cpp:710-712） | WzMd5.cs 独立实现同一密钥表与派生（WzMd5.cs:340-357），WzMd5SelfTest 台架 | 一致（语义） |
| 状态存储 | 定长数组 `m_MuLoginUserData[45000]`+`m_MuLoginServerData[MAX_LOGIN_SERVER=401]`，用户号/槽位手推（Sprotocol.h:15-16,511-672） | AccountSession 哈希表（FNV-1a 同源语义，台账 #270）+400 槽 ServerRegistry（ServerRegistry.cs:36-60，台账 #290：MaxServers 已接线） | 结构差；45000 vs 400 槽 = 旧季上限更大，S21 原版 400 槽为准 |
| 运维面 | Win32 菜单：JS 踢人对话框、HWID 限制热重载（DataServer.cpp:348-356,455-478）；TRACE_PACKET 宏抓帧（Sprotocol.cpp:515-517） | JoinCapture 抓包/回放、status.json、MiniDump、名单热重载三表（ListReloadWatcher.cs）、--self-test/--integration-test | 我方多实现（台架） |
| 心跳与定时 | 独立线程 Sleep(1000) 发 UDP（Sprotocol.cpp:448-463）；WM_TIMER 1000ms VIP 巡检（DataServer.cpp:135） | 后台 loop 每秒 UDP+清扫（JoinServerHost.cs:2875+） | 一致（节奏同 1s） |

## 3. 旧季独有 / 我方独有

**旧季独有（判代际删减或归属他服，不要求我方补）**
- 0x06 计费查询 + CheckVIPTimeProc 5 分钟巡检 + VIPServer 登录门（result 64）→ S21 无 VIPSystem_CheckAccount 承载（手册.md:99 明裁不移植）。
- 0xD3 VIP 购买（IGC_VipAdd）→ 归属商城/EXDS 侧。
- 0x04 封号令（UPDATE bloc_code=1）与 0xFE 踢号令（0x07 帧）→ 12 入口无此头；踢线在 S21 由 C1 20 30（重复登录）/管理 GUI(-5) 承载。
- 0x80 离线交易状态 → 归属 GameServer/EXDS。
- 0x30/0x31 爱心活动三表 → 代际删减（活动已过）。
- bloc_code 0x41/0x46/0x49 细分回码 14/15/17 → S21 原版无分档。
- 标准 MD5 Type2 备选（md5_hash.cpp）→ S21 原版只有明文/WZMD5 两态。
- 旧季自身问题（只登记）：`PasswordEncryptSalt` 读入 m_Salt 全库零引用=死配置（Sprotocol.cpp:478,708）；`SpaceSyntexCheck(szAccountID)==TRUE` 作总门（:662）——通过检查才继续，等于"账号含空格即放行后续"，黑名单门排列顺序存疑；实配 PasswordEncryptType=0 明文与 WZMD5 代码路径并存。

**我方独有（判原版还原扩展或台架，不记漏实现）**
- 0x03/0x04 重连对（16B 状态戳、55 限频支）与 0x40 restore 七门（账号 CAS+HWID 预占+MEMB_STAT+bloc_code 等）= S21 原版 12 入口固有。
- 0x10 换服清理、0x11 写等级、0x30 账号查询通知、0x50 服务信息/C1 5D 50 回放、C1 06 41 离线广播 = 原版帧族。
- 双监听共享容量门、三张名单热重载（CMemScript 口径）、JoinCapture/status.json/MiniDump/self-test = 台架与取证设施。

## 4. S9.5 ↔ S12 同族小 diff

`diff` 实测（2026-11-03）：**JS 段函数级全等**。
- Sprotocol.cpp：差异仅 8 处空白行、`GetPrivateProfileString("SQL","PasswordEncryptSalt",…,"IGCDS.ini"→"DataServer.ini")`（S9.5:478 vs S12:484）、文件尾 iDev.Games 水印有无。15 个 case、全部函数体、行数差 7 行全来自空白。
- Sprotocol.h：差异仅空白行与文件尾水印（722-727）。
- 接线层：`DataServer.cpp:30-35`（IGCDS.ini）vs `eDataServer.cpp:30-35`（DataServer.ini），六键名与缺省值全同（JoinServerPort 55970/PasswordEncryptType 1/UseJoinServer 1/DataServerOnlyMode 0/UseDataServer 1/UseExDataServer 1）。
- 结论：两季可视为**同一 JS 实现**，对照时任何"S12 有而 S9.5 无"的 JS 判定都不成立；台账中 S12 锚（Sprotocol.cpp:838/1215-1255/1319 等）对 S9.5 同样成立（行号 ≈ −7 漂移）。

## 5. 给汇总岗的要点（≤10 条）

1. S9.5 与 S12 的 JS 段**函数级全等**，唯一实质 diff 是 ini 文件名（IGCDS.ini vs DataServer.ini）——两季按一份实现对照即可（§4，diff 实测）。
2. WZMD5 密钥派生三方恒等：旧季 `MakeAccountKey`=(Σchar+170)%256（Sprotocol.cpp:127-141）≡ S21 `AccountKey`=(Σchar−86)&0xFF（WzMd5.cs:342-357），同一 MD5_KEYVAL 表——账号库跨季可迁移（行 5）。
3. 旧季 15 case 里 0x06/0x30/0x31/0x80/0xD3/0x04/0xFE 七头在 S21 原版 12 入口无承载，判代际删减/归属他服（计费→商城/EXDS、封号→管理工具、离线交易→GS），不是我方漏实现（行 7/8/10/11/14/15）。
4. 登录域最大语义差=落库时机：旧季 0x01 一帧内联 WZ_CONNECT_MEMB，S21 拆到 0x03/0x04/0x40，兼容开关 LoginWritesConnectMemb 在（台账 #288；JoinServerHost.cs:1146-1172）。
5. 结果码面族差：旧季 VIP=64、HWID 封禁=5、bloc_code 分档 14/15/17；S21 原版只有 0/1/2/3（+97 BanMacInfo、restore 25、换服 55）——按语义各归各位，勿按码值直译（行 4/7）。
6. 人数上报三 int（Sprotocol.cpp:1307-1315）vs S21 两 u16+广播 C1 0C 40（JoinProtocol.cs:907-965），满员门职责两侧同（台账 #8/#9/#282）。
7. 跨服移动两段式同构：四段 GetTickCount AuthCode+60s vs 16B 状态戳+30s（台账 #272/#278/#280）；S21 0x40 restore 七门=原版新增。
8. 账号字符集：旧季黑名单（引号/空格/百分号）比 S21 原版白名单（纯 0-9A-Za-z）宽——台账 #283 判 S21 收紧属原版行为（JoinProtocol.cs:1271-1290）。
9. HWID 限额：旧季两级切片（Local/Group，Sprotocol.cpp:336-386）vs S21 原子预占+例外名单单层门（AllowConnectionManager.cs:360-460，台账 #275-277）——口径差不是缺失。
10. 旧季死配置登记：`PasswordEncryptSalt`→m_Salt 零引用（Sprotocol.cpp:478,708）；实配 PasswordEncryptType=0 明文（zMuServer IGCDS.ini:98）与 WZMD5 代码路径并存——迁库判哈希形态时以部署 ini 为准。

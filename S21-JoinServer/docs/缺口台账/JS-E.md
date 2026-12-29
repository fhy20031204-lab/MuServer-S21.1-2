# E 域取证：接入控制（AllowConectionManager / HWID 名额 / 例外名单）+ 服务器槽表 + UDP 心跳 + 会话清扫 + 限流

> ★ **现值注（2026-11-06 复核）**：本表主体与行内「主侧证据」列＝**2026-10-24 实现快照**，行号不随现树维护（读法同 [JS-A.md](JS-A.md) 订正 C-8）；对拍语义（状态列）仍是原版×重写的真值判定，**不代表缺陷仍开**。机读现值唯一承载点＝[JS-E.json](JS-E.json)：登记缺陷 **5/5 全部 `verified_fixed`、0 open**，逐条证据锚见 JSON `defects[].fix_evidence`。底部「缺陷登记」D-1..D-5 为当时修法提案，**已全部落地收口**（D-1 IP 白名单真门、D-2 人数广播自回声、D-3 清扫 DB 失败延后重试、D-4 断线抑制随记录建模、D-5 三表限流载体）；2026-11-05 又收口 `end` 关键字（E-2）与 `*` 哨兵 `-1.0f`（E-3，已据此改码）、名单热重载改判主侧自造分支（A-09）——现值见 [统一总账](../JoinServer_总览_2026-10-27.md) §二「接入/名单/发送」行。

主侧：`E:\MU单机\S20S21服务端逆向\S21-JoinServer\src`（.NET 8 重写，2026-11 树）
真值：`E:\MU单机\S20S21服务端逆向\S21\_s21_re\dumps\JoinServer\JoinServer_recovered.c`（Ghidra，行号即该文件真实行）
函数归属对照（本域用到的实名化结论）：`FUN_14000a890` @C:6966-7467 = 服侧帧分发器（case 0/1/2/3/4/5/0x10/0x11/0x20/0x30…）；`FUN_14000b0d0` @C:7468-7945 = head 0x01 登录；`FUN_14000c3f0` @C:8040-8237 = head 0x02 断线；`FUN_14000c710` @C:8238-8545 = head 0x03 ConnectShort；`FUN_14000d480` @C:8973-9354 = head 0x40/0x04 restore/connect；`FUN_140017ea0` @C:17469-17628 = `CServerManager::DelServer`；`FUN_140011680` @C:12222-12422 = IOCP 收包线程；`FUN_140019400`/18041 区 = `CSocketManager::ServerAcceptThread`。
后半区 `>=0x140010000` 中 `FUN_140010010/13830/147f0/15290/15510/166b0/172b0` 按 signature + 首 20 行定性为 STL/CRT 机制（节点分配、树再平衡、locale、异常），归 E-39 一句带过。

| # | 对照项（职责/支路） | 原版证据 | 主侧证据 | 状态 | 缺口 | 判定理由 | 影响 |
|---|---|---|---|---|---|---|---|
| E-01 | ADD：新 HWID 建节点并写首行 `[ADD][+]` | FUN_140005070 @ C:3234-3381（日志 C:3380-3381，计数实参为字面 1） | AllowConnectionManager.cs:225-231 | 一致 | — | 主侧建节点→写账号行→计数=1，与原生新节点路径逐字段同型；日志字段同 | 无 |
| E-02 | ADD：既有节点先自增计数、再查账号 `[ADD][=]` | FUN_140005070 @ C:3414（`+0x50 += 1`）→ 3415-3450（内层树查找）→ 3500（插入）→ 3541 | AllowConnectionManager.cs:233-242 | 一致 | — | 计数在账号查找之前自增 ⇒ 重复账号仍抬计数，主侧同序同效 | 无 |
| E-03 | ADD：账号已存在的 `[ADD][=][ERROR INFO != NULL]`（只记日志、不再插行、计数已抬） | FUN_140005070 @ C:3467-3483 | AllowConnectionManager.cs:236-239 | 一致 | — | 原生命中后直接走清理段（不插行），计数保留已增值；主侧同 | 无 |
| E-04 | ADD guard：目标服 type==1（FreeServer）静默 return，且在进锁之前 | FUN_140005070 @ C:3160-3178（DAT_1483257a0 查找后 `+0x24==1` → LAB_140005999） | AllowConnectionManager.cs:217-220 | 一致 | — | 主侧同样先判 type==1 直接 null，未取锁、不计数 | 无 |
| E-05 | ADD guard：HWID 长度 < 4 静默 return | FUN_140005070 @ C:3177-3178（`FUN_14001d648(param_2) < 4`） | AllowConnectionManager.cs:217 | 一致 | — | 同一长度门 | 无 |
| E-06 | ADD 自身不含名额判定（无 limit 参数、返回 void），门在调用方 | FUN_140005070 @ C:3088 签名；门见 FUN_14000c710 @ C:8531-8533、FUN_14000d480 @ C:9198-9199 | AllowConnectionManager.cs:207-220 | 一致 | — | 主侧把门独立为 `HasRoomFor`，ADD 不查门 ⇒ 结构同构 | 无 |
| E-07 | DEL：`[DEL][OK][AccountInfo]` 删单行 | FUN_140005b70 @ C:3989-4025（日志 3997-3999，计数已在 3883 递减） | AllowConnectionManager.cs:298-303 | 一致 | — | 计数先减、行后删、日志带减后值；主侧同序 | 无 |
| E-08 | DEL：HWID 节点不存在 `[DEL][NO][Info]`（不动计数） | FUN_140005b70 @ C:3854-3861 | AllowConnectionManager.cs:286-289 | 一致 | — | 原生在 `plVar25==end` 分支直接出日志、不递减；主侧同 | 无 |
| E-09 | DEL：账号行不存在 `[DEL][NO][AccountInfo]`（计数仍已减 ⇒ 悬空递减） | FUN_140005b70 @ C:4029-4039 | AllowConnectionManager.cs:291-300 | 一致 | — | 主侧保留原生"先减后删行"的悬空递减语义，未顺手修正 ⇒ 复刻正确 | 无 |
| E-10 | DEL：计数 < 1 ⇒ 整节点抹除 `[DELALL][OK][AccountInfo]`（不再单删行） | FUN_140005b70 @ C:3884-3927 | AllowConnectionManager.cs:291-296 | 一致 | — | 原生抹整外层节点（内层随节点释放），日志字段 HWID/ConectionCount/Account；主侧同 | 无 |
| E-11 | 支路 `[DEL][OK][Info]` 是否存在 | 全文件日志字面串枚举：`AllowConectionManager` 命中仅 12 条（C:3380/3481/3541/3859/3892/3998/4037/4202/4277/4288/4358/4388） | — | 一致 | — | 原版不存在 `[DEL][OK][Info]` 这条支路，主侧无需对应；"13 条支路"清单本身有误 | 见 §订正 C-1 |
| E-12 | DELS：按 ServerCode 走全表删行（内层 elem+0x60 匹配） | FUN_140006480 @ C:4339-4383 | AllowConnectionManager.cs:312-325 | 一致 | — | 原生遍历所有 HWID 节点、命中即减计数删行；主侧同语义（快照遍历） | 无 |
| E-13 | DELSALL：删行后计数 ≤0 ⇒ 抹节点 | FUN_140006480 @ C:4383-4427（日志 4387-4389，字段止于 ConectionCount） | AllowConnectionManager.cs:327-331 | 一致 | — | 主侧条件 `<=0`、日志不带 Account，与原生完全同型 | 无 |
| E-14 | CHANGE：只改写既有行的 ServerCode（elem+0x60），不插入不删除 | FUN_1400060d0 @ C:4266-4280（写 4268、日志 4277） | AllowConnectionManager.cs:250-268 | 一致 | — | 主侧字典索引写值、无插入路径 | 无 |
| E-15 | CHANGE：两级未找到 `[NO][Info]` / `[NO][Info ACC]`，且**无** type/长度 guard | FUN_1400060d0 @ C:4127（进锁即开头，无前置门）、4196-4204、4283-4296 | AllowConnectionManager.cs:256-264 | 一致 | — | 原生 CHANGE 与 ADD/DEL 不同，不查服表类型也不查长度；主侧 Change 同样无 guard | 无 |
| E-16 | 12 条支路的触发点映射（谁调哪个族） | 调用点全集：DEL←head0x02 C:8190、DEL←清扫 C:651、DEL/CHANGE/ADD←head0x03 C:8465/8470/8533、CHANGE←head0x10 C:7262、门+ADD←restore C:9198/9335、DELS←DelServer C:17597 | JoinServerHost.cs:652(DEL)、1254+AllowConnectionManager.cs:344-379(0x03 树)、872(0x10 CHANGE)、1046+1130(门+ADD)、1393(清扫 DEL)、269/168(DELs) | 一致 | — | 12/12 支路在主侧均有可达触发点；0x10=CHANGE、0x03 四向树与 Q5 定案一致 | 无 |
| E-17 | 数据结构：外层 `unordered_map<HWID,node>`（FNV-1a 0xcbf29…、桶表 DAT_148325778、size 148325770）+ 内层 `map<大写账号, elem+0x60 服码>` + node+0x50 计数 | FUN_140005070 @ C:3217-3224,3414-3419；FUN_140005b70 @ C:3837-3846；FUN_140006480 @ C:4343-4346 | AllowConnectionManager.cs:94-104（Dictionary + HardwareNode.ConnectionCount/Accounts） | 一致 | — | 主侧以单层锁 + 两级字典复刻"HWID→计数→账号集合"；结构等价即一致 | 无 |
| E-18 | 日志承载字段集（HWID/ConectionCount/Account/ServerCode/LastServerCode）逐族 | C:3380(3 字段)/3859(2)/3892(3)/3998(3)/4037(3)/4202·4277·4288(4)/4358(3)/4388(2) | AllowConnectionManager.cs:230-330（同字段集，含 DEL[NO]Info 只 2 字段、DELSALL 只 2 字段） | 一致 | — | 字段集与省略规则逐条对齐 | 无 |
| E-19 | HWID 计数增减点全集（+0x50） | 增：C:3381 新节点=1、C:3414；减：C:3883(DEL)、C:4347(DELS)。全库无其它写点 | AllowConnectionManager.cs:229,235 / 291,323；读侧 172-199 | 一致 | — | 主侧增减点与原生一一对应，读辅助方法不改表 | 无 |
| E-20 | 名额上限来源 = `AllowConectionManagerList` section 0 → DAT_1483257C0（唯一写者是载入器） | 门读点 FUN_14000c710 @ C:8532、FUN_14000d480 @ C:9199 | AllowConnectionManager.cs:111-128,144 + JoinServerHost.cs:48-53（`defaultLimit` 传 0） | 一致 | — | 主侧无内建默认值、缺文件即 0 ⇒ 全拒，与原生"BSS 起 0、只有载入器写"同向；解析器归 A 域 | 无 |
| E-21 | 超限的失败方向（回哪个状态、关不关 socket） | 0x03：C:8530-8535 → LAB_14000c8c6 C:8392-8396（状态字段置 0，仍发 0x48 应答，不关 socket）；0x40：C:9198-9199 → LAB_14000dbdb C:9348-9350（`local_12a=0x19`=25） | JoinServerHost.cs:1260-1264（ConnectShortFailed=0）/ 1046-1050（RestoreFailed=25），两处均不 Dispose | 一致 | — | 门位置、失败码、"应答但不断链"三点一致 | 无 |
| E-22 | HardwareIdExceptionList 豁免语义 = 计数按 0（不累计），非"一律放行" | FUN_140006730 @ C:4514-4577：命中 DAT_1483257b0 即跳过查表，落到 C:4646 `return 0` | AllowConnectionManager.cs:163-183 | 一致 | — | 主侧 `CountForLimit` 对豁免 HWID 返回 0 ⇒ 门恒开；不是旁路判定。语义差别判定完成 | 无 |
| E-23 | 例外名单匹配方式：大小写敏感的精确串比较（树比较 FUN_14001d61e，不做 case folding） | FUN_140006730 @ C:4518-4570 | HardwareIdExceptionList.cs:14,52-59（`StringComparer.Ordinal`） | 一致 | — | 主侧 Ordinal + 精确；原生同样按原串比较（HWID 不折叠大小写） | 无 |
| E-24 | ServerCode→Type 表（0=ServerLimit / 1=FreeServer；查不到按 0 参与门） | 查找点 C:3160-3176（ADD）、C:8425-8462（0x03）、C:9181-9198（restore，未命中视为 0） | AllowConnectionManager.cs:130-140,161 | 一致 | — | 主侧 `TryGetValue ? type : 0` 复刻"未配置=受限"方向 | 无 |
| E-25 | AllowableIpList 准入判定**是否被真正接入**（服侧连接的闸门） | ServerAcceptThread 区 C:18020-18042：可见路径只按槽位可用性分配，未见 IP 集合比较（条件过程为未解析 thunk，见 E-26） | JoinServerHost.cs:21,54,80；`IsAllowed` 仅出现在 AccessListSelfTest.cs:139-146 | **缺失** | **P1** | 主侧把 fail-closed 的门做完了数据结构和自测，却在 accept/注册路径上从未调用 ⇒ 门为死代码：任意对端可注册服表槽位、抢 400 槽、伪造人数广播与账号迁移 | 见缺陷 D-1 |
| E-26 | 原版 IP 门的 fail-open/fail-closed 方向 | 原版 accept 走未解析指针 `(*PTR_LAB_14001f0c8)(…)` @ C:18039、槽初始化 `func_0x000140017d50` @ C:18042 | AllowConnectionManager.cs:51（空表/缺文件一律拒绝） | 证据不足 | — | 判定方向需要 WSAAccept 条件回调体（该 thunk 在本 dump 未反出）或 `AllowableIpList.txt` 载入函数的运行期取值；主侧当前取 fail-closed，与主侧注释自陈的原版语义一致但未经真值实锤 | 见 §剩余证据缺口 G-2 |
| E-27 | AllowConectionManagerList 的判定职责（section0 上限 + section1 服型） | 消费点见 C:8532、9199（上限）与 3160/8442/9181（服型） | AllowConnectionManager.cs:108-161 | 一致 | — | 判定面（谁被门、门多少）两侧同构；文件解析面归 A 域 | 无 |
| E-28 | BanMacInfo HWID 封禁：查询点、命中动作、参数化 | FUN_14000b0d0（head 0x01）@ C:7927-7932（`SQLBindParameter(...,1,1,1)` + `SELECT Account FROM BanMacInfo WHERE HardwareId=?`），命中 → C:7937 `local_1ea=0x61`(97)，经 C:7938-7941 正常应答 | SqlAccountRepository.cs:31-37（`HardwareId=@hwid` 参数化）+ JoinServerHost.cs:527-530（LoginHardwareBanned=0x61，JoinProtocol.cs:40） | 一致 | — | 同一调用点（登录 head 0x01）、同一命中码 97、同样参数化、同样"拒绝但仍回包不静默断链" | 无 |
| E-29 | ServerManager 注册路径与 `[ServerManager][%d] ServerInfo (%s) (%d) (%d)` | FUN_14000a890 case 0 @ C:7113；槽表 DAT_144308198（步长 0x88，服码 +0x34/0x1cc） | JoinServerHost.cs:381-424（应答先行、注册、日志 419）+ ServerRegistry.cs:74-86 | 一致 | — | 字段来源（名/端口/服码取自注册帧）与日志三元组一致 | 无 |
| E-30 | 400 定长槽表 + 满槽时对第 401 台的动作 | ServerAcceptThread 槽扫描 C:17999-18035；无槽可分配 → `break` → C:18076 `closesocket(新 socket)` | ServerRegistry.cs:74-86（新槽且已满 ⇒ false）+ JoinServerHost.cs:398-415（`connection.Client.Dispose()`） | 一致 | — | "满表 ⇒ 新连接被丢弃、不入表、不可寻址"在两侧同构；JS 原版取证完成（非引用 S13） | 无 |
| E-31 | 10s 静默槽回收 / 借槽（`GetTickCount()-slot+0x1d0 > 10000` 取最陈旧槽复用） | C:17994-18015（选择 uVar11 = 超时最久的槽），18054-18064（WSARecv 失败 → DelServer） | JoinServerHost.cs:206-279（仅靠 TCP 读到 0 / 异常触发收尾），无静默超时 | 有差 | P2 | 主侧无"半死连接 10s 回收"，僵尸 GS 保活会长期占用 400 槽之一；原版靠 tick 判定强制借槽 | 满表 + 僵尸连接场景下主侧容量被虚占 |
| E-32 | 服表字段来源（服码/IP/端口/当前人数/最大人数）与槽身份绑定 | 服码 C:8169/8400-8402 用 `(&DAT_1443081cc)[slot*0x44]` 与请求比对；人数 C:7310-7311 写 slot 的 Cur/Max | ServerRegistry.cs:59-60,97-105；JoinServerHost.cs:1169-1170,1212 | 一致 | — | 主侧"记录服码取自本连接注册槽"与原版一致，含未知服码拒绝迁移 | 无 |
| E-33 | `C1 0C 40` 人数广播的对象集合 | case 0x20 C:7316-7331：遍历 0..399，条件仅"槽在服 + `short 字段 != DAT_1402f7e60`"，**不按槽号排除发送者** ⇒ 上报方也收到自己的人数包 | JoinServerHost.cs:920-926：`SendToAllAsync(packet, exceptSlot: connection.Id)` 排除自己 | 有差 | P2 | 主侧少收一份自身回显；对不依赖自回声的 GS 无碍，但与原版可见行为分叉。另：原版的 `!= DAT_1402f7e60` 过滤器在主侧不存在（见 G-1） | 自回声语义分叉；若 GS 以自身 0C40 校正本地计数则主侧少一路输入 |
| E-34 | 广播侧 6000ms（0x1770）限流是否真在原版存在 | C:7314-7315 `if (5999 < GetTickCount() - slot+0x1e0)`，且 Cur/Max 的落表（7310-7313）在限流判定**之前** | JoinServerHost.cs:912-918（先 UpdateUserCount 再 6s 门） | 一致 | — | Q2 关注点实锤：限流只管广播、不管计数；主侧同序同窗 | 无 |
| E-35 | ConnectShort 请求侧限流（`algn_1402F7E68[4*req[53]]`）的真实形态 | C:8405-8423：`req+0x34==1` 开启；索引 `req+0x35*4`；三表 DAT_1402f7e68(窗口秒)/e70(窗内计数上限)/e78(计数复位窗)；超限 ⇒ `local_1dd=0x37`(55) + `local_1c4=剩余秒`，随后写回记录的 tick/counter | JoinServerHost.cs:1229-1245（单值 `ConnectShortRateLimitMs`，默认 0=关闭 JoinServer.ini:50）、1268（时间戳挂 TCP 连接）；状态 55 见 JoinProtocol.cs:85 | 有差 | P2 | 原版是**按账号记录、按档位、计数型令牌窗**（超限回 55 + 重试秒）；主侧退化为"每连接一个全局毫秒窗、默认关闭、无档位无计数"。状态码 55 已对齐，结构与键（账号记录 vs 连接）不对齐 | 生产档位配置在主侧不可表达；限流主键随 TCP 连接漂移 |
| E-36 | UDP 心跳：原版 JS 是否真发 UDP 到 CS | 全 dump winsock 导入仅 `socket/send/closesocket/inet_ntoa/WSAGetLastError`；唯一 socket 调用 `socket(2,1,0)` = AF_INET+**SOCK_STREAM** @ C:6451（FUN_140008880 @C:6443-6457）；无 sendto/recvfrom/bind/SOCK_DGRAM/SetTimer/winmm/CreateThread 导入；服侧存活靠 IOCP + 10s 静默回收（C:17994-18015） | JoinServerHost.cs:35,73,1453-1472（UdpStatusLoopAsync）+ JoinServerOptions.cs:9-11,108 + JoinServer.ini:7-8,43-45 | 有差 | 不算缺口（我方新增） | 原版**不发** UDP。主侧三键 + UDP 环是我方为 ConnectServer 在线门新增的跨端设计，不构成复刻缺口；但主侧把它写成"原版行为"是错的（见订正 C-2/C-3） | 行为上多一条对外 UDP 出流；判定 E-36 为功能面"新增"而非"缺失" |
| E-37 | 会话清扫判据 | FUN_140002540 @ C:636-638：`record+0xBA != 0` 且 `GetTickCount()-record+0xBC >= 30000`；全函数无第二条时间分支（无 10 分钟兜底） | AccountRegistry.cs:95,447-468（MoveFlag + MovedUtc + 30000ms）+ JoinServerHost.cs:1344-1358 | 一致 | — | Q7 定案在当前树仍成立：只清"换服标志置位且 >30s"，闲置玩家永不被清 | 无 |
| E-38 | 清扫触发时机 | FUN_140002540 @ C:620-692 **在 dump 内 0 个调用点**（仅定义），无 Sleep/SetTimer/CreateThread 导入 ⇒ 由未恢复的 housekeeping 线程以函数指针驱动 | JoinServerHost.cs:1342-1366（PeriodicTimer 5s） | 证据不足 | — | 周期常量无法静态取证（缺"调用 FUN_140002540 的驱动线程体 / 其 Sleep 间隔"，见 G-3）；判据与副作用一致，周期不判差异 | 无法判定主侧 5s 是否比原版更勤/更疏 |
| E-39 | 清扫副作用与**次序** | 原生次序：日志 C:642-644 → `EXEC WZ_DISCONNECT_MEMB '%s'×4` C:645-646 → 通知所属服 FUN_14000dc30 C:649-650 → DEL（清 HWID 名额）C:651 → 摘表+释放 C:669-685 | JoinServerHost.cs:1353（CleanupMovedRecords **先摘表**）→ 1379-1450（日志→DEL→DisconnectMemberAsync→owner push）；WZ_DISCONNECT_MEMB 参数化见 SqlAccountRepository.cs | 有差 | P3 | 副作用集合两侧一致（写库、通知服、清 HWID 名额、摘在线表），但主侧把摘表提前：DB 写失败时记录已消失 ⇒ 该账号的 disconnect 落库不会重试；原版保留记录待下一轮重扫 ⇒ 至少一次成功语义 | DB 抖动时丢一次 WZ_DISCONNECT_MEMB（原版不丢） |
| E-40 | 原版清扫/WZ_DISCONNECT_MEMB 的 SQL 形态（是否注入面） | C:645-646、C:8183-8184、C:17549-17550 均为 `\'%s\'` 串接；仅 BanMacInfo 走 SQLBindParameter（C:7927） | SqlAccountRepository.cs:31-37（参数化）及同文件其它 EXEC 调用 | 加严 | 不复刻 | 主侧对同一职责改用参数化/存储过程调用 ⇒ 比原版更严格，属安全增强非功能缺口 | 需确认 EXEC 调用参数化后行为等价（存储过程名与参数顺序一致即可） |
| E-41 | 账号总量上限门（`MaxAccountCount`，实测 9999 ⇒ status 25）及**门序** | FUN_14000d480 @ C:9198-9199（先 HWID 名额门）→ C:9200-9203（`DAT_1402f7db0 <= DAT_14002c148`，取 map size 于 CS 内）→ 失败同为 LAB_14000dbdb(25) | JoinServerHost.cs:1046-1050（HasRoomFor）→ 1056-1061（`stateCount >= MaxAccountCount`）+ JoinServerOptions.cs:53,143（9999） | 一致 | — | 主侧两门的**先后顺序**与两侧失败都回 25 完全一致；计数口径同为"状态表条目数"（ConnectedCount） | 无 |
| E-42 | head 0x02 的重复断线抑制（`cStack_5e` 标志 + 30s） | C:8173-8174：标志为 0 或 `tick - record+0x5c > 29999` 才执行断线（写库→通知服 0x28 包→DEL） | JoinServerHost.cs:613-665（`_lastDisconnectUtc` 按账号、OrdinalIgnoreCase，C:28；640 比较 DisconnectRateLimitMs=30000）+ 652 | 有差 | P2 | 时间门槛一致（30s）；但主侧把标志+时间戳存到独立的账号字典（大小写不敏感）而非状态记录字段，且不随记录生命周期清理 ⇒ 同名账号断线后再登录仍可能被 30s 门吞掉，与原版"标志写在记录里、随登录/清扫重置"不同 | 重复登录/换服后 30s 内的合法断线可能不落库、不清名额 |
| E-43 | 后半区 STL/CRT 机制簇（换代非业务） | FUN_140010010/13830/147f0/15290/15510/166b0/172b0/1e180（容器节点、递归释放、locale 锁）+ 同簇小工具 FUN_140006990/6b30/6eb0/6f90/7020/70a0/7390/73f0/74a0（map 插入/擦除、string 赋值、桶查找） | C# 用 BCL 容器与锁直接承担；JoinServerHost.cs:164-172（停机时 DeleteByServerCode，等价于原版 `FUN_14001e180` @C:20648-20661 的退出清理） | 一致 | — | 这些函数只承担容器/内存机制，无业务判定 ⇒ 换代即等价；退出清理职责主侧以 DeleteByServerCode+Drain 覆盖 | 无 |

## 缺陷登记

### D-1（E-25，P1）AllowableIpList 门为死代码
- **触发条件**：任何 TCP 对端连到 JS 监听端口并发送注册帧（head 0x00），无需在 `AllowableIpList.txt` 内。
- **现状**：`JoinServerHost.cs:21/54/80` 只 Load + 计数打印；`IpAllowList.IsAllowed`（`AllowConnectionManager.cs:51`）仅被 `AccessListSelfTest.cs:139-146` 调用；accept/注册路径（`JoinServerHost.cs:187-204, 381-424`）没有任何判定分支。主侧注释（`AllowConnectionManager.cs:5-12`）自陈"原生条件是 fail-closed、空表拒绝一切对端"，即主侧**打算**复刻却没接上。
- **修法**：在 `HandleRegistrationAsync` 写服表之前（`JoinServerHost.cs:398` 之前）对 `connection.RemoteAddress` 的**地址部分**做 `_ipAllowList.IsAllowed(...)` 判定，未通过则记 `[ServerManager][{id}] peer not in AllowableIpList` 并 `connection.Client.Dispose()`；同一条判定也应约束 0x50 转发（`HandleServerInfoUpdate`）。判定语义（fail-closed）保持 `AllowConnectionManager.cs:51` 不变。
- **验证**：`IntegrationSelfTest` 增加两例——(a) 列表含 127.0.0.1 时注册成功且 `[ServerManager]…ServerInfo` 落日志；(b) 列表为空/缺文件时注册帧被丢弃、`ServerRegistry.Count==0`、连接被关闭。手工验证：临时把 `AllowableIpList.txt` 置 `0/end`，用 GS 连接应连不上。

### D-2（E-33，P2）人数广播排除了发送者
- **触发条件**：GS 每 6s 的 0x20 上报之后。
- **现状**：原版 `C:7316-7331` 遍历 400 槽按连接有效性过滤，不排除自身槽 ⇒ 上报方也会收到自己的 `C1 0C 40`；主侧 `JoinServerHost.cs:926` 用 `exceptSlot: connection.Id`。
- **修法**：改为 `await SendToAllAsync(packet)`（保留 6s 门），或在 `SendToAllAsync` 增加 `includeSender` 开关并在此传 true。同时按需补上原版的 `!= DAT_1402f7e60` 服码过滤（取到运行期值后，见 G-1）。
- **验证**：抓包比对同一次 0x20 上报后，上报连接是否收到一帧 `C1 0C 40`；`JoinCapture` 日志应出现 `direction=send conn=<自身>`。

### D-3（E-39，P3）清扫先摘表后写库，失败不重试
- **触发条件**：DB 不可用/超时时正好有 move-flag >30s 的记录。
- **现状**：`AccountRegistry.cs:461` 在返回过期清单时已 `TryRemove`；`JoinServerHost.cs:1405-1417` 随后 `DisconnectMemberAsync` 抛错只 Warn ⇒ 该次 `WZ_DISCONNECT_MEMB` 永久丢失，且 HWID 名额已先被 `_connections.Delete`（1393）释放。原版 `C:642-685` 是先做副作用、最后才摘表，失败即下一轮重扫。
- **修法**：`CleanupMovedRecords` 改为"只枚举返回、不摘表"，由 `CleanupSessionAsync` 在副作用成功后调用 `AccountRegistry` 的条件摘除（按 Generation 比较，避免误删新记录）。
- **验证**：注入 repository 抛错的自测例，断言记录仍在表内、下一轮 5s tick 重试并最终摘除；断言 HWID 计数在重试成功前不被二次递减。

### D-4（E-42，P2）0x02 断线抑制的存储位置与大小写口径
- **触发条件**：账号在 30s 内断线→重新登录→再次断线（或同名不同大小写账号）。
- **现状**：`JoinServerHost.cs:28` 的 `_lastDisconnectUtc` 是独立字典、`OrdinalIgnoreCase`，不随 `AccountSession` 生命周期清理；原版把标志+tick 存在状态记录内（`record+0xBA/0xBC`，`C:8173-8174`）。
- **修法**：把 `DisconnectFlag/DisconnectTick` 并入 `AccountSession`（与 `MoveFlag/MovedUtc` 同构，对应 record+0xBA/0xBC），登录/换服时按原版语义重置；字典 `_lastDisconnectUtc` 移除。
- **验证**：自测：0x02 → 0x04（重新登录）→ 0x02，应两次都执行写库+DEL；原版字典实现下第二次会被 30s 门吞。

### D-5（E-35，P2）ConnectShort 限流退化
- **触发条件**：`ConnectShortRateLimitMs>0` 且 `req[0x34]==1`。
- **现状**：主侧只有单一毫秒值 + 每连接时间戳；原版是"记录内的 tick+counter、按 `req[0x35]` 档位索引三张表（窗口秒/窗内上限/复位窗）、超限回 55 并携带剩余秒数"。
- **修法**：在 `AccountSession` 增 `LastConnectShortTick`/`ConnectShortCount`，把 `ConnectShortRateLimitMs` 换成 `Profile → (WindowSec, MaxCount, ResetSec)` 表（键取 `req[0x35]`），应答里填剩余秒（`JoinProtocol` 已支持 status 55）；`algn_1402F7E68` 运行期取值抓到前保持默认 0=关闭。
- **验证**：同档位连续请求 N+1 次，第 N+1 次应 status 55 且剩余秒正确；跨连接同账号仍受限（回归原版键）。

## 对既有文档的订正

- **C-1**（本任务书 §1 / 三季规格）：**"原版一共 13 条支路"不成立，实为 12 条**。`JoinServer_recovered.c` 内 `AllowConectionManager` 字面串命中 12 处（C:3380,3481,3541,3859,3892,3998,4037,4202,4277,4288,4358,4388），**不存在 `[DEL][OK][Info]`**；DEL 族只有 `[DEL][NO][Info]` / `[DEL][OK][AccountInfo]` / `[DEL][NO][AccountInfo]` / `[DELALL][OK][AccountInfo]` 四条。主侧 `AllowConnectionManager.cs` 覆盖 12/12。
- **C-2**（`JoinServerHost.cs:1455-1458` 注释 + `JoinProtocol.BuildUdpStatusPacket` 断言）：**"原版 UDP 走自己的 8 字节帧 C1 08 02 + load u32（head 0x02）"在真值里不成立**。原版的 head 0x02 是**服侧 TCP 帧**（分发器 `FUN_14000a890 @C:7193-7195` → `FUN_14000c3f0`，即"账号断线"处理），不是 UDP；且全 dump 无 `sendto/recvfrom/bind/SOCK_DGRAM`，唯一 `socket()` 是 `socket(2,1,0)`（SOCK_STREAM，C:6451）。该 UDP 出流应标注为**我方新增（ConnectServer 在线门对接）**，不可写成"原版行为"。
- **C-3**（`JoinServer.ini:43` 注释"原版实测 1 s（SetTimer 0x65/0x3E8）"）：本 dump **0 处 SetTimer/winmm/user32 导入**，无法支撑该断言；周期结论应撤回或改标"来头不明的旧文档/抓包推断"。
- **C-4**（旧账 `S21-JoinServer\docs\JoinServer_现状总账_2026-09-16.md §3.2`）：`sub_140006730(HWID) >= dword_1483257C0` 的**门存在性、失败码与门序经当前伪码复核成立**（比较点 C:8532、C:9199；函数实名 `FUN_140006730`），但两点要改：① 上限不是"实测常量 10"，而是 `AllowConectionManagerList` section 0 的配置值，缺文件即 0（全拒）；② 同节"限流表 `algn_1402F7E68[4*req[53]]`"复核为真（C:8408-8413），但形态是**三张表**（e68 窗口秒 / e70 窗内计数上限 / e78 复位窗）+ 记录内 tick/counter 的计数型令牌窗，旧文档只描述成单一时间窗，主侧据此实现成了"每连接一个全局 ms" ⇒ 见 D-5。
- **C-5**（`_三季逐函数对比\03-进度与续跑.md` 关于 401 台处置的 S13 结论）**不可移植到 JS**：本 dump 的服侧满表动作已在 JS 自身取证（`C:17994-18035` 选槽失败 → `C:18076 closesocket`），与 `ServerRegistry.cs:74-86` 一致；引用时应去掉 S13 出处。
- **C-6**（主侧注释里对原生函数的旧命名 `sub_140005070/60D0/5B70/6480/6730/C710/04110/04C40`）：本 dump 实名规则是 `FUN_…`（小写十六进制），且 `sub_140004110`/`sub_140004C40` 两个"载入器"在本 dump 内**无同名函数、无 `AllowableIpList.txt` 字符串**；引用需改标"来自 A 域/旧季结论，本 dump 未复核"。

## 剩余证据缺口

- **G-1**：`DAT_1402f7e60`（人数广播与 DelServer 广播共用的 `short` 过滤器，C:7327 / C:17604）在全 dump 内**只有读、没有写点** ⇒ 运行期取值/来源（ini？常量段？）未抓，无法判定主侧是否缺一个"排除某服码"的过滤分支。需要：该全局的写入点函数，或运行期内存快照。
- **G-2**：`AllowableIpList` 门的判定方向（E-26）。需要 `WSAAccept` 条件回调体（C:18039 处未解析的 `PTR_LAB_14001f0c8`）与槽初始化函数 `func_0x000140017d50`（C:18042）的反编译，或 `AllowableIpList.txt` 文件名/载入器在整二进制字符串表里的定位（本 dump 与 `intel_deep/protocol_strings.txt` 均 0 命中）。
- **G-3**：会话清扫的**触发周期与驱动者**（E-38）。`FUN_140002540` 在 dump 内 0 调用点，且 dump 未反出 housekeeping 线程体；需要"引用 0x140002540 的数据段 xref（定时器/线程表）"或该线程的 Sleep 间隔。
- **G-4**：`algn_1402F7E68 / DAT_1402f7e70 / DAT_1402f7e78` 三张限流表的**条目数与取值**（E-35 档位），以及 `DAT_1402f7db0`（=9999 的来源）与 `DAT_1483257c0`（名额上限）的运行期实测值——静态只能证机制、不能证数值。
- **G-5**：JS↔CS 的可见性链路（E-36 后半）。本 dump 无 `connect()`/UDP 出流 ⇒ "ConnectServer 如何得知 JS 在线"在 JS 侧无对应实现证据；需要 ConnectServer dump 里"收到 JS 心跳"的实际帧来源（谁发的、走的哪条 TCP/UDP 路径），才能定性主侧 UDP 是否为跨端必需。

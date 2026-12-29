# EXDataServer 多季功能结构对比 · 一册（2026-11-03）

> **本册是什么**：S21-EXDataServer（.NET 重写）× S9.5 / S12 / S13 / S16（`E:\IGCN S21` 语料）的逐函数功能结构对比，2026-11-03 由 5 个功能面并行完成。原 00-总览 + F1..F5 + 作业规范 7 份已合并为本册；机读判定（273 条 verdicts）在 [evidence/exds-multiseason-20261103/](evidence/exds-multiseason-20261103/) 的 F1..F5.json。
> **本册不是什么**：不承载修复状态——缺陷现值唯一权威在 [现状总账](EXDataServer_现状总账_2026-10-25.md) §二（EX-M01..M08 已镜像过去）；字节合同与原生锚见 [技术手册](EXDataServer_协议与持久化手册.md)。
> **判定依据**：主侧合同 = S21 原生伪码（`ida_pseudo/EXDataServer_pseudo/shard_000..008.json`，仲裁锚）；对旧季判定只看整体功能与结构，**码值（head/sub/码号/常量）与寄存器值全程不作为对应依据**。判定枚举 `一致 / 有差 / 我们多实现 / 旧季无对应 / 证据不足`，四条防误报硬规则（码值不同≠差异 · 跨代帧长≠缺字段 · 旧季自身 bug 不作判据 · 寄存器/语句顺序微调≠差异）继承 `_三季逐函数对比/01-对比规范.md`。`我们多实现` 只用于旧季与 S21 原生都没有的职责（.NET 宿主、自检台架、事务补偿）；主侧**有意强于原生**的偏离（钱包事务回滚等）标「有意偏离」不判 `有差`。

## 一、结果矩阵

| 面 | 函数 | 一致 | 有差 | 我们多实现 | 旧季无对应 | defects |
|---|---:|---:|---:|---:|---:|---:|
| F1 好友/邮件/聊天桥 | 71 | 67 | 3 | 1 | 0 | 2 |
| F2 接入/注册/生命周期 | 25 | 13 | 8 | 0 | 4 | 1 |
| F3 队伍匹配（0xA4 族） | 71 | 39 | 9 | 0 | 23 | 4 |
| F4 个人商店（0x7C 族）与钱包 | 77 | 62 | 3 | 12 | 0 | 2 |
| F5 配置/日志/SQL 对象/自检台架 | 29 | 13 | 2 | 14 | 0 | 1 |
| **合计** | **273** | **194** | **25** | **27** | **27** | **10**（高1 中4 低5） |

`有差` 的构成：全部以 S21 原生伪码为仲裁锚；对旧季的差均为世代演进方向（主侧随原生），不构成主侧改动项——真正的主侧实差见 §二。

## 二、本轮新发现的主侧实差（EX-M01..M08，已镜像 [现状总账](EXDataServer_现状总账_2026-10-25.md) §二）

| 编号 | 严重度 | 位置 | 缺陷 |
|---|---|---|---|
| EX-M01 | **高** | `EXDataServerHost.Party.cs:1063` | 0xA4/06 flag=0 解散腿按 `FindByMember(成员名)` 找队：**任一成员请求即可解散全队**（原生 10A80 按节点 +96 队长名找队，非队长回 -1）；且缺原生队长腿的「在线等待者逐行删+通知」（10A80:120-160，经 145D0 枚举、上限10） |
| EX-M02 | 中 | `EXDataServerHost.Party.cs:1053` | 0xA4/06 flag=1 退等待腿只有删等待行+内存移除；原生 10A80:45-61 还有 F190 式名册移除（清槽+人数-1+`DELETE PartyRenewalMemberList`）+`WZ_UpdatePartyMatchingMemberCount`+FB90 快照 |
| EX-M03 | 中 | `EXDataServerHost.Shop.cs:178、:1186` | 0x7C/01、0x7C/10 槽位 `(int)` 截断可为负，`AsSpan(负起点)` 抛异常逃出逐帧过滤器 → **连接静默断开**（原生同输入是栈越界读垃圾后照答「Slot Dont Used」）；修法：uint 先与 `SlotCount` 比较再截 int |
| EX-M04 | 中 | `ExProtocol.cs:605/616` | 好友族名字读写 `Encoding.ASCII`：非 ASCII 角色名（外部输入）解码成 `'?'` 后，名册/查找/SQL 名匹配全链路失真。旧季三季均为裸字节搬运；S20 台账行 39/53 同款已在 S20-GameServer/JoinServer 改 GBK，本服未修 |
| EX-M05 | 低 | `EXDataServerHost.Wallet.cs:78` | `checked(-(int)gross)` 对 >2^31 块价在 0x7C/05 收养腿抛 OverflowException 逃出过滤器；原生按 64 位比较走溢出 verdict |
| EX-M06 | 低 | `ExDataRepository.cs:1546` | FriendDel 族把「执行失败」与「无结果集」合并为 -1，0x65 无结果集时回帧值与原生（回 0）分叉；触发面极窄 |
| EX-M07 | 低 | `EXDataServerHost.cs:195` | `_connectionTasks` 以槽号为键：槽复用时旧连接收尾延续可误删新连接任务表项（影响停机等待完备性） |
| EX-M08 | 低 | `ServerLog.cs:13` | 日志文件名构造时定死，进程跨天不换档（旧季三季与原生 CLog/TLog 均有日切，原生还分卷） |

另：F3 复核确认总账已登记的 **EX-A07**（0xA4/02 应答 [12] 值源）与 **EX-A08**（建队 -2 门）复核维持原判（EX-A07/A08 于 2026-11-03 修复轮改码闭合，见总账 §二）、**EX-A10**（[14..24] 名字写错人）仍开；E180 byte@2 覆盖、原生未初始化栈字节均按总账 A/B 口径未判差。

★ **2026-11-04 修复轮（本册只留指针，现值唯一权威仍是总账 §二）**：上表 **EX-M01..M08 与 EX-A10 已全部改码闭合**——EX-M01 按 10A80 重写（FindByLeader 门 + 成员槽通知 + 等待者清理 + 节点保留）、EX-M02 补 F190 全链、EX-M03/05 改拒绝路径、EX-M04 换 GBK、EX-M06 拆两支、EX-M07 原子对移除、EX-M08 逐写日切；台架新增 `GAP MATRIX` 26 断言全绿（282 自测 / 479 集成，见总账 §四）。本册表格保持发现时点原文不动。

## 三、面级血统结论（四季）

- **F1 好友/邮件/聊天桥**（§四.1）：S9.5/S12（IGCN 血统）全套挂 ExDS 端口（裸头直达、无 0xE1 隧道、50 槽名册），SQL 面（`WZ_UserGuidCreate/WZ_WaitFriendAdd/WZ_FriendAdd/WZ_FriendDel/WZ_WriteMail/WZ_DelMail` + `T_FriendMain/T_FriendList/T_WaitFriend/T_FriendMail`）与 S21 原生几乎相同；S13（MuEmu）0xE1 隧道在但**聊天室桥整段缺失**（无 0x66/0x74/0xA0/0xA2），DB 直查型、支腿普遍少；S16-Legend 好友在 GS 侧直连 SQL（`Game/PlayerFriend.cpp`），无 EXDS 桥架构。主侧 71 函逐一过原生锚（19 个 sub_ 锚全对上）；历史台账行指出的问题（0x63/0x64 回帧、0x66 校验与时机、0xA0 重组等）经核验**均已修复且与原生一致**。归属澄清：0x7C 外层族实为**个人商店族**（总账 §一同口径），已划给 F4，本面不判。
- **F2 接入/注册/生命周期**（§四.2）：两条血统——S9.5/S12 把 ExDS 端口当「注册+公会/组聊/信件总线」（0x00 查重+Type 字段、应答带判定位、IP 名单**读入后从未生效**）；S13 与 S21 原生同构度最高（0x00 恒成功、0x70/0x71 纯内存表「命中不动/三重门摘除」、IP 门挂上 WSAAccept 但 `return 1` 自禁）。主侧以原生 `sub_140003FC0` 九路 case 逐路复刻；0x72 重连链、0x17 族为 S21 代新增（旧季无对应）；1 条低危缺陷（EX-M07 槽号键竞态）。心跳保活四季皆无。
- **F3 队伍匹配**（§四.3）：**四季都有落点**（推翻「旧季无对应」想定）。S9.5 与 S12 的 0xA4 族逐字节同块（仅少一行日志）：`EDSprotocol.cpp` 十个子码 + `CPartyMatchingData` 内存名册 + `IGC_*` 过程；S13 是族头 0x29 的纯内存重实现（零 SQL、无名册/快照、申请只活缓存）；S21 在 S9.5 起的同源帧布局（Name@4/Leader@15/PassWord@26/Number@32/Level@40/Class@44）之上加等级容差门、-4 双腿、7 参插行、0x13~0x18 五个新子码，并把 0x12 从组队聊天改成 148B 成员同步；S21 代新增 `PartyRenewaInfo/PartyRenewalMemberList` 两表。S16 无组队匹配（`Server_Link/GuildMatching.cpp` 是公会匹配）。新发现见 §二 EX-M01/M02。
- **F4 个人商店与钱包**（§四.4）：旧三季 DS **没有跨服个人商店**（只有 GS 本地摆摊的价格腿：S9.5/S12 `IGC_PShopItemValueInfo*`、S13 `0x25{00,30..32}`）；钱包的**近域表亲**存在——S9.5/S12 InGameShop 族、S13 `0x18` CashShop 族，用的正是主侧同一张 `CashShopData` 表同三列（WCoinC/WCoinP/GoblinPoint），读余额/增减/留痕/PT→列映射判 `一致`；而钱包**状态机**（预留/认领/退款/净额入账/30s 扫描/台账）旧季与 S21 原生都没有，判 `我们多实现`（= 总账 §四已声明的 EX-W01/W02 有意偏离）。0x7C 七支逐支对合原生伪码（12 个 sub_ 锚，SQL 与临界区位置逐条一致）。S16 的 CashShop/GoblinPoint 全在 GS 进程内直扣，无独立 DS 职责。新发现见 §二 EX-M03/M05。
- **F5 配置/日志/SQL/台架**（§四.5）：配置读取收敛为强类型 record 工厂，监听/SQL 四件/聊天地址/IP 名单四类职责逐键语义等价（旧季散在 WinMain 的 `GetPrivateProfile*`）；日志同血统（按日分类文件+时间前缀），缺日切（EX-M08）；致命留证 MiniDump→`runtime/status.json` 为结构分叉（低，主侧有意）；`sql/000..003` 的 16 基表+24 过程与原生 S21 包 `DB/MuOnline Create Script.sql` 一一对应（好友邮件 7 过程与 S9.5 同名同体；组队匹配 10 过程为 S16/S21 代物件）；schema 契约检查、自检台架（自测/集成断言载体）为全血统新增。

## 四、分面判定明细

### 4.1 F1 好友/邮件/聊天桥

主侧：`src` 的 EXDataServerHost.cs / .Extra.cs、ExProtocol.cs、ExDataRepository.cs。对手：S9.5 `IGCN-S9.5-完整版/zSources/DataServer`（Fprotocol.cpp CFriendSystem + EDSprotocol.cpp）、S12 `Sources S12/DataServer/DataServer`（与 S9.5 实测逐字同码，仅空行与行号偏移）、S13 `emulador-muemu-s13/.../DataServer/DataServer`（CSProtocol.cpp/.h + DataServerProtocol.cpp）；S16 `参考-S16-Legend/Game/PlayerFriend.cpp` 只作辅助。

**面级结论**：这一面在四季的落点与血统分三类。**S9.5/S12（IGCN 血统）**：好友/邮件/聊天桥全部挂在 EXDS 端口上，帧裸头直达 ProtocolCore（无 0xE1 隧道），EXDS 内存里维护 50 槽好友名册（FRIEND_MASTER 表），SQL 面与 S21 原生几乎相同，聊天室桥（0x66/0x74/0xA0）齐全；与原生的主要差异是代际性的——名字槽 11B、名册头 18B、0x70 应答字段序（Result@10/WindowGuid@14）、0x64 拒绝也回帧、无 +936 计数器、无 veto/mod20/30000 细化。**S13（MuEmu 重实现）**：DataServer 自任聊天服务端，0xE1 隧道存在但聊天室桥整段缺失（ChatServerProtocolCore 只有 0x60/0x62..0x65/0x70..0x73 九支），且实现是 DB 直查型（无常驻名册、0x62 入站为空函数、WZ_WaitFriendDel 失败不删等待行、0x70 无 >1000 拦截）——功能骨架在但支腿普遍比原生少。**S16（参考）**：好友系统整体在 GS 侧直连 SQL（PlayerFriend.cpp），连 EXDS 桥架构都不存在。主侧是 S21 原生的忠实重写：本面 71 个函数逐一对照过原生伪码锚（shard_000 的 0x140005DB0/7AD0/78E0/60F0/7F50/87A0/6990/65D0/6CB0/8A70/75A0/5800/7170/7230/6F70/5480/8140/8630/84D0/5030），分支、帧形、SQL、回帧时机全部对上；原生未初始化栈字节（0x60 名册 [19]、0x63/0x64/0x65 应答 [27]、0x70 应答 [3]/[17..19]、A0 [23]、0x66 帧 [41]）按总账 §二末 A/B 口径写确定性值，不算差异。真正的残差 3 条见 §二（EX-M04 两条腿 + EX-M06）；另有 1 条有意补链（0x50 IP 授权，原生全栈无生产者）。历史台账行 86/87/89/95/96~101/367~372 指出的问题经对现行代码逐条核验**均已修复且与原生一致**。

**0x7C 外层族归属澄清**：主侧 0x7C 七支是**个人商店族**（EXDataServerHost.Shop.cs 的 HandleShopRegister/DeleteItem/Profile/Buy/Settle/BuyDelete/BotBuy，原生 sub_14001A140..14001BF50）；总账 F1 行的「状态/名册」指 E1 族内的 0x62 状态扇出与 0x60 名册。旧季侧 S9.5/S12 的 EXDS 树无 0x7C 分支（唯一 0x7C 在 Sprotocol.cpp:551，是 JoinServer 协议的 GJNotifyMaxUserCount），S13 DataServerProtocol 亦无。故 0x7C 七支不进本面判定，由 F4 承担。

**判定表（仅 overall ≠ 一致）**：

| 函数 | s95 | s12 | s13 | overall | note |
|---|---|---|---|---|---|
| `ExProtocol.cs::ReadFixedString@605` | 有差 | 有差 | 有差 | 有差(中) = EX-M04 | 旧季裸字节 strncpy/strcmp 字节透明；主侧 Encoding.ASCII 把 >0x7F 字节读成 '?'，非 ASCII 角色名在名册/查找/SQL 名匹配全链路失真。S20 台账 39/53 同款已在其他面改 GBK。 |
| `ExProtocol.cs::WriteFixedString@616` | 有差 | 有差 | 有差 | 有差(中) = EX-M04 | 同上写半：出站名册/推送中非 ASCII 名写为 0x3F；清零+截断行为本身与旧季一致。 |
| `EXDataServerHost.cs::FriendDelResultAsync@1074` | 一致 | 一致 | 一致 | 有差(低) = EX-M06 | 对原生 sub_140006990 唯一残余分叉：EXEC 成功但无结果集时原生回 0、主侧（仓储把失败/无行合并 -1）回 1；执行失败→1 一致。WZ_FriendDel 恒返回结果集，触发面极窄。 |
| `ExProtocol.cs::BuildChatServerIpAuthorization@594` | 旧季无对应 | 旧季无对应 | 旧季无对应 | 我们多实现 | 35B 0x50 IP 准入授权：原生 EXDS/JoinServer/GS 全无生产者（报告 #29 P0-1），主侧在 A0/A1 前补发，有意补链。 |

**旧季无对应（overall 仍一致，原生锚兜底）**：`TryUnwrapChatRoute`/`WrapForGameServer`（S9.5/S12 无隧道；S13 有等价 CSDataRecv/CSDataSend）、聊天室桥 12 函数（S13 整段无聊天室桥；0xA2 三季皆无，为 S21 原生新增且主侧对齐）、`HandleFriendStateAsync`/`ResolveChatServerSlot`/`HasFriendAsync`（S13 无对应职责：0x62 空函数、自任聊天端、无 0x66 门）。

**统计**：函数 71（ExProtocol.cs 26、EXDataServerHost.cs 31、EXDataServerHost.Extra.cs 1、ExDataRepository.cs 13）＝ 一致 67 / 有差 3 / 我们多实现 1；列内 s95 一致 64、旧季无对应 5、有差 2（s12 同）；s13 一致 52、旧季无对应 17、有差 2。逐函数三列证据与 diff 明细见 [evidence/exds-multiseason-20261103/F1.json](evidence/exds-multiseason-20261103/F1.json)。

### 4.2 F2 接入、注册与生命周期

**面级结论**：EXDS 的接入/注册/生命周期在四季是两条血统。S9.5/S12（IGCN 同源，≈逐字同码）把 EXDS 端口当「注册 + 公会/组聊/信件总线」：0x00 登记带 ServerCode 查重与 Type 字段（1=GS/2=ChatServer），应答带判定位，断链只清槽位不清用户态，IP 名单读入后从未生效（死数据）；S13（MuEmu 重实现）与本仓 S21 原生同构度最高——0x00 无查重恒成功、0x70/0x71 角色上下线为「命中不动、未命中插四元组 / 三重门后摘除」的纯内存表模型、断链 DelServer 按 ServerCode 整批清缓存、IP 门挂接在 WSAAccept 条件回调但被 `return 1` 自禁。主侧以原生伪码锚（sub_140003FC0 九路 case{0,23,112,113,114,124,164,191,225}）逐路复刻：分支集、0x00 先答后读、0x70 命中不动、0x71 三重门五步清扫、断链四步清扫（原生 2730）、0x17 移交族（原生独有，三旧季皆无）、20 槽模型与 S13 同容量。心跳保活四季皆无（S9.5/S12 的 2 秒 MEMB_STAT 巡查属 JoinServer 侧账号同步）。

**判定表（仅 overall ≠ 一致）**：

| 函数 | s95 | s12 | s13 | overall | note |
|---|---|---|---|---|---|
| `EXDataServerHost.cs::HandleFrameAsync@307`（外层分派） | 有差 | 有差 | 有差 | 有差(低) | 主侧九路与原生 case 表逐路一致；S9.5/S12 多 0x02/0x30-39/0x50-53/0xF8（公会/组聊/Gens，原生亦无→旧季多实现，行88口径），0x70-0x73 在旧季是信件族；S13 的 0x17=MuHelper、0x72=私聊，同码异义。 |
| `EXDataServerHost.cs::HandleFrameAsync@358`（case 0x72 重连） | 旧季无对应 | 旧季无对应 | 旧季无对应 | 旧季无对应 | 原生 case 114=登记+合成 0x60 走全链；S9.5/S12 0x72=信件读取，S13 0x72=全服私聊。0x60 链本体归 F1。 |
| `EXDataServerHost.cs::HandleRegistrationAsync@391` | 有差 | 有差 | 一致 | 有差(低) | S9.5/S12 查重 ServerCode（重复回 0）+Type 字段识别 ChatServer+重置公会缓存；主侧按槽覆盖不查重、以 0xFFFD 识别——与原生 case 0 一致（取证-C M1）。 |
| `EXDataServerHost.cs::RemoveServerUsersAsync@1695`（断链清扫） | 旧季无对应 | 旧季无对应 | 有差 | 有差(低) | S9.5/S12 断链只 gObjServerDel 清槽；S13 DelServer 按 ServerCode 清内存表但无 0x62 广播/无 SQL/无商店清扫；主侧四步=原生 2730（含 WZ_DeleteWaitPartyMatchingList 与商店静默清扫）；节点释放为刻意的更严生命周期（有意偏离）。 |
| `EXDataServerHost.cs::IpAllowList::IsAllowed@2123` | 旧季无对应 | 旧季无对应 | 有差 | 有差(低) | 三旧季 IP 门实际全不生效：S9.5/S12 名单只写不读（WSAAccept 条件回调为 NULL），S13 CheckAllowableIp 首行 `return 1` 自禁；主侧非空名单真拒，空/缺文件放行一切=原口径。 |
| `EXDataServerHost.Extra.cs::HandleNameRegistration@50`（外层 0x70） | 旧季无对应 | 旧季无对应 | 有差 | 有差(低) | 「命中不动、未命中插 {名,账号,序号,本连接服码}」与 S13 GDConnectCharacterRecv 同构；S13 插入后推 0x62 上线广播，主侧 0x70 零推送（原生同构，广播由 0x72/0x60 承担）。 |
| `EXDataServerHost.Extra.cs::HandlePlayerOfflineAsync@106`（外层 0x71） | 有差 | 有差 | 有差 | 有差(低) | 同业务（下线→匹配清退+等待行 SQL+好友广播+摘除）。主侧三重门（缓存+序号+本连接服码）不过则零副作用（原生 FC0:142-143）；S9.5/S12 无门、多公会清退+关帧全网重放（IGC_ 前缀）；S13 门同构但只摘除+广播，无四步清扫。 |
| `ExProtocol.cs::BuildRegistrationAck@66` | 有差 | 有差 | 一致 | 有差(低) | S9.5/S12 应答 5B 带判定位（可回失败）；主侧恒 C1 04 00 01=原生 0x010004C1；S13 恒成功同构（附 ItemCount 跨代扩展）。 |
| `ExProtocol.Extra.cs::ParsePlayerOffline@61` | 有差 | 有差 | 一致 | 有差(低) | S9.5/S12 SDHP_USERCLOSE=名@3+公会@13+Type@15（另一条线型）；主侧与 S13 对齐（序号@4+名@17），主侧多 shopToken@24=原生 case 113 所读。 |

（其余 16 行 overall=一致：RunAsync、TrackClient、HandleConnectionAsync、CloseSlot、ResolveChatServerSlot、ResolveServer、IpAllowList::Load、TryParseRegistration、ParseNameRegistration、NameCache 四原语——逐条证据见 [F2.json](evidence/exds-multiseason-20261103/F2.json)。）

**统计**：25 条＝一致 13 / 有差 8（均世代演进、无主侧缺陷级分歧）/ 旧季无对应 4；defects 1（EX-M07）。分工注记：0xE1 好友族/0x7C 归 F1，0xA4/0xBF 归 F3/F4。关键锚：S9.5 `EDSprotocol.cpp:300/583/632/2840`、`giocp.cpp:544/585/965`、`ServerEngine.cpp:119/150`；S12 同名文件（行号略移）；S13 `DataServerProtocol.cpp:805/1955/1977/204`、`ServerManager.cpp:53/109/144`、`CharacterManager.cpp:16/33/59/77`、`SocketManager.cpp:562/587`、`AllowableIpList.cpp:23/85`。

### 4.3 F3 队伍匹配（0xA4 族）

**面级结论**：组队匹配在四季都有落点，血统清晰：**S21 原生** PartyMatching 系（伪码 `sub_140003FC0` 分派 + `11620/127D0/102E0/10A80/FF30/FB90/E180/F490/E960/145D0` 等，外层头 0xA4、WZ_* 过程、`::lpMem` 内存名册）；**主侧 .NET 重写**（`EXDataServerHost.Party.cs` 15 入口 + `ExProtocol.Party.cs` 帧构造 + `ExDataRepository.cs` 的 WZ_* 调用）忠实跟随原生，2026-11-02/03 两轮修复（EX-A01..A09）后门序与原生逐支对合。**S9.5 与 S12** 的 0xA4 族完全同血统：`EDSprotocol.cpp` 的 0x00-0x07/0x11/0x12 十个子码 + `CPartyMatchingData` 内存名册 + `IGC_*` 过程，两季该块逐字节相同（仅 `DelPartyMember` 少一行日志）。**S13**（MuEmu）是独立重实现：族头 0x29、两张内存 map、零 SQL、无 DS 名册/快照/聊天，申请与招募只活在缓存里。**S16** 参考季 `Server_Link` 无组队匹配——`GuildMatching.cpp/.h` 是公会匹配（入会申请 Name/GuildID/Class/Level），GS 侧仅 `Party.MatchingEnabled/MatchingLeaderChange` 两开关，故 s16 整列省略。

关键结构性结论：① 加入/审批请求的帧布局自 S9.5 起逐字节同源（Name@4/Leader@15/PassWord@26/Number@32/Level@40/Class@44），S21 在此之上加了等级容差门（dword@52）、-4 的『已在任意队』腿、7 参等待行插入与 0x13/0x15/0x16/0x17/0x18 五个子码，并把 0x12 从组队聊天改成成员同步——主侧全部随原生；② S21 代新增 `PartyRenewaInfo`/`PartyRenewalMemberList` 两表写（E960/15D40/15E30），旧季无对应物；③ 与旧季的全部 `有差` 都属代际演进，**但 0xA4/06 两腿对照原生 10A80 发现两处主侧实差（EX-M01/M02）**；④ 已登记的 EX-A07/A08/A10 在本面复核确认维持原判。

**判定表（仅 overall ≠ 一致）**：

| 函数 | s95 | s12 | s13 | overall | note |
|---|---|---|---|---|---|
| HandlePartyMatchingFamilyAsync@22 | 有差 | 有差 | 有差 | 有差(低) | 分派器结构三季同构（族头+子码 switch、无 default 兜底）；差异只在各代子码覆盖面与 0x12 语义（S9.5/S12=聊天转发，S21 原生=148B 成员同步）。 |
| HandlePartyCreateAsync@90 | 有差 | 有差 | 有差 | 有差(中) | 建队职责三季都有；S21 代新增 -2 门与 PartyRenewa 两表（主侧随原生，EX-A09 已修、EX-A08 登记后 11-03 已修）；S9.5 静默吞未在线建队，S13 全内存无持久化。 |
| HandlePartyListAsync@174 | 一致 | 一致 | 有差 | 有差(低) | 分页列表职责三季同构；S13 缺可加入（等级/职业/基因）过滤为门差异；S9.5/S12 多出的条目字段属跨代形状。 |
| HandlePartyJoinAsync@254 | 有差 | 有差 | 有差 | 有差(中) | 申请入队职责三季同构；主侧门序与 S21 原生 11620 逐支一致（2026-11-03 复核轮结论），与旧季差在 S21 新增的容差门、-4 双腿、4 字符截断密码与 7 参插行。 |
| AutoAcceptPartyJoinAsync@481 | 有差 | 有差 | 旧无 | 有差(中) | 与原生 127D0 逐支一致（空名早退、队长解析、E180 门、-1/-2 不改人数、队长先申请人后、FB90 必发）；与 S9.5 差在离线兜底、0xA4/10 与助手开关。 |
| HandlePartyApproveAsync@662 | 有差 | 有差 | 有差 | 有差(中) | 审批职责三季同构；主侧按原生 102E0 全门序（EX-A03/A04/A05 已修）；S13 的申请行审批后仍留在缓存，属该代结构。 |
| CreatePartyFromApprovalAsync@914 | 旧无 | 旧无 | 旧无 | 旧季无对应 | S21 代新增职责（原生 102E0 Flag13 腿），主侧随原生（EX-A05）。 |
| WritePartyRenewaInfoAsync@942 | 旧无 | 旧无 | 旧无 | 旧季无对应 | S21 原生 E960 后半，主侧随原生（EX-A09 修复载体）。 |
| CancelWaitingApplicantsAsync@1006 | 有差 | 有差 | 有差 | 有差(低) | 『清理某队全部等待者』职责三季都有；主侧=原生 F620（删+通知在线者），S9.5/S12 通知与删除分家，S13 只通知。 |
| HandlePartyCancelAsync@1045 | 有差 | 有差 | 有差 | **有差(高)** | 原生 10A80 双腿对照出主侧两处实差（EX-M01/M02，见 §二）；S9.5 type≠0 腿反而与原生一致地做了名册移除+人数+重推。 |
| HandlePartyChangeLeaderAsync@1095 | 有差 | 有差 | 旧无 | 有差(中) | 0xA4/07 与原生 FF30 逐支一致（N-8 解散清理已修）；与 S9.5 的实质差是『队长退出=解散』vs『先提升继任』。 |
| 其余 23 行（SendChangeLeaderNotifyAsync、HandlePartySyncAsync、0x13/0x15/0x16/0x17/0x18 族、PartyRenewa 两表写、帧构造 10 函数、TouchPartyRenewaDateAsync 等） | 旧无 | 旧无 | 旧无 | 旧季无对应 | S21 代新增职责，主侧随原生（S13 另缺名册快照/静默腿/自动接受应答帧）。 |

**统计**：71 条＝一致 39 / 有差 9 / 旧季无对应 23；defects 4（2 条新发现=EX-M01/M02，2 条为已登记 EX-A07/A10）。

**口径与登记项复核**：EX-A07/A10 复核维持（11620:372-386）；EX-A08 建队 -2 门从严登记后已于 11-03 修复；E180:41-42 的会话字节==1→状态字节写 200 覆盖语义未证，按总账 A/B 口径不判差；127D0 无队早退应答 [4..7] 原生未初始化，主侧写 -1 属确定性优于原生。名字 ASCII 非透明问题归 F1 统一登记（EX-M04，共用件），本面不重复计。

### 4.4 F4 个人商店（0x7C 族）与钱包

**面级结论**：这一面在四季的落点分成清晰的两半。**旧三季的 DataServer 里没有跨服个人商店**：S9.5/S12 的 DS 分派表（DSprotocol.cpp:609/618 的 case 全表）无 0x7C 头，唯一 0x7C 在 Sprotocol.cpp:551/558 是 JoinServer 的 GJNotifyMaxUserCount；S13 分派亦无 0x7C。三季旧季都只有「个人商店价格腿」（S9.5/S12 `IGC_PShopItemValueInfo*` 四过程、S13 `0x25{00,30,31,32}` 直写 PShopItemValue 六列表）——那是 GS 本地摆摊的价格缓存，与 S21 的 0x7C 续期店（2880B 物品架 blob、跨服购买/结算/撤回会话族）不是同构物。**旧三季的 DS 里有钱包的近域表亲**：S9.5/S12 InGameShop 族在 DS 内对 `T_InGameShop_Point`（WCoinC/WCoinP/GoblinPoint 三列同名）做「读余额→比较→发货→UPDATE 点数」的商城直购与 WZ_IBS_AddCoin 加币；S13 更进一步有完整的 0x18 CashShop 族——读余额、加/扣点（含 `CashShopDataLogSource` 流水行、夹顶 0x7FFFFFFF、扣款下限夹 0）、商城库存增删——用的正是主侧同一张 `CashShopData` 表同三列。这些属商城直购域，与「玩家间个人商店购买的资金预留/退款/结算」不同构；0x7C 七支与商店协议层判 `旧季无对应`（S21 原生已有，主侧逐支对合过原生伪码：1A140/1AC90/1B660/1B940/1CA00/1D630/1BF50/19F30/1DFF0/17F30/19C90/2730，SQL 语句与临界区位置逐条核对一致），而钱包**移动原语**（读余额/增减三列/留痕行/PT→列映射/五角星与 Gremory 入库）在三季找到同职能对手判 `一致`，钱包**状态机**（预留/认领/退款/卖家净额入账/30s 扫描/启动恢复/台账）判 `我们多实现`——旧季没有、S21 原生也没有（原生 EXDS 的 0x7C/04 只读 CashShopData，扣款走买家 GS 的 RuudShop 上游 D6、卖家入账在 GS D5），是总账 §四已声明的 EX30-01/02 + EX-W01/W02 有意偏离。真正的行为分叉 3 条见 §二（EX-M03 两条、EX-M05 一条）。F1 已登记的 EX-M04（ASCII 名字）同样作用于本面全部名字字段，不重复登记。

**判定表（仅 overall ≠ 一致）**：

| 函数 | s95 | s12 | s13 | overall | note |
|---|---|---|---|---|---|
| `EXDataServerHost.Shop.cs::HandleShopDeleteItemAsync@155` | 旧季无对应 | 旧季无对应 | 旧季无对应 | 有差(低) | 0x7C/01 撤回对齐原生 1AC90；唯一残余分叉：畸形大槽位（uint≥0x80000000 或乘 144 回绕为负）AsSpan 负起点抛异常逃出逐帧过滤器，该连接静默断开；原生是栈越界读垃圾后照答「Slot Dont Used」。＝EX-M03 |
| `EXDataServerHost.Shop.cs::HandleShopBuyDeleteAsync@1165` | 旧季无对应 | 旧季无对应 | 旧季无对应 | 有差(低) | 0x7C/10 同源问题（:1186 同一截断模式），同上一条修法。＝EX-M03 |
| `EXDataServerHost.Wallet.cs::ShopWalletPlanFor@75` | 一致 | 一致 | 旧季无对应 | 有差(低) | PT→列+增量映射本体同构（S9.5/S12 InGameShop 的 CoinType→列 switch 同形）；`checked(-(int)gross)` 对 >2^31 块价在 0x7C/05 收养腿（预留缺失按块价重扣）抛 OverflowException，原生按 64 位比较走溢出 verdict（1B940 的 9/10/11）。＝EX-M05 |
| 钱包状态机 12 函数（Claim/BuildLedger/Debit/Refund×2/Release/Settle/Sweep×2/Recover/LoadOpen/RecordLedger） | 旧季无对应 | 旧季无对应 | 旧季无对应（RecordLedger 的 s13 列按 CashShopDataLogSource 流水行判一致） | 我们多实现 | 预留/认领/退款/净额入账/30s 扫描/启动恢复/(ReserveKey,Kind) 幂等台账——EX30-01/02 + EX-W01/W02 有意偏离，全血统无对手（原生失败路径即「D6 丢失」孤儿类）。 |

**列为一致的钱包近域行**：`LoadCashShopAsync`（三季同表同三列读+缺行建户）、`AdjustCashShopAsync`/`ApplyShopWalletMovementAsync`（S13 Add/SubPoint 三语句夹顶/夹底+流水行 vs 主侧单事务条件扣款+幂等台账，EX-W01 有意强于）、`InsertPentagramJewelAsync`（同表 INSERT，S13 18 列无 MasteryOptionIndex=DDL 演进）、`NextPentagramIndexAsync`（旧季索引由 GS 给定，TOP 1 DESC 探序为原生结算专属）、`AddGremoryCaseItemAsync`（S13 已是 blob 形态 7 参、S9.5/S12 为 22 参拆散字段；主侧按原生 19F30 的 11 参 blob+常量 4/0）、`SendBareToSlotAsync`（三季同效裸发）。

**S13 侧甄别记录**：S13 DataServer **有**完整现金/点数职责（`CashShop.cpp` 0x18{00..06,30..34}，已逐函数读毕：PointRecv@20 / ItemBuyRecv@63 只读不扣 / AddPoint@397 / SubPoint@432），服务**商城直购**，与个人商店资金流不同域——只作钱包移动原语的对手列；S13 **有**旧式个人商店价格腿（`PersonalShop.cpp` 0x25{00,30,31,32}，PShopItemValue 表，注释速查确认「定价读写薄层，无缓存」）；S13 **有** blob 形态 GremoryCase 入库（`GremoryCase_AddItem` 7 参）与 PentagramSystem 18 列直插；S13 断链清扫无商店步；三季均无 WingCoreItem 表。

**统计**：77 条（Host.Shop 23、Host.ShopGate 4、Host.Wallet 11、ExProtocol.Shop 19、Host.Extra 商店相关 2、ExDataRepository 16、ItemDefinitionCatalog 2）＝一致 62 / 有差 3 / 我们多实现 12；列内 s95 一致 7、旧季无对应 70（s12 同；s13 同构）。逐函数证据见 [F4.json](evidence/exds-multiseason-20261103/F4.json)。

### 4.5 F5 配置、日志、SQL 对象与自检台架

**面级结论**：这一面是四季血统最清晰的重写伴生面。配置侧，主侧 `EXDataServerOptions::Load` + `IniDocument` 把旧季散在 `WinMain`/全局初始化器里的 `GetPrivateProfile*` 调用收敛成一个强类型 record 工厂，监听端口、SQL 四件、聊天地址、IP 名单四类职责逐键语义等价（S9.5/S12 走 `IGCDS.ini`/`DataServer.ini` 的 `[SQL]` 段，S13 走 `[DataServerInfo]` 的 ODBC DSN 名，S21 原生 ini 只有端口/ODBC/聊天地址/ItemXMLPath 四键），缺键回落默认的口径一致；主侧的缺文件拒启、端口域校验、`MUES_DB_*` 环境注入、`CaptureOnly` 都是文档化的部署硬化（有意偏离/伴生键），不判有差。日志侧，`ServerLog` 与原生 S21 `CLog`、S13 `CLog`、S9.5/S12 `TLog` 是同一个「按日分类文件+时间前缀行」血统（原生还有 `LOG_PERSONAL_SHOP` 第二目录），唯一结构差是**主侧没有按日重开**（EX-M08，低）；致命留证从三季统一的 MiniDump 换成 `runtime/status.json`（有差，低，主侧有意）。SQL 对象侧，主侧 `sql/000..003` 的 16 基表+24 个 `WZ_*` 过程与原生 S21 包 `DB/MuOnline Create Script.sql` 一一对应（好友邮件 7 过程与 S9.5 脚本同名同体，组队匹配 10 过程是 S16+S21 代物件，S9.5/S12 无对象、S13 纯内存），001 的七参 `WZ_InsertWaitPartyMatching`+`UseAssingHelper` 就是原生库的 S21 形态，003 台账表是重写伴生（原生包 0 命中）；而**运行时 schema 契约检查（`ExSchemaContract` + `--check-schema`）旧季与原生都没有**。自检台架整域（SelfTest/IntegrationSelfTest 五支/Startup/ShopRepair/RegressionChecks）为旧季与原生全无的 `.NET` 宿主新增，整体判 `我们多实现`。

**ini 键集对照（按职责）**：

| 职责 | 主侧（EXDataServer.ini[.template]，段 EXDataServerInfo） | S9.5（IGCDS.ini） | S12（DataServer.ini） | S13（DataServer.ini） | S21 原生（EXDataServer.ini） |
|---|---|---|---|---|---|
| 监听端口 | `EXDataServerPort`（默认 55981；0=临时端口，越界抛） | `ExDataServerPort`（代码默认 55906） | `ExDataServerPort`（同 S9.5+`DSBattleCore`） | `DataServerPort`（默认 55960） | `EXDataServerPort = 55981` |
| DB 连接 | `DbServer/DbDatabase/DbUser/DbPassword` + `MUES_DB_*` env | `[SQL] MuOnlineDB/User/Pass/SQLServerName(="(local)")` | 同 S9.5（Pass 默认 darknes） | `DataServerODBC`（DSN 名）+USER/PASS | `EXDataServerODBC = MuOnline` |
| 聊天地址 | `ChatServerAddress`（0x66 地址域 stand-in） | `WanIP` | `WanIP` | — | `ChatServerAddress` |
| IP 名单 | `UseControlIP`+`AllowableIpListPath`（缺文件=空表放行） | 硬编码 `IGC_AllowedIPList.xml`（**名单加载后全树无消费点**） | `./AllowedIPList.ini`（XML 语法；同样只写不读） | `AllowableIpList.txt`（`CheckAllowableIp` 首行 return 1 自禁用） | `AllowableIpList.txt`（三行格式，sub_140001B90） |
| 行为开关 | `CaptureOnly`、`PersonalShopCommissionRate`（EX30-02） | `Use*Server` 模块开关等 | 同 S9.5 | —（仅授权键） | —（无开关键） |
| 物品分类 | `ItemXMLPath`（已接 ItemDefinitionCatalog） | — | — | — | `ItemXMLPath=Item\\item.xml`（0x7C/05 分类用） |

- 主侧 `EXDataServer.ini`（工作区本地文件，`*.ini` 被 .gitignore 忽略、git 只跟踪 `.template`）内 `DbPassword` 为本机部署值，不构成仓内凭据缺陷；`AllowableIpList.example.txt` 与 `AssemblyInfo.CrossServer.cs`（`InternalsVisibleTo` 供台架跨仓断言）均无旧季对应物，属宿主伴生件。
- `IniDocument` 四函数判 4 条「一致」：OS `GetPrivateProfile*` 与仓内解析器在缺键回落/大小写/整数布尔语义上等价。IP 名单加载/门禁本体已在 F2 判定，本面不重复。

**SQL 对象与脚本**：`sql/000`（16 基表+24 过程+默认约束，只建缺失）与原生 S21 包 `MuOnline Create Script.sql` 对得上（该脚本含全部 24 个契约过程与 16 张契约表；`T_WaitPartyMatching.UseAssingHelper` 列与 3 列版 `WZ_GetPartyMatchingWaitMemberInfo` 原生脚本已有；`EXDSShopWalletLedger` 原生 0 命中）；`sql/001` 的七参 `WZ_InsertWaitPartyMatching`（UPDLOCK/HOLDLOCK 防重入）与 `--check-schema` 的 `WaitParameters==7` 互为闭环（原生包脚本内该过程仍为六参旧体，001 即按 S21 EXDS 期望升级）；`sql/002` 个人商店四表+`GremoryCaseAddItem` 恢复体；`sql/003` 台账表+`(ReserveKey,Kind)` 唯一索引为重写伴生。旧季随包 SQL：S9.5 有完整 `MuOnline_without_MD5.sql`（好友邮件 7 过程+T_Friend*/T_CGuid/GremoryCase，无组队匹配）；**S12 源码树无任何 .sql（过程体证据不足，按代码同源推定）**；**S13 随包只有 `MuOnline.bak` 二进制备份（DDL 证据不足），代码层证得同名过程调用与组队匹配纯内存**。`--check-schema` 只验对象存在/参数计数/指定列，不核验每列类型、索引唯一性、过程体。

**S21 原生锚（配置面）**：`sub_140001B90`（AllowableIpList.txt 的 CMemScript 加载）、`sub_140022210`（SQLDriverConnectA，"DRIVER=SQL Server;Server=(local);DATABASE=%s;UID=%s;PWD=%s"）、`sub_14000D210/D360/262A0`（CLog 分类按日文件）、`sub_140003CC0`（Win32 窗口 UI，"[MuDevs:PREMIUM] ExDataServer"标题）、`sub_14000DA00`（MiniDump）；原生 ini 键读取函数不在伪码语料内，键集以随包 `EXDataServer.ini`（4 键）与部署目录（LOG/、LOG_PERSONAL_SHOP/、AllowableIpList.txt 三行样本）为证——主侧键集是对它的超集扩展。

**统计**：29 条＝一致 13 / 有差 2（均低：EX-M08、status.json 结构分叉）/ 我们多实现 14（MUES_DB_* 注入、--check-schema、CLI 解析×2、stop.request×2、ExSchemaContract、七类台架）/ 旧季无对应 0；defects 1（EX-M08）。逐函数证据见 [F5.json](evidence/exds-multiseason-20261103/F5.json)。

## 五、复核记录与边界

**终审抽查（主控亲自对源码/伪码复核，全部坐实）**：
1. 0xA4/06 双腿——主侧 `HandlePartyCancelAsync` 全文 + 原生 `10A80`（199 行全文）/`F190`（五名槽清槽+人数-1+`DELETE PartyRenewalMemberList`）/`F620`（等待者删行+0xA4/06 通知，≤0x13 门）三方对合；
2. 0x7C/01 槽位截断——`(int)request.Slot * DbSlotSize` 先截断后校验、`baseOffset+4<=items.Length` 对负 offset 恒真即进 `AsSpan`；
3. 钱包 `checked(-(int)gross)` 溢出路径；
4. `ReadFixedString` ASCII 解码（与 `_函数对照表/S21-EXDataServer/02` 注释一致）。

**边界**：GS 消费者侧不在本轮（GS 侧另有台账）；S16 只有不同血统源码（无 EXDS 独立进程），只作辅助列，IGCN S16 包二进制未入逐函数对比；`白熊离线服务端/exdataserver` 为本仓重写的旧快照（同名 csproj），不作为独立赛季；真机帧、厂商客户端行为未验。旧季源码乱码（cp1252/GBK）以代码结构判语义。作业规范全文（判定枚举、shard 输出格式、铁律）见 git 历史（原 `_作业规范.md`，随合并退役），判定枚举与四条硬规则已摘入本册卷首。

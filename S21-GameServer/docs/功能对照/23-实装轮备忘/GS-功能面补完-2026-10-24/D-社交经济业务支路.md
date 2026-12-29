# D · 社交经济业务支路（交易 / 组队 / 好友 / 邮件 / 公会 / 联盟 / 个人商店 / 聊天 / 仓库 / 跨服移动）

> 只读研究，未改任何 `.cs` / `.py` / 既有 `.md`。主侧 = `E:/MU单机/S20S21服务端逆向/S21-GameServer/src/`（2026-10-24 HEAD）。原版 = `ida_pseudo/GameServer_pseudo/shard_*.json` + `_伪码索引/audit/A`；DS/EXDS/ChatServer/JoinServer 只核 GS 依赖点，不重审全实现。
> 状态口径严格按 `00-任务说明.md` §2；`已实装可用` 不等于玩家可用，`已实装未接线` 与 `半成品` 分开记。

---

## 〇、一句话结论

**这一面不是「没有代码」，而是「帧层/单侧组件写了很多，跨进程回程和业务状态机没有接上」：严格端到端可用的玩家功能为 0 条；40 个覆盖行里只有 3 行属于「已实装可用」（0x42 空队伍列表且客户端不可达、好友 11 码上行只到 EXDS、公会 7 条错误路径），5 行「已实装未接线」（交易三件套、队伍表、公会投影），10 行「半成品」，19 行「整缺」，2 行「原版亦无」，1 行「待证」。**
最硬的三条新事实：① **审计 A 把 0x7C / 0x6E 误判成「原版真无 handler」**，实际分派器 `case 124`（11 个个人商店子码）与 `case 110`（黑名单注册/删除）都有真实函数体 ⇒ 个人商店和 BlockChat 是**整块真缺口**，不是「原版没有」；② **DS/EXDS 的大量回包都是 0x38 帧，而 GS 的 `OnDataServerFrame` 只认角色列表/角色操作/洗点三类**，公会、仓库、个人商店、屏蔽名单的回程全部在 GS 入口被丢弃；③ **EXDS 的好友/聊天房业务已比 06b/06c 记载的更完整（0x64 已落库回帧、0x66/0x74 已接 ChatServer）**，真正的断点是 **EXDS→GS 根本没有注册 `FrameReceived`**，以及 EXDS 自己的 C2 好友列表/邮件 0x70–0x73 仍未实现。

---

## 一、覆盖表（40 行）

> 原版证据列只写「定位 + 关键串」；主侧行号均为当前树。优先级：P0 进世界/存档/有对象可交互；P1 核心玩法；P2 内容与运营；P3 加固/观测。
> 「依赖」列：`GS` = 只缺 GS 本地；`→DS` / `→EXDS` / `→JS` / `→CS` = 依赖对应进程已就绪的那一段。

### 1.1 交易（6 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 1 | 交易五码 0x36/0x37/0x3A/0x3C/0x3D 的请求→应答→金额→双方确认→取消状态机 | shard_019 `0x1404E8D00`（0x36，9377B，`[AntiDup][Error Code 545488/2/3/-1111]`）· `0x1404E9B10`（0x37，`545489/52/53`）· `0x1404E77A0`（0x3A，`545490/54/55`）· `0x1404E7C40`（0x3C，`545491/61/56`）· `0x1404E72C0`（0x3D，`Error Code 12/13`）；五码首门均读 `+5360` 标志、`+1164 &3 / >>6 &0x3FF / >>2 &0xF` | `TradePartyProtocol.cs:66-78`（码）·`:110-135`（偏移）·`:215-274`（回帧构造器）· `GameServerHost.cs:2189-2214`（五重门→解析→静默） | **半成品** | 五码全部只到「过门后写日志」；`+792` 伙伴、`+1164` 状态、`+1208` 金额、`+1212` 确认、`+5360` AntiDup 标志全未建模；`BuildTradeResult/Cancel/Money/ItemNotify/ItemAdd` 生产零调用 | GS | P1 |
| 2 | 交易窗独立容器（32 槽 ×312B + 32B 归属表） | shard_019 `0x1404EAA90`：`for(i<32) sub_140378DE0(*(a2+1192)+312*i)` + `memset(*(a2+1200),0xFF,0x20)`；`DuplicateItemGuard.cs:14` 把 `+1192/+1248/+1288` 三段列为未建模 | `TradeSession.cs:55-66`（32/312/32B 常量）·`:93-140`（槽条目）·`:206`（会话 ctor）·`:444-500`（Registry） | **已实装未接线** | 类/容器/Registry 全在，全仓零 `new TradeSession` / 零 `TradeSessionRegistry` 调用；背包「摘出」也未接（`TradeRollback.cs:46-48` 自陈网格仍占区） | GS | P1 |
| 3 | 确认瞬间 AntiDup（原版 + 老季双人扫） | 五码首门 `*(QWORD*)(sess+5360)` 命中即 `[AntiDup][rev:69914/69915]` + `sub_1404B4AD0`（= `[CloseClient]`）；0x3C 末段双方 `+1212` 都置位后走金额/物品交换 | `TradeAntiDup.cs:89`（+5360 常量）·`:286`（`Check` 三层判据）·`:472-520`（命中构造） | **已实装未接线** | `Check` 零生产调用；IP/MAC/DiskSerial 采集面未接，只做到「拒绝 + 双人红字 + 处置记录」，真正封禁未落 | GS（AuthServer 封禁面另缺） | P1 |
| 4 | 取消 / 回滚（物品原样退回双方背包） | shard_019 `0x1404EB2B0` 掉线清理：`(1164&3)!=0 && ((1164>>6)&0x3FF)==1 && ((1164>>2)&0xF)!=0` ⇒ `sub_1404C0A80/14039CB70/1402DFA20/14035C240` + `sub_14041FAD0`（金币）+ `sub_1404EAA90` 清容器 + 清 `+1164/+792/+1212/+2208/+1208`；0x3D 同链 | `TradeRollback.cs:50-100`（`RollbackParty` 按 `SourceSlot` 写回 312B） | **已实装未接线** | `RollbackParty` 零生产调用；`PartyContext` 需要调用方给 `ItemSlot[]`，宿主未接；失败载荷只登记「应落地」，无落地实现 | GS | P1 |
| 5 | 掉线 / 退出 / 切图时交易清理 | 原版 `0x1404EB2B0`（见上）是独立于 0x3D 的断线钩子；老季 S9.5 `user.cpp:15448`、S12 `user.cpp:3967/3971`、S16 `PlayerCharacter.cpp:6172` | `GameServerHost.cs:764` 的 `SessionClosing` 只挂 `SaveCharacter(..., "disconnect/shutdown")`；全仓无 trade 清理点 | **未实装** | 无任何「断线→回滚交易窗」调用；`TradeSessionRegistry.FindByParticipant` 无使用者 | GS | P1 |
| 6 | 成功交换：金额互转 + 物品互移 + 清状态；持久化 | shard_019 `0x1404E7C40` 成功段：`sub_1404B4210/4260`（双方金额）+ `sub_14035BA90`（双向物品）+ `sub_14039CB70`/`sub_14035C240`（背包/金币重发）+ 清 `+1164/+792/+1212/+1208`；交易 handler 内未见独立 SQL ⇒ 持久化随角色存档链 | 无对应实现（只有构造器） | **未实装** | 交换本体、金额校验（`sub_1404B42B0`）、清状态、背包重发全缺；交易无独立落库，依赖 01b 角色存档链 | GS + 存档链 | P1 |

### 1.2 组队 / 匹配（7 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 7 | 建队 / 邀请 / 接受（0x40/0x41） | shard_019 `0x1404E4860`（0x40）：双方 `+1164&3==0`、目标 `+2140==1` 且无队 ⇒ 结果 9、自己已有队且人数≥5 ⇒ 结果 2、地图黑名单、`+696` 正在交易门、gens 门、PK 等级门；成功后双方 `+1164` 置 `0x80` 态、`+788/+696` 互指并发 `C1 05 40`。`0x1404E51F0`（0x41）：双方待定态、目标建队/加员、设 `+2152` 队长旗、`sub_140265F80` 通知 | `TradePartyProtocol.cs:80-84`（码/偏移）· `GameServerHost.cs:2189-2214`（统一静默） | **半成品** | 状态位、`+692` 队伍号、`+696/+788/+2140/+2152` 全未建模；建队 `sub_1404E2E60`、成员登记 `sub_140267E00/140267AD0` 未实装 | GS | P1 |
| 8 | 组队列表 0x42 | shard_019 `0x1404E44F0`：`C1 len 42 ok count [44B 记录×N]`；`ok=IsParty`，`count=+0` | `GameServerHost.cs:2202-2206`（无条件回 `BuildEmptyPartyList`）·`TradePartyProtocol.cs:289-313` | **已实装可用（死码）** | 只保证 `ok=0` 路径；44B 记录依赖 14 个未建模偏移。★ 内码 0x42 无 wire 源（`ClientCodeRemap.cs:15-18`）⇒ 客户端不可达，原版该 case 亦为死码，所以「忠实」但不构成可用功能 | GS | P2 |
| 9 | 踢人 0x43 `CGPartyDelMemberRecv` | shard_016 `@sub_1404162C0 case 67LL` → `sub_1404E3420(...,1,0)`；名映射器 `@sub_140280270 case 67` = `CGPartyDelMemberRecv`；wire 0xC3→内码 0x43（`ClientCodeRemap.cs:35`） | 主侧无 0x43 常量、无 handler；`GameServerHost.cs:1028` 族判不含 0x43 ⇒ 穿透丢弃 | **未实装** | 整码缺失（队长/成员踢出、队长离开后的解散/转让都在 `sub_1404E3420` 里） | GS | P1 |
| 10 | 队伍对象 / 成员槽 / 140B 全局表 | 原版 `dword_146DA3340` 140B/队、`+0` 计数、`+4..` 35 个成员槽（`GameObjectPartyTable.cs:8-19` 一手引） | `GameObjectPartyTable.cs:78-95`（`SetParty/RemoveParty` 注入点）·`:111-136`（`IsParty/GetMemberIndex`） | **已实装未接线** | 唯一写入者是 `SelfTest.cs:6961/6977`；生产零建队/入队/退队/掉线清理 ⇒ `IsParty` 恒 false、`GetPkPartyPenalty` 恒 0、Lua 判定系统性失真 | GS | P1 |
| 11 | 组队经验分配 | shard_017 `@0x14044FB10` 读 `PartyGeneralExperience1..5` / `MasterPartyGeneralExperience1..5` / `PartySpecialExperience1..5` / `MasterPartySpecialExperience1..5` + `PartyGeneralRenewalExperiencie` / `PartyRenewelExpBonus`；`PartyBonusExperienceRate` 见 `shard_002/003/004` | `CombatPipeline.cs` / `CharacterRecalc.cs` / `GameServerHost.cs` 全域 `PartyExp/组队经验` 零命中 | **未实装** | 配置键、双表（General/Special）、Renewal、Master 分支全无；运行时消费点本轮未复取（标待证），但主侧零代码确定 | GS（与 E 册交界） | P1/P2 |
| 12 | 经典队伍「队长转让」 | shard_019 `0x1404E3420` 只读 `+2152` 队长旗、未见转让写点；老季 S13/S16/ MuEmu-CS 亦无经典队转让 | 无 | **原版亦无** | 不列为缺口；队长随建队/受邀方固定，离队走解散/重选 | — | — |
| 13 | PartyMatching 0xEF（含队长变更 sub7） | shard_012 `@sub_140280270 case -17`：sub0 `CGReqRegWantedPartyMember`、sub1 `CGReqGetPartyMatchingList`、sub2 `CGReqJoinMemberPartyMatching`、sub5 `CGReqAcceptJoinMemberPartyMatching`、sub6 `CGReqCancelPartyMatching`、sub7 **`CGReqPartyLeaderChange`**、sub 0x25/0x26 好友邀请/结果；GS 实现体 `sub_14020A020`（`PartyMatching.cpp`） | `GameObjectProperties.cs:379-384` 只有 6 个字段；`0xEF` 只出现在 `ClientCodeRemap.cs:44`，无 handler | **未实装** | 整族（注册/搜索/加入/接受/取消/队长变更）+ EXDS 16 条 `WZ_*PartyMatching*` 落库；15h「七季皆无队长转让」应订正为「经典队无；PartyMatching 有 sub7」 | GS + EXDS | P2 |

### 1.3 好友 / 邮件 / 黑名单（8 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 14 | 好友 11 码上行 + 0xE1 隧道 | shard_010 `0x14020C520..0x14020DAA0` 11 个 handler，全部 `五重门 → 栈上 inner → sub_14020B700（C1→C1 len+1 E1 / C2→C2 len16 E1）→ sub_1404DF4C0`；内码/wire 表见 `FriendProtocol.cs:34-47` | `FriendProtocol.cs:170-334`（inner/封装，逐字节）· `GameServerHost.cs:2506-2588`（11 码 switch → EXDS） | **已实装可用（仅上行）** | 只做「五重门 + 组帧 + 发 EXDS」；不做关系/等级/重名校验（原版也不在 GS 做）。0xC5 体长 >1000 时返回 null、**不发拒绝帧**（`:2592-2610`）；0xC1「目标是非玩家」HACKTOOL 支、890 文案支未接 | GS→EXDS | P1 |
| 15 | EXDS→GS 回程 | 原版 GS 侧有 `sub_14020D460`（邮件结果回调）等下行入口；EXDS 用 `sub_140005BF0` 加 E1 回推 | `GameServerHost.cs:903-911` 只给 `JoinServer`/`DataServer` 挂 `FrameReceived`，**EXDS 未挂**；`FriendProtocol.cs:74-77` 自陈「只连不收」 | **未实装** | 没有 EXDS 帧解析/解 E1/回投客户端；`BuildMailResult` 契约只进 SelfTest | GS | P1 |
| 16 | 好友列表（C2 / T_FriendList） | EXDS `0x60` handler `sub_140007AD0` → `sub_140005030`：`SELECT FriendGuid,FriendName,Del FROM T_FriendList WHERE GUID=%d` + `WZ_UserGuidCreate`；C2 列表应答构造 `sub_140008140` | EXDS `EXDataServerHost.cs:404-436` 已做 ConnectMember + `LoadFriendTableAsync` + `0x62` 在线推送，但 `:432-435` 明写 **C2 列表帧布局未钉死、本轮不发**；GS 侧 0xC0 只组 18B `C1 12 60` | **半成品** | EXDS C2 列表应答缺（纯 EXDS 缺口）；GS 回程缺；0xC0 语义是 **ConnectMember 登记**，不是列表查询（旧报告命名有误） | EXDS + GS | P1 |
| 17 | 好友接受 0x64 / 删除 0x65 | EXDS `0x64→sub_140007F50`（等待→正式）、`0x65→sub_140006990`；S13 `CSProtocol.cpp:188/222/242` 落库+回帧+0x62 通知 | EXDS `:654-760` 已实现 `WaitFriendDelAsync/FriendAddResultAsync` 并 `BuildFriendResult(0x64/0x65)`；GS 不收回程 | **半成品** | EXDS 已落库/回帧，但 GS 不接收 ⇒ 客户端看不到结果；旧 06b「0x64 只记日志」**已过期** | EXDS + GS | P1 |
| 18 | 好友留言 / 邮件 0x70–0x73 | EXDS `T_FriendMail` + `WZ_WriteMail/WZ_DelMail`（`0x140005480/0x140005800/0x140006f70/0x140007230`）；GS 结果回调 `0x14020D460`（串 `JoinServer Send Mail result`，result==1 扣 1000、发 `C1 08 41`） | GS 帧层齐：`FriendProtocol.cs:221-289`、体长/费 `:112-115`；EXDS `:389-394` 把 0x70..0x73 落 default；`ExDataRepository` 无 mail；GS 不收回程 | **半成品** | 4 个 EXDS case + `T_FriendMail` SQL + `WZ_UserGuidCreate` 前置 + GS 1000B/1000Zen 生效 + D460 结果帧全缺。★ D460 日志串是 `JoinServer`，不是 EXDS ⇒ 旧报告「EXDS→GS」需改口径 | EXDS + JS + GS | P2 |
| 19 | 好友在线态推送 0x62 | EXDS `sub_1400078E0`（0x62 扇出，不回答发送者）；S12 `Fprotocol.cpp:151/166-179`；S13 `CSProtocol.cpp:141-151` | EXDS `:443-500` 已实现 `HandleFriendStateAsync/FanOutToOnlineFriends` 并 `BuildFriendPush`；GS 不收回程 | **半成品** | GS 回程缺；GS 无「选角/进图自动发 0x60 ConnectMember」点（是否原版自动点待证） | EXDS + GS | P2 |
| 20 | BlockChat 屏蔽名单注册/删除/下发 | shard_013 `0x1402CEA40`（0x6E sub1：20 槽 ×13B @`obj+4056`，重复则文案 668，空槽写入后 `GDReqSaveNewBlockChat`）· `0x1402CEC70`（sub2 删除）· `0x1402CED80`（`GCBlockChatSendBlockedUsers`，`n20!=20` 定长循环）· DS 0xE9/00 读/01 写/02 删 | GS 全域 `BlockChat/0x6E/+4056` 零命中；DS `CBlockChatHandler.cs:7-18` 三 sub、`DataServerHost.cs:192-194` 三精确键 | **未实装（GS）** | GS 20 槽名单、CG 0x6E、GC 下发、命令、发送前过滤全缺；DS 已从「只读」升级为 00/01/02 三支（06b「DS 只有读」**已过期**） | GS + DS | P2 |
| 21 | 禁言 BanChat / BanPost | GObj `BanChatTime+4676` / `BanPostTime+4680`；普通聊天 `v4[131]&2`、whisper `v5[524]&2`；DS `CBanChatPostHandler` 落库 + 选角 20B 推送 | DS `CBanChatPostHandler.cs:8-77`、`CCharacterSelectHandler.cs:184-217` 已有；GS 不判 | **未实装（GS 生效面）** | GS 发前读 `BanChatTime/BanPostTime` 并拒绝/提示；`+524&2` 语义在 GS 无镜像 | DS + GS | P2 |

### 1.4 公会 / 联盟 / 公会战 / 匹配（9 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 22 | 7 条世界同态错误/中继路径 | shard_014：`0x140364770`（0x50 E2 00/02/04/05/06/07/A1..A4 判定序）· `0x140365390`（0x53 B1 00）· `0x140365BE0`（0xE1 result 16）· `0x140366E90`（0xE2 result 0x10）· `0x140367880`（0xE9 E2 03）· `0x140364A40`（0x51 无待定态=静默）· `0x140367600`（0xE6 confirm≠1=中继 8B） | `GameServerHost.cs:2635-2707`（0x50/0x53/0xE1/0xE2/0xE9/0x51/0xE6）；帧 `GuildProtocol.cs:84-106/281-334` | **已实装可用（仅错误/中继态）** | 0x50 只回 E2 04（目标无公会），忙/等级/名额/职业/gens 等 9 个子码全不可达；0x53 B1 00、E1 16、E2 10、E9 E2 03、0x51 静默、0xE6 中继是**世界同态忠实**，不是成功功能 | GS | P1（基座） |
| 23 | 公会成功路径：建会 0x55 / 答复 0x51 / 列表 0x52 / 会长登记 0x54 / 取消 0x57 / 视口 0x66 / 退会 0x53 成功支 | shard_014 `0x140366060`（0x55 名 8B@4..11 + 纹章 32B@12..43；失败 `C1 05 56 02`）· `0x140364A40`（0x51 接受后 `sub_140369D40` 加员 + DS `00 32 E0`）· `0x140364D80`（0x52 `C2 len E5 01` + 13B/员）· `0x140365F00`（0x54 会长登记）· `0x1403661E0`（0x57 清 0x140 态）· `0x140366D70`（0x66 60B 视口） | `GuildProtocol.cs:93`（0x56 构造器）·`:112-117`（0x96 申请弹窗）·`:266-278`（0x66）·`GameServerHost.cs:2621-2713` 均只解析/静默；0x52 连构造器都没有 | **未实装** | 0x55 建会请求未送 DS；0x51 成功支未接（`EvaluateResult` 零生产调用）；0x52 帧布局未取证；0x54/0x57 只解析；0x66 `BuildGuildViewport` 零调用；0x53 成功支未接 | GS + DS | P1 |
| 24 | 公会 GS 投影 `GuildProjection` | 原版 `+700` 公会号 / `+704` 对象指针 / `+1164` 状态字（0x100 待定、0x140 会长提问、0x380 联盟战）/ `+796` 待定对端 / `+1368` bit0 允许入会 | `GuildProjection.cs:67`（`Enabled` 默认 false）·`:82`（`UpsertGuild`）·`:130`（`BindPlayer`）·`:155`（`EvaluateJoin`）·`:260`（`EvaluateResult`）·`:411`（`EvaluateList`）；`GameServerHost.cs:264` 实例化、`:2734` 只调 `EvaluateJoin`；`ClientListener.cs:690/694` 的 `GuildHandle/GuildStateWord` 只是占位 | **已实装未接线** | `Enabled` 全仓无置真点；`UpsertGuild/BindPlayer` 零生产调用；`EvaluateResult/EvaluateList` 零生产调用；`GuildStateWord` 未被 `BuildGuildPlayerView` 读取（`:2800` 恒 0）；`GameServerHost.cs:2770-2778` 的 Accepted 支**仍故意回 E2 04**（成功帧布局未取证 + 无 DS 回灌） | GS + DS | P1 |
| 25 | GS→DS 公会 0x38 出口 | 原版 `sub_1404CA2E0` 发 DS；`GuildProtocol.cs:36-39` 标签：`00 30 E0` 建会、`00 32 E0` 加员、`00 33 E0` 删员、`53 00 F8` 解散、`05 00 FD` 会长登记、`00 E1/E2/E5/E6/E9 E0` 联盟族、`00 00 28` 匹配 | `GuildProtocol.cs:355-367` `BuildDataServerFrame`；`:382-395` 标签常量 | **未实装** | 全仓零调用（仅 SelfTest/注释）；`HandleGuildJoinRequest` 成功后没有 DS 帧；`0x38` 专用 32B 加员布局也未建 | GS | P1 |
| 26 | DS→GS 公会 0x38 入口 | DS `SendFrameAsDevsAsync` 所有回包 `[0]=0x38`（`DataServerHost.cs:1020-1038`）；`CGuildE0Handler` 回包 tag7=0x30/31/32/E5/E6/EB（`:203/397/447/747/788/840`） | `GameServerHost.cs:4247-4282` `OnDataServerFrame` 只识别 CommandReset、CharacterListReply、DgIdentity 0x02/03/04；0x38 其余帧**直接落到函数末尾丢弃**；`GuildProjection.UpsertGuild/BindPlayer` 无入口 | **未实装** | 需要 0x38 通用解包 + `[8]=head` 分派 + 公会 tag 解析 + 投影灌注；否则即使 DS 写了公会，GS 也永远不知道 | DS 已产出 + GS | P1 |
| 27 | 联盟 / 敌对 E1/E2/E5/E6/E9 | GS 侧：`0x140365BE0`（E1）/`0x140366E90`（E2）/`0x140366FB0`（E5）/`0x140367600`（E6）/`0x140367880`（E9）+ Lua `gObjUnionUpdateProc/gObjNotifyUpdateUnionV/gObjGetGuildUnionName/Number`；DS 侧 `G_Union/G_Rival` 与 `FUN_1400491E0/496A0/49B20` | `GameServerHost.cs:2646-2707`：E1 恒 16、E2 恒 0x10、E9 恒 E2 03、E6 只做 invite 中继；`GuildProtocol.cs:299-334` 中继构造器；DS `CGuildE0Handler.cs:36-40/118` 已实装 229/230/235 | **半成品** | E1/E2/E5/E9 成功支、联盟列表来源、GS→DS op229/230/235 触发全缺；E6 confirm=1 静默。★ 06a/15g「DS op 0/230/235 未实装」**已过期**（229/230/235 已于 10-24 补；op0 是原版 default no-op） | GS + DS | P2 |
| 28 | 公会战 0x61 + 战局 + 日志 | shard_014 `0x140366650`（0x61，位掩码 `0x37E10100FFFA00`，读公会记录 `+928` 等）；Lua `gObjGuildWarProc/Check/End/ItemGive/MasterClose/TargetGuildWarCheck`（shard_002/003）；DS `GuildWarLog` 只 INSERT | `GuildProtocol.cs:95-106/337-347`（错误帧/开战广播构造器）；`GameServerHost.cs:2708-2713` 只日志；无战局状态机 | **未实装** | 战局状态（等待/进行/结束）、伤害归属、胜负、奖励、掉线收尾全缺；`BuildGuildWarStart` 零调用；日志表无生产者 | GS + DS | P2 |
| 29 | 公会仓库 / 金库 | 06a 已核：S21 原版 `G_Warehouse/G_WHPassword/G_WHMoney` 零命中，DS Guild/GuildMember/GuildWarLog 无仓库列 | 无 | **原版亦无** | 不列为缺口；如做只需 DDL 兼容，不是功能面 | — | — |
| 30 | 公会匹配 0xED | shard_014 `0x140367CD0`（dword@4..7 原样转发 DS，标签 `00 00 28`）；老季 S13 `GuildMatching.cpp`、S16 `Game/GuildMatching.cpp` | `GameServerHost.cs:2842` 只描述 dword；`GuildProtocol.cs:69` 只登记；DS `0xED` 现为 `BanMacInfo` 探针（`DataServerHost.cs:469`），无公会匹配 handler；`FeatureCatalog.cs:34` 已标 `retired` | **半成品** | GS 不送 DS；DS 无对应 handler（旧 06a「FeatureCatalog 指向不存在文件」已修，但功能仍缺） | GS + DS | P3 |

### 1.5 个人商店（3 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 31 | 个人商店 0x7C 十一子码 + 会话容器 | ★ shard_016 `@sub_1404162C0 case 124LL`：`pkt[4]` 0..0xA 分别调 `sub_140275F50/276420/276C60/2774E0/277DC0/2787C0/279300/279580/2798D0/279DE0/27A210`；名映射器 `@sub_140280270 case 124`：ShopList / ShopListByItem / ShopItemList / ShopListByName / ShopBuyBundledItemInfo / ShopBuyItem / StoreSalesItemList / ShopBundledItemInfo / RegisterItem / WithdrawalItem / InterfaceOpen；`sub_1402798D0` 读 `+5192` 容器（`1584B × slot`、槽 <0x14、占用旗 `+12`；请求价格 @`+7/+11/+15`），`+1396` PShopOpen、`+1164&3` 互斥 | 主侧无 0x7C handler；`GameObjectProperties.cs:320-333` 只登记 12 个 PShop 偏移；`DuplicateItemGuard.cs:15-17` 把 `+5192` 20×5 列为未建模；`ClientCodeRemap.cs:37` wire 0x7C→内码 0x7C ⇒ 客户端可达但穿透丢弃 | **未实装** | 11 子码协议、20 个 1584B 单元（1584≈24B 头+5×312B 槽；是否即老账「20×5」待证）、价格/捆包/上架/下架/搜索/购买/接口开关全缺；★ 审计 A §2.3(b) 把 0x7C 判「原版真无 handler」**错误**，个人商店因此整块漏出 A 册 | GS | P1 |
| 32 | 个人商店持久化 0x7C/00-02 | DS `sub_14005F670/14005FFC0/140060990`：0x7C/00 读 2968B、01 登记物品（`PersonalShopRenewalList` 20×144=2880B，`INSERT/UPDATE Items`）、02 删除（32B 回帧） | DS `CPersonalShopHandler.cs:10-28` 三 sub、`DataServerHost.cs:270-272` 三精确键；GS 无 0x7C 协议 ⇒ 永不发 `0x38` 请求，DS 永不执行 | **未实装（GS 侧）** | GS→DS 请求帧、`0x38` 回包解析、上架/下架与容器同步；DS 仅存单角色物品，列表/搜索/购买的跨服数据源（其余 8 sub）待证 | DS 已就绪 + GS | P1 |
| 33 | 旧版个人商店搜索 0xEC/0x31、0xEC/0x33 | shard_016 `case 236LL` sub 0x31 → `sub_1404139D0`（`CGPShopSearchRecv`）、sub 0x33 → `sub_140413C70`（`CGPShopSearchLogRecv`）；`PShopSearchRecv` 串在 shard_012 | 主侧内码 0xEC 不在任何族（wire 0xEC→内码 0x33 卖物），无 handler | **未实装** | 旧搜索/搜索日志两码全缺；与 0x7C 新商店是否并存待证 | GS | P3 |

### 1.6 聊天 / 公告 / 聊天房（5 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 34 | GS 普通/地图/队伍/公会/公会公告/阵营频道（CG 0x00） | shard_016 `0x14041AED0`：`/`→`sub_140319C30` 命令；`~`→队伍 5 人（`dword_146DA3340`）；`@`→公会，`@>`→DS 公会公告（`0x38` 标签 `00 38 E0` 等）；`$`→gens（`v4[594]`）；其他→75 槽视口广播/地图广播（feature 13）；`[#%d]` 跨服前缀；正文起点 `[13]`、写 `p[136]=0` ⇒ 正文 ≤123B | 全仓零 `ChatProtocol`、零 0x00 handler；`GameObjectProperties.cs:132-134/704` 只有偏移；`LuaBridgeHost` 无聊天发送 | **未实装** | 整面：频道前缀分派、视口/地图/队伍/公会/gens 广播、字数门、冷却/限次、屏蔽/禁言判定、跨服前缀 | GS | P1 |
| 35 | 私聊 Whisper（CG 0x02） | shard_016 `0x14041B9E0`：目标名 @3..12；`+272 ChatLimitTime`、`+276` 冷却、`v5[524]&2` 禁言；在线直发（`sub_14041F720`，正文截 59B），离线走 DS `sub_1404CA2E0` 全局 whisper | 全仓零 0x02 handler；`FriendProtocol` 的 0xCB 是好友聊天房，不是 whisper | **未实装** | 在线查找、禁言、离线跨服、双向日志、目标不存在/自身文案全缺 | GS + DS | P1 |
| 36 | 公告 0x0D / `GCNoticeSend` | shard_016 `sub_1403EB490`：`C1 len 0D a3 a4 00 i16 a6 i32 a7 a8 3B 未取证 正文+NUL`，`len=正文+17`、正文起 `[16]`（GM 取证档 2026-10-23 仲裁） | `GmCommandProtocol.cs:661-705` 有正确构造器，但只被 GM 命令族调用，而 GM 宿主未接（00 §3）；`LuaBridgeHost.cs:433` `GcNoticeSend` 只入队 `{0x00}` 占位、`:460` `BuildNoticePayload` 猜测布局，`DrainOutbound` 生产零调用 | **半成品** | 正确构造器已存在但无生产发送者；Lua 占位帧不会被 drain；`BuildNoticePayload` 的 `C1 len type msg` 猜测**已被伪码推翻**（缺 0x0D、len 差 15、正文偏移错），且它本身零调用 | GS | P2 |
| 37 | 好友聊天房（GS↔EXDS↔ChatServer） | GS 0xCA→inner 0x66（`sub_14020CF70` `Chatroom create request`）、0xCB→0x74（`sub_14020DAA0` invite）；EXDS `0x66` 八步检查后发 A0 给 ChatServer、`0xA0` 回收后重建 52B 0x66 结果；ChatServer 5000 房/10 槽/30s 票据/离线重邀全部 A/B 逐字节一致 | GS 0xCA/0xCB 已在 `GameServerHost.cs:2542-2545` 转发；EXDS `:880-1080` 已接 A0/A1；GS 不收回程；`ChatRoomRegistry.cs:28-34` 等 ChatServer 侧完整 | **半成品** | 断点在 EXDS→GS：GS 未挂 `FrameReceived` ⇒ 0x66/0x74 结果帧全丢；旧 06c G3「GS 无建房发起端」**已过期**（发起端在 GS 0xCA/0xCB，早已接） | EXDS/CS 已就绪 + GS 回程 | P1 |
| 38 | 脏词过滤 / 聊天日志 | GS `[PathInfo] Filter` 配置面（`sub_140440320/14043F7F0`，是否作用于聊天未证）；ChatServer 伪码无词表；ChatServer `MESSAGE_LOG` 按日文件已 A/B 一致 | GS 零；`ChatServer MessageLog.cs` 已有 | **待证** | 脏词：S21 是否有 GS 侧词表未证；聊天日志：ChatServer 侧真通，GS `WriteChatLog` 零消费 | GS + CS | P3 |

### 1.7 仓库 / 跨服移动（2 行）

| # | 功能 / 码族 | 原版证据 | 主侧 file:line | 状态 | 缺哪支 | 依赖 | 优先级 |
|---|---|---|---|---|---|---|---|
| 39 | 仓库 0x81/0x82/0x83 + DS 0x05 读写 | shard_012 `@sub_140280270 case -127/-126/-125`：`CGWarehouseMoneyRecv` / `CGWarehouseClose` / `CGWarehousePasswordRecv`；DS `0x05/00` 读 6000B+Money+pw、`0x05/30` 写、`0x05/40` 罚金；GS 0x24 存储移动的 sFlag=22（仓库源） | GS 无 0x81/82/83 handler；`HandleItemMove` 只认 sFlag=0 背包源，其余（含仓库 22）回 24B 拒绝帧（`GameServerHost.cs:3600-3669`）；DS `WarehouseHandler.cs:7-18`、`DataServerHost.cs:147-149` | **未实装（GS）** | 仓库打开/装载/金钱/密码/关闭、0x24 仓库源成功路径、0x38 回包解析全缺；DS 已就绪但 `CaptureOnly=1` | DS 已就绪 + GS | P1/P2 |
| 40 | 跨服移动 0xAF | shard_016 `@sub_1404162C0 case 175LL`：sub1→`sub_1404D6B30`（正文缺失）、sub2→`sub_1404D79F0`（地图 18..23/53 七路，`sub_1404DA8B0`+`sub_1404B2A40`、写 `+1372` tick）、sub3→`sub_1401B9700`；同日志串实现体 `sub_14041CC00` 校验 4 个全局字段后置 `+28/+29/+92/+96/+100`、`+3433=1`，发 48B `C1 30` 给 JoinServer；回程 `JGMapServerMoveAuthRecv` `sub_1403A2F40` 处理 1/5/8/9/10 结果并装载账号/角色/地图 | `TradePartyProtocol.cs:89-90/101` 只有常量与族判；`GameServerHost.cs:2189-2214` 过门后静默；`OnJoinServerFrame` 只解析登录回包（`:4499-4504`）；JoinServer 侧无 move-auth | **未实装** | 客户端 0xAF 三分支、48B JoinServer 请求、JG 回程、账号/角色切换、七路地图门全缺；★ GS 与 JoinServer **两侧都缺**，不是单侧 | GS + JS | P2 |

**覆盖表计数：40 行 = 已实装可用 3（#8/#14/#22）· 已实装未接线 5（#2/#3/#4/#10/#24）· 半成品 10（#1/#7/#16/#17/#18/#19/#27/#30/#36/#37）· 未实装 19（#5/#6/#9/#11/#13/#15/#20/#21/#23/#25/#26/#28/#31/#32/#33/#34/#35/#39/#40）· 原版亦无 2（#12/#29）· 待证 1（#38）。**

---

## 二、哪些已经真通 / 哪些只是「世界同态忠实」

> 这一节专门防止把「已实装的错误路径」读成「全缺」，也防止把「有帧层」读成「已通」。

### 2.1 严格端到端、玩家可用的完整功能：**0 条**

- 交易：不可开窗、不可上架、不可确认、不可回滚。
- 组队：不可建队、不可邀请、不可踢人；0x42 列表即使回也客户端不可达。
- 好友：可发请求，但客户端收不到任何结果；列表/邮件/在线态全不完整。
- 公会：只能收到「无公会/失败」类错误帧；不能建会、入会、退会、看成员、开战、结盟。
- 个人商店：客户端发 0x7C 被穿透丢弃。
- 聊天：地图打字、私聊、公告、聊天房全部无玩家可见结果（聊天房链路在 EXDS/ChatServer 内部是通的，但结果回不到 GS）。
- 仓库：客户端 0x81/82/83 穿透丢弃；0x24 仓库源被明确拒绝。
- 跨服移动：0xAF 穿透丢弃。

### 2.2 已经「真」的片段（按其真实边界记账）

| 片段 | 真到什么程度 | 证据 |
|---|---|---|
| 0x42 空队伍列表 | 原版同世界状态（无人有队）下就是 `C1 05 42 00 00`，主侧逐字节一致；但内码 0x42 无 wire 源、客户端不可达，原版 case 亦死码 ⇒ **忠实但不可用** | `GameServerHost.cs:2202-2206`、`TradePartyProtocol.cs:307-313`、`ClientCodeRemap.cs:15-18` |
| 公会 7 条错误/中继路径 | 0x50 E2 04、0x53 B1 00、0xE1 16、0xE2 0x10、0xE9 E2 03、0x51 静默、0xE6 中继 8B —— 在「无人有公会」的世界状态下与原版同帧；这是**错误面覆盖**，不是公会功能 | `GameServerHost.cs:2635-2707`、`GuildProtocol.cs:84-106/281-334` |
| 好友 11 码上行 | 五重门→inner→0xE1 隧道逐字节；EXDS 侧 `0x60/0x62/0x63/0x64/0x65/0x66/0x74` 已能处理并回帧（0x60 C2 列表除外）；**断在 GS 不收回程** | `FriendProtocol.cs:34-47/170-334`、`GameServerHost.cs:2506-2588`、`EXDataServerHost.cs:349-395/654-760` |
| DS 侧持久化（不是 GS 可用） | BlockChat 0xE9/00-02、仓库 0x05/00·30·40、个人商店 0x7C/00-02、公会 0xE0 建/删/加员 + 229/230/235 都有真实 handler 和 SQL；**但 ~~`CaptureOnly` 默认 true，DS 写入早退~~ ⇒ 2026-10-25 订正：DS 出厂 ini 现值 `:25 = 0`（交付真开库），早退仅存在于缺键回落态；本行的真断点是「GS 不发请求/不收回包」**；且 GS 不发请求/不收回包 | `CBlockChatHandler.cs:7-18`、`WarehouseHandler.cs:7-18`、`CPersonalShopHandler.cs:10-28`、`CGuildE0Handler.cs:30-45/118`、`DataServerOptions.cs:26` |
| ChatServer 房间 | 房间表/票据/广播/离线重邀在 ChatServer 内部是真链（A/B 逐字节一致）；**但客户端进不去**，因为 GS 不回投 0x66/0x74 结果 | `ChatRoomRegistry.cs:28-34/121-152`、`ChatServerHost.cs:435-549`、`EXDataServerHost.cs:880-1080` |
| 0x0D 公告构造器 | `GmCommandProtocol.BuildNoticeFrame` 的布局已按 `sub_1403EB490` 仲裁（len=正文+17、正文起 16、3B 尾域待证）；**但只有未接宿主的 GM 命令在用**，Lua 侧仍是占位 | `GmCommandProtocol.cs:661-705`、`LuaBridgeHost.cs:433-469` |

### 2.3 明确「原版亦无」的两项（不列缺口）

1. **公会仓库/金库**：S21 原版 DS 三表无仓库列，`G_WH*` 全目录零命中；老季 IGCN 的 `G_Warehouse/G_WHPassword/G_WHMoney` 只有 DDL、运行时无读写 ⇒ 不是功能面。
2. **经典队伍队长转让**：原版 `sub_1404E3420` 只读 `+2152` 队长旗，无转让写点；老季 S13/S16/MuEmu-CS 也无经典队转让。**注意**：PartyMatching 0xEF/7 确有 `CGReqPartyLeaderChange`，那是匹配队长的变更，不等于经典队转让（15h「全部无队长转让」需按此收窄）。

---

## 三、Top 缺口（P0→P3）

> **P0：本册 0 条。** 社交经济不承担「进世界/存档/有对象可交互」，按 00 口径不占 P0；但交易复制是最高经济风险，放在 P1 首位。

### P1-1 交易五码状态机 + 32 槽容器 + AntiDup + 回滚/掉线（交易整链）

- **缺什么**：五码的 `+792` 伙伴、`+1164` 状态、`+1208` 金额、`+1212` 确认、`+5360` AntiDup 标志；32 槽 ×312B 容器与 32B 归属表；取消/掉线回滚；成功交换的金额/物品互移与清状态。
- **原版证据**：shard_019 `0x1404E8D00`/`0x1404E9B10`/`0x1404E77A0`/`0x1404E7C40`/`0x1404E72C0`；容器 `0x1404EAA90`；掉线 `0x1404EB2B0`；16 组 `[AntiDup][Error Code …]`（545488/545489/545490/545491/52/53/54/55/56/61/12/13/2/3/-1111）。
- **主侧**：`GameServerHost.cs:2189-2214`（只日志）、`TradePartyProtocol.cs:66-78/215-274`（构造器零调用）、`TradeSession.cs:55-66/206`（零 `new`）、`TradeAntiDup.cs:286`（零调用）、`TradeRollback.cs:97`（零调用）；`GameServerHost.cs:764` 断线只存档。
- **依赖**：GS 本地；物品/金额最终随角色存档链落库（01b），交易本身无独立 SQL。
- **最小验收**：两客户端 `请求→应答→双方加物品/金额→双方确认` 后物品与 Zen 互换且数量不变；任一方取消/掉线，物品原样回背包、无丢失；注入相同 `Serial+SerialServer` 的两件物品，确认瞬间拒绝 + 双人红字 + 断线 + `[AntiDup]` 日志；重启后资产与操作前一致。

### P1-2 公会端到端：DS 0x38 双向 + 投影灌注 + 成功路径

- **缺什么**：GS→DS 的 `BuildDataServerFrame` 发送点（建会/加员/删员/解散/会长登记）；DS→GS 的 0x38 解包与 `UpsertGuild/BindPlayer`；`Enabled=true`；0x50 成功支发 `C1 05 96` 并置双侧待定；0x51 调 `EvaluateResult` 并加员；0x52 列表；0x55/0x66 构造器接线。
- **原版证据**：shard_014 `0x140364770`（0x50 全判定序，成功 `C1 05 96`）、`0x140364A40`（0x51 接受→加员→DS `00 32 E0`）、`0x140364D80`（0x52 `C2 len E5 01`+13B/员）、`0x140366060`（0x55 8B 名+32B 纹章）、`0x140366D70`（0x66 60B）、`0x140365390`（0x53）；DS 回包统一 `0x38`（`DataServerHost.cs:1020-1038`）。
- **主侧**：`GuildProjection.cs:67/155/260/411`；`GameServerHost.cs:264/2734/2770-2778`；`GuildProtocol.cs:355`（零调用）；`GameServerHost.cs:4247-4282`（0x38 丢弃）。
- **依赖**：DS 建会/删会/加员 + 229/230/235 已就绪，但 ~~`CaptureOnly=1`~~（**2026-10-25 订正：DS 出厂 ini 现值 0**）；⚠ **新判定（订正单 3.15）**：`op229/230/235` 关系写支回帧**仍只直回请求方**，原版主回帧走 20 槽广播带 origin（注释"另发 416B"系误判）⇒ **DS 补的广播 GS 也不消费**（GS 零 `0xE0` 消费者）；DS 侧 0x38 回包构造已就绪（当前 GS 不发请求 ⇒ 无流量），只缺 GS 解析与灌注。
- **最小验收**：A 建会（DS 落库、纹章 32B、结果 0）→ B 申请（A 收到 `C1 05 96`）→ A 接受（B 入会、DS 加员、双侧待定清）→ 0x52 列表显示成员 → B 退会/被踢（B1 00/成功）→ 双端重启后公会关系仍在；全程不再出现有效操作恒 E2 04。

### P1-3 GS 上游回程总入口（EXDS 帧 + DS 0x38 通用分派）

- **缺什么**：`StartUpstream` 给 EXDS 挂 `FrameReceived` + E1 解包 + inner 0x60/0x62/0x63/0x64/0x65/0x66/0x74/0xA0/0xA2 回投；`OnDataServerFrame` 的 0x38 通用解包（`[8]=head`）与公会/仓库/个人商店/黑名单 tag 分派。
- **原版证据**：EXDS 回推 `sub_140005BF0`（E1 封装）、`sub_140008140`（C2 好友列表）、`sub_140005480/140005800/140006F70`（邮件）；DS 统一 0x38（`DataServerHost.cs:1020-1038`）。
- **主侧**：`GameServerHost.cs:903-911`（EXDS 无 FrameReceived）、`:4247-4282`（0x38 白名单只有 3 类解析器）。
- **依赖**：EXDS 好友 0x60/0x62–0x66/0x74 已就绪；DS 侧 0x38 回包构造已就绪（当前无 GS 请求 ⇒ 无流量）；这是**一条改动解锁多面**的最高杠杆点。
- **最小验收**：好友添加→客户端收到 `C1 1A 65` 结果；0x62 在线变化推送到达；聊天房创建→客户端收到 52B 0x66 结果（地址/房号/票据）并能进 ChatServer；公会 DS 回包能进 GS 投影。

### P1-4 组队生命周期 + 队伍表写入者 + 0x43 踢人

- **缺什么**：0x40/0x41 状态机与 `+692/+696/+788/+2140/+2152`；`GameObjectPartyTable` 生产写入/清理；0x43 `CGPartyDelMemberRecv`；0x42 44B 记录。
- **原版证据**：shard_019 `0x1404E4860`/`0x1404E51F0`/`0x1404E44F0`/`0x1404E3420`；`dword_146DA3340` 140B/队；`0x1404E6930` 人数。
- **主侧**：`TradePartyProtocol.cs:80-84/289-313`、`GameObjectPartyTable.cs:78-95/111-136`、`GameServerHost.cs:2189-2214`。
- **依赖**：GS 本地；组队经验另接 `CombatPipeline`。
- **最小验收**：A 邀请 B→B 接受→0x42 列表 2 条 44B 记录（名字/地图/坐标正确）→A 踢 B（0x43）→B 离队；A 掉线队伍解散/成员清理；`IsParty/GetMemberIndex/GetPKPartyPenalty` 与内存表一致；组队经验按人数/等级表结算。

### P1-5 聊天基础面：频道 + whisper + 禁言 + 公告

- **缺什么**：CG 0x00 前缀分派（`/`/`~`/`@`/`@>`/`$`/普通/地图带服号）、CG 0x02 whisper（在线/离线/跨服）、字数上限/冷却、`BanChatTime/BanPostTime` 判定、0x0D 公告生产发送。
- **原版证据**：shard_016 `0x14041AED0`（普通/频道）、`0x14041B9E0`（whisper）、`0x1403EB490`（0x0D，len=正文+17、正文起 16）；`sub_140319C30`（`/` 命令）；`sub_1404CA2E0`（离线 whisper 走 DS）。
- **主侧**：全仓零聊天 handler；`GameObjectProperties.cs:132-134/704` 只有偏移；`GameServerConfig.cs:38/275` `WriteChatLog` 无消费者；`GmCommandProtocol.cs:690` 构造器只被未接宿主的 GM 命令调用；`LuaBridgeHost.cs:433/460/165`（占位、错布局、无人 drain）。
- **依赖**：GS 本地；跨服 whisper 依赖 DS；命令面依赖 GM 宿主；聊天房另见 P1-3。
- **最小验收**：地图打字同屏回显/广播；`~` 只发队伍、`@` 只发公会、`@>` 写公会公告、`$` 走 gens、`/` 进命令；whisper 在线直达/离线跨服；被禁言者发言被拒并收到提示；0x0D 帧与 `sub_1403EB490` 布局一致（抓包核对 len 与正文偏移）。

### P1-6 个人商店 0x7C 整族 + 容器 + 持久化

- **缺什么**：0x7C 11 子码协议、`+5192` 的 20 个 1584B 单元（1584≈24B 头+5×312B 槽，是否即老账「20×5」待证）、价格/捆包/上架/下架/搜索/购买/接口开关、GS→DS 0x38 请求与回包、上架/成交时点的查重。
- **原版证据**：shard_016 `@sub_1404162C0 case 124LL`（11 个真实 handler 调用）、shard_012 `@sub_140280270 case 124`（11 个具名 CG）、`sub_1402798D0`（`+5192` 1584×slot、`+1396 PShopOpen`、`+1164&3`）、`sub_1402787C0`（购买）、`sub_14027A210`（接口开）；DS `sub_14005F670/14005FFC0/140060990` 与 `PersonalShopRenewalList` 20×144。
- **主侧**：仅 `GameObjectProperties.cs:320-333` 12 个偏移；`DuplicateItemGuard.cs:15-17` 把 `+5192` 列为未建模；无 0x7C handler、无容器、无 DS 请求。
- **依赖**：GS 协议/容器为主；DS 0x7C/00-02 存储已就绪（~~`CaptureOnly=1`~~ ⇒ **2026-10-25 订正：DS 出厂 ini 现值 `:25 = 0`**；真断点是 **GS 对 DS 的 0x7C 零发送点** ⇒ DS 的 0x7C handler 属"可达但永不被调"）；其余 8 sub 的列表/搜索数据源待证。
- **最小验收**：A 开摊/上架 1 件（价格 Z/B/S/C）→B 搜索到并购买→物品与货币双方正确、A 摊位减少→A 下架/关摊→重启后 `PersonalShopRenewalList` 与摊位一致；相同 Serial 上架/成交被拒并断线。

### P2 级（按依赖/影响排序）

1. **联盟 E1/E2/E5/E9 成功支 + GS→DS 229/230/235 触发**：DS 已实装，GS 全缺；E6 中继是唯一已通片段。最小验收：两会结盟/宣战/退盟/除名，双方 `G_Union/G_Rival` 正确，E9 列表返回成员。
2. **公会战 0x61 + 战局 + GuildWarLog 生产者**：原版 Lua `gObjGuildWar*` 六函数；主侧零战局；DS 只有 INSERT。最小验收：宣战→开战广播 `C1 0D 62`→计分→结束→日志落库→奖励发放。
3. **仓库 0x81/0x82/0x83 + 0x24 仓库源 + DS 0x05**：DS 已就绪；GS 无入口、0x24 仓库源明确拒绝。最小验收：开仓读 6000B、存取物品/金钱、改密码、重启一致。
4. **BlockChat 0x6E + DS 0xE9 00/01/02 + 发送前过滤**：DS 三支已就绪；GS 20 槽名单/注册/删除/下发全缺；过滤消费点待证。最小验收：注册/删除/上限 20/重复提示 668/重登列表下发/被屏蔽者消息按原版语义被过滤（消费点先取证）。
5. **BanChat/BanPost GS 判定**：DS 落库+选角推送已就绪；GS 发前不判。最小验收：封禁账号发言/发公告被拒并回提示，解封后恢复。
6. **0xAF 跨服移动**：GS 三分支 + 48B JoinServer + JG 回程；JoinServer 侧也无 move-auth。最小验收：客户端 0xAF→JS 收到 48B→JS 回 JG→GS 装载账号/角色/地图，错误码 5/8/9/10 正确。

### P3 级

- 公会匹配 0xED（GS 只日志，DS 无 handler；`FeatureCatalog` 已 retired）。
- 旧个人商店 0xEC/31/33 搜索/搜索日志。
- 脏词过滤（S21 只有 `[PathInfo] Filter` 配置面，是否作用于聊天待证）。
- GS 侧聊天日志 `WriteChatLog` 消费（ChatServer `MESSAGE_LOG` 已真通）。
- 好友在线态自动登记（选角/进图自动发 0x60）——是否原版行为待证。

---

## 四、依赖边界与跨进程链断点

### 4.1 逐面边界

| 面 | GS 侧现状 | 对端现状（只核依赖点） | 断点 / 结论 |
|---|---|---|---|
| 交易 | 帧层 + 三件套类，零接线 | 无跨进程依赖（交易本身不写库） | **纯 GS 缺口**；容器/回滚/AntiDup 都已写好，差状态机与宿主调用 |
| 组队 | 帧层 + 空表 | 无跨进程依赖（经验配置在 GS） | **纯 GS 缺口**；差建队/入队/踢人/掉线清理与表写入者 |
| 好友 | 11 码上行已通 | EXDS `0x60/0x62/0x63/0x64/0x65/0x66/0x74` 已处理并回帧；C2 列表未发、邮件 0x70–0x73 未实现、`T_FriendMail` 无仓储 | **双断点**：EXDS→GS 无 `FrameReceived`；EXDS 自身 C2 列表/邮件仍缺 |
| 黑名单 | 0 | DS `0xE9/00-02` 全就绪；选角可推列表 | **GS 缺 CG 0x6E + 20 槽名单 + 过滤**；DS 已不是「只读」 |
| 公会 | 错误/中继帧；成功/投影未接 | DS `0xE0` 建/删/加员 + 229/230/235 就绪，回包统一 0x38 | **双向断点**：GS 不发 `0x38`（`BuildDataServerFrame` 零调用）+ GS 不收 `0x38`（`OnDataServerFrame` 白名单） |
| 个人商店 | 仅 12 个偏移 | DS `0x7C/00-02` 存储就绪 | **GS 整缺 0x7C 协议/容器**；DS 等 GS 请求 |
| 聊天频道/whisper | 0 | 无（GS 本地） | **纯 GS 缺口** |
| 聊天房 | 0xCA/0xCB 上行已转 EXDS | EXDS 0x66/0x74→ChatServer A0/A1 已通；ChatServer 完整 | **断在 EXDS→GS 回程**；旧「GS 无发起端」已过期 |
| 公告 0x0D | 正确构造器在 GM 族，未接宿主；Lua 占位 | 无 | **GS 发送点缺失**；构造器本身已按伪码仲裁 |
| 仓库 | 无入口；0x24 仓库源拒绝 | DS `0x05/00·30·40` 就绪 | **GS 缺 0x81/82/83 + 0x38 解析**；DS 等 GS |
| 跨服 0xAF | 只有常量/族判 | JoinServer 无 move-auth handler | **GS 与 JS 两侧都缺**；不是单侧接线问题 |

### 4.2 全局前置：~~`CaptureOnly`~~ ⇒ **2026-10-25 订正：DS 侧前置已不是 CaptureOnly，而是 GS 触发面**

- ~~`S21-DataServer/src/DataServerOptions.cs:26` 默认 `true`、`DataServer.ini:15` `CaptureOnly=1`；所有 DS handler 在 `if (_options.CaptureOnly) return;` 早退。~~ ⇒ **2026-10-25 订正（订正单 §二）**：出厂 ini 现值 = **`DataServer.ini:25 CaptureOnly = 0`（交付真开库，已落码·配置级）**；行号现值 `DataServerOptions.cs:49`（代码默认 `true`）/ `:138`（**缺键回退 `true`**）/ `IntegrationSelfTest.cs:32`（台架 `true`）。早退点现值 = 现跑 `grep -rn "CaptureOnly" S21-DataServer/src --include=*.cs | grep -c return`（本轮 **195 处**，⚠不写死）⇒ "一行都不会执行"在默认交付态**不成立**；残余陷阱 = **ini 缺文件/缺键 ⇒ 静默回落观测态且无 WARN**。
- EXDS 同样有 CaptureOnly 写侧开关（`EXDataServerHost.cs:549/713/767` 等）——**EXDS 的默认值口径与 DS 不同，本册不代为订正**，见 EXDS 侧册（`_功能面对照/23-EXDS-*`、`S21-EXDataServer/docs/*`）。
- ⇒ ~~本报告所有「DS 已就绪」都是**潜伏代码**；在关 CaptureOnly 前…~~ ⇒ **2026-10-25 订正（订正单 3.3）**：「DS 已就绪但打不到」仍成立，**根因换成 GS 触发面**：GS→DS 生产发送点现值 **7 个**（旧账 4 个已过期）、以 **92 head** 为分母 = **85 族零发送点**（旧「60/66」过期）；`GuildProtocol.BuildDataServerFrame`（现值 `:355`）**仍 0 caller**；反向 **DS 回帧 GS 只消费 6 个 head**（`0x01-04`/`0x07`/`0x0F`），其余落 `GameServerHost.cs` 的 `_unhandledDataReplies` ⇒ **`0xE0`/`0x05-01`/`0xF8-3A`/`0x1E`/`0x20`/`0x21`/`0x72`/`0x11` 零 GS 消费者（DS 补的广播 GS 不消费）**。**根因在 GS lane**。DS 侧现值唯一承载点 = `S21-DataServer/docs/DataServer_现状总账_2026-09-14.md` 顶部现值表 / 合流册 `_功能面对照/29-DS-*.md`。跨进程验收的前置由"灰度关 CaptureOnly"改为"**GS 侧补发送点 + 接回帧消费端**"。

### 4.3 跨进程链断点清单（按修复顺序）

1. **GS→DS 出口断**：公会/仓库/个人商店/BlockChat 没有 `0x38` 发送点；`GuildProtocol.BuildDataServerFrame` 是唯一通用构造器却零调用。
2. **DS→GS 入口断**：DS 的 Devs 回包统一 `[0]=0x38`（`DataServerHost.cs:1020-1038`），GS `OnDataServerFrame` 只认 3 类解析器，其余全部落到函数末尾丢弃。
3. **GS→EXDS 上行通**：好友 11 码、0xCA/0xCB 都能到 EXDS。
4. **EXDS→GS 回程断**：`StartUpstream` 未给 EXDS 挂 `FrameReceived`（`GameServerHost.cs:903-911`）⇒ 0x60/0x62/0x63/0x64/0x65/0x66/0x74/0xA0/0xA2 全部丢。
5. **EXDS→ChatServer 通**：0x66/0x74 发 A0/A1，A0/A2 回收并重建 0x66/0x74 结果；ChatServer 侧完整。
6. **GS→JS 断**：0xAF 48B 不发；JoinServer 无 move-auth；JG 回程 `sub_1403A2F40` 无 GS 侧对应解析。
7. **GS 会话关闭链断**：`SessionClosing` 只存档（`GameServerHost.cs:764`），无交易/组队/公会/商店清理。

---

## 五、本轮新发现 / 推翻的旧结论 / 仍待证

### 5.1 新发现（一手）

1. **审计 A 的 0x7C/0x6E「原版真无 handler」是误判**：
   - `shard_016 @sub_1404162C0 case 124LL` 有 11 个真实个人商店 handler 调用；`shard_012 @sub_140280270 case 124`（`pkt[4]` 子码）有 11 个具名 `CGPersonalShopRenewal*`。
   - `case 110LL` 有 `0x6E sub1→sub_1402CEA40 / sub2→sub_1402CEC70`；名映射器 `case 110` 两个 `CGBlockChat*`。
   - 结论：**个人商店和 BlockChat 都不是「原版没有」，而是整块真缺口**；A 册 §2.3(b)/§3.2 的 59 个「真无」至少这两个要撤回。
2. **个人商店容器口径可闭合**：`sub_1402798D0` 以 `1584B` 步长访问 `+5192`、槽号 `<0x14`（20）；`DuplicateItemGuard.cs:15-17` 记「PersonalShop 20×5」。1584 ≈ 24B 头 + 5×312B 槽 ⇒ **20 组 ×5 物品槽**是自洽的（头部 24B 精确布局待证）。
3. **0x43 踢人整码缺失**：`case 67LL → sub_1404E3420(...,1,0)`，wire 0xC3→内码 0x43；主侧连常量都没有。旧 06b/15h 只谈 0x40/41/42，漏了这一码。
4. **0x86 是幽灵头**：`0x86` 是 wire 码，映射到内码 0x41；A 册的「0x86 43 行」是索引把子码/别名提升成 head 的又一例。真正的独立码是 0x43（踢人）。
5. **PartyMatching 确有队长变更**：`0xEF sub7 = CGReqPartyLeaderChange`。15h 的「队长转让：所有赛季皆无」只对经典队伍成立。
6. **0xAF 有三子码 + 七路地图门**：`case 175LL` sub1/sub2/sub3；sub2 对地图 18..23/53 七路 `sub_1404DA8B0` + `sub_1404B2A40`；同日志实现体 `sub_14041CC00` 校验 4 个全局字段后发 48B `C1 30` 给 JoinServer，JG 回程 `sub_1403A2F40` 处理 1/5/8/9/10。主侧只有常量，JoinServer 也零实现。
7. **0x0D 的正确布局已存在但不可达**：`GmCommandProtocol.BuildNoticeFrame`（len=正文+17、正文起 16、`[13..15]` 3B 待证）只被未接宿主的 GM 命令使用；`LuaBridgeHost.GcNoticeSend` 仍入队 `{0x00}` 占位，`DrainOutbound` 生产零调用。
8. **DS 回包统一 0x38 是全局咽喉**：`SendFrameAsDevsAsync` 无条件写 `[0]=0x38`（`DataServerHost.cs:1020-1038`）；GS 的 `OnDataServerFrame` 只认角色三族 ⇒ 不仅是「公会没有 0x38 回灌」，而是**所有非角色 DS 回包都被丢**。
9. **仓库 CG 码是 0x81/0x82/0x83**（金钱/关闭/密码），不是 0x05；0x05 是 DS 持久化。主侧三码全无，0x24 仓库源被明确拒绝。
10. **`BuildNoticePayload` 的旧猜想有三处硬错**：无 0x0D 头、`len=正文+2`（应为 +17）、正文起 `[2]`（应为 16）；且该函数零调用。它不能与 `GmCommandProtocol.BuildNoticeFrame` 并存发出。

### 5.2 推翻 / 已过期的旧结论（逐条标）

| 旧结论 | 出处 | 本轮判定 | 依据 |
|---|---|---|---|
| 「0x7C 原版真无 handler」 | A 册 §2.3(b)/§3.2 | **已推翻** | 分派器 case 124 11 个真实调用 + 名映射器 11 个具名 CG |
| 「0x6E 原版真无 handler」 | A 册 §2.3(b)/§3.2 | **已推翻** | 分派器 case 110 sub1/sub2 + 名映射器 `CGBlockChatRegisterUser/DeleteUser` |
| 「GS 无 ChatServer 建房发起端」 | 06c G3 | **已过期/收窄** | GS 0xCA→EXDS 0x66、0xCB→0x74 已在 `GameServerHost.cs:2542-2545` 转发；EXDS `:880-1080` 已接 ChatServer；真正缺的是 EXDS→GS 回程 |
| 「EXDS 0x64 只记日志、0x60 被改成在线名册」 | 06b G5 / 15h #11 | **已过期** | EXDS `:654-760` 已 `WaitFriendDelAsync/FriendAddResultAsync` 并回 0x64/0x65 结果；`:404-436` 0x60 已 `LoadFriendTableAsync` + 0x62 扇出；仍缺 C2 列表 |
| 「BlockChat DS 只有读侧」 | 06b G4 | **已过期** | DS `CBlockChatHandler.cs:7-18` 已有 0xE9/00 读、/01 INSERT、/02 DELETE，`DataServerHost.cs:192-194` 三精确键 |
| 「DS 联盟/敌对 op 0/230/235 未实装」 | 06a §三-2 / 15g K8 | **已过期** | `CGuildE0Handler.cs:36-40/118`：229/230/235 于 2026-10-24 实装；op0 是原版 default no-op |
| 「FeatureCatalog 的 CGuildMatching 指向不存在文件」 | 06a-6 / 15g K12 | **已过期** | `FeatureCatalog.cs:34` 已改 `retired`、路径空；功能仍缺但「虚标 sql-ready」的记载不再成立 |
| 「交易/组队/好友 9 码全在 GameServerHost:948」 | A 册 §1.1 | **行号过期** | 当前入口 `GameServerHost.cs:1028`（族判）/`:2189`（handler）；0x86 是幽灵头 |
| 「0x42 是可用组队列表」 | A 册 2.1「已实装」 | **需收窄** | 内码 0x42 无 wire 源（`ClientCodeRemap.cs:15-18`）⇒ 客户端不可达；原版 case 亦死码，「已实装」只指代码忠实 |
| 「15h：队长转让所有赛季皆无」 | 15h #3 / 结构性差异 #6 | **部分推翻** | 经典队无；PartyMatching 0xEF/7 `CGReqPartyLeaderChange` 存在 |
| 「06c：whisper 内查 BlockChat」 | 06c G2 | **需订正** | `0x14041B9E0` 内是 `v5[524]&2` BanChat，不是 20 槽 BlockChat 名单；名单消费点本轮未定位（待证） |
| 「0xD460 是 EXDS→GS 邮件结果」 | 06b G3 / FriendProtocol 注释 | **需订正** | `0x14020D460` 日志串为 `JoinServer Send Mail result`，result/guid 来自 `a2+16/+20`，扣 1000 后发 `C1 08 41` ⇒ 至少不是纯 EXDS 回程 |
| 「GuildProjection 零生产调用者」 | 00 §3 / 10-23 前结论 | **已部分过期** | `GameServerHost.cs:264` 已实例化、`:2734` 已调 `EvaluateJoin`；但 `Enabled=false`、无 DS 灌注、`EvaluateResult/List` 仍零调用、Accepted 支仍回 E2 04 |
| 「0x05 仓库族 DS 只有 sub0x40」 | 11 号 §0x05 行 | **已过期** | `WarehouseHandler.cs:7-18` 已 00/30/40 三支，`DataServerHost.cs:147-149` 三精确键 |
| 「0x7C 个人商店 DS 只有 1 条注册、无 sub」 | 11 号 §0x7C 行 | **已过期** | `CPersonalShopHandler.cs:10-28` 三支，`DataServerHost.cs:270-272` 三精确键 |

**仍需保留的旧结论（本轮复核成立）**：06b G1（交易 AntiDup/状态机缺失）、G2（PartyMatching 整族）、G6（队伍表无写入者）、G7（组队经验零代码）；06c G1（GS 频道聊天整面）、G2（whisper 缺失）、G4（聊天冷却）、G5（BlockChat GS 生效面）、G6（BanChat GS 不拦）、G7（MultiPostList GS 不请求）；06a G1/G2/G3（公会对象、联盟、公会战）在**功能层**仍成立，只是 DS 侧进度与 GS 投影状态需按本节更新。06c G8 的 ChatServer 侧日志已关闭，只剩 GS `WriteChatLog` 消费面。

### 5.3 仍待证（不要写成结论）

1. **个人商店其余 8 个 sub 的数据源**：列表/搜索/购买是 GS 内存广播、DS `PersonalShopRenewalList` 全表、还是 EXDS？本轮只确证 GS 11 子码与 DS 0x7C/00-02 存储；跨服/全服列表通道未穷尽。
2. **`+5192` 容器头部 24B 的精确布局**：1584B 步长、`+12` 占用旗、价格 `+7/+11/+15`、`+1580..+1592` 的字段归属；`PShopCustomSellTimeDisconect` 的离线摊位语义。
3. **0xAF sub1 正文**：`sub_1404D6B30` 在伪码库行数 0；48B 布局与四字段校验来自同日志串的 `sub_14041CC00`，是否为同一路径需确认。
4. **BlockChat 的发送前消费点**：0x6E/DS 0xE9 已确证；whisper/general 内未见 `+4056` 读，过滤到底在 GS 哪个函数或客户端，未定位。
5. **0x52 公会列表 13B/员布局**、**0x51 成功支 DS 32B 载荷布局**、**0x55 建会成功回帧的完整字段**：06a/`GuildProjection` 均标未逐行核完。
6. **聊天频道颜色/gens 细节**、`[PathInfo] Filter` 是否用于聊天拦词、`ChatWaitTime` 运行期值。
7. **好友列表 C2 帧布局**：EXDS `:432-435` 自陈未钉死（MailTotal/好友数/每好友状态字节偏移）。
8. **原版是否在选角/进图自动发 0x60 ConnectMember**：主侧只在收到 0xC0 时发；若无自动点，好友在线名册会依赖客户端打开好友窗。
9. **交易成功是否有交易专属落库**：handler 内未见 SQL，倾向「内存交换 + 角色存档链」；需回 `sub_14035BA90/14039CB70/14035C240` 逐层确认。
10. **DS ~~`CaptureOnly` 关闭后~~ 的写侧正确性**（**2026-10-25 订正：ini 现值 0 ⇒ 配置条件已具备，本条改述为"ini=0 交付态下的写侧正确性未审"**；⚠ **开阀 ≠ 已解决**——`SqlConnectionFactory` 至今**零次执行**，台架在 `SelfTest.CrossServerHost.cs:19` 注入 `NullDb`，日志 `probe FAILED` 系夹具自抛 ⇒ **交付态已开库但那条路从未跑过，第一次执行就是生产首跑**，订正单 §二 · 事实 2）：本册只判 GS 缺口，未审 DS SQL 在 live 模式的约束/事务。

---

## 六、附：本册用到的关键定位

- GS 入口：`GameServerHost.cs:922 OnClientFrameReceived`；交易/组队族判 `:1028`；好友 `:1039`；公会 `:1068`；未命中 `:1105` 穿透丢弃。
- GS→DS：`StartUpstream` `:892-915`（EXDS 未挂 FrameReceived）；`OnDataServerFrame` `:4247-4282`；`OnJoinServerFrame` `:4499-4539`。
- 交易：`TradePartyProtocol.cs:66-101/215-313`；`TradeSession.cs:55-66/206/444-500`；`TradeAntiDup.cs:89/286`；`TradeRollback.cs:50-100`。
- 组队：`GameObjectPartyTable.cs:78-151`；`GameServerHost.cs:2202-2206`。
- 好友：`FriendProtocol.cs:34-47/170-334/347`；`GameServerHost.cs:2506-2588`；EXDS `EXDataServerHost.cs:349-395/404-436/654-760/880-1080`。
- 公会：`GuildProtocol.cs:84-117/266-395`；`GuildProjection.cs:67/82/130/155/260/411`；`GameServerHost.cs:2635-2814`。
- 个人商店：`GameObjectProperties.cs:320-333`；`DuplicateItemGuard.cs:13-18`；DS `CPersonalShopHandler.cs:10-28`。
- 聊天/公告：`LuaBridgeHost.cs:433-469/165`；`GmCommandProtocol.cs:661-705`；原版 `shard_016 0x14041AED0/0x14041B9E0/0x1403EB490`。
- 黑名单：原版 `shard_013 0x1402CEA40/0x1402CEC70/0x1402CED80`；DS `CBlockChatHandler.cs:7-18`。
- 仓库：DS `WarehouseHandler.cs:7-18`；GS `GameServerHost.cs:3600-3669`。
- 0xAF：`TradePartyProtocol.cs:89-101`；原版 `shard_016 @sub_1404162C0 case 175LL`、`shard_015/016 0x1403A2F40/0x14041CC00`。

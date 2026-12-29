# B·社交/经济/跨进程/运营 面复核（2026-10-27）

基线：主侧 `S21-GameServer/src`（191 个 .cs / 81,675 行，`git status --porcelain S21-GameServer/src` = 0 行改动），
仓库 HEAD `1cb0bb2`（2026-10-27 19:08）。原版真值 `ida_pseudo/GameServer_pseudo/shard_*.json`。
六季参照：S9.5 / S12 / S13 / S16 / MuEmu-CS / OpenMU（本机路径见任务书）。
本册为**只读**审计产物，未改动任何源码或既有文档。

## 一、现值结论（≤10 行）

1. 上一版总账（10-25）在这条 lane 上有 **5 条判错/过期（G-12 / G-15 / G-23 / G-24 / G-25）**：`0xEF` 已在生产分派、`0x7C` 已有 GS 入口且子码取自帧[4]、聊天三缺全部落地、公会 DS `0x38` 两端已通。
2. 仍在的根本缺口没变：**交易三件套零生产调用者**（C1）、**仓库 0x81/82/83 GS 侧零入口**（C7）、**NPC 商店买/卖恒拒**（新）、**公会成员面常量拒帧**（新）、**`EventLoop` 零驱动 + `Event.dat` 装载器整缺**（B1/G-29）。
3. 经济面唯一的硬前置仍是 **G-22 跨容器未建模**：装备源→背包 / 仓库 / 交易箱 / `+5192` 商店 / 缪恩宠物五路全部落「未建模 ⇒ 24B 拒绝」。
4. 「实装 ≠ 可达」在本 lane 高发：`TryWrapShopForExDataServer`、`BuildGuildViewport`、`GuildProjection.Evaluate{Leave,List,Union}`、`LuaBridgeHost.SendPacket` 全部**有实现零生产调用者**。
5. 跨服仍不可达的**不是代码而是部署**：`MoveTargetServers=` / `JoinMoveAuthTicket=` 两键为空（`GameServer.ini:18/24`），链路已在生产栈上。
6. 新发现一条**数据互踩**：GM 名单（`4000+100×12`）与客户端屏蔽名单（`4056+20×13`）落在同一段影子缓冲且区段重叠 ⇒ 写一张破坏另一张。

## 二、既有条目回验

### 2.1 G 条目（旧账编号）

| 编号 | 旧判定 | 现值判定 | 证据 file:line（主侧） | 原版伪码锚点 |
|---|---|---|---|---|
| G-10 | 换服 `BeginMapServerMove` 无生产调用者；`HandleJoinReconnectReply` 既无比价也无写入；票据/服表空 | **改判（部分已修）**：① 生产链**已通** —— `MapMoveEngine.RouteMapServer` 注入于 `GameServerHost.cs:754`，由 `MapMoveEngine.cs:439` 在走门成功尾调用，而 `MapMoveEngine.MoveGate` 的生产入口是 `TeleportProtocol.cs:628`（0xBF/0x86 门序 ⑦）← `HandleTeleportExecute`（`GameServerHost.cs:1898`）← 分发器 `:1062-1067`；② `HandleJoinReconnectReply` **已写入** AccountLevel（`GameServerHost.cs:5203-5206`）但**仍无比价门**（原版 `dword_1444D4264 > a1+54 ⇒ 拒`）；③ 配置两键仍空 ⇒ 成功支仍不可达 | `GameServerHost.JoinLink.cs:63` · `GameServerHost.MapRouting.cs:5/13` · `MapMoveEngine.cs:439` · `TeleportProtocol.cs:628` · `GameServerHost.cs:5012/5027/5036/5159/5203` · `GameServer.ini:18/24` | `sub_1403A2F40`（AccountLevel 门）· `sub_1403A22E0` case 5（已在 `GameServerHost.cs:5298` 补 `HandleAccountLevelReply`，该项已不符旧账） |
| G-12 | 个人商店 `0x7C` GS 侧零 dispatch；落到不回帧路径 | **改判（入口已修，事务仍开）**：GS 现有入口 `TryHandleExShopClient`（`GameServerHost.EXDataServer.cs:404`），分发挂在 `GameServerHost.cs:1039`。但只实装本地可答的两支 —— `[4]==0` 列店（`:417-421`）、`[4]==2` 看货架（`:423-429`）；其余 9 支只打 `[PersonalShop] local CG sub=… not implemented; upstream mutation withheld`（`:430`）。**上行信封转换器 `TryWrapShopForExDataServer`（`ExDataServerOuterProtocol.cs:485`）全仓零生产调用者**（仅 `SelfTestExDataServerLink.cs:212/223/228`）⇒ 开张/上架/购买/结算在 GS 端根本发不出去 | `GameServerHost.EXDataServer.cs:404/417/423/430` · `ExDataServerOuterProtocol.cs:485` · `PersonalShopShelfCache.cs:14` | `case 124LL`（11 支 0..0xA）· `sub_140275F50` 起 |
| G-13 | 组队匹配 ① CG `0xEF` 整码无人接（=G-23）；② EXDS `0xA4` 两端各修一半→27/27 | **已修（两半都通）**：① 见 G-23；② 回程已核（裸帧 `HandleExOuterReply`（`GameServerHost.EXDataServer.cs:856`）挂在 `GameServerHost.UpstreamReplies.cs:42`，会话内十支回帧分支 `:1042` 起）；上行「27/27」沿 10-26 台账口径，**本轮未逐子码复点**，只核到 `SendExUplink` 统一出口（`:655`）与三族构帧器都有生产调用 | `GameServerHost.cs:1038` · `GameServerHost.EXDataServer.cs:655/856/1042` · `UpstreamReplies.cs:42` | `case 239LL` · `sub_14020A020` |
| G-15 | `GuildProtocol.cs:355 BuildDataServerFrame` 零调用者 ⇒ GS→DS `0x38` 族 0 发送点；DS 回程无入口；公会战零 | **改判（主干已修，旧锚点仍成立）**：① `BuildDataServerFrame` **确仍零调用者**（全仓仅注释命中），但公会上行改用 `GuildDataServerProtocol.BuildCreateRequest`（`GameServerHost.GuildDataServer.cs:207`）与 `BuildMemberAddRequest`（`:137`），各有生产调用点 `GameServerHost.cs:2905/2947` ⇒ **「0 发送点」不成立**；② 回程入口 `TryHandleGuildDataServerReply`（`:10`）挂在 `GameServerHost.cs:4596`，10 个标签有分支；③ **公会战/攻城仍零函数**（`GuildProtocol.cs:337 BuildGuildWarStart` 零调用者，0x61 只进 `DescribeGuildFrame` 日志 `GameServerHost.cs:3096`）；④ 联盟/退会求值器见 B-N4 | `GameServerHost.GuildDataServer.cs:10/137/207` · `GameServerHost.cs:2905/2947/4596` · `GuildProtocol.cs:337/355` | `sub_1404CA2E0`（DS 0x38 扇出）· S9.5 `user.cpp` 八个 `gObjGuildWar*` |
| G-22 | 背包→背包 + 空装备槽已通；装备源/仓库/交易箱/商店/缪恩仍缺 | **仍开（与旧账一致，行号更新）**：`MoveInventoryToInventory` 只用 `sFlag==0 ∧ tFlag==0`（`GameServerHost.cs:3907`）；`sFlag==0 ∧ 其他 tFlag` 显式落「目标容器未建模 ⇒ 24B 拒绝」（`:3980-3990`）；其余源存储落「存储未建模 ⇒ 24B 拒绝」（`:3993-3999`）。按旗表（`ItemFamilyProtocol.cs:724-736`）逐条对：**`1` 装备容器 / `2` 缪恩 / `22` 仓库 / `29` 特殊 全部走源侧拒绝**；`+5192` 商店容器仍只有 EXDS 侧只读缓存（`PersonalShopShelfCache.cs`），无本地账本。注：执行器自身的「装备区」分支（`ItemMoveExecutor.cs:274-275`，`EquipmentSlotCount=12`）只在 `sFlag==0` 且槽号落在 0..11/236..238 时生效，**不等于原版 sFlag=1 的装备容器（`+1192`，32 槽）** | `GameServerHost.cs:3893/3907/3980/3993` · `ItemMoveExecutor.cs:107` · `PersonalShopShelfCache.cs:14` | `sub_140394300` / `sub_140390730` / `sub_140395260` / `sub_140395740` |
| G-23 | CG `0xEF` 整码无人接，落静默路径 | **已修**：`TryHandleExPartyMatchingClient`（`GameServerHost.EXDataServer.cs:134`）在分发器 `GameServerHost.cs:1038` 生产调用，二级 switch 十支齐全（`:141-157`：00/01/02/03/04/05/06/07/25/26），四道共同门 `CanMatchParty`（`:167-170`） | `GameServerHost.cs:1038` · `GameServerHost.EXDataServer.cs:134/141/167` | `case 239LL` · `sub_140264CA0/265010/265170/2653A0/265430/2654C0/265560/265600/265C50/265E50` |
| G-24 | `0x7C` 子码判决字节在帧[4]，账面按帧[3] 会错 10 支 | **已修**：入口显式读 `frame[4]` 三次（`GameServerHost.EXDataServer.cs:417/423/430`），并在 `:412-413` 写明「Native CG subcodes are at [4], not the EXDS subcode space at [3]」；EXDS 侧信封转换同样按 `[4]`（`ExDataServerOuterProtocol.cs:490-497`）。残留 = 子码语义未实现（归 G-12），不是字节位错 | `GameServerHost.EXDataServer.cs:406/412/417/423` · `ExDataServerOuterProtocol.cs:485-497` | `case 124LL` · `p_n5057[4]` |
| G-25 | 聊天三缺：私聊零 handler / 冷却只写不读 / Lua 公告出向无消费者 | **已修（三条主干）**：① 私聊 `frame[2]==0x02 → HandleWhisper`（`GameServerHost.cs:1019-1022`；实装 `GameServerHost.Whisper.cs:30`，本地投递 + DS 查询 + `0x72/0x73` 回程 `:65-93`）；② 冷却**有读者** `ChatProtocol.CanSendAt`（`ChatProtocol.cs:12-13`），消费点 `GameServerHost.Chat.cs:36-39`，且在命令分派之前；③ Lua 公告有生产 sink `_lua.NoticeSend`（`GameServerHost.cs:715-720`）← `LuaBridgeHost.cs:430-434`。残尾 = 原版的 `269`/`702` 两条拒绝提示帧仍静默（`ChatProtocol.cs` 无构造器） | `GameServerHost.cs:1019/715` · `GameServerHost.Chat.cs:36-46` · `ChatProtocol.cs:12` · `LuaBridgeHost.cs:430` | `case 2 → sub_14041B9E0` · `sub_14041AED0`（`dword_1444D4478` 门 + 269/702） |
| G-27 | `DuplicateItemGuard` 只覆盖八段容器的一段 | **仍开（与旧账一致）**：`UnmodelledSegments` 7 段（`DuplicateItemGuard.cs:53-62`），生产调用只有两处 —— 掉落 `GameServerHost.cs:3751`、0x24 背包段 `ItemMoveExecutor.cs:148` | `DuplicateItemGuard.cs:40/53/71` · `GameServerHost.cs:3751` · `ItemMoveExecutor.cs:148` | `sub_1404AED80` |
| G-28 | GM 三道出厂锁 | **仍开（与旧账一致，计数订正）**：① `Data/Util/GameMaster.txt` 实测仅 `//Account Name Level` 注释 + `end` ⇒ 名单 0 人；② `ChatProtocol.cs:106-107` 在装载末段**无条件覆写** SetMasterLevel 的 `Switch=false`；③ 命令表 74 行里 **42 行**词面 `Unnamed*`（旧记 44）、`ProvenanceInferred` 73 行；有动作分支 15 个（`GmCommandHandlers.cs:88-105`）。注：真词已由 `English.xml <Command>` 段回填（`ChatProtocol.cs:70-76`）⇒ 「命令名未取证」不成立 | `GmCommandHandlers.cs:70/88/1102` · `ChatProtocol.cs:70/106` · `Data/Util/GameMaster.txt` | `sub_14031C0E0`（/blockchat）· `sub_140319390`（词表） |
| G-29 | `Event.dat` 装载器整缺 | **仍开**：`src/` 内 `Event.dat` 只有 `TeleportProtocol.cs:34-35` 两句注释；无装载器、无配置槽（全仓 `Event.dat` 命中数 = 2，均为注释） | `TeleportProtocol.cs:34-35` | `sub_140453E80`（523 行 `GetPrivateProfileIntA`） |
| G-30 | 跨域扩展帧债：`0xCA→0x66` 58B / `0xCB→0x74` 48B；`IntegrationSelfTest` 零覆盖 | **改判（半修）**：① 断向仍是「原生 GS→我方 EXDS」（原生 EXDS 不读尾槽）**未修** —— 该方向沿 10-25 取证结论，本轮未重验伪码；② 「零覆盖」**已不成立** —— `IntegrationSelfTest.Friends.cs:181/241/247/275/287/299` 已跑 58B/48B 过 GS→假 EXDS 进程边界（仍非真 EXDS） | `FriendProtocol.cs:47-48/227/283` · `GameServerHost.cs:2724-2806` · `IntegrationSelfTest.Friends.cs:181` | `sub_1400065D0`（重建 32B）· `sub_140006CB0`（重建 22B） |

### 2.2 矩阵行

| 行 | 旧判定 | 现值判定 | 证据 file:line（主侧） |
|---|---|---|---|
| B1 活动调度 | EventLoop 有代码无驱动 | **仍开**：`EventLoop` 类在（`EventLoop.cs:615`）、`Register`（`:370`）、`TickOnce`（`:751`），但全仓除自身与 `CombatPipeline.cs:119` 注释外**零引用** | `EventLoop.cs:370/615/751` |
| B2 入场限次 | GS 入口/限次消费未闭环 | **仍开**：限次表只有 EventLoop 注释里的口径，无装载/无消费；DS 侧 `CEventEntryLimitHandler` 在册且已注册（`S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs:32` · `DataServerHost.cs:409-410`）⇒ **断在 GS 端**：没有任何 GS 发送点；原版装载旗 `+4036 loadEventEntryLimit` 在本仓只有属性登记、**全仓零读者** | `EventLoop.cs:9-11/216-217` · `GameObjectProperties.cs:569` · `S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs:32` |
| B3 BC/DS/CC | 缺完整入场/阶段/结算 | **仍开**：`BloodCastle`/`DevilSquare` 在 `src/*.cs` **零命中**；`CgChaosCastleEnter`（`TradePartyProtocol.cs:104`）只有常量，无 handler（0xAF 无语义分支） | `TradePartyProtocol.cs:97-104` |
| B4 ITL/Doppel | GS 控制器未闭环 | **仍开**：`IllusionTemple` 只作 0x24 地图黑名单出现（`ItemMoveExecutor.cs:79-81`）；`Doppelganger` 零命中 | `ItemMoveExecutor.cs:79` |
| B5 Arca/IG | 阶段状态机未闭环 | **仍开**：`ArcaBattle` 只在 `CombatPipeline.cs` / `GuildProtocol.cs` 的字符串/注释里 | 同左 |
| B6 迷宫/DungeonLeague | 运行控制与领奖缺 | **仍开**：`DungeonLeague` 零命中 | — |
| B7 Kanturu/Raklion/EvoMon | 部分码族证据 | **仍开（收窄）**：R-05 三条有效子码已回（`GameServerHost.RecognizedSubcodes.cs:16/33`），但 Kanturu 只回 **fail-closed 零态** 12B（`SeasonEventEntryProtocol.cs:31-39`，状态字段全部 0 = 永远不可进），`Raklion` 零命中 | `SeasonEventEntryProtocol.cs:31` · `GameServerHost.RecognizedSubcodes.cs:16` |
| B8 BossZone/入侵/Crywolf | 出生/死亡所有权缺 | **仍开**：`BossZone` 零命中；`Crywolf` 只在 `GameObjectProperties.cs` 的属性描述里 | `GameObjectProperties.cs` |
| C1 交易 | 五码成功业务/容器/确认/回滚未接 | **仍开（无变化）**：`TradeSession` / `TradeAntiDup` / `TradeRollback` **零生产调用者**（三文件互引 + `SelfTest` 除外）；0x36/0x37/0x3A/0x3C/0x3D 过门后走 `DescribeTradePartyFrame` + `不回帧` 日志（`GameServerHost.cs:2395-2399`） | `GameServerHost.cs:2395` · `TradeSession.cs` · `TradeAntiDup.cs` · `TradeRollback.cs:101` |
| C2 组队 | 邀请/接受/roster/退队已接；队长转移已撤回；0x42 无 wire 源 | **改判（细化）**：① 0x42 无 wire 源成立且被 `IsPartyCode` 排除（`TradePartyProtocol.cs:119-121`），**但 `GameServerHost.cs:2353` 的「0x42 完整实装」注释仍在**（自相矛盾，待清）；② 显式换队长无入口（原版也无）；③ **队长离队自动晋升是真实的** —— `TryRemoveMember` 压实槽后 `members[0]` 即新队长（`GameObjectPartyTable.cs:167-185`），且变更经 `SendExPartyFinalLeaderExit`（`GameServerHost.EXDataServer.cs:769`）以 `A4/07 mode=11` 上报 | `GameServerHost.cs:2353/2377-2393` · `TradePartyProtocol.cs:119` · `GameObjectPartyTable.cs:167` · `GameServerHost.EXDataServer.cs:717/769` |
| C3 好友/邮件/黑名单 | 黑名单整面为零（只 GM 100 格写 Shadow） | **改判（黑名单已不是零）**：客户端屏蔽名单全链接线 —— 选角 `0x04` 成功后 `RememberBlockChatCharacterIndex`（`GameServerHost.ChatDataServer.cs:24`，生产调用 `GameServerHost.cs:4796`）发 DS `E9/00`，回程 `:166-191` 落 20×13 槽并回 `C2 0x6E` 列表；CG `0x6E/01` 插入、`0x6E/02` 删除走 `TryHandleBlockChatClientFrame`（`:250`，生产调用 `GameServerHost.cs:1013`），各带 `E9/01`、`E9/02` 落库请求与失败回滚（`:317/349`）。残尾 = 890「好友不可用」提示（`FriendProtocol.cs:71-73`）、DS 写无 ACK、真库验收 | `GameServerHost.ChatDataServer.cs:24/142/166/250/317/349` · `GameServerHost.cs:1013/4796` · `FriendProtocol.cs:71` |
| C4 公会 | DS 发送与回程灌注全缺；成员/联盟/战争缺 | **改判**：DS 发送与回程**已通**（见 G-15）；成员/联盟管理面**仍开**且是**错误回帧**（见 B-N4）；公会战零 | `GameServerHost.GuildDataServer.cs:10/137/207` · `GameServerHost.cs:2912-2944` |
| C5 个人商店 | GS 入口/构帧/回程消费缺 | **改判（入口+回程已接，事务仍开）**：见 G-12；货架快照消费 `PersonalShopShelfCache.Apply`（`GameServerHost.EXDataServer.cs:693` 一带清理、`PersonalShopShelfCache.cs:14`），**无寄售账本/托管/结算** | `GameServerHost.EXDataServer.cs:404` · `PersonalShopShelfCache.cs:14` |
| C6 聊天 | 私聊/公告/公会@ 家族$ 缺 | **改判（主干已修）**：见 G-25；公会 `@/@@/@>`（`GameServerHost.GuildChat.cs:86/104/115`，DS 回程 `:121`）与家族 `$`（`ChatProtocol.cs` + Gens 查询）已接。残 = 索引化公告、`269/702` 提示、跨服路由 | `GameServerHost.GuildChat.cs:86/121` · `GameServerHost.Chat.cs:58-62` |
| C7 仓库 | GS 无发送点也无消费面 | **仍开（无变化）**：`0x81/0x82/0x83` 在 `src/` 仍只作洗点错误码出现（`CommandResetProtocol.cs:143-149`，异码域），无仓库 handler/构造器 | `CommandResetProtocol.cs:143-149` |
| C8 跨服移动 | `BeginMapServerMove` 无生产调用者 | **改判**：生产链已通（见 G-10 ①），`MoveTargetServers`/`JoinMoveAuthTicket` 空 ⇒ 仍不可达 | `GameServerHost.cs:754` · `MapMoveEngine.cs:439` · `GameServer.ini:18/24` |
| E1 GM | 出厂三道锁 | **仍开**，计数订正见 G-28 | 见 G-28 |
| E2 Ruud/CashShop/BattlePass | GS 购买/扣币发物缺 | **仍开**：`0xD0` 族**整族零业务**（含子码 `0xF2` 开箱），`case ItemFamilyProtocol.CgItemFamilyD0` 只把子码打进 `_log.Warn`（`GameServerHost.cs:3191-3201`）⇒ Ruud 商店 `0xD0/F0` 无 handler；`0xD2` 无 CG 入口（全仓只有下行通知 `D2 12` 的构造/断言 `SelfTest.cs:338`）；BattlePass 只在 DS | `GameServerHost.cs:3191-3201` · `ItemFamilyProtocol.cs:87-93` |
| E3 统一发奖 | EventItemBag 装载与统一发物出口缺 | **仍开**：`S21-GameServer/Data/` 无 `EventItemBag` 也无 `ItemBags`；`src/*.cs` 里 `ItemBag` 零命中；4 码只到日志（`EventRewardProtocol.cs:42-45` → `GameServerHost.cs:2404-2436`） | `EventRewardProtocol.cs:42` · `GameServerHost.cs:2404` |
| E4 Muun/Artifact/助手 | GS 装备/召唤/离线 tick 未闭环 | **仍开（助手面收窄）**：MuHelperPlus 已接 EXDS 两支 —— `0xBF/83` 注册、`0xBF/84` 状态（`GameServerHost.EXDataServer.cs:445-459/468/518`）；仍缺离线 tick、Muun 容器（G-22 未建模）、Artifact 装备链（`CharacterRecalc.cs` 仅分类） | `GameServerHost.EXDataServer.cs:445/468` |
| E5 剩余码族 | 大量 <L4 | **仍开**，本 lane 未重跑阶梯（总账 §九口径） | — |

## 三、老季交叉新增缺口

> 判据：≥2 季**运行时实现** + S21 伪码有承载点 + 我方缺。编号 `B-Nx` 与既有 G-xx 不冲突。

| 新编号 | 缺口 | 主侧现状 file:line | 老季证据（≥2 季 file:line） | S21 伪码承载点 | 级 |
|---|---|---|---|---|---|
| **B-N1** | **公会成员列表 `0x52` 完全无实现**：过五重门后只落 `帧层已实装、业务分支未接线 ⇒ 不回帧` 日志，连回帧构造器都不存在（`BuildGuildListFrame` 全仓无此符号）。客户端打开公会成员面板 ⇒ 永远空白 | `GameServerHost.cs:2981-2984`（0x52 走 tail 日志）· `GuildProtocol.cs:57`（仅常量/解析）· 无 `BuildGuildList*` | S9.5 `protocol.cpp:9279 CGGuildListAll`（运行期构造 13B×N 成员记录并发送）· S12 `protocol.cpp:9200 CGGuildListAll`（同职责，`PMSG_GUILDLISTCOUNT_EX700` + `PMSG_GUILDLIST`） | `sub_140364D80`（9,123B；实读 `n56=56` 起每条 +13B，成员字段取 `11*j + v5 + 55`） | P1 |
| **B-N2** | **公会视口 `0x66` 有构帧器零调用者**：`BuildGuildViewport` 只在 `SelfTest.cs:10967` 被调；`GuildProjection.TryGetViewport` 生产零调用者 ⇒ 公会徽记/同盟名视口永远不刷。0x66 过门后只日志 | `GuildProtocol.cs:266 BuildGuildViewport` · `GuildProjection.cs:589 TryGetViewport` · `GameServerHost.cs:2981-2984` | S9.5 `protocol.cpp:17234 GCGuildViewportInfo` · S12 `protocol.cpp:17175 GCGuildViewportInfo` | `sub_140366D70`（68 行，含 1 处发送点） | P2 |
| **B-N3** | **NPC 商店买/卖恒拒**：`0x32` 恒回 5B `C1 05 DF FF 00`、`0x33` 恒回 8B `C1 08 30 00`，理由写「无商店模型」。★ 售价数据其实**已在仓**（`Data/Item/ItemValue.txt` 285 行 + `ItemValueTable` 覆盖链，0x34 修理在用）⇒ 缺的不是数据而是商店会话模型（`+800 ShopNumber`、`+804` 已有属性但无消费方） | `GameServerHost.cs:4027-4030`（买）· `:4055-4061`（卖）· `ItemValueTable.cs:1-30` · `GameObjectProperties.cs:229-232` | S9.5 `protocol.cpp:6458 CGBuyRequestRecv` / `:6750 CGSellRequestRecv` · S12 `protocol.cpp:6484 CGBuyRequestRecv` / `:6781 CGSellRequestRecv` | `sub_14039A780`（0x32，L5）· `sub_14039B160`（0x33，L5；伪码已给出完整成功链：计价+金币入账+清槽 `sub_140391CB0`+8B 成功帧，见 `GameServerHost.cs:4042-4045` 自注） | P1 |
| **B-N4** | **公会有数据却恒回「无公会」**：`0x53` 退会/踢人/解散、`0xE1` 联盟申请、`0xE2` 联盟退出、`0xE9` 联盟列表四支**不查 `Guilds` 投影**，无条件回「无公会」码（`B1 00` / `16` / `3`）。而 DS `0x36/0x32` 已把公会与成员灌进 `Guilds`（`GameServerHost.GuildDataServer.cs:38/54/64`）⇒ 成员真实存在时客户端仍被告知没有公会。同时 `GuildProjection.EvaluateLeave/EvaluateList/EvaluateUnion` 三个求值器**生产零调用者** | `GameServerHost.cs:2912-2917`（0x53）· `:2919-2931`（0xE1）· `:2933-2939`（0xE2）· `:2941-2944`（0xE9）· `GuildProjection.cs:544/567/614`（零调用者） | S9.5 `protocol.cpp:9381 CGGuildDelUser` / `:17282 CGGuildAssignStatus` · S12 `protocol.cpp:9304 CGGuildDelUser` / `:17225 CGGuildAssignStatus` | `sub_140365390`（0x53：`Leave`/`Dismiss All` 两条真路径 + `1404B48B0` 日志串）· `sub_140365BE0`（0xE1）· `sub_140366E90`（0xE2）· `sub_140367880`（0xE9） | P1 |
| **B-N5** | **两张屏蔽名单落在同一段影子缓冲且区段重叠**（内部自证，非老季缺口）：GM `/blockchat` 写 `4000 + 100×12` = 4000..5200；客户端 `0x6E` 写 `4056 + 20×13` = 4056..4316 ⇒ **重叠 260B**，互为破坏。原生两条都是**指针**（`*((_QWORD*)obj+500)` / `*(QWORD*)(obj+4056)` → 两块独立堆），我方按 inline 偏移建模才撞车。后果：玩家加黑名单会改写 GM 名单的第 4~26 条，反之亦然 | `GmCommandHandlers.cs:70/1102-1115` · `GameServerHost.ChatDataServer.cs:166/271` · `ChatProtocol.cs:43-51` · `GameObject.cs:872`（`Shadow(offset)` = inline） | —（内部实现冲突；原生 `sub_14031C0E0` 用指针、`sub_1402CEA40` 用指针，见伪码 `*((_QWORD *)a2 + 500)` / `*(_QWORD *)(v3 + 4056)`） | `sub_14031C0E0` · `sub_1402CEA40` | P2 |
| **B-N6** | **Lua `SendPacket` 出向队列无消费者**（内部自证）：`SendPacket` 只 `_outbound.Add`（`LuaBridgeHost.cs:423-424`），`DrainOutbound`（`:165`）全仓仅 `SelfTest.cs:5605/8023` 与 `IntegrationSelfTest.Chat.cs:76` 调用。`GcNoticeSend` 已在 10-27 补了 `NoticeSend` sink（`GameServerHost.cs:715`），但**任意脚本发包仍静默丢弃**。当前 `Data/Scripts` 无脚本调用 `SendPacket` ⇒ 潜伏，未爆 | `LuaBridgeHost.cs:423-424/165` · 无 `SendPacket =` 注入 | —（内部接线缺） | `sub_14005CF70`（`BridgeFunction_OnPacketRecv`）与 Lua 出站族 | P3 |

## 四、老季有但 S21 原版无承载点（不算缺陷，仅登记）

| 项 | 老季证据 | 为什么不记缺口 |
|---|---|---|
| 组队匹配「按地图/等级过滤的招募墙」细节参数 | S16 `GameServer.cpp` 队伍匹配段、S9.5 `protocol.cpp` 匹配族 | S21 的 `0xEF` 十支已按 `sub_140264CA0..265E50` 逐支照抄，过滤类型归一化（`0→2/1→0/2→1`）与过滤类型集合以 S21 伪码为准；老季多出的展示字段属客户端侧 |
| 交易箱「AntiDupeBox 面板」 | S16 `GameServer.cpp:784-789/2465`、`JewelMix.cpp:374`、`PlayerInterface.cpp:41` | 我方按 S21 `sub_1404E7C40` 的 32B 归属快照 + 6 秒确认门建模，面板形态不要求 GS 侧有对应 UI 帧 |
| 个人商店错误码 0..8 的文案表 | S13 `CustomStore.cpp`、S9.5 `PersonalStore.cpp` | 错误码文案归 EXDS/客户端；GS 只欠「把请求发出去」（G-12），不欠文案 |
| 仓库密码输入门 | S9.5 `DSProtocol.cpp` 仓库族 | 10-25 取证记 S21 `sub_1404B9E60` 只用 `+1164/+1236/+1232` 三段判据、无独立密码帧（本轮未重验该伪码）⇒ 不按老季造门 |
| 家族/Gens 的家族等级加成 | S9.5 `GensSystem` 族 | S21 `$` 通道只到「按家族筛在线 + 屏蔽门」（10-27 已接）；加成属战斗数值 lane |

## 五、待证（不要写成结论）

1. **`0x7C` 的 11 支里 `[4]` 的 3/5/6/A 四值语义**：EXDS 侧只登记 7 个子码（`ExDataServerOuterProtocol.cs:68-74`），GS 侧本地只认 0/2；客户端实际会发的子码集合缺实测（`gs_client_upstream_observed.tsv` 无 0x7C 行）⇒ 无法判定「9 支未实现」里哪几支玩家真会点到。
2. **`MoveTargetServers` / `JoinMoveAuthTicket` 的原生来源**：`:n26000` 服表装载器与 `DAT_1444D428C..0x1444D42A1` 仍未取证 ⇒ 单机无法判「票据门该不该开」；需两台真 GS + 真 JS。
3. **`0x53` 恒回「无公会」在**无**DS 快照时是否等价原版**：原版无公会对象分支确实回 `B1 00`（我方注释如此），但我方 `Guilds` 的装载只靠 `0x36` 快照，DS 是否真会推该帧未在进程级验收 ⇒ 「有公会却被判无公会」的实际发生率待测。
4. **`HasBlocked` 只读 GM 名单是否忠实**：已核 `sub_14041AED0`（行 425-489）与 `sub_14041B9E0`（行 143-144）都只扫 12B 名单；但 `0x6E` 名单在原生客户端 UI 里是否另有「本地屏蔽」效果（客户端侧过滤）未取证 ⇒ B-N5 目前只能按「影子缓冲互踩」定级 P2，不能判「玩家黑名单无效」。
5. **`0x32` 的 `n56` 类句柄链**：`sub_14039A780` 的商店会话是否也走 `+800` 之外的全局商店表（`qword_144CC9DC0` 样式）未展开 ⇒ B-N3 的建模面可能比「一个 ShopNumber」大。
6. **`IntegrationSelfTest.Friends` 的 58B/48B 是否等价真 EXDS**：目前对手是假上游（`GameServerHost.UpstreamReplies.cs` 注入），真 EXDS 的 `sub_1400065D0` 仍重建 32B ⇒ G-30 的「过进程边界」只在台架成立。

# B — 多赛季 DataServer 功能面对照矩阵

> 2026-11-02复核并精简原文件（本轮始于11月1日晚）。各季职责锚保留在§1–3；当前缺口只维护于[DS总账](../../DataServer_现状总账_2026-09-14.md)。本页不再积累修复流水。
> S9.5/S12算一个血缘；S13、S16各一个。按职责比较，不套用旧head/包长/偏移。旧源码在本机 `E:\IGCN S21\`，不在本仓提交范围。

## 0. 复核结论

- 66条职责是整理粒度，不是验收用例数；31条多血缘职责中，**30条S21有承载（含0x28），1条跨服私聊在本季DS无承载**。旧“30实现+1错位”合计漏分#61，撤回。
- 职责级未发现额外整项遗漏；本次确认04选角feature45币栏分支漏读、辅助查询故障截断，见总账§3.1。注册missing=0和SQL对象零遗漏不证明全部分支等价。单季/S21新功能同样需要验收，不以多血缘筛选为豁免。
- 0x28内存态符合原版，不要求移植S16持久化；均值生产链在位，入会缓存时效已于同日上午修复；原版公会命中态 A/B 仍缺，等级查询异常及80槽模型已修（见总账§二）。删角级联已证在SP中，不再列未知。
- 本轮纠正S20公会匹配列：原SQL扫描误标无，实际case0x28与S21归一化同形，改为有；零SQL不等于无功能。
- 当前运行注册324键/93head；旧326/331和“sub仅抽样”已过时。配置/GS联动/故障与字段验收见唯一总账。

## 1. 各季源码结构与规模

### 1.1 规模与入口

| 季 | 目录 | 文件数(cpp/h) | .cpp 行数 | 顶层 head 分支 | 方法/分支数 | 分发入口 |
|---|---|---|---|---|---|---|
| S9.5 | `IGCN-S9.5-完整版/zSources/DataServer/` | 59 | 23,499 | **78** | 182 个 `CDataServerProtocol::` 方法 | `DSprotocol.cpp:609` `CDataServerProtocol::ProtocolCore` |
| S12 | `Sources S12/DataServer/DataServer/` | 57 | 23,963 | **80** | 187 个方法 | `DSprotocol.cpp:618`（同族，`DSprotocol.cpp:618-1500`） |
| S13 | `emulador-muemu-s13/source-files/DataServer/DataServer/` | 102 | 15,910 | **75** | 198 条 `case` | `DataServerProtocol.cpp:41` `DataServerProtocolCore`（体 41-783） |
| S16 | `参考-S16-Legend/Server_Link/` | 24 | 3,451 | 表驱动 **60** 项 | 56 个 `ServerSocket::` 处理器 | `ServerSocket.cpp:47 ReadHandler` + 表 `ServerSocketMgr.cpp:20 InitHandlers` |
| S20.2 | `S20 取证材料（未随仓分发）/DataServer/` | 1 (.c) + 2 (.txt) | 95,998 | 旧C语料缺switch；本轮IDA可读主分发器 | — | 函数粒度，靠 SQL 字面量定位 |
| S21 原版 | 新IDA 6494函数；离线库6472函数 | — | 主分发 216KB 伪码 | **93**（`docs/head_dossier.tsv`，94 行含表头） | 93个有效head；新反编译另展开共同无操作case | `sub_1400296E0`（`ds_pseudo/shard_000.json` 键 `0x1400296e0`） |
| S21 重写 | `S21-DataServer/src/` | 以当前磁盘现跑为准（不以文件数计完成率） | — | **93** 已注册 head（89 由脚本解析 + `CSiege*` 基类 0x80 / 0x82/0x83/0x85/0x88 四类） | **324** 个运行注册键 | `DataServerHost.cs:320+` → `Handlers/HeadDispatcher.cs:27 Register` / `:47 DispatchAsync` |

统计口径：旧季行数为既有源码清点快照；本轮运行注册使用 `--dispatch-inventory`，不再按Register文本行数统计。旧季顶层case、S21实际受理分支与共享default标签须分别计数。

### 1.2 架构差异（**先声明：以下都不是缺口**）

| 差异 | S9.5/S12 (IGCN) | S13 (MuEmu) | S16 (Legend) | S21 原版/重写 |
|---|---|---|---|---|
| 进程组织 | **一个 exe 扮三角色**：DS / EXDS / JoinServer 由 `ServerEngine.cpp:60-95` 的 `m_ProtocolCore` 分别绑定（`ST_DATASERVER→CDataServerProtocol::ProtocolCore`，`ST_EXDATASERVER→CExDataServerProtocol::ProtocolCore`） | 单进程 DS，公会/联盟走 `ESProtocol.cpp:83 ExDBServerProtocolCore`，好友/屏蔽走 `CSProtocol.cpp:82 ChatServerProtocolCore` | 只有 **ServerLink**（不是完整 DS）：表驱动 `ServerSocketMgr.cpp:20-97`，职责面天然只含公会/攻城/阿卡/冰风谷/角色建删 | 独立进程；**公会/成员放在 DS 的 0xE0**（`CGuildE0Handler.cs:98`），IGCN/S13 放 EXDS ⇒ **归属差异** |
| 协议分发 | 大 switch，head → 方法 | 大 switch + 子 switch（`lpMsg[3]/[4]`） | `unordered_map<uint8, LoginHandler>` 表 | `(head, sub)` 两级字典，`Key = head<<8 | (sub??0xFF)`（`HeadDispatcher.cs:91`） |
| SQL 方式 | `printf` 拼串 + `CQuery::ExecQuery`（`Query.cpp:92`） | 存储过程 `EXEC WZ_*` + `QueryManager` 列绑定 | MySQL prepared statement（`QUERY_MUDATABASE_*`） | ODBC 参数化 + `WZ_*` 混用；声明式项走 `SqlTemplateHandler` |
| 功能组织 | 全部方法塞进 `DSprotocol.cpp`（6,800 行）+ `Eprotocol.cpp`/`Fprotocol.cpp` 等 | **一功能一类**（`CashShop.cpp`、`GensSystem.cpp`、`LabyrinthDBSet.cpp` …） | 一域一类（`GuildMatching.cpp`、`CastleSiege.cpp` …） | **一 head 一 handler 文件**，一个文件可含多类（如 `CLoginChainHandlers.cs` 内含十几个 handler） |
| 建表 vs 运行 | `DatabaseInstaller.cpp:60 InstallUpdates` 只做版本检查 | 无 DDL | 无 DDL | `sql/` 下有 DDL 文件，**不计入功能实现** |

> 结论：S13 的“独立 DBSet 类”、S21 的“统一 handler 注册表”、S16 的“表驱动”都只是组织方式差异；判断功能有没有，核**实际派发、SQL/内存态/中继及回帧或零回帧终态**；纯内存职责不要求SQL。

---

## 2. 逐季职责清单

> 列说明：`职责`（中文，非 head 号）/ `文件:行`（分发点 + 实现点）/ `关键 SQL 或表` / `备注`

### 2.1 S9.5（IGCN 血缘，DS 角色）

| 职责 | 文件:行 | 关键 SQL / 表 | 备注 |
|---|---|---|---|
| 服务器注册/登录 | `DSprotocol.cpp:617` → `:1310 DataServerLogin` | `GameServerInfo` | 回 ItemCount（`Init` `:371`） |
| 角色列表查询 | `DSprotocol.cpp:620` → `:1326 JGPGetCharList` | `AccountCharacter`（`SELECT *`）：`:1340/:1349/:1358/:1376` | 含仓库扩容位/SecCode |
| 职业定义数据 | `DSprotocol.cpp:623` → `:5852 GDReqClassDefData` | `DefaultClassDef` | |
| 仓库切换 | `DSprotocol.cpp:626` → `:172 GDReqSwitchWarehouse` | `warehouse.WHOpen` `:212/:217/:234` | |
| 角色创建 | `DSprotocol.cpp:629` → `:1529` | `Character`, `AccountCharacter` | |
| 角色删除 | `DSprotocol.cpp:632` → `:1613` | `Character` + 槽位压实 | |
| 角色信息加载 | `DSprotocol.cpp:635` → `:1679` | `Character`, `MasterSkillTree`… | |
| 角色信息保存 | `DSprotocol.cpp:638` → `:1905` | `Character` | |
| 仓库读取 | `DSprotocol.cpp:641` → `:190 DGGetWarehouseList` | `warehouse.Items` `:251/:255` | |
| 仓库保存 | `DSprotocol.cpp:644` → `:287` | `UPDATE warehouse SET Items=?` `:315/:319` | |
| 背包物品保存 | `DSprotocol.cpp:647` → `:1935 GDUserItemSave` | `Character.Inventory` | |
| 仓库金币保存 | `DSprotocol.cpp:650` → `:345` | `UPDATE warehouse SET Money` `:353` | |
| 采矿系统 UPT 用户信息 | `DSprotocol.cpp:653-657` → `:5725/:5751` | `AccountCharacter`（UPT 列） | 仅 IGCN |
| 格雷莫里箱 4 支 | `DSprotocol.cpp:659-678` → `:6015/:6079/:6128/:6149` | `GremoryCase` | 列表/添加/校验/删除 |
| 物品序列号取号 | `DSprotocol.cpp:681` → `:1946`；`ItemSerial.cpp:34/:45/:63` | `WZ_GetItemSerial` | |
| 宠物道具序列号 | `DSprotocol.cpp:684` → `:1973` | `T_PetItem_Info` `:1984` | |
| 宠物道具读取 | `DSprotocol.cpp:687` → `:2003` | `T_PetItem_Info` `:2022/:2028` | |
| 宠物道具保存 | `DSprotocol.cpp:690` → `:2094` | `UPDATE T_PetItem_Info` `:2104` | |
| 选项数据（技能键） | `DSprotocol.cpp:693` → `:2121` | `OptionData` | |
| 回购（ReBuy）4 支 | `DSprotocol.cpp:695-714` → `:5886/:5949/:5961/:6009` | `T_ShopReBuy*` | 仅 IGCN |
| 城堡攻城 34 支 | `DSprotocol.cpp:716-826` → `:2174`–`:3142` | `T_CastleSiege*`, `Guild` | 0x80 内层 25 支 + 0x81-0x89 共 9 支 |
| 冰风谷同步/加载/保存 | `DSprotocol.cpp:827/:830/:833` → `:3142/:3172/:3192` | `Crywolf` | |
| 期限道具/幸运道具 | `DSprotocol.cpp:836-872` → `:3210/:3248/:3270/:5301/:5264/:5294/:5274` | `PeriodItemEx`, `LuckyItem` | |
| 活动排行（恶魔/血堡/幻影/混沌） | `DSprotocol.cpp:874-896` → `:3799/:3816/:3844/:3861/:3878` | `T_DevilSquare`, `T_BloodCastle`… | |
| 事件芯片/血堡石/2周年序列/幸运币/圣诞 | `DSprotocol.cpp:898-951` → `:3895`–`:4452` | `T_MU2003_EVENT`, `T_LuckyCoin` `:3732/:3745` | 15 sub |
| MuBot 数据保存 | `DSprotocol.cpp:952` → `:3339` | `T_MuBot*` | S12 拆成 3 支 |
| 删除临时用户 | `DSprotocol.cpp:955` → `:2152` | `T_TempUserInfo` | |
| 跨服角色转移 | `DSprotocol.cpp:958` → `:2147` | `Character` | 仅 IGCN |
| 游戏内商城（点/买/赠/加/包/用/删/回滚） | `DSprotocol.cpp:961-1005` → `:3346`–`:3718` | `CashShopData`, `CashShopInventory` | 12 支 |
| 仓库扩容 | `DSprotocol.cpp:997` → `:4420` | `AccountCharacter.WarehouseExpansion` | |
| 五角星宝石 4 支 | `DSprotocol.cpp:1006-1017` → `:5341/:5390/:5407/:5415` | `PentagramJewel` | |
| 期限 buff 3 支 | `DSprotocol.cpp:1018-1034` → `:5020/:5025/:5030` | `T_PeriodBuff` | |
| 阿卡战争全员列表 | `DSprotocol.cpp:1036` → `:4994` | `T_ARCA_BATTLE_*` | |
| 活动仓库读/写 | `DSprotocol.cpp:1039/:1042` → `:5562/:5594` | `EventInventory` | |
| MuRummy 8 支 | `DSprotocol.cpp:1045-1077` → `:5601`–`:5718` | `MuRummyCard`, `MuRummyData` | |
| 个人商店 4 支 | `DSprotocol.cpp:1078-1089` → `:5777/:5806/:5820/:5827` | `PShopItemValue` | |
| 任务经验保存/加载 | `DSprotocol.cpp:1090/:1093` → `:5162/:5072` | `T_QUEST_EXP_INFO` | |
| 阿卡战争/阿刻戎 20 支 | `DSprotocol.cpp:1096-1173` → `:4520`–`:4987`；阿刻戎 `:5834` | `T_ARCA_BATTLE_*` | 含 0xF8/0xF0 阿刻戎守护 |
| 混沌城堡决赛 6 支 | `DSprotocol.cpp:1175-1203` → `:5425`–`:5497` | `ChaosCastleFinal_Ranking` | |
| 封号 | `DSprotocol.cpp:1205` → `:4472 ReqBanUser` | `MEMB_INFO` | |
| 怪物击杀计数 | `DSprotocol.cpp:1208` → `:4496` | `Character` 列 | |
| 安全锁（SecLock） | `DSprotocol.cpp:1211` → `:4486` | `MEMB_INFO.SecCode` | 仅 IGCN |
| 恶魔广场决赛 7 支 | `DSprotocol.cpp:1214-1240` → `:6614`–`:6705` | `T_DevilSquareFinal*` | |
| 击杀者(PK)保存 | `DSprotocol.cpp:1244` → `:4514` | `Character.PKCount` | |
| Muun 背包读/写 | `DSprotocol.cpp:1247/:1250` → `:5516/:5550` | `MuunInventory` | |
| UBF 7 支 | `DSprotocol.cpp:1253-1284` → `:6155`–`:6348` | `BattleCore*`（S20 起改名） | 仅 IGCN |
| 跨服私聊/频道数/断他服 | `DSprotocol.cpp:1286-1304` → `:6725/:6748/:6771/:6788` | 无 SQL（纯转发） | |
| 混沌机器合成丢失记录 | `DSprotocol.cpp:6782` 有函数但**未在 switch 内** | — | 死代码，不计 |
| 好友/邮件 | `Fprotocol.cpp` 全套但 **未注册**（`ServerEngine.cpp:76-86` 只注册 3 类 core） | — | 好友实际在 `EDSprotocol.cpp:402-420` 派发 ⇒ **EXDS 职责，不计 DS** |
| 公会创建/成员/联盟 | `EDSprotocol.cpp:300 ProtocolCore` 起 | `Guild`, `GuildMember` | **EXDS 职责，不计 DS** |
| 登录/账号 | `Sprotocol.cpp:513 CLoginServerProtocol::ProtocolCore` | `MEMB_INFO` | **JoinServer 职责，不计 DS** |
| 连接服务器列表 | `LProtocol.cpp:366 LProtocolCore` | — | **ConnectServer 职责，不计 DS** |

### 2.2 S12（IGCN 同源，**仅增量**）

同 S9.5，差异 3 处（方法名差异为既有快照，本轮未重做全量方法diff）：

| 职责 | 文件:行 | SQL/表 | 备注 |
|---|---|---|---|
| 事件入场次数查询 | `DSprotocol.cpp:1115-1122` → `:6902 GDReqEventEntryCount` | `IGC_EventEntryCount` | 新增；S21以EventEntryLimit承载同类职责，协议/存储模型不同 |
| 进化怪最高分/保存 | `DSprotocol.cpp:669/:672` → `:6926/:6950` | `T_EvoMon*` | 新增 |
| MuBot 选项存盘 | `DSprotocol.cpp:719-720` → `:7001 DGMuBotOptionRecv` | `T_MuBot_Option` | 拆自 S9.5 的 0xAE |

> 结论：S9.5 ⊆ S12（差 4 个方法名），二者按 1 个独立血缘计。

### 2.3 S13（MuEmu 血缘，独立）

| 职责 | 文件:行 | 关键 SQL / 表 | 备注 |
|---|---|---|---|
| 服务器信息 | `DataServerProtocol.cpp:47` → `:785` | `GameServerInfo` | |
| 角色列表 | `:50` → `:813` | `AccountCharacter`, `Character` | |
| 角色创建 | `:53` → `:957` | `Character` | |
| 角色删除 | `:56` → `:1035` | `Character` + 级联 | |
| 角色信息加载 | `:59` → `:1100` | `Character` 等 11 表 | |
| 仓库读/写 | `:62-72` → `Warehouse.cpp:30` | `warehouse`, `ExtWarehouse` | 2 sub |
| 物品序列号/建道具 | `:73` → `:1265 GDCreateItemRecv` | `WZ_GetItemSerial` | |
| 选项数据 | `:76` → `:1339` | `OptionData` | |
| 宠物道具 | `:79` → `:1412`；`:441` → `:1761` | `T_PetItem_Info` | |
| 角色名合法性检查 | `:82` → `:1471` | `Character`（`SELECT Name`） | |
| 角色改名 | `:85` → `:1495` | `Character` | |
| 任务击杀计数 | `:88-97` → `Quest.cpp:30` | `QuestKillCount` | |
| 大师技能树 | `:99-108` → `MasterSkillTree.cpp:37` | `MasterSkillTree` | |
| NPC Leo/圣诞 读/存 | `:110-125` → `NpcTalk.cpp:33` | `EventLeoTheHelper`, `EventSantaClaus` | 4 sub |
| 命令重置/大师重置 | `:127-136` → `CommandManager.cpp`（`EXEC WZ_GetResetInfo`） | `WZ_Get*ResetInfo` | 只读，实际复位在 GS |
| 任务世界/新任务世界 | `:138-153` → `QuestWorld.cpp:33`, `NewQuestWorld.cpp` | `QuestWorld`, `NewQuestWorld` | 4 sub |
| Gens 6 支 | `:155-176` → `GensSystem.cpp:39` | `Gens_Rank`, `Gens_Reward` | |
| MuRummy 7 支 | `:178-202` → `MuRummy.cpp:35` | `MuRummyCard`, `MuRummyData` | |
| Helper 数据 | `:204-213` → `Helper.cpp:37` | `HelperData` | |
| 商城 12 支 | `:215-254` → `CashShop.cpp:32` | `CashShopData`, `CashShopInventory`, `CashShopPeriodicItem` | |
| 幸运币 5 支 | `:256-274` → `LuckyCoin.cpp:37` | `LuckyCoin` | |
| 冰风谷同步/信息/保存 | `:283-288`, `:471` → `:1537/:1558/:1916` | `Crywolf` | |
| 全局公告/帖子/弹窗 | `:289-293`, `:435` → `:1586/:1609/:1640` | 无 SQL（转发） | |
| 幸运道具 | `:295-304` → `LuckyItem.cpp:47` | `LuckyItem` | |
| 五角星 4 支 | `:306-321` → `PentagramSystem.cpp:32` | `PentagramJewel` | |
| SNS 数据 | `:323` / `:475` → `:1659/:1923` | `SNSData` | |
| 个人商店 4 支 | `:323-341` → `PersonalShop.cpp:38` | `PShopItemValue` | |
| 活动仓库 | `:343-352` → `EventInventory.cpp:37` | `EventInventory` | |
| Muun 背包 | `:354-363` → `MuunSystem.cpp:26` | `MuunInventory` | |
| **公会匹配 10 支** | `:365-398` → `GuildMatching.cpp:136/187/242/286/317/…/676` | **无 SQL（进程内 list）** | 关键：纯内存 |
| **组队匹配 8 支** | `:400-427` → `PartyMatching.cpp:324/414/653` | **无 SQL（进程内）** | 仅 S13 |
| 角色信息保存 | `:429` → `:1691` | `Character` | |
| 背包保存 | `:432` → `:1723` | `Character.Inventory` | |
| 全局弹窗 | `:435` → `:1640` | 无 SQL | |
| 选项保存 / 宠物保存 | `:438/:441` → `:1730/:1761` | `OptionData`, `T_PetItem_Info` | |
| 重置/PK/物品追踪/详情 | `:444-452` → `:1782/:1789/:1796/:1807/:1815` | `Character`, `ItemTracking`, `PkDetails` | 0xD7 家族 |
| 大师重置 | `:447` → `:1823` | `MasterSkillTree` | |
| 副本排行 5 支 | `:453-466` → `:1830/:1846/:1862/:1878/:1894` | `RankingDuel/BC/CC/DS/IT` | |
| 创造卡保存 | `:468` → `:1910` | `CreationCard` | 仅 S13 |
| 冰风谷信息保存 | `:471` → `:1916` | `Crywolf` | |
| SNS 保存 | `:474` → `:1923` | `SNSData` | |
| 自定义怪奖励/自定义竞技场 | `:498/:501` → `:1941/:1948` | `CustomMonsterReward`, `RankingCustomArena` | |
| 角色上线/下线 | `:528/:531` → `:1955/:1977` | 内存角色表 | |
| 跨服私聊 | `:534` → `:2001/:2032` | 无 SQL（转发） | |
| 城堡攻城 35 支 | `:582-692` → `:2060`–（`CastleDBSet.cpp`） | `T_CastleSiege*` | 0x80 内层 26 支（含 0xA0/A1 自定义）+ 0x81-0x89 共 9 支 |
| 好友/邮件 | `CSProtocol.cpp:82 ChatServerProtocolCore` | `Friend`, `Memo` | **ChatServer 职责，不计 DS** |
| 公会/联盟 | `ESProtocol.cpp:83 ExDBServerProtocolCore` | `Guild`… | **EXDS 职责，不计 DS** |
| 格雷莫里箱 4 支 | `:477-496` → `:483+` | `GremoryCase` | |
| 物品找回 2 支 | `:517-526` → `CRestoreItemDBSet.cpp:89` | `T_RestoreItem_Inventory` | |
| 屏蔽聊天 3 支 | `:503-515` → `CBlockChatUserDBSet.cpp`（`WZ_ChattingBlockUser*`） | `BlockChat` | |
| 迷宫 8 支 | `:537-567` → `LabyrinthDBSet.cpp`（`WZ_Labyrinth_*`） | `T_Labyrinth*` | |
| 4 代大师技能树 | `:569-580` → `MasterSkillTree_4th.cpp` | `MasterSkillTree_4th` | 仅 S13 |
| 狩猎记录 6 支 | `:699-720` → `HuntingRecord.cpp`（`WZ_HuntingRecord*`） | `HuntingRecord` | |
| 炸弹狩猎 4 支 | `:722-737` → `CBombHuntDBSet.cpp`（`WZ_BombHunt*`） | `BombHuntSet` | |
| 离线挂机/离线数据 | `:739-780` → `OfflineMode.cpp:35` | `OfflineMode`, `Character` | 8 sub（含硬件ID/保存DT） |
| 阿卡战争 | `ArcaBattle.cpp:22`（**空函数体**） | — | **有文件无实现**，不计有 |

### 2.4 S16（Legend Server_Link）

严格说这是 **ServerLink**，不是完整 DS；职责面只覆盖 6 域。证据：`ServerSocketMgr.cpp:20-97` 的 60 条表项。

| 职责 | 文件:行 | 关键 SQL / 表 | 备注 |
|---|---|---|---|
| 服务器上线登记/事件状态广播 | `ServerSocketMgr.cpp:23` → `ServerSocket.cpp:77` | `signal`（`Main.cpp:87-111`） | 20 槽广播 |
| 公会聊天/联盟聊天/公告/帖子 | `ServerSocketMgr.cpp:25-30` → `ServerSocket.cpp:92/99` | 无 SQL（转发） | |
| 私聊转发 | `ServerSocketMgr.cpp:30` → `ServerSocket.cpp:99 HandleWhisper` | 无 SQL | |
| 公会创建/解散/成员增删/职位/关系/分数/公告 | `ServerSocketMgr.cpp:32-38` → `ServerSocket.cpp:418-453`；`GuildMgr.cpp:27/51/176/281` | `Guild`, `GuildMember` | 建会走 `GuildCreateQueue.cpp:26` |
| 攻城 15 支 | `ServerSocketMgr.cpp:40-58` → `CastleSiege.cpp:11/47/79/122/157/178/192/219/231/246` | `castle_siege*`（`QUERY_MUDATABASE_CASTLE_SIEGE_*`） | 读/存全 |
| 角色上下线 | `ServerSocketMgr.cpp:59` → `Character.cpp:42` | `character_info.online`（`Main.cpp:70`） | |
| 角色创建（队列化） | `ServerSocketMgr.cpp:62` → `CharacterCreateQueue.cpp:26` | `character` | |
| 角色删除（**级联清理 ~25 张表**） | `ServerSocketMgr.cpp:63` → `ServerSocket.cpp:166` | `character_hunting_record`, `labyrinth*`, `mini_bomb*`, `mu_roomy*`, `numeric_baseball`, `quest_guided`, `warp_favorite`, `item_pentagram`, `monster_soul`, `dungeon_instance`, `event_ranking`, `jewel_bingo*`… | **本季最独特职责** |
| 管理员处罚（踢/禁足/禁言/封号） | `ServerSocketMgr.cpp:65` → `ServerSocket.cpp:532`（type 0-3） | `penalization_character_*` | |
| 管理员传送/定位 | `ServerSocketMgr.cpp:66` → `ServerSocket.cpp:624` | 无 SQL | |
| 冰风谷读/写 | `ServerSocketMgr.cpp:68-69` → `Crywolf.cpp:11/36` | `crywolf` | |
| **公会匹配 10 支（DB 持久化）** | `ServerSocketMgr.cpp:71-79` → `GuildMatching.cpp:136/187/242/286/317/…/676` | `guild_matching`（`:17` SELECT、`:271` INSERT、`:306` DELETE） | **唯一把匹配持久化的季** |
| 阿卡战争 10 支 | `ServerSocketMgr.cpp:83-92` → `ArkaWar.cpp:43/78/123/151/170/191/220/245` | `arka_war` | |
| 角色信号 | `ServerSocketMgr.cpp:94` → `ServerSocket.cpp:776` | — | |

> S16 **没有**：物品序列号、仓库、背包保存、商城、个人商店、五角星、Muun、活动仓库、任务、迷宫写入、助手…… ⇒ 用它做“老季有”证据时必须限定在它覆盖的 6 域内。

### 2.5 S20.2（反编译与本轮IDA）

下表保留旧C语料的功能锚；本轮已用IDA补主分发器控制流，S20 `0x1400286F0` 与S21 `0x1400296E0` 有效head均93，详见§4。不能再说“无控制流可读”。

| 职责 | 文件:行（`DataServer_recovered.c`） | 表 |
|---|---|---|
| 事件芯片/血堡石 | `:33901/:33907` | `T_MU2003_EVENT`, `T_BLOOD_CASTLE` |
| 个人商店 | `:68172/:69514` | `PersonalShopRenewalList` |
| 格雷莫里箱 | `:58655/:61486` | `GremoryCase` |
| 幸运币 | `:30023/:30064` | `LuckyCoin` |
| 幸运道具 | （`LuckyItem` 表） | `LuckyItem` |
| 活动仓库 | `:9723/:30680` | `EventInventory` |
| Muun | `:9742/:30758` | `MuunInventory`, `MuunPeriodItem` |
| 迷宫 | `:60094/:60219` | `T_LabyrinthLeague*` |
| 任务击杀计数 | `:28696/:28704` | `QuestKillCount` |
| 战斗通行证 | `:12609/:12900` | `BattlePassInfo/DailyMissionInfo/Schedule` |
| 神器 | `:9116/:32443` | `ArtifactSystem` |
| 账号锁 | `:6027/:6034` | `AccountLockout` |
| 死亡经验恢复 | `:25664/:25764` | `DeathExpRecovery` |
| 怪物灵魂转换 | `:34168/:34186` | `MonsterSoulConverter*` |
| WossPvP | `:77648/:77655` | `WossPvPBattle*` |
| MuAds | `:23905/:23912` | `MuAds` |
| DngPvP | `:46522/:46546` | `DngPvP` |
| 封禁（机器码） | `:33867/:33872` | `BanMacInfo` |
| 物品补偿等级 | `:56519/:56579` | `ItemCompensationLevel` |
| 玩时事件 | `:29159/:29166` | `PlayTimeEvent` |
| 圣诞/Leo NPC | `:28853/:28788` | `EventSantaClaus`, `EventLeoTheHelper` |
| 离线找回 | `:34801/:34807` | `RestoreOffline` |
| 物品掉落限制 | `:20731/:57600` | `ItemDropLimit` |
| 公会/成员 | `Guild`, `GuildMember` | 有 SQL（13 条 `UPDATE Guild`） |
| **无本季承载证据**：`PartyMatching` / `ItemTracking` / `CreationCard` / `T_ShopReBuy*` / `MineSystem` | — | 不含公会匹配：S20 case0x28与S21归一化同形、零SQL；旧SQL扫描漏掉内存功能 |

---

## 3. 合并后的职责矩阵

`✓` = 有运行时实现（SQL/转发 + 回帧）｜`△` = 只有部分/桩/仅级联删除｜`—` = 无｜**血缘数** = S9.5/S12(1) + S13(1) + S16(1)，S20.2 不计入血缘。

| # | 职责（合并名） | S9.5 | S12 | S13 | S16 | S20.2 | 独立血缘 | S21 判定 |
|---|---|---|---|---|---|---|---|---|
| 1 | 服务器注册/登录 | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 2 | 角色列表查询 | ✓ | ✓ | ✓ | △ | ✓ | 3 | 实现 |
| 3 | 角色创建 | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 4 | 角色删除（含槽位压实/级联） | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 5 | 角色信息加载 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 6 | 角色信息保存 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 7 | 背包物品保存 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 8 | 仓库读写 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 9 | 仓库金币/扩容 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 10 | 物品序列号取号 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 11 | 宠物道具存档 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 12 | 选项数据（技能键） | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 13 | 城堡攻城 | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 14 | 冰风谷（读/存/同步） | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现；同步/广播按本季布局，勿套旧季码值 |
| 15 | 阿卡战争 | ✓ | ✓ | △ | ✓ | ✓ | 2 | 实现 |
| 16 | 阿刻戎守护 | ✓ | ✓ | — | — | — | 1 | 原版无，不补 |
| 17 | 混沌城堡决赛 | ✓ | ✓ | — | — | ✓ | 1 | 实现 |
| 18 | 恶魔广场决赛 DSF | ✓ | ✓ | — | — | ✓ | 1 | 实现 |
| 19 | 副本排行（决斗/血堡/混沌/恶魔/幻影） | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 20 | 事件芯片 + 血堡石 | ✓ | ✓ | — | — | ✓ | 1 | 实现 |
| 21 | 幸运币 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 22 | 幸运道具 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 23 | 商城（InGameShop/CashShop） | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 24 | 个人商店 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 25 | 格雷莫里箱 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 26 | 五角星宝石 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 27 | Muun 精灵背包 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 28 | 活动仓库 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 29 | 迷宫 | — | — | ✓ | △ | ✓ | 1 | 实现 |
| 30 | 狩猎记录 | — | — | ✓ | △ | ✓ | 1 | 实现 |
| 31 | 炸弹狩猎 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 32 | **公会匹配** | — | — | ✓ | ✓ | ✓ | **2** | 实现：0x28内存匹配；尾均值已有生产真库验证 |
| 33 | 组队匹配 | — | — | ✓ | — | — | 1 | 原版无 → 已删 |
| 34 | Gens 阵营 | △(仅头) | △ | ✓ | — | ✓ | 1 | 实现 |
| 35 | 助手（Helper/MuHelperPlus） | — | — | ✓ | — | ✓ | 1 | 实现 |
| 36 | 圣诞/Leo NPC 状态 | ✓ | ✓ | ✓ | — | ✓ | 2 | 实现 |
| 37 | 离线挂机数据 | — | — | ✓ | △ | ✓ | 1 | 实现 |
| 38 | 角色改名 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 39 | 角色名合法性/重名 | — | — | ✓ | ✓ | ✓ | 2 | 0x0A 语法校验有承载；建角重名门另在 0x02，不混作同一接口 |
| 40 | 重置信息（普通/大师/强化） | — | — | ✓ | — | ✓ | 1 | 实现 |
| 41 | 封号/禁言/封字 | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 42 | 公告/多帖/弹窗 | ✓ | ✓ | ✓ | ✓ | ✓ | 3 | 实现 |
| 43 | 物品找回 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 44 | 屏蔽聊天名单 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 45 | SNS 数据 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 46 | 物品追踪 | — | — | ✓ | — | — | 1 | 原版无 → 已删 |
| 47 | 创造卡 | — | — | ✓ | — | — | 1 | 原版无 → 已删 |
| 48 | 大师技能树 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 49 | 4 代大师技能树 | — | — | ✓ | — | — | 1 | 原版无 → 已删 |
| 50 | 任务击杀计数 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 51 | 任务世界 | — | — | ✓ | — | ✓ | 1 | 实现 |
| 52 | 期限 buff | ✓ | ✓ | — | — | ✓ | 1 | 实现 |
| 53 | 期限道具 | ✓ | ✓ | — | — | ✓ | 1 | 实现 |
| 54 | 回购 ReBuy | ✓ | ✓ | — | — | — | 1 | 原版无 → 已删 |
| 55 | UBF（→ BattleCore） | ✓ | ✓ | — | — | ✓ | 1 | 实现（0xE7 改名承接） |
| 56 | 采矿系统 UPT | ✓ | ✓ | — | — | — | 1 | 原版无 → 已删 |
| 57 | 安全锁 SecLock | ✓ | ✓ | — | — | — | 1 | 原版无 → 已删 |
| 58 | 怪物击杀计数 | ✓ | ✓ | — | — | ✓ | 1 | 实现（0x0F/12） |
| 59 | PK 击杀数 | ✓ | ✓ | — | — | ✓ | 1 | 实现（0xE3） |
| 60 | 跨服角色转移 | ✓ | ✓ | — | — | — | 1 | 原版无 → 已删 |
| 61 | **跨服私聊/频道** | ✓ | ✓ | ✓ | ✓ | — | **3** | 本季DS无承载，不算rewrite遗漏 |
| 62 | 角色上下线登记 | — | — | ✓ | ✓ | ✓ | 2 | 实现（0x70/71 内存表） |
| 63 | 服务器信号/事件状态广播 | — | — | — | ✓ | — | 1 | 原版无（属 ServerLink 概念） |
| 64 | 管理员处罚/传送指令 | — | — | △ | ✓ | — | 1 | 由 0x0F/02 CtlCode + GS 承接 |
| 65 | 收藏传送/进化怪/战斗通行证/神器/翅膀… | — | — | — | — | ✓ | 0（S21 世代新增） | 实现 |
| 66 | 服务器心跳/20 槽注册表 | — | — | — | — | — | 0（S21 世代新增） | 实现 |

**统计**：66 条职责；**≥2 独立血缘 = 31 条**（#1-15, 19, 21-28, 32, 36, 39, 41, 42, 61, 62）。

---

## 4. S20→S21控制流增量

本轮实际MCP导出两季主分发器与选角、启动业务循环、迷宫函数切片（每季另补1支专项函数）。两季主分发器有效head均93，零差集；新Hex-Rays把共同无操作组展开为case，256个标签不能计256功能。归一化地址/临时变量/标签后，88个head分支相同，差异仅31/49/52/80/FD；这种归一化不证明被调函数等价。

| 差异 | 当前裁定 |
|---|---|
| 31 | S21增加feature45币栏：1673B @6009，普通Inventory仍5975B @34；rewrite `CInventorySaveHandler` 已承载 |
| 49/52 | SQL与实参相同；查询上下文构造/公共游标清理的反编译表达变化，不是缺功能 |
| 80/18 | S20内联，S21调用 `sub_140025E70`；本轮补读被调体保留组号/更新调用/20B应答，新增a1非空门；不是功能删除 |
| FD/62 | S20调 `sub_140041760`（SELECT EmoteSystem），S21移除。旧FeatureCatalog注释5B/62错误，5B在两季共同无操作组 |

SQL strings既有复核：105个WZ过程双向相同；对象仅S20多EmoteSystem；归一化语句515同、S20多1/S21多7。原证据在DS `docs/evidence/S20 取证材料（未随仓分发）.txt`。本轮完整切片与差异在 `build/ds-review-20261101/`，不声称全库逐函数完工。

## 5. 易误判职责的现值

| 项 | 实际状态 | 后续边界 |
|---|---|---|
| 公会匹配 | S13为内存list；S16的GuildMatching.cpp:17/271/306读写数据库；S21 case28零SQL，重写同形 | 保守字段命名不构成已证实语义错误；禁止仅因S16有表就给S21补持久化 |
| 浏览行尾 | GuildRegistry计算成员等级均值，CQueryManagerHandler行尾224..227消费；新MCP确认S20 049340/S21 049F00在每次入会重查两列，我方已改入会当场重查 | 时效已修；真库回归只走辅助链，原版整条链 A/B 仍缺。查询异常可能打断已落库入会，详 DS 总账§三 |
| 删角级联 | S13 DataServerProtocol.cpp:1054也调用WZ_DeleteCharacter；S21原版同形，既有真库SP定义含59条DELETE | 不再重复立“DS没手写删子表”缺陷；原版自身未清表另记产品行为 |
| 跨服私聊 | 旧季DS有；S21原版DS无对应承载 | 不断言已迁ChatServer；归属未证，不强塞旧码进DS |
| 冰风谷同步 | S9.5 DSprotocol.cpp:3142、S12:3201；S21 1E广播、1F查询、49保存 | 按S21实际布局核GS生产与消费，不能由0x1E名字判语义替换错误 |
| 旧季专有 | 组队匹配、回购、采矿、安全锁、跨服转移、物品追踪、创造卡、4代大师树等无本季原版承载 | 不作为rewrite遗漏；本季已有同名近义族需分别核对，不能按搜索词命中定案 |
| FeatureCatalog | CGuildMatching已改implemented并指向实际handler，Emote入口已订正FD/62；其余提示仍非完成证明 | 不重复列已修两项；按实际派发/状态/回程裁定 |

## 6. 复核与限制

本轮重读四套源码的DS分发入口、S13匹配/删角、S16匹配持久化及S9.5/S12冰风谷函数；保留§2的旧季广度清单作为源码索引，未声称逐文件逐行重审全部旧季。主分发器对子函数的功能等价仍需沿调用链补证。

运行时、SQL对象和出站复跑命令统一见[总账§五](../../DataServer_现状总账_2026-09-14.md)。本轮构建、自测、TCP集成均通过；真库A/B结果由总账引用results.json，不在本页重复维护数字。旧版本已修复候选的逐轮经过查git，不保留删除线任务。

2026-11-02 本次复核：本地构建、自测、集成、NativeAB 自检均通过；运行注册 324/93head，missing=0。既有完整真库轮为117例；30-save 单例另验，合并主测32/93head但不是118例同轮全绿。S20/S21 公会等级查询体重新经 MCP 导出；新增异常收敛缺陷及固定槽位模型差异见总账§3.1。9152B 窗口五类机制复算/反证通过，仍保留机制推断边界。不在本页重复开放任务。

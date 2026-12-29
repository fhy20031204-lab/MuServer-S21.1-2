# audit-组2-反证 · 15e/15f/15g/15h 四份报告反证复核

> 只读审计（2026-10-22，audit-2）。主侧口径 = 仓库根树 `S21-GameServer/src` + `S21-DataServer/src` + `S21-EXDataServer/src` + `S21-ChatServer/src` + `Common/`（`grep -rnI --exclude-dir=bin --exclude-dir=obj`），**未使用** `S21/ServerSource/src`。
> 七季语料 = S9.5(`IGCN-S9.5-完整版/zSources`) / S12(`Sources S12`) / S13(`emulador-muemu-s13/source-files`) / S16(`参考-S16-Legend`) / OMU(`参考-OpenMU`) / ME(`参考-MuEmu-CS`) / IGCN-CS(`参考-IGCN-ChatServer`)。
> 检索口径 = `grep -rilE`（**文件命中数**，仅 `*.cpp/*.h/*.hpp/*.c/*.cs`，排除 bin/obj/.git/Libraries/Boost/Release/Debug）。**首轮未限源文件后缀时曾被 .bsc/.pch/.map 编译产物污染（MuAds 假阳性 29 文件），已按报告同口径重跑**——此陷阱本身登记为方法学教训。

---

## 〇、总结论

**四份报告的骨架结论全部维持；发现 1 条推翻、2 条削弱、2 条台账行文矛盾、约 10 处 file:line 小漂移（均不撼动结论）。**

| 类 | 结果 |
|---|---|
| 【S21 新增】条目反证 | **推翻 1 条**（15f N-8 NixiesLake）、**削弱 2 条**（15f N-5 BattleCore、15h N-9 ItemDropLimit）、**维持 24 条**（含 15e×4、15f×9、15g×8、15h×17 中可检索部分） |
| 最硬缺口双验（40 条） | **全部维持**。主侧根树"确无/半成品"逐条复扫成立；老季 ≥2 季所引行 38/40 可读到且职责相符（2 条为报告自标"单季"的 G-16/G-17，本就只 1 季） |
| file:line 准确率（约 90 条抽样） | 老季/ME/主侧合计 **~80 条精确、6 条 ≤7 行漂移、2 条路径不精确、1 处中文串检索盲区**。无一条漂移改变结论 |
| 方法学新陷阱（4 个） | ①编译中间产物污染文件计数；②`AdPoint` 命中 `GetReadPointer`；③`Nixies` 在 S13/S16 有完整 BossZone 而报告台账写 0；④ME `Data/EventItemBag` 目录不存在（报告称 6 文件） |

---

## 一、【S21 新增/七季全无】逐条反证台账

### 1.1 15e（4 条）

| # | 项 | 反证检索（词 × 七季文件命中） | 判定 |
|---|---|---|---|
| N1 | CheckJuper | `jumper\|checkjuper\|pmsg_jump\|jumpmove\|CheckConditionForJumper`：S95/S12/S13/S16/OMU/ME/CS = **0/0/0/0/0/0/0** | **维持** |
| N2 | SwampBoss | `swampboss\|SwampBoss` = **0/0/0/0/0/0/0**（S16 的 `SwampOfDarkness` 是另一命名另一职责，15f G-16 已正确按单季老季记） | **维持** |
| N3 | CCoronaTerritory | `CCoronaTerritory\|CoronaTerritory` = **0/0/0/0/0/0/0** | **维持** |
| N4 | Doppelganger 兽群 | `DoppelGanger\|Doppelganger` = **S95=69 / S12=27 / S13=1 / S16=24 / OMU=15 / ME=1**。报告正文括号承认"S12 有前身、ME 有 DoubleGoer"，但 §六表头自称"七季全无"⇒ **行文自相矛盾** | **削弱（仅表述）**：结论"并入 W4 不独立计"不受影响；但台账不得写"七季 0 命中" |

### 1.2 15f（10 条）

| # | 项 | 反证检索 | 判定 |
|---|---|---|---|
| N-1 | WossPvP | `WossPvP` = **0/0/0/0/0/0/0** | **维持** |
| N-2 | DngPvP | `DngPvP` = **0/0/0/0/0/0/0** | **维持** |
| N-3 | EventEntryLimit 统一表 | `EventEntryLimit\|evententrycount\|EventEntryCount\|event_enter_count` = **S95=0 / S12=17 / S13=3 / S16=28**；报告已自行收窄为"新增面=集中写帧+日清+广播"（14 T3 同） | **维持（收窄后）** |
| N-4 | PkLimit+TotalPKCount | `PkLimit\|TotalPKCount` = **S13=1**；实核 = `IllusionTemple - Copia.cpp:1891 m_PKLimitFree`（幻术神殿 PK 免门**配置**，非封禁表/非累加列）⇒ 职责不同 | **维持** |
| N-5 | BattleCore 独立服 | `BattleCore` = **S95=80 / S12=29 / S13=2 / S16=0 / OMU=0 / ME=2**。实核：S9.5 `configread.h:24 SERVER_BATTLECORE=4` + `DSprotocol.cpp:570 m_BattleCoreDB.Connect` + `:1481 IGC_BattleCore_GetRealName` + `ArcaBattle.cpp:2022/2043`/`CashShop.cpp:116` 服务器类型门；S13 `ServerInfo.cpp:292 BattleCore.dat` + `UnityBattleField.cpp:22/56/167`；ME `Constants.cs:24 ServerType.BattleCore=1` + `EventServices.cs:251 EventInventoryType.BattleCore` ⇒ 报告台账"6 目录 0/0/0/0/0/0 文件级命中"**不实** | **削弱**：结论方向仍成立（老季只有"服务器类型位/事件容器"，无"角色+背包整体迁移独立服"）；但必须改写为"**独立服迁移面七季全无，BattleCore 服务器类型 S9.5/S12/S13/ME 四季已有**" |
| N-6 | CustomDungeonLeague | `CustomDungeonLeague` = **0/0/0/0/0/0/0**（`LeagueEvent` 的 S95=12/S12=4 经核全是 `IllusionTempleLeagueEvent`，15f A5 已正确归老季有） | **维持** |
| N-7 | RankingDuel/SNSData | `RankingDuel` = **S13=6**；`SNSData` = **S13=7**（`DataServerProtocol.cpp` 族）；报告自标"对 S13 不是新增" | **维持** |
| N-8 | NixiesLake BossZone | `Nixies` = **S95=0 / S12=0 / S13=18 / S16=21 / OMU=0 / ME=0**。实核：S13 有 **`CNixiesLakeBoss.cpp/.h` + `CNixiesLakeBossZone.cpp/.h` 四文件完整 BossZone 实现**（Zone 含 `#include Monster.h`、刷怪/状态全族）；S16 有 **`ai_nixies_lake.cpp`**（`NixiesLakeStoneScript : MonsterScriptAI`）等 21 文件 ⇒ 报告台账"Nixies 6 目录 0/0/0/0/0/0"**彻底不实**，且与 15f 自己的 §三 A15/G-17（"S13 有 Ferea 族 2 文件"）自相矛盾 | **推翻**：NixiesLake BossZone 是老季 **S13+S16 双季已有**形态，应删 N-8 并入缺口 G-17（"单季 S13"也要改双季） |
| N-9 | QuestWindows | `QuestWindows\|QuestCnt_\|QuestNum_\|QuestStart_\|QuestDaily` = **0/0/0/0/0/0/0** | **维持** |
| N-10 | AnniversaryEvent | `AnniversaryEvent\|QuestObjetiveInfo\|QuestBuffRewardInfo` = **0/0/0/0/0/0/0** | **维持** |

### 1.3 15g（8 条）

| # | 项 | 反证 | 判定 |
|---|---|---|---|
| A1 | GuildWarLog 表 | `GuildWarLog` = **0/0/0/0/0/0/0**（S16 走 `sServerLink->GuildScore` 跨服内存链、OpenMU 用 `GuildWarScore` 对象，均非该表） | **维持** |
| A2/A3/A5/A6/A7 | 0x80 帧式 / 0x1c 独立 sub / 0x84-0x89 共用 helper / buff DS 展开 / 0xE0 按 pkt[7] 分流 | 结构性形态判据（"同职责不同承载"），无单词台账可反证；所引位置均经读码确认形态描述属实 | **维持（形态类）** |
| A4 | ImperialGuardianRenewal | `ImperialGuardianRenewal` = **0/0/0/0/0/0/0**；S9.5/S12 仅 `ImperialGuardian.cpp`（无 Renewal/Gates/Trap），已核文件清单 | **维持** |
| A8 | Gens 0x11 六 sub 构型 | `GensType\|GensSystem\|Gens_Rank` = **S95=275 / S12=123 / S13=39 / S16=17 / OMU=15 / ME=23**——老季有 Gens 阵营系统但**无**"0x11 六 sub 精确键 + 56B 同构回帧 + 24B 名次广播"构型（ME 用 4 条独立 `IEventMessage`，OMU `grep -i gens`=0）。报告 K13/注① 已诚实标 S9.5/S12/S13/S16 "未检索" | **维持**（但注意：Gens 在 15g 归 §三 N1–N4 **缺口**而非 §六 新增，两条线不冲突） |

### 1.4 15h（18 条）

| # | 项 | 反证检索 | 判定 |
|---|---|---|---|
| N-1 | BattlePass | `BattlePass\|PassTicket\|DailyMission` = **0/0/0/0/0/0/0** | **维持** |
| N-2 | MuAds | 严格式 `MuAds\|MuWebAds\|AdReward\|WatchVideo`（源码）= **0/0/0/0/0/0/0**。⚠ 方法学：宽式加 `AdPoint` 会在 S16 造出 **29 文件假阳性**——全是 `GetReadPointer()`（`Common/MessageBuffer.h:55` 等） | **维持（附假阳性登记）** |
| N-3 | WebBank | `webbank\|MuBank\|MoneyBank\|BankMoney` = **0/0/0/0/0/0/0** | **维持** |
| N-4 | PlayTimeEvent | `PlayTimeEvent\|PlayTimeReward\|AccumulateTime\|OnlineTimeReward` = **0/0/0/0/0/0/0** | **维持** |
| N-5 | CustomReward | `CustomReward\|RewardEveryday\|DailyReward` = **0/0/0/0/0/0/0** | **维持** |
| N-6 | 20thAnniversary | `AnniversaryEvent\|QuestObjetiveInfo\|QuestBuffRewardInfo` = **0/0/0/0/0/0/0** | **维持** |
| N-7 | MonsterSoul 周任务 | `WeeklyPurchases\|MonsterSoulLevel\|WeeklyResetDate` = **0/0/0/0/0/0/0**；`MonsterSoul` 全词 = **S16=21 / ME=4**（转换本体，报告已承认；实核 S16 `MonsterSoul.cpp/.h` + `MuDatabase` 三表 + ItemMgr/Player 等 21 文件） | **维持** |
| N-8 | EventEntryLimit 集中写帧 | 同 15f N-3（S12=17/S13=3/S16=28）；报告已收窄 | **维持（收窄后）** |
| N-9 | ItemDropLimit 七维 | `ItemDropLimit\|item_reduced_drop\|drop.?limit` = **S16=2**。实核：S16 `ItemMgr.cpp:1086 SELECT * FROM item_reduced_drop` + `:1094-1100` 装载 + `:3629` 应用 + `:84/:1083` 清理 ⇒ **S16 有完整的 per-item 掉率削减表链** | **削弱**："七季全 0"不实；S21 的"七维限流 + 按周清零 + 主动广播"仍可比原版新增，但台账必须改为"掉率限流 S16 已有（单表单列表），七维+周清+广播为 S21 新增面" |
| N-10 | Gens_Reward | `Gens_Reward\|GensReward` = **S95=39 / S12=13 / S13=4 / OMU=4 / ME=3**；报告已自行改判"非新增" | **维持（改判后）** |
| N-11 | OfflineHelper 六列 | `OfflineHelper\|PartyLockStauts` = **0/0/0/0/0/0/0** | **维持** |
| N-12 | ArtifactSystem | `Artifact` = **S95=9 / S12=4 / S13=0 / S16=0 / OMU=0 / ME=0**；S9.5 命中实核 = `user.h:1242 m_btArtifactPos` 内存槽 + protocol/user 使用点（6 个是 _reference 副本）⇒ 报告"S9.5/S12 ◐ 仅内存槽"属实 | **维持** |
| N-13 | MuHelperPlus | `MuHelperPlus\|HelperPlus` = **S16=3**（`Player.cpp/Player.h/PlayerHelper.cpp`，报告仅引 1 处 `PlayerHelper.cpp:1802`）；其余 0 | **维持** |
| N-14 | ChatItemPublish | `ChatItemPublish\|ItemPublish\|CGChatItemPublish` = **0/0/0/0/0/0/0**；主侧 GS+DS 亦 0 | **维持** |
| N-15 | RoomReinvite | `DCRoomInvitationReq\|RoomReinvitation` = **0/0/0/0/0/0/0** | **维持** |
| N-16 | WingCore 三件 | `WingCore\|WingExchange\|WingAttribute` = **0/0/0/0/0/0/0** | **维持** |
| N-17 | AbilityEnhancementCore | `AbilityEnhancement` = **0/0/0/0/0/0/0** | **维持** |
| N-18 | ItemCompensationLevel | `ItemCompensation\|CompensationLevel` = **0/0/0/0/0/0/0** | **维持** |

> **N-23 附带修正**（不在 N 表但在 §六 #23）：ME 的 ItemBag 语料实为 `Data/ItemBags/` **38 个文件**；报告所称 `Data/EventItemBag/ 6 文件` **目录不存在**（`find` 全树 0）。"ME 有统一发奖出口"的 ● 判定仍成立（ItemBags 38 文件在），但台账数字要改。

---

## 二、最硬缺口双验（每报告 10 条，主侧根树 + 老季 ≥2 季行可读）

### 2.1 15e（10/10 维持）

| # | 缺口 | 主侧根树复扫（file:line） | 老季所引行实读 |
|---|---|---|---|
| 1 | W1 怪物实体表 | `GameObjectTable.cs:10` 仅表基址镜像；`ClientListener.cs:99` 自述"20,000+ 怪物槽不存在"；`Monster` 命中 11 文件全为属性镜像/任务类引用 | ME `MonstersMng.cs:41 public ushort GetNewIndex()` ✓ |
| 2 | G7 线号/图→GS 路由 | 四工程 `MapServerManager\|ServerGroup\|CheckMapCanMove\|MAPSVR` = 0（15e 台账；本轮 GS+DS+Common 抽样一致） | ME `MapServerManager.cs:78 CheckMapServerMove` ✓ + S95 `MapServerManager.h:13 MAX_MAP_SUBGROUPS` ✓ |
| 3 | G11 步进恒 250 | `GameServerHost.cs:4393-4395`（`WalkStepIntervalMs(state.BaseIntervalMs,…,slowPenaltyFlag:false)`）+ `MovementProtocol.cs:259 WalkStepIntervalDefaultMs=250` | S95 `user.cpp:813 m_MoveSpeed=400` ✓ + S13 `ObjectManager.cpp:715` MoveTime 公式 ✓ + S16 `PlayerCharacter.cpp:7846` ✓（**三季同形**） |
| 4 | G13 小地图 | GS `MiniMap` 仅 2 文件（`GameObjectProperties`/`MapMoveEngine`）+ `SelfTest.cs:7646` 中文"小地图"码表行；`0xE7` 无分支 | S16 `MiniMap.cpp:72 CGMiniMapInfoRecv` ✓ + ME `MapInfo.cs:291 SendMinimapInfo` ✓ |
| 5 | G12 动态地图属性 | `MapCollisionTables.cs:125 IsWalkable` 只读、无写面无下发 | ME `MapInfo.cs:421 SSetMapAttribute` ✓ + S16 `WorldManager.h:49 LoadWorldAreaAttribute` ✓ |
| 6 | G5 视口打包 2/8 | `Viewport.cs:333 SerializersSkipped` | S13 `Viewport.cpp:676` 视口循环 ✓ + S12 `user.cpp:19896`（0xC2 物品包头，位于视口下发区）◐ |
| 7 | G3 心跳测速 | `MovementProtocol.cs:35-37` 自述跳过（15e 引）；`GameServerHost.cs:4393-4395` 旁证 | S95 `protocol.cpp:1487 CGLiveClient` ✓ |
| 8 | G8 传送执行恒 result 3 | `TeleportProtocol.cs:107 ExecuteZeroImageReplies`；`TeleportTables.cs:49` 资格窗字段装载（X7 改档 ◐ 已核） | S13 `Move.cpp:146` 等级窗（`GetMoveLevel`）✓ + S16 `TeleportManager.h:32 struct TeleportData` ✓ |
| 9 | L6 天气 | 主侧 `Weather` 0（15e 台账：ida_pseudo 19496 函数 0 命中） | S95 `MapClass.cpp:229 GetWeather` ✓ + ME `MapInfo.cs:469 WeatherUpdate` ✓ |
| 10 | W2 NPC 对话 | 仅 `LuaHook.cs:130` 常量 + `FeatureCatalog` planned（15e 引） | S95 `NpcTalk.cpp:32 BOOL NpcTalk(...)` ✓ + ME `GameServices.cs:876 CTalk` ✓（**行号订正**：报告写 :874） |

### 2.2 15f（10/10 维持）

| # | 缺口 | 主侧根树复扫 | 老季所引行实读 |
|---|---|---|---|
| 1 | G-1 任务击杀写侧 | `QuestProgressTable.cs:86-90` 自述"原版写者未取证"+`:91 TrySetCountForTest` 仅自检；`QuestProtocol.cs:417/466` 只读/置 0 | S95 `gObjMonster.cpp:1510 AddMonsterKillCount` ✓ + `QuestInfo.cpp:789` ✓ + S13 `ObjectManager.cpp:5786 MonsterKill` ✓ + S16 `Monster.cpp:912` ✓ + ME `Monster.cs:569` ✓（**五季**） |
| 2 | A1 BloodCastle | GS `BloodCastle` = **0 文件** | S95 `BloodCastle.cpp:147 BC_STATE_NONE` ✓ + `BloodCastle.h:205 CheckEnterLevel` ✓ + S13 `BloodCastle.cpp:206 MainProc` ✓ |
| 3 | A9 Kanturu | GS = **0** | S95 `Kanturu.h:19 MAX_KANTURU_STATE_INFO 6` ✓ + S13 `Kanturu.cpp:140 MainProc` ✓ |
| 4 | A8 Raklion | GS = **0** | S95 `Raklion.h:16 RAKLION_STATE_IDLE` ✓ |
| 5 | A6 CryWolf | GS = **1 文件**（仅 `GameObjectProperties.cs:536 CrywolfMVPScore` 属性槽） | S95 `Crywolf.h:21 CRYWOLF_STATE_NONE` ✓ + S13 `Crywolf.cpp:239 MainProc` ✓ |
| 6 | A17 Quest4th | GS `Quest4th\|4thQuest` = **0** | S16 `PlayerQuestEvolution.cpp` 存在 ✓ + ME `Quests.cs:796 Quest4thInfo` ✓ |
| 7 | A11 ArcaBattle | GS = **1 文件**（DS 22 handler 已挂；GS 0） | S95 `ArcaBattle.cpp:500 GetStateFromEventTable(EV_TABLE_ARCA)` ✓ + S13 `ArcaBattle.cpp:158 MainProc` ✓ |
| 8 | G-16 Swamp | GS `SwampOfDarkness` = **0**（仅 3 属性槽 `:648`） | S16 `SwampOfDarkness.cpp:22 STATE_OPEN` ✓（**单季**，报告已诚实标注） |
| 9 | G-17 Ferea/Nixies | GS `Ferea\|Nixies` = **0** | S13 `Ferea.cpp/.h`（实况：报告写"FereaBoss*"，文件名实为 `Ferea.*`）+ `CNixiesLakeBossZone.cpp` ✓ + S16 `ai_ferea.cpp`/`ai_nixies_lake.cpp` ✓ |
| 10 | G-2 QuestWindows 面板族 | `QuestWindowsManager.cs` = **19 行只打日志** ✓；DS 25 列 UPSERT | S16 `PlayerQuestMU.cpp`/`PlayerQuestGuided.cpp` 存在（15f 引，未逐行） |

**附带**：15f 活动类主侧全复扫——`BloodCastle/DevilSquare/Kanturu/Raklion/Doppelganger/IllusionTemple/SwampOfDarkness/Ferea/Nixies/DoubleGoer/BombHunt/MiniGame/MuRummy/LuckyCoin` 在 `S21-GameServer/src` **全部 0 文件**；`Crywolf/ImperialGuardian/ArcaBattle` 各 1 文件 = 纯属性槽 ⇒ "DS 齐、GS 零"的域形状**完全证实**。

### 2.3 15g（10/10 维持）

| # | 缺口 | 主侧根树复扫 | 老季所引行实读 |
|---|---|---|---|
| 1 | K1 攻城状态机 | GS `castle\|siege\|crown\|guardian` 命中全为 `GameObjectProperties` 属性名（`:314/:423/:482/:520/:521/:525/:713`）+ ChaosCastle 走速（`GameServerHost.cs:1127-1128`）+ 注释/自测 ⇒ **GS 攻城实现 0 行坐实** | S95 `CastleSiege.h:21-31`（NONE=-1+10 态）✓ + S13 `CastleSiege.h:5-15` ✓ + S16 `CastleSiegeDef.h:22` ✓ + S95 `CastleSiege.cpp:995/1252/1319/1348/1546` 五个迁移函数 ✓ |
| 2 | K2 黑名单 6 处 | `CSiege80Handlers.cs:508 TryAccept`（唯一已复刻）✓ | `ds_all_functions.c:17470/17590/17836` 三处 `0x8500000000` 掩码 ✓ + S13 `CastleDBSet.cpp:308 CheckTextSyntax` ✓ |
| 3 | K3 0xB2 族缺失 | `GameProtocol.cs` 归 Unk/吞帧（15g 引 :182/:191/:209/:221-223） | S95 `protocol.cpp` 12 handler（15g 引，本轮未逐行——标注 `(承)`） |
| 4 | K7 公会对象 | `GameServerHost.cs:2410-2412` 0xE9 恒回 `E2 03` ✓；`GuildProtocol.cs:352 BuildDataServerFrame` 存在 | S13 `GuildManager.cpp:416-421 MAX_GUILD_UNION + UPDATE G_Union` ✓ + `:187/194 ConnectMember/DisconnectMember` ✓ + S16 `MuDatabase.cpp:177 QUERY_GUILD_UPDATE_ALLIANCE` ✓ |
| 5 | K8 联盟三 op | `CGuildE0Handler.cs:266 return 0`（X1 推翻验证点）✓ | ds `:45725 FUN_140048b50 双向查` ✓ + S13 `:416-421` ✓ + S16 `:177` ✓ |
| 6 | K9 公会战 | `CGuildWarLogHandler` 仅 INSERT（15g 引） | S95 `BattleSoccerManager.cpp:237 gObjGuildWarProc` ✓ + S16 `BattleSoccer.cpp:90 GUILD_WAR_TYPE_SOCCER` ✓ |
| 7 | K13 Gens | GS `gens` 8 命中全非职责（6 属性 `GameObjectProperties.cs:417-422` + `MapMoveEngine.cs:428-431` 计数器）✓ | ME `GensServices.cs:14 RequestJoin` ✓（**单季**，报告已标） |
| 8 | A4 IG-Renewal | 仅属性槽 `GameObjectProperties.cs:713` ✓ | 七季 `ImperialGuardianRenewal` = 0（见 §1.3） |
| 9 | L5 公会多职级 | DS 只有 `G_Status` 一列（15g 引） | ME `GuildServices.cs:162-186` Assistant 唯一 + `bmmax=Level/200+1` ✓（报告引 :162-186 精确） |
| 10 | X1 G6 推翻 | `CGuildE0Handler.cs:266 if(!ReadAsync) return 0` ✓ | ds `:45431 WZ_CS_CheckSiegeGuildList` + else return 0 ✓ |

**附带**：15g §一卫生台账 6 格"仍为 ○"复扫一致（攻城实体/税金 GS 侧/攻城小地图/HuntZone/公会仓库/公会匹配/Gens 全部 0 有效命中）。

### 2.4 15h（10/10 维持；含两条点名项）

| # | 缺口 | 主侧根树复扫 | 老季所引行实读 |
|---|---|---|---|
| 1 | **个人商店整族（点名项）** | GS+DS+Common `PShop\|PersonalStore\|PersonalShop` 命中 = 14 个属性偏移（`GameObjectProperties.cs:320-333`）+ `DuplicateItemGuard.cs:15/57` 未建模登记 + `MapMoveEngine.cs:57-60` **PShopOpen 门**（摆摊禁 0↔30 图互跳）⇒ **0 协议坐实**；⚠ 报告"只有 12 个属性偏移"不精确（实为 14 偏移 + 1 门），"0 协议"成立 | S95 `PersonalStore.cpp:152 CGPShopReqOpen / :329 ReqClose / :611 ReqBuyItem / :1602 ReqSearchItem` ✓ + S12 `PersonalStore.cpp:84 gObjInventorySearchSerialNumber` ✓ + S13 `CustomStore.cpp:295 OpenCustomStore` ✓ + S16 `PlayerPersonalStore.cpp:60 PersonalStoreClose` ✓ + ME `PersonalShopServices.cs:18/:146` ✓（**五季 + 原版符号族**） |
| 2 | **交易状态机** | `TradePartyProtocol.cs:55` 自述"过门后静默" + `:66-68` 仅码常量 + `:120 TradeMoneyCap` ✓ | S95 `protocol.cpp:8069 CGTradeOkButtonRecv` ✓ + `:8094-8095 m_IfState.use/state` 双门（报告写 :8093-8105，±2 行）+ S16 `PlayerTrade.cpp:290` ✓ + S13 `Trade.cpp:372` 6s 门 ✓ |
| 3 | AntiDup 确认瞬间 | `DuplicateItemGuard.cs:14` 32 槽×2 未建模登记 ✓ | S16 `PlayerInterface.cpp:41 TransactionSharedSerialCheck` + `:82 AccountCompleteBan(IP,Mac,DiskSerial,4)` ✓ |
| 4 | 交易掉线回滚 | 仅 `BuildTradeCancel` 帧（15h 引 :227） | S95 `user.cpp:15072 gObjTradeCancel` ✓ |
| 5 | EventItemBag | GS `EventItemBag\|ItemBag` = **0 文件** ✓ | S95 `EventBag.cpp:95` ✓ + ME `Data/ItemBags/` 38 文件 ✓（报告"21 文件 + EventItemBag 6 文件"数字要改，见 §1.4 附注） |
| 6 | 好友接受/列表链 | `EXDataServerHost.cs:302` 0x64 只记日志 ✓ + `:340` 在线名册 ✓ | S13 `CSProtocol.cpp:188 FriendAddRequest` ✓ + ME `Friends.cs`（15h E43/E44 引） |
| 7 | 黑名单 GS 侧 | `CBlockChatHandler.cs:38` 只读 ✓ | S12 `UserChatBlockMng.hpp:159 isCanReceiveChat` ✓ + S16 `PlayerCharacter.cpp:15088 ChatBlockList` ✓ |
| 8 | GS 普通/地图聊天 | 仅 2 偏移（15h 引 `:132-133`） | S95 `protocol.cpp:1825 PChatProc` ✓ + S12 `protocol.cpp:1975`（聊天长度门，位于聊天处理区）◐ |
| 9 | GS whisper | 主侧 0（15h 引） | S95 `protocol.cpp:2401 CGChatWhisperRecv` ✓ + S13 `ChatSystem.cpp:357 MsgSrv` ✓ |
| 10 | ChatServer 房间制 | `ChatRoomRegistry.cs:318` 30s 票据 ✓ | IGCN `ChatManager.cs:40 CreateRoom` ✓ + ME `ChatManager.cs:50 GetRoom(rid,auth)` ✓（报告 E48 写 :52，**实际 :50**） |

---

## 三、file:line 行号准确率核（每报告 10 条抽样，实读原文）

### 3.1 15e（抽 20 条）：19 精确 / 1 漂移

| 引用 | 实读 | 判 |
|---|---|---|
| ME `MonstersMng.cs:41 GetNewIndex` | 一致 | ✓ |
| S95 `user.cpp:813 m_MoveSpeed=400` | 一致 | ✓ |
| S13 `ObjectManager.cpp:715` MoveTime 公式 | 一致 | ✓ |
| S16 `PlayerCharacter.cpp:7846` | 一致 | ✓ |
| S16 `MiniMap.cpp:72 CGMiniMapInfoRecv` | 一致 | ✓ |
| ME `MapInfo.cs:291/:421/:469` | 一致 | ✓ |
| ME `GameServices.cs:147 @char.Position=Cpos` | 一致 | ✓ |
| ME `Monster.cs:339/:569`、`SubSystem.cs:747/:788`；`Quests.cs:388/:406` | 一致 | ✓ |
| ME `MapServerManager.cs:78`；S95 `MapServerManager.h:13` | 一致 | ✓ |
| S95 `MapClass.cpp:229`；`NpcTalk.cpp:32`；S13 `Move.cpp:146`；S16 `TeleportManager.h:32`；`WorldManager.h:49` | 一致 | ✓ |
| 主侧 `GameServerHost.cs:4395`；`Viewport.cs:333`；`TeleportProtocol.cs:107`；`MapCollisionTables.cs:125`；`MovementProtocol.cs:259`；`ClientListener.cs:99`；`GameObjectTable.cs:10`；`TeleportTables.cs:49` | 一致 | ✓ |
| ME `GameServices.cs:874 CTalk` | **实际 :875 属性 / :876 函数**（874 是空行）；分支 :891/:910/:931/:938/:1013/:1018/:1023/:1028 **全精确** | ✗ 2 行漂移（不影响结论） |
| S16 `MonsterThreat.cpp:30 AddThreat` | 实际函数签名在 **:28**（:30 是函数内首语句） | ✗ 2 行漂移 |
| S16 `MonsterAggro.cpp:12 CalculateMaxAttacker` | 实际 **:11** | ✗ 1 行漂移 |

### 3.2 15f（抽 26 条）：26/26 精确，0 错误

老季 16 条（`gObjMonster.cpp:1510`/`QuestInfo.cpp:789`/`ObjectManager.cpp:5786`/`Monster.cpp:912`/`BloodCastle.cpp:147`/`BloodCastle.h:205`/`BloodCastle.cpp:206`/`Kanturu.h:19`/`Kanturu.cpp:140`/`Raklion.h:16`/`Crywolf.h:21`/`Crywolf.cpp:239`/`SwampOfDarkness.cpp:22`/`Quests.cs:796`/`ArcaBattle.cpp:500`/`ArcaBattle.cpp:158`）+ 主侧 10 条（`QuestProgressTable.cs:91`/`QuestProtocol.cs:417/:466`/`MovementProtocol.cs:79/:93`/`GameServerConfig.cs:11`/`GameObjectProperties.cs:536/:648/:713`/`CQuestHandler.cs:13-14`/`CEventEntryLimitHandler.cs:38`/`CArcaBattleHandler.cs:14-15`/`DataServerHost.cs:150`/`QuestWindowsManager` 19 行）**全部一字不差**。
路径小瑕：S13 `HuntingRecord.cpp` 在 `DataServer/DataServer/` 下、`Ferea.*` 文件名与报告"FereaBoss*"不一致（文件实为 `Ferea.cpp/.h`）——均不影响存在性结论。

### 3.3 15g（抽 25 条）：25/25 精确

`ds_all_functions.c` 6 处（:17470/:17590/:17836/:45431/:45725/:25818）、S13 `CastleDBSet.cpp:308`、S95/S13 `CastleSiege.h` 枚举、S16 `CastleSiegeDef.h:22`、S95 `CastleSiege.cpp:995/1252/1319/1348/1546/1606/3234`、S12 `:995`（**与 S9.5 同行号，报告"同构同行号"属实**）、S13 `:921/1185`、S16 `:1711`、S13 `GuildManager.cpp:416-421`（**路径小瑕：在 `DataServer/` 下，报告未标子目录**）、S16 `MuDatabase.cpp:177`、S95 `BattleSoccerManager.cpp:237`、S16 `BattleSoccer.cpp:90`、ME `GuildServices.cs:162-186`/`CastleSiege.cs:581-586`/`GensServices.cs:14`/`GuildDto.cs:26`、主侧 `CSiege80Handlers.cs:508`/`CGuildE0Handler.cs:266`/`GameServerHost.cs:2410-2412`/`GuildProtocol.cs:352`/`FeatureCatalog.cs:23`/`CGensSubHandlers.cs:296`/`DataServerHost.cs:332`/`CSiege81Handler.cs:47`——全部一致。

### 3.4 15h（抽 30 条）：27 精确 / 3 小瑕

- **精确（27）**：S95 `PersonalStore.cpp:152/329/611/1602`、S13 `CustomStore.cpp:295`、S16 `PlayerPersonalStore.cpp:60`、S95 `protocol.cpp:8069`、S16 `PlayerTrade.cpp:290`/`PlayerInterface.cpp:41/82`、S95 `user.cpp:15072`/`protocol.cpp:1825/:2401`、S12 `protocol.cpp:1975`、S13 `ChatSystem.cpp:357`/`Trade.cpp:372`/`CSProtocol.cpp:188`、S12 `UserChatBlockMng.hpp:159`、S16 `PlayerCharacter.cpp:15088`、S95 `EventBag.cpp:95`、IGCN `ChatManager.cs:40`、S95(GameServer) `EDSProtocol.cpp:4160` 区（`[PMATCHING][GC][0xEF]` 日志）、S16 `PartyMatching.h:7`、主侧 `TradePartyProtocol.cs:55/66-68/120`、`GameObjectPartyTable.cs:78`、`EXDataServerHost.cs:302/340`、`FriendProtocol.cs:112`、`CBlockChatHandler.cs:38`、`CMultiPostListHandler.cs:76`、`ChatRoomRegistry.cs:318`、`DuplicateItemGuard.cs:14`、`GameObjectProperties.cs:320/379`、`CBattlePassHandler.cs:48`（8 列 SELECT 与"读侧"判定相符）、`SelfTest.cs:7646`（0xE7/0x1B"小地图"码表行——中文串，`grep MiniMap` 抓不到，属检索盲区而非引用错误）。
- **小瑕（3）**：①ME `ChatManager.cs` GetRoom 报告 E48 写 :52，**实际 :50**；②`DataServerHost.cs` 10s timer 报告 15h #26 写 :670，**实际 :677**（:670 是 `ItemDropLimitLoopAsync` 方法名；:660 是另一条 5s timer）；③`ItemDropLimitTable.cs` 报告写 `src/` 直下，**实际在 `src/Handlers/`**。
- **检索词陷阱（1）**：15h N-2 的 `AdPoint` 会命中 S16 `GetReadPointer()`（29 文件假阳性）——已按严格式重验为 0，结论不变。

---

## 四、须回改报告的建议清单（按优先级）

| 优先级 | 报告 | 条目 | 动作 |
|---|---|---|---|
| P1 | 15f §六 | **N-8 NixiesLake** | **删除或改写**：S13 有 `CNixiesLakeBoss.cpp/.h`+`CNixiesLakeBossZone.cpp/.h`、S16 有 `ai_nixies_lake.cpp` 等 21 文件 ⇒ 不是 S21 新增；同时把 §三 A15/G-17 的"单季 S13"升级为"S13+S16 双季" |
| P2 | 15f §六 | N-5 BattleCore | 台账"6 目录 0/0/0/0/0/0 文件级命中"改为"服务器类型位 S9.5/S12/S13/ME 已有（SERER_BATTLECORE/m_BattleCoreDB/IGC_BattleCore_GetRealName/BattleCore.dat/ServerType.BattleCore）；**角色+背包整体迁移独立服七季全无**" |
| P2 | 15h §七 | N-9 ItemDropLimit | 台账改为"七维限流+按周清零+主动广播为 S21 新增；**掉率限流本身 S16 已有**（`item_reduced_drop` 表 + `ItemMgr.cpp:1086-1100/3629`）" |
| P3 | 15e §六 | N4 Doppelganger | 删除"七季全无"字样（S95=69/S12=27/S16=24/OMU=15/ME=1），保留"并入 W4 不独立计"结论 |
| P3 | 15h §六 #5 | 个人商店主侧描述 | "只有 12 个属性偏移"→"14 个属性偏移 + `MapMoveEngine.cs:57-60` PShopOpen 传送门"（"0 协议"不变） |
| P3 | 15h §六 #23 | ME ItemBag 语料 | "21 文件 + EventItemBag 6 文件"→"`Data/ItemBags/` 38 文件；`Data/EventItemBag/` 不存在" |
| P4 | 15e/15h | 行号漂移 6 处 | ME `GameServices.cs:874`→:876（分支行不变）；ME `ChatManager.cs:52`→:50；`DataServerHost.cs:670`→:677；S16 `MonsterThreat.cpp:30`→:28；`MonsterAggro.cpp:12`→:11；S95 `protocol.cpp:8093-8105`→:8094-8095(:8110) |
| P4 | 15f/15g | 路径精确性 | S13 `HuntingRecord.cpp`/`GuildManager.cpp` 标 `DataServer/` 子目录；S13 "FereaBoss*"→`Ferea.cpp/.h`；`ItemDropLimitTable.cs` 标 `Handlers/` |

---

## 五、方法学沉淀（本轮新发现的 4 个检索陷阱）

1. **编译中间产物污染文件计数**：`grep -ril` 不限后缀会把 `.bsc/.pch/.map/.sbr`（Release 目录）当文本命中——首轮 MuAds 在 S9.5 数出 10 个"命中文件"全是 `IGC.bsc` 之流。**所有"七季全无"台账必须 `--include=*.cpp/*.h/*.cs` 且 `--exclude-dir=Release`**。
2. **子串假阳性**：`AdPoint` ⊂ `GetReadPointer`（boost asio 代码遍布 S16）。广告/银行类检索词要加 `\b` 边界或换更特异词（`MuWebAds`/`WatchVideo`）。
3. **中文码表行是 grep 盲区**：主侧 `SelfTest.cs:7646` 的 `(0xE7,0x1B,"小地图")` 证明 0xE7 有码名但无处理体；只 grep `MiniMap` 会漏掉这类"中文名登记"。
4. **同名不同目录**：S9.5 的 `EDSProtocol.cpp` 有 GameServer/ 与 DataServer/ 两棵，`[PMATCHING][0xEF]` 日志在前者（:4160）；`PartyMatching` 分派在后者（:491-506）。引用必须带全路径。

---

## 六、未完成项 / 后续建议

- 15f §三 A23（Hunting）的老季行号只验到文件存在级，未逐行读 `HuntingRecord.cpp` 处理体。
- 15g K3（0xB2 族 12 handler）与 15h 部分"（承）"行号未重读——两报告自己已标 `(承)`，结论不依赖具体行号。
- 真值侧（`shard_*.json`）行号恒为 `:1`，无法做行号核；其"码名符号在"的判定（G12/G13/N1 等）维持原报告的"置信中"标注。
- 15e L6 天气"ida_pseudo 0 命中"未重跑全伪码树（19496 函数），沿用 15e 台账。

**总判定：四份报告可合入最终结论，按 §四 P1/P2 三项修订后无已知反例。**

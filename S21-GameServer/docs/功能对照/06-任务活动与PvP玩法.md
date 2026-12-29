# D5a 任务系统 · 功能面对照

> 只读审计报告。口径：只看功能与结构（读什么数据 / 状态机怎么迁移 / 做什么校验 / 副作用 / 触发时机），
> 码号·任务编号·常量·变量名不同不作为「有差」的依据。
> 生成：本轮审计（S21 重写侧 + S21 原版真值 reverse-artifacts/ida_pseudo + 老季六份）。
> 本域覆盖 任务系统 / 新任务面板(QuestWindows)；不含攻城战与 PvP 玩法（混沌城堡/恶魔广场/ITL/迷宫/BattleCore/ArcaBattle）。

## 〇、一句话结论：任务面我们闭合到哪一层

**只闭合了「老任务链（0xA0/0xA2）」这一条 GS 本地状态机 + 「任务存档 GD 面」这一条 DS 持久化管道；
S21 新任务面板族（QuestWindows / MUQuest / QuestGuide / QuestWorld / QuestExp）我们全部只有 DS 侧的
读写 handler（存档搬运），GS 客户端协议面、状态机、目标推进事件、发奖副作用一概为零 ⇒ 面板能存不能玩。**

分层记分（本域）：
| 层 | 闭合情况 |
|---|---|
| 协议面（GS↔客户端） | 老 Quest 0xA0/0xA2/0xA3 ✅；新面板族 ❌ 0 个包 |
| 状态机 | 老 Quest 位图（2bit×200）✅；QuestWindows 窗口/分页/日限 ❌；MUQuest 章节-状态-目标-重复周期 ❌（仅透传字段） |
| DB 持久化 | DS 侧 8 个 GD 支口 ✅（0x0C读 / 0x0C写❌ / 0x10/00,30,40,41,80,81 / 0xF6 / 0xF7 / 0xFD/59,60）|
| 奖励发放 | 老 Quest Type 1/2/8/16/32/64 ✅；Type 4/5/128 ❌；Type1 扣物品 ❌ |
| 目标推进 | ❌ 完全没有（无击杀/拾取/等级/到图事件钩子）|

计数：**【缺口】12 条** · **【S21 新增（老季六份全无）】3 条** · **【老季独有】3 条** ·
**半成品：仅骨架 4 处 / 仅 SQL 登记 3 处 / 仅台架断言 0 处（断言均挂在已接线实现上）**。

---

## 一、本域功能清单（主侧 S21 重写）

主侧文件全量（路径已核实）：

GS（`S21-GameServer/src/`）：`QuestProtocol.cs`(804) · `QuestTable.cs`(147) · `QuestObjectiveTable.cs`(183) ·
`QuestRewardTable.cs`(172) · `QuestProgressTable.cs`(119) · `QuestWindowsManager.cs`(19) ·
`EventRewardProtocol.cs`(142, 仅任务奖励部分) · 接线点 `GameServerHost.cs:996-1521` ·
状态宿主 `GameObject.cs:512-517` · 会话持有 `ClientListener.cs:521-523` · 属性镜像名
`GameObjectProperties.cs:414-416, 789, 355-356` · 表数据 `Data/Quest/{Quest.xml,QuestObjective.txt,QuestReward.xml}` ·
`GameServerConfig.cs:56,293`（QuestWindowsPath，文件实际不存在于 Data/Custom）。

DS（`S21-DataServer/src/`）：`Handlers/CQuestHandler.cs`(80) · `Handlers/CQuestSaveHandlers.cs`(217，含
`CQuestInfoSaveHandler` 0x10/41 + `CQuestGuideSaveHandler` 0x10/81) · `Handlers/CQuestWorldHandlers.cs`(236，含
0x10/00 读 + 0x10/30 写 + BlobCodec) · `Handlers/CQuestGuideHandler.cs`(84，0x10/80) ·
`Handlers/CQuestExpHandler.cs`(201，0xF7 读) · `Handlers/CMUQuestHandler.cs`(88，0x10/40) ·
`Handlers/CQuestWindowsHandler.cs`(279，0xFD/59 读 + 0xFD/60 写) ·
`Handlers/CMiscGapHandlers.cs:235-330`（`CQuestExpUserInfoSaveHandler` 0xF6 → `WZ_QuestExpUserInfoSave`）·
`Handlers/CBTierMiscHandlers.cs:71-120`（`CThirdQuestHandler` 0x0F/06 读）·
`Handlers/SqlTemplateHandler.cs:275`（ThirdQuest 写 0x0F/05）·
`Handlers/CQuestWorldHandlers.cs` 内 0x10/57（`CAnniversaryQuestSaveHandler` 在
`Handlers/CAnniversarySaveHandlers.cs:121-218`（0x10/57 活动任务保存，任务列复用）·
`QuestWindowsStore.cs`(17) · `Repositories/QuestWindowsRepository.cs`(9-25) ·
`FeatureRepositoryRegistry.cs:16,24` · `FeatureCatalog.cs:40,55,58,59,30` · 注册表 `DataServerHost.cs:139-145,205,215,218-221,356,425,440`。

| # | 功能 | 主侧实现位置 file:line | 完成度 | S21 原版真值证据 | 备注 |
|---|---|---|---|---|---|
| F1 | 老任务链·任务状态位图（2bit×200，值 0..3） | `GS/src/QuestProtocol.cs:60-101`(常量/回帧长) `:113-160`(Get/Set) · `GS/src/GameObject.cs:512-517` | 完整 | GS `ida_pseudo/GameServer_pseudo/shard_012.json#0x140280270`(码名映射器) · 0xA0=`sub_1404227B0` / 0xA2=`sub_140422860`，分发器 `sub_1404162C0` case 160/162（`QuestProtocol.cs:9-20` 类注释逐条登记） | 位图基址 obj+1816..1865、`SendQuestInfo`@1866 一次性闸门 |
| F2 | 任务定义表装载（92B/条，等级/重置/职业门） | `GS/src/QuestTable.cs:5-30`(布局) · 装载接线 `GameServerHost.cs:411` | 完整 | 原版装载器 `sub_140421950`(2390B)，表 `unk_144340C78`，计数 `0x14434C028`；数据源 `Path.dat[PathInfo]Quest`（编排器 `sub_14043EE40`） | 代别陷阱：S20 15 职业列=88B / S21 16 列=92B，静默错位 |
| F3 | 任务需求(目标)表 + 判定 | `GS/src/QuestObjectiveTable.cs:3-22`(31列↔124B) · 判定 `QuestProtocol.cs:360-458` `CheckQuestRequirement`/`MatchesRow` · 装载 `GameServerHost.cs:412` | 完整（Type1/2/4 判定齐；`*` 三列不消费） | 原版装载器 `sub_140429830`(863B)，表 `unk_14434C038`；读侧 `sub_140429B90`(316B) | 需求状态门 `v7[12]=RequireIndex`/`v7[13]=RequireState` 直接比位图 |
| F4 | 任务奖励表 + 奖励施加 | `GS/src/QuestRewardTable.cs:5-25`(116B/29dword) · `QuestProtocol.cs:658-785` `ApplyQuestReward`/`PromoteClass` · 装载 `GameServerHost.cs:413-416` | 部分 | 原版装载器 `sub_14042AA60`(3871B)；施加器 `sub_14042B990`(2556B)；`Path.dat[PathInfo]QuestReward` | Type 1/2/8/16/32/64 ✅；**Type 4/5/128 ❌**（随机族 + 物品支 + obj+5504/5505） |
| F5 | 任务进度表（8B/条，Number 索引，容量 3） | `GS/src/QuestProgressTable.cs:26-40` · 初始化 `QuestProtocol.cs:460-484` · 清空 `:594-617` · 读 `:406-420` | 完整（结构层） | 原版 `sess+1904` 指针 + `sess+1900`(`QuestKillCountIndex`)；消费者 `sub_140429CD0`(263B) / `sub_140429DE0`(361B) / `sub_140429B90` | 属性名旁证 `GameObjectProperties.cs:355-356` `LoadQuestKillCount`@1896 / `QuestKillCountIndex`@1900 |
| F6 | 前置消耗（Type1 扣物品 / Type2 扣钱） | `QuestProtocol.cs:493-569` `ConsumeQuestRequirement`/`TryConsumeMoney`（`:549-558` 分派） | 部分 | `sub_140429DE0` 的 Type2 支（扣钱 + 22B 金币帧 `sub_14048E280`）；Type1 支 = `sub_140393C30`(494B) + 清槽 `sub_140391CB0` | **Type 1 扣物品未做**（文件注释 ③ 已登记） |
| F7 | 0xA3 任务通知帧（点数/晋升） | `QuestProtocol.cs:618-656` `BuildQuestNotifyFrame`/`Label74NotifyArg` | 仅骨架 | `QuestProtocol.cs:624` 自标「**占位，未实装**」 | 12B 长度与 LABEL_74 半字节映射已钉住，构造器不产出有效载荷 |
| F8 | 新任务面板 QuestWindows（3 窗口×5 计数 + 日限） | DS `Handlers/CQuestWindowsHandler.cs:32-145`(读 80B) `:174-279`(写 25列 UPSERT) · GS `QuestWindowsManager.cs:8-19` | 部分（DS 完整 / GS 仅骨架） | DS 真值：`reverse-artifacts/analysis_outputs/ds_headmap_full.json` head `0xfd` sub `0x59`/`0x60` cls `['CQuest','CQuestWindows']` SQL `SELECT * FROM QuestWindows WHERE CharacterIndex=%I64d`；GS 模块 `shard_016.json#0x14042c7f0`(83,600B)、`0x14042f400`、`0x14042ffa0`、`0x140430a60`、`shard_015.json#0x140395e60`、Lua 绑定 `shard_005.json#0x1400f6920/6e70/73c0/7910`；属性 `QuestWindowsLoadDB`@5733（`GameObjectProperties.cs:789`） | GS 只有 `Load()` 打日志，无解析、无协议、无状态机 |
| F9 | MUQuest（章节/任务/状态/目标/重复周期 批量存档） | DS `Handlers/CMUQuestHandler.cs:15-88`(0x10/40 读) + `CQuestSaveHandlers.cs:19-119`(0x10/41 写) | 部分（仅存档透传） | `ds_headmap_full.json` head `0x10` sub `0x40` cls `['CMUQuest','CQuest']` SQL `SELECT * FROM MuQuestInfo WHERE CharacterIndex=%I64d`；`ds_execute78_sql.tsv` `0x10/0x41` 三条 SQL（SELECT/INSERT/UPDATE MuQuestInfo）；GS 模块 `shard_012.json#0x1402abeb0`(73,160B)、`0x1402af920`、`0x1402b0350`…`0x1402b2250`；客户端包名 `shard_012.json#0x140280270` 内 `CGMuQuestReqQuestListRecv`/`ReqAcceptQuest`/`ReqCompleteMission`/`ReqGiveUpQuest`/`ReqTeleportToNpc`/`ReqTeleportToMapQuest`/`AutomaticMovementCompleted`；属性 `DBMuQuestLoad`@2368（`GameObjectProperties.cs:416`） | 五字段在 DS 帧里只是搬运，GS 无生产/消费者 |
| F10 | QuestGuide（单任务引导：QuestIndex/State/ObjetiveCount） | DS `Handlers/CQuestGuideHandler.cs:14-84`(0x10/80 读 48B) + `CQuestSaveHandlers.cs:131-217`(0x10/81 写) | 部分（仅存档透传） | `ds_headmap_full.json` `0x10/0x80` cls `['CQuest','CQuestGuide']` SQL `SELECT * FROM QuestGuide WHERE CharacterIndex=%I64d`；`ds_execute78_sql.tsv` `0x10/0x81` INSERT/UPDATE QuestGuide（含原版拼写错误列 `QuestObjetiveCount`）；GS 模块 `shard_016.json#0x140424310`/`0x140424770`/`0x140424840`/`0x140424930`/`0x140424a60`/`0x140424c30`/`0x140424e70`；包名 `shard_012.json#0x140280270` 内 `CGQuestReqGetRewardRecv`/`CGQuestReqReward*`/`GCQuestGuideReqCompleteMissionRecv`/`GCQuestGuideAutomaticMovement*`/`GCQuestGuideReqQuestListRecv`/`ReqGiveUpQuestRecv`；属性 `DBQuestGuideLoad`@2352 | 「引导箭头/自动移动/传送 NPC」这些副作用在 GS 侧为零 |
| F11 | QuestExp（任务经验/问答进度，16B+40B×N） | DS `Handlers/CQuestExpHandler.cs:27-201`(0xF7 读→0xF6 响应) + `Handlers/CMiscGapHandlers.cs:240-330`(0xF6 写→存储过程) | 部分（仅 DS） | `ds_headmap_full.json` head `0xf7` cls `['CQuest']` SQL `SELECT * FROM T_QUEST_EXP_INFO WHERE CHAR_NAME='%s'`；head `0xf6` SQL `EXEC WZ_QuestExpUserInfoSave '%s',%d,%d,%d,%d,%d,?,?,?`；GS 侧 `shard_017.json#0x14044fb10`(148,851B，含 `questexperi*` 字面) + 包名 `aGcquestguidere_*`/`QuestExpRecv`（`shard_012.json#0x1402b0100`）；Lua 绑定 `shard_012.json#0x140064b40`(`m_QuestItem`)、`0x1400760f0`(`Quest`) | 列 `EPISODE/QUEST_SWITCH/PROG_STATE/ASK_INDEX/ASK_VALUE/ASK_STATE/StartDateConvert/EndDateConvert` ⇒ 有「时效窗口」概念，GS 无校验 |
| F12 | QuestWorld（世界/公共任务，400B blob 全量读写） | DS `Handlers/CQuestWorldHandlers.cs:23-112`(0x10/00) `:123-199`(0x10/30) `:208-236`(BlobCodec) | 部分（黑盒 blob 搬运） | `ds_execute78_sql.tsv` `0x10/0x00` `SELECT QuestWorldList FROM QuestWorld WHERE Name='%s'`；`0x10/0x30` SELECT/INSERT/UPDATE QuestWorld；GS 侧包名 `shard_012.json#0x140280270` 内 **8 个** `CGQuestWorld{Accept,Buy,Cancel,Delete,Dialog,Finish,List,Npc}Recv`；GS `shard_016.json#0x140430f00/0x140431200/0x140431230`、`shard_027.json#0x1405138f0/0x140513900/0x140513910`；属性 `QuestWorldMonsterClass`@2336（`GameObjectProperties.cs:414`） | 400B 从不解码 ⇒ 世界任务的接受/买卖/交付/时限语义全丢 |
| F13 | QuestKillCount（击杀计数存档，5 组 MonsterClass/KillCount） | DS `Handlers/CQuestHandler.cs:11-80`（**只有读**） | 仅骨架→偏缺（写侧缺失，见 G1） | `ds_headmap_full.json` head `0x0c` cls `['CQuest']` SQL `SELECT * FROM QuestKillCount WHERE CharacterIndex=%I64d`；`ds_execute78_sql.tsv` head `0x0c` **三条** SQL：`SELECT Name FROM QuestKillCount…` / `INSERT INTO QuestKillCount (Name,QuestIndex,MonsterClass1,KillCount1,…)` / `UPDATE QuestKillCount SET QuestIndex=%d,MonsterClass1=%d,KillCount1=%d,…`；分发器伪码 `ds_decomp.json#sub_1400296E0` `case 0xC:`：`n48 = *(v3+6)`；`n48==0` → `sub_140062400`(读)，`n48==48` → 经 `sub_140061E40` 走 UPSERT | 我们的 handler `Head=0x0C, SubHead=null` ⇒ **写请求 0x0C/0x30 被误当读处理** |
| F14 | ThirdQuest（三转任务完成标记列） | DS `Handlers/CBTierMiscHandlers.cs:74-120`(0x0F/06 读) + `Handlers/SqlTemplateHandler.cs:275` + 注册 `DataServerHost.cs:425`(0x0F/05 写) | 完整（GD 面） | `ds_execute78_sql.tsv` `0x0f/0x05` `UPDATE Character SET ThirdQuest=%d WHERE Name='%s'` | GS 侧无「三转任务」玩法判定（属 D4 转职域） |
| F15 | 活动任务存档（AnniversaryEvent 复用 QuestIndex/QuestState 列） | DS `Handlers/CAnniversarySaveHandlers.cs:121`（类）`:134-135`（Head 0x10/Sub 0x57）`:115-117,172`（三支 SQL） | 部分 | `ds_execute78_sql.tsv` `0x10/0x57` SELECT/INSERT/UPDATE `AnniversaryEvent (Account,QuestIndex,QuestState,QuestObjectiveCount,StartTime,EndTime,…)`；同文件 `:8,:30-31,:65`（0x10/56 `AnniversaryEventReward`，奖励表非任务表） | 属 D7 奖励域交界，本域只登记「任务列复用」结构事实 |
| F16 | 登录期任务状态批量恢复 | 属性名 `DBQuestGuideLoad`/`DBMuQuestLoad`@2352/2368、`QuestWindowsLoadDB`@5733、`QuestWorldMonsterClass`@2336（`GS/src/GameObjectProperties.cs:414-416,789`） | 仅登记无实现 | 这些属性来自原版属性表 `0x1401299c0`（同一 getter 表）⇒ 原版确有「按登录位图决定是否发 GD 请求」的门 | 我们只镜像了偏移与名字，没有任何 `Load → GD 请求 → 回填` 的代码路径 |
| F17 | 每日重置（QuestDaily_* 窗口清零） | DS `Repositories/QuestWindowsRepository.cs:19-25` `UpdateDailyReset` 模板 | 仅 SQL 登记无调用 | 原版有动态列清零语义（列名按索引拼出）；`ds_headmap_full.json`/`ds_execute78_sql.tsv` 未直接命中该 UPDATE（待证，见 §七） | `grep -rn "UpdateDailyReset"` 仅命中定义文件与注释 ⇒ **无调度器调用** |
| F18 | QuestWindowsStore（内存兜底） | DS `QuestWindowsStore.cs:7-17` | 仅骨架（无人持有） | 文件自述 "Real S21 persists to QuestWindows table … This stub logs and keeps in-memory" | `grep -rn QuestWindowsStore` 除自身与仓储注释外 0 命中 ⇒ 死代码 |
| F19 | EventRewardProtocol 的任务奖励部分 | `GS/src/EventRewardProtocol.cs:14-21`（handler 表） | — | 该类的 4 个 CG 码为 `0x95/0x97/0x9D/0x4F`（`:16-20`），语义串钉死为 GoldenArcher / Lotto / GremoryCase（`:11-12`），**无一个任务码** | 边界裁定：任务奖励在 F4（`QuestReward.xml` + `sub_14042B990`），本文件属 D7 事件奖励域。注意 `:34-38` 自述该族本身也只到帧层（`obj+5360` 无模型） |
| F20 | 任务重置（GM 命令族 + 分档开关） | ❌ 无（`grep -rni "ResetQuest" S21-GameServer/` → 0 命中；`CommandResetProtocol.cs` 只做洗点，见其 `:5-8`） | 完全没有 | 原版 `ida_pseudo/GameServer_pseudo/shard_017.json#0x14044b120`（`GameServerInfo - Command.dat` 装载器）逐键读取 `CommandResetQuest_AL0..AL3`、`CommandMasterResetQuest_AL0..3`、`CommandEnhanceResetQuest_AL0..3` ⇒ 普通/大师/强化三族重置各按 4 档(alas)配置开关 | 老季对照：S9.5/S12 `QuestInfo.cpp::CQuestInfo::ReSetQuestState`、S13 `Quest.cpp::CheckQuestListState`。⇒ 见 G11 |
| F21 | 任务 NPC 寄存/仓库（QuestNpcKeeper / QuestNpcWare） | ❌ 无（`grep -rni "NpcKeeper\|NpcWare" S21-GameServer/src/` 0 命中） | 完全没有 | `ida_pseudo/GameServer_pseudo/shard_012.json#0x140280270` 内包名 `aCgquestnpckeep`(→`QuestNpcKeeperRecv`)、`aCgquestnpcware`(→`QuestNpcWarewolfRecv`)；`shard_012.json#0x140064b40` 的 Lua 字段名 `m_QuestItem` ⇒ 原版把「任务物品」做成 Lua 可绑定 + NPC 可寄存的独立面 | 老季近似：S9.5/S12 `Quests.h:43-51 QUESTITEM_DATA` + `PMSG_REQ_QUESTITEMUSE`（任务物品使用，见 O1）。⇒ 见 G12 |

FeatureCatalog 状态核对（`S21-DataServer/src/FeatureCatalog.cs`）：
- `CQuestWindows` 5 GD · P0 · `sql-ready` · 备注空 → **状态偏低**：读写两支 2026-09-12 已实装且做过对运行中原版实测（`CQuestWindowsHandler.cs:9-11,168-172`），应为 `implemented`；备注宜补「GS 面缺失」。
- `CMUQuest` 3 GD · P1 · `sql-ready` → 与实际相符（只有 GD 面）。
- `CQuest` 3 GD · P1 · `sql-ready` → 相符，但**掩盖了 0x0C 写侧缺失**（GD 三支只落地 1 支）。
- `CQuestGuide` 3 GD · P1 · `sql-ready` → 相符（读写都有）。
- `CQuestExp` 未列入 66 条清单（`grep CQuestExp FeatureCatalog.cs` 0 命中），但 handler 已实装 → **清单缺条**。
- `C20thAnniversary` 条目把 `Handlers/CQuestWorldHandlers.cs` 当自己的 handler 文件（`:30`）→ 同文件混放两套功能，台账易混淆。

---

## 二、七侧覆盖矩阵

●=有同等功能 ◐=有但形态不同 ○=确认没有 ?=未找到证据

| 功能 | S9.5 | S12 | S13 | S16 | IGCNChat | OpenMU | 我们的S21重写 |
|---|---|---|---|---|---|---|---|
| F1 老任务链·2bit×200 位图状态机 | ● | ● | ◐ 列表态 | ○ | ○ | ◐ 实体态 | ● |
| F2 任务定义表（等级/重置/职业门） | ● | ● | ● | ● | ○ | ● | ● |
| F3 任务目标(需求)表 + 判定 | ◐ 内嵌条件列 | ◐ 同 | ● 独立类 | ● 分表 | ○ | ● 独立实体 | ● |
| F4 任务奖励表 + 施加 | ◐ 发奖内置 | ◐ `GCSendQuestPrize` | ● 独立类 | ● 分表 | ○ | ● 奖励类型 | ◐ Type4/5/128 缺 |
| F5 任务进度表（8B，Number 索引） | ○ | ○ | ◐ KillCount 数组 | ● objective 字段 | ○ | ● 击杀需求状态实体 | ● |
| F6 前置消耗（扣物品/扣钱） | ● | ● | ● | ● | ○ | ● | ◐ 扣物品缺 |
| F7 任务通知帧（点数/晋升） | ◐ | ◐ | ● `GCQuestResultSend` | ● | ○ | ● | ? 仅占位 |
| F8 QuestWindows 新任务面板（窗口/日限/计数） | ○ | ○ | ◐ 任务列表分页 | ○ | ○ | ◐ Group 概念 | ◐ 仅 DS 面 |
| F9 MUQuest | ○ | ○ | ○ | ● | ○ | ○ | ◐ 仅 DS 面 |
| F10 QuestGuide 引导任务 | ○ | ○ | ○ | ● | ○ | ○ | ◐ 仅 DS 面 |
| F11 QuestExp 任务经验/问答 | ● | ● | ○ | ○ | ○ | ○ | ◐ 仅 DS 面 |
| F12 QuestWorld 世界任务 | ? | ? | ● | ○ | ○ | ○ | ◐ 仅 DS 黑盒 blob |
| F13 QuestKillCount 存档 | ○ | ○ | ● | ◐ DB 直存 | ○ | ● | ◐ 读有写无 |
| F14 ThirdQuest 三转任务标记 | ? | ? | ? | ◐ 转职链 | ○ | ○ | ● |
| F15 活动任务（QuestIndex 列复用） | ○ | ○ | ○ | ○ | ○ | ○ | ● |
| F16 登录批量恢复任务状态 | ● | ● | ● | ● | ○ | ● | ○ 仅属性名镜像 |
| F17 每日重置窗口 | ◐ `m_DailyQuest` 日常任务 | ◐ 同 | ○ | ○ | ○ | ○ | ? 仅 SQL 模板 |
| F18 NPC 对话框任务链（接受/回答/完成/删除/任务物品） | ● | ● | ○ | ○ | ○ | ○ | ○（S21 亦无） |
| F19 任务 NPC 寄存/仓库（QuestNpcWare/Keeper） | ? | ? | ? | ? | ○ | ○ | ○ |
| F20 任务重置（GM 命令族，普通/大师/强化 × 4 档） | ● | ● | ◐ 逐任务移除 | ◐ 章节放弃 | ○ | ◐ QuestCancelAction | ○ |
| F21 任务 NPC 寄存/仓库 + 任务物品使用 | ◐ 仅任务物品使用 | ◐ 同 | ? | ? | ○ | ◐ QuestItemRequirement | ○ |

### 矩阵证据（逐条 file:line）

**F1/F2/F3/F4/F6/F7/F18 — S9.5**
- `E:\IGCN S21\IGCN-S9.5-完整版\zSources\GameServer\QuestInfo.h:17-27` — `MAX_QUEST_INFO 200`、`QUEST_STATE_SIZE 50` ⇒ 与 S21 `2bit×200=50B` 完全同构。
- 同文件 `:37-63` — `QUEST_SUB_INFO`（`QuestType/NeedType/NeedSubType/ItemLevel/NeedNumber/NeedTargetMinLevel/NeedTargetMaxLevel/NeedDropRate/RewardType/RewardSubType/RewardCount/LinkConditionIndex`）⇒ 目标+奖励+掉落率三合一内嵌表（对应 S21 拆成 92/124/116B 三表）。
- `zSources\GameServer\QuestInfo.cpp` — `CQuestInfo::{LoadQuestInfo@63, GetQuestState@207, SetQuestState@242, ReSetQuestState, GetQuestInfo@311, GetSubquestInfo@326, CompareCondition, QuestRunConditionCheck, QuestClearConditionCheck, QuestAccept, QuestClear, AddMonsterKillCount, IsQuest}`。
- `zSources\GameServer\Quests.h:5-244` — `MAX_QUEST_INDEX 21` + `REQUEST_DATA/DAILYQUEST_DATA/QUESTITEM_DATA/QUEST_INTERNAL_DATA`；`CQuests::{CGReqAnswer, CGReqDialog(PMSG_REQ_QUESTANSWER), CGReqQuestFinish, CGReqQuestDelete, CGReqQuestInterfaceUse, CGReqQuestSpecificInfo, LoadData, AddQuest, CheckRequirements, GiveReward, DeleteItem, CreateItem, CreateRandomItem, FindDailyQuest, GetRequiredCount, GCAnsQuestSpecificInfo}`；`m_Quests[21][255]`/`m_DailyQuest[30]`/`m_QuestItems[30]`；`PMSG_QUEST_DETAIL // C1:F6:0C (NPC) || C1:F6:1B (T MENU)`（`:175`）。
- 结论：S9.5 同时有「对话框任务链(CQuests)」+「位图任务档案(CQuestInfo)」两套，与 S21 的 F1 老任务链一一对应；F18 是老季独有。

**F1/F6/F16 — S12**
- `E:\IGCN S21\Sources S12\GameServer\GameServer\protocol.cpp:16138` — `memcpy(pMsg.State, lpObj->m_PlayerData->m_Quest, sizeof(pMsg.State))` ⇒ 任务位图整段下发（= S21 0xA0 的 50B 拷贝）。
- 同文件 `:16176` `pMsg.State = g_QuestInfo.GetQuestStateBYTE(lpObj, QuestIndex)`；`:16194` `void GameProtocol::CGSetQuestState(PMSG_SETQUEST* lpMsg, int aIndex)`；`:148` `ProtocolCore` 路由 `:901` `this->CGSetQuestState(...)`。
- 同文件 `:16220` `GameProtocol::GCSendQuestPrize` ⇒ 任务奖励发放；`:3369` `CGLevelUpPointAdd` 被任务奖励复用（= S21 0xA3 通知族）。
- `GameServer\GameServer\DSProtocol.cpp:1917` — `memcpy(pCSave.dbQuest, lpObj->m_PlayerData->m_Quest, sizeof(pCSave.dbQuest))` ⇒ 任务状态随角色存档走 GD（S21 改为 DS 独立表 + 老位图混合，属"按职责配对"的形态差）。
- `GameServer\GameServer\Quests.cpp:32-128` — `CQuests::LoadData` 文本表逐字段（`btDIALOG/btANSFIRST/…/wNPCID/btDIALOGCLASS/btRESETID`）⇒ F2 的门字段含 RESET（与 S21 `RequireMin/MaxReset` 等价）。
- `GameServer\GameServer\protocol.cpp:14584` — `if (g_QuestInfo.GetQuestState(&gObj[aIndex], 2) != 2)` ⇒ 位图状态当其它系统的前置门（跨系统任务门）。
- `_三季逐函数对比\build\verdicts.json` 键 `DataServer/DataServer/DSprotocol.cpp::CDataServerProtocol::GDReqQuestExpInfoLoad` / `GDReqQuestExpInfoSave@5217` / `DSprotocol.h::_QUESTEXP_INFO`；`GameServer/GameServer/QuestInfo.cpp::CQuestInfo::*`。

**F1..F5/F12/F13 — S13（MuEmu）**
- `E:\IGCN S21\emulador-muemu-s13\source-files\GameServer\GameServer\Quest.h:121`（`QUEST_INFO`）与 `QuestKillCountIndex`；`Quest.cpp` — `CQuest::{Load@27, GetInfoByIndex@93, GetQuestList@126, CheckQuestRequisite@138, CheckQuestListState@168, CGQuestStateRecv@239, GCQuestInfoSend@352, GCQuestResultSend, GCQuestRewardSend@409, AddQuestList}`。
- `QuestObjective.h:12`(`eQuestObjectiveType`)、`:29`(`KillCount`)、`:51-76`（`CheckQuestObjectiveItemCount`、`AddQuestObjectiveKillCount`、`InitQuestObjectiveKillCount`、`RemoveQuestObjective`、`MonsterKill`、`MonsterKillParty`、`m_QuestObjectiveInfo[MAX_QUEST_OBJECTIVE]`、`extern CQuestObjective gQuestObjective`）。
- **推进度抓手**：`GameServer\GameServer\ObjectManager.cpp:5786` `gQuestObjective.MonsterKill(lpTarget)`；`Monster.cpp:153` `gQuestObjective.MonsterItemDrop(lpObj)`；`ForThTree.cpp:102` 与 `Quest.cpp:266/276/286/296` `InitQuestObjectiveKillCount`。
- `QuestReward.h:26-35` — `QUEST_REWARD_INFO.{Type,Index,Value,RequireIndex,RequireState}` ⇒ 与 S21 116B 表 `[0]Type [2]Index [4]Value [11]RequireIndex [12]RequireState` **逐项同名同序**，是 S21 F4 的直接前身。
- `ServerInfo.cpp:469` `CServerInfo::ReadQuestInfo` ⇒ 表装载走 ini/XML 配置。
- 世界任务：`GameServer\GameServer\QuestWorld.cpp` — `CQuestWorld::{CQuestWorld@15, GDQuestWorldRecv@25, GDQuestWorldSaveRecv@47}`；`QuestWorldObjective.cpp`、`QuestWorldReward.cpp`、`NewQuestWorld.{h,cpp}`（GS 与 DS 各一份：`DataServer\DataServer\QuestWorld.cpp`、`NewQuestWorld.cpp::GDNewQuestWorldRecv`、`Quest.cpp::CQuest::GDQuestKillCountRecv`）。⇒ **S21 的 0x10/00、0x10/30（QuestWorld）与 0x0C（QuestKillCount）在 S13 已有同名 GD 对面**。

**F2/F4/F5/F9/F10/F16 — S16 Legend**
- `E:\IGCN S21\参考-S16-Legend\Game\QuestDef.h:11-70` — `quest_evolution_string[4]`{None,Accept,Clear,Reset}、`QUEST_EVOLUTION_STATE_{NONE,ACCEPTED,COMPLETE,CLEAR,NO_EXIST}`、`QuestGuidedState{NONE,ACTIVE,COMPLETE,REWARDED,CANCELED}`、`QuestGuidedObjectiveType{NONE,ITEM,MONSTER_KILL,LEVEL,QUEST,REACH_ZONE}`、`QuestMUObjectiveType{ITEM,MONSTER_KILL,LEVEL,LOCATION,FIND_NPC,MONSTER_KILL_MAP,CHAOS_CASTLE_CLEAR/PLAYER_KILL,BLOOD_CASTLE_CLEAR/GATE_DESTROY,DEVIL_SQUARE_CLEAR/POINTS,CHAOS_CASTLE_MONSTER_KILL}`、`QUEST_MU_STATE_{NONE,ACTIVE,COMPLETED,CANCELLED}`、`QUEST_MU_START_TYPE_{LEVEL,NPC}`。
- `Game\QuestPacket.h:13-130` — `QUEST_GUIDED_{OBJECTIVE_SEND,COMPLETE_RESULT,GIVE_UP,GIVE_UP_CHAPTER,WARP,REACH_TARGET,WALK}`、`QUEST_EVOLUTION_{MONSTER_KILL,SET_STATE,SET_STATE_RESULT}` + `HEADCODE_QUEST_SUPPORT/SUBCODE_QUEST_GUIDED_*` ⇒ 完整的引导任务/进化任务协议面。
- 推进度钩子：`Game\Monster.cpp:912-926` — `pParty->QuestMUObjectiveUpdate(QUEST_MU_OBJECTIVE_MONSTER_KILL/_MAP, this)`、`pParty->QuestGuidedMonsterKill(this)`、`GetMaxAttacker()->QuestEvolutionMonsterKill(this)`。
- 目标类型分派与状态机：`Game\PlayerQuestMU.cpp:52-461`（`GetQuestMU`/`AddQuestMU(id,state,objective)`/`SetQuestMUState`/`RemoveQuestMU`/`SendQuestMU`/`QuestMUObjectiveUpdate`/`…Item`/`…MonsterKill`/`…Level`/`…Location`/`…FindNPC`/`…MonsterKillMap`）；`Game\PlayerQuestGuided.cpp:1-466`（`QuestGuidedSend/SetStarting/MonsterKill/ReachLevel/QuestComplete/ItemGet/Complete/GiveUp/GiveUpChapter/Warp/ReachZone`）；`Game\PlayerQuestEvolution.cpp:31-847`。
- 表装载：`Game\QuestMgr.cpp:36/84/148/190/236`（`LoadQuestEvolution`/`…Data`/`…Condition`/`…ItemReward`/`LoadQuestGuided`，数据源 `Release\EventData\GuideQuest.txt`，`MUQuest.txt` 的读取在 `:336` **已被注释掉**）。
- 持久化（GS 直连 DB，非 GD）：`Game\Player.h:1044` `LoadDBQuestGuided(PreparedQueryResult)`、`:1094` `SaveDBQuestGuided(SQLTransaction&)`、`:1500` `QuestEvolutionUpdateState`；`Game\PlayerDB.cpp:54`（登录查询 `PLAYER_LOGIN_QUERY_LOAD_GUIDED_QUEST`）、`:1203`、`:2359`；`Game\PlayerSocket.cpp:398` `QuestEvolutionUpdate()`；装载调用点 `Game\Main.cpp:332-337` / `Game\ChatHandler.cpp:4649-4654`。
- `grep -rn -i -E "QuestWindow|QuestCnt_|QuestDaily|QuestStart_|QuestNum_"` 在 S16 的 `Game/Common/Server_Link` **0 命中** ⇒ S16 无 QuestWindows 窗口/日限结构。

**F1/F3/F4/F5 — OpenMU**
- `E:\IGCN S21\参考-OpenMU\src\DataModel\Configuration\Quests\{QuestDefinition.cs, QuestItemRequirement.cs, QuestMonsterKillRequirement.cs, QuestReward.cs, QuestRewardType.cs}`（配置面）
- `DataModel\Entities\{CharacterQuestState.cs:13-42`（`Group`/`ClientActionPerformed`/`LastFinishedQuest`/`ActiveQuest`/`RequirementStates`）, `QuestMonsterKillRequirementState.cs`}（持久化实体）
- `GameLogic\PlayerActions\Quests\{QuestStartAction.cs:13-42`（`StartQuestAsync(player, group, number)`，`QuestStates.FirstOrDefault(q=>q.Group==group)`→无则 `CreateNew<CharacterQuestState>()`）, `QuestSelectAction.cs`, `QuestCompletionAction.cs`, `QuestCancelAction.cs`, `QuestClientAction.cs`, `PlayerQuestExtensions.cs`, `QuestExtensions.cs`}` + `GameLogic\PlayerActions\EnterQuestMapAction.cs`
- `GameLogic\PlugIns\QuestMonsterKillCountPlugIn.cs:18-74` — `IAttackableGotKilledPlugIn.AttackableGotKilledAsync`：遍历 `questState.ActiveQuest.RequiredMonsterKills`，`requirementState.KillCount++` 并在 `MinimumNumber >= KillCount` 时下发进度 ⇒ **OpenMU 的推进度 = 击杀事件插件**，与 S13/S16 同职责、不同形态。
- `参考-OpenMU\_函数对照表\` 无 quest 专属文档（目录检索 0 命中）。

**IGCN ChatServer** — 与任务系统无关：`E:\IGCN S21\参考-IGCN-ChatServer\` 全库仅 `ChatServer\ExDBProtocol.cs`、`Form_Main.cs` 命中 "quest" 子串（实为 `request` 类词干），无任务功能。一句确认，不进矩阵。

**S21 原版真值汇总（判「有没有」的落点）**
- DS 功能类登记表命中：`reverse-artifacts/analysis_outputs/ds_headmap_full.json` → `0x0c`(CQuest)、`0x10/0x40`(CMUQuest,CQuest)、`0x10/0x80`(CQuest,CQuestGuide)、`0xf6`(CQuest)、`0xf7`(CQuest)、`0xfd/0x59`(CQuest,CQuestWindows)、`0xfd/0x60`(CQuest,CQuestWindows)。
- DS 常量 SQL：`ds_execute78_sql.tsv` → `0x0c`（3 条，含 INSERT/UPDATE QuestKillCount）、`0x0f/0x05`(ThirdQuest)、`0x10/0x00`+`0x10/0x30`(QuestWorld)、`0x10/0x41`(MuQuestInfo)、`0x10/0x57`(AnniversaryEvent)、`0x10/0x81`(QuestGuide)。
- DS 分发器：`ds_decomp.json#0x1400296e0`（`sub_1400296E0`，136 路）`case 0xC:` 的 `n48==0 → sub_140062400`（读）/ `n48==48 → sub_140061E40` UPSERT（写）；读侧独立 helper `sub_140062400`、`sub_140062A70`(QuestGuide)、`sub_14005AC00`(MuQuestInfo)、`sub_14005BCB0`(QuestExp 读)、`sub_140062D10`(QuestWindows 读)、`sub_1400638F0`(QuestWindows 写)、`sub_1400621D0`(hex 解码)。
- GS 模块：`ida_pseudo/GameServer_pseudo/shard_016.json#0x14042c7f0`(83,600B QuestWindows)、`#0x140440320`(80,442B 四类齐)、`shard_012.json#0x1402abeb0`(73,160B MuQuest)、`#0x1402b0930`(10,632B)、`shard_016.json#0x140424310`(5,748B QuestGuide)、`shard_017.json#0x14044fb10`(148,851B QuestExp)、`shard_015.json#0x140395e60`(23,001B QuestWindows)、`shard_012.json#0x140280270`(50,675B 包名映射器，内含 `CGMuQuest*`/`CGQuestWorld*`/`CGQuestGuide*`/`CGQuest4th*`/`CGQuestNpcKeeper|Ware`/`CGQuestReqGetReward`)。
- GS 老任务链：`sub_1404227B0`(0xA0)、`sub_140422860`(0xA2)、`sub_1404222B0`(四道门)、`sub_140429B90`(需求判定)、`sub_140429CD0/29DE0`(进度初始化/清空/消耗)、`sub_14042B990`(奖励施加)、`sub_14042AA60`(奖励表装载)、`sub_140421950`(定义表装载)、`sub_14043EE40`(路径编排)；Lua 绑定 `shard_012.json#0x140064b40`(`m_QuestItem`)、`#0x1400760f0`(`"Quest"`)。

---

## 三、【缺口】老季有 + S21 原版有 + 我们没做/半成品（按影响排序）

### G1 · 0x0C/0x30 QuestKillCount 写侧缺失（击杀计数永不落库）— 影响 ★★★★★
- 功能：任务目标「击杀计数」的服务端持久化（5 组 MonsterClass/KillCount 一列一组）。
- 影响：任务打到一半掉线/换线即丢进度；且我们的 handler 声明 `Head=0x0C, SubHead=null`（`S21-DataServer/src/Handlers/CQuestHandler.cs:13-14`），
  把原版写支（`case 0xC` 且 `n48==48`）也当读支处理 → **写请求收到 SELECT 回帧**，GS 侧行为不可预期。
- 该在哪补：`S21-DataServer/src/Handlers/CQuestHandler.cs`（拆成 0x0C/0x00 读 + 0x0C/0x30 写两支）+ `DataServerHost.cs:218` 注册；GS 侧补 `sess+1896 LoadQuestKillCount` 的加载与写回触发点。
- 老季参考：S13 `DataServer\DataServer\Quest.cpp::CQuest::GDQuestKillCountRecv` + `GameServer\GameServer\QuestObjective.h:64-65 AddQuestObjectiveKillCount/InitQuestObjectiveKillCount` + `ObjectManager.cpp:5786 MonsterKill`；S12 `GameServer\QuestInfo.cpp::CQuestInfo::AddMonsterKillCount`；S16 `Game\PlayerDB.cpp:2359 SaveDBQuestGuided`。
- S21 原版真值：`ds_execute78_sql.tsv` head `0x0c` 三条 SQL；`ds_decomp.json#0x1400296e0` `case 0xC:`（`sub_140062400` 读 / `sub_140061E40` UPSERT）。
- 补实现要点：状态机 = 无（纯 UPSERT）；校验 = `SELECT Name FROM QuestKillCount WHERE CharacterIndex=%I64d` 有行→UPDATE、无行/失败→INSERT（照 `CQuestWindowsSaveHandler.cs:235-236` 已实测的分支语义）；副作用 = 写 `QuestKillCount(QuestIndex, MonsterClass1..5, KillCount1..5)`；**无回帧**（原版该支只 `SQLCloseCursor/SQLFreeStmt`）；触发时机 = GS 击杀计数变更后、下线存档时批量。

### G2 · 任务目标推进（击杀/收集/等级/到图/对话）GS 事件钩子为零 — 影响 ★★★★★
- 功能：把 `progress[Number][1]`（计数）真正 +1；把 `QuestKillCount`/`MuQuestInfo.QuestObjective`/`QuestGuide.QuestObjetiveCount`/`QuestWindows.QuestCnt_g_k` 推起来。
- 影响：我们只有「接受任务时初始化进度」(`QuestProtocol.cs:460-484 InitQuestProgress`) 与「判定时读进度」(`:406-420 ReadProgress`)，
  **没有任何写者** ⇒ 除金币类(Type2)外，所有任务永远达不到 `Quantity` ⇒ 老任务链实际上玩不通。
- 该在哪补：GS 击杀结算处（`S21-GameServer/src/CombatPipeline.cs` / 怪物死亡回调）加「目标推进」钩子；同时把推进结果接 F13 的写 GD。
- 老季参考（≥2 季，形态齐）：S13 `ObjectManager.cpp:5786 gQuestObjective.MonsterKill` + `Monster.cpp:153 MonsterItemDrop`；S16 `Monster.cpp:912-926 QuestMUObjectiveUpdate/QuestGuidedMonsterKill/QuestEvolutionMonsterKill`；OpenMU `GameLogic\PlugIns\QuestMonsterKillCountPlugIn.cs:28-64 AttackableGotKilledAsync`；S9.5/S12 `QuestInfo.cpp::AddMonsterKillCount`。
- S21 原版真值：GS 属性 `LoadQuestKillCount`@1896 / `QuestKillCountIndex`@1900（`S21-GameServer/src/GameObjectProperties.cs:355-356`，源 `0x14012a370`）+ `sub_140429B90` 的 Type4 读 + DS 0x0C/0x30 写 + `sub_140429CD0` 初始化 ⇒ 完整的「事件→计数→存档→判定」闭环存在。
- 补实现要点：按目标类型分派（物品计数走 `QuestProtocol.cs:304-359 CountInventoryItem`，击杀走新钩子，等级/到图走已有事件）；校验 = `QuestObjectiveTable` 的 `RequireIndex/RequireState` 位图门 + 职业列 `[15+class]`；副作用 = 写 `progress[Number][1]` + 触发 0x0C/0x30 与 0x10/41 存档 + 达阈值推 0xA0/状态帧；时机 = 怪物死亡、拾取、升级、切图。

### G3 · QuestWindows 新任务面板 GS 协议面/状态机 0 实现 — 影响 ★★★★☆
- 功能：窗口(3)/分页(QuestNum)/分组计数(QuestCnt_g_0..4)/日限(QuestDaily)/开始态(QuestStart) 的批量状态下发与解锁条件判定。
- 影响：面板打不开、无批量状态下发、无每日限制；DS 侧读写已完备（`CQuestWindowsHandler.cs`），等于「有硬盘没显示器」。
- 该在哪补：`S21-GameServer/src/QuestWindowsManager.cs`（现仅 19 行、只有 `Load()` 打日志，`Data\Custom\QuestWindows.xml` 实际不存在）→ 补 XML 解析 + 窗口解锁条件 + 客户端帧；`GameServerHost.cs` 加码族分发。
- 老季参考：S13 `GameServer\Quest.cpp::CheckQuestListState@168`/`GetQuestList@126`/`GCQuestInfoSend@352`（列表态=窗口态前身）；S16 `Game\PlayerQuestMU.cpp:114 SendQuestMU`（整包状态下发）；OpenMU `CharacterQuestState.Group` + `QuestStartAction.cs:21(group, number)`。
- S21 原版真值：DS `ds_headmap_full.json` `0xfd/0x59`+`0xfd/0x60`（含 80B 回帧字段表，见 `CQuestWindowsHandler.cs:13-28`，已对运行中原版 55960 逐字节实测）；GS 模块 `shard_016.json#0x14042c7f0`(83,600B)、`shard_015.json#0x140395e60`、Lua 绑定 `shard_005.json#0x1400f6920`；属性 `QuestWindowsLoadDB`@5733。
- 补实现要点：状态机 = 窗口三槽 (Start 0/未开 1/…) × Num(分页) × Cnt(5 组完成计数)；校验 = 等级/职业/已完成任务集合（走 F3）+ 日限（QuestDaily=1 时 Cnt 封顶）；副作用 = 发面板批量帧 + 0xFD/60 存档；时机 = 登录 `QuestWindowsLoadDB` 门后一次 + 打开面板 + 每日 0 点重置。

### G4 · MUQuest 客户端面与章节状态机缺失 — 影响 ★★★★☆
- 功能：接受/完成/放弃/任务列表/传送 NPC/传送任务地图/自动移动完成（7 类 CG 包）+ 章节(Chapter)-状态(State)-目标(Objective)-重复周期(RepeatCycleCount) 状态机。
- 影响：MUQuest 玩法不可玩；DS 两支只搬字段（`CMUQuestHandler.cs:47`、`CQuestSaveHandlers.cs:87-99`）。
- 该在哪补：新建 GS 侧 `MuQuestProtocol`（或扩 `QuestProtocol.cs`）；把 `MuQuestInfo` 五列建模成会话状态机而非透传字节。
- 老季参考：S16 `Game\PlayerQuestMU.cpp:80 AddQuestMU / :91 SetQuestMUState / :103 RemoveQuestMU / :52 GetQuestMU`，状态枚举 `QuestDef.h:88-93 QUEST_MU_STATE_*`，目标类型 12 种 `QuestDef.h:71-85`；S13 `Quest.cpp::AddQuestList`/`CheckQuestRequisite@138`；S12 `QuestInfo.cpp::QuestAccept/QuestClear/ReSetQuestState`。
- S21 原版真值：包名 `shard_012.json#0x140280270` 内 `aCgmuquestreqqu`、`aCgmuquestreqac_6`、`aCgmuquestreqco_11`、`aCgmuquestreqgi_3`、`aCgmuquestreqte_4`、`aCgmuquestautom_4`、`aGcmuquestreqte_4`；GS 模块 `#0x1402abeb0`(73,160B)、`#0x1402af920`、`#0x1402b0350`~`#0x1402b2250`；`ds_execute78_sql.tsv` `0x10/0x41` 三支 SQL；属性 `DBMuQuestLoad`@2368。
- 补实现要点：状态迁移 `NONE→ACTIVE→COMPLETED→(REWARDED|CANCELLED)`；校验 = 前置任务集合 + 等级/职业 + 重复周期上限（`QuestRepeatCycleCount`）+ 时限（对照 QuestExp 的 Start/EndDateConvert）；副作用 = 发奖（复用 F4 的 Type 族）+ 0x10/41 存档 + 放弃时清 0x0C 计数；时机 = NPC 点击/面板按钮/事件回调。

### G5 · QuestGuide 引导客户端面（NPC 提示 / 自动移动 / 传送 / 领奖）缺失 — 影响 ★★★☆☆
- 该在哪补：GS 新增引导支（现在只有 DS 读写 `0x10/80`、`0x10/81`）；`QuestObjetiveCount` 需要 GS 生产者。
- 老季参考：S16 `Game\PlayerQuestGuided.cpp:1 QuestGuidedSend / :61 QuestGuidedSetStarting / :267 QuestGuidedComplete / :309 GiveUp / :341 GiveUpChapter / :417 Warp / :466 ReachZone`，帧定义 `Game\QuestPacket.h:13-84`；S13 `Quest.cpp::GCQuestResultSend`。
- S21 原版真值：包名 `aGcquestguidere`(×3 变体)、`aGcquestguideau`(+`_0`)、`aCgquestreqgetr`、`aCgquestreqrewa`（`shard_012.json#0x140280270`）；GS 模块 `shard_016.json#0x140424310/24770/24840/24930/24a60/24c30/24e70`；DS `ds_headmap_full.json` `0x10/0x80`、`ds_execute78_sql.tsv` `0x10/0x81`。
- 补实现要点：校验 = 引导任务的 `QuestState` 与 `QuestObjetiveCount` 是否达表定值；副作用 = 写 `QuestGuide(QuestIndex,QuestState,QuestObjetiveCount)`（单行覆盖，非集合）+ 发领奖结果；时机 = 进入地图/点击 NPC/自动移动完成。

### G6 · QuestWorld 世界任务：400B blob 从不解码 — 影响 ★★★☆☆
- 该在哪补：`S21-DataServer/src/Handlers/CQuestWorldHandlers.cs`（现为黑盒搬运，见 `:90` `BlobCodec.CopyInto` 与 `:142-144`）；世界任务语义应在 GS 侧建模。
- 老季参考：S13 有整套（`GameServer\QuestWorld.cpp::GDQuestWorldRecv@25/GDQuestWorldSaveRecv@47`、`QuestWorldObjective.cpp`、`QuestWorldReward.cpp`、`NewQuestWorld.cpp`）；S16/OpenMU 无。
- S21 原版真值：`ds_execute78_sql.tsv` `0x10/0x00`+`0x10/0x30`；GS 8 个 `CGQuestWorld{Ac,Bu,Ca,De,Di,Ft,Li,Np}Recv`（`shard_012.json#0x140280270`）、`shard_016.json#0x140430f00/31200/31230`、`shard_027.json#0x1405138f0/3900/3910`；属性 `QuestWorldMonsterClass`@2336。
- 补实现要点：400B 至少要有「接受集合 + 完成集合 + 计时槽」的解码结构；校验 = 世界任务时限与参与次数；副作用 = 写 `QuestWorld.QuestWorldList`（按 **Name** 主键、非 CharacterIndex，这是与其余任务表的结构差异，须注意）；时机 = 登录读、状态变更写。

### G7 · QuestExp 客户端面（问答/时效/经验加成）缺失 — 影响 ★★★☆☆
- 该在哪补：GS 侧新增（`T_QUEST_EXP_INFO` 的 `EPISODE/QUEST_SWITCH/PROG_STATE/ASK_*/StartDateConvert/EndDateConvert` 目前只在 DS 帧里摆字节 `CQuestExpHandler.cs:124-133`，无生产/消费方，也没有时效校验）。
- 老季参考：**S9.5 与 S12 都是完整一整套** —— `zSources\GameServer\{QuestExpProtocol.cpp, QuestExpProgMng.cpp, QuestExpUserMng.cpp, QuestExpInfo.cpp, QuestExpLuaBind.cpp, QuestExpDefine.h}`；存档走 GD：`GameServer\DSProtocol.cpp:528 g_QuestExpUserMng.UserQuestInfoLoad((PMSG_ANS_QUESTEXP_INFO*)aRecv)`、`:1845 DB_ReqUserQuestInfo(aIndex)`、`:2063 UserAllQuestInfoSave(aIndex)`；保存实现 `QuestExpUserMng.cpp:894 UserAllQuestInfoSave`/`:954 UserQuestInfoSave`/`:1005 DB_ReqUserQuestInfo`/`:1029 UserQuestInfoLoad`；帧构造 `QuestExpProgMng.cpp:172/250 memcpy(..., sizeof(NpcQuestExpInfo))`；经验加成消费 `ExpManager.cpp:64`（`QuestExp` 作为独立经验因子）；S12 同结构。
- S21 原版真值：DS `ds_headmap_full.json` `0xf7`（`T_QUEST_EXP_INFO`）与 `0xf6`（`EXEC WZ_QuestExpUserInfoSave`）；GS `shard_017.json#0x14044fb10`（148,851B，含 `questexperi` 字面）、`shard_012.json#0x1402b0100`（含 `QuestExpRecv`）；加成列名 `QuestExperienceRate_AL`（GS 字符串命中）。
- 补实现要点：校验 = `StartDateConvert/EndDateConvert` 时效窗 + `MAX_QUESTEXP_ASK_INFO` 上限（S9.5 `QuestExpUserInfo.cpp:26/39` 循环）；副作用 = 写 `T_QUEST_EXP_INFO`（走存储过程、按 CHAR_NAME 主键）+ 影响经验结算；时机 = 登录拉取（我们的 0xF7 已就绪）、逐条问答推进时保存（0xF6）。

### G8 · 任务奖励支未闭合：Type 4/5/128 与 Type1 扣物品 — 影响 ★★★☆☆
- 位置与自证：`S21-GameServer/src/QuestProtocol.cs:42-45`（偏差 ③ 登记）、`:677-680`、`:701-702`（Type4/5/128 注释未做）、`:522-525`（Type1 需 `sub_140393C30`+`sub_140391CB0`）。
- S21 原版真值：`sub_14042B990`(2556B) 的 Type 分派含 4/5/128；`sub_140429DE0`(361B) 的 Type1 支。
- 老季参考：S12 `protocol.cpp:16220 GCSendQuestPrize` + `:3369 CGLevelUpPointAdd`；S13 `Quest.cpp::GCQuestRewardSend@409`；S16 `QuestMgr.cpp:190 LoadQuestEvolutionItemReward`；OpenMU `QuestRewardType.cs`。
- 补实现要点：随机族（Type4/128）需全局加成源 `dword_1444D4734` 与 `sub_1404644B0/sub_1404B46A0` 的语义；物品支需与 D2 物品域对齐（加物走 `sub_140393C30` 反侧、清槽 `sub_140391CB0`）；幂等 = 位图状态先行写入再发奖（我们 `GameServerHost.cs:1491-1499` 已按此序，勿改）。

### G9 · 0xA3 任务通知帧是占位（点数/晋升到账提示）— 影响 ★★☆☆☆
- 位置：`QuestProtocol.cs:624-627`（`BuildQuestNotifyFrame` 自标「占位，未实装」，仅 12B 全零数组）。
- 影响：奖励帧发得出、通知发不出；客户端可能不刷新点数/等级显示（与 F1 回帧的先后序未对拍，见 `:46-47` 偏差 ④）。
- S21 原版真值：`sub_14042B990` 内的通知支 + `Label74NotifyArg`（`:643-656`，半字节映射已取证）。
- 老季参考：S13 `GCQuestResultSend`；S12 `CGLevelUpPointAdd@3369`。

### G10 · 登录期任务状态批量恢复缺路径 — 影响 ★★★☆☆
- 现状：只镜像了属性名/偏移（`GameObjectProperties.cs:414-416,789`），没有 `QuestWindowsLoadDB/DBMuQuestLoad/DBQuestGuideLoad` 的读写方，也没有 0x0C/0x10/0xFD 的 GS 侧发起点 ⇒ DS 侧实装的读支在真机上无人调用。
- 老季参考：S9.5/S12 `GameServer\DSProtocol.cpp:1845 DB_ReqUserQuestInfo(aIndex)`（登录拉取）、`QuestExpUserMng.cpp:1029 UserQuestInfoLoad`；S16 `PlayerDB.cpp:54 LoadDBQuestGuided(... PLAYER_LOGIN_QUERY_LOAD_GUIDED_QUEST)`；S13 `Quest.cpp::Load@27` + DS `GDQuestWorldRecv@25`；OpenMU `CharacterQuestState` 随角色实体加载。
- S21 原版真值：`ds_headmap_full.json` 的 0x10/0x40、0x10/0x80、0xfd/0x59 读支存在且带定长回帧 ⇒ 原版确有 GS 请求方。
- 补实现要点：登录流程按 `QuestWindowsLoadDB/DBMuQuestLoad/DBQuestGuideLoad` 三个布尔门分别发 GD 请求，回填后再决定是否下发客户端帧。

### G11 · 任务重置（GM 命令族）零实现 — 影响 ★★★☆☆
- 功能：按角色清空/回退任务状态与任务存档，三族（普通 / 大师 / 强化）各带 4 档配置开关。
- 影响：单机档无法重放任务线；也无法验证 G1~G8 的状态机（自测靠重置回起点）。
- 该在哪补：`S21-GameServer/src/CommandResetProtocol.cs`（现只覆盖洗点链，`:5-8` 自述 DG head 0x0F/sub 0x00）扩出任务重置支；`GameServerConfig.cs`/`GameServer.ini` 补 `CommandResetQuest_AL*` 等 12 个键；副作用要同时打到 5 张表：`Character.Quest`(位图回零) / `MuQuestInfo` / `QuestGuide` / `QuestKillCount` / `QuestWindows.QuestCnt_*`。
- 老季参考（≥2 季）：S9.5 `zSources\GameServer\QuestInfo.cpp::CQuestInfo::ReSetQuestState`（+ `QuestClear`）；S12 同文件同名函数（`Sources S12\GameServer\GameServer\QuestInfo.cpp`）；S13 `GameServer\QuestObjective.cpp::CQuestObjective::RemoveQuestObjective` + `Quest.cpp::CheckQuestListState@168`；S16 `Game\PlayerQuestMU.cpp:103 RemoveQuestMU` / `PlayerQuestGuided.cpp:341 QuestGuidedGiveUpChapter`（章节级放弃=重置近似）。
- S21 原版真值：`ida_pseudo/GameServer_pseudo/shard_017.json#0x14044b120` 内 `Command.dat` 键逐条读取（`CommandResetQuest_AL0/_AL1/_AL2/_AL3`、`CommandMasterResetQuest_AL0..3`、`CommandEnhanceResetQuest_AL0..3`；同族相邻键 `CommandEnhanceResetCheckItem_AL*`、`CommandEnhanceResetCount_AL*` 证明这是「带次数与材料校验的重置」）。
- 补实现要点：校验 = 档位开关 + 重置次数上限(`…ResetCount_AL*`) + 检查道具(`…ResetCheckItem_AL*`)；副作用 = 位图整段清零 + 5 表 DELETE/UPDATE + DG 通知；时机 = GM/命令面板触发，非自动。

### G12 · 任务 NPC 寄存/仓库 + 任务物品支零实现 — 影响 ★★☆☆☆
- 功能：任务物品（QuestItem）的领取/使用/寄存与专门的 NPC 界面；原版还有把任务物品绑定进 Lua 侧的能力。
- 影响：以「交道具」为目标的支线（F3 的 Type1 族 + F4 的 Type5 物品族）没有承载界面，玩家无处存放任务道具。
- 该在哪补：GS 新增两支（建议与 G8 的 Type1 扣物品一起做，共用 `sub_140393C30`/`sub_140391CB0` 的清槽语义）。
- 老季参考：S9.5 `zSources\GameServer\Quests.h:43-51`(`QUESTITEM_DATA`) + `:141`(`PMSG_REQ_QUESTITEMUSE`) + `:234-244`(`CreateItem`/`CreateRandomItem`/`DeleteItem`/`GiveReward`)；S12 同结构（`Sources S12\GameServer\GameServer\Quests.cpp:32-128` 的装载 + `protocol.cpp:16220 GCSendQuestPrize` 的发物）；OpenMU `DataModel\Configuration\Quests\QuestItemRequirement.cs`（持有/上交型需求）。
- S21 原版真值：`ida_pseudo/GameServer_pseudo/shard_012.json#0x140280270` 内包名 `aCgquestnpcware`→`QuestNpcWarewolfRecv`、`aCgquestnpckeep`→`QuestNpcKeeperRecv`；同 shard `#0x140064b40`（Lua 绑定，形参字面量 `m_QuestItem`，`lua_setfield(v9, v10, m_QuestItem)`）、`#0x1400760f0`（以 `"Quest"` 为字段名的 Lua 取表）。
- 补实现要点：校验 = 物品是否任务指定 `Index/Level`（对应 `QuestObjectiveTable` 的 Type1 行）+ 背包/寄存槽域；副作用 = 加/扣物品 + 写 `QuestKillCount`/`MuQuestInfo.QuestObjective` 计数；时机 = NPC 对话、交付、领回。

---

## 四、【S21 新增】老季六份全无、S21 有

### N1 · QuestWindows（三窗口 × 五计数 + QuestDaily 日限）
- S21 有：`ds_headmap_full.json` `0xfd/0x59`/`0xfd/0x60` cls 明确 `CQuestWindows`；表 `QuestWindows(CharacterIndex, QuestStart_0..2, QuestNum_0..2, QuestDaily_0..2, QuestCnt_0_0..2_4)`（25 列，见 `CQuestWindowsSaveHandler.cs:179-188`）；GS 模块 `shard_016.json#0x14042c7f0`(83,600B)、`shard_005.json#0x1400f6920`（Lua 绑定四支 `QuestWindowsStart/Num/Daily/Count` 各 37 次命中）。
- 逐季搜过：
  - S9.5：`zSources\{GameServer,DataServer,Library}` 目录 `find -iname "*quest*"` 无 QuestWindows；`grep -ri "QuestWindow"` 无。
  - S12：`Sources S12\{GameServer,DataServer}` `grep -rl -E "QuestWindows|MuQuest|QuestGuide|MUQuest"` → 0 命中。
  - S13：`emulador-muemu-s13\source-files` 同关键词 → 0 命中（只有 `QuestWorld`/`NewQuestWorld`/`QuestObjective`/`QuestReward`）。
  - S16：`参考-S16-Legend\{Game,Common,Server_Link}` `grep -ri -E "QuestWindow|QesWindows|QuestCnt_|QuestDaily|QuestStart_|QuestNum_"` → 0 命中。
  - IGCN ChatServer：全库无任务功能。
  - OpenMU：`参考-OpenMU\src` `find -iname "*quest*"` 只见 `Quests`(配置) / `CharacterQuestState` / `QuestMonsterKillRequirementState` / `PlayerActions\Quests` / `EnterQuestMapAction` / `QuestMonsterKillCountPlugIn`；无 windows/daily 结构。
- 注意口径：S13 的 `CheckQuestListState`/`GetQuestList` 与 OpenMU 的 `Group` 是「任务列表/分组」的**近似前身**，但**没有**窗口槽位、日限布尔、5 组计数这套列结构 ⇒ QuestWindows 判【S21 新增】，前身另记 ◐。

### N2 · MUQuest（`MuQuestInfo` 表 + Chapter/RepeatCycleCount 重复周期）
- S21 有：`ds_headmap_full.json` `0x10/0x40` cls `CMUQuest`；表 `MuQuestInfo(Account,Name,QuestChapter,QuestIndex,QuestState,QuestObjective,QuestRepeatCycleCount,CharacterIndex)`；GS 模块 73,160B + 7 个 `CGMuQuest*` 包。
- 逐季搜过：S9.5 ✗（无 `MuQuest` 文件/符号）、S12 ✗、S13 ✗、IGCNChat ✗、OpenMU ✗。
- **例外（须诚实登记）**：**S16 有等价物** `Game\PlayerQuestMU.cpp` + `QuestDef.h:69-93 QuestMUObjectiveType/QUEST_MU_STATE_*` + `Release\EventData\MUQuest.txt`。⇒ 严格讲 MUQuest 属「S14+ 引入、S16 已有」，**不是**相对全部六份的新增；本报告把它记作「老季仅 S16 有 / 其余五季无」。

### N3 · QuestGuide（独立 `QuestGuide` 单行表 + 引导自动移动）
- S21 有：`ds_headmap_full.json` `0x10/0x80` cls `CQuestGuide`；`ds_execute78_sql.tsv` `0x10/0x81`；GS `shard_016.json#0x140424310` 等 7 支；包名 `GCQuestGuideAutomaticMovement{Completed,ReqTeleport}Recv`（自动移动/传送引导）。
- 逐季搜过：S9.5 ✗、S12 ✗、S13 ✗、IGCNChat ✗、OpenMU ✗；**S16 ◐ 有** `Game\PlayerQuestGuided.cpp` + `QuestPacket.h` 的 `QUEST_GUIDED_*`（含 `WARP`/`REACH_TARGET`/`WALK`）。⇒ 同 N2：记「仅 S16 有」，`AutomaticMovement` 这一具体形态（服务端代走 + `QuestObjetiveCount` 单行存档）可视为 S21 独有形态。

### N4 · AnniversaryEvent 复用任务列（`0x10/0x57`）
- S21 有：`ds_execute78_sql.tsv` `0x10/0x57` `AnniversaryEvent(Account,QuestIndex,QuestState,QuestObjectiveCount,StartTime,EndTime,…)`。
- 老季：S9.5/S12/S13/S16/OpenMU 均无（`verdicts.json` 对 `CAnniversaryQuestSaveHandler` 的 s12/s13 判定为「老季无对应」）。⇒ 【S21 新增】（但玩法本体属 D7 域）。

### N5 · `0x0F/0x05 UPDATE Character SET ThirdQuest`（角色表上的三转任务列走 GD 写）
- S21 有：`ds_execute78_sql.tsv` `0x0f/0x05`。
- 老季：`grep -rn -i ThirdQuest` 在 S9.5/S12/S13 未出现于 DS SQL；S16 为转职链内建（`QUEST_EVOLUTION_*`）。⇒ 记【待证偏 S21 新增】：结构上"新增"的是**把三转标记列的写走 GD 通道**，任务本体在老季已有。

---

## 五、【老季独有】老季有、S21 原版没有

### O1 · NPC 对话框任务链（CQuests：对话/回答分支/接受/结束/删除/界面打开/任务物品/日常任务）— S9.5 + S12
- 老季：`zSources\GameServer\Quests.h:14-190`（`REQUEST_DATA`、`PMSG_REQ_QUESTINFO`、`PMSG_REQ_QUESTANSWER`、`PMSG_QUEST_INIT`、`PMSG_REQ_QUEST_DETAIL`、`PMSG_REQ_QUESTEND`、`PMSG_ANS_QUESTEND`、`PMSG_QUESTDELETE`、`PMSG_QUESTNOTIFY`、`PMSG_REQ_QUESTINTERFACEUSE`、`PMSG_REQ_QUESTITEMUSE`、`PMSG_QUESTLISTSENDCHAR`）+ `:175` 注释 `C1:F6:0C (NPC) || C1:F6:1B (T MENU)`；`Quests.cpp:32-128` 装载含 `btDIALOG/btANSFIRST/btANSSECOND/btANSTHIRD/wNPCID/btDIALOGCLASS/btRESETID`；`m_DailyQuest[30]`/`m_QuestItems[30]`。S12 同结构（`Sources S12\GameServer\GameServer\Quests.cpp:32-128`）。
- S21 真值探查（判"没有"的依据）：对 `ida_pseudo/GameServer_pseudo/shard_*.json` 全量扫 `DailyQuest`/`QuestDialog`/`QuestInterface`/`QUESTANSWER` ⇒ **命中数 0**（`Quests` 8 次命中全部属于新面板族字符串）。结合 GS 有 `QuestWindows` 面板族，判该对话链体系被新面板取代 ⇒ 【老季独有】（低置信，见 §七）。
- 要不要补：**不补**（客户端已无对应界面）。

### O2 · QuestExp 的 Lua 绑定与「问答式」进度接口 — S9.5 + S12（形态独有）
- 老季：`zSources\GameServer\QuestExpLuaBind.cpp/.h`（脚本侧直接读写任务经验进度）+ `QuestExpProgMng.cpp:172/250` 的 `NpcQuestExpInfo` 帧 + `QuestExpUserMng.cpp:1029 UserQuestInfoLoad` 里的 `pQuestExpAsk` 空指针对 `ASK_*` 三元组的逐条问答模型。
- S21：QuestExp 只剩 `T_QUEST_EXP_INFO` 的表与 `WZ_QuestExpUserInfoSave` 存储过程（GD 面）；GS 的 quest Lua 只保留 `m_QuestItem`（`shard_012.json#0x140064b40`）与 `"Quest"` 全局（`#0x1400760f0`），未见问答族 ⇒ 记【老季独有（形态）】，注意本体功能仍活跃（见 G7）。

### O3 · S16 的「进化任务 + 活动副本目标族」
- 老季：`参考-S16-Legend\Game\QuestDef.h:71-85` 的 `QUEST_MU_OBJECTIVE_CHAOS_CASTLE_CLEAR / PLAYER_KILL / BLOOD_CASTLE_* / DEVIL_SQUARE_* / CHAOS_CASTLE_MONSTER_KILL`（把 PvP/副本事件当任务目标）+ `Game\PlayerQuestEvolution.cpp:31/83/847` + `QuestMgr.cpp:36-236` 的四张进化任务表 + 补偿枚举 `QUEST_EVOLUTION_COMPENSATION_*`（`:25-33`）。
- S21：对 `ida_pseudo/GameServer_pseudo/shard_*.json` 全量扫描，`QuestEvolution` **0 命中**、`QuestRewardType` **0 命中**；`Evolution` 22 命中里有 4 支函数同时含 "quest" 字样（`shard_012.json#0x140293010`/`#0x140293440`、`shard_014.json#0x140347eb0`、`shard_016.json#0x140440320`），逐一看标识符全是 `EvolutionMonster*`（进化怪物事件：`AddSummonEvolutionMonster`/`EvolutionMonsterMapLevel`/`GDReqEvolutionMonsterInfo`…），与 S16 的 `QUEST_EVOLUTION_*` 包族无关 ⇒ 该玩法在 S21 GS 不存在，判【老季独有（S16 单季）】，且进化怪物属另一 agent 的事件域，不在本域补。

### O4 · S9.5/S12 的「任务作为其它系统的前置门」硬编码点
- 老季：`Sources S12\GameServer\GameServer\protocol.cpp:14584` `if (g_QuestInfo.GetQuestState(&gObj[aIndex], 2) != 2)`（在非任务协议里直接读任务位图第 2 号状态做准入）。
- S21：我们没有等价的「跨系统读位图」调用点（`grep -rn "QuestBitfield"` 只命中 `GameObject.cs` / `GameServerHost.cs` 的任务支）。
- 裁定：S21 原版是否保留此类硬门 **未逐点核对** ⇒ 标【待证】，不作为补做项。

---

## 六、半成品分级明细

**A. 仅骨架（有类、无功能）**
1. `S21-GameServer/src/QuestWindowsManager.cs:8-19` — 全文只有构造 + `Load()` 打两行日志；不解析 XML、不持有窗口/日限状态、无对外 API。`_config.QuestWindowsPath` 指向 `..\Data\Custom\QuestWindows.xml`，而 `S21-GameServer/Data/Custom/` 实际只有 `CustomJewel.txt` ⇒ 恒走 "not found" 分支。
2. `S21-DataServer/src/QuestWindowsStore.cs:7-17` — 自述 "storage stub … keeps in-memory for capture-only fallback"；`grep -rn QuestWindowsStore` 全库仅命中自身与 `Repositories/QuestWindowsRepository.cs:7` 的一句注释 ⇒ **无任何持有者/调用者**（死代码）。
3. `S21-GameServer/src/QuestProtocol.cs:624-641` — `BuildQuestNotifyFrame` 注释即「**占位，未实装**」，返回 12B 全零；调用侧 `:1491` 已接，但产出无效帧。
4. `S21-DataServer/src/Handlers/CQuestHandler.cs:11-80` — 头部只有读 SQL；原版 0x0C 的写支（`case 0xC`+`n48==48`）无对应实现（G1）。属「读实装、写缺失」的半骨架。

**B. 仅 SQL 登记 / 仅仓储登记，无调用方**
1. `S21-DataServer/src/Repositories/QuestWindowsRepository.cs:9-25` — `IQuestWindowsRepository` + `UpdateDailyReset` 的**每日重置动态列模板**已照原版写出，但 `grep -rn "UpdateDailyReset\|IQuestWindowsRepository"` 只命中 `FeatureRepositoryRegistry.cs:16,24` 的注册（`QuestWindows = new QuestWindowsRepository();`），全库**无任何调用点** ⇒ 每日重置=仅登记。且现役 handler `CQuestWindowsSaveHandler` 走的是裸 ODBC、**没用**这个仓储。
2. `S21-DataServer/src/FeatureCatalog.cs:40,55,58,59` — `CQuestWindows/CMUQuest/CQuest/CQuestGuide` 全标 `sql-ready`；台账语义与代码一致度见 §一 的核对（CQuestWindows 应升 `implemented`；`CQuestExp` 整条缺席）。
3. `S21-GameServer/src/GameObjectProperties.cs:414-416,789` — `QuestWorldMonsterClass@2336`、`DBQuestGuideLoad@2352`、`DBMuQuestLoad@2368`、`QuestWindowsLoadDB@5733` 只镜像了偏移/类型/来源 EA，无读写方 ⇒ 「属性名登记」级半成品（对应 G10）。

**C. 仅台架断言（无真实链路）**
- 未发现「只有 self-test 断言而无接线」的格。GS `SelfTest.cs:59-65`（Round107~114 六支任务验证）与 DS `SelfTest.cs:25 VerifyQuestExpFrame`、`:794 CQuestWorldQueryHandler.BuildFrame`、`:844 CQuestGuideSaveHandler.ParseRequest` 断言的实现体**都已注册/接线**（`GameServerHost.cs:999` 分发、`DataServerHost.cs:139-145/205/215/218-221/356`）。
- 但需注明：`QuestProtocol.cs:46-47`（偏差 ④）自述「奖励帧与 6B 回帧先后未逐字节对拍，L6 仍 0」⇒ 该支的"已验收"只有台架级证据，属**低置信**。

---

## 七、方法学与漏网风险

**检索词**
- S21 真值：`Quest`、`CQuest`、`CMUQuest`、`CQuestGuide`、`CQuestWindows`、`CQuestExp`、`QuestWorld`、`QuestKillCount`、`ThirdQuest`、`questexperi`、`QuestNpc`、`DailyQuest`、`QuestDialog`、`QuestInterface`、`QUESTANSWER`、`QuestEvolution`、`ReSetQuest`、`GiveUpQuest`、`QuestItem`。
- 老季：`CQuest*`、`CNewQuest*`、`CQuestNpc`、`CCharacterQuest`、`WZ_Quest*`、`IGCN_Quest*`、`T_QUEST_EXP_INFO`、`QuestConditionInfo`、`dbQuest`、`m_Quest`、`QUEST_STATE_SIZE`、`QuestGuided`、`QuestMU`、`QuestEvolution`。

**用到的真值落点**：`ds_headmap_full.json`（cls+SQL，已全量过滤）、`ds_execute78_sql.tsv`（常量 SQL，已 grep quest 全命中）、`ds_decomp.json`（按 SQL 反查 EA + 定位 `case`）、`GameServer_pseudo/shard_*.json`（按标识符定位函数 + 提取 `0x140280270` 内全部 quest 字符串）。

**没读到 / 只做了计数没读全文的**（漏网风险）
1. `ds_all_functions.c`、`ds_full_decompile.c`、`ds21_function_strings.json` 未直接查 —— QuestKillCount 写支的 sub 号（0x30）来自 `ds_decomp.json` 伪码，未再交叉验证第二处。
2. GS `sub_14042c7f0`(83,600B) / `sub_140440320`(80,442B) / `sub_14044fb10`(148,851B) **只确认了 quest 标识符存在与函数体量，未读全文** ⇒ G3/G4/G7 里「解锁条件、日限判定、时效校验」的具体校验式是**推断**，补实现前须回读这三段伪码。
3. `0x140280270` 只提取了 quest 相关字符串常量名，**未解析出各包的 C1/C2/C3 head+code 号** ⇒ 未给主侧可落地的码表。
4. `EventRewardProtocol.cs` 已按类注释的 handler 表（`:14-21`，4 码 0x95/0x97/0x9D/0x4F）确认**不含任务码**；但未逐行读完 142 行的函数体 ⇒ 若任务奖励另有旁路藏在该文件尾部，本次未见（低概率）。
5. S9.5/S12 的对话框任务链是否被 S21 以**改名**形式保留（例如并入 QuestWindows 的 NPC 交互），只靠 4 个 token 0 命中判定 ⇒ **O1 属低置信结论**。
6. ~~S21 是否保留「任务重置/放弃」的老任务链入口~~ **已取证**：`shard_017.json#0x14044b120` 从 `GameServerInfo - Command.dat` 逐键读 `CommandResetQuest_AL0..3` / `CommandMasterResetQuest_AL0..3` / `CommandEnhanceResetQuest_AL0..3` ⇒ S21 的任务重置走 **GM 命令 + 分档配置**，不在 0xA2 写侧；主侧零实现 ⇒ 已升为缺口 **G11**。放弃(GiveUp)侧：`GiveUp` 命中 4 支函数（`#0x140280270`、`shard_012.json#0x1402b0740`、`shard_016.json#0x140424770`/`#0x140424840`），后两支即 QuestGuide 族 ⇒ 放弃属新面板支（见 G5），与老任务链无关。
7. `docs/Quest状态位图_0xA0_0xA2取证_2026-09-26.md`（`QuestProtocol.cs:18` 引用）**在 `docs/` 下不存在**（`ls docs` 只有 3 项）⇒ 主侧类注释里的取证文档链接已失效，作为证据只能算二手。
8. `_三季逐函数对比\build\verdicts.json` 只有 `s12/s13` 两侧（4888 条里 quest 命中 304 条），**不含 s95/s16/openmu** ⇒ 那三季全部靠直接 grep，未获第二处交叉印证。

**低置信结论清单（待证）**
| 结论 | 缺什么 |
|---|---|
| F17 每日重置为 S21 原版行为 | `UpdateDailyReset` 的 SQL 来源未给 EA；`ds_execute78_sql.tsv`/`ds_headmap_full.json` 未命中该 UPDATE ⇒ 需回 `ds_all_functions.c` 找原版动态列清零语句与调度点 |
| O1 老季对话框任务链在 S21 已消失 | 需读 `shard_016.json#0x140440320` 全文，确认 NPC 对话是否承载 quest 分支 |
| F14 三转任务列 GD 化为 S21 新增 | 未扫 S9.5/S12/S13 的 DS SQL 全集（只按关键词 grep 源码） |
| G7 的 QuestExp 时效校验 | `StartDateConvert/EndDateConvert` 的比较点未取证（GS 未读全文） |
| F15/F19 的域边界 | 与 D2 物品、D7 奖励的重叠部分（`QUEST_REWARD_INFO.Type` 发物、`EventRewardProtocol`）未逐条切割 |
| F12 世界任务的 8 个 CG 支语义 | 仅拿到包名，未反推各支的校验/副作用；`QuestWorldList` 400B 的列类型（varbinary vs varchar-hex）仍未取证（`CQuestWorldHandlers.cs:203-206` 自述） |

**判据自检**：本报告未因码号/任务编号/常量差异判过任何「有差/没有」（例如 S21 用 `0xFD/0x59` 而 S13 用 `GDQuestWorldRecv` 一律按职责配对）；跨代帧长差异（S21 80B QuestWindows vs S13 无该帧）未计为缺字段；所有「没有」均回 `reverse-artifacts` 或 `ida_pseudo` 取过证据或明确标了待证。


---

> 审计口径：只看功能与结构（谁调度、状态存哪、状态机怎么迁移、校验什么、副作用是什么）。
> head/sub 码号、活动编号、区域编号一律不作为差异依据。
> 本报告只覆盖 D5c：事件框架 + PvP 玩法与活动区。攻城战(D5b)/任务(D5a)/公会(D6a)/商城抽奖战令(D7) 不在域内。

## 〇、一句话结论

**我们的 S21 重写里不存在"活动框架"** —— 本域 19 个主侧文件全部是 **DS 侧的"帧 → 一条 SQL/一个存储过程 → 回帧"薄壳**，
GS 侧 (`S21-GameServer/src`，95 个 .cs) **没有任何活动类、没有调度器、没有活动状态机**，只剩 **3 处真实玩法逻辑**
（CC 图走速限制 `MovementProtocol.cs:67-95`、决斗互指 `GameObject.cs:397-412`、观战者禁拾取 `ItemGetGuards.cs:46-64`）
加 1 处地图门禁（`MapMoveEngine.cs:428` Gens）与 2 个 INI 开关（`GameServerConfig.cs:11-12`）；而 **S21 原版 GS 有 `CScheduleManager` 这个共享调度类**，
被 ≥12 个活动类函数引用，且每个活动各自有 `CChaosCastleSurvival` / `CDevilSquareFinal` / `CBloodCastle` /
`CCustomArena` / `CCustomDungeonLeagueEvent` / ArcaBattle / BombHunt / IllusionTemple*_Renewal / LabyrinthLeague 等**带自己状态机的玩法类**。
即：**调度 + 玩法状态机 + 结算发奖 = 整层缺失；只有落库/取数那一层被逐个补上了。**

**档位计数**
- **活动本体（13 项）：完整 0 个 / 部分 8 个 / 仅 DS 落库 3 个 / 完全没有 1 个 / 仅一条排名 SP 2 个。**
  - 部分（DS 面较齐、GS 玩法面 0）：**ChaosCastle(+Survival/Final)、DevilSquare、ITL、Labyrinth、BattleCore、ArcaBattle、Gens、Hunting**。
  - 仅 DS 落库：**BombHunt、DngPvP、WossPvP**。
  - 完全没有：**CustomDungeonLeagueEvent**（`FeatureCatalog.cs:79` 登记，文件不存在）。
  - 仅排名模板：**BloodCastle**（`DataServerHost.cs:402`→head 0x3D）、**CustomArena**（`:411`→head 0x55，`WZ_CustomArenaRanking`）。
- **PvP 本体（3 项）：决斗 = 部分**（GS 有 `CheckDuelWith`+观战禁拾取+5 个状态槽，**无帧层入口、无对局流程**，DS 只有 `RankingDuel` 模板）；**PK 系统 = 本域最接近完整的条目**（DS 读 0xFD/30 + 写 0x31 + `TotalPKCount+=` 0xE3 齐，GS 只把 PK 等级读进视口 `Viewport.cs:198/1037`，无 PK 判定/惩罚/红名）；**CustomArena = 仅 DS**。
- **框架层：9 层里 0 层完整，8 层为"完全没有 / 仅一处"。** 有实质的只有两处：⑥ 的 DS 落库（12 个活动各有 SP 调用）与 ⑧ 的 GS 定向路由中继（`CNotifyServerRelayHandler`）；⑤ 只有 3 条零散玩法逻辑（CC 走速 / 决斗互指 / 观战禁拾取），**不构成框架**。
- **【缺口】11 条**：框架 F1–F5 + 活动 A1–A8（A8 合并 WossPvP/DngPvP），另加 §九-3 那个已确认的注册覆盖 bug。
- **【S21 新增】8 条确认**：WossPvP、DngPvP、CustomDungeonLeagueEvent、`EventEntryLimit` 统一限次表、BattleCore 独立服化、`PkLimit` 封禁体系、`TotalPKCount` 列、`RankingDuel`/`SNSData`/`CustomArena` 排名族（对 S13 之外四季为新增）。
- **【老季独有】2 条确认 + 2 条待证**：EledoradoEvent、RingAttack/BonusEvent 系（XMas 改由 `EventSantaClaus` 承载、不算独有）；ArcaFirecracker 待证、S16 `BattleSoccer.cpp` 待证。
- **已确认的实装 bug 1 个**：0x3E/0x3F 重复注册 ⇒ **亚卡战盟报名 SP 永不派发**（`HeadDispatcher.cs:34-37/:40/:84` 后注册者覆盖，见 §九-3）。

## 一、A. 事件框架分层判定

| 层 | 主侧在哪（file:line） | 完成度 | S21 原版真值 |
|---|---|---|---|
| ① 调度器（谁决定活动何时开） | **无**。GS 仅有 `S21-GameServer/src/Program.cs:106`、`GameServerHost.cs:4210/4265/4349/4438/4513` 五处 `PeriodicTimer`，全部是存盘/移动/地面物品/tick 循环，无活动 tick；DS 侧 `S21-DataServer/src/Program.cs:102`、`DataServerHost.cs:660/677` 同为心跳类 | **完全没有** | `ida_pseudo/GameServer_pseudo/shard_010.json` `0x1401b2ba0`、`0x1401b6e70`、`0x1401bab20`、`0x1401c3a30` = `CScheduleManager::vftable`：50 槽 schedule 表 + `time64()` 求下次开启时刻 + 全局登记表 `qword_14089DD68/DD70`（begin/end 指针），`0x1401bab20` 里 `sub_1401BB000()` 返回 1/2/3 做**按服务器类型门控**；串 `aSchedule`/`aSchedule_`(`0x1401a67f0`,`0x1401b0620`)、`[ArcaBattle] No Schedule Time Data`(`0x14018f5d0`)、`[ArcaBattle] Error DayOfWeek` |
| ② 开启/关闭状态机 | **无**。各活动 handler 只有 sub 码 switch，无状态位、无 round/state 迁移 | 完全没有 | 同一 shard 内活动类自带：`CChaosCastleSurvival`(`0x1401b5e20`)、`CDevilSquareFinal`(`0x1401d6bf0/0x1401d6f40`)、`CDevilSquareNormal`(`0x1401e71a0`)、`CBloodCastle`(`0x1402cf0c0..0x1402d20a0`)、`CCustomDungeonLeagueEvent`(`0x1401c4860/0x1401c4bb0`)、`CCustomArena`(`0x140329040`)、`[BombHunt] Event Start Fali`(`0x1401ae650`)、`[ArcaBattle] ArcaBattle Start`(`0x14018fae0`) |
| ③ 入场资格与限次 | 只有**取数**：`S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs:38`（`SELECT EntryBloodCastle, EntryChaosCastle, EntryDevilSquare, EntryDoubleGoer, EntryImperialGuardian FROM EventEntryLimit WHERE CharacterIndex=?` → 回 28B，`DataServerHost.cs:185` 注册）；**没有写入 / 没有扣次数 / 没有拒绝分支 / 没有每日清零** | **半个框架**：只读那 5/9 列 | DS 真值（`ds_headmap_full.json` head `0xec` = `sub_140045170`/`sub_140045650`；`ds21_strings.json` va `0x140098b20-0x140099030`）：完整 9 列 `INSERT INTO EventEntryLimit (Name,EntryBloodCastle,EntryChaosCastle,EntryDevilSquare,EntryDoubleGoer,EntryImperialGuardian,EntryIllusionTemple,EntryBattleBoss,EntryMazeOfDimensions,CharacterIndex)` + **每个活动一条独立回写** `UPDATE EventEntryLimit SET Entry{BloodCastle,ChaosCastle,DevilSquare,DoubleGoer,ImperialGuardian,IllusionTemple,BattleBoss,MazeOfDimensions}=%d WHERE CharacterIndex=%I64d` + **一个按 EventType 分派的统一写帧**（错误串 `[GDEventEntryLimitSaveRecv] EventType Unk [EventType:%d][Count:%d][Name:%s]`）+ **每日重置** `DELETE FROM EventEntryLimit` / `[EventEntryLimit][MainProc] Delete All Info [Time:%s]`；GS 属性 `loadEventEntryLimit` = `S21-GameServer/src/GameObjectProperties.cs:569`(偏移 4036) ⇒ 原版把限次**载入 GS 内存做入场校验**；GS INI `HWIDEventEntryLimit`(`GameServerConfig.cs:154,312`) |
| ④ 进入路由（送玩家进活动区） | **无**。传送只在 D4a 域：`S21-GameServer/src/TeleportProtocol.cs`/`MapMoveEngine.cs`；`MapMoveEngine.cs:428` 有 `GensFamily==0` 的地图门禁 | 仅门禁一处 | GS 串 `[DevilSquareFinal][GDInsertRewardUser]`(`0x1401d7de0`)、`[LabyrinthLeague][SetLeagueReward] Error League Type Unk`(`0x14024ffb0`)、`CGReqCheckLabyrinthEntering`(`0x140280270`) ⇒ 原版有"申请进入 → 校验 → 传送"链路 |
| ⑤ 活动内状态与计时 | GS 侧只有**字段偏移**没有逻辑：`GameObjectProperties.cs:314 ChaosCastleBlowTime(+1372)`、`:393 LabyrinthHelperTime(+2232)`、`:417-421 LoadGens/GensFamily/GensRank/GensSymbol/GensContribution/GensNextContribution(+2372..2392)`、`:423 ChaosCastleInterfaceState(+2432)``; 另 `:315-319 DuelUserReserved/DuelUserRequested/DuelUser/DuelScore(+1376..1388)`/`DuelTickCount(+1392)`、`:569 loadEventEntryLimit(+4036)`。**真正跑起来的玩法逻辑只有 3 条**：CC 走速限制（`MovementProtocol.cs:67-95`（CC 图号集合 + 0x3E8ms 走速限制）与 `GameServerHost.cs:1127`）、决斗互指判定（`GameObject.cs:397-412 CheckDuelWith`）、观战者禁拾取门（`ItemGetGuards.cs:33/46/62-64/76` → `GameServerHost.cs:2940-2946` 的 22B 拒帧，会话位 `ClientListener.cs:579 IsDuelSpectator`） | 3 条真逻辑 / 其余为槽位 | `shard_002.json 0x14002e120` 同批属性名 + `aLabyrinthhelpe`；`[BombHunt][Error] CheckTileState`(`0x1401adab0`)、`GenerateBomb`(`0x1401adca0`)、`pCBombHuntInfo is NULL`(`0x1401ae100`) ⇒ 活动内有独立的场地/格子状态对象 |
| ⑥ 结算与发奖（幂等） | DS 侧**有 SQL、无幂等控制**：`CChaosCastleFinalHandler.cs:130/153/181/197/215`（`ChaosCastleFinal_Save/_GetPermission/_Renew`、`BattleCoreSetChaosCastleSurvivalReward`、`BattleCoreSetChaosCastleReward`）、`CDevilSquareFinalHandler.cs:47`、`CITLHandlers.cs:77..370`（11 个 `WZ_ITL_*`）、`LabyrinthSettlement.cs:105/126/157/187/219/235`、`CArcaBattleF8Handlers.cs`（22 条 `WZ_ArcaBattle*`）、`CWossPvPHandler.cs:117`（`UPDATE ... KillCount+=?,Points+=?` 增量累加，**重复投递即重复加分**）；GS 侧 `EventRewardProtocol.cs:34-38` 自述"只到帧层，业务分支待接线"，`CCustomRewardHandler.cs:42-53` 是唯一的"存在则不插"幂等 | 仅 SQL 层（有读有写，无发奖动作、无去重） | `ds_headmap_full.json` 0xe4/0x00、0xe7/0x04(`BattleCoreGetChaosCastleSurvivalReward`)、0xe7/0x05(`BattleCoreSetChaosCastleSurvivalGainReward`)、0xf8/0xfd(`UPDATE T_ARCA_BATTLE_GUILDMARK_REG SET MarkCnt`)、0xf8/0xfe(`delete T_ARCA_BATTLE_MEMBER_JOIN_INFO`)、0xfd/0x51(`WossPvPRegistrationInfo`)、0xfd/0x52(`WossPvPBattleReward`)、0x12/0x20(`WZ_BombHuntSetSelect`)、0x77/*(`T_LabyrinthLeague*`)；GS `[DevilSquareFinal][GDInsertRewardUser]` |
| ⑦ 退出与回城 | **无**（没有任何 handler 做活动结束 → 传送回原图/清理活动态） | 完全没有 | 【待证】GS shard 内 `MapServerMove` 串（`EventRewardProtocol.cs:31` 已引 `[GremoryCase] MapServerMove User.`）⇒ 原版以 MapServerMove 统一处理跨图/离场 |
| ⑧ 跨服一致性 | DS 只有**跨库读写**能力，无一致性协议：`CBattleCoreHandler.cs:77`、`CDeepDiveHandlers.cs:170`、`CBattleCoreE7Handler.cs:117/126/132`（`[BattleCore].[dbo].T_PetItem_Info` / `EventInventory` 跨库搬表）；GS 只有 INI `IsBattleCoreServer` / `BattleCoreType`（`GameServerConfig.cs:11-12,260-261`） | 仅搬表 SQL | `0xe7/0x02` `INSERT INTO [BattleCore].[dbo].EventInventory SELECT * FROM EventInventory WHERE Name=`；`sub_1401bab20` 的 server-type 门控 1/2/3 ⇒ 原版按"普通服 / BattleCore 服"分派同一 schedule；GS→DS 侧的**定向转发**真值在 `0xFD/0x20`（我们的 `CNotifyServerRelayHandler`，`CDeepDiveHandlers.cs:15-21`：按 req[16..17] ServerCode 在 20 槽位表匹配后转发 20B 定向帧）⇒ 原版 DS 维护 **20 槽 GS 注册表**做定向路由，我们已实现 |
| ⑨ 周期性滚存 / 赛季推进（DS 侧框架） | **只有一处**：`Handlers/LabyrinthSettlement.cs`（303L，非 handler，被 DS 内部调；`:105 DELETE T_LabyrinthLeague`、`:126/:157 UPDATE/INSERT T_LabyrinthLeagueState` 的 Year/Month/Day/Week/LeagueType/LeaguePlayType/**LeagueState** 六元组 ⇒ 我们**已把一个活动的赛季状态机搬进 DS**）+ `CCustomRewardHandler.cs:42-53` 的"存在则不插" | **仅一个活动**（Labyrinth）有滚存；其它活动一律无 | DS 真值把"每日/每周清零"做成**统一的 MainProc 族**：`ds21_strings.json` `[CustomReward][MainProc] Delete All Info [Time:%s]`、`[EventEntryLimit][MainProc] Delete All Info [Time:%s]`、`[Labyrinth][MainProc] Delete All Info [Time:%s]`、`[MainProc][1][Expire Mission Info] %s`、`[MainProc][2][Expire Mission Info][Restore] %s`、`[ImperialGuardianRenewal][MainProc][Play Info][New Day Info]` + `DELETE FROM ImperialGuardianRenewalWeeklyInfo` / `INSERT INTO ImperialGuardianRenewalWeeklyInfo (WeeklyResetDate,MainAttribute)` ⇒ **原版 DS 自身就是一个按日/按周滚存的调度器**，我们完全没有这一层 |

**框架层直答**：没有活动框架。每个活动各自一个 DS handler 壳（19 文件 ≈ 5,419 行），壳与壳之间无共享基类、无注册中心、无生命周期接口；
唯一可称"框架"的两处基础设施是通用分发器 `Handlers/HeadDispatcher.cs` 与 `SendFrameAsDevsAsync` 帧封装（属 D8 协议域，不承载活动语义）。

**但本域确实存在一个被低估的可复用件**：`Handlers/SqlTemplateHandler.cs` + `SqlTemplateRegistry` —— **"head → 三段 SQL（Probe / NoRow / Row）"的通用中继**，
`DataServerHost.cs:401-411` 用它一次性覆盖了 `RankingDuel`(0x3C)、`RankingBloodCastle`(0x3D)、`RankingChaosCastle`(0x3E)、`RankingDevilSquare`(0x3F)、
`RankingIllusionTemple`(0x40)、`DungeonLeagueEventRanking`(0x4A)、`SNSData`(0x4E)、`CustomArenaRanking`(0x55)、`TotalPKCount`(0xE3) 九族，
且**列名/累加语义与原版逐字一致**（对照 `ds21_strings.json` va `0x140095528-0x140095ab0`：如 `UPDATE RankingDuel SET WinScore=WinScore+%d,LoseScore=LoseScore+%d`
↔ 我方 `SqlTemplateHandler.cs:233`；`INSERT INTO DungeonLeagueEventRanking (Rank,Score,Name1..Name7,PlayDate)` ↔ `:205`）。
⇒ 这是本域**唯一"一处实现、多活动复用"的结构**，也是 F1 调度器最该模仿的形态（把"活动 → 帧 → 表"的映射做成数据而不是类）。
它的对位物在原版是 GS 侧的 `CScheduleManager` + 各活动类，**不是** DS 侧（原版 DS 只有 `QueryManager` 型转发），所以这属于我方的一种**结构代偿**，不能当"框架已有"记账。

## 二、B. 逐活动主侧清单

| 活动 | 主侧实现位置 | 完成度 | S21 原版真值 | 备注 |
|---|---|---|---|---|
| ChaosCastle（含 Survival） | `Handlers/CBattleCoreE7Handler.cs`(0xE7/03-07, 414L)、`Handlers/CChaosCastleFinalHandler.cs`(223L)；GS 仅 `MovementProtocol.cs:67-95` | 部分（有 DS 落库/取数 + 一条 GS 走速限制；无状态机、无调度、无发奖动作） | **有**：GS `CChaosCastleSurvival` `shard_010.json:0x1401b5e20`；DS 0xe4/0x00 `ChaosCastleFinal_Ranking`、0xe7/0x04-0x05 `BattleCore*ChaosCastleSurvival*Reward` | FeatureCatalog 把 `CChaosCastle` 与 `CChaosCastleSurvival` 都指向 0xE7（`:35,:48`），旧的独立占位类已删 |
| DevilSquare（含 Final） | `Handlers/CDevilSquareFinalHandler.cs`(81L，`WZ_DevilSquareFinal_RenewPartyRank`)、`Handlers/CDSFGapHandlers.cs:20-49`（`WZ_DevilSquareFinal_CanPartyEnter` 双人报名校验）、`Handlers/SqlTemplateHandler.cs:248-251`（`RankingDevilSquare` SELECT/INSERT/`Score=Score+?`）由 `DataServerHost.cs:404` 挂到 head 0x3F；`DataServerHost.cs:152-153` 另注册 0xFC/03、0xFC/05(`GetFinalPartyList`) | 部分（DS 面比初看厚：报名校验 + 排名累加 + 决赛名单都有；**但无活动本体、无 round 状态、无开启**） | **有**：GS `CDevilSquareFinal` `shard_010.json:0x1401d6bf0/0x1401d6f40`、`CDevilSquareNormal` `0x1401e71a0`、`[DevilSquareNormal][Load] Error Round Overflow room` `0x1401e40e0`、`[DevilSquareFinal][GDInsertRewardUser] Index` `0x1401d7de0`；DS 侧真值 = `reverse-artifacts/analysis_outputs/ds21_strings.json` 里逐字面串 `SELECT Name FROM RankingDevilSquare WHERE Name='%s'` / `INSERT INTO RankingDevilSquare` / `UPDATE RankingDevilSquare SET Score=Score+%d` / `Error WZ_DevilSquareFinal_CanPartyEnter` / `Error WZ_DevilSquareFinal_GetFinalPartyList` + `UPDATE EventEntryLimit SET EntryDevilSquare=%d`(va `0x140098e50`) | 原版有 "Round Overflow room" ⇒ DS/GS 都有**房间回合数**概念，我们完全没有 |
| ITL 幻术神殿 | `Handlers/CITLHandlers.cs`(609L，0xA1..0xAC 十一 sub，11 个 `WZ_ITL_*`) | 部分（DS 侧最全的一个：积分/公会积分/入场次数/排名/锦标赛/发奖标记全有 SQL；无 GS 玩法面） | **有**：GS `IllusionTempleEvent_Renewal` / `IllusionTempleProcess_Renewal` `shard_011.json:0x140226800-0x1402278f0`、`[ IllusionTempleRenewalNpc` `0x140226460` | FeatureCatalog 的 `CIllusionTempleLeagueEvent`/`Process` 指向**不存在的文件**（`:37,:69`） |
| Labyrinth（含赛季结算） | `Handlers/CLabyrinthHandler.cs`(368L)、`Handlers/LabyrinthSettlement.cs`(303L)；GS 仅属性槽 `LabyrinthHelperTime` | 部分（DS 最完整：联赛登记/排名/联盟状态/升降组/清表；GS 侧 0） | **有**：GS `[LabyrinthLeague][SetLeagueReward] Error League Type Unk` `shard_011.json:0x14024ffb0`、`CGReqCheckLabyrinthEntering` `0x140280270`、`aLabyrinthofdim` `0x14024e210`；DS 0x77/00,01,08,09 | `LabyrinthSettlement` 不是 handler，是被 DS 内部调的结算模块（`DELETE T_LabyrinthLeague` + `T_LabyrinthLeagueState` 年/月/日/周状态机） |
| BattleCore（含 0xE7 族） | `Handlers/CBattleCoreHandler.cs`(0xE7/00-01)、`CBattleCoreE7Handler.cs`(03-07)、`GameServerConfig.cs:11-12` | 部分（DS 存储过程全通 + 跨库搬宠物/活动背包；GS 无 BattleCore 服角色逻辑） | **有**：GS `[BattleCore][BattleCoreCheckRegistrerUser][Account` `shard_012.json:0x1402cd0f0`、`CGBattleCoreReqCharacterInfoRecv` `0x140280270`、属性 `BattleCoreRealName`；DS 0xe7/00-07 七条 SP | 我们已把 0xE7/0x00 回帧长度按实测从 56B 修成 24B（`CBattleCoreHandler.cs:37-42`） |
| ArcaBattle（含 0xF8 族） | `Handlers/CArcaBattleHandler.cs`(73L，2 条 SP **已被 0x3E/0x3F 的排名模板覆盖而失效**，见 §九-3)、`CArcaBattleF8Handlers.cs`(1,355L，**20 个 handler 类** `CArcaGuildJoinSelectHandler`…`CArcaAllJoinUserHandler`，22 条 `WZ_ArcaBattle*`，`DataServerHost.cs:449-468` 全挂上，含 5 处跨 GS 广播)；GS 面仅 `CombatPipeline.cs:158` 一条注释 | 部分（DS 面本域最厚；GS 面 0：无状态机、无星期调度、无公会 Buff 生命周期；0xF8 原版 26 个 ArcaBattle sub（`ds_headmap_full.json` 去掉 0x00/0x01 两条 AMSData）我们挂 22 个（20 个 F8 类 + 0xFD/0xFE），未挂的 = 0x3E/0x3F/0xF0（0x39 经实况对拍确认原版零回包，已改挂心跳应答，`DataServerHost.cs:156-157`）） | **有**：GS `ArcaBattleEvent` `shard_009.json:0x14018c7c0`、`[ArcaBattle] ArcaBattle Start` `0x14018fae0`、`Send Play Data` `0x14018f280`、`Error Can Not Find Guild RemoveGuildBuff` `0x14018f490`、`Error DayOfWeek`/`No Schedule Time Data` `0x14018f5d0`；DS 0xF8 族 26 个 sub（`ds_headmap_full.json`）+ `T_ARCA_BATTLE_GUILDMARK_REG`/`T_ARCA_BATTLE_MEMBER_JOIN_INFO` | 原版把 ArcaBattle 挂在 **CScheduleManager 的星期/时段**上并带公会 Buff 生命周期（`[ArcaBattle] Error DayOfWeek`）；我们的报名 SP 因 0x3E/0x3F 被覆盖而**当前永不触发**（§九-3） |
| BombHunt | `Handlers/CBombHuntSetSaveHandler.cs`(61L，0x12/0x21 `WZ_BombHuntSetSave`)、`Handlers/CLoginChainHandlers.cs:646-678`（0x12/0x20 `WZ_BombHuntSetSelect`，`DataServerHost.cs:362` 注册）、`Handlers/SqlTemplateHandler.cs:282/285`（`WZ_BombHuntSetDelete`、`WZ_BombHuntLogSetSave` 已备模板） | 部分（四条原版 SP 我们都有对应：Select/Save 已挂 handler，Delete/LogSetSave 仅在模板登记处未挂 head） | **有**：GS `0x1401adab0-0x1401ae8e0` 六处 `[BombHunt][Error]` 串 + `[BombHunt] Event Start Fali`；DS 四条 `WZ_BombHuntSet{Select,Save,Delete}` + `WZ_BombHuntLogSetSave`（`ds21_strings.json`） | **缺的是玩法本体**：原版 GS 有 `CheckTileState` / `GenerateBomb` / `pCBombHuntInfo` 场地对象 ⇒ 埋雷格子状态机完全没有 |
| Gens 阵营与声望排名 | `Handlers/CGensSubHandlers.cs`(599L，sub 00/01/02/03/04/30)、`CGensRankHandler.cs`(126L)；GS `MapMoveEngine.cs:428` + 属性 `+2372..2392` | 部分（加入/退会/声望 UPDATE/奖励状态/`WZ_GetCharacterGensInfo` 齐；排名榜与周结算缺） | **有**：GS `CGGensSystemInsertRecv` `shard_012.json:0x140280270`、`[DGGensSystemMemberRecv] Invalid Account` `0x1403423f0`、属性 `LoadGens`；DS 0x11/00-04 | DS headmap 0x11/0x01、0x30 无 SQL（原版本就无落库） |
| DeepDive（**命名陷阱：不是活动**） | `Handlers/CDeepDiveHandlers.cs`(289L) | n/a —— 文件名里的"深挖"指**逆向工作的"深挖批"**（自述 `:10` "深挖批（2026-09-15，剩余缺口收尾）：0xFD/20·21、0x17/34、0x18/33、0x0A、0x72"），装的是 `CNotifyServerRelayHandler`(GS 定向转发中继，无 SQL) 等杂项，与游戏内 DeepDive 玩法无关 | **S21 原版无此活动**：`ds21_strings.json` `DeepDive`/`Dive` 0 命中、GS 39 shard `DeepDive` 0 命中 | 因此本行**不进** §六 也不进 §七；只是提醒后续审计员不要按文件名把它当活动 |
| DngPvP 点数 | `Handlers/CDngPvPPointHandler.cs`(93L，0xFD/0x07：SELECT/INSERT/UPDATE `DngPvP`) | 仅 DS 落库（与原版三条 SQL **逐字对齐**：`ds21_strings.json` 的 `SELECT * FROM DngPvP WHERE Account='%s' AND Name='%s'` / `INSERT INTO DngPvP (Account,Name,Point)` / `UPDATE DngPvP SET Point=%d`）；无对战、无排名、无发奖 | **有**：DS headmap 0xfd/0x07；GS 面未定位（DNG = 深渊/Dungeon 侧，本域无 GS 对手文件） | 原版这三条就是我们这个 handler 的全部职责 ⇒ **DS 层等价**，缺的是产生点数的玩法面 |
| WossPvP | `Handlers/CWossPvPHandler.cs`(219L) | 仅 DS 落库（报名查 `WossPvPRegistrationInfo`、奖励查/累加 `WossPvPBattleReward`、战报插 `WossPvPBattleLog`、清空报名）；与原版五条 SQL 逐字同 | **有**：DS headmap 0xfd/0x51、0xfd/0x52 + `ds21_strings.json` 六条 `WossPvP*`（含 `INSERT INTO WossPvPBattleLog (Room,WinnerTeam,TeamNames1,TeamScores1,TeamNames2,TeamScores2,ScoreTeam1,ScoreTeam2,RewardPoint,Date)`） | 3v3 队伍赛：报名 Room、KillCount/Points 累加、双队比分 + `RewardPoint` ⇒ 玩法面 GS 全无；`KillCount+=` 增量式 ⇒ 重复投递会重复加分（无幂等键） |
| Hunting 记录 | `Handlers/CHuntingEtcHandlers.cs`(375L，head 0xBC 的 sub 0x08/0x10/0x13/0x14/0x15，4 条 `WZ_HuntingRecord*`，`DataServerHost.cs:493-496` 注册，另有 `:394` `WZ_HuntingRecordInfoSave`) | 部分（DS 读写删全；GS 采集 0） | **有**：GS `shard_004.json:0x14007b100` = `HuntingRecord_Start`、`0x14007b210` = `HuntingRecord_Process`、`0x14007aee0` = `HuntingRecordReqMapIndex`、`0x14007aff0` = `HuntingRecordWndOpenMapIndex` ⇒ 原版 GS 有**独立的记录生命周期 Start/Process 状态位**（属活动框架里"活动内状态"层）；DS 侧 `WZ_Hunting*` 不在 `ds21_strings.json`（0 命中）⇒ 走的是 headmap 外的 QueryManager 路径【待证】 | FeatureCatalog `CHuntingRecord` 指向不存在的 `CHuntingRecordHandler.cs`（`:33`），实际代码在 `CHuntingEtcHandlers.cs` —— **登记台账与实际文件不一致** |
| （PvP-1）**决斗 Duel / 决斗场** | GS：`GameObject.cs:397-412 CheckDuelWith`（双方 `DuelUser` 互指才成立）、属性槽 `GameObjectProperties.cs:315-319`（`DuelUserReserved`+1376 / `DuelUserRequested`+1380 / `DuelUser`+1384 / `DuelScore`+1388(U8) / `DuelTickCount`+1392）、观战者禁拾取门 `ItemGetGuards.cs:33/46/62-64/76`（`ItemGetGate.DuelSpectator`，接进 `GameServerHost.cs:2940-2946` 的 22B 拒帧）、会话位 `ClientListener.cs:579 IsDuelSpectator`。DS：`SqlTemplateHandler.cs` 的 `RankingDuelProbe/NoRow/Row` 由 `DataServerHost.cs:401` 挂 head 0x3C。**没有**决斗开始/接受/拒绝/结束的协议帧（`GameProtocol.cs`/`CombatPipeline.cs`/`ClientCodeRemap.cs`/`HeadCensus.cs` 对 `Duel` **0 命中**） | **部分**：有决斗的**状态字段 + 两条判定规则**（互指、观战不捡），无帧层入口、无对局流程、无 `DuelScore` 结算 | **有**：DS `SqlTemplateRegistry.RankingDuel`（head 0x3C，对应老季同表 `RankingDuel`）+ GS INI `DuelArenaAnnounceSwitch`(`ida_pseudo/GameServer_pseudo/shard_017.json:0x14044fb10`) ⇒ 原版决斗场有**公告开关**这一玩法侧设施 | 决斗字段/门规则是 GS 面**唯一被真正建模的 PvP 逻辑**（本报告初稿漏判，补此以纠正"PvP 玩法面 = 0"的说法：CC 走速限制 + 决斗互指 + 观战禁拾取 = GS 面 3 处真实玩法逻辑） |
| （PvP-2）**PK 系统 / PkLimit / TotalPKCount** | DS：`Handlers/CPkLimitHandler.cs:10-24`（0xFD/0x30 读 `SELECT PkLimitBlock,PkLimitServerCode FROM Character WHERE AccountID AND Name`，20B 回帧，无行静默）+ `Handlers/CPkLimitWriteHandler.cs`（0x31 写侧）+ `SqlTemplateHandler.cs:223`（0xE3 `UPDATE Character SET TotalPKCount += ? WHERE Name=?`，由 `DataServerHost.cs:412` 注册）。GS：仅 `Viewport.cs:198/1037` 从对象影子内存 +344 读 `pk & 0x0F` 做可见性/PK 等级位 | 部分（读写帧 + 计数累加齐；GS 侧只有"读 PK 等级给视口"，无 PK 判定/惩罚/红名） | **有**：headmap/strings 的 `PkLimitBlock`/`PkLimitServerCode`/`TotalPKCount` 三列 + GS `CCustomArena`/`CustomArenaSwitch`/`CustomArenaDamageRate` | `TotalPKCount`/`PkLimit`/`RankingDuel` 在老季六份**全 0 命中** ⇒ 这两列是 S21 新增（见 §六）；`CPKLimitHandler` 的注释已诚实标注"写侧 0x31 布局与读侧不同" |
| （PvP-3）**CustomArena 自定义竞技场** | DS：`SqlTemplateHandler.cs:218`（`EXEC WZ_CustomArenaRanking ?,?,?,?,?`）由 `DataServerHost.cs:411` 挂 **head 0x55**；GS：**无**（`CustomArena` 在 `S21-GameServer/src` 0 命中，INI 也无对应项） | 仅 DS 一条排名 SP | **有**：GS `CCustomArena` `shard_013.json:0x140329040`、`[Custom Arena` `0x140329e10`、INI 三项 `CustomArenaSwitch`(`shard_016:0x14043b850`)/`CustomArenaDamageRate`(`0x140446410`)/`DuelArenaAnnounceSwitch`；DS `WZ_CustomArenaRanking '%s','%s','%d','%d','%d'` | 老季只有 S13 有 `GameServer/CustomArena.cpp` ⇒ 竞技场是"S13 起出现、S21 配置化"的 lineage |
| （附）**SNSData**（活动/社交记录） | DS：`SqlTemplateHandler` 的 `SNSDataProbe/NoRow/Row` 挂 head 0x4E（`DataServerHost.cs:409`） | 仅 DS 三段模板 | 【待证】原版归属（S13 有 `SNSData` 协议：`DataServerProtocol.cpp:324`/`.h:1073`） | 跨域（D6a 公会 / D7），本域只登记 |
| （附）DungeonLeagueRanking / RuudMoney | `SqlTemplateHandler.cs` `0x4A`（副本联赛排名）、`0xEA`（Ruud 货币） | 仅 DS 模板 | 0x4A 与 §二 的 `CCustomDungeonLeagueEvent`（GS `0x1401c0f30`）同族 | 0xEA 属 D7 |
| （外围）EventInventory / EventChips / SantaClaus / PlayTimeEvent / Anniversary / MuRummy | `Handlers/CEventInventoryHandler.cs`、`CEventInventoryQueryHandler`(0x26/00)、`CEventInventorySaveHandler`(0x26/30)（`DataServerHost.cs:366-367`）、`CEventChipsHandler.cs`、`CEventSantaClausHandler.cs`、`CPlayTimeEvent*`、`CAnniversary*`、`CMuRummy*` | 同族薄壳 | **有**：DS 0x0e/0x01 `EventSantaClaus`、0x10/0x50/0x52/0x54/0x55、0x12/0x00-0x35 MuRummy(GS 侧 `MuRummy` 295 命中)、0xee `T_MU2003_EVENT`、0xe7/0x02 `EventInventory` | 计入"活动区"外围，本域不深挖；MuRummy 与活动共享 0x12 head |


## 三、七侧覆盖矩阵

● = 有同等功能　◐ = 有但形态不同　○ = 确认没有　? = 未找到证据

| 活动 | S9.5 C++ | S12 C++ | S13 MuEmu | S16 Legend | OpenMU | IGCN ChatServer | 我们(S21 重写) | S21 原版 |
|---|---|---|---|---|---|---|---|---|
| 决斗 / 决斗场 | ◐ `DataServer/DSprotocol.cpp:1736`、`.h:348`（DS 转发帧，GS 无 Duel 文件） | ◐ `DSprotocol.cpp:1778`/`.h:360` 同 | ● `DataServerProtocol.cpp:454`/`.h:1084` **且同族有 `RankingDuel`、`CustomArena`(`.h:1093`)、`SNSData`(`.cpp:324`)** | ◐ `Game/ChatHandler.cpp:212`/`.h:137`（决斗走聊天/会话层） | ● `DataModel/Configuration/DuelArea.cs:1`+`DuelConfiguration.cs:1`（**配置化决斗区**，形态不同、职责同） | ○ | ◐ GS 有字段+两条规则，DS 有 `RankingDuel` 模板；**无帧层入口** | ● DS head 0x3C + GS INI `DuelArenaAnnounceSwitch`(`shard_017:0x14044fb10`) |
| PK 系统（PkLimit / TotalPKCount） | ○ 全库 0 命中 | ○ 0 | ○ 0 | ○ 0 | ○ 0（仅 `BotPvpRules.cs` 之类的 PvP 规则，无 PkLimit 列） | ○ | ● DS 读写帧齐（`CPkLimitHandler.cs:10-24` 0xFD/30、`CPkLimitWriteHandler.cs` 0x31、`SqlTemplateHandler.cs:223` 0xE3 `TotalPKCount+=`）；GS 仅 `Viewport.cs:198/1037` 读 +344 的 PK 等级位 | ● `Character.PkLimitBlock`/`PkLimitServerCode`/`TotalPKCount` ⇒ **老季全无、S21 新增，且我们做得比其它活动完整** |
| CustomArena 竞技场 | ○ | ○ | ● `GameServer/CustomArena.cpp`+`DataServerProtocol.h:1093` | ○ | ○ | ○ | ◐ 仅 DS `WZ_CustomArenaRanking`（`SqlTemplateHandler.cs:218` → head 0x55） | ● `shard_013:0x140329040/0x140329e10`、INI `CustomArenaSwitch`(`shard_016:0x14043b850`)/`CustomArenaDamageRate`(`0x140446410`) |
| 事件调度框架 | ◐ `GameServer/EventManagement.cpp`+`Event.cpp`（无 ScheduleManager 文件） | ● `GameServer/GameServer/ScheduleManager.cpp:1`+`EventManagement.cpp` | ● `GameServer/GameServer/ScheduleManager.cpp:1` | ● `Game/EventManager.cpp:1`+`EventCommon.cpp` | ◐ 无 ScheduleManager，用 `GameLogic/PlugIns/PeriodicTasks/*StartPlugIn.cs` + `*GameServerState.cs` 插件周期任务 | ○ 无关服务（ChatServer 只承载聊天/好友，不含活动调度） | **○ 完全没有** | ● `CScheduleManager` `shard_010:0x1401b2ba0/0x1401b6e70/0x1401bab20/0x1401c3a30` |
| ChaosCastle / Final | ● `GameServer/ChaosCastle.cpp`+`ChaosCastleFinal.cpp` | ● 同 | ● `GameServer/ChaosCastle.cpp`（无 Final 文件）◐ | ● `Game/ChaosCastle.cpp`+`ChaosCastleSurvival.cpp` | ● `GameLogic/MiniGames/ChaosCastleContext.cs:30`+`PlugIns/PeriodicTasks/ChaosCastleStartPlugIn.cs` | ○ | ◐ 仅 DS 落库 + GS 走速限制 | ● |
| DevilSquare / Final / Ground | ● `DevilSquare.cpp`+`DevilSquareFinal.cpp`+`DevilSquareGround.cpp` | ● 同 | ● `DevilSquare.cpp`（无 Final/Ground）◐ | ● `Game/DevilSquare.cpp` | ● `MiniGames/DevilSquareContext.cs:20`+`DevilSquareStartPlugIn.cs` | ○ | ◐ 仅 1 条 SP | ● |
| ITL 幻术神殿 | ● `IllusionTemple.cpp`+`IllusionTempleLeagueEvent.cpp`+`LeagueProcess.cpp`+`*_Renewal.cpp` ×2 | ● 同五件齐全 | ● `IllusionTemple.cpp`（无 ITL/League 分件）◐ | ● `Game/IllusionTemple.cpp` | ◐ 只有 `PlayerActions/Craftings/IllusionTempleTicketCrafting.cs`（门票合成，无神殿玩法） | ○ | ◐ 11 个 `WZ_ITL_*` DS 面，无 GS | ● `shard_011:0x140226460-0x1402278f0` |
| Labyrinth | ○ 关键字 0 命中（16211 文件扫描） | ○ 0 命中 | ● `GameServer/Labyrinth.cpp`+`LabyrinthInfo.cpp`+`LabyrinthMission.cpp`+`DataServer/LabyrinthDBSet.cpp` | ● `Game/LabyrinthDimensions.cpp` | ○ 0 命中 | ○ | ◐ 仅 DS（含赛季结算模块） | ● `shard_011:0x14024e210/0x14024ffb0`、DS 0x77 |
| BattleCore / MonitorEvent | ? `BattleCore` 7 命中，均在 `DataServer/DSprotocol.cpp:570`；GS 无 `BattleCore*` 文件 | ? `BattleCore` 10 命中，`DSprotocol.cpp:571`；无 GS 文件 | ◐ 仅 `GameServer/ServerInfo.cpp:292`（服务器类型开关），无 `CBattleCore.cpp` | ○ 0 命中 | ○ 0 命中 | ○ | ◐ DS 七 SP + INI 两开关 | ● `shard_012:0x1402cd0f0`、DS 0xe7/00-07 |
| ArcaBattle | ● `GameServer/ArcaBattle.cpp` | ● `GameServer/Eventos/ArcaBattle/ArcaBattle.cpp` | ● GS+DS 双件 `ArcaBattle.cpp` | ◐ `Game/ArkaWar.cpp:727`（拼写 ArkaWar，职责同） | ○ 0 命中 | ○ | ◐ 仅 DS 22 条 SP | ● `shard_009:0x14018c7c0-0x14018fd20` |
| BombHunt | ○ 0 命中 | ○ 0 命中 | ● `GameServer/CBombHuntMng.cpp`+`CBombHuntInfo.cpp`+`DataServer/CBombHuntDBSet.cpp` | ◐ `Game/MiniBomb.cpp`（小游戏化的埋雷，命名不同） | ○ | ○ | ◐ 仅 1 条写 SP | ● `shard_009:0x1401adab0-0x1401ae8e0` |
| Gens 阵营/声望 | ● `GameServer/GensSystem.cpp`+`GensSystemProtocol.h`+`DataServer/GensSystemProtocol.h` | ● 同 | ● GS+DS `GensSystem.cpp` | ◐ `Common/ServerLinkPacket.h:849`（只有协议面） | ○ `Gens` 仅命中 `QuestReward.cs:65`（奖励类型枚举） | ○ | ◐ DS 六 sub + GS 属性槽/地图门禁 | ● `shard_012:0x140280270`、`shard_014:0x1403423f0`、DS 0x11 |
| DeepDive（**非活动，命名陷阱**） | ○ | ○ | ○ | ○ | ○ | ○ | — 文件 `CDeepDiveHandlers.cs` 是"剩余缺口深挖批"杂项（GS 定向转发中继等），不是玩法 | ○ `ds21_strings`+GS 39 shard 全 0 命中 ⇒ 原版无此活动 |
| Soccer / 攻城球赛（S16） | ○ | ○ | ○ | ● `Game/BattleSoccer.cpp:483` | ○ | ○ | ○ | ? GS `Soccer` 5 命中，未配对判定 |
| 怪物攻城族（Attack/Ring/XMas/Bonus Event） | ● 四件 | ● `Eventos/AttackEvent/` | ◐ | ◐（`Christmas` 有载体） | ○ | ○ | ○ | ◐ `Eledorado`/`RingAttack`/`BonusEvent` 0 命中；`Christmas` 18 命中（改由 DS 0x0e/0x01 `EventSantaClaus` 承载，`DataServerHost.cs:132` 我们已实装） |
| DngPvP 点数 | ○ | ○ | ○ | ○ | ○ | ○ | ◐ 仅点数读写 | ● DS 0xfd/0x07 |
| WossPvP | ○ | ○ | ○ | ○ | ○ | ○ | ◐ 仅 DS 落库 | ● DS 0xfd/0x51、0x52 |
| Hunting 记录 | ○ | ○ | ● `GameServer/HuntingGrounds.cpp`+`DataServer/HuntingRecord.cpp` | ● `Game/HuntingRecord.cpp` | ○ | ○ | ◐ 仅 DS 4 SP | ? 待证 |
| MuRummy | ● `GameServer/MuRummyMng.cpp`+`MuRummyInfo.cpp` | ● 同 | ● GS+DS `MuRummy.cpp` | ○ | ○ | ○ | ● `CMuRummyMngHandler.cs`（同族薄壳）| ● DS 0x12/0x00-0x35 |
| CustomArena / 决斗场 | ○ | ○ | ● `GameServer/CustomArena.cpp` | ◐ `Game/BattleSoccer.cpp:483` 含 Arena 串 | ◐ `PlayerActions/Duel`（决斗） | ○ | ○ | ● `shard_013:0x140329040`、`0x140329e10`、INI `CustomArenaSwitch/DuelArenaAnnounceSwitch` |
| CustomDungeonLeagueEvent | ○ | ○ | ○ | ○ | ○ | ○ | ○（FeatureCatalog `:79` 仅登记，文件不存在） | ● `shard_010:0x1401c0f30/0x1401c4860/0x1401c4bb0` |
| BloodCastle | ● `GameServer/BloodCastle.cpp` | ● `Eventos/BloodCastle/BloodCastle.cpp` | ● | ● `Game/BloodCastle.cpp`+`BloodCastleDef.h`+`ai_blood_castle.cpp` | ● `MiniGames/BloodCastleContext.cs:25`+`PlugIns/PeriodicTasks/BloodCastleStartPlugIn.cs` | ○ | ◐ 仅 DS 排名模板（`DataServerHost.cs:402` head 0x3D → `SqlTemplateHandler.cs:236-240` `RankingBloodCastle` SELECT/INSERT/`Score=Score+?`）+ `CEventEntryLimitHandler.cs:38` 的 `EntryBloodCastle` 列；**GS 面 0** | ● `shard_013:0x1402cf0c0-0x1402d20a0` CBloodCastle（多处引用 `CScheduleManager`，见 §一①） |

## 四、【缺口】老季有 + S21 原版有 + 我们没做/半成品

（影响从大到小；**先框架缺口，后活动缺口**）

### 框架缺口

**F1 · 活动调度器（CScheduleManager 等价物）**
- 功能：一张可注册的 schedule 表（年/月/日/时/分/秒/**DayOfWeek**），由一个 tick 循环算出"下一次开启时刻"，按服务器类型门控，向各活动派发 Open。
- 影响：本域所有活动都因此"永远开不起来"——DS 侧的落库/取数只能被动等 GS 发帧，而 GS 不发。
- 该在哪补：`S21-GameServer/src/`（新建活动调度单元，挂到 `GameServerHost.cs:4210` 那一族 `PeriodicTimer` 旁边）+ `GameServerConfig.cs` 增加每个活动的开关/时段；DS 侧另需 `MainProc` 族（见 F4）。
- 老季参考（≥2 季）：**S13** `emulador-muemu-s13/source-files/GameServer/GameServer/ScheduleManager.cpp:16/32/74/153`（`GetSchedule(CTime*)` / `AddSchedule(Year,Month,Day,Hour,Minute,Second,DayOfWeek)` / `AdjustSchedule` / `AdjustScheduleDayOfWeek`）；**S12** `Sources S12/GameServer/GameServer/ScheduleManager.cpp`（同名同职责）；**S16** `参考-S16-Legend/Game/EventManager.cpp:208/278/311`（`CEventMgr::Update()` / `UpdateSeason()` / `Start(uint8 event_id, uint32 duration, int32 notify, uint32 invasion)` + `switch(event_id)` 分派 `EVENT_BLOOD_CASTLE/EVENT_DEVIL_SQUARE/EVENT_CHAOS_CASTLE/EVENT_ILLUSION_TEMPLE/EVENT_INVASION/EVENT_CRYWOLF`）；**OpenMU** `参考-OpenMU/src/GameLogic/PlugIns/PeriodicTasks/{BloodCastle,ChaosCastle,DevilSquare}StartPlugIn.cs` + 各自 `*GameServerState.cs`（插件 + 周期任务，形态不同、职责同）。
- S21 原版真值：`ida_pseudo/GameServer_pseudo/shard_010.json` `0x1401b2ba0` / `0x1401b6e70` / `0x1401bab20` / `0x1401c3a30`（三处 `CScheduleManager::vftable` + 50 槽表 + `time64()` 求最小下次时刻 + 全局向量 `qword_14089DD68/DD70` + `sub_1401BB000()` 的 1/2/3 服务器类型门控）；被引用方 = 12+ 个活动函数（`shard_013:0x1402d0610` CBloodCastle、`0x140329c50` CCustomArena、`shard_010:0x1401b5e20` CChaosCastleSurvival、`0x1401c3a30` CCustomDungeonLeagueEvent 等）；串 `aSchedule`(`0x14018c7c0`)、`[ArcaBattle] No Schedule Time Data`(`0x14018f5d0`)。
- 补实现要点：①一张 `ScheduleEntry{Year..Second,DayOfWeek,ServerTypeFlags}` 表 + `AddSchedule/AdjustSchedule` 语义；②从 `.dat/xml` 装载（原版串 `aChaosCastleSur` `0x1401b6260`）；③按 DayOfWeek 与时间窗算"下一开启"；④一个 tick 循环把 `Open/Notify/Close` 广播给活动；⑤按 `IsBattleCoreServer`/`BattleCoreType`（`GameServerConfig.cs:11-12`）门控，与原版的 1/2/3 分派对齐。

**F2 · 活动生命周期状态机 + 公共基类（EventCommonMgr 等价物）**
- 功能：NONE→NOTIFY→OPEN→PLAYING→PLAYEND→(RESET) 的统一状态枚举 + 每状态的 `SetState_X` / `ProcState_X`，活动只填业务。
- 影响：没有状态 ⇒ 没有"进行中/已结束"判定 ⇒ 入场校验、计时、发奖、回城全部无处挂载。
- 该在哪补：`S21-GameServer/src/`（新建 `EventCommonMgr` 式基类；`GameObjectProperties.cs:423 ChaosCastleInterfaceState`、`:393 LabyrinthHelperTime`、`:314 ChaosCastleBlowTime` 这些**已建模的字段偏移就是状态机的落点**）。
- 老季参考：**S16** `Game/EventCommon.h`+`Game/ChaosCastleSurvival.cpp:9`（`ChaosCastleSurvivalMgr(...): EventCommonMgr(MAX_CHAOS_CASTLE_SURVIVAL_STAGE)`，`:127 Start(duration,notify)` / `:139 StartGround(duration)` / `:149 Update()` / `:154/:163/:171/:181 SetState_None/Notify/Open/Playing` / `:190 ProcState_None`）；**S13** `GameServer/ArcaBattle.cpp:25-…`（`Init()`→`SetState(AB_STATE_BLANK)`，`MainProc()` 内 `switch(m_State)` 列 `AB_STATE_BLANK/EMPTY/SIGN1/SIGN2/READY/PARTY`）；**S9.5** `GameServer/ChaosCastle.cpp:30/53-75`（`m_iCC_STATE` = `CC_STATE_NONE/CLOSED/PLAYING/PLAYEND` + `Run()` + `ProcState_Closed`/`ProcState_PlayEnd`）。
- S21 原版真值：GS 侧各活动类各自带状态（`CDevilSquareNormal` `0x1401e71a0` + `[DevilSquareNormal][Load] Error Round Overflow room` `0x1401e40e0`；`[BombHunt] Event Start Fali` `0x1401ae650`；`[ArcaBattle] ArcaBattle Start` `0x14018fae0`；`HuntingRecord_Start` `0x14007b100` / `HuntingRecord_Process` `0x14007b210`）。

**F3 · 入场限次的"写回 + 校验 + 每日清零"**（`CEventEntryLimit` 只做了读）
- 影响：所有活动的"今天还能进几次"无法生效；玩家可无限入场。
- 该在哪补：DS 新建 0xEC 写支（原版按 EventType 分派的统一 `GDEventEntryLimitSaveRecv`）+ 把 9 列读全；GS 侧 `GameObjectProperties.cs:569 loadEventEntryLimit` 的载入与拦截。
- 老季参考：**S13** `GameServer/DoubleGoer.cpp`（连开/双倍入场次数玩法）；**S16** `Game/EventCommon.h:222` `DoubleGoer` + `Game/EventManager.cpp:176 LoadEventEnterCount()` / `:142 LoadEventLevel()`（**集中式入场次数/等级门表**）。
- S21 原版真值：见 §一③（`ds21_strings.json` va `0x140098cb0` 九列 INSERT、`0x140098db0..0x140098fe0` 八条按活动分列的 UPDATE、`0x140099030` `[GDEventEntryLimitSaveRecv] EventType Unk [EventType:%d][Count:%d][Name:%s]`、`0x140098b20/b40` 每日 `DELETE FROM EventEntryLimit`）。
- 补实现要点：①一个 `(EventType → 列名)` 的写回映射（8 个 EventType）；②未知 EventType 回原错误串；③`INSERT ... (9 列)` 建行；④每日 0 点 `DELETE`（属 F4）。

**F4 · DS 侧 `MainProc` 周期滚存族**（每日/每周把活动态清零或推进）
- 影响：活动数据永不过期；跨天/跨周状态（限次、每周奖池、联赛赛季）会无限累积。
- 该在哪补：`S21-DataServer/src/DataServerHost.cs`（新增一个 `PeriodicTimer` 循环，仿已有的 `:660/:677`）+ 各活动的 `Delete All Info`。
- 老季参考：**S16** `Game/EventManager.cpp:278 UpdateSeason()`（赛季推进集中在一处）；**S13** `DataServer/DataServer/LabyrinthDBSet.cpp` + `GameServer/ScheduleManager.cpp`。
- S21 原版真值：`ds21_strings.json` `[CustomReward][MainProc] Delete All Info [Time:%s]`、`[EventEntryLimit][MainProc] ...`、`[Labyrinth][MainProc] ...`、`[MainProc][1][Expire Mission Info] %s`、`[MainProc][2][Expire Mission Info][Restore] %s`、`[ImperialGuardianRenewal][MainProc][Play Info][New Day Info] [%s][MainAttr:%d]`、`DELETE FROM ImperialGuardianRenewalWeeklyInfo`。
- 补实现要点：把 `LabyrinthSettlement.cs` 的做法抽成一个"按 Time 判重、逐活动清表"的滚存调度；`CCustomRewardHandler.cs:42-53` 的幂等需要它才有意义（否则第二天不再建行）。

**F5 · 发奖的"副作用执行"缺失（只落库，不发东西/不广播/不改所有权）**
- 影响：`ChaosCastleFinal_Save`、`WZ_ITL_UserRewardRenew`、`BattleCoreSet*GainReward`、`WossPvPBattleReward` 都写了标记，但**没有任何一条路径把奖励物品真正给到玩家**；唯一有广播能力的是 ArcaBattle 族的 `BroadcastDevsFrameAsync`（`DataServerHost.cs:453/456/457/459/460`）与 `CGensRankDeleteHandler`/`CGensContributionHandler`(`:193/:194`)。
- 该在哪补：GS 侧（发奖走物品/背包通道，属 D2 域接口）+ DS 侧幂等键。
- 老季参考：**S12** `Eventos/ArcaBattle/ArcaBattle.cpp:185/196/233/249/273/286/298`（`WinGuildMemberAddBuff` / `GiveRewardBuffWinningGuild` / `ReqRemoveRewardGuildBuff` / `DGAnsRemoveRewardBuff` / `DGAnsRemoveAllRewardBuff` / `RemoveRewardBuff` ⇒ 发奖 = 加/撤公会 Buff，且有 DS 回执）；**S9.5** `GameServer/ChaosCastle.cpp:74 ProcState_PlayEnd` + `ChaosCastleFinal.cpp:93 ProcState_PlayEnd`。
- S21 原版真值：GS `[DevilSquareFinal][GDInsertRewardUser] Index` `0x1401d7de0`、DS `T_LabyrinthLeagueReward` 的 `SELECT ... WHERE RewardState=0` + `UPDATE ... SET RewardState=1 WHERE RewardState=0`（`ds21_strings.json` va `0x14009bd60/0x14009bdd0`）= **领奖幂等键**；我们的 `LabyrinthSettlement.cs:276` 只有 `INSERT INTO T_LabyrinthLeagueReward(...RewardState...)`，**没有 RewardState=0→1 的领用支**。

### 活动缺口（按影响）

| # | 活动 | 缺什么 | S21 原版真值 | 老季参考（≥2 季） |
|---|---|---|---|---|
| A1 | **ChaosCastle / Survival / Final** | GS 状态机、开启时段、回合人数、`ProcState_PlayEnd` 发奖；DS 侧缺 `BattleCoreGetChaosCastleReward`/`BattleCoreSetChaosCastleGainReward`（非 Survival 那一支）与 `RankingChaosCastle` 挂载 | GS `CChaosCastleSurvival` `0x1401b5e20`；DS `va 0x140097c80/0x140097cc0` 族（`BattleCoreGetChaosCastleReward '%s','%s',%d`、`BattleCoreSetChaosCastleGainReward`）+ `va 0x140098c00` 区 `RankingChaosCastle` | S9.5 `ChaosCastle.cpp:53-107`(Run/SetState)、`ChaosCastleFinal.cpp:74-109`(SetOpenTodaySchedule)；S16 `ChaosCastle.cpp:92`+`ChaosCastleSurvival.cpp` 全类；S12 `ChaosCastle.cpp`/`ChaosCastleFinal.cpp` |
| A2 | **DevilSquare（Normal/Regular）** | 只有 Final 的报名校验 + 排名累加模板；**普通恶魔广场本体（回合、房间、门票、等级门）全无** | GS `CDevilSquareNormal` `0x1401e71a0` + `0x1401e40e0`（`[DevilSquareNormal][Load] Error Round Overflow room`）；DS `RankingDevilSquare` 三条 + `UPDATE EventEntryLimit SET EntryDevilSquare` | S9.5 `DevilSquare.cpp:34-35`（`m_iCloseTime=2`/`m_iOpenTime=2`）；S16 `Game/DevilSquare.cpp`；OpenMU `MiniGames/DevilSquareContext.cs`+`DevilSquareStartPlugIn.cs` |
| A3 | **ArcaBattle**（GS 玩法面） | DS 22 个 handler 已齐（**本域 DS 面最全**），缺：GS 侧 `MainProc` 状态机（BLANK/EMPTY/SIGN1/SIGN2/READY/PARTY）、星期时段调度、胜方公会 Buff 生命周期 | GS `ArcaBattleEvent` `0x14018c7c0`、`[ArcaBattle] ArcaBattle Start` `0x14018fae0`、`Send Play Data` `0x14018f280`、`Error Can Not Find Guild RemoveGuildBuff` `0x14018f490`、`Error DayOfWeek`/`No Schedule Time Data` `0x14018f5d0` | **S13** `GameServer/ArcaBattle.cpp:25-190` + `DataServer/ArcaBattle.cpp:22/27`；**S12** `Eventos/ArcaBattle/ArcaBattle.cpp` 全 4,375 行；S9.5 `GameServer/ArcaBattle.cpp`；S16 `Game/ArkaWar.cpp` |
| A4 | **ITL 幻术神殿** | DS 11 sub 齐（0xFB/A1..AC，`DataServerHost.cs:472-482`），缺 GS 侧神殿本体（回合、PvP 积分、变身/惩罚、锦标赛对阵推进） | GS `IllusionTempleEvent_Renewal`/`IllusionTempleProcess_Renewal` `shard_011.json:0x140227870/0x1402278f0`、`[ IllusionTempleRenewalNpc` `0x140226460` | S9.5 `IllusionTempleLeagueEvent.cpp`+`LeagueProcess.cpp`+`*_Renewal.cpp`；S12 同五件；S16 `Game/IllusionTemple.cpp` |
| A5 | **Labyrinth** | DS 侧最完整（含赛季状态机与结算），缺 GS 玩法面（进入校验 `CGReqCheckLabyrinthEntering`、楼层/格子、`SetLeagueReward` 按 LeagueType 发奖）；领奖幂等支缺 | GS `[LabyrinthLeague][SetLeagueReward] Error League Type Unk` `0x14024ffb0`、`CGReqCheckLabyrinthEntering` `0x140280270`、`aLabyrinthofdim` `0x14024e210`；DS `RewardState=0→1` | S13 `GameServer/Labyrinth.cpp`+`LabyrinthInfo.cpp`+`LabyrinthMission.cpp`+`DataServer/LabyrinthDBSet.cpp`；S16 `Game/LabyrinthDimensions.cpp`+`ai_labyrinth_of_dimensions.cpp` |
| A6 | **BombHunt** | DS 四条 SP 中 `WZ_BombHuntSetDelete`/`WZ_BombHuntLogSetSave` 只登记未挂 head；GS 场地（`CheckTileState`/`GenerateBomb`/`pCBombHuntInfo`）与 `Event Start` 全缺 | GS `shard_009:0x1401adab0/0x1401adca0/0x1401adf80/0x1401ae100/0x1401ae650/0x1401ae8e0`；DS `va 0x14008f...` `WZ_BombHuntSetDelete`/`WZ_BombHuntLogSetSave` | S13 `GameServer/CBombHuntMng.cpp`+`CBombHuntInfo.cpp`+`DataServer/CBombHuntDBSet.cpp`；S16 `Game/MiniBomb.cpp` |
| A7 | **Gens 排名/周奖** | DS 六 sub 齐，缺 `Rank/Status`（`Gens_Reward`）的**发放动作**与排名榜刷新；GS 侧只有 `GensFamily` 地图门禁 | DS 0x11/0x04 `SELECT Rank,Status FROM Gens_Reward`；GS `CGGensSystemInsertRecv` `0x140280270`、`[DGGensSystemMemberRecv] Invalid Account` `0x1403423f0` | S9.5/S12 `GensSystem.cpp`+`GensSystemProtocol.h`(GS+DS)；S13 `GensSystem.cpp`(GS+DS) |
| A8 | **WossPvP / DngPvP** | 只有 DS 落库，3v3 报名/开打/计分/发 `RewardPoint` 的玩法面与调度全无；`KillCount+=` 无幂等键 | DS `WossPvPRegistrationInfo`/`WossPvPBattleReward`/`WossPvPBattleLog(Room,WinnerTeam,TeamNames1/2,TeamScores1/2,ScoreTeam1/2,RewardPoint)`、`DELETE FROM WossPvPRegistrationInfo`；`DngPvP(Account,Name,Point)` | **老季六份全无**（见 §六）⇒ 这两条不是"老季有而我們缺"，是"S21 新增且我们只做了一半" |

## 五、Top 3 深挖

### 5.1 ArcaBattle（亚卡战场 / 公会争夺战）—— DS 面 90 分、GS 面 0 分

**状态机（原版真值）**：GS 类 `ArcaBattleEvent` `ida_pseudo/GameServer_pseudo/shard_009.json:0x14018c7c0`；调度数据来自 `CScheduleManager`（同 shard 内的 `aSchedule` 串），校验链 =
①`[ArcaBattle] No Schedule Time Data`(`0x14018f5d0`) ⇒ 无排期则不开；
②`[ArcaBattle] Error DayOfWeek`(`0x14018f5d0` 同函数) ⇒ 星期门；
③`[ArcaBattle] ArcaBattle Start`(`0x14018fae0`) ⇒ 开启；
④`[ArcaBattle] Send Play Data`(`0x14018f280`) ⇒ 进行中向参与者推战况；
⑤`[ArcaBattle] Error Can Not Find Guild RemoveGuildBuff`(`0x14018f490`) ⇒ 结算撤 Buff 时公会已解散的兜底。
**校验**：资格 = 战盟报名（`T_ARCA_BATTLE_GUILDMARK_REG`、`T_ARCA_BATTLE_MEMBER_JOIN_INFO`）；人数 = `WZ_ArcaBattleAllJoinUserSelect Count %d`；等级/公会归属在 GS 内存。
**副作用**：胜方写入 `WZ_ArcaBattleWinGuildInsert ...,100`（我们的 `CArcaBattleF8Handlers.cs:416`，那个硬编码 `100` = 胜率/积分常量）；`UPDATE T_ARCA_BATTLE_GUILDMARK_REG SET MarkCnt`（DS 0xf8/0xfd）；`delete T_ARCA_BATTLE_MEMBER_JOIN_INFO`（DS 0xf8/0xfe，全服清空）；跨 GS 广播（我们已用 `BroadcastDevsFrameAsync` 挂 0xF8/38、41、43、47、4B）。
**我们做到哪层**：**有 DS 落库 + 有广播，无 GS 状态机、无调度、无 Buff 生命周期**。0xF8 族原版 26 个 sub，我们注册 20 个，未挂的 = 0x3E、0x3F、0xF0（对照 `ds_headmap_full.json` 0xf8 清单）。
**老季参考**：S13（GS `ArcaBattle.cpp:25-190` 六态状态机 + `Load(path)` 读 `m_ArcaBattleStartTime` + DS `ArcaBattle.cpp:22/27` 两个 RegisterRecv）；S12（`Eventos/ArcaBattle/ArcaBattle.cpp` 4,375 行，`:81 GetBootyRewardItem` 战利品表、`:141 SendArcaBattlePlayInfo`、`:185-298` 公会 Buff 加/撤 6 个函数）；S9.5（`GameServer/ArcaBattle.cpp`）；S16（`Game/ArkaWar.cpp:727`，命名不同、职责同）。
**补实现要点**：①按 F1/F2 落地 `AB_STATE_*` 六态与 `MainProc()`；②把 `.dat` 排期（星期 + 时段）接进 schedule 表；③胜方 Buff 的加/撤必须带 DS 回执与"公会已解散"兜底；④`delete T_ARCA_BATTLE_MEMBER_JOIN_INFO` 这类全表清只能由状态机的 RESET 边触发，不能由帧触发。

### 5.2 ChaosCastle（含 Survival + Final + BattleCore 耦合）—— 三代形态最一致，我们只差"活体"

**状态机（老季三季同构）**：
- S9.5 `zSources/GameServer/ChaosCastle.cpp:30` `m_iCC_STATE=CC_STATE_NONE` → `:53 Run()` 逐房间 `switch`：`CC_STATE_NONE`(`:62`) / `CC_STATE_CLOSED`(`:66`→`ProcState_Closed(i)`) / `CC_STATE_PLAYING`(`:70`) / `CC_STATE_PLAYEND`(`:74`→`ProcState_PlayEnd(i)`)；`:94/:99 SetState(i, ...)` ⇒ **多房间并行、各自一个状态槽**。
- S9.5 `ChaosCastleFinal.cpp:74 Run()`、`:87 ProcState_Closed()`、`:93 ProcState_PlayEnd()`、`:108 SetOpenTodaySchedule()` ⇒ 决赛走"**当天排期表**"；`:213 m_iCCF_TIME_MIN_OPEN`、`:247 for(eventschedule.child("Start"))` ⇒ 排期来自 XML 的 Start 节点集合。
- S16 `Game/ChaosCastleSurvival.cpp:9` 继承 `EventCommonMgr(MAX_CHAOS_CASTLE_SURVIVAL_STAGE)` ⇒ **生存模式按"关卡/阶段数"建模**；`:33 LoadChaosCastleSetting()` 三段 `switch(section)`(0/1/2)；`:127 Start(duration,notify)`→`EventCommonMgr::Start`；`:139 StartGround(duration)`；`:149 Update()`；`:154/:163/:171/:181 SetState_None/Notify/Open/Playing`（`:173` Open 时同时 `GetGround()->SetState_Open()` ⇒ **管理器状态 + 场地状态两层联动**）。
**校验**：入场 = 等级门 + 门票 + 限次（S16 `EventManager.cpp:142 LoadEventLevel()`/`:176 LoadEventEnterCount()`；S21 `EventEntryLimit.EntryChaosCastle`）；人数/房间 = 原版 GS `Round Overflow room` 类兄弟串（DevilSquare）⇒ CC 同构。
**发奖副作用**：S21 走 BattleCore 服代发 —— DS `EXEC BattleCoreGetChaosCastleSurvivalReward`/`BattleCoreSetChaosCastleSurvivalGainReward`（headmap 0xe7/0x04、0x05）+ 非 Survival 支 `BattleCoreGetChaosCastleReward`/`BattleCoreSetChaosCastleGainReward`（`ds21_strings.json`）；决赛 = `ChaosCastleFinal_Save/GetPermission/Renew` + `BattleCoreSetChaosCastleSurvivalReward`/`BattleCoreSetChaosCastleReward`（headmap 0xe4/0x01-0x05，我们 `CChaosCastleFinalHandler.cs:130/153/181/197/215` 全挂上了）。
**我们做到哪层**：**DS 落库几乎齐**（0xE7/03-07 + 0xE4/00-05），**GS 面只有 `MovementProtocol.cs:79-95` 的一条走速限制**（CC 图号集合 18/20/23/53/97… + 0x3E8ms `ChaosCastleBlowTime` 判定，`GameServerHost.cs:1127-1128` 已接入移动管线）——即"**在 CC 里不许快走**"这一条真做了，**开不开、谁进、怎么结算一律没有**。
**补实现要点**：①按 S16 的两层状态（Mgr state + Ground state）建 CC 管理器，房间号 = 图号集合复用 `MovementProtocol.IsChaosCastleMap`；②多房间状态槽对应原版 `m_iCC_STATE[i]`；③排期接 F1；④发奖经 BattleCore 服 ⇒ 必须先有 F1 的服务器类型门控（`sub_1401BB000` 1/2/3）与 INI `IsBattleCoreServer`/`BattleCoreType`；⑤`RankingChaosCastle` 模板已备（`SqlTemplateHandler.cs:242-245`）但挂在 head 0x3E —— **与 `CArcaBattleHandler(0x3E)` 重复注册（`DataServerHost.cs:150` vs `:403`），补前须先复核哪个赢**。

### 5.3 DevilSquare —— 最薄的一个，且"普通场 + 决赛场"双形态

**状态机（老季）**：S9.5 `GameServer/DevilSquare.cpp:34-35`（`m_iCloseTime=2; m_iOpenTime=2;` ⇒ **开/闭时长以分钟常量化**，`:86 Init()`）；S9.5 另有 `DevilSquareGround.cpp`（**地面/场地层**）与 `DevilSquareFinal.cpp`（**决赛层**）⇒ 三代同名三件（S12 亦然）；S16 `Game/DevilSquare.cpp` + `Game/DevilSquareDef.h`；OpenMU `MiniGames/DevilSquareContext.cs:20` + `PlugIns/PeriodicTasks/DevilSquareStartPlugIn.cs`（配置化：门票等级/时长/怪物组）+ `GameServerState`。
**校验**：门票 + 等级门 + 限次（S21 `UPDATE EventEntryLimit SET EntryDevilSquare=%d`）+ **双人组队可入场**（S21 DS `EXEC WZ_DevilSquareFinal_CanPartyEnter acct1,name1,acct2,name2,?` ⇒ 我们的 `CDSFGapHandlers.cs:49` 已实现，五个参数逐字对齐）+ **决赛名单**（`WZ_DevilSquareFinal_GetFinalPartyList`，我们 `DataServerHost.cs:153` 挂 0xFC/05、按原版 12B 回帧）。
**发奖副作用**：`RankingDevilSquare SET Score=Score+%d`（DS）；GS `[DevilSquareFinal][GDInsertRewardUser] Index` ⇒ **把获奖者插回 DS**；`[DevilSquareNormal][Load] Error Round Overflow room` ⇒ 回合数溢出保护（房间数上限）。
**我们做到哪层**：**仅 DS 帧 + 单条 SP**（`CDevilSquareFinalHandler.cs:47` `WZ_DevilSquareFinal_RenewPartyRank`）+ 上述两条 gap handler + 未挂载的排名模板 ⇒ **普通恶魔广场本体完全没有**（S21 原版有 `CDevilSquareNormal` 独立类）。
**补实现要点**：这是"最小可验证"的一个 —— 先做 Normal 的 open/close（复用 F1 的时段 + `m_iOpenTime/m_iCloseTime` 两常量），入场走 F3 的限次写回，结束后把 `Score` 加到 `RankingDevilSquare`，即可让 0x3F 模板有真实调用方。

## 六、【S21 新增】老季六份全无、S21 有

关键字检索 = 对每季的 `.cpp/.h/.cs/.hpp` 全文扫（排除 `Library/boost`、`Dependencies`）。

| 条目 | 我们 | S9.5 | S12 | S13 | S16 | OpenMU | S21 原版真值 |
|---|---|---|---|---|---|---|---|
| **WossPvP**（3v3 房间 PvP） | ◐ 仅 DS | ○ 全库 `WossPvP` 0 命中 | ○ 0 命中 | ○ 0 命中 | ○ 0 命中 | ○ 0 命中 | DS `WossPvPRegistrationInfo`/`WossPvPBattleReward`/`WossPvPBattleLog`（headmap 0xfd/0x51、0x52）⇒ **确认新增** |
| **DngPvP**（点数 PvP） | ◐ 仅 DS | ○ 0 命中 | ○ | ○ | ○ | ○ | DS `DngPvP(Account,Name,Point)` 三条（headmap 0xfd/0x07）⇒ **确认新增** |
| **CustomDungeonLeagueEvent** | ○ 仅 FeatureCatalog 登记（`:79`，文件不存在） | ○ | ○ | ○ | ○ | ○ | GS `shard_010.json:0x1401c0f30/0x1401c4860/0x1401c4bb0`，且其 `0x1401c3a30` **自己就是 `CScheduleManager::vftable` 的第二实例** ⇒ 自定义副本联赛是 S21 的通用容器（**Labyrinth/ITL 都以 "League" 形态挂在它旁边**） |
| **BattleCore 专用服架构** | ◐ INI 两开关 + DS 跨库搬表 | ◐？`BattleCore` 只命中 `DataServer/DSprotocol.cpp:570`/`.h:4212`（协议枚举，无 GS 文件） | ◐ 同（`DSprotocol.cpp:571`/`.h:4334`） | ◐ `ServerInfo.cpp:292` + `UnityBattleField.cpp:22`（服务器类型位） | ○ 0 命中 | ○ 0 命中 | GS `shard_012:0x14018f... ` `CGBattleCoreReqCharacterInfoRecv`(`0x140280270`)、`[BattleCore][BattleCoreCheckRegistrerUser][Account`(`0x1402cd0f0`)、DS `INSERT INTO [BattleCore].[dbo].EventInventory ...` ⇒ **老季只有协议位/开关，没有"把玩家连同背包迁到 BattleCore 服"的完整机制** ⇒ 判 **◐→●（S21 才成为独立服）** |
| **EventEntryLimit 统一限次表** | ◐ 只读 | ○ 全库 0 命中 | ○ 0 | ○ 0 | ○ 0 | ○ 0 | 见 §一③ ⇒ 老季用分散的 `m_EventCount`/`LoadEventEnterCount`，S21 **收敛成一张表 + 按 EventType 的统一写帧** ⇒ **结构上属 S21 新增** |
| **IllusionTemple `*_Renewal` 双形态** | ◐ DS 11 sub | ● `IllusionTempleEvent_Renewal.cpp:38/56` | ● `...:37/55` | ○ `Renewal` 0 命中（只有 `IllusionTemple.cpp`） | ○ `Renewal` 0 命中（`IllusionTemple.cpp` 单文件） | ○ 无神殿玩法 | GS `shard_011:0x140226460-0x1402278f0` ⇒ Renewal 形态**S9.5/S12 已有**，故**不算 S21 新增**（列此以纠正"S13/S16 没有就判没有"的误读） |
| **ImperialGuardianRenewal（含每周属性）** | ○ 本域无 handler（`FeatureCatalog` 未列，属 D6/D7 邻域） | ● `GameServer/ChaosBox.cpp:16`、`DarkSpirit.cpp:15`（ImperialGuardian 串） | ● 同 | ● `DataServerProtocol.cpp:1240`/`.h:328` | ○ 0 命中 | ● `Persistence/.../FortressOfImperialGuardian1.cs` | DS `ImperialGuardianRenewalWeeklyInfo (WeeklyResetDate,MainAttribute)` + `[MainProc][Play Info][New Day Info]` ⇒ **非新增**（老季有，S21 加了"每周主属性轮换"） |
| **MazeOfDimensions 入场计数列** | ○（并入 ③ 的缺口） | ○ | ○ | ○ | ○ | ○ | 仅是 `EventEntryLimit` 第 9 列 ⇒ 语义 = Labyrinth（S13/S16 有 Labyrinth）⇒ **不算新增活动** |
| **BattleBoss 入场计数列** | ○ | ○ | ○ | ○ | ○ | ○ | `EntryBattleBoss` 列 + GS 侧未定位 ⇒ 【待证】是否独立活动 |
| **PkLimit 封禁体系（`Character.PkLimitBlock`/`PkLimitServerCode`）** | ● `CPkLimitHandler.cs:10-24`(0xFD/30 读) + `CPkLimitWriteHandler.cs`(0x31 写) | ○ 全库 0 命中 | ○ 0 | ○ 0 | ○ 0 | ○ 0 | 三列 + 两条 DS 帧 ⇒ **确认 S21 新增**（按 IP/服务器码封 PK 的跨服限制，老季只有本地 PK 等级） |
| **`TotalPKCount` 累加列** | ● `SqlTemplateHandler.cs:223`（0xE3 `UPDATE Character SET TotalPKCount += ? WHERE Name=?`） | ○ | ○ | ○ | ○ | ○ | **确认 S21 新增**（老季六份 `TotalPKCount` 全 0 命中） |
| **`RankingDuel` / `SNSData` / `CustomArena` 排名族** | ◐ `DataServerHost.cs:401`(0x3C)/`:409`(0x4E)/`:411`(0x55) 三条模板 | ○（`Duel` 仅 DS 转发帧） | ○（同） | ● **S13 已有**（`DataServerProtocol.cpp:454/324/501`） | ○ | ○ | headmap 0x3C/0x4E/0x55 + GS `CCustomArena` ⇒ 对 S13 不是新增，对其余四季是新增 |

## 七、【老季独有】老季有、S21 原版没有

| 条目 | 老季证据 | S21 原版真值（检索） |
|---|---|---|
| **Eledorado（金币/经验事件场）** | S9.5 `GameServer/EledoradoEvent.cpp`；S12 `GameServer/EledoradoEvent.cpp` | `Eledorado`/`ElDorado` 在 39 个 GS shard + DS 字符串 + DS headmap **全 0 命中** ⇒ 确认老季独有 |
| **RingAttackEvent / XMasAttackEvent / BonusEvent / AttackEvent（怪物攻城族）** | S9.5 `RingAttackEvent.cpp`/`XMasAttackEvent.cpp`/`BonusEvent.cpp`/`AttackEvent.cpp`；S12 `Eventos/AttackEvent/` | GS `RingAttack` 0 / `XMas` 0 / `BonusEvent` 0；但 `Christmas` 18 命中 ⇒ **圣诞形态改了实现载体（DS 0x0e/0x01 `EventSantaClaus`）**，不能整族判独有；`AttackEvent`/怪物攻城应回 D5b/D4b 边界确认 |
| **DoppelGanger（影子/克隆赛）** | S9.5 `DoppelGangerEventInfo.cpp`；S12 同名 | GS `Doppel` 199 / `Doppelganger` 154 命中 ⇒ **不是独有，S21 仍在**（此条仅作反例：老季有 + S21 有，我们做没做属 D7/D6a 邻域，本域不判） |
| **MuRummy（拉米纸牌小游戏）** | S9.5/S12 `MuRummyMng.cpp`+`MuRummyInfo.cpp`；S13 GS+DS `MuRummy.cpp` | GS `MuRummy` 295 命中 + DS headmap 0x12/0x00,0x32,0x33,0x35 ⇒ **S21 仍在**（我们 `CMuRummyHandlers.cs`/`CMuRummyMngHandler.cs` 已做）⇒ 列此是澄清"不是独有" |
| **ArcaFirecracker（亚卡鞭炮）** | 任务书提示的老季抓手 | `Firecracker` 在 GS 39 shard + DS **0 命中** ⇒ 若老季确有，即老季独有；**但我未在任何老季源码里定位到 `ArcaFirecracker` 文件** ⇒ 标 ? |
| **Nobless / Karas（新职业专属）** | 无 | `Nobless` 0 / `Kara` 0 / `Karas` 0 ⇒ 双向都没有，属职业域（D3），不在本域 |

## 八、与 D4a/D5a/D5b/D7 的边界与交接

| 边界 | 本域负责 | 对侧负责 | 交接点（证据） |
|---|---|---|---|
| **D4a 移动/视口/传送/地图** | 活动的**进入路由需求**（"谁在什么时候被送进哪个图"）与**活动内位移限制** | 图的可达性、传送帧、地图门禁本体 | ①`S21-GameServer/src/MovementProtocol.cs:67-95` + `GameServerHost.cs:1127-1128`（CC 图集合 + 0x3E8ms 走速）已接入移动管线；②`MapMoveEngine.cs:89/:428` `GensFamily(+2376)==0 ∧ targetMap≥0` 的地图开放门；③原版 `CGReqCheckLabyrinthEntering`(`shard_012:0x140280270`) 的"申请进入 → 校验 → 传送"三段里，**中间校验段归本域、两端传送归 D4a**；④`MovementProtocol.IsChaosCastleMap` 的图号集合（17/18/20/23/24/52/53/97/98，见 `SelfTest.cs:1629-1636`）需 D4a 的地图表交叉确认 |
| **D5a 任务 / MU 任务系统** | 活动的"任务式引导"（如 ITL/CC 的门票获取） | `CMUQuestHandler`/`CQuest*`/`CQuestWorld*`、`WZ_Quest*` | DS 真值 `[MainProc][1][Expire Mission Info] %s` / `[MainProc][2][Expire Mission Info][Restore] %s`（`ds21_strings.json`）落在本域 §一⑨ 的 MainProc 族里，但 **Expire Mission 本体属 D5a** ⇒ 由 D5a 实现、本域提供调度挂载点 |
| **D5b 攻城战 / 卡斯特** | 无 | `CSiege8*` 全族、`WZ_CS_*` | 交叉点二：①`BroadcastDevsFrameAsync`（本域 ArcaBattle/Gens 的跨 GS 广播，与本域共用的**基础设施**）；②DS `EXEC WZ_CS_ModifyCastleSchedule %d,'%d-%d-%d 00:00:00','%d-%d-%d 00:00:00'` ⇒ **攻城战也有"排期表"，语义与 §一① 同族** ⇒ 建议 F1 的 schedule 单元做成 D5b/D5c 共用；③`CNotifyServerRelayHandler`(`CDeepDiveHandlers.cs:22-33`) 的 20 槽 GS 表由攻城战广播路径派生，本域复用 |
| **D6a 公会** | ArcaBattle 的**战盟报名/胜负归属/公会 Buff 撤除**；ITL 的公会积分/公会排名 | 公会成员表、战盟本身、`GuildRegistry.cs` | 本域证据：DS `T_ARCA_BATTLE_GUILDMARK_REG`/`T_ARCA_BATTLE_MEMBER_JOIN_INFO`/`WZ_ArcaBattleGuildSelect`/`WZ_ArcaBattleWinGuildInsert`；`WZ_ITL_UpdateGuildPoint`/`WZ_ITL_UpdateGuildEnterCount`/`WZ_ITL_RenewGuildRank`；原版 `[ArcaBattle] Error Can Not Find Guild RemoveGuildBuff` ⇒ **公会注销的时序**属 D6a，Buff 生命周期属本域 |
| **D7 商城 / 抽奖 / 战令** | 活动的**发奖出口**（活动奖励以商城币/抽奖券/战令经验形式落地） | `CCashShop*`、`CLuckyItem`/`CLuckyCoin`、`CBattlePass*` | 交叉证据：①`CBattleCoreE7Handler.cs:106/117/126/132` 迁的是 `T_PetItem_Info` 与 `EventInventory`（**活动背包**，头 0x26 与商城背包 0x20 族同表族，见 `CEventInventoryHandler.cs`）；②`CDeepDiveHandlers.cs:170` 的 `DELETE FROM CashShopInventory WHERE BaseItemCode=?`；③GS 活动奖励码族 `EventRewardProtocol.cs:42-45`（`0x95 GoldenArcher`/`0x97 EndEventChip`/`0x9D LottoRegister`/`0x4F GremoryCaseGet`）⇒ **抽奖/遗物箱归 D7，活动发奖帧归本域，二者共用 `EventRewardProtocol.cs` 的帧构造器**；④DS `INSERT INTO BattlePassSchedule (BattlePassID,tStartDate,tEndDate)`（`ds21_strings.json`）= **战令有排期表** ⇒ 与 §一① F1 同一职责，建议合并调度器，避免两套 |
| **D2 物品/背包** | 活动奖励的"给出去"动作 | 物品投递 | §四 F5 依赖 D2 的发放接口 |

## 九、方法学与漏网风险

**检索词（本域实际用的）**
- 主侧 GS：`ChaosCastle|DevilSquare|Labyrinth|BattleCore|IllusionTemple|ArcaBattle|BombHunt|Gens|DeepDive|EventEntry|Schedule|activity`（大小写不敏感，全 `S21-GameServer/src`）。
- 原版真值 GS：`ida_pseudo/GameServer_pseudo/shard_*.json`（39 片，key = 函数地址，value = 伪码字符串）逐 pattern 计数 + 取首个命中上下文；类名以 `C[A-Z]\w+` 形式出现在伪码注释/字符串里。
- 原版真值 DS：`ds_headmap_full.json`（296 条 head/sub → calls + sql + cls）、`ds21_strings.json`（624 条 `{va,text}`，**SQL 字面量以 `%s/%d/%I64d` 形式在这里最全**，比 headmap 覆盖广）、`ds_decomp.json`（本轮未展开）。
- 老季：全库文件级 grep（含路径过滤，排除 `Library/boost`、`Dependencies`），再按文件名定位活动本体（见 §三），最后 `::` 成员签名提取状态机。

**已知的口径风险**
1. **文件名 ≠ 实现**：`FeatureCatalog.cs` 有 ~~**24/66 条指向不存在的 handler 文件**~~ ⇒ **2026-10-25 订正（订正单 R5 · 本 lane 现跑）**：该 24 条已随 `8a6a5f1`「FeatureCatalog 指向现役」+ `0b30869`「FeatureCatalog 状态同步」两次提交**修掉**，**"路径不存在"这一条已不复现**。现值（三条命令均可重跑）：条目 `grep -o 'new FeatureEntry' S21-DataServer/src/FeatureCatalog.cs | wc -l` = **66**；状态 `grep -oE '", *"(sql-ready|implemented|retired|planned)"' S21-DataServer/src/FeatureCatalog.cs | grep -oE 'sql-ready|implemented|retired|planned' | sort | uniq -c` = **sql-ready 36 / implemented 16 / retired 14 / planned 0**；`HandlerFile` 空串 `grep -oE '"[A-Za-z]+", *[0-9]+, *(true|false), *"P[0-9]", *""' S21-DataServer/src/FeatureCatalog.cs | wc -l` = **13 条**，另有 **1 条大小写不符**（`Handlers/CPKLimitHandler.cs` vs 实体 `CPkLimitHandler.cs`）⇒ **残余失真 = 14 条不可用，不是 24 条不存在**；本条的教训（**文件名 ≠ 实现**，`sql-ready` 会把"写侧缺失"洗成就绪，故完成度只能从 `DataServerHost.cs` 注册表 + 代码反推）**继续有效**。（脚本核验原名单：`Handlers/CIllusionTempleLeagueEventHandler.cs`、`CIllusionTempleLeagueProcessHandler.cs`、`CHuntingRecordHandler.cs`、`CCustomDungeonLeagueEventHandler.cs`、`CEventMapPointIntegrationHandler.cs`、`CEventTimmerV2Handler.cs`、`CCommandManagerHandler.cs`、`CPkSystemHandler.cs`、`CRuudSystemHandler.cs`、`CGoldenArcherHandler.cs`、`CBattlePassUserHandler.cs`、`CAcheronGuardianHandler.cs` 等）⇒ 台账 status 不能当完成度，必须看注册（`DataServerHost.cs`）与实际文件。本域受影响：ITL/Hunting/CustomDungeon/EventTimmerV2/EventMapPointIntegration 在台账里"planned"，实际代码分别散在 `CITLHandlers.cs`(0xFB/A1-AC 已注册)、`CHuntingEtcHandlers.cs`(0xBC 已注册)、`CDSFGapHandlers.cs`。**建议 D8/D9 复核 FeatureCatalog 与注册的差集。**
2. **命名陷阱**：`CDeepDiveHandlers.cs` 的"DeepDive"是**逆向工作批次名**（"深挖批"）不是活动名；`CITLHandlers.cs` 是 ITL 但文件名与台账条目 `CIllusionTempleLeague*` 不同名。
3. **重复注册 → 已确认有一处真实失效（不是"待复核"，是 bug）**：`Handlers/HeadDispatcher.cs:34-37/:40` 的策略是**后注册者覆盖前者，前者从此永不派发**（键 = `head<<8 | (sub ?? 0xFF)`，`:84`）。据此：`DataServerHost.cs:150/151` 的 `CArcaBattleHandler(0x3E)`/`CArcaBattleHandler(0x3F)`（做 `WZ_ArcaBattleProcInsert` / `WZ_ArcaBattleProcSelect`，`CArcaBattleHandler.cs:43/:52`）被 `:403/:404` 的 `SqlTemplateHandler(0x3E)`(`RankingChaosCastle`)/`(0x3F)`(`RankingDevilSquare`) **覆盖 ⇒ 亚卡战盟报名的两条 SP 现役永不触发**，而 CC/DS 排名模板反而生效。本域内 `Dispatcher.ConflictCount`（`:76`）应作为启动自检项（`IntegrationSelfTest.cs` 目前未断言）。
4. **`ds_headmap_full.json` 的 `cls` 只覆盖部分 head**（如 `DevilSquare` 在 headmap 0 命中但在 `ds21_strings.json` 有 6 条）⇒ 单靠 headmap 会误判"原版没有"，必须双源交叉。本轮已按此纠偏 DevilSquare/BombHunt/Hunting。
5. **GS 侧真值只有 shard 级**（无 GS 的 headmap/字符串索引）⇒ 本域 §一 里 GS 的"状态机存在性"是从类名串 + 日志串反推，**未见完整 GS 调度循环伪码**。
6. **老季文本编码混杂**（cp1252/GBK）：`verdicts.json` 中文即乱码，本报告一律以代码结构（成员名/switch/枚举）为准，未采信其中文判定文字。
7. **本报告的自我纠正（留作方法论）**：初稿按"任务书给的文件名清单"逐文件读，导致三处误判，全部由**反向 grep 我方 `DataServerHost.cs` 的注册表**纠正 ——
   ① 一度判 DevilSquare "仅骨架"（漏了 `CDSFGapHandlers.cs` + `SqlTemplateHandler` 的 `RankingDevilSquare`）；
   ② 一度判 BombHunt "只有写侧"（漏了 `CLoginChainHandlers.cs:646-678` 的 `WZ_BombHuntSetSelect`）；
   ③ 一度判 PvP 面为 0（漏了 GS 的 `GameObject.cs:397` 决斗互指、`ItemGetGuards.cs` 观战禁拾取、`CPkLimitHandler.cs`/`TotalPKCount`）。
   ⇒ **教训：本域的"完成度"必须从 `DataServerHost.cs` 的注册清单反推，不能从 handler 文件名清单正推**；文件名与职责在本项目里已经多次脱钩（`CDeepDiveHandlers`、`CHuntingEtcHandlers`、`CITLHandlers`、`CLoginChainHandlers` 都装着与名字无关的活动 SQL）。
8. **`_三季逐函数对比/build/verdicts.json`（4,888 条）本域基本没用**：它的 key 是"我方函数符号"（如 `S21-DataServer/src/DataProtocol.cs::...::Observe@56`），**不含活动名**，且中文判定字段是乱码；grep 活动名命中极少。⇒ 后续审计员不要在这上面花时间，直接用 `ds_headmap_full.json` + `ds21_strings.json` + GS shard 三源。

**被配额截断而标 ? 的格子**
| 格子 | 我搜了什么 | 为什么没结论 |
|---|---|---|
| DeepDive（作为活动） | DS `ds21_strings.json`(`DeepDive`,`Dive`)=0；GS 39 shard `DeepDive`=0；老季五库 `DeepDive`=0 | 已判定为"非活动"，不再追（见 §二 与 §九-2） |
| Hunting 的 DS 侧 SQL | `ds21_strings.json` `WZ_Hunting`=0；`ds_headmap_full.json` `Hunting`=0 | headmap 未登记该 head（0xBC 族），需回 `ds_decomp.json` 按 `sub_` 找 ⇒ 未做，标【待证】 |
| DngPvP 的 GS 玩法面 | GS `DngPvP` 未检索（预算），仅 DS 侧确认 | 标【待证】；不影响 §二"仅 DS 落库"的结论 |
| `ArcaFirecracker` | GS+DS `Firecracker`=0；老季未定位同名文件 | 老季独有性不明 ⇒ 标 ? |
| `0xF8` 未挂的 0x3E/0x3F/0xF0 的原始语义 | `ds_headmap_full.json` 0xf8 清单 vs `DataServerHost.cs:449-468` | **集合已核定**（未挂 = 0x3E/0x3F/0xF0；0x39 零回包已改挂心跳），但**这三个 sub 各自做什么未展开**（0x3E/0x3F 被 AMSData 之外的 `CArcaBattleHandler` 与排名模板争用，见 §九-3；0xF0 完全未查）|
| BattleCore 在 S9.5/S12 的 GS 面 | 老季 `BattleCore` 只命中 `DSprotocol.cpp/.h` | 未见 GS 侧 `CBattleCore.cpp` ⇒ 判 ◐，S9.5/S12 的"BattleCore"可能只是协议枚举，未逐行核 |
| ITL `Tournament`/`Npc` 的 GS 状态机细节 | 只取到 `shard_011` 的四个函数地址与串 | 未展开伪码（预算），§二 判"DS 有/GS 无"依据的是我方代码而非原版伪码逐行 |
| S9.5 是否有等价调度器 | 老季文件扫描：S9.5 **无 `ScheduleManager.*`**，有 `EventManagement.cpp`+`Event.cpp` | 未读 `EventManagement.cpp` 内容（预算）⇒ §三 该行给 ◐ 而非 ●，理由仅"无同名共享调度类" |
| S16 `Game/BattleSoccer.cpp` 是否算本域 PvP 活动 | GS `Soccer`=5 命中（有对应物） | 未配对判定 ⇒ §三 该行标 ◐/待补 |
| ImperialGuardianRenewal 每周属性 | 已知 DS `ImperialGuardianRenewalWeeklyInfo` + `[MainProc][New Day Info]` | 本域无对应 handler，归属未定（建议 D6a/D7 认领）|



---

> 只读审计，未修改任何源码。口径见 §8.3：只按**职责与结构**（状态机阶段序列 / 入场条件 / 目标推进链 / 奖励结算 / 调度器开关 / 人数与地图约束）判同异；
> 码值、枚举名、常量、偏移、时长数值一律不作为「有差」的依据。
> **本轮新增第七列：MuEmu-CS（`E:/IGCN S21/参考-MuEmu-CS`）**，并对 05a 的 12 条缺口、05c 的 11 条缺口逐条复核。
> 继承：`05a-任务系统.md`、`05c-PvP玩法与活动区.md`、`13-S9.5·S16·OpenMU三列补证.md`。

---

## 〇、一句话结论

**本域的真实形状不是「DS 齐、GS 零」，而是「请求-响应型已做全、定时/状态驱动型全缺」。**
GS 重写侧共 89 个 `.cs`，其中 **活动类 0 个、调度器 0 个、活动状态机 0 个**；6 个 `PeriodicTimer` 全是存盘/移动/地面物品/握手类技术循环，
没有一个活动 tick（`GameServerHost.cs:4210/4265/4349/4438/4513`、`Program.cs:106`）。而 S21 原版 **12 个活动类全部在场**（§三 表首列地址），
MuEmu-CS 第七列更有一套**完整可抄的活动框架**（`Event : StateMachine<EventState>` + `EventManagement` 注册表 + 18 个活动）。

计数：**【缺口】18 条** · **【S21 新增（七季全无）】9 条**（原报 10 条，`N-8 NixiesLake` 已由红队复核推翻并降为缺口 G-17，见 §一 X9） · **【老季独有】4 条 + 1 条反例登记（O-5）** ·
**推翻旧结论 1 条**（05c「0x3E/0x3F 重复注册 ⇒ 亚卡报名 SP 永不派发」= 误判）· **收窄旧结论 1 条**（05a G2 的「原版闭环已存在」）· **旧结论置信升级 1 条**（05a O1 低置信 → 中）。

三条最硬的增量：
1. **任务击杀计数写侧在 5 个老季都实装**（S9.5/S12/S13/S16/MuEmu-CS），主侧**零**，且主侧自己的注释已承认「原版写者未取证」——这是本域最贵的一条缺口（§五 G-1）。
2. **四转任务链 `Quest4th` 是双季实装**（S16 `PlayerQuestEvolution` + MuEmu-CS 11 态实例状态机 + S21 原版 `Quest4Th` 路径项），主侧零（§五 G-12）。
3. **05c 那条「已确认实装 bug」是读错构造参数**：`new CArcaBattleHandler(0x3E,…)` 的 `0x3E` 是 **sub**，`Head` 恒为 `0xF8`
   （`CArcaBattleHandler.cs:14-19`），与 head `0x3E` 的排名模板**不冲突**；本条按 229 条静态注册全枚举后确认 **0 冲突**（§一 I-6 / I-7）。

---

## 一、本轮增量清单

| # | 类型 | 内容 | 相对哪份旧结论 |
|---|---|---|---|
| I-1 | 新增列 | MuEmu-CS 活动框架 4 件套取全：`Event.cs:11-17`（`EventState{None,Closed,Open,Playing}`）· `Event.cs:29-75`（抽象基类 + `TryAdd/OnMonsterDead/NPCTalk/OnPlayerLeave` 四虚位）· `Event.cs:77-90`（`GetEventNumber` 段位映射）· `EventManagement.cs:43-76`（`AddEvent/SetEventEnable/Update` 注册表 + tick）| 05c 只有 6 列，无第七列 |
| I-2 | 新增列 | MuEmu-CS **18 个活动**目录：`MuEmu/Events/{BloodCastle,ChaosCastle,DevilSquare,DoubleGoer,Crywolf,Kanturu,Raklion,ImperialGuardian,AcheronGuardian,Minigames,EventChips,GoldenInvasion,LuckyCoins,MoonRabbit,UnityBattleField,WhiteWizard,'Event Egg',CastleSiege}` | 同上 |
| I-3 | 新增列 | MuEmu-CS **嵌套状态机**：`ImperialGuardian/ImperialGuardian.cs:43`（`ImperialZone : StateMachine<FortressZoneState>`）+ `:207 FortressSubState`；`Kanturu/Kanturu.cs:71/24/52/61`（StandBy / BattleOfMaya / BattleOfNightmare / TowerOfRefinement 四个子状态机）| 同上 |
| I-4 | 新增列 | MuEmu-CS **任务系统 987 行**：`MuEmu/Quests.cs:387-430 OnMonsterDie`（击杀计数 + 逐杀 `SNotice` 提示）· `:715 GetKillCount` · `:556 Save(GameContext)`；钩子接线 `MuEmu/Monsters/Monster.cs:569 Killer.Character.Quests.OnMonsterDie(this)` | 05a §二「七侧矩阵」无第七列 |
| I-5 | 新增列 | MuEmu-CS **四转任务链** `Quest4thInfo`（`Quests.cs:796-946`，11 态：0 Created / 1·4·7·10 Talk / 2·5·8 SetReg / 6 Summon / 9 FinalBattle / 10 TalkEnd；NPC 活跃切换 + 怪物召唤 + 队伍共享）+ 入口校验 `Network/QuestSystemServices.cs:234-259 CCentTestStart`（任务态 + 地图双门） | 全新条目 |
| I-6 | 复核 | **05c「0x3E/0x3F 重复注册」判定推翻**：`CArcaBattleHandler` 的 `Head => 0xF8`、`SubHead => _sub`（`:14-15`），构造首参是 sub。`DataServerHost.cs:150-151` 实为 `0xF8/3E`、`0xF8/3F`；`SqlTemplateHandler(0x3E/0x3F)`（`:403-404`）挂在 head `0x3E/0x3F`，两者键不同 | 推翻 05c §〇 / §九-3 |
| I-7 | 复核 | 全量枚举 DS 注册：`Head/SubHead` 静态可解析的 **229 条 0 冲突**（`HeadDispatcher.cs:28-42` 覆盖告警机制仍在、`ConflictCount` @`:76`）；剩余 76 条为 `Head => _head` 动态头，未穷举 | 补 05c §九-3 的方法学 |
| I-8 | 复核 | **05a G2 前提收窄**：主侧 `QuestProgressTable.cs:86-100` 自述「原版该字段的写者（击杀/采集进度累积路径）**未取证**」；本轮在 39 片伪码里只找到 **DS→GS 的载入支** `shard_016.json#0x1404230c0`（`[DGQuestKillCountRecv]` 写 `*(v3+1904)+28/32/36`），**未找到 GS→DS 的请求支、也未找到 +1 写者**（`QuestSave/QuestInfoSave/GDQuestKillCount` 全 0 命中）。⇒「原版有完整闭环」应改为「原版有载入+判定+清空三支，增量支待证」 | 收窄 05a G2 |
| I-9 | 复核 | **05a O1 置信升级**：NPC 三段式问答分支 6 个 token 在 S21 原版全 0（`AnsFirst/AnsSecond/AnsThird/DialogClass/QuestDialog/DailyQuest`），而 S9.5/S12 有 `btDIALOG/btANSFIRST/btANSSECOND/btANSTHIRD/btDIALOGCLASS`（`Quests.h:58/71`）+ MuEmu-CS 只有单轮 `CQuestNPCTalk` ⇒ 由「低置信」升为「中置信：确为 S9.5/S12 独有形态」 | 升级 05a O1 |
| I-10 | 新增证据 | S21 原版**内嵌源文件名台账**（252 处 `.cpp"` 字面量、30 个文件名）反推出活动模块清单：`DevilSquareNormal`×17 · `IllusionTempleEvent_Renewal`×4 / `Process_Renewal`×8 / `LeagueProcess`×10 · `Labyrinth`×29 / `Info`×7 / `Mission`×2 · `ImperialGuardianRenewal`×3 · `FereaBoss`×3 / `FereaBossZone`×3 · `NixiesLakeBoss`×3 / `NixiesLakeBossZone`×2 · `SwampBossZone`×1 / `SwampMonsterAI`×2 / `SwampMonsterWaterAI`×2 / `SwampMonsterGodOfDarknessAI`×2 · `DoppelGangerRenewal`×1 · `BombHuntMng`×11 · `MuRummyMng`×97 · `EvolutionMonsterRenewal`×2 · `InstanceSystemMgr`×4 | 全新（05c 靠类名串反推，本表更硬） |
| I-11 | 新增活动 | **SwampBossZone 子系统**（05c 未覆盖）：S21 原版 `[SwampBossZone][SetPosMonster]` + `[SwampMonsterAI][SummonPets]` + `CGSwampOfDarknessMoveToBossZoneRecv`（`shard_017#0x1404a0250/0x1404a0ec0`、`shard_012#0x140280270`）；老季仅 S16 有 `Game/SwampOfDarkness.cpp:3-39`（5 态 NONE/OPEN/BATTLE_1/BATTLE_2/END）| 05c 无此活动 |
| I-12 | 新增活动 | **Ferea / NixiesLake BossZone**（05c 未覆盖）：S21 原版 `FereaBoss.cpp`/`FereaBossZone.cpp`/`NixiesLakeBoss(Zone).cpp`；老季 S13 有 `FereaBoss*`（2 文件）、S16 有 `ai_ferea.cpp`、MuEmu-CS 有 1 文件 | 05c 无此活动 |
| I-13 | 新增活动 | **Kanturu / Raklion**（05c 未覆盖）七季全有状态机：S9.5 `Kanturu.h:19-31`（6 态 + 6 槽时间表）/`Raklion.h:16-28`（12 态）；S13 `Kanturu.cpp:140 MainProc` / `Raklion.cpp:133 MainProc`；S16 `EventManager.cpp:311` 分派；MuEmu-CS `Kanturu.cs:17-92` 四子状态机 / `BattleOfSelupan.cs:16`；S21 原版 `CKanturu` 47 命中 / `CRaklion` 15 命中 | 05c 无此活动 |
| I-14 | 新增活动 | **CryWolf / Doppelganger**（05c 只列 Doppel 作「非独有」反例，未做状态机）：S9.5 `Crywolf.h:21-27`（7 态 + 20 槽 `m_StartTimeInfo`）/ `DoppelGanger.h:26-29`（4 态 + 怪群 `MonsterHerdStart`）；S16 `Doppelganger.cpp:484-514`（7 态，含 PVE/PVP 分叉）；MuEmu-CS `Crywolf.cs:24/44/50`（祭坛态 + 占领态 + 主态三枚举） | 05c 无 CryWolf 行 |
| I-15 | 新增活动 | **ImperialGuardian**（05c 归入「邻域」未深挖）：S16 `ImperialFortress.cpp:240/305/499/741`（`IMPERIAL_FORTRESS_STATE_{NONE,STANDBY,MOVE,END}` × Day × Zone 三元组）；MuEmu-CS 嵌套态（I-3）；S9.5/S12 4 文件；S21 原版 `CImperialGuardian` 29 命中 + `ImperialGuardianRenewal.cpp` | 05c 判「归属未定」，本轮定为本域 |
| I-16 | 新增活动 | **MiniGame 族**七季对照：OpenMU 18 文件（`MiniGames/MiniGameContext.cs:87-90/149-153/794-821` 状态机 + `PlugIns/PeriodicTasks/*StartPlugIn.cs`）；MuEmu-CS `Minigames/{MiniGame,MuRummy,JeweldryBingo,MineSweeper,BallsAndCows}.cs` + `Data/MiniGames/*.xml` 5 份配置；S9.5/S12/S13 有 `MuRummyMng/MuRummyInfo`；主侧 GS 0 / DS 2 个 handler | 05c 只提 MuRummy 一行 |
| I-17 | 新判定 | **LandOfTrials 不是活动**（任务书点名项）：S9.5 `gObjMonster.cpp:4781` 只是「攻城狩猎区掉落规则」；S13 `User.cpp:3361` 是「非城主公会成员被移出」；S21 原版对应 `CastleHuntZone`（`shard_012#0x140280270`）⇒ 归 D5b 攻城域，本域记为「非活动」 | 任务书清单需纠偏 |
| I-18 | 新判定 | **Gens 不是活动**：七季均无「Gens 战场事件」，S9.5/S12/S13 是 `GensSystem.cpp`（阵营/声望/排名），S16 只有协议位，OpenMU 只有奖励枚举，MuEmu-CS `Gens.cs`（125 行，join/rank 分层）；S21 原版 `CGGensSystemInsertRecv` ⇒ 职责 = 阵营 + 排名 + 地图门禁，非 PvP 副本 | 任务书把「Gens 战场」列为活动需纠偏 |
| X9 | **推翻（红队复核 P1）** | **N-8「NixiesLake BossZone 七季全无」不成立**：`Nixies` 6 目录不是 0/0/0/0/0/0 —— **S13 = 4**（`GameServer/GameServer/CNixiesLakeBoss.cpp/.h` + `CNixiesLakeBossZone.cpp/.h`，boss 78 行 / zone 275 行，全量运行时）、**S16 = 21**（`ai_nixies_lake.cpp` 155 行独立 AI 态机 + `NixiesLake.cpp`/`.h`）、**S9.5/S12 = 0**、MuEmu-CS/OpenMU 0 ⇒ 二季实装，按 R1 移出本档；与 FereaBoss 并题入 §五 **G-17，并由「单季」升「≥2 季」** | 本报告 §六 N-8、§五 G-17 |
| X10 | **削弱（红队复核 P2）** | **N-5「BattleCore 独立服」须缩窄措辞**：S9.5 有真实 BattleCore 服形态（`zSources/GameServer/configread.cpp:130 SERVER_BATTLECORE=4` + `:85 m_BattleCoreDB` + `DSprotocol.cpp:6455/6574 IGC_BattleCore_GetRealName` + S13 `ServerInfo.cpp:1078-1080/1091-1099` `BattleCore.dat` + `EventProtocol.cpp:12 IGC_BattleCore_Enter` + MuEmu-CS `Constants.cs:24 ServerType.BattleCore` + `EventServices.cs:251 EventInventoryType.BattleCore`）⇒ **「角色/背包跨库复制」职责是老季早有（甲类）**；仅「服类型位 + 独立部署为第 4 类服」维持新增 | 本报告 §六 N-5；与 15b G10（跨服复制半成品）同源 |

---

## 二、九列覆盖矩阵：事件活动框架（22 行）

列定义：●=同职责同等形态　◐=同职责不同形态　○=确认没有　?=未取证
「主侧」= `S21-GameServer/src` + `S21-DataServer/src`（**不是** `S21/ServerSource/src`，理由见 §8.3-1）

| # | 能力（按职责定义） | 主侧S21 | S21原版 | S9.5 | S12 | S13 | S16 | IGCN-CS | OpenMU | MuEmu-CS |
|---|---|---|---|---|---|---|---|---|---|---|
| F1 | **调度器**：可注册的时段表 + tick 求下一次开启 | ○ 6 个 `PeriodicTimer` 全为技术循环（`GameServerHost.cs:4210…4513`） | ● `CScheduleManager` 19 处引用，含 50 槽表 + `time64()` 求最小下次（`shard_010#0x1401b2ba0/0x1401b6e70/0x1401bab20/0x1401c3a30`） | ◐ 活动各自 `m_iOpenTime/m_iCloseTime` 自计时 + `CEventManagement::Run()`（`EventManagement.cpp:185`） | ◐ `ScheduleManager.cpp` 存在（05c 取证）+ 活动自计时 | ● `ScheduleManager.cpp:16/32/74/153`（`GetSchedule/AddSchedule/AdjustSchedule/AdjustScheduleDayOfWeek`） | ● `EventManager.cpp:208 CEVENTMgr::Update()` + `:311 Start(event_id,duration,notify,invasio)` 单入口分派 18 事件 | ○ 无关服务 | ● 插件式 `PlugIns/PeriodicTasks/{BloodCastle,ChaosCastle,DevilSquare}StartPlugIn.cs` + `MiniGameContext` | ● `EventManagement.cs:70-76 Update()` 逐活动 tick + 各活动 `OnTransition` 自挂下一跳 |
| F2 | **活动启用开关**（按服务器类型 × 活动，2 维） | ◐ 仅 2 个全局 INI（`GameServerConfig.cs:11-12 IsBattleCoreServer/BattleCoreType`） | ● `sub_1401BB000()` 返回 1/2/3 做「普通服/BattleCore 服」门控（`shard_010#0x1401bab20`） | ● `configread.h:55 GetStateFromEventTable(serverType, eventType)` = `bEventTable[][]` 二维表（`:29 EV_TABLE_BC=0`） | ● 同 S9.5 | ● 同族（`CConfigRead::GetStateFromEventTable` 调用点遍布活动） | ● `EventManager.cpp:142 LoadEventLevel()` + `:176 LoadEventEnterCount()` 集中表 | ○ | ◐ 配置包 + `MiniGameStartConfiguration`（按服务器实例启用） | ● `EventManagement.cs:51-55 SetEventEnable(ev,bool)` |
| F3 | **统一状态机基类**（NONE/CLOSED/OPEN/PLAYING/END + 每态 Set/Proc） | ○ | ● 各活动类自带（`CChaosCastleSurvival`/`CDevilSquareFinal`/`CBloodCastle`/`CCustomArena`…） | ● `ChaosCastle.cpp:53-75`（`CC_STATE_{NONE,CLOSED,PLAYING,PLAYEND}` + `Run()` + `ProcState_*`） | ● `ChaosCastle.cpp:55-84` 同构 | ● `ChaosCastle.cpp:171-196 MainProc` + `BC_STATE_{BLANK,EMPTY,STAND,…}` | ● `EventCommon.h`/`EventCommon.cpp` + `ChaosCastleSurvival.cpp:9`（`EventCommonMgr(MAX_..._STAGE)`，`:154-181 SetState_None/Notify/Open/Playing`） | ○ | ● `MiniGameState.cs:10-30`（Undefined/Open/Closed/Playing/…）+ `MiniGameContext.cs:794/803/821` 三处迁移 | ● `Event.cs:29 StateMachine<EventState>` + `:11-17` 四态 |
| F4 | **多房间/多关卡并行状态槽** | ○ | ● `CBloodCastle` 8 桥（`shard_013#0x1402cf0c0..0x1402d20a0`）、`[DevilSquareNormal][Load] Error Round Overflow room` | ● `m_iCC_STATE[i]`/`m_BridgeData[i]`（`BloodCastle.cpp:147`、`ChaosCastle.cpp:30`） | ● 同 | ● 逐 level 数组 `m_BloodCastleLevel[n]/m_ChaosCastleLevel[n]`（`BloodCastle.cpp:74-78`、`ChaosCastle.cpp:60-64`） | ● `ChaosCastleSurvivalMgr(MAX_..._STAGE)` + Ground 双层 | ○ | ◐ `MiniGameMapKey` + 每图一个 Context | ● `BloodCastles.cs`/`ChaosCastles.cs:11-14`（`MaxPlayers=70`）/`DevilSquares.cs` 三个「管理器 + 关卡」二层结构 |
| F5 | **入场限次：读 + 写 + 扣次数 + 每日清零** | ◐ 只读 5/9 列，无写无扣无清零（`CEventEntryLimitHandler.cs:12-13/38/54`） | ● 9 列 + 8 条按活动 UPDATE + 按 EventType 统一写帧 + 每日 `DELETE`（05c §一③ 取证） | ● `Event.h:259-260 EGReq/EGAnsBloodCastleEnterCount`（专用 GD 往返）+ `DevilSquareFinal.h:46 MaxEnterCount` | ● 同 S9.5 族 | ● `GCEventEnterCountSend(aIndex, EventType, EnterCount)`（`Protocol.h:1219`）+ `Protocol.h:529 EnterCount` | ● `PlayerDB.cpp:915 LoadDBEventCount` / `:2232 SaveDBEventCount`（DELETE+INSERT，含 `Day` 字段）+ `EventManager.cpp:176` 上限表 | ○ | ○ 无入场限次概念（`grep EnterCount` 0） | ◐ `EnterCount` 命中 7 文件（`/EntryLimit|EventEntry` 0 命中）⇒ 有计数无统一表 |
| F6 | **入场资格多段门**（等级段/门票/道具/段位） | ○ | ● `Round Overflow room` 同族 + 等级/道具门 | ● `BloodCastle.h:197/205-207`（`EnterUserBridge` / `CheckEnterLevel` / `CheckEnterFreeTicket` / `CheckEnterItem` 四段） | ● 同 S9.5 | ● 同族（MuEmu 血统 `CheckEnter*`） | ● `LoadEventLevel()` 集中等级表（`EventManager.cpp:142`） | ○ | ● `BloodCastleContext` 继承 `MiniGameContext.TryEnterAsync`（`:149-153` 状态门）+ 配置化等级 | ● `Event.cs:77-90 GetEventNumber`（含 MG/DL 等级 ×1.5 修正、上限 400） |
| F7 | **进入路由**（把玩家送进活动图） | ○ 传送在 D4a 域，无活动调用方 | ● 申请→校验→传送三段（`CGReqCheckLabyrinthEntering`） | ● `EnterUserBridge` 内完成 | ● 同 | ● 同 | ● 各 `Start` 内 Warp | ○ | ● `EnterQuestMapAction` / Context 内 `MoveTo` | ● `BloodCastle.cs:91-105 TryAdd` 内 `WarpTo(66+Bridge)` |
| F8 | **活动内战况状态帧**（剩余时间/进度/阶段广播） | ○ | ● 各活动类按 stage 广播 | ● `PMSG_DOPPELGANGER_STATE` 等同族 | ● 同 | ● `GCQuestResultSend` 同族活动帧 | ● `SetState_*` 内广播 | ○ | ● `IUpdateMiniGameStateViewPlugIn` + `UpdateStateAsync` | ● `BloodCastle.cs:296-335`（按 4 个子态构造 `SBloodCastleState`，1/2/4 态映射） |
| F9 | **结算发奖 + 幂等键** | ◐ DS 有 SQL 无发奖动作；无 `RewardState=0→1` 支 | ● GS `[DevilSquareFinal][GDInsertRewardUser]` + DS `T_LabyrinthLeagueReward ... WHERE RewardState=0` → `SET RewardState=1` | ● `ChaosCastle.cpp:74 ProcState_PlayEnd` | ● `ArcaBattle.cpp:185-298`（加/撤公会 Buff 6 函数 + DS 回执） | ● `Quest.cpp:409 GCQuestRewardSend` | ● `ProcState_PlayEnd` 族 | ○ | ● `GameEndedAsync` / `ShowScoreAsync`（`BloodCastleContext.cs:210/245`） | ● `BloodCastle.cs:423-557 GiveReward`（名次→点数 1000/800/600/300 + 经验 + Zen + 落库 `BloodCastleDto.Points`） |
| F10 | **清场/回城/地图属性复位** | ○ | ● `MapServerMove` 统一离场（待证） | ● `ChaosCastle.cpp:66 ProcState_Closed` | ● 同 | ● `CLEAN` 态（`DoubleGoer.cpp:216 DG_STATE_CLEAN`） | ● `EventCommon` 复位 | ○ | ● `MiniGameContext.cs:221 State=Disposed` | ● `BloodCastle.cs:239-266 Clear()` + `:357-372 OnTransition(Closed)`（`SetState_Closed` 内 `WarpTo(22)` + 三段地图属性复位 `AddAttribute(NoWalk/Hide)`） |
| F11 | **DS 侧周期滚存**（日/周清表、赛季推进） | ○ 仅 3 个心跳级 `PeriodicTimer`（`DataServerHost.cs:660/677`、`Program.cs:102`） | ● `MainProc` 族：`[CustomReward]/[EventEntryLimit]/[Labyrinth][MainProc] Delete All Info` + `ImperialGuardianRenewalWeeklyInfo` | ? 未查 | ? 未查 | ● `LabyrinthDBSet.cpp` + 赛季状态机 | ● `EventManager.cpp:278 UpdateSeason()` | ○ | ◐ `PeriodicTaskBasePlugIn` | ◐ 各活动 `Trigger(..., TimeSpan.FromDays(1))`（`WhiteWizard.cs:127`）自续 |
| F12 | **跨服/跨 GS 广播与定向路由** | ● `CNotifyServerRelayHandler` 20 槽定向转发 + ArcaBattle 5 处 `BroadcastDevsFrameAsync`（`DataServerHost.cs:453…460`） | ● 20 槽 GS 注册表（`0xFD/0x20`） | ◐ 有 GS↔DS 帧无跨 GS 广播 | ◐ 同 | ● `DataServerProtocol.cpp:454` 族 | ◐ `ServerLinkPacket.h` 协议面 | ○ | ○ | ○ |
| F13 | **活动外 NPC 报名入口** | ○ | ● `[ IllusionTempleRenewalNpc` / 活动 NPC 串 | ● 各活动 `NpcTalk` 同族 | ● 同 | ● `NpcTalk` | ● `NpcHandler.cpp:17 {npc_talk_double_goer_entrance, DoubleGoerEntrance}` + `:398` | ○ | ○ | ● `Event.cs:71 abstract NPCTalk(plr)` 强制每活动实现 |
| F14 | **活动内击杀/事件钩子**（供任务或计分） | ○ | ● `[ITR][IncreaseKillCount]`（`shard_016#0x140409170`，IllusionTempleProcess_Renewal.cpp） | ● 各活动 `MonsterDead` | ● 同 | ● `ChaosCastle.cpp:1429 MonsterKillCount++` | ● `Monster.cpp:912-915 QuestMUObjectiveUpdate/QuestGuidedMonsterKill` | ○ | ● `OnDestructibleDied`/`OnObjectRemovedFromMapAsync` 覆写 | ● `Event.cs:75 abstract OnMonsterDead` + `BloodCastle.cs:190-214`（普通怪/巫师/门/雕像四类钩子） |
| F15 | **赛季/联赛容器**（League 形态） | ◐ DS `LabyrinthSettlement.cs` 有年/月/日/周 + LeagueType 六元组，无 GS 侧 | ● `CCustomDungeonLeagueEvent` + `0x1401c3a30`（本身是 `CScheduleManager` 第二实例） | ○ | ○ | ● `IllusionTempleLeagueEvent/LeagueProcess` + `Labyrinth` | ○ | ○ | ○ | ○ |
| F16 | **活动服角色迁移**（BattleCore） | ◐ 2 个 INI + DS 跨库搬表 | ● `[BattleCore][BattleCoreCheckRegistrerUser][Account` + `CGBattleCoreReqCharacterInfoRecv` + `INSERT INTO [BattleCore].[dbo].EventInventory` | ◐ 只有协议枚举（`DSprotocol.cpp:570`） | ◐ 同 | ◐ `ServerInfo.cpp:292` 服务器类型位 | ○ | ○ | ○ | ○ |
| F17 | **限时/入侵事件族（怪物群）** | ○ | ◐ `Invasion` 9 命中（统一形态） | ● `EventManagement.cpp:228-300 StartEvent` 分派 `EVENT_ID_{DRAGONHERD,UNDERTROOP,ELDORADO,WHITEMAGE,XMASSANTA}` | ● 同 S9.5 | ○ | ● `EVENT_INVASION`（`EventManager.cpp:335`） | ○ | ○ `Invasion` 0 命中 | ● `WhiteWizard/WhiteWizard.cs:13`（`Trigger(Closed, FromDays(1))` 日循环）+ `GoldenInvasion`/`MoonRabbit`/`Event Egg` |
| F18 | **活动内场地实体**（可破坏物/格子/门/雕像） | ○ | ● `Gate/Statue` 隐现控制（`CBloodCastle`） | ● `ChaosCastle` 场地 + `mg` 物件 | ● 同 | ● 同 | ● `GetGround()->SetState_Open()` 两层联动 | ○ | ● `OnDestructibleDied` | ● `BloodCastle.cs:147-188 AddMonster`（按 class 挂 6 类死亡回调）+ `:394-421` 三段地图属性 |
| F19 | **活动人数/组队约束** | ○ | ● `WZ_DevilSquareFinal_CanPartyEnter` 双人校验 | ◐ 关卡人数上限 | ◐ 同 | ● 关卡 `MAX_USER` 同族 | ● `MaxPlayers` 常量族 | ○ | ● `MiniGameContext._enteredPlayers` 计数 | ● `BloodCastle.cs:44 MaxPlayers=10` + `:87` 上限拒 | 
| F20 | **活动奖励幂等（重复投递不重复加）** | ◐ `CCustomRewardHandler.cs:42-53` 唯一「存在则不插」 | ● `RewardState=0→1` | ○ | ○ | ○ | ○ | ○ | ◐ `_gameStates` 每玩家一次 | ◐ `_playerForReward.Clear()`（内存级，非落库幂等） |
| F21 | **活动内走速/位移限制** | ● `MovementProtocol.cs:79 IsChaosCastleMap` + `:93 IsChaosCastleWalkLimited`（0x3E8ms） | ● `+1372` 走速窗 | ? 未查 | ? 未查 | ● `CC_MAP_RANGE` 同族 | ◐ | ○ | ○ | ○ |
| F22 | **PvP 对局流程（决斗）** | ◐ 只有字段 + 互指判定 + 观战禁拾取（`GameObject.cs:397 CheckDuelWith`、`ItemGetGuards` DuelSpectator），无帧层入口 | ● `RankingDuel` + INI `DuelArenaAnnounceSwitch` | ◐ DS 转发帧（`DSprotocol.cpp:1736`） | ◐ 同 | ● `DataServerProtocol.cpp:454` + `CustomArena` | ◐ 走聊天/会话层（`ChatHandler.cpp:212`） | ○ | ● `DuelConfiguration`/`DuelArea` 配置化 + `PlayerActions/Duel` 46 命中 | ● `MuEmu/DuelSystem.cs` |

---

## 三、逐活动七季对照（24 行）

状态机完整度记法：**五段 = 报名/入场 → 进行 → 结算 → 清场**；`✓`=有、`–`=无、`?`=未取证。
「主侧」列一律指我们自己的重写侧。

| # | 活动 | 主侧S21 | S21原版 | S9.5 | S12 | S13 | S16 | OpenMU | MuEmu-CS | 判定 |
|---|---|---|---|---|---|---|---|---|---|---|
| A1 | **BloodCastle** | ○ GS：`BloodCastle` 0 命中；DS 仅 `RankingBloodCastle` 排名模板（head 0x3D）+ `EntryBloodCastle` 读列 | ● `CBloodCastle` 7 处（`shard_013#0x1402cf0c0` … `0x1402d20a0`），且 `0x1402d0610` 同时引用 `CScheduleManager` ⇒ 受调度 | ✓ 4 态 `BC_STATE_{NONE,CLOSED,PLAYING,PLAYEND}`（`BloodCastle.cpp:147/606-622`）+ 四段入场门（`BloodCastle.h:197/205-207`） | ✓ 同构（`Eventos/BloodCastle/BloodCastle.cpp:595-619 SetState`） | ✓（`BloodCastle.cpp:206 MainProc`，`BC_STATE_{BLANK,EMPTY,STAND,…}`） | ✓（`BloodCastle.cpp` + `ai_blood_castle.cpp`；`:525 QuestMUObjectiveUpdate(BLOOD_CASTLE_GATE_DESTROY)`） | ✓ `BloodCastleContext.cs:49` + `:198 OnGameStartAsync` / `:210 GameEndedAsync` / `:274 UpdateStateForAllAsync` | ✓ `BloodCastle.cs:66-615`（Closed→Open→Playing→Closed 全链 + `:357 OnTransition` 清场 + `:423 GiveReward` 名次结算 + `:82 TryAdd` 上限 10 + `:559 NPCTalk` 交武器判定） | **老季 5/6 + 原版有，我们 0** ⇒ 缺口 G-4 |
| A2 | **DevilSquare（普通场）** | ○ DS 仅 Final 报名/排名（`CDevilSquareFinalHandler.cs`、`CDSFGapHandlers.cs`） | ● `CDevilSquareNormal`（`shard_010#0x1401e71a0`）+ `[DevilSquareNormal][Load] Error Round Overflow room`（17 处源文件字面量） | ✓ `DevilSquare.cpp:315 SetState` + `:505 Run()`（`DevilSquare_NONE/CLOSE/OPEN/PLAYING`，`:621/:736/:820` 三迁移） | ✓ 同（`DevilSquare.cpp:300 SetState`） | ✓（`DevilSquare.cpp:195 MainProc`，`DS_STATE_{BLANK,EMPTY,STAND,…}`） | ✓（`DevilSquare.cpp:245 QuestMUObjectiveUpdate(DEVIL_SQUARE_CLEAR)`、`:246 (..._POINTS, score)`） | ✓ `DevilSquareContext.cs:20` + `DevilSquareStartPlugIn.cs` | ✓ `DevilSquare/DevilSquare.cs:88 OnTransition` + `DevilSquares.cs:151-194`（关卡管理器二层） | 缺口 G-5 |
| A3 | **DevilSquareFinal** | ◐ 有 `WZ_DevilSquareFinal_RenewPartyRank` + `CanPartyEnter` + `GetFinalPartyList`（DS 三件齐），无场地/回合 | ● `CDevilSquareFinal`（`shard_010#0x1401d6bf0/0x1401d6f40`）+ `[DevilSquareFinal][GDInsertRewardUser]` | ✓ `DevilSquareFinal.cpp`（3 文件族，`MaxEnterCount` @`.h:46`） | ✓ 同 | – 无 Final 文件 | ✓ `DevilSquare.cpp`（含 Final 分支） | – | – 无 Final 文件 | **DS 面已齐、GS 面 0** ⇒ 半成品（并入 G-5） |
| A4 | **ChaosCastle（含 Final）** | ◐ GS 仅 `MovementProtocol.cs:79/93` 走速限制；DS 0xE4/0xE7 落库齐 | ● `CChaosCastleSurvival`（`shard_010#0x1401b5e20`）+ `CChaosCastleFinal` 族 | ✓ 4 态 × 多房间（`ChaosCastle.cpp:30/53-75`）+ `ChaosCastleFinal.cpp:74-108`（`SetOpenTodaySchedule` 当天排期） | ✓ 同（`ChaosCastle.cpp:55-84`） | ✓（`ChaosCastle.cpp:171 MainProc`） | ✓ 最强：`ChaosCastleSurvival.cpp:9` 继承 `EventCommonMgr(STAGE)` + `:139 StartGround` + `:173` 双层联动 | ✓ `ChaosCastleContext.cs:30` + `ChaosCastleStatus.cs` | ✓ `ChaosCastles.cs:14 MaxPlayers=70` + `:63-100` 三层迁移（管理器→关卡逐级 Open） | 缺口 G-6 |
| A5 | **ITL 幻术神殿（含 Renewal/League）** | ◐ DS 11 个 `WZ_ITL_*`（`CITLHandlers.cs`，0xFB/A1-AC 已注册） | ● `IllusionTempleEvent_Renewal`/`Process_Renewal`（`shard_011#0x140226460-0x1402278f0`）+ `[ITR][IncreaseKillCount]` | ✓ 五件套（`IllusionTemple.cpp` + `LeagueEvent` + `LeagueProcess` + `*_Renewal` ×2） | ✓ 同五件 | ◐ 单文件（无 League/Renewal 分件） | ✓ `IllusionTemple.cpp` | ◐ 仅门票合成（`IllusionTempleTicketCrafting.cs`） | – `IllusionTemple` 仅 1 命中（数据/枚举），无活动类 | 缺口 G-7（Renewal 形态 S9.5/S12 已有 ⇒ **不是** S21 新增） |
| A6 | **CryWolf** | ○（仅属性槽 `CrywolfMVPScore`@3760，`GameObjectProperties.cs:536`） | ● `CCrywolf`（`shard_013#0x140328a70`） | ✓ 7 态 `CRYWOLF_STATE_{NONE,NOTIFY_1,NOTIFY_2,READY,START,END,ENDCYCLE}` + 20 槽 `m_StartTimeInfo`（`Crywolf.h:17-27/139`） | ✓ 同（14 文件） | ✓（`Crywolf.cpp:239 MainProc`，`:255-261` 态表） | ✓（`Crywolf.cpp` + `ai_crywolf.cpp`） | ◐ 2 命中（无玩法） | ✓ 三枚举（`Crywolf.cs:24 CrywolfAltarStates` / `:44 OccupationState` / `:50 CrywolfState`） | 缺口 G-8（**05c 未覆盖**） |
| A7 | **Doppelganger** | ○ | ● `CDoppelGanger`（`shard_010#0x1401f23d0`）+ `DoppelGangerRenewal.cpp` | ✓ 4 态 `DOPPELGANGER_STATE_{NONE,READY,PLAY,END}`（`DoppelGanger.h:26-29`）+ 怪群 `MonsterHerdStart`（`.cpp:1790`） | ✓ 同（12 文件） | – 0 文件 | ✓ 7 态含 PVE/PVP 分叉（`Doppelganger.cpp:484-514`） | ◐ 仅 4 张地图（`Doppelgaenger1-4.cs`） | ◐ 5 命中 | 缺口 G-9（**05c 只当反例，未做状态机**） |
| A8 | **Raklion（Battle of Selupan）** | ○ | ● `CRaklion` 15 命中（`shard_015#0x1403d8ce0`） | ✓ 12 态（`Raklion.h:16-28`：IDLE/NOTIFY_1/STANDBY/NOTIFY_2/READY/START_BATTLE/NOTIFY_3/CLOSE_DOOR/ALL_USER_DIE/NOTIFY_4/END/DETAIL） | ✓ 同（12 文件） | ✓（`Raklion.cpp:133 MainProc`，`:145-160` 态表） | ✓（5 文件） | ◐ 2 命中 | ✓ `BattleOfSelupan.cs:16` | 缺口 G-10（**05c 未覆盖**） |
| A9 | **Kanturu（Maya / Nightmare / Tower）** | ○ | ● `CKanturu` 47 命中（最厚，`shard_015#0x1403a4820`） | ✓ 6 态 + 6 槽时间表（`Kanturu.h:19-31`：NONE/BATTLE_STANDBY/BATTLE_OF_MAYA/BATTLE_OF_NIGHTMARE/TOWER_OF_REFINEMENT/END） | ✓ 同（24 文件） | ✓（`Kanturu.cpp:140 MainProc`） | ✓ 13 文件 + `ai_kanturu.cpp` | ◐ 3 命中 | ✓ **四子状态机**（`Kanturu.cs:71 KanturuStandBy` / `:24 BattleOfMayaState` / `:52 BattleOfNightmareState` / `:61 TowerOfRefinementState`） | 缺口 G-11（**05c 未覆盖**） |
| A10 | **ImperialGuardian（帝国要塞）** | ○（仅属性槽 `ImperialGuardianRenewallInstanceIndex`@5336，`GameObjectProperties.cs:713`） | ● `CImperialGuardian`（`shard_011#0x140239b70`）+ `ImperialGuardianRenewal.cpp` + 每周主属性表 | ✓ 4 文件 | ✓ 4 文件 | ✓ 2 文件 | ◐ `ImperialFortress.cpp`（`IMPERIAL_FORTRESS_STATE_{NONE,STANDBY,MOVE,END}` × Day × Zone；`:240/:305/:499/:741`） | ✓ 4 文件 | ✓ 嵌套态（`ImperialGuardian.cs:30 FortressZoneState` + `:43 ImperialZone : StateMachine<>` + `:207 FortressSubState`） | 缺口 G-13（05c 判「归属未定」，本轮定为本域） |
| A11 | **ArcaBattle（亚卡战场）** | ◐ DS 22 handler 已挂（`0xF8/3E`、`0xF8/3F` + 20 个 F8 类，`DataServerHost.cs:150-151/354-355/449-468`），GS 面 0 | ● `CArcaBattle`（`shard_009#0x140190fc0`）+ `[ArcaBattle] ArcaBattle Start` / `Error DayOfWeek` / `No Schedule Time Data` | ✓ 状态机（`ArcaBattle.cpp:500-623`，`SetState(0/1/2)`） | ✓ 4,375 行（`Eventos/ArcaBattle/ArcaBattle.cpp`，`:185-298` 公会 Buff 六函数） | ✓ 六态 `AB_STATE_{BLANK,EMPTY,SIGN1,SIGN2,READY,PARTY}`（`ArcaBattle.cpp:29/158-182`） | ◐ `ArkaWar.cpp:727`（命名不同） | ○ | ◐ 1 命中（数据/枚举） | 缺口 G-3（DS 已最全，缺 GS 状态机 + 星期调度 + Buff 生命周期） |
| A12 | **BombHunt** | ◐ DS `WZ_BombHuntSetSave/Select` 已挂，`Delete/LogSetSave` 仅模板 | ● `CBombHunt`（`shard_009#0x1401adab0`）+ `CheckTileState`/`GenerateBomb`/`pCBombHuntInfo` | ○ 0 命中 | ○ 0 命中 | ✓ 17 文件（`CBombHuntMng.cpp`/`CBombHuntInfo.cpp`/`CBombHuntDBSet.cpp`） | ◐ `MiniBomb.cpp`（小游戏化） | ○ | ○ | 缺口 G-14（**单季 S13**） |
| A13 | **DoubleGoer（双倍门）** | ○ | ● 未单列（属 DevilSquare 族邻域）【?】 | ◐ 仅地图索引（`user.h:144-147`），无活动文件 | – 0 文件 | ✓ 3 态 `DG_STATE_{EMPTY,STAND,START,CLEAN}`（`DoubleGoer.cpp:24/190-237`） | ◐ `EventCommon.h:222 struct DoubleGoerPlayer` + `NpcHandler.cpp:398 DoubleGoerEntrance`，无事件 cpp | ○ | ✓ `DoubleGoer.cs:8-78` | 缺口 G-15（**S13 + MuEmu-CS 双季**） |
| A14 | **Swamp of Darkness（BossZone）** | ○（仅属性槽 `SwampBossMonsterSummonTicket/Index/Status`@4496/4628/4632，`GameObjectProperties.cs:648-650`） | ● `SwampBossZone.cpp`（`[SwampBossZone][SetPosMonster] error`，`shard_017#0x1404a0250`）+ `SwampMonsterAI`（`[SwampMonsterAI][SummonPets]`，`#0x1404a0ec0`）+ `CGSwampOfDarknessMoveToBossZoneRecv`（`shard_012#0x140280270`） | ○ 0 文件 | ○ 0 文件 | ○ 0 文件 | ✓ 5 态 `SWAMP_OF_DARKNESS_STATE_{NONE,OPEN,BATTLE_1,BATTLE_2,END}`（`SwampOfDarkness.cpp:3-72`） | ◐ 1 命中（无玩法） | – 仅地图名（`MapInfo.cs:216 SilentSwamp`） | 缺口 G-16（**单季 S16**，但**原版有**） |
| A15 | **Ferea / NixiesLake（BossZone）** | ○ | ● `FereaBoss.cpp`/`FereaBossZone.cpp`/`NixiesLakeBoss(Zone).cpp`（各 3/3/3/2 处源文件字面量） | ○ | ○ | ✓ `FereaBoss*` 2 文件 | ✓ `ai_ferea.cpp` | ○ | ◐ 1 命中 | 缺口 G-17（**单季 S13**；原版有） |
| A16 | **MiniGame 族（MuRummy / Bingo / MineSweeper / BallsAndCows）** | ◐ DS 2 handler（`CMuRummyHandlers.cs`/`CMuRummyMngHandler.cs`，head 0x12），GS 0 | ● `MuRummyMng.cpp` 97 处字面量（最厚单模块） | ✓ `MuRummyMng.cpp` + `MuRummyInfo.cpp` | ✓ 同 | ✓ GS+DS `MuRummy.cpp` | ○ | ● **18 文件**：`MiniGameContext.cs:87-90 IsEventRunning` / `:149-153 TryEnterAsync` 状态门 / `:794/:803/:821` 三迁移 + 12 个 `I*ViewPlugin` 接口 | ✓ `Minigames/{MiniGame,MuRummy,JeweldryBingo,MineSweeper,BallsAndCows}.cs` + `Data/MiniGames/*.xml` 5 份 | 缺口 G-18（GS 面 0；OpenMU/MuEmu-CS 双季有通用小游戏框架） |
| A17 | **四转任务链 Quest4th** | ○（`Quest4th/4thQuest` 0 命中） | ● `Quest4Th` 路径项（`shard_016#0x140440320`，`GameServerInfo - Path.dat`）+ `Zone4thQuest` 区配置解析（`shard_012#0x140283330`） | ○ | ○ | ○ | ✓ 6 文件（`PlayerQuestEvolution.cpp` / `QuestMgr.cpp:36-236` 四张表 / `QuestDef.h:71-93`） | ○ | ✓ 11 态 `Quest4thInfo`（`Quests.cs:796-946`）+ 入口门（`QuestSystemServices.cs:234-259`） | 缺口 G-12（**S16 + MuEmu-CS + 原版三处**，最硬） |
| A18 | **Gens 阵营（非活动）** | ◐ DS 6 sub + 排名 + GS `MapMoveEngine.cs:428` 地图门禁 | ● `CGGensSystemInsertRecv` / `[DGGensSystemMemberRecv] Invalid Account` | ✓ `GensSystem.cpp` + `GensSystemProtocol.h`（GS+DS） | ✓ 同 | ✓ GS+DS | ◐ 仅协议位（`ServerLinkPacket.h:849`） | ○ | ✓ `Gens.cs:13-89`（join/rank/contribution 分层，125 行；**无战场事件**） | **非活动**：职责 = 阵营 + 声望 + 地图门禁（§一 I-18） |
| A19 | **CustomArena（竞技场）** | ○ | ● `CCustomArena`（`shard_013#0x140329040`）+ INI `CustomArenaSwitch/CustomArenaDamageRate/DuelArenaAnnounceSwitch` | ○ | ○ | ✓ `CustomArena.cpp:24/227 MainProc`（`CUSTOM_ARENA_STATE_{BLANK,EMPTY,STAND,…}`） | ◐ `BattleSoccer.cpp:483` 含 Arena 串 | ○ | ○ | 缺口（**单季 S13**，S21 配置化） |
| A20 | **Duel 决斗场** | ◐ 字段 + `CheckDuelWith` + 观战禁拾取；无帧层 | ● `RankingDuel` + `DuelArenaAnnounceSwitch` | ◐ DS 转发帧 | ◐ 同 | ● `DataServerProtocol.cpp:454` | ◐ 走聊天层 | ● 配置化 `DuelArea`/`DuelConfiguration` + 46 命中 | ✓ `DuelSystem.cs` | 半成品（05c 已判，维持） |
| A21 | **Labyrinth / CustomDungeonLeague** | ◐ DS 最全（`CLabyrinthHandler.cs` + `LabyrinthSettlement.cs` 含赛季六元组）；缺 `RewardState 0→1` | ● `[LabyrinthLeague][SetLeagueReward] Error League Type Unk` + `CGCustomDungeonLeagueEvent`（`0x1401c0f30/0x1401c4860/0x1401c4bb0`）+ `Labyrinth` 29 处字面量 | ○ 0 命中 | ○ | ✓ `Labyrinth.cpp`/`Info`/`Mission` + `LabyrinthDBSet.cpp` | ✓ `LabyrinthDimensions.cpp` + `ai_labyrinth_of_dimensions.cpp` | ○ | ○ | 缺口（并入 G-3 的「GS 玩法面 0」族） |
| A22 | **WossPvP / DngPvP** | ◐ DS 落库齐（`CWossPvPHandler.cs` / `CDngPvPPointHandler.cs`） | ● DS 0xfd/0x51、0x52、0xfd/0x07 | ○ | ○ | ○ | ○ | ○ | ○ | **S21 新增**（N-1/N-2）。注：`KillCount+=?` 无幂等键 |
| A23 | **Hunting 记录** | ◐ DS 4 SP（`CHuntingEtcHandlers.cs`） | ● `HuntingRecord_Start/Process`（`shard_004#0x14007b100/0x14007b210`） | ○ | ○ | ✓ `HuntingGrounds.cpp` + `HuntingRecord.cpp` | ✓ `HuntingRecord.cpp` | ○ | ○ | 缺口（**双季 S13+S16**） |
| A24 | **LandOfTrials（非活动）** | — | ◐ `CastleHuntZone`（`shard_012#0x140280270`） | ◐ `gObjMonster.cpp:4781` 掉落规则 | ◐ 同 | ◐ `User.cpp:3361` 非城主移出 | ◐ 6 命中 | ○ | ○ | ○ | **非活动**（§一 I-17）⇒ 归 D5b |

---

## 四、任务系统专项：目标推进链七季对照（10 行）

> 判定基准：**是否有运行时写者把「进度计数」+1，以及该写者挂在哪个事件上**。这是 05a G2 的核心。

| # | 环节 | 主侧S21 | S9.5 | S12 | S13 | S16 | OpenMU | MuEmu-CS | 判定 |
|---|---|---|---|---|---|---|---|---|---|
| Q1 | **击杀计数钩子**（怪物死亡 → 任务进度 +1） | ○ **零写者**：`QuestProgressTable` 只暴露 `TryInit/TryClear/ReadProgress`，唯一写口 `:91 TrySetCountForTest` 明标「仅供自检，生产路径不使用」 | ✓ `gObjMonster.cpp:1510 g_QuestInfo.AddMonsterKillCount(lpObj)` → `QuestInfo.cpp:789` | ✓ `gObjMonster.cpp:1592` → `QuestInfo.cpp:794` | ✓ `ObjectManager.cpp:5786 gQuestObjective.MonsterKill(lpTarget)` | ✓ `Monster.cpp:912-915`（`QUEST_MU_OBJECTIVE_MONSTER_KILL` + `_MONSTER_KILL_MAP` + `QuestGuidedMonsterKill`） | ✓ `PlugIns/QuestMonsterKillCountPlugIn.cs`（`AttackableGotKilledAsync`） | ✓ `Monster.cs:569 → Quests.cs:388 OnMonsterDie`；`:403-415` 计数 + 上限裁剪 `if(info.Count < sq.Count) info.Count++` + 逐杀提示 `SNotice "{name}: {cur}/{max}"` | **5 季有、2 季无（我们 + 无）** ⇒ G-1 |
| Q2 | **收集/上交判定** | ◐ `QuestProtocol.cs:330 CountInventoryItem`（只读计数，无扣除副作用） | ✓ `QuestInfo.cpp:409 GetQuestKillCount` + 上交 | ✓ 同 | ✓ `ItemManager.cpp:3444 gQuestObjective.CheckQuestObjectiveItemCount` + `Monster.cpp:153 MonsterItemDrop`（任务物品掉落） | ✓ 物品型 objective | ✓ `QuestItemRequirement` | ✓ `Quests.cs:266 AskType.Item` 分支 | 我们只有「数」没有「扣」与「任务物品掉落」 |
| Q3 | **对话触发**（NPC 对话推进/接受） | ○ 无 NPC 任务对话（只有 0xA0/0xA2 面板） | ✓ 三段式问答 `Quests.h:58 btDIALOG` / `:71 btDIALOGCLASS[7]` / `:83 PMSG_REQ_QUESTANSWER` | ✓ 同 | ✓ `Quest.cpp:193 NpcTalk` + `:239 CGQuestStateRecv` | ✓ `Player.cpp:5244-5245` 引导包分派 | ✓ `PlayerActions/Quests` | ✓ `QuestSystemServices.cs:202 CQuestNPCTalk` / `:220 CQuestNPCAccept`（单轮，无分支） | 我们有 0；S9.5/S12 有分支形态（老季独有 O-3） |
| Q4 | **到达判定**（到图/到坐标） | ○ | ○（无该目标类型） | ○ | ◐ `QuestWorldObjective.h:14-21` 五类型中无「到达」，靠 `SPECIAL` | ✓ `PlayerQuestGuided.cpp:466 QuestGuidedReachZone`（由客户端包 `SUBCODE_QUEST_GUIDED_REACH_TARGET` 上报 ⇒ **信任客户端**） | ◐ 地图驱动（`EnterQuestMapAction`） | ✓ `QuestSystemServices.cs:234-259`（`@char.MapID != Maps.LabyrinthEntrance` 服务端校验 + 队伍成员同图筛选） | 我们 0；**MuEmu-CS 是服务端校验、S16 是客户端上报** ⇒ 形态差异要点 |
| Q5 | **连击/累计型目标** | ○ | ○ | ○ | ◐ `QUEST_WORLD_OBJECTIVE_SKILL`（技能型，非连击） | ◐ `QUEST_MU_OBJECTIVE_*_POINTS`（分数型） | ○ | ○ | **七季均无「连击」独立目标型** ⇒ 任务书该项应视为「分数/技能型」的同族，本轮判「无此独立环节」 |
| Q6 | **进度落库（GS→DS）** | ◐ DS 有读（`CQuestHandler.cs:42`）**无写**；`Head=0x0C,SubHead=null`（`:13-14`）⇒ 原版写支 0x0C/0x30 会被当读处理 | ✓ GD 往返（`QuestInfo.cpp` 内 `GD/DG` 族） | ✓ 同 | ✓ 双向齐：`Quest.cpp:432 GCQuestKillCountSend` / `:459 DGQuestKillCountRecv` / `:486 GDQuestKillCountSend` / `:511 GDQuestKillCountSaveSend` | ✓ `PlayerDB.cpp:2359 SaveDBQuestGuided` | ✓ 随角色实体持久化 | ✓ `Quests.cs:556 Save(db)`（`QuestEXDto` + 击杀计数打包 `(Quest<<24|Monster<<8|Count)`，`:55-80 QuestKCInfo`） | ⇒ G-1（写侧） |
| Q7 | **进度载入（DS→GS，登录门）** | ○ 仅镜像属性名（`GameObjectProperties.cs:415 DBQuestGuideLoad` / `:416 DBMuQuestLoad` / `:789 QuestWindowsLoadDB`），无请求方 | ✓ `DSProtocol.cpp:1845 DB_ReqUserQuestInfo(aIndex)` | ✓ 同 | ✓ `Quest.cpp:27 Load` + DS `QuestWorld.cpp:25 GDQuestWorldRecv` | ✓ `PlayerDB.cpp:54 LoadDBQuestGuided(...PLAYER_LOGIN_QUERY_LOAD_GUIDED_QUEST)` | ✓ 随角色实体加载 | ✓ `Quests.cs:120-123`（从 `Quest_x.xml` 装 `Details` 与击杀计数）+ `Character.cs:1548 Quests.Save(db)` | ⇒ G-2（05a G10） |
| Q8 | **原版是否真有「事件→计数→存档→判定」闭环** | —（主侧注释自述原版写者未取证，`QuestProgressTable.cs:86-90`） | — | — | — | — | — | — | **半证**：载入支在（`shard_016#0x1404230c0 [DGQuestKillCountRecv]` 写 `*(v3+1904)+28/32/36`），清空/判定支在（`sub_140429DE0`/`sub_140429B90`），**但增量支与 GS→DS 请求支在 39 片伪码里均未定位**（`QuestSave/QuestInfoSave/GDQuestKillCount` 全 0）⇒ **05a G2 的「完整闭环已存在」应收窄**（§一 I-8） |
| Q9 | **每日任务 / 日限** | ○ `QuestDaily` 仅在 DS 列名与 `QuestWindowsRepository.UpdateDailyReset` 模板（无调用方） | ✓ `m_DailyQuest[30]`（`Quests.h`） | ✓ 同 | ○ | ○ | ○ | ○ | **2 季有（S9.5+S12）** ⇒ 缺口（并入 G-2 面板族） |
| Q10 | **任务重置（GM 命令族）** | ○ 0 实现（`CommandResetProtocol.cs` 只做洗点） | ✓ `QuestInfo.cpp::ReSetQuestState` | ✓ 同 | ◐ `QuestObjective.cpp::RemoveQuestObjective` + `Quest.cpp:168 CheckQuestListState` | ◐ `PlayerQuestMU.cpp:103 RemoveQuestMU` / `QuestGuidedGiveUpChapter` | ◐ `QuestCancelAction` | ○ | ⇒ G-2（05a G11 维持） |

**对 05a「除扣钱类任务外永远达不到阈值」的裁定：证实（在我们侧）。**
理由链：① 生产路径唯一写口 `QuestProgressTable.TrySetCountForTest` 明标不使用（`:86-100`）；② `InitQuestProgress`（`QuestProtocol.cs:466`）只置 0；
③ `ReadProgress`（`:417`）读的是从未被递增的槽；④ Type2 扣钱判定走 `TryConsumeMoney`（`QuestProtocol.cs`，05a F6）不依赖计数 ⇒ **Type1/4 目标族恒不可达，Type2 恒可达**。结论与 05a 一致，且本轮补上了「主侧自述」这一手证据。

---

## 五、【缺口】老季有 + S21 原版有 + 我们没做/半成品（18 条）

> 排序 = 影响 × 可复用度。每条都给「老季 ≥2 季坐标」或明确标「单季」。

| # | 功能 | 老季证据（≥2 季；单季已标） | 主侧现状 | 影响 | 建议 |
|---|---|---|---|---|---|
| G-1 | **任务击杀/收集进度写侧**（事件 → 计数 +1 → 落库） | S9.5 `gObjMonster.cpp:1510`→`QuestInfo.cpp:789`；S12 `:1592`→`:794`；S13 `ObjectManager.cpp:5786`；S16 `Monster.cpp:912-915`；MuEmu-CS `Monster.cs:569`→`Quests.cs:388` （**5 季**） | `QuestProgressTable` 无生产写者；DS 0x0C 写支缺 | ★★★★★ 老任务链玩不通 | 在 `CombatPipeline` 怪物死亡处挂一个 `QuestProgressSink.Advance(monsterClass)`，按 `QuestObjectiveTable` 的 Type 分派；同时补 DS `0x0C/0x30` UPSERT |
| G-2 | **新任务面板族 GS 面**（QuestWindows / MUQuest / QuestGuide / QuestExp / QuestWorld 五支 + 日限 + 登录门 + 重置） | S16 `PlayerQuestMU.cpp:80/91/103` + `PlayerQuestGuided.cpp:61/267/309/417/466`；S9.5/S12 `QuestExp*` 六文件 + `m_DailyQuest[30]` + `DSProtocol.cpp:1845`（**2 季 + S16**） | 五支全在 DS 侧只搬字节；GS 侧 0 协议 0 状态机 | ★★★★☆ 面板能存不能玩 | 见 05a G3-G7/G10/G11 的补实现要点（本轮无新增反驳） |
| G-3 | **活动状态机 + 星期调度 + 公会 Buff 生命周期**（ArcaBattle 为主，含 Labyrinth League） | S12 `ArcaBattle.cpp:185-298`；S13 `ArcaBattle.cpp:29/158-182`（六态）；S9.5 `ArcaBattle.cpp:500-623`（**3 季**） | DS 22 handler 最全；GS 0 | ★★★★★ 亚卡战场不可玩 | 按 `AB_STATE_{BLANK,EMPTY,SIGN1,SIGN2,READY,PARTY}` 落 `MainProc()`，排期接 F1 |
| G-4 | **BloodCastle 本体** | S9.5 `BloodCastle.cpp:147/606-622` + `BloodCastle.h:197/205-207`；S12 `Eventos/BloodCastle/BloodCastle.cpp:595-619`；S13 `BloodCastle.cpp:206 MainProc`；S16 + MuEmu-CS + OpenMU（**5+ 季**） | GS 0；DS 仅排名模板 | ★★★★★ | MuEmu-CS `BloodCastle.cs:66-615` 是最完整的可抄实现（报名/上限/四类怪钩子/子态帧/名次结算/清场全齐） |
| G-5 | **DevilSquare 普通场（含房间回合）** | S9.5 `DevilSquare.cpp:315/505/621/736/820`；S12 `:300`；S13 `:195 MainProc`；S16 `:245-246`；OpenMU + MuEmu-CS（**5 季**） | 仅 Final 报名/排名 | ★★★★★ | Final 支已齐，先做 Normal 的 open/close + 限次 + 结算写 `RankingDevilSquare`（0x3F 模板即有真实调用方） |
| G-6 | **ChaosCastle（含 Survival/Final）** | S9.5 `ChaosCastle.cpp:53-75` + `ChaosCastleFinal.cpp:74-108`；S12 `:55-84`；S13 `:171`；S16 `ChaosCastleSurvival.cpp:9/139/173`；OpenMU + MuEmu-CS（**6 季**） | GS 仅走速限制；DS 落库齐 | ★★★★★ | 抄 S16 的「Mgr 态 + Ground 态」双层 + MuEmu-CS `ChaosCastles.cs:63-100` 的三层迁移 |
| G-7 | **ITL 幻术神殿（Renewal/League）本体** | S9.5 五件套；S12 同；S16 `IllusionTemple.cpp`（**3 季**；S13 单文件形态） | DS 11 sub 齐；GS 0 | ★★★★☆ | 门槛最高（锦标赛对阵 + 变身/惩罚 + 公会积分） |
| G-8 | **CryWolf 本体** | S9.5 `Crywolf.h:21-27` + `.cpp` 状态机；S12 同；S13 `:239 MainProc`；S16 `Crywolf.cpp`+`ai_crywolf.cpp`；MuEmu-CS 三枚举（**5 季**） | 仅属性槽 `CrywolfMVPScore` | ★★★★☆ | 7 态 + 祭坛/占领三枚举；MuEmu-CS `Crywolf.cs:24/44/50` 可直接对位 |
| G-9 | **Doppelganger 本体** | S9.5 `DoppelGanger.h:26-29` + 怪群；S12 同；S16 `Doppelganger.cpp:484-514`（7 态 PVE/PVP）；MuEmu-CS（**4 季**） | 0 | ★★★☆☆ | 注意 R7：与 S21 的「兽群副本」同名不同职责，须按状态机阶段比对 |
| G-10 | **Raklion（Selupan）本体** | S9.5 `Raklion.h:16-28`（12 态）；S12 同；S13 `:133`；S16；MuEmu-CS（**5 季**） | 0 | ★★★☆☆ | 12 态里 `CLOSE_DOOR`/`ALL_USER_DIE` 是 BOSS 战特有边 |
| G-11 | **Kanturu（Maya/Nightmare/Tower）本体** | S9.5 `Kanturu.h:19-31`；S12；S13 `:140`；S16；MuEmu-CS 四子状态机（**5 季**） | 0 | ★★★☆☆ | 原版是最厚单模块（47 命中），优先级可缓 |
| G-12 | **四转任务链 Quest4th（11 态 + 实例副本入口）** | S16 `PlayerQuestEvolution.cpp` + `QuestMgr.cpp:36-236` + `QuestDef.h:71-93`；MuEmu-CS `Quests.cs:796-946` + `QuestSystemServices.cs:234-259`（**2 季 + 原版**） | 0 | ★★★★☆ | 结构最清晰：Talk→SetReg→Summon→FinalBattle 的实例推进，且带队伍共享与「同图 + 任务态」双门 |
| G-13 | **ImperialGuardian（Day×Zone×State 阶梯）** | S9.5/S12 各 4 文件；S16 `ImperialFortress.cpp:240/305/499/741`；MuEmu-CS 嵌套态（**4 季**） | 仅属性槽 | ★★★☆☆ | Day×Zone 是七天开图阶梯，属「活动区进度」而非单场副本 |
| G-14 | **BombHunt 场地状态机** | **单季**：S13 `CBombHuntMng.cpp`/`CBombHuntInfo.cpp`/`CBombHuntDBSet.cpp`（17 文件） | DS 2/4 SP 已挂 | ★★☆☆☆ | 可后置 |
| G-15 | **DoubleGoer 本体** | S13 `DoubleGoer.cpp:24/190-237`；MuEmu-CS `DoubleGoer.cs:8-78`（**2 季**；S16 仅 NPC+模板） | 0 | ★★☆☆☆ | 三态极简（EMPTY/STAND/START/CLEAN） |
| G-16 | **Swamp of Darkness（BossZone + 怪物 AI）** | **单季**：S16 `SwampOfDarkness.cpp:3-72`（5 态） | 仅 3 个属性槽 | ★★★☆☆ | 原版有 BossZone 位点/召唤宠物/AI 三件，优先级应高于「单季」标签 |
| G-17 | **Ferea / NixiesLake BossZone** | **≥2 季（红队复核升级）**：S13 `FereaBoss*` 2 文件 + `CNixiesLakeBoss{Zone}.cpp/.h` 4 文件；S16 `ai_nixies_lake.cpp` 155 行 AI 态机 + `NixiesLake.cpp`/`.h`（21 文件含 nixies token）；S9.5/S12 = 0 | 0 | ★★☆☆☆ | 原版 `FereaBossZone`/`NixiesLakeBossZone` 各自 3/2 处字面量 ⇒ 同为 BossZone 形态，可与 G-16 共用一个 BossZone 基类 |
| G-18 | **通用小游戏框架（MiniGame）GS 面** | OpenMU 18 文件（`MiniGameContext` + 12 个 ViewPlugin 接口）；MuEmu-CS 5 个小游戏 + 5 份 XML；S9.5/S12/S13 MuRummy（**3 季 + 2 季**） | GS 0；DS 2 handler | ★★☆☆☆ | OpenMU 的 `MiniGameContext` 是最省力的抽象（状态门 + 插件视图 + 独立 Dispose） |

**附带**：`F5 入场限次的写/扣/清零` 单列不成条（已并入 G-4~G-11 的实现要点），但它是**横切缺口**：`CEventEntryLimitHandler` 只读 5/9 列、无写、无扣、无日清（`CEventEntryLimitHandler.cs:38/54`），而原版有 9 列 + 8 条 UPDATE + 每日 DELETE，S16 有 `LoadDBEventCount/SaveDBEventCount`（含 `Day`）。**建议先做这一条**，因为它不改任何活动逻辑就能让「限次」生效。

---

## 六、【S21 新增】七季全无（**9 条**；原报 10 条，N-8 已被红队复核推翻并并入 §五 G-17）

> 检索台账格式：目录 → ≥3 组词 → 命中数（均为 `--include=*.cpp/*.h/*.cs`，排除 Library/Boost）。

| # | 功能 | 七季检索台账 | 主侧实现 |
|---|---|---|---|
| N-1 | **WossPvP**（3v3 房间赛） | S9.5/S12/S13/S16/MuEmu-CS/OpenMU 目录下 `WossPvP` 命中 **0/0/0/0/0/0** | ◐ 仅 DS（`CWossPvPHandler.cs`，0xfd/0x51、0x52） |
| N-2 | **DngPvP 点数** | 同上 6 个目录 `DngPvP` 命中 **0/0/0/0/0/0** | ◐ 仅 DS 三点数 SQL（`CDngPvPPointHandler.cs`，0xfd/0x07） |
| N-3 | **EventEntryLimit 统一限次表**（一张表 + 按 EventType 统一写帧） | `EventEntryLimit` 6 目录 **0/0/0/0/0/0**；老季形态是分散的 `EGReqBloodCastleEnterCount`（S9.5）/`PlayerEventEnterCountMap`（S16）/`EnterCount` 字段（S13/MuEmu-CS）⇒ **结构收敛是 S21 新增** | ◐ 只读 5 列 |
| N-4 | **PkLimit 封禁 + TotalPKCount 累加** | `PkLimit`/`TotalPKCount` 6 目录 **0/0/0/0/0/0**（OpenMU 亦 0） | ● DS 读写齐（`CPkLimitHandler.cs` 0xFD/30、`CPkLimitWriteHandler.cs` 0x31、`SqlTemplateHandler.cs:223` 0xE3）；GS 仅 `Viewport.cs:198/1037` 读 PK 等级 |
| N-5 | **BattleCore 独立服（角色+背包迁移）**【措辞已按 X10 缩窄】 | `BattleCore` 6 目录 **0/0/0/0/0/0** **文件级**命中（S9.5/S12 仅 `DSprotocol.cpp` 协议枚举；S13 仅 `ServerInfo.cpp:292` 类型位）⇒ **「服类型位 + 独立部署为第 4 类服」是 S21 新增**；但**「角色/背包跨库复制」职责是老季早有**（S9.5 `configread.cpp:130 SERVER_BATTLECORE=4` + `:85 m_BattleCoreDB` + `DSprotocol.cpp:6455/6574`；S13 `BattleCore.dat` + `EventProtocol.cpp:12`；MuEmu-CS `Constants.cs:24` + `EventServices.cs:251`）⇒ 该职责归 15b G10 缺口，不算新增 | ◐ INI 2 项 + DS 跨库搬表 |
| ~~N-8~~ | ~~**NixiesLake BossZone**~~ **【红队复核 P1 推翻】** `Nixies` 6 目录并非 0/0/0/0/0/0：**S13 = 4**（`GameServer/GameServer/CNixiesLakeBoss.cpp/.h`、`CNixiesLakeBossZone.cpp/.h` 全量运行时，boss.cpp 78 行 / bosszone.cpp 275 行）；**S16 = 21**（`ai_nixies_lake.cpp` 155 行独立 AI 态机 + `NixiesLake.cpp`、`*.h`）；**S9.5/S12 = 0**、MuEmu-CS/OpenMU 0 ⇒ 二季实装，按 R1 **不属七季全无**；与 FereaBoss 并题移入 §五 **G-17，并由「单季」升「≥2 季」** | ○（实为**缺口**，见 G-17） |
| N-6 | **CustomDungeonLeagueEvent（League 通用容器）** | `CustomDungeonLeague` 6 目录 **0/0/0/0/0/0** | ○ 仅 `FeatureCatalog.cs:79` 登记（`planned`，文件不存在） |
| N-7 | **RankingDuel / SNSData / CustomArena 排名族** | 对 S13 **不是**新增（`DataServerProtocol.cpp:454/324/501`）；对其余 5 季 **0 命中** | ◐ DS 三条模板（head 0x3C/0x4E/0x55） |
| N-9 | **QuestWindows（3 窗口 × 5 计数 + 日限列）** | `QuestWindows`/`QuestDaily`/`QuestCnt_`/`QuestNum_`/`QuestStart_`：S9.5/S12/S13/S16/MuEmu-CS **全 0**（本轮新增 MuEmu-CS 0 命中，补强 05a N1） | ◐ 仅 DS 25 列 UPSERT；GS `QuestWindowsManager.cs` 19 行只打日志（XML 文件不存在） |
| N-10 | **AnniversaryEvent 复用任务列（0x10/0x57）** | 6 目录 `AnniversaryEvent` 与任务列复用 **0**（玩法本体属 D7） | ◐ DS 保存支（`CAnniversarySaveHandlers.cs:121-218`） |

> **反面登记（避免误判为新增）**：`QuestGuide`（S16 `PlayerQuestGuided.cpp` 有近似，05a N3 已诚实登记为「仅 S16 有」）、
> `MUQuest`（S16 `PlayerQuestMU.cpp`）、`IllusionTemple *_Renewal`（S9.5/S12 已有）、`ImperialGuardianRenewal 每周属性`（老季有，S21 加轮换）。

---

## 七、【老季独有】老季有 + S21 原版没有（4 条 + 1 条反例，附伪码/词表反证）

| # | 功能 | 老季证据（file:line + 一句话职责） | S21 原版反证（检索坐标 + 命中数） |
|---|---|---|---|
| O-1 | **NPC 三段式问答任务链**（对话 → 三选一回答 → 接受/结束 → 界面） | S9.5 `Quests.h:58 btDIALOG` / `:71 btDIALOGCLASS[7]` / `:83 PMSG_REQ_QUESTANSWER` + `:201 CGReqDialog`；S12 同结构（`Quests.cpp:32-128` 装载）⇒ **职责 = 任务以「NPC 对话 + 分支回答」推进，而非面板列表** | `AnsFirst/AnsSecond/AnsThird/DialogClass/QuestDialog/DailyQuest` 六词在 39 片 GS 伪码 **全 0**；S21 只有 `CGQuestNpcKeeper/NpcWarewolf`（物品寄存）与 `QuestWindows` 面板族 ⇒ 置信由「低」升「中」（§一 I-9）。**不补**（客户端已无对应界面） |
| O-2 | **Eledorado 金币/经验事件场** | S9.5 `GameServer/EledoradoEvent.cpp`（2 文件命中）；S12 同（2 文件）⇒ **职责 = 定时刷「金币怪」让玩家抢** | `Eldorado`/`Eledorado` 39 片 GS + DS **全 0**。不补 |
| O-3 | **DragonHerd 怪物群事件族** | S9.5 `CEventManagement::StartEvent` 分派 `EVENT_ID_DRAGONHERD`（`EventManagement.cpp:234`）+ 2 文件；S12 同（2 文件）⇒ **职责 = 按 EventKind 注册的可独立启停的怪群入侵** | `DragonHerd`/`UnderTroop` **0**；但 `Invasion` 9 命中 ⇒ S21 把该族**收敛成统一 Invasion**（形态合并，非能力丢失）。**不补**，但需在活动配置里确认 Invasion 是否覆盖怪群语义 |
| O-4 | **S16 进化任务 + 活动副本目标族** | S16 `QuestDef.h:71-85`（把 `CHAOS_CASTLE_CLEAR`/`PLAYER_KILL`/`BLOOD_CASTLE_*`/`DEVIL_SQUARE_*` 当任务目标）+ `PlayerQuestEvolution.cpp:31/83/847` + `QuestMgr.cpp:36-236` ⇒ **职责 = 任务目标直接挂在活动事件上（跨系统耦合）** | `QuestEvolution` 39 片 GS **0**；`Evolution` 22 命中经逐一核对全是 `EvolutionMonster*`（进化怪事件，属另一域）⇒ 确认不存在 |
| O-5 | **WhiteWizard 归为「非独有」的反例说明** | S9.5/S12 有（各 2 文件），但 **MuEmu-CS 也有**（`Events/WhiteWizard/WhiteWizard.cs:13`，`Trigger(Closed, FromDays(1))`）⇒ 第三季在场，**不能判独有**；S21 原版 `WhiteMage` 0 命中 ⇒ 该形态在 S21 被 `Invasion` 吸收 | 列此条是为了**防止把「双季有」当「独有」**（R7 陷阱实证） |

---

## 八、结构性差异 + 根因 + 方法学 + 证据索引

### 8.1 同职责不同形态对照（4 组）

| 职责 | 形态 A | 形态 B | 形态 C | 判同异要点 |
|---|---|---|---|---|
| 调度 | **状态机自续**（MuEmu-CS `OnTransition` 里 `Trigger(下一态, 时长)`，无外部时钟表） | **时段表 + tick 求最小下次**（S21 `CScheduleManager`、S13 `ScheduleManager`） | **事件表 + 单入口分派**（S16 `Start(event_id,dur,notify,invasio)`） | A=闭链、C=开链、B=外部驱动。我们三者皆无 ⇒ 缺口成立 |
| 活动启用 | **2 维表** `bEventTable[serverType][eventType]`（S9.5） | **返回码门控** `sub_1401BB000()→1/2/3`（S21） | **运行期开关** `SetEventEnable`（MuEmu-CS） | 三者职责同（决定本服跑哪些活动） |
| 入场限次 | **每角色计数落库**（S16 `Load/SaveDBEventCount` + `Day`；S21 `EventEntryLimit` = 每角色已用） | **上限定义表**（S16 `event_enter_count` → `m_event_enter_count_map`） | **专用帧往返**（S9.5 `EGReq/EGAnsBloodCastleEnterCount`） | ★R7 陷阱：`EventEntryLimit` ≠ `event_enter_count`，前者是**用量**、后者是**上限**。两侧都缺才是缺口 |
| 任务进度归属 | **客户端上报到达**（S16 `SUBCODE_QUEST_GUIDED_REACH_TARGET`） | **服务端校验地图**（MuEmu-CS `MapID != LabyrinthEntrance`） | **无到达型**（S13 五目标类里无此型） | 安全语义不同：A 可被伪造，B 不可 |

### 8.2 「DS 齐 GS 零」的根因（逐活动一致性检验）

**不是「DS 做完了、GS 没做」，而是「请求-响应型做全了、定时/状态驱动型全缺」。** 检验表：

| 功能 | 交互形态 | 主侧状态 | 是否符合假设 |
|---|---|---|---|
| 任务面板 0xA0/0xA2 | 请求→响应（单帧闭链） | ● 完整（位图 2bit×200 + 判定 + 发奖 Type1/2/8/16/32/64） | ✔ |
| CC 走速限制 | 移动帧内同步校验 | ● `MovementProtocol.cs:93` | ✔ |
| 决斗互指 | 攻击/拾取时同步校验 | ● `GameObject.cs:397`（判定有、流程无） | ✔（流程需计时 ⇒ 缺） |
| 观战禁拾取 | 拾取帧内同步门 | ● `ItemGetGuards` | ✔ |
| Gens 地图门禁 | 传送帧内同步门 | ● `MapMoveEngine.cs:428` | ✔ |
| 活动 DS 落库 | 单帧 → 单 SQL | ● 122 个 handler 全此形态 | ✔ |
| **一切活动本体** | **需 tick + 多阶段状态 + 地图属性 + 怪物生成** | **○** | ✔ |
| 任务进度推进 | 需挂在怪物死亡事件上（跨帧状态） | ○ | ✔ |

⇒ **根因 = 重写侧的分发器是「每帧一 handler」的扁平结构**（`HeadDispatcher.cs:84` 键 = `head<<8|sub`），
没有「对象生命周期 + 全局 tick + 状态槽」这一层；凡功能可写成「收帧→算→回帧」的都被做全了，凡需要**跨帧记忆**的都空着。
**这条根因在每个活动上一致**（18 条缺口里 15 条属此类），例外只有 `QuestWindows/MUQuest` 这类「其实是面板但没有面板协议」的（属协议面缺失，另一根因）。
⇒ 补做顺序建议：**先补一个 `EventLoop`（tick + 状态槽 + 启停表），再逐活动填业务**；否则每个活动都要自带计时器，重复 18 次。

### 8.3 方法学

**检索词（本轮实际用过）**
- 主侧：`BloodCastle|DevilSquare|ChaosCastle|IllusionTemple|Crywolf|Doppel|Swamp|Ferea|Nixies|ArcaBattle|ImperialGuardian|Raklion|Kanturu|DoubleGoer|BombHunt|BattleCore|Gens|Duel|CustomArena|MiniGame|Scheduler|EventManager|EventState`（89 个 `.cs` 全扫，大小写不敏感）。
- S21 原版：`_verify_helper.py search`（39 片 `shard_*.json` 全量）+ 类名 `C[A-Z]\w+` + **内嵌源文件名 `.cpp"` 正则**（252 处、30 个文件名）+ 配置键（`Quest4Th`/`Zone4thQuest`/`SwampOfDarknessBoss`）。
- 老季：文件名扫描（`find -iname "*<Activity>*"`）+ 状态枚举（`*_STATE_`）+ 迁移函数（`SetState|OnTransition|MainProc|Trigger`）+ 钩子（`AddMonsterKillCount|MonsterKill|OnMonsterDie`）。
- MuEmu-CS 专属：`StateMachine<`、`: Event`、`OnTransition`、`TryAdd`、`OnMonsterDead`。

**漏网风险（诚实登记）**
1. **路径口径**：任务书给的主侧是 `S21/ServerSource/src`，但该树是 **capture-first slice-1 脚手架**（`GameServerHost.cs:5-9` 自述「all game handlers are intentionally out of scope」，14 个 `.cs`，2026-08-18），真正的重写在 `S21-GameServer/src`（89 个 `.cs`，2026-10-17）与 `S21-DataServer/src`（122 handler）。**本报告按后者审计**，与 05a/05c 一致。若按任务书字面路径，结论会退化成「全是缺口」——属口径错误，不是事实。
2. **`Quest4th` 的 GS 侧状态机未读全**：只确认 `Quest4Th` 路径项（`shard_016#0x140440320`）与 `Zone4thQuest` 区解析（`shard_012#0x140283330`），**未定位其 11 态实现函数** ⇒ A17 的「原版 ●」依据是「配置项 + 路径项齐备」，比老季坐标弱一档。
3. **`DoubleGoer` 在 S21 原版的载体未定**：`DoubleGoer` 0 命中，但它是 DevilSquare 的镜像玩法，可能被并入 DS 族 ⇒ A13 原版格标 `?`。
4. **DS 注册冲突只枚举 229/305 条**（`Head => _head` 动态头 76 条未解析）⇒「0 冲突」结论限于静态可解析部分；但足以推翻 05c 那条。
5. **`A2/A3` 的 S16 «Final» 分叉未逐行**：S16 只有一个 `DevilSquare.cpp`，Final 是否内含未读全文 ⇒ 标 ◐。
6. **S9.5/S12 的 `AttackEvent` 族与 `Invasion` 的语义包含关系未逐行比对** ⇒ 只判「形态合并」，未判「能力等价」。
7. **05c 的「24/66 条 FeatureCatalog 指向不存在文件」本轮未复核**；⇒ **2026-10-25 结案（订正单 R5 · 本 lane 现跑）**：**本轮已复核，且该 24 条已不复现**——`8a6a5f1`「FeatureCatalog 指向现役」+ `0b30869`「状态同步」两轮把 catalog 改指现役文件。现值：条目 **66**（`grep -o 'new FeatureEntry' S21-DataServer/src/FeatureCatalog.cs | wc -l`）、`HandlerFile` 空串 **13** 条 + 大小写不符 **1** 条（`Handlers/CPKLimitHandler.cs` vs 实体 `CPkLimitHandler.cs`）⇒ **14 条不可用，非 24 条不存在**；状态分布 `sql-ready 36 / implemented 16 / retired 14 / planned 0` ⇒ 下面点名的四条**已从 `planned` 改为 `implemented`** 且指向存在的文件（`CCustomDungeonLeagueEvent`→`Handlers/SqlTemplateHandler.cs:97`、`CIllusionTempleLeagueEvent`/`CIllusionTempleLeagueProcess`→`Handlers/CITLHandlers.cs:53/87`、`CHuntingRecord`→`Handlers/CHuntingEtcHandlers.cs:49`）。⚠ **但 R5 的禁令不变**：36/66 仍是 `sql-ready`，它照样掩盖"写侧缺失"，完成度不得从本台账取，只能从 `DataServerHost.cs` 注册表 + 代码反推。原记录（保留）：只确认 `CCustomDungeonLeagueEvent`（`:79`）、`CIllusionTempleLeague*`（`:37/:69`）、`CHuntingRecord`（`:33`）四条仍为 `planned` + 文件不存在。
8. **`_三季逐函数对比/build/verdicts.json` 仍不用于本域**（key 是我方符号、不含活动名、中文乱码），与 05c §九-8 一致。

### 8.4 证据索引（编号 | file:line | 原文摘句 ≤30 字）

| 编号 | 位置 | 摘句 |
|---|---|---|
| E-01 | `S21-GameServer/src/QuestProgressTable.cs:91` | `internal bool TrySetCountForTest` |
| E-02 | `S21-GameServer/src/QuestProgressTable.cs:88` | `不冒充原版行为`…`写者**未取证**` |
| E-03 | `S21-GameServer/src/QuestProgressTable.cs:117` | `CurrentQuestIndex == questId && GetQuestIndex(...)` |
| E-04 | `S21-GameServer/src/QuestProtocol.cs:417` | `have = session.QuestProgress.ReadProgress(...)` |
| E-05 | `S21-GameServer/src/MovementProtocol.cs:79` | `IsChaosCastleMap(int mapNumber) =>` |
| E-06 | `S21-GameServer/src/MovementProtocol.cs:93` | `IsChaosCastleWalkLimited(int mapNumber, uint nowTickMs` |
| E-07 | `S21-GameServer/src/GameObject.cs:397` | `public bool CheckDuelWith(GameObject other)` |
| E-08 | `S21-GameServer/src/GameServerConfig.cs:11` | `public int IsBattleCoreServer { get; init; }` |
| E-09 | `S21-GameServer/src/GameObjectProperties.cs:536` | `new("CrywolfMVPScore", 3760, Kind.I32` |
| E-10 | `S21-GameServer/src/GameObjectProperties.cs:648` | `new("SwampBossMonsterSummonTicket", 4496` |
| E-11 | `S21-GameServer/src/GameObjectProperties.cs:713` | `new("ImperialGuardianRenewallInstanceIndex", 5336` |
| E-12 | `S21-GameServer/src/GameObjectProperties.cs:569` | `new("loadEventEntryLimit", 4036, Kind.Bool` |
| E-13 | `S21-DataServer/src/Handlers/CQuestHandler.cs:13` | `public byte Head => 0x0C;` / `:14 SubHead => null` |
| E-14 | `S21-DataServer/src/Handlers/CEventEntryLimitHandler.cs:38` | `SELECT EntryBloodCastle, EntryChaosCastle, …` |
| E-15 | `S21-DataServer/src/Handlers/CArcaBattleHandler.cs:14` | `public byte Head => 0xF8;` / `:15 SubHead => _sub` |
| E-16 | `S21-DataServer/src/DataServerHost.cs:150` | `new CArcaBattleHandler(0x3E, …)` |
| E-17 | `S21-DataServer/src/DataServerHost.cs:403` | `SqlTemplateHandler(0x3E, null, "…RankingChaosCastle"` |
| E-18 | `S21-DataServer/src/Handlers/HeadDispatcher.cs:37` | `前者从此永不派发` |
| E-19 | `S21-DataServer/src/Handlers/HeadDispatcher.cs:76` | `public int ConflictCount => _conflicts.Count` |
| E-20 | `S21-DataServer/src/DataServerHost.cs:660` | `using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5))` |
| E-21 | `S21-GameServer/src/GameServerHost.cs:4210` | `using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5))` |
| E-22 | `S21-GameServer/src/QuestWindowsManager.cs` | 19 行，只有 `Load()` 打日志 |
| E-23 | `ida_pseudo/GameServer_pseudo/shard_010.json#0x1401b2ba0` | `CScheduleManager`（vftable，19 处引用之一） |
| E-24 | `shard_010.json#0x1401b5e20` | `CChaosCastleSurvival` |
| E-25 | `shard_010.json#0x1401e71a0` | `CDevilSquareNormal` |
| E-26 | `shard_013.json#0x1402cf0c0` | `CBloodCastle` |
| E-27 | `shard_013.json#0x1402d0610` | `CBloodCastle` ∧ `CScheduleManager`（同一函数） |
| E-28 | `shard_009.json#0x1401adab0` | `CBombHunt` |
| E-29 | `shard_013.json#0x140328a70` | `CCrywolf` |
| E-30 | `shard_010.json#0x1401f23d0` | `CDoppelGanger` |
| E-31 | `shard_011.json#0x140239b70` | `CImperialGuardian` |
| E-32 | `shard_015.json#0x1403a4820` | `CKanturu` |
| E-33 | `shard_015.json#0x1403d8ce0` | `CRaklion` |
| E-34 | `shard_009.json#0x140190fc0` | `CArcaBattle` |
| E-35 | `shard_016.json#0x1404230c0` | `[DGQuestKillCountRecv] Invalid Account` |
| E-36 | `shard_017.json#0x1404a0250` | `[SwampBossZone][SetPosMonster] error` |
| E-37 | `shard_017.json#0x1404a0ec0` | `[SwampMonsterAI][SummonPets]` |
| E-38 | `shard_016.json#0x140409170` | `[ ITR ] [IncreaseKillCount]` |
| E-39 | `shard_012.json#0x140283330` | `Zone4thQuest` |
| E-40 | `shard_016.json#0x140440320` | `Quest4Th`（`Path.dat` 键） |
| E-41 | `S9.5/zSources/GameServer/gObjMonster.cpp:1510` | `g_QuestInfo.AddMonsterKillCount(lpObj)` |
| E-42 | `S9.5/zSources/GameServer/QuestInfo.cpp:789` | `BOOL CQuestInfo::AddMonsterKillCount` |
| E-43 | `S12/GameServer/GameServer/gObjMonster.cpp:1592` | `AddMonsterKillCount(lpObj)` |
| E-44 | `S13/.../GameServer/ObjectManager.cpp:5786` | `gQuestObjective.MonsterKill(lpTarget)` |
| E-45 | `S16/Game/Monster.cpp:912` | `QUEST_MU_OBJECTIVE_MONSTER_KILL` |
| E-46 | `S16/Game/EventManager.cpp:311` | `void CEventMgr::Start(uint8 event_id, uint32 duration` |
| E-47 | `S16/Game/EventManager.cpp:176` | `void CEventMgr::LoadEventEnterCount()` |
| E-48 | `S16/Game/PlayerDB.cpp:2232` | `void Player::SaveDBEventCount(SQLTransaction & trans)` |
| E-49 | `S9.5/zSources/GameServer/configread.h:55` | `GetStateFromEventTable(int iServerType, int iEventType)` |
| E-50 | `S9.5/zSources/GameServer/BloodCastle.h:205` | `int CheckEnterLevel(int iIndex, int iLevel)` |
| E-51 | `S9.5/zSources/GameServer/Crywolf.h:21` | `CRYWOLF_STATE_NONE` … `:27 ENDCYCLE` |
| E-52 | `S9.5/zSources/GameServer/Kanturu.h:19` | `MAX_KANTURU_STATE_INFO 6` |
| E-53 | `S9.5/zSources/GameServer/Raklion.h:16` | `RAKLION_STATE_IDLE = 0x0` |
| E-54 | `S13/.../DoubleGoer.cpp:24` | `this->m_State = DG_STATE_EMPTY;` |
| E-55 | `S16/Game/SwampOfDarkness.cpp:22` | `SWAMP_OF_DARKNESS_STATE_OPEN` |
| E-56 | `S16/Game/Doppelganger.cpp:504` | `DOPPELGANGER_GROUND_STATE_STANDBY_PVP` |
| E-57 | `S16/Game/ImperialFortress.cpp:240` | `IMPERIAL_FORTRESS_STATE_STANDBY` |
| E-58 | `OpenMU/GameLogic/MiniGames/MiniGameContext.cs:153` | `if (this.State != MiniGameState.Open)` |
| E-59 | `OpenMU/GameLogic/MiniGames/BloodCastleContext.cs:274` | `UpdateStateForAllAsync(BloodCastleStatus.Started)` |
| E-60 | `MuEmu-CS/MuEmu/Events/Event.cs:29` | `public abstract class Event : StateMachine<EventState>` |
| E-61 | `MuEmu-CS/MuEmu/Events/EventManagement.cs:70` | `public void Update()` |
| E-62 | `MuEmu-CS/MuEmu/Events/EventManagement.cs:51` | `SetEventEnable(Events ev, bool isEnabled)` |
| E-63 | `MuEmu-CS/MuEmu/Events/BloodCastle/BloodCastle.cs:82` | `public override bool TryAdd(Player plr)` |
| E-64 | `MuEmu-CS/MuEmu/Events/BloodCastle/BloodCastle.cs:357` | `public override void OnTransition(EventState NextState)` |
| E-65 | `MuEmu-CS/MuEmu/Events/BloodCastle/BloodCastle.cs:423` | `private async void GiveReward()` |
| E-66 | `MuEmu-CS/MuEmu/Events/BloodCastle/BloodCastle.cs:239` | `private void Clear()` |
| E-67 | `MuEmu-CS/MuEmu/Events/ChaosCastle/ChaosCastles.cs:14` | `public const int MaxPlayers = 70;` |
| E-68 | `MuEmu-CS/MuEmu/Events/Kanturu/Kanturu.cs:71` | `public class KanturuStandBy : StateMachine<KanturuStandByState>` |
| E-69 | `MuEmu-CS/MuEmu/Events/ImperialGuardian/ImperialGuardian.cs:43` | `internal class ImperialZone : StateMachine<FortressZoneState>` |
| E-70 | `MuEmu-CS/MuEmu/Quests.cs:388` | `public void OnMonsterDie(Monster monster)` |
| E-71 | `MuEmu-CS/MuEmu/Quests.cs:406` | `if(info.Count < sq.Count) info.Count++;` |
| E-72 | `MuEmu-CS/MuEmu/Monsters/Monster.cs:569` | `Killer.Character.Quests.OnMonsterDie(this)` |
| E-73 | `MuEmu-CS/MuEmu/Quests.cs:796` | `internal class Quest4thInfo` |
| E-74 | `MuEmu-CS/MuEmu/Network/QuestSystemServices.cs:241` | `q6.State != QuestState.Complete \|\| @char.MapID != Maps.LabyrinthEntrance` |
| E-75 | `MuEmu-CS/MuEmu/Events/WhiteWizard/WhiteWizard.cs:127` | `Trigger(EventState.Closed, TimeSpan.FromDays(1))` |
| E-76 | `S9.5/zSources/GameServer/Quests.h:71` | `BYTE btDIALOGCLASS[7];` |
| E-77 | `S9.5/zSources/GameServer/EventManagement.cpp:228` | `void CEventManagement::StartEvent(int eEventKind)` |
| E-78 | `S13/.../GameServer/Quest.cpp:486` | `void CQuest::GDQuestKillCountSend(int aIndex)` |
| E-79 | `S13/.../GameServer/QuestWorldObjective.h:16` | `QUEST_WORLD_OBJECTIVE_MONSTER = 1` |

---

## 九、附：与 05a / 05c 的差异台账（便于增量合并）

| 旧结论 | 本轮处置 | 依据 |
|---|---|---|
| 05c「0x3E/0x3F 重复注册 ⇒ 亚卡战盟报名 SP 永不派发」**已确认 bug** | **推翻**（非 bug） | E-15/E-16/E-17；229 条静态注册 0 冲突 |
| 05a G2「S21 原版有完整闭环（事件→计数→存档→判定）」 | **收窄**（载入/判定/清空三支在，增量支与请求支未取证） | E-02/E-35；`QuestSave/QuestInfoSave` 0 命中 |
| 05a O1「NPC 对话链属老季独有（低置信）」 | **置信升级为中** | 6 词 0 命中 + MuEmu-CS 无分支作为第三证据 |
| 05c「活动本体 13 项」 | **扩到 24 项**（新增 CryWolf/Raklion/Kanturu/Doppelganger/ImperialGuardian/Swamp/Ferea-Nixies/DoubleGoer/MiniGame/Quest4th/Duel 单列/LandOfTrials 非活动） | §三 |
| 05c「PvP 面 = 决斗 + PK + CustomArena 三项」 | **维持**，但补 MuEmu-CS `DuelSystem.cs`、OpenMU `DuelConfiguration` 两列，证明「决斗配置化」是第三形态 | §二 F22 |
| 05a「任务面老季六份」 | **扩到七季**：MuEmu-CS 的 `Quests.cs`（987 行）是本域**最完整的第七列参考**，含击杀推进 + 四转实例 + 存档 | §四 |
| 任务书「连击」目标 | **判为不存在独立环节**（七季均无）；S13 的 `SKILL` 型、S16 的 `*_POINTS` 型是其近似 | §四 Q5 |
| 任务书「LandOfTrials」作活动 | **判为非活动**（攻城狩猎区） | §一 I-17 |
| 任务书「Gens 战场」作活动 | **判为非活动**（阵营/声望/门禁） | §一 I-18 |

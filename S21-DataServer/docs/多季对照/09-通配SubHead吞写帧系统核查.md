# 全仓 `SubHead => null` 通配吞写帧 · 系统核查

> 只读机械核查，未改动任何源码。真值语料：`reverse-artifacts/analysis_outputs/ds_headmap_full.json`（296 条 (head,sub) 登记）、`ds_decomp.json`（195 个函数含 IDA 伪码 + 全量 SQL；**主分发器 `sub_1400296E0` 的完整伪码 216KB / 6076 行只存在这里**，`ds_all_functions.c:28756` 处该函数是 `DECOMPILE FAILED`）、`ds_all_functions.c`（Ghidra 全量体，作 helper 兜底）。
> 判定基准（可机器复算）：主分发器 `switch (*(_BYTE *)(v3 + 8))` = head，块内 `*(_BYTE *)(v3 + 6)` 出现次数 = 该 head 是否二级分派。0 次 ⇒ 原版整条 head 只一支（通配合规）；≥1 次 ⇒ 有 sub 分派，须逐支查读写。
> 工程树：**主树 = `S21-DataServer/src/`**（`MuServer.DataServer.csproj`，~~122 个 handler~~ ⇒ **2026-10-25 订正：DS `.cs` 现值 = 磁盘 181 / git 跟踪 164**（现跑 `find S21-DataServer/src -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' | wc -l` 与 `git ls-files 'S21-DataServer/src/*.cs' | wc -l`；订正单 §二）；mtime 2026-09-25 为该册当时的扫描时点）；**`S21/ServerSource/src/MuServer.DataServer/`**（100 个 handler，mtime 2026-09-11，`S21/ServerSource/MU.Server.sln` 仍在引用）为镜像旧树，单列 §1.2。⚠ **2026-10-25 订正（R6）**：`S21/ServerSource/src` 是 `.gitignore` 忽略的 8 月旧快照、已分叉 ⇒ §1.2 与「全仓 89 个声明点」的镜像树计数**不再作为口径来源**，只留作历史判定。`S20-DataServer` / `S20/ServerSource` / 两棵 GameServer 树经全量 glob **零命中**该模式。

## 〇、一句话结论

全仓候选 ~~**89 个声明点**（主树 45 + 镜像树 44）~~ ⇒ **2026-10-25 订正（订正单 §二 / 3.1 / R4）**：head 级通配**现值两个口径并存**——**口径 A = 59 个 head**（`python S21-DataServer/tools/gap_reconcile.py` 注册表唯一键里的 `heads_wild`，清单见订正单 §五.3；旧账 45→66→59，**66 是旧值**）/ **口径 B = 35 个声明点**（`grep -rn "byte? SubHead => null" S21-DataServer/src --include=*.cs | wc -l`，本 lane 复跑实测 **35**）。差异是**参数化 head 的类一个类产多键**，不是漂移。

**主树分档：~~A 真吞帧 9 条~~ ⇒ A 档真缺陷现值 0**（订正单 3.1）/ B 内联分派 5 条 / C 单支合规 31 条 / D 无法判定 0 条 —— 59 个通配里多 sub head 被通配的**只有 `0x0E`/`0x28`**，两者均在 handler 内部按 sub 分支、**不是吞帧**；死通配 0 / 重复键 0 / 死精确键 0。下方 A1–A9 的写支已在 F/G/H 轮拆成精确 sub **落码（伪码/台架级，R3 不升格为"已验证"）**，故「永远存不回去」「写不进去」这类**现在时**表述在本轮已不成立，只作当时的判定保留。最严重三条：① `0x05` 仓库（`WarehouseHandler.cs:23`）——原版 sub `0x30` 写 `warehouse.Items/Money/pw` 与 `ExtWarehouse.Items/Money`，我们只实现了 `0x40` 罚金支，仓库内容/金币/仓库密码**永远存不回去**；② `0x90`（`CBattlePassHandler.cs:19`）——原版 4 支（`00`读战令 / `01`写战令 / `20`读翅膀兑换 / `21`写翅膀兑换），我们通配全吞成读，`BattlePassInfo`、`BattlePassDailyMissionInfo`、`WingExchangeItem` 三张表写不进去；③ `0x23` 五芒星（`CPentagramSystemHandler.cs:15`）——反向误判：原版 `00` 是读、`30/31` 是 UPSERT、`32` 是 DELETE，我们无分支地把**读帧当写帧执行**（脏写 `PentagramJewel`）且 `32` 删除支全缺。镜像旧树按同一机械规则另有 21 条 A（含 `0x10/0x18/0x80/0xE4/0xE7/0xFD` 等 6–30 支的大族）。

## 一、候选清单与分档（全部列出，不许省略）

### 1.1 主树 `S21-DataServer/src/Handlers/`（~~45 个声明点~~ ⇒ **2026-10-25 订正**：口径 B（类声明）现值 **35**、口径 A（注册表 head 级通配）现值 **59**；本表 45 行是 2026-09-25 时点的清单快照，行数不再等于任一现行口径。订正单 §二 / R4）

| Handler 文件:行 | 声明 Head | 原版该 head 的 sub 分支数 | 原版含写支? | 档位 | 判据证据 |
|---|---|---|---|---|---|
| WarehouseHandler.cs:23 | 0x05 | 3（00/30/40） | 是 | **A** | `ds_decomp.json#sub_1400296E0` case 5（伪码行 608-685）；主侧 `WarehouseHandler.cs:46,63` |
| CQuestHandler.cs:14 | 0x0C | 2（00/30） | 是 | **A** | 同上 case 0xC（行 846-906）；主侧 `CQuestHandler.cs:42,69` |
| CBattlePassHandler.cs:19 | 0x90 | 4（00/01/20/21） | 是 | **A** | 同上 case 0x90（行 ~3570）+ `ds_decomp.json#sub_140012300/#sub_140069300`；主侧 `CBattlePassHandler.cs:48,65,81` |
| CPentagramSystemHandler.cs:15 | 0x23 | 4（00/30/31/32） | 是 | **A**（反向） | case 0x23 行 1-53；`#sub_14005E4E0`(R)/`#sub_14005EE50`(W)/`#sub_14005F200`(W)/inline `DELETE FROM PentagramJewel`；主侧 `CPentagramSystemHandler.cs:15,68-108` 无 sub 分支 |
| CPersonalShopHandler.cs:15 | 0x7C | 3（00/01/02） | 是 | **A** | case 0x7C 行 1-17；`#sub_14005F670`(R)/`#sub_140060990`(W)/`#sub_14005FFC0`(W)；主侧 `CPersonalShopHandler.cs:15,42` |
| CBlockChatHandler.cs:13 | 0xE9 | 3（00/01/02） | 是 | **A** | case 0xE9 行 1-24（inline `INSERT INTO BlockChat`/`DELETE FROM BlockChat`）；`#sub_140013800`(R)；主侧 `CBlockChatHandler.cs:13,38` |
| CLuckyCoinHandler.cs:14 | 0x1A | 5（00/01/02/30/31） | 是 | **A** | case 0x1A（199 行）：sub0→`#sub_140056580`；sub0x30→inline `INSERT INTO LuckyCoin`；sub0x31→inline `UPDATE LuckyCoin SET LuckyCoin=%d`；主侧 `CLuckyCoinHandler.cs:14,40-58` |
| CEventEntryLimitHandler.cs:13 | 0xEC | 2（00/01） | 是 | **A** | case 0xEC 行 1-9；`#sub_140045170`(R)/`#sub_140045650`(INSERT+5×UPDATE EventEntryLimit)；主侧 `CEventEntryLimitHandler.cs:13,38,54` |
| CGenericStubHandler.cs:18（注册 0xFE，`DataServerHost.cs:161`） | 0xFE | 2（00/01） | 是 | **A**（stub 吞帧） | case 0xFE 行 1-38：sub0 inline `SELECT/INSERT/UPDATE RestoreOffline`，sub1→`#sub_140063C50`（DELETE/UPDATE RestoreOffline）；主侧 `CGenericStubHandler.cs:18` capture-only，零 SQL 零回帧 |
| CharacterHandler.cs:38 | 0x0E | 4（00/01/30/31） | 是 | **B** | case 0xE 为 `switch (*(_BYTE*)(v3+6))`（行 1-119）；`0x01` 由精确键 `CEventSantaClausHandler.cs:43-44`（Head 0x0E/SubHead 0x01）承接；主侧 `CharacterHandler.cs:61,144,152` 按 sub 分支 |
| CLuckyItemHandler.cs:25 | 0x22 | 2（00/4A） | 是 | **B** | case 0x22 行 1-51；主侧 `CLuckyItemHandler.cs:44-45` 两支齐（`HandleRead`/`HandleWrite`，`:133,139` UPDATE/INSERT） |
| CEventChipsHandler.cs:34 | 0xEE | 4（01/02/06/20） | 是 | **B** | case 0xEE 行 1-129（inline `UPDATE T_MU2003_EVENT …EventChips+1` / `EventChips=0` / `UPDATE T_BLOOD_CASTLE StoneCount+1`）；主侧 `CEventChipsHandler.cs:54-59` switch 四支 |
| CMonsterSoulConverterHandler.cs:49 | 0xF2 | 4（01/02/05/06） | 是 | **B** | case 0xF2 行 1-66；主侧 `CMonsterSoulConverterHandler.cs:69-74` switch 四支，`:169,176,187,283,292` 写支齐备 |
| CQueryManagerHandler.cs:36 | 0x28 | 10（00-08,30） | **否**（零 SQL） | **B** | case 0x28 `switch` 十支、`ds_headmap_full.json#head=0x28` 十个 sub 条目 sql 全空（纯内存 map 中继）；主侧 `CQueryManagerHandler.cs:48-62` 十支齐 |
| CCharacterListV2Handler.cs:24 | 0x4B | 1（仅 00 有处理） | 否 | C | case 0x4B 全文 4 行：`if (!*(_BYTE*)(v3+6)) sub_1400510B0(...)`，其余 sub 原版直接 return 1 |
| CGameIdReorderHandler.cs:17 | 0x4C | 1（仅 00） | 是（在该唯一支内） | C | case 0x4C 全文 4 行 → `#sub_14001A750`（UPDATE AccountCharacter GameID%d/CharacterIndex_%d）；主侧 `CGameIdReorderHandler.cs:17` 有写 SQL |
| RegistrationHandler.cs:30 | 0x00 | 1 | 是（INSERT GameServerInfo，在同一支内） | C | case 0x00 仅 `sub_14001F010(...)`，块内 `*(_BYTE*)(v3+6)` 出现 0 次 |
| CCharacterListHandler.cs:25 | 0x01 | 1 | 是（同支内 INSERT/UPDATE AccountCharacter） | C | case 0x01 单调用 `#sub_14001F380`，零 pkt6 引用 |
| CCharacterCreateHandler.cs:24 | 0x02 | 1 | 是（EXEC WZ_CreateCharacter 等） | C | case 0x02 → `#sub_140020280`，零 pkt6 引用 |
| CCharacterDeleteHandler.cs:21 | 0x03 | 1 | 是（EXEC WZ_DeleteCharacter） | C | case 0x03 → `#sub_140020B20`，零 pkt6 引用 |
| CCharacterSelectHandler.cs:27 | 0x04 | 1 | 是（UPDATE AccountCharacter SET GameIDC） | C | case 0x04 → `#sub_1400210D0`，零 pkt6 引用 |
| CItemSerialHandler.cs:48 | 0x07 | 1 | 是（EXEC WZ_GetItemSerial / INSERT T_PetItem_Info / UPDATE+INSERT ItemDropLimit） | C | case 7（46 行）按 `v3+74/36/41` 分支，**不读 v3+6** |
| COptionDataHandler.cs:30 | 0x08 | 1 | 否（纯 SELECT OptionData） | C | case 0x08 全文 3 行 → `#sub_140022E90` |
| CPetItemHandler.cs:15 | 0x09 | 1 | 是（同支内 INSERT T_PetItem_Info） | C | case 0x09 全文 3 行 → `#sub_140023490` |
| CDeepDiveHandlers.cs:198 | 0x0A | 1 | 否（无 SQL，仅 `sub_1400772F0` 发送） | C | case 0x0A 零 pkt6 引用；`ds_headmap_full.json#head=0x0a` sql 为空 |
| CRenameHandler.cs:24 | 0x0B | 1 | 是（同支内改名 SQL） | C | case 0xB（46+ 行）零 pkt6 引用 |
| CFinalGapHandlers.cs:29 | 0x1E | 1 | 否 | C | case 0x1E 仅 `sub_1400772F0`（广播），零 pkt6 引用 |
| CFinalGapHandlers.cs:65 | 0x20 | 1 | 否 | C | 同上 |
| CFinalGapHandlers.cs:100 | 0x21 | 1 | 否 | C | case 0x21 的 `+ 6` 全是响应缓冲 `*(char*)v558+6` 写入，**非** `v3+6` |
| CFinalGapHandlers.cs:154 | 0x86 | 1 | 否（helper `#sub_140026430` 内无 SQL） | C | case 0x86 全文 2 行 |
| CCharacterSaveHandler.cs:28 | 0x30 | 1 | 是（UPDATE Character / AccountCharacter.ExtWarehouse） | C | case 0x30 全文 3 行 → `#sub_1400239D0` |
| CInventorySaveHandler.cs:19 | 0x31 | 1 | 是（inline 存盘 SQL） | C | case 0x31 零 pkt6 引用（`_功能面对照/02…md:672` 亦记为分发器内联单支） |
| COptionDataSaveHandler.cs:18 | 0x33 | 1 | 是（UPDATE/INSERT OptionData） | C | case 0x33 全文 3 行 → `#sub_140023F30` |
| CPetItemSaveHandler.cs:18 | 0x34 | 1 | 是（inline INSERT/UPDATE T_PetItem_Info） | C | case 0x34（46 行）零 pkt6 引用，写无条件执行 |
| CHuntingEtcHandlers.cs:347 | 0x71 | 1 | 否 | C | case 0x71 零 `v3+6`（`+6` 均为回包偏移） |
| CDeepDiveHandlers.cs:238 | 0x72 | 1 | 否 | C | case 0x72 同上（63 行内 `v3+6` 计数 0） |
| CSiege81Handler.cs:55 | 0x81 | 1 | 是（EXEC WZ_CS_GetCastleTotalInfo/NpcInfo） | C | case 0x81 零 pkt6 引用 |
| CSiegeInfoHandlers.cs:42（基类，实作 head 0x82/0x83/0x85/0x88） | 0x82·0x83·0x85·0x88 | 各 1 | 是（EXEC WZ_CS_* 装载过程） | C | 四个 case 内 `v3+6` 计数 0（`+ 6` 皆为回包头写入）；`_三季逐函数对比/build/verdicts.json:41039` 同判 |
| CCastleNpcHandler.cs:23（注册 0x84/0x89，`DataServerHost.cs` 两行） | 0x84·0x89 | 各 1 | 是（EXEC WZ_CS_ReqNpcBuy/Update 循环） | C | case 0x84 / 0x89 零 pkt6 引用；主侧 `CCastleNpcHandler.cs:22-23` 由 ctor 传 head |
| CGuildE0Handler.cs:48 | 0xE0 | 1 | 是（同支内 guild 写） | C | case 0xE0 零 pkt6 引用；主侧注释与代码自带 `:48` 说明「原版无 pkt[6] 分流」 |
| CQuestExpHandler.cs:40 | 0xF7 | 1 | 是（`#sub_14005C2B0` EXEC WZ_QuestExpUserInfoSave 在 0xF8/… 族，本 head 只读 `T_QUEST_EXP_INFO`） | C | case 0xF7 零 pkt6 引用；`ds_headmap_full.json#head=0xf7` 单条 |
| CMiscGapHandlers.cs:256 | 0xF6 | 1 | 是（EXEC WZ_QuestExpUserInfoSave） | C | case 0xF6 零 pkt6 引用 → `#sub_14005C2B0` 单支无条件写 |

主树小结：~~**A 9 / B 5 / C 31 / D 0**（45 个声明点，`CCastleNpcHandler`、`CSiegeInfoHandlers` 基类各按 1 行计）~~ ⇒ **2026-10-25 订正（订正单 3.1）**：**A 档真缺陷 0**（`0x0E`/`0x28` 属 B 型内联分派，非吞帧）；声明点计数现值按 R4 双写 = 口径 A **59 head** / 口径 B **35 类声明**。

### 1.2 镜像旧树 `S21/ServerSource/src/MuServer.DataServer/Handlers/`（44 个声明点，按同一机械规则定档）

同一 head 的原版真值与 §1.1 完全一致（同一份 `sub_1400296E0`），故此处只列档位差异；**这一棵树尚未按主分发器重写**，多数类连内联 sub 分支都没有。

| 类:行 | Head | 原版支集 | 档位 |
|---|---|---|---|
| WarehouseHandler.cs:15 | 0x05 | 00/30/40 | **A**（镜像无 `b[6]` 分支） |
| CQuestHandler.cs:14 | 0x0C | 00/30 | **A** |
| CBattlePassHandler.cs:19 / CBattlePassFamilyHandler.cs:12 / CWingExchangeHandler.cs:12 | 0x90（三类同 head 通配） | 00/01/20/21 | **A ×3**（同 head 三张通配键并存，`HeadDispatcher.cs:21` 明确「后者静默顶掉前者」） |
| CPentagramSystemHandler.cs:15 | 0x23 | 00/30/31/32 | **A** |
| CPersonalShopHandler.cs:15 | 0x7C | 00/01/02 | **A** |
| CBlockChatHandler.cs:13 | 0xE9 | 00/01/02 | **A** |
| CLuckyCoinHandler.cs:14 | 0x1A | 00/01/02/30/31 | **A** |
| CEventEntryLimitHandler.cs:13 | 0xEC | 00/01 | **A** |
| CGenericStubHandler.cs:18 | 0xFE | 00/01 | **A**（stub） |
| C20thAnniversaryHandler.cs:13 | 0x10 | 13 支（含 9 条写 SQL：MuQuestInfo / PlayTimeEvent …） | **A** |
| CCashShopHandler.cs:22 | 0x18 | 15 支（INSERT/DELETE CashShopInventory、CashShopPeriodicItem） | **A** |
| CGensSystemHandler.cs:17 | 0x11 | 6 支（DELETE Gens_Rank / UPDATE Gens_Reward） | **A**（有写 SQL 但无 sub 分支 ⇒ 读写互串） |
| CCastleSiegeHandler.cs:36 | 0x80 | 25 支（11 条写 SQL） | **A** |
| CChaosCastleFinalHandler.cs:17 | 0xE4 | 6 支（EXEC ChaosCastleFinal_Renew） | **A** |
| CChaosCastleHandler.cs:13 / CChaosCastleSurvivalHandler.cs:13 | 0xE7 | 9 支（7 条写 SQL） | **A ×2** |
| CEnhanceSkillTreeHandler.cs:12 | 0x0D | 00/01（UPDATE/INSERT EnhanceSkillTree、MasterSkillTree） | **A** |
| CMonsterSoulConverterHandler.cs:12 | 0xF2 | 01/02/05/06 | **A**（镜像无 switch，主树已是 B） |
| CRestoreOfflineHandler.cs:13 | 0xFD | 30 支（写支 0x50/0x56） | **A** |
| CQuestExpHandler.cs:32 | 0xF7 | 单支 | C |
| CRestoreDirectorHandler.cs:38 | 0x28 | 10 支（零 SQL） | **B** |
| CharacterHandler.cs:15 | 0x0E | 00/01/30/31 | **B**（与主树同构） |
| CCharacterList/V2/Create/Delete/Select/Save、COptionData(Save)、CPetItem(Save)、CFavoriteWarp、CItemSerial、CGameIdReorder、CCastleSiege2(0x81)、CSiegeMisc(0x87/0x1F)、CSiegeInfo 基类、CGuildBroadcast(0x1E/0x20/0x21)、CNameCheck(0x0A/0x0B)、CPShopDirector(0x70/0x71/0x72)、CHeartbeatCounter(0xFF) | 单支 head（`v3+6` 计数 0 或仅 00 有处理） | C |

镜像树小结：**A 21 / B 2 / C 21**（另有 `CGuildBroadcastHandler`、`CNameCheckHandler`、`CPShopDirectorHandler`、`CSiegeListHandlerBase` 四处 head 由 ctor 传入，已在此展开）。

## 二、A 档真吞帧明细（主树 ~~9 条~~ ⇒ **2026-10-25 订正**：这 9 条在 F/G/H 轮已拆精确 sub **落码（伪码/台架级）**，当前树 A 档真缺陷 **0**（订正单 3.1 / §四）；本节保留作当时的判据记录，不得再当作下一步施工依据。按影响排序）

### A1 · head 0x05 仓库 —— 写支 sub `0x30` 全缺
- **原版**：`switch` 于 `*(_BYTE*)(v3+6)`（`ds_decomp.json#sub_1400296E0` case 5）：`00`→`#sub_140066F60`（`SELECT AccountID/Items,Money,pw FROM warehouse`，含缺行自动 `INSERT warehouse(AccountID,Money,EndUseDate,DbVersion,AccountIndex)` + `UPDATE warehouse SET Items=CONVERT(varbinary(6000),REPLICATE(char(0xFF),6000))`）；**`0x30`→写支**：`SQLBindParameter(Items, 0x1770=6000B)` + `UPDATE warehouse SET Items=?,Money=%d WHERE AccountIndex=%I64d`，`v3+6032(Number)!=0` 时改走 `UPDATE ExtWarehouse SET Items=?,Money=%d WHERE AccountIndex AND Number=%d`，随后 `UPDATE warehouse SET pw=%d WHERE AccountIndex=%I64d`；`0x40`→罚金支（`SELECT Money FROM warehouse` → `UPDATE warehouse SET Money=%d`，不回帧）；其余 sub ⇒ `return 1`。
- **主侧**：`WarehouseHandler.cs:23` `SubHead => null`；`:46` 仅 `if (b[6] == 0x40)` 走罚金；`:63` 其它任何 sub（含 `0x30` 写帧）落 `SELECT Items, Money, pw` 读支，`:98-105` 回 6040B 读包。
- **影响**：仓库 Items(6000B)、Money、pw(仓库密码)、ExtWarehouse(扩展仓库) **永不落库**；GS 发出存盘后收到一帧"仓库内容"，客户端/服务端会认为已保存 ⇒ 重登仓库回滚到上次读到的快照（实际是首次进入时的全 0xFF 空仓或旧快照）。最高价值玩家数据，影响面 ★★★★★。
- **补法**：把 `SubHead` 收窄，另注册精确键 `0x05/0x30` 写支——绑 6000B `Items`(varbinary，`SQLBindParameter(…, SQL_C_CHAR=-2, length=0x1770)`，数据源 `v3+23`) + `Money`(i32@`v3+6024`) 写 `warehouse`，`Number`(@`v3+6032`)≠0 时改写 `ExtWarehouse … AND Number=%d`，账号键统一取 `v3+6040`(i64)，并补 `pw`(@`v3+6028`) 列；写支不回帧（原版 case 5 三支都不调发送 helper `sub_1400772F0`）。

### A2 · head 0x90 战令 / 翅膀兑换 —— 4 支只做了 1 支
- **原版**（case 0x90 逐层 `v348=pkt[6]`）：`00`→`#sub_140011A40`（读 `BattlePassInfo` + `BattlePassDailyMissionInfo`，体内含 `DELETE FROM BattlePassDailyMissionInfo WHERE CharacterIndex=%I64d` 过期清理）；`01`→`#sub_140012300`（**写**：`UPDATE BattlePassInfo SET cLevel,Experience,PassTicketCount,GoldPassUse,PremiumPassUse,…` / `INSERT INTO BattlePassInfo(Account,Name,ID,…)` / `UPDATE|INSERT BattlePassDailyMissionInfo(MissionIndex,MissionStatus,MissionRequiereCount,…)`）；`0x20`→`#sub_140069050`（读 `WingExchangeItem`）；`0x21`→`#sub_140069300`（**写**：`UPDATE WingExchangeItem SET HeaderID,GainOptionCnt,ItemIndex,SelectedItemID,OptionID …` / `INSERT INTO WingExchangeItem(…)`）。
- **主侧**：`CBattlePassHandler.cs:19` 通配；体内只 `:48` `SELECT … BattlePassInfo`、`:65` `SELECT … BattlePassDailyMissionInfo`，回帧 `:81` 还写死 `resp[6]=0x20`（把读答伪装成翅膀兑换支）。
- **影响**：战令等级/经验/票券/黄金·高级通行证使用/日常任务状态、以及**翅膀兑换（WingExchangeItem）整张表的写入**全部丢失；且翅膀兑换的两支（`0x20` 读、`0x21` 写）在本 head 下无人实现——`_功能面对照/02-物品背包仓库与商店.md:53` 已记 `CWingCoreHandler` 只有 sql-ready 登记。★★★★★
- **补法**：`CBattlePassHandler.SubHead` 收窄为 `0x00`；新增精确键 `0x90/0x01`（写 BattlePassInfo + BattlePassDailyMissionInfo 的 UPSERT）、`0x90/0x20`（读 WingExchangeItem）、`0x90/0x21`（写 WingExchangeItem）。

### A3 · head 0x23 五芒星宝石 —— 反向误判（读帧执行写路径）+ 删除支缺失
- **原版**（case 0x23 行 1-53，算术级联）：`00`→`#sub_14005E4E0`（`SELECT * FROM PentagramJewel WHERE Account/Name/Type`，回帧）；`0x30`→`#sub_14005EE50`（`SELECT Name`→`UPDATE PentagramJewel SET Attribute,ItemSection,ItemType,ItemLevel,OptionIndex,…` 或 `INSERT INTO PentagramJewel(Account,Name,Type,[Index],…)`）；`0x31`→`#sub_14005F200`（同族 UPSERT，按 Account+Type 键）；`0x32`→inline `DELETE FROM PentagramJewel WHERE Account/Name/Type/[Index]`（`b[34]==0` 带 Name，`==1` 按账号）；其它 ⇒ `return 1`。
- **主侧**：`CPentagramSystemHandler.cs:15` 通配、体内**不读 `b[6]`**（`:44-46` 取 `b[34]/b[35]/b[43]`），一律执行 `:68-101` 的 `SELECT COUNT(*)` + `UPDATE/INSERT PentagramJewel`，再 `:106-108` 把请求逐字节回显成 `0x23/0x00`。
- **影响**：`0x23/00` 的读请求被当成存盘（若字段合法就写脏行，靠 `:54` 的 `mode` 白名单勉强兜住，仍不回真实宝石数据 ⇒ 客户端宝石槽显示空）；`0x23/30`、`0x23/31` 的写请求收到一帧"读应答"⇒ 客户端以为保存成功；`0x23/32` 的删除**永不执行**。★★★★
- **补法**：拆四把精确键 `0x23/00`(读+回帧)、`/30`、`/31`（按 `Type/[Index]` UPSERT PentagramJewel）、`/32`（按 `b[34]` 选 Account+Name / Account 键 DELETE），写支不回帧。

### A4 · head 0x0C 任务击杀计数 —— 写支 `0x30` 全缺
- **原版**：`00`→`#sub_140062400`（`SELECT * FROM QuestKillCount WHERE CharacterIndex`）；`0x30`→inline `SELECT Name FROM QuestKillCount`→无行则 `INSERT INTO QuestKillCount (Name,QuestIndex,MonsterClass1,KillCount1,MonsterClass2,KillCount2,…)`，有行则 `UPDATE QuestKillCount SET QuestIndex,MonsterClass1,KillCount1,…`（不回帧）；其它 sub ⇒ `return 1`。
- **主侧**：`CQuestHandler.cs:14` 通配，`:42` 只有 SELECT，`:69` 固定回 `0x0C/00` 88B 读包。
- **影响**：`QuestKillCount` 的击杀计数与 `QuestIndex` **永不落库** ⇒ 依赖击杀进度的任务每次重登归零（`_功能面对照/05a-任务系统.md:169` 同判 ★★★★☆）。
- **补法**：新增 `CQuestKillCountSaveHandler(0x0C/0x30)`，写列与取址按分发器实参逐项照搬：`Name`(char*)@`v3+23`、`QuestIndex i32@36`、`MonsterClass1..5 i32@40/44/48/52/56`、`KillCount1..5 i32@60/64/68/72/76`、`CharacterIndex i64@80`（先 `SELECT Name FROM QuestKillCount WHERE CharacterIndex` 判行存在 ⇒ `UPDATE … WHERE CharacterIndex`，否则 `INSERT`），写支不回帧（原版两支均无 `sub_1400772F0` 调用），并把 `CQuestHandler.SubHead` 收窄为 `0x00`。

### A5 · head 0x7C 个人商店续期列表 —— 写支 `0x01`/`0x02` 全缺
- **原版**：`00`→`#sub_14005F670`（`SELECT * FROM PersonalShopRenewalList WHERE CharacterIndex`）；`0x01`→`#sub_140060990`（`SELECT * … WHERE Account AND Name` → `UPDATE PersonalShopRenewalList SET Items=? WHERE Account AND Name`）；`0x02`→`#sub_14005FFC0`（同前 + 无行时 `INSERT INTO PersonalShopRenewalList (Account,Name,ShopName,Status,Items)`）。
- **主侧**：`CPersonalShopHandler.cs:15` 通配，`:42` 仅 `SELECT ShopName, Status, Items … WHERE CharacterIndex=?`，`:93` 固定回 2968B 读包。
- **影响**：个人商店挂单/续期 `Items` blob 不落库 ⇒ 重登后商店登记列表消失。★★★★
- **补法**：`SubHead` 收窄为 `0x00`，补 `0x7C/0x01`（UPDATE Items）与 `0x7C/0x02`（UPSERT Items/ShopName/Status），写支不回帧。

### A6 · head 0xE9 屏蔽聊天名单 —— 写支 `0x01`/`0x02` 全缺
- **原版**：`00`→`#sub_140013800`（`SELECT * FROM BlockChat WHERE CharacterIndex`）；`0x01`→inline `INSERT INTO BlockChat (Name,BlockIndex,BlockName,CharacterIndex) VALUES ('%s',%d,'%s',%I64d)`；`0x02`→inline `DELETE FROM BlockChat WHERE CharacterIndex=%I64d AND BlockIndex=%d`。
- **主侧**：`CBlockChatHandler.cs:13` 通配，`:38` 只有 SELECT。
- **影响**：屏蔽/取消屏蔽好友**永不落库** ⇒ 每次重登屏蔽列表为空，被拉黑者又能刷屏。★★★☆
- **补法**：拆 `0xE9/00`(读)、`0xE9/01`(INSERT BlockChat)、`0xE9/02`(DELETE BlockChat by CharacterIndex+BlockIndex) 三键。

### A7 · head 0x1A 幸运币 —— 写支 `0x30`/`0x31` 全缺
- **原版**（case 0x1A，199 行算术级联）：`00`→`#sub_140056580`（`SELECT * FROM LuckyCoin WHERE AccountID` + 缺行 `INSERT INTO LuckyCoin(AccountID,LuckyCoin) VALUES('%s',0)`）；`01`/`02`→读并组回包；`0x30`→inline `SELECT LuckyCoin`→`INSERT INTO LuckyCoin (AccountID,LuckyCoin) VALUES ('%s',%d)`；`0x31`→inline `SELECT LuckyCoin` 校验余额后 `UPDATE LuckyCoin SET LuckyCoin=%d WHERE AccountID='%s'`（或补 `INSERT`）。
- **主侧**：`CLuckyCoinHandler.cs:14` 通配，`:40-44` 只做读+自动建行，`:58` 固定回 `0x1A/0x00`。
- **影响**：幸运币发放与消费（含余额校验）不落库 ⇒ 重登余额回到旧值，可重复领奖/无限消费。★★★
- **补法**：`SubHead` 收窄为 `0x00`，补 `0x1A/0x30`（`INSERT LuckyCoin(AccountID,LuckyCoin)`）与 `0x1A/0x31`（先 `SELECT LuckyCoin` 校验再 `UPDATE LuckyCoin SET LuckyCoin=?`）。

### A8 · head 0xEC 活动入场次数 —— 写支 `0x01` 全缺
- **原版**：`00`→`#sub_140045170`（`SELECT * FROM EventEntryLimit WHERE CharacterIndex`）；非 0 且 `==1`→`#sub_140045650`（`SELECT Name`→`INSERT INTO EventEntryLimit (Name,EntryBloodCastle,EntryChaosCastle,EntryDevilSquare,…)` / `UPDATE EventEntryLimit SET EntryBloodCastle=%d WHERE CharacterIndex=%I64d` 等逐列 UPDATE）。
- **主侧**：`CEventEntryLimitHandler.cs:13` 通配，`:38` 只 SELECT 五列，`:54` 回 `0xEC/0x00` 28B。
- **影响**：血城堡/混沌/恶魔广场等**每日入场次数计数不落库** ⇒ 入场限制失效（可无限刷），且写帧收到一帧读应答。★★★
- **补法**：拆 `0xEC/00`(读) 与 `0xEC/01`（按 `b[10]` 事件号写 `EventEntryLimit` 对应 `Entry*` 列，UPSERT）。

### A9 · head 0xFE 离线挂机恢复登记 —— 两支全缺（capture-only stub）
- **原版**：`00`→inline `SELECT * FROM RestoreOffline WHERE Account` → 无行 `INSERT INTO RestoreOffline (Type,ServerCode,Account,Name,Status,PShopText,Data)` / 有行 `UPDATE RestoreOffline SET Type,ServerCode,Status=1,Name,PShopText,Data=getdate()`；`01`→`#sub_140063C50`（`DELETE FROM RestoreOffline where GETDATE() > DATEADD(ss,%d,Data)` + `SELECT * … WHERE ServerCode` + `UPDATE RestoreOffline SET Status=%d WHERE ServerCode=%d`）。
- **主侧**：`CGenericStubHandler.cs:18` head 级通配（`DataServerHost.cs:161` 只注册了 0xFE），类体 capture-only、零 SQL、零回帧；文件头注释自陈观测到 `0xfe/0x01` 7 次、`0xfe/0x02` 17 次。
- **影响**：`RestoreOffline` 登记/清理/状态回写全缺 ⇒ 离线挂机（含 PShop 续营）恢复数据永不可用，客户端拿不到应答。★★（功能整族缺失，但非"误判成功"型）
- **补法**：至少把 `0xFE/00` 实现为 `RestoreOffline` UPSERT（Type/ServerCode/Account/Name/Status/PShopText/Data）、`0xFE/01` 实现过期 DELETE + 按 ServerCode 的 `UPDATE Status`，并把 stub 降级为未登记 sub 的兜底键。

### A10 · 2026-10-23/24 第二轮：A 档实施与纠错

本轮已把 A2/A3/A5/A6/A7/A8/A9 全部拆成精确 sub 并实装；A1/A4 已在第一轮完成。
以下是对本报告原文的**伪码/分发器复核纠错**（实现均以伪码为准）：

| 项 | 原文 | 复核与实施 |
|---|---|---|
| `0x90/00` 回帧 | 56B、`[6]=0x20` | `FUN_140011A40`：**72B 头**（`iVar14=0x48`）+20B×n，**`[6]=0x00`**；已按 72B / sub 0x00 实现 |
| `0x90/20` 字段 | DB 五字段 `[32..51]` | `[32]` 是结果字节（0 有行/1 无行），五字段在 **`[36..55]`**；已按 |
| `0x7C/01·02` | 01=UPDATE Items、02=UPSERT | 分发器：`01→FUN_14005FFC0`（**登记物品**，SELECT→UPDATE/INSERT，无回帧）；`02→FUN_140060990`（**删除物品**，清槽 UPDATE，回 **32B** 帧） |
| `0x1A/00` 回帧 | 56B | `FUN_140056580`：**40B**（`n40=0x28`），`[32]`=INSERT 失败、`[36..39]`=LuckyCoin；`01/02` 读帧 40/48B；`30`=加币、`31`=扣币 |
| `0xEC/00` 回帧 | `[10+i]`=5 列、`[10]=1` | `FUN_140045170`：28B，`[12..15]` 回显、`[16]`=有行标志、**`[17..24]`=8 列**；`01`=按 EventType 0..7 单列 UPSERT |
| `0xFE/01·02` | “两支全缺”；01=过期清理 | 分发器：`00`=RestoreOffline upsert（已实装）、`01=FUN_140063C50`（过期清理 + 按 ServerCode 下发 23B×N 帧 + `Status=0`，本轮补）、`02`=`DELETE ... WHERE Account`（已实装）。原文把 01/02 写反 |
| `0xE9/01·02` | 仅 SQL | 偏移：`01` Name@10/BlockIndex@21/BlockName@22/CharacterIndex@40；`02` CharacterIndex@24/BlockIndex@21；写支无回帧 |
| `0x23/00` | 回帧未定 | `FUN_14005E4E0`：48B 头 + 18B×行；**读支 Name@32**（写支 Name@23），已按 |
| `0x7C/00` | — | 现有 2968B 读帧保留，未改 |

> 覆盖面工具（`semantic_reconcile.py`）仍按 head 级 `(head, None)` 查注册表；上述精确 sub 拆分后，
> 该工具会把 15 个主档 `sub='-'` 项误报为“未覆盖”。启动注册表实测 ~~**320 handlers / conflicts=0**~~ ⇒ **2026-10-25 订正（订正单 §二）**：现跑 `python S21-DataServer/tools/gap_reconcile.py` 首行 = **注册键（唯一，含 head 通配）321 · 无法解析 0**（旧值 320 已过期；键冲突 0 的判定不变），
> 精确键均已注册；这是工具口径盲区，不是缺口（详见 2026-10-23 ledger 与总账注记）。

## 三、B 档内联分派的覆盖缺口

| Handler | head | 原版支集 | 我方已实现 | 缺哪支 |
|---|---|---|---|---|
| CharacterHandler.cs:38 | 0x0E | 00 / 01 / 0x30 / 0x31 | 00、0x30、0x31（`:61,144,152`）+ 01 由 `CEventSantaClausHandler.cs:44` 精确键承接 | 无缺支；风险点：`0x0E/00` 原版是 `sub_140061E40` inline（`SELECT/UPDATE` 走通用 SQL 包装），写列与本版 `EventLeoTheHelper` 是否同表未逐列复核 |
| CLuckyItemHandler.cs:25 | 0x22 | 00 / 0x4A | 两支齐（`:44-45`） | 支不缺；原版 `0x4A` 以 `b[23]` 为条数循环 8B/条（`v3 + 8*i + 24/28`），本版对多条的处理需按同一循环复核（非本缺陷类） |
| CEventChipsHandler.cs:34 | 0xEE | 01 / 02 / 06 / 0x20 | 四支齐（`:54-59`） | 无缺支；`0xEE/0x20` 原版还覆盖 `T_BLOOD_CASTLE StoneCount` 读回包，已实现 |
| CMonsterSoulConverterHandler.cs:49 | 0xF2 | 01 / 02 / 05 / 06 | 四支齐（`:69-74`），写支 `:169,176,187,283,292` | 无缺支；但 `DataServerHost.cs:216-217` 另注册了 `CDeathPenaltyEXPRecoveryHandler(0xF2/0xF9)`，与本版 `0x05/0x06` 职责重叠（属残留重复实现，已由 `_三季逐函数对比/shards/T0021.json:463` 记账），本类只登记不判定 |
| CQueryManagerHandler.cs:36 | 0x28 | 00-08 + 0x30（10 支） | 十支齐（`:48-62`） | 无缺支；类注释写"11 个 sub"与真值 10 支差一（`ds_headmap_full.json#head=0x28` 恰 10 条），属注释陈旧、非行为缺陷 |

## 四、D 档与证据缺口清单

主树**无 D 档**：~~45 个~~候选 head（现值口径 A **59 个 head** / 口径 B **35 个声明点**，订正单 §二 · R4，2026-10-25 订正）全部能在 `ds_decomp.json#sub_1400296E0` 找到对应 `case`，且 `*(_BYTE *)(v3 + 6)` 计数可直接判定"是否有二级分派"。以下为**证据薄弱项**（判为 C/未升级 A 的理由与残余风险）：

1. `ds_all_functions.c:28758` 对 `FUN_1400296e0` 标记 `DECOMPILE FAILED` —— 主分发器**只有一份**伪码（`ds_decomp.json`，2026-09-05 产出）。若该文件缺失/被覆盖，本类核查无法重做；建议保留副本。
2. `ds_headmap_full.json` 的 `sql[].sql` 每个函数**只登记第一条 SQL**（`warehouse 0x05`、`WingExchange 0x90` 的写 SQL 都不在其中，写支藏在同函数第 2~5 条）。凡只查 headmap 的 `sql` 字段就判"该 head 无写支"，会系统性漏判——本次改用 `ds_decomp.json` 的**函数级全量 `sql` 数组** + 分发器块内 inline SQL 字符串双源。
3. `ds_headmap_full.json` 对分发器**内联实现**的支路不建条目（`head=0x05`/`0x0c`/`0x90` 都只有 1 条 `sub:'-'`），而 helper 计数显示 218 个 headmap 引用中 **74 个在 `ds_decomp.json` 里没有体**，需在 `ds_all_functions.c` 里按 `FUN_` 小写十六进制名兜底；其中 `sub_140061E40` 是通用 SQLExec 包装（SQL 文本作参数传入），**函数体本身无 SQL** ⇒ 该 helper 出现过的 head 必须回分发器块读实参，不能凭 helper 判读写。
4. 零 SQL 族（`0x0A`、`0x0B`、`0x1E`、`0x20`、`0x21`、`0x71`、`0x72`、`0x86`）：原版这些 case 不调任何带 SQL 的 helper（只 `sub_1400772F0` 发送 / `sub_14007F8A4` 分配 / `sub_140066D20` 日志），故"含写支?"=否的结论建立在**分发器块 + 全部 helper 体**三处均无 SQL；若写入实际发生在 GS 侧内存态，本判据不覆盖。
5. `FeatureCatalog.cs` 的 `status` 字段仅作线索（已另案证明陈旧）；本次全部结论未引用它。`S21-DataServer/src/HeadCensus.cs` / `S21-GameServer/src/HeadCensus.cs` 只是运行时 `(head,sub)` 计数器（`Key(head,subHead??0xFF)`），**不含原版真值**，未作判据。
6. 镜像树 21 条 A 为机械规则定档（`v3+6` 计数 + 类体是否有 sub 分支/写 SQL），未逐类读体；若该树仍在发布（`S21/ServerSource/MU.Server.sln:18` 仍引用 `MuServer.DataServer.csproj`），需要按主树逐条复核后才能结案。

## 五、相邻风险：已登记具体 sub、但同 head 其它 sub 无人登记

掉帧位置已证实：`S21-DataServer/src/Handlers/HeadDispatcher.cs:52-55` 先查精确键 `Key(head,sub)`、再查通配键 `Key(head,null)`（`:84` `head<<8 | (sub ?? 0xFF)`）；两者都未命中则 `:70` 只打一行 `[Census]` 日志、**不回帧、不入 DB**。下表原版支集取 `ds_headmap_full.json`，我方支集取 `DataServerHost.cs` 注册 + 类体 `Head/SubHead` 常量（解析可能低估，故为"线索级"）：

| head | 原版 sub 数 | 我方未登记的 sub | 落点 |
|---|---|---|---|
| 0x0F | 13 | 00,01,05,10,12 | 该 head 无通配键 ⇒ `HeadDispatcher.cs:70` 静默计数 |
| 0x10 | 13 | 50,52,54,55 | 同上 |
| 0x12 | 9 | 00,22,23,33 | 同上 |
| 0x17 | 5 | 30,31 | 同上 |
| 0x18 | 15 | 00,01,03,06,08,10,30,85 | 同上 |
| 0x27 | 5 | 03 | 同上 |
| 0x75 | 11 | 02,03,04,05,06,07,08,10,11 | 同上 |
| 0x80 | 25 | 00,01,03,04,05,06,07,08,09,0a,0b,0c,0d,0e,10,11,12,16,18,19,1a,1b | 同上 |
| 0xBC | 6 | 11,12 | 同上 |
| 0xE7 | 9 | 00,01,03,04,05,06,07 | 同上 |
| 0xE8 | 5 | 01,02 | 同上 |
| 0xF8 | 28 | 00,01,39,3e,3f,f0 | 同上 |
| 0xFC | 8 | 01,03,04,05,06 | 同上 |
| 0xFD | 30 | 00,01,02,05,06,08,09,10,11,17,18,22,23,26,27,51,52,56,57 | 同上 |

反向风险（通配吃掉精确键）：镜像树 `0x90` 同时有 `CBattlePassHandler`/`CBattlePassFamilyHandler`/`CWingExchangeHandler` 三张 `(head,null)` 通配键，按 `HeadDispatcher.cs:21` 注释"同一个键注册两次后者静默顶掉前者"⇒ 只剩最后一个生效，另两族的帧全部被误路由。

## 六、方法学（`ds_headmap_full.json` 实际形状、检索词、判据边界）与漏网风险

- **⚠ 分母缺陷（2026-10-25 新钉，订正单 3.17 / 29 册 P2-2）**：主分发器 `sub_1400296E0` 在 `ds_headmap_full.json` 的 296 项里**归属 0 次**（现跑 `python -c "import json,io;h=json.load(io.open('reverse-artifacts/analysis_outputs/ds_headmap_full.json',encoding='utf-8'));b=json.dumps(h);print('hits',b.count('1400296E0')+b.count('1400296e0'),'leaves',len(h))"` ⇒ 本轮实测 **hits 0 / 296 叶**）⇒ 「**296 叶 / 288 覆盖（97%）**」这个分母**长期低估原版面**，并正是「27 条 S13-only 假缺口」与 ExtWarehouse「headmap 未定位」两个症状的成因。**但订正单/29 册给的三个伴生数字复现不出来，须标「口径未钉死」**：`ds_decomp.json` 现跑（同文件 `funcs[]` 里 `ea==0x1400296e0` 那条）实测 = 伪码 **6,076 行**（订正单写 6,075）、`sql` 字段 **170 条**（去重 **162**）（订正单写 169）、目标 **69 个**（`EXEC` 去重 23 + 表名去重 46）（订正单写 78、`DS-L1` 册写 71）⇒ **三口径互斥、均未钉死**，本册只采信「归属 0 次」这一条判定；引用方**不得**写「169 条 / 78 目标」当作已实测现值。
- **`ds_headmap_full.json` 形状**：顶层是 **list**（296 项），每项 `{head:"0x05", sub:"-"|"0x30", suboff, calls:[sub_XXXXXXXX…], sql:[{fn,sql,grp}], cls:[CWarehouse…]}`；同一 head 可能只有 1 项（内联支不建条目）或 N 项（switch 型支）。因此 **`head→项数` 不等于原版支数**，只能当线索；支数判定回 `ds_decomp.json#sub_1400296E0` 的 `case` 块。
- **`ds_decomp.json` 形状**：`{imagebase, funcs:[{ea:"0x1400296e0", sql:[全量 SQL 列表], pseudocode}]}`，195 个函数；主分发器伪码 6076 行，外层 `switch (*(_BYTE *)(v3 + 8))` = head（93 个 case），内层对 `*(_BYTE *)(v3 + 6)` 分派。
- **检索词/命令**：`SubHead\s*(?:=>|\{[^}]*=>)\s*null`（覆盖 `public byte? SubHead => null;`、`byte? IDataHandler.SubHead => null;`、`SubHead { get => null; }`）；`case 0x…` 定位分发器块；块内以正则 `\(v3 \+ 6\)` 统计二级分派证据，`(INSERT INTO|UPDATE \w|DELETE FROM|EXEC |MERGE INTO)` 判写、`^SELECT` 判读；`ds_all_functions.c` 用 `FUN_` + **小写**十六进制地址（`grep -n "FUN_140066f60"`）。
- **判据边界**：① 只看数据流（读/写哪张表、回不回帧），不因 sub 码值与注释不一致而判缺陷；② 原版只有 1 支（或只处理 sub 0、其余 `return 1`）⇒ 通配合规，即便我方行为与原版"对未知 sub 静默"不同也不升级；③ helper 体内不含 SQL（`sub_140061E40` 包装器）时，读写判定必须以分发器块实参字符串为准；④ "读帧执行写路径"（`0x23`）与"写帧执行读路径"同源于通配，一并入 A，但方向已在明细标注。
- **漏网风险**：① 分发器算术级联（`v165 = v164 - 48`）型 sub 若被反编译器折叠，纯文本统计会低估支数——本次对全部 `v3+6` 计数 ≥1 的 head 做了人工读块，覆盖 A/B 候选；② `if (!*(_BYTE*)(v3+6))` 型"只处理 0、其余静默"（`0x4B`/`0x4C`/`0xE9` 局部）易被误判为单支，本次以"是否另有写 SQL"作二次筛选（`0xE9` 因此升级为 A）；③ ~~主树 45 个声明点~~之外的**通配注册但类体在别处**（如经 `SqlSubTemplateHandler` 之类模板基类）若也返回 `SubHead => null`，模式串一致、已包含在 grep 结果里；④ GS 侧（`S21-GameServer`）无该模式，其分发缺陷需另用 GS 分发器真值核查，不在本清单内；⑤ ~~镜像树若被删除/归档，§1.2 的 21 条 A 随之失效，需以 `S21/ServerSource/MU.Server.sln` 是否仍参与发布为准~~ ⇒ **2026-10-25 结案（R6）**：`S21/ServerSource/src` 已定性为 `.gitignore` 忽略的 8 月旧快照、与主树分叉，**不再是口径来源**；§1.2 的 21 条 A 与「全仓 89 声明点」一并**除名**（DS 侧现值唯一承载点 = `S21-DataServer/docs/DataServer_现状总账_2026-09-14.md` 顶部现值表 / 合流册 `_功能面对照/29-DS-*.md`）。

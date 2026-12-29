# DS-L1 · 多赛季功能矩阵复查与 58 条待判裁决（Lane 1，接替 27 册 §六.1 未交付的 Lane A）

> **性质**：只读审计。本轮未改任何 `.cs` / `.ini` / 既有条账（24 册、27 册、`impl/DS-*` 全部原样）。
> **输入基线**：`_功能面对照/24-DS-多赛季功能对照进度与缺口_2026-10-25.md` §二/§六/§七、`27-DS-独立复核与剩余缺口-2026-10-25.md` §六.1、`impl/DS-缺口修复实施-{G,H}轮-2026-10-25.md` §六/遗留、`S21-DataServer/docs/DataServer_现状总账_2026-09-14.md` §十二.1–§十二.4。
> **待判清单来源（机读）**：`S21-DataServer/docs/igcn_ds_logic_map.tsv`（123 行，`same_code_missing` 27 / `same_code_no_anchor` 31，本轮逐行读出并逐行取证）。

---

## 〇、一页结论

1. **58 条待判清单里没有一条是 DS 的真缺口。** 裁决统计：**补 0 · 不补 50 · 归 EXDS 8 · 待证 0**。
   其中 27 条 `same_code_missing` 的成因全部可归为三类：
   ① **同逻辑异码**（`igcn_ds_logic_map` 按码号对齐产生的假缺口）：`0x25→0x7C`（4）、`0xE8/20-23→0x12/20-23`（4）、`0x4F/00-03→0xE5/00-03`（4）、`0x12/31·34→0x12/30·32·33·35`（2）＝ **14 条**；
   ② **老季独有，S21 原版无该职责**：`0x7E/00·01` MasterSkillTree_4th、`0x80/A0·A1` SiegeCharInfo ＝ **4 条**；
   ③ **老季自身是空壳分派**：`0x1B/00`（S13 源码 `case 0x1B:` 内层只有 `case 0x00: break;`）＝ **1 条**；
   ④ **S21 归 EXDataServer**：`0x29` PartyMatching 全族 ＝ **8 条**。
   31 条 `same_code_no_anchor` 全部为「主侧已实现、只是台账 `sqlgrp` 列为空」⇒ **不补**，属 `GDS02` 重锚工作，不是功能缺口。
2. **本轮抓到的是一个方法级缺口，比任何单族缺口都重要**（N1）：`ds_headmap_full.json` 的 296 叶分母**系统性低估原版面**。真正的 S21 DS 主分发器 **`FUN_1400296E0`（6,078 行伪码 / 38,124 字节 / 235 callee）在 headmap 里 0 条归属**，而它独自承载 **171 条 SQL 字面串 / 71 个表或过程目标**（GremoryCase、BombHunt、MuRummyCard、Ranking\*、PeriodBuff、Rename、ResetInfo、SNSData、Labyrinth、EvolutionMonsterInfo、ChaosCastleFinal、CustomMonsterReward…）。24 册 §2.0 已隐约点到（"296 这个分母本身可能低估"），但**整个 §三 的 288/296 覆盖率、§五 的缺口清单都以这个失真分母为轴**。
   ⇒ 本轮改用**全 6,472 函数的 SQL 目标宇宙**重做覆盖轴：**105 个目标，主侧命中 103；2 例未命中（`BanChatInfo` / `BanPostInfo`）经复核是主侧用插值表名 `$"…FROM {table}"` 造成的提取假阴性，实际已实现** ⇒ **SQL 面缺口 = 0**。
3. **逐叶级（而非全局级）的 SQL 目标审计也做了**（这是抓"只有帧层"的主手段）：134 个含 SQL 的叶，按 head 归属对齐后 **12 叶报缺**；逐条回源码复核 **12/12 全为假阳性**（6 例插值表名、3 例类-头声明启发未覆盖、3 例正则把 `dbo`/`FROM` 切碎成 `o`/`t`/`l`）。⇒ **A2 没有抓到新的功能级缺口**，27 册 §三 那批分支/帧级 P1（op48 双发、op233 `[11]`、`0xFD/10` 零应答、`0x71`/map C、op53 两帧、多 GS 广播、`0x30` 短帧）**仍是当前唯一的真缺口集，且没有一条来自跨季蓝本面**。
4. **对 24 册的两条订正（A4 反向抽查的产出）**：
   - **§2.7「七季全无」的 ITL 行不成立 ⇒ 改判「半无」**。S16 有 DS 外的**运行时 ITL 实现**（`参考-S16-Legend/Game/EventManager.cpp:262,332,429,564` 的 `sIllusionTempleMgr` 生命周期），OpenMU 有 C# 侧 ITL 玩法（`GameLogic/PlayerActions/Craftings/IllusionTempleTicketCrafting.cs`、`MiniGames/MiniGameOpeningStateRequestAction.cs`）。这与 24 册自己把「怪物灵魂转换器」判为半无的口径不一致（同属"老季只在 GS 进程内"）。
   - **§十二.3 的「S13-only」标签对 GremoryCase 4 条不成立**：GremoryCase 在 **S9.5 / S12 / S13 三季的 DataServer 进程内都有运行时实现**（见 §一表），属"S13-only"误标。
   - 反向确认（抽查未被推翻）：PlayTime 行成立 —— S16 的 `PlayTime` 命中是 `ImperialFortress.PlayTime` 设置项（`Game/GameServer.cpp:466`、`Databases/game.sql:42448`），与 S21 的 `PlayTimeEvent`（累计在线时长奖励）**不是同一职责**，属误报排除；`BattlePass / EventEntryLimit / Artifact / WingCore / AccountLockout / GuildWarLog` 在 S16 / MuEmu-CS / OpenMU 三树 **6/6 = 0** 复核通过。
5. **不可判定项已经收敛到两条，且都点名了缺的语料**（见 §五）：S20.2 逐 head 分派表（**缺 S20.2 原版 `DataServer.exe` 二进制**，`S20 取证材料（未随仓分发）/` 只有 Ghidra 浅导出文本，仓库内 S20.2 exe 检索为 0）；S9.5 三份副本一致性（**缺 `_reference/` 两棵树**，本仓 `_reference/` 目录不存在，外部只有单份 `IGCN-S9.5-完整版`）。这两条**不需要 IDA，但需要语料**，现有语料推不动。

---

## 一、A1 · 58 条逐族裁决

> 口径提醒：判"老季有"需 DDL + 运行时读写点两条都齐；判"S21 原版有"只用 `ida_pseudo/ds_pseudo/shard_*.json`（全 6,472 函数）与 `ds_headmap_full.json`，**不拿老季 grep 当 S21 判据**。

### 1.A `same_code_missing` 27 条

| # | 族 / S13 码 | 老季证据（路径:行） | S21 原版证据（VA / "无"） | 主侧现状（file:line） | 裁决 | 理由 |
|---|---|---|---|---|---|---|
| 1 | MuRummy 卡面更新 `0x12/31` | `emulador-muemu-s13/.../MuRummy.cpp`（`GDReqCardInfoUpdate`，表 `MuRummyCard`） | headmap `0x12` 叶集 = `00,20,21,22,23,30,32,33,35`，**无 0x31**；`MuRummyCard` 3 条 SQL 在 `FUN_14005B060/5B710/5B880` | `DataServerHost.cs:675`(0x18/32 同族容器) / `:662`(0x12/33) / `CBTierMiscHandlers.cs:125` | 不补 | S21 换支不换职责，主侧覆盖 S21 全部 9 支 |
| 2 | MuRummy 槽位更新 `0x12/34` | 同上 `GDReqSlotInfoUpdate` | 同上（无 0x34） | 同上 | 不补 | 同上 |
| 3 | 未知 `0x1B/00` | `emulador-muemu-s13/.../DataServerProtocol.cpp:276-282`：`case 0x1B:` → 内层 `case 0x00:` → **仅 `break`** | headmap 无 `0x1b` 叶（0 条）；全库无对应 SQL | — | 不补 | **老季空壳分派 = 残留码，不算老季实现**（口径 §判定口径 2） |
| 4 | PersonalShop 估价 `0x25/00` | `emulador-muemu-s13/.../PersonalShop.cpp:330-339`（`GDPShopItemValueRecv`，表 `PShopItemValue`） | S21 该族落 `0x7C` 1 叶：`sub_14005F670` / `sub_14005FFC0` / `sub_140060990` 三条 `PersonalShopRenewalList` SELECT | `DataServerHost.cs:440-442`（`CPersonalShopHandler` sub 00/01/02）、`Handlers/CPersonalShopHandler.cs` | 不补 | 同逻辑异码（24 册 §六已登记 `0x25→0x7C`） |
| 5 | PersonalShop 存盘 `0x25/30` | 同上 `GDPShopItemValueSaveRecv` | 同上 | 同上 | 不补 | 同上 |
| 6 | PersonalShop 插入存盘 `0x25/31` | 同上 `…InsertSaveRecv` | `INSERT INTO PersonalShopRenewalList` 在 `FUN_1400296E0`（S20.2 同串 `recovered_strings.txt`） | 同上 | 不补 | 同上 |
| 7 | PersonalShop 删除存盘 `0x25/32` | 同上 `…DeleteSaveRecv` | `[PersonalShopRenewalDeleteItem] Slot Dont Used` 串在 `FUN_1400296E0` | 同上 | 不补 | 同上 |
| 8 | PartyMatching 插入 `0x29/00` | `emulador-muemu-s13/.../DataServerProtocol.cpp:404-425` + `PartyMatching.cpp` | DS 全库 `PartyMatching` 仅 3 处：`MuHelperPlus.SetUpPartyMatching/NoPartyMatching` 两列（`FUN_1400296E0`）、`sub_1400597E0` 列名、**`sub_14005E1F0` 只做 `&CPartyMatching::vftable` 初始化（死类，与 27 册对 `0xA3 CGuildMatching` 的定案同构）**；headmap 无 `0x29` 叶 | DS 侧 0（属 EXDS `0xA4` 15 sub） | **归 EXDS** | S20.2 起即如此（24 册 §2.6 迁移时点订正） |
| 9 | PartyMatching 列表 `0x29/01` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 10 | PartyMatching 加入插入 `0x29/02` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 11 | PartyMatching 加入信息 `0x29/03` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 12 | PartyMatching 加入列表 `0x29/04` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 13 | PartyMatching 接受 `0x29/05` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 14 | PartyMatching 取消 `0x29/06` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 15 | PartyMatching 存盘 `0x29/30` | 同上 | 同上 | 同上 | 归 EXDS | 同上 |
| 16 | GremoryCase 列表 `0x4F/00` | **三季均有**：S9.5 `IGCN-S9.5-完整版/zSources/DataServer/DSprotocol.cpp:666` 派发 + `:6022` `EXEC IGC_GremoryCase_GetItemList`；S12 `Sources S12/DataServer/DataServer/DSprotocol.cpp:690` + `:6099`；S13 `DataServerProtocol.cpp:483` + `:3209` | `FUN_1400296E0` 内 `EXEC GremoryCaseGetItemList %I64d,%I64d`（经 `sub_1400475F0:69` 调用，caller 只有 `0x1400296e0`）；另有 `SELECT ItemInfo,Name FROM GremoryCase`（`sub_140052110:18`）、`SELECT count(*) FROM GremoryCase`（`sub_1400557E0:31`） | `DataServerHost.cs:594`（`CGremoryCaseListHandler` = 0xE5/02） | 不补 | S21 有该职责、主侧已实现；★ **§十二.3 的"S13-only"标签对本族 4 条误标** |
| 17 | GremoryCase 发放 `0x4F/01` | S9.5 `:669`；S12 `:693`；S13 `:486` + `:3186` | `sub_140047B90:70` `EXEC GremoryCaseAddItem '%s','%s',%I64d,%I64d,%d,%d,%d,%d,?,%I64d,%I64d` | `DataServerHost.cs:597`（`CGremoryCaseAddItemHandler` = 0xE5/03） | 不补 | 同上 |
| 18 | GremoryCase 用检 `0x4F/02` | S9.5 `:672`；S12 `:696`；S13 `:489` | `FUN_1400296E0` `EXEC GremoryCaseCheckUseItem %I64d, %d` | `DataServerHost.cs:595`（`CGremoryCaseWriteHandler` sub 00） | 不补 | 同上 |
| 19 | GremoryCase 删除 `0x4F/03` | S9.5 `:675`；S12 `:699`；S13 `:492` | `FUN_1400296E0` `EXEC GremoryCaseDeleteItem %I64d, %d` | `DataServerHost.cs:596`（`CGremoryCaseWriteHandler` sub 01） | 不补 | 同上 |
| 20 | 4 转技能树读 `0x7E/00` | S13 单季：`MasterSkillTree_4th.cpp:16`（`SELECT * FROM MasterSkillTree_4th WHERE Name`）；**S9.5/S12 该族 0 命中** | S21 全库 `MasterSkillTree_4th` / `ForMaster` / `4th` / `SkillPoint` / `NewSkillTree` / `NoviceSkill` **均 0 命中**；headmap 无 `0x7e` 叶 | 0 命中 | 不补 | **老季独有**（S21 无该职责 ⇒ 不算缺陷） |
| 21 | 4 转技能树存盘 `0x7E/01` | S13 `MasterSkillTree_4th.cpp:38`（`INSERT INTO MasterSkillTree_4th (Name,MasterPoint,MasterSkill)` / `UPDATE … SET MasterPoint,MasterSkill`） | 同上 0 命中 | 0 命中 | 不补 | 同上 |
| 22 | 攻城个人战绩存盘 `0x80/A0` | S13 单季：`DataServerProtocol.cpp:659` 派发 → `:3457 DS_GDSaveSiegeCharInfo` → `CastleDBSet.cpp:1054` `EXEC Z_CS_RankingSaveV2 '%s',%d,%d`；**S9.5/S12 0 命中** | S21 全库 `Z_CS_Ranking` / `RankingSaveV2` / `SiegeTotalKill` **0 命中**；headmap `0x80` 叶止于 `0x1c`（25 叶，无 A0/A1） | 0 命中 | 不补 | **老季独有**；S21 的 `Ranking*` 表（Duel/BloodCastle/ChaosCastle/DevilSquare/IllusionTemple）是竞技场排名，非攻城个人战绩，不可当等价证据 |
| 23 | 攻城个人战绩读取 `0x80/A1` | S13 `DataServerProtocol.cpp:662` → `CastleDBSet.cpp:1063` `EXEC Z_CS_RankingLoad` → 回 `0x80/0xA1` 帧带 `SiegeTotalKillCount/DeathCount` | 同上 0 命中 | 0 命中 | 不补 | 同上 |
| 24 | BombHunt 选场 `0xE8/20` | S13 单季：`DataServerProtocol.cpp` 0xE8 族 `GDReqBombHuntSelect` | S21 该职责**在 `0x12/0x20`**：headmap `0x12` 叶 `0x20` → `sub_140013A A0`（`0x140013aa0:36`）`EXEC WZ_BombHuntSetSelect '%s','%s'` | `DataServerHost.cs:584`（`CBombHuntSetSelectHandler` 注释即 `0x12/20 WZ_BombHuntSetSelect`） | 不补 | 同逻辑异码：`0xE8/20 → 0x12/20`；★ S21 的 `0xE8` 是周期增益（`0xE8/03` → `sub_1400424C0 EXEC WZ_PeriodBuffSelect`），与 24 册 §2.3 一致 |
| 25 | BombHunt 存盘 `0xE8/21` | S13 `GDReqBombHuntInsert` | `0x12/0x21`（`FUN_1400296E0` 内 `EXEC WZ_BombHuntSetSave '%s','%s',%d,%d,'%s'`） | `DataServerHost.cs:585`（`CBombHuntSetSaveHandler` = 0x12/21） | 不补 | 同上 |
| 26 | BombHunt 删除 `0xE8/22` | S13 `GDReqBombHuntDelete` | `0x12/0x22` | `DataServerHost.cs:660`（`SqlSubTemplateHandler(0x12,0x22,BombHuntSetDelete)`） | 不补 | 同上 |
| 27 | BombHunt 日志 `0xE8/23` | S13 `GDReqBombLogInsert` | `0x12/0x23` | `DataServerHost.cs:661`（`SqlSubTemplateHandler(0x12,0x23,BombHuntLogSetSave)`） | 不补 | 同上 |

**小计**：不补 19 · 归 EXDS 8 · 补 0 · 待证 0。

### 1.B `same_code_no_anchor` 31 条

这 31 条的成因是台账生成器**只登 EXEC/具名过程、不登主分发器内联 SQL**（同一根因即 N1）。逐条回源码验证「主侧确有该表/过程的读写点」后，**31 条全部裁「不补」**，工作量归 `GDS02` 重锚，不是功能缺口。

| # | 族 / 码 | 老季证据（S13 文件） | 主侧现状（file:line，本轮实测命中） | 裁决 |
|---|---|---|---|---|
| 1 | NpcTalk 圣者助手读 `0x0E/00` | `NpcTalk.cpp`（表 `EventLeoTheHelper`） | `Handlers/CharacterHandler.cs:10`（`SELECT Status FROM EventLeoTheHelper` + 无行 INSERT）、`:37` `Head => 0x0E` | 不补 |
| 2 | 圣者助手存盘 `0x0E/30` | `NpcTalk.cpp GDP…SaveRecv` | `Handlers/CharacterHandler.cs:14`（SELECT/INSERT/UPDATE 三支） | 不补 |
| 3 | 圣诞老人存盘 `0x0E/31` | `NpcTalk.cpp`（表 `EventSantaClaus`） | `Handlers/CEventSantaClausHandler.cs:15`（`SELECT Status, CONVERT(date,RewardDate) … EventSantaClaus`）、注册 `DataServerHost.cs` | 不补 |
| 4 | 任务世界读 `0x10/00` | `QuestWorld.cpp` | `Handlers/CQuestWorldHandlers.cs:9`（注释直指原版 `FUN_1400296E0 case 0x10` 内联体） | 不补 |
| 5 | 任务世界存盘 `0x10/30` | `QuestWorld.cpp GDPQuestWorldSaveRecv` | 同上族文件 | 不补 |
| 6 | 新任务世界存盘 `0x10/41` | `NewQuestWorld.cpp`（表 `NewQuestWorld`） | S21 该码是 **`MuQuestInfo`**（24 册 §十二.2 硬结论 2）⇒ `Handlers/CMUQuestHandler.cs:47` `SELECT … FROM MuQuestInfo` | 不补（同码异系统，按 S21 实现） |
| 7 | Gens 删除 `0x11/01` | `GensSystem.cpp`（`Gens_Rank`） | `Handlers/CGensRankHandler.cs:12` | 不补 |
| 8 | Gens 奖励存盘 `0x11/30` | `GensSystem.cpp`（`Gens_Reward`） | `Handlers/CGensSubHandlers.cs:15` | 不补 |
| 9 | MuRummy 卡插入 `0x12/30` | `MuRummy.cpp:191` | `DataServerHost.cs:674`（`CMuRummyCardLoadHandler` 27 槽循环）、`CBTierMiscHandlers.cs:125` | 不补 |
| 10 | Helper 数据读 `0x17/00` | `Helper.cpp`（`HelperData`） | `Handlers/CLoginChainHandlers.cs:66` | 不补 |
| 11 | Helper 数据存盘 `0x17/30` | `Helper.cpp GDPHelperDataSaveRecv` | 同上族（headmap `0x17` 有 `0x30` 叶，主侧同族文件承载） | 不补 |
| 12 | 商城道具插入存盘 `0x18/32` | `CashShop.cpp`（`CashShopInventory`） | `Handlers/CBTierMiscHandlers.cs:180`（`INSERT INTO CashShopInventory`）、注册 `DataServerHost.cs:675` | 不补 |
| 13 | 商城道具删除存盘 `0x18/33` | `CashShop.cpp` | `DataServerHost.cs:744`（`CCashShopInvDeleteHandler` = 0x18/33，不回包） | 不补 |
| 14 | 周期道具存盘 `0x18/34` | `CashShop.cpp`（`CashShopPeriodicItem`） | `Handlers/CBTierMiscHandlers.cs:229`、注册 `DataServerHost.cs:676` | 不补 |
| 15 | 幸运物品读 `0x22/00` | `LuckyItem.cpp` | `Handlers/CLuckyItemHandler.cs:9-12`（`SELECT DurabilitySmall FROM LuckyItem WHERE ItemSerial`）、注册 `DataServerHost.cs:650` | 不补 |
| 16 | 幸运物品存盘 `0x22/4A` | `LuckyItem.cpp GD…SaveRecv` | 同上（`:650` 注释「sub0 读打包 / sub4A upsert」） | 不补 |
| 17 | 活动背包读 `0x26/00` | `EventInventory.cpp` | `DataServerHost.cs:588`（`CEventInventoryQueryHandler` = 0x26/00） | 不补 |
| 18 | 活动背包存盘 `0x26/30` | `EventInventory.cpp` | `DataServerHost.cs:589`（`CEventInventorySaveHandler` = 0x26/30） | 不补 |
| 19 | Muun 背包读 `0x27/00` | `MuunSystem.cpp` | `DataServerHost.cs:590`（`CMuunInventoryQueryHandler`）、`CLoginChainHandlers.cs:305` | 不补 |
| 20 | Muun 背包存盘 `0x27/30` | `MuunSystem.cpp` | `DataServerHost.cs:591`（`CMuunInventorySaveHandler`） | 不补 |
| 21 | 攻城城主查询 `0x80/01` | `DataServerProtocol.cpp`（`WZ_CS_GetOwnerGuildMaster`） | `Handlers/CSiege80Handlers2.cs:67` `ProcName => "WZ_CS_GetOwnerGuildMaster"` | 不补 |
| 22 | NPC 修理 `0x80/04` | `WZ_CS_ReqNpcRepair` | `CSiege80Handlers2.cs:140` | 不补 |
| 23 | 税务信息 `0x80/06` | `WZ_CS_GetCastleTaxInfo` | `CSiege80Handlers2.cs:186` | 不补 |
| 24 | 公会金库改 `0x80/08` | `WZ_CS_ModifyMoney` | `Handlers/CSiege80Handlers.cs:567` + 注册 `DataServerHost.cs`（`CSiegeModifyMoney2Handler` 0x80/08） | 不补 |
| 25 | 纹章注册信息 `0x80/0A` | `WZ_CS_GetGuildMarkRegInfo` | `CSiege80Handlers2.cs:265` | 不补 |
| 26 | 城主变更 `0x80/0C` | `WZ_CS_ModifyCastleOwnerInfo` | `CSiege80Handlers2.cs:335` | 不补 |
| 27 | 进攻公会登记 `0x80/0D` | `WZ_CS_ReqRegAttackGuild` | `CSiege80Handlers2.cs:367` | 不补 |
| 28 | 纹章登记 `0x80/10` | `WZ_CS_ReqRegGuildMark` | `CSiege80Handlers.cs:478` + 注册 `DataServerHost.cs:537` | 不补 |
| 29 | 纹章重置 `0x80/11` | `WZ_CS_ModifyGuildMarkReset` | `CSiege80Handlers2.cs:395` | 不补 |
| 30 | 公会放弃 `0x80/12` | `WZ_CS_ModifyGuildGiveUp` | `CSiege80Handlers2.cs:430` | 不补 |
| 31 | 贡金/tribute `0x80/18` | `WZ_CS_ModifyMoney`（与 0x08 同过程） | 注册 `DataServerHost.cs:538`（`CSiegeModifyMoneyHandler` = 0x80/18，20B 负值守卫） | 不补 |

**小计**：不补 31 · 补 0 · 待证 0。

> ★ 附带核验（防"帧层假实装"）：`0x80` 的 25 个叶（headmap `00,01,03,04,05,06,07,08,09,0a,0b,0c,0d,0e,0f,10,11,12,16,17,18,19,1a,1b,1c`）在主侧注册表里 **25/25 一一对应**；`0x18` 的 15 个叶 **15/15 对应**（含 `DataServerHost.cs:462` 那条注释掉的 `CCashShop0FHandler(0x18,0x31)` —— 真实 0x18/31 由 `:575` 的 `CCashShopTripleHandler` 承载，非空路由）。

---

## 二、A2 · 矩阵行的漏判扫描（覆盖计数）

### 2.1 做法（换了轴，不再逐行抄矩阵）

24 册 §二矩阵有 8 列 × 约 56 行，其中大量 `?`/`○`/归属未定。本轮**没有逐行重抄**，改为两条机检轴，覆盖面比逐行更强：

| 轴 | 分母 | 本轮重做量 | 结果 |
|---|---|---|---|
| **全库 SQL 目标宇宙差集**（6,472 函数 → 表/过程名，与主侧 `.cs` 全量 SQL 差集） | **105 个目标** | 105/105 全量比对 | 未命中 2（`BanChatInfo`/`BanPostInfo`）⇒ 复核为**主侧插值表名造成的假阴性**（`Handlers/CBanChatPostHandler.cs:39` `string table = _sub==0x08?"BanChatInfo":"BanPostInfo"`，另有 `CCharacterSelectHandler.cs:192-193`、`DataServerHost.cs:517-518`）⇒ **真缺口 0** |
| **逐叶目标集 vs 同 head 文件目标集**（抓"只有帧层"） | 134 个含 SQL 的叶（92 head） | 134/134 全量比对，12 报缺逐条回源码 | 12/12 假阳性（插值表名 6、类-头声明启发漏配 3、正则碎片 `o`/`t`/`l` 3）⇒ **新抓功能级缺口 0** |
| **矩阵行逐行重做**（人肉回源码 + 伪码双证） | 56 行 | **重做 24 行** | 见 §2.2 |

未重做的 32 行集中在：S20.2 列不可判的 head 级差分（§2.5 的 head 面本就标了不可判）、`0xF8` 28 sub 的 ArcaBattle 细分、`0xFB` ITL 细分、`0x90/0xEC/0xFD` 系 18 族的"无老季蓝本"判定（§2.7 本轮只抽查了 ITL 与 PlayTime 两行，见 A4）。

### 2.2 本轮订正/加固的 24 行（新抓项用 ★）

| 矩阵行 | 24 册原判 | 本轮结论 | 硬证据 |
|---|---|---|---|
| 名字检查/改名 `0x0A/0x0B` | 主侧 `?`、原版 `?` | 主侧**已实装**（27 册已订正）；★ **S21 原版 DS 的改名是真过程**：`FUN_1400296E0` 内 `EXEC WZ_RenameCharacter '%s','%s','%s'`；`NameCheck` 串全库 0 ⇒ 检查不独立成职责，改名独立成支 | 伪码 `0x1400296e0` |
| 扩展仓库（老季 `0xDA`） | S21 `◐（headmap 未定位）` | ★ **headmap 确实 0 归属，但原版有 6 个函数含 `ExtWarehouse`**；S13 有运行时（4 文件），S9.5/S12 0 ⇒ 老季仅 S13 一季；主侧已实装（`WarehouseHandler.cs` 分流） | 全库 `ExtWarehouse` = 6 fn |
| 组队匹配 `0xA4`/`0x29` | 归 EXDS，DS 留两列 | ★ **升级为硬证**：S21 DS 的 `CPartyMatching` 只有 vftable 初始化（`sub_14005E1F0`），与 27 册 `0xA3 CGuildMatching` 死类定案同构 | 伪码 `sub_14005E1F0` |
| 攻城 Siege `0x80` | 17 条 `WZ_CS_*` | ★ 叶集 = **25**（非 17），主侧 25/25；S13 独有的 `A0/A1` 在 S21 无 | headmap + `DataServerHost.cs` |
| 商城 `0x18` | 12 条 SQL / 15 sub | 叶集 15，主侧 15/15；S13 的 `32/33/34` 三支主侧均已实装 | 同上 |
| 大师/增强技能树 `0x0D` | ● ● ● | ★ `0x7E` 4 转树在 S21 **0 命中** ⇒ S13 单季，老季独有 | 全库 `4th`/`ForMaster` = 0 |
| 任务世界 `0x10` | S13 `QuestWorld.cpp`+`NewQuestWorld.cpp` | ★ 24 册 §十二.2 结论复现：S13 `NewQuestWorld` 表 ⇒ S21 `MuQuestInfo`，**主侧按 S21 实现，S13 不可当蓝本** | `CMUQuestHandler.cs:47` |
| ITL `0xFB` | §2.7 列"七季全无" | ★ **改判半无**（见 §2.3） | S16 `EventManager.cpp:262,332,429,564` |
| PlayTime / MU2003 / 周年 | §2.7"全无" | 复现成立；★ 但登记 S16 的 `PlayTime` 命中是 `ImperialFortress.PlayTime`（**异职责，已排除**） | S16 `GameServer.cpp:466`、`game.sql:42448` |
| GremoryCase | 归在"S13-only 27 条" | ★ **三季均有（S9.5/S12/S13）**，标签误 | `DSprotocol.cpp:666-675/6022`、`:690-699/6099`、`DataServerProtocol.cpp:483-492/3186` |
| BombHunt | 归在"S13-only" | ★ S21 有但**迁码 `0xE8→0x12`**；S21 的 `0xE8` 已被周期增益占用 | headmap `0x12/{20,21,22,23}` + `sub_140013AA0` |
| 个人商店估价/续约 | S21 `●（1 head 无 sub，3 SQL）` | 复现（`0x7C` head-only，3 条 SELECT）+ 主侧 3 支 | headmap `0x7C` |
| 好友/邮件/聊天房 | 归 EXDS | 复现（本轮未重做，27 册已验迁移时点） | — |
| 怪物灵魂转换器 `0xF2` | 半无（仅 S16 GS） | 未重做 | — |
| 迷宫 `0x77` | 半无（S13 另一代过程） | ★ 主侧**已含 `T_LabyrinthLeagueReward`**（读 `LabyrinthRewardClaim.cs:25,194`、写 `LabyrinthSettlement.cs:313`），但 **24 册 P2-10「0x77 赛季重置是否清 Reward 表」仍未拍板**，本轮不裁 | — |
| `0xFC` / `0xA3` | 归属未定 | 27 册已定案，本轮未重做 | — |
| 矿业 `MineSystem` | S21 `○` | ★ 全库 `MineSystem` 0 命中复现 ⇒ 老季独有（S9.5/S12 `case 0x4C`） | 全库 grep |
| ClassDefData / TempUser | S21 `○` | ★ 全库 `ClassDefData` / `TempUser` **0 命中**复现 | 全库 grep |
| 其余（0x05/0x09/0x23/0x27/0xE6·0xE7/0x11/0x12/0x1F/0x17/0xBC/0xE9/0xFD…） | ●/●/● | 由 §2.1 两条机检轴整体覆盖，未见反例 | — |

**结论**：**A2 未抓到"老季 ≥2 家有实现 + S21 原版有 + 主侧缺或只有帧层"的新真缺口。** 这是一个负结果，但它把 24 册 §二矩阵里所有 `?` 型悬案一次性收敛了（除了 S20.2 head 面），并把"缺口在哪里"这个问题的答案钉死在 **27 册 §三 的分支/帧级清单**上——那批缺口与跨季蓝本无关，靠老季源码找不出来。

### 2.3 本轮新增的、需要登记为"矩阵级"事实的两条

- **N1（方法级缺口）**：S21 DS 的**主分发器 `FUN_1400296E0` 在 headmap 里 0 归属**，而它独自承载 171 条 SQL / 71 个目标；`igcn_ds_logic_map.py` 生成器同样只登 EXEC 具名过程 ⇒ 台账的 `sqlgrp` 空列（31 条）与矩阵的 `headmap 未定位`（ExtWarehouse）都是**同一根因的两个症状**。**覆盖率若继续以 296 叶为分母，会长期低估原版面**。建议下一轮把覆盖率轴换成"105 目标宇宙 + 296 叶路由"双轴。
- **N2（§2.7 改判）**：ITL 由「七季全无」改判「半无」，蓝本面 +S16 GS 运行时 +OpenMU C# 玩法，但**落库蓝本仍为无**（S16 是 MySQL 且零过程）。

---

## 三、A3 · 蓝本可搬面（对 24 册 §六 的增补与订正；只列新增/订正行）

| 族 | 24 册 §六 原判 | 本轮增补 / 订正 | 搬到 DS 的接线成本 |
|---|---|---|---|
| GremoryCase | 未入 §六（被标 S13-only） | **首选蓝本改 S9.5**：`IGCN-S9.5-完整版/zSources/DataServer/DSprotocol.cpp:6015`（`GDReqGremoryCaseItemList`，含 N 条记录打包循环）；备选 S12 `DSprotocol.cpp:6099`（同构）、S13 `DataServerProtocol.cpp:3178/3209`。⚠ 过程名三代不同（`IGC_GremoryCase_GetItemList` / 裸 `GremoryCase_*`），**按 24 册口径码值/名字不同不算差异，但列集必须回 S21 伪码 `sub_1400475F0` 重取** | 主侧已实装（0xE5）⇒ **本轮无需搬**；此行只为防 §十二.3 误标复发 |
| BombHunt | 未入 §六 | **蓝本 S13 单季**：`DataServerProtocol.cpp` 0xE8 族 + `WZ_BombHuntSet{Select,Save,Delete}` / `LogSetSave`。S21 码在 `0x12/20-23` ⇒ 搬时**先按过程名再按码**（24 册 §十二.2 规矩 3 的又一次验证） | 主侧已实装 ⇒ 无需搬 |
| SiegeCharInfo（攻城个人战绩） | 未入 §六 | **蓝本 S13 单季，现成可照搬**：`CastleDBSet.cpp:1054`（存：`EXEC Z_CS_RankingSaveV2 Name,Type,Value`）+ `:1063`（读：`EXEC Z_CS_RankingLoad` → 回 `SiegeTotalKillCount/DeathCount` 帧） | ⚠ **S21 原版无该职责** ⇒ 属【老季独有】，**不作为缺陷补**；若产品侧要"攻城个人战绩"，蓝本与接线（0x80 head 级新 sub）都已备好 |
| 4 转技能树 | 未入 §六 | **蓝本 S13 单季**：`MasterSkillTree_4th.cpp:16/38`（读：无行时 `ForMasterPoint=0` 且 `memset(MasterSkill,0xFF)`；写：SELECT 判存 → INSERT/UPDATE 二分支） | 同上，【老季独有】不补；其"无行回 0xFF"三支结构可作 `0x0D` 族的旁证参照 |
| ITL 幻之联赛 | §六 写「无老季蓝本，只能照 S21 伪码自建」 | **订正为半无**：玩法/开赛/计时蓝本 = **S16 `Game/EventManager.cpp:262,332,429,564`（`sIllusionTempleMgr`）+ `Game/EventCommon.h`**；C# 形态蓝本 = **OpenMU `GameLogic/PlayerActions/Craftings/IllusionTempleTicketCrafting.cs`、`MiniGames/MiniGameOpeningStateRequestAction.cs`**。⚠ **落库蓝本仍为无**（S16 MySQL 零过程，OpenMU 用 EF） | DS 侧只需落库面 ⇒ **`RankingIllusionTemple` / `WZ_ITL_*` 仍按 `ds_dispatcher_profile.tsv` + `ds_pseudo` 自建**；GS 侧玩法可搬 S16/OpenMU（属 GS lane） |
| PlayTime / 周年 / MU2003 | §六「无老季蓝本」 | **维持**；登记反证：S16 的 `PlayTime` 命中是 `ImperialFortress.PlayTime` 设置项（异职责） | 自建 |
| 组队匹配 `0x29` | §六 已列 S13 DS 本进程蓝本 | **维持蓝本判断，但归属改判**：S21 侧 DS 仅死类 vftable + 两列 ⇒ **整族蓝本移交 EXDS lane**（`参考-S16-Legend/Game` 与 OpenMU 亦无 DS 版） | DS 侧**不应实装**（24 册 §六 好友行的"本行只为防重复造"同样适用） |
| 好友/邮件/聊天房 | §六 已标"属 EXDS lane" | 未重做（27 册已验迁移时点） | — |

---

## 四、尽力项（A4 / A5）

### A4 · 「七季全无」反向抽查（抽了 8 行，推翻 1 行）

| §2.7 行 | 抽查语料 | 结果 |
|---|---|---|
| ITL `0xFB` | S16 / MuEmu-CS / OpenMU | **推翻 → 半无**（见 §2.3） |
| PlayTime / Anniversary | S16 命中 `PlayTime` | **维持全无**（S16 命中是 ImperialFortress 时长，异职责） |
| BattlePass `0x90` | S16 / MuEmu / OpenMU = 0 | 维持 |
| 入场限次 `0xEC` | 三树 = 0 | 维持 |
| Artifact `0x75/00` | 三树 = 0 | 维持 |
| 之翼/强化核心 `0x75/05-08,10-11` | 三树 = 0 | 维持 |
| AccountLockout `0xFD/10,11` | 三树 = 0 | 维持（OpenMU `LockoutEnd` 属 ASP.NET Identity 面板，24 册已排除，本轮复认） |
| GuildWarLog `0xFD/50` | 三树 = 0 | 维持 |
| **补充**：GremoryCase / BombHunt 的"单季"标签 | S9.5 / S12 | **推翻**（GremoryCase 三季均有；BombHunt 确为 S13 单季但 S21 有） |

### A5 · 24 册 §七.1 / §七.6 能否不启动 IDA 推进

| 项 | 结论 | 缺什么 |
|---|---|---|
| §七.1 **S20.2 逐 head 分派表** | **推不动**。`S20 取证材料（未随仓分发）/` 只有 Ghidra 浅导出文本（`DataServer_recovered.c` 95,998 行 + `recovered_strings.txt`），**无 S20.2 原版 PE**：`find S20 取证材料（未随仓分发） -iname '*.exe'` 命中全在 `tools/ghidra_*/` 里（样例工程），无 `DataServer.exe`。`dump/DataServer.exe`/`DataServerU.exe` 是 **S21** 镜像（`ds_pseudo` 与之同源），不能拿来当 S20.2 语料 ⇒ 没有 `.pdata` 就抽不出跳转表，纯 python 也无从下手 | **缺 S20.2 `DataServer.exe` 原始二进制**（或它的 `.pdata`/IDA 工程）。注：S20.2↔S21 的**持久化面已 105/105 + 55/55 全等**（24 册 §2.5），head 面差分的**边际收益本就低** |
| §七.6 **S9.5 三份副本一致性** | **推不动**。本仓 `_reference/` 目录**不存在**（`ls _reference` 空）；外部 `E:\IGCN S21\` 下只有单份 `IGCN-S9.5-完整版`。没有第二/第三份，`diff -rq` 无从对比 | 缺 `_reference/IGCN-Suite-9.5.1.20` 与 `_reference/official-9.5.1.15` 两棵树（或任一）。**若补齐，此项不需要 IDA**，一次 `diff -rq zSources/DataServer <copy>/DataServer` 即可收口 |
| §七.3 **`0x6E` vs `0xE9` BlockChat** | ★ **本轮部分推进**：headmap `0x6e` 叶 = **0**，`0xe9` 叶 = 1（head-only，SQL `SELECT * FROM BlockChat WHERE CharacterIndex=%I64d`）；全库 `BlockChat` 仅 2 fn ⇒ **0x6E 在 S21 DS 无叶**，`CBlockChatHandler` 的 0x6E 挂法应注销/改 0xE9 | 若要彻底定案需确认 0x6E 是否被 `FUN_1400296E0` 的 head 级内联吞掉（本轮未逐支读 6,078 行的 0x6E 支） |
| §七.2 **`0xFE` 兜底** | 27 册/G 轮已定案，本轮未重做 | — |
| §七.4 **`0xA3`** | 27 册已定案（死类），本轮未重做 | — |
| §七.9 **`observed=True` 覆盖度** | 未刷新（本轮无真帧语料） | 缺抓帧通道 |

---

## 五、诚实清单：未做 / 证据不足

1. **32 行矩阵行未逐行重做**（§2.2 只重做 24 行）。其中 `0xF8` 28 sub、`0xFB` 11 sub、`0xFD` 30 sub 的**支内三级完整性**本轮只做了"目标宇宙级"整体覆盖，没做到"逐支列序/回帧字段级"——那属 27 册 §五.3 的 `GDS02` 轮，不是跨季 lane。
2. **"主侧已实现"的口径** = 路由在位 + SQL 文本/过程名在位 + 分支注释与伪码同向。**不等于**真机/真库验证。本轮 58 条全部沿用该口径，因此**没有任何一条可以写成"已验证"**（24 册 §3.3：真库执行覆盖 0）。
3. **`T_FriendMain`/`ChatRoom`/`T_PartyMatching` 等 EXDS 归属**沿用 24 册 §2.6 的实测计数，本轮未重做（且 24 册 §七.4 已声明本仓无 EXDS headmap json）。
4. **S16 / MuEmu-CS / OpenMU 的 DS 列仍不可建**（24 册 §2.0 结论，本轮无异议）。这使"老季有"这一侧天然只有 **S9.5/S12/S13 三季**可判 ⇒ 对任何"S13 有、S9.5/S12 无"的行，其"老季有"的强度只有 1/3，本轮已按此给 §一 每条都标了季数。
5. **未裁决的产品口径项**（跨季 lane 无权拍）：`0x77` 赛季重置是否清 `T_LabyrinthLeagueReward`（P2-10）、是否加 `EuropeLicenseServer/NewLicenseServer/RecordProtocol` 三 ini 键（P2-9）、`0x30` 短帧整行清零是否改为长度门拒收（P1-7）。
6. **禁止事项遵守**：未修改任何 `.cs`/`.ini`/既有条账；产物仅落在本目录两个文件。

---

## 六、给协调者的一句话

**跨季这一侧已经没有缺口可抓了**：58 条待判清单裁完是「补 0」，两条机检轴（105 目标宇宙 / 134 叶目标集）也是「0 新缺口」。现在唯一还有真实缺口的地方是 27 册 §三 那张表（op48 双发、op233 `[11]`、`0xFD/10` 零应答、`0x71`/map C、op53 两帧、多 GS 广播、`0x30` 短帧），**它们是帧/分支级问题，不是"老季有我们没有"的问题**。另外请把 N1（`FUN_1400296E0` 主分发器在 headmap 0 归属、独承载 71 目标）当作覆盖率口径缺陷登记——它同时解释了 27 条假缺口、31 条 `sqlgrp` 空列和 ExtWarehouse 的"headmap 未定位"三个症状。

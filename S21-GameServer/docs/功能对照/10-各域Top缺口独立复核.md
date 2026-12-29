# 八域【缺口】Top-3 主张 · 独立复核

复核人：结论复核员（红队）；复核日期 2026-10-30；方式 = 只读探查，未改任何源码与他人报告。
复核范围 = 8 份对照报告【缺口】节的前 3 条，共 24 条。每条都做了：① 定位报告主张并抽主侧 file:line；② 亲自打开该行窗口；③ 亲自打开原版真值（`ds_decomp.json` 伪码 / `ds_all_functions.c` / `ds_headmap_full.json` / `ida_pseudo/GameServer_pseudo/shard_*.json`）；④ 按"只看功能与结构，不看码值"的口径裁定；⑤ 找旁路。

## 〇、一句话结论

**24 条 = 成立 22 / 夸大 2 / 误报 0。** 八份审计的证据链整体扎实，没发现编造的行号或不存在的原版符号（我逐条抽检了 `sub_1400296E0 case 5`、`case 0xC n48==48`、`ds_all_functions.c:13032/13044/43177/45746/45830/24961`、`shard_015 [gObjAddMonster] …20000`、`shard_014 GetMapServerGroup`、`shard_002 0x14001d9a0`、`shard_006 0x14011e090`，全部命中）。
汇总时必须处理的两条：**04a G5（夸大——把已实装并真发的"玩家出现帧/地面物品帧"也算成缺）**、**07 第 3 条（夸大——读侧实际回 5 列，报告写"连 3 列都不回"）**。
另外 4 条虽成立但**必须降级或合并**（见下表"汇总时怎么用"列与第四节）：`04b #2/#3` 与 `04b #1` 是同一物理缺口拆成三行；`02 G2 / 02 G3 / 05a G1 / 07 #2 / 07 #3` 全部落在"DS 侧 head 级通配吞写支"这一个模式上；`08 G1` 与 `04a G3` 是同一段死代码；`04b #1` 与 `03 G1/G3`、`05a G2` 互为因果，不可当 5 条独立工作量排。

## 一、复核总表

| 报告 | 条目号 | 主张一句话 | 裁定 | 我亲眼核对到的事实(file:line) | 汇总时怎么用 |
|---|---|---|---|---|---|
| 02 | G1 | 仓库 0x05/0x30 写支缺失 ⇒ 入仓物品永久丢 | **成立** | `S21-DataServer/src/Handlers/WarehouseHandler.cs:22-23`(Head 0x05, SubHead=null)、`:46-49`(只分 `b[6]==0x40`)、`:60-66`(SELECT＋无行时 0xFF×6000 建行)、`:96-105`(无条件回 6040B 读帧)；全仓 .cs 无 `UPDATE warehouse SET Items=?`/`SET pw=`。原版真值：`ds_decomp.json#0x1400296E0` `case 5: n64==48` ⇒ 绑 6000B 参数 + `UPDATE warehouse SET Items=?,Money=%d` / `UPDATE ExtWarehouse … AND Number=%d` + 无条件 `UPDATE warehouse SET pw=%d`，不回帧 | P0 首位保持；旁路=零（详见第四节） |
| 02 | G2 | 0x24 移动只有背包支，装备/缪恩/仓库执行器为零 | **成立** | `S21-GameServer/src/GameServerHost.cs:3267-3280` 类注释自陈"其余 sFlag…本仓只建模背包 ⇒ 回 24B 拒绝帧"；`:3281 HandleItemMove` 只有 `request.SourceFlag == MoveStorageInventory` 一条建模路；`DuplicateItemGuard.cs:50-60` 自列 7 个"尚未建模容器段"（+980/+1192/+1248/+5192…） | 成立；但注意报告自己登记了"原版对 sFlag==0 也无执行支"，故"背包内拖动"不应计入本条工作量 |
| 02 | G3 | 个人商店 GS 面 + DS 写支 + EX 0x7C 子码全缺 | **成立** | `S21-DataServer/src/Handlers/CPersonalShopHandler.cs:14-15`(0x7C, SubHead=null)、`:42` 仅 SELECT；`S21-EXDataServer/src/EXDataServerHost.cs:252-259` 0x7C 与 0x71/0x72/0xA4/0xBF 同落"只打日志"分支；GS 侧无 PersonalShop 协议类（`grep -rn "PersonalShop" S21-GameServer/src` 只命中守卫/注释）。原版真值：`ds_all_functions.c:63554/63632/63694`（SELECT/UPDATE/`INSERT INTO PersonalShopRenewalList (Account,Name,ShopName,Status,Items)`） | 成立；GS 面是主体，DS 写支只是 1 个 handler 的分流 |
| 03 | G1 | 战斗伤害结算全链缺（技能包只解析不发帧） | **成立** | `GameServerHost.cs:2180 HandleSkillAttackFamily` 方法注释自陈"**不发任何帧**"，7 码 case 体全为 `_log.*` + return；`CombatPipeline.cs:233 ApplyDamage` 仅 HP 直减+死亡计数，仓外调用点只有 `LuaCalcHostApi.cs:1414/1430`（Lua 全局）与 SelfTest ⇒ CG 包无路进入 | 成立；与 04b #1 同因（无怪可打），排期必须并列 |
| 03 | G2 | GS 从不发起存档（DG 0x30/0x0D/0x33…零发帧） | **成立** | GS 里 `GameProtocol.BuildDevsFrame` 的**全部**调用点=4：`CharacterListProtocol.cs:118`(0x01)、`CharacterOpsProtocol.cs:251/263/271`(0x02/0x03/0x04)；另 `LuaCalcHostApi.cs:1495-1498` 一条 0x05/0x40 罚金帧。DS 0x30 侧确实就绪：`Handlers/CCharacterSaveHandler.cs:27`。原版真值：`ds_decomp.json#0x1400239D0` 的 `UPDATE Character SET cLevel…MagicList=?…` 含 EffectList/PkCount/FruitAdd/SubPoint 串 | 成立，但表述要改：不是"零发起通道"，而是"只有 5 条登录/罚金支"（见第四节） |
| 03 | G3 | 击杀经验/升级/MasterLevel 成长面为零 | **成立** | `GameObjectProperties.cs:118 "Experience" 200` 仅是镜像槽位，全 GS 无写者；`CharacterAttributes.cs:131` 只从 DG 回包读 LevelUpPoints、`:265` 只减不增（加点消耗）；无 LevelUpSend/MasterLevelUpSend 构造器调用 | 成立 |
| 04a | G7 | 无图→GS 实例路由（多 GS 拓扑静默失败） | **成立** | 全仓 .cs 检索 `MapSvr` 仅命中 DS 攻城族对 `MapSvrGroup` 字段的回显（`.bak_`/`S21/ServerSource` 副本内），GS/Join 无任何图归属逻辑；`S21-JoinServer/src/ServerRegistry.cs:8,35` 只有 `ServerCode`。原版真值：`ida_pseudo/GameServer_pseudo/shard_014.json` 含 `GetMapServerGroup` 串 | 成立；单机部署可后置，报告自己的影响句也这么写 |
| 04a | G5 | 视口下行"只做 2/8 件"⇒ 玩家外观/地面物品缺 | **夸大** | "2/8"数字属实：原版 `shard_017.json#0x1404AA8A0` 体内实调 8 个序列化器（B65D0/B67E0/B6D00/B7050/B7400/B75C0/B7A80/B7FE0），主侧只接 `Viewport.cs:1229 FlushPlayerAppearances` + `:1316 FlushItemDetails`，且**两者真发帧**（`:1259-1265 SendFrame(ownerIndex, BuildPlayerAppearFrame(others))`；tick 接线在 `GameServerHost.cs:4488-4495`），另 `:903-907` 有移除帧。故影响句里的"玩家外观…缺""地面物品…缺"两处**不成立** | 保留条目、改写影响句：缺的是怪物/NPC/魔法/商店摊/扩展外观 6 支（其中怪物支的上游是 04b #1） |
| 04a | G8 | 0x86 传送执行恒回 result 3 | **成立**（影响待对账） | `GameServerHost.cs:1656-1675 HandleTeleportExecute`：五重门后**无条件** `TeleportProtocol.ExecuteZeroImageReplies++` + `BuildReply(ResultInvalidTarget)`，无任何 type 分支；`TeleportTables.LoadGates/LoadMoves` 已在 `:572-592` 装载 `data/Move/Gate.xml`+`Move.txt`，但执行器不查它。原版真值：`shard_002.json#0x14001d9a0`（10,327B）确有 `if ((_BYTE)v10)` 的 type 分岔与 `sub_14038FD50(…,7196,7)` 卷轴支 | 排期按"补门序"排，不按"可用性级"排：主侧第 48 轮的"零像裁定"未被我推翻也未被证实（见第五节） |
| 04b | #1 | GS 权威实体表 + 怪物 tick 循环完全没有 | **成立** | `ClientListener.cs:96-99` 自述"本重写版未建模怪物/NPC 系统，20,000+ 怪物槽不存在"（:99 精确命中）；`grep MonsterTick\|SpawnMonster\|AddMonster` 在 GS 命中数 0；`GameObjectProperties.cs:196-202,533` 的 DieRegen/Regen* 只是镜像。原版真值：`shard_015.json` 有 `"[gObjAddMonster] … count:20000"` | P0；但它是 03 G1/G3、05a G2、04a G5 的共同上游，**汇总时算一条根因** |
| 04b | #2 | 刷怪/再生表装载缺失 | **成立（同源重复）** | `S21-GameServer/data` 下 `find *onster* *Regen*` = 0 个文件（只有 Character/Custom/Item/Move/Quest/Skill/Terrain/Effect.txt）；无装载器。原版真值：`shard_002.json#0x14002e120` 内 `RegenMapNumber`/`DieRegen`/`TopHitDamage` 串实测存在 | 并入 #1 的"数据装载"子项，不单独计条 |
| 04b | #3 | 怪物 AI 索敌/追击/攻击缺失 | **成立（同源重复）** | 无任何 AI 代码；原版真值：`shard_006.json#0x14011e090` 含 `MonsterAIAgro`（实测命中） | 并入 #1 的"行为"子项 |
| 05a | G1 | 0x0C/0x30 QuestKillCount 写支缺失，写请求收到读回帧 | **成立** | `S21-DataServer/src/Handlers/CQuestHandler.cs:13-14`（Head 0x0C / SubHead=null，报告引用行号精确）+ `:41` 只 SELECT + `:44-58` 无条件组 88B 回帧。原版真值：`ds_decomp.json#0x1400296E0` `case 0xC: n48 = pkt[6]; if(!n48) sub_140062400(读); if(n48==48)` ⇒ `SELECT Name` 探针 + `INSERT INTO QuestKillCount(…13 列)`/`UPDATE`，只 CloseCursor 不回帧；`ds_execute78_sql.tsv` head `0x0c` 三条 SQL 与之一致 | P0 保持；顺带：主侧读支只取 2 组(MonsterClass1/2)，原版 5 组，属同条内的小缺 |
| 05a | G2 | 任务目标推进无写者（progress 计数永不 +1） | **成立** | `grep -rn "progress\[" S21-GameServer/src` 只有 `QuestProtocol.cs:462`(接受时初始化)、`:527/:596`(完成时清零)、`QuestProgressTable.cs:10-14`(文档) ⇒ 无自增点 | 成立；但真正的写者前提是 04b #1（没有怪可杀），排期须同批 |
| 05a | G3 | QuestWindows GS 面板 0 实现（有硬盘没显示器） | **成立** | `S21-GameServer/src/QuestWindowsManager.cs` 全文 19 行，唯一方法 `Load()` 只 `_log.Info`；`find -iname QuestWindows.xml` 全仓 0 命中。原版真值：`ds_headmap_full.json` head `0xfd` 的 0x59/0x60 双支 + GS `shard_016#0x14042c7f0` | 成立 |
| 06a | #1 | GS 公会对象/状态机缺失 ⇒ 入会恒失败 | **成立** | `GameServerHost.cs:2464-2482 HandleGuildJoinRequest`：注释与代码都写死"目标无公会（本重写版恒成立）⇒ E2 04"，只发 `GuildProtocol.BuildGuildError(4)`；`grep -rn BuildDataServerFrame --include=*.cs .` **全仓仅 1 处命中=定义本身**（`GuildProtocol.cs:~~352~~ ⇒ 现值 :355`）⇒ 零调用者坐实 | P0；旁路见第四节（DS 有名册容器可复用） |
| 06a | #2 | 联盟/敌对 G_Union/G_Rival 写支未实装 | **成立** | `CGuildE0Handler.cs:52-65 UnimplementedOpsNote` 把 op 0/230/235 仅登记为文字，实装 switch 只有 `:97-105`(op 2/48/49/50/51/55/56/225/226)；`.NET` 唯一 G_Union/G_Rival 写句是删会清理 `:299-300`。原版真值：`ds_all_functions.c:45746/45753` `UPDATE Guild SET G_Rival=%d WHERE Number=%d`、`:45830/45837` `UPDATE Guild SET G_Union=%d` | 成立，但报告"永远无法被写入"应加限定："除删会清零路径外无法写入"（报告正文已自陈，标题句略硬） |
| 06a | #3 | 公会战只有日志没有战局 | **成立** | `GameServerHost.cs:2507` 0x61 仅落在 `DescribeGuildFrame` 的字符串描述；`BuildGuildWarStart/BuildGuildWarError/BuildGuildWarNoGuild` 的**唯一**引用者是 `SelfTest.cs:10869/10874`；Lua 注入口 `LuaCalcHostApi.cs:654 GuildWarState = null` 默认未注入。原版真值：`ds_all_functions.c:24961 INSERT INTO GuildWarLog(…ExitType…)` 存在（DS op50 已接） | 成立 |
| 07 | #1 | GS EventItemBag 装载 + 统一发奖出口完全没有 | **成立** | 全仓 .cs（含 DS）`grep -i EventItemBag` = **0 命中**；`find S21-GameServer -iname *EventItemBag*` = 0；DS 侧也没有可替代的物品落地写路径（`CEventInventoryHandler.cs:48` 只是 BattleCore 表复制，`CGremoryCaseAddItemHandler.cs:158` 只写 T_PetItem_Info）。原版真值：GS `shard_015/016` 实测含 `"EventItemBag loaded successfully"`、`"[EventItemBag][%s] Dont Support Item [Section:%d][Type:%d]"` | P0：它同时卡住 7 个活动，影响句名副其实 |
| 07 | #2 | BattlePass 0x90 写侧缺失（通配吞写支） | **成立** | `CBattlePassHandler.cs:19-20`(Head 0x90/SubHead=null) + 全文件只有 2 条 SELECT(`:48`/`:65`)；`grep BattlePassInfo --include=*.cs S21-DataServer/src` 只命中本文件。原版真值：`ds_all_functions.c:13032 INSERT INTO BattlePassInfo(13 列,StartDate=GETDATE())`、`:13044 UPDATE BattlePassInfo SET 8 列`、`:13069/13084` DailyMission INSERT/UPDATE；`ds_headmap_full.json` head 0x90 的 calls 含 `sub_140012300` | P0 保持 |
| 07 | #3 | EventEntryLimit：8 列全读 + 写支 + 跨零点全清皆缺 | **夸大** | 写支与清零确实缺（`CEventEntryLimitHandler.cs:12-13` 通配、全文件无 INSERT/UPDATE/DELETE；原版 `ds_headmap_full.json` 0xec = `sub_140045170`(读)+`sub_140045650`(写)，`ds_all_functions.c:43177 INSERT 9 列`、`:43187-43218` 8 条按 EventType 分派的 UPDATE、`:42871 DELETE FROM EventEntryLimit`）。**但"我方读侧连 3 列都不回"错**：`:38` 实测读并回 5 列（BloodCastle/ChaosCastle/DevilSquare/DoubleGoer/ImperialGuardian），28B 帧 `[10..14]` | 条目保留、影响句改写为"读侧 5/8 列"；清零环可挂 `DataServerHost.cs:671 ItemDropLimitLoopAsync`（已存在同款 10s 环，成本低于报告暗示） |
| 08 | G1 | GS 反作弊仅建模 4/8，且检查绑在日志开关上 | **成立（实际更重）** | `AntiHackManager.cs:28`、`:52`、`:80` 三处 `if (!_config.WriteAntiHackLog) return true;`（报告引 :28/:52/:80 精确）；更重的是：`grep -rn "AntiHack" --include=*.cs` 全仓只有该类自身 + `GameServerConfig.cs:43` 的配置字段 ⇒ **该类从未被 new、从未被调用**，4 个检查在运行时也是零生效 | P0（安全）；把"未接线"一并写进结论，否则补做者只会补开关 |
| 08 | G2 | 信封会话计数器解密后直接丢弃（无重放防护） | **成立**（影响自评待证） | `TransportCipher.cs:274` 注释 `plain[0] = 会话计数器` + `:281 return plain.AsSpan(1, payloadLength)`（不判序不判重复）；`:297 plain[0] = _sendCounter++`；全文件 `recvCounter` 0 命中 ⇒ 主侧现象确证。原版**校验侧**行为未取证，报告自陈"按待证优先补证处理"⇒ 未越权下结论 | 收录，但优先级标注为"需先 A/B 取证"，不得按已证实缺陷计分 |
| 08 | G3 | Lua 钩子 20 条只接少数，宿主 API 覆盖 ~1/3 | **成立** | `LuaHook.cs:89-…` 枚举实测 **20** 个成员；生产派发点只有 3 处：`LuaBridgeHost.cs:513(PacketRecv)/564(ItemGet)/618(ItemDrop)`（`grep Dispatch(LuaHook.` 排除 SelfTest 后仅剩这 3 条），`GameServerHost.cs` 侧 0 命中 ⇒ 报告说"5/20"偏乐观，真实更差 | 成立；数字更正为"3/20 已接线" |

## 二、夸大与误报明细

### 2.1 04a G5（夸大）
- **底层现象成立**：主侧确实只实现 8 支序列化器中的 2 支（原版 `sub_1404AA8A0` 内我数到 8 个 `sub_1404B*` 调用：B65D0/B67E0/B6D00/B7050/B7400/B75C0/B7A80/B7FE0）。
- **夸大在哪**：影响句写"视野内玩家外观、地面物品、怪物/NPC 出场包缺 ⇒ 客户端图面看不见东西的根因之一"。前两项**已被覆盖且真发帧**：`Viewport.cs:1259-1265` 走 `SendFrame(ownerIndex, BuildPlayerAppearFrame(others))`（玩家出现帧 `C2 … 12 …`），`FlushItemDetails`(`:1316`) 由 `GameServerHost.cs:4492` 在每拍调用，`:903-907` 还有移除帧。"看不见东西"的真实成因是 04b #1（根本没有怪/NPC 实体），不是这 6 支缺。
- **正确表述应为**：视口 tick 已发"玩家出现 / 移除 / 地面物品详情 / 批量槽位"四类；缺 6 支 = 怪物与 NPC 出场、魔法效果、商店摊、扩展外观、特效、以及 B65D0 的批量入视野帧；其中"怪物/NPC 出场"的阻塞项是 04b 的实体表，不是本条。

### 2.2 07 第 3 条 EventEntryLimit（夸大）
- **底层现象成立**：0xEC 在原版是读/写双支（`ds_headmap_full.json` 0xec 的 calls = `sub_140045170` + `sub_140045650`），主侧 `SubHead => null` 只发 SELECT；跨零点 `DELETE FROM EventEntryLimit`（`ds_all_functions.c:42871`）与组帧广播也不存在。
- **夸大在哪**：影响句"我方读侧连 3 列都不回"。`CEventEntryLimitHandler.cs:38` 实测读 `EntryBloodCastle, EntryChaosCastle, EntryDevilSquare, EntryDoubleGoer, EntryImperialGuardian` 五列并在 28B 帧 `[10..14]` 回给 GS，缺的是 `EntryIllusionTemple/EntryBattleBoss/EntryMazeOfDimensions` 三列。
- **正确表述应为**："读侧回 5/8 列（缺幻影/战斗Boss/次元迷宫三项），写侧与每日全表清零缺失 ⇒ 闸门只对已读的 5 类活动部分可见、且永不归零"。

### 2.3 无误报，但有 3 处"表述需收窄"（不影响成立判定）
1. **06a #2** 标题"完全未实装"：实为"除删会清零（`CGuildE0Handler.cs:299-300`）外未实装"，报告正文已自陈，标题句偏硬。
2. **03 G2** "GS→DS 发起侧整体缺失"：GS 有 `LuaCalcHostApi.SendToDataServer`（`:1324/1487-1498`，宿主在 `GameServerHost.cs:682` 注入）这一条通用出口，当前只被 0x05/0x40 罚金帧使用；不是"零通道"，是"只有 5 条通道且无存档族"。
3. **08 G3** "钩子接线 5/20"：生产派发点实测 3 处，数字应下调（对报告方向有利，属"说轻了"）。

### 2.4 引用瑕疵（不影响裁定，但汇总前应改掉）
- **05a G1** 引 `CQuestWindowsSaveHandler.cs:235-236` 作为"SELECT 失败回落 INSERT"的分支语义依据：**该文件名不存在**。`CQuestWindowsSaveHandler` 是类，定义在 `S21-DataServer/src/Handlers/CQuestWindowsHandler.cs:174`；`:235-236` 两行在该文件里正是注释"原版：SELECT 执行失败会落到 INSERT 分支…"⇒ **行号与内容对得上，只有文件名错**。
- **02 G1** 引 `WarehouseHandler.cs:42-50`（分流 sub==0x40）与 `:82-88`（自动建行）：真身分别在 `:45-49` 与 `:77-91`，窗口有 3-5 行漂移，所指内容无误。
- **03 G1** 引 `GameServerHost.cs:2177 HandleSkillAttackFamily`：方法声明在 `:2180`（2177 是其文档注释尾），`CombatPipeline.cs:232` 同理落在 ApplyDamage 的注释尾（方法在 `:233`）⇒ 均视为命中。
- **04a G7** 引 `主\S21-JoinServer\src\ServerRegistry.cs`：实际路径无 `主\` 前缀（`ServerRegistry.cs:8,35` 只有 `ServerCode`）⇒ 前缀是本报告的书写约定，不构成假证据。

## 三、三类高风险主张的复核结论

### 3.1 `SubHead => null` 通配吞写帧 —— 三条全部坐实
| head | 主侧 | 原版是否读/写双支 | 结论 |
|---|---|---|---|
| 0x05 仓库 | `WarehouseHandler.cs:22-23` 通配，`:46` 只切 0x40 | 是：`case 5` 按 `pkt[6]` 三分（0 读 / 48 写 6000B blob + pw / 64 罚金） | 吞写帧成立，且写请求还会收到 6040B 读回帧 |
| 0x0C 任务击杀 | `CQuestHandler.cs:13-14` 通配 | 是：`case 0xC` 按 `n48` 分 0 读 / 48 UPSERT | 吞写帧成立，写请求收到 88B 读回帧 |
| 0x90 战令 | `CBattlePassHandler.cs:19-20` 通配 | 是：headmap 0x90 calls = `sub_140011A40`(读) + `sub_140012300`(写 13 列 INSERT / 8 列 UPDATE) + 2 个 WingExchange 支 | 吞写帧成立 |
| （加测）0x7C 个人商店 / 0xEC 入场限次 | `CPersonalShopHandler.cs:14-15` / `CEventEntryLimitHandler.cs:12-13` 通配 | 是（`ds_all_functions.c:63632/63694`；`:43177`） | 同一模式，共 5 条 head；汇总时按"一个模式修 5 处"估工作量更准 |
| 反例（防过度套用） | `CGuildE0Handler.cs:48 SubHead => null` | 原版 `case 0xE0` **无 pkt[6] 分流**（该文件注释已一手登记），改由 `pkt[7]` 二级 op 分派并已实装 9 个 op | 通配 ≠ 缺陷；只有"原版按 sub 分岔且写支未被覆盖"才算。我逐条读了伪码而非按 pattern 下结论 |

### 3.2 "GS 侧生效面整块缺席" —— 四条全部经多同义词复核，均成立
- **04b 世界模拟**：`ClientListener.cs:99` 自述命中；`MonsterTick / SpawnMonster / AddMonster / gObjAddMonster` 在 .NET 侧零命中；原版侧 `shard_015` 的 20000 槽日志、`shard_002@0x14002e120`（RegenMapNumber/DieRegen/TopHitDamage）、`shard_006@0x14011e090`（MonsterAIAgro）逐一实测存在 ⇒ 成立。
- **06a 公会 GS 面**：`BuildDataServerFrame` 全仓 1 命中=定义（零调用）；入会路径 `GameServerHost.cs:2480-2482` 硬回 E2 04 ⇒ 成立。
- **07 GS 活动面**：`EventRewardProtocol.cs` 类注释 `:35-40` 自陈"本轮不在运行时发这两帧"；`GameServerHost.cs:2130-2162` 的 0x95/0x9D/0x4F/0x97 四个 case 体全部是 `_log.*` + return（无 SendFrame、无 DB 调用）；`EventItemBag` 全仓 0 命中 ⇒ 成立。
- **03 GS 只发少数 DG**：`BuildDevsFrame` 调用点仅 4 处（0x01/02/03/04）+ Lua 罚金 1 条；0x30/0x0D/0x08/0x33/0x75/0xF1/0xFD 在 GS 侧无任何构造器 ⇒ 成立（唯一需收窄的是"存在通用出口"，见 2.3）。
- **假阴性排查**：对每条我都用了 ≥3 个同义词（如 怪物世界 = Monster/Spawn/Regen/gObjAddMonster/NpcTalk；公会 = Guild/Union/Rival/GuildWar；发帧 = BuildDevsFrame/SendToDataServer/BuildDataServerFrame/GD），未发现"其实有内联实现"的反例。唯一"以为缺其实有"的是 04a G5（见 2.1）。

### 3.3 `FeatureCatalog.cs` 状态陈旧 —— 三份报告的例子全部属实，且比它们说的更严重
- `FeatureCatalog.cs:23` = `CGuildMatching → Handlers/CGuildMatchingHandler.cs, status=sql-ready`，**行号与文件名都对**，该文件不存在（已核实）。
- 我程序化比对了全部 66 条：`Handlers/*.cs` **不存在的有 25 条**（含 06a 举的 CGuildMatching、07 举的 CBattlePassUser/CGiftNewbies/CGoldenArcher/CEventTimmerV2/CEventMapPointIntegration/CCustomDungeonLeagueEvent/CGremoryCase，另加 `CWarehouse → Handlers/CWarehouseHandler.cs` 而实名为 `WarehouseHandler.cs`）。
- 状态分布：`implemented 6 / sql-ready 37 / planned 23`。08 G4 说的"23 个 planned"**数字准确**。
- 反向陈旧也成立：`CQuestWindows`(`:40`) 标 sql-ready，但 `CQuestWindowsHandler.cs` + `CQuestWindowsSaveHandler.cs` 已是有真实 UPSERT 的实装件 ⇒ 05a 主张的"该升 implemented"得到证实。`CWebBank`/`CGiftNewbies` 标 planned 而 handler 已存在 ⇒ 07 的主张得到证实。
- 结论：**该表 auto-generated（`:1` 注明 2026-09-04 程序化生成），不可作完成度真值**；三份报告的"不可用"判定一致且正确，汇总时一律回源码。

## 四、被忽略的兜底路径（影响补做优先级）

| 缺口 | 是否存在旁路 | 我核对到的旁路与后果 |
|---|---|---|
| 02 G1 仓库写盘 | **无** | 全仓 .cs 没有任何 `UPDATE warehouse SET Items/pw` 写句；连"自动建行"都只给主仓库（`WarehouseHandler.cs:78-90`），ExtWarehouse 连建行都没有 ⇒ 数据丢失级结论不变，P0 不动。 |
| 05a G1 QuestKillCount 写 | **无（但有上游阻塞）** | 没有第二条写路径；但 GS 侧根本没有击杀事件（04b #1），即使补了写支也没有生产者 ⇒ **补做顺序必须与 04b #1 同批，否则该项单列优先级应下调**。 |
| 07 #1 EventItemBag | **弱** | DS 侧无可替代的物品落地写路径（`CEventInventoryHandler.cs:48` 是 BattleCore 表复制、`CGremoryCaseAddItemHandler.cs:158` 只写宠物表）⇒ 发奖必须经 GS，P0 不变。 |
| 07 #2 BattlePass 写 | **无** | 无任何 `BattlePassInfo` 写句；GS 侧也无战令业务面 ⇒ 不变。 |
| 07 #3 EventEntryLimit | **半** | 读侧已回 5 列 ⇒ 已建模的 5 类活动闸门"能读不可写/不可清零"，退化为"永不递减"而非"完全不可用"；且 `DataServerHost.cs:671 ItemDropLimitLoopAsync` 已提供一个现成 10s tick 模板，清零环的边际成本远低于报告暗示 ⇒ **优先级可下调一档**。 |
| 06a #1 公会 GS 面 | **有数据面旁路** | DS 侧 `GuildRegistry.cs:98` 全表 `SELECT … G_Rival, G_Union FROM Guild` 已在内存里，且 op48/49/50/51/55/56/225/226 会真的建会/加员/记分/改公告并广播 31B 帧 ⇒ 公会**数据在库里是活的**，缺的只是 GS 对象投影。补做时可直接复用 Registry，工作量比"从零建公会对象"小。 |
| 03 G1/G2 战斗与存档 | **有窄通道** | `LuaCalcHostApi.SendToDataServer`（宿主注入于 `GameServerHost.cs:682`）是通用 GS→DS 出口；两个爆炸引擎（`LuaCalcHostApi.cs:1414/1430`）也已可由脚本驱动。⇒ 严格说不是"零通道"，但都不能替代存档链，P0 不变。 |
| 08 G1 反作弊 | **无** | 比报告更糟：整个 `AntiHackManager` 从未被实例化 ⇒ "解耦开关"只是第一刀，**必须再加"接线"这一刀**；同一段死代码同时是 04a G3（心跳速度检测）的落点 ⇒ 两条应合并。 |
| 04a G8 传送执行 | **数据面已就位** | `TeleportTables.LoadGates/LoadMoves` 在 `GameServerHost.cs:572-592` 已装载 `data/Move/Gate.xml`+`Move.txt`，`LuaCalcHostApi.cs:1574 FindRowByTargetMap` 已能用；缺的只是把执行器接上 ⇒ 成本低，可前移。 |
| 04b #1 世界模拟 | **无** | `Viewport.cs:272-284` 已登记 EntryMonster=2 类型常量、`MapGroundItems` 有地面物状态机，但没有任何实体来源 ⇒ 真·全量空白，且是 5 条其它缺口的共同上游。 |

## 五、复核方法与检索词（含残余假阴性风险）

**方法**：每条先 `Grep -n` 定位再 `sed -n 'a,bp'` 只读命中窗口（不通读）；原版真值一律读**伪码原文**（`ds_decomp.json#funcs[].pseudocode`、`ds_all_functions.c`、`ida_pseudo/GameServer_pseudo/shard_*.json` 的 `funcs[ea]`），不采信 `ds_headmap_full.json` 的 head 级聚合桶（它把读写 calls 混在一个 list 里，`sub` 字段多为 "-"，不足以证明分岔存在）；"零调用者"类主张全部用全仓 `--include=*.cs` 复算，并**排除 `.bak_整理前_20260911_182804/` 与 `S21/ServerSource/` 两棵重复副本树**（它们各有 122/若干份 handler 副本，`grep -rn` 会三倍计数并把退役件当成现役件；主侧真身一律取 `S21-{Data,Game,EXData,Join,Chat}Server/src`）。
排除副本后我另行确认了一个容易误判的点：主树 `S21-DataServer/src/Handlers/CCharacterSaveHandler.cs:117` 确有 `UPDATE AccountCharacter SET ExtWarehouse=?`，但它写的是**账号的扩展仓库数量位**（`b[7407]`），不是仓库内容 blob ⇒ 对 02 G1（`warehouse.Items` / `pw`）不构成旁路，我的"无兜底"结论不受影响。

**用过的同义词组**（每组 ≥3 词，防"搜索词不对的假阴性"）：
- 仓库写盘：`UPDATE warehouse` / `SET pw=` / `ExtWarehouse` / `0x1770` / `6000`；
- 怪物世界：`Monster` / `Spawn` / `AddMonster` / `gObjAddMonster` / `Regen` / `MonsterTick` / `StateProc` / `AIAgro`；
- 发帧/存档：`BuildDevsFrame` / `SendToDataServer` / `BuildDataServerFrame` / `GD*Send` / `head 0x30`；
- 公会：`Guild` / `Union` / `Rival` / `GuildWar` / `PeriodBuff` / `WZ_Guild*`；
- 发奖：`EventItemBag` / `EventBag` / `GetItem` / `ItemSerialCreateSend` / `Reward`；
- 视口：`Viewport` / `Flush` / `Serialize` / `SerializersSkipped` / `sub_1404B*`；
- 反作弊：`AntiHack` / `CheckJuper` / `CheckSpeedHack` / `dword_1444D43*`；
- Lua：`LuaHook.` / `Dispatch(` / `BridgeFunction_On*` / `lua_setglobal`。

**码值纪律执行**：本批 24 条里，我**没有发现**任何一条是靠"head/sub 码号不同、枚举值不同、字段偏移或寄存器名不同"就得出"缺失/有差"结论的；所有裁定都能落到"读/写哪张表哪些列、有无该分支、回不回帧"三件事上。唯一接近违规的是 04a G5 的"2/8"计数，我用原版伪码里的被调函数集合复核后确认计数本身正确（问题在影响句不在口径）。

**残余假阴性/待证风险（供下一轮补证，不建议现在推翻结论）**：
1. **04a G8 的影响定级**：主侧第 48 轮登记"目标槽 = CBossFightSystem +1352，部署态恒空 ⇒ 恒 result 3"。我在 `ida_pseudo/GameServer_pseudo` 全分片检索 `unk_144C4F6A8` **只找到 2 个引用者**（`0x14001d510` 查询、`0x14001d9a0` 执行），二者都只读不写 ⇒ 写入者不在已导出伪码里（可能在未导出的分片或以别名/指针运算写入）。因此"原版在不开事件的部署态是否也能成功传送"**我既未证实也未推翻**；若后续证实原版同样恒 3，本条影响应从"可用性级"降为"事件开启才成立"。
2. **原版校验侧行为**：08 G2 的"重放是否被原版拒绝"未取证（报告已自评待证），不得计入已证缺陷。
3. **聚合桶风险**：`ds_headmap_full.json` 的 `cls`/`calls` 只到 head 级；本轮我复核过的 5 个 head（0x05/0x0C/0x7C/0x90/0xEC）都靠 `sub_1400296E0` 伪码原文定性，未复核的 head 若被他人引用，需重复同样动作。⇒ **2026-10-25 升级：本条从"风险"变"已钉死"（订正单 3.17 / 29 册 P2-2）**——主分发器 `sub_1400296E0` 在 `ds_headmap_full.json` 的 296 项里**归属 0 次**（现跑 `python -c "import json,io;b=json.dumps(json.load(io.open('reverse-artifacts/analysis_outputs/ds_headmap_full.json',encoding='utf-8')));print(b.count('1400296E0')+b.count('1400296e0'))"` ⇒ 本轮实测 **0**），而它体内按 `ds_decomp.json` 的 `sql` 字段是 **170 条 SQL（去重 162）/ 69 个目标** ⇒ **「296 叶 / 288 覆盖」这个分母长期低估原版面**，本册所有以 296 为分母的覆盖判定都带此系统偏差。⚠ 订正单/29 册写的「6,075 行 / 169 条 / 78 目标」与 `DS-L1` 册的「71 目标」我均**复现不出来**（实测 6,076 / 170 / 69），引用前须重钉口径。
4. **仅经 Lua 可达的实现**：主侧大量能力以 Lua 全局函数形式存在（`LuaCalcHostApi.cs`），若某功能只在脚本里可达，静态 grep 容易误判"缺失"。本轮对 04b/06a/07/03 的四条"整块缺席"我都额外检查了 Lua 侧出口，未发现反例。

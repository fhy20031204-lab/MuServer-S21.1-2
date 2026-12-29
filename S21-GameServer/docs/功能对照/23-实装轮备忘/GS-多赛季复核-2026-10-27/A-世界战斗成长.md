# A·世界/战斗/成长 面复核（2026-10-27）

> 只读审计。主侧 = `S21-GameServer/src`（198 `.cs` / 81,751 行，工作树干净）。
> 原版 = `ida_pseudo/GameServer_pseudo/`（本轮亲取的锚点均在正文给出 shard）。
> 老季 = S12 / S13 / S16 运行时实现（每条≥2 季，给 `file:line`）。
> 纪律：码值/偏移/包长不作差异依据；「老季有」不算缺陷；判「已修」必须给生产调用链。

## 一、现值结论（≤10 行）

1. 九条既有条目：**仍开 7 · 改判 2 · 已修 0**。改判的两条是「承载点转移」而非「已做完」——G-04 穿戴门实际在 `ItemMoveExecutor`（`AntiHackManager` 那份成死码），G-21 的金币「硬编 100」已被 `100+MoneyAmountDropRate` 取代，但**效果倍率层 `sub_1402D49C0` 仍零等价**。
2. 世界/成长 13 行矩阵（A1~A8、D1~D8）**没有一行能升档**：A5（统一视口）与 A7（拾取）只到「有成功支但门全放行」，其余 11 行是「整环缺」。
3. 新增 4 条可判新缺口（A-N1~A-N4）+ 1 条降级待证（A-N5）。最重的不是掉落，是**玩家死亡链**：`ApplyMonsterAttack` 只写 4 个字段就收工，全仓**没有复活路径、没有 `OnUserDie` 派发、没有死亡惩罚、没有死亡视口帧**，而 `CanActInGame()` 不含死亡门 —— 死掉的玩家可以继续走路、继续拾取。
4. 第二个整环缺口：**技能/脚本伤害造成的击杀零结算**。`MonsterKilled` 事件全仓只有 `MonsterWorld.TryHit` 一个产生点，而 `TryHit` 只有普攻一个调用者；Lua 爆炸引擎走 `CombatPipeline.ApplyDamage → SubtractLife` 只写 `Life`，`MonsterWorld.NotifyDeath` 生产零调用者。
5. 有「门」但门里的三个输入**全部零写者**：`0x22` 的 `DieRegen(+562)`/`Interface(+1164)`/`DuelSpectator` 三道 S21 新增拒绝门，读的是 `ClientSession` 上三个从不上写的属性 ⇒ 生产恒 `Pass`。
6. 配置文件面：`GameServerInfo - Common.dat` 仓内只有 `.example`，且该 example **没有** `AddExperienceRate_AL*` / `AddMasterExperienceRate_AL*` / `MoneyAmountDropRate_AL*` 三组键 ⇒ 缺键默认 `0/0/50`，大师倍率恒 0；另整个 `Common.dat` 缺件时 `MasterSkillTree` 与 `PartyGeneralExperience1..5` 也因缺键取 `false/0`（按 example 部署则这两组有值）。
7. 组队经验「已结案」只在台架口径成立：生产缺 `Common.dat` 时 `PartyExperienceRates` 五项全 0，`TraditionalShare` 直接乘 0（见 A-N4）。这不推翻 G-01 的算式复刻，推翻的是「生产可拿到经验」。
8. 本轮**没有**新增「老季有、S21 无承载点」的样本 —— 检索到的两类候选都证据不足，全部降为待证（§五）。

## 二、既有条目回验

判定取值：仍开 / 已修（附生产调用链）/ 撤回（附反证）/ 改判（说明改法）。

| 编号 | 旧判定 | 现值判定 | 证据 file:line（主侧） | 原版伪码锚点 |
|---|---|---|---|---|
| **G-02** 普通随机掉落 | 仍开（P0） | **仍开（P0）** — 产出面仍只有三条：任务物品取号落地 `GameServerHost.ItemSerial.cs:57`、玩家主动丢包 `GameServerHost.cs:3769`、金币 `GameServerHost.MonsterRewards.cs:107`。死亡结算 `GameServerHost.MonsterRewards.cs:93-110` 的次序是「任务掉落短路 → 金币」，**没有普通候选池那一段**；全仓 `DropTable/Candidate/RollItem` 零命中。新增反证：玩家 `ItemDropRate@3136` 有绑定（`GameObjectProperties.cs:444`）**零读者** ⇒ 即便接了池也无倍率源 | `sub_14037A450`（shard_014，59,060 字符，槽级属性派生入口）· `sub_1403C1540`（shard_015，金币/掉落支） |
| **G-04** 瞬移/穿戴反作弊门 | 仍开（P1） | **改判（P1 仍开，但缺口换了位置）**：① 瞬移面**确认死码** —— `CheckJumper`（`AntiHackManager.cs:75`/`:127`）、`CheckMapMoveDistance`（`:93`）全仓零调用者，仅定义处命中；`AntihackMoveDistanceOnWalk/Tolerance`（`GameServerConfig.cs:109-110`）的唯一消费者就是这两个死函数（`AntiHackManager.cs:95`），走路实际用硬编 15（`MovementProtocol.cs:70/102`）。② **穿戴门不再是「零调用者」**：`sub_140390730` 全门序已内联在 `ItemMoveExecutor.cs:304-512`（`PassesTargetSlotGate`，常量在 `:293-301`）（职业号≥16、16 职业列、槽1掩码、双手/盾、地图黑名单、另一手同码），生产链 = `GameServerHost.cs:3909 → MoveInventoryToInventory`；`GameServerHost.cs:3940-3950` 再过装备槽重算。⇒ `AntiHackManager.CheckItemEquip`（`:106`）是**重复的第二份实现**，只判 `classId > 0x0D` | `sub_1402BCD80`（CheckJuper）· `sub_14041CED0`（Map Move Distance）· `sub_140390730`（Item Equiped） |
| **G-05** 每图技能 CD 阈值 | 仍开（P2） | **仍开（P2）** — 两处入口都把阈值写死 0：`AntiHackManager.cs:31-32`（公开重载）与 `:36-37`（会话重载）；生产调用 `GameServerHost.cs:2617-2621` 传 `tDelSeconds: 0`。`CheckAllowSendSkillAt` 的比较是同 0（`:61` `adjusted < mapMinimumDelaySeconds`），**无表可读**是该门唯一形态 | `sub_1402BBC70`（shard_012，`dword_1444D43C4[map]` 每图阈值） |
| **G-06** 0x19 主链 | 仍开（旧账 §四，未分档） | **仍开（P0）** — 三个注入点仍为 null 且宿主显式拒绝接线：`CombatPipeline.cs:44/63/70` 声明，`GameServerHost.cs:855-864` 三条理由；两处消费在 null 时恒拒（`CombatPipeline.cs:229-232`、`:993-997`）；过门后仍只打日志 `GameServerHost.cs:2665-2668`（"战斗分支仍未接线"）。无新增进展 | `sub_140483370`（0x19 本体出框点）· 爆炸族 |
| **G-07** 减伤/SD/元素/PvP | 仍开（旧账 §四，未分档） | **仍开（P1）** — 开关被宿主每轮钉回 false（`GameServerHost.cs:835`，`CombatPipeline.cs:122` 默认 false、`:139` 复位）；默认支直减 HP（`CombatPipeline.cs:778-788`）；四桩计数仍在（`:832-843`）；`FilterTailSkipped`（`:332`）仍只计数。数值口径一字未动 | 同旧账（S13 `Attack.cpp:56-120` ATTACK_CHECK 段） |
| **G-08** PvP/PK/决斗 | 仍开（旧账 §四，未分档） | **仍开（P1），缺口更硬**：① 伤害侧 `PvpStubbed` 只计数（`CombatPipeline.cs:843`）；② 队伍 PK 惩罚字典的唯一写入者 `SetPkPenalty`（`GameObjectPartyTable.cs:204`）**只被自检调用**（`SelfTest.cs:7016`），生产零写；③ `PKLevel@344` 只有存档装载（`GameServerHost.cs:4752`）与 GM 命令（`GmCommandHandlers.cs:993`）两个写点，**战斗路径零写**；④ 决斗门 `CheckDuelWith`（`GameObject.cs:397`）只被 Lua 宿主 `LuaCalcHostApi.cs:580` 调用，协议侧无入口 | `sub_14003E790`（CheckDuel）· `sub_14034FC50`（DuelSpectator） |
| **G-09** 怪物 AI 扩展 | 仍开（旧账 §四，未分档） | **仍开（P2）** — `MonsterSimulation.cs:92-157` 仍是「全量玩家扫一遍 → 选最近 → 8 邻域贪心单步 → 攻击间隔」；无技能释放、无击退/逃跑、无巡逻、无寻路、无召唤。行号从旧账 `:91-152` 漂到 `:92-157` | S16 `MonsterAI.cpp` / `MonsterMovement.cpp`（旧账锚点未变，本轮未重取） |
| **G-20** 400+ 大师经验恒零 | 仍开（P0） | **仍开（P0），层次比旧账细**（与主控 M-02 同结论，此处补两条新证据）：计算支**已建**（`RewardPlan.cs:34-41`：`master` 分支 + `effectiveLevel += MasterLevel` + 独立 `AddMasterExperienceRates`），但 ① 分配层 4 处 + 提交层 1 处共 **5 处** `Level >= 400 ? 0`（`RewardPlan.cs:87/108/147/160/193`）；② `RewardMasterLevelsEnabled` 属性默认 true（`GameServerConfig.cs:143`）而读 ini 缺键 false（`:459`）——**两处默认相反**；③ 全仓无 `MasterLevel` 递增点（只有 DS 解析 `CharacterAttributes.cs:171` 与 GM `/setmasterlvl`）；④ **新增**：`AddMasterExperienceRate_AL0..3` 在 `GameServerInfo - Common.dat.example` 中**整组缺失**，缺键默认 0（`GameServerConfig.cs:460-461`）⇒ 即使前三条修好，大师倍率仍为 0 | `unk_1444D4B6C` / `unk_1444D4B80`（另一套倍率数组）· `sub_14000FF70` |
| **G-21** 效果倍率层 | 仍开（P1） | **改判（P1 仍开，两半分开）**：① **金币硬编 100 已被替换** —— `MonsterRewards.cs:16-22` 现为四参 `GoldAmount(seed, amountRate, effectPercent, mapPercent)`，生产调用 `GameServerHost.MonsterRewards.cs:104-105` 传 `100L + MoneyAmountDropRate`，不再是常量 100 ⇒ 旧账那一句**撤回**。② **效果倍率层仍全缺**：`sub_1402D49C0` 等价物全仓零命中（`2D49C0`/`BonusValue`/`GetBonus` 只命中 `CharacterAttributes.cs:442/505/558` 三处注释），经验/金币/掉落三层各少这一环 | `sub_1402D49C0`（shard_013，**亲取全文**：30 行配置 × 行内 11 dword，按 `*row == a3` 选类型，`row[5..10]` 依次比 ItemIndex/ItemLevel/map/`obj+358`/minLv/maxLv，`row[player[2012]+1]` 取 AL0..AL3 列；case 0/1/2 = `a4 += row*a4/100`，case 3/4/5 = `a4 += (1000000-a4)*row/1000000`，case 6/7/8 = 平加） |
| **A1** 实体与槽生命周期 | 部分 | **仍开（部分）**：玩家/怪物/NPC 三型的槽池与复用已接（`GameObjectTable.cs:158/190/201`，20,000 非玩家槽 + 10s 复用延迟 `:40-41`）；但**实体类型只有 1/2/3**（`GameObject.cs:492-494`），而槽分区注释已给 Summon `20000..22999`（`GameObjectTable.cs:13`）⇒ 召唤物类型与创建路径整缺（详见 §五 A-N5 降级） | `gObjSummonKill` 注册（`0x140409170` 内 `aGobjsummonkill_0`） |
| **A2** 刷怪与再生 | 部分 | **仍开（部分），数字亲验不变**：`Data/Monster/MonsterSetBase/` 实测 **4 份**（000/001/002/004）；白名单 `GameServerConfig.cs:127` = `"0,1,2,4"`；目录模式只装白名单内文件（`MonsterSpawnDirectory.cs:37-55`）；普通再生排除表在 `MonsterWorld.cs:57-68`（地图 18-23/53/97/65-68/102-106/39/58、11-17∧cls131-134、一串类别）。EVENT 与其余图未动 | `0x1403EF9A0`（普通再生排除）· `0x1403DC0B0/DC3A0`（落点） |
| **A3** AI 与移动 | 部分 | **仍开** — 同 G-09。另补一条：目标获取是**全局玩家快照**（`GameServerHost.MonsterCombat.cs:51-64` 遍历全部会话）而非视口成员，与「怪物只打看到它的人」的原版口径不一致（可见性门只在结算时补，`GameServerHost.MonsterCombat.cs:166`） | S16 `MonsterAI.cpp:83/108/113/118` |
| **A4** 死亡与奖励 | 部分 | **仍开** — 单人基础经验/升级/金币/任务击杀在 `GameServerHost.RewardPlan.cs:48-207` + `GameServerHost.MonsterRewards.cs:11-112`；缺四条：组队经验生产不可达（A-N4）、大师经验恒零（G-20）、普通掉落（G-02）、**技能击杀零结算（A-N2）** | `0x140409170`（死亡分派）· `0x1403FA570/3FB380/3F95B0` |
| **A5** 怪物/NPC 视口 | 部分 | **仍开（部分）**：统一视口本体在（`Viewport.cs:801 BroadcastDestroy`、`:924 ViewportClose`，怪物死亡收尾 `GameServerHost.MonsterRewards.cs:47-51`）；但**全仓只有这一处调用**（除自检）⇒ 玩家死亡不进视口销毁/关闭，死亡玩家的观察者收不到任何移除或死亡帧（详见 A-N1④） | `sub_1404B8150`（销毁广播）· `sub_1404A9810`（双向关闭） |
| **A6** NPC 与菜单 | 部分 | **仍开** — 分流链（`GameServerHost.cs:1044-1158`）**没有任何 NPC 交互族**；`LuaHook.NpcTalk`（`LuaHook.cs:130`，表项 `:202`）全仓零派发（只有 `SelfTest.cs:5454` 断言它存在）；`QuestObjectiveHooks.NotifyNpcTalk`（`:647`）零调用者且本体是空桩。原版侧有 **7 个 npctalk 函数**（`shard_016`：`0x1403EBE70` 984 行 / `0x1403EDC30` / `0x1403ED690` / `0x1403EE300` / `0x1403EE6C0` / `0x1403EF090` / `0x1403EF2F0`），亲取 `0x1403ED690` 见界面字 `+1164` 置 `0x1C1` 后清 32 槽 —— 与我方「无 NPC 面」正相反 | `0x1403EBE70` / `0x1403ED690`（shard_016） |
| **A7** 地面物品 | 部分 | **仍开（部分）**：拾取成功链完整（`GameServerHost.cs:3515-3663`：三道门→CheckItemGive→Lua 钩子→金币袋→入包落槽→22B 回帧→12B 附加），丢弃 `:3677`，归属/时限/墓碑/`OwnerRefClearer` 在册；**但三道 S21 新增业务门的三个输入全零写者**（`ClientListener.cs:716 DieRegen` / `:724 InterfaceWord` / `:731 IsDuelSpectator`，全仓只有 `GameServerHost.cs:3529` 一个读点、零写点）⇒ 恒 `Pass`（A-N3）；普通产出链仍缺（G-02） | `sub_140395E60`（707 行，三道门 + `[ItemGet][Reject] dieregen=%d`） |
| **A8** 地图移动与占位 | 部分 | **仍开（部分）**：0x10/0xD7 两族的门序、落账、广播、弹回、bit2 预留都在（`GameServerHost.cs:1290-1374` / `:1400-1534`，占位 `DynamicMapOccupancy.TryCommitPathReservation`）；缺的仍是**怪物完整路径**：`MonsterSimulation.cs:120-154` 每拍只走一格并把 `TX/TY/OldX/OldY` 立即写成该格 ⇒ 终点预约是单步近似（旧账口径不变，行号已漂） | `0x14041C0E0` / `0x14041CED0` / `0x1403C3150` |
| **D1** 伤害/减伤/死亡 | 部分 | **仍开** — `CombatPipeline.ApplyDamage`（`:775-815`）默认直减；`SubtractLife`（`:849-865`）**只写 `Life`，不置 `Live/DieRegen/State`、不派发死亡、不入击杀账**；`MitigationEnabled` 恒 false ⇒ "统一死亡链"仍是零 | `sub_140409170`（`+562=1` / `p[135]=4` / `+142=Tick` 五连写，见 A-N1） |
| **D2** 技能攻击 0x19 | 部分 | **仍开** — 同 G-06；本行新增证据：技能路径**根本没有伤害落点**，所以 D1 的「ApplyDamage 只写 Life」问题在 0x19 上尚未暴露（0x19 连 ApplyDamage 都不到） | `sub_140483370` |
| **D3** 技能树（含 G-26） | 部分 | **仍开** — G-26 两套数组割裂**原样成立**：阶段计数读 `GameObject.EnhanceSlots`（`GameServerHost.cs:2041`），加点写 `session.PassiveSkillSlots`（`:2057`，数组在 `ClientListener.cs:772`）；`EnhancePassivePoints`（`ClientListener.cs:765`）唯一写点是 `GameServerHost.cs:2188`（从自身扣减而来），**无装载/产出点** ⇒ 初值 0 ⇒ 任何加点都在点数门被拒。`EnhanceSkillTreePoint@4372`（`GameObjectProperties.cs:635`）仍全树零读零写 | `0x14028E230 → 0x14045D970`（先点数后写槽） |
| **D4** 击杀任务与任务物品 | 部分 | **仍开** — 单人/队伍击杀进度已接（`GameServerHost.MonsterRewards.cs:60-84`，近距<10 + 队伍号核对）；任务物品取号→落地→超时清引用在册（`GameServerHost.ItemSerial.cs:9-80`）；**GS→DS 击杀写侧仍 0 发送点**（`QuestObjectiveHooks.cs:32` 只有注释） | `sub_1404230C0`（DGQuestKillCountRecv） |
| **D5** 任务面板 0xF6 | 部分 | **仍开** — `BuildQuestNotifyFrame` 已从占位变实参构造（`QuestProtocol.cs:625-641`，仍有 `[7]` 脏栈字节发 0 的登记），但 **`0xF6` 整头在分流链里不存在**（`GameServerHost.cs` 全文件 `0xF6` 零命中）；`QuestWindowsManager`（`QuestWindowsManager.cs:8`）全仓零实例化，`Load()` 只 `File.Exists` 打日志 | S21 `GDReqQuesWindowsInfoSend` 族（`QuestWindowsManager.cs:5` 注释自称 21 hits，本轮未亲取） |
| **D6** 属性/装备/耐久 | 部分 | **仍开（部分）**：装备聚合 + 重算已接（`CharacterRecalc.cs:199-207`；0x24 装备槽后 `GameServerHost.cs:3940-3950` 发 52B `C1 34 55 57`）；**耐久只有上限/分段/派生，没有递减**：`ItemDurability.cs` 全部 `public static` 接口（`:80/179/183/206/240/...`）无一个是减法，`Durability` 写点只有落槽派生（`InventoryLedger.cs:96`、`ItemSerialProtocol.cs:76`）⇒ 打怪不掉耐久（递减属待证，见 §五） | `sub_14037A450`（`+220` 六档分段，已实装）；递减写点未取 |
| **D7** PvP/PK/决斗 | 部分 | **仍开** — 同 G-08；本行补一条：`0xD3` 仍落 `default` 静默（`GameServerHost.cs:2475` 自陈），无决斗状态机、无伤害归属、无红名推进 | `sub_14003E790` · `sub_14034FC50` |
| **D8** 行为校验 | 部分 | **仍开** — 三条并列：① 每图 CD 阈值恒 0（G-05）；② 瞬移门零调用者、走路用硬编 15（G-04）；③ `AntihackMoveDistanceOnWalk*` 两个配置键的唯一消费者是死函数（`AntiHackManager.cs:95`）⇒ **配置写了也不生效**。第十批的 R-01/R-02（终点广播、空路径清态）仍成立（`GameServerHost.cs:1506-1533`） | `sub_1402BBC70` / `sub_1402BCD80` / `sub_14041CED0` |

> 行号说明：`GameServerHost.cs` 在 10-25 之后有增删，旧账 A3 `:91-152`、D3 `:2020/2036`、G-05 `:2610`、G-20 `:87/193` 等行号均已漂移，本表全部为重读后的当前行号。

## 三、老季交叉新增缺口

编号用 `A-N*`，与 G-xx 不冲突。

### 3.1 三条件齐备（主侧 file:line + S21 伪码承载点 + ≥2 季运行时实现）

| 新编号 | 缺口 | 主侧现状 file:line | 老季证据（≥2 季 file:line） | S21 伪码承载点 | 级 |
|---|---|---|---|---|---|
| **A-N1** | **玩家死亡链整环缺**：① 死亡只写 4 个字段就返回；② `OnUserDie` Lua 钩子注册了但**永不派发**；③ 无复活路径（客户端怎么等都不会活）；④ 死亡不进视口销毁/关闭 ⇒ 他人视口里尸体不消失；⑤ `CanActInGame()` 不含死亡门 ⇒ 死者可继续走路/拾取（拾取门的三字段还是零写者，见 A-N3）；⑥ 无死亡经验/金币惩罚、无击杀归属 | ①`GameServerHost.MonsterCombat.cs:176-182`（`Live=0`/`State=4`/`+562=1`/BuildDeath）；②`LuaHook.cs:111/196` 声明 + 全仓派发点仅 `GameServerHost.MonsterRewards.cs:53`（那是 `MonsterDie`，不是 `UserDie`）；③`grep Respawn` 只命中 `MonsterWorld.cs:17/18`（怪物再生）与 `MonsterSpawnData.cs:11`；④`Viewport.cs:801/924` 的唯一生产调用是 `GameServerHost.MonsterRewards.cs:49-50`；⑤`ClientListener.cs:799-803`（五重门无死亡项）；⑥死亡广播走的是**怪物 B 数组** `GameServerHost.MonsterCombat.cs:181` | S13 `ObjectManager.cpp:5998-6005`（`Live=0` / `State=OBJECT_DYING` / `RegenTime` / `DieRegen=1` / `PathCount=0` / `GCUserDieSend`）+ `:6040-6048` 击杀者经验分发；S16 `Unit.cpp:5007-5037`（`SetLive(false)`/`SetDeadStatus(DEAD_STANDBY)`/`SetState(OBJECT_STATE_DEAD)`/`SetRespawnTick`/`PowerSet(LIFE,0)`/`CancelAllActivities`/`MONSTER_AI(pMonster)->OnDie()` @`:5035`）+ `PlayerCharacter.cpp:12198-12300`（`Player::OnDie` 按 PK 等级分档扣经验/金币） | `sub_140409170`（shard_016，1451 行）：用户死亡支 `sub_1404ABC90`（`[dsf][dsfuserdie]`）→ `BridgeFunction_OnUserDie`（`:1096` 亲取）→ `+130=0` / `p[135]=4` / `p[142]=GetTickCount` / `+562=1` / `p[99]=0` / `sub_14041F970` / `sub_140376580`；`+562=1` 亦见 `:1000` 亲取 | **P0** |
| **A-N2** | **技能/脚本伤害击杀零结算**：`MonsterKilled`（经验/金币/任务/视口收尾的唯一入口）全仓只有一个产生点，且只挂在普攻 `TryHit` 上；Lua 爆炸引擎打死的怪只把 `Life` 写成 0，`Tick` 看到 `Life<=0` 只调 `MarkDead`（不产生事件、不结算、不广播死亡）⇒ 客户端看到血空但不死、无经验、无掉落、无任务进度 | 产生点 `MonsterSimulation.cs:83`（唯一 `new MonsterKilled`）；`TryHit` 唯一调用者 `GameServerHost.MonsterCombat.cs:119`（0xDF 普攻）；Lua 支 `CombatPipeline.cs:918/965/968 → ApplyDamage:775 → SubtractLife:849-865`；轮询兜底 `MonsterWorld.cs:89-93`（只 `MarkDead`，无 `_events.Enqueue`）；`MonsterWorld.NotifyDeath`（`:106`）**生产零调用者** | S13 `ObjectManager.cpp:5998-6005`（死亡五连写）→ `:6040-6048`（`CharacterCalcExperienceSplit` @`:6043` / `CharacterCalcExperienceParty` @`:6047`，定义在 `:1314/1466`）；S16 `Unit.cpp:5007-5035`（`Unit::Die` → `MONSTER_AI(pMonster)->OnDie()`）→ `PlayerCharacter.cpp:7748`（`Player::MonsterDiePlus` 击杀发放） | `sub_140409170` 的 `BridgeFunction_OnMonsterDie`（`:521` 亲取）+ `sub_1403C1540`（shard_015，35,928 字符，死亡→金币/掉落支） | **P1** |

### 3.2 主侧自证型（类别 = 「门恒放行」「交付配置恒 0」，不套「≥2 季」判据）

> 这两条不依赖老季交叉：缺陷本体在**我方代码/交付件内部**即可证伪（门读的字段无写者；示例配置缺键 + 缺键默认 0）。
> 老季列只作参照，不作判据。

| 新编号 | 缺口 | 主侧现状 file:line | 老季/原生参照 | 级 |
|---|---|---|---|---|
| **A-N3** | **0x22 三道 S21 新增业务门恒放行**：`ItemGetGuards.Evaluate(dieRegen, interfaceWord, isDuelSpectator)`（`ItemGetGuards.cs:46-68`）三个入参全来自 `ClientSession` 属性，而这三个属性**全仓零写点**：`DieRegen`（`ClientListener.cs:716`）、`InterfaceWord`（`:724`）、`IsDuelSpectator`（`:731`）—— 唯一读点 `GameServerHost.cs:3529`。⇒ `DieRegen=0/Interface=0/spectator=false` 恒 `Pass`。同一批字段的「建模缺口」在 G-22 已记为 `+1164` 未建模，但**这条后果（0x22 拒绝链整段失效）旧账没记**。注：死亡时宿主写的是 `GameObjectStorage +562`（`GameServerHost.MonsterCombat.cs:180`），与 `session.DieRegen` 是**两个存储**，永不同步 | 原版 `sub_140395E60`（`[ItemGet][Reject] … dieregen=%d`）· S20 无此链（`ItemGetGuards.cs:4-8` 自述），故不作老季交叉 | **P1** |
| **A-N4** | **交付配置使两条倍率链恒 0**：① 仓内只有 `GameServerInfo - Common.dat.example`，**没有** `Common.dat`；`Program.cs:207-209` 找的是后者 ⇒ 缺件时 `IniDocument.Load` 返回空（`IniDocument.cs:7-13`）⇒ 全部键取代码缺省。② 即使按 example 部署：example 里**没有** `AddExperienceRate_AL0..3` / `AddMasterExperienceRate_AL0..3` / `MoneyAmountDropRate_AL0..3` 三组键 ⇒ `AddMasterExperienceRates` 全 0（`GameServerConfig.cs:460-461`，缺省 0）⇒ G-20 修好也发 0 经验。③ 整个 `Common.dat` 缺件时，`PartyGeneralExperience1..5` / `PartySpecialExperience1..5` 缺省 0（`GameServerConfig.cs:453-456`）⇒ `TraditionalShare` 乘 0（`PartyExperience.cs:58-59`）⇒ **组队经验恒 0**；`PartyRenewelExpBonus` 缺省 false（`:457`）与原生原包值 1 相反 | 原生 loader `0x14044FB10` 的键表与缺省值见 `S21-GameServer/docs/2026-10-25-S21组队经验与金币种子原生取证.md` §「Common.dat 配置装载与默认值」（`PartyGeneralExperience1..5` 缺省 0 / 原包 100,202,303,404,505；`PartyRenewelExpBonus` 缺省 0 / 原包 1）；`AddMasterExperienceRate_AL*` 三个键名本轮**未在原生 loader 键表中找到对应** ⇒ 键名本身待证（见 §五） | **P1** |

## 四、老季有但 S21 原版无承载点（不算缺陷，仅登记）

**本轮不填表**：逐项检索后没有取得可判「S21 无承载点」的样本，故不把候选写成结论。两条最接近的候选都缺「无」这一半的证据，已移入 §五（第 2、3 条）：

- 候选一：S13 `gObjUserDie` 的**逐活动分派表**（`User.cpp:2409-2462`，CA/DS/BC/CC/IT/DG/IG/Duel/Gens 九个 `UserDieProc`）—— 我方无任何活动死亡分派，但 S21 原版**有**活动控制器（`0x1403A6420` kanturu / `0x1404323C0` raklion 等），不能断言无承载点。
- 候选二：S12 的活动物品耐久扣减（`Event.cpp:1287`、`DarkSpirit.cpp:1198`、`ImperialGuardian.cpp:939` 等）—— 我方耐久无递减，但 S21 递减写点未取到（见待证 3）。

## 五、待证（不要写成结论）

| # | 事项 | 现有线索 | 差什么才能定 |
|---|---|---|---|
| 1 | **A-N5（原拟新缺口，因第三条判据不足降级）召唤物实体**（`ObjectTypeSummon` / 创建路径 / 召唤物击杀归属）是否属 S21 必修 | 我方：`GameObject.cs:492-494` 只有 1/2/3；`GameObjectTable.cs:13` 已划 `20000..22999` 给 Summon；`SummonIndex` 只在刷怪时写 -1（`MonsterWorld.cs:164`）。原版：`sub_140409170` 内注册 `gObjSummonKill`（`:1129` 亲取）、死亡支对 `SummonIndex` 有专门分支。老季：S13 `Ferea.cpp:870 SummonMonster` / `EventInventory.cpp:498 CreateSummonScrollMonster`；S16 `PlayerCharacter.cpp:7991 SetSummoner` | 缺 S21 侧「召唤物创建入口」的伪码锚点（暗黑之魂/黑王马/召唤卷轴任取一支），以及它是否走同一 20,000 槽池 |
| 2 | **S21 是否有独立的「玩家死亡惩罚」函数** | 已亲取 `sub_140409170` 的用户死亡支**未见**按 PK 等级分档扣经验/金币；但该函数 1451 行我只抽读了 `:930-1120` 窗口 | 需通读 `sub_140409170` 全 1451 行或找独立 ondie 函数，才能判「S21 无惩罚」还是「罚在别处」 |
| 3 | **装备耐久递减写点** | 我方：`ItemDurability.cs` 无减法 API，`Durability` 只有派生写（`InventoryLedger.cs:96`）。老季：S13 `Attack.cpp:2194-2222`（按 `DurabilityValue` 分档扣，运行时实现） | 缺 S21 侧耐久写点（`sub_14037A450` 只做派生；递减疑在 129KB 攻击内核，未取证） |
| 4 | **`AddExperienceRate_AL*` / `AddMasterExperienceRate_AL*` / `MoneyAmountDropRate_AL*` 三组键名是否原生键** | 我方 `GameServerConfig.cs:449-461` 读这三组；原生 loader（`0x14044FB10`）取证键表里**没有**它们，只有 `PartyGeneralExperience*` 等 | 需在 S21 原包 `GameServerInfo - Common.dat` 里按名检索，或取 `0xD0` 以外 AL 倍率的 loader 调用点 |
| 5 | **`PartyMaxLevelDiference`（原生 loader `a1+63140`，缺省 0 / 原包 1500）在我方的缺失是否构成缺陷** | 我方 `grep PartyMaxLevel/LevelDiference` 零命中 ⇒ 队伍等级差门不存在；但取证档自列「准确读点未证」 | 需确认它约束的是「入队资格」还是「分经验资格」；若为后者则是 G-01 面上的真缺口 |
| 6 | **`0xF6` 任务面板的原版子码布局** | 我方 `QuestProtocol.cs:625` 只做了 `0xA3` 通知帧；`0xF6` 整头零分流；`QuestWindowsManager` 零实例化 | 需取原版分发器 `case 246LL` 的子码表（旧账只有「26B `F6/1C`」一句，无地址） |

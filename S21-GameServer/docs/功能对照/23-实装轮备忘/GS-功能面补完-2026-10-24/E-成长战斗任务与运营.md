# E · 成长 / 战斗 / 任务 / GM / 运营商业化 · GS 功能面补完

> 口径：`00-任务说明.md`（2026-10-24）。只读研究，未改任何 `.cs/.py/.md`。
> 主侧唯一语料 = `S21-GameServer/src`（103 个 `.cs` / 62,588 行）与 `S21-DataServer/src`；不引用 `S21/ServerSource`。
> 真值 = `ida_pseudo/GameServer_pseudo/shard_*.json` + `_伪码索引/parts/gs_map_*.jsonl`（只取地址/行数定位）。
> 旧账只作起点：`03`、`05a`、`07`、`12`、`15d`、`15f`、`00-总览`；凡与本轮源码冲突处标 **已过期/已修正**。

---

## 一、一句话结论

**10-23/10-24 两轮之后，本面不再是「没有」，而是「有但没接」：表、帧、门、存档骨架基本都在，断的是消费者与宿主。**

- 真正 `已真通` 的只有 4 项：数据面装载、五维加点/洗点、老任务链 0xA0/0xA2（限已实现的奖励型）、0x30 角色存档主链（含 50B 任务位图）。
- `已实装未接线` 5 项：任务目标钩子、GM 14 命令、Lua 战斗钩子、EventLoop、GM 登记表本身。
- `半成品` 17 项：战斗伤害骨架、0x19 门链、0x1B 取消、其余 5 个技能码、0x7E 被动、MoveSpeed/DelayLevel、属性消费/重算/52B 叶子、0xA3、Gremory/EventReward、Muun、PvP 决斗、反作弊等。
- `整缺` 21 项：死亡结算与伤害回帧、0x7E 01 主树、大师树 0x0D、任务进度落库、0x0C 读回 5 组、任务奖励余支、0xF6 新任务面板族、QuestWindows/日常、GM 60 命令与聊天入口、Ruud/CashShop/BattlePass、Artifact、Helper、EventEntryLimit、DropLimit 消费、EventItemBag、PK 状态机。

**本册唯一 P0**：`0x19 → 伤害 → SD → 死亡 → 回帧` 全链。0x19 现在过门后仍零副作用，目标 HP 不会掉，死亡/经验/掉落/任务/PK 全部无生产者。其余均为 P1/P2 的「接消费者」或「补业务支」。

---

## 二、覆盖表（47 行；状态四档 + 优先级）

> 状态口径严格按 `00-任务说明.md`：`已真通` = 生产分派链上业务走通；`已实装未接线` = 代码/协议/业务体已写但生产零调用者；`半成品` = 有帧层或部分分支、关键支缺失；`整缺` = 主侧无族命中或落穿透丢弃。

### 2.1 战斗结算与技能攻击

| # | 子域/项 | 原版证据（addr / shard / 行数） | 主侧状态（file:line） | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 1 | 伤害结算主链（防御/职业/%减/暴击/元素/PvP/反射） | `0x1402BD460` 3,109 行 shard_012；`0x1402C7890` 703、`0x1402C8E90` 222、`0x140465C00` 1,997 shard_017 | `CombatPipeline.cs:775-865`；`MitigationEnabled=false` `GameServerHost.cs:788` | `半成品`：默认直减 HP；`MitigateDamage` 只有防御直减 + 暴击/元素/PvP 三个计数桩；无武器/翅膀/宠物基伤、无攻击方公式；0x19 不调用 | P0 |
| 2 | 命中/闪避/格挡/吸收 | `0x1402C44D0` 166、`0x140061F80` 34、`0x14045FE80` 322、`0x14046DDA0` 105、`0x14047D860` 272 | `CombatPipeline.cs:221-258`（HitJudge 只判距离） | `整缺`：无攻/防成功率、无 Miss/Block/Parry/Absorb 分支 | P1 |
| 3 | SD 护盾吸收 | `MaxShield/AbsorbSD/ShieldDamageReduction` 串族；S9.5 `ObjAttack.cpp:5102` | `CombatPipeline.cs:797-809`；字段 `CharacterAttributes.cs:114-115` | `半成品`：分支存在但只在 `MitigationEnabled=true` 时走，且不回落 MaxShield；默认关闭 | P1 |
| 4 | 死亡结算（惩罚/掉落/复活/击杀归属） | `0x140414D50` 112（CharacterDeathPenalty）；`0x14007F5B0/0x14007F640` 各 24 | `CombatPipeline.cs:849-865`（只 `Deaths++`） | `整缺`：无死亡惩罚、无掉落、无复活、无击杀归属、无经验损失/恢复、无 `UserDie` 触发 | P0 |
| 5 | 伤害/被击/死亡回帧 | `sub_140484800`（GCSkillAttack 9B）；S13 `ObjectManager.cpp:6005 GCUserDieSend` | `SkillSendProtocol.cs:36` 只有 `C3 09 19` 动画帧 | `整缺`：单体 damage/beattack/death 帧无构造器；爆炸链也只发动画帧 | P1 |
| 6 | 0x19 技能攻击入口/门链 | `0x140483370` 186 shard_017；`0x140464860` 52；CheckSkill* 13 件 shard_002/017 | `GameServerHost.cs:2374-2484`；`CombatPipeline.cs:647-732` | `半成品`：帧解析/目标域门/归一化在；`SkillRecordField=null ⇒ SkillRecordValid=false ⇒ Mana 门必拒`；裁决不强制、无伤害 | P1 |
| 7 | 0x1B 技能取消 | `0x1B` 解析 + `sub_140353530` 37 | `GameServerHost.cs:2309-2325`；`SkillAttackProtocol.cs:215-224` | `半成品`：只解析技能号/时长，`+288` 记录未落库 ⇒ 不摘 effect | P2 |
| 8 | 0x1E/0x4A/0x59/0xD3/0xB0 | `0x140482D60` 267（0xD3 簇首）；`0x140484800` | `GameServerHost.cs:2327-2343`；`SkillAttackProtocol.cs:233` | `半成品`：均只有日志/帧层；0x59 构造器 `C1 06 14 01` 只构造不发；0xD3 被击 12,095B 未逐段读 | P2 |
| 9 | 两爆炸引擎 | `0x14003E3A0` 61；`0x140479820` 144 | `CombatPipeline.cs:883-977`；`LuaCalcHostApi.cs:1401-1430` | `半成品`：两引擎已复刻，但只经 Lua 可达；`SkillRadio` 留 null ⇒ `HitJudge` 恒拒；无生产 CG 路径 | P2 |
| 10 | 连击 Combo | `ComboTime/AddComboDamagePercent/ComboDamageConstA/B` 串族（15d E5/E15） | `GameObjectProperties.cs:389` 只有属性位 | `整缺`：窗口/段序/倍率/反作弊容差全无 | P2 |
| 11 | 战斗反作弊 | `0x1402BBC70` 401、`0x1402BCD80` 182、`0x14041CED0` 304、`0x140390730` 193 | `AntiHackManager.cs:18/26/54/72/85`；`GameServerHost.cs:248/2431` | `半成品`：已实例化且只接技能 CD；`tDelSeconds=0` 恒放行；CD 表键是**技能号全局**而非角色；瞬移/穿戴方法零调用 | P2 |
| 12 | PvP 决斗 | `0x14003E790` 19；`0x14034FC50` 67 | `GameObject.cs:397-412`；`LuaCalcHostApi.cs:580`；`ItemGetGuards.cs:46-64` | `半成品`：互指判定 + 观战禁拾取是真的；无请求/开始/结束帧、无 DuelUser 写入者、无对局状态机 | P2 |
| 13 | PK 状态机 | `0x14007F6D0` 24（PKLevelSend）；`0x140414D50` 112；`0x140300120` 1,647（PlayerKillPoint 注册区） | `CombatPipeline.cs:331-332`（FilterTailSkipped）；`Viewport.cs:198/1037`（只透传 +344） | `整缺`：无 PKCount/Level/Time 升降、无自卫窗、无红名/掉落惩罚、无 0xFD/30/31 发送；TargetFilter 尾段跳过 | P2 |

**7 码逐码判定**：`0x19` 帧解析+12 门在、伤害/命中/死亡零；CD 由 `AntiHackManager.CheckAllowSendSkill`（`tDel=0` 恒放行）+ `CombatPipeline.CheckSkillDelay`（`record+280` 不可得 ⇒ 门恒拒）两处夹着，**没有真正生效的 CD**。`0x1B` 只解析技能号/时长，`+288` 记录未落库 ⇒ 不摘 effect。`0x1E` 持续技能走 `default` 只打日志，无 tick。`0x4A` 狂战士只有帧长日志。`0x59` 只有 `C1 06 14 01` 构造器、不发。`0xD3` 被击只过门即静默，12,095B 簇体未逐段读。`0xB0` 未定名，只记防复制调用的日志。

### 2.2 属性成长与技能树

| # | 子域/项 | 原版证据 | 主侧状态 | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 14 | 技能/公式/强化树/属性数据面装载 | 加载器 `sub_140460550/1403B2C50/140288990/140289840`；`sub_1404018B0` 2,221 | `SkillTableXmlLoader.cs:82+`；`FormulaTable/FormulaEvaluator`；`CharacterAttributes.cs:63-176`；接线 `GameServerHost.cs:411-562` | `已真通`：表/公式/三段模型/选角 9152B 装载均在；但部分表只有装载无消费者 | P1 |
| 15 | 0x7E 05 被动树加点 | `0x14028E230` 305 shard_012 | `GameServerHost.cs:1829-2005`；`ClientListener.cs:646` | `半成品`：门序/计数环/阶段/消耗/18B 回帧在；`EnhancePassivePoints` **无生产者/无载入**（默认 0），`EnhanceSlots` 不落库，`sub_140352EE0` 效果只计数 | P1 |
| 16 | 0x7E 07 属性确认 | `0x14028E880` 120 | `GameServerHost.cs:2030-2095` | `半成品`：只校验客户端 5×u16 与值块和；buff 施加未建模；任何路径不回帧 | P2 |
| 17 | 0x7E 01 强化主树 | `0x14028DD50` 257 | `GameServerHost.cs:1803-1807` 明示不回帧 | `整缺`：第二棵点数树加点未实装 | P2 |
| 18 | 大师树 120 槽 + GS→DS 0x0D | `0x1403B4E40/1403B39C0/1403B4F90`；DS `0x0D/00·0x30` | `GameObject.cs:185` `SetMasterSkillSlot` 仅自检；`CharacterRecalc.cs:280-373` 对空槽跑；无 0x0D 发送 | `整缺`（GS 主动链）：槽表无写者、MSV/pass#7 恒 0；DS 侧已就绪 | P1 |
| 19 | MoveSpeed(+978)/DelayLevel(+604) | 伪码 `v3=*(WORD*)(obj+978)` / `v2=*(BYTE*)(obj+604)` | `MovementProtocol.cs:324-349`；`GameServerHost.cs:4740-4742` | `半成品`：**消费者已接**（旧 00/04a「不读」已过期），但全仓无写者 ⇒ 恒回落 250ms；行为仍等同未接 | P2 |
| 20 | 693 条属性 binding 的战斗/成长消费 | 693 条；旧 11 册 527 无读者 | 本轮只复核核心 104 条：`MaxLife/BP/Shield/Defense/Energy/MP/BPConsumption/MoveSpeed/DelayLevel/MasterPoint` 等 11 条有读者，其余 93 条无生产读者 | `半成品`：数据在、消费不在；`Defense` 唯一战斗读者还要 `MitigationEnabled=true` 才走 | P1 |
| 21 | 属性重算 15 pass | `0x1404018B0` 2,221；`0x140458260` 359 | `CharacterRecalc.cs:29-38` 自登记：`Add[]` 生产零读者、515 条写后即弃、pass#4/5/6/9/11/13/14/15 未做 | `半成品`：迭代骨架 + 五维子集在；装备合计不进 `Derived[]/伤害输入` | P1 |
| 22 | 52B 重算通知叶子 | `sub_1404018B0` 尾部 `C1 34 55 57` | `CharacterRecalc.cs:390-431`；发送点 `GameServerHost.cs:3896/3966`；修理/GM 只重算不发帧 | `半成品`：只接加点/洗点 2 个叶子；穿卸/耐久/技能树/Artifact/修理/GM 未发 | P1 |
| 23 | 五维加点 + 洗点 | `0x14041E6C0` 106；`0x1403FCC60` 69；`0x140324AC0` 1,058 | `AddPointProtocol.cs:30-271`；`CharacterAttributes.cs:241-297`；`CommandResetProtocol.cs:64+` | `已真通`：门/上限/52B/洗点档位均生产可达 | P1 |

### 2.3 任务系统

| # | 子域/项 | 原版证据 | 主侧状态 | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 24 | 0xA0/0xA2 老任务链 | `0x1404227B0` 37；`0x140422860` 138；`0x140429B90` 65；`0x14042B990` 513 | `QuestProtocol.cs`；`GameServerHost.cs:1429-1588` | `已真通`（限已实现奖励型）：0xA0 54B 位图、0xA2 四门+需求+扣钱/清进度+奖励 1/2/8/16/32/64+6B 回帧；Type1 扣物品、Type4/5/128 未做 | P1 |
| 25 | 任务目标推进钩子 | `0x14042A520` 125；`0x140429F50` 134；`0x140409170` 1,451（OnMonsterDie 后调用） | `QuestObjectiveHooks.cs:273/364/500` | `已实装未接线`：`grep QuestObjectiveHooks` 仅自身；对象模型无怪物/死亡事件，0x19 目标只解析用户，`ApplyDamage` 只在 Lua 爆炸链内 | P1 |
| 26 | 任务进度持久化（GS→DS 0x0C） | `0x1404230C0` 77（DGQuestKillCountRecv）；`0x140431130` 65（26B 帧）；DS `0x0C/00·0x0C/30` | DS `CQuestHandler.cs:63-78` 只读 2/5 组；`CQuestKillCountSaveHandler.cs:99-132` 写 5/5；GS 全仓无 `0x0C` 发送；`QuestProgressTable` 不在 0x30 存档 | `整缺`（GS 侧）：击杀计数既不落库也不回读；DS 读侧只回 2 组 | P1 |
| 27 | 任务奖励余支 | `0x14042B990` 513；`0x140429DE0` 69 | `QuestProtocol.cs:522-558`（Type1 扣物品未做）；`:683-745`（Type4/5/128 跳过） | `整缺`（分支级）：随机族/物品支/`obj+5504/5505` 未建模 | P2 |
| 28 | 0xA3 任务通知帧 | `0x140422FF0` 47；`0x14048E280` 56 | `QuestProtocol.cs:624-641` | `半成品`：代码已填 12B 字段（旧 05a「全零占位」已部分过期）；`[7]` 原版栈洞补 0、与 6B 回帧先后未对拍 | P3 |
| 29 | QuestWindows / 日常 | DS `0xFD/59·0xFD/60`；GS 模块 `0x14042C7F0` 2,209 行 | `QuestWindowsManager.cs:8-19` 只打日志（全仓无 `new QuestWindowsManager`）；`GameServerConfig.cs:56` 路径指向不存在的 XML；DS `QuestWindowsRepository.UpdateDailyReset` 无调用者 | `整缺`：面板协议/窗口解锁/日限/每日清零全无 | P2 |
| 30 | 0xF6 新任务面板族（QuestGuide/MUQuest/QuestExp/击杀计数） | `0x1404162C0 case 246`：`0x1C→0x140430F30` 16；`0x51..55→0x140424310/24770/24840/24930/24A60` 167/44/38/60/89；`0x71..74→0x1402B0100/0350/0740/0930` 98/179/94/401；`0x76/0x77/0x7A/0x7D` 另有四支（未读全文） | `GameServerHost.cs:1105` 直接穿透；全仓无 0xF6 类 | `整缺`：新面板族 GS 面 0；DS 0x10/80/81、0x10/40/41 只搬字节 | P2 |
| 31 | 0x30 角色存档主链（含任务位图） | DS `sub_1400239D0`；`CCharacterSaveHandler.cs:75/108` | `GameServerHost.cs:362/764`；`GameServerHost.CharacterSave.cs:93-116`；`CharacterSaveProtocol.cs:94-128/139` | `已真通`（无 ACK）：断线/周期发 9090B 0x30；含 LevelUpPoints/Exp/背包/50B Quest/EffectList；DS 不回包 ⇒ “已提交≠已落库” | P0/P1 |

### 2.4 GM 命令

| # | 子域/项 | 原版证据 | 主侧状态 | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 32 | GM 74 tag 登记 | `sub_140319C30` 782（74 case，1..76 跳过 31/58）；`sub_140319390` 语言表装载 | `GmCommandProtocol.cs:417-519`；`RegisteredCount/ImplementedCount` `:531-534` | `已实装未接线`：登记表/自检在，生产零调用 | P2 |
| 33 | GM 14 命令 handler | 14 个原版地址见 `GmCommandProtocol.cs:419-519` | `GmCommandHandlers.cs:78-102`（switch 14 支） | `已实装未接线`：`/pkclear /money /disconnect /setmoney /clearinvent /clearextinvent /pkset /setlvl /setmasterlvl /blockchat /unblockchat /clearmuuninvent /setruud /kick` | P2 |
| 34 | GM 剩余 60 tag | 43 个具名命令 / 66 函数 / 9,335 行（C 册）；本表 74 case | `GmCommandProtocol.cs:419-519`；handler 缺失 | `整缺`：36 具名有 handler 地址、21 未命名、3 空 case（`/cmd50 /test test_`，原版亦无）；57 个真缺口 | P2 |
| 35 | GM 聊天 `/` 入口（CG 0x00） | `sub_14041AED0` 520；正文 `p+13`，账号 `p+3`，136B 截断 | `GameServerHost.cs:922-1105` 无内码 0x00 分支；`ClientCodeRemap.cs:30` wire 0x0E→内码 0x00 | `整缺`：聊天帧穿透；入口未接 ⇒ 14 个 handler 也永远不可达 | P2 |

#### GM 剩余 60 的分档统计

| 档 | 数量 | 成员（命令词） | 取证状态 |
|---|---:|---|---|
| 账号 / 封禁 / 权限 | 3 | `/gm`、`/userbanned0`、`/userbanned1` | 36 个具名命令均有 handler 地址；这 3 个亦不例外 |
| 刷物 / 背包 / 仓库 | 4 | `/make`、`/ware`、`/cleareventinvent`、`/gremorycasegmgif` | handler 地址已取证；`/make` 的回帧未逐字节审计 |
| 传送 / 位置 / 追踪 | 4 | `/gmmove`、`/spot`、`/track`、`/trace` | handler 地址已取证；传送回帧未审计 |
| 活动 / 公告 / 邮件 | 8 | `/post`、`/gmpost`、`/buypost`、`/sellpost`、`/notice`、`/gmglobalpost`、`/fireworks`、`/startevent` | handler 已取证；`/notice`、`/gmglobalpost` 可确认走 `sub_1403EB490` 0x0D 通知器，其余回帧待证 |
| 成长 / 属性 / 查询 | 17 | `/addpoint0..4`（5）、`/sendstat0..4`（5）、`/change`、`/godmode`、`/skin`、`/debuff`、`/addeffect`、`/readd`、`/hide` | handler 地址已取证；`/sendstat*` 为 `0x14031CB60` 五 mode，`/addpoint*` 为 `0x14031EE80` 五 mode |
| 未取证 / 空 / 测试（其他） | 24 | 21 个 `/cmdNN` + `/cmd50`（空）+ `/test` + `test_` | 21 个有 handler 地址但**命令名/语义未取证**；3 个 case 体为空 ⇒ `原版亦无`，不补 |
| **合计** | **60** | — | **36 具名 + 21 未命名 + 3 原版亦无；真缺口 57** |

> 回帧口径：只有已实装的 14 个命令有明确回帧行为（回/不回及部分回帧号，见 `GmCommandHandlers.cs:9-19` 表头）；剩余 57 个的真缺口里，除通知类有 `sub_1403EB490` 旁证外，**回帧未逐条取证**，不得按“有 handler”推断“有回帧”。

#### GM Top 15（按运营价值，不展开剩余 45 个）

| # | 命令族 | 原版 handler | 运营价值 | 最小接入点（接上后先验） |
|---:|---|---|---|---|
| 1 | `/make` | `0x140320C30` | 刷物/补发，最高频排障 | 目标角色背包 + 物品序列号；发 1 件到主背包 |
| 2 | `/gmmove` | `0x1403203C0` | 传送/救场 | 目标坐标写点 + 视口广播 + 0x10 回帧 |
| 3 | `/notice` | `case22` 内联 | 全服公告 | `sub_1403EB490` 0x0D 通知帧 |
| 4 | `/gmglobalpost` | `case32` 内联 | 全服邮件公告 | 邮件/公告广播链 |
| 5 | `/userbanned0/1` | `0x14031C950` mode0/1 | 封禁/解封 | 封禁表回写 + 踢线；当前封禁表模型缺 |
| 6 | `/startevent` | `0x1402090C0` | 手动开活动/测试 | 活动调度器（EventLoop 未接） |
| 7 | `/addpoint0..4` | `0x14031EE80` mode0-4 | 补点/调号 | 五维写入 + 52B 重算通知 |
| 8 | `/sendstat0..4` | `0x14031CB60` mode0-4 | 查/修属性 | 属性读回帧（5 种 mode） |
| 9 | `/ware` | `0x14031FB40` | 仓库操作/补库 | 仓库账本 + 仓储帧 |
| 10 | `/post` + `/buypost` + `/sellpost` | `0x14031E940` / `0x14031E310` / `0x14031E630` | 邮件经济 | 邮件箱/附件/扣费 |
| 11 | `/change` | `0x14031F780` | 转职/重置职业 | 职业写点 + 技能/属性重算 |
| 12 | `/spot` | `0x14031B400` | 定点/定位 | 坐标写点 + 视口 |
| 13 | `/godmode` | `case49` 内联 | 测试免伤 | 无敌状态位 + 伤害门 |
| 14 | `/cleareventinvent` | `0x1403248B0` | 活动背包清理 | 活动背包账本 |
| 15 | `/gremorycasegmgif` | `0x14031B7D0` | 遗物箱发放 | Gremory 4 类容器 + DS 0xE5/03 |

> 次选：`/track` `0x140320620`、`/trace` `0x140320820`、`/skin` `0x140321540`、`/debuff` `case47`、`/addeffect` `0x14031C5E0`。`/cmd55-68` 的 14 个未命名命令先不做，除非拿到命令词。

#### GM 入口接上还缺什么

1. **内码 0x00 分支**：wire 0x0E → 内码 0x00（`ClientCodeRemap.cs:30`），`GameServerHost.cs:1105` 目前直接穿透；需在 `OnClientFrameReceived` 加 `0x00` 分支。
2. **帧体解析**：原版 `p+3` 账号串、`p+13` 命令正文、136B 截断、前导空格跳过、`'/'` 判定；账号比对还有 `dword_1444D42A8` 的 0/1 模式（0=角色名，1=账号）（`GmCommandProtocol.cs:13-60`）。
3. **GM 表**：23B/条（账号 + 角色 + 等级），`sub_14035F280`；主侧无 loader/config。
4. **命令设置**：`CommandXxxSwitch / GameMasterLevel / Enable_ALn / Money_ALn` 四类键；主侧无 loader。
5. **Context 适配器**：`ResolveTarget / ResolveObject / SendFrame / CloseSession / GameMasters / Settings / MuunInventory`（`GmCommandContext.cs:134-166`）；当前全默认空 ⇒ 目标类命令恒 `TargetNotFound`。
6. **未建模副作用**：封禁表回写、清包后 `sub_1402AF530` 背包同步、踢人 DS 72B 通知、墨冥背包模型；这些不补，14 个已实装 handler 也只能部分成功。

### 2.5 运营 / 商业化

| # | 子域/项 | 原版证据 | 主侧状态 | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 36 | Ruud 商店 0xF6/0x31（按 A 册映射） | `0x140430F80` 59（0xF6/0x31，只做对象态/等级门/效果施加；交易布局待证）；`[ShopRuud]` `0x140438050` 490；`0x14006C7C0/850/8E0` 各 26（Add/Reduce/SetRuud） | 全仓无 0xF6；`CharacterAttributes.cs:415-416` 只有 RuudMoney；DS `0xEA` + 选角 7428 就绪；`Data/ShopRuud` 不存在 | `整缺`（GS）：无目录/无购买/无扣款/无发物；DS 只存币 | P2 |
| 37 | CashShop | 商城运营簇 40 函数 / 10,640 行；DS `0x18/00·01·03·04·05·31·32·34` | 全仓无 CashShop 逻辑；`GameObjectProperties.cs:409` 只有 GoblinPointTime；DS 三币/列表/背包/周期续期齐 | `整缺`（GS）：无购买事务/限购/退款/消费流水；DS 已就绪 | P2 |
| 38 | BattlePass | `0x90`；换季 `sub_140010DB0` 10s；GS `[BattlePassUser][InsertDailyMission]` | 全仓无 BattlePass；DS `0x90/00` 读 + `0x90/01` 写已在 `DataServerHost.cs:186-187`；`BattlePassSchedule.Resolve` 仍纯函数 | `整缺`（GS）：无进度/买票/三轨领奖；DS 读写就绪，换季广播/落库仍缺 | P2 |
| 39 | Gremory / EventReward 4 码 | `0x14030B1A0` 319；DS `0xE5/00..03` | `EventRewardProtocol.cs:34-38` 明示只到帧层；`GameServerHost.cs:2230-2285` 全 `_log`；0x4F 拒绝帧构造但不发 | `半成品`：DS 遗物箱齐；GS 只有帧层/日志，`obj+5360` 会话态未建模，运行时发帧与取出副作用缺 | P1 |
| 40 | Muun | Muun 簇 41 函数 / 6,927 行；`0x1403E5870` 664；`0x14034B160` 994；DS `CMuunSystem/CMuunInventorySave` | `MuunInfoTable.cs:30-33`；`ActiveSummonSlots.cs:108` `TryActivate` 零生产调用；`GameServerHost.cs:3242` 自述 Muun 段未实装 | `半成品`：表/rec[260] 编解码在；无 Muun 背包/激活/作战实体 | P2 |
| 41 | Artifact | DS `0x75/00..04`；GS 侧原版 ArtifactSystem 串族 | `ItemTable.cs:346` `IsArtifact` + Lua 暴露；无 GS 0x75 发送 | `整缺`（GS）：DS 读写齐，GS 只有物品分类 | P2 |
| 42 | 离线挂机助手 | GS `MuHelper/HelperPlus` 串族；DS `0xFD/26·27`、`0x17/00·30·31·32` | `GameObjectProperties.cs:390-393` 只有 Helper 四属性；无 Helper 状态机；EXDS `0x17` 仅日志 `EXDataServerHost.cs:301-315` | `整缺`（GS）：DS 设置面齐，EXDS 不实现，GS 无离线循环 | P2 |
| 43 | EventEntryLimit 入场限次 | DS `0xEC/00·01`；清零 `FUN_140044e10` 10s tick + 0xEC/01 广播 | `GameObjectProperties.cs:569` 只有 loadEventEntryLimit；DS 读 8 列/写 8 列已齐；日清+广播未做 | `整缺`（GS）：无请求/无消费；DS 只缺日清 | P2 |
| 44 | 掉率限流 | `0x14009b0d0/150/200/2a0`；DS `ItemDropLimitTable` + 周清环 | 文件只在 `S21-DataServer/src/ItemDropLimitTable.cs`；GS 无同名文件/无消费；`Data/Item/ItemDropLimit.xml` 未部署 | `整缺`（GS 消费）：旧 07 把路径记成 GS，**已修正**；DS 调度器在跑，但 GS 无掉落链 | P3 |
| 45 | EventItemBag 统一发奖出口 | GS `[EventItemBag][%s] Dont Support Item` + `EventItemBag\%s`；原版 `Data/EventItemBag/` 413 XML | 全仓无 `EventItemBagTable`；`Data/` 无 `EventItemBag/` | `整缺`：PlayTime/20thAnniversary/Santa/LuckyCoin/Rummy/Gremory/BattlePass 七条发奖都无出口 | P1 |

#### 运营 / 商业化逐项判定（GS / DS / EXDS）

| 项 | GS 侧状态 | DS / EXDS 就绪度 | 关键 file:line | Top 缺口 |
|---|---|---|---|---|
| Ruud 商店 0xF6/0x31 | `整缺`：无 0xF6 分支/目录/交易 | DS 仅币：`0xEA UPDATE Character.RuudMoney` + 选角 [7428]；无 `ShopRuud` 目录 | `CharacterAttributes.cs:415-416`；`SqlTemplateHandler.cs:226`；`DataServerHost.cs:468` | 目录 + 0xF6/0x31 交易帧 |
| CashShop | `整缺`：无购买/列表/限购/退款 | DS 三币/列表/背包/周期续期齐（0x18/0F 族） | `S21-DataServer/src/Handlers/CCashShop18Handler.cs` 等 | GS 购买事务 + 消费流水 |
| BattlePass | `整缺`：无进度/买票/三轨领奖 | DS `0x90/00` 读 + `0x90/01` 写已注册；换季 `BattlePassSchedule.Resolve` 仍纯函数 | `DataServerHost.cs:186-187`；`CBattlePassHandler.cs:351+` | GS 进度/领奖；DS 换季广播/落库 |
| Gremory | `半成品`：0x4F 拒绝帧构造不发，0xE5 无 GS 发送 | DS `0xE5/00·01·02·03` 齐 | `EventRewardProtocol.cs:34-38`；`DataServerHost.cs:424-427` | 运行时发帧 + 取出副作用 |
| Muun | `半成品`：MuunInfo/rec[260] 在，激活/背包/作战无 | DS `CMuunSystem/CMuunInventorySave` 在 | `MuunInfoTable.cs:30-33`；`ActiveSummonSlots.cs:108` | 激活 + Muun 背包 + 实体 |
| Artifact | `整缺`（GS 只有 `IsArtifact`） | DS `0x75/00..04` 齐 | `ItemTable.cs:346`；`DataServerHost.cs:178/487-500` | GS 0x75 发送 + 槽位 |
| 离线挂机助手 | `整缺`（只有 Helper 四属性） | DS `0xFD/26·27`、`0x17/00·30·31·32` 齐；EXDS 0x17 仅日志 | `GameObjectProperties.cs:390-393`；`EXDataServerHost.cs:301-315` | GS 离线状态机 + EXDS 回程 |
| EventEntryLimit | `整缺`（只有 loadEventEntryLimit 属性） | DS `0xEC/00` 读 8 列、`0xEC/01` 写 8 列；日清/广播缺 | `CEventEntryLimitHandler.cs:51-56/163+`；`DataServerHost.cs:215-216` | GS 请求/消费 + DS 日清 |
| 掉率限流 | `整缺`（无表/无掉落消费） | DS `ItemDropLimitTable` + 周清环在跑 | `S21-DataServer/src/ItemDropLimitTable.cs`；`DataServerHost.cs:727+` | GS 掉落闸门 |
| EventItemBag | `整缺`（无 loader/roll） | 无 DS 对手（GS 内闭环） | 无 `EventItemBagTable` | 413 箱装载 + 统一发奖 |

**运营 Top 5**：① EventItemBag 统一出口（阻断 7 条发奖）；② Ruud 商店 0xF6/0x31 + CashShop 0x18 购买事务；③ BattlePass GS 进度/领奖 + DS 换季广播；④ Gremory/EventReward 运行时发帧；⑤ Muun/Artifact/Helper 实体面。

#### PvP / 决斗（只核 GS 权威判定，不展开活动副本）

- **决斗**：`GameObject.cs:397-412` 的 `CheckDuelWith` 只做“双方互相登记 DuelUser”的判定；全仓无 `DuelUser` 写入者、无决斗请求/接受/开始/结束帧、无对局状态机。`ItemGetGuards.cs:46-64` 的 `IsDuelSpectator` 是真门，但该标志没有生产写入者 ⇒ 观战禁拾取实际恒不触发。
- **TargetFilter**：`CombatPipeline.cs:331-332` 把 PK/决斗/公会尾段整体跳过（`FilterTailSkipped++`）；原版这是拒绝门，跳过 = 对非决斗目标也更宽容。原版证据 `0x140463AD0` 101 行、`0x14034FC50` 67 行。
- **PK**：`Viewport.cs:198/1037` 只透传 `+344` 低 4 位；无 PKCount/Level/Time 升降、无自卫窗、无红名/掉落惩罚、无 DS `0xFD/30·31` 发送。DS `CPkLimitHandler/CPkLimitWriteHandler/CDeathRecordsHandler` 已就绪，等 GS 触发。
- **05c 旧账**：05c 的“决斗=部分、PK DS 齐 GS 只透传、GS 无权威判定”**已复核仍成立**；本轮新增的源码事实是 `CheckDuelWith` 与观战门确实存在，但都停在“判定函数”，没有生命周期。

### 2.6 Lua 与调度

| # | 子域/项 | 原版证据 | 主侧状态 | 缺口/判据 | 优先级 |
|---|---|---|---|---|---|
| 46 | Lua 战斗钩子（ValidateSkillUse/UserDie/MonsterDie） | 20 钩契约；`FUN_14045c610/14045cae0` | `LuaHook.cs:89-256`；`LuaBridgeHost.cs:327`；生产战斗钩子 0 触发（仅 SelfTest） | `已实装未接线`：钩契约/桥在，0x19 不调 `OnValidateSkillUse`，死亡不调 `OnUserDie` | P3 |
| 47 | EventLoop / 活动调度 | `CScheduleManager`；DS 四个 10s 环 | `EventLoop.cs:286-311` 默认 `Enabled=false`；全仓无 `new EventLoop` | `已实装未接线`：日切/季切/限次清零无宿主 | P3 |

### 2.7 四档统计（47 行口径）

| 状态 | 数量 | 行号 |
|---|---:|---|
| `已真通` | **4** | 14 数据面装载；23 加点/洗点；24 0xA0/0xA2（限已实现奖励型）；31 0x30 存档主链 |
| `已实装未接线` | **5** | 25 QuestObjectiveHooks；32 GM 登记表；33 GM 14 handler；46 Lua 战斗钩子；47 EventLoop |
| `半成品` | **17** | 1、3、6、7、8、9、11、12、15、16、19、20、21、22、28、39、40 |
| `整缺` | **21** | 2、4、5、10、13、17、18、26、27、29、30、34、35、36、37、38、41、42、43、44、45 |
| 合计 | **47** | — |

> 统计不含「原版亦无」：GM 的 `/cmd50`、`/test`、`test_` 3 个空 case 已从 60 个“剩余”中单列，不计缺口。

---

## 三、Top 缺口（P0 → P3）

### P0-1 · 战斗伤害/死亡主链断：0x19 过门后仍零副作用

- **缺什么**：`0x19` 的伤害公式、攻击方基伤、防御/%减/SD/暴击/元素/PvP/反射、HP 落地、死亡归属、GC damage/beattack/death 帧。
- **原版证据**：技能战斗簇 **367 函数 / 52,338 行**（C 册聚类）；`0x1402BD460` 3,109 行（shard_012，129KB 引擎）；`0x1402C7890` 703（Wizard）、`0x1402C8E90` 222（Fenrir）、`0x140465C00` 1,997（SkillLesserDamage/Defense）；`0x140414D50` 112（CharacterDeathPenalty）；`0x140484800`（GCSkillAttack 9B）。
- **主侧**：`GameServerHost.cs:2374-2484`（0x19 只解析+门链+日志）；`CombatPipeline.cs:775-865`（ApplyDamage 默认直减 HP，MitigateDamage 全桩）；`SkillSendProtocol.cs:36`（只有动画帧）。
- **依赖**：2584B 技能记录（`SkillRecordField`）、`SkillRadio`、怪物/用户目标实体（B 册）、属性消费（#20）、目标死亡事件（任务/PK/经验共同依赖）。
- **最小验收**：双会话台架（攻/守）发 `0x19`（技能 40，目标=守方槽）；断言守方 `Life` 下降、`Shield` 先扣、出现 `C3 09 19` 动画帧与 damage 帧；连续攻击到 0 时 `CombatPipeline.Deaths>0` 且触发死亡结算（经验/掉落/复活之一）；`ApplyDamageCalls>0`、`MitigationSkipped=0`。

### P1-1 · 任务进度与老任务链闭环：钩子零调用 + 0x0C 不落库

- **缺什么**：击杀/掉落推进的生产调用者；`TryAdvanceCount` 生产写口；GS→DS `0x0C/00` 读与 `0x0C/30` 写；DS 读回 5 组（当前只 2 组）。
- **原版证据**：任务系统簇 **107 函数 / 18,397 行**（C 册聚类）；`0x14042A520` 125（CQuest::MonsterKill，`++*(sess+1904+8*Number+4)`）；`0x140429F50` 134（MonsterItemDrop）；调用点 `0x140409170` 1,451（`BridgeFunction_OnMonsterDie` 后 `sub_14042A520`）；`0x1404230C0` 77（DGQuestKillCountRecv）；`0x140431130` 65（26B 帧）。
- **主侧**：`QuestObjectiveHooks.cs:273/364/500`（已实装、零调用）；`QuestProgressTable.cs:88`（`TrySetCountForTest` 明标仅供自检）；`GameServerHost.cs:1489-1588`（0xA2 只初始化/判定，不推进）；`CQuestHandler.cs:63-78`（只 SELECT 2 组）。
- **依赖**：B 册怪物实体/死亡事件（否则无 `monsterClass/monsterName` 来源）；DS `0x0C/30` 已就绪；任务位图 0x30 已通。当前 `GameObject.ObjectType` 只有 `ObjectTypeUser=1`（`GameObject.cs:492`），`_objectTable` 只有 `GetUser`，0x19 目标解析也只取用户（`GameServerHost.cs:2406`）；`CombatPipeline.ApplyDamage` 只被两爆炸引擎在 Lua 链内调用 ⇒ 生产侧没有“怪物死亡”这个事件源。
- **最小验收**：接一个 Type4 击杀任务 → 杀 1 只怪 → `QuestProgress.GetCount` +1、`C1 1A F6 1C` 26B 帧出现；GS 发 `0x0C/30` 后 DS 行 5 组更新；重登触发 `0x0C/00` 回读 5 组；再发 `0xA2` 任务完成、发奖。

### P1-2 · 0xF6 新任务面板族整头缺失（不只是 Ruud 商店）

- **缺什么**：0xF6 二级分派：`0x1C` 击杀计数查询、`0x51-0x55` QuestGuide、`0x71-0x7D` MUQuest/QuestExp、`0x31` Ruud 商店。主侧把 0xF6 误当“Ruud 商店/ItemFamily”是不够的——它同时承载整套新任务面板。
- **原版证据**：`0x1404162C0 case 246`（0xF6）→ `0x1C:0x140430F30` 16、`0x31:0x140430F80` 59、`0x51..55:0x140424310/24770/24840/24930/24A60` 167/44/38/60/89、`0x71..74:0x1402B0100/0350/0740/0930` 98/179/94/401（shard_016/012）。
- **主侧**：`GameServerHost.cs:1105` 之后无分支；全仓无 0xF6 类；`ItemFamilyProtocol.cs` 只有 7 码 + 0xD0，**没有 0xF6**（题面挂载点已修正）。
- **依赖**：QuestGuide/MUQuest/QuestExp 表与 DS `0x10/80·81`、`0x10/40·41`、`0xF7/F6`；0x0C 击杀计数；Ruud 币（DS 0xEA 已就绪）。
- **最小验收**：发 `0xF6/0x71` 拉 QuestExp → 回 QuestExp 帧；`0xF6/0x72` 接 MUQuest → DS `0x10/41` 写入；`0xF6/0x51` 完成 QuestGuide → 状态/回帧；`0xF6/0x1C` → 26B 击杀计数帧；`0xF6/0x31` → Ruud 商店打开/扣款（交易布局待证）。

### P1-3 · 技能树成长链：点无来源、槽不落库、0x7E 01 未做

- **缺什么**：`EnhancePassivePoints` 的装载/发放；`EnhanceSlots`/被动槽持久化；大师树 120 槽装载与 0x0D 请求；0x7E 01 主树；0x7E 07 buff 施加。
- **原版证据**：`0x14028E230` 305（被动 05）、`0x14028E880` 120（07）、`0x14028DD50` 257（01）、`0x14028CA40` 130（CheckResetEnhanceSkillTree）；DS `0x0D/00·30·31·60`。
- **主侧**：`GameServerHost.cs:1829-2005`（05 全门序，但 `session.EnhancePassivePoints` 默认 0、无载入/发放）；`:2040-2095`（07 只校验）；`:1803-1807`（01 不回帧）；`GameObject.cs:185` `SetMasterSkillSlot` 仅自检；`CharacterSaveProtocol.cs` 无树字段。
- **依赖**：DS 0x0D 四支已就绪；选角 9152B 需补 MasterLevel/点数字段；技能树表已装载。
- **最小验收**：选一个 MasterLevel>0 角色 → `MasterSkillSlots`/`EnhancePassivePoints` 非空；发 0x7E 05 → 点数扣减、18B 成功帧、0x0D/31 写入；重登恢复；0x7E 07 → effect 283/288 实例出现；0x7E 01 至少回主树帧。

### P1-4 · 运营发奖统一出口 EventItemBag + EventReward 4 码运行时

- **缺什么**：EventItemBag 413 箱装载/概率 roll/投递；0x4F/0x95/0x97/0x9D 的运行时副作用；Gremory 取出、GoldenArcher、Lotto。
- **原版证据**：GS `[EventItemBag][%s] Dont Support Item`、`EventItemBag\%s`、`Data/EventItemBag/` 413 XML；`0x14030B1A0` 319（0x4F）；`0x140430F80` 59（0xF6/0x31 的 Ruud 商店）。
- **主侧**：`EventRewardProtocol.cs:34-38` 自陈只到帧层；`GameServerHost.cs:2230-2285` 全日志；0x4F 拒绝帧构造但不发；无 EventItemBagTable。
- **依赖**：部署 413 XML；确定性 RNG；背包投递/序列号（D 册）；DS `0xE5` 已就绪。
- **最小验收**：装载 413 箱并断言 `GetItem` 命中；固定 RNG 下开 1 箱 → 物品入包、序列号唯一；0x4F 非阻塞态回 20B 拒绝、阻塞态不发；DS 0xE5/03 发放行出现。

### P1-5 · 属性消费与 52B 重算叶子

- **缺什么**：93/104 核心战斗/成长 binding 无读者；`Add[]` 515 条写后即弃；装备/耐久/技能树/Artifact/修理/GM 的 52B 通知。
- **原版证据**：`0x1404018B0` 2,221（15 pass + 52B 尾巴）；`0x140458260` 359（选项施加）。
- **主侧**：`CombatPipeline.cs:822-847`（只 Defense 真减，其余桩）；`CharacterRecalc.cs:29-38`；发送点只有 `GameServerHost.cs:3896/3966`；`ItemRepairFlow.cs:325/377`、`GmCommandHandlers.cs:1018` 只重算不发。
- **依赖**：装备聚合器输出接 `Derived[]/伤害输入`；各叶子写入块末尾。
- **最小验收**：穿一件 +Defense 装备 → 52B 帧变化且战斗伤害按 Defense 减；修理/加点/洗点/GM 各触发一次，抓包计数与叶子数一致；`Add[]` 有读者（不再是 515 条弃写）。

### P2-1 · GM 宿主入口与 Top 15 命令

- **缺什么**：内码 0x00（wire 0x0E）聊天分支；正文 `p+13` 解析/136B 截断；GM 表；Command* 配置；Context 适配器；Top 15 命令业务。
- **原版证据**：`sub_14041AED0` 520（聊天入口/门序）；`sub_140319C30` 782（74 case）；`sub_14035F280` 24（GM 表 23B/条）；`sub_1403EB490` 48（0x0D 通知帧）。
- **主侧**：`GameServerHost.cs:922-1105` 无 0x00；`GmCommandProtocol.cs:417-519` 74 tag；`GmCommandHandlers.cs:78-102` 14 命令；`GmCommandContext.cs:113-166` 全适配器默认空；无 GM 表/Command* 配置 loader。
- **依赖**：GM 表（账号+角色+等级）、命令开关/等级/AL 档位、Context 的 `ResolveTarget/ResolveObject/SendFrame/CloseSession`、`GameMasters/Settings`。
- **最小验收**：wire 0x0E 发 `/money 100` → 内码 0x00 → 本人钱 +100、日志出现 tag；GM 表为空时拒绝；再验 `/setlvl /make /gmmove /notice` 四条；Top 15 中至少 5 条端到端。

### P2-2 · 商城 / Ruud 商店 / CashShop / BattlePass GS 面

- **缺什么**：0xF6/0x31 Ruud 商店、0x18 CashShop 购买事务、0x90 BattlePass 进度/买票/三轨领奖；三套目录数据。
- **原版证据**：`0x140430F80` 59；`[ShopRuud] 0x140438050` 490；DS `0xEA`、`0x18/*`、`0x90/00·01`；商城簇 40/10,640。
- **主侧**：全仓无 CashShop/BattlePass；无 0xF6；`CharacterAttributes.cs:415-416` 只有 RuudMoney；`Data/` 无 `ShopRuud/CashShop/BattlePass`。
- **依赖**：三套 XML/表；DS 币/背包/战令读写已就绪；EventItemBag（P1-4）。
- **最小验收**：0xF6/0x31 打开 Ruud 商店并扣 Ruud 发物；0x18/03 列表 + 0x18/32 买 1 件、DS 点券扣减；0x90 进度上报 + 领一档奖励、DS 0x90/01 落库。

### P2-3 · PvP 决斗 / PK 权威状态机

- **缺什么**：决斗请求/接受/开始/结束帧与状态机；DuelUser 写入；PKCount/Level/Time 升降、自卫窗、红名/掉落惩罚；TargetFilter 尾段；DS 0xFD/30·31 发送。
- **原版证据**：`0x140463AD0` 101（TargetFilter 尾段）；`0x14003E790` 19（CheckDuel）；`0x14034FC50` 67（观战门）；`0x14007F6D0` 24（PKLevelSend）；`0x140414D50` 112（DeathPenalty）。
- **主侧**：`GameObject.cs:397-412` 只有互指判定（仅 Lua）；`CombatPipeline.cs:331-332` 尾段计数跳过；`Viewport.cs:198/1037` 只透传 PkLevel；无 PK 写点。
- **依赖**：战斗死亡链（P0-1）、对象阵营/公会/队伍模型（D 册）。
- **最小验收**：两会话互相 `DuelUser` → 攻击仅对对方生效；决斗结束清指针；PK 击杀 → PKCount/Level 变化 + 视口 +344 更新 + DS `0xFD/30·31` 写入；非决斗目标被 TargetFilter 拒。

### P2-4 · 反作弊补全（当前只有“技能 CD 判定点”）

- **缺什么**：每角色 CD 键（当前按技能号全局）、每图阈值（当前 tDel=0）、瞬移/穿戴门调用点、`WriteAntiHackLog` 之外的处置（公告/断线/HWID）。
- **原版证据**：`0x1402BBC70` 401、`0x1402BCD80` 182、`0x14041CED0` 304、`0x140390730` 193。
- **主侧**：`AntiHackManager.cs:18`（`_lastSkillTick` 只按 skillIndex）、`:26-51`、`:54/72/85`；`GameServerHost.cs:2431` 唯一调用点。
- **依赖**：配置（Antihack* 已有）、对象 map、穿戴入口、移动入口。
- **最小验收**：A/B 两角色交替放同一技能 → CD 按角色隔离；走 20 格 → snapback；穿职业不符装备 → 拒绝；三项均计数/日志。

### P2-5 · Muun / Artifact / 离线助手实体面

- **缺什么**：Muun 背包/激活/作战；Artifact 槽位与 0x75 发送；Helper 离线状态机与 EXDS 回程。
- **原版证据**：Muun 簇 41/6,927；`0x1403E5870` 664；`0x14034B160` 994；DS `0x75/*`、`0xFD/26·27`、`0x17/*`。
- **主侧**：`MuunInfoTable.cs:30-33`；`ActiveSummonSlots.cs:108` 零调用；`ItemTable.cs:346`；`GameObjectProperties.cs:390-393`；EXDS `0x17` 仅日志。
- **依赖**：召唤实体/宠物 AI（B 册）、物品背包（D 册）、DS 已就绪。
- **最小验收**：激活 Muun → 出现召唤实体并跟随；Artifact 穿戴 → 0x75/00 读回/0x75/01 写；Helper 开启 → 离线 tick 产经验/拾取。

### P3-1 · 技能码余支：0x1B 摘除、0x1E 持续、0xD3 被击、0x4A 狂战、0xB0 未定名

- **缺什么**：0x1B 的 `+288`→effect 实例摘除；0x1E 持续技能 tick；0xD3 被击业务；0x4A 狂战士伤害；0xB0 语义。
- **原版证据**：`0x140482D60` 267；`0x140353530` 37；`0x140483370` 186。
- **主侧**：`GameServerHost.cs:2309-2343`；`SkillAttackProtocol.cs:215-237`。
- **依赖**：3000×2584B 技能记录（+288）、EffectInstances。
- **最小验收**：0x1B 取消后目标 buff 消失；0x1E 持续伤害逐 tick；0xD3 回被击/死亡帧；0x4A 与 0x19 同伤害。

### P3-2 · QuestWindows / 日常 / QuestExp 时效

- **缺什么**：QuestWindows 3 窗口×5 计数/日限；每日全清；QuestExp 的 StartDate/EndDate 时效；0xA3 与 6B 回帧先后对拍。
- **原版证据**：DS `0xFD/59·60`；`FUN_140044e10`；QuestExp `StartDateConvert/EndDateConvert`；`0x14042C7F0` 2,209。
- **主侧**：`QuestWindowsManager.cs:8-19`；DS `UpdateDailyReset` 无调用者；0xA3 `QuestProtocol.cs:624-641`。
- **依赖**：0xF6/0xFD 协议、EventLoop 日切。
- **最小验收**：打开 QuestWindows → 25 列回帧；跨日 → `QuestDaily/QuestCnt` 清零；QuestExp 过期任务拒绝；0xA3 与 6B 帧顺序抓包一致。

### P3-3 · MoveSpeed/DelayLevel 生产者 + EventLoop 宿主

- **缺什么**：MoveSpeed/DelayLevel 的模板/装备/状态写入者；EventLoop 构造与 tick 注册。
- **原版证据**：`v3=*(WORD*)(obj+978)` / `v2=*(BYTE*)(obj+604)`；`CScheduleManager` 50 槽。
- **主侧**：`MovementProtocol.cs:324-349`；`GameServerHost.cs:4740-4742`；`EventLoop.cs:286-311`。
- **依赖**：角色模板/装备聚合器；`EventLoopOptions` 配置。
- **最小验收**：写入 MoveSpeed=300 → 步进 300ms（非 250）；DelayLevel=1 → +300ms；EventLoop 启动日志 + 日切回调计数 >0。

### P3-4 · EventEntryLimit 日清/广播、BattlePass 换季、DropLimit 消费

- **缺什么**：DS `EventEntryLimit` 每日 `DELETE` + 0xEC/01 广播；BattlePass `INSERT BattlePassSchedule` + 事件 1/2 广播 + 旧季 DailyMission 清零；GS 侧 ItemDropLimit 消费。
- **原版证据**：`FUN_140044e10`（10s tick，hour>22）；`sub_140010DB0`；`0x14009b0d0/150/200/2a0`。
- **主侧**：DS `DataServerHost.cs:670` 只有 DropLimit 周清；`CEventEntryLimitHandler` 无日清；`BattlePassSchedule.Resolve` 纯函数；GS 无 DropLimit 文件。
- **依赖**：50 槽广播（D 册）、DS 10s 调度器。
- **最小验收**：跨日 `EventEntryLimit` 行数=0 且 20 槽收到 0xEC/01；换季 `BattlePassSchedule` 新行 + 事件 1；GS 掉落触发 DropLimit 拒绝并计数。

---

## 四、本轮新发现 / 推翻的旧结论 / 仍待证

### 4.1 新发现（回源码后新增）

1. **0xF6 是“新任务面板族”，不只是 Ruud 商店**：`0x1404162C0 case 246` 的二级分派含 `0x1C` 击杀计数（16 行）、`0x31` Ruud 商店（59）、`0x51-0x55` QuestGuide（167/44/38/60/89）、`0x71-0x74` QuestExp/MUQuest（98/179/94/401）。主侧全仓无 0xF6 ⇒ 新面板与 Ruud 商店**同一个断头**。`ItemFamilyProtocol.cs` 只有 7 码 + 0xD0，**没有 0xF6**，题面挂载点需修正。
2. **按 A 册映射，0xF6/0x31 为 Ruud 商店支**：`0x140430F80` 59 行，带 `(interface & 0xFFC0)==0x440` 门、Level/MasterLevel 上限、`sub_140352EE0` 效果施加与 7B 拒绝帧；`[ShopRuud]` 保存支在 `0x140438050` 490 行。把它与 DS 的 0xF6（QuestExp 保存）区分开——同号不同方向；交易帧布局仍待证。
3. **0x0C 读侧只回 2/5 组**：`CQuestHandler.cs:63-78` 只 `SELECT MonsterClass1,KillCount1,MonsterClass2,KillCount2`；写侧 `CQuestKillCountSaveHandler.cs:99-132` 是 5 组。即使 GS 补 0x0C 请求，进度也只能恢复 2 组。
4. **AntiHack 的 CD 键仍是全局技能号**：`AntiHackManager.cs:18` 的 `_lastSkillTick` 按 `skillIndex` 索引，不是按角色/对象；原版 `a1+6744+8*skillIdx` 的 `a1` 是角色对象。A/B 两角色会互相推进 CD。12 册 D1 的结论**仍成立**。
5. **`tDelSeconds=0` 使技能 CD 门恒放行**：`GameServerHost.cs:2431-2436` 传 0；`AntiHackManager.cs:43-49` 中 `calc < 0` 永不成立。当前只是“记录施放时刻”，不是 CD 门。
6. **`EnhancePassivePoints` 无生产者**：`ClientListener.cs:646` 只有属性；`GameServerHost.cs:1940/1967` 只扣不加；全仓无选角/DS 载入/升级发放。0x7E 05 即使门序全对，默认点数 0 ⇒ 绝大多数请求回 result 7。
7. **`EnhanceSlots`/被动槽不落库**：`GameObject.cs:65` 内存数组；`CharacterSaveProtocol.cs` 无树字段；DS `0x0D/31` 读写齐但 GS 从不发。
8. **0x19 的 Mana 门必拒**：`SkillRecordField=null` ⇒ `SkillRecordValid=false` ⇒ `GetSkillMana=-1` ⇒ `CheckSkillMana` 拒；`GameServerHost.cs:2370-2371` 已自登记。门链“已接线、在跑、只记账”，且当前永远到不了“过门”。
9. **0xA3 构造器已填字段、文档仍称占位**：`QuestProtocol.cs:624-641` 实际写 `C1 0C A3` + obj/notify/LP，仅 `[7]` 栈洞补 0；05a G9“全零占位”**部分过期**。
10. **52B 通知只覆盖 2 个叶子**：洗点 `GameServerHost.cs:3896`、加点 `:3966`；修理 `ItemRepairFlow.cs:325/377` 与 GM `GmCommandHandlers.cs:1018` 只调 `Recalculate`，不发 52B；穿卸/耐久/技能树/Artifact 无调用。
11. **CharacterRecalc 生产调用点已从 1 增至 6 处**：`GameServerHost.cs:3895/3953/4375`、`ItemRepairFlow.cs:325/377`、`GmCommandHandlers.cs:1018`；15d “4 caller”口径需更新为“6 调用点 / 5 场景”。
12. **0x30 存档链已真发但无 ACK**：`GameServerHost.cs:362/764` + `GameServerHost.CharacterSave.cs:93-116`；DS 0x30 不回包 ⇒ 日志只能写“submitted, DB commit unconfirmed”。
13. **GM 已从“2 个命令”长到 74 tag / 14 handler**：C 册旧结论已过期；但宿主仍零调用，聊天 0x00 无分支。
14. **DS 侧 07 的两条旧缺口已收口**：`CBattlePassHandler(0x90/01)` 写支已注册（`DataServerHost.cs:186-187`）；`CEventEntryLimitHandler(0xEC/00·01)` 已读满 8 列并写 8 列（`:215-216`）。旧 07 “BattlePass 写侧完全没有 / EntryLimit 只读 5 列无写”**已过期**；仍缺的是 BattlePass 换季广播/落库与 EntryLimit 日清。
15. **07 的 `ItemDropLimitTable.cs` 路径记错**：文件只在 `S21-DataServer/src/ItemDropLimitTable.cs`，GS 无同名文件；DS 周清环在跑，GS 无掉落消费。旧 07 “GS 完整”应改为“DS 完整 / GS 零消费”。
16. **QuestObjectiveHooks 的 +1 写者已取证**：`0x14042A520` 的伪码写点 `++*(_DWORD *)(v16 + 8 * n0x658F_3 + 4)` 与调用点 `0x140409170`（`BridgeFunction_OnMonsterDie` 后）坐实；15f I-8 “增量支未定位”**被推翻**。仍缺的是 GS→DS 请求支与生产调用者。
17. **MoveSpeed/DelayLevel 消费侧已接**：`MovementProtocol.cs:324-349` 活读，`GameServerHost.cs:4740-4742` 每拍调用；但全仓无写者 ⇒ 恒走 250ms 兜底。00/04a 的“不读”已过期，准确说法是“读了但没生产者”。

### 4.2 推翻 / 修正旧结论

| 旧结论 | 本轮判定 | 证据 |
|---|---|---|
| 03 G2「战斗结算→存档链完全未闭合」 | **已过期**：0x30 GS 发送点已接（断线/周期），含 50B 任务位图 | `GameServerHost.cs:362/764`；`CharacterSaveProtocol.cs:117-139` |
| 03 G14 / 08 G1 / 15d C10「AntiHackManager 全仓零实例化」 | **已过期**：已实例化并接技能 CD；但仍只接一项且 CD 键/阈值有问题 | `GameServerHost.cs:248/2431`；`AntiHackManager.cs:18/43` |
| 12 C2「AntiHack 三门整体绑在 WriteAntiHackLog 上」 | **已过期**：10-23 已把判定与日志解耦（三处 `if (!_config.WriteAntiHackLog) return true` 已删）；12 D1 的“CD 键全局”仍成立 | `AntiHackManager.cs:28-32/56-58/87-89` |
| 03 G1 / 15d C1「技能释放门完全没有」 | **部分过期**：12 道 CheckSkill* + 2 取值器已实装；但源注入为 null、Mana 门必拒、0x19 不强制裁决 | `CombatPipeline.cs:367-732`；`GameServerHost.cs:2370/2470` |
| 05a G1「DS 0x0C 写侧缺失、head 级通配吞写帧」 | **已过期（DS）**：`CQuestHandler` 已拆 0x0C/00，写 handler 0x0C/30 已注册；GS 仍无发送者 | `CQuestHandler.cs:16`；`DataServerHost.cs:263-264` |
| 05a G2「任务目标钩子为零、无写者」 | **已过期（代码）**：`QuestObjectiveHooks` 已实装；仍零调用、不可达 | `QuestObjectiveHooks.cs:273/500`；全仓无 caller |
| 05a G8 / 15f Q1「任务击杀计数写侧零」 | **部分过期**：GS 钩子已有；DS 写侧已有；缺调用与 GS→DS 请求，DS 读侧只 2 组 | `QuestObjectiveHooks.cs`；`CQuestKillCountSaveHandler.cs`；`CQuestHandler.cs:63-78` |
| 05a G9「0xA3 全零占位」 | **部分过期**：构造器已填字段，仅 `[7]` 栈洞与帧序未定 | `QuestProtocol.cs:624-641` |
| 07 #2「BattlePass 写侧完全没有」 | **已过期（DS）**：0x90/01 写支已注册并实现 INSERT/UPDATE + DailyMission upsert；GS 仍零 | `DataServerHost.cs:186-187`；`CBattlePassHandler.cs:351+` |
| 07 #3「EventEntryLimit 只读 5/8 列、无写支」 | **已过期（DS）**：已读 8 列/写 8 列；仅日清+广播缺失 | `CEventEntryLimitHandler.cs:51-56/163+`；`DataServerHost.cs:215-216` |
| 07 DropLimit「S21-GameServer/src/ItemDropLimitTable.cs 完整」 | **路径误记**：文件在 DS；GS 无消费 | `S21-DataServer/src/ItemDropLimitTable.cs`；GS `ls` 无同名 |
| 15d #7「CharacterRecalc 生产调用 4 个」 | **需更新**：6 个调用点 / 5 场景（含 GM/修理） | `GameServerHost.cs:3895/3953/4375`；`ItemRepairFlow.cs:325/377`；`GmCommandHandlers.cs:1018` |
| 15f I-8「任务击杀增量支在 39 片伪码未定位」 | **被推翻**：`0x14042A520` 的 `++*(...+8*n+4)` 写点 + 调用点 `0x140409170` 已坐实 | 见 4.1-16 |
| 00 §〇「693 条中 527 无读者；MoveSpeed/DelayLevel 不读」 | **527 未重算，仍沿用旧账**；MoveSpeed/DelayLevel 已读但无写者；本册只复核核心 104 条（93 无读者） | `GameObjectProperties.cs:693`；`MovementProtocol.cs:324-349` |
| C 册「GM 仅 2 个命令落地」 | **已过期**：74 tag / 14 handler（仍未接宿主） | `GmCommandProtocol.cs:417/534`；`GmCommandHandlers.cs:78` |
| 题面「ItemFamilyProtocol（Ruud 商店/0xF6）」 | **挂载点错误**：ItemFamily 无 0xF6；0xF6 是独立族（含 Ruud 0x31 + 任务面板） | `ItemFamilyProtocol.cs:67-69`；`0x1404162C0 case 246` |

### 4.3 仍待证（不要当结论用）

1. **0x1402BD460 内部分支顺序**：防御 vs SD vs 暴击 vs 元素的先后、SD 溢出规则、PvP 分表口径；15d 风险①未解。
2. **0x1E/0xD3 是否共用 0x19 的伤害引擎**：目前只知 0xD3 簇首 `0x140482D60` 267 行、0x1E 只有 default 日志；未逐段读。
3. **0x7E 05 的 `EnhancePassivePoints` 来源**：选角/DS 0x0D/升级中的哪一条；`0x7E 01` 主树的点数/父技能/Replace 语义。
4. **GM 21 个未命名 tag 的命令词与语义**：`0x140319930/319A10` 的 map 来自运行期语言表，代码侧只证 tag；回帧仅 14 个已实现命令有 ID。
5. **0xF6/0x76·0x77·0x7A·0x7D 的具体语义**：只知是 QuestExp/MUQuest 支（`0x1402B1200/14A0/1620/1880`），未读全文。
6. **QuestWindows 的客户端头**：DS 0xFD/59·60 与 GS `0x14042C7F0` 2,209 行的挂接点未坐实，可能不在 0xF6。
7. **Ruud 商店的交易布局**：0xF6/0x31 只取对象态、不接包；目录/价格/扣款/发物帧未逐字节取证。
8. **CashShop 购买事务**：DS 0x18 三币/背包/周期齐，但 GS 购买帧布局、限购、退款未取证。
9. **PvP 决斗生命周期**：请求/接受/开始/结束帧号与 DuelUser 写入点未定位；05c 的“权威判定缺口”仍成立。
10. **MoveSpeed 单位与写者**：`obj+978` 是毫秒还是步速档位未钉；模板/装备/状态写者未定位。
11. **EventEntryLimit 日清判据**：`hour>22 && (min<59||hour==0)` 的准确跨日语义与广播槽遍历；DS 现无日清。
12. **QuestProgressTable 3 条 vs 原版 5 条**：S21 数据 Number∈{0,1,2}，但 26B 帧读 5 条；条目 3/4 恒空是否为数据面等价，待真机样本。
13. **0xA3 `[7]` 栈洞**：原版脏栈字节是否必须回 0；与 6B 回帧的先后未对拍。

---

**本册自检**：未改任何源码/既有报告；所有“主侧没有”均回当前根树 grep/通读；所有“原版有”均给 shard + 行数或函数地址；未把 `mfiles>0` 当实装；未把 DS 就绪当 GS 就绪；未把 0xF6 的 DS QuestExp 与 CG Ruud 商店混为一谈。

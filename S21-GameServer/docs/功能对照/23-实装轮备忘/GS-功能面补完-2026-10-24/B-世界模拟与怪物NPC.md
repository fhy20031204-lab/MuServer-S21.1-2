# B 册 · S21 GS 权威世界模拟与怪物/NPC（2026-10-24 第二跑）

> 口径：只判「实体表 / 怪物·NPC 生命周期 / 刷怪再生 / AI tick / 视口 / 地面物品 / 地图天气」。
> 活动·BossZone 归 C 册，社交归 D 册，战斗公式与经验曲线归 E 册；本册不重复。
> 主侧唯一源码：`S21-GameServer/src/`（103 `.cs` / 62,588 行，2026-10-24 HEAD）。
> 原版只信 `ida_pseudo/GameServer_pseudo/shard_*.json` 伪码正文；索引名只作定位。

## 〇、一句话结论

**L4 不是「整层零行」，而是「实体层只有半张表 + 生产层整层未建 + 消费层整层未建」**：玩家侧对象包装器、26000 索引空间、视口引擎、地面物品状态机、移动/碰撞都已落码甚至已接线；但**没有任何非玩家实体被创建**（`GameObjectTable.GetUser` 只能解析活会话，`GameObject.ObjectType` 只有 `User=1`），因此刷怪、怪物 tick/AI、死亡/经验/掉落、NPC 站立与对话四条生产-消费链全部为零。可玩闭环（能刷怪→能打死→能掉→能给经验→任务计数）当前为 0，根因是**实体表多态化**，不是「缺 61 个 AI 函数」。

三层判断：

| 层 | 判断 | 依据 |
|---|---|---|
| 实体层 | **半张表（玩家专用）** | 索引空间已有 `SlotMaxIndex=25999`（`GameObjectProperties.cs:78`），但 `GameObjectTable.cs:85 GetUser` 走 `TryGetSession`，无会话即 null；`GameObject.cs:492` 仅 `ObjectTypeUser=1`；`ClientListener.cs:99` 自述 20,000+ 怪物槽不存在 |
| 生产层 | **整层未建** | 主侧无 `MonsterSetBase` 装载器、无 regen 表、无 `Data` 怪表文件（`find` 零命中）；原版对应 `0x1403D9F60`（1999 行）/`0x1403EF9A0`（1271 行）/`0x1403C5F30`（gObjAddMonster） |
| 消费层 | **整层未建，但挂钩点在** | 视口/地面物品/移动已实装；怪物 AI（`0x1403C8620` 1394 行）、死亡/经验（`gObjMonsterDie` 仅见 Lua 注册）无宿主；`EventLoop` 有 AiTier 100ms 常量但零实例化 |

> 对旧账的修正：`00-总览` L4 写「整层未建 · ❌」应细化为「生产+消费未建，实体半张表，视口/地面/移动已建」。`04b` 的 #1/#2/#3 合并为一条根因成立，但「2 万怪槽」不是从 0 起——索引空间与包装器缓存已在。

---

## 一、覆盖表（10 子项）

| 子项 | 原版证据（addr / shard / 行数 / 关键串） | 主侧状态 | 缺口 | 优先级 |
|---|---|---|---|---|
| 实体表 / 对象槽 | `0x1403C5F30` shard_015 / 98 行 / `[gObjAddMonster] Error Max Monster Exeded count:%d`：上限 20000，扫 20000×624B 空闲表，复用冷却 `0x2710`=10s，占用后 `+24=1`；通用对象索引上限 `0x658F`=25999 | **半成品**：`GameObjectTable.cs:62 MaxIndex=25999`、`:85 GetUser` 仅活会话；`GameObject.cs:492` 只有 `ObjectTypeUser=1`；`MapMoveEngine.cs:130` 有 `ObjectTypeBot=6` 但无实体 | 20000 怪/NPC 槽、Type=2/3、非会话对象生命周期（Add/Delete/复用） | P0 |
| 对象主循环 / tick | `0x1403C8620` shard_015 / 1394 行 / `gObjMonsterProcess`：`GetTickCount` 21 处，按 `p[148]/[149]/[150]` 三字段做每对象节拍门，再按 Class `switch` 分派；`0x1403CAFE0` 736 行 `gObjMonsterBaseAct` | **未实装**：宿主只有地面 1s / RegenOk 100ms / 存档循环（`GameServerHost.cs:4786/4796/4816/4853`），无对象 tick；`EventLoop.cs:520 AiTierIntervalMs=100` 但全 src **零 `new EventLoop`** | 对象主循环（26000 槽扫描 / 怪物 100ms 档）与 AI 任务注册 | P0 |
| 刷怪 / 再生 | `0x1403D9F60` shard_015 / 1999 行 / `MonsterSetBase`：`fopen(...,"rb")` + XML 解析器 `sub_1402B6BF0`，按 `MonsterSetBase` 节读；`0x1403EF9A0` shard_016 / 1271 行 / `[DSF][DSFMonsterRegen] Monter Regen [%d][%d,%d]`、`Invalid MonterClass/PosNum` | **未实装**：无装载器、无 regen 表、`S21-GameServer` 下无 `*monster*`/`*regen*` 数据文件；`04b` #2 的字段名清单在主侧零落点 | MonsterSetBase 表模型 + 装载 + 每图 regen 计时（MaxRegenTime/RegenType/DieRegen） | P0 |
| 怪物 AI / 寻路 | `0x1403CAFE0` 736 行 `gObjMonsterBaseAct`；`0x1403C7150` 296 行 `[gObjMonsterStateProc] Code Unk`；`0x1403C8620` 内按 Class switch（含 717/718/734 等特例） | **未实装**：无状态机、无索敌/追击/攻击；`CombatPipeline` 只到门序与解析（`GameServerHost.cs:788/1057`），且 `ResolveObject` 只解析玩家 | 最小状态机（Idle→Search→Chase→Attack→Return）与移动广播；**不要求枚举 61 个 AI** | P1 |
| 视口 | `0x14006A860`/`0x14006ABC0` shard_003 / 各 26 行：`lua_setglobal("gObjSetViewport"/"gObjViewportListCreate")`；`0x1404B2C40` 90 行 `[Union ViewPort] ERROR : iVp1Count is OUT of BOUND` | **已实装已接线（仅玩家）**：`Viewport.cs` 1440 行，`Tick` `:934`、`PopulateNearby` `:1364`、`NonPlayerCap=50` `:129`、`SlotCount=75` `:120`；宿主 `GameServerHost.cs:4816 TickViewports` 每 1s 调 `ViewportTables.Tick/PopulateNearby/FlushItemDetails/FlushPlayerAppearances`（`:4835-4843`） | 候选集 = `ClientListener.SessionIds`（`ClientListener.cs:99` 自述收窄）；无 EntryMonster 的生成/移动/消失序列化；`NonPlayerCap` 已在入队门生效（`Viewport.cs:481/507`），但无怪物候选 | P1 |
| 地面物品 / 掉落 | `0x1403AF750` shard_015 / 80 行：`GetTickCount`+5000ms 状态推进（主侧注释即引此 addr） | **已实装可用**：`MapGroundItems.cs` 404 行（状态机 `:48`、`TryInsert :225`、`SlotCount=300 :64`）；宿主 `TickGroundItems :224` 由 `:4796` 每 1s 驱动；落地 `:3512`、拾取 `:3247` 已接 | 仅 `OwnerRefClearer` 宿主未注入（`:110`，调用点 `:400` 恒 null ⇒ Owner +1912 引用不清）；`GameServerHost.cs:129`/`:4814` 自述原版节拍未取证 | P2 |
| 死亡 / 经验 / 归属 | `0x14007E710` shard_004 / 26 行 `lua_setglobal("gObjMonsterDie")`；`0x14007DE10` / 26 行 `"gObjMonsterDieGiveItem"`；`0x14007E200`/`0x14007F010` 为 TopHitDamageUserCustom/Party 注册。实现体被函数指针表隐藏（`sub_14013D570` 闭包），具体 addr `待证` | **未实装**：`CombatPipeline.MitigationEnabled=false`（`GameServerHost.cs:788`），死亡帧/经验/掉落均无；`LuaHook` 有 `MonsterDie` 登记但无生产触发（`04b` #10，未复核） | 死亡入口、TopHit 归属、经验结算、掉落生成（掉落入 `MapGroundItems`） | P0 |
| 天气 / 时间 | 19,496 函数 strings 扫描 **零 `Weather` 命中**；唯一时间相关为 `0x1402090C0` shard_010 / 202 行 `[CommandStartEvent] ... eventTime:%d,invacionID:%d`（活动事件，不归本册） | **原版亦无（高置信）**：主侧无天气实现，不构成缺口 | 无；若后续发现地图昼夜/天气串再立 | P3（非缺口） |
| NPC 服务 / 对话 | `0x1403EBE70` shard_016 / 984 行：`BridgeFunction_OnNpcTalk` + `CNpcTalk::NpcMapple/NpcDavid/NpcChaosCardMaster`；`0x1403EDC30` 302 行 `CGNpcTalkRecv`；`0x1403EE300` 163 行 `TabChangeRecv`；`0x1403EE6C0` 176 行 `CloseRecv` | **未实装**：GS 无 NpcTalk 收包；仅有任务 NPC 传送（`0x1402B1880` 对应物在 E 册任务域）；`FeatureCatalog` planned | NPC 站立实体（依赖实体表）+ 三分派收包 + 五个服务员菜单；**先实体后对话** | P1 |
| 地图碰撞 / 移动 | 移动/碰撞族；主侧 `MapMoveEngine.cs` 724 行（`ObjectTypeUser/Bot` `:127/:130`，`RegenOk` 四阶段）、`MapCollisionTables.cs` | **已实装已接线（仅玩家）**：走门/传送/落点 50 次重试、`MapMoveEngine.TickAll` 100ms（`GameServerHost.cs:4853` 常量/`:4867` 驱动） | 怪物/NPC 不进入移动引擎；`MoveAction`/路径广播缺 | P3（玩家侧不需重做） |

---

## 二、Top 缺口

### P0-1 · 实体表多态化（L4 唯一根因）

- **缺什么**：非会话实体槽。当前 `GameObjectTable` 是「会话槽缓存」而非对象表：`GetUser` 先 `TryGetSession`，`GameObject` 构造要求 `ClientSession`。没有 `ObjectType=2/3`，没有 20000 怪槽的分配/回收/复用。
- **原版**：`0x1403C5F30` shard_015（98 行，`Max Monster Exeded count:%d`）：20000 上限 → 扫 20000×624B 空闲表 → 10s 复用冷却 → 写 `+24=1`；通用索引 `0x658F`=25999。
- **主侧**：`GameObjectTable.cs:62/85`、`GameObject.cs:492`、`ClientListener.cs:99`。
- **依赖**：无（其余三包全部依赖它）。
- **最小验收**：脚本/自检可 `AddMonster(class,map,x,y)` 得到 index∈[0,19999] 的实体（2026-10-24 施工订正：原写 >20000，与已取证的 OBJECT_MONSTER_RANGE 相反）；`GetUser(index)` 返回非 null；视口 `PopulateNearby` 能看到它；删除后槽可复用且 `+24` 状态归零。

### P0-2 · MonsterSetBase 装载 + 每图再生

- **缺什么**：表模型、XML 装载、每图 regen 计时（RegenTime/MaxRegenTime/RegenType/DieRegen）、死亡后补位。主侧连数据文件都没有。
- **原版**：`0x1403D9F60` shard_015（1999 行，`MonsterSetBase`，`fopen rb` + XML walker）；`0x1403EF9A0` shard_016（1271 行，`DSFMonsterRegen`，`Monter Regen [%d][%d,%d]`）。
- **主侧**：无落点（`find` 无 `*monster*`/`*regen*`；`04b` #2 只给字段名）。
- **依赖**：P0-1。
- **最小验收**：装载 1 张图的 1 个刷新组（如 5 只同 Class），服务启动后实体数=5；全灭后 `DieRegen` 秒内补满；`Reload` 不泄漏槽。

### P0-3 · 怪物对象 tick + 最小 AI 状态机

- **缺什么**：对象主循环里对 Type=2 的 100ms 档调度；Idle→SearchEnemy→Chase→Attack→Return 五态与攻击/移动广播。**不要求**复刻 61 个 AI 分支。
- **原版**：`0x1403C8620` shard_015（1394 行，`gObjMonsterProcess`，三字段节拍门 + Class switch）；`0x1403CAFE0`（736 行，`gObjMonsterBaseAct`）；`0x1403C7150`（296 行，`gObjMonsterStateProc`，`Code Unk`）。
- **主侧**：无；`EventLoop.cs:520 AiTierIntervalMs=100` 是现成节拍常量但 `EventLoop` 零调用者（全 src 无 `new EventLoop`）。
- **依赖**：P0-1；移动广播复用 `Viewport.cs`。
- **最小验收**：1 只怪在 15 格内锁定玩家，追至攻击距离并每 N ms 出一次攻击帧；玩家出视野后 10s 回出生点；服务端 tick 计数可观测。

### P0-4 · 死亡 → 经验 → 掉落 → 任务计数

- **缺什么**：死亡入口（HP≤0）、TopHitDamage 归属（个人/队伍/Custom）、经验结算与升级落存档、掉落生成并写入 `MapGroundItems`、击杀任务计数。
- **原版**：`gObjMonsterDie` / `gObjMonsterDieGiveItem` 的 Lua 注册 `0x14007E710`、`0x14007DE10`（各 26 行，shard_004）；TopHit 族注册 `0x14007E200`/`0x14007F010`；实现体 addr `待证`（注册函数只压入函数指针表，目标疑由 `0x14002E120` 的 API 名表关联）。
- **主侧**：`GameServerHost.cs:788`（战斗管线关闭）、`:1057`（仅门序/解析/归一化）；`MapGroundItems.TryInsert :225` 可复用；`QuestObjectiveHooks` 零生产调用（`00-任务说明` §3，未复核）。
- **依赖**：P0-1、P0-2、P0-3；经验曲线归 E 册。
- **最小验收**：杀死 1 只怪 → 客户端收到 Die 帧；角色 Exp 增加且重登不丢；按掉落表落入地面槽并可拾取；任务「杀 N 只」计数 +1。

### P1-1 · 视口扩展到怪物/NPC（不是重写）

- **缺什么**：`TickViewports` 候选集从 `SessionIds` 扩到实体表全量；怪物出现/移动/消失帧；`NonPlayerCap=50` 生效。
- **原版**：`0x14006ABC0`（`gObjViewportListCreate` 注册）、`0x14006A860`（`gObjSetViewport`）、`0x1404B2C40`（Union ViewPort 越界日志）。
- **主侧**：`Viewport.cs:934/1364`、`GameServerHost.cs:4816`（已接线，只需换候选源）。
- **依赖**：P0-1。
- **最小验收**：怪物进入 15 格 → 玩家收到 appear；移动 → move 帧；离开 → destroy；50 个非玩家上限不被突破。

### P1-2 · NPC 站立实体 + NpcTalk 三分派

- **缺什么**：NPC 实体（Type=3，可无 AI）；`CGNpcTalkRecv/TabChangeRecv/CloseRecv` 三收包与五个服务员菜单。
- **原版**：`0x1403EBE70`（984 行，`BridgeFunction_OnNpcTalk`、NpcMapple/David/ChaosCardMaster）、`0x1403EDC30`（302 行）、`0x1403EE300`（163 行）、`0x1403EE6C0`（176 行）。
- **主侧**：无落点；`04b` #4 已登记。
- **依赖**：P1-1（NPC 要能被看见）。
- **最小验收**：点击 NPC 收到对话窗；切页/关闭不崩；至少 1 个功能菜单（如仓库/商店）走通到既有业务 handler。

### P2-1 · 地面物品 Owner 引用清理

- **缺什么**：宿主注入 `OwnerRefClearer`，在 tick 超时/释放时清 Owner 对象 `+1912` 引用。
- **原版**：`0x1403AF750`（80 行，`GetTickCount` +5000ms）。
- **主侧**：`MapGroundItems.cs:110`（委托未赋值）、`:400`（恒 null）。
- **依赖**：无（玩家侧即可受益）。
- **最小验收**：物品过期/被拾取后 Owner 的 `+1912` 槽归 -1，重复拾取不产生幽灵引用；自检断言。

---

## 三、最小可玩闭环（4 个施工包）

> 目标：**能刷怪、能打死、能掉东西、能给经验、任务能计数**。四包串行，L4-a 是硬前置。

| 包 | 内容 | 原版锚点 | 主侧落点 | 验收 |
|---|---|---|---|---|
| **L4-a 实体表/tick** | 非会话实体槽（20000 怪 + NPC）、Type 2/3、Add/Delete/复用、对象主循环 100ms 档 | `0x1403C5F30`（20000 上限/624B/10s 冷却）、`0x1403C8620`（每对象节拍门） | `GameObjectTable.cs`（改 key 为实体索引）、`GameObject.cs`（去 `ClientSession` 硬依赖）、新增 `MonsterWorld/EntityTable.cs`；宿主 1s/100ms 循环 | 自检：Add 一只怪 → GetUser 非 null → 视口可见 → Delete 后槽复用 |
| **L4-b 刷怪/AI** | MonsterSetBase 装载、每图 regen、Idle/Search/Chase/Attack/Return 五态、移动广播 | `0x1403D9F60`（1999 行）、`0x1403EF9A0`（1271 行）、`0x1403CAFE0`（736 行）、`0x1403C7150`（296 行） | 新增 `MonsterWorld/MonsterSetBaseLoader.cs`、`MonsterRegen.cs`、`MonsterAi.cs`；数据 `Data/MonsterSetBase.*` | 进图见 5 只怪；全灭后按 DieRegen 补满；怪能追打玩家 |
| **L4-c 掉落/经验/死亡** | HP≤0 死亡入口、TopHit 归属、经验结算落存档、掉落写地面、任务计数 | `gObjMonsterDie`/`DieGiveItem` 注册 `0x14007E710`/`0x14007DE10`；TopHit `0x14007E200`/`0x14007F010`（实现体 `待证`） | `CombatPipeline` 死亡出口（`GameServerHost.cs:1057` 之后）、`MapGroundItems.TryInsert :225`、角色存档链、`QuestObjectiveHooks` 接生产调用 | 杀 1 只 → Die 帧 + Exp + 地面物 + 任务 +1；重登 Exp 不丢 |
| **L4-d 视口/NPC** | 视口候选扩全实体、怪物/NPC appear/move/destroy、NPC 站立与 NpcTalk 三收包 | `0x14006ABC0`/`0x14006A860`（视口注册）、`0x1403EBE70`（984 行）、`0x1403EDC30`/`0x1403EE300`/`0x1403EE6C0` | `Viewport.cs`（候选源 + 怪物序列化）、`GameServerHost.TickViewports :4816`、新增 `NpcTalk` handler | 怪物在客户端可见移动；点 NPC 开对话/切页/关闭 |

依赖顺序：`L4-a → L4-b → L4-c`，`L4-d` 与 `L4-b` 并行但验收依赖 L4-a。经验曲线与伤害公式本身归 E 册，本闭环只要求「有结算出口」。

---

## 四、已完成 / 已接线（避免夸大缺口）

| 能力 | 证据 | 判定 |
|---|---|---|
| 玩家对象包装器 + 26000 索引空间 | `GameObjectTable.cs:62 MaxIndex=25999`、`:85 GetUser`、`GameObject.cs` 998 行属性镜像 | 已实装（仅玩家） |
| 视口引擎 + 1s tick | `Viewport.cs` 1440 行（`Tick :934`、`PopulateNearby :1364`、`FlushRemovals :882`、`FlushPlayerAppearances :1229`）；`GameServerHost.cs:4816` 已接线 | 已实装可用（候选=活会话） |
| 地面物品状态机 + tick/落地/拾取 | `MapGroundItems.cs` 404 行（`:48` 状态机、`:225` 插入）；`GameServerHost.cs:224 TickGroundItems`、`:4796` 驱动、`:3512` 落地、`:3247` 拾取 | 已实装可用；仅 Owner 清理桩未接 |
| 玩家移动/碰撞/走门/RegenOk | `MapMoveEngine.cs` 724 行、`MapCollisionTables.cs`；`GameServerHost.cs:4853` 100ms 握手 tick、`:4867` 驱动 | 已实装可用（仅玩家） |
| 角色存档链 | 任务说明 §3（10-24 轮），本册未复核 | 已实装（未复核） |
| 后台循环防停摆 | `GameServerHost.cs:4794/4867` `BackgroundTickGuard`；`:4936` 三类循环说明 | 已实装 |
| `EventLoop` 骨架 | `EventLoop.cs` 804 行、`AiTierIntervalMs=100 :520`；全 src 无 `new EventLoop` | **已实装未接线**（正是 L4-a 可复用的节拍器） |

---

## 五、新发现 / 推翻旧结论 / 待证

### 新发现（本轮一手）

1. **`0x14002E120` 不是「对象/怪物主处理」**：伪码 8,068 行、1,256 个 `gObj*` API 名变量（`aGobjAllLogOut`/`aGobjDel`/`aGobjFind`/`aGobjCalcDistance`…）为主体；实测 **`GetTickCount()` 调用 0 次、`n0x658F` 槽访问 0 次、`switch` 仅 1 处**，更像 Lua API 名/描述表构建（真正的 `lua_setglobal` 在 26 行小注册函数里，如 `0x14007E710`）。审计 §四 #1 的「对象/怪物主处理」标签是**误判**；`04b` 称该函数含 regen 字段串也不成立（索引 strings 仅 3 条，唯一相关是 `MAX_OBJECT_MONSTER`）。⇒ 不能用它的 8,068 行证明「原版 AI 深」，真正的对象 tick 是 `0x1403C8620`（1,394 行，21 处 `GetTickCount`）。
2. **`0x1403D9F60` 是 MonsterSetBase 数据装载器**（`fopen rb` + XML walker + `MonsterSetBase` 节），不是 AI；与审计「`Error - %s file load failed` 巨函数=装载器」的注脚一致，但域聚类把它算进「怪物AI世界」需订正。
3. **天气在 S21 原版大概率不存在**：19,496 函数 strings 扫描零 `Weather`；唯一时间串是 `0x1402090C0` 的活动 `eventTime`。支持 `04b` §七 的低置信结论，天气不应立为缺口。
4. **实体表并非从零**：`SlotMaxIndex=25999`、包装器缓存、视口 `NonPlayerCap=50`、`MapMoveEngine.ObjectTypeBot=6` 都已在，说明原作者预留了多类型；L4 的工程量集中在「去会话耦合」而非「新建对象系统」。

### 推翻 / 修正旧结论

| 旧结论 | 本轮判定 |
|---|---|
| `00-总览` L4「整层未建 ❌」 | **部分过期**：视口/地面/移动/碰撞已实装接线；生产+消费未建、实体半张表 |
| `C-审计` #1 `0x14002E120` = 对象/怪物主处理 | **推翻**：是 `gObj*` API 名表构建；无 tick 调用、无对象槽访问 |
| `04b` #2 引 `shard_002@0x14002E120` 作 regen 字段串全集 | **推翻**：该函数仅 3 串，无 regen 字段；MonsterSetBase 在 `0x1403D9F60` |
| `04b` #9「地面物品 OwnerRefClearer 留桩」 | **已复核成立**：`MapGroundItems.cs:110` 委托未注入，`:400` 恒 null |
| `04b` #10「LuaHook 有登记无生产调用」 | 未复核（本册未展开 LuaHook） |
| `00-任务说明` §3「EventLoop 零生产调用者」 | **已复核成立**：全 src 无 `new EventLoop` |

### 待证

1. `gObjMonsterDie` / `gObjMonsterDieGiveItem` 的**实现体地址**：注册函数只把函数指针表压成 closure（`sub_14013D570`），目标疑由 `0x14002E120` 的 1,256 项 API 名表关联；需追 `0x14002E120` 调用点或注册表数据。
2. 20000 空闲表的 **624B stride** 是描述符还是对象本体；对象本体按 `0x658F` 索引的另一数组基址未取证。
3. Monster regen 的**驱动节拍**：`0x1403EF9A0` 正文无 `GetTickCount` 命中，可能由外部主循环调用；主侧 `GameServerHost.cs:129`/`:4814` 自述原版节拍未取证。
4. 怪物/NPC 的**视口出现帧布局**：主侧 `Viewport.BuildPlayerAppearFrame :987` 仅玩家，怪物 appear 的 opcode/字段未取证。
5. `0x1403C8620` 中 `p[148]/[149]/[150]` 三字段的精确语义（当前仅知「节拍门 = now-last >= a+b」）。

---

*本册只读完成；未修改任何 `.cs`/`.py`/既有 `.md`。*

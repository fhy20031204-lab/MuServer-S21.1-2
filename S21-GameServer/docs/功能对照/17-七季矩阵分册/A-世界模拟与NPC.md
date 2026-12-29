# A 册 · 世界模拟与 NPC（七季矩阵）

> 口径：`00-矩阵口径.md`。S21 原版/主侧直接引用 `GS-功能面补完-2026-10-24/B-世界模拟与怪物NPC.md` 与 `A-协议入口与系统码族.md`，不重挖。
> 本册 8 行 A1~A8；`IGCN-Chat` 全部 `—`。

## 〇、一句话结论

**七季里 S16-Legend 的世界模拟运行时最完整（8/8 行 `●`），是 C++ 首选蓝本；C# 首选 MuEmu-CS（`Monster`+`MonsterIA`+`MonstersMng` 一条链最短、最像 S21 的对象包装器）。** S9.5/S12/S13 均为 7`●`，共同短板在 NPC 对话的页签/关闭入口（S9.5/S12 只有 `NpcTalk()` 业务分派，S13 有 Talk/Close 但无独立 TabChange）；三季的刷怪、AI、死亡/掉落、地面物品 owner/时限均已闭环。

---

## 一、矩阵表

| 行ID | 功能（P0/P1） | S21原版 | 主侧重写 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat | 最佳蓝本 | 缺口/说明 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| A1 | 实体表/对象槽（怪物/NPC 20,000、Type 2/3、Add/Delete/复用） | `●`(B册 0x1403C5F30/98行, 20000槽/10s复用) | `◐`(GameObjectTable.cs:85 仅活会话; GameObject.cs:492 仅TypeUser) | `●` S9.5:user.cpp:3651 `gObjAddMonster` | `●` S12:user.cpp:3783 | `●` S13:Monster.cpp:874; MonsterManager.cpp:281 | `●` S16:ObjectManager.cpp:246 `new Monster`; MonsterManager.cpp:569 | `●` MuEmu:Monsters/Monster.cs:25; MonstersMng.cs:18 | `●` OpenMU:GameLogic/NPC/Monster.cs:53; MapInitializer.cs:191 | — | S16 `ObjectManager.cpp:246` + `MonsterManager.cpp:569` | C++ 均为固定 `gObj` 表；MuEmu/OpenMU 为 List/对象池，无 20k 固定槽，移植需适配索引语义 |
| A2 | 刷怪/再生表（MonsterSetBase、RegenTime/MaxRegenTime/RegenType/DieRegen） | `●`(B册 0x1403D9F60/1999行; 0x1403EF9A0/1271行) | `○`(MonsterSetBase/regen 数据文件, 0hit; B册 P0-2) | `●` S9.5:MonsterSetBase.cpp:155 `LoadSetBase`; user.cpp:3390 RegenTime | `●` S12:GameMain.cpp:675; user.cpp:3472 | `●` S13:Monster.cpp:305; MonsterManager.cpp:281 | `●` S16:MonsterManager.cpp:569/913/979; Monster.cpp:231 Respawn | `●` MuEmu:Monsters/MonsterBase.cs:70/84; MonstersMng.cs:147; Monster.cs:273 | `●` OpenMU:DataModel/Configuration/MonsterSpawnArea.cs; MapInitializer.cs:186; GameMap.cs:241/250 | — | S16 `MonsterManager.cpp`（模板/刷新点/Respawn 三表） | S21 原版 `DieRegen/RegenType` 三字段在 C++ 季均落在 `gObj` 字段；MuEmu/OpenMU 用对象状态+计时器，语义可对齐 |
| A3 | 怪物 AI/tick（状态机、索敌、追击、攻击、巡逻、100ms 节拍） | `●`(B册 0x1403C8620/1394行; 0x1403CAFE0/736行) | `○`(对象tick/AI, 0hit; EventLoop.cs:520 零实例) | `●` S9.5:gObjMonster.cpp:1625; user.cpp:689 主循环调用 | `●` S12:gObjMonster.cpp:1710; user.cpp:706 | `●` S13:MonsterAI.cpp:41/85/148/169/180 | `●` S16:MonsterAI.cpp:26/31/36; Monster.cpp:221 PathFindToMove | `●` MuEmu:Monsters/Monster.cs:339/448; MonsterIA.cs:42/100 | `●` OpenMU:MapInitializer.cs:191 `BasicMonsterIntelligence`; INpcIntelligence.cs:13 | — | S16 `MonsterAI.cpp` + `MonsterMovement.cpp`（移动/允许/追击分离） | S9.5/S12 是单体 `gObjMonsterProcess` + TMonsterAI 自动机；S13/S16 模块化更好搬 |
| A4 | 死亡→经验→掉落→任务计数（TopHit 归属、Exp、Drop、任务 +1） | `●`(B册 0x14007E710/0x14007DE10 注册; 实现体待证) | `○`(MonsterDie/Exp/Drop, 0hit; CombatPipeline 关) | `●` S9.5:gObjMonster.cpp:1500; QuestExpProgMng.cpp:1022 | `●` S12:gObjMonster.cpp:1582; QuestExpProgMng.cpp:1031 | `●` S13:Monster.cpp:59; QuestWorldObjective.cpp:448 | `●` S16:MonsterAggro.cpp:70/138; :149/154 任务钩子 | `●` MuEmu:Monsters/Monster.cs:563/569/620/656 | `●` OpenMU:GameLogic/NPC/Monster.cs:338 OnDeathAsync; AttackableExtensions.cs:601 | — | S16 `MonsterAggro.cpp`（KillExperience/DropItem/Quest 三出口同文件） | S21 原版实现体地址仍待证（B册 待证#1）；C++ 季均为击杀者/队伍归属后直接结算 |
| A5 | 视口怪物/NPC（appear/move/destroy、NonPlayerCap=50） | `●`(B册 0x14006A860/0x14006ABC0; 0x1404B2C40) | `◐`(Viewport.cs:934/1364; NonPlayerCap=50 :129；候选集仅活会话) | `●` S9.5:user.cpp:354/892; gObjMonster.cpp:174 | `●` S12:user.cpp:371/909; gObjMonster.cpp:185 | `●` S13:User.cpp:2053/2126/2193 | `●` S16:ObjectViewport.cpp:23/102; Monster.cpp:246 | `●` MuEmu:SubSystem.cs:492 `PlayerMonsViewport` | `●` OpenMU:BucketAreaOfInterestManager.cs:93; GameMap.cs:134 | — | S16 `ObjectViewport.cpp` | 无季精确等于 50：S9.5/S12 是 75，S16/OpenMU 用 AOI/Bucket；S21 的 50 上限需自留 |
| A6 | NPC 站立实体 + 对话/菜单（NpcTalk/TabChange/Close、五个服务员菜单） | `●`(B册 0x1403EBE70/0x1403EDC30/0x1403EE300/0x1403EE6C0) | `○`(0x30/0x29/0x31, GameServerHost.cs:1105 穿透) | `◐` S9.5:NpcTalk.cpp:32/739/1773; `CGNpcTalkRecv/TabChange/CloseRecv` 0hit | `◐` S12:NpcTalk.cpp:31/775/1823; 同上 0hit | `◐` S13:NpcTalk.cpp:1191 Recv/1273 Close/836+1092 菜单; `TabChange` 0hit | `●` S16:NpcHandler.cpp:9 `npc_talk_data[]`; :25-28 分派 | `●` MuEmu:GameServices.cs:875 CTalk/927 Shop/934 Warehouse/966 NPCWindow; :233 CCloseWindow | `●` OpenMU:GameServer/MessageHandler/TalkNpcHandlerPlugInBase.cs:15/34; TalkNpcAction | — | S16 `NpcHandler.cpp`（数据表驱动的 NPC 分派） | S9.5/S12 只有打开对话的业务函数，0x29 页签/0x31 关闭无独立入口；S13 Talk/Close 有、TabChange 缺；S21 需三码齐全 |
| A7 | 地面物品 owner/时限（OwnerRefClearer、5000ms 状态推进、墓碑） | `●`(B册 0x1403AF750/80行, 5000ms) | `◐`(MapGroundItems.cs:48/225; OwnerRef :110 未注入) | `●` S9.5:MapClass.cpp:334/389 m_UserIndex; :463 m_Time; :509 拾取门 | `●` S12:MapClass.cpp:429/486/561/642 | `●` S13:Map.cpp:332/472/523 | `●` S16:WorldItem.h:20 State; WorldItem.cpp:16/110/137 | `●` MuEmu:MapInfo.cs:338/348/349/56（120s 有效/60s owner） | `●` OpenMU:DroppedItem.cs:17/69/91（10s owner 优先+定时移除） | — | S16 `WorldItem.cpp` / MuEmu `MapInfo.cs:338` | “墓碑”未在七季检索到对应实现；S21 的 OwnerRefClearer 语义可由 S16 `WorldItem::SetOwner(nullptr)` / MuEmu `OwnedTime` 替代 |
| A8 | 地图碰撞/移动（玩家侧已通；怪物/NPC 未接） | `●`(B册 移动/碰撞族) | `◐`(MapMoveEngine.cs 724行; 仅玩家) | `●` S9.5:gObjMonster.cpp:918/948 GetAttr | `●` S12:gObjMonster.cpp:974/1004 | `●` S13:MonsterAI.cpp:180/206; User.cpp:3726 | `●` S16:MonsterAI.cpp:36 MoveAllowed; MonsterMovement.cpp:110/124 | `●` MuEmu:Monsters/Monster.cs:448/453/486 | `●` OpenMU:GameMap.cs:232 MoveAsync; BucketAreaOfInterestManager.cs:93 | — | S16 `MonsterMovement.cpp` | C++ 季怪物与玩家共用 `MapClass::GetAttr`/移动引擎；S21 只需把怪物接入既有 `MapMoveEngine` |

**证据路径缩写表**

| 缩写 | 绝对路径 |
|---|---|
| S9.5 | `E:/IGCN S21/IGCN-S9.5-完整版/zSources/GameServer` |
| S12 | `E:/IGCN S21/Sources S12/GameServer/GameServer` |
| S13 | `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer` |
| S16 | `E:/IGCN S21/参考-S16-Legend/Game` |
| MuEmu | `E:/IGCN S21/参考-MuEmu-CS/MuEmu` |
| OpenMU | `E:/IGCN S21/参考-OpenMU/src` |
| B册 | `_功能面对照/game/GS-功能面补完-2026-10-24/B-世界模拟与怪物NPC.md` |

> `●` 计数：S9.5=7、S12=7、S13=7、S16=8、MuEmu-CS=8、OpenMU=8（A6 的 `◐` 是 S9.5/S12/S13 唯一缺口；MuEmu/OpenMU 的 A1 用 List/对象池，按职责仍记 `●`）。

---

## 二、最佳蓝本 Top 3

### Top1 · S16-Legend（C++ 首选，8/8 `●`）

**为什么**：唯一把“实体表 / 刷怪表 / AI / 死亡结算 / 视口 / NPC 对话 / 地面物品 / 移动”拆成独立运行时的 C++ 季，且 20k 对象槽与 `gObj` 索引语义最接近 S21 原版；`Monster`/`MonsterAI`/`WorldItem` 三层可直接映射到主侧 `MonsterWorld` 计划。

- `Game/MonsterManager.cpp:569/913/979`：模板、刷新点、`SpawnMonsters()` 三段式，正好补主侧 P0-2 的表模型+每图再生。
- `Game/Monster.cpp:221/231` + `Game/MonsterAI.cpp:26/36`：`PathFindToMove`/`Respawn`/`MoveAllowed`，是最小 Idle→Chase→Attack 状态机的现成骨架。
- `Game/MonsterAggro.cpp:70/138/149`：`KillExperience`/`DropItem`/任务钩子同文件，补 P0-4 的 TopHit→Exp→Drop→Quest 链。
- `Game/NpcHandler.cpp:9` + `Game/WorldItem.cpp:110/137`：数据表驱动 NPC 分派与 owner/loot-time 状态机，分别补 P1-2、P2-1。

### Top2 · MuEmu-CS（C# 首选，8/8 `●`）

**为什么**：代码量最小、没有插件/异步框架的额外抽象，`Monster` 一个类就把状态机、寻路、死亡、经验、掉落、任务回调串完，最适合直接翻译成 S21 的 `GameObject` 子类。

- `MuEmu/Monsters/Monster.cs:273/448/563/656`：`TryRegen`/`PathFinding`/`SDiePlayer`/`Quests.OnMonsterDie`+掉落，一条链覆盖 A2~A4。
- `MuEmu/Monsters/MonstersMng.cs:18/147` + `MonsterBase.cs:70/84`：`MonsterSet`/`MonsterSpot` 表结构与 `MonsterSetBase` 同构，装载器最短。
- `MuEmu/Resources/Map/MapInfo.cs:338/348/349/56`：地面物品 120s 有效、60s owner 优先，正好对应 A7 的 owner/时限；比 S21 的 `OwnerRefClearer` 桩更完整。

### Top3 · S13（C++ 备选，7/8 `●`）

**为什么**：类化程度最高（`CMonsterManager`/`CMonsterAI`/`CNpcTalk`/`CItemManager`/`CViewport`），命名与职责最接近 S21 主侧的 Manager 风格；刷怪、AI、死亡、地面物品、移动均闭环，只差独立 TabChange。

- `GameServer/MonsterManager.cpp:281` + `Monster.cpp:305`：`AddMonster` 与 `RegenTime` 落点清晰，可直接对照 `MonsterSetBase` 字段。
- `GameServer/MonsterAI.cpp:41/85/148/169`：状态消息、AI 单元切换、移动节拍三段式，比 S9.5 单体函数好切。
- `GameServer/NpcTalk.cpp:1191/1273` + `Map.cpp:332/472/523`：NPC 开/关与地面物品 owner/时限均已实现，可作 A6/A7 的次选。

> OpenMU 未进 Top3：它的 `DroppedItem`（10s owner 优先 + timer）和 `TalkNpcHandlerPlugIn` 很完整，但 async/PlugIn/DataModel 架构离 S21 现有宿主最远，适合抄语义而非抄结构。

---

## 三、仍待证

1. **S9.5/S12 A6**：`CGNpcTalkRecv/TabChange/CloseRecv` 全季 0 hit，只有 `NpcTalk()` 业务分派（S9.5:`NpcTalk.cpp:32`，S12:`NpcTalk.cpp:31`）。需确认客户端 0x29 页签/0x31 关闭是否走通用窗口关闭；若不走，则 A6 只能算“打开对话 + 菜单”，页签/关闭要自建。
2. **S13 A6**：`TabChange` 全季 0 hit，`CGNpcTalkRecv` 只读 NPC index/距离后调 `NpcTalk()`；需确认页签是否由 `NpcTalk()` 内部按 NPC 状态切换，还是 0x29 在 S13 协议中另有入口。
3. **S21 原版 A4**：`gObjMonsterDie`/`gObjMonsterDieGiveItem` 仅见 Lua 注册（`0x14007E710`/`0x14007DE10`），实现体地址仍 `待证`（B册 待证#1）；TopHit 归属的具体函数指针未取证。
4. **A7 “墓碑”**：七季均未检索到 tombstone/墓碑实现；需明确 S21 的“墓碑”是指死亡掉落标记、物品消失动画还是独立对象。S16 `WorldItem` 只有 State/owner/loot-time，MuEmu 只有 valid/owned 两个时间。
5. **A1 索引语义**：MuEmu/OpenMU 无 20,000 固定槽与 Type 2/3 字段；若主侧要求 `index>20000` 的怪物索引与 `GetUser(index)` 兼容，移植时需加一层索引适配（或保留 S16 的固定对象容器）。
6. **A5 上限**：S21 的 `NonPlayerCap=50` 在七季无精确对应（S9.5/S12 为 75，S16/OpenMU 为 AOI/Bucket），上限值需按 S21 客户端实测另定。

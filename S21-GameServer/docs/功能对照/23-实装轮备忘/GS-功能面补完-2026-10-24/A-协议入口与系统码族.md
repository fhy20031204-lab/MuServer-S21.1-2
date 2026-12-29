# A · GS 客户端协议入口与系统码族（2026-10-24）

- 面：`GameServerHost.OnClientFrameReceived`（`GameServerHost.cs:922`）及其 if-family 链覆盖不到的客户端码族。
- 真值：`ida_pseudo/GameServer_pseudo/shard_*.json`（只信伪码正文）。
- 主侧：`S21-GameServer/src`（2026-10-24 HEAD，仅此树；未引用 `S21/ServerSource`）。
- 只读研究：未改任何 `.cs/.py/.md`。
- 方法：用 `gs_fn.py` 抽出分派器 `sub_1404162C0`（shard_016，**136 个外层 `case N`** + default）与名映射器 `sub_140280270`（shard_012，136 个外层 case + 子码 switch），按 `case` 值逐一回填；再回到每个 handler 正文读门序/读写/回帧。计数可复跑（外层 case 136，无 case 码 120）。

---

## 1. 一句话结论

S21 的客户端协议入口在 HEAD 上不是"整族缺失"，而是三层叠加：

1. **17 个码是"原版有真 handler、主侧整码没有"**：`0x18 0x1C 0x29 0x30 0x31 0x35 0xA9 0xB7 0xB9 0xBC 0xBE 0xCD 0xF4 0xF6 0xF8 0xFB 0xFD`，全部落 `GameServerHost.cs:1105` 的穿透丢弃；
2. **4 个码只缺某几支**：`0xD0`（7 个真子码全缺，含开箱 `0xF2`；05/06 原版空 return）、`0x7E/01`（主树）、`0xD1`（Kanturu sub0/sub1，现被当吞码）、`0xEB`（公会 sub1，现被当吞码）；
3. **23 个码是假缺口**：`0xBD 0xFC` + `0xB2/B3/B4/B5` + `0x3F/0x89/0x96/0x98/0xAB/0xAC` + 11 个无外层 case 的幽灵头，原版本身就是空 case / 仅日志 / 无 case，主侧穿透即忠实。

**P0 为零**（进世界/存档/对象交互不被本面阻断）。P1 集中在 **NPC 对话三码（0x30/0x29/0x31）** 与 **0x1C 传送**；这两组的"回帧侧零件"在主侧已备好（`MapMoveEngine.BuildTeleportSend`、`LuaHook.NpcTalk`、`QuestObjectiveHooks.NotifyNpcTalk`），只差请求入口与 NPC 实体。

---

## 2. 覆盖表

口径：head 一律为**内码（= 原版分发器 case 值）**；wire 源按 `ClientCodeRemap.Map` 反查（下标 = wire，值 = 内码）。状态取 00 说明的五档。优先级 P0 阻断进世界/存档/对象交互 · P1 核心玩法 · P2 内容运营 · P3 加固观测。

### 2.1 真缺口·整码（17）

| head | wire 源 | 原版证据（case / addr / shard / 行数 / 关键串） | 主侧状态 | 主侧 file:line | 缺口 | 优先级 | 置信度 |
|---|---|---|---|---|---|---|---|
| `0x18` | 0x18, 0x42 | case 24 → `sub_14041C490` shard_016 78 行；名映射器 "CGActionRecv" | 未实装 | `GameServerHost.cs:1105`（主侧自证 `IntegrationSelfTest.cs:163-169,237`） | 整码：动作/表情广播 | P2 | 高 |
| `0x1C` | 0x1C | case 28 → `sub_1403E3610` shard_016 207 行；名映射器 "CGTeleportRecv"；执行器 `sub_1403E3CA0` shard_016 47 行（串 `GCTeleportSend`） | 未实装（回帧侧已建模） | `GameServerHost.cs:1105`；`MapMoveEngine.cs:121,276`；回帧出口 `GameServerHost.cs:725` | 整码：过门/传送请求 | P1 | 高 |
| `0x29` | 0x29, 0xBD | case 41 → `sub_1403EE300` shard_016 163 行；串 `CNpcTalk::CGNpcTalkTabChangeRecv` | 未实装 | `GameServerHost.cs:1105`；钩子侧 `LuaHook.cs:130,202`；`QuestObjectiveHooks.cs:664` | 整码：NPC 对话页签切换 | P1 | 高 |
| `0x30` | 0x95 | case 48 → `sub_1403EDC30` shard_016 302 行；串 `CNpcTalk::CGNpcTalkRecv` | 未实装 | `GameServerHost.cs:1105`；`ClientListener.cs:99`（无 NPC 模型） | 整码：NPC 对话打开 | P1 | 高 |
| `0x31` | 0x54 | case 49 → `sub_1403EE6C0` shard_016 176 行；串 `CNpcTalk::CGNpcTalkCloseRecv` | 未实装 | `GameServerHost.cs:1105` | 整码：NPC/窗口关闭 | P1 | 高 |
| `0x35` | 0x35 | case 53 → `sub_1402448D0` shard_011 91 行；`sub_140244230` shard_011 225 行（串 `[ItemDecomposition] … Success!`） | 未实装 | `GameServerHost.cs:1105`；`Data/Item` 无分解表 | 整码：分解系统 | P2 | 高 |
| `0xA9` | 0xA9, 0xD3 | case 169 → `sub_14041C9E0` shard_016 107 行 + `sub_1404201B0` shard_016 52 行 | 未实装 | `GameServerHost.cs:1105` | 整码：容器间移动（背包/仓库/交易/混沌机/他人） | P2 | 中（语义部分待证） |
| `0xB7` | 0x34, 0xB7 | case 183 sub1/4 → `sub_1401B5790` shard_010 174 行 / `sub_1401B5AA0` shard_010 104 行 | 未实装 | `GameServerHost.cs:1105` | 整码（2 sub）：攻城武器使用/伤害 | P3 | 高 |
| `0xB9` | 0xB9 | case 185 sub2 → `sub_140421850` shard_016 27 行（回 36B 纹章） | 未实装 | `GameServerHost.cs:1105`；字段侧 `GuildProjection.cs:565-566` | 整码（1 sub）：城主公会纹章 | P3 | 高 |
| `0xBC` | 0xBC | case 188 sub0 → `sub_1403A1F90` shard_015 58 行（回 5B） | 未实装 | `GameServerHost.cs:1105` | 整码（1 sub，其余原版仅日志） | P3 | 高 |
| `0xBE` | 0xBE | case 190 → `sub_1402591B0` shard_011 125 行；串 `GMuHelperPlusReqSaveSettingRecv` | 未实装 | `GameServerHost.cs:1105` | 整码：MuHelper 设置保存 | P3 | 高 |
| `0xCD` | 0xCD | case 205 sub1/2/6/7/8 → `sub_1402CD650/720/750/850/9E0` shard_012（44/12/53/67/30 行）；串 `[BattleCore][GDBattleCoreReqGetReward]` | 未实装 | `GameServerHost.cs:1105` | 整码（5 sub）：BattleCore 奖励/取消 | P2 | 高 |
| `0xF4` | 0xF4 | case 244 sub16/17/20/28/30 → `sub_1402B82F0`(60) · `sub_1402FAB70`(34) · `sub_14024DF30`(122, `CGChatItemPublishRecv`) · `sub_14042FFA0`(76, `[QuestWindows]`) · `sub_140022D60`(86) | 未实装 | `GameServerHost.cs:1105`；`QuestWindowsManager.cs:8`（空壳） | 整码（5 sub）：物品发布/任务窗/3 未定名 | P2 | 高 |
| `0xF6` | 0xF6 | case 246：15 个真 handler + 8 个空 return；`sub_140430F30`(16, Ruud 5 槽/C1 1A F6 1C)、`sub_140430F80`(59)、`sub_140424310`(167, `GCQuestGuideReqCompleteMissionRecv`)、`sub_1402B0100`(98, `CGQuestGuideReqQuestExpRecv`) | 未实装 | `GameServerHost.cs:1105` | 整码（15 sub） | P2 | 高 |
| `0xF8` | 0xF8 | case 248：13 个真 handler + 0x3C 空；`sub_140362400/620/860/A90` shard_014（96/100/103/43）、`sub_14041F030`(144)、`sub_140196AA0` 簇(57)、`sub_1402B9590`(59, `[AcheronGuardianEvent]`) | 未实装 | `GameServerHost.cs:1105`；`EventLoop.cs:615` 零调用者 | 整码（13 sub） | P2 | 中（子域待证） |
| `0xFB` | 0xFB | case 251 → `sub_14041F320` shard_016 78 行（56B 上游中继） | 未实装 | `GameServerHost.cs:1105` | 整码 | P3 | 中（语义待证） |
| `0xFD` | 0xFD | case 253 → `sub_14041F4F0` shard_016 94 行（56B 上游中继） | 未实装 | `GameServerHost.cs:1105` | 整码 | P3 | 中（语义待证） |

### 2.1b 真缺口原版行为摘要（逐码：门序 / 读写 / 回帧 / 依赖）

| head | 门序与校验 | 读写 | 回帧（常量已解码） | 依赖对象/表 |
|---|---|---|---|---|
| 0x18 | `+24==3` · `+128∈{1,6}` · `+30≤0` · `+3432==0` | 读 帧[3] 动作、[4] 动作组、[6]/[7]；写 `obj+356`、`+536`、`+544`（0x80/81/82→640/897/1154） | 向 75 个视口成员各发 9B（`n2497=0x09C1`） | 视口表（已建模） |
| 0x1C | 五重门 + `+246` 的 4 个 gate 字节 ≥0x38；地图 45..50/98..109 查 `byte_144EA2B95`/`byte_144EA3D7D`；地图 112 坐标窗 20..48/106..140；帧[4]word≠0 → `sub_140361AB0`(IsInGate)；否则坐标 → `sub_1404A91F0`→`sub_140464860`→等级/金币门 | 读 帧[4..5] 门索引或 [6..7] 坐标；写落点/LastMove | `C3 0C 1C`（12B，`sub_1403E3CA0`）；地图 57/58 另发 `C1 06 D1 11` | Gate 表/MoveList、`MapMoveEngine`（已建模）、金币 |
| 0x29 | 五重门 + `[291]&3` + `([291]&0xFFC0)==0xC0` + `+130` + anti-dup + 同图 + 距离 ±5 + NPC idx≤0x31；帧[6] tab ≤ 脚本 tab 数 | 读 帧[4..5] NPC、帧[6] tab；写 `+403` | 无直接回帧；调 `sub_14045C320`（脚本刷新）；越界 → 消息 247 | NPC 实体 + NPC 脚本树 `i_72` |
| 0x30 | 五重门 + anti-dup（`Error Code 7` / `rev:6699662814`）+ 同图 + 距离 ±5（NPC 367 为 −10..+5）+ NPC idx≤0x31 + `sub_1403EBE70` 脚本门 | 读 帧[4..5] NPC、坐标、NPC class(+402)；写 `+400`、`+403`、`[291]=0xC1` | `C3 0C B2 00`（12B）+ `C1 06 53 07`（6B，[5]=`sub_1401B5070`） | NPC 实体 + 脚本表 + 视口 |
| 0x31 | 会话关闭态 + `[291]>>6` 窗口类型 | 读 `[291]`；写 `+1028`、`+403`、`+584`、`[291]` 低 16 位、`+4048` | 无 | 交易窗（已建模）＋ 内码 0x82 窗（待证）＋ NPC 窗（缺） |
| 0x31（case 6） | 分支调 `sub_1404BA090`（= 内码 0x82 族的窗关闭，wire 源 0xC0；语义待证） | 同上 | 无 | 内码 0x82 族对象（待证） |
| 0x35 | 五重门 + 槽 `(u8)(slot-12)≤0xE2` | 读 背包槽 `+1176+312*slot`、物品 `+6/+240/+244`；写消耗/结果 | `C1 0C 35 00`（12B，[7]=成功旗 + 两 dword） | 背包（已建模）+ 分解表（缺） |
| 0xA9 | 五重门；帧[3]≤1；帧[4]∈{0..5}；槽域按容器不同 | 读 背包 `+1176` / 仓库 `+1216` / 交易 `+1192` / 混沌机 `+1248` / 他人 `+1448`；写 `+244` 耐久 | `C1 10`（16B，`n4289=0x10C1`，含物品号/耐久/float+36） | 容器模型（仅背包有） |
| 0xB7 | `[1164]&3` + `([1164]&0xFFC0)==0xF00`（攻城武器窗）；目标 `type==3` 且 class 221/222 | 读 帧[4..5] 目标、帧[6] 武器位 1..4；`byte_1405CCBB0` 伤害区间 | 7B（`n53872577`）；sub4 走 `sub_1401B5AA0` | 攻城武器 NPC/怪物实体 + 攻城状态 |
| 0xB9 | 无门（27 行） | 读 帧[4..] 角色名；`sub_140291720` 查公会纹章 32B | `C1 24 B9 02` + 32B 纹章（36B） | 公会纹章（`GuildProjection.Mark` 字段在，投影未启用） |
| 0xBC | 五重门 + `[1164]&3` + `([1164]&0xFFC0)==0x300`（窗 12）；`+5696/+5360/+5192` 三旗 | 读 帧[4] | `C1 05 BC 00`（5B）；帧[4]==11 → `sub_1403A1AD0`（261 行） | 窗 12 业务对象（待证） |
| 0xBE | 五重门；狩猎区 idx<0x28、地图<0x63、min/max level、check position | 读 帧[3..] 设置；写 helper 设置 | 失败 → 消息 100；成功无直接回帧 | MuHelper 设置存储（缺） |
| 0xCD | 五重门（sub1 仅 `+128==1` 且帧[4]==0） | 读 帧[4..]；写无 | 多为 52B 中继 DS（`qword_144829228`）；sub6/7 打 `[BattleCore]` 日志 | BattleCore 事件状态（DS 侧） |
| 0xF4 | 各 sub 自门（0x16 只查 `dword_1444D4474` + 名字比对） | 0x16 写 `+4685/+4686/+4694`；0x20 读背包/价格 | `C1 0F F4 16`(15B) / C2 184B(0x20) / `C1 06 F4`(0x28) / `C1 18 F4`(24B,0x30)；未知 sub 静默（无 default 日志） | 聊天物品链接、QuestWindows、DS 中继 |
| 0xF6 | 各 sub 自门 | 0x1C 读 `obj+1904` 5 槽；0x51 校任务收集/等级/背包 | `C1 1A F6 1C`(26B) / `C1 07 A0`(0x31) / `C1 08 F6`(0x51) 等 | 任务引导 + Ruud 商店 + DS |
| 0xF8 | 0x1：`dword_1444D4A08` 开关 + 窗 `0x440` + 等级 `dword_1444D4A18` + 4 组计数 | 读 帧[4..]；写无 | `C1 06 F8 02`（6B，结果 1/3/5/6/8）+ 56B 中继 | 活动系统（EventLoop 零调用者） |
| 0xFB | 五重门 | 读 帧[5..]，拼 56B（玩家名 2×11B） | 上游中继（`sub_1404CA2E0`） | EXDS/DS 中继 |
| 0xFD | 五重门 | 读 帧，拼 56B（大块 + 名） | 上游中继 | EXDS/DS 中继 |

### 2.2 半成品 / 只缺某几支（4）

| head | wire 源 | 原版证据 | 主侧状态 | 主侧 file:line | 缺哪支 | 优先级 | 置信度 |
|---|---|---|---|---|---|---|---|
| `0xD0` | 0xD0 | case 208：sub 05/06 空 return；07 `sub_140422B80` · 08 `sub_140422ED0` · 09 `sub_1403EEAE0` · 0A `sub_1403EECE0` · 10 `sub_1403EEE30` · F0 `sub_140438050` · F2 `sub_14039BCD0`（shard_015 580 行，`CGOpenBoxRecv`） | 半成品（仅日志） | `GameServerHost.cs:2934-2944`；常量 `ItemFamilyProtocol.cs:87-93,210-212` | 7 个真子码全缺（05/06 原版空 return）；F2 开箱含反复制/个人商店影子/空间/上限校验 | P2（F2 优先） | 高 |
| `0x7E/01` | 0x7E | case 126 sub1 → `sub_14028DD50` shard_012 257 行（主树） | 半成品（sub5/7 已实装） | `GameServerHost.cs:1792-1814`，sub1 在 `:1803-1807` 仅日志 | 主树整支（`+4392` 旗、技能槽、`sub_14028D1C0`、`sub_1404850D0`） | P2 | 高 |
| `0xD1` | 0xD1 | case 209：sub0 → `sub_1403A8800`（59 行，回 `C1 0C D1 00` Kanturu 状态）；sub1 → `sub_1403A88D0`（199 行，门序 + `sub_1404AD190(…,135)` 进入 + 错误 135）；其余才 `[PacketUnk][Head:0xD1]` | 未实装（被当吞码） | `GameProtocol.cs:210,234`；`GameServerHost.cs:1101,1116-1125` | 2 个 sub（Kanturu 状态/进入） | P2 | 高 |
| `0xEB` | 0xEB | case 235：sub1 → `sub_140367960`（shard_014 97 行，公会对象 `+704`、名字比对、回 `C1 04 E2 03`/`C1 08 E6 01`）；其余才 `[PacketUnk][Head:0xEB]` | 未实装（被当吞码） | `GameProtocol.cs:211,234`；`GameServerHost.cs:1101,1116-1125` | 1 个 sub（公会名/成员名校验 + 上游中继） | P2（D 册域） | 高 |

### 2.3 原版亦无 / 忠实吞（23）—— 不是缺口

| head | wire 源 | 原版证据 | 主侧状态 | 主侧 file:line | 结论 | 优先级 | 置信度 |
|---|---|---|---|---|---|---|---|
| `0xBD` | 0x33 | case 189：`sub{0,3,9}` 静默 `break`（位图 521=0x209），其余打 `[PacketUnk][Head:0xBD]` | 未实装（穿透） | `GameServerHost.cs:1105` | **原版亦无业务**：合法子码是空操作，无 handler；台账"真实入口 0x1402591B0"实为 0xBE 的 handler（误挂） | P3（仅日志差） | 高 |
| `0xFC` | 0xFC | case 252 → `sub_14041F460` shard_016 23 行，只打 `[SNSDataLog]`，无发送 | 未实装（穿透） | `GameServerHost.cs:1105` | **原版仅日志**：非功能缺口；主侧少了这条日志 | P3 | 高 |
| `0x04` `0x05` `0x06` `0x07` `0x08` `0x09` `0x20` `0x21` `0x25` `0xF0` `0xF2` | 恒等 | 分派器**无外层 case**；名映射器无顶层条目（同名 case 只在 0x4D/0x3E/0xEC 等的子 switch 内）；落 `default: [PacketNormalUnk][Head:%X]` + PacketInfo dump | 未实装（穿透） | `GameServerHost.cs:1105` | **原版亦无**：审计 A 的"handler 证据"来自 handlers.tsv 码列错位（04-07 实为 0x4D 子码、08/09 实为 0x3E 子码） | P3（观测） | 高 |
| `0xB2` | 0x83 | case 178：16 个具名 sub（0/1/2/3/4/5/6/7/8/9/10/12/1B/1C/1D/1F）**全部 `return;`**，其余打日志 | 已实装（吞/日志） | `SwallowedPacketProtocol.cs:209`；`GameServerHost.cs:1101` | 原版名存实亡；主侧多打一条日志，无功能差 | — | 高 |
| `0xB3` `0xB4` `0xB5` | 0xB3/0xB4/0xB5 | case 179/180/181 空 `return;`（B5 是五体共享 `return;`） | 已实装（静默吞） | `SwallowedPacketProtocol.cs:221-223` | 原版空实现 | — | 高 |
| `0x3F` | 无 wire 源 | case 63：帧[3]≠0 → `[PacketUnk][Head:0x3F]` + dump；否则 break | 已实装 | `SwallowedPacketProtocol.cs:208` | 忠实 | — | 高 |
| `0x89` `0xAB` `0xAC` | 0x89/0xAB/0xAC | case 137/171/172 **空 case 体** | 已实装（静默吞） | `SwallowedPacketProtocol.cs:218-220` | 忠实 | — | 高 |
| `0x96` `0x98` | 0x96 无 · 0x98 恒等 | case 150/152：无条件打 `[Protocol][GCGetMutoNumRecv] Disabled…` / `GCUseRenaChangeZen…` | 已实装 | `GameProtocol.cs:214-215,236` | 忠实 | — | 高 |

### 2.4 归他册（本册只登记入口状态，不判业务）

| 码族 | 入口 | 主侧状态 | 归属 |
|---|---|---|---|
| 技能攻击 7 码 `0x19/0x1B/0x1E/0x4A/0x59/0xD3/0xB0` | `GameServerHost.cs:1060` → `HandleSkillAttackFamily` `:2291` | 半成品：入口/门序/解析在；0x1B effect 摘除未接、0x4A/0xB0/0x59/0xD3 仅日志；伤害桩在 `CombatPipeline` | E 册（伤害/命中/死亡） |
| 交易/组队 9 码 | `:1030` | 帧层半成品 | D 册 |
| 好友 11 码 | `:1041` | 帧层（业务在 EXDS） | C 册 |
| 公会 15 码 | `:1070` | 帧层/错误路径 | D 册 |
| 活动奖励 `0x95/0x97/0x9D/0x4F` | `:1049` | 部分 | C/D 册 |
| 其余 120 个无 case 码 | `:1105` | 穿透（原版落 default 日志组） | 本册 §2.3 已列点名项 |

---

## 3. Top 缺口（P0 → P3）

### P0
无。本面不阻断登录/选角/进图/存档（这些码的 handler 都在 `GameServerHost.cs:922-1105` 已接族内）。

### P1-1 `0x1C` CGTeleportRecv —— 整码缺失，但零件最全
- **缺什么**：请求解析（门索引 `帧[4..5]` 或坐标 `帧[6..7]`）、五重门、同图/等级/金币门、调用移动引擎、回 12B。
- **原版证据**：`0x1403E3610` shard_016 207 行（case 28）；执行器 `0x1403E3CA0` shard_016 47 行（`n3267=3267`→`C3 0C 1C`，`n28=28`）；门校验 `0x140361AB0` shard_014 94 行（串 `[INSTANCE][ERROR] IsInGate`）。
- **主侧落点**：`GameServerHost.cs:1105`（穿透）。回帧侧已有：`MapMoveEngine.cs:121`（`FrameSubCode=0x1C`）、`:276 BuildTeleportSend`、出口 `GameServerHost.cs:725`。
- **依赖**：Gate 表/MoveList（`Data/Move` 已装载）、`MapMoveEngine`（已建模）、金币字段；地图 57/58 的 `C1 06 D1 11` 需另证。
- **最小验收**：wire 0x1C 发 6B 帧（门索引）→ 过门后玩家坐标=落点、收到 `C3 0C 1C` 12B；越等级 → 消息 3999（`sub_14023F080` 路径）；非法坐标 → 静默不位移。

### P1-2 NPC 对话三码 `0x30` / `0x29` / `0x31` —— 整族，卡在世界模型
- **缺什么**：NPC 站立实体（type 3）与 NPC 脚本树；打开对话（`C3 0C B2 00` + `C1 06 53 07`）、页签切换（写 `+403`、刷新脚本）、关闭（按 `[291]>>6` 清窗并级联交易/抽签窗）。
- **原版证据**：`0x1403EDC30` shard_016 302 行（case 48，`CNpcTalk::CGNpcTalkRecv`）；`0x1403EE300` 163 行（case 41，TabChange）；`0x1403EE6C0` 176 行（case 49，Close）。三码共用 anti-dup 套件（错误码 7/8/44879/−5581）与距离门 ±5。
- **主侧落点**：`GameServerHost.cs:1105`；无 NPC 模型自证 `ClientListener.cs:99`；钩子侧 `LuaHook.cs:130,202`（`OnNpcTalk` 1=拦截）与 `QuestObjectiveHooks.cs:664 NotifyNpcTalk` 均已备但零调用者（`LuaHook` 只在 0xFE 脚本通道之外无触发源）。
- **依赖**：世界模拟（NPC 实体/脚本表）+ 五重门 + 视口。
- **最小验收**：台架注入一只 type=3 NPC（同图、距离≤5）→ 发 wire 0x95 → 回 `C3 0C B2 00` 与 `C1 06 53 07`；发 wire 0x29 子码=1 → `+403=1` 且脚本回调被调；发 wire 0x54 → 窗口清零且交易窗（若 `[291]>>6==1`）收到交易取消路径。

### P2-1 `0xD0/F2` 开箱（子码级半成品里最大单件）
- **缺什么**：0xD0 的 8 个子码分派与回帧；`0xF2` 开箱本体 580 行（反复制/个人商店影子物品/背包空间/次数上限/`CGOpenBoxRecv` 日志族）。
- **原版证据**：case 208（shard_016 分派器直读）；`0x14039BCD0` shard_015 580 行。回帧常量 `C1 10 A7 2A`（`ItemFamilyProtocol.cs:211` 已登记）。
- **主侧落点**：`GameServerHost.cs:2934-2944`（只打"子码表已取证…未实装"日志，不回帧）。
- **依赖**：背包（已建模）、开箱表/概率表（缺）、反复制域（`TradeAntiDup` 零调用者）。
- **最小验收**：0xD0/05 静默、0xD0/F2 用 1 个开箱道具 → 扣 1 个、按表产出、回 16B `C1 10 A7 2A`；空间不足 → 拒帧且不扣道具。

### P2-2 `0x7E/01` 主树
- **缺什么**：`0x7E` 子码 1 整支（`sub_14028DD50` 257 行：`+4392` 旗、技能槽、`sub_14028D1C0` 门、`sub_1404850D0`/`sub_1404018B0` 通知）。
- **主侧落点**：`GameServerHost.cs:1803-1807`（日志"未实装，不回帧"）；sub5/7 已实装（`:1797-1802`）。
- **依赖**：技能树表（sub5 已用同表）、`+4392` 旗（`session.PassivePendingFlag` 已建）。
- **最小验收**：0x7E/01 过门后回主树帧（字段按 sub5 同源表），`+4392` 不置位；不改变 sub5 既有 18B 回帧。

### P2-3 `0x18` 动作广播
- **缺什么**：动作/表情广播整码（写 `+356/+536/+544`，9B×75 视口）。
- **原版证据**：`0x14041C490` shard_016 78 行（case 24）。
- **主侧落点**：`GameServerHost.cs:1105`；主侧自证未实装 `IntegrationSelfTest.cs:163-169`（wire 0x42 → 内码 0x18 必须静默）。
- **依赖**：视口（1s tick 已跑）、`ViewportTables.SendFrame`（`GameServerHost.cs:731`）。
- **最小验收**：两名玩家同视口，A 发 wire 0x18 → B 收 9B；A 自身状态字 `+356/+536/+544` 与帧一致。

### P2-4 `0xCD` BattleCore（5 sub）
- **缺什么**：sub1/2/6/7/8 → 状态/领奖/取消；52B DS 中继与 `[BattleCore]` 日志。
- **原版证据**：`0x1402CD650/720/750/850/9E0` shard_012（44/12/53/67/30 行），串 `[BattleCore][GDBattleCoreReqGetReward] … WinnerItem`。
- **主侧落点**：`GameServerHost.cs:1105`。
- **依赖**：BattleCore 事件状态（DS 侧）、上游中继（已有 `SendToDataServer`）。
- **最小验收**：sub1 过门 → 52B 中继字节与 `sub_1402CD650` 逐字节一致；sub7 在不可取消态 → 打 `In Battle Core Can not be canceled.` 且不发奖励。

### P2-5 `0xF4` 五子码（物品发布 + QuestWindows 日限）
- **缺什么**：0x20 物品链接发布（C2 184B）、0x28 日限任务窗（`[QuestWindows] Blocked Quest Start - Already completed by account today`，回 `C1 06 F4`）、0x16/0x17/0x30。
- **原版证据**：`0x14024DF30` shard_011 122 行、`0x14042FFA0` shard_016 76 行、`0x1402B82F0` 60 行、`0x1402FAB70` 34 行、`0x140022D60` 86 行（case 244）。
- **主侧落点**：`GameServerHost.cs:1105`；`QuestWindowsManager.cs:8` 只有 `Load()`（连配置文件 `Data/Custom/QuestWindows.xml` 都不存在），且零调用者。
- **依赖**：聊天/物品链接渲染、QuestWindows（DS 按账号日限）。
- **最小验收**：0x28 当日已完成 → 回 `C1 06 F4` 且不启动任务；0x20 发布 → 回 C2 184B 且同图玩家收到聊天物品链接。

### P2-6 `0xF6` QuestGuide + Ruud 商店（15 sub）
- **缺什么**：0x1C Ruud 5 槽查询（26B）、0x31（59 行，回 `C1 07 A0`）、0x51-0x55 任务引导完成（收集/等级/背包空间校验）、0x71-0x7D 任务引导经验。
- **原版证据**：`0x140430F30`(16)/`0x140430F80`(59)/`0x140424310`(167)/`0x1402B0100`(98)，case 246。
- **主侧落点**：`GameServerHost.cs:1105`。
- **依赖**：任务引导表、Ruud 商店表（`Data` 无 Ruud 目录）。
- **最小验收**：0x1C → 26B `C1 1A F6 1C` 与 5 槽数据一致；0x51 收集未满 → 打 `CheckQuestColletItemComplete == false` 且不发奖。

### P2-7 `0xD1` Kanturu（被误当吞码）
- **缺什么**：sub0 状态查询（`C1 0C D1 00`，按 `HIDWORD(qword_1494C5BC8)` 1..4 取段）、sub1 进入（门序 + `sub_1404AD190(…,135)` + 错误 135）。
- **原版证据**：`0x1403A8800` shard_015 59 行；`0x1403A88D0` 199 行；辅助 `0x1403A5E80` 引用 `CKanturu` 全局。
- **主侧落点**：`GameProtocol.cs:210,234` + `GameServerHost.cs:1101,1116-1125`（sub≠0 只打日志；sub0 静默）。
- **依赖**：Kanturu 事件状态（EventLoop 零调用者）。
- **最小验收**：sub0 → 12B `C1 0C D1 00` 且段号=当前事件；sub1 非活动期 → 静默；活动期 → 玩家落到 Kanturu 图。

### P3 组（可排期）
- `0x35` 分解（`0x1402448D0` 91 行 + `0x140244230` 225 行）：缺分解表，回 `C1 0C 35 00`。验收：槽 12..0xFE 分解成功产出/扣件，越界静默。
- `0xBE` MuHelperPlus 保存（`0x1402591B0` 125 行）：验收：非法狩猎区 → 消息 100，合法 → 设置落库。
- `0xB7` 攻城武器（`0x1401B5790` 174 行 / `0x1401B5AA0` 104 行）：依赖攻城实体，验收：class 221/222 目标受击 7B 广播。
- `0xB9` 城主纹章（`0x140421850` 27 行）：验收：`C1 24 B9 02` + 32B 与 `GuildProjection.Mark` 一致。
- `0xBC` 窗 12（`0x1403A1F90` 58 行）：验收：状态字 `0x300` 时回 `C1 05 BC 00`。
- `0xF8` 活动（13 sub，含 `0x1402B9590` Acheron）：验收：0x4B 非活动期静默、活动期进入。
- `0xFB`/`0xFD` 上游中继：先定域（56B 包），验收：中继字节一致且 DS 回程可观测。
- `0xEB/sub1` 公会（`0x140367960` 97 行）：归 D 册；验收：重名 → `C1 04 E2 03`，否则中继。
- 观测：`GameServerHost.cs:1105` 加一行 unknown-code 日志（原版 `[PacketNormalUnk][Head:%X]`），覆盖 120 个无 case 码；`HeadCensus`（`ClientListener.cs:348`）已有计数，但无逐码日志。

---

## 4. 本轮新发现 / 推翻旧结论 / 仍待证

### 4.1 推翻（含旧审计与台账）

1. **台账 `gs_coverage_ledger.tsv:0xBD` 行错挂**：该行写"位图白名单 521=0x209 ⇒ 合法子码 {0,3,9}；真实入口 0x1402591B0"。伪码 case 189 直证：**合法子码 {0,3,9} 是静默 `break`，没有任何 handler**；`0x1402591B0` 是 `0xBE`（case 190）的 handler。⇒ **0xBD 不是缺口**（审计 A 把它列入"疑真缺口"是台账误挂）。
2. **`0xFC` 不是功能缺口**：case 252 → `sub_14041F460`（23 行）只打 `[SNSDataLog]`，无发送、无状态写。⇒ 归"原版仅日志"，只剩 P3 观测差。
3. **`0x04-0x09/0x20/0x21/0x25/0xF0/0xF2` 全是假缺口**：分派器无外层 case；名映射器顶层无条目（同号 case 只出现在 0x4D/0x3E/0xEC 等的**子 switch**）。`_gs_cg_code_handlers.tsv` 的 04-07 行实为 0x4D 子码、08/09 行实为 0x3E 子码（审计 A §6.2 的判断本轮以名映射器 depth 直证复现）。
4. **`0xD1`/`0xEB` 不是"忠实吞码"**：case 209 的 sub0/sub1、case 235 的 sub1 都有真实 handler 调用，日志只是**子 switch 的 default 支**。主侧 `SwallowedPacketProtocol` 把两者整码当 PacketUnk 组（`GameProtocol.cs:210-211,234`），且台账标 `L5 实装`（`gs_unit_ledger.tsv` 0xD1/0xEB 行）——**这是假阳性**：主侧没有任何 handler，只有一条日志。
5. **审计 A §2.1 与 §2.3 的 `0x31` 不矛盾但必须分读**：§2.1 "0x31 = CGItemUse（wire 0x31→0x26）已实装"说的是 **wire 0x31**；§2.3 "0x31 = NPC close 未实装"说的是 **内码 0x31**。内码 0x31 的 wire 源是 **0x54**（`ClientCodeRemap.Map[0x54]=0x31`），wire 0x31 只到内码 0x26。审计 A §6.4 的"双读头"风险在本码上实际发生。

### 4.2 新发现

1. **`0x18`/`0x1C`/`0xA9` 三个"低置信候选"坐实为真 handler**：case 24/28/169 + 名映射器同名（CGActionRecv / CGTeleportRecv / 无名但单 handler）。审计 A 仅凭 handlers.tsv 列它们，本轮升为高置信。
2. **`0x29/0x30/0x31` 的 wire 源不是自身**：内码 0x29 ← wire 0x29|0xBD；0x30 ← wire **0x95**；0x31 ← wire **0x54**。这解释了台账 `client_code` 列的 0x29/0x95/0x54。
3. **`0xF6` 不是"Ruud 商店单码"**：19 个子码里只有 0x1C/0x31 属 Ruud 侧（26B/`C1 07 A0`），0x51-0x55/0x71-0x7D 是 QuestGuide（字符串 `GCQuestGuideReqCompleteMissionRecv` / `CGQuestGuideReqQuestExpRecv` 直证），8 个子码是空 return。
4. **`0xF4` 是"混装码"且无 default 日志**：0x16 (15B) / 0x17 (中继) / 0x20 (物品发布 C2 184B) / 0x28 (QuestWindows 日限) / 0x30 (24B)；未知子码**静默**（与同族其它码不同）。
5. **`0xB7/0xB9/0xBC/0xBD` 都只是"子码门"**：0xB7 仅 sub1/4、0xB9 仅 sub2、0xBC 仅 sub0、0xBD 无任何 handler；其余子码原版只打 `[PacketUnk][Head:…]`。审计 A 按"整码"计缺口，实际应按子码计（0xB7 2 sub、0xB9 1 sub、0xBC 1 sub）。
6. **原版无 case 码共 120 个**（136 外层 case / 256），全部落 `default: [PacketNormalUnk][Head:%X]` + PacketInfo dump；主侧 `:1105` 穿透无日志。`HeadCensus` 有计数但无逐码日志。
7. **`0xB9` 的回帧与已建模字段同构**：36B = 4B 头 + 32B 纹章，恰等于 `GuildProjection.cs:565-566` 的 `Mark[32]`；一旦 `GuildProjection.Enabled=true` 且有 DS→GS 0x38 回灌，该码是低风险补齐项。
8. **NPC 三码的钩子侧已备**：`LuaHook.NpcTalk`（`LuaHook.cs:130,202`）与 `QuestObjectiveHooks.NotifyNpcTalk`（`:664`）都存在但零生产调用者 —— 与 04b 的"钩子登记、无触发源"结论一致（已复核）。
9. **入口可达性复核**：本册点名的忠实码里，内码 `0x3F`/`0x96` 无 wire 源（`ClientCodeRemap.cs:15-16` 已登记）；顺带实测**内码 `0x95`（GoldenArcher，他册 C）同样无 wire 源**（`Map` 里 wire 0x95 → 内码 0x30，没有任何 wire 值映射到 0x95）⇒ `EventRewardProtocol` 的 0x95 支在本构建是死码，与本册 0x30 的 wire 源冲突无关，但建议 C 册复核其族入口假设。

### 4.3 仍待证（写明缺什么证据 / 下一步查法）

| 项 | 缺什么 | 下一步 |
|---|---|---|
| `0xF8` 13 个子码的业务域 | 仅 0x4B 有 `[AcheronGuardianEvent]` 串；0x1/3/9/B 与 0x30-0x45 无串 | 查 `off_140BE2948` / `qword_144CC7DC0` 的写入者与配置表；或按 DS 中继 tag 反查 |
| `0xFB` / `0xFD` | 56B 中继的 tag（`n5111808`/`n16252929`）与 DS 侧 handler 未对上 | 在 `S21-DataServer` 找 0xE1/0x37 通道的 56B 消费者 |
| `0xF4/16`、`0xF4/30` | 0x16 名字比对语义（改名？备忘录？）、0x30 24B 载荷 | 读 `sub_1403EB490` 消息号 718/719 与 `off_14433FE70` 表 |
| `0xBC` 窗 12 | `([1164]&0xFFC0)==0x300` 对应哪个 UI/系统 | 追 `+562` 旗与 `sub_1403A1AD0` 的调用条件 |
| `0xD1` Kanturu 子事件 1..4 | `HIDWORD(qword_1494C5BC8)` 的取值来源与段表 | 查 `qword_1494C5BC8` 的写入点与 `p____7CKanturu__6B_` 表 |
| `0xEB` 公会 sub1 | 是"公会改名"还是"成员名核准"（D 册域） | 交给 D 册按公会协议族复核 |
| `0xB7` 伤害表 | `byte_1405CCBB0` 的区间语义（按武器位 1..4） | 读 `sub_1404B46A0` 随机器与表初始化 |
| `0xA9` 容器 2/3/5 | `+1192/+1448` 的容器归属（交易/他人） | 追 `+1164` 窗 0x40 与 `+792` 伙伴索引的语义 |
| `0x1C` 地图 45..50 / 98..109 | `byte_144EA2B95` / `byte_144EA3D7D` 是否为事件地图表 | 对照 `Data/Move` 与 Event.dat 装载器 |
| `0x18` 9B 帧头 | `n2497=0x09C1` 的 [2]=0x00 与"动作广播"的对应关系 | 反汇编 `sub_14048E280` 的 [2] 覆盖逻辑 |

---

## 5. 计数小结

- 本册逐条核过 **44 个码 + 4 个多子码族**（`0xD0` 7 个真 sub、`0x7E` 3 sub、`0xD1` 2 sub、`0xEB` 1 sub）。
- 真缺口 **17 码**（整码）；半成品 **4 码**（只缺 11 个子码）；假缺口 **23 码**（原版空 case/仅日志/无 case）。
- 审计 A 的候选清单（正文自称 28，实列 30 个码）本轮结论：**17 码坐实为整码缺口**（16 个"疑真缺口"组里的 0x29/0x30/0x31/0x35/0xB7/0xB9/0xBC/0xBE/0xCD/0xF4/0xF6/0xF8/0xFB/0xFD + 低置信组里的 0x18/0x1C/0xA9）；**13 码推翻为假缺口**（0xBD 原版空操作、0xFC 原版仅日志、0x04/0x05/0x06/0x07/0x08/0x09/0x20/0x21/0x25/0xF0/0xF2 共 11 个无外层 case）。
- 子码粒度修正：0xB7 只有 2 sub（1/4）、0xB9 只有 1 sub（2）、0xBC 只有 1 sub（0）；审计 A 按整码计数会高估工作量。
- 不在审计 A 候选、本轮新增：`0xD1` 2 sub、`0xEB` 1 sub、`0xD0` 7 sub、`0x7E/01` 1 sub。
- 审计 A 的"已实装"表里，**0x31（CGItemUse）是 wire 读法**，与内码 0x31 不是同一码；**0xD1/0xEB 被误记入"忠实吞"**，实为 3 个真实子码缺失。

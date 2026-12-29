# D · 成长 / 战斗 / 任务 · 七季矩阵

> 口径：`00-矩阵口径.md`（2026-10-24）。S21 原版 / 主侧两列直接引用 `E-成长战斗任务与运营.md`，本轮不重挖伪码。
> 本册只做七季（S9.5 / S12 / S13 / S16 / MuEmu-CS / OpenMU）的运行时入口取证；`IGCN-ChatServer` 全部 `—`。
> 判定按职责，不按码值/文件名：老季用自家 DS 帧也算任务进度闭环；只有 DDL/表/单侧记 `◐`。

---

## 一、一句话结论

**战斗与技能门序最值得照搬的是 S13（`Attack.cpp` 职业分支 + `SkillManager.cpp` 12 门/CD，命名与 S21 `CheckSkill*` 同谱），伤害减伤顺序与任务面板最值得补看的是 S16（`Unit.cpp` 的防御→%→固定→SD→暴击→反射顺序、`PlayerQuestGuided/MU`），C# 侧整体最省力的是 MuEmu-CS（`Character.cs`/`Quests.cs`/`MasterLevel.cs` 三文件闭环）；但 D5 的 0xF6/QuestWindows 族七季全为 `◐`，完整形态只在 S21 原版。**

七季 `●` 数：S9.5 / S12 / S13 各 **7**，S16 / OpenMU 各 **6**，MuEmu-CS **5**；D5 六季全 `◐`，是本册唯一“无人做全”的行。

---

## 二、矩阵表

| 行ID | 功能（P0/P1） | S21原版 | 主侧重写 | S9.5 | S12 | S13 | S16 | MuEmu-CS | OpenMU | IGCN-Chat | 最佳蓝本 | 缺口/说明 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| D1 | 战斗伤害/减伤/SD/暴击/元素/PvP/死亡 | ● `0x1402BD460` 3,109 行；`0x140414D50` 112 | ◐ `CombatPipeline.cs:775-865`；`GameServerHost.cs:788` `MitigationEnabled=false` | ● `ObjAttack.cpp:3661/5102/5184`；`user.cpp:6646` | ● `ObjAttack.cpp:3879/5315`；`user.cpp:6901` | ● `Attack.cpp:3156/3766/3673`；`User.cpp:2409` | ● `Unit.cpp:4615/3954/5713/4630`；`PlayerPVP.cpp:220` | ● `Character.cs:1712/1758-1777/1091` | ● `AttackableExtensions.cs:68/318`；`Player.cs:1531` | — | S13 `Attack.cpp` + S16 `Unit.cpp` | 主侧默认直减 HP；原版分支顺序（防御 vs SD vs 暴击）仍未逐段读出（E 册 4.3-1）。 |
| D2 | 技能攻击 7 码/效果/持续/取消 | ● `0x140483370` 186；`0x1B→sub_140353530` | ◐ `GameServerHost.cs:2374-2484`；`SkillRecordField=null` ⇒ Mana 门必拒 | ● `ObjUseSkill.cpp:259`；`SkillDelay.cpp:28` | ● `ObjUseSkill.cpp:262`；`SkillDelay.cpp:27` | ● `SkillManager.cpp:605`；`Attack.cpp:623-635` | ● `PlayerSkillUse.cpp:644/681` | ◐ `BattleServices.cs:275`；`Spells.cs:603`（取消/持续未证） | ● `AttackableExtensions.cs:68/341` | — | S13 `SkillManager.cpp` + S16 `PlayerSkillUse.cpp` | 主侧 0x1B 不摘 effect、0x1E 无 tick、0x4A/0x59/0xD3/0xB0 只有帧层；老季 7 码并非同号，仅职责等价。 |
| D3 | 技能树被动/大师树/点数/槽持久化 | ● `0x14028E230` 305；`0x1403B39C0/4F90` | ◐ `GameServerHost.cs:1829-2005`；`CharacterRecalc.cs:280-373`；无 0x0D 发送 | ● `protocol.cpp:261`；`DSProtocol.cpp:1786-1787` | ● `MasterLevelSkillTreeSystem.cpp:1007/1069`；`DSProtocol.cpp:1642` | ● `MasterSkillTree.cpp:653`；`MasterSkillTree_4th.cpp:653` | ● `PlayerSkillTree.cpp:69`（MasterSkillPointAdd）；`PlayerMajesticSkillTree.cpp:127` | ● `MasterLevel.cs:66/174`；`Spells.cs:33` | ● `MasterSkillExtensions.cs:24`；`SkillEntry.cs:14` | — | S13 大师树 + S16 Majestic；C# MuEmu `MasterLevel.cs` | 七季均无 S21 的 Enhance 被动树/MagicField；主侧 `EnhancePassivePoints` 无生产者、槽不落库。 |
| D4 | 任务目标推进（击杀/掉落）+ GS→DS 0x0C + DS 读 5 组 | ● `0x14042A520` 125；`0x1404230C0` 77；`0x140431130` 65 | ◐ `QuestObjectiveHooks.cs:273/364/500` 零调用；DS `CQuestHandler.cs:63-78` 只读 2/5；GS 无 0x0C | ● `gObjMonster.cpp:1510→QuestInfo.cpp:789`；`DSProtocol.cpp:2063` | ● `gObjMonster.cpp:1592→QuestInfo.cpp:794`；`DSProtocol.cpp:1937` | ● `ObjectManager.cpp:5786`；`Quest.cpp:486/459` | ● `Monster.cpp:912`；`PlayerDB.cpp:2359/54` | ● `Monsters/Monster.cs:569→Quests.cs:388/555` | ● `QuestMonsterKillCountPlugIn.cs:55`；`CharacterQuestState.cs:39` | — | S13 `Quest.cpp` + MuEmu `Quests.cs` | 主侧无生产死亡事件；DS 读回只 2 组；老季用自家 GD/DG 帧，不是 S21 的 0x0C。 |
| D5 | 任务面板 0xF6 / QuestGuide / QuestExp / QuestWindows | ● `0x1404162C0 case 246`；0x1C/0x51-55/0x71-74；`0x14042C7F0` 2,209 | ○ `GameServerHost.cs:1105` 穿透；`QuestWindowsManager.cs:8-19` 只日志；全仓无 0xF6 类 | ◐ `QuestExpProtocol.cpp:51`；`protocol.cpp:1204`；`Quests.cpp:389`；无 QuestWindows | ◐ `DSProtocol.cpp:537/1707/1937`；无 QuestWindows | ◐ `Quest.cpp:193/239`；QuestWorld 在；无 0xF6/Windows | ◐ `PlayerQuestGuided.cpp:1`；`PlayerQuestMU.cpp:80`；无 0xF6/Windows | ◐ `QuestSystemServices.cs:202`；`Quests.cs:388`；单轮对话 | ◐ `CharacterQuestState.cs:33`；`QuestMonsterKillRequirementState.cs:22`；无 Windows | — | S16 `PlayerQuestGuided/MU` + S9.5 `QuestExpProtocol` | 0xF6/QuestWindows 整族七季全缺；S21 原版是唯一全形态，主侧整缺。 |
| D6 | 属性消费 / 52B 重算 / 装备/耐久 | ● `0x1404018B0` 2,221 + 52B 尾；`0x140458260` 359 | ◐ `CharacterRecalc.cs:29-38`；52B 只覆盖加点/洗点 2 叶子 | ● `ObjCalCharacter.cpp:40` | ● `ObjCalCharacter.cpp:41` | ● `ItemManager.cpp:2261`（`CharacterCalcAttribute`）；`Attack.cpp:2367` 耐久 | ● `PlayerCharacter.cpp:431`；`:5124` 耐久 | ● `Character.cs:1179`；`Inventory.cs:1530` | ● `Player.cs:1829`（UpdateStats）；`:1874` 耐久 | — | S9.5/S12 `ObjCalCharacter` + S16 `PlayerCharacter` | 老季没有 S21 的 52B 同号帧；主侧 93/104 核心 binding 无读者、`Add[]` 写后即弃。 |
| D7 | PvP 决斗 / PK 状态机 | ● `0x14007F6D0` 24；`0x140414D50` 112；`0x140300120` 1,647 | ◐ `GameObject.cs:397-412` 互指判定；`CombatPipeline.cs:331-332` 尾段跳过 | ● `user.cpp:6335`；`NewPVP.cpp:31` | ● `user.cpp:6585`；`NewPVP.cpp:29` | ● `User.cpp:2464`；`Attack.cpp:294` | ● `PlayerPVP.cpp:220`；`DuelMgr.cpp:101` | ● `Character.cs:1129`；`DuelSystem.cs:13` | ● `Player.cs:1243`；`DuelRoom.cs:14` | — | S16 `DuelMgr.cpp` + S13 `User.cpp` | 主侧无决斗请求/接受/开始/结束帧、无 DuelUser 写入；无 PKCount/Level/Time 升降与红名惩罚。 |
| D8 | 反作弊（技能 CD / 瞬移 / 穿戴 / 攻速） | ● `0x1402BBC70` 401；`0x1402BCD80` 182；`0x14041CED0` 304 | ◐ `AntiHackManager.cs:18/26/54/72/85`；CD 键按技能号全局，`tDel=0` 恒放行 | ● `ObjUseSkill.cpp:205`；`SkillDelay.cpp:28`；`MultiAttackHackCheck.cpp:38` | ● `SkillDelay.cpp:27`；`MultiAttackHackCheck.cpp:39` | ● `SkillManager.cpp:605` | ◐ `PlayerSkillUse.cpp:150-157`；服务端 CD 未证 | ◐ `AntiHackServices.cs:9/11` 只有 PSK 握手 | ◐ `SkillHitValidator.cs:122` 动画计数 | — | S9.5/S12（CD+移距+多攻） | 主侧瞬移/穿戴方法零调用；S16 的 CD 可能藏在动作状态机，未取证。 |

### 证据路径缩写表

| 缩写 | 绝对路径 |
|---|---|
| 原 | `ida_pseudo/GameServer_pseudo/shard_*.json`（地址取自 E 册，未重挖） |
| 主 | `S21-GameServer/src`；DS = `S21-DataServer/src` |
| S9.5 | `E:/IGCN S21/IGCN-S9.5-完整版/zSources/GameServer` |
| S12 | `E:/IGCN S21/Sources S12/GameServer/GameServer` |
| S13 | `E:/IGCN S21/emulador-muemu-s13/source-files/GameServer/GameServer` |
| S16 | `E:/IGCN S21/参考-S16-Legend/Game` |
| MuE | `E:/IGCN S21/参考-MuEmu-CS/MuEmu` |
| OM | `E:/IGCN S21/参考-OpenMU/src` |

---

## 三、最佳蓝本 Top 3

### 1. 战斗/技能：S13（C++ 首选）

- `S13:Attack.cpp:3156/3766/3673`：`GetAttackDamage`/`GetShieldDamage`/元素伤害在一条类分支树里，另有 `:623-635` 的 Wizard/Fenrir/Cursed 分职业调用，结构最接近 S21 原版 `0x1402BD460`。
- `S13:SkillManager.cpp:504-873`：`CheckSkillMana/BP/Range/Target/Delay/Require*` 与 S21 `CheckSkill*` 逐字同谱；`:605` 是按技能号 CD，正好补主侧“门在但 CD 不生效”。
- `S13:MasterSkillTree.cpp:653` + `MasterSkillTree_4th.cpp:653`：大师树 + 第二棵 4th 树的加点/父技能/点数持久化都在，是 D3 唯一能同时给“大师树 + 槽持久化”的 C++ 蓝本。

> 用法：门序照 S13，伤害分支顺序照 S16 `Unit.cpp`（见下），不要照 S13 的数值常量。

### 2. 减伤顺序 / 任务面板：S16

- `S16:Unit.cpp:4615` `ApplyDamageDecrease`（百分比 + 固定 + 持盾 -50%）、`:3954` SD、`:5713` 暴击、`:4630` 反射：七季里唯一把“防御→%→固定→SD→暴击→反射”拆成独立函数、可逐段对拍的实现。
- `S16:PlayerSkillUse.cpp:644/681`：释放门 + `MagicCancel`，补 D2 的“持续/取消”支。
- `S16:PlayerQuestGuided.cpp:1` + `PlayerQuestMU.cpp:80`：QuestGuide/MUQuest 两套面板状态与下发；D5 里只有 S16 有“引导任务 + MU 任务”的运行时，虽然仍不是 S21 的 0xF6/QuestWindows。

### 3. C# 移植：MuEmu-CS（C# 首选），OpenMU 作结构对照

- `MuE:Character.cs:1712/1758-1777/1091`：`GetAttacked` 里 80/20 SD 拆分、MissCheck、反射、`OnDead` 四支（经验/zen/掉落/PK）在一文件内，最省力。
- `MuE:Quests.cs:388/555`：击杀计数 + 上限裁剪 + 逐杀提示 + `QuestKCInfo` 打包落库；`:796-946` 还有 11 态四转链，是 D4 最完整的 C# 单文件。
- `MuE:MasterLevel.cs:66/174`：大师树 XML 装载 + 200 点上限 + 存档；D3 的 C# 最短路径。
- 结构对照用 `OM:AttackableExtensions.cs:68/318`（属性聚合 + shieldRatio/shieldBypass）、`OM:DuelRoom.cs:14`（决斗状态枚举）、`OM:QuestMonsterKillCountPlugIn.cs:55`（击杀插件）；OpenMU 更干净，但依赖整套 AttributeSystem/EF，搬运量大于 MuEmu。

**一句话选型**：C++ 选 **S13**（战斗门序 + 大师树），C# 选 **MuEmu-CS**（三文件闭环），S16 只作“减伤顺序 + 任务面板”的第二证据；D5 的完整 0xF6/QuestWindows 无季可搬，只能按 S21 原版 `0x1404162C0 case 246` 自建。

---

## 四、仍待证

1. **D1 原版分支顺序**：`0x1402BD460` 内部防御/SD/暴击/元素的先后、SD 溢出规则未逐段读出（E 册 4.3-1）。本册所有季的 `●` 只证“有完整管线”，不证顺序与 S21 一致。
2. **D5 的面板等价性**：S16 `PlayerQuestGuided/MU` 是否与 S21 0xF6/0x51-55 的 QuestGuide 帧同构未对拍；0xF6/0x76/0x77/0x7A/0x7D 四支语义在 E 册仍是待证。七季均无 QuestWindows，故 D5 全 `◐` 不会因后续取证升 `●`，除非找到隐藏窗口实现。
3. **D4 的“5 组”口径**：S9.5/S12/S13 的 DS 读写入口已找到，但老季实际读几组击杀计数未逐字节审计；本册 `●` 是“进度闭环”职责级，不是“5 组同构”帧级。主侧 DS 只读 2/5 组已由 E 册坐实。
4. **D3 的槽持久化**：S9.5/S12 只取到 `CGReqGetMasterLevelSkillTree`/`CGReqGetMasterLevelSkill` 与 DS 请求点，120 槽 blob 的写入帧未逐字节核；S13/S16 的 DS 独立报文已明确。
5. **S16 D8 的 CD**：S16 没有独立按技能号 CD 表（15d 已记 `?`），不排除在 `PLAYER_ACTION_*`/动作状态机内；若找到，S16 D8 可由 `◐` 升 `●`。
6. **MuEmu D2 的取消/持续**：`Spells.cs` 有 `sPeriodicEffect` 与 `AttackSend`，但技能取消（0x1B 等价）未定位，故 D2 记 `◐`；若 `Spells` 内有移除入口，可升 `●`。
7. **OpenMU D4 的帧级等价**：击杀进度走 `QuestMonsterKillRequirementState` + EF 持久化，不是 GS→DS 0x0C 帧；按职责记 `●`，按帧号口径应降 `◐`。
8. **S9.5/S12 D2 的 7 码映射**：0x19/0x1B/0x1E 有同职责实现，但 0x4A/0x59/0xD3/0xB0 在 S9.5/S12 的对应码未逐一映射；D2 的 `●` 只覆盖“技能攻击主链 + 取消/持续”。

**`?` 格说明**：本册未使用 `?`。所有格均取到运行时入口或明确反证；不确定项一律降为 `◐` 并在上表列明，避免把“未找到”写成“不存在”。

---

**自检**：未改任何源码/既有报告；S21 原版与主侧只引用 E 册地址/行号；每季检索均用合并 regex（`Damage|Attack|Skill|Defense|Shield|Critical|Elemental|PvP|Duel|PK|SkillTree|MasterSkill|Quest|KillCount|Attribute|Recalc|AntiHack|SpeedHack`）后再抽入口；未把 DDL/DS 单侧当 `●`；IGCN-Chat 全部 `—`。

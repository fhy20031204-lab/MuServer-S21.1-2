# CS · 任务目标推进钩子 —— 本轮实装（G2 缺口）

> **交付物**：`S21-GameServer/src/QuestObjectiveHooks.cs`（新建，本轮唯一代码改动；`QuestProtocol.cs` 零改动）
> **状态**：build 0 错 0 警；`--self-test` PASSED（**5966 断言，与基线同数**）；`--golden-test` PASSED **31/32**（1 已知偏差 `live-character-list-amon-53B`，与基线同一条）。
> **约束遵守**：新文件无任何生产调用者 ⇒ 接线前**零运行期行为变化**（比「默认 OFF」更强）；只读文件一个没碰；进度计数写口借用 `QuestProgressTable.TrySetCountForTest`（该文件只读，见偏差 ②，需协调者一行改名）。
> **⚠ worktree 说明**：本 worktree 基线 `ed6e2c93` 早于任务系列文件的入库提交，已 `git merge --ff-only 033e571`（= 主树 HEAD，纯快进、无新提交对象）后才能看到 `QuestProtocol.cs` 等 6 个任务文件。合并时请以 `033e571` 为底。

---

## 一、缺口与结论

`_功能面对照/05a-任务系统.md` §G2（★★★★★）：本仓只有「接受时初始化进度」（`QuestProtocol.InitQuestProgress` = `sub_140429CD0`）与「判定时读进度」（`CheckQuestRequirement` Type 4 支 = `sub_140429B90`），**没有任何写者** ⇒ 除扣钱类（Type 2）外所有任务永远达不到 `Quantity`。

本轮把**原版写者侧全文取证并实装**（一手伪码，`ida_pseudo/GameServer_pseudo/shard_016.json` / `shard_015.json`）：

| 原版函数 | 语义 | 本轮实装 |
|---|---|---|
| `sub_14042A520` | **CQuest::MonsterKill** —— 怪物死亡 → Type 4 击杀计数 `++progress[Number][1]` → `"%s %d/%d"` 消息 → 26 B 计数帧 | ✅ `QuestObjectiveHooks.MonsterKill`（单人支全文）+ `BuildQuestKillCountFrame`（26 B 帧全文）|
| `sub_140431130` | 26 B 击杀计数帧：`C1 1A F6 1C ⟨idx⟩ ⟨n⟩ + 5×(word 类 · byte 计数)`，门 `sess+1900 < 5` | ✅ 同上（栈洞 [9]/[13]/[17]/[21]/[25] 补 0 并登记，同 0xA3 [7] 先例）|
| `sub_140429F50` | **CQuest::MonsterItemDrop** —— Type 1 任务物品的死亡掉落判定链（等级/类门 → ItemDropRate/10000 → 持有门 → 30 s 节流 → `sub_14034CF90` 生成）| ✅ `TryQuestItemDrop`（判定链全文；生成器未建模 ⇒ 返回 `QuestItemDropRequest` 描述符）|
| `sub_14042A770` / `sub_14042A230` | 组队版（5 队员枚举 + 同图 + 距离<10 + PartyMode 门）| ◑ 分支形状照抄、动作计数（本仓无 party 对象模型，偏差 ①）|
| `sub_140427320` | CQuestInstanceManager::MonsterKill（副本任务系统 = G4+ 另案）| ✗ 计数跳过（偏差 ⑦）|

**非计数型目标（等级/到图/NPC/拾取）的取证结论**：S21 老链 124 B 表 Type 实测只有 0/1/2/4——等级是接任务门（`sub_1404222B0`，已实装）、物品持有判定时现算（`sub_14038FE90`）、NPC 对话走客户端 0xA2、到图不是老链目标（属 MUQuest/QuestGuide = 05a G4/G5）。⇒ 四类只留计数桩 `NotifyLevelUp/NotifyMapEnter/NotifyNpcTalk/NotifyItemPickup`，**不臆造推进逻辑**；`NotifyItemPickup` 的桩本身就是登记答案：拾取**不需要**钩子。

## 二、API 形态（`QuestObjectiveHooks.cs`）

```csharp
internal static class QuestObjectiveHooks
{
    // A · 击杀推进（sub_14042A520 单人支）
    public static QuestKillAdvanceResult MonsterKill(
        QuestObjectiveTable objectives, ItemTable items,
        ClientSession killer, GameObject killerGo,
        int monsterClass, string monsterName);

    // 26 B 帧（sub_140431130 全文；门 sess+1900<5 ⇒ 否则 null）
    public static byte[]? BuildQuestKillCountFrame(int questKillCountIndex, QuestProgressTable progress);

    // B · 任务物品掉落（sub_140429F50 单人支；roll/nowTick 入参化保台架确定性）
    public static QuestItemDropRequest? TryQuestItemDrop(
        QuestObjectiveTable objectives, ItemTable items,
        ClientSession session, GameObject go,
        int monsterClass, int monsterLevel, int monsterMap, int monsterX, int monsterY,
        int rollMod10000, uint nowTick);

    // C · 非计数型通知桩（只计数 UnevidencedNotifyCalls）
    public static void NotifyLevelUp(ClientSession session);
    public static void NotifyMapEnter(ClientSession session, int map);
    public static void NotifyNpcTalk(ClientSession session, int npcClass);
    public static void NotifyItemPickup(ClientSession session, int itemIndex);

    // 20 个观察面计数器 + ResetCounters()（CombatPipeline 同款「数字要数不要记」）
}
```

门序与原版逐条对位（详见文件内 XML 注释）：状态门（`RequireIndex==-1` 或 `≤0xC7 ∧ state==RequireState`）∧ 职业门（`row[15+Class]≠0 ∧ ≤ChangeUp+1`）∧ Type/怪物类匹配 ∧ `Quantity > 当前计数`；当前计数的双门（`sess+1900==RequireIndex ∧ entry[0]==Index`，否则 0）意味着**未经 0xA2 接受初始化的任务永不被推进 —— 与原版同形，不是缺陷**。

## 三、已登记偏差（文件类注释 ①..⑧ 全文，摘要）

1. **组队支空转**：`(uint)PartyNumber ≤ 0x658F` ⇒ 原版走 `sub_14042A770/A230`；本仓无 party 表 ⇒ 计数（`KillPartyPathDeferred`/`ItemDropPartyPathDeferred`）不动状态。单人 `-1` 的无符号回绕已照抄（单人恰恰**不走**组队支）。
2. **计数写口借用 `TrySetCountForTest`**：`QuestProgressTable.cs` 本轮只读，唯一可用写口；语义 = 原版 `++entry[1]`（不动 `[0]`/`sess+1900`）。**请协调者合并时改名 `TryAdvanceCount`（或加同名生产口）并更新其注释**——一行改动。
3. **条目数 3 vs 5**：原版 `sess+1904` 是 40 B（5 条，`sub_1404230C0` 写/`sub_140431130` 读直证）；本仓 `Capacity=3`（S21 数据 Number∈{0,1,2}）。26 B 帧条目 3/4 恒空——数据面等价，结构面登记。
4. **`*` 列语义冲突（数据保真阻塞）**：掉落门必须消费 `[9]/[10]/[11]` 三列，而 `QuestObjectiveTable.Parse` 把 `*` 落 **0**；一手反证 = S13 `MemScript.cpp:185-190` 对 `*` 特例 **`m_number=-1`**（台账 02 行 353），且 `[9]==-1` 正是「按怪物类匹配」支的钥匙。**建议协调者把 Parse 的 `*` 改落 -1**（`QuestObjectiveTable.cs:166-171`，只读文件我不动）；本轮先消费原值 + `ItemDropStarColumnRisk` 计数可见化。
5. **消息/掉落生成描述符化**：`sub_1403EB490`（聊天通道）与 `sub_14034CF90`（21 参地面物品生成，尾参 22）未建模 ⇒ `QuestProgressNotice`/`QuestItemDropRequest` 描述符 + 计数，投递归接线方。
6. **攻击者解析归调用方**：原版钩子内部 `sub_1403C5880(monster)`（18 处调用的通用解析器）⇒ 本钩子收 `killer` 入参，接线点必须传「死亡结算语义下的击杀者」。
7. **副本任务管理器跳过**（`sub_140427320`，G4+ 另案）——计数。
8. **达阈值无独立动作**：原版完成发生在下一次 0xA2（`HandleQuestState` 满足支）⇒ 本仓只计 `KillThresholdReached`，不写位图。

另：26 B 帧 `[4]` = `QuestKillCountIndex` 低字节（`-1` 也放行 ⇒ `0xFF`，照抄）；节流字段 `QuestItemDropIndex(1912)/QuestItemDropTicket(1916)` 命中即写（原版同款时机）。

## 四、接线规格（★ 由协调者合入；本轮未改任何只读文件）

> 原版调用点（一手）：击杀钩子在怪物死亡结算 `sub_140409170` 内、Lua `BridgeFunction_OnMonsterDie` 之后（`sub_14042A520(v52, monster)`）；掉落钩子在死亡掉落链 `sub_1403C1540` 内，且 **`!questDrop && !normalDrop` ⇒ 任务掉落命中会短路常规掉落**。本仓尚无怪物死亡结算/死亡掉落管线（`CombatPipeline.ApplyDamage` 只落 HP 与 `Deaths++`），故两个钩子的接线都挂在「死亡结算管线落地处」。

### 锚点 ①（主锚）—— `S21-GameServer/src/CombatPipeline.cs:251`（`ApplyDamage` 的 `Deaths++;`）

`ApplyDamage` 是静态纯函数、无 host/表上下文 ⇒ 建议在 `CombatPipeline` 加一个静态回调（协调者文件，代码示意）：

```csharp
// CombatPipeline.cs 字段区：
/// <summary>怪物死亡结算回调（原版 sub_140409170 在 BridgeFunction_OnMonsterDie 后调
/// sub_14042A520(CQuest::MonsterKill) + sub_1403C1540 掉落链调 sub_140429F50）。宿主注入。</summary>
public static Action<GameObject /*attacker*/, GameObject /*monster*/>? OnMonsterDied { get; set; }

// ApplyDamage 内，`Deaths++;`（:251）之后：
OnMonsterDied?.Invoke(attacker, target);
```

### 锚点 ② —— `GameServerHost` 初始化处（起循环的 `RunAsync` 一带，EventLoop 接线锚同款区域）

```csharp
CombatPipeline.OnMonsterDied = (attacker, monster) =>
{
    ClientSession? killer = _sessions.GetByObjectId(attacker.Index); // 按宿主既有会话解析
    if (killer is null) return;
    var adv = QuestObjectiveHooks.MonsterKill(
        QuestObjectiveTable.Current, _itemTable ?? ItemTable.Empty,
        killer, attacker,
        monsterClass: GetGoInt(monster, "Class"),   // 原版 monster+180
        monsterName: GetGoName(monster));           // 原版 monster+142
    if (adv.Notice is { } n) { /* 聊天/通知通道落地后投递 n.Format()（sub_1403EB490，偏差⑤） */ }
    if (adv.KillCountFrame is { } f) { _ = SendToClientAsync(killer, f); }
    // 掉落链（原版短路语义：任务掉落命中 ⇒ 跳过常规掉落）：
    var drop = QuestObjectiveHooks.TryQuestItemDrop(
        QuestObjectiveTable.Current, _itemTable ?? ItemTable.Empty, killer, attacker,
        GetGoInt(monster, "Class"), GetGoInt(monster, "Level"),
        GetGoInt(monster, "Map"), GetGoInt(monster, "X"), GetGoInt(monster, "Y"),
        rollMod10000: Random.Shared.Next(QuestObjectiveHooks.DropRollModulus),
        nowTick: (uint)Environment.TickCount);
    if (drop is not null) { /* sub_14034CF90 对侧：走宿主地面物品生成（MapGroundItems），并 return 短路常规掉落 */ }
    // 后续（另案 G1）：adv.Advanced ⇒ 触发 0x0C/0x30 QuestKillCount 存档 GD。
};
```

### 锚点 ③（可选，通知桩）——升级/切图处
`NotifyLevelUp`/`NotifyMapEnter` 只计数，不接也不影响正确性；若要观察面全量，可挂在属性升级点与 `HandleMovement`/传送落地处。**`NotifyItemPickup` 明确不要接生产**（取证结论：拾取无写点，桩即答案）。

### 依赖的两个一行修复（只读文件，归协调者）
- `QuestProgressTable.cs:91` `TrySetCountForTest` → 生产口改名/加口（偏差 ②）。
- `QuestObjectiveTable.cs:166-171` `*` → `-1`（S13 MemScript 一手证据，偏差 ④）。

### DS 侧闭环（另案登记，不在本轮）
- 登录装载：`sub_1404230C0`（`CQuest::DGQuestKillCountRecv`）把 DS 回的 QuestIndex+5×(类,计数) 写进 `sess+1896/1900/1904` ⇒ 接线时把 `session.QuestProgress` 与 `LoadQuestKillCount/QuestKillCountIndex` 属性一并装载。
- 落库：G1（0x0C/0x30 写侧，DataServer `CQuestHandler` + 主树已有未入库的 `CQuestKillCountSaveHandler.cs`）。

## 五、验证记录

| 项 | 结果 |
|---|---|
| `dotnet build S21-GameServer/src/MuServer.GameServer.csproj -c Debug` | **0 警告 0 错误** |
| `--self-test` | **SELF-TEST PASSED · ASSERTIONS EXECUTED: 5966**（= 基线，零回归；本轮未动 SelfTest.cs，新文件无生产调用者）|
| `--golden-test` | **GOLDEN-TEST PASSED 31/32**（1 已知偏差 `live-character-list-amon-53B` = 基线同条）|

## 六、证据引文（3-6 条关键）

1. `ida_pseudo/GameServer_pseudo/shard_016.json#0x14042a520` —— MonsterKill 全文：行门链 + `++*(_DWORD *)(v16 + 8 * n0x658F_3 + 4)` 写点 + `"%s %d/%d"` 消息 + `sub_140431130` 帧；`(uint)(sess+692) ≤ 0x658F` 组队分支。
2. `ida_pseudo/GameServer_pseudo/shard_016.json#0x140431130` —— 26 B 帧全文：`n485890753=0x1CF61AC1` ⇒ `C1 1A F6 1C`、门 `a2[475] ≥ 5 return`、5×(word+byte) + 栈洞。
3. `ida_pseudo/GameServer_pseudo/shard_016.json#0x140429f50` + `shard_015.json#0x1403c1540` —— MonsterItemDrop 全文（`[9]==-1` 按类 / 等级区间、`[11] ≤ rand%10000` 跳过、持有门、30 s 节流 `sess+1912/1916`、`sub_14034CF90(...,22)` 生成）+ 调用点 `!quest && !normal` 短路链。
4. `ida_pseudo/GameServer_pseudo/shard_016.json#0x140409170` —— 怪物死亡结算调用点：`BridgeFunction_OnMonsterDie` 之后 `sub_14042A520(v52, p_n0x658F)`。
5. `_功能面对照/05a-任务系统.md` §G2（行 178-185）—— 缺口定义与「事件→计数→存档→判定」闭环清单；§G1（行 169-176）—— DS 写侧另案。
6. `_三季逐函数对比/02-逐函数对比台账.md` 行 353 —— S13 `MemScript.cpp:185-190` `*`→`-1` 特例（偏差 ④ 的一手反证）；行 355 —— `CheckQuestRequirement` 四支与 S13 `GetQuestObjectiveCount` 同构（Type 面 = 0/1/2/4 的旁证）。

# CS · 移动步进接线（G11：MoveSpeed +978 / DelayLevel +604 → 步进时长）—— 本轮实装

> **交付物**：`S21-GameServer/src/MovementProtocol.cs`（唯一改动文件；`MapMoveEngine.cs` 零改动）
> **状态**：build 0 错 0 警；`--self-test` PASSED（**5966** 断言，与基线同数）；`--golden-test` PASSED **31/32**（1 已知偏差 `live-character-list-amon-53B`，与基线同一条）。
> **公共签名**：`MapMoveEngine` 全部 public/internal 签名**零变化**（Teleport 并行刀安全）；`MovementProtocol` 只**新增**成员，既有 `WalkStepIntervalMs` / `WalkPathState` / `WalkStep` 等签名与语义原样（SelfTest.cs:7741-7761 的既有断言全部不动、全绿）。
> **接线状态**：新 API 已备好，消费点在 `GameServerHost.cs`（本轮**禁改**）⇒ 接线规格见 §四，由协调者落。接线前运行时行为**零变化**（无人调用新 API）。

---

## 一、缺口（04a §G11，`_功能面对照/04a-移动视口传送与地图.md:285-291`）

原版每步时长 = 对象 `+978 MoveSpeed`（每拍**活读**）＋（`+604 DelayLevel ≠ 0` 时 +300ms）＋斜向 ×1.3。
我方 `TickWalkStep` 恒传 `state.BaseIntervalMs`（= 创建时快照的默认 250）与 `slowPenaltyFlag: false`（`GameServerHost.cs:4394-4395` 明写）⇒ 加速/减速在服务端权威推进上无效果，叠加距离门 15 与弹回链放大成「莫名被拉回」。

两字段**早已在属性表**：`GameObjectProperties.cs:273`（`MoveSpeed, 978, Kind.I16, 证据 0x140129de0`）、`:207`（`DelayLevel, 604, Kind.Char, 证据 0x14012a260`）⇒ 纯接线，零新增取证。

## 二、原版真值（一手伪码）

`ida_pseudo/GameServer_pseudo/shard_015.json:1 sub_1403CF400` 头段（同文 `.ida-mcp/dyn/_step8_tick3CF400_decomp.c`）：

```c
v2 = *((_BYTE *)v1 + 604);            // DelayLevel（BYTE）
v3 = *((__int16 *)v1 + 489);          // = *(WORD*)(obj+978) MoveSpeed 基础间隔
if ( (*((_BYTE *)v1 + (int)v1[100] + 496) & 1) != 0 )   // 该步方向字节 bit0==1（奇方向）
    v4 = v3 + (v2 != 0 ? 0x12C : 0);                    // 慢速旗 ⇒ +300ms
else
    v4 = (int)((double)(v3 + (v2 != 0 ? 0x12C : 0)) * *(double *)&qword_14083F8B8);  // 偶方向（斜向）×1.3
```

要点：**每拍活读对象两字段**（不是路径开始时快照）⇒ 中途速度/减速变化影响下一步。公式本体我方 step8 已逐位复刻在 `MovementProtocol.WalkStepIntervalMs`（奇偶方向、+300、×1.3 全对），本轮只补「读对象」这一半。

默认值出处：`0x1401f8f20` 的 `*(_WORD*)(v7+978) = 250`（对象创建默认写，二进制唯一硬常量）；玩家真值由入世 init `sub_1403C3150` 从对象模板 `+336` 拷贝（**模板链未建模**，登记见 §五）。

跨季旁证（`_功能面对照/15e-移动与世界模拟·第七季补列.md:172-180,186`）：S16 `PlayerCharacter.cpp:7839-7854` = `MoveSpeed + (slow?300) + 斜向×1.3 + 麻痹+50%`，与 S21 `+978/+604/1.3` **同形**；S9.5/S12/S13 玩家侧被常量 400 覆盖（`S95\user.cpp:813`、`S13\ObjectManager.cpp:711-722`）；OpenMU `PlayerMovement.cs:249-276` 按角色 `MovementSpeed`。15e 补列 #12 明写补法：「照 `WalkStepIntervalMs` 把 `MoveSpeed(+978)`/`DelayLevel(+604)` 接进 `GameServerHost.cs:4394`……纯接线，零取证成本」。

## 三、本轮新增（`MovementProtocol.cs`，行号为改后文件）

| 成员 | 行 | 语义 |
|---|---|---|
| `MoveSpeedFallbackCount` | :307 | MoveSpeed ≤0 ⇒ 回落 250 的次数（兜底路压力表） |
| `MoveSpeedUsedCount` | :310 | MoveSpeed >0 实际采用次数（模板链实装前恒 0） |
| `SlowPenaltyAppliedCount` | :313 | DelayLevel ≠0（+300 生效）次数（写侧未建模前恒 0） |
| `ResetStepIntervalCounters()` | :316 | 三计数清零（自检约定，同 `MapMoveEngine.ResetCounters`） |
| `ResolveWalkBaseIntervalMs(GameObject)` | :328 | 活读 +978；**≤0 ⇒ 回落 `WalkStepIntervalDefaultMs`(250)**（04a §G11 补实现要点明写「MoveSpeed 为 0 时回落 250，保持现行为」；回落值 = 原版对象创建默认写 `0x1401f8f20` 同值） |
| `ResolveWalkSlowPenaltyFlag(GameObject)` | :345 | 活读 +604 ≠0（伪码 `v2 != 0`） |
| `WalkStepIntervalForObject(GameObject, int stepDir)` | :362 | **接线总入口** = `WalkStepIntervalMs(活读978兜底250, stepDir, 活读604≠0)`，即原版头段逐拍活读口径 |
| `ReadGoNum`（private） | :370 | 按绑定名读数，与 `MapMoveEngine.GetNum` 同源同坑（`Kind.Char` 回 1 字符串须过 `GameObjectStorage.ToCharByte`；`Kind.I16` 走 `ToInt`；已核 `GameObjectStorage.cs:289/:341` 两转换器覆盖 short/string） |

另：`WalkPathState.BaseIntervalMs` 文档注释更新（:308 附近）——接线后 tick 侧走 `WalkStepIntervalForObject`，该字段降级为「创建时快照/兜底」，**签名与默认值不动**（SelfTest.cs:7761 断言 `BaseIntervalMs == 250` 不受影响）。

**不动的东西**（04a §G11 明令）：`WalkDiagonalFactor`(1.3)、`WalkSlowPenaltyMs`(300)、`WalkMaxStepIndex`(15) 硬门（原版病态，逐位复刻）——全部原样。

## 四、接线规格（协调者落，`GameServerHost.cs` 本轮禁改）

**唯一必改点** —— `GameServerHost.cs:4394-4395`（`TickWalkStep` 内；`go` 已在 `:4366` 就位且判过 null）：

```csharp
// 旧（恒 250 + 恒 false）：
        int intervalMs = MovementProtocol.WalkStepIntervalMs(
            state.BaseIntervalMs, step.Dir, slowPenaltyFlag: false);
// 新（逐拍活读 +978/+604，兜底 250）：
        int intervalMs = MovementProtocol.WalkStepIntervalForObject(go, step.Dir);
```

**可选同刀**（纯注释，不改行为）：
- `GameServerHost.cs:4346-4347` 的「未建模（登记）」句删去「+604 慢速旗（恒 false）、+978 玩家模板链（取二进制默认 250）」中的前半，改为「+604/+978 已接线（`WalkStepIntervalForObject`）；**模板链 `sub_1403C3150` 仍未建模 ⇒ MoveSpeed 无写者时兜底 250**」。
- `GameServerHost.cs:1295` 创建点 `BaseIntervalMs = MovementProtocol.WalkStepIntervalDefaultMs` **保持原样**（快照字段，接线后不再是消费点；原版口径是 tick 活读，不在 handler 快照）。

**接线即安全**：全仓现无任何 `MoveSpeed`/`DelayLevel` 写者（grep 全 src 仅 `GameObjectProperties.cs:207/:273` 两处表条目）⇒ 接线后运行时恒走「≤0 回落 250 + 旗 false」，**与接线前逐拍一致**（`MoveSpeedFallbackCount` 可证），符合「接线前 live 行为默认 OFF」约定；待模板链/减速 buff 写侧实装后自动生效。

**建议自检断言**（`SelfTest.cs` 本轮禁改，留给协调者）：
1. `ResolveWalkBaseIntervalMs(未写MoveSpeed的go) == 250` 且 `MoveSpeedFallbackCount == 1`；
2. `go.TrySet("MoveSpeed", (short)400)` 后 `ResolveWalkBaseIntervalMs(go) == 400` 且 `MoveSpeedUsedCount == 1`；
3. `WalkStepIntervalForObject(go(MoveSpeed=400), stepDir=0)` == 520（400×1.3，偶方向）；`stepDir=1` == 400；
4. `go.TrySet("DelayLevel", "\u0001")`（Kind.Char 写侧走 char）后 `WalkStepIntervalForObject(go, 1)` == 700（400+300）且 `SlowPenaltyAppliedCount == 1`；
5. `ResetStepIntervalCounters()` 三计数归零。

## 五、诚实桩 / 递延登记

| 项 | 处置 |
|---|---|
| 对象模板链 `sub_1403C3150`（模板 `+336` → 对象 `+978` 入世拷贝） | **递延**（未建模；兜底 250 = 原版创建默认写 `0x1401f8f20` 同值，`MoveSpeedFallbackCount` 计量） |
| `DelayLevel(+604)` 写侧（减速 buff/状态谁置位） | **递延**（全仓无写者 ⇒ 旗恒 false，`SlowPenaltyAppliedCount` 计量；置位来源未取证，不捏造） |
| 步进门 `sub_1403D53D0`（+130/+563/+560/+540==2 + 装备门） | 维持 step8 原状（恒放行，已登记），本轮不扩权 |
| MoveSpeed 为负值 | 并入 ≤0 兜底（伪码 `v3` 是有符号 short，原版直接用；负值在原版语义 = 立即步进，我方取保守兜底 250 —— 差异只在「字段被写坏」时出现，登记） |

## 六、证据清单

1. `ida_pseudo/GameServer_pseudo/shard_015.json:1 sub_1403CF400` 头段（`v3 = *(WORD*)(obj+978)`；`*(BYTE*)(obj+604) != 0 ⇒ +0x12C`；偶方向 ×`qword_14083F8B8`）——本轮已直读原文核对。
2. `.ida-mcp/dyn/_step8_tick3CF400_decomp.c`（同函数全文，含 15 步硬门与碰撞清态段）。
3. `_功能面对照/04a-移动视口传送与地图.md:285-291`（G11 全条：影响/补点/老季参考/真值/要点「0 回落 250」）、`:121`（「纯接线缺口」判词）。
4. `_功能面对照/15e-移动与世界模拟·第七季补列.md:172-180`（六季步进时长来源表）、`:186`（补法判词）、`:51`（S16 同形新证据）。
5. `S21-GameServer/src/GameObjectProperties.cs:207`（DelayLevel 604 Kind.Char）、`:273`（MoveSpeed 978 Kind.I16）。
6. 消费点现状：`S21-GameServer/src/GameServerHost.cs:4394-4395`（恒 250/false）、`:1292-1296`（创建快照）、`:4366`（`go` 已就位）。

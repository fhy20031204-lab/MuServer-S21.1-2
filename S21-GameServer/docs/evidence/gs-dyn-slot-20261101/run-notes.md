# R148 —— 卓越选项动态槽腿 + +228 有效旗重建面

## 一、动态槽腿（ItemOptionApply）
原实现把「固定的 236 号尾槽」当成 `obj+1365` 那条腿，方向是错的。
一手 `sub_14039DD30`（51 行）逐行结论：

| 腿 | 槽号源 | 槽域门 `(u8)(v-12) <= 0xE2` | 主码 ≤ 0x2BFF | `+228` | 耐久 ≠ 0 |
|---|---|---|---|---|---|
| 固定 0..11 | 循环 | — | ✔ | ✔ | ✔ |
| 动态 1/2/3 | `obj+1360/1361/1362` | ✔ | ✔ | ✔ | ✔ |
| 动态 4 | `obj+1365` | ✔ | ✔ | **✘（L47 只两项）** | ✔ |

代码：`ItemOptionApply.EnumerateOptionSlots(inventory, go)` + `ResolveDynamicSlot`。
映射：`+1360/1361/1362` → `ActiveSummonSlots.GetSourceSlot(0..2)`；`+1365` → `GameObjectProperties.DarkSpiritPos`（本轮新增常量 1365）。

## 二、`+228` 重建面（InventoryLedger）
原实现 `RebuildEquipmentOccupiedFlags` 只做固定 `0..11` 与 `236`。
一手 `sub_1404018B0` 的置位块实际覆盖：

1. `for (i=0..11) if (_valid(槽)) 槽+228 = 1`
2. `+73632 / +73944 / +74256`（= 236 / 237 / 238 三个固定尾槽）同款
3. `obj+1360 / +1361 / +1362 / +1365` 四条动态槽（各自先过槽域门）

`_valid` = `sub_140378EF0`：`return 主码 >= 0 && 主码 < 11264`。

⇒ 补 `237/238` 与四条动态槽；新增 `RebuildEquipmentOccupiedFlags(slots, go)` 重载。
**生产接线**：`CharacterRecalc.Recalculate` 入口先做该重建（原码在全部 pass 之前重写旗），
这样 `sub_14039DD30` 的选项扫描门与 `sub_1404018B0` 的顺序一致。

**未复刻（如实登记）**：原码同一批槽还有**清位**面（`sub_140393900` 复验失败 ⇒ `+228 = 0`），
依赖 `sub_140393900` 未建模判据 ⇒ 本仓不复制。

## 三、台架
- `--self-test`：ASSERTIONS **10842**（本轮起点 10831 ⇒ +11）
- `--integration-test`：PASS
- `--golden-test`：31/32 / 1 已知偏差（与起点一致）
- 新增断言：`SelfTestItemOption` 6 条（动态槽四腿语义）+ `SelfTest.VerifyInventoryLedger` 5 条（尾槽/动态槽旗）

## 四、变异（三支全部当场红）
1. `+1365` 腿补 `+228` 门 ⇒ `item-option: +1365 leg takes no +228 gate (got 0)`
2. 去掉动态槽域门 ⇒ 固定环与动态腿重复施加 ⇒ `phase a3=1 applies only 105 ⇒ +296 = 70 (got 140)`
3. 删掉 `SetEquipmentOccupiedFlag(slots[ExtraEquipmentSlot + 1/+2])` ⇒
   `Self test failed: 尾槽 237/238 的 +228 同样由重建面置位（旧实现只做 0..11 与 236）`

## 五、顺手订正的旧账（代码优先于文档）
`SelfTestItemOption` 第 11d 组原本把 18 号槽（Blade）放进背包固定区跑生产重算差分。
18 号槽**不在**原生扫描面（固定环只扫 0..11、动态腿只扫 `obj+136x` 指定的槽）——
旧断言是靠「236 号尾槽被硬当 `+1365` 支」的错实现才绿的。本轮改挂 `obj+1365 = 18` 后仍绿且语义对齐原版。

## 六、门
`python S21-GameServer/tools/preflight.py` ⇒ **18 道门全过**（G1/G2/G3/G8/G10 同轮转绿）。

# ds-merge 工作笔记（DS C 轮合并 lane，2026-10-24）

> 范围：把 `_三季逐函数对比/build/ds_roundC/results/DS-C*-结果.json`（750 条）验证并合并回写，
> 更新 `_功能面对照/impl/DS-功能面缺口对账-2026-10-24.md` §五。本文件只记过程与账，不改结论。

## 1. 接手时现状（11:16 核）

- 5 个结果文件结构完好：pack/judged/items 齐，条数 73/142/276/205/54（合 750），全部已判（无"待判"）。
- `apply_ds_roundC.py --apply` **已被先前执行过**（shards 11:08、verdicts.json 11:12）：
  750 条的 `audit_c`（pack/hold/why/counterpart/round=C）已在 shards 与 verdicts.json 落成。
- `tools/merge_verdicts.py` 重生幂等：重跑前后 verdicts.json 逐字节一致；224/224 批、4927 函数、0 problems。
- shards 无 git 跟踪、无合并前备份 ⇒ 先建 `build/ds_roundC/shards_backup_preC/`（224 个）再做修正。

## 2. 全量核验（750 条，0 错）

逐条比对 结果文件 ↔ verdicts.json：`audit_c.hold/why/pack/round` 全一致；
overall 全部符合映射（维持=合并前档；改判-X=X）。severity：15 条改判-有差均为"中"，非有差无残留。

合并前档认定：C1/C2/C3=旧季无对应（未复核旧季无对应包）、C4=我们多实现、C5=证据不足 32 + 有差存疑 22
（C5 包内 `category` 字段）。

改判口径抽查（01-对比规范.md）：108 条改判的 why 全过——码值/寄存器/跨代帧长/机制命名未作判据；
DDL 与运行时实现已区分；旧季自身 bug 只备注不判据。未发现误判。

## 3. overall 迁移矩阵（合并前 → 合并后）

| 合并前 | 合并后 | 条数 | 来源 |
|---|---|---:|---|
| 旧季无对应 | 一致 | 12 | C1 5 + C2 7 |
| 旧季无对应 | 有差 | 1 | C1 ReadStr@42 |
| 旧季无对应 | 旧季无对应 | 478 | C1 67 + C2 135 + C3 276（维持） |
| 我们多实现 | 一致 | 32 | C4 |
| 我们多实现 | 有差 | 9 | C4 |
| 我们多实现 | 我们多实现 | 164 | C4（维持） |
| 证据不足 | 一致 | 11 | C5 |
| 证据不足 | 旧季无对应 | 21 | C5 |
| 有差（存疑） | 一致 | 17 | C5 终审降级 |
| 有差（存疑） | 有差 | 5 | C5 重申成立 |

## 4. verdicts.json 分布

- C 轮前实测基数（逆推，总 4927）：有差 488 · 一致 1861 · 我们多实现 388 · 旧季无对应 2049 · 证据不足 141。
- C 轮后（现状，已验证）：有差 **481** · 一致 **1933** · 我们多实现 **347** · 旧季无对应 **2057** · 证据不足 **109**（总 4927）。
- 净变化：有差 -7 · 一致 +72 · 多实现 -41 · 旧无 +8 · 证不 -32。
- DS 侧（1755）：178→171 / 733→805 / 206→165 / 523→531 / 115→83。

**基数漂移解释**（报告旧稿基数 472/1838/380/2055/143=4888 条是 03-进度文档 10-21 历史值）：
其后 JS lane 加了 GJ01 批 39 条（有差 7/一致 5/多实现 6/旧无 21）+ P1-P9 轮重判 T0165-T0179 批
97 条既有 JS 条目（净 有差 +9/一致 +18/多实现 +2/旧无 -27/证不 -2）。两相抵后 C 轮前基数为上表。
DS 侧基数与报告 §二 原表一致，无需订正。

## 5. side 归一修正（ds-merge 执行，overall 零变动）

问题：C2/C4 lane 的 `counterpart` 为短格式路径（`S12 DSprotocol.cpp:6099` / `S13 GensSystem.cpp:9`），
apply 脚本前缀识别（`Sources S12` / `emulador-muemu-s13`）未命中 ⇒ 47 条改判项走了跨季分支：
overall 正确，但 s12/s13 侧判值未随 overall 归一（rule(sides)≠overall），`audit_c.cross_season` 误标 True。

修正（inline python，未新建脚本文件；写 shards 用与 apply 脚本相同的 dump 格式）：
- 对短格式 S12/S13 对手条目按 apply 脚本同款逻辑补 side 改写 + 未引用侧优先级归一（PRIORITY 同脚本）；
- 清除 99 条短格式对手的 `cross_season` 误标，改记 `audit_c.short_form_sidefix` 说明；
- 结果：63 处 side 改写、99 处标记清除、33 个 shard；**overall 变化 0、全局分布不变**；
- 修正后 108 条改判项 rule(sides)==overall 全部成立；重跑修正逻辑待改数=0（幂等）。

备份：`build/ds_roundC/shards_backup_preC/`（修正前 224 个 shard）。

## 6. 顺带发现

- `GuildExistsAsync@277` 合并前即 side/overall 不一致（两侧 有差/有差 而 overall=我们多实现，
  疑 A 轮"我们多实现 1 条"降级只改 overall 未动 side），C 轮改判-有差后自然一致。
- C4 指纹命中旧季 14 条去向：8 条改判（6 有差：GremoryCase/GuildExists/EventInventory/RestoreItem/
  Warehouse/ExtWarehouse；2 一致：WarehouseKey/AddP@105）+ 6 条维持。

## 7. 产物

- `_三季逐函数对比/build/verdicts.json`（经 merge_verdicts.py 重生，含 02-逐函数对比台账.md 副产物）
- `_三季逐函数对比/build/ds_roundC/shards_backup_preC/`（224 个备份）
- 报告：`_功能面对照/impl/DS-功能面缺口对账-2026-10-24.md` §五 重写、§二 总账 overall 列更新
- 未 git add/commit（主 agent 收尾）；未改任何结果文件与 .cs 源码。

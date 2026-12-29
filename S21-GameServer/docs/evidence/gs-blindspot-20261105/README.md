# GS 伪码盲区取证包（2026-11-05）

> 目的：把 2026-11-03 审计查出的「可达但未入账」函数里 **≥2KB 零痕迹**的那批，
> 按族逐个读出来、定名、登记，并把一手事实（帧字节 / 常量 / 字段偏移 / 配置全局）落成可复核的取证件。
>
> 口径：**A = 关键段逐行读过**；**B = 骨架级**（switch/门链/字段已抽，正文未逐行）。
> 所有地址均为 GS 镜像 `0x140000000` 基址；语料 = `ida_pseudo/GameServer_pseudo/shard_*.json`。

## 一、包内文件

| 文件 | 覆盖 | 级 |
|---|---|---|
| [01-翅膀合成族.md](01-翅膀合成族.md) | Wing2/3/4Mix、Relic4/5、4th/5th、MonsterWing、Mastery、PlusItemLevel、ItemOptionRate×2（12 个） | A（Wing2 全文）/ B |
| [02-DSF族.md](02-DSF族.md) | `CGReqDSFEnter`、`ProcStateNone`、`SaveWinnerPartyPoint`、`SetState_Ready` + helper（4+1 个） | A/B |
| [03-Arca与组队匹配.md](03-Arca与组队匹配.md) | `SetObelisk`、`ChkAuraUserHover`、`SwapLeader`、`DelPartyMember`（4 个） | A/B |
| [04-装载器四件.md](04-装载器四件.md) | ConfusionStone / MuHelperPlus / ItemCompensationLevel / Language（4 个） | B |
| [05-Boss技能Muun.md](05-Boss技能Muun.md) | NixiesBoss 效果、技能共享派发、Muun 目标校验 A/B（4 个） | B |
| [06-物品恢复与MuRummy.md](06-物品恢复与MuRummy.md) | RestoreItem 登记、MuRummy 牌面初始化/判定（2 个） | B |
| [07-消息生成与运行时.md](07-消息生成与运行时.md) | ArgumentSystem 消息拼装、sol2 对齐分配（2 个，后者为运行时） | B |

## 二、可交接的帧面（汇总）

| 域 | 帧 | 长度 |
|---|---|---:|
| 翅膀合成结果 | `C2 00 06 E8 01 rr`（rr：00 成功 / 01 概率失败 / 02 钱不够 / 07 材料不对） | 6 |
| DSF 入场 | `C1 11 DB 01 <res> <11B 名> <1B>` | 17 |
| DSF 准备广播 | `C1 05 DB 04 <1B>` | 5 |
| DSF 队伍状态 | `C1 5C DB 05 …` | 92 |
| DSF 准备名单 | `C2 <len BE> DB 07 …` + `32B×N` | 16+32N |
| Arca 方尖碑/光环 | `C1 1A F8 49 …` | 26 |
| Arca 玩家光环 | `C1 08 F8 37 <aura> <s1><s2><s3>` | 8 |
| 组队匹配应答 | `C1 06 EF 07 <res> 00` | 6 |

## 三、复跑

```powershell
cd S21-GameServer\docs\evidence\gs-blindspot-20261105
# 1) 落盘某函数的伪码（输出到 ./pseudo/0xADDR.c，行号与各文档一致）
python tools\dump_fn.py 0x140212BB0 0x1403DCBB0
# 2) 打印逻辑骨架（case/调用/常量）
python tools\skeleton.py 0x140212BB0
```

> 各文档里写的 `0xXXXX.c:行号` 均指上面 `dump_fn.py` 的输出文件；`pseudo/` 不随包提交（可重跑）。

## 四、边界（不要读成「全查完了」）

1. **没有全文逐行**：除 `Wing2Mix`（478 行）与 DSF 的 `SetState_Ready`/`ChkAuraUserHover` 关键段外，其余是骨架级。
2. **GS 总账只加了入口指针**（`GS缺口总账_2026-10-25.md` 文首 ★ 行）；§二 的 G-编号缺口**未逐条改判**，要按本包证据改判时须另起一刀（过 G18 表格门）。
3. **登记侧**：定名表 `.ida-mcp/_gs_naming_20261105.tsv` 承载本包 28 个盲区的名字；
   `gs_function_registry.tsv` 由 `gs_func_index.py --build` 生成（2026-11-05 实测 1,669 行、G8 绿）。
4. **仍是问号**：见各文档末节「仍未取证」——例如 26B Arca 帧 `[4..7]/[8..11]` 的语义名、
   DSF 92B 帧字段序、装载器的字段步长、Muun A/B 后半段。
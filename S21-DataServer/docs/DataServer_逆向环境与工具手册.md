# DataServer 逆向环境与工具

2026-11-03复核。进度只维护在[现状总账](DataServer_现状总账_2026-09-14.md)；本页只保留资产清单与复跑入口，工具操作见[tools/README](../tools/README.md)。路径均相对仓库根。

## 资产与真值

| 资产 | 用途 |
|---|---|
| `ida_pseudo/ds_pseudo/shard_*.json` | S21原版函数伪码13片/6,472支，主分发器`0x1400296E0`；键是小写VA、值是完整伪码文本，取函数体与grep表/列名不依赖IDA通道（与`S21/_s21_re/ida_export_2026-09-05/ds_pseudo/`同件，shard_000 SHA256相同） |
| `reverse-artifacts/analysis_outputs/ds_decomp.json` | 既有反编译语料，和IDA语料提取口径不同 |
| `reverse-artifacts/analysis_outputs/ds_headmap_full.json` | 原版路由基线，配合overlay使用 |
| `S21-DataServer/docs/dispatcher_route_overlay.json` | 已审核的路由精化与共享标签判定，角色见[架构手册](DataServer_架构与协议手册.md) |
| `S21-DataServer/docs/outbound_heads.tsv` | 当前源码出站点清单，候选集合不等于确定边 |
| `S21-DataServer/docs/semantic_reconcile_2026-10-25.tsv`、`head_dossier.tsv`、`igcn_ds_logic_map.tsv` | 机读证据；现行对照=`semantic_reconcile_2026-10-25.tsv`，历史带日期TSV只在取证包 |
| `ida_db/s20/`、`ida_db/s21/`、`.ida-mcp/` | 本地IDA数据库与通道脚本；可用性依当前环境，部分不随Git交付 |
| `dump/DataServerU.exe`、`dump/unpacked_dataserver.exe` | 发行包原件与脱壳件，机器码复核/扫描输入，用前记哈希 |
| `E:/MU单机/S21/奇迹 S21-1-2/MUPAK MUDEVS 21.1.2 英文原版一键端 20260813 非正式版/MUPAK` | 本机原版包（新克隆未必具备） |

本地资产可能被Git忽略，不保证重克隆可得；用前记哈希与版本，IDA库升级前留副本，二进制/薄镜像/部署副本分别标注。

三个取证包（`docs/evidence/`，含原字节与SHA256清单）分工：[历史取证包](evidence/DataServer_历史取证_截至2026-10-29.zip)收修复/验收叙事、逐支SQL/VA差异与多赛季对照；[语义对照历史包](evidence/DataServer_语义对照历史_截至2026-10-25.zip)收已删历史TSV（semantic_reconcile_2026-09-13..10-24、gap_reconcile_2026-09-13、`protocol_mapping_from_traffic.tsv`、`protocol_observed_quick.tsv`）；[动态枚举历史包](evidence/DataServer_动态枚举历史_2026-10-30.zip)收退役x64dbg指南全文。带日期内容是历史快照，不当当前缺口读。

## 检查顺序

1. 先跑生产构建、自检、集成及运行时inventory，命令见总账§五。
2. `dispatcher_reconcile.py`只回答可达性；`gap_reconcile.py`/`semantic_reconcile.py`是历史口径复算，不能替代当前完整性检查。
3. 需要字段语义时，按head/sub追原版分支、SQL、回帧赋值与发送目的地；不能用函数名/日志标签推断过程存在。
4. 原版隔离库对拍用[NativeAB](../tools/NativeAB/README.md)（步骤见其README），保留请求、实际回帧、比较窗口、SQL终态及清理结果。
5. GS联动还需核对真实生产调用者、回程消费与重连持久化，单一helper或台架绿不等于玩法可达。

新验证更新总账并链证据，已完成只留现值（逐轮叙事在git历史），不另建进度册；证据清单见总账§六。

## 通道与证据复用

按[新通道手册](../../文档/IDA_MCP新通道使用要点_2026-09-24.md)用`.ida-mcp/_idamcp.py`：只在TEMP工作副本开库、同文件不并发；S20/S21库最近成功查询4816/6494函数，open状态不能代替后续真实查询。

`build/ds-review-20261102/`保留两季主分发器、公会切片及既有验证，另有选角与feature45写点的`final-native.json`/`final-select.c`/`final-select-asm.json`（MCP日志`final-{native,asm}-mcp.log`）；本机产物不随Git交付，进度只看总账。

复跑边界：

- `(OdbcCommand)`强转handler不能由脚本库证明；异常可能被吞为失败回帧。金额夹具用带小数decimal核截断。
- 原厂备份、线上脚本、守卫建表和临时夹具不是同一schema；新增表后对拍只证明该schema条件。
- 机器码扫描用`dump/DataServerU.exe`，原件与脱壳件分开记哈希。
- 路由解析兼顾十进制case及if短路；运行注册、受理集、出站键和测试例数分开统计。发行包LiteSQL与系统MSSQLSERVER是不同实例，先探活，不抢端口。
- feature门关闭的A/B样本不能证明门开启分支无写入；`SelfTest.BatchS`验E7/02复制，不能用于04选角（同D-03前提，总账§3.1）。

# DataServer 工具入口

当前状态见[现状总账](../docs/DataServer_现状总账_2026-09-14.md)，结构见[架构与协议](../docs/DataServer_架构与协议手册.md)。

| 工具 | 用途 / 边界 |
|---|---|
| `DataServer.Rewrite --dispatch-inventory <json>` | 导出真实注册实例，无监听/SQL |
| `dispatcher_reconcile.py <json> --out <json>` | 原版路由＋overlay可达性，非语义完成率 |
| `gen_outbound_heads.py` | 重建生产源码出站清单；候选/运输转发单列 |
| `ida/export_dispatcher_headmap.py` | 从既有伪码离线重放顶层分派，记录输入哈希 |
| [NativeAB](NativeAB/README.md) | 现行原版双临时库A/B、选例、自检、SQL准备与证据规则 |
| `--isolated-db-test --config <ini>` | 新建/清理私库，验证结构与已点名回滚路径 |
| `check_clean_delivery.py --dotnet <SDK>` | 从Git index导出独立构建/自测；不包括未入index的修复 |
| `gap_reconcile.py`、`semantic_reconcile.py` | 历史分母复算；不作当前路由/验收完成率 |
| `ab_tool.py`、`ab_new.py`、`ab_write_new.py`、`ab80_write.ps1` | 历史对拍工具，先核两侧实例与脚本SQL副作用；当前用例优先用NativeAB |
| [动态枚举指南](动态枚举指南.md) | 旧x64dbg路线摘要与完整历史包，不承载当前进度 |

## 生成物索引（均可由脚本再生）

| 生成物 | 产出脚本 | 说明 / 读取方 |
|---|---|---|
| `protocol_mapping_observed.tsv` | `analyze_traffic_log.py` | 解析 `_cut_proxy.log`；`generate_coverage_report.py`、`protocol_coverage.py` 读它 |
| `protocol_observed_fixed.tsv` | `quick_protocol_enum_fixed.py` | 旧流量观测追溯，见[动态枚举指南](动态枚举指南.md) |
| `x64dbg_breakpoints.txt` | `gen_x64dbg_bp.py`（输入 `reverse-artifacts/.../ds_dispatcher_profile.tsv`） | `monitor_enumeration.py`、`verify_ready.py`、`simple_tracer.py`、`install_x64dbg.ps1`、`start_dynamic_enum.bat` 引用 |
| `protocol_enum_plan.txt` | `gen_x64dbg_bp.py` | 枚举计划文档，随断点表同源再生 |

## 历史证据包（../docs/evidence/）

| 包 | 分工 |
|---|---|
| `DataServer_历史取证_截至2026-10-29.zip` | docs/ 历史轮次报告（2026-09-13～10-29 对拍/NativeAB 轮次记录） |
| `DataServer_动态枚举历史_2026-10-30.zip` | 旧 x64dbg 动态枚举指南完整原字节 + manifest |
| `DataServer_语义对照历史_截至2026-10-25.zip` | 8 份历史 semantic/gap_reconcile TSV 与 `protocol_observed_quick.tsv` |

## 一次性脚本边界

`_cut_proxy.py`（A/B 切换代理；`_cut_proxy.log` 是多支分析脚本的输入格式）、`_cut_diff2.py`（镜像日志切帧对拍）、`ds_proxy.py`（最小单目标记录代理）、`ab_a2_retest2.py`/`ab_a2_retest3.py`/`ab_a2_final.py`（0xFB/A2 一次性 DB 复测；retest2 见 S21-GameServer 功能登记表证据列）：无当前主流程引用，留作取证。

`--self-test`为脚本SQL/回环TCP；真实SQL测试需要本地SQL Server与正确配置。工具完成不等于所有业务对拍通过，逐例看`results.json`和DB终态。夹具DDL不能当原版schema存在的证明。

本次整理验证及历史终裁证据见 [统一总账](../docs/DataServer_现状总账_2026-09-14.md) §五/§六（逐轮原文在 git 历史）。`--list-cases`/NativeAB自检不等于启动原版进程；fixture-test会修改临时SQL库，不能归入纯离线检查。

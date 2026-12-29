# JoinServer 历史复现与修复后回归证据

本目录保存2026-10-29复现与10-30修复验收，当前问题与修复结论查 [统一总账](../../JoinServer_总览_2026-10-27.md)（归档已退役，原文见 git 历史）。原始日志、TSV、哈希及D-C7-3调查全文保留。

## 证据时点

| 时点 | 文件 | 结果与解释 |
|---|---|---|
| 10-29修复前 | `build.log`、`self.log`、`integration.log`、`probes.log` | 当日探针退出0表示两缺陷复现：CAP peak=2；HWID两成功、count=2 |
| 10-30修复后 | `build-20261030.log`、`self-20261030.log`、`integration-20261030.log`、`probes-20261030.log` | 构建零警告零错误，自检366、集成370断言；探针退出0改为回归约束保持 |
| 10-30状态登记 | [audit_findings.tsv](audit_findings.tsv)、`sha256.txt` | 三项state均fixed；trigger/observed保留旧现象，source为修复锚点；哈希是当时快照，不代表未来源码 |
| D-C7-3调查 | [核清全文](D-C7-3_核清_2026-10-30.md) | 修复前调查快照：0x04/0x40分叉与0x02/0x03死值；当前四处已改0xFFFF；§5三条证据残留仍待证 |

## 复跑当前探针

仓库根执行：

```powershell
dotnet run --project S21-JoinServer/docs/evidence/join-audit-20261029/Probe.csproj -c Release
python S21-JoinServer/tools/reconcile_gap_ledger.py --check
```

`Program.cs` / `Probe.csproj` 引用当前源码，通过既有friend assembly访问internal；随机TCP端口、loopback准入、假仓库，不操作真实SQL。临时名单/输出位于 `build/js-review-20261029/`。

当前回归要求：CAP做60轮双端口竞争，peak=1且至少一轮实际准入；HWID屏障在 `GetMembStatAsync`，必须一成功1、一拒绝25、count=1，两个held均true。修复前屏障曾在 `GetAccountRowAsync`，不可直接搬回现码，否则可死等。

运行边界：原探针容量阶段固定35秒取消宿主，未将这个期限绑定到60轮实际进度。本次慢环境两次在完成前触及期限，后续ConnectAsync报10061；失败日志在 `build/join-doc-consolidation-20261030/probe.log` / `probe-retry.log`。本机另存仅将35秒延长为120秒的副本 `probe-extended/`；生产代码和此目录原探针未改，60轮及全部断言保持。

示例：

```text
CAP_REGRESSION maxConnections=1 peak=1 rounds=60 admittedRounds=60 held=True
HWID_REGRESSION limit=1 results=1,25 count=1 accepted=1 refused=1 held=True
AUDIT REGRESSIONS HELD: JS29-AUD-01 and JS29-AUD-02 stay fixed under the audited interleavings.
```

现有码另外有 `AllowConnectionConcurrencySelfTest` 原语不变量测试及双端口/未注册身份集成回归。假仓库、有限交错和历史真库结果均不能替代真GS＋真实客户端验收。

# S21 EXDataServer SQL契约与验证

当前业务边界见 [主账](../docs/EXDataServer_现状总账_2026-10-25.md)，资金/台账执行顺序见 [技术手册](../docs/EXDataServer_协议与持久化手册.md)。2026-10-31已将003应用于部署库（localhost,1433/MuOnline——部署 ODBC DSN 与 2026-11-05 G13① 改后的 EXDS ini 同一端点，唯一索引生效、0行去重，记录见修复归档）；000/001/002沿用既有部署状态，本轮未重放。

## 对象与升级顺序

在明确选择的MuOnline兼容目标库中，按000→001→002→003执行；脚本使用GO分批，现有脚本按SQL Server 2014语法编写。它们只覆盖EXDS依赖，不是整个GS建库方案。

| 脚本 | 职责与现有对象处理 |
|---|---|
| [000](000_exds_base.sql) | 从仓内DDL提取基础表/依赖表及过程，只创建缺失对象；来源和SHA-256在脚本头，已存在对象的列/过程体不会因此自动升级 |
| [001](001_wait_party_matching_s21.sql) | helper列、S21七参等待过程与等待成员查询；含ALTER PROCEDURE，会更新对应过程定义 |
| [002](002_personal_shop_s21.sql) | 个人商店、三币/扩展物品依赖及Gremory过程；按脚本的存在性条件创建/调整，不视为所有已有表结构修复 |
| [003](003_shop_wallet_ledger.sql) | 重写配套EXDSShopWalletLedger；追加Reserve/Settle/Refund/Deliver。2026-10-31起(ReserveKey,Kind)为唯一索引UX_EXDSShopWalletLedger_ReserveKey_Kind：应用时先按Id保留首行去重历史重复，再替换旧普通索引IX_EXDSShopWalletLedger_ReserveKey |

SqlClient资金调整使用bigint扩展余额比较。钱包三向移动经 `ApplyShopWalletMovementAsync` 单连接单事务执行，**2026-11-02 起台账行即认领**：同一事务内先做 plain INSERT，由唯一索引 `UX_EXDSShopWalletLedger_ReserveKey_Kind` 仲裁，重复键（2601/2627）按「他事务已提交该移动」幂等返回；占位成功才动资金，动资金失败连占位一起回滚（EX-W01）。交付物品与 `Deliver` 标记同属一条事务（`DeliverShopPurchaseAsync`），任一写失败整批回滚并回 `864/BuyFailed`（EX-W02）。★ **2026-11-05 真 SQL 复跑已通（并发半边）**：LiveSql37 在真库上验证 8 路并发同键认领「只动一次钱」、同键重放幂等、资不抵借失败连占位回滚且重试可再占、重复日志行塌缩、恢复加载只看无 Settle/Refund 双生的 Reserve。★ **2026-11-06 EX-W02 失败腿 + 杀进程复跑真库例形已建**（主套件 55→69 checks + `--crash-replay` 新模式）：①交付失败腿在真库注入 CHECK 约束毒化第二批物品的五角星 INSERT——同事务里先落库的第一批物品行、GremoryCase 行与 `Deliver` 标记全部回滚、买家资金保持占用，调用层退款移动（`RefundShopReservationAsync` 同形）后买家复原、恰一条 Refund 行；成功镜像腿证交付+标记+五角星/Gremory/WingCore 同批落库、卖家 Settle 入账后开放预留归零。②`--crash-replay` 三段式（父进程→phase1 提交双预留+交付后等待→**真 `TerminateProcess` 整树杀**→phase2 新进程对同一库跑宿主自身 `RecoverOpenShopWalletReservesAsync`）12 checks 全绿：两预留带钱过杀、Deliver 标记与货物过杀、启动恢复把未交付预留退款给买家、已交付预留按净额入账给卖家、恰一条 Refund/Settle、恢复后零开放预留。**仍开**：带真实 GS/客户端的全栈逐断点崩溃注入（L6 厂商客户端现状进不了世界，见联动台账 §2.5.1）、跨 GS 经济一致性；修复前的交错复现与脚本见 [证据](../docs/evidence/repair37/sql-race-20261102.json)。

## 三种入口的范围

| 入口 | 实际对象与边界 |
|---|---|
| EXDS --self-test / --integration-test | 测试仓储/隔离TCP宿主；本次已复跑，不要求真实业务库，不证明真实过程体 |
| EXDataServer.Rewrite.dll --config <ini> --check-schema | 读取ini所选目标库并查询sys.objects/sys.parameters及helper列存在性；契约清单来自ExSchemaContract.cs，含003台账。检查对象、等待7参/创建13参及指定列/过程存在，**2026-11-05 起另验 003 唯一索引 `UX_EXDSShopWalletLedger_ReserveKey_Kind`（is_unique=1）**；仍不核验每列类型、过程体或数据正确性；不执行安装 |
| verify_repair37.ps1 -SqlConfig <ini> | 使用配置连接服务器，LiveSql37创建自有随机EXDS37_*库、应用测试脚本/写测试行/执行过程，最后删除该测试库；不会替目标业务库应用脚本。**2026-11-05 起 LiveSql37 装全部 000..003**，契约计数改按 ExSchemaContract 动态长度（17 表/24 过程），并新增 003 台账真库检查组（认领/并发/回滚/恢复）——旧的「只装000..002、硬编码16张表」口径作废。★ **2026-11-06 起脚本自带 `exds-build`/`gs-build` 两阶段**（binx/ 下的 EXDS/GS 产物由脚本自建，干净克隆不再依赖上一轮的残留二进制），`-SqlConfig` 时先跑 sql37 主套件再跑 **`sql37-crash`（`--crash-replay` 杀进程复跑）**；崩溃/杀进程注入的工具形态即此，全栈（带真实 GS/客户端）注入仍开 |

Program当前schema失败提示已列完整000→003（2026-10-31订正）。旧verify脚本默认DotNet绝对路径依赖本机，可用-DotNet显式指定；~~它还含GS专项与夹具准备假设~~ **2026-11-06 两半都已闭**——路径半边：EXDS/GS 的 binx 产物改由脚本内 `exds-build`/`gs-build` 阶段自建；夹具半边：`gs-personal-shop` 台架的 `ShopPurchaseRecovery` 目录枚举改为枚举前自建（`IntegrationSelfTest.ShopPurchase.cs`，全新 binx 输出目录不再 `DirectoryNotFoundException`，当场全套复跑转绿），另把 `Invoke-RepairStage` 的原生命令重定向改在 `ErrorActionPreference='Continue'` 窗口内执行（`missing-config` 这类**预期失败**阶段的 stderr 不再把脚本打死，阶段判定仍是退出码）。GS 专项用例其余假设见 [跨侧说明](../../Common/CrossServer.Tests/README.md)。脚本存在不代表整套已通过。

隔离SQL工具历史运行示例（本次未执行）：

```powershell
powershell -File S21-EXDataServer/tools/verify_repair37.ps1 -DotNet C:/Users/apple/.dotnet/dotnet.exe -SqlConfig S21-EXDataServer/src/EXDataServer.ini
```

工具使用SQL Server实例上的建库权限，结果落build/exds-repair37。输出只引用日志/结果，不复制部署凭据。已有历史隔离SQL入口通过，不替代目标库完整验收。

基础DDL重提取需具备原始输入文件；下面会重写指定000脚本，不是本次整理操作：

```powershell
python S21-EXDataServer/tools/extract_base_schema.py build/ds_livedb_20261027/s21_muonline_create.sql S21-EXDataServer/sql/000_exds_base.sql
```

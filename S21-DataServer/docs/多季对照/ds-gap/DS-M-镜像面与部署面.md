# DS-M lane · 镜像面补判 + 台账收尾 + 部署面对照（2026-10-24）

> 只读对照 lane，零源码改动。产物：本文件 + `DS-M-结果.json` + 证据扫描件 `_M_registry_scan.json` / `_M_exe_strings.json` / `_M_wz_procs.json`。
> 对照列：S21 主侧（`S21-DataServer/src`）· S20 镜像树（`S20-DataServer/src`）· S12（`E:\IGCN S21\Sources S12\DataServer\DataServer\`）· S13（`E:\IGCN S21\emulador-muemu-s13\source-files\DataServer\DataServer\`）· S17/S18/S20 部署面（MUDevs 同血统，仅二进制+ini）。
> S16 无独立 DataServer（`E:\IGCN S21\参考-S16-Legend\` 仅 Client/Common/ConnectServer/Databases/Game/LoginServer，本轮 ls 实证）；S9.5 源码在 `E:\IGCN S21\IGCN-S9.5-完整版\zSources\DataServer\` 备查未动用（ini 键面无对应不上的职责）。

---

## 一、S20-DataServer 镜像树 4 个零判定文件补判

方法：先 `diff` S20 与 S21 同名文件，一致则直接继承 S21 侧既有台账判定并注明；差异再逐行定位。

| 文件 | 镜像 vs 主侧 | 判定 | 继承的旧季判定 | 双证据 |
|---|---|---|---|---|
| `HeadCensus.cs`（46 行） | **一致**（diff 全等） | 一致 | 旧季无对应 ×8（台账 T0076）：S12 收帧径直 switch 分派无 head 统计设施 | `S20-DataServer/src/HeadCensus.cs:23-27` == `S21-DataServer/src/HeadCensus.cs:23-27`；verdicts.json T0076（Record@23 等 8 键）；`DSprotocol.cpp:641` |
| `IniDocument.cs`（52 行） | **一致**（diff 全等） | 一致 | 旧季无对应 ×4（T0077）：旧季无自研 ini 解析器，走 GetPrivateProfileInt/String | `S20-DataServer/src/IniDocument.cs:44-51` == `S21-DataServer/src/IniDocument.cs:44-51`；T0077（Load@7 等 4 键）；S12 `eDataServer.cpp:30-46/:157-163`；S13 `DataServer.cpp:60,66`（GetPrivateProfileString("DataServerInfo","DataServerODBC",...)） |
| `Program.cs`（159 行 vs 主侧 161 行） | **有差**：唯一差异 = 主侧多 2 行 `Handlers.GbkInit.Ensure()`（E 轮 P1-1，2026-10-24） | 有差（主侧演进所致，非搬运错误） | 旧季无对应 ×6（T0077）：S12 入口 WinMain（`eDataServer.cpp:73`），lpCmdLine 未解析，无 stop.request/状态文件契约 | `diff S20-DataServer/src/Program.cs S21-DataServer/src/Program.cs` → 仅 `10a11,12`（`S21-DataServer/src/Program.cs:12-13`）；T0077（Main@8 等 6 键） |
| `ServerLog.cs`（56 行） | **一致**（diff 全等） | 一致 | 继承 T0082：一致 ×6 + 有差 ×1（`Write@28`——S12 告警经 TLog::AddC 着色进窗口视图，主侧 [WARN] 标签落文件；S12 对应物 `TLog.cpp` LogInit@19/Add@325/AddC@371/AddHeadHex@479/~TLog@13） | `S20-DataServer/src/ServerLog.cs:28-39` == `S21-DataServer/src/ServerLog.cs:28-39`；T0082 全 7 键 |

**分布**：一致 3 · 有差 1。对账 §8.5 第 2 条「S20 镜像 4 文件零判定」就此闭合——镜像层 3 文件逐字节同主侧可直接引用既有判定；Program.cs 的 2 行差属 E 轮 GBK 修复在主侧落地、镜像未同步，`mirror_s20.py` 下轮搬运即闭合（缺口 M-5）。

---

## 二、HexCodec 4 条 G1 结论合并建议（只出建议，未动 shard）

现状：台账已有 T0072 键 `HexCodec::Decode@27`（判"一致"，audit_b B4-048 维持；批次清单登记该函数体 27-62 行）；DS-G1 四条的 key 分别是 `Decode@27`（同键相撞）、`Decode@38`/`Decode@47`（Decode 函数体内行锚，非函数入口）、`HexCodec@接线`（非函数键）——而 `merge_verdicts.py --check` 以批次函数清单为 key 母集，故按现形态并入必撞/破口径。

**建议（3 行）**：
1. 不改 batches/shards，把 4 条结论以 `audit_c` 备注挂到 verdicts.json 现有 T0072 键 `HexCodec::Decode@27` 上：`{pack:"DS-G1-HexCodec", round:"C", verdict:"主判印证+两条P2补差", why:"①Decode 与 FUN_1400621d0 公式/终止/容量一致（印证 T0072+audit_b）；②P2 非法字符白名单有差（原版 ds_all_functions.c:65228-65232 对非 NUL 硬算垃圾）；③P2 缓冲上界有差（:65201/:65213 计数==Size 仍先写=越界 1 字节 UB，主侧收紧）；④接线一致（CLabyrinthHandler.cs:68、CPersonalShopHandler.cs:357/361/458）"}`。
2. 两条 P2 若 defects 总账（495）未计入则补登 +2，条目正文（gap/evidence 全文）继续留在 `DS-G1-结果.json` 作母本，audit_c 里放指针。
3. 备选不推荐：新开 mini 批次 GDH01 用 `::Decode@27#sub1/#sub2` 后缀键——会造成「批次集 ≠ 索引函数集」的口径破坏，且 45→49 的函数基数会虚增。

---

## 三、最新代码计数刷新（E 轮修复后台账数字过时处）

### 3.1 CaptureOnly
- **`if (_options.CaptureOnly` 语句现值 = 195**（G5 口径当时 194，**+1 = E 轮新文件 `WeeklyRollLoops.cs:99`** 自带循环守卫）。
- 构成：**return 型早退 192** = 191 处 `if (_options.CaptureOnly) return;` + 1 处 `return Task.CompletedTask;`（`Handlers/CPentagramSystemHandler.cs:130`）；**定时循环 continue 守卫 3** = `DataServerHost.cs:850`（ItemDropLimit 重置）、`:910`（Restore 过期清扫）、`WeeklyRollLoops.cs:99`（周任务，新）。
- 非守卫引用：`DataServerHost.cs:187`（NullDbConnectionFactory 选择）、`:656/:719/:1030`（日志/状态页）、`RegistrationHandler.cs:75`（三元 itemCount）。
- **默认值未动（P0-1 仍成立）**：`DataServerOptions.cs:26` `= true` + `DataServer.ini:15` `CaptureOnly = 1`。

### 3.2 注册表与通配键（DataServerHost.cs 静态机检，脚本：`_M_registry_scan.json`）
- 有效注册 **320** 处（源文件 `.Register(new` 共 323 处，剔除 3 条注释行 `:373/:380/:381`——正是对账所疑 0x18/0x30×2、0x18/0x31×3 的来源）。
- **独立键 320 · 键冲突 0 · 覆盖事件 0**（HeadDispatcher 覆盖即 WARN，运行时 ConflictCount=0）。
- **head 级通配键（SubHead=null）现存 59 个**，全清单见 `_M_registry_scan.json`（含 head/handler/host_line），最大的族：0x39-0x40/0x42/0x49/0x4A/0x4E/0x52/0x55/0xE3/0xEA/0xED（SqlTemplateHandler A 档 17 键）+ 0x00-0x09/0x30-0x34/0x81-0x89/0xE0/0xF6/0xF7/0xFE 等 40 键 + 0x70/0xE2（CLoginNotify）。
- 对比 G2 时代：键数随 E 轮新 handler 增长（320 注册/59 通配为当前真值），通配键无新增冲突。

### 3.3 Options 零读者清单（全属性重扫，grep 读者于 Options/Program/SelfTest 之外）
| 属性 | 声明 | 读者数 | 备注 |
|---|---|---|---|
| `BadSyntaxPath` | DataServerOptions.cs:15 | **0** | 旧账维持；能力由 `CRenameHandler.cs:44` 硬编码 `{"BadSyntax.txt","../dump/BadSyntax.txt"}` 承担 |
| `MaxServers` | DataServerOptions.cs:17 | **0** | 旧账维持（原版硬编码 20 槽，P1-5） |
| `DbServer` | DataServerOptions.cs:28 | **0** | **本轮新发现**：连接串 `Repositories/IDbConnectionFactory.cs:30` 实际只用 OdbcDsn/DbUser/DbPassword/Database；`:22` 注释宣称「无 DSN 回退」未实现——注释与实现不符 |
| EnableSymbolsOnName | :9 | 1 | 仅 `DataServerHost.cs:719` 日志读者（对账记法维持：功能门未接线） |
| AllowableIpListPath | :13 | 1 | `DataServerHost.cs:178` 用属性默认值；**Load() 不从 ini 装该键**——ini 若写 `AllowableIpListPath` 会被静默忽略 |
| 其余 14 属性 | — | 1~7 | 均有读者（RestoreOfflineTimeoutSeconds 7、OdbcDsn/UseControlIp/RestoreDay/Hour/Minute 各 2，余 1） |

### 3.4 逐函数台账基数
- verdicts.json 全仓 **4994** 条不变；其中 `S21-DataServer/src/*` **1822** 条——与对账 §2.1（GDS01 后 1755→1822）完全一致，**基数未漂移**。
- **仍未入台账的新文件 19 个**（对账 §2.1 口径）：
  - 业务面 ×2：`GameServerSlotTable.cs`、`WeeklyRollLoops.cs`（E 轮新增，**应补批次，建议 GDS02**）；
  - 台架批 ×17：`SelfTest.BatchA.cs` … `SelfTest.BatchQ.cs`（git `8d2a99c` 2026-10-23 / `44354bb` 2026-10-24 入库）。

---

## 四、S17/S18/S20 部署面对照（三层）

### 4a. ini 键面矩阵（[DataServerInfo] 节；exe 列 = 该键串在 DataServerU.exe 中命中数）

| 键 | S17.2-2 | S18.2-2 | S20.2-3 | S18-U exe | S20-U exe | 主侧 Load() | 主侧 ini |
|---|---|---|---|---|---|---|---|
| DataServerODBC | 有 | 有 | 有 | 1 | 1 | 有 | 有 |
| DataServerPort | 55960 | 55960 | 55960 | 1 | 1 | 有（缺省 55960） | 55960 |
| EnableSymbolsOnName | 1 | 1 | 1 | 1 | 1 | 有（缺省 true） | 1 |
| RestoreDay | **2** | **1** | **3** | 1 | 1 | 有（缺省 0） | 注释 |
| RestoreHour | 0 | 0 | 0 | 1 | 1 | 有（缺省 0） | 注释 |
| RestoreMinute | 无 | 无 | 无 | 1 | 1 | 有（缺省 0） | 注释 |
| MonsterSoulConverterPath | 有 | 有 | 有 | 1 | 1 | 有 | 有 |
| MonsterSoulConverterDayOfWeekly/Hour/Minute | 5/9/30 | 5/9/30 | 5/9/30 | 3 | 3 | 有（缺省 0） | 5/9/30 |
| ItemDropLimitPath | 有 | 有 | 有 | 1 | 1 | 有 | 有 |
| **BattlePassPath** | **无（代差）** | 有 | 有 | 1 | 1 | 有 | 有 |
| **ImperialGuardianRenewal×3** | **无（代差）** | 5/9/30 | 5/9/30 | 3 | 3 | 有（缺省 0） | 5/9/30 |
| UseControlIP | 无 | 无 | 无 | **0** | **0** | **有（主侧自创）** | 注释 |
| CaptureOnly | 无 | 无 | 无 | 0 | 0 | **有（主侧自创）** | 1 |
| DbServer/DbDatabase/DbUser/DbPassword | 无 | 无 | 无 | 0 | 0 | **有（主侧自创）** | 有 |

**结论：主侧缺的键 = 0。** 15 个原版键主侧 Load()（`DataServerOptions.cs:105-125`）全部读取——**ini 键面能力存在性缺口候选：无**。差异方向全部是「主侧多」：UseControlIP、CaptureOnly、DbServer/DbDatabase/DbUser/DbPassword 共 6 个自创键（原版 ODBC DSN 直连；AllowableIpList.txt/BadSyntax.txt 为硬编码路径无 ini 键，S13 `DataServer.cpp:80/82` 源码实锤，S18-U/S20-U exe 亦无 UseControlIP 串）。异名同能力：S13 `DataServerUSER/DataServerPASS`（`DataServer.cpp` GetPrivateProfileString）≈ 主侧 DbUser/DbPassword。S17 相对 S18/S20 少 BattlePassPath/ImperialGuardianRenewal 4 键 = S17.2 版本代差，非主侧缺口。

**S17 特别注记（取证发现）**：S17 目录的 `DataServerU.exe` 键串密文存贮（长度前缀+密文对形态，明文仅 `.\DataServer.ini`/`AllowableIpList.txt`/`BadSyntax.txt`/`ServerODBC`/`DayOfWeekly`），且内嵌 `C:\Users\marco\OneDrive\...\MuOnline-MultiVersion\SourceCode\eMU\DataServer\DataServer\ArcaBattle.cpp` 构建路径——**疑为第三方 eMU 重编译/替代品，非 MUDevs 原链**；S17 `DataServer.exe`（2022-09-15 MUDevs 原版）全键串 0 命中 = 加壳。⇒ S17 exe 键面证据 = **证据不足**，S17 ini 文件本身仍可用作部署面证据。

### 4b. 部署随行文件

| 文件 | S17 | S18 | S20 | 主侧 src | 结论 |
|---|---|---|---|---|---|
| AllowableIpList.txt | 有 19B | 有 19B | 有 19B | 有（E 轮已拷） | 四季 md5 同 `1f36f790…`（`0\r\n"127.0.0.1"\r\nend`）逐字节一致 ✓ |
| **BadSyntax.txt** | 有 13B | 有 13B | 有 13B | **缺** | **补清单第 1 项**：补 13B 空表模板 `//Syntax\r\nend`（运行时 `CRenameHandler.cs:44` 按 `BadSyntax.txt` 查找，缺文件不致命，补齐对齐三季部署形态） |
| Data\Event\BattlePass\BattlePass.xml | 无（代差） | 有 | 有 | 有 | 主侧版(15bd0d76) 与 S18(ad0ef443)/S20(aae434a0) **三方互异**——主侧数据来源既非 S18 也非 S20，需注明出处 |
| Data\Item\ItemDropLimit.xml | 有 | 有 | 有 | 有 | 主侧 == S18 同 md5(9c861be1)；S17/S20 季内数值各异（正常） |
| Data\Item\MonsterSoulConverter\…MissionInfo.txt | 有 | 有 | 有 | 有 | S17==S18(51f3ca72)；主侧(18807541)/S20(4098ff70) 各异 |
| LOG\（运行期产物） | — | — | 有（YYYY-MM-DD.txt） | ServerLog.cs 同构（LOG/ + PACKET_LOG/） | 无需随行 |

### 4c. exe 串快查（证据登记，不做深挖）

- DataServerU.exe distinct `WZ_*` 存储过程名：**S17-U 103 · S18-U 116 · S20-U 105**（清单 `_M_wz_procs.json`）。
- 与主侧 src 字面比对缺口：**S17-U 12 · S18-U 14 · S20-U 3**。S20-U 仅 3 条：`WZ_DevilSquareFinal_GetFinalPartyList`、`WZ_SaveITLGuildPoint`、`WZ_SaveITLUserPoint`；S18-U 另有 `WZ_BattleCore_*`×8、`WZ_GetLoadRestoreInventory`/`WZ_SetSaveRestoreInventory` 等。
- **证据等级：exe 串旁证**——proc 名不在主侧 src 字面 ≠ 能力缺失：对应 head 家族主侧均有 handler（DevilSquareFinal 0xFC/05、ITL、BattleCore、RestoreInventory），多以内联 SQL（SqlTemplateRegistry）/回显实现；是否要走同名 proc 归 SQL 面 lane 复核。

---

## 五、缺口/待办清单（分级）

| # | 级别 | 面 | 内容 |
|---|---|---|---|
| M-1 | 中 | 台账 | 19 个新文件零判定（业务 2 + 台架 17）；按 GDS01 先例补 GDS02，业务两文件优先 |
| M-2 | 低/中 | 代码面 | **DbServer 零读者（新发现）**：`DataServerOptions.cs:28` + `IDbConnectionFactory.cs:30` 连接串未用 + `:22` 注释失实——或删属性或补无 DSN 回退，二者择一 |
| M-3 | 低 | 部署随行 | 主侧补 `BadSyntax.txt` 空表模板；`BadSyntaxPath` option 与 CRenameHandler 硬编码路径宜统一 |
| M-4 | 低 | 台账 | HexCodec 4 条 G1 结论：以 audit_c 挂 T0072 键并入（§二） |
| M-5 | 低 | 镜像面 | S20 `Program.cs` 落后主侧 2 行（GbkInit），mirror_s20.py 下轮同步即闭合 |
| M-6 | 证据登记 | exe 串 | WZ_ proc 字面缺口 S20-U 3 / S18-U 14 / S17-U 12——登记待 SQL 面复核，不判能力缺口 |
| M-7 | 注记 | 部署面 | S17 代差（无 BattlePass 键/文件）+ S17-U exe 异源（eMU/密文）；BattlePass.xml 主侧版与 S18/S20 互异需注明来源 |

**最重 3 条**：M-1（台账完整性，含 2 个业务文件）＞ M-2（DbServer 零读者 + 注释失实）＞ M-3（BadSyntax.txt 随行缺失 + 三方 BattlePass.xml 版本警示并入 M-7）。

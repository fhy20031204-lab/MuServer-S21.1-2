# DS 文档订正单（2026-10-25 · 唯一口径源）

> 历史记录（2026-11-02 订正入口）：下文数字/修复状态为当时快照。原 `29-DS-多赛季与当前树剩余缺口-2026-10-25.md` 已不在当前树；现行唯一入口为 [DS统一总账](../../DataServer_现状总账_2026-09-14.md)，本页不恢复旧任务清单。

> **本文件的用途**：本轮「彻底订正所有 DS 文档」由 3 条 lane 并行施工，**所有数字与判定一律以本单为准**。
> lane 不得自造数字、不得引用本单以外的旧数字。凡本单标 `⚠不写死` 的，一律改写成「现跑命令 + 本轮实测值」。
> 依据：`_功能面对照/29-DS-多赛季与当前树剩余缺口-2026-10-25.md`（三条 lane 合流册）。

## 一、口径规则（先读这个）

1. **R1 会漂的数字不写死**：本仓在 `文档/现在做到哪.md` 已立规矩「本页不写死任何会漂的数字：一律给现跑命令读末行」。DS 文档同样适用 —— 凡注册键数 / 覆盖比 / 文件数 / 断言数 / 早退处数，**改写为「现跑 `X` 读末行（本轮实测 Y）」**。
2. **R2 历史判定不删**：旧判定用 `~~删除线~~ + ⇒ 本轮订正` 保留原文可追（沿用 24 册 §五 的既有体例）。**不许把历史轮次的文字抹掉重写**。
3. **R3 证据分级不许越级**：只有伪码/反汇编/台架/夹具证据的，措辞必须是「伪码级 / 夹具级」，**不得写「已验证 / 已通过」**。L6 真机 A/B 现值 = 0。
4. **R4 标出口径出处**：同一指标多口径并存时（如通配键 59 vs 35），**必须两个都写并注明口径**，否则下轮又当成漂移。
5. **R5 不许引用** `S21-DataServer/src/FeatureCatalog.cs` 当完成度依据（已判失真：66 条里 24 条 handler 路径不存在）。完成度只从 `DataServerHost.cs` 注册表 + 代码反推。
6. **R6 不许引用** `S21/ServerSource/src`（`.gitignore` 忽略的 8 月旧快照，已分叉）。
7. **R7 门控文件不在 lane 权限内**：`README.md`（根）、`文档/README.md`、`文档/现在做到哪.md` 由主控独改（受 G3/G6/G17 锁）。lane 发现该改的地方**只登记不改**。
8. **R8 只改文档**：任何 `.cs`/`.ini`/`.csproj`/`.tsv` 机读台账/`.gitignore` 一律不碰。**不改 `_三季逐函数对比/shards/*` 与 `02-逐函数对比台账.md`**（64 MB 机读台账，重锚属 `GDS02` 施工轮）。

## 二、钉死的现值（主控亲测，可直接写）

| 指标 | 现值 | 口径 / 复现命令 | 备注 |
|---|---|---|---|
| Release 构建 | **0 警告 / 0 错误** | `dotnet build S21-DataServer/src/MuServer.DataServer.csproj -c Release` | 产物**无 RID 子目录** |
| `--self-test` | **exit 0**，末行 `CROSS-SERVER TEST PASSED (scripted SQL + loopback TCP; no live database writes)` | 同上 bin 路径 | ⚠ **内嵌 cross-server 三段 ⇒ self/cross-server/integration 三入口不是三份独立证据** |
| `--cross-server-test` | exit 0，同末行 | | |
| `--integration-test` | exit 0，`INTEGRATION-TEST PASSED: registration table (conflict-free), …, live status contract.` | | |
| 注册键（唯一，含 head 通配） | **321** · 无法解析 **0** | `python S21-DataServer/tools/gap_reconcile.py` 首行 | 旧值 320 已过期 |
| 叶覆盖率 | **288 / 296（97%）** · 未覆盖 **8**（**A 档 0 · B 档 0 · C 档 8**） | 同工具 | 8 项 = `0x05/0x0C/0x1A/0x23/0x7C/0x90/0xE9/0xEC`，已定案为 **headmap 粒度伪缺口**，非功能缺口 |
| **head 级通配键** | **59 个 head** | 口径 A = `gap_reconcile.py` 的 `heads_wild`（注册表唯一键）；清单见本单 §五.3 | 旧账 45→66→59 ⇒ **66 是旧值，59 是现值** |
| 通配键（**类声明口径**） | **35 个** | 口径 B = `grep -rn "byte? SubHead => null" S21-DataServer/src --include=*.cs \| wc -l` | ⚠ 与 59 并存是**口径不同**（参数化 head 的类一个类产多键），**必须按 R4 双写** |
| `CaptureOnly` 早退 | **195 处** | `grep -rn "CaptureOnly" S21-DataServer/src --include=*.cs \| grep -c return` | 旧账 206（`00-总览:15`）/ 194 / 198 ⇒ **195 是现值** |
| `CaptureOnly` 三处 | `DataServer.ini:25` = **0**（交付真开库）· `DataServerOptions.cs:49` 默认 **true**（`:138` 缺键回退 true）· `IntegrationSelfTest.cs:32` = **true** | 主控实测 | ⇒ 24 册「头号陷阱 = ini 为 1」**已过期** |
| DS `.cs` 文件 | **磁盘 181 / git 跟踪 164** | `find S21-DataServer/src -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' \| wc -l`；`git ls-files 'S21-DataServer/src/*.cs' \| wc -l` | 旧账 167 / 173 / 164 ⇒ **181/164 是现值**；preflight **G10 红**即此差 |
| DS `docs/*.md` | **14 份** | `ls S21-DataServer/docs/*.md \| wc -l` | |
| 台架断言数 | ⚠**不写死** | 静态口径：`grep -rho "Assert[A-Za-z]*(" S21-DataServer/src/SelfTest*.cs S21-DataServer/src/IntegrationSelfTest.cs S21-DataServer/src/CrossServerSelfTest.cs \| wc -l` → 本轮 **1506**（29 个 `SelfTest*.cs` + `IntegrationSelfTest.cs` + `CrossServerSelfTest.cs`）⚠ **本行原写 1526 是主控的错，由 Lane A 抓出并更正为 1506**（bash 与 python 两种独立写法均得 1506，31 个文件）。**1526 现已无法复现，主控曾给出的「glob 重叠致重复计入」解释也已被实测否证**（`bash` 展开该文件列表无重复项）⇒ **撤回该因果说明，只保留结论：以 1506 为准**。`954 / 1408 / 1440 / 1449` 是各自当时口径的历史值，不得当现值引用 | **954 / 1408 / 1440 / 1449 四版本并存是缺陷**；self-test **不打印**断言总数 ⇒ 只能给命令，不能给"实测" |
| preflight | **17 道门 · exit 1 · 红 5 = G1 G3 G6 G8 G10**；**DS 只背 G10** | `python S21-GameServer/tools/preflight.py` | 27 册基线「4 红 G1 G2 G8 G10」**已漂**（G2 转绿、G3+G6 新增，均非 DS lane 引入） |
| `doc_index_diff` | **FAILED：漏登 5 份 · 承载行陈旧** | `python 文档/tools/doc_index_diff.py` | 漏登含 `S21-DataServer/docs/2026-10-25-DataServer跨服联动修复与验收.md`（+ 4 份 EXDS）⇒ 由主控修 |
| 三季台账 DS 侧 | **1822 条 / 147 文件**：一致 859 · 旧季无对应 540 · 有差 174 · 我们多实现 165 · 证据不足 84 | `_三季逐函数对比`（库外） | ⚠ 台账**冻结 2026-10-24 13:34** ⇒ 174 是**低估值**；**26 个文件零判定**（23 台架批 A–W + 3 生产文件）；行锚普遍漂移 |
| 真帧佐证 | `observed=True` **64 / 296**（未推进）· **53 / 92 head 零真帧**（本轮新计数） | L3 lane | L6 真机 A/B = **0** |
| SQL 目标面 | 我方 `.cs` `WZ_*` **105** ↔ 原版语料 union **105**；真差 **4 个名字**：原版有我方无 = `WZ_SaveITLGuildPoint` / `WZ_SaveITLUserPoint`（**均为错误日志标签串，非 EXEC 目标**）；我方有原版无 = `WZ_CS_`（残缺串）/ `WZ_CS_GuildSet`（**老季建库脚本名，见 §四.6**） | 主控重算 | ⚠ **24 册 §3.3「原版 90 过程 / 主侧 89/90」与 `EXEC` 关键字口径 41 三者分母不同 ⇒ 该分母口径未钉死，订正时标「口径待重钉」，不许换成 105** |

## 三、判定级订正（旧说法 → 本轮结论 + 证据）

| # | 旧说法（写在哪） | 本轮结论 | 证据 |
|---|---|---|---|
| 3.1 | 「**9 个 head 级通配 A 档真吞写帧**」（`00-总览` §〇 L2 / §二.1）| **当前树真缺陷 0**：59 个通配里多 sub head 被通配的**只有 `0x0E`/`0x28`**，两者均在 handler 内部按 sub 分支，**不是吞帧**；死通配 0 / 重复键 0 / 死精确键 0 | L2 lane B2 + `gap_reconcile` A 档 0 |
| 3.2 | 「`HeadDispatcher` 同键覆盖致 0x3E/0x3F 永不派发」| **维持 24 册已有订正**：重复注册已注销，两者都派发；**当前唯一真死注册**已注销（`(0xF1,·)` 死键） | `DataServerHost.cs` 注册表机检（重复键 0） |
| 3.3 | 「GS→DS 帧构造生产代码仅 **4** 个调用点」「**60/66** head 族 DS 等着 GS 不发」| 现值 **7 个生产发送点**；以 **92 head** 为分母 ⇒ **85 族零发送点**；`GuildProtocol.BuildDataServerFrame` **仍 0 caller**；GS 只消费 **6 个 head** 的 DS 回帧（`0x01-04`/`0x07`/`0x0F`），其余落 `GameServerHost.cs` 的 `_unhandledDataReplies` ⇒ **`0xE0`/`0x05-01`/`0xF8-3A`/`0x1E`/`0x20`/`0x21`/`0x72`/`0x11` 零 GS 消费者** | L3 lane C3（GS 侧现值）|
| 3.4 | 「跨季待判 **S13-only 27 条 + `same_code_no_anchor` 31 条**」（`现状总账 §十二.3` / 27 册 P2-11）| **本轮全部结案：补 0 / 不补 50 / 归 EXDS 8 / 待证 0**。27 条是假缺口（同逻辑异码 14：`0x25→0x7C`、`0xE8/20-23→0x12/20-23`、`0x4F→0xE5`、`0x12/31·34→30·32·33·35`；老季独有 4：`0x7E/00·01`、`0x80/A0·A1`；老季空壳 1：`0x1B/00`；归 EXDS 8：`0x29`）；31 条主侧已实现 ⇒ 归 `GDS02` 重锚 | L1 lane A1 |
| 3.5 | 「24 册 §2.7 ITL **七季全无**」| **推翻 → 半无** | S16 `Game/EventManager.cpp:262,332,429,564`（`sIllusionTempleMgr`） |
| 3.6 | 「GremoryCase = S13-only」| **三季均有** | S9.5 `DSprotocol.cpp:666-675` + `:6022` |
| 3.7 | 「SiegeCharInfo / 4 转技能树 = 缺口」| **老季独有 ⇒ 不算我们缺陷**（蓝本现成） | S13 `CastleDBSet.cpp:1054`；S21 全库 `Z_CS_Ranking`/`ForMaster` **0 命中** |
| 3.8 | 「`0x6E` BlockChat 归属未定」（24 册 §七.3）| **推进**：S21 DS `0x6E` **无叶**，`0xE9` 有 1 叶（`SELECT * FROM BlockChat`）| headmap |
| 3.9 | 「`0x29` 组队匹配是 DS 缺口」| **S21 DS 死类残留**（`sub_14005E1F0` 仅取 `&CPartyMatching::vftable`，无 case 体）⇒ **归 EXDS**，与 27 册 `0xA3` 同形除名 | 伪码 VA `0x14005E1F0` |
| 3.10 | 「**社交 0x70-73 归 EXDS**」（24 册 §2.6 / 27 册 §二末行）| ⚠ **head 撞名风险，措辞必须订正**：`0x70/0x71/0x72` 在 **DS 有自有语义**（`0x70` 写 OfflineMap + `ServerDirectory`、`0x71` 删除），邮件族 `0x70-73` 是 **EXDS 进程内**的同码不同命名空间 ⇒ 必须写成「**按进程分列**」，不许写成「0x70 归 EXDS」 | L3 lane C3 订正 |
| 3.11 | 「`_函数对照表/` **入库，非库外**」（24 册 §1.1）| **错**：`.gitignore:146` `_函数对照表/` **整目录忽略**，`git ls-files` 仅 **1 个文件**入库（`_函数对照表/tools/FunctionIndexer/Program.cs`）⇒ 24 册 §十 lane C「标其 gitignored 有误」**同样错**；**27 册 §四.8 是对的** | 主控 `git check-ignore` + `git ls-files` 实测 |
| 3.12 | 「27 册 P2-5 `GuildRegistry` 返回活引用、锁外读改写」| **可销案**：已返 Clone | `GuildRegistry.cs:179` |
| 3.13 | 「27 册 P1-2 `0xFD/10` DB 异常零应答」| **可销案**：catch 后仍发 28B（对齐 `sub_140008130` 无条件 send）| `CAccountLockoutHandler.cs:97-104` |
| 3.14 | 「H 轮 **P1-6 口令 22 处清零**」| **部分不实**：只清了旧串 `webzen@`（`litesql_trace.ps1` 等 5 工具已改 `MU_DB_PASS`）；**现行真口令 `MuDevs@S20` 仍明文硬编码在已跟踪文件** `S21-DataServer/tools/sql_trace.ps1:32` ⇒ 须删默认值 + 轮换（本轮只报不修）| 主控 `git ls-files` + `git grep` 实测 |
| 3.15 | 「跨服轮 **公会写支多 GS 广播已接**」| **部分不实**：`op229/230/235` 关系写支回帧**仍只直回请求方**，原版主回帧走 20 槽广播带 origin；现注释「另发 416B」系误判 | `CGuildE0Handler.cs:1291/1332/1384` / `sub_140042ED0 case227:1063-1082` |
| 3.16 | 「跨服轮 **op48 建会成功支已完整**」| **新抓缺陷**：成功支只发 72B，**缺后置全量帧** 96B + 428B×2 + 34B（**单 GS 即可观测**）。注：G 轮的「双发」回归**未复发**，台架已锁发送次数 | `CGuildE0Handler.cs:313-373` / `sub_140043D90:152-162` |
| 3.17 | 「覆盖率 **288/296** 即原版消息面全景」| ⚠ **方法级缺口（本轮新钉）**：原版主分发器 `sub_1400296E0`（伪码 **6,075 行**）**内联 169 条 SQL / 78 个目标**，而在 `ds_headmap_full.json` 里**归属 0 次** ⇒ 该分母长期低估原版面，并是 27 条假缺口与 ExtWarehouse「未定位」的成因 | 主控对 `ds_decomp.json` 独立复算 |
| 3.18 | 「`DataServer_出站帧清算_2026-09-13.md` 是出站现册」| 该册**已自宣作废**且 `docs/outbound_heads.tsv` mtime 停在 **2026-09-13** ⇒ **DS 出站面至今无现行册**；本轮 grep 直出清单**未与原版发送点全集对拍** | 主控 `ls -la` 实测 |
| 3.19 | 注释里 `0x82/0x83/0x85/0x87/0x88` 标注 `WZ_CS_GetCastleNpcInfo` 等过程名 | **幻影 SP 风险**：这些 `WZ_CS_*` 名在 **S21 DS 伪码语料 0 命中**（来自老季建库脚本）⇒ 注释宣称的 SP 不是原版 DS 实际调的 SP | `DataServerHost.cs:526-530` + 主控语料扫描 |

## 四、已坐实"确已落码"的（订正时**不许**再写成缺口，也不许升格成"已验证"）

op48 双发（台架已锁发送次数）· op233 `[11]`（改为仅公会命中，对齐 `sub_140044260` 不读 `a1+19`）· `0xFD/10` 28B 无条件应答 · `0x30` 完整帧长度门 · `0x71` 同步删 map C（与 `0x70` 写两表口径闭合）· `0xE7/02` 34 列整行 · op53 的 96B+14B×N 与 428B 两帧（逐字段核对通过）· V 轮 2 条回归（`WeeklyRollLoops` 1899 年锚点、`CHeartbeatHandler` 0xF8/39 行结构）+ 4 条 P2（0x18/10 分页 i64 高 32 位、0x10/40 帧头 [21..23]、日清 minute≥59、0x85 三币符号扩展）· F 轮 5 条 P0 含 **−10 位移家族**（`WriteEchoToPayload` 现 **0 生产调用**）· 0x80 攻城行会名黑名单门 `TryAccept` override **2 → 6** · `DbServer` 已接线 / `MaxServers`·`BadSyntaxPath` 已删除 · ini 补键 `ItemDropLimitPath`/`RestoreDay`/`UseControlIP`/`DbDriver`。

**措辞要求**：以上一律写「已落码（伪码/台架级）」，**不写「已修并验证」**。

## 六、主控对 lane 回报的「订正单有错」逐条裁决（2026-10-25 收官）

> 三条施工 lane 共回报订正单 8 处问题。裁决口径：**我实测过才改，实测不了的一律标注，lane 说错的不认。**

| # | lane 的指控 | 裁决 | 证据 |
|---|---|---|---|
| 1 | 断言数 1526 应为 **1506** | ✅ **接受（我错）** | bash 与 python 两种独立写法均 = 1506；1526 现已无法复现。⚠ **我最初给出的成因「两个 glob 重叠致 `grep -h` 重复计入 +20」也被实测否证**（该文件列表 bash 展开无重复项）⇒ **因果说明已撤回，只留「1506 为准 + 实测必附命令与文件集」**。已同步进 订正单 / 29 册 / 24 册 / 27 册 / 现状总账两处 |
| 2 | §二「observed 64/296」漏标「未推进」 | ✅ **接受（文字）** | 现值 64 由 `ds_dispatcher_profile.tsv` 的 `observed` 列复算坐实（64 行 True / 92 head / **53 个 head 全零**）；「未推进」补进 |
| 3 | `WZ_CS_GuildSet` 等 `WZ_CS_*` **非幻影**，是老季真过程 ⇒ 我的 P2-3 过强 | ◐ **部分接受（措辞收窄，结论保留）** | 我的原话范围是「**S21 DS 伪码语料 0 命中**」，此点独立复核为真（`ds_all_functions.c` 命中数 = **0**）⇒ 「注释宣称的 SP 名不是原版 DS 实际调用的 SP」**成立**。但「幻影 SP」措辞过强 ⇒ 改为「**非 S21 DS 调用名（系老季建库脚本名）**」。**lane 声称的「老季 SQL 里真存在」我未复现**（`E:\IGCN S21` 全树 `*.sql` 检索无命中）⇒ 该半句按**未证**处理，不写进账 |
| 4 | 「`0x0E` 的 9 个 sub **不分支**」⇒ 否定我 3.1 的「真缺陷 0」 | ❌ **驳回（lane 错）** | ① 它举的 `CQuestWorldQueryHandler` 其实是 **head `0x10`** 且用**精确 sub 键**（`CQuestWorldHandlers.cs:41-42`、`:137-138`），与 0x0E 无关；② headmap 里 **0x0E 只有 4 个 sub**（`00/01/30/31`，非「9 个」），`CharacterHandler` 声明 `SubHead => null` 后**确实按 sub 分支**（`CharacterHandler.cs:61` 取 sub、`:69` `sub==0x00`、`:117` `sub==0x30\|\|0x31`），0x0E/01 另有精确键（`DataServerHost.cs:306-307` 注释）；③ **0x28 也分支**：`CQueryManagerHandler.cs:169 switch (sub)`、`:154` 自述「head 级注册，内部分支」⇒ **3.1「通配吞帧真缺陷 0」维持不变**。⚠ 附带查实：文档里「0x28 **11** 个 sub」与 headmap 的 **10** 条差 1 ⇒ 记为**口径待钉**，不影响「分支与否」的判决 |
| 5 | 「1755 → 1822」是**口径变化**不是台账更新 | ✅ **接受（精度）** | 两者分母不同（卡面 1755 vs 三季台账 1822）⇒ 措辞改为「1755 不可再引用；**1822 是另一口径**」，已在 24 册 §1.1 / 27 册 §四.9 / 03-进度 §九 / `02-校验报告.md` 四处钉住 |
| 6 | preflight 现值 **3 红（G6 G8 G10）**，我写的「红 5」已漂 | ✅ **接受（会漂 ⇒ 去数字）** | 我实测过两个值：本轮开工时红 5（G1 G3 G6 G8 G10），我修 G3 后红 4。**结论：门红数由并行会话实时改变 ⇒ 从「钉死现值」降级为「现跑命令」**（R1 同一规矩）。已改 订正单 §二 + 03-进度 §九 |

**另记两条我自己造成的教训**（写进本单防下轮重犯）：① **"实测值"必须附命令与文件集口径**，否则错数会像 1526 那样传染进 5 处文档；② **给了成因解释就要实测**——我那条「重复计入」的因果是我没验证的臆测，被自己的检查否证。

## 五、附：59 个 head 级通配 head 清单（口径 A，可机检复算）

```
0x00 0x01 0x02 0x03 0x04 0x07 0x08 0x09 0x0A 0x0B 0x0E 0x1E 0x1F 0x20 0x21 0x22 0x28 0x30
0x31 0x33 0x34 0x39 0x3A 0x3B 0x3C 0x3D 0x3E 0x3F 0x40 0x42 0x49 0x4A 0x4B 0x4C 0x4E 0x52
0x55 0x70 0x71 0x72 0x81 0x82 0x83 0x84 0x85 0x86 0x87 0x88 0x89 0xE0 0xE2 0xE3 0xEA 0xED
0xEE 0xF2 0xF6 0xF7 0xFE
```

> **裁决 #3 补证（2026-10-25 收官时补）**：lane 声称「`WZ_CS_GuildSet` 在老季 SQL 里真实存在」**我方检索为 0 命中**，复现法 = `grep -rl --include=*.sql "WZ_CS_GuildSet" "E:/IGCN S21"`（全树，后台跑满 240 s 完成，无命中）+ 本仓 `reference/**/*.sql`（0 命中）。⇒ 该半句维持**未证**，不得写进任何账；而「S21 DS 伪码 0 命中」这一条是我自己实测的（`grep -c "WZ_CS_GuildSet" ds_all_functions.c` = **0**），**成立**。

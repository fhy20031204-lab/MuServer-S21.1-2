# DS-L2 · S21 DataServer 帧面/分支复核（2026-10-25）

> 只读审计。真值 = `ida_pseudo/ds_pseudo/shard_*.json`（经 `tools/pseudo_get.py`）+ `reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv`。
> 默认立场：不信任何"已修"声明，逐条回代码 + 对伪码。行号均为实读。

## 一页结论（哪些"已修"被证伪 / 坐实）

**坐实（B1 声称已修，回代码+伪码确认已落码且与原版同构）：**
- **op48 双发**（P0-1）：真已修。成功支收敛到 `ExecuteCreateGuildSendsAsync`（`CGuildE0Handler.cs:393-405`），成功只走 20 槽广播、请求方帧由 `BroadcastDevsFrameTaggedAsync`（`DataServerHost.cs:103-131`，`ActiveSlots()` 含请求方）恰发 1 次，不再额外直回；失败支只直回。台架 `SelfTest.BatchR.cs:422` 断言的是**发送次数**（`broadcastCount==1 && directCount==0`），不是旧的"两帧仅 [11] 不同"。与伪码 `sub_140043D90:135-151`（`v35 = j == i_1`）+ `:167` 失败单发同构。**未复发。**
- **op233 `[11]`**（P1-1）：真已修。`CGuildE0Handler.cs:1017 bool found = guild is not null;`、`GuildFrames.cs:543 f[11]=found`，成员名只入日志（`:1012`）。伪码 `sub_140044260:55 if(i_3)→:149 v6=1`，全函数不读 `a1+19`。同构。
- **`0xFD/10`**（P1-2）：真已修且同构。读支 SELECT 异常 → 走无行 INSERT（`CAccountLockoutHandler.cs:98-111`），Account 取 `a2+16`（`:177`）、LastAddress=NULL/HWID='None'（`:171`），28B 无条件回帧（`:113-114`，外层 catch `:118-134` 也尽力补发）。伪码 `sub_140008130:59(a2+32)/:68(fail‖SQLFetch==100)/:73-94(INSERT)/:286(无条件 send 28B)` 逐点吻合。
- **0x30 存档**（P1-7）：真已修。完整帧长度门 `IsCompleteSaveFrame`（`CCharacterSaveHandler.cs:52/:167`，`CharacterSaveLayout.cs:17 SaveRequestLength=9090`），<9090 拒收不写库（数据销毁级已解除）。台架 `SelfTest.BatchT.cs:49-57`。注：这是**主侧加固**（原版 `sub_1400239D0` 无门、裸读），已在 `:46-51` 登记为有意偏离。
- **0x71 删 map C**（P1-3）：真已修。`CHuntingEtcHandlers.cs:409` 删 `OfflineMap` + `:414` 同步删 `CQueryManagerHandler.ServerDirectory`；与 0x70 双喂两张表（`CLoginChainHandlers.cs:1027-1028`）口径闭合。原版三函数（`sub_14001B2C0/1B470/1B7E0`）同指 `DAT_1400b23a8`。
- **op53 两帧（96B+14B×N / 428B）**：真已落码、逐字段核对通过。`GuildFrames.cs:162-189`（96B 头：编号@12/名@16/会长@25/徽章@36/分数@68/类型@72/联盟@76/敌对@80/敌对名@84/成员数@93；成员行 14B：名 11B@0/状态 byte@11/serverCode u16@12；上限 `Take(80)`）对伪码 `sub_140044570:117-131`；`GuildFrames.cs:191-206`（428B：origin@10/type@11/count@12/名@13/编号@24/关系@28；type1 cap5、type2 cap1）对伪码 `sub_140044C60:42-125`。**96B 头 [10..11] 原版未赋值 → 主侧清零并登记**（`GuildFrames.cs:169-170`），属有意偏离。
- **V 轮回归全部已修**：`WeeklyRollLoops.cs:660-665 EpochAnchor` 现用 `now.Year`（1899 偏差解除）；`CHeartbeatHandler.cs:71-85` 0xF8/39 改**按列名**取（G_Name 8B+NUL / G_Number i32@12 / OuccupyObelisk u16@16 / ObeliskGroup u16@18）+ SP 失败不回帧（`:96`）；4 条 P2 全落：`CCashShop18Handler.cs:433`（[92..99]=(written<<32)|matched）、`CMuQuestHandler.cs:81`（0x10/40 帧头 [21..23]=req[23..25]）、`WeeklyRollLoops.cs:637`（日清 `Hour>=23 && Minute>=59`）、`CCashShop18Handler.cs:281`（0x85 三币 `(long)` 符号扩展）。
- **F 轮 5 条 P0 全部已修**：−10 位移类——旧相对偏移 helper `WriteEchoToPayload`（`CLoginChainHandlers.cs:33`）**现全仓无生产调用方**（机检 0），8 处读侧改绝对偏移（`resp[43]/[44..]`）；`CCastleNpcHandler.cs:87/:91` 0x84/0x89 回帧 sub=0x00（0x40 笔误解除）；`CLoginChainHandlers.cs:705-748` 0x12/20 sub=0x20 + 绝对偏移；`CFinalGapHandlers.cs:211/:215` 0x86 成功旗标 [12..15]=1 + 行@24+12i；`CPetItemHandler.cs:15/:51` 0x09 帧长 40+16n；`CQueryManagerHandler.cs:688/:692` 0x28/08 72B 无越界写（旧 `frame[72]` OOB→catch吞→永不回帧 解除）。

**证伪 / 部分不实：**
- **P1-6 口令清零**：❌ **部分证伪**。"webzen@ 0 命中"属实，但审计只扫了旧串 `webzen@`；**现行部署口令 `MuDevs@S20` 仍明文硬编码在跟踪文件 `S21-DataServer/tools/sql_trace.ps1:32`（`$Password = 'MuDevs@S20'`）**，`litesql_trace.ps1:15` 注释也复述该串。"22 处清零"未覆盖真值口令。
- **公会写支多 GS 广播**：❌ **未逐支闭合（P1-5 残留）**。op49/50/51/55/56/80/81/225/226 已接广播（请求方恰 1 帧，无双发复发）；但关系写支 **op229/230/235 仍 `connection.SendFrameAsDevsAsync` 直回请求方**（`CGuildE0Handler.cs:1291/1332/1384`），而原版对这三支的**主回帧（48B/28B/34B）本身就走 20 槽广播**（`sub_140042ED0` case 227 `:1063-1082`、`:956-977`、`:1004-1026`，逐槽 origin）。且 handler 注释"原版成功时另发 416B [7]=0xE8 跨服广播 ⇒ 未接"是**误判**——伪码里发的是同一 48B 帧的 20 槽广播，无独立 416B。

**新抓（本轮，帧面/语义级）：**
- **op48 建会成功支缺后置全量帧**：原版 `sub_140043D90:152-162` 在 20 槽发完 72B 后，还发 96B(`sub_140044570`) + 428B×2(`sub_140044C60`) + 34B(`sub_1400444B0`) 全量快照；主侧 `CreateGuildAsync`（`:313-373`）只发 72B。**单 GS 即可观测**：请求方建会成功后收不全公会名单快照。

**未变的 P0：**
- **P0-2 L6 真机/真库 = 0**：`IntegrationSelfTest.cs` 仍无真库通路；本轮所有"同构"均伪码/反汇编/台架级。
- **P0-3 交付不可从 git 复现**：❌ **仍红且恶化**。`git status S21-DataServer` 现 **24 个未跟踪文件**（旧账"9 个 .cs"已不够），含**生产源码** `GameServerSlotTable.cs`/`CFavoriteWarpExtraHandlers.cs`/`WeeklyRollLoops.cs` + `SelfTest.BatchR–W.cs` + 跨服轮新增的 `SelfTest.CrossServer*.cs`/`CrossServer*.cs` + `src/Data/` 启动载荷 + ini.template。只提交已跟踪改动 ⇒ fresh clone **编译失败 + BattlePass 装载处启动终止**。

---

## B2 模式普查（全量扫，现值）

| 维度 | 现值 | 判定 |
|---|---|---|
| head 级通配键（`0xHH/--`） | **59**（.tmp_ds_reg.txt，与 gap_reconcile 321 键/0 冲突一致） | 见下拆解 |
| ├ 死通配（head 不在原版 profile） | **0** | 无 |
| ├ 吞写帧通配（通配 head 覆盖原版多 sub 头） | **2**：`0x0E`、`0x28` | 二者均**内部按 sub 分支**，非静默吞：0x0E 分支 00/30/31 + 精确键 01（`CharacterHandler.cs:38/69/117`）；0x28 `QueryEntryAsync` 等逐 sub（`CQueryManagerHandler.cs:179/685`）。判 **非缺陷** |
| ├ 单支通配（原版该 head 无 sub 分流，含 0xE0 按 pkt[7] 内部分派） | **57** | 非缺陷 |
| 重复键 / 永不命中精确键 | **0** dup；死键 `(0xF1,0xF2)/(0xF1,0xF9)`、`CCashShop0FHandler(0x13,0x13)` 均已注销（`DataServerHost.cs:428/465`） | 闭合 |
| 缺门（原版有名黑名单门，主侧无） | 0x80 攻城写侧名黑名单门 override **2→6**（`CSiege80Handlers2.cs:291/356/387/417/458` + `CSiege80Handlers.cs:508`），覆盖 `FUN_140018700/189d0/18ba0/18d60/18f90/191c0` 全 6 段 | 已补齐 |
| fail-open 门 | `CheckSiegeGuildListAsync`（`CGuildE0Handler.cs:483-487`）DB 错→放行；伪码 `FUN_140048B50` 两支均 return 0 ⇒ **忠实原版**，非缺陷 | 已登记 |
| 异常吞噬不回帧 | `CCashShopPeriodicHandler.cs:75-85` 发帧已移出 try（SQL/越界异常也回 40+12n 帧）；0xFD/10 无条件回帧 | 主要点位闭合 |
| 大 count 短帧 | `CCashShopPeriodicHandler.cs:44-52` count 未与帧长求界，`BitConverter.ToInt32(b,40+8i)` 越界抛→被 catch→**仍回帧**（行数偏少）；原版裸读 UB 回满 count 行 ⇒ 帧长差异仅畸形输入显现 | 低 |
| 事务 | 仅 `WarehouseHandler.cs`（`BeginTransaction(:94/:298)`）+ `CQuestKillCountSaveHandler.cs` 用事务；op48 建会 4 语句**无事务**（与原版一致，P2-10）。仓内未见同 handler 半事务半裸写 | 一致 |
| `ExecuteNonQuery` -1 vs 0 | `WarehouseHandler.cs:124/:135` 仅 `==0` 回滚、`-1`(未知) 放行 ⇒ 与跨服轮口径"−1 按未知不误判 0"一致，未混用 | 正确 |
| 主侧多加门（须登记） | `CFamily0FHandlers2` 两处 `>=0` 扣币校验（G 轮已登记为加固非原版语义） | 已登记 |

## B3 分支完整度阶梯（现值，分母=296 可寻址叶子）

`gap_reconcile.py` 机检：**路由可达 288/296（97%）**；**未覆盖 8**（0x05/0x0C/0x1A/0x23/0x7C/0x90/0xE9/0xEC）——均为 **C 档粒度伪缺口**（主侧精确 sub 集 ⊇ 原版分支集，profile 把 head 的多 sub 记作"未命中"），A 档真空白 0 / B 档 sub 未命中 0。
- **已实装**（路由 + 支内分支齐）：绝大多数。
- **半成品（有路由但缺支）**：本轮新点名 ① op229/230/235 关系写支回帧未广播；② op48 建会成功缺后置 96B/428B/34B 全量帧；③ op225 成员槽状态反查走 SQL 兜底（`GuildRegistry` 无按名取成员 API，G/H 轮申报）；④ op56 公告按零结尾串而非 `req[19..78]` 60B 定长槽（注释申报，下轮改）。
- **原版 no-op**：0xE0 的 200+ 立即 return case（`IsOriginalNoOp` 覆盖）、0xFE 非 00/01/02 区、0x0F/0x13 等废弃 sub。
- **未覆盖**：8（全粒度档）。

---

## 新抓缺陷清单（file:line + VA + 症状 + 影响 + 建议）

| # | 严重 | 项 | 主侧锚点 | 原版 VA | 症状 | 影响 | 建议 |
|---|---|---|---|---|---|---|---|
| L2-1 | 语义 | op48 建会成功缺后置全量帧 | `CGuildE0Handler.cs:313-373` | `sub_140043D90:152-162` | 只发 72B，未发 96B+428B×2+34B | 单 GS 即观测：建会后公会名单不全 | 成功支复用 op53 的 `QueryMemberGuildAsync` 帧序（成员命中后 `0x36→E7→E7→0x35`） |
| L2-2 | 语义 | op229/230/235 回帧未广播 | `CGuildE0Handler.cs:1291/1332/1384` | `sub_140042ED0` case 227/228 `:1063-1082`/`:956-977`/`:1004-1026` | 直回请求方，原版 20 槽广播(带 origin) | 多 GS 下关系变更不同步（单 GS 等价） | 照 op49 范式接 `SendGuildResultAsync`，`origin` 双帧变体；订正"416B"注释 |
| L2-3 | 凭据 | 现行 sa 口令明文残留 | `tools/sql_trace.ps1:32`（+`litesql_trace.ps1:15` 注释） | — | `MuDevs@S20` 硬编码在跟踪文件 | 凭据入库/外泄 | 改 `MU_DB_PASS`；口令轮换（运维，旧串仍在 git 历史） |
| L2-4 | 交付 | P0-3 未落地 | `git status S21-DataServer`=24 未跟踪 | — | 生产 .cs + Data/ 载荷未入库 | fresh clone 编译失败/启动终止 | 显式路径 `git add` 24 件后提交（GS lane 钩子转绿后） |
| L2-5 | 帧面 | 0x12/20 类级 docstring 仍写旧布局 | `CLoginChainHandlers.cs:679`（vs 正确代码 `:705-748`） | `sub_140013AA0` | 注释 [13..14]=Score/[15]=GameState，实码 [14..15]/[16] | 误导下轮 | 删旧注释串 |
| L2-6 | 健壮 | 大 count 短帧行计数偏离 | `CCashShopPeriodicHandler.cs:44-52` | `sub_140015680` | count 未与 `b.Length` 求界 | 畸形输入行数少于原版（仍回帧，不崩） | `count = min(b[32], (b.Length-40)/8)` |
| L2-7 | P0 | L6 真机/真库对拍=0 | `IntegrationSelfTest.cs`（CaptureOnly） | — | 列名/参数/事务/帧形未真机证 | 全部"同构"仅伪码级 | 外部依赖，见 27 册 §六.3 前置 |

## 复核边界
- 只读；未改任何 `.cs`/`.ini`/既有条账。真机 A/B 未做（条件不具备）。op229/230/235 与 op48 后置帧的判定为伪码级（`sub_140042ED0`/`sub_140043D90`），未提升为真机验证。

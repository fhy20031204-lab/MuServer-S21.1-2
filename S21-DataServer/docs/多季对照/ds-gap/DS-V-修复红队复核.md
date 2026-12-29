# DS-V 修复红队复核（2026-10-24 · E 轮）

> 复核对象：`DS-缺口修复实施-2026-10-24.md`（44 文件 +1198/−383，P0×7 + P1×16）。
> 真值：`reverse-artifacts/analysis_outputs/ds_all_functions.c`（按地址定位）/ `ds_full_decompile.c`。
> 主侧：`S21-DataServer/src/`（当前源码，行号为复核当日实况）。
> 判定口径：只按职责与结构；码值/寄存器/跨代帧长不算差异；帧长/字段偏移/方向/SQL 列集算差异。
> 原版自身 bug 主侧处理正确 = 合规漂移。

---

## 一、一页结论

- **26 个复核项：复核通过 19 · 有差（微）4 · 有回归 3**。
- **新抓回归（修复引入/未修透）P1×2 + P2×4**，最重三条：
  1. **P1｜周滚动 nextRoll 锚点年份错（1899）**——原版 mktime 用当前年（滚动支还显式重算 tm_year=year−1900），主侧 `EpochAnchor` 固定 1899 年 ⇒ `WeeklyResetDate`（DB + 0xF2[16..23] / 0xF3[16..23] 广播）整体偏 ~127 年。实施报告"1899 锚点公式"与伪码不符（疑把 `isdst=-1` 误读成 `tm_year=-1`）。**滚动时机不受影响**（判据用 wday/hour/min），坏的是广播/存储值。
  2. **P1｜0xF8/39（0xF8/3A 应答）行结构错**——原版行 20B = G_Name(12B 文本区) + G_Number i32@+12 + OuccupyObelisk u16@+16 + ObeliskGroup u16@+18；主侧按 SQL 列序 0..4 读 **5×i32**：G_Name 是字符串列，`Convert.ToInt32` 抛 FormatException ⇒ 真实数据下 rows=0 全零体——**本次修复要消的"体全 0"症状在真库下依旧存在**，且即便列全数值，G_Number/OO/OG 偏移也全错位。
  3. **P2｜0x18/10 白名单分页 [92..99] 高 32 位缺失**——原版该 i64 =（写入行数<<32)|（白名单命中数），主侧只写命中数、高 32 恒 0。
- **登记偏差 7 条**：6 条确认（含 #6 属性名 `Enabled` **无需翻案**——伪码属性名是内联立即数、不可见，部署 xml 根元素实为 `<BattlePass Enabled="1">` 且判据=首字符 '1'，主侧一致）；**#5 登记错误**：0xF8/39 SP 失败时原版**不回帧**（FUN_140009EF0 返 0 → `(0&0xfd)!=0` 不成立），主侧回全零体，应改登记为偏差。
- 修复主体质量高：P0-3/P0-4/P0-7/P1-2/P1-3/P1-4/P1-5/P1-8/1-9/P1-10/P1-11/P1-13(0x18/30)/P1-14/P1-1 全部逐字段对上；P1-14 的 34 个存档偏移与原版 UPDATE 实参逐一吻合。

---

## 二、逐条复核表

| # | 项 | 原版证据 | 主侧证据（当前源码） | 判定 |
|---|---|---|---|---|
| 1 | P0-3 扩展仓 0x05/00 | FUN_140066f60@:68988-69416（pw 另查 :69340） | `Handlers/WarehouseHandler.cs:79-214` | **复核通过**。Number=req[24..27]分流、4 条 INSERT/UPDATE 逐字、32B ack（[6]=0x01=[8]=0x05 = `local_1802=0x50001`）、Ext 仓 `SELECT Items,Money`+pw 另查主仓、6040B 布局全对。微差（不可达路径）：列名缺失时原版 money 默 -1/pw 默 0xffff，主侧 0；resp[24..31] 主侧以 SessionStore AccountIndex 覆盖（应等 req[32..39]） |
| 2 | P0-5 0x18/06·08 纯读 64B/72B | sub_140015950@:15546 / sub_140015C10@:15660 | `CCashShop18Handler.cs:202-239` | **复核通过**。币位 52/56/60 与 60/64/68、无行三币 0、纯读（旧支 UPDATE…INSERT 已删）全对；`SELECT *`→命名 3 列语义等价 |
| 3 | P0-5 0x18/85 120B | sub_140016EC0@:16457-16624 | `CCashShop18Handler.cs:242-292` | **有差（P2 微）**。回显区逐段全对（重叠拷贝被直拷自然满足）；差异=三币原版为 i64 符号扩展（local_70/68/60 是 longlong），主侧写 i32——仅负币值时 [44..47]/[52..55]/[60..63] 差 0xFFFFFFFF |
| 4 | P0-6 0x18/10 白名单分页 1160B | sub_140015EE0@:15778-16455 | `CCashShop18Handler.cs:375-470` | **有差（P2）**。count=req[92]/列表 req[96..]、页号公式（命中/12+1）、行区[104]×88B、行内 9 字段、[83]/[84..88] 全对；**[92..99] 原版=（写入行数<<32)｜命中数，主侧只写命中数**（:428） |
| 5 | P0-7 0x18/05 40+12N | sub_140015680@:15426-15544 | `CCashShopPeriodicHandler.cs:37-105` | **复核通过**。count=req[32]、条目 req[40+8i]/serial=req[44+8i]、SQL 逐字、行 12B、40B 空回全对。合规漂移：[33..39] 原版为栈垃圾，主侧填 req 回显；循环内 SQL 失败原版继续（time=0），主侧丢帧 |
| 6 | P0-7 0x10/54 四态状态机 | FUN_140061870@:64845-64943 | `CPlayTimeEventHandler.cs:49-96` | **复核通过**。40B、四态 1/2/3/0+同拍 UPDATE rewardState=0、回显、CharacterIndex=req[40..47] 全对 |
| 7 | P0-4 0xFD/57 补偿列表 | FUN_14004f3d0@:50409-50630 | `CItemCompensationLevelHandler.cs:62-110` | **复核通过**。40+8N、[32..35]=行数、行 8B、SQL 失败回 40B 头、req[48..55] 全对 |
| 8 | P0-1 MSConverter 周滚动 | FUN_140057cb0@:57089-57545 + FUN_140057bd0 + FUN_140058a00 | `WeeklyRollLoops.cs:122-328` | **有回归（P1）**。任务位/生成式 clamp(rand%4,1,missionSize)+槽内判重、三条 SQL 逐字、0xF2 112B 布局、触发判据全对；**EpochAnchor 年份 1899 ≠ 原版当前年**（详见 §三 F1） |
| 9 | P0-2 IGRenewal 周滚动 | FUN_14004ea40@:49995-50274 + FUN_14004f110 | `WeeklyRollLoops.cs:332-463` | **有回归（P1，同 F1）**。rand()%5+1、SQL 逐字、0xF3 32B（[16..23]/[24..27]/[28]）、滚动顺序全对；锚点同年份问题 |
| 10 | P0-1 附带 日清/Labyrinth/CustomReward | FUN_140044e10@:42820-42960 / FUN_140053510 / FUN_14001d710 | `WeeklyRollLoops.cs:467-631` | **有差（P2）**。SQL 逐字（Creacte 拼写、单逗号登记偏差、41B blob、无 FROM 的 DELETE）、0xEC/01 与 0x77/09 广播全对；**IsDailyWindow 丢 minute≥59**（原版 23:xx 支须 min≥59，见 §三 F5） |
| 11 | P1-2 任务读支 0x0C/00 | FUN_140062400@:65323-65560 | `CQuestHandler.cs:37-97` | **复核通过**。无 QuestIndex 谓词、88B、[44]/[48..67]/[68..87]、无行 QI/MC=-1+KC=0 全对 |
| 12 | P1-3 IpAllowList | FUN_140008ba0@:6430-6600 → FUN_140066ca0@:68894；查表 FUN_140028fa0@:28330 | `DataServerHost.cs:171-183/778/1045-1112` | **复核通过**。失败=构造期致命、空表拒所有（旧全放行已反转）、引号剥离、UseControlIP=0 关闭支全对。微差：路径基准 BaseDirectory vs 原版 CWD；UseControlIP 缺省 true（原版缺省值未定位） |
| 13 | P1-4 装载失败致命 | FUN_14004f680→:50679 / FUN_1400106d0→:11757 | `DataServerHost.cs:207-213/189-193` | **复核通过**。两条 throw 与原版终止链同向 |
| 14 | P1-5/5b 20 槽表+定向转发 | FUN_1400291a0@:28447-28590 | `GameServerSlotTable.cs` 全文 + `RegistrationHandler.cs:61-98` + `DataServerHost.cs:67-143` | **复核通过**。两轮扫描（>10s 最老者→轮转回绕找空槽）、满槽拒连断开、AddServer 日志逐字、DelServer 摘槽留 tick、SendToServerCode/SendToSlot 单发全对。微差：拒连日志 "( %s:%d )" 主侧非逐字；0xE0 `BroadcastFrameAsync` 保持连接遍历（登记项，注释在但未标"有意偏差"字样） |
| 15 | P1-8 0xFD/20 20B | FUN_1400458e0@:43246-43281 | `CDeepDiveHandlers.cs:40-60` | **复核通过**。[12..15]=req[12..15]、[16..17]=请求方槽、[18..19]=req[16..17]、按 ServerCode 单发、找不到不发全对 |
| 16 | P1-9 0xFD/21 4224B | FUN_140045970@:43283-43310 | `CDeepDiveHandlers.cs:64-108` | **复核通过**。四段回显含 [4220..4223] 尾 dword 全对；合规漂移：[4216..4219] 原版栈残留→主侧 0 |
| 17 | P1-10 0xF8/51→52 | FUN_14000b800@:8420-8515 + FUN_14000ba20 | `CArcaBattleF8Handlers.cs`(CArcaMarkRankHandler) | **复核通过**。[12..15] dword、[16..19] 第 1 列、[20]=TopRank 行数 1..6、96B 榜单、bVar1&&cVar2 清零门（含 TopRank 无行）全对 |
| 18 | P1-11 0xF8/F0 | FUN_140024b20@:25077-25108 | `CHeartbeatHandler.cs:82-98` | **复核通过**。恒 14B、[10]/[12..13] 回显、全槽广播 |
| 19 | P1-12 0xF8/39→3A | FUN_140009db0@:7323-7435 + FUN_140009ef0@:7437-7555 | `CHeartbeatHandler.cs:45-80` | **有回归（P1）**。112B/[10]=行数/行基址[12] 对，但行结构错（见 §三 F3）；SP 失败原版不回帧，主侧回全零体 |
| 20 | P1-13 0x18/30 加币 | FUN_140016860@:16209-16310 | `CCashShop0FHandler.cs:44-100` | **复核通过**。Account 偏移 23/12、INSERT req[36/40/44]、加法封顶 0x7FFFFFFF（仅上界）、UPDATE 逐字、不回帧全对 |
| 21 | P1-13 0x10/40 行尾 | select_MuQuestInfo@14005ac00（ds_full_decompile.c:40515-40706） | `CMUQuestHandler.cs:56-64` | **有差（P2 微）**。行尾 [21..23]=req[23..25] 已补（与 G4 v23 反编译一致）；**同源帧头 [21..23]=req[23..25] 未补**，主侧恒 0（[18..20] 只到 req[22]） |
| 22 | P1-14 存档尾段门 | sub_1400239D0@:24526-24640（无长度门） | `CharacterSaveLayout.cs:35-44` + `CCharacterSaveHandler.cs:46-131` | **复核通过**。恒通过+零填充实装、标量越界保护；**34 个偏移逐一对账原版 UPDATE 实参全部吻合**（含 Money=48/Str=52/InventoryCoint=7408·0x689/LastGateIndex=9084/0x2380/0x2381/ExtWarehouse=7407）；合规漂移：<40B 仍丢（无法定 account） |
| 23 | P1-1 编码抽查 | G3 §二/§三清单 | 抽查 8 处 + 3 helper + Program.Main | **复核通过**。5 处真文本已 GBK（CBattleCoreE7:405/CRestoreOfflineList:195/CDeathRecords:285·308·318（'?' 钳位已删）/CBlockChat:104/RegistrationPushFrames:91-92）；3 处保持（CAccountLockout:47-48 IP/HWID、CWingCore:72 blob 直通、LabyrinthRewardClaim:142 日期）；helper（DataProtocol.Read/WriteFixedString、LoginChainUtil.ReadStr）已 GBK；`Program.cs:12` GbkInit.Ensure() 在 Main 入口 |

### 计数

- **复核通过 19 · 有差 4（P2×4）· 有回归 3（P1×2 + 涉及两 loop 同根因）**。
- 新抓问题分级：**P1×2**（1899 锚点、0xF8/39 行结构）＋ **P2×4**（0x18/10 [92..99] 高位、0x10/40 帧头 [21..23]、日清窗口 min≥59、0x85 三币 i64 符号扩展）。
- 合规漂移（不算缺陷，已留痕）：栈垃圾位→0（0x18/05 [33..39]、0xFD/21 [4216..4219]、0x10/40 [36..39]、0x03 行 [20..23]）、列缺失默认 -1/0xffff→0（多处 IsDBNull 支）、0x18/05 循环内 SQL 失败丢帧、0xFD/21 无效槽防御跳过、<40B 存档帧丢弃。

---

## 三、回归 / 新缺口明细

### F1（P1）周滚动 nextRoll 锚点年份错 —— WeeklyRollLoops.cs:650-661

- **原版**：`FUN_140057cb0`/`FUN_14004ea40` 的 mktime（thunk_FUN_14341393a）收到的 tm 由 localtime 填充，仅覆写 `min=0`（local_64）、`isdst=-1`（local_48，tm 偏移 0x20）；`tm_year`（local_54，偏移 0x14）保持当前年——**滚动支更明确重算 `local_54 = year - 1900`**（:50212、:57509），年合法性校验 `year+1900 ≥ 1970`（0x76c/0x7b2）也排除 tm_year=-1。锚点 = 当年当月当日 `HH:00:SS`（原版自身带 nowHour/nowSec 漂移，照抄即可）。
- **主侧**：`EpochAnchor` `new DateTime(1899, now.Month, now.Day, now.Hour, 0, now.Second)`。实施报告称"原版 1899 锚点公式"——**与伪码不符**，疑把 `isdst=-1` 误读为 `tm_year=-1`。
- **影响**：`WeeklyResetDate`（INSERT 落库 + 0xF2 [16..23] / 0xF3 [16..23] 广播）比原版小 ~4.0e9 秒；GS 侧若按该值做倒计时/显示则错乱。滚动触发判据（wday==DayOfWeekly && hour && min && 当日一次）不用该值，**节奏不受影响**。
- **修法**：`EpochAnchor` 年份改 `now.Year`（一行），2/29 跳过登记偏差保留。

### F3（P1）0xF8/39 应答体行结构错 —— CHeartbeatHandler.cs:45-80

- **原版**：`FUN_140009EF0` 按列名取 G_Name（strncpy 9 from 8 到行 +0，缺列清 0）、G_Number i32（行 +0xc）、OuccupyObelisk u16（行 +0x10）、ObeliskGroup u16（行 +0x12）——行 20B、≤5 行；`FUN_140009DB0` 只是把行 memcpy 进帧 [12..111]（伪码里 5×dword 拷贝是 memcpy 分解渲染，不是"5 个独立 i32 列"）。
- **主侧**：对 reader 列 0..4 各做 `Convert.ToInt32` 写入行 +0/+4/+8/+12/+16。G_Name 为字符串列 ⇒ FormatException 被 catch ⇒ rows=0、体全 0——**修复目标症状（体除 [10] 外全 0）在真库下依旧存在**；即便列全数值，G_Number 落 [4..7]（应 [12..15]）、OO 落 [8..11]（应 [16..17]）、OG 落 [12..15]（应 [18..19]）。
- **附带**：SP 失败时 `FUN_140009EF0` 返 0 → `(0 & 0xfd) != 0` 不成立 → **原版不回帧**；主侧 catch 后仍回 112B 全零体。实施报告 §四#5"原版仍发全 0 体，同向无偏差"**登记错误**，应改为偏差并按原版改（失败不回帧）。
- **修法**：按列名读 G_Name（GBK 字节落行 +0..8，[9..11]=0）、G_Number@+12、OO u16@+16、OG u16@+18；SP 异常不回帧；同拍修 §四#5 登记。

### F2（P2）0x18/10 [92..99] 高 32 位缺失 —— CCashShop18Handler.cs:428

- **原版**：local_47c 64 位 =（写入行数高 32，每写一行 +1）|（白名单命中数低 32，每命中 +1），整包写进 [92..99]。
- **主侧**：只写 `matched.Count`，高 4B 恒 0。有行时 [96..99] 与原版不一致。
- **修法**：`WriteInt64LittleEndian(((long)written << 32) | matched.Count)`（written=实际落帧行数）。

### F4（P2）0x10/40 帧头 [21..23] 回显缺失 —— CMUQuestHandler.cs:73-77

- **原版**：帧头 [18..23] = req[20..25] 连续（uStack_66=req[20..22] + uStack_63/62/61=req[23..25]，与行尾同源栈区）；主侧只拷 [18..20]，[21..23] 恒 0。行尾已按 req[23..25] 修，帧头漏了同一 3B。
- **修法**：`Array.Copy(b, 23, resp, 21, 3)`。

### F5（P2）日清窗口缺 minute≥59 —— WeeklyRollLoops.cs:630-631

- **原版**：`hour > 22 && min ≥ 0x3b && sec ≥ 0` 才进清理（23:59:xx），或 `hour < 1 && min < 1`（00:00:xx）；三支（日清/Labyrinth/CustomReward）同构。
- **主侧**：`hour >= 23 || (hour < 1 && minute < 1)`——23:00-23:58 也满足。当日一次标志保证每天一次 ⇒ 实际效果是**清理提前 ≤59 分钟**。
- **修法**：`local.Hour >= 23 && local.Minute >= 59 || (…)`。

### F6（P2 微）0x18/85 三币 i64 符号扩展 —— CCashShop18Handler.cs:278-280

- 原版三币以 `(longlong)(int)value` 存 [40..63]，负值高位 0xFF；主侧 i32 零扩展。非负值无差。
- 修法：三币改 `WriteInt64LittleEndian((long)wc)` 等（注意 C# long 强转符号扩展恰好同式）。

### F7（文档级微差，不改行为）

- `DataServerOptions.cs:71` 与实施报告把 `DayOfWeekly=5` 标注为"周五"——按 `tm_wday+1`（1=周日..7=周六）5=**周四**；主侧 `(int)DayOfWeek+1` 映射与原版一致，**数值 5 与代码行为正确**，纯标注错。且原版 offsetDays 表（周日4/周一3/…/周六5）无论从哪天 bootstrap 都落在周四——原版设计日即周四（ImperialGuardian 周四刷新同构）。
- 拒连日志串 `( %s:%d )` 主侧 `({endpoint})` 非逐字（日志面）。
- 0xE0 `BroadcastFrameAsync` 连接遍历：注释说明了对应原版 20 槽语义，但未标"有意偏差"字样（登记项要求）。
- CustomReward 日删的"内置开关常开"注释只在类头，未随方法（日清支 :514 有）。

---

## 四、登记偏差 7 条核对结果

| # | 登记 | 核对 |
|---|---|---|
| 1 | 1899 锚 2/29 跳过（原版 mktime 失败 abort） | 偏差存在、注释在（WeeklyRollLoops.cs:34/174）。**但锚点年份本身是 F1 回归**——2/29 处理对，年份错 |
| 2 | QuestWindows 双逗号 | **确认**：原版 SQL 确有 `QuestCnt_%d_1=0,,QuestCnt_%d_2`（:42900-42902）；主侧单逗号+注释 :518 ✓ |
| 3 | 日清/Labyrinth/CustomReward 内置开关常开 | **确认**：FUN_14007cba0(&DAT_1400b6150, 0xB8/0xA1) 为开关表索引、键名不可考；注释在 :514（CustomReward 支缺随方法注释） |
| 4 | 短帧存 0 vs 存越界垃圾 | **确认**：方向一致（都"存"）；注释在 CharacterSaveLayout.cs:29-33 ✓ |
| 5 | 0xF8/39 SP 失败"同向无偏差" | **登记错误**：原版失败**不回帧**（返 0 → 掩码门不成立），主侧回全零体——应改登记（见 F3 附带） |
| 6 | 属性名 `Enabled`（G5 证据不足） | **确认、无需翻案**：伪码 :11793-11800 属性名为**内联立即数** 8 字节逐字符比较（伪码确实不含名串）；部署 `BattlePass.xml:10` 根元素实为 `<BattlePass Enabled="1" …>`；判据=属性值首字符 '1'（:11799，其余字符被 0x2100000021 位掩码恒拒）；主侧 BattlePassSchedule.cs:199-201 一致。若硬要吹毛求疵：原版匹配是 8 字节含 NUL 终止的精确名比较，"Enabled" 恰 7 字符+NUL 吻合 |
| 7 | missionSize = Level 段数 | **确认**：FUN_140057BD0 只消费 param_1+8（装载 map 大小），clamp/判重式逐式同构 |

---

## 五、总结论

1. **E 轮修复主体忠实**：26 项里 19 项逐字节对上；P0 五条帧修复（P0-3/4/7）与 P1-2/3/4/5/8/9/10/11/14、P1-1 编码改造全部通过。
2. **抓到 2 条 P1 新缺口**（1899 锚点、0xF8/39 行结构）+ 4 条 P2 微差——都不阻塞构建/自测，但 F1/F3 在真库（L6）下会以"值错/体全零"的形态暴露，建议下轮先修这两条再进 L6 A/B。
3. **登记簿两处要改**：§四#5（0xF8/39 SP 失败"同向"→实为偏差）、DayOfWeekly "5=周五"→"5=周四"（实施报告与 DataServerOptions 注释同步）。
4. 复核期间未修改 S21-DataServer/src 任何源码（纯只读对照）。

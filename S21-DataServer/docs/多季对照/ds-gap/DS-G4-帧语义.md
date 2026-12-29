# DS-G4 · 高险族帧语义审计（0xFD / 0xF8 / 0x10 / 0x18）

生成：2026-10-24 · lane G4 · 只读源码，不改 `S21-DataServer/src`

---

## 一、范围与方法

**范围**：以 `reverse-artifacts/analysis_outputs/ds_dispatcher_profile.tsv` 的 `(head, sub)` 为准，全覆盖四族 86 个 sub：0xFD×30、0xF8×28、0x10×13、0x18×15。

**证据链（四路交叉）**：
1. `ds_dispatcher_profile.tsv` → sub 与 target 地址、`observed`（真机是否跑过该 sub）。
2. `reverse-artifacts/analysis_outputs/ds_decomp.json`（195 个函数的 **Hex-Rays 级伪码 + SQL 常量**，本审计的主证据）；decomp 缺失者回落 `ds_all_functions.c`（Ghidra）与 `ida_pseudo/ds_pseudo/shard_*.json`（6472 条 IDA 伪码）。
3. 分发器 case 体内联支：`0x10` 的 7 个 sub 与 `0x18` 的 3 个 sub 的 target 被账本记成 `0x140061E40`（那是通用 SQL 执行 helper，不是业务函数），其真值取自 `ds_execute78_sql.tsv` + `S21-DataServer/docs/DataServer_现状总账_2026-09-14.md` §九·二·2（内联 SQL 逐条已钉）。本审计沿用并复核其**帧面**。
4. 主侧：`S21-DataServer/src/DataServerHost.cs` 注册行 + `Handlers/*.cs` 实际构帧代码。

**帧模型**（DEVS，2026-09-05 抓包 + 伪码双向证实）：`[0]=0x38 · [1..4]=总长 i32LE · [5]=0xF9 · [6]=回帧 sub · [8]=head`。原版把 `[6..9]` 当**一个 dword 常量**写入（如 `16580642 = 0x00FD0022`、`1048660 = 0x00100054`），因此**回帧 sub 可以从常量直接读出**——本审计据此逐 sub 提取，发现两处回帧 sub ≠ 请求 sub（0xFD/18→0x17、0xF8/54→0x2B）。
主侧构帧出口两条：`ServerConnection.SendFrameAsDevsAsync(frame, head, sub)`（`DataServerHost.cs:1020-1038`，只重写 [0..9]，**body 原样**）与 `BroadcastDevsFrameAsync`（`DataServerHost.cs:61-73`，对全部已注册连接循环同函数）。**body 偏移是手搓的，故位移类错误不会被头重写掩盖**。

**判定枚举**：一致 / 有差（主侧 file:line + 原版行号或地址）/ 未取证（点名缺哪类证据）/ 未审。
**纪律**：码值、寄存器分配、跨代帧长差异不算差异；原版未初始化栈 ⇒ 主侧清零且消费端不读 ⇒ 记「合规漂移」，不入缺口。`observed=False` 的 sub 一律标注**只能合成帧**，其「一致」仅代表伪码级对齐，不代表真机帧对。

**关键工具（可复跑）**：对每个 target 函数体做三正则抽取——`= (1[0-9]{6});`（回帧 head/sub 常量）、`sub_1400772F0\([^;]*,\s*([A-Za-z_0-9]+)\)`（发送长度表达式）、`n\d+ = \d+` / `n40_1 += \d+`（定长 vs 变长）。结果即本文四张矩阵的「原版回帧」列。

---

## 二、0xFD 矩阵（30 sub）

| sub | 原版函数@地址 | 方向 | 原版回帧 | 主侧类（文件） | 主侧回帧 | 键 | 判定 | 证据 / observed |
|---|---|---|---|---|---|---|---|---|
| 0x00 | `sub_140024150` | 写 | 无帧 | `CMuAdsHandler(0x00)` | 无帧 | ✓ | 一致 | 无 772F0 调用；obs=F |
| 0x01 | `sub_140024250` | 读 | 40B · sub 0x01 | `CMuAdsHandler(0x01)` | 40B（`:107-113`） | ✓ | 一致 | `n40=40`；obs=F |
| 0x02 | `sub_1400243E0` | 写 | 无帧 | `CMuAdsHandler(0x02)` | 无帧 | ✓ | 一致 | obs=F |
| 0x05 | `sub_1400676C0` | 读 | 20B · sub 0x05 | `CWebBankHandler(0x05)` | 20B（`:100-104`） | ✓ | 一致 | 原版只回布尔「够不够」，主侧同；obs=F |
| 0x06 | `sub_140067850` | 写 | 无帧（SELECT 失败/无行 ⇒ 连 UPDATE 都不做） | `CWebBankHandler(0x06)` | 无帧（`:55-85`） | ✓ | 一致 | 失败方向已对齐；obs=F |
| 0x07 | `sub_1400422B0` | 读写 | 20B · sub 0x07 | `CDngPvPPointHandler` | 20B（`:84-90`） | ✓ | 一致 | obs=F |
| 0x08 | `sub_1400244E0` | 写 | 无帧 | `CBanChatPostHandler(0x08)` | 无帧 | ✓ | 一致 | obs=F |
| 0x09 | `sub_140024610` | 写 | 无帧 | `CBanChatPostHandler(0x09)` | 无帧 | ✓ | 一致 | obs=F |
| 0x10 | `sub_140008130` | 读 | 28B · sub 0x10 | `CAccountLockoutHandler(0x10)` | 28B（`:79-85`） | ✓ | 一致 | obs=T |
| 0x11 | `sub_140008870` | 写 | 无帧 | `CAccountLockoutHandler(0x11)` | 无帧 | ✓ | 一致 | 主侧长度门 136；obs=T |
| 0x17 | `sub_140026D80` | 写（**两行**） | 无帧 | `CDeathRecordsHandler(0x17)` | 无帧 | ✓ | 一致 | 字段级复核：偏移 10/21/22/33/36/40/44/55/68/72/80 全对（`:89-103` vs 伪码两分支）；obs=F |
| 0x18 | `sub_140026FE0` | **读** | 20+60N · **回帧 sub=0x17** | `CDeathRecordsHandler(0x18)` | 20+60N · sub 0x17（`:223-253`） | ✓ | 一致 | `[r15+6]=0x00FD0017` 实证；0 行仍出帧、SQL 失败不出帧均对；obs=F |
| 0x20 | `sub_1400458E0` | 中继（无 SQL） | 20B · sub 0x20 · **定向 1 台 GS** | `CNotifyServerRelayHandler` | 20B 但 body 位移 −2 + 广播 | ✓ | **有差** | 见 §六 P1-2；obs=F |
| 0x21 | `sub_140045970` | 中继（无 SQL） | 4224B · sub 0x21 · 定向 req[16..17] 槽 | `CNotifyServerBigRelayHandler` | 4224B 但 body 位移 −2 + 广播 | ✓ | **有差** | 见 §六 P1-3；obs=F |
| 0x22 | `sub_14005A350` | 读 | **320B · sub 0x22 · 无行不出帧** | `CMultiPostListHandler(0x22)` | 320B · sub 0x22（`:109-128`） | ✓ | 一致 | 字段级复核：status@**[16]**、List1..5@[17+60i] 与原版栈位 `[rsp+40]/[rsp+41]` 逐项对；无行静默已修（`:80-85`）；`sub_1400621D0` 已证实是 **hex 文本→二进制**解码器（Ghidra 体在 `ds_all_functions.c:65173`），故主侧直取 varbinary 原样字节 = 帧面对齐，记**合规漂移**；obs=F |
| 0x23 | `sub_14005A7A0` | **写** | 无帧 | `CMultiPostListHandler(0x23)` | 无帧（`:132-183`） | ✓ | 一致 | 读侧误判已改；长度门 322 = 262+60 与原版绑定偏移 22/82/142/202/262 一致；obs=F |
| 0x26 | `sub_14005C840` | 读 | 140B · sub 0x26 · 无行不出帧 | `CHelperHandler(0x26)` | 140B（`FrameSize=140`） | ✓ | 一致 | 读侧偏移 +16/+27 与写侧 +10/+21 之别已钉；obs=F |
| 0x27 | `sub_14005CC80` | 写 | 无帧 | `CHelperHandler(0x27)` | 无帧 | ✓ | 一致 | obs=F |
| 0x28 | `sub_14005D1B0` | 读 | 20B · sub 0x28 | `CRestoreItemCheckHandler` | 20B（`:95-102`） | ✓ | 一致 | obs=F |
| 0x29 | `sub_14005D460` | 读 | 196B · sub 0x29 | `CRestoreItemBatchHandler` | 196B（`Total=196`） | ✓ | 一致 | obs=F |
| 0x30 | `sub_1400612A0` | 读 | 20B · sub 0x30 · 无行不出帧 | `CPKLimitHandler` | 20B（`:68-78`） | ✓ | 一致 | obs=F |
| 0x31 | `sub_1400614A0` | 写 | 无帧 | `CPkLimitWriteHandler` | 无帧 | ✓ | 一致 | obs=F |
| 0x50 | `sub_140024740` | 写 | 无帧 | `CGuildWarLogHandler` | 无帧 | ✓ | 一致 | obs=F |
| 0x51 | `sub_1400698B0` | 读 | 196B · sub 0x51 · 无行不出帧 | `CWossPvPHandler(0x51)` | 196B（`Total=196`） | ✓ | 一致 | `n16580689=0x00FD0051`；obs=F |
| 0x52 | `sub_14006A400` | 写 | 无帧 | `CWossPvPHandler(0x52)` | 无帧 | ✓ | 一致 | obs=F |
| 0x55 | `sub_14001D940` | 读+建行 | 40B · sub 0x55 | `CCustomRewardHandler` | 40B（`:55-59`） | ✓ | 一致 | obs=F |
| 0x56 | `sub_14004F360` | 写 | 无帧 | `CItemCompensationLevelHandler(0x56)` | 无帧 | ✓ | 一致 | obs=F |
| 0x57 | `sub_14004F3D0` | 读 | **40+8N**（`n10=10; n10+=2/行; len=n10*4`）· sub 0x57 | `CItemCompensationLevelHandler(0x57)` | **恒 40B，行数据丢弃** | ✓ | **有差** | 见 §六 **P0-1**；obs=T |
| 0x59 | `sub_140062D10` | 读 | 80B · sub 0x59 | `CQuestWindowsHandler` | 80B（`FrameSize=0x50`） | ✓ | 一致（长度/方向） | 25 列字段级布局**未取证**（真机帧）；obs=F |
| 0x60 | `sub_1400638F0` | 写 | 无帧（三条路径均不回） | `CQuestWindowsSaveHandler` | 无帧 | ✓ | 一致 | 主侧注释已钉「原版不回包」；obs=F |

小计：30/30 有键；**27 一致、3 有差**（0x20、0x21、0x57）。历史四问题（0xFD/22 状态与列表整段错位、List5 越界必抛、无行仍回帧、列表列按 hex 文本）经本轮逐字段复核**均已闭合**；0xFD/17·18 的读/写分向与「回帧 sub=0x17」也已闭合——2026-10-17 那轮（commit 46d2488）的重写成立，不必再引用旧账。

---

## 三、0xF8 矩阵（28 sub）

原版侧多为 `EXEC` 存储过程 + 广播/定向；Ghidra 栈位差 1 处已用 IDA 版复核（`ida_pseudo/ds_pseudo/shard_000/001.json`）。

| sub | 原版函数@地址 | 方向 | 原版回帧 | 主侧类（文件） | 主侧回帧 | 键 | 判定 | 证据 / observed |
|---|---|---|---|---|---|---|---|---|
| 0x00 | `sub_1400247C0` | 读 | 272B · sub 0x00 | `CAMSDataHandler(0x00)` | 272B（`:42-87`） | ✓ | 一致 | `n272`；obs=T |
| 0x01 | `sub_1400249B0` | 写 | 无帧 | `CAMSDataHandler(0x01)` | 无帧（`:82-85` 先 return） | ✓ | 一致 | obs=T |
| 0x2A | `sub_1400093F0` | 读（EXEC GuildSelect） | 14B · sub 0x2B · **仅成功出帧**（错误支只 error-L3） | `CArcaGuildJoinSelectHandler` | 14B · 0x2B（`:171-174`） | ✓ | 一致（长度） | 无行/失败是否静默**未取证**（主侧分支未逐行读）；obs=F |
| 0x30 | `sub_1400095E0` | 写（GuildInsert） | 14B · sub 0x31 | `CArcaGuildJoinInsertHandler` | 14B · 0x31 | ✓ | 一致 | obs=F |
| 0x32 | `sub_1400097D0` | 写 | 14B · sub 0x33 | `CArcaGuildMemberJoinHandler` | 14B · 0x33 | ✓ | 一致 | obs=F |
| 0x34 | `sub_1400099C0` | 读 | 14B · sub 0x35 | `CArcaMemberEnterHandler` | 14B · 0x35 | ✓ | 一致 | obs=F |
| 0x38 | `sub_140009BB0` | 写+广播 | 变长（`local_a7`）· sub 0x3A | `CArcaWinGuildInsertHandler` | 112B · 0x3A 广播（`:424-437`） | ✓ | 未取证 | 原版发送长度是变量，定长未钉死 ⇒ 缺**真机帧**；obs=F |
| 0x39 | `sub_140009DB0` | 读（状态） | **112B · sub 0x3A** | `CHeartbeatHandler(0x39)` | 112B · 0x3A，体除 `[10]=1` 外全 0（`:51-55`） | ✓ | **有差** | 原版体由 `sub_140009EF0` 用 ArcaBattle 状态填充（`ds_all_functions.c:8235+`）⇒ §六 P1-8；obs=T |
| 0x3B | `sub_14000A250` | 读 | 14B · sub 0x3C | `CArcaGuildGroupNumHandler` | 14B · 0x3C | ✓ | 一致 | obs=F |
| 0x3D | `sub_14000A450` | 写 | 无帧 | `CArcaInfoDeleteHandler` | 无帧 | ✓ | 一致 | obs=F |
| 0x3E | `sub_14000A560` | 写 | 11B · sub 0x40 | `CArcaBattleHandler(0x3E)` | 11B · 0x40（`CArcaBattleHandler.cs:58-66`） | ✓ | 一致 | obs=T |
| 0x3F | `sub_14000A710` | 读 | 11B · sub 0x40 | `CArcaBattleHandler(0x3F)` | 11B · 0x40 | ✓ | 一致 | obs=T |
| 0x41 | `sub_14000A880` | 写+广播 | 变长（`uVar3`）· sub 0x42 | `CArcaJoinMemberUnderHandler` | 71B · 0x42 广播（`:616-625`） | ✓ | 未取证 | 同上，缺**真机帧**；obs=F |
| 0x43 | `sub_14000AC90` | 写+广播 | 变长（`local_57`）· sub 0x44 | `CArcaMinGuildCancelHandler` | 65B · 0x44 广播（`:718-725`） | ✓ | 未取证 | 缺**真机帧**；obs=F |
| 0x45 | `sub_14000B220` | 读 | 14B · sub 0x46 | `CArcaRegisteredMemberCntHandler` | 14B · 0x46 | ✓ | 一致 | obs=F |
| 0x47 | `sub_14000B3C0` | 纯中继 | **19B · sub 0x48 · 发给所有 number==req[10] 的 GS**；body `[10..18]` 原版**全未初始化** | `CArcaCancelRelayHandler` | 19B · 0x48 广播（`:823-824`，体清零） | ✓ | 一致 | 栈残留 ⇒ 主侧清零，按判例记**合规漂移**；obs=F |
| 0x4B | `sub_14000B460` | 纯中继 | 19B · sub 0x4C · `[10..17]=req[12..19]`、`[18]=req[20]` | `CArcaCancelRelay2Handler` | 19B · 0x4C（`:855-860`） | ✓ | 一致 | 偏移逐项对齐；obs=F |
| 0x4D | `sub_14000B500` | 读 | 20B · sub 0x4E（失败也回 -2） | `CArcaMarkCntSelectHandler` | 20B · 0x4E（`:918-922`） | ✓ | 一致 | obs=F |
| 0x4F | `sub_14000B660` | 写 | 14B · sub 0x50 | `CArcaMarkRegHandler` | 14B · 0x50（两分支 `:983`/`:994`） | ✓ | 一致（长度） | 「成功不回」分支方向**未取证**（原版该支 send 在体外）；obs=F |
| 0x51 | `sub_14000B800` | 读（两次 EXEC） | **120B · sub 0x52 · 恒出帧**（失败支各字段显式清 0） | `CArcaMarkRankHandler` | 120B · 0x52（`:1038-1078`） | ✓ | **有差** | `[12]` 主侧 1B vs 原版 dword；**`[20]` 主侧=MarkRankSelect 有无行(0/1)，原版=TopRank 行数(1..6)**；原版在 MarkRankSelect 无行时把 96B 榜单整段清零，主侧照填 ⇒ §六 P1-7；obs=F |
| 0x53 | `sub_14000BCA0` | 写 | 无帧 | `CArcaMarkRegDelHandler` | 无帧 | ✓ | 一致 | obs=F |
| 0x54 | `sub_14000BDE0` | 读 | **14B · 回帧 sub=0x2B · 恒出帧**（错误/无行 ⇒ `[10]=0xFF`；`rank>5 ⇒ 6`，否则 0；`[12..13]=req[10..11]`） | `CArcaIsTopRankHandler` | 14B · 0x2B · 恒出帧（`:1188-1195`） | ✓ | 一致 | 字段级逐项对齐（含 uint 负值 ⇒ 6 的边界）；obs=F |
| 0x57 | `sub_14000BF70` | 写 | 无帧 | `CArcaGuildMarkAllDelHandler` | 无帧 | ✓ | 一致 | obs=F |
| 0xE5 | `sub_14000C440` | 读 | 变长（`iVar13`）· sub 0xE5 | `CArcaAllJoinUserHandler` | 1+28N（→ 11+28N）（`:1337-1347`） | ✓ | 未取证 | 原版长度公式未被常量抽出（`iVar13`），缺**真机帧 + 表结构**；obs=F |
| 0xF0 | `sub_140024B20` | 纯中继 | **恒 14B · sub 0xF0 · 广播给全部在线 GS**；`[10]=req[10]`、`[12..13]=req[12..13]` | `CHeartbeatHandler(0xF0)` | **变长回显**（10+请求体长），**只发请求方**（`CHeartbeatHandler.cs:81-83`） | ✓ | **有差** | 长度公式 + 扇出面均不等 ⇒ §六 P1-6；obs=T |
| 0xFB | `sub_14000C0F0` | 读 | 变长（`iVar9`）· sub 0xFC | `CArcaAllMarkCntHandler` | 2+16N（→ 12+16N）（`:1278-1287`） | ✓ | 未取证 | 原版长度是变量 ⇒ 缺**真机帧**；obs=F |
| 0xFD | `sub_14000BFD0` | 写 | 无帧 | `CArcaBattleGuildMarkHandler` | 无帧 | ✓ | 一致 | `UPDATE T_ARCA_BATTLE_GUILDMARK_REG`，req[16]/req[12]；obs=F |
| 0xFE | `sub_14000C030`(+`0x140066D20`) | 写 | 无帧 | `CArcaBattleResetHandler` | 无帧 | ✓ | 一致 | 第二 target 是错误日志函数，非业务；obs=F |

小计：28/28 有键；**20 一致、3 有差（0x39、0x51、0xF0）、5 未取证（0x38、0x41、0x43、0xE5、0xFB——广播帧的发送长度在伪码里是变量，只能靠真机帧钉死）**。

---

## 四、0x10 矩阵（13 sub）

`0x00/0x30/0x41/0x53/0x56/0x57/0x81` 七个 sub 在账本里 target 被记为通用 helper `0x140061E40`；真值 = 分发器 `case 0x10` 内联支（`ds_execute78_sql.tsv` + `DataServer_现状总账_2026-09-14.md` §九·二·2）。

| sub | 原版函数@地址 | 方向 | 原版回帧 | 主侧类（文件） | 主侧回帧 | 键 | 判定 | 证据 / observed |
|---|---|---|---|---|---|---|---|---|
| 0x00 | case 0x10 内联 | 读 | **448B · sub 0x00**（400B 块自 **[43]**） | `CQuestWorldQueryHandler` | 448B（`FrameSize=448, BlockOffset=43`） | ✓ | 一致 | 列类型未取证 ⇒ 主侧 BlobCodec 双形态兼容（既有账 §九·二·3 第 2 条）；obs=F |
| 0x30 | case 0x10 内联 | 写 | 无帧 | `CQuestWorldSaveHandler` | 无帧 | ✓ | 一致 | 400B binary@34；obs=F |
| 0x40 | `sub_14005AC00` | 读 | **40+24N**（`n40_1 += 24`）· sub 0x40（`1048640=0x00100040`） | `CMUQuestHandler` | 40+24N（`:60-73`） | ✓ | 一致（长度/方向） | 行尾 `[20]=0`、**`[21..22]`/`[23]` 原版取请求回显区 v23[11..13]，主侧留 0** ⇒ §六 P1-9；obs=T |
| 0x41 | case 0x10 内联 | 写（循环 count=u16@34，条目 24B 自 [48]） | 无帧 | `CQuestInfoSaveHandler` | 无帧 | ✓ | 一致 | 旧「首错即弃整批」已于 2026-10-20 修（`DataServer_源码对照审计_2026-10-20.md:485`）；obs=F |
| 0x50 | `sub_140005030` | 读 | **40+32N**（`n40_1 += 32`）· sub 0x50 | `CAnniversaryFamilyHandler(0x50)` | 40+32·rows | ✓ | 一致 | 两条 send 支（正常/异常）均用同一 n40；obs=T |
| 0x52 | `sub_140061560` | 读 | **定长 56B** · sub 0x52 | `CPlayTimeEventHandler(0x52)` | 56B（`:43`） | ✓ | 一致 | obs=T |
| 0x53 | case 0x10 内联 | 写 | 无帧 | `CPlayTimeEventSaveHandler` | 无帧 | ✓ | 一致 | 原版 INSERT 把 `rewardState` 写成 `req+44`（=roundComplete），主侧照抄留痕（总账 §仍开着的账 1）——**属原版自 bug，不作判据**；obs=F |
| 0x54 | `sub_140061870` | 读 | **定长 40B** · sub 0x54（`1048660`）· 内含状态码 `n3∈{0,1,2,3}` | `CPlayTimeEventHandler(0x54)` | **56B**（与 0x52 共用构帧，`:43-45`） | ✓ | **有差** | §六 **P0-5**；obs=F |
| 0x55 | `sub_1400054C0` | 读 | **40+8N**（`n10=10; +2/行; len=n10*4`）· sub 0x55 | `CAnniversaryFamilyHandler(0x55)` | 40+8·rows | ✓ | 一致 | 异常支回定长 40B；obs=T |
| 0x56 | case 0x10 内联 | 写（count=u16@24，条目 8B 自 [40]） | 无帧 | `CAnniversaryRewardSaveHandler` | 无帧 | ✓ | 一致 | obs=T |
| 0x57 | case 0x10 内联 | 写（count=u16@24，条目 **32B** 自 [40]） | 无帧 | `CAnniversaryQuestSaveHandler` | 无帧 | ✓ | 一致 | obs=T |
| 0x80 | `sub_140062A70` | 读 | 定长 48B · sub 0x80（`1048704`） | `CQuestGuideHandler` | 48B（`Len=48`） | ✓ | 一致 | obs=T |
| 0x81 | case 0x10 内联 | 写 | 无帧 | `CQuestGuideSaveHandler` | 无帧 | ✓ | 一致 | 列名 `QuestObjetiveCount` 原版拼错，主侧照抄 ⇒ 合规漂移；obs=T |

小计：13/13 有键；12 一致、1 有差（0x54，P0 级长度错）。

---

## 五、0x18 矩阵（15 sub）

| sub | 原版函数@地址 | 方向 | 原版回帧 | 主侧类（文件） | 主侧回帧 | 键 | 判定 | 证据 / observed |
|---|---|---|---|---|---|---|---|---|
| 0x00 | `sub_140013D90` | 读（无行自动建行） | **定长 64B · sub 0x00**：`[10..11]=req[10..11]`、`[12..22]=req[12..22]`、`[24..31]=req[24..31]`、`[32]=INSERT 失败标志`、`[40..47]/[48..55]/[56..63]`=WCoinC/P/GoblinPoint(i64) | `CCashShop18Handler(0x00)` | 64B，同布局（`:97-108`） | ✓ | 一致 | 负值 ⇒ 归 0 + 回写 UPDATE 已对（`:76-88`）；`[33..39]` 原版栈残留 ⇒ 主侧清零，**合规漂移**；obs=T |
| 0x01 | `sub_140014180` | 读 | 定长 96B · sub 0x01 | `CCashShop18Handler(0x01)` | 96B（`:160-180`） | ✓ | 一致 | `[33..35]/[60..63]` 主侧按 golden 填 0xFF（原版栈区）⇒ 合规漂移；obs=F |
| 0x02 | `sub_1400144D0` | 读 | **定长 160B** · sub 0x02（`1572866`） | `CCharacterAccountQueryHandler` | 160B（`FrameSize=160`） | ✓ | 一致（长度） | profile 记 rewritten=False 但主侧已有类；字段级**未取证**；obs=F |
| 0x03 | `sub_1400149C0` | 读 | **定长 1112B** · sub 0x03（`1572867`） | `CCashShop18Handler(0x03)` | 1112B（`FrameLen=1112`） | ✓ | 一致 | 行 88B、分页写入；obs=F |
| 0x04 | `sub_1400150A0` | 读 | **定长 136B** · sub 0x04（`1572868`） | `CCashShopInventoryHandler` | 136B（`FrameSize=136`） | ✓ | 一致（长度） | 字段级**未取证**；obs=F |
| 0x05 | `sub_140015680` | 读 | **40+12N**（`n40=40; n40_1 += 12`）· sub 0x05（`1572869`） | `CCashShopPeriodicHandler` | **10+8N**（`BuildDevsResponse(0x18,0x05, rows*8)`，`:64`） | ✓ | **有差** | §六 **P0-4**：基址 10 vs 40、行宽 8 vs 12、0 行时 10B vs 40B；obs=F |
| 0x06 | `sub_140015950` | **读** | 定长 **64B** · sub 0x06（`1572870`） | `CCashShop18Handler(0x06)` | **56B** + 先 `UPDATE…IF @@ROWCOUNT=0 INSERT`（`:186-212`） | ✓ | **有差** | §六 **P0-2**（长度 + 方向：原版纯读，主侧多一次写）；obs=F |
| 0x08 | `sub_140015C10` | 读 | 定长 **72B** · sub 0x08（`1572872`） | `CCashShop18Handler(0x08)` | 56B（同上共用支） | ✓ | **有差** | §六 **P0-2**；obs=F |
| 0x10 | `sub_140015EE0` | 读 | **定长 1160B** · sub 0x10（`1572880`） | `CCashShop18Handler(0x10)` | **1112B**（与 0x03 共用 `FrameLen=1112`，`:271`） | ✓ | **有差** | §六 **P0-3**：少 48B ⇒ 尾部记录被截；obs=F |
| 0x30 | `sub_140016860` | 读/写 | **无 send 调用 ⇒ 原版不回帧** | `CCashShop0FHandler(0x18,0x30)` | **56B · sub 0x30**（`CCashShop0FHandler.cs:47-62`） | ✓ | **有差** | §六 P1-10（多发）；obs=T |
| 0x31 | `sub_140016B80` | 读/写 | **无 send 调用 ⇒ 原版不回帧** | `CCashShopTripleHandler`（`DataServerHost.cs:405`） | 未逐行读 | ✓ | 未取证 | 缺「主侧是否出帧」的源码取证（原侧已证不回）；obs=F |
| 0x32 | case 0x18 内联 | 写 | 无帧 | `CCashShopInvInsertHandler` | 无帧 | ✓ | 一致 | `CBTierMiscHandlers.cs:180-225` 内无 SendFrame 调用；obs=F |
| 0x33 | case 0x18 内联 | 写 | 无帧 | `CCashShopInvDeleteHandler` | 无帧 | ✓ | 一致 | `CDeepDiveHandlers.cs:155-` 无 Send；obs=F |
| 0x34 | case 0x18 内联 | 写 | 无帧 | `CCashShopPeriodicItemHandler` | 无帧 | ✓ | 一致 | `CBTierMiscHandlers.cs:227-290`；obs=F |
| 0x85 | `sub_140016EC0` | 读 | 定长 **120B** · sub 0x85（`1572997`） | `CCashShop18Handler(0x85)` | 56B（与 0x06/0x08 共用） | ✓ | **有差** | §六 **P0-2**；obs=F |

小计：15/15 有键；**8 一致、6 有差（0x05、0x06、0x08、0x10、0x30、0x85）、1 未取证（0x31）**。0x18 是四族里帧面错得最集中的一族：`CCashShop18Handler` 用一条 56B「旧路径」兜住了 0x06/0x08/0x85 三个 sub，又把 0x03 的 `FrameLen=1112` 复用给 0x10。

---

## 六、真缺口清单（只列有实证的）

**总计**：86/86 sub 键位齐；判定分布 **一致 67 · 有差 13 · 未取证 6**（其中 0xFD 3 有差、0xF8 3 有差+5 未取证、0x10 1 有差、0x18 6 有差+1 未取证）。P0 六条、P1 九条。

### P0（帧面已经伪码钉死，GS 侧必现错解）

| # | 项 | 主侧 file:line | 原版证据（地址 / 行） | 症状 |
|---|---|---|---|---|
| P0-1 | **0xFD/57 行数据整段丢弃** | `S21-DataServer/src/Handlers/CItemCompensationLevelHandler.cs:66-76`（rows 组装后未使用）、`:82`（`bodyLen=40` 写死）、`:88` 发送 | `sub_14004F3D0`：`n10=10` → 每行 `n10+=2` → `sub_1400772F0(v10, v9, n10*4)` ⇒ 长度 **40+8×行数**，行 = `rewardID+rewardIndex` 两个 i32 | 补偿等级列表永远空：主侧恒 40B，行域从不落帧 |
| P0-2 | **0x18/06·08·85 三 sub 共用一条 56B 旧支**：长度与方向双错 | `S21-DataServer/src/Handlers/CCashShop18Handler.cs:186-212`（`respM=new byte[56]`，且先 `UPDATE CashShopData…IF @@ROWCOUNT=0 INSERT`） | `sub_140015950`→64B（`1572870`）、`sub_140015C10`→**72B**（`1572872`）、`sub_140016EC0`→**120B**（`1572997`）；三函数 SQL 只有一条 `SELECT * FROM CashShopData`（**原版纯读**） | 商城页货币帧短 8/16/64B；且 DS 对 `CashShopData` 多做一次写 |
| P0-3 | **0x18/10 回帧 1112B，原版 1160B** | `CCashShop18Handler.cs:271`（`const int FrameLen = 1112`，被 0x03 与 0x10 共用） | `sub_140015EE0`：`n1160 = 1160`，`sub_1400772F0(..., &n56, n1160)`（同函数两条 send 均 1160） | 0x18/10 帧尾 48B（≈半页记录）被截 ⇒ 商城背包分页丢数据 |
| P0-4 | **0x18/05 期限物品帧：基址/行宽/长度公式三处不等** | `S21-DataServer/src/Handlers/CCashShopPeriodicHandler.cs:59-67`（`row=8B`、`BuildDevsResponse(0x18,0x05, rows*8)` ⇒ 帧长 10+8N） | `sub_140015680`：`n40=40`；`v5[n40_1]=…`、`*(_WORD*)&v5[n40_1+1]`、`v5[n40_1+3]`、`*(_DWORD*)&v5[n40_1+4]`、`*(_DWORD*)&v5[n40_1+8]`；`n40=n40_1+12` ⇒ **40+12×行数**，数据基址 **[40]** | 无行时原版仍回 40B 而主侧回 10B（GS 按 40B 解析即越界）；有行时行距与基址全错 |
| P0-5 | **0x10/54 回帧 56B，原版定长 40B** | `S21-DataServer/src/Handlers/CPlayTimeEventHandler.cs:43-45`（`resp=new byte[56]`，0x52/0x54 共用同一构帧） | `sub_140061870`：`n40=40`、`*(_DWORD*)(v16+6)=1048660`（sub 0x54）、`return sub_1400772F0(..., &n56, 40)`；内部以 `n3∈{0,1,2,3}` 作状态码 | 时长奖励第二读帧多 16B，且原版状态码语义（4 态）未被主侧 56B 布局承载 |
| P0-6 | **0x05/00 ExtWarehouse 读路缺 ⇒ 回帧族错**（G2 实证，本 lane 帧面复核） | `S21-DataServer/src/Handlers/WarehouseHandler.cs:88-133`（恒走 6040B 普通仓库帧；无 `Number=pkt[24]≠0` 分流、无 `INSERT INTO ExtWarehouse`） | `ds_all_functions.c:69223-69224`：`local_1802 = 0x50001`（**[6]=0x01、[8]=0x05**）、`local_1807 = 0x20` ⇒ 该支回 **32B / 回帧 sub=0x01**；SQL 见 `ds_all_functions.c:69040,69117-69224` | GS 请求扩展仓时拿到 6040B 普通仓帧（sub 也错成 0x00）⇒ 扩展仓页打不开 |

### P1（帧面不等，但可从代码直接补；含扇出/内容类）

| # | 项 | 主侧 file:line | 原版证据 |
|---|---|---|---|
| P1-1 | **0x0C/00 读支只取 2/5 组槽**（G2 实证，帧面影响=内容而非长度） | `S21-DataServer/src/Handlers/CQuestHandler.cs:45`（并多加原版没有的 `AND QuestIndex=?`） | `sub_1400175F0` 区段：`ds_all_functions.c:65369,65390-65570`；回帧 **88B（0x58）恒定** ⇒ 帧长对、5 组槽中 3 组恒空 |
| P1-2 | **0xFD/20 body 位移 −2 + 定向退化广播** | `S21-DataServer/src/Handlers/CDeepDiveHandlers.cs:43-48`（`payload.CopyTo(frame,10)` 后 `[10..13]=req[12..15]`、`[14..15]=req[16..17]`，广播 `_broadcast(frame,0xFD,0x20)`） | `sub_1400458E0`（IDA `shard_001`）：`[12..15]=req[12..15]`、`[16..17]=a3(请求方槽号)`、`[18..19]=req[16..17](目标 GS 号)`；在 20 个槽里找 `number==req[16..17]` 的**一台** GS，找不到则**完全不发** |
| P1-3 | **0xFD/21 body 位移 −2 + 尾 dword 丢 + 定向退化广播** | `CDeepDiveHandlers.cs:75-100`（payload 4214B → frame[10..]，`[10..13]=req[12..15]`、`[14..15]=req[18..19]`、`[16..]=req[20..]`） | `sub_140045970`：`[12..15]=req[12..15]`、`[16..17]=req[18..19]`、`[18..4217]=req[20..] (0x1068B)`、**`[4220..4223]=req[4220..4223]`**；发送对象 = `qword_142E71C30[15*req[16..17]]`（**单台**） |
| P1-4 | **0xF8/51 帧 [20] 语义错 + 无行 gate 丢** | `S21-DataServer/src/Handlers/CArcaBattleF8Handlers.cs:1049-1053`（`flag=1` 只在 MarkRankSelect 有行时置）、`:1076`（`payload[10]=flag`）、`:1063-1070`（TopRank 榜单无条件填） | `sub_14000B800`：`*param_3 = (char)iVar9` ⇒ **frame[20] = TopRank 行数 1..6**；`if (bVar1 && cVar2)` 才拷贝 96B 榜单，否则 `[20..23]` 与 `[24..119]` 显式清 0；另 `local_10c = uVar4` 是 **dword**（`[12..15]`），主侧只写 `[12]` 1B |
| P1-5 | **0xF8/38·41·43·E5·FB 广播帧长为变量，未钉死**（列此作 P1 取证项，非结论） | `CArcaBattleF8Handlers.cs:424/616/718`（112/71/65B）、`:1278`（12+16N）、`:1337`（11+28N） | `ds_all_functions.c` 对应函数 send 第三参为变量（`local_a7/uVar3/local_57/iVar9/iVar13`），伪码未常量折叠 ⇒ **缺真机帧** |
| P1-6 | **0xF8/F0 回帧：原版恒 14B 广播，主侧变长单播** | `S21-DataServer/src/Handlers/CHeartbeatHandler.cs:81-83`（`BuildDevsResponse(0xF8,0xF0, b[10..])` → 10+请求体长，只发请求方） | `sub_140024B20`（Ghidra `ds_all_functions.c` FUN_140024b20）：`uVar2=0xE` 固定、`[10]=req[10]`、`[12..13]=req[12..13]`，do-loop 遍历 20 槽**广播给全部在线 GS** |
| P1-7 | **0xF8/39 的 112B 心跳应答体内容恒零** | `CHeartbeatHandler.cs:51-55`（`hb=new byte[112]`，仅 `hb[10]=1`） | `sub_140009DB0`：帧体由 `sub_140009EF0(param_1,&local_78,&local_res10,param_3)` 以 ArcaBattle 状态填充后整体发出（`sub_1400772F0(...,0x70)`）；字段级布局**未取证**，但「体非空」已证 |
| P1-8 | **0x18/30 原版不回帧，主侧回 56B**（多发一帧） | `S21-DataServer/src/Handlers/CCashShop0FHandler.cs:47-62` | `sub_140016860`（`ds_decomp.json`）体内**无 `sub_1400772F0`** ⇒ 无回帧；observed=True 但原版侧静默 |
| P1-9 | **0x10/40 行尾 `[21..22]/[23]` 未回显** | `S21-DataServer/src/Handlers/CMUQuestHandler.cs:52-56`（行只写 5 个 i32） | `sub_14005AC00`：`v6[n40_1+20]=0`、`*(_WORD*)&v6[n40_1+21]=*(_WORD*)&v23[11]`、`v6[n40_1+23]=v23[13]`（v23 = 请求回显区） |

**不入清单（按判例排除）**：
- 0xFD/17·18·22 的 11B/12B 名字段截断宽度、0xFD/18 `[10..11]/[27]`、0x18/00 `[33..39]`、0x18/01 `[33..35]/[60..63]`、0xF8/47 `[10..18]` ⇒ 原版未初始化栈，主侧清零且消费端不读 ⇒ **合规漂移**。
- 0xFD/22 列表列「varbinary 原样 vs hex 文本」⇒ `sub_1400621D0` 经 Ghidra 体证实是 **hex 文本→二进制解码器**（`ds_all_functions.c:65173`），主侧经 ODBC 直取二进制字节 ⇒ 帧面等价，**不算差异**。
- 0x10/53 的 `rewardState` 取 `req+44` ⇒ **原版自 bug**，主侧照抄，不作判据。
- 0x10/81 列名 `QuestObjetiveCount` 拼错照抄 ⇒ 与原版落库一致，不作判据。

---

## 七、未审与证据不足

**未审（本轮未做字段级，键/方向/长度已核）**
1. 0xF8 族的 2A/30/32/34/3B/45/4D/4F 八个 sub 的**请求解析偏移逐字段**（仅核到长度门与回帧长度）。
2. 0xFD/10（28B）、0xFD/51（196B）、0xFD/29（196B）、0xFD/26（140B）、0xFD/59（80B）五帧的**字段级布局**——只核到帧长/回帧 sub/方向，内部列序未逐字段对。
3. 0x18/02、0x18/04 的 160B/136B 帧字段级（长度已对）。
4. 0x18/31 主侧出帧行为（`CCashShopTripleHandler` 未逐行读）。
5. 0xF8/38、41、43、E5、FB 的广播帧**总长公式**（原侧为变量长度）。

**证据缺口点名**
- **真机帧**：本轮 86 个 sub 中 `observed=True` 仅 **19 个**（0xFD/10·11·57、0xF8/00·01·39·3E·3F·F0、0x10/40·50·52·55·56·57·80·81、0x18/00·30）。其余 **67 个只能合成帧**，其「一致」只代表伪码级对齐，不构成帧对结论。0x10、0x11 两族历史上**从未进 L6 真机 A/B**（总账 §仍开着的账 3）。
- **未反编译函数**：`0x140061E40`（通用 SQL 执行 helper）、`0x1400621D0`（hex→binary）只有 Ghidra 级伪码；分发器 `0x1400296E0` 的 `case 0x10 / case 0x18` 内联支体本轮未重取一手（沿用 `ds_execute78_sql.tsv` + 总账 §九·二·2），其**帧长**取自既有钉值，建议下一轮以 IDA 体直接复核 `0x10/00` 的 448B 与 `[43]` 基址。
- **表结构**：`QuestWorld.QuestWorldList`（列类型未定 ⇒ BlobCodec 双形态）、`MultiPostList.List1..5`（已按 varbinary 处理，需 DDL 佐证）、`OfflineHelper` 六个二进制列、`WossPvPRegistrationInfo` 196B 列序、`T_ARCA_BATTLE_*` 存储过程返回集列名集，均**未取证**。

**复跑指令**（本表可再生产）：
```
python - <<'PY'   # 对 86 个 (head,sub) 抽 回帧sub常量 / send长度 / 定长vs变长
  ds_decomp.json[ea].pseudocode  +  ds_all_functions.c(FUN_<ea>)
  正则：= (1[0-9]{6});   |   sub_1400772F0(..., X)   |   n\d+ = \d+  /  n\d+_1 \+= \d+
PY
```

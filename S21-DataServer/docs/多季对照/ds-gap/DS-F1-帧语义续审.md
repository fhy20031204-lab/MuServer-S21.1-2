# DS-F1 · 多 sub 族帧语义续审（107 对照点 / 10 head 族）

生成：2026-10-24 · lane F1 · 只读源码，未改 `S21-DataServer/src` 任何文件。
配套机读结果：`DS-F1-结果.json`（107 项）。

---

## 一、范围与方法

**范围**：`DS-F1-input.json` 全部 107 项 = 0x80×25（攻城）、0x0F×13（商城/重置）、0x75×11（神器/翅膀核心/强化核心）、0xFB×11（幻影寺联赛 ITL）、0x28×10（QueryManager 名字注册表）、0xE7×9（BattleCore）、0x12×9（MuRummy/BombHunt）、0xFC×8（恶魔广场最终战 DSF）、0x11×6（Gens）、0xE8×5（PeriodBuff）。G4 已审 0xFD/0xF8/0x10/0x18 四族，F2 已审单 sub 长尾，本轮为其余全部多 sub 族。

**证据链**：
1. `.ida-mcp/_disp_1400296e0.c`（主分发器 IDA 全量 case 体）——本轮 0x80/0x0F/0x75/0xFB/0x28/0xE8/0xFC/0x11 的内联支主证据；
2. `reverse-artifacts/analysis_outputs/ds_all_functions.c`（Ghidra 函数体，`_f1_funcs.json` 存 82 个函数切片）+ `ds_decomp.json`；
3. `ds_dispatcher_profile.tsv`（observed 标志）+ `ds_all_index.tsv`（`14007f8a4 = thunk_FUN_14007f5fc` 实证其为**分配器**，非业务函数）；
4. 主侧：`DataServerHost.cs` 注册表 + 127 个 handler 当前源码（2026-10-24 E 轮后）。

**帧模型**（沿用 G4/F2）：`[0]=0x38 · [1..4]=总长 i32LE · [5]=0xF9 · [6]=回帧 sub · [8]=head`；原版把 [6..9] 当 dword 常量写（本轮全部从函数体/case 体直读，如 `0x800012`、`8192009=0x007D0009`、`15138824=0x00E70008`）。主侧出口 `SendFrameAsDevsAsync`（整帧绝对偏移、发送前仅重写 [0..9]）与 `SendFrameAsync`/`BroadcastDevsFrameAsync`。

**判定口径**：沿用 G4——码值/寄存器/跨代帧长不算差异；原版未初始化栈/零页残留 ⇒ 主侧清零 = 合规漂移；observed=False 一律标注"只能合成帧"。

**observed 面貌**：本轮 107 项中 observed=True 仅 **12 项**（0x75/00·05·10·11、0x12/00·20·21、0xE7/00、0xFC/03·05、0x11/02、0xE8/03），其余 95 项只能合成帧，其"一致"仅代表伪码级对齐。

---

## 二、0x80 攻城族（25 项：23 一致 + 2 有差）

| sub | 原版函数@地址 | 方向 | 原版回帧 | 主侧类 | 判定 | 证据 / observed |
|---|---|---|---|---|---|---|
| 0x00 | sub_140017250+case内联 | 读 | 64B · 0x00800000 · 13 列结构 | CSiegeCastleTotalInfoHandler | **一致** | 46B 结构拷贝逐列对（[37..39] 栈残留→主侧 0，合规漂移；FIRST_CREATE 截 16 位复刻）；obs=F |
| 0x01 | sub_140024BA0 | 写+回 | 44B · 0x00800001 | CSiegeOwnerGuildMasterHandler | **一致** | 辅助 140017A80 写 [24..31]/[32..41] 对；obs=F |
| 0x03 | sub_140024C20 | 写+回 | 36B · 0x00800003 | CSiegeNpcBuyHandler | **一致** | 10 参 SP + 回显四 dword 逐字对；obs=F |
| 0x04 | sub_140024E50 | 写+回 | 44B · 0x00800004 | CSiegeNpcRepairHandler | **一致** | NPC_MAXHP@32/NPC_HP@36（140017D10 实证）；obs=F |
| 0x05 | sub_140024F00 | 写+回 | 44B · 0x00800005 | CSiegeNpcUpgradeHandler | **一致** | result 特殊语义（0/1/列值）同构；obs=F |
| 0x06 | sub_140025120 | 读+回 | 48B · 0x00800006 | CSiegeCastleTaxInfoHandler | **一致** | MONEY i64@24 + 三税率（140017FA0 实证）；obs=F |
| 0x07 | sub_140018280+case内联 | 写+回 | 32B · 0x00800007 | CSiegeTaxRateHandler | **一致** | TaxKind@24/TaxRate@28；S13 同名 SP 3 参序同；obs=F |
| 0x08 | sub_1400251A0 | 写+回 | 40B · 0x00800008 | CSiegeModifyMoney2Handler | **一致** | [12..15] 恒 0、[32..39]=MONEY；obs=F |
| 0x09 | sub_140025260 | 写+回 | 32B · 0x00800009 | CSiegeScheduleHandler | **一致** | 日程回显 [16..31] 逐字节对；obs=F |
| 0x0A | sub_1400254B0 | 读+回 | 40B · 0x0080000A | CSiegeGuildMarkRegInfoHandler | **一致** | 名字先写（无行也写）+ result 0/1/2 三态，140018700 逐行对；obs=F |
| 0x0B | sub_140025560 | 写+回 | 24B · 0x0080000B | CSiegeModifySiegeEndHandler | **一致** | ；obs=F |
| 0x0C | sub_140025710 | 写+回 | 32B · 0x0080000C | CSiegeModifyOwnerHandler | **一致** | 名字黑名单门（0x8500000000 掩码=拒 0x20/0x22/0x27）复刻；obs=F |
| 0x0D | sub_1400257A0 | 写+回 | 32B · 0x0080000D | CSiegeRegAttackGuildHandler | **一致** | ；obs=F |
| 0x0E | sub_140025840 | 写+回 | 20B · 0x0080000E | CSiegeResetCastleSiegeHandler | **一致** | ；obs=F |
| 0x0F | sub_1400259F0 | 纯中继广播 | 140B · 0x0080000F | CSiegeBroadcastHandler | **一致(低危备注)** | 140B 原样回显广播；原版槽位状态过滤（<0x14 且 ≠0）不可辨识，主侧广播全部 GS（类注释已申报）；obs=F |
| 0x10 | sub_140025AD0 | 写+回 | 40B · 0x00800010 | CSiegeNpcMarkHandler | **一致** | sub_140018D60 写点（名字取行才写 + REG_MARKS@36）对；obs=F |
| 0x11 | sub_140025B80 | 写+回 | 36B · 0x00800011 | CSiegeGuildMarkResetHandler | **一致** | 140018F90 写点对；obs=F |
| 0x12 | sub_140025C10 | 写+回 | 40B · 0x00800012 | CSiegeGuildGiveUpHandler | **有差 P2-1** | 主侧缺 [36..39]=DEL_MARKS（辅助 sub_1400191C0 写三段，主侧只写两段，CSiege80Handlers2.cs:460-470）；obs=F |
| 0x16 | sub_140025CB0 | 写+回 | 28B · 0x00800016 | CSiegeNpcRemoveHandler | **一致** | ；obs=F |
| 0x17 | case内联 L4097-4118 | 纯中继广播 | 36B · 0x00800017 | CSiegeBroadcast17Handler | **一致(低危备注)** | req[10..35] 原样广播；过滤同 0x0F；obs=F |
| 0x18 | sub_140025E70 | 写+回 | 20B · 0x00800018 | CSiegeModifyMoneyHandler | **一致** | 前置守卫 req[0x0C]<0→result=0 不触库，主侧 TryAccept 同构；obs=F |
| 0x19 | sub_140025F20 | 写+回 | 20B · 0x00800019 | CSiegeResetCastleTaxHandler | **一致** | ；obs=F |
| 0x1A | sub_1400260D0 | 写+回 | 20B · 0x0080001A | CSiegeResetSiegeGuildHandler | **一致** | ；obs=F |
| 0x1B | sub_140026280 | 写+回 | 20B · 0x0080001B | CSiegeResetRegSiegeHandler | **一致** | ；obs=F |
| 0x1C | case内联 L4132-4177 | 纯中继多播 | 20+len · 0x0080001C | CSiegeMulticastHandler | **有差 P1-1** | 原版按 `HIWORD(槽记录+7)==req[10..11]` **只发同 MapSvrGroup 的 GS**；主侧 `BroadcastDevsFrameAsync` 发全部 GS（CSiege80Handlers.cs:579）——帧构造本身（len+20、[10..19] 头+req 体）逐字对；obs=F |

小计：写侧族基类 `CSiegeWriteHandlerBase` 与原版逐 case 对得很紧；两处有差 = 一处漏一列（P2）、一处定向退化广播（P1）。**sub_14007F8A4 = thunk_FUN_14007f5fc = 分配器**（`ds_all_index.tsv:1118`），0x1C 的 2MB 缓冲即它分配。

---

## 三、0x0F 商城/重置族（13/13 一致）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00/0x01/0x10 | sub_14001C000/C260/C4C0 | 写(EXEC)+回 | 56B · 0x000F00XX · [44/48/52]=Day/Wek/Mon(缺列−1) | CResetInfoHandler×3 | 一致 |
| 0x02 | case内联 L1063-1101 | 写(UPDATE CtlCode)+回 | 32B · 0x000F0002 · [29]=成功1 | CCharCtlCodeHandler | 一致 |
| 0x03 | sub_14001CA50 | 读写(改名+扣币)+回 | 56B · 0x000F0003 · [54]=status | CRenameCharacterPointsHandler | 一致（扣币仅当 status≠1 语义同） |
| 0x04 | sub_14004F1A0 | 读写(扣 WCoinP)+回 | 40B · 0x000F0004 · [32]=status | CCashShopPointHandler | 一致 |
| 0x05 | case内联 | 写 | 无回帧 | SqlSubTemplateHandler(ThirdQuestSet) | 一致 |
| 0x06 | case内联 | 读+回 | **16B · 0x00FD0031 换头** | CThirdQuestHandler | 一致 |
| 0x07 | sub_14005DC50 | 写(upsert；headmap 误标只读) | 无回帧 | CMasterSkillTreeHandler | 一致（Name@23/ML@36/MP@40/EXP@48/blob360@56） |
| 0x08 | sub_14005DE00 | 读+回 | **424B · 0x00FD0033 换头** · blob 360B hex 解码 | CMasterSkillTreeBackHandler | 一致（hex 解码判例沿 G4 sub_1400621D0 定案=合规漂移） |
| 0x11 | sub_14001CD80 | 读(密码校验)+回 | 72B · 0x000F0011 · [10]=0/1/2 | CMembPwdCheckHandler | 一致 |
| 0x12 | case内联 | 写(SP) | 无回帧 | SqlSubTemplateHandler(MonsterKillCount) | 一致（5 参偏移逐字对） |
| 0x13 | sub_14001C720 | 读写(三币扣)+回 | 40B · **回帧 sub=0x12** | CCashShopMultiPointHandler | 一致（跨 sub 应答已对齐） |

---

## 四、0x75 神器/翅膀核心族（11 项：9 一致 + 2 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_14000C8A0 | 读+回 | 40+29n · 0x00750000 · [32..35]=行数 · 行 29B(ItemInfo25 hex 解码) | CArtifactSystemHandler | **一致**（SQL 失败 send(0)=noop≈不发；obs=T golden） |
| 0x01 | case内联 | 写(DELETE+循环 INSERT) | 无回帧 | CArtifactSaveHandler | 一致 |
| 0x02/03/04 | case内联 | 写 | 无回帧 | SqlSubTemplateHandler×3 | 一致（偏移逐字对） |
| 0x05 | sub_1400679A0 | 读+回 | 48+64n · 0x00750005 | CWingCoreHandler(0x05) | **一致(低危备注)**：主侧把 [43] 当成功旗标（失败置 1），原版该字节=新建 2MB 零页残留（实际 0）；obs=T |
| 0x06 | sub_140067D70 | **写(upsert WingCoreItem)** | 无回帧 | CWingCoreHandler(0x06) 注册但 **no-op** | **有差 P1-2**：`if (_sub != 0x05) return;`（CWingCoreHandler.cs:46）→ 整支被吞，翅膀核心保存永不落库（headmap 只登 SELECT 首条、实为 INSERT/UPDATE 全列 upsert） |
| 0x07 | case内联 | 写(DELETE) | 无回帧 | SqlSubTemplateHandler(WingCoreDelete) | 一致 |
| 0x08 | sub_1400686E0 | **写(upsert)** | 无回帧 | CWingCoreHandler(0x08) 注册但 **no-op** | **有差 P1-2**（同 0x06） |
| 0x10 | sub_140005A10 | 写(INSERT/UPDATE Inventory 3710B) | 无回帧 | CAbilityEnhancementCoreHandler(0x10) | 一致（obs=T golden_live3） |
| 0x11 | sub_140005780 | 读+回 | 3768B · 0x00750011 | CAbilityEnhancementCoreHandler(0x11) | 一致（obs=T） |

---

## 五、0xFB 幻影寺联赛族（11/11 一致）

回包头 = **0x7D**（0x007D00XX），主侧以 `SendFrameAsync(0x7D,…)` 对齐。

| sub | 原版 | 方向 | 原版回帧 | 判定 |
|---|---|---|---|---|
| A1/A2/A4/A5/A8/AA | 内联+sub_14004D9E0 | 写(SP) | 无回帧 | 一致（A2 八参序 44/32/36/40/48/52 逐字对；AA 的 UpdateITL_RewardReceived 在日志参数位，非 SQL） |
| A6 | case+sub_14004DB90 | 读+回 | 11+13n · 0x007D0001 · 行 13B（名8B/mRank@9/mWin@11/mLose@12）· 上限 56（`0x37<bVar9`） | 一致（cap 56 同） |
| A7 | case+sub_14004DF00 | 读+回 | 11+13n · 0x007D0002 · 多 mITLType@10 | 一致 |
| A9 | case+sub_14004E380 | 读+回 | 11+24n · 0x007D0009 · 行 24B | 一致 |
| AB | sub_14004E850 | 读+回 | 20B · 0x007D0004 · [12..15]=req[20..23]、[16]=mEnterCount · **恒发** | 一致 |
| AC | case内联 | 读+回 | 20B · 0x007D0005 · [12..15]=req[24..27]、[16]=首列 atoi · **恒发** | 一致 |

---

## 六、0x28 QueryManager 族（10 项：0 一致 + 10 有差）—— 本轮最集中问题族

原版是进程内 `std::map<string,1736B>`（CriticalSection 串行化）的名字占用注册表，11 个 sub 全是 CRUD + 查询回包，**零 SQL**。主侧 `CQueryManagerHandler`（head 级，CQueryManagerHandler.cs）以 ConcurrentDictionary 承载，但**回包载荷与原版 case 体系统性不符**（类注释自称"逐字复刻"，实核不成立）：

| sub | 原版 | 原版回帧 | 主侧现状 | 判定 |
|---|---|---|---|---|
| 0x00 | B7F0 搜索 | **变长 64+228n**（行=命中记录×0xE4；[44..47]=0、[52..55]=1、[56..59]=结果码） | 固定 64B 纯回显 + 把注册表计数写 [46..49] | **有差 P1-3** |
| 0x01 | BB30 | 变长（同构写缓冲） | 同上（00/01 共用） | **有差 P1-3** |
| 0x02 | A7C0 查找+AA20 更新 | 48B · [44..47]=dword 0/−1 | 48B · byte 0/1 写 **[40]**（`frame[size-8]`，:99） | **有差 P2-2** |
| 0x03 | A7C0/AEB0/B710 | 56B · [44..47]=0/−1 · [48]=req[52] | 56B · [46]=0/1 · 无 [48] 回显 | **有差 P2-2** |
| 0x04 | BE90 擦除 | **48B**：成功支 0x00280004 / 另一支 **0x0028000A** | EraseOnly 只删内存，**不发帧** | **有差 P1-4** |
| 0x05 | B090 查找+B530 更新 | 56B · [44..47]=0/−1 · [48]=req[43] | InsertReply 语义=插入+回显 req[10..55]（[48]=req[48]） | **有差 P2-2** |
| 0x06 | A7C0/B090/1B2C0/C0D0 | 72B · [44..47]∈{0,1,−1}；成功时另发 **64B 定向通知**（C0D0 按 ServerCode 定向） | 72B · byte@43 · 无定向通知 | **有差 P1-5** |
| 0x07 | stricmp 遍历注册表树 | **变长 56+16n**（count@48、行 16B@56） | 固定 64B 纯回显 | **有差 P1-6** |
| 0x08 | B090 查找 | 72B · [44..47]=0/−2 + 记录字段[48..68] | `frame[54+18]=frame[72]` **越界写**（byte[72]）→ 每请求抛异常被外层 catch 吞 → **永不回帧** | **有差 P0-1**（CQueryManagerHandler.cs:170-172） |
| 0x30 | A7C0+AA20 补丁 | **无回帧**（命中改 3 字段更新注册表） | 按 48B FindAndReply **多发** + 不更新 | **有差 P2-3** |

---

## 七、0xE7 BattleCore 族（9 项：6 一致 + 3 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_14000D0D0 | 读+回 | 24B · 0x00E70000：[12..15]=req[12..15] 回显、[16]=Result byte、[17..19]=RegisterState/Month/Day、[20]=req[48] | CBattleCoreHandler(0x00)：Result 写 **dword@[10..13]**、field2 1B@14、无回显 | **有差 P2-4**（obs=T，golden 帧即 [12..15]=回显，可立即对拍修） |
| 0x01 | sub_14000D3A0 | 写(EXEC **7参**)+回 | 20B · 0x00E70001：[12..15]=req[44..47] 回显、[16]=Result、[17..18] | 只传 2 参（取 @16/@27，原版 account@10/name@21/name2@32/u16@48/u8@50..52）+ 回帧缺三段 | **有差 P1-7** |
| 0x02 | sub_14000D580 | 写(跨库迁移)+回 | 20B · 0x00E70002：[12..15] 回显、[16]=结果码 | **新旧名读反**（原：源行=Name@27 旧名、改名=@16 新名；主侧 oldName@16/newName@27）+ **不发 20B 回帧** + AccountCharacter 双槽无条件 UPDATE（原版按占用槽二选一） | **有差 P1-8** |
| 0x03 | sub_14000DAE0 | 写(宠物跨库) | 无回帧 | CBattleCoreE7Handler(0x03) | 一致 |
| 0x04 | sub_14000DDA0 | 读+回 | 28B · 0x00E70004 恒发 | 同 | 一致 |
| 0x05 | sub_14000E140 | 写(EXEC 三向)+回 | 20B · 0x00E70005 恒发 | 同 | 一致 |
| 0x06 | sub_14000E2C0 | 写(取消+清槽)+回 | 20B · 0x00E70006 恒发 · [12..15]=req[32..35] 特殊回显 | 同 | 一致 |
| 0x07 | sub_14000E700 | 读+回 | 48B · 0x00E70007 恒发 | 同 | 一致 |
| 0x08 | case内联 | 无SQL+回 | 28B · 0x00E70008 · 发**请求方**槽 | CBattleCoreE7BroadcastHandler（类名 Broadcast，实为定向——与原版一致） | 一致 |

---

## 八、0x12 MuRummy/BombHunt 族（9 项：6 一致 + 3 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_14005B060 | 读+回 | 152B · 0x00120000：[12..13]=TotalScore **u16**、[14..15]=GameType列+常量1、[16]=SPUseCnt、**卡行 5B×27@[17..151]**（FF 预填） | CMuRummyMngHandler：TotalScore 写 i32@[12..15]、**卡行 10B×n@16..**（5 列各 i16，容量 13 行） | **有差 P1-9**（obs=T，可真帧对拍；S13 `MuRummy.h _tagMuRummyCardInfoDS` 5B/卡×27 同构旁证） |
| 0x20 | sub_140013AA0 | 读+回 | 66B · **0x00120020**：[12]=result、[14..15]=Score、[16]=GameState、[17..64]=TileState 48B | CBombHuntSetSelectHandler：回帧 sub 发 **0x00**（:713）+ result/Score/GameState 写 resp[2]/[4..5]/[6]——**帧头区 [1..9] 被 SendFrameAsDevsAsync 重写吞掉**；仅 TileState@17..64 幸存 | **有差 P0-2**（obs=T，真机帧在，可立即对拍修；F2 P0-1 的同病项，本轮坐实） |
| 0x21 | case内联 | 写(SP 5参) | 无回帧 | CBombHuntSetSaveHandler | 一致（obs=T） |
| 0x22/0x23 | case内联 | 写(SP) | 无回帧 | SqlSubTemplateHandler×2 | 一致（偏移逐字对） |
| 0x30 | case内联 | 写(27 槽循环 INSERT) | 无回帧 | CMuRummyCardLoadHandler | **有差 P2-5**：原版步进 **5B**（36+5i，逐槽判 FF 跳过继续），主侧步进 4B 且首空槽 break（槽位错读+遇空槽丢后面全部） |
| 0x32 | sub_14005B710 | 写(Upsert+卡更新) | 无回帧 | CMuRummySave32Handler | 一致（卡数=req[36]==1?4:1；Slot/Status/Sequence 偏移全对） |
| 0x33 | case内联 | 写(双 DELETE) | 无回帧 | SqlSubTemplateHandler | 一致 |
| 0x35 | sub_14005B880 | 写(Upsert+卡更新) | 无回帧 | CMuRummySave35Handler | 一致（req[35]+24 卡、==232 防溢跳过） |

---

## 九、0xFC 恶魔广场最终战族（8 项：7 一致 + 1 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_1400275E0 | 读(EXEC 5参)+回 | 20B · 0x00FC0000 恒回：[12..15] 回显、[16]/[17]=EnterCount/result | CDSFCanPartyEnterHandler | 一致 |
| 0x01/0x04/0x06 | case内联 | 无（"DONT USE." 仅日志） | 无回帧 | CDSFDeprecatedStubHandler×3 | 一致 |
| 0x02 | sub_140027820 | 写(SP 12参) | 无回帧 | CDSFUpdatePartyPointHandler | 一致 |
| 0x03 | case内联 | 写(SP 4参)+回 | 11B · 0x00FC0003 恒发 · [10]=1 | CDevilSquareFinalHandler(0x03) | 一致（obs=T） |
| 0x05 | sub_1400279F0 | 读+回 | **变长 12+40n** · 0x00FC0005：[10]=行数、[11]=req[10]、行 40B@[12..]（FUN_140028540 按模式 2/3/4 填行） | 恒 12B 且 [10] 恒 0 | **有差 P1-10**（obs=T 但真机仅见空表形态；有行时 GS 收到截断帧） |
| 0x07 | case内联 | 写(EXEC 6参)+回 | 20B · 0x00FC0007 恒发 · [12..15]=req[36..39]、[16]=atoi/−1 | CDSFGetRewardHandler | 一致 |

---

## 十、0x11 Gens 族（6/6 一致）

| sub | 原版 | 方向 | 原版回帧 | 判定 |
|---|---|---|---|---|
| 0x00 | sub_140046610 | 读(缺行自动建)+回 | 56B · 0x00110000 · [43]=结果、[44]=Family、[48..51]=Rank、[52..55]=Contribution | 一致（GensFrames.Build 逐字段对） |
| 0x01 | case内联+sub_140047280 | 写(DELETE)+回+广播 | 48B · 0x00110001 · [43]=0/1；随后**无条件** 24B 广播 0x00110070（[12..15]=req[43]、[16..19]=req[44]+1、[20..23]=−1） | 一致（sub_140047280 逐字对；广播 [10..11] 栈残留→主侧 0=合规漂移） |
| 0x02 | sub_140046A40 | 读+回 | 56B · 0x00110002 | 一致（obs=T，2026-09-14 真帧对拍） |
| 0x03 | sub_140046D50 | 写(UPDATE)+条件回帧/广播 | Rank==req[44]→56B；Rank 变→**只广播 24B 0x11/70**（min/max 序）不回 56B | 一致（分支全对） |
| 0x04 | sub_140047020 | 读+回 | 56B · 0x00110004 · [48..51]=Rank、[52..55]=Status | 一致 |
| 0x30 | case内联 | 写(INSERT/UPDATE) | 无回帧 | 一致 |

---

## 十一、0xE8 PeriodBuff 族（5/5 一致）

| sub | 原版 | 方向 | 原版回帧 | 判定 |
|---|---|---|---|---|
| 0x01 | case内联 | 写(WZ_PeriodBuffInsert str@12,u16@24,i32@28,i32@32) | 无回帧 | 一致（模板偏移逐字对） |
| 0x02 | case内联 | 写(WZ_PeriodBuffDelete str@14,u16@12) | 无回帧 | 一致 |
| 0x03 | case内联+sub_1400424C0 | 读+**多帧回** | 20B×n（≤10）· 0x00E80003：[10]=返回码、[12..13]=req[10..11]、[14..15]=BuffIndex、[16..19]=ExpireDate | 一致（三层发送条件同构；obs=T） |
| 0x04 | case内联 | 写(公会全员逐员 INSERT，≤80 人) | 无回帧 | 一致（原版内存名册→主侧 GuildMember 表等价替代，已申报） |
| 0x05 | case内联 | 写(循环 WZ_GuildMemberBuffDelete u16@12+2i，count=req[10]≤5) | 无回帧 | 一致 |

---

## 十二、新抓缺口清单（P0 ×2 项 · P1 ×12 项 · P2 ×7 项）

判定分布：**一致 86 · 有差 21 · 未取证 0**（86+21=107；"一致(低危备注)" 3 项计入一致）。

### P0（GS 侧必现错解，2 项）

| # | 项 | 主侧 file:line | 原版证据 | 症状 |
|---|---|---|---|---|
| P0-1 | **0x28/08 永不回帧**（越界写异常被吞） | `Handlers/CQueryManagerHandler.cs:170-172`（`frame[54+18]` = frame[72]，byte[72] 越界 → IndexOutOfRangeException → 外层 catch 吞） | case 0x28/8（IDA L3179-3198）：恒回 72B，[44..47]=0/−2 + 注册表记录字段 [48..68] | GS 的名字注册查询永远收不到应答；顺手修：结果标志应写 [44..47] dword 而非 [72] |
| P0-2 | **0x12/20 回帧 sub 错 + 三个字段被帧头重写吞掉** | `Handlers/CLoginChainHandlers.cs:713`（`SendFrameAsDevsAsync(resp, 0x12, 0x00)`，应 0x20）+ `:680-707`（resp[2]/[4..5]/[6] 落在帧头区 [1..9]） | sub_140013AA0：`local_62=0x120020`（回帧 sub=0x20）、[12]=result、[14..15]=Score、[16]=GameState、[17..64]=TileState | GS 按 sub 分流认不出 BombHunt 应答，且 result/Score/GameState 恒丢（只有 TileState 因偏移≥10 幸存）。修法与 F2 P0-1 同一刀：改绝对偏移 + 回帧 sub 0x20 |

### P1（帧面不等，可从代码直接补，12 项）

| # | 项 | 主侧 file:line | 原版证据 |
|---|---|---|---|
| P1-1 | 0x80/1C 定向多播退化广播 | `CSiege80Handlers.cs:579`（BroadcastDevsFrameAsync） | case 0x1C L4163-4173：`HIWORD(槽记录+7)==req[10..11]` 才发（同 MapSvrGroup 的 GS 组） |
| P1-2 | **0x75/06·08 写侧整支被吞**（WingCoreItem 永不落库） | `CWingCoreHandler.cs:44-49`（`if (_sub != 0x05) return;`，06/08 注册成 no-op） | FUN_140067d70 / FUN_1400686e0：SELECT 探针→INSERT/UPDATE WingCoreItem 全列 upsert（14KB 函数×2） |
| P1-3 | 0x28/00·01 回帧恒 64B（原版变长 64+228n）+ 计数域错位 | `CQueryManagerHandler.cs:76-91` | case 0x28/0·1 + FUN_14004b7f0/bb30：行区=命中记录×0xE4 自 [64]，[56..59]=结果码，[52..55]=1 |
| P1-4 | 0x28/04 擦除后无回帧 | `CQueryManagerHandler.cs:115-120` | FUN_14004be90：两次 send 0x30，成功支 0x00280004 / 另一支 **0x0028000A** |
| P1-5 | 0x28/06 成功时缺 64B 定向通知 + 结果域 byte@43 | `CQueryManagerHandler.cs:137-152` | case 0x28/6：[44..47]∈{0,1,−1}；成功经 sub_14004C0D0 向目标 GS（ServerCode 定向）发 64B |
| P1-6 | 0x28/07 回帧恒 64B（原版变长 56+16n 遍历结果） | `CQueryManagerHandler.cs:154-160` | case 0x28/7：CriticalSection 下 stricmp 遍历，count@48、行 16B@56 |
| P1-7 | 0xE7/01 SQL 参数错位 + 回帧缺三段 | `CBattleCoreHandler.cs:70-84` | FUN_14000d3a0：7参（account@10/name@21/name2@32/u16@48/u8@50..52）；回帧 [12..15]=req[44..47]、[16]=Result、[17..18] |
| P1-8 | 0xE7/02 新旧名读反 + 缺 20B 回帧 + AccountCharacter 双槽无条件 | `CEventInventoryHandler.cs:37-38,57-67`（且全文无 SendFrame） | FUN_14000d580：INSERT 源=Name@27（旧名）、改名值=全局缓冲（@16 新名）；迁移完回 20B（0x00E70002，[16]=结果码）；GameID1/2 按占用槽二选一 |
| P1-9 | 0x12/00 卡行结构错（10B×13 vs 5B×27）+ TotalScore 位宽错 | `CMuRummyMngHandler.cs:12-96` | FUN_14005b060：卡行 5B×27@[17..151]（&local_d7+row*5），TotalScore u16@[12..13]，[14..15]=GameType列+1；S13 MuRummy.h 5B/卡×27 同构 |
| P1-10 | 0xFC/05 回帧恒 12B（原版变长 12+40n 行表） | `CDevilSquareFinalHandler.cs:69-90` | FUN_1400279f0：[10]=行数、行 40B@[12..]、总长=40n+12（FUN_140028540 按模式 2/3/4 填行） |
| P1-11 | （并入 P1-3 计）0x28/00 [44..47]/[52..55]/[56..59] 语义域全部缺失 | 见 P1-3 | 同上 |
| P1-12 | （并入 P1-2 计）0x75/08 与 0x75/06 同刀可修 | 见 P1-2 | 同上 |

> 计数口径：P1 独立类 10 类（P1-1…P1-10），涉及 12 项。

### P2（单字段/语义级，7 项）

| # | 项 | 主侧 file:line | 原版证据 |
|---|---|---|---|
| P2-1 | 0x80/12 缺 [36..39]=DEL_MARKS | `CSiege80Handlers2.cs:460-470` | sub_1400191C0 写 [0x24..0x27]=DEL_MARKS 三段中的第三段 |
| P2-2 | 0x28/02·03·05 结果域错位/语义漂移（byte@[40]/[46]/全量回显 vs dword 0/−1@[44..47]） | `CQueryManagerHandler.cs:99,110,132` | case 0x28/2·3·5 |
| P2-3 | 0x28/30 多发 48B + 不更新注册表 | `CQueryManagerHandler.cs:62` | case 0x28/0x30 无 772F0（命中→AA20 更新） |
| P2-4 | 0xE7/00 Result 域错位（dword@10 vs byte@16 + RegisterState/Month/Day@17..19 + 回显缺） | `CBattleCoreHandler.cs:40-68` | FUN_14000d0d0（local_48@16 char、local_47@17..20、local_44@20） |
| P2-5 | 0x12/30 槽步长 4B vs 5B + 首空槽 break | `CBTierMiscHandlers.cs:150-170` | case 0x12/30（`i+v89+36` = 36+5i，逐槽判定继续） |

> P2 计 5 独立类、7 项（0x80/12、0x28/02、0x28/03、0x28/05、0x28/30、0xE7/00、0x12/30）。

**不入缺口（合规漂移/判例排除）**：0x80 各 case 的 result"失败栈残留→主侧 0"（0x09 等）；0x80/0F·0x17 广播槽位过滤不可辨识（类注释已申报，广播全部在线 GS 等价）；0x75/05 [43] 旗标 vs 零页残留（失败帧 1 字节差）；0x0F/08 与 0x75/00 的 hex→binary 解码（G4 sub_1400621D0 判例）；0x11 广播帧 [10..11] 残留；0xE8/04 内存名册→GuildMember 表等价；0xFC/05 的"实测恒 12B"备注（空表形态，结构性公式仍按 P1-10 开缺口）。

---

## 十三、跨季旁证（职责级）

- **S13**（`emulador-muemu-s13/.../DataServer/`）：
  - `CastleDBSet.cpp:222` `EXEC WZ_CS_ModifyTaxRate %d,%d,%d`（iMapSvrGroup, iTaxType, iTaxRate）——佐证 0x80/07 三参序，主侧一致；
  - `MuRummy.cpp:47` `SELECT Color,Number,Slot,Status,Sequence FROM MuRummyCard` + `MuRummy.h` `_tagMuRummyCardInfoDS`（**5 字节/卡** × MURUMMY_MAX_CARD=27）——**佐证 P1-9**（0x12/00 卡行 5B×27）与 0x12/30 的 27 槽循环（P2-5 的 5B 步长）；
  - `CBombHuntDBSet.cpp` WZ_BombHuntSetSelect / `GensSystem.cpp` Gens_Reward——0x12/20、0x11 族为 S13 已有面。
- **S12**（`Sources S12/.../DSprotocol.cpp`）：WZ_CS_GetCastleTotalInfo、MuRummy、DevilSquareFinal 已存在；**无 WZ_ITL_\*/Gens_Reward/AbilityEnhancementCore/WingCoreItem/BattleCore\*（S16+ 新面，无源码旁证可用）**。
- **S9.5**（`IGCN-S9.5-完整版/zSources/DataServer/DSprotocol.cpp`）：仅 WZ_CS_GetCastleTotalInfo 命中（老牌攻城面）；MuRummy/ITL/DSF 均无——佐证"0xFB/0x75/0xFC 属 S16+ 新功能，帧长差异非跨代漂移"。
- **S16/OpenMU**：无独立 DS（职责在 Game/Login 侧），不提供帧级旁证。
- **S17/S18/S20（MUDevs 同血统）**：仅二进制+ini，`DataServer.ini` 键面只有 ODBC/端口/通用项（RestoreDay、MonsterSoulConverter* 等），**无本轮各族能力键**，不构成旁证；真值仍以 S21 二进制伪码为准。

## 十四、复跑指令

```bash
# 1) 函数体切片（已存盘，可复跑）
python _f1_build_json.py        # 重建 DS-F1-结果.json（107 项）

# 2) 帧常量/长度抽取（对 _f1_funcs.json 每函数体）
#    正则：= (1[0-9]{6,7}); / = 0x[0-9a-f]{6,8};（回帧 head/sub dword）
#          FUN_1400772f0\([^;]*,(\w+)\)（发送长度）
#          \+= 0x[0-9a-f]+（变长行步进）
# 3) P0-1/P0-2 收口 A/B（修复后）
#    tools/ab_new.py 追加 ('0x28/08',0x28,0x08,…)、('0x12/20',0x12,0x20,…)
```

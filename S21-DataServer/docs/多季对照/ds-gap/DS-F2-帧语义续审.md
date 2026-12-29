# DS-F2 · 单 sub 长尾帧语义续审（103 对照点 / 78 head）

生成：2026-10-24 · lane F2 · 只读源码，未改 `S21-DataServer/src` 任何文件。
配套机读结果：`DS-F2-结果.json`（103 项，判定枚举 = 一致/有差/未取证/未审）。

---

## 一、范围与方法

**范围**：`DS-F2-input.json` 全部 103 项 = 大族 6 个（0xBC×6、0xE4×6、0x17×5、0x27×5、0x77×5、0x0E×4，共 31 项）+ g2 已定案 9 项（0x05/0x0C/0x1A/0x23/0x7C/0x90/0xE9/0xEC/0xFE，快核帧长与方向）+ 单 sub 长尾 63 项。

**证据链**：
1. `.ida-mcp/_disp_1400296e0.c`（主分发器 **IDA 全量 case 体**，6078 行）——本轮的主证据，内联支不再依赖 exec78 转述；
2. `reverse-artifacts/analysis_outputs/ds_all_functions.c` + `ds_decomp.json`（52 个 Hex-Rays + 14 个 Ghidra 函数体，含 0x140059D30/0x14004C3A0/0x14004CF00 等 G4 未覆盖者）；
3. G4 三正则复跑（帧常量 `= 1xxxxxxx;` → [6..9] dword 直读回帧 head/sub；`sub_1400772F0` 发送与长度；`n\d+` 定长/变长）——注意该正则只命中 head 0x10~0x19 的常量，本轮全部改由函数体直读；
4. 主侧：`DataServerHost.cs` 323 行注册 + 127 个 handler 的实际构帧代码（一切以 2026-10-24 当前源码为准）。

**帧模型**（沿用 G4）：`[0]=0x38 · [1..4]=总长 i32LE · [5]=0xF9 · [6]=回帧 sub · [8]=head`。主侧构帧出口 `SendFrameAsync`（payload 落 [10..]）与 `SendFrameAsDevsAsync`（**整帧绝对偏移、发送前仅重写 [0..9]**，DataServerHost.cs:1188-1208）。

**判定口径**：沿用 G4——码值/寄存器/跨代帧长不算差异；原版未初始化栈 → 主侧清零 = 合规漂移；observed=False 只代表伪码级对齐。

---

## 二、本轮最重要发现：批次⑥ 读侧系统性 −10 位移（P0-1，7 项）

**根因**：`CLoginChainHandlers.cs` 的批次⑥ handler 按 **payload 相对偏移**（`WriteEchoToPayload`：`payload[0..12]=req[10..22]`、注释明言 `payload[N] == frame[10+N]`）写帧，却调用 **绝对语义** 的 `SendFrameAsDevsAsync`（把传入数组按整帧原样上线，仅重写 [0..9]）。结果：**作者写的每一个字节都比正确位置提前 10 字节上线**；`resp[6..9]` 一类的写点则直接被帧头重写吞掉。三证闭环：
① `SendFrameAsDevsAsync` 代码（:1188）无任何 +10 搬移；
② 作者注释自认目标帧位（如 `resp[33] = 1; // 帧 [43] = result`）；
③ 原版布局由分发器 `_OWORD` 局部变量算术钉死（`BYTE11(v558[2])` = 帧[43]、`memset(&v558[2]+12)` = 帧[44..]）。

台架旁证：`tools/ab_new.py` 的 17 个读侧用例只含 0xF8/0xFB/0xFC/0xBC 四族，**0x17/0x24/0x26/0x27/0x6F/0xE5/0xF0/0xF1 从未进逐字节对拍**；「C7 粒度真帧对拍已定案等价」是记账口径（总账 §198），非字节比对。git 考古（初始提交 260ec6b 起）该模式即如此，非 E 轮回归。

**受影响项（同一修法：改用 `WriteEcho`/绝对偏移，或改回 `SendFrameAsync`）**：

| 项 | 原版布局（帧绝对） | 主侧现状 | 症状 |
|---|---|---|---|
| 0x17/00 HelperData 读（560B） | [43]=result、[44..555]=Data 512B | result@33、blob@34..545 | GS 读到的 result 实为 blob[9]，Data 整体错位 |
| 0x24 SNSData 读（304B） | [43]=result、[44..299]=256B、[300..303]=FF | 同构 −10 | 同上 |
| 0x26/00 EventInventory 读（848B） | blob 800B@[43..842]（v574=rsp+1E0B=帧+0x2B） | resp[33..832] | 同上 |
| 0x27/00 MuunInventory 读（2624B） | blob 2575B@[43..2617]（v581=rsp+21AB） | resp[33..2607] | 同上 |
| 0xE5/02 GremoryCase 列表 | result@[16]、行数@[17]、行@[20+56k] | result/count 写 resp[6]/resp[7]→**被帧头重写吞掉**、行@10+56i（−10） | GS 永远读 0 行 0 结果 |
| 0xF0/00 传送点列表 | 行数@[16..19]、行@[20+4k] | count 写 resp[6..9]→吞、行@10+4i（−10） | 同上 |
| 0xF1/00 进化兽读（96B） | 5 组@[16..75]、AccumDmg@[80..87]、result@[88] | 全部 −10，m=0 组落帧头区被吞 | 同上 |

> 修复建议：一个 PR 统一改 8 处调用点（含本 lane 外的 0x12/20 CBombHuntSetSelectHandler，resp[2]→帧[12] 同病）；改完向 `ab_new.py` 补 0x17/00、0x24、0xE5/02 三个用例即可字节级收口。

---

## 三、大族矩阵

### 3.1 0xBC 狩猎记录（6/6：5 一致 + 1 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 | 证据 |
|---|---|---|---|---|---|---|
| 0x10 | sub_14004C3A0 | 读 | 20+88n（≤60 行），sub 同码 0x00BC0010 | CHuntingRecordLoadHandler 20+88n | **一致** | 行 88B/0x58 步进、[11]=行数、[12..19] 回显逐字段对（A/B 定案复核）；`FUN_14004c3a0` 尾部 header 写+单播 |
| 0x11 | case 内联 | 写(批量) | **无回帧**（成功 return 1 / 失败 LABEL_499） | CLoginNotifyHandler(0xBC/11) 无回帧 | **一致** | IDA case 0xBC/11：count=u8@10、行 88B@48、name@11/acct@22/ci@40、21 参 SP；CLoginChainHandlers.cs:852-916 |
| 0x12 | case 内联 | **读(条件回包)** | 有行 ⇒ 20B：[10]=1、[12..15]=req[32..35]、[16]=atoi(UserOpen 列)/−1；无行/失败不回 | CLoginNotifyHandler(0xBC/12) **吞帧** | **有差 P1-1** | _disp L4578-4614（12320786=0x00BC0012，LABEL_669 单播）；主侧该键无分支（源码注释自认『留下一批』） |
| 0x13 | case 内联 | 写 | 无回帧（LABEL_182） | CHuntingRecordUserOpenSaveHandler | **一致** | name@10/acct@21/i64@40/u8@36 对 |
| 0x14 | sub_14004CF00 | 读 | **104B 恒回**（0x00BC0014），行栈变量复用=末行生效 | CHuntingRecordLoadCurrentHandler 104B | **一致** | local_97=0x68；栈对齐空洞 [16..17][26..27][36..39]+尾 4B 全对（A/B 定案复核） |
| 0x15 | case 内联 | 写 | 无回帧 | CHuntingRecordDeleteHandler | **一致** | i64@48,u16@36,i32@40,u8@44,u8@45 |

### 3.2 0xE4 ChaosCastleFinal（6/6 一致）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_14001AAC0 | 读 | **812B 恒回**（0x00E40000）：[10]=行数≤50，行 16B=mName 10+NUL+mRank(缺列 0xFF)+mPoint(缺列 −1)；exec 失败也发 | CChaosCastleFinalHandler 812B（catch→仍发） | 一致 |
| 0x01 | 内联 | 写 | 无回帧（LABEL_496） | EXEC ChaosCastleFinal_Save @10,4×i32@24..36,u8@40 | 一致 |
| 0x02 | 内联 | 读 | **20B 恒回**（0x00E40002）：[12..15]=req[12..15]、[16..19]=−1→atoi | 同构 | 一致 |
| 0x03 | 内联 | 写 | 无回帧 | EXEC ChaosCastleFinal_Renew u8@10 | 一致 |
| 0x04 | 内联 | 写 | 无回帧 | EXEC BattleCoreSetChaosCastleSurvivalReward @10,u8@21,u8@22 | 一致 |
| 0x05 | 内联 | 写 | 无回帧 | EXEC BattleCoreSetChaosCastleReward @10,u8@21 | 一致 |

### 3.3 0x17 MuHelper（5 项：3 一致 + 2 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | case 内联 | 读 | 560B：回显[10..42]、[43]=result、[44..555]=512B（无行 FF+result=1） | **−10 位移** | **有差 P0-1** |
| 0x30 | case 内联 | 写 | 无回帧（probe ci@552 + blob 512@34 + name@23） | SqlSubTemplateHandler 逐字对 | **一致** |
| 0x31 | sub_1400597E0 | 读 | **48B 恒回**：无行标志@[16]、六列@20..43、[44..47]=−1（或内存会话值）、[12..15]=req[32..35] | 4 列@20..35、标志误@[20]、回显/尾 dword 缺 | **有差 P1-6** |
| 0x32 | case 内联 | 写 | 无回帧 | INSERT/UPDATE 六列逐字对 | **一致** |
| 0x34 | sub_140059D30 | 内存 map | 20B 恒回（0x00170034）：[10]=flag、[12..15]=req[28..31]、[16..19]=req[32..35]；**发往槽号=req[24..27] 的 GS** | CBadNameMapHandler 字段对、回请求方 | **一致**（定向差异低危未取证） |

### 3.4 0x27 Muun（5 项：3 一致 + 2 有差）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | case 内联 | 读 | 2624B：blob 2575B@[43..2617]（无行 FF） | **−10 位移** | **有差 P0-1** |
| 0x01 | sub_14005BA10 | 读 | 40+12n（count=req[32]，项 8B@40+8i：kind/serial，逐项探针 INSERT Time=0），回显区 [10..38] | 40+12n 行区对，**回显区全 0** | **有差 P1-5** |
| 0x02 | case 内联 | 写 | 无回帧（count=req[23]，8B@24） | 同构 | **一致** |
| 0x03 | case 内联 | 写 | 无回帧 | DELETE MuunPeriodItem serial@24 | **一致** |
| 0x30 | case 内联 | 写 | 无回帧（blob 2575@34、ci@2616） | 同构 | **一致** |

### 3.5 0x77 Labyrinth（5/5 一致）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | sub_140053800 | 读(缺行建) | 88B（0x00770000），无行 INSERT(41B 绑定)+回包 | 88B BuildQueryFrame | 一致（末尾 reward claim=原版 FUN_1400557E0） |
| 0x01 | sub_140053D80 | 写 | **无回帧**（0 send） | 纯写 | 一致 |
| 0x07 | case 内联 | 写 | 无回帧（失败也只 error-L3） | SqlSubTemplateHandler | 一致 |
| 0x08 | sub_140053F60 | 读 | **192B**（5×32B 名次记录+LeagueElement@184） | 192B（2026-10-17 重写） | 一致（TOP 形参恒 5——GS 要更多时未取证） |
| 0x09 | sub_140054400 | 写(结算) | 无回帧（0 send） | LabyrinthSettlement | 一致 |

### 3.6 0x0E 活动事件（4/4 一致）

| sub | 原版 | 方向 | 原版回帧 | 主侧 | 判定 |
|---|---|---|---|---|---|
| 0x00 | case 内联 | 读(自动建行) | 48B（0x000E0000）：回显[10..42]、[43]=Status | BuildLeoFrame 绝对偏移✓ | 一致 |
| 0x01 | sub_14005C570 | 读(跨日重置) | 48B（0x000E0001）：[43]=Status/0 | 同构+ShouldReset | 一致 |
| 0x30 | case 内联 | 写 | 无回帧 | EventLeoTheHelper INSERT/UPDATE | 一致 |
| 0x31 | case 内联 | 写 | 无回帧（RewardDate=GETDATE()） | 同 | 一致 |

---

## 四、g2 快核（9/9 一致，其中 2 项 G2 缺口经核实已修）

| head | g2 结论 | 本轮帧面快核 |
|---|---|---|
| 0x05 | 支内缺支（ExtWarehouse 读路+32B ack） | **E 轮已修**：WarehouseHandler.cs:81-136 有 Number≠0 分流、INSERT 建行、32B ack（0x50001→[6]=0x01） |
| 0x0C | 读支 4 列+多加谓词 | **E 轮已修**：CQuestHandler.cs:55（SELECT * 无谓词、11 列、88B 布局） |
| 0x1A / 0x23 / 0x7C / 0x90 / 0xE9 / 0xEC / 0xFE | 5/5、4/4、3/3、4/4、3/3、2/2、3/3 等价 | 回帧 40/40/48B、48+18n、2968B+32B、72+20n+56B、28+12n、28B、无回帧(00/02)+多帧(01) 全对 |

---

## 五、单 sub 长尾汇总（63 项 → 55 一致 / 8 有差）

**一致（55）**，按批归并：

| 批 | 项 | 关键钉点 |
|---|---|---|
| 登录/角色 | 0x00(16B ack+0xF2/112B+0xF3/32B 推送)、0x01(48+96n)、0x02(80B)、0x03(40B)、0x04(9152B+条件 0xFD/08·09 各 20B)、0x4B(40+40n)、0x4C(无回帧) | 全部有函数体/注册表双证 |
| 查询/校验 | 0x07(80B 字段级)、0x08(80B)、0x0A(48B)、0x0B(56B result@54)、0x1F(20B)、0x22(40+12n/写 0x4A) | |
| 广播 | 0x1E(20B)、0x20(120B)、0x21(164+n≤2048) | |
| SqlTemplate 直通 | 0x39/0x3A/0x3B/0x3C-0x40/0x42/0x49/0x4A/0x4E/0x52/0x55/0xE3/0xEA/0xED(sub=2 守卫) | SQL 原文+实参偏移逐字对；全无回帧（LABEL_182/496/497） |
| 写侧 | 0x30(A/B'd)、0x31(blob 5975+列门控)、0x33、0x34(12B 步进@24)、0xE2、0xF1/01、0xF6(A/B'd)、0x6F/01、0x26/30、0x27/02·03·30 | |
| 攻城读族 | 0x81(72+28n)、0x82(28+28n)、0x83(28+16n)、0x85(24+24n)、0x87(20B)、0x88(24+20n，行预填 −1) | case 体常量+行宽逐一对 |
| 其它 | 0xBC/10·11·13·14·15、0xE4×6、0x77×5、0x0E×4、0xF7(**回帧 head=0xF6** 跨头应答✓)、0xF2(20+64n)、0xEE(36/32/36B+清零)、0xFE | |

**有差（8 项）**：0x09（P0-4）、0x70（P1-4）、0x72（P1-3）、0x84（P0-2）、0x86（P0-3）、0x89（P0-2）、0xBC/12（P1-1）、0x6F/00（P1-2）——详见 §六。

---

## 六、新抓缺口清单

**计数：P0 ×6 类（12 项）· P1 ×6 类（7 项）**。判定分布：**一致 86 · 有差 17 · 未取证 0**。

### P0（帧面已伪码钉死，GS 侧必现错解）

| # | 项 | 主侧 file:line | 原版证据 | 症状 |
|---|---|---|---|---|
| P0-1 | **批次⑥ 读侧系统性 −10 位移**（0x17/00、0x24、0x26/00、0x27/00、0xE5/02、0xF0/00、0xF1/00，共 7 项） | CLoginChainHandlers.cs:90-110/141-162/172-207/297-337；CGremoryCaseListHandler.cs:83-99；CFavoriteWarpListHandler.cs:95-113；CEvolutionMonsterLoadHandler.cs:76-106 | 各 case 体 _OWORD/局部栈偏移（帧[43]/帧[44..] 等）+ SendFrameAsDevsAsync 绝对语义（DataServerHost.cs:1188） | result/count/行区整体错位；resp[6..9] 写点被帧头重写吞掉（0xE5/02、0xF0/00 的行数完全丢失） |
| P0-2 | **0x84/0x89 回帧 sub 发 0x40，原版 0x00** | CCastleNpcHandler.cs:89（`SendFrameAsDevsAsync(resp, _head, 0x40)`） | case 0x84：8650752=0x00840000；case 0x89：8978432=0x00890000（docstring 误算 0x840040/0x890040） | GS 按 sub 分流认不出 NPC 购买/升级结果 |
| P0-3 | **0x86 成功旗标恒 0 + 行区 +4 位移** | CFinalGapHandlers.cs:186-207（payload.CopyTo(frame,20)） | FUN_140026430：[12..15]=1、[16..17]=req[10..11]、[20..23]=行数、行@24+12i | GS 把每次公会联合查询读成『SQL 失败』，且行数据错位 |
| P0-4 | **0x09 宠物读帧长/行宽双错** | CPetItemHandler.cs:48-66（4+8n：行 8B=[lvl i16][exp i32]） | FUN_140023490：40+16n（count=req[33]，行 16B=[kind][3B][serial4][level][3B][exp4]，头 [10..33] 回显） | 帧长不等（14+8n vs 40+16n）、行结构/回显区全缺 |
| P0-5 | （并入 P0-1 计）0xE5/02、0xF0/00 的「行数被吞」子症状 | 见 P0-1 行 | 同上 | GS 恒读 0 行 |
| P0-6 | （并入 P0-1 计）0xF1/00 m=0 组落帧头区 | 见 P0-1 行 | 同上 | 第一组 MonsterIndex 恒 0 |

### P1（帧面不等，可从代码直接补）

| # | 项 | 主侧 file:line | 原版证据 |
|---|---|---|---|
| P1-1 | **0xBC/12 吞帧**（原版有行回 20B） | CLoginChainHandlers.cs:778-780（键注册但 HandleAsync 无分支） | case 0xBC/12：20B=[10]=1,[12..15]=req[32..35],[16]=UserOpen 值 |
| P1-2 | **0x6F/00 状态字节落帧头区被吞** | CRestoreInvenQueryHandler.cs:101-108（resp.AsSpan(6,4)） | GS 恒读 [16..19]=0=『有行』，无行 FF 模板被当数据 |
| P1-3 | **0x72 离线数据查询四处不等** | COfflineDataQueryHandler.cs:272-308 | 帧甲 sub 应 0x00（7471104=0x00720000）；帧乙应定向单 GS（ServerCode 匹配）而非广播；帧乙/帧甲多处偏移差（详见 JSON） |
| P1-4 | **0x70 离线 map 写侧缺失**（0x71/0x72 命中链失效） | CLoginNotifyHandler(0x70) 吞帧 | case 0x70 = map 插入（key=req[32..]，48B 值），sub_14001B470 |
| P1-5 | **0x27/01 回显区 [10..38] 未填** | CMuunSystemHandler.cs:96-120 | FUN_14005ba10 回显 req + [33..36]/[37..38] |
| P1-6 | **0x17/31 内容差**（标志@[20] 应@[16]、缺 2 列、[44..47] 应 −1/会话值、[12..15] 应回显） | CMuHelperPlusHandler.cs:41-58 | sub_1400597E0 |
| P1-7 | **0xF0/2F·30·31 三支缺失**（14B 广播/48B 广播/44B 定向回 sub 0x32） | 未注册（落 Census 兜底） | case 0xF0 内联三支（15728688/89/90） |

**不入缺口（判例排除/低危备注）**：0x17/34 原版发往 req[24..27] 槽号 GS（GS 自填则等价，未取证）；0x31 门控=特征位 vs 列存在探测；0x77/08 TOP 形参恒 5；0x71 命中判据 dword vs u16（随 0x70 修复一并修）；0x00 的 0x90/40B 推送来源（G2§5 未证）；0x21 超长支未逐行；0x08/0xE0/0xF2 字段级未全核（长度/方向/键已对）。原版自身栈残留→主侧清零（0x82/0x83/0x85/0x88 的 [18..23]、0xBC/10 [10]、0x18 族等）均为合规漂移。

---

## 七、跨季旁证（按需抽查，职责级）

- **S12**（`E:\IGCN S21\Sources S12\DataServer\DataServer\DSprotocol.cpp`）：GD_Resp/DG_Req 命名与本轮 head 语义一一对应（GDReqCheckUseItemGremoryCase→0xE5/00、GremoryCaseDeleteItem→0xE5/01 等，主侧 CGremoryCaseWriteHandler 注释已引 :6142/6163）；0xF7→0xF6 跨头应答在 S12 `CQuestExp::DG_ANSWER` 同构。
- **S9.5**（`E:\IGCN S21\IGCN-S9.5-完整版\zSources\DataServer\DSprotocol.cpp`）：无 0xBC/0xE4/0x77/0x27 族（S21 新功能），0x05 仓库/0x01 角色列表 48+96n 帧同构——佐证「帧长差异非跨代漂移」的判定。
- **S13**（`emulador-muemu-s13`）：0xEE T_MU2003_EVENT 四分支、0x84/0x89 WZ_CS_ReqNpcBuy/Update 20B 应答 sub 同码 0x00（`GD_RespNpcBuy` 直发），旁证 P0-2 的 sub 0x40 为重写版笔误。
- **S16/OpenMU**：无独立 DS（职责在 Game/Login），不提供帧级旁证；0x72 的 0x73 通知帧在 OpenMU 无对应物（其离线通知走 GameServer 内部），维持「原版专属内存态」结论。

## 八、复跑指令

```bash
# 1) 逐项回帧常量/长度抽取（本报告数据源）
python - <<'PY'
# .ida-mcp/_disp_1400296e0.c 的 case 体 + ds_all_functions.c FUN_ 切片
# 正则: = (1[0-9]{6}); | sub_1400772F0(...,X) | n\d+ = \d+ / n\d+ += \d+
# 注意: 该正则只命中 head 0x10~0x19; 其余 head 须直读 [6..9] 赋值
PY
# 2) P0-1 收口 A/B（修复后跑）
# tools/ab_new.py CASES 追加: ('0x17/00 HelperData', 0x17,0x00, i64(ci)) 等 0x17/0x24/0xE5/0x02 用例
```

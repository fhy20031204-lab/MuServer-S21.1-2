# DS-H2 修复记录（F 轮帧语义续审 P0/P1 收口 · L2 lane）

- 日期：2026-10-24
- 依据：`DS-F2-帧语义续审.md` §六 P0/P1 清单 + `DS-F2-结果.json`；原版真值 `reverse-artifacts/analysis_outputs/ds_all_functions.c`（按地址切片）+ `.ida-mcp/_disp_1400296e0.c`（主分发器 case 体）
- 纪律：只动 11 个目标处理类；不改注册表；不跑构建（主控统一构建）。
- **文件位置勘误**：任务书所列 `CGremoryCaseListHandler.cs / CFavoriteWarpListHandler.cs / CEvolutionMonsterLoadHandler.cs / CRestoreInvenQueryHandler.cs` 四者实为 **`src/Handlers/CLoginChainHandlers.cs` 内的类**（CLoginChainHandlers.cs:362/438/536/604），本轮只在该文件内这四个类的作用域内核对/修注，未触碰该文件其它类。
- **轮次状态说明**：进轮时发现 11 项中 9 项已带 `★2026-10-24（F 轮 Px-x）` 修注（同日先前 H2 过场已改码但未落记录）。本轮对这 9 项**逐函数体字节级复核**（全部对上，见下），补齐未修的 **第 11 项（0x72，行为级）** 与第 8/10 项的取证注释。

## 逐项结论（原版布局 → 修前 → 修后）

### 1. CGremoryCaseList 0xE5/02（F 轮 P0-1）✅ 复核通过
- 原版：`sub_1400475F0`（ds_all_functions.c:44450）。帧 `20+56n`；`[12..15]=req[12..15]` 回显（uStack_bc）、**result@[16]（u16 低字节，EXEC 失败=1）**、**行数@[17]**（`local_b8._1_1_ + 1` 每行累加）、行 56B@[20+56k]（行内 +0/+1/+2=StorageType/RewardSource/ItemGUID，+3..18=info[0..15]、+12..27=info[9..24] 双拷贝，+28=ItemPeriodicTime、+32=AuthCode、+36=栈垃圾、+40/+48=ReceiveDate/ExpireDate i64）；回帧常量 `uStack_c2=2` → sub=0x02。
- 修前：result/count 写 resp[6]/resp[7]（落帧头区被 `SendFrameAsDevsAsync` 重写吞掉）、行@10+56i（整体 −10）。
- 修后：`CLoginChainHandlers.cs:498-504`（resp[16]=result、resp[17]=行数、行@20+56i、`SendFrameAsDevsAsync(resp,0xE5,0x02)`）；行内字段 CLoginChainHandlers.cs:464-477 与原版一致（+36 置 0）。

### 2. CFavoriteWarpList 0xF0/00（P0-1）✅ 复核通过
- 原版：`FUN_140046380`（ds_all_functions.c:43691）。SELECT 失败**不回包**；行 4B@[20+4k]：`[0..1]=WarpSlot&0xFF`（uVar5&0xff）、`[2..3]=WarpIndex`（uVar4，先取）；**行数 i32@[16..19]**（iVar11）；[12..15]=req[24..27]（uVar1=req+0x18）；[10..11] 未写；常量 0x00F00000 → sub 0。
- 修前：count 写 resp.AsSpan(6,4) 被吞、行@10+4i。
- 修后：`CLoginChainHandlers.cs:584-591`（count i32@[16..19]、行@20+4i、slot&0xFF、SELECT 失败 return 不回包）。

### 3. CEvolutionMonsterLoad 0xF1/00（P0-1）✅ 复核通过
- 原版：`FUN_140045A00`（ds_all_functions.c:43317）。帧 96B（local_a7=0x60）；5 组 12B@[16..75]（local_98/uStack_90/local_88/uStack_80/local_78/uStack_70/local_68/local_64 拼装，默认 MI=-1、ML/KC=0，列序 MonsterIndex1→KillCount5）、**AccumDmg i64@[80..87]**（local_58）、**result@[88]**（local_50：EXEC 失败=1、SQL_NO_DATA=2、有行=0）；[76..79]/[89..91] 栈垃圾、[92..95] 金标恒 FF（上轮定案保留）。
- 修前：组@6+12m（m=0 组落帧头区被吞）、AccumDmg@70、result@78（整体 −10）。
- 修后：`CLoginChainHandlers.cs:631-665`（组@16+12m 默认 −1、列@16+4i、AccumDmg@80..87、result@88、sub 0）。

### 4. CCastleNpc 0x84/0x89 回帧 sub（P0-2）✅ 复核通过
- 原版：_disp case 0x84（L4307：`*(_DWORD*)&_8_[6]=8650752=0x00840000`）、case 0x89（L4448：8978432=0x00890000）→ **[6]=0x00**；20B 恒发，[12..15]=result、[16..17]=req[10..11]。
- 修前：`SendFrameAsDevsAsync(resp,_head,0x40)`，docstring 误算 0x840040/0x890040。
- 修后：`CCastleNpcHandler.cs:87`（resp[6]=0x00）、`:91`（sub=0x00）、`:15-18` docstring 订正（引 _disp 双证 + S13 GD_RespNpcBuy 旁证）。

### 5. CSiegeGuildUnionInfo 0x86（P0-3）✅ 复核通过
- 原版：`FUN_140026430`（ds_all_functions.c:26275）。成功帧：`local_5dc=1`→**[12..15]=1**、`local_5d8=uVar2`→[16..17]=req[10..11]、`local_5d4=iVar3`→**[20..23]=行数 i32**、行 12B@24+12i（memcpy 0xc×n）；失败帧 24B 仅 [12..15]=0+[16..17] 回显；常量 0x00860000。
- 修前：`payload.CopyTo(frame,20)` 行区 +4 位移、成功旗标恒 0。
- 修后：`CFinalGapHandlers.cs:204-219`（旗标 [12..15]=1、[16..17] 回显、行数 [20..23]、行@24+12i、失败支 24B）。

### 6. CPetItem 0x09 宠物读（P0-4）✅ 复核通过
- 原版：`FUN_140023490`（ds_all_functions.c:24267）。**帧长 40+16n**（iVar17=0x28 步 0x10）；count=req[33]（+0x21）；行基址 req[40] 步 8（kind=req[40+8i]、serial=req[44+8i]）；行 16B：[0]=kind、[1..3] 栈垃圾→0、[4..7]=serial i32、[8]=level（无行 INSERT(1,0) 后=1、缺列 0xFF）、[9..11] 栈垃圾→0、[12..15]=exp（缺列 −1）；头回显 [10..11]/[12..19]/[20..22]/[24..31]=req、**[32]=req[32]**、**[33]=实写行数**（cVar12）；常量 0x00090000。
- 修前：帧 4+8n、行 8B=[lvl i16][exp i32]、serial 基址 req[4]。
- 修后：`CPetItemHandler.cs:48-95`（count=req[33]、req[40]/步8、40+16n、行 16B 按原版次序、[10..32] 回显、[33]=行数、无行 INSERT (ItemSerial,1,0)）。

### 7. CRestoreInvenQuery 0x6F/00 状态字节（P1-2）✅ 复核通过
- 原版：`FUN_140064680`（ds_all_functions.c:66814）。264B（local_147=0x108）；**状态字节 local_138@[16]：有行=0 / 无行=4**（原版 1B 写点，主侧按 dword [16..19] 写、GS 恒读 [16]）；有行→240B blob@24..263（FUN_14008048e 0xf0）；无行→FF 模板 [40..64]/[88..112]/[136..160]/[184..208]/[232..256]（48k 步进双段并集）、其余显式 0；[12..15]=req[12..15]；常量 0x006F0000。
- 修前：状态写 resp.AsSpan(6,4) 落帧头区被吞 → GS 恒读 0=有行。
- 修后：`CLoginChainHandlers.cs:411/416`（dword@[16..19] 0/4）、FF 块绝对偏移（同文件 found/else 支）、`:425` sub 0。

### 8. CMuunSystem 0x27/01 回显区（P1-5）✅ 复核通过 + 取证补注（**任务前提与函数体不符，以函数体为准**）
- 原版：`FUN_14005ba10`（ds_all_functions.c:59867）。回显 [10..11]=req、[12..19]=req（CONCAT17）、[20..22]=req（uStack_64）、[24..31]=req（uVar4）；[32]=实写行数（cVar6）；**尾段 [33..36]=local_4f、[37..38]=local_4b、[39]=local_49 —— 三个局部变量在函数体内只有声明、零赋值点（本轮 grep 全函数体证实），即纯栈残留，并非 req 回显**；[23]=uStack_59 栈垃圾（本侧并入 [10..31] 回显）；常量 0x00270001。帧 40+12n、行 [kind][+4 serial][+8 time] 已对。
- 结论：任务书「填 req 回显 + [33..36]/[37..38]」中 [33..38] 的"具体来源"**不存在**（未赋值栈变量）→ 维持 0（合规漂移），不猜。
- 修后：`CMuunSystemHandler.cs:93-99`（BuildFrame docstring 补零赋值点证据）、`:105-119`（[10..31] 回显 + [32]=行数 + [33..39]=0，实现不变）。

### 9. CMuHelperPlus 0x17/31（P1-6）✅ 复核通过
- 原版：`FUN_1400597E0`（ds_all_functions.c:58276）。48B 恒回（SQL 失败/无行也走到唯一 send）；[12..15]=req[32..35]（local_54）；**无行标志@[16]**（local_50：0/1）；六列@[20..43]=MainIndex/HuntingZone/HuntingElement/DieCount/SetUpPartyMatching/NoPartyMatching（local_4c..local_38，缺列 −1）；**[44..47]=local_34：先置 −1，命中键=req[21..] 的内存会话（DAT_1400B2710）且 10s 内才改写为会话值 entry[0x40]**——本侧无该会话表 → 恒 −1；常量 0x00170031。
- 修前：标志误写@[20]、只 4 列@20..35、无回显、[44..47] 恒 0。
- 修后：`CMuHelperPlusHandler.cs:45-48`（回显 + [44..47]=−1）、`:74-76`（标志@[16]、六列@20..43）。

### 10. COfflineDataMap 0x71 命中判据（P1-4 随修）✅ 复核通过 + 证据注释升级（行为维持低字比较，原因如下）
- 原版：_disp case 0x71（L3694-3704）：key=**req[23..]**（`sub_14001B2C0(v5,_80,v3+23)`，小写化查找、值 40B）；命中判据 `*(_DWORD*)&_80[32] == __PAIR32__(WORD2(conn[7]), *(WORD*)(v3+10))` 即 **value[32..35] 4B dword == (发送方 ServerCode<<16 | req[10..11])**；命中整条删除，miss/不匹配无任何输出。
- 现状：key=req[23..] 已对；判据读 value[32..35] 后**只比低字** userIndex。全 dword 比较需要发送方 ServerCode——0x71 注册行 `new COfflineDataMapHandler(_log,_options)`（DataServerHost.cs:668）未注入槽表且本轮禁改注册，L1 写侧（CLoginChainHandlers.cs:1002-1013）在 [34..35] 暂存 0 → 高字暂不可比。**此为结构受限的最大对齐，非终态**：ServerCode 注入面接线后应升级为 `value[32..35] == (senderCode<<16|userIndex)` 全 dword。
- 修后：`CHuntingEtcHandlers.cs:328-341`（docstring 引 _disp L3694-3704 证据 + 40B 布局 userIndex@[32..33]/ServerCode@[34..35] + 升级条件）、`:365-371`（判据读 40B 记录 [32..35] 低字，`value.Length>=36` 守卫与 40B 布局一致）。

### 11. COfflineDataQuery 0x72（P1-3）🛠 本轮实际修码（四处不等全收口）
- 原版：_disp case 0x72（L3705-3766）。
  - **帧甲**（120B，回请求方）：常量 **7471104=0x00720000 → 回帧 sub=0x00**；[10..22]=req[10..22]（[23] 原版未写）、[24..42]=req[24..42]、**[43]=命中旗标 0/1**、[44..54]=req[43..53]、[55..114]=req[54..113]（hit 与 miss 同为请求回显，不掺 map 值）。
  - **帧乙**（120B，0x73 通知帧，常量 7536640=0x00730020 → [6]=0x20/[8]=0x73）：[10..11]=值[32..33]、[12..22]=值[11..21]、[24..31]=值[24..31]、[32..42]=值[0..10]、[43..53]=req[32..42]、[54..113]=req[54..113]；**按 ServerCode==值[34..35] 定向单台 GS**（原版遍历 20 槽 `WORD2(conn[7])==_80[34..35]`，找不到**不发**）。
  - map 值 40B（sub_14001B2C0 拷出 0x28B；与 0x70 写侧 OfflineMapInsert 布局一致）。
- 修前（CDeepDiveHandlers.cs 旧 249-310）：帧甲发 0x72/**0x20** 且走 `SendFrameAsync` 载荷语义（120B 建帧再 +10 头 ⇒ 整体位移）；帧甲回显 [10..52]/[44..51]=req[54..61]/[52..55]=req[62..65] 等偏移错、hit 时误掺 map 值 44B@55..98；帧乙**广播**且偏移错（value[11..34]@12..35、req[32..39]@42..49、req[54..113]@55..114）；值判据 `>=48/36` 非 40B 布局。
- 修后：`CDeepDiveHandlers.cs:249-322`
  - ctor 追加可选参 `CNotifyServerRelayHandler.SendToServerCodeDelegate? sendToServerCode = null`（:262-264，前三参不变；DataServerHost.cs:681 注册行已传 `SendToServerCodeAsync`，委托内部即 `SendFrameAsDevsAsync` 绝对语义，找不到槽位返回 false 不发=与原版一致）；
  - 帧甲 `SendFrameAsDevsAsync(frameA, 0x72, 0x00)`（:289）+ 逐段绝对偏移回显（:284-288）；
  - 帧乙按 **40B 记录 [34..35]** 取目标 ServerCode 定向发送（:295-306），委托为 null 时退回广播并记日志（:307-311）；
  - 命中守卫改按 40B 布局 `value.Length>=36`（:281-282）。

## 疑留（不阻塞，移交后续轮）

1. **0x71 高字（ServerCode）比较未启用**：需 GameServerSlotTable 注入面（0x71/0x70 两处 ctor 或静态查询面），涉及注册行，本轮禁改（见第 10 项）。
2. **0x70 写侧 [34..35] 暂存 0**（CLoginChainHandlers.cs OfflineMapInsert，L1 定案的同款残留）：与 1 同根，注入面接线时一并升级。
3. **0x27/01 serial==0 跳过为主侧自加**（原版逐项 SELECT/INSERT 不跳 0，F2 JSON 已备注）：非本轮 11 项清单内，未动。
4. F2 JSON 0x72 条目内 "[54..117]=req 回显"、"[51..54]=req[61..64]" 系审计笔误：case 体实为 [54..113]=req[54..113]、[51..54]=req[50..53]（v266=v3+43, v266+7=req+50），本轮按函数体实现（连续回显 [44..114]=req[43..113] 自动覆盖）。

## 复核清单（11/11）

| # | 项 | 状态 | 修后位置 |
|---|---|---|---|
| 1 | 0xE5/02 −10 位移 | 复核通过 | CLoginChainHandlers.cs:498-504 |
| 2 | 0xF0/00 行数被吞 | 复核通过 | CLoginChainHandlers.cs:584-591 |
| 3 | 0xF1/00 m=0 组落帧头 | 复核通过 | CLoginChainHandlers.cs:631-665 |
| 4 | 0x84/0x89 sub 0x40→0x00 | 复核通过 | CCastleNpcHandler.cs:87,91 |
| 5 | 0x86 旗标+行区位移 | 复核通过 | CFinalGapHandlers.cs:204-219 |
| 6 | 0x09 宠物读 40+16n | 复核通过 | CPetItemHandler.cs:48-95 |
| 7 | 0x6F/00 状态@[16..19] | 复核通过 | CLoginChainHandlers.cs:411-425 |
| 8 | 0x27/01 回显区 | 复核通过（[33..39] 证伪为栈残留，维持 0） | CMuunSystemHandler.cs:93-119 |
| 9 | 0x17/31 六列帧面 | 复核通过 | CMuHelperPlusHandler.cs:45-76 |
| 10 | 0x71 4B dword 判据 | 注释证据升级；行为受注册面限制维持低字（疑留 1） | CHuntingEtcHandlers.cs:328-341,365-371 |
| 11 | 0x72 四处不等 | **本轮修码**（sub/定向/偏移/ctor/40B） | CDeepDiveHandlers.cs:249-322 |

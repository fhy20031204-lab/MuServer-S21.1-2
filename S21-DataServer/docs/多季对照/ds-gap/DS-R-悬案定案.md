# DS-R · 悬案定案（2026-10-24）

> lane R（只读对照）。真值语料：`reverse-artifacts/analysis_outputs/`（ds_all_functions.c / ds_decomp.json / ds_headmap_full.json / ds_dispatcher_profile.tsv / ds_execute78_sql.tsv）+ `ida_pseudo/ds_pseudo/shard_000..012.json`（6472 条 IDA 伪码，实际可用）。
> 底稿（证据提取物，供复核）：`_R_dispatch_1400296e0.c`（分发器全文 216743 字符）、`_R_g4five.c`（五个 0xF8 sub 全文）。
> 判定口径：只按职责与结构；码值/寄存器/跨代帧长不算差异；帧长/字段偏移/方向算差异。

---

## 案一 · 0xF1/0xF2 DeathExpRecovery 的 head 归属（对账 §4.3 P1-2）

### 证据链

1. **调用方唯一**：对 6472 条 shard 伪码做大小写不敏感全文检索，引用 `sub_1400268A0`/`sub_140026B70` 的函数**只有一个**——分发器 `sub_1400296E0`（`ida_pseudo/ds_pseudo/shard_000.json` key `0x1400296e0`；Ghidra 侧 ds_all_functions.c 只有定义无调用，故此前"case 体 decompile_failed"的卡点用 shard 语料即解）。底稿 `_R_dispatch_1400296e0.c`。
2. **分发器选择子**：主循环 `switch ( *(_BYTE *)(v3 + 8) )`（底稿 :592）= head；sub = `*(_BYTE *)(v3 + 6)`。与 ds_headmap_full.json 全部 296 条的 `suboff: 6` 一致。
3. **case 归属**：两处调用都在 `case 0xF2:`（底稿 :5384）体内：
   - `pkt[6] == 5` → `sub_1400268A0`（:5446）
   - `pkt[6] == 6` → `sub_140026B70`（:5450）
   - 同 case 的 sub 1/2 是 MonsterSoulConverter（与对账 P0-1"0xF2 周任务推送"自洽，旁证 case 号无误）。
   - `case 0xF1:`（:5352）只有 sub 0（→sub_140045A00）和 sub 1（EXEC WZ_EvolutionMonsterInfoSave），**与 DeathExpRecovery 无关**。
4. **函数体核对**：`sub_1400268A0` = ds_all_functions.c:26484（SELECT DeathExpRecovery WHERE CharacterIndex=%I64d，CharacterIndex 取自 req+48；回帧 208B：[0]=0x38、[1..4]=208、[5]=0xF9、[6]=0x05、[8]=0xF2、flag@32）；`sub_140026B70` = ds_all_functions.c:26632（UPDATE/INSERT，Account@+12 / Name@+32 / CharIndex@+48 / UseCnt@+56 / LastTime@+64，无回帧）。
5. **headmap/profile 空白证实**：ds_headmap_full.json（296 条）与 ds_dispatcher_profile.tsv 均无 0xF1/0xF2 行——P1-2 的前提成立，但案由是"case 体拿不到"，shard 语料已补齐。
6. **主侧现状**：
   - `DataServerHost.cs:559` → `CMonsterSoulConverterHandler`（Head=0xF2, SubHead=null）；`CMonsterSoulConverterHandler.cs:48-49,71-74` sub switch：0x05→`DeathExpRead`、0x06→`DeathExpWrite`，读回帧 208B 与原版逐字节同构。
   - `DataServerHost.cs:340-341` → `new CDeathPenaltyEXPRecoveryHandler(0xF2)/(0xF9)`，而该类 `Head => 0xF1`（`CDeathPenaltyEXPRecoveryHandler.cs:14`）——即注册键 (0xF1,0xF2)/(0xF1,0xF9)。

### 结论

- **head 归属 = 0xF2**：读 sub **0x05**、写 sub **0x06**。主侧类头注释"head 0xF1"错误。
- **主侧注册键：真实流量面正确**——(0xF2, 通配) 已承接 05/06，GS 发来的 DeathExpRecovery 流量收得到、处理对；**不存在 P1-2 担心的"收不到流量"**。
- **DataServerHost.cs:340-341 两个键是死键**：原版 (0xF1,0xF2)/(0xF1,0xF9) 无任何 case 分支，永不命中。属冗余注册（不吞流量：0xF1 精确键 00/01 由 CEvolutionMonsterLoad/SaveHandler 另行承接），但注释错 head 会持续误导对账。

### 对既有文档的订正建议

- 对账 §4.3 **P1-2 关闭**；§5"0xF1/0xF2 head 归属待 IDA case 体或抓包"同步关闭（不需抓包）。
- 建议清理：删除 `DataServerHost.cs:340-341` 两行（或改为 (0xF2,0x05)/(0xF2,0x06) 精确键）；订正 `CDeathPenaltyEXPRecoveryHandler.cs:7-14` 注释与 `Head` 属性为 0xF2/05·06。
- **附带观察（低优先）**：`DeathExpRead` 的 catch 分支 `flag = 0`（CMonsterSoulConverterHandler.cs），原版 SELECT 失败与无行**均** flag=1（ds_all_functions.c:26535 附近 `local_c8 = 1`）。仅 DB 异常路径表现不同（GS 会当"有记录但全空"而非"无记录"），登记为观察项，不算结构缺口。

---

## 案二 · G4 未取证 5 sub（对账 §8.5 + impl §六.3）

五个"变长"全部用 shard IDA 伪码钉死（底稿 `_R_g4five.c`）。**0x38/0x41/0x43 根本不是变长**——G4 引的 Ghidra 变量名（local_a7/uVar3/local_57）在发送前都被赋了**常量**（如 `local_a7 = 0x70`，ds_all_functions.c FUN_140009bb0 体），是反编译器变量名误导。

### 0xF8/38 → 广播 0xF8/3A（sub_140009BB0）

- 帧长**定值 112B**：[0]=56、[1..4]=112、[5]=0xF9、[6]=0x3A、[8]=0xF8（`n16252986 = 16252986 = 0x00F8003A`）、[10]=count=req[10]；记录 20B × count @[12+20i]：8B 名@+0、1B@+8、i32@+12、u16@+16、u16@+18（全部自请求 20i+16..34 透传）；SQL=`WZ_ArcaBattleWinGuildInsert '%s',%d,%d,%d,100`（名@20i+16、dword@+28、word@+32、word@+34）。
- 主侧 `CArcaWinGuildInsertHandler`（`CArcaBattleF8Handlers.cs:384-437`，E 轮 P1-10 后现源）：`new byte[112]`、同偏移、同参数 → **一致**。

### 0xF8/41 → 广播 0xF8/42（sub_14000A880 + helper sub_14000A9E0）

- 帧长**定值 71B**：[10]=名次数量（≤6 封顶），记录 10B @[11+10k]：**[0]=MemberUnderSelect 计数字节（atoi）、[1..8]=G_Name 8B**（helper 里 `*(_BYTE*)(10k+a2)=atoi(...)`、`strncpy_s(v14+1,9,...,8)`）；`WZ_ArcaBattleGuildNamesSelect` 取 ≤6 名，任一名 MemberUnderSelect 无行 → 整体不广播。
- 主侧 `CArcaJoinMemberUnderHandler`（:561-625）：71B、frame[10]=counts.Count、off=11+10i、`frame[off]=count`+名 8B@off+1、`names.Count < 6`、no-row return → **一致**（含"计数在前、名字在后"的记录序）。

### 0xF8/43 → 广播 0xF8/44（sub_14000AC90 + helper sub_14000ADB0）

- 帧长**定值 65B**：[10]=保留数（≤6），记录 9B @[11+9k]：8B 名 + 1 零字节（strncpy_s 的第 9 字节 NUL）；流程 = GuildNamesSelect ≤6 名 → 逐名 `WZ_ArcaBattleMinGuildSelect '%s',%d`（参数=req[10]），atoi<0 才保留 → 逐个 `WZ_ArcaBattleMinGuildDelete '%s'`；任一无行 → 不广播。
- 主侧 `CArcaMinGuildCancelHandler`（:643-725）：65B、名 8B@11+9i（第 9 字节保持 0）、同 SQL 链同门控 → **一致**。

### 0xF8/E5 → 回包 0xF8/E5（sub_14000C440 + helper sub_14000C5B0）

- 帧长公式 **11 + 28×N**，N = `EXEC WZ_ArcaBattleAllJoinUserSelect` 返回行数（byte，本地行数组 200 行封顶）：[0]=56、[1..4]=n11、[5]=0xF9、[6]=0xE5、[8]=0xF8、[10]=N；记录 28B = 过程返回行 [0..27] **原样透传**（两条 OWORD 拷贝重叠净效果 = row[0..11] + row[12..27]）。
- 主侧 `CArcaAllJoinUserHandler`（:1316-1360）：payload=1+28N（[0]=N）+ SendFrameAsync 10B 头 = **11+28N**；`records.Count < 200`；列名读 G_Name(8)@0 / Number(i32)@12 / CharName(10)@16 → **一致**。
- 残留（非结构）：记录字节 **[8..11]** 原版是过程返回行原样字节、主侧恒 0——若该 proc 在 name 后还有 4 字节非零列则内容有别（长度/偏移不受影响）；需 proc DDL 或真机帧才能定，大概率是 NUL padding。

### 0xF8/FB → 回包 0xF8/FC（sub_14000C0F0 + helper sub_14000C200）

- 帧长公式 **12 + 16×N**，N = `EXEC WZ_ArcaBattleAllMarkCntSelect` 返回行数（int，本地行数组 250 封顶）：[10..11]=N(u16)，记录 16B（名 8B@0 + i32@12）。
- 主侧 `CArcaAllMarkCntHandler`（:1257-1300）：payload=2+16N（[0..1]=N u16）+ 10B 头 = **12+16N**，`records.Count < 250` → **一致**。

### 结论与订正

- **五条全部"一致"，无新缺口。** 对账 §8.5 / impl §六.3 的五条"未取证"可改判"一致（静态定式）"，G4 JSON 中五条的 `frame_len` 字段可按上式回填。
- 广播寻址同构（0x38/41/43）：原版遍历 `qword_142E71C00` 20 槽（步长 120）匹配 `*(WORD*)(槽+110)==req 世界值` 后 `sub_1400772F0`；主侧走 CSiegeBroadcastDelegate（G2/G4 轮已有 observed=True 先例）。
- 非必须的收尾：抓一次 0xF8/3A·0x42·0x44·0xE5·0xFC 真机帧可把上述两处"码值层残留"也归零。

---

## 案三 · 0x18/31 CCashShopTripleHandler（impl §六.3）

### 归属链（排除 0x140061E40 误记）

- 分发器 `case 0x18:`（底稿 :1903）→ `case 0x31:` → **sub_140016B80**（:1994-1996，`return 1` 后无公共发送）。
- ds_headmap_full.json：`('0x18','0x31', calls=['sub_140016B80'], sql=SELECT WCoinC,WCoinP,GoblinPoint …)`；ds_dispatcher_profile.tsv 行 `(0x18, 0x31, 0x140016B80, 828B, select_WCoinC)`。
- 0x140061E40 通用 helper 是 **0x32/0x33/0x34** 内联支的记法（profile 三行 targets=0x140061E40），与 0x31 无关。
- E 轮改写边界吻合：已重写的是 0x05/0x06/0x08/0x10/0x30/0x85，0x31 未动——与 impl §六.3 记载一致。

### 原版逐行（sub_140016B80 全文，shard_000.json key 0x140016b80）

1. 方向 = **写**；全文**无 `sub_1400772F0` 调用 → 不回帧**。
2. 账号：`n12 = a2[23] ? 23 : 12`，取 11 字节（QWORD + DWORD@+7 → [n12..n12+10)）。
3. `SELECT WCoinC,WCoinP,GoblinPoint FROM CashShopData WHERE AccountID='%s'`；**无行 / SQL 失败 → `INSERT INTO CashShopData (AccountID,WCoinC,WCoinP,GoblinPoint) VALUES ('%s',0,0,0)` 后直接返回**。
4. 有行：按列名 stricmp 读 WCoinC/WCoinP/GoblinPoint（缺列 → -1）。
5. 扣减：`req i32@36（C）/ @40（P）/ @44（Goblin）`；`req ≤ 余额 → 余额-req，否则该币种置 0`（**不是整体拒绝**）。
6. `UPDATE CashShopData SET WCoinC=%d,WCoinP=%d,GoblinPoint=%d WHERE AccountID='%s'`。

### 主侧逐行（CCashShopTripleHandler，`S21-DataServer/src/Handlers/CMiscGapHandlers.cs:27-112`，注册 `DataServerHost.cs:486`）

同维度比对：方向=写 ✓；名源 `req[23]!=0?23:12` ✓；SELECT 同表同列（参数化 ?）✓；无行 → INSERT (?,0,0,0) ✓；wantC/P/G = i32@36/40/44 ✓；clamp 公式逐字相同 ✓；UPDATE 同列序 ✓；结尾注释"原版不回包"且无任何 Send 调用 ✓。

### 结论

- **0x18/31 = sub_140016B80（写、不回帧）；主侧 CCashShopTripleHandler 逐行一致，无缺口、无需改写。** impl §六.3 悬案关闭。
- 边角（按口径不算差异）：主侧 `Family0F.ReadCString` 读至 NUL/包尾（无 11 字节上限），原版固定拷 11 字节后交 `'%s'`（无 NUL 时读栈垃圾）——仅畸形包有差异且主侧更安全。

---

## 总表

| 案 | 结论 | 新缺口 | 建议动作 |
|---|---|---|---|
| F1F2归属 | head **0xF2**，读 sub 05 / 写 sub 06；主侧 0xF2 面已覆盖（收得到）；DataServerHost.cs:340-341 两键为死键 | 无 | 删 340-341 死键或改键为 (0xF2,05)/(0xF2,06)；订正 CDeathPenaltyEXPRecoveryHandler 注释；关闭 P1-2 |
| G4五sub | 112 / 71 / 65 **定值**；11+28N（≤200）/ 12+16N（≤250）**公式**；主侧五 handler 全一致 | 无 | 对账 §8.5 五条改判一致；回填 G4 JSON frame_len |
| 0x18-31 | sub_140016B80（写/不回帧）；主侧逐行一致 | 无 | 关闭 impl §六.3 悬案 |

低优先观察项（不立案）：① DeathExpRead DB 异常分支 flag=0 vs 原版失败=1；② 0xF8/E5 记录[8..11] 过程行透传 vs 主侧恒 0；③ 0xF8/41·43 计数字节列序假设（atoi@+3138 vs 主侧列名/列序 0）。

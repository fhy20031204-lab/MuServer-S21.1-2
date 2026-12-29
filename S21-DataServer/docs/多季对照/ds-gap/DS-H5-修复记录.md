# DS-H5 修复记录（DS 写侧缺失与帧面缺口 9 项）

- 日期：2026-10-24
- 执行 lane：DS 修复轮 L5（H5）
- 范围：仅 `S21-DataServer\src\Handlers\` 下 7 文件（CWingCoreHandler / CBattleCoreHandler / CEventInventoryHandler / CMuRummyMngHandler / CBTierMiscHandlers / CDevilSquareFinalHandler / CSiege80Handlers2）；未跑构建（主控统一构建），未改其它源文件。
- 原版真值：`reverse-artifacts\analysis_outputs\ds_all_functions.c`（0x80 case 内联支用 `.ida-mcp\_disp_1400296e0.c`）。
- 过程说明：本轮先落数源码再逐项对照原版函数体复核；复核中揪出 2 处与原版不符的细节（项 5 卡查询门控、项 1 失败语义）并已二次修正，最终 9 项全部与原版函数体逐字对齐。修前状态见 git diff HEAD（7 文件 +778/-129）。

---

## 项 1（F1 P1-2）CWingCoreHandler.cs 0x75/06·08 写侧整支被吞

**原版证据**
- 0x06 多核 = FUN_140067d70（ds_all_functions.c L69542-69962）：
  - count=i32@`param_2+0x24`（请求[36..39]）、lastCharacterIndex=i64@`param_2+0x28`（[40..47]）、行首 `uVar8*0x40+0x30+param_2`（[48] 起 64B/行）；
  - 每行探针 `SELECT * FROM WingCoreItem WHERE coreSerial=?`（L69589）→ `(exec==0)||(fetch!=0)` 落 INSERT（L69612），否则 UPDATE；
  - **失败语义（L69948-69950）**：INSERT/UPDATE 的 `FUN_14007a730()` exec 结果不取、`uVar8=uVar8+1` 循环无条件继续——批次不因 SQL 失败中断；探针 exec 失败同样落 INSERT 支。
- 0x08 单核 = FUN_1400686e0（L69963-70210）：同构 upsert，单行字段平铺在请求：coreSerial=i64@0x28(40)、coreType@0x30(48)、coreSlot@0x34(52)、coreKey@0x38(56)、coreInterface@0x3C(60)、coreItemIndex@0x40(64)、coreItemLevel@0x44(68)、itemInfo(25B)@0x48(72)、lastCharacterIndex=i64@0x68(104)。

**修前**：`if (_sub != 0x05) return;`（原 :44-49）→ 06/08 注册成 no-op，WingCoreItem 保存永不落库（headmap 只登了首条 SELECT）。

**修后**（CWingCoreHandler.cs）
- :54-63 按 sub 分流 0x06→`SaveWingCoreMultiAsync`、0x08→`SaveWingCoreSingleAsync`，均无回帧（原版不调 FUN_1400772f0）。
- 多核 :139-170、单核 :174-196、upsert 核心 :204-262。探针失败→视同无行走 INSERT（L69612 语义）；INSERT/UPDATE 异常仅 WARN 计数，批次继续（L69949 语义）。
- 新 SQL 全文（列序=函数体参数绑定序，:229-244）：
```sql
-- 探针
SELECT * FROM WingCoreItem WHERE coreSerial=?
-- 无行 INSERT（9 参：serial,coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,lastCharacterIndex,coreItemLevel）
INSERT INTO WingCoreItem (coreSerial,coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,lastCharacterIndex,coreItemLevel) VALUES (?,?,?,?,?,?,?,?,?)
-- 有行 UPDATE（9 参：coreType,coreSlot,coreKey,coreInterface,coreItemIndex,itemInfo,lastCharacterIndex,coreItemLevel,serial）
UPDATE WingCoreItem SET coreType=?,coreSlot=?,coreKey=?,coreInterface=?,coreItemIndex=?,itemInfo=?,lastCharacterIndex=?,coreItemLevel=? WHERE coreSerial=?
```
  itemInfo 绑 varbinary(25)；i64 列绑 BigInt、i32 绑 Int（原版 `local_50` 8/4 字节宽度一一对应）。

**申报**：原版「break」仅出现在 SQL 文本绑定失败支（`FUN_14007a460==0`），托管 ODBC 无对应态，未复刻；行越界包长保护（`row+0x40>b.Length` break）为防溢申报，原版信任 count。

---

## 项 2（F1 P2-4）CBattleCoreHandler.cs 0xE7/00 Result 域错位 + 无回显

**原版证据**：FUN_14000d0d0（L9579-9693）。帧 24B（`local_57=0x18`、`local_52=0xe70000`）：`local_4c=*(u32*)(req+0xc)` 落帧[12..15]、`local_48@帧[16]`=Result(char，无 "Result" 列→-1)、`local_47@帧[17..18]`=RegisterState/RegisterMonth（**仅 Result!=0 才抓列**，缺列→0xFF；Result==0 时保持初始 0）、`local_45@帧[19]`=RegisterDay、`local_44=req[0x30]` 落帧[20]。EXEC 4 参（L9612-9613 printf 序）：account=str@16、name=str@27、ServerCode=i32@40、IsUBFServer=i32@44。

**修前**：Result 写 dword@[10..13]、[14] 写 1B、无 [12..15] 回显、无 [17..20]。

**修后**（CBattleCoreHandler.cs :60-111）：回帧 24B，`[12..15]=req[12..15]` BlockCopy 回显（:64）、`[16]=Result byte`、`[17..19]=RegisterState/Month/Day`（仅 Result!=0 抓列，缺列→0xFF，:90-92）、`[20]=req[48]`（:65）；:52-56 帧头常量按原版定形。
- 新 SQL 全文（:78）：
```sql
EXEC BattleCoreGetUserInfo ?, ?, ?, ?   -- (account@16, name@27, ServerCode=i32@40, IsUBFServer=i32@44)
```

**申报**：SP 恒返回单行（建库脚本），无行态原版列值缓冲为零页/残留，主侧定 Result=0、[17..19]=0（合规漂移）。

---

## 项 3（F1 P1-7）CBattleCoreHandler.cs 0xE7/01 SQL 参数错位 + 回帧缺三段

**原版证据**：FUN_14000d3a0（L9697-9766）。EXEC **7 参**（L9725-9728 printf 序逐位钉定）：`param_2+10`(account)、`+0x15`(21,name)、`+0x20`(32,name2/UBFName)、`*(u16*)(+0x30)`(48,ServerCode)、`*(u8*)(+0x32)`(50)、`*(u8*)(+0x33)`(51)、`*(u8*)(+0x34)`(52)。回帧 20B（`local_57=0x14`、`local_52=0xe70001`）：`local_4c=*(u32*)(req+0x2c)` 落[12..15]、`local_48@帧[16]`=Result、`local_46@帧[18..19]`=LeftSecond（**仅 Result==3 抓列**，缺列→0xFFFF；否则恒 0，L9747-9761）；帧[17] 原版未写（残留）。

**修前**：只传 2 参（account@16/name@27——取的是 0xE7/00 的同位偏移，整体错位）；回帧缺 [12..15] 回显与 [17..19]。

**修后**（CBattleCoreHandler.cs :113-163）：7 参按原版偏移重取（:119-125）并按序绑参；回帧 20B，`[12..15]=req[44..47]` 回显（:117）、`[16]=Result`、`[18..19]=LeftSecond u16`（仅 Result==3，缺列→0xFFFF，:145-149）、[17]=0。
- 新 SQL 全文（:133）：
```sql
EXEC BattleCoreJoinUser ?, ?, ?, ?, ?, ?, ?   -- (account@10, name@21, ubfName@32, ServerCode=u16@48, RegState=u8@50, RegMonth=u8@51, RegDay=u8@52)
```

---

## 项 4（F1 P1-8）CEventInventoryHandler.cs 0xE7/02 新旧名读反 + 无回帧 + 双槽无条件 UPDATE

**原版证据**：FUN_14000d580（L9770-9946）+ 辅助 FUN_14000e8e0（L10534-10632）/ FUN_14000eb70（L10636 起）。
- 六表迁移 SQL（L9802-9916，逐表 exec 失败码）：`INSERT INTO [BattleCore].[dbo].{T} SELECT * FROM {T} WHERE Name='%s'`——**源行键=Name@27（旧名，`param_2+0x1b`）**，改名值=全局缓冲 DAT_1401b63e0（由 FUN_14000eb70 从 BattleCoreInfo.Name 取，即请求 @16 新名）；失败码 EventInventory=6、MuunInventory=7、PentagramJewel=8（另有 fetch==100 源无行即败，L9843-9845）、OptionData=9、MasterSkillTree=12（'\f'）、EnhanceSkillTree=11（'\v'）；UPDATE 在 INSERT 后无条件执行、结果不判。
- 槽判定（FUN_14000e8e0）：`SELECT GameID1,GameID2 FROM [BattleCore].[dbo].AccountCharacter WHERE Id='%s'`；atoi(GameID1)==0 → `DAT_1401b63eb=1`，否则 atoi(GameID2)==0 → `=2`；SQL 失败/行缺失/双占 → 返回 2。
- AccountCharacter（L9919-9931）：`DAT_1401b63eb==1 → UPDATE … SET GameID1='%s' WHERE Id='%s'`；==2 → GameID2；都不是 → 结果码 10。
- 回帧恒发 20B（`local_47=0x14`、`local_42=0xe70002`）：[12..15]=req[12..15] 回显、[16]=结果码（local_38@帧偏移 0x48-0x38=16）。

**修前**：oldName@16/newName@27 读反；全文无 SendFrame；AccountCharacter 双槽无条件 UPDATE。

**修后**（CEventInventoryHandler.cs）
- :70-73：account=str@16、oldName=str@27（源行键）、ServerCode=u16@12（推断，见申报）。
- :64-85：回帧 20B 恒发，[12..15] 回显 + [16]=结果码。
- :99-118 槽探测（atoi 判定照抄，非数字=0）；:120-142 BattleCoreInfo 取新名（10 字节 strncpy 语义，缺列/空名→清零继续）；:145-187 六表迁移按 Tables{6,7,8,9,12,11} 序逐表 INSERT+UPDATE，PentagramJewel 补 fetch==100 判定，任一失败立即回帧；:190-203 AccountCharacter 按占用槽二选一 `UPDATE … SET GameID{slot}=? WHERE Id=?`。
- 新 SQL 全文（:99、:125、:151、:158、:177、:194）：
```sql
SELECT GameID1,GameID2 FROM [BattleCore].[dbo].AccountCharacter WHERE Id=?
SELECT Name FROM [BattleCore].[dbo].BattleCoreInfo WHERE AccountID=? AND UBFName=? AND ServerCode=?
INSERT INTO [BattleCore].[dbo].{EventInventory|MuunInventory|PentagramJewel|OptionData|MasterSkillTree|EnhanceSkillTree} SELECT * FROM {同表} WHERE Name=?          -- 参数=旧名
SELECT 1 FROM PentagramJewel WHERE Name=?                                                                                                                            -- 仅 PentagramJewel 的 fetch==100 判定
UPDATE [BattleCore].[dbo].{同上六表} SET Name=? WHERE Name=?                                                                                                          -- (新名, 旧名)
UPDATE [BattleCore].[dbo].AccountCharacter SET GameID{1|2}=? WHERE Id=?                                                                                              -- (新名, account)
```

**申报（遗留）**：① FUN_14000eb70 主体（SELECT * FROM Character WHERE AccountID AND Name → INSERT INTO [BattleCore].[dbo].Character 34 列整行拷贝）本轮未实装——原版在该段无行时回结果码 5，主侧现无法产生该码；ServerCode 实参在 FUN_14000d580 调用点被反编译器吞（L9798 无参渲染），按 0xE7/03 同位 u16@12 取值（已申报推断）。② AccountCharacter 探测只读首行（Id 为 PK，多行场景原版可落第 2 行空槽，主侧不覆盖）。

---

## 项 5（F1 P1-9）CMuRummyMngHandler.cs 0x12/00 卡行结构错 + TotalScore 位宽错

**原版证据**：FUN_14005b060（L59443-59711）。帧 152B（`local_e7=0x98`、`local_e2=0x120000`）：
- [10..11]=`local_de=*(u16*)(req+0x20)`（请求 GameType 回显，无条件）；
- [12..13]=`local_dc`=TotalScore **u16**（缺列→0xFFFF）；无行/失败路径 `local_da &= 0xff00`（L59707）→ [14..15]=0、[12..13] 栈残留；
- [14]=1 / [15]=GameType 列 byte（缺列→0xFF）——仅 MuRummyData 取到行时（else 支，L59566 `CONCAT11(GameType, 1)`，低字节 [14]=1 保留、高字节 [15]=GameType）；
- [16]=`local_d8`=SPUseCnt（无行→0 初始；缺列→0xFF）；
- [17..151]=卡区 27×5B **整段 0xFF 预填**（L59499-59518 local_d7..local_51 全 -1）；卡查询在 MuRummyData 取行成功的 else 支内（L59587），无行 ⇒ 整段跳过；
- 每卡 5B（L59636-59694 写点序）：+0=Color、+1=Number、+2=Slot、+3=Sequence 列值、+4=Status（各 1B，缺列→0xFF）；行下标=**Sequence 列值**（非取序，L59603-59616）；SELECT：`TotalScore,GameType,SPUseCnt FROM MuRummyData WHERE Name='%s'`（Name=str@21，L59523-59525）／`Color,Number,Slot,Status,Sequence FROM MuRummyCard WHERE Name='%s'`（L59587-59589）。

**修前**：TotalScore 写 i32@[12..15]、卡行 10B×13（5 列各 i16）@16..。

**修后**（CMuRummyMngHandler.cs）
- :54-66 帧 152B + [10..11] 回显 + 卡区 FF 预填；:75-105 MuRummyData 三列（dataRow 才写 [12..16]，无行 [14..15]=0 对应 L59707 掩码）；**:107-138 卡查询加 `if (dataRow)` 门控（2026-10-24 复核补钉：原版卡 SELECT 在 else 支内，无行 ⇒ 跳过、卡区保持 FF）**；:119-124 5B/卡按 Color/Number/Slot/Sequence/Status 落位，Sequence 越界跳过（防溢申报）。
- 新 SQL 全文（:75、:112）：
```sql
SELECT TotalScore,GameType,SPUseCnt FROM MuRummyData WHERE Name=?     -- Name=str@21
SELECT Color,Number,Slot,Status,Sequence FROM MuRummyCard WHERE Name=? -- 仅 MuRummyData 有行时执行
```

**申报**：无行时 [12..13] 原版为栈残留 → 主侧 0；Sequence 越界原版越界写（潜在溢出）→ 主侧跳过该行 WARN。

---

## 项 6（F1 P2-5）CBTierMiscHandlers.cs 0x12/30 槽步长 4B→5B + 首空槽 break

**原版证据**：分发器 case 0x30（_R_dispatch_1400296e0.c L1655-1679）。`for(i=0;i<0x1B;++i){ v89=v3+4i; if(*(u16*)(i+v89+36)!=0xFFFF || *(u8*)(…+38)!=0xFF || *(u8*)(…+40)!=0xFF || *(u8*)(…+39)!=0xFF){ INSERT } }`——有效地址 `36+5i`（**5B 步进**）；5 字节全 FF 的空槽**不落 INSERT、循环继续**（无 break）；INSERT 6 参：Name=str@21、Color@36+5i、Number@37+5i、Slot@38+5i、Status@40+5i、Sequence@39+5i。无回包。

**修前**：4B 步进且首空槽 break（槽位错读 + 遇空槽丢后面全部）。

**修后**（CBTierMiscHandlers.cs :141-178）：`o=36+5*i`（:157）；5 字节全 FF → `continue` 不中断（:158-162）；INSERT 列序/值序 (Name,Color,Number,Slot,Status,Sequence)=(str@21, o,o+1,o+2, o+4, o+3)（:164-170）；包长下限 36+5×27=171（:147）。
- 新 SQL 全文（:164）：
```sql
INSERT INTO MuRummyCard (Name,Color,Number,Slot,Status,Sequence) VALUES (?,?,?,?,?,?)   -- (str@21, 36+5i, 37+5i, 38+5i, 40+5i, 39+5i)
```

---

## 项 7（F1 P1-10）CDevilSquareFinalHandler.cs 0xFC/05 恒 12B → 变长 12+40n

**原版证据**：FUN_1400279f0（L27192-27805）+ FUN_140028540（L27809-28030）。
- 27794-27801：`len=count*0x28+0xC`、`[6..9]=0xfc0005`、`[10]=count`、`[11]=req[10]`；mode=req[10]（signed char），∈{2,3,4} 才调 FUN_140028540；返回 -1（exec 失败）→ `goto LAB_14002851b` **不发**（L27785）。
- EXEC（L27834-27835）：`WZ_DevilSquareFinal_GetFinalPartyList %d, %d, %d, %d` = (mode, i32@req[12..15], u8@req[16], u8@req[17])；fetch==100/-1 → 以已取行数返回 0 照发（L27847-27851）。
- 行 40B（0x28 步进）字段（L27856-28026）：+0x00 mUserName1（strncpy 11B 槽、≤10 字符；缺列→整槽清零）、+0x0B mUserName2（同）、+0x16 mServerCode1 u16（缺列 0xFFFF）、+0x18 mServerCode2 u16（缺列 0xFFFF）、+0x1A mRank u8（缺列 0xFF）、+0x1B=mode（param_4 原样）、+0x1C mPoint i32（缺列 -1）、+0x20 mEnterYear i32（缺列 -1）、+0x24 mEnterMonth u8（缺列 0xFF）、+0x25 mEnterDay u8（缺列 0xFF）、+0x26..27 预填 0。

**修前**：恒回 12B 且 [10] 恒 0（有行时 GS 收到截断帧）。

**修后**（CDevilSquareFinalHandler.cs :61-143）：mode∈{2,3,4} 才触 SQL（:81-82）；exec 失败 → 不发（:126-128）；fetch 异常 → 以已取行数照发（:96-101）；行 40B 按上述偏移落位（:104-115），行数封顶 80（原版缓冲，防溢申报，:116-120）；帧 `bodyLen=12+40n`、[10]=行数、[11]=req[10] 回显（:131-141）。SQL 面沿用现有 SP，未改。
- SQL 全文（:86）：
```sql
EXEC WZ_DevilSquareFinal_GetFinalPartyList ?,?,?,?   -- (mode, i32@12, u8@16, u8@17)
```

---

## 项 8（F1 P2-1）CSiege80Handlers2.cs 0x80/12 缺 [36..39]=DEL_MARKS

**原版证据**：辅助 FUN_1400191c0（L17901-17990）。SQL：`EXEC WZ_CS_ModifyGuildGiveUp %d, '%s', %d` = (MapSvrGroup, name=req[16..23], req[24])；取到行（fetch≠100/-1）后三段写点：`param_5+0x18`=行会名（帧[24..31]）、`param_5+0x20`=param_4 即 req[24]（帧[32..35]）、`param_5+0x24`=**DEL_MARKS**（帧[36..39]，缺列→uVar7 初始 0xFFFFFFFF=-1，L17947/17979）；`param_5+0x0C`=QueryResult（缺列→-1，L17962-17964）。名字黑名单门：L17923-17935 命中即 return 1。

**修前**：只写 [20..23] 与 [24..31]/[32..35] 中的前两段（2026-09-12 已补两段），缺第三段 [36..39]。

**修后**（CSiege80Handlers2.cs :439-485）：`_delMarks` 初始 -1（:441）；OnRow 抓 `DEL_MARKS` 列（缺列→-1，:464-465）；FillFromRow 在 `LastSqlOk && LastRowPresent` 时三段齐写 [24..31]/[32..35]/[36..39]（:467-479，与原版「取到行才写」一致）。
- SQL 全文（:449 ProcName）：
```sql
EXEC WZ_CS_ModifyGuildGiveUp ?, ?, ?   -- (MapSvrGroup=u16@10, name=req[16..23], req[24..27])
```

---

## 项 9（F1 P1-1）CSiege80Handlers2.cs 0x80/1C 全广播 → 按 MapSvrGroup 定向组播

**原版证据**：case 0x1C（_disp_1400296e0.c L4132-4177）。帧构造：`len=*(u32*)(req+16)`；≥2048 → overflow 日志、放弃；`[0]=0x38、[1..4]=len+20、[5]=0xF9、[6..9]=0x80001C、[10..11]=req[10..11]、[12..15]=req[12..15]、[16..19]=len、体 memcpy(req+20→帧+20, len)`。发送（L4163-4173）：遍历 20 槽，`HIWORD(槽记录+7)==req[10..11]` 才 `sub_1400772F0` 发——**只发同 MapSvrGroup 的 GS，无匹配一台都不发**。

**修前**：帧构造逐字对，但发送走 `BroadcastDevsFrameAsync` 全广播。

**修后**（CSiege80Handlers2.cs）
- :537 定义 `internal delegate Task<int> GroupMulticastDelegate(byte[] frame, byte head, byte sub, ushort group, CancellationToken ct);`
- :551-556 ctor 改为 `(ServerLog log, DataServerOptions options, CSiegeBroadcastDelegate broadcast, GroupMulticastDelegate broadcastToGroup)`——broadcast 形参保留不落字段（对齐 DataServerHost 注册行两委托实参，标「保留备用」）。
- :590-601 帧构造不变；发送改调 `_broadcastToGroup(frame, 0x80, 0x1C, group, ct)`，`group = req[10] | req[11]<<8`。
- 配套（主控预改，非本 lane 文件）：DataServerHost.cs :145 `BroadcastDevsFrameToGroupAsync` 按注册帧 **Extra** 字段过滤；:495 注册行传两委托。
- 类注释（:525-536）补申报：分组值按注册帧 Extra 字段承接（原版槽记录 +0x3C 落位不可静态辨识，主控已申报）；无匹配 ⇒ 不发（原版遍历完 20 槽即 return）。

---

## 汇总

| # | F1 ID | 文件 | 结论 |
|---|-------|------|------|
| 1 | P1-2 | CWingCoreHandler.cs | 0x75/06·08 完整 upsert 实装（探针→INSERT/UPDATE 全列）；失败语义二次修正为原版「不断批」 |
| 2 | P2-4 | CBattleCoreHandler.cs | 0xE7/00 回帧 24B 按原版重排（回显+[16]Result+[17..19]+[20]） |
| 3 | P1-7 | CBattleCoreHandler.cs | 0xE7/01 EXEC 7 参重钉 + 回帧 20B 三段补齐 |
| 4 | P1-8 | CEventInventoryHandler.cs | 新旧名摆正 + 20B 回帧恒发 + 槽二选一（Character 34 列拷贝为遗留） |
| 5 | P1-9 | CMuRummyMngHandler.cs | 152B/5B×27 卡区重写；复核补卡查询门控（dataRow） |
| 6 | P2-5 | CBTierMiscHandlers.cs | 0x12/30 改 5B 步进 + 空槽 continue |
| 7 | P1-10 | CDevilSquareFinalHandler.cs | 0xFC/05 变长 12+40n 行表（行 40B 字段逐列钉定） |
| 8 | P2-1 | CSiege80Handlers2.cs | 0x80/12 补 [36..39]=DEL_MARKS（缺列 -1） |
| 9 | P1-1 | CSiege80Handlers2.cs | 0x80/1C 改 GroupMulticastDelegate 定向组播（ctor 四参兼容主控注册行） |

**疑留（均已在文中申报）**：① 项 4 的 FUN_14000eb70 主体（Character 整行 34 列拷贝）未实装，结果码 5 不可达；ServerCode 实参静态不可辨，按 u16@12 推断。② 项 5 无行时 [12..13]、项 2 无行态 [17..19] 的原版栈残留 → 主侧 0。③ 项 7 行数封顶 80、项 5 Sequence 越界跳过——防溢偏离（原版越界写）。④ 项 9 分组值归属按注册帧 Extra 承接（主控申报项）。⑤ 未跑构建（按纪律由主控统一构建）。

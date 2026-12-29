# DS-G1 新文件补判（2026-10-24 lane）

## 一、范围与方法

- 范围：函数级台账（`_三季逐函数对比`，索引截止 2026-10-20）之后新增/几乎未覆盖的 6 个 DS 文件，共 945 行：
  1. `S21-DataServer/src/Handlers/CWingExchangeHandler.cs`（237 行）
  2. `S21-DataServer/src/Handlers/CQuestKillCountSaveHandler.cs`（144 行）
  3. `S21-DataServer/src/Handlers/CRestoreOfflineListHandler.cs`（195 行）
  4. `S21-DataServer/src/Handlers/LabyrinthRewardClaim.cs`（254 行）
  5. `S21-DataServer/src/Handlers/CharacterSaveLayout.cs`（52 行）
  6. `S21-DataServer/src/Handlers/HexCodec.cs`（63 行）
- 第一权威：`reverse-artifacts/analysis_outputs/ds_all_functions.c`（带行号伪码）、`ida_pseudo/ds_pseudo/shard_000.json`（键 `0x1400296e0` 主分发器，按伪码内部行号引用）、`ida_pseudo/GameServer_pseudo/shard_016.json`（键 `0x140405210`，仅作 0x04 回帧消费端）。
- 判定只看功能/结构：读写哪张表哪些列、参数偏移、校验与边界、分支方向、回帧布局与时机、错误方向。码值/寄存器/命名差异不判差；旧季自身 bug 不作判据；DDL≠实现。
- 旧季对手检索面：S12 `Sources S12/{DataServer,GameServer}`、S13 `emulador-muemu-s13/source-files/DataServer/DataServer`、S9.5 `IGCN-S9.5-完整版/zSources`、S16 `参考-S16-Legend`、`参考-OpenMU/src`、`参考-MuEmu-CS`。
  实测：**WingExchangeItem / RestoreOffline / T_LabyrinthLeagueReward / GiantMount* / LastGate* 六个关键词在 S12/S13/S9.5/S16/OpenMU 全部零命中**（S12/S13 DS 是 C++ muDevs 血统，无这些表）；QuestKillCount 在 S13 DS 有对手（详见表）；HexCodec 在旧季 DS 无等价件。
- 接线核查：`DataServerHost.cs:188/189`（0x90/20、0x90/21）、`:264`（0x0C/30）、`:448`（0xFE/01，且 `:177` 的 `CGenericStubHandler(0xFE)` 兜底键优先级低于精确键）、`CLabyrinthHandler.cs:118`（0x77/00 帧后调用 claim）、`CLabyrinthHandler.cs:68` + `CPersonalShopHandler.cs:357/361/458`（HexCodec）、`CCharacterSaveHandler.cs:48` / `CCharacterSelectHandler.cs:112`（CharacterSaveLayout）——6 个文件均已生效，无死接线。

## 二、逐文件逐函数表

### 2.1 CWingExchangeHandler.cs —— 原版 `FUN_140069050`（读，`ds_all_functions.c:70401-70508`）/ `FUN_140069300`（写，`:70512-70761`）；分派：`shard_000 0x1400296e0:4502-4518`

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...CWingExchangeHandler::HandleAsync@49` | 二级分派 | 一致 | `0x1400296e0:4502-4518`：`sub-1==31`→`sub_140069050`，`sub-1-31==1`→`sub_140069300`，其它静默 | 无 | 0x20/0x21 两支精确键已拆，其余 sub 落 head 级兜底 = 原版静默 | — |
| `...::HandleReadAsync@71` | 0x90/20 读 | 一致 | `:70469` SELECT * FROM WingExchangeItem WHERE CharacterIndex=?；`:70474` 参数 = `req+0x30`（i64，长度 8）；`:70495-70499` SQLGetData 列 3..7；`:70503` 恒发 56B | S12/S13/S16/OpenMU 零命中 | 无缺工。仅 `:73` 的 `req.Length<56` 守卫是原版没有的（原版无长度门，短包读越界） | P2 |
| `...::BuildReadFrame@112` | 56B 回帧 | 一致（有意漂移） | `:70434/70437` [0]=0x38、[1..4]=0x38；`:70435` [5]=0xF9；`:70436` [6..9]=0x900020；`:70441` [10..11]；`:70438/70439` [12..22]；`:70440` [24..31]；`:70442→70494` [32] 1→0；`:70495-70499` 五字段 [36]/[40]/[44]/[48]/[52] | — | [23]、[33..35] 原版未写（栈残留）⇒ 本实现 0；无行时五字段原版也是栈残留 ⇒ 本实现 0。**批次书写的「DB 五字段放 [32..51]」被推翻**：[32] 是结果字节，五字段在 [36..55] | P2 |
| `...::ParseSaveRequest@153` | 0x90/21 切片 | 一致 | Account `:70593/70594`（`req+0xc`，绑定长度 10）· Name `:70611/70612`（`req+0x17`，10）· 五个 int `:70646/70664/70682/70700/70718`（0x24/0x28/0x2c/0x30/0x34 = 36/40/44/48/52）· CharacterIndex i64 `:70560`（`req+0x38`=56，长度 8） | — | Account@12 / Name@23 确实按 10B 绑定，本实现 `ReadStr(req,12,10)`/`ReadStr(req,23,10)` 同边界 | — |
| `...::HandleSaveAsync@163` | 0x90/21 写 | 一致 | 判行 SELECT `:70555-70578`：prepare/execute 失败(`cVar4=='\0'`) **或** 取不到行(`iVar5!=0`) ⇒ INSERT；INSERT SQL `:70586-70588`（8 列）；UPDATE SQL `:70638-70640`（5 列 + WHERE CharacterIndex）；`:70753-70760` 执行后直接关游标 return，**全函数无 `FUN_1400772f0`** | — | 无回帧方向正确。`:165` 的 `req.Length<64` 守卫同上（P2） | P2 |
| `...::HasRowAsync@213` | 存在性探测 | 一致 | `:70577-70578`：SELECT 失败按「无行」⇒ 走 INSERT | — | 本实现 `catch ⇒ exists=false` ⇒ INSERT，同向 | — |
| `...::ColumnAsInt32@223` | 1 基列取 i32 | 一致 | `:70495-70499` 列号 3..7（1 基）、每次 4 字节 | — | 列号语义一致（依赖 `SELECT *` 的表序）；NULL⇒0 与原版「SQLGetData 失败时缓冲留原值」在 NULL 上是 UB vs 0 的取舍 | P2 |
| `...::Echo@231` | 请求回显 | 一致 | 等价于 `:70438-70441` 的四段逐字段拷贝 | — | 原版无「请求短于该段则跳过」的守卫 | P2 |

### 2.2 CQuestKillCountSaveHandler.cs —— 原版 `shard_000 0x1400296e0:847-906`（case 0xC 写支）

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...CQuestKillCountSaveHandler::HandleAsync@65` | 0x0C/30 写 | 一致 | `:848-855`：帧[6]==0 走 `sub_140062400`（读支，88B），`!=48` **直接 return 1**；`:858-862` SELECT Name FROM QuestKillCount WHERE CharacterIndex=%I64d；`:866-883` INSERT 13 列；`:889-904` UPDATE 11 列 + WHERE CharacterIndex；`:906` `goto LABEL_182`，`LABEL_182`(`:2823-2825`) 仅取游标句柄，**无发送** | S13 `Quest.cpp:70-82 GDQuestKillCountSaveRecv`（同职责 upsert，但按 `Name` 而非 CharacterIndex 建/查，`Quest.h:57`；`DataServerProtocol.cpp:95` 分派）；S12 DS 零命中；S9.5 `zSources/GameServer/QuestInfo.cpp:427`（GS 侧内存计数）；MuEmu-CS `MU.Network/OPCodes.cs:680`（0xFFA4） | **原版确实无回包**，本实现「写库→只记日志」方向正确；旧实现走读路径多回 88B 的说法已由伪码坐实为缺陷且已修 | — |
| `...::ParseRequest@49` | 13 实参切片 | 一致 | INSERT 实参顺序 `:871-883`：`(v3+23)`、36、40、60、44、64、48、68、52、72、56、76、i64@80；UPDATE 实参 `:893-904` 同序去掉 Name。列序 `Name,QuestIndex,MonsterClass1,KillCount1,…,CharacterIndex`（`:868-870`） | S13 `Quest.cpp:75` 同列序、同 MonsterClass/KillCount 交错 | 偏移 23/36/40..79/80 与交错映射逐项一致（QuestIndex@36、MC1@40/KC1@60、MC2@44/KC2@64、MC3@48/KC3@68、MC4@52/KC4@72、MC5@56/KC5@76、CI@80） | — |
| `...::Request@23` | 载体 record | 一致 | 同上（`:871-883` 13 项） | — | 纯数据载体，无原版对手；字段序与 SQL 列序一致 | — |
| （同文件 `:72` 守卫） | 短包门 | 有差 | 原版无长度门（`case 0xC` 直接 `*(QWORD*)(v3+80)`） | — | `req.Length<88` ⇒ 丢弃不写库；原版会拿越界字节写库。正常 GS 帧为 88B，真实路径无差 | P2 |
| （同文件 `:51` Name 宽度） | Name 取法 | 一致 | `:871` 以 `%s` 传 `v3+23`（到 NUL 为止） | S13 `Quest.cpp:75` 亦 `%s` | 本实现 `ReadStr(req,23,11)` 截到 11B 字段边界，是对未终止串的收紧，方向不变 | P2 |

### 2.3 CRestoreOfflineListHandler.cs —— 原版 `FUN_140063c50`（`ds_all_functions.c:66265-66634`）；分派 `0x1400296e0:6061-6064`

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...CRestoreOfflineListHandler::HandleAsync@82` 步① | 过期 DELETE | 一致 | `:66336-66337` `DELETE FROM RestoreOffline where GETDATE() > DATEADD(ss,%d,Data)`，`%d=((DAT_1400b2844 + DAT_1400b2840*0x18)*0x3c + _DAT_1400b2848)*0x3c`；返回值未检查 | S13 `CRestoreItemDBSet.cpp:70/119` 是**按账号的背包恢复**（`WZ_GetLoadRestoreInventory`/`T_RestoreItem_Inventory`），非同一职责；S12/S16/OpenMU 零命中 | 三键 = RestoreDay@`DAT_1400b2840`、RestoreHour@`DAT_1400b2844`、RestoreMinute@`_DAT_1400b2848`（`:21282-21285`，缺省 0）；`DataServerOptions.cs:61-62/80-82` 公式与缺省逐字一致；失败 ⇒ 降级继续（同向） | — |
| 步② | SELECT + 失败即 return | 一致 | `:66340-66345` `SELECT * FROM RestoreOffline WHERE ServerCode=%d`，参数 = `*(u32*)(param_2+0xc)`；`cVar4=='\0'` ⇒ 只关游标后 `return`（`:66632-66633`），**不回帧也不执行步⑤** | — | 本实现让异常冒泡到外层 catch ⇒ 帧与 UPDATE 都跳过，同向；`req.Length<16` 守卫是新增（P2） | P2 |
| 步③ | 逐行过滤 | 一致 | Status：`:66384-66397` 列名查找，找到且取值 `==0` ⇒ `goto LAB_1400642a7`（跳行）；列不存在 ⇒ 不跳；Account `:66405`、Name `:66425` 各 `strncpy_s(dst,0xb,src,10)`；Type `:66445`，列缺失 ⇒ `0xff`（`:66453`） | — | 见 `IncludeRowForStatus`/`ReadType` 两行 | — |
| 步③ 去重 | Account/Name 双集合 | 一致 | `:66459-66462` 第一个 set 插入（`local_58 != 0` ⇒ 新账号才继续）；`:66486-66568` 第二个 set 查找/插入，命中 ⇒ 不追加，未命中 ⇒ 插入后追加（`:66585 if (!bVar27)`） | — | 本实现 `accounts.Add` 失败即跳、`names.Add` 失败即跳，且 Name 只在账号唯一时入集合 ⇒ 与原版逐句一致 | — |
| 步④ | 帧 + 续帧 | 一致 | `:66376` 缓冲 `0x200000`；`:66586-66594` `len>0x1fffe8` ⇒ 先 `FUN_1400772f0` 再复位 `local_res18=0xc`、计数清 0；`:66611-66618` 收尾仅当计数≠0 才发；`:66596-66603` 行 = Account[11]+Name[11]+Type[1]，`local_res18 += 0x17`；只发 `qword_142E71C30[15*slot]` 单连接 | — | **无广播**方向正确。续帧边界：原版允许单帧最长 0x1FFFFF（越阈后立刻发），本实现上限 0x200000-12 内取整行数 ⇒ 巨表（>9 万行）时同一分界可能差 1 行；RestoreOffline 单 ServerCode 实际不可能到该量级 | P2 |
| 步⑤ | 收尾 UPDATE | 一致 | `:66622-66623` `UPDATE RestoreOffline SET Status=%d WHERE ServerCode=%d`，实参字面 `0` 与 `*(u32*)(param_2+0xc)`；无 Name/Account 条件、无行数判断 | — | 恒 0、仅按 ServerCode ⇒ 逐字一致（含「把本服全部行包括别的服务器的行不动、自己的行清零」语义） | — |
| `...::BuildFrame@62` | 帧布局纯函数 | 一致 | `:66587` [0]=0x38、`:66588` u32 长度@[1..4]、`:66589` [5]=0xF9、`:66590` `0xfe0001`@[6..9] ⇒ [6]=0x01 [8]=0xFE、`:66591` u16 行数@[10..11] | — | 逐字节一致 | — |
| `...::IncludeRowForStatus@59` | Status 门 | 一致 | `:66390-66392` | — | `null`（缺列）⇒ 保留；0 ⇒ 跳过；非 0 ⇒ 保留 | — |
| `...::ReadStatus@160` | Status 取值 | 一致 | `:66391` 取整数值后与 0 比较 | — | 列 NULL ⇒ 本实现按 0（跳行）；原版此时缓冲未定义 ⇒ UB，本实现取安全侧 | P2 |
| `...::ReadType@169` | Type 取值 | 一致 | `:66445`（存在）/`:66453`（缺列 ⇒ 0xff） | — | 缺列 ⇒ 0xFF 复刻正确 | — |
| `...::ReadColumnString@179` | Account/Name | 一致 | `:66405`、`:66425`（`strncpy_s(...,0xb,src,10)`） | — | 10 字符截断 + 补 NUL 正确 | — |
| `...::WriteFixed@189` | 定宽写入 | **有差** | 原版把 SQLGetData 返回的**原始字节**逐字节搬进帧（`:66597-66602` 的 4B/8B 拼接拷贝） | S13 `CRestoreItemDBSet.cpp:79` 用 `GetAsBinary` 原样搬字节 | 本实现用 `Encoding.ASCII.GetBytes`：非 ASCII（GBK 中文账号/角色名）逐字符变 `?`，且字符数≠字节数 ⇒ 中文名在离线恢复列表里被破坏，客户端按名匹配失败。**真缺口**（见 §三 P1-1） | **P1** |

### 2.4 LabyrinthRewardClaim.cs —— 原版 `FUN_1400557e0`（`ds_all_functions.c:55364-55476`）；调用点 `FUN_140053800:54219`

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...LabyrinthRewardClaim::ClaimAsync@67` | 状态机 | 一致 | 容量门 `:55399-55404`：`cVar1=='\x01' && fetch!=100 && 0x22 < count` ⇒ `local_48=2`；否则 else 支 `:55412-55414` SELECT * FROM T_LabyrinthLeagueReward WHERE Account/Name/RewardState=0；`cVar1=='\0'` ⇒ `local_48=1`（`:55470`）；成功 ⇒ 逐行发帧后 `:55463-55465` UPDATE RewardState=1，随后 `:55468 return`（不再发帧）；`:55474` 在 if/else 合流点统一发帧 ⇒ status=1 与 status=2 **各发一帧** | S13 `LabyrinthDBSet.cpp` 是「按任务 RewardCheckState + `EXEC WZ_Labyrinth_Reward_*`」的老体系，无联赛奖励表；S12/S16/OpenMU 零命中 | 三条分支方向逐句一致；「查询失败发 status=1 帧」此前存疑，现由 `:55474` 合流点坐实 | — |
| 同上（容量门边界） | `count>0x22` | 一致 | `:55404` 严格 `0x22 < iVar3` ⇒ **34 放行 / 35 拒**，非 `>=` | — | 本实现 `count > GremoryCaseCapacity(0x22)` 与原版同为严格大于 ⇒ 无差 | — |
| 同上（UPDATE 时机） | 标记已领 | 一致 | 仅在奖励 SELECT 成功的支路里、且**在全部 status=0 帧发完之后**（`:55456` 发帧 → `:55463` UPDATE）；SELECT 失败支路完全不执行 UPDATE | — | 时机与条件一致；零行时仍执行 UPDATE（影响 0 行）⇒ 与原版一致；UPDATE 失败原版返回值未检查，本实现异常被上层 `try`（`CLabyrinthHandler.cs:35`）吞掉 ⇒ 同向 | — |
| 同上（上游风险） | 赛季残留 | 一致（原版缺陷，按原版保留） | 全库 `T_LabyrinthLeagueReward` 仅 3 处：INSERT@`:55323`、SELECT@`:55413`、UPDATE@`:55464`；**无 DELETE、无赛季过滤**；赛季重置只 `DELETE T_LabyrinthLeague`@`:54788` | — | 「上季未领的 pending 活到下一季 ⇒ 同一玩家两条 pending、奖励发两次」在原版成立，本实现未擅自加过滤 ⇒ 判一致并登记为上游风险（非我方缺口，见 §三 P2-1） | P2 |
| `...::BuildClaimFrame@122` | 44B 帧布局 | 一致（有意漂移） | `:55390` [0]=0x38、`:55393` `local_57=0x2c` ⇒ u32 44@[1..4]、`:55391` [5]=0xF9、`:55392` `0x770010` ⇒ [6]=0x10 [8]=0x77、`:55398` `local_4c=param_4` ⇒ echo@[12..15]、`:55395` `local_48` ⇒ status@[16]、`:55426/55434` `local_44` ⇒ LeagueType@[20..23]、`:55443-55444` `local_40`+`uStack_38`+`local_30` ⇒ RewardDate 20B@[24..43]（`strncpy_s(dst,0x14,src,0x13)` = ≤19 字符 + NUL） | — | [10..11]、[17..19] 原版是未初始化栈残留 ⇒ 本实现清零；status=1/2 时 [20..43] 原版亦栈残留 ⇒ 本实现 -1/全 0。可复现性优先，登记不修 | P2 |
| `...::TryCountGremoryCaseAsync@153` | 容量查询 | 一致 | `:55399-55404`（`SELECT count(*) … StorageType=2`；失败/无行 ⇒ 落空到奖励查询，不是错误支） | — | 本实现失败/NULL ⇒ `null` ⇒ 继续查奖励，同向；只记 WARN 不改控制流 | — |
| `...::ReadPendingRewardsAsync@185` | pending 行 | 一致 | `:55412-55414` SELECT *（按列名搜 LeagueType `:55422-55432` / RewardDate `:55439-55450`）；LeagueType 缺列 ⇒ `0xffffffff`（`:55434`）；RewardDate 缺列 ⇒ 20B 清零（`:55452-55454`） | — | 列名查找、缺列方向逐项一致；原版 SQL 用 `%s` 拼接（引号注入面）⇒ 本实现参数化，属有意收紧不判差 | P2 |
| `...::FormatRewardDate@232` | 日期文本 | 一致 | `:55443-55444` 以 SQL_C_CHAR 取列后 `strncpy_s(…,0x14,src,0x13)`，即驱动渲染的 19 字符时间串 | — | 本实现 DateTime ⇒ 固定 `yyyy-MM-dd HH:mm:ss`（与 ODBC 默认串同形，且不受区域设置影响），已是字符串则原样透传 | P2 |
| `...::GremoryCaseCapacity@58` | 常量 | 一致 | `:55404` `0x22` | — | 34/35 边界见上 | — |

### 2.5 CharacterSaveLayout.cs —— 原版请求侧 `sub_1400239D0`（`ds_all_functions.c:24491-24630`）、回帧侧 `sub_1400210D0`（`:22901-…`）+ 消费端 GS `sub_140405210`

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...CharacterSaveLayout::SaveRequestLength@17` | 9090 | 证据不足 | 原版**无该常量**：`0x1400296e0:3224-3226` case 0x30 直调 `sub_1400239D0`，无长度门；`FUN_1400239d0:24526` 起直接 SQLBindParameter。可证的只是**下界** = 最大消费偏移 `0x2381`+1 = 9090 | S12/S13 DS 的角色存档 blob 远小于此，且无 GiantMount/LastGate 字段（关键词零命中） | 9090 是「消费偏移推得的下界」而非观测常量；若上游存在更短的合法变体帧，本门会静默丢档。需 GS 侧发包长度证据补强 | P2 |
| `...::SelectReplyLength@18` | 9152 | 一致 | `FUN_1400210d0:23010` `uVar17 = 0x23c0`、`:23021` `local_24e7 = 0x23c0`（回帧长度） | — | 逐字一致 | — |
| `...::LastGateRequestOffset@19` | 9084 | 一致 | `:24623` `*(u32*)(param_1 + 0x237c)` ⇒ LastGateIndex，且在 feature-45 有/无两条 SQL 支（`:24588` / `:24610`）里都用同一读取清单 ⇒ **无条件读取** | — | 与「尾段字段不受 feature 45 门控」的说法一致 | — |
| `...::GiantMountTypeRequestOffset@20` | 9088 | 一致 | `:24571` 与 `:24593`（两支各一次 `*(u1*)(param_1+0x2380)`），实参落位 `:24623` | — | 一致 | — |
| `...::GiantMountStatusRequestOffset@21` | 9089 | 一致 | `:24572` 与 `:24594`（`+0x2381`） | — | 一致 | — |
| `...::LastGateReplyOffset@22` | 9132 | 一致（消费端证明） | GS `0x140405210` 行 742 `*(_DWORD*)(buf+9132)=0x3E7`、行 2798 `*(int*)(buf+9132)` | S12/S13 无此字段 | DS 侧 `sub_1400210D0` 无 9132 字面量（由通用列写器填充），故以 GS 消费端为准 ⇒ 类注释的取证立场正确 | — |
| `...::GiantMountTypeReplyOffset@23` | 9136 | 一致（消费端证明） | GS `0x140405210` 行 2793 `*(_BYTE*)(buf+9136)` → 结构 +5504 | — | 同上；旧实现写 9140/9141 会被该消费端**完全忽略** ⇒ 本轮确认现偏移正确 | — |
| `...::GiantMountStatusReplyOffset@24` | 9137 | 一致（消费端证明） | GS `0x140405210` 行 2794 `*(_BYTE*)(buf+9137)` → 结构 +5505 | — | 同上 | — |
| （邻域佐证 `CCharacterSelectHandler.cs:117`） | 9144 QWORD | 一致 | GS `0x140405210` 行 487 `*(_QWORD*)(buf+9144)` | — | 消费端读 9144，本实现在 9144 写 CharacterIndex ⇒ 布局自洽 | — |
| `...::TryReadSaveTail@29` | 短包早退 | 有差 | 原版无任何长度门（见 SaveRequestLength 行） | — | 短于 9090 时原版会拿越界字节写库（UB），本实现整包丢弃并只记 WARN ⇒ **正常帧无差，畸形帧方向由「存垃圾」变「不存」**：静默丢档风险 | P2 |
| `...::WriteSelectTail@43` | 尾段写入 | 一致 | 等价于 `0x140405210` 消费端的读侧 | — | `reply.Length<9152` 抛 `ArgumentException` 是进程内自检，原版为裸写；调用方缓冲恒为 9152（`CCharacterSelectHandler.cs:112`）⇒ 不可达 | P2 |

### 2.6 HexCodec.cs —— 原版 `FUN_1400621d0`（`ds_all_functions.c:65173-65308`）

| 键 | 函数 | 判定 | 原版证据 | 旧季证据 | 差异或缺口语义 | 严重度 |
|---|---|---|---|---|---|---|
| `...HexCodec::Decode@27` | hex→字节 | 一致 | `:65198` `FUN_14008048e(param_4,0)` 先清零；`:65201` 计数门；`:65206/65215/65241` 遇 `'\0'` 停；nibble `:65209-65213`（`c<'A'` ⇒ `c*16`，模 256 恰等于 `(c-48)*16`；否则 `(c-55)*16`）、`:65220-65232`（低位 `c-48`/`c-55` 后 `|=`）；`:65235` 写满后计数 +1 | S12/S13 DS 无同名/同式件（`ConvertHex`/`Hex2Str` 零命中）；S13 `Query.cpp` 用 `GetAsBinary` 直取二进制列，无 hex 文本层 ⇒ 该职责是 S21 原版 DS 特有的「文本列存二进制」形态 | 高位 `= 16*n` / 低位 `|= n` / 偶奇交替 / 先清零 / NUL 停 —— 五条骨架逐句一致 ⇒ **原版确有等价件，不是纯 .NET 设施类** | — |
| 同上（非法字符） | 白名单收紧 | 有差 | `:65228-65232`：原版对任何非 NUL 字符都按 `c-48`/`c-55` 硬算，`'G'`⇒16、`':'`⇒10、`'!'`⇒负值，结果直接进字节 | — | 本实现 `c<=' '||c>'f'` 或 `nibble<0||>15` ⇒ 停在首个非法字节。差异已登记（`DataServer_零条目族取证_2026-10-17.md` §三），属有意收紧 | P2 |
| 同上（越界界） | 缓冲上界 | 有差 | `:65201` 门为 `param_5 < iVar5`，且 `:65213` 在计数**等于** Size 时仍先写一次 ⇒ 长串时越界 1 字节（原版 UB） | — | 本实现 `written >= destination.Length` 直接返回 ⇒ 收紧，不判缺 | P2 |
| （接线核查） | 使用面 | 一致 | `FUN_1400621d0` 在 DS 回帧构造路径上大量出现（`ds_all_functions.c:9276/10937/22076/23200/52113/54165/59047…`，`0xc42`+`0x5710*i` 即列缓冲寻址） | — | 主侧消费点：`CLabyrinthHandler.cs:68`（FloorFristPlay 41B）、`CPersonalShopHandler.cs:357/361/458` ⇒ 公共件定位与「谁要谁调」意图成立 | — |

## 三、真缺口清单

**P0：无。** 6 个文件的表/列/偏移/回帧布局/回帧时机/错误方向全部与伪码同向，无协议面断裂。

**P1（真实功能缺陷，1 条）**
1. `S21-DataServer/src/Handlers/CRestoreOfflineListHandler.cs:189`（`WriteFixed`，被 `:75/:76` 调用）——离线恢复列表帧的 Account/Name 用 `Encoding.ASCII` 落字节，非 ASCII 字符（GBK 中文账号名/角色名）逐字符变 `?`；原版 `ds_all_functions.c:66405/66425` 用 `strncpy_s` 搬原始字节、`:66597-66602` 原样拷进帧。后果：中文服里 0xFE/01 下发的名字与 GS/客户端持有的名字不一致，按名匹配的离线恢复点不开。修法：改为 GBK 编码写入并按**字节**截 10（同 `CharacterCore.ReadStr` 的 GBK 立场），同时 `:179 ReadColumnString` 的截断单位也要从「字符」改成「字节」。**本轮只读，未改。**

**P2（登记类：有意漂移 / 收紧 / 上游风险 / 证据待补，13 条）**
1. `LabyrinthRewardClaim.cs:67`（对应原版 `ds_all_functions.c:55413/54788`）——奖励领取无赛季过滤且原版无奖励表清理 ⇒ 跨季双发。原版缺陷，按原版保留；是否清表/加过滤需拍板。
2. `LabyrinthRewardClaim.cs:132/136`——[10..11]、[17..19] 原版栈残留 ⇒ 本实现清零；status=1/2 时 [20..43] 亦由残留改判 -1/全 0（`:122 BuildClaimFrame`）。
3. `CWingExchangeHandler.cs:117-131`——[23]、[33..55] 未命中分支的栈残留 ⇒ 本实现 0。
4. `CWingExchangeHandler.cs:73`、`CQuestKillCountSaveHandler.cs:72`、`CRestoreOfflineListHandler.cs:86`——三处 `req.Length` 门为原版所无（原版无门，短包读越界）。正常 GS 帧不触发。
5. `CWingExchangeHandler.cs:153/192-193`——0x90/21 的 Account/Name 走 GBK 解码成 .NET string 再交给 ODBC；原版 `:70593-70612` 绑**定长 10 字节裸缓冲**。若驱动 ANSI 代码页与 GS 侧 GBK 不一致，中文名可能变形。按任务要求**只登记不修**。
6. `CRestoreOfflineListHandler.cs:135`——续帧分界与原版（阈值 `0x1fffe8` 之后立即发，单帧最长 0x1FFFFF）在 >91k 行的巨表上可差 1 行；实际不可达。
7. `CRestoreOfflineListHandler.cs:165/174`——Status/Type 列为 NULL 时本实现取 0（跳行 / Type=0），原版此时缓冲未定义（UB）。
8. `CharacterSaveLayout.cs:17`——9090 是消费偏移推出的**下界**，DS 侧无该常量、无长度门（`:3224-3226`/`:24526`）；缺 GS 侧 0x30 发包长度的一手证据。
9. `CharacterSaveLayout.cs:29`（`TryReadSaveTail`）+ 调用点 `CCharacterSaveHandler.cs:48`——短包 ⇒ 整包不入库（原版写垃圾）。畸形帧下的静默丢档方向差。
10. `CharacterSaveLayout.cs:46`（`WriteSelectTail`）——短缓冲抛异常，原版裸写；调用方恒 9152，不可达。
11. `HexCodec.cs:38-45`——非 hex 字符停在首个非法字节；原版按 `c-48`/`c-55` 硬算出垃圾（`:65228-65232`）。已登记于 `DataServer_零条目族取证_2026-10-17.md` §三。
12. `HexCodec.cs:47`——`written >= Length` 先返回，原版 `:65201/65213` 在计数等于 Size 时仍写一次 ⇒ 越界 1 字节（原版 UB）。
13. `CQuestKillCountSaveHandler.cs:51` / `LabyrinthRewardClaim.cs:164/194`——Name 截 11B、SQL 参数化 vs 原版 `%s` 裸拼（引号注入面）；均为收紧，不判缺。

## 四、文档订正

| # | 旧结论（出处） | 现判定 | 一手证据 |
|---|---|---|---|
| 1 | 「0x90 的 WingExchangeItem 读写四件套**整体缺失**，被 0x90 head 级通配吞掉」——`_伪码索引/audit/D-DS索引对源码.md` §0/§3.2 表 2-5 行/§8.1（最高风险第 1 条） | **已推翻（10-23 补，本轮逐句复核通过）**：4 条 SQL 全部落地且偏移逐项一致；0x90 已拆 00/01/20/21 精确键（`DataServerHost.cs:181-189`） | `ds_all_functions.c:70469/70586/70639`（SQL）+ `70474/70560/70593-70718`（参数偏移）；`:70753-70760` 写支无回帧 |
| 2 | 「0xFE RestoreOffline 过期清扫缺失，离线恢复数据只增不删」——`D-DS索引对源码.md` §6.2 末行/§8.2、`_功能面对照/impl/DS-功能面缺口对账-2026-10-24.md` L69 | **已推翻**：`CRestoreOfflineListHandler.cs:99` 已实现同一 DELETE，ini 三键与公式逐字一致 | `ds_all_functions.c:66336-66337` + `:21282-21285`（RestoreDay/Hour/Minute，缺省 0） |
| 3 | 「0x0C/30 写支被吞（A 档 9 处之一）」——`D-DS索引对源码.md` §0/`impl` L66 | **已推翻**：0x0C/30 精确键在 `DataServerHost.cs:264`，13 个实参偏移与伪码逐项对齐 | `0x1400296e0:847-906` |
| 4 | 「0xFE/01 被 head 级 `CGenericStubHandler(0xFE)` 吞掉」 | **已推翻**：`:448` 注册精确键，精确键优先于 `:177` 兜底；原版该 sub 恰是 `sub_140063C50` | `0x1400296e0:6061-6064` |
| 5 | 审计 P1-5：「0x77/08 排行请求末尾调用奖励领取」 | **已推翻**：`FUN_1400557e0` 全库**唯一**调用点在 `FUN_140053800`（0x77/00）的 88B 帧发送之后 | `ds_all_functions.c:54216/54219`（调用点）+ `grep FUN_1400557e0` 仅 54219 一处外呼 |
| 6 | 批任务书写法：「0x90/20 回帧把 DB 五字段放 [32..51]」 | **已推翻**：[32] 是结果字节（0 有行 / 1 无行），五字段在 **[36..55]**；56B 帧末 4B 恰被 OptionID 占满 | `:70442/70494`（[32]）+ `:70495-70499`（`local_4c/48/44/40/3c` ⇒ 36/40/44/48/52） |
| 7 | 「0x90/21 / 0x0C/30 需要回帧」的旧写法（旧实现走读路径多回 88B） | **已推翻**：两支原版均无发送调用 | `:70753-70760`（Wing 写支）+ `0x1400296e0:906 → LABEL_182:2823-2825`（QuestKill 写支） |
| 8 | 「Labyrinth 容量门 = count ≥ 34」一类模糊表述 | **订正为严格 `>0x22`**：34 放行 / 35 拒 | `:55404` `0x22 < iVar3` |
| 9 | 「查询失败 ⇒ 不回帧」（对本 lane 自己的类注释的存疑项） | **订正为回帧**：status=1 与 status=2 都经由 `:55474` 合流点发出 | `:55470 → :55474`；`:55407 → :55474` |
| 10 | `CharacterSaveLayout` 类注释「DS 侧 `sub_1400210D0` 的 9000 区间字面量只有 9152」 | **维持并补强**：9132/9136/9137 仅由 GS `sub_140405210` 消费端证明；另 9144 QWORD 亦由该消费端读，主侧 `CCharacterSelectHandler.cs:117` 已对齐 | `GameServer_pseudo/shard_016.json` 键 `0x140405210` 行 487/742/2793/2794/2798；`ds_all_functions.c:23010/23021` |
| 11 | 「HexCodec 属 .NET 设施类，旧季无对应即可」的隐含结论 | **订正**：原版有明确等价件 `FUN_1400621d0`（清零 + 偶奇 nibble + NUL 停 + 计数门），主侧应视为协议面公共件而非纯工具；差异只剩「非法字符收紧」与「越界界收紧」 | `ds_all_functions.c:65197-65241` |

## 五、证据不足

1. **0x30 角色保存请求的确切帧长（9090）**——DS 侧无长度常量、无长度门（`0x1400296e0:3224-3226`、`FUN_1400239d0:24526` 起），9090 只能由最大消费偏移 `0x2381+1` 推出下界。缺：GS 侧 0x04/0x30 发送点的长度字面量（`GameServer_pseudo` 中 `9090`/`0x2382` 仅命中长数串噪音，未见独立字面量）。
2. **0x04 回帧 9152B 内 LastGateIndex/GiantMount* 的确切落位由 DS 写侧无法直接证明**——`sub_1400210D0` 用通用列写器填缓冲，无 9132/9136/9137 字面量；现判定完全依赖 GS `sub_140405210` 消费端。缺：原版 DS 的 SELECT 列清单与 `DBLib GetProc` 列序证据，或一次真机回帧字节采样对拍。
3. **RewardDate 列的实际类型与驱动渲染形态**——原版以 SQL_C_CHAR 取列（`:55443-55444`），本实现按 ODBC 返回 DateTime/字符串两态处理。缺：`T_LabyrinthLeagueReward.RewardDate` 的真实列类型（DDL 不作实现判据）与一次真机串形态样本，才能确认「不受区域设置影响」的固定格式与原版逐字节同形。
4. **RestoreOffline.Status / Type 为 NULL 时的原版行为**——`:66391/66445` 走同一取整数助手，NULL 时缓冲未初始化（UB），无法判「原版在 NULL 上到底跳不跳行」。本实现取 0/跳行、Type 取 0。缺：真机 NULL 样本。
5. **0x90/20 无行时五字段的原版真值**——`:70442-70499` 显示未命中分支不写 `local_4c..local_3c`（栈残留）。本实现写 0。缺：一次原版「无行」回帧的字节样本，以确认 GS 是否读 [36..55] 之外的值。
6. **0x90/21 Account/Name 的中文名编码链路**——`:70593-70612` 绑裸 10 字节；主侧经 GBK 解码 + ODBC 参数编码。缺：中文账号名在 0x90/21 写 + 0xFE/01 读 的端到端样本（本轮已在 §三 P1-1 / P2-5 分别登记，未修）。
7. **旧季对手面**：WingExchangeItem / RestoreOffline（S21 语义）/ T_LabyrinthLeagueReward / GiantMount* / LastGate* 在 S12、S13、S9.5、S16、OpenMU、MuEmu-CS 六处均零命中，判定为「旧季无对应」；唯 QuestKillCount 有 S13 `Quest.cpp:70-82` 对手但主键不同（Name vs CharacterIndex）。缺：能覆盖 S21 新表的老季 DS 源（若存在，应在 S19/S20 血统包里，本仓未见）。

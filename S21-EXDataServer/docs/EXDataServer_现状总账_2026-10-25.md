# EXDataServer 统一总账（功能现状 × 开放缺口）

> **本册是 EXDS 唯一的现状入口**：§一 功能现状、§二 开放缺口、§三 跨服与取证边界、§四 验收与复跑、§五 文档职责。
> 按日期/轮次的修复叙事只住 git 历史与 [原文包](evidence/doc-cleanup-20261030/README.md)，本册不承载。字节/持久化依据见 [技术手册](EXDataServer_协议与持久化手册.md)。文件名日期 = 立档日，非最后更新日。

最后复核：**2026-11-06（真库故障注入轮）**。已修链：EX-A01..A06 + EX-W01/W02（11-02 实施轮，git `4f834231`）→ EX-A07/A08/A09（11-03 修复轮）→ EX-A10 + EX-M01..M08（11-04 修复轮，九项全部改码闭合）→ EX-G13①② + EX-G11（11-05 联动台账号：端点默认 `localhost,1433`、双空凭据走 Windows 集成认证、全部 ini 明文口令清空，真 SQL 通道首次全链打通）→ **EX-W02 真库例形 + 杀进程复跑（11-06 本轮，零生产码改动）：LiveSql37 扩交付失败/成功双腿 14 checks（CHECK 约束毒化 → 整批回滚 → 调用层退款复原；成功腿交付+标记+五角星/Gremory/WingCore 同批落库）+ 新 `--crash-replay` 三段式台架（phase1 提交双预留+交付 → 真 TerminateProcess 整树杀 → phase2 新进程跑宿主自身 `RecoverOpenShopWalletReservesAsync`，12 checks：未交付退款、已交付入卖家净额、恢复后零开放预留），真 SQL 55→69 checks**，每项一句话见 §二已修表与 §四 11-06 行。★ **2026-11-03 多季结构对比轮**（[EXDataServer_多季结构对比](EXDataServer_多季结构对比_2026-11-03.md)：273 函数 × S9.5/S12/S13/S16，S21 原生伪码仲裁）新登的 EX-M01..M08 已于 11-04 按其登记位置逐条修复，台架新增 `GAP MATRIX` 分册 26 断言（§四）；EX-M07（竞态）与 EX-M08（跨天）属时序/时钟事件，无确定性台架向量，判据写在代码注释（原子对移除 / 逐写日切）。★ **2026-11-03 佣金口径复核轮**：EXDS 不读两个原生佣金键（原生 EXDS 也不算佣金），自有 `PersonalShopCommissionRate` 仅作用于钱包 1/2/3 且为卖家净额入账；净额算式已按原生 float 次序对齐并加 2 条断言（§二末）；**该段 GS 侧 `SplitShopJewelCredit` 误用金币率一条已于 2026-11-03 R229 由 GS 轮改码闭合（改用 `PersonalShopJewelCommisionRate` + 3 条集成断言，见 [联动台账 §2.3](../../文档/跨服联动缺陷台账_2026-10-26.md)）**。★ **11-05 起「本机 SQL 未起」口径作废**：部署库实为 MUPAK 一键端自带便携 SQL 2014（`localhost,1433`，DSN 与启动链见 §四），死掉的 `MSSQLSERVER` 服务（2019 残迹，ImagePath 2019 vs 注册表 Instance Names 2014）与部署无关；EX-W01 的「台账先占」同键并发已在本轮拿到**真 SQL** 证据（LiveSql37 扩 003，8 路并发唯一索引仲裁 + 失败回滚重占）。

## 〇、读法与口径

- **入站面全等**：43 个入站叶子与原版 `sub_140003FC0`（外层）/`sub_140005DB0`（E1 内层）逐子码相等——外层 `{00,17,70,71,72,7C,A4,BF,E1}`、0x7C `{00,01,02,04,05,10,20}`、0xA4 `{00..07,11..13,15..18}`、E1 `{60,62..66,70..74,A0,A2}`、0x17/BF 各 `{00,01}`。已登记 ≠ 全部出站、SQL 失败分支或真实客户端完成。
- PartyRenewal启动重载无真实调用方；不补启动重载/MasterLevel叠加不算功能缺口，活路径等级来自GS帧（原生锚点见技术手册）。
- 不设完成率：历史口径（非隧道帧形 29/39、E1 出站 7/14、原版 87 发送点）是旧材料的不同分母，不当覆盖率；未证字节/值源继续列待取证，不自动升级成缺陷。

## 一、功能现状

| 功能面 | 当前实现 | 主要源码 |
|---|---|---|
| 生命周期 | 服务器注册/槽位、IP 门、断链清理与在离线通知；外层 0x71 已含组队快照广播 | EXDataServerHost、Extra、ExServerState |
| 好友/邮件/聊天桥 | E1 好友与邮件族、状态/名册、二进制正文、房间桥与配套 IP 授权 | EXDataServerHost、ExProtocol、ExDataRepository；Chat 对侧 |
| 队伍匹配 | 15 个入口已接；创建13参、等待7参、A4/05等待行删除、A4/02部分拒绝门序、A4/07解散清理已修；**2026-11-02 再修六支（EX-A01..A06，§二已修表）**；**2026-11-03 再修两支（EX-A07 应答[12]、EX-A08 建队门）**；**2026-11-04 再修三支（EX-A10 应答[14..24]队长名、EX-M01/M02 0xA4/06 双腿按 10A80 重写，§二现值）** | Host.Party、Protocol.Party；GS消费者 |
| 个人商店 | 注册/档案/购买/撤回、扩展物品/Gremory回填；按店互斥、GS pending与SessionToken关联、DB25/外观15B编码分离已修；**2026-11-02 再修两支（EX-W01/W02）**；**2026-11-04 再修两支（EX-M03 包裹槽拒绝、EX-M05 溢出价收养，§二现值）** | Host.Shop、ShopGate、ExProtocol.Shop；GS Shop系列 |
| 支付与恢复 | PayType0..4、宝石次价与配置Bot已接；钱包资金移动和对应行使用单事务，进程内补偿、扫描取门、非零佣金net入账已实现；本轮把幂等仲裁交给唯一索引并把交付标记并入交付事务 | Host.Wallet、ExDataRepository、sql/003 |
| 数据库与启动 | 000→003 对象脚本、SqlClient 仓储、对象检查；无配置默认失败，显式 capture-only 诊断 | sql、ExSchemaContract、Program、Options |

钱包权威迁入 EXDS 是已记录的重写偏离；真库崩溃注入与杀进程复跑完成前，不称「全部失败自动退款」「经济闭环」或「买家恰好付一次、货恰好到一次」（见 §二）。

## 二、开放缺口

### 已修（一句话现值；逐条伪码行号与台架断言原文在 git `4f834231` 与 2026-11-03 修复轮）

| 编号 | 现值一句话 |
|---|---|
| EX-A01 / P1 | A4/02 自动接受腿已按 `sub_1400127D0` 接通：补在线节点→队长解析→E180 门（-1/-2 不动成员数）→按 `node+8` 开关定发送序→FB90 快照；不插等待行、不发 0x08 |
| EX-A02 / P1 | A4/08 收件改发队长槽 dword[21] 的 32 位值（先占位+在线门再判越界，越界连 68B 应答一起不发） |
| EX-A03 / P1 | 审批入队门按 E180 门序：-1 无节点 / -4 `F490` 命中任意队 / -2 五槽满，-1/-2 跳成员数 UPDATE，拒绝发双端 44B + 快照 |
| EX-A04 / P2 | 拒绝腿 = 请求端 44B → 在线申请人 44B → 删等待行 → 重推 220B A4/04；申请人离线回 -1 只删行不推 04（XSV-46 行为修正） |
| EX-A05 / P2 | Flag13 临时建队按 E960 写成员表 + PartyRenewaInfo（+LastUseDateTime）；0xA4/00 建队腿共用 helper（EX-A09 同轮闭合） |
| EX-A06 / P2 | 等级容差按 `|min−level| > dword@52` 原值（slot0 恒参与最小值），无 200 兜底、无 0 等级跳过 |
| EX-A07 / P1 | A4/02 应答 [12] = UsePassWord 三态：值源新记录 `PartyPasswordInfo`（`LoadPartyPasswordInfoAsync`，读列 `ColumnIntSentinel`：列缺 -1、无行 null），`BuildPartyJoinAnswer` 写 `(byte)usePassWord`；`-3`/`-4` 读列前传 0，`-5`/`-2`/`-7`/成功传 `recruit?.UsePassWord ?? 0`，密码错传 1（原生 11620:224-233/:299-310/:381） |
| EX-A08 / P1 | A4/00 建队门按 11FD0:69-98 双探针重写（`Host.Party.cs:105-124`）：`WZ_GetPartyMatchingWaitList @name` 活查有行 ⇒ -2；`FindByMember` 命中且节点 `LeaderName`（槽0/+96）非本人 ⇒ -2；否则照常建/刷新（队长重建走 `CreateOrGet` 复用节点） |
| EX-A09 / P2 | 建队腿补 E960 的 `PartyRenewaInfo` INSERT/UPDATE + `LastUseDateTime` 戳（与 EX-A05 同 helper `WritePartyRenewaInfoAsync`，0xA4/00 与 Flag13 腿共用；台架断言 `PartyRenewaInserts == 1`） |
| EX-W01 / P1 | 同键并发改「台账先占」：plain INSERT 靠 sql/003 UNIQUE 仲裁（2601/2627 = 幂等 no-op），占位成功再动钱，失败连占位回滚 |
| EX-W02 / P1 | 交付与 Deliver 标记同一事务（`DeliverShopPurchaseAsync`），失败整批回滚 + 退款 + 864/BuyFailed；**有意强于原生**（§四口径） |
| EX-A10 / P2 | `BuildPartyJoinAnswer` 的 [14..24] 改写 `request.LeaderName`（原生 11620:376-383 `v60 ← Str2`；随机腿 :190-194 已把 Str2/LeaderName 换成抽中队长，早退路径用帧原值）；客户端 EF/02 不再看到申请人名（`ExProtocol.Party.cs`） |
| EX-M01 / P1 | 0xA4/06 flag=0 按 10A80 重写（`EXDataServerHost.Party.cs`）：先无条件 `WZ_DeletePartyMatchingList @请求名`，再按 **FindByLeader（node+96）** 找队——非队长回 -1 不动队；命中则 count>1 时向各在编+在线成员槽（1..4，非队长槽）发 16B 应答（verdict 2、[8..11]=槽 State），145D0 式枚举等待行并对每个在线等待者删行+推 16B 通知（verdict 1、[8..11]=其 number），有等待者被通知则请求者 verdict 变 1；**不再 unlink 节点**（10A80 无 EFC0，只有 FF30 解散腿 unlink） |
| EX-M02 / P2 | flag=1 腿补全 F190 式名册维护：F490 找到所在队→槽清空+count-1+`DELETE PartyRenewalMemberList WHERE Name`+`WZ_UpdatePartyMatchingMemberCount`+FB90 快照，应答按 LABEL_9 收尾（verdict 0、flag 回显@4）；删除对队长键名册缓存的误 Remove（该腿原生不碰招募表） |
| EX-M03 / P2 | 0x7C/01、0x7C/10 槽位先按 **uint 与 SlotCount 比较**再截 int（`EXDataServerHost.Shop.cs` 两处）：≥20 的裸槽回/走「Slot Dont Used」，不再以负 baseOffset 进 `AsSpan` 掀翻连接；0x7C/10 保持原生的静默分支 |
| EX-M04 / P2 | 名字编解码换 GBK（`ExProtocol.cs` `NameEncoding`，GS 同款 `CodePagesEncodingProvider` 惰性注册）：非 ASCII 名在名册/查找/SQL 匹配全链路保真；ASCII 名逐位不变；好友族名册、0xA4、0x7C 共用件一并随原生裸字节语义 |
| EX-M05 / P3 | `ShopWalletPlanFor` 对 >int.MaxValue 的块价回 null（`EXDataServerHost.Wallet.cs`）：0x7C/05 收养腿不再 `checked(-(int)gross)` 抛异常逃过滤器，走「unbilled 交付 + Deliver 审计行」恢复路径；0x7C/04 拒绝腿按 (PayType, 溢出) 分派原生 9/10/11 溢出 verdict（:525 资金读处原有溢出门不变，收养腿为唯一暴露面） |
| EX-M06 / P3 | `WZ_FriendDel` 拆开「语句失败(-1→答1)」与「无结果集(0→答0)」：新增 `ExecuteFriendDelScalarAsync`（`ExDataRepository.cs`），ExecuteScalar 无行/NULL 列回 0（原生 atoi 空绑定为 0、SQL_NO_DATA 回 0），异常仍 -1 |
| EX-M07 / P3 | `_connectionTasks` 收尾改**键值对原子移除**（`TryRemove(KeyValuePair.Create(id, task))`，`EXDataServerHost.cs`）：槽复用时旧连接收尾延续不再误删新连接的停机等待表项；时序竞态无确定性台架向量，判据在注释 |
| EX-M08 / P3 | `ServerLog` 改**逐写判日**：日期串每次写入重取，跨天即双流（LOG/PACKET_LOG）关闭重开新档（`ServerLog.cs`），对齐原生 CLog/TLog 按日切档；时钟事件无确定性台架向量，判据在注释 |
| EX-G13① / P2（联动台账号） | `DbServer` 缺省与 ini/template 全部改 `localhost,1433`（`EXDataServerOptions.cs`）：本机实测 `127.0.0.1` 集成认证报「不受信任的域」而 `localhost,1433` 直通（DS 侧 11-04 同发现），部署 ODBC DSN `MuOnline` 本身就指向 `localhost,1433`；T-13 断言钉住缺省值 |
| EX-G13② / P2（联动台账号） | 双空凭据 ⇒ Windows 集成认证：`SqlExDataRepository.BuildConnectionString/IsIntegratedAuth`（判据与 DS `DbConnectionString.Integrated`、JS `SqlAccountRepository.BuildConnectionString` 同源），只给一半凭据仍 SQL 认证；LiveSql37 的 `Connection()` 同步改走生产构建器；T-13 六断言钉两支连接串形状 |
| EX-G11 / P2（联动台账号） | 明文口令全清：`src/EXDataServer.ini`（+`bin/Debug`、`binx/Release`、tools 两份派生共 6 份）`DbUser/DbPassword` 双空走集成认证；清空后当场复跑 `--check-schema`（真库 PASSED）与 LiveSql37（真库 55 checks 全绿）证明配置仍可达——G11 要求的「清空 ini → 真库自证」链首次走通，`MUES_DB_*` 环境变量通道（11-02 已建）保持不变 |

### 开放缺陷（2026-11-04 修复轮后清空；EX-A10 与 EX-M01..M08 全部移入已修表）

EX-A10 与 EX-M01..M08 已于 2026-11-04 改码闭合（现值见上表；发现记录与逐函数证据仍以 [多季结构对比](EXDataServer_多季结构对比_2026-11-03.md) §二/§四 + `evidence/exds-multiseason-20261103/F1..F5.json` 为准）。

| 口径 / 原生未初始化字节（A/B 不可钉，不改码） | 2026-11-03 复核判出的原生栈残留，A/B 对拍收窗、不当作字段（DS 台架判据②同款）：① 127D0 无节点早退的 44B 应答 `[4..7]`（`v23[1]` 该路径从未赋值）；② A4/03 无等待行路径 `[12]/[23]/[24]`（v26/v28/v29 未赋值；PasswordInfo 整段未取时 `[25..64]` Title 区同样未初始化）；③ 0xA4/06 应答 `[5..7]`（10A80 的 `v28` 只写 LOBYTE=flag，高 3 字节未初始化——我方写 0，确定性优于原生） | `.tmp_exds_gap/1400127d0.c:43-50`、`1400111d0.c:38-118`、`.ida-mcp/_exds_10A80_20261104.c`；我方在这些位写确定性值（-1/0），属**确定性优于原生**，对拍不能拿原生残留当基准 |

Party 原生证据见 [上一轮 MCP 导出](evidence/repair35/audit-20261102.json)，SQL 交错（修复前）见 [临时表复现](evidence/repair37/sql-race-20261102.json)；本轮行号指 `ida_pseudo/EXDataServer_pseudo/shard_000.json` 内函数行。`Host.*` 均指 `src/EXDataServerHost.*`。

**2026-11-03 缺口复核轮（零代码改动）**：A4/02 join 全门序逐支对照原生 11620/127D0/E180/F490 —— -4（在任意队**或**已有等待行，11620:169-173）、-7（`WZ_GetPartyMatchingWaitListForLeader` 等待行满 10，145D0 硬上限）、-2（仅直连腿）、-5（自加入先于 -2）、-3（slot0 恒参与 + dword@52 原值）、密码 -1（4 字符截断比较、错误落 LABEL_105 带初值 -1）、应答 `[4..7]` = 帧 `[32..35]` 回显、尾部 `C1 08 A4 08` 门（lpMem[19]&&[20]、越界连应答一起不发）——**实现全部一致，无新差异**；新差异仅 EX-A10 与 EX-A07（已登记）。头常量全表核对：`C1 44 A4 02` / `C1 0C A4 00` / `C1 44 A4 03` / `C1 2C A4 05` / `C1 08 A4 08` / `C1 94 A4 12` / `C1 2C A4 18`。

### 保留的功能与验证缺口

| 范围 | 尚需完成 |
|---|---|
| A4其他字段/GS联动 | ~~A4/03节点+872值源、A4/02 node dword[2]门、EF/26语义~~ **三项 2026-11-03 复核轮已证**（字节图入[技术手册](EXDataServer_协议与持久化手册.md)）：A4/03 `[12]` = 在线角色表项 `+872`（跨GS槽位状态字节，`sub_140008140` 成员交换同步维护，用户不在表 -1）；A4/02 `node dword[2]` = 节点+8 由 E960:47 建队清零 ⇒ 127D0 门恒真、恒走队长+申请人双发支；EF/26 = `C1 2C A4 18`（GS `sub_140265E50` 构造，shard_011；EXDS A4/18 内联支按 `[12..22]` 名字转发），**剩客户端消费面待验**。A4/05 职业列 GS-EX16（GS 已改双写）客户端显示与双 GS 对拍仍开 |
| 真库/客户端 | 钱包全流程崩溃/杀进程、跨GS经济一致性、厂商客户端及D5税源A/B未验。**11-05 起 EX-W01 的真 SQL 并发半边已有实库证据**（LiveSql37 扩 003：8 路并发同键只动一次钱、重放幂等、失败连占位回滚+重试可再占、重复日志塌缩、恢复加载口径）；**11-06 起 EX-W02 失败腿与杀进程复跑两半也已有实库证据**（同套件扩至 69 checks：CHECK 毒化交付失败 ⇒ 首批物品行/Gremory 行/Deliver 标记整批回滚、资金保持占用、调用层退款后买家复原恰一条 Refund 行；成功镜像腿 ⇒ 交付+标记+五角星/Gremory/WingCore 同批落库、卖家 Settle 入账、开放预留归零。`--crash-replay`：真 TerminateProcess 整树杀后，宿主自身启动恢复把未交付预留退款、已交付预留入卖家净额，12 checks 全绿）；**仍开**：带真实 GS/客户端的全栈逐断点崩溃注入（厂商客户端进不了世界，见[联动台账 §2.5.1](../../文档/跨服联动缺陷台账_2026-10-26.md)）、跨GS经济一致性、D5 税源 A/B |
| Muun / Bot / 次价 | **Muun 归属已定案（2026-11-06 离线伪码取证）**：S21 原生 EXDS 全 4,414 函数伪码**零 `muun` 引用**，0x7C/05 结算（`sub_14001CA00`）的交付写面只有 PentagramJewel INSERT（:358）、WingCoreItem UPDATE（:403）、GremoryCase（经 `sub_140019F30`，:409）、PersonalShopRenewalList（:424）四类 ⇒ **EXDS 侧没有 Muun/type32 的库存/保存/移交可补**，该缺口是 GS 侧容器建模（[联动台账 GS-EX10](../../文档/跨服联动缺陷台账_2026-10-26.md)），不在 EXDS 排期。配置Bot和宝石次价已接；原生MuHelper开店状态源、native A/B与经济恢复待验 |
| 全量出站 | 43入站叶子不代表发送点覆盖；仍需发送点→builder→生产门→消费者→字段/SQL副作用逐支对照；C4/DESX和多服真实玩法未全验 |
| 部署/SQL/工装 | 干净克隆、过程体/列类型、DS/EXDS跨进程店表写序待验；~~verify_repair37仍有路径/GS夹具假设~~ **2026-11-06 两半已闭**（路径：脚本自带 `exds-build`/`gs-build` 两阶段自建 binx 产物 + `sql37-crash` 阶段跑崩溃复跑；夹具：`gs-personal-shop` 的 recovery 目录枚举改枚举前自建 + `Invoke-RepairStage` 重定向改 EAP 窗口，`missing-config` 预期 stderr 不再打死脚本——全套 13 阶段当场跑绿；GS 专项用例其余假设见[跨侧说明](../../Common/CrossServer.Tests/README.md)）；~~check-schema不查唯一索引~~ **11-05 已验**（`--check-schema` 现验 `UX_EXDSShopWalletLedger_ReserveKey_Kind` is_unique=1）；~~LiveSql37仅000..002，不覆盖003~~ **11-05 已扩**（装全部 000..003、契约计数按 ExSchemaContract 动态长度） |

### 本轮订正（文档/代码不一致处按代码改）

历史漂移 5 处（§一旧「自动接受…仍有实质缺陷」写法、建队注释漏 PartyRenewaInfo、`ExProtocol.Party.cs` 旧「0xA4/08 [4] = u16」注、台架 C-4 与 EX30-01 扫描竞争两支口径）已按代码改齐；逐条原文在 git `4f834231`。

### 个人商店佣金口径复核（2026-11-03，EX30-02 旁证）

| 面 | 现值（含证据） |
|---|---|
| 原生 EXDS | **不算佣金、不写 CashShopData**：0x7C/04 只 `SELECT * FROM CashShopData` 读买家三币余额（`sub_14001B940:129-144`），0x7C/05 只写 `PersonalShopRenewalList` 与 PentagramJewel/WingCore/Gremory 表（`sub_14001CA00`）；`dump/unpacked_EXDataServer.exe` 串表无 `Commision`/`PersonalShopMoney`/`PersonalShopJewel`，也没有 `UPDATE CashShopData`。买家扣款与卖家入账都在 GS 上游；EXDS 只把 16B Raw72 原样转发（`ExProtocol.Shop.cs:314`）。 |
| 原生 GS 金币腿 | 卖家入账 `net = (int)((float)(100-rate) * (float)price / 100.0f)`，rate = `dword_1444D44C8` = ini `PersonalShopMoneyCommisionRate`（部署件 `GameServerInfo - Common.dat:194` = 1；镜像静态值 0，运行时由 `sub_14044FB10:189` 读入）；除数 `dword_14083F9BC` = 100.0f（VA 0x14083F9BC，`.rdata` 0x42C80000）；SellType 0..4 共用这一 net（`sub_14027C0E0:181-183`；钱包 1/2/3 → `:329-336`，Zen `:360-364`，Ruud `:337-352`）。 |
| 原生 GS 宝石腿 | Chaos/Bless **实物计数**同样按 `(100-rate)*count/100.0f` 截断，rate = `dword_1444D44CC` = ini `PersonalShopJewelCommisionRate`（部署件 :195 = 3；镜像静态值 0，运行时由 `sub_14044FB10:190` 读入）：`sub_1402787C0:457-458` / `:474-475`（读者 0x140278DC4）。计数对经 D5 `[100..116]` 交给卖家 GS 入账（`sub_14027C0E0:367-368`），EXDS 不参与。 |
| 重写 EXDS | 只读自有键 `PersonalShopCommissionRate`（`EXDataServerOptions.cs:128`，钳 0..100；模板值 0），只作用于 PayType 1/2/3（`EXDataServerHost.Shop.cs:663`）；买家扣 gross、卖家入 net（`EXDataServerHost.Wallet.cs:93-96` 公式、`:125` 预留、`SettleWalletCoreAsync` 入账）。宝石计数不经 EXDS 的手，故 **EXDS 没有「宝石腿」**。 |
| 一致性判断 | EXDS **不读**两个原生键，`PersonalShopCommissionRate` 也非同名同值同义：模板 0 vs 部署 1。它的语义是「重写把 GS 钱包入账搬进 EXDS 后留下的替代率」，必须与 GS `PersonalShopMoneyCommisionRate` 手工配平；否则钱包卖家按 100% 入账（现默认），而 Zen/Ruud 按 99%、宝石按 97%。GS 的 `PersonalShopJewelCommisionRate` **不是显示/预估价键**：原生在宝石入账算式里真消费；~~重写 `SplitShopJewelCredit`（`GameServerHost.ShopPurchase.cs:1132`）误用金币率，应改用宝石键（GS 侧修，EXDS 不消费）~~ **GS 侧已于 2026-11-03 R229 改码闭合**（`SplitShopJewelCredit` 改用 `PersonalShopJewelCommisionRate`，集成台架 3 条断言钉住；见 [联动台账 §2.3 佣金三键行](../../文档/跨服联动缺陷台账_2026-10-26.md)），EXDS 侧不消费宝石键、无需动作 |

公式对齐（本轮已改，`EXDataServerHost.Wallet.cs:96`）：旧写法 `(100-tax)*gross/100.0f` 先把乘积算成 64 位再转 float，2^24 以上与原生差 1~16；现改为 `(float)(100-tax)*gross/100.0f`，与原生 `sub_14027C0E0:181-183` 及 GS `CalculateShopNetZen` 的次序一致。台架新增 2 条断言（2^24+1 / 1% = 16609444；123456789 / 10% = 111111120），自测仍 282、集成 453。

## 三、跨服与取证边界

跨服务统一查 [联动台账](../../文档/跨服联动缺陷台账_2026-10-26.md)；原生字段、入/出站方向及多赛季职责归 [技术手册](EXDataServer_协议与持久化手册.md)。GS→EXDS→Chat 的原生方向不新增 GS→Chat 直连。配置 Bot 供源不等于原生 MuHelper 系统，日志自动分类不等于自动经济修复。

## 四、验收与复跑

从仓库根构建到独立目录，避免覆盖运行中的服务。构建结束后顺序运行：

```powershell
dotnet build Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj -c Release --artifacts-path build/exds-doc-check/artifacts
$exdsBin = (Resolve-Path build/exds-doc-check/artifacts/bin).Path
dotnet "$exdsBin/MuServer.EXDataServer/release/EXDataServer.Rewrite.dll" --self-test
dotnet "$exdsBin/MuServer.EXDataServer/release/EXDataServer.Rewrite.dll" --integration-test
dotnet "$exdsBin/MuServer.CrossServer.Tests/release/MuServer.CrossServer.Tests.dll" --exds35 build/exds-doc-check/cross
```

历轮现跑（均连跑两支 exit 0、构建 0 警告/0 错误；未覆盖上表全部缺陷）：

| 轮次 | 入口 | 自测 / 集成断言 | 增量与备注 |
|---|---|---|---|
| 2026-11-02 实施轮 | `build/exds-doc-check/artifacts` | 279 / 439 | 集成新增 `PARTY REPAIR REGRESSION`（EX-A01..A06，40 项断言，含帧数/路由/verdict/SQL 副作用）；改写 C-4 与 EX30-01 扫描竞争两支口径 |
| 2026-11-03 修复轮 | 同上 | 282 / 451 | 集成 +11 = `RunPartyRepairAsync` 的 EX-A07（6）+ EX-A08（5）；另给 `0xA4/00` 两处台架向量加「无等待行」前置（新门按 11FD0:69-98 先活查 `WZ_GetPartyMatchingWaitList`） |
| 2026-11-03 佣金轮 | `dotnet build S21-EXDataServer/src/MuServer.EXDataServer.csproj -c Release` + `src/bin/Release/net8.0/EXDataServer.Rewrite.dll` | 282 / 453 | 集成 +2 = `RunShopWalletCompensationAsync` 的 float 次序向量（2^24+1 / 1% = 16609444；123456789 / 10% = 111111120） |
| 2026-11-04 修复轮（EX-A10 + EX-M01..M08） | 同上入口；`--exds35` 用 `dotnet build Common/CrossServer.Tests/MuServer.CrossServer.Tests.csproj -c Release --artifacts-path build/exds-doc-check/artifacts` 重建后跑 | 282 / 479 | 集成 +26 = 新 `RunGapMatrixAsync` 分册（`IntegrationSelfTest.GapMatrix.cs`）：EX-A10 成功/拒绝两支、EX-M01 成员 -1 与队长双腿（成员槽通知 [8..11]=槽 State、节点不 unlink）、EX-M02 应答/快照/槽清/名册 DELETE/计数五支、EX-M03 两族包裹槽 + 连接存活、EX-M04 GBK 往返 + ASCII 不变、EX-M05 溢出价收养（864/0 + Deliver 审计、无 Reserve 行）、EX-M06 无结果集 0 / 语句失败 1；EX-M07/M08 无确定性向量（判据在代码注释）；EXDS35 全绿、构建 0 警告 0 错误 |
| 2026-11-05 部署连通+真 SQL 轮（EX-G13/G11） | 同上入口 + `--check-schema --config src/EXDataServer.ini`（空口令集成认证打真库）+ `dotnet build S21-EXDataServer/tools/LiveSql37/LiveSql37.csproj -c Release` 后跑其 exe（csproj 的 AssemblyName 伪装为 `MuServer.CrossServer.Tests`，入口在该名 exe） | **288** / **479** + SQL37 **55 checks** | 自测 +6 = `StartupRegressionSelfTest` T-13（缺省端点 localhost,1433、双空凭据集成认证串、显式凭据仍 SQL 认证、半凭据不静默降级）；`--check-schema` 加 `UX_EXDSShopWalletLedger_ReserveKey_Kind` 唯一索引检查后在部署库 PASSED；LiveSql37 装 000..003 全套 + 契约计数改动态（旧硬编码 16 表在 003 入契约后已陈旧——本轮首跑当场红），新增 003 真库检查组 11 条：唯一索引在、认领先占+单事务动钱、重放幂等、**8 路并发同键只动一次钱（EX-W01 真 SQL 仲裁）**、资不抵借失败连占位回滚+重试可再占、重复日志塌缩、恢复加载只看无 Settle/Refund 双生的 Reserve；构建 0 警告 0 错误 |
| 2026-11-06 真库故障注入轮（EX-W02 真库例形 + 杀进程复跑；EXDS 生产码零改动，改 `tools/LiveSql37`、`tools/verify_repair37.ps1` 与 GS 台架一处夹具自建（`IntegrationSelfTest.ShopPurchase.cs`，联动台账 §2.3 有账）） | 同 11-05 入口；新分支：`MuServer.CrossServer.Tests.dll <root> <ini> --crash-replay`（父进程拉起 phase1 → 等 crash-state.json → `Kill(entireProcessTree:true)` 真杀 → phase2 新进程对同一库审计+跑宿主恢复）；verify_repair37 补 `exds-build`/`gs-build`/`sql37-crash` 三阶段 | SQL37 **69 checks** + crash **12 checks** + verify 全套 13 阶段 PASSED | SQL37 +14 = EX-W02 失败腿（CHECK 毒化第二批五角星 ⇒ Failed、首批已落库行与 Gremory 行整批回滚、无 Deliver 标记残留、资金保持占用、调用层退款后买家 100 复原恰一条 Refund 行）+ 成功镜像腿（交付+标记+五角星/Gremory/WingCore 同批落库、卖家 Settle 入账买家不再动、R2/R3 之外开放预留归零）+ crash-replay 12 checks（双预留带钱过杀、Deliver 标记与货物过杀、`LoadOpenShopWalletReservesAsync` 判恰好一条 Delivered、宿主 `RecoverOpenShopWalletReservesAsync` 未交付退款 20+40=60 / 已交付入卖家净额 0+40=40、恰一条 Refund/Settle、恢复后零开放预留）；verify_repair37 全套首轮在 `gs-personal-shop` 判出 **GS 台架夹具缺陷**（recovery 目录枚举先于首写，全新 binx 输出目录必炸）并当场修复转绿，`missing-config` 预期 stderr 又暴露重定向终结缺陷（EAP 窗口修复）；证据 `build/exds-repair37/live-sql/`（result.json + crash-run.json + crash-state.json + 两 stdout 日志）；EXDS/GS/LiveSql37 构建均 0 警告 0 错误 |

**口径**：EX-W02 的失败分支是本实现**有意强于原生**——原版忽略 Pentagram/Wing 写失败、照发 864/0 成功；本实现整批回滚并回 `864/BuyFailed` + 买家退款。逐字节/逐分支对拍不能拿原生的「部分落库 + 成功」当基准。

**真 SQL 通道（11-05 定案，取代旧「本机 SQL 未起」口径）**：部署库 = **MUPAK 一键端自带便携 SQL 2014**（`MUPAK\WWNMP\SQL\MSSQL\Data\master.mdf`，SERVERPROPERTY 版本 `12.0.6024`，经一键端 `000.运行MSSQL数据库.bat → WWNMP\SQL\LiteSQL.exe` 拉起，11-05 实测 PID 296 sqlservr.exe 独立运行、0.0.0.0:1433 监听）——部署 ODBC DSN `MuOnline` 就指向 `localhost,1433`，与本轮改后的 EXDS ini 同一端点。死掉的 Windows 服务 `MSSQLSERVER`（`win32_exit_code 1067`，ERRORLOG 停在 2026-09-10 10:08:14 正常 shutdown，11-04 提权 `net start` 与 11-05 复核均未新增一行，System/Application 日志自 11-04 起零 SQL 事件）是**另一套无关的 2019 安装残迹**：ImagePath 指 `MSSQL15.MSSQLSERVER`（2019 目录），而注册表 `Instance Names\SQL` 把 `MSSQLSERVER` 映射到 `MSSQL12.MSSQLSERVER`（2014 布局）——目录/注册表错配的服务级损伤，与部署库、与 EXDS 轮均无关，不修不影响任何现用链路。G11 的「清空 ini → 真库自证」链已走通（`--check-schema` 真库 PASSED + LiveSql37 真库 55 checks）；EX-W01 并发半边（11-05，见历轮表）与 **EX-W02 失败腿 + 杀进程复跑（11-06，`--crash-replay`：真 TerminateProcess 整树杀后新进程跑宿主自身启动恢复，12 checks）** 均有真 SQL 证据（历轮表两行）；**仍开**：带真实 GS/客户端的全栈逐断点崩溃注入（卡在厂商客户端进不了世界，[联动台账 §2.5.1](../../文档/跨服联动缺陷台账_2026-10-26.md) L6 行现状在挡）、跨 GS 经济一致性。

EXDS 台架使用测试仓储，Cross 专项用真实协议/宿主；都不等于真 SQL 或厂商客户端。GS 商店和更广跨侧复跑查 [台架说明](../../Common/CrossServer.Tests/README.md)。`--check-schema` 读取显式配置并查询其目标库，不是安装脚本；verify_repair37 的 `-SqlConfig` 才启用 LiveSql37 隔离库测试，权限、范围见 [SQL 说明](../sql/README.md)。

## 五、文档职责

| 需要查阅 | 位置 |
|---|---|
| 当前接线、开放项与复跑 | 本文 |
| 字节合同、钱包状态机、原生地址、多赛季映射 | [协议与持久化手册](EXDataServer_协议与持久化手册.md) |
| 多季功能结构对比（S9.5/S12/S13/S16 × 重写，逐函数判定与 EX-M 证据） | [多季结构对比](EXDataServer_多季结构对比_2026-11-03.md) + [evidence/exds-multiseason-20261103](evidence/exds-multiseason-20261103/) |
| SQL 对象、升级、检查和隔离工具 | [SQL 说明](../sql/README.md) |
| 逐轮修复叙事与原文 | git 历史 / [整理记录](evidence/doc-cleanup-20261030/README.md)（修复归档与对照检查册 2026-10-31 重写轮退役） |

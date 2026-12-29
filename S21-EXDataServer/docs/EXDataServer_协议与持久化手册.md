# EXDataServer协议与持久化手册

2026-11-02复核。本文承载稳定字节合同、原生证据入口与实现偏离；当前未闭问题只查 [现状总账](EXDataServer_现状总账_2026-10-25.md)，已完成修复的现值见 [统一总账](EXDataServer_现状总账_2026-10-25.md)（逐轮原文在 git 历史）。本轮用stdio MCP复开S21脱壳库（4,414函数）及S20.2原生EXE（4,084函数），复查分派与关键组队分支；未把函数数当功能完成率。原始导出与样本SHA-256见 [本轮证据](evidence/repair35/audit-20261102.json)。

## 一、协议与证据速查

### 稳定约定

- EXDS 单监听 55981，20 个入站服务器槽；GS 与 Chat 主动连接。注册 word@56 为 0xFFFD 时识别 Chat；注册 ACK `C1 04 00 01`。EXDS 不主动拨号（但可在已建立连接上主动下发，无入站触发的去重帧形 11 种，如 0xA4/14、0x7C/20 广播、ChatServer 转发帧）。
- 外层 head 集 `{00,17,70,71,72,7C,A4,BF,E1}`；入站分母 `1+2+3+7+15+2+13=43`。0x61 是纯出向好友状态，不能算额外入站叶子。
- E1 内层为 `{60,62,63,64,65,66,70,71,72,73,74,A0,A2}`；剥壳时传递解析出的 head，不能把 C2 长度低字节当 head。
- A4 入站子码 `{00..07,11,12,13,15,16,17,18}`；08/14 属出向，不能作为入站缺口。A4/12 队伍键在请求 [4..7]，复制请求 [8..141] 至应答 [12..145]；不要从未初始化尾字节推导语义。A4/05 Accept@[12]、Silent@[14]，不可混用。**A4/08 出向 8B 的 `[4..7]` 是队长槽 `dword[21]` 的 32 位值**（`11620:363-372` 单次 4B store），不是请求 `[23]` 的名字尾 u16（2026-11-02 订正）。
- 商店广播 0x7C/20：branch@[5]、角色名@[6..15]、ShopName@[17..61]、Status@[62]、PayType@[63]、count@[64..67]；branch!=1 时仅 68B 头。购买 push 的重叠写点、空洞与 qword 位置以 `ExProtocol.Shop.cs` 和测试为准，禁止照旧版错偏移恢复。
- **25B 物品记录的两种编码不是同一个原版函数**（EX29-04，2026-10-30 结案，别再混用）：
  25B **DB 记录** = `FUN_140379720`（主码高位 `[7]`bit7 / `[9]`，序列号 `[3..6]` 大端，选项源 `[11..24]`，`[10]` 走 `TakesRec260`）；
  15B **客户端外观** = `sub_140392DA0`（主码高位 `[3]`bit7 / `[5]`，不写序列号，选项源 `[7..14]`，`[15..24]` 不写）。
  商店 800B 块里的 25 字节项、DS 存档 blob、`ItemDefinitionCatalog.ItemKey` 分类全部按**前者**；客户端回帧里的 15 字节外观按后者。C# 侧对应 `ItemRecordEncoder.Encode` 与 `ItemSlot.EncodeAppearance15`。
- 0x30 角色存帧里 Money 在**包内偏移 48**（`CharacterSaveProtocol.WriteI32/WriteU16` 收的是包内偏移、内部减 `DevsHeaderLength`）；物品 blob 起点仍是包内 104、步长 25。别再按「body 偏移 + 10」二次加头。
- **PartyRenewal 启动重载是原生死代码**（2026-10-31 IDA xref 实证，勿再当缺口）：`sub_140014F80`（全量重载 PartyRenewaInfo/MemberList 入内存 + 30 天过期清理 `sub_140014BB0` + 队员等级刷新 `sub_140015B50`）在 .text 内**零真实调用方**——本轮XrefsTo仅见`0x1429D5DA0`的RUNTIME_FUNCTION元数据，历史`0x14002E1A8/0x14002E1FC`亦属展开表，均非调用。故原生活路径里 PartyRenewalMemberList 的等级**只用 GS 帧带来的值**（`sub_14000E960`→`sub_140015D40` 直传），`SELECT MasterLevel FROM MasterSkillTree`（仅 `sub_140015B50` 调）从不执行；重写件不实现重载与 MasterLevel 叠加 = 与原生等价。
- 裸 `0x50` IP 授权是重写配套协议，不能宣称 S21 EXDS 原生有该发送器。ChatServerAddress 的原版全局写入源仍未证，当前配置是替身。
- 商店语境下 GS→客户端除商店帧外还会有**异步 C2 推送**（实例：`C2 00 21 13 01 …` 33B、`C2 00 49 12 …` 73B）。任何「下一帧必是目标帧」的读法都会假红，必须按 head/sub 关联取帧。
- **PayType/SellType 是同一枚举**：0=Zen、1=WCoinC、2=WCoinP、3=GoblinPoint、4=Ruud，>4 原版记 `error SellType Unk`。买家侧 GS 只预检 0（Zen，obj+216）与 4（Ruud，obj+224）（`sub_1402787C0:429-443`）；钱包 1/2/3 由 EXDS 对 `CashShopData` 校验。卖家入账 switch 在 `sub_14027C0E0:353-397`：0=Zen(+216)、1/2/3=同币种、4=Ruud(+224) 钳制 2e9。
- **钱包实现偏离**：原版扣款走买家GS→RuudShop/CashShop上游56B消息（`sub_1402E23F0`，+5=0xF9、三币+36..47）；本仓改为EXDS条件扣款/卖家入账/补偿台账。2026-10-31起资金移动与台账行是同一事务（`ApplyShopWalletMovementAsync`，详见§二），进程内失败补偿与重试已实现；本轮发现同键SQL竞态和交付标记窗口，见主账EX-W01/02；真库崩溃注入与杀进程复跑未做前，不宣称真库上"恰好一次"。SQL余额比较以bigint扩展防止int表达式溢出，不能据此推导跨语句原子性。
- **GS恢复日志分类**：五态WalletAuthoritative / RejectedNoDebit / ManualReviewRequired / PendingExdsDecision / ExpiredUndetermined，分类后改名并保留原文。WalletAuthoritative是基于捕获回包的分类，不是重新查询/校验EXDS台账或数据库终态。
- 次价生产链与配置Bot分流已接，原生Bot开店状态源及全经济/客户端验收仍待；现值同步见 [GS联动台账§9.1](../../文档/跨服联动缺陷台账_2026-10-26.md)。

### 商店上行映射

原版 GS→EXDS 商店上行为 C2；EXDS 接收端兼容 C1/C2 不代表两者字段可任意平移。请求来自可信服务端身份、库存和业务状态，不能把客户端帧换头直通。

| 来源 | EXDS sub | 长度 | 原版 GS 发送器 | 原版 EXDS handler |
|---|---|---:|---|---|
| CG/08 注册 | 00 | 264 | 14027A630 | 14001A140 |
| CG/09 撤回 | 01 | 48 | 140279DE0 | 14001AC90 |
| CG/0A、生命周期档案 | 02 | 96 | 14027A8A0 | 14001B660 |
| CG/05 普通购买 | 04 | 88 | 1402787C0 | 14001B940 |
| D5 触发的结算 | 05 | 120 | 14027C0E0 | 14001CA00 |
| D5 触发的槽释放 | 10 | 36 | 14027C0E0 | 14001D630 |
| CG/05 直接 Bot 分流 | 20 | 208 | 1402787C0 | 14001BF50 |

下行子码集合为 `{00,01,02,04,05,06,10,20,50}`。普通 D8 节点默认走 U4；U6 由原版节点 +136 字节分流，不是直接按 Open/PayType 推测。

### 原始证据入口

| 内容 | 位置 |
|---|---|
| S21 原版函数 | `ida_pseudo/EXDataServer_pseudo/shard_*.json`，主分派 140003FC0、好友分派 140005DB0；行号均指函数内伪码行 |
| S20.2 原版 | `S20 取证材料（未随仓分发）/EXDataServer/EXDataServer_recovered.c` |
| S12 / S13 | 本机 `E:/IGCN S21/Sources S12/DataServer/DataServer/` 的 EDSprotocol/Fprotocol；`E:/IGCN S21/emulador-muemu-s13/source-files/` 的 DS/GS 源码（库外） |
| 队伍键位与创建参数机器码 | [repair35 manifest](evidence/repair35/manifest.json)、[分派器](evidence/repair35/party-dispatch.asm)、[创建参数](evidence/repair35/party-create-callsite.asm)；提取脚本 `tools/recover_repair35_evidence.py` |
| 商店节点/原版 GS 分流 | [repair37 native evidence](evidence/repair37/native-evidence.json)、同目录 `.c`；提取脚本 `tools/recover_repair37_evidence.py` |
| 当前字段与持久化契约 | `src/ExProtocol*.cs`、`ExDataRepository.cs`、`ExSchemaContract.cs`；对端 `S21-GameServer/src/ExDataServerOuterProtocol.cs` |
| 25B/15B 物品编码分化（EX29-04） | `S20 取证材料（未随仓分发）/GameServer/GameServer_recovered.c` 的 `/* FUN_140379720 */`（DB25 写）、`/* FUN_140379B20 */`（DB25 读）、`sub_140392DA0`（15B 外观）；对齐在 `S21-GameServer/src/InventoryLedger.cs` |
| 商店结算串行化（EX29-01） | `S21-EXDataServer/src/EXDataServerHost.ShopGate.cs`；原版临界区 `ida_pseudo/EXDataServer_pseudo/shard_000.json` 键 `0x14001ca00` |
| 钱包币种与扣款（EX30-02） | 原版卖家 switch `ida_pseudo/GameServer_pseudo/shard_012.json` 键 `0x14027c0e0`（行 353-397）、买家预检 `0x1402787c0`（行 429-443）、DS 三币条件扣款参考 `S20 取证材料（未随仓分发）/DataServer/DataServer_recovered.c` `FUN_14001C500`；重写权威在 `S21-EXDataServer/src/EXDataServerHost.Wallet.cs` + `sql/003_shop_wallet_ledger.sql` |
| 恢复对账器（EX30-01） | GS `S21-GameServer/src/GameServerHost.ShopRecovery.cs`；EXDS 侧 `EXDataServerHost.Wallet.cs` 启动恢复/清扫 |
| Bot/次价生产者定位（次价与配置Bot已接；原生状态源仍缺） | `ida_pseudo/GameServer_pseudo/shard_012.json` 键 `0x1402787c0`（Bot 注册表 +136 与 208B 腿）、键 `0x1402756a0`（宝石计数）；卖家宝石入账 `sub_140275b20`（同 shard） |
| SQL 安装 | [SQL README](../sql/README.md)：按 000→001→002→003 应用，测试工具与部署库职责分开 |

原始反编译、反汇编、哈希、SQL、测试工具及日志保留；已删除的历史判决不再作为字段依据。注册/建店忽略 SQL 写返回值在原版也有相应路径，不能直接当重写新增缺陷。

### A4 族字节图（2026-11-03 复核轮闭证，锚点 = shard_000 / `.tmp_exds_gap/*.c`）

- **A4/03（`sub_1400111D0`，应答 `C1 44 A4 03` 68B）**：按请求名（帧 `[8..18]`）查 `WZ_GetPartyMatchingWaitList` → 行内 `LeaderName` → 在线角色表（`xmmword_141FDB8E0`，按 `+8` 名字匹配）读**队长表项 `+872`**。应答 `[4..7]`=帧 `[4..7]` 回显、`[8..11]`=结果（0 有行 / -1 无行）、`[12]`=**+872 字节**（跨 GS 队伍槽位状态字节，`sub_140008140` 成员交换同步维护、`%0x14` 即槽位 0..19；用户不在表 -1；无等待行 = 未初始化栈值，记主账 A/B 口径）、`[13..22]`=队长名、`[23]`=UsePassWord（列缺失 -1）、`[24]`=GensType；`[25]` 起 Title（40B），JoinType 在尾字节，中间未指定位原生部分未初始化。
- **A4/02 node dword[2] 门（`sub_1400127D0:108`）**：节点 `+8` 字段由 `sub_14000E960:47` 建队时清零（全库唯一写点）⇒ 门恒真，自动接受成功**恒走**「队长 44B（`[16]=2`、`[17]=0`）→ 申请人 44B（`[17]=1`）→ FB90 快照」。
- **EF/26 = `C1 2C A4 18`（44B）**：GS 构造 `sub_140265E50`（GameServer shard_011）——`[4..7]`=请求方索引 n26000、`[8..11]`=客户端帧 `[4..7]`、`[12..22]`=客户端请求名（≥3 字符门、`v5+24==3` 组队态门）、`[23..32]`=组队对象 `+142` 名、`[36..39]`=`+1924`+(i16)`+184`、`[40]`=`+1077` 位域（**「同意」字段源**）；EXDS A4/18 内联支（`140003FC0:325-355`）按 `[12..22]` 名字在在线表匹配后转发 44B（`[4..7]`=目标会话 word）到目标槽。**剩 GS 消费支→客户端映射待验**（归联动台账）。
- **头常量全表（复核算符）**：`C1 44 A4 02`(68) · `C1 0C A4 00`(12) · `C1 44 A4 03`(68) · `C1 2C A4 05`(44) · `C1 08 A4 08`(8) · `C1 94 A4 12`(148) · `C1 2C A4 18`(44)。

### 仍待取证

除主账业务缺口外，保留以下证据问题，未证项不算已确认缺陷：

- 原版 0x66 的 32B 短支收件人与 22B 邻接栈头；A4 大模板头和商店 D8 长度高字节的完整机器码写序。
- A4/07 哨兵；原版未初始化字节的其余点位（现值：127D0 无节点 44B `[4..7]`、A4/03 无等待行 `[12]/[23]/[24]` 两处已记主账 A/B 口径，不改码）；A4/02 应答 `[12]` 的值源（原生 `sub_140011620` 是 `UsePassWord` 列三态：初值 0 / 读到列 `atoi` / 缺列 `-1`；**2026-11-03 已按此改码**，见主账 EX-A07 —— 旧句「本实现写请求 `[45]`」作废；`[14..24]` 应为队长名，见 EX-A10）。A4/05 reject 侧发帧的覆盖**已于 2026-11-02 闭**（请求端→在线对端→删等待行→重推 A4/04，离线对端回 -1），只剩客户端显示面待对拍。
- 商店重建节点 +64 与 Status/ShopName/PayType 的对应、全部字段来源、部分扩展回填 helper 和 D7/D8 消费关系；Gremory 72B 与旧季帧的逐字段映射。
- 原版 DS/EXDS 对 PersonalShopRenewalList 的跨进程写序/锁约定；S13 注册握手和 S16 缺源职责。DDL 不同写法导致的过程“总数”不再引用。

## 二、钱包状态机与持久化边界

2026-11-02 订正（EX-W01/W02 实施轮）：下列顺序以当前代码为准（`ApplyShopWalletMovementAsync` 单连接单事务 + 「台账先占」；交付与 Deliver 标记同事务）。

| 路径 | 当前代码顺序 | 证据与限制 |
|---|---|---|
| 预留 | 构建reservation→**台账先占（plain INSERT，UX 唯一索引仲裁）**→条件扣款（同一事务）→提交后才加入内存reservation | `Wallet.cs` DebitBuyerForShopPurchaseAsync；`ExDataRepository.ApplyShopWalletMovementAsync`。占位成功而扣款失败会连占位一起回滚，重试可再占；并发第二个事务在唯一索引上阻塞到先者提交后得到 2601/2627，按「已应用」幂等返回**不再动第二次钱**。台架注入失败证明无半行；真库交错未复跑 |
| 成功结算 | 按店门内 **claim 预留（原地打 `InFlight`，不摘表）→ 交付物品 + Deliver 标记同一事务 → 卖家净额入账 + Settle 行（同一事务）→ 回包 → 重置货架块** | `Shop.cs` HandleShopSettleAsync；`ExDataRepository.DeliverShopPurchaseAsync`。交付集合（PentagramJewel / WingCoreItem / GremoryCase）与 Deliver 行共用一连接一事务，任一失败整批回滚→**原路退买家 + 回 `864/BuyFailed`**（原版忽略失败仍回成功，本栈有意强于原生，见主账 §四 口径）。收养失败（重启后二次扣款被拒）仍按原版交物并写 `A` 前缀 Deliver 审计行 |
| 卖家入账 | `SettleWalletCoreAsync`：ApplyShopWalletMovementAsync(按NetPrice构建creditPlan)单事务 | `Wallet.cs` SettleWalletCoreAsync（原 CompleteShopWalletSettlementAsync 已拆：认领在 `ClaimShopWalletReservationAsync`、Deliver 在交付事务里）。入账false不写Settle、保留SettlePending（并清 `InFlight`）由扫描重试，台账不再出现无资金移动的Settle行。非零佣金已按net入账 |
| 运行退款 | TryRemove→退余额+写Refund（同一事务）→成功才释放SlotInUse | RefundShopReservationAsync；退款false把预留放回内存标RefundPending（并清 `InFlight`）、不写Refund行，该行即退款成功证明（行与资金同事务） |
| 超时扫描 | 每30秒遍历内存：**`InFlight`（结算已认领）一律跳过**；SettlePending先重试入账（不涉店态不取门）；RefundPending或超10分钟者先取该店ShopGate门→claim→退款→释放槽 | SweepExpiredShopWalletReservesAsync；与0x7C/04、0x7C/05同域。台架矢量已按「先认领」改写：已认领的预留对扫描**不可见**（既不退款也不阻塞扫描） |
| 启动恢复 | 查Reserve且无Settle/Refund→带Deliver行的改走卖家入账+Settle（同一事务）；其余退余额+Refund（同一事务）；失败保留行下次启动重试 | RecoverOpenShopWalletReservesAsync；Delivered由LoadOpenShopWalletReservesAsync的EXISTS子查询回传。交付与标记同事务后「已交付却没有 Deliver 行」不再由本栈产生，恢复口径因此不再有该错分类 |

实现定位：[Wallet.cs](../src/EXDataServerHost.Wallet.cs)、[仓储](../src/ExDataRepository.cs)、[结算](../src/EXDataServerHost.Shop.cs)、[003表定义](../sql/003_shop_wallet_ledger.sql)。台账写入改为 plain INSERT（`WalletLedgerClaimText`），(ReserveKey,Kind) 由003唯一索引 `UX_EXDSShopWalletLedger_ReserveKey_Kind` 仲裁（应用时先按Id去重历史行）；重复键（2601/2627）在资金移动路径与 `RecordShopWalletLedgerAsync` 都按「已记账」处理。真库交错已验（2026-11-05 LiveSql37 真 SQL：8 路并发同键只动一次钱、失败连占位回滚+重试可再占；真库 = MUPAK 便携 SQL 2014 `localhost,1433`，连接走 G13② 集成认证）；**2026-11-06 起交付失败腿与杀进程复跑也有真 SQL 证据**（LiveSql37 主套件 55→69 checks：CHECK 约束毒化交付事务 ⇒ 先落库行/Deliver 标记整批回滚、调用层退款复原买家；`--crash-replay` 三段式：真 TerminateProcess 整树杀后新进程跑宿主自身 `RecoverOpenShopWalletReservesAsync`，未交付预留退款、已交付预留入卖家净额，12 checks 全绿）；**厂商客户端对拍与带真实 GS 的全栈逐断点注入仍待验**（厂商客户端进不了世界，见联动台账 §2.5.1）。修复前的 SQL 临时表复现见 [证据](evidence/repair37/sql-race-20261102.json)。

ShopGate的原生对照锚点仍为`0x14001CA00`：函数内145行进入临界区、468重置块、484回864B、485离开。当前按owner精确大小写键持有异步租约，覆盖普通0x7C handler和档案合成调用；钱包sweep已按同键取门（2026-10-31），但不等于SQL事务。

SQL安装、对象检查范围、配置和隔离SQL工具区别查 [SQL说明](../sql/README.md)。默认零佣金用例不能证明非零佣金金额正确；内存仓储的TCP台架不能证明SqlClient多语句在进程崩溃时原子提交。

## 三、多赛季职责与证据边界

职责族已覆盖，分支仍有缺口：S20.2 `11670→12820` 与S21 `11620→127D0` 均实现自动接受，**2026-11-02 起重写件已按同一分支补上**（`AutoAcceptPartyJoinAsync`，AcceptType==1 → 入队/双端 44B/快照，不插等待行）；A4/05 的 -4/-2 门、拒绝复推、Flag13 建队与 A4/08 值源同轮补齐。外层/E1分派集合本轮复核相同；不得用整族已接否定具体分支缺陷，仍待证的字段见主账「保留的功能与验证缺口」。

| 职责 | S12 | S13 | S20.2 / S21 |
|---|---|---|---|
| 注册、好友、邮件、聊天桥 | DataServer 内 EDSprotocol/Fprotocol，未采用 S21 式 E1 隧道（好友内层 `{60..66,70..74,A0}`，房间邀请在 0x74） | DS/Chat 分担，无独立 EXDS 工程 | 独立 EXDS，好友/邮件走 E1 |
| 个人商店 | GS 本地，未定位同款 DS 续期腿 | DS 0x25 旧店 | EXDS 0x7C 会话族，另有 DS 持久腿 |
| 组队匹配 | EDS 0xA4，创建过程 21 参数 | DS 0x29 | EXDS 0xA4，创建过程 13 参数；等待过程 S21 为 7 参数 |
| 交接、外层在离线、MuHelperPlus | 无同形完整面 | 无同形完整面 | 以 S20.2/S21 原版分支及 GS 调用为准 |
| 公会、联盟、Gens 等旧 EDS 职责 | EDS 有承载（含 0xA3 公会匹配九子码 `{00..08}`） | 多在 DS | 不属于 S21 EXDS 外层，转对应服务核对 |

比较按职责与进程，不按裸码号。旧季 WZ_/IGC_ 名称先按业务归一；21→13 参数收缩是原版演进，不应照旧季补回。S9.5 只有 DDL、S16 缺同职责源码，均不能称已完成可执行对拍；OpenMU 只作职责参照。房间邀请三季都用0x74：S12直接走DS的EDS协议（`EDSprotocol.cpp:441–443,3053`，**无E1隧道**），S20.2/S21则走E1/0x74（`006CB0`），**没有一季有独立 0x67**——S20 重写件的 `case 0x67` 是自创接线，勿当原生对齐依据。

`_三季逐函数对比/` 的"三季"是 S21↔S12↔S13；其中 S20/S21 行是两套重写源码的历史函数分类。该表未随后续修复重算，函数数与旧"有差"数不作为当前功能完成率或待修数。S20 重写件（`S20-EXDataServer/`）仅注册+好友/邮件骨架，商店/组队/钱包/备忘录族（E1 `{70..74,A0,A2}`）均未接；S20.2 原版本身已具个人商店/CashShop/PentagramJewel/MuHelperPlus 全族，S21 EXDS 是演进不是新增面。

★ **2026-11-03 多季结构对比轮**（273 函数逐函数判定，分面明细与证据见 [多季结构对比](EXDataServer_多季结构对比_2026-11-03.md)）：F1 好友/邮件/聊天桥——S9.5/S12 全套挂 ExDS 端口（裸头直达、50 槽名册、SQL 面与 S21 原生几乎相同），S13 的 0xE1 隧道在但聊天室桥整段缺失（DB 直查型），S16 好友在 GS 侧直连 SQL；F2 接入/注册——S9.5/S12 把端口当「注册+公会/组聊/信件总线」且 IP 名单只写不读，S13 与 S21 原生同构度最高（纯内存上下线表），主侧九路 case 逐路复刻；F3 组队匹配——**四季都有落点**（S9.5/S12 的 0xA4 十子码逐字节同块，S13 是族头 0x29 纯内存重实现），S21 在 S9.5 同源帧布局上加容差门、-4 双腿、0x13~0x18 五子码与 PartyRenewa 两表；F4 个人商店与钱包——旧三季 DS 无跨服个人商店（只有 GS 本地价格腿），钱包近域表亲（InGameShop 族 / 0x18 CashShop 族）同用 `CashShopData` 三列，钱包状态机为全血统新增（EX-W01/W02 有意偏离）；F5 配置/日志/SQL——主侧键集是原生四键 ini 的超集扩展，日志同「按日分类文件」血统（重写缺日切），`sql/000..003` 与原生 S21 包一一对应（003 为重写伴生）。对旧季全部为世代演进；本轮新登主侧实差 **EX-M01..M08** 见 [现状总账](EXDataServer_现状总账_2026-10-25.md) §二。

原始源码核对锚点：S12 `E:/IGCN S21/Sources S12/DataServer/DataServer/EDSprotocol.cpp:486–509` 为A4分派，`:4591–4596` 创建调用实传21参；S13 `E:/IGCN S21/emulador-muemu-s13/source-files/DataServer/DataServer/DataServerProtocol.cpp:400–428` 为0x29匹配分派，同行目录 `PersonalShop.cpp:38,72–105` 读写PShopItemValue。S20.2创建 `0147C0` 的WZ过程实传13参；S21同职责在`014770`，不能跨版本照搬地址。

# DS-G3 · 文本编码面系统审计

> Lane G3 / S21 DataServer 功能面对照。只读源码审计，未改动任何源文件。判定枚举：真缺口 / 潜在缺口 / 不应改 / 证据不足。
> 方向定义：读 = 请求帧字节→.NET string；写 = .NET string→回帧/ODBC 参数字节；回帧 = 直接写入 DEVS 响应帧。

## 一、结论与计数

- 主侧编码站点实测（含 SelfTest 与注释行）：`Encoding.ASCII.GetString` **45** 处、`Encoding.ASCII.GetBytes` **46** 处、`GetEncoding("GBK")` **26** 处。
  - 剥离 SelfTest/IntegrationSelfTest 桩（GetString 8、GetBytes 25）后，**生产 ASCII 站点 = 37 读 + 21 写 = 58 处**。
- 生产站点判定：**真缺口 P1 = 42**、**潜在缺口 P2 = 5**、**不应改（二进制/blob/协议常量/纯 ASCII）= 11**。P1 中 1 处（`CDeathRecordsHandler.cs:305 WriteName`）为手写逐字符 ASCII 钳位（`c<0x80?(byte)c:(byte)'?'`），不计入 45/46 grep 计数，属同类根因，单列。
- **系统级根因（改一处覆盖多站）**：
  1. `LoginChainUtil::ReadStr`（`CLoginChainHandlers.cs:42-46`，ASCII）——被 10+ handler 读 account/charName/guild 到 ODBC VarChar（`CLoginChainHandlers.cs:362/363/593/594/668/669/785/786/799/814/815/854/855`、`CGsWriteHandlers.cs:43/44/98/150/151`、`CGremoryCaseAddItemHandler.cs:46/47`、`CBombHuntSetSaveHandler.cs:36/37`、`CMuunInventorySaveHandler.cs:36`、`CMuHelperPlusSaveHandler.cs:38/39`）。GBK 中文账号/角色名 → `?` → SQL 匹配/落库双侧失效。
  2. `DataProtocol.ReadFixedString/WriteFixedString`（`DataProtocol.cs:112/118`）——serverName（`DataProtocol.cs:43`，GBK 真文本，见 `RegistrationHandler.cs:16` "神罚一区"）。
  3. `CRestoreOfflineListHandler.WriteFixed`（`:193`）——G1 已坐实。
- **正确先例已存在且 widespread**：`CharacterCore.ReadStr`（`CharacterCore.cs:16-23`，GBK）已被 CBanChatPostHandler/CBlockChatHandler/CArcaBattleF8/CBattleCoreE7 读侧等大量使用；写侧 `CCharacterListHandler.cs:252/261`、`CCharacterCreateHandler.cs:45`、`CCharacterDeleteHandler.cs:41`、`CChaosCastleFinalHandler.cs:84`、`CArcaBattleF8Handlers.cs:100`、`CBattleCoreE7Handler.cs:407`、`CSiege80/81/Misc/80Handlers2`、`CFamily0FHandlers.cs:37/54/96`、`RegistrationHandler.cs:125` 均直连 GBK。
- **形态漂移结论**：26 处 GBK **未覆盖全部真文本**。同一语义（读角色名）存在两套 helper——GBK 的 `CharacterCore.ReadStr` 与 ASCII 的 `LoginChainUtil.ReadStr`（同名、同签名、异编码），后者仍是缺口。这与反作弊开关那节记录的"同类问题散落多形态"一致。

## 二、受影响 site 表（真文本面）

| file:line | handler | 字段 | 方向 | 判定 | 后果 | 严重度 | 原版/旧季证据 |
|---|---|---|---|---|---|---|---|
| DataProtocol.cs:112 | ReadFixedString(helper) | ServerName | 读 | 真缺口 | serverName 匹配/展示 GBK→? | P1 | RegistrationHandler.cs:16 GBK；S13 DataServerProtocol.cpp:872 '%s' 原始字节 |
| DataProtocol.cs:118 | WriteFixedString(helper) | ServerName | 写 | 真缺口 | 与读对称，写帧/参数变 ? | P1 | 同上；写侧先例 CCharacterListHandler.cs:252 |
| CLoginChainHandlers.cs:46 | LoginChainUtil::ReadStr(helper) | account/name/guild | 读 | 真缺口(根) | 10+ handler SQL 匹配/落库失效 | P1 | sub_140008130/13D90 等原始 char[] 绑定；S12 DSprotocol.cpp:53 memcpy 原字节 |
| CAccountLockoutHandler.cs:46 | 0xFD/0x11 | Account | 读 | 真缺口 | INSERT Account 落库变 ?；WHERE 用 AccountIndex 故读侧不致命但落库坏 | P1 | sub_140008130 AccountID 原始绑定 |
| CAccountLockoutHandler.cs:83 | 0xFD/0x10 | Account 前2B | 回帧 | 真缺口 | 回帧 [12..13] hex 变 3f3f | P1 | 原版回帧取原始 account 字节 |
| CAMSDataHandler.cs:34 | 0xF8 | Account | 读 | 真缺口 | WHERE Account=? GBK→? 无行 | P1 | 0xF8 SELECT Data FROM AMSData WHERE Account=? |
| CBattleCoreHandler.cs:47/48 | 0xE7/00 | Account,Name | 读 | 真缺口 | EXEC BattleCoreGetUserInfo 传 ? | P1 | SP 以 %s 原始绑定 |
| CBattleCoreHandler.cs:73/74 | 0xE7/01 | Account,Name | 读 | 真缺口 | EXEC BattleCoreJoinUser 传 ? | P1 | 同上 |
| CBattleCoreE7Handler.cs:405 | 0xE7/07 | Account | 回帧 | 真缺口 | 回帧 [16..26] account 变 ? | P1 | 同文件 :407 RealName 已用 GBK(对照即证漂移) |
| CCashShop0FHandler.cs:37 | 0x0F | AccountID | 读 | 真缺口 | WHERE AccountID=? 无行 | P1 | sub_140013D90 原始绑定 |
| CCashShop18Handler.cs:35/47/122 | 0x18/00,01 | AccountID | 读 | 真缺口 | WHERE AccountID=? 无行 | P1 | sub_140013D90 |
| CCashShop18Handler.cs:253 | 0x18/03 | GiftName | 回帧 | 真缺口 | 礼包名 GBK→? | P1 | 行88B GiftName@33 strncpy 原字节 |
| CCashShop18Handler.cs:258 | 0x18/03 | GiftText | 回帧 | 真缺口 | 礼包文案 GBK→? | P1 | 行88B GiftText@44 |
| CCustomRewardHandler.cs:33 | 0x??/.. | Account | 读 | 真缺口 | WHERE Account=? / INSERT 落库 | P1 | sub_14004F360 族原始绑定 |
| CCustomRewardHandler.cs:34 | .. | Name | 读 | 真缺口 | INSERT Name 落库 ? | P1 | 同上 |
| CDeathPenaltyEXPRecoveryHandler.cs:41 | 0xFD/F2 | Account | 读 | 真缺口 | INSERT Account 落库 ?（UPDATE 走 CharacterIndex 不受影响） | P1 | DeathExpRecovery 原始绑定 |
| CDeathPenaltyEXPRecoveryHandler.cs:42 | 0xFD/F2 | Name | 读 | 真缺口 | INSERT Name 落库 ? | P1 | 同上 |
| CEventEntryLimitHandler.cs:239 | 0xEC/01 | Name | 读 | 真缺口 | SaveRequest.Name 落库 ? | P1 | sub_140045650 原始 char[11] |
| CEventInventoryHandler.cs:37 | 0xE8/.. | oldName | 读 | 真缺口 | WHERE Name=? 迁移无行 | P1 | 事件背包按名迁移，原始绑定 |
| CEventInventoryHandler.cs:38 | 0xE8/.. | newName | 读 | 真缺口 | SET Name=? 落库 ? | P1 | 同上 |
| CMuRummyMngHandler.cs:35 | 0x?? | Name | 读 | 真缺口 | WHERE/落库 Name ? | P1 | 原始 char[] |
| CWebBankHandler.cs:42 | 0x05/06 | Account | 读 | 真缺口 | WHERE Account ? | P1 | 原始绑定 |
| CLuckyCoinHandler.cs:200 | 0x1A/30,31 | AccountID | 读 | 真缺口 | WHERE AccountID ? | P1 | 原始绑定 |
| CItemCompensationLevelHandler.cs:45 | 0xFD/56 | Account | 读 | 真缺口 | INSERT Account 落库 ? | P1 | sub_14004F360 |
| CItemCompensationLevelHandler.cs:46 | 0xFD/56 | Name | 读 | 真缺口 | INSERT Name 落库 ? | P1 | sub_14004F360 |
| CAbilityEnhancementCoreHandler.cs:140 | AsciiZ(helper)→Account/Name | Account,Name | 读 | 真缺口 | INSERT account/name 落库 ?（Inventory 为 blob 见 §三） | P1 | sub_14004F3D0 族 |
| CQuestExpHandler.cs:199 | ReadName→CHAR_NAME | Name | 读 | 真缺口 | WHERE CHAR_NAME=? 无行 | P1 | T_QUEST_EXP_INFO 原始绑定 |
| CHelperHandler.cs:227 | ReadName→Account/Name | Account,Name | 读 | 真缺口 | WHERE Account=? AND Name=? 无行 | P1 | OfflineHelper 原始绑定 |
| CMultiPostListHandler.cs:234 | ReadName→name | Name | 读 | 真缺口 | WHERE name=? 无行 | P1 | MultiPostList sub_14005A350 |
| CPentagramSystemHandler.cs:528 | ReadCString→Account/Name | Account,Name | 读 | 真缺口 | WHERE Account=? AND Name=? 无行 | P1 | PentagramJewel 原始绑定 |
| CDeathRecordsHandler.cs:320 | ReadName→killer/victim | Name | 读 | 真缺口 | 死亡记录按名匹配/落库 ? | P1 | 原始 char[] |
| CDeathRecordsHandler.cs:285 | Text()→DB列 | 名类列 | 读 | 真缺口 | DB 名字列 byte[]→ASCII→? | P1 | 原 memcpy 列字节 |
| CDeathRecordsHandler.cs:305 | WriteName()→回帧 | 名 | 回帧 | 真缺口 | 手写 `c<0x80?c:'?'`，GBK→?（grep 未计） | P1 | 原 strncpy 原字节 |
| CBlockChatHandler.cs:104 | 0xE9/00 | BlockName | 回帧 | 真缺口 | varchar→string→ASCII.GetBytes→? | P1 | sub_140013800 原始绑定；对照 CharacterCore.ReadStr GBK |
| CFinalGapHandlers.cs:187 | 0xF8 guild union | GUILD_NAME | 回帧 | 真缺口 | 公会名 GBK→? | P1 | WZ_CS_GetCsGuildUnionInfo；先例 CSiege80Handlers.cs:406 GBK |
| CRestoreItemBatchHandler.cs:167 | Write11→回帧 | account/name | 回帧 | 真缺口 | :166 已 GbkInit.Ensure() 却用 ASCII.GetBytes（半迁移残留） | P1 | 原版 strncpy 原字节 |
| CRestoreOfflineListHandler.cs:193 | 0xFE BuildFrame | Account,Name | 回帧 | 真缺口(G1坐实) | 离线恢复列表按名匹配失效 | P1 | ds_all_functions.c:66405/66425/66597-66602 strncpy 原字节 |
| RegistrationPushFrames.cs:91 | 0x05/01 | Account hex前缀 | 回帧 | 真缺口 | 内层 ASCII.GetBytes(account)→?→hex 变 3f3f | P1 | 实测 "d8 59..calib01" 为原字节 hex |

### LoginChainUtil::ReadStr 消费者群（同属 P1，随根因修复）
`CGsWriteHandlers.cs:43/44/98/150/151`、`CGremoryCaseAddItemHandler.cs:46/47`、`CBombHuntSetSaveHandler.cs:36/37`、`CMuunInventorySaveHandler.cs:36`、`CMuHelperPlusSaveHandler.cs:38/39`、`CLoginChainHandlers.cs:133/245/362/363/593/594/668/669/785/786/799/814/815/854/855`——全部读 account/charName/guild 送 SQL。计为 1 个根因项（:46），不重复计数。

### 潜在缺口 P2（表含 Name 列的通用行打包器 / DB 文本列；byte[] 直通支不受影响）
| file:line | handler | 字段 | 方向 | 判定 | 说明 |
|---|---|---|---|---|---|
| CSiegeInfoHandlers.cs:107 | SELECT * 行打包 | 含名字列时 | 回帧 | 潜在缺口 | `as byte[] ?? ASCII.GetBytes` — varbinary 直通对；varchar 名走 ASCII 支→? |
| CWossPvPHandler.cs:203 | SELECT * WossPvPRegistrationInfo | 含 Name | 回帧 | 潜在缺口 | 同表含 Name(:112) |
| CLoginChainHandlers.cs:694 | SELECT * 行打包 | 混合 | 回帧 | 潜在缺口 | 同上模式 |
| CMultiPostListHandler.cs:225 | ReadTextByOrdinal | List1-5 内容 | 读 | 潜在缺口 | 邮贴正文若为文本列 |
| CQuestExpHandler.cs:191 | Text() | 文本列 | 读 | 潜在缺口 | 仅当列含玩家文本 |

## 三、不应改的 site 清单（含理由）

| file:line | 字段 | 理由 |
|---|---|---|
| CAccountLockoutHandler.cs:47 | LastAddress | IP 字符串，纯 ASCII，无 GBK |
| CAccountLockoutHandler.cs:48 | HWID | hex/机器码串，纯 ASCII |
| COptionDataHandler.cs:71 | skillKey | hex 串/varbinary 列，ASCII 支即原字节，非玩家文本 |
| CWingCoreHandler.cs:72 | itemInfo | 物品 blob（varbinary），byte[] 直通；else 为数值/hex |
| CPersonalShopHandler.cs:132 | Items 144B | 物品槽 blob，二进制直通 |
| CArtifactSystemHandler.cs:57 | itemInfo | 物品 blob，二进制直通 |
| CPentagramSystemHandler.cs:666 | ToInt64 | atoi 语义取整，源列数值/hex，非文本 |
| LabyrinthRewardClaim.cs:142 | rewardDate | `yyyy-MM-dd` 日期串，纯 ASCII |
| CQuestExpHandler.cs:174 / CHelperHandler.cs:215 / CMultiPostListHandler.cs:212 | blob/数值列 | `is byte[]` 直通为原字节；else 仅数值/hex |
| CAbilityEnhancementCoreHandler.cs:55 | Inventory | `Array.Copy(b,48,..)` 原字节 blob，未过编码（不在 grep 集内，列此佐证不改） |
| SelfTest.* / IntegrationSelfTest.cs（GetString 8 + GetBytes 25） | 测试桩/夹具 | 断言与造帧用 ASCII 合理（用例数据皆 ASCII），非生产路径 |

> 说明：`is byte[] bytes ? bytes : ASCII.GetBytes(...)` 与 `row.GetValue(i) as byte[] ?? ASCII.GetBytes(...)` 这类打包器，主支是二进制原字节直通（正确，不改）；仅当源列实为 GBK 文本时 else 支才出问题——按表二标为潜在缺口者，改法是把 else 支换成 GBK 或保持 varbinary 前提。

## 四、统一修法与风险

1. **改共享 helper（最高杠杆，先做）**：
   - `LoginChainUtil::ReadStr`（CLoginChainHandlers.cs:46）→ `Encoding.GetEncoding("GBK").GetString(...)`，与 `CharacterCore.ReadStr` 对齐；调用点无需改。
   - `DataProtocol.ReadFixedString`(:112)/`WriteFixedString`(:118) → GBK。
   - `CRestoreOfflineListHandler.WriteFixed`(:193) → GBK.GetBytes 或直接从 DB 列取原始字节回帧（G1 建议）。
   - `CDeathRecordsHandler.Text/ReadName/WriteName`、`CQuestExp/CHelper/CMultiPostList/PentagramSystem` 各自的 `ReadName`/`ReadCString`/`AsciiZ` 私有 helper → 统一改 GBK。
2. **inline 站点**（表二未走 helper 的）：读侧 `Encoding.ASCII.GetString(b,off,len)` 上 account/name/guild/gift/serverName → 换 `CharacterCore.ReadStr`（自带 GbkInit）；写/回帧侧 `Encoding.ASCII.GetBytes` → `Encoding.GetEncoding("GBK").GetBytes`（照抄 :407/:100/:252 先例）。
3. **ODBC 参数**：读侧修好后，`OdbcParameter(VarChar){Value=account}` 携带正确 .NET string，驱动按 GBK 代码页绑定即可；**注意列排序规则**：GBK 中文比较需目标列为 Chinese_PRC_CI_AS（或对应 collation），否则匹配仍可能因大小写/宽度失败——这是编码之外的既有约束，不在本次改。半迁移残留（`CRestoreItemBatchHandler.cs:166` 已有 `GbkInit.Ensure()`）：确保所有 GBK 站点前先 `GbkInit.Ensure()`（.NET Core 默认无 936 代码页）。
4. **风险**：GBK 是 ASCII 前向兼容（字节<0x80 解码/编码结果与 ASCII 一致），故对纯 ASCII 字段（IP/HWID/hex/日期/数值）改 GBK **无回归**；唯一真风险是把**二进制 blob 误当文本**走 GetString(GBK)→可能抛 `DecoderFallbackException` 或产 mojibake。因此 **blob 类（§三）必须保持 byte[] 直通，不得改 GBK**。修法务必按"字段类别"逐点改，不要全局替换 ASCII→GBK。

## 五、回归测试建议（中文账号/角色名）

统一注入含 GBK 双字节的账号（如 `神罚一区`）与角色名（如 `张三`）贯穿以下链路，每步断言帧/库字节为原 GBK 而非 0x3F：
1. **建号** CCharacterCreate（先例已 GBK，作对照基线）。
2. **选角/角色列表** 0x34/0x30（CCharacterList GBK 基线）。
3. **0x4B 账号快照**（CBattleCoreE7Handler：验证 :405 account 回帧修复后 [16..26] 与 :407 RealName 一致为 GBK）。
4. **0x04/0x30 存档** → **仓库** 0x05（RegistrationPushFrames:91 验证 account-hex 为原字节 hex）。
5. **0xFE 离线恢复列表**（CRestoreOfflineListHandler:193，G1 用例：中文名须能在 GS 侧按名匹配）。
6. **0xFD 族**：0xFD/56 补偿 INSERT（CItemCompensationLevel:45/46）、0xFD/F2 死亡恢复 INSERT（:41/42）、0xFD/11 锁定 INSERT+回帧（CAccountLockout:46/83）、0xF8 AMS（CAMSDataHandler:34）、0x0F/0x18 商店（CCashShop0F/18，含 GiftName/GiftText 回帧 :253/258）、0xE9 禁言列表 BlockName（:104）、0xE8 事件背包改名迁移（CEventInventory:37/38）。
7. **0xE7 BattleCore**（CBattleCoreHandler:47/48/73/74 SP 参数）、0xEC 事件入场（:239）、0x26/0x27 离线助手（CHelperHandler:227）、0x22 MultiPost（:234）、T_QUEST（CQuestExpHandler:199）、Pentagram（:528）、0xF8 公会联盟名（CFinalGapHandlers:187）。
8. **登录链**（各 LoginChainUtil::ReadStr 消费 handler：GsWrite / GremoryCaseAddItem / BombHunt / MuunInventory / MuHelperPlus）。
断言方式：帧 hex 比对 + `SELECT CAST(col AS VARBINARY)` 比对库内字节，确保无 0x3F 串扰。

## 六、证据不足

- **ODBC 驱动/连接代码页**：判定各读侧 SQL 匹配是否实际失效，取决于 SQL Server 列 collation 与 ODBC 连接 ANSI 代码页配置；本仓未见连接串代码页设置。改法方向不变（ASCII 一定错），但"某些 ASCII 读在纯 ASCII 库环境下恰好等同 GBK"这一缓解程度无法量化。
- **潜在缺口 P2 的列类型**：CSiegeInfoHandlers:107 / CWossPvPHandler:203 / CLoginChainHandlers:694 为 `SELECT *` 通用行打包，需逐表列清单确认是否含 varchar 名字列方能定 P1/P2；本轮按"含名则坏、blob 支不变"保守记 P2。
- **CMuRummyMngHandler:35 / CWebBankHandler:42 / CLuckyCoinHandler:200** 已确认读的是 name/account 且下游走 SQL，但未逐帧取原版对应 sub_ 行号（沿用 S12/S13 原始 char[] 绑定 + 本文件 IDA 注释作证据强度中等）。
- **RegistrationPushFrames:91 的 "hex 前缀" 语义**：原版为何送 account 的 hex 文本而非原字节，仅凭帧实测推断，未见 ds_all_functions 精确行号锚定。

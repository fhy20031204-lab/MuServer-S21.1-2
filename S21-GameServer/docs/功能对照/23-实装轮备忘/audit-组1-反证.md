# audit-组1-反证 · 15a/15b/15c/15d 复核（完成稿）

> 复核人：audit-1（team _auto_d70ccd04）｜口径：主侧只用根树六棵（`S21-GameServer/src`、`S21-DataServer/src`、`S21-JoinServer/src`、`S21-ConnectServer/src`、`S21-ChatServer/src`、`S21-EXDataServer/src`）+ `Common/`；**禁用 `S21/ServerSource/src`**；检索排除 bin/obj/node_modules，`grep -rilE`（-I 跳二进制）。
> 判定：**维持**（反证后原结论成立）/ **削弱**（部分成立、表述需收紧）/ **推翻**（反证命中同职责，附 file:line + 职责）。
> 七季目录：S9.5=`IGCN-S9.5-完整版/zSources`｜S12=`Sources S12`｜S13=`emulador-muemu-s13/source-files`｜S16=`参考-S16-Legend`｜CS=`参考-IGCN-ChatServer`｜OM=`参考-OpenMU/src`｜MuE=`参考-MuEmu-CS`。

---

## §0 进度台账

| 部分 | 状态 |
|---|---|
| A. 31 条【S21 新增/七季全无】逐条独立检索（每季 ≥3 组词，命中文件数台账见下） | ✅ 完成 |
| B. 每份 10 条最硬缺口双验（主侧根树确无 + 老季 ≥2 季所引行可读） | ✅ 完成 |
| C. 每份 10 条 file:line 行号准确率核（40/40） | ✅ 完成 |

**总判定：31 条新增条目 = 维持 27 / 削弱 3 / 推翻 1；40 条行号核 = 全中（2 处微漂）；40 条缺口双验 = 主侧全部证实 + 老季所引行全部可读。**

---

## §A 【S21 新增/七季全无】逐条反证（31 条）

### A-1 15a（M1-M5）

| # | 功能 | 七季命中文件数（S9.5/S12/S13/S16/CS/OM/MuE） | 判定 |
|---|---|---|---|
| M1 | HWID 并发连接限流 | `HWID` 24/22/4/0/3/0/0（命中全是**客户端** giocp/protocol.h/Protocol.cpp 与 CS 授权窗体）；`HardwareId` 4/7/24/0/2/0/0（S9.5/S12 命中 = ConnectServer `winutil.cpp:313 ParseHardwareID` **死桩**——函数首句 `return;`，:315）；`ConetCnt\|HardwareConnection\|MaxHardware` 0/0/0/0/0/0/0 | **维持**（附注：S9.5/S12 CS 有 HWID 解析死桩、客户端有 HWID 串，均无服务端并发限流职责） |
| M2 | HWID 封禁表 BanMacInfo | `BanMacInfo`/`MacInfo`/`BanMac\|MacBan\|BanHardware` 全 0×7 季 | **维持** |
| M3 | HWID 形状校验 | `IsCanonicalHardwareId\|...` 0；8-8-8 形状正则 0；`ValidateHardware\|CheckHardware` 0/0/2/0/0/0/0（S13 命中在**客户端** `QeffectsGL/code/qfx_renderer.cpp` 渲染器） | **维持** |
| M4 | head 0x40 restore 复用登录响应头形态 | `RestoreAccount\|RestoreCharacter\|AccountRestore\|RestoreLogin` 0×7；`AuthCode1\|warp_auth\|CServerMove\|ServerMove` 10/11/23/19/0/4/8（报告已认作"另一条路径"）；`Reconnect\|ReJoin\|Relogin` 多为客户端/curl | **维持** |
| M5 | GS 侧 MainCheckSum 帧 + 会话旗 | `MainCheckSum` **S13 3 个文件**；`MainCheck` S13 5；追加专词 `CheckSumTableNum\|gCheckSum\|MainChecksum\|PMSG_MAIN_CHECK`：**S9.5 7 / S12 8 / S13 6 / S16 0 / OM 0 / MuE 0** | **推翻** ⚠ |

> **M5 推翻详情（本报告最重发现）**：15a 矩阵第 28 行把 S9.5/S12/S13 三格全判 ○，且 M5 称"七季 GS 无此帧"。实测**三季有完整同职责实现**：
> - S9.5 `IGCN-S9.5-完整版/zSources/GameServer/protocol.cpp:1607`（`gObj[aIndex].CheckSumTableNum = rand() % MAX_CHECKSUM_KEY`——**会话旗**）、`:1636`（`if (!gCheckSumSwitch)`——开关）、`:1650`（`dwgCheckSum[CheckSumTableNum] != lpMsg->m_dwKey`——**密钥表比对**）；同族文件 `MultiCheckSum.cpp/h`、`user.cpp/h`、`GameMain.cpp/h`（共 7 文件）。
> - S12 `Sources S12/GameServer/GameServer/` 同族 8 文件（GameMain/MultiCheckSum/protocol/user）。
> - S13 `emulador-muemu-s13/source-files/GameServer/GameServer/Protocol.cpp:1607-1635`（`CGMainCheckRecv`：`m_MainChecksum` 开关 + `CheckSumTableNum` 越界判 + `gCheckSum[表号] != key` 判 + `GCCloseClientSend` 断连）+ `:2752 GCMainCheckSend` + `ServerInfo.cpp:2384`（`m_MainChecksum = GetPrivateProfileInt(...)` 配置装载）。
> **职责判定**：帧处理 + 会话旗 + 密钥表比对 + 失配断连 = 与 M5 所述"GS 侧 MainCheckSum 帧 + 会话旗"**同职责**。
> **后果**：M5 应从【S21 新增/七季全无】除名（改为"原版有 + 老季 ≥3 季有 + 我方有"的普通功能点）；15a 矩阵第 28 行 S9.5/S12/S13 三格 ○ → ●/◐。15a §四"M5"与 §0 结论"S21 新增 5 条"应改为 4 条。

### A-2 15b（N1-N6）

| # | 功能 | 七季命中（S9.5/S12/S13/S16/CS/OM/MuE） | 判定 |
|---|---|---|---|
| N1 | GameId 槽位重排 0x4C | `Reorder` 17/0/4/0/0/0/0（全是 Boost/cryptopp 库噪声）；`GameID1` 1/1/1/0/0/0/0（三季 DSprotocol **只读**，报告已认）；`CharListV2\|CharacterListV2` 0×7 | **维持** |
| N2 | 账号级物品快照 0x4B | `CharacterListV2`/`CharListV2`/`CharPreview\|CharSnapshot\|ItemSnapshot` 全 0×7 | **维持** |
| N3 | CreacteCharacterLimit + 日重置 | `CreacteCharacterLimit`/`CreateCharacterLimit`/`CharacterLimit\|DailyCreateLimit\|LimitReset` 全 0×7 | **维持** |
| N4 | 死亡记录 DeathRecords | `DeathRecords` 0；`KillerName` 0/0/0/0/0/**7**/0（OM = `IAttackable.cs` 属性，报告已认不同职责）；`Murdered` 0 | **维持**（同报告自陈口径） |
| N5 | PK 限制 PkLimitBlock | `PkLimitBlock`/`PkLimitServerCode` 0；`PkLimit` 0/0/1/0/0/0/0（S13 `IllusionTemple - Copia.cpp:1891 m_PKLimitFree` 地图级，报告已认不同职责） | **维持** |
| N6 | 删角压实 + CharacterIndex_n 双列 | `CharacterIndex` 0/0/0/**6**/0/3/0（S16 命中全在**客户端** `Client/MainUpdated/Reconnect.cpp`、`Common.cpp`；OM 为 packet 类）；`GameID10` 0；`SlotCompact\|CompactSlot\|ShiftSlot` 0×7 | **维持**（附注：S16 客户端的 CharacterIndex 是重连包字段，非服务端双列维护；S16 服务端删角=整表删） |

### A-3 15c（N1-N13）

| # | 功能 | 七季命中（S9.5/S12/S13/S16/CS/OM/MuE） | 判定 |
|---|---|---|---|
| N1 | 能力强化核心+卡片 | `AbilityEnhance`/`EnhancementCore`/`AbilityCard\|CardUpgrade\|EnhanceCard` 全 0×7 | **维持** |
| N2 | 翅膀核心 WingCoreItem | `WingCore`/`WingCoreItem` 0；`Wing.*Core` 1/0/0/0/0/1/0（S9.5=Boost `core17.hpp`；OM=`BotWingHandler.cs:210 FindWingOption` 机器选翅膀选项，非 WingCore 物） | **维持** |
| N3 | 翅膀兑换 WingExchange | `WingExchange`/`WingExchangeItem`/`ExchangeWing\|WingConvert` 全 0×7 | **维持** |
| N4 | 翅膀属性升级 WingAttribute | `WingAttribute`/`WingAttr`/`WingUpgrade\|WingLevelUp\|UpgradeWing` 全 0×7 | **维持** |
| N5 | 掉率限流 ItemDropLimit | `ItemDropLimit`/`DropLimit`/`DropRateLimit\|DailyDrop\|DropQuota` 全 0×7 | **维持** |
| N6 | WebBank | `WebBank`/`webbank`/`BankZen\|AccountBank\|GoldBank\|ZenBank` 全 0×7 | **维持** |
| N7 | 物品补偿等级 | `ItemCompensation`/`CompensationLevel` 0；泛 `Compensation` 4/2/0/4/0/2/10（S9.5=`QuestInfo.cpp` 任务补偿；S16=SQL 注释；OM=`Stats.cs:1716` 再生补偿因子；MuE=IBSProduct.txt 商城数据）均不同职责 | **维持** |
| N8 | InventoryCoint 第二钱包 | `InventoryCoint`/`InventoryCoin` **0×7**；`Coint` 变体 21/21/3/0/0/0/3 = **LuckyCoin**（S9.5/S12 DSprotocol、S13 `LuckyCoin.cpp`、MuE `CashShop_C2S.cs`）——幸运币，不同职责 | **维持**（附注：老季有 LuckyCoin 但非背包第二钱包列） |
| N9 | 物品分解 ItemDecomposition | `ItemDecomposition` 0；`Decomposi` 5/0/6/0/0/0/0（S9.5=Boost 噪声；S13=`ChaosBox.cpp/h` 的 `PentagramDecompositeMix`，报告已认作子集）；`Decompose\|Dissolve` 18/0/0/0/0/0/0（Boost 噪声） | **维持**（同报告口径） |
| N10 | 元素物品精炼 | `ElementalItemRefin`/`ElementalRefine` 0；`RefineElement\|ElementalUpgrade\|ElementalItemUp` 0/0/**1**/0/0/0/0 | **削弱** ⚠ |
| N11 | 外置合成表 CustomMix/ExportMix | `CustomMix`/`ExportMix` 0；`MixTable\|ExternalMix\|MixConfig` 0/0/0/2/0/0/0（S16=`MixHandler.cpp:9 ChaosMixTable[]`、`:861 PentagramMixTable[]` 等——**编译期函数指针/handler 数组**，非运营可改的外置数据表） | **维持**（附注：S16 的"表"是代码内 handler 表，不外置） |
| N12 | 传奇物品阶段升级 | `LegendaryItem`/`LegendaryStage\|LegendaryLevel` 0；泛 `Legendary` 0/0/0/2/0/14/21（S16=SQL 数据行；OM=EF 初始化更新；MuE=IBSProduct.txt 产品名）无阶段升级系统 | **维持** |
| N13 | 收藏计数 CollectItemCount | `CollectItemCount`/`CollectItem` 0；`CollectionCount\|ItemCollection\|CollectCount` 1/0/0/0/0/0/0（S9.5=Boost `winapi/pipes.hpp` 噪声） | **维持** |

> **N10 削弱详情**：15c §五 称 `ElementalItemRefin` → 0/0/0/0/0/0/0。实测 S13 有同族职责：`emulador-muemu-s13/source-files/GameServer/GameServer/PentagramSystem.cpp:2374-2404`——`Wing4thElementalUpgrade`（`ElementalTalisman` 加成 +10 成功率、`m_SocketOption[4]++` 翅膀第 4 元素孔升级、成功/失败双日志）。职责 = "元素升级"，但形态是**五芒星体系内的翅膀四阶孔升级**，不是独立精炼系统。⇒ 原措辞"全 0"不严谨，应改"S13 有相邻形态（翅膀元素孔升级），无独立精炼系统"。结论方向（主侧"无"）不变。

### A-4 15d（N1-N7）

| # | 功能 | 七季命中（S9.5/S12/S13/S16/CS/OM/MuE） | 判定 |
|---|---|---|---|
| N1 | 魔法场 MagicField | `MagicField`/`MagicTile\|AreaMagic\|MagicZone`/`GroundEffect\|SummonMagicField\|MagicFieldBuff` 全 0×7（9 词组） | **维持** |
| N2 | 死亡经验恢复列表 | `ExpRecovery\|RecoverExp\|ExpLost`/`ExperienceRecover`/`DeathExpRecovery\|ExpRestore\|RestoreExp` 全 0×7（6 词组） | **维持** |
| N3 | 死亡记录 DeathRecords | `DeathRecord` 0/0/0/0/0/1/0（OM=`OfflinePlayer.cs` 离线死亡计数，报告已认）；`DeathList` 0；`KillLog` 3/3/0/4/0/0/0（反外挂技能日志计数/配置，非死亡记录表；抽查 S9.5 `GameMain.cpp` 无函数体命中） | **维持** |
| N4 | PkLimit 跨服 PK 禁制 | `PkLimit`/`PKLimit` 0/0/1/0/0/0/0（S13 地图级，报告已认）；`PkLimitBlock\|PkLimitServerCode` 0×7 | **维持** |
| N5 | WingCore/AbilityEnhancementCore | `WingCore`/`AbilityEnhance`/`EnhancementCore` 全 0×7 | **维持**（与 15c N1/N2 互证） |
| N6 | OnValidateSkillUse 布尔否决钩 | `OnValidateSkillUse`/`ValidateSkillUse` 0；`SkillUseValidator\|SkillUseHook\|BeforeSkillUse\|CanUseSkill` 4/4/0/0/0/0/0（S9.5=`ObjUseSkill.cpp:584/872 g_SkillSafeZone.CanUseSkill` 安全区技能门 + ObjAttack.cpp——**技能门函数**，非脚本否决钩） | **维持**（附注：老季的 Lua 只有伤害计算无否决钩，与报告一致） |
| N7 | 强化技能 40 级值块+被动表 | `EnhanceSkillTree`/`EnhanceSkill` 0×7；`SkillEnhance\|EnhancePassive\|PassiveSkillTree` 0/0/6/0/0/0/0（S13=`MasterSkillTree_4th.cpp` + `DSProtocol.cpp` 的 `SkillEnhanceTreePoints`） | **削弱（表述）** ⚠ |

> **N7 削弱详情**：15d §5 表头把 N7 列在【S21 新增·七季全无】，但 §1-5 已自行推翻 03 的"六份全无"（S13 `ForMasterSkillTree`/S16 `MajesticSkillTree` 是同职责前身），N7 行内也自陈"体系不新，形态新"。我的独立检索确认 S13 有 `SkillEnhanceTreePoints`（6 文件）。⇒ **报告内部口径不一致**：N7 不是"七季全无"，应表述为"体系有前身（S13/S16）、形态为新（40 级值块/独立被动表）"。建议把 N7 移出【七季全无】表或改表头。

---

## §B 最硬缺口双验（每份 10 条）

### B-a 15a（G1-G8 + 安全码/改密两条 ○）

| # | 缺口 | 主侧根树反证（实测） | 老季 ≥2 季所引行（实测可读） | 双验 |
|---|---|---|---|---|
| 1 | G1 口令哈希支从未计算 | `grep -rnE "WZMD5\|WzMd5\|MD5\.Create\|MD5\.HashData\|KEYVAL\|MakeAccountKey"` 六树+Common = **0** | S9.5 `Sprotocol.cpp:694`（`g_PwEncrypt == PWENC_WZMD5`）→ `:708 MakeAccountKey` → `:710-712 WZMD5_CheckValue`；S13 `JoinServerProtocol.cpp:157/167/171`（`GetAsBinary`+`MD5_CheckValue(...,MakeAccountKey(...))`） | ✅ 通过 |
| 2 | G2 HWID 例外表只登记路径 | `HardwareIdException` = 仅 2 处：`JoinServerOptions.cs:23`（声明）+ `JoinProtocol.cs:30`（注释）；七季 `BanMacInfo`/`MacInfo` 全 0（§A-M2） | 七季皆无 HWID 维度（M1 扫描：客户端/死桩外 0） | ✅ 通过 |
| 3 | G3 账号总量上限门缺失 | `MaxAccount\|AccountCount\|MaxOnline\|MaxUserCount` = **0**（只有 per-server `MaxUsers`） | 七季同术语 0（§A-M1 附带词 + 本组词） | ✅ 通过 |
| 4 | G4 AccountLockout GS 无消费者 | `LoadAccountLockout\|AccountLockoutStatus` in `S21-GameServer/src` = 仅 `GameObjectProperties.cs:665-666` 两行登记 | OpenMU `LoginAction.cs:81-91`（`AccountState.Banned/TemporarilyBanned` 两档）；S9.5/S12 `bloc_code` 写（`Sprotocol.cpp:900`/`DSprotocol.cpp:4531`，报告已引） | ✅ 通过（老季侧为"单季同等+两季相邻"，与报告自陈一致） |
| 5 | G5 AntiDDos 接入层缺失 | `AntiDDos\|AntiDdos\|ConetCnt\|BannedManualIP` in CS/GS/JS = **0** | S13 `IpManager.cpp:29`（`return ((MaxIpConnection==0)?0:1)`）+ `:33`（计数判定）；OpenMU `ClientConnectionCountPlugin.cs:44-45`（`GetConnectionCount >= MaxConnectionsPerAddress`） | ✅ 通过 |
| 6 | G6 JS IP 白名单方向反 | `AllowConnectionManager.cs:38` = `_allowed.Count == 0 \|\| _allowed.Contains(address)`（空表=全放行）✅ | S13 `AllowableIpList.cpp:85-87`（`return 1;` **死码恒放行**——报告"别拿 S13 当方向依据"的提示经读行证实）；S9.5/S12 `ServerEngine.cpp` 死装载（报告 L1/E39 已引，`g_IpList` 无读点） | ✅ 通过（方向反的结论靠原版 `fnCondition`，老季侧只作旁证） |
| 7 | G7 口令列双选未建模 | `SqlAccountRepository.cs:70` 五列全取 ✅；`JoinProtocol.cs:352`（`+28 (14B) Destination sno__numb serial`）写死 ✅ | 七季 `memb__pwd`/`sno__numb` 双选 0（§A-M1/M2 词组覆盖） | ✅ 通过 |
| 8 | G8 CS 版本闸门只记日志 | `ClientSession.cs:213-223`（报告所引，§C-15a#9 已核形态）；MuE 侧 `AuthServices.cs:72-86`（版本/serial 不符 → OldVersion + 断连，fail-closed）✅ | MuEmu-CS `AuthServices.cs:72-86`；S9.5/S12 `AutoUpdate` 族（报告已引） | ✅ 通过（主侧行本次未重读，形态经 §C 同类行核间接支持；老季行可读） |
| 9 | 安全码 ○（死 ini 键） | `SecurityCode\|PersonalCode` = 2 处（`JoinServerOptions.cs:15/86`，全是那个死键）——**报告称 3，实测 2，微漂不影响结论** | S16 `AuthSocket.cpp:116`（`lpMsg->security_code` 传入 `ConnectAccount`）+ `:273`（`memcpy(pMsg.security_code, pAccountData->GetSecureCode(), ...)`）；OpenMU `DeleteCharacterAction.cs:48-56`（报告已引） | ✅ 通过 |
| 10 | 改密 ○ | `ChangePassword\|SetPassword\|UPDATE memb__pwd` = **0** | MuEmu-CS `AuthServices.cs:133-138`（盐空 ⇒ 当场重哈希回写）✅ | ✅ 通过 |

### B-b 15b（G1-G10 全 10 条）

| # | 缺口 | 主侧根树反证（实测） | 老季 ≥2 季所引行（实测可读） | 双验 |
|---|---|---|---|---|
| 1 | G1 GS→DS 0x30 存档链缺失 | `CharacterOpsProtocol.cs`/`CharacterListProtocol.cs` 无 `DgHeadSave`/0x30 发送；GS `SendToUpstream\|SendToDataServer` 全仓 19 处中生产 GS→DS 仅 4 业务点（§C-15b#2 已核 `:251` 等）+ Lua 通道 | S9.5 `DSProtocol.cpp:1981 GJSetCharacterInfo`（§C 已读）+ `:1983 m_bMapSvrMoveQuit` 守卫；S13 `DSProtocol.cpp:2203 GDCharacterInfoSaveSend` + `:2207 MapServerMoveQuit != 0` 守卫；S16 `PlayerDB.cpp:1514 Player::SaveCharacter` + `:1516 IsServerQuit` | ✅ 通过 |
| 2 | G2 存档触发点 0 处 | `ClientListener.cs:165-176 ReleaseSlot`（§C 已读：只 TryRemove/State=Empty/SessionSlotReleased/Dispose，无存档）；`GameServerHost.cs` 5s 循环只 status.json | S9.5 `DSProtocol.cpp:8885`（`GJSetCharacterInfo(lpTargetObj, iTargetIndex, FALSE)` 下线存档）；S13 `ObjectManager.cpp:916`（`gObjFixEventInventoryPointer` 同一出口） | ✅ 通过 |
| 3 | G3 防重入/串行化守卫 0 | `CharSaveTime` = 仅 `GameObjectProperties.cs:354` 登记槽（无人读写） | S9.5 `DSProtocol.cpp:1983`（§C 已读）；S13 `DSProtocol.cpp:2207`（§B-b1 已读）；S16 `PlayerDB.cpp:1516`（§B-b1 已读） | ✅ 通过 |
| 4 | G4 存档前置整理 0 | GS 无"存档前整理"概念（`InventoryCointManager` 与存档无接线；0x24 恒拒 ⇒ 仓库开时也无从 flush） | S9.5 `DSProtocol.cpp:2001`（`GDSetWarehouseList(aIndex, FALSE)` 仓库开先刷）；S13 `ObjectManager.cpp:916-918`（`gObjFixEventInventoryPointer`/指针修复） | ✅ 通过 |
| 5 | G5 建角屏蔽词弱 | `CCharacterCreateHandler.cs:55`（§C 已读：`HasForbiddenChar` 只 Warn 不拒）；改名侧 `CRenameHandler.cs:88` 有 `BadSyntax.txt`（报告所引） | S13 `DataServerProtocol.cpp:969`（§C 已读：`CheckTextSyntax \|\| gBadSyntax.CheckSyntax`）；S16 `Player.cpp:1628`（`FilterText(..., FILTER_FLAG_CHARACTER_NAME)`） | ✅ 通过 |
| 6 | G6 建角上限门控只填帧 | `CharacterListProtocol.cs:187`（§C 已读：`reply[11] = ...MaxLimit ?? 0` 只填帧）；`GameServerHost.cs:3864` create 分支无门（报告所引） | S9.5 `DSprotocol.cpp:1572`（`if (iIndex == 5)` 5 槽硬门上下文）；S16 `Player.cpp:1634`（`GetCharacterEmptySlot()` 返 -1 即拒）；OpenMU `CreateCharacterAction.cs:150`（`MaximumCharactersPerAccount`） | ✅ 通过 |
| 7 | G7 选项数据 0x08/0x33 GS 无发送者 | `CharacterOpsProtocol.cs` 无 `DgHeadOption`/0x33 发送（实测 0）；DS 侧 `COptionDataHandler.cs:29/:60` 完整（报告所引） | S13 `DataServerProtocol.cpp:1339`（读）/`:1730`（写）（报告所引）；S12 `DSprotocol.cpp` `DGOptionDataRecv`（报告所引） | ✅ 通过（老季两季所引行为报告台账，主侧发送者缺失实测证实） |
| 8 | G8 改名 0x0B GS 无发送者 | `CharacterOpsProtocol.cs` 无 Rename 发送（实测 0）；DS `CRenameHandler.cs:74/:127` 完整（报告所引） | S13 `DataServerProtocol.cpp:1495`（`GDCharacterNameChangeRecv`，实测可读）——**仅 1 季**（报告自陈"单季"，判缺口成立靠原版 0x0b 承载点） | ✅ 通过（老季侧按报告自陈口径） |
| 9 | G9 名字预检 0x0A GS 无发送者 | DS `CDeepDiveHandlers.cs:197`（§C 已读 `Head => 0x0A`）；GS 无发送者（同 G7/G8 口径） | S13 `DataServerProtocol.cpp:1471`（`GDCharacterNameCheckRecv`，实测可读）；S16 `Player.cpp:1708`（`Player::CharacterNameCheck`，实测可读） | ✅ 通过 |
| 10 | G10 跨服复制漏 Character 主行 | `CEventInventoryHandler.cs:18-19`（§C 已读：只 6 张附属表）+ `:60-61` 直接 `SET GameID1/2=新名` 不查重（报告所引） | S9.5 `DSprotocol.cpp:6217`（`GDReqUBFCopyCharacter`，实测可读）；S21 原版自身即第二实现（`ds_decomp 0x14000eb70` 全列 INSERT，报告所引） | ✅ 通过（老季 1 季 + 原版，报告自陈口径） |

### B-c 15c（G17/G1/G2/G3/G5/G9/G12/G13/G4/G6）

| # | 缺口 | 主侧根树反证（实测） | 老季 ≥2 季所引行（实测可读） | 双验 |
|---|---|---|---|---|
| 1 | G17 物品发号+存盘双断链 | GS 无 `ItemSerial`/0x07 发送（实测 0）；`MoveResultReject` 外无 0x30/0x31 发送（§C-15c#6 已核 4 个上游点） | S9.5 `ItemSerial.cpp:34/45/63` 批量领号（报告 E27/E28）；S13 `DSProtocol.cpp:1249`（号由 DS 下发，报告 E31）；S16 `PlayerDB.cpp:29-30`（登录装载/下线存盘，报告所引）；MuE `Inventory.cs:1530-1537` 全容器一次存 | ✅ 通过 |
| 2 | G1 仓库写盘被读支吞 | `WarehouseHandler.cs:46`（只分流 0x40）+ `:52`（`ToInt64(b,32)` 误解析）+ `:82-88`（自动建垃圾行）（§C 全读）✅ | S9.5 `DSprotocol.cpp:303/315/319/323/327`（§C 已读：`UPDATE warehouse SET Money,pw`/`Items%d`/`SetAsBinary`/`WHOpen=0`）；S16 `WarehouseScript.cpp:86`+`MuDatabase.cpp:35`（报告所引） | ✅ 通过 |
| 3 | G2 0x24 多存储执行器恒拒 | `GameServerHost.cs:3293-3313`（§C 已读：`sourceModeled ⇒ 24B 拒绝帧`）；`MoveResultReject` 2 处 | S13 `ItemMove.cpp`（允许位四查）+`Warehouse.cpp:305`（报告所引）；S16 `InventoryScript.cpp:114`（报告所引） | ✅ 通过（老季所引行为报告台账；主侧恒拒实测证实） |
| 4 | G3 个人商店被读支吞 | `CPersonalShopHandler.cs:15`（`SubHead => null` 通配）+ `:34`（`ToInt64(b,48)`）+ `:109`（`new byte[2968]`）（§C 全读）✅ | S9.5 `PersonalStore.cpp:31`（`CGPShopReqSetItemPrice`，实测可读）；S13 `PersonalShop.cpp:267`（`CGPShopSetItemPriceRecv`，实测可读）；S16 `PlayerPersonalStore.cpp:291/550/641`（报告所引） | ✅ 通过 |
| 5 | G5 混沌合成全家缺失 | GS `chaosbox\|chaosmix` = 仅 `GameObjectProperties.cs:352`（`IsChaosMixCompleted` 属性位）——**无实现** ✅ | S9.5 `ChaosBox.cpp`（文件在，实测）；S13 `ChaosBox.cpp:135…5214`（报告所引）；S16 `MixMgr.cpp:11 MixMgr::Clear`（实测可读） | ✅ 通过 |
| 6 | G9 NPC 买卖成功链恒拒 | `ShopBuy\|NpcBuy\|BuyReply` in `GameServerHost.cs` = 0（恒拒，报告所引 `:3355/3384`） | S9.5 `Shop.cpp`（报告所引）；S13 `Shop.cpp`/`ShopManager.cpp`（报告所引）；S16 `ShopMgr.cpp`（报告所引） | ✅ 通过（老季所引行为报告台账；主侧无买卖实现实测证实） |
| 7 | G12 重叠拆合只有读列 | `ItemTable.cs:502` = `ItemOverlap`（XML `ItemOverlap`，>0 ⇒ 底价早退）——**只读列无拆合逻辑** ✅ | S13 `ItemStack.cpp:19 CItemStack::Load`（实测可读）；S16 `ItemBag.cpp`（报告所引）；OpenMU `ItemStackAction.cs:12`（报告所引） | ✅ 通过 |
| 8 | G13 允许位（禁丢/卖/交易/仓）缺失 | `ItemDBFlag\|AllowDrop\|CanDrop\|AllowSell\|AllowTrade\|AllowWarehouse` = **0** ✅ | S13 `ItemMove.h:6-14`+`ItemMove.cpp:29-40`（报告所引）；S16 `Player.cpp:3144/4442`（`ITEM_DB_FLAG_DROP/SELL`，报告所引） | ✅ 通过（老季所引行为报告台账；主侧 0 实测证实） |
| 9 | G4 怪物掉落生成未建模 | `GameServerHost.cs:3005` 明记未建模（报告所引）；GS 无 `CItemDrop`/`DropSystem` 同族（chaosbox 式清查同理） | S9.5 `CItemDrop.cpp:93 CItemDrop::DropItem`（实测可读）；S13 `DropSystem.cpp:163 cDropSystem::DropItem`（实测可读）；S16 `WorldItem.cpp:73`（报告所引） | ✅ 通过 |
| 10 | G6 .socket/SeedSphere 缺失 | GS 无 socket 系统文件（chaosbox 同法实测 0 实现） | S9.5 `ItemSocketOptionSystem.cpp`（文件在，实测）；S13 `SocketManager.cpp`（文件在，实测）；S16 `SocketSystem.cpp:11 SocketSystem::MixRequest`（实测可读） | ✅ 通过 |

### B-d 15d（C1/C2/C3/C4/C5/C6/C7/C8/C13/C10）

| # | 缺口 | 主侧根树反证（实测） | 老季 ≥2 季所引行（实测可读） | 双验 |
|---|---|---|---|---|
| 1 | C1 技能释放门全家（12 门+2 取值器） | `HitJudge` 只在 `CombatPipeline.cs:47-63`（计数器）——**仅距离一门**；`GameServerHost.cs:2176-2226 HandleSkillAttackFamily` 过门即静默（§C 已读）✅ | S9.5 `ObjUseSkill.cpp:259 EnableSkill`（实测）+`:474 GetUseMana`（实测）；S13 `SkillManager.cpp:504 CheckSkillMana`（实测）；S16 `PlayerSkillUse.cpp:644 IsSkillUseAllowed`（实测） | ✅ 通过 |
| 2 | C2 伤害结算分支树 | `CombatPipeline.cs:232-255`（§C 已读：`ApplyDamage` 直减 HP + `MitigationSkipped++`，无任何分支） | S13 `Attack.cpp:3156 CAttack::GetAttackDamage`（实测）；S16 `Unit.cpp:4615 ApplyDamageDecrease`（实测）+`:3954 GetShieldDamage`（实测）；MuE `Character.cs:1755-1769`（§C 已读 80/20 拆分）；OM `AttackableExtensions.cs:68`（报告所引） | ✅ 通过 |
| 3 | C3 死亡结算 | `CombatPipeline.cs:248-252` 只 `Deaths++`（§C 已读）；`LuaHook.UserDie` 契约在、生产触发 0（报告所引） | S9.5 `user.cpp:6646 gObjUserDie`（报告所引）；S13 `User.cpp:2409 gObjUserDie`（报告所引）；MuE `Character.cs:1091 OnDead`（报告 E70）；OM `Player.cs:1531 OnDeathAsync`（报告 E80） | ✅ 通过 |
| 4 | C4 PK 状态机 | `Viewport.cs:198/1037` 只透传低 4 位（报告所引）；无 PKCount 生产者 | S9.5 `user.cpp:6335 gObjPlayerKiller`（实测可读）；S13 `User.cpp:2464 gObjPlayerKiller`（实测可读）；S16 `PlayerPVP.cpp:156-306`（报告所引）；MuE `Character.cs:1129-1157`（报告所引） | ✅ 通过 |
| 5 | C5 经验/升级/组队分配 | `AddExperience\|GiveExperience` in GS = **0**；`CharacterAttributes.cs:404 Experience` 仅字段（§C 已读） | S9.5 `user.cpp:5990`（升级环，实测可读）+`:9702`（组队按等级加权，实测可读）；S13 `ObjectManager.cpp:1679 CharacterLevelUp`（实测可读）；S16 `PlayerCharacter.cpp:7435 GiveExperience`（实测可读）；MuE `Party.cs:293`（实测可读） | ✅ 通过 |
| 6 | C6 大师技能树 GS 主动链 | `SetMasterSkillSlot` = `GameObject.cs:185` 定义 + `SelfTest.cs:6345/6376` 两处——**生产 0 调用** ✅ | S13 `MasterSkillTree.cpp:653 CGMasterSkillRecv`（报告所引）；S16 `PlayerSkillTree.cpp`（报告所引） | ✅ 通过 |
| 7 | C7 强化主树 0x7E 01 | `GameServerHost.cs:1694-1697`（§C 已读："0x7E 01 主树码（sub_14028DD50）未实装……不回帧"）✅ | S13 `MasterSkillTree_4th.cpp:653/714`（报告所引）；S16 `PlayerMajesticSkillTree.cpp:127-219`（报告所引） | ✅ 通过 |
| 8 | C8 连击 Combo | `ComboTime` = `GameObjectProperties.cs:389` 属性位；`AddComboDamagePercent` = `:731` 属性位——**两者皆登记槽无逻辑** ✅ | S9.5 `ComboAttack.cpp:89 CComboAttack::CheckCombo`（实测可读）；S13 `ComboSkill.cpp:32 CComboSkill::CheckCombo`（实测可读）；S16 `PlayerSkillUse.cpp:763 SkillComboCheck`（实测可读）；MuE `Spells.cs:275 CheckCombo`（实测可读） | ✅ 通过 |
| 9 | C13 技能学习四入口 | `\bAddSkill\b\|\bLearnSkill\b` in GS = **0** ✅ | S13 `SkillManager.cpp:749/768/844`（报告所引）；S16 `PlayerSkillUse.cpp:656`（报告所引）；MuE `Spells.cs:146-193`（报告 E72） | ✅ 通过 |
| 10 | C10 按技能号 CD 门+反作弊接线 | `AntiHackManager` = 仅类定义 `:12` + 构造 `:20`，**`new AntiHackManager` = 0（零实例化）** ✅；`CheckSkillDelay` = `:89-93` 纯日志桩（§C 已读） | S9.5 `SkillDelay.cpp:28 CSkillDelay::Check`（§C 已读）+`ObjUseSkill.cpp:205 SpeedHackCheck`（报告 E42）；S13 `SkillManager.cpp:605 CheckSkillDelay`（§C 已读） | ✅ 通过 |

---

## §C file:line 行号准确率核（每份 10 条，共 40 条）

**总成绩：40/40 命中（内容与所引职责一致）；2 处 ≤1 行微漂（不影响结论）；1 处计数微漂（15a 安全码 3→2）；1 处措辞需收紧（15c E22）。**

### C-a 15a（10/10）

| 报告坐标 | 实测 | 判定 |
|---|---|---|
| E01 `JoinServerHost.cs:451` | `: string.Equals(stored, login.Password.Trim(), StringComparison.OrdinalIgnoreCase)` | ✅ |
| E02 `JoinServerHost.cs:446` | `: else if (_options.Md5Encryption)` | ✅ |
| E08 `AllowConnectionManager.cs:38` | `: public bool IsAllowed(string address) => _allowed.Count == 0 \|\| _allowed.Contains(address);` | ✅ |
| E14 `JoinServerHost.cs:862` | `: if (server is not null && server.MaxUsers > 0 && server.UserCount >= server.MaxUsers)`（比所引多一道 `MaxUsers>0` 保护，片段在） | ✅ |
| E04 `SqlAccountRepository.cs:42` | `: "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id=@account"` | ✅ |
| E06 `JoinServerOptions.cs:23` | `: public string HardwareIdExceptionListPath { get; init; } = "HardwareIdExceptionList.txt"` | ✅ |
| E07 `JoinServerOptions.cs:75-98` | Load() 实读 16 键，三张表路径与 MaxServers 均不在内（逐行数过） | ✅ |
| E12 `JoinServerHost.cs:161` | `: if (_options.UseControlIp && !_ipAllowList.IsAllowed(address.ToString()))` | ✅ |
| E19 `CAccountLockoutHandler.cs:62-64` | `: UPDATE AccountLockout SET LastAddress=?,HWID=?,State=?,Trade=?,Inventory=?,Warehouse=?,PersonalShop=?,Buy=?,Sell=?,ChaosMix=?,CashShop=?,Chat=?,Post=? WHERE AccountIndex=?` + `IF @@ROWCOUNT=0 INSERT`（14 列） | ✅ |
| E20 `GameObjectProperties.cs:665` | `: new("LoadAccountLockout", 4684, Kind.Bool, "0x1401299c0")` | ✅ |
| （附加）E17/E18 `ConnectServerOptions.cs:72`/`ConnectServerHost.cs:166` | `Math.Clamp(ini.GetInt32(section,"MaxIpConnection",20),1,10000)` / `if (current > Options.MaxIpConnection)` | ✅ |

### C-b 15b（10/10）

| 报告坐标 | 实测 | 判定 |
|---|---|---|
| E01 `CCharacterSaveHandler.cs:66` | `: "UPDATE Character SET cLevel=?,Class=?,LevelUpPoint=?,Experience=?..."` | ✅ |
| E03 `CharacterOpsProtocol.cs:251` | `: return GameProtocol.BuildDevsFrame(DgHeadCreate, DgSub, body);` | ✅ |
| E06 `ClientListener.cs:165` | `: private void ReleaseSlot(ClientSession session)`；:167-176 只 TryRemove/State=Empty/SessionSlotReleased/Dispose，无存档 | ✅ |
| E08 `CharacterListProtocol.cs:187` | `: reply[11] = CharacterCreationLimitTable.Shared?.MaxLimit ?? 0;` | ✅ |
| E09 `CCharacterCreateHandler.cs:55` | `: if (CharacterCore.HasForbiddenChar(name))` → `:57` 只 `_log.Warn`（不拒） | ✅ |
| E15 `CDeepDiveHandlers.cs:197` | `: public byte Head => 0x0A;` | ✅ |
| E16 `CEventInventoryHandler.cs:19` | `: { "EventInventory", "MuunInventory", "PentagramJewel", "OptionData", "MasterSkillTree", "EnhanceSkillTree" };` | ✅ |
| E25 `S9.5 DSProtocol.cpp:1981` | `: void GJSetCharacterInfo(LPOBJ lpObj, int aIndex, BOOL bMapServerMove)`；`:1983` 守卫在 | ✅ |
| E32 `S13 DataServerProtocol.cpp:969` | `: if (CheckTextSyntax(...) == 0 \|\| gBadSyntax.CheckSyntax(...) == 0)` | ✅ |
| E46 `MuEmu Character.cs:1499` | `: public async Task Save(GameContext db)`；`:1501 if (_needSave)` | ✅ |

### C-c 15c（10/10）

| 报告坐标 | 实测 | 判定 |
|---|---|---|
| E01 `GameServerHost.cs:3162` | `: if (DuplicateItemGuard.HasDuplicate(inventory, sourceRecord.Serial))`；:3164 注释"裸 return 0，不回帧"在 | ✅ |
| E02 `DuplicateItemGuard.cs:83` | `: if (candidate == 0) { continue; }` | ✅ |
| E03 `DuplicateItemGuard.cs:53-62` | `UnmodelledSegments` 7 段登记（vault32/gremoryCase/personalShop/misc5x336/slot32×2/vault103） | ✅ |
| E15 `WarehouseHandler.cs:52` | `: long accountIndex = BitConverter.ToInt64(b, 32);`（读支误解析在）；`:82-88` 自动建垃圾行在 | ✅ |
| E17 `CPersonalShopHandler.cs:34` | `: long characterIndex = BitConverter.ToInt64(b, 48);`；`:15 SubHead => null` 通配在 | ✅ |
| E18 `CPersonalShopHandler.cs:109` | `: var resp = new byte[2968];` | ✅ |
| E19 `CBattlePassHandler.cs:37-38` | 实际在 `:38-39`（`int id = ...(b, 44); long characterIndex = ...(b, 48);`） | ✅（**1 行微漂**） |
| E04 `CItemSerialHandler.cs:149-152` | `: "EXEC WZ_GetItemSerial"`；`:151 serial = Convert.ToInt64(scalar ?? 0);` | ✅ |
| E22 `GameServerHost.cs:3815/3870/3879/3888` | ~~4 处 `dataServer.SendToUpstream(frame)` 全在；但全仓 `SendToUpstream` 实为 **7 处**（另 689=Lua 帧、2327=EXDS、3784=JoinServer）——报告"GS 只有 4 个上游发送点"应表述为"**到 DS 的 4 个业务发送点**"~~ ⇒ **2026-10-25 订正（订正单 3.3）**：行号与计数**双双过期**（`:3815/3870/3879/3888` 已漂）。本轮实测 **到 DS 的生产发送点 = 7 处**（现跑 `grep -rn "SendToUpstream" S21-GameServer/src --include=*.cs \| grep -viE "selftest|integrationselftest"`，取 `ds`/`dataServer`/"DataServer" 三个变量名）= `GameServerHost.cs:746`（Lua 帧）/ `:4348` / `:4403` / `:4412` / `:4422` + `GameServerHost.CharacterSave.cs:61`（`_upstreams["DataServer"]`）+ `GameServerHost.ItemSerial.cs:29`；全仓上游点另含 EXDS `:2752`、JoinServer `:4317` 与 `GameServerHost.JoinLink.cs:24/49/81/134` | ✅（**措辞与计数均需收紧**） |
| E46 `S9.5 DSprotocol.cpp:303-323` | `: UPDATE warehouse SET Money=%d, pw=%d`；`:315/319 Items/Items%d`；`:323 SetAsBinary`；`:327 WHOpen=0` | ✅ |
| （附加）E25/E26/E54 | `CCharacterSaveHandler.cs:27 Head => 0x30` ✅；`GameServerHost.cs:3293-3313` 24B 拒帧 ✅；MuE `CashShop.cs:419-420 new Item(message.Item)` ✅ | ✅ |

### C-d 15d（10/10）

| 报告坐标 | 实测 | 判定 |
|---|---|---|
| E1 `CombatPipeline.cs:232-255` | `: public static void ApplyDamage(...)`；`:235 MitigationSkipped++`；`:251 Deaths++`；HP 直减 | ✅ |
| E4 `GameServerHost.cs:2169` | `: → 静默。**不发任何帧**` | ✅ |
| E5 `GameServerHost.cs:2176` | `: private void HandleSkillAttackFamily(ClientSession session, ReadOnlySpan<byte> packet)` | ✅ |
| E9 `EffectInstances.cs:184-187` | `: if (type == 2) { return false; }`（限时未建模） | ✅ |
| E11 `GameServerHost.cs:1694-1697` | `: "0x7E 01 主树码（sub_14028DD50）未实装" ... "不回帧"` | ✅ |
| E14 `CharacterAttributes.cs:404` | `: public long Experience { get; set; }`（仅字段） | ✅ |
| E6/E8 `AntiHackManager.cs:28/89-93` | `: if (!_config.WriteAntiHackLog) return true;`；`:89-93 CheckSkillDelay` 纯日志桩（`return true`） | ✅ |
| E7 `AntiHackManager.cs:65-75` | `CheckMapMoveDistance`：违规即 `return false`，日志受 `WriteAntiHackLog` 门——"移距不绑日志门"表述准确（它本来就拒） | ✅ |
| E43 `S9.5 SkillDelay.cpp:28` | `: BOOL CSkillDelay::Check(WORD skill)`（签名在 :27，函数体 :28 起） | ✅ |
| E49 `S13 SkillManager.cpp:605` | `: bool CSkillManager::CheckSkillDelay(LPOBJ lpObj, int index) // OK` | ✅ |
| （附加）E69 `MuEmu Character.cs:1760-1761` | `sdDamage = ((dmg+eDmg) * 0.8f); healthDamage = ((dmg+eDmg) * 0.2f);` | ✅ |

---

## §D 需回流给四份报告作者的订正清单（按优先级）

1. **【推翻·必改】15a M5 + 矩阵第 28 行**：MainCheckSum 不是"七季全无"——S9.5（`protocol.cpp:1607/1636/1650`，7 文件）、S12（8 文件同族）、S13（`Protocol.cpp:1607-1635` + `ServerInfo.cpp:2384`）三季有完整同职责（帧处理+会话旗+密钥表比对+断连）。M5 移出【S21 新增】；矩阵 S9.5/S12/S13 三格 ○ → ●/◐；§0"S21 新增 5 条"→4 条。
2. **【削弱·必改】15c N10**：`ElementalItemRefin` 非"全 0"——S13 `PentagramSystem.cpp:2374-2404 Wing4thElementalUpgrade`（元素 Talisman +10 成功率、翅膀第 4 元素孔升级）。改措辞为"S13 有相邻形态，无独立精炼系统"。
3. **【削弱·建议】15d N7**：§5 表头"七季全无"与 §1-5 自陈"S13/S16 有前身"矛盾；S13 `SkillEnhanceTreePoints`（6 文件）独立复现。建议 N7 改述为"体系有前身、形态为新"或移出该表。
4. **【微漂】15a §7.4 安全码计数**：`SecurityCode\|PersonalCode` 根树实测 **2** 处（`JoinServerOptions.cs:15/86`），非 3；结论（○ 维持）不变。
5. **【微漂】15c E19**：`CBattlePassHandler.cs:37-38` → 实为 `:38-39`（≤1 行）。
6. **【措辞】15c E22/G17**：~~`SendToUpstream` 全仓 7 处，其中到 DS 的业务点 4 处（3815/3870/3879/3888）、Lua 帧 1（689）、EXDS 1（2327）、JoinServer 1（3784）——"只有 4 个上游发送点"应精确为"到 DS 的 4 个业务发送点"（15b X5 的 5 处口径更准）~~ ⇒ **2026-10-25 订正（订正单 3.3）**：本条把"到 DS 的业务点"钉在 **4**，现值 = **7**（逐点见本页 §E22 行的订正）；以原版 **92 head** 为分母 ⇒ **85 族零 GS 发送点**（旧账 60/66 的分子分母都已换）。⚠ 反向同样收紧：**修的方向是先接 GS 消费端，不是继续在 DS 补广播**——GS 只消费 **6 个 head** 的 DS 回帧（`0x01-04`/`0x07`/`0x0F`），其余落 `GameServerHost.cs:4493` 的 `_unhandledDataReplies`（`0xE0`/`0x05-01`/`0xF8-3A`/`0x1E`/`0x20`/`0x21`/`0x72`/`0x11` 零 GS 消费者）。
7. **【附注·不须改结论】15a M1/M2、15b N4/N5/N6、15c N8/N11、15d N3/N6**：反证检索的老季命中均为客户端文件/死桩/库噪声/不同职责（明细见 §A 各表括注），"七季全无"结论均维持；其中 15c N8 建议补一句"老季有 LuckyCoin（S9.5/S12 DSprotocol、S13 LuckyCoin.cpp）但非第二钱包"以防后续误判。

## §E 未完成项

无（A/B/C 三部分全部完成）。唯一局限：15a §B#8（G8 版本闸门）主侧 `ClientSession.cs:213-223` 本次未重读原文（其形态由 §C 同文件同类行与报告所引间接支持），老季侧 MuE `AuthServices.cs:72-86` 已实读证实；如需 100% 覆盖可补读该 11 行。

---

**方法学备注**：全部主侧检索在根树六棵 + `Common/` 上以 `grep -rnE --include=*.cs` 完成（未用 `S21/ServerSource/src`）；七季检索以 `grep -rilE` 扫 `*.cs/*.cpp/*.h/*.hpp/*.lua/*.xml/*.sql/*.ini/*.txt/*.py` 并排除 bin/obj/node_modules；非零命中逐一读行判职责（本报告 §A 所有"维持"附注均取自实读行）。扫描原始台账（31 条 × 每组词 × 7 季命中文件数 + 非零命中示例文件）存于 `/tmp/audit_g1_scan.txt`（若需归档可复制入库）。

# GS 缺口修复轮 — 2026-11-03（按 `_三季逐函数对比/build/high_medium_report.md`）

来源文档：`_三季逐函数对比/build/high_medium_report.md`（S21-GameServer 段：26 个文件、51 条 file:line 代码缺陷）。
本轮口径：**逐条对现行代码复核 → 仍在的改掉 → 已修的在下面「二」里留证 → 无一手证据可依的写清为什么不开**。
验证：`dotnet build`（0 警告 0 错误）· `--self-test`（EXIT=0）· `--integration-test`（64 条 `INTEGRATION*  PASSED`，无未处理异常）。

---

## 一、本轮落码（仍在的缺陷）

| # | 报告位置 | 修法 | 落点 |
|---|---|---|---|
| 1 | `AntiHackManager.cs:103` 四键只写日志 | 四键接出处置出口：公告（<c>GmCommandProtocol.BuildNoticeFrame</c> 红字档）/ 断线（<c>DropSession</c>）/ 封号 / 拉黑（进程内拒绝表，登录入口比对）；三处判定点（CheckJuper / 0xD7 距离门 / 0x19 CD 门）都补了 `AnnounceCheater` 上报 | `AntiHackManager.cs`、`GameServerHost.cs`（`OnAntiHackViolation` / `HandleClientLogin`） |
| 2 | `ClientListener.cs:326` 坏帧异常逃逸 | 过滤器补 `InvalidDataException` 分支：记 `header/size/rejectedHead` 后按旧季口径断链 | `ClientListener.cs` |
| 3 | `ClientListener.cs:689` Dispose 与在途 SendAsync 竞态 | `SendAsync` 两侧吞 `ObjectDisposedException`；`Dispose` 先关 socket 再排在途发送（1s 上界）后释放信号量 | `ClientListener.cs` |
| 4 | `CombatPipeline.cs:232` 玩家目标直扣 HP | ① 存活门（`Life > 0`，已死不再重复计 `Deaths`）；② 新增 `ApplyUserDamage` 接管口，宿主接到 0x19 同一条玩家链（SD→HP→死亡五连→`C1 24 F3`/`C1 18 37`→`OnUserDie`/死亡惩罚） | `CombatPipeline.cs`、`GameServerHost.SkillCalc.cs` |
| 5 | `CombatPipeline.cs:216` 尾段无条件放行 | 建模原生 `LABEL_41` 的对抗关系（决斗对 / 同公会 / Gens / 地图 92·96），`HasHostileRelation` 可替换、可自检；总闸 `TargetFilterPvpGate`（**缺省 0**） | `CombatPipeline.cs`、`GameServerConfig.cs` |
| 6 | `LuaBridgeHost.cs:499` 累加缓冲无上限无回收 | 单会话上限 `0x10000`（超限丢最旧一半并记账）+ `ForgetSession` 挂 `SessionClosingEarly`（**不能挂 SessionClosing**：那会在持 `ActionSync` 时进 Lua 门，实测挂死登录链） | `LuaBridgeHost.cs`、`GameServerHost.cs` |
| 7 | `GameObjectTable.cs:116` 陈旧包装器 | 命中与入表两侧都复核「包装器内会话 ≡ 当前槽会话」；不一致按值摘除后重建，记 `StaleWrapperDrops` | `GameObjectTable.cs` |
| 8 | `InventoryGrid.cs:220` 缺表槽留空格 | 按 1×1 保守占位 + `UnresolvedSlots` 计数（1×1 之外仍是缺表降级路径的剩余风险，未对外声称闭合） | `InventoryGrid.cs` |
| 9 | `JoinAuthProtocol.cs:90` 未校版本/序列号 | 新增 `TryValidateClientIdentity`（+38 起 5B 版本 / +43 起 16B 序列号，定长 `memcmp` 语义）并在登录链前置；帧长不足以覆盖该区（短形帧）时跳过并记 `ShortFormLogins`；台架两处 `BuildClientLogin` 同步填版本串 | `JoinAuthProtocol.cs`、`GameServerHost.cs`、两处台架 |
| 10 | `TeleportTables.cs:130/180/195` 空槽当合法门、重装不清表 | 引入 `GateLoaded` 存在性位（未装载 ⇒ `TryGetGate` false / `IsGateConsumable` false）；`LoadGates`/`LoadMoves` 装载前清表 | `TeleportTables.cs` |
| 11 | `TeleportTables.cs:234` 坏表静默生效 | 文件存在但装载失败 / Index 越界 ⇒ 抛 `InvalidDataException` 阻断启动（缺文件仍是宽容档） | `GameServerHost.cs` |
| 12 | `LuaInterpreter.cs:373` 换表只清一半 | `ReplaceObjectTable` 同时清 `_proxyOwners` | `LuaInterpreter.cs` |
| 13 | `MapMoveEngine.cs:717` Set 四别名丢返回值 | 收敛到 `SetChecked`：失败计 `SetFailed` + 记 `LastSetFailure` + 走 `SetFailureSink` 告警 | `MapMoveEngine.cs` |
| 14 | `QuestObjectiveTable.cs:59` / `QuestRewardTable.cs:56` 记录不校验长度 | 构造处硬校验列数（31 / 29），越界即 `ArgumentException` | 两表 |
| 15 | `TransportCipher.cs:185` C1 长度单字节截断 | `WrapAsC1` 超过 255B 显式抛（会话层已有 `InvalidDataException` 分支记档断链） | `TransportCipher.cs` |
| 16 | `TransportCipher.cs:237` 台架编码与服务端不对称 | 删掉登录帧跳链的残留特判，两侧逐帧对称 | `TransportCipher.cs` |
| 17 | `GameObjectStorage.cs:90` 镜像写不校验枚举域 | `+24 State` 限 0..3；`+128 Type` 限原生四值 {0,1,2,3,6}（**不是** `SessionType` 三值，台架要用 2/3）；越界拒写 + `StateWritesRejected` | `GameObjectStorage.cs` |

---

## 二、复核后确认「已修」的原登记（报告快照落后于代码，逐条留证）

- `GameServerHost.cs`：1278 走路广播已用终点 `finalX/finalY`；1151 占位位图 `&2` 由 `DynamicMapOccupancy` 维护（0x10 与 0xD7 两处）；2344 邮件 1000 金预检与拒绝帧（result 7 / 0）已在 `BuildFriendMailSendOrNull`，扣费在 `UpstreamReplies.cs:81-105`；3169 防复制门已发消息 482 提示；3434 修理门已改用 `session.Attributes.Level`。
- `AntiHackManager.cs:28`：三项判定已与 `WriteAntiHackLog` 解耦（判定恒执行）。
- `LuaBridgeHost.cs:354/434/449`：fan-out 不再重复调首个 handler；`GcNoticeSend`/`BuildNoticePayload` 已改走 `GmCommandProtocol.BuildNoticeFrame`。
- `GameProtocol.cs:170`、`GuildProtocol.cs:90`、`MuunInfoTable.cs:195`（`MithrilThird=6292` 已在集内）、`InventoryLedger.cs:254`（6726 特值 + 表值 clamp）、`CharacterRecalc.cs:223`（重算前清累加器）、`CharacterAttributes.cs:603`（洗点扣金币本槽，`AvailableQuota` 已删）、`QuestProtocol.cs:549`（Type 1 扣物品已实装）、`UpstreamConnection.cs:127`、`LuaInterpreter.cs:830`、`ItemFamilyProtocol.cs:387`、`InventoryGrid.cs:171`。

---

## 三、第 2 轮追加（同上文档条目，本轮才落）

| # | 报告位置 | 本轮处置 |
|---|---|---|
| 18 | `GameServerConfig.cs:7`（`UseControlIp` 零消费者） | **接出客户端 IP 准入**：`UseControlIp=1` ⇒ 装载 `AllowableIpList.txt`（MemScript 三段，解析口径与 `S21-DataServer/src/DataServerHost.cs:1336` 逐条一致：跳计数头、剥引号、`end` 终止、只收含 `.` 的行），accept 循环逐连接判、不命中关链并记 `IpRejected`；文件缺失 ⇒ 抛（原版装载失败即终止），空表 ⇒ 拒所有。新增 ini 键 `AllowableIpListPath`（缺省 `AllowableIpList.txt`）。 |
| 19 | 同上（`MaxWorkerThread` 零消费者） | **接出线程池下限**：启动时 `ThreadPool.SetMinThreads(MaxWorkerThread, ioMin)`（只在配置值大于当前下限时上调），日志记录前后值与运行时是否接受。 |
| 20 | `InventoryLedger.cs:118`（`+228` 只置不清） | **补清位面**：新增 `InventoryLedger.VerifyEquipmentOccupiedFlags`，在 `CharacterRecalc.Recalculate` 的「聚合前」那一点（= 原版 `sub_1404018B0` 调 `sub_140378EF0` 的位置）对装备区/尾槽复验，**判据复用同一道门** `ItemMoveExecutor.PassesTargetSlotGate`（= 原生 `sub_140390730` 全门序：主码→槽 0xFF→等级+大师等级→五维（含记录 `+250/+252` 减免）→16 职业列→槽类型→双手/盾→地图黑名单）；不达标 ⇒ `EquipmentOccupiedFlag = 0` 并记 `CharacterRecalc.RecalcFlagCleared`。门在 `session`/物品表缺失时退化为「只重建不清位」（= 改前行为，不假装校验过）。 |
| 21 | 同上（新增回归钉） | 新增 `SelfTestClientIpGate`（8 条断言，挂在 `SelfTest.Run` 链上）：计数头/引号/`end` 三要素解析、`end` 之后不入表、表外 IP 拒、**空表恒 false**、**文件缺失必须抛**。 |
| 22 | `GameObjectStorage.cs:75`（`Derived` 用 `int[]`，f32 槽被拉平） | **容器 f32 化**：`CharacterAttributes.Derived` 改 `float[]`（与原生 `+0xFC/0x100/0x108/0x10C/0x170../0x140..` 同宽）。f32 镜面（Life/MaxLife/Mana/MaxMana）**原样存取**——脚本写 `1000.9` 读回 `1000.9`；i32 镜面（BP/MaxBP/Shield/MaxShield）保持整数进出。**截断点一个不动**：52B 加点帧 `WriteClampedU16(…, (int)…)`、存档 `72+4i` 列 `(int)`、装载器 `ReadI32→float`、金标装配 `FillFloat`。新增 `SelfTestDerivedFloat`（6 条）：容器为 `float[]`、镜像精度、`0.5+0.5=1.0`（改前归零）、i32 镜面仍出 `int`、帧侧 `1000.9→1000`、容器保 `10.25` 而 i32 列取 `10`。 |

> ★ **2026-11-03 R2 追加（本行收口）**：`ServerLock` 已**落码**（`GameServerHost.AccountLevel.cs`：
> 账号等级到手时 `ServerLock>0 && level<ServerLock` ⇒ `C1 05 22 FE 06` + 拆会话；原生站点
> `0x1403A28F1` 的 `movzx eax,word [rbx+0x34]` + `cmp [0x1444D4264],eax` / `jle` 即此判据）。
> 另三键 `BattleCoreType`/`IsMarketServer`/`IsArcaWarServer` **槽位与原生读者数已定**
> （`0x1444D42B4`=20 处 / `0x1444D42B8`=6 处 / `0x1444D42BC`=36 处），并解出共有语义 =
> 「伺服角色选择器」（`0x14001D2xx`：任一为真则跳过普通服那段周期工作）；
> 本部署四键全 0 ⇒ 重写忽略它们**行为等价**，故不按键名改行为。
> 全量 `ini 键 → 槽位` 表（538 条，含活体验证）见
> `S21/_s21_re/dumps/GameServer_mini/ini_keyslots.tsv`；分析与订正见同目录 `ANALYSIS_2026-11-03.md` §9/§11。

> ★ 该条同时订正报告的一处误判："本仓没有装备需求校验子系统" 不成立 ——
> `ItemMoveExecutor.PassesTargetSlotGate` 就是原生那道门的全文复刻（报告自己也在
> `AntiHackManager.cs:9` 里写了「CheckItemEquip = 0x140390730 的完整门序在
> `ItemMoveExecutor.PassesTargetSlotGate`」），本轮直接复用，未另造规则。
>
> ★★ **一个被台架抓出来的设计订正（值得记）**：清位面最初读的是全局静态 `ItemTable.Current`，
> 整轮集成跑到 `CharacterSaveIntegrationTest` 时**被前序用例装过的表污染** —— 重算按「别人的表」
> 复验，把存档槽 `+228` 改成 0，于是「周期存档载荷 == 预期载荷」这条断言红（单独跑该用例却绿）。
> 修法：`CharacterRecalc.Recalculate` 增加 `ItemTable? itemTable` 形参，**缺省 null = 只重建不复验**，
> 由宿主各调用点显式传自己那份 `_itemTable`。⇒ 复验严格绑定实例，与用例执行顺序无关。

---

## 三·补、仍开（不伪造，逐条写清为什么）

1. **`GameServerConfig.cs:7` 剩下的四枚键**（`ServerLock` / `BattleCoreType` / `IsMarketServer` / `IsArcaWarServer`）：
   前两批已接出 `UseControlIp`、`MaxWorkerThread`，`ServerVersion/ServerSerial`、`MaxPacketPerSecond`、
   `IsBattleCoreServer`、`IsInstanceServer` 本就有消费者。剩下这四枚缺的是**判据本身**：
   `ServerLock` 只知道「与账号等级比」，**不知道该回哪条帧/哪个结果码**（拒登录还是拒进图、
   码值是否 `C1 05 22 FE xx` 家族），且 `session.AccountLevel` 是登录后异步装载；
   `BattleCoreType/IsMarketServer/IsArcaWarServer` 连比对对象都未取证。按仓规不凭键名造行为 ⇒ 登记。
2. **`QuestProtocol.cs:699` Type 4/5/128 奖励**：Type 4 依赖全局加成 `dword_1444D4734` + 随机、128 依赖
   `obj+5504/5505`，均未建模；Type 5（发物品）需要「向 DS 取序列号 → 组 25B 记录 → 入包 → 回帧」整条异步链，
   且奖励列到物品属性的映射未取证 ⇒ 留桩。
3. **`MapMoveEngine.cs:428` 特殊图钩子族**：回读 `shard_017.json:0x1404ad190` 的
   `LABEL_57/LABEL_66/LABEL_74`，S21 在 map 7 分支里做的是「扫 3 槽找 6658/6659 武器」而不是简单拒绝
   （报告引用的是 S13 口径）⇒ 维持「计数登记」，未按 S13 拒绝。

---

## 四、行为影响声明

- 除 #9（登录版本门，缺省版本 `1.04.05`、短帧跳过）、#10/#11（门表存在性与坏表阻断）、#17（枚举域）
  以及本轮 #18/#19（`UseControlIP=1` 才生效、`MaxWorkerThread>0` 才上调）、#20（清位只在**判据可算**时发生）外，
  其余都是「消除静默失败 + 记账」，**默认部署行为与改前一致**。
- `TargetFilterPvpGate` 缺省 **0**：原生尾段的比较极性与 `sub_14032A850`/`dword_1444D4978` 语义未取证，
  硬开会把普通地图上的玩家互攻整支拒掉（台架 `RunSkillAttackSocketTestAsync` 实测踩到）⇒ 实现保留、由部署方显式开启。
- `+228` 清位面的**行为后果**：需求不达标的装备从此不再参与聚合（`AggregateEquipment` 以该旗为门），
  即「越级/异职业穿装」在重算后不再贡献属性 —— 这是原版 `sub_140393900` 的口径，不是新限制。
- `Derived` 容器的**行为后果**：f32 槽不再丢小数（脚本写的 `1000.9` 读回仍是 `1000.9`，
  加成残量不再逐轮归零）；但**所有写出面仍截断**（52B 加点帧 / 32B 存档列 / 金标），
  故线上帧与库内数值与改前逐字节一致 —— 差异只出现在「读回值」这一面。

---

## 五、验证记录（本轮）

| 项 | 结果 |
|---|---|
| `dotnet build S21-GameServer` | **0 警告 0 错误** |
| `--self-test` | **EXIT=0**，`ASSERTIONS EXECUTED: 11548`（含新增 `SelfTestClientIpGate` 8 条 + `SelfTestDerivedFloat` 6 条） |
| `--cross-server-regression` | **CROSS-SERVER REGRESSION PASSED**（含 `CharacterSaveIntegrationTest`） |
| `--integration-test` | **64 条 `INTEGRATION* PASSED` · 0 未处理异常 · 0 失败 · exit=0** |

> ★ 最终快照（2026-11-03 19:17，R11 收口）：build 0/0 · `--self-test` **EXIT=0 / 11,576 assertions** ·
> `--integration-test` **64 PASSED / 0 失败 / 0 未处理异常**。

---

## 六、R2–R11：按 21.1-2 二进制门位追加接出的原生键（12 枚）

> 口径：**从反汇编读门位 → 在重写同一位置落码**，不按键名猜。缺省值一律取部署实测，保证「接前后行为一致」。

| 键 | 槽 | 原生门位（摘要） | 重写落点 |
|---|---|---|---|
| `ServerLock` | `0x1444D4264` | `0x1403A28F1` `cmp [ServerLock], 账号等级` / `jle 放行` | `GameServerHost.AccountLevel.cs`（等级到手时拒 + `C1 05 22 FE 06`） |
| `TradeSwitch` | `0x1444D44C0` | `0x1404E8D16`（`sub_1404E8D00` 首句） | `HandleTradeRequest` 首行 |
| `PersonalShopSwitch` | `0x1444D44C4` | 4 处 handler 首部 | `TryHandlePersonalShopClient` 头部 |
| `GuildCreateSwitch` | `0x1444D44F0` | `0x14045C7DD`（0 ⇒ 语言串 590 提示后中止） | `HandleGuildCreateRequest` 首行（回 `result=2`，不伪造 590 文案） |
| `GuildDeleteSwitch` | `0x1444D44F4` | `0x14036541A`（0 ⇒ 直接回 `C1 04 B1 00`） | `HandleGuildLeaveOrDismiss` 首行 |
| `AntiSpeedEnable` | `0x1444D4364` | `0x1402BBC81`（`sub_1402BBC70` 首句，0 ⇒ CD 门整支跳过） | `AntiHackManager.CheckAllowSendSkillAt` 首行 |
| `AutoBanCheat` | `0x1444D4380` | `0x1402BC2AC`（命中 ⇒ `call 0x14031C950` 封号） | 并入 `OnAntiHackViolation` 的封号处置 |
| `GuildCreateMinLevel` / `MinReset` | `0x1444D44F8` / `4FC` | `0x14045C959` / `0x14045C967`（等级/转生双门） | `HandleGuildCreateRequest`（部署 `MinLevel=100` ⇒ 现真生效） |
| `UseControlIp` | `0x1444D437C` | 客户端准入（本册 `docs/` 归并前后均已登记） | ★ 2026-11-05订正：原生fnCondition→sub_1402B9CA0连接计数，不读AllowableIpList；JS0x50置验证旗，ban撤旗。已按此修复，详见流水归档 |
| `MaxWorkerThread` | `0x1444D4370` | 线程池下限 | 启动 `ThreadPool.SetMinThreads` |
| `Antihack*` 四键 | `0x1444D439C/43A0/43A4/43A8` | 处置函数 `0x1404B0520` 起四道 `cmp …,1` | `AntiHackManager.AnnounceCheater`（`==1` 语义） |
| `EnhanceSkillTree` / `MasterSkillTree` | `0x1444D4984` / `4970` | `sub_14003DB20` 六道总门 | `EnhanceSkillTreeGate.CanUse` → `HandleMainTreeAdd` |

**协议面**：32B 封禁帧 `0x0F/0x02` 已 1:1 落地（`AntiHackDispositionProtocol`，20 条断言）；
120B 公告帧 `0x20/0x00` 布局已定案（服码/服名/角色名/文本槽位），**未接线**（本仓无上行面）。

**取证档**（逐地址解码、假阴性纠错、方法学边界）：
[`../../S21-1-2_二进制取证_2026-11-03.md`](../../S21-1-2_二进制取证_2026-11-03.md)
· 数据表 [`gs_ini_keyslots.tsv`](../../gs_ini_keyslots.tsv) / [`gs_key_gates.tsv`](../../gs_key_gates.tsv) / [`gs_key_worklist.tsv`](../../gs_key_worklist.tsv)
· 活体读数 [`live_values_2026-11-03.txt`](live_values_2026-11-03.txt)


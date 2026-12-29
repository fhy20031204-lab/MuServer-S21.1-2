# GameServer 代码地图

整理复核：2026-10-30。本文承载代码职责和机器断言；当前业务完成度与开放项统一查 [GS 缺口总账](GS缺口总账_2026-10-25.md)，原生布局及算法查 [协议与取证手册](GameServer_协议与取证手册.md)。旧缺陷描述、逐轮追加和过期施工顺序已移入 [压缩原文](evidence/gs-doc-consolidation-20261030/整理前原文.zip)。

## 〇、使用方式

按职责查 §二；按生产接线查源码符号及主账。§二规模与 §六零引用的数字仍为机器承载快照，是否新鲜以对应检查脚本结果为准，不作业务覆盖率。

## 一、生产接线核对

早期“0x22 生产不可达”已修复，不能继续排工。

★ **2026-11-01 复核**：当前功能与开放缺口统一见 [GS 总账](GS缺口总账_2026-10-25.md)。QuestWindows 已有装载但缺数据/业务腿，混沌合成入口已有但箱体门恒阻断；不得沿用“整族未落”或“有 handler 即可用”。§二保留逐文件职责与机器锚点；验证结果只维护总账 §四。

## 二、逐文件清单（449 个 / 162,600 行）

按当前磁盘直出。六组 = 规模工具 `tools/gs_size_census.py` 已登记成员，★ 2026-10-30 第六轮收尾起 **成员级精确闭合**（不再有「未分组成员」一节）。职责用于定位，生产接线和余支以主账为准。

### （1）骨架 / 宿主 / 网络层 123 个 · 44,510 行 · 27.4%

| 文件 | 行数 | 职责 |
|---|---|---|
| `GameServerHost.Pentagram.cs` | 143 | G-43 五芒星宝石联动；职责与验证边界见同名源码及主账 |
| `GameServerHost.Mining.cs` | 547 | G-50 采矿三支处理器：00 门阶梯（工具不合=18）→扣耐久→掷点→双侧互指状态，**只承诺不给物**；01 = SuccessRecv 才是交付腿（表行按 (Index, 我 Stage) + ItemOverlap 拆分）→清场；03 清场不出帧。未建模腿（DS 旗标/任务 23 计数/可收物）显式登记 |
| `GameServerHost.cs` | 8,647 | 唯一分发中枢：3 路上游 + 客户端路由；★ 2026-11-05 G-49：选角装载腿补 `obj+332/336 ← DefaultClassInfo 第 10/11 列（F32）`；G-52：接 `F3 26`（BattleCoreNotice）/ `F3 60`（effect 292 摘除态）/ `F3 E3`（主技能选择，`HandleMainSkillSelect`） |
| `GameServerHost.DataPlaneB1.cs` | 89 | R140 B1：按 `[PathInfo]` 键装载 SocketItemType/SocketItemOption/380ItemOption/ItemOptionWing/ItemStack/PeriodExtendableItem/RingDurabilityDecrease 并安装 ItemGradeOption |
| `GameServerHost.DataPlaneB2.cs` | 90 | R140 B2：Muun 三表 + MonsterSoul 两表 + WingExchange + GoblinCombination（Goblin 只读 Enabled） |
| `GameServerHost.DataPlaneB3.cs` | 88 | R140 B3：Harmony 两表 + Pentagram 三表 + ElementalMixRate + ErrtelMastery |
| `GameServerHost.DataPlaneB3b.cs` | 25 | R140 B3b：ElementalUpdrade 单件装载 |
| `GameServerHost.DataPlaneB4.cs` | 101 | R140 B4：分解 + 大师四表 + Socket 组合两表 + ItemEquipment 装载 |
| `GameServerHost.DataPlaneB5.cs` | 99 | R140 B5：翼属性 + 耳环 + Guardian 两表 + Artifact + 收集 + WingCore + LegendaryItem 装载 |
| `GameServerHost.DataPlaneB6.cs` | 47 | R140 B6：ItemOption + SetItemOption 装载；★ R198 追加 ItemDrop 特殊掉落 72B 表装载（消费者 `sub_140389F20` 仍受 G-02 速率表阻塞） |
| `GameServerHost.DataPlaneB7.cs` | 52 | R167 B7：ItemToolTipLevel + ArchangelUpgrade —— 52 张表最后两个装载器收口（前者 GS 零读者，后者消费者 sub_1402F2260 待合成窗建模） |
| `GameServerHost.ItemDecomposition.cs` | 230 | R199：CG 0x35 分解门序/扣 Zen/清槽/5B+12B 回帧/235 取号（`sub_1402448D0` / `sub_140244230`） |
| `GameServerHost.Coint.cs` | 196 | R168：S21 ItemCoint 回帧（`sub_140313F60`）—— 四段会话校验 + 结果码 0/1/2 → 语言消息 734/735/736；★ R192 成功支接 235 造物（`RequestCointItem`）|
| `GameServerHost.EnhanceSkillTree.cs` | 409 | R170：DG `0x0D/0x31` 回帧（`sub_14028F1A0`）—— 四段会话校验 + 一次性门 `obj+4368` + 点数/120 槽/40 槽落值 + `+228` 旗重建 |
| `GameServerHost.ChaosMix.cs` | 57 | R174：CG `0x86/0x91` 门序接线（12 道门的前 7 道用已建模字段；门 8~12 的指针域未建模 ⇒ 停在门 8，对外行为不变）|
| `CombatPipeline.cs` | 1,671 | P1 战斗管线骨架（第九十四轮）：HitJudge/TargetFilter 复刻 + ApplyDamage 契约 + 爆炸族 ×2 全文复刻 |
| `GameServerHost.Trade.cs` | 1,391 | 职责见同名源码 |
| `GameServerHost.ShopPurchase.cs` | 1,276 | 商店购买/提现/账号归户，Zen 净价费率改用原生键 PersonalShopMoneyCommisionRate（旧自造键留回退） |
| `GmCommandHandlers.cs` | 1,233 | 已实现命令的执行器，权限、字段与回帧边界见各函数注释 |
| `GameServerHost.EXDataServer.cs` | 1,173 | GS↔EXDataServer 宿主链路（G4 补全轮）：三个客户端入口接上行（0xEF 组队匹配 10 支 / 0x7C 个人商店 / 0xBF/00 helper）+ 回帧 HandleExOuterReply 翻客户端 0xEF |
| `ClientListener.cs` | 1,292 | accept / 解帧 / 会话字段族（★ R143 删同址影子 `AvailableQuota`，金币只剩 obj+216 一份真值） |
| `FrameGolden.cs` | 955 | RunCommand |
| `GameServerHost.EventActivity.cs` | 1,277 | 入场拒绝原因（原版每类拒绝都是**裸 return 不回帧**或回一条状态帧， 本仓先把「为什么没放进去」记成可断言的值；具体回帧形状仍待取证 ⇒ 不外发） |
| `GmCommandProtocol.cs` | 901 | GM命令tag、解析、权限与分派 |
| `ExDataServerOuterProtocol.cs` | 872 | GS↔EXDataServer 线帧层（G4 补全轮）：0xA4/0x17/0xBF 上行 C1 形与 0x7C 上行 C2 形共 26 支 builder + 裸回帧解析（Reply.ClientFrames） |
| `GameServerConfig.cs` | 1,281 | Common.dat与部署配置装载；★ 2026-11-05 G-52：补 `BattleCoreNotice`（原生槽 `0x1444D42AC`，F3 26 唯一载荷源） |
| `EventLoop.cs` | 804 | 宿主已实例化并驱动活动tick/阶段；完整活动成功链与完场奖励仍缺 |
| `EventStateMachine.cs` | 247 | G-29 后续刀：活动状态迁移层（OpenMU `GameLogic/StateMachine.cs` + `State.cs` 移植，MIT；`State` 名被 `MonsterAiAutomata` / `ObjectContributionLedger` 占用 ⇒ 改 `EventTransitionState`，`Nito.AsyncEx.AsyncLock` 换 `SemaphoreSlim`）。定位 = 补 `EventLoop.cs` 三件骨架之外的「迁移」这一层，**调度器不重建**；排期开门与完场奖励仍由活动侧承担 |
| `GameServerHost.Warehouse.cs` | 797 | 仓库 DS 读写、会话状态与客户端回程 + |
| `JoinServerLinkProtocol.cs` | 519 | GS ↔ JoinServer 链路协议族（2026-10-25 JS 联动修复轮）—— 证据全部来自 ida_pseudo/GameServer_pseudo 的 GS→JS 发送原语 sub_1404DF4C0(&amp;unk_1492C4770, …) 全量调用点反查，与原版 JS 回帧分派器 sub_1403 |
| `Program.cs` | 617 | 专项测试/采集入口及宿主启动（含 `--loader-b7-test`） |
| `GmCommandContext.cs` | 504 | GM身份、设置、目标查找、发帧与关闭会话上下文 |
| `GameServerHost.NpcShop.cs` | 542 | NPC 商店宿主面（G-34）：ShopTable 持有 + 商店目录解析（配置→BaseDirectory/Data/Shop→ShopManager 同级） |
| `GameServerHost.SkillCalc.cs` | 475 | SkillDamageCalc.lua 宿主装载与 TryCompute 调用入口 |
| `FriendReplyProtocol.cs` | 424 | 原版好友、名册与邮件结果帧和状态上下文 |
| `GameServerHost.ShopWithdraw.cs` | 421 | 个人商店提现与货架回收回程（owner 校验 + 提现额门） |
| `GameServerHost.MonsterCombat.cs` | 361 | 玩家快照、普通物理攻击入口、怪物事件出队 |
| `GameServerHost.ChatDataServer.cs` | 406 | 0xFD/0xE9 回程消费者：禁言计时、屏蔽名单、信箱落袋 |
| `GameServerHost.GuildDataServer.cs` | 512 | Guild↔DataServer request/response lifecycle, pending correlation and reply routing |
| `GameServerHost.Shop.cs` | 422 | 个人商店 0x7C 登记/列出/关店宿主支 + 四条 EXDS 上行 SendExUplink 生产发送点 |
| `ShopTable.cs` | 360 | NPC 商店数据面（G-34）：ShopManager.txt（Index/MonsterClass/Map/X/Y，*=通配）与 Data/Shop/NNN - *.xml（TabInfo→120 位×312B 商品）装载 |
| `MonsterAiAutomata.cs` | 473 | 一拍自动机裁决的结果 |
| `TransportCipher.cs` | 347 | 客户端 ↔ GS 线路密码层（刀 1A/1A-2/1B）：外层仿射（A=0xDB B=0xC0，全帧）+ C3/C4 DESX 信封（24B 键，明文[0]=计数器、末字节=垫数）+ 上行 C1/C2 XOR32 链（无例外，登录帧同样过链） |
| `MonsterSimulation.cs` | 339 | 普通近战 AI、代别与贡献记录、基础物理伤害 |
| `GameServerHost.Party.cs` | 289 | 组队邀请、接受、成员清理与经验分配 |
| `GameServerHost.EventItemBag.cs` | 287 | EventItemBag 消费入口：classic 袋与 Ex 袋逐条 Config 出货、Ruud/地面 Zen/物品三分支、DropType 20 |
| `GameServerHost.QuestDataServer.cs` | 285 | DS 任务数据读取/写入与计数回程 |
| `DataAudit.cs` | 262 | 数据面审计（--data-audit）—— 把「缺件 = 静默空转」变成「启动即报」 |
| `GameServerHost.RewardOutbox.cs` | 258 | 职责见同名源码 |
| `UpstreamConnection.cs` | 252 | 外连 DS/JS/EX |
| `AntiHackManager.cs` | 520 | 10 个方法；反作弊四门已接；★ 2026-11-01 R160：`CheckConditionForJumper`（原码 `sub_1402BC930`）已按一手伪码落码并锁真值表，生产暂不可达（普通攻击支卡 0x10 帧[8..9]，G-33）；普通走路 CheckJuper 仍跳过、Hack 四件未接 |
| `AntiHackDispositionProtocol.cs` | 72 | 反外挂处置帧层：32B `0x0F/0x02` 封号帧（名字 GBK 10B + NUL、对象号 LE@0x18），四键处置的协议面 |
| `EnhanceSkillTreeGate.cs` | 82 | 强化树六道总门（`sub_14003DB20`）：两键 + 等级/转生/大师等级三段阈值的纯判决 |
| `MonsterWorld.cs` | 260 | 普通怪物/NPC resident 生产、死亡与原槽再生 |
| `GameServerHost.RewardPlan.cs` | 245 | 击杀奖励计划：三支分配算式（sub_1403FA570 传统组队 / sub_1403FB380 renewal / sub_1403F95B0 非组队）+ 每图倍率 + 提交前逐条重校验 |
| `EventSwitchListProtocol.cs` | 232 | 职责见同名源码 |
| `ClientCodeRemap.cs` | 221 | 客户端码→内码归一化表 |
| `GameServerHost.ShopRecovery.cs` | 221 | EX30-01: the automatic consumer for the GS-side purchase recovery journals. journals every purchase whose EXDS decision could not be applied to a live buyer as  |
| `EventEntryLimitProtocol.cs` | 260 | 职责见同名源码 |
| `GameServerHost.GuildChat.cs` | 214 | 公会/阵营聊天上行与 $ 同家族扫描、Gens 查询 |
| `FavoriteWarpProtocol.cs` | 207 | 职责见同名源码 |
| `GameServerHost.Chat.cs` | 259 | 聊天运行时、普通/队伍转发与命令分派 |
| `GuildDataServerProtocol.cs` | 295 | Guild↔DataServer frame codec and correlation protocol |
| `GameServerHost.CharacterSave.cs` | 198 | SaveCharacter / 暂存与重试发送 |
| `EventEnableGate.cs` | 193 | 职责见同名源码 |
| `BossBattleProtocol.cs` | 223 | 职责见同名源码 |
| `GameServerHost.ItemSerial.cs` | 257 | 地面物品序列号 DS 请求与回程接线；★ R192 加 235 背包直投落格与 22B/18B/12B 回帧 |
| `EventSchedule.cs` | 198 | 职责见同名源码 |
| `GameProtocol.cs` | 187 | 常量表 + Observe + DEVS 构帧 + SwallowedPacketProtocol（第八十八轮新增，12 个 L0 近免费码的忠实建模） |
| `MonsterSkillCasting.cs` | 170 | 一次怪物施法决议要用的三张表拼起来的那一组数（全从表里读，不写死） |
| `ChatDataServerProtocol.cs` | 169 | DS 聊天辅助帧（禁用/屏蔽/信箱）字节契约与解析 |
| `GameServerHost.SaveOutbox.cs` | 263 | 存档 outbox：DS 不可达时落盘保留与归属防重 |
| `GameServerHost.DataServerPush.cs` | 163 | DS 主动下推族的 GS 消费：F3/00 周活动属性、BC/12 狩猎记录回写对象 m_btHuntingRecordInfoUserOpen |
| `GameServerHost.JoinLink.cs` | 144 | 职责见同名源码 |
| `MonsterSpawnData.cs` | 155 | S21 MonsterList / MonsterSetBase XML 装载 |
| `GameServerHost.PlayGuide.cs` | 149 | 职责见同名源码 |
| `GameServerHost.BattlePass.cs` | 144 | BattlePass 选角读腿：DS 90/20 翅膀兑换 + 90/00 赛季日任务，4D/38→C2 … 24 30 日任务列表出帧 |
| `GameServerHost.Monsters.cs` | 140 | 普通刷点装载、配置降级及 100ms 世界 tick |
| `GameServerHost.MonsterRewards.cs` | 138 | 死亡去重、普通单人经验、任务钩子及金币 |
| `ChatProtocol.cs` | 139 | 0x00聊天帧解析/构造、屏蔽名单匹配 |
| `GameServerHost.BossBattle.cs` | 153 | 职责见同名源码 |
| `GameServerHost.CharacterExtensions.cs` | 130 | 选角期角色扩展读腿（QuestGuide 10/80、QuestWorld 10/00），64 位读世代号 + 断线清理 + 15s×4 重试 |
| `GameServerHost.UpstreamReplies.cs` | 127 | EXDS回程订阅、会话/角色校验、状态与费用应用 |
| `GameServerHost.Respawn.cs` | 124 | 用户复活 tick：TickUserRespawn（原版 sub_1403EF580 的 1→2 置位）+ ApplyRespawnFields（0x1403EF9A0 LABEL_103 字段序） |
| `MonsterProtocol.cs` | 115 | 怪物/NPC appear、动作、伤害和死亡帧构造 |
| `MonsterSpawnDirectory.cs` | 112 | 显式地图白名单的刷怪目录装载与缺件/歧义诊断 |
| `GameServerHost.DeathRecovery.cs` | 105 | 死亡经验恢复：F2/05 208B 列表消费 + 有有效期记录时发原版 C1 04 24 02 提示 |
| `SwallowedPacketProtocol.cs` | 102 | 原版分发器确认的静默客户端码及子码分类 |
| `GuildChatProtocol.cs` | 100 | 公会聊天 DS wire：0xE0/50·51（各 88B）与 0xE0/38 公告持久化 |
| `PlayGuideProtocol.cs` | 99 | 职责见同名源码 |
| `GameServerHost.Whisper.cs` | 95 | 私聊/跨服私聊（0xB2 / 0x72·0x73）与屏蔽门 |
| `GameServerHost.AccountLevel.cs` | 94 | JS 账号等级查询上行与回包（1403A3970 布局） |
| `LabyrinthLeagueIntegration.cs` | 78 | 迷宫联赛：CG 77/18 → DS 77/08 192B 按 pending 关联号消费 → 客户端排行投影 |
| `GameServerHost.AmsDataServer.cs` | 71 | 选角后 AMS 读取、DS 回程与长 C2 0xFD 保存 |
| `PartyExperience.cs` | 71 | 纯算式件：传统池 / 特殊职业组合（7 传统 + 4 renewal）/ renewal 分享，输入为快照不改角色 |
| `UpstreamReplyProtocol.cs` | 70 | C1-C4与DS 0x38封套校验、EXDS E1解封装 |
| `GameServerHost.CashShop.cs` | 70 | 商城余额读腿：CG 0xD2/01 → DS 18/00 → C1 1D D2 01 三币余额（按原版转 double） |
| `GameServerHost.PeriodicItems.cs` | 179 | 普通周期物品18/05查询/回填、D2/12通知、部分回复重试与会话清理；保存/到期处理未接 |
| `SupportSkillBuffs.cs` | 69 | 一次成功算出的支持型技能数值（原版效果记录 obj+1960 里那一行的**已知三项**） |
| `GameServerHost.Notices.cs` | 69 | 全服喇叭/公告三支（tag 14/22/32） |
| `NoticeProtocol.cs` | 82 | 0x0D 通知与 0x20/0x21 公告帧构造（GBK 正文） |
| `QueryManagerDataServerProtocol.cs` | 63 | 0x28/09、0A DEVS 解析与客户端 ED 回复帧 |
| `GameOptions.cs` | 57 | 重写侧 5 键 |
| `WhisperProtocol.cs` | 57 | 私聊查询/投递/回执帧（原生 14041B9E0 链路） |
| `ServerLog.cs` | 81 | LOG / PACKET_LOG 双写 |
| `AmsDataServerProtocol.cs` | 52 | AMS 0xF8/00 查询、0xF8/01 写入帧及回复投影 |
| `GameServerHost.QueryManager.cs` | 52 | DS QueryManager 0x28/09、0A 通知消费与会话校验 |
| `IniDocument.cs` | 51 | 扁平 INI 解析 |
| `MonsterRewardMapRates.cs` | 85 | MapManager.txt 16 列的每图倍率表（sub_1403AFEA0 68B 行）；★ 2026-11-02 兼做 G-10/11 地图开放门数据源（`+0` Index / `+56` GensBattle，`Current/Install/IsGateClosedToNonGens`） |
| `GensFamilyProtocol.cs` | 47 | DS 0x11/02 Gens 查询/应答（56B，Family@44） |
| `GameServerHost.CharacterRequests.cs` | 46 | 角色操作族 pending + 超时投递纪律 |
| `HeadCensus.cs` | 45 | (head,sub) 计数 |
| `GuildCreatePendingTracker.cs` | 42 | Pending guild-create correlation and timeout state |
| `GameServerHost.RecognizedSubcodes.cs` | 38 | 已识别客户端子码的宿主分流与副作用处理 |
| `GameServerHost.PersonalCode.cs` | 33 | 账号个人码门 —— 一手 sub_1404A9040(sessionIndex, supplied, 10) |
| `GameServerHost.MapRouting.cs` | 32 | 地图→目标服路由判定（MapServerRoutes） |
| `GameServerHost.NumericConsumers.cs` | 21 | 数值表消费接线面：把 Character.dat 等装载结果挂进生产判据的挂点（当前 20 行，只承载已接的两族） |
| `QuestWindowsManager.cs` | 51 | R167 转正：19 行死桩 → 真装载器（`[PathInfo] CustomQuestWindows` → `QuestWindowsTable`，生产入口 `LoadDataPlaneB7`）|
| `AssemblyInfo.CrossServer.cs` | 2 | InternalsVisibleTo(MuServer.CrossServer.Tests) 可见性声明 |

### （2）角色 / 属性 / 选角链 28 个 · 10,884 行 · 6.7%

| 文件 | 行数 | 职责 |
|---|---|---|
| `CharacterInfoTable.cs` | 2,058 | GameServerInfo - Character.dat 装载器（总/逐职业/对阵/决斗倍率族 + 反射/Gens/元素面） |
| `QuestProtocol.cs` | 984 | 任务状态位图协议面（第一百零七轮）：CG 0xA0/0xA2 |
| `QuestObjectiveHooks.cs` | 672 | 老任务击杀推进、掉落意图及等级变更通知 |
| `CharacterAttributes.cs` | 800 | 五维双段 + 派生八项 + 洗点编排（★ R144：经验写回 `LevelExpCurve` = 原版 `qword_14482BB78` 的下标换算） |
| `CharacterOpsProtocol.cs` | 921 | 建/删/选 + 改名(0x16→head 0x0B)/选项存档(0x30→head 0x33) 的 Request+Reply；★ 2026-11-05 G-52：`F3 26` 8B、`F3 60` 5B、`F3 E3` 12B（`C1 0C 55 94`）三条回帧构造器 |
| `EquipmentAppearance.cs` | 470 | 40B 记录 [15..33] 位打包 |
| `MovementProtocol.cs` | 527 | 走路 + 心跳协议面（第一百轮 + step7）：CG 0x10/0x0E/0xD7 帧构造与守卫谓词（C1 07 4C 广播帧 / C1 03 0E 回帧 / CC 族限速 / ±15 距离门 |
| `CharacterRecalc.cs` | 808 | 装备属性重算引擎（第 69~70 轮）：复刻 ObjectManager::CharacterCalcAttribute（sub_1404018B0）；★ R193/R194/R195 接 pass#10/#11/#15 |
| `ObjectContributionLedger.cs` | 208 | 重算 pass 对象偏移「贡献差值」账本 —— 多 pass 累加同一偏移时互不覆盖；三通道 = int / float / **byte**（R186b 新增字节通道，供套装追加 pass#3 的选项 248..254 落点 1105..1109，字节加自然截断且跨轮幂等） |
| `CharacterSaveProtocol.cs` | 418 | 选角回复快照与 0x30 角色存档请求布局；果实 +6394/+6396 读运行值 |
| `MasterSkillTreeProtocol.cs` | 326 | 大师技能树协议 + 宿主腿（G-20）：DS 0x0D/00 读取（424B，CharacterIndex@48）/回包（ML@44·MP@48·EXP@56·blob@64）解析、0x0D/30 存档（技能块 360B 原样回写）、C1 06 7E 03 升级帧 |
| `CommandResetProtocol.cs` | 314 | 0x0F/00 洗点 DG 判据；★ R143 `TryDeductQuota`→`TryDeductMoney`（原码判的就是 obj+216 金币） |
| `AddPointProtocol.cs` | 271 | F3 06 加点 + 52B 回帧 |
| `MonsterRewards.cs` | 313 | 公式经验、升级应用和奖励帧构造；含 `FruitMaxPoints`（原生 `sub_1400059E0` 闭式建表 + `sub_14035D440` 读者，2026-11-04） |
| `JoinAuthProtocol.cs` | 324 | F1 01（内码）→ JG 120B → 5B 回帧 |
| `CharacterListProtocol.cs` | 313 | F3 00 列表 CG↔DG |
| `QuestObjectiveTable.cs` | 219 | Quest 需求表（第一百零七轮续二）：原版 unk_14434C038（124 B/条 = 31 列×4）的重建，装载器 sub_140429830（MemScript 空白分词器） |
| `QuestRewardTable.cs` | 197 | Quest 奖励表（第一百零七轮续八）：sub_14042AA60 装的 QuestReward.xml → 116 B/条（29 dword） |
| `QuestProgressTable.cs` | 151 | 任务进度表（第一百零七轮续六）：原版 sess+1904 指针指向的 8 B/条 数组（[0]=任务 idx · [1]=进度计数），索引 = 124 B 记录的 Number 列 |
| `QuestTable.cs` | 150 | Quest 定义表（第一百零七轮续二）：原版 unk_144340C78（92 B/条 = 28 头 + 16 职业×4）的重建，装载器 sub_140421950 |
| `QuestKillCountProtocol.cs` | 107 | DS 任务击杀计数帧的构造与解析 |
| `LabyrinthLeagueProtocol.cs` | 91 | 迷宫联赛 77/18/77/08 帧族与 32B 行逐字段投影（11B name + 5B pad + 11B score/rank/class + 5B pad） |
| `CharacterCreationLimitTable.cs` | 66 | 建角上限表（第九十九轮）：装载 Data/Character/CharacterCreationLimit.xml（Enable/MaxCharacterCreateLimit）→ 列表帧 [11] 与建角门 |
| `CharacterDamageRates.cs` | 42 | Character.dat 的总 PvM/PvP、逐职业、16×16 对阵与决斗倍率进生产伤害 |
| `MainCheckProtocol.cs` | 37 | CG Main CheckSum（内码 0x03；真客户端 wire 码 = 0x02，观测 ×6，形态 10B） |
| `DeathRecoveryProtocol.cs` | 36 | 死亡恢复 F2/05 回程 208B（次数/时间/160B RecoveryList）与 F2/06 只写支布局 |
| `CharacterExtensionProtocol.cs` | 35 | 角色扩展 DS 帧布局：10/80 QuestGuide 请求/回程的字段序与重排后账号/slot/token |
| `RuudSaveProtocol.cs` | 26 | Native sub_140438AF0 (Ruud save caller) builds a 28-byte DEVS head 0xEA request: Name at packet offset 10 and RuudMoney int32 at offset 24, then submits it thro |

### （3）物品族 + effect 码族 145 个 · 43,722 行 · 26.9%

| 文件 | 行数 | 职责 |
|---|---|---|
| `PentagramJewelLinkProtocol.cs` | 196 | G-43 五芒星宝石联动；职责与验证边界见同名源码及主账 |
| `MiningProtocol.cs` | 180 | G-50 采矿族帧层：0x4C 三支请求解析、20B/14B/8B 三条回帧（byte1==长度不变量已钉）、Stage→产物号十档白名单、界面字 0x4C0 形态、计数 |
| `Viewport.cs` | 2,082 | 视口槽 —— 原版 6 B/槽的最小像（第五十四轮取证、第五十五轮实装）： [0] state · [1] type · [2..5] number |
| `SkillInfoTable.cs` | 1,244 | GameServerInfo - Skill.dat 装载器（251 键：ManaShield/Greater*/Heal/Defense 公式常数） |
| `ItemFamilyProtocol.cs` | 1,277 | 7 一级码帧层 + 回帧常量；★ R192 加 235 直投 18B 选项帧 |
| `ChaosMixInfoTable.cs` | 1,026 | GameServerInfo - ChaosMix.dat 装载器（371 键：合成机开关/宝石/符石/翅膀上限等） |
| `GuildProjection.cs` | 1,024 | GS 侧公会投影（guild projection）—— 复刻原版 GS 进程内的公会对象层 （+700 公会号 · +704 公会对象指针 · +1164 状态字 · +796 待定对端 · +1368 bit0 允许入会旗），使 的 15 个 CG 码能**针对真实公会状态** 求值，而不是恒落「无公会」世界同态失 |
| `ItemDurability.cs` | 852 | 职责见同名源码；★ R194 加 `+261` ItemGradeOption 命中旗 |
| `InventoryLedger.cs` | 1,012 | 槽账与派生；★ R168 订正 `CountByItem`（原码 `sub_14038FE90`：覆盖 `0..n172-1` = 76/108/140/172/204 槽，可堆叠取 +36 f32，等级可过滤） | 
| `CustomInfoTable.cs` | 785 | GameServerInfo - Custom.dat 装载器（59 访问口：挂机/CustomStore/Arena 开关与参数） |
| `TeleportProtocol.cs` | 765 | CG 0xBF 0x85/0x86 传送双子码帧层（第四十七轮）：6B 回帧 C1 06 55 55 [type] [result]（常量 0x555506C1）· 28B 查询帧布局文档化（生产不发，帧头原版为栈残留）· 等级窗/金币 ×50/Gate 有效性纯函数 · |
| `MapMoveEngine.cs` | 804 | 地图移动引擎 + RegenOk 握手（第五十二/五十三轮）：原版 sub_1404AD190（Lua 名 gObjMoveGate）全门序；★ 2026-11-02 G-10/11 地图开放门已建模（MapManager +0/+56 · 229 号消息 · LABEL_301/302） |
| `EventItemBagTable.cs` | 730 | EventItemBagManager 装载（原版 sub_140388970，32,136B/记录布局）+ 424 袋登记 |
| `EquipmentAggregator.cs` | 724 | 装备合计聚合器全表（第 71 轮）：原版 sub_140354C90（卸）/ sub_1403537F0（穿） |
| `ItemMoveExecutor.cs` | 766 | 0x24 背包→背包执行器的三种终态（原版 sub_140394300 的返回值 + &amp;a5 旗语义）；门 4½ = 时效件终局支（`sub_1403995A0:176..183`）；★ R192 满堆换码接 235 直投 |
| `CustomJewelTable.cs` | 661 | 0x26 宝石兜底链 |
| `EventInfoTable.cs` | 640 | GameServerInfo - Event.dat 装载器 + BC/DS/CC/ITL/Doppel/IG/迷宫/Raklion 键面登记 |
| `EventMapEntryInfoTable.cs` | 165 | EventMapEntryInfoManager.xml 装载器（实例服 0x9A 档位；sub_140209D60 的 EventInfo/LevelInfo + 16 职业旗） |
| `SectionDataFile.cs` | 234 | ★ R171：`Data\Event\*.dat` 一族通用的无类型分节件读者（节号行 / 首条 `//` 列名 / 值行 / `end`；`*` 与 `0x` 基同原生读者）。节号**无**全局语义，列语义交各活动表类 |
| `BloodCastleEventTable.cs` | 387 | ★ R171：血堡件类型化读面（节 0 四相位 / 节 1 十二行七列排期 / 节 2·3 经验·金币对 / 节 4 Gate·Statue 耐久）+ `BuildScheduleSlots`；`Days()` 按 `DoW` 列折算（2026-11-03 修：曾误读「几号」列 ⇒ 显式星期排期整条折空被丢）；路径走原生 `[PathInfo] BloodCastle`（Path.dat:77） |
| `BossBattleEventTable.cs` | 332 | ★ R172：BossBattle 件面（根属性 5/0/5/0 · Schedule · 五只 Boss 14 字段（MaxLife 落 long）· 三条任务，未用槽位留 -1）+ `BuildScheduleSlots`；路径走 `[PathInfo] BossBattleEvent`（Path.dat:123）。件内 `-1` 即 sub_140439110 的空槽哨兵本体 |
| `BossBattleEventInstance.cs` | 124 | ★ R172：`dword_144CEFFB0` 等价旗（**默认 false**，置 1 腿逐相未取证故不猜）+ 50 槽占用表 / `OccupiedCount`（空槽哨兵 `> 0x658F`）；入场腿 L78 靠它把「沉默」改回原生的 code −1 |
| `GameObjectSkillTables.cs` | 678 | 大师 / 强化 / 强化被动 / MagicField 四张表注入模型：两条 120×32B 对象数组 + 三张显式全局表注入点 |
| `ItemTable.cs` | 645 | TryGetSize（Item.xml 宽高）+ |
| `EventItemBagXmlLoader.cs` | 591 | Data/EventItemBag/*.xml 424 件逐件解析（Config / ConfigEx 两级记录布局） |
| `GuildProtocol.cs` | 553 | 公会码族（地址簇 0x140364770..0x140367CD0，2026-09-29 地址簇批次）—— **15 个 CG 一级码的帧层** |
| `TradeAntiDup.cs` | 548 | 职责见同名源码 |
| `FriendProtocol.cs` | 544 | 好友上行11码与EXDS E1封装，邮件D130字段已重建 |
| `SkillTableXmlLoader.cs` | 540 | 大师技能表真实数据源装载器（第三十六轮 A 刀）：Skill.xml 写记录头（+0/+276 Radio/+340 SkillUseType/16 职业标志）+ MasterSkillTree.xml 写 16 个职业块（+408+136×Class） |
| `TradeSession.cs` | 527 | 职责见同名源码 |
| `TeleportTables.cs` | 475 | 传送表双模型 + 双装载器（第四十六轮）：Gate 1000×56B 直索引（Gate.xml，14×i32）+ Move 100×72B（Move.txt，MemScript 词法 *⇒−1） |
| `MapGroundItems.cs` | 456 | 300×344B 地面容器 + 状态机 |
| `MapCollisionTables.cs` | 412 | 地图碰撞位图刀（第五十轮）：MapAttribute.xml 装载器（145 图，MapNumber>0xF4 拒同原版）+ TerrainBitmap（.att 头 [忽略][宽−1][高−1]，格子 x+width·y，&4 占位/&8 禁入双门）+ 编排（缺文件 = 原版 fopen 失败空像放行 |
| `SkillAttackProtocol.cs` | 448 | 技能攻击 / 反外挂码族（地址簇 0x140482D60..0x140484450，2026-10-18 第三批）—— **7 个 CG 一级码的帧层 + 技能号归一化 + 门序** |
| `ObjectSkillList.cs` | 427 | 每对象技能表（原生 obj+1000 的 82 槽 × 32 B CSkill 数组）：AddSkill 门序 / GetSkill 查找 / DS MagicList 装载腿 —— 0x1E 与 0x4A 的「会不会这一招」数据件 |
| `TradePartyProtocol.cs` | 395 | 交易 / 组队族 9 码帧层 |
| `EventItemBagExRoll.cs` | 409 | Ex 袋 BagConfigEx 主干：逐条 Config 各产一份 + 资格双门（职业旗/账号段）+ SectionRate 加权 + 三分支 |
| `ItemRepairFlow.cs` | 413 | 职责见同名源码 |
| `ItemWearFlow.cs` | 332 | 装备自然衰减腿：原码 `sub_1404011B0` 派发器（`obj+112 TimeCount` 整十分频）+ `sub_14037EDE0` 2..6 号槽腿（步长 10、上限取 `i_34` 的 `Decay`、每次扣 `1.0f`）+ `sub_14037EAB0/EBC0` 7/9 号外圈腿（步长 = 地格位^1）+ `sub_14037ECD0` 10..11 号戒指腿（查 `RingDurabilityDecreaseTable`）+ `sub_14037EF00` 耐久分档重算；8 号槽原码 `break` ⇒ 无腿。未复刻：分档变化时的 `sub_1404018B0` 副作用、10..11 号成功支的 `sub_140469800`/`sub_1404AA840`/地图 57·58 帧 |
| `WarehouseProtocol.cs` | 369 | 仓库请求/回帧布局、页签与物品块投影 + |
| `EnhanceSkillPassiveProtocol.cs` | 361 | CG 0x7E 05/07 帧层 + 记账（第四十五轮）：入帧 [4][5][6] / 5×u16 · 18B 回帧 C1 12 7E 05（值块位型原样）· 阶段选择（界 = PC1/PC2）· 消耗/新等级口径 · 40 槽位 Find/Insert 谓词（0xFFFF + 有效大师头双判据）· 计数环（Color == Group!=0） |
| `EnhanceSkillMainTreeProtocol.cs` | 95 | R197：CG 0x7E 01 主树加点帧层（19B C1 13 7E 01 / 11B C2 00 0B A0 20 FE 00）+ 值块取值；handler 在 `GameServerHost.EnhanceSkillTree.cs` |
| `FruitUseFlow.cs` | 144 | 果实6671加减点/36B帧/概率预算；含16职业DefaultClassInfoTable与减点下限；★ 2026-11-05 G-49：新增 `VitalityToLife` / `EnergyToMana` 列 10/11 访问器（F32，越界/无表回落 -1f） |
| `PersonalShopProtocol.cs` | 327 | 0x7C 个人商店帧族布局与解析（登记/列出/购买/提现/关店） |
| `MonsterAiTables.cs` | 334 | 怪物 AI 五表解析（索敌/追击/放技/编队/背刺距离） |
| `InventoryGrid.cs` | 361 | TryAllocate / RebuildFromInventory |
| `EffectInstances.cs` | 328 | 会话 effect 实例数组 sess+1960 40B×56 + +1968 3B×500 反查；★ 2026-11-05 G-52：补 `IsEffectRemovalPending`（F3 60 的哨兵=1 判据） |
| `EffectTable.cs` | 318 | Data/Effect.txt 的 Index/Group → ItemIndex 查询表（按引号切 Name） |
| `MiningTable.cs` | 154 | R231：Data/Mining.txt 9 列/36B 行表（原版 `sub_1403BD0D0`）—— `*`⇒-1、`(Index,Stage)` 首命中；装载已接、处理器 0x4C/00-03 待落 |
| `MonsterSetBaseExtras.cs` | 289 | MonsterSetBase 附加列解析（NPC 段与再生扩展字段），151 件铺满的支撑件 |
| `PersonalShopShelfCache.cs` | 322 | 个人商店货架缓存：owner → 20 个稀疏 800B 槽（14027B780/14027CF80） |
| `ExperienceRateTable.cs` | 261 | CExperienceTable 经验倍率表：Data/Util/ExperienceTable.txt 的 9 列装载 + 等级带/大师带两取率口（sub_14035D070/D130），四条经验支末段乘率 |
| `FormulaEvaluator.cs` | 258 | 表达式求值器逐条复刻（sub_140308EB0→sub_140309530→sub_140308F70）：^=pow · 全左结合 · 除零 ⇒ 0 · 缺操作数 ⇒ 0 · 括号不配平 ⇒ −100 |
| `MuunInfoTable.cs` | 258 | muun 表（原版 dword_149FDF2E8，56B/条）+ rec[260] 五触发共享谓词 TakesRec260 （带选项忠实版 HasLiveOption / IG25 / IG26 / IG8∧KindA44 / {6288,6289} / 6649..6652 / muun 命中） |
| `ItemDropTables.cs` | 242 | Data/Item/ItemOptionRate.txt —— 原版 sub_14039EF40 装载的七节加权表 |
| `ItemDropSpecialTable.cs` | 195 | R198：Data/Item/ItemDrop.xml 特殊掉落 72B/条 18 字段（原版 `sub_140388E20`）—— 最大 3000 条、缺失 Durability = −1、`0x` 十六进制与十进制同源；只装载，消费者 `sub_140389F20` 待 G-02 30×11 速率表 |
| `ItemValueTable.cs` | 283 | [ItemValue][Load]（sub_1403A1780）价值覆盖表重写版（ItemValue.txt，* 通配 + 等级精确优先） |
| `EnhanceSkillTreePassiveXmlLoader.cs` | 237 | 强化被动表真实数据源装载器（第四十四轮）：EnhanceSkillTree/EnhanceSkillTreePassive.xml -> [Class][Group≤1][vector<404B>] · 9 条件 int + 两公式段（各 40 槽值块，type 3 同空间） |
| `ItemGradeOptionTable.cs` | 269 | S21 Data/Item/ItemGradeOption.xml 特殊卓越/GradeOption 生成器；★ R194 暴露 `TryGetGradeKind/HasKindA` 供 pass#11 与 +261 |
| `ItemSerialOptionGenerator.cs` | 230 | Ground-drop Set/socket option bytes for S21 sub_1403C1540 → sub_14034CF90 → DS 07. Section 5's requested Set value is encoded using the loaded SetItemType optio |
| `MonsterDataPlane.cs` | 228 | 怪物数值面统一装载门：MonsterManager/EliteMonster/BackSpining/Skill×3/AI×5 共 12 件 |
| `ItemSerialProtocol.cs` | 281 | 地面物品序列号 DS 请求/回包的构造、校验及配对；含235、特化字节、Duration/Harmony/Ex标量与235的a19→slot184；周期生命周期/特殊目的地仍开 |
| `EnhanceSkillTreeXmlLoader.cs` | 229 | 强化技能表真实数据源装载器（第三十九轮）：EnhanceSkillTree.xml -> [Class][Skill][Group]（224 B/条）· 值块 40 槽（等级 1..40）经 //SkillTree 段公式 |
| `FormulaTable.cs` | 207 | Formula.txt → 原版公式表 qword_148AAF2B0（40 B/条 = 8 头 + MSVC std::string 32 B·下标 index + 400×type） |
| `TradeRollback.cs` | 201 | 职责见同名源码 · 零派发（生产回滚走 GameServerHost.Trade.ReturnBox） |
| `MagicFieldXmlLoader.cs` | 199 | MagicField 表真实数据源装载器（第四十四轮）：EnhanceSkillTree/EnhanceSkillTreeMagicField.xml -> Field 20 B Type 直索引（CooldownSec ×1000 转毫秒）+ Effect 60 B ID 直索引（15 槽，strtol/strtod 混用口径逐字段对齐） |
| `MonsterSkillTables.cs` | 195 | 怪物技能三表（MonsterSkillElement/MonsterSkillUnit/MonsterSkill） |
| `MonsterManagerTables.cs` | 188 | 怪物管理器/精英词缀/群体辅助表解析 |
| `WarehouseMoveExecutor.cs` | 187 | 职责见同名源码；★ R160 三腿补 `extraDupHits`（摊位段参与查重）· G-56② 三腿再把仓库自身并入扫描面 |
| `MemScriptTableReader.cs` | 189 | 原版 CMemScript 表读取件（数值装载器共用的取数层）；★ G-59② 数字 token 按 atof 最长前缀 |
| `EventRewardProtocol.cs` | 142 | 活动 / 奖励码族（地址簇 0x14030A3E0..0x14030B1A0，2026-10-18 第四批）—— **4 个 CG 一级码的帧层** |
| `ActiveSummonSlots.cs` | 132 | 会话激活三元组 +1348..1363 |
| `SkillSendProtocol.cs` | 130 | 技能族发送帧构造器（第四十轮）：GCSkillAttackSend 9 B（C3 09 19）/ MoveObjectTo 11 B（C1 0B BF 54），Lua 形参序由厂商脚本核定 |
| `RewardOutboxStore.cs` | 123 | 职责见同名源码 |
| `DuplicateItemGuard.cs` | 165 | HasDuplicate 防复制门；★ G-56② 第二容器（仓库）并入同一命中计数 |
| `ItemSetTypeTable.cs` | 127 | SetItemType 链接表（第 68 轮）：原版 qword_1445265D8（16 B/项 × 11264），装载器 CSetItemType::Load = sub_140459030 |
| `DynamicMapOccupancy.cs` | 116 | MapClass 动态占位登记、迁移事务与按实例释放 |
| `LuckyItemTable.cs` | 139 | LuckySystem.xml 的 LuckyListItem 展平表 = **原版 `i_34`**（唯一插入者 `sub_1403AB6A0`）；现用于仓库禁存门、**修理门③**、**装备衰减腿**；节点 144B 列位已逐条认定（`+44 = Decay` = 唯一有读者的列），`Option0..6` + 16 职业列经全库 15,934 函数扫描证**装载不消费** ⇒ 不建模 |
| `EventItemBagRoll.cs` | 92 | classic 袋 roll：ItemDropCount 轮 → 串行取号 → 地面物品 + 卓越数量/追加上限修正 |
| `ItemGetGuards.cs` | 318 | 0x22 的 S21 新增守卫：三关（DieRegen/Interface/DuelSpectator）+ ★ R165 事务两关（CharacterRestore/PersonalShopReqDB）+ 表依赖四关（IsEventItem · IsMuun · QuestObjectiveItemCount · Duplicate ring） | 
| `PersonalCode.cs` | 76 | 账号个人码判据 —— 一手 sub_1404A9040(userIndex, supplied, 10)（shard_017） |
| `ItemOptionMaskExemptions.cs` | 62 | +226 掩码豁免 231 码表 |
| `GameObjectSkillRecordTable.cs` | 49 | 2584B Skill.xml 记录中已证整数字段的索引表 |
| `SeasonEventEntryProtocol.cs` | 48 | 赛季活动入口回包结构及结果编解码 |
| `Item380TypeTable.cs` | 48 | C380ItemType, sub_1402B8100: six MemScript columns form a 20B indexed record. sub_1403C1540 excludes registered 380 items from excellent candidate pools. |
| `SocketItemTypeTable.cs` | 95 | 原版 sub_14048D0A0：11264 成对槽（自索引/MaxSocket），错误 index 中止装载；生产消费 BuildSocketOptions + 226/套装门 |
| `SocketItemOptionTable.cs` | 180 | 原版 sub_14048AA90：三段各 50 槽（OptionSettings 352B / BonusSettings 296B / SpecialSettings 288B） |
| `Item380OptionTable.cs` | 100 | 原版 sub_1402B7D70：10×40B（Index/Name[32]/Value） |
| `Item380OptionApply.cs` | 126 | 380 物品选项施加 sub_1402B7F40（CharacterRecalc 末段）：PvP 四值 / MaxLife / AddShield / SD 恢复 |
| `SocketItemOptionApply.cs` | 340 | Socket 选项值施加 sub_14048C760/C260/CAA0：50×20 值表 + +260 bonus + 元素计数 special |
| `ItemOptionApply.cs` | 456 | 卓越选项链 sub_14039DC50 展开 + sub_14037A450 选项块 + sub_14039DD30/DED0 两相位施加（55 个 case，含百分比/乘算）|
| `ItemOptionWingTable.cs` | 70 | 原版 sub_140246FE0：7 列 MemScript 翼选项映射 |
| `ItemStackTable.cs` | 108 | 原版 sub_1403A0EE0：Index/Level/CreateItemIndex/MultiSplit 拆分映射；R187 补上查表腿 `sub_1403A1640` 的**等级门**（`level == -1` 不比、行 `Level == -1` 通配，供 0x24 满堆换码接线用） |
| `PeriodExtendableItemTable.cs` | 69 | 原版 sub_140274AC0：512×N Group/Index 位图（去重）；`IsExtendableByCode` 按槽 +6 主码查位（= byte_14711BE00 键形），2026-11-01 起由 `PeriodExtendFlow` 消费 |
| `PeriodExtendFlow.cs` | 188 | 时效物品续期合并腿（2026-11-01）：原码 `sub_140274BC0` —— 同码双时效件 ⇒ 源剩余秒并入目标 `+232`（上限 4,320,000 s）+ 九条件门 `sub_140377800` 的耐久/`+248` 真值表 + 续期位图门；发 5B 消耗帧与 12B `C1 0C D2 12`，22B `C1 16 A0 02` 因 `[4]/[6]` 两处发送点皆无写入者而不发（登记） |
| `RingDurabilityDecreaseTable.cs` | 96 | 原版 sub_1404378B0：11264×9B（Index/DecDur/CheckSafeZone）；部署件空表 |
| `MuunOptionTable.cs` | 104 | 原版 sub_1403E4D50：200 组×60B（Values0..5 + Option1/2 条件） |
| `MuunAddOptionTable.cs` | 95 | 原版 sub_1403E63E0：20 类型×40B（AddOptionType + Values0..5） |
| `MuunExchangeTable.cs` | 123 | 原版 sub_1403E6CB0：四节 MemScript（2/8/6/7，`*`=−1） |
| `MonsterSoulConverterTable.cs` | 99 | 原版 sub_1402A9520：购买数 + (Section<<9)\|Type 映射 |
| `MonsterSoulConverterMissionTable.cs` | 114 | 原版 sub_1402A9800：按 Section 分段，依赖转换表条目数 |
| `WingExchangeTable.cs` | 149 | 原版 sub_1404C2690：Enabled + header/item/option 三段动态表 |
| `GoblinCombinationTable.cs` | 48 | 原版 sub_14020DBC0：只读根 Enabled，材料/配方不解析 |
| `JewelOfHarmonyTypeTable.cs` | 94 | 原版 sub_1403A2180：1000×8B（key=(Section<<9)\|Type, Level） |
| `HarmonyRefinementTable.cs` | 107 | 原版 sub_1402472C0：根 HarmonyRefinament + 四节各 11 行 |
| `PentagramOptionTable.cs` | 108 | 原版 sub_14040E8F0：Pentagram 26 / Errtel 31 两表 |
| `PentagramJewelOptionTable.cs` | 86 | 原版 sub_14040F4A0：vector<64B>，82 条 |
| `PentagramStatApply.cs` | 379 | G-43 属性聚合 pass#8/#9（sub_1404103E0/sub_140410F30）：五角宝石选项 → 桶 2804..3044；每轮清零 sub_1404A79C0 由贡献账本差值等价 |
| `PentagramJewelMixRateTable.cs` | 80 | 原版 sub_14040FBA0：token 流 / 节号0 / 实件11行，map键Index，重复先入 |
| `ElementalItemRefinemenMixRateTable.cs` | 137 | 原版 sub_1402FB440：Rank/Level/Special/Errtel 四容器 |
| `ErrtelMasteryTable.cs` | 108 | 原版 sub_140207ED0：Rate 4 / Option 2 两表 |
| `ElementalUpdradeTable.cs` | 214 | 原版 sub_1401FEC80：Level0..15 + 六节；重复属性容错归一 |
| `ItemDecompositionTable.cs` | 96 | 原版 sub_140243790：44B/条无键向量，5 条真实件 |
| `ItemDecompositionProtocol.cs` | 53 | R199：CG 0x35 分解请求帧层（`[3]` 槽 / `[4]` 费用档；12B `C1 0C 35` 回帧） |
| `ItemDecompositionPolicy.cs` | 215 | R199：分解分类（套装/Errtel/Guardian/过期/Artifact）、`sub_1402446F0` 资格门逐支、Normal/Rare/Epic 选果 |
| `MasteryItemOptionTable.cs` | 117 | 原版 sub_1402A53D0：Option/BonusOption 12B + Drop 16B；注释容错；★ R193 加 `TryGetOption` 首匹配查表 |
| `MasteryItemOptionApply.cs` | 262 | ★ R193：G-43 pass#10（sub_1402A86E0/1402A8750）两相位 —— +255..257 公式族（type 10）+259 五维/DamageReduction；KindA 路由魔法/诅咒/物理伤害 |
| `MasteryGradeOptionApply.cs` | 178 | ★ R194：G-43 pass#11（sub_1402469A0/140246A30）两相位 —— +261 件按 ItemGradeOption mode 0/1 读 5/3 字节，位置 0..6 战斗属性、7..10 镜像五维 |
| `MasteryItemOptionRateTable.cs` | 84 | 原版 sub_1402A6010：map 键 Type+(Section<<9)，同键追加 |
| `MasteryChangeItemOptionTable.cs` | 145 | 原版 sub_1402A6A20：Armor 11B + Shield/Weapon 40B Exc[6][5] |
| `MasteryItemMixTable.cs` | 160 | 原版 sub_1401CB210：Material + Mix MID[8]/RateToken[32] + RandomResult |
| `SocketSystemCombinationMixTable.cs` | 123 | 原版 sub_14048FDA0：七节标量 + SeedSphereEnhance 20 级数组 |
| `SocketSystemCombinationUpgradeTable.cs` | 194 | 原版 sub_1404910F0：Material/Requirement/Result/Fail 四容器 |
| `ItemEquipmentTable.cs` | 71 | 原版 sub_140244D30：map 键 Type+(Section<<9)，16 职业标志 |
| `WingAttributeTable.cs` | 101 | 原版 sub_1404BB1E0：四段 MemScript（map + 两组全局 + 72B 向量） |
| `EarringSystemTable.cs` | 158 | 原版 sub_1402865E0：五段 MemScript（Season + 两 map + 两向量） |
| `GuardianMixTable.cs` | 176 | 原版 sub_140220240：八段 MemScript（四个 25 列 map + 19 列 level + 追加 map） |
| `GuardianOptionTable.cs` | 126 | 原版 sub_1402212E0：五段 MemScript（已知索引集 + GuardianID 行向量） |
| `ArtifactSystemTable.cs` | 222 | 原版 sub_14019BAE0：七节 XML；小写 unk1/unk2 与 formulaID 原样复刻 |
| `CollectItemCountTable.cs` | 59 | 原版 sub_1401BC370：map 键 IType+(ISection<<9) |
| `WingCoreTable.cs` | 164 | 原版 sub_1404BD1D0：四节；Level<15 / OptionIndex<24 硬边界 |
| `LegendaryItemTable.cs` | 237 | 原版 sub_140023F50：六节；SetType 1000 槽 + 五张 OptionRate |
| `LegendaryItemOptionApply.cs` | 411 | ★ R195：G-43 pass#15 —— +259 分支 + 相位0 group45 特例（WeaponGroup(0)/sub_140027B20）；shield helper 按越界死路径不复制 |
| `ItemOptionTable.cs` | 111 | 原版 sub_14039CE70：11264 键 × 16 Type 槽，OptionRec 8 字段追加 |
| `SetItemOptionTable.cs` | 90 | 原版 sub_140456BF0：1000 行 × 324B（6×2 + 10 + 10 对） |
| `SetItemOptionLevel.cs` | 168 | 槽 **+227** 的唯一生产者 = 原版 `sub_140457980`（2026-11-02 由**反汇编**重取：伪码快照在该函数上 lossy）；档位 = `col→K + (v307 != 1)`、查 `Formula.txt` **type 2** `//SetAddStatOption`、实参 = 表项 +300；`v307` 抽取与 `+226` 同段 ⇒ 不能用 `Flag226` 反推。消费腿 `sub_140457B80` 仍未建模 |
| `SetItemStatApply.cs` | 149 | 重算 **pass#1** = 原版 `sub_140457B80`（套装属性施加，R179 由反汇编重取）：固定环 12 槽 → 表项 +480 的 `col` → 镜像 dword[70..74]（★ 3↔4 互换照抄），值取槽 +227（为 0 走 `5*((+226>>2)&3)` 兜底）；八道门含 `ItemSetTypeTable`（= 伪码别名 `n3_11` ≡ `qword_1445265D8`）与 `ItemDurability.ExclorSetItemPacked`（= `sub_14048C020`） |
| `HarmonyStatApply.cs` | 482 | 重算 **pass#4** = 原版 `sub_140249B80`（Harmony 选项施加，R183 由反汇编一手，伪码不可用）：槽 `+276/+278/+280` 三个 u16（低 4 位选项 · bits5+ 档位）→ `sub_1402499C0` 判 Weapon/Staff/Armor/Book 四家族 → `sub_140249CA0` 四张跳表；★ 加数是**档位**不是 1，链由相位旗选（机器码 disp32 定死）；相位 1 只写镜像五维，相位 0 写其余（328/360/364 即时写 attrs，余走 `ObjectContributionLedger`）；Book 支与 Staff 低段支在权威包里真件不可达 |
| `SetItemExtraStatApply.cs` | 915 | 重算 **pass#3** = 原版 `sub_140457FA0` + 取数腿 `sub_140457D30` + 施加器 `sub_140458260`（跳表 `jpt_1404583CC`）+ 档位数件 `sub_1404578D0` + 传说门 `sub_140027900`（R186 落码：伪码全文 + 反汇编另两道「槽 0/1、槽 10/11 同码只算一件」去重门）：按 `SetItemOption.xml`（1000 行 × 324 B）的 6 档 / Full / Legendary 三腿加值，档位入口 =「件数 − 1 == 已定义档数」；公式族（选项 120..148）= Σ 逐槽等级代入 `Formula.txt` **type 4 = //SetOption**，137..140 走单行求值 |
| `EarringStatApply.cs` | 526 | 重算 **pass#12** = 原版 `sub_140286D30`（驱动，耳环绝对槽 237/238）+ `sub_1402870B0`（32 格施加器）：选项字节低 3 位 = 查表档位、高 5 位 = 效果号；季数取 `EarringItemOption.txt` 段 2 的 Group 折半（n≥8 ⇒ n-8）；Normal + 同季 Bonus 两腿（第二只跳过公式格）；效果 7/22 是百分比格 ⇒ 走 ApplyOrdered；效果 28..31 读 `Formula.txt` **type 9 = //Earrings**，实参 = 耳环物品等级 |
| `ItemCointFlow.cs` | 324 | 原版 sub_140313D10 / sub_140313F60：请求五门 + 48B DEVS 上行帧 + 回帧三分支 + 语言消息 730..736；★ DS 侧落库/上限判定未验（联动台账 §13.7）|
| `EnhanceSkillTreeProtocol.cs` | 120 | 原版 `sub_14028F1A0` 帧层：`0x38` / sub `0x31` / head `0x0D`、`raw+44` 点数、120×4B + 40×4B 记录解码（键 `0xFFFF` 空槽 + `0xFF/0x00` 特判）|
| `EnhanceSkillSlotWriter.cs` | 90 | 原版 `sub_14045D970` 槽写器：`+8/+10/+12/+14/+16` 五字段 + 覆盖门（占用槽只接受 `key ≥ 300`）+ 去重门复用 `FindSlot`；`+20/+24` 与两级映射表查未建模 |
| `ChaosMixProtocol.cs` | 191 | 原版 `sub_1402F4730`：帧形（序号 u16 @[3]、子码 u8 @[6]）+ **37 条完整分派表** + 12 道门链（纯函数）；执行体 0/37 未接 |
| `QuestWindowsTable.cs` | 253 | 原版 sub_14042C7F0：`Data\Custom\QuestWindows.xml` 全 schema（6 元素名 + 36 属性名、Enable 的 '1'/T/y 真值口径）；★ 部署件两棵树都缺 ⇒ 生产恒空表 |
| `ItemToolTipLevelTable.cs` | 104 | 原版 sub_14032B4C0：map 键 `(Section<<9) + Type` → 40B 向量 {Key, Level, Name}，重复键 push_back；★ GS 零读者 |
| `ArchangelUpgradeMixTable.cs` | 105 | 原版 sub_1401977A0：72B 节点 {Index, IndexResult, Option0..6} + 标量 OptionUpgradeType；0x86/0x87 合成查表 |
| `NativeWeightedRandom.cs` | 25 | S21 CRandomManager sub_1400294C0 bounded uint32 draw (multiply high with rejection). |
| `InventoryCointManager.cs` | 12 | S21 新金币 stub · 无人调 |

### （4）Lua 桥接 12 个 · 5,710 行 · 3.5%

| 文件 | 行数 | 职责 |
|---|---|---|
| `LuaCalcHostApi.cs` | 1,881 | 注册 52 处 Globals["…"]（基础纯函数 + 对象表 + 技能族 + 第七十六轮两个 + 第九十四轮爆炸族 + 第九十六轮仓库罚金 + 2026-10-14 gObjCheckWarStatus + |
| `LuaInterpreter.cs` | 1,271 | LoadAll / DispatchHook / Murequire / GetUser |
| `LuaBridgeHost.cs` | 794 | Dispatch / OnItemGetHook / OnItemDropHook |
| `LuaTimeoutGuard.cs` | 321 | IDebugger.GetAction |
| `QuestLuaState.cs` | 264 | Quest Lua 运行时状态：脚本变量表与持久化投影 |
| `ScriptPacketChannel.cs` | 258 | 0xFE 帧层 |
| `LuaHook.cs` | 246 | Lua 事件钩子契约 —— 20 个钩子的唯一权威清单 |
| `SkillDamageCalcHost.cs` | 217 | SkillDamageProc 宿主：脚本合同 (InitDamage*rate)/100 返回原样 double、不转整型 |
| `LuaPacket.cs` | 212 | Lua Packet 读写 10 法 |
| `QuestLuaHost.cs` | 129 | Quest Lua 宿主：44 份任务脚本装载与调用入口 |
| `LuaScriptPaths.cs` | 72 | 原版 Lua 根路径与 ..\Data 前缀归一（含 LuaDefineQuest 前缀分隔语义） |
| `LuaObjectCoverage.cs` | 45 | Lua 对象成员覆盖台账：原版全局面与我方已导出面的差集登记（机读判据源） |

### （5）GameObject 属性模型 9 个 · 3,769 行 · 2.3%

| 文件 | 行数 | 职责 |
|---|---|---|
| `GameObject.cs` | 1,152 | lpObj 包装：5808B 影子缓冲 + TryGet/TrySet + 两条 120 项技能数组注入点 + |
| `GameObjectProperties.cs` | 1,024 | 权威属性表（名,偏移,类型,蹦床） |
| `GameObjectStorage.cs` | 449 | 宽度严格读写后端 + 会话镜像（含果实 +192/+194；数量以源码现算） |
| `GameObjectPartyTable.cs` | 274 | IsParty / GetMemberIndex / PK 惩罚 |
| `GameObjectItem.cs` | 249 | 职责见同名源码 |
| `GameObjectTable.cs` | 265 | GetUser 语义 + per-slot 缓存 |
| `GameObjectEffectTable.cs` | 183 | AddEffect 定义表 |
| `GameObjectEffectOption.cs` | 105 | 唯一 SubObject 的 8 成员 |
| `GameObjectSkillTable.cs` | 68 | GetSkillEffect 表 |

### （6）自检台架 132 个 · 54,005 行 · 33.2%

| 文件 | 行数 | 职责 |
|---|---|---|
| `SelfTestPentagramJewel.cs` | 143 | G-43 五芒星宝石联动；职责与验证边界见同名源码及主账 |
| `SelfTestPentagramStatApply.cs` | 239 | G-43 聚合 pass#8/#9 自检（双桶/门/幂等/卸下回退）；职责与验证边界见同名源码及主账 |
| `IntegrationSelfTest.Pentagram.cs` | 164 | G-43 五芒星宝石联动；职责与验证边界见同名源码及主账 |
| `SelfTest.cs` | 12,906 | 会话状态机 v2 骨架自检 —— 转换序列对齐原版: accept(sub_1404A83F0 写 1)→ JG 应答(sub_1403A25B0 写 2)→ 选角装载(sub_140405210 写 3 + +0x80=1)→ 回收(sub_1404A8540 写 0); 五重门 = 共享守卫助手 sub_1404A |
| `IntegrationSelfTest.cs` | 5,808 | 68 场景端到端（★ 2026-11-04 按码复核：`RunAsync` 里 `await Run…TestAsync()` 实测 **68** 处，旧文案「26 场景」早已过时 ⇒ 以码为准） |
| `IntegrationSelfTest.ItemGetTableGate.cs` | 264 | 0x22 表依赖拒因端到端：地面容器直注 → 0x22 一发 → 回帧 `[3]` 判拒/过（`IsEventItem` 128 必拒 + 普通 7 对照必过） |
| `IntegrationSelfTest.MonsterRewardGaps.cs` | 1,596 | 普通怪物奖励边界与贡献者路径集成回归 |
| `SelfTestNumericConsumers.cs` | 1,705 | 数值消费接线面自检（挂点存在性）+ 仓库取放 20 条 + 走路反外挂门 7 条 + G-37 发奖 outbox 磁盘面 17 条 + |
| `SelfTestLoaderB1.cs` | 347 | R140 B1 七表真实件装载 + SocketItemType/ItemGradeOption 两条消费钉 + 两处变异反证 |
| `SelfTestLoaderB2.cs` | 187 | R140 B2 七表真实件装载（Muun/MonsterSoul/WingExchange/Goblin）+ 宿主安装 + 变异反证 |
| `SelfTestLoaderB3.cs` | 190 | R140 B3 七表真实件装载（Harmony/Pentagram/ElementalMix/Errtel）+ 宿主安装 + 变异反证 |
| `SelfTestLoaderB3b.cs` | 110 | R140 B3b ElementalUpdrade 六节 + 重复属性容错台架 |
| `SelfTestLoaderB4.cs` | 258 | R140 B4 八表真实件装载（分解/大师四表/Socket 两表/ItemEquipment）+ 宿主安装 + 变异反证 |
| `SelfTestLoaderB5.cs` | 294 | R140 B5 八表真实件装载（翼/耳环/Guardian/Artifact/收集/WingCore/Legendary）+ 宿主安装 + 变异反证 |
| `SelfTestLoaderB6.cs` | 176 | R140 B6 ItemOption/SetItemOption 真实件装载 + 宿主安装 + 变异反证 |
| `SelfTestItemDecomposition.cs` | 106 | R199：12B 帧/分类/资格门/累计选果 13 断言 |
| `SelfTestLoaderB7.cs` | 179 | R167 B7 台架：ItemToolTipLevel 26 键/105 行（键 7191 两行、7179 十六行、缺 Name 空串）+ ArchangelUpgrade 14 行/type0（重复 Index 保留首条） |
| `SelfTestLoaderB8.cs` | 75 | R231 B8 台架：Mining.txt 15 行/36B 行距、`*`⇒-1、`(Index,Stage)` 首命中、`end` 终止与缺件降级 |
| `SelfTestItemCoint.cs` | 209 | R168 台架：回帧识别/字段、结果码三分支、请求五门顺序、交易态位口径、48B 帧逐字节、四段会话校验、语言表 730..736 原文 |
| `SelfTestEnhanceSkillTree.cs` | 130 | R170 台架：记录解码四态（含 `0xFF/0x00` 特判）、帧识别三负例、688B 全帧解析、120/40 数组恒长、短一字节拒绝 |
| `SelfTestEnhanceSkillMainTree.cs` | 244 | R197 台架：0x7E 01 帧/19B/11B、224B 新列、点数门、已有槽升两级与封顶、需求链（含 11B 关联帧与基础技能同步） |
| `SelfTestSkillRequirements.cs` | 119 | R172 台架：Level/Leadership 两道需求门的等号/大于/小于三态、和式比较、记录有效性双门、读取器未注入必拒 |
| `SelfTestChaosMix.cs` | 120 | R174 台架：帧识别/解析、37 条分派表（含 mode 共用与 switch 外三支）、12 道门逐门钉值、门 8 停在空指针投影 |
| `SelfTestSkillDelayFastPath.cs` | 104 | R175 台架：快路径两支（含 263/284/2001 例外）、multiSkill 门、槽查找、端到端「被拒 → armed 后通过」+ 命中计数 |
| `SelfTestSplashDamageFields.cs` | 57 | R176 台架：`AddSplashDamage@5512` / `SkillExplosionCount@5284` 可读写反证 + 爆炸收尾清零端到端 |
| `SelfTestEnhancePointMirror.cs` | 51 | R177 台架：`+4372` 镜像双向读写 + `0x7E/03` 帧形与低字载荷 |
| `SelfTest380Option.cs` | 165 | 380 选项台架：真件 22 号双选项 + 显式值覆写 + `+254` 门 + option 5/7/8/9 + 第 13 槽不扫 |
| `SelfTestSocketOption.cs` | 188 | Socket 选项台架：码→选项/等级、+226 高位、bonus、元素 special、5 号孔门、34..37 五维 |
| `SelfTestItemOption.cs` | 907 | 卓越选项台架：真件展开门（Requiere*、同槽追加首中、Skill 覆盖、+110 三支）+ 两相位施加 + 生产重算接线钉；★ R174 追加 `VerifySetItemOptionLevel`（真 Item.xml + 真 Formula.txt type2 的 +227 档位金标） |
| `SelfTestHarmonyOption.cs` | 424 | Harmony pass#4 台架：真 Item.xml 全索引空间家族 census（Weapon 2558/Staff 512/Armor 3072/Book 0）+ `HarmonyRefinementOption.xml` 四节对跳表 + 真件家族金标 + 两相位落点逐格 + 公式族截断 + 哨兵 0xFFFF 进表被丢回 + 账本幂等与卸下回退 |
| `SelfTestEarringOption.cs` | 333 | 耳环 pass#12 台架：真 `EarringItemOption.txt`（16/8/15）逐节金标 + 6593/6601 左右对折叠同季 + 两腿格子与镜像 2↔3 错位 + 百分比两格 + 左手盾门 + `//Earrings[5]/[7]` 公式金标 + 第二只跳过公式格 + 账本幂等与卸下回退 |
| `SelfTestSetItemExtra.cs` | 536 | 套装追加 pass#3 台架（46 断言）：真 `SetItemOption.xml` 1000 行 / 档位数件对全表 XML 重算 / `Formula.txt` type 4 存在 + 合成行钉「档位等式（件数−1 == 已定义档数，非 ≥）」「相位互斥」「2↔3 互换」「槽 0/1 与 10/11 同码只算一件」「传说占位门不计入且不写等级字节」「公式行 > 399 守卫」 |
| `CharacterSaveIntegrationTest.cs` | 1,183 | 角色存档真 TCP 集成夹具（loopback 假上游）；★ 2026-11-05 G-49：选角腿直读 `obj+332/336`（Class=1 ⇒ 3.0/1.0，邻列 2.0/0.5 作变异判据） |
| `SelfTestGmCommand.cs` | 970 | GM 命令族自测 —— 命令 tag 登记完整性、分派路由正确性、各命令回帧字节、门序拒绝支 |
| `IntegrationSelfTest.ShopPurchase.cs` | 868 | 商店购买与 Zen 净价费率端到端；★ G-55④ 购后刷新 C4 信封探针；★ 2026-11-06 recovery 目录枚举前自建（全新 binx 输出目录不再 DirectoryNotFoundException） |
| `SelfTestExDataServerLink.cs` | 664 | G4 补全轮线帧自测：26 支上行发送器 + 裸回帧解析，每条断言钉住 EXDS 侧 Parse* 真会读的偏移；★ G-55④ C4 长帧信封 |
| `IntegrationSelfTest.JoinLink.cs` | 712 | 职责见同名源码 |
| `IntegrationSelfTest.FriendRoster.cs` | 587 | 名册真实TCP边界及隔离EXDS进程空表往返 |
| `WarehouseIntegrationSelfTest.cs` | 596 | 仓库协议与 DS/客户端交互集成回归 + |
| `IntegrationSelfTest.PartyExperience.cs` | 447 | 组队经验端到端（真实 roster / 同图 / 距离门 / 传统与 renewal 双模） |
| `IntegrationSelfTest.FriendMail.cs` | 429 | 邮件余额/体长门、扣费与顺序金币刷新真实TCP回归 |
| `SelfTestEventItemBagEx.cs` | 403 | Ex 袋 BagConfigEx 五级记录逐面自检（含七面拒收计数） |
| `IntegrationSelfTest.ExPartyMatching.cs` | 398 | G4 补全轮端到端：presence 附带 0x17/00 队伍状态位、0xEF 五支产出定长 0xA4 上行、0xBF/00 → C1 20 BF 00、回帧翻客户端 0xEF |
| `IntegrationSelfTest.Party.cs` | 400 | 组队邀请/接受/退出生命周期真实TCP集成回归 |
| `IntegrationSelfTest.EventItemBag.cs` | 398 | EventItemBag 端到端：怪物死亡 → 袋 roll → 串行取号 → 地面物品发放 → |
| `IntegrationSelfTest.Friends.cs` | 392 | 真实TCP好友添加/删除回程及错身份/分片拒绝恢复 |
| `IntegrationSelfTest.GuildDataServer.cs` | 580 | Guild↔DataServer loopback integration regression |
| `IntegrationSelfTest.Shop.cs` | 386 | 个人商店登记/列出端到端（EXDS 上行 + 回程消费） |
| `SelfTestEventSwitchList.cs` | 349 | 职责见同名源码 |
| `SelfTestCharacterInfo.cs` | 349 | Character.dat 键账自检：LoadedKeyCount/MissingKeyCount/SourceKeys.Count 三值相等 |
| `IntegrationSelfTest.PartyExperienceBoundaries.cs` | 331 | 边界回归：≥400 恒零、BlockExperience、距离与换图门、并发提交 |
| `SelfTestItemMove.cs` | 532 | 0x24 背包→背包门序、堆叠合并、防复制/密封/空源边界 + 时效续期支 11 条（合并/终局/位图/254 封印/50 天上限/九条件门真值）+ ★ R192 满堆换码/235 直投/18B 帧/Coint 请求 12 断言 |
| `SelfTestMasteryItemOption.cs` | 219 | ★ R193：pass#10 两相位夹具 + 真 MasteryOption.xml/Formula.txt type 10 链；16 断言 |
| `SelfTestMasteryGradeOption.cs` | 226 | ★ R194：pass#11 mode 0/1 两相位夹具 + +261 生产者 + 真 ItemGradeOption.xml 链；19 断言 |
| `SelfTestLegendaryItemOption.cs` | 333 | ★ R195：pass#15 +259 分支 type1..6/两相位/KindB 门/缺公式 + 相位0 group45 特例/Val2 1/2/shield 死路径；18 断言 |
| `SelfTestFriendReplies.cs` | 324 | 好友/名册/邮件固定字节及身份/数量边界 |
| `SelfTestMonsterDataPlane.cs` | 312 | 怪物 12 表装载自检（键数与记录布局） |
| `SelfTestFruitUse.cs` | 101 | 果实原生帧、预算/概率/职业/AL配置与部署数据回归；★ 2026-11-05 G-49：列 10/11 取列 + 越界 -1f 三条承重断言 |
| `SelfTestCharacterSave.cs` | 330 | 0x30 存档快照字段与背包字节布局自检 |
| `IntegrationSelfTest.EventSwitchList.cs` | 306 | 职责见同名源码 |
| `SelfTestNumericFamilies.cs` | 302 | 数值表族定义自检（ChaosMix/Custom/Event/Skill 键族） |
| `IntegrationSelfTest.EventActivity.cs` | 620 | 职责见同名源码 |
| `SelfTestMonsterAiAutomata.cs` | 397 | 职责见同名源码 |
| `SelfTestUnifiedViewport.cs` | 296 | 统一视口专项：出现/移除不双发、广播代别门、同槽死亡再生、断线与 B 侧修剪、非玩家容量 50、四路并发交错 |
| `SelfTestLuaHookWiring.cs` | 296 | 职责见同名源码 |
| `SelfTestAntiHackGaps.cs` | 352 | AntiHack CD 与 G04/G05 证据边界回归；★ R160：+17 条 `sub_1402BC930` 条件门真值表断言 |
| `SelfTestAntiHackBoundaryTable.cs` | 240 | L6 边界样本表（2026-11-04）：配置真值（Common.dat 96..123 的 15/15/3/2/200/200 + 16 职业容差 0）× 门限边界。补 0xD7 走路距离门零断言、钉「Y 键是死键」「限 0 是阈值不是开关」「tolerance 判据是 `>` 不是 `>=`」，并把「配置 → 门限」链路而非字面量纳入回归（45 条） |
| `IntegrationSelfTest.Trade.cs` | 322 | 交易窗整链端到端：0x36 请求 → 0x37 接受 → 0x24 背包→交易窗 → 0x3A 金额 → 0x3C 双方确认成交 → 第二笔 0x24 → 0x3D 取消回滚 |
| `IntegrationSelfTest.ShopWithdraw.cs` | 249 | 商店提现与货架回收端到端 |
| `IntegrationSelfTest.LockOrder.cs` | 351 | 职责见同名源码 |
| `SelfTestJoinLink.cs` | 242 | 2026-10-25 JS 联动轮专项自检 —— 构造器/解析器逐字节 （全部对照本轮一手取证：GS 侧 sub_1404355D0/sub_1403A37E0/sub_14035F820/sub_1403A25B0 的打包序列 × 原版 JS 分派器回帧布局） |
| `SelfTestEventActivity.cs` | 507 | 职责见同名源码；含 2026-11-03 血堡 `Days()` 显式 `DoW` 折算四断言（1/4/7 · 越界空集 · 与 `Day` 解耦） |
| `SelfTestBossBattle.cs` | 352 | 职责见同名源码 |
| `SelfTestSkillLuaGaps.cs` | 230 | 技能 Lua 缺口自检：RF 九支在 RFDamageMultiplierRate 缺失时标 GAP |
| `SelfTestSkillInfo.cs` | 226 | Skill.dat 键账自检（15,023 键面三值相等） |
| `IntegrationSelfTest.WarehouseIdentity.cs` | 215 | 仓库会话身份与恢复回程的真 TCP 回归 |
| `SelfTestMonsterWorld.cs` | 222 | 刷怪、再生、判据分离与配置降级回归 |
| `IntegrationSelfTest.CharacterExtensions.cs` | 220 | 角色扩展读腿端到端：真登录/选角触发四条查询 + 错账号·错来源·旧代号·重复帧·截断包·空值·padding 污染 |
| `SelfTestEventItemBag.cs` | 215 | 活动袋统一入口自检（装载与判据面） |
| `IntegrationSelfTest.BossBattle.cs` | 232 | 职责见同名源码 |
| `SelfTestItemSerial.cs` | 235 | 序列号请求/回包字段与配对回归 |
| `IntegrationSelfTest.QuestKillCount.cs` | 197 | Quest DS 计数消息的上游/客户端 socket 回归 |
| `SelfTestMonsterSetBaseExtras.cs` | 196 | MonsterSetBase 附加列自检（NPC 段/再生字段） |
| `IntegrationSelfTest.Exds35.cs` | 181 | 职责见同名源码 |
| `SelfTestMonsterRewards.cs` | 267 | 经验/升级/金币概率边界回归；含果实上限表 7 条金标 + 升级帧 +18/+22 落点 5 条（2026-11-04） |
| `SelfTestMonsterSkillCasting.cs` | 160 | 职责见同名源码 |
| `SelfTestEffectParameter.cs` | 144 | Data/Effect.txt → GameObjectEffectTable 参数自检（F-3 已闭面） |
| `IntegrationSelfTest.ChatDataServer.cs` | 139 | DS 聊天辅助回程（禁言/屏蔽/信箱）真 TCP 台架 |
| `IntegrationSelfTest.GuildChatSocket.cs` | 128 | 公会聊天 DS 真 TCP 端到端（含公告持久化） |
| `SelfTestTrade.cs` | 123 | 交易轮台架：0x24 旗表、Item.xml Transaction 可交易列、+562/+792/+1164/+1208/+1212/+2208 会话⇄属性镜像、交易窗容器与 +1164 三段状态字 |
| `IntegrationSelfTest.R05.cs` | 120 | R-05 已识别事件/公会子码真 TCP 回归 |
| `SelfTestUpstreamFrames.cs` | 118 | 上游分片/粘包/重连实例、封套及路由长度回归 |
| `SelfTestPartyExperience.cs` | 116 | 三支算式、特殊组合判据、整型除法边界的自检断言 |
| `SelfTestEventItemBagRoll.cs` | 139 | 袋 roll 取号与地面发放自检 |
| `SelfTestLuaProductionGaps.cs` | 111 | Lua生产派发回归与CharacterDeathPenalty；旧“3支无派发”不作为现状 |
| `IntegrationSelfTest.Passive.cs` | 106 | 被动效果输入、装载与生产调用回归 |
| `IntegrationSelfTest.Chat.cs` | 105 | 聊天帧、屏蔽和命令路由集成回归 |
| `SelfTestItemGradeOption.cs` | 104 | 0x140246640 特殊 GradeOption 生成器的确定性用例；独立入口，供掉落回归接线 |
| `IntegrationSelfTest.QueryManager.cs` | 102 | DS 0x28/09、0A 到客户端 ED 回复真 TCP 回归 |
| `IntegrationSelfTest.ItemSerial.cs` | 95 | 物品序列号 DS 往返与地面落点集成回归 |
| `IntegrationSelfTest.PeriodicItems.cs` | 257 | 普通周期重登真实TCP回归，含部分回复/超时重试/错误serial与重放拒绝 |
| `IntegrationSelfTest.ItemDecomposition.cs` | 182 | ★ G-47 分解端到端：成功链（5B/12B/80B 07/22B 235 直投）、取号在途原子拒绝、背包同 Serial 查重 |
| `SelfTestRespawn.cs` | 92 | 复活字段序台架：13 条断言（Live/DieRegen/State/ViewState/Teleport/MiniMap + Life/Mana/BP/Shield 的 base+add + TX/TY/X） |
| `SelfTestLuaLoadingGaps.cs` | 91 | Lua 装载缺口回归（脚本语法/路径/方言） |
| `IntegrationSelfTest.AmsDataServer.cs` | 86 | AMS 查询、261B 回复及长 C2 保存真 TCP 回归 |
| `IntegrationSelfTest.NpcShopNavigation.cs` | 83 | Focused native-layout regression; call from the integration-test entry point. |
| `SelfTestQuestKillCount.cs` | 80 | Quest 击杀计数帧字节与边界自检 |
| `SelfTestWorldObjects.cs` | 78 | 独立实体、槽预留、释放复用与身份回归 |
| `SelfTestMonsterCombat.cs` | 71 | 贡献、过量伤害、重复死亡、连续再生及旧代拒绝 |
| `SelfTestQuestLua.cs` | 59 | Quest Lua 装载与宿主入口自检 |
| `SelfTestMonsterProtocol.cs` | 58 | 原版伤害帧字段固定 hex 夹具 |
| `SelfTestPartyRewards.cs` | 58 | 组队成员状态与经验分摊回归 |
| `IntegrationSelfTest.GuildChat.cs` | 54 | 公会聊天 0xE0/50·51·38 帧逐字节断言 |
| `SelfTestSkillRecordFields.cs` | 53 | SkillRecordField 偏移、载入及耗蓝门回归 |
| `SelfTestOrdinaryDropOptions.cs` | 49 | 职责见同名源码 |
| `SelfTestMonsterSpawnDirectory.cs` | 48 | 地图白名单、目录缺件和刷点容量回归 |
| `LabyrinthLeagueProtocolTests.cs` | 47 | 迷宫 32B 行逐字段投影单测（五槽位置、行尾五字节污染不入帧） |
| `SelfTestChat.cs` | 44 | 聊天帧与命令本地化装载回归 |
| `SelfTestDynamicMapOccupancy.cs` | 38 | 动态占位所有权、碰撞共存与失败回滚回归 |
| `SelfTestNotices.cs` | 60 | 公告帧边界（13B 正文、服组/本服号）断言 |
| `SelfTestAntiHackDisposition.cs` | 112 | 反外挂处置出口台架（20+ 条）：四键 `==1` 精确门、封号帧整帧 32B、`SendGlobalPostInCheatDetection` 第二触发点 |
| `SelfTestClientIpGate.cs` | 88 | 原生IP连接计数台架（26条）：3次/15秒、Sweep/TTL严格端点、DWORD回绕、并发与配置精确1；TCP另在JoinLink台架 |
| `SelfTestDerivedFloat.cs` | 73 | 属性派生容器 f32 化台架（6 条）：`Derived` 为 `float[]`、镜像精度、i32 镜面仍出 int、帧侧截断点不动 |
| `SelfTestEnhanceSkillTreeGate.cs` | 57 | 强化树总门台架：两键与三段阈值逐门真值表（含缺键缺省 = 不设门槛） |
| `IntegrationSelfTest.BusinessFrames.cs` | 25 | 业务帧读取辅助：按完整帧与业务 head/sub 读，避免视口插帧被定长读误吞 |
| `IntegrationSelfTest.QuestLoadFixture.cs` | 427 | Quest DS 加载回归共用的固定帧夹具（★ R214 的 Type128 端到端 + ★ R216 的转职实体同步端到端两支用例都在此文件） |
| `GameServerHost.PartyTest.cs` | 11 | 组队邀请/接受与奖励路径测试身份辅助钩子 |
| `GameServerHost.PassiveTest.cs` | 8 | 被动效果专项台架宿主辅助入口 |
| `SelfTestGapRepair20261105.cs` | 379 | 2026-11-05 缺口修复轮承重自检：入场限次并发记账 / 槽重建与装载非法数分账 / AI Rule 判界在 Index 列 |
| `SelfTestCharOpsLegs.cs` | 252 | 2026-11-05 G-52 余项：`F3 16`/`F3 30` 的字节账；续刀加 `F3 26`/`F3 60` 与 `F3 E3`（12B 帧 + 58→40/395→392 已学门反证） |
| `IntegrationSelfTest.CharOpsLegs.cs` | 220 | 2026-11-05 G-52 余项端到端（真 socket）：LoggedIn 发 30 被状态门挡住 → 改名 56B/0x0B 出 + 25B 回 → 选角后 80B/0x33 出且 `[72..79]` == 回包 CharacterIndex；续刀加 `F3 26`/`F3 60` 两段与 `F3 E3`（已学技能 41 → 12B；重复/未学两支必须静默） |
| `IntegrationSelfTest.Mining.cs` | 334 | G-50 采矿族端到端（真 socket）：00 门阶梯（工具不合=18）+ 8B 进度帧 + 20B 承诺回显；01 互指核对→交付（07/00 逐参 235/[39]数量/owner/末参 8）→清场 14B result 3；⑦ 走路 +560 Char 门反证 |

三套合计 **19,669** 行 = **12%**。此为工具定义的SelfTest/IntegrationSelfTest/FrameGolden三份主台架口径，独立台架见第六组。

## 三、CG分发与职责

136个原生外层case、wire映射、子码和静默原生支分别统计。旧“仅25个handler、其余111只进census”是早期快照，已不代表当前生产分派，不再作为覆盖率。

当前入口为 `GameServerHost`、`ClientCodeRemap` 和协议族；机器库存见 `gs_cg_master_rebuilt.tsv` / `gs_unit_ledger.tsv`，语义边界见主账。不能以handler名字、测试helper或某次帧样本替代完整可达链。

## 四、机器断言登记
下列源码字面约束与历史note用于定位和防回归；note不是当前业务待办，字符串命中次数也不证明语义完整。当前状态统一查GS主账，历史note涉及的“未接/布局未证”须先核对现码与验收再引用。
以下保留旧编号以便历史引用。断言内容直接来自 `gs_doc_claims.tsv`；字面匹配只证明对应片段存在，不证明整族已实现。旧编号下的长篇修复过程见压缩原文，当前玩法余支以主账为准。

**5. 断言载体（原缺陷编号）**
- `C01`：file:GameServerHost.cs / count / 期望 3；`hardwareId`。HWID 断链**已修**（刀 1B）：宿主内 hardwareId 出现 3 次（HandleHardwareId 写入 + BuildJoinFrame 实参 + ClientSession 属性）
- `C02`：src / contains / 期望 1；`(ushort)session.Id, raw.Span, session.HardwareId, clientIp)`。真调用点已传四参（刀 1B + E26 客户端 IP）；回退成三参即红 ⇒ 回改 §四-5

**7. 断言载体（原缺陷编号）**
- `C03`：src-prod / count / 期望 1；`new AntiHackManager`。★ 终态（2026-10-30）：GameServerHost 构造时实例化（「无人实例化（死码）」已消除，形态漂移同轮解耦）；技能 CD 门挂 HandleSkillAttack；跳跃支已接（0x19→+5032/+5040，0x10→`AntiHackManager.CheckJuper`）；穿戴门在 `ItemMoveExecutor.PassesTargetSlotGate`（`sub_140390730` 全门序，0x24 背包/交易窗/仓库三条目标槽路径均调用）。普通走路 CheckJuper 仍按静态死结登记跳过（见 §四-58 R66）。

**9. 断言载体（原缺陷编号）**
- `C04`：src / count / 期望 5；`TryDeductMoney`。★ 终态（2026-11-01 R143 换针）：洗点「额度」经一手核对就是**金币本槽**（`sub_140324AC0:255` → 字节 +216，sol2 名 `Money@216`）⇒ 影子 `AvailableQuota` 已删除，本锁改钉金币判定函数（定义 1 + 流内调用 1 + 台架 3 = 5）；不删行，只换针重数。

**22. 断言载体（原缺陷编号）**
- `C05`：src / count / 期望 1；`BroadcastToClientsAsync`。零调用（仅定义处）

**23. 断言载体（原缺陷编号）**
- `C06`：src / contains / 期望 1；`public int Total(int stat) => Base[stat] + Bonus[stat];`。★ Total() 不含 Add[] ⇒ 装备聚合器输出无消费者；改了这行即红 ⇒ 回改 §四-23
- `C07`：src-prod / count / 期望 1；`public static byte[] BuildRecalcNotifyFrame`。52B 重算通知帧生产零调用（★ needle 取完整签名：只写方法名会把本轮新加的注释引用一起算进去，实测 1→2）
- `R49`：src-prod / contains / 期望 2；`CharacterRecalc.BuildRecalcNotifyFrame(attrs)`。【回归锁·原 C34 转档】52B-B 重算通知帧**已接线**（第一百一十三轮加点叶子 · 第一百一十四轮洗点 Applied 分支 ⇒ **两个生产调用点**）—— 原 C34「仍开锁」于接线成功当轮**按门的要求转 R 档、未删行**。任一处调用被删即红（变异 MA/ME 实测 RED）
- `R50`：src-prod / contains / 期望 1；`new[] { recalcNotify, reply }`。【回归锁】52B-B **先于** 52B-A —— 原版叶子 sub_1403FCC60 是在上层 sub_14041E6C0 的 `if (!sub_1403FCC60(...))` **条件里**被调用的，52B-A 在其后才发；两帧**同为 C1 34**（连长度字节都一样）⇒ 乱序客户端与台架必认错。变异 MB 实测 RED（实得 C134A011）
- `R51`：file:GameServerHost.cs / contains / 期望 2；`CharacterRecalc.Recalculate(attrs, session.Inventory, go: go, itemTable: _itemTable);`。【回归锁】生产重算点两个（加点 · 洗点）—— 第一百一十四轮补上洗点那个：此前 `CommandResetFlow` 类注释写着「调 sub_14041FAD0 重算角色属性」而代码里**没有** ⇒ 洗点后 Add/Bonus/Derived 停在旧值。删任一处即红

**24. 断言载体（原缺陷编号）**
- `R15`：src / contains / 期望 1；`&& ReferenceEquals(cachedOwner, obj))`。【回归锁·★ 原 C08 转档】Lua GetUser 代理缓存的身份比对（第七十九轮修：撤掉它 ⇒ 槽回收后脚本读写上一个角色，变异 ①a 实测点名 RED）
- `R19`：src / contains / 期望 1；`_proxyOwners.Remove(cached);`。【回归锁·★ 无台架覆盖，本行是唯一防线】覆盖同槽旧代理时清反查表（治 _proxyOwners 只增不减；变异 ①b 实测 GREEN ⇒ 台架观察不到，只有本门锁它）

**25. 断言载体（原缺陷编号）**
- `R16`：src / contains / 期望 1；`is IOException or SocketException or InvalidDataException or ObjectDisposedException)`。【回归锁·★ 原 C09 转档】上游 catch 过滤器已接 InvalidDataException（第七十九轮修：原来坏帧后该路永久不重连）；★ 2026-10-31 修复轮（A33）再补 ObjectDisposedException —— 并发 Dispose 不再终结重连环，needle 随现状更新
- `R20`：src / contains / 期望 1；`_decoder = new MuPacketStreamDecoder(0x8000);`。【回归锁】解码器每次重连重建（RunAsync 内 1 处；★ 字段那处是 target-typed `new(0x8000)`，字面不同故不计）⇒ 旧连接半帧不会前缀进新连接

**26. 断言载体（原缺陷编号）**
- `C10`：src / contains / 期望 1；`FrameReceived?.Invoke(session, raw)`。客户端读循环裸调 handler，无异常围栏
- `R18`：src / contains / 期望 1；`return 0;   // 归一 0 = 放行（与 :843 的脚本出错支同一约定）`。【回归锁】hook 级 Lua 超时降级为放行、不再上抛打死会话（第七十九轮修；守卫的中止属性未变，另有断言钉 Timeouts+1）

**27. 断言载体（原缺陷编号）**
- `R21`：src-prod / contains / 期望 1；`session.MapNumber = session.Attributes.MapNumber;`。【回归锁·★ 原 C11 转档】MapNumber 装载写者收口（第八十七轮修：由 DS 回包 raw[6338..6339] 装载进 session.MapNumber 与 GameObject Map@358）

**28. 断言载体（原缺陷编号）**
- `R17`：file:EnhanceSkillPassiveProtocol.cs / contains / 期望 1；`if (oneBasedLevel > seg.Values.Length)`。【回归锁·★ 原 C12 转档】GetValueBits 的长度门（第七十九轮修：空值块下原本抛 IndexOutOfRange ⇒ 穿过无围栏读循环 = 掉线；变异 ② 实测点名 RED）

**29. 断言载体（原缺陷编号）**
- `R56`：src-prod / contains / 期望 1；`ViewportTables.BroadcastDestroy(killed.Index)`。【回归锁·原 C13 转档】死亡结算两连的第一连（2026-10-25 统一视口轮接线 = 原版 0x1403C7150 case 64 的 sub_1404B8150 死亡直推；原 C13「仍开死码」于接线当轮按门要求转 R 档、未删行）
- `C14`：src-prod / count / 期望 6；`EnqueueItems`。★ 终态（2026-10-31）：G-02 已接线（生产调用 1 + 注释 2 + Viewport.cs 定义 1 = 4），G-41 镜像判据再加 2 处注释引用 ⇒ 6（调用点未增）。原 expect=1 锁「生产零调用」旧态，门按自身规矩改期望值而不删行。

**30. 断言载体（原缺陷编号）**
- `C15`：src-prod / count / 期望 1；`DrainOutbound`。Lua 出站队列生产无消费者 ⇒ 无界增长 + 公告不送达

**31. 断言载体（原缺陷编号）**
- `C16`：src / contains / 期望 1；`"item-get-reply" => ItemFamilyProtocol.BuildGetReply(),`。金标用无参重载 ⇒ 0x22 成功帧从不被覆盖

**34. 断言载体（原缺陷编号）**
- `C17`：src / count / 期望 1；`LuaHookReturn.PacketRecvRaw => raw,`。★ 终态（2026-10-29 改判「已解」）：按原版 `sub_14005CF70` **原样返回 raw**（`sub_1404162C0` case 254 忽略其值）；本行锁「passthrough 还在」⇒ 改回取反即红。

**35. 断言载体（原缺陷编号）**
- `C18`：src / contains / 期望 1；`public const int PlayerAppearBatchMax = 125;`。与「8192B 可容纳 68×125」的算术矛盾（68×125=8500）

**40. 断言载体（原缺陷编号）**
- `R26`：file:LuaInterpreter.cs / contains / 期望 1；`LuaExecutionGate _gate`。【回归锁】Lua 执行门已入解释器（§四-40① 第一百零二轮修；删门即红）
- `R27`：file:GameObjectTable.cs / contains / 期望 1；`ConcurrentDictionary<int, GameObject> _wrappers`。【回归锁】_wrappers 已换并发字典（§四-40② 第一百零二轮修；换回普通 Dictionary 即红）
- `R28`：file:UpstreamConnection.cs / contains / 期望 1；`SemaphoreSlim _sendGate`。【回归锁】上游发送锁在位（§四-40④ 第一百零二轮修；拆 _sendGate 即红，集成台架 concurrent-send 同步压线级）
- `R31`：file:Viewport.cs / contains / 期望 1；`ConcurrentDictionary<int, Viewport> Slots`。【回归锁】Viewport 槽表已是并发字典（§四-40③ 第一百零三轮修；换回普通 Dictionary 即红 —— M1 台架撞不开那条纳秒窗口 ⇒ 本行是 ③ 的实际防线）
- `R35`：file:MapGroundItems.cs / contains / 期望 1；`private readonly object _sync = new();`。【回归锁】地面分配器实例锁在位（§四-40⑤ 第一百零三轮修；M2 去锁实测 RED：distinct=238/240）
- `R36`：file:GameServerHost.cs / count / 期望 8；`lock (session.ActionSync)`。【回归锁】生产会话动作锁共八处：掉落尾段 · 邮件 D130 · Position/Walk 两入口 · 0x24 移动尾段（2026-10-26 G-22 第一批）· 0x72 换服回线（2026-10-27 入库轮）· A2 任务状态整段（2026-10-27 台账续修）；新增 0x26 宝石读改扣槽（2026-11-04）；tick 另锁捕获的 current，生产回归验证停步串行化。★ 2026-11-06：0x40 restore 身份采纳那一处随进世界 0x40 扩展时序整支撤除（D-42 收尾，联动台账 §13.8），9→8；若离线批量恢复链将来落地，原生形态是否持锁按该轮一手再判。
- `R37`：file:ClientListener.cs / contains / 期望 1；`internal readonly object ActionSync = new();`。【回归锁】会话动作锁字段与锁序不变式在位（§四-40⑥；R36 现覆盖 0x24 移动尾段，0x26 宝石尾段已覆盖，0x22 提交仍开）
- `R88`：file:IntegrationSelfTest.LockOrder.cs / contains / 期望 1；`LuaCalcHostApi.InjectItemDrop`。【回归锁·2026-10-30 R-A02 注入腿余支结案】锁序台架的注入腿必须真走生产的 `CGItemDropRecv` 入口（带真物品落地），退回「自己 `lock` 一下的同序模型」即红 —— 那条模型证明不了生产路径的取锁序。
- `R89`：file:GameServerHost.cs / contains / 期望 1；`ExperienceRateTable.Load(`。【回归锁·2026-10-30 第五轮】经验倍率表启动装载的唯一入口。
- `R90`：file:GameServerHost.RewardPlan.cs / contains / 期望 5；`ExpRatePercent)`。【回归锁·2026-10-30 第五轮】四条经验支（`sub_1403F95B0`/`F9D60`/`FA570`/`FB380`）末段各乘一次率 + `RewardRecipient` 字段声明 = 5 处；少一处即某条支漏乘（原生四支同款末段）。
- `R91`：file:ExperienceRateTable.cs / contains / 期望 1；`public static int ForMasterLevel(`。【回归锁·2026-10-30 第五轮】大师口径取率口（`sub_14035D130`：列 2/3 比 `obj+1924`）必须在，与普通口径（`sub_14035D070`：列 0/1 比 `obj+184`）不可互换。
- `R92`：file:IntegrationSelfTest.MonsterRewardGaps.cs / contains / 期望 1；`CExperienceTable 生产腿`。【回归锁·2026-10-30 第五轮】生产腿三条断言（50%⇒31660 · 100%⇒63320 恒等 · 大师旗换口径）在档。
- `R93`：file:IntegrationSelfTest.PartyExperience.cs / contains / 期望 1；`TryReadDevsRequestWithinAsync(0x30`。【回归锁·2026-10-30 第五轮·夹具订正】断线存档按 DS head `0x30` 定向取 —— 击杀链的 `0x0C` 任务计数查询会串进裸读（帧长远短于 9092，旧判据因此恒红）。
- `R94`：file:ItemMoveExecutor.cs / contains / 期望 3；`RequireReductionStrengthOffset`。【回归锁·2026-10-30 第六轮】穿戴门必须把记录 `+250` 的减免从 Str 需求里扣掉（常量声明 + 扣减 + 拒绝理由两处）；退回「恒按 0」即红。一手 `sub_140390730:53/65`。
- `R95`：file:ItemMoveExecutor.cs / contains / 期望 1；`str < reqStr && ene < entry.RequireEnergy) || dex < reqDex`。【回归锁·2026-10-30 第六轮】替代需求支（KindA=15 类）的 AND 对是 **Str∧Energy**，不是旧的 Str∧Dex —— 写回旧配对会把「力量足而能量不足」错拒。
- `R96`：file:SelfTestNumericConsumers.cs / contains / 期望 1；`checks += RunEquipRequirementChecks();`。【回归锁·2026-10-30 第六轮】`equip-gate` 轮 9 条定点断言挂在 `--numeric-consumer-test`。

**41. 断言载体（原缺陷编号）**
- `R29`：file:GameServerHost.cs / contains / 期望 1；`clientTask.ContinueWith`。【回归锁】accept 任务故障可见（§四-41① 第一百零二轮修；删 OnlyOnFaulted 观察即红）
- `R30`：file:ClientListener.cs / contains / 期望 1；`accept failed`。【回归锁】accept 循环瞬时异常防护（§四-41① 第一百零二轮修；删 catch 即红）
- `R34`：file:GameServerHost.cs / count / 期望 5；`BackgroundTickGuard.Run(`。【回归锁】全部后台循环走一拍围栏（§四-41② 第一百零三轮修；step8 起四个：地面 tick/视口 tick/并发护栏/走路步进 tick；2026-10-17 UDP 心跳刀 +ConnectServerHeartbeatLoopAsync = 五个；任一处退回裸调用即红，M3 实测 RED）
- `R38`：file:ClientListener.cs / contains / 期望 1；`TryRemove(new KeyValuePair<int, ClientSession>`。【回归锁】唯一回收出口按**值** CAS 摘除（§四-41③+§四-42 的共同前置；退回 TryRemove(id) 即红，M4 实测 RED）

**42. 断言载体（原缺陷编号）**
- `R32`：file:ClientListener.cs / contains / 期望 1；`AllocateSessionSlot`。【回归锁】会话号走空闲槽分配器（§四-42 第一百零三轮修；退回 accept 里 ++ 即红，self slot-alloc 三条正面咬住）
- `R33`：file:ClientListener.cs / contains / 期望 1；`public const int MaxSessionSlot = MovementProtocol.MaxSlot;`。【回归锁】槽域门与走路门同源（§四-42；M5 实测 RED：游标不回绕 ⇒ 越界号发出去）—— 原写 not-contains _nextSessionId 的形态已弃：该名字作为**历史陈述**合法地出现在两处注释里，反向 needle 会逼作者删掉解释文字 ⇒ 门不该管这个
- `R39`：file:GameServerHost.cs / count / 期望 5；`SessionSlotReleased +=`。【回归锁】对象包装器/玩家视口/地图握手/第十批 _walkStates 清理 + **2026-10-29 XSV-55~60 轮的断线清理共五个订阅**（4→5 随本轮入库）；R52..R54 继续逐名锁住原三项
- `R52`：file:GameServerHost.cs / contains / 期望 1；`_clientListener.SessionSlotReleased += objectTable.Forget;`。【回归锁】对象包装器身份随槽回收失效
- `R53`：file:GameServerHost.cs / contains / 期望 1；`_clientListener.SessionSlotReleased += ViewportTables.Release;`。【回归锁】玩家视口随槽回收失效
- `R54`：file:GameServerHost.cs / contains / 期望 1；`_clientListener.SessionSlotReleased += MapMoveEngine.ForgetIndex;`。【回归锁】地图握手随槽回收失效
- `R55`：file:GameServerHost.cs / contains / 期望 1；`ViewportTables.PruneSeers(entity, Resolve);`。【回归锁·2026-10-25 改 needle】原锁 `_monsterVisibility.Forget`（随 MonsterVisibility 退役删除，未删行）；现锁 B 侧观察者修剪——怪物观察者名单清理（TickViewports 收尾逐非玩家调用）。

**43. 断言载体（原缺陷编号）**
- `C28`：file:LuaBridgeHost.cs / not-contains / 期望 0；`_scriptAccumulators.Remove`。【仍开锁】0xFE 累加缓冲零回收点（§四-43）；挂会话回收清理即红

**44. 断言载体（原缺陷编号）**
- `R40`：file:EquipmentAggregator.cs / not-contains / 期望 0；`totals[target] -= sign`。【回归锁】FormulaPlusWord 已改 += sign·X（§四-44① 第一百零四轮修；改回 -= 即红，变异 MA 实测 RED：436 的 [700] 由 -17 翻成 +17）

**45. 断言载体（原缺陷编号）**
- `R42`：file:InventoryLedger.cs / contains / 期望 1；`int bits = (2 * (GetByte(230) & 1)) | (4 * (GetByte(229) & 1));`。【回归锁】LABEL_7 必写外观 bits（§四-45 第一百零五轮一手重裁定：装载器 1403E5870 全表填 -1 ⇒ 普通物品恒走 LABEL_7；删掉任一乘数 ⇒ 变异 MA/MC 实测 RED）
- `R43`：file:InventoryLedger.cs / contains / 期望 1；`: GetByte(248);   // LABEL_20 / LABEL_19`。【回归锁】[6] 取 rec[248]（LABEL_19 分支；改回 rec[260] ⇒ 变异 MB 实测 RED：金标往返 [6] 期望 0x00 实得 0xFF）
- `R44`：file:InventoryLedger.cs / contains / 期望 1；`ReadOnlySpan<byte> raw = slot.Raw;`。【回归锁】ItemRecordEncoder.Encode = 单一事实源（2026-10-30 EX29-03 纠错后形态：直接按 DB25 布局 0x140379720 写，**不再**委托 15B 客户端外观编码器；改回 slot.EncodeAppearance15 委托即红）
- `R45`：file:MuunInfoTable.cs / contains / 期望 1；`IsMithrilPair(itemIndex) || IsInMuunRange(itemIndex) || IsListed(itemIndex);`。【回归锁·原 C33 转档】rec[260] 支已建模（第一百零六轮）：五触发谓词在位（含 muun 命中支）；拆掉任一支即红。值域偏差（%5 归一/位扩展/rand()）另账登记仍开

**46. 断言载体（原缺陷编号）**
- `C30`：file:GameServerHost.cs / count / 期望 18；`CombatPipeline.`。★ 终态（2026-11-03 R205 ⇒ 18）：战斗门链逐轮接线累计（2026-10-24 改判 0→7 → 10-25 第五个生产注入 ⇒ 8 → 10-29 入库轮 ⇒ 9 → A-N2 +1 ⇒ 10 → 第五刀 +2（含跳跃支 `ReadSkillRecordField` 读 `SkillRecordField(skill, 272)`）⇒ 12 → 第八轮选角装载腿把 `CombatPipeline.SkillRecordField` 作 `recordField` 交给 `ObjectSkillList.FromDataServerMagicList`（注入点未新增）⇒ 14 → 2026-11-03 高/危修复轮（存活门 + `ApplyUserDamage` 玩家接管口 + TargetFilter 尾段）⇒ 18）。⚠ 旧句「`SkillRadio` 未接 ⇒ `HitJudge` radio 恒 -1」已作废（现值有生产赋值、门已活）；当前 0x19 已调用伤害计算并构造伤害/血量帧，未完场景见主账，不以字面计数推断业务完整度。

**47. 断言载体（原缺陷编号）**
- `C31`：file:LuaBridgeHost.cs / not-contains / 期望 ；`list[0](args)`。【已修 ⇒ 改锁 absence】「Dispatch fan-out 首 handler 预调用」与原版不符（`Routes.lua` 同名全局**覆盖** `ScriptCore.lua` 的 `BridgeFunction_OnPacketRecv`）⇒ 预调用已整支摘除，按「直接注册 > attach fan-out」分派；needle 取核心子串（旧 needle 是 C#11 原始字符串字面量，全文匹配会把本行自身算进去、恒得 1 门被废）。

**53. 断言载体（原缺陷编号）**
- `R41`：file:EquipmentAggregator.cs / contains / 期望 1；`GameObjectStorage.TryGetI32(go, byteOffset, out int value)`。【回归锁】公式实参改走镜像感知读原语（§四-53 第一百零四轮发现并同日修；退回直读 Shadow ⇒ 变异 MF 实测 RED，agg104-46 实得 7）

**54. 断言载体（原缺陷编号）**
- `C32`：file:GameObjectStorage.cs / contains / 期望 1；`if (s.Attributes is { } a) { a.Base[i] = ToInt(v); }`。【仍开锁】镜像 setter 静默丢弃形态在位（§四-54，需拍板）；改成回传落空或按需建 Attributes 即红

**56. 断言载体（原缺陷编号）**
- `C33`：src-prod / count / 期望 3；`CloseGameServerSaveData`。【仍开锁】死配置形态在位（§四-56）—— `src-prod` 已排除完整台架集合；生产三次命中 = `GameServerConfig.cs:155` 声明 1 + `:313` 一行里属性名与 ini 键名各一次。`CharacterSaveIntegrationTest.cs:51` 是台架赋值，不计生产。存档路径零消费点，拨开关无效；接线或删除该键即红。原版极性与消费者仍未取证，不凭键名接线以免丢角色数据。

**57. 断言载体（原缺陷编号）**
- `R60`：file:GameServerHost.cs / contains / 期望 1；`if (TryWarehouseStore(session, request)) return;`。【回归锁·2026-10-29 P0-6】0x24 旗 2 背→仓必须在 ActionSync 内进 `TryWarehouseStore`；删掉即回退为「仓库打开仍 24B 拒」。
- `R61`：file:WarehouseProtocol.cs / contains / 期望 1；`public static int ComputeFee(int level, short password)`。【回归锁·2026-10-29 P0-6】取件手续费 `sub_1404B9DF0` 唯一承载；删/改名即手续费链失据（数值由 `RunWarehouseMoveChecks` 钉：350→4900、350+PW→5600）。
- `R62`：file:WarehouseProtocol.cs / contains / 期望 1；`public static ItemSlot[] DecodeSlots(ReadOnlySpan<byte> items, ItemTable table)`。【回归锁·2026-10-29 P0-6】仓库装载 = 240×312B 模型入口（`sub_1404BA590` 同态）；退回「6000B 原样转发」即取放无处落账。
- `R63`：file:WarehouseIntegrationSelfTest.cs / contains / 期望 1；`0x24 store accepts the inventory item and replies with the warehouse slot record`。【回归锁·2026-10-29 P0-6】真 socket 存入断言在场；删掉即存/取/仓内移动 + 手续费 + 重编码存档的端到端防线消失。
- `R85`：file:WarehouseMoveExecutor.cs / contains / 期望 1；`LuckyItemTable.IsLuckyItem(movedIndex)`。【回归锁·2026-10-30 G-22】`sub_140395740:66..78` 的 LuckyItem 树 `i_34` 禁存门；删掉即回到「Lucky 奖励装备可存仓」。
- `R86`：file:GameServerHost.cs / contains / 期望 1；`LuckyItemTable.Load(`。【回归锁·2026-10-30 G-22】启动装载 `LuckySystem.xml` 的唯一入口；摘掉即表恒空、R85 门静默失效。
- `R87`：file:WarehouseIntegrationSelfTest.cs / contains / 期望 1；`0x24 store rejects a LuckyItem and echoes the source slot/appearance`。【回归锁·2026-10-30 G-22】真 socket 拒绝 + 源槽不变断言；只留单元替身不足以证明生产路径。

**58. 断言载体（原缺陷编号）**
- `R64`：file:GameServerHost.cs / contains / 期望 1；`_antiHack.CheckMapMoveDistance(`。【回归锁·2026-10-29 P1-14】走路门①必须走配置化判定（AntihackOnMoveDistanceX 双轴）；退回 MovementProtocol 硬编 15 即红。
- `R65`：file:GameServerHost.cs / contains / 期望 1；`_config.AntihackOnMoveDistanceX, _config.AntihackOnMoveDistanceY)`。【回归锁·2026-10-29 P1-14】走路门② X/Y 分别吃两个配置键（原生 43AC/43B0）；合并成单键或硬编即回退。
- `R66`：file:AntiHackManager.cs / contains / 期望 1；`internal bool CheckJuper(`。【回归锁·2026-10-29 P1-14 / 2026-10-30 续修】CheckJuper 判据 = 跳类白名单（0x13..0x18 · 0x104 · 0x106..0x109 · 0x10D · 631/651/813/2028/2082）+ 目标对象门 + 技能记录 `+272` Range（`sub_1402BCD80`）；换回 AntihackOnMoveDistanceX 占位即回退。
- `R81`：file:GameServerHost.cs / contains / 期望 1；`_antiHack.CheckJuper(`。【回归锁·2026-10-30 G-33/39】0x10 跳跃支必须真调 CheckJuper（`obj+5040 != 0` 的反向）；只解析帧不判即回退成「任意坐标跳跃」。
- `R82`：file:GameServerHost.cs / contains / 期望 1；`caster.TrySet("TemporalSkillIndex", skillIndex);`。【回归锁·2026-10-30 G-33/39】0x19 施法成功必须落 `+5040`；摘掉后 0x10 永远走普通走路支，跳跃门失效。
- `R83`：file:MovementProtocol.cs / contains / 期望 1；`public static bool TryParseJumpPositionFrame(`。【回归锁·2026-10-30 G-33/39】0x10 帧 `[4]<<8|[6]` 技能号与 `[8..9]` 目标槽的唯一解析点；删/改名即跳类校验失去输入。
- `R84`：file:GameServerConfig.cs / contains / 期望 1；`AntihackOnTeleportDistanceX = ini.GetInt32(section, "AntihackOnTeleportDistanceX", 200),`。【回归锁·2026-10-30 P1-14】0x10 距离门吃 `AntihackOnTeleportDistanceX/Y`（dword_1444D43BC/43C0），不是 0xD7 的 OnMoveDistance。

**59. 断言载体（原缺陷编号）**
- `R67`：file:GameServerHost.EventItemBag.cs / contains / 期望 2；`RetainUnsentRewardBatch(session, record.Index, drops);`。【回归锁·2026-10-29 G-37/N4】classic 与 Ex 两个提交点的「入队前失败」腿都必须落发奖 outbox；少一处即该支回退为整批静默丢（只打一行 Warn）。
- `R68`：file:GameServerHost.cs / contains / 期望 1；`SweepRewardOutbox();`。【回归锁·2026-10-29 G-37/N4】重放腿挂在 1 s 地面拍（同 _itemSerialRequests.Expire 同拍）；摘掉即 outbox 只写不读，退化成「换个地方存着但永不补发」。
- `R69`：file:GameServerHost.cs / contains / 期望 1；`LoadRetainedRewardBatches();`。【回归锁·2026-10-29 G-37/N4】RunAsync 启动装载在场；删掉即盘上待发批次对本进程不可见（异主隔离逻辑也失去唯一入口）。
- `R70`：file:GameServerHost.RewardOutbox.cs / contains / 期望 1；`private void RetainUnsentRewardBatch(ClientSession session, int bagIndex,`。【回归锁·2026-10-29 G-37/N4】登记点唯一承载（切块 + 原子落盘 + 满额计 Lost）；改名/删除即 R67 的两处调用失据。
- `R71`：file:RewardOutboxStore.cs / contains / 期望 1；`internal static RewardBatchVerdict Classify(RetainedRewardBatch? batch, Guid owner, int ttlMs, DateTime nowUtc)`。【回归锁·2026-10-29 G-37/N4】四态归类（坏件 > 异主 > 过期 > 可重放）唯一承载；把异主改成可重放即跨进程二次投递风险回归（自检 17 条钉死优先级）。
- `R72`：file:SelfTestNumericConsumers.cs / contains / 期望 1；`checks += RunRewardOutboxChecks();`。【回归锁·2026-10-29 G-37/N4】outbox 磁盘面 17 条定点断言挂在 --numeric-consumer-test（111→128）；摘掉即切块/编解码/归类/隔离全无数。

**60. 断言载体（原缺陷编号）**
- `R73`：file:GameServerHost.Warehouse.cs / contains / 期望 1；`frame[2] == WarehouseProtocol.ClientMoneyMove`。【回归锁·2026-10-29 G-38①】CG 0x81 必须进仓库分流链（wire 0xC4 → 内码 0x81，原生 sub_1404162C0:case 129）；摘掉即「玩家点金币存入/取出毫无反应」复发。
- `R74`：file:GameServerHost.Warehouse.cs / contains / 期望 1；`private void HandleWarehouseMoneyMove(ClientSession session, ReadOnlySpan<byte> frame)`。【回归锁·2026-10-29 G-38①】sub_1404B9E60 的唯一承载（存不查锁 / 取要锁≠1 / 手续费先扣背包钱再扣仓钱 / 都不够整笔回滚 / 方向≥2 零回帧）。
- `R75`：file:WarehouseProtocol.cs / contains / 期望 1；`frame[3] = (byte)(success ? 0x01 : 0x00);`。【回归锁·2026-10-29 G-38①】回帧常量 = 原生 0x01B70CC1 / 0x00B70CC1，且**失败载荷清零**（v33=0）；改成回显旧值即与客户端「钱没变」自绘口径分家。
- `R76`：file:WarehouseIntegrationSelfTest.cs / contains / 期望 1；`取出现金回帧`。【回归锁·2026-10-29 G-38①】真 socket 用例钉住「取出 1,000 后背包 1,100 < 手续费 5,600 ⇒ 改扣仓钱、只发一次 22B 同步、仓钱 1,345,723」—— 这条支没有任何单元替身。

**61. 断言载体（原缺陷编号）**
- `R77`：file:GameServerHost.MonsterCombat.cs / contains / 期望 1；`DispatchLuaHook(LuaHook.CheckUserTarget, attack.Index, session.Id)`。【回归锁·2026-10-29 第六刀】OnCheckUserTarget 必须在**落伤害之前**派发（原生 sub_1402BD460:826 同位）；挪到 Roll 之后就变成「打了再撤销」，与原版 return 0 不同形。
- `R78`：file:GameServerHost.MonsterCombat.cs / not-contains / 期望0；`TryVetoKill`。2026-11-05 原生复核：PK/敌对钩子不能作为死亡门，旧断言锁定了误解，现改为禁止误接。
- `R79`：file:GameServerHost.MonsterCombat.cs / contains / 期望 1；`internal bool KillPlayer(GameObject victim, ClientSession session, int killerIndex)`。【回归锁·2026-10-29 第六刀】KillPlayer 返回 bool（否决 ⇒ 调用方不发死亡帧）；退回 void 即否决信号在两条调用链上丢失。
- `R80`：file:SelfTestNumericConsumers.cs / contains / 期望 1；`checks += RunLuaUserGateChecks(host);`。【回归锁·2026-10-29 第六刀】零派发钩子 6 条定点断言挂在 --numeric-consumer-test（128→134）；摘掉即「有派发 / 默认放行 / 否决不落五连写」三条无据。
## 五、证据裁决

wire/内码、CG/DG/下行、一级/子码必须分域。原版空实现或不回帧不是业务缺口；旧季同号不是 S21 合同。判据、误报订正和地址见协议与取证手册及专题取证档。

## 六、零引用成员（现值由 `tools/gs_zeroref_census.py` 直出 = **453 项**；口径写在脚本里）

> **2026-11-06 本轮复跑现值 = 453 项**（扫描 449 个 `.cs`、具名成员 6,855 个）。这是整词声明零引用口径；旧 450/451/452 项为先前快照，不推导缺口或完成率。

历史各轮数值只在原文包保留，不再将同一个当前数回填到不同日期。运行 `python -X utf8 S21-GameServer/tools/gs_zeroref_census.py --by-file` 取得清单；零引用不是功能缺口数，反射、delegate、导出与仅测试成员需分开。

## 七、台架与盲区

入口及参数以 `src/Program.cs` 为准。`--self-test` 验局部合同，`--integration-test` 验本仓 socket 链，`--golden-test` 验现有帧夹具；均不能替代厂商客户端/真 SQL/多 GS 联调。G7 校验源码字面断言，G18 校验表格列数；二者不判业务完整性。集成运行期间不得并行构建，取帧时序债见主账。

## 九、工具与复现

```powershell
python -X utf8 S21-GameServer/tools/preflight.py
python -X utf8 S21-GameServer/tools/gs_doc_claim_gate.py
python -X utf8 S21-GameServer/tools/gs_size_census.py
python -X utf8 S21-GameServer/tools/gs_zeroref_census.py
python -X utf8 S21-GameServer/tools/gs_func_index.py --check
```

工具失败应按具体差集定位，不引用旧流水里的“全绿”结论。

## 十、开放事项入口

所有当前缺陷、实现余支和验收边界统一维护于 [GS 统一总账](GS缺口总账_2026-10-25.md)。历史已销账条目与被推翻判决见 [流水归档](GameServer_流水归档_2026-09-27.md)（冷层）与 git 历史；本节不再追加轮次流水。

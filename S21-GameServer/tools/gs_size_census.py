#!/usr/bin/env python3
"""GameServer 规模账 —— 把「代码地图 §二」那张逐文件表变成**机器账**。

为什么有这个工具（代码地图 §十 的挂账，已挂四轮）：

  §二 的标题行数、六组小计、逐文件行数历来靠**手追**。手追的代价已经付过四次：
    · 第廿五轮：分表合计比标题少 2,023；追平时才抓出 `EffectTable.cs` / `EffectInstances.cs`
      **两行从未进过任何分组表** ⇒ 那条欠账公告自己也是「只对了总数、没对成员」的产物，
      所以它连「少了两行」都看不见。
    · 第廿八轮：同一轮内该数漂了两次（24,377 → 24,568 → 24,585）。
    · 第廿九轮：§八 处置表写「六组 = 标题 ✓ 闭合」，而标题行印的是 24,568（漏回写）。
  ⇒ 结论从「规模数字宜工具直出」升级为「**手追必漏**」。本脚本就是那笔账的机器门。

口径（写死在这里，不写进文档 —— 文档里的分组表会随实装漂）：

  文件集 = `git ls-files 'S21-GameServer/src/*.cs'`
           ∪ `git ls-files --others --exclude-standard 'S21-GameServer/src/*.cs'`
           （已跟踪 + 未跟踪未忽略；第三十五轮补盲区，避免新写的 .cs 在 git add 前整门漏掉）。
  行数   = `wc -l` 语义（按 `\\n` 计数，与 GNU wc 一致）。
  分组   = 下方 GROUPS。

★ 本工具与「手追」的关键差别：它**同时报成员差集** ——
  「磁盘上有、却不在任何分组里」的文件，以及「分组里有、磁盘上却没有」的名字。
  第廿五轮那次漏登两行，正是前者。

★★ **第四十三轮补上第二半：本工具现在真的去读 §二 那张表了。**
  上面那段自述（「把 §二 那张逐文件表变成机器账」）此前**只做到一半** ——
  它算得出逐文件行数，却从没拿 §二 写的那一列来比 ⇒ 于是 G1 门全绿的同时，
  §二 里可以躺着任意多个错数（第四十二轮实测抓到：`SkillTableXmlLoader.cs` 表写 **346**、
  磁盘直出 **453**，门一声不吭）。⇒ 「**有门 ≠ 门管得住**」。
  现默认执行三项比对（缺任一项即退出码 1）：
    ① §二 每一行的 `行数` 列 == 磁盘直出值（差值逐行报出）
    ② `src/` 下**每一个** `.cs` 在 §二 **恰好出现一次**（少 = 漏登；多 = 重复登）
       ★ 2026-10-17 订正：本行原写「55 个 `.cs`」，而当时门自己校的是 84 个 ⇒
       **工具的自述数字没有门**，改一行代码就腐。现按「不承载才解决」摘除件数，只留判据本身。
    ③ §二 里出现了工具不认的文件名（改了名 / 删了文件却没删行）
  ⚠ **找不到 §二 时判失败，不走「跳过即通过」** —— 与总账 §42.7 那笔「静默跳过」的账同族：
  一扇门在"读不到依据"时返回成功，就等于没门。

用法：
  python S21-GameServer/tools/gs_size_census.py            # 六组小计 + 差集 + **§二 逐行比对**
  python S21-GameServer/tools/gs_size_census.py --files    # 另附逐文件行数（可直接回写 §二）
  python S21-GameServer/tools/gs_size_census.py --no-doc-check   # 只算磁盘账，不读 §二（调试用）
  python S21-GameServer/tools/gs_size_census.py --json out.json
退出码：0 = 分组与磁盘**精确闭合**且 **§二 逐行相符**；1 = 存在任一差集。

★★ **2026-09-22 梳理轮补第三半：§二 的标题 / 六组小计 / 三套台架合计也纳入比对**。
  第四十三轮那道门只咬**逐文件「行」列**，这三类数**不在比对面内** ⇒ 同日就撞到两种形态：
  ① G1 全绿的同时 §二 标题写着 `33,777`、直出 `33,979`（**门咬住成员列、标题裸奔**）；
  ② 三套台架合计 `10,590` 那一行漂了，**靠人工发现**（而那次改动 G1 本来是红的）。
  ⇒ 判据：`## 二、逐文件清单（N 个 / M 行）` · 六条 `### （i）… N 个 · X 行 · Y%`
    · `三套合计 **N** 行 = **P**%`，三者逐位对撞直出；★ **任一读不到即判失败**（同「跳过即通过」那戒）。
  ⚠ 副作用（已知且接受）：**占比也进判据** ⇒ 任何一次行数增减都会连带改掉全部六条小标题的百分数，
    漏改一条即红。这正是目的：那六条小标题是 §二 里唯一承载这组数的位置（§二 表下方已**摘除重述**）。
"""
import json
import os
import re
import subprocess
import sys

# ── 输出编码兜底（沿用 2026-09-20 第十五轮 gs_gap_reconcile.py 的先例）──────────
# 本脚本会打印 ★/⚠/✅ 等非 GBK 字形；Windows 中文控制台 stdout.encoding = gbk，
# 不兜底会抛 UnicodeEncodeError 并中断对账。只改 errors：装饰字形退化成 '?'，
# 中文与全部数字照常 ⇒ 结果不依赖 PYTHONIOENCODING。
for _stream in (sys.stdout, sys.stderr):
    try:
        _stream.reconfigure(errors="replace")
    except Exception:
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC_REL = "S21-GameServer/src"
MAP_REL = "S21-GameServer/docs/GameServer_代码地图_2026-09-20.md"

# §二 那张逐文件表的行形状：| `Name.cs` | 1,992 | 入口 | 接线 |
# 只认「第一列是反引号 .cs 文件名、第二列是纯数字（可带千分位）」的行 ⇒ 说明行/表头行自然被跳过。
DOC_ROW_RE = re.compile(r"^\|\s*`([A-Za-z0-9_.]+\.cs)`\s*\|\s*([\d,]+)\s*\|")

# 六组互斥分组 —— 与代码地图 §二 的 (1)~(6) 一一对应。
# ⚠ 新增 .cs 必须落进某一组，否则工具以退出码 1 报差集（这就是那道机器门）。
GROUPS = [
    ("(1) 骨架 / 宿主 / 网络层", [
        "GameServerHost.cs", "GameServerHost.DataPlaneB1.cs", "GameServerHost.DataPlaneB2.cs", "GameServerHost.DataPlaneB3.cs", "GameServerHost.DataPlaneB3b.cs", "GameServerHost.DataPlaneB4.cs", "GameServerHost.DataPlaneB5.cs", "GameServerHost.DataPlaneB6.cs", "GameServerHost.DataPlaneB7.cs", 
        # ★ 2026-11-05 G-50：采矿三支处理器（宿主分部落第 1 组，与其余 handler 同处）。
        "GameServerHost.Mining.cs", "GameServerHost.ItemDecomposition.cs", "GameServerHost.Coint.cs", "GameServerHost.EnhanceSkillTree.cs", "GameServerHost.ChaosMix.cs", "ClientCodeRemap.cs", "FrameGolden.cs", "ClientListener.cs", "UpstreamConnection.cs", "CombatPipeline.cs",
        # ★ 2026-10-29 G-29 活动闭环第一圈：入场限次 DS 腿（0xEC 构帧/消费）、排期机制（CScheduleManager 等价物）、
        #   活动控制器与宿主 EventLoop 驱动。归本组理由 = 宿主外连协议骨架 + 宿主侧驱动，与 UpstreamConnection 同层。
        "EventEntryLimitProtocol.cs", "EventSchedule.cs", "GameServerHost.EventActivity.cs",
        # ★ 2026-11-02 R171/R172：活动件族的数据面（分节件读者 + 血堡件 + BossBattle 件与实例状态）。
        "SectionDataFile.cs", "BloodCastleEventTable.cs",
        # ★ 2026-10-30 数据消费（Event.dat/Common.dat 活动开关族）首次接上生产消费的两条腿：
        #   八族 SetState BLANK 门控（0x1403D8CE0）+ DG 0x26 → A7/36 清单推送（sub_14035C4C0）。
        #   归本组理由 = 前者挂宿主阶段机、后者是 DG/GC 协议骨架构造器，与 EventActivity/EventEntryLimit 同层。
        "EventEnableGate.cs", "EventSwitchListProtocol.cs",
        # ★ 2026-10-30 G-29：BossBattle 入场腿（CG 0x8B/08，sub_1401B4240）—— 帧层构造器 + 宿主 partial。
        "BossBattleProtocol.cs", "GameServerHost.BossBattle.cs",
        # ★ 2026-11-02 R172：BossBattle 件面 + 实例状态（dword_144CEFFB0 等价旗与 50 槽占用表）。
        "BossBattleEventTable.cs", "BossBattleEventInstance.cs",
        # ★ 2026-10-30 第六轮收尾（G1 成员闭合）：两个宿主 partial 此前只进 §二、未进分组。
        #   归本组理由 = 与 GameServerHost.CharacterSave.cs 同为「宿主侧生命周期限定的 partial」：
        #   一个是账号个人码门（sub_1404A9040）的宿主接线，一个是 EX30/01 购买找回账本的自动消费方。
        "GameServerHost.PersonalCode.cs", "GameServerHost.ShopRecovery.cs",
        # ★ 2026-10-30 G-06：0x59/03 PlayGuide 确认（sub_1404160F0）—— 协议判据 + 宿主 partial。
        "PlayGuideProtocol.cs", "GameServerHost.PlayGuide.cs",
        # ★ 2026-10-30 G-06：0x59/04 收藏传送点（sub_1403041C0）—— 请求侧全接的协议件。
        "FavoriteWarpProtocol.cs",
        # ★ 2026-10-30 G-06：0x19 支持型分支的记录与计数（只存不应用）。
        "SupportSkillBuffs.cs",
        # ★ 2026-10-30 G-09「放技」：MonsterSkill/Unit/Element 三表的决策器（挂进 MonsterWorld.TickAi）。
        "MonsterSkillCasting.cs",
        # Host partial: character-save lifecycle and retry submission.
        "GameServerHost.CharacterSave.cs",
        # ★ 2026-10-26 Guild↔DataServer request/response lifecycle and pending correlation are host infrastructure.
        "GameServerHost.GuildDataServer.cs", "GuildDataServerProtocol.cs", "GuildCreatePendingTracker.cs",
        # ★ 2026-10-25 JS 联动轮：JoinServer 发送侧 partial + 链路帧族。
        #   归本组的理由 = 宿主外连/协议骨架（与 UpstreamConnection / GameProtocol 同层）。
        "GameServerHost.JoinLink.cs", "JoinServerLinkProtocol.cs",
        "GameServerHost.UpstreamReplies.cs", "UpstreamReplyProtocol.cs", "FriendReplyProtocol.cs",
        # ★ 2026-10-26 G4 补全轮：EXDS 裸帧链路（上行 26 支发送器 + 回帧解析）与宿主侧三族客户端入口
        #   （0xEF 组队匹配 10 支 / 0x7C 个人商店 / 0xBF helper 注册）。
        #   归本组理由 = 外连协议骨架（与 UpstreamConnection / FriendProtocol 同层），不属任何业务族。
        "ExDataServerOuterProtocol.cs", "GameServerHost.EXDataServer.cs",
        "GameServerHost.Monsters.cs", "GameServerHost.MonsterCombat.cs", "GameServerHost.MonsterRewards.cs",
        "GameServerHost.Respawn.cs",
        # ★ 2026-10-27 交易轮：交易五码 + 0x24 交易窗两支 + +1164 状态字（宿主业务 partial）。
        "GameServerHost.Trade.cs",
        "MonsterSpawnData.cs", "MonsterWorld.cs", "MonsterSimulation.cs", "MonsterProtocol.cs",
        # ★ 2026-10-30 G-09：五张 AI 表接进状态机（sub_1403D0150 的等价物）。
        "MonsterAiAutomata.cs",
        # ★ 2026-10-25 统一视口轮：MonsterVisibility.cs 退役删除（两套成员关系合一进 ViewportTables）。

        "GameProtocol.cs", "Program.cs", "AntiHackManager.cs", "AntiHackDispositionProtocol.cs",
        "EnhanceSkillTreeGate.cs", "GameServerConfig.cs",
        "ServerLog.cs", "IniDocument.cs", "HeadCensus.cs", "GameOptions.cs", "DataAudit.cs",
        "QuestWindowsManager.cs", "TransportCipher.cs",
        # ★ 第九十八轮基线（2026-10-23）：事件循环骨架（定时/状态驱动任务 + 事件状态存储 + 日滚存）。
        #   归本组的理由 = 它是**宿主基础设施**（与 ServerLog / HeadCensus 同层），
        #   不属任何业务域；四档间隔常量（AI 100ms / 视口 1000ms / 事件 1000ms / 存盘 60000ms）
        #   即原版的调度分层。实现体见 impl/03-EventLoop骨架.md。
        "EventLoop.cs",
        # ★ 2026-11-06 活动状态迁移层（G-29 后续刀）：移植 OpenMU <c>GameLogic/StateMachine.cs</c> + <c>State.cs</c>（MIT），
        #   补 EventLoop 三件骨架「排星期/时段开门之外」缺的**状态迁移**那一层；因本仓 MonsterAiAutomata /
        #   ObjectContributionLedger 已各占一个 `State` 名，类名改 `EventTransitionState`。
        #   归本组的理由 = 与 EventLoop.cs 同层（宿主基础设施，不属任何业务域）。
        "EventStateMachine.cs",
        # ★ 第九十八轮（2026-10-23）：GM 命令族（CCommandManager）—— 74 tag 登记 + 14 命令实装。
        #   归本组的理由 = 它是**宿主面的运维/测试操作面**（分派器 + 上下文 + 帧构造器），
        #   与 ScriptPacketChannel（0xFE 脚本通道）同层：**不经由任何业务域的协议族**，
        #   而是独立入口（实为**聊天帧正文以 '/' 开头的文本命令**，非 DEVS 帧）。
        #   实现体见 impl/GS-GM命令族-本轮实装.md。
        "GmCommandProtocol.cs", "GmCommandContext.cs", "GmCommandHandlers.cs",
        # ★ 2026-10-25 chat / multi-map / host-session integrations: host partials and
        #   their protocol or directory orchestration entry points belong with the host.
        "ChatProtocol.cs", "GameServerHost.Chat.cs", "GameServerHost.ItemSerial.cs",
        # ★ 2026-10-27 聊天/跨服续修入库轮：host partials + 其协议件（与 ChatProtocol.cs 同层）。
        "AssemblyInfo.CrossServer.cs", "ChatDataServerProtocol.cs",
        "GameServerHost.AccountLevel.cs", "GameServerHost.CharacterRequests.cs",
        "GameServerHost.ChatDataServer.cs", "GameServerHost.GuildChat.cs",
        "GameServerHost.MapRouting.cs", "GameServerHost.Notices.cs",
        "GameServerHost.SaveOutbox.cs", "GameServerHost.Whisper.cs",
        # ★ 2026-10-29 G-37（对比册 N4）：发奖 outbox 宿主腿，与角色存档 outbox 同组同构。
        "GameServerHost.RewardOutbox.cs",
        "GensFamilyProtocol.cs", "GuildChatProtocol.cs", "NoticeProtocol.cs", "WhisperProtocol.cs",
        # ★ 2026-10-27 跨服缺口闭环：AMS / QueryManager / QuestDataServer DS host partial 与协议件。
        "GameServerHost.AmsDataServer.cs", "AmsDataServerProtocol.cs",
        "GameServerHost.QueryManager.cs", "QueryManagerDataServerProtocol.cs",
        "GameServerHost.QuestDataServer.cs",
        # ★ 2026-10-27 仓库 DS 请求宿主 partial 归宿主/链路层；帧布局协议归物品/容器族。
        "GameServerHost.Warehouse.cs",
        "GameServerHost.Party.cs", "MonsterSpawnDirectory.cs", "GameServerHost.RecognizedSubcodes.cs",
        "SwallowedPacketProtocol.cs",
        # ★ 2026-10-25 组队经验轮：击杀奖励计划（原版 3FA570/3FB380/3F95B0 三支的分配算式与
        #   地图倍率读取）。归本组的理由 = 与 GameServerHost.MonsterRewards.cs / Monsters.cs
        #   同层（宿主奖励支），不是物品族、也不是属性模型。
        "GameServerHost.RewardPlan.cs", "PartyExperience.cs", "MonsterRewardMapRates.cs",
        # ★ 2026-10-29 六服全量入库轮：XSV-55~60 与商店/发奖/技能三批**宿主业务 partial** 首次入库
        #   （它们在 HEAD 之外漂了 10-26~10-29 三天，G10 的「磁盘有、git 无」就是这批）。
        #   归本组的理由 = 与 GameServerHost.Warehouse.cs / .GuildDataServer.cs / .QuestDataServer.cs
        #   同层：宿主侧 DS 读写支与客户端回程，不是物品族帧、也不是属性模型。
        "GameServerHost.BattlePass.cs", "GameServerHost.CashShop.cs", "GameServerHost.PeriodicItems.cs",
        "GameServerHost.CharacterExtensions.cs", "GameServerHost.DataServerPush.cs",
        "GameServerHost.DeathRecovery.cs", "GameServerHost.EventItemBag.cs",
        "GameServerHost.NumericConsumers.cs",
        "GameServerHost.Shop.cs", "GameServerHost.ShopPurchase.cs", "GameServerHost.ShopWithdraw.cs",
        # G-34 NPC shop data + host.
        "ShopTable.cs", "GameServerHost.NpcShop.cs",
        "GameServerHost.SkillCalc.cs",
        # ★ 同轮：迷宫联赛的**宿主集成支**（CG 77/18 请求 → DS 77/08 消费 → 客户端投影）与宿主同层；
        #   其帧布局 CharacterExtensionProtocol / DeathRecoveryProtocol / LabyrinthLeagueProtocol
        #   一律归 (2) 角色/选角链（与 QuestKillCountProtocol.cs 的先例同判）。
        "LabyrinthLeagueIntegration.cs",
    ]),
    ("(2) 角色 / 属性 / 选角链", [
        "CharacterOpsProtocol.cs", "CharacterAttributes.cs", "EquipmentAppearance.cs",
        "CharacterSaveProtocol.cs",
        "AddPointProtocol.cs", "CommandResetProtocol.cs", "CharacterListProtocol.cs",
        "JoinAuthProtocol.cs", "CharacterRecalc.cs", "ObjectContributionLedger.cs", "CharacterCreationLimitTable.cs",
        "MovementProtocol.cs", "QuestProtocol.cs", "MainCheckProtocol.cs",
        "QuestTable.cs", "QuestObjectiveTable.cs", "QuestProgressTable.cs", "QuestRewardTable.cs",
        # ★ 第九十八轮基线（2026-10-23）：任务目标推进钩子（怪物死亡 → 击杀计数 + 26B 计数帧）。
        #   归本组的理由 = 它是**老任务链的写侧**，与 QuestProtocol / QuestProgressTable 同族；
        #   原版 CQuest::MonsterKill = sub_14042A520。实现体见 impl/CS-任务目标推进钩子-本轮实装.md。
        "QuestObjectiveHooks.cs",
        # ★ 2026-10-27 任务计数 DS 上行帧族属于角色/任务协议面。
        "QuestKillCountProtocol.cs",
        "MonsterRewards.cs",
        # ★ 2026-10-29 六服全量入库轮：角色侧数值装载与 DS 读腿帧布局首次入库。
        #   归本组的理由 = `Character.dat` 是**角色属性/伤害**数值面（与 CharacterAttributes.cs
        #   · CharacterCreationLimitTable.cs 同族），四份协议件都是选角期角色读腿的帧布局
        #   （与同组 QuestKillCountProtocol.cs「DS 上行帧族属角色/任务协议面」同判）。
        "CharacterInfoTable.cs", "CharacterDamageRates.cs",
        "CharacterExtensionProtocol.cs", "DeathRecoveryProtocol.cs", "LabyrinthLeagueProtocol.cs",
        # ★ G-20：大师技能树 DS 0x0D/00·30 协议 + 宿主装载/授予/存档腿（角色/属性/选角链）。
        "MasterSkillTreeProtocol.cs",
        # ★ 2026-10-30 归组：Ruud 存档上行 28B DEVS head 0xEA（sub_140438AF0 的调用者）——
        #   归本组理由 = 角色存档族的一条上行腿，与 MasterSkillTree 0x0D/30 同层。
        "RuudSaveProtocol.cs",
    ]),
    ("(3) 物品族 + effect 码族", [
        "InventoryLedger.cs", "ItemMoveExecutor.cs", "WarehouseMoveExecutor.cs", "CustomJewelTable.cs", "ItemFamilyProtocol.cs", "ItemGetGuards.cs",
        "MapGroundItems.cs", "InventoryGrid.cs", "ActiveSummonSlots.cs", "ItemTable.cs",
        "DuplicateItemGuard.cs", "ItemOptionMaskExemptions.cs", "EffectTable.cs",
        "MiningTable.cs",
        "EffectInstances.cs", "InventoryCointManager.cs", "GameObjectSkillTables.cs",
        "SkillTableXmlLoader.cs", "FormulaTable.cs", "FormulaEvaluator.cs", "EnhanceSkillTreeXmlLoader.cs",
        "EnhanceSkillTreePassiveXmlLoader.cs", "MagicFieldXmlLoader.cs", "EnhanceSkillPassiveProtocol.cs", "EnhanceSkillMainTreeProtocol.cs",
        "TeleportTables.cs", "TeleportProtocol.cs", "MapCollisionTables.cs",
        "MapMoveEngine.cs", "Viewport.cs", "SkillSendProtocol.cs",
        "ItemDurability.cs", "ItemSetTypeTable.cs", "EquipmentAggregator.cs",
        "MuunInfoTable.cs", "ItemRepairFlow.cs", "ItemWearFlow.cs", "PeriodExtendFlow.cs", "ItemValueTable.cs",
        # ★ 2026-10-28 G-02 普通掉落轮：候选池（Item.xml 的 Drop/Level 两列 → [Level-2,Level+4]
        #   七个等级桶，原版 sub_1403D8AC0/D6050）与掉落选项权重表（ItemOptionRate.txt 七节，
        #   原版 sub_14039EF40 装载）。归本组的理由 = 与本行的 ItemTable/ItemValueTable/MuunInfoTable
        #   同为「按物品表建的派生数据面」，不属宿主奖励支、也不属属性模型。
        "ItemDropTables.cs", "ItemDropSpecialTable.cs", "ItemDecompositionProtocol.cs", "ItemDecompositionPolicy.cs",
        # ★ 2026-10-30 G-22 LuckyItem 禁存轮：LuckySystem.xml 的 LuckyListItem 展平表
        #   （原版 i_34 / 装载器 sub_1403AB6A0），供仓库存入门查表。
        #   归本组的理由 = 与 ItemDropTables/ItemOptionRate 同为「按物品表建的派生数据面」。
        "LuckyItemTable.cs",
        # ★ 2026-10-30 第五轮：Data/Util/ExperienceTable.txt 的经验倍率表（原版 CExperienceTable /
        #   装载器 sub_14035CCB0 + 两取率口 sub_14035D070/D130），供四条经验支末段乘率。
        #   归本组的理由 = 与同组 FormulaTable/EffectTable 同为「按部署件建的派生数据面」，
        #   消费点在宿主奖励支（RewardPlan），本体不涉帧与容器。
        "ExperienceRateTable.cs",
        # ★ 2026-10-30 归组（G1 成员闭合）：四件物品族派生数据面 + 个人码判据本体。
        #   Item380TypeTable / ItemGradeOptionTable / ItemSerialOptionGenerator / NativeWeightedRandom
        #   都是「按 Item.xml 与 Data/Item/*.xml 建的生成侧件」，与同组 ItemTable/ItemValueTable 同族；
        #   PersonalCode.cs 是判据本体（宿主接线件在 (1) 组的 GameServerHost.PersonalCode.cs）。
        "Item380TypeTable.cs", "JewelOfHarmonyTypeTable.cs", "HarmonyRefinementTable.cs", "PentagramOptionTable.cs",
        "PentagramJewelOptionTable.cs", "PentagramJewelMixRateTable.cs", "ElementalItemRefinemenMixRateTable.cs", "ErrtelMasteryTable.cs", "ElementalUpdradeTable.cs",
        "ItemDecompositionTable.cs", "MasteryItemOptionTable.cs", "MasteryItemOptionApply.cs", "MasteryGradeOptionApply.cs", "LegendaryItemOptionApply.cs", "MasteryItemOptionRateTable.cs",
        "MasteryChangeItemOptionTable.cs", "MasteryItemMixTable.cs",
        "SocketSystemCombinationMixTable.cs", "SocketSystemCombinationUpgradeTable.cs", "ItemEquipmentTable.cs",
        "WingAttributeTable.cs", "EarringSystemTable.cs", "GuardianMixTable.cs", "GuardianOptionTable.cs",
        "ArtifactSystemTable.cs", "CollectItemCountTable.cs", "WingCoreTable.cs", "LegendaryItemTable.cs",
        "ItemOptionTable.cs", "SetItemOptionTable.cs", "SetItemOptionLevel.cs", "SetItemStatApply.cs", "SetItemExtraStatApply.cs", "HarmonyStatApply.cs", "EarringStatApply.cs", "ItemToolTipLevelTable.cs", "ArchangelUpgradeMixTable.cs", "ItemCointFlow.cs", "EnhanceSkillTreeProtocol.cs", "EnhanceSkillSlotWriter.cs", 
        # ★ 2026-11-05 G-50 采矿族落码：帧层与路由表同组（*Protocol.cs 一律落第 3 组）。
        "MiningProtocol.cs", "ChaosMixProtocol.cs", "QuestWindowsTable.cs",
        "MuunOptionTable.cs", "MuunAddOptionTable.cs", "MuunExchangeTable.cs",
        "MonsterSoulConverterTable.cs", "MonsterSoulConverterMissionTable.cs", "WingExchangeTable.cs", "GoblinCombinationTable.cs",
        "SocketItemTypeTable.cs", "SocketItemOptionTable.cs", "SocketItemOptionApply.cs", "Item380OptionTable.cs", "Item380OptionApply.cs", "ItemOptionApply.cs",
        "ItemOptionWingTable.cs", "ItemStackTable.cs", "PeriodExtendableItemTable.cs", "RingDurabilityDecreaseTable.cs",
        "ItemGradeOptionTable.cs", "ItemSerialOptionGenerator.cs",
        "NativeWeightedRandom.cs", "PersonalCode.cs",
        "TradePartyProtocol.cs", "GuildProtocol.cs", "FriendProtocol.cs", "SkillAttackProtocol.cs", "EventRewardProtocol.cs",
        "SeasonEventEntryProtocol.cs",
        # ★ 2026-10-30 第八轮：每对象技能表（原版 obj+1000 的 82 槽 × 32 B CSkill 数组，
        #   门序 sub_1404644B0 / 查找 sub_140464860 / 装载腿 sub_140405210:2878..2894）。
        #   归本组的理由 = 它是 SkillAttackProtocol 那族码（0x1E/0x4A）的**数据件**，
        #   与同组 GameObjectSkillRecordTable（全局 2584 B 记录）一个管「会不会」、一个管「这招是什么」。
        "ObjectSkillList.cs",
        # ★ 第九十八轮基线（2026-10-23）：公会 GS 投影面（求值层；Enabled 默认 false）。
        #   归本组的理由 = 它是 **GuildProtocol 的求值层**（公会族同族）。
        "GuildProjection.cs",
        # ★ 第九十八轮基线（2026-10-23）：交易窗容器 + AntiDup + 回滚三件套。
        #   归本组的理由 = 它们是 **TradePartyProtocol 的会话侧补件**（交易族同族）；
        #   原版命中 AntiDup 即 CloseClient。
        "TradeSession.cs", "TradeAntiDup.cs", "TradeRollback.cs",
        # ★ 2026-10-25 world occupancy, proven SkillRecord header fields and item serial protocol.
        "DynamicMapOccupancy.cs", "GameObjectSkillRecordTable.cs", "ItemSerialProtocol.cs",
        # ★ 2026-10-29 G-37：发奖 outbox 的纯磁盘面（切块/编解码/归类），与序列号协议同组。
        "RewardOutboxStore.cs",
        # ★ 2026-10-27 入库轮：个人商店货架缓存（0x7C/10·20 快照写入、BuildOwners/BuildShelf 读出）。
        "PersonalShopShelfCache.cs",
        "WarehouseProtocol.cs",
        # ★ 2026-10-29 六服全量入库轮：**数值表装载器一族**与 EventItemBag 发奖面首次入库。
        #   归本组的理由 = 与同组 ItemTable.cs / ItemValueTable.cs / MuunInfoTable.cs /
        #   SkillTableXmlLoader.cs / MagicFieldXmlLoader.cs 完全同型 —— 「按数据表建的派生数据面」，
        #   不是宿主支（(1)）、不是属性模型（(5)）。⚠ 本批多数件的现状是
        #   **①装载②访问口齐、③生产读者为零**（见 GS缺口总账_2026-10-25.md 的 F-8~F-11）；
        #   「接而未消费」是本仓既有语，不套 §二 的七个未接线标记（那会牵动 §四 与 G17-S3）。
        "ChaosMixInfoTable.cs", "CustomInfoTable.cs", "EventInfoTable.cs", "SkillInfoTable.cs",
        # ★ 2026-10-31 G-29：实例服 0x9A 入场档位表（sub_140209D60 的 EventInfo/LevelInfo 数据源），
        #   与 EventInfoTable.cs 同为「按数据表建的派生数据面」。
        "EventMapEntryInfoTable.cs",
        "MemScriptTableReader.cs",
        # 怪物 12 张 AI/技能/管理表：按「数值表装载器」归本组，而非 (1) 组的 MonsterWorld/
        # MonsterSimulation（那些是**运行时行为件**，这几件只是把表读进内存）。
        "MonsterDataPlane.cs", "MonsterAiTables.cs", "MonsterSkillTables.cs",
        "MonsterManagerTables.cs", "MonsterSetBaseExtras.cs",
        # EventItemBag 发奖面四件：管理器装载 / XML 逐件解析 / classic roll / Ex 主干 roll。
        "EventItemBagTable.cs", "EventItemBagXmlLoader.cs",
        "EventItemBagRoll.cs", "EventItemBagExRoll.cs",
        # 0x7C 个人商店帧族布局 —— 与同组 PersonalShopShelfCache.cs 同族（先例见 2026-10-27 入库轮）。
        "PersonalShopProtocol.cs", "FruitUseFlow.cs",
    ]),
    ("(4) Lua 桥接", [
        "LuaInterpreter.cs", "LuaBridgeHost.cs", "LuaCalcHostApi.cs", "LuaTimeoutGuard.cs",
        "ScriptPacketChannel.cs", "LuaHook.cs", "LuaPacket.cs",
        # ★ 2026-10-29 六服全量入库轮：Lua 装载/覆盖/宿主四件 + 技能伤害脚本宿主首次入库。
        #   归本组的理由 = 与同组 LuaInterpreter / LuaBridgeHost / LuaCalcHostApi 同为
        #   **脚本宿主层**；QuestLuaHost/QuestLuaState 虽服务任务链，但它是 Lua 运行时状态机
        #   而非任务协议面（任务帧族 QuestProtocol.cs 仍在 (2)）。
        #   ⚠ SkillDamageCalcHost.cs 的现状是「装载腿通、TryCompute 生产调用点为零」，
        #   与 (1) 组 GameServerHost.SkillCalc.cs 同因（0x19 尾支未接），不是未登记缺陷。
        "LuaObjectCoverage.cs", "LuaScriptPaths.cs",
        "QuestLuaHost.cs", "QuestLuaState.cs", "SkillDamageCalcHost.cs",
    ]),
    ("(5) GameObject 属性模型", [
        "GameObjectProperties.cs", "GameObject.cs", "GameObjectStorage.cs",
        "GameObjectPartyTable.cs", "GameObjectTable.cs", "GameObjectEffectTable.cs",
        "GameObjectEffectOption.cs", "GameObjectSkillTable.cs",
        # ★ 2026-10-12 Slice-6A：GameItem 物品对象（lpObj.Inventory[i] 的返回物）。
        #   归本组的理由 = 它与 GameObjectEffectOption 同为 GameObject 的**下挂 SubObject**
        #   （一个是字符串键下钻、一个是数字键取件），不是物品族协议件（(3) 组）。
        "GameObjectItem.cs",
    ]),
    ("(6) 自检台架", [
        # ★ 2026-10-30 归组（G1 成员闭合）：三件台架（NpcShop 导航专项 + 两个独立自检入口）。
        "IntegrationSelfTest.NpcShopNavigation.cs", "SelfTestItemGradeOption.cs",
        "SelfTestOrdinaryDropOptions.cs",
        "SelfTest.cs", "IntegrationSelfTest.cs", "IntegrationSelfTest.GuildDataServer.cs",
    "IntegrationSelfTest.ItemGetTableGate.cs",
        # ★ 2026-10-29：G-29 活动闭环台架 + R-A02 锁序定向双线程台架。
        "SelfTestEventActivity.cs", "IntegrationSelfTest.EventActivity.cs", "IntegrationSelfTest.LockOrder.cs",
        # ★ 2026-11-05 缺口修复轮：入场限次并发记账 / 槽重建与装载非法数分账 / AI Rule 判界在 Index 列。
        "SelfTestGapRepair20261105.cs",
        # ★ 2026-11-05 G-52 余项：F3 16 / F3 30 两条腿的字节账与真 socket 端到端
        #   （归本组理由同下：它们就是台架，不是实现件）。
        "SelfTestCharOpsLegs.cs", "IntegrationSelfTest.CharOpsLegs.cs",
        # ★ 2026-11-05 G-50 采矿族端到端（真 socket，00 承诺 + 01 交付 + 走路门反证）。
        #   归本组理由 = 它就是台架（与 IntegrationSelfTest.cs / IntegrationSelfTest.BossBattle.cs 同类）。
        "IntegrationSelfTest.Mining.cs",
        # ★ 2026-10-30 数据消费：Event.dat 门控形状 + A7/36 帧形金标（78 项）+ DG 0x26 端到端。
        "SelfTestEventSwitchList.cs", "IntegrationSelfTest.EventSwitchList.cs",
        # ★ 2026-10-30 G-29 BossBattle 入场腿：判据形状 + 双路帧金标（57 项）+ 端到端（门序反证 + 上 socket）。
        "SelfTestBossBattle.cs", "IntegrationSelfTest.BossBattle.cs",
        "SelfTestMonsterSkillCasting.cs",
        "SelfTestMonsterAiAutomata.cs",
        "CharacterSaveIntegrationTest.cs", "SelfTestCharacterSave.cs", "SelfTestFruitUse.cs",
        # ★ 第九十八轮（2026-10-23）：GM 命令族台架（独立文件；142 断言）。
        #   归本组的理由 = 它就是台架（与 SelfTest.cs / IntegrationSelfTest.cs 同类），
        #   不是实现件。挂载点 = SelfTest.Run() 内 MergeExternalAssertions（断言数 5966 → 6108）。
        "SelfTestGmCommand.cs",
        "SelfTestWorldObjects.cs", "SelfTestMonsterWorld.cs", "SelfTestMonsterCombat.cs",
        "SelfTestMonsterRewards.cs", "SelfTestMonsterProtocol.cs", "SelfTestRespawn.cs",
        # ★ 2026-10-27 交易轮：旗表/镜像/交易窗容器台架 + 两会话交易端到端。
        "SelfTestTrade.cs", "IntegrationSelfTest.Trade.cs",
        # ★ 2026-10-25 统一视口轮：统一视口专项自检（出现/移除/代别/离场/断线/容量/并发）。
        #   挂载点 = --world-self-test（世界台架 131 → 166 断言）。
        "SelfTestUnifiedViewport.cs",
        # ★ 2026-10-25 组队经验轮：三支分配算式与边界的台架（独立文件，不并进 SelfTest.cs）。
        "SelfTestPartyExperience.cs",
        "IntegrationSelfTest.PartyExperience.cs",
        "IntegrationSelfTest.PartyExperienceBoundaries.cs",
        # ★ 2026-10-25 JS 联动轮：链路协议逐字节自检 + 真 TCP 假 JS 端到端（注册/人数/进服/强踢/下线/重复登录）。
        "SelfTestJoinLink.cs", "IntegrationSelfTest.JoinLink.cs",
        "SelfTestFriendReplies.cs", "SelfTestUpstreamFrames.cs",
        # ★ 2026-10-26 G4 补全轮：EXDS 上行 26 支发送器逐字节自检 + 三族客户端入口的真 TCP 端到端。
        "SelfTestExDataServerLink.cs", "IntegrationSelfTest.ExPartyMatching.cs",
        "IntegrationSelfTest.Friends.cs",
        "IntegrationSelfTest.FriendRoster.cs",
        "IntegrationSelfTest.FriendMail.cs",
        # ★ 2026-10-25 chat, item-serial, party, skill-record, occupancy, and map-spawn regressions.
        "IntegrationSelfTest.Chat.cs", "IntegrationSelfTest.ItemSerial.cs", "IntegrationSelfTest.PeriodicItems.cs",
        "IntegrationSelfTest.ItemDecomposition.cs",
        "IntegrationSelfTest.Party.cs",
        # ★ 2026-10-27 入库轮：DS 聊天辅助回程、EXDS 六支消费者、公会聊天协议/Socket、公告边界台架。
        "IntegrationSelfTest.ChatDataServer.cs", "IntegrationSelfTest.Exds35.cs",
        "IntegrationSelfTest.GuildChat.cs", "IntegrationSelfTest.GuildChatSocket.cs",
        "SelfTestNotices.cs", "SelfTestAntiHackDisposition.cs", "SelfTestClientIpGate.cs",
        "SelfTestDerivedFloat.cs", "SelfTestEnhanceSkillTreeGate.cs",
        # ★ 2026-10-27 跨服缺口轮：AMS / QueryManager / Quest / Warehouse 的专用回归夹具。
        "IntegrationSelfTest.AmsDataServer.cs", "IntegrationSelfTest.QueryManager.cs",
        "IntegrationSelfTest.QuestKillCount.cs", "IntegrationSelfTest.QuestLoadFixture.cs",
        "SelfTestQuestKillCount.cs", "WarehouseIntegrationSelfTest.cs",
        "IntegrationSelfTest.WarehouseIdentity.cs",
        "SelfTestAntiHackGaps.cs", "SelfTestAntiHackBoundaryTable.cs", "SelfTestChat.cs", "SelfTestDynamicMapOccupancy.cs",
        "SelfTestItemMove.cs", "SelfTestMasteryItemOption.cs", "SelfTestMasteryGradeOption.cs", "SelfTestLegendaryItemOption.cs", "SelfTestItemSerial.cs", "SelfTestMonsterSpawnDirectory.cs", "SelfTestPartyRewards.cs",
        "SelfTestSkillRecordFields.cs",
        "IntegrationSelfTest.R05.cs", "IntegrationSelfTest.MonsterRewardGaps.cs",
        "IntegrationSelfTest.Passive.cs", "GameServerHost.PassiveTest.cs",
        "GameServerHost.PartyTest.cs",
        # ★ 2026-10-29 六服全量入库轮：10-28~10-29 三批（Lua 缺口 / 数据面装载 / XSV-55~60）台架首次入库。
        #   归本组的理由 = 它们就是台架，不是实现件。
        #   ⚠ 两条必须随名登记的限定：① `IntegrationSelfTest.CharacterExtensions.cs` 是四个新快照
        #   （18/07 WCoinP · 10/00 QuestWorld · 90/20 Wing · F2/05 getter）在**本轮的唯一读者** ⇒
        #   引用这些读腿时「台架通」不等于「玩家可见」；② `SelfTestSkillLuaGaps.cs` 对 RF 九支
        #   只 WriteLine 标 GAP、不 Check ⇒ **自检通过不等于那九支已修**。
        "IntegrationSelfTest.BusinessFrames.cs", "IntegrationSelfTest.CharacterExtensions.cs",
        "IntegrationSelfTest.EventItemBag.cs",
        "IntegrationSelfTest.Shop.cs", "IntegrationSelfTest.ShopPurchase.cs",
        "IntegrationSelfTest.ShopWithdraw.cs", "LabyrinthLeagueProtocolTests.cs",
        "SelfTestCharacterInfo.cs", "SelfTestEffectParameter.cs",
        "SelfTestEventItemBag.cs", "SelfTestEventItemBagEx.cs", "SelfTestEventItemBagRoll.cs",
        "SelfTestLuaHookWiring.cs", "SelfTestLuaLoadingGaps.cs", "SelfTestLuaProductionGaps.cs",
        "SelfTestMonsterDataPlane.cs", "SelfTestMonsterSetBaseExtras.cs",
        "SelfTestNumericConsumers.cs", "SelfTestNumericFamilies.cs", "SelfTestLoaderB1.cs", "SelfTestLoaderB2.cs", "SelfTestLoaderB3.cs", "SelfTestLoaderB3b.cs", "SelfTestLoaderB4.cs", "SelfTestLoaderB5.cs", "SelfTestLoaderB6.cs", "SelfTestItemDecomposition.cs", "SelfTestLoaderB7.cs", "SelfTestLoaderB8.cs", "SelfTestItemCoint.cs", "SelfTestEnhanceSkillTree.cs", "SelfTestEnhanceSkillMainTree.cs", "SelfTestSkillRequirements.cs", "SelfTestChaosMix.cs", "SelfTestSkillDelayFastPath.cs", "SelfTestSplashDamageFields.cs", "SelfTestEnhancePointMirror.cs", "SelfTest380Option.cs", "SelfTestSocketOption.cs", "SelfTestItemOption.cs", "SelfTestHarmonyOption.cs", "SelfTestEarringOption.cs", "SelfTestSetItemExtra.cs",
        "SelfTestQuestLua.cs", "SelfTestSkillInfo.cs", "SelfTestSkillLuaGaps.cs",
    ]),
]

# 2026-11-05: register the existing pentagram link implementation and its tests.
GROUPS[0][1].append("GameServerHost.Pentagram.cs")
GROUPS[2][1].append("PentagramJewelLinkProtocol.cs")
GROUPS[5][1].extend(["IntegrationSelfTest.Pentagram.cs", "SelfTestPentagramJewel.cs"])
# 2026-11-05 R242: pentagram stat aggregation pass (#8/#9) and its self-test.
GROUPS[2][1].append("PentagramStatApply.cs")
GROUPS[5][1].append("SelfTestPentagramStatApply.cs")

# 三套台架的口径说明：FrameGolden.cs 计入 (1) 组，不重复计（与 §二 一致）。
THREE_HARNESS = ["SelfTest.cs", "IntegrationSelfTest.cs", "FrameGolden.cs"]


def tracked_files():
    """取文件集：优先 git（与 §二 自称口径逐字一致），失败则回退文件系统扫描。"""
    try:
        tracked = subprocess.run(
            ["git", "ls-files", f"{SRC_REL}/*.cs"],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        untracked = subprocess.run(
            ["git", "ls-files", "--others", "--exclude-standard", f"{SRC_REL}/*.cs"],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
        )
        if tracked.returncode == 0 and untracked.returncode == 0:
            paths = tracked.stdout.split("\n") + untracked.stdout.split("\n")
            if any(p.strip() for p in paths):
                return sorted({os.path.basename(p) for p in paths if p.strip()})
    except Exception:
        pass
    d = os.path.join(ROOT, SRC_REL)
    return sorted(f for f in os.listdir(d) if f.endswith(".cs"))


def line_count(name):
    path = os.path.join(ROOT, SRC_REL, name)
    if not os.path.exists(path):
        return None
    with open(path, "rb") as fh:
        return fh.read().count(b"\n")


def doc_rows():
    """读代码地图 §二 的逐文件表，返回 {文件名: [(行号, 声明行数), ...]}；§二 缺失时返回 None。"""
    path = os.path.join(ROOT, MAP_REL)
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8", errors="replace") as fh:
        body = fh.read().splitlines()
    start = next((i for i, l in enumerate(body) if l.startswith("## 二、")), None)
    end = next((i for i in range((start or 0) + 1, len(body)) if body[i].startswith("## ")), len(body))
    if start is None:
        return None
    out = {}
    for i in range(start, end):
        m = DOC_ROW_RE.match(body[i])
        if m:
            out.setdefault(m.group(1), []).append((i + 1, int(m.group(2).replace(",", ""))))
    return out


def check_doc(lines):
    """把 §二 那一列与磁盘直出对撞。返回 True = 相符。★ 读不到 §二 即判失败（不走「跳过即通过」）。"""
    print()
    print("★ 代码地图 §二 逐文件行 比对（第四十三轮新增；口径 = 第一列反引号 .cs + 第二列纯数字）")
    rows = doc_rows()
    if rows is None:
        print("  ⛔ 读不到 §二（%s 不存在或没有 `## 二、` 一节）⇒ **判失败，不跳过**" % MAP_REL)
        print("     原由：一扇门在读不到依据时返回成功，就等于没门（总账 §42.7 同族）。")
        return False

    ok = True
    stale = []
    missing = []
    dupes = []
    for name, hits in sorted(rows.items()):
        if len(hits) > 1:
            dupes.append((name, hits))
        real = lines.get(name)
        if real is None:
            missing.append((name, hits[0][0]))
            continue
        for lineno, declared in hits:
            if declared != real:
                stale.append((name, lineno, declared, real))

    for name in sorted(set(lines) - set(rows)):
        if name in {n for n, _ in missing}:
            continue
        stale_or_missing = "磁盘上有、§二 却没有这一行"
        print("  ⚠ %s：%s（%s 行）" % (stale_or_missing, name, format(lines[name], ",")))
        ok = False

    if dupes:
        for name, hits in dupes:
            print("  ⚠ §二 里 %s 出现 %d 次（%s）⇒ 一行才是一个数" % (
                name, len(hits), " / ".join(":%d" % ln for ln, _ in hits)))
        ok = False
    if missing:
        for name, ln in missing:
            print("  ⚠ §二 :%d 引用了 %s，但 `src/` 下没有这个文件" % (ln, name))
        ok = False
    if stale:
        print("  ⚠ §二 的「行」列与磁盘直出不符：%d 行" % len(stale))
        for name, ln, declared, real in stale:
            print("      :%-5d %-32s 表写 %6s  直出 %6s  差 %+d"
                  % (ln, name, format(declared, ","), format(real, ","), real - declared))
        ok = False
    if ok:
        print("  ✅ §二 全部 %d 行与磁盘直出**逐行相等**，且 %d 个 .cs 逐个已登" % (len(rows), len(lines)))
    return ok


# ── ★★ 2026-09-22 梳理轮新增：§二 的**标题总数 / 六组小计 / 三套台架合计**也拿去比对 ──────
# 为什么还要读这三样：第四十三轮那道门只咬**逐文件「行」列**，这三类数当时**不在比对面内**。
# 于是本轮（同日）实测出现「G1 全绿、而 §二 标题写着 33,777、直出 33,979」⇒ 门咬住成员列，
# 标题与小计仍在裸奔；三套台架合计 10,590 那一行更是**靠人工**才发现漂了。
# ★ 三条判据各自「读不到即失败」—— 与 check_doc 同一规矩，不许「跳过即通过」。
DOC_HEADING_RE = re.compile(r"^## 二、逐文件清单（(\d+) 个 / ([\d,]+) 行）")
DOC_GROUP_RE = re.compile(r"^### （(\d)）.*?(\d+) 个 · ([\d,]+) 行 · ([\d.]+)%")
DOC_HARNESS_RE = re.compile(r"三套合计 \*\*([\d,]+)\*\* 行 = \*\*(\d+)%\*\*")


def _num(s):
    return int(s.replace(",", ""))


def check_headings(total_files, total_lines, lines):
    """比对 §二 标题、六个分组小标题（件数/小计/占比）、三套台架合计。返回 True = 相符。"""
    path = os.path.join(ROOT, MAP_REL)
    body = []
    if os.path.exists(path):
        with open(path, encoding="utf-8", errors="replace") as fh:
            body = fh.read().splitlines()

    print()
    print("★ §二 标题 / 六组小计 / 台架合计 比对（2026-09-22 梳理轮新增；"
          "补第四十三轮那道门漏掉的三类数）")
    ok = True

    head = next(((i + 1, DOC_HEADING_RE.match(l)) for i, l in enumerate(body)
                 if DOC_HEADING_RE.match(l)), (None, None))
    if head[1] is None:
        ok = False
        print("  ⛔ 读不到 §二 标题行（应形如 `## 二、逐文件清单（N 个 / M 行）`）⇒ **判失败，不跳过**")
    else:
        ln, m = head
        f_doc, l_doc = int(m.group(1)), _num(m.group(2))
        if f_doc == total_files and l_doc == total_lines:
            print("  ✅ 标题 :%d = %d 个 / %s 行，与直出相等" % (ln, f_doc, format(l_doc, ",")))
        else:
            ok = False
            print("  ⛔ 标题 :%d 写 %d 个 / %s 行，直出 %d 个 / %s 行"
                  % (ln, f_doc, format(l_doc, ","), total_files, format(total_lines, ",")))

    groups = [(int(m.group(1)), int(m.group(2)), _num(m.group(3)), float(m.group(4)), i + 1)
              for i, l in enumerate(body) if (m := DOC_GROUP_RE.match(l))]
    if len(groups) != len(GROUPS):
        ok = False
        print("  ⛔ §二 分组小标题认出 %d 条，工具分组有 %d 组 ⇒ 数量不符即判失败（格式被改？漏组？）"
              % (len(groups), len(GROUPS)))
    else:
        for idx, (no, cnt, sub, pct, ln) in enumerate(groups):
            members = GROUPS[idx][1]
            truth_sub = sum(lines.get(n) or 0 for n in members)
            truth_pct = truth_sub / total_lines * 100 if total_lines else 0.0
            bad = []
            if cnt != len(members):
                bad.append("件数 文中 %d vs 直出 %d" % (cnt, len(members)))
            if sub != truth_sub:
                bad.append("小计 文中 %s vs 直出 %s（差 %+d）"
                           % (format(sub, ","), format(truth_sub, ","), truth_sub - sub))
            if abs(pct - truth_pct) >= 0.05:
                bad.append("占比 文中 %.1f%% vs 直出 %.1f%%" % (pct, truth_pct))
            if bad:
                ok = False
                print("  ⛔ （%d）:%d  %s" % (no, ln, " · ".join(bad)))
        if ok:
            print("  ✅ 六组小标题（件数 / 小计 / 占比）%d 条全部与直出相等" % len(groups))

    h = next(((i + 1, DOC_HARNESS_RE.search(l)) for i, l in enumerate(body)
              if DOC_HARNESS_RE.search(l)), (None, None))
    if h[1] is None:
        ok = False
        print("  ⛔ 读不到「三套合计 **N** 行 = **P**%」那一行 ⇒ **判失败，不跳过**")
    else:
        ln, m = h
        truth_h = sum(lines.get(n) or 0 for n in THREE_HARNESS)
        truth_hp = truth_h / total_lines * 100 if total_lines else 0.0
        if _num(m.group(1)) != truth_h or abs(float(m.group(2)) - truth_hp) >= 0.5:
            ok = False
            print("  ⛔ 台架合计 :%d 写 %s 行 = %s%%，直出 %s 行 = %.0f%%"
                  % (ln, m.group(1), m.group(2), format(truth_h, ","), truth_hp))
        else:
            print("  ✅ 台架合计 :%d = %s 行 = %s%%，与直出相等" % (ln, m.group(1), m.group(2)))

    return ok


def main():
    on_disk = tracked_files()
    lines = {n: line_count(n) for n in on_disk}

    grouped = [n for _, members in GROUPS for n in members]
    only_on_disk = sorted(set(on_disk) - set(grouped))
    only_in_groups = sorted(set(grouped) - set(on_disk))
    dupes = sorted({n for n in grouped if grouped.count(n) > 1})

    total_files = len(on_disk)
    total_lines = sum(v for v in lines.values() if v is not None)
    group_lines_total = sum(lines.get(n) or 0 for n in grouped if n in lines)

    print("GS 规模账（口径 = 已跟踪 + 未跟踪未忽略 '%s/*.cs'）" % SRC_REL)
    print()
    for title, members in GROUPS:
        sub = sum(lines.get(n) or 0 for n in members)
        pct = (sub / total_lines * 100) if total_lines else 0.0
        print("  %-28s %2d 件  %6s 行  %5.1f%%"
              % (title, len(members), format(sub, ","), pct))
    print("  " + "-" * 58)
    print("  %-28s %2d 件  %6s 行  100.0%%"
          % ("合计（六组）", len(grouped), format(group_lines_total, ",")))
    print("  %-28s %2d 件  %6s 行"
          % ("合计（磁盘实测）", total_files, format(total_lines, ",")))

    harness = sum(lines.get(n) or 0 for n in THREE_HARNESS)
    print()
    print("  三套台架 = %s 行 = %.0f%%（FrameGolden 已计入 (1) 组，此处不重复计）"
          % (format(harness, ","), harness / total_lines * 100 if total_lines else 0))

    if "--files" in sys.argv:
        print()
        print("逐文件行数（可直接回写代码地图 §二）")
        for title, members in GROUPS:
            print("  " + title)
            for n in sorted(members, key=lambda x: -(lines.get(x) or 0)):
                print("    %-32s %6s" % (n, format(lines.get(n) or 0, ",")))

    print()
    print("★ 成员差集检查（第廿五轮那次漏登两行，就是这道门要挡的）")
    ok = True
    if only_on_disk:
        ok = False
        print("  ⚠ 磁盘上有、却不在任何分组：%d 个" % len(only_on_disk))
        for n in only_on_disk:
            print("      %s  (%s 行)" % (n, format(lines.get(n) or 0, ",")))
    else:
        print("  磁盘上有、却不在任何分组：无")
    if only_in_groups:
        ok = False
        print("  ⚠ 分组里有、磁盘上却没有：%d 个" % len(only_in_groups))
        for n in only_in_groups:
            print("      %s" % n)
    else:
        print("  分组里有、磁盘上却没有：无")
    if dupes:
        ok = False
        print("  ⚠ 被重复分组的文件：%s" % ", ".join(dupes))
    else:
        print("  被重复分组的文件：无")

    closed = ok and group_lines_total == total_lines
    print()
    print("  ⇒ 分组与磁盘文件集**%s**" % ("精确闭合 ✓" if closed else "不闭合 ⛔"))
    if closed:
        print("     （件数与行数双向相等 ⇒ §二 的六组小计可直接引用本输出）")

    doc_ok = True
    if "--no-doc-check" in sys.argv:
        print()
        print("⚠ §二 逐行比对已按 --no-doc-check 跳过（只算磁盘账；G1 门**不**认可这个退出码）")
        doc_ok = None
    else:
        a = check_doc(lines)
        b = check_headings(total_files, total_lines, lines)
        doc_ok = a and b

    if "--json" in sys.argv:
        out = sys.argv[sys.argv.index("--json") + 1]
        payload = {
            "total_files": total_files,
            "total_lines": total_lines,
            "groups": [
                {"title": t, "files": m,
                 "lines": sum(lines.get(n) or 0 for n in m)}
                for t, m in GROUPS
            ],
            "files": {n: lines.get(n) for n in on_disk},
            "only_on_disk": only_on_disk,
            "only_in_groups": only_in_groups,
            "closed": closed,
        }
        with open(out, "w", encoding="utf-8") as fh:
            json.dump(payload, fh, ensure_ascii=False, indent=2)
        print("  JSON 已写 %s" % out)

    if doc_ok is None:                      # --no-doc-check：只算磁盘账，别拿去当门
        return 0 if closed else 1
    return 0 if (closed and doc_ok) else 1


if __name__ == "__main__":
    sys.exit(main())
